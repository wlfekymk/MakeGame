using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace MakeGame.Systems
{
    /// <summary>
    /// 바닷속 군락. 산호밭, 바다풀밭, 갈조 숲, 잔돌을 카메라 둘레에만 심어 인스턴싱으로 그린다.
    ///
    /// SeabedFloraSpawner의 산호와 해초(채집물, 자리 예약 포함)는 그대로 두고, 그 사이의 맨모래를 채우는 순수 장식이다.
    /// 정해진 자리에 놓는 산호도 같은 모델과 재질을 쓴다(SeabedGarden.Coral.cs).
    /// 자리는 월드 좌표 해시로 정하므로 난수 흐름을 쓰지 않고, 같은 자리는 언제나 같은 모습이다.
    /// 충돌체가 없고 저장하지 않는다. 구역(8m)마다 카메라가 다가왔을 때 처음 한 번만 심고, 멀어지면 버린다.
    /// 위에서 쏜 광선이 해저나 섬 바닥에 바로 닿은 자리에만 심으므로 동굴 지붕, 난파선, 바위 위에는 생기지 않는다.
    /// </summary>
    public static partial class SeabedGarden
    {
        /// <summary>끄면 군락을 그리지도 심지도 않는다(그리는 시간을 비교할 때 쓴다).</summary>
        public static bool Enabled = true;

        private const float CellSize = 8f;
        private const int Steps = 12;               // 한 구역의 한 변에 심을 자리 수(간격 약 0.67m)
        private const float ViewDistance = 36f;     // 물속 안개에 묻히는 거리
        private const float NearDistance = 10f;     // 이 안은 가까운 판
        // 물 밖에서 내려다볼 때. 시선이 지나는 물이 길면 물빛에 묻혀 안 보이므로 그리지 않는다. 눈이 수면에 가까워지는
        // 동안(DryHeight에서 WetHeight까지) 미리 다 자라게 해, 물에 들어간 순간에 갑자기 나타나지 않는다.
        private const float DryReach = 11f;         // 물 밖에서 보이는 물의 길이(m). 셰이더가 끝 3m에서 줄인다
        private const float CloseDistance = 2.4f;   // 이 안은 고운 판(있는 종류만)
        private const float WetReach = ViewDistance + 4f;
        private const float DryNearDistance = 6.5f;
        private const float WetHeight = 0.25f, DryHeight = 1.3f;
        private const float ReachMargin = 1.5f;     // 다시 고르기 전까지 움직일 여유
        private const float MaxEyeHeight = 25f;     // 수면에서 이보다 높으면 그리지 않는다
        private const float TopClearance = 0.6f;    // 광선을 쏘기 시작하는 수심. 뗏목과 헤엄치는 사람에 걸리지 않는다
        private const float MaxDepth = 26f;
        private const float PlantMilliseconds = 1.5f;
        private const float EmptyLifetime = 6f;     // 바닥이 없던 구역을 다시 살펴보는 간격(초)
        private const int BatchSize = 511;

        private enum Place { Reef, Meadow, Sand }

        private sealed class Species
        {
            public string model;
            public float height;                    // 모델 높이(m). 수면 위로 솟지 않게 크기를 누른다
            public float reef, meadow, sand;        // 자리마다 뽑힐 비중
            public float meadowKeep = 1f;           // 풀밭에서 뽑힌 뒤 실제로 심는 비율
            public float minDepth, maxDepth;
            public float minScale, maxScale;
            public float align;                     // 바닥 기울기를 따르는 정도
            public Color a, b, c, tip;
            public Vector4 detail;                  // 폴립, 골, 얼룩 비중과 요철 깊이(m)
            public float detailSize = 0.45f;
            public float sway, swayHeight = 1f, through, baseShade = 0.2f;
            public bool leaf;                       // 한 겹 잎이라 양면을 그린다
            public Mesh close, near, far;           // close는 산호와 해면에만 있다
            public Material material;
            public readonly Bucket closeItems = new Bucket(), nearItems = new Bucket(), farItems = new Bucket();
        }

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

        private static Color Rgb(float r, float g, float b, float a = 1f) => new Color(r, g, b, a);

        private static readonly Species[] AllSpecies =
        {
            new Species { model = "reef_staghorn", height = 0.61f, reef = 20f, minDepth = 1.4f, maxDepth = 10f, minScale = 0.7f, maxScale = 1.6f, align = 0.4f,
                a = Rgb(0.62f, 0.42f, 0.22f), b = Rgb(0.38f, 0.42f, 0.66f), c = Rgb(0.66f, 0.56f, 0.30f), tip = Rgb(0.96f, 0.90f, 0.82f, 0.85f),
                detail = new Vector4(1f, 0f, 0.35f, 0.004f), detailSize = 0.30f },
            new Species { model = "reef_table", height = 0.62f, reef = 9f, minDepth = 2f, maxDepth = 10f, minScale = 0.8f, maxScale = 1.8f, align = 0.2f,
                a = Rgb(0.52f, 0.42f, 0.26f), b = Rgb(0.36f, 0.46f, 0.42f), c = Rgb(0.58f, 0.36f, 0.34f), tip = Rgb(0.90f, 0.84f, 0.74f, 0.8f),
                detail = new Vector4(1f, 0f, 0.4f, 0.008f), detailSize = 0.55f, baseShade = 0.45f },
            new Species { model = "reef_brain", height = 0.38f, reef = 9f, sand = 0.6f, minDepth = 0.9f, maxDepth = 14f, minScale = 0.5f, maxScale = 1.6f, align = 0.6f,
                a = Rgb(0.56f, 0.52f, 0.26f), b = Rgb(0.34f, 0.46f, 0.28f), c = Rgb(0.62f, 0.44f, 0.30f), tip = Rgb(0.80f, 0.74f, 0.44f, 0.3f),
                detail = new Vector4(0f, 1f, 0.15f, 0.012f), detailSize = 0.42f },
            new Species { model = "reef_lobes", height = 0.45f, reef = 13f, sand = 0.5f, minDepth = 1f, maxDepth = 16f, minScale = 0.7f, maxScale = 1.7f, align = 0.6f,
                a = Rgb(0.58f, 0.50f, 0.28f), b = Rgb(0.50f, 0.36f, 0.52f), c = Rgb(0.42f, 0.50f, 0.32f), tip = Rgb(0.82f, 0.76f, 0.58f, 0.4f),
                detail = new Vector4(1f, 0f, 0.5f, 0.004f), detailSize = 0.28f },
            new Species { model = "reef_fan", height = 0.90f, reef = 11f, sand = 0.3f, minDepth = 3f, maxDepth = 24f, minScale = 0.6f, maxScale = 1.5f, align = 0.2f,
                a = Rgb(0.58f, 0.18f, 0.42f), b = Rgb(0.78f, 0.36f, 0.14f), c = Rgb(0.74f, 0.58f, 0.18f), tip = Rgb(0.92f, 0.62f, 0.62f, 0.45f),
                detail = new Vector4(1f, 0f, 0.3f, 0.002f), detailSize = 0.25f, sway = 0.05f, swayHeight = 0.9f },
            new Species { model = "reef_tubes", height = 0.52f, reef = 8f, sand = 0.4f, minDepth = 2.5f, maxDepth = 24f, minScale = 0.7f, maxScale = 1.7f, align = 0.3f,
                a = Rgb(0.80f, 0.60f, 0.16f), b = Rgb(0.58f, 0.32f, 0.58f), c = Rgb(0.72f, 0.36f, 0.22f), tip = Rgb(0.92f, 0.82f, 0.58f, 0.5f),
                detail = new Vector4(0.3f, 0.3f, 1f, 0.007f), detailSize = 0.35f },
            new Species { model = "reef_fingers", height = 0.38f, reef = 15f, minDepth = 0.9f, maxDepth = 9f, minScale = 0.7f, maxScale = 1.5f, align = 0.6f,
                a = Rgb(0.74f, 0.38f, 0.42f), b = Rgb(0.60f, 0.52f, 0.24f), c = Rgb(0.50f, 0.36f, 0.60f), tip = Rgb(0.95f, 0.84f, 0.72f, 0.6f),
                detail = new Vector4(1f, 0f, 0.3f, 0.004f), detailSize = 0.24f },
            new Species { model = "reef_anemone", height = 0.26f, reef = 5f, sand = 0.4f, minDepth = 1f, maxDepth = 14f, minScale = 0.8f, maxScale = 1.6f, align = 0.8f,
                a = Rgb(0.62f, 0.56f, 0.34f), b = Rgb(0.42f, 0.58f, 0.42f), c = Rgb(0.72f, 0.46f, 0.42f), tip = Rgb(0.86f, 0.52f, 0.80f, 0.8f),
                detail = new Vector4(0f, 0f, 0.3f, 0f), sway = 0.05f, swayHeight = 0.22f, through = 0.6f, baseShade = 0.12f },
            new Species { model = "reef_grass", height = 0.52f, meadow = 92f, reef = 2f, sand = 1.6f, minDepth = 0.9f, maxDepth = 12f, minScale = 0.8f, maxScale = 1.6f, align = 0.5f,
                a = Rgb(0.26f, 0.42f, 0.10f), b = Rgb(0.34f, 0.46f, 0.13f), c = Rgb(0.20f, 0.36f, 0.12f), tip = Rgb(0.52f, 0.54f, 0.24f, 0.6f),
                sway = 0.17f, swayHeight = 0.6f, through = 0.7f, baseShade = 0.25f, leaf = true },
            new Species { model = "reef_weed", height = 0.80f, meadowKeep = 0.6f, meadow = 5f, reef = 7f, sand = 1.4f, minDepth = 1.4f, maxDepth = 18f, minScale = 0.7f, maxScale = 1.4f, align = 0.2f,
                a = Rgb(0.42f, 0.34f, 0.11f), b = Rgb(0.48f, 0.18f, 0.16f), c = Rgb(0.32f, 0.40f, 0.13f), tip = Rgb(0.66f, 0.56f, 0.26f, 0.5f),
                sway = 0.15f, swayHeight = 0.8f, through = 0.6f, baseShade = 0.3f, leaf = true },
            new Species { model = "reef_kelp", height = 3.33f, meadowKeep = 0.25f, meadow = 9f, reef = 1.2f, minDepth = 4.5f, maxDepth = 20f, minScale = 0.7f, maxScale = 1.7f,
                a = Rgb(0.36f, 0.32f, 0.10f), b = Rgb(0.42f, 0.38f, 0.12f), c = Rgb(0.30f, 0.34f, 0.11f), tip = Rgb(0.62f, 0.52f, 0.20f, 0.6f),
                sway = 0.55f, swayHeight = 3.2f, through = 0.8f, baseShade = 0.8f, leaf = true },
            new Species { model = "reef_rubble", height = 0.12f, reef = 10f, meadow = 0.5f, sand = 3.4f, minDepth = 0.7f, maxDepth = 26f, minScale = 0.7f, maxScale = 1.8f, align = 0.9f,
                a = Rgb(0.3f, 0.3f, 0.27f), b = Rgb(0.3f, 0.3f, 0.27f), c = Rgb(0.3f, 0.3f, 0.27f), tip = Rgb(0.3f, 0.3f, 0.27f, 0f),
                detail = new Vector4(0f, 0f, 1f, 0.02f), detailSize = 0.6f, baseShade = 0.06f },
            new Species { model = "reef_star", height = 0.04f, reef = 1.5f, meadow = 0.6f, sand = 1.6f, minDepth = 0.7f, maxDepth = 26f, minScale = 0.7f, maxScale = 1.5f, align = 1f,
                a = Rgb(0.72f, 0.26f, 0.12f), b = Rgb(0.30f, 0.34f, 0.62f), c = Rgb(0.74f, 0.52f, 0.22f), tip = Rgb(0.88f, 0.66f, 0.44f, 0.3f),
                detail = new Vector4(1f, 0f, 0.3f, 0.002f), detailSize = 0.20f, baseShade = 0.01f },
            new Species { model = "reef_urchin", height = 0.22f, reef = 2f, sand = 0.9f, minDepth = 1f, maxDepth = 18f, minScale = 0.8f, maxScale = 1.4f, align = 0.8f,
                a = Rgb(0.055f, 0.045f, 0.07f), b = Rgb(0.13f, 0.06f, 0.10f), c = Rgb(0.07f, 0.06f, 0.05f), tip = Rgb(0.20f, 0.13f, 0.20f, 0.4f),
                baseShade = 0.06f },
        };

        private struct Plant
        {
            public Matrix4x4 matrix;
            public byte species;
        }

        private sealed class Cell
        {
            public Plant[] plants;
            public Bounds bounds;
            public Collider ground;     // 월드를 다시 만들면 사라지므로, 함께 버릴 때를 안다
            public float expires;       // 빈 구역을 버리는 시각
        }

        private static readonly Dictionary<long, Cell> cells = new Dictionary<long, Cell>();
        private static readonly List<long> staleCells = new List<long>();
        private static readonly List<Plant> planting = new List<Plant>();
        private static readonly List<Bounds> obstacles = new List<Bounds>();
        private static Collider[] overlap = new Collider[64];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            Enabled = true;
            cells.Clear();
            rootedCorals.Clear();
            glowMaterials.Clear();
            foreach (Species species in AllSpecies)
            {
                species.close = null;
                species.near = null;
                species.far = null;
                species.material = null;
            }
        }

        // ── 심기 ───────────────────────────────────────────────────────────────

        private static bool IsGround(Collider collider)
        {
            return collider is MeshCollider
                && (collider.name.StartsWith(SeabedGenerator.SeabedNamePrefix) || collider.name.StartsWith("Island_"));
        }

        private static Cell PlantCell(int cx, int cz, float seaLevel)
        {
            var cell = new Cell { expires = Time.unscaledTime + EmptyLifetime };
            float top = seaLevel - TopClearance;
            var middle = new Vector3((cx + 0.5f) * CellSize, top, (cz + 0.5f) * CellSize);
            // 대부분의 바다는 바닥이 없다. 다섯 자리에서 닿는 것이 없으면 그만둔다.
            bool any = false;
            for (int i = 0; i < 5 && !any; i++)
            {
                float ox = i == 0 ? 0f : (i & 1) == 0 ? 3.5f : -3.5f, oz = i == 0 ? 0f : i < 3 ? 3.5f : -3.5f;
                any = Physics.Raycast(middle + new Vector3(ox, 0f, oz), Vector3.down, MaxDepth, ~0, QueryTriggerInteraction.Ignore);
            }
            if (!any)
                return cell;

            CollectObstacles(middle);
            planting.Clear();
            for (int iz = 0; iz < Steps; iz++)
            {
                for (int ix = 0; ix < Steps; ix++)
                    TryPlant(cell, cx * Steps + ix, cz * Steps + iz, seaLevel, top);
            }
            PlantRooted(cell, cx, cz, top);
            if (planting.Count == 0)
                return cell;

            cell.plants = planting.ToArray();
            cell.bounds = new Bounds(planting[0].matrix.GetColumn(3), Vector3.zero);
            foreach (Plant plant in planting)
                cell.bounds.Encapsulate((Vector3)plant.matrix.GetColumn(3));
            cell.bounds.Expand(3f);
            return cell;
        }

        /// <summary>조개, 채집하는 해초, 화물, 바위처럼 이미 놓인 것의 자리를 모은다.</summary>
        private static void CollectObstacles(Vector3 middle)
        {
            obstacles.Clear();
            var half = new Vector3(CellSize * 0.5f + 1f, MaxDepth * 0.5f, CellSize * 0.5f + 1f);
            Vector3 center = middle + Vector3.down * (MaxDepth * 0.5f);
            int count = Physics.OverlapBoxNonAlloc(center, half, overlap, Quaternion.identity, ~0, QueryTriggerInteraction.Collide);
            while (count == overlap.Length)
            {
                overlap = new Collider[overlap.Length * 2];
                count = Physics.OverlapBoxNonAlloc(center, half, overlap, Quaternion.identity, ~0, QueryTriggerInteraction.Collide);
            }
            for (int i = 0; i < count; i++)
            {
                Collider collider = overlap[i];
                overlap[i] = null;
                if (collider == null || IsGround(collider) || collider.attachedRigidbody != null)
                    continue;
                Bounds b = collider.bounds;
                if (b.size.x > 7f || b.size.z > 7f)
                    continue; // 큰 것은 광선이 걸러 낸다
                b.Expand(new Vector3(0.5f, 0f, 0.5f));
                obstacles.Add(b);
            }
        }

        private static void TryPlant(Cell cell, int gx, int gz, float seaLevel, float top)
        {
            const float step = CellSize / Steps;
            float x = (gx + 0.5f + (Hash(gx, gz, 1u) - 0.5f) * 0.9f) * step;
            float z = (gz + 0.5f + (Hash(gx, gz, 2u) - 0.5f) * 0.9f) * step;

            // 큰 무리(약 17m)와 그 가장자리를 헝클어뜨리는 작은 무늬(약 5m)
            float rough = (Noise(x, z, 5f, 11u) - 0.5f) * 0.22f;
            float reef = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.51f, 0.63f, Noise(x, z, 17f, 12u) + rough));
            float meadow = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.47f, 0.57f, Noise(x, z, 21f, 13u) + rough)) * (1f - reef);

            float roll = Hash(gx, gz, 3u);
            float reefChance = reef * 0.62f, meadowChance = meadow * 0.95f;
            Place place;
            if (roll < reefChance)
                place = Place.Reef;
            else if (roll < reefChance + meadowChance)
                place = Place.Meadow;
            else if (roll < reefChance + meadowChance + 0.075f)
                place = Place.Sand;
            else
                return;

            if (!Physics.Raycast(new Vector3(x, top, z), Vector3.down, out RaycastHit hit, MaxDepth, ~0, QueryTriggerInteraction.Ignore)
                || !IsGround(hit.collider) || hit.normal.y < 0.6f)
                return;
            foreach (Bounds b in obstacles)
            {
                if (x > b.min.x && x < b.max.x && z > b.min.z && z < b.max.z)
                    return;
            }

            float depth = seaLevel - hit.point.y;
            int index = Pick(place, depth, Hash(gx, gz, 4u), Noise(x, z, 7f, 14u));
            if (index < 0)
                return;
            Species kind = AllSpecies[index];
            // 갈조와 덤불은 한 포기가 넓어서 풀처럼 빽빽하면 앞이 막힌다.
            if (place == Place.Meadow && Hash(gx, gz, 7u) > kind.meadowKeep)
                return;
            float size = Hash(gx, gz, 5u);
            // 작은 것이 많고 큰 것이 드물다. 무리 가운데일수록 크다.
            float scale = Mathf.Lerp(kind.minScale, kind.maxScale, size * size * 0.8f + 0.2f * (place == Place.Reef ? reef : meadow));
            scale = Mathf.Min(scale, (depth - 0.45f) / kind.height);
            if (scale < kind.minScale * 0.6f)
                return;

            float turn = Hash(gx, gz, 6u);
            Quaternion lean = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, hit.normal), kind.align);
            planting.Add(new Plant
            {
                species = (byte)index,
                matrix = Matrix4x4.TRS(hit.point - new Vector3(0f, 0.01f, 0f), lean * Quaternion.Euler(0f, turn * 360f, 0f), Vector3.one * scale),
            });
            cell.ground = hit.collider;
        }

        /// <summary>수심에 맞는 종류 가운데 하나를 고른다. clump에 따라 무리마다 많은 종류가 달라진다.</summary>
        private static int Pick(Place place, float depth, float roll, float clump)
        {
            float total = 0f;
            for (int i = 0; i < AllSpecies.Length; i++)
                total += Weight(i, place, depth, clump);
            if (total <= 0f)
                return -1;
            float at = roll * total;
            for (int i = 0; i < AllSpecies.Length; i++)
            {
                float weight = Weight(i, place, depth, clump);
                if (weight <= 0f)
                    continue;
                at -= weight;
                if (at < 0f)
                    return i;
            }
            return -1;
        }

        private static float Weight(int i, Place place, float depth, float clump)
        {
            Species kind = AllSpecies[i];
            float weight = place == Place.Reef ? kind.reef : place == Place.Meadow ? kind.meadow : kind.sand;
            if (weight <= 0f || depth < kind.minDepth || depth > kind.maxDepth)
                return 0f;
            if (place != Place.Reef)
                return weight;
            float phase = Mathf.Repeat(clump * 4f + i * 0.37f, 1f);
            return weight * (phase < 0.45f ? 2.2f : 0.35f);
        }

        private static float Hash(int x, int z, uint salt)
        {
            unchecked
            {
                uint h = (uint)(x * 73856093) ^ (uint)(z * 19349663) ^ (salt + 0x5EA6u) * 0x9E3779B9u;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / (float)0x1000000u;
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

        // ── 그리기 ─────────────────────────────────────────────────────────────

        /// <summary>한 종류의 모델과 재질을 준비한다. 못 찾은 것은 다음에 부를 때 다시 찾는다.</summary>
        private static bool PrepareSpecies(Species species)
        {
            if (species.near == null)
                species.near = LoadMesh(species.model);
            if (species.far == null)
                species.far = LoadMesh(species.model + "_lod1");
            if (species.close == null && Array.IndexOf(CoralModels, species.model) >= 0)
                species.close = LoadMesh(species.model + "_hi");
            if (species.material == null)
            {
                var shader = Resources.Load<Shader>("Shaders/MGSeaGarden");
                var detail = Resources.Load<Texture2D>("Textures/reef_detail");
                if (shader == null || detail == null)
                    return false;
                species.material = CreateMaterial(species, shader, detail);
            }
            return species.near != null && species.far != null;
        }

        private static Mesh LoadMesh(string model)
        {
            var prefab = Resources.Load<GameObject>("Models/" + model);
            var filter = prefab != null ? prefab.GetComponentInChildren<MeshFilter>(true) : null;
            return filter != null ? filter.sharedMesh : null;
        }

        private static Material CreateMaterial(Species species, Shader shader, Texture2D detail)
        {
            var material = new Material(shader)
            {
                name = species.model,
                hideFlags = HideFlags.HideAndDontSave,
                enableInstancing = true,
            };
            material.SetTexture("_DetailMap", detail);
            material.SetColor("_ColorA", species.a);
            material.SetColor("_ColorB", species.b);
            material.SetColor("_ColorC", species.c);
            material.SetColor("_TipColor", species.tip);
            material.SetVector("_DetailMix", species.detail);
            material.SetFloat("_DetailSize", species.detailSize);
            material.SetFloat("_SwayAmount", species.sway);
            material.SetFloat("_SwayHeight", species.swayHeight);
            material.SetFloat("_Through", species.through);
            material.SetFloat("_BaseShade", species.baseShade);
            material.SetFloat("_FadeEnd", ViewDistance);
            material.SetFloat("_TopHeight", species.height);
            material.SetFloat("_Cull", species.leaf ? 0f : 2f);
            return material;
        }

        private sealed class SeabedGardenDriver : MonoBehaviour
        {
            private static readonly int TimeId = Shader.PropertyToID("_GardenTime");
            private static readonly int SeaLevelId = Shader.PropertyToID("_SeaLevel");
            private static readonly int EyeAboveId = Shader.PropertyToID("_EyeAbove");
            private static readonly int WaterReachId = Shader.PropertyToID("_WaterReach");

            private readonly System.Diagnostics.Stopwatch watch = new System.Diagnostics.Stopwatch();
            private Camera targetCamera;
            private WorldMapManager worldMap;
            private Vector3 selectedPosition;
            private Vector3 selectedForward;
            private float selectedFov;
            private float eyeAbove, waterReach = WetReach, selectedReach, nearDistance = NearDistance;
            private bool selectionDirty = true;
            private bool ready;
            private float nextProbe, nextSweep;

            [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
            private static void Bootstrap()
            {
                SceneManager.sceneLoaded += (scene, mode) =>
                {
                    if (FindAnyObjectByType<SeabedGardenDriver>() != null)
                        return;
                    cells.Clear();
                    new GameObject("SeabedGardenDriver").AddComponent<SeabedGardenDriver>();
                };
            }

            private void OnDestroy()
            {
                foreach (Species species in AllSpecies)
                {
                    if (species.material != null)
                        Destroy(species.material);
                    species.material = null;
                }
                DestroyGlowMaterials();
                rootedCorals.Clear();
            }

            private void LateUpdate()
            {
                if (!Enabled)
                    return;
                if (targetCamera == null)
                    targetCamera = Camera.main;
                if (worldMap == null && Time.frameCount % 60 == 0)
                    worldMap = FindAnyObjectByType<WorldMapManager>();
                if (targetCamera == null || worldMap == null)
                    return;

                Vector3 eye = targetCamera.transform.position;
                float seaLevel = worldMap.seaLevel;
                eyeAbove = Mathf.Max(0f, eye.y - OceanWaves.VisualSurfaceY(eye, seaLevel));
                float dry = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(WetHeight, DryHeight, eyeAbove));
                waterReach = Mathf.Lerp(WetReach, DryReach, dry);
                nearDistance = Mathf.Lerp(NearDistance, DryNearDistance, dry);
                if (eye.y > seaLevel + MaxEyeHeight || !EnsureAssets())
                    return;

                Sweep(eye);
                PlantNear(eye, seaLevel);

                Vector3 forward = targetCamera.transform.forward;
                if (selectionDirty || Mathf.Abs(waterReach - selectedReach) > 1f || (eye - selectedPosition).sqrMagnitude > 0.5f * 0.5f
                    || Vector3.Dot(forward, selectedForward) < 0.9962f || Mathf.Abs(targetCamera.fieldOfView - selectedFov) > 1f)
                    Select(eye, forward, seaLevel);
                Draw(eye, seaLevel);
            }

            /// <summary>모델과 재질을 준비한다. 아직 없으면 1초 뒤에 다시 살펴본다.</summary>
            private bool EnsureAssets()
            {
                if (ready && AllSpecies[0].material != null)
                    return true;
                if (Time.unscaledTime < nextProbe)
                    return false;
                nextProbe = Time.unscaledTime + 1f;

                ready = true;
                foreach (Species species in AllSpecies)
                    ready &= PrepareSpecies(species);
                selectionDirty = true;
                return ready;
            }

            /// <summary>멀어졌거나 바닥이 사라진 구역을 버린다.</summary>
            private void Sweep(Vector3 eye)
            {
                if (Time.unscaledTime < nextSweep)
                    return;
                nextSweep = Time.unscaledTime + 0.5f;
                staleCells.Clear();
                const float keep = ViewDistance + CellSize * 3f;
                foreach (KeyValuePair<long, Cell> pair in cells)
                {
                    float dx = ((int)(pair.Key >> 32) + 0.5f) * CellSize - eye.x, dz = ((int)pair.Key + 0.5f) * CellSize - eye.z;
                    Cell cell = pair.Value;
                    bool gone = cell.plants == null ? Time.unscaledTime > cell.expires
                        : cell.ground == null || !cell.ground.gameObject.activeInHierarchy;
                    if (gone || dx * dx + dz * dz > keep * keep)
                        staleCells.Add(pair.Key);
                }
                foreach (long key in staleCells)
                {
                    selectionDirty |= cells[key].plants != null;
                    cells.Remove(key);
                }
            }

            /// <summary>가까운 구역부터 정해진 시간만큼 심는다.</summary>
            private void PlantNear(Vector3 eye, float seaLevel)
            {
                watch.Restart();
                int cx = Mathf.FloorToInt(eye.x / CellSize), cz = Mathf.FloorToInt(eye.z / CellSize);
                int rings = Mathf.CeilToInt(ViewDistance / CellSize);
                for (int ring = 0; ring <= rings; ring++)
                {
                    for (int oz = -ring; oz <= ring; oz++)
                    {
                        // 고리의 테두리만 훑는다
                        int stride = Mathf.Abs(oz) == ring ? 1 : Mathf.Max(1, ring * 2);
                        for (int ox = -ring; ox <= ring; ox += stride)
                        {
                            long key = CellKey(cx + ox, cz + oz);
                            if (cells.ContainsKey(key))
                                continue;
                            Cell cell = PlantCell(cx + ox, cz + oz, seaLevel);
                            cells[key] = cell;
                            selectionDirty |= cell.plants != null;
                            if (watch.Elapsed.TotalMilliseconds > PlantMilliseconds)
                                return;
                        }
                    }
                }
            }

            /// <summary>보이는 포기를 종류와 거리별 묶음에 담는다. 등 뒤의 것은 5m 안쪽만 남긴다.</summary>
            private void Select(Vector3 eye, Vector3 forward, float seaLevel)
            {
                selectionDirty = false;
                selectedReach = waterReach;
                selectedPosition = eye;
                selectedForward = forward;
                selectedFov = targetCamera.fieldOfView;
                foreach (Species species in AllSpecies)
                {
                    species.closeItems.count = 0;
                    species.nearItems.count = 0;
                    species.farItems.count = 0;
                }

                float tan = Mathf.Tan(targetCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
                float cone = Mathf.Cos(Mathf.Min(170f, Mathf.Atan(tan * Mathf.Sqrt(1f + targetCamera.aspect * targetCamera.aspect)) * Mathf.Rad2Deg + 14f) * Mathf.Deg2Rad);
                foreach (Cell cell in cells.Values)
                {
                    if (cell.plants == null || cell.bounds.SqrDistance(eye) > ViewDistance * ViewDistance)
                        continue;
                    foreach (Plant plant in cell.plants)
                    {
                        float x = plant.matrix.m03 - eye.x, y = plant.matrix.m13 - eye.y, z = plant.matrix.m23 - eye.z;
                        float distance = Mathf.Sqrt(x * x + y * y + z * z);
                        if (distance > ViewDistance || (distance > 5f && x * forward.x + y * forward.y + z * forward.z < cone * distance))
                            continue;
                        Species species = AllSpecies[plant.species];
                        float under = Mathf.Max(seaLevel - plant.matrix.m13 - species.height * plant.matrix.GetColumn(1).magnitude, 0.3f);
                        if (WaterPath(distance, under) > waterReach + ReachMargin)
                            continue;
                        if (distance < CloseDistance && species.close != null)
                            species.closeItems.Add(plant.matrix);
                        else
                            (distance < nearDistance ? species.nearItems : species.farItems).Add(plant.matrix);
                    }
                }
            }

            /// <summary>눈에서 포기까지의 시선 가운데 물속을 지나는 길이. MGSeaGarden의 waterPath와 같은 식이다.</summary>
            private float WaterPath(float distance, float under)
            {
                return distance * under / (under + eyeAbove);
            }

            private void Draw(Vector3 eye, float seaLevel)
            {
                var bounds = new Bounds(eye, Vector3.one * (ViewDistance * 2f + 12f));
                float now = VisualClock.Now;
                foreach (Material material in glowMaterials.Values)
                    PushFrame(material, now, seaLevel);
                foreach (Species species in AllSpecies)
                {
                    PushFrame(species.material, now, seaLevel); // 따로 놓은 산호도 이 재질을 쓴다
                    if (species.closeItems.count + species.nearItems.count + species.farItems.count == 0)
                        continue;
                    var rparams = new RenderParams(species.material)
                    {
                        worldBounds = bounds,
                        shadowCastingMode = ShadowCastingMode.Off,
                        receiveShadows = false,
                    };
                    DrawBucket(rparams, species.close, species.closeItems);
                    DrawBucket(rparams, species.near, species.nearItems);
                    DrawBucket(rparams, species.far, species.farItems);
                }
            }

            private void PushFrame(Material material, float now, float seaLevel)
            {
                if (material == null)
                    return;
                material.SetFloat(TimeId, now);
                material.SetFloat(SeaLevelId, seaLevel);
                material.SetFloat(EyeAboveId, eyeAbove);
                material.SetFloat(WaterReachId, waterReach);
            }

            private static void DrawBucket(in RenderParams rparams, Mesh mesh, Bucket bucket)
            {
                for (int start = 0; start < bucket.count; start += BatchSize)
                    Graphics.RenderMeshInstanced(rparams, mesh, 0, bucket.items, Mathf.Min(BatchSize, bucket.count - start), start);
            }
        }
    }
}
