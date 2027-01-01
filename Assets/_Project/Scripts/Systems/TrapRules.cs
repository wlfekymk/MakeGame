using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>덫의 종류. 정수로 저장되므로 순서를 바꾸지 말 것.</summary>
    public enum FoodTrapKind { Fish = 0, Bird = 1 }

    /// <summary>
    /// 통발과 새덫이 얼마 만에 몇 마리를 잡는지 정하는 계산. 시계와 오브젝트를 모르므로 따로 시험할 수 있다.
    /// 하루는 600초다. 통발 하나가 하루 한 마리쯤이라 낚시와 사냥을 대신하지 않는다.
    /// </summary>
    public static class TrapRules
    {
        public const int FishMax = 3;
        public const int BirdMax = 1;

        /// <summary>통발을 놓을 수 있는 물 깊이(m).</summary>
        public const float FishMinDepth = 0.7f;
        public const float FishMaxDepth = 30f;

        /// <summary>같은 종류의 덫이 이 거리(m) 안에 있으면 먹잇감을 나눠 갖는다.</summary>
        public const float CrowdRadius = 25f;

        /// <summary>해가 떠 있는 시간(하루의 비율). SurvivalClock.IsDaytime과 같은 기준이다.</summary>
        private const double DayStart = 0.25, DayEnd = 0.75;

        /// <summary>담아 둘 수 있는 마릿수.</summary>
        public static int MaxCatch(FoodTrapKind kind) => kind == FoodTrapKind.Fish ? FishMax : BirdMax;

        /// <summary>
        /// 한 마리에 걸리는 시간(초). 통발은 깊을수록, 미끼가 있으면 빠르다. 새덫은 낮에만 시간이 흐르고
        /// 낮 하루(300초)에 한 마리다.
        /// </summary>
        public static float SecondsPerCatch(FoodTrapKind kind, float depth, bool baited, int neighbours)
        {
            float seconds;
            if (kind == FoodTrapKind.Bird)
                seconds = 300f;
            else
            {
                seconds = depth >= 8f ? 330f : depth >= 3f ? 450f : 600f;
                if (baited)
                    seconds *= 0.5f;
            }
            return seconds * (1 + Mathf.Max(0, neighbours));
        }

        /// <summary>두 시각(경과 초) 사이에서 해가 떠 있던 시간(초).</summary>
        public static float DaylightBetween(double from, double to, double secondsPerDay)
        {
            if (to <= from || secondsPerDay <= 0)
                return 0f;
            return (float)(DaylightUntil(to, secondsPerDay) - DaylightUntil(from, secondsPerDay));
        }

        /// <summary>처음부터 그 시각까지 해가 떠 있던 시간의 합(초).</summary>
        private static double DaylightUntil(double at, double day)
        {
            double days = System.Math.Floor(at / day);
            double part = at / day - days;
            double today = System.Math.Min(System.Math.Max(part - DayStart, 0), DayEnd - DayStart);
            return (days * (DayEnd - DayStart) + today) * day;
        }

        /// <summary>
        /// 흐른 시간만큼 진행하고 새로 잡은 마릿수를 돌려준다. 미끼는 한 마리에 하나씩 없어진다.
        /// 가득 차면 진행도 멈춘다(비운 순간 바로 또 잡히지 않는다).
        /// </summary>
        public static int Advance(FoodTrapKind kind, float seconds, float depth, int neighbours,
            ref float progress, ref int caught, ref bool baited)
        {
            int added = 0, max = MaxCatch(kind);
            progress += Mathf.Max(0f, seconds);
            while (caught < max)
            {
                float need = SecondsPerCatch(kind, depth, baited, neighbours);
                if (progress < need)
                    return added;
                progress -= need;
                baited = false;
                caught++;
                added++;
            }
            progress = 0f;
            return added;
        }
    }
}
