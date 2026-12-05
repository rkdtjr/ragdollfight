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
                    pf.enableRecovery = fallState;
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
