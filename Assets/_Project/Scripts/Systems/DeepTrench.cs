using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 앞바다의 해구. 해저 스커트(수심 18m) 바깥에 바닥을 따로 붙이고, 그 가운데를 수심 45m까지 판다.
    /// 햇빛이 거의 닿지 않아 해파리, 초롱아귀, 발광석의 빛만 보인다. 난파선(수심 28m)과 같은 방식이라
    /// SeabedGenerator.TrySampleSeabed에는 등록하지 않는다. 이 바닥의 높이는 TrySampleFloor가 답한다.
    ///
    /// - 자리: 번호로 정한 섬 셋. 시작 섬에서 약 3km(연습), 7km(심해 괴수의 집), 10km.
    /// - 숨: 초당 3m로 헤엄치면 바닥까지 15초 남짓이다. 맨몸(30초)은 닿자마자 올라와야 하고, 산소통(60초)은
    ///   30초, 잠수 호흡기(90초)는 60초쯤 머문다. 바닥의 공기 구멍 셋에서 숨을 채울 수 있다.
    /// - 자원: 심해 발광석 넷과 조개 무더기 하나. 다시 채워지지 않고 남은 개수를 저장한다(SaveData.trenchLoot).
    /// 난수를 쓰지 않는다. 자리와 배치는 섬 번호와 월드 시드의 해시로 정한다.
    /// </summary>
    public static class DeepTrench
    {
        public const float FloorDepth = 45f;

        private static readonly int[] IslandIds = { 4, 10, 31 };
        private static readonly int[] LairOrder = { 10, 31, 4 };    // 심해 괴수가 사는 차례

        // 바닥 조각(섬에서 바깥으로 d, 옆으로 side). 가운데는 스커트 끝에서 Middle만큼 떨어져 있다.
        private const float Middle = 60f;
        private const float PatchInner = -4f;
        private const float PatchOuter = 124f;
        private const float PatchHalfWidth = 62f;
        private const int PatchRows = 62;
        private const int PatchColumns = 60;
        private const float FlatRadius = 27f;
        private const float RimRadius = 46f;
        private const float PlainDepth = 21f;

        private sealed class Site
        {
            public int islandId;
            public Vector3 islandCenter;
            public Vector3 center;      // 해구 바닥의 한가운데
            public float edge;
            public float bearing;       // 라디안
            public float seaLevel;
            public float seed;
            public Material rock;       // 모래가 앉는 바위. 무늬의 기준점이 해구마다 다르다
        }

        private static readonly List<Site> sites = new List<Site>();
        private static readonly Dictionary<int, AirlinerSalvagePoint> points = new Dictionary<int, AirlinerSalvagePoint>();
        private static readonly Vector4[] spots = new Vector4[3];
        private static readonly int SpotsId = Shader.PropertyToID("_MG_TrenchSpots");
        private static Mesh crystalMesh;
        private static Mesh bulbMesh;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            crystalMesh = null;
            bulbMesh = null;
            Forget();
        }

        private static void Forget()
        {
            for (int i = 0; i < sites.Count; i++)
            {
                if (sites[i].rock != null)
                    Object.Destroy(sites[i].rock);
            }
            sites.Clear();
            points.Clear();
            System.Array.Clear(spots, 0, spots.Length);
            Shader.SetGlobalVectorArray(SpotsId, spots);
        }

        public static bool HasTrench(int islandId) => System.Array.IndexOf(IslandIds, islandId) >= 0;

        /// <summary>섬의 해저 스커트를 만든 직후에 부른다. 해구가 없는 섬이면 아무 일도 하지 않는다.</summary>
        public static void Spawn(GameObject islandObject, float skirtOuterRadius)
        {
            if (islandObject == null || !TryParseIslandId(islandObject.name, out int islandId))
                return;
            if (islandId == 0)
                Forget();   // 월드를 다시 만들 때 시작 섬이 맨 먼저 생긴다
            if (!HasTrench(islandId) || islandObject.transform.Find("DeepTrench_" + islandId) != null)
                return;

            var manager = islandObject.GetComponentInParent<WorldMapManager>();
            uint hash = unchecked((uint)((manager != null ? manager.worldSeed : 0) * 397 ^ islandId ^ 0x7E9C));
            var site = new Site
            {
                islandId = islandId,
                islandCenter = islandObject.transform.position,
                edge = skirtOuterRadius,
                bearing = Hash01(hash) * Mathf.PI * 2f,
                seaLevel = manager != null ? manager.seaLevel : 0f,
                seed = Hash01(hash + 1u) * 50f,
            };
            site.center = PointAt(site, Middle, 0f);
            site.center.y = Height(site, Middle, 0f);

            var root = new GameObject("DeepTrench_" + islandId);
            root.transform.SetParent(islandObject.transform, false);
            BuildFloor(root.transform, site);

            var life = new GameObject("TrenchLife");
            life.transform.SetParent(root.transform, false);
            life.transform.position = site.center;
            life.SetActive(false);      // 공기 구멍은 값을 넣은 뒤에 켜야 기포 크기가 맞는다. 가까이 가면 켜진다
            var driver = root.AddComponent<TrenchDriver>();
            driver.life = life;
            driver.center = site.center;
            BuildRocks(life.transform, site);
            BuildVents(life.transform, site);
            BuildNodes(life.transform, site);
            BuildCreatures(life.transform, site, driver);

            if (sites.Count < spots.Length)
            {
                spots[sites.Count] = new Vector4(site.center.x, site.center.z, RimRadius, 1f);
                Shader.SetGlobalVectorArray(SpotsId, spots);
            }
            sites.Add(site);
        }

        /// <summary>심해 괴수의 자리. busyIslandId는 다른 보스가 쓰는 섬이라 피한다. 해구가 없는 월드면 false.</summary>
        public static bool TryGetLair(int busyIslandId, out Vector3 home)
        {
            for (int n = 0; n < LairOrder.Length; n++)
            {
                for (int i = 0; i < sites.Count; i++)
                {
                    if (sites[i].islandId != LairOrder[n] || sites[i].islandId == busyIslandId)
                        continue;
                    home = sites[i].center + Vector3.up * 6f;
                    return true;
                }
            }
            home = Vector3.zero;
            return false;
        }

        /// <summary>해구 바닥 조각 위라면 그 높이(월드 y)를 준다. 충돌면과 같은 식이다.</summary>
        public static bool TrySampleFloor(Vector3 position, out float y)
        {
            for (int i = 0; i < sites.Count; i++)
            {
                Site site = sites[i];
                float dx = position.x - site.center.x, dz = position.z - site.center.z;
                if (dx * dx + dz * dz > 95f * 95f)
                    continue;
                float x = position.x - site.islandCenter.x, z = position.z - site.islandCenter.z;
                float d = Mathf.Sqrt(x * x + z * z) - site.edge;
                float side = Mathf.DeltaAngle(site.bearing * Mathf.Rad2Deg, Mathf.Atan2(z, x) * Mathf.Rad2Deg)
                    * Mathf.Deg2Rad * (site.edge + Middle);
                if (d < 0f || d > PatchOuter || Mathf.Abs(side) > PatchHalfWidth)
                    continue;
                y = Height(site, d, side);
                return true;
            }
            y = 0f;
            return false;
        }

        // ── 바닥 ─────────────────────────────────────────────────────────────────

        private static Vector3 PointAt(Site site, float d, float side)
        {
            float a = site.bearing + side / (site.edge + Middle);
            float r = site.edge + d;
            return new Vector3(site.islandCenter.x + Mathf.Cos(a) * r, 0f, site.islandCenter.z + Mathf.Sin(a) * r);
        }

        /// <summary>해구 가운데에서 본 방향과 거리로 자리를 잡는다. 높이는 바닥이다.</summary>
        private static Vector3 OnFloor(Site site, float degrees, float distance)
        {
            float a = degrees * Mathf.Deg2Rad;
            float d = Middle + Mathf.Cos(a) * distance, side = Mathf.Sin(a) * distance;
            Vector3 p = PointAt(site, d, side);
            p.y = Height(site, d, side);
            return p;
        }

        /// <summary>바닥의 높이(월드 y). 스커트 끝에서 완만히 내려가다 둥근 벽을 타고 45m까지 꺼진다.</summary>
        private static float Height(Site site, float d, float side)
        {
            // 섬 쪽은 스커트 아래로 12cm 묻고, 거기서 해구 둘레의 평평한 바닥으로 잇는다.
            Vector3 probe = PointAt(site, Mathf.Min(d, -0.05f), side);
            if (!SeabedGenerator.TrySampleSeabed(probe, out float edgeY))
                edgeY = site.seaLevel - 18f;
            float away = Mathf.SmoothStep(0f, 1f, d / 12f);
            float plain = Mathf.Lerp(edgeY - 0.12f, site.seaLevel - PlainDepth, away);

            return plain - Drop(d, side, site.seed) * away;
        }

        /// <summary>둘레의 평평한 바닥에서 꺼진 깊이(m). 가운데에서 24m다. Unity 없이도 계산해 볼 수 있다.</summary>
        public static float Drop(float d, float side, float seed)
        {
            float u = d - Middle;
            float q = Mathf.Sqrt(u * u + side * side);
            float turn = Mathf.Atan2(side, u);
            // 둘레가 자로 잰 원이 되지 않게 흔들고, 벽은 두 번 턱이 진다.
            float wobble = 2.2f * Mathf.Sin(turn * 3f + seed) + 1.3f * Mathf.Sin(turn * 7f + seed * 2.3f);
            float t = Mathf.Clamp01((RimRadius + wobble - q) / (RimRadius - FlatRadius));
            float wall = t * t * (3f - 2f * t);
            wall += 0.055f * Mathf.Sin(wall * Mathf.PI * 4f);
            float ripple = 0.28f * Mathf.Sin(u * 0.33f + seed) + 0.18f * Mathf.Sin(side * 0.47f + u * 0.21f);
            float drop = wall * (FloorDepth - PlainDepth) + ripple;
            // 조각의 옆과 바깥 끝은 더 내려가 물빛에 묻힌다.
            float rim = Mathf.Max(Mathf.Clamp01((Mathf.Abs(side) - 50f) / 12f), Mathf.Clamp01((d - 110f) / 14f));
            return drop + rim * rim * 15f;
        }

        private static void BuildFloor(Transform parent, Site site)
        {
            int stride = PatchColumns + 1;
            var vertices = new Vector3[(PatchRows + 1) * stride];
            var uvs = new Vector2[vertices.Length];
            for (int row = 0; row <= PatchRows; row++)
            {
                float d = Mathf.Lerp(PatchInner, PatchOuter, (float)row / PatchRows);
                for (int column = 0; column <= PatchColumns; column++)
                {
                    float side = Mathf.Lerp(-PatchHalfWidth, PatchHalfWidth, (float)column / PatchColumns);
                    Vector3 p = PointAt(site, d, side);
                    p.y = Height(site, d, side);
                    int i = row * stride + column;
                    vertices[i] = p - site.islandCenter;
                    uvs[i] = new Vector2(vertices[i].x * SandUvPerMeter, vertices[i].z * SandUvPerMeter);
                }
            }

            // 충돌은 한 장으로, 그리기는 두 장으로 나눈다. 평평한 칸은 모래 재질, 조금이라도 기운 칸은 바위 재질이다.
            // 바위와 모래의 경계는 칸의 모서리가 아니라 셰이더가 픽셀마다 정한다(MGRock의 _SeaBed). 칸마다 재질을
            // 갈랐더니 어두운 바위와 밝은 모래의 경계가 등 아래에서 톱니처럼 잘려 보였다.
            var all = new List<int>(PatchRows * PatchColumns * 6);
            for (int row = 0; row < PatchRows; row++)
            {
                for (int column = 0; column < PatchColumns; column++)
                {
                    int a = row * stride + column, b = a + 1, c = a + stride, d = c + 1;
                    all.Add(a); all.Add(b); all.Add(d);
                    all.Add(a); all.Add(d); all.Add(c);
                }
            }

            var whole = new Mesh { name = "TrenchCollision" };
            whole.vertices = vertices;
            whole.SetTriangles(all, 0);
            whole.RecalculateNormals();
            whole.RecalculateBounds();
            Vector3[] normals = whole.normals;

            var sand = new List<int>(all.Count);
            var rock = new List<int>();
            for (int i = 0; i < all.Count; i += 6)
            {
                // 한 칸의 네 꼭짓점: a, b, d, 그리고 마지막의 c
                float flat = Mathf.Min(Mathf.Min(normals[all[i]].y, normals[all[i + 1]].y), Mathf.Min(normals[all[i + 2]].y, normals[all[i + 5]].y));
                (flat > SandOnly ? sand : rock).AddRange(all.GetRange(i, 6));
            }

            var go = new GameObject(SeabedGenerator.SeabedNamePrefix + "Trench_" + site.islandId);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshCollider>().sharedMesh = whole;
            AddSurface(go.transform, "TrenchSand", vertices, normals, uvs, sand, SeabedGenerator.SandMaterial());

            // 바위 셰이더(MGRock)의 UV는 무늬 좌표가 아니라 구워 둔 그늘(x, 1이 트인 곳)과 모서리(y, 0.5가 평평한 곳)다.
            var plain = new Vector2[vertices.Length];
            for (int i = 0; i < plain.Length; i++)
                plain[i] = new Vector2(1f, 0.5f);
            AddSurface(go.transform, "TrenchWall", vertices, normals, plain, rock, RockMaterial(site));
        }

        private static void AddSurface(Transform parent, string label, Vector3[] vertices, Vector3[] normals, Vector2[] uvs,
            List<int> triangles, Material material)
        {
            var mesh = new Mesh { name = label };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            var go = new GameObject(label);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            Underwater(go.AddComponent<MeshRenderer>()).sharedMaterial = material;
        }

        private const float SandOnly = 0.955f;      // 법선의 y가 이보다 크면 셰이더에서도 온전한 모래라 이음매가 없다
        private const float SandUvPerMeter = 0.75f;

        private static Material RockMaterial(Site site)
        {
            if (site.rock != null)
                return site.rock;
            Material shared = RockLook.Get(new Color(0.46f, 0.47f, 0.47f), 1, 0.15f);
            if (!shared.HasProperty("_SeaBed"))
                return shared;      // 셰이더를 못 읽어 단색으로 나온 경우
            Material sand = SeabedGenerator.SandMaterial();
            site.rock = new Material(shared) { name = "MG~TrenchRock" };
            site.rock.SetTexture("_SeaSandMap", sand.mainTexture);
            site.rock.SetTexture("_SeaSandBumpMap", Resources.Load<Texture2D>("Textures/sand_n"));
            site.rock.SetColor("_SeaSandColor", sand.color);
            site.rock.SetVector("_SeaBed", new Vector4(site.islandCenter.x, site.islandCenter.z, SandUvPerMeter * sand.mainTextureScale.x, 1f));
            return site.rock;
        }

        private static void BuildRocks(Transform life, Site site)
        {
            string[] models = { "rock_a", "rock_b", "rock_c", "rock_d", "rock_e" };
            for (int i = 0; i < 16; i++)
            {
                uint h = (uint)(site.islandId * 131 + i * 17 + 5);
                string model = models[i % models.Length];
                Mesh mesh = RockLook.GetMesh(model, 0);
                if (mesh == null)
                    continue;
                bool onRim = i % 4 == 3;
                Vector3 p = OnFloor(site, i * 22.5f + Hash01(h) * 14f, onRim ? Mathf.Lerp(47f, 52f, Hash01(h + 1u)) : Mathf.Lerp(22f, 31f, Hash01(h + 1u)));
                float meters = Mathf.Lerp(1.2f, 3.4f, Hash01(h + 2u) * Hash01(h + 3u) + 0.1f);
                Bounds bounds = mesh.bounds;
                float scale = meters / Mathf.Max(0.1f, Mathf.Max(bounds.size.x, bounds.size.z));
                GameObject rock = StationModels.AttachMesh(life, "TrenchRock", mesh, new[] { RockMaterial(site) },
                    p - life.position - Vector3.up * (0.25f * meters * 0.5f + bounds.min.y * scale), Quaternion.Euler(0f, Hash01(h + 4u) * 360f, 0f), Vector3.one * scale);
                Underwater(rock.GetComponent<MeshRenderer>());
                Mesh hull = RockLook.GetMesh(model + "_col", 0);
                rock.AddComponent<MeshCollider>().sharedMesh = hull != null ? hull : mesh;
            }
        }

        // ── 공기 구멍 ────────────────────────────────────────────────────────────

        private static void BuildVents(Transform life, Site site)
        {
            Mesh chimney = RockLook.GetMesh("rock_stack_a", 0);
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = OnFloor(site, 50f + i * 120f, 13f);
                var vent = new GameObject("TrenchVent");
                vent.transform.SetParent(life, false);
                vent.transform.position = p;
                if (chimney != null)
                {
                    Bounds bounds = chimney.bounds;
                    float scale = 1.1f / Mathf.Max(0.1f, bounds.size.y);
                    GameObject stack = StationModels.AttachMesh(vent.transform, "VentStack", chimney, new[] { RockMaterial(site) },
                        new Vector3(0f, -bounds.min.y * scale - 0.15f, 0f), Quaternion.Euler(0f, i * 97f, 0f), Vector3.one * scale);
                    Underwater(stack.GetComponent<MeshRenderer>());
                }

                // 머리가 이 안에 들면 숨이 찬다. 구멍 바로 위에서 기둥처럼 올라오는 공기를 마신다.
                var air = new GameObject("TrenchAir");
                air.transform.SetParent(vent.transform, false);
                air.transform.localPosition = new Vector3(0f, 2.0f, 0f);
                var zone = air.AddComponent<AirPocketZone>();
                zone.radius = 1.5f;
                zone.spawnBubbleShimmer = false;

                ParticleSystem bubbles = EffectBuilder.CreateDiveBubbles(vent.transform);
                bubbles.transform.localPosition = new Vector3(0f, 0.9f, 0f);
                bubbles.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
                var main = bubbles.main;
                main.maxParticles = 160;
                main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 7f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 1.9f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.13f);
                main.playOnAwake = true;
                var emission = bubbles.emission;
                emission.rateOverTime = 20f;
                emission.burstCount = 0;
                var shape = bubbles.shape;
                shape.radius = 0.18f;

                Lamp(vent.transform, new Vector3(0f, 1.3f, 0f), new Color(0.55f, 0.92f, 1f), 1.6f, 8f);
            }
        }

        // ── 발광석과 조개 ────────────────────────────────────────────────────────

        private static void BuildNodes(Transform life, Site site)
        {
            Material stone = Glowing(new Color(0.03f, 0.16f, 0.22f), new Color(0.22f, 1.55f, 1.75f), 1.6f, 0.42f, 1f, false, new Vector4(0f, 0.9f, 1f, 0.18f));
            if (stone == null)
                stone = StructureVisualBuilder.CreateColorMaterial(new Color(0.35f, 0.95f, 1f), null);
            for (int i = 0; i < 4; i++)
            {
                uint h = (uint)(site.islandId * 57 + i * 7 + 3);
                Vector3 p = OnFloor(site, 20f + i * 90f + Hash01(h) * 30f, Mathf.Lerp(18f, 25f, Hash01(h + 1u)));
                GameObject node = Node(life, site.islandId, i, "심해 발광석", p, new Vector3(1.3f, 1.3f, 1.3f),
                    new AirlinerSalvagePoint.LootEntry("심해 발광석", 1));
                GameObject crystal = StationModels.AttachMesh(node.transform, "Crystal", CrystalMesh(), new[] { stone },
                    new Vector3(0f, -0.1f, 0f), Quaternion.Euler(0f, Hash01(h + 2u) * 360f, 0f), Vector3.one * Mathf.Lerp(0.95f, 1.25f, Hash01(h + 3u)));
                Underwater(crystal.GetComponent<MeshRenderer>());
                Lamp(crystal.transform, new Vector3(0f, 1.0f, 0f), new Color(0.35f, 0.92f, 1f), 2.2f, 10f);
                node.AddComponent<SpentLook>().shown = crystal;
            }

            Mesh shell = BuildPieceModels.LoadMesh("Models/clam_a");
            if (shell == null)
                return;
            Vector3 heap = OnFloor(site, 200f, 7f);
            GameObject clams = Node(life, site.islandId, 4, "묵은 조개 무더기", heap, new Vector3(1.7f, 1.0f, 1.7f),
                new AirlinerSalvagePoint.LootEntry("진주", 3));
            Material cream = ResourceVisualLibrary.GetMaterial(new Color(0.62f, 0.58f, 0.50f), "noise");
            Material pearl = ResourceVisualLibrary.GetMaterial(new Color(0.97f, 0.91f, 0.93f), "noise");
            float unit = 0.75f / Mathf.Max(0.05f, shell.bounds.size.x);
            for (int i = 0; i < 4; i++)
            {
                float a = i * 1.9f;
                GameObject clam = StationModels.AttachMesh(clams.transform, "TrenchClam", shell,
                    shell.subMeshCount >= 2 ? new[] { cream, pearl } : new[] { cream },
                    new Vector3(Mathf.Cos(a) * 0.45f, -0.05f, Mathf.Sin(a) * 0.45f), Quaternion.Euler(0f, a * 80f, (i % 2) * 9f),
                    Vector3.one * (unit * (1f - 0.13f * i)));
                Underwater(clam.GetComponent<MeshRenderer>());
            }
        }

        private static GameObject Node(Transform life, int islandId, int index, string label, Vector3 position, Vector3 size,
            AirlinerSalvagePoint.LootEntry loot)
        {
            var go = new GameObject("TrenchNode_" + index);
            go.transform.SetParent(life, false);
            go.transform.position = position;
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.center = new Vector3(0f, size.y * 0.5f, 0f);
            var salvage = go.AddComponent<AirlinerSalvagePoint>();
            salvage.displayName = label;
            salvage.loot = new[] { loot };
            points[islandId * 100 + index] = salvage;
            return go;
        }

        /// <summary>다 캔 발광석은 빛과 함께 사라진다.</summary>
        private sealed class SpentLook : MonoBehaviour
        {
            public GameObject shown;
            private AirlinerSalvagePoint point;
            private BoxCollider box;

            private void Awake()
            {
                point = GetComponent<AirlinerSalvagePoint>();
                box = GetComponent<BoxCollider>();
            }

            private void Update()
            {
                bool left = point.HasLoot;
                if (shown.activeSelf == left)
                    return;
                shown.SetActive(left);
                box.enabled = left;
            }
        }

        // ── 저장 ─────────────────────────────────────────────────────────────────

        /// <summary>손댄 지점만 적는다. 목록에 없으면 가득 찬 지점이다.</summary>
        public static void WriteTo(List<DeepWreckLootEntry> entries)
        {
            entries.Clear();
            foreach (var pair in points)
            {
                if (pair.Value != null && pair.Value.RemainingCount >= 0)
                    entries.Add(new DeepWreckLootEntry { key = pair.Key, remaining = pair.Value.RemainingCount });
            }
        }

        /// <summary>월드를 다시 만든 뒤에 부른다.</summary>
        public static void RestoreFrom(List<DeepWreckLootEntry> entries)
        {
            if (entries == null)
                return;
            for (int i = 0; i < entries.Count; i++)
            {
                if (points.TryGetValue(entries[i].key, out AirlinerSalvagePoint point) && point != null)
                    point.RestoreRemaining(entries[i].remaining);
            }
        }

        // ── 빛나는 생물 ──────────────────────────────────────────────────────────

        private static void BuildCreatures(Transform life, Site site, TrenchDriver driver)
        {
            // 벽과 바닥에 붙은 빛나는 산호. 어둠 속에서 해구의 크기를 알려 준다.
            for (int i = 0; i < 12; i++)
            {
                uint h = (uint)(site.islandId * 211 + i * 13);
                Vector3 p = OnFloor(site, i * 30f + Hash01(h) * 18f, Mathf.Lerp(9f, 34f, Hash01(h + 1u)));
                UnderwaterCaveSpawner.AttachGlowCoral(life, p - life.position, i % 4, i % 5 == 0 ? 2 : i % 2, Mathf.Lerp(0.7f, 1.5f, Hash01(h + 2u)));
            }

            Mesh bell = BuildPieceModels.LoadMesh("Models/marine_f");
            Material cyan = Glowing(new Color(0.02f, 0.10f, 0.14f), new Color(0.16f, 0.95f, 1.15f), 1.5f, 0.16f, 0.75f, true, new Vector4(0.16f, 1.7f, 0.87f, 0.30f));
            Material violet = Glowing(new Color(0.07f, 0.03f, 0.14f), new Color(0.62f, 0.34f, 1.25f), 1.5f, 0.16f, 0.75f, true, new Vector4(0.16f, 1.4f, 0.87f, 0.30f));
            if (bell != null && cyan != null)
            {
                driver.jellies = new Transform[22];
                driver.jellyRest = new Vector4[driver.jellies.Length];
                for (int i = 0; i < driver.jellies.Length; i++)
                {
                    uint h = (uint)(site.islandId * 307 + i * 19);
                    Material skin = i % 3 == 0 ? violet : cyan;
                    GameObject jelly = StationModels.AttachMesh(life, "GlowJelly", bell, new[] { skin, skin },
                        Vector3.zero, Quaternion.identity, Vector3.one * Mathf.Lerp(0.8f, 2.3f, Hash01(h) * Hash01(h + 1u) + 0.1f));
                    Underwater(jelly.GetComponent<MeshRenderer>());
                    driver.jellies[i] = jelly.transform;
                    driver.jellyRest[i] = new Vector4(Hash01(h + 2u) * 360f, Mathf.Sqrt(Hash01(h + 3u)) * 24f,
                        Mathf.Lerp(4f, 21f, Hash01(h + 4u)), Hash01(h + 5u) * 6.28f);
                }
            }

            Material bulb = Glowing(new Color(0.3f, 0.5f, 0.45f), new Color(1.3f, 2.6f, 2.1f), 1f, 0.9f, 1f, false, new Vector4(0f, 2.3f, 1f, 0.35f));
            if (bulb != null)
            {
                driver.anglers = new DeepCreatureVisual[3];
                for (int i = 0; i < driver.anglers.Length; i++)
                {
                    DeepCreatureVisual fish = DeepCreatureVisual.Create(life, DeepCreature.Angler);
                    if (fish == null)
                        break;
                    fish.transform.localScale = Vector3.one * (1.15f + 0.25f * i);
                    Underwater(StationModels.AttachMesh(fish.transform, "Lure", BulbMesh(), new[] { bulb },
                        DeepCreatureVisual.AnglerLure, Quaternion.identity, Vector3.one * 0.088f).GetComponent<MeshRenderer>());
                    Lamp(fish.transform, DeepCreatureVisual.AnglerLure + new Vector3(0f, 0.02f, 0.05f), new Color(0.70f, 1f, 0.86f), 1.5f, 6f);
                    driver.anglers[i] = fish;
                }
            }

            driver.sparks = BuildSparks(life);
        }

        /// <summary>물에 떠다니는 빛 알갱이.</summary>
        private static ParticleSystem BuildSparks(Transform life)
        {
            Material glow = OpeningEffects.MakeMaterial(OpeningEffects.BakePuff(), true);
            ParticleSystem ps = OpeningEffects.Make("TrenchSparks", life, new Vector3(0f, 10f, 0f), glow, 260);
            OpeningEffects.Shape(ps, 0f, 9f, 16f, 0.03f, 0.075f, new Color(0.35f, 0.95f, 1f, 0.85f), new Color(0.55f, 0.60f, 1f, 0.65f));
            OpeningEffects.Grow(ps, 0.4f, 1f, 0.3f);
            var main = ps.main;
            main.startSpeed = 0f;
            var emission = ps.emission;
            emission.rateOverTime = 18f;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(52f, 20f, 52f);
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.14f;
            noise.frequency = 0.25f;
            noise.quality = ParticleSystemNoiseQuality.Low;
            return ps;
        }

        private static void Lamp(Transform parent, Vector3 position, Color color, float intensity, float range)
        {
            var go = new GameObject("TrenchGlow");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
        }

        private static Material Glowing(Color body, Color glow, float rimPower, float core, float opacity, bool seeThrough, Vector4 pulse)
        {
            var shader = Resources.Load<Shader>("Shaders/MGDeepGlow");
            if (shader == null || !shader.isSupported)
                return null;
            var material = new Material(shader) { name = StructureVisualBuilder.RuntimeMaterialPrefix + "DeepGlow", hideFlags = HideFlags.DontSave };
            material.SetColor("_Color", body);
            material.SetVector("_Glow", glow);      // 1을 넘는 밝기가 색공간 변환에 걸리지 않게 벡터로 넣는다
            material.SetFloat("_RimPower", rimPower);
            material.SetFloat("_Core", core);
            material.SetFloat("_Opacity", opacity);
            material.SetVector("_Pulse", pulse);
            if (seeThrough)
            {
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                material.SetFloat("_ZWrite", 0f);
                material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            return material;
        }

        /// <summary>끝이 뾰족한 육각기둥 일곱 개가 벌어진 발광석. 면마다 정점을 따로 두어 깎인 면이 산다.</summary>
        private static Mesh CrystalMesh()
        {
            if (crystalMesh != null)
                return crystalMesh;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int k = 0; k < 7; k++)
            {
                uint h = (uint)(k * 29 + 11);
                float tilt = k == 0 ? 6f : Mathf.Lerp(20f, 48f, Hash01(h));
                Quaternion lean = Quaternion.Euler(0f, k * 61f, 0f) * Quaternion.Euler(tilt, 0f, 0f);
                float length = k == 0 ? 1.25f : Mathf.Lerp(0.45f, 0.95f, Hash01(h + 1u));
                float radius = length * Mathf.Lerp(0.11f, 0.16f, Hash01(h + 2u));
                Vector3 foot = lean * new Vector3(0f, 0f, 0.02f) + Quaternion.Euler(0f, k * 61f, 0f) * new Vector3(0f, 0f, k == 0 ? 0f : 0.14f);
                for (int s = 0; s < 6; s++)
                {
                    float a = s * Mathf.PI / 3f, b = (s + 1) * Mathf.PI / 3f;
                    var da = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius;
                    var db = new Vector3(Mathf.Cos(b), 0f, Mathf.Sin(b)) * radius;
                    Vector3 p0 = foot + lean * (da * 0.85f), p1 = foot + lean * (db * 0.85f);
                    Vector3 p2 = foot + lean * (da + Vector3.up * (length * 0.76f)), p3 = foot + lean * (db + Vector3.up * (length * 0.76f));
                    Vector3 tip = foot + lean * new Vector3(radius * 0.2f, length, 0f);
                    Face(vertices, triangles, p0, p2, p1);
                    Face(vertices, triangles, p1, p2, p3);
                    Face(vertices, triangles, p2, tip, p3);
                }
            }
            crystalMesh = new Mesh { name = "GlowCrystal", hideFlags = HideFlags.DontSave };
            crystalMesh.SetVertices(vertices);
            crystalMesh.SetTriangles(triangles, 0);
            crystalMesh.RecalculateNormals();
            crystalMesh.RecalculateBounds();
            return crystalMesh;
        }

        private static void Face(List<Vector3> vertices, List<int> triangles, Vector3 a, Vector3 b, Vector3 c)
        {
            for (int i = 0; i < 3; i++)
                triangles.Add(vertices.Count + i);
            vertices.Add(a);
            vertices.Add(b);
            vertices.Add(c);
        }

        /// <summary>지름 1m의 작은 공(초롱).</summary>
        private static Mesh BulbMesh()
        {
            if (bulbMesh != null)
                return bulbMesh;
            const int Rings = 7, Segments = 12;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int r = 0; r <= Rings; r++)
            {
                float v = Mathf.PI * r / Rings;
                for (int s = 0; s <= Segments; s++)
                {
                    float u = Mathf.PI * 2f * s / Segments;
                    vertices.Add(new Vector3(Mathf.Sin(v) * Mathf.Cos(u), Mathf.Cos(v), Mathf.Sin(v) * Mathf.Sin(u)) * 0.5f);
                    if (r == Rings || s == Segments)
                        continue;
                    int a = r * (Segments + 1) + s, b = a + Segments + 1;
                    triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                    triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
                }
            }
            bulbMesh = new Mesh { name = "LureBulb", hideFlags = HideFlags.DontSave };
            bulbMesh.SetVertices(vertices);
            bulbMesh.SetTriangles(triangles, 0);
            bulbMesh.SetNormals(vertices);
            bulbMesh.RecalculateBounds();
            return bulbMesh;
        }

        private static MeshRenderer Underwater(MeshRenderer renderer)
        {
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        /// <summary>가까울 때만 켜고, 해파리와 아귀를 천천히 움직인다.</summary>
        private sealed class TrenchDriver : MonoBehaviour
        {
            private const float ActiveDistance = 110f;      // 물속에서 보이는 거리는 20~40m다
            private const float ActiveDepth = 4f;           // 물 위에서는 어차피 비치지 않는다

            public GameObject life;
            public Vector3 center;
            public Transform[] jellies;
            public Vector4[] jellyRest;     // 방향(도), 거리, 바닥에서의 높이, 박자
            public DeepCreatureVisual[] anglers;
            public ParticleSystem sparks;

            private void LateUpdate()
            {
                Camera view = Camera.main;
                if (view == null)
                    return;
                Vector3 to = view.transform.position - center;
                bool near = to.x * to.x + to.z * to.z < ActiveDistance * ActiveDistance && to.y < FloorDepth - ActiveDepth;
                if (life.activeSelf != near)
                {
                    life.SetActive(near);
                    if (near && sparks != null)
                        sparks.Play();
                }
                if (!near || Time.deltaTime <= 0f)
                    return;

                float time = Time.time;
                for (int i = 0; jellies != null && i < jellies.Length; i++)
                {
                    Vector4 rest = jellyRest[i];
                    float a = rest.x * Mathf.Deg2Rad + time * 0.012f;
                    float lift = Mathf.Sin(time * 0.21f + rest.w);
                    jellies[i].SetPositionAndRotation(
                        center + new Vector3(Mathf.Cos(a) * rest.y, rest.z + 1.3f * lift, Mathf.Sin(a) * rest.y),
                        Quaternion.Euler(9f * Mathf.Sin(time * 0.17f + rest.w * 2f), rest.x + time * 2f, 9f * Mathf.Cos(time * 0.13f + rest.w)));
                }

                for (int i = 0; anglers != null && i < anglers.Length; i++)
                {
                    if (anglers[i] == null)
                        continue;
                    float radius = 9f + 6f * i, turn = i == 1 ? -1f : 1f;
                    float a = i * 2.1f + turn * time * 0.55f / radius;
                    var p = new Vector3(Mathf.Cos(a) * radius, 2.6f + 1.1f * i + 0.5f * Mathf.Sin(time * 0.3f + i), Mathf.Sin(a) * radius);
                    var heading = new Vector3(-Mathf.Sin(a) * turn, 0f, Mathf.Cos(a) * turn);
                    anglers[i].transform.SetPositionAndRotation(center + p, Quaternion.LookRotation(heading, Vector3.up));
                    anglers[i].Swim(Time.deltaTime, 2.6f, 1f, 0f);
                }
            }
        }

        private static bool TryParseIslandId(string islandName, out int id)
        {
            string[] tokens = islandName.Split('_');
            id = 0;
            return tokens.Length >= 2 && int.TryParse(tokens[1], out id);
        }

        private static float Hash01(uint h)
        {
            unchecked
            {
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / (float)0x1000000;
            }
        }
    }
}
