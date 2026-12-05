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
    }

    public struct HeadHit
    {
        /// <summary>머리 질량 × 접촉 스텝 속도 변화 (N·s)</summary>
        public float impulse;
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

    /// <summary>Standing = 균형 유지, Recovering = 넘어진 뒤 일어나기 (자세 제어 계속), KO = 자세 제어 정지(탈력)</summary>
    public enum BodyState { Standing, Recovering, KO }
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
        [Tooltip("목표 선택 시 머리(약한 부위) 우대 각도")]
        public float headPreferDeg = 20f;
        public float targetRange = 1.3f;
        [Tooltip("가까운 상대: 팔 길이 대비 근접도에 비례한 타격 힘 증가 (Gang Beasts 'punch velocity for close targets')")]
        public float closeBoost = 1.0f;
        [Tooltip("가까운 상대: 준비 구간 위팔을 추가로 내리는 각도 (가속 거리 확보)")]
        public float closeExtraDropDeg = 30f;
        public float armLength = 0.73f;
        [Header("펀치 거리 보정 (몸이 따라감)")]
        public bool enableReachAdjust = true;
        [Tooltip("먼 목표: 목표 표면이 팔 길이 × 0.9보다 멀면 이 거리에 걸쳐 0 → 1")]
        public float farRange = 0.3f;
        public float reachLeanDeg = 20f;
        [Tooltip("먼 목표: 준비·타격 구간 전진 목표 속도 (지면 마찰력으로만, 접지 시)")]
        public float lungeSpeed = 1.8f;
        [Tooltip("붙은 목표: 목표 표면 거리 closeSurfStart → closeSurfFull 구간에서 상체를 뒤로")]
        public float closeSurfStart = 0.62f, closeSurfFull = 0.55f;
        public float closeLeanBackDeg = 20f;
        [Tooltip("붙은 목표: 준비 구간 위팔을 바깥으로 벌리는 각도 → 타격이 옆에서 휘어 들어감 (훅)")]
        public float closeHookDeg = 40f;
        [Tooltip("붙은 목표: 치는 쪽 어깨를 뒤로 빼는 상체 비틀기 비율 (0 = 일반 펀치처럼 타격 때 어깨를 앞으로)")]
        public float closeTwistBack = 1f;
        [Tooltip("붙은 목표: 준비·타격 내내 치는 쪽 어깨를 뒤로 빼는 추가 비틀기 (비스듬한 자세)")]
        public float closeBladeDeg = 25f;
        [Tooltip("머리 조준점을 중심보다 위로 (가슴 윗면을 넘기기 위함)")]
        public float headAimLift = 0.05f;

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
        public float koImpulseScale = 1.2f;
        public float concussionDecay = 0.15f;
        public float koBaseTime = 2.0f, koPerCount = 1.0f, koMaxTime = 6.0f;
        public float protectTime = 3.0f;
        public float limpStrength = 0.05f;

        [Header("자세 제어 모드 (KO 전에는 항상 서려고 함)")]
        [Tooltip("이 기울기 이상이 fallConfirmTime 지속 시 일어나기 모드")]
        public float fallTiltDeg = 60f, fallConfirmTime = 0.3f;
        [Tooltip("서기 모드 지지력이 기울기에 따라 줄어드는 구간 (도). 다리는 기울수록 수직으로 못 밈")]
        public float supportFadeStartDeg = 25f, supportFadeEndDeg = 60f;
        [Tooltip("발끝 아래 이 거리 안에 바닥이 있어야 발 접지")]
        public float footContactDist = 0.12f;
        [Tooltip("일어나기: 지지력·지렛대를 이 시간에 걸쳐 0 → 1 (바닥 접촉 중에만 진행)")]
        public float getUpRamp = 0.8f;
        [Tooltip("일어나기 중 직립 torque 상한 = 지지력 × 이 값 (팔·무릎으로 바닥을 짚는 지렛대)")]
        public float getUpLever = 0.4f;
        [Tooltip("이 시간 안에 못 일어나면 다시 처음부터 밀기")]
        public float getUpRetryTime = 2.5f;
        [Tooltip("false = 일어나기 동작 없음 (비교용, 넘어지면 누운 채)")]
        public bool enableRecovery = true;
        public bool FeetGrounded { get; private set; }
        public bool TouchingGround => SimTime - lastGroundContact <= 0.03f;

        public Ragdoll Body { get; private set; }
        public ProtoFighter Opponent;
        public ProtoInput Input;

        public BodyState State { get; private set; } = BodyState.Standing;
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
        public float TimeRecovering, TimeKO;
        public readonly List<HeadHit> HeadHits = new List<HeadHit>();
        /// <summary>넘어짐 원인: 직전 구간 내 S = 상대 타격 피격, C = 상대 몸 접촉, P = 자기 펀치, 없음 = "-"</summary>
        public readonly Dictionary<string, int> FallCauses = new Dictionary<string, int>();
        public float fallCauseWindow = 1.0f;
        float lastStruckTime = -99f, lastBodyContactTime = -99f, lastOwnPunchTime = -99f;

        Vector3 facing = Vector3.forward;
        float punchLeanDeg;
        Vector3 lungeVel, lungeVelPrev;
        Vector3 headVelPrev;
        bool headContactPending;
        HeadHit pendingHit;
        float walkPhase, stateTimer, fallTimer, hitCooldown, protectTimer, regenTimer, recoverRamp, lastGroundContact = -99f;
        readonly Hand[] hands = new Hand[2];

        class Hand
        {
            public Part upper, lower;
            public bool left, prev;
            public HandPhase phase;
            public float t;
            public FixedJoint grip;
            public Rigidbody gripTarget;
            /// <summary>펀치 시작 시 고정한 목표 부위 (없으면 입력 방향)</summary>
            public Rigidbody target;
            public float closeness;
            /// <summary>붙은 목표 정도 0~1 (준비·타격 중 갱신)</summary>
            public float near, far;
        }

        public HandPhase PhaseL => hands[0].phase;
        public string DebugHand(bool left)
        {
            var h = hands[left ? 0 : 1];
            string tn = h.target == null ? "none" : h.target.name;
            return $"{h.phase} tgt={tn} near={h.near:F2} close={h.closeness:F2}";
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
            }
            hands[0] = new Hand { upper = Part.UpperArmL, lower = Part.LowerArmL, left = true };
            hands[1] = new Hand { upper = Part.UpperArmR, lower = Part.LowerArmR, left = false };
        }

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

        public void ForceKO() => EnterKO();

        // ───────────────────────── 메인 스텝 ─────────────────────────

        public void Step(float dt)
        {
            SimTime += dt;
            ResolveHeadContact();
            if (hitCooldown > 0f) hitCooldown -= dt;
            if (protectTimer > 0f) protectTimer -= dt;
            Concussion = Mathf.Max(0f, Concussion - concussionDecay * dt);

            FeetGrounded = FootNearGround(Part.LowerLegL) || FootNearGround(Part.LowerLegR);
            UpdateBodyState(dt);
            float assist;
            if (State == BodyState.Standing)
                assist = FeetGrounded ? 1f - Mathf.InverseLerp(supportFadeStartDeg, supportFadeEndDeg, Tilt) : 0f;
            else if (State == BodyState.Recovering && enableRecovery && TouchingGround)
            {
                recoverRamp = Mathf.Min(1f, recoverRamp + dt / getUpRamp);
                assist = recoverRamp;
            }
            else assist = 0f;
            float muscle = State == BodyState.KO ? limpStrength : 1f;
            capScaleNow = muscle;

            var hips = Body[Part.Hips];
            float g = -Physics.gravity.y;
            float M = Body.TotalMass;

            // 골반 높이 측정용 raycast. 지지력 인가 여부는 발 접지(서기) 또는 바닥 접촉(일어나기)으로만 결정
            bool hipRay = Physics.Raycast(hips.position, Vector3.down, out var hit, Body.RestHipHeight + 0.35f,
                ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore);
            Grounded = hipRay && assist > 0f;
            bool control = State == BodyState.Standing;
            float down = Grounded && control ? Mathf.Clamp01(-Input.pitch) : 0f;
            if (State == BodyState.Recovering) down = 1f - recoverRamp; // 웅크린 자세에서 펴며 일어남

            Vector3 aimWorld = new Vector3(Input.aim.x, 0f, Input.aim.y);
            Vector3 moveWorld = control ? Vector3.ClampMagnitude(new Vector3(Input.move.x, 0f, Input.move.y), 1f) : Vector3.zero;
            Vector3 lookDir = aimWorld.sqrMagnitude > 0.01f ? aimWorld : moveWorld;
            if (control && lookDir.sqrMagnitude > 0.01f) facing = Vector3.RotateTowards(facing, lookDir.normalized, turnSpeed * dt, 0f);
            facing = Flat(facing);

            SupportN = 0f;
            TiltSaturation = 0f;
            Vector3 vCom = ComVelocity();
            if (Grounded)
            {
                // 원칙 2: 수직 지지력 (다리·팔 지면 반력 대리), 상한 있음
                float targetH = Body.RestHipHeight - crouchDepth * down;
                float acc = g + hoverSpring * (targetH - hit.distance) - hoverDamper * vCom.y;
                acc = Mathf.Clamp(acc, 0f, maxSupportG * g * assist);
                SupportN = acc * M;
                Vector3 fUp = Vector3.up * SupportN;
                hips.AddForce(fUp, ForceMode.Force);
                ApplyToGround(hit, -fUp);

                // 원칙 2: 수평 지면력, |F| ≤ μN
                Vector3 vH = new Vector3(vCom.x, 0f, vCom.z);
                Vector3 fH = (moveWorld * moveSpeed + (control ? lungeVelPrev : Vector3.zero) - vH) * (moveAccel * M);
                fH = Vector3.ClampMagnitude(fH, mu * SupportN);
                hips.AddForce(fH, ForceMode.Force);
                ApplyToGround(hit, -fH);

                // 원칙 3: 직립·회전 torque, 상한 있음
                Quaternion target = Quaternion.LookRotation(facing, Vector3.up);
                Quaternion delta = target * Quaternion.Inverse(hips.rotation);
                if (delta.w < 0f) { delta.x = -delta.x; delta.y = -delta.y; delta.z = -delta.z; delta.w = -delta.w; }
                delta.ToAngleAxis(out float angDeg, out Vector3 axis);
                Vector3 tau = -hips.angularVelocity * uprightKd;
                if (angDeg > 0.01f && !float.IsNaN(axis.x) && !float.IsInfinity(axis.x))
                    tau += axis.normalized * (angDeg * Mathf.Deg2Rad * uprightKp);
                Vector3 tauYaw = Vector3.Project(tau, Vector3.up);
                Vector3 tauTilt = tau - tauYaw;
                float tiltCap;
                if (State == BodyState.Recovering)
                {
                    // 기립 중: 팔·무릎으로 바닥을 짚는 지렛대 대리 (접지 시에만, 상한 있음)
                    tiltCap = SupportN * getUpLever;
                }
                else
                {
                    Vector3 off = Com() - FeetCenter();
                    off.y = 0f;
                    float fade = Mathf.Clamp01(1f - (off.magnitude - supportHalfWidth) / supportHalfWidth);
                    tiltCap = SupportN * supportHalfWidth * fade;
                }
                float yawCap = mu * SupportN * yawRadius;
                TiltSaturation = tiltCap > 1e-3f ? tauTilt.magnitude / tiltCap : 99f;
                tauTilt = Vector3.ClampMagnitude(tauTilt, tiltCap);
                tauYaw = Vector3.ClampMagnitude(tauYaw, yawCap);
                hips.AddTorque(tauTilt + tauYaw, ForceMode.Force);
            }

            // ── 원칙 1: 이하 전부 관절 drive ──
            Vector3 vHc = new Vector3(vCom.x, 0f, vCom.z);
            float speed = vHc.magnitude;
            float speed01 = Mathf.Clamp01(speed / moveSpeed);
            walkPhase = (walkPhase + dt * speed * Mathf.PI * 2f / strideLength) % (Mathf.PI * 2f);
            float swing = Mathf.Sin(walkPhase), lift = Mathf.Cos(walkPhase);
            float ls = legStrength * muscle;
            if (Grounded || State == BodyState.Recovering)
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
            twist += UpdateHand(hands[0], control && Input.handL, dt, muscle);
            twist += UpdateHand(hands[1], control && Input.handR, dt, muscle);
            capScaleNow = muscle;
            lungeVelPrev = Vector3.ClampMagnitude(lungeVel, lungeSpeed);
            float lean = Mathf.Clamp(punchLeanDeg, -closeLeanBackDeg, reachLeanDeg);
            float twistCap = torsoTwistDeg + closeBladeDeg;
            Drive(Part.Chest, Quaternion.Euler(crouchChestBend * down + lean, Mathf.Clamp(twist, -twistCap, twistCap), 0f), muscle);
            Drive(Part.Head, Quaternion.identity, muscle);
        }

        // ───────────────────────── 몸 상태 (넘어짐·KO·기립) ─────────────────────────

        void UpdateBodyState(float dt)
        {
            stateTimer += dt;
            if (State == BodyState.Recovering) TimeRecovering += dt;
            else if (State == BodyState.KO) TimeKO += dt;
            switch (State)
            {
                case BodyState.Standing:
                    fallTimer = Tilt > fallTiltDeg ? fallTimer + dt : 0f;
                    if (fallTimer >= fallConfirmTime) { RecordFallCause(); SetState(BodyState.Recovering); FallCount++; }
                    break;
                case BodyState.KO:
                    if (stateTimer >= LastKoDuration) { SetState(BodyState.Recovering); protectTimer = protectTime; }
                    break;
                case BodyState.Recovering:
                    bool up = Tilt < 30f && FeetGrounded && Body[Part.Hips].position.y - GroundY() > 0.6f;
                    if (up) { LastGetUpDuration = stateTimer; SetState(BodyState.Standing); GetUpCount++; }
                    else if (stateTimer >= getUpRetryTime) { stateTimer = 0f; recoverRamp = 0f; }
                    break;
            }
        }

        bool FootNearGround(Part lowerLeg)
        {
            var t = Body[lowerLeg].transform;
            Vector3 foot = Body[lowerLeg].position - t.up * 0.19f;
            return Physics.Raycast(foot + Vector3.up * 0.05f, Vector3.down, footContactDist + 0.05f,
                ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore);
        }

        /// <summary>ProtoPart가 환경(다른 선수 아님)과의 접촉을 알림</summary>
        public void ReportGroundContact() => lastGroundContact = SimTime;

        float GroundY()
        {
            var hips = Body[Part.Hips];
            return Physics.Raycast(hips.position, Vector3.down, out var h, 3f, ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore)
                ? h.point.y : hips.position.y - Body.RestHipHeight;
        }

        void SetState(BodyState s)
        {
            State = s;
            recoverRamp = 0f;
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
            if (headContactPending && Rank(pendingHit) > Rank(h)) return; // 타격 > 상대 몸 > 기타
            if (headContactPending && Rank(pendingHit) == Rank(h) && pendingHit.relSpeed >= h.relSpeed) return;
            pendingHit = h;
            headContactPending = true;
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
            float w = fallCauseWindow + fallConfirmTime;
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

        public void ResolveHeadContact()
        {
            var head = Body[Part.Head];
            Vector3 v = head.linearVelocity;
            if (headContactPending)
            {
                var h = pendingHit;
                h.impulse = head.mass * (v - headVelPrev).magnitude;
                HeadHits.Add(h);
                if (h.byStrike) TakeHeadHit(h.impulse);
                headContactPending = false;
            }
            headVelPrev = v;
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
        float UpdateHand(Hand h, bool pressed, float dt, float muscle)
        {
            if (h.grip == null && h.gripTarget != null) h.gripTarget = null; // joint 파손
            if (State != BodyState.Standing)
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
                h.target = PickTarget(h, out h.closeness);
                h.near = h.far = 0f;
                if (h.target != null && enableReachAdjust)
                {
                    // 펀치 시작 시점 거리로 고정 (상체가 움직여도 보정이 스스로 지워지지 않게)
                    bool head = h.target == Opponent.Body[Part.Head];
                    float surf = (PartAimPoint(h.target, head, headAimLift) - Shoulder(h)).magnitude - (head ? 0.21f : 0.27f);
                    h.far = Mathf.Clamp01((surf - armLength * 0.9f) / farRange);
                    h.near = Mathf.InverseLerp(closeSurfStart, closeSurfFull, surf);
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
                punchLeanDeg += reachLeanDeg * h.far - closeLeanBackDeg * h.near;
                if (h.far > 0f) lungeVel += Flat(h.target.position - Body[Part.Hips].position) * (lungeSpeed * h.far);
            }
            capScaleNow = baseCap * (punching ? punchCapScale : 1f);
            float tw = DriveHand(h, armScale, muscle, side);
            capScaleNow = baseCap;
            return tw;
        }

        float DriveHand(Hand h, float armScale, float muscle, float side)
        {
            switch (h.phase)
            {
                case HandPhase.Windup:
                    // 위팔을 목표 방향(조금 아래)으로 먼저 세우고 팔꿈치를 접음 → 타격은 팔꿈치 신전 위주로 조준선을 따라감
                    {
                        Vector3 wd = ArmTargetDir(h);
                        if (h.near > 0f) wd = Quaternion.AngleAxis(side * closeHookDeg * h.near, Vector3.up) * wd; // 붙은 상대: 바깥으로 벌려 훅
                        DriveUpper(h, wd, windupDropDeg + closeExtraDropDeg * h.closeness, punchStrength * armScale, 1f);
                    }
                    Drive(h.lower, Quaternion.Euler(-windupElbowDeg, 0f, 0f), punchStrength * armScale);
                    return side * (torsoTwistDeg * (0.75f + 0.25f * closeTwistBack * h.near) + closeBladeDeg * h.near);
                case HandPhase.Strike:
                    AimArm(h, punchStrength * armScale * (1f + closeBoost * h.closeness), strikeDamperScale);
                    // 붙은 상대: 어깨를 앞으로 내밀면 팔 나갈 공간이 없어지므로 뒤로 빼 둔 채 침
                    return -side * torsoTwistDeg * (1f - 2f * closeTwistBack * h.near) + side * closeBladeDeg * h.near;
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

        static Vector3 PartAimPoint(Rigidbody rb, bool head, float lift) => rb.position + (head ? Vector3.up * lift : Vector3.zero);

        /// <summary>
        /// 펀치 목표 결정 (Gang Beasts식 target vector): 입력 조준 원뿔 안의 상대 머리·가슴 중 각도 최소, 머리 우대.
        /// closeness = 팔 길이 대비 목표 표면까지 부족한 비율 (0 = 팔을 다 펴야 닿음, 1 = 어깨에 붙음)
        /// </summary>
        Rigidbody PickTarget(Hand h, out float closeness)
        {
            closeness = 0f;
            if (!autoAim || Opponent == null || Opponent.Body == null) return null;
            Vector3 center = AimCenter(), aim = InputAimDir();
            Rigidbody best = null;
            float bestScore = float.MaxValue, bestSurf = 0f;
            foreach (var part in new[] { Part.Head, Part.Chest })
            {
                var rb = Opponent.Body[part];
                bool head = part == Part.Head;
                Vector3 v = PartAimPoint(rb, head, headAimLift) - center;
                float ang = Vector3.Angle(aim, v);
                if (ang > autoAimConeDeg || v.magnitude > targetRange) continue;
                float score = ang - (head ? headPreferDeg : 0f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = rb;
                    bestSurf = (PartAimPoint(rb, head, headAimLift) - Shoulder(h)).magnitude - (head ? 0.21f : 0.27f);
                }
            }
            if (best != null) closeness = Mathf.Clamp01(1f - bestSurf / armLength);
            return best;
        }

        /// <summary>어깨 → 목표 지점 방향. 목표 부위가 있으면 입력 방향과 가중 혼합 (입력 비중 1 - autoAimWeight)</summary>
        Vector3 ArmTargetDir(Hand h)
        {
            Vector3 center = AimCenter(), aim = InputAimDir();
            Vector3 targetPt = center + aim * reach;
            if (h.target != null)
            {
                Vector3 tp = PartAimPoint(h.target, h.target == Opponent.Body[Part.Head], headAimLift);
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

        void OnCollisionEnter(Collision c) => Record(c, true);
        void OnCollisionStay(Collision c) => Record(c, false);

        void Record(Collision c, bool enter)
        {
            if (owner == null || owner.Body == null) return;
            if (c.rigidbody != null && owner.Body.Owns(c.rigidbody)) return;
            if (c.rigidbody == null || c.rigidbody.GetComponentInParent<Ragdoll>() == null) { owner.ReportGroundContact(); return; }
            var attacker = c.rigidbody.GetComponentInParent<ProtoFighter>();
            bool fromFighter = attacker != null && attacker != owner;
            if (fromFighter && (enter || c.relativeVelocity.sqrMagnitude > 1f)) owner.ReportBodyContact(attacker, c.rigidbody);
            if (!isHead) return;
            string by = c.rigidbody.name;
            owner.ReportHeadContact(new HeadHit
            {
                colImpulse = c.impulse.magnitude, relSpeed = c.relativeVelocity.magnitude, time = owner.SimTime,
                fromFighter = fromFighter, by = by, byArm = fromFighter && by.Contains("Arm"), enter = enter,
                byStrike = fromFighter && attacker.IsStrikingWith(c.rigidbody),
            });
        }
    }
}
