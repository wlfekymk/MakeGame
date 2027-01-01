using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>배를 습격할 상어 고르기(SharkRaid).</summary>
    public partial class HazardSource
    {
        /// <summary>at에서 가장 가까운 살아 있는 일반 상어를 깨워 돌려준다. 보스가 clearance 안에 있거나 상어가 없으면 null이다.</summary>
        internal static HazardBrain FindRaider(Vector3 at, float clearance)
        {
            HazardSource best = null;
            float bestSqr = float.MaxValue;
            foreach (HazardSource hazard in activeHazards)
            {
                if (hazard == null || hazard.isDefeated || hazard.IsDying || hazard.hazardType != Data.HazardType.Shark)
                    continue;
                float sqr = (hazard.transform.position - at).sqrMagnitude;
                if (hazard.GetComponent<BossCreature>() != null)
                {
                    if (sqr < clearance * clearance)
                        return null;
                    continue;
                }
                if (sqr < bestSqr && hazard.brain != null && hazard.brain.CanRaid)
                {
                    best = hazard;
                    bestSqr = sqr;
                }
            }
            if (best == null)
                return null;
            best.WakeUp();
            return best.brain;
        }
    }
}
