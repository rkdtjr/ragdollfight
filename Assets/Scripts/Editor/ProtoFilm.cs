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
                            log.Append($" pull[grip{a.GripCount} tiltA{a.Tilt:F0} Fext{a.ExternalForce.magnitude:F0} downA{(a.IsDown ? 1 : 0)} tiltB{b.Tilt:F0} sta{a.Stamina:F2}]");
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
        /// 외형 근접 확인: 1명, 자세 4개 (서기·오른손 펀치 타격·만세·왼손 뻗기) × 카메라 3개 (정면·3/4·옆) → 한 장 PNG (-filmOut 파일 경로)
        /// </summary>
        public static void RunPortrait()
        {
            var args = Environment.GetCommandLineArgs();
            string outPng = "portrait.png";
            var shape = BodyShape.Chunky;
            var sets = new System.Collections.Generic.List<(string, string)>();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outPng = args[i + 1];
                if (args[i] == "-protoSet")
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('=');
                        if (parts.Length != 2) continue;
                        sets.Add((parts[0].Trim(), parts[1].Trim()));
                    }
            }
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
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.55f);

                var rd = Ragdoll.Create("P", Vector3.up * 0.02f, Quaternion.identity, new Color(0.35f, 0.6f, 0.95f), null, shape);
                var pf = rd.gameObject.AddComponent<ProtoFighter>();
                foreach (var (pk, pv) in sets) pf.ApplyParam(pk, pv);
                pf.Init(rd);

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                cam.fieldOfView = 35f;
                const int T = 480;
                var rt = new RenderTexture(T, T, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                // 열 = 카메라 (정면, 3/4, 옆), 행 = 자세 (위에서부터 서기·펀치·만세·뻗기)
                float[] camYaw = { 180f, 140f, 90f };
                string[] poses = { "idle", "punch", "raise", "reach" };
                float[] shotT = { 1.4f, 1.62f, 3.3f, 4.6f };
                var big = new Texture2D(T * 3, T * 4, TextureFormat.RGB24, false);
                int shot = 0;
                for (int s = 0; s < 500 && shot < 4; s++)
                {
                    float t = s * Dt;
                    var pi = new ProtoInput { aim = new Vector2(0f, 1f) };
                    if (t >= 1.5f && t < 1.57f) pi.handR = true;
                    if (t >= 2.5f && t < 3.5f) pi.raise = true;
                    if (t >= 3.8f) pi.handL = true;
                    pf.Input = pi;
                    pf.Step(Dt);
                    Physics.Simulate(Dt);
                    if (t + 1e-4f >= shotT[shot])
                    {
                        RagdollSkin.UpdateAll();
                        Vector3 look = rd[Part.Chest].position + Vector3.up * 0.1f;
                        for (int c = 0; c < 3; c++)
                        {
                            cam.transform.position = look + Quaternion.Euler(10f, camYaw[c], 0f) * new Vector3(0f, 0f, -2.6f);
                            cam.transform.LookAt(look);
                            cam.Render();
                            RenderTexture.active = rt;
                            big.ReadPixels(new Rect(0, 0, T, T), c * T, (3 - shot) * T);
                        }
                        Debug.Log($"[Film] portrait {poses[shot]} t={t:F2} phaseR={pf.PhaseR} phaseL={pf.PhaseL}");
                        shot++;
                    }
                }
                big.Apply();
                RenderTexture.active = null;
                File.WriteAllBytes(outPng, big.EncodeToPNG());
                Debug.Log($"[Film] portrait saved {outPng}");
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
        /// 기립 장면: 4명 (방향 0/90/180/270°)을 1초에 가슴 앞으로 160 N·s 밀고 5초 촬영. -getupInput none|punch|move
        /// 고정 카메라 (옆·약간 위), 각 선수 위에 번호
        /// </summary>
        public static void RunGetup()
        {
            var args = Environment.GetCommandLineArgs();
            string outDir = "film_getup", inp = "none";
            float yaw0 = 0f;
            var shape = BodyShape.Human;
            var sets = new System.Collections.Generic.List<(string, string)>();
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
                        sets.Add((parts[0].Trim(), parts[1].Trim()));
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
                    foreach (var (pk, pv) in sets) pf.ApplyParam(pk, pv);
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
            var sets = new System.Collections.Generic.List<(string, string)>();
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
                        sets.Add((parts[0].Trim(), parts[1].Trim()));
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
                    foreach (var (pk, pv) in sets) pf.ApplyParam(pk, pv);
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
            var sets = new System.Collections.Generic.List<(string, string)>();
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
                        sets.Add((parts[0].Trim(), parts[1].Trim()));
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
                        foreach (var (pk, pv) in sets) pf.ApplyParam(pk, pv);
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

        /// <summary>
        /// 참고 영상 옥상 장면과 같은 상황: 직사각형 옥상 (6 × 5 m, 둘레 낮은 담 0.35 m, 뒤쪽 난간 1 m), 바깥은 낭떠러지.
        /// 1:1 룰 봇 (펀치 간격 0.15~0.25 s). 카메라: 남쪽 위 55°에서 두 선수 중점 추적. 떨어지면 1.5 s 뒤 다음 판.
        /// -executeMethod RagdollFight.EditorTools.ProtoFilm.RunRooftop -filmOut DIR -filmSeconds 40 -filmSeed 0 [-protoSet] [-botSet]
        /// </summary>
        public static void RunRooftop()
        {
            string outDir = "film"; float seconds = 40f; int seed = 0;
            var sets = new System.Collections.Generic.List<(string, string)>();
            var botSets = new System.Collections.Generic.List<(System.Reflection.FieldInfo, float)>();
            var args = Environment.GetCommandLineArgs();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outDir = args[i + 1];
                if (args[i] == "-filmSeconds") seconds = float.Parse(args[i + 1], inv);
                if (args[i] == "-filmSeed") seed = int.Parse(args[i + 1]);
                if (args[i] == "-protoSet")
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('='); if (parts.Length != 2) continue;
                        sets.Add((parts[0].Trim(), parts[1].Trim()));
                    }
                if (args[i] == "-botSet")
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('='); if (parts.Length != 2) continue;
                        var fi = typeof(ProtoBot).GetField(parts[0].Trim()); if (fi == null) { Debug.Log("[Film] unknown bot field " + parts[0]); continue; }
                        botSets.Add((fi, float.Parse(parts[1], inv)));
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
                const float HX = 3f, HZ = 2.5f, wallH = 0.35f, wallT = 0.25f, railH = 1.0f;
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientLight = new Color(0.55f, 0.5f, 0.52f);

                Material Mat(Color c) { var m = new Material(Shader.Find("Standard")); m.color = c; return m; }
                var physMat = new PhysicsMaterial("Roof") { dynamicFriction = 0.6f, staticFriction = 0.6f };
                var scene = new GameObject("Rooftop").transform;
                GameObject Box(string n, Vector3 c, Vector3 size, Material m)
                {
                    var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    g.name = n; g.transform.SetParent(scene, false);
                    g.transform.position = c; g.transform.localScale = size;
                    g.GetComponent<Renderer>().sharedMaterial = m;
                    g.GetComponent<Collider>().sharedMaterial = physMat;
                    return g;
                }
                var roofM = Mat(new Color(0.42f, 0.38f, 0.40f)); var brickM = Mat(new Color(0.85f, 0.68f, 0.52f)); var railM = Mat(new Color(0.6f, 0.62f, 0.65f));
                Box("Roof", new Vector3(0f, -1.6f, 0f), new Vector3(2f * HX, 3f, 2f * HZ), brickM);
                Box("RoofTop", new Vector3(0f, -0.05f, 0f), new Vector3(2f * HX - 0.02f, 0.1f, 2f * HZ - 0.02f), roofM);
                // 낮은 담: 남·동·서
                Box("WallS", new Vector3(0f, wallH / 2f, -HZ + wallT / 2f), new Vector3(2f * HX, wallH, wallT), brickM);
                Box("WallE", new Vector3(HX - wallT / 2f, wallH / 2f, 0f), new Vector3(wallT, wallH, 2f * HZ), brickM);
                Box("WallW", new Vector3(-HX + wallT / 2f, wallH / 2f, 0f), new Vector3(wallT, wallH, 2f * HZ), brickM);
                // 북쪽 난간: 기둥 + 가로대 2개
                for (float x = -HX + 0.1f; x <= HX; x += 1f) Box("Post", new Vector3(x, railH / 2f, HZ - 0.08f), new Vector3(0.08f, railH, 0.08f), railM);
                Box("RailTop", new Vector3(0f, railH, HZ - 0.08f), new Vector3(2f * HX, 0.07f, 0.07f), railM);
                Box("RailMid", new Vector3(0f, 0.55f, HZ - 0.08f), new Vector3(2f * HX, 0.06f, 0.06f), railM);
                // 바닥 아래 먼 땅 (배경)
                var ground = Box("Street", new Vector3(0f, -12f, 0f), new Vector3(60f, 1f, 60f), Mat(new Color(0.9f, 0.82f, 0.86f)));

                float EdgeDist(Vector3 p) => Mathf.Min(HX - Mathf.Abs(p.x), HZ - Mathf.Abs(p.z));
                Vector2 Outward(Vector3 p) => HX - Mathf.Abs(p.x) < HZ - Mathf.Abs(p.z) ? new Vector2(Mathf.Sign(p.x), 0f) : new Vector2(0f, Mathf.Sign(p.z));

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.93f, 0.85f, 0.88f);
                cam.fieldOfView = 40f;
                const int W = 1280, H = 720;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                Color cA = new Color(0.35f, 0.85f, 0.8f), cB = new Color(0.98f, 0.6f, 0.25f);
                Transform root = null; ProtoFighter A = null, B = null; ProtoBot botA = null, botB = null;
                int round = 0;
                void NewRound()
                {
                    if (root != null) UnityEngine.Object.DestroyImmediate(root.gameObject);
                    root = new GameObject("Round").transform;
                    ProtoFighter Make(string n, Vector3 pos, float yaw, Color c)
                    {
                        var rd = Ragdoll.Create(n, pos, Quaternion.Euler(0f, yaw, 0f), c, root, BodyShape.Chunky);
                        var pf = rd.gameObject.AddComponent<ProtoFighter>();
                        foreach (var (pk, pv) in sets) pf.ApplyParam(pk, pv);
                        pf.Init(rd);
                        return pf;
                    }
                    A = Make("A", new Vector3(-1.0f, 0.02f, 0.3f), 90f, cA);
                    B = Make("B", new Vector3(1.0f, 0.02f, 0.3f), -90f, cB);
                    A.Opponent = B; B.Opponent = A;
                    botA = new ProtoBot(A, B, Vector3.zero, HZ, seed * 1000 + round * 2 + 1);
                    botB = new ProtoBot(B, A, Vector3.zero, HZ, seed * 1000 + round * 2 + 2);
                    foreach (var bt in new[] { botA, botB })
                    {
                        bt.punchIntervalMin = 0.15f; bt.punchIntervalMax = 0.25f;
                        bt.edgeDistFn = EdgeDist; bt.outwardFn = Outward;
                        foreach (var (fi, v) in botSets) fi.SetValue(bt, v);
                    }
                    round++;
                }
                NewRound();

                int steps = Mathf.RoundToInt(seconds / Dt), frame = 0;
                float outTimer = -1f; Vector3 mid0 = Vector3.zero;
                var log = new System.Text.StringBuilder();
                string prevA = "", prevB = "";
                // 자세 통계 (둘 다 KO 아니고 서 있을 때): 가슴 기울기 평균, 30° 넘는 비율, 골반 높이, 거리
                double sumTilt = 0, sumHip = 0, sumDist = 0, sumHipTilt = 0, sumWaist = 0, sumLean = 0; int nPose = 0, nOver30 = 0, nOver50 = 0, nDown = 0, nAll = 0;
                // 상대 움직임 (둘 다 서 있을 때): 두 선수 축 회전 속도, 거리 평균·표준편차, 골반 수평 속도
                double sumRot = 0, sumD = 0, sumD2 = 0, sumV = 0; int nRel = 0; float prevAx = float.NaN;
                for (int s = 0; s < steps; s++)
                {
                    if (A.State != BodyState.KO && B.State != BodyState.KO && outTimer < 0f)
                        foreach (var f in new[] { A, B })
                        {
                            nAll++;
                            if (f.IsDown || f.GetUpWeight > 0.3f) { nDown++; continue; }
                            float tl = f.Tilt; sumTilt += tl; nPose++;
                            if (tl > 30f) nOver30++; if (tl > 50f) nOver50++;
                            sumHip += f.Body[Part.Hips].position.y;
                            sumHipTilt += Vector3.Angle(f.Body[Part.Hips].transform.up, Vector3.up);
                            sumWaist += Vector3.Angle(f.Body[Part.Chest].transform.up, f.Body[Part.Hips].transform.up);
                            Vector3 dd = A.Body[Part.Hips].position - B.Body[Part.Hips].position; dd.y = 0f; sumDist += dd.magnitude;
                        }
                    {
                        bool up = A.State != BodyState.KO && B.State != BodyState.KO && outTimer < 0f && !A.IsDown && !B.IsDown && A.GetUpWeight < 0.3f && B.GetUpWeight < 0.3f;
                        Vector3 ab = B.Body[Part.Hips].position - A.Body[Part.Hips].position; ab.y = 0f;
                        float ax = Mathf.Atan2(ab.x, ab.z) * Mathf.Rad2Deg;
                        if (up && !float.IsNaN(prevAx))
                        {
                            sumRot += Mathf.Abs(Mathf.DeltaAngle(prevAx, ax)) / Dt; float dm = ab.magnitude; sumD += dm; sumD2 += dm * dm;
                            Vector3 va = A.Body[Part.Hips].linearVelocity, vb = B.Body[Part.Hips].linearVelocity; va.y = 0f; vb.y = 0f;
                            sumV += (va.magnitude + vb.magnitude) * 0.5f; nRel++;
                        }
                        prevAx = up ? ax : float.NaN;
                    }
                    A.Input = botA.Tick(Dt); B.Input = botB.Tick(Dt);
                    A.Step(Dt); B.Step(Dt);
                    Physics.Simulate(Dt);
                    string mA = A.State == BodyState.KO ? "KO" : botA.mode.ToString(), mB = B.State == BodyState.KO ? "KO" : botB.mode.ToString();
                    if (mA != prevA || mB != prevB) { log.Append($"\n t={s * Dt:F2} r{round} A:{mA} B:{mB}"); prevA = mA; prevB = mB; }
                    bool outA = A.Body[Part.Hips].position.y < -1.5f, outB = B.Body[Part.Hips].position.y < -1.5f;
                    if (outTimer < 0f && (outA || outB)) { outTimer = 1.5f; log.Append($"\n t={s * Dt:F2} FALL A={outA} B={outB}"); }
                    if (outTimer >= 0f) { outTimer -= Dt; if (outTimer < 0f) NewRound(); }

                    Vector3 mid = (A.Com() + B.Com()) * 0.5f; mid.y = Mathf.Max(mid.y, 0.4f);
                    mid0 = s == 0 ? mid : Vector3.Lerp(mid0, mid, 0.04f);
                    cam.transform.position = mid0 + Quaternion.Euler(55f, 0f, 0f) * new Vector3(0f, 0f, -7.5f);
                    cam.transform.LookAt(mid0);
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
                }
                RenderTexture.active = null;
                Debug.Log($"[Film] rooftop frames={frame} rounds={round} down {100f * nDown / Mathf.Max(1, nAll):F0}% | standing pose: tilt mean {sumTilt / Mathf.Max(1, nPose):F1} >30° {100f * nOver30 / Mathf.Max(1, nPose):F0}% >50° {100f * nOver50 / Mathf.Max(1, nPose):F0}% hipY {sumHip / Mathf.Max(1, nPose):F2} hipTilt {sumHipTilt / Mathf.Max(1, nPose):F1} waist {sumWaist / Mathf.Max(1, nPose):F1} leanTarget {sumLean / Mathf.Max(1, nPose):F1} dist {sumDist / Mathf.Max(1, nPose):F2} | rel: axisRot {sumRot / Mathf.Max(1, nRel):F0}°/s distSD/mean {System.Math.Sqrt(System.Math.Max(0, sumD2 / Mathf.Max(1, nRel) - (sumD / Mathf.Max(1, nRel)) * (sumD / Mathf.Max(1, nRel)))) / (sumD / Mathf.Max(1, nRel)):F2} hipSpeed {sumV / Mathf.Max(1, nRel):F2}{log}");
            }
            catch (Exception e) { Debug.LogError("[Film] EXCEPTION " + e); }
            finally { Physics.simulationMode = prevMode; }
        }

        /// <summary>점프 · 발차기 · 점프 드롭킥 · 박치기 시연 8초 영상</summary>
        public static void RunMoves()
        {
            string outDir = "moves_film";
            var sets = new System.Collections.Generic.List<(string, string)>();
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-filmOut") outDir = args[i + 1];
                if (args[i] == "-protoSet")
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('='); if (parts.Length != 2) continue;
                        sets.Add((parts[0].Trim(), parts[1].Trim()));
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
                floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.68f, 0.65f, 0.63f) };
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50f, -35f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.58f);

                ProtoFighter Make(string n, Vector3 pos, float yaw, Color c)
                {
                    var rd = Ragdoll.Create(n, pos, Quaternion.Euler(0f, yaw, 0f), c, null, BodyShape.Chunky);
                    var pf = rd.gameObject.AddComponent<ProtoFighter>();
                    pf.ApplyBasePreset();
                    foreach (var (pk, pv) in sets) pf.ApplyParam(pk, pv);
                    pf.Init(rd);
                    return pf;
                }
                var A = Make("A", new Vector3(-0.75f, 0.02f, 0f), 90f, new Color(0.35f, 0.85f, 0.8f));
                var B = Make("B", new Vector3(0.75f, 0.02f, 0f), -90f, new Color(0.98f, 0.6f, 0.25f));
                A.Opponent = B; B.Opponent = A;
                B.koImpulseScale = 9999f; // 시연 중 B가 KO로 쓰러지지 않게

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.15f, 0.17f, 0.21f);
                cam.fieldOfView = 38f;
                const int W = 960, H = 540;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                var lab = new GameObject("Label").AddComponent<TextMesh>();
                lab.characterSize = 0.015f; lab.fontSize = 64; lab.color = Color.white; lab.anchor = TextAnchor.UpperLeft;

                Vector3 look = new Vector3(0f, 0.8f, 0f);
                int frame = 0;
                for (int s = 0; s < 980; s++)
                {
                    float t = s * Dt;
                    Vector3 dd = B.Com() - A.Com(); dd.y = 0f;
                    float dist = dd.magnitude;
                    Vector2 dir = dist > 1e-4f ? new Vector2(dd.x / dist, dd.z / dist) : Vector2.right;
                    var piA = new ProtoInput { aim = dir };
                    var piB = new ProtoInput { aim = -dir };
                    string label = "READY";

                    if (t >= 0.5f && t < 1.8f)
                    {
                        label = "1. JUMP";
                        piA.jump = t >= 0.6f && t < 0.65f;
                    }
                    else if (t >= 1.8f && t < 4.0f)
                    {
                        label = "2. KICK";
                        piA.move = dist > 0.72f ? dir * 0.8f : Vector2.zero;
                        piA.kick = (t >= 2.1f && t < 2.15f) || (t >= 3.0f && t < 3.05f);
                    }
                    else if (t >= 4.0f && t < 6.8f)
                    {
                        label = "3. RUN + JUMP + KICK (DROPKICK)";
                        piA.move = t < 4.35f ? -dir * 0.8f : (t < 5.0f ? dir * 1.0f : Vector2.zero);
                        piA.jump = t >= 4.75f && t < 4.80f;
                        piA.kick = t >= 4.88f && t < 4.94f;
                    }
                    else if (t >= 6.8f)
                    {
                        label = "4. STANDING & RUN+JUMP HEADBUTT";
                        if (t < 8.0f)
                        {
                            piA.move = dist > 0.65f ? dir * 0.9f : Vector2.zero;
                            piA.headbutt = t >= 7.2f && t < 7.25f;
                        }
                        else
                        {
                            piA.move = t < 8.4f ? -dir * 0.8f : (t < 9.1f ? dir * 1.0f : Vector2.zero);
                            piA.jump = t >= 8.85f && t < 8.90f;
                            piA.headbutt = t >= 8.98f && t < 9.04f;
                        }
                    }

                    A.Input = piA; B.Input = piB;
                    A.Step(Dt); B.Step(Dt);
                    Physics.Simulate(Dt);

                    Vector3 mid = (A.Com() + B.Com()) * 0.5f; mid.y = 0.8f;
                    look = s == 0 ? mid : Vector3.Lerp(look, mid, 0.06f);
                    cam.transform.position = look + new Vector3(0.4f, 0.7f, -4.2f);
                    cam.transform.LookAt(look);

                    if (s % 4 == 0)
                    {
                        lab.text = $"{t:F1}s  {label}";
                        lab.transform.position = cam.transform.position + cam.transform.forward * 1.5f + cam.transform.up * 0.46f - cam.transform.right * 0.82f;
                        lab.transform.rotation = cam.transform.rotation;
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
                Debug.Log($"[Film] moves frames={frame} A: jumps={A.JumpCount} kicks={A.KickCount} hb={A.HeadbuttCount} | B: hits={B.CleanHitsTaken}");
            }
            catch (Exception e) { Debug.LogError("[Film] EXCEPTION " + e); }
            finally { Physics.simulationMode = prevMode; }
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

        /// <summary>
        /// 순수 뉴턴 들기 저항 데모:
        /// 왼쪽 = KO된 상대 들기 (축 늘어짐 -> 안정적 들기·운반),
        /// 오른쪽 = 살아있는 상대 들기 + 위에서 야랄발광(펀치·킥·박치기·몸비틀기 -> 합성 CoM 이탈 + 지렛대 토크로 밑에 사람 휘청·제어 붕괴).
        /// -executeMethod RagdollFight.EditorTools.ProtoFilm.RunLiftStruggle -filmOut DIR
        /// </summary>
        public static void RunLiftStruggle()
        {
            string outDir = "film_lift_struggle";
            float seconds = 6.0f;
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
                floor.transform.localScale = new Vector3(24f, 1f, 12f);
                floor.transform.position = new Vector3(0f, -0.5f, 0f);
                floor.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Standard")) { color = new Color(0.45f, 0.45f, 0.48f) };
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                light.shadows = LightShadows.Soft;
                RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.5f);

                ProtoFighter Make(string n, Vector3 pos, Vector2 aim, Color c, float horizScale)
                {
                    float yaw = Mathf.Atan2(aim.x, aim.y) * Mathf.Rad2Deg;
                    var rd = Ragdoll.Create(n, pos + new Vector3(0f, 0.02f, 0f), Quaternion.Euler(0f, yaw, 0f), c, null, BodyShape.Chunky);
                    var pf = rd.gameObject.AddComponent<ProtoFighter>();
                    pf.ApplyBasePreset();
                    pf.liftHorizScale = horizScale;
                    pf.Init(rd);
                    pf.Input = new ProtoInput { aim = aim };
                    return pf;
                }

                // 2-way 비교 (liftHorizScale=0.0):
                // 왼쪽(파랑+주황): KO 상대 들기 & 운반
                // 오른쪽(초록+빨강): 살아있는 상대가 들렸을 때 아래(밑에 사람) 조준해 펀치·킥 반격!
                var lLift = Make("KO_Lifter", new Vector3(-2.45f, 0f, 0f), new Vector2(1f, 0f), new Color(0.28f, 0.65f, 0.95f), 0.0f);
                var lTgt  = Make("KO_Target", new Vector3(-1.85f, 0f, 0f), new Vector2(-1f, 0f), new Color(0.95f, 0.60f, 0.25f), 0.0f);
                lLift.Opponent = lTgt; lTgt.Opponent = lLift;
                lTgt.ForceKO();

                var rLift = Make("Live_Lifter", new Vector3(1.85f, 0f, 0f), new Vector2(1f, 0f), new Color(0.30f, 0.85f, 0.55f), 0.0f);
                var rTgt  = Make("Live_Struggler", new Vector3(2.45f, 0f, 0f), new Vector2(-1f, 0f), new Color(0.95f, 0.30f, 0.30f), 0.0f);
                rLift.Opponent = rTgt; rTgt.Opponent = rLift;

                var cam = new GameObject("Cam").AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
                cam.fieldOfView = 38f;
                cam.transform.position = new Vector3(0f, 2.2f, -8.8f);
                cam.transform.LookAt(new Vector3(0f, 1.0f, 0f));
                const int W = 1280, H = 540;
                var rt = new RenderTexture(W, H, 24) { antiAliasing = 4 };
                cam.targetTexture = rt;
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

                int steps = Mathf.RoundToInt(seconds / Dt), frame = 0;
                var log = new System.Text.StringBuilder();
                for (int s = 0; s < steps; s++)
                {
                    float t = s * Dt;
                    // 왼쪽: KO 상대 주워 올려 앞으로 운반
                    Vector2 lMove = t < 0.7f ? new Vector2(0.8f, 0f) : (t >= 2.0f ? new Vector2(0f, -0.55f) : Vector2.zero);
                    bool lRaise = lLift.GripCount >= 1 && t >= 0.8f;
                    lLift.Input = new ProtoInput { move = lMove, aim = new Vector2(1f, 0f), pitch = t < 0.8f ? -0.35f : 0.35f, handL = true, handR = true, raise = lRaise };
                    lTgt.Input = new ProtoInput();

                    // 오른쪽: 살아있는 상대 들기 -> 빨강이 밑에 사람 방향(아래쪽 pitch=-0.6)으로 펀치·킥 반격!
                    Vector2 rMove = t < 0.7f ? new Vector2(0.8f, 0f) : (t >= 2.0f ? new Vector2(0f, -0.55f) : Vector2.zero);
                    bool rRaise = rLift.GripCount >= 1 && t >= 0.8f;
                    rLift.Input = new ProtoInput { move = rMove, aim = new Vector2(1f, 0f), pitch = t < 0.8f ? 0.15f : 0.35f, handL = true, handR = true, raise = rRaise };

                    Vector3 toLift = rLift.Body[Part.Head].position - rTgt.Body[Part.Hips].position;
                    Vector2 aimDown = new Vector2(toLift.x, toLift.z);
                    if (aimDown.sqrMagnitude < 1e-4f) aimDown = new Vector2(-1f, 0f);
                    if (t >= 0.9f && rLift.GripCount > 0)
                    {
                        rTgt.Input = new ProtoInput
                        {
                            move = new Vector2(Mathf.Cos(t * 7f), Mathf.Sin(t * 7f)),
                            aim = aimDown.normalized,
                            pitch = -0.6f,
                            handL = (s % 28) < 5,
                            handR = ((s + 14) % 28) < 5,
                            kick = (s % 45) < 6,
                        };
                    }
                    else
                    {
                        rTgt.Input = new ProtoInput { aim = aimDown.normalized };
                    }

                    lLift.Step(Dt); lTgt.Step(Dt); rLift.Step(Dt); rTgt.Step(Dt);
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
                    if (s % 50 == 0)
                    {
                        log.Append($"\n t={t:F2}  KO[g={lLift.GripCount} tilt={lLift.Tilt:F0} y={lTgt.Com().y:F2}]"
                                 + $"  Live[g={rLift.GripCount} tilt={rLift.Tilt:F0} ko={(rLift.State == BodyState.KO ? 1 : 0)} punches={rTgt.PunchCount} hits={rLift.CleanHitsTaken} y={rTgt.Com().y:F2}]");
                    }
                }
                RenderTexture.active = null;
                Debug.Log($"[LiftStruggle] frames={frame} dir={outDir}{log}");
            }
            catch (Exception e)
            {
                Debug.LogError("[LiftStruggle] EXCEPTION " + e);
            }
            finally
            {
                Physics.simulationMode = prevMode;
            }
        }
    }
}
