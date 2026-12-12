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

        public enum Bot { Rush, Grab, Random, Fsm, JumpRush } // Fsm = 평가 전용 (가중치 0이라 학습 때는 안 나온다)
        /// <summary>판마다 상대 봇을 뽑는 비율 (Rush, Grab, Random)</summary>
        public static float[] BotWeights = { 0.4f, 0.4f, 0.2f, 0f, 0f }; // enum 순서: Rush, Grab, Random, Fsm, JumpRush
        /// <summary>평가 때 한 종류만 쓰려면 지정 (null = 섞어서)</summary>
        public static Bot? ForcedBot;
        /// <summary>AI vs AI 평가: 상대(P2)도 이 모델로 조종한다 (null = 봇)</summary>
        public static Unity.InferenceEngine.ModelAsset OpponentModel;
        FighterAgent opponentAgent;
        /// <summary>셀프 플레이 경기장: 상대(P2)도 학습 중인 같은 정책(다른 팀)이 조종한다</summary>
        [HideInInspector] public bool selfPlay;
        internal bool Duel { get; set; }
        internal bool SkillInFirstSeat { get; set; }
        public Bot CurrentBot { get; private set; }
        public float TimeLeft { get; private set; }

        // 통계 (TensorBoard에 기록)
        int episodes;
        internal static readonly string[] BehaviorStatNames = {
            "grabTry", "grabOk", "grabHoldSec", "hbTry", "punchTry", "hbHit", "hbTaken",
            "punchHit", "punchTaken", "stunTaken", "stunDealt"
        };

        internal float[] GetBehaviorStats(int side)
        {
            var fighter = Fighters[side];
            var opponent = Fighters[1 - side];
            return new float[] {
                fighter.GrabTries, fighter.LeftHand.RoundOpponentGrabs + fighter.RightHand.RoundOpponentGrabs,
                fighter.GrabHoldSeconds, fighter.HeadbuttCount, fighter.PunchCount, fighter.HeadbuttHits,
                fighter.HeadbuttHitsTaken, fighter.PunchHits, fighter.PunchHitsTaken, fighter.StunKOs,
                opponent.StunKOs,
            };
        }

        void RecordBehaviorStats(StatsRecorder stats, string prefix, int side)
        {
            var values = GetBehaviorStats(side);
            for (int i = 0; i < values.Length; i++) stats.Add(prefix + BehaviorStatNames[i], values[i]);
        }

        void RecordDuelStats(StatsRecorder stats, string role, int side, int result, bool mutual, float length)
        {
            string prefix = $"Duel/{role}_";
            stats.Add(prefix + "win", result > 0 ? 1f : 0f);
            stats.Add(prefix + "loss", result < 0 ? 1f : 0f);
            stats.Add(prefix + "mutualFall", mutual ? 1f : 0f);
            stats.Add(prefix + "timeout", result == 0 && !mutual ? 1f : 0f);
            stats.Add(prefix + "length", length);
            RecordBehaviorStats(stats, prefix, side);
        }

        FighterAgent CreateDuelAgent(int side, bool skills) =>
            FighterAgent.Create(transform, this, Fighters[side], Fighters[1 - side], null,
                behaviorName: skills ? "FighterSkill" : "FighterPhys", duelSkills: skills);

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

            Fighters[0].StatsOpponent = Fighters[1];
            Fighters[1].StatsOpponent = Fighters[0];
            if (OpponentModel == null && !selfPlay && !Duel) BotPhysique.ApplyBody(Fighters[1]);
            ResetRound();
            if (Duel)
            {
                Agent = CreateDuelAgent(0, SkillInFirstSeat);
                opponentAgent = CreateDuelAgent(1, !SkillInFirstSeat);
            }
            else
            {
                Agent = FighterAgent.Create(transform, this, Fighters[0], Fighters[1], model);
                if (OpponentModel != null)
                    opponentAgent = FighterAgent.Create(transform, this, Fighters[1], Fighters[0], OpponentModel);
                else if (selfPlay)
                    opponentAgent = FighterAgent.Create(transform, this, Fighters[1], Fighters[0], null, teamId: 1);
            }
            mutualFallReward = TrainingManager.MutualFallReward;
            if (!TrainingManager.Shaping)
            {
                // 보상 A: 승패 + 시간 벌점만
                foreach (var ag in new[] { Agent, opponentAgent })
                {
                    if (ag == null) continue;
                    ag.approachReward = 0f;
                    ag.headbuttHitReward = ag.punchHitReward = ag.stunKoReward = ag.stunnedRingOutReward = 0f;
                    ag.grabReward = 0f;
                    ag.pushOutReward = 0f;
                    ag.safeReturnReward = 0f;
                }
            }
        }

        public void ResetRound()
        {
            if (!Duel) CurrentBot = ForcedBot ?? PickBot();
            if (OpponentModel == null && !selfPlay && !Duel) Fighters[1].InputSource = CurrentBot switch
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
            if (stunnedRingOut && (!Duel || Agent.UsesSkills)) Agent.AddReward(Agent.stunnedRingOutReward);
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
            float length = roundTime - TimeLeft;
            if (Duel)
            {
                opponentAgent.AddReward(mutual ? mutualFallReward : -result * winReward);
                if (opponentAgent.UsesSkills && FighterController.SkillsEnabled && result < 0 && Fighters[0].IsKnockedOut)
                    opponentAgent.AddReward(opponentAgent.stunnedRingOutReward);
                int skillSide = SkillInFirstSeat ? 0 : 1;
                int skillResult = SkillInFirstSeat ? result : -result;
                RecordDuelStats(stats, "Skill", skillSide, skillResult, mutual, length);
                RecordDuelStats(stats, "Phys", 1 - skillSide, -skillResult, mutual, length);
            }
            else
                RecordBehaviorStats(stats, "Behavior/", 0);

            stats.Add("Match/Win", result > 0 ? 1f : 0f);
            string vsName = Duel ? "Duel" : (OpponentModel != null ? "Target" : CurrentBot.ToString());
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
            stats.Add("Match/Length", length);
            episodes++;
            TrainingManager.ReportResult(result, ringOutWin, mutual, length, this);

            Agent.EndEpisode();
            if (opponentAgent != null) opponentAgent.EndEpisode();
            ResetRound();
            if (Duel)
            {
                // Keep the terminal observations, then synchronize shaping with the new round.
                Agent.ResetRoundInput();
                opponentAgent.ResetRoundInput();
            }
        }
    }
}
