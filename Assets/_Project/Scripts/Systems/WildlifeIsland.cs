using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 하나의 야생 생물 배치. 섬 유형마다 사는 종류가 다르다(밀림엔 원숭이와 앵무, 산호섬엔 거북, 절벽엔 갈매기).
    ///
    ///  · 섬이 만들어질 때는 이 컴포넌트 하나와 바다악어(저장 대상인 위험 요소)만 만든다. 구경거리 생물은
    ///    플레이어가 다가올 때 만들고 멀어지면 끈다. 섬 50개 몫을 한꺼번에 만들지 않는다.
    ///  · 난수는 이 배치 전용 스트림(salt)만 쓴다. 기존 스포너의 배치·저장 키는 전혀 움직이지 않는다.
    ///  · 시작 섬에서는 눈을 뜨는 해변 앞에, 다른 섬에서는 지도로 내리는 가운데에 몇 무리를 먼저 둔다.
    ///  · 땅 높이와 물가는 모두 TerrainSampler로 잰다. 지형 모양이나 섬 반지름이 바뀌어도 고칠 것이 없다.
    /// </summary>
    public class WildlifeIsland : MonoBehaviour
    {
        /// <summary>다른 스트림(섬 0~, 상어 -100만, 레이아웃 -200만 등)과 겹치지 않는 대역.</summary>
        private const int SeedSalt = 7300000;
        private const int CrocodileSalt = 7400000;

        private const float WakeMargin = 220f;
        private const float SleepMargin = 280f;

        /// <summary>바다악어를 두지 않는, 섬 가운데 둘레의 거리(m).</summary>
        private const float ArrivalClearance = 25f;

        private IslandInstance island;
        private Vector3 center;
        private float radius;
        private int worldSeed;
        private int islandId;
        private bool starting;
        private IslandSize size;
        private IslandArchetype archetype;
        private float seaLevel;
        private Transform container;
        private float checkTimer;
        private IEnumerator<int> spawning;     // 아직 다 놓지 못한 배치. 한 프레임에 몇 마리씩만 나아간다

        /// <summary>종류별 마릿수(소형 섬 기준). 큰 섬은 SizeFactor만큼 늘어난다. 떼는 물고기 떼의 수다.</summary>
        private struct Census
        {
            public float monkeys, lizards, turtles, gulls, macaws, crocodiles;
            public float crabs, butterflies, schools;
        }

        private static Census CensusOf(IslandArchetype type)
        {
            switch (type)
            {
                case IslandArchetype.Jungle:
                    return new Census { monkeys = 12, lizards = 8, turtles = 2, gulls = 8, macaws = 10, crocodiles = 0.5f, crabs = 40, butterflies = 28, schools = 4 };
                case IslandArchetype.Tropical:
                    return new Census { monkeys = 10, lizards = 8, turtles = 3, gulls = 12, macaws = 8, crocodiles = 0.4f, crabs = 48, butterflies = 24, schools = 5 };
                case IslandArchetype.Marsh:
                    return new Census { monkeys = 8, lizards = 10, gulls = 9, macaws = 6, crocodiles = 1f, crabs = 40, butterflies = 28, schools = 4 };
                case IslandArchetype.Sandy:
                    return new Census { lizards = 6, turtles = 6, gulls = 16, macaws = 2, crabs = 64, butterflies = 8, schools = 6 };
                case IslandArchetype.Atoll:
                    return new Census { lizards = 5, turtles = 8, gulls = 18, crabs = 64, butterflies = 8, schools = 8 };
                case IslandArchetype.Volcanic:
                    return new Census { lizards = 9, turtles = 2, gulls = 14, crabs = 40, schools = 5 };
                case IslandArchetype.Cliff:
                    return new Census { lizards = 6, gulls = 24, crabs = 24, butterflies = 8, schools = 4 };
                default:
                    return new Census { lizards = 8, turtles = 3, gulls = 16, crabs = 48, butterflies = 8, schools = 5 };
            }
        }

        private static float SizeFactor(IslandSize size) => IslandSizeMetrics.SelectBySize(size, 1f, 1.6f, 2.4f, 3.4f);

        /// <summary>바다악어의 배율. 위험한 생물은 구경거리와 함께 늘리지 않는다.</summary>
        private static float DangerFactor(IslandSize size) => IslandSizeMetrics.SelectBySize(size, 1f, 1.3f, 1.6f, 2f);

        /// <summary>이 섬 유형에 사는 사냥감. 같은 자리의 개체는 언제나 같은 종류다(난수를 쓰지 않는다).</summary>
        public static WildlifeModel PreyFor(IslandArchetype type, int islandId, int index)
        {
            int pick = Mathf.Abs(islandId * 7 + index) % 3;
            switch (type)
            {
                case IslandArchetype.Rocky:
                case IslandArchetype.Volcanic:
                case IslandArchetype.Cliff:
                    return pick == 2 ? WildlifeModel.Boar : WildlifeModel.Goat;
                case IslandArchetype.Jungle:
                case IslandArchetype.Marsh:
                    return pick == 2 ? WildlifeModel.Deer : WildlifeModel.Boar;
                default:
                    return pick == 2 ? WildlifeModel.Boar : WildlifeModel.Deer;
            }
        }

        /// <summary>WorldMapManager.SpawnIslandContent가 섬마다 한 번 부른다.</summary>
        public static void Populate(IslandInstance island, Transform parent, int worldSeed, HazardSpawner hazards)
        {
            if (island == null)
                return;
            var go = new GameObject("Wildlife_" + island.islandId);
            go.transform.SetParent(parent, false);
            var wildlife = go.AddComponent<WildlifeIsland>();
            wildlife.island = island;
            wildlife.center = island.mapPosition;
            wildlife.radius = IslandSizeMetrics.GetTerrainRadius(island.size);
            wildlife.worldSeed = worldSeed;
            wildlife.islandId = island.islandId;
            wildlife.starting = island.isStartingIsland;
            wildlife.size = island.size;
            wildlife.archetype = island.GetArchetype(worldSeed);
            wildlife.seaLevel = SpawnLandPlacement.ResolveSeaLevel();
            wildlife.SpawnCrocodiles(parent, hazards);
        }

        /// <summary>
        /// 바다악어. 저장되는 위험 요소라 섬과 함께 바로 만든다. 시작 섬과 소형 섬에는 없다.
        /// </summary>
        private void SpawnCrocodiles(Transform parent, HazardSpawner hazards)
        {
            if (hazards == null || starting || size == IslandSize.Small || !WildlifeVisual.IsReady(WildlifeModel.Crocodile))
                return;

            System.Random rng = SeededRandomExtensions.CreateForSalt(worldSeed, CrocodileSalt + islandId);
            int count = RollCount(rng, CensusOf(archetype).crocodiles, DangerFactor(size));
            for (int i = 0; i < count; i++)
            {
                if (!FindCrocodileShore(rng, out Vector3 point))
                    continue;
                HazardSource crocodile = hazards.SpawnHazardAtPosition(HazardType.Crocodile, point, parent, rng, islandId, i);
                Vector3 seaward = point - center;
                crocodile.transform.rotation = Quaternion.Euler(0f, Mathf.Atan2(seaward.x, seaward.z) * Mathf.Rad2Deg + rng.NextFloat(-60f, 60f), 0f);
                CrocodileBrain.Attach(crocodile.gameObject, worldSeed * 31 + islandId * 101 + i);
            }
        }

        private static int RollCount(System.Random rng, float expected, float factor)
        {
            float value = expected * factor;
            int whole = Mathf.FloorToInt(value);
            return whole + (rng.NextDouble() < value - whole ? 1 : 0);
        }

        private void Update()
        {
            // 섬 하나의 생물을 한 프레임에 다 놓으면 섬에 다가갈 때 멈칫한다. 나눠서 놓는다.
            if (spawning != null && !spawning.MoveNext())
                spawning = null;

            checkTimer -= Time.deltaTime;
            if (checkTimer > 0f)
                return;
            checkTimer = 0.7f;

            Transform player = GroundWalker.FindPlayer();
            if (player == null)
                return;
            Vector3 offset = player.position - center;
            float distance = new Vector2(offset.x, offset.z).magnitude;
            if (distance < radius + WakeMargin)
            {
                if (container == null)
                {
                    container = new GameObject("Animals").transform;
                    container.SetParent(transform, false);
                    spawning = SpawnAll();
                }
                else if (!container.gameObject.activeSelf)
                    container.gameObject.SetActive(true);
            }
            else if (distance > radius + SleepMargin && container != null && container.gameObject.activeSelf)
                container.gameObject.SetActive(false);
        }

        /// <summary>
        /// 섬의 생물을 모두 놓는다. 한 무리를 놓을 때마다 쉬었다 가며, 난수 순서는 그와 상관없이 늘 같다.
        /// 도착하는 자리 둘레를 가장 먼저 채워, 섬에 내리자마자 무언가 보이게 한다.
        /// </summary>
        private IEnumerator<int> SpawnAll()
        {
            System.Random rng = SeededRandomExtensions.CreateForSalt(worldSeed, SeedSalt + islandId);
            Census census = CensusOf(archetype);
            float factor = SizeFactor(size);
            int monkeys = RollCount(rng, census.monkeys, factor);
            int lizards = RollCount(rng, census.lizards, factor);
            int turtles = RollCount(rng, census.turtles, factor);
            int gulls = RollCount(rng, census.gulls, factor);
            int macaws = RollCount(rng, census.macaws, factor);
            WildlifeCritters critters = WildlifeCritters.Create(container, rng.Next(), seaLevel);

            // 1. 도착하는 자리에서 보이는 무리. 시작 섬은 눈을 뜨는 해변 앞, 다른 섬은 지도로 내리는 가운데다.
            Vector3 arrival = center;
            bool beachStart = starting && StartSpot.TryGet(out arrival);
            float facing = beachStart ? StartSpot.Yaw : rng.NextFloat(0f, 360f);
            if (monkeys > 0 && Near(rng, arrival, facing + 32f, 15f, 24f, out Vector3 spot))
                SpawnHerd(rng, WildlifeModel.Monkey, spot, Take(ref monkeys, 3), 3.5f);
            yield return 0;
            for (int i = 0; i < 2 && lizards > 0; i++)
            {
                if (Near(rng, arrival, facing + (i == 0 ? -38f : 70f), 8f, 14f, out spot))
                    SpawnHerd(rng, WildlifeModel.Lizard, spot, Take(ref lizards, 1), 0f);
            }
            if (Near(rng, arrival, facing - 22f, 12f, 20f, out spot))
            {
                critters.AddButterflies(spot, census.butterflies > 0f ? 5 : 0);
                for (int i = Take(ref macaws, 2); i > 0; i--)
                    WildlifeBird.Spawn(container, false, spot, rng.Next());
            }
            yield return 0;
            if (beachStart)
            {
                // 시작 해변의 물가. 바라보는 쪽의 왼쪽 해변에 갈매기가 모이고 거북과 게가 있다.
                float bearing = Mathf.Atan2(arrival.x - center.x, arrival.z - center.z) * Mathf.Rad2Deg;
                if (FindShore(bearing + 14f, 0.9f, out spot))
                {
                    for (int i = Take(ref gulls, 4); i > 0; i--)
                        WildlifeBird.Spawn(container, true, spot, rng.Next());
                    SpawnHerd(rng, WildlifeModel.Turtle, spot, Take(ref turtles, 1), 3f);
                    critters.AddCrabs(spot, 8, 6f);
                }
                if (FindShore(bearing, 0.6f, out spot))
                    critters.AddCrabs(spot, 8, 6f);
                if (FindWater(bearing, out spot))
                    critters.AddFish(spot, 14);
            }
            yield return 0;

            // 2. 섬 전체. 방위를 고르게 나눠 돌아가며 놓아, 어느 쪽으로 걸어도 만나게 한다.
            float turn = rng.NextFloat(0f, 360f);
            while (monkeys > 0)
            {
                int troop = Take(ref monkeys, rng.Next(3, 6));
                if (FindLand(rng, turn += 137.5f, 0.2f, 0.75f, 0.6f, out spot))
                    SpawnHerd(rng, WildlifeModel.Monkey, spot, troop, 6f);
                yield return 0;
            }
            while (lizards > 0)
            {
                int pair = Take(ref lizards, 2);
                if (FindLand(rng, turn += 137.5f, 0.3f, 0.9f, 0.3f, out spot))
                    SpawnHerd(rng, WildlifeModel.Lizard, spot, pair, 5f);
                yield return 0;
            }
            while (turtles > 0)
            {
                int pair = Take(ref turtles, 2);
                if (FindShore(turn += 137.5f, 0.5f, out spot))
                    SpawnHerd(rng, WildlifeModel.Turtle, spot, pair, 4f);
                yield return 0;
            }
            // 갈매기는 해변마다 너덧 마리씩 모이고, 앵무는 숲 곳곳에서 서너 마리씩 다닌다.
            while (gulls > 0)
            {
                int flock = Take(ref gulls, rng.Next(3, 6));
                if (!FindShore(turn += 137.5f, 1f, out spot))
                    spot = center;
                for (int i = 0; i < flock; i++)
                    WildlifeBird.Spawn(container, true, spot, rng.Next());
                yield return 0;
            }
            while (macaws > 0)
            {
                int flock = Take(ref macaws, rng.Next(2, 5));
                if (!FindLand(rng, turn += 137.5f, 0.1f, 0.7f, 0.8f, out spot))
                    spot = center;
                for (int i = 0; i < flock; i++)
                    WildlifeBird.Spawn(container, false, spot, rng.Next());
                yield return 0;
            }

            // 3. 작은 생물(WildlifeCritters).
            for (int i = RollCount(rng, census.crabs / 8f, factor); i > 0; i--)
            {
                if (FindShore(turn += 137.5f, 0.6f, out spot))
                    critters.AddCrabs(spot, 8, 6f);
                yield return 0;
            }
            for (int i = RollCount(rng, census.butterflies / 4f, factor); i > 0; i--)
            {
                if (FindLand(rng, turn += 137.5f, 0.1f, 0.75f, 0.8f, out spot))
                    critters.AddButterflies(spot, 4);
                yield return 0;
            }
            for (int i = RollCount(rng, census.schools, factor); i > 0; i--)
            {
                if (FindWater(turn += 137.5f, out spot))
                    critters.AddFish(spot, rng.Next(10, 18));
                yield return 0;
            }
        }

        /// <summary>남은 수에서 최대 wanted만큼 덜어 낸다.</summary>
        private static int Take(ref int left, int wanted)
        {
            int taken = Mathf.Min(left, wanted);
            left -= taken;
            return taken;
        }

        /// <summary>한 자리 둘레에 같은 짐승을 흩는다. 걸을 수 없는 자리에 걸린 개체는 한가운데 가까이로 당긴다.</summary>
        private void SpawnHerd(System.Random rng, WildlifeModel model, Vector3 spot, int count, float spread)
        {
            float low = model == WildlifeModel.Turtle ? 0.75f : 0.7f;
            float high = model == WildlifeModel.Lizard ? 1.25f : 1.1f;
            for (int i = 0; i < count; i++)
            {
                float a = rng.NextFloat(0f, 6.2832f);
                float r = i == 0 ? 0f : spread * rng.NextFloat(0.35f, 1f);
                float yaw = rng.NextFloat(0f, 360f);
                float scale = rng.NextFloat(low, high);
                int seed = rng.Next();
                for (int pull = 0; pull < 3; pull++, r *= 0.5f)
                {
                    Vector3 at = spot + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                    Vector3 point = spot;
                    if (r > 0.01f && !(model == WildlifeModel.Turtle ? Beach(at, out point) : Land(at, 0.3f, out point)))
                        continue;
                    WildlifeAgent.Spawn(container, model, point, yaw, scale, seed);
                    break;
                }
            }
        }

        /// <summary>도착한 자리에서 bearing 방위로 near~far 떨어진 땅을 고른다. 옆으로 조금씩 넓혀 가며 찾는다.</summary>
        private bool Near(System.Random rng, Vector3 from, float bearing, float near, float far, out Vector3 point)
        {
            for (int attempt = 0; attempt < 14; attempt++)
            {
                float side = rng.NextFloat(-6f, 6f) * (1f + attempt);
                Vector3 at = from + Quaternion.Euler(0f, bearing + side, 0f) * Vector3.forward * rng.NextFloat(near, far);
                if (Land(at, 0.35f, out point))
                    return true;
            }
            point = from;
            return false;
        }

        /// <summary>물 밖의 땅을 고른다. bearing 방위에서 섬 반지름에 대한 비율 min~max 사이를 보고, 없으면 둘레로 넓힌다.</summary>
        private bool FindLand(System.Random rng, float bearing, float min, float max, float height, out Vector3 point)
        {
            for (int attempt = 0; attempt < 14; attempt++)
            {
                float side = rng.NextFloat(-12f, 12f) * (1f + attempt);
                // 넓이에 고르게 퍼지도록 거리의 제곱을 고르게 뽑는다.
                float r = radius * Mathf.Sqrt(rng.NextFloat(min * min, max * max));
                if (Land(center + Quaternion.Euler(0f, bearing + side, 0f) * Vector3.forward * r, height, out point))
                    return true;
            }
            point = center;
            return false;
        }

        /// <summary>그 자리가 물 밖이고 걸어서 닿는 완만한 땅이면 true.</summary>
        private bool Land(Vector3 at, float height, out Vector3 point)
        {
            at.y = 0f;
            point = SpawnLandPlacement.SnapToGroundWithHit(at, out bool hit);
            if (!hit || point.y < seaLevel + height || !SpawnLandPlacement.IsGoodSpot(point, hit, seaLevel, true))
                return false;
            if (starting && StartSpot.IsCrashPath(point.x, point.z))
                return false;       // 비행기가 미끄러져 멈추는 자리에는 두지 않는다
            Vector3 side = SpawnLandPlacement.SnapToGroundWithHit(at + Vector3.right, out bool hitSide);
            Vector3 front = SpawnLandPlacement.SnapToGroundWithHit(at + Vector3.forward, out bool hitFront);
            return hitSide && hitFront && Mathf.Abs(side.y - point.y) < 0.8f && Mathf.Abs(front.y - point.y) < 0.8f;
        }

        /// <summary>거북이 있을 만한 물가인가.</summary>
        private bool Beach(Vector3 at, out Vector3 point)
        {
            at.y = 0f;
            point = SpawnLandPlacement.SnapToGroundWithHit(at, out bool hit);
            return hit && point.y > seaLevel + 0.12f && point.y < seaLevel + 1.6f;
        }

        /// <summary>한 방위의 얕은 바다에서 물고기 떼의 자리를 찾는다. 바닥에 닿지 않게 조금 더 바깥으로 옮긴다.</summary>
        private bool FindWater(float bearing, out Vector3 point)
        {
            Vector3 direction = Quaternion.Euler(0f, bearing, 0f) * Vector3.forward;
            point = center;
            if (island == null || !SpawnLandPlacement.TryPlaceAtShore(island, new Vector2(direction.x, direction.z), 1f, seaLevel, true, out point))
                return false;
            Vector3 outward = point - center;
            outward.y = 0f;
            point += outward.normalized * 2.5f;
            return true;
        }

        /// <summary>한 방위에서 가까운 실제 해변을 찾는다. 절벽 해안이면 옆 방위의 해변으로 옮겨 간다(ShorePlacement).</summary>
        private bool FindShore(float bearing, float spread, out Vector3 point)
        {
            Vector3 direction = Quaternion.Euler(0f, bearing, 0f) * Vector3.forward;
            var offset = new Vector2(direction.x, direction.z) * (0.8f + 0.2f * spread);
            point = center;
            return island != null && SpawnLandPlacement.TryPlaceAtShore(island, offset, 1f, seaLevel, false, out point);
        }

        /// <summary>
        /// 바다악어 자리. 지도로 도착하는 섬 가운데에서 25m 넘게 떨어진 해변을 고르고, 없으면 가장 먼 해변에 둔다.
        /// </summary>
        private bool FindCrocodileShore(System.Random rng, out Vector3 point)
        {
            float best = -1f;
            point = center;
            for (int attempt = 0; attempt < 6 && best < ArrivalClearance; attempt++)
            {
                if (!FindShore(rng.NextFloat(0f, 360f), 0.4f, out Vector3 candidate))
                    continue;
                float distance = new Vector2(candidate.x - center.x, candidate.z - center.z).magnitude;
                if (distance <= best)
                    continue;
                best = distance;
                point = candidate;
            }
            return best >= 0f;
        }
    }
}
