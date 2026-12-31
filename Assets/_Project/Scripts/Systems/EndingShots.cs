using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 엔딩 배경 카메라의 구도. 시간만 받아 계산하므로 Unity 없이도 확인할 수 있다.
    /// 화면 가운데에는 글자 판이 있어, 섬은 왼쪽에 두고 지는 해는 오른쪽에 둔다.
    /// </summary>
    public static class EndingShots
    {
        /// <summary>엔딩 배경의 하루 진행률. 0.75가 일몰이고, 이 값이면 해가 수평선 위 약 5도에 걸린다. 0.742를 넘기면 달빛으로 넘어가기 시작한다.</summary>
        public const float SunsetTimeOfDay = 0.735f;

        /// <summary>노을 때 해가 보이는 방위. DayNightCycle의 해 궤도(yaw 170)와 같다.</summary>
        public const float SunYaw = 170f;

        private const float IslandLeft = 19f;  // 화면 가운데에서 섬 중심까지(도)
        private const float SunRight = 23f;    // 화면 가운데에서 해까지(도)
        private const float SwayDegrees = 6f;  // 섬 둘레를 좌우로 도는 폭
        private const float SwaySeconds = 150f;

        public struct View
        {
            public Vector3 position;
            public float yaw;
            public float pitch;
            public float fov;
        }

        /// <summary>엔딩이 시작되고 t초 뒤의 카메라. center = 섬 중심, 높이는 해수면 기준.</summary>
        public static View At(EndingKind kind, float t, Vector3 center, float islandRadius)
        {
            float height = 7f;
            float pitch = -3f;
            float fov = 45f;
            float travel = 60f;  // 천천히 멀어지는 거리. 음수면 다가간다
            float bob = 0.3f;    // 배 위에서 보는 듯한 출렁임
            switch (kind)
            {
                case EndingKind.Aircraft: // 하늘에서 내려다보며 떠난다
                    height = 62f;
                    pitch = 5f;
                    fov = 50f;
                    travel = 110f;
                    bob = 0f;
                    break;
                case EndingKind.Trophy: // 조금 높은 곳에서 넓게
                    height = 16f;
                    bob = 0f;
                    break;
                case EndingKind.Stay: // 떠나지 않고 섬으로 다가간다
                    travel = -40f;
                    break;
            }

            float sway = Mathf.Sin(t * 2f * Mathf.PI / SwaySeconds) * SwayDegrees;
            float toIsland = SunYaw - SunRight - IslandLeft + sway;
            float distance = islandRadius * 2f + 60f + travel * Ease(t / 90f);
            float radians = toIsland * Mathf.Deg2Rad;
            return new View
            {
                position = new Vector3(center.x - Mathf.Sin(radians) * distance,
                    height + Mathf.Sin(t * 0.8f) * bob, center.z - Mathf.Cos(radians) * distance),
                yaw = toIsland + IslandLeft,
                pitch = pitch,
                fov = fov,
            };
        }

        /// <summary>처음부터 움직이다가 끝에서 부드럽게 멎는 0~1.</summary>
        private static float Ease(float k)
        {
            k = 1f - Mathf.Clamp01(k);
            return 1f - k * k;
        }
    }
}
