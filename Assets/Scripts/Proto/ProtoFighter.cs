using System.Collections.Generic;
using UnityEngine;

namespace RagdollFight.Proto
{
    /// <summary>게임패드 수준 입력 (상위 계층 ProtoInputAdapter가 PoseTarget으로 변환)</summary>
    public struct ProtoInput
    {
        public Vector2 move;
        public Vector2 aim;
        public float pitch;
        public bool handL, handR;
        public bool raise;
        public bool jump, kick, headbutt;
    }

    public enum StrikeKind { None, Punch, Kick, Headbutt }

    /// <summary>피격 기록 (뉴턴 법선 충돌 기반)</summary>
    public struct HeadHit
    {
        public float impulse;
        public int part;
        public bool isHead;
        public float colImpulse;
        public float relSpeed, normalSpeed, impactDv, time;
        public string by;
        public bool byArm;
        public bool fromFighter;
        public ProtoFighter attacker;
        public Rigidbody byBody;
        public Vector3 hitDir;
        public bool byStrike;
        public StrikeKind strikeKind;
        public bool enter;
    }

    public enum BodyState { Active, KO }
    public enum HandPhase { Idle, Windup, Strike, Reach, Recover }

    /// <summary>
    /// [하위 계층: 순수 물리 신체]
    /// 오직 물리 공간(중력·마찰·지면반력)과 신체 부위(부위별 최대 토크·스프링/댐퍼·잡기·스태미나·뉴턴 충돌 KO) 파라미터만 가진다.
    /// 동작 이름(펀치·킥·가드·만세)이나 기술별 근력 배율 없이, StepPose(PoseTarget, dt)로 전달된 관절 목표 회전과 긴장도(0..1)만 구동한다.
    /// </summary>
    public class ProtoFighter : MonoBehaviour
    {
        [Header("지면 · 마찰 · 지지")]
        public float mu = 0.8f;
        public float supportHalfWidth = 0.25f;
        public float yawRadius = 0.10f;
        public float maxSupportG = 2.0f;
        public float hoverSpring = 120f, hoverDamper = 14f;
        public float footContactDist = 0.12f;
        public bool enableGroundPush = true;
        public float limbSupportG = 1.5f;
        public float limbSupportMin = 0.15f, limbSupportMax = 0.5f;
        public float getUpLever = 0.4f;

        [Header("이동 · 직립 · 체형")]
        public bool scaleGeometry = true;
        public float bodyDrag = 0.05f, bodyAngularDrag = 0.5f;
        public float moveSpeed = 2.5f, moveAccel = 12f, turnSpeed = 8f;
        public float uprightKp = 2200f, uprightKd = 150f, uprightCapScale = 4f;
        public float crouchDepth = 0.3f, strideLength = 1.0f;
        public float waddleDeg = 9f;
        public float jumpSpeed = 4.2f, jumpForwardBoost = 1.2f;

        [Header("보행 물리 (gait)")]
        public bool gaitMode = true;
        public float gaitMoveSpeed = 1.6f;
        public float swingTime = 0.2f, stepHeight = 0.08f;
        public float stepTrigger = 0.05f, stanceHalfWidth = 0.13f, stepReach = 0.28f;
        public float stepShort = 0.12f, replantDist = 0.04f;
        public float ankleKp = 30f, ankleHalf = 0.08f;
        public float stanceKp = 500f, stanceKd = 30f, stanceMax = 250f;
        public float swingKp = 600f, swingKd = 40f, footPress = 0.25f;
        public float footFriction = 0.9f, footFrictionOff = 0.05f;
        public bool moveForceAtFoot = false;

        [Header("신체 근육 전역 배율 (부위별 최대치는 MaxTorque / MaxSpring / MaxDamper 테이블 단일 정의)")]
        public float muscleCapScale = 1.0f;
        public float limpEffort = 0.03f;

        [Header("잡기 · 들기 (작용-반작용) · 스태미나")]
        public float grabRadius = 0.16f;
        public float gripBreakForce = 1500f;
        public bool enableLiftAssist = true;
        public float liftMaxG = 2.5f;
        public float liftHeight = 2.0f, liftForward = 0.25f, liftMinAhead = 0.15f;
        public float liftKp = 70f, liftKd = 14f;
        public float liftHorizScale = 0.0f;
        public float staminaDrainPerHand = 0.07f;
        public float staminaDrainLiftPerG = 0.14f;
        public float staminaRegen = 0.35f, staminaRegenDelay = 0.5f, regrabThreshold = 0.3f;

        [Header("뉴턴 법선 충돌 · KO")]
        public float koMinRelSpeed = 3.6f, koImpulseMin = 0.35f, koImpulseScale = 10.0f;
        public float concussionDecay = 0.05f;
        public float koBaseTime = 5.0f, koPerCount = 1.5f, koMaxTime = 9.0f;
        public float protectTime = 3.0f;
        public float statDownTiltDeg = 60f, statDownConfirm = 0.3f;
        public float fallCauseWindow = 1.0f;

        // ── 신체 부위별 단일 물리 스펙 (effort = 1.0 전력 수축 기준, 기술별 예외 배율 없음) ──
        // 순서: Hips, Chest, Head, UpperArmL, LowerArmL, UpperArmR, LowerArmR, UpperLegL, LowerLegL, UpperLegR, LowerLegR
        static readonly float[] MaxTorque =
        {
            0f, 720f, 144f,
            336f, 224f, 336f, 224f,
            1050f, 770f, 1050f, 770f,
        };

        static readonly float[] MaxSpring =
        {
            0f, 4800f, 612f,
            3300f, 1650f, 3300f, 1650f,
            2100f, 1400f, 2100f, 1400f,
        };

        static readonly float[] MaxDamper =
        {
            0f, 384f, 40.8f,
            220f, 110f, 220f, 110f,
            140f, 88f, 140f, 88f,
        };

        // ── 상위 계층 어댑터 · 입력 인터페이스 ──
        public readonly ProtoInputAdapter Controller = new ProtoInputAdapter();
        public Ragdoll Body { get; private set; }
        public ProtoFighter Opponent;
        public ProtoInput Input;
        public bool DirectPose;
        public PoseTarget TargetPose;
        public PoseTarget LastPose { get; private set; }

        // ── 상태 · 통계 ──
        public BodyState State { get; private set; } = BodyState.Active;
        public float Stamina { get; private set; } = 1f;
        public bool Exhausted { get; private set; }
        public float Concussion { get; private set; }
        public float SupportN { get; private set; }
        public bool Grounded { get; private set; }
        public bool FeetGrounded { get; private set; }
        public bool LimbsOnGround { get; private set; }
        public bool IsDown { get; private set; }
        public bool IsLifting { get; private set; }
        public bool GaitActive { get; private set; }
        public float GetUpWeight { get; private set; }
        public float TiltSaturation { get; private set; }
        public float SupportHalfWidthNow { get; private set; }
        public Vector3 ExternalForce { get; private set; }
        public float SimTime;
        public int KoCount, FallCount, GetUpCount, ForcedReleases, GripBreaks, JumpCount, Steps;
        public float LastKoDuration, LastGetUpDuration, TimeDown, TimeKO, FootSlip;
        public readonly List<HeadHit> HeadHits = new List<HeadHit>();
        public readonly Dictionary<string, int> FallCauses = new Dictionary<string, int>();

        // 상위 계층 통계/상태 전달자 (기존 테스트·관측 호환)
        public HandPhase PhaseL => Controller.PhaseL;
        public HandPhase PhaseR => Controller.PhaseR;
        public int PunchCount => Controller.PunchCount;
        public int KickCount => Controller.KickCount;
        public int HeadbuttCount => Controller.HeadbuttCount;
        public int Whiffs => Controller.Whiffs;
        public Vector3 Facing => facing;
        public float SwaySignal => GaitActive ? gaitSway : Mathf.Sin(walkPhase);
        public float WalkSpeed01 => walkSpeed01;
        public bool IsHandGripping(bool left) => hands[left ? 0 : 1]?.grip != null;
        public int GripCount => (hands[0].grip != null ? 1 : 0) + (hands[1].grip != null ? 1 : 0);
        public float Tilt => Vector3.Angle(Body[Part.Chest].transform.up, Vector3.up);
        public float HipTilt => Vector3.Angle(Body[Part.Hips].transform.up, Vector3.up);
        public Vector3 FistTip(bool left) => Body[left ? Part.LowerArmL : Part.LowerArmR].transform.TransformPoint(0f, -1f, 0f);
        public Vector3 ShoulderPos(bool left) { var h = hands[left ? 0 : 1]; return Body[h.upper].transform.TransformPoint(Body.joints[(int)h.upper].anchor); }
        public Vector3 AimCenterPos() => Body[Part.Chest].position + Vector3.up * Body.ShoulderAboveChest;
        public void ArmLengths(bool left, out float L1, out float L2) { var h = hands[left ? 0 : 1]; L1 = h.L1; L2 = h.L2; }
        public Vector3 FootPointPublic(bool left) => FootPoint(left ? Part.LowerLegL : Part.LowerLegR);
        public bool FootNearGroundPublic(bool left) => FootNearGround(left ? Part.LowerLegL : Part.LowerLegR);
        public string DebugHand(bool left)
        {
            var h = hands[left ? 0 : 1];
            string gn = h.grip == null ? "-" : h.gripTarget == null ? "WORLD" : h.gripTarget.name;
            return Controller.DebugHand(left, gn);
        }
        public bool IsGripping(ProtoFighter f)
        {
            foreach (var h in hands)
                if (h.grip != null && h.gripTarget != null && f.Body.Owns(h.gripTarget)) return true;
            return false;
        }
        public void ForceKO() => EnterKO();

        /// <summary>현재 기준 신체·어댑터 기본값 적용 (Init() 전에 호출). 기본값 자체가 기준 설정이므로 호환용으로 유지</summary>
        public void ApplyBasePreset() { }

        /// <summary>이름으로 파라미터 덮어쓰기 (신체 Layer 2 → 어댑터 Layer 1 순서로 탐색)</summary>
        public bool ApplyParam(string name, string rawVal)
        {
            var fi = typeof(ProtoFighter).GetField(name);
            if (fi != null)
            {
                object val = fi.FieldType == typeof(bool) ? (object)bool.Parse(rawVal) : float.Parse(rawVal, System.Globalization.CultureInfo.InvariantCulture);
                fi.SetValue(this, val);
                return true;
            }
            var ci = typeof(ProtoInputAdapter).GetField(name);
            if (ci != null)
            {
                object val = ci.FieldType == typeof(bool) ? (object)bool.Parse(rawVal) : float.Parse(rawVal, System.Globalization.CultureInfo.InvariantCulture);
                ci.SetValue(Controller, val);
                return true;
            }
            return false;
        }

        class HandGrip
        {
            public Part upper, lower;
            public bool left;
            public FixedJoint grip;
            public Rigidbody gripTarget;
            public Vector3 gripPoint;
            public float L1, L2;
        }

        class Foot
        {
            public Part upper, lower;
            public bool swing, stance;
            public float t, L1, L2, sideSign;
            public Vector3 start, planted, target;
        }

        readonly HandGrip[] hands = new HandGrip[2];
        readonly Foot[] feet = new Foot[2];
        PhysicsMaterial footMat;
        float legScale = 1f;
        Vector3 facing = Vector3.forward;
        Vector3 stepVelPrev, fHPrev, vComPrev, gaitFh;
        float walkSpeed01, walkPhase, gaitSway, stateTimer, fallTimer, downTimer, protectTimer, regenTimer, jumpAirTimer, diveTimer, liftLoadPrev, carriedMassPrev;
        Vector3 carriedComPrev;
        float lastStruckTime = -99f, lastBodyContactTime = -99f;
        readonly float[] partGroundTime = { -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f, -99f };
        readonly Vector3[] partVelPrev = new Vector3[Ragdoll.PartCount];
        readonly bool[] contactPending = new bool[Ragdoll.PartCount];
        readonly HeadHit[] pendingHits = new HeadHit[Ragdoll.PartCount];
        static readonly Part[] LimbParts = { Part.Hips, Part.Chest, Part.LowerArmL, Part.LowerArmR, Part.UpperArmL, Part.UpperArmR, Part.UpperLegL, Part.UpperLegR };
        readonly List<Vector3> supportPts = new List<Vector3>();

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
            hands[0] = new HandGrip { upper = Part.UpperArmL, lower = Part.LowerArmL, left = true };
            hands[1] = new HandGrip { upper = Part.UpperArmR, lower = Part.LowerArmR, left = false };
            legScale = Body.LegLength / 0.73f;
            if (scaleGeometry)
            {
                float armK = Body.ArmLength / 0.73f, hK = Body.Height / 1.95f;
                Controller.ScaleGeometry(armK);
                crouchDepth *= legScale;
                strideLength *= legScale;
                liftHeight *= hK;
            }
            foreach (var rb in Body.bodies) { rb.linearDamping = bodyDrag; rb.angularDamping = bodyAngularDrag; }
            InitFeet();
        }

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
                Vector3 sh = ShoulderPos(h.left), el = Body[h.lower].transform.TransformPoint(Body.joints[(int)h.lower].anchor);
                h.L1 = (el - sh).magnitude; h.L2 = (FistTip(h.left) - el).magnitude;
            }
            if (gaitMode)
            {
                footMat = new PhysicsMaterial("Foot") { dynamicFriction = footFriction, staticFriction = footFriction, bounciness = 0f, frictionCombine = PhysicsMaterialCombine.Maximum };
                foreach (var part in new[] { Part.LowerLegL, Part.LowerLegR }) Body[part].GetComponent<Collider>().sharedMaterial = footMat;
            }
        }

        // ───────────────────────── 메인 스텝 (2계층) ─────────────────────────

        public void Step(float dt)
        {
            if (DirectPose) { StepPose(TargetPose, dt); return; }
            var pose = Controller.BuildPose(this, Input, dt);
            StepPose(pose, dt);
        }

        /// <summary>
        /// [하위 계층] 순수 신체 목표 자세(PoseTarget)만을 받아 물리 제약 안에서 몸을 구동한다.
        /// </summary>
        public void StepPose(PoseTarget pose, float dt)
        {
            LastPose = pose;
            SimTime += dt;
            ResolveContacts(true);
            if (protectTimer > 0f) protectTimer -= dt;
            if (jumpAirTimer > 0f) jumpAirTimer = Mathf.Max(0f, jumpAirTimer - dt);
            if (diveTimer > 0f) diveTimer = Mathf.Max(0f, diveTimer - dt);
            Concussion = Mathf.Max(0f, Concussion - concussionDecay * dt);

            UpdateBodyState(dt);
            bool control = State != BodyState.KO;

            var hips = Body[Part.Hips];
            float g = -Physics.gravity.y;
            float M = Body.TotalMass;
            Vector3 vCom = ComVelocity();
            Vector3 com = Com();
            if (dt > 0f && SimTime > dt)
            {
                Vector3 fExt = Vector3.ClampMagnitude(Flat3((vCom - vComPrev) / dt) * M - fHPrev, mu * M * g);
                ExternalForce = Vector3.Lerp(ExternalForce, fExt, Mathf.Clamp01(dt / 0.15f));
            }
            vComPrev = vCom;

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
            GetUpWeight = control && feetN == 0 && LimbsOnGround ? 1f : 0f;
            float capG = !control ? 0f : feetN > 0 ? maxSupportG : (LimbsOnGround ? limbSupportG : 0f);
            Grounded = hipRay && capG > 0f;

            float crouch = control && FeetGrounded ? Mathf.Clamp01(pose.crouch) : 0f;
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
            // 공중 수평 회전 펄스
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
                float targetH = Body.RestHipHeight - crouchDepth * crouch;
                float acc = Mathf.Clamp(g + hoverSpring * (targetH - hipH) - hoverDamper * vCom.y, 0f, capG * g);
                float ownSupportN = acc * M;
                // 운반 하중 비율: 같은 체중 상대를 들면 자연스럽게 이동 속도·추진 여력이 반감
                float carryRatio = carriedMassPrev > 1e-3f ? M / (M + carriedMassPrev) : 1f;
                float spd = (gaitMode ? gaitMoveSpeed : moveSpeed) * carryRatio;
                SupportN = ownSupportN + liftLoadPrev * Mathf.Max(feetFactor, GetUpWeight);
                GaitActive = gaitMode && control && feetN > 0;
                if (GaitActive)
                {
                    float comHg = Mathf.Max(0.1f, com.y - (hips.position.y - hipH));
                    SupportN = GaitSupport(dt, SupportN, com, vCom, comHg, moveWorld * spd + stepVelPrev, g, hit, pose.legL.overrideGait, pose.legR.overrideGait);
                }
                else
                {
                    Vector3 fUp = Vector3.up * SupportN;
                    hips.AddForce(fUp, ForceMode.Force);
                    ApplyToGround(hit, -fUp);
                }

                if (feetN > 0)
                {
                    Vector3 vH = new Vector3(vCom.x, 0f, vCom.z);
                    fH = (moveWorld * spd + (control ? stepVelPrev : Vector3.zero) - vH) * (moveAccel * M);
                    fH = Vector3.ClampMagnitude(fH, mu * ownSupportN * feetFactor);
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

                Vector3 upTarget = Vector3.up;
                if (feetN > 0 && waddleDeg > 0f)
                {
                    Vector3 sideAx = Vector3.Cross(Vector3.up, facing);
                    float wd = SwaySignal * waddleDeg * walkSpeed01 * Mathf.Deg2Rad;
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
                // 합성 질량중심(본인 + 들고 있는 대상)으로 지지영역 이탈(균형 붕괴) 계산
                Vector3 balanceCom = carriedMassPrev > 1e-3f
                    ? (com * M + carriedComPrev * carriedMassPrev) / (M + carriedMassPrev)
                    : com;
                Vector3 off = balanceCom - center; off.y = 0f;
                float fade = Mathf.Clamp01(1f - (off.magnitude - sEff) / sEff);
                float pushW = Mathf.Max(GetUpWeight, 1f - fade);
                // 상대를 든다고 내 발목·골반 균형 토크 상한이 공짜로 2배가 되지 않도록 ownSupportN 사용
                float tiltCap = ownSupportN * Mathf.Max(sEff * fade, getUpLever * pushW) * uprightCapScale;
                float yawCap = mu * ownSupportN * yawRadius;
                TiltSaturation = tiltCap > 1e-3f ? tauTilt.magnitude / tiltCap : 99f;
                hips.AddTorque(Vector3.ClampMagnitude(tauTilt, tiltCap) + Vector3.ClampMagnitude(tauYaw, yawCap), ForceMode.Force);
            }
            fHPrev = fH + (GaitActive ? gaitFh : Vector3.zero);
            if (footMat != null)
            {
                float fr = GaitActive ? footFriction : footFrictionOff;
                footMat.dynamicFriction = footMat.staticFriction = fr;
                footMat.frictionCombine = GaitActive ? PhysicsMaterialCombine.Maximum : PhysicsMaterialCombine.Minimum;
            }

            // ── 순수 관절 목표 자세 구동 (다리 · 팔 · 몸통 · 머리) ──
            float speed = new Vector3(vCom.x, 0f, vCom.z).magnitude;
            float speed01 = Mathf.Clamp01(speed / moveSpeed);
            walkSpeed01 = Grounded ? speed01 : 0f;
            walkPhase = (walkPhase + dt * speed * Mathf.PI * 2f / strideLength) % (Mathf.PI * 2f);
            DriveLegs(pose, dt, control, crouch, speed01);

            UpdateStamina(dt);
            DriveArm(0, pose.armL, control && pose.gripL, control);
            DriveArm(1, pose.armR, control && pose.gripR, control);
            UpdateLift(control && pose.lift);

            stepVelPrev = control ? pose.stepVel : Vector3.zero;
            DriveJoint(Part.Chest, Quaternion.Euler(pose.chestEuler), control ? pose.chestEffort : limpEffort, pose.chestDamperScale);
            DriveJoint(Part.Head, Quaternion.Euler(pose.headEuler), control ? pose.headEffort : limpEffort, pose.headDamperScale);
        }

        void DriveArm(int idx, LimbPose arm, bool wantGrip, bool control)
        {
            var h = hands[idx];
            if (h.grip == null && h.gripTarget != null) { h.gripTarget = null; GripBreaks++; }
            if (!control)
            {
                Release(h);
                DriveJoint(h.upper, Quaternion.Euler(-10f, 0f, h.left ? -8f : 8f), limpEffort);
                DriveJoint(h.lower, Quaternion.Euler(-20f, 0f, 0f), limpEffort);
                return;
            }
            if (!wantGrip && h.grip != null) Release(h);
            DriveJoint(h.upper, arm.upperRot, arm.effort, arm.damperScale);
            DriveJoint(h.lower, arm.lowerRot, arm.effort, arm.damperScale);
            if (wantGrip && h.grip == null && !Exhausted) TryGrab(h);
        }

        void DriveLegs(PoseTarget pose, float dt, bool control, float crouch, float speed01)
        {
            float baseEff = control ? (pose.legL.effort > 0f ? pose.legL.effort : 0.285f) : limpEffort;
            if (GaitActive)
            {
                GaitLegs(dt, baseEff, pose.legL.overrideGait, pose.legR.overrideGait);
            }
            else if (Grounded || LimbsOnGround)
            {
                float swing = Mathf.Sin(walkPhase), liftCos = Mathf.Cos(walkPhase);
                float amp = control ? 45f * speed01 : 0f;
                float thigh = -60f * crouch, knee = 100f * crouch;
                if (!pose.legL.overrideGait || !control)
                {
                    DriveJoint(Part.UpperLegL, Quaternion.Euler(thigh - amp * swing, 0f, 0f), baseEff);
                    DriveJoint(Part.LowerLegL, Quaternion.Euler(knee + amp * 1.3f * Mathf.Max(0f, liftCos), 0f, 0f), baseEff);
                }
                if (!pose.legR.overrideGait || !control)
                {
                    DriveJoint(Part.UpperLegR, Quaternion.Euler(thigh + amp * swing, 0f, 0f), baseEff);
                    DriveJoint(Part.LowerLegR, Quaternion.Euler(knee + amp * 1.3f * Mathf.Max(0f, -liftCos), 0f, 0f), baseEff);
                }
            }
            else
            {
                if (!pose.legL.overrideGait || !control)
                {
                    DriveJoint(Part.UpperLegL, Quaternion.Euler(-30f, 0f, 0f), baseEff);
                    DriveJoint(Part.LowerLegL, Quaternion.Euler(60f, 0f, 0f), baseEff);
                }
                if (!pose.legR.overrideGait || !control)
                {
                    DriveJoint(Part.UpperLegR, Quaternion.Euler(-30f, 0f, 0f), baseEff);
                    DriveJoint(Part.LowerLegR, Quaternion.Euler(60f, 0f, 0f), baseEff);
                }
            }
            if (control && pose.legL.overrideGait)
            {
                DriveJoint(Part.UpperLegL, pose.legL.upperRot, pose.legL.effort, pose.legL.damperScale);
                DriveJoint(Part.LowerLegL, pose.legL.lowerRot, pose.legL.effort, pose.legL.damperScale);
            }
            if (control && pose.legR.overrideGait)
            {
                DriveJoint(Part.UpperLegR, pose.legR.upperRot, pose.legR.effort, pose.legR.damperScale);
                DriveJoint(Part.LowerLegR, pose.legR.lowerRot, pose.legR.effort, pose.legR.damperScale);
            }
        }

        // ───────────────────────── 보행 물리 (Gait) ─────────────────────────

        Vector3 HipJoint(Part upperLeg) => Body[upperLeg].transform.TransformPoint(Body.joints[(int)upperLeg].anchor);
        Vector3 KneeJoint(Part lowerLeg) => Body[lowerLeg].transform.TransformPoint(Body.joints[(int)lowerLeg].anchor);

        void LegIK(Foot f, Vector3 footTarget, float effort)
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
            DriveJoint(f.upper, Quaternion.Euler((p - alpha) * Mathf.Rad2Deg, 0f, r * Mathf.Rad2Deg), effort);
            DriveJoint(f.lower, Quaternion.Euler(bend * Mathf.Rad2Deg, 0f, 0f), effort);
        }

        float GaitSupport(float dt, float Ntotal, Vector3 com, Vector3 vCom, float comH, Vector3 vDes, float g, RaycastHit groundHit, bool skipL, bool skipR)
        {
            var hips = Body[Part.Hips];
            Vector3 side = Vector3.Cross(Vector3.up, facing);
            Vector3 cp = com + new Vector3(vCom.x, 0f, vCom.z) * Mathf.Sqrt(Mathf.Max(0.05f, comH) / g) - vDes * stepShort;
            Vector3 hipFlat = hips.position; hipFlat.y = 0f;
            float groundY = groundHit.point.y;

            bool anySwing = false;
            foreach (var f in feet)
            {
                f.target = cp + side * (f.sideSign * stanceHalfWidth); f.target.y = 0f;
                Vector3 rel = f.target - (hipFlat + side * (f.sideSign * stanceHalfWidth));
                f.target = hipFlat + side * (f.sideSign * stanceHalfWidth) + Vector3.ClampMagnitude(rel, stepReach);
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
                    float err = e.magnitude + (f.stance ? 0f : 1f);
                    if (err > worstErr) { worstErr = err; worst = f; }
                }
                Foot other = worst == feet[0] ? feet[1] : feet[0];
                float need = vDes.sqrMagnitude > 0.01f ? stepTrigger * 0.5f : stepTrigger;
                if (worst != null && worstErr > need && other.stance)
                {
                    worst.swing = true; worst.stance = false; worst.t = 0f; worst.start = worst.planted; Steps++;
                }
            }

            Foot a = feet[0].stance && !skipL ? feet[0] : null, b = feet[1].stance && !skipR ? feet[1] : null;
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
                Vector3 l = com - f.planted;
                if (l.y < 0.05f) continue;
                Vector3 F = Ni * l / l.y;
                Vector3 Fh = Vector3.ClampMagnitude(new Vector3(F.x, 0f, F.z), mu * Ni);
                F = new Vector3(Fh.x, Ni, Fh.z);
                float press = footPress * Ni;
                hips.AddForce(F + Vector3.up * press, ForceMode.Force);
                Body[f.lower].AddForceAtPosition(Vector3.down * press, FootPoint(f.lower), ForceMode.Force);
                ApplyToGround(groundHit, -F);
                gaitFh += Fh;
                given += Ni;
            }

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

            float swayT = feet[0].swing ? 1f : feet[1].swing ? -1f : 0f;
            gaitSway = Mathf.Lerp(gaitSway, swayT, Mathf.Clamp01(dt / 0.08f));
            return given;
        }

        void GaitLegs(float dt, float effort, bool skipL, bool skipR)
        {
            var hips = Body[Part.Hips];
            for (int k = 0; k < 2; k++)
            {
                if ((k == 0 && skipL) || (k == 1 && skipR)) continue;
                var f = feet[k];
                if (f.swing)
                {
                    float s = Mathf.Clamp01(f.t);
                    float sm = s * s * (3f - 2f * s);
                    Vector3 p = Vector3.Lerp(f.start, f.target, sm) + Vector3.up * (stepHeight * legScale * Mathf.Sin(Mathf.PI * s));
                    LegIK(f, p, effort);
                    var lr = Body[f.lower];
                    Vector3 fp = FootPoint(f.lower);
                    Vector3 F = Vector3.ClampMagnitude((p - fp) * swingKp - (lr.GetPointVelocity(fp) - hips.linearVelocity) * swingKd, 300f);
                    lr.AddForceAtPosition(F, fp, ForceMode.Force);
                    hips.AddForce(-F, ForceMode.Force);
                }
                else
                {
                    LegIK(f, f.planted, effort);
                    if (f.stance && stanceKp > 0f)
                    {
                        var lr = Body[f.lower];
                        Vector3 fp = FootPoint(f.lower);
                        Vector3 e = f.planted - fp; e.y = 0f;
                        Vector3 vr = lr.GetPointVelocity(fp); vr.y = 0f;
                        Vector3 F = Vector3.ClampMagnitude(e * stanceKp - vr * stanceKd, stanceMax);
                        lr.AddForceAtPosition(F, fp, ForceMode.Force);
                        hips.AddForce(-F, ForceMode.Force);
                    }
                }
            }
        }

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
            float pitch = Mathf.Asin(Mathf.Clamp(Vector3.Dot(Body[Part.Chest].transform.up, facing), -1f, 1f)) * Mathf.Rad2Deg;
            float hp = Mathf.Asin(Mathf.Clamp(Vector3.Dot(hips.transform.up, facing), -1f, 1f)) * Mathf.Rad2Deg;
            return sb.Append($"chP{pitch:F0} hipP{hp:F0}").ToString();
        }

        public void DebugLegIK(int k, Vector3 target, float strength) => LegIK(feet[k], target, Mathf.Clamp01(Mathf.Max(0f, strength) * 0.285f));
        public Vector3 DebugFootPoint(int k) => FootPoint(feet[k].lower);
        public Vector3 DebugHipJoint(int k) => HipJoint(feet[k].upper);

        // ───────────────────────── 들기 · 잡기 · 스태미나 ─────────────────────────

        void UpdateLift(bool wantLift)
        {
            liftLoadPrev = 0f;
            carriedMassPrev = 0f;
            carriedComPrev = Vector3.zero;
            IsLifting = false;
            if (!enableLiftAssist || !wantLift || Exhausted) return;
            float g = -Physics.gravity.y;
            float M = Body.TotalMass;
            Vector3 com = Com();
            Vector3 fc = FeetCenter();
            Vector3 target = fc + Vector3.up * liftHeight + facing * liftForward;
            Vector3 meVel = ComVelocity();
            bool meFree = !FeetGrounded && !LimbsOnGround;
            Vector3 Fme = Vector3.zero;
            ProtoFighter countedOther = null;
            foreach (var h in hands)
            {
                if (h.grip == null) continue;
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
                float muM = float.IsPositiveInfinity(mO) ? M : M * mO / (M + mO);

                Vector3 r = objPos - fc;
                Vector3 aRel = (target - r - fc) * liftKp - (objVel - meVel) * liftKd;
                // 수직 들기 힘은 유지하되 수평 자석 고정은 제거해, 위에서 발광할 때 자연스럽게 출렁이게 둔다
                aRel.x *= liftHorizScale;
                aRel.z *= liftHorizScale;
                aRel += Vector3.up * g * ((objFree ? 1f : 0f) - (meFree ? 1f : 0f));
                Vector3 F = aRel * muM;
                float ahead = Vector3.Dot(new Vector3(r.x, 0f, r.z), facing);
                float back = Vector3.Dot(F, facing);
                if (back < 0f && ahead < liftMinAhead) F -= facing * back;
                F = Vector3.ClampMagnitude(F, liftMaxG * M * g * 0.5f);

                if (other != null) foreach (var rb in other.Body.bodies) rb.AddForce(F * (rb.mass / mO), ForceMode.Force);
                else if (h.gripTarget != null) h.gripTarget.AddForce(F, ForceMode.Force);
                Fme -= F;
                if (other != null && other != countedOther)
                {
                    carriedComPrev = (carriedComPrev * carriedMassPrev + objPos * mO) / (carriedMassPrev + mO);
                    carriedMassPrev += mO;
                    countedOther = other;
                }
                IsLifting = true;
            }
            if (!IsLifting) return;
            foreach (var rb in Body.bodies) rb.AddForce(Fme * (rb.mass / M), ForceMode.Force);
            liftLoadPrev = FeetGrounded ? Mathf.Max(0f, -Fme.y) : 0f;
        }

        void UpdateStamina(float dt)
        {
            int grips = GripCount;
            if (grips > 0)
            {
                float liftG = liftLoadPrev / Mathf.Max(1f, Body.TotalMass * -Physics.gravity.y);
                float drain = staminaDrainPerHand * grips + staminaDrainLiftPerG * Mathf.Clamp(liftG, 0f, 2f);
                Stamina = Mathf.Max(0f, Stamina - drain * dt);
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

        static readonly Collider[] grabBuf = new Collider[12];

        void TryGrab(HandGrip h)
        {
            var fore = Body[h.lower];
            Vector3 tip = fore.transform.TransformPoint(0f, -1f, 0f);
            int n = Physics.OverlapSphereNonAlloc(tip, grabRadius, grabBuf, ~0, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < n; k++)
            {
                var rb = grabBuf[k].attachedRigidbody;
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

        void Release(HandGrip h)
        {
            if (h.grip != null)
            {
                if (Application.isPlaying) Destroy(h.grip);
                else DestroyImmediate(h.grip);
            }
            h.grip = null;
            h.gripTarget = null;
        }

        void ReleaseAll() { foreach (var h in hands) if (h != null) Release(h); }

        // ───────────────────────── 충돌 · KO · 몸 상태 ─────────────────────────

        void UpdateBodyState(float dt)
        {
            stateTimer += dt;
            if (State == BodyState.KO)
            {
                TimeKO += dt;
                if (stateTimer >= LastKoDuration) { SetState(BodyState.Active); protectTimer = protectTime; }
            }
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

        void SetState(BodyState s) { State = s; stateTimer = 0f; fallTimer = 0f; }

        void EnterKO()
        {
            LastKoDuration = Mathf.Min(koBaseTime + koPerCount * KoCount, koMaxTime);
            KoCount++;
            Concussion = 0f;
            ReleaseAll();
            SetState(BodyState.KO);
        }

        public int CleanHitsTaken;

        public void TakeHeadHit(float dv)
        {
            if (State == BodyState.KO || dv <= koImpulseMin) return;
            float mult = protectTimer > 0f ? 1f - protectTimer / protectTime : 1f;
            Concussion += (dv - koImpulseMin) / koImpulseScale * mult;
            CleanHitsTaken++;
            if (Concussion >= 1f) EnterKO();
        }

        public void ReportHeadContact(HeadHit h)
        {
            int k = h.part;
            if (k < 0 || k >= contactPending.Length) return;
            if (contactPending[k] && Rank(pendingHits[k]) > Rank(h)) return;
            if (contactPending[k] && Rank(pendingHits[k]) == Rank(h) && pendingHits[k].relSpeed >= h.relSpeed) return;
            pendingHits[k] = h;
            contactPending[k] = true;
        }

        public void ReportBodyContact(ProtoFighter attacker, Rigidbody by)
        {
            if (attacker == null || attacker == this) return;
            if (attacker.IsStrikingWith(by)) lastStruckTime = SimTime;
            else lastBodyContactTime = SimTime;
        }

        public void ReportGroundContact(int partIndex)
        {
            if (partIndex >= 0 && partIndex < partGroundTime.Length) partGroundTime[partIndex] = SimTime;
        }

        void RecordFallCause()
        {
            float w = fallCauseWindow + statDownConfirm;
            string k = (SimTime - lastStruckTime <= w ? "S" : "") + (SimTime - lastBodyContactTime <= w ? "C" : "") + (SimTime - Controller.LastOwnPunchTime <= w ? "P" : "");
            if (k == "") k = "-";
            FallCauses[k] = FallCauses.TryGetValue(k, out int c) ? c + 1 : 1;
        }

        static int Rank(HeadHit h) => h.byStrike ? 2 : h.fromFighter ? 1 : 0;

        public StrikeKind StrikeKindOf(Rigidbody rb)
        {
            if (DirectPose)
            {
                if (rb == Body[Part.LowerArmL] && LastPose.armL.effort >= 0.8f) return StrikeKind.Punch;
                if (rb == Body[Part.LowerArmR] && LastPose.armR.effort >= 0.8f) return StrikeKind.Punch;
                if (rb == Body[Part.LowerLegL] && LastPose.legL.overrideGait && LastPose.legL.effort >= 0.8f) return StrikeKind.Kick;
                if (rb == Body[Part.LowerLegR] && LastPose.legR.overrideGait && LastPose.legR.effort >= 0.8f) return StrikeKind.Kick;
                if (rb == Body[Part.Head] && LastPose.chestEffort >= 0.9f) return StrikeKind.Headbutt;
                return StrikeKind.None;
            }
            return Controller.StrikeKindOf(this, rb);
        }

        public bool IsStrikingWith(Rigidbody rb) => StrikeKindOf(rb) != StrikeKind.None;
        public void NoteConnect(Rigidbody part) => Controller.NoteConnect(this, part);
        public void ResolveHeadContact() => ResolveContacts(false);

        void ResolveContacts(bool updateBaseline)
        {
            float best = 0f;
            for (int k = 0; k < contactPending.Length; k++)
            {
                var rb = Body.bodies[k];
                if (rb == null) continue;
                if (contactPending[k])
                {
                    var h = pendingHits[k];
                    h.impulse = rb.mass * h.impactDv;
                    HeadHits.Add(h);
                    if (k <= (int)Part.Head && h.impactDv > best) best = h.impactDv;
                    contactPending[k] = false;
                }
                if (updateBaseline) partVelPrev[k] = rb.linearVelocity;
            }
            if (best > koImpulseMin) TakeHeadHit(best);
        }

        // ───────────────────────── 단일 관절 근육 구동 ─────────────────────────

        /// <summary>
        /// 신체 부위 단일 선형 근육 법칙 (근육 활성도 effort ∈ [0, 1]):
        ///   spring = MaxSpring[part] * effort
        ///   damper = MaxDamper[part] * max(effort, 0.02) * damperScale
        ///   maximumForce = MaxTorque[part] * muscleCapScale * max(effort, 0.02)
        /// </summary>
        void DriveJoint(Part part, Quaternion offset, float effort, float damperScale = 1f)
        {
            int i = (int)part;
            var j = Body.joints[i];
            if (j == null) return;
            float a = Mathf.Clamp01(effort);
            float ds = damperScale > 0f ? damperScale : 1f;
            j.targetRotation = Quaternion.Inverse(offset);
            j.slerpDrive = new JointDrive
            {
                positionSpring = MaxSpring[i] * a,
                positionDamper = MaxDamper[i] * Mathf.Max(a, 0.02f) * ds,
                maximumForce = Mathf.Max(1f, MaxTorque[i] * muscleCapScale * Mathf.Max(a, 0.02f)),
            };
        }

        // ───────────────────────── 기하 유틸 ─────────────────────────

        Vector3 FootPoint(Part lowerLeg) => Body[lowerLeg].position - Body[lowerLeg].transform.up * Body.LowerLegHalf;

        bool FootNearGround(Part lowerLeg)
        {
            var t = Body[lowerLeg].transform;
            Vector3 foot = Body[lowerLeg].position - t.up * Body.LowerLegHalf;
            return Physics.Raycast(foot + Vector3.up * 0.05f, Vector3.down, footContactDist + 0.05f,
                ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore);
        }

        float GroundY()
        {
            var hips = Body[Part.Hips];
            return Physics.Raycast(hips.position, Vector3.down, out var h, 3f, ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore)
                ? h.point.y : hips.position.y - Body.RestHipHeight;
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
            Vector3 l = Body[Part.LowerLegL].position - Body[Part.LowerLegL].transform.up * Body.LowerLegHalf;
            Vector3 r = Body[Part.LowerLegR].position - Body[Part.LowerLegR].transform.up * Body.LowerLegHalf;
            return (l + r) * 0.5f;
        }

        static void ApplyToGround(RaycastHit hit, Vector3 force)
        {
            var rb = hit.rigidbody;
            if (rb != null && !rb.isKinematic) rb.AddForceAtPosition(force, hit.point, ForceMode.Force);
        }

        static Vector3 Flat(Vector3 v) { v.y = 0f; return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward; }
        static Vector3 Flat3(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }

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
