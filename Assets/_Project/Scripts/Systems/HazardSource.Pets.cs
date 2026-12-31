using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>애완동물이 위험 요소를 알아채고 들이받는 부분. 플레이어의 전투 규칙과 섞지 않는다.</summary>
    public partial class HazardSource
    {
        /// <summary>
        /// around에서 가장 가까운 살아 있는 위험 요소. 상어는 넣지 않고, 보스는 withBosses일 때만 넣는다.
        /// </summary>
        /// <param name="chargeable">true면 들이받을 수 있는 것만 고른다. 벌떼와 함정, 어미를 부르는 새끼 곰은 뺀다.</param>
        public static HazardSource FindNearest(Vector3 around, float radius, bool chargeable, bool withBosses = false)
        {
            HazardSource best = null;
            float bestSqr = radius * radius;
            for (int i = activeHazards.Count - 1; i >= 0; i--)
            {
                HazardSource hazard = activeHazards[i];
                if (hazard == null || hazard.isDefeated)
                    continue;
                float sqr = (hazard.transform.position - around).sqrMagnitude;
                if (sqr >= bestSqr)
                    continue;
                // 보스의 hazardType은 모두 Shark라서 컴포넌트로 가려낸다.
                bool boss = hazard.GetComponent<BossCreature>() != null;
                if (boss ? !withBosses : hazard.hazardType == Data.HazardType.Shark)
                    continue;
                if (chargeable && (hazard.isBearCub || hazard.hazardType == Data.HazardType.BeeSwarm
                    || hazard.hazardType == Data.HazardType.Trap))
                    continue;
                bestSqr = sqr;
                best = hazard;
            }
            return best;
        }

        /// <summary>
        /// 애완동물이 들이받았다. 움찔하고 밀려나며 조금 다친다. 마무리는 플레이어 몫이라 체력 1은 남긴다.
        /// </summary>
        public void TakePetHit(float damage, Vector3 fromPosition)
        {
            if (isDefeated)
                return;
            ReactToHit(fromPosition, hitKnockbackDistance, 1f, false);
            EffectBuilder.PlayHitBurst(transform.position + Vector3.up * 0.8f);
            if (isCombatTarget)
                currentHealth = Mathf.Max(Mathf.Min(1f, currentHealth), currentHealth - damage);
            AudioManager.Instance?.PlayHit();
        }
    }
}
