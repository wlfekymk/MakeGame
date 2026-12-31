using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 멀리 있는 위험 요소를 재우고, 플레이어가 다가오면 깨운다. 섬 50개의 위험 요소가 매 프레임 도는 비용을 없앤다.
    ///
    /// 거리만 여기서 재고, 지금 자도 되는지와 무엇을 끄는지는 HazardSource.Sleep이 정한다.
    /// 깨우는 거리는 가장 먼 움직임(HazardBody의 자세 140m)보다 멀어서, 움직임이 보일 거리에서는 늘 깨어 있다.
    /// </summary>
    public class HazardSleep : MonoBehaviour
    {
        private const float WakeDistance = 170f;
        private const float SleepDistance = 190f;      // 경계에서 자고 깨기를 되풀이하지 않게 벌려 둔다
        private const float RoundSeconds = 0.25f;      // 이 시간에 한 번씩은 모두 살핀다
        private const float JumpDistance = 15f;        // 한 프레임에 이보다 옮겨졌으면 지도 이동이나 불러오기다

        private static HazardSleep instance;

        // 플레이 중 재컴파일에도 남도록 static이 아니라 직렬화되는 필드로 든다.
        [SerializeField, HideInInspector] private List<HazardSource> hazards = new List<HazardSource>();
        private int next;
        private Vector3 lastPlayer = Vector3.one * 1e6f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

        /// <summary>위험 요소를 살필 목록에 넣는다. HazardSource가 준비를 마칠 때 한 번 부른다.</summary>
        public static void Register(HazardSource hazard)
        {
            if (instance == null)
                instance = FindAnyObjectByType<HazardSleep>();
            if (instance == null)
                instance = new GameObject("HazardSleep").AddComponent<HazardSleep>();
            instance.hazards.Add(hazard);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            Transform player = GroundWalker.FindPlayer();
            if (dt <= 0f || player == null || hazards.Count == 0)
                return;

            Vector3 at = player.position;
            bool jumped = (at - lastPlayer).sqrMagnitude > JumpDistance * JumpDistance;
            lastPlayer = at;
            int count = jumped ? hazards.Count : Mathf.Clamp(Mathf.CeilToInt(hazards.Count * dt / RoundSeconds), 1, hazards.Count);
            for (int i = 0; i < count && hazards.Count > 0; i++)
            {
                if (next >= hazards.Count)
                    next = 0;
                HazardSource hazard = hazards[next];
                if (hazard == null)
                {
                    hazards.RemoveAt(next);
                    continue;
                }
                next++;
                float sqr = (hazard.transform.position - at).sqrMagnitude;
                if (sqr < WakeDistance * WakeDistance)
                    hazard.WakeUp();
                else if (sqr > SleepDistance * SleepDistance)
                    hazard.RestWhenIdle();
            }
        }
    }
}
