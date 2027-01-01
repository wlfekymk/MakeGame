using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 큰 나무의 조립(가까운 판과 먼 판)과 숲 지붕 등록. 모델은 Tools/blender/units/flora.py가 만든다.
    /// </summary>
    public static partial class IslandMeshGenerator
    {
        /// <summary>이 거리부터 먼 판(400~600삼각형)을 쓴다. 근거: gfx/PERF.md 7절 숲 표.</summary>
        private const float TreeFarDistance = 80f;

        /// <summary>이 거리 밖에서는 그리지 않는다.</summary>
        private const float TreeCullDistance = 600f;

        private static readonly string[] TreeModelResourcePaths =
        {
            "Models/tree_a", "Models/tree_b", "Models/tree_c", "Models/tree_d"
        };

        /// <summary>모델 높이(m)와 줄기 충돌 반지름(m). flora.py의 TREES와 순서가 같다.</summary>
        private static readonly float[] TreeModelHeights = { 10.397f, 12.695f, 7.675f, 14.647f };
        private static readonly float[] TreeTrunkRadii = { 0.36f, 0.40f, 0.32f, 0.44f };

        private static readonly Mesh[] treeTrunks = new Mesh[TreeModelResourcePaths.Length];
        private static readonly Mesh[] treeCrowns = new Mesh[TreeModelResourcePaths.Length];
        private static readonly Mesh[] treeFarTrunks = new Mesh[TreeModelResourcePaths.Length];
        private static readonly Mesh[] treeFarCrowns = new Mesh[TreeModelResourcePaths.Length];
        private static int treeProbeFrame = -1;

        /// <summary>
        /// 줄기와 잎을 root 아래에 붙이고 거리별 판을 LODGroup으로 묶는다. 임포터가 `o` 두 개를 한 메시의
        /// 서브메시로 합쳐 오면(foliage가 null) 렌더러 하나에 머티리얼 두 장을 준다.
        /// </summary>
        private static void AttachTreeParts(GameObject root, string name, Mesh trunk, Mesh foliage,
            Mesh farTrunk, Mesh farFoliage, Vector3 scale, Material trunkMaterial, Material foliageMaterial, float height)
        {
            Renderer[] near = CreateTreeRenderers(root.transform, name, trunk, foliage, scale, trunkMaterial, foliageMaterial);
            if (farTrunk == null)
                return;

            Renderer[] far = CreateTreeRenderers(root.transform, name + "Far", farTrunk, farFoliage, scale,
                trunkMaterial, foliageMaterial);

            SetupTreeLods(root, near, far, new Vector3(0f, height * 0.5f, 0f), height, height);
        }

        /// <summary>80m 안에서는 가까운 판, 600m까지는 먼 판을 쓰게 묶는다. 대나무도 같은 규칙을 쓴다.</summary>
        /// <param name="height">월드에서 보이는 높이(m).</param>
        /// <param name="localSize">그 높이를 root의 로컬 배율로 나눈 값.</param>
        internal static void SetupTreeLods(GameObject root, Renderer[] near, Renderer[] far, Vector3 localCenter,
            float height, float localSize)
        {
            // LODGroup은 화면 비율로 판을 고른다. 시야각 60도와 높음 단계의 lodBias에서 원하는 거리가 되게 되짚는다.
            float perMeter = height * GraphicsLevel.HighLodBias / (2f * Mathf.Tan(30f * Mathf.Deg2Rad));
            var group = root.AddComponent<LODGroup>();
            group.SetLODs(new[]
            {
                new LOD(Mathf.Min(0.95f, perMeter / TreeFarDistance), near),
                new LOD(Mathf.Min(0.90f, perMeter / TreeCullDistance), far),
            });
            group.localReferencePoint = localCenter;
            group.size = localSize;
        }

        private static Renderer[] CreateTreeRenderers(Transform parent, string name, Mesh trunk, Mesh foliage,
            Vector3 scale, Material trunkMaterial, Material foliageMaterial)
        {
            var trunkRenderer = CreatePart(parent, name + "Trunk", trunk, Vector3.zero, scale, Quaternion.identity,
                trunkMaterial).GetComponent<MeshRenderer>();
            if (foliage != null)
            {
                var crownRenderer = CreatePart(parent, name + "Crown", foliage, Vector3.zero, scale, Quaternion.identity,
                    foliageMaterial).GetComponent<MeshRenderer>();
                return new Renderer[] { trunkRenderer, crownRenderer };
            }
            if (trunk != null && trunk.subMeshCount >= 2)
                trunkRenderer.sharedMaterials = new[] { trunkMaterial, foliageMaterial };
            return new Renderer[] { trunkRenderer };
        }

        /// <summary>실패를 굳히지 않는다. 프레임마다 한 번만 다시 찾는다(TryGetPalmModel과 같은 규칙).</summary>
        private static void ProbeTreeModels()
        {
            if (treeProbeFrame == Time.frameCount)
                return;
            treeProbeFrame = Time.frameCount;
            for (int i = 0; i < TreeModelResourcePaths.Length; i++)
            {
                if (treeTrunks[i] == null && ResourceVisualLibrary.TryLoadTwoPartModel(TreeModelResourcePaths[i],
                        out treeTrunks[i], out treeCrowns[i]))
                    ResourceVisualLibrary.TryLoadTwoPartModel(TreeModelResourcePaths[i] + "_lod1",
                        out treeFarTrunks[i], out treeFarCrowns[i]);
            }
        }

        /// <summary>섬 성격별 숲의 넓이(뭍에서 차지하는 정도)와 야자의 비율.</summary>
        private static void ForestAmount(IslandArchetype archetype, out float cover, out float palmShare)
        {
            switch (archetype)
            {
                case IslandArchetype.Jungle: cover = 0.72f; palmShare = 0.18f; break;
                case IslandArchetype.Marsh: cover = 0.62f; palmShare = 0.25f; break;
                case IslandArchetype.Tropical: cover = 0.56f; palmShare = 0.35f; break;
                case IslandArchetype.Cliff: cover = 0.52f; palmShare = 0.30f; break;
                case IslandArchetype.Sandy: cover = 0.38f; palmShare = 0.80f; break;
                case IslandArchetype.Atoll: cover = 0.40f; palmShare = 0.85f; break;
                default: cover = 0.46f; palmShare = 0.40f; break;
            }
        }

        // 인스턴싱하는 야자 네 가지(낮은 것부터). 높이가 고루 섞이게 고른다. PalmModelHeights의 순번이다.
        private static readonly int[] CanopyPalms = { 6, 5, 4, 9 };

        private static ForestCanopy.Model[] canopyModels;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCanopyModels()
        {
            canopyModels = null;
        }

        /// <summary>
        /// 활엽수 한 종의 잎 재질. 종마다 수관의 크기가 달라, 안쪽과 아래쪽을 어둡게 하는 타원체를 모델의 크기에서 정한다.
        /// 나무는 종류별로 묶어 그리므로 재질이 네 장이어도 그리는 횟수는 같다.
        /// </summary>
        private static Material GetCrownMaterial(int kind, Mesh crown)
        {
            Material leaves = FoliageAtlas.Get("tree" + kind, new Color(1.12f, 1.12f, 0.98f), 5f, 0.07f, 0.80f);
            if (leaves == null || crown == null)
                return leaves;
            Bounds box = crown.bounds;
            leaves.SetVector("_CrownCenter", box.center);
            leaves.SetVector("_CrownSize", new Vector4(box.extents.x, box.extents.y, box.extents.z, 1f));
            return leaves;
        }

        /// <summary>숲 지붕 모델 여덟 종. 하나라도 못 찾으면 null을 돌려주고 다음 섬에서 다시 찾는다.</summary>
        private static ForestCanopy.Model[] GetCanopyModels(Material trunkMaterial, Material frondMaterial)
        {
            if (canopyModels != null && canopyModels[0].leaves != null)
                return canopyModels;

            ProbeTreeModels();
            // 활엽수 껍질. 색은 텍스처가 갖고 있어 흰색을 곱한다. 가로 0.9m, 세로 1.8m마다 되풀이된다.
            Material treeBark = ResourceVisualLibrary.GetMaterial(Color.white, "tree_bark");
            treeBark.mainTextureScale = new Vector2(1f, 0.5f);

            var made = new ForestCanopy.Model[ForestField.KindCount];
            for (int i = 0; i < made.Length; i++)
            {
                var model = new ForestCanopy.Model { bark = i < ForestField.FirstPalm ? treeBark : trunkMaterial };
                if (i < ForestField.FirstPalm)
                {
                    model.trunk = treeTrunks[i];
                    model.foliage = treeCrowns[i];
                    model.farTrunk = treeFarTrunks[i];
                    model.farFoliage = treeFarCrowns[i];
                    model.leaves = GetCrownMaterial(i, model.foliage != null ? model.foliage : model.trunk);
                    if (model.leaves == null)
                        return null;
                    model.height = TreeModelHeights[i];
                    model.trunkRadius = TreeTrunkRadii[i];
                }
                else
                {
                    int palm = CanopyPalms[i - ForestField.FirstPalm];
                    ProbePalmModels();
                    model.trunk = palmTrunkMeshes[palm];
                    model.foliage = palmCrownMeshes[palm];
                    model.farTrunk = palmFarTrunkMeshes[palm];
                    model.farFoliage = palmFarCrownMeshes[palm];
                    model.leaves = frondMaterial;
                    model.height = PalmModelHeights[palm];
                    model.trunkRadius = 0.20f;
                }
                if (model.trunk == null)
                    return null;
                made[i] = model;
            }
            canopyModels = made;
            return made;
        }

        /// <summary>섬 오브젝트의 숲 분포. 풀(GrassFieldSystem)이 숲 그늘과 들판을 가르는 데 쓴다.</summary>
        internal static ForestField ForestFieldOf(GameObject islandObject)
        {
            bool isStartIsland = TryGetIslandIdentity(islandObject, out _, out int islandId) && islandId == 0;
            return GetForestField(islandObject.transform.position, ArchetypeOf(islandObject), isStartIsland);
        }

        /// <summary>섬의 숲 분포. 새 지형이 아닌 섬이면 null이고, 그때는 숲을 심지 않는다.</summary>
        private static ForestField GetForestField(Vector3 center, IslandArchetype archetype, bool isStartIsland)
        {
            IslandTerrainShape shape = IslandTerrainForms.At(center);
            if (shape == null)
                return null;

            ForestAmount(archetype, out float cover, out float palmShare);
            uint seed = unchecked((uint)(Mathf.RoundToInt(center.x) * 73856093) ^ (uint)(Mathf.RoundToInt(center.z) * 19349663));
            var heights = new float[ForestField.KindCount];
            for (int i = 0; i < heights.Length; i++)
                heights[i] = i < ForestField.FirstPalm ? TreeModelHeights[i] : PalmModelHeights[CanopyPalms[i - ForestField.FirstPalm]];
            return new ForestField(shape, seed, cover, palmShare, isStartIsland, heights);
        }

        /// <summary>길, 집터, 동굴 앞이거나 시작 해변의 시야를 가리는 자리인가. 낱그루 야자와 덤불이 묻는다.</summary>
        private static bool IsKeptOpen(ForestField field, Vector3 center, Vector3 spot, float height)
        {
            if (field == null)
                return false;
            float x = spot.x - center.x, z = spot.z - center.z;
            return field.OpenDistance(x, z) < 0.9f || field.StartViewLimit(x, z) < height || field.IsCrashPath(x, z);
        }

        /// <summary>숲의 큰 나무를 ForestCanopy에 등록한다.</summary>
        private static void PlantForest(GameObject islandObject, float radius, ForestField field, RockField rockField,
            Material trunkMaterial, Material frondMaterial)
        {
            if (field == null)
                return;
            ForestCanopy.Model[] models = GetCanopyModels(trunkMaterial, frondMaterial);
            if (models == null)
                return;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            Vector3 center = islandObject.transform.position;
            var trees = new System.Collections.Generic.List<ForestCanopy.Tree>();
            foreach (ForestField.Tree tree in field.PlaceTrees())
            {
                Vector3 spot = TerrainSampler.SnapToGround(new Vector3(center.x + tree.x, center.y, center.z + tree.z));
                // IsGentle은 동굴 구멍도 거른다. 구멍 위에서는 지면을 찾지 못해 나무가 산속에 묻힌다.
                if (IsRockPatchCore(rockField, spot) || !IslandTerrainForms.IsGentle(spot))
                    continue;

                float height = models[tree.kind].height * tree.scale;
                Quaternion turn = Quaternion.Euler(0f, tree.yaw, 0f);
                if (tree.lean > 0f)
                {
                    Vector3 way = Quaternion.Euler(0f, tree.leanBearing, 0f) * Vector3.forward;
                    turn = Quaternion.AngleAxis(tree.lean, Vector3.Cross(Vector3.up, way)) * turn;
                }
                trees.Add(new ForestCanopy.Tree
                {
                    position = spot,
                    height = height,
                    kind = tree.kind,
                    matrix = Matrix4x4.TRS(spot, turn, Vector3.one * tree.scale),
                });
            }
            foreach (IslandTerrainShape.CavePlant plant in field.CavePlants)
            {
                if (!plant.tree)
                    continue;
                var spot = new Vector3(center.x + plant.x, center.y + plant.y, center.z + plant.z);
                trees.Add(new ForestCanopy.Tree
                {
                    position = spot, height = models[plant.species].height * plant.scale, kind = plant.species,
                    matrix = Matrix4x4.TRS(spot, Quaternion.Euler(0f, plant.yaw, 0f), Vector3.one * plant.scale),
                });
            }
            ForestCanopy.Register(islandObject, radius, trees, models, watch.Elapsed.TotalMilliseconds);
        }
    }
}
