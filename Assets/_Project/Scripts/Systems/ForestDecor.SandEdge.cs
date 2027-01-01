using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 모래와 풀 땅 사이의 경계를 C#에서 읽는다. 그림은 MGShoreline이 그리고 식은 Resources/Shaders/MGSandEdge.hlsl에 있다.
    /// 여기는 그 식을 그대로 옮긴 것이라, 풀 포기를 그려진 풀 무더기 위에 세울 수 있다. 숫자를 고치면 둘을 함께 고친다.
    /// </summary>
    public static partial class ForestDecor
    {
        private const int BlotSize = 256;
        private static byte[] blotMap; // ground.png의 알파를 줄인 것. Tools/textures/sand_edge_preview.py가 만든다.

        /// <summary>
        /// 그 자리에 풀이 얼마나 나 있는가. 0 = 풀 없음, 1 = 온전한 풀 땅. 경계에서는 손바닥만 한 무더기로 끊어진다.
        /// 풀 포기는 이 값이 해시보다 큰 자리에만 세우고, 값이 작을수록 낮게 한다. ground는 지형 위의 월드 좌표다.
        /// </summary>
        public static float SandEdgeGrass(Vector3 ground)
        {
            for (int i = 0; i < islands.Count; i++)
            {
                Island island = islands[i];
                float x = ground.x - island.center.x, z = ground.z - island.center.z;
                if (x * x + z * z > island.radius * island.radius)
                    continue;
                float above = ground.y - island.center.y - IslandMeshGenerator.GrassBoundaryHeight(x, z, island.sandLine, island.sandPhaseA, island.sandPhaseB);
                return above >= 0f ? 1f : SandEdgeGrass(ground.x, ground.z, SandEdgeAmount(ground.x, ground.z, above, island.sandSpan));
            }
            return 0f;
        }

        /// <summary>풀 땅에 가까운 정도(MGSandEdge). 0 = 맨모래, 1 = 온전한 풀 땅. above는 풀 경계선 기준 높이(m)다.</summary>
        private static float SandEdgeAmount(float worldX, float worldZ, float above, float span)
        {
            if (span < 0.001f)
                return above >= 0f ? 1f : 0f;
            float reach = Mathf.Clamp01(1f + above / (span * 2.4f));
            if (reach <= 0.10f)
                return 0f;
            float a0 = Blot(worldX * 0.021f + 0.19f, worldZ * 0.021f + 0.19f), a1 = Blot(worldZ * 0.083f, worldX * 0.083f);
            float blot = Mathf.InverseLerp(0.1f, 0.9f, Mathf.Clamp01((a0 * 0.55f + a1 * 0.45f - 0.27f) * 2.4f));
            blot = blot * blot * (3f - 2f * blot);
            return Mathf.Clamp01((reach - 0.10f - 0.32f * blot) / 0.58f);
        }

        /// <summary>풀 무더기(MGSandEdgeGrass의 가까운 쪽). 풀잎과 모래알 무늬는 평균값으로 둔다.</summary>
        private static float SandEdgeGrass(float worldX, float worldZ, float edge)
        {
            float grow = Mathf.Clamp01((edge - 0.22f) / 0.74f);
            if (grow <= 0f)
                return 0f;
            float wide = Mathf.Clamp01((Blot(worldX * 0.29f + 0.37f, worldZ * 0.29f + 0.37f) - 0.27f) * 2.4f);
            float u = (0.7986f * worldX - 0.6018f * worldZ) * 0.57f + 0.11f * Mathf.Sin(worldZ * 1.9f);
            float v = (0.6018f * worldX + 0.7986f * worldZ) * 0.57f + 0.11f * Mathf.Sin(worldX * 2.3f);
            float tuft = Mathf.Clamp01((Blot(u, v) - 0.20f) * 2f);
            float rank = tuft * 0.44f + wide * 0.22f + 0.26f * 0.6f + 0.18f * 0.5f - 0.06f;
            float limit = 1.06f - 1.28f * grow;
            float t = Mathf.InverseLerp(limit - 0.14f, limit + 0.14f, rank);
            return t * t * (3f - 2f * t);
        }

        /// <summary>지면 얼룩(ground.png의 알파)을 셰이더와 같은 좌표로 읽는다. 표가 없으면 평균값이고, 다음에 다시 찾는다.</summary>
        private static float Blot(float u, float v)
        {
            if (blotMap == null)
            {
                var asset = Resources.Load<TextAsset>("Textures/ground_blot");
                if (asset == null || asset.bytes.Length != BlotSize * BlotSize)
                    return 0.447f;
                blotMap = asset.bytes;
            }
            float x = Mathf.Repeat(u, 1f) * BlotSize - 0.5f, y = Mathf.Repeat(v, 1f) * BlotSize - 0.5f;
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            int left = (x0 + BlotSize) % BlotSize, right = (x0 + 1) % BlotSize;
            int low = (y0 + BlotSize) % BlotSize * BlotSize, high = (y0 + 1) % BlotSize * BlotSize;
            return Mathf.Lerp(Mathf.Lerp(blotMap[low + left], blotMap[low + right], fx),
                Mathf.Lerp(blotMap[high + left], blotMap[high + right], fx), fy) / 255f;
        }
    }
}
