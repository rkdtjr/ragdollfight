using Unity.MLAgents;
using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 학습용 경기장 하나: 경기장 + 에이전트(P1) + 상대 봇(P2).
    /// 규칙은 ArenaGame과 같다 (링아웃, 서든데스, 시간 종료 판정). 화면·입력·카메라만 없다.
    /// 여러 개를 띄워서 한 번에 여러 판을 동시에 학습한다.
    /// </summary>
    public class TrainingArena : MonoBehaviour, IFightContext
    {
        [Header("Match")]
        public float arenaRadius = 5f;
        public float roundTime = 30f;
        public float suddenDeathTime = 12f;
        public float suddenDeathMinRadius = 1f;
        public float fallHeight = -1.5f;
        public float spawnDistance = 2f;

        [Header("Rewards (보상 A)")]
        public float winReward = 1f;
        [Tooltip("둘 다 떨어졌을 때 보상. 음수로 둬서 같이 뛰어내리는 전략을 막는다")]
        public float mutualFallReward = -0.5f;

        readonly RingOutJudge judge = new RingOutJudge();

        public Arena Arena { get; private set; }
        public FighterAgent Agent { get; private set; }
        public FighterController[] Fighters { get; } = new FighterController[2];
        /// <summary>3인 난투 (-ffa 1): AI 1명 + 봇 2명, 마지막까지 남으면 승. 봇은 가장 가까운 상대를 노린다</summary>
        public static bool FreeForAll;
        /// <summary>3인 난투의 세 번째 파이터 (봇)</summary>
        public FighterController Third { get; private set; }
        FighterController[] ffaAll;
        bool[] ffaOut = new bool[3];
        int ffaEliminated;

        public enum Bot { Rush, Grab, Random, Fsm, JumpRush } // Fsm = 평가 전용 (가중치 0이라 학습 때는 안 나온다)
        /// <summary>판마다 상대 봇을 뽑는 비율 (Rush, Grab, Random)</summary>
        public static float[] BotWeights = { 0.4f, 0.4f, 0.2f, 0f, 0f }; // enum 순서: Rush, Grab, Random, Fsm, JumpRush
        /// <summary>평가 때 한 종류만 쓰려면 지정 (null = 섞어서)</summary>
        public static Bot? ForcedBot;
        /// <summary>AI vs AI 평가: 상대(P2)도 이 모델로 조종한다 (null = 봇)</summary>
        public static Unity.InferenceEngine.ModelAsset OpponentModel;
        FighterAgent opponentAgent;
        /// <summary>이 경기장이 고정 모델 상대를 쓰는지. -opponentRatio R로 일부 경기장만 고정 모델, 나머지는 봇 상대로 학습할 수 있다</summary>
        [HideInInspector] public bool useOpponentModel = true;
        Unity.InferenceEngine.ModelAsset OppModel => useOpponentModel ? OpponentModel : null;
        /// <summary>셀프 플레이 경기장: 상대(P2)도 학습 중인 같은 정책(다른 팀)이 조종한다</summary>
        [HideInInspector] public bool selfPlay;
        public Bot CurrentBot { get; private set; }
        public float TimeLeft { get; private set; }

        // 통계 (TensorBoard에 기록)
        int episodes;

        public void Build(Unity.InferenceEngine.ModelAsset model = null)
        {
            Arena = Arena.Create(transform, arenaRadius);
            Color[] colors = { new Color(0.35f, 0.6f, 0.95f), new Color(0.95f, 0.45f, 0.35f) }; // AI = 파랑, 봇 = 빨강 (게임과 같게)
            for (int i = 0; i < 2; i++)
            {
                var rd = Ragdoll.Create($"Fighter{i + 1}", transform.position + Vector3.right * (i == 0 ? -2f : 2f), Quaternion.identity, colors[i], transform);
                var fc = rd.gameObject.AddComponent<FighterController>();
                fc.Init();
                Fighters[i] = fc;
            }

            if (OppModel == null && !selfPlay) BotPhysique.ApplyBody(Fighters[1]);
            if (FreeForAll)
            {
                var rd3 = Ragdoll.Create("Fighter3", transform.position + Vector3.forward * 2f, Quaternion.identity, new Color(0.95f, 0.8f, 0.3f), transform);
                Third = rd3.gameObject.AddComponent<FighterController>();
                Third.Init();
                BotPhysique.ApplyBody(Third);
                ffaAll = new[] { Fighters[0], Fighters[1], Third };
            }
            ResetRound();
            Agent = FighterAgent.Create(transform, this, Fighters[0], Fighters[1], model);
            if (OppModel != null)
                opponentAgent = FighterAgent.Create(transform, this, Fighters[1], Fighters[0], OppModel);
            else if (selfPlay)
                opponentAgent = FighterAgent.Create(transform, this, Fighters[1], Fighters[0], null, teamId: 1);
            mutualFallReward = TrainingManager.MutualFallReward;
            if (!TrainingManager.Shaping)
            {
                // 보상 A: 승패 + 시간 벌점만
                foreach (var ag in new[] { Agent, opponentAgent })
                {
                    if (ag == null) continue;
                    ag.approachReward = 0f;
                    ag.headbuttHitReward = ag.punchHitReward = ag.stunKoReward = ag.stunnedRingOutReward = 0f;
                    ag.ffaEliminateReward = 0f;
                    ag.grabReward = 0f;
                    ag.pushOutReward = 0f;
                    ag.safeReturnReward = 0f;
                }
            }
        }

        public void ResetRound()
        {
            CurrentBot = ForcedBot ?? PickBot();
            if (FreeForAll) { ResetFreeForAll(); return; }
            if (OppModel == null && !selfPlay) Fighters[1].InputSource = CurrentBot switch
            {
                Bot.Grab => new GrabBotInput(Fighters[1], Fighters[0], this),
                Bot.Random => new RandomBotInput(Fighters[1]),
                Bot.Fsm => new FsmBotInput(Fighters[1], Fighters[0], this),
                Bot.JumpRush => new JumpRushBotInput(Fighters[1], Fighters[0]),
                _ => new RushBotInput(Fighters[1], Fighters[0]),
            };

            // 시작 방향·위치를 무작위로 (어느 쪽에서 시작해도 이길 수 있게)
            float angle = Random.Range(0f, 360f);
            Vector3 axis = Quaternion.Euler(0f, angle, 0f) * Vector3.right;
            bool swap = Random.value < 0.5f;
            for (int i = 0; i < 2; i++)
            {
                float side = (i == 0) == swap ? 1f : -1f;
                Vector3 pos = transform.position + axis * side * spawnDistance + Vector3.up * 0.05f;
                var rot = Quaternion.LookRotation(-axis * side, Vector3.up);
                Fighters[i].ResetFighter(pos, rot);
            }
            Arena.SetRadius(arenaRadius);
            Arena.ResetSpinner(axis);
            Arena.ResetSweeper(axis);
            Arena.ResetTilt();
            TimeLeft = roundTime;
            judge.Reset();
        }

        IFighterInputSource MakeBot(Bot kind, FighterController self, FighterController target) => kind switch
        {
            Bot.Grab => new GrabBotInput(self, target, this),
            Bot.Random => new RandomBotInput(self),
            Bot.Fsm => new FsmBotInput(self, target, this),
            Bot.JumpRush => new JumpRushBotInput(self, target),
            _ => new RushBotInput(self, target),
        };

        void ResetFreeForAll()
        {
            // 봇 2명은 각자 종류를 뽑고, 가장 가까운 상대를 노린다 (AI도 서로도)
            var kinds = new[] { CurrentBot, ForcedBot ?? PickBot() };
            for (int k = 0; k < 2; k++)
            {
                var kind = kinds[k];
                var self = ffaAll[k + 1];
                self.InputSource = new NearestTargetBot(self, ffaAll, IsOut, (me, tgt) => MakeBot(kind, me, tgt));
            }
            // 세 명을 원 위 120도 간격에 무작위 순서로
            float angle = Random.Range(0f, 360f);
            int start = Random.Range(0, 3);
            for (int i = 0; i < 3; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, angle + 120f * ((i + start) % 3), 0f) * Vector3.right;
                ffaAll[i].ResetFighter(transform.position + dir * spawnDistance + Vector3.up * 0.05f, Quaternion.LookRotation(-dir, Vector3.up));
            }
            for (int i = 0; i < 3; i++) ffaOut[i] = false;
            ffaEliminated = 0;
            Arena.SetRadius(arenaRadius);
            Arena.ResetSpinner(Vector3.right);
            Arena.ResetSweeper(Vector3.right);
            Arena.ResetTilt();
            TimeLeft = roundTime;
            UpdateFfaTargets();
        }

        /// <summary>AI가 보는 상대: 가장 가까운 살아 있는 봇 = Opponent, 다른 봇 = Other</summary>
        void UpdateFfaTargets()
        {
            if (Agent == null) return;
            FighterController a = ffaOut[1] ? null : Fighters[1], b = ffaOut[2] ? null : Third;
            Vector3 me = Fighters[0].Body[Part.Hips].position;
            if (a != null && b != null && (b.Body[Part.Hips].position - me).sqrMagnitude < (a.Body[Part.Hips].position - me).sqrMagnitude) (a, b) = (b, a);
            if (a == null) (a, b) = (b, null);
            if (a == null) return;
            Agent.Opponent = a;
            Agent.Other = b;
        }

        void FixedUpdateFreeForAll()
        {
            TimeLeft -= Time.fixedDeltaTime;
            Arena.UpdateSuddenDeath(TimeLeft, suddenDeathTime, suddenDeathMinRadius);
            for (int i = 1; i < 3; i++)
                if (!ffaOut[i] && IsOut(ffaAll[i]))
                {
                    ffaOut[i] = true; ffaEliminated++;
                    if (!IsOut(Fighters[0])) Agent.AddReward(Agent.ffaEliminateReward);
                }
            UpdateFfaTargets();
            bool aiOut = IsOut(Fighters[0]);
            bool allBotsOut = ffaOut[1] && ffaOut[2];
            if (!aiOut && !allBotsOut && TimeLeft > 0f) return;

            int result; float reward; bool mutual = false;
            if (aiOut && allBotsOut) { result = 0; mutual = true; reward = mutualFallReward; }
            else if (aiOut) { result = -1; reward = -winReward; }
            else if (allBotsOut) { result = 1; reward = winReward; }
            else { result = 0; reward = 0f; }
            Agent.AddReward(reward);
            var stats = Academy.Instance.StatsRecorder;
            stats.Add("Match/Win", result > 0 ? 1f : 0f);
            stats.Add("Match/Loss", result < 0 ? 1f : 0f);
            stats.Add("Match/MutualFall", mutual ? 1f : 0f);
            stats.Add("Match/Length", roundTime - TimeLeft);
            stats.Add("FFA/BotsOut", ffaEliminated);
            stats.Add("FFA/Timeout", result == 0 && !mutual ? 1f : 0f);
            episodes++;
            TrainingManager.ReportResult(result, result > 0, mutual, roundTime - TimeLeft);
            Agent.EndEpisode();
            ResetRound();
        }

        public Vector3 Center => transform.position;
        public float BaseRadius => arenaRadius;
        public float CurrentRadius => Arena.CurrentRadius;
        public float RoundTime => roundTime;
        public Spinner Spinner => Arena.ActiveSpinner;

        static Bot PickBot()
        {
            float total = 0f;
            foreach (var w in BotWeights) total += w;
            float r = Random.value * total;
            for (int k = 0; k < BotWeights.Length; k++)
            {
                r -= BotWeights[k];
                if (r <= 0f) return (Bot)k;
            }
            return Bot.Rush;
        }

        bool IsOut(FighterController f) => f.Body[Part.Hips].position.y - transform.position.y < fallHeight;

        void FixedUpdate()
        {
            if (Agent == null) return;
            if (FreeForAll) { FixedUpdateFreeForAll(); return; }
            TimeLeft -= Time.fixedDeltaTime;
            Arena.UpdateSuddenDeath(TimeLeft, suddenDeathTime, suddenDeathMinRadius);

            var outcome = judge.Update(IsOut(Fighters[0]), IsOut(Fighters[1]), Time.fixedDeltaTime);
            if (outcome == RingOutJudge.Outcome.None && (judge.Pending || TimeLeft > 0f)) return;

            int result; // +1 승, -1 패, 0 무
            float reward;
            bool mutual = outcome == RingOutJudge.Outcome.MutualFall;
            bool ringOutWin = outcome == RingOutJudge.Outcome.P1Win;
            if (outcome == RingOutJudge.Outcome.P1Win || outcome == RingOutJudge.Outcome.P2Win)
            {
                result = ringOutWin ? 1 : -1;
                reward = result * winReward;
            }
            else if (mutual) { result = 0; reward = mutualFallReward; }
            else { result = 0; reward = 0f; } // 시간 종료 = 무승부 (판정승 없음)

            Agent.AddReward(reward);
            bool stunnedRingOut = FighterController.SkillsEnabled && result > 0 && Fighters[1].IsKnockedOut;
            if (stunnedRingOut) Agent.AddReward(Agent.stunnedRingOutReward);
            var stats = Academy.Instance.StatsRecorder;
            if (selfPlay)
            {
                // 상대도 같은 규칙으로 보상 (제로섬, 동시 낙하는 둘 다 벌점)
                opponentAgent.AddReward(mutual ? mutualFallReward : -result * winReward);
                stats.Add("SelfPlay/Decisive", result != 0 ? 1f : 0f);
                stats.Add("SelfPlay/MutualFall", mutual ? 1f : 0f);
                stats.Add("SelfPlay/Timeout", result == 0 && !mutual ? 1f : 0f);
                stats.Add("SelfPlay/Length", roundTime - TimeLeft);
                Agent.EndEpisode();
                opponentAgent.EndEpisode();
                ResetRound();
                return;
            }
            stats.Add("Match/Win", result > 0 ? 1f : 0f);
            string vsName = OppModel != null ? "Target" : CurrentBot.ToString();
            stats.Add($"Match/Win_vs_{vsName}", result > 0 ? 1f : 0f);
            stats.Add($"Match/MutualFall_vs_{vsName}", mutual ? 1f : 0f);
            if (FighterController.SkillsEnabled)
            {
                stats.Add("Skill/Headbutts", Fighters[0].HeadbuttCount);
                stats.Add("Skill/HeadbuttHits", Fighters[0].HeadbuttHits);
                stats.Add("Skill/OpponentHeadbuttHits", Fighters[1].HeadbuttHits);
                stats.Add("Skill/Punches", Fighters[0].PunchCount);
                stats.Add("Skill/PunchHits", Fighters[0].PunchHits);
                stats.Add("Skill/StunKOsDealt", Fighters[1].StunKOs);
                stats.Add("Skill/StunKOsTaken", Fighters[0].StunKOs);
                stats.Add("Skill/StunnedRingOut", stunnedRingOut ? 1f : 0f);
            }
            stats.Add("Match/Loss", result < 0 ? 1f : 0f);
            stats.Add("Match/RingOutWin", ringOutWin ? 1f : 0f);
            stats.Add("Match/MutualFall", mutual ? 1f : 0f);
            stats.Add("Match/Length", roundTime - TimeLeft);
            episodes++;
            TrainingManager.ReportResult(result, ringOutWin, mutual, roundTime - TimeLeft);

            Agent.EndEpisode();
            if (opponentAgent != null) opponentAgent.EndEpisode();
            ResetRound();
        }
    }
}
