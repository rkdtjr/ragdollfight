using UnityEngine;

namespace RagdollFight.Proto
{
    /// <summary>팔 한쪽의 목표 자세 (하위 물리 계층이 관절 Drive + MuscleCap 제약 안에서 이동)</summary>
    public enum ArmPose
    {
        Rest,       // 평상시 (내린 팔 + 걷기 흔들기 / 발이 뜬 누운 상태면 바닥 짚기)
        Windup,     // 뒤로 당긴 준비 자세 (수평 ㄱ자 또는 가슴 앞 당김)
        Strike,     // 앞으로 뻗는 타격 자세 (높은 근력·낮은 감쇠, 2관절 IK / 직선 뻗기)
        Reach,      // 상대를 향해 뻗어 잡기·유지 자세
        Raise,      // 머리 위 만세 자세 (잡고 있으면 들기 보조 발동)
    }

    /// <summary>하체 목표 자세</summary>
    public enum LegPose
    {
        Gait,           // 걸음 기반 균형·이동 (기본)
        KickChamberL,   // 왼발 무릎 당김
        KickExtendL,    // 왼발 전방 하이킥
        KickChamberR,   // 오른발 무릎 당김
        KickExtendR,    // 오른발 전방 하이킥
        Dropkick,       // 양발 전방 수평 드롭킥
    }

    /// <summary>
    /// 하위 물리 계층(ProtoFighter.StepPose)이 받는 목표 자세 + 물리 의도.
    /// - 상위 계층(사람·ProtoBot·고수준 RL): ProtoInput → 버튼/타이머 해석 → PoseTarget 생성
    /// - 저수준 포즈 RL(확장): PoseTarget을 직접 출력 → 동일한 물리 몸통·관절 제약 위에서 작동
    /// </summary>
    public struct PoseTarget
    {
        // 이동·시선
        public Vector2 move;          // 월드 xz 이동 의도 (크기 0~1)
        public Vector2 aim;           // 월드 xz 시선 방향 (0 = 유지)
        public float pitch;           // 조준 상하 -1(아래) ~ 1(위)
        public Vector3 lungeVel;      // 전진 스텝 속도 (지면 마찰력 한도 내)

        // 상체·머리 목표 자세 (Chest / Head 관절 목표각, 도)
        public float chestPitchDeg;   // 앞(+) / 뒤(-) 숙임
        public float chestTwistDeg;   // 좌우 비틀기 (yaw)
        public float chestRollDeg;    // 좌우 기울기 (roll)
        public float headPitchDeg;    // 머리 앞(+) / 뒤(-)
        public float spineBoost;      // 상체·머리 근력 배율 (0 이하이면 1로 취급)

        // 팔 목표 자세 & 잡기·들기
        public ArmPose armL, armR;
        public bool gripL, gripR;     // true = 손끝 접촉 시 잡기 / 유지, false = 놓기
        public bool lift;             // true = 잡고 있는 대상 들기 보조

        // 하체 자세 & 도약/공중 다이빙 펄스
        public LegPose legs;
        public bool jump;             // 접지 시 1회 도약 펄스
        public float diveTorqueDir;   // 공중 수평 눕힘 펄스 (0=없음, +1=앞 다이빙 박치기, -1=뒤 드롭킥)

        public static PoseTarget Neutral(Vector2 aimDir) => new PoseTarget
        {
            aim = aimDir,
            spineBoost = 1f,
            armL = ArmPose.Rest,
            armR = ArmPose.Rest,
            legs = LegPose.Gait,
        };
    }
}
