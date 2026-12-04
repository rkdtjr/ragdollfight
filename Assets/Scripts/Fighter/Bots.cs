using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 봇 피지컬: 반응 속도(판단 간격), 이동 입력 크기, 캐릭터 이동 속도·몸무게·팔 힘 배율. 봇에게만 적용한다.
    /// </summary>
    public static class BotPhysique
    {
        public static float Reaction = -1f;     // 판단 간격 (초). 음수면 봇 기본값
        public static float InputSpeed = -1f;   // 이동 입력 크기 (최대 1). 음수면 봇 기본값
        public static float MoveSpeedMult = 1f; // 캐릭터 최고 이동 속도 배율
        public static float MassMult = 1f;      // 몸무게 배율 (관절 힘도 같은 배율 → 움직임 비율은 유지)
        public static float StrengthMult = 1f;  // 팔 힘 배율 (잡기·들기)
        public static bool Headbutt;            // 봇도 박치기 사용 (가까이 있고 잡고 있지 않을 때)
        public static bool WantsPunch(FighterController self, FighterController target, float dist) =>
            Headbutt && dist < 1.2f && Random.value < 0.3f;
        public static bool WantsHeadbutt(FighterController self, FighterController target, float dist) =>
            Headbutt && dist < 1.0f && self.LeftHand.GrabbedFighter != target && self.RightHand.GrabbedFighter != target;
        public static bool IsDefault => Reaction < 0f && InputSpeed < 0f && MoveSpeedMult == 1f && MassMult == 1f && StrengthMult == 1f;
        public static int Steps(int defaultSteps) => Reaction > 0f ? Mathf.Max(1, Mathf.RoundToInt(Reaction / 0.01f)) : defaultSteps;
        public static float Speed(float defaultSpeed) => InputSpeed > 0f ? Mathf.Min(1f, InputSpeed) : defaultSpeed;
        public static string Describe() => $"reaction={(Reaction > 0f ? Reaction.ToString("0.###") : "default")} input={(InputSpeed > 0f ? InputSpeed.ToString("0.##") : "default")} move×{MoveSpeedMult} mass×{MassMult} strength×{StrengthMult}";

        /// <summary>봇 파이터의 몸에 배율을 적용한다 (경기장을 만들 때 한 번).</summary>
        public static void ApplyBody(FighterController f)
        {
            if (MassMult != 1f) f.Body.ScaleMass(MassMult);
            f.moveSpeed *= MoveSpeedMult;
            f.armReachStrength *= StrengthMult;
            f.gripArmStrength *= StrengthMult;
        }
    }

    /// <summary>
    /// 무작위 봇: 0.3~0.8초마다 아무 행동이나 고른다. (학습 상대 다양화용)
    /// </summary>
    public class RandomBotInput : IFighterInputSource
    {
        readonly FighterController self;
        FighterInput decision;
        float timer;

        public RandomBotInput(FighterController self) { this.self = self; }

        public FighterInput ReadInput()
        {
            timer -= Time.fixedDeltaTime;
            if (timer > 0f) return decision;
            timer = Random.Range(0.3f, 0.8f);
            var i = new FighterInput();
            i.move = FighterInput.MoveFromIndex(Random.Range(0, 9));
            bool grab = Random.value < 0.4f;
            i.grabLeft = grab && Random.value < 0.8f;
            i.grabRight = grab && Random.value < 0.8f;
            i.jump = Random.value < 0.05f;
            i.armPitch = Random.Range(-1, 2);
            decision = i;
            return i;
        }
    }

    /// <summary>
    /// 밀어내기 봇: 다가가서 잡고, 상대를 가장자리 쪽으로 끌고 간 뒤
    /// 상대가 가장자리 근처에 오면 놓고 가운데로 물러난다 (같이 떨어지지 않는다).
    /// </summary>
    public class GrabBotInput : IFighterInputSource
    {
        readonly FighterController self, target;
        readonly IFightContext ctx;
        public float grabDistance = 1.3f;
        public float releaseEdgeDistance = 0.9f;
        public float retreatTime = 0.7f;
        public float speedScale = 0.85f;
        public int thinkEverySteps = 20;

        FighterInput decision;
        int stepsUntilThink;
        float retreatTimer;

        public GrabBotInput(FighterController self, FighterController target, IFightContext ctx)
        {
            this.self = self;
            this.target = target;
            this.ctx = ctx;
            thinkEverySteps = BotPhysique.Steps(thinkEverySteps);
            speedScale = BotPhysique.Speed(speedScale);
        }

        public FighterInput ReadInput()
        {
            retreatTimer -= Time.fixedDeltaTime;
            if (self.Body[Part.Hips].position.y < ctx.Center.y - 0.2f)
            {
                decision.grabLeft = decision.grabRight = false;
                return decision;
            }
            if (--stepsUntilThink > 0) return decision;
            stepsUntilThink = thinkEverySteps;

            Vector3 me = self.Body[Part.Hips].position - ctx.Center;
            Vector3 them = target.Body[Part.Hips].position - ctx.Center;
            me.y = them.y = 0f;
            Vector3 toThem = them - me;
            var i = new FighterInput();
            bool holding = self.LeftHand.GrabbedFighter == target || self.RightHand.GrabbedFighter == target;

            if (retreatTimer > 0f)
            {
                // 놓고 가운데로 물러나기
                i.move = Flat(-me) * speedScale;
            }
            else if (holding && ctx.CurrentRadius - them.magnitude < releaseEdgeDistance)
            {
                retreatTimer = retreatTime;
                i.move = Flat(-me) * speedScale;
            }
            else if (holding)
            {
                // 상대를 바깥쪽으로 밀어붙이기
                Vector3 outward = them.sqrMagnitude > 0.01f ? them.normalized : toThem.normalized;
                i.move = Flat(toThem.normalized + outward) * speedScale;
                i.aim = new Vector2(toThem.x, toThem.z);
                i.grabLeft = i.grabRight = true;
            }
            else
            {
                i.move = Flat(toThem) * speedScale;
                i.aim = new Vector2(toThem.x, toThem.z);
                bool close = toThem.magnitude < grabDistance;
                i.grabLeft = i.grabRight = close;
                i.headbutt = BotPhysique.WantsHeadbutt(self, target, toThem.magnitude);
                i.punch = BotPhysique.WantsPunch(self, target, toThem.magnitude);
            }
            decision = i;
            return i;
        }

        static Vector2 Flat(Vector3 v) => FighterInput.MoveFromIndex(FighterInput.IndexFromMove(new Vector2(v.x, v.z)));
    }
}
