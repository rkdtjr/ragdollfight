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

    public enum BodyState { Standing, Down, GettingUp, KO }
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
        public float jointCapRad = 1.0f;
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
        public float autoAimWeight = 0.6f;
        public float autoAimConeDeg = 35f;
        [Tooltip("머리 조준점을 중심보다 위로 (가슴 윗면을 넘기기 위함)")]
        public float headAimLift = 0.05f;

        [Header("잡기")]
        public float grabRadius = 0.12f;
        public float grabMaxRelSpeed = 2.0f;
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
        public float koImpulseMin = 0.8f;
        public float koImpulseScale = 1.5f;
        public float concussionDecay = 0.15f;
        public float koBaseTime = 2.0f, koPerCount = 1.0f, koMaxTime = 6.0f;
        public float protectTime = 3.0f;
        public float limpStrength = 0.05f;

        [Header("넘어짐·기립")]
        public float fallTiltDeg = 60f, fallConfirmTime = 0.3f;
        public float downTime = 0.8f;
        public float getUpRamp = 0.8f;
        [Tooltip("기립 중 직립 torque 상한 = 지지력 × 이 값 (팔·무릎으로 바닥을 짚는 지렛대)")]
        public float getUpLever = 0.4f;
        public float getUpGiveUpTime = 2.5f;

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
        public readonly List<HeadHit> HeadHits = new List<HeadHit>();

        Vector3 facing = Vector3.forward;
        Vector3 headVelPrev;
        bool headContactPending;
        HeadHit pendingHit;
        float walkPhase, stateTimer, fallTimer, hitCooldown, protectTimer, regenTimer;
        readonly Hand[] hands = new Hand[2];

        class Hand
        {
            public Part upper, lower;
            public bool left, prev;
            public HandPhase phase;
            public float t;
            public FixedJoint grip;
            public Rigidbody gripTarget;
        }

        public HandPhase PhaseL => hands[0].phase;
        public HandPhase PhaseR => hands[1].phase;
        public int GripCount => (hands[0].grip != null ? 1 : 0) + (hands[1].grip != null ? 1 : 0);
        public bool IsGripping(ProtoFighter f)
        {
            foreach (var h in hands)
                if (h.grip != null && h.gripTarget != null && f.Body.Owns(h.gripTarget)) return true;
            return false;
        }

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
            var head = Body[Part.Head].gameObject.AddComponent<ProtoHead>();
            head.owner = this;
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

            UpdateBodyState(dt);
            float assist = State == BodyState.Standing ? 1f
                : State == BodyState.GettingUp ? Mathf.Clamp01(stateTimer / getUpRamp) : 0f;
            float muscle = State == BodyState.KO ? limpStrength : 1f;

            var hips = Body[Part.Hips];
            float g = -Physics.gravity.y;
            float M = Body.TotalMass;

            Grounded = Physics.Raycast(hips.position, Vector3.down, out var hit, Body.RestHipHeight + 0.35f,
                ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore);
            bool control = State == BodyState.Standing;
            float down = Grounded && control ? Mathf.Clamp01(-Input.pitch) : 0f;
            if (State == BodyState.GettingUp) down = 1f - assist; // 웅크린 자세에서 펴며 일어남

            Vector3 aimWorld = new Vector3(Input.aim.x, 0f, Input.aim.y);
            Vector3 moveWorld = control ? Vector3.ClampMagnitude(new Vector3(Input.move.x, 0f, Input.move.y), 1f) : Vector3.zero;
            Vector3 lookDir = aimWorld.sqrMagnitude > 0.01f ? aimWorld : moveWorld;
            if (control && lookDir.sqrMagnitude > 0.01f) facing = Vector3.RotateTowards(facing, lookDir.normalized, turnSpeed * dt, 0f);
            facing = Flat(facing);

            SupportN = 0f;
            TiltSaturation = 0f;
            Vector3 vCom = ComVelocity();
            if (Grounded && assist > 0f)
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
                Vector3 fH = (moveWorld * moveSpeed - vH) * (moveAccel * M);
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
                if (State == BodyState.GettingUp)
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
            if (Grounded)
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
            twist += UpdateHand(hands[0], control && Input.handL, dt, muscle);
            twist += UpdateHand(hands[1], control && Input.handR, dt, muscle);
            Drive(Part.Chest, Quaternion.Euler(crouchChestBend * down, Mathf.Clamp(twist, -torsoTwistDeg, torsoTwistDeg), 0f), muscle);
            Drive(Part.Head, Quaternion.identity, muscle);
        }

        // ───────────────────────── 몸 상태 (넘어짐·KO·기립) ─────────────────────────

        void UpdateBodyState(float dt)
        {
            stateTimer += dt;
            switch (State)
            {
                case BodyState.Standing:
                    fallTimer = Tilt > fallTiltDeg ? fallTimer + dt : 0f;
                    if (fallTimer >= fallConfirmTime) { SetState(BodyState.Down); FallCount++; }
                    break;
                case BodyState.Down:
                    if (stateTimer >= downTime) SetState(BodyState.GettingUp);
                    break;
                case BodyState.KO:
                    if (stateTimer >= LastKoDuration) { SetState(BodyState.GettingUp); protectTimer = protectTime; }
                    break;
                case BodyState.GettingUp:
                    bool up = Tilt < 30f && Body[Part.Hips].position.y - GroundY() > 0.6f;
                    if (up) { LastGetUpDuration = stateTimer; SetState(BodyState.Standing); GetUpCount++; }
                    else if (stateTimer >= getUpGiveUpTime) SetState(BodyState.Down);
                    break;
            }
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
            if (headContactPending && Rank(pendingHit) > Rank(h)) return; // 타격 > 상대 몸 > 기타
            if (headContactPending && Rank(pendingHit) == Rank(h) && pendingHit.relSpeed >= h.relSpeed) return;
            pendingHit = h;
            headContactPending = true;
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
                Stamina = Mathf.Max(0f, Stamina - punchStaminaCost);
                regenTimer = staminaRegenDelay;
            }
            h.t += dt;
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
            switch (h.phase)
            {
                case HandPhase.Windup:
                    // 위팔을 목표 방향(조금 아래)으로 먼저 세우고 팔꿈치를 접음 → 타격은 팔꿈치 신전 위주로 조준선을 따라감
                    DriveUpper(h, ArmTargetDir(h), windupDropDeg, punchStrength * armScale, 1f);
                    Drive(h.lower, Quaternion.Euler(-windupElbowDeg, 0f, 0f), punchStrength * armScale);
                    return side * torsoTwistDeg * 0.75f;
                case HandPhase.Strike:
                    AimArm(h, punchStrength * armScale, strikeDamperScale);
                    return -side * torsoTwistDeg;
                case HandPhase.Reach:
                    AimArm(h, reachStrength * armScale, 1f);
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

        /// <summary>어깨 → 목표 지점(입력 조준 + 약한 자동 조준) 방향 (월드)</summary>
        Vector3 ArmTargetDir(Hand h)
        {
            var chest = Body[Part.Chest];
            var upper = Body[h.upper];
            Vector3 shoulder = upper.transform.TransformPoint(Body.joints[(int)h.upper].anchor);
            Vector3 center = chest.position + Vector3.up * 0.21f; // 가슴 위쪽 중심선
            float p = Mathf.Clamp(Input.pitch, -1f, 1f) * aimPitchRangeDeg * Mathf.Deg2Rad;
            Vector3 aimDir = facing * Mathf.Cos(p) + Vector3.up * Mathf.Sin(p);
            Vector3 targetPt = center + aimDir * reach;
            if (autoAim && Opponent != null && Opponent.Body != null)
            {
                foreach (var part in new[] { Part.Head, Part.Chest })
                {
                    Vector3 pp = Opponent.Body[part].position + (part == Part.Head ? Vector3.up * headAimLift : Vector3.zero);
                    Vector3 v = pp - center;
                    if (Vector3.Angle(aimDir, v) <= autoAimConeDeg && v.magnitude <= reach + 0.35f)
                    {
                        targetPt = Vector3.Lerp(targetPt, pp, autoAimWeight);
                        break;
                    }
                }
            }
            return (targetPt - shoulder).normalized;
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
                maximumForce = Mathf.Max(1f, spring * jointCapRad),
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

    /// <summary>머리 접촉 감지 → ProtoFighter에 전달. 에디터 배치 테스트에서도 충돌 콜백을 받도록 ExecuteAlways</summary>
    [ExecuteAlways]
    public class ProtoHead : MonoBehaviour
    {
        public ProtoFighter owner;

        void OnCollisionEnter(Collision c) => Record(c, true);
        void OnCollisionStay(Collision c) => Record(c, false);

        void Record(Collision c, bool enter)
        {
            if (owner == null || owner.Body == null) return;
            if (c.rigidbody != null && owner.Body.Owns(c.rigidbody)) return;
            var attacker = c.rigidbody != null ? c.rigidbody.GetComponentInParent<ProtoFighter>() : null;
            bool fromFighter = attacker != null && attacker != owner;
            string by = c.rigidbody != null ? c.rigidbody.name : c.collider.name;
            owner.ReportHeadContact(new HeadHit
            {
                colImpulse = c.impulse.magnitude, relSpeed = c.relativeVelocity.magnitude, time = owner.SimTime,
                fromFighter = fromFighter, by = by, byArm = fromFighter && by.Contains("Arm"), enter = enter,
                byStrike = fromFighter && attacker.IsStrikingWith(c.rigidbody),
            });
        }
    }
}
