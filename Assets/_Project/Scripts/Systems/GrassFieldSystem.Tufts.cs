using UnityEngine;
using UnityEngine.Rendering;

namespace MakeGame.Systems
{
    /// <summary>
    /// 짧은 풀 위로 솟는 포기. 발밑의 짧은 풀(Turf)만 있으면 키와 색이 고르게 깔려 인조 잔디처럼 보인다. 카메라 25m
    /// 안쪽에 무릎 아래 높이의 잎풀, 낮고 넓은 포기, 마른 줄기, 잎 넓은 잡초를 무리 지어 세운다.
    ///
    ///  - 짧은 풀과 같은 8m 구역에서 함께 심고 함께 버린다. 자리, 종류, 키, 색이 모두 위치 해시라 다시 와도 같다.
    ///  - 무리는 파장 5.5m와 1.7m의 얼룩, 그 위에 얹은 2m 폭의 무리가 정한다. 짧은 풀의 키도 같은 얼룩(TuftPatch)을 읽어 무성한 곳이 함께 솟는다.
    ///  - 포기마다 사라지는 거리가 달라(18~25m) 한 줄로 끊기지 않는다. 그 바깥은 섬 전체에 심는 풀 카드가 맡는다.
    ///  - 모래 쪽 가장자리의 성긴 정도는 TuftEdgeKeep 한 곳에서 정한다.
    /// </summary>
    public static partial class GrassFieldSystem
    {
        /// <summary>끄면 풀 포기를 그리지 않는다. 그리기 시간을 켜고 끄며 잴 때 쓴다.</summary>
        public static bool TuftsEnabled = true;

        private const float TuftDistance = 25f;
        private const float TuftLowDistance = 13f; // 그래픽 낮음에서 그리는 거리
        private const float TuftSpacing = 0.5f;
        private const uint TuftSalt = 0x2C1B3C6Du;
        private const float PickupClear = 0.8f;    // 채집물에서 이 거리(m) 안은 비운다
        private const float PickupLow = 1.5f;      // 이 거리 안에는 낮은 포기만 둔다
        private const int TuftRows = 4;            // 잎 하나의 마디 수(밑동, 중간 둘, 끝)

        /// <summary>포기 한 종류의 모양과 색.</summary>
        private sealed class TuftKind
        {
            public string name;
            public int blades;
            public float halfWidth, minHeight, maxHeight;
            public float minReach, maxReach; // 잎 끝이 옆으로 나가는 거리. 키의 배수
            public float spread;             // 밑동이 퍼지는 반지름(m)
            public float droop;              // 1을 넘으면 잎 끝이 아래로 처진다
            public float[] rows, widths;
            public Color tint;               // 지면 밝기에 곱하는 색. 셰이더가 3.33배 해서 쓴다
            public Mesh mesh;
            public Material material;
        }

        private static readonly TuftKind[] tuftKinds =
        {
            new TuftKind
            {
                name = "Blade", blades = 34, halfWidth = 0.006f, minHeight = 0.22f, maxHeight = 0.46f, minReach = 0.25f, maxReach = 0.80f,
                spread = 0.10f, droop = 0.9f, rows = new[] { 0f, 0.35f, 0.70f, 1f }, widths = new[] { 0.8f, 1f, 0.75f, 0f },
                tint = new Color(0.258f, 0.348f, 0.120f),
            },
            new TuftKind
            {
                name = "Mat", blades = 30, halfWidth = 0.007f, minHeight = 0.12f, maxHeight = 0.26f, minReach = 0.40f, maxReach = 1.0f,
                spread = 0.18f, droop = 1f, rows = new[] { 0f, 0.35f, 0.70f, 1f }, widths = new[] { 0.8f, 1f, 0.75f, 0f },
                tint = new Color(0.198f, 0.330f, 0.138f),
            },
            new TuftKind
            {
                name = "Straw", blades = 14, halfWidth = 0.003f, minHeight = 0.36f, maxHeight = 0.62f, minReach = 0.10f, maxReach = 0.38f,
                spread = 0.07f, droop = 0.3f, rows = new[] { 0f, 0.60f, 0.80f, 1f }, widths = new[] { 1f, 0.8f, 2.8f, 0f }, // 끝의 이삭
                tint = new Color(0.870f, 0.675f, 0.330f),
            },
            new TuftKind
            {
                name = "Weed", blades = 11, halfWidth = 0.022f, minHeight = 0.10f, maxHeight = 0.24f, minReach = 0.70f, maxReach = 1.4f,
                spread = 0.05f, droop = 1.3f, rows = new[] { 0f, 0.35f, 0.72f, 1f }, widths = new[] { 0.3f, 1f, 0.85f, 0f },
                tint = new Color(0.174f, 0.336f, 0.108f),
            },
        };

        private static readonly System.Collections.Generic.List<Matrix4x4>[] tuftBuffers =
        {
            new System.Collections.Generic.List<Matrix4x4>(128), new System.Collections.Generic.List<Matrix4x4>(128),
            new System.Collections.Generic.List<Matrix4x4>(64), new System.Collections.Generic.List<Matrix4x4>(64),
        };

        private static readonly System.Collections.Generic.List<Vector3> tuftPickups = new System.Collections.Generic.List<Vector3>(32);
        private static Collider[] tuftOverlap = new Collider[128];

        private static void EnsureTuftAssets()
        {
            for (int i = 0; i < tuftKinds.Length; i++)
            {
                TuftKind kind = tuftKinds[i];
                if (kind.mesh == null)
                    kind.mesh = CreateTuftMesh(kind, 11u + (uint)i);
                if (kind.material != null)
                    continue;
                kind.material = CreateTurfMaterial("MGTuft" + kind.name, TuftDistance);
                kind.material.SetFloat("_Turf", 2f);
                kind.material.SetColor("_TipColor", kind.tint.gamma); // 표의 값은 선형
                kind.material.SetColor("_DryTint", new Color(0.660f, 0.525f, 0.186f).gamma);
                kind.material.SetFloat("_WindStrength", 0.55f);
                kind.material.SetFloat("_TrampleRadius", 0.7f);
                kind.material.SetFloat("_SheenStrength", 0.10f);
                kind.material.SetFloat("_TranslucencyStrength", 0.60f);
            }
        }

        private static readonly int tuftFadeId = Shader.PropertyToID("_NearFadeEnd");

        /// <summary>바람 시계와 밟는 자리를 포기 재질에도 넣는다.</summary>
        private static void SetTuftTime(float now)
        {
            // 그리는 거리와 키가 줄어드는 거리가 같아야 낮음 단계에서도 구역째 툭 사라지지 않는다.
            float reach = GraphicsLevel.Low ? TuftLowDistance : TuftDistance;
            for (int i = 0; i < tuftKinds.Length; i++)
            {
                if (tuftKinds[i].material == null)
                    continue;
                tuftKinds[i].material.SetFloat(windTimeId, now);
                tuftKinds[i].material.SetFloat(tuftFadeId, reach);
            }
        }

        private static void SetTuftPlayer(Vector4 position)
        {
            for (int i = 0; i < tuftKinds.Length; i++)
            {
                if (tuftKinds[i].material != null)
                    tuftKinds[i].material.SetVector(playerPosId, position);
            }
        }

        /// <summary>한 포기의 메시. 잎마다 네 마디로 휘고(삼각형 다섯 장) UV.y는 밑동 0에서 끝 1, UV1은 잎의 밑동이다.</summary>
        private static Mesh CreateTuftMesh(TuftKind kind, uint salt)
        {
            const int PerBlade = (TuftRows - 1) * 2 + 1;
            const int PerBladeIndices = ((TuftRows - 2) * 2 + 1) * 3;
            var vertices = new Vector3[kind.blades * PerBlade];
            var normals = new Vector3[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var roots = new Vector2[vertices.Length];
            var triangles = new int[kind.blades * PerBladeIndices];
            for (int i = 0; i < kind.blades; i++)
            {
                float around = i * 2.39996f + (Hash01(i, 1, salt) - 0.5f) * 0.9f;
                float distance = Mathf.Sqrt((i + 0.5f) / kind.blades) * kind.spread;
                var root = new Vector3(Mathf.Cos(around) * distance, 0f, Mathf.Sin(around) * distance);
                // 잎은 밑동이 놓인 쪽, 곧 포기의 바깥으로 눕는다.
                float facing = around + (Hash01(i, 2, salt) - 0.5f) * 1.2f;
                var forward = new Vector3(Mathf.Cos(facing), 0f, Mathf.Sin(facing));
                var side = new Vector3(-forward.z, 0f, forward.x);
                float height = Mathf.Lerp(kind.minHeight, kind.maxHeight, Hash01(i, 3, salt));
                float reach = height * Mathf.Lerp(kind.minReach, kind.maxReach, Hash01(i, 4, salt));
                float width = kind.halfWidth * Mathf.Lerp(0.75f, 1.25f, Hash01(i, 5, salt));

                int v = i * PerBlade;
                for (int row = 0; row < TuftRows; row++)
                {
                    float t = kind.rows[row];
                    Vector3 middle = root + forward * (reach * Mathf.Pow(t, 1.6f))
                        + Vector3.up * (height * (t * (1f + kind.droop) - kind.droop * t * t) - (row == 0 ? 0.03f : 0f));
                    float outward = reach * 1.6f * Mathf.Pow(Mathf.Max(t, 0.05f), 0.6f);
                    float rise = height * (1f + kind.droop - 2f * kind.droop * t);
                    Vector3 normal = (Vector3.up * outward - forward * rise).normalized;
                    if (normal.y < 0f)
                        normal = -normal;
                    bool tip = row == TuftRows - 1;
                    for (int k = 0; k < (tip ? 1 : 2); k++)
                    {
                        int at = v + row * 2 + k;
                        vertices[at] = tip ? middle : middle + side * (width * kind.widths[row] * (k == 0 ? -1f : 1f));
                        normals[at] = normal;
                        uv[at] = new Vector2(tip ? 0.5f : k, t);
                        roots[at] = new Vector2(root.x, root.z);
                    }
                }

                int n = i * PerBladeIndices;
                for (int row = 0; row < TuftRows - 2; row++)
                {
                    int a = v + row * 2;
                    triangles[n++] = a; triangles[n++] = a + 2; triangles[n++] = a + 3;
                    triangles[n++] = a; triangles[n++] = a + 3; triangles[n++] = a + 1;
                }
                int last = v + (TuftRows - 2) * 2;
                triangles[n++] = last; triangles[n++] = last + 2; triangles[n] = last + 1;
            }

            var mesh = new Mesh { name = "Tuft" + kind.name, vertices = vertices, normals = normals, uv = uv, uv2 = roots, triangles = triangles };
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>풀이 무성한 정도 0~1. 포기의 수와 키, 짧은 풀의 키가 함께 읽는다.</summary>
        private static float TuftPatch(float x, float z, uint salt)
        {
            float patch = LatticeNoise(x, z, 5.5f, salt ^ TuftSalt) * 0.6f + LatticeNoise(x, z, 1.7f, salt ^ (TuftSalt + 1u)) * 0.4f;
            // 성긴 얼룩이 몇 칸 이어지면 10m 넘는 풀밭이 통째로 평평해진다. 폭 2m쯤의 무리를 따로 얹어 그 사이를 끊는다.
            float clump = SmoothRange(0.48f, 0.72f, LatticeNoise(x, z, 3.1f, salt ^ (TuftSalt + 9u)));
            return Mathf.Max(patch, 0.68f * clump);
        }

        /// <summary>
        /// 모래 경계에서 포기가 남는 비율. above는 풀 경계선 위로 오른 높이(m)다. 풀 땅에서는 reach만큼 오르는 동안 0.6에서 1로
        /// 늘고, 모래 쪽에서는 바닥에 그려진 풀 무더기(ForestDecor.SandEdgeGrass) 위에만 선다.
        /// </summary>
        private static float TuftEdgeKeep(float above, float reach, Vector3 ground)
        {
            if (above >= 0f)
                return Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(above / Mathf.Max(0.05f, reach)));
            return above > -2.5f ? 0.6f * ForestDecor.SandEdgeGrass(ground) : 0f;
        }

        /// <summary>
        /// 비워 둔 땅에서 풀이 남는 정도. open은 그 가장자리까지의 거리(안이면 음수)다. 밟고 다니는 오솔길은 폭이 2.6m라
        /// -1.3m보다 깊지 않다. 그보다 깊은 곳은 시작 자리나 집터처럼 넓은 마당이므로 inner만큼 풀을 되살린다.
        /// </summary>
        private static float OpenGround(float open, float from, float inner)
        {
            return Mathf.Max(Mathf.InverseLerp(from, from + 1.6f, open), inner * Mathf.InverseLerp(-1.5f, -3.5f, open));
        }

        private static float SmoothRange(float from, float to, float value)
        {
            float t = Mathf.Clamp01((value - from) / (to - from));
            return t * t * (3f - 2f * t);
        }

        /// <summary>구역과 그 둘레의 채집물 자리를 모은다. 이름 규약은 ForestDecor와 같다.</summary>
        private static void CollectPickups(GrassRecord record, Vector2Int key)
        {
            tuftPickups.Clear();
            var middle = new Vector3(record.center.x + (key.x + 0.5f) * TurfCellSize, record.center.y, record.center.z + (key.y + 0.5f) * TurfCellSize);
            const float Half = TurfCellSize * 0.5f + PickupLow;
            int count = Physics.OverlapBoxNonAlloc(middle, new Vector3(Half, 70f, Half), tuftOverlap, Quaternion.identity, ~0,
                QueryTriggerInteraction.Collide);
            while (count == tuftOverlap.Length && count < 4096)
            {
                tuftOverlap = new Collider[count * 2];
                count = Physics.OverlapBoxNonAlloc(middle, new Vector3(Half, 70f, Half), tuftOverlap, Quaternion.identity, ~0,
                    QueryTriggerInteraction.Collide);
            }
            for (int i = 0; i < count; i++)
            {
                Collider collider = tuftOverlap[i];
                tuftOverlap[i] = null;
                if (collider != null && collider.name.StartsWith("Resource_", System.StringComparison.Ordinal))
                    tuftPickups.Add(collider.transform.position);
            }
        }

        /// <summary>구역 하나에 포기를 심어 종류별 행렬로 돌려준다. 하나도 없으면 null이다.</summary>
        private static Matrix4x4[][] PlantTufts(GrassRecord record, TurfField turf, Vector2Int key, ref float minY, ref float maxY)
        {
            for (int i = 0; i < tuftBuffers.Length; i++)
                tuftBuffers[i].Clear();
            CollectPickups(record, key);
            int perSide = Mathf.RoundToInt(TurfCellSize / TuftSpacing);
            float limit = record.radius * 0.98f;
            for (int gz = key.y * perSide; gz < (key.y + 1) * perSide; gz++)
            {
                for (int gx = key.x * perSide; gx < (key.x + 1) * perSide; gx++)
                {
                    float x = (gx + 0.5f) * TuftSpacing + (Hash01(gx, gz, turf.salt ^ (TuftSalt + 2u)) - 0.5f) * 0.35f;
                    float z = (gz + 0.5f) * TuftSpacing + (Hash01(gx, gz, turf.salt ^ (TuftSalt + 3u)) - 0.5f) * 0.35f;
                    if (x * x + z * z > limit * limit)
                        continue;
                    float patch = TuftPatch(x, z, turf.salt);
                    float keep = (0.26f + 0.72f * SmoothRange(0.28f, 0.58f, patch)) * turf.density;
                    float roll = Hash01(gx, gz, turf.salt ^ (TuftSalt + 4u));
                    if (roll > keep)
                        continue;
                    TryTuft(record, turf, gx, gz, x, z, patch, keep, roll);
                }
            }

            Matrix4x4[][] groups = null;
            for (int i = 0; i < tuftBuffers.Length; i++)
            {
                if (tuftBuffers[i].Count == 0)
                    continue;
                if (groups == null)
                    groups = new Matrix4x4[tuftBuffers.Length][];
                groups[i] = tuftBuffers[i].ToArray();
                foreach (Matrix4x4 matrix in groups[i])
                {
                    minY = Mathf.Min(minY, matrix.m13);
                    maxY = Mathf.Max(maxY, matrix.m13);
                }
            }
            return groups;
        }

        /// <summary>한 자리에 포기를 세운다. 짧은 풀이 피하는 곳을 똑같이 피하고, 오솔길에는 세우지 않는다.</summary>
        private static void TryTuft(GrassRecord record, TurfField turf, int gx, int gz, float x, float z, float patch, float keep, float roll)
        {
            const float Probe = 0.3f;
            float y = SampleHeight(turf.vertices, turf.grid, x, z);
            float above = y - IslandMeshGenerator.GrassBoundaryHeight(x, z, turf.grassLine, turf.phaseA, turf.phaseB);
            var world = new Vector3(record.center.x + x, record.center.y + y, record.center.z + z);
            float edge = TuftEdgeKeep(above, turf.ecoAbove, world);
            keep *= edge;
            if (roll > keep)
                return;

            float shade = 0f;
            if (turf.forest != null)
            {
                shade = turf.forest.Forest(x, z, y);
                keep *= Mathf.Lerp(1f, 0.55f, shade) * OpenGround(turf.forest.OpenDistance(x, z), 0.1f, 0.85f);
                if (roll > keep || turf.forest.IsUnderBoulder(x, z))
                    return;
            }

            float gradX = (SampleHeight(turf.vertices, turf.grid, x + Probe, z) - SampleHeight(turf.vertices, turf.grid, x - Probe, z)) / (2f * Probe);
            float gradZ = (SampleHeight(turf.vertices, turf.grid, x, z + Probe) - SampleHeight(turf.vertices, turf.grid, x, z - Probe)) / (2f * Probe);
            if (gradX * gradX + gradZ * gradZ > MaxSlopeTan * MaxSlopeTan)
                return;
            if (turf.rockKeep != null && roll > keep * Mathf.Clamp01(turf.rockKeep(world)))
                return;
            if (ForestDecor.IsCleared(record.root, world))
                return;
            // 줍는 물건은 판이 5~10cm로 낮아 포기에 묻힌다. 바로 곁은 비우고, 그 둘레에는 낮은 포기만 남긴다.
            float pickup = float.MaxValue;
            foreach (Vector3 spot in tuftPickups)
            {
                float dx = spot.x - world.x, dz = spot.z - world.z;
                pickup = Mathf.Min(pickup, dx * dx + dz * dz);
            }
            if (pickup < PickupClear * PickupClear)
                return;
            bool nearPickup = pickup < PickupLow * PickupLow;
            world.y += ForestDecor.CoverLift(world);

            // 마른 줄기는 볕이 드는 마른 얼룩과 모래 가에, 잎 넓은 잡초는 그늘에 많다.
            float dry = Mathf.Max(0.8f * Mathf.InverseLerp(0.7f, 0.3f, edge), SmoothRange(0.5f, 0.8f, LatticeNoise(x, z, 8f, turf.salt ^ (TuftSalt + 5u)))) * (1f - shade);
            float pick = Hash01(gx, gz, turf.salt ^ (TuftSalt + 6u));
            int kind;
            if (pick < 0.03f + 0.07f * (1f - shade) + 0.34f * dry)
                kind = 2;
            else if (pick < Mathf.Lerp(0.60f, 0.40f, shade))
                kind = 0;
            else
                kind = pick < Mathf.Lerp(0.86f, 0.66f, shade) ? 1 : 3;
            if (nearPickup && kind != 3)
                kind = 1;

            float size = (0.70f + 0.55f * SmoothRange(0.30f, 0.75f, patch))
                * Mathf.Lerp(0.8f, 1.2f, Hash01(gx, gz, turf.salt ^ (TuftSalt + 7u)))
                * Mathf.Lerp(0.6f, 1f, edge) * Mathf.Clamp(turf.height, 0.85f, 1.1f);
            size = Mathf.Min(size, nearPickup ? 0.6f : 1.35f);
            // 풀은 비탈에서도 위로 자란다. 지면 쪽으로는 조금만 기울인다.
            Vector3 up = Vector3.Slerp(Vector3.up, new Vector3(-gradX, 1f, -gradZ).normalized, 0.4f);
            tuftBuffers[kind].Add(Matrix4x4.TRS(world,
                Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0f, Hash01(gx, gz, turf.salt ^ (TuftSalt + 8u)) * 360f, 0f),
                new Vector3(size, size, size)));
        }

        /// <summary>구역 하나의 포기를 그린다. 그림자는 드리우지 않는다.</summary>
        private static void RenderTufts(TurfField turf, TurfCell cell, float sqrDistance)
        {
            if (!TuftsEnabled || cell.tufts == null)
                return;
            float reach = GraphicsLevel.Low ? TuftLowDistance : TuftDistance;
            if (sqrDistance > reach * reach)
                return;
            for (int i = 0; i < tuftKinds.Length; i++)
            {
                TuftKind kind = tuftKinds[i];
                if (cell.tufts[i] == null || kind.mesh == null || kind.material == null)
                    continue;
                var rparams = new RenderParams(kind.material)
                {
                    worldBounds = cell.bounds,
                    shadowCastingMode = ShadowCastingMode.Off,
                    receiveShadows = true,
                    matProps = turf.props,
                };
                Graphics.RenderMeshInstanced(rparams, kind.mesh, 0, cell.tufts[i]);
            }
        }

        /// <summary>비운 자리에 든 포기를 뽑는다.</summary>
        private static void ClearTufts(Transform islandRoot, TurfCell cell)
        {
            if (cell.tufts == null)
                return;
            for (int i = 0; i < cell.tufts.Length; i++)
            {
                if (cell.tufts[i] == null)
                    continue;
                turfBuffer.Clear();
                foreach (Matrix4x4 matrix in cell.tufts[i])
                {
                    if (!ForestDecor.IsCleared(islandRoot, matrix.GetColumn(3)))
                        turfBuffer.Add(matrix);
                }
                if (turfBuffer.Count < cell.tufts[i].Length)
                    cell.tufts[i] = turfBuffer.Count > 0 ? turfBuffer.ToArray() : null;
            }
        }
    }
}
