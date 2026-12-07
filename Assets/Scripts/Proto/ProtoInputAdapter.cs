using UnityEngine;

namespace RagdollFight.Proto
{
    /// <summary>
    /// [상위 계층] 게임패드 입력(ProtoInput)의 버튼 엣지·타이머·기술 자세 라이브러리를 해석해
    /// 하위 물리 계층(ProtoFighter.StepPose)이 이해하는 순수 신체 목표 자세(PoseTarget)를 생성한다.
    /// 모든 "기술 모양·타이밍·노력도(effort)" 파라미터는 이 계층에만 존재한다.
    /// </summary>
    public class ProtoInputAdapter
    {
        // ── 팔·펀치 시퀀스 & 자세 파라미터 ──
        public float windupTime = 0.15f, strikeTime = 0.10f, recoverTime = 0.14f;
        public float strikeDamperScale = 0.15f;
        public float armRestEffort = 0.04f;      // 평상시 내린 팔
        public float armRecoverEffort = 0.25f;   // 펀치 직후 능동 회수·제동
        public float recoverDamperScale = 1.5f;  // 펀치 후 관성 흔들림 감쇠
        public float armGuardEffort = 0.10f;     // 가드·바닥 짚기 기본
        public float armReachEffort = 0.28f;     // 잡기·만세
        public float armStrikeEffort = 1.0f;     // 100% 전력 스윙
        public float spineStandEffort = 0.42f;   // 평상시 직립 허리
        public float spineStandDamper = 0.65f;
        public float headStandEffort = 0.42f;
        public float headStandDamper = 0.55f;
        public float legGaitEffort = 0.285f;     // 보행 다리
        public float legKickEffort = 1.0f;       // 100% 전력 킥

        public float reach = 0.75f;
        public float aimPitchRangeDeg = 50f;
        public bool autoAim = true;
        public float autoAimWeight = 0.8f;
        public float autoAimConeDeg = 45f;
        public float targetRange = 1.55f;
        public float armLength = 0.73f;

        public bool enableReachAdjust = true;
        public float farRange = 0.3f;
        public float reachLeanDeg = 20f;
        public float lungeSpeed = 1.8f;

        public bool animLayer = true;
        public bool restArmsDown = true;
        public bool groundPushArms = true;
        public bool punchHorizontal = true;
        public bool punchArmIK = true;
        public bool enableGripHold = true;
        public float punchIKThrough = 0.12f;
        public float raiseForwardDeg = 15f;
        public float crouchChestBend = 45f;
        public float guardShoulderDeg = 50f, guardOutDeg = 18f, guardElbowDeg = 105f;
        public float downShoulderDeg = 8f, downOutDeg = 22f, downElbowDeg = 15f;
        public float pushReachFwd = 0.15f, pushReachOut = 0.1f;
        public float pushUpShoulderDeg = 75f, pushUpElbowDeg = 25f;
        public float walkTwistDeg = 10f, walkArmSwingDeg = 30f;
        public float breatheDeg = 0f, breatheHz = 1.3f;
        public float punchPullElbowDeg = 135f, punchTwistBackDeg = 35f, punchTwistDeg = 58f;
        public float hookFwdDeg = -30f, hookElbowDeg = 130f, hookUpDeg = 18f;
        public float windupElbowDeg = 140f, windupDropDeg = 20f, torsoTwistDeg = 20f;
        public float punchCommitLeanDeg = 16f, punchStepSpeed = 1.4f;
        public float punchWindupLeanDeg = 8f, punchRollDeg = 14f;
        public float whiffCarryTime = 0f;
        public float grabAttractDist = 0.35f;

        // ── 점프 · 발차기 · 박치기 ──
        public bool enableMoves = true;
        public float jumpCooldown = 0.6f;
        public float kickWindupTime = 0.10f, kickStrikeTime = 0.18f, kickRecoverTime = 0.18f, kickCooldown = 0.70f;
        public float headbuttStrikeTime = 0.28f, headbuttRecoverTime = 0.22f, headbuttCooldown = 1.1f;
        public float headbuttForwardDeg = 58f;

        enum MovePhase { Idle, Windup, Strike, Recover }

        public class HandState
        {
            public bool left, prev, connected;
            public HandPhase phase;
            public float t, far;
            public Rigidbody target;
        }

        readonly HandState[] handStates = { new HandState { left = true }, new HandState { left = false } };
        float jumpCd, kickT, kickCd, headbuttT, headbuttCd, whiffTimer;
        bool jumpPrev, kickLeft, kickAir, kickPrev, headbuttPrev, headbuttConnected;
        MovePhase kickPhase, headbuttPhase;
        Vector3 whiffDir;
        float lastPitch;

        public int PunchCount, KickCount, HeadbuttCount, Whiffs;
        public float LastOwnPunchTime { get; private set; } = -99f;
        public HandPhase PhaseL => handStates[0].phase;
        public HandPhase PhaseR => handStates[1].phase;

        public void ScaleGeometry(float armK) => reach *= armK;

        public string DebugHand(bool left, string gripName)
        {
            var h = handStates[left ? 0 : 1];
            string tn = h.target == null ? "none" : h.target.name;
            return $"{h.phase} tgt={tn} far={h.far:F2} grip={gripName}";
        }

        public void NoteConnect(ProtoFighter body, Rigidbody part)
        {
            for (int k = 0; k < 2; k++)
                if (body.Body[k == 0 ? Part.LowerArmL : Part.LowerArmR] == part) handStates[k].connected = true;
            if (part == body.Body[Part.Head] && headbuttPhase == MovePhase.Strike) headbuttConnected = true;
        }

        public StrikeKind StrikeKindOf(ProtoFighter body, Rigidbody rb)
        {
            for (int k = 0; k < 2; k++)
            {
                var h = handStates[k];
                if (body.Body[k == 0 ? Part.LowerArmL : Part.LowerArmR] != rb) continue;
                if (h.phase == HandPhase.Strike) return StrikeKind.Punch;
                if ((h.phase == HandPhase.Reach || h.phase == HandPhase.Recover) && h.t < 0.05f) return StrikeKind.Punch;
            }
            if (kickPhase == MovePhase.Strike || (kickPhase == MovePhase.Recover && kickT < 0.05f))
            {
                if (kickAir && (rb == body.Body[Part.LowerLegL] || rb == body.Body[Part.LowerLegR])) return StrikeKind.Kick;
                if (rb == body.Body[kickLeft ? Part.LowerLegL : Part.LowerLegR]) return StrikeKind.Kick;
            }
            if ((headbuttPhase == MovePhase.Strike || (headbuttPhase == MovePhase.Recover && headbuttT < 0.05f)) && rb == body.Body[Part.Head])
                return StrikeKind.Headbutt;
            return StrikeKind.None;
        }

        public PoseTarget BuildPose(ProtoFighter f, ProtoInput input, float dt)
        {
            lastPitch = input.pitch;
            if (jumpCd > 0f) jumpCd = Mathf.Max(0f, jumpCd - dt);
            if (kickCd > 0f) kickCd = Mathf.Max(0f, kickCd - dt);
            if (headbuttCd > 0f) headbuttCd = Mathf.Max(0f, headbuttCd - dt);

            bool control = f.State != BodyState.KO;
            var pose = PoseTarget.Neutral(input.aim);
            pose.move = control ? input.move : Vector2.zero;
            pose.chestEffort = spineStandEffort;
            pose.chestDamperScale = spineStandDamper;
            pose.headEffort = headStandEffort;
            pose.headDamperScale = headStandDamper;
            pose.legL.effort = pose.legR.effort = legGaitEffort;

            if (!control)
            {
                kickPhase = MovePhase.Idle; headbuttPhase = MovePhase.Idle;
                jumpPrev = kickPrev = headbuttPrev = false;
                for (int k = 0; k < 2; k++) { handStates[k].phase = HandPhase.Idle; handStates[k].prev = false; }
                return pose;
            }

            bool feetNow = f.FootNearGroundPublic(true) || f.FootNearGroundPublic(false);
            float crouchIn = feetNow ? Mathf.Clamp01(-input.pitch) : 0f;
            pose.crouch = crouchIn;

            // 1. 점프 엣지
            bool jumpIn = enableMoves && input.jump;
            bool jumpEdge = jumpIn && !jumpPrev;
            jumpPrev = jumpIn;
            if (jumpEdge && feetNow && jumpCd <= 0f)
            {
                pose.jump = true;
                jumpCd = jumpCooldown;
            }

            // 2. 발차기·박치기 시퀀스 → 순수 관절 목표 회전 + 노력도
            float twist = 0f, leanDeg = 0f, rollDeg = 0f, headPitch = 0f;
            Vector3 stepVel = Vector3.zero;
            if (enableMoves)
            {
                bool kickEdge = input.kick && !kickPrev;
                kickPrev = input.kick;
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
                            var dk = new LimbPose { upperRot = Quaternion.Euler(-95f, 0f, 0f), lowerRot = Quaternion.Euler(5f, 0f, 0f), effort = legKickEffort, damperScale = 0.15f, overrideGait = true };
                            pose.legL = pose.legR = dk;
                            leanDeg = -18f;
                        }
                        else
                        {
                            float side = kickLeft ? -1f : 1f;
                            if (kickPhase == MovePhase.Windup)
                            {
                                var ch = new LimbPose { upperRot = Quaternion.Euler(-45f, 0f, 0f), lowerRot = Quaternion.Euler(120f, 0f, 0f), effort = legKickEffort, damperScale = 0.5f, overrideGait = true };
                                if (kickLeft) pose.legL = ch; else pose.legR = ch;
                                leanDeg = -18f; twist += side * 20f;
                            }
                            else if (kickPhase == MovePhase.Strike)
                            {
                                var ex = new LimbPose { upperRot = Quaternion.Euler(-115f, 0f, 0f), lowerRot = Quaternion.Euler(5f, 0f, 0f), effort = legKickEffort, damperScale = 0.1f, overrideGait = true };
                                if (kickLeft) pose.legL = ex; else pose.legR = ex;
                                leanDeg = -28f; twist -= side * 35f;
                            }
                        }
                    }
                }

                bool hbEdge = input.headbutt && !headbuttPrev;
                headbuttPrev = input.headbutt;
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
                        headPitch = 30f;
                        pose.chestEffort = 1.0f;
                        pose.headEffort = 1.0f;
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

            // 3. 양팔 시퀀스 → 순수 관절 회전(LimbPose) + 잡기·들기
            pose.lift = input.raise;
            pose.armL = AdvanceHand(f, handStates[0], input.handL, input.raise, dt, ref pose.gripL, ref twist, ref leanDeg, ref rollDeg, ref stepVel);
            pose.armR = AdvanceHand(f, handStates[1], input.handR, input.raise, dt, ref pose.gripR, ref twist, ref leanDeg, ref rollDeg, ref stepVel);

            if (animLayer && whiffTimer > 0f)
            {
                whiffTimer -= dt;
                leanDeg = Mathf.Max(leanDeg, punchCommitLeanDeg * 1.4f);
                stepVel = whiffDir * punchStepSpeed;
            }

            float lean = Mathf.Clamp(leanDeg, -55f, Mathf.Max(reachLeanDeg, headbuttForwardDeg));
            float twistCap = animLayer ? Mathf.Max(punchTwistDeg, walkTwistDeg) : torsoTwistDeg;
            if (animLayer)
            {
                twist += f.SwaySignal * walkTwistDeg * f.WalkSpeed01;
                lean += Mathf.Sin(f.SimTime * breatheHz * Mathf.PI * 2f) * breatheDeg * (1f - f.WalkSpeed01);
            }
            pose.chestEuler = new Vector3(crouchChestBend * crouchIn + lean, Mathf.Clamp(twist, -twistCap, twistCap), rollDeg);
            pose.headEuler = new Vector3(headPitch, 0f, 0f);
            pose.stepVel = Vector3.ClampMagnitude(stepVel, lungeSpeed);
            return pose;
        }

        LimbPose AdvanceHand(ProtoFighter f, HandState h, bool pressed, bool raise, float dt, ref bool wantGrip, ref float twist, ref float leanDeg, ref float rollDeg, ref Vector3 stepVel)
        {
            bool edge = pressed && !h.prev;
            h.prev = pressed;
            if (edge && (h.phase == HandPhase.Idle || h.phase == HandPhase.Reach))
            {
                h.phase = HandPhase.Windup;
                h.t = 0f;
                h.connected = false;
                h.target = PickTarget(f);
                h.far = 0f;
                if (h.target != null && enableReachAdjust)
                {
                    float surf = (h.target.position - f.ShoulderPos(h.left)).magnitude - PartRadius(h.target);
                    h.far = Mathf.Clamp01((surf - armLength * 0.9f) / farRange);
                }
            }
            h.t += dt;
            if (h.phase == HandPhase.Windup || h.phase == HandPhase.Strike) LastOwnPunchTime = f.SimTime;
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
                if (h.far > 0f) stepVel += Flat(h.target.position - f.Body[Part.Hips].position) * (lungeSpeed * h.far);
            }
            if (animLayer && h.phase == HandPhase.Windup)
            {
                if (punchWindupLeanDeg != 0f) leanDeg = Mathf.Min(leanDeg, -punchWindupLeanDeg);
                if (punchRollDeg != 0f) rollDeg -= side * punchRollDeg * 0.6f;
            }
            if (animLayer && h.phase == HandPhase.Strike)
            {
                Vector3 dir = h.target != null ? Flat(h.target.position - f.Body[Part.Hips].position) : f.Facing;
                leanDeg = Mathf.Max(leanDeg, punchCommitLeanDeg);
                if (punchRollDeg != 0f) rollDeg += side * punchRollDeg;
                stepVel += dir * punchStepSpeed;
                if (h.t + dt >= strikeTime && !h.connected) { whiffTimer = whiffCarryTime; whiffDir = dir; Whiffs++; }
            }

            Quaternion chestRot = f.Body[Part.Chest].rotation;
            Vector3 sh = f.ShoulderPos(h.left);
            bool gripping = f.IsHandGripping(h.left);

            // 만세 자세 (펀치 스윙·회수 중에는 급전환 차단)
            if (raise && !punching && h.phase != HandPhase.Recover)
            {
                wantGrip = h.phase == HandPhase.Reach;
                if (wantGrip && !gripping && !f.Exhausted && f.GripCount > 0 && f.Opponent != null)
                {
                    Vector3 pt = AttractPoint(f, h.left, out Vector3 ap) ? ap : f.Opponent.Body[Part.Chest].position;
                    return ProtoPoseIK.ReachPoint(chestRot, sh, pt, armReachEffort);
                }
                return new LimbPose
                {
                    upperRot = Quaternion.Euler(-(180f - raiseForwardDeg), 0f, 0f),
                    lowerRot = Quaternion.identity,
                    effort = armReachEffort,
                    damperScale = 1f,
                };
            }

            // 펀치·잡기·평상시 자세 → 순수 관절 회전 + 노력도
            switch (h.phase)
            {
                case HandPhase.Windup:
                    twist += side * (animLayer ? punchTwistBackDeg : torsoTwistDeg * 0.75f);
                    if (animLayer && punchHorizontal)
                    {
                        Vector3 fw = Flat(f.Facing), outW = Vector3.Cross(Vector3.up, fw) * side;
                        Vector3 d = Quaternion.AngleAxis(-side * hookFwdDeg, Vector3.up) * outW;
                        d = (d + Vector3.up * Mathf.Tan(hookUpDeg * Mathf.Deg2Rad)).normalized;
                        return new LimbPose
                        {
                            upperRot = ProtoPoseIK.UpperHingeRot(chestRot, d, fw),
                            lowerRot = Quaternion.Euler(-hookElbowDeg, 0f, 0f),
                            effort = armStrikeEffort,
                            damperScale = 1f,
                        };
                    }
                    if (animLayer)
                    {
                        return new LimbPose
                        {
                            upperRot = Quaternion.Euler(-guardShoulderDeg * 0.5f, 0f, side * guardOutDeg),
                            lowerRot = Quaternion.Euler(-punchPullElbowDeg, 0f, 0f),
                            effort = armStrikeEffort,
                            damperScale = 1f,
                        };
                    }
                    return new LimbPose
                    {
                        upperRot = ProtoPoseIK.UpperAimRot(chestRot, ArmTargetDir(f, h), windupDropDeg),
                        lowerRot = Quaternion.Euler(-windupElbowDeg, 0f, 0f),
                        effort = armStrikeEffort,
                        damperScale = 1f,
                    };

                case HandPhase.Strike:
                    twist -= side * (animLayer ? punchTwistDeg : torsoTwistDeg);
                    {
                        Vector3 dir = ArmTargetDir(f, h);
                        f.ArmLengths(h.left, out float L1, out float L2);
                        float d = L1 + L2;
                        if (h.target != null)
                        {
                            Vector3 center = f.AimCenterPos(), aim = AimDir(f);
                            Vector3 tp = h.target.position;
                            Vector3 pt = Vector3.Lerp(center + aim * (tp - center).magnitude, tp, autoAimWeight);
                            d = (pt - sh).magnitude + punchIKThrough;
                        }
                        if (animLayer && punchHorizontal)
                            return ProtoPoseIK.ArmIKHorizontal(chestRot, sh, dir, d, L1, L2, side, armStrikeEffort, strikeDamperScale);
                        if (animLayer && punchArmIK)
                            return ProtoPoseIK.ArmIKVertical(chestRot, dir, d, L1, L2, armStrikeEffort, strikeDamperScale);
                        return new LimbPose
                        {
                            upperRot = ProtoPoseIK.UpperAimRot(chestRot, dir),
                            lowerRot = Quaternion.identity,
                            effort = armStrikeEffort,
                            damperScale = strikeDamperScale,
                        };
                    }

                case HandPhase.Reach:
                    wantGrip = true;
                    if (!gripping && AttractPoint(f, h.left, out Vector3 ap2))
                        return ProtoPoseIK.ReachPoint(chestRot, sh, ap2, armReachEffort);
                    if (gripping && enableGripHold)
                        return ProtoPoseIK.ReachPoint(chestRot, sh, f.FistTip(h.left), armReachEffort);
                    return new LimbPose
                    {
                        upperRot = ProtoPoseIK.UpperAimRot(chestRot, ArmTargetDir(f, h)),
                        lowerRot = Quaternion.identity,
                        effort = armReachEffort,
                        damperScale = 1f,
                    };

                default:
                    return BuildRestOrPushUpPose(f, h, side);
            }
        }

        LimbPose BuildRestOrPushUpPose(ProtoFighter f, HandState h, float side)
        {
            Quaternion chestRot = f.Body[Part.Chest].rotation;
            bool recovering = h.phase == HandPhase.Recover;
            float recDamper = recovering ? recoverDamperScale : 1f;
            float restEff = recovering ? armRecoverEffort : armRestEffort;
            if (!animLayer)
            {
                return new LimbPose
                {
                    upperRot = Quaternion.Euler(-10f, 0f, h.left ? -8f : 8f),
                    lowerRot = Quaternion.Euler(-20f, 0f, 0f),
                    effort = Mathf.Clamp01(restEff),
                    damperScale = recDamper,
                };
            }
            if (!f.FeetGrounded && f.LimbsOnGround)
            {
                float pushEffort = Mathf.Clamp01(Mathf.Max(armGuardEffort * 2.0f, restEff));
                if (groundPushArms)
                {
                    Vector3 sh = f.ShoulderPos(h.left);
                    Vector3 outW = f.Body[h.left ? Part.UpperArmL : Part.UpperArmR].position - f.Body[Part.Chest].position;
                    outW.y = 0f;
                    outW = outW.sqrMagnitude > 1e-4f ? outW.normalized : Vector3.Cross(Vector3.up, f.Facing) * side;
                    float gy = Physics.Raycast(sh, Vector3.down, out var gh, 2f, ~(1 << Ragdoll.FighterLayer), QueryTriggerInteraction.Ignore) ? gh.point.y : sh.y - 1f;
                    Vector3 pt = new Vector3(sh.x, gy - 0.05f, sh.z) + f.Facing * pushReachFwd + outW * pushReachOut;
                    return ProtoPoseIK.ReachPoint(chestRot, sh, pt, pushEffort);
                }
                return new LimbPose
                {
                    upperRot = Quaternion.Euler(-pushUpShoulderDeg, 0f, side * 10f),
                    lowerRot = Quaternion.Euler(-pushUpElbowDeg, 0f, 0f),
                    effort = pushEffort,
                    damperScale = recDamper,
                };
            }
            float sw = f.SwaySignal * walkArmSwingDeg * f.WalkSpeed01 * (h.left ? 1f : -1f);
            if (restArmsDown)
            {
                return new LimbPose
                {
                    upperRot = Quaternion.Euler(-downShoulderDeg + sw, 0f, side * downOutDeg),
                    lowerRot = Quaternion.Euler(-downElbowDeg, 0f, 0f),
                    effort = Mathf.Clamp01(restEff),
                    damperScale = recDamper,
                };
            }
            return new LimbPose
            {
                upperRot = Quaternion.Euler(-guardShoulderDeg + sw, 0f, side * guardOutDeg),
                lowerRot = Quaternion.Euler(-guardElbowDeg, 0f, 0f),
                effort = Mathf.Clamp01(recovering ? armRecoverEffort : armGuardEffort),
                damperScale = recDamper,
            };
        }

        Vector3 AimDir(ProtoFighter f)
        {
            float p = Mathf.Clamp(lastPitch, -1f, 1f) * aimPitchRangeDeg * Mathf.Deg2Rad;
            return f.Facing * Mathf.Cos(p) + Vector3.up * Mathf.Sin(p);
        }

        Rigidbody PickTarget(ProtoFighter f)
        {
            if (!autoAim || f.Opponent == null || f.Opponent.Body == null) return null;
            Vector3 center = f.AimCenterPos(), aim = AimDir(f);
            Rigidbody best = null;
            float bestAng = float.MaxValue;
            foreach (var part in new[] { Part.Head, Part.Chest })
            {
                var rb = f.Opponent.Body[part];
                Vector3 v = rb.position - center;
                float ang = Vector3.Angle(aim, v);
                if (ang > autoAimConeDeg || v.magnitude > targetRange) continue;
                if (ang < bestAng) { bestAng = ang; best = rb; }
            }
            return best;
        }

        Vector3 ArmTargetDir(ProtoFighter f, HandState h)
        {
            Vector3 center = f.AimCenterPos(), aim = AimDir(f);
            Vector3 targetPt = center + aim * reach;
            if (h.target != null)
            {
                Vector3 tp = h.target.position;
                targetPt = Vector3.Lerp(center + aim * (tp - center).magnitude, tp, autoAimWeight);
            }
            return (targetPt - f.ShoulderPos(h.left)).normalized;
        }

        static readonly Collider[] attractBuf = new Collider[16];

        bool AttractPoint(ProtoFighter f, bool left, out Vector3 point)
        {
            point = default;
            if (f.Opponent == null || f.Opponent.Body == null) return false;
            Vector3 tip = f.FistTip(left);
            int n = Physics.OverlapSphereNonAlloc(tip, grabAttractDist, attractBuf, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int k = 0; k < n; k++)
            {
                var c = attractBuf[k];
                if (c.attachedRigidbody == null || !f.Opponent.Body.Owns(c.attachedRigidbody)) continue;
                Vector3 cp = c.ClosestPoint(tip);
                float d = (cp - tip).sqrMagnitude;
                if (d < best) { best = d; point = cp; }
            }
            return best < float.MaxValue;
        }

        static float PartRadius(Rigidbody rb)
        {
            var c = rb.GetComponent<Collider>();
            if (c is SphereCollider sc) return sc.radius * rb.transform.lossyScale.x;
            if (c is CapsuleCollider cc) return cc.radius * rb.transform.lossyScale.x;
            return 0.25f;
        }

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }
    }
}
