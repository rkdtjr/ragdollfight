using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 원형 경기장 + 파이터 2명 + 링아웃 판정 + 카메라 + 점수판을 코드로 만든다.
    /// 씬에 이 컴포넌트 하나만 있으면 바로 플레이할 수 있다.
    /// </summary>
    public class ArenaGame : MonoBehaviour, IFightContext
    {
        public enum Opponent { RushBot, GrabBot, RandomBot, FsmBot, AI, Keyboard2P, Idle, Watch_AI_vs_Rush, Watch_AI_vs_AI, JumpRushBot }

        [Header("Match")]
        public Opponent opponent = Opponent.RushBot;
        public float arenaRadius = 5f;
        public float roundTime = 60f;
        [Tooltip("남은 시간이 이보다 적으면 경기장이 줄어든다 (0이면 끔)")]
        public float suddenDeathTime = 20f;
        public float suddenDeathMinRadius = 1.0f;
        [Tooltip("엉덩이가 이 높이 아래로 떨어지면 링아웃")]
        public float fallHeight = -1.5f;
        public float spawnDistance = 2f;

        [Header("Rules")]
        [Tooltip("Physics = 원작처럼 물리만 (악력 무한, 팔 힘으로 들기·기어오르기). Stamina = 악력 게이지 규칙 (기존 모델 학습 규칙). 게임 중 설정 창에서 바꿀 수 있다.")]
        public RuleSet rules = RuleSet.Physics;
        [Tooltip("회전 막대 장애물. 게임 중 설정 창에서 바꿀 수 있다.")]
        public bool spinner = false;
        [Tooltip("스킬(박치기, F 키). 게임 중 설정 창에서 바꿀 수 있다.")]
        public bool skills = false;

        [Header("Physics")]
        public float fixedTimestep = 0.01f;

        [Header("AI")]
        /// <summary>설정 창에서 고르는 AI 모델 (Assets/Resources/파일이름.onnx)</summary>
        static readonly (string file, string label)[] AiModels =
        {
            // 지금 관전 빌드의 41개 (results_1207/stage3/viewer_models.txt 순서)
            ("AI_BarSee", "악력 · 보상 B · 막대 봄 (43차원)"),
            ("AI_BlindBar", "악력 · 보상 B · 막대 못 봄"),
            ("AI_PhysSP", "물리만 · 보상 B · 셀프플레이 300만"),
            ("AI_PhysB", "물리만 · 보상 B"),
            ("AI_SP5M", "악력 · 보상 B · 셀프플레이 500만"),
            ("AI_SP2M", "악력 · 보상 B · 셀프플레이 200만"),
            ("AI_B", "악력 · 보상 B"),
            ("AI_A", "악력 · 보상 A"),
            ("AI_mix2", "악력 · 보상 B 초기판"),
            ("AI_SkillBase1", "12/06 스킬 기본 1 · 봇 상대 300만"),
            ("AI_SkillExp1", "12/06 스킬 공략 1 · 기본 1을 공략"),
            ("AI_SkillExt1", "12/06 스킬 표적 공략 1 · 팀 모델 B2를 공략"),
            ("AI_SkillDef1", "12/06 스킬 방어 1 · 공략 1 상대로 학습"),
            ("AI_SkillCtrl1", "12/06 스킬 대조 1 · 봇 상대 100만 더"),
            ("AI_SkillBase2", "12/06 스킬 기본 2 · 봇 상대 300만"),
            ("AI_SkillExp2", "12/06 스킬 공략 2 · 기본 2을 공략"),
            ("AI_SkillExt2", "12/06 스킬 표적 공략 2 · 팀 모델 B2를 공략"),
            ("AI_SkillDef2", "12/06 스킬 방어 2 · 공략 2 상대로 학습"),
            ("AI_SkillCtrl2", "12/06 스킬 대조 2 · 봇 상대 100만 더"),
            ("AI_SkillBase3", "12/06 스킬 기본 3 · 봇 상대 300만"),
            ("AI_SkillExp3", "12/06 스킬 공략 3 · 기본 3을 공략"),
            ("AI_SkillExt3", "12/06 스킬 표적 공략 3 · 팀 모델 B2를 공략"),
            ("AI_SkillDef3", "12/06 스킬 방어 3 · 공략 3 상대로 학습"),
            ("AI_SkillCtrl3", "12/06 스킬 대조 3 · 봇 상대 100만 더"),
            ("AI_SkillB2", "팀 스킬 모델 B2"),
            ("AI_BaseBS1", "12/05 기본 (스킬 없음) · 봇 상대 300만"),
            ("AI_ExploitL1", "12/05 공략 (스킬 없음) · 기본을 공략"),
            ("AI_DefendP1", "12/05 방어 (스킬 없음) · 공략 상대로 학습"),
            ("AI_JrCtrlL1", "12/05 대조 (스킬 없음) · 봇 상대 100만 더"),
            ("AI_ExploitL2", "12/05 2차 공략 (스킬 없음) · 방어를 공략"),
            ("AI_SkillCrackA1", "스킬 · A1 방어형 공략(100만)"),
            ("AI_PhysDodgeB1", "물리만 · B1 스킬 회피(100만)"),
            ("AI_SkillUnlockC1", "스킬 해금 · C1(6→8)"),
            ("AI_SkillDuelD1_500k", "스킬 · D1 공진화 50만"),
            ("AI_SkillDuelD1_1M", "스킬 · D1 공진화 100만"),
            ("AI_SkillDuelD1_1.5M", "스킬 · D1 공진화 150만"),
            ("AI_SkillDuelD1_2M", "스킬 · D1 공진화 200만"),
            ("AI_PhysDuelD1_500k", "물리만 · D1 공진화 50만"),
            ("AI_PhysDuelD1_1M", "물리만 · D1 공진화 100만"),
            ("AI_PhysDuelD1_1.5M", "물리만 · D1 공진화 150만"),
            ("AI_PhysDuelD1_2M", "물리만 · D1 공진화 200만"),
            // 시드 2·3의 최종 모델 10개
            ("AI_SkillCrackA2", "스킬 · A2 방어형 공략(100만)"),
            ("AI_PhysDodgeB2", "물리만 · B2 스킬 회피(100만)"),
            ("AI_SkillUnlockC2", "스킬 해금 · C2(6→8)"),
            ("AI_SkillDuelD2_2M", "스킬 · D2 공진화 200만 (리그 1위)"),
            ("AI_PhysDuelD2_2M", "물리만 · D2 공진화 200만"),
            ("AI_SkillCrackA3", "스킬 · A3 방어형 공략(100만)"),
            ("AI_PhysDodgeB3", "물리만 · B3 스킬 회피(100만)"),
            ("AI_SkillUnlockC3", "스킬 해금 · C3(6→8)"),
            ("AI_SkillDuelD3_2M", "스킬 · D3 공진화 200만"),
            ("AI_PhysDuelD3_2M", "물리만 · D3 공진화 200만"),
        };
        int aiIndex;      // 파랑(P2) AI 모델
        int p1AiIndex = 6; // AI끼리 관전할 때 빨강(P1) AI 모델
        bool settingsOpen;
        Vector2 settingsScroll;

        /// <summary>추천 대결 (숫자 키 1~8). 빨강 = P1, 파랑 = P2. result는 실험에서 잰 빨강 기준 S(자리 바꿔 200판).</summary>
        static readonly (string title, string red, string blue, string desc, string result)[] Scenarios =
        {
            ("학습 전 출발점", "AI_SkillExp2", "AI_DefendP1", "스킬 공략 모델과 비스킬 방어 모델. 학습 전에는 방어형이 약간 앞선다", "리그 −12.0%"),
            ("스킬 모델이 방어형을 뚫는다", "AI_SkillCrackA1", "AI_DefendP1", "방어형만 상대로 100만 스텝 더 학습. 잡기 성공이 늘었다", "리그 +55.5%"),
            ("비스킬 모델이 스킬을 피한다", "AI_PhysDodgeB1", "AI_SkillExp2", "스킬 모델만 상대로 100만 스텝 학습. 스턴·펀치를 덜 맞는다", "리그 +65.0%"),
            ("특화끼리 맞대결", "AI_SkillCrackA1", "AI_PhysDodgeB1", "서로 상대의 부모를 노린 두 모델. 뚜렷한 상성 없이 B가 약간 우세", "리그 −15.5%"),
            ("공진화: 세대 차이", "AI_SkillDuelD1_2M", "AI_PhysDuelD1_500k", "둘을 같이 학습시킨 200만 스킬 대 50만 물리", "2단계 +65.5%"),
            ("공진화: 거꾸로", "AI_SkillDuelD1_500k", "AI_PhysDuelD1_2M", "50만 스킬 대 200만 물리. 물리 쪽도 세대마다 강해졌다", "2단계 −42.5%"),
            ("공진화 대 특화", "AI_SkillDuelD1_2M", "AI_PhysDodgeB1", "공진화 스킬 모델이 비스킬 특화 모델을 이긴다(학습량은 2배)", "리그 +36.5%"),
            ("새 리그 1위 대 옛 리그 1위", "AI_SkillDuelD2_2M", "AI_SkillExp2", "이번 리그 1위와 지난 리그 1위. 의외로 비등하다", "리그 +8.5%"),
        };
        static readonly KeyCode[] ScenarioKeys = { KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5, KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8 };
        static readonly KeyCode[] ScenarioPadKeys = { KeyCode.Keypad1, KeyCode.Keypad2, KeyCode.Keypad3, KeyCode.Keypad4, KeyCode.Keypad5, KeyCode.Keypad6, KeyCode.Keypad7, KeyCode.Keypad8 };
        int scenarioIndex = -1; // 지금 보고 있는 추천 대결 (-1 = 추천 대결 아님)

        static readonly (Opponent value, string label)[] OpponentLabels =
        {
            (Opponent.RushBot, "돌진 봇"), (Opponent.GrabBot, "밀어내기 봇"), (Opponent.RandomBot, "무작위 봇"), (Opponent.JumpRushBot, "점프 돌진 봇"), (Opponent.FsmBot, "만능 봇 (평가용)"),
            (Opponent.AI, "AI"), (Opponent.Keyboard2P, "2인 (키보드)"), (Opponent.Idle, "허수아비"),
            (Opponent.Watch_AI_vs_Rush, "관전: 돌진 봇 vs AI"), (Opponent.Watch_AI_vs_AI, "관전: AI vs AI"),
        };
        FighterAgent p1Agent;

        public FighterController[] Fighters { get; } = new FighterController[2];

        // IFightContext (AI가 관측하는 경기 정보)
        public Vector3 Center => Vector3.zero;
        public float BaseRadius => arenaRadius;
        public float CurrentRadius => arena.CurrentRadius;
        public float TimeLeft => roundTimer;
        public float RoundTime => roundTime;
        public Spinner Spinner => arena.ActiveSpinner;

        FighterAgent aiAgent;
        readonly RingOutJudge judge = new RingOutJudge();

        readonly int[] score = new int[2];
        float roundTimer;
        float endTimer = -1f;
        string message = "";
        FightCamera cam;
        Arena arena;

        static readonly Color[] FighterColors = { new Color(0.95f, 0.45f, 0.35f), new Color(0.35f, 0.6f, 0.95f) };

        void OnEnable() => FighterController.OnHit += SpawnHitFx;
        static void SpawnHitFx(Vector3 p, Vector3 d, int kind) => HitFx.Spawn(p, d, (HitFx.Kind)kind);

        void Awake()
        {
            Time.fixedDeltaTime = fixedTimestep;
            FighterController.Rules = rules;
            Spinner.Enabled = spinner;
            FighterController.SkillsEnabled = skills;
            Physics.defaultSolverIterations = 12;
            Physics.defaultSolverVelocityIterations = 4;

            BuildArena();
            for (int i = 0; i < 2; i++)
            {
                SpawnPose(i, out var pos, out var rot);
                var ragdoll = Ragdoll.Create($"Fighter{i + 1}", pos, rot, FighterColors[i], transform);
                var fc = ragdoll.gameObject.AddComponent<FighterController>();
                fc.Init();
                Fighters[i] = fc;
            }
            SetupCamera();
            ApplyOpponent();
            StartRound();
            SetSettingsOpen(true); // 켜면 설정 창(맨 위 추천 대결 목록)부터 보여 준다
        }

        /// <summary>추천 대결 n(0부터)을 학습 조건으로 맞춰 시작한다. 모델 파일이 목록에 없으면 경고만 남기고 무시한다.</summary>
        void ApplyScenario(int n)
        {
            if (n < 0 || n >= Scenarios.Length) return;
            var s = Scenarios[n];
            int red = FindAiModel(s.red), blue = FindAiModel(s.blue);
            if (red < 0 || blue < 0)
            {
                Debug.LogWarning($"추천 대결 {n + 1}: 모델 목록에 없는 파일이 있습니다 (빨강 {s.red}, 파랑 {s.blue}). 이 대결은 무시합니다.");
                return;
            }
            // 실제 모델 파일이 있는지 상태를 바꾸기 전에 확인한다 (없으면 키보드·돌진 봇으로 대신하게 되어 자막과 어긋남).
            // Resources.Load는 한 번 읽은 에셋을 다시 돌려주므로 ApplyOpponent에서 또 불러도 파일을 다시 읽지 않는다.
            var redModel = Resources.Load<Unity.InferenceEngine.ModelAsset>(AiModels[red].file);
            var blueModel = Resources.Load<Unity.InferenceEngine.ModelAsset>(AiModels[blue].file);
            if (redModel == null || blueModel == null)
            {
                Debug.LogWarning($"추천 대결 {n + 1}: 모델 파일이 없습니다 (Assets/Resources/{(redModel == null ? s.red : s.blue)}.onnx). 이 대결은 무시합니다.");
                return;
            }
            // 학습 조건: 악력 게이지 + 스킬, 장애물 없음
            FighterController.Rules = RuleSet.Stamina;
            FighterController.SkillsEnabled = true;
            Spinner.Enabled = false;
            RimSweeper.Enabled = false;
            Arena.TiltEnabled = false;
            opponent = Opponent.Watch_AI_vs_AI;
            p1AiIndex = red;
            aiIndex = blue;
            ApplyOpponent();
            StartRound();
            score[0] = 0;
            score[1] = 0;
            scenarioIndex = n;
            SetSettingsOpen(false);
        }

        static int FindAiModel(string file) => System.Array.FindIndex(AiModels, m => m.file == file);

        void ApplyOpponent()
        {
            Fighters[0].InputSource = new KeyboardInputSource(KeyboardInputSource.Scheme.WasdMouse, cam);
            if (aiAgent != null) aiAgent.gameObject.SetActive(false);
            if (p1Agent != null) p1Agent.gameObject.SetActive(false);
            if (opponent == Opponent.Watch_AI_vs_AI)
            {
                // 관전: 빨강 AI vs 파랑 AI
                var m1 = Resources.Load<Unity.InferenceEngine.ModelAsset>(AiModels[p1AiIndex].file);
                if (m1 != null)
                {
                    DropIfObsDiffers(ref p1Agent, m1);
                    if (p1Agent == null) p1Agent = FighterAgent.Create(transform, this, Fighters[0], Fighters[1], m1);
                    else
                    {
                        p1Agent.gameObject.SetActive(true);
                        p1Agent.SetModel("Fighter", m1);
                        Fighters[0].InputSource = p1Agent;
                    }
                }
                cam.mode = FightCamera.Mode.Overview;
            }
            if (opponent == Opponent.Watch_AI_vs_Rush)
            {
                // 관전: P1(빨강) = 돌진 봇, P2(파랑) = AI
                Fighters[0].InputSource = new RushBotInput(Fighters[0], Fighters[1]);
                cam.mode = FightCamera.Mode.Overview;
            }
            switch (opponent)
            {
                case Opponent.RushBot: Fighters[1].InputSource = new RushBotInput(Fighters[1], Fighters[0]); break;
                case Opponent.GrabBot: Fighters[1].InputSource = new GrabBotInput(Fighters[1], Fighters[0], this); break;
                case Opponent.RandomBot: Fighters[1].InputSource = new RandomBotInput(Fighters[1]); break;
                case Opponent.JumpRushBot: Fighters[1].InputSource = new JumpRushBotInput(Fighters[1], Fighters[0]); break;
                case Opponent.FsmBot: Fighters[1].InputSource = new FsmBotInput(Fighters[1], Fighters[0], this); break;
                case Opponent.AI:
                case Opponent.Watch_AI_vs_Rush:
                case Opponent.Watch_AI_vs_AI:
                    var aiModel = LoadAiModel();
                    if (aiModel == null)
                    {
                        Debug.LogWarning($"AI 모델이 없습니다 (Assets/Resources/{AiModels[aiIndex].file}.onnx). RushBot으로 대신합니다.");
                        Fighters[1].InputSource = new RushBotInput(Fighters[1], Fighters[0]);
                        break;
                    }
                    DropIfObsDiffers(ref aiAgent, aiModel);
                    if (aiAgent == null) aiAgent = FighterAgent.Create(transform, this, Fighters[1], Fighters[0], aiModel);
                    else
                    {
                        aiAgent.gameObject.SetActive(true);
                        aiAgent.SetModel("Fighter", aiModel);
                        Fighters[1].InputSource = aiAgent;
                    }
                    break;
                case Opponent.Keyboard2P: Fighters[1].InputSource = new KeyboardInputSource(KeyboardInputSource.Scheme.Arrows, cam); break;
                default: Fighters[1].InputSource = new IdleInput(); break;
            }
        }

        /// <summary>관측·행동 크기가 다른 모델로 바꿀 때는 에이전트를 새로 만들어야 한다 (막대 40↔43차원, 스킬 45차원·8분기 ↔ 40차원·6분기).</summary>
        static void DropIfObsDiffers(ref FighterAgent agent, Unity.InferenceEngine.ModelAsset model)
        {
            if (agent == null) return;
            if (agent.SeesSpinner == FighterAgent.ModelSeesSpinner(model) && agent.UsesSkills == FighterAgent.ModelUsesSkills(model)) return;
            Destroy(agent.gameObject);
            agent = null;
        }

        Unity.InferenceEngine.ModelAsset LoadAiModel() =>
            Resources.Load<Unity.InferenceEngine.ModelAsset>(AiModels[aiIndex].file);

        bool UsesAi => opponent == Opponent.AI || opponent == Opponent.Watch_AI_vs_Rush || opponent == Opponent.Watch_AI_vs_AI;

        void SpawnPose(int index, out Vector3 pos, out Quaternion rot)
        {
            float side = index == 0 ? -1f : 1f;
            pos = new Vector3(side * spawnDistance, 0.05f, 0f);
            rot = Quaternion.LookRotation(new Vector3(-side, 0f, 0f), Vector3.up);
        }

        void BuildArena()
        {
            arena = Arena.Create(transform, arenaRadius);
            if (FindAnyObjectByType<Light>() == null)
            {
                var light = new GameObject("Sun").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
                light.shadows = LightShadows.Soft;
            }
        }

        void SetupCamera()
        {
            var c = Camera.main;
            if (c == null)
            {
                c = new GameObject("Main Camera").AddComponent<Camera>();
                c.tag = "MainCamera";
            }
            c.backgroundColor = new Color(0.12f, 0.13f, 0.16f);
            c.clearFlags = CameraClearFlags.SolidColor;
            cam = c.GetComponent<FightCamera>();
            if (cam == null) cam = c.gameObject.AddComponent<FightCamera>();
            cam.target = Fighters[0].Body[Part.Hips];
            cam.overviewFocus = () =>
            {
                Vector3 mid = (Fighters[0].Body[Part.Hips].position + Fighters[1].Body[Part.Hips].position) * 0.5f;
                mid.y = 0f;
                return Vector3.ClampMagnitude(mid, arenaRadius) * 0.5f;
            };
        }

        public void StartRound()
        {
            for (int i = 0; i < 2; i++)
            {
                SpawnPose(i, out var pos, out var rot);
                Fighters[i].ResetFighter(pos, rot);
            }
            cam.SnapBehind(Fighters[0].Facing);
            roundTimer = roundTime;
            arena.SetRadius(arenaRadius);
            arena.ResetSpinner(Vector3.right);
            arena.ResetSweeper(Vector3.right);
            arena.ResetTilt();
            endTimer = -1f;
            message = "";
            judge.Reset();
            if (aiAgent != null && aiAgent.isActiveAndEnabled) aiAgent.EndEpisode();
            if (p1Agent != null && p1Agent.isActiveAndEnabled) p1Agent.EndEpisode();
        }

        void Update()
        {
            // Esc = 설정 창 열기/닫기 (열려 있는 동안 게임 일시정지)
            if (Input.GetKeyDown(KeyCode.Escape)) SetSettingsOpen(!settingsOpen);
            // 0 = 설정 창 열기, 1~8 = 추천 대결로 바로 바꾸기 (설정 창이 열려 있어도)
            if (Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.Keypad0)) SetSettingsOpen(true);
            for (int i = 0; i < Scenarios.Length && i < ScenarioKeys.Length; i++)
            {
                if (Input.GetKeyDown(ScenarioKeys[i]) || Input.GetKeyDown(ScenarioPadKeys[i])) { ApplyScenario(i); break; }
            }
            if (settingsOpen) return;
            if (Input.GetKeyDown(KeyCode.R)) StartRound();

            if (endTimer >= 0f)
            {
                endTimer -= Time.deltaTime;
                if (endTimer < 0f) StartRound();
                return;
            }

            roundTimer -= Time.deltaTime;
            arena.UpdateSuddenDeath(roundTimer, suddenDeathTime, suddenDeathMinRadius);
            // 한 명이 떨어져도 1초 더 지켜보고, 그 사이 둘 다 떨어지면 동시 낙하(무승부)
            var outcome = judge.Update(IsOut(Fighters[0]), IsOut(Fighters[1]), Time.deltaTime);
            if (outcome != RingOutJudge.Outcome.None || (roundTimer <= 0f && !judge.Pending))
            {
                if (outcome == RingOutJudge.Outcome.P2Win) { score[1]++; message = "P2 승리!"; }
                else if (outcome == RingOutJudge.Outcome.P1Win) { score[0]++; message = "P1 승리!"; }
                else if (outcome == RingOutJudge.Outcome.MutualFall) message = "동시 낙하 - 무승부";
                else message = "시간 종료 - 무승부";
                endTimer = 2f;
            }
        }

        void SetSettingsOpen(bool open)
        {
            settingsOpen = open;
            FightCamera.MenuOpen = open;
            Time.timeScale = open ? 0f : 1f;
        }

        void OnDisable()
        {
            FighterController.OnHit -= SpawnHitFx;
            FightCamera.MenuOpen = false;
            Time.timeScale = 1f;
        }

        /// <summary>설정 창: 규칙 모드, 상대, AI 모델. 바꾸면 바로 적용하고 라운드를 다시 시작한다.</summary>
        void DrawSettings()
        {
            float w = Mathf.Min(560f, Screen.width - 40f), h = Mathf.Min(600f, Screen.height - 40f);
            var area = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
            GUI.Box(area, GUIContent.none);
            GUI.Box(area, GUIContent.none); // 두 번 그려서 배경을 진하게
            var title = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            var head = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            var note = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
            var btn = new GUIStyle(GUI.skin.button) { fontSize = 14 };

            GUILayout.BeginArea(new Rect(area.x + 16, area.y + 12, area.width - 32, area.height - 24));
            GUILayout.Label("설정", title);
            settingsScroll = GUILayout.BeginScrollView(settingsScroll);

            // 추천 대결: 누르면 학습 조건으로 맞추고 바로 관전을 시작한다 (숫자 키 1~8과 같음)
            GUILayout.Label("추천 대결", head);
            GUILayout.Label("학습 조건(악력 게이지 + 스킬)으로 자동 설정됩니다", note);
            var scen = new GUIStyle(GUI.skin.button) { fontSize = 14, alignment = TextAnchor.MiddleLeft, wordWrap = true, richText = true, padding = new RectOffset(10, 10, 5, 5) };
            for (int i = 0; i < Scenarios.Length; i++)
            {
                var prevBg = GUI.backgroundColor;
                if (i == scenarioIndex) GUI.backgroundColor = new Color(1f, 0.85f, 0.4f); // 지금 보고 있는 대결
                bool pick = GUILayout.Button($"<b>{i + 1}. {Scenarios[i].title}</b>\n<size=12>{Scenarios[i].desc}</size>", scen, GUILayout.MinHeight(46));
                GUI.backgroundColor = prevBg;
                if (pick) ApplyScenario(i);
            }

            GUILayout.Space(14);
            GUILayout.Label("게임 규칙", head);
            int r = GUILayout.Toolbar((int)FighterController.Rules, new[] { "물리만 (원작 방식)", "악력 게이지" }, btn, GUILayout.Height(30));
            GUILayout.Label(FighterController.Rules == RuleSet.Physics
                ? "악력 무한. 들기·기어오르기는 팔 힘으로 (매달려서 마우스 아래 = 턱걸이). 세게 잡아채이면 손이 빠짐."
                : "잡고 있으면 악력이 닳아 손이 풀림. 들기 보조, Space로 기어오르기. 기존 AI 모델들은 이 규칙으로 학습됨.", note);
            if (r != (int)FighterController.Rules) { FighterController.Rules = (RuleSet)r; scenarioIndex = -1; StartRound(); }

            GUILayout.Space(10);
            GUILayout.Label("스킬", head);
            int skCur = FighterController.SkillsEnabled ? 1 : 0;
            int sk = GUILayout.Toolbar(skCur, new[] { "없음", "박치기 F · 펀치 E (2P: / · 오른쪽 Ctrl)" }, btn, GUILayout.Height(30));
            if (sk != skCur) { FighterController.SkillsEnabled = sk == 1; scenarioIndex = -1; StartRound(); }

            GUILayout.Space(10);
            GUILayout.Label("장애물", head);
            int obCur = Spinner.Enabled ? 1 : RimSweeper.Enabled ? 2 : Arena.TiltEnabled ? 3 : 0;
            int ob = GUILayout.Toolbar(obCur, new[] { "없음", "가운데 막대", "가장자리 막대", "기울어지는 바닥" }, btn, GUILayout.Height(30));
            if (ob != obCur) { Spinner.Enabled = ob == 1; RimSweeper.Enabled = ob == 2; Arena.TiltEnabled = ob == 3; scenarioIndex = -1; StartRound(); }

            GUILayout.Space(10);
            GUILayout.Label("상대 (파랑)", head);
            int cur = System.Array.FindIndex(OpponentLabels, o => o.value == opponent);
            int sel = GUILayout.SelectionGrid(cur, System.Array.ConvertAll(OpponentLabels, o => o.label), 3, btn, GUILayout.Height(96));
            if (sel != cur) { opponent = OpponentLabels[sel].value; scenarioIndex = -1; ApplyOpponent(); StartRound(); }

            var labels = System.Array.ConvertAll(AiModels, m => m.label);
            float gridH = 34 * ((labels.Length + 1) / 2);
            GUI.enabled = UsesAi;
            GUILayout.Space(10);
            GUILayout.Label("파랑 AI 모델", head);
            int a = GUILayout.SelectionGrid(aiIndex, labels, 2, btn, GUILayout.Height(gridH));
            if (a != aiIndex) { aiIndex = a; scenarioIndex = -1; ApplyOpponent(); StartRound(); }

            GUI.enabled = opponent == Opponent.Watch_AI_vs_AI;
            GUILayout.Space(10);
            GUILayout.Label("빨강 AI 모델 (AI vs AI 관전)", head);
            int b = GUILayout.SelectionGrid(p1AiIndex, labels, 2, btn, GUILayout.Height(gridH));
            if (b != p1AiIndex) { p1AiIndex = b; scenarioIndex = -1; ApplyOpponent(); StartRound(); }
            GUI.enabled = true;

            GUILayout.EndScrollView();
            GUILayout.Space(6);
            if (GUILayout.Button("닫기 (Esc)", btn, GUILayout.Height(32))) SetSettingsOpen(false);
            GUILayout.EndArea();
        }

        /// <summary>추천 대결 자막 4줄을 반투명 상자 위에 그린다. 상자 아래 끝 y를 돌려준다.</summary>
        float DrawScenarioCaption(float top)
        {
            var s = Scenarios[scenarioIndex];
            // 폭은 글자에 맞추되, 창이 좁으면 줄을 바꿔 상자를 아래로 늘린다
            var line1 = new GUIStyle(GUI.skin.label) { fontSize = 17, fontStyle = FontStyle.Bold, richText = true, wordWrap = true };
            var line2 = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true, wordWrap = true };
            var line3 = new GUIStyle(GUI.skin.label) { fontSize = 14, richText = true, wordWrap = true };
            var line4 = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            line4.normal.textColor = new Color(0.78f, 0.8f, 0.85f);

            var c1 = new GUIContent($"<color=#FFD966>추천 대결 {scenarioIndex + 1}.</color> {s.title}");
            var c2 = new GUIContent($"<color=#F27359>빨강</color> = {AiModels[p1AiIndex].label}   vs   <color=#5999F2>파랑</color> = {AiModels[aiIndex].label}");
            var c3 = new GUIContent($"실험 결과(200판, 빨강 기준): <b>{s.result}</b> · 한 판 결과는 다를 수 있음");
            var c4 = new GUIContent("1~8 다른 대결 · R 다시 시작 · Esc 설정");
            float pad = 8f;
            float textW = Mathf.Max(Mathf.Max(line1.CalcSize(c1).x, line2.CalcSize(c2).x), Mathf.Max(line3.CalcSize(c3).x, line4.CalcSize(c4).x));
            float boxW = Mathf.Min(textW + pad * 2f + 4f, Screen.width - 28f);
            float w = boxW - pad * 2f;
            float h1 = Mathf.Max(26f, line1.CalcHeight(c1, w)), h2 = Mathf.Max(23f, line2.CalcHeight(c2, w));
            float h3 = Mathf.Max(22f, line3.CalcHeight(c3, w)), h4 = Mathf.Max(21f, line4.CalcHeight(c4, w));
            float boxH = h1 + h2 + h3 + h4 + pad * 2f;

            var prev = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(new Rect(14, top, boxW, boxH), Texture2D.whiteTexture);
            GUI.color = prev;

            float x = 14 + pad, y = top + pad;
            GUI.Label(new Rect(x, y, w, h1), c1, line1); y += h1;
            GUI.Label(new Rect(x, y, w, h2), c2, line2); y += h2;
            GUI.Label(new Rect(x, y, w, h3), c3, line3); y += h3;
            GUI.Label(new Rect(x, y, w, h4), c4, line4);
            return top + boxH;
        }

        /// <summary>링아웃 판정: 엉덩이가 경기장 아래로 떨어졌는지.</summary>
        public bool IsOut(FighterController f) => f.Body[Part.Hips].position.y < fallHeight;

        void OnGUI()
        {
            var style = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            GUI.Label(new Rect(20, 15, 600, 40), $"P1 {score[0]} : {score[1]} P2    남은 시간 {Mathf.CeilToInt(Mathf.Max(roundTimer, 0))}", style);
            var small = new GUIStyle(GUI.skin.label) { fontSize = 14 };
            string oppLabel = System.Array.Find(OpponentLabels, o => o.value == opponent).label;
            if (UsesAi && opponent != Opponent.Watch_AI_vs_AI) oppLabel += $" ({AiModels[aiIndex].label})";
            string rulesLabel = FighterController.Rules == RuleSet.Physics ? "물리만" : "악력 게이지";
            GUI.Label(new Rect(20, 50, 1200, 25), $"P1: WASD 이동 · 마우스 = 몸 방향/팔 높이 · Space 점프 · 좌/우 클릭 = 왼손/오른손 잡기    |    상대: {oppLabel} · 규칙: {rulesLabel} · 시점 V · 리셋 R · 설정 Esc", small);
            bool showScenario = scenarioIndex >= 0 && scenarioIndex < Scenarios.Length && opponent == Opponent.Watch_AI_vs_AI;
            float barsTop = 100f; // 악력 막대 위치 (추천 대결 자막이 있으면 그 아래로 내린다)
            if (showScenario) barsTop = DrawScenarioCaption(78f) + 10f;
            else if (opponent == Opponent.Watch_AI_vs_AI)
                GUI.Label(new Rect(20, 72, 900, 25), $"AI 대전 관전: 빨강 = {AiModels[p1AiIndex].label}   vs   파랑 = {AiModels[aiIndex].label}", small);
            if (opponent == Opponent.Keyboard2P)
                GUI.Label(new Rect(20, 72, 900, 25), "P2: 방향키 이동 · 오른쪽 Shift 점프 · , / . = 왼손/오른손 잡기", small);
            for (int i = 0; i < 2; i++)
            {
                var f = Fighters[i];
                float y = barsTop + i * 26;
                GUI.Label(new Rect(20, y, 40, 22), $"P{i + 1}", small);
                if (!FighterController.PhysicsOnly)
                {
                    GUI.Box(new Rect(55, y + 3, 200, 14), GUIContent.none);
                    var prev = GUI.color;
                    GUI.color = f.IsExhausted ? Color.red : Color.Lerp(new Color(1f, 0.5f, 0.2f), new Color(0.3f, 1f, 0.4f), f.Stamina);
                    GUI.DrawTexture(new Rect(56, y + 4, 198 * f.Stamina, 12), Texture2D.whiteTexture);
                    GUI.color = prev;
                }
                string hang = FighterController.PhysicsOnly ? "매달림 (잡은 채 마우스 아래 = 턱걸이, 앞으로 가며 놓기)" : "매달림 (Space = 기어오르기)";
                string state = f.IsKnockedOut ? "기절!" : f.IsLifted ? "들림!" : f.IsHanging ? hang : f.IsExhausted ? "악력 소진" : "";
                GUI.Label(new Rect(265, y, 200, 22), state, small);
            }
            if (roundTimer < suddenDeathTime && endTimer < 0f)
                GUI.Label(new Rect(20, barsTop + 55, 400, 25), "서든데스! 경기장이 줄어듭니다", small);

            // P1 팔 상태 표시 (팔 높이는 클릭하고 있을 때만 적용된다)
            var in0 = Fighters[0].LastInput;
            string hands = (in0.grabLeft ? "왼손 " : "") + (in0.grabRight ? "오른손" : "");
            if (hands.Length == 0) hands = "클릭하면 팔을 뻗음";
            GUI.Label(new Rect(20, Screen.height - 60, 400, 22), $"팔 높이 {in0.armPitch:+0.00;-0.00} (마우스 위/아래)  ·  {hands}", small);
            GUI.Box(new Rect(20, Screen.height - 34, 200, 12), GUIContent.none);
            GUI.DrawTexture(new Rect(20 + (in0.armPitch + 1f) * 0.5f * 196f, Screen.height - 34, 4, 12), Texture2D.whiteTexture);
            if (Cursor.lockState != CursorLockMode.Locked && cam.mode == FightCamera.Mode.ThirdPerson)
                GUI.Label(new Rect(Screen.width * 0.5f - 150, Screen.height * 0.5f + 40, 300, 25), "게임 화면을 클릭하면 마우스 시점이 켜집니다", small);
            if (settingsOpen) DrawSettings();
            else if (Cursor.lockState != CursorLockMode.Locked && GUI.Button(new Rect(Screen.width - 110, 15, 90, 30), "설정 (Esc)")) SetSettingsOpen(true);
            if (message.Length > 0)
            {
                var big = new GUIStyle(GUI.skin.label) { fontSize = 48, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                GUI.Label(new Rect(0, Screen.height * 0.35f, Screen.width, 80), message, big);
            }
        }
    }
}
