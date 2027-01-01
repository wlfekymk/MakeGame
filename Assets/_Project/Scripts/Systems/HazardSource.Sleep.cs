using System.Collections.Generic;
using MakeGame.Data;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>플레이어에게서 멀 때 이 위험 요소의 매 프레임 일을 모두 멈추는 부분. 거리는 HazardSleep이 잰다.</summary>
    public partial class HazardSource
    {
        /// <summary>멀어진 뒤 이만큼은 더 돈다. 몸통 쪽이 먼 모델로 바꾸고 그림자를 끄는 일을 마치게 하려는 것이다.</summary>
        private const int SettleFrames = 3;

        private bool asleep;
        private int farSinceFrame = -1;
        private List<Behaviour> resting;       // 재우면서 끈 것만 담는다. 원래 꺼져 있던 것은 깨울 때도 꺼진 채로 둔다

        /// <summary>멀어서 쉬는 중인가.</summary>
        public bool IsAsleep => asleep;

        /// <summary>멀리 있다. 하던 일이 없으면 재운다.</summary>
        internal void RestWhenIdle()
        {
            if (asleep)
                return;
            if (!CanSleep())
            {
                farSinceFrame = -1;
                return;
            }
            if (farSinceFrame < 0)
                farSinceFrame = Time.frameCount;
            if (Time.frameCount - farSinceFrame < SettleFrames)
                return;

            asleep = true;     // OnDisable이 활성 목록에서 빼지 않도록 먼저 적는다
            if (resting == null)
                resting = new List<Behaviour>(4);
            Rest(this);
            Rest(brain);
            Rest(bearMotion);
            Rest(GetComponent<HazardBody>());
            Rest(GetComponent<BeeSwarmVisual>());
            Rest(GetComponent<CrocodileBrain>());
        }

        /// <summary>다시 움직인다. 멈춘 그 상태에서 이어진다. 자고 있지 않으면 아무 일도 하지 않는다.</summary>
        internal void WakeUp()
        {
            farSinceFrame = -1;
            if (!asleep)
                return;
            asleep = false;
            for (int i = 0; i < resting.Count; i++)
            {
                if (resting[i] != null)
                    resting[i].enabled = true;
            }
            resting.Clear();
        }

        private void Rest(Behaviour part)
        {
            if (part == null || !part.enabled)
                return;
            part.enabled = false;
            resting.Add(part);
        }

        /// <summary>
        /// 쓰러지는 중이거나 재등장을 기다리면 시간이 흘러야 하고, 맞은 반응이나 추격은 끝까지 가야 하므로 재우지 않는다.
        /// 오프닝처럼 다른 쪽이 꺼 둔 것도 손대지 않는다.
        /// </summary>
        private bool CanSleep()
        {
            if (!enabled || isDefeated || IsDying || ManagesOwnDeath || Prowling)
                return false;
            if (contactCooldownTimer > 0f || flashTimer > 0f || hitStaggerTimer > 0f || hitStaggerCooldownTimer > 0f
                || hitKnockbackRemaining > 0f)
                return false;
            if (brain != null && !brain.IsReady)
                return false;
            return hazardType != HazardType.Bear || bearState == BearState.Idle || bearState == BearState.Wander;
        }
    }
}
