using System;
using UnityEngine;

namespace RagdollFight
{
    /// <summary>
    /// 3인 난투용 봇: 0.5초마다 가장 가까운(떨어지지 않은) 다른 파이터를 목표로 정하고, 목표가 바뀌면 안쪽 봇을 새로 만든다.
    /// </summary>
    public class NearestTargetBot : IFighterInputSource
    {
        readonly FighterController self;
        readonly FighterController[] all;
        readonly Func<FighterController, bool> isOut;
        readonly Func<FighterController, FighterController, IFighterInputSource> make;
        IFighterInputSource inner;
        FighterController target;
        float timer;

        public NearestTargetBot(FighterController self, FighterController[] all, Func<FighterController, bool> isOut,
                                Func<FighterController, FighterController, IFighterInputSource> make)
        {
            this.self = self; this.all = all; this.isOut = isOut; this.make = make;
        }

        public FighterInput ReadInput()
        {
            timer -= Time.fixedDeltaTime;
            if (inner == null || timer <= 0f)
            {
                timer = 0.5f;
                FighterController best = null; float bd = float.MaxValue;
                foreach (var f in all)
                {
                    if (f == null || f == self || isOut(f)) continue;
                    float d = (f.Body[Part.Hips].position - self.Body[Part.Hips].position).sqrMagnitude;
                    if (d < bd) { bd = d; best = f; }
                }
                if (best != null && best != target) { target = best; inner = make(self, best); }
            }
            return inner != null ? inner.ReadInput() : new FighterInput();
        }
    }
}
