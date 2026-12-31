using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 화면만의 시계. 바다, 해안, 풀, 바람, 구름처럼 게임 규칙에 영향이 없는 움직임이 읽는다.
    /// 평소에는 Time.time과 같다. 엔딩처럼 게임을 멈춘(timeScale 0) 채 풍경만 움직여야 할 때
    /// EndingScene이 Advance로 앞으로 보낸다. 더한 시간은 되돌리지 않으므로 끝난 뒤에도 파도가 튀지 않는다.
    /// 하늘과 빛이 읽는 시각도 여기서 잠시 붙잡을 수 있다. 저장되는 SurvivalClock은 건드리지 않는다.
    /// </summary>
    public static class VisualClock
    {
        /// <summary>시각이 갑자기 바뀐 뒤 서서히 따라가는 값들이 곧바로 맞춰야 하는 프레임 수.</summary>
        private const int SettleFrames = 2;

        private static float offset;
        private static float step;
        private static int stepFrame = -1;
        private static float heldTimeOfDay = -1f;
        private static int changeFrame = -100;

        public static float Now => Time.time + offset;

        /// <summary>이번 프레임에 화면 시계가 흐른 시간. 게임이 멈춰 있어도 Advance한 만큼 흐른다.</summary>
        public static float Delta => Time.deltaTime + (stepFrame == Time.frameCount ? step : 0f);

        /// <summary>방금 시각을 붙잡거나 놓았는가. 이때는 색과 구름을 서서히 바꾸지 않고 바로 맞춘다.</summary>
        public static bool JustChanged => Time.frameCount - changeFrame <= SettleFrames;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            offset = 0f;
            step = 0f;
            stepFrame = -1;
            heldTimeOfDay = -1f;
            changeFrame = -100;
        }

        /// <summary>게임이 멈춘 동안 화면 시계를 seconds만큼 보낸다. 다른 것보다 먼저, 프레임마다 한 번 부른다.</summary>
        public static void Advance(float seconds)
        {
            step = Mathf.Max(0f, seconds);
            stepFrame = Time.frameCount;
            offset += step;
        }

        /// <summary>하늘과 빛이 읽을 하루 진행률(0~1).</summary>
        public static float TimeOfDay(SurvivalClock clock)
        {
            return heldTimeOfDay >= 0f ? heldTimeOfDay : clock.TimeOfDay01;
        }

        public static void HoldTimeOfDay(float timeOfDay01)
        {
            heldTimeOfDay = Mathf.Clamp01(timeOfDay01);
            changeFrame = Time.frameCount;
        }

        public static void ReleaseTimeOfDay()
        {
            heldTimeOfDay = -1f;
            changeFrame = Time.frameCount;
        }
    }
}
