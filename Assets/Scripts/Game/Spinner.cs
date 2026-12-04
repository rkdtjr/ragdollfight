using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 회전 막대: 경기장 가운데를 축으로 도는 허리 높이 막대. 뛰어넘거나 피해야 한다.
    /// 키네마틱이라 손으로 잡을 수 없고, 호버 레이(GroundMask)에서 빠지는 레이어라 바닥으로 취급되지 않는다.
    /// </summary>
    public class Spinner : MonoBehaviour
    {
        /// <summary>Unity 내장 "Ignore Raycast" 레이어. 물리 충돌은 그대로 한다.</summary>
        public const int Layer = 2;
        public const float RampTime = 2f;

        public static bool Enabled;              // 기본 꺼짐 (기존 결과에 영향 없음)
        public static float Height = 0.8f;       // 막대 중심 높이 (m)
        public static float Speed = 1f;          // 최고 회전 속도 (rad/s)
        public static float Radius = 0.12f;      // 막대 반지름 (m)

        public bool autoStep = true;
        public Rigidbody Body { get; private set; }
        public float Angle { get; private set; } // 도
        public int Direction { get; private set; } = 1;
        /// <summary>지금 각속도 (rad/s, 부호 = 회전 방향)</summary>
        public float AngularVelocity => Direction * Speed * Mathf.Clamp01(time / RampTime);
        float time;

        public static Spinner Create(Transform parent, float arenaRadius)
        {
            var go = new GameObject("Spinner") { layer = Layer };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, Height, 0f);
            var s = go.AddComponent<Spinner>();
            s.Body = go.AddComponent<Rigidbody>();
            s.Body.isKinematic = true;
            s.Body.interpolation = RigidbodyInterpolation.Interpolate;

            float length = arenaRadius * 2f - 0.4f;
            var bar = GameObject.CreatePrimitive(PrimitiveType.Cylinder); // 겉모양은 원통, 기본 충돌체는 캡슐
            bar.name = "Bar";
            bar.layer = Layer;
            bar.transform.SetParent(go.transform, false);
            bar.transform.localRotation = Quaternion.Euler(0f, 0f, 90f); // 로컬 X축 방향으로 눕힌다
            bar.transform.localScale = new Vector3(Radius * 2f, length * 0.5f, Radius * 2f);
            bar.GetComponent<Collider>().sharedMaterial = new PhysicsMaterial("Spinner")
            {
                dynamicFriction = 0f, staticFriction = 0f, frictionCombine = PhysicsMaterialCombine.Minimum
            };
            var rend = bar.GetComponent<Renderer>();
            var m = new Material(rend.sharedMaterial);
            var color = new Color(0.95f, 0.3f, 0.55f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            rend.sharedMaterial = m;
            return s;
        }

        /// <summary>라운드 시작: 두 파이터를 잇는 축과 직각에서 멈춘 채 시작하고 서서히 빨라진다.</summary>
        public void ResetSpin(Vector3 spawnAxis, int direction)
        {
            Direction = direction;
            Angle = Mathf.Atan2(-spawnAxis.z, spawnAxis.x) * Mathf.Rad2Deg + 90f;
            time = 0f;
            var rot = Quaternion.Euler(0f, Angle, 0f);
            transform.rotation = rot;
            Body.rotation = rot;
        }

        public void Step(float dt)
        {
            time += dt;
            Angle += AngularVelocity * Mathf.Rad2Deg * dt;
            Body.MoveRotation(Quaternion.Euler(0f, Angle, 0f));
        }

        void FixedUpdate()
        {
            if (autoStep) Step(Time.fixedDeltaTime);
        }
    }
}
