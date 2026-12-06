using UnityEngine;

namespace RagdollFight.Proto
{
    /// <summary>
    /// 2관절 사지(팔·다리)의 물리 목표 자세.
    /// 동작 이름(펀치·킥·만세 등)이 아니라 순수 관절 목표 회전과 근육 긴장도(0..1)만 담는다.
    /// </summary>
    public struct LimbPose
    {
        public Quaternion upperRot;     // 부모(Chest/Hips) 기준 위 관절 목표 회전
        public Quaternion lowerRot;     // 위 관절 기준 아래 관절 목표 회전
        public float effort;            // 근육 긴장도 0..1 (신체 MaxTorque / MaxDrive 범위 내)
        public float damperScale;       // 감쇠 비율 (0 이하이면 1.0)
        public bool overrideGait;       // 다리 전용: true면 보행 IK 대신 위 관절 목표각을 직접 추종

        public static LimbPose RelaxedArm(bool left) => new LimbPose
        {
            upperRot = Quaternion.Euler(-8f, 0f, left ? -22f : 22f),
            lowerRot = Quaternion.Euler(-15f, 0f, 0f),
            effort = 0.04f,
            damperScale = 1f,
        };

        public static LimbPose GaitLeg() => new LimbPose
        {
            upperRot = Quaternion.identity,
            lowerRot = Quaternion.identity,
            effort = 0.285f,
            damperScale = 1f,
            overrideGait = false,
        };
    }

    /// <summary>
    /// 하위 물리 계층(ProtoFighter.StepPose)이 받는 순수 신체 목표 자세.
    /// 동작 이름·기술별 배율·타이머가 전혀 없으며, 오직 신체 부위 목표각·근육 긴장도·잡기·보행 의도만 전달한다.
    /// </summary>
    public struct PoseTarget
    {
        // 보행·시선·균형
        public Vector2 move;            // 월드 xz 이동 의도 (0..1)
        public Vector2 aim;             // 월드 xz 시선 방향 (0 = 유지)
        public float crouch;            // 웅크림 0..1 (골반 목표 높이 하강)
        public Vector3 stepVel;         // 지면 마찰 한도 내 추가 스텝 속도

        // 몸통·머리 (관절 목표각 도 + 근육 긴장도 0..1)
        public Vector3 chestEuler;      // (pitch, yaw, roll)
        public float chestEffort;       // 0..1
        public float chestDamperScale;  // <=0이면 신체 기본 감쇠
        public Vector3 headEuler;       // (pitch, yaw, roll)
        public float headEffort;        // 0..1
        public float headDamperScale;   // <=0이면 신체 기본 감쇠

        // 팔 좌·우 (순수 관절 목표 회전 + 근육 긴장도 + 잡기/들기)
        public LimbPose armL, armR;
        public bool gripL, gripR;       // true = 손끝 접촉 시 잡기 / 유지, false = 놓기
        public bool lift;               // true = 잡고 있는 대상 들기 (작용-반작용)

        // 다리 좌·우 (overrideGait=false면 보행 IK, true면 관절 목표 회전 직접 추종)
        public LimbPose legL, legR;

        // 도약·공중 수평 회전 펄스
        public bool jump;
        public float diveTorqueDir;

        public static PoseTarget Neutral(Vector2 aimDir) => new PoseTarget
        {
            aim = aimDir,
            chestEffort = 0.42f,
            chestDamperScale = 0.65f,
            headEffort = 0.42f,
            headDamperScale = 0.55f,
            armL = LimbPose.RelaxedArm(true),
            armR = LimbPose.RelaxedArm(false),
            legL = LimbPose.GaitLeg(),
            legR = LimbPose.GaitLeg(),
        };
    }

    /// <summary>월드 방향/목표점 → 관절 목표 회전(LimbPose) 변환용 순수 기하학(IK) 유틸</summary>
    public static class ProtoPoseIK
    {
        /// <summary>위팔을 월드 방향 dir로 향하게 하는 가슴 기준 목표 회전</summary>
        public static Quaternion UpperAimRot(Quaternion chestRot, Vector3 worldDir, float dropDeg = 0f)
        {
            Vector3 d = worldDir.sqrMagnitude > 1e-6f ? worldDir.normalized : Vector3.forward;
            if (dropDeg != 0f)
            {
                Vector3 side = Vector3.Cross(Vector3.up, d);
                if (side.sqrMagnitude > 1e-4f) d = Quaternion.AngleAxis(dropDeg, side.normalized) * d;
            }
            Vector3 local = Quaternion.Inverse(chestRot) * d;
            return Quaternion.FromToRotation(Vector3.down, local);
        }

        /// <summary>위팔을 월드 방향 dir로, 팔꿈치 굽힘 축이 세로(수평면 스윙)가 되도록 정렬하는 회전</summary>
        public static Quaternion UpperHingeRot(Quaternion chestRot, Vector3 worldDir, Vector3 bendToward)
        {
            var chestInv = Quaternion.Inverse(chestRot);
            Vector3 Y = chestInv * (-worldDir.normalized);
            Vector3 X = Vector3.ProjectOnPlane(chestInv * Vector3.up, Y);
            if (X.sqrMagnitude < 1e-4f) X = Vector3.ProjectOnPlane(chestInv * bendToward, Y);
            X.Normalize();
            Vector3 Z = Vector3.Cross(X, Y);
            if (Vector3.Dot(Z, chestInv * bendToward) < 0f) { X = -X; Z = -Z; }
            return Quaternion.LookRotation(Z, Y);
        }

        /// <summary>직선 뻗기: 어깨→목표점 방향으로 팔을 곧게 뻗는 LimbPose</summary>
        public static LimbPose ReachPoint(Quaternion chestRot, Vector3 shoulderPos, Vector3 worldTarget, float effort, float damperScale = 1f) => new LimbPose
        {
            upperRot = UpperAimRot(chestRot, worldTarget - shoulderPos),
            lowerRot = Quaternion.identity,
            effort = effort,
            damperScale = damperScale,
        };

        /// <summary>수평면 2관절 IK (팔꿈치가 바깥에 놓이고 아래팔이 안쪽으로 접히며 목표점으로 뻗음)</summary>
        public static LimbPose ArmIKHorizontal(Quaternion chestRot, Vector3 shoulderPos, Vector3 worldDir, float dist, float L1, float L2, float side, float effort, float damperScale = 1f)
        {
            Vector3 dir = worldDir.sqrMagnitude > 1e-6f ? worldDir.normalized : Vector3.forward;
            float d = Mathf.Clamp(dist, Mathf.Abs(L1 - L2) + 0.05f, L1 + L2);
            float alpha = Mathf.Acos(Mathf.Clamp((L1 * L1 + d * d - L2 * L2) / (2f * L1 * d), -1f, 1f)) * Mathf.Rad2Deg;
            float bend = 180f - Mathf.Acos(Mathf.Clamp((L1 * L1 + L2 * L2 - d * d) / (2f * L1 * L2), -1f, 1f)) * Mathf.Rad2Deg;
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, dir).normalized;
            if (up.sqrMagnitude < 1e-4f) up = Vector3.up;
            Vector3 upper = Quaternion.AngleAxis(side * alpha, up) * dir;
            return new LimbPose
            {
                upperRot = UpperHingeRot(chestRot, upper, dir),
                lowerRot = Quaternion.Euler(-bend, 0f, 0f),
                effort = effort,
                damperScale = damperScale,
            };
        }

        /// <summary>수직면 2관절 IK (팔꿈치가 아래로 접히며 목표점으로 뻗음)</summary>
        public static LimbPose ArmIKVertical(Quaternion chestRot, Vector3 worldDir, float dist, float L1, float L2, float effort, float damperScale = 1f)
        {
            Vector3 dir = worldDir.sqrMagnitude > 1e-6f ? worldDir.normalized : Vector3.forward;
            float d = Mathf.Clamp(dist, Mathf.Abs(L1 - L2) + 0.05f, L1 + L2);
            float cosA = Mathf.Clamp((L1 * L1 + d * d - L2 * L2) / (2f * L1 * d), -1f, 1f);
            float alpha = Mathf.Acos(cosA) * Mathf.Rad2Deg;
            float cosK = Mathf.Clamp((L1 * L1 + L2 * L2 - d * d) / (2f * L1 * L2), -1f, 1f);
            float bend = 180f - Mathf.Acos(cosK) * Mathf.Rad2Deg;
            return new LimbPose
            {
                upperRot = UpperAimRot(chestRot, dir, alpha),
                lowerRot = Quaternion.Euler(-bend, 0f, 0f),
                effort = effort,
                damperScale = damperScale,
            };
        }
    }
}
