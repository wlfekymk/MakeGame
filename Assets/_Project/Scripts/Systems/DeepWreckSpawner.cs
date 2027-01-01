using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 깊은 바다에 가라앉은 화물선. ShipwreckSpawner의 얕은 잔해(수심 5~16m에 흩어진 조각)와 달리 수심 28m에
    /// 통째로 누워 있고, 찢어진 옆구리나 화물 해치로 헤엄쳐 들어가 방마다 있는 귀한 자원을 꺼낸다.
    ///
    /// - 자리: 시작 섬(0번)과 번호를 10으로 나눈 나머지가 5인 섬의 앞바다. 해저 스커트(수심 18m)의 바깥에 더 깊은
    ///   바닥을 따로 붙인다. SeabedGenerator.TrySampleSeabed에는 등록하지 않는다(보스와 해저 생물의 자리가 바뀌지 않게).
    /// - 모델: Tools/blender/units/shipwreck.py. 선체 메시를 그대로 충돌에 쓴다. 기울기를 바꾸면 그쪽 ROLL, PITCH도
    ///   바꿔 다시 구워야 고인 공기의 수면이 수평이 된다.
    /// - 숨: 공기가 고인 방이 둘(뱃머리 창고, 기관실) 있다. 판정은 AirPocketZone 그대로다.
    /// - 저장: 수거 지점마다 남은 개수를 적는다(SaveData.deepWreckLoot). 다시 채워지지 않는다.
    /// 난수를 쓰지 않는다. 자리는 섬 번호와 월드 시드의 해시로 정한다.
    /// </summary>
    public static class DeepWreckSpawner
    {
        private const string RootPrefix = "DeepWreck_";
        private const float FloorDepth = 28f;       // 배가 누운 바닥의 수심
        private const float ShipDistance = 31f;     // 스커트 끝에서 배 가운데까지
        private const float SinkIntoSand = 0.3f;    // 더 묻으면 배 안 바닥으로 모래가 올라온다
        private const float Roll = 5f;              // shipwreck.py의 ROLL, PITCH와 같은 값
        private const float Pitch = -1.5f;
        private const float StartIslandBearing = 75f;

        // 바닥 조각: 섬 쪽으로 겹치는 폭, 바다 쪽 끝, 좌우 반폭, 칸 수
        private const float PatchInner = -4f;
        private const float PatchOuter = 72f;
        private const float PatchHalfWidth = 48f;
        private const int PatchRows = 24;
        private const int PatchColumns = 28;

        private static readonly Dictionary<int, AirlinerSalvagePoint> points = new Dictionary<int, AirlinerSalvagePoint>();
        private static Material waterMaterial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            points.Clear();
            waterMaterial = null;
        }

        /// <summary>이 섬의 앞바다에 배를 두는가.</summary>
        public static bool HasWreck(int islandId) => islandId == 0 || islandId % 10 == 5;

        /// <summary>섬의 해저 스커트를 만든 직후에 부른다. 배가 없는 섬이면 아무 일도 하지 않는다.</summary>
        public static void Spawn(GameObject islandObject, float skirtOuterRadius)
        {
            if (islandObject == null || !TryParseIslandId(islandObject.name, out int islandId) || !HasWreck(islandId))
                return;
            string rootName = RootPrefix + islandId;
            if (islandObject.transform.Find(rootName) != null)
                return;

            Mesh hull = BuildPieceModels.LoadMesh("Models/deepwreck_hull");
            if (hull == null)
                return; // 배가 없으면 깊은 바닥과 수거 지점도 만들지 않는다

            var manager = islandObject.GetComponentInParent<WorldMapManager>();
            float seaLevel = manager != null ? manager.seaLevel : 0f;
            float bearing = islandId == 0
                ? StartIslandBearing
                : Hash01(unchecked((uint)((manager != null ? manager.worldSeed : 0) * 397 ^ islandId))) * 360f;

            Vector3 center = islandObject.transform.position;
            var root = new GameObject(rootName);
            root.transform.SetParent(islandObject.transform, false);

            BuildDeepFloor(root.transform, center, skirtOuterRadius, bearing, seaLevel);

            float angle = bearing * Mathf.Deg2Rad;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 shipPosition = center + outward * (skirtOuterRadius + ShipDistance);
            shipPosition.y = seaLevel - FloorDepth - SinkIntoSand;

            // 찢어진 옆구리(배의 오른쪽)가 섬을 보게 눕힌다. 살짝 비스듬해야 놓은 것처럼 보이지 않는다.
            Vector3 heading = Quaternion.Euler(0f, 14f, 0f) * Vector3.Cross(-outward, Vector3.up);
            var ship = new GameObject("DeepWreckShip");
            ship.transform.SetParent(root.transform, false);
            ship.transform.position = shipPosition;
            ship.transform.rotation = Quaternion.LookRotation(heading, Vector3.up) * Quaternion.Euler(Pitch, 0f, Roll);

            BuildShip(ship.transform, hull);
            BuildAirPockets(ship.transform);
            BuildLoot(ship.transform, islandId);

            GameObject marker = BuildSurfaceMarker(root.transform, shipPosition, seaLevel);

            var driver = root.AddComponent<DeepWreckDriver>();
            driver.ship = ship;
            driver.marker = marker.transform;
            driver.center = shipPosition;
            driver.seaLevel = seaLevel;
        }

        // ── 깊은 바닥 ────────────────────────────────────────────────────────────

        /// <summary>
        /// 스커트 끝에서 수심 28m까지 내려가는 부채꼴 바닥. 섬 쪽 두 줄은 스커트 아래로 12cm 묻어 틈을 없앤다.
        /// 옆과 바깥 끝은 더 내려가 물빛에 묻힌다.
        /// </summary>
        private static void BuildDeepFloor(Transform parent, Vector3 center, float edge, float bearing, float seaLevel)
        {
            int stride = PatchColumns + 1;
            var vertices = new Vector3[(PatchRows + 1) * stride];
            var uvs = new Vector2[vertices.Length];
            float middle = edge + ShipDistance;

            for (int row = 0; row <= PatchRows; row++)
            {
                float d = Mathf.Lerp(PatchInner, PatchOuter, (float)row / PatchRows);
                for (int column = 0; column <= PatchColumns; column++)
                {
                    float side = Mathf.Lerp(-PatchHalfWidth, PatchHalfWidth, (float)column / PatchColumns);
                    float a = bearing * Mathf.Deg2Rad + side / middle;
                    float r = edge + d;
                    float x = Mathf.Cos(a) * r;
                    float z = Mathf.Sin(a) * r;
                    float y = FloorHeight(center, x, z, d, side, a, edge, seaLevel) - center.y;

                    int i = row * stride + column;
                    vertices[i] = new Vector3(x, y, z);
                    uvs[i] = new Vector2(x * 0.75f, z * 0.75f); // 스커트와 같은 결 밀도
                }
            }

            var triangles = new int[PatchRows * PatchColumns * 6];
            int t = 0;
            for (int row = 0; row < PatchRows; row++)
            {
                for (int column = 0; column < PatchColumns; column++)
                {
                    // SeabedGenerator와 같은 감김: a(안쪽), b(안쪽, 각도가 큰 쪽), d(바깥, 각도가 큰 쪽), c(바깥)
                    int a = row * stride + column;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    triangles[t++] = a; triangles[t++] = b; triangles[t++] = d;
                    triangles[t++] = a; triangles[t++] = d; triangles[t++] = c;
                }
            }

            var mesh = new Mesh { name = "DeepSeabed" };
            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();

            var go = new GameObject(SeabedGenerator.SeabedNamePrefix + "Deep_" + parent.name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            SetUnderwater(go.AddComponent<MeshRenderer>()).sharedMaterial = SeabedGenerator.SandMaterial();
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        private static float FloorHeight(Vector3 center, float x, float z, float d, float side, float angle, float edge, float seaLevel)
        {
            // 스커트 위쪽 점은 그 자리의, 바깥 점은 스커트 끝의 높이에서 시작한다.
            float r = edge + Mathf.Min(d, -0.05f);
            var probe = new Vector3(center.x + Mathf.Cos(angle) * r, 0f, center.z + Mathf.Sin(angle) * r);
            if (!SeabedGenerator.TrySampleSeabed(probe, out float edgeY))
                edgeY = seaLevel - 18f;

            float down = Mathf.SmoothStep(0f, 1f, d / 21f);
            float ripple = 0.35f * Mathf.Sin(x * 0.21f + z * 0.13f) + 0.20f * Mathf.Sin(z * 0.37f - x * 0.09f);
            // 배 밑은 고르게 둔다. 들쭉날쭉하면 배가 뜨거나 구멍이 묻힌다.
            float calm = Mathf.Clamp01((Mathf.Abs(d - ShipDistance) - 7f) / 8f);
            float y = Mathf.Lerp(edgeY - 0.12f, seaLevel - FloorDepth + ripple * calm, down);

            float rim = Mathf.Max(Mathf.Clamp01((Mathf.Abs(side) - 34f) / 14f), Mathf.Clamp01((d - 56f) / 16f));
            return y - rim * rim * 9f * down;
        }

        // ── 배 ───────────────────────────────────────────────────────────────────

        private static void BuildShip(Transform ship, Mesh hull)
        {
            Material rust = Surface("wreck_hull");
            Material paint = Surface("wreck_paint");
            Material weed = ResourceVisualLibrary.GetMaterial(new Color(0.17f, 0.26f, 0.12f), "noise");

            // 재질 순서는 OBJ에 나온 순서(글자 순)다.
            GameObject body = StationModels.AttachMesh(ship, "WreckHull", hull, new[] { rust, paint },
                Vector3.zero, Quaternion.identity, Vector3.one);
            SetUnderwater(body.GetComponent<MeshRenderer>());
            body.AddComponent<MeshCollider>().sharedMesh = hull;

            Mesh rig = BuildPieceModels.LoadMesh("Models/deepwreck_rig");
            if (rig != null)
            {
                SetUnderwater(StationModels.AttachMesh(ship, "WreckRig", rig, new[] { weed, rust },
                    Vector3.zero, Quaternion.identity, Vector3.one).GetComponent<MeshRenderer>());
            }

            // 어두운 배 안의 길잡이. 산호가 빛나는 자리에만 불빛을 둔다.
            Glow(ship, new Vector3(1.9f, 1.02f, 8.3f), 0, 0, new Color(0.35f, 0.85f, 0.78f), 1.5f, 7.5f);
            Glow(ship, new Vector3(-2.7f, 1.05f, -2.3f), 2, 2, new Color(0.95f, 0.70f, 0.32f), 1.3f, 8f);
            Glow(ship, new Vector3(0.95f, 1.02f, -3.6f), 1, 0, new Color(0.35f, 0.85f, 0.78f), 1.4f, 8f);
            Glow(ship, new Vector3(2.2f, 4.74f, -3.7f), 3, 2, new Color(0.95f, 0.70f, 0.32f), 1.1f, 6f);
            Glow(ship, new Vector3(-1.8f, 7.52f, -7.2f), 0, 1, new Color(0.70f, 0.50f, 0.88f), 1.0f, 6f);
        }

        private static void Glow(Transform ship, Vector3 position, int coral, int coralColor, Color color, float intensity, float range)
        {
            UnderwaterCaveSpawner.AttachGlowCoral(ship, position, coral, coralColor, 0.8f);

            var go = new GameObject("WreckGlow");
            go.transform.SetParent(ship, false);
            go.transform.localPosition = position + Vector3.up * 1.1f;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
        }

        /// <summary>천장에 갇힌 공기. 수면의 높이는 shipwreck.py의 POCKETS와 같은 값이다.</summary>
        private static void BuildAirPockets(Transform ship)
        {
            AddAirPocket(ship, new Vector3(0f, 3.62f, 6.75f), 2.7f, 2.5f);
            AddAirPocket(ship, new Vector3(0f, 3.62f, -6.5f), 3.3f, 3.3f);

            Mesh water = BuildPieceModels.LoadMesh("Models/deepwreck_water");
            if (water != null)
            {
                SetUnderwater(StationModels.AttachMesh(ship, "WreckWaterline", water, new[] { WaterMaterial() },
                    Vector3.zero, Quaternion.identity, Vector3.one).GetComponent<MeshRenderer>());
            }
        }

        private static void AddAirPocket(Transform ship, Vector3 waterline, float halfWidth, float halfLength)
        {
            const float Height = 1.3f;     // 폭은 선체 밖을 헤엄치는 사람이 숨을 쉬지 못하게 뱃전보다 좁게 둔다
            var go = new GameObject("WreckAirPocket");
            go.transform.SetParent(ship, false);
            // 상자는 배의 방향만 따르고 기울지 않는다(수면이 수평이므로).
            go.transform.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(ship.forward, Vector3.up), Vector3.up);
            go.transform.position = ship.TransformPoint(waterline) + Vector3.up * (Height * 0.5f);

            // 값을 넣은 뒤에 켜야 기포가 상자 크기로 만들어진다.
            go.SetActive(false);
            var zone = go.AddComponent<AirPocketZone>();
            zone.useBoxVolume = true;
            zone.boxHalfExtents = new Vector3(halfWidth, Height * 0.5f, halfLength);
            go.SetActive(true);
        }

        // ── 자원 ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// 수거 지점 여섯. 섬에서 구하기 어려운 것만 넣는다: 엔진부품(특대 섬에만 있음), 부력통(대형 섬부터),
        /// 진주(바닷속), 강철과 대리석(재료가 많이 드는 것). 순서가 곧 저장 번호이므로 새 지점은 끝에만 더할 것.
        /// </summary>
        private static void BuildLoot(Transform ship, int islandId)
        {
            if (islandId == 0)
                points.Clear(); // 월드를 다시 만들 때 시작 섬이 맨 먼저 생긴다

            AddLoot(ship, islandId, 0, "선원 창고 궤짝", "crate_a", new Vector3(-0.9f, 1f, 8.4f), 1.25f, 12f,
                new AirlinerSalvagePoint.LootEntry("부력통", 2), new AirlinerSalvagePoint.LootEntry("강철", 1));
            AddLoot(ship, islandId, 1, "봉인된 화물 궤짝", "crate_a", new Vector3(-2.2f, 1f, 2.9f), 1.45f, -17f,
                new AirlinerSalvagePoint.LootEntry("대리석", 4));
            AddLoot(ship, islandId, 2, "강판 묶음", null, new Vector3(2.35f, 1.35f, 0.2f), 1f, 0f,
                new AirlinerSalvagePoint.LootEntry("강철", 5));
            AddLoot(ship, islandId, 3, "예비 기관 부품", "crate_a", new Vector3(0.75f, 1f, -9.35f), 1.35f, 8f,
                new AirlinerSalvagePoint.LootEntry("엔진부품", 3));
            AddLoot(ship, islandId, 4, "선장의 금고", null, new Vector3(2.15f, 5.14f, -5.6f), 1f, 0f,
                new AirlinerSalvagePoint.LootEntry("진주", 6));
            AddLoot(ship, islandId, 5, "조타실 장비함", "crate_a", new Vector3(-1.55f, 7.5f, -4.9f), 1f, 81f,
                new AirlinerSalvagePoint.LootEntry("엔진부품", 1), new AirlinerSalvagePoint.LootEntry("진주", 2));
        }

        /// <summary>model이 없으면 선체 모델에 이미 있는 물건(강판, 금고) 위에 조준 상자만 둔다. 그때 자리는 상자의 중심이다.</summary>
        private static void AddLoot(Transform ship, int islandId, int index, string label, string model,
            Vector3 position, float scale, float yaw, params AirlinerSalvagePoint.LootEntry[] loot)
        {
            var go = new GameObject("WreckLoot_" + index);
            go.transform.SetParent(ship, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);

            var box = go.AddComponent<BoxCollider>();
            if (model != null)
            {
                Mesh mesh = BuildPieceModels.LoadMesh("Models/" + model);
                if (mesh != null)
                {
                    Material wood = ResourceVisualLibrary.GetMaterial(new Color(0.34f, 0.27f, 0.19f), "wood");
                    SetUnderwater(StructureVisualBuilder.CreateMeshPart(go.transform, "Crate", mesh,
                        Vector3.zero, Vector3.one * scale, Quaternion.identity, wood).GetComponent<MeshRenderer>());
                }
                box.size = new Vector3(0.86f, 0.70f, 0.78f) * scale;    // crate_a 실측 0.82 x 0.66 x 0.74
                box.center = new Vector3(0f, 0.34f * scale, 0f);
            }
            else
            {
                // 선체보다 조금 커야 조준선이 이 상자에 먼저 닿는다.
                box.size = index == 2 ? new Vector3(1.70f, 0.72f, 2.75f) : new Vector3(1.10f, 0.94f, 0.94f);
            }

            var salvage = go.AddComponent<AirlinerSalvagePoint>();
            salvage.displayName = label;
            salvage.loot = loot;
            points[islandId * 100 + index] = salvage;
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

        // ── 물 위의 표시 ─────────────────────────────────────────────────────────

        /// <summary>배가 가라앉은 자리에 떠 있는 구명튜브와 짐. 물 위에서는 바닥이 보이지 않아 이것이 유일한 단서다.</summary>
        private static GameObject BuildSurfaceMarker(Transform parent, Vector3 shipPosition, float seaLevel)
        {
            var marker = new GameObject("DeepWreckMarker");
            marker.transform.SetParent(parent, false);
            marker.transform.position = new Vector3(shipPosition.x, seaLevel, shipPosition.z);

            Material wood = ResourceVisualLibrary.GetMaterial(new Color(0.42f, 0.33f, 0.23f), "wood");
            Material metal = ResourceVisualLibrary.GetMaterial(new Color(0.36f, 0.24f, 0.17f), "metal");
            Material orange = ResourceVisualLibrary.GetMaterial(new Color(0.86f, 0.30f, 0.09f), "noise");
            Material white = ResourceVisualLibrary.GetMaterial(new Color(0.86f, 0.85f, 0.80f), "noise");

            Float(marker.transform, "deepwreck_buoy", new Vector3(0.4f, 0.02f, -0.6f), Quaternion.Euler(7f, 40f, 0f), 1.25f, orange, white);
            Float(marker.transform, "deepwreck_buoy", new Vector3(-3.1f, 0.02f, 2.2f), Quaternion.Euler(-5f, 130f, 9f), 1.25f, orange, white);
            Float(marker.transform, "barrel_a", new Vector3(2.6f, 0.05f, 1.7f), Quaternion.Euler(0f, 25f, 90f), 1f, metal);
            Float(marker.transform, "barrel_a", new Vector3(-1.7f, -0.02f, -2.4f), Quaternion.Euler(0f, 110f, 82f), 1f, metal);
            Float(marker.transform, "crate_a", new Vector3(-1.2f, -0.42f, 0.9f), Quaternion.Euler(9f, 15f, 12f), 1f, wood);
            Float(marker.transform, "plankpile_a", new Vector3(1.5f, -0.10f, -2.9f), Quaternion.Euler(0f, 70f, 3f), 1f, wood);
            Float(marker.transform, "plankpile_a", new Vector3(3.9f, -0.12f, -0.9f), Quaternion.Euler(2f, -20f, 0f), 0.8f, wood);
            return marker;
        }

        private static void Float(Transform marker, string model, Vector3 position, Quaternion rotation, float scale, params Material[] materials)
        {
            Mesh mesh = BuildPieceModels.LoadMesh("Models/" + model);
            if (mesh != null)
                StationModels.AttachMesh(marker, "Drift_" + model, mesh, materials, position, rotation, Vector3.one * scale);
        }

        /// <summary>가까울 때만 배를 켜고, 표시물을 파도에 띄운다.</summary>
        private sealed class DeepWreckDriver : MonoBehaviour
        {
            private const float ShipActiveDistance = 110f;      // 물속에서 보이는 거리는 20~40m다
            private const float MarkerActiveDistance = 320f;

            public GameObject ship;
            public Transform marker;
            public Vector3 center;
            public float seaLevel;

            private Transform[] drifts;
            private Vector3[] rest;

            private void Start()
            {
                drifts = new Transform[marker.childCount];
                rest = new Vector3[drifts.Length];
                for (int i = 0; i < drifts.Length; i++)
                {
                    drifts[i] = marker.GetChild(i);
                    rest[i] = drifts[i].position;
                }
            }

            private void LateUpdate()
            {
                Camera view = Camera.main;
                if (view == null)
                    return;

                Vector3 to = view.transform.position - center;
                float distance = to.x * to.x + to.z * to.z;
                SetActive(ship, distance < ShipActiveDistance * ShipActiveDistance);
                bool markerVisible = distance < MarkerActiveDistance * MarkerActiveDistance;
                SetActive(marker.gameObject, markerVisible);
                if (!markerVisible)
                    return;

                for (int i = 0; i < drifts.Length; i++)
                {
                    Vector3 p = rest[i];
                    p.y += OceanWaves.VisualSurfaceY(p, seaLevel) - seaLevel;
                    drifts[i].position = p;
                }
            }

            private static void SetActive(GameObject go, bool active)
            {
                if (go.activeSelf != active)
                    go.SetActive(active);
            }
        }

        // ── 재질과 잡일 ──────────────────────────────────────────────────────────

        private static readonly Dictionary<string, Material> surfaces = new Dictionary<string, Material>();

        private static Material Surface(string texture)
        {
            if (!surfaces.TryGetValue(texture, out Material material) || material == null)
            {
                material = BuildPieceVisualBuilder.CreateSurfaceMaterial(Color.white, texture, Vector2.one, 0f, 0.18f);
                surfaces[texture] = material;
            }
            return material;
        }

        private static Material WaterMaterial()
        {
            if (waterMaterial == null)
            {
                var shader = Resources.Load<Shader>("Shaders/MGPocketWater");
                if (shader != null)
                    waterMaterial = new Material(shader) { name = "WreckWater", hideFlags = HideFlags.HideAndDontSave };
            }
            // 셰이더를 못 찾으면 단색 반투명 판으로 대신한다.
            if (waterMaterial == null)
                waterMaterial = BuildPieceVisualBuilder.CreateTransparentMaterial(new Color(0.55f, 0.82f, 0.84f), 0.34f);
            return waterMaterial;
        }

        private static MeshRenderer SetUnderwater(MeshRenderer renderer)
        {
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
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
