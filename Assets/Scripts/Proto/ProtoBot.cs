using UnityEngine;

namespace RagdollFight.Proto
{
    /// <summary>
    /// 시연용 룰 봇. 게임패드 입력(ProtoInput)만 출력 (컨트롤러 내부 접근 없음).
    /// 흐름: 접근 → 펀치 교대 → 상대 KO 시 한 손 잡기 → 가장자리 쪽으로 끌기 → 선 채로 두 손 + 만세
    ///       (한 손으로 끌어올리는 동안 다른 손이 닿으면 잡힘) → 바깥을 보고 가장자리까지 걷기 → 놓기 → 중앙 쪽으로 물러나기.
    /// 발이 바닥에서 떨어져 있거나 골반이 60° 넘게 기울었으면 만세 없이 잡은 채 대기 (엎드린 채 들기 방지).
    /// 잡기 실패·손 풀림·상대 기상 시 펀치로 복귀. 점프 미사용.
    /// </summary>
    public class ProtoBot
    {
        public enum Mode { Approach, Fight, Grab, Drag, Lift, Carry, Release, Retreat }

        public ProtoFighter me, opp;
        public Vector3 center;
        public float radius;

        [Tooltip("펀치 거리 (골반 사이 수평 거리, m)")]
        public float punchRange = 0.95f, keepDist = 0.7f;
        public float punchIntervalMin = 0.35f, punchIntervalMax = 0.6f, tapTime = 0.07f;
        [Tooltip("싸우는 중 상대 쪽으로 계속 미는 이동 크기 (0 = keepDist 밖일 때만 접근)")]
        public float pressMove = 0f;
        [Tooltip("싸우는 중 옆걸음 크기 (방향은 0.5~1.5초마다 무작위로 바뀜)")]
        public float strafeMove = 0f;
        [Tooltip("끌기 이동 크기 (전속력 끌기는 넘어지기 쉬움, drag 테스트 참고)")]
        public float dragMove = 0.5f;
        [Tooltip("내가 가장자리에서 이 거리 안이면 끌기 종료 / 들고 걷다 놓기. 끌기·두 번째 손 잡기 중 상대가 깨면 놓음, 이미 들었으면 계속")]
        public float dragStopEdge = 2.0f, releaseEdge = 1.2f, safeEdge = 0.7f;

        [Tooltip("상대 KO 후 잡기 시작 전 이만큼 스태미나가 찰 때까지 옆에서 대기 (잡기 손별 소모만, 두 손 약 4초)")]
        public float grabMinStamina = 0.8f;
        public float dragMaxTime = 1.0f, releaseStamina = 0.12f;

        public Mode mode = Mode.Approach;
        public float modeTime;
        public int Drags, Lifts, Releases;

        readonly System.Random rng;
        float nextPunch, tapLeft, strafeT, strafeDir = 1f;
        bool punchRight;

        public ProtoBot(ProtoFighter me, ProtoFighter opp, Vector3 center, float radius, int seed)
        {
            this.me = me; this.opp = opp; this.center = center; this.radius = radius;
            rng = new System.Random(seed);
            nextPunch = Rand(punchIntervalMin, punchIntervalMax);
        }

        float Rand(float a, float b) => a + (float)rng.NextDouble() * (b - a);

        static Vector2 XZ(Vector3 v) { var r = new Vector2(v.x, v.z); return r.sqrMagnitude > 1e-6f ? r.normalized : Vector2.zero; }

        bool grabCommitted;

        void Go(Mode m) { mode = m; modeTime = 0f; if (m == Mode.Grab) grabCommitted = false; }

        /// <summary>내 위치에서 가장 가까운 가장자리까지 남은 거리</summary>
        /// <summary>경기장 모양이 원이 아닐 때: 가장자리까지 거리, 가장 가까운 가장자리 쪽 방향 (null = 원 center·radius)</summary>
        public System.Func<Vector3, float> edgeDistFn;
        public System.Func<Vector3, Vector2> outwardFn;

        float EdgeDist(Vector3 p) { if (edgeDistFn != null) return edgeDistFn(p); p -= center; p.y = 0f; return radius - p.magnitude; }

        Vector2 Outward(Vector3 p) => outwardFn != null ? outwardFn(p) : XZ(p - center);

        public ProtoInput Tick(float dt)
        {
            modeTime += dt;
            var input = new ProtoInput();
            if (me.State == BodyState.KO) { Go(Mode.Approach); return input; }

            Vector3 my = me.Com(), op = opp.Com();
            Vector3 d = op - my; d.y = 0f;
            float dist = d.magnitude;
            Vector2 toOpp = XZ(d);
            bool oppKO = opp.State == BodyState.KO;
            bool gripping = me.IsGripping(opp);
            input.aim = toOpp;

            switch (mode)
            {
                case Mode.Approach:
                    input.move = toOpp;
                    if (dist < punchRange) Go(Mode.Fight);
                    break;

                case Mode.Fight:
                    if (oppKO) { Go(Mode.Grab); break; }
                    if (dist > punchRange + 0.4f) { Go(Mode.Approach); break; }
                    input.move = dist > keepDist ? toOpp * 0.6f : toOpp * pressMove;
                    if (strafeMove > 0f)
                    {
                        strafeT -= dt;
                        if (strafeT <= 0f) { strafeT = Rand(0.5f, 1.5f); strafeDir = rng.NextDouble() < 0.5 ? -1f : 1f; }
                        input.move += new Vector2(-toOpp.y, toOpp.x) * strafeMove * strafeDir;
                    }
                    input.pitch = 0.2f;
                    nextPunch -= dt;
                    if (nextPunch <= 0f && dist < punchRange)
                    {
                        punchRight = !punchRight;
                        tapLeft = tapTime;
                        nextPunch = Rand(punchIntervalMin, punchIntervalMax);
                    }
                    if (tapLeft > 0f)
                    {
                        tapLeft -= dt;
                        if (punchRight) input.handR = true; else input.handL = true;
                    }
                    break;

                case Mode.Grab:
                    // 누운 상대: 스태미나가 찰 때까지 옆에서 대기 → 다가가며 아래로 손 뻗기 (오른손 유지)
                    if (!oppKO) { Go(Mode.Fight); break; }
                    // 한 번 손을 뻗기 시작하면 다시 대기하지 않음 (손 누름 = 펀치 소모로 기준 아래로 내려가 반복되는 것 방지)
                    if (!grabCommitted && me.Stamina >= grabMinStamina) grabCommitted = true;
                    if (!grabCommitted && !gripping)
                    {
                        input.move = dist > 0.8f ? toOpp * 0.6f : Vector2.zero;
                        modeTime = 0f;
                        break;
                    }
                    input.move = dist > 0.55f ? toOpp * 0.6f : Vector2.zero;
                    input.pitch = -0.3f;
                    input.handR = true;
                    if (gripping) { Drags++; Go(Mode.Drag); }
                    else if (modeTime > 2f) Go(Mode.Fight);
                    break;

                case Mode.Drag:
                {
                    // 한 손으로 끌기: 상대를 보면서 가장 가까운 가장자리 쪽으로 (뒷걸음·옆걸음)
                    if (!oppKO) { Go(Mode.Fight); break; }   // 상대가 깨면 놓고 다시 싸움
                    input.handR = true;
                    if (!gripping) { Go(Mode.Grab); break; }
                    Vector2 outv = Outward(my);
                    input.move = outv * dragMove;
                    if (EdgeDist(my) < dragStopEdge || modeTime > dragMaxTime) { Lifts++; Go(Mode.Lift); }
                    break;
                }

                case Mode.Lift:
                    // 선 채로 두 손 + 만세. 잡은 손이 상대를 끌어올리고, 올라온 상대에 다른 손이 닿으면 잡힘
                    input.handR = input.handL = true;
                    if (!gripping) { Go(oppKO ? Mode.Grab : Mode.Fight); break; }
                    // 발이 바닥을 딛고 있으면 숙인 채로도 만세 (누운 상대를 잡으면 숙일 수밖에 없음. 올라오는 동안 같이 일어섬)
                    if (!me.FeetGrounded || me.HipTilt > 60f) { modeTime = 0f; break; }
                    // 다른 손을 아래로 뻗어 먼저 잡기 (최대 1.5초). 한 손으로는 같은 체중 상대를 못 듦
                    if (me.GripCount < 2 && modeTime < 1.5f) { input.pitch = -0.3f; input.move = dist > 0.6f ? toOpp * 0.4f : Vector2.zero; break; }
                    input.raise = true;
                    if (me.GripCount == 2 && op.y > my.y + 0.4f) Go(Mode.Carry);   // 올라오는 중에 걷기 시작
                    else if (modeTime > 4f) Go(oppKO ? Mode.Drag : Mode.Fight);
                    break;

                case Mode.Carry:
                {
                    // 들고 바깥을 보며 가장자리까지
                    input.handR = input.handL = true;
                    input.raise = true;
                    if (!gripping) { Go(Mode.Retreat); break; }
                    Vector2 outv = Outward(my);
                    input.aim = outv;
                    input.move = outv * 0.6f;
                    // 가장자리 도착, 또는 스태미나가 바닥나기 직전 (강제로 풀리기 전에 걷는 중에 놓아야 앞으로 날아감)
                    if (EdgeDist(my) < releaseEdge || me.Stamina < releaseStamina || modeTime > 3f) { Releases++; Go(Mode.Release); }
                    break;
                }

                case Mode.Release:
                    // 손·만세 해제, 걷던 운동량대로 상대가 앞으로 떨어짐. 나는 바로 안쪽으로
                    input.aim = Outward(my);
                    input.move = -Outward(my);
                    if (modeTime > 0.3f) Go(Mode.Retreat);
                    break;

                case Mode.Retreat:
                    input.move = XZ(center - my);
                    if (modeTime > 0.8f) Go(Mode.Approach);
                    break;
            }

            // 공통: 내가 가장자리에 너무 붙으면 바깥쪽 이동 성분 제거
            if (EdgeDist(my) < safeEdge)
            {
                Vector2 outv = Outward(my);
                float o = Vector2.Dot(input.move, outv);
                if (o > 0f) input.move -= outv * o;
            }
            return input;
        }
    }
}
