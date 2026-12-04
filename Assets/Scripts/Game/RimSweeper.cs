using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 가장자리 막대: 원주 위 두 축(두 파이터를 잇는 선과 직각인 쪽, 서로 정반대)에서
    /// 반지름 절반 길이의 막대가 경기장 안쪽 반원을 왕복하며 쓴다. 두 막대는 박자가 엇갈린다.
    /// 높이·레이어·키네마틱 설정은 가운데 회전 막대(Spinner)와 같다 (잡을 수 없고 바닥으로 취급되지 않음).
    /// </summary>
    public class RimSweeper : MonoBehaviour
    {
        public static bool Enabled;               // 기본 꺼짐
        public static float Period = 5f;          // 한 번 왕복하는 시간 (초)
        public static float Amplitude = 80f;      // 안쪽 방향에서 좌우로 흔드는 각도 (도). 90이면 원주와 나란해질 때까지
        public static float LengthRatio = 0.5f;   // 막대 길이 = 반지름 x 이 비율
        public const float RampTime = 2f;

        public bool autoStep = true;
        readonly Rigidbody[] arms = new Rigidbody[2];
        readonly float[] inwardYaw = new float[2];
        float time;

        public static RimSweeper Create(Transform parent, float arenaRadius)
        {
            var go = new GameObject("RimSweeper");
            go.transform.SetParent(parent, false);
            var s = go.AddComponent<RimSweeper>();
            float length = arenaRadius * LengthRatio;
            for (int k = 0; k < 2; k++)
            {
                var pivot = new GameObject($"Pivot{k}") { layer = Spinner.Layer };
                pivot.transform.SetParent(go.transform, false);
                var rb = pivot.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.Interpolate;

                var bar = GameObject.CreatePrimitive(PrimitiveType.Cylinder); // 겉모양은 원통, 기본 충돌체는 캡슐
                bar.name = "Bar";
                bar.layer = Spinner.Layer;
                bar.transform.SetParent(pivot.transform, false);
                bar.transform.localRotation = Quaternion.Euler(0f, 0f, 90f); // 로컬 X축 방향으로 눕힌다
                bar.transform.localPosition = new Vector3(length * 0.5f, 0f, 0f); // 축에서 바깥이 아니라 막대 방향으로 뻗는다
                bar.transform.localScale = new Vector3(Spinner.Radius * 2f, length * 0.5f, Spinner.Radius * 2f);
                bar.GetComponent<Collider>().sharedMaterial = new PhysicsMaterial("Sweeper")
                {
                    dynamicFriction = 0f, staticFriction = 0f, frictionCombine = PhysicsMaterialCombine.Minimum
                };
                Tint(bar, new Color(0.95f, 0.55f, 0.15f));

                // 축 표시용 기둥 (충돌 없음)
                var post = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                post.name = "Post";
                Object.DestroyImmediate(post.GetComponent<Collider>());
                post.transform.SetParent(pivot.transform, false);
                post.transform.localPosition = new Vector3(0f, -Spinner.Height * 0.5f, 0f);
                post.transform.localScale = new Vector3(0.25f, Spinner.Height * 0.5f, 0.25f);
                Tint(post, new Color(0.4f, 0.4f, 0.45f));
                s.arms[k] = rb;
            }
            return s;
        }

        /// <summary>라운드 시작: 축을 두 파이터를 잇는 선(spawnAxis)과 직각인 원주 두 곳에 놓는다.</summary>
        public void ResetSweep(Vector3 spawnAxis, float arenaRadius)
        {
            Vector3 side = Vector3.Cross(Vector3.up, spawnAxis.normalized);
            for (int k = 0; k < 2; k++)
            {
                Vector3 dir = k == 0 ? side : -side;               // 중심 → 축 방향
                Vector3 pos = dir * arenaRadius + Vector3.up * Spinner.Height;
                Vector3 inward = -dir;
                inwardYaw[k] = Mathf.Atan2(-inward.z, inward.x) * Mathf.Rad2Deg; // 로컬 +X가 inward를 보게 하는 yaw
                arms[k].transform.localPosition = pos;
                arms[k].position = arms[k].transform.position;
            }
            time = 0f;
            Apply(true);
        }

        public void Step(float dt)
        {
            time += dt;
            Apply(false);
        }

        void Apply(bool teleport)
        {
            float ramp = Mathf.Clamp01(time / RampTime);
            float w = 2f * Mathf.PI / Period;
            for (int k = 0; k < 2; k++)
            {
                // 두 막대는 1/4 박자 엇갈린다 (한쪽이 끝에 있을 때 다른 쪽은 가운데를 지난다)
                float yaw = inwardYaw[k] + Amplitude * ramp * Mathf.Sin(w * time + k * Mathf.PI * 0.5f);
                var rot = transform.rotation * Quaternion.Euler(0f, yaw, 0f);
                if (teleport) { arms[k].transform.rotation = rot; arms[k].rotation = rot; }
                else arms[k].MoveRotation(rot);
            }
        }

        void FixedUpdate()
        {
            if (autoStep) Step(Time.fixedDeltaTime);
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
