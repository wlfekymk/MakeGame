using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬에 걸어 들어가는 동굴을 놓는다. 지면에 구멍을 내고, 벽과 종유석과 물웅덩이를 만들고, 건축과 비가 읽는
    /// CaveVolume을 채운다. 모양은 CaveShape, 메시는 CaveMesher가 맡는다.
    ///
    /// 섬 지형을 만드는 자리(WorldMapManager.CreateProceduralIslandTerrain)에서 바로 부른다. 초목과 자원을 놓기 전에
    /// 충돌체가 있어야 하고, 불러온 건축물도 그 직후에 되살아나기 때문이다.
    /// </summary>
    public static class IslandCaves
    {
        private static Shader caveShader;
        private static readonly int RockColorId = Shader.PropertyToID("_RockColor");
        private static readonly int FloorMossId = Shader.PropertyToID("_FloorMoss");
        private static readonly int EarthColorId = Shader.PropertyToID("_EarthColor");

        /// <summary>이 섬의 동굴 모양. 동굴이 없는 섬이면 null이다. 구멍 자리도 지형에 적어 둔다.</summary>
        public static CaveShape Plan(IslandTerrainShape land, int islandId)
        {
            land.openings.Clear();
            land.cavePlants.Clear();
            if (!land.cave.valid)
                return null;

            // 시작 섬의 굴은 공개된 모양 그대로 둔다.
            CaveShape cave = land.form == IslandTerrainShape.Form.Start
                ? CaveShape.Hillside(land, 5f, 5f, 5.5f, islandId + 1)
                : CaveShape.Create(land, islandId + 1);
            for (int i = 0; i < cave.shafts.Count; i++)
            {
                CaveShape.Shaft s = cave.shafts[i];
                land.openings.Add(new IslandTerrainShape.Opening { x = s.x, z = s.z,
                    // 걸친 바위가 없는 구멍은 가장자리가 반지름의 20%까지 흔들린다.
                    radius = s.barred ? s.radius + 0.7f : s.radius * 1.2f + 0.5f });
            }
            for (int i = 0; i < cave.mouths.Count; i++)
            {
                CaveShape.Mouth m = cave.mouths[i];
                land.openings.Add(new IslandTerrainShape.Opening { x = m.x, z = m.z, radius = m.width * 0.5f + 0.8f });
            }
            if (cave.kind == CaveKind.Collapsed)
                PlanPlants(land, cave, islandId);
            return cave;
        }

        /// <summary>
        /// 무너진 천장 아래의 숲. 빛이 드는 가운데에 나무 하나와 넓은 잎, 둘레에 고사리를 두고 구멍 가장자리에서 덩굴을 늘어뜨린다.
        /// 입구에서 방 가운데로 들어오는 쪽은 비워 걷는 데 걸리지 않게 한다.
        /// </summary>
        private static void PlanPlants(IslandTerrainShape land, CaveShape cave, int islandId)
        {
            CaveShape.Chamber room = cave.chambers[0];
            CaveShape.Shaft hole = cave.shafts[0];
            float entry = Mathf.Atan2(land.cave.outZ, land.cave.outX), depth = land.Height(hole.x, hole.z) - room.floorY;
            var random = new System.Random(islandId * 7919 + 17);
            // 야자 한 그루가 안쪽에서 구멍 위로 솟는다. 활엽수는 우듬지가 구멍을 막아 굴이 캄캄해진다.
            // ForestField.FirstPalm은 가장 작은 야자(모델 7.5m)다.
            float treeAngle = entry + Mathf.PI + 0.5f;
            AddPlant(land, true, ForestField.FirstPalm, hole.x + Mathf.Cos(treeAngle) * hole.radius * 0.5f, room.floorY - 0.1f,
                hole.z + Mathf.Sin(treeAngle) * hole.radius * 0.5f, random, Mathf.Clamp((depth + 3.4f) / 7.5f, 1f, 1.7f));

            byte[] tall = { 2, 4, 3, 5, 6, 2 };
            for (int i = 0; i < 26; i++)
            {
                float angle = entry + 0.75f + (Mathf.PI * 2f - 1.5f) * (float)random.NextDouble();
                float away = Mathf.Sqrt((float)random.NextDouble()) * Mathf.Min(hole.radius + 0.9f, room.radiusX - 1f);
                byte kind = i < tall.Length ? tall[i] : (byte)(i & 1);
                AddPlant(land, false, kind, hole.x + Mathf.Cos(angle) * away, room.floorY - 0.05f, hole.z + Mathf.Sin(angle) * away,
                    random, 0.65f + 0.4f * (float)random.NextDouble());
            }
            int vines = Mathf.RoundToInt(hole.radius * 3.4f);
            for (int i = 0; i < vines; i++)
            {
                float angle = (i + 0.8f * (float)random.NextDouble()) * Mathf.PI * 2f / vines;
                float x = hole.x + Mathf.Cos(angle) * hole.radius * 0.95f, z = hole.z + Mathf.Sin(angle) * hole.radius * 0.95f;
                AddPlant(land, false, (byte)(12 + (i & 1)), x, land.Height(x, z) - 0.05f, z, random, 0.7f + 0.5f * (float)random.NextDouble());
            }
        }

        /// <summary>동굴 안에 심을 식물 하나를 지형에 적는다.</summary>
        private static void AddPlant(IslandTerrainShape land, bool tree, byte species, float x, float y, float z, System.Random random, float scale)
        {
            land.cavePlants.Add(new IslandTerrainShape.CavePlant
            {
                tree = tree, species = species, x = x, y = y, z = z, yaw = (float)random.NextDouble() * 360f, scale = scale,
            });
        }

        /// <summary>
        /// 지면 메시에 동굴 구멍을 낸다. 원래 정점은 그대로 두고 새 정점만 뒤에 붙이므로 IslandGroundGrid로 읽는
        /// 높이는 바뀌지 않는다. 새 정점의 법선과 UV는 원래 삼각형에서 섞어 와 구멍 둘레에 명암이 끊기지 않는다.
        /// </summary>
        public static void CutGround(Mesh mesh, CaveShape cave)
        {
            Vector3[] vertices = mesh.vertices;
            int[] triangles = mesh.triangles;
            var added = new List<CaveMesher.Mix>();
            int[] cut = CaveMesher.CutGround(cave, vertices, triangles, mesh.bounds.max.y + 1f, added);
            if (cut.Length == triangles.Length && added.Count == 0)
                return;

            Vector3[] normals = mesh.normals;
            Vector2[] uv = mesh.uv, shore = mesh.uv2;
            var newVertices = new List<Vector3>(vertices);
            var newNormals = new List<Vector3>(normals);
            var newUv = new List<Vector2>(uv);
            var newShore = new List<Vector2>(shore);
            for (int i = 0; i < added.Count; i++)
            {
                CaveMesher.Mix m = added[i];
                newVertices.Add(vertices[m.a] * m.wa + vertices[m.b] * m.wb + vertices[m.c] * m.wc);
                newNormals.Add((normals[m.a] * m.wa + normals[m.b] * m.wb + normals[m.c] * m.wc).normalized);
                newUv.Add(uv[m.a] * m.wa + uv[m.b] * m.wb + uv[m.c] * m.wc);
                newShore.Add(shore[m.a] * m.wa + shore[m.b] * m.wb + shore[m.c] * m.wc);
            }

            if (newVertices.Count > 65000)
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(newVertices);
            mesh.SetNormals(newNormals);
            mesh.SetUVs(0, newUv);
            mesh.SetUVs(1, newShore);
            mesh.triangles = cut;
        }

        /// <summary>벽과 종유석의 정점과 드는 빛. 섬을 만들기 전에 다른 스레드에서 계산해 둔다.</summary>
        public sealed class Walls
        {
            internal CaveMesher.Data walls, spikes;
            internal Vector2[] wallLight, spikeLight;
        }

        /// <summary>
        /// 벽과 종유석을 계산한다. 유니티 오브젝트를 쓰지 않아 어느 스레드에서나 부를 수 있다.
        /// 벽을 지면 높이에 맞춰 자르므로 구멍(AddHole)을 알리기 전의 배치를 넘긴다.
        /// </summary>
        public static Walls Prepare(CaveShape cave, IslandGroundGrid grid, Vector3[] vertices)
        {
            float top = float.MinValue;
            for (int i = 0; i < vertices.Length; i++)
                top = Mathf.Max(top, vertices[i].y);

            var made = new Walls
            {
                walls = CaveMesher.BuildWalls(cave, (x, z) => grid.SampleHeight(vertices, x, z, -10f), top + 1f),
                spikes = CaveMesher.BuildSpikes(cave.Spikes(2.6f, 2.2f)),
            };
            made.wallLight = LightOf(made.walls, cave);
            made.spikeLight = LightOf(made.spikes, cave);
            return made;
        }

        /// <summary>동굴의 벽, 종유석, 물웅덩이, 충돌체, 영역 표시를 섬의 자식으로 만든다.</summary>
        public static void Build(Transform island, IslandGroundGrid grid, IslandTerrainShape land,
            CaveShape cave, Walls made, Color groundColor)
        {
            var root = new GameObject("LandCave");
            root.transform.SetParent(island, false);
            FillVolume(root.AddComponent<CaveVolume>(), cave);

            // 벽은 지면 높이에 맞춰 이미 잘라 두었으므로(Prepare) 여기서 구멍을 알려도 된다.
            for (int i = 0; i < land.openings.Count; i++)
                grid.AddHole(land.openings[i].x, land.openings[i].z, land.openings[i].radius);
            Material material = CreateMaterial(IslandMeshGenerator.NaturalGround(groundColor), cave.kind);
            Mesh wallMesh = ToMesh(made.walls, made.wallLight, "CaveWalls");
            GameObject wallObject = AddPart(root.transform, "CaveWalls", wallMesh, material);
            wallObject.AddComponent<MeshCollider>().sharedMesh = wallMesh;

            if (made.spikes.triangles.Count > 0)
                AddPart(root.transform, "CaveSpikes", ToMesh(made.spikes, made.spikeLight, "CaveSpikes"), material);
            AddFallenStones(root.transform, cave, groundColor);
            // 천장 구멍의 자리 표시. 빛줄기나 보조 광원은 이 이름을 찾아 붙인다(조명 담당).
            for (int i = 0; i < cave.shafts.Count; i++)
            {
                var skylight = new GameObject("CaveSkylight");
                skylight.transform.SetParent(root.transform, false);
                skylight.transform.localPosition = new Vector3(cave.shafts[i].x, cave.shafts[i].bottomY, cave.shafts[i].z);
                // 빛기둥과 빛의 너비는 구멍 크기를 따른다. 바위가 걸친 작은 구멍이 1이다.
                skylight.transform.localScale = Vector3.one * Mathf.Clamp(cave.shafts[i].radius / 1.6f, 1f, 2.4f);
            }
            for (int i = 0; i < cave.pools.Count; i++)
                AddPart(root.transform, "CavePool", CreatePool(cave, cave.pools[i]), material);
        }

        /// <summary>천장 구멍 바로 아래에 무너져 내린 돌을 놓는다. 밟고 지나가는 낮은 돌이라 충돌체는 없다.</summary>
        private static void AddFallenStones(Transform root, CaveShape cave, Color groundColor)
        {
            string[] models = { "rock_rubble_b", "rock_a", "rock_d", "rock_rubble_a" };
            Color ground = IslandMeshGenerator.NaturalGround(groundColor);
            for (int i = 0; i < cave.shafts.Count; i++)
            {
                CaveShape.Shaft shaft = cave.shafts[i];
                float floor = cave.chambers.Count > 0 ? cave.chambers[0].floorY : cave.passages[0].floorY;
                for (int k = 0; k < models.Length; k++)
                {
                    Mesh mesh = RockLook.GetMesh(models[k], 0);
                    if (mesh == null)
                        continue;
                    float angle = k * 1.7f + i, away = k == 0 ? 0.2f : 0.9f + 0.25f * k;
                    GameObject stone = AddPart(root, "Deco_CaveStone", mesh, RockLook.Get(ground, k, 0.3f));
                    stone.transform.localPosition = new Vector3(shaft.x + Mathf.Cos(angle) * away, floor - 0.12f, shaft.z + Mathf.Sin(angle) * away);
                    stone.transform.localRotation = Quaternion.Euler(0f, k * 97f, 0f);
                    stone.transform.localScale = Vector3.one * (k == 0 ? 0.85f : 0.36f + 0.08f * k);
                    RockLook.AddFarMeshes(stone, models[k]);
                }
            }
        }

        /// <summary>방, 통로, 입구를 CaveVolume에 옮긴다(형식은 CaveVolume 주석 참고).</summary>
        private static void FillVolume(CaveVolume volume, CaveShape cave)
        {
            for (int i = 0; i < cave.chambers.Count; i++)
            {
                CaveShape.Chamber c = cave.chambers[i];
                volume.rooms.Add(new CaveVolume.Room
                {
                    floorCenter = new Vector3(c.x, c.floorY, c.z),
                    size = new Vector2(c.radiusX * 2f, c.radiusZ * 2f),
                    // 상자 모서리가 산비탈 밖으로 나오면 비탈에 서도 동굴 안으로 판정되므로 천장보다 낮게 적는다.
                    height = c.height * 0.8f,
                });
            }
            for (int i = 0; i < cave.passages.Count; i++)
            {
                CaveShape.Passage p = cave.passages[i];
                float level = p.floorY + p.rise * 0.5f;
                var from = new Vector3(p.x0, level, p.z0);
                var to = new Vector3(p.x1, level, p.z1);
                Vector3 along = (to - from).normalized;
                // 입구선에서 시작해 방 안으로 0.6m 겹친다.
                float length = Vector3.Distance(from, to) + 0.6f;
                volume.rooms.Add(new CaveVolume.Room
                {
                    floorCenter = from + along * (length * 0.5f),
                    size = new Vector2(Mathf.Max(p.width0, p.width1) + 0.2f, length),
                    height = Mathf.Max(p.height0, p.height1),
                    yaw = Mathf.Atan2(along.x, along.z) * Mathf.Rad2Deg,
                });
            }
            for (int i = 0; i < cave.shafts.Count; i++)
            {
                CaveShape.Shaft s = cave.shafts[i];
                if (s.barred || cave.chambers.Count == 0)
                    continue;
                volume.rooms.Add(new CaveVolume.Room
                {
                    floorCenter = new Vector3(s.x, cave.chambers[0].floorY, s.z),
                    size = new Vector2(s.radius * 1.8f, s.radius * 1.8f), height = cave.chambers[0].height * 0.8f, openSky = true,
                });
            }
            for (int i = 0; i < cave.mouths.Count; i++)
            {
                CaveShape.Mouth m = cave.mouths[i];
                volume.openings.Add(new CaveVolume.Opening
                {
                    floorCenter = new Vector3(m.x, m.floorY, m.z), yaw = m.yaw, width = m.width, height = m.height,
                });
            }
        }

        /// <summary>정점마다 x에 드는 하늘빛, y에 젖은 정도를 구한다.</summary>
        private static Vector2[] LightOf(CaveMesher.Data data, CaveShape cave)
        {
            var light = new Vector2[data.vertices.Count];
            System.Threading.Tasks.Parallel.For(0, light.Length, i =>
            {
                Vector3 p = data.vertices[i];
                light[i] = new Vector2(cave.Daylight(p.x, p.y, p.z), Dampness(cave, p));
            });
            return light;
        }

        /// <summary>계산한 정점을 유니티 메시로 바꾼다. UV는 LightOf가 구한 빛과 젖은 정도다.</summary>
        private static Mesh ToMesh(CaveMesher.Data data, Vector2[] light, string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(data.vertices);
            mesh.SetUVs(0, light);
            mesh.SetTriangles(data.triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>물웅덩이에 가까울수록 1에 가깝다.</summary>
        private static float Dampness(CaveShape cave, Vector3 p)
        {
            float damp = 0.25f;
            for (int i = 0; i < cave.pools.Count; i++)
            {
                CaveShape.Pool pool = cave.pools[i];
                var away = new Vector3(p.x - pool.x, (p.y - pool.surfaceY) * 0.7f, p.z - pool.z);
                damp = Mathf.Max(damp, 1f - Mathf.Clamp01((away.magnitude - pool.radius) / 3f) * 0.75f);
            }
            return damp;
        }

        /// <summary>웅덩이 수면. 바닥보다 넓은 원판이라 물가 윤곽은 바닥의 굴곡이 정한다. UV y = 2가 수면 표시다.</summary>
        private static Mesh CreatePool(CaveShape cave, CaveShape.Pool pool)
        {
            const int Sides = 28;
            var vertices = new Vector3[Sides + 1];
            var uv = new Vector2[Sides + 1];
            var triangles = new int[Sides * 3];
            for (int i = 0; i <= Sides; i++)
            {
                float a = Mathf.PI * 2f * i / Sides;
                float r = i == Sides ? 0f : pool.radius * 1.35f;
                vertices[i] = new Vector3(pool.x + Mathf.Cos(a) * r, pool.surfaceY, pool.z + Mathf.Sin(a) * r);
                uv[i] = new Vector2(cave.Daylight(vertices[i].x, pool.surfaceY + 0.3f, vertices[i].z), 2f);
            }
            for (int i = 0; i < Sides; i++)
            {
                triangles[i * 3] = Sides;
                triangles[i * 3 + 1] = (i + 1) % Sides;
                triangles[i * 3 + 2] = i;
            }

            var mesh = new Mesh { name = "CavePool" };
            mesh.vertices = vertices;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>메시 하나를 그리는 자식을 만든다.</summary>
        private static GameObject AddPart(Transform parent, string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            return go;
        }

        /// <summary>
        /// 굴 바위의 밝기를 최소한으로 끌어올린다. 현무암처럼 어두운 섬의 돌을 그대로 쓰면 빛을 아무리 넣어도 벽이 검다.
        /// 색조는 그대로 두므로 바깥 절벽과 이어져 보인다.
        /// </summary>
        private static Color BrightenForCave(Color stone)
        {
            const float Least = 0.13f; // 선형 휘도. 밝은 섬의 돌은 이미 이보다 밝아 바뀌지 않는다
            Color c = stone.linear;
            float luminance = c.r * 0.2126f + c.g * 0.7152f + c.b * 0.0722f;
            if (luminance >= Least)
                return stone;
            Color lifted = (c * (Least / Mathf.Max(luminance, 0.01f))).gamma;
            lifted.a = stone.a;
            return lifted;
        }

        /// <summary>동굴 바위 재질. 셰이더를 못 읽으면 바위 재질로 대신한다(어둡지 않을 뿐 모양은 같다).</summary>
        private static Material CreateMaterial(Color groundColor, CaveKind kind)
        {
            if (caveShader == null)
                caveShader = Resources.Load<Shader>("Shaders/MGCave");
            var rock = Resources.Load<Texture2D>("Textures/rocktop");
            var rockNormal = Resources.Load<Texture2D>("Textures/rocktop_n");
            var ground = Resources.Load<Texture2D>("Textures/ground");
            if (caveShader == null || !caveShader.isSupported || rock == null || rockNormal == null || ground == null)
                return ResourceVisualLibrary.GetMaterial(StructureVisualBuilder.WeatheredStone, "rock");

            var material = new Material(caveShader) { name = "MG~Cave" };
            material.SetTexture("_BaseMap", rock);
            material.SetTexture("_BumpMap", rockNormal);
            material.SetTexture("_GroundMap", ground);
            // 바깥 절벽(IslandMeshGenerator.TryApplyTerrainShader)과 같은 식으로 섬 색을 따라간다.
            RockLook.SetStrata(material);
            material.SetColor(RockColorId, BrightenForCave(RockLook.StoneColor(groundColor)));
            if (kind == CaveKind.Sea)
            {
                material.SetColor(EarthColorId, new Color(0.80f, 0.72f, 0.56f)); // 안쪽 모래밭
                var caustics = Resources.Load<Texture2D>("Textures/caustics");
                if (caustics != null)
                {
                    material.SetTexture("_CausticsMap", caustics);
                    material.SetFloat("_Shimmer", 1f);
                }
            }
            if (kind == CaveKind.Collapsed)
                material.SetFloat(FloorMossId, 1f);
            return material;
        }
    }
}
