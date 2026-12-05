using System;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using RagdollFight.Proto;

namespace RagdollFight.EditorTools
{
    /// <summary>
    /// 넘어짐·기립 비교 영상용 프레임 렌더링 (그래픽 필요, -nographics 없이).
    /// 왼쪽부터: 1 프로토타입 (항상 서려고 함), 2 프로토타입 (일어나기 끔), 3 프로토타입 KO (밀지 않고 1초에 강제 KO), 4 기존 main 컨트롤러.
    /// 1초에 1·2·4번 가슴에 같은 충격량. 커맨드라인: -executeMethod RagdollFight.EditorTools.ProtoFilm.Run -filmOut DIR [-filmImpulse 90]
    /// </summary>
    public static class ProtoFilm
    {
        const float Dt = 0.01f;

        class Scripted : IFighterInputSource
        {
            public FighterInput value;
            public FighterInput ReadInput() => value;
        }

        /// <summary>
        /// 자세 제어 영상: 1 밀림 → 넘어짐 → 기립, 2 KO → 기립, 3 잡고 당기기 (힘 방향 기울이기 끔), 4 잡고 당기기 (켬).
        /// -executeMethod RagdollFight.EditorTools.ProtoFilm.RunPosture -filmOut DIR
        /// </summary>
        public static void RunPosture()
        {
            string outDir = "film";
            float seconds = 7f;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outDir = args[i + 1];
                if (args[i] == "-filmSeconds") seconds = float.Parse(args[i + 1]);
            }
            Directory.CreateDirectory(outDir);
            var prevMode = Physics.simulationMode;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Physics.simulationMode = SimulationMode.Script;
            Physics.defaultSolverIterations = 12;
            Physics.defaultSolverVelocityIterations = 4;
            try
            {
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.transform.localScale = new Vector3(30f, 1f, 12f);
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.55f, 0.55f, 0.58f) };
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);

                const float gap = 3.2f;
                ProtoFighter Make(string n, Vector3 pos, Vector2 aim, Color c, float leanGain = 1f)
                {
                    float yaw = Mathf.Atan2(aim.x, aim.y) * Mathf.Rad2Deg;
                    var rd = Ragdoll.Create(n, pos + new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, yaw, 0f), c);
                    var pf = rd.gameObject.AddComponent<ProtoFighter>();
                    pf.leanGain = leanGain;
                    pf.Init(rd);
                    pf.Input = new ProtoInput { aim = aim };
                    return pf;
                }
                var red = new Color(0.95f, 0.45f, 0.35f);
                var grey = new Color(0.7f, 0.7f, 0.72f);
                var p1 = Make("Push", new Vector3(-1.5f * gap, 0f, 0f), new Vector2(0f, -1f), red);
                var p2 = Make("KO", new Vector3(-0.5f * gap, 0f, 0f), new Vector2(0f, -1f), new Color(0.6f, 0.85f, 0.45f));
                var pulls = new (ProtoFighter a, ProtoFighter b)[2];
                for (int k = 0; k < 2; k++)
                {
                    float x0 = (0.5f + k) * gap;
                    var a = Make($"PullA{k}", new Vector3(x0 - 0.35f, 0f, 0f), new Vector2(1f, 0f), k == 0 ? new Color(0.95f, 0.75f, 0.3f) : new Color(0.35f, 0.6f, 0.95f), k == 0 ? 0f : 1f);
                    var b = Make($"PullB{k}", new Vector3(x0 + 0.35f, 0f, 0f), new Vector2(-1f, 0f), grey);
                    a.Opponent = b; b.Opponent = a;
                    pulls[k] = (a, b);
                }

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                cam.fieldOfView = 42f;
                cam.transform.position = new Vector3(0f, 2.4f, -11f);
                cam.transform.LookAt(new Vector3(0f, 0.7f, 0f));
                const int W = 1280, H = 540;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                int steps = Mathf.RoundToInt(seconds / Dt), frame = 0;
                var log = new System.Text.StringBuilder();
                var all = new[] { p1, p2, pulls[0].a, pulls[0].b, pulls[1].a, pulls[1].b };
                for (int s = 0; s < steps; s++)
                {
                    if (s == 100)
                    {
                        p1.Body[Part.Chest].AddForce(Vector3.right * 90f, ForceMode.Impulse);
                        p2.ForceKO();
                    }
                    foreach (var (a, b) in pulls)
                    {
                        bool reach = s >= 50;
                        bool gripping = a.GripCount > 0;
                        a.Input = new ProtoInput { aim = new Vector2(1f, 0f), handR = reach, move = gripping ? new Vector2(-0.6f, 0f) : Vector2.zero };
                    }
                    foreach (var f in all) f.Step(Dt);
                    Physics.Simulate(Dt);
                    if (s % 4 == 0)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                        File.WriteAllBytes(Path.Combine(outDir, $"f{frame:D4}.png"), tex.EncodeToPNG());
                        frame++;
                    }
                    if (s % 25 == 0)
                    {
                        log.Append($"\n t={s * Dt:F2} P1[{p1.State} tilt{p1.Tilt:F0} hip{p1.Body[Part.Hips].position.y:F2}] P2[{p2.State} tilt{p2.Tilt:F0} hip{p2.Body[Part.Hips].position.y:F2}]");
                        foreach (var (a, b) in pulls)
                            log.Append($" pull[lean{a.leanGain:F0} grip{a.GripCount} tiltA{a.Tilt:F0} leanA{Mathf.Atan(a.LeanTan.magnitude) * Mathf.Rad2Deg:F0} Fext{a.ExternalForce.magnitude:F0} downA{(a.IsDown ? 1 : 0)} tiltB{b.Tilt:F0} sta{a.Stamina:F2}]");
                    }
                }
                RenderTexture.active = null;
                Debug.Log($"[Film] frames={frame} dir={outDir}{log}");
            }
            catch (Exception e)
            {
                Debug.LogError("[Film] EXCEPTION " + e);
            }
            finally
            {
                Physics.simulationMode = prevMode;
            }
        }

        /// <summary>
        /// 들기 영상: 1 서 있는 상대 들고 걷다 놓기, 2 KO 상대 들고 걷다 놓기, 3 스태미나 바닥날 때까지 들기.
        /// -executeMethod RagdollFight.EditorTools.ProtoFilm.RunLift -filmOut DIR
        /// </summary>
        public static void RunLift()
        {
            string outDir = "film";
            float seconds = 8f;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outDir = args[i + 1];
                if (args[i] == "-filmSeconds") seconds = float.Parse(args[i + 1]);
            }
            Directory.CreateDirectory(outDir);
            var prevMode = Physics.simulationMode;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Physics.simulationMode = SimulationMode.Script;
            Physics.defaultSolverIterations = 12;
            Physics.defaultSolverVelocityIterations = 4;
            try
            {
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.transform.localScale = new Vector3(30f, 1f, 12f);
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.55f, 0.55f, 0.58f) };
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);

                ProtoFighter Make(string n, Vector3 pos, Vector2 aim, Color c)
                {
                    float yaw = Mathf.Atan2(aim.x, aim.y) * Mathf.Rad2Deg;
                    var rd = Ragdoll.Create(n, pos + new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, yaw, 0f), c);
                    var pf = rd.gameObject.AddComponent<ProtoFighter>();
                    pf.koImpulseMin = 1e6f;
                    pf.Init(rd);
                    pf.Input = new ProtoInput { aim = aim };
                    return pf;
                }
                const float gap = 4.2f;
                string[] names = { "walk+release", "KO target", "until exhausted" };
                Color[] cols = { new Color(0.95f, 0.45f, 0.35f), new Color(0.35f, 0.6f, 0.95f), new Color(0.6f, 0.85f, 0.45f) };
                var A = new ProtoFighter[3]; var B = new ProtoFighter[3];
                var phase = new int[3]; var tPh = new float[3];
                for (int k = 0; k < 3; k++)
                {
                    float x0 = (k - 1) * gap - 0.6f;
                    A[k] = Make($"A{k}", new Vector3(x0 - 0.55f, 0f, 0f), new Vector2(1f, 0f), cols[k]);
                    B[k] = Make($"B{k}", new Vector3(x0, 0f, 0f), new Vector2(-1f, 0f), new Color(0.7f, 0.7f, 0.72f));
                    A[k].Opponent = B[k]; B[k].Opponent = A[k];
                }

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                cam.fieldOfView = 42f;
                cam.transform.position = new Vector3(0f, 2.2f, -11.5f);
                cam.transform.LookAt(new Vector3(0f, 1.1f, 0f));
                const int W = 1280, H = 540;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                int steps = Mathf.RoundToInt(seconds / Dt), frame = 0;
                var log = new System.Text.StringBuilder();
                var aim = new Vector2(1f, 0f);
                for (int s = 0; s < steps; s++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        var a = A[k];
                        tPh[k] += Dt;
                        // 0 대기 → 1 두 손 잡기 → 2 만세(들기) 2초 → 3 들고 걷기 0.6초 / 스태미나 소진까지 → 4 놓은 뒤
                        switch (phase[k])
                        {
                            case 0:
                                a.Input = new ProtoInput { aim = aim };
                                if (tPh[k] >= 0.5f) { phase[k] = 1; tPh[k] = 0f; }
                                break;
                            case 1:
                                a.Input = new ProtoInput { aim = aim, handL = true, handR = true };
                                if (a.GripCount == 2) { phase[k] = 2; tPh[k] = 0f; if (k == 1) B[k].ForceKO(); }
                                break;
                            case 2:
                                a.Input = new ProtoInput { aim = aim, handL = true, handR = true, raise = true };
                                if (tPh[k] >= 2f) { phase[k] = 3; tPh[k] = 0f; }
                                break;
                            case 3:
                                if (k < 2)
                                {
                                    a.Input = new ProtoInput { aim = aim, handL = true, handR = true, raise = true, move = new Vector2(1f, 0f) };
                                    if (tPh[k] >= 0.6f) { phase[k] = 4; tPh[k] = 0f; }
                                }
                                else
                                {
                                    a.Input = new ProtoInput { aim = aim, handL = true, handR = true, raise = true };
                                    if (a.Exhausted) { phase[k] = 4; tPh[k] = 0f; }
                                }
                                break;
                            default:
                                a.Input = new ProtoInput { aim = aim, raise = k == 2 };
                                break;
                        }
                    }
                    for (int k = 0; k < 3; k++) { A[k].Step(Dt); B[k].Step(Dt); }
                    Physics.Simulate(Dt);
                    if (s % 4 == 0)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                        File.WriteAllBytes(Path.Combine(outDir, $"f{frame:D4}.png"), tex.EncodeToPNG());
                        frame++;
                    }
                    if (s % 20 == 0)
                    {
                        log.Append($"\n t={s * Dt:F2}");
                        for (int k = 0; k < 3; k++)
                            log.Append($" [{names[k]} ph{phase[k]} grip{A[k].GripCount} lift{(A[k].IsLifting ? 1 : 0)} tiltA{A[k].Tilt:F0} hipTiltA{A[k].HipTilt:F0} feetA{(A[k].FeetGrounded ? 1 : 0)} N{A[k].SupportN:F0} bComY{B[k].Com().y:F2} bComX-aComX{(B[k].Com().x - A[k].Com().x):F2} sta{A[k].Stamina:F2}]");
                    }
                }
                RenderTexture.active = null;
                Debug.Log($"[Film] frames={frame} dir={outDir}{log}");
            }
            catch (Exception e)
            {
                Debug.LogError("[Film] EXCEPTION " + e);
            }
            finally
            {
                Physics.simulationMode = prevMode;
            }
        }

        public static void Run()
        {
            string outDir = "film";
            float impulse = 90f, seconds = 7f;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outDir = args[i + 1];
                if (args[i] == "-filmImpulse") impulse = float.Parse(args[i + 1]);
                if (args[i] == "-filmSeconds") seconds = float.Parse(args[i + 1]);
            }
            Directory.CreateDirectory(outDir);
            var prevMode = Physics.simulationMode;
            var prevRules = FighterController.Rules;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Physics.simulationMode = SimulationMode.Script;
            Physics.defaultSolverIterations = 12;
            Physics.defaultSolverVelocityIterations = 4;
            FighterController.Rules = RuleSet.Physics;
            try
            {
                var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                floor.transform.localScale = new Vector3(30f, 1f, 12f);
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.55f, 0.55f, 0.58f) };
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);

                const float gap = 3.2f;
                ProtoFighter MakeProto(string n, float x, Color c, bool fallState)
                {
                    var rd = Ragdoll.Create(n, new Vector3(x, 0.02f, 0f), Quaternion.Euler(0f, 180f, 0f), c);
                    var pf = rd.gameObject.AddComponent<ProtoFighter>();
                    pf.enableGroundPush = fallState;
                    pf.Init(rd);
                    pf.Input = new ProtoInput { aim = new Vector2(0f, -1f) };
                    return pf;
                }
                var p1 = MakeProto("P1", -1.5f * gap, new Color(0.95f, 0.45f, 0.35f), true);
                var p2 = MakeProto("P2", -0.5f * gap, new Color(0.95f, 0.75f, 0.3f), false);
                var p3 = MakeProto("P3", 0.5f * gap, new Color(0.6f, 0.85f, 0.45f), true);
                var oldRd = Ragdoll.Create("Old", new Vector3(1.5f * gap, 0.05f, 0f), Quaternion.Euler(0f, 180f, 0f), new Color(0.35f, 0.6f, 0.95f));
                var old = oldRd.gameObject.AddComponent<FighterController>();
                old.Init();
                old.autoStep = false;
                old.InputSource = new Scripted { value = new FighterInput { aim = new Vector2(0f, -1f) } };

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                cam.fieldOfView = 42f;
                cam.transform.position = new Vector3(0f, 2.4f, -11f);
                cam.transform.LookAt(new Vector3(0f, 0.7f, 0f));
                const int W = 1280, H = 540;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                int steps = Mathf.RoundToInt(seconds / Dt), frame = 0;
                var log = new System.Text.StringBuilder();
                for (int s = 0; s < steps; s++)
                {
                    if (s == 100)
                    {
                        // 옆(+x) 방향으로 가슴을 밀어 화면 안에서 넘어지게
                        p1.Body[Part.Chest].AddForce(Vector3.right * impulse, ForceMode.Impulse);
                        p2.Body[Part.Chest].AddForce(Vector3.right * impulse, ForceMode.Impulse);
                        oldRd[Part.Chest].AddForce(Vector3.right * impulse, ForceMode.Impulse);
                        p3.ForceKO();
                    }
                    p1.Step(Dt); p2.Step(Dt); p3.Step(Dt); old.Step(Dt);
                    Physics.Simulate(Dt);
                    if (s % 4 == 0)
                    {
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                        File.WriteAllBytes(Path.Combine(outDir, $"f{frame:D4}.png"), tex.EncodeToPNG());
                        frame++;
                    }
                    if (s % 25 == 0)
                    {
                        float T(Ragdoll r) => Vector3.Angle(r[Part.Chest].transform.up, Vector3.up);
                        log.Append($"\n t={s * Dt:F2} P1[{p1.State} tilt{T(p1.Body):F0} hip{p1.Body[Part.Hips].position.y:F2} N{p1.SupportN:F0} feet{(p1.FeetGrounded ? 1 : 0)}] P2[{p2.State} tilt{T(p2.Body):F0} hip{p2.Body[Part.Hips].position.y:F2} N{p2.SupportN:F0}] P3[{p3.State} tilt{T(p3.Body):F0} hip{p3.Body[Part.Hips].position.y:F2}] Old[tilt{T(oldRd):F0} hip{oldRd[Part.Hips].position.y:F2}]");
                    }
                }
                RenderTexture.active = null;
                Debug.Log($"[Film] frames={frame} dir={outDir}{log}");
            }
            catch (Exception e)
            {
                Debug.LogError("[Film] EXCEPTION " + e);
            }
            finally
            {
                Physics.simulationMode = prevMode;
                FighterController.Rules = prevRules;
            }
        }
    }
}
