using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 원형 경기장. 서든데스 때 반지름을 줄일 수 있다.
    /// 플레이(ArenaGame)·시뮬레이션·학습 환경이 같은 경기장을 쓰도록 따로 뺐다.
    /// </summary>
    public class Arena : MonoBehaviour
    {
        public float BaseRadius { get; private set; }
        public float CurrentRadius { get; private set; }

        Transform platform, rim;

        // ── 기울어지는 바닥 ──
        public static bool TiltEnabled;            // 기본 꺼짐
        public static float TiltSpring = 7000f;    // 복원 스프링 (N·m/rad). 한 명이 가장자리 근처(4 m)에 서면 약 1400 N·m
        public static float TiltMaxDeg = 20f;      // 최대 기울기
        public static float TiltDampingRatio = 0.7f;
        public const float PlatformMass = 200f;
        Rigidbody platformBody;
        ConfigurableJoint tiltJoint;
        /// <summary>바닥 윗면의 위쪽 방향 (평평하면 Vector3.up)</summary>
        public Vector3 PlatformUp => platform.up;
        /// <summary>지금 기울기 (도)</summary>
        public float TiltDeg => Vector3.Angle(platform.up, Vector3.up);

        /// <summary>라운드 시작 때 호출: 설정에 따라 기울어지는 바닥을 켜고 끄고, 평평하게 되돌린다.</summary>
        public void ResetTilt()
        {
            if (TiltEnabled && platformBody == null) MakeTiltable();
            if (platformBody == null) return;
            platformBody.isKinematic = !TiltEnabled;
            var level = transform.rotation;
            platform.rotation = level;
            platformBody.rotation = level;
            platform.localPosition = new Vector3(0f, -0.5f, 0f);
            platformBody.position = platform.position;
            if (!platformBody.isKinematic)
            {
                platformBody.linearVelocity = Vector3.zero;
                platformBody.angularVelocity = Vector3.zero;
            }
            ApplyTiltSettings();
        }

        void MakeTiltable()
        {
            platformBody = platform.gameObject.AddComponent<Rigidbody>();
            platformBody.mass = PlatformMass;
            platformBody.interpolation = RigidbodyInterpolation.Interpolate;
            var j = platform.gameObject.AddComponent<ConfigurableJoint>();
            j.autoConfigureConnectedAnchor = false;
            j.anchor = new Vector3(0f, 1f, 0f);                 // 원기둥 로컬 윗면 중심
            j.connectedAnchor = transform.position;               // 월드 고정점 (경기장 중심, 윗면 높이)
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.angularYMotion = ConfigurableJointMotion.Locked;    // 수직축으로는 돌지 않는다
            j.angularXMotion = j.angularZMotion = ConfigurableJointMotion.Limited;
            j.rotationDriveMode = RotationDriveMode.Slerp;
            j.enablePreprocessing = false;
            tiltJoint = j;
            ApplyTiltSettings();
        }

        void ApplyTiltSettings()
        {
            if (tiltJoint == null) return;
            tiltJoint.lowAngularXLimit = new SoftJointLimit { limit = -TiltMaxDeg };
            tiltJoint.highAngularXLimit = new SoftJointLimit { limit = TiltMaxDeg };
            tiltJoint.angularZLimit = new SoftJointLimit { limit = TiltMaxDeg };
            // 원판의 수평축 관성 모멘트 I = M R² / 4. 감쇠 = 비율 x 2√(k I)
            float inertia = PlatformMass * BaseRadius * BaseRadius / 4f;
            float damper = TiltDampingRatio * 2f * Mathf.Sqrt(TiltSpring * inertia);
            tiltJoint.slerpDrive = new JointDrive { positionSpring = TiltSpring, positionDamper = damper, maximumForce = float.MaxValue };
            tiltJoint.targetRotation = Quaternion.identity;
        }

        void LateUpdate()
        {
            // 테두리(장식)도 바닥과 같이 기울인다
            if (platformBody != null) rim.rotation = platform.rotation;
        }
        Spinner spinner;
        /// <summary>돌고 있는 회전 막대 (꺼져 있으면 null)</summary>
        public Spinner ActiveSpinner => spinner != null && spinner.gameObject.activeSelf ? spinner : null;

        /// <summary>라운드 시작 때 호출: 설정에 따라 회전 막대를 켜고 끄고 초기화한다.</summary>
        public void ResetSpinner(Vector3 spawnAxis)
        {
            if (Spinner.Enabled && spinner == null) spinner = Spinner.Create(transform, BaseRadius);
            if (spinner == null) return;
            spinner.gameObject.SetActive(Spinner.Enabled);
            if (Spinner.Enabled) spinner.ResetSpin(spawnAxis, Random.value < 0.5f ? 1 : -1);
        }

        RimSweeper sweeper;

        /// <summary>라운드 시작 때 호출: 설정에 따라 가장자리 막대를 켜고 끄고 초기화한다.</summary>
        public void ResetSweeper(Vector3 spawnAxis)
        {
            if (RimSweeper.Enabled && sweeper == null) sweeper = RimSweeper.Create(transform, BaseRadius);
            if (sweeper == null) return;
            sweeper.gameObject.SetActive(RimSweeper.Enabled);
            if (RimSweeper.Enabled) sweeper.ResetSweep(spawnAxis, BaseRadius);
        }

        public static Arena Create(Transform parent, float radius)
        {
            var go = new GameObject("Arena");
            go.transform.SetParent(parent, false);
            var arena = go.AddComponent<Arena>();
            arena.Build(radius);
            return arena;
        }

        void Build(float radius)
        {
            BaseRadius = radius;

            var p = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            p.name = "Platform";
            p.transform.SetParent(transform, false);
            p.transform.localPosition = new Vector3(0f, -0.5f, 0f); // 윗면 y = 0
            // 원기둥 기본 콜라이더는 캡슐이라 모서리가 둥글다 → 실제 모양(메시)으로 바꾼다.
            DestroyImmediate(p.GetComponent<Collider>());
            var mc = p.AddComponent<MeshCollider>();
            mc.sharedMesh = p.GetComponent<MeshFilter>().sharedMesh;
            mc.convex = true; // 손으로 잡은 지점 계산(ClosestPoint)에 필요
            mc.sharedMaterial = new PhysicsMaterial("Arena") { dynamicFriction = 0.6f, staticFriction = 0.6f };
            Tint(p, new Color(0.55f, 0.55f, 0.6f));
            platform = p.transform;

            // 경계 표시용 테두리 (충돌 없음)
            var r = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            r.name = "Rim";
            r.transform.SetParent(transform, false);
            r.transform.localPosition = new Vector3(0f, -0.5f, 0f);
            DestroyImmediate(r.GetComponent<Collider>());
            Tint(r, new Color(0.9f, 0.75f, 0.2f));
            rim = r.transform;

            SetRadius(radius);
        }

        public void SetRadius(float radius)
        {
            CurrentRadius = radius;
            platform.localScale = new Vector3(radius * 2f, 0.5f, radius * 2f);
            rim.localScale = new Vector3(radius * 2f + 0.15f, 0.48f, radius * 2f + 0.15f);
        }

        /// <summary>
        /// 서든데스: 남은 시간이 suddenDeathTime보다 적어지면 반지름을 minRadius까지 선형으로 줄인다.
        /// </summary>
        public void UpdateSuddenDeath(float timeLeft, float suddenDeathTime, float minRadius)
        {
            float t = suddenDeathTime > 0f ? Mathf.Clamp01(timeLeft / suddenDeathTime) : 1f;
            float r = Mathf.Lerp(minRadius, BaseRadius, t);
            if (!Mathf.Approximately(r, CurrentRadius)) SetRadius(r);
        }

        /// <summary>
        /// 시간 종료 판정: 경기장 가운데에 더 가까운 쪽이 이긴다. 차이가 margin 안이면 무승부.
        /// </summary>
        /// <returns>+1 = a 승, -1 = b 승, 0 = 무승부</returns>
        public static int JudgeTimeout(Vector3 a, Vector3 b, float margin = 0.1f)
        {
            float da = new Vector2(a.x, a.z).magnitude;
            float db = new Vector2(b.x, b.z).magnitude;
            if (Mathf.Abs(da - db) < margin) return 0;
            return da < db ? 1 : -1;
        }

        static void Tint(GameObject go, Color color)
        {
            var rend = go.GetComponent<Renderer>();
            var m = new Material(rend.sharedMaterial);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            rend.sharedMaterial = m;
        }
    }
}
