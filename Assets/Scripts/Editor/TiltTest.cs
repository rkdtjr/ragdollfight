using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RagdollFight.EditorTools
{
    /// <summary>
    /// 기울어지는 바닥 확인 (스프링 세기별): 서 있는 위치에 따라 몇 도 기우는지, 서 있을 수 있는지,
    /// 둘이 마주 서면 평평한지, 가장자리 매달리기가 되는지, 바닥이 떨리지 않는지.
    /// </summary>
    public static class TiltTest
    {
        class In : IFighterInputSource
        {
            public FighterInput v;
            public FighterInput ReadInput() => v;
        }

        [MenuItem("RagdollFight/Run Tilt Test")]
        public static void Run()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var prev = Physics.simulationMode;
            float k0 = Arena.TiltSpring;
            bool e0 = Arena.TiltEnabled;
            var rules0 = FighterController.Rules;
            Physics.simulationMode = SimulationMode.Script;
            FighterController.Rules = RuleSet.Stamina;
            Arena.TiltEnabled = true;
            try
            {
                foreach (float k in new[] { 4000f, 7000f, 12000f })
                {
                    Arena.TiltSpring = k;
                    foreach (float r in new[] { 0f, 2f, 4f })
                    {
                        var t = Stand(new[] { new Vector3(r, 0.05f, 0f) });
                        Debug.Log($"[Tilt] k={k:F0} one fighter at r={r:F0} | tilt={t.tilt:F1}° jitter={t.jitter:F2}°/s hipY={t.hipY:F2} slid={t.slid:F2}m fell={t.fell}");
                    }
                    var two = Stand(new[] { new Vector3(-2f, 0.05f, 0f), new Vector3(2f, 0.05f, 0f) });
                    Debug.Log($"[Tilt] k={k:F0} two fighters at ±2 | tilt={two.tilt:F1}° jitter={two.jitter:F2}°/s");
                    var same = Stand(new[] { new Vector3(2.5f, 0.05f, -0.6f), new Vector3(3.5f, 0.05f, 0.6f) });
                    Debug.Log($"[Tilt] k={k:F0} two fighters on one side (r≈3) | tilt={same.tilt:F1}° slid={same.slid:F2}m fell={same.fell}");
                    Debug.Log($"[Tilt] k={k:F0} hang on edge | {Hang()}");
                }
            }
            finally
            {
                Physics.simulationMode = prev;
                Arena.TiltSpring = k0;
                Arena.TiltEnabled = e0;
                FighterController.Rules = rules0;
            }
        }

        static FighterController Make(Vector3 p, Quaternion rot)
        {
            var rd = Ragdoll.Create("F", p, rot, Color.red);
            var fc = rd.gameObject.AddComponent<FighterController>();
            fc.Init();
            fc.autoStep = false;
            fc.InputSource = new In();
            return fc;
        }

        // 가만히 6초 서 있기. 마지막 2초의 평균 기울기와 기울기 변화 속도(떨림), 첫 번째 파이터가 미끄러진 거리.
        static (float tilt, float jitter, float hipY, float slid, bool fell) Stand(Vector3[] spots)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            const float dt = 0.01f;
            var arena = Arena.Create(null, 5f);
            arena.ResetTilt();
            var fs = new FighterController[spots.Length];
            for (int i = 0; i < spots.Length; i++) fs[i] = Make(spots[i], Quaternion.identity);
            var hips = fs[0].Body[Part.Hips];
            Vector3 start = hips.position;
            float sum = 0f, jit = 0f, prevTilt = 0f;
            int n = 0;
            for (int s = 0; s < 600; s++)
            {
                foreach (var f in fs) f.Step(dt);
                Physics.Simulate(dt);
                float tilt = arena.TiltDeg;
                if (s >= 400) { sum += tilt; jit = Mathf.Max(jit, Mathf.Abs(tilt - prevTilt) / dt); n++; }
                prevTilt = tilt;
            }
            Vector3 d = hips.position - start;
            d.y = 0f;
            return (sum / n, jit, hips.position.y, d.magnitude, hips.position.y < -1.5f);
        }

        // 가장자리를 등지고 뒤로 걸어 떨어지며 가장자리를 잡는다 (물리 자가 테스트와 같은 방법)
        static string Hang()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            const float dt = 0.01f;
            var arena = Arena.Create(null, 5f);
            arena.ResetTilt();
            var fc = Make(new Vector3(4.5f, 0.05f, 0f), Quaternion.LookRotation(Vector3.left));
            var input = (In)fc.InputSource;
            for (int s = 0; s < 50; s++) { fc.Step(dt); Physics.Simulate(dt); }
            input.v = new FighterInput { move = new Vector2(1f, 0f), aim = new Vector2(-1f, 0f), grabLeft = true, grabRight = true };
            bool hung = false;
            float hangTime = 0f, maxTilt = 0f;
            for (int s = 0; s < 500; s++)
            {
                fc.Step(dt);
                Physics.Simulate(dt);
                if (!fc.IsGrounded) input.v = new FighterInput { aim = new Vector2(-1f, 0f), grabLeft = true, grabRight = true };
                if (fc.IsHanging) { hung = true; hangTime += dt; }
                maxTilt = Mathf.Max(maxTilt, arena.TiltDeg);
            }
            return $"hung={hung} hangTime={hangTime:F1}s/5s stillHanging={fc.IsHanging} maxTilt={maxTilt:F1}° hipY={fc.Body[Part.Hips].position.y:F2}";
        }
    }
}
