using UnityEngine;

namespace RagdollFight
{
    public enum Part
    {
        Hips, Chest, Head,
        UpperArmL, LowerArmL, UpperArmR, LowerArmR,
        UpperLegL, LowerLegL, UpperLegR, LowerLegR
    }

    /// <summary>체형. Human = 기존 (키 약 1.95 m, 긴 다리), Chunky = 짧은 다리·큰 몸통·큰 머리·짧은 팔에 무거운 주먹 (키 약 1.66 m)</summary>
    public enum BodyShape { Human, Chunky }

    /// <summary>
    /// Gang Beasts 스타일의 짧고 통통한 래그돌을 코드로 만든다.
    /// 부위마다 Rigidbody + 캡슐/구 콜라이더, 부위끼리는 ConfigurableJoint(회전만 허용)로 잇는다.
    /// 캐릭터는 +Z를 바라보고, 발바닥이 루트 높이(y = 0)에 오도록 만든다.
    /// </summary>
    public class Ragdoll : MonoBehaviour
    {
        public const int FighterLayer = 8;
        public const int PartCount = 11;

        public Rigidbody[] bodies = new Rigidbody[PartCount];
        public ConfigurableJoint[] joints = new ConfigurableJoint[PartCount];

        public float TotalMass { get; private set; }
        /// <summary>서 있을 때 엉덩이(Hips) 중심 높이. 균형 스프링의 목표값.</summary>
        public float RestHipHeight { get; private set; }

        public Rigidbody this[Part p] => bodies[(int)p];

        public BodyShape Shape { get; private set; }
        /// <summary>어깨 관절이 가슴 중심보다 높은 거리</summary>
        public float ShoulderAboveChest { get; private set; } = 0.21f;
        /// <summary>어깨 관절 ~ 주먹 끝 (선 자세 기준)</summary>
        public float ArmLength { get; private set; } = 0.73f;
        /// <summary>고관절 ~ 발바닥</summary>
        public float LegLength { get; private set; } = 0.73f;
        /// <summary>정강이 중심 ~ 발바닥</summary>
        public float LowerLegHalf { get; private set; } = 0.19f;
        /// <summary>정수리 높이</summary>
        public float Height { get; private set; } = 1.95f;

        readonly Vector2[] baseDrive = new Vector2[PartCount]; // (spring, damper)
        readonly Vector3[] restLocalPos = new Vector3[PartCount];
        Collider[] colliders;

        public static Ragdoll Create(string name, Vector3 position, Quaternion rotation, Color color, Transform parent = null, BodyShape shape = BodyShape.Human)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);
            var ragdoll = go.AddComponent<Ragdoll>();
            ragdoll.Shape = shape;
            if (shape == BodyShape.Chunky) ragdoll.BuildChunky(color);
            else ragdoll.Build(color);
            return ragdoll;
        }

        /// <summary>
        /// 짧은 다리·큰 몸통·큰 머리·짧은 팔에 큰 주먹(보기만, 질량 1.6 kg). 무게중심이 낮음 (총 42 kg).
        /// 부위·관절 구성은 Human과 같음 (11부위) → 컨트롤러 그대로 사용, 치수만 Shoulder/Arm/Leg 속성으로 전달
        /// </summary>
        /// <summary>Chunky 어깨 관절 위치 (x 좌우 거리, 높이). 몸통 안쪽에 두어 팔이 몸통 속에서 나오도록 (몸 부위끼리는 충돌 무시)</summary>
        public static float ChunkyShoulderX = 0.30f, ChunkyShoulderY = 1.06f;

        void BuildChunky(Color color)
        {
            var bodyMat = new PhysicsMaterial("RagdollBody") { dynamicFriction = 0.5f, staticFriction = 0.5f, bounciness = 0f };
            var legMat = new PhysicsMaterial("RagdollLeg")
            {
                dynamicFriction = 0.05f, staticFriction = 0.05f, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum
            };
            Material visual = null;

            Sphere(Part.Hips, new Vector3(0f, 0.50f, 0f), 0.26f, 10f, bodyMat, color, ref visual);
            Capsule(Part.Chest, new Vector3(0f, 0.86f, 0f), 0.33f, 0.66f, 13f, bodyMat, color, ref visual);   // 0.53 ~ 1.19
            Sphere(Part.Head, new Vector3(0f, 1.40f, 0f), 0.26f, 4f, bodyMat, color, ref visual);              // 정수리 1.66
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -1f : 1f;
                float sx = ChunkyShoulderX * s, sy = ChunkyShoulderY;
                Capsule(side == 0 ? Part.UpperArmL : Part.UpperArmR, new Vector3(sx, sy - 0.135f, 0f), 0.10f, 0.27f, 1.5f, bodyMat, color, ref visual); // 어깨 ~ 팔꿈치 (0.27)
                Capsule(side == 0 ? Part.LowerArmL : Part.LowerArmR, new Vector3(sx, sy - 0.415f, 0f), 0.12f, 0.29f, 1.6f, bodyMat, color, ref visual); // ~ 주먹 끝 (0.29)
                Capsule(side == 0 ? Part.UpperLegL : Part.UpperLegR, new Vector3(0.14f * s, 0.32f, 0f), 0.12f, 0.20f, 2.5f, legMat, color, ref visual);   // 고관절 0.42 ~ 무릎 0.22
                Capsule(side == 0 ? Part.LowerLegL : Part.LowerLegR, new Vector3(0.14f * s, 0.11f, 0f), 0.11f, 0.22f, 2.0f, legMat, color, ref visual);   // ~ 발바닥 0
            }
            Joint(Part.Chest, Part.Hips, new Vector3(0f, 0.62f, 0f), 1000f, 80f, 40f, 30f);
            Joint(Part.Head, Part.Chest, new Vector3(0f, 1.18f, 0f), 300f, 20f, 45f, 40f);
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -1f : 1f;
                Joint(side == 0 ? Part.UpperArmL : Part.UpperArmR, Part.Chest, new Vector3(ChunkyShoulderX * s, ChunkyShoulderY, 0f), 300f, 20f, 175f, 90f);
                Joint(side == 0 ? Part.LowerArmL : Part.LowerArmR, side == 0 ? Part.UpperArmL : Part.UpperArmR, new Vector3(ChunkyShoulderX * s, ChunkyShoulderY - 0.27f, 0f), 150f, 10f, -5f, 150f, 15f);
                Joint(side == 0 ? Part.UpperLegL : Part.UpperLegR, Part.Hips, new Vector3(0.14f * s, 0.42f, 0f), 600f, 40f, 100f, 35f);
                Joint(side == 0 ? Part.LowerLegL : Part.LowerLegR, side == 0 ? Part.UpperLegL : Part.UpperLegR, new Vector3(0.14f * s, 0.22f, 0f), 400f, 25f, -140f, 5f, 10f);
            }
            RestHipHeight = 0.51f;
            ShoulderAboveChest = ChunkyShoulderY - 0.86f;
            ArmLength = 0.56f;
            LegLength = 0.42f;
            LowerLegHalf = 0.11f;
            Height = 1.66f;

            colliders = GetComponentsInChildren<Collider>();
            for (int i = 0; i < colliders.Length; i++)
                for (int j = i + 1; j < colliders.Length; j++)
                    Physics.IgnoreCollision(colliders[i], colliders[j], true);
            TotalMass = 0f;
            foreach (var rb in bodies) TotalMass += rb.mass;

            // 보이는 모양: 허리·어깨·큰 주먹·발·눈 (충돌·질량 없음)
            if (visual.HasProperty("_Glossiness")) visual.SetFloat("_Glossiness", 0.35f);
            if (eyeMat == null)
            {
                eyeMat = new Material(visual) { name = "Eye_Mat" };
                if (eyeMat.HasProperty("_Color")) eyeMat.SetColor("_Color", new Color(0.08f, 0.08f, 0.1f));
                if (eyeMat.HasProperty("_BaseColor")) eyeMat.SetColor("_BaseColor", new Color(0.08f, 0.08f, 0.1f));
                if (eyeMat.HasProperty("_Glossiness")) eyeMat.SetFloat("_Glossiness", 0.8f);
            }
            Blob(Part.Chest, new Vector3(0f, 0.62f, 0f), new Vector3(0.62f, 0.40f, 0.58f), visual);
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -1f : 1f;
                Part upperArm = side == 0 ? Part.UpperArmL : Part.UpperArmR;
                Part lowerArm = side == 0 ? Part.LowerArmL : Part.LowerArmR;
                Part lowerLeg = side == 0 ? Part.LowerLegL : Part.LowerLegR;
                Blob(upperArm, new Vector3(0.41f * s, 1.07f, 0f), Vector3.one * 0.21f, visual);
                Blob(lowerArm, new Vector3(ChunkyShoulderX * s, ChunkyShoulderY - 0.27f, 0f), Vector3.one * 0.20f, visual);
                Blob(lowerArm, new Vector3(ChunkyShoulderX * s, ChunkyShoulderY - 0.55f, 0f), Vector3.one * 0.30f, visual);                 // 큰 주먹
                Blob(lowerLeg, new Vector3(0.14f * s, 0.04f, 0.06f), new Vector3(0.24f, 0.12f, 0.32f), visual);
                Blob(Part.Head, new Vector3(0.09f * s, 1.45f, 0.23f), new Vector3(0.07f, 0.09f, 0.04f), eyeMat);
            }
            if (UseSkin) RagdollSkin.ApplyChunky(this, color);
        }

        /// <summary>Chunky 체형에 매끈한 skinned 피부 사용 (false = 부위별 기본 도형)</summary>
        public static bool UseSkin = true;

        void Build(Color color)
        {
            var bodyMat = new PhysicsMaterial("RagdollBody")
            {
                dynamicFriction = 0.5f, staticFriction = 0.5f, bounciness = 0f
            };
            // 다리는 바닥에 걸리지 않게 마찰을 거의 없앤다. 실제 이동은 엉덩이에 주는 힘이 맡는다.
            var legMat = new PhysicsMaterial("RagdollLeg")
            {
                dynamicFriction = 0.05f, staticFriction = 0.05f, bounciness = 0f,
                frictionCombine = PhysicsMaterialCombine.Minimum
            };
            Material visual = null;

            // ── 몸통 ──  (위치는 루트 기준 로컬 좌표, 단위 m / kg)
            Sphere(Part.Hips, new Vector3(0f, 0.82f, 0f), 0.24f, 8f, bodyMat, color, ref visual);
            Capsule(Part.Chest, new Vector3(0f, 1.22f, 0f), 0.27f, 0.66f, 10f, bodyMat, color, ref visual);
            Sphere(Part.Head, new Vector3(0f, 1.74f, 0f), 0.21f, 3f, bodyMat, color, ref visual);

            // ── 팔다리 ── 왼쪽 = -X (캐릭터가 +Z를 볼 때)
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -1f : 1f;
                Part upperArm = side == 0 ? Part.UpperArmL : Part.UpperArmR;
                Part lowerArm = side == 0 ? Part.LowerArmL : Part.LowerArmR;
                Part upperLeg = side == 0 ? Part.UpperLegL : Part.UpperLegR;
                Part lowerLeg = side == 0 ? Part.LowerLegL : Part.LowerLegR;

                Capsule(upperArm, new Vector3(0.37f * s, 1.25f, 0f), 0.09f, 0.36f, 1.5f, bodyMat, color, ref visual);  // 어깨 y 1.43
                Capsule(lowerArm, new Vector3(0.37f * s, 0.89f, 0f), 0.095f, 0.38f, 1.5f, bodyMat, color, ref visual); // 팔꿈치 y 1.07
                Capsule(upperLeg, new Vector3(0.14f * s, 0.55f, 0f), 0.11f, 0.36f, 2.5f, legMat, color, ref visual);   // 고관절 y 0.73
                Capsule(lowerLeg, new Vector3(0.14f * s, 0.19f, 0f), 0.10f, 0.38f, 2.0f, legMat, color, ref visual);   // 무릎 y 0.37
            }

            // ── 관절 ── (spring, damper, X축 회전 한계, Y/Z축 회전 한계)
            Joint(Part.Chest, Part.Hips, new Vector3(0f, 0.92f, 0f), 1000f, 80f, 40f, 30f);
            Joint(Part.Head, Part.Chest, new Vector3(0f, 1.55f, 0f), 300f, 20f, 45f, 40f);
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -1f : 1f;
                Joint(side == 0 ? Part.UpperArmL : Part.UpperArmR, Part.Chest, new Vector3(0.37f * s, 1.43f, 0f), 300f, 20f, 175f, 90f);
                Joint(side == 0 ? Part.LowerArmL : Part.LowerArmR, side == 0 ? Part.UpperArmL : Part.UpperArmR, new Vector3(0.37f * s, 1.07f, 0f), 150f, 10f, -5f, 150f, 15f);
                Joint(side == 0 ? Part.UpperLegL : Part.UpperLegR, Part.Hips, new Vector3(0.14f * s, 0.73f, 0f), 600f, 40f, 100f, 35f);
                Joint(side == 0 ? Part.LowerLegL : Part.LowerLegR, side == 0 ? Part.UpperLegL : Part.UpperLegR, new Vector3(0.14f * s, 0.37f, 0f), 400f, 25f, -140f, 5f, 10f);
            }

            RestHipHeight = 0.84f;

            // 자기 몸끼리는 부딪히지 않게 한다 (관절 떨림 방지).
            colliders = GetComponentsInChildren<Collider>();
            for (int i = 0; i < colliders.Length; i++)
                for (int j = i + 1; j < colliders.Length; j++)
                    Physics.IgnoreCollision(colliders[i], colliders[j], true);

            TotalMass = 0f;
            foreach (var rb in bodies) TotalMass += rb.mass;

            AddVisuals(visual);
        }

        // ── 보이는 모양만 다듬기 (충돌·질량 없음 → 물리와 학습에는 영향 없음) ──
        static Material eyeMat;

        void AddVisuals(Material bodyVisual)
        {
            // 고무·점토 같은 살짝 반들거리는 재질
            if (bodyVisual.HasProperty("_Glossiness")) bodyVisual.SetFloat("_Glossiness", 0.35f);
            if (bodyVisual.HasProperty("_Smoothness")) bodyVisual.SetFloat("_Smoothness", 0.35f);
            if (eyeMat == null)
            {
                eyeMat = new Material(bodyVisual) { name = "Eye_Mat" };
                if (eyeMat.HasProperty("_BaseColor")) eyeMat.SetColor("_BaseColor", new Color(0.08f, 0.08f, 0.1f));
                if (eyeMat.HasProperty("_Color")) eyeMat.SetColor("_Color", new Color(0.08f, 0.08f, 0.1f));
                if (eyeMat.HasProperty("_Glossiness")) eyeMat.SetFloat("_Glossiness", 0.8f);
            }

            // 관절 틈을 메우는 둥근 덩어리. 아래쪽(자식) 부위에 붙여서 같이 움직인다.
            Blob(Part.Chest, new Vector3(0f, 0.95f, 0f), new Vector3(0.50f, 0.42f, 0.48f), bodyVisual);      // 허리
            Blob(Part.Head, new Vector3(0f, 1.56f, 0f), Vector3.one * 0.20f, bodyVisual);       // 목
            for (int side = 0; side < 2; side++)
            {
                float s = side == 0 ? -1f : 1f;
                Part upperArm = side == 0 ? Part.UpperArmL : Part.UpperArmR;
                Part lowerArm = side == 0 ? Part.LowerArmL : Part.LowerArmR;
                Part upperLeg = side == 0 ? Part.UpperLegL : Part.UpperLegR;
                Part lowerLeg = side == 0 ? Part.LowerLegL : Part.LowerLegR;
                Blob(upperArm, new Vector3(0.36f * s, 1.42f, 0f), Vector3.one * 0.185f, bodyVisual);   // 어깨
                Blob(lowerArm, new Vector3(0.37f * s, 1.07f, 0f), Vector3.one * 0.18f, bodyVisual);   // 팔꿈치
                Blob(lowerArm, new Vector3(0.37f * s, 0.70f, 0f), Vector3.one * 0.23f, bodyVisual);   // 손 (잡는 지점)
                Blob(upperLeg, new Vector3(0.14f * s, 0.73f, 0f), Vector3.one * 0.215f, bodyVisual);   // 골반
                Blob(lowerLeg, new Vector3(0.14f * s, 0.37f, 0f), Vector3.one * 0.20f, bodyVisual);   // 무릎
                Blob(lowerLeg, new Vector3(0.14f * s, 0.04f, 0.05f), new Vector3(0.21f, 0.12f, 0.30f), bodyVisual); // 발
                Blob(Part.Head, new Vector3(0.075f * s, 1.79f, 0.185f), new Vector3(0.06f, 0.075f, 0.04f), eyeMat); // 눈
            }
        }

        /// <summary>
        /// 부위에 보이기만 하는 구를 붙인다. rootLocalPos·size는 루트 기준 (부위의 늘어난 스케일을 상쇄한다).
        /// </summary>
        void Blob(Part part, Vector3 rootLocalPos, Vector3 size, Material mat)
        {
            var parent = bodies[(int)part].transform;
            Vector3 sc = parent.localScale;
            Vector3 inv = new Vector3(1f / sc.x, 1f / sc.y, 1f / sc.z);
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Visual";
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.Scale(rootLocalPos - restLocalPos[(int)part], inv);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.Scale(size, inv);
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        Rigidbody MakeBody(Part part, GameObject go, Vector3 localPos, float mass, Collider col, PhysicsMaterial mat, Color color, ref Material visual)
        {
            go.name = part.ToString();
            go.layer = FighterLayer;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            col.sharedMaterial = mat;

            var renderer = go.GetComponent<Renderer>();
            if (visual == null)
            {
                visual = new Material(renderer.sharedMaterial) { name = name + "_Mat" };
                if (visual.HasProperty("_BaseColor")) visual.SetColor("_BaseColor", color);
                if (visual.HasProperty("_Color")) visual.SetColor("_Color", color);
            }
            renderer.sharedMaterial = visual;

            var rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.linearDamping = 0.05f;
            rb.angularDamping = 0.5f;
            rb.maxAngularVelocity = 30f;
            rb.solverIterations = 12;
            rb.solverVelocityIterations = 4;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;

            bodies[(int)part] = rb;
            restLocalPos[(int)part] = localPos;
            return rb;
        }

        void Sphere(Part part, Vector3 localPos, float radius, float mass, PhysicsMaterial mat, Color color, ref Material visual)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.transform.localScale = Vector3.one * radius * 2f;
            MakeBody(part, go, localPos, mass, go.GetComponent<Collider>(), mat, color, ref visual);
        }

        void Capsule(Part part, Vector3 localPos, float radius, float length, float mass, PhysicsMaterial mat, Color color, ref Material visual)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Capsule); // 기본: 반지름 0.5, 길이 2, Y축 방향
            go.transform.localScale = new Vector3(radius * 2f, length * 0.5f, radius * 2f);
            MakeBody(part, go, localPos, mass, go.GetComponent<Collider>(), mat, color, ref visual);
        }

        void Joint(Part child, Part parent, Vector3 localAnchor, float spring, float damper, float limitX, float limitYZ)
            => Joint(child, parent, localAnchor, spring, damper, -limitX, limitX, limitYZ);

        void Joint(Part child, Part parent, Vector3 localAnchor, float spring, float damper, float lowX, float highX, float limitYZ)
        {
            var rb = bodies[(int)child];
            var j = rb.gameObject.AddComponent<ConfigurableJoint>();
            // 관절 좌표계 = 부위의 로컬 좌표계 (X = 좌우축, Y = 위). targetRotation 계산을 단순하게 하려는 설정.
            j.axis = Vector3.right;
            j.secondaryAxis = Vector3.up;
            j.anchor = rb.transform.InverseTransformPoint(transform.TransformPoint(localAnchor));
            j.autoConfigureConnectedAnchor = true;

            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Limited;
            j.lowAngularXLimit = new SoftJointLimit { limit = lowX };
            j.highAngularXLimit = new SoftJointLimit { limit = highX };
            j.angularYLimit = new SoftJointLimit { limit = limitYZ };
            j.angularZLimit = new SoftJointLimit { limit = limitYZ };

            j.rotationDriveMode = RotationDriveMode.Slerp;
            baseDrive[(int)child] = new Vector2(spring, damper);
            j.slerpDrive = new JointDrive { positionSpring = spring, positionDamper = damper, maximumForce = float.MaxValue };
            j.projectionMode = JointProjectionMode.PositionAndRotation;
            j.projectionDistance = 0.02f;
            j.projectionAngle = 180f;
            j.enableCollision = false;
            j.enablePreprocessing = false;

            j.connectedBody = bodies[(int)parent]; // 마지막에 연결해야 위 설정 기준으로 초기 자세가 잡힌다.
            joints[(int)child] = j;
        }

        /// <summary>몸무게를 배율만큼 바꾸고, 관절 힘도 같은 배율로 키워 움직이는 비율은 유지한다.</summary>
        public void ScaleMass(float m)
        {
            TotalMass = 0f;
            for (int i = 0; i < bodies.Length; i++)
            {
                if (bodies[i] == null) continue;
                bodies[i].mass *= m;
                TotalMass += bodies[i].mass;
                baseDrive[i] *= m;
            }
        }

        /// <summary>
        /// 관절 목표 자세를 정한다. offset은 "서 있는 기본 자세에서 부모 기준으로 얼마나 돌릴지" (부위 로컬 축 기준).
        /// 예: 팔을 앞으로 90도 = Quaternion.Euler(-90, 0, 0).  strength는 관절 힘 배율 (0이면 완전히 흐물).
        /// </summary>
        public void SetDrive(Part part, Quaternion offset, float strength)
        {
            var j = joints[(int)part];
            if (j == null) return;
            j.targetRotation = Quaternion.Inverse(offset);
            Vector2 d = baseDrive[(int)part];
            j.slerpDrive = new JointDrive
            {
                positionSpring = d.x * strength,
                positionDamper = d.y * Mathf.Max(strength, 0.15f),
                maximumForce = float.MaxValue
            };
        }

        /// <summary>모든 부위를 기본 자세로 순간이동시키고 속도를 0으로 만든다 (라운드 리셋·학습 에피소드 리셋용).</summary>
        public void ResetPose(Vector3 position, Quaternion rotation)
        {
            transform.SetPositionAndRotation(position, rotation);
            for (int i = 0; i < PartCount; i++)
            {
                var rb = bodies[i];
                Vector3 wp = transform.TransformPoint(restLocalPos[i]);
                rb.transform.SetPositionAndRotation(wp, rotation);
                rb.position = wp;
                rb.rotation = rotation;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
        }

        public bool Owns(Rigidbody rb) => rb != null && rb.transform.IsChildOf(transform);
    }
}
