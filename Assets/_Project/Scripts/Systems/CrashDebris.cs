using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 여객기 잔해 둘레에 흩어진 짐, 좌석, 파편. 뒤질 수 없고 저장하지 않는다. 얇은 외피 조각 말고는 몸이 부딪힌다.
    /// 자리는 고정된 수열과 실제 지면으로 정하므로(게임 난수 소비 없음) 섬 모양이 바뀌어도 땅 위에 놓인다.
    /// 잔해의 자식이라 월드를 다시 만들면 함께 사라지고, 오프닝이 잔해를 가리고 드러낼 때도 함께 움직인다.
    /// 플레이어가 그 자리에 건축물을 지으면 치운다.
    /// </summary>
    public class CrashDebris : MonoBehaviour
    {
        private const int Count = 64;
        private const float MaxSlope = 32f;
        // 깨어나는 자리와 시작용 자원 둘레. 정해 둔 세 개 말고는 놓지 않는다.
        private const float StartClearance = 11f;
        // 잔해 기준 좌표(+Z = 기수 = 섬 안쪽). 끌려온 자국을 따라 길게, 기수 앞쪽으로 더 멀리 튀어 나간다.
        private const float NearZ = -17f;
        private const float FarZ = 36f;
        private static float FuselageX => 2.8f * AirlinerWreck.Side; // 모델이 뒤집혀 들어오면 함께 뒤집는다
        // 동체가 끊어진 자리. 절반 넘는 물건을 여기서 쏟아져 나온 것처럼 모은다.
        private static float BreakX => -0.5f * AirlinerWreck.Side;
        private const float BreakZ = -2f;
        private const float BreakRadius = 11f;

        private sealed class Kind
        {
            public string model;
            public string[] parts;
            public Color[][] palettes;
            public string texture;
            public int weight;
            public float radius;
            /// <summary>가장 작은 크기 비율. 찢긴 외피만 제각각이고 나머지는 원래 크기다.</summary>
            public float minScale = 1f;
            /// <summary>0보다 크면 셋 중 둘은 뒤로 넘어뜨리고 이만큼 들어 올린다.</summary>
            public float tipLift;
            /// <summary>색을 고르는 폭. 색 개수보다 작으면 마지막 색이 그만큼 드물게 나온다. 0이면 고르게.</summary>
            public float paletteSpan;
            public Mesh merged;
            public Mesh[] meshes;
        }

        private static readonly Color Dark = new Color(0.16f, 0.17f, 0.18f);
        private static readonly Color Metal = new Color(0.60f, 0.62f, 0.65f);
        private static readonly Color Navy = new Color(0.13f, 0.20f, 0.36f);
        private static readonly Color Skin = new Color(0.90f, 0.91f, 0.92f);
        private static readonly Color Sooty = new Color(0.36f, 0.35f, 0.34f);
        private static readonly Color Dusty = new Color(0.74f, 0.71f, 0.65f);
        private static readonly Color SootyRed = new Color(0.30f, 0.09f, 0.08f);
        private static readonly Color Red = new Color(0.68f, 0.13f, 0.11f);

        private readonly List<GameObject> pieces = new List<GameObject>();
        private static readonly Collider[] hits = new Collider[24];

        private struct Footprint
        {
            public GameObject piece;
            public Vector2 at;
            public float radius;
        }

        // 짐승이 좌석이나 바퀴 속에 서지 않도록 놓인 자리를 알려 준다.
        private static readonly List<Footprint> footprints = new List<Footprint>();
        private static CrashDebris footprintOwner;
        private static Vector2 footprintCenter;
        private const float FootprintReach = 60f;

        /// <summary>물건을 새로 흩어 놓을 때마다 커지는 번호. 이미 서 있던 짐승이 한 번 비켜서는 데 쓴다.</summary>
        public static int LayoutVersion { get; private set; }

        /// <summary>도메인 리로드를 끈 에디터에서 이전 실행의 자리가 남지 않게 한다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            footprints.Clear();
            footprintOwner = null;
            LayoutVersion = 0;
        }

        /// <summary>그 자리에 몸을 두면 흩어진 물건과 겹치는가. 높이는 보지 않는다.</summary>
        public static bool Overlaps(Vector3 position, float clearance)
        {
            var at = new Vector2(position.x, position.z);
            if (footprints.Count == 0 || (at - footprintCenter).sqrMagnitude > FootprintReach * FootprintReach)
                return false;
            for (int i = 0; i < footprints.Count; i++)
            {
                float reach = footprints[i].radius + clearance;
                if ((footprints[i].at - at).sqrMagnitude < reach * reach && footprints[i].piece != null)
                    return true;
            }
            return false;
        }

        private void OnDestroy()
        {
            if (footprintOwner != this)
                return;
            footprints.Clear();
            footprintOwner = null;
        }

        /// <summary>종류 표. parts의 순서는 crash_debris.py의 오브젝트 순서(= 서브메시 순서)와 같아야 한다.</summary>
        private static Kind[] CreateKinds()
        {
            return new[]
            {
                new Kind { model = "crash_suitcase_a", parts = new[] { "case_shell", "case_trim" }, weight = 8, radius = 0.45f, paletteSpan = 3.25f,
                    palettes = new[]
                    {
                        new[] { new Color(0.62f, 0.14f, 0.12f), Dark }, new[] { new Color(0.15f, 0.36f, 0.42f), Dark },
                        new[] { new Color(0.22f, 0.23f, 0.26f), Metal }, new[] { new Color(0.58f, 0.46f, 0.24f), Dark },
                    } },
                new Kind { model = "crash_seats_a", parts = new[] { "seat_cloth", "seat_frame" }, weight = 4, radius = 0.7f, tipLift = 0.28f,
                    palettes = new[] { new[] { Navy, Dark } } },
                new Kind { model = "crash_opencase_a", parts = new[] { "case_shell", "case_clothes" }, weight = 3, radius = 0.8f,
                    palettes = new[]
                    {
                        new[] { new Color(0.44f, 0.29f, 0.17f), new Color(0.80f, 0.77f, 0.70f) },
                        new[] { new Color(0.17f, 0.25f, 0.42f), new Color(0.70f, 0.42f, 0.30f) },
                    } },
                new Kind { model = "crash_duffel_a", parts = new[] { "bag_cloth", "bag_strap" }, weight = 3, radius = 0.4f,
                    palettes = new[] { new[] { new Color(0.30f, 0.34f, 0.20f), Dark }, new[] { new Color(0.56f, 0.36f, 0.16f), Dark } } },
                new Kind { model = "crash_panel_a", parts = new[] { "panel_skin", "panel_ribs", "panel_stripe" }, texture = "metal", weight = 4, radius = 1.3f, minScale = 0.4f,
                    palettes = new[] { new[] { Skin, Dark, Red }, new[] { Sooty, Dark, SootyRed }, new[] { Dusty, Dark, Red } } },
                new Kind { model = "crash_cart_a", parts = new[] { "cart_body", "cart_dark" }, texture = "metal", weight = 1, radius = 0.6f,
                    palettes = new[] { new[] { Metal, Dark } } },
                new Kind { model = "crash_wheel_a", parts = new[] { "wheel_tyre", "wheel_metal" }, weight = 1, radius = 0.6f,
                    palettes = new[] { new[] { new Color(0.10f, 0.10f, 0.11f), Metal } } },
            };
        }

        /// <summary>
        /// 잔해와 나무, 자원이 자리를 잡고 충돌체가 생긴 뒤에 놓아야 겹치지 않으므로 두 프레임 기다린다.
        /// 모델 임포트가 늦어 못 찾은 종류는 건너뛴다.
        /// </summary>
        private IEnumerator Start()
        {
            yield return null;
            yield return null;
            Physics.SyncTransforms();
            WreckKnife.Place(transform, SmokePoint);
            Physics.SyncTransforms(); // 칼이 든 가방 위에 다른 짐이 겹치지 않게 한다
            Scatter();
            yield return ClearUnderBuildings();
        }

        private void Scatter()
        {
            var deck = new List<Kind>();
            foreach (Kind kind in CreateKinds())
            {
                kind.meshes = new Mesh[kind.parts.Length];
                ResourceVisualLibrary.TryLoadMultiPartModel("Models/" + kind.model, kind.parts, kind.meshes, ref kind.merged);
                if (!ResourceVisualLibrary.IsMultiPartModelComplete(kind.merged, kind.meshes))
                    continue;
                for (int i = 0; i < kind.weight; i++)
                    deck.Add(kind);
            }
            if (deck.Count == 0)
                return;

            footprints.Clear();
            footprintOwner = this;
            footprintCenter = new Vector2(transform.position.x, transform.position.z);
            var root = new GameObject("CrashDebris").transform;
            root.SetParent(transform, false);
            // 첫 화면 양쪽 아래 구석에 걸리는 물건. 가운데는 걸어 나갈 자리라 비운다.
            // 시작용 자원(정면과 좌우 24도 안, 5.6~8m)과는 1.5m 넘게 띄운다.
            if (StartSpot.TryGet(out Vector3 start))
            {
                PlaceByStart(root, deck, start, "crash_seats_a", -38f, 3.6f, 300);
                PlaceByStart(root, deck, start, "crash_panel_a", 42f, 3.4f, 311);
                PlaceByStart(root, deck, start, "crash_suitcase_a", 10f, 11.5f, 302);
            }
            // 자리가 막힌 후보를 버리고도 Count개가 되도록 넉넉히 시도한다.
            for (int i = 0; i < Count * 4 && pieces.Count < Count; i++)
            {
                Kind kind = deck[(i * 7 + i / deck.Count) % deck.Count];
                float along = Fraction(i * 0.7548777f + 0.13f);
                float across = Fraction(i * 0.5698403f + 0.41f) * 2f - 1f;
                if (i % 5 < 3)
                {
                    float angle = across * Mathf.PI;
                    float reach = BreakRadius * Mathf.Sqrt(along);
                    TryPlace(root, kind, new Vector3(BreakX + Mathf.Sin(angle) * reach, 0f, BreakZ + Mathf.Cos(angle) * reach), i);
                    continue;
                }
                float z = Mathf.Lerp(NearZ, FarZ, along);
                float spread = Mathf.Lerp(11f, 17f, along);
                // 가운데일수록 촘촘하고 바깥일수록 드물다.
                float x = FuselageX + across * Mathf.Abs(across) * spread + Mathf.Sign(across) * 1.6f;
                TryPlace(root, kind, new Vector3(x, 0f, z), i);
            }
            LayoutVersion++;
        }

        private void PlaceByStart(Transform root, List<Kind> deck, Vector3 start, string model, float side, float distance, int index)
        {
            Kind kind = deck.Find(item => item.model == model);
            if (kind != null)
                TryPlace(root, kind, transform.InverseTransformPoint(StartSpot.Ahead(start, side, distance)), index);
        }

        /// <summary>동체가 끊어져 연기가 오르는 자리(월드, 지면 높이).</summary>
        public Vector3 SmokePoint => transform.TransformPoint(new Vector3(FuselageX, 0f, -1f));

        private void TryPlace(Transform root, Kind kind, Vector3 local, int index)
        {
            float scale = Mathf.Lerp(kind.minScale, 1f, Fraction(index * 0.618034f));
            float radius = kind.radius * scale;
            Vector3 flat = transform.TransformPoint(local);
            Vector3 ground = TerrainSampler.SnapToGround(new Vector3(flat.x, 0f, flat.z));
            if (ground.y < 0.15f) // 바다이거나 지형이 없는 곳
                return;

            const float Reach = 0.6f;
            float right = TerrainSampler.SnapToGround(new Vector3(flat.x + Reach, 0f, flat.z)).y;
            float left = TerrainSampler.SnapToGround(new Vector3(flat.x - Reach, 0f, flat.z)).y;
            float front = TerrainSampler.SnapToGround(new Vector3(flat.x, 0f, flat.z + Reach)).y;
            float back = TerrainSampler.SnapToGround(new Vector3(flat.x, 0f, flat.z - Reach)).y;
            var normal = new Vector3(left - right, Reach * 2f, back - front).normalized;
            if (Vector3.Angle(normal, Vector3.up) > MaxSlope || Blocked(ground, radius))
                return;
            if (index < Count * 4 && StartSpot.IsNear(ground, StartClearance))
                return;
            foreach (GameObject other in pieces) // 서로 파고들지 않게
            {
                if ((other.transform.position - ground).sqrMagnitude < (radius + 0.5f) * (radius + 0.5f))
                    return;
            }

            var piece = new GameObject(kind.model);
            piece.transform.SetParent(root, false);
            // 비탈을 따라 눕히고 제각각 돌린 뒤 살짝 기울여 모래에 박힌 것처럼 묻는다.
            Quaternion lie = Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, index * 137.5f, 0f)
                * Quaternion.Euler(7f * Mathf.Sin(index * 2.1f), 0f, 9f * Mathf.Sin(index * 3.7f));
            float lift = -0.03f - radius * 0.05f;
            if (kind.tipLift > 0f && index % 3 != 0)
            {
                lie *= Quaternion.Euler(-82f, 0f, 0f);
                lift += kind.tipLift;
            }
            piece.transform.SetPositionAndRotation(ground + normal * lift, lie);
            piece.transform.localScale = Vector3.one * scale;

            Color[] palette = kind.palettes[Mathf.FloorToInt(Fraction(index * 0.4142136f)
                * (kind.paletteSpan > 0f ? kind.paletteSpan : kind.palettes.Length))];
            var materials = new Material[palette.Length];
            for (int i = 0; i < palette.Length; i++)
                materials[i] = ResourceVisualLibrary.GetMaterial(palette[i], kind.texture ?? "noise");
            ResourceVisualLibrary.BuildMultiPartVisual(piece.transform, kind.model, kind.merged, kind.parts, kind.meshes, materials);

            // 얇은 외피 조각은 밟고 지나가고, 부피가 있는 물건은 막는다. 모서리에 걸리지 않게 보이는 크기보다 조금 작게 둔다.
            if (kind.model != "crash_panel_a")
            {
                Bounds size = (kind.merged != null ? kind.merged : kind.meshes[0]).bounds;
                for (int i = 1; kind.merged == null && i < kind.meshes.Length; i++)
                    size.Encapsulate(kind.meshes[i].bounds);
                var box = piece.AddComponent<BoxCollider>();
                box.center = size.center;
                box.size = size.size * 0.86f;
            }

            // 멀리서는 그리지 않는다. 작은 가방은 약 40m, 외피 조각은 약 110m까지 보인다.
            var group = piece.AddComponent<LODGroup>();
            group.SetLODs(new[] { new LOD(0.014f, piece.GetComponentsInChildren<Renderer>()) });
            group.RecalculateBounds();
            pieces.Add(piece);
            footprints.Add(new Footprint { piece = piece, at = new Vector2(ground.x, ground.z), radius = radius });
        }

        /// <summary>잔해, 나무, 자원, 플레이어처럼 지형이 아닌 충돌체가 가까이 있으면 놓지 않는다.</summary>
        public static bool Blocked(Vector3 ground, float radius)
        {
            int count = Physics.OverlapSphereNonAlloc(ground + Vector3.up * 0.4f, radius + 0.35f, hits,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                if (!hits[i].name.StartsWith("Island_"))
                    return true;
            }
            return false;
        }

        /// <summary>한 번에 하나씩 돌아보며 건축물이 들어선 자리의 물건을 치운다. 불러온 건축물에도 똑같이 적용된다.</summary>
        private IEnumerator ClearUnderBuildings()
        {
            var pause = new WaitForSeconds(0.1f);
            int next = 0;
            while (pieces.Count > 0)
            {
                yield return pause;
                next = (next + 1) % pieces.Count;
                GameObject piece = pieces[next];
                if (piece != null && !BuiltOver(piece.transform.position))
                    continue;
                if (piece != null)
                    Destroy(piece);
                pieces.RemoveAt(next);
            }
        }

        private static bool BuiltOver(Vector3 position)
        {
            int count = Physics.OverlapSphereNonAlloc(position + Vector3.up * 0.4f, 0.9f, hits,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                if (hits[i].name.StartsWith("BuildPiece_") || IsPlacedStructure(hits[i]))
                    return true;
            }
            return false;
        }

        /// <summary>건축 조각이 아닌 설치물(쉼터, 모닥불, 물 증류기, 제작대, 밭)은 이름이 제각각이라 컴포넌트로 알아본다.</summary>
        private static bool IsPlacedStructure(Collider hit)
        {
            return hit.GetComponentInParent<Shelter>() != null || hit.GetComponentInParent<Campfire>() != null
                || hit.GetComponentInParent<WaterStill>() != null || hit.GetComponentInParent<CraftStation>() != null
                || hit.GetComponentInParent<FarmPlot>() != null;
        }

        private static float Fraction(float value) => value - Mathf.Floor(value);
    }
}
