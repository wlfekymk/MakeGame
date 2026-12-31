using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 번호에서 지형(IslandTerrainShape)을 정해 준다. 지형, 지도 윤곽, 동굴 자리가 모두 여기서 같은 모양을 받는다.
    ///
    /// 모양은 섬 유형(아키타입)을 따른다. 가까운 섬이 같은 유형이면 다음 후보를 골라, 바다에서 보이는
    /// 두 섬의 윤곽이 겹치지 않게 한다. (월드 시드, 섬 번호)만 쓰므로 같은 월드는 늘 같은 지형이다.
    /// </summary>
    public static class IslandTerrainForms
    {
        private static readonly Dictionary<int, IslandTerrainShape> shapes = new Dictionary<int, IslandTerrainShape>();
        private static readonly Dictionary<int, float[]> masks = new Dictionary<int, float[]>();
        private static readonly Dictionary<int, Vector3> centers = new Dictionary<int, Vector3>();
        private static IslandTerrainShape.Form[] forms;
        private static int cachedSeed;
        private static bool hasSeed;

        /// <summary>플레이를 다시 시작할 때 지난 월드의 지형을 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            hasSeed = false;
            shapes.Clear();
            masks.Clear();
            centers.Clear();
        }

        /// <summary>섬 하나의 지형. 처음 부를 때 한 번 만들고 월드 시드가 바뀌면 새로 만든다.</summary>
        public static IslandTerrainShape Get(int worldSeed, int islandId, IslandSize size)
        {
            UseSeed(worldSeed);
            if (shapes.TryGetValue(islandId, out var shape))
                return shape;

            shape = Maker(worldSeed, islandId, size)();
            shapes[islandId] = shape;
            return shape;
        }

        /// <summary>
        /// 섬 하나의 지형을 만드는 함수. 표를 읽는 일은 여기서 끝내므로 돌려받은 함수는 다른 스레드에서 불러도 된다.
        /// 이미 만든 섬이면 그 지형을 그대로 돌려준다. 새로 만든 지형은 Adopt로 등록한다.
        /// </summary>
        public static System.Func<IslandTerrainShape> Maker(int worldSeed, int islandId, IslandSize size)
        {
            UseSeed(worldSeed);
            if (shapes.TryGetValue(islandId, out var known))
                return () => known;

            IslandArchetype archetype = IslandArchetypes.For(worldSeed, islandId, size);
            var profile = IslandArchetypes.Get(archetype);
            var form = islandId >= 0 && islandId < forms.Length ? forms[islandId] : Pick(worldSeed, islandId, size, null);
            float radius = IslandSizeMetrics.GetTerrainRadius(size);
            return () =>
            {
                var shape = new IslandTerrainShape(worldSeed, islandId, radius, form, profile.heightScaleMul, profile.terrainNoiseMul);
                IslandCaveSites.Place(shape, archetype, size);
                return shape;
            };
        }

        /// <summary>Maker로 만든 지형을 등록한다. 이 뒤로 좌표로 묻는 함수들이 이 지형을 본다.</summary>
        public static void Adopt(int islandId, IslandTerrainShape shape)
        {
            shapes[islandId] = shape;
        }

        /// <summary>지도에 그릴 해안 윤곽(0번 = +X축, 반시계 방향, 반지름에 대한 비율). 섬마다 한 번만 만든다.</summary>
        public static float[] GetCoastMask(int worldSeed, int islandId, IslandSize size)
        {
            UseSeed(worldSeed);
            if (!masks.TryGetValue(islandId, out var mask))
            {
                mask = Get(worldSeed, islandId, size).CoastMask(128);
                masks[islandId] = mask;
            }
            return mask;
        }

        // ── 월드 좌표로 묻기 (자원, 동물, 초목 배치) ──────────────────────────────

        /// <summary>섬이 놓인 자리를 기억한다. WorldMapManager가 섬을 만들 때 부른다.</summary>
        public static void Place(int islandId, Vector3 center)
        {
            centers[islandId] = center;
        }

        /// <summary>월드 좌표가 어느 섬 위인지 찾아 그 섬의 지형과 섬 기준 좌표를 돌려준다.</summary>
        private static bool TryLocate(Vector3 world, out IslandTerrainShape shape, out float x, out float z)
        {
            foreach (var pair in centers)
            {
                x = world.x - pair.Value.x;
                z = world.z - pair.Value.z;
                if (shapes.TryGetValue(pair.Key, out shape) && x * x + z * z <= shape.radius * shape.radius)
                    return true;
            }
            shape = null;
            x = z = 0f;
            return false;
        }

        /// <summary>절벽에 바위벽을 붙인 섬인가. 그런 섬에는 평지에 따로 서는 절벽 바위를 놓지 않는다.</summary>
        public static bool HasCrags(Vector3 world)
        {
            return TryLocate(world, out var shape, out _, out _) && shape.BoulderCount > 12;
        }

        /// <summary>
        /// 자원이나 동물을 놓아도 되는 땅인가(섬 가운데에서 걸어서 닿고 32도보다 완만하며, 지도 이동의 도착점 (2, 2) 둘레 3m가 아님).
        /// 이 지형이 아닌 곳이면 판단하지 않고 true를 돌려준다.
        /// </summary>
        public static bool IsWalkable(Vector3 world)
        {
            if (!TryLocate(world, out var shape, out float x, out float z))
                return true;
            bool arrival = (x - 2f) * (x - 2f) + (z - 2f) * (z - 2f) < 9f;
            return !arrival && shape.IsClearOfCave(x, z) && !shape.IsUnderBoulder(x, z) && shape.IsReachable(x, z) && shape.SlopeDegrees(x, z) <= 32f;
        }

        /// <summary>
        /// 큰 바위 속이거나 바위에서 margin(m) 안쪽인가. 바위는 원으로 적혀 있어 긴 바위의 양 끝이 원 밖으로 나오므로,
        /// 몸이 큰 것을 놓을 때는 둘레까지 본다.
        /// </summary>
        public static bool IsNearBoulder(Vector3 world, float margin)
        {
            if (!TryLocate(world, out var shape, out float x, out float z))
                return false;
            if (shape.IsUnderBoulder(x, z))
                return true;
            for (int i = 0; i < 8; i++)
            {
                float angle = i * Mathf.PI * 0.25f;
                if (shape.IsUnderBoulder(x + Mathf.Cos(angle) * margin, z + Mathf.Sin(angle) * margin))
                    return true;
            }
            return false;
        }

        /// <summary>초목이 뿌리내릴 만한 자리인가(경사 40도 이하, 동굴 입구와 구멍 밖). 이 지형이 아닌 곳이면 true다.</summary>
        public static bool IsGentle(Vector3 world)
        {
            return !TryLocate(world, out var shape, out float x, out float z)
                || (shape.IsClearOfCave(x, z) && !shape.IsUnderBoulder(x, z) && shape.SlopeDegrees(x, z) <= 40f);
        }

        /// <summary>월드 좌표가 놓인 섬의 지형. 이 지형이 아닌 곳이면 null이다.</summary>
        public static IslandTerrainShape At(Vector3 world)
        {
            return TryLocate(world, out var shape, out _, out _) ? shape : null;
        }

        /// <summary>
        /// 원하는 자리에서 가장 가까운 "놓아도 되는 뭍"을 찾는다. 섬 가운데 쪽으로 당겨 보고 안 되면 방위를 돌린다.
        /// 난수를 쓰지 않으므로 같은 자리는 늘 같은 답이다. y는 지형 높이다.
        /// </summary>
        public static bool TryNearbyGround(Vector3 world, float minHeight, out Vector3 spot)
        {
            spot = world;
            if (!TryLocate(world, out var shape, out float x, out float z))
                return false;

            float distance = Mathf.Sqrt(x * x + z * z), bearing = Mathf.Atan2(z, x);
            for (int turn = 0; turn < 9; turn++)
            {
                float angle = bearing + ((turn + 1) / 2) * (turn % 2 == 0 ? -0.35f : 0.35f);
                for (float pull = 1f; pull > 0.25f; pull -= 0.12f)
                {
                    float px = Mathf.Cos(angle) * distance * pull, pz = Mathf.Sin(angle) * distance * pull;
                    float height = shape.Height(px, pz);
                    if (height < minHeight || !shape.IsClearOfCave(px, pz) || shape.IsUnderBoulder(px, pz) || !shape.IsReachable(px, pz) || shape.SlopeDegrees(px, pz) > 32f)
                        continue;
                    spot = new Vector3(world.x - x + px, height, world.z - z + pz);
                    return true;
                }
            }
            return false;
        }

        /// <summary>월드 시드가 바뀌었으면 캐시를 비우고 섬별 모양을 다시 나눈다.</summary>
        private static void UseSeed(int worldSeed)
        {
            if (hasSeed && cachedSeed == worldSeed)
                return;

            shapes.Clear();
            masks.Clear();
            centers.Clear();
            cachedSeed = worldSeed;
            hasSeed = true;

            // 번호 순서로 하나씩 정하면서 이미 정한 가장 가까운 두 섬과 겹치지 않게 한다.
            var islands = MaldivesLayout.Islands;
            forms = new IslandTerrainShape.Form[islands.Length];
            var taken = new List<IslandTerrainShape.Form>(2);
            for (int i = 0; i < islands.Length; i++)
            {
                taken.Clear();
                int first = -1, second = -1;
                float firstDistance = float.MaxValue, secondDistance = float.MaxValue;
                for (int j = 0; j < i; j++)
                {
                    float dx = islands[i].posX - islands[j].posX, dz = islands[i].posZ - islands[j].posZ;
                    float distance = dx * dx + dz * dz;
                    if (distance < firstDistance)
                    {
                        second = first; secondDistance = firstDistance;
                        first = j; firstDistance = distance;
                    }
                    else if (distance < secondDistance)
                    {
                        second = j; secondDistance = distance;
                    }
                }
                if (first >= 0) taken.Add(forms[first]);
                if (second >= 0) taken.Add(forms[second]);
                forms[i] = Pick(worldSeed, i, islands[i].size, taken);
            }
        }

        /// <summary>섬 유형에 맞는 모양 후보 가운데 이웃이 쓰지 않은 첫 번째를 고른다.</summary>
        private static IslandTerrainShape.Form Pick(int worldSeed, int islandId, IslandSize size,
            List<IslandTerrainShape.Form> taken)
        {
            if (islandId <= 0)
                return IslandTerrainShape.Form.Start;

            IslandTerrainShape.Form[] wanted = Candidates(IslandArchetypes.For(worldSeed, islandId, size));
            for (int i = 0; i < wanted.Length; i++)
            {
                if (taken == null || !taken.Contains(wanted[i]))
                    return wanted[i];
            }
            return wanted[0];
        }

        /// <summary>섬 유형별 모양 후보. 앞쪽이 가장 어울리는 모양이다(gameplay/TERRAIN.md 2절).</summary>
        private static IslandTerrainShape.Form[] Candidates(IslandArchetype archetype)
        {
            switch (archetype)
            {
                case IslandArchetype.Rocky:
                    return new[] { IslandTerrainShape.Form.TwinInlet, IslandTerrainShape.Form.Mesa, IslandTerrainShape.Form.Spine };
                case IslandArchetype.Sandy:
                    return new[] { IslandTerrainShape.Form.Hills, IslandTerrainShape.Form.Crescent, IslandTerrainShape.Form.Atoll };
                case IslandArchetype.Jungle:
                    return new[] { IslandTerrainShape.Form.Spine, IslandTerrainShape.Form.TwinInlet, IslandTerrainShape.Form.Peak };
                case IslandArchetype.Volcanic:
                    return new[] { IslandTerrainShape.Form.Peak, IslandTerrainShape.Form.TwinInlet, IslandTerrainShape.Form.Crescent };
                case IslandArchetype.Atoll:
                    return new[] { IslandTerrainShape.Form.Atoll };
                case IslandArchetype.Marsh:
                    return new[] { IslandTerrainShape.Form.Hills, IslandTerrainShape.Form.TwinInlet };
                case IslandArchetype.Cliff:
                    return new[] { IslandTerrainShape.Form.Mesa, IslandTerrainShape.Form.Spine, IslandTerrainShape.Form.Peak };
                default:
                    return new[] { IslandTerrainShape.Form.Crescent, IslandTerrainShape.Form.Peak, IslandTerrainShape.Form.Hills };
            }
        }
    }
}
