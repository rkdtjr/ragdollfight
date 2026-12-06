using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RagdollFight.EditorTools
{
    /// <summary>ProtoFighter 강화학습용 씬 생성 및 Linux/Windows 빌드</summary>
    public static class ProtoTrainingBuild
    {
        const string ScenePath = "Assets/Scenes/ProtoTraining.unity";

        public static void CreateScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("ProtoTrainingManager").AddComponent<ProtoTrainingManager>();

            var cam = new GameObject("Main Camera").AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.transform.position = new Vector3(15f, 35f, -15f);
            cam.transform.rotation = Quaternion.Euler(55f, 0f, 0f);
            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        public static void BuildLinux()
        {
            Physics.simulationMode = SimulationMode.FixedUpdate;
            CreateScene();
            string output = "env/ProtoTrain.x86_64";
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-buildOutput") output = args[i + 1];

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
            PlayerSettings.runInBackground = true;
            PlayerSettings.usePlayerLog = true;

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = BuildTarget.StandaloneLinux64,
                options = BuildOptions.None,
            });
            Debug.Log($"[ProtoTrainingBuild] {report.summary.result} -> {output} ({report.summary.totalErrors} errors)");
            if (!EditorApplication.isPlaying && Application.isBatchMode)
                EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
        }
    }
}
