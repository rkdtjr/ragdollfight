using System.Collections.Generic;
using UnityEngine;

namespace RagdollFight.Proto
{
    /// <summary>게임패드 수준 입력 (검증용)</summary>
    public struct ProtoInput
    {
        /// <summary>월드 xz 이동 방향, 크기 0~1</summary>
        public Vector2 move;
        /// <summary>월드 xz 조준 방향 (0 = 유지)</summary>
        public Vector2 aim;
        /// <summary>조준 상하 -1(아래) ~ 1(위)</summary>
        public float pitch;
        /// <summary>손 버튼. 누르는 순간 펀치, 펀치 후에도 유지하면 뻗은 채 잡기</summary>
        public bool handL, handR;
        /// <summary>만세 버튼: 누르고 있는 동안 양팔을 머리 위로. 잡고 있으면 그대로 들어 올림 (별도 들기 동작 없음)</summary>
        public bool raise;
    }

    /// <summary>피격 기록 (부위 무관). 이름은 머리 전용이던 시절 그대로</summary>
    public struct HeadHit
    {
        /// <summary>맞은 부위 질량 × 접촉 스텝 속도 변화 (N·s)</summary>
        public float impulse;
        /// <summary>맞은 부위 (Body.bodies 인덱스)</summary>
        public int part;
        public bool isHead;
        /// <summary>Collision.impulse 원값 (참고용)</summary>
        public float colImpulse;
        public float relSpeed, time;
        public string by;
        /// <summary>상대 팔(UpperArm/LowerArm)에 의한 접촉</summary>
        public bool byArm;
        public bool fromFighter;
        /// <summary>상대 주먹(LowerArm)이 타격 단계일 때의 접촉 = KO 피해 대상</summary>
        public bool byStrike;
        public bool enter;
    }

    /// <summary>Active = 자세 제어 동작(서 있든 넘어졌든 항상 서려고 함), KO = 자세 제어 정지(탈력)</summary>
    public enum BodyState { Active, KO }
    public enum HandPhase { Idle, Windup, Strike, Reach, Recover }

    /// <summary>
    /// 재설계 검증용 최소 컨트롤러.
    /// 물리 원칙: (1) 동작은 관절 drive 전용, 자기 몸 전체 추진 없음 (2) 외력은 지면 반력 대리 한정 (접지 시, 수평 ≤ μN, 반력은 지면에)
    /// (3) 직립 torque 상한 = N × 지지 폭 (무게중심 이탈 시 감쇠), yaw 상한 = μN × 발 반경.
    /// 게임 규칙: KO(머리 충격 누적) + 스태미나(잡기·팔 힘 한정, 균형에는 영향 없음).
    /// </summary>
    public class ProtoFighter : MonoBehaviour
    {
        [Header("지지·마찰")]
        public float mu = 0.8f;
        public float supportHalfWidth = 0.25f;
        public float yawRadius = 0.10f;
        public float maxSupportG = 2.0f;
        public float hoverSpring = 120f, hoverDamper = 14f;

        [Header("이동")]
        public float moveSpeed = 2.5f, moveAccel = 12f;
        public float turnSpeed = 8f;

        [Header("직립 (N·m 단위)")]
        public float uprightKp = 1500f, uprightKd = 200f;

        [Header("관절")]
        [Tooltip("관절 torque 상한 배율 (근력). 상한은 drive 배율과 무관한 고정값 → 빠르게 움직여도 막혔을 때 미는 힘은 근력 한도")]
        public float muscleCapScale = 1.0f;
        [Tooltip("펀치 준비·타격 구간에만 팔 근력 상한 배율 (Gang Beasts 'more force to the arms in the stage just before punch'). 뻗기·잡기·평상시는 1")]
        public float punchCapScale = 1.5f;
        public float legStrength = 1f;
        public float strideLength = 1.0f;
        public float crouchDepth = 0.3f, crouchChestBend = 45f;

        [Header("팔·펀치")]
        public float idleArmStrength = 0.3f;
        public float reachStrength = 3f;
        public float punchStrength = 6f;
        [Tooltip("타격 구간 감쇠 배율 (낮을수록 덜 감속)")]
        public float strikeDamperScale = 0.3f;
        public float windupTime = 0.10f, strikeTime = 0.15f, recoverTime = 0.15f;
        [Tooltip("준비 구간 팔꿈치 굽힘 (가속 거리 확보)")]
        public float windupElbowDeg = 140f;
        [Tooltip("준비 구간 위팔을 목표 방향보다 아래로 두는 각도 (팔꿈치가 상대 몸에 먼저 닿지 않게)")]
        public float windupDropDeg = 20f;
        [Tooltip("준비·타격 구간 상체 비틀기 (관절 drive)")]
        public float torsoTwistDeg = 20f;
        public float reach = 0.75f;
        public float aimPitchRangeDeg = 50f;
        public bool autoAim = true;
        [Tooltip("자동 조준 시 상대 부위 쪽 비중 (나머지는 입력 방향)")]
        public float autoAimWeight = 0.8f;
        public float autoAimConeDeg = 45f;
        public float targetRange = 1.3f;
        public float armLength = 0.73f;
        [Header("먼 목표 보정 (몸이 따라감)")]
        public bool enableReachAdjust = true;
        [Tooltip("먼 목표: 목표 표면이 팔 길이 × 0.9보다 멀면 이 거리에 걸쳐 0 → 1")]
        public float farRange = 0.3f;
        public float reachLeanDeg = 20f;
        [Tooltip("먼 목표: 준비·타격 구간 전진 목표 속도 (지면 마찰력으로만, 접지 시)")]
        public float lungeSpeed = 1.8f;
        [Tooltip("true = 머리 타격만 피해 (이전 방식, 비교용). false = 부위 무관 균일")]
        public bool damageHeadOnly = false;
        [Tooltip("만세 팔 방향: 수직에서 앞으로 기운 각 (도)")]
        public float raiseForwardDeg = 15f;
        [Tooltip("만세 중 팔 근력 상한 배율 (펀치의 punchCapScale과 같은 역할)")]
        public float liftCapScale = 1f;
        [Header("들기 보조 (두 사람 사이 힘, 반작용 포함). 놓거나 힘이 빠지면 보조가 끊겨 그대로 떨어짐")]
        public bool enableLiftAssist = true;
        [Tooltip("들기 힘 상한 (두 손 합계) = 내 체중 × 이 값. 손 하나면 절반")]
        public float liftMaxG = 1.5f;
        [Tooltip("목표: 잡은 대상이 내 발 중앙 기준 이 높이·앞 거리에 (m). 사람은 무게중심, 고정물은 잡은 점")]
        public float liftHeight = 2.0f, liftForward = 0.25f;
        [Tooltip("대상이 내 수직면 앞으로 이 거리보다 가까우면 뒤로 미는 성분 차단 (m)")]
        public float liftMinAhead = 0.15f;
        public float liftKp = 40f, liftKd = 10f;
        [Tooltip("드는 동안 추가 스태미나 소모 (/s)")]
        public float liftStaminaDrain = 0.1f;


        [Header("잡기")]
        public float grabRadius = 0.12f;
        public float grabMaxRelSpeed = 2.0f;
        [Tooltip("잡기 유지 시 손끝에서 이 거리 안의 상대 몸 최근접점으로 팔을 끌어당김 (Gang Beasts 'attraction distances')")]
        public float grabAttractDist = 0.35f;
        public float gripBreakForce = 1500f;

        [Header("스태미나 (잡기·팔 힘 한정)")]
        public float staminaDrainPerHand = 0.125f;
        public float punchStaminaCost = 0.04f;
        public float staminaRegen = 0.35f;
        public float staminaRegenDelay = 0.5f;
        public float regrabThreshold = 0.3f;
        public float exhaustedArmScale = 0.5f;

        [Header("KO")]
        [Tooltip("머리 충격 = 머리 질량 × 한 스텝 속도 변화 (N·s). Collision.impulse는 speculative contact에서 0으로 나와 쓰지 않음")]
        public float koImpulseMin = 0.4f;
        public float koImpulseScale = 4.5f;
        public float concussionDecay = 0.15f;
        public float koBaseTime = 2.0f, koPerCount = 1.0f, koMaxTime = 6.0f;
        public float protectTime = 3.0f;
        public float limpStrength = 0.05f;

        [Header("자세 제어 (KO 전에는 항상 서려고 함, 모드 전환 없음)")]
        [Tooltip("발 지지력이 기울기에 따라 줄어드는 구간 (도). 다리는 기울수록 수직으로 못 밈")]
        public float supportFadeStartDeg = 25f, supportFadeEndDeg = 60f;
        [Tooltip("발끝 아래 이 거리 안에 바닥이 있어야 발 접지")]
        public float footContactDist = 0.12f;
        [Tooltip("발 외 부위(손·무릎·엉덩이·몸통)로 바닥을 밀 때 수직 지지력 상한 (g 배수)")]
        public float limbSupportG = 1.5f;
        [Tooltip("발 외 부위 지지 영역 반폭 하한·상한 (m)")]
        public float limbSupportMin = 0.15f, limbSupportMax = 0.5f;
        [Tooltip("짚고 일어날 때 직립 torque 상한 = 지지력 × 이 값 (m)")]
        public float getUpLever = 0.4f;
        [Tooltip("힘 방향 기울이기: 지면 수평력/지지력 비율만큼 목표 자세를 기울임 (1 = 물리적으로 회전 없이 버티는 기울기)")]
        public float leanGain = 1f;
        public float maxLeanTan = 0.6f;
        [Tooltip("외력 추정 저역 통과 시간 상수 (s)")]
        public float leanTau = 0.15f;
        [Tooltip("false = 발 외 부위로 바닥 밀기 없음 (비교용, 넘어지면 누운 채)")]
        public bool enableGroundPush = true;
        [Tooltip("통계 전용 (동작에 영향 없음): 기울기 이 값 이상 지속 시 '넘어져 있음'으로 집계")]
        public float statDownTiltDeg = 60f, statDownConfirm = 0.3f;
        public bool FeetGrounded { get; private set; }
        /// <summary>발 외 부위 중 바닥에 닿은 것이 있음</summary>
        public bool LimbsOnGround { get; private set; }
        /// <summary>통계 전용: 넘어져 있음 (동작에 영향 없음)</summary>
        public bool IsDown { get; private set; }
        public Vector3 LeanTan { get; private set; }
        public Vector3 ExternalForce { get; private set; }
        /// <summary>0 = 발로 섬, 1 = 짚고 일어남 (기울기에 따른 연속 비중)</summary>
        public float GetUpWeight { get; private set; }
        public float SupportHalfWidthNow { get; private set; }

        public Ragdoll Body { get; private set; }
        public ProtoFighter Opponent;
        public ProtoInput Input;

        public BodyState State { get; private set; } = BodyState.Active;
        public float Stamina { get; private set; } = 1f;
        public bool Exhausted { get; private set; }
        public float Concussion { get; private set; }
        public float SupportN { get; private set; }
        public bool Grounded { get; private set; }
        /// <summary>직전 스텝 직립 torque 요구량 / 상한 (1 이상 = 포화)</summary>
        public float TiltSaturation { get; private set; }
        public float SimTime;
        public int KoCount, FallCount, GetUpCount, PunchCount, CleanHitsTaken, ForcedReleases;
        public float LastKoDuration, LastGetUpDuration;
        public float TimeDown, TimeKO;
        public readonly List<HeadHit> HeadHits = new List<HeadHit>();
        /// <summary>넘어짐 원인: 직전 구간 내 S = 상대 타격 피격, C = 상대 몸 접촉, P = 자기 펀치, 없음 = "-"</summary>
        public readonly Dictionary<string, int> FallCauses = new Dictionary<string, int>();
        public float fallCauseWindow = 1.0f;
        float lastStruckTime = -99f, lastBodyContactTime = -99f, lastOwnPunchTime = -99f;

        Vector3 facing = Vector3.forward;
        float punchLeanDeg;
        Vector3 lungeVel, lungeVelPrev;
        readonly Vector3[] partVelPrev = new Vector3[Ragdoll.PartCount];
        readonly Vector3[] partDvPrev = new Vector3[Ragdoll.PartCount];
        readonly bool[] contactPending = new bool[Ragdoll.PartCount];
        readonly HeadHit[] pendingHits = new HeadHit[Ragdoll.PartCount];
        float walkPhase, stateTimer, fallTimer, downTimer, hitCooldown, protectTimer, regenTimer;
        readonly float[] partGroundTime = { -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f };
        Vector3 fHPrev, vComPrev, fExtFilt;
        readonly Hand[] hands = new Hand[2];

        class Hand
        {
            public Part upper, lower;
            public bool left, prev;
            public HandPhase phase;
            public float t;
            public FixedJoint grip;
            public Rigidbody gripTarget;
            /// <summary>잡은 순간 손끝 월드 위치 (고정물 잡기의 기준점)</summary>
            public Vector3 gripPoint;
            /// <summary>펀치 시작 시 고정한 목표 부위 (없으면 입력 방향)</summary>
            public Rigidbody target;
            /// <summary>먼 목표 정도 0~1 (펀치 시작 시 고정)</summary>
            public float far;
        }

        public HandPhase PhaseL => hands[0].phase;
        public string DebugHand(bool left)
        {
            var h = hands[left ? 0 : 1];
            string tn = h.target == null ? "none" : h.target.name;
            return $"{h.phase} tgt={tn} far={h.far:F2}";
        }
        public HandPhase PhaseR => hands[1].phase;
        public int GripCount => (hands[0].grip != null ? 1 : 0) + (hands[1].grip != null ? 1 : 0);
        public bool IsGripping(ProtoFighter f)
        {
            foreach (var h in hands)
                if (h.grip != null && h.gripTarget != null && f.Body.Owns(h.gripTarget)) return true;
            return false;
        }

        // 관절 torque 상한 (N·m): 사람 근력 수준 (어깨 ~100, 팔꿈치 ~70, 허리 ~250, 고관절 ~250, 무릎 ~200)
        static readonly float[] MuscleCap =
        {
            0f, 300f, 60f,
            120f, 80f, 120f, 80f,
            300f, 220f, 300f, 220f,
        };

        // Ragdoll.Build의 관절 기본 (spring, damper)
        static readonly Vector2[] BaseDrive =
        {
            new Vector2(0f, 0f),        // Hips
            new Vector2(1000f, 80f),    // Chest
            new Vector2(300f, 20f),     // Head
            new Vector2(300f, 20f),     // UpperArmL
            new Vector2(150f, 10f),     // LowerArmL
            new Vector2(300f, 20f),     // UpperArmR
            new Vector2(150f, 10f),     // LowerArmR
            new Vector2(600f, 40f),     // UpperLegL
            new Vector2(400f, 25f),     // LowerLegL
            new Vector2(600f, 40f),     // UpperLegR
            new Vector2(400f, 25f),     // LowerLegR
        };

        public void Init(Ragdoll ragdoll)
        {
            Body = ragdoll;
            facing = Flat(transform.forward);
            foreach (var rb in Body.bodies)
            {
                var pp = rb.gameObject.AddComponent<ProtoPart>();
                pp.owner = this;
                pp.isHead = rb == Body[Part.Head];
                pp.partIndex = System.Array.IndexOf(Body.bodies, rb);
            }
            hands[0] = new Hand { upper = Part.UpperArmL, lower = Part.LowerArmL, left = true };
            hands[1] = new Hand { upper = Part.UpperArmR, lower = Part.LowerArmR, left = false };
        }

        static Vector3 Flat3(Vector3 v) => new Vector3(v.x, 0f, v.z);

        public Vector3 Com()
        {
            Vector3 s = Vector3.zero;
            foreach (var rb in Body.bodies) s += rb.worldCenterOfMass * rb.mass;
            return s / Body.TotalMass;
        }

        public Vector3 ComVelocity()
        {
            Vector3 s = Vector3.zero;
            foreach (var rb in Body.bodies) s += rb.linearVelocity * rb.mass;
            return s / Body.TotalMass;
        }

        public Vector3 FeetCenter()
        {
            Vector3 l = Body[Part.LowerLegL].position - Body[Part.LowerLegL].transform.up * 0.19f;
            Vector3 r = Body[Part.LowerLegR].position - Body[Part.LowerLegR].transform.up * 0.19f;
            return (l + r) * 0.5f;
        }

        public Vector3 FistTip(bool left) => Body[left ? Part.LowerArmL : Part.LowerArmR].transform.TransformPoint(0f, -1f, 0f);

        public float Tilt => Vector3.Angle(Body[Part.Chest].transform.up, Vector3.up);
        public float HipTilt => Vector3.Angle(Body[Part.Hips].transform.up, Vector3.up);

        public void ForceKO() => EnterKO();

        // ───────────────────────── 메인 스텝 ─────────────────────────

        public void Step(float dt)
        {
            SimTime += dt;
            ResolveContacts(true);
            if (hitCooldown > 0f) hitCooldown -= dt;
            if (protectTimer > 0f) protectTimer -= dt;
            Concussion = Mathf.Max(0f, Concussion - concussionDecay * dt);

            UpdateBodyState(dt);
            bool ko = State == BodyState.KO;
            float muscle = ko ? limpStrength : 1f;
            capScaleNow = muscle;
            bool control = !ko;

            var hips = Body[Part.Hips];
            float g = -Physics.gravity.y;
            float M = Body.TotalMass;
            Vector3 vCom = ComVelocity();
            Vector3 com = Com();
            if (dt > 0f && SimTime > dt)
            {
                // 순간 충격(펀치·부딪힘)은 제외: 지면 마찰로 버틸 수 있는 크기까지만 (지속적으로 미는·당기는 힘만 기울기에 반영)
                Vector3 fExt = Vector3.ClampMagnitude(Flat3((vCom - vComPrev) / dt) * M - fHPrev, mu * M * (-Physics.gravity.y));
                fExtFilt = Vector3.Lerp(fExtFilt, fExt, Mathf.Clamp01(dt / leanTau));
            }
            vComPrev = vCom;
            ExternalForce = fExtFilt;

            // ── 접촉 → 지지 영역 (발 + 바닥에 닿은 다른 부위). 서기와 일어나기를 같은 규칙으로 ──
            bool footL = FootNearGround(Part.LowerLegL), footR = FootNearGround(Part.LowerLegR);
            FeetGrounded = footL || footR;
            supportPts.Clear();
            if (footL) supportPts.Add(FootPoint(Part.LowerLegL));
            if (footR) supportPts.Add(FootPoint(Part.LowerLegR));
            int feetN = supportPts.Count;
            LimbsOnGround = false;
            if (enableGroundPush)
                foreach (var part in LimbParts)
                    if (SimTime - partGroundTime[(int)part] <= 0.03f)
                    {
                        LimbsOnGround = true;
                        supportPts.Add(part == Part.LowerArmL || part == Part.LowerArmR ? FistTip(part == Part.LowerArmL) : Body[part].position);
                    }

            bool hipRay = Physics.Raycast(hips.position, Vector3.down, out var hit, Body.RestHipHeight + 0.35f,
                ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore);
            float hipH = hipRay ? hit.distance : Body.RestHipHeight + 0.35f;
            // 발 지지력: 기울수록 다리가 수직으로 못 밈. 발 외 부위: 손·무릎으로 미는 만큼 (상한 낮음)
            // 기울기는 골반 기준 (가슴은 웅크림·펀치 숙임으로 의도적으로 기울어지므로)
            float hipTilt = HipTilt;
            float feetFactor = feetN > 0 ? 1f - Mathf.InverseLerp(supportFadeStartDeg, supportFadeEndDeg, hipTilt) : 0f;
            // 기울수록 발 대신 손·무릎·몸통으로 바닥을 짚고 미는 비중이 커짐 (발 지지 감소와 대칭, 모드 전환 없음)
            GetUpWeight = ko || !(FeetGrounded || LimbsOnGround) ? 0f : Mathf.InverseLerp(supportFadeStartDeg, supportFadeEndDeg, hipTilt);
            float capG = ko ? 0f : Mathf.Max(maxSupportG * feetFactor, limbSupportG * GetUpWeight);
            Grounded = hipRay && capG > 0f;

            // 자세: 낮을수록 웅크림 (일어날 때 다리를 몸 아래로), 입력 웅크리기는 발 접지 시
            float lowness = Mathf.InverseLerp(Body.RestHipHeight - 0.15f, 0.35f, hipH);
            // 짚고 일어나는 비중만큼 웅크림 (다리를 몸 아래로)
            float crouchIn = control && FeetGrounded ? Mathf.Clamp01(-Input.pitch) : 0f;
            float down = Mathf.Max(crouchIn, Mathf.Max(lowness, GetUpWeight));
            // 상체 숙임은 입력 웅크리기만. 일어날 때는 다리만 접고 상체는 세워 무게중심을 발 위에

            Vector3 aimWorld = new Vector3(Input.aim.x, 0f, Input.aim.y);
            Vector3 moveWorld = control ? Vector3.ClampMagnitude(new Vector3(Input.move.x, 0f, Input.move.y), 1f) : Vector3.zero;
            Vector3 lookDir = aimWorld.sqrMagnitude > 0.01f ? aimWorld : moveWorld;
            if (control && lookDir.sqrMagnitude > 0.01f) facing = Vector3.RotateTowards(facing, lookDir.normalized, turnSpeed * dt, 0f);
            facing = Flat(facing);

            SupportN = 0f;
            TiltSaturation = 0f;
            Vector3 fH = Vector3.zero;
            if (Grounded)
            {
                // 원칙 2: 수직 지지력 (지면 반력 대리), 상한 = 접촉 부위에 따라
                float targetH = Body.RestHipHeight - crouchDepth * down;
                float acc = g + hoverSpring * (targetH - hipH) - hoverDamper * vCom.y;
                acc = Mathf.Clamp(acc, 0f, capG * g);
                // 들고 있는 상대의 무게(들기 반작용의 아래 성분)는 다리가 추가로 받침
                SupportN = acc * M + liftLoadPrev * Mathf.Max(feetFactor, GetUpWeight);
                Vector3 fUp = Vector3.up * SupportN;
                hips.AddForce(fUp, ForceMode.Force);
                ApplyToGround(hit, -fUp);

                // 원칙 2: 수평 지면력 (발로만), |F| ≤ μN
                if (feetN > 0)
                {
                    Vector3 vH = new Vector3(vCom.x, 0f, vCom.z);
                    fH = (moveWorld * moveSpeed + (control ? lungeVelPrev : Vector3.zero) - vH) * (moveAccel * M);
                    fH = Vector3.ClampMagnitude(fH, mu * SupportN * feetFactor);
                    hips.AddForce(fH, ForceMode.Force);
                    ApplyToGround(hit, -fH);
                }

                // 힘 방향 기울이기: 외력(상대가 밀고 당김) F_ext를 버티는 동안 반대쪽으로 tanθ = |F_ext|/N 만큼 기울임
                // 외력 추정 = M·a_com − (지난 스텝 지면 수평력). 걷기 가속처럼 내가 낸 힘은 제외됨
                Vector3 leanTan = Vector3.ClampMagnitude(-fExtFilt / Mathf.Max(SupportN, 1f) * (leanGain * feetFactor), maxLeanTan);
                LeanTan = leanTan;
                Vector3 upTarget = (Vector3.up + leanTan).normalized;

                // 원칙 3: 직립·회전 torque. 상한 = 지지력 × 지지 영역 반폭, 무게중심이 (기운 자세 기준) 지지 영역을 벗어나면 감쇠
                Quaternion target = Quaternion.LookRotation(Vector3.ProjectOnPlane(facing, upTarget), upTarget);
                Quaternion delta = target * Quaternion.Inverse(hips.rotation);
                if (delta.w < 0f) { delta.x = -delta.x; delta.y = -delta.y; delta.z = -delta.z; delta.w = -delta.w; }
                delta.ToAngleAxis(out float angDeg, out Vector3 axis);
                Vector3 tau = -hips.angularVelocity * uprightKd;
                if (angDeg > 0.01f && !float.IsNaN(axis.x) && !float.IsInfinity(axis.x))
                    tau += axis.normalized * (angDeg * Mathf.Deg2Rad * uprightKp);
                Vector3 tauYaw = Vector3.Project(tau, Vector3.up);
                Vector3 tauTilt = tau - tauYaw;

                Vector3 center = Vector3.zero;
                foreach (var pt in supportPts) center += pt;
                center /= Mathf.Max(1, supportPts.Count);
                float half = 0f;
                for (int i = 0; i < supportPts.Count; i++)
                    for (int k = i + 1; k < supportPts.Count; k++)
                    {
                        Vector3 dd = supportPts[i] - supportPts[k]; dd.y = 0f;
                        half = Mathf.Max(half, dd.magnitude * 0.5f);
                    }
                float sEff = LimbsOnGround ? Mathf.Clamp(half, limbSupportMin, limbSupportMax) : supportHalfWidth;
                if (feetN > 0) sEff = Mathf.Max(sEff, supportHalfWidth);
                SupportHalfWidthNow = sEff;
                float comH = Mathf.Max(0.1f, com.y - (hips.position.y - hipH));
                Vector3 off = com - center - leanTan * comH;
                off.y = 0f;
                float fade = Mathf.Clamp01(1f - (off.magnitude - sEff) / sEff);
                // 무게중심이 발 지지 영역을 벗어난 만큼 짚기·디딤(손·무릎·한 발 내딛기)의 지렛대로 넘어감 (getUpLever 대리)
                float pushW = Mathf.Max(GetUpWeight, 1f - fade);
                float tiltCap = SupportN * Mathf.Max(sEff * fade, getUpLever * pushW);
                float yawCap = mu * SupportN * yawRadius;
                TiltSaturation = tiltCap > 1e-3f ? tauTilt.magnitude / tiltCap : 99f;
                tauTilt = Vector3.ClampMagnitude(tauTilt, tiltCap);
                tauYaw = Vector3.ClampMagnitude(tauYaw, yawCap);
                hips.AddTorque(tauTilt + tauYaw, ForceMode.Force);
            }
            fHPrev = fH;

            // ── 원칙 1: 이하 전부 관절 drive ──
            Vector3 vHc = new Vector3(vCom.x, 0f, vCom.z);
            float speed = vHc.magnitude;
            float speed01 = Mathf.Clamp01(speed / moveSpeed);
            walkPhase = (walkPhase + dt * speed * Mathf.PI * 2f / strideLength) % (Mathf.PI * 2f);
            float swing = Mathf.Sin(walkPhase), lift = Mathf.Cos(walkPhase);
            float ls = legStrength * muscle;
            if (Grounded || LimbsOnGround)
            {
                float amp = control ? 45f * speed01 : 0f;
                float thigh = -60f * down, knee = 100f * down;
                Drive(Part.UpperLegL, Quaternion.Euler(thigh - amp * swing, 0f, 0f), ls);
                Drive(Part.LowerLegL, Quaternion.Euler(knee + amp * 1.3f * Mathf.Max(0f, lift), 0f, 0f), ls);
                Drive(Part.UpperLegR, Quaternion.Euler(thigh + amp * swing, 0f, 0f), ls);
                Drive(Part.LowerLegR, Quaternion.Euler(knee + amp * 1.3f * Mathf.Max(0f, -lift), 0f, 0f), ls);
            }
            else
            {
                Drive(Part.UpperLegL, Quaternion.Euler(-30f, 0f, 0f), ls);
                Drive(Part.LowerLegL, Quaternion.Euler(60f, 0f, 0f), ls);
                Drive(Part.UpperLegR, Quaternion.Euler(-30f, 0f, 0f), ls);
                Drive(Part.LowerLegR, Quaternion.Euler(60f, 0f, 0f), ls);
            }

            UpdateStamina(dt);
            float twist = 0f;
            punchLeanDeg = 0f;
            lungeVel = Vector3.zero;
            capScaleNow = muscle * (Exhausted ? exhaustedArmScale : 1f);
            raiseNow = control && Input.raise;
            if (raiseNow) capScaleNow *= liftCapScale;
            twist += UpdateHand(hands[0], control && Input.handL, dt, muscle);
            twist += UpdateHand(hands[1], control && Input.handR, dt, muscle);
            capScaleNow = muscle;
            UpdateLift(dt, control);
            lungeVelPrev = Vector3.ClampMagnitude(lungeVel, lungeSpeed);
            float lean = Mathf.Clamp(punchLeanDeg, 0f, reachLeanDeg);
            float twistCap = torsoTwistDeg;
            Drive(Part.Chest, Quaternion.Euler(crouchChestBend * crouchIn + lean, Mathf.Clamp(twist, -twistCap, twistCap), 0f), muscle);
            Drive(Part.Head, Quaternion.identity, muscle);
        }

        // ───────────────────────── 들기 (Gang Beasts식 보조 힘, 운동량 보존) ─────────────────────────

        bool liftingPrev;
        float liftLoadPrev;
        public bool IsLifting { get; private set; }

        /// <summary>
        /// 만세 = 팔을 머리 위로 + 잡고 있는 손마다 "나 ↔ 잡은 대상" 사이에 서로 당기는 힘 한 쌍 (대상 +F, 나 −F).
        /// 목표: 잡은 대상(사람·물체는 무게중심, 고정물은 잡은 점)이 내 발 중앙 기준 앞쪽 위 (liftForward, liftHeight)에 오도록 상대 위치를 맞춤.
        ///   빈손 = 힘 없음 (만세·도발), 움직이는 대상 = 대상이 올라감 (들기), 고정물(벽·난간) = 내가 올라감 (매달리기·벽타기).
        /// 힘 = 환산 질량 μ = m·M/(m+M) × 목표 상대 가속도 (+ 받침 없는 쪽 중력 보상), 손 하나당 상한 liftMaxG × 내 체중 / 2.
        /// 상대 위치가 내 몸 뒤쪽(수직면 뒤)으로 넘어가려는 성분은 밀지 않음 (등에 걸쳐 넘어가기 방지).
        /// 손을 놓거나 스태미나가 바닥나면 보조가 끊겨 남은 운동량대로 떨어짐 (던지기 힘 없음).
        /// </summary>
        void UpdateLift(float dt, bool control)
        {
            liftLoadPrev = 0f;
            IsLifting = false;
            if (!enableLiftAssist || !control || !raiseNow || Exhausted) return;
            float g = -Physics.gravity.y;
            float M = Body.TotalMass;
            Vector3 feet = FeetCenter();
            Vector3 target = feet + Vector3.up * liftHeight + facing * liftForward;
            Vector3 meVel = ComVelocity();
            bool meFree = !FeetGrounded && !LimbsOnGround;
            Vector3 Fme = Vector3.zero;
            foreach (var h in hands)
            {
                if (h.grip == null) continue;
                // 잡은 대상: 선수(몸 전체), 일반 강체, 고정물(질량 무한대)
                ProtoFighter other = null;
                if (h.gripTarget != null)
                {
                    other = h.gripTarget.GetComponentInParent<ProtoFighter>();
                    if (other == this) continue;
                }
                float mO; Vector3 objPos, objVel; bool objFree;
                if (other != null) { mO = other.Body.TotalMass; objPos = other.Com(); objVel = other.ComVelocity(); objFree = !other.FeetGrounded && !other.LimbsOnGround; }
                else if (h.gripTarget != null) { mO = h.gripTarget.mass; objPos = h.gripTarget.worldCenterOfMass; objVel = h.gripTarget.linearVelocity; objFree = true; }
                else { mO = float.PositiveInfinity; objPos = h.gripPoint; objVel = Vector3.zero; objFree = false; }
                float mu = float.IsPositiveInfinity(mO) ? M : M * mO / (M + mO);

                Vector3 r = objPos - feet;
                Vector3 aRel = (target - r - feet) * liftKp - (objVel - meVel) * liftKd;
                // 상대 가속도에 중력 차이 보상: 대상이 받침 없이 떠 있으면 +g 필요, 내가 떠 있으면 −g
                aRel += Vector3.up * g * ((objFree ? 1f : 0f) - (meFree ? 1f : 0f));
                Vector3 F = aRel * mu;
                // 등 뒤로 넘기는 성분 차단: 대상이 내 수직면 근처·뒤쪽이면 뒤(−facing) 방향 힘 제거
                float ahead = Vector3.Dot(new Vector3(r.x, 0f, r.z), facing);
                float back = Vector3.Dot(F, facing);
                if (back < 0f && ahead < liftMinAhead) F -= facing * back;
                F = Vector3.ClampMagnitude(F, liftMaxG * M * g * 0.5f);

                if (other != null) foreach (var rb in other.Body.bodies) rb.AddForce(F * (rb.mass / mO), ForceMode.Force);
                else if (h.gripTarget != null) h.gripTarget.AddForce(F, ForceMode.Force);
                Fme -= F;
                IsLifting = true;
            }
            if (!IsLifting) return;
            foreach (var rb in Body.bodies) rb.AddForce(Fme * (rb.mass / M), ForceMode.Force);
            // 나를 아래로 누르는 성분은 다리가 받침 (다음 스텝 지지력에 더함)
            liftLoadPrev = FeetGrounded ? Mathf.Max(0f, -Fme.y) : 0f;
            Stamina = Mathf.Max(0f, Stamina - liftStaminaDrain * dt);
            regenTimer = staminaRegenDelay;
        }

        // ───────────────────────── 몸 상태 (넘어짐·KO·기립) ─────────────────────────

        void UpdateBodyState(float dt)
        {
            stateTimer += dt;
            if (State == BodyState.KO)
            {
                TimeKO += dt;
                if (stateTimer >= LastKoDuration) { SetState(BodyState.Active); protectTimer = protectTime; }
            }
            // 통계 전용 (동작에 영향 없음): 넘어져 있음 / 다시 섬
            if (!IsDown)
            {
                downTimer = Tilt > statDownTiltDeg ? downTimer + dt : 0f;
                if (downTimer >= statDownConfirm && State != BodyState.KO) { IsDown = true; FallCount++; RecordFallCause(); fallTimer = 0f; }
            }
            else
            {
                TimeDown += dt;
                fallTimer += dt;
                if (Tilt < 30f && FeetGrounded && Body[Part.Hips].position.y - GroundY() > 0.6f)
                {
                    IsDown = false; downTimer = 0f;
                    if (State != BodyState.KO) { GetUpCount++; LastGetUpDuration = fallTimer; }
                }
            }
        }

        // 발(종아리)은 발 접지 raycast로 따로 판정. 무릎 꿇기는 발끝 근접으로 포함됨
        static readonly Part[] LimbParts = { Part.Hips, Part.Chest, Part.LowerArmL, Part.LowerArmR, Part.UpperArmL, Part.UpperArmR, Part.UpperLegL, Part.UpperLegR };
        readonly List<Vector3> supportPts = new List<Vector3>();

        public Vector3 FootPointPublic(bool left) => FootPoint(left ? Part.LowerLegL : Part.LowerLegR);
        Vector3 FootPoint(Part lowerLeg) => Body[lowerLeg].position - Body[lowerLeg].transform.up * 0.19f;

        bool FootNearGround(Part lowerLeg)
        {
            var t = Body[lowerLeg].transform;
            Vector3 foot = Body[lowerLeg].position - t.up * 0.19f;
            return Physics.Raycast(foot + Vector3.up * 0.05f, Vector3.down, footContactDist + 0.05f,
                ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore);
        }

        /// <summary>ProtoPart가 환경(다른 선수 아님)과의 접촉을 알림</summary>
        public void ReportGroundContact(int partIndex)
        {
            if (partIndex >= 0 && partIndex < partGroundTime.Length) partGroundTime[partIndex] = SimTime;
        }

        float GroundY()
        {
            var hips = Body[Part.Hips];
            return Physics.Raycast(hips.position, Vector3.down, out var h, 3f, ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore)
                ? h.point.y : hips.position.y - Body.RestHipHeight;
        }

        void SetState(BodyState s)
        {
            State = s;
            stateTimer = 0f;
            fallTimer = 0f;
        }

        void EnterKO()
        {
            LastKoDuration = Mathf.Min(koBaseTime + koPerCount * KoCount, koMaxTime);
            KoCount++;
            Concussion = 0f;
            ReleaseAll();
            SetState(BodyState.KO);
        }

        /// <summary>머리 피격. 일정 속도·충격량 이상만 피해 (지속적인 맞닿음은 제외). 깨어난 직후 피해 감소</summary>
        public void TakeHeadHit(float impulse)
        {
            if (State == BodyState.KO || hitCooldown > 0f) return;
            if (impulse <= koImpulseMin) return;
            float mult = protectTimer > 0f ? 1f - protectTimer / protectTime : 1f;
            Concussion += (impulse - koImpulseMin) / koImpulseScale * mult;
            hitCooldown = 0.1f;
            CleanHitsTaken++;
            if (Concussion >= 1f) EnterKO();
        }

        /// <summary>ProtoHead가 시뮬레이션 중 접촉을 알림. 실제 충격은 다음 Step에서 머리 속도 변화로 계산</summary>
        public void ReportHeadContact(HeadHit h)
        {
            int k = h.part;
            if (k < 0 || k >= contactPending.Length) return;
            if (contactPending[k] && Rank(pendingHits[k]) > Rank(h)) return; // 타격 > 상대 몸 > 기타
            if (contactPending[k] && Rank(pendingHits[k]) == Rank(h) && pendingHits[k].relSpeed >= h.relSpeed) return;
            pendingHits[k] = h;
            contactPending[k] = true;
        }

        /// <summary>몸 전체 접촉 기록 (넘어짐 원인 분류용)</summary>
        public void ReportBodyContact(ProtoFighter attacker, Rigidbody by)
        {
            if (attacker == null || attacker == this) return;
            if (attacker.IsStrikingWith(by)) lastStruckTime = SimTime;
            else lastBodyContactTime = SimTime;
        }

        void RecordFallCause()
        {
            float w = fallCauseWindow + statDownConfirm;
            string k = (SimTime - lastStruckTime <= w ? "S" : "") + (SimTime - lastBodyContactTime <= w ? "C" : "") + (SimTime - lastOwnPunchTime <= w ? "P" : "");
            if (k == "") k = "-";
            FallCauses[k] = FallCauses.TryGetValue(k, out int c) ? c + 1 : 1;
        }

        static int Rank(HeadHit h) => h.byStrike ? 2 : h.fromFighter ? 1 : 0;

        /// <summary>rb가 이 선수의 주먹(LowerArm)이고 그 손이 타격 단계(직후 0.05초 포함)인지</summary>
        public bool IsStrikingWith(Rigidbody rb)
        {
            foreach (var h in hands)
            {
                if (h == null || Body[h.lower] != rb) continue;
                if (h.phase == HandPhase.Strike) return true;
                if ((h.phase == HandPhase.Reach || h.phase == HandPhase.Recover) && h.t < 0.05f) return true;
            }
            return false;
        }

        /// <summary>
        /// 지난 스텝 접촉의 충격량 = 맞은 부위 질량 × 속도 변화. 피해는 부위 무관 균일 (damageHeadOnly = 머리만, 비교용).
        /// 한 스텝에 여러 부위가 맞으면 가장 큰 것 하나만 피해로
        /// </summary>
        public void ResolveHeadContact() => ResolveContacts(false);

        /// <summary>
        /// 충격량 = 부위 질량 × (이번 스텝 속도 변화 − 직전 스텝 속도 변화). 지지력·중력·관절처럼 매 스텝 이어지는 힘은 빠지고 접촉 순간의 튐만 남음.
        /// updateBaseline = Step에서만 (테스트가 시뮬레이션 직후 한 번 더 불러도 기준이 어긋나지 않게)
        /// </summary>
        void ResolveContacts(bool updateBaseline)
        {
            float best = 0f;
            for (int k = 0; k < contactPending.Length; k++)
            {
                var rb = Body.bodies[k];
                if (rb == null) continue;
                Vector3 v = rb.linearVelocity;
                Vector3 dv = v - partVelPrev[k];
                if (contactPending[k])
                {
                    var h = pendingHits[k];
                    h.impulse = rb.mass * (dv - partDvPrev[k]).magnitude;
                    HeadHits.Add(h);
                    if (h.byStrike && (!damageHeadOnly || h.isHead)) best = Mathf.Max(best, h.impulse);
                    contactPending[k] = false;
                }
                if (updateBaseline) { partDvPrev[k] = dv; partVelPrev[k] = v; }
            }
            if (best > 0f) TakeHeadHit(best);
        }

        // ───────────────────────── 스태미나 ─────────────────────────

        void UpdateStamina(float dt)
        {
            int grips = GripCount;
            if (grips > 0)
            {
                Stamina = Mathf.Max(0f, Stamina - staminaDrainPerHand * grips * dt);
                regenTimer = staminaRegenDelay;
            }
            else if (regenTimer > 0f) regenTimer -= dt;
            else Stamina = Mathf.Min(1f, Stamina + staminaRegen * dt);

            if (Stamina <= 0f && !Exhausted)
            {
                Exhausted = true;
                if (GripCount > 0) ForcedReleases++;
                ReleaseAll();
            }
            else if (Exhausted && Stamina >= regrabThreshold) Exhausted = false;
        }

        // ───────────────────────── 손 (펀치·잡기) ─────────────────────────

        /// <summary>손 상태 갱신 + 팔 drive. 반환값 = 상체 비틀기 요구 각도 (yaw, 도)</summary>
        bool raiseNow;

        float UpdateHand(Hand h, bool pressed, float dt, float muscle)
        {
            if (h.grip == null && h.gripTarget != null) h.gripTarget = null; // joint 파손
            if (State == BodyState.KO)
            {
                Release(h);
                h.phase = HandPhase.Idle;
                h.prev = false;
                IdlePose(h, muscle);
                return 0f;
            }

            bool edge = pressed && !h.prev;
            h.prev = pressed;
            if (edge)
            {
                Release(h);
                h.phase = HandPhase.Windup;
                h.t = 0f;
                h.target = PickTarget(h);
                h.far = 0f;
                if (h.target != null && enableReachAdjust)
                {
                    // 펀치 시작 시점 거리로 고정 (상체가 숙여져도 보정이 스스로 지워지지 않게)
                    bool head = h.target == Opponent.Body[Part.Head];
                    float surf = (h.target.position - Shoulder(h)).magnitude - (head ? 0.21f : 0.27f);
                    h.far = Mathf.Clamp01((surf - armLength * 0.9f) / farRange);
                }
                Stamina = Mathf.Max(0f, Stamina - punchStaminaCost);
                regenTimer = staminaRegenDelay;
            }
            h.t += dt;
            if (h.phase == HandPhase.Windup || h.phase == HandPhase.Strike) lastOwnPunchTime = SimTime;
            switch (h.phase)
            {
                case HandPhase.Windup:
                    if (h.t >= windupTime) { h.phase = HandPhase.Strike; h.t = 0f; PunchCount++; }
                    break;
                case HandPhase.Strike:
                    if (h.t >= strikeTime) { h.phase = pressed ? HandPhase.Reach : HandPhase.Recover; h.t = 0f; }
                    break;
                case HandPhase.Reach:
                    if (!pressed) { Release(h); h.phase = HandPhase.Recover; h.t = 0f; }
                    break;
                case HandPhase.Recover:
                    if (h.t >= recoverTime) h.phase = HandPhase.Idle;
                    break;
            }

            float armScale = muscle * (Exhausted ? exhaustedArmScale : 1f);
            // 오른손 펀치: 준비 때 오른 어깨를 뒤로(+yaw), 타격 때 앞으로(-yaw). 왼손은 반대
            float side = h.left ? -1f : 1f;
            float baseCap = capScaleNow;
            bool punching = h.phase == HandPhase.Windup || h.phase == HandPhase.Strike;
            if (punching && enableReachAdjust && h.target != null)
            {
                // 목표 거리에 따라 몸이 따라감: 멀면 상체 숙임 + 반 발 전진, 붙었으면 상체를 뒤로
                punchLeanDeg += reachLeanDeg * h.far;
                if (h.far > 0f) lungeVel += Flat(h.target.position - Body[Part.Hips].position) * (lungeSpeed * h.far);
            }
            capScaleNow = baseCap * (punching ? punchCapScale : 1f);
            float tw = DriveHand(h, armScale, muscle, side);
            capScaleNow = baseCap;
            return tw;
        }

        float DriveHand(Hand h, float armScale, float muscle, float side)
        {
            // 만세: 펀치 중이 아닌 팔은 머리 위로 (잡고 있으면 잡은 채로). 근력·상한은 손 뻗기와 같음
            if (raiseNow && h.phase != HandPhase.Windup && h.phase != HandPhase.Strike)
            {
                // 가슴 기준 앞으로 (180 − raiseForwardDeg)도 휘둘러 올림. 월드 방향 기준이면 180° 근처에서 회전 경로가 뒤로 뒤집힘
                Drive(h.upper, Quaternion.Euler(-(180f - raiseForwardDeg), 0f, 0f), reachStrength * armScale, 1f);
                Drive(h.lower, Quaternion.identity, reachStrength * armScale, 1f);
                if (h.phase == HandPhase.Reach && h.grip == null && !Exhausted) TryGrab(h);
                return 0f;
            }
            switch (h.phase)
            {
                case HandPhase.Windup:
                    // 위팔을 목표 방향(조금 아래)으로 먼저 세우고 팔꿈치를 접음 → 타격은 팔꿈치 신전 위주로 조준선을 따라감
                    {
                        Vector3 wd = ArmTargetDir(h);
                        DriveUpper(h, wd, windupDropDeg, punchStrength * armScale, 1f);
                    }
                    Drive(h.lower, Quaternion.Euler(-windupElbowDeg, 0f, 0f), punchStrength * armScale);
                    return side * torsoTwistDeg * 0.75f;
                case HandPhase.Strike:
                    AimArm(h, punchStrength * armScale, strikeDamperScale);
                    return -side * torsoTwistDeg;
                case HandPhase.Reach:
                    if (h.grip == null && AttractPoint(h, out Vector3 ap)) AimArmAt(h, ap, reachStrength * armScale);
                    else AimArm(h, reachStrength * armScale, 1f);
                    if (h.grip == null && !Exhausted) TryGrab(h);
                    return 0f;
                case HandPhase.Recover:
                    IdlePose(h, muscle * 3f);
                    return 0f;
                default:
                    IdlePose(h, muscle);
                    return 0f;
            }
        }

        void IdlePose(Hand h, float strength)
        {
            // 평상시 팔: 내린 자세 (Gang Beasts 방식)
            Drive(h.upper, Quaternion.Euler(-10f, 0f, h.left ? -8f : 8f), idleArmStrength * strength);
            Drive(h.lower, Quaternion.Euler(-20f, 0f, 0f), idleArmStrength * strength);
        }

        Vector3 Shoulder(Hand h) => Body[h.upper].transform.TransformPoint(Body.joints[(int)h.upper].anchor);
        Vector3 AimCenter() => Body[Part.Chest].position + Vector3.up * 0.21f; // 가슴 위쪽 중심선

        Vector3 InputAimDir()
        {
            float p = Mathf.Clamp(Input.pitch, -1f, 1f) * aimPitchRangeDeg * Mathf.Deg2Rad;
            return facing * Mathf.Cos(p) + Vector3.up * Mathf.Sin(p);
        }

        /// <summary>펀치 목표 결정 (Gang Beasts식 target vector): 입력 조준 원뿔 안의 상대 머리·가슴 중 조준 방향과 각도가 가장 작은 것. 피해는 부위 무관</summary>
        Rigidbody PickTarget(Hand h)
        {
            if (!autoAim || Opponent == null || Opponent.Body == null) return null;
            Vector3 center = AimCenter(), aim = InputAimDir();
            Rigidbody best = null;
            float bestAng = float.MaxValue;
            foreach (var part in new[] { Part.Head, Part.Chest })
            {
                var rb = Opponent.Body[part];
                Vector3 v = rb.position - center;
                float ang = Vector3.Angle(aim, v);
                if (ang > autoAimConeDeg || v.magnitude > targetRange) continue;
                if (ang < bestAng) { bestAng = ang; best = rb; }
            }
            return best;
        }

        /// <summary>어깨 → 목표 지점 방향. 목표 부위가 있으면 입력 방향과 가중 혼합 (입력 비중 1 - autoAimWeight)</summary>
        Vector3 ArmTargetDir(Hand h)
        {
            Vector3 center = AimCenter(), aim = InputAimDir();
            Vector3 targetPt = center + aim * reach;
            if (h.target != null)
            {
                Vector3 tp = h.target.position;
                Vector3 inputPt = center + aim * (tp - center).magnitude;
                targetPt = Vector3.Lerp(inputPt, tp, autoAimWeight);
            }
            return (targetPt - Shoulder(h)).normalized;
        }

        static readonly Collider[] attractBuf = new Collider[16];

        /// <summary>손끝 주변 상대 몸 최근접점 (잡기 끌림)</summary>
        bool AttractPoint(Hand h, out Vector3 point)
        {
            point = default;
            if (Opponent == null || Opponent.Body == null) return false;
            Vector3 tip = FistTip(h.left);
            int n = Physics.OverlapSphereNonAlloc(tip, grabAttractDist, attractBuf, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int k = 0; k < n; k++)
            {
                var c = attractBuf[k];
                if (c.attachedRigidbody == null || !Opponent.Body.Owns(c.attachedRigidbody)) continue;
                Vector3 cp = c.ClosestPoint(tip);
                float d = (cp - tip).sqrMagnitude;
                if (d < best) { best = d; point = cp; }
            }
            return best < float.MaxValue;
        }

        void AimArmAt(Hand h, Vector3 point, float strength)
        {
            DriveUpper(h, (point - Shoulder(h)).normalized, 0f, strength, 1f);
            Drive(h.lower, Quaternion.identity, strength, 1f);
        }

        void DriveUpper(Hand h, Vector3 dir, float dropDeg, float strength, float damperScale)
        {
            if (dropDeg != 0f)
            {
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                if (side.sqrMagnitude > 1e-4f) dir = Quaternion.AngleAxis(dropDeg, side.normalized) * dir;
            }
            Vector3 local = Quaternion.Inverse(Body[Part.Chest].rotation) * dir;
            Drive(h.upper, Quaternion.FromToRotation(Vector3.down, local), strength, damperScale);
        }

        void AimArm(Hand h, float strength, float damperScale)
        {
            DriveUpper(h, ArmTargetDir(h), 0f, strength, damperScale);
            Drive(h.lower, Quaternion.identity, strength, damperScale);
        }

        static readonly Collider[] grabBuf = new Collider[12];

        void TryGrab(Hand h)
        {
            var fore = Body[h.lower];
            Vector3 tip = fore.transform.TransformPoint(0f, -1f, 0f);
            int n = Physics.OverlapSphereNonAlloc(tip, grabRadius, grabBuf, ~0, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                var c = grabBuf[k];
                var rb = c.attachedRigidbody;
                if (rb != null && Body.Owns(rb)) continue;
                Vector3 vOther = rb != null ? rb.GetPointVelocity(tip) : Vector3.zero;
                if ((fore.GetPointVelocity(tip) - vOther).magnitude > grabMaxRelSpeed) continue;
                var fj = fore.gameObject.AddComponent<FixedJoint>();
                fj.connectedBody = rb;
                fj.breakForce = gripBreakForce;
                fj.enableCollision = false;
                h.grip = fj;
                h.gripTarget = rb;
                h.gripPoint = tip;
                return;
            }
        }

        void Release(Hand h)
        {
            if (h.grip != null)
            {
                if (Application.isPlaying) Destroy(h.grip);
                else DestroyImmediate(h.grip);
            }
            h.grip = null;
            h.gripTarget = null;
        }

        void ReleaseAll()
        {
            foreach (var h in hands) if (h != null) Release(h);
        }

        // ───────────────────────── 유틸 ─────────────────────────

        float capScaleNow = 1f; // 탈력·소진 시 근력 상한 배율

        void Drive(Part part, Quaternion offset, float strength, float damperScale = 1f)
        {
            var j = Body.joints[(int)part];
            if (j == null) return;
            j.targetRotation = Quaternion.Inverse(offset);
            Vector2 b = BaseDrive[(int)part];
            float spring = b.x * strength;
            j.slerpDrive = new JointDrive
            {
                positionSpring = spring,
                positionDamper = b.y * Mathf.Max(strength, 0.15f) * damperScale,
                maximumForce = Mathf.Max(1f, MuscleCap[(int)part] * muscleCapScale * capScaleNow),
            };
        }

        static void ApplyToGround(RaycastHit hit, Vector3 force)
        {
            var rb = hit.rigidbody;
            if (rb != null && !rb.isKinematic) rb.AddForceAtPosition(force, hit.point, ForceMode.Force);
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }
    }

    /// <summary>부위 접촉 감지 → ProtoFighter에 전달 (머리 = KO 판정, 전체 = 넘어짐 원인). 에디터 배치 테스트에서도 충돌 콜백을 받도록 ExecuteAlways</summary>
    [ExecuteAlways]
    public class ProtoPart : MonoBehaviour
    {
        public ProtoFighter owner;
        public bool isHead;
        public int partIndex = -1;

        void OnCollisionEnter(Collision c) => Record(c, true);
        void OnCollisionStay(Collision c) => Record(c, false);

        void Record(Collision c, bool enter)
        {
            if (owner == null || owner.Body == null) return;
            if (c.rigidbody != null && owner.Body.Owns(c.rigidbody)) return;
            if (c.rigidbody == null || c.rigidbody.GetComponentInParent<Ragdoll>() == null) { owner.ReportGroundContact(partIndex); return; }
            var attacker = c.rigidbody.GetComponentInParent<ProtoFighter>();
            bool fromFighter = attacker != null && attacker != owner;
            if (fromFighter && (enter || c.relativeVelocity.sqrMagnitude > 1f)) owner.ReportBodyContact(attacker, c.rigidbody);
            if (!fromFighter) return;
            string by = c.rigidbody.name;
            owner.ReportHeadContact(new HeadHit
            {
                part = partIndex, isHead = isHead,
                colImpulse = c.impulse.magnitude, relSpeed = c.relativeVelocity.magnitude, time = owner.SimTime,
                fromFighter = fromFighter, by = by, byArm = fromFighter && by.Contains("Arm"), enter = enter,
                byStrike = fromFighter && attacker.IsStrikingWith(c.rigidbody),
            });
        }
    }
}
