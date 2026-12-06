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
                        RagdollSkin.UpdateAll();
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
        /// 동작 시연 (근접 카메라, 정해진 입력): 서 있기 → 걷기 → 펀치 연타 → 옆걸음 → 상대가 밀려 넘어짐·일어나기 → 헛친 펀치.
        /// -executeMethod RagdollFight.EditorTools.ProtoFilm.RunShow -filmOut DIR [-protoBody chunky] [-protoSet "a=1;b=2"] [-filmCam side|front]
        /// </summary>
        /// <summary>
        /// 기립 장면: 4명 (방향 0/90/180/270°)을 1초에 가슴 앞으로 160 N·s 밀고 5초 촬영. -getupInput none|punch|move
        /// 고정 카메라 (옆·약간 위), 각 선수 위에 번호
        /// </summary>
        public static void RunGetup()
        {
            var args = Environment.GetCommandLineArgs();
            string outDir = "film_getup", inp = "none";
            float yaw0 = 0f;
            var shape = BodyShape.Human;
            var sets = new System.Collections.Generic.List<(System.Reflection.FieldInfo, object)>();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outDir = args[i + 1];
                if (args[i] == "-getupInput") inp = args[i + 1];
                if (args[i] == "-getupYaw") yaw0 = float.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
                if (args[i] == "-protoBody" && args[i + 1].ToLower() == "chunky") shape = BodyShape.Chunky;
                if (args[i] == "-protoSet")
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('=');
                        if (parts.Length != 2) continue;
                        var fi = typeof(ProtoFighter).GetField(parts[0].Trim());
                        if (fi == null) { Debug.Log("[Film] unknown field " + parts[0]); continue; }
                        sets.Add((fi, fi.FieldType == typeof(bool) ? (object)bool.Parse(parts[1]) : float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)));
                    }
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
                floor.transform.localScale = new Vector3(20f, 1f, 20f);
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.78f, 0.62f, 0.6f) };
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.55f);

                var fs = new System.Collections.Generic.List<ProtoFighter>();
                float[] yaws = { yaw0 };
                for (int k = 0; k < 1; k++)
                {
                    var rd = Ragdoll.Create("F" + k, Vector3.up * 0.02f, Quaternion.Euler(0f, yaws[k], 0f), new Color(0.35f, 0.6f, 0.95f), null, shape);
                    var pf = rd.gameObject.AddComponent<ProtoFighter>();
                    foreach (var (fi, v) in sets) fi.SetValue(pf, v);
                    pf.Init(rd);
                    fs.Add(pf);
                }
                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                cam.fieldOfView = 40f;
                Vector3 look = new Vector3(0f, 0.6f, 0f);
                cam.transform.position = look + Quaternion.Euler(15f, 0f, 0f) * new Vector3(0f, 0f, -3.6f);
                cam.transform.LookAt(look);
                const int W = 1280, H = 720;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                var lab = new GameObject("Label").AddComponent<TextMesh>();
                lab.characterSize = 0.012f; lab.fontSize = 60; lab.color = Color.white; lab.anchor = TextAnchor.UpperLeft;
                int frame = 0;
                var log = new System.Text.StringBuilder();
                for (int s = 0; s < 600; s++)
                {
                    float t = s * Dt;
                    for (int k = 0; k < 1; k++)
                    {
                        var f = fs[k];
                        Vector3 fw = Quaternion.Euler(0f, yaws[k], 0f) * Vector3.forward;
                        var pi = new ProtoInput { aim = new Vector2(fw.x, fw.z) };
                        if (t > 1f && inp.Contains("move")) pi.move = new Vector2(fw.x, fw.z);
                        if (t > 1f && inp.Contains("punch")) { int ph = (s / 15) % 4; pi.handR = ph == 0; pi.handL = ph == 2; }
                        f.Input = pi;
                        if (s == 100) f.Body[Part.Chest].AddForce(f.Body[Part.Chest].transform.forward * 160f, ForceMode.Impulse);
                        f.Step(Dt);
                    }
                    Physics.Simulate(Dt);
                    {
                        Vector3 c = fs[0].Com(); c.y = 0.5f;
                        look = s == 0 ? c : Vector3.Lerp(look, c, 0.05f);
                        cam.transform.position = look + Quaternion.Euler(15f, 0f, 0f) * new Vector3(0f, 0f, -3.6f);
                        cam.transform.LookAt(look);
                    }
                    if (s % 4 == 0)
                    {
                        lab.text = $"{t:F2}s  push 160 at 1s, yaw {yaw0:F0}, input={inp}";
                        lab.transform.position = cam.transform.position + cam.transform.forward * 1.5f + cam.transform.up * 0.5f - cam.transform.right * 0.85f;
                        lab.transform.rotation = cam.transform.rotation;
                        RagdollSkin.UpdateAll();
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                        File.WriteAllBytes(Path.Combine(outDir, $"f{frame:D4}.png"), tex.EncodeToPNG());
                        frame++;
                    }
                    if (s % 10 == 0 && s >= 100)
                    {
                        log.Append($"\n t={t:F2}");
                        for (int k = 0; k < 1; k++) { var f = fs[k]; log.Append($" | {k + 1}:{f.State} down{(f.IsDown ? 1 : 0)} w{f.GetUpWeight:F2} tilt{f.Tilt:F0} hipTilt{f.HipTilt:F0} gait{(f.GaitActive ? 1 : 0)} fext{f.ExternalForce.magnitude:F0} sat{f.TiltSaturation:F1} hip{f.Body[Part.Hips].position.y:F2} {f.PhaseL}/{f.PhaseR} {f.GaitDebug()}"); }
                    }
                }
                RenderTexture.active = null;
                Debug.Log($"[Film] getup frames={frame} dir={outDir}{log}");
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

        public static void RunShow()
        {
            string outDir = "film", camMode = "front";
            var shape = BodyShape.Human;
            var sets = new System.Collections.Generic.List<(System.Reflection.FieldInfo, object)>();
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outDir = args[i + 1];
                if (args[i] == "-filmCam") camMode = args[i + 1];
                if (args[i] == "-protoBody" && args[i + 1].ToLower() == "chunky") shape = BodyShape.Chunky;
                if (args[i] == "-protoSet")
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('=');
                        if (parts.Length != 2) continue;
                        var fi = typeof(ProtoFighter).GetField(parts[0].Trim());
                        if (fi == null) { Debug.Log("[Film] unknown field " + parts[0]); continue; }
                        sets.Add((fi, fi.FieldType == typeof(bool) ? (object)bool.Parse(parts[1]) : float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)));
                    }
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
                floor.transform.localScale = new Vector3(20f, 1f, 20f);
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.78f, 0.62f, 0.6f) };
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(55f, -35f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.55f);

                ProtoFighter Make(string n, Vector3 pos, float yaw, Color c)
                {
                    var rd = Ragdoll.Create(n, pos, Quaternion.Euler(0f, yaw, 0f), c, null, shape);
                    var pf = rd.gameObject.AddComponent<ProtoFighter>();
                    foreach (var (fi, v) in sets) fi.SetValue(pf, v);
                    pf.Init(rd);
                    return pf;
                }
                var A = Make("A", new Vector3(-1.4f, 0.02f, 0f), 90f, new Color(0.95f, 0.45f, 0.35f));
                var B = Make("B", new Vector3(0.9f, 0.02f, 0f), -90f, new Color(0.35f, 0.6f, 0.95f));
                A.Opponent = B; B.Opponent = A;

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                cam.fieldOfView = 40f;
                Vector3 look = new Vector3(0f, 0.6f, 0f);
                cam.transform.position = camMode == "side" ? look + Quaternion.Euler(20f, 90f, 0f) * new Vector3(0f, 0f, -5f)
                                                           : look + Quaternion.Euler(32f, 0f, 0f) * new Vector3(0f, 0f, -5.2f);
                cam.transform.LookAt(look);
                const int W = 1280, H = 720;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                var lab = new GameObject("Label").AddComponent<TextMesh>();
                lab.characterSize = 0.012f; lab.fontSize = 60; lab.color = Color.white; lab.anchor = TextAnchor.UpperLeft;

                int steps = 1100, frame = 0;
                float tapLeft = 0f; bool right = false; float nextTap = 0f;
                var log = new System.Text.StringBuilder();
                for (int s = 0; s < steps; s++)
                {
                    float t = s * Dt;
                    var ia = new ProtoInput { aim = new Vector2(1f, 0f) };
                    var ib = new ProtoInput { aim = new Vector2(-1f, 0f) };
                    string phase;
                    Vector3 toB = B.Com() - A.Com(); toB.y = 0f;
                    Vector2 dirAB = new Vector2(toB.x, toB.z).normalized;
                    if (t < 1f) phase = "idle";
                    else if (t < 2.4f) { phase = "walk"; ia.move = new Vector2(1f, 0f); if (toB.magnitude < 0.95f) ia.move = Vector2.zero; }
                    else if (t < 5f)
                    {
                        phase = "punch";
                        ia.aim = dirAB; ia.pitch = 0.2f;
                        if (toB.magnitude > 1.0f) ia.move = dirAB * 0.5f;
                        else if (toB.magnitude < 0.85f) ia.move = -dirAB * 0.4f;
                        if (t >= nextTap) { right = !right; tapLeft = 0.07f; nextTap = t + 0.3f; }
                    }
                    else if (t < 6.5f) { phase = "strafe"; ia.aim = dirAB; ia.move = new Vector2(-dirAB.y, dirAB.x) * 0.8f; }
                    else if (t < 8.5f)
                    {
                        phase = "B pushed: fall + getup";
                        if (s == 650) B.Body[Part.Chest].AddForce(new Vector3(toB.x, 0f, toB.z).normalized * 110f, ForceMode.Impulse);
                        ia.move = t < 7.1f ? -dirAB * 0.8f : Vector2.zero;
                    }
                    else
                    {
                        phase = "B punches while walking in";
                        ib.aim = -dirAB; ib.pitch = 0.2f; ib.move = -dirAB * 0.4f;
                        if (t >= nextTap) { right = !right; tapLeft = 0.07f; nextTap = t + 0.45f; }
                    }
                    if (tapLeft > 0f)
                    {
                        tapLeft -= Dt;
                        var target = phase == "B punches while walking in" ? ib : ia;
                        if (right) target.handR = true; else target.handL = true;
                        if (phase == "B punches while walking in") ib = target; else ia = target;
                    }
                    A.Input = ia; B.Input = ib;
                    A.Step(Dt); B.Step(Dt);
                    Physics.Simulate(Dt);
                    {
                        // 두 선수 중점 따라가기
                        Vector3 mid = (A.Com() + B.Com()) * 0.5f; mid.y = 0.55f;
                        look = s == 0 ? mid : Vector3.Lerp(look, mid, 0.04f);
                        cam.transform.position = camMode == "side" ? look + Quaternion.Euler(8f, 0f, 0f) * new Vector3(0f, 0f, -3.4f)
                                                                   : look + Quaternion.Euler(28f, 0f, 0f) * new Vector3(0f, 0f, -3.8f);
                        cam.transform.LookAt(look);
                    }
                    if (s % 4 == 0)
                    {
                        lab.text = $"{t:F2}s  {phase}";
                        lab.transform.position = cam.transform.position + cam.transform.forward * 1.5f + cam.transform.up * 0.5f - cam.transform.right * 0.85f;
                        lab.transform.rotation = cam.transform.rotation;
                        RagdollSkin.UpdateAll();
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                        File.WriteAllBytes(Path.Combine(outDir, $"f{frame:D4}.png"), tex.EncodeToPNG());
                        frame++;
                    }
                    if (s % 25 == 0 || (t > 7.2f && t < 9.6f && s % 6 == 0))
                        log.Append($"\n t={t:F2} {phase} A[{A.State} tilt{A.Tilt:F0} chestTilt{Vector3.Angle(A.Body[Part.Chest].transform.up, Vector3.up):F0} hip{A.Body[Part.Hips].position.y:F2} whiffs{A.Whiffs}] B[{B.State} tilt{B.Tilt:F0} hip{B.Body[Part.Hips].position.y:F2} down{(B.IsDown ? 1 : 0)} whiffs{B.Whiffs} L{B.PhaseL} R{B.PhaseR} w{B.GetUpWeight:F2} feet{(B.FeetGrounded ? 1 : 0)} {B.DebugHand(true)} | {B.DebugHand(false)}]");
                }
                RenderTexture.active = null;
                Debug.Log($"[Film] show frames={frame} dir={outDir}{log}");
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
                        RagdollSkin.UpdateAll();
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

        /// <summary>
        /// 룰 봇 대 룰 봇 시연: 반지름 3 m 경기장, 링아웃 시 1.5초 뒤 다음 판. 머리 위에 봇 상태 표시.
        /// -executeMethod RagdollFight.EditorTools.ProtoFilm.RunBots -filmOut DIR -filmSeconds 45 -filmSeed 0
        /// </summary>
        public static void RunBots()
        {
            string outDir = "film";
            float seconds = 45f;
            int seed = 0;
            float botPunchMin = -1f, botPunchMax = -1f, followDist = 0f;
            var shape = BodyShape.Human;
            var sets = new System.Collections.Generic.List<(System.Reflection.FieldInfo, object)>();
            Vector3 followMid = Vector3.zero;
            var botSets = new System.Collections.Generic.List<(System.Reflection.FieldInfo, object)>();
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outDir = args[i + 1];
                if (args[i] == "-filmSeconds") seconds = float.Parse(args[i + 1]);
                if (args[i] == "-filmSeed") seed = int.Parse(args[i + 1]);
                if (args[i] == "-filmFollow") followDist = float.Parse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture);
                if (args[i] == "-botPunch") { var pp = args[i + 1].Split(','); botPunchMin = float.Parse(pp[0], System.Globalization.CultureInfo.InvariantCulture); botPunchMax = float.Parse(pp[1], System.Globalization.CultureInfo.InvariantCulture); }
                if (args[i] == "-protoBody" && args[i + 1].ToLower() == "chunky") shape = BodyShape.Chunky;
                if (args[i] == "-botSet")
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('=');
                        if (parts.Length != 2) continue;
                        var fi = typeof(ProtoBot).GetField(parts[0].Trim());
                        if (fi == null) { Debug.Log("[Film] unknown bot field " + parts[0]); continue; }
                        botSets.Add((fi, float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)));
                    }
                if (args[i] == "-protoSet")
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('=');
                        if (parts.Length != 2) continue;
                        var fi = typeof(ProtoFighter).GetField(parts[0].Trim());
                        if (fi == null) { Debug.Log("[Film] unknown field " + parts[0]); continue; }
                        sets.Add((fi, fi.FieldType == typeof(bool) ? (object)bool.Parse(parts[1]) : float.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)));
                    }
            }
            Directory.CreateDirectory(outDir);
            var prevMode = Physics.simulationMode;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Physics.simulationMode = SimulationMode.Script;
            Physics.defaultSolverIterations = 12;
            Physics.defaultSolverVelocityIterations = 4;
            try
            {
                const float R = 3f;
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);
                var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                cam.fieldOfView = 40f;
                cam.transform.position = new Vector3(0f, 6.5f, -9.5f);
                cam.transform.LookAt(new Vector3(0f, 0.3f, 0f));
                const int W = 1280, H = 720;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                TextMesh Label(Color c)
                {
                    var go = new GameObject("Label");
                    var tm = go.AddComponent<TextMesh>();
                    tm.font = font;
                    go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                    tm.fontSize = 48; tm.characterSize = 0.05f; tm.anchor = TextAnchor.LowerCenter; tm.color = c;
                    return tm;
                }
                Color cA = new Color(0.95f, 0.45f, 0.35f), cB = new Color(0.35f, 0.6f, 0.95f);
                var labA = Label(cA); var labB = Label(cB);

                Transform root = null;
                ProtoFighter A = null, B = null;
                ProtoBot botA = null, botB = null;
                int round = 0, winsA = 0, winsB = 0;
                void NewRound()
                {
                    if (root != null) UnityEngine.Object.DestroyImmediate(root.gameObject);
                    root = new GameObject("Round").transform;
                    Arena.Create(root, R);
                    ProtoFighter Make(string n, Vector3 pos, float yaw, Color c)
                    {
                        var rd = Ragdoll.Create(n, pos, Quaternion.Euler(0f, yaw, 0f), c, root, shape);
                        var pf = rd.gameObject.AddComponent<ProtoFighter>();
                        foreach (var (fi, v) in sets) fi.SetValue(pf, v);
                        pf.Init(rd);
                        return pf;
                    }
                    A = Make("A", new Vector3(-0.9f, 0.02f, 0f), 90f, cA);
                    B = Make("B", new Vector3(0.9f, 0.02f, 0f), -90f, cB);
                    A.Opponent = B; B.Opponent = A;
                    botA = new ProtoBot(A, B, Vector3.zero, R, seed * 1000 + round * 2 + 1);
                    botB = new ProtoBot(B, A, Vector3.zero, R, seed * 1000 + round * 2 + 2);
                    if (botPunchMin > 0f) foreach (var bt in new[] { botA, botB }) { bt.punchIntervalMin = botPunchMin; bt.punchIntervalMax = botPunchMax; }
                    foreach (var bt in new[] { botA, botB }) foreach (var (fi, v) in botSets) fi.SetValue(bt, v);
                    round++;
                }
                NewRound();

                int steps = Mathf.RoundToInt(seconds / Dt), frame = 0;
                float outTimer = -1f;
                var log = new System.Text.StringBuilder();
                string prevA = "", prevB = "";
                for (int s = 0; s < steps; s++)
                {
                    A.Input = botA.Tick(Dt);
                    B.Input = botB.Tick(Dt);
                    A.Step(Dt); B.Step(Dt);
                    Physics.Simulate(Dt);
                    string mA = A.State == BodyState.KO ? "KO" : botA.mode.ToString(), mB = B.State == BodyState.KO ? "KO" : botB.mode.ToString();
                    if (s % 50 == 0) log.Append($"\n   . t={s * Dt:F2} A:{mA} sta{A.Stamina:F2} exh{A.Exhausted} grips{A.GripCount} {A.DebugHand(false)} | B:{mB} sta{B.Stamina:F2} exh{B.Exhausted} grips{B.GripCount} {B.DebugHand(false)}");
                    if (mA != prevA || mB != prevB) { log.Append($"\n t={s * Dt:F2} r{round} A:{mA} B:{mB} staA{A.Stamina:F2} staB{B.Stamina:F2}"); prevA = mA; prevB = mB; }
                    bool outA = A.Body[Part.Hips].position.y < -1f, outB = B.Body[Part.Hips].position.y < -1f;
                    if (outTimer < 0f && (outA || outB))
                    {
                        outTimer = 1.5f;
                        if (outB && !outA) winsA++; else if (outA && !outB) winsB++;
                        log.Append($"\n t={s * Dt:F2} RINGOUT A={outA} B={outB}");
                    }
                    if (outTimer >= 0f) { outTimer -= Dt; if (outTimer < 0f) NewRound(); }

                    if (followDist > 0f)
                    {
                        // 두 선수 중점을 따라가는 근접 카메라 (위 50°, 거리 followDist)
                        Vector3 mid = (A.Com() + B.Com()) * 0.5f;
                        if (mid.y < -0.5f) mid.y = 0.5f;
                        followMid = s == 0 ? mid : Vector3.Lerp(followMid, mid, 0.05f);
                        cam.transform.position = followMid + Quaternion.Euler(50f, 0f, 0f) * new Vector3(0f, 0f, -followDist);
                        cam.transform.LookAt(followMid);
                    }
                    if (s % 4 == 0)
                    {
                        labA.text = mA; labB.text = mB;
                        labA.transform.position = A.Body[Part.Head].position + Vector3.up * 0.35f;
                        labB.transform.position = B.Body[Part.Head].position + Vector3.up * 0.35f;
                        labA.transform.rotation = labB.transform.rotation = cam.transform.rotation;
                        RagdollSkin.UpdateAll();
                        cam.Render();
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                        tex.Apply();
                        File.WriteAllBytes(Path.Combine(outDir, $"f{frame:D4}.png"), tex.EncodeToPNG());
                        frame++;
                    }
                }
                RenderTexture.active = null;
                Debug.Log($"[Film] bots frames={frame} rounds={round} winsA={winsA} winsB={winsB}{log}");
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
                        RagdollSkin.UpdateAll();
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
