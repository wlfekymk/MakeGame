using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 새 게임을 시작하는 자리와 시선. 오프닝, 시작용 자원, 앞에 놓는 잔해가 모두 이 한 곳을 읽는다.
    /// 여객기 잔해 북동쪽 해변이며, 가운데 왼쪽에 부서진 여객기가 꼬리부터 기수까지, 오른쪽에 숲이 들어온다.
    /// 시작 섬은 항상 월드 원점에 있다. 섬 모양이나 잔해 자리를 바꾸면 이 값도 다시 골라야 한다.
    /// </summary>
    public static class StartSpot
    {
        public const float X = 37f;
        public const float Z = 21f;
        /// <summary>시작 시선의 방위(Unity yaw, 북쪽 0도에서 시계 방향).</summary>
        public const float Yaw = 203f;

        // 이 높이를 벗어나면 섬이 바뀌어 해변이 아닌 것이다. 월드 시드에 따라 0.8~1.6m 사이에서 달라진다.
        private const float LowestGround = 0.4f;
        private const float HighestGround = 4f;
        private const float DryGround = 0.5f;

        /// <summary>지면에 맞춘 시작 자리. 해변이 아니면 false이고, 부르는 쪽은 섬 가운데를 쓴다.</summary>
        public static bool TryGet(out Vector3 spot)
        {
            spot = TerrainSampler.SnapToGround(new Vector3(X, 0f, Z));
            return spot.y >= LowestGround && spot.y <= HighestGround;
        }

        /// <summary>시작 시선에서 옆으로 side도 돌린 방향으로 distance만큼 떨어진 곳(양수 = 오른쪽).</summary>
        public static Vector3 Ahead(Vector3 spot, float side, float distance)
        {
            return spot + Quaternion.Euler(0f, Yaw + side, 0f) * Vector3.forward * distance;
        }

        /// <summary>Ahead와 같지만 물에 잠기는 자리면 뭍이 나올 때까지 당긴다. 지면에 맞춘 위치를 돌려준다.</summary>
        public static Vector3 AheadOnLand(Vector3 spot, float side, float distance)
        {
            for (int i = 0; i < 5; i++)
            {
                Vector3 flat = Ahead(spot, side * (1f - 0.2f * i), distance * (1f - 0.08f * i));
                Vector3 ground = TerrainSampler.SnapToGround(new Vector3(flat.x, 0f, flat.z));
                if (ground.y >= DryGround)
                    return ground;
            }
            return spot;
        }

        // 불시착하는 비행기가 지나는 띠(월드 좌표). 바다 쪽에서 들어와 착륙을 비추는 카메라 자리까지이고,
        // 반폭은 날개 끝(17m)에 여유를 더한 값이다. 잔해 자리(WorldMapManager.aircraftWreckOffset)가 바뀌면 함께 고친다.
        public const float PathSeaX = 64f;
        public const float PathSeaZ = -39.3f;
        public const float PathLandX = 16.6f;
        public const float PathLandZ = -7.7f;
        public const float PathHalfWidth = 20f;

        /// <summary>비행기가 미끄러지는 띠 안인가. 나무, 대나무, 큰 바위처럼 서 있는 것은 여기에 놓지 않는다.</summary>
        public static bool IsCrashPath(float x, float z)
        {
            return IsCrashPath(x, z, PathHalfWidth);
        }

        /// <summary>비행기가 미끄러진 길의 가운데에서 halfWidth(m) 안인가. 좁게 주면 동체와 고랑 자리만 걸러 낸다.</summary>
        public static bool IsCrashPath(float x, float z, float halfWidth)
        {
            float alongX = PathLandX - PathSeaX;
            float alongZ = PathLandZ - PathSeaZ;
            float length = Mathf.Sqrt(alongX * alongX + alongZ * alongZ);
            alongX /= length;
            alongZ /= length;
            float dx = x - PathSeaX;
            float dz = z - PathSeaZ;
            float along = dx * alongX + dz * alongZ;
            float across = dx * alongZ - dz * alongX;
            return along >= 0f && along <= length && Mathf.Abs(across) <= halfWidth;
        }

        /// <summary>
        /// 큰 바위를 놓지 않는 자리인가. 비행기가 미끄러지는 띠와, 시작 시선에서 연기와 산이 보여야 하는 앞쪽
        /// (좌우 45도, 45m)이다. 사람 키보다 낮은 돌은 놓아도 된다.
        /// </summary>
        public static bool KeepsOpen(float x, float z)
        {
            float dx = x - X, dz = z - Z;
            if (dx * dx + dz * dz < 45f * 45f)
            {
                float side = Mathf.DeltaAngle(Mathf.Atan2(dx, dz) * Mathf.Rad2Deg, Yaw);
                if (Mathf.Abs(side) < 45f)
                    return true;
            }
            return IsCrashPath(x, z);
        }

        /// <summary>시작 자리에서 수평으로 radius 안인가. 장식을 비울 때 쓴다.</summary>
        public static bool IsNear(Vector3 world, float radius)
        {
            float dx = world.x - X;
            float dz = world.z - Z;
            return dx * dx + dz * dz < radius * radius;
        }
    }
}
