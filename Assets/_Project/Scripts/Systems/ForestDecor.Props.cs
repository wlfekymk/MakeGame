using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 땅 위의 작은 소품(조개, 자갈, 밀려온 해초, 바랜 가지, 마른 야자 잎, 낙엽, 버섯)을 뿌린다.
    ///
    /// 구역 나누기, 땅 높이, 건물 자리 비우기, 그리기는 바닥 식물(ForestDecor)과 함께 쓴다. 충돌이 없고 주울 수 없는
    /// 장식이다. 줍는 물건과 헷갈리지 않게 온전한 코코넛이나 푸른 야자 잎은 두지 않는다.
    ///  · 물가: 만조선 높이를 따라 해초 띠가 구불구불 이어지고 가지와 조개가 섞인다. 그 위에 옅은 옛 띠가 하나 더 있다.
    ///  · 해변: 자갈은 큰 돌 둘레에 무리를 짓고 조개와 산호 조각은 드문드문 놓인다. 풀 가까이에는 마른 야자 잎이 떨어져 있다.
    ///  · 모래와 풀의 경계: 잔돌과 잔가지, 마른 잎.
    ///  · 숲: 낙엽과 잔가지, 가끔 이끼 앉은 통나무와 버섯.
    ///  · 바위 둘레: 부서진 자갈.
    /// </summary>
    public static partial class ForestDecor
    {
        /// <summary>AllSpecies에서 소품이 시작하는 자리.</summary>
        private const int FirstProp = 14;

        /// <summary>소품 종류. 순서는 AllSpecies의 소품 순서와 같다.</summary>
        private enum Prop
        {
            None = -1,
            PebbleSmall, PebbleBig, Gravel, ShellsA, ShellsB, Scallop, Conch, Star, Coral, WrackA, WrackB,
            DriftBig, DriftSmall, Husk, FrondA, FrondB, Twigs, Leaves, Log, Mushroom,
        }

        private const float PropSpacing = 1.15f;     // 소품 후보의 간격
        private const float WrackHeight = 0.72f;     // 해초 띠의 해수면 위 높이
        private const float WrackSpacing = 0.62f;    // 해초 띠의 후보 간격
        private const float PebbleCell = 4.2f;       // 자갈 무리 사이의 간격

        private static Material propMaterial;
        private static Material stoneMaterial;

        /// <summary>소품 모음 그림을 입힌 재질. 그림을 못 찾으면 null이고 다음에 다시 찾는다.</summary>
        private static Material GetPropMaterial()
        {
            if (propMaterial == null)
                propMaterial = CreatePropMaterial("MG~GroundProps", "ground_props");
            return propMaterial;
        }

        /// <summary>깨진 자갈과 돌에만 쓰는 재질. 그림을 못 찾으면 null이고 다음에 다시 찾는다.</summary>
        private static Material GetStoneMaterial()
        {
            if (stoneMaterial == null)
                stoneMaterial = CreatePropMaterial("MG~StoneBits", "stone_bits");
            return stoneMaterial;
        }

        /// <summary>색 그림과 요철 그림(이름_n)을 입힌 무광 재질을 만든다. 그림이 없으면 null이다.</summary>
        private static Material CreatePropMaterial(string materialName, string textureName)
        {
            var color = Resources.Load<Texture2D>("Textures/" + textureName);
            var normal = Resources.Load<Texture2D>("Textures/" + textureName + "_n");
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (color == null || normal == null || shader == null)
                return null;

            var material = new Material(shader) { name = materialName, enableInstancing = true };
            material.SetTexture("_BaseMap", color);
            material.SetTexture("_BumpMap", normal);
            material.EnableKeyword("_NORMALMAP");
            material.SetFloat("_Smoothness", 0.16f);
            material.SetFloat("_Metallic", 0f);
            return material;
        }

        /// <summary>
        /// 모래와 풀의 경계를 알려 준다. 모래는 지형보다 조금 떠 있는 덮개라, 그 위의 소품은 덮개만큼 올려야 묻히지 않는다.
        /// span은 모래가 풀 땅으로 바뀌는 높이 폭(m)이다.
        /// </summary>
        public static void SetSandLine(Transform islandRoot, float line, float phaseA, float phaseB, float span, bool grassCovered)
        {
            foreach (Island island in islands)
            {
                if (island.root != islandRoot)
                    continue;
                island.sandLine = line;
                island.sandPhaseA = phaseA;
                island.sandPhaseB = phaseB;
                island.sandSpan = span;
                island.grassCovered = grassCovered;
            }
        }

        /// <summary>
        /// 눈에 보이는 지면이 지형 콜라이더보다 떠 있는 높이(m). 지형에 맞춘 자리(ground)에 이만큼을 더해야 생물의 발이
        /// 모래나 풀 덮개에 묻히지 않는다. 덮개가 없는 풀 땅과 섬 밖에서는 0이다.
        /// </summary>
        public static float CoverLift(Vector3 ground)
        {
            for (int i = 0; i < islands.Count; i++)
            {
                Island island = islands[i];
                float x = ground.x - island.center.x, z = ground.z - island.center.z;
                if (x * x + z * z > island.radius * island.radius)
                    continue;
                if (island.grassCovered)
                    return IslandMeshGenerator.GroundCapOffset;
                float above = ground.y - island.center.y - IslandMeshGenerator.GrassBoundaryHeight(x, z, island.sandLine, island.sandPhaseA, island.sandPhaseB);
                return IslandMeshGenerator.GroundCapOffset * (1f - Mathf.Clamp01(above / 0.06f));
            }
            return 0f;
        }

        /// <summary>구역 하나에 소품을 뿌린다. 자리는 위치 해시로만 정한다.</summary>
        private static void PlantProps(Island island, Patch patch, int cx, int cz)
        {
            int steps = Mathf.RoundToInt(CellSize / PropSpacing);
            float step = CellSize / steps;
            for (int iz = 0; iz < steps; iz++)
            {
                for (int ix = 0; ix < steps; ix++)
                {
                    int gx = cx * steps + ix, gz = cz * steps + iz;
                    float x = (gx + 0.5f + (Hash(gx, gz, island.salt + 60u) - 0.5f) * 0.95f) * step;
                    float z = (gz + 0.5f + (Hash(gx, gz, island.salt + 61u) - 0.5f) * 0.95f) * step;
                    TryProp(island, patch, gx, gz, x, z, false);
                }
            }
            if (island.forest == null)
                return;

            // 해초 띠는 좁고 빽빽해서 따로 촘촘히 훑는다. 띠 높이를 벗어난 자리는 물리로 재기 전에 거른다.
            steps = Mathf.RoundToInt(CellSize / WrackSpacing);
            step = CellSize / steps;
            for (int iz = 0; iz < steps; iz++)
            {
                for (int ix = 0; ix < steps; ix++)
                {
                    int gx = cx * steps + ix, gz = cz * steps + iz;
                    float x = (gx + 0.5f + (Hash(gx, gz, island.salt + 80u) - 0.5f) * 0.9f) * step;
                    float z = (gz + 0.5f + (Hash(gx, gz, island.salt + 81u) - 0.5f) * 0.9f) * step;
                    if (Mathf.Abs(island.forest.GroundHeight(x, z) - WrackHeight + 0.15f) < 0.7f)
                        TryProp(island, patch, gx, gz, x, z, true);
                }
            }
        }

        /// <summary>자리 하나를 보고, 그곳에 어울리는 소품이 있으면 놓는다. wrack이면 해초 띠만 본다.</summary>
        private static void TryProp(Island island, Patch patch, int gx, int gz, float x, float z, bool wrack)
        {
            float rSq = x * x + z * z;
            if (rSq > island.radius * island.radius || rSq < 4f * 4f)
                return;
            var spot = new Vector3(island.center.x + x, 0f, island.center.z + z);
            if (!IsFree(spot) || !TryGround(island, spot, out RaycastHit hit) || hit.normal.y < MaxSlopeNormalY)
                return;
            if (island.forest != null && island.forest.IsUnderBoulder(x, z))
                return;

            float height = hit.point.y - island.center.y;
            float above = height - IslandMeshGenerator.GrassBoundaryHeight(x, z, island.sandLine, island.sandPhaseA, island.sandPhaseB);
            uint salt = island.salt + (wrack ? 90u : 0u);
            float roll = Hash(gx, gz, salt + 62u);
            float pick = Hash(gx, gz, salt + 63u);
            float turn = Hash(gx, gz, salt + 64u);
            // 산길과 집터는 비운다. 모래밭은 비탈길 위라도 비우지 않는다(납작해서 걷거나 짓는 데 걸리지 않는다).
            if (height < -0.5f || (above >= 0.1f && island.forest != null && island.forest.OpenDistance(x, z) < 0.2f))
                return;

            bool alongShore = false;
            Prop prop = wrack ? PickWrack(island, x, z, height, above, hit.normal.y, roll, pick, out alongShore)
                : above < 0.1f ? PickBeach(island, x, z, height, above, roll, pick)
                : PickInland(island, x, z, roll, pick);
            if (prop == Prop.None && !wrack)
                prop = PickNearRock(island, x, z, roll, pick);
            if (prop == Prop.None)
                return;

            if (alongShore)
            {
                // 띠의 긴 쪽(모델의 X축)을 물가와 나란히 둔다. 조금씩 어긋나야 자연스럽다.
                float downhill = Mathf.Atan2(hit.normal.x, hit.normal.z) * Mathf.Rad2Deg;
                turn = Mathf.Repeat((downhill + (turn - 0.5f) * 36f + (pick < 0.5f ? 0f : 180f)) / 360f, 1f);
            }
            Add(island, patch, FirstProp + (int)prop, hit, turn, Hash(gx, gz, salt + 65u),
                (above < 0f || island.grassCovered ? IslandMeshGenerator.GroundCapOffset : 0f) + 0.022f);
        }

        /// <summary>
        /// 만조선의 해초 띠. 높이가 천천히 오르내리는 선을 따라 3~8m 이어지다 1~3m 끊기고, 폭은 0.3~1m로 바뀐다.
        /// 풀이 파고드는 곳(경계선 가까이)에는 놓지 않는다. alongShore면 물가와 나란히 놓는다.
        /// </summary>
        private static Prop PickWrack(Island island, float x, float z, float height, float above, float up, float roll, float pick, out bool alongShore)
        {
            alongShore = false;
            float run = Noise(x, z, 3.4f, island.salt + 71u);
            if (above > -0.36f || run < 0.17f)
                return Prop.None;
            // 풀이 물가 가까이 내려온 곳에서는 띠도 풀 아래로 내려온다.
            float line = Mathf.Min(WrackHeight + (Noise(x, z, 15f, island.salt + 70u) - 0.5f) * 0.30f, height - above - 0.50f);
            // 땅 위 거리를 높이 차이로 바꾼다. 거의 평평한 곳에서도 띠가 끊기지 않게 기울기의 바닥값을 둔다.
            float slope = Mathf.Max(0.05f, Mathf.Sqrt(1f - up * up));
            float half = Mathf.Lerp(0.10f, 0.40f, Noise(x, z, 2.6f, island.salt + 75u)) * Mathf.InverseLerp(0.17f, 0.27f, run) + 0.05f;
            float off = Mathf.Abs(height - line) / slope;
            if (off > half + 0.35f || (off > half && pick < 0.80f))
                return Prop.None; // 띠 바로 바깥에는 가벼운 조개와 자갈만 흩어진다
            if (roll > 0.92f)
                return Prop.None;
            alongShore = pick < 0.74f;
            return pick < 0.38f ? Prop.WrackA : pick < 0.66f ? Prop.WrackB : pick < 0.735f ? Prop.DriftSmall
                : pick < 0.74f ? Prop.DriftBig : pick < 0.77f ? Prop.Twigs : pick < 0.79f ? Prop.Husk : pick < 0.86f ? Prop.ShellsA
                : pick < 0.93f ? Prop.ShellsB : pick < 0.97f ? Prop.PebbleSmall : Prop.Coral;
        }

        /// <summary>자갈 무리. 넓은 얼룩 안에서 칸마다 가운데 하나를 정하고, 큰 돌 둘레에 잔돌을 모은다. 무리 사이는 비운다.</summary>
        private static Prop PickPebble(Island island, float x, float z, float height)
        {
            int cx = Mathf.FloorToInt(x / PebbleCell), cz = Mathf.FloorToInt(z / PebbleCell);
            float mx = (cx + 0.3f + 0.4f * Hash(cx, cz, island.salt + 76u)) * PebbleCell;
            float mz = (cz + 0.3f + 0.4f * Hash(cx, cz, island.salt + 77u)) * PebbleCell;
            float stony = Noise(mx, mz, 11f, island.salt + 72u) * 0.7f + Hash(cx, cz, island.salt + 73u) * 0.3f;
            if (stony < (height < 1.2f ? 0.46f : 0.58f))
                return Prop.None;
            float away = Mathf.Sqrt((x - mx) * (x - mx) + (z - mz) * (z - mz));
            return away < 0.6f ? Prop.PebbleBig : away < 1.25f ? Prop.PebbleSmall : Prop.None;
        }

        /// <summary>모래 위에 드문드문 놓이는 소품.</summary>
        private static Prop PickBeach(Island island, float x, float z, float height, float above, float roll, float pick)
        {
            Prop stone = PickPebble(island, x, z, height);
            if (stone != Prop.None)
                return stone;

            // 모래가 흙과 풀로 바뀌는 곳에는 잔돌, 잔가지, 마른 잎이 모인다.
            float edge = SandEdgeAmount(island.center.x + x, island.center.z + z, above, island.sandSpan);
            if (edge > 0.12f && roll < 0.26f * Mathf.InverseLerp(0.12f, 0.45f, edge))
                return pick < 0.46f ? Prop.Gravel : pick < 0.66f ? Prop.PebbleSmall : pick < 0.86f ? Prop.Twigs : Prop.Leaves;

            float rest = roll;
            if (above > -0.7f && rest < 0.05f)
                return pick < 0.40f ? Prop.FrondA : pick < 0.72f ? Prop.FrondB : pick < 0.86f ? Prop.Husk : Prop.Twigs;
            if (rest < 0.10f)
            {
                return pick < 0.34f ? Prop.ShellsA : pick < 0.66f ? Prop.ShellsB : pick < 0.78f ? Prop.Coral
                    : pick < 0.88f ? Prop.Scallop : pick < 0.95f ? Prop.Conch : height < 0.5f ? Prop.Star : Prop.PebbleSmall;
            }
            return Prop.None;
        }

        /// <summary>풀과 숲의 소품. 숲이 짙을수록 많다.</summary>
        private static Prop PickInland(Island island, float x, float z, float roll, float pick)
        {
            float forest = island.forest != null ? island.forest.Forest(x, z) : 0f;
            float chance = Mathf.Lerp(0.03f, 0.34f, forest) * Mathf.Lerp(0.6f, 1.3f, Noise(x, z, 5f, island.salt + 74u));
            if (roll >= chance)
                return Prop.None;
            if (forest < 0.3f)
                return pick < 0.55f ? Prop.Twigs : pick < 0.85f ? Prop.Gravel : Prop.Leaves;
            return pick < 0.44f ? Prop.Leaves : pick < 0.74f ? Prop.Twigs : pick < 0.80f ? Prop.FrondA : pick < 0.86f ? Prop.FrondB
                : pick < 0.91f ? Prop.Mushroom : pick < 0.95f ? Prop.Log : pick < 0.97f ? Prop.Husk : Prop.Gravel;
        }

        /// <summary>바위벽과 떨어진 돌 바로 바깥에는 부서진 자갈을 깐다.</summary>
        private static Prop PickNearRock(Island island, float x, float z, float roll, float pick)
        {
            if (roll > 0.55f || island.forest == null)
                return Prop.None;
            const float Reach = 1.5f;
            bool near = island.forest.IsUnderBoulder(x + Reach, z) || island.forest.IsUnderBoulder(x - Reach, z)
                || island.forest.IsUnderBoulder(x, z + Reach) || island.forest.IsUnderBoulder(x, z - Reach);
            return near ? pick < 0.6f ? Prop.Gravel : Prop.PebbleBig : Prop.None;
        }
    }
}
