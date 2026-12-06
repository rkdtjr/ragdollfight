using System.Collections.Generic;
using System.Reflection;
using Unity.MLAgents;
using UnityEngine;
using RagdollFight.Proto;

namespace RagdollFight
{
    /// <summary>
    /// ProtoFighter 학습·평가용 원형 경기장.
    /// P1 = ProtoAgent (학습 또는 평가 모델), P2 = 봇 혼합(Fsm/Spam/Grab/Random) 또는 셀프플레이/고정 모델.
    /// </summary>
    public class ProtoTrainingArena : MonoBehaviour
    {
        public float arenaRadius = 3.5f;
        public bool rooftop;
        public const float RoofHX = 4.2f, RoofHZ = 3.5f;
        public const float RoofWallH = 0.35f, RoofWallT = 0.25f, RoofRailH = 1.0f;
        public float CurrentWallScale { get; private set; } = 1f;
        public float roundTime = 30f;
        public float suddenDeathTime = 12f;
        public float suddenDeathMinRadius = 1.2f;
        public float fallHeight = -1.5f;
        public float spawnDistance = 2.0f;

        public float winReward = 1f;
        public float mutualFallReward = -0.5f;

        public enum OppType { Fsm, Spam, Grab, Random }
        // 학습 상대 기본 비율: Fsm(ProtoBot) 40%, Spam(연타) 25%, Grab(잡기들기) 20%, Random 15%
        public static float[] OppWeights = { 0.40f, 0.25f, 0.20f, 0.15f };
        public static OppType? ForcedBot;
        public static Unity.InferenceEngine.ModelAsset OpponentModel;
        public static List<(string key, string val)> ProtoOverrides = new List<(string, string)>();

        [HideInInspector] public bool selfPlay;

        public Arena Arena { get; private set; }
        public ProtoAgent Agent { get; private set; }
        public ProtoFighter[] Fighters { get; } = new ProtoFighter[2];
        public Vector3 Center => transform.position;
        public float BaseRadius => rooftop ? RoofHX : arenaRadius;
        public float CurrentRadius => rooftop ? RoofHX : (Arena != null ? Arena.CurrentRadius : arenaRadius);

        public float EdgeDistance(Vector3 worldPos)
        {
            Vector3 p = worldPos - Center;
            if (rooftop) return Mathf.Min(RoofHX - Mathf.Abs(p.x), RoofHZ - Mathf.Abs(p.z));
            p.y = 0f;
            return CurrentRadius - p.magnitude;
        }

        public Vector3 OutwardDirection(Vector3 worldPos)
        {
            Vector3 p = worldPos - Center;
            if (rooftop)
            {
                if (RoofHX - Mathf.Abs(p.x) < RoofHZ - Mathf.Abs(p.z))
                    return new Vector3(p.x >= 0f ? 1f : -1f, 0f, 0f);
                return new Vector3(0f, 0f, p.z >= 0f ? 1f : -1f);
            }
            p.y = 0f;
            return p.sqrMagnitude > 1e-4f ? p.normalized : Vector3.forward;
        }

        /// <summary>가장 가까운 낮은 낙하 경계 방향·거리·벽 높이 (옥상: 벽 있으면 남/동/서 낮은 벽, 벽 없으면 4면 중 최근접)</summary>
        public Vector3 BestDropDirection(Vector3 worldPos, out float dropDist, out float wallHeight)
        {
            if (!rooftop)
            {
                dropDist = EdgeDistance(worldPos);
                wallHeight = 0f;
                return OutwardDirection(worldPos);
            }
            Vector3 p = worldPos - Center;
            float dS = RoofHZ + p.z;
            float dN = RoofHZ - p.z;
            float dE = RoofHX - p.x;
            float dW = RoofHX + p.x;
            float lowH = RoofWallH * CurrentWallScale;
            if (CurrentWallScale <= 0.01f)
            {
                wallHeight = 0f;
                if (dS <= dN && dS <= dE && dS <= dW) { dropDist = dS; return Vector3.back; }
                if (dN <= dE && dN <= dW) { dropDist = dN; return Vector3.forward; }
                if (dE <= dW) { dropDist = dE; return Vector3.right; }
                dropDist = dW; return Vector3.left;
            }
            wallHeight = lowH;
            if (dS <= dE && dS <= dW) { dropDist = dS; return Vector3.back; }
            if (dE <= dW) { dropDist = dE; return Vector3.right; }
            dropDist = dW; return Vector3.left;
        }
        public float RoundTime => roundTime;
        public float TimeLeft { get; private set; }

        readonly RingOutJudge judge = new RingOutJudge();
        ProtoAgent opponentAgent;
        OppType currentOpp;
        ProtoBot fsmBot;
        int botStep, botSeed;
        float randTimer;
        ProtoInput randInput;
        int episodes;
        float epGripTime, epLiftTime;
        readonly List<Transform> roofLowWalls = new List<Transform>();
        Transform roofRailRoot;

        void BuildRooftop()
        {
            const float HX = RoofHX, HZ = RoofHZ, wallH = RoofWallH, wallT = RoofWallT, railH = RoofRailH;
            var physMat = new PhysicsMaterial("Roof") { dynamicFriction = 0.6f, staticFriction = 0.6f };
            var sh = Shader.Find("Standard");
            Material Mat(Color c) { var m = sh != null ? new Material(sh) : null; if (m != null) m.color = c; return m; }
            var roofM = Mat(new Color(0.42f, 0.38f, 0.40f));
            var brickM = Mat(new Color(0.85f, 0.68f, 0.52f));
            var railM = Mat(new Color(0.6f, 0.62f, 0.65f));
            var root = new GameObject("Rooftop").transform;
            root.SetParent(transform, false);
            Transform Box(string n, Vector3 c, Vector3 size, Material m, Transform parent = null)
            {
                var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
                g.name = n; g.transform.SetParent(parent ?? root, false);
                g.transform.localPosition = c; g.transform.localScale = size;
                if (m != null) g.GetComponent<Renderer>().sharedMaterial = m;
                g.GetComponent<Collider>().sharedMaterial = physMat;
                return g.transform;
            }
            Box("Roof", new Vector3(0f, -1.6f, 0f), new Vector3(2f * HX, 3f, 2f * HZ), brickM);
            Box("RoofTop", new Vector3(0f, -0.05f, 0f), new Vector3(2f * HX - 0.02f, 0.1f, 2f * HZ - 0.02f), roofM);
            roofLowWalls.Clear();
            roofLowWalls.Add(Box("WallS", new Vector3(0f, wallH / 2f, -HZ + wallT / 2f), new Vector3(2f * HX, wallH, wallT), brickM));
            roofLowWalls.Add(Box("WallE", new Vector3(HX - wallT / 2f, wallH / 2f, 0f), new Vector3(wallT, wallH, 2f * HZ), brickM));
            roofLowWalls.Add(Box("WallW", new Vector3(-HX + wallT / 2f, wallH / 2f, 0f), new Vector3(wallT, wallH, 2f * HZ), brickM));
            roofRailRoot = new GameObject("RailRoot").transform;
            roofRailRoot.SetParent(root, false);
            for (float x = -HX + 0.1f; x <= HX; x += 1f) Box("Post", new Vector3(x, railH / 2f, HZ - 0.08f), new Vector3(0.08f, railH, 0.08f), railM, roofRailRoot);
            Box("RailTop", new Vector3(0f, railH, HZ - 0.08f), new Vector3(2f * HX, 0.07f, 0.07f), railM, roofRailRoot);
            Box("RailMid", new Vector3(0f, 0.55f, HZ - 0.08f), new Vector3(2f * HX, 0.06f, 0.06f), railM, roofRailRoot);
        }

        void ApplyWallScale(float ws)
        {
            CurrentWallScale = Mathf.Clamp01(ws);
            if (!rooftop) return;
            bool active = CurrentWallScale > 0.01f;
            float h = RoofWallH * CurrentWallScale;
            foreach (var w in roofLowWalls)
            {
                if (w == null) continue;
                w.gameObject.SetActive(active);
                if (active)
                {
                    var s = w.localScale; s.y = h; w.localScale = s;
                    var p = w.localPosition; p.y = h * 0.5f; w.localPosition = p;
                }
            }
            if (roofRailRoot != null)
            {
                roofRailRoot.gameObject.SetActive(active);
                if (active) roofRailRoot.localScale = new Vector3(1f, CurrentWallScale, 1f);
            }
        }

        public void Build(Unity.InferenceEngine.ModelAsset model = null, int seed = 0)
        {
            botSeed = seed * 997 + 17;
            if (rooftop) BuildRooftop();
            else Arena = Arena.Create(transform, arenaRadius);
            Agent = ProtoAgent.Create(transform, this, model, teamId: 0);
            Agent.shaping = ProtoTrainingManager.Shaping;
            Agent.goalObs = ProtoTrainingManager.GoalObs;
            Agent.pbrs = ProtoTrainingManager.Pbrs;

            if (OpponentModel != null)
            {
                opponentAgent = ProtoAgent.Create(transform, this, OpponentModel, teamId: 1);
                opponentAgent.shaping = false;
                opponentAgent.goalObs = ProtoTrainingManager.GoalObs;
                opponentAgent.pbrs = false;
            }
            else if (selfPlay)
            {
                opponentAgent = ProtoAgent.Create(transform, this, null, teamId: 1);
                opponentAgent.shaping = ProtoTrainingManager.Shaping;
                opponentAgent.goalObs = ProtoTrainingManager.GoalObs;
                opponentAgent.pbrs = ProtoTrainingManager.Pbrs;
            }

            mutualFallReward = ProtoTrainingManager.MutualFallReward;
            ResetRound();
        }

        public void ResetRound()
        {
            for (int i = 0; i < 2; i++)
            {
                if (Fighters[i] != null) Destroy(Fighters[i].gameObject);
                Fighters[i] = null;
            }

            float angle = Random.Range(0f, 360f);
            Vector3 axis = Quaternion.Euler(0f, angle, 0f) * Vector3.right;
            bool swap = Random.value < 0.5f;
            Color[] colors = { new Color(0.35f, 0.85f, 0.8f), new Color(0.98f, 0.6f, 0.25f) };

            for (int i = 0; i < 2; i++)
            {
                float side = (i == 0) == swap ? 1f : -1f;
                Vector3 pos = transform.position + axis * (side * spawnDistance) + Vector3.up * 0.02f;
                var rot = Quaternion.LookRotation(-axis * side, Vector3.up);
                var rd = Ragdoll.Create($"ProtoF{i + 1}", pos, rot, colors[i], transform, BodyShape.Chunky);
                var pf = rd.gameObject.AddComponent<ProtoFighter>();
                pf.ApplyBasePreset();
                foreach (var (k, v) in ProtoOverrides) pf.ApplyParam(k, v);
                pf.Init(rd);
                Fighters[i] = pf;
            }
            Fighters[0].Opponent = Fighters[1];
            Fighters[1].Opponent = Fighters[0];

            if (Arena != null) Arena.SetRadius(arenaRadius);
            if (rooftop)
            {
                float ws = ProtoTrainingManager.WallCurriculum
                    ? Academy.Instance.EnvironmentParameters.GetWithDefault("wall_scale", 1f)
                    : 1f;
                ApplyWallScale(ws);
            }
            TimeLeft = roundTime;
            judge.Reset();
            botStep = 0;
            randTimer = 0f;
            epGripTime = epLiftTime = 0f;

            Agent.Bind(Fighters[0], Fighters[1]);
            if (opponentAgent != null) opponentAgent.Bind(Fighters[1], Fighters[0]);
            else
            {
                currentOpp = ForcedBot ?? PickOpp();
                if (currentOpp == OppType.Fsm)
                {
                    fsmBot = new ProtoBot(Fighters[1], Fighters[0], Center, BaseRadius, ++botSeed);
                    if (rooftop)
                    {
                        fsmBot.edgeDistFn = p => { BestDropDirection(p, out float dd, out _); return dd; };
                        fsmBot.outwardFn = p => { var o = BestDropDirection(p, out _, out _); return new Vector2(o.x, o.z); };
                    }
                }
                else fsmBot = null;
            }
        }

        static OppType PickOpp()
        {
            float sum = 0f;
            foreach (var w in OppWeights) sum += w;
            float r = Random.value * sum;
            for (int k = 0; k < OppWeights.Length; k++)
            {
                r -= OppWeights[k];
                if (r <= 0f) return (OppType)k;
            }
            return OppType.Fsm;
        }

        ProtoInput TickBot(float dt)
        {
            botStep++;
            if (currentOpp == OppType.Fsm && fsmBot != null)
            {
                fsmBot.radius = CurrentRadius;
                return fsmBot.Tick(dt);
            }
            var me = Fighters[1];
            var opp = Fighters[0];
            Vector3 d = opp.Com() - me.Com(); d.y = 0f;
            float dist = d.magnitude;
            Vector2 toOpp = dist > 1e-4f ? new Vector2(d.x / dist, d.z / dist) : Vector2.up;

            if (currentOpp == OppType.Spam)
            {
                bool tap = dist < 1.0f && (botStep % 22) < 5;
                bool right = ((botStep / 22) % 2) == 0;
                return new ProtoInput
                {
                    move = dist > 0.65f ? toOpp : Vector2.zero,
                    aim = toOpp,
                    pitch = 0.2f,
                    handL = tap && !right,
                    handR = tap && right,
                };
            }
            if (currentOpp == OppType.Grab)
            {
                bool grip = me.IsGripping(opp);
                Vector3 outv = BestDropDirection(me.Com(), out float edgeDist, out _);
                Vector2 outDir = new Vector2(outv.x, outv.z);
                bool lift = grip && me.GripCount == 2 && me.FeetGrounded && me.HipTilt < 55f;
                bool release = lift && (edgeDist < 0.65f || me.Stamina < 0.12f);
                return new ProtoInput
                {
                    move = lift ? outDir : (dist > 0.45f ? toOpp : Vector2.zero),
                    aim = lift ? outDir : toOpp,
                    pitch = opp.State == BodyState.KO ? -0.55f : 0.05f,
                    handL = !release,
                    handR = !release,
                    raise = lift && !release,
                };
            }
            // Random
            randTimer -= dt;
            if (randTimer <= 0f)
            {
                randTimer = Random.Range(0.2f, 0.55f);
                float a = Random.Range(0f, 360f) * Mathf.Deg2Rad;
                randInput = new ProtoInput
                {
                    move = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (Random.value < 0.85f ? 1f : 0f),
                    aim = toOpp,
                    pitch = Random.Range(-0.4f, 0.35f),
                    handL = Random.value < 0.35f,
                    handR = Random.value < 0.35f,
                    raise = Random.value < 0.15f,
                };
            }
            return randInput;
        }

        bool IsOut(ProtoFighter f) => f == null || f.Body == null || f.Body[Part.Hips].position.y - transform.position.y < fallHeight;

        void FixedUpdate()
        {
            if (Agent == null || Fighters[0] == null || Fighters[1] == null) return;
            float dt = Time.fixedDeltaTime;

            Fighters[0].Input = Agent.CurrentInput;
            Fighters[1].Input = opponentAgent != null ? opponentAgent.CurrentInput : TickBot(dt);

            Fighters[0].Step(dt);
            Fighters[1].Step(dt);

            if (Fighters[0].IsGripping(Fighters[1])) epGripTime += dt;
            if (Fighters[0].IsLifting) epLiftTime += dt;

            TimeLeft -= dt;
            if (Arena != null) Arena.UpdateSuddenDeath(TimeLeft, suddenDeathTime, suddenDeathMinRadius);

            var outcome = judge.Update(IsOut(Fighters[0]), IsOut(Fighters[1]), dt);
            if (outcome == RingOutJudge.Outcome.None && (judge.Pending || TimeLeft > 0f)) return;

            int result;
            float reward;
            bool mutual = outcome == RingOutJudge.Outcome.MutualFall;
            bool ringOutWin = outcome == RingOutJudge.Outcome.P1Win;
            if (outcome == RingOutJudge.Outcome.P1Win || outcome == RingOutJudge.Outcome.P2Win)
            {
                result = ringOutWin ? 1 : -1;
                reward = result * winReward;
            }
            else if (mutual) { result = 0; reward = mutualFallReward; }
            else { result = 0; reward = 0f; }

            Agent.FinishPbrs();
            Agent.AddReward(reward);
            var stats = Academy.Instance.StatsRecorder;
            if (selfPlay && opponentAgent != null)
            {
                opponentAgent.FinishPbrs();
                opponentAgent.AddReward(mutual ? mutualFallReward : -result * winReward);
                stats.Add("Proto/SelfPlayMutualFall", mutual ? 1f : 0f);
                stats.Add("Proto/SelfPlayTimeout", outcome == RingOutJudge.Outcome.None ? 1f : 0f);
                stats.Add("Proto/SelfPlayGripTime", epGripTime);
                stats.Add("Proto/SelfPlayLiftTime", epLiftTime);
                stats.Add("Proto/SelfPlayOppKO", Fighters[1].KoCount);
                stats.Add("Proto/SelfPlayEpisodeLength", roundTime - TimeLeft);
            }
            else
            {
                stats.Add("Proto/Win", result > 0 ? 1f : 0f);
                stats.Add("Proto/Loss", result < 0 ? 1f : 0f);
                stats.Add("Proto/MutualFall", mutual ? 1f : 0f);
                stats.Add("Proto/Timeout", outcome == RingOutJudge.Outcome.None ? 1f : 0f);
                stats.Add("Proto/OppKO", Fighters[1].KoCount);
                stats.Add("Proto/SelfKO", Fighters[0].KoCount);
                stats.Add("Proto/Punches", Fighters[0].PunchCount);
                stats.Add("Proto/GripTime", epGripTime);
                stats.Add("Proto/LiftTime", epLiftTime);
                stats.Add("Proto/EpisodeLength", roundTime - TimeLeft);
                if (rooftop) stats.Add("Proto/WallScale", CurrentWallScale);
            }

            ProtoTrainingManager.ReportResult(result, ringOutWin, mutual, roundTime - TimeLeft, Fighters[1].KoCount);

            Agent.EndEpisode();
            if (opponentAgent != null) opponentAgent.EndEpisode();
            episodes++;
            ResetRound();
        }
    }
}
