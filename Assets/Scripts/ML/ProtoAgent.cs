using Unity.MLAgents;
using Unity.MLAgents.Actuators;
using Unity.MLAgents.Policies;
using Unity.MLAgents.Sensors;
using UnityEngine;
using RagdollFight.Proto;

namespace RagdollFight
{
    /// <summary>
    /// ProtoFighter 강화학습 에이전트.
    /// 기준 좌표계: 상대를 바라보는 방향(+z).
    /// 행동 MultiDiscrete [9, 2, 3, 3, 3, 2]:
    ///   0: move 9방향 (0=정지, 1~8=앞부터 시계방향)
    ///   1: aim 2 (0=상대 쪽, 1=가장자리 바깥쪽)
    ///   2: pitch 3 (-0.6 아래 / 0.15 수평 / 0.35 위)
    ///   3: handL 3 (0=뗌, 1=짧게 탭=펀치, 2=꾹 누름=잡기 진입·유지)
    ///   4: handR 3 (동일)
    ///   5: raise 2 (만세·들기)
    /// </summary>
    public class ProtoAgent : Agent
    {
        public const int ObservationSize = 49;
        public static readonly int[] ActionBranches = { 9, 2, 3, 3, 3, 2 };
        public static readonly int[] ActionBranchesWithMoves = { 9, 2, 3, 3, 3, 2, 2, 2, 2 }; // + jump, kick, headbutt
        public static bool TrainWithMoves;
        public static bool ModelUsesMoves(Unity.InferenceEngine.ModelAsset m) => m != null && m.name.Contains("Moves");
        public bool UsesMoves { get; private set; }

        [Header("Shaping & Inductive Bias")]
        public bool shaping = true;
        public bool goalObs;
        public bool pbrs;
        public float pbrsGamma = 0.995f;
        public float timePenaltyPerSecond = 0.005f;
        public float approachReward = 0.005f;
        public float cleanHitReward = 0.02f;
        public float koReward = 0.25f;
        public float grabKoReward = 0.03f;
        public float liftReward = 0.06f;
        public float pushOutReward = 0.03f;

        public ProtoTrainingArena Env { get; set; }
        public ProtoFighter Self { get; private set; }
        public ProtoFighter Opponent { get; private set; }
        public ProtoInput CurrentInput { get; private set; }

        Quaternion frame = Quaternion.identity;
        float prevDist, prevOppEdge, prevPhi;
        int prevOppHits, prevOppKOs;
        bool grabbedKoThisKo, liftedThisKo;
        readonly float[] holdTimer = new float[2];
        readonly bool[] prevHandOut = new bool[2];
        int decisionStep;
        const int DecisionPeriodSteps = 5;
        const float GrabHoldCommit = 0.32f; // Windup(0.15)+Strike(0.10)+여유(0.07) → 한 번의 2 결정으로 잡기까지 도달

        public static ProtoAgent Create(Transform parent, ProtoTrainingArena env, Unity.InferenceEngine.ModelAsset model, int teamId = 0)
        {
            var go = new GameObject($"ProtoAgent_T{teamId}");
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            var bp = go.AddComponent<BehaviorParameters>();
            bp.BehaviorName = "ProtoFighter";
            bool usesMoves = model != null ? ModelUsesMoves(model) : TrainWithMoves;
            bp.BrainParameters.VectorObservationSize = ObservationSize;
            bp.BrainParameters.ActionSpec = ActionSpec.MakeDiscrete(usesMoves ? ActionBranchesWithMoves : ActionBranches);
            bp.TeamId = teamId;
            if (model != null)
            {
                bp.Model = model;
                bp.BehaviorType = BehaviorType.InferenceOnly;
            }
            var agent = go.AddComponent<ProtoAgent>();
            agent.Env = env;
            agent.UsesMoves = usesMoves;
            var dr = go.AddComponent<DecisionRequester>();
            dr.DecisionPeriod = DecisionPeriodSteps; // 0.05s = 20Hz
            dr.TakeActionsBetweenDecisions = true;
            go.SetActive(true);
            return agent;
        }

        public void Bind(ProtoFighter self, ProtoFighter opp)
        {
            Self = self;
            Opponent = opp;
            CurrentInput = new ProtoInput();
            UpdateFrame();
            prevDist = Dist();
            prevOppEdge = EdgeDist(opp);
            prevOppHits = opp != null ? opp.CleanHitsTaken : 0;
            prevOppKOs = opp != null ? opp.KoCount : 0;
            prevPhi = pbrs ? ComputePhi() : 0f;
            grabbedKoThisKo = liftedThisKo = false;
            holdTimer[0] = holdTimer[1] = 0f;
            prevHandOut[0] = prevHandOut[1] = false;
            decisionStep = 0;
        }

        public override void OnEpisodeBegin()
        {
            CurrentInput = new ProtoInput();
            if (Self != null && Opponent != null)
            {
                UpdateFrame();
                prevDist = Dist();
                prevOppEdge = EdgeDist(Opponent);
                prevOppHits = Opponent.CleanHitsTaken;
                prevOppKOs = Opponent.KoCount;
                prevPhi = pbrs ? ComputePhi() : 0f;
            }
            else prevPhi = 0f;
            grabbedKoThisKo = liftedThisKo = false;
            holdTimer[0] = holdTimer[1] = 0f;
            prevHandOut[0] = prevHandOut[1] = false;
            decisionStep = 0;
        }

        void UpdateFrame()
        {
            if (Self == null || Opponent == null || Self.Body == null || Opponent.Body == null) return;
            Vector3 d = Opponent.Body[Part.Hips].position - Self.Body[Part.Hips].position;
            d.y = 0f;
            if (d.sqrMagnitude > 1e-4f) frame = Quaternion.Inverse(Quaternion.LookRotation(d.normalized, Vector3.up));
        }

        float Dist()
        {
            if (Self == null || Opponent == null || Self.Body == null || Opponent.Body == null) return 0f;
            Vector3 d = Opponent.Body[Part.Hips].position - Self.Body[Part.Hips].position;
            d.y = 0f;
            return d.magnitude;
        }

        float EdgeDist(ProtoFighter f)
        {
            if (f == null || f.Body == null || Env == null) return 0f;
            return Env.EdgeDistance(f.Body[Part.Hips].position);
        }

        Vector3 OutwardDir(ProtoFighter f)
        {
            if (f == null || f.Body == null || Env == null) return Vector3.forward;
            return Env.OutwardDirection(f.Body[Part.Hips].position);
        }

        public override void CollectObservations(VectorSensor sensor)
        {
            if (Self == null || Opponent == null || Self.Body == null || Opponent.Body == null || Env == null)
            {
                for (int i = 0; i < ObservationSize; i++) sensor.AddObservation(0f);
                return;
            }
            UpdateFrame();
            float invR = 1f / Mathf.Max(0.5f, Env.BaseRadius);

            // ── Self (16) ──
            Vector3 sPos = Self.Body[Part.Hips].position - Env.Center;
            Vector3 sLoc = frame * new Vector3(sPos.x, 0f, sPos.z) * invR;
            sensor.AddObservation(sLoc.x);
            sensor.AddObservation(sLoc.z);
            sensor.AddObservation(EdgeDist(Self) * invR);
            Vector3 outLocal = frame * OutwardDir(Self);
            sensor.AddObservation(outLocal.x);
            sensor.AddObservation(outLocal.z);
            Vector3 sVel = frame * Self.ComVelocity() * 0.2f;
            sensor.AddObservation(sVel); // 3
            sensor.AddObservation(Self.Tilt / 90f);
            sensor.AddObservation(Self.HipTilt / 90f);
            sensor.AddObservation(Self.FeetGrounded ? 1f : 0f);
            sensor.AddObservation(Self.State == BodyState.KO ? 1f : 0f);
            sensor.AddObservation(Self.Concussion);
            sensor.AddObservation(Self.Stamina);
            sensor.AddObservation(Self.Exhausted ? 1f : 0f);
            sensor.AddObservation(Self.IsLifting ? 1f : 0f);

            // ── Self Hands (6) ──
            sensor.AddObservation(Self.GripCount * 0.5f);
            sensor.AddObservation(Self.PhaseL == HandPhase.Strike || Self.PhaseL == HandPhase.Windup ? 1f : 0f);
            sensor.AddObservation(Self.PhaseR == HandPhase.Strike || Self.PhaseR == HandPhase.Windup ? 1f : 0f);
            sensor.AddObservation(Self.IsHandGripping(true) ? 1f : 0f);
            sensor.AddObservation(Self.IsHandGripping(false) ? 1f : 0f);
            sensor.AddObservation(Opponent.IsGripping(Self) ? 1f : 0f);

            // ── Opponent (17) ──
            Vector3 rel = frame * (Opponent.Body[Part.Hips].position - Self.Body[Part.Hips].position) * invR;
            sensor.AddObservation(rel); // 3
            sensor.AddObservation(Dist() * invR);
            sensor.AddObservation(EdgeDist(Opponent) * invR);
            Vector3 oVel = frame * Opponent.ComVelocity() * 0.2f;
            sensor.AddObservation(oVel); // 3
            sensor.AddObservation(Opponent.Tilt / 90f);
            sensor.AddObservation(Opponent.HipTilt / 90f);
            sensor.AddObservation(Opponent.FeetGrounded ? 1f : 0f);
            sensor.AddObservation(Opponent.State == BodyState.KO ? 1f : 0f);
            sensor.AddObservation(Opponent.Concussion);
            sensor.AddObservation(Opponent.Stamina);
            sensor.AddObservation(Opponent.Exhausted ? 1f : 0f);
            sensor.AddObservation(Opponent.GripCount * 0.5f);
            sensor.AddObservation(Opponent.IsLifting ? 1f : 0f);

            // ── Match & Facing (5) ──
            sensor.AddObservation(Env.TimeLeft / Mathf.Max(1f, Env.RoundTime));
            sensor.AddObservation(Env.CurrentRadius * invR);
            Vector3 sf = frame * Self.Facing;
            sensor.AddObservation(sf.x);
            sensor.AddObservation(sf.z);
            Vector3 of = frame * Opponent.Facing;
            sensor.AddObservation(of.z); // -1 = looking right at me

            // ── Goal-Aligned Drop Obs (5): -goalObs 1일 때 활성, 아니면 0 패딩 ──
            if (goalObs)
            {
                Vector3 oppDropDir = Env.BestDropDirection(Opponent.Body[Part.Hips].position, out float oppDropDist, out float oppDropWallH);
                Vector3 od = frame * oppDropDir;
                sensor.AddObservation(od.x);
                sensor.AddObservation(od.z);
                sensor.AddObservation(oppDropDist * invR);
                sensor.AddObservation(oppDropWallH);
                sensor.AddObservation(Mathf.Clamp((Opponent.Com().y - oppDropWallH) * 0.5f, -1f, 2f));
            }
            else
            {
                for (int i = 0; i < 5; i++) sensor.AddObservation(0f);
            }
        }

        float ComputePhi()
        {
            if (Opponent == null || Opponent.Body == null || Env == null) return 0f;
            float R = Mathf.Max(0.5f, Env.BaseRadius);
            Env.BestDropDirection(Opponent.Body[Part.Hips].position, out float dropDist, out _);
            float edgeProx = 1f - Mathf.Clamp01(Mathf.Max(0f, dropDist) / R);
            float liftH = Mathf.Clamp01((Opponent.Com().y - 0.65f) / 1.0f);
            return 0.25f * edgeProx + 0.25f * liftH;
        }

        public void FinishPbrs()
        {
            if (!pbrs) return;
            AddReward(-prevPhi);
            prevPhi = 0f;
        }

        bool ResolveHand(int k, int act, bool isGripping, float dt, int subStep)
        {
            if (holdTimer[k] > 0f) holdTimer[k] = Mathf.Max(0f, holdTimer[k] - dt);
            bool outVal;
            if (act == 2)
            {
                // 잡기 진입·유지: 아직 못 잡았으면 잡기 구간까지 0.32s 유지 보장
                if (!isGripping) holdTimer[k] = GrabHoldCommit;
                outVal = true;
            }
            else if (act == 1)
            {
                // 짧은 탭 = 펀치 1회 (직전에 누르고 있었으면 0스텝에 떼어 1스텝에 상승 엣지 생성)
                holdTimer[k] = 0f;
                if (subStep == 0) outVal = !prevHandOut[k];
                else if (subStep == 1) outVal = true;
                else outVal = false;
            }
            else
            {
                // 뗌: 이미 잡고 있으면 즉시 놓아 던지기 정밀도 확보. 잡으러 뻗는 중(holdTimer)이면 진입 완료까지 유지
                if (isGripping) { holdTimer[k] = 0f; outVal = false; }
                else outVal = holdTimer[k] > 0f;
            }
            prevHandOut[k] = outVal;
            return outVal;
        }

        public override void OnActionReceived(ActionBuffers actions)
        {
            if (Self == null || Opponent == null || Self.Body == null || Opponent.Body == null) return;
            var d = actions.DiscreteActions;
            int moveIdx = d[0];
            int aimMode = d[1];
            int pitchIdx = d[2];
            int actL = d[3];
            int actR = d[4];
            bool raise = d[5] == 1;
            bool jump = UsesMoves && d.Length > 6 && d[6] == 1;
            bool kick = UsesMoves && d.Length > 7 && d[7] == 1;
            bool headbutt = UsesMoves && d.Length > 8 && d[8] == 1;

            int subStep = decisionStep % DecisionPeriodSteps;
            decisionStep++;
            float dt = Time.fixedDeltaTime;
            bool handL = ResolveHand(0, actL, Self.IsHandGripping(true), dt, subStep);
            bool handR = ResolveHand(1, actR, Self.IsHandGripping(false), dt, subStep);

            Quaternion invFrame = Quaternion.Inverse(frame);
            Vector2 move = Vector2.zero;
            if (moveIdx > 0)
            {
                float ang = (moveIdx - 1) * 45f * Mathf.Deg2Rad;
                Vector3 localDir = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
                Vector3 worldDir = invFrame * localDir;
                move = new Vector2(worldDir.x, worldDir.z);
            }

            Vector3 aimWorld = aimMode == 1
                ? (goalObs ? Env.BestDropDirection(Self.Body[Part.Hips].position, out _, out _) : OutwardDir(Self))
                : (invFrame * Vector3.forward);
            float pitch = pitchIdx == 0 ? -0.6f : pitchIdx == 1 ? 0.15f : 0.35f;

            CurrentInput = new ProtoInput
            {
                move = move,
                aim = new Vector2(aimWorld.x, aimWorld.z),
                pitch = pitch,
                handL = handL,
                handR = handR,
                raise = raise,
                jump = jump,
                kick = kick,
                headbutt = headbutt,
            };

            // ── 스텝 보상 ──
            AddReward(-timePenaltyPerSecond * dt);
            if (pbrs && subStep == 0)
            {
                float phi = ComputePhi();
                AddReward(pbrsGamma * phi - prevPhi);
                prevPhi = phi;
            }
            if (!shaping) return;

            float dist = Dist();
            if (dist > 1.0f) AddReward(approachReward * (prevDist - dist));
            prevDist = dist;

            if (Opponent.CleanHitsTaken > prevOppHits)
            {
                AddReward(cleanHitReward * (Opponent.CleanHitsTaken - prevOppHits));
                prevOppHits = Opponent.CleanHitsTaken;
            }
            if (Opponent.KoCount > prevOppKOs)
            {
                AddReward(koReward * (Opponent.KoCount - prevOppKOs));
                prevOppKOs = Opponent.KoCount;
                grabbedKoThisKo = liftedThisKo = false;
            }

            bool oppKO = Opponent.State == BodyState.KO;
            if (oppKO && !grabbedKoThisKo && Self.IsGripping(Opponent))
            {
                AddReward(grabKoReward);
                grabbedKoThisKo = true;
            }
            if (!liftedThisKo && Self.IsLifting && Opponent.Com().y > Self.Com().y + 0.35f)
            {
                AddReward(liftReward);
                liftedThisKo = true;
            }

            float oppEdge = EdgeDist(Opponent);
            if (Self.IsGripping(Opponent) || dist < 1.2f)
                AddReward(pushOutReward * (prevOppEdge - oppEdge));
            prevOppEdge = oppEdge;
        }
    }
}
