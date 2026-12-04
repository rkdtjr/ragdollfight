using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RagdollFight.EditorTools
{
    /// <summary>회전 막대 확인: 가만히 있으면 맞아서 밀리는지, 점프하면 넘을 수 있는지, 물리가 터지지 않는지 (높이 x 속도별).</summary>
    public static class SpinnerTest
    {
        class In : IFighterInputSource
        {
            public FighterInput v;
            public FighterInput ReadInput() => v;
        }

        [MenuItem("RagdollFight/Run Spinner Test")]
        public static void Run()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var prev = Physics.simulationMode;
            float h0 = Spinner.Height, s0 = Spinner.Speed;
            CheckObs();
            var rules0 = FighterController.Rules;
            Physics.simulationMode = SimulationMode.Script;
            FighterController.Rules = RuleSet.Stamina;
            try
            {
                foreach (float h in new[] { 0.6f, 0.7f, 0.8f, 0.9f, 1.0f })
                    foreach (float sp in new[] { 0.7f, 1f, 1.4f })
                    {
                        Spinner.Height = h;
                        Spinner.Speed = sp;
                        var idle = Trial(-1f);
                        string ok = "";
                        float best = 99f;
                        foreach (float lead in new[] { 0.1f, 0.2f, 0.3f, 0.4f, 0.5f, 0.6f })
                        {
                            var j = Trial(lead);
                            best = Mathf.Min(best, j.push);
                            if (j.push < 0.15f && j.hipY > 0.6f) ok += $"{lead:F1} ";
                        }
                        Debug.Log($"[Spinner] h={h:F1} speed={sp:F1} | idle: push={idle.push:F2}m minHip={idle.minHip:F2} maxSpeed={idle.maxV:F1} endHip={idle.hipY:F2} | jump clears at lead=[{ok}] bestPush={best:F2}m");
                    }
            }
            finally
            {
                Physics.simulationMode = prev;
                Spinner.Height = h0;
                Spinner.Speed = s0;
                FighterController.Rules = rules0;
            }
        }

        // 관측 검증: 경기장 전체를 돌려도 값이 같고(회전 불변), 막대를 180도 돌려도 같고, 90도 돌리면 달라야 한다.
        // 또 막대가 실제로 돌 때 관측 각도의 변화 방향이 각속도 부호와 항상 같은 관계여야 한다.
        static void CheckObs()
        {
            float rot = 0f, half = 0f, quarter = 9f;
            int signBad = 0;
            for (int k = 0; k < 500; k++)
            {
                float yaw = Random.Range(0f, 360f), bar = Random.Range(0f, 360f), w = k % 2 == 0 ? 1f : -1f;
                Quaternion Frame(float y) => Quaternion.Inverse(Quaternion.Euler(0f, y, 0f));
                Vector3 o = FighterAgent.SpinnerObs(Frame(yaw), bar, w);
                float extra = Random.Range(0f, 360f);
                rot = Mathf.Max(rot, (o - FighterAgent.SpinnerObs(Frame(yaw + extra), bar + extra, w)).magnitude);
                half = Mathf.Max(half, (o - FighterAgent.SpinnerObs(Frame(yaw), bar + 180f, w)).magnitude);
                quarter = Mathf.Min(quarter, (o - FighterAgent.SpinnerObs(Frame(yaw), bar + 90f, w)).magnitude);
                Vector3 n = FighterAgent.SpinnerObs(Frame(yaw), bar + w, w);
                float turn = o.y * n.x - o.x * n.y; // 2θ가 돈 방향
                if (turn * w >= 0f) signBad++;      // Unity 왼손 좌표계: yaw가 늘면 atan2(z, x)는 준다
            }
            bool ok = rot < 1e-3f && half < 1e-3f && quarter > 1.9f && signBad == 0;
            Debug.Log($"[Spinner] OBS {(ok ? "PASS" : "FAIL")} rotErr={rot:E1} halfErr={half:E1} quarterMin={quarter:F2} signBad={signBad}/500");
        }

        // 반지름 2.5 m(+X)에 세워 두고 막대가 한 번 지나갈 때까지. lead >= 0이면 막대가 닿기 lead초 전에 점프.
        static (float push, float minHip, float maxV, float hipY) Trial(float lead)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            const float dt = 0.01f;
            var arena = Arena.Create(null, 5f);
            var rd = Ragdoll.Create("F", new Vector3(2.5f, 0.05f, 0f), Quaternion.Euler(0f, -90f, 0f), Color.red);
            var fc = rd.gameObject.AddComponent<FighterController>();
            fc.Init();
            fc.autoStep = false;
            var input = new In();
            fc.InputSource = input;
            for (int s = 0; s < 100; s++) { fc.Step(dt); Physics.Simulate(dt); }
            var sp = Spinner.Create(arena.transform, 5f);
            sp.autoStep = false;
            sp.ResetSpin(Vector3.right, 1);
            var hips = rd[Part.Hips];
            Vector3 p0 = hips.position;
            float a0 = sp.Angle, maxV = 0f, minHip = 9f, push = 0f;
            bool jumped = false;
            for (int s = 0; s < 1500; s++)
            {
                float left = 90f - Mathf.Abs(sp.Angle - a0); // 막대가 파이터에 닿기까지 남은 각도
                if (left < -60f) break;
                input.v = default;
                if (lead >= 0f && !jumped && left <= Spinner.Speed * lead * Mathf.Rad2Deg)
                {
                    input.v = new FighterInput { jump = true };
                    jumped = true;
                }
                sp.Step(dt);
                fc.Step(dt);
                Physics.Simulate(dt);
                foreach (var rb in rd.bodies) maxV = Mathf.Max(maxV, rb.linearVelocity.magnitude);
                minHip = Mathf.Min(minHip, hips.position.y);
                Vector3 d = hips.position - p0;
                d.y = 0f;
                push = Mathf.Max(push, d.magnitude);
            }
            return (push, minHip, maxV, hips.position.y);
        }
    }
}
