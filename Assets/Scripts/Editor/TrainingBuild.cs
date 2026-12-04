using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RagdollFight.EditorTools
{
    /// <summary>
    /// 학습용 씬(Assets/Scenes/Training.unity)을 만들고 윈도우 실행 파일로 빌드한다.
    /// mlagents-learn 이 이 실행 파일을 띄워서 학습한다 (에디터에서 Play를 누를 필요 없음).
    /// </summary>
    public static class TrainingBuild
    {
        const string ScenePath = "Assets/Scenes/Training.unity";

        [MenuItem("RagdollFight/Create Training Scene")]
        public static void CreateTrainingScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("TrainingManager").AddComponent<TrainingManager>();

            var cam = new GameObject("Main Camera").AddComponent<Camera>();
            cam.tag = "MainCamera";
            cam.transform.position = new Vector3(25f, 45f, -20f);
            cam.transform.rotation = Quaternion.Euler(55f, 0f, 0f);
            var light = new GameObject("Sun").AddComponent<Light>();
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

            Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
        }

        /// <summary>
        /// 캐릭터·경기장 색은 코드에서 기본 재질을 복사해 만든다. 빌드는 이걸 "안 쓰는 쉐이더"로 보고 Standard를 빼서
        /// 화면이 분홍색이 된다 (화면을 그리는 비전 학습·녹화에서만 드러남). 항상 포함 목록에 넣어 막는다.
        /// </summary>
        static void KeepStandardShader()
        {
            var shader = Shader.Find("Standard");
            if (shader == null) { Debug.LogWarning("[TrainingBuild] Standard shader not found"); return; }
            var gs = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            var so = new SerializedObject(gs);
            var list = so.FindProperty("m_AlwaysIncludedShaders");
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == shader) return;
            list.InsertArrayElementAtIndex(list.arraySize);
            list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = shader;
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            Debug.Log("[TrainingBuild] Standard shader added to Always Included Shaders");
        }

        [MenuItem("RagdollFight/Build Training Env")]
        /// <summary>
        /// 사람이 하는 게임(Assets/Scenes/Arena.unity)을 윈도우 실행 파일로 빌드한다. 유니티 없는 PC에서도 실행된다.
        /// -buildOutput으로 경로 지정 (기본: %LOCALAPPDATA%/ragdollfight/game/ragdoll.exe)
        /// </summary>
        public static void BuildGame()
        {
            string output = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
                                         "ragdollfight", "game", "ragdoll.exe");
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-buildOutput") output = args[i + 1];

            KeepStandardShader();
            PlayerSettings.productName = "ragdoll";
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.usePlayerLog = true;

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { "Assets/Scenes/Arena.unity" },
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            Debug.Log($"[GameBuild] {report.summary.result} -> {output} ({report.summary.totalErrors} errors)");
            if (Application.isBatchMode)
                EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
        }

        public static void Build()
        {
            CreateTrainingScene();
            // ML-Agents의 gRPC DLL이 한글 경로에서 열리지 않아서 영문 경로(%LOCALAPPDATA%)에 빌드한다.
            string output = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
                                         "ragdollfight", "env", "RagdollTrain.exe");
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == "-buildOutput") output = args[i + 1];

            KeepStandardShader();
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 960;
            PlayerSettings.defaultScreenHeight = 540;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.usePlayerLog = true;

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            });
            Debug.Log($"[TrainingBuild] {report.summary.result} -> {output} ({report.summary.totalErrors} errors)");
            if (EditorApplication.isPlaying == false && Application.isBatchMode)
                EditorApplication.Exit(report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded ? 0 : 1);
        }
    }
}
