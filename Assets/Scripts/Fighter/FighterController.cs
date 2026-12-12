using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// Active Ragdoll 제어기. 균형·걷기·팔 뻗기·점프·기절을 규칙으로 처리한다.
    /// AI(또는 사람·봇)는 FighterInput(이동·잡기·점프)만 넘겨주면 된다.
    ///
    /// 균형은 Gang Beasts / Human: Fall Flat처럼 "외부 힘"으로 잡는다:
    ///  1) 엉덩이 호버 스프링: 바닥까지 거리를 재서 엉덩이를 일정 높이로 띄운다.
    ///  2) 직립 토크: 엉덩이·가슴을 바라보는 방향으로 세운다.
    ///  3) 머리 리프트: 머리 무게만큼 위로 당겨 고개가 처지지 않게 한다.
    /// 팔다리 관절 힘은 약하게 두어 흐물거리는 느낌을 낸다.
    /// </summary>
    public enum RuleSet { Physics, Stamina }

    [RequireComponent(typeof(Ragdoll))]
    public class FighterController : MonoBehaviour
    {
        [Header("Balance (가속도 단위)")]
        public float hoverSpring = 120f;
        public float hoverDamper = 14f;
        public float uprightSpring = 600f;
        public float uprightDamper = 40f;
        public float chestUprightSpring = 400f;
        public float chestUprightDamper = 25f;
        [Tooltip("머리 무게 대비 위로 당기는 힘 배율")]
        public float headLift = 1.0f;

        [Header("Movement")]
        public float moveSpeed = 2.5f;
        public float moveAccel = 12f;
        public float maxAccel = 30f;
        [Range(0, 1)] public float airControl = 0.3f;
        [Tooltip("초당 회전 각도 (라디안)")]
        public float turnSpeed = 8f;
        public float strideLength = 1.0f;
        public float jumpSpeed = 4f;
        public float jumpCooldown = 1.2f;
        [Tooltip("점프 한 번에 줄어드는 악력 (마구 뛰는 것 방지)")]
        public float jumpStaminaCost = 0.15f;

        [Header("Arms")]
        [Tooltip("armPitch = 0일 때 팔 각도 (90 = 수평)")]
        public float reachPitch = 95f;
        [Tooltip("armPitch = ±1일 때 위아래로 더 움직이는 각도")]
        public float reachPitchRange = 65f;
        public float armIdleStrength = 0.08f;
        public float armReachStrength = 1.6f;

        [Header("Crouch (팔을 아래로 뻗을 때)")]
        [Tooltip("armPitch = -1일 때 엉덩이를 낮추는 높이")]
        public float crouchDepth = 0.35f;
        public float crouchChestBend = 55f;
        public float crouchHipBend = 20f;

        [Header("Lift (잡고 팔을 들면 상대를 들어올림)")]
        [Tooltip("armPitch가 이 값 이상이면 잡은 상대를 들어올린다")]
        public float liftPitchThreshold = 0.4f;
        [Tooltip("들린 쪽의 균형(버티기·이동) 힘 배율")]
        public float liftBalanceFactor = 0.15f;
        [Tooltip("들린 쪽의 직립 힘 배율 (너무 낮으면 들리자마자 옆으로 눕는다)")]
        public float liftUprightFactor = 0.6f;
        [Tooltip("드는 쪽 엉덩이 높이 기준으로 상대 엉덩이를 이만큼까지만 들어올린다")]
        public float liftHeight = 0.45f;
        [Tooltip("상대를 잡고 있을 때 직립 힘 배율 (무게에 끌려 숙여지지 않게 버틴다)")]
        public float holdBraceFactor = 2f;
        [Tooltip("손 하나당 들린 상대 몸무게 대비 위로 받쳐주는 힘")]
        public float liftAssistPerHand = 0.45f;
        [Tooltip("들고 있을 때 손 하나당 추가로 줄어드는 악력 (초당)")]
        public float liftExtraDrainPerHand = 0.03f;
        [Tooltip("들린 상대가 버둥거리면(이동 입력) 추가로 줄어드는 악력 (초당)")]
        public float struggleDrain = 0.1f;

        [Header("Physics 모드: 팔 힘")]
        [Tooltip("무언가를 잡고 있을 때 팔 관절 힘 (매달려 턱걸이하기·상대 들기를 팔 힘으로 한다)")]
        public float gripArmStrength = 8f;
        [Tooltip("매달려 있을 때 팔을 끝까지 내리면(armPitch = -1) 이 각도까지 민다. 음수 = 몸 뒤쪽 (턱걸이 후 몸을 밀어 올리는 머슬업)")]
        public float hangPushPitch = -25f;
        [Tooltip("매달려서 팔을 내릴 때 상체를 앞으로 숙이는 각도 (가장자리 위로 몸을 넘긴다)")]
        public float hangLean = 50f;

        [Header("Hang & climb (가장자리 매달리기)")]
        public float climbUpSpeed = 6f;
        public float climbForwardSpeed = 2.5f;
        public float climbStaminaCost = 0.3f;

        [Header("Grip stamina (악력)")]
        [Tooltip("손 하나로 잡고 있을 때 초당 줄어드는 악력 (양손이면 2배)")]
        public float gripDrainPerHand = 0.12f;
        [Tooltip("잡지 않을 때 초당 회복량")]
        public float gripRegen = 0.35f;
        [Tooltip("악력이 바닥난 뒤 이만큼 회복해야 다시 잡을 수 있다")]
        public float gripRecoverThreshold = 0.35f;

        [Header("Skill: 박치기 (SkillsEnabled일 때)")]
        [Tooltip("준비 자세 시간 (초): 머리·가슴을 뒤로 젖힌 뒤 튀어나간다")]
        public float headbuttWindup = 0.25f;
        [Tooltip("준비 자세 때 머리를 뒤로 당기는 가속도 (m/s²). 가슴은 0.5배")]
        public float headbuttWindupPull = 35f;
        [Tooltip("머리에 주는 앞쪽 속도 (m/s)")]
        public float headbuttSpeed = 6f;
        [Tooltip("박치기 때 몸 전체에 주는 앞쪽 속도 (m/s)")]
        public float headbuttLunge = 5.5f;
        [Tooltip("튀어나간 뒤 0.25초 동안 머리에 계속 주는 앞쪽 가속도 (m/s²). 가슴은 0.6배")]
        public float headbuttPush = 90f;
        [Tooltip("맞은 상대 몸 전체에 주는 밀려나는 속도 (m/s)")]
        public float headbuttKnockback = 4f;
        public float headbuttCooldown = 2f;
        [Tooltip("이 시간 안에 머리가 상대 몸에 부딪히면 상대가 기절한다")]
        public float headbuttActiveTime = 0.4f;
        [Tooltip("머리가 이 상대 속도 이상으로 부딪혀야 기절")]
        public float headbuttHitSpeed = 2.5f;
        public float headbuttKoDuration = 1.0f;
        [Tooltip("스태미나 O 규칙에서 박치기 1번에 드는 스태미나")]
        public float headbuttStaminaCost = 0.2f;
        [Header("Skill: 펀치 + 기절 게이지")]
        [Tooltip("주먹(아래팔)에 주는 앞쪽 속도 (m/s)")]
        public float punchSpeed = 9f;
        public float punchCooldown = 0.5f;
        [Tooltip("이 시간 안에 주먹이 상대 몸에 닿으면 맞은 것")]
        public float punchActiveTime = 0.2f;
        public float punchHitSpeed = 2f;
        [Tooltip("펀치 1번에 쌓이는 상대 기절 게이지 (1이 되면 기절)")]
        public float punchStun = 0.35f;
        [Tooltip("맞은 상대 가슴에 주는 밀려나는 속도 (m/s)")]
        public float punchKnockback = 1.5f;
        public float punchStaminaCost = 0.08f;
        [Tooltip("기절 게이지가 가득 찼을 때 기절 시간 (초)")]
        public float stunKoDuration = 1.5f;
        [Tooltip("기절 게이지가 초당 줄어드는 양")]
        public float stunDecay = 0.15f;
        [Tooltip("스킬 모드에서 스태미나 회복 속도 배율")]
        public float skillRegenMult = 0.5f;
        /// <summary>스킬(박치기·펀치) 사용 가능 여부 (모든 파이터 공통). 기본 꺼짐</summary>
        public static bool SkillsEnabled;
        /// <summary>타격 이펙트용 알림 (위치, 방향, 종류: 0 펀치 1 박치기 2 기절 게이지 가득). 게임에서만 구독</summary>
        public static System.Action<Vector3, Vector3, int> OnHit;

        [Header("Knockout")]
        [Tooltip("머리에 이 속도 이상으로 상대 몸이 부딪히면 기절")]
        public float koImpactSpeed = 7f;
        public float koDuration = 1.2f;
        public float recoverTime = 0.6f;

        [Tooltip("끄면 FixedUpdate에서 자동으로 돌지 않는다 (테스트·외부 스텝용)")]
        public bool autoStep = true;

        public IFighterInputSource InputSource { get; set; }
        public FighterInput LastInput { get; private set; }
        public Ragdoll Body { get; private set; }
        public HandGrabber LeftHand { get; private set; }
        public HandGrabber RightHand { get; private set; }
        public bool IsGrounded { get; private set; }
        /// <summary>1 = 정상, 0 = 기절(완전히 흐물). 균형·근육 힘에 곱해진다.</summary>
        public float Consciousness { get; private set; } = 1f;
        public Vector3 Facing => facing;
        public bool IsKnockedOut => koTimer > 0f;
        /// <summary>악력 0~1. 잡고 있으면 줄고, 0이 되면 손이 풀린다.</summary>
        public float Stamina { get; private set; } = 1f;
        /// <summary>
        /// 게임 규칙 모드 (모든 파이터 공통).
        ///  Physics: 원작(휴먼 폴 플랫·갱비스트)처럼 추가 룰 없이 물리만 — 악력 무한, 들기·기어오르기 모두 팔 힘으로,
        ///           잡은 손은 세게 당겨지면 빠진다.
        ///  Stamina: 악력 게이지 + 들기 보조 + 점프 기어오르기 (기존 학습 모델들이 이 규칙으로 학습됨).
        /// </summary>
        public static RuleSet Rules = RuleSet.Stamina;
        public static bool PhysicsOnly => Rules == RuleSet.Physics;
        /// <summary>악력이 바닥나서 다시 잡을 수 없는 상태</summary>
        public bool IsExhausted { get; private set; }

        /// <summary>상대에게 들려 있는 상태 (균형 힘이 약해진다)</summary>
        public bool IsLifted => liftedTimer > 0f;
        /// <summary>바닥·가장자리를 잡고 공중에 매달린 상태</summary>
        public bool IsHanging { get; private set; }

        Vector3 facing = Vector3.forward;
        float liftedTimer;
        float grabBlockTimer;
        // 기어오르기 2단계: 먼저 위로 솟고, 가장자리 높이를 넘으면 안쪽으로 밀어준다
        float climbTimer;
        float climbBoostTimer;
        float climbLedgeY;
        Vector3 climbDir;
        float walkPhase;
        float jumpTimer;
        float headbuttTimer, headbuttCooldownTimer, headbuttWindupTimer;
        /// <summary>박치기 준비 자세 중인지</summary>
        public bool IsWindingUp => headbuttWindupTimer > 0f;
        public bool HeadbuttReady => headbuttCooldownTimer <= 0f;
        public bool PunchReady => punchCooldownTimer <= 0f;
        float punchTimer, punchCooldownTimer;
        bool punchRight;
        Vector3 punchDir;
        /// <summary>테스트용: 이번 펀치의 주먹 최고 속도</summary>
        public float LastPunchMaxSpeed { get; private set; }
        Rigidbody punchFist;
        /// <summary>기절 게이지 (0~1). 펀치를 맞으면 쌓이고, 1이 되면 기절한다</summary>
        public float Stun { get; private set; }
        public int PunchCount { get; private set; }
        public int PunchHits { get; private set; }
        public int PunchHitsTaken { get; private set; }
        public int HeadbuttHitsTaken { get; private set; }
        internal FighterController StatsOpponent { get; set; }
        public int GrabTries { get; private set; }
        public float GrabHoldSeconds { get; private set; }
        bool prevGrabLeft, prevGrabRight;
        public int StunKOs { get; private set; }

        /// <summary>기절 게이지를 쌓는다. 가득 차면 기절(잡은 손이 풀림)하고 게이지는 0이 된다.</summary>
        public void AddStun(float amount)
        {
            Stun += amount;
            if (Stun >= 1f)
            {
                Stun = 0f; StunKOs++; KnockOut(stunKoDuration);
                OnHit?.Invoke(Body[Part.Head].position + Vector3.up * 0.3f, Vector3.up, 2);
            }
        }

        void CheckPunchHit()
        {
            if (punchFist.linearVelocity.magnitude < punchHitSpeed) return;
            // 아래팔 중심에서 주먹 쪽(앞)으로 조금 나간 지점을 검사한다
            int n = Physics.OverlapSphereNonAlloc(punchFist.worldCenterOfMass + punchDir * 0.15f, 0.22f, hbHits, ~0, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                var rb = hbHits[k].attachedRigidbody;
                if (rb == null || Owns(rb)) continue;
                var other = rb.GetComponentInParent<FighterController>();
                if (other == null || other == this) continue;
                punchTimer = 0f;
                PunchHits++;
                other.PunchHitsTaken++;
                Vector3 d = Flat(other.Body[Part.Chest].position - Body[Part.Chest].position);
                other.Body[Part.Chest].AddForce(d * punchKnockback, ForceMode.VelocityChange);
                OnHit?.Invoke(punchFist.worldCenterOfMass + punchDir * 0.2f, punchDir, 0);
                other.AddStun(punchStun);
                return;
            }
        }
        Vector3 headbuttDir;
        /// <summary>박치기 판정 시간 중인지</summary>
        public bool IsHeadbutting => headbuttTimer > 0f;
        /// <summary>박치기 횟수 / 박치기로 상대를 기절시킨 횟수 (통계용, 라운드마다 0)</summary>
        public int HeadbuttCount { get; private set; }
        public int HeadbuttHits { get; private set; }

        /// <summary>박치기가 상대 몸에 맞았을 때 (HeadImpact가 부른다). 한 번 맞히면 판정이 끝난다.</summary>
        static readonly Collider[] hbHits = new Collider[16];
        /// <summary>박치기 판정: 머리 주변(반지름 0.3m)에 상대 몸이 있고 머리가 충분히 빠르면 맞은 것으로 본다.
        /// (이미 몸이 닿아 있으면 충돌 시작 이벤트가 안 나서, 겹침 검사로 판정한다)</summary>
        void CheckHeadbuttHit()
        {
            var head = Body[Part.Head];
            if (head.linearVelocity.magnitude < headbuttHitSpeed) return;
            int n = Physics.OverlapSphereNonAlloc(head.position, 0.3f, hbHits, ~0, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                var rb = hbHits[k].attachedRigidbody;
                if (rb == null || Owns(rb)) continue;
                var other = rb.GetComponentInParent<FighterController>();
                if (other != null && other != this) { OnHeadbuttHit(other); return; }
            }
        }

        public void OnHeadbuttHit(FighterController target)
        {
            headbuttTimer = 0f;
            HeadbuttHits++;
            target.HeadbuttHitsTaken++;
            target.KnockOut(headbuttKoDuration);
            OnHit?.Invoke(Body[Part.Head].position + headbuttDir * 0.15f, headbuttDir, 1);
            foreach (var rb in target.Body.bodies)
                if (rb != null) rb.AddForce(headbuttDir * headbuttKnockback + Vector3.up * 1f, ForceMode.VelocityChange);
        }
        float koTimer;
        const int GroundMask = ~((1 << Ragdoll.FighterLayer) | (1 << Spinner.Layer));

        /// <summary>Ragdoll을 만든 직후 한 번 호출한다.</summary>
        public void Init()
        {
            Body = GetComponent<Ragdoll>();
            LeftHand = Body[Part.LowerArmL].gameObject.AddComponent<HandGrabber>();
            RightHand = Body[Part.LowerArmR].gameObject.AddComponent<HandGrabber>();
            LeftHand.owner = this;
            RightHand.owner = this;
            var head = Body[Part.Head].gameObject.AddComponent<HeadImpact>();
            head.owner = this;
            facing = Flat(transform.forward);
        }

        void FixedUpdate()
        {
            if (autoStep && Body != null) Step(Time.fixedDeltaTime);
        }

        public void Step(float dt)
        {
            var input = InputSource != null ? InputSource.ReadInput() : default;
            LastInput = input;
            if (StatsOpponent != null)
            {
                if (input.grabLeft && !prevGrabLeft) GrabTries++;
                if (input.grabRight && !prevGrabRight) GrabTries++;
                prevGrabLeft = input.grabLeft;
                prevGrabRight = input.grabRight;
                if (LeftHand.GrabbedFighter == StatsOpponent || RightHand.GrabbedFighter == StatsOpponent)
                    GrabHoldSeconds += dt;
            }

            // ── 의식(기절) ──
            if (koTimer > 0f) { koTimer -= dt; Consciousness = 0f; }
            else Consciousness = Mathf.MoveTowards(Consciousness, 1f, dt / recoverTime);
            float c = Consciousness;
            if (liftedTimer > 0f) liftedTimer -= dt;
            if (grabBlockTimer > 0f) grabBlockTimer -= dt;
            // Physics 모드: 들려 있으면 발이 떠서 버티는 힘이 저절로 꺼지므로 별도 약화 룰이 없다
            if (PhysicsOnly) liftedTimer = IsHeldByOpponent() && !IsGrounded ? 0.06f : 0f;
            // 균형 힘 배율: 기절하면 0, (악력 모드) 들려 있으면 크게 약해진다
            float b = c * (IsLifted && !PhysicsOnly ? liftBalanceFactor : 1f);


            var hips = Body[Part.Hips];
            var chest = Body[Part.Chest];
            var head = Body[Part.Head];
            float g = -Physics.gravity.y;

            // ── 1) 엉덩이 호버 스프링 ──
            IsGrounded = Physics.Raycast(hips.position, Vector3.down, out var hit,
                Body.RestHipHeight + 0.35f, GroundMask, QueryTriggerInteraction.Ignore);

            // 땅에 서서 팔을 아래로 뻗으면 몸을 숙이고 무릎을 굽힌다 (바닥·쓰러진 상대 잡기)
            bool reachingAny = (input.grabLeft || input.grabRight) && !IsExhausted && c > 0.5f;
            float down = reachingAny && IsGrounded ? Mathf.Clamp01(-input.armPitch) : 0f;
            if (IsGrounded && b > 0f)
            {
                float targetHeight = Body.RestHipHeight - crouchDepth * down;
                float err = targetHeight - hit.distance;
                float accel = g + hoverSpring * err - hoverDamper * hips.linearVelocity.y;
                accel = Mathf.Clamp(accel, 0f, 3f * g);
                Vector3 hover = Vector3.up * (accel * Body.TotalMass * b);
                hips.AddForce(hover, ForceMode.Force);
                // 작용·반작용: 몸을 띄우는 만큼 밟고 선 바닥을 누른다 (기울어지는 경기장이 무게를 느끼게)
                var groundRb = hit.rigidbody;
                if (groundRb != null && !groundRb.isKinematic) groundRb.AddForceAtPosition(-hover, hit.point, ForceMode.Force);
            }

            // ── 바라보는 방향 ──
            Vector3 moveWorld = Vector3.ClampMagnitude(new Vector3(input.move.x, 0f, input.move.y), 1f);
            // 조준 방향이 있으면 그쪽을, 없으면 이동 방향을 바라본다.
            Vector3 aimWorld = new Vector3(input.aim.x, 0f, input.aim.y);
            Vector3 lookDir = aimWorld.sqrMagnitude > 0.01f ? aimWorld : moveWorld;
            if (lookDir.sqrMagnitude > 0.01f && c > 0.3f)
                facing = Vector3.RotateTowards(facing, lookDir.normalized, turnSpeed * dt, 0f);
            facing = Flat(facing);

            // ── 2) 직립 토크 ──
            Quaternion targetRot = Quaternion.LookRotation(facing, Vector3.up);
            // Physics 모드: 매달려서 팔을 내리면(턱걸이) 상체를 앞으로 숙여 가장자리 위로 넘긴다
            if (PhysicsOnly && IsHanging && input.armPitch < 0f)
                targetRot *= Quaternion.Euler(hangLean * Mathf.Clamp01(-input.armPitch), 0f, 0f);
            float dampScale = Mathf.Max(b, 0.3f);
            // 들려 있어도 몸통은 어느 정도 세운다. 상대를 잡고 있으면 그 무게에 숙여지지 않게 더 세게 버틴다.
            float bu = c * (IsLifted && !PhysicsOnly ? liftUprightFactor : 1f);
            bool holdingFighter = LeftHand.GrabbedFighter != null || RightHand.GrabbedFighter != null;
            float brace = holdingFighter && !IsLifted ? holdBraceFactor : 1f;
            dampScale = Mathf.Max(bu, 0.3f) * Mathf.Sqrt(brace);
            ApplyOrientationPD(hips, targetRot * Quaternion.Euler(crouchHipBend * down, 0f, 0f), uprightSpring * bu * brace, uprightDamper * dampScale);
            ApplyOrientationPD(chest, targetRot * Quaternion.Euler(crouchChestBend * down, 0f, 0f), chestUprightSpring * bu * brace, chestUprightDamper * dampScale);

            // ── 3) 머리 리프트 ──
            head.AddForce(Vector3.up * (g * head.mass * headLift * c), ForceMode.Force);

            // ── 이동 ──
            Vector3 vel = hips.linearVelocity;
            Vector3 velH = new Vector3(vel.x, 0f, vel.z);
            Vector3 acc = Vector3.ClampMagnitude((moveWorld * moveSpeed - velH) * moveAccel, maxAccel);
            // 기어오르는 중에는 공중 제동을 꺼서 가장자리 안쪽으로 날아가게 한다
            float control = (IsGrounded ? 1f : (climbBoostTimer > 0f ? 0f : airControl)) * b;
            hips.AddForce(acc * (Body.TotalMass * 0.6f * control), ForceMode.Force);
            chest.AddForce(acc * (Body.TotalMass * 0.4f * control), ForceMode.Force);

            // ── 다리: 절차적 걷기 ──
            float speed = velH.magnitude;
            float speed01 = Mathf.Clamp01(speed / moveSpeed);
            walkPhase = (walkPhase + dt * speed * Mathf.PI * 2f / strideLength) % (Mathf.PI * 2f);
            float swing = Mathf.Sin(walkPhase);
            float lift = Mathf.Cos(walkPhase);
            if (IsGrounded)
            {
                float amp = 45f * speed01;
                float crouchThigh = -60f * down, crouchKnee = 100f * down;
                SetLeg(Part.UpperLegL, Part.LowerLegL, crouchThigh - amp * swing, crouchKnee + amp * 1.3f * Mathf.Max(0f, lift), c);
                SetLeg(Part.UpperLegR, Part.LowerLegR, crouchThigh + amp * swing, crouchKnee + amp * 1.3f * Mathf.Max(0f, -lift), c);
            }
            else
            {
                // 공중: 다리를 살짝 접는다
                SetLeg(Part.UpperLegL, Part.LowerLegL, -30f, 60f, c);
                SetLeg(Part.UpperLegR, Part.LowerLegR, -30f, 60f, c);
            }

            // ── 몸통 ──
            Body.SetDrive(Part.Chest, Quaternion.Euler((crouchChestBend - crouchHipBend) * down, 0f, 0f), c);
            Body.SetDrive(Part.Head, Quaternion.identity, c);

            // ── 팔: 잡기 버튼 = 팔을 앞으로 뻗기 (Human: Fall Flat 방식) ──
            float armSwing = 25f * speed01 * swing;
            UpdateStamina(dt);
            float ap = Mathf.Clamp(input.armPitch, -1f, 1f);
            float pitch = reachPitch + ap * reachPitchRange;
            // Physics 모드에서 매달려 있으면 팔을 몸 뒤쪽까지 밀어 내려 몸을 가장자리 위로 올린다
            if (PhysicsOnly && IsHanging && ap < 0f) pitch = Mathf.Lerp(reachPitch, hangPushPitch, -ap);
            bool canGrab = !IsExhausted && grabBlockTimer <= 0f;
            SetArm(Part.UpperArmL, Part.LowerArmL, LeftHand, input.grabLeft && canGrab, pitch, armSwing, c);
            SetArm(Part.UpperArmR, Part.LowerArmR, RightHand, input.grabRight && canGrab, pitch, -armSwing, c);
            LeftHand.ValidateWorldGrip();
            RightHand.ValidateWorldGrip();

            // ── 들어올리기: 상대를 잡은 채 팔을 위로 ── (Physics 모드는 팔 힘만으로 든다)
            if (!PhysicsOnly && input.armPitch >= liftPitchThreshold && c > 0.5f)
            {
                bool struggling = false;
                int liftingHands = LiftWith(LeftHand, g, ref struggling) + LiftWith(RightHand, g, ref struggling);
                float extra = liftExtraDrainPerHand * liftingHands + (struggling ? struggleDrain : 0f);
                Stamina = Mathf.Clamp01(Stamina - extra * dt);
            }

            IsHanging = !IsGrounded && (LeftHand.IsGrabbingWorld || RightHand.IsGrabbingWorld);

            if (climbBoostTimer > 0f) climbBoostTimer = IsGrounded ? 0f : climbBoostTimer - dt;
            if (climbTimer > 0f)
            {
                climbTimer -= dt;
                if (hips.position.y > climbLedgeY + 0.3f)
                {
                    foreach (var rb in Body.bodies) rb.AddForce(climbDir * climbForwardSpeed, ForceMode.VelocityChange);
                    climbTimer = 0f;
                    climbBoostTimer = 0.6f;
                }
            }

            // ── 스킬: 박치기 ── 머리·가슴을 바라보는 방향으로 튕긴다. 머리가 상대 몸에 세게 닿으면 상대 기절 (HeadImpact)
            if (headbuttTimer > 0f) headbuttTimer -= dt;
            if (headbuttCooldownTimer > 0f) headbuttCooldownTimer -= dt;
            if (SkillsEnabled && input.headbutt && headbuttCooldownTimer <= 0f && c > 0.8f && !IsLifted
                && (PhysicsOnly || Stamina >= headbuttStaminaCost))
            {
                // 준비 자세 시작: 방향을 정해 두고 머리·가슴을 뒤로 젖힌다
                headbuttDir = Flat(facing);
                headbuttWindupTimer = headbuttWindup;
                headbuttCooldownTimer = headbuttCooldown;
                HeadbuttCount++;
                if (!PhysicsOnly) Stamina = Mathf.Clamp01(Stamina - headbuttStaminaCost);
            }
            if (headbuttWindupTimer > 0f)
            {
                head.AddForce(-headbuttDir * headbuttWindupPull, ForceMode.Acceleration);
                chest.AddForce(-headbuttDir * (headbuttWindupPull * 0.5f), ForceMode.Acceleration);
                headbuttWindupTimer -= dt;
                if (headbuttWindupTimer <= 0f && c > 0.5f)
                {
                    // 튀어나가기: 몸 전체가 앞으로 돌진하고, 머리는 더 빠르게 내민다
                    foreach (var rb in Body.bodies) if (rb != null) rb.AddForce(headbuttDir * headbuttLunge, ForceMode.VelocityChange);
                    head.AddForce(headbuttDir * headbuttSpeed + Vector3.up * 0.5f, ForceMode.VelocityChange);
                    headbuttTimer = headbuttActiveTime;
                }
            }
            if (headbuttTimer > 0f)
            {
                // 처음 0.25초 동안 머리와 가슴을 계속 앞으로 민다 (균형 제어가 몸을 제자리로 당기는 것을 이기도록)
                if (headbuttTimer > headbuttActiveTime - 0.25f)
                {
                    head.AddForce(headbuttDir * headbuttPush, ForceMode.Acceleration);
                    chest.AddForce(headbuttDir * (headbuttPush * 0.6f), ForceMode.Acceleration);
                }
                CheckHeadbuttHit();
            }

            // ── 스킬: 펀치 ── 팔을 번갈아 앞으로 뻗는다. 맞히면 상대 기절 게이지가 쌓인다
            if (Stun > 0f) Stun = Mathf.Max(0f, Stun - stunDecay * dt);
            if (punchTimer > 0f) punchTimer -= dt;
            if (punchCooldownTimer > 0f) punchCooldownTimer -= dt;
            if (SkillsEnabled && input.punch && punchCooldownTimer <= 0f && c > 0.8f && !IsLifted && !IsWindingUp
                && (PhysicsOnly || Stamina >= punchStaminaCost))
            {
                punchRight = !punchRight;
                punchFist = Body[punchRight ? Part.LowerArmR : Part.LowerArmL];
                var upper = Body[punchRight ? Part.UpperArmR : Part.UpperArmL];
                Vector3 pd = Flat(facing);
                punchDir = pd;
                LastPunchMaxSpeed = 0f;
                punchFist.AddForce(pd * punchSpeed + Vector3.up * 0.5f, ForceMode.VelocityChange);
                upper.AddForce(pd * (punchSpeed * 0.5f), ForceMode.VelocityChange);
                chest.AddForce(pd * 1.5f, ForceMode.VelocityChange);
                punchTimer = punchActiveTime;
                punchCooldownTimer = punchCooldown;
                PunchCount++;
                if (!PhysicsOnly) Stamina = Mathf.Clamp01(Stamina - punchStaminaCost);
            }
            if (punchTimer > 0f && punchFist != null)
            {
                if (punchTimer > punchActiveTime - 0.1f) punchFist.AddForce(punchDir * 80f, ForceMode.Acceleration);
                LastPunchMaxSpeed = Mathf.Max(LastPunchMaxSpeed, punchFist.linearVelocity.magnitude);
                CheckPunchHit();
            }

            // ── 점프 ──
            jumpTimer -= dt;
            if (input.jump && jumpTimer <= 0f && c > 0.8f && !IsLifted)
            {
                if (IsGrounded && Stamina >= jumpStaminaCost)
                {
                    foreach (var rb in Body.bodies) rb.AddForce(Vector3.up * jumpSpeed, ForceMode.VelocityChange);
                    jumpTimer = jumpCooldown;
                    Stamina -= jumpStaminaCost;
                }
                else if (IsHanging && PhysicsOnly && FeetTouchWall())
                {
                    // Physics 모드: 발로 벽을 차면서 손을 놓고 뛰어오른다. 힘은 땅 점프와 같고,
                    // 가장자리 안쪽으로 들어가는 건 일반 공중 이동(이동 키)으로 해야 한다.
                    LeftHand.Release();
                    RightHand.Release();
                    grabBlockTimer = 0.25f; // 뛰는 순간 같은 가장자리를 다시 잡지 않게
                    foreach (var rb in Body.bodies) rb.AddForce(Vector3.up * jumpSpeed, ForceMode.VelocityChange);
                    jumpTimer = jumpCooldown;
                }
                else if (IsHanging && !PhysicsOnly && Stamina > 0.05f)
                {
                    // 기어오르기: 잡은 지점 쪽 위로 몸을 튕겨 올린다
                    Vector3 anchor = LeftHand.IsGrabbingWorld ? LeftHand.WorldAnchor : RightHand.WorldAnchor;
                    Vector3 toAnchor = anchor - hips.position;
                    toAnchor.y = 0f;
                    climbDir = toAnchor.sqrMagnitude > 1e-4f ? toAnchor.normalized : facing;
                    climbLedgeY = anchor.y;
                    climbTimer = 1f;
                    climbBoostTimer = 1f;
                    LeftHand.Release();
                    RightHand.Release();
                    grabBlockTimer = 0.35f; // 올라가는 도중 가장자리를 다시 잡지 않게
                    // 1단계: 벽에서 살짝 떨어지며 위로 솟는다 (안쪽으로 미는 건 가장자리를 넘은 뒤)
                    Vector3 v = Vector3.up * climbUpSpeed - climbDir * 0.3f;
                    foreach (var rb in Body.bodies) rb.AddForce(v - rb.linearVelocity, ForceMode.VelocityChange);
                    Stamina = Mathf.Clamp01(Stamina - climbStaminaCost);
                    jumpTimer = jumpCooldown;
                }
            }
        }

        /// <summary>다리(종아리)가 벽 같은 고정 물체에 닿아 있는지 (벽 차기용). 종아리 반지름 0.1 + 여유 0.2</summary>
        bool FeetTouchWall() =>
            Physics.CheckSphere(Body[Part.LowerLegL].position, 0.3f, GroundMask, QueryTriggerInteraction.Ignore) ||
            Physics.CheckSphere(Body[Part.LowerLegR].position, 0.3f, GroundMask, QueryTriggerInteraction.Ignore);

        int LiftWith(HandGrabber hand, float g, ref bool struggling)
        {
            var victim = hand.GrabbedFighter;
            if (victim == null || victim == this) return 0;
            victim.liftedTimer = 0.06f;
            // 잡은 부위(팔 등)가 아니라 몸 중심을 받쳐 올린다 — 팔만 늘어나고 몸은 가라앉는 걸 막는다
            // 목표 높이(드는 쪽 엉덩이 + liftHeight)에 가까워질수록 받쳐주는 힘을 줄인다 — 머리 위로 치솟지 않게
            float targetY = Body[Part.Hips].position.y + liftHeight;
            float k = Mathf.Clamp01((targetY - victim.Body[Part.Hips].position.y) / 0.25f);
            Vector3 assist = Vector3.up * (victim.Body.TotalMass * g * liftAssistPerHand * k);
            victim.Body[Part.Hips].AddForce(assist * 0.5f, ForceMode.Force);
            victim.Body[Part.Chest].AddForce(assist * 0.5f, ForceMode.Force);
            if (victim.LastInput.move.sqrMagnitude > 0.25f) struggling = true;
            return 1;
        }

        void UpdateStamina(float dt)
        {
            if (PhysicsOnly) { Stamina = 1f; IsExhausted = false; return; }
            int holding = (LeftHand.IsGrabbing ? 1 : 0) + (RightHand.IsGrabbing ? 1 : 0);
            if (holding > 0) Stamina -= gripDrainPerHand * holding * dt;
            else Stamina += gripRegen * (SkillsEnabled ? skillRegenMult : 1f) * dt;
            Stamina = Mathf.Clamp01(Stamina);

            if (Stamina <= 0f) IsExhausted = true;               // 바닥나면 손이 풀린다 (SetArm에서 reach = false)
            else if (IsExhausted && Stamina >= gripRecoverThreshold) IsExhausted = false;
        }

        void SetLeg(Part upper, Part lower, float thighPitch, float kneeBend, float strength)
        {
            // 허벅지: -X 회전 = 앞으로.  무릎: +X 회전 = 종아리가 뒤로 접힘.
            Body.SetDrive(upper, Quaternion.Euler(thighPitch, 0f, 0f), strength);
            Body.SetDrive(lower, Quaternion.Euler(kneeBend, 0f, 0f), strength);
        }

        void SetArm(Part upper, Part lower, HandGrabber hand, bool reach, float pitch, float idleSwing, float c)
        {
            hand.wantGrab = reach && c > 0.5f;
            if (!hand.wantGrab) hand.Release();
            else hand.TryGrabNearby();
            if (reach)
            {
                // Physics 모드: 잡고 있는 팔은 힘을 준다 (턱걸이·들기). 악력 모드는 기존 힘 그대로.
                float s = (PhysicsOnly && hand.IsGrabbing ? gripArmStrength : armReachStrength) * c;
                Body.SetDrive(upper, Quaternion.Euler(-pitch, 0f, 0f), s);
                Body.SetDrive(lower, Quaternion.identity, s);
            }
            else
            {
                Body.SetDrive(upper, Quaternion.Euler(idleSwing, 0f, 0f), armIdleStrength * c);
                Body.SetDrive(lower, Quaternion.Euler(-15f, 0f, 0f), armIdleStrength * c);
            }
        }

        static void ApplyOrientationPD(Rigidbody rb, Quaternion target, float kp, float kd)
        {
            Quaternion delta = target * Quaternion.Inverse(rb.rotation);
            if (delta.w < 0f) { delta.x = -delta.x; delta.y = -delta.y; delta.z = -delta.z; delta.w = -delta.w; }
            delta.ToAngleAxis(out float angleDeg, out Vector3 axis);
            Vector3 torque = -rb.angularVelocity * kd;
            if (angleDeg > 0.01f && !float.IsInfinity(axis.x) && !float.IsNaN(axis.x))
                torque += axis.normalized * (angleDeg * Mathf.Deg2Rad * kp);
            rb.AddTorque(torque, ForceMode.Acceleration);
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }

        public void KnockOut(float duration = -1f)
        {
            koTimer = Mathf.Max(koTimer, duration > 0f ? duration : koDuration);
            LeftHand.Release();
            RightHand.Release();
        }

        public bool Owns(Rigidbody rb) => Body != null && Body.Owns(rb);

        /// <summary>상대 손이 내 몸을 잡고 있는지</summary>
        bool IsHeldByOpponent()
        {
            if (heldBy.Count == 0) return false;
            heldBy.RemoveWhere(h => h == null || h.GrabbedFighter != this);
            return heldBy.Count > 0;
        }
        internal readonly System.Collections.Generic.HashSet<HandGrabber> heldBy = new System.Collections.Generic.HashSet<HandGrabber>();

        /// <summary>라운드·에피소드 시작 시 자세·상태를 초기화한다.</summary>
        public void ResetFighter(Vector3 position, Quaternion rotation)
        {
            LeftHand.Release();
            RightHand.Release();
            Body.ResetPose(position, rotation);
            facing = Flat(rotation * Vector3.forward);
            Consciousness = 1f;
            Stamina = 1f;
            IsExhausted = false;
            liftedTimer = 0f;
            grabBlockTimer = 0f;
            climbTimer = 0f;
            climbBoostTimer = 0f;
            IsHanging = false;
            koTimer = 0f;
            jumpTimer = 0f;
            headbuttTimer = headbuttCooldownTimer = headbuttWindupTimer = 0f;
            HeadbuttCount = HeadbuttHits = 0;
            punchTimer = punchCooldownTimer = 0f;
            Stun = 0f;
            PunchCount = PunchHits = StunKOs = 0;
            PunchHitsTaken = HeadbuttHitsTaken = 0;
            GrabTries = 0;
            GrabHoldSeconds = 0f;
            prevGrabLeft = prevGrabRight = false;
            LeftHand.RoundOpponentGrabs = RightHand.RoundOpponentGrabs = 0;
            walkPhase = 0f;
        }
    }
}
