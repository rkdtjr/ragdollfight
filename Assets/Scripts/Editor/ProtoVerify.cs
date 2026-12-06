using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor.SceneManagement;
using UnityEngine;
using RagdollFight.Proto;
using Random = UnityEngine.Random;

namespace RagdollFight.EditorTools
{
    /// <summary>
    /// 재설계 핵심 전제 검증 (docs/redesign-concept.md 7.1, 미검증 전제 A1·A2·I2).
    /// ProtoFighter(물리 원칙 적용)와 기존 FighterController(main, 스태미나 X 규칙)를 같은 시나리오로 측정.
    /// 커맨드라인: Unity -batchmode -nographics -projectPath . -executeMethod RagdollFight.EditorTools.ProtoVerify.Run -quit -logFile proto.log
    /// 결과: 로그의 "[Proto]" 줄
    /// </summary>
    public static class ProtoVerify
    {
        const float Dt = 0.01f;
        /// <summary>-protoPunchCap 1,1.5,2.5 : punch·duel 테스트를 펀치 구간 근력 배율별로 반복</summary>
        static float punchCap = -1f;
        /// <summary>-protoSet "a=1;b=2" : ProtoFighter 공개 필드를 테스트 전체에 덮어씀 (변형 비교용)</summary>
        static readonly List<(string k, string v)> overrides = new List<(string, string)>();
        /// <summary>-protoBody human|chunky</summary>
        static BodyShape bodyShape = BodyShape.Human;
        /// <summary>-botSet "a=1;b=2" : ProtoBot 공개 필드 덮어씀</summary>
        static readonly List<(System.Reflection.FieldInfo f, object v)> botOverrides = new List<(System.Reflection.FieldInfo, object)>();

        public static void Run()
        {
            var prevMode = Physics.simulationMode;
            var prevRules = FighterController.Rules;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Physics.simulationMode = SimulationMode.Script;
            Physics.defaultSolverIterations = 12;
            Physics.defaultSolverVelocityIterations = 4;
            Time.fixedDeltaTime = Dt;
            FighterController.Rules = RuleSet.Physics;
            Random.InitState(1234);
            string only = "";
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-protoTests") only = args[i + 1];
            bool Want(string n) => only == "" || only.Split(',').Contains(n);
            overrides.Clear();
            bodyShape = BodyShape.Human;
            botOverrides.Clear();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-botSet")
                    foreach (var kv in args[i + 1].Split(';').Where(x => x.Contains("=")))
                    {
                        var parts = kv.Split('=');
                        var fi = typeof(ProtoBot).GetField(parts[0].Trim());
                        if (fi == null) { Log("unknown bot field " + parts[0]); continue; }
                        botOverrides.Add((fi, float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)));
                        Log($"bot override {fi.Name}={parts[1]}");
                    }
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-protoBody" && args[i + 1].ToLower() == "chunky") { bodyShape = BodyShape.Chunky; Log("body=Chunky"); }
            // -bodySet "ChunkyShoulderX=0.42;ChunkyShoulderY=1.08" : Ragdoll 정적 치수 덮어쓰기 (배치 비교용)
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-bodySet")
                    foreach (var kv in args[i + 1].Split(';').Where(x => x.Contains("=")))
                    {
                        var parts = kv.Split('=');
                        var fi = typeof(Ragdoll).GetField(parts[0].Trim(), System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                        if (fi == null) { Log("unknown body field " + parts[0]); continue; }
                        fi.SetValue(null, float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture));
                        Log($"body override {fi.Name}={parts[1]}");
                    }
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-protoSet")
                    foreach (var kv in args[i + 1].Split(';').Where(x => x.Contains("=")))
                    {
                        var parts = kv.Split('=');
                        overrides.Add((parts[0].Trim(), parts[1].Trim()));
                    }
            try
            {
                if (Want("air")) TestAir();
                if (Want("stand")) TestStandWalk();
            if (Want("gait")) TestGait();
            if (Want("legik")) TestLegIK();
                if (Want("punchInPlace")) TestPunchInPlace();
                if (Want("impulse")) TestImpulse();
                if (Want("push")) TestSteadyPush();
                var caps = new List<float> { -1f };
                for (int i = 0; i < args.Length - 1; i++)
                    if (args[i] == "-protoPunchCap") caps = args[i + 1].Split(',').Select(x => float.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToList();
                foreach (float cap in caps)
                {
                    punchCap = cap;
                    if (cap > 0f) Log($"===== punchCapScale={cap} =====");
                    if (Want("punch")) TestPunchImpact();
                    if (Want("duelPunch")) TestDuel(useProto: true, punch: true);
                }
                punchCap = -1f;
                if (Want("punchDiag")) TestPunchDiag();
                if (Want("range")) TestPunchRange();
                if (Want("pshape")) TestPunchShape();
                if (Want("getupin")) TestGetUpInput();
                if (Want("ko")) TestKO();
                if (Want("stamina")) TestStamina();
                if (Want("grab")) TestGrab();
                if (Want("getup")) TestGetUp();
                if (Want("getupTrace")) TestGetUpTrace();
                if (Want("lift")) TestLift();
                if (Want("heldhit")) TestHeldHit();
                if (Want("hitreact")) TestHitReact();
                if (Want("pushreact")) TestPushReact();
                if (Want("moves")) TestMoves();
                if (Want("pose")) TestDirectPose();
                if (Want("drag")) TestDrag();
                if (Want("bots")) TestBots();
                if (Want("skill"))
                {
                    Transform root = null;
                    int games = 10;
                    foreach (var arg in Environment.GetCommandLineArgs()) if (arg.StartsWith("skillGames=")) games = int.Parse(arg.Substring(11));
                    foreach (var arg in Environment.GetCommandLineArgs()) if (arg.StartsWith("skillPolicies=")) ProtoSkill.Names = arg.Substring(14).Split(',');
                    ProtoSkill.League(
                        (pos, rot) => { var f = MakeProto(root, pos, rot); return (f.body, f.proto); },
                        fs => { foreach (var f in fs) f.Step(Dt); Physics.Simulate(Dt); },
                        _ => { root = NewRoot("skill"); Arena.Create(root, 3f); },
                        () => Destroy(root), Log, games, 3f, 30f, Dt);
                }
                if (Want("liftFloor")) TestLiftFloor();
                if (Want("duel"))
                {
                    TestDuel(useProto: false, punch: false);
                    TestDuel(useProto: true, punch: false);
                    TestDuel(useProto: true, punch: true);
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[Proto] EXCEPTION " + e);
            }
            finally
            {
                Physics.simulationMode = prevMode;
                FighterController.Rules = prevRules;
            }
            Log("DONE");
        }

        // ───────────────────────── 공통 ─────────────────────────

        static void Log(string s) => Debug.Log("[Proto] " + s);

        class Scripted : IFighterInputSource
        {
            public FighterInput value;
            public FighterInput ReadInput() => value;
        }

        /// <summary>시뮬레이션 대상 1명 (Proto 또는 기존 컨트롤러)</summary>
        class Fighter
        {
            public Ragdoll body;
            public ProtoFighter proto;
            public FighterController old;
            public Scripted oldInput;

            public void Step()
            {
                if (proto != null) proto.Step(Dt);
                else old.Step(Dt);
            }

            public void SetInput(Vector2 move, Vector2 aim, float pitch, bool l, bool r, bool raise = false)
            {
                if (proto != null) proto.Input = new ProtoInput { move = move, aim = aim, pitch = pitch, handL = l, handR = r, raise = raise };
                else oldInput.value = new FighterInput { move = move, aim = aim, armPitch = pitch, grabLeft = l, grabRight = r };
            }

            public Vector3 Com()
            {
                Vector3 s = Vector3.zero;
                foreach (var rb in body.bodies) s += rb.worldCenterOfMass * rb.mass;
                return s / body.TotalMass;
            }

            public Vector3 ComVel()
            {
                Vector3 s = Vector3.zero;
                foreach (var rb in body.bodies) s += rb.linearVelocity * rb.mass;
                return s / body.TotalMass;
            }

            public float Tilt => Vector3.Angle(body[Part.Chest].transform.up, Vector3.up);
            public float HipY => body[Part.Hips].position.y;
            public bool Fallen => proto != null ? proto.IsDown : (Tilt > 60f || HipY < 0.35f);
            public Rigidbody Chest => body[Part.Chest];
        }

        static Fighter MakeProto(Transform root, Vector3 pos, Quaternion rot, Action<ProtoFighter> cfg = null)
        {
            var rd = Ragdoll.Create("Proto", pos, rot, Color.red, root, bodyShape);
            var pf = rd.gameObject.AddComponent<ProtoFighter>();
            if (punchCap > 0f) pf.muscleCapScale = punchCap;
            foreach (var (k, v) in overrides) pf.ApplyParam(k, v);
            cfg?.Invoke(pf);
            pf.Init(rd);
            return new Fighter { body = rd, proto = pf };
        }

        static Fighter MakeOld(Transform root, Vector3 pos, Quaternion rot)
        {
            var rd = Ragdoll.Create("Old", pos, rot, Color.blue, root);
            var fc = rd.gameObject.AddComponent<FighterController>();
            fc.Init();
            fc.autoStep = false;
            var inp = new Scripted();
            fc.InputSource = inp;
            return new Fighter { body = rd, old = fc, oldInput = inp };
        }

        static Fighter Make(bool useProto, Transform root, Vector3 pos, Quaternion rot, Action<ProtoFighter> cfg = null)
            => useProto ? MakeProto(root, pos, rot, cfg) : MakeOld(root, pos, rot);

        static Transform NewRoot(string name) => new GameObject(name).transform;

        static void Floor(Transform root)
        {
            var f = GameObject.CreatePrimitive(PrimitiveType.Cube);
            f.transform.SetParent(root, false);
            f.transform.localScale = new Vector3(60f, 1f, 60f);
            f.transform.position = new Vector3(0f, -0.5f, 0f);
        }

        static void Sim(int steps, params Fighter[] fs)
        {
            for (int s = 0; s < steps; s++)
            {
                foreach (var f in fs) f.Step();
                Physics.Simulate(Dt);
            }
        }

        static void Destroy(Transform root) => UnityEngine.Object.DestroyImmediate(root.gameObject);

        static Vector2 RandDir() { float a = Random.Range(0f, Mathf.PI * 2f); return new Vector2(Mathf.Cos(a), Mathf.Sin(a)); }

        static string F(float v) => v.ToString("F2");

        // ───────────────────────── I2: 공중 운동량 ─────────────────────────

        static void TestAir()
        {
            foreach (bool useProto in new[] { true, false })
            {
                var dvs = new List<float>();
                for (int trial = 0; trial < 8; trial++)
                {
                    var root = NewRoot("air");
                    var f = Make(useProto, root, new Vector3(0f, 6f, 0f), Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                    Vector3 v0 = f.ComVel();
                    for (int s = 0; s < 60; s++)
                    {
                        if (s % 5 == 0)
                            f.SetInput(RandDir() * Random.Range(0f, 1f), RandDir(), Random.Range(-1f, 1f), Random.value < 0.5f, Random.value < 0.5f);
                        Sim(1, f);
                    }
                    Vector3 dv = f.ComVel() - v0;
                    dv.y = 0f;
                    dvs.Add(dv.magnitude);
                    Destroy(root);
                }
                Log($"air {(useProto ? "proto" : "old")}: COM horizontal |dv| after 0.6s random input: mean={F(dvs.Average())} max={F(dvs.Max())} m/s (n=8)");
            }
        }

        // ───────────────────────── 기본 동작 ─────────────────────────

        /// <summary>다리 IK 검증: 골반 고정 (kinematic), 목표 발 위치별 1초 뒤 발 위치 오차</summary>
        static void TestLegIK()
        {
            var root = NewRoot("ik");
            var f = MakeProto(root, new Vector3(0f, 0.6f, 0f), Quaternion.identity);
            var p = f.proto;
            p.Body[Part.Hips].isKinematic = true;
            p.Body[Part.Chest].isKinematic = true;
            var sb = new System.Text.StringBuilder();
            Vector3 hip = p.DebugHipJoint(0);
            Vector3 rest = p.DebugFootPoint(0);
            sb.Append($" hip={hip} restFoot={rest}");
            foreach (var off in new[] { new Vector3(0, 0.05f, 0), new Vector3(0, 0.1f, 0.12f), new Vector3(0, 0.05f, -0.12f), new Vector3(-0.08f, 0.05f, 0), new Vector3(0.06f, 0.05f, 0), new Vector3(0, 0.15f, 0.2f) })
            {
                Vector3 tgt = rest + off;
                for (int i = 0; i < 100; i++) { p.DebugLegIK(0, tgt, 1f); Physics.Simulate(Dt); }
                Vector3 e = p.DebugFootPoint(0) - tgt;
                sb.Append($" | off{off} err=({F(e.x)},{F(e.y)},{F(e.z)})");
            }
            Log($"legIK (left foot, hips fixed):{sb}");
            Destroy(root);
        }

        /// <summary>걸음 기반 이동 확인: 서기·걷기·방향 전환·밀림 회복 (걸음 수, 딛은 발 미끄러짐)</summary>
        static void TestGait()
        {
            {
                var root = NewRoot("gait");
                Floor(root);
                var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                var p = f.proto;
                f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                var trS = new System.Text.StringBuilder();
                for (int i = 0; i < 300; i++) { Sim(1, f); if (i % 10 == 0 && i < 120) trS.Append($" | {F(i * Dt)} st{p.Steps} {p.GaitDebug()}"); }
                Log($"gaitStandTrace:{trS}");
                string stand = $"hipY={F(f.HipY)} tilt={F(f.Tilt)} comSpeed={F(f.ComVel().magnitude)} steps={p.Steps} slip={F(p.FootSlip)} gait={p.GaitActive}";
                int st0 = p.Steps; float sl0 = p.FootSlip;
                float z0 = f.Com().z, maxTilt = 0f; bool fell = false;
                var tr = new System.Text.StringBuilder();
                f.SetInput(new Vector2(0f, 1f), Vector2.zero, 0f, false, false);
                for (int i = 0; i < 300; i++)
                {
                    Sim(1, f); maxTilt = Mathf.Max(maxTilt, f.Tilt); fell |= f.Fallen;
                    if (i % 10 == 0) if (i < 80 && i % 4 == 0) tr.Append($" | {F(i * Dt)} v{F(f.ComVel().z)} hip{f.HipY:F2} st{p.Steps} g{(p.GaitActive ? 1 : 0)} {p.GaitDebug()}");
                }
                string walk = $"dz={F(f.Com().z - z0)}m/3s maxTilt={F(maxTilt)} fell={fell} steps={p.Steps - st0} slip={F(p.FootSlip - sl0)}";
                f.SetInput(Vector2.zero, new Vector2(1f, 0f), 0f, false, false);
                Sim(150, f);
                float facingErr = Vector3.Angle(Vector3.ProjectOnPlane(f.Chest.transform.forward, Vector3.up), Vector3.right);
                f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                int st1 = p.Steps; Sim(200, f);
                Log($"gait: stand[{stand}] walk[{walk}] turnErr={F(facingErr)}deg stopSteps={p.Steps - st1} finalFallen={f.Fallen} finalTilt={F(f.Tilt)}");
                Log($"gaitTrace:{tr}");
                Destroy(root);
            }
            foreach (float j in new[] { 15f, 30f, 45f, 60f, 90f })
            {
                int fellN = 0; var steps = new List<int>(); var disp = new List<float>();
                for (int t = 0; t < 6; t++)
                {
                    var root = NewRoot("push");
                    Floor(root);
                    var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                    f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                    Sim(300, f);
                    int s0 = f.proto.Steps; Vector3 c0 = f.Com();
                    Vector2 dir = RandDir();
                    f.Chest.AddForce(new Vector3(dir.x, 0f, dir.y) * j, ForceMode.Impulse);
                    bool down = false;
                    for (int i = 0; i < 200; i++) { Sim(1, f); down |= f.proto.IsDown; }
                    if (down) fellN++;
                    steps.Add(f.proto.Steps - s0);
                    Vector3 dd = f.Com() - c0; dd.y = 0f; disp.Add(dd.magnitude);
                    Destroy(root);
                }
                Log($"gaitPush J={j}: fell={fellN}/6 steps={string.Join(",", steps)} disp={string.Join(",", disp.Select(F))}m");
            }
        }

        static void TestStandWalk()
        {
            foreach (float s in new[] { 0.10f, 0.15f, 0.25f })
            {
                var root = NewRoot("stand");
                Floor(root);
                var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity, p => p.supportHalfWidth = s);
                f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                Sim(300, f);
                string stand = $"hipY={F(f.HipY)} tilt={F(f.Tilt)} comSpeed={F(f.ComVel().magnitude)} sat={F(f.proto.TiltSaturation)}";
                float z0 = f.Com().z;
                float maxTilt = 0f; bool fell = false;
                f.SetInput(new Vector2(0f, 1f), Vector2.zero, 0f, false, false);
                for (int i = 0; i < 300; i++) { Sim(1, f); maxTilt = Mathf.Max(maxTilt, f.Tilt); fell |= f.Fallen; }
                string walk = $"dz={F(f.Com().z - z0)}m/3s maxTilt={F(maxTilt)} fell={fell}";
                f.SetInput(Vector2.zero, new Vector2(1f, 0f), 0f, false, false);
                Sim(150, f);
                float facingErr = Vector3.Angle(Vector3.ProjectOnPlane(f.Chest.transform.forward, Vector3.up), Vector3.right);
                f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                Sim(200, f);
                Log($"stand/walk s={s}: stand[{stand}] walk[{walk}] turnErr={F(facingErr)}deg finalFallen={f.Fallen}");
                Destroy(root);
            }
        }

        // ───────────────────────── I2: 제자리 펀치 ─────────────────────────

        static void TestPunchInPlace()
        {
            foreach (float arm in new[] { 4f, 6f, 10f })
            {
                var root = NewRoot("punchInPlace");
                Floor(root);
                var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity, p => { p.Controller.armStrikeEffort = Mathf.Clamp01(Mathf.Sqrt(arm / 11f)); p.staminaRegen = 10f; });
                f.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false);
                Sim(300, f);
                Vector3 c0 = f.Com();
                float maxDisp = 0f, maxSpeed = 0f, maxTilt = 0f; bool fell = false;
                for (int i = 0; i < 1000; i++)
                {
                    int phase = (i / 25) % 4; // R 탭, 쉼, L 탭, 쉼
                    bool tap = (i % 25) < 5;
                    f.SetInput(Vector2.zero, new Vector2(0f, 1f), 0.3f, phase == 2 && tap, phase == 0 && tap);
                    Sim(1, f);
                    Vector3 d = f.Com() - c0; d.y = 0f;
                    maxDisp = Mathf.Max(maxDisp, d.magnitude);
                    Vector3 v = f.ComVel(); v.y = 0f;
                    maxSpeed = Mathf.Max(maxSpeed, v.magnitude);
                    maxTilt = Mathf.Max(maxTilt, f.Tilt);
                    fell |= f.Fallen;
                }
                Vector3 fd = f.Com() - c0; fd.y = 0f;
                Log($"punchInPlace arm={arm}: 10s alternating punches: finalDisp={F(fd.magnitude)} maxDisp={F(maxDisp)} m, maxComSpeed={F(maxSpeed)} m/s, maxTilt={F(maxTilt)} fell={fell}");
                Destroy(root);
            }
        }

        // ───────────────────────── A1: 충격량·지속 밀기 반응 ─────────────────────────

        static readonly float[] Impulses = { 10f, 20f, 30f, 45f, 60f, 90f };

        static IEnumerable<(string name, bool proto, float s)> BalanceConfigs()
        {
            yield return ("proto s=0.15", true, 0.15f);
            yield return ("proto s=0.25", true, 0.25f);
            yield return ("old", false, 0f);
        }

        static void TestImpulse()
        {
            foreach (var cfg in BalanceConfigs())
            {
                var sb = new StringBuilder();
                foreach (float j in Impulses)
                {
                    var root = NewRoot("impulse");
                    Floor(root);
                    var f = Make(cfg.proto, root, new Vector3(0f, 0.02f, 0f), Quaternion.identity, p => p.supportHalfWidth = cfg.s);
                    f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                    Sim(300, f);
                    Vector3 h0 = f.body[Part.Hips].position;
                    f.Chest.AddForce(Vector3.forward * j, ForceMode.Impulse);
                    bool fell = false; float maxTilt = 0f;
                    for (int i = 0; i < 300; i++) { Sim(1, f); fell |= f.Fallen; maxTilt = Mathf.Max(maxTilt, f.Tilt); }
                    Vector3 dh = f.body[Part.Hips].position - h0; dh.y = 0f;
                    string code = !fell ? "stay" : (f.Fallen ? "FALL" : "fall>up");
                    sb.Append($" J{j}:{code}(tilt{maxTilt:F0},slide{dh.magnitude:F2})");
                    Destroy(root);
                }
                Log($"impulse {cfg.name}:{sb}");
            }
        }

        static readonly float[] PushForces = { 50f, 100f, 150f, 200f, 300f, 400f };

        static void TestSteadyPush()
        {
            foreach (var cfg in BalanceConfigs())
            {
                var sb = new StringBuilder();
                foreach (float force in PushForces)
                {
                    var root = NewRoot("push");
                    Floor(root);
                    var f = Make(cfg.proto, root, new Vector3(0f, 0.02f, 0f), Quaternion.identity, p => p.supportHalfWidth = cfg.s);
                    f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                    Sim(300, f);
                    Vector3 h0 = f.body[Part.Hips].position;
                    bool fell = false; float maxTilt = 0f;
                    for (int i = 0; i < 200; i++)
                    {
                        f.Chest.AddForce(Vector3.forward * force, ForceMode.Force);
                        Sim(1, f);
                        fell |= f.Fallen; maxTilt = Mathf.Max(maxTilt, f.Tilt);
                    }
                    Vector3 dh = f.body[Part.Hips].position - h0; dh.y = 0f;
                    Sim(200, f);
                    string code = fell ? (f.Fallen ? "FALL" : "fall>up") : (dh.magnitude > 0.3f ? "slide" : "hold");
                    sb.Append($" F{force}:{code}(tilt{maxTilt:F0},slide{dh.magnitude:F2})");
                    Destroy(root);
                }
                Log($"push {cfg.name}:{sb}");
            }
        }

        // ───────────────────────── A2: 펀치 충격량·닿는 순간 속도 ─────────────────────────

        static void NoKO(ProtoFighter p) { p.koImpulseMin = 1e6f; }

        static void TestPunchImpact()
        {
            foreach (bool aa in new[] { true, false })
            foreach (float aimErr in new[] { 0f, 20f })
            foreach (float arm in new[] { 6f })
            {
                var rows = new List<string>();
                var js = new List<float>();
                var ratios = new List<float>();
                Vector2 aimV = new Vector2(Mathf.Sin(aimErr * Mathf.Deg2Rad), Mathf.Cos(aimErr * Mathf.Deg2Rad));
                foreach (float d in new[] { 0.5f, 0.6f, 0.7f, 0.85f, 1.0f })
                    foreach (float pitch in new[] { 0f, 0.35f })
                    {
                        var root = NewRoot("punch");
                        Floor(root);
                        var atk = MakeProto(root, new Vector3(0f, 0.02f, -d), Quaternion.identity, p => { p.Controller.armStrikeEffort = Mathf.Clamp01(Mathf.Sqrt(arm / 11f)); p.Controller.autoAim = aa; });
                        var tgt = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f), NoKO);
                        atk.proto.Opponent = tgt.proto; tgt.proto.Opponent = atk.proto;
                        atk.SetInput(Vector2.zero, new Vector2(0f, 1f), pitch, false, false);
                        tgt.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                        Sim(200, atk, tgt);
                        tgt.proto.HeadHits.Clear();
                        Vector3 c0 = atk.Com();
                        var fore = atk.body[Part.LowerArmR];
                        float peak = 0f, prevFist = 0f, atContact = -1f;
                        for (int i = 0; i < 80; i++)
                        {
                            atk.SetInput(Vector2.zero, aimV, pitch, false, i < 5);
                            Sim(1, atk, tgt);
                            float fs = fore.GetPointVelocity(atk.proto.FistTip(false)).magnitude;
                            tgt.proto.ResolveHeadContact();
                            if (atContact < 0f && tgt.proto.HeadHits.Any(h => h.byStrike && h.impulse > 0.3f)) atContact = prevFist;
                            peak = Mathf.Max(peak, fs);
                            prevFist = fs;
                        }
                        Vector3 disp = atk.Com() - c0; disp.y = 0f;
                        var armHits = tgt.proto.HeadHits.Where(h => h.byStrike && h.impulse > 0.3f).ToList();
                        float maxJ = armHits.Count > 0 ? armHits.Max(h => h.impulse) : 0f;
                        float maxRel = armHits.Count > 0 ? armHits.Max(h => h.relSpeed) : 0f;
                        if (armHits.Count > 0) { js.Add(maxJ); ratios.Add(atContact / Mathf.Max(peak, 1e-3f)); }
                        rows.Add($"d{d}/p{pitch}:hit={armHits.Count > 0},J={F(maxJ)},rel={F(maxRel)},fistPeak={F(peak)},fistAtContact={F(atContact)},atkDisp={F(disp.magnitude)}");
                        Destroy(root);
                    }
                string sum = js.Count > 0 ? $"hits={js.Count}/10 J p50={F(Pct(js, 0.5f))} min={F(js.Min())} max={F(js.Max())} contact/peak p50={F(Pct(ratios, 0.5f))}" : "hits=0/10";
                Log($"punchImpact autoAim={aa} aimErr={aimErr} punch={arm}: {sum} | " + string.Join(" | ", rows));
            }
        }

        static Vector3 Momentum(Fighter f)
        {
            Vector3 s = Vector3.zero;
            foreach (var rb in f.body.bodies) s += rb.linearVelocity * rb.mass;
            return s;
        }

        static void TestPunchDiag()
        {
            foreach (var mode in new[] { CollisionDetectionMode.ContinuousSpeculative, CollisionDetectionMode.Discrete, CollisionDetectionMode.ContinuousDynamic })
            {
                var root = NewRoot("diag");
                Floor(root);
                var atk = MakeProto(root, new Vector3(0f, 0.02f, -0.7f), Quaternion.identity);
                var tgt = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f), NoKO);
                foreach (var rb in atk.body.bodies) rb.collisionDetectionMode = mode;
                foreach (var rb in tgt.body.bodies) rb.collisionDetectionMode = mode;
                atk.proto.Opponent = tgt.proto; tgt.proto.Opponent = atk.proto;
                atk.SetInput(Vector2.zero, new Vector2(0f, 1f), 0.35f, false, false);
                tgt.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                Sim(200, atk, tgt);
                tgt.proto.HeadHits.Clear();
                var head = tgt.body[Part.Head];
                var fore = atk.body[Part.LowerArmR];
                var sb = new StringBuilder();
                float maxHeadDv = 0f, sumTgtDp = 0f;
                Vector3 p0 = Momentum(tgt);
                for (int i = 0; i < 40; i++)
                {
                    atk.SetInput(Vector2.zero, new Vector2(0f, 1f), 0.35f, false, i < 5);
                    int n0 = tgt.proto.HeadHits.Count;
                    Vector3 vh0 = head.linearVelocity, pt0 = Momentum(tgt);
                    float vf0 = fore.GetPointVelocity(atk.proto.FistTip(false)).magnitude;
                    Sim(1, atk, tgt);
                    Vector3 dvh = head.linearVelocity - vh0 - Physics.gravity * Dt;
                    Vector3 dpt = Momentum(tgt) - pt0; dpt.y = 0f;
                    maxHeadDv = Mathf.Max(maxHeadDv, dvh.magnitude);
                    tgt.proto.ResolveHeadContact();
                    var newHits = tgt.proto.HeadHits.Skip(n0).Where(h => h.fromFighter).ToList();
                    Vector3 tip = atk.proto.FistTip(false) - head.position;
                    if (i >= 8 && i <= 24)
                        sb.Append($" t{i}:fist={F(vf0)},rel=({F(tip.x)},{F(tip.y)},{F(tip.z)}),headDv={F(dvh.magnitude)},tgtDpH={F(dpt.magnitude)}" +
                                  (newHits.Count > 0 ? "[" + string.Join(";", newHits.Select(h => $"{h.by}{(h.enter ? "E" : "S")}J{F(h.impulse)}col{F(h.colImpulse)}r{F(h.relSpeed)}")) + "]" : ""));
                }
                Vector3 dpTot = Momentum(tgt) - p0; dpTot.y = 0f;
                Log($"punchDiag {mode}: maxHeadDvPerStep={F(maxHeadDv)} m/s, tgtHorizMomentumChange(0.4s)={F(dpTot.magnitude)} N·s |{sb}");
                Destroy(root);
            }
        }

        // ───────────────────────── 펀치 유효 사거리 ─────────────────────────

        /// <summary>펀치 팔 모양 추적: 상대 있음(0.8 m, 맞음) / 없음(헛펀치). 0.02 s마다 단계·팔꿈치 굽힘·주먹 위치(어깨 기준 앞/위)</summary>
        static void TestPunchShape()
        {
            foreach (float d in new[] { 0.8f, 0.55f, -1f })
            {
                var root = NewRoot("pshape");
                Floor(root);
                var atk = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                Fighter tgt = null;
                if (d > 0f)
                {
                    tgt = MakeProto(root, new Vector3(0f, 0.02f, d), Quaternion.Euler(0f, 180f, 0f), NoKO);
                    atk.proto.Opponent = tgt.proto; tgt.proto.Opponent = atk.proto;
                    tgt.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                }
                atk.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false);
                if (tgt != null) Sim(200, atk, tgt); else Sim(200, atk);
                var sb = new StringBuilder();
                var b = atk.body;
                for (int i = 0; i < 40; i++)
                {
                    atk.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, i < 5);
                    if (tgt != null) Sim(1, atk, tgt); else Sim(1, atk);
                    if (i % 2 == 0)
                    {
                        var up = b[Part.UpperArmR].transform; var lo = b[Part.LowerArmR].transform;
                        float bend = Vector3.Angle(-up.up, -lo.up);
                        Vector3 sh = up.TransformPoint(b.joints[(int)Part.UpperArmR].anchor);
                        Vector3 fist = lo.position - lo.up * 0.2f;
                        Vector3 r = fist - sh;
                        sb.Append($" | {F(i * Dt)} {atk.proto.PhaseR} bend{bend:F0} fwd{F(r.z)} up{F(r.y)}");
                    }
                }
                Log($"punchShape {(d > 0 ? "hit d=" + d : "whiff")}:{sb}");
                Destroy(root);
            }
        }

        static void TestPunchRange()
        {
            const float effectiveJ = 0.8f;
            foreach (bool adjust in new[] { false, true })
            foreach (float aimErr in new[] { 0f, 20f })
            {
                var sb = new StringBuilder();
                float lo = -1f, hi = -1f;
                int effective = 0, total = 0;
                Vector2 aimV = new Vector2(Mathf.Sin(aimErr * Mathf.Deg2Rad), Mathf.Cos(aimErr * Mathf.Deg2Rad));
                for (float d = 0.45f; d <= 1.151f; d += 0.05f)
                {
                    float best = 0f; string bestBy = "";
                    var jsAt = new List<string>();
                    foreach (float pitch in new[] { 0f, 0.35f })
                    {
                        var root = NewRoot("range");
                        Floor(root);
                        var atk = MakeProto(root, new Vector3(0f, 0.02f, -d), Quaternion.identity, p => p.Controller.enableReachAdjust = adjust);
                        var tgt = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f), NoKO);
                        atk.proto.Opponent = tgt.proto; tgt.proto.Opponent = atk.proto;
                        atk.SetInput(Vector2.zero, aimV, pitch, false, false);
                        tgt.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                        Sim(200, atk, tgt);
                        tgt.proto.HeadHits.Clear();
                        Vector3 c0 = atk.Com();
                        for (int i = 0; i < 60; i++)
                        {
                            atk.SetInput(Vector2.zero, aimV, pitch, false, i < 5);
                            Sim(1, atk, tgt);
                            tgt.proto.ResolveHeadContact();
                        }
                        float j = tgt.proto.HeadHits.Where(h => h.byStrike).Select(h => h.impulse).DefaultIfEmpty(0f).Max();
                        total++;
                        if (j >= effectiveJ) effective++;
                        Vector3 disp = atk.Com() - c0; disp.y = 0f;
                        jsAt.Add($"{F(j)}");
                        if (j > best) { best = j; bestBy = $"step{F(disp.magnitude)}"; }
                        Destroy(root);
                    }
                    if (best >= effectiveJ) { if (lo < 0f) lo = d; hi = d; }
                    sb.Append($" d{d:F2}:{string.Join("/", jsAt)}");
                }
                Log($"range adjust={adjust} aimErr={aimErr}: effective(J>={effectiveJ}) {effective}/{total}, range {(lo < 0 ? "-" : $"{lo:F2}~{hi:F2} m")} | J(pitch0/pitch0.35):{sb}");
            }
        }

        // ───────────────────────── KO까지 타격 수 ─────────────────────────

        static void TestKO()
        {
            foreach (float d in new[] { 0.6f, 0.75f })
            {
                var root = NewRoot("ko");
                Floor(root);
                var atk = MakeProto(root, new Vector3(0f, 0.02f, -d), Quaternion.identity);
                var tgt = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f));
                atk.proto.Opponent = tgt.proto; tgt.proto.Opponent = atk.proto;
                atk.SetInput(Vector2.zero, new Vector2(0f, 1f), 0.35f, false, false);
                tgt.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                Sim(200, atk, tgt);
                tgt.proto.HeadHits.Clear();
                int punches = 0, koAtPunch = -1;
                float koT = -1f, upT = -1f;
                var perHit = new List<string>();
                int lastClean = 0;
                for (int i = 0; i < 1200; i++)
                {
                    bool tap = (i % 50) < 5 && koAtPunch < 0;
                    bool right = ((i / 50) % 2) == 0;
                    if (i % 50 == 0 && koAtPunch < 0) punches++;
                    // 공격자는 거리 유지 (밀려나면 다가감)
                    Vector3 dd = tgt.body[Part.Hips].position - atk.body[Part.Hips].position; dd.y = 0f;
                    Vector2 mv = dd.magnitude > d + 0.1f ? new Vector2(dd.x, dd.z).normalized * 0.5f : Vector2.zero;
                    atk.SetInput(mv, new Vector2(dd.x, dd.z).normalized, 0.35f, tap && !right, tap && right);
                    tgt.SetInput(Vector2.zero, new Vector2(-dd.x, -dd.z).normalized, 0f, false, false);
                    Sim(1, atk, tgt);
                    if (tgt.proto.CleanHitsTaken > lastClean)
                    {
                        lastClean = tgt.proto.CleanHitsTaken;
                        var h = tgt.proto.HeadHits.Where(x => x.fromFighter).OrderByDescending(x => x.time).ThenByDescending(x => x.impulse).First();
                        perHit.Add($"{F(h.impulse)}/{F(tgt.proto.Concussion)}");
                    }
                    if (koAtPunch < 0 && tgt.proto.State == BodyState.KO) { koAtPunch = punches; koT = i * Dt; }
                    if (koT > 0f && upT < 0f && tgt.proto.GetUpCount > 0) { upT = i * Dt - koT; break; }
                }
                var sj = new List<float>(); float lt = -1f;
                foreach (var x in tgt.proto.HeadHits.Where(x => x.byStrike))
                    if (x.time - lt > 0.15f) { sj.Add(x.impulse); lt = x.time; }
                    else if (sj.Count > 0) sj[sj.Count - 1] = Mathf.Max(sj[sj.Count - 1], x.impulse);
                int strikeHits = sj.Count(x => x > 0.3f);
                perHit.Insert(0, "strikeJ=[" + string.Join(",", sj.Select(F)) + "] clean:");
                Log($"ko d={d}: strikeHeadHits={strikeHits}, punchesToKO={(koAtPunch < 0 ? "none(>" + punches + ")" : koAtPunch.ToString())}, cleanHits={tgt.proto.CleanHitsTaken}, koDuration={F(tgt.proto.LastKoDuration)}s, koToStanding={(upT < 0 ? "-" : F(upT))}s, getUpPhase={F(tgt.proto.LastGetUpDuration)}s, tgtFalls={tgt.proto.FallCount} | hits(J/concussion): {string.Join(" ", perHit)}");
                Destroy(root);
            }
        }

        // ───────────────────────── 스태미나 (잡기 한정, 균형 무관) ─────────────────────────

        static void TestStamina()
        {
            foreach (int handsN in new[] { 1, 2 })
            {
                var root = NewRoot("stamina");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, -0.6f), Quaternion.identity);
                var b = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f));
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false);
                b.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                Sim(200, a, b);
                float gripT = -1f, releaseT = -1f, maxSatGrip = 0f, maxSatFree = 0f, maxTiltA = 0f;
                for (int i = 0; i < 300; i++) { Sim(1, a, b); maxSatFree = Mathf.Max(maxSatFree, a.proto.TiltSaturation); }
                for (int i = 0; i < 1500; i++)
                {
                    // 잡은 뒤 뒤로 당김 (b를 끌어오기)
                    bool gripping = a.proto.GripCount > 0;
                    Vector2 mv = gripping ? new Vector2(0f, -0.6f) : Vector2.zero;
                    a.SetInput(mv, new Vector2(0f, 1f), 0f, handsN == 2, true);
                    Sim(1, a, b);
                    if (gripT < 0f && a.proto.GripCount == handsN) gripT = i * Dt;
                    if (gripT >= 0f && releaseT < 0f)
                    {
                        maxSatGrip = Mathf.Max(maxSatGrip, a.proto.TiltSaturation);
                        maxTiltA = Mathf.Max(maxTiltA, a.Tilt);
                        if (a.proto.GripCount == 0) { releaseT = i * Dt; break; }
                    }
                }
                Log($"stamina hands={handsN}: gripAt={F(gripT)}s, releasedAfter={(releaseT < 0 ? "-" : F(releaseT - gripT))}s, forcedReleases={a.proto.ForcedReleases}, exhausted={a.proto.Exhausted}, stamina={F(a.proto.Stamina)}, a.tiltSat free/grip max={F(maxSatFree)}/{F(maxSatGrip)}, a.maxTilt={F(maxTiltA)}, a.fell={a.proto.FallCount}, b.fell={b.proto.FallCount}");
                Destroy(root);
            }
        }

        // ───────────────────────── 잡기 (끌림) ─────────────────────────

        static void TestGrab()
        {
            foreach (float attract in new[] { 0f, 0.35f })
            {
                var row = new List<string>();
                foreach (float d in new[] { 0.5f, 0.65f, 0.8f, 0.95f })
                    foreach (float pitch in new[] { -0.3f, 0f, 0.35f })
                    {
                        var root = NewRoot("grab");
                        Floor(root);
                        var a = MakeProto(root, new Vector3(0f, 0.02f, -d), Quaternion.identity, p => p.Controller.grabAttractDist = attract);
                        var b = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f), NoKO);
                        a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                        a.SetInput(Vector2.zero, new Vector2(0f, 1f), pitch, false, false);
                        b.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                        Sim(200, a, b);
                        float t = -1f;
                        for (int i = 0; i < 150; i++)
                        {
                            a.SetInput(Vector2.zero, new Vector2(0f, 1f), pitch, false, true);
                            Sim(1, a, b);
                            if (a.proto.IsGripping(b.proto)) { t = i * Dt; break; }
                        }
                        row.Add($"d{d}/p{pitch}:{(t < 0 ? "-" : F(t))}");
                        Destroy(root);
                    }
                int ok = row.Count(r => !r.EndsWith(":-"));
                Log($"grab attract={attract}: success={ok}/{row.Count} (time to grip, s) | {string.Join(" ", row)}");
            }
        }

        // ───────────────────────── 넘어짐 → 기립 ─────────────────────────

        /// <summary>두 손으로 잡고 만세 → 상대가 들리는지, 들고 걸은 뒤 놓으면 날아가는지 (별도 들기·던지기 코드 없음)</summary>
        /// <summary>누운 KO 상대: 한 손 잡기 → 두 손 + 만세 3초. 손 수·상대 높이·내 기울기·스태미나·joint 파괴 추적</summary>
        static void TestLiftFloor()
        {
            for (int t = 0; t < 3; t++)
            {
                var root = NewRoot("liftFloor");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, -0.7f), Quaternion.identity);
                var b = MakeProto(root, new Vector3(Random.Range(-0.1f, 0.1f), 0.02f, 0.2f), Quaternion.Euler(0f, 180f + Random.Range(-30f, 30f), 0f), NoKO);
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                b.proto.koBaseTime = b.proto.koMaxTime = 30f;
                Sim(100, a, b);
                b.proto.ForceKO();
                Sim(200, a, b);
                float gripT = -1f;
                for (int i = 0; i < 300 && a.proto.GripCount == 0; i++)
                {
                    Vector3 d = b.Com() - a.Com(); d.y = 0f;
                    a.SetInput(d.magnitude > 0.55f ? new Vector2(d.x, d.z).normalized * 0.6f : Vector2.zero, new Vector2(d.x, d.z).normalized, -0.3f, false, true);
                    Sim(1, a, b);
                    gripT = i * Dt;
                }
                var tr = new StringBuilder();
                int breaks = 0, prevG = a.proto.GripCount;
                for (int i = 0; i < 300; i++)
                {
                    Vector3 d = b.Com() - a.Com(); d.y = 0f;
                    bool up = a.proto.FeetGrounded && a.proto.HipTilt < 60f;
                    a.SetInput(Vector2.zero, new Vector2(d.x, d.z).normalized, 0f, true, true, up);
                    Sim(1, a, b);
                    if (a.proto.GripCount < prevG) { breaks++; tr.Append($" [LOST@{F(i * Dt)} sta{F(a.proto.Stamina)} exh{a.proto.Exhausted}]"); }
                    prevG = a.proto.GripCount;
                    if (i % 25 == 0) tr.Append($"\n    t{F(i * Dt)} grips{a.proto.GripCount} lifting{(a.proto.IsLifting ? 1 : 0)} up{(up ? 1 : 0)} bComY{F(b.Com().y)} aHipTilt{F(a.proto.HipTilt)} aTilt{F(a.Tilt)} aFeet{(a.proto.FeetGrounded ? 1 : 0)} sta{F(a.proto.Stamina)} handR({F(a.proto.FistTip(false).y)}) handL({F(a.proto.FistTip(true).y)}) L:{a.proto.DebugHand(true)} R:{a.proto.DebugHand(false)}");
                }
                Log($"liftFloor #{t}: grip1At={F(gripT)}s, end grips={a.proto.GripCount} bComY={F(b.Com().y)} lost={breaks}{tr}");
                Destroy(root);
            }
        }

        /// <summary>룰 봇 대 룰 봇: 반지름 3 m 경기장, 30초 × 12판. 링아웃·KO·끌기·들기·놓기 횟수, 모드별 시간</summary>
        static void TestBots()
        {
            const int trials = 12, steps = 3000;
            const float R = 3f;
            int outA = 0, outB = 0, outBoth = 0, none = 0, kos = 0, drags = 0, lifts = 0, releases = 0, falls = 0, forced = 0, breaks = 0, hitFalls = 0, punches = 0;
            float downT = 0f, simT = 0f, comPath = 0f;
            // 몸통 움직임 (둘 다 Fight 모드·서 있음): 가슴 기울기, 가슴-골반 상대각, 가슴 각속도, 쌍 이동 속도
            var chestTilt = new List<float>(); var chestRel = new List<float>(); var chestW = new List<float>(); float fightPath = 0f, fightT = 0f;
            var modeT = new Dictionary<ProtoBot.Mode, float>();
            var modeFalls = new Dictionary<string, int>();
            var modeEnter = new Dictionary<string, int>();
            var transitions = new Dictionary<string, int>();
            var outcomes = new StringBuilder();
            for (int t = 0; t < trials; t++)
            {
                var root = NewRoot("bots");
                var arena = Arena.Create(root, R);
                var a = MakeProto(root, new Vector3(-0.9f, 0.02f, Random.Range(-0.2f, 0.2f)), Quaternion.Euler(0f, 90f, 0f));
                var b = MakeProto(root, new Vector3(0.9f, 0.02f, Random.Range(-0.2f, 0.2f)), Quaternion.Euler(0f, -90f, 0f));
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                var bots = new[] { new ProtoBot(a.proto, b.proto, Vector3.zero, R, 100 + t), new ProtoBot(b.proto, a.proto, Vector3.zero, R, 200 + t) };
                foreach (var bt in bots) foreach (var (fi, v) in botOverrides) fi.SetValue(bt, v);
                var fs = new[] { a, b };
                bool[] outF = { false, false };
                int[] fc = { 0, 0 };
                var pm = new[] { bots[0].mode, bots[1].mode };
                void Inc(Dictionary<string, int> dct, string key) => dct[key] = (dct.TryGetValue(key, out int v) ? v : 0) + 1;
                int s = 0;
                for (; s < steps; s++)
                {
                    for (int k = 0; k < 2; k++)
                    {
                        fs[k].proto.Input = bots[k].Tick(Dt);
                        modeT[bots[k].mode] = (modeT.TryGetValue(bots[k].mode, out float m0) ? m0 : 0f) + Dt;
                        if (bots[k].mode != pm[k]) { Inc(modeEnter, bots[k].mode.ToString()); Inc(transitions, pm[k] + ">" + bots[k].mode); pm[k] = bots[k].mode; }
                    }
                    Vector3 c0a = a.Com(), c0b = b.Com();
                    Sim(1, a, b);
                    comPath += (a.Com() - c0a).magnitude + (b.Com() - c0b).magnitude;
                    if (bots[0].mode == ProtoBot.Mode.Fight && bots[1].mode == ProtoBot.Mode.Fight && a.proto.State != BodyState.KO && b.proto.State != BodyState.KO)
                    {
                        foreach (var f in fs)
                        {
                            var ch = f.proto.Body[Part.Chest]; var hp = f.proto.Body[Part.Hips];
                            chestTilt.Add(Vector3.Angle(ch.transform.up, Vector3.up));
                            chestRel.Add(Quaternion.Angle(ch.rotation, hp.rotation));
                            chestW.Add(ch.angularVelocity.magnitude * Mathf.Rad2Deg);
                        }
                        Vector3 mid0 = (c0a + c0b) * 0.5f, mid1 = (a.Com() + b.Com()) * 0.5f; mid0.y = mid1.y = 0f;
                        fightPath += (mid1 - mid0).magnitude; fightT += Dt;
                    }
                    for (int k = 0; k < 2; k++)
                        if (fs[k].proto.FallCount > fc[k]) { fc[k] = fs[k].proto.FallCount; Inc(modeFalls, fs[k].proto.State == BodyState.KO ? "(KO)" : bots[k].mode.ToString()); }
                    for (int k = 0; k < 2; k++) if (fs[k].HipY < -1.5f) outF[k] = true;
                    if (outF[0] || outF[1]) { Sim(100, a, b); outF[0] |= a.HipY < -1.5f; outF[1] |= b.HipY < -1.5f; break; }
                }
                string o;
                if (outF[0] && outF[1]) { outBoth++; o = "both"; }
                else if (outF[1]) { outA++; o = "A"; }
                else if (outF[0]) { outB++; o = "B"; }
                else { none++; o = "-"; }
                foreach (var bt in bots) { drags += bt.Drags; lifts += bt.Lifts; releases += bt.Releases; }
                foreach (var f in fs)
                {
                    kos += f.proto.KoCount; falls += f.proto.FallCount; forced += f.proto.ForcedReleases; breaks += f.proto.GripBreaks;
                    punches += f.proto.PunchCount; downT += f.proto.TimeDown; simT += f.proto.SimTime;
                    foreach (var kv in f.proto.FallCauses) if (kv.Key.Contains("S")) hitFalls += kv.Value;
                }
                outcomes.Append($" {o}@{F(s * Dt)}s/{(outF[0] ? bots[0].mode.ToString() : "")}{(outF[1] ? bots[1].mode.ToString() : "")}(ko{a.proto.KoCount}-{b.proto.KoCount} drag{bots[0].Drags}-{bots[1].Drags} lift{bots[0].Lifts}-{bots[1].Lifts} rel{bots[0].Releases}-{bots[1].Releases})");
                Destroy(root);
            }
            float tot = modeT.Values.Sum();
            float matchT = simT / 2f / 60f;
            Log($"botsum: perMin falls={F(falls / matchT)} hitFalls={F(hitFalls / matchT)} KO={F(kos / matchT)} punches={F(punches / matchT)} ringOuts={F((outA + outB + outBoth) / matchT)} | down%={F(100f * downT / simT)} meanSpeed={F(comPath / simT)}m/s | matches end mean {F(simT / 2f / trials)}s");
            string St(List<float> v) { if (v.Count == 0) return "-"; var o = v.OrderBy(x => x).ToList(); float m = v.Average(); float sd = Mathf.Sqrt(v.Select(x => (x - m) * (x - m)).Average()); return $"mean {F(m)} sd {F(sd)} p95 {F(o[(int)(o.Count * 0.95f)])} max {F(o[o.Count - 1])}"; }
            Log($"torso(Fight both standing {F(fightT)}s): chestTilt[{St(chestTilt)}] chestVsHips[{St(chestRel)}] chestAngVel(deg/s)[{St(chestW)}] pairDrift={F(fightT > 0 ? fightPath / fightT : 0)}m/s");
            Log($"bots: ringOut A={outA} B={outB} both={outBoth} none={none} / {trials}, KO={kos}, falls={falls}, drags={drags}, lifts={lifts}, releases={releases}, gripLoss: staminaOut={forced} jointBreak={breaks} | mode time %: {string.Join(" ", modeT.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={F(100f * kv.Value / tot)}"))} | falls by mode: {string.Join(" ", modeFalls.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value))} | enters: {string.Join(" ", modeEnter.Select(kv => kv.Key + "=" + kv.Value))} | transitions: {string.Join(" ", transitions.OrderByDescending(kv => kv.Value).Take(14).Select(kv => kv.Key + "=" + kv.Value))} |{outcomes}");
        }

        /// <summary>한 손으로 잡고 끌기: 서 있는 상대 / KO 상대 × 뒤로 걷기 / 옆으로 걷기, 3초</summary>
        /// <summary>한 손으로 잡고 끌기: 서 있는 상대 / KO 상대 × 뒤로·옆으로 × 이동 크기, 3초, 경우당 6회 (위치·방향 소폭 무작위)</summary>
        static void TestDrag()
        {
            var cases = new List<(bool ko, string dirName, Vector2 mv)>
            {
                (false, "back", new Vector2(0f, -1f)), (false, "side", new Vector2(1f, 0f)),
                (true, "back", new Vector2(0f, -1f)), (true, "side", new Vector2(1f, 0f)),
                (true, "back", new Vector2(0f, -0.5f)), (true, "side", new Vector2(0.5f, 0f)),
            };
            const int trials = 6;
            foreach (bool cap in new[] { false, true })
            foreach (var (ko, dirName, mv) in cases)
            {
                int falls = 0, heldAll = 0; float sumB = 0f, sumAlong = 0f, worstTilt = 0f;
                Random.InitState(1234);
                for (int t = 0; t < trials; t++)
                {
                    var root = NewRoot("drag");
                    Floor(root);
                    var a = MakeProto(root, new Vector3(Random.Range(-0.05f, 0.05f), 0.02f, -0.55f), Quaternion.Euler(0f, Random.Range(-8f, 8f), 0f));
                    var b = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f + Random.Range(-15f, 15f), 0f), NoKO);
                    a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                    if (ko) b.proto.koBaseTime = b.proto.koMaxTime = 10f;
                    a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false);
                    b.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                    Sim(200, a, b);
                    for (int i = 0; i < 150 && a.proto.GripCount == 0; i++) { a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, true); Sim(1, a, b); }
                    if (ko) { b.proto.ForceKO(); Sim(80, a, b); }
                    Vector3 b0 = b.Com();
                    int fall0 = a.proto.FallCount;
                    bool held = true; float maxTilt = 0f;
                    for (int i = 0; i < 300; i++)
                    {
                        Vector3 d = b.Com() - a.Com(); d.y = 0f;
                        a.SetInput(mv, new Vector2(d.x, d.z).normalized, 0f, false, true);
                        Sim(1, a, b);
                        maxTilt = Mathf.Max(maxTilt, a.proto.HipTilt);
                        if (a.proto.GripCount == 0) held = false;
                    }
                    Vector3 db = b.Com() - b0; db.y = 0f;
                    if (a.proto.FallCount > fall0 || a.proto.IsDown) falls++;
                    if (held) heldAll++;
                    sumB += db.magnitude; sumAlong += Vector3.Dot(db, new Vector3(mv.x, 0f, mv.y).normalized);
                    worstTilt = Mathf.Max(worstTilt, maxTilt);
                    Destroy(root);
                }
                Log($"drag gripLean={(cap ? 1 : 0)} {(ko ? "KO" : "standing")}/{dirName} move{F(mv.magnitude)}: dragger falls {falls}/{trials}, held {heldAll}/{trials}, b moved mean {F(sumB / trials)} m (along move {F(sumAlong / trials)}), worst hipTilt {F(worstTilt)}");
            }
        }

        /// <summary>
        /// 잡힌 쪽이 잡은 상대를 때려 KO시킬 수 있는가: A가 B를 양손으로 잡음 → held (안 들고 3 s) / lifted (만세로 들고 3 s).
        /// B는 0.2 s마다 손 번갈아 펀치. 측정: B 펀치 입력·억제·실제 타격, A 피격·뇌진탕·KO·잡기 유지
        /// </summary>
        /// <summary>
        /// 맞고 칠 때 몸 각 반응: 거리 0.6 m 서로 마주 봄, 공격자가 0.6 s마다 펀치 (좌우 교대) 8회.
        /// 펀치마다 (타격 시작부터 0.6 s) 맞은 쪽·친 쪽 가슴 기울기 최대 변화, 가슴 yaw 변화, 맞은 쪽 기울기가 5° 안으로 돌아오는 시간
        /// </summary>
        static void TestMoves()
        {
            // 1. 점프: 최고 높이·착지 후 넘어짐 여부
            {
                var root = NewRoot("jump");
                Floor(root);
                var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                f.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false);
                Sim(150, f);
                float baseY = f.HipY, maxY = baseY;
                for (int i = 0; i < 150; i++)
                {
                    f.proto.Input = new ProtoInput { aim = new Vector2(0f, 1f), jump = i < 4 };
                    Sim(1, f);
                    maxY = Mathf.Max(maxY, f.HipY);
                }
                Log($"moves jump: baseHipY={F(baseY)} maxHipY={F(maxY)} apex=+{F(maxY - baseY)}m fell={f.proto.FallCount} jumps={f.proto.JumpCount} finalTilt={F(f.Tilt)}");
                Destroy(root);
            }
            // 2. 발차기: 거리 0.72m에서 3회 발차기 → 적중·밀림·기울기
            {
                var root = NewRoot("kick");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, -0.72f), Quaternion.identity);
                var b = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f));
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                Sim(150, a, b);
                Vector3 b0 = b.Com(); float maxT = 0f;
                for (int k = 0; k < 3; k++)
                    for (int i = 0; i < 80; i++)
                    {
                        Vector3 dd = b.Com() - a.Com(); dd.y = 0f;
                        Vector2 dir = new Vector2(dd.x, dd.z).normalized;
                        a.proto.Input = new ProtoInput { move = dd.magnitude > 0.72f ? dir * 0.7f : Vector2.zero, aim = dir, kick = i < 4 };
                        b.proto.Input = new ProtoInput { aim = -dir };
                        Sim(1, a, b);
                        maxT = Mathf.Max(maxT, b.Tilt);
                    }
                Log($"moves kick: kicks={a.proto.KickCount} hits={b.proto.CleanHitsTaken} bMoved={F((b.Com() - b0).magnitude)}m bMaxTilt={F(maxT)} aFell={a.proto.FallCount} bFell={b.proto.FallCount}");
                Destroy(root);
            }
            // 3. 박치기: 상대가 잡고 있는 상태에서 박치기 → 잡기 해제·뇌진탕
            {
                var root = NewRoot("headbutt");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, -0.60f), Quaternion.identity);
                var b = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f));
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                Sim(150, a, b);
                // b가 a를 잡게 함
                for (int i = 0; i < 120 && b.proto.GripCount == 0; i++)
                {
                    b.proto.Input = new ProtoInput { aim = new Vector2(0f, -1f), handL = true, handR = true };
                    a.proto.Input = new ProtoInput { aim = new Vector2(0f, 1f) };
                    Sim(1, a, b);
                }
                int gripBefore = b.proto.GripCount;
                float cBefore = b.proto.Concussion;
                for (int i = 0; i < 80; i++)
                {
                    Vector3 dd = b.Com() - a.Com(); dd.y = 0f;
                    Vector2 dir = new Vector2(dd.x, dd.z).normalized;
                    a.proto.Input = new ProtoInput { aim = dir, headbutt = i < 4 };
                    b.proto.Input = new ProtoInput { aim = -dir, handL = true, handR = true };
                    Sim(1, a, b);
                }
                Log($"moves headbutt: gripBefore={gripBefore} gripAfter={b.proto.GripCount} hits={b.proto.CleanHitsTaken} conc={F(cBefore)}->{F(b.proto.Concussion)} bKO={b.proto.KoCount} aFell={a.proto.FallCount}");
                Destroy(root);
            }
        }

        static void TestHitReact()
        {
            var root = NewRoot("hitreact");
            Floor(root);
            var atk = MakeProto(root, new Vector3(0f, 0.02f, -0.7f), Quaternion.identity);
            var tgt = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f));
            atk.proto.Opponent = tgt.proto; tgt.proto.Opponent = atk.proto;
            atk.SetInput(Vector2.zero, new Vector2(0f, 1f), 0.2f, false, false);
            tgt.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
            Sim(200, atk, tgt);
            float Yaw(Fighter p) { var f = p.body[Part.Chest].transform.forward; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }
            var rows = new List<string>();
            float sumT = 0f, sumA = 0f, sumYT = 0f, sumYA = 0f, sumW = 0f; int n = 0;
            for (int k = 0; k < 8; k++)
            {
                bool right = k % 2 == 0;
                float t0 = tgt.Tilt, a0 = atk.Tilt, yt0 = Yaw(tgt), ya0 = Yaw(atk);
                float mt = 0f, ma = 0f, myt = 0f, mya = 0f, mw = 0f, back = -1f; int clean0 = tgt.proto.CleanHitsTaken;
                bool striking = false; int strikeAt = -1;
                for (int i = 0; i < 60; i++)
                {
                    Vector3 dd = tgt.body[Part.Hips].position - atk.body[Part.Hips].position; dd.y = 0f;
                    Vector2 dir = new Vector2(dd.x, dd.z).normalized;
                    bool tap = i < 5;
                    Vector2 mv = dd.magnitude > 0.72f ? dir * 0.6f : Vector2.zero;
                    atk.SetInput(mv, dir, 0.2f, tap && !right, tap && right);
                    tgt.SetInput(Vector2.zero, -dir, 0f, false, false);
                    Sim(1, atk, tgt);
                    if (!striking && atk.proto.PunchCount > k) { striking = true; strikeAt = i; }
                    mt = Mathf.Max(mt, tgt.Tilt - t0); ma = Mathf.Max(ma, atk.Tilt - a0);
                    mw = Mathf.Max(mw, Vector3.Angle(tgt.body[Part.Chest].transform.up, tgt.body[Part.Hips].transform.up));
                    myt = Mathf.Max(myt, Mathf.Abs(Mathf.DeltaAngle(yt0, Yaw(tgt)))); mya = Mathf.Max(mya, Mathf.Abs(Mathf.DeltaAngle(ya0, Yaw(atk))));
                    if (mt > 5f && back < 0f && tgt.Tilt - t0 < 5f) back = (i - strikeAt) * Dt;
                }
                bool hit = tgt.proto.CleanHitsTaken > clean0;
                rows.Add($"{(hit ? "hit" : "miss")} tgtTilt+{F(mt)} waist{F(mw)} atkTilt+{F(ma)} tgtYaw{F(myt)} atkYaw{F(mya)} back{(back < 0 ? "-" : F(back))}");
                if (hit) { sumT += mt; sumA += ma; sumYT += myt; sumYA += mya; sumW += mw; n++; }
            }
            Log($"hitreact: hits={n}/8 tgtFalls={tgt.proto.FallCount} tgtKO={tgt.proto.KoCount} mean tgtTilt+{F(sumT / Mathf.Max(1, n))} waist{F(sumW / Mathf.Max(1, n))} atkTilt+{F(sumA / Mathf.Max(1, n))} tgtYaw{F(sumYT / Mathf.Max(1, n))} atkYaw{F(sumYA / Mathf.Max(1, n))} | " + string.Join(" | ", rows));
            Destroy(root);
        }

        /// <summary>
        /// 몸 반응만: 서 있는 선수 머리 / 가슴에 수평 충격 J (뒤로, 옆으로)를 한 번 줌.
        /// 1.5 s 동안 가슴 기울기 최대, 허리 꺾임 (가슴−골반 각) 최대, 목 꺾임 (머리−가슴 각) 최대, 걸음 수, 넘어짐, 가슴 기울기가 5° 안으로 돌아온 시간
        /// </summary>
        static void TestPushReact()
        {
            foreach (var (part, pn) in new[] { (Part.Head, "head"), (Part.Chest, "chest") })
                foreach (float J in new[] { 5f, 10f, 20f, 40f })
                {
                    var row = new List<string>();
                    foreach (var (dir, dn) in new[] { (new Vector3(0f, 0f, -1f), "back"), (new Vector3(1f, 0f, 0f), "side") })
                    {
                        var root = NewRoot("pushreact");
                        Floor(root);
                        var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                        f.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false);
                        Sim(200, f);
                        int steps0 = f.proto.Steps, falls0 = f.proto.FallCount;
                        f.body[part].AddForce(dir * J, ForceMode.Impulse);
                        float mt = 0f, ms = 0f, mn = 0f, tPeak = 0f, back = -1f;
                        for (int i = 0; i < 150; i++)
                        {
                            Sim(1, f);
                            float t = f.Tilt;
                            if (t > mt) { mt = t; tPeak = i * Dt; }
                            ms = Mathf.Max(ms, Vector3.Angle(f.body[Part.Chest].transform.up, f.body[Part.Hips].transform.up));
                            mn = Mathf.Max(mn, Vector3.Angle(f.body[Part.Head].transform.up, f.body[Part.Chest].transform.up));
                            if (mt > 10f && back < 0f && t < 5f) back = i * Dt;
                        }
                        row.Add($"{dn}: tilt{F(mt)}@{F(tPeak)} waist{F(ms)} neck{F(mn)} steps{f.proto.Steps - steps0} fell{f.proto.FallCount - falls0} back{(back < 0 ? "-" : F(back))}");
                        Destroy(root);
                    }
                    Log($"pushreact {pn} J={J}: " + string.Join(" | ", row));
                }
        }

        static void TestHeldHit()
        {
            foreach (bool lift in new[] { false, true })
            foreach (bool suppress in new[] { true })
            {
                var root = NewRoot("heldhit");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, -0.55f), Quaternion.identity);
                var b = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f));
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false);
                b.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                Sim(200, a, b);
                for (int i = 0; i < 150 && a.proto.GripCount < 2; i++) { a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, true, true); Sim(1, a, b); }
                int grip0 = a.proto.GripCount;
                int bPress = 0, pc0 = b.proto.PunchCount, hits0 = a.proto.CleanHitsTaken;
                float maxConc = 0f, koAt = -1f, gripLostAt = -1f, bDown = 0f, bFeetOff = 0f, bHeadMinusAHead = 0f;
                var hitJ = new List<float>();
                int hitIdx = a.proto.HeadHits.Count;
                bool right = false;
                for (int i = 0; i < 300; i++)
                {
                    a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, true, true, lift);
                    bool tap = i % 20 < 7;
                    if (i % 20 == 0) { right = !right; bPress++; }
                    Vector3 d = a.Com() - b.Com(); d.y = 0f;
                    var aim = d.sqrMagnitude > 1e-4f ? new Vector2(d.x, d.z).normalized : new Vector2(0f, -1f);
                    b.SetInput(Vector2.zero, aim, 0.2f, tap && !right, tap && right);
                    Sim(1, a, b);
                    maxConc = Mathf.Max(maxConc, a.proto.Concussion);
                    if (koAt < 0f && a.proto.State == BodyState.KO) koAt = i * Dt;
                    if (gripLostAt < 0f && a.proto.GripCount == 0) gripLostAt = i * Dt;
                    if (b.proto.IsDown || b.proto.GetUpWeight > 0.3f) bDown += Dt;
                    if (!b.proto.FeetGrounded) bFeetOff += Dt;
                    bHeadMinusAHead += (b.body[Part.Head].position.y - a.body[Part.Head].position.y) * Dt / 3f;
                }
                var strikeHits = new StringBuilder();
                var partHist = new Dictionary<string, int>();
                for (int k = hitIdx; k < a.proto.HeadHits.Count; k++)
                {
                    var hh = a.proto.HeadHits[k];
                    if (!hh.byStrike) continue;
                    string pn = a.body.bodies[hh.part].name;
                    partHist[pn] = (partHist.TryGetValue(pn, out int c0) ? c0 : 0) + 1;
                    if (hh.enter || hh.impulse > 0.3f) strikeHits.Append($" {pn}:{F(hh.impulse)}/v{F(hh.relSpeed)}{(hh.enter ? "e" : "")}");
                }
                Log($"heldhit {(lift ? "lifted" : "held")} strikeContacts parts[{string.Join(" ", partHist.Select(kv => kv.Key + "=" + kv.Value))}] |{strikeHits}");
                Log($"heldhit {(lift ? "lifted" : "held")} noPunchWhileDown={suppress}: grips={grip0} | B press={bPress} strikes={b.proto.PunchCount - pc0} | " +
                    $"A hits={a.proto.CleanHitsTaken - hits0} J[{string.Join(",", hitJ.Select(F))}] maxConc={F(maxConc)} KO@{(koAt < 0 ? "-" : F(koAt))} gripLost@{(gripLostAt < 0 ? "-" : F(gripLostAt))} | " +
                    $"B downOrGetup={F(bDown)}s feetOff={F(bFeetOff)}s headAboveA={F(bHeadMinusAHead)}m");
                Destroy(root);
            }
        }

        static void TestLift()
        {
            foreach (var (name, koTarget, raiseOnly) in new[] { ("standing", false, false), ("KO", true, false), ("exhaust", false, false), ("oneHand", false, false), ("raiseOnly", false, true) })
            {
                var root = NewRoot("lift");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, -0.55f), Quaternion.identity);
                var b = MakeProto(root, new Vector3(0f, 0.02f, raiseOnly ? 3f : 0f), Quaternion.Euler(0f, 180f, 0f), NoKO);
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false);
                b.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                Sim(200, a, b);
                if (raiseOnly)
                {
                    var tr = new StringBuilder();
                    for (int i = 0; i < 100; i++)
                    {
                        a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false, true);
                        Sim(1, a, b);
                        if (i % 10 == 0)
                        {
                            Vector3 ud = -a.body[Part.UpperArmR].transform.up, ld = -a.body[Part.LowerArmR].transform.up;
                            tr.Append($" | t{F(i * Dt)} upperDir({F(ud.x)},{F(ud.y)},{F(ud.z)}) lowerDir({F(ld.x)},{F(ld.y)},{F(ld.z)}) chestTilt{F(a.Tilt)} hipTilt{F(a.proto.HipTilt)}");
                        }
                    }
                    Log("lift raiseTrace:" + tr);
                    float handY = Mathf.Max(a.proto.FistTip(true).y, a.proto.FistTip(false).y);
                    Log($"lift raiseOnly: fistY={F(handY)} (head {F(a.body[Part.Head].position.y)}), tilt={F(a.Tilt)}, fell={a.proto.IsDown}");
                    Destroy(root);
                    continue;
                }
                bool L = name != "oneHand";
                int needGrips = L ? 2 : 1;
                float gripT = -1f;
                for (int i = 0; i < 150 && gripT < 0f; i++)
                {
                    a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, L, true);
                    Sim(1, a, b);
                    if (a.proto.GripCount == needGrips) gripT = i * Dt;
                }
                if (koTarget) b.proto.ForceKO();
                {
                    var argv = System.Environment.GetCommandLineArgs();
                    int ix = System.Array.IndexOf(argv, "-protoLiftBoost");
                    if (ix >= 0) a.proto.muscleCapScale *= float.Parse(argv[ix + 1], System.Globalization.CultureInfo.InvariantCulture);
                    int ij = System.Array.IndexOf(argv, "-protoLiftSolver");
                    if (ij >= 0)
                    {
                        int it = int.Parse(argv[ij + 1]);
                        foreach (var rb in a.body.bodies) { rb.solverIterations = it; rb.solverVelocityIterations = Mathf.Max(4, it / 3); }
                        foreach (var rb in b.body.bodies) { rb.solverIterations = it; rb.solverVelocityIterations = Mathf.Max(4, it / 3); }
                    }
                    int im = System.Array.IndexOf(argv, "-protoGripMassScale");
                    if (im >= 0)
                        foreach (var fj in a.body.GetComponentsInChildren<FixedJoint>())
                        { fj.massScale = float.Parse(argv[im + 1], System.Globalization.CultureInfo.InvariantCulture); }
                }
                var liftTr = new StringBuilder();
                float hip0 = b.body[Part.Hips].position.y, maxHip = hip0, maxFoot = 0f, offGround = 0f, aMaxTilt = 0f;
                for (int i = 0; i < 200; i++)
                {
                    a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, L, true, true);
                    Sim(1, a, b);
                    maxHip = Mathf.Max(maxHip, b.body[Part.Hips].position.y);
                    if (i % 40 == 0)
                    {
                        Vector3 ud = -a.body[Part.UpperArmR].transform.up;
                        liftTr.Append($" t{F(i * Dt)}:armUp{F(Mathf.Asin(Mathf.Clamp(ud.y, -1f, 1f)) * Mathf.Rad2Deg)}° aTilt{F(a.Tilt)} bCom{F(b.proto.Com().y)} aN{F(a.proto.SupportN)} lifting{(a.proto.IsLifting ? 1 : 0)}");
                    }
                    float foot = Mathf.Min(b.proto.FootPointPublic(true).y, b.proto.FootPointPublic(false).y);
                    maxFoot = Mathf.Max(maxFoot, foot);
                    if (foot > 0.15f) offGround += Dt;
                    aMaxTilt = Mathf.Max(aMaxTilt, a.Tilt);
                }
                int gripAfterRaise = a.proto.GripCount;
                // 들고 앞으로 걷다가 놓기 (던지기 힘 없음 → 상대는 그대로 떨어져야 함)
                bool downBeforeCarry = a.proto.IsDown;
                float carryMaxTilt = 0f, holdT = 0f;
                if (name == "exhaust")
                {
                    // 스태미나가 바닥날 때까지 계속 들고 있기 → 강제로 놓침
                    for (int i = 0; i < 1500 && !a.proto.Exhausted; i++) { a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, L, true, true); Sim(1, a, b); holdT += Dt; carryMaxTilt = Mathf.Max(carryMaxTilt, a.Tilt); }
                }
                else
                {
                    // 들고 앞으로 걷다가 두 손을 놓기
                    for (int i = 0; i < 60; i++) { a.SetInput(new Vector2(0f, 1f), new Vector2(0f, 1f), 0f, L, true, true); Sim(1, a, b); carryMaxTilt = Mathf.Max(carryMaxTilt, a.Tilt); }
                    a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false, true);
                }
                Vector3 relV = b.proto.ComVelocity();
                Vector3 relP = b.proto.Com();
                float peakY = relP.y, landT = -1f, afterMaxTilt = 0f;
                for (int i = 0; i < 200; i++)
                {
                    a.SetInput(Vector2.zero, new Vector2(0f, 1f), 0f, false, false, name == "exhaust");
                    Sim(1, a, b);
                    float y = b.proto.Com().y;
                    peakY = Mathf.Max(peakY, y);
                    if (landT < 0f && y < 0.5f) landT = (i + 1) * Dt;
                    afterMaxTilt = Mathf.Max(afterMaxTilt, a.Tilt);
                }
                Vector3 land = b.proto.Com() - relP; land.y = 0f;
                Log($"lift {name}: grip2At={F(gripT)}s, bHip {F(hip0)}->{F(maxHip)} m, bLowestFoot max={F(maxFoot)} m, feetOff(>0.15m)={F(offGround)}s/2s, gripAfterRaise={gripAfterRaise}, a.maxTilt={F(aMaxTilt)}, carryMaxTilt={F(carryMaxTilt)}{(name == "exhaust" ? $", heldUntilExhausted={F(holdT)}s+2s" : "")} | release: bComY={F(relP.y)} vY={F(relV.y)} vH={F(new Vector2(relV.x, relV.z).magnitude)} → peak +{F(peakY - relP.y)} m, below 0.5m at {(landT < 0 ? "-" : F(landT) + "s")}, horiz travel {F(land.magnitude)} m, a.afterMaxTilt={F(afterMaxTilt)} a.down={a.proto.IsDown} | trace:{liftTr}");
                Destroy(root);
            }
        }

        static void TestGetUpTrace()
        {
            foreach (var (name, push) in new[] { ("front90", new Vector3(0, 0, 90)), ("back90", new Vector3(0, 0, -90)), ("side90", new Vector3(90, 0, 0)), ("KO", Vector3.zero) })
            {
                var root = NewRoot("getupTrace");
                Floor(root);
                var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                Sim(300, f);
                if (push == Vector3.zero) f.proto.ForceKO(); else f.Chest.AddForce(push, ForceMode.Impulse);
                float j = push.magnitude;
                var sb = new System.Text.StringBuilder();
                var p = f.proto;
                for (int i = 0; i < 600; i++)
                {
                    Sim(1, f);
                    if (i % 25 == 0)
                        sb.Append($" | t{F(i * Dt)} tilt{p.Tilt:F0}/{p.HipTilt:F0} hip{f.HipY:F2} feet{(p.FeetGrounded ? 1 : 0)} limb{(p.LimbsOnGround ? 1 : 0)} gnd{(p.Grounded ? 1 : 0)} N{p.SupportN:F0} s{p.SupportHalfWidthNow:F2} sat{p.TiltSaturation:F1} w{p.GetUpWeight:F2} {p.State}");
                }
                Log($"getupTrace {name}:{sb}");
                Destroy(root);
            }
        }

        /// <summary>입력별 기립: KO(3 s) 또는 밀려 넘어진 뒤 입력 없음 / 이동 / 펀치 연타 / 이동+펀치. 바닥→서기 시간 (상한 5 s), 방향 4개</summary>
        static void TestGetUpInput()
        {
            string[] modes = { "none", "move", "punch", "move+punch" };
            foreach (bool ko in new[] { true, false })
            foreach (string m in modes)
            {
                var times = new List<string>();
                var hands = new List<string>();
                foreach (float yaw in new[] { 0f, 90f, 180f, 270f })
                {
                    var root = NewRoot("gin");
                    Floor(root);
                    var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, yaw, 0f));
                    f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                    Sim(300, f);
                    if (ko) f.proto.ForceKO(); else f.Chest.AddForce(f.Chest.transform.forward * 160f, ForceMode.Impulse);
                    float downAt = -1f, upAt = -1f;
                    var trace = new StringBuilder();
                    int nW = 0, nL = 0, nR = 0;
                    for (int i = 0; i < 1000; i++)
                    {
                        bool active = f.proto.State == BodyState.Active;
                        Vector2 mv = m.Contains("move") ? new Vector2(0f, 1f) : Vector2.zero;
                        bool pr = m.Contains("punch") && (i / 15) % 2 == 0, pl = m.Contains("punch") && (i / 15) % 2 == 1;
                        f.SetInput(mv, new Vector2(0f, 1f), 0f, pl, pr);
                        Sim(1, f);
                        var p = f.proto;
                        if (i % 20 == 0 && i >= 280 && i < 900) trace.Append($" | {F(i * Dt)} {p.State} tilt{p.Tilt:F0}/{p.HipTilt:F0} hip{f.HipY:F2} feet{(p.FeetGrounded ? 1 : 0)} limb{(p.LimbsOnGround ? 1 : 0)} w{p.GetUpWeight:F2} N{p.SupportN:F0} sat{p.TiltSaturation:F1} gait{(p.GaitActive ? 1 : 0)} v{F(f.ComVel().magnitude)}");
                        if (downAt < 0f && f.proto.IsDown) downAt = i * Dt;
                        if (active && p.GetUpWeight > 0.3f)
                        {
                            nW++;
                            if (p.FistTip(true).y < 0.12f) nL++;
                            if (p.FistTip(false).y < 0.12f) nR++;
                        }
                        if (downAt >= 0f && active && !f.proto.IsDown) { upAt = i * Dt; break; }
                    }
                    hands.Add(nW == 0 ? "-" : $"{100 * nL / nW}/{100 * nR / nW}");
                    float koT = ko ? f.proto.LastKoDuration : 0f;
                    times.Add(downAt < 0f ? "nofall" : upAt < 0f ? ">" + F(10f - koT) : F(upAt - Mathf.Max(downAt, koT)));
                    if (ko && m == "move" && yaw == 90f) Log($"getupInputTrace:{trace}");
                    Destroy(root);
                }
                Log($"getupInput {(ko ? "afterKO" : "push160")} {m}: downToUp(after KO end) = {string.Join(",", times)} s | 짚는 중 손 바닥 닿음 % (왼/오) {string.Join(" ", hands)}");
            }
        }

        static void TestGetUp()
        {
            foreach (float j in new[] { 60f, 90f, 120f })
            {
                var times = new List<float>();
                int fellN = 0, stoodN = 0;
                for (int t = 0; t < 6; t++)
                {
                    var root = NewRoot("getup");
                    Floor(root);
                    var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                    f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                    Sim(300, f);
                    Vector2 dir = RandDir();
                    f.Chest.AddForce(new Vector3(dir.x, 0f, dir.y) * j, ForceMode.Impulse);
                    float downAt = -1f;
                    for (int i = 0; i < 800; i++)
                    {
                        Sim(1, f);
                        if (downAt < 0f && f.proto.IsDown) downAt = i * Dt;
                        if (downAt >= 0f && !f.proto.IsDown) { times.Add(i * Dt - downAt); stoodN++; break; }
                    }
                    if (downAt >= 0f) fellN++;
                    Destroy(root);
                }
                Log($"getup J={j}: fell={fellN}/6, stoodUp={stoodN}/{fellN}, downToStanding mean={(times.Count > 0 ? F(times.Average()) : "-")}s max={(times.Count > 0 ? F(times.Max()) : "-")}s");
            }
            {
                // KO 후 기립
                var root = NewRoot("getupKO");
                Floor(root);
                var f = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                f.SetInput(Vector2.zero, Vector2.zero, 0f, false, false);
                Sim(300, f);
                f.proto.ForceKO();
                float stood = -1f;
                for (int i = 0; i < 1000; i++) { Sim(1, f); if (f.proto.State == BodyState.Active && i > 50 && !f.proto.IsDown && f.Tilt < 30f && f.HipY > 0.6f) { stood = i * Dt; break; } }
                Log($"getup afterKO: koDuration={F(f.proto.LastKoDuration)}s, koToStanding={(stood < 0 ? "-" : F(stood))}s, getUpPhase={F(f.proto.LastGetUpDuration)}s");
                Destroy(root);
            }
        }

        // ───────────────────────── I1: 대결 ─────────────────────────

        static void TestDuel(bool useProto, bool punch)
        {
            const int trials = 12, steps = 3000;
            string name = useProto ? (punch ? "proto+punch" : "proto push") : "old push";
            int ringA = 0, ringB = 0, ringBoth = 0, none = 0, kos = 0, falls = 0, getups = 0, punches = 0;
            var strikeJ = new List<float>();
            var armJ = new List<float>();
            var otherJ = new List<float>();
            int strikeContacts = 0;
            float tRec = 0f, tKO = 0f, tTotal = 0f;
            var causes = new Dictionary<string, int>();
            var outcomes = new StringBuilder();
            for (int t = 0; t < trials; t++)
            {
                var root = NewRoot("duel");
                Arena.Create(root, 5f);
                float zA = Random.Range(-0.15f, 0.15f), zB = Random.Range(-0.15f, 0.15f);
                var a = Make(useProto, root, new Vector3(-0.6f, 0.02f, zA), Quaternion.Euler(0f, 90f + Random.Range(-10f, 10f), 0f));
                var b = Make(useProto, root, new Vector3(0.6f, 0.02f, zB), Quaternion.Euler(0f, -90f + Random.Range(-10f, 10f), 0f));
                if (useProto) { a.proto.Opponent = b.proto; b.proto.Opponent = a.proto; }
                var fs = new[] { a, b };
                int[] period = { Random.Range(35, 60), Random.Range(35, 60) };
                bool[] outF = { false, false };
                int s = 0;
                for (; s < steps; s++)
                {
                    for (int k = 0; k < 2; k++)
                    {
                        var me = fs[k]; var op = fs[1 - k];
                        Vector3 d = op.body[Part.Hips].position - me.body[Part.Hips].position; d.y = 0f;
                        Vector2 dir = new Vector2(d.x, d.z).normalized;
                        bool close = d.magnitude < 1.1f;
                        bool tap = punch && close && (s % period[k]) < 5;
                        bool right = ((s / period[k]) % 2) == 0;
                        Vector2 mv = punch && d.magnitude < 0.65f ? Vector2.zero : dir;
                        me.SetInput(mv, dir, punch ? 0.35f : 0f, tap && !right, tap && right);
                    }
                    Sim(1, a, b);
                    for (int k = 0; k < 2; k++) if (fs[k].HipY < -1.5f) outF[k] = true;
                    if (outF[0] || outF[1]) { Sim(100, a, b); outF[0] |= a.HipY < -1.5f; outF[1] |= b.HipY < -1.5f; break; }
                }
                string o;
                if (outF[0] && outF[1]) { ringBoth++; o = "both"; }
                else if (outF[1]) { ringA++; o = "A"; }
                else if (outF[0]) { ringB++; o = "B"; }
                else { none++; o = "-"; }
                string extra = "";
                if (useProto)
                {
                    foreach (var f in fs)
                    {
                        foreach (var kv in f.proto.FallCauses) causes[kv.Key] = (causes.TryGetValue(kv.Key, out int c0) ? c0 : 0) + kv.Value;
                        tRec += f.proto.TimeDown; tKO += f.proto.TimeKO; tTotal += f.proto.SimTime;
                        kos += f.proto.KoCount; falls += f.proto.FallCount; getups += f.proto.GetUpCount; punches += f.proto.PunchCount;
                        float lastT = -1f;
                        foreach (var h in f.proto.HeadHits.Where(h => h.fromFighter))
                        {
                            (h.byStrike ? strikeJ : h.byArm ? armJ : otherJ).Add(h.impulse);
                            if (h.byStrike && h.impulse > 0.3f && h.time - lastT > 0.15f) { strikeContacts++; lastT = h.time; }
                        }
                    }
                    extra = $"/ko{a.proto.KoCount}-{b.proto.KoCount}/fall{a.proto.FallCount}-{b.proto.FallCount}";
                }
                outcomes.Append($" {o}@{s * Dt:F1}s{extra}");
                Destroy(root);
            }
            string J(List<float> v) => v.Count > 0 ? $"n={v.Count} p50={F(Pct(v, 0.5f))} p90={F(Pct(v, 0.9f))} max={F(v.Max())}" : "n=0";
            string pstats = useProto ? $", KO={kos}, falls={falls}, getUps={getups}, punches={punches} | headStrikeHits(J>0.3)={strikeContacts}, downtime: down={F(100f * tRec / Mathf.Max(tTotal, 1e-3f))}% KO={F(100f * tKO / Mathf.Max(tTotal, 1e-3f))}%, fallCauses[{string.Join(" ", causes.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value))}] (S=피격 C=몸접촉 P=자기펀치) | headJ strike[{J(strikeJ)}] armNonStrike[{J(armJ)}] body[{J(otherJ)}]" : "";
            Log($"duel {name}: ringOut A={ringA} B={ringB} both={ringBoth} none={none} / {trials}{pstats} |{outcomes}");
        }

        // ───────────────────────── 2계층 직접 목표 자세 제어 (DirectPose) ─────────────────────────

        static void TestDirectPose()
        {
            // 1. DirectPose 펀치: 동작 이름(enum) 없이 순수 관절 회전(LimbPose) + 근육 긴장도(effort) + IK만으로 타격
            {
                var root = NewRoot("posePunch");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, -0.45f), Quaternion.identity);
                var b = MakeProto(root, new Vector3(0f, 0.02f, 0.45f), Quaternion.Euler(0f, 180f, 0f));
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                a.proto.DirectPose = true;
                a.proto.TargetPose = PoseTarget.Neutral(new Vector2(0f, 1f));
                b.SetInput(Vector2.zero, new Vector2(0f, -1f), 0f, false, false);
                Sim(150, a, b);
                for (int r = 0; r < 5; r++)
                {
                    Vector3 d = b.Com() - a.Com(); d.y = 0f;
                    Vector2 dir = d.sqrMagnitude > 1e-4f ? new Vector2(d.x, d.z).normalized : new Vector2(0f, 1f);
                    // 뒤로 당긴 목표 자세 (0.15s)
                    for (int i = 0; i < 15; i++)
                    {
                        var p = PoseTarget.Neutral(dir);
                        Quaternion chestRot = a.body[Part.Chest].rotation;
                        Vector3 fw = new Vector3(dir.x, 0f, dir.y);
                        Vector3 outW = Vector3.Cross(Vector3.up, fw);
                        Vector3 wd = (Quaternion.AngleAxis(-20f, Vector3.up) * outW + Vector3.up * Mathf.Tan(18f * Mathf.Deg2Rad)).normalized;
                        p.armR = new LimbPose { upperRot = ProtoPoseIK.UpperHingeRot(chestRot, wd, fw), lowerRot = Quaternion.Euler(-100f, 0f, 0f), effort = 1f, damperScale = 1f };
                        p.chestEuler = new Vector3(-8f, 35f, 0f);
                        a.proto.TargetPose = p;
                        Sim(1, a, b);
                    }
                    // 앞으로 뻗는 목표 자세 (0.10s)
                    for (int i = 0; i < 10; i++)
                    {
                        var p = PoseTarget.Neutral(dir);
                        Quaternion chestRot = a.body[Part.Chest].rotation;
                        Vector3 sh = a.proto.ShoulderPos(false);
                        Vector3 tgt = b.body[Part.Head].position;
                        a.proto.ArmLengths(false, out float L1, out float L2);
                        p.armR = ProtoPoseIK.ArmIKHorizontal(chestRot, sh, tgt - sh, (tgt - sh).magnitude + 0.12f, L1, L2, 1f, 1f, 0.15f);
                        p.chestEuler = new Vector3(16f, -58f, 0f);
                        p.stepVel = new Vector3(dir.x, 0f, dir.y) * 1.4f;
                        a.proto.TargetPose = p;
                        Sim(1, a, b);
                    }
                    // 평상시 회복 (0.25s)
                    for (int i = 0; i < 25; i++)
                    {
                        a.proto.TargetPose = PoseTarget.Neutral(dir);
                        Sim(1, a, b);
                    }
                }
                int strikeHits = b.proto.HeadHits.Count(h => h.fromFighter && h.byStrike);
                Log($"pose punch (PureBody DirectPose): cleanHits={b.proto.CleanHitsTaken} strikeHits={strikeHits} conc={F(b.proto.Concussion)} bKO={b.proto.KoCount} aFell={a.proto.FallCount}");
                Destroy(root);
            }

            // 2. DirectPose 잡기 + 들기: 순수 팔 목표점 도달 + grip → 머리 위 관절 회전 + lift
            {
                var root = NewRoot("poseLift");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, -0.7f), Quaternion.identity);
                var b = MakeProto(root, new Vector3(0f, 0.02f, 0.2f), Quaternion.Euler(0f, 180f, 0f), NoKO);
                a.proto.Opponent = b.proto; b.proto.Opponent = a.proto;
                b.proto.koBaseTime = b.proto.koMaxTime = 30f;
                a.proto.DirectPose = true;
                a.proto.TargetPose = PoseTarget.Neutral(new Vector2(0f, 1f));
                Sim(100, a, b);
                b.proto.ForceKO();
                Sim(200, a, b);
                float gripT = -1f;
                for (int i = 0; i < 300 && a.proto.GripCount == 0; i++)
                {
                    Vector3 d = b.Com() - a.Com(); d.y = 0f;
                    Vector2 dir = new Vector2(d.x, d.z).normalized;
                    var p = PoseTarget.Neutral(dir);
                    p.move = d.magnitude > 0.55f ? dir * 0.6f : Vector2.zero;
                    p.crouch = 0.3f;
                    Quaternion cr = a.body[Part.Chest].rotation;
                    Vector3 tgt = b.body[Part.Hips].position;
                    p.armL = ProtoPoseIK.ReachPoint(cr, a.proto.ShoulderPos(true), tgt, 0.28f);
                    p.armR = ProtoPoseIK.ReachPoint(cr, a.proto.ShoulderPos(false), tgt, 0.28f);
                    p.gripL = p.gripR = true;
                    a.proto.TargetPose = p;
                    Sim(1, a, b);
                    if (a.proto.GripCount > 0) gripT = i * Dt;
                }
                float maxY = 0f;
                for (int i = 0; i < 200; i++)
                {
                    Vector3 d = b.Com() - a.Com(); d.y = 0f;
                    Vector2 dir = new Vector2(d.x, d.z).normalized;
                    var p = PoseTarget.Neutral(dir);
                    Quaternion cr = a.body[Part.Chest].rotation;
                    var upArm = new LimbPose { upperRot = Quaternion.Euler(-165f, 0f, 0f), lowerRot = Quaternion.identity, effort = 0.28f, damperScale = 1f };
                    p.armL = a.proto.IsHandGripping(true) ? upArm : ProtoPoseIK.ReachPoint(cr, a.proto.ShoulderPos(true), b.body[Part.Chest].position, 0.28f);
                    p.armR = a.proto.IsHandGripping(false) ? upArm : ProtoPoseIK.ReachPoint(cr, a.proto.ShoulderPos(false), b.body[Part.Chest].position, 0.28f);
                    p.gripL = p.gripR = true;
                    p.lift = true;
                    a.proto.TargetPose = p;
                    Sim(1, a, b);
                    maxY = Mathf.Max(maxY, b.Com().y);
                }
                Log($"pose lift (PureBody DirectPose): gripAt={F(gripT)}s endGrips={a.proto.GripCount} lifting={a.proto.IsLifting} maxBComY={F(maxY)}m endBComY={F(b.Com().y)}m aFell={a.proto.FallCount}");
                Destroy(root);
            }

            // 3. DirectPose 점프 + 공중 다리 관절 오버라이드(드롭킥 자세)
            {
                var root = NewRoot("poseJump");
                Floor(root);
                var a = MakeProto(root, new Vector3(0f, 0.02f, 0f), Quaternion.identity);
                a.proto.DirectPose = true;
                a.proto.TargetPose = PoseTarget.Neutral(new Vector2(0f, 1f));
                Sim(150, a);
                float apex = 0f, maxTilt = 0f;
                for (int i = 0; i < 200; i++)
                {
                    var p = PoseTarget.Neutral(new Vector2(0f, 1f));
                    p.move = i < 20 ? new Vector2(0f, 1f) : Vector2.zero;
                    p.jump = i == 0;
                    if (i >= 10 && i < 38)
                    {
                        var dk = new LimbPose { upperRot = Quaternion.Euler(-95f, 0f, 0f), lowerRot = Quaternion.Euler(5f, 0f, 0f), effort = 1f, damperScale = 0.15f, overrideGait = true };
                        p.legL = p.legR = dk;
                        p.chestEuler = new Vector3(-18f, 0f, 0f);
                        if (i == 10) p.diveTorqueDir = -1f;
                    }
                    a.proto.TargetPose = p;
                    Sim(1, a);
                    apex = Mathf.Max(apex, a.HipY);
                    maxTilt = Mathf.Max(maxTilt, a.Tilt);
                }
                Log($"pose jump+dropkick (PureBody DirectPose): jumps={a.proto.JumpCount} apex={F(apex)}m maxTilt={F(maxTilt)}deg endTilt={F(a.Tilt)}deg fell={a.proto.FallCount}");
                Destroy(root);
            }
        }

        static float Pct(List<float> v, float q)
        {
            var s = v.OrderBy(x => x).ToList();
            return s[Mathf.Clamp(Mathf.RoundToInt(q * (s.Count - 1)), 0, s.Count - 1)];
        }
    }
}
