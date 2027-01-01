using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MakeGame.Systems
{
    /// <summary>
    /// 발밑에 까는 짧은 풀. 섬 전체에 심는 풀 카드는 1m²에 반 장꼴이라, 가까이서 보면 매끈한 초록 판 위에 뭉치만
    /// 드문드문 서 있었다. 카메라 27m 안쪽에만 키 6~18cm의 가닥 메시를 깔아 그 사이를 메운다.
    ///
    ///  - 섬을 만들 때는 아무것도 하지 않는다. 카메라가 다가가면 8m 구역을 프레임마다 두 개까지 심고, 멀어지면 버린다.
    ///  - 자리는 위치 해시로만 정하므로 다시 다가가도 같은 풀이 난다.
    ///  - 두 겹이다. 바탕(성긴 넓은 가닥)은 27m까지, 잔가닥(촘촘한 가닥)은 12m까지 그린다. 두 겹 모두 끝 거리에
    ///    가까워지면 키가 0으로 줄어(MGGrass _NearFadeEnd) 경계가 보이지 않는다.
    ///  - 알파를 자르는 카드가 아니라 가닥 모양 삼각형이라 겹쳐 그리는 비용이 거의 없다. 그림자는 드리우지 않는다.
    /// </summary>
    public static partial class GrassFieldSystem
    {
        /// <summary>끄면 짧은 풀을 그리지 않는다. 그리기 시간을 켜고 끄며 잴 때 쓴다.</summary>
        public static bool TurfEnabled = true;

        private const float TurfCellSize = 8f;
        private const float TurfSpacing = 0.9f;        // 묶음 하나가 맡는 칸의 한 변(m)
        private const float TurfDistance = 27f;        // 바탕 가닥이 사라지는 거리
        private const float TurfDetailDistance = 12f;  // 잔가닥이 사라지는 거리
        private const float TurfForgetDistance = 60f;  // 이보다 멀어진 구역은 버린다
        private const int TurfCellsPerFrame = 2;
        private const int TurfBaseBlades = 72;
        private const int TurfDetailBlades = 220;
        private const uint TurfSalt = 0x4F6CDD1Du;

        /// <summary>섬 하나의 짧은 풀. 심을 때 볼 조건과 이미 심은 구역을 담는다.</summary>
        private sealed class TurfField
        {
            public Mesh mesh;
            public IslandGroundGrid grid;
            public ForestField forest;
            public System.Func<Vector3, float> rockKeep;
            public uint salt;
            public float phaseA, phaseB, grassLine, ecoAbove, density, height;
            public Color ground;

            public Vector3[] vertices; // 카메라가 섬에 다가왔을 때만 들고 있다
            public MaterialPropertyBlock props;
            public readonly Dictionary<Vector2Int, TurfCell> cells = new Dictionary<Vector2Int, TurfCell>();
        }

        private sealed class TurfCell
        {
            public Matrix4x4[] matrices; // 풀이 없는 구역이면 null
            public Matrix4x4[][] tufts;  // 포기 종류별(Tufts.cs)
            public Bounds bounds;
        }

        private static Mesh turfBaseMesh;
        private static Mesh turfDetailMesh;
        private static Material turfMaterial;
        private static Material turfDetailMaterial;
        private static readonly List<Matrix4x4> turfBuffer = new List<Matrix4x4>(128);
        private static readonly List<Vector2Int> turfExpired = new List<Vector2Int>(32);

        private static void EnsureTurfAssets()
        {
            if (turfBaseMesh == null)
                turfBaseMesh = CreateTurfMesh("TurfBase", TurfBaseBlades, 0.0075f, 0.09f, 0.18f, 1u);
            if (turfDetailMesh == null)
                turfDetailMesh = CreateTurfMesh("TurfDetail", TurfDetailBlades, 0.0042f, 0.06f, 0.15f, 2u);
            if (turfMaterial == null)
                turfMaterial = CreateTurfMaterial("MGTurfMaterial", TurfDistance);
            if (turfDetailMaterial == null)
                turfDetailMaterial = CreateTurfMaterial("MGTurfDetailMaterial", TurfDetailDistance);
            EnsureTuftAssets();
        }

        /// <summary>풀 카드와 같은 셰이더를 쓴다. 카드 그림을 꽂지 않으면 흰색이라 색은 셰이더가 만든 지면색이 된다.</summary>
        private static Material CreateTurfMaterial(string name, float fadeEnd)
        {
            var material = new Material(grassMaterial.shader) { name = name, enableInstancing = true };
            material.SetFloat("_Turf", 1f);
            material.SetFloat("_TintStrength", 1f);
            material.SetFloat("_NearFadeEnd", fadeEnd);
            material.SetFloat("_CellOverride", 0f);
            material.SetFloat("_WindStrength", 0.22f); // 키가 카드의 5분의 1이라 끝이 움직이는 폭도 줄인다
            material.SetFloat("_TrampleRadius", 0.55f);
            material.SetFloat("_SheenStrength", 0.06f);
            material.SetFloat("_TranslucencyStrength", 0.45f);
            return material;
        }

        /// <summary>
        /// 가닥 묶음 메시. 가닥마다 삼각형 세 장(아래 네모, 위 뾰족)이고 끝이 바깥으로 휜다.
        /// 칸보다 조금 넓은 원에 뿌려 이웃 묶음과 섞이므로 칸의 모양이 보이지 않는다. UV1에 가닥의 밑동을 담는다.
        /// </summary>
        private static Mesh CreateTurfMesh(string name, int blades, float halfWidth, float minHeight, float maxHeight, uint salt)
        {
            var vertices = new Vector3[blades * 5];
            var normals = new Vector3[blades * 5];
            var uv = new Vector2[blades * 5];
            var roots = new Vector2[blades * 5];
            var triangles = new int[blades * 9];
            for (int i = 0; i < blades; i++)
            {
                float around = Hash01(i, 1, salt) * Mathf.PI * 2f;
                float distance = Mathf.Sqrt((i + 0.5f) / blades) * TurfSpacing * 0.68f;
                // 황금각으로 돌려 고르게 퍼뜨리고 조금 흩뜨린다.
                float spread = i * 2.39996f + (Hash01(i, 2, salt) - 0.5f) * 0.9f;
                var root = new Vector3(Mathf.Cos(spread) * distance, 0f, Mathf.Sin(spread) * distance);

                float height = Mathf.Lerp(minHeight, maxHeight, Hash01(i, 3, salt));
                float width = halfWidth * Mathf.Lerp(0.75f, 1.25f, Hash01(i, 4, salt));
                float reach = height * Mathf.Lerp(0.15f, 0.85f, Hash01(i, 5, salt));
                var forward = new Vector3(Mathf.Cos(around), 0f, Mathf.Sin(around));
                var side = new Vector3(-forward.z, 0f, forward.x) * width;
                Vector3 middle = root + forward * (reach * 0.3f) + Vector3.up * (height * 0.58f);
                Vector3 tip = root + forward * reach + Vector3.up * height;
                Vector3 normal = Vector3.Cross(side, tip - root).normalized;
                if (normal.y < 0f)
                    normal = -normal;

                int v = i * 5;
                vertices[v] = root - side - Vector3.up * 0.02f;
                vertices[v + 1] = root + side - Vector3.up * 0.02f;
                vertices[v + 2] = middle - side * 0.8f;
                vertices[v + 3] = middle + side * 0.8f;
                vertices[v + 4] = tip;
                uv[v] = new Vector2(0f, 0f);
                uv[v + 1] = new Vector2(1f, 0f);
                uv[v + 2] = new Vector2(0f, 0.58f);
                uv[v + 3] = new Vector2(1f, 0.58f);
                uv[v + 4] = new Vector2(0.5f, 1f);
                for (int k = 0; k < 5; k++)
                {
                    normals[v + k] = normal;
                    roots[v + k] = new Vector2(root.x, root.z);
                }

                int t = i * 9;
                triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 3;
                triangles[t + 3] = v; triangles[t + 4] = v + 3; triangles[t + 5] = v + 1;
                triangles[t + 6] = v + 2; triangles[t + 7] = v + 4; triangles[t + 8] = v + 3;
            }

            var mesh = new Mesh { name = name, vertices = vertices, normals = normals, uv = uv, uv2 = roots, triangles = triangles };
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>건물을 짓거나 불시착 현장을 비운 뒤, 그 섬의 짧은 풀을 다시 심게 한다.</summary>
        internal static void RebuildTurf(Transform islandRoot)
        {
            for (int i = 0; i < registry.Count; i++)
            {
                if (registry[i].root != islandRoot || registry[i].turf == null)
                    continue;
                registry[i].turf.cells.Clear();
                registry[i].turf.vertices = null; // 불시착 구덩이처럼 지면이 바뀌었을 수 있다
            }
        }

        /// <summary>
        /// 새로 비운 자리(건물)에 든 풀만 뽑는다. 다시 심지 않으므로 집을 짓는 동안 발밑의 풀이 깜빡이지 않는다.
        /// </summary>
        internal static void ClearTurf(Transform islandRoot, Vector3 center, float reach)
        {
            for (int i = 0; i < registry.Count; i++)
            {
                if (registry[i].root != islandRoot || registry[i].turf == null)
                    continue;
                foreach (TurfCell cell in registry[i].turf.cells.Values)
                {
                    if ((cell.matrices == null && cell.tufts == null) || Mathf.Abs(cell.bounds.center.x - center.x) > cell.bounds.extents.x + reach
                        || Mathf.Abs(cell.bounds.center.z - center.z) > cell.bounds.extents.z + reach)
                        continue;
                    ClearTufts(islandRoot, cell);
                    if (cell.matrices == null)
                        continue;
                    turfBuffer.Clear();
                    foreach (Matrix4x4 matrix in cell.matrices)
                    {
                        if (!ForestDecor.IsCleared(islandRoot, matrix.GetColumn(3)))
                            turfBuffer.Add(matrix);
                    }
                    if (turfBuffer.Count < cell.matrices.Length)
                        cell.matrices = turfBuffer.Count > 0 ? turfBuffer.ToArray() : null;
                }
            }
        }

        /// <summary>카메라 둘레의 구역을 심고 그린다. 섬마다 매 프레임 부른다.</summary>
        private static void RenderTurf(GrassRecord record, Vector3 camPos)
        {
            TurfField turf = record.turf;
            if (turf == null || turfMaterial == null || turfDetailMaterial == null)
                return;

            float edge = record.radius + TurfForgetDistance;
            float cx = camPos.x - record.center.x, cz = camPos.z - record.center.z;
            if (!TurfEnabled || cx * cx + cz * cz > edge * edge)
            {
                if (turf.vertices != null)
                {
                    turf.vertices = null;
                    turf.cells.Clear();
                }
                return;
            }
            if (turf.mesh == null)
                return;
            if (turf.vertices == null)
                turf.vertices = turf.mesh.vertices;
            if (turf.props == null)
            {
                turf.props = new MaterialPropertyBlock();
                turf.props.SetColor("_TurfGround", turf.ground);
            }

            for (int planted = 0; planted < TurfCellsPerFrame; planted++)
            {
                if (!PlantNearestTurf(record, turf, cx, cz))
                    break;
            }

            turfExpired.Clear();
            var rparams = new RenderParams(turfMaterial)
            {
                shadowCastingMode = ShadowCastingMode.Off,
                receiveShadows = true,
                matProps = turf.props,
            };
            foreach (KeyValuePair<Vector2Int, TurfCell> pair in turf.cells)
            {
                float flat = TurfCellDistance(pair.Key, cx, cz);
                if (flat > TurfForgetDistance)
                {
                    turfExpired.Add(pair.Key);
                    continue;
                }
                TurfCell cell = pair.Value;
                if (cell.matrices == null && cell.tufts == null)
                    continue;
                float sqr = cell.bounds.SqrDistance(camPos);
                if (sqr > TurfDistance * TurfDistance)
                    continue;
                RenderTufts(turf, cell, sqr);
                if (cell.matrices == null)
                    continue;

                rparams.worldBounds = cell.bounds;
                rparams.material = turfMaterial;
                Graphics.RenderMeshInstanced(rparams, turfBaseMesh, 0, cell.matrices);
                if (sqr < TurfDetailDistance * TurfDetailDistance && !GraphicsLevel.Low)
                {
                    rparams.material = turfDetailMaterial;
                    Graphics.RenderMeshInstanced(rparams, turfDetailMesh, 0, cell.matrices);
                }
            }
            for (int i = 0; i < turfExpired.Count; i++)
                turf.cells.Remove(turfExpired[i]);
        }

        /// <summary>섬 로컬 (x, z)에서 구역까지의 수평 거리(m). 안이면 0이다.</summary>
        private static float TurfCellDistance(Vector2Int key, float x, float z)
        {
            float dx = Mathf.Max(0f, Mathf.Abs(x - (key.x + 0.5f) * TurfCellSize) - TurfCellSize * 0.5f);
            float dz = Mathf.Max(0f, Mathf.Abs(z - (key.y + 0.5f) * TurfCellSize) - TurfCellSize * 0.5f);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>아직 심지 않은 구역 가운데 가장 가까운 하나를 심는다. 심을 것이 없으면 false.</summary>
        private static bool PlantNearestTurf(GrassRecord record, TurfField turf, float cx, float cz)
        {
            int reach = Mathf.CeilToInt(TurfDistance / TurfCellSize);
            int ix = Mathf.FloorToInt(cx / TurfCellSize), iz = Mathf.FloorToInt(cz / TurfCellSize);
            float best = TurfDistance;
            Vector2Int found = default;
            bool any = false;
            for (int z = iz - reach; z <= iz + reach; z++)
            {
                for (int x = ix - reach; x <= ix + reach; x++)
                {
                    var key = new Vector2Int(x, z);
                    float distance = TurfCellDistance(key, cx, cz);
                    if (distance >= best || turf.cells.ContainsKey(key))
                        continue;
                    best = distance;
                    found = key;
                    any = true;
                }
            }
            if (any)
                turf.cells[found] = PlantTurf(record, turf, found);
            return any;
        }

        private static TurfCell PlantTurf(GrassRecord record, TurfField turf, Vector2Int key)
        {
            turfBuffer.Clear();
            float minY = float.MaxValue, maxY = float.MinValue;
            int first = Mathf.CeilToInt(key.x * TurfCellSize / TurfSpacing), last = Mathf.CeilToInt((key.x + 1) * TurfCellSize / TurfSpacing);
            int firstZ = Mathf.CeilToInt(key.y * TurfCellSize / TurfSpacing), lastZ = Mathf.CeilToInt((key.y + 1) * TurfCellSize / TurfSpacing);
            float limit = record.radius * 0.98f;
            for (int gz = firstZ; gz < lastZ; gz++)
            {
                for (int gx = first; gx < last; gx++)
                {
                    float x = gx * TurfSpacing + (Hash01(gx, gz, turf.salt ^ TurfSalt) - 0.5f) * 0.3f;
                    float z = gz * TurfSpacing + (Hash01(gx, gz, turf.salt ^ (TurfSalt + 1u)) - 0.5f) * 0.3f;
                    if (x * x + z * z > limit * limit || !TryTurfSpot(record, turf, gx, gz, x, z, out Matrix4x4 matrix))
                        continue;
                    turfBuffer.Add(matrix);
                    minY = Mathf.Min(minY, matrix.m13);
                    maxY = Mathf.Max(maxY, matrix.m13);
                }
            }

            var cell = new TurfCell { tufts = PlantTufts(record, turf, key, ref minY, ref maxY) };
            if (turfBuffer.Count > 0)
                cell.matrices = turfBuffer.ToArray();
            if (cell.matrices == null && cell.tufts == null)
                return cell;
            // 비탈에서는 묶음의 가장자리가 가운데보다 위아래로 벗어난다.
            cell.bounds = new Bounds(
                new Vector3(record.center.x + (key.x + 0.5f) * TurfCellSize, (minY + maxY) * 0.5f, record.center.z + (key.y + 0.5f) * TurfCellSize),
                new Vector3(TurfCellSize + 2f, maxY - minY + 2.4f, TurfCellSize + 2f));
            return cell;
        }

        /// <summary>
        /// 한 칸에 짧은 풀을 깔 수 있으면 자리를 돌려준다. 풀 카드와 같은 것을 피한다: 모래, 30도 넘는 비탈, 바위땅,
        /// 큰 바위, 동굴 입구, 비워 둔 상자. 길 위는 짧고 성기고, 숲 그늘은 조금 성기다.
        /// </summary>
        private static bool TryTurfSpot(GrassRecord record, TurfField turf, int gx, int gz, float x, float z, out Matrix4x4 matrix)
        {
            matrix = default;
            const float Probe = 0.45f; // 묶음의 가장자리에 가까운 거리
            float y = SampleHeight(turf.vertices, turf.grid, x, z);
            float above = y - IslandMeshGenerator.GrassBoundaryHeight(x, z, turf.grassLine, turf.phaseA, turf.phaseB);
            if (above <= 0f)
                return false;

            // 중앙차분. 가장자리 하나라도 구멍이나 섬 밖(-10)이면 경사가 커져 아래에서 걸린다.
            float gradX = (SampleHeight(turf.vertices, turf.grid, x + Probe, z) - SampleHeight(turf.vertices, turf.grid, x - Probe, z)) / (2f * Probe);
            float gradZ = (SampleHeight(turf.vertices, turf.grid, x, z + Probe) - SampleHeight(turf.vertices, turf.grid, x, z - Probe)) / (2f * Probe);
            float steep = Mathf.Sqrt(gradX * gradX + gradZ * gradZ);
            if (steep > MaxSlopeTan)
                return false;

            // 모래 쪽 가장자리와 가파른 비탈에서는 성기고 낮아진다.
            float edge = Mathf.Clamp01(0.35f + 0.65f * above / Mathf.Max(0.05f, turf.ecoAbove))
                * Mathf.InverseLerp(MaxSlopeTan, MaxSlopeTan * 0.75f, steep);
            float keep = turf.density * edge;
            // 무성한 얼룩에서는 길고 그 사이에서는 짧다. 키가 고르면 깎은 잔디처럼 보인다.
            float height = turf.height * Mathf.Lerp(0.55f, 1f, edge) * Mathf.Lerp(0.65f, 1.6f, SmoothRange(0.25f, 0.75f, TuftPatch(x, z, turf.salt)));

            var world = new Vector3(record.center.x + x, record.center.y + y, record.center.z + z);
            if (turf.rockKeep != null)
                keep *= Mathf.Clamp01(turf.rockKeep(world));
            if (turf.forest != null)
            {
                if (turf.forest.IsUnderBoulder(x, z) || turf.forest.IsUnderBoulder(x + Probe, z) || turf.forest.IsUnderBoulder(x - Probe, z)
                    || turf.forest.IsUnderBoulder(x, z + Probe) || turf.forest.IsUnderBoulder(x, z - Probe))
                    return false;
                float shade = turf.forest.Forest(x, z, y);
                float open = OpenGround(turf.forest.OpenDistance(x, z), -1f, 0.8f);
                keep *= Mathf.Lerp(1f, 0.6f, shade) * Mathf.Lerp(0.45f, 1f, open);
                height *= Mathf.Lerp(1f, 0.85f, shade) * Mathf.Lerp(0.5f, 1f, open);
            }
            if (Hash01(gx, gz, turf.salt ^ (TurfSalt + 2u)) > keep || ForestDecor.IsCleared(record.root, world))
                return false;

            // 열대가 아닌 섬은 풀 땅에도 덮개가 있어 지형보다 조금 높다.
            world.y += ForestDecor.CoverLift(world);
            var normal = new Vector3(-gradX, 1f, -gradZ).normalized;
            float size = Mathf.Lerp(0.95f, 1.12f, Hash01(gx, gz, turf.salt ^ (TurfSalt + 3u)));
            matrix = Matrix4x4.TRS(world,
                Quaternion.FromToRotation(Vector3.up, normal) * Quaternion.Euler(0f, Hash01(gx, gz, turf.salt ^ (TurfSalt + 4u)) * 360f, 0f),
                new Vector3(size, height * Mathf.Lerp(0.8f, 1.2f, Hash01(gx, gz, turf.salt ^ (TurfSalt + 5u))), size));
            return true;
        }
    }
}
