using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RagdollFight.EditorTools
{
    /// <summary>
    /// 가장자리 막대 확인 (왕복 주기별): 막대 쪽 가장자리에 가만히 서 있으면 밀려 떨어지는지,
    /// 막대가 닿지 않는 안전 지대(시작 위치, 가운데)는 정말 안전한지, 물리가 터지지 않는지.
    /// </summary>
    public static class RimSweeperTest
    {
        static string worst = "";
        class In : IFighterInputSource
        {
            public FighterInput v;
            public FighterInput ReadInput() => v;
        }

        [MenuItem("RagdollFight/Run Rim Sweeper Test")]
        public static void Run()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var prev = Physics.simulationMode;
            float p0 = RimSweeper.Period;
            var rules0 = FighterController.Rules;
            Physics.simulationMode = SimulationMode.Script;
            FighterController.Rules = RuleSet.Stamina;
            try
            {
                // 축은 (0, 0, ±5). 시작 위치는 (±2, 0, 0). 막대의 처음 자리(x=0, z=±2.5~5)와 겹치지 않는 곳에 세운다.
                var spots = new (string name, Vector3 p)[]
                {
                    ("near pivot (x=1.2,z=4.2)", new Vector3(1.2f, 0.05f, 4.2f)),
                    ("swept edge (x=2,z=3.5)", new Vector3(2f, 0.05f, 3.5f)),
                    ("sweep tip (x=1.5,z=2.9)", new Vector3(1.5f, 0.05f, 2.9f)),
                    ("spawn (x=+2)", new Vector3(2f, 0.05f, 0f)),
                    ("center", new Vector3(0f, 0.05f, 0f)),
                    ("far edge (x=+4.3)", new Vector3(4.3f, 0.05f, 0f)),
                };
                foreach (float period in new[] { 4f, 5f, 6f })
                {
                    RimSweeper.Period = period;
                    foreach (var (name, p) in spots)
                    {
                        var r = Trial(p);
                        Debug.Log($"[Rim] period={period:F0}s {name,-24} | pushed={r.push:F2}m fellOff={(r.fell ? "YES" : "no")} maxSpeedOnArena={r.maxV:F1} ({worst}) minHip={r.minHip:F2}");
                    }
                }
            }
            finally
            {
                Physics.simulationMode = prev;
                RimSweeper.Period = p0;
                FighterController.Rules = rules0;
            }
        }

        // 10초 동안 가만히 서 있기
        static (float push, bool fell, float maxV, float minHip) Trial(Vector3 start)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            const float dt = 0.01f;
            var arena = Arena.Create(null, 5f);
            var rd = Ragdoll.Create("F", start, Quaternion.identity, Color.red);
            var fc = rd.gameObject.AddComponent<FighterController>();
            fc.Init();
            fc.autoStep = false;
            fc.InputSource = new In();
            for (int s = 0; s < 100; s++) { fc.Step(dt); Physics.Simulate(dt); }
            var sw = RimSweeper.Create(arena.transform, 5f);
            sw.autoStep = false;
            sw.ResetSweep(Vector3.right, 5f);
            var hips = rd[Part.Hips];
            Vector3 p0 = hips.position;
            float maxV = 0f, minHip = 9f, push = 0f;
            worst = "";
            for (int s = 0; s < 1000; s++)
            {
                sw.Step(dt);
                fc.Step(dt);
                Physics.Simulate(dt);
                if (hips.position.y > -0.2f)
                    for (int i = 0; i < rd.bodies.Length; i++)
                    {
                        float v = rd.bodies[i].linearVelocity.magnitude;
                        if (v > maxV) { maxV = v; worst = $"{(Part)i} t={s * dt:F2}s hipY={hips.position.y:F2}"; }
                    }
                minHip = Mathf.Min(minHip, hips.position.y);
                Vector3 d = hips.position - p0;
                d.y = 0f;
                push = Mathf.Max(push, d.magnitude);
            }
            return (push, minHip < -1.5f, maxV, minHip);
        }
    }
}
