using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 따 먹는 열매(바나나 나무, 딸기, 산딸기, 블루베리)와 들고구마의 배치와 모양.
    ///
    /// 석재·대리석 원석(SpawnQuarryOreNodes)과 같은 "맨 끝에 덧붙이기"다. 다른 자원이 모두 놓인 뒤에
    /// 난수를 쓰므로 기존 자원의 자리와 모양은 바뀌지 않는다. 모델은 Tools/blender/units/fruit_plants.py가
    /// 만든다. 잎과 열매가 다른 모델이라, 다 따면 열매만 숨기고 다시 열리면 켠다(ResourceNode.ripeVisuals).
    /// </summary>
    public partial class IslandResourceSpawner
    {
        /// <summary>열매가 다시 열리기까지의 시간(초). 4일. 다른 채집물(60초)과 같으면 사냥, 낚시, 요리가 필요 없어진다.</summary>
        private const float FruitRespawnSeconds = 2400f;

        /// <summary>한 그루(포기)에서 한 번에 따는 개수.</summary>
        private const int FruitYield = 3;

        /// <summary>열매 식물이 서는 해수면 위 최소 높이(m). 모래사장보다 안쪽 풀밭에 난다.</summary>
        private const float FruitMinHeightAboveSea = 2f;

        /// <summary>풀밭 자리를 찾으려고 자리를 다시 뽑는 횟수. 끝까지 못 찾으면 마지막 뭍 자리에 둔다.</summary>
        private const int FruitSpotAttempts = 8;

        private const string BananaItemName = "바나나";

        /// <summary>풀밭에 저절로 난 고구마. 밭에 심을 첫 모종을 여기서 얻으므로 어느 섬에나 있다.</summary>
        private const string SweetPotatoItemName = "고구마";

        /// <summary>들고구마 한 자리에서 캐는 개수와 다시 자라는 시간(8일). 계속 먹으려면 밭에서 길러야 한다.</summary>
        private const int WildSweetPotatoYield = 2;
        private const float WildSweetPotatoRespawnSeconds = 4800f;

        /// <summary>딸기류. 섬마다 섬 번호부터 차례로 돌려 심어 섬을 옮기면 다른 종류를 만난다.</summary>
        private static readonly string[] BerryItemNames = { "딸기", "산딸기", "블루베리" };

        /// <summary>열매 식물 한 종의 모양 표.</summary>
        private sealed class FruitPlant
        {
            /// <summary>Resources/Models의 모델 이름. 뒤에 _lod1, _ripe가 붙은 짝이 있다.</summary>
            public string model;
            /// <summary>모델 원래 높이(m).</summary>
            public float modelHeight;
            /// <summary>모델에 곱하는 기본 배율.</summary>
            public float fit;
            /// <summary>보이지 않는 루트의 도형과 크기. 채집 판정이 된다.</summary>
            public PrimitiveType root;
            public Vector3 rootScale;
            /// <summary>채집 입자 색.</summary>
            public Color color;
            /// <summary>익은 열매의 그림(Resources/Textures).</summary>
            public string texture = "fruits";
        }

        private static readonly Dictionary<string, FruitPlant> FruitPlants = new Dictionary<string, FruitPlant>
        {
            { BananaItemName, new FruitPlant { model = "fruit_banana", modelHeight = 3.53f, fit = 1f,
                root = PrimitiveType.Cylinder, rootScale = new Vector3(0.44f, 1.10f, 0.44f), color = new Color(0.93f, 0.78f, 0.22f) } },
            { "딸기", new FruitPlant { model = "fruit_strawberry", modelHeight = 0.28f, fit = 1f,
                root = PrimitiveType.Sphere, rootScale = new Vector3(1.10f, 0.30f, 1.10f), color = new Color(0.80f, 0.12f, 0.12f) } },
            { "산딸기", new FruitPlant { model = "fruit_raspberry", modelHeight = 1.35f, fit = 0.82f,
                root = PrimitiveType.Sphere, rootScale = new Vector3(1.10f, 1.00f, 1.10f), color = new Color(0.68f, 0.10f, 0.22f) } },
            { "블루베리", new FruitPlant { model = "fruit_blueberry", modelHeight = 1.03f, fit = 0.90f,
                root = PrimitiveType.Sphere, rootScale = new Vector3(0.95f, 0.85f, 0.95f), color = new Color(0.27f, 0.33f, 0.60f) } },
            { SweetPotatoItemName, new FruitPlant { model = "fruit_sweetpotato", modelHeight = 0.24f, fit = 1f,
                root = PrimitiveType.Sphere, rootScale = new Vector3(1.10f, 0.30f, 1.10f), color = new Color(0.55f, 0.23f, 0.26f), texture = "crops" } },
        };

        /// <summary>열매 재질(그림 이름별). 다시 만들지 않게 들고 있다.</summary>
        private static readonly Dictionary<string, Material> fruitMaterials = new Dictionary<string, Material>();

        /// <summary>도메인 리로드를 끈 플레이 모드에서 이전 실행의 재질이 남지 않게 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetFruitCache()
        {
            fruitMaterials.Clear();
        }

        /// <summary>바나나 헛줄기 그림. 잎 재질은 빛이 비쳐 줄기가 노랗게 빛나므로 따로 쓴다.</summary>
        private const string BananaBarkTexture = "banana_bark";

        /// <summary>그림 이름에 맞는 열매(와 바나나 줄기) 재질.</summary>
        private static Material GetFruitMaterial(string texture)
        {
            if (!fruitMaterials.TryGetValue(texture, out Material material) || material == null)
            {
                material = BuildPieceVisualBuilder.CreateSurfaceMaterial(Color.white, texture, Vector2.one, 0f,
                    texture == BananaBarkTexture ? 0.22f : 0.38f);
                fruitMaterials[texture] = material;
            }
            return material;
        }

        /// <summary>나무와 낮은 덤불의 잎 재질.</summary>
        private static Material GetFruitLeafMaterial(bool tree)
        {
            return tree
                ? FoliageAtlas.Get("fruit_tree", new Color(1.10f, 1.10f, 0.94f), 2.6f, 0.06f, 0.85f)
                : FoliageAtlas.Get("fruit_bush", new Color(1.10f, 1.12f, 0.95f), 1.3f, 0.02f, 0.70f, 0f, 0.25f);
        }

        /// <summary>
        /// 낮은 열매 식물의 모델을 밭에 세운다(FarmPlot). 숲에 난 것과 같은 모델과 재질을 쓰고 콜라이더는 없다.
        /// 모델이나 잎 재질을 못 찾으면 아무것도 만들지 않고 false다.
        /// </summary>
        internal static bool AttachFruitPlant(Transform parent, string model, Vector3 position, float yaw, float scale, bool ripe)
        {
            Material leaves = GetFruitLeafMaterial(false);
            if (leaves == null || !ResourceVisualLibrary.TryLoadTwoPartModel("Models/" + model, out Mesh plantMesh, out _))
                return false;

            Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
            StationModels.AttachMesh(parent, model, plantMesh, new[] { leaves }, position, turn, Vector3.one * scale);
            if (!ripe || !ResourceVisualLibrary.TryLoadTwoPartModel("Models/" + model + "_ripe", out Mesh fruitMesh, out _))
                return true;

            string texture = "fruits";
            foreach (FruitPlant plant in FruitPlants.Values)
            {
                if (plant.model == model)
                    texture = plant.texture;
            }
            StationModels.AttachMesh(parent, model + "_ripe", fruitMesh, new[] { GetFruitMaterial(texture) }, position, turn, Vector3.one * scale);
            return true;
        }

        /// <summary>섬 규모별 들고구마 자리 수.</summary>
        private static int GetWildSweetPotatoCount(IslandSize size)
        {
            return size >= IslandSize.Large ? 3 : 2;
        }

        /// <summary>섬 규모별 바나나 나무와 딸기류 덤불 수. 계산 근거는 Docs/Design_Fruits.md.</summary>
        private static void GetFruitCounts(IslandSize size, out int bananas, out int berries)
        {
            switch (size)
            {
                case IslandSize.Small: bananas = 1; berries = 2; break;
                case IslandSize.Medium: bananas = 2; berries = 2; break;
                case IslandSize.Large: bananas = 2; berries = 3; break;
                default: bananas = 2; berries = 4; break; // 특대
            }
        }

        /// <summary>
        /// 이 섬에 바나나 나무와 딸기류 덤불을 놓는다. 반드시 다른 자원이 모두 놓인 뒤에 부른다(위 클래스 주석).
        /// </summary>
        private void SpawnFruitNodes(IslandInstance island, Transform parent, System.Random rng,
            List<ResourceNode> spawned, ref int spawnOrder, Dictionary<string, int> perTypeCounts)
        {
            var registry = ItemDataRegistry.LoadFromResources();
            if (registry == null)
                return;

            GetFruitCounts(island.size, out int bananas, out int berries);
            int fruits = bananas + berries;
            float radius = GetScatterRadius(island.size);
            float seaLevel = SpawnLandPlacement.ResolveSeaLevel();

            for (int i = 0; i < fruits + GetWildSweetPotatoCount(island.size); i++)
            {
                bool sweetPotato = i >= fruits;
                string itemName = sweetPotato ? SweetPotatoItemName
                    : i < bananas ? BananaItemName
                    : BerryItemNames[(Mathf.Abs(island.islandId) + i - bananas) % BerryItemNames.Length];
                ItemData item = FindRegistryItemByName(registry, itemName);
                if (item == null || FindEntryByItemName(itemName) != null)
                    continue; // 에셋이 없거나, 씬이 이 종을 정식으로 갖게 됐다(이중 배치 방지)

                Vector3 position = PickScatterPosition(island, radius, rng, true, seaLevel, itemName);
                for (int attempt = 0; attempt < FruitSpotAttempts && position.y < seaLevel + FruitMinHeightAboveSea; attempt++)
                    position = PickScatterPosition(island, radius, rng, true, seaLevel, itemName);

                ResourceNode node = SpawnSingleNode(new ResourceEntry { yieldItem = item }, position, parent, rng,
                    island.islandId, spawnOrder, perTypeCounts);
                node.handPicked = true;
                node.yieldPerHarvest = sweetPotato ? WildSweetPotatoYield : FruitYield;
                node.maxHarvestCount = 1;
                node.remainingHarvestCount = 1;
                node.respawnSeconds = sweetPotato ? WildSweetPotatoRespawnSeconds : FruitRespawnSeconds;
                spawned.Add(node);
                spawnOrder++;
            }
        }

        /// <summary>열매 식물의 루트 도형. 열매가 아니면 false다.</summary>
        private static bool TryGetFruitShape(string itemName, out PrimitiveType primitive, out Vector3 scale)
        {
            bool found = FruitPlants.TryGetValue(itemName, out FruitPlant plant);
            primitive = found ? plant.root : PrimitiveType.Cube;
            scale = found ? plant.rootScale : Vector3.one;
            return found;
        }

        /// <summary>
        /// 잎과 열매 모델을 붙이고 채집 판정을 맞춘다. 열매 식물이 아니면 아무것도 하지 않는다.
        /// 덤불은 판정을 트리거로 바꿔 사람이 잎 사이로 지나가게 한다. 바나나는 줄기만 몸에 걸리고,
        /// 줄기 앞에 늘어진 송이는 트리거 상자로 조준된다.
        /// </summary>
        private void AddFruitPlant(GameObject go, string itemName, Vector3 parentScale)
        {
            if (!FruitPlants.TryGetValue(itemName, out FruitPlant plant))
                return;

            bool tree = plant.root == PrimitiveType.Cylinder;
            // 루트에 이미 뽑아 둔 크기 흔들림을 그대로 쓴다. 나무는 키, 덤불은 폭을 따라간다.
            float fit = plant.fit * (tree ? parentScale.y / plant.rootScale.y : parentScale.x / plant.rootScale.x);
            float bottom = -parentScale.y * (tree ? 1f : 0.5f);

            var solid = go.GetComponent<Collider>();
            if (tree)
            {
                var bunch = go.AddComponent<BoxCollider>();
                bunch.isTrigger = true;
                bunch.center = new Vector3(0f, (bottom + 1.55f * fit) / parentScale.y, 0.43f * fit / parentScale.z);
                bunch.size = new Vector3(0.50f * fit / parentScale.x, 1.15f * fit / parentScale.y, 0.50f * fit / parentScale.z);
            }
            else if (solid != null)
            {
                solid.isTrigger = true;
            }

            Material leaves = GetFruitLeafMaterial(tree);
            string path = "Models/" + plant.model;
            if (leaves == null || !ResourceVisualLibrary.TryLoadTwoPartModel(path, out Mesh plantMesh, out _))
                return; // 모델이 없으면 색 있는 루트 도형이 그대로 보인다

            // 루트는 그리지 않는다. 접지 계산과 채집 입자 색이 루트 메시에 걸려 있어 지우지 않고 끄기만 한다.
            var rootRenderer = go.GetComponent<MeshRenderer>();
            if (rootRenderer != null)
                rootRenderer.enabled = false;

            Material fruitMaterial = GetFruitMaterial(plant.texture);

            var offset = new Vector3(0f, bottom, 0f);
            var near = new List<Renderer>();
            var far = new List<Renderer>();
            AddFruitPart(go, "Plant", path, offset, parentScale, leaves, fit, near);
            AddFruitPart(go, "PlantFar", path + "_lod1", offset, parentScale, leaves, fit, far);
            if (tree)
            {
                Material bark = GetFruitMaterial(BananaBarkTexture);
                AddFruitPart(go, "Stem", path + "_stem", offset, parentScale, bark, fit, near);
                AddFruitPart(go, "StemFar", path + "_stem_lod1", offset, parentScale, bark, fit, far);
            }
            int ripeStart = go.transform.childCount;
            AddFruitPart(go, "Ripe", path + "_ripe", offset, parentScale, fruitMaterial, fit, near);
            if (tree)
                AddFruitPart(go, "RipeFar", path + "_ripe_lod1", offset, parentScale, fruitMaterial, fit, far);

            var ripe = new GameObject[go.transform.childCount - ripeStart];
            for (int i = 0; i < ripe.Length; i++)
                ripe[i] = go.transform.GetChild(ripeStart + i).gameObject;
            go.AddComponent<ResourceNode>().ripeVisuals = ripe;

            if (far.Count > 0)
            {
                // LODGroup의 크기는 가장 큰 축 배율이 곱해지므로 미리 나눈다(대나무와 같다).
                float height = Mathf.Max(1f, plant.modelHeight * fit);
                float axis = Mathf.Max(parentScale.x, Mathf.Max(parentScale.y, parentScale.z));
                IslandMeshGenerator.SetupTreeLods(go, near.ToArray(), far.ToArray(), Vector3.zero, height,
                    height / Mathf.Max(0.0001f, axis));
            }
        }

        /// <summary>모델 하나를 붙이고 렌더러를 목록에 더한다. 모델을 못 찾으면 건너뛴다.</summary>
        private void AddFruitPart(GameObject go, string name, string path, Vector3 offset, Vector3 parentScale,
            Material material, float fit, List<Renderer> renderers)
        {
            if (!ResourceVisualLibrary.TryLoadTwoPartModel(path, out Mesh mesh, out _))
                return;
            renderers.Add(AddMeshPart(go, name, offset, parentScale, mesh, material, 0f, fit).GetComponent<MeshRenderer>());
        }
    }
}
