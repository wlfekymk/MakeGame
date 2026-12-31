using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 물가 생물(물고기, 게, 대왕 크랩)과 떠밀려 온 자원을 실제 해안선에 맞춰 놓는 계산.
    ///
    /// 예전에는 산포 반경의 80~100%를 물가로 쳤다. 섬이 커지거나 만이 파이면 그 자리는 뭍 한가운데다.
    /// 여기서는 섬 바깥에서 안쪽으로 지면 높이를 재며 들어와 처음 물 위로 나온 곳을 해안선으로 삼는다.
    /// 뽑힌 방향이 절벽이면 옆 방향으로 돌아가며 걸어 들어갈 수 있는 해변을 찾는다.
    /// 난수를 쓰지 않으므로 같은 방향과 같은 지형이면 언제나 같은 자리가 나온다.
    /// </summary>
    public static class ShorePlacement
    {
        /// <summary>섬 중심에서 (x, z)만큼 떨어진 곳의 지면 높이(월드 y). 지면이 없으면 false다.</summary>
        public delegate bool GroundSampler(float x, float z, out float y);

        /// <summary>섬 중심에서 (x, z)만큼 떨어진 높이 y의 자리를 써도 되는지.</summary>
        public delegate bool GroundFilter(float x, float z, float y);

        private const float MarchStep = 2f;       // 해안선을 찾아 들어오는 간격
        private const int RefineSteps = 5;        // 간격 안을 반씩 좁히는 횟수(오차 약 6cm)
        private const int DirectionCount = 24;    // 15도 간격으로 한 바퀴
        private const float BeachDepth = 3f;      // 해안선에서 뭍으로 이만큼을 해변으로 쓴다
        private const float BeachMaxHeight = 1.2f; // 그 끝이 이보다 높으면 절벽이다
        private const float FishMinDepth = 0.6f;  // 물고기가 있을 최소 수심
        private const float FishSwimDepth = 0.4f; // 수면에서 물고기까지
        private const float FishSeekDistance = 12f; // 해안선에서 이만큼 나가며 깊은 곳을 찾는다
        private const float FishSpread = 2f;      // 깊은 곳에서 더 흩어 놓는 폭
        private const float UpperBeachStep = 0.5f;    // 해변 위쪽을 훑는 간격
        private const float UpperBeachMaxRise = 0.7f; // 1m에 이보다 높아지면 절벽 면이다(약 35도)

        private const float UpperBeachSpacing = 2f;   // 떠밀려 온 자원끼리 띄우는 거리

        /// <summary>해변 위쪽으로 볼 범위. 깊이는 해안선에서 뭍으로 잰 거리, 높이는 해수면 위다(m).</summary>
        private struct UpperBeachRange
        {
            public float minDepth, maxDepth, minHeight, maxHeight;

            /// <summary>네 값을 한 번에 채운다.</summary>
            public UpperBeachRange(float minDepth, float maxDepth, float minHeight, float maxHeight)
            {
                this.minDepth = minDepth;
                this.maxDepth = maxDepth;
                this.minHeight = minHeight;
                this.maxHeight = maxHeight;
            }
        }

        // 첫 줄이 TERRAIN.md의 기준이다. 온 둘레에 자리가 없을 때만 다음 줄로 넓힌다.
        private static readonly UpperBeachRange[] UpperBeachRanges =
        {
            new UpperBeachRange(5f, 12f, 0.8f, 2f),
            new UpperBeachRange(4f, 15f, 0.6f, 2.5f),
            new UpperBeachRange(3f, 18f, 0.4f, 3.2f),
            new UpperBeachRange(2f, 22f, 0.25f, 4f),
        };

        /// <summary>
        /// 물고기 자리. 해변 앞 수심 0.6m가 넘는 물속이며 y는 헤엄치는 높이다.
        /// spread(0~1)는 바다 쪽으로 흩는 정도다. 결과는 섬 중심 기준 x, z와 월드 y다.
        /// </summary>
        public static bool TryFindWater(GroundSampler ground, Vector2 direction, float maxRadius, float seaLevel,
            float spread, out Vector3 position)
        {
            return TryFind(ground, direction, maxRadius, seaLevel, spread, true, out position);
        }

        /// <summary>
        /// 게와 대왕 크랩 자리. 해안선에서 뭍으로 3m 안의 해변이며 y는 지면이다.
        /// spread(0~1)는 뭍 쪽으로 흩는 정도다. 결과는 섬 중심 기준 x, z와 월드 y다.
        /// </summary>
        public static bool TryFindBeach(GroundSampler ground, Vector2 direction, float maxRadius, float seaLevel,
            float spread, out Vector3 position)
        {
            return TryFind(ground, direction, maxRadius, seaLevel, spread, false, out position);
        }

        /// <summary>
        /// 떠밀려 온 자원(금속조각, 부력통, 연료, 천조각) 자리. 해안선에서 뭍으로 5~12m, 해수면 위 0.8~2.0m다.
        /// 온 둘레에 그런 자리가 없으면 폭과 높이 범위를 조금씩 넓혀 다시 찾는다.
        /// taken은 이 섬에 이미 놓은 자리(섬 중심 기준 x, z)이며 서로 겹치지 않게 피한다. null이면 보지 않는다.
        /// allowed가 있으면 그 조건을 만족하는 자리만 고른다(걸어서 닿는 땅인지 등).
        /// spread(0~1)는 뭍 쪽으로 들어간 정도다. 결과는 섬 중심 기준 x, z와 월드 y다.
        /// </summary>
        public static bool TryFindUpperBeach(GroundSampler ground, Vector2 direction, float maxRadius, float seaLevel,
            float spread, List<Vector2> taken, GroundFilter allowed, out Vector3 position)
        {
            // 해안선은 범위를 넓혀도 같으므로 방향마다 한 번만 잰다. 0은 아직 안 잼, 음수는 해안선 없음이다.
            var shores = new float[DirectionCount];
            float baseAngle = Mathf.Atan2(direction.y, direction.x);

            for (int step = 0; step < UpperBeachRanges.Length; step++)
            {
                for (int i = 0; i < DirectionCount; i++)
                {
                    float angle = baseAngle + TurnAngle(i);
                    float cos = Mathf.Cos(angle);
                    float sin = Mathf.Sin(angle);

                    if (shores[i] == 0f)
                        shores[i] = TryFindShoreline(ground, cos, sin, maxRadius, seaLevel, out float shore) ? shore : -1f;
                    if (shores[i] < 0f)
                        continue;
                    if (TryPlaceOnUpperBeach(ground, cos, sin, shores[i], seaLevel, spread, UpperBeachRanges[step],
                            taken, allowed, out position))
                        return true;
                }
            }

            position = Vector3.zero;
            return false;
        }

        /// <summary>한 방향의 해변 위쪽에서 범위에 맞는 자리를 찾는다. spread가 가리키는 깊이에서 가까운 곳부터 본다.</summary>
        private static bool TryPlaceOnUpperBeach(GroundSampler ground, float cos, float sin, float shore, float seaLevel,
            float spread, UpperBeachRange range, List<Vector2> taken, GroundFilter allowed,
            out Vector3 position)
        {
            position = Vector3.zero;
            float wanted = Mathf.Lerp(range.minDepth, range.maxDepth, Mathf.Clamp01(spread));
            int count = Mathf.CeilToInt((range.maxDepth - range.minDepth) / UpperBeachStep) * 2 + 1;

            for (int i = 0; i < count; i++)
            {
                float depth = wanted + AlternatingOffset(i) * UpperBeachStep;
                if (depth < range.minDepth || depth > range.maxDepth)
                    continue;

                float distance = shore - depth;
                if (IsTaken(taken, cos * distance, sin * distance))
                    continue;
                if (distance <= 0f || !ground(cos * distance, sin * distance, out float y))
                    continue;
                if (y < seaLevel + range.minHeight || y > seaLevel + range.maxHeight)
                    continue;

                // 바다 쪽 1m 앞과 높이가 크게 다르면 절벽 면이다.
                float outer = distance + 1f;
                if (!ground(cos * outer, sin * outer, out float outerY) || Mathf.Abs(y - outerY) > UpperBeachMaxRise)
                    continue;

                if (allowed != null && !allowed(cos * distance, sin * distance, y))
                    continue;

                position = new Vector3(cos * distance, y, sin * distance);
                return true;
            }
            return false;
        }

        /// <summary>이미 놓은 자원과 너무 가까운 자리인지. taken이 null이면 보지 않는다.</summary>
        private static bool IsTaken(List<Vector2> taken, float x, float z)
        {
            if (taken == null)
                return false;

            for (int i = 0; i < taken.Count; i++)
            {
                float dx = taken[i].x - x;
                float dz = taken[i].y - z;
                if (dx * dx + dz * dz < UpperBeachSpacing * UpperBeachSpacing)
                    return true;
            }
            return false;
        }

        /// <summary>0, +1, -1, +2, -2 … 순서의 값.</summary>
        private static int AlternatingOffset(int index)
        {
            return (index + 1) / 2 * ((index & 1) == 1 ? 1 : -1);
        }

        /// <summary>index번째로 살필 방향이 뽑힌 방향에서 돌아간 각도(라디안). 가까운 쪽부터 나온다.</summary>
        private static float TurnAngle(int index)
        {
            return AlternatingOffset(index) * (2f * Mathf.PI / DirectionCount);
        }

        /// <summary>해변을 먼저 찾고, 온 둘레가 절벽이면 절벽 물가라도 고른다.</summary>
        private static bool TryFind(GroundSampler ground, Vector2 direction, float maxRadius, float seaLevel,
            float spread, bool inWater, out Vector3 position)
        {
            float baseAngle = Mathf.Atan2(direction.y, direction.x);
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < DirectionCount; i++)
                {
                    float angle = baseAngle + TurnAngle(i);
                    float cos = Mathf.Cos(angle);
                    float sin = Mathf.Sin(angle);

                    if (!TryFindShoreline(ground, cos, sin, maxRadius, seaLevel, out float shore))
                        continue;
                    if (pass == 0 && !IsBeach(ground, cos, sin, shore, seaLevel))
                        continue;

                    bool found = inWater
                        ? TryPlaceFish(ground, cos, sin, shore, seaLevel, spread, out position)
                        : TryPlaceOnBeach(ground, cos, sin, shore, pass == 0 ? spread : 0f, out position);
                    if (found)
                        return true;
                }
            }

            position = Vector3.zero;
            return false;
        }

        /// <summary>한 방향에서 가장 바깥쪽 해안선까지의 거리를 찾는다.</summary>
        private static bool TryFindShoreline(GroundSampler ground, float cos, float sin, float maxRadius,
            float seaLevel, out float shore)
        {
            shore = 0f;
            for (float distance = maxRadius; distance > BeachDepth; distance -= MarchStep)
            {
                if (!IsLand(ground, cos, sin, distance, seaLevel))
                    continue;

                float land = distance;
                float water = distance + MarchStep;
                for (int i = 0; i < RefineSteps; i++)
                {
                    float middle = (land + water) * 0.5f;
                    if (IsLand(ground, cos, sin, middle, seaLevel))
                        land = middle;
                    else
                        water = middle;
                }
                shore = land;
                return true;
            }
            return false;
        }

        /// <summary>그 거리의 지면이 해수면 이상인지.</summary>
        private static bool IsLand(GroundSampler ground, float cos, float sin, float distance, float seaLevel)
        {
            return ground(cos * distance, sin * distance, out float y) && y >= seaLevel;
        }

        /// <summary>해안선 안쪽이 걸어 들어갈 수 있는 완만한 해변인지(절벽과 좁은 모래톱을 뺀다).</summary>
        private static bool IsBeach(GroundSampler ground, float cos, float sin, float shore, float seaLevel)
        {
            float inner = shore - BeachDepth;
            return ground(cos * inner, sin * inner, out float y)
                && y >= seaLevel && y <= seaLevel + BeachMaxHeight;
        }

        /// <summary>해안선에서 뭍 쪽으로 spread만큼 들어간 지면에 놓는다.</summary>
        private static bool TryPlaceOnBeach(GroundSampler ground, float cos, float sin, float shore, float spread,
            out Vector3 position)
        {
            float distance = shore - BeachDepth * Mathf.Clamp01(spread);
            bool hit = ground(cos * distance, sin * distance, out float y);
            position = new Vector3(cos * distance, y, sin * distance);
            return hit;
        }

        /// <summary>해안선에서 바다 쪽으로 나가 충분히 깊은 첫 자리에 놓는다.</summary>
        private static bool TryPlaceFish(GroundSampler ground, float cos, float sin, float shore, float seaLevel,
            float spread, out Vector3 position)
        {
            position = Vector3.zero;
            for (float outward = 0.5f; outward <= FishSeekDistance; outward += 0.5f)
            {
                float distance = shore + outward;
                if (!ground(cos * distance, sin * distance, out float y))
                    return false; // 지면 메시가 끝났다. 깊이를 알 수 없다
                if (y > seaLevel - FishMinDepth)
                    continue;

                float farther = distance + FishSpread * Mathf.Clamp01(spread);
                if (ground(cos * farther, sin * farther, out float fartherY) && fartherY <= seaLevel - FishMinDepth)
                    distance = farther;

                position = new Vector3(cos * distance, seaLevel - FishSwimDepth, sin * distance);
                return true;
            }
            return false;
        }
    }
}
