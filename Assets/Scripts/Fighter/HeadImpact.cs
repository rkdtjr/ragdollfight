using UnityEngine;

namespace RagdollFight
{
    /// <summary>머리에 붙는다. 상대 몸이 세게 부딪히면 기절시킨다.</summary>
    public class HeadImpact : MonoBehaviour
    {
        public FighterController owner;

        void OnCollisionEnter(Collision c)
        {
            if (c.rigidbody == null || owner.Owns(c.rigidbody)) return;
            if (owner.IsHeadbutting)
            {
                // 박치기 중: 상대 몸에 세게 닿으면 상대가 기절한다 (내 머리는 기절하지 않는다)
                var other = c.rigidbody.GetComponentInParent<FighterController>();
                if (other != null && other != owner && c.relativeVelocity.magnitude >= owner.headbuttHitSpeed) owner.OnHeadbuttHit(other);
                return;
            }
            if (c.relativeVelocity.magnitude >= owner.koImpactSpeed) owner.KnockOut();
        }
    }
}
