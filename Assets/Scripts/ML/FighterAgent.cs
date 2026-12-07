using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Sensors;
using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 강화학습 에이전트. 사람·봇과 똑같이 FighterInput만 만들어서 파이터를 조종한다.
    ///
    /// 기준 좌표계: "상대를 바라보는 방향"이 앞(+z). 관측과 이동 행동 모두 이 좌표계를 쓴다.
    /// 그래서 경기장 어느 쪽에서 시작하든 같은 정책을 쓸 수 있다.
    ///
    /// 행동 (MultiDiscrete):
    ///   0 이동 9방향 (0 = 정지, 1~8 = 앞부터 시계방향)
    ///   1 왼손 잡기 2, 2 오른손 잡기 2, 3 점프 2
    ///   4 몸 방향 2 (0 = 이동 방향, 1 = 상대 쪽)
    ///   5 팔 높이 3 (아래 / 수평 / 위)
    /// </summary>
    public class FighterAgent : Agent, IFighterInputSource
    {
        public const int ObservationSize = 40;
        /// <summary>회전 막대 관측 (sin 2θ, cos 2θ, 각속도)</summary>
        public const int SpinnerObservationSize = 3;
        /// <summary>스킬 모델 관측: 내 기절 게이지, 상대 기절 게이지, 상대 박치기 준비·돌진 중, 내 박치기 준비됨, 내 펀치 준비됨</summary>
        public const int SkillObservationSize = 5;
        /// <summary>3인 난투 모델 관측: 먼 봇이 남아 있는지 + 먼 봇의 상대 관측 19개 (가까운 봇과 같은 항목)</summary>
        public const int FfaObservationSize = 20;
        public static bool TrainFreeForAll;
        public static bool ModelIsFfa(Unity.InferenceEngine.ModelAsset m) => m.name.Contains("FFA");
        public bool UsesFfa { get; private set; }
        /// <summary>3인 난투에서 Opponent가 아닌 다른 봇 (없으면 null)</summary>
        public FighterController Other { get; set; }
        [Tooltip("3인 난투, 보상 B: 내가 남아 있는 동안 봇 한 명이 떨어질 때마다")]
        public float ffaEliminateReward = 0.3f;
        /// <summary>학습할 때 막대를 관측에 넣을지 (-spinnerObs 1). 모델 추론은 파일 이름으로 정한다.</summary>
        public static bool TrainWithSpinnerObs;
        /// <summary>이름이 AI_Bar로 시작하는 모델은 막대까지 보는 43차원 모델이다.</summary>
        public static bool ModelSeesSpinner(Unity.InferenceEngine.ModelAsset m) => m.name.StartsWith("AI_Bar");
        public bool SeesSpinner { get; private set; }

        // ── 비전 모드 (번외 실험) ──
        // 숫자 입력은 내 몸 감각과 남은 시간만 (17), 상대와 경기장은 위에서 내려다보는 카메라 화면으로만 본다.
        // 기준 좌표계도 "상대 쪽"이 아니라 "내가 보는 쪽"이다 (상대 위치가 새지 않게).
        public const int VisionVectorSize = 17;
        public const int VisionPixels = 64;
        public static bool TrainWithVision;
        public static bool ModelUsesVision(Unity.InferenceEngine.ModelAsset m) => m.name.StartsWith("AI_Vis");
        public bool UsesVision { get; private set; }
        Camera visionCamera;

        /// <summary>경기장 중심 위에서 내려다보고, 화면 위쪽이 내가 보는 방향이 되게 카메라를 맞춘다.</summary>
        public static void AimVisionCamera(Camera cam, Vector3 center, float radius, Vector3 facing)
        {
            facing.y = 0f;
            if (facing.sqrMagnitude < 1e-4f) facing = Vector3.forward;
            cam.transform.SetPositionAndRotation(center + Vector3.up * 15f, Quaternion.LookRotation(Vector3.down, facing.normalized));
            cam.orthographic = true;
            cam.orthographicSize = radius + 0.8f;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 25f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
        }

        /// <summary>막대는 반 바퀴마다 같은 모양이라 2θ로 나타낸다. frame = 월드 → 기준 좌표계.</summary>
        public static Vector3 SpinnerObs(Quaternion frame, float angleDeg, float angularVelocity)
        {
            Vector3 d = frame * (Quaternion.Euler(0f, angleDeg, 0f) * Vector3.right);
            return new Vector3(2f * d.x * d.z, d.x * d.x - d.z * d.z, angularVelocity);
        }
        public static readonly int[] ActionBranches = { 9, 2, 2, 2, 2, 3 };
        /// <summary>스킬 모델: 위 + 박치기 2</summary>
        public static readonly int[] SkillActionBranches = { 9, 2, 2, 2, 2, 3, 2, 2 };
        /// <summary>학습할 때 스킬 행동을 넣을지 (-skills 1). 모델 추론은 파일 이름에 "Skill"이 있으면 스킬 모델</summary>
        public static bool TrainWithSkills;
        public static bool ModelUsesSkills(Unity.InferenceEngine.ModelAsset m) => m.name.Contains("Skill");
        public bool UsesSkills { get; private set; }

        [Header("Skill rewards (보상 B + 스킬 모드). 사건마다 1번")]
        public float headbuttHitReward = 0.1f;
        public float punchHitReward = 0.03f;
        public float stunKoReward = 0.15f;
        [Tooltip("기절한 상대를 링아웃시키면 추가 (판 끝에 1번)")]
        public float stunnedRingOutReward = 0.2f;
        int prevHbDealt, prevHbTaken, prevPunchDealt, prevPunchTaken, prevKoDealt, prevKoTaken;

        [Header("Shaping rewards (보상 B)")]
        [Tooltip("초당 시간 벌점. 0.01 = 판단(0.05초)당 0.0005, 30초 경기 끝까지 가면 -0.3")]
        public float timePenaltyPerSecond = 0.01f;
        public float approachReward = 0.01f;
        public float grabReward = 0.05f;
        public float pushOutReward = 0.02f;
        [Tooltip("가장자리 위험 영역에 들어갔다가 안쪽 안전 영역으로 돌아오면 한 판에 한 번 주는 보상")]
        public float safeReturnReward = 0.05f;
        [Tooltip("가장자리까지 거리가 현재 반지름의 이 비율보다 작으면 위험 영역")]
        public float dangerZone = 0.2f;
        [Tooltip("가장자리까지 거리가 현재 반지름의 이 비율보다 크면 안전 영역")]
        public float safeZone = 0.4f;

        public IFightContext Env { get; set; }
        public FighterController Self { get; set; }
        public FighterController Opponent { get; set; }

        FighterInput current;
        Quaternion frame = Quaternion.identity;   // 월드 → 기준 좌표계
        float prevDistance;
        float prevOppEdge;
        bool grabbedThisEpisode;
        bool wasInDanger, safeReturnGiven;

        public FighterInput ReadInput() => current;

        /// <summary>
        /// 에이전트를 만들고 self 파이터에 연결한다.
        /// model이 null이면 학습용(파이썬 트레이너가 조종), 있으면 그 모델로 추론만 한다.
        /// </summary>
        public static FighterAgent Create(Transform parent, IFightContext env, FighterController self, FighterController opponent,
                                          Unity.InferenceEngine.ModelAsset model, int teamId = 0)
        {
            // BehaviorParameters를 먼저 설정한 뒤 켜야 한다.
            var go = new GameObject($"Agent ({self.name})");
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            var bp = go.AddComponent<Unity.MLAgents.Policies.BehaviorParameters>();
            bp.BehaviorName = "Fighter";
            bool sees = model != null ? ModelSeesSpinner(model) : TrainWithSpinnerObs;
            bool vision = model != null ? ModelUsesVision(model) : TrainWithVision;
            bool skillObs = model != null ? ModelUsesSkills(model) : TrainWithSkills;
            bool ffa = model != null ? ModelIsFfa(model) : TrainFreeForAll;
            bp.BrainParameters.VectorObservationSize = vision ? VisionVectorSize : ObservationSize + (sees ? SpinnerObservationSize : 0) + (skillObs ? SkillObservationSize : 0) + (ffa ? FfaObservationSize : 0);
            Camera visionCam = null;
            if (vision)
            {
                var camGo = new GameObject("VisionCamera");
                camGo.transform.SetParent(go.transform, false);
                visionCam = camGo.AddComponent<Camera>();
                visionCam.enabled = false; // 센서가 판단할 때만 직접 그린다
                AimVisionCamera(visionCam, env.Center, env.BaseRadius, self.Facing);
                var cs = go.AddComponent<Unity.MLAgents.Sensors.CameraSensorComponent>();
                cs.Camera = visionCam;
                cs.SensorName = "TopDown";
                cs.Width = VisionPixels;
                cs.Height = VisionPixels;
                cs.Grayscale = false;
                cs.ObservationStacks = 2;
                cs.CompressionType = Unity.MLAgents.Sensors.SensorCompressionType.None;
            }
            bool skills = model != null ? ModelUsesSkills(model) : TrainWithSkills;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(skills ? SkillActionBranches : ActionBranches);
            bp.TeamId = teamId; // 셀프 플레이: 0과 1이 서로 다른 팀
            if (model != null)
            {
                bp.Model = model;
                bp.BehaviorType = Unity.MLAgents.Policies.BehaviorType.InferenceOnly;
            }
            var agent = go.AddComponent<FighterAgent>();
            agent.Env = env;
            agent.UsesSkills = skills;
            agent.UsesFfa = ffa;
            agent.SeesSpinner = sees;
            agent.UsesVision = vision;
            agent.visionCamera = visionCam;
            agent.Self = self;
            agent.Opponent = opponent;
            var dr = go.AddComponent<DecisionRequester>();
            dr.DecisionPeriod = 5; // 0.05초마다 판단
            dr.TakeActionsBetweenDecisions = true;
            self.InputSource = agent;
            go.SetActive(true);
            return agent;
        }

        public override void OnEpisodeBegin()
        {
            current = new FighterInput();
            UpdateFrame();
            prevDistance = Distance();
            prevOppEdge = Env.EdgeDistance(Opponent);
            ResetSkillCounters();
            grabbedThisEpisode = false;
            wasInDanger = safeReturnGiven = false;
        }

        void UpdateFrame()
        {
            if (UsesVision)
            {
                Vector3 f = Self.Facing;
                f.y = 0f;
                if (f.sqrMagnitude > 0.01f) frame = Quaternion.Inverse(Quaternion.LookRotation(f.normalized, Vector3.up));
                if (visionCamera != null) AimVisionCamera(visionCamera, Env.Center, Env.BaseRadius, Self.Facing);
                return;
            }
            Vector3 d = Opponent.Body[Part.Hips].position - Self.Body[Part.Hips].position;
            d.y = 0f;
            if (d.sqrMagnitude > 0.01f) frame = Quaternion.Inverse(Quaternion.LookRotation(d.normalized, Vector3.up));
        }

        float Distance()
        {
            Vector3 d = Opponent.Body[Part.Hips].position - Self.Body[Part.Hips].position;
            d.y = 0f;
            return d.magnitude;
        }

        public override void CollectObservations(VectorSensor s)
        {
            UpdateFrame();
            float r0 = Env.BaseRadius;
            Vector3 c = Env.Center;

            if (UsesVision)
            {
                // 내 몸 감각 (17): 상대·경기장 정보는 넣지 않는다
                var vh = Self.Body[Part.Hips];
                s.AddObservation(vh.position.y - c.y);
                s.AddObservation(frame * vh.linearVelocity / 5f);              // 3
                s.AddObservation(frame * Self.Body[Part.Chest].transform.up);   // 3
                s.AddObservation(Self.IsGrounded);
                s.AddObservation(Self.Consciousness);
                s.AddObservation(Self.Stamina);
                s.AddObservation(Self.IsLifted);
                s.AddObservation(Self.IsHanging);
                AddHand(s, Self.LeftHand);                                      // 2
                AddHand(s, Self.RightHand);                                     // 2
                s.AddObservation(Env.TimeLeft / Env.RoundTime);
                return;
            }

            // --- 나 (19) ---
            var hips = Self.Body[Part.Hips];
            Vector3 myPos = frame * (hips.position - c);
            s.AddObservation(myPos.x / r0);
            s.AddObservation(myPos.z / r0);
            s.AddObservation(Env.EdgeDistance(Self) / r0);
            s.AddObservation(hips.position.y - c.y);
            s.AddObservation(frame * hips.linearVelocity / 5f);              // 3
            s.AddObservation(frame * Self.Body[Part.Chest].transform.up);     // 3
            s.AddObservation(Self.IsGrounded);
            s.AddObservation(Self.Consciousness);
            s.AddObservation(Self.Stamina);
            s.AddObservation(Self.IsLifted);
            s.AddObservation(Self.IsHanging);
            AddHand(s, Self.LeftHand);                                        // 2
            AddHand(s, Self.RightHand);                                       // 2

            // --- 상대 (19) ---
            AddOpponent(s, Opponent, hips, c, r0);

            // --- 경기 (2) ---
            s.AddObservation(Env.CurrentRadius / r0);
            s.AddObservation(Env.TimeLeft / Env.RoundTime);

            // --- 회전 막대 (3, 막대를 보는 모델만. 막대가 없으면 0) ---
            if (SeesSpinner)
            {
                var sp = Env.Spinner;
                s.AddObservation(sp != null ? SpinnerObs(frame, sp.Angle, sp.AngularVelocity) : Vector3.zero);
            }

            // --- 스킬 (5, 스킬 모델만) ---
            if (UsesSkills)
            {
                s.AddObservation(Self.Stun);
                s.AddObservation(Opponent.Stun);
                s.AddObservation(Opponent.IsWindingUp || Opponent.IsHeadbutting ? 1f : 0f);
                s.AddObservation(Self.HeadbuttReady ? 1f : 0f);
                s.AddObservation(Self.PunchReady ? 1f : 0f);
            }

            // --- 3인 난투 (20, 난투 모델만): 먼 봇 ---
            if (UsesFfa)
            {
                // 가까운 봇 = 위의 상대 칸, 먼 봇 = 여기 (같은 19개 + 남아 있음). 떨어졌으면 0
                s.AddObservation(Other != null ? 1f : 0f);
                if (Other != null) AddOpponent(s, Other, Self.Body[Part.Hips], c, r0);
                else for (int k = 0; k < 19; k++) s.AddObservation(0f);
            }
        }

        void ResetSkillCounters()
        {
            prevHbDealt = Self.HeadbuttHits; prevHbTaken = Opponent.HeadbuttHits;
            prevPunchDealt = Self.PunchHits; prevPunchTaken = Opponent.PunchHits;
            prevKoDealt = Opponent.StunKOs; prevKoTaken = Self.StunKOs;
        }

        /// <summary>상대 한 명의 관측 (19). 3인 난투에서는 다른 봇에도 똑같이 쓴다</summary>
        void AddOpponent(VectorSensor s, FighterController o, Rigidbody hips, Vector3 c, float r0)
        {
            var oh = o.Body[Part.Hips];
            s.AddObservation(frame * (oh.position - hips.position) / 5f);     // 3
            Vector3 oppPos = frame * (oh.position - c);
            s.AddObservation(oppPos.x / r0);
            s.AddObservation(oppPos.z / r0);
            s.AddObservation(Env.EdgeDistance(o) / r0);
            s.AddObservation(frame * oh.linearVelocity / 5f);                 // 3
            s.AddObservation(frame * o.Body[Part.Chest].transform.up);        // 3
            Vector3 of = frame * o.Facing;
            s.AddObservation(of.x);
            s.AddObservation(of.z);
            s.AddObservation(o.IsGrounded);
            s.AddObservation(o.Consciousness);
            s.AddObservation(o.Stamina);
            s.AddObservation(o.IsLifted);
            s.AddObservation(o.LeftHand.GrabbedFighter == Self || o.RightHand.GrabbedFighter == Self);
        }

        static int Delta(int now, ref int prev) { int d = Mathf.Max(0, now - prev); prev = now; return d; }

        static void AddHand(VectorSensor s, HandGrabber h)
        {
            s.AddObservation(h.GrabbedFighter != null);
            s.AddObservation(h.IsGrabbingWorld);
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            var a = actions.DiscreteActions;
            Quaternion toWorld = Quaternion.Inverse(frame);

            var i = new FighterInput();
            Vector2 m = FighterInput.MoveFromIndex(a[0]); // 기준 좌표계 기준 (y = 앞)
            Vector3 mw = toWorld * new Vector3(m.x, 0f, m.y);
            i.move = new Vector2(mw.x, mw.z);
            i.grabLeft = a[1] == 1;
            i.grabRight = a[2] == 1;
            i.jump = a[3] == 1;
            if (a[4] == 1)
            {
                Vector3 fw = toWorld * Vector3.forward;
                i.aim = new Vector2(fw.x, fw.z);
            }
            i.armPitch = a[5] - 1f;
            if (UsesSkills) { i.headbutt = a[6] == 1; i.punch = a[7] == 1; }
            current = i;

            // --- 보상 B (작은 shaping) ---
            // 주의: DecisionRequester.TakeActionsBetweenDecisions 때문에 이 함수는 판단할 때만이 아니라
            // 물리 스텝마다 불린다. 그래서 시간 벌점은 경과 시간(dt)에 비례하게 준다.
            // 거리 변화 보상은 직전 호출과의 차이라서 호출 횟수와 무관하다.
            AddReward(-timePenaltyPerSecond * Time.fixedDeltaTime);

            // 스킬 사건 보상 (맞히면 +, 맞으면 −, 사건마다 1번). 보상 A에서는 0
            if (UsesSkills)
            {
                AddReward(headbuttHitReward * (Delta(Self.HeadbuttHits, ref prevHbDealt) - Delta(Opponent.HeadbuttHits, ref prevHbTaken)));
                AddReward(punchHitReward * (Delta(Self.PunchHits, ref prevPunchDealt) - Delta(Opponent.PunchHits, ref prevPunchTaken)));
                AddReward(stunKoReward * (Delta(Opponent.StunKOs, ref prevKoDealt) - Delta(Self.StunKOs, ref prevKoTaken)));
            }

            float dist = Distance();
            if (dist > 0.8f) AddReward(approachReward * Mathf.Clamp(prevDistance - dist, -0.5f, 0.5f));
            prevDistance = dist;

            bool holding = Self.LeftHand.GrabbedFighter == Opponent || Self.RightHand.GrabbedFighter == Opponent;
            if (holding && !grabbedThisEpisode)
            {
                grabbedThisEpisode = true;
                AddReward(grabReward);
            }

            float oppEdge = Env.EdgeDistance(Opponent);
            if (holding) AddReward(pushOutReward * Mathf.Clamp(prevOppEdge - oppEdge, -0.5f, 0.5f));
            prevOppEdge = oppEdge;

            // 안전 영역 복귀 (한 판에 한 번)
            float myEdge = Env.EdgeDistance(Self) / Mathf.Max(Env.CurrentRadius, 0.01f);
            if (myEdge < dangerZone) wasInDanger = true;
            else if (wasInDanger && !safeReturnGiven && myEdge > safeZone)
            {
                safeReturnGiven = true;
                AddReward(safeReturnReward);
            }
        }

        /// <summary>사람이 직접 조종해볼 때 (Behavior Type = Heuristic Only).</summary>
        public override void Heuristic(in ActionBuffers actionsOut)
        {
            var a = actionsOut.DiscreteActions;
            for (int k = 0; k < a.Length; k++) a[k] = 0;
            a[5] = 1;
        }
    }
}
