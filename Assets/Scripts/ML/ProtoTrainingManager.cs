using System.Globalization;
using UnityEngine;
using RagdollFight.Proto;

namespace RagdollFight
{
    /// <summary>
    /// ProtoFighter 학습·평가 씬 매니저.
    /// 실행 인자:
    ///   -arenas N       경기장 개수 (기본 8)
    ///   -radius R       원형 경기장 반지름 (기본 3.5)
    ///   -shaping 0|1    유도 보상 (기본 1)
    ///   -mutualFall X   동시 낙하 보상 (기본 -0.5)
    ///   -selfplay R     셀프플레이 경기장 비율 (기본 0)
    ///   -bot Fsm|Spam|Grab|Random  상대 봇 고정
    ///   -eval N         평가 모드 N판 후 종료
    ///   -model NAME     Resources/NAME.onnx
    ///   -opponentModel NAME  AI vs AI 평가
    ///   -timescale X    속도 배율
    ///   -protoSet "k=v;..."  ProtoFighter 파라미터 추가 덮어쓰기
    /// </summary>
    public class ProtoTrainingManager : MonoBehaviour
    {
        public int arenaCount = 8;
        public float arenaRadius = 3.5f;
        public bool rooftop;
        public float spacing = 18f;
        public float fixedTimestep = 0.01f;

        public static bool Shaping = true;
        public static float MutualFallReward = -0.5f;
        public static float SelfPlayRatio = 0f;
        public static bool WallCurriculum;
        public static bool GoalObs;
        public static bool Pbrs;

        static string modelName;
        static string opponentModelName;
        static string recordDir;
        static int recordFrames = 625;
        static int evalGames, played, wins, losses, ringOutWins, mutualFalls, totalOppKOs;
        static float totalLength;

        public static void ReportResult(int result, bool ringOut, bool mutual, float length, int oppKOs)
        {
            if (evalGames <= 0 || played >= evalGames) return;
            played++;
            if (result > 0) wins++;
            if (result < 0) losses++;
            if (result > 0 && ringOut) ringOutWins++;
            if (mutual) mutualFalls++;
            totalOppKOs += oppKOs;
            totalLength += length;
            if (played % 25 == 0 || played == evalGames)
                Debug.Log($"[ProtoEval] {played}/{evalGames} win {wins} ({100f * wins / played:F1}%) loss {losses} draw {played - wins - losses} (mutual {mutualFalls}) ringOutWin {ringOutWins} avgOppKO {totalOppKOs / (float)played:F2} avgLen {totalLength / played:F1}s");
            if (played == evalGames) Application.Quit(0);
        }

        void Awake()
        {
            Physics.simulationMode = SimulationMode.FixedUpdate;
            Time.fixedDeltaTime = fixedTimestep;
            Time.maximumDeltaTime = 0.1f;
            Physics.defaultSolverIterations = 12;
            Physics.defaultSolverVelocityIterations = 4;

            // 헤드리스 학습 시 CPU 스키닝 비활성화 (속도 향상)
            bool headless = Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;
            Ragdoll.UseSkin = !headless;

            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-arenas" && int.TryParse(args[i + 1], out int n)) arenaCount = n;
                if (args[i] == "-radius" && float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float r)) arenaRadius = r;
                if (args[i] == "-stage") rooftop = args[i + 1].ToLower() == "rooftop";
                if (args[i] == "-moves") ProtoAgent.TrainWithMoves = args[i + 1] != "0";
                if (args[i] == "-eval" && int.TryParse(args[i + 1], out int e)) evalGames = e;
                if (args[i] == "-timescale" && float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float ts)) Time.timeScale = ts;
                if (args[i] == "-shaping") Shaping = args[i + 1] != "0";
                if (args[i] == "-mutualFall" && float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float mf)) MutualFallReward = mf;
                if (args[i] == "-selfplay" && float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float sp)) SelfPlayRatio = sp;
                if (args[i] == "-wallCur") WallCurriculum = args[i + 1] != "0";
                if (args[i] == "-goalObs") GoalObs = args[i + 1] != "0";
                if (args[i] == "-pbrs") Pbrs = args[i + 1] != "0";
                if (args[i] == "-model") modelName = args[i + 1];
                if (args[i] == "-opponentModel") opponentModelName = args[i + 1];
                if (args[i] == "-recordDir") recordDir = args[i + 1];
                if (args[i] == "-recordFrames" && int.TryParse(args[i + 1], out int rf)) recordFrames = rf;
                if (args[i] == "-skin") Ragdoll.UseSkin = args[i + 1] != "0";
                if (args[i] == "-bot" && System.Enum.TryParse(args[i + 1], true, out ProtoTrainingArena.OppType b)) ProtoTrainingArena.ForcedBot = b;
                if (args[i] == "-protoSet")
                {
                    foreach (var kv in args[i + 1].Split(';'))
                    {
                        var parts = kv.Split('=');
                        if (parts.Length != 2) continue;
                        var fi = typeof(ProtoFighter).GetField(parts[0].Trim());
                        if (fi == null) continue;
                        object val = fi.FieldType == typeof(bool) ? (object)bool.Parse(parts[1]) : float.Parse(parts[1], CultureInfo.InvariantCulture);
                        ProtoTrainingArena.ProtoOverrides.Add((fi, val));
                    }
                }
            }

            Debug.Log($"[ProtoTrain] stage={(rooftop ? "rooftop" : "circle")} moves={ProtoAgent.TrainWithMoves} arenas={arenaCount} radius={arenaRadius} shaping={Shaping} pbrs={Pbrs} wallCur={WallCurriculum} goalObs={GoalObs} mutualFall={MutualFallReward} selfplay={SelfPlayRatio} bot={ProtoTrainingArena.ForcedBot?.ToString() ?? "mix"} skin={Ragdoll.UseSkin}");

            int selfPlayArenas = evalGames > 0 ? 0 : Mathf.RoundToInt(arenaCount * SelfPlayRatio);
            Unity.InferenceEngine.ModelAsset model = null;
            if (evalGames > 0 && !string.IsNullOrEmpty(modelName))
            {
                model = Resources.Load<Unity.InferenceEngine.ModelAsset>(modelName);
                if (model == null) { Debug.LogError($"[ProtoEval] model {modelName} not found"); Application.Quit(1); return; }
            }
            if (!string.IsNullOrEmpty(opponentModelName))
            {
                ProtoTrainingArena.OpponentModel = Resources.Load<Unity.InferenceEngine.ModelAsset>(opponentModelName);
                if (ProtoTrainingArena.OpponentModel == null) { Debug.LogError($"[ProtoEval] opp model {opponentModelName} not found"); Application.Quit(1); return; }
            }

            int cols = Mathf.CeilToInt(Mathf.Sqrt(arenaCount));
            for (int k = 0; k < arenaCount; k++)
            {
                var go = new GameObject($"ProtoArena{k}");
                go.transform.SetParent(transform, false);
                go.transform.position = new Vector3((k % cols) * spacing, 0f, (k / cols) * spacing);
                var ta = go.AddComponent<ProtoTrainingArena>();
                ta.arenaRadius = arenaRadius;
                ta.rooftop = rooftop;
                ta.selfPlay = k < selfPlayArenas;
                ta.Build(model, seed: k);
            }

            var cam = Camera.main;
            if (cam != null)
            {
                int rows = Mathf.CeilToInt(arenaCount / (float)cols);
                var center = new Vector3((cols - 1) * spacing * 0.5f, 0f, (rows - 1) * spacing * 0.5f);
                float h = Mathf.Max(cols, rows) * spacing * 0.7f + 6f;
                cam.transform.position = center + new Vector3(0f, h, -h * 0.75f);
                cam.transform.LookAt(center);
            }

            if (!string.IsNullOrEmpty(recordDir))
            {
                var rec = gameObject.AddComponent<FrameRecorder>();
                rec.dir = recordDir;
                rec.maxFrames = recordFrames;
                rec.quitWhenDone = true;
            }
        }
    }
}
