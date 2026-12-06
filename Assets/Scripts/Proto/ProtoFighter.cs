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
        /// <summary>점프 · 발차기(공중 시 드롭킥) · 박치기</summary>
        public bool jump, kick, headbutt;
    }

    public enum StrikeKind { None, Punch, Kick, Headbutt }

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
        public float relSpeed, normalSpeed, impactDv, time;
        public string by;
        /// <summary>상대 팔(UpperArm/LowerArm)에 의한 접촉</summary>
        public bool byArm;
        public bool fromFighter;
        public ProtoFighter attacker;
        public Rigidbody byBody;
        public Vector3 hitDir;
        /// <summary>상대 주먹(LowerArm)·발(LowerLeg)·머리(Head)가 타격 단계일 때의 접촉 = 피해 대상</summary>
        public bool byStrike;
        public StrikeKind strikeKind;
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
        [Tooltip("직립 torque 상한 배율 (상한 = 지지력 × 지지 영역 반폭 × 이 값). 1 = 발로 낼 수 있는 만큼만")]
        public float uprightCapScale = 1f;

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
        public float targetRange = 1.55f;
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
        public float liftMaxG = 2.5f;
        [Tooltip("목표: 잡은 대상이 내 발 중앙 기준 이 높이·앞 거리에 (m). 사람은 무게중심, 고정물은 잡은 점")]
        public float liftHeight = 2.0f, liftForward = 0.25f;
        [Tooltip("대상이 내 수직면 앞으로 이 거리보다 가까우면 뒤로 미는 성분 차단 (m)")]
        public float liftMinAhead = 0.15f;
        public float liftKp = 70f, liftKd = 14f;
        [Tooltip("드는 동안 추가 스태미나 소모 (/s)")]
        public float liftStaminaDrain = 0.1f;
        [Tooltip("들기 추가 스태미나 소모 (liftStaminaDrain). 기본 끔: 잡기 손별 소모만 적용, 들기·걷기 자체는 소모 없음")]
        public bool staminaWhileLifting = false;


        [Header("잡기")]
        public float grabRadius = 0.16f;
        [Tooltip("잡기 유지 시 손끝에서 이 거리 안의 상대 몸 최근접점으로 팔을 끌어당김 (Gang Beasts 'attraction distances')")]
        public float grabAttractDist = 0.35f;
        public float gripBreakForce = 1500f;

        [Header("스태미나 (잡는 힘 전용)")]
        public float staminaDrainPerHand = 0.07f;
        public float staminaRegen = 0.35f;
        public float staminaRegenDelay = 0.5f;
        public float regrabThreshold = 0.3f;

        [Header("KO")]
        [Tooltip("뉴턴 법선 충돌: 접촉 법선 속도 v_n >= koMinRelSpeed일 때 Δv = v_n·m_other/(m_me+m_other)로 피해 계산")]
        public float koMinRelSpeed = 3.6f, koImpulseMin = 0.35f;
        [Tooltip("한 대 누적 = (Δv − koImpulseMin) / 이값")]
        public float koImpulseScale = 5.0f;
        public float concussionDecay = 0.05f;
        [Tooltip("KO 시간 = 기본 + 횟수당 추가 (상한)")]
        public float koBaseTime = 5.0f, koPerCount = 1.5f, koMaxTime = 9.0f;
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
        /// <summary>상위 계층(사람·ProtoBot·고수준 RL) 입력. DirectPose == false일 때 사용</summary>
        public ProtoInput Input;
        /// <summary>true = 상위 ProtoInput 타이머·시퀀스를 건너뛰고 TargetPose를 하위 물리 계층에 직접 전달</summary>
        public bool DirectPose;
        /// <summary>하위 물리 계층 목표 자세 (DirectPose == true일 때 사용)</summary>
        public PoseTarget TargetPose;
        /// <summary>직전 스텝에 하위 물리 계층이 실행한 최종 목표 자세 (진단용)</summary>
        public PoseTarget LastPose { get; private set; }

        float currentPitch;
        LegPose activeLegPose = LegPose.Gait;

        public BodyState State { get; private set; } = BodyState.Active;
        public float Stamina { get; private set; } = 1f;
        public bool Exhausted { get; private set; }
        public float Concussion { get; private set; }
        public float SupportN { get; private set; }
        public bool Grounded { get; private set; }
        /// <summary>직전 스텝 직립 torque 요구량 / 상한 (1 이상 = 포화)</summary>
        public float TiltSaturation { get; private set; }
        public float SimTime;
        public int KoCount, FallCount, GetUpCount, PunchCount, CleanHitsTaken, ForcedReleases, GripBreaks, PunchSuppressed;
        public float LastKoDuration, LastGetUpDuration;
        public float TimeDown, TimeKO;
        public readonly List<HeadHit> HeadHits = new List<HeadHit>();
        /// <summary>넘어짐 원인: 직전 구간 내 S = 상대 타격 피격, C = 상대 몸 접촉, P = 자기 펀치, 없음 = "-"</summary>
        public readonly Dictionary<string, int> FallCauses = new Dictionary<string, int>();
        public float fallCauseWindow = 1.0f;
        float lastStruckTime = -99f, lastBodyContactTime = -99f, lastOwnPunchTime = -99f;

        Vector3 facing = Vector3.forward;
        Vector3 lungeVelPrev;
        readonly Vector3[] partVelPrev = new Vector3[Ragdoll.PartCount];
        readonly Vector3[] partDvPrev = new Vector3[Ragdoll.PartCount];
        readonly bool[] contactPending = new bool[Ragdoll.PartCount];
        readonly HeadHit[] pendingHits = new HeadHit[Ragdoll.PartCount];
        float walkSpeed01, whiffTimer;
        Vector3 whiffDir;
        float walkPhase, stateTimer, fallTimer, downTimer, protectTimer, regenTimer;
        readonly float[] partGroundTime = { -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f };
        Vector3 fHPrev, vComPrev, fExtFilt, gripXFilt, gripFHFilt;
        /// <summary>Joint.currentForce 부호 (나에게 걸리는 힘 = −currentForce × 이 값). drag 테스트에서 외력 추정(fExt)과 방향 일치 확인: −1 = currentForce가 곧 내 팔에 걸리는 힘</summary>
        public float gripForceSign = -1f;

        [Header("물리 느낌 (갱비스트 방향 실험)")]
        [Tooltip("체형 치수(팔·다리 길이, 키)에 맞춰 reach·웅크림·보폭·들기 높이 조정")]
        public bool scaleGeometry = true;
        [Tooltip("몸 전체 공기저항 (Rigidbody linearDamping). 기존 0.05, 갱비스트 1.6~2")]
        public float bodyDrag = 0.05f, bodyAngularDrag = 0.5f;
        [Header("걸음 기반 이동·균형 (gait)")]
        [Tooltip("true = 딛은 발이 몸을 받침 (발→골반 선을 따라 다리 힘), 이동 힘은 발에서, capture point로 한 발씩 옮겨 딛기, 다리 IK. false = 이전 방식 (골반에 수직 지지력, 발 미끄러짐)")]
        public bool gaitMode = false;
        [Tooltip("한 걸음 (발 들어 옮기기) 시간 (s) · 발 드는 높이 (m, 다리 길이 0.42 m 기준)")]
        public float swingTime = 0.2f, stepHeight = 0.08f;
        [Tooltip("딛은 발이 목표 위치에서 이만큼 벗어나면 옮겨 딛기 (m) · 서 있을 때 두 발 좌우 간격의 절반")]
        public float stepTrigger = 0.05f, stanceHalfWidth = 0.13f;
        [Tooltip("gait 모드 목표 이동 속도 (m/s, 짧은 다리로 잰걸음) · 발 목표의 골반 기준 최대 수평 거리 (m)")]
        public float gaitMoveSpeed = 1.6f, stepReach = 0.28f;
        [Tooltip("true = 이동 힘을 딛은 발 위치에 작용 (가속 시 몸이 뒤로 젖혀짐). false = 골반 중심")]
        public bool moveForceAtFoot = false;
        [Tooltip("디딘 발이 디딘 점에서 이만큼 끌려가면 그 자리로 다시 디딤 (m)")]
        public float replantDist = 0.04f;
        [Tooltip("발목 전략: 딛은 발 중심으로 무게중심을 끄는 강성 (1/s²) · 발바닥 반 길이 (m, 압력 중심 이동 한계 → 힘 상한 N·이값/h)")]
        public float ankleKp = 30f, ankleHalf = 0.08f;
        [Tooltip("딛은 발을 디딘 점에 붙잡는 힘 (발 ↔ 골반 쌍, 다리 근육 대리) · 상한 N")]
        public float stanceKp = 500f, stanceKd = 30f, stanceMax = 250f;
        [Tooltip("걸을 때 발을 capture point보다 이 시간 × 목표 속도만큼 덜 디딤 (앞으로 계속 넘어지며 걷기)")]
        public float stepShort = 0.12f;
        [Tooltip("드는 발을 궤적으로 끌어당기는 힘 (발 ↔ 골반 쌍) · 딛은 발을 바닥에 누르는 비율 (지지력 중, 마찰 확보)")]
        public float swingKp = 600f, swingKd = 40f, footPress = 0.25f;
        [Tooltip("gait 모드 발 마찰")]
        public float footFriction = 0.9f;

        [Header("동작 층 (자세 라이브러리)")]
        [Tooltip("true = 가드·뒤뚱 걷기·몸 싣는 펀치 자세 사용. false = 이전 자세 (팔 늘어뜨림)")]
        public bool animLayer = false;
        [Tooltip("가드: 위팔 앞으로 든 각 · 바깥으로 벌린 각 · 팔꿈치 굽힘 (도)")]
        public float guardShoulderDeg = 50f, guardOutDeg = 18f, guardElbowDeg = 105f;
        public float guardStrength = 0.6f;
        [Tooltip("걷기: 골반 좌우 뒤뚱 각 · 상체 좌우 비틀기 · 팔 앞뒤 흔들기 (도, 전속력 기준)")]
        public float waddleDeg = 9f, walkTwistDeg = 10f, walkArmSwingDeg = 30f;
        [Tooltip("평상시 팔: true = 내린 자세 (걸을 때 앞뒤로 흔듦), false = 가드 (주먹을 가슴 앞)")]
        public bool restArmsDown = true;
        [Tooltip("넘어져 있을 때 팔: true = 각 손이 어깨 아래 바닥을 향해 뻗음 (몸 방향 무관), false = 가슴 기준 고정 자세")]
        public bool groundPushArms = true;
        [Tooltip("바닥 짚기 목표: 어깨 아래에서 앞 (facing) · 바깥으로 (m)")]
        public float pushReachFwd = 0.15f, pushReachOut = 0.1f;
        [Tooltip("내린 팔: 어깨 앞 각도 · 바깥 벌림 · 팔꿈치 굽힘 (deg) · 근력 배율")]
        public float downShoulderDeg = 8f, downOutDeg = 22f, downElbowDeg = 15f, downStrength = 0.35f;
        [Tooltip("펀치 팔 IK: 목표가 팔 길이보다 가까우면 팔꿈치를 굽혀 주먹이 목표점으로 곧게 (짧은 잽). false = 편 팔을 목표 방향으로 돌림")]
        public bool punchArmIK = true;
        [Tooltip("IK 목표를 목표 부위 중심보다 이만큼 더 안쪽으로 (m, 주먹이 닿고도 밀어 넣도록)")]
        public float punchIKThrough = 0.12f;
        [Tooltip("서 있을 때 숨쉬기 흔들림 (도, Hz)")]
        public float breatheDeg = 3f, breatheHz = 1.3f;
        [Tooltip("펀치: 준비 때 주먹을 끌어당기는 팔꿈치 각 · 상체 비틀기 (준비/타격)")]
        public float punchPullElbowDeg = 135f, punchTwistBackDeg = 18f, punchTwistDeg = 32f;
        [Tooltip("수평 펀치: 준비 때 위팔을 옆으로 어깨 높이까지 들고 (앞쪽 각도 hookFwdDeg) 팔꿈치를 hookElbowDeg 접어 ㄱ자, 타격은 팔꿈치를 바깥에 둔 채 수평면에서 펴서 목표로")]
        public bool punchHorizontal = false;
        public float hookFwdDeg = 20f, hookElbowDeg = 100f, hookUpDeg = 0f;
        [Tooltip("펀치 타격 때 항상 몸을 실음: 앞으로 숙임 (도) · 전진 속도 (m/s, 지면 마찰력으로만)")]
        public float punchCommitLeanDeg = 6f, punchStepSpeed = 1.4f;
        [Tooltip("펀치 준비 때 뒤로 젖힘 (도) · 준비/타격 좌우 롤 기울기 (도)")]
        public float punchWindupLeanDeg = 0f, punchRollDeg = 0f;
        [Tooltip("가슴(허리)·머리 관절 근력·감쇠 배율")]
        public float spineDamperScale = 1f, headStrength = 1f, headDamperScale = 1f;

        [Header("점프 · 발차기 · 박치기")]
        public bool enableMoves = true;
        public float jumpSpeed = 4.2f, jumpForwardBoost = 1.2f, jumpCooldown = 0.6f;
        public float kickWindupTime = 0.10f, kickStrikeTime = 0.18f, kickRecoverTime = 0.18f;
        public float kickCooldown = 0.70f, kickStrength = 10f, kickCapScale = 3.5f;
        public float headbuttStrikeTime = 0.28f, headbuttRecoverTime = 0.22f;
        public float headbuttCooldown = 1.1f;
        public float headbuttForwardDeg = 58f;

        enum MovePhase { Idle, Windup, Strike, Recover }
        float jumpCd, jumpAirTimer, diveTimer;
        bool jumpPrev;
        MovePhase kickPhase;
        float kickT, kickCd;
        bool kickLeft, kickAir, kickPrev;
        MovePhase headbuttPhase;
        float headbuttT, headbuttCd;
        bool headbuttPrev, headbuttConnected;
        public int JumpCount, KickCount, HeadbuttCount;
        [Tooltip("헛친 펀치: 타격 끝까지 아무것도 안 맞으면 이 시간 동안 숙임·전진 유지 (앞으로 쏠림)")]
        public float whiffCarryTime = 0f;
        [Tooltip("엎드림·네발 상태 팔: 바닥을 짚는 자세")]
        public float pushUpShoulderDeg = 75f, pushUpElbowDeg = 25f;
        [Tooltip("가슴(허리) 관절 근력 배율. 낮으면 상체가 골반 위에서 휘청임")]
        public float spineStrength = 1f;
        [Tooltip("손 하중(잡기 joint 힘)을 작용점 기준 모멘트로 기울기에 반영. 끄면 외력 추정만 사용 (비교용)")]
        public bool enableGripLean = true;
        [Tooltip("잡은 동안 팔이 조준 방향 대신 현재 손 위치를 유지 (끌어올리기 없음). 끄면 이전 방식 (비교용)")]
        public bool enableGripHold = true;
        public Vector3 GripLoad { get; private set; }
        public Vector3 GripComShift { get; private set; }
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
            public bool connected;
            /// <summary>펀치 시작 시 고정한 목표 부위 (없으면 입력 방향)</summary>
            public Rigidbody target;
            /// <summary>먼 목표 정도 0~1 (펀치 시작 시 고정)</summary>
            public float far;
            /// <summary>위팔·아래팔(팔꿈치→주먹 끝) 길이</summary>
            public float L1, L2;
        }

        public HandPhase PhaseL => hands[0].phase;
        public string DebugHand(bool left)
        {
            var h = hands[left ? 0 : 1];
            string tn = h.target == null ? "none" : h.target.name;
            string gn = h.grip == null ? "-" : h.gripTarget == null ? "WORLD" : h.gripTarget.name;
            return $"{h.phase} tgt={tn} far={h.far:F2} grip={gn}";
        }
        public HandPhase PhaseR => hands[1].phase;
        public Vector3 Facing => facing;
        public bool IsHandGripping(bool left) => hands[left ? 0 : 1]?.grip != null;
        public int GripCount => (hands[0].grip != null ? 1 : 0) + (hands[1].grip != null ? 1 : 0);

        /// <summary>현재 기준 설정(순수 관절 구동 BASE) 적용. Init() 전에 호출</summary>
        public void ApplyBasePreset()
        {
            windupTime = 0.15f; strikeTime = 0.10f; recoverTime = 0.14f;
            punchCapScale = 2.8f; punchStrength = 11f; strikeDamperScale = 0.15f;
            animLayer = true; gaitMode = true; punchHorizontal = true;
            hookUpDeg = 18f; punchTwistDeg = 58f; punchTwistBackDeg = 35f;
            punchWindupLeanDeg = 8f; punchCommitLeanDeg = 16f; punchRollDeg = 14f;
            breatheDeg = 0f; leanGain = 0f; enableGripLean = false;
            uprightCapScale = 4f; uprightKp = 2200f; uprightKd = 150f;
            spineStrength = 2.0f; spineDamperScale = 0.65f;
            headStrength = 0.85f; headDamperScale = 0.55f;
            koMinRelSpeed = 3.6f; koImpulseMin = 0.35f; koImpulseScale = 5.0f;
            liftMaxG = 2.5f; liftKp = 70f; liftKd = 14f;
            staminaDrainPerHand = 0.07f; koBaseTime = 5.0f; koMaxTime = 9.0f;
        }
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
            // 체형 치수 반영: 기존 수치는 Human(팔·다리 0.73 m, 키 1.95 m) 기준
            legScale = Body.LegLength / 0.73f;
            if (scaleGeometry)
            {
                float armK = Body.ArmLength / 0.73f, hK = Body.Height / 1.95f;
                reach *= armK;
                crouchDepth *= legScale;
                strideLength *= legScale;
                liftHeight *= hK;
            }
            foreach (var rb in Body.bodies) { rb.linearDamping = bodyDrag; rb.angularDamping = bodyAngularDrag; }
            InitFeet();
        }

        float legScale = 1f;

        class Foot
        {
            public Part upper, lower;
            public bool swing, stance;
            public float t;
            public Vector3 start, planted, target;
            public float L1, L2;
            public float sideSign;
        }
        readonly Foot[] feet = new Foot[2];
        PhysicsMaterial footMat;
        [Tooltip("gait 꺼짐 (짚고 일어나기·KO) 때 발 마찰: 낮아야 발이 미끄러져 몸 아래로 들어옴")]
        public float footFrictionOff = 0.05f;
        float gaitSway;
        Vector3 gaitFh;   // 이번 스텝 다리 지지력의 수평 성분 합 (외력 추정에서 제외)
        public int Steps;
        public float FootSlip;
        public bool GaitActive { get; private set; }

        Vector3 HipJoint(Part upperLeg) => Body[upperLeg].transform.TransformPoint(Body.joints[(int)upperLeg].anchor);
        Vector3 KneeJoint(Part lowerLeg) => Body[lowerLeg].transform.TransformPoint(Body.joints[(int)lowerLeg].anchor);

        void InitFeet()
        {
            for (int k = 0; k < 2; k++)
            {
                var f = new Foot { upper = k == 0 ? Part.UpperLegL : Part.UpperLegR, lower = k == 0 ? Part.LowerLegL : Part.LowerLegR, sideSign = k == 0 ? -1f : 1f };
                Vector3 hip = HipJoint(f.upper), knee = KneeJoint(f.lower), foot = FootPoint(f.lower);
                f.L1 = (knee - hip).magnitude; f.L2 = (foot - knee).magnitude;
                f.planted = f.target = f.start = foot;
                f.stance = true;
                feet[k] = f;
            }
            foreach (var h in hands)
            {
                Vector3 sh = Shoulder(h), el = Body[h.lower].transform.TransformPoint(Body.joints[(int)h.lower].anchor);
                h.L1 = (el - sh).magnitude; h.L2 = (FistTip(h.left) - el).magnitude;
            }
            if (gaitMode)
            {
                footMat = new PhysicsMaterial("Foot") { dynamicFriction = footFriction, staticFriction = footFriction, bounciness = 0f, frictionCombine = PhysicsMaterialCombine.Maximum };
                foreach (var part in new[] { Part.LowerLegL, Part.LowerLegR }) Body[part].GetComponent<Collider>().sharedMaterial = footMat;
            }
        }

        /// <summary>
        /// 다리 2관절 IK: 골반 좌표계에서 고관절 → 발 목표 벡터로 허벅지 pitch·roll, 무릎 굽힘 계산 후 drive.
        /// Euler(x,0,z) = Rz 먼저, Rx 나중: 곧은 다리 방향 = (sin r, −cos r·cos p, −cos r·sin p). 무릎은 앞으로 굽힘
        /// </summary>
        void LegIK(Foot f, Vector3 footTarget, float strength)
        {
            var hips = Body[Part.Hips];
            Vector3 d = hips.transform.InverseTransformDirection(footTarget - HipJoint(f.upper));
            float L1 = f.L1, L2 = f.L2;
            float dist = Mathf.Clamp(d.magnitude, 0.3f * (L1 + L2), (L1 + L2) * 0.999f);
            Vector3 dn = d.sqrMagnitude > 1e-8f ? d.normalized : Vector3.down;
            float r = Mathf.Asin(Mathf.Clamp(dn.x, -0.8f, 0.8f));
            float p = Mathf.Atan2(-dn.z, -dn.y);
            float cosK = Mathf.Clamp((L1 * L1 + L2 * L2 - dist * dist) / (2f * L1 * L2), -1f, 1f);
            float bend = Mathf.PI - Mathf.Acos(cosK);
            float cosA = Mathf.Clamp((L1 * L1 + dist * dist - L2 * L2) / (2f * L1 * dist), -1f, 1f);
            float alpha = Mathf.Acos(cosA);
            Drive(f.upper, Quaternion.Euler((p - alpha) * Mathf.Rad2Deg, 0f, r * Mathf.Rad2Deg), strength);
            Drive(f.lower, Quaternion.Euler(bend * Mathf.Rad2Deg, 0f, 0f), strength);
        }

        /// <summary>
        /// gait: 발 상태 갱신 (딛기·옮기기 결정), 딛은 발 지지력 분배, 다리 IK. 반환 = 실제 준 수직 지지력 합.
        /// 지지력: 딛은 발 i마다 발→골반 선을 따라 F_i = N_i · l_i / l_i.y (수평 성분이 역진자 동역학을 만듦, 마찰 원뿔로 제한).
        /// 걸음: capture point CP = x_com + v·√(h/g). 발 목표 = CP ± 옆 간격 − 목표속도·stepShort. 오차가 크면 그 발을 듦
        /// </summary>
        float GaitSupport(float dt, float Ntotal, Vector3 com, Vector3 vCom, float comH, Vector3 vDes, float g, RaycastHit groundHit)
        {
            var hips = Body[Part.Hips];
            Vector3 side = Vector3.Cross(Vector3.up, facing);
            Vector3 cp = com + new Vector3(vCom.x, 0f, vCom.z) * Mathf.Sqrt(Mathf.Max(0.05f, comH) / g) - vDes * stepShort;
            float halfW = stanceHalfWidth, trig = stepTrigger;
            Vector3 hipFlat = hips.position; hipFlat.y = 0f;
            float groundY = groundHit.point.y;

            // 발 상태
            bool anySwing = false;
            foreach (var f in feet)
            {
                f.target = cp + side * (f.sideSign * halfW); f.target.y = 0f;
                Vector3 rel = f.target - (hipFlat + side * (f.sideSign * halfW));
                f.target = hipFlat + side * (f.sideSign * halfW) + Vector3.ClampMagnitude(rel, stepReach);
                f.target.y = groundY;
                Vector3 fp = FootPoint(f.lower);
                if (f.swing)
                {
                    f.t += dt / swingTime;
                    if (f.t >= 1f && (FootNearGround(f.lower) || f.t > 1.6f)) { f.swing = false; f.stance = true; f.planted = new Vector3(fp.x, groundY, fp.z); }
                    else anySwing = true;
                }
                else
                {
                    // 디딘 점은 고정 (IK 목표). 실제 발이 끌려가면 미끄러짐으로 집계하고, 많이 끌리면 그 자리로 다시 디딤
                    f.stance = FootNearGround(f.lower);
                    Vector3 slip = fp - f.planted; slip.y = 0f;
                    float sm = slip.magnitude;
                    if (sm > replantDist || !f.stance)
                    {
                        if (f.stance) FootSlip += sm;
                        f.planted = new Vector3(fp.x, groundY, fp.z);
                    }
                }
            }
            if (!anySwing)
            {
                Foot worst = null; float worstErr = 0f;
                foreach (var f in feet)
                {
                    Vector3 e = f.planted - f.target; e.y = 0f;
                    float err = e.magnitude;
                    if (!f.stance) err += 1f;   // 공중에 뜬 발 먼저
                    if (err > worstErr) { worstErr = err; worst = f; }
                }
                Foot other = worst == feet[0] ? feet[1] : feet[0];
                float need = vDes.sqrMagnitude > 0.01f ? trig * 0.5f : trig;
                if (worst != null && worstErr > need && other.stance)
                {
                    worst.swing = true; worst.stance = false; worst.t = 0f; worst.start = worst.planted; Steps++;
                }
            }

            // 지지력 분배: 딛은 발들 사이에 무게중심 투영 (선분 위 비율). 발차기 중인 발은 제외
            bool kickL = activeLegPose == LegPose.KickChamberL || activeLegPose == LegPose.KickExtendL || activeLegPose == LegPose.Dropkick;
            bool kickR = activeLegPose == LegPose.KickChamberR || activeLegPose == LegPose.KickExtendR || activeLegPose == LegPose.Dropkick;
            Foot a = feet[0].stance && !kickL ? feet[0] : null, b = feet[1].stance && !kickR ? feet[1] : null;
            float wa = 0f, wb = 0f;
            if (a != null && b != null)
            {
                Vector3 ab = b.planted - a.planted; ab.y = 0f;
                Vector3 ac = com - a.planted; ac.y = 0f;
                float tt = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(ac, ab) / ab.sqrMagnitude) : 0.5f;
                wa = 1f - tt; wb = tt;
            }
            else if (a != null) wa = 1f;
            else if (b != null) wb = 1f;
            float given = 0f;
            gaitFh = Vector3.zero;
            for (int k = 0; k < 2; k++)
            {
                var f = feet[k]; float w = k == 0 ? wa : wb;
                if (w <= 0f) continue;
                float Ni = Ntotal * w;
                // 지면 반력은 발 → 무게중심 방향 (골반이 아니라: 상체가 앞으로 쏠려 있으면 골반 기준은 몸을 계속 뒤로 밀어냄)
                Vector3 l = com - f.planted;
                if (l.y < 0.05f) continue;
                Vector3 F = Ni * l / l.y;
                Vector3 Fh = new Vector3(F.x, 0f, F.z);
                Fh = Vector3.ClampMagnitude(Fh, mu * Ni);
                F = new Vector3(Fh.x, Ni, Fh.z);
                // 발을 바닥에 누름 (마찰 확보): 발 −press, 골반 +press (안쪽 힘 쌍, 합은 그대로)
                float press = footPress * Ni;
                hips.AddForce(F + Vector3.up * press, ForceMode.Force);
                Body[f.lower].AddForceAtPosition(Vector3.down * press, FootPoint(f.lower), ForceMode.Force);
                ApplyToGround(groundHit, -F);
                gaitFh += Fh;
                given += Ni;
            }

            // 발목 전략: 압력 중심을 발바닥 안에서 옮겨 무게중심을 발 위로 (상한 = N·ankleHalf/h). 넘으면 걸음이 처리
            {
                Vector3 c = Vector3.zero; int n = 0;
                foreach (var f in feet) if (f.stance) { c += f.planted; n++; }
                if (n > 0 && given > 0f)
                {
                    c /= n;
                    Vector3 e = c + vDes * stepShort - com; e.y = 0f;
                    Vector3 fb = Vector3.ClampMagnitude(e * (ankleKp * Body.TotalMass), given * ankleHalf / Mathf.Max(0.1f, comH));
                    hips.AddForce(fb, ForceMode.Force);
                    ApplyToGround(groundHit, -fb);
                    gaitFh += fb;
                }
            }

            // 흔들림 신호: 왼발을 들면 +1 (오른발로 딛고 오른쪽으로 기움)
            float swayT = feet[0].swing ? 1f : feet[1].swing ? -1f : 0f;
            gaitSway = Mathf.Lerp(gaitSway, swayT, Mathf.Clamp01(dt / 0.08f));
            return given;
        }

        /// <summary>gait 다리 구동: 딛은 발 = 디딘 점, 드는 발 = 시작→목표 궤적 (호 높이 stepHeight) + 끌어당김 힘 쌍</summary>
        void GaitLegs(float dt, float strength)
        {
            var hips = Body[Part.Hips];
            for (int k = 0; k < 2; k++)
            {
                var f = feet[k];
                // 발차기 중인 다리는 gait 다리 고정/IK 제외 (발이 바닥에 붙잡히지 않게)
                bool skip = activeLegPose == LegPose.Dropkick
                    || (k == 0 && (activeLegPose == LegPose.KickChamberL || activeLegPose == LegPose.KickExtendL))
                    || (k == 1 && (activeLegPose == LegPose.KickChamberR || activeLegPose == LegPose.KickExtendR));
                if (skip) continue;
                if (f.swing)
                {
                    float s = Mathf.Clamp01(f.t);
                    float sm = s * s * (3f - 2f * s);
                    Vector3 p = Vector3.Lerp(f.start, f.target, sm) + Vector3.up * (stepHeight * legScale * Mathf.Sin(Mathf.PI * s));
                    LegIK(f, p, strength);
                    var lr = Body[f.lower];
                    Vector3 fp = FootPoint(f.lower);
                    Vector3 F = (p - fp) * swingKp - (lr.GetPointVelocity(fp) - hips.linearVelocity) * swingKd;
                    F = Vector3.ClampMagnitude(F, 300f);
                    lr.AddForceAtPosition(F, fp, ForceMode.Force);
                    hips.AddForce(-F, ForceMode.Force);
                }
                else
                {
                    LegIK(f, f.planted, strength);
                    if (f.stance && stanceKp > 0f)
                    {
                        var lr = Body[f.lower];
                        Vector3 fp = FootPoint(f.lower);
                        Vector3 e = f.planted - fp; e.y = 0f;
                        Vector3 vr = lr.GetPointVelocity(fp); vr.y = 0f;
                        Vector3 F = Vector3.ClampMagnitude(e * stanceKp - vr * stanceKd, stanceMax * strength);
                        lr.AddForceAtPosition(F, fp, ForceMode.Force);
                        hips.AddForce(-F, ForceMode.Force);
                    }
                }
            }
        }

        /// <summary>진단: 발별 상태 (s=딛음 w=듦 a=공중) · 목표 오차 · 골반 기준 발 위치 (앞 +)·몸통 앞기울기 (deg, 앞 +)</summary>
        public string GaitDebug()
        {
            var hips = Body[Part.Hips];
            var sb = new System.Text.StringBuilder();
            foreach (var f in feet)
            {
                Vector3 fp = FootPoint(f.lower);
                Vector3 e = f.planted - f.target; e.y = 0f;
                Vector3 rel = fp - hips.position;
                sb.Append($"{(f.swing ? 'w' : f.stance ? 's' : 'a')}e{e.magnitude:F2}f{Vector3.Dot(rel, facing):F2}y{fp.y:F2} ");
            }
            Vector3 up = Body[Part.Chest].transform.up;
            float pitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(up, facing), -1f, 1f)) * Mathf.Rad2Deg;
            float hp = Mathf.Asin(Mathf.Clamp(Vector3.Dot(hips.transform.up, facing), -1f, 1f)) * Mathf.Rad2Deg;
            return sb.Append($"chP{pitch:F0} hipP{hp:F0}").ToString();
        }

        /// <summary>테스트용: 발 k의 IK 목표 지정 (drive만 설정, Step 없이)</summary>
        public void DebugLegIK(int k, Vector3 target, float strength) => LegIK(feet[k], target, strength);
        public Vector3 DebugFootPoint(int k) => FootPoint(feet[k].lower);
        public Vector3 DebugHipJoint(int k) => HipJoint(feet[k].upper);

        /// <summary>걷기 흔들림 신호 (−1..1): gait = 실제 드는 발, 이전 방식 = 걷기 위상</summary>
        float Sway() => GaitActive ? gaitSway : Mathf.Sin(walkPhase);

        static float PartRadius(Rigidbody rb)
        {
            var c = rb.GetComponent<Collider>();
            if (c is SphereCollider sc) return sc.radius * rb.transform.lossyScale.x;
            if (c is CapsuleCollider cc) return cc.radius * rb.transform.lossyScale.x;
            return 0.25f;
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

        Vector3 FeetCenterOr(Vector3 fallback)
        {
            if (supportPts.Count == 0) return fallback;
            Vector3 c = Vector3.zero;
            foreach (var p in supportPts) c += p;
            return c / supportPts.Count;
        }

        public Vector3 FeetCenter()
        {
            Vector3 l = Body[Part.LowerLegL].position - Body[Part.LowerLegL].transform.up * Body.LowerLegHalf;
            Vector3 r = Body[Part.LowerLegR].position - Body[Part.LowerLegR].transform.up * Body.LowerLegHalf;
            return (l + r) * 0.5f;
        }

        public Vector3 FistTip(bool left) => Body[left ? Part.LowerArmL : Part.LowerArmR].transform.TransformPoint(0f, -1f, 0f);

        public float Tilt => Vector3.Angle(Body[Part.Chest].transform.up, Vector3.up);
        public float HipTilt => Vector3.Angle(Body[Part.Hips].transform.up, Vector3.up);

        public void ForceKO() => EnterKO();

        // ───────────────────────── 메인 스텝 (2계층: ProtoInput → PoseTarget → StepPose) ─────────────────────────

        public void Step(float dt)
        {
            if (DirectPose) { StepPose(TargetPose, dt); return; }
            var pose = BuildPoseFromInput(dt);
            StepPose(pose, dt);
        }

        /// <summary>
        /// [상위 계층] 고수준 게임패드 입력(ProtoInput)의 버튼 엣지·타이머를 해석해 목표 자세(PoseTarget)를 생성한다.
        /// 사람·ProtoBot·고수준 RL이 이 계층을 사용한다.
        /// </summary>
        public PoseTarget BuildPoseFromInput(float dt)
        {
            currentPitch = Input.pitch;
            if (jumpCd > 0f) jumpCd = Mathf.Max(0f, jumpCd - dt);
            if (kickCd > 0f) kickCd = Mathf.Max(0f, kickCd - dt);
            if (headbuttCd > 0f) headbuttCd = Mathf.Max(0f, headbuttCd - dt);

            bool control = State != BodyState.KO;
            var pose = new PoseTarget
            {
                move = control ? Input.move : Vector2.zero,
                aim = Input.aim,
                pitch = Input.pitch,
                spineBoost = 1f,
                armL = ArmPose.Rest,
                armR = ArmPose.Rest,
                legs = LegPose.Gait,
            };

            if (!control)
            {
                kickPhase = MovePhase.Idle; headbuttPhase = MovePhase.Idle;
                jumpPrev = kickPrev = headbuttPrev = false;
                for (int k = 0; k < 2; k++) { hands[k].phase = HandPhase.Idle; hands[k].prev = false; }
                return pose;
            }

            // 1. 점프 엣지
            bool jumpIn = enableMoves && Input.jump;
            bool jumpEdge = jumpIn && !jumpPrev;
            jumpPrev = jumpIn;
            bool feetNow = FootNearGround(Part.LowerLegL) || FootNearGround(Part.LowerLegR);
            if (jumpEdge && feetNow && jumpCd <= 0f)
            {
                pose.jump = true;
                jumpCd = jumpCooldown;
            }

            // 2. 발차기·박치기 시퀀스 → 목표 자세
            float twist = 0f;
            float leanDeg = 0f;
            float rollDeg = 0f;
            Vector3 lunge = Vector3.zero;
            if (enableMoves)
            {
                bool kickEdge = Input.kick && !kickPrev;
                kickPrev = Input.kick;
                if (kickEdge && kickPhase == MovePhase.Idle && headbuttPhase == MovePhase.Idle && kickCd <= 0f)
                {
                    kickPhase = MovePhase.Windup;
                    kickT = 0f;
                    kickAir = !feetNow;
                    kickLeft = !kickLeft;
                    kickCd = kickCooldown;
                    KickCount++;
                }
                if (kickPhase != MovePhase.Idle)
                {
                    kickT += dt;
                    switch (kickPhase)
                    {
                        case MovePhase.Windup:
                            if (kickT >= kickWindupTime)
                            {
                                kickPhase = MovePhase.Strike; kickT = 0f;
                                if (kickAir) pose.diveTorqueDir = -1f;
                            }
                            break;
                        case MovePhase.Strike:
                            if (kickT >= kickStrikeTime) { kickPhase = MovePhase.Recover; kickT = 0f; }
                            break;
                        case MovePhase.Recover:
                            if (kickT >= kickRecoverTime) kickPhase = MovePhase.Idle;
                            break;
                    }
                    if (kickPhase != MovePhase.Idle)
                    {
                        if (kickAir)
                        {
                            pose.legs = LegPose.Dropkick;
                            leanDeg = -18f;
                        }
                        else
                        {
                            float side = kickLeft ? -1f : 1f;
                            if (kickPhase == MovePhase.Windup)
                            {
                                pose.legs = kickLeft ? LegPose.KickChamberL : LegPose.KickChamberR;
                                leanDeg = -18f; twist += side * 20f;
                            }
                            else if (kickPhase == MovePhase.Strike)
                            {
                                pose.legs = kickLeft ? LegPose.KickExtendL : LegPose.KickExtendR;
                                leanDeg = -28f; twist -= side * 35f;
                            }
                        }
                    }
                }

                bool hbEdge = Input.headbutt && !headbuttPrev;
                headbuttPrev = Input.headbutt;
                if (hbEdge && headbuttPhase == MovePhase.Idle && kickPhase == MovePhase.Idle && headbuttCd <= 0f)
                {
                    headbuttPhase = MovePhase.Strike;
                    headbuttT = 0f;
                    headbuttConnected = false;
                    headbuttCd = headbuttCooldown;
                    HeadbuttCount++;
                    if (!feetNow) pose.diveTorqueDir = 1f;
                }
                if (headbuttPhase != MovePhase.Idle)
                {
                    headbuttT += dt;
                    if (headbuttPhase == MovePhase.Strike)
                    {
                        leanDeg = headbuttForwardDeg;
                        pose.headPitchDeg = 30f;
                        pose.spineBoost = 2.4f;
                        if (headbuttT >= headbuttStrikeTime) { headbuttPhase = MovePhase.Recover; headbuttT = 0f; }
                    }
                    else
                    {
                        if (!headbuttConnected) leanDeg = headbuttForwardDeg * 0.5f;
                        if (headbuttT >= headbuttRecoverTime) headbuttPhase = MovePhase.Idle;
                    }
                }
            }
            else
            {
                kickPhase = MovePhase.Idle; headbuttPhase = MovePhase.Idle;
                kickPrev = headbuttPrev = false;
            }

            // 3. 양손 펀치·잡기·만세 시퀀스 → ArmPose + 상체 비틀기/숙임
            pose.lift = Input.raise;
            AdvanceHandInput(hands[0], Input.handL, Input.raise, dt, ref pose.armL, ref pose.gripL, ref twist, ref leanDeg, ref rollDeg, ref lunge);
            AdvanceHandInput(hands[1], Input.handR, Input.raise, dt, ref pose.armR, ref pose.gripR, ref twist, ref leanDeg, ref rollDeg, ref lunge);

            if (animLayer && whiffTimer > 0f)
            {
                whiffTimer -= dt;
                leanDeg = Mathf.Max(leanDeg, punchCommitLeanDeg * 1.4f);
                lunge = whiffDir * punchStepSpeed;
            }

            pose.chestPitchDeg = leanDeg;
            pose.chestTwistDeg = twist;
            pose.chestRollDeg = rollDeg;
            pose.lungeVel = lunge;
            return pose;
        }

        void AdvanceHandInput(Hand h, bool pressed, bool raise, float dt, ref ArmPose armPose, ref bool wantGrip, ref float twist, ref float leanDeg, ref float rollDeg, ref Vector3 lunge)
        {
            bool edge = pressed && !h.prev;
            h.prev = pressed;
            if (edge)
            {
                h.phase = HandPhase.Windup;
                h.t = 0f;
                h.connected = false;
                h.target = PickTarget(h);
                h.far = 0f;
                if (h.target != null && enableReachAdjust)
                {
                    float surf = (h.target.position - Shoulder(h)).magnitude - PartRadius(h.target);
                    h.far = Mathf.Clamp01((surf - armLength * 0.9f) / farRange);
                }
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
                    if (!pressed) { h.phase = HandPhase.Recover; h.t = 0f; }
                    break;
                case HandPhase.Recover:
                    if (h.t >= recoverTime) h.phase = HandPhase.Idle;
                    break;
            }

            float side = h.left ? -1f : 1f;
            bool punching = h.phase == HandPhase.Windup || h.phase == HandPhase.Strike;
            if (punching && enableReachAdjust && h.target != null)
            {
                leanDeg += reachLeanDeg * h.far;
                if (h.far > 0f) lunge += Flat(h.target.position - Body[Part.Hips].position) * (lungeSpeed * h.far);
            }
            if (animLayer && h.phase == HandPhase.Windup)
            {
                if (punchWindupLeanDeg != 0f) leanDeg = Mathf.Min(leanDeg, -punchWindupLeanDeg);
                if (punchRollDeg != 0f) rollDeg -= side * punchRollDeg * 0.6f;
            }
            if (animLayer && h.phase == HandPhase.Strike)
            {
                Vector3 dir = h.target != null ? Flat(h.target.position - Body[Part.Hips].position) : facing;
                leanDeg = Mathf.Max(leanDeg, punchCommitLeanDeg);
                if (punchRollDeg != 0f) rollDeg += side * punchRollDeg;
                lunge += dir * punchStepSpeed;
                if (h.t + dt >= strikeTime && !h.connected) { whiffTimer = whiffCarryTime; whiffDir = dir; Whiffs++; }
            }

            if (raise && !punching)
            {
                armPose = ArmPose.Raise;
                wantGrip = h.phase == HandPhase.Reach;
                return;
            }
            switch (h.phase)
            {
                case HandPhase.Windup:
                    armPose = ArmPose.Windup;
                    twist += side * (animLayer ? punchTwistBackDeg : torsoTwistDeg * 0.75f);
                    break;
                case HandPhase.Strike:
                    armPose = ArmPose.Strike;
                    twist -= side * (animLayer ? punchTwistDeg : torsoTwistDeg);
                    break;
                case HandPhase.Reach:
                    armPose = ArmPose.Reach;
                    wantGrip = true;
                    break;
                default:
                    armPose = ArmPose.Rest;
                    break;
            }
        }

        /// <summary>
        /// [하위 계층] 목표 자세(PoseTarget)만을 받아 물리 제약(MuscleCap·지면 반력·FixedJoint·뉴턴 충돌 KO) 안에서 몸을 구동한다.
        /// </summary>
        public void StepPose(PoseTarget pose, float dt)
        {
            LastPose = pose;
            currentPitch = pose.pitch;
            activeLegPose = pose.legs;

            SimTime += dt;
            ResolveContacts(true);
            if (protectTimer > 0f) protectTimer -= dt;
            if (jumpAirTimer > 0f) jumpAirTimer = Mathf.Max(0f, jumpAirTimer - dt);
            if (diveTimer > 0f) diveTimer = Mathf.Max(0f, diveTimer - dt);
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
                Vector3 fExt = Vector3.ClampMagnitude(Flat3((vCom - vComPrev) / dt) * M - fHPrev, mu * M * (-Physics.gravity.y));
                fExtFilt = Vector3.Lerp(fExtFilt, fExt, Mathf.Clamp01(dt / leanTau));
            }
            vComPrev = vCom;
            ExternalForce = fExtFilt;

            // ── 접촉 → 지지 영역 ──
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
            float feetFactor = feetN > 0 ? 1f : 0f;
            GetUpWeight = !ko && feetN == 0 && LimbsOnGround ? 1f : 0f;
            float capG = ko ? 0f : feetN > 0 ? maxSupportG : (LimbsOnGround ? limbSupportG : 0f);
            Grounded = hipRay && capG > 0f;

            float crouchIn = control && FeetGrounded ? Mathf.Clamp01(-pose.pitch) : 0f;
            float down = crouchIn;

            Vector3 aimWorld = new Vector3(pose.aim.x, 0f, pose.aim.y);
            Vector3 moveWorld = control ? Vector3.ClampMagnitude(new Vector3(pose.move.x, 0f, pose.move.y), 1f) : Vector3.zero;
            Vector3 lookDir = aimWorld.sqrMagnitude > 0.01f ? aimWorld : moveWorld;
            if (control && lookDir.sqrMagnitude > 0.01f) facing = Vector3.RotateTowards(facing, lookDir.normalized, turnSpeed * dt, 0f);
            facing = Flat(facing);

            SupportN = 0f;
            TiltSaturation = 0f;
            Vector3 fH = Vector3.zero;
            // 점프 펄스 (접지 시)
            if (control && pose.jump && Grounded && FeetGrounded)
            {
                Vector3 dv = Vector3.up * jumpSpeed + moveWorld * jumpForwardBoost;
                foreach (var rb in Body.bodies) rb.AddForce(dv * rb.mass, ForceMode.Impulse);
                ApplyToGround(hit, -dv * M);
                jumpAirTimer = 0.22f;
                JumpCount++;
            }
            // 공중 다이빙 자세 회전 펄스 (+1 = 앞 다이빙 박치기, -1 = 뒤 드롭킥)
            if (control && !FeetGrounded && diveTimer <= 0f && Mathf.Abs(pose.diveTorqueDir) > 0.1f)
            {
                Vector3 dir = Opponent != null ? Flat(Opponent.Com() - Com()) : facing;
                Vector3 pitchAxis = Vector3.Cross(Vector3.up, dir);
                float sgn = Mathf.Sign(pose.diveTorqueDir);
                Body[Part.Hips].AddTorque(pitchAxis * (sgn > 0f ? 50f : -45f), ForceMode.Impulse);
                Body[Part.Chest].AddTorque(pitchAxis * (sgn > 0f ? 55f : -45f), ForceMode.Impulse);
                diveTimer = sgn > 0f ? 0.30f : 0.35f;
            }
            if (jumpAirTimer > 0f || diveTimer > 0f) Grounded = false;
            if (!Grounded) GaitActive = false;
            if (Grounded)
            {
                float targetH = Body.RestHipHeight - crouchDepth * down;
                float acc = g + hoverSpring * (targetH - hipH) - hoverDamper * vCom.y;
                acc = Mathf.Clamp(acc, 0f, capG * g);
                SupportN = acc * M + liftLoadPrev * Mathf.Max(feetFactor, GetUpWeight);
                GaitActive = gaitMode && control && feetN > 0;
                if (GaitActive)
                {
                    float comHg = Mathf.Max(0.1f, com.y - (hips.position.y - hipH));
                    SupportN = GaitSupport(dt, SupportN, com, vCom, comHg, moveWorld * gaitMoveSpeed + lungeVelPrev, g, hit);
                }
                else
                {
                    Vector3 fUp = Vector3.up * SupportN;
                    hips.AddForce(fUp, ForceMode.Force);
                    ApplyToGround(hit, -fUp);
                }

                float groundY = hips.position.y - hipH;
                float comH0 = Mathf.Max(0.1f, com.y - groundY);

                if (feetN > 0)
                {
                    Vector3 vH = new Vector3(vCom.x, 0f, vCom.z);
                    float spd = gaitMode ? gaitMoveSpeed : moveSpeed;
                    fH = (moveWorld * spd + (control ? lungeVelPrev : Vector3.zero) - vH) * (moveAccel * M);
                    fH = Vector3.ClampMagnitude(fH, mu * SupportN * feetFactor);
                    if (GaitActive && moveForceAtFoot)
                    {
                        Vector3 fpt = Vector3.zero; int nst = 0;
                        foreach (var f in feet) if (f.stance) { fpt += f.planted; nst++; }
                        if (nst > 0) hips.AddForceAtPosition(fH, fpt / nst, ForceMode.Force);
                        else hips.AddForce(fH, ForceMode.Force);
                    }
                    else hips.AddForce(fH, ForceMode.Force);
                    ApplyToGround(hit, -fH);
                }

                Vector3 c0 = FeetCenterOr(com);
                Vector3 gripX = Vector3.zero, gripFH = Vector3.zero;
                foreach (var hh in hands)
                {
                    if (hh.grip == null || !enableGripLean || IsLifting) continue;
                    Vector3 Fg = -hh.grip.currentForce * gripForceSign;
                    Vector3 rp = FistTip(hh.left) - c0; float hh0 = FistTip(hh.left).y - groundY; rp.y = 0f;
                    Vector3 fh = new Vector3(Fg.x, 0f, Fg.z);
                    gripX += (rp * Fg.y - fh * hh0) / (M * g);
                    gripFH += fh;
                }
                gripXFilt = Vector3.Lerp(gripXFilt, gripX, Mathf.Clamp01(dt / leanTau));
                gripFHFilt = Vector3.Lerp(gripFHFilt, gripFH, Mathf.Clamp01(dt / leanTau));
                GripLoad = gripFHFilt; GripComShift = gripXFilt;
                Vector3 fExtOther = fExtFilt - gripFHFilt;
                Vector3 leanTan = Vector3.ClampMagnitude((-fExtOther / Mathf.Max(SupportN, 1f) * leanGain + gripXFilt / comH0) * feetFactor, maxLeanTan);
                LeanTan = leanTan;
                Vector3 upTarget = (Vector3.up + leanTan).normalized;
                if (animLayer && feetN > 0)
                {
                    Vector3 sideAx = Vector3.Cross(Vector3.up, facing);
                    float wd = Sway() * waddleDeg * walkSpeed01 * Mathf.Deg2Rad;
                    upTarget = (upTarget + sideAx * Mathf.Tan(wd)).normalized;
                }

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
                float pushW = Mathf.Max(GetUpWeight, 1f - fade);
                float tiltCap = SupportN * Mathf.Max(sEff * fade, getUpLever * pushW) * uprightCapScale;
                float yawCap = mu * SupportN * yawRadius;
                TiltSaturation = tiltCap > 1e-3f ? tauTilt.magnitude / tiltCap : 99f;
                tauTilt = Vector3.ClampMagnitude(tauTilt, tiltCap);
                tauYaw = Vector3.ClampMagnitude(tauYaw, yawCap);
                hips.AddTorque(tauTilt + tauYaw, ForceMode.Force);
            }
            fHPrev = fH + (GaitActive ? gaitFh : Vector3.zero);
            if (footMat != null)
            {
                float fr = GaitActive ? footFriction : footFrictionOff;
                footMat.dynamicFriction = footMat.staticFriction = fr;
                footMat.frictionCombine = GaitActive ? PhysicsMaterialCombine.Maximum : PhysicsMaterialCombine.Minimum;
            }

            // ── 관절 목표 자세 구동 (하체 · 팔 · 상체 · 머리) ──
            Vector3 vHc = new Vector3(vCom.x, 0f, vCom.z);
            float speed = vHc.magnitude;
            float speed01 = Mathf.Clamp01(speed / moveSpeed);
            walkSpeed01 = Grounded ? speed01 : 0f;
            walkPhase = (walkPhase + dt * speed * Mathf.PI * 2f / strideLength) % (Mathf.PI * 2f);
            float swing = Mathf.Sin(walkPhase), liftCos = Mathf.Cos(walkPhase);
            float ls = legStrength * muscle;
            if (GaitActive) GaitLegs(dt, ls);
            else if (Grounded || LimbsOnGround)
            {
                float amp = control ? 45f * speed01 : 0f;
                float thigh = -60f * down, knee = 100f * down;
                Drive(Part.UpperLegL, Quaternion.Euler(thigh - amp * swing, 0f, 0f), ls);
                Drive(Part.LowerLegL, Quaternion.Euler(knee + amp * 1.3f * Mathf.Max(0f, liftCos), 0f, 0f), ls);
                Drive(Part.UpperLegR, Quaternion.Euler(thigh + amp * swing, 0f, 0f), ls);
                Drive(Part.LowerLegR, Quaternion.Euler(knee + amp * 1.3f * Mathf.Max(0f, -liftCos), 0f, 0f), ls);
            }
            else
            {
                Drive(Part.UpperLegL, Quaternion.Euler(-30f, 0f, 0f), ls);
                Drive(Part.LowerLegL, Quaternion.Euler(60f, 0f, 0f), ls);
                Drive(Part.UpperLegR, Quaternion.Euler(-30f, 0f, 0f), ls);
                Drive(Part.LowerLegR, Quaternion.Euler(60f, 0f, 0f), ls);
            }
            if (control && pose.legs != LegPose.Gait) ApplyLegPose(pose.legs, muscle);

            UpdateStamina(dt);
            capScaleNow = muscle;
            raiseNow = control && pose.lift;
            if (raiseNow) capScaleNow *= liftCapScale;
            DriveArmPose(hands[0], control ? pose.armL : ArmPose.Rest, control && pose.gripL, muscle, -1f);
            DriveArmPose(hands[1], control ? pose.armR : ArmPose.Rest, control && pose.gripR, muscle, 1f);
            capScaleNow = muscle;
            UpdateLift(dt, control, moveWorld);

            lungeVelPrev = Vector3.ClampMagnitude(pose.lungeVel, lungeSpeed);
            float lean = Mathf.Clamp(pose.chestPitchDeg, -55f, Mathf.Max(reachLeanDeg, headbuttForwardDeg));
            float twist = pose.chestTwistDeg;
            float twistCap = animLayer ? Mathf.Max(punchTwistDeg, walkTwistDeg) : torsoTwistDeg;
            if (animLayer)
            {
                twist += Sway() * walkTwistDeg * walkSpeed01;
                lean += Mathf.Sin(SimTime * breatheHz * Mathf.PI * 2f) * breatheDeg * (1f - walkSpeed01);
            }
            float spBoost = pose.spineBoost > 0f ? pose.spineBoost : 1f;
            Drive(Part.Chest, Quaternion.Euler(crouchChestBend * crouchIn + lean, Mathf.Clamp(twist, -twistCap, twistCap), pose.chestRollDeg), muscle * spineStrength * spBoost, spineDamperScale);
            Drive(Part.Head, Quaternion.Euler(pose.headPitchDeg, 0f, 0f), muscle * headStrength * spBoost, headDamperScale);
        }

        void ApplyLegPose(LegPose lp, float muscle)
        {
            float savedCap = capScaleNow;
            capScaleNow = muscle * kickCapScale;
            float ks = kickStrength * muscle;
            switch (lp)
            {
                case LegPose.KickChamberL:
                    Drive(Part.UpperLegL, Quaternion.Euler(-45f, 0f, 0f), ks, 0.5f);
                    Drive(Part.LowerLegL, Quaternion.Euler(120f, 0f, 0f), ks, 0.5f);
                    break;
                case LegPose.KickExtendL:
                    Drive(Part.UpperLegL, Quaternion.Euler(-115f, 0f, 0f), ks, 0.1f);
                    Drive(Part.LowerLegL, Quaternion.Euler(5f, 0f, 0f), ks, 0.1f);
                    break;
                case LegPose.KickChamberR:
                    Drive(Part.UpperLegR, Quaternion.Euler(-45f, 0f, 0f), ks, 0.5f);
                    Drive(Part.LowerLegR, Quaternion.Euler(120f, 0f, 0f), ks, 0.5f);
                    break;
                case LegPose.KickExtendR:
                    Drive(Part.UpperLegR, Quaternion.Euler(-115f, 0f, 0f), ks, 0.1f);
                    Drive(Part.LowerLegR, Quaternion.Euler(5f, 0f, 0f), ks, 0.1f);
                    break;
                case LegPose.Dropkick:
                    Drive(Part.UpperLegL, Quaternion.Euler(-95f, 0f, 0f), ks, 0.15f);
                    Drive(Part.LowerLegL, Quaternion.Euler(5f, 0f, 0f), ks, 0.15f);
                    Drive(Part.UpperLegR, Quaternion.Euler(-95f, 0f, 0f), ks, 0.15f);
                    Drive(Part.LowerLegR, Quaternion.Euler(5f, 0f, 0f), ks, 0.15f);
                    break;
            }
            capScaleNow = savedCap;
        }

        void DriveArmPose(Hand h, ArmPose armPose, bool wantGrip, float muscle, float side)
        {
            if (h.grip == null && h.gripTarget != null) { h.gripTarget = null; GripBreaks++; }
            if (State == BodyState.KO)
            {
                Release(h);
                IdlePose(h, muscle);
                return;
            }
            if (!wantGrip && h.grip != null) Release(h);

            float baseCap = capScaleNow;
            bool highCap = armPose == ArmPose.Windup || armPose == ArmPose.Strike;
            capScaleNow = baseCap * (highCap ? punchCapScale : 1f);
            float armScale = muscle;

            switch (armPose)
            {
                case ArmPose.Raise:
                    if (wantGrip && h.grip == null && !Exhausted && GripCount > 0 && Opponent != null)
                    {
                        Vector3 pt = AttractPoint(h, out Vector3 ap) ? ap : Opponent.Body[Part.Chest].position;
                        AimArmAt(h, pt, reachStrength * armScale);
                        TryGrab(h);
                    }
                    else
                    {
                        Drive(h.upper, Quaternion.Euler(-(180f - raiseForwardDeg), 0f, 0f), reachStrength * armScale, 1f);
                        Drive(h.lower, Quaternion.identity, reachStrength * armScale, 1f);
                        if (wantGrip && h.grip == null && !Exhausted) TryGrab(h);
                    }
                    break;

                case ArmPose.Windup:
                    if (DirectPose) h.target = PickTarget(h);
                    if (animLayer && punchHorizontal)
                    {
                        Vector3 fw = Flat(facing).normalized, outW = Vector3.Cross(Vector3.up, fw) * side;
                        Vector3 d = Quaternion.AngleAxis(-side * hookFwdDeg, Vector3.up) * outW;
                        d = (d + Vector3.up * Mathf.Tan(hookUpDeg * Mathf.Deg2Rad)).normalized;
                        DriveUpperHinge(h, d, fw, punchStrength * armScale, 1f);
                        Drive(h.lower, Quaternion.Euler(-hookElbowDeg, 0f, 0f), punchStrength * armScale);
                    }
                    else if (animLayer)
                    {
                        Drive(h.upper, Quaternion.Euler(-guardShoulderDeg * 0.5f, 0f, side * guardOutDeg), punchStrength * armScale);
                        Drive(h.lower, Quaternion.Euler(-punchPullElbowDeg, 0f, 0f), punchStrength * armScale);
                    }
                    else
                    {
                        DriveUpper(h, ArmTargetDir(h), windupDropDeg, punchStrength * armScale, 1f);
                        Drive(h.lower, Quaternion.Euler(-windupElbowDeg, 0f, 0f), punchStrength * armScale);
                    }
                    break;

                case ArmPose.Strike:
                    if (DirectPose) h.target = PickTarget(h);
                    if (animLayer && punchHorizontal) StrikeIKHorizontal(h, side, punchStrength * armScale, strikeDamperScale);
                    else if (animLayer && punchArmIK) StrikeIK(h, punchStrength * armScale, strikeDamperScale);
                    else AimArm(h, punchStrength * armScale, strikeDamperScale);
                    break;

                case ArmPose.Reach:
                    if (h.grip == null && AttractPoint(h, out Vector3 ap2)) AimArmAt(h, ap2, reachStrength * armScale);
                    else if (h.grip != null && enableGripHold) AimArmAt(h, FistTip(h.left), reachStrength * armScale);
                    else AimArm(h, reachStrength * armScale, 1f);
                    if (wantGrip && h.grip == null && !Exhausted) TryGrab(h);
                    break;

                default:
                    if (animLayer) GuardPose(h, h.phase == HandPhase.Recover ? muscle * 2f : muscle, side);
                    else IdlePose(h, h.phase == HandPhase.Recover ? muscle * 3f : muscle);
                    break;
            }
            capScaleNow = baseCap;
        }

        // ───────────────────────── 들기 (Gang Beasts식 보조 힘, 운동량 보존) ─────────────────────────

        bool raiseNow;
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
        void UpdateLift(float dt, bool control, Vector3 moveWorld)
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
            if (staminaWhileLifting) { Stamina = Mathf.Max(0f, Stamina - liftStaminaDrain * dt); regenTimer = staminaRegenDelay; }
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
                if (Tilt < 30f && FeetGrounded && Body[Part.Hips].position.y - GroundY() > Body.RestHipHeight * 0.71f)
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
        Vector3 FootPoint(Part lowerLeg) => Body[lowerLeg].position - Body[lowerLeg].transform.up * Body.LowerLegHalf;

        bool FootNearGround(Part lowerLeg)
        {
            var t = Body[lowerLeg].transform;
            Vector3 foot = Body[lowerLeg].position - t.up * Body.LowerLegHalf;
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

        /// <summary>피격 처리: 부위·공격단계 무관, 순수 물리 충격량(m·Δv)만으로 뇌진탕 누적. KO 기상 보호(protectTime)만 유지</summary>
        public void TakeHeadHit(float impulse)
        {
            if (State == BodyState.KO) return;
            if (impulse <= koImpulseMin) return;
            float mult = protectTimer > 0f ? 1f - protectTimer / protectTime : 1f;
            Concussion += (impulse - koImpulseMin) / koImpulseScale * mult;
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

        /// <summary>rb가 이 선수의 타격 부위(주먹·발·머리)이고 타격 단계인지 판정</summary>
        public StrikeKind StrikeKindOf(Rigidbody rb)
        {
            if (DirectPose)
            {
                if (rb == Body[Part.LowerArmL] && LastPose.armL == ArmPose.Strike) return StrikeKind.Punch;
                if (rb == Body[Part.LowerArmR] && LastPose.armR == ArmPose.Strike) return StrikeKind.Punch;
                if (LastPose.legs == LegPose.Dropkick && (rb == Body[Part.LowerLegL] || rb == Body[Part.LowerLegR])) return StrikeKind.Kick;
                if (LastPose.legs == LegPose.KickExtendL && rb == Body[Part.LowerLegL]) return StrikeKind.Kick;
                if (LastPose.legs == LegPose.KickExtendR && rb == Body[Part.LowerLegR]) return StrikeKind.Kick;
                if (LastPose.chestPitchDeg >= headbuttForwardDeg * 0.7f && rb == Body[Part.Head]) return StrikeKind.Headbutt;
                return StrikeKind.None;
            }
            foreach (var h in hands)
            {
                if (h == null || Body[h.lower] != rb) continue;
                if (h.phase == HandPhase.Strike) return StrikeKind.Punch;
                if ((h.phase == HandPhase.Reach || h.phase == HandPhase.Recover) && h.t < 0.05f) return StrikeKind.Punch;
            }
            if (kickPhase == MovePhase.Strike || (kickPhase == MovePhase.Recover && kickT < 0.05f))
            {
                if (kickAir && (rb == Body[Part.LowerLegL] || rb == Body[Part.LowerLegR])) return StrikeKind.Kick;
                if (rb == Body[kickLeft ? Part.LowerLegL : Part.LowerLegR]) return StrikeKind.Kick;
            }
            if ((headbuttPhase == MovePhase.Strike || (headbuttPhase == MovePhase.Recover && headbuttT < 0.05f)) && rb == Body[Part.Head])
                return StrikeKind.Headbutt;
            return StrikeKind.None;
        }

        public bool IsStrikingWith(Rigidbody rb) => StrikeKindOf(rb) != StrikeKind.None;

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
                    h.impulse = rb.mass * h.impactDv;
                    HeadHits.Add(h);
                    // 뉴턴 법선 충돌 Δv 기반 피해 — 몸통·머리(Hips/Chest/Head) 피격만 뇌진탕
                    if (k <= (int)Part.Head && (!damageHeadOnly || h.isHead) && h.impactDv > best)
                        best = h.impactDv;
                    contactPending[k] = false;
                }
                if (updateBaseline) { partDvPrev[k] = dv; partVelPrev[k] = v; }
            }
            if (best > koImpulseMin) TakeHeadHit(best);
        }

        public int Whiffs;

        /// <summary>내 타격 부위가 상대 몸에 닿음 → 헛치기 아님</summary>
        public void NoteConnect(Rigidbody part)
        {
            foreach (var h in hands) if (h != null && Body[h.lower] == part) h.connected = true;
            if (part == Body[Part.Head] && headbuttPhase == MovePhase.Strike) headbuttConnected = true;
        }

        // ───────────────────────── 스태미나 ─────────────────────────

        void UpdateStamina(float dt)
        {
            // 잡은 손별 소모 (들고 있어도 잡기는 잡기). 들기·걷기 자체의 추가 소모 없음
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

        // ───────────────────────── 손 자세 보조 (가드 · IK · 조준 · 잡기) ─────────────────────────

        /// <summary>
        /// 동작 층 평상시 팔: 서 있으면 가드 (팔꿈치 굽혀 주먹을 가슴 앞) + 걸을 때 팔 앞뒤 흔들기,
        /// 넘어져 있으면 바닥 짚기 (팔을 앞아래로 뻗어 손으로 받침)
        /// </summary>
        void GuardPose(Hand h, float strength, float side)
        {
            if (State == BodyState.KO) { IdlePose(h, strength); return; }
            if (!FeetGrounded && LimbsOnGround)
            {
                if (groundPushArms)
                {
                    // 바닥 기준 짚기: 몸이 옆으로 누워도 양손이 각자 어깨 아래 바닥 (앞·바깥으로 조금)을 향해 뻗음
                    Vector3 sh = Shoulder(h);
                    Vector3 outW = Body[h.upper].position - Body[Part.Chest].position; outW.y = 0f;
                    outW = outW.sqrMagnitude > 1e-4f ? outW.normalized : Vector3.Cross(Vector3.up, facing) * side;
                    float gy = Physics.Raycast(sh, Vector3.down, out var gh, 2f, ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore) ? gh.point.y : sh.y - 1f;
                    Vector3 pt = new Vector3(sh.x, gy - 0.05f, sh.z) + facing * pushReachFwd + outW * pushReachOut;
                    AimArmAt(h, pt, guardStrength * strength * 2f);
                    return;
                }
                Drive(h.upper, Quaternion.Euler(-pushUpShoulderDeg, 0f, side * 10f), guardStrength * strength * 2f);
                Drive(h.lower, Quaternion.Euler(-pushUpElbowDeg, 0f, 0f), guardStrength * strength * 2f);
                return;
            }
            // 오른팔은 왼다리와 같이 (걷기 위상 반대)
            if (restArmsDown) { ArmsDownPose(h, strength, side); return; }
            float sw = Sway() * walkArmSwingDeg * walkSpeed01 * (h.left ? 1f : -1f);
            Drive(h.upper, Quaternion.Euler(-guardShoulderDeg + sw, 0f, side * guardOutDeg), guardStrength * strength);
            Drive(h.lower, Quaternion.Euler(-guardElbowDeg, 0f, 0f), guardStrength * strength);
        }

        /// <summary>
        /// 펀치 팔 2관절 IK: 어깨 → 목표점 거리 d가 팔 길이보다 짧으면 위팔을 아래로 α만큼 내리고 팔꿈치를 굽혀
        /// 주먹 끝이 목표점에 오게 함 (팔꿈치는 아래로, 주먹은 목표선 위). 목표점 = 목표 부위 중심 + 관통 여유
        /// </summary>
        void StrikeIK(Hand h, float strength, float damperScale)
        {
            Vector3 sh = Shoulder(h);
            Vector3 dir = ArmTargetDir(h);
            float d = h.L1 + h.L2;
            if (h.target != null)
            {
                Vector3 center = AimCenter(), aim = InputAimDir();
                Vector3 tp = h.target.position;
                Vector3 inputPt = center + aim * (tp - center).magnitude;
                Vector3 pt = Vector3.Lerp(inputPt, tp, autoAimWeight);
                d = (pt - sh).magnitude + punchIKThrough;
            }
            float L1 = h.L1, L2 = h.L2;
            d = Mathf.Clamp(d, Mathf.Abs(L1 - L2) + 0.05f, L1 + L2);
            float cosA = Mathf.Clamp((L1 * L1 + d * d - L2 * L2) / (2f * L1 * d), -1f, 1f);
            float alpha = Mathf.Acos(cosA) * Mathf.Rad2Deg;
            float cosK = Mathf.Clamp((L1 * L1 + L2 * L2 - d * d) / (2f * L1 * L2), -1f, 1f);
            float bend = 180f - Mathf.Acos(cosK) * Mathf.Rad2Deg;
            DriveUpper(h, dir, alpha, strength, damperScale);
            Drive(h.lower, Quaternion.Euler(-bend, 0f, 0f), strength, damperScale);
        }

        /// <summary>동작 층 내린 팔: 살짝 앞·바깥, 팔꿈치 조금 굽힘, 걸을 때 앞뒤 흔들기</summary>
        void ArmsDownPose(Hand h, float strength, float side)
        {
            float sw = Sway() * walkArmSwingDeg * walkSpeed01 * (h.left ? 1f : -1f);
            Drive(h.upper, Quaternion.Euler(-downShoulderDeg + sw, 0f, side * downOutDeg), downStrength * strength);
            Drive(h.lower, Quaternion.Euler(-downElbowDeg, 0f, 0f), downStrength * strength);
        }

        void IdlePose(Hand h, float strength)
        {
            // 평상시 팔: 내린 자세 (Gang Beasts 방식)
            Drive(h.upper, Quaternion.Euler(-10f, 0f, h.left ? -8f : 8f), idleArmStrength * strength);
            Drive(h.lower, Quaternion.Euler(-20f, 0f, 0f), idleArmStrength * strength);
        }

        Vector3 Shoulder(Hand h) => Body[h.upper].transform.TransformPoint(Body.joints[(int)h.upper].anchor);
        Vector3 AimCenter() => Body[Part.Chest].position + Vector3.up * Body.ShoulderAboveChest; // 가슴 위쪽 중심선

        Vector3 InputAimDir()
        {
            float p = Mathf.Clamp(currentPitch, -1f, 1f) * aimPitchRangeDeg * Mathf.Deg2Rad;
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

        /// <summary>
        /// 위팔을 월드 방향 dir로, 팔꿈치 축은 세로 (아래팔이 수평면에서 접힘). 접히는 쪽 = bendToward 쪽
        /// </summary>
        void DriveUpperHinge(Hand h, Vector3 dir, Vector3 bendToward, float strength, float damperScale)
        {
            var chestInv = Quaternion.Inverse(Body[Part.Chest].rotation);
            Vector3 Y = chestInv * (-dir.normalized);
            Vector3 X = Vector3.ProjectOnPlane(chestInv * Vector3.up, Y);
            if (X.sqrMagnitude < 1e-4f) X = Vector3.ProjectOnPlane(chestInv * bendToward, Y);
            X.Normalize();
            Vector3 Z = Vector3.Cross(X, Y);
            if (Vector3.Dot(Z, chestInv * bendToward) < 0f) { X = -X; Z = -Z; }
            Drive(h.upper, Quaternion.LookRotation(Z, Y), strength, damperScale);
        }

        /// <summary>수평 펀치 타격: 2관절 IK를 수평면에서 (팔꿈치가 바깥으로, 아래팔이 안쪽으로 접힘)</summary>
        void StrikeIKHorizontal(Hand h, float side, float strength, float damperScale)
        {
            Vector3 sh = Shoulder(h);
            Vector3 dir = ArmTargetDir(h);
            float d = h.L1 + h.L2;
            if (h.target != null)
            {
                Vector3 center = AimCenter(), aim = InputAimDir();
                Vector3 tp = h.target.position;
                Vector3 inputPt = center + aim * (tp - center).magnitude;
                Vector3 pt = Vector3.Lerp(inputPt, tp, autoAimWeight);
                d = (pt - sh).magnitude + punchIKThrough;
            }
            float L1 = h.L1, L2 = h.L2;
            d = Mathf.Clamp(d, Mathf.Abs(L1 - L2) + 0.05f, L1 + L2);
            float alpha = Mathf.Acos(Mathf.Clamp((L1 * L1 + d * d - L2 * L2) / (2f * L1 * d), -1f, 1f)) * Mathf.Rad2Deg;
            float bend = 180f - Mathf.Acos(Mathf.Clamp((L1 * L1 + L2 * L2 - d * d) / (2f * L1 * L2), -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, dir).normalized;
            if (up.sqrMagnitude < 1e-4f) up = Vector3.up;
            Vector3 upper = Quaternion.AngleAxis(side * alpha, up) * dir;
            DriveUpperHinge(h, upper, dir, strength, damperScale);
            Drive(h.lower, Quaternion.Euler(-bend, 0f, 0f), strength, damperScale);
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
            float relSpd = c.relativeVelocity.magnitude;
            float vn = c.contactCount > 0 ? Mathf.Abs(Vector3.Dot(c.relativeVelocity, c.GetContact(0).normal)) : 0f;
            float mMe = partIndex >= 0 && partIndex < owner.Body.bodies.Length && owner.Body.bodies[partIndex] != null ? owner.Body.bodies[partIndex].mass : 1f;
            if (c.rigidbody == null || c.rigidbody.GetComponentInParent<Ragdoll>() == null)
            {
                owner.ReportGroundContact(partIndex);
                // 벽·바닥에 수직으로 강하게 부딪힌 충격도 동일 기준(v_n >= koMinRelSpeed)으로 피해 (발 착지 제외)
                bool isFoot = partIndex == (int)Part.LowerLegL || partIndex == (int)Part.LowerLegR;
                if (enter && !isFoot && vn >= owner.koMinRelSpeed)
                {
                    owner.ReportHeadContact(new HeadHit
                    {
                        part = partIndex, isHead = isHead,
                        colImpulse = c.impulse.magnitude, relSpeed = relSpd, normalSpeed = vn, impactDv = vn, time = owner.SimTime,
                        fromFighter = false, by = c.collider != null ? c.collider.name : "world", enter = true,
                    });
                }
                return;
            }
            var attacker = c.rigidbody.GetComponentInParent<ProtoFighter>();
            bool fromFighter = attacker != null && attacker != owner;
            if (fromFighter && (enter || relSpd > 1f)) owner.ReportBodyContact(attacker, c.rigidbody);
            if (!fromFighter) return;
            string by = c.rigidbody.name;
            var sk = attacker.StrikeKindOf(c.rigidbody);
            if (vn >= owner.koMinRelSpeed)
            {
                float mOther = c.rigidbody.mass;
                float dvContact = vn * (mOther / (mMe + mOther));
                owner.ReportHeadContact(new HeadHit
                {
                    part = partIndex, isHead = isHead,
                    colImpulse = c.impulse.magnitude, relSpeed = relSpd, normalSpeed = vn, impactDv = dvContact, time = owner.SimTime,
                    fromFighter = true, attacker = attacker, by = by, byBody = c.rigidbody, hitDir = c.rigidbody.linearVelocity, byArm = by.Contains("Arm"), enter = enter,
                    byStrike = sk != StrikeKind.None, strikeKind = sk,
                });
            }
            if (sk != StrikeKind.None) attacker.NoteConnect(c.rigidbody);
        }
    }
}
