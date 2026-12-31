using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MakeGame.Systems
{
    /// <summary>
    /// 숲의 지붕을 이루는 큰 나무를 그린다. 자리는 ForestField가 정하고, 섬을 만들 때 한꺼번에 등록한다.
    ///
    /// 섬 하나에 수백 그루라 그루마다 오브젝트를 두지 않는다. 종류와 거리별로 모아 인스턴싱하므로 나무가 아무리
    /// 많아도 드로우 수는 거의 그대로다. 줄기 충돌체는 카메라가 다가간 구역에만 만든다(ForestDecor가 구역을
    /// 심을 때 부른다). 그 오브젝트의 이름은 다른 초목과 같은 규약(Veg_)을 따른다.
    /// </summary>
    public static class ForestCanopy
    {
        /// <summary>나무 한 종류의 모델. foliage가 없으면 trunk 메시의 서브메시 1번이 잎이다.</summary>
        public sealed class Model
        {
            public Mesh trunk, foliage, farTrunk, farFoliage;
            public Material bark, leaves;
            public float height;
            public float trunkRadius;
            internal readonly Bucket[] buckets = { new Bucket(), new Bucket(), new Bucket(), new Bucket(), new Bucket() };
        }

        internal sealed class Bucket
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

        public struct Tree
        {
            public Matrix4x4 matrix;
            public Vector3 position;
            public float height;
            public byte kind;
        }

        private sealed class Island
        {
            public Transform root;
            public Collider ground;
            public Vector3 center;
            public float radius;
            public List<Tree> trees;
            public bool cleared;
            public readonly Dictionary<Vector3, GameObject> trunks = new Dictionary<Vector3, GameObject>(); // 나무 자리로 찾는다
        }

        // 묶음: 0 = 가까운 판과 그 그림자, 1 = 가까운 판(그림자는 4번이 맡는다), 2 = 먼 판과 그림자,
        // 3 = 먼 판, 4 = 먼 판으로 그림자만. 그림자를 먼 판으로 그려 삼각형을 다섯에 하나로 줄인다.
        private const float DetailedShadowDistance = 26f;
        private const float NearDistance = 60f;
        private const float ShadowDistance = 150f;
        private const float CullDistance = 650f;
        private const float BehindShadowDistance = 45f;
        // 낮음 단계: 먼 판을 일찍 쓰고, 그림자는 Low_RPAsset의 그림자 거리(90m)까지만 만든다.
        private const float LowNearDistance = 30f;
        private const float LowShadowDistance = 90f;
        private const float LowBehindShadowDistance = 25f;
        private const float CrownRadius = 9f;
        private const float NodeClearance = 1.6f;
        private const int BatchSize = 511;

        private static readonly List<Island> islands = new List<Island>();
        private static readonly Collider[] overlap = new Collider[16];
        private static readonly List<Vector3> nodeSpots = new List<Vector3>();
        private static Model[] models;

        // 아직 로그로 남기지 않은 섬들의 합계
        private static int pendingIslands, pendingTrees;
        private static double pendingMilliseconds;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            islands.Clear();
            models = null;
            pendingIslands = pendingTrees = 0;
            pendingMilliseconds = 0;
        }

        /// <summary>섬 하나의 나무를 등록한다. kinds는 ForestField의 종류 번호 순서다.</summary>
        /// <param name="milliseconds">나무 자리를 정하는 데 걸린 시간. 섬 전체를 합쳐 로그 한 줄로 남긴다.</param>
        public static void Register(GameObject islandObject, float radius, List<Tree> trees, Model[] kinds,
            double milliseconds)
        {
            for (int i = islands.Count - 1; i >= 0; i--)
            {
                if (islands[i].root == null || islands[i].root == islandObject.transform)
                    islands.RemoveAt(i);
            }
            models = kinds;
            pendingIslands++;
            pendingTrees += trees.Count;
            pendingMilliseconds += milliseconds;
            islands.Add(new Island
            {
                root = islandObject.transform,
                center = islandObject.transform.position,
                radius = radius,
                trees = trees,
            });
        }

        /// <summary>등록된 섬의 나무들. 없으면 null이다.</summary>
        internal static List<Tree> TreesOf(Transform islandRoot)
        {
            return Find(islandRoot)?.trees;
        }

        private static Island Find(Transform islandRoot)
        {
            foreach (Island island in islands)
            {
                if (island.root == islandRoot)
                    return island;
            }
            return null;
        }

        /// <summary>겹친 나무를 다 걸러 냈는가. 그 전에 줄기를 만들면 그 줄기가 자기 나무를 밀어낸다.</summary>
        internal static bool IsSettled(Transform islandRoot)
        {
            Island island = Find(islandRoot);
            return island == null || island.cleared;
        }

        /// <summary>
        /// 회전한 상자(위에서 본 자리)에서 margin 안에 선 나무를 줄기 충돌체와 함께 없앤다.
        /// 없앤 나무는 removed에 담는다(덩굴을 함께 걷는 데 쓴다).
        /// </summary>
        internal static void RemoveInBox(Transform islandRoot, Vector3 center, Quaternion inverse, Vector3 half,
            float margin, List<Tree> removed)
        {
            Island island = Find(islandRoot);
            if (island == null)
                return;
            for (int i = island.trees.Count - 1; i >= 0; i--)
            {
                Tree tree = island.trees[i];
                Vector3 offset = tree.position - center;
                offset.y = 0f;
                Vector3 local = inverse * offset;
                if (Mathf.Abs(local.x) > half.x + margin || Mathf.Abs(local.z) > half.z + margin)
                    continue;

                island.trees.RemoveAt(i);
                removed.Add(tree);
                if (island.trunks.TryGetValue(tree.position, out GameObject trunk))
                {
                    island.trunks.Remove(tree.position);
                    if (trunk != null)
                    {
                        trunk.SetActive(false); // Destroy는 프레임 끝에 일어나므로 충돌은 바로 끈다
                        UnityEngine.Object.Destroy(trunk);
                    }
                }
            }
        }

        /// <summary>줄기 충돌체를 만든다. 섬의 자식이라 섬이 사라질 때 함께 사라진다.</summary>
        internal static void AddTrunk(Transform islandRoot, in Tree tree)
        {
            float scale = tree.height / models[tree.kind].height;
            var trunk = new GameObject(tree.kind >= ForestField.FirstPalm ? "Veg_Palm" : "Veg_Tree");
            trunk.transform.SetParent(islandRoot, false);
            trunk.transform.position = tree.position;
            var blocker = trunk.AddComponent<CapsuleCollider>();
            blocker.direction = 1;
            blocker.radius = models[tree.kind].trunkRadius * scale;
            blocker.height = tree.height * 0.6f;
            blocker.center = new Vector3(0f, tree.height * 0.3f, 0f);
            Island island = Find(islandRoot);
            if (island != null)
                island.trunks[tree.position] = trunk;
        }

        /// <summary>
        /// 다른 물건과 겹친 나무를 한 번 걸러 낸다. 채집물, 바위, 동굴, 지어 둔 건물은 나무보다 나중에 생기므로
        /// 등록할 때는 알 수 없다. 나무를 심은 뒤 처음 그리기 직전에 섬 하나씩 한다.
        /// </summary>
        private static void ClearBlocked(Island island)
        {
            island.cleared = true;
            if (island.ground == null)
                island.ground = island.root.GetComponent<MeshCollider>();

            // 캐 간 뒤 다시 나기를 기다리는 채집물은 꺼져 있어 물리로는 보이지 않으므로 목록에서 찾는다.
            nodeSpots.Clear();
            foreach (ResourceNode node in UnityEngine.Object.FindObjectsByType<ResourceNode>(FindObjectsInactive.Include))
            {
                Vector3 offset = node.transform.position - island.center;
                if (offset.x * offset.x + offset.z * offset.z < island.radius * island.radius)
                    nodeSpots.Add(node.transform.position);
            }

            island.trees.RemoveAll(tree =>
            {
                Vector3 p = tree.position;
                foreach (Vector3 node in nodeSpots)
                {
                    float dx = node.x - p.x, dz = node.z - p.z;
                    if (dx * dx + dz * dz < NodeClearance * NodeClearance)
                        return true;
                }
                int count = Physics.OverlapCapsuleNonAlloc(p + Vector3.up * 1.2f, p + Vector3.up * 2.4f, 1.3f, overlap, ~0,
                    QueryTriggerInteraction.Collide);
                bool blocked = false;
                for (int i = 0; i < count; i++)
                {
                    Collider other = overlap[i];
                    overlap[i] = null;
                    if (other == null || other == island.ground)
                        continue;
                    bool node = other.name.StartsWith("Resource_");
                    // 움직이는 것(사람, 짐승)과 덤불은 나무를 밀어내지 않는다.
                    if (!node && (other.isTrigger || other is CharacterController || other.attachedRigidbody != null
                        || other.name.StartsWith("Veg_Bush")))
                        continue;
                    blocked = true;
                }
                return blocked;
            });
        }

        /// <summary>사라진 섬을 버리고 새 섬을 가까운 것부터 한 프레임에 하나씩 정리한다. 바뀐 것이 있으면 true다.</summary>
        internal static bool Refresh(Vector3 eye)
        {
            if (pendingIslands > 0)
            {
                Debug.Log($"[ForestCanopy] 섬 {pendingIslands}개 / 나무 {pendingTrees}그루 / 자리 계산 합계 {pendingMilliseconds:F0}ms");
                pendingIslands = pendingTrees = 0;
                pendingMilliseconds = 0;
            }

            bool changed = false;
            for (int i = islands.Count - 1; i >= 0; i--)
            {
                if (islands[i].root == null)
                {
                    islands.RemoveAt(i);
                    changed = true;
                }
            }
            Island next = null;
            float nearest = float.MaxValue;
            foreach (Island island in islands)
            {
                float distance = (island.center - eye).sqrMagnitude;
                if (island.cleared || distance >= nearest)
                    continue;
                nearest = distance;
                next = island;
            }
            if (next == null)
                return changed;
            ClearBlocked(next);
            return true;
        }

        /// <summary>보이는 나무를 묶음에 담는다. coneCos는 보이는 원뿔의 코사인이다.</summary>
        internal static void Select(Vector3 eye, Vector3 forward, float coneCos)
        {
            if (models == null)
                return;
            foreach (Model model in models)
            {
                foreach (Bucket bucket in model.buckets)
                    bucket.count = 0;
            }

            bool low = GraphicsLevel.Low;
            float detailedShadow = low ? 0f : DetailedShadowDistance, near = low ? LowNearDistance : NearDistance;
            float shadow = low ? LowShadowDistance : ShadowDistance, behind = low ? LowBehindShadowDistance : BehindShadowDistance;
            foreach (Island island in islands)
            {
                float dx = island.center.x - eye.x, dz = island.center.z - eye.z;
                float limit = CullDistance + island.radius;
                if (!island.root.gameObject.activeInHierarchy || dx * dx + dz * dz > limit * limit)
                    continue;

                foreach (Tree tree in island.trees)
                {
                    float x = tree.position.x - eye.x, y = tree.position.y + tree.height * 0.6f - eye.y, z = tree.position.z - eye.z;
                    float distance = Mathf.Sqrt(x * x + y * y + z * z);
                    if (distance > CullDistance)
                        continue;

                    Bucket[] buckets = models[tree.kind].buckets;
                    bool visible = x * forward.x + y * forward.y + z * forward.z > coneCos * distance - CrownRadius;
                    if (!visible)
                    {
                        if (distance < behind)
                            buckets[4].Add(tree.matrix);
                    }
                    else if (distance < detailedShadow)
                        buckets[0].Add(tree.matrix);
                    else if (distance < near)
                    {
                        buckets[1].Add(tree.matrix);
                        buckets[4].Add(tree.matrix);
                    }
                    else
                        buckets[distance < shadow ? 2 : 3].Add(tree.matrix);
                }
            }
        }

        internal static void Draw(Vector3 eye)
        {
            if (models == null)
                return;
            foreach (Model model in models)
            {
                for (int b = 0; b < model.buckets.Length; b++)
                {
                    Bucket bucket = model.buckets[b];
                    if (bucket.count == 0)
                        continue;

                    bool far = b >= 2 && model.farTrunk != null;
                    Mesh trunk = far ? model.farTrunk : model.trunk;
                    Mesh foliage = far ? model.farFoliage : model.foliage;
                    ShadowCastingMode shadows = b == 4 ? ShadowCastingMode.ShadowsOnly
                        : b == 0 || b == 2 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                    float reach = b == 3 ? CullDistance : b == 2 ? ShadowDistance : NearDistance;
                    var bounds = new Bounds(eye, Vector3.one * (reach + 20f) * 2f);

                    DrawPart(trunk, 0, model.bark, bucket, shadows, bounds);
                    if (foliage != null)
                        DrawPart(foliage, 0, model.leaves, bucket, shadows, bounds);
                    else if (trunk.subMeshCount > 1)
                        DrawPart(trunk, 1, model.leaves, bucket, shadows, bounds);
                }
            }
        }

        private static void DrawPart(Mesh mesh, int subMesh, Material material, Bucket bucket, ShadowCastingMode shadows, Bounds bounds)
        {
            var rparams = new RenderParams(material)
            {
                worldBounds = bounds,
                shadowCastingMode = shadows,
                receiveShadows = true,
            };
            for (int start = 0; start < bucket.count; start += BatchSize)
                Graphics.RenderMeshInstanced(rparams, mesh, subMesh, bucket.items, Mathf.Min(BatchSize, bucket.count - start), start);
        }
    }
}
