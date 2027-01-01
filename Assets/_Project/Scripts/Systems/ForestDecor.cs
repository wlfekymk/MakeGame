using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 숲 바닥 식물(고사리, 토란, 바나나, 어린 야자, 덤불, 꽃, 덩굴, 떨어진 잎, 해변 덩굴)을 심고 그린다.
    ///
    /// 게임 오브젝트를 만들지 않는 순수 장식이다. 충돌이 없고 채집되지 않으며 저장되지 않는다. 자리는
    /// 위치 해시로만 정해져 같은 세계에서는 늘 같은 곳에 난다.
    ///  · 심기: 섬을 만들 때는 등록만 한다. 카메라가 다가간 16m 구역부터 한 프레임에 정해진 시간만큼만
    ///    심는다. 높이는 섬의 충돌 메시에 광선을 쏘아 얻으므로 지형을 어떻게 만들었는지와 관계가 없고,
    ///    불시착 고랑처럼 나중에 판 지면에도 맞는다.
    ///  · 밀도: ForestField의 숲에는 빽빽하게, 들판에는 듬성듬성하게 심고 숲 사이로 약 2m 폭의 오솔길을 낸다.
    ///    등산로, 집터, 동굴 앞, 채집물과 나무줄기 둘레는 비운다.
    ///  · 그리기: 종류와 거리별로 모아 인스턴싱한다. 카메라가 움직였을 때만 다시 고른다.
    ///  · 건물, 모닥불, 쉼터를 지은 자리의 식물은 뽑는다.
    /// </summary>
    public static partial class ForestDecor
    {
        private const float CellSize = 16f;
        private const float PlantDistance = 135f;      // 이 안의 구역을 심는다
        private const float Spacing = 1.5f;            // 심을 자리의 간격
        private const float TrailWavelength = 24f;
        private const float TrailHalfWidth = 0.045f;   // 노이즈 값 기준. 길 폭 약 2m
        private const float NodeClearance = 1.15f;     // 채집물 둘레
        private const float PlantMilliseconds = 2.5f;  // 한 프레임에 심기에 쓰는 시간
        private const float MaxSlopeNormalY = 0.72f;   // 약 44도
        private const int BatchSize = 511;

        private enum Layer { Low, Mid, Vine, Prop }

        private sealed class Species
        {
            public string model;
            public Layer layer;
            public float forest;       // 숲에서 뽑힐 비중
            public float meadow;       // 들판에서 뽑힐 비중
            public float minScale;
            public float maxScale;
            public float align;        // 땅 기울기를 따르는 정도
            public bool bigLeaf;       // 큰 잎 그림(bigleaf_atlas)을 쓴다
            public bool stone;         // 깨진 돌 그림(stone_bits)을 쓴다
            public Mesh near;
            public Mesh far;
            public readonly Bucket[] buckets = { new Bucket(), new Bucket(), new Bucket() };
        }

        /// <summary>한 프레임에 그릴 인스턴스 묶음. 0 = 그림자까지, 1 = 가까운 판, 2 = 먼 판.</summary>
        private sealed class Bucket
        {
            public Matrix4x4[] items = new Matrix4x4[64];
            public int count;

            public void Add(in Matrix4x4 m)
            {
                if (count == items.Length)
                    Array.Resize(ref items, count * 2);
                items[count++] = m;
            }
        }

        // 비중은 상대값이다. 붉은 꽃은 화면의 2%를 넘지 않게 적게 둔다.
        private static readonly Species[] AllSpecies =
        {
            new Species { model = "fern_a",    layer = Layer.Low, forest = 23f, meadow = 7f, minScale = 0.75f, maxScale = 1.35f, align = 0.6f },
            new Species { model = "fern_b",    layer = Layer.Low, forest = 21f, meadow = 2f, minScale = 0.80f, maxScale = 1.25f, align = 0.5f },
            new Species { model = "taro_a",    layer = Layer.Mid, forest = 6f,  meadow = 0.2f, minScale = 0.60f, maxScale = 1.40f, align = 0.2f, bigLeaf = true },
            new Species { model = "taro_b",    layer = Layer.Mid, forest = 4f,  meadow = 0f, minScale = 0.65f, maxScale = 1.25f, align = 0.2f, bigLeaf = true },
            new Species { model = "banana_a",  layer = Layer.Mid, forest = 5f,  meadow = 0f, minScale = 0.85f, maxScale = 1.35f, align = 0f, bigLeaf = true },
            new Species { model = "banana_b",  layer = Layer.Mid, forest = 6f,  meadow = 0f, minScale = 0.70f, maxScale = 1.25f, align = 0f, bigLeaf = true },
            new Species { model = "sapling_a", layer = Layer.Mid, forest = 7f,  meadow = 1f, minScale = 0.65f, maxScale = 1.15f, align = 0f },
            new Species { model = "bush_a",    layer = Layer.Mid, forest = 5f,  meadow = 5f, minScale = 0.60f, maxScale = 1.10f, align = 0.3f },
            new Species { model = "bush_c",    layer = Layer.Mid, forest = 1.6f, meadow = 3f, minScale = 0.60f, maxScale = 1.00f, align = 0.3f },
            new Species { model = "ginger_a",  layer = Layer.Mid, forest = 0.6f, meadow = 0.6f, minScale = 0.75f, maxScale = 1.10f, align = 0f },
            new Species { model = "litter_a",  layer = Layer.Low, forest = 9f,  meadow = 1f, minScale = 0.70f, maxScale = 1.10f, align = 1f },
            new Species { model = "creeper_a", layer = Layer.Low, forest = 0f,  meadow = 0f, minScale = 0.70f, maxScale = 1.30f, align = 1f },
            new Species { model = "vine_a",    layer = Layer.Vine, minScale = 0.90f, maxScale = 1.35f },
            new Species { model = "vine_b",    layer = Layer.Vine, minScale = 1.00f, maxScale = 1.55f },
            // 14번부터는 소품(조개, 자갈, 해초, 가지)이다. 순서는 ForestDecor.Props.cs의 Prop과 같다.
            new Species { model = "prop_pebble_a",  layer = Layer.Prop, stone = true, minScale = 0.70f, maxScale = 1.40f, align = 1f },
            new Species { model = "prop_pebble_b",  layer = Layer.Prop, stone = true, minScale = 0.70f, maxScale = 1.50f, align = 1f },
            new Species { model = "prop_gravel_a",  layer = Layer.Prop, stone = true, minScale = 0.60f, maxScale = 1.40f, align = 1f },
            new Species { model = "prop_shells_a",  layer = Layer.Prop, minScale = 0.80f, maxScale = 1.30f, align = 1f },
            new Species { model = "prop_shells_b",  layer = Layer.Prop, minScale = 0.80f, maxScale = 1.30f, align = 1f },
            new Species { model = "prop_scallop_a", layer = Layer.Prop, minScale = 0.70f, maxScale = 1.20f, align = 1f },
            new Species { model = "prop_conch_a",   layer = Layer.Prop, minScale = 0.70f, maxScale = 1.20f, align = 1f },
            new Species { model = "prop_star_a",    layer = Layer.Prop, minScale = 0.70f, maxScale = 1.25f, align = 1f },
            new Species { model = "prop_coral_a",   layer = Layer.Prop, minScale = 0.80f, maxScale = 1.40f, align = 1f },
            new Species { model = "prop_wrack_a",   layer = Layer.Prop, minScale = 0.80f, maxScale = 1.25f, align = 1f },
            new Species { model = "prop_wrack_b",   layer = Layer.Prop, minScale = 0.80f, maxScale = 1.30f, align = 1f },
            new Species { model = "prop_drift_a",   layer = Layer.Prop, minScale = 0.90f, maxScale = 1.50f, align = 1f },
            new Species { model = "prop_drift_b",   layer = Layer.Prop, minScale = 0.60f, maxScale = 1.00f, align = 1f },
            new Species { model = "prop_husk_a",    layer = Layer.Prop, minScale = 0.80f, maxScale = 1.20f, align = 1f },
            new Species { model = "prop_frond_a",   layer = Layer.Prop, minScale = 0.85f, maxScale = 1.20f, align = 1f },
            new Species { model = "prop_frond_b",   layer = Layer.Prop, minScale = 0.85f, maxScale = 1.25f, align = 1f },
            new Species { model = "prop_twigs_a",   layer = Layer.Prop, minScale = 0.80f, maxScale = 1.40f, align = 1f },
            new Species { model = "prop_leaves_a",  layer = Layer.Prop, minScale = 0.80f, maxScale = 1.40f, align = 1f },
            new Species { model = "prop_log_a",     layer = Layer.Prop, minScale = 0.70f, maxScale = 1.20f, align = 1f },
            new Species { model = "prop_mush_a",    layer = Layer.Prop, minScale = 0.80f, maxScale = 1.40f, align = 0.4f },
            // 34번부터는 나중에 더한 큰 잎 식물이다. 앞 번호를 동굴 식물과 소품이 숫자로 쓰므로 새 종류는 끝에 붙인다.
            new Species { model = "monstera_a", layer = Layer.Mid, forest = 6f,   meadow = 0.15f, minScale = 0.60f, maxScale = 1.45f, align = 0.3f, bigLeaf = true },
            new Species { model = "paddle_a",   layer = Layer.Mid, forest = 3.5f, meadow = 0f, minScale = 0.65f, maxScale = 1.30f, align = 0f,   bigLeaf = true },
            new Species { model = "marble_a",   layer = Layer.Low, forest = 8f,   meadow = 0f,   minScale = 0.65f, maxScale = 1.35f, align = 0.6f, bigLeaf = true },
        };

        private const int CreeperIndex = 11;
        private const int VineIndex = 12;
        private const int FirstLate = 34;              // 나중에 더한 식물이 시작하는 자리
        private const float TrailEdge = 2.8f;          // 오솔길 폭의 이 배수 안에는 낮은 식물만 둔다

        // PERF.md 7절: 낮은 식물은 15m에서 먼 판, 50m에서 끊고, 중간 식물은 20m와 120m.
        private static readonly float[] NearDistance = { 15f, 20f, 25f, 13f };
        private static readonly float[] CullDistance = { 50f, 120f, 90f, 45f };
        private const float ShadowDistance = 20f;

        private struct Plant
        {
            public Matrix4x4 matrix;
            public byte species;
        }

        private sealed class Patch
        {
            public Bounds bounds;
            public List<Plant> plants;
        }

        private struct ClearBox
        {
            public Vector3 center;
            public Quaternion inverse;
            public Vector3 half;

            public bool Contains(Vector3 p)
            {
                Vector3 local = inverse * (p - center);
                return Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z;
            }
        }

        private sealed class Island
        {
            public Transform root;
            public Collider ground;
            public Vector3 center;
            public float radius;
            public ForestField forest;
            public float grassLine;
            public Func<Vector3, float> keep;
            public float density;
            public bool isStart;
            public uint salt;
            public float sandLine = 1.3f, sandPhaseA, sandPhaseB, sandSpan; // 모래와 풀의 경계(SetSandLine)
            public bool grassCovered;                             // 풀 땅에도 덮개가 있는가
            public readonly List<ClearBox> clearBoxes = new List<ClearBox>();
            public readonly Dictionary<long, Patch> patches = new Dictionary<long, Patch>();
        }

        private static readonly List<Island> islands = new List<Island>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            islands.Clear();
            foreach (Species species in AllSpecies)
            {
                species.near = null;
                species.far = null;
            }
        }

        /// <summary>섬 하나를 등록한다. 비용이 거의 없고, 실제 심기는 카메라가 다가간 뒤에 한다.</summary>
        /// <param name="keep">바위 땅에서 0, 풀 땅에서 1을 돌려주는 함수. 없으면 모두 풀 땅으로 본다.</param>
        public static void Register(GameObject islandObject, float radius, ForestField forest, float grassLine,
            Func<Vector3, float> keep, IslandArchetypeProfile archetype, bool isStart)
        {
            if (islandObject == null || radius <= 0f)
                return;

            for (int i = islands.Count - 1; i >= 0; i--)
            {
                if (islands[i].root == null || islands[i].root == islandObject.transform)
                    islands.RemoveAt(i);
            }

            Vector3 center = islandObject.transform.position;
            islands.Add(new Island
            {
                root = islandObject.transform,
                center = center,
                radius = radius,
                forest = forest,
                grassLine = center.y + grassLine,
                keep = keep,
                density = Mathf.Clamp(0.45f + 0.55f * archetype.bushScale, 0.45f, 1.25f),
                isStart = isStart,
                salt = Mix((uint)(Mathf.RoundToInt(center.x * 4f) * 73856093) ^ (uint)(Mathf.RoundToInt(center.z * 4f) * 19349663)),
            });
        }

        /// <summary>회전한 상자 안의 식물을 뽑고 앞으로도 심지 않는다(불시착 현장, 건물 자리).</summary>
        public static void AddClearBox(Transform islandRoot, Vector3 center, Quaternion rotation, Vector3 half)
        {
            foreach (Island island in islands)
            {
                if (island.root == islandRoot)
                    AddClearBox(island, new ClearBox { center = center, inverse = Quaternion.Inverse(rotation), half = half }, SiteTreeMargin);
            }
        }

        /// <summary>이 자리가 비워 둔 상자(불시착 현장, 지은 건물) 안인가. 발밑에 까는 풀이 묻는다.</summary>
        public static bool IsCleared(Transform islandRoot, Vector3 position)
        {
            foreach (Island island in islands)
            {
                if (island.root != islandRoot)
                    continue;
                foreach (ClearBox box in island.clearBoxes)
                {
                    if (box.Contains(position))
                        return true;
                }
            }
            return false;
        }

        private const float SiteTreeMargin = 2.5f; // 불시착 현장 둘레에서 함께 비울 나무의 여유
        private static readonly List<ForestCanopy.Tree> removedTrees = new List<ForestCanopy.Tree>();

        /// <param name="treeMargin">상자 밖 이만큼까지 큰 나무를 없앤다. 건물은 0이라 옆 나무가 남는다.</param>
        private static void AddClearBox(Island island, ClearBox box, float treeMargin)
        {
            island.clearBoxes.Add(box);
            if (treeMargin > 0f)
                GrassFieldSystem.RebuildTurf(island.root); // 불시착 현장은 지면까지 바뀐다
            else
                GrassFieldSystem.ClearTurf(island.root, box.center, box.half.x + box.half.z);
            removedTrees.Clear();
            ForestCanopy.RemoveInBox(island.root, box.center, box.inverse, box.half, treeMargin, removedTrees);
            foreach (ForestCanopy.Tree tree in removedTrees)
                RemoveVines(island, tree);
            float reach = box.half.x + box.half.z;
            foreach (Patch patch in island.patches.Values)
            {
                Vector3 near = patch.bounds.ClosestPoint(box.center);
                near.y = box.center.y;
                if ((near - box.center).sqrMagnitude <= reach * reach)
                    patch.plants.RemoveAll(p => box.Contains(p.matrix.GetColumn(3)));
            }
            selectionDirty = true;
        }

        /// <summary>없앤 나무에 걸려 있던 덩굴을 걷는다. 그냥 두면 허공에 매달린다.</summary>
        private static void RemoveVines(Island island, ForestCanopy.Tree tree)
        {
            float reach = tree.height * 0.27f;
            foreach (Patch patch in island.patches.Values)
            {
                patch.plants.RemoveAll(p =>
                {
                    float dx = p.matrix.m03 - tree.position.x, dz = p.matrix.m23 - tree.position.z;
                    return AllSpecies[p.species].layer == Layer.Vine && dx * dx + dz * dz < reach * reach;
                });
            }
        }

        private static bool selectionDirty;

        // ── 심기 ─────────────────────────────────────────────────────────────

        private static Collider[] overlap = new Collider[256];
        private static readonly List<Vector3> nodeSpots = new List<Vector3>();   // xz = 자리, y = 비울 반지름
        private static readonly List<Bounds> rockBounds = new List<Bounds>();

        /// <summary>결과가 버퍼를 꽉 채웠으면 일부가 빠졌을 수 있다. 버퍼를 두 배로 늘리고 다시 묻게 한다.</summary>
        private static bool GrowOverlap(int count)
        {
            if (count < overlap.Length)
                return false;
            overlap = new Collider[overlap.Length * 2];
            return true;
        }

        private static long PatchKey(int cx, int cz)
        {
            return ((long)cx << 32) ^ (uint)cz;
        }

        /// <summary>이 구역에 든 동굴 속 식물을 심는다. 자리와 높이는 동굴을 만들 때 정해져 있다.</summary>
        private static void PlantCave(Island island, Patch patch, Vector3 middle, float half)
        {
            if (island.forest == null)
                return;
            foreach (IslandTerrainShape.CavePlant plant in island.forest.CavePlants)
            {
                var spot = new Vector3(island.center.x + plant.x, island.center.y + plant.y, island.center.z + plant.z);
                if (plant.tree || spot.x < middle.x - half || spot.x >= middle.x + half || spot.z < middle.z - half || spot.z >= middle.z + half
                    || !IsFree(spot))
                    continue;
                patch.plants.Add(new Plant
                {
                    species = plant.species,
                    matrix = Matrix4x4.TRS(spot, Quaternion.Euler(0f, plant.yaw, 0f), Vector3.one * plant.scale),
                });
            }
        }

        private static Patch PlantPatch(Island island, int cx, int cz)
        {
            float half = CellSize * 0.5f;
            var middle = new Vector3(island.center.x + (cx + 0.5f) * CellSize, island.center.y, island.center.z + (cz + 0.5f) * CellSize);
            var patch = new Patch
            {
                plants = new List<Plant>(),
                bounds = new Bounds(middle, new Vector3(CellSize, 80f, CellSize)),
            };

            Vector3 fromCenter = middle - island.center;
            if (new Vector2(fromCenter.x, fromCenter.z).magnitude > island.radius + CellSize)
                return patch;

            CollectObstacles(patch, island, middle, half);

            int steps = Mathf.RoundToInt(CellSize / Spacing);
            float step = CellSize / steps;
            int baseX = cx * steps, baseZ = cz * steps;
            for (int iz = 0; iz < steps; iz++)
            {
                for (int ix = 0; ix < steps; ix++)
                {
                    int gx = baseX + ix, gz = baseZ + iz;
                    float x = (gx + 0.5f + (Hash(gx, gz, island.salt) - 0.5f) * 0.9f) * step;
                    float z = (gz + 0.5f + (Hash(gx, gz, island.salt + 1u) - 0.5f) * 0.9f) * step;
                    TryPlant(island, patch, gx, gz, x, z);
                }
            }

            PlantProps(island, patch, cx, cz);
            PlantCave(island, patch, middle, half);
            if (island.isStart)
                PlantStartView(island, patch);

            if (patch.plants.Count > 0)
            {
                var bounds = new Bounds(patch.plants[0].matrix.GetColumn(3), Vector3.zero);
                foreach (Plant plant in patch.plants)
                    bounds.Encapsulate((Vector3)plant.matrix.GetColumn(3));
                bounds.Expand(5f);
                patch.bounds = bounds;
            }
            return patch;
        }

        /// <summary>이 구역의 채집물, 나무, 바위를 모은다. 이 구역에 선 큰 나무에는 줄기 충돌체와 덩굴을 단다.</summary>
        private static void CollectObstacles(Patch patch, Island island, Vector3 middle, float half)
        {
            nodeSpots.Clear();
            rockBounds.Clear();
            int count;
            do
            {
                count = Physics.OverlapBoxNonAlloc(middle, new Vector3(half + 1.5f, 70f, half + 1.5f), overlap,
                    Quaternion.identity, ~0, QueryTriggerInteraction.Collide);
            }
            while (GrowOverlap(count));
            for (int i = 0; i < count; i++)
            {
                Collider collider = overlap[i];
                overlap[i] = null;
                if (collider == null || collider == island.ground)
                    continue;

                string name = collider.name;
                Vector3 p = collider.transform.position;
                if (name.StartsWith("Resource_"))
                    nodeSpots.Add(new Vector3(p.x, NodeClearance, p.z));
                else if (name == "Veg_Tree" || name == "Veg_Palm")
                {
                    nodeSpots.Add(new Vector3(p.x, 0.55f, p.z));
                }
                else if (name.StartsWith("Deco_Rock") || name.StartsWith("Deco_Stone"))
                {
                    if (collider.bounds.size.x < 9f && collider.bounds.size.z < 9f)
                        rockBounds.Add(collider.bounds);
                }
                else if (IsStructure(name))
                {
                    Bounds b = collider.bounds;
                    b.Expand(new Vector3(0.7f, 6f, 0.7f));
                    rockBounds.Add(b);
                }
            }

            List<ForestCanopy.Tree> trees = ForestCanopy.TreesOf(island.root);
            if (trees == null)
                return;
            foreach (ForestCanopy.Tree tree in trees)
            {
                float dx = Mathf.Abs(tree.position.x - middle.x), dz = Mathf.Abs(tree.position.z - middle.z);
                if (dx > half + 1.5f || dz > half + 1.5f)
                    continue;
                nodeSpots.Add(new Vector3(tree.position.x, 0.6f, tree.position.z));
                if (tree.position.x < middle.x - half || tree.position.x >= middle.x + half
                    || tree.position.z < middle.z - half || tree.position.z >= middle.z + half)
                    continue;
                ForestCanopy.AddTrunk(island.root, tree);
                if (tree.kind < ForestField.FirstPalm)
                    HangVines(patch, island, tree.position, tree.height);
            }
        }

        /// <summary>충돌체 이름이 플레이어가 지은 건물이나 시설인가.</summary>
        internal static bool IsStructure(string name)
        {
            return name.StartsWith("BuildPiece_") || name.StartsWith("Shelter") || name.StartsWith("Campfire")
                || name.StartsWith("WaterStill");
        }

        private static void HangVines(Patch patch, Island island, Vector3 treeSpot, float treeHeight)
        {
            int kx = Mathf.RoundToInt(treeSpot.x * 8f), kz = Mathf.RoundToInt(treeSpot.z * 8f);
            int count = 2 + (int)(Hash(kx, kz, island.salt + 40u) * 3f);
            for (int i = 0; i < count; i++)
            {
                uint salt = island.salt + 41u + (uint)i * 5u;
                float angle = Hash(kx, kz, salt) * Mathf.PI * 2f;
                float reach = treeHeight * Mathf.Lerp(0.10f, 0.26f, Hash(kx, kz, salt + 1u));
                int species = VineIndex + (Hash(kx, kz, salt + 2u) < 0.5f ? 0 : 1);
                Species kind = AllSpecies[species];
                float scale = Mathf.Lerp(kind.minScale, kind.maxScale, Hash(kx, kz, salt + 3u));
                var spot = treeSpot + new Vector3(Mathf.Cos(angle) * reach, treeHeight * 0.62f, Mathf.Sin(angle) * reach);
                patch.plants.Add(new Plant
                {
                    species = (byte)species,
                    matrix = Matrix4x4.TRS(spot, Quaternion.Euler(0f, angle * Mathf.Rad2Deg, 0f), Vector3.one * scale),
                });
            }
        }

        private static void TryPlant(Island island, Patch patch, int gx, int gz, float x, float z)
        {
            float rSq = x * x + z * z;
            if (rSq > island.radius * island.radius || rSq < 5.5f * 5.5f)
                return; // 섬 한가운데는 시작 자리와 도착 지점이라 비운다

            float world = island.center.x + x, worldZ = island.center.z + z;
            float forest = island.forest != null ? island.forest.Forest(x, z) : 0f;
            float open = island.forest != null ? island.forest.OpenDistance(x, z) : 10f;
            if (open < 0.2f)
                return;

            // 길: 노이즈가 0.5를 지나는 선을 따라 띠 모양으로 비운다. 숲을 가로지르는 오솔길이 된다.
            float trailOffset = Mathf.Abs(Noise(x, z, TrailWavelength, island.salt + 7u) - 0.5f);
            bool trail = trailOffset < TrailHalfWidth;

            // 싼 판정부터 걸러 광선 수를 줄인다. 해변 덩굴 몫으로 최소 확률을 남긴다.
            float clump = Noise(x, z, 6f, island.salt + 9u);
            float chance = Mathf.Lerp(0.055f + 0.16f * Mathf.Max(0f, clump - 0.62f), Mathf.Lerp(0.70f, 0.98f, clump), forest)
                * island.density;
            // 모래로 뻗는 덩굴. 무리마다 뻗는 길이가 달라 풀과 모래의 경계가 들쭉날쭉해진다.
            float runner = Noise(x, z, 6.5f, island.salt + 11u);
            float beachChance = 0.6f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 0.70f, runner));
            float roll = Hash(gx, gz, island.salt + 2u);
            if (roll >= Mathf.Max(chance, beachChance))
                return;

            var spot = new Vector3(world, 0f, worldZ);
            if (!IsFree(spot) || !TryGround(island, spot, out RaycastHit hit))
                return;

            float above = hit.point.y - island.grassLine;
            if (hit.normal.y < MaxSlopeNormalY || above < -0.55f)
                return;

            int species;
            if (above < 0.35f)
            {
                if (roll >= beachChance || above < Mathf.Lerp(0f, -0.55f, Mathf.InverseLerp(0.45f, 0.80f, runner)))
                    return;
                species = CreeperIndex;
            }
            else
            {
                if (trail || roll >= chance || (island.keep != null && island.keep(hit.point) < 0.6f))
                    return;
                species = PickSpecies(forest, Hash(gx, gz, island.salt + 3u), clump);
                // 비워 둘 땅의 가장자리, 비행기가 미끄러지는 길, 오솔길 가에는 낮은 식물만 둔다.
                // 길가에 키 큰 잎이 서면 걸을 때 잎이 화면을 가린다.
                if ((open < 1.8f || trailOffset < TrailHalfWidth * TrailEdge || (island.forest != null && island.forest.IsCrashPath(x, z))) && AllSpecies[species].layer != Layer.Low)
                    species = 0;
            }

            // 모래는 지형보다 조금 떠 있는 덮개라, 납작한 해변 덩굴은 덮개만큼 올려야 묻히지 않는다.
            float lift = 0f;
            if (species == CreeperIndex && (island.grassCovered || hit.point.y - island.center.y
                < IslandMeshGenerator.GrassBoundaryHeight(x, z, island.sandLine, island.sandPhaseA, island.sandPhaseB)))
                lift = IslandMeshGenerator.GroundCapOffset;
            Add(island, patch, species, hit, Hash(gx, gz, island.salt + 4u), Hash(gx, gz, island.salt + 5u), lift);
        }

        private static void Add(Island island, Patch patch, int species, RaycastHit hit, float turn, float size, float lift = 0f)
        {
            if (island.forest != null && island.forest.IsUnderBoulder(hit.point.x - island.center.x, hit.point.z - island.center.z))
                return;
            foreach (ClearBox box in island.clearBoxes)
            {
                if (box.Contains(hit.point))
                    return;
            }

            Species kind = AllSpecies[species];
            float scale = Mathf.Lerp(kind.minScale, kind.maxScale, size);
            Quaternion lean = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, hit.normal), kind.align);
            patch.plants.Add(new Plant
            {
                species = (byte)species,
                matrix = Matrix4x4.TRS(hit.point + new Vector3(0f, lift - 0.03f, 0f), lean * Quaternion.Euler(0f, turn * 360f, 0f),
                    new Vector3(scale, scale * Mathf.Lerp(0.9f, 1.15f, turn), scale)),
            });
        }

        // 시작 화면의 앞쪽 좌우 모서리. 시작 방향(방위 304도)에서 벗어난 각과 거리, 종류 순서.
        // 가운데는 비워 바다와 채집물이 보이게 한다.
        private static readonly Vector3[] StartView =
        {
            new Vector3(-36f, 3.2f, 1f), new Vector3(-45f, 3.6f, 0f), new Vector3(-40f, 4.8f, 3f), new Vector3(-31f, 5.4f, 1f),
            new Vector3(-48f, 5.6f, 5f), new Vector3(-37f, 7.0f, 4f), new Vector3(-30f, 8.2f, 6f), new Vector3(36f, 3.4f, 1f),
            new Vector3(45f, 3.3f, 0f), new Vector3(41f, 5.0f, 2f), new Vector3(33f, 5.6f, 0f), new Vector3(48f, 6.0f, 6f),
        };
        private const float StartHeading = 304f;

        private static void PlantStartView(Island island, Patch patch)
        {
            for (int i = 0; i < StartView.Length; i++)
            {
                float angle = (StartHeading + StartView[i].x) * Mathf.Deg2Rad;
                Vector3 spot = island.center + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * StartView[i].y;
                if (Mathf.Abs(spot.x - patch.bounds.center.x) > CellSize * 0.5f || Mathf.Abs(spot.z - patch.bounds.center.z) > CellSize * 0.5f)
                    continue;
                if (IsFree(spot) && TryGround(island, spot, out RaycastHit hit))
                    Add(island, patch, (int)StartView[i].z, hit, Hash(i, 3, island.salt), 0.7f);
            }
        }

        private static bool IsFree(Vector3 spot)
        {
            foreach (Vector3 node in nodeSpots)
            {
                float dx = spot.x - node.x, dz = spot.z - node.z;
                if (dx * dx + dz * dz < node.y * node.y)
                    return false;
            }
            foreach (Bounds rock in rockBounds)
            {
                if (spot.x > rock.min.x && spot.x < rock.max.x && spot.z > rock.min.z && spot.z < rock.max.z)
                    return false;
            }
            return true;
        }

        private static bool TryGround(Island island, Vector3 spot, out RaycastHit hit)
        {
            return island.ground.Raycast(new Ray(new Vector3(spot.x, island.center.y + 90f, spot.z), Vector3.down), out hit, 180f);
        }

        private static int PickSpecies(float forest, float roll, float clump)
        {
            float total = 0f;
            for (int i = 0; i < AllSpecies.Length; i = NextPick(i))
                total += Weight(i, forest, clump);
            float at = roll * total;
            for (int i = 0; i < AllSpecies.Length; i = NextPick(i))
            {
                at -= Weight(i, forest, clump);
                if (at < 0f)
                    return i;
            }
            return 0;
        }

        /// <summary>제비뽑기에 드는 다음 종류. 해변 덩굴, 매달린 덩굴, 소품은 건너뛴다.</summary>
        private static int NextPick(int i)
        {
            return i + 1 == CreeperIndex ? FirstLate : i + 1;
        }

        /// <summary>같은 종류가 무리 지어 나게 노이즈로 종류별 비중을 흔든다.</summary>
        private static float Weight(int i, float forest, float clump)
        {
            Species kind = AllSpecies[i];
            float phase = Mathf.Repeat(clump * 3f + i * 0.37f, 1f);
            return Mathf.Lerp(kind.meadow, kind.forest, forest) * (0.35f + 1.3f * phase);
        }

        private static float Hash(int x, int z, uint salt)
        {
            unchecked
            {
                return (Mix((uint)(x * 73856093) ^ (uint)(z * 19349663) ^ salt * 0x9E3779B9u) & 0xFFFFFFu) / (float)0x1000000u;
            }
        }

        private static uint Mix(uint h)
        {
            unchecked
            {
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                return h ^ (h >> 16);
            }
        }

        private static float Noise(float x, float z, float wavelength, uint salt)
        {
            float fx = x / wavelength, fz = z / wavelength;
            int x0 = Mathf.FloorToInt(fx), z0 = Mathf.FloorToInt(fz);
            float tx = fx - x0, tz = fz - z0;
            tx = tx * tx * (3f - 2f * tx);
            tz = tz * tz * (3f - 2f * tz);
            return Mathf.Lerp(
                Mathf.Lerp(Hash(x0, z0, salt), Hash(x0 + 1, z0, salt), tx),
                Mathf.Lerp(Hash(x0, z0 + 1, salt), Hash(x0 + 1, z0 + 1, salt), tx), tz);
        }

        // ── 그리기 ───────────────────────────────────────────────────────────

        private sealed class ForestDecorDriver : MonoBehaviour
        {
            private const float StructureScanInterval = 1f;
            private const float StructureScanRadius = 24f;
            private const int BigLeafMaterial = 4;

            private readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
            private readonly HashSet<Collider> clearedStructures = new HashSet<Collider>();
            private readonly Material[] materials = new Material[6]; // 층마다 하나, 끝의 둘은 큰 잎(낮은 층, 중간 층)
            private Camera targetCamera;
            private Vector3 selectedPosition = Vector3.one * float.MaxValue;
            private Vector3 selectedForward;
            private float selectedFov;
            private float nextStructureScan;
            private int assetProbeFrame = -1;
            private int fadeVersion;     // 재질의 사라지는 거리를 맞춘 그래픽 단계

            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
            private static void Bootstrap()
            {
                SceneManager.sceneLoaded += (scene, mode) =>
                {
                    if (FindAnyObjectByType<ForestDecorDriver>() == null)
                        new GameObject("ForestDecorDriver").AddComponent<ForestDecorDriver>();
                };
            }

            private void LateUpdate()
            {
                for (int i = islands.Count - 1; i >= 0; i--)
                {
                    if (islands[i].root == null)
                    {
                        islands.RemoveAt(i);
                        selectionDirty = true;
                    }
                }
                if (islands.Count == 0)
                    return;
                bool ready = EnsureAssets();
                if (targetCamera == null)
                    targetCamera = Camera.main;
                if (targetCamera == null)
                    return;

                if (ready && fadeVersion != GraphicsLevel.Version)
                {
                    fadeVersion = GraphicsLevel.Version;
                    selectionDirty = true;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        if (materials[i].HasProperty("_FadeEnd")) // 소품 재질에는 없다
                            materials[i].SetFloat("_FadeEnd", CullDistance[i % BigLeafMaterial] * GraphicsLevel.PlantReach);
                    }
                }

                Transform view = targetCamera.transform;
                selectionDirty |= ForestCanopy.Refresh(view.position);
                if (ready)
                    PlantNear(view.position);
                ClearStructures(view.position);

                if (selectionDirty || (view.position - selectedPosition).sqrMagnitude > 1f
                    || Vector3.Dot(view.forward, selectedForward) < 0.9962f // 5도
                    || Mathf.Abs(targetCamera.fieldOfView - selectedFov) > 2f)
                    Select(view.position, view.forward);
                ForestCanopy.Draw(view.position);
                if (ready)
                    Draw(view.position);
            }

            /// <summary>모델과 머티리얼을 찾는다. 실패를 굳히지 않고 1초쯤 뒤에 다시 찾는다.</summary>
            private bool EnsureAssets()
            {
                bool ready = true;
                foreach (Species species in AllSpecies)
                    ready &= species.near != null;
                for (int i = 0; i < materials.Length; i++)
                    ready &= materials[i] != null;
                ready &= stoneMaterial != null;
                if (ready)
                    return true;
                if (assetProbeFrame >= 0 && Time.frameCount - assetProbeFrame < 60)
                    return false;

                assetProbeFrame = Time.frameCount;
                materials[(int)Layer.Low] = FoliageAtlas.Get("decor_low", new Color(1.08f, 1.10f, 0.96f), 1.2f, 0.035f, 0.75f, CullDistance[0], 0.45f);
                materials[(int)Layer.Mid] = FoliageAtlas.Get("decor_mid", new Color(1.06f, 1.08f, 0.96f), 1.6f, 0.05f, 0.80f, CullDistance[1], 0.7f);
                materials[(int)Layer.Vine] = FoliageAtlas.Get("decor_vine", new Color(1.25f, 1.28f, 1.10f), 1f, 0f, 0.70f, CullDistance[2]);

                materials[(int)Layer.Prop] = GetPropMaterial();
                materials[BigLeafMaterial + (int)Layer.Low] = FoliageAtlas.Get("big_low", new Color(1.06f, 1.08f, 0.98f), 0.9f, 0.025f, 0.70f, CullDistance[0], 0.3f, "bigleaf_atlas");
                materials[BigLeafMaterial + (int)Layer.Mid] = FoliageAtlas.Get("big_mid", new Color(1.04f, 1.07f, 0.98f), 1.8f, 0.045f, 0.80f, CullDistance[1], 0.6f, "bigleaf_atlas");

                // 키 큰 바닥 식물은 눈앞 3m부터 옅어진다. 싸울 때 잎이 상대를 가리지 않게 한다.
                foreach (int tall in new[] { (int)Layer.Mid, BigLeafMaterial + (int)Layer.Mid })
                {
                    if (materials[tall] != null)
                        materials[tall].SetFloat("_NearFade", 3f);
                }

                ready = GetStoneMaterial() != null;
                foreach (Material material in materials)
                    ready &= material != null;
                foreach (Species species in AllSpecies)
                {
                    if (species.near == null)
                        species.near = LoadMesh("Models/" + species.model);
                    if (species.far == null)
                        species.far = LoadMesh("Models/" + species.model + "_lod1");
                    ready &= species.near != null;
                }
                return ready;
            }

            private static Mesh LoadMesh(string path)
            {
                var prefab = Resources.Load<GameObject>(path);
                var filter = prefab != null ? prefab.GetComponentInChildren<MeshFilter>(true) : null;
                return filter != null ? filter.sharedMesh : null;
            }

            /// <summary>가까운 구역부터 정해진 시간만큼 심는다.</summary>
            private void PlantNear(Vector3 eye)
            {
                watch.Restart();
                foreach (Island island in islands)
                {
                    if (!island.root.gameObject.activeInHierarchy || !ForestCanopy.IsSettled(island.root))
                        continue;
                    float dx = eye.x - island.center.x, dz = eye.z - island.center.z;
                    float limit = island.radius + PlantDistance;
                    if (dx * dx + dz * dz > limit * limit)
                        continue;
                    if (island.ground == null)
                        island.ground = island.root.GetComponent<MeshCollider>();
                    if (island.ground == null)
                        continue;

                    int cx = Mathf.FloorToInt(dx / CellSize), cz = Mathf.FloorToInt(dz / CellSize);
                    int rings = Mathf.CeilToInt(PlantDistance / CellSize);
                    for (int ring = 0; ring <= rings; ring++)
                    {
                        for (int oz = -ring; oz <= ring; oz++)
                        {
                            // 고리의 테두리만 훑는다
                            int stride = Mathf.Abs(oz) == ring ? 1 : Mathf.Max(1, ring * 2);
                            for (int ox = -ring; ox <= ring; ox += stride)
                            {
                                long key = PatchKey(cx + ox, cz + oz);
                                if (island.patches.ContainsKey(key))
                                    continue;
                                Patch patch = PlantPatch(island, cx + ox, cz + oz);
                                island.patches[key] = patch;
                                selectionDirty |= patch.plants.Count > 0;
                                if (watch.Elapsed.TotalMilliseconds > PlantMilliseconds)
                                    return;
                            }
                        }
                    }
                }
            }

            /// <summary>카메라 둘레에 새로 지은 건물이 있으면 그 자리의 식물을 뽑는다.</summary>
            private void ClearStructures(Vector3 eye)
            {
                if (Time.time < nextStructureScan)
                    return;
                nextStructureScan = Time.time + StructureScanInterval;
                clearedStructures.RemoveWhere(c => c == null);

                int count;
                do
                {
                    count = Physics.OverlapSphereNonAlloc(eye, StructureScanRadius, overlap, ~0, QueryTriggerInteraction.Ignore);
                }
                while (GrowOverlap(count));
                for (int i = 0; i < count; i++)
                {
                    Collider collider = overlap[i];
                    overlap[i] = null;
                    if (collider == null || !IsStructure(collider.name) || !clearedStructures.Add(collider))
                        continue;

                    Bounds b = collider.bounds;
                    foreach (Island island in islands)
                    {
                        float limit = island.radius + 10f;
                        Vector3 d = b.center - island.center;
                        if (d.x * d.x + d.z * d.z > limit * limit)
                            continue;
                        AddClearBox(island, new ClearBox
                        {
                            center = b.center,
                            inverse = Quaternion.identity,
                            half = new Vector3(b.extents.x + 0.35f, b.extents.y + 3f, b.extents.z + 0.35f),
                        }, 0f);
                    }
                }
            }

            /// <summary>보이는 식물을 종류와 거리별 묶음에 담는다. 등 뒤의 식물은 8m 안쪽만 남긴다.</summary>
            private void Select(Vector3 eye, Vector3 forward)
            {
                selectionDirty = false;
                selectedPosition = eye;
                selectedForward = forward;
                selectedFov = targetCamera.fieldOfView;
                foreach (Species species in AllSpecies)
                {
                    foreach (Bucket bucket in species.buckets)
                        bucket.count = 0;
                }

                // 화면 대각선의 절반에 다시 고르기 전까지 돌 수 있는 각과 식물 크기만큼 여유를 더한다.
                float tan = Mathf.Tan(targetCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float cone = Mathf.Cos(Mathf.Min(170f, Mathf.Atan(tan * Mathf.Sqrt(1f + targetCamera.aspect * targetCamera.aspect)) * Mathf.Rad2Deg + 16f) * Mathf.Deg2Rad);

                ForestCanopy.Select(eye, forward, cone);
                float reach = GraphicsLevel.PlantReach;
                foreach (Island island in islands)
                {
                    if (!island.root.gameObject.activeInHierarchy)
                        continue;
                    foreach (Patch patch in island.patches.Values)
                    {
                        if (patch.plants.Count == 0 || patch.bounds.SqrDistance(eye) > CullDistance[1] * CullDistance[1] * reach * reach)
                            continue;
                        foreach (Plant plant in patch.plants)
                        {
                            Species species = AllSpecies[plant.species];
                            int layer = (int)species.layer;
                            float x = plant.matrix.m03 - eye.x, y = plant.matrix.m13 - eye.y, z = plant.matrix.m23 - eye.z;
                            float distance = Mathf.Sqrt(x * x + y * y + z * z);
                            if (distance > CullDistance[layer] * reach)
                                continue;
                            if (distance > 8f && x * forward.x + y * forward.y + z * forward.z < cone * distance)
                                continue;

                            int bucket = distance > NearDistance[layer] * reach && species.far != null ? 2
                                : species.layer == Layer.Mid && distance < ShadowDistance * reach ? 0 : 1;
                            species.buckets[bucket].Add(plant.matrix);
                        }
                    }
                }
            }

            private void Draw(Vector3 eye)
            {
                var bounds = new Bounds(eye, Vector3.one * (CullDistance[1] * 2f + 10f));
                foreach (Species species in AllSpecies)
                {
                    for (int b = 0; b < species.buckets.Length; b++)
                    {
                        Bucket bucket = species.buckets[b];
                        if (bucket.count == 0)
                            continue;
                        var rparams = new RenderParams(species.stone ? GetStoneMaterial() : materials[(species.bigLeaf ? BigLeafMaterial : 0) + (int)species.layer])
                        {
                            worldBounds = bounds,
                            shadowCastingMode = b == 0 ? ShadowCastingMode.On : ShadowCastingMode.Off,
                            receiveShadows = true,
                        };
                        Mesh mesh = b == 2 ? species.far : species.near;
                        for (int start = 0; start < bucket.count; start += BatchSize)
                            Graphics.RenderMeshInstanced(rparams, mesh, 0, bucket.items, Mathf.Min(BatchSize, bucket.count - start), start);
                    }
                }
            }
        }
    }
}
