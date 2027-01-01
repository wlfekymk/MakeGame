using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 유형별 특산 자원. 흑요석은 화산암, 송진은 정글, 소금은 산호와 백사장, 야생 약초는 습지에서만 나고
    /// 대리석은 바위와 절벽 섬이면 작은 섬에서도 난다. 특산이 없어도 모든 엔딩에 갈 수 있다(더 나은 길일 뿐이다).
    /// 수치와 쓰임의 근거는 Docs/Design_Specialties.md.
    /// </summary>
    public partial class IslandResourceSpawner
    {
        internal const string ObsidianItemName = "흑요석";
        internal const string ResinItemName = "송진";
        internal const string SaltItemName = "소금";
        internal const string HerbItemName = "약초";

        /// <summary>모든 섬에 나지만 밤에만 딸 수 있는 버섯.</summary>
        internal const string MoonMushroomItemName = "달빛버섯";

        /// <summary>달빛버섯 배치 전용 난수의 시드 간격.</summary>
        private const int MoonMushroomSeedSalt = -5000000;

        /// <summary>특산 배치 전용 난수의 시드 간격. 섬 번호를 빼서 쓰며 다른 예약 값과 겹치지 않는다.</summary>
        private const int SpecialtySeedSalt = -4000000;

        /// <summary>약초 포기의 키(m). 모델의 키가 1이라 배율이 곧 키다.</summary>
        private const float WildHerbHeight = 0.55f;

        /// <summary>섬 유형의 특산 자원 이름. 특산이 없으면 null이다. 지도 안내와 배치가 함께 쓴다.</summary>
        public static string GetSpecialtyName(IslandArchetype archetype)
        {
            switch (archetype)
            {
                case IslandArchetype.Volcanic: return ObsidianItemName;
                case IslandArchetype.Jungle: return ResinItemName;
                case IslandArchetype.Atoll:
                case IslandArchetype.Sandy: return SaltItemName;
                case IslandArchetype.Marsh: return HerbItemName;
                case IslandArchetype.Rocky:
                case IslandArchetype.Cliff: return MarbleOreItemName;
                default: return null;
            }
        }

        /// <summary>섬 규모(0~3)별 특산 자리 수. 귀한 것일수록 적다.</summary>
        internal static int GetSpecialtyCount(string itemName, IslandSize size)
        {
            int rank = (int)size;
            switch (itemName)
            {
                case ObsidianItemName: return 3 + rank;
                case ResinItemName: return 4 + rank;
                case SaltItemName: return 3 + rank;
                case HerbItemName: return 5 + rank;
                case MarbleOreItemName: return 2 + rank;
                default: return 0;
            }
        }

        /// <summary>
        /// 섬 유형에 맞는 특산을 놓는다. 다른 자원이 모두 놓인 뒤에 부르고 난수도 따로 써서
        /// 기존 자원의 자리는 바뀌지 않는다.
        /// </summary>
        private void SpawnSpecialtyNodes(IslandInstance island, Transform parent, int worldSeed,
            List<ResourceNode> spawned, ref int spawnOrder, Dictionary<string, int> perTypeCounts)
        {
            string itemName = GetSpecialtyName(island.GetArchetype(worldSeed));
            if (itemName == null)
                return;

            var registry = ItemDataRegistry.LoadFromResources();
            ItemData item = FindRegistryItemByName(registry, itemName);
            if (item == null)
                return;

            bool mined = itemName == ObsidianItemName || itemName == MarbleOreItemName;
            ItemData tool = mined ? FindRegistryItemByName(registry, OreRequiredToolName) : null;
            var entry = new ResourceEntry { yieldItem = item, requiresTool = tool != null, requiredTool = tool };

            System.Random rng = SeededRandomExtensions.CreateForSalt(worldSeed, SpecialtySeedSalt - island.islandId);
            float radius = GetScatterRadius(island.size);
            float seaLevel = SpawnLandPlacement.ResolveSeaLevel();
            int count = GetSpecialtyCount(itemName, island.size);

            for (int i = 0; i < count; i++)
            {
                Vector3 position = PickScatterPosition(island, radius, rng, true, seaLevel, itemName);
                ResourceNode node = SpawnSingleNode(entry, position, parent, rng, island.islandId, spawnOrder, perTypeCounts);
                node.handPicked = !mined;
                spawned.Add(node);
                spawnOrder++;
            }
        }

        /// <summary>밤에만 피는 달빛버섯을 놓는다. 시작 섬에도 나고, 한 자리에서 두 번 딴다.</summary>
        private void SpawnMoonMushrooms(IslandInstance island, Transform parent, int worldSeed,
            List<ResourceNode> spawned, ref int spawnOrder, Dictionary<string, int> perTypeCounts)
        {
            ItemData item = FindRegistryItemByName(ItemDataRegistry.LoadFromResources(), MoonMushroomItemName);
            if (item == null)
                return;

            var entry = new ResourceEntry { yieldItem = item };
            System.Random rng = SeededRandomExtensions.CreateForSalt(worldSeed, MoonMushroomSeedSalt - island.islandId);
            float radius = GetScatterRadius(island.size);
            float seaLevel = SpawnLandPlacement.ResolveSeaLevel();

            for (int i = 0; i < 2 + (int)island.size; i++)
            {
                Vector3 position = PickScatterPosition(island, radius, rng, true, seaLevel, MoonMushroomItemName);
                ResourceNode node = SpawnSingleNode(entry, position, parent, rng, island.islandId, spawnOrder, perTypeCounts);
                node.handPicked = true;
                node.nightOnly = true;
                node.maxHarvestCount = 2;
                node.remainingHarvestCount = 2;
                spawned.Add(node);
                spawnOrder++;
            }
        }

        /// <summary>
        /// 야생 약초에 밭의 약초 모델을 붙인다. 판정은 트리거로 바꿔 풀숲 사이로 지나갈 수 있게 한다.
        /// 다 캐면 꽃이 사라지고 다시 자라면 핀다. 모델을 못 찾으면 색 있는 루트 도형이 그대로 보인다.
        /// </summary>
        private static void AddWildHerb(GameObject go, string itemName, Vector3 parentScale)
        {
            if (itemName != HerbItemName)
                return;

            if (go.TryGetComponent(out Collider solid))
                solid.isTrigger = true;

            var scale = new Vector3(WildHerbHeight * 1.25f / parentScale.x, WildHerbHeight / parentScale.y,
                WildHerbHeight * 1.25f / parentScale.z);
            var bottom = new Vector3(0f, -0.5f, 0f);
            if (StationModels.Attach(go.transform, "crop_herb", bottom, Quaternion.identity, scale) == null)
                return;

            if (go.TryGetComponent(out MeshRenderer root))
                root.enabled = false;

            GameObject flowers = StationModels.Attach(go.transform, "crop_herb_fruit", bottom, Quaternion.identity, scale);
            if (flowers != null)
                go.AddComponent<ResourceNode>().ripeVisuals = new[] { flowers };
        }
    }
}
