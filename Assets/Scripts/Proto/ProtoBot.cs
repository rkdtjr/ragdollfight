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

        [Tooltip("교전 진입 거리 · 펀치 유효 사거리 · 유지 거리 (골반 사이 수평 거리, m)")]
        public float fightRange = 1.45f, punchRange = 1.30f, keepDist = 0.90f;
        public float punchIntervalMin = 0.35f, punchIntervalMax = 0.6f, tapTime = 0.07f;
        [Tooltip("싸우는 중 상대 쪽으로 계속 미는 이동 크기 (0 = keepDist 밖일 때만 접근)")]
        public float pressMove = 0f;
        [Tooltip("싸우는 중 옆걸음 크기 (방향은 0.5~1.5초마다 무작위로 바뀜)")]
        public float strafeMove = 0f;
        [Tooltip("끌기 이동 크기")]
        public float dragMove = 1.0f;
        [Tooltip("내가 가장자리에서 이 거리 안이면 끌기 종료 / 들고 걷다 놓기. 끌기·두 번째 손 잡기 중 상대가 깨면 놓음, 이미 들었으면 계속")]
        public float dragStopEdge = 2.0f, releaseEdge = 0.65f, safeEdge = 0.45f;

        [Tooltip("상대 KO 후 잡기 시작 전 이만큼 스태미나가 찰 때까지 옆에서 대기")]
        public float grabMinStamina = 0.6f;
        public float dragMaxTime = 1.5f, releaseStamina = 0.12f;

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

        void Go(Mode m)
        {
            mode = m; modeTime = 0f;
            if (m == Mode.Grab) grabCommitted = false;
            if (m == Mode.Fight && nextPunch > 0.08f) nextPunch = 0.08f;
        }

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

            // 상대에게 잡혀 공중에 들렸을 때: 아래(상대 머리)를 조준해 펀치·킥 반격 + 몸부림
            if (opp.IsGripping(me) && !me.FeetGrounded)
            {
                Vector3 toHead = opp.Body[Part.Head].position - me.Body[Part.Hips].position;
                Vector2 aimHead = XZ(toHead);
                input.aim = aimHead.sqrMagnitude > 1e-4f ? aimHead : toOpp;
                input.pitch = -0.6f;
                float t = me.SimTime;
                input.move = new Vector2(Mathf.Cos(t * 7f), Mathf.Sin(t * 7f));
                nextPunch -= dt;
                if (nextPunch <= 0f)
                {
                    punchRight = !punchRight;
                    tapLeft = tapTime;
                    nextPunch = 0.28f;
                }
                if (tapLeft > 0f)
                {
                    tapLeft -= dt;
                    if (punchRight) input.handR = true; else input.handL = true;
                }
                input.kick = ((int)(t * 100f) % 45) < 6;
                return input;
            }

            switch (mode)
            {
                case Mode.Approach:
                    if (oppKO) { Go(Mode.Grab); break; }
                    input.move = toOpp;
                    if (dist < fightRange) Go(Mode.Fight);
                    break;

                case Mode.Fight:
                    if (oppKO) { Go(Mode.Grab); break; }
                    if (dist > fightRange + 0.35f) { Go(Mode.Approach); break; }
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
                    // 누운 상대: 최소 스태미나 확보 후 빠르게 다가가 양손으로 잡기
                    if (!oppKO) { Go(Mode.Fight); break; }
                    if (!grabCommitted && me.Stamina >= grabMinStamina) grabCommitted = true;
                    if (!grabCommitted && !gripping)
                    {
                        input.move = dist > 0.7f ? toOpp * 0.8f : Vector2.zero;
                        modeTime = 0f;
                        break;
                    }
                    input.move = dist > 0.42f ? toOpp * 0.9f : Vector2.zero;
                    input.pitch = -0.6f;
                    input.handR = true;
                    input.handL = true;
                    if (gripping) { Drags++; Go(Mode.Drag); }
                    else if (modeTime > 2f) Go(Mode.Fight);
                    break;

                case Mode.Drag:
                {
                    // 잡은 채로 가장 가까운 가장자리 쪽으로 전속력 끌기 (한 손만 잡았으면 아래로 뻗어 두 번째 손도 잡음)
                    if (!oppKO) { Go(Mode.Fight); break; }   // 상대가 깨면 놓고 다시 싸움
                    input.handR = true;
                    input.handL = true;
                    input.pitch = -0.5f;
                    if (!gripping) { Go(Mode.Grab); break; }
                    Vector2 outv = Outward(my);
                    input.move = outv * dragMove;
                    if (EdgeDist(my) < dragStopEdge || modeTime > dragMaxTime) { Lifts++; Go(Mode.Lift); }
                    break;
                }

                case Mode.Lift:
                    // 선 채로 두 손 + 만세. 한 손만 잡혔으면 바로 가까이 붙어 두 번째 손 잡고 들기
                    input.handR = input.handL = true;
                    if (!gripping) { Go(oppKO ? Mode.Grab : Mode.Fight); break; }
                    if (!me.FeetGrounded || me.HipTilt > 60f) { modeTime = 0f; break; }
                    if (me.GripCount < 2 && modeTime < 0.8f) { input.pitch = -0.65f; input.move = dist > 0.42f ? toOpp * 0.7f : Vector2.zero; break; }
                    input.raise = true;
                    if (me.GripCount == 2 && op.y > my.y + 0.35f) Go(Mode.Carry);   // 올라오는 중에 걷기 시작
                    else if (modeTime > 3f) Go(oppKO ? Mode.Drag : Mode.Fight);
                    break;

                case Mode.Carry:
                {
                    // 들고 바깥을 보며 가장자리까지 달려가 던지기
                    input.handR = input.handL = true;
                    input.raise = true;
                    if (!gripping) { Go(Mode.Retreat); break; }
                    Vector2 outv = Outward(my);
                    input.aim = outv;
                    input.move = outv * 1.0f;
                    // 최소 0.3초 가속 후 가장자리 도착 시 놓아 앞으로 날림 (스태미나 소진 직전·가장자리 바로 앞은 즉시 놓기)
                    bool readyThrow = (modeTime > 0.3f && EdgeDist(my) < releaseEdge) || EdgeDist(my) < safeEdge + 0.1f;
                    if (readyThrow || me.Stamina < releaseStamina || modeTime > 2.5f) { Releases++; Go(Mode.Release); }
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
