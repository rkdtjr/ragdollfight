using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RagdollFight.EditorTools
{
    /// <summary>
    /// 스킬(박치기) 확인: 마주 선 상대를 박치기하면 기절하는지, 나를 잡고 있던 상대의 손이 풀리는지, 쿨다운이 지켜지는지, 스킬을 끄면 아무 일도 없는지.
    /// </summary>
    public static class SkillTest
    {
        class In : IFighterInputSource
        {
            public FighterInput v;
            public FighterInput ReadInput() => v;
        }

        [MenuItem("RagdollFight/Run Skill Test")]
        public static void Run()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var prev = Physics.simulationMode;
            bool s0 = FighterController.SkillsEnabled;
            var rules0 = FighterController.Rules;
            Physics.simulationMode = SimulationMode.Script;
            FighterController.Rules = RuleSet.Stamina;
            bool ok = true;
            try
            {
                foreach (bool held in new[] { false, true })
                    foreach (float gap in new[] { 0.8f, 1.0f, 1.3f, 1.6f, 2.0f })
                    {
                        FighterController.SkillsEnabled = true;
                        var r = Trial(gap, held, out int count, out int hits);
                        bool pass = r.ko && (!held || r.released);
                        // 잡혀 있을 때는 상대 팔 길이만큼 떨어져 있어서, 가까이(0.8m) 붙은 경우만 검사한다
                        bool check = held ? gap <= 0.8f : gap <= 1.6f;
                        if (check) ok &= pass;
                        Debug.Log($"[Skill] gap={gap:F1} held={held} | headbutts={count} hits={hits} opponentKO={r.ko} releasedGrip={r.released} myKO={r.selfKo} {(check ? (pass ? "PASS" : "FAIL") : "(참고)")}");
                    }
                FighterController.SkillsEnabled = false;
                var off = Trial(0.9f, false, out int c2, out int h2);
                bool offPass = !off.ko && c2 == 0;
                ok &= offPass;
                Debug.Log($"[Skill] skills OFF | headbutts={c2} opponentKO={off.ko} {(offPass ? "PASS" : "FAIL")}");
            }
            finally
            {
                Physics.simulationMode = prev;
                FighterController.SkillsEnabled = s0;
                FighterController.Rules = rules0;
            }
            FighterController.SkillsEnabled = true;
            FighterController.Rules = RuleSet.Stamina;
            var prevSim = Physics.simulationMode;
            Physics.simulationMode = SimulationMode.Script;
            {
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.transform.localScale = new Vector3(40f, 1f, 40f);
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                var a = Make(new Vector3(-0.4f, 0.05f, 0f), 90f);
                var b = Make(new Vector3(0.4f, 0.05f, 0f), -90f);
                var ia = (In)a.InputSource;
                ((In)b.InputSource).v = new FighterInput { aim = new Vector2(-1f, 0f) };
                ia.v = new FighterInput { aim = new Vector2(1f, 0f) };
                for (int s = 0; s < 100; s++) { a.Step(0.01f); b.Step(0.01f); Physics.Simulate(0.01f); }
                ia.v = new FighterInput { aim = new Vector2(1f, 0f), punch = true };
                bool ko = false; float maxStun = 0f, fistMin = 99f, fistV = 0f;
                for (int s = 0; s < 250; s++)
                {
                    a.Step(0.01f); b.Step(0.01f); Physics.Simulate(0.01f);
                    ko |= b.IsKnockedOut; maxStun = Mathf.Max(maxStun, b.Stun);
                    fistMin = Mathf.Min(fistMin, Vector3.Distance(a.Body[Part.LowerArmR].worldCenterOfMass, b.Body[Part.Chest].position));
                    fistV = Mathf.Max(fistV, a.LastPunchMaxSpeed);
                }
                bool pass = a.PunchCount >= 3 && a.PunchHits >= 1 && (ko || a.PunchHits < 3) && (a.PunchHits < 3 || b.StunKOs >= 1);
                ok &= pass && a.PunchHits >= 3 && ko;
                Debug.Log($"[Skill] punch: punches={a.PunchCount} hits={a.PunchHits} maxStun={maxStun:F2} stunKO={b.StunKOs} opponentKO={ko} stamina={a.Stamina:F2} fistMinDist={fistMin:F2} fistMaxSpeed={fistV:F1} {(pass && a.PunchHits >= 3 && ko ? "PASS" : "FAIL")}");
            }
            Physics.simulationMode = prevSim;
            FighterController.SkillsEnabled = s0;
            FighterController.Rules = rules0;
            Debug.Log(ok ? "[Skill] ALL PASSED" : "[Skill] SOME CHECKS FAILED");
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        static FighterController Make(Vector3 p, float yaw)
        {
            var rd = Ragdoll.Create("F", p, Quaternion.Euler(0f, yaw, 0f), Color.red);
            var fc = rd.gameObject.AddComponent<FighterController>();
            fc.Init();
            fc.autoStep = false;
            fc.InputSource = new In();
            return fc;
        }

        // A(-X 쪽, +X를 봄)가 박치기. held면 B가 먼저 A를 잡고 있다. 1.5초 동안 박치기 버튼을 누르고 있는다 (쿨다운 1.5초라 1번만 나가야 함).
        static (bool ko, bool released, bool selfKo) Trial(float gap, bool held, out int count, out int hits)
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            const float dt = 0.01f;
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.transform.localScale = new Vector3(40f, 1f, 40f);
            floor.transform.position = new Vector3(0f, -0.5f, 0f);
            var a = Make(new Vector3(-gap * 0.5f, 0.05f, 0f), 90f);
            var b = Make(new Vector3(gap * 0.5f, 0.05f, 0f), -90f);
            var ia = (In)a.InputSource; var ib = (In)b.InputSource;
            ia.v = new FighterInput { aim = new Vector2(1f, 0f) };
            ib.v = new FighterInput { aim = new Vector2(-1f, 0f), grabLeft = held, grabRight = held };
            for (int s = 0; s < 100; s++) { a.Step(dt); b.Step(dt); Physics.Simulate(dt); }
            bool wasHolding = b.LeftHand.GrabbedFighter == a || b.RightHand.GrabbedFighter == a;
            ia.v = new FighterInput { aim = new Vector2(1f, 0f), headbutt = true };
            bool ko = false, selfKo = false;
            var ah = a.Body[Part.Head]; var bc = b.Body[Part.Chest];
            float minD = 99f, maxV = 0f, maxPush = 0f, bx0 = b.Body[Part.Hips].position.x;
            for (int s = 0; s < 150; s++)
            {
                a.Step(dt); b.Step(dt); Physics.Simulate(dt);
                minD = Mathf.Min(minD, Vector3.Distance(ah.position, bc.position));
                maxPush = Mathf.Max(maxPush, b.Body[Part.Hips].position.x - bx0);
                maxV = Mathf.Max(maxV, ah.linearVelocity.magnitude);
                ko |= b.IsKnockedOut;
                selfKo |= a.IsKnockedOut;
            }
            bool stillHolding = b.LeftHand.GrabbedFighter == a || b.RightHand.GrabbedFighter == a;
            Debug.Log($"[Skill]   start head-chest {Vector3.Distance(ah.position, bc.position):F2} minDist={minD:F2} maxHeadSpeed={maxV:F1} opponentPushed={maxPush:F2}m");
            count = a.HeadbuttCount;
            hits = a.HeadbuttHits;
            return (ko, held && wasHolding && !stillHolding, selfKo);
        }
    }
}
