using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 밤의 규칙. 첫날 밤은 평소와 같고, 둘째 날 밤부터 땅 위의 적이 더 멀리서 알아채고 플레이어를 찾아다닌다.
    /// 불 켜진 모닥불 곁에 있으면 먼저 덤비지 않는다. 수치의 근거는 Docs/Design_Night.md.
    /// </summary>
    public static class NightRules
    {
        /// <summary>밤이 시작되는 시각(하루를 0~1로 본 값). SurvivalClock.IsDaytime의 상한과 같다.</summary>
        private const float NightStart = 0.75f;

        /// <summary>모닥불이 지켜 주는 반경(m).</summary>
        public const float FireRadius = 9f;

        /// <summary>모닥불과 높이가 이만큼(m) 넘게 다르면 지켜 주지 않는다.</summary>
        private const float FireHeight = 5f;

        /// <summary>위험한 밤에 땅 위의 적이 알아채는 거리의 배수.</summary>
        private const float DarkSight = 1.3f;

        private static SurvivalClock clock;
        private static float nextClockSearch;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            clock = null;
            nextClockSearch = 0f;
        }

        /// <summary>씬의 시계. 못 찾으면 null이고 1초에 한 번만 다시 찾는다.</summary>
        private static SurvivalClock Clock
        {
            get
            {
                if (clock == null && Time.unscaledTime >= nextClockSearch)
                {
                    nextClockSearch = Time.unscaledTime + 1f;
                    clock = Object.FindAnyObjectByType<SurvivalClock>();
                }
                return clock;
            }
        }

        /// <summary>지금 밤인지. 시계가 없으면 낮으로 본다.</summary>
        public static bool IsNight => Clock != null && !clock.IsDaytime;

        /// <summary>몇 번째 밤인지(첫날 밤 = 0). 낮이면 지난밤의 번호다.</summary>
        public static int NightNumber => Clock != null ? NightNumberAt(clock.elapsedSeconds, clock.secondsPerDay) : 0;

        /// <summary>위험한 밤인지. 첫날 밤은 배우는 밤이라 빼 둔다.</summary>
        public static bool IsDangerous => IsNight && NightNumber >= 1;

        /// <summary>땅 위의 적이 알아채는 거리의 배수.</summary>
        public static float SightScale => IsDangerous ? DarkSight : 1f;

        /// <summary>경과 시간으로 밤 번호를 구한다. 자정을 넘겨도 같은 밤이면 번호가 같다.</summary>
        public static int NightNumberAt(float elapsedSeconds, float secondsPerDay)
        {
            return secondsPerDay > 0f ? Mathf.FloorToInt(elapsedSeconds / secondsPerDay - NightStart) : 0;
        }

        /// <summary>그 밤에 플레이어를 찾아오는 적의 수. 시작 섬에는 하나만 온다.</summary>
        public static int ProwlerCount(int night, GameDifficulty difficulty, bool startingIsland)
        {
            if (night < 1)
                return 0;

            int count = 1 + night / 3;
            if (difficulty == GameDifficulty.Easy)
                count--;
            else if (difficulty == GameDifficulty.Hard)
                count++;
            return Mathf.Clamp(count, 1, startingIsland ? 1 : 3);
        }

        /// <summary>밤에 불 켜진 모닥불이 지켜 주는 자리인지. extra는 반경에 더하는 여유(m)다.</summary>
        public static bool IsFirelit(Vector3 position, float extra = 0f)
        {
            if (!IsNight)
                return false;

            float radius = FireRadius + extra;
            for (int i = 0; i < Campfire.Active.Count; i++)
            {
                Campfire fire = Campfire.Active[i];
                if (fire == null || !fire.isLit)
                    continue;

                Vector3 to = fire.transform.position - position;
                if (Mathf.Abs(to.y) < FireHeight && to.x * to.x + to.z * to.z < radius * radius)
                    return true;
            }
            return false;
        }
    }
}
