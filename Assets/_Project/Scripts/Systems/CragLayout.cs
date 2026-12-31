using System;
using System.Collections.Generic;

namespace MakeGame.Systems
{
    /// <summary>
    /// 가파른 비탈과 바다 절벽에 바위벽을 박고, 그 밑에 떨어진 돌을 놓을 자리를 정한다. 동굴 입구 둘레와
    /// 시작 섬 정상의 갈라진 바위도 여기서 놓는다.
    ///
    /// 지면 메시는 1~2m 간격이라 절벽이 매끈한 흙벽처럼 보인다. 지층과 틈이 있는 바위 모델을 면에 반쯤 묻으면
    /// 가까이서도 멀리서도 바위산으로 읽힌다. 섬 모양과 섬 번호만 쓰므로 같은 섬은 늘 같은 배치다.
    /// UnityEngine을 쓰지 않아 미리보기에서도 같은 코드를 돌린다. 실제로 놓는 곳은 IslandMeshGenerator.Crags다.
    /// </summary>
    public static class CragLayout
    {
        /// <summary>쓰는 바위 모델. 이름은 Resources/Models의 파일 이름이다.</summary>
        public enum Kind
        {
            rock_cliff_a, rock_cliff_b, rock_mega_a, rock_mega_b, rock_stack_a,
            rock_rubble_a, rock_rubble_b, rock_a, rock_b, rock_c, rock_d, rock_e,
            rockform_f, rockform_l,
        }

        /// <summary>모델의 바깥 크기(너비, 높이, 깊이, m). 밑면은 y = 0이고 절벽 둘만 -0.5다.</summary>
        private static readonly float[,] Sizes =
        {
            { 8.5f, 5.9f, 4.2f }, { 9.5f, 6.7f, 4.6f }, { 3.6f, 4.1f, 3.3f }, { 3.2f, 5.2f, 2.9f }, { 2.6f, 3.3f, 2.35f },
            { 2.8f, 0.45f, 2.4f }, { 2.2f, 0.75f, 1.95f }, { 1.85f, 1.2f, 1.6f }, { 2.6f, 1.55f, 2.3f }, { 3.2f, 2.35f, 2.6f },
            { 2.95f, 0.95f, 2.45f }, { 2.15f, 3.2f, 1.9f }, { 3.2f, 4.5f, 2.9f }, { 7f, 1.2f, 5.5f },
        };

        /// <summary>바위 하나. 자리는 섬 로컬 좌표의 밑면 가운데, yaw는 도(0 = +Z, 시계 방향), scale은 세 축이 같다.</summary>
        public struct Crag
        {
            public Kind kind;
            public float x, y, z, yaw, scale;
            public float lean; // 산 쪽으로 눕힌 각도(도)
            public float roll; // 밖에서 볼 때 옆으로 기울인 각도(도)
            public bool solid; // 부딪히는 바위인가
            public float deep; // 충돌 껍질을 산속으로 늘린 깊이 배율(0 = 늘리지 않음). 바위와 비탈 사이의 빈틈에 빠지지 않게 한다
        }

        /// <summary>늘린 충돌 껍질의 배율(너비, 높이). 앞면과 윗면은 그대로 두고 뒤와 아래로만 늘린다.</summary>
        public const float DeepWidth = 1.08f, DeepHeight = 1.5f;

        /// <summary>늘린 껍질을 바위 기준으로 옮길 거리(위, 앞, 크기 1일 때 m).</summary>
        public static void DeepOffset(Crag c, out float up, out float forward)
        {
            up = -(DeepHeight - 1f) * Sizes[(int)c.kind, 1];
            forward = -(c.deep - 1f) * 0.5f * Sizes[(int)c.kind, 2];
        }

        /// <summary>후보 자리 하나. 바깥(내리막) 방향과 벽의 높이를 함께 적는다.</summary>
        private struct Face
        {
            public float x, y, z, outX, outZ, drop, rank, slope;
        }

        /// <summary>섬 하나의 배치를 만든다. cave는 그 섬의 동굴(없으면 null)이다.</summary>
        public static List<Crag> Build(IslandTerrainShape land, CaveShape cave, int salt)
        {
            var crags = new List<Crag>();
            if (cave != null)
                DressMouth(land, cave, crags);
            if (land.form == IslandTerrainShape.Form.Start)
            {
                // 정상의 갈라진 바위. 섬 어디서나 보이는 이정표라 정상보다 3m쯤 높게 세운다.
                crags.Add(new Crag { kind = Kind.rockform_f, x = -57f, z = 8.8f, y = land.Height(-57f, 8.8f) - 1.8f, yaw = 118f, scale = 1.9f, solid = true });
            }

            int fixedCount = crags.Count;
            List<Face> faces = FindFaces(land, salt, 0.8f, 99f, 4f);
            int limit = (int)(land.radius * 0.95f);
            var walls = new List<Wall>();
            // 높은 절벽은 폭 8~12m 큰 덩어리로 먼저 나누고, 작은 바위는 그 사이 틈과 가장자리에만 모은다.
            for (int i = 0; i < faces.Count && walls.Count < limit * 0.45f; i++)
            {
                if (faces[i].drop >= 6.5f)
                    AddWall(land, cave, crags, walls, faces[i], i, salt, 1.05f + 0.35f * Hash(i, 1, salt) + Math.Min(0.15f, faces[i].drop * 0.01f), 7.6f);
            }
            for (int i = 0; i < faces.Count && walls.Count < limit * 1.25f; i++)
            {
                if (Hash(i, 6, salt) < 0.85f)
                    AddWall(land, cave, crags, walls, faces[i], i, salt, Math.Max(0.6f, Math.Min(0.95f, faces[i].drop / 8f)) * (0.7f + 0.5f * Hash(i, 1, salt)), 3.9f);
            }
            // 물에 잠긴 절벽 밑동. 비워 두면 헤엄칠 때 칼로 자른 듯한 평평한 벽이 드러난다. 위쪽 큰 바위 사이의 좁은 틈에도 들어가게 거리를 줄인다.
            List<Face> drowned = FindFaces(land, salt + 500, -8f, 0.8f, 3f);
            int most = walls.Count + (int)(land.radius * 0.9f);
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < drowned.Count && walls.Count < most; i++)
                {
                    float size = Math.Max(0.75f, Math.Min(1.35f, drowned[i].drop / 6.5f)) * (0.85f + 0.3f * Hash(i, 7, salt));
                    AddWall(land, cave, crags, walls, drowned[i], 10000 + pass * 5000 + i, salt, pass == 0 ? size : size * 0.75f, pass == 0 ? 5.2f : 3.6f, 0.65f, 1.1f);
                }
            OpenPads(land, crags, fixedCount);
            return crags;
        }

        // ── 바위벽 ──────────────────────────────────────────────────────────────

        /// <summary>이미 놓은 벽 하나. reach는 다른 벽이 들어오지 못하는 거리다.</summary>
        private struct Wall
        {
            public Face face;
            public float reach;
        }

        /// <summary>자리가 비어 있고 길과 동굴을 막지 않으면 바위벽 하나를 묻고, 밑에 떨어진 돌을 놓는다. squeeze가 1보다 작으면 그만큼 촘촘히 놓고, 윗면은 highest보다 높지 않게 한다.</summary>
        private static void AddWall(IslandTerrainShape land, CaveShape cave, List<Crag> crags, List<Wall> walls,
            Face f, int i, int salt, float scale, float spacing, float squeeze = 1f, float highest = float.MaxValue)
        {
            float reach = spacing * scale;
            if (IsNearStart(land, f.x, f.z) || TooClose(walls, f, reach, squeeze))
                return;

            bool large = scale >= 1f;
            float r1 = Hash(i, 1, salt), r2 = Hash(i, 2, salt), r3 = Hash(i, 3, salt);
            Kind kind = r2 < (large ? 0.5f : 0.3f) ? Kind.rock_cliff_a : r2 < (large ? 1f : 0.55f) ? Kind.rock_cliff_b
                : r2 < 0.80f ? Kind.rock_mega_a : Kind.rock_mega_b;
            int k = (int)kind;
            float height = Sizes[k, 1] * scale, depth = Sizes[k, 2] * scale;
            // 바위 허리에서 앞면이 땅 밖으로 1.5~3m 나오게 묻는다. 큰 덩어리는 조금 더 나온다.
            float back = depth * 0.42f - (1.5f + 1.3f * r3) * Math.Min(1.25f, scale);
            var crag = new Crag
            {
                kind = kind, x = f.x - f.outX * back, z = f.z - f.outZ * back, y = f.y - height * (0.42f + 0.1f * r1),
                yaw = Degrees(f.outX, f.outZ) + (Hash(i, 4, salt) - 0.5f) * 30f, scale = scale, solid = true,
                lean = (90f - f.slope) * (0.15f + 0.3f * Hash(i, 5, salt)),
            };
            if (cave != null && CutsCave(cave, crag))
            {
                // 굴 지붕 위에서는 얇게 붙는 작은 바위로 바꿔 본다.
                crag.scale = scale * 0.55f;
                crag.x = f.x - f.outX * (back * 0.55f - 0.5f);
                crag.z = f.z - f.outZ * (back * 0.55f - 0.5f);
                crag.y = f.y - height * 0.26f;
                reach *= 0.55f;
                if (CutsCave(cave, crag))
                    return;
            }
            // 바다 밑을 채우는 바위는 물 위로 솟지 않게 내린다. 해변에서 보는 바다를 가리면 안 된다.
            float sink = Math.Max(0f, TopOf(crag) - highest);
            if (sink > 0f)
            {
                // 내린 만큼 비탈을 따라 바깥으로 옮겨, 앞면이 땅에 묻히지 않게 한다.
                float slide = Math.Min(2.5f, sink / MathF.Tan(Math.Max(20f, f.slope) * MathF.PI / 180f));
                crag.x += f.outX * slide;
                crag.z += f.outZ * slide;
                crag.y -= sink;
            }
            // 바위 윗면이 뒤쪽 비탈보다 솟으면 그 사이에 빠져나오지 못하는 구덩이가 생긴다. 비탈에 이어지도록 내린다.
            float above = AboveSlope(land, crag);
            if (above > height * 0.5f)
                return;
            crag.y -= Math.Max(0f, above);
            // 산길 바로 밑의 벽은 길보다 낮아질 때까지 내려 본다.
            for (int lower = 0; lower < 4 && BlocksRoute(land, crag); lower++)
                crag.y -= 0.8f;
            // 내리는 동안 굴 천장을 뚫었으면 놓지 않는다(방 안에 바위 토막이 떠 보인다).
            if (BlocksRoute(land, crag) || (cave != null && CutsCave(cave, crag)))
                return;
            // 껍질을 깊게 늘려 보고, 동굴이나 길로 나오거나 보이지 않는 벽이 땅 위로 솟으면 덜 늘린다.
            for (crag.deep = 2.1f; crag.deep > 1.2f; crag.deep -= 0.4f)
            {
                if ((cave == null || !CutsCave(cave, crag)) && !BlocksRoute(land, crag) && !ShowsBody(land, crag))
                    break;
            }
            if (crag.deep <= 1.2f)
                crag.deep = 0f;
            walls.Add(new Wall { face = f, reach = reach });
            crags.Add(crag);
            AddTalus(land, cave, crags, f, i, salt, scale);
        }

        /// <summary>높이가 low~high인 곳에서 46도보다 가파르고 벽 높이가 tall(m)을 넘는 자리를 모두 찾아, 높은 벽부터 늘어놓는다.</summary>
        private static List<Face> FindFaces(IslandTerrainShape land, int salt, float low, float high, float tall)
        {
            const float D = 1.1f, Reach = 3.2f;
            float step = land.radius > 120f ? 3.2f : 2.4f; // 큰 섬은 조금 성기게 찾아 계산을 줄인다
            int n = (int)(land.radius * 2f / step);
            float[] coarse = land.ReachHeights(out int size);
            var rows = new List<Face>[n + 1];
            System.Threading.Tasks.Parallel.For(0, n + 1, iz =>
            {
                var row = new List<Face>();
                for (int ix = 0; ix <= n; ix++)
                {
                    float x = ix * step - land.radius + (Hash(ix, iz, salt + 7) - 0.5f) * step;
                    float z = iz * step - land.radius + (Hash(ix, iz, salt + 8) - 0.5f) * step;
                    if (x * x + z * z > land.radius * land.radius)
                        continue;
                    // 이미 있는 2m 높이표로 완만한 곳을 먼저 걸러 높이 계산을 줄인다.
                    int cx = (int)MathF.Round((x + land.radius) / IslandTerrainShape.ReachCell), cz = (int)MathF.Round((z + land.radius) / IslandTerrainShape.ReachCell);
                    if (cx < 1 || cz < 1 || cx >= size - 1 || cz >= size - 1)
                        continue;
                    int at = cz * size + cx;
                    float sx = coarse[at + 1] - coarse[at - 1], sz = coarse[at + size] - coarse[at - size];
                    if (sx * sx + sz * sz < 5.5f)
                        continue;
                    float y = land.Height(x, z);
                    if (y < low || y >= high)
                        continue;
                    float gx = land.Height(x + D, z) - land.Height(x - D, z), gz = land.Height(x, z + D) - land.Height(x, z - D);
                    float g = MathF.Sqrt(gx * gx + gz * gz);
                    if (g < 2f * D * 1.05f)
                        continue;
                    float ox = -gx / g, oz = -gz / g;
                    float drop = land.Height(x - ox * Reach, z - oz * Reach) - land.Height(x + ox * Reach, z + oz * Reach);
                    if (drop < tall)
                        continue;
                    row.Add(new Face { x = x, y = y, z = z, outX = ox, outZ = oz, drop = drop, rank = drop * (0.7f + 0.6f * Hash(ix, iz, salt + 9)),
                        slope = MathF.Atan(g / (2f * D)) * 180f / MathF.PI });
                }
                rows[iz] = row;
            });

            var faces = new List<Face>();
            for (int i = 0; i < rows.Length; i++)
                faces.AddRange(rows[i]);
            faces.Sort((a, b) => b.rank.CompareTo(a.rank));
            return faces;
        }

        /// <summary>눕히고 기울인 뒤 바위에서 가장 높은 곳의 높이.</summary>
        private static float TopOf(Crag c)
        {
            var pose = new Pose(c);
            float top = float.MinValue;
            for (int i = -1; i <= 1; i++)
                for (int j = 0; j <= 2; j++)
                {
                    pose.At(i * 0.5f, 1f, j * 0.5f, out _, out float y, out _);
                    top = Math.Max(top, y);
                }
            return top;
        }

        /// <summary>바위 윗면이 바로 뒤 비탈보다 얼마나 솟았는가(m). 뒤쪽 가장자리의 가장 낮은 땅과 견준다.</summary>
        private static float AboveSlope(IslandTerrainShape land, Crag c)
        {
            var pose = new Pose(c);
            float above = float.MinValue;
            for (int i = -2; i <= 2; i++)
            {
                pose.At(i * 0.21f, 0.95f, 0.14f, out float x, out float y, out float z);
                above = Math.Max(above, y - land.Height(x, z));
            }
            return above - 0.3f;
        }

        /// <summary>늘린 껍질의 뒤쪽이 땅 위로 0.3m 넘게 솟는가. 보이는 바위가 없는 곳이라 투명한 벽이 된다.</summary>
        private static bool ShowsBody(IslandTerrainShape land, Crag c)
        {
            var pose = new Pose(c);
            float hidden = 1f - 1f / c.deep; // 뒤에서부터 이만큼이 보이는 바위 밖이다
            for (int i = -2; i <= 2; i++)
                for (int j = 0; j <= 3; j++)
                {
                    pose.At(i * 0.25f, 1f, j / 3f * (hidden + 0.06f), out float x, out float y, out float z);
                    if (y > land.Height(x, z) + 0.3f)
                        return true;
                }
            return false;
        }

        /// <summary>새 게임이 시작되는 자리 둘레인가. 첫 화면과 오프닝 연출이 쓰는 곳이라 비워 둔다.</summary>
        private static bool IsNearStart(IslandTerrainShape land, float x, float z)
        {
            float dx = x - 37f, dz = z - 21f;
            return land.form == IslandTerrainShape.Form.Start && dx * dx + dz * dz < 15f * 15f;
        }

        /// <summary>이미 고른 벽과 너무 가까운가. 높이 차이도 거리로 쳐서, 높은 절벽에는 위아래로 겹쳐 놓인다.</summary>
        private static bool TooClose(List<Wall> walls, Face f, float reach, float squeeze)
        {
            for (int i = 0; i < walls.Count; i++)
            {
                float dx = walls[i].face.x - f.x, dy = (walls[i].face.y - f.y) * 1.3f, dz = walls[i].face.z - f.z;
                float near = (walls[i].reach + reach) * 0.5f * squeeze;
                if (dx * dx + dy * dy + dz * dz < near * near)
                    return true;
            }
            return false;
        }

        /// <summary>벽 밑 완만한 곳에 떨어진 돌을 쌓는다. 벽 가까이에는 큰 돌, 멀어질수록 잔돌이다.</summary>
        private static void AddTalus(IslandTerrainShape land, CaveShape cave, List<Crag> crags, Face f, int index, int salt, float wall)
        {
            if (Hash(index, 11, salt) > 0.86f)
                return;
            float reach = 0f;
            for (float d = 1.5f; d < 13f && reach == 0f; d += 0.75f)
            {
                if (land.SlopeDegrees(f.x + f.outX * d, f.z + f.outZ * d) < 27f)
                    reach = d;
            }
            if (reach == 0f)
                return;
            int count = 1 + (int)(wall * (1.4f + 2.2f * Hash(index, 12, salt)));
            for (int i = 0; i < count; i++)
            {
                float far = (i + Hash(index, 30 + i, salt)) / count; // 0 = 벽 바로 밑, 1 = 무더기 끝
                float side = (Hash(index, 20 + i, salt) - 0.5f) * 8f * wall, d = reach - 0.4f + far * 4.2f;
                float x = f.x + f.outX * d - f.outZ * side, z = f.z + f.outZ * d + f.outX * side;
                float pick = far * 0.75f + Hash(index, 40 + i, salt) * 0.25f;
                Kind kind = pick < 0.10f ? Kind.rock_e : pick < 0.24f ? Kind.rock_c : pick < 0.38f ? Kind.rock_b
                    : pick < 0.48f ? Kind.rock_d : pick < 0.60f ? Kind.rock_a : pick < 0.80f ? Kind.rock_rubble_b : Kind.rock_rubble_a;
                float scale = 0.75f + 0.6f * Hash(index, 50 + i, salt);
                bool solid = kind >= Kind.rock_a && Sizes[(int)kind, 1] * scale > 0.9f;
                if (land.Height(x, z) < -1.2f || IsNearStart(land, x, z) || land.IsOnRoute(x, z, 1.6f + scale))
                    continue;
                AddOnGround(land, crags, kind, x, z, Hash(index, 60 + i, salt) * 360f, scale, solid ? 0.22f : 0.12f, solid);
                if ((solid && BlocksRoute(land, crags[crags.Count - 1])) || (cave != null && CutsCave(cave, crags[crags.Count - 1], 0f)))
                    crags.RemoveAt(crags.Count - 1);
            }
        }

        /// <summary>
        /// 길이나 집터, 앞마당을 막는가. 눕히고 기울인 뒤의 윗면을 촘촘히 찍어, 사람이 다닐 땅보다 솟은 부분이 있으면
        /// 막는 것으로 본다. 땅속에 묻힌 부분과 머리 위로 2m 넘게 떠 있는 부분은 괜찮다.
        /// </summary>
        private static bool BlocksRoute(IslandTerrainShape land, Crag c, bool pathsOnly = false)
        {
            var pose = new Pose(c);
            for (int i = -3; i <= 3; i++)
                for (int j = 0; j <= 4; j++)
                {
                    pose.At(i / 6f, 1f, j / 4f, out float x, out float y, out float z);
                    if (pathsOnly ? !land.IsOnPath(x, z, 0.7f) : !land.IsOnRoute(x, z, 0.7f))
                        continue;
                    pose.At(i / 6f, 0f, j / 4f, out _, out float bottom, out _);
                    float ground = land.Height(x, z);
                    if (y > ground + 0.05f && bottom < ground + 2f)
                        return true;
                }
            return false;
        }

        /// <summary>바위가 동굴의 빈 곳으로 튀어나오는가.</summary>
        private static bool CutsCave(CaveShape cave, Crag c, float margin = 0.5f)
        {
            var pose = new Pose(c);
            int nu = Steps(Sizes[(int)c.kind, 0] * c.scale), nv = Steps(Sizes[(int)c.kind, 1] * c.scale), nw = Steps(Sizes[(int)c.kind, 2] * c.scale);
            for (int i = 0; i <= nu; i++)
                for (int j = 0; j <= nv; j++)
                    for (int m = 0; m <= nw; m++)
                    {
                        pose.At((float)i / nu - 0.5f, (float)j / nv, (float)m / nw, out float x, out float y, out float z);
                        if (cave.Air(x, y, z) > -margin)
                            return true;
                    }
            return false;
        }

        /// <summary>길이를 1.2m 안쪽 간격으로 나누는 칸 수(2~8).</summary>
        private static int Steps(float length)
        {
            return Math.Max(2, Math.Min(8, (int)MathF.Ceiling(length / 1.2f)));
        }

        /// <summary>
        /// 입구 바위가 굴 안으로 뚫고 나온 만큼 바깥으로 당긴다. 모델은 상자보다 모서리가 깎여 있어 상자를 조금 줄여 본다.
        /// 입구선에서 1.1m 안쪽부터만 본다. 그 바깥은 처마로 보이는 자리다. 끝내 못 빼면 false다.
        /// </summary>
        private static bool PullOut(CaveShape cave, ref Crag c, CaveShape.Mouth m)
        {
            float a = m.yaw * MathF.PI / 180f, ox = MathF.Sin(a), oz = MathF.Cos(a);
            for (int step = 0; step < 9; step++)
            {
                if (!ShowsInside(cave, c, m, ox, oz))
                    return true;
                c.x += ox * 0.25f;
                c.z += oz * 0.25f;
            }
            return false;
        }

        /// <summary>바위의 일부가 입구선 안쪽 굴의 빈 곳에 있는가.</summary>
        private static bool ShowsInside(CaveShape cave, Crag c, CaveShape.Mouth m, float ox, float oz)
        {
            var pose = new Pose(c);
            float low = c.kind <= Kind.rock_cliff_b ? -0.08f : 0.05f; // 절벽 모델은 밑면이 -0.5m다.
            for (int i = 0; i <= 8; i++)
                for (int j = 0; j <= 5; j++)
                    for (int k = 0; k <= 6; k++)
                    {
                        pose.At((i / 8f - 0.5f) * 0.94f, low + (0.95f - low) * j / 5f, 0.05f + k * 0.15f, out float x, out float y, out float z);
                        if ((x - m.x) * ox + (z - m.z) * oz < -1.1f && cave.Air(x, y, z) > 0f)
                            return true;
                    }
            return false;
        }

        /// <summary>섬 전체의 지층이 기운 방향. 셰이더의 bedY, CragField의 BedTilt와 같은 면이다.</summary>
        public const float BedX = 0.07f, BedZ = 0.09f;

        /// <summary>바위의 충돌 상자. 눕힘, 옆 기울기, 지층 기울기, 산속으로 늘린 껍질을 모두 넣는다.</summary>
        private readonly struct Pose
        {
            private readonly Crag c;
            private readonly float m00, m01, m02, m10, m11, m12, m20, m21, m22, wide, tall, thick;

            public Pose(Crag crag)
            {
                c = crag;
                const float Rad = MathF.PI / 180f;
                float cy = MathF.Cos(c.yaw * Rad), sy = MathF.Sin(c.yaw * Rad), cx = MathF.Cos(-c.lean * Rad), sx = MathF.Sin(-c.lean * Rad);
                float cz = MathF.Cos(c.roll * Rad), sz = MathF.Sin(c.roll * Rad);
                m00 = cy * cz + sy * sx * sz; m01 = -cy * sz + sy * sx * cz; m02 = sy * cx;
                m10 = cx * sz; m11 = cx * cz; m12 = -sx;
                m20 = -sy * cz + cy * sx * sz; m21 = sy * sz + cy * sx * cz; m22 = cy * cx;
                int k = (int)c.kind;
                wide = Sizes[k, 0] * c.scale * (c.deep > 0f ? DeepWidth : 1f);
                tall = Sizes[k, 1] * c.scale;
                thick = Sizes[k, 2] * c.scale;
            }

            /// <summary>상자 안의 한 점. u는 -0.5~0.5(왼쪽~오른쪽), v는 0~1(밑~위), w는 0~1(뒤~앞)이다.</summary>
            public void At(float u, float v, float w, out float x, out float y, out float z)
            {
                float a = u * wide, b = (c.deep > 0f ? 1f - (1f - v) * DeepHeight : v) * tall;
                float d = (0.5f - (1f - w) * (c.deep > 0f ? c.deep : 1f)) * thick;
                x = m00 * a + m01 * b + m02 * d;
                y = m10 * a + m11 * b + m12 * d;
                z = m20 * a + m21 * b + m22 * d;
                // 지층 기울기는 6도쯤으로 작아 1차 근사로 충분하다.
                float up = y - BedX * x - BedZ * z;
                x += BedX * y + c.x;
                z += BedZ * y + c.z;
                y = up + c.y;
            }
        }

        // ── 집터까지 가는 길 ────────────────────────────────────────────────────

        /// <summary>
        /// 평평한 자리마다 섬 가운데에서 걸어서 닿는지 보고, 바위가 둘러막았으면 가장 적게 치우는 길의 바위를 뺀다.
        /// 입구를 꾸민 바위처럼 앞에서 정한 fixedCount개는 건드리지 않는다.
        /// </summary>
        private static void OpenPads(IslandTerrainShape land, List<Crag> crags, int fixedCount)
        {
            const float Cell = IslandTerrainShape.ReachCell, Step = IslandTerrainShape.ReachStep;
            float[] heights = land.ReachHeights(out int size);

            var covers = new Dictionary<int, List<int>>(); // 칸마다 그 칸을 막는 바위
            for (int i = 0; i < crags.Count; i++)
            {
                if (crags[i].solid)
                    Cover(land, crags[i], i, heights, size, Cell, covers);
            }

            // 막힌 칸을 지나는 값을 1, 빈 칸을 0으로 두고 가운데에서 번져 나간다.
            var cost = new int[heights.Length];
            var from = new int[heights.Length];
            for (int i = 0; i < cost.Length; i++)
                cost[i] = int.MaxValue;
            int middle = size / 2 * size + size / 2;
            var now = new Queue<int>();
            var later = new Queue<int>();
            cost[middle] = 0;
            from[middle] = -1;
            now.Enqueue(middle);
            for (int level = 0; now.Count > 0; level++)
            {
                while (now.Count > 0)
                {
                    int at = now.Dequeue();
                    if (cost[at] != level)
                        continue;
                    int ax = at % size, az = at / size;
                    for (int k = 0; k < 4; k++)
                    {
                        int nx = ax + (k == 0 ? 1 : k == 1 ? -1 : 0), nz = az + (k == 2 ? 1 : k == 3 ? -1 : 0);
                        int to = nz * size + nx;
                        if (nx < 0 || nz < 0 || nx >= size || nz >= size || heights[to] < -0.6f || Math.Abs(heights[to] - heights[at]) > Step)
                            continue;
                        int price = level + (covers.ContainsKey(to) ? 1 : 0);
                        if (price >= cost[to])
                            continue;
                        cost[to] = price;
                        from[to] = at;
                        (price == level ? now : later).Enqueue(to);
                    }
                }
                Queue<int> empty = now;
                now = later;
                later = empty;
            }

            var remove = new HashSet<int>();
            for (int i = 0; i < land.PadCount; i++)
            {
                land.GetPad(i, out float px, out float pz);
                int at = (int)MathF.Round((pz + land.radius) / Cell) * size + (int)MathF.Round((px + land.radius) / Cell);
                if (at < 0 || at >= cost.Length || cost[at] == int.MaxValue || cost[at] == 0)
                    continue;
                for (; at >= 0; at = from[at])
                {
                    if (covers.TryGetValue(at, out List<int> rocks))
                        remove.UnionWith(rocks);
                }
            }
            for (int i = crags.Count - 1; i >= fixedCount; i--)
            {
                if (remove.Contains(i))
                    crags.RemoveAt(i);
            }
        }

        /// <summary>바위 하나가 걷는 땅 위로 솟은 칸을 모두 적는다.</summary>
        private static void Cover(IslandTerrainShape land, Crag c, int index, float[] heights, int size, float cell, Dictionary<int, List<int>> covers)
        {
            var pose = new Pose(c);
            int last = -1;
            for (int i = 0; i <= 8; i++)
                for (int j = 0; j <= 8; j++)
                {
                    pose.At((i / 8f - 0.5f) * 1.1f, 0.9f, j / 8f * 1.1f - 0.05f, out float x, out float y, out float z);
                    int ix = (int)MathF.Round((x + land.radius) / cell), iz = (int)MathF.Round((z + land.radius) / cell);
                    int at = iz * size + ix;
                    if (at == last || ix < 0 || iz < 0 || ix >= size || iz >= size || y < heights[at] + 0.5f)
                        continue;
                    last = at;
                    if (!covers.TryGetValue(at, out List<int> rocks))
                        covers[at] = rocks = new List<int>();
                    if (!rocks.Contains(index))
                        rocks.Add(index);
                }
        }

        // ── 동굴 입구 ───────────────────────────────────────────────────────────

        /// <summary>입구 둘레의 바위. 왼쪽은 큰 덩어리, 오른쪽은 낮은 무더기로 기울기를 달리하고 위에는 턱을 얹는다.</summary>
        private static void DressMouth(IslandTerrainShape land, CaveShape cave, List<Crag> crags)
        {
            for (int i = 0; i < cave.mouths.Count; i++)
            {
                CaveShape.Mouth m = cave.mouths[i];
                float half = m.width * 0.5f;
                int first = crags.Count;
                // 자리마다 세 가지 꾸밈과 좌우를 달리한다. 시작 섬은 늘 첫 꾸밈이다.
                int cx = (int)MathF.Round(m.x), cz = (int)MathF.Round(m.z);
                bool fixedLook = land.form == IslandTerrainShape.Form.Start;
                int look = fixedLook ? 0 : (int)(Hash(cx, cz, 9101) * 2.999f);
                float side = fixedLook || Hash(cx, cz, 9102) < 0.5f ? 1f : -1f;
                if (look == 0)
                    DressBuried(crags, m, half, side);
                else if (look == 1)
                    DressPillars(crags, m, half, side);
                else
                    DressBroken(crags, m, half, side);
                for (int k = first; k < crags.Count; k++)
                {
                    if (crags[k].y < m.floorY)
                        crags[k] = SettleOnGround(land, crags[k]);
                }
                for (int k = crags.Count - 1; k >= first; k--)
                {
                    Crag piece = crags[k];
                    if (PullOut(cave, ref piece, m))
                        crags[k] = piece;
                    else
                        crags.RemoveAt(k);
                }
                // 해식 동굴에는 옆에서 물가 길이 들어온다. 그 길을 막는 바위는 놓지 않는다.
                for (int k = crags.Count - 1; k >= first; k--)
                {
                    if (BlocksRoute(land, crags[k], true))
                        crags.RemoveAt(k);
                }
            }
        }

        /// <summary>
        /// 입구 앞마당 밖은 비탈이라 땅이 입구 바닥보다 낮을 수 있다. 바위 밑동이 뜬 만큼 내려 앉힌다.
        /// 물속으로 깊이 꺼지는 자리에서는 2.5m까지만 내린다.
        /// </summary>
        private static Crag SettleOnGround(IslandTerrainShape land, Crag c)
        {
            float reach = Sizes[(int)c.kind, 0] * c.scale * 0.35f;
            float low = land.Height(c.x, c.z);
            low = MathF.Min(low, MathF.Min(land.Height(c.x - reach, c.z), land.Height(c.x + reach, c.z)));
            low = MathF.Min(low, MathF.Min(land.Height(c.x, c.z - reach), land.Height(c.x, c.z + reach)));
            c.y = MathF.Max(MathF.Min(c.y, low - 0.1f), c.y - 2.5f);
            return c;
        }

        /// <summary>산에 반쯤 묻힌 큰 절벽과 무너진 돌더미. side가 -1이면 좌우를 바꾼다.</summary>
        private static void DressBuried(List<Crag> crags, CaveShape.Mouth m, float half, float side)
        {
            // 왼쪽은 산에서 튀어나온 큰 덩어리 하나, 오른쪽은 무너져 내린 돌더미다.
            AddAtMouth(crags, m, Kind.rock_cliff_b, side * (-half - 4.0f), -0.9f, 1.3f, side * 24f, 1.0f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_c, side * (-half - 2.0f), -0.6f, 3.6f, side * 20f, 0.70f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_rubble_b, side * (-half - 0.8f), -0.12f, 4.0f, side * 35f, 0.8f, 0f, false);
            AddAtMouth(crags, m, Kind.rock_c, side * (half + 2.3f), -0.5f, 1.0f, side * 200f, 1.15f, side * 12f, true);
            AddAtMouth(crags, m, Kind.rock_b, side * (half + 2.1f), -0.35f, 2.6f, side * 140f, 0.85f, side * -8f, true);
            AddAtMouth(crags, m, Kind.rock_e, side * (half + 4.6f), -0.5f, 1.4f, side * 60f, 0.95f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_a, side * (half + 3.2f), -0.15f, 3.6f, side * 80f, 0.75f, 0f, false);
            AddAtMouth(crags, m, Kind.rock_rubble_a, side * (half + 1.9f), -0.1f, 4.3f, side * 190f, 1.0f, 0f, false);
            // 처마: 왼쪽 덩어리에서 비스듬히 내려온 판. 오른쪽 끝이 구멍 윗선을 조금 가린다.
            AddAtMouth(crags, m, Kind.rockform_l, side * (-1.1f), m.height + 0.42f, -0.75f, side * 10f, 0.95f, side * 9f, true);
            AddAtMouth(crags, m, Kind.rock_d, side * (half + 0.6f), m.height - 0.38f, 0.1f, side * 75f, 0.95f, side * 18f, true);
            AddAtMouth(crags, m, Kind.rock_cliff_a, side * (-1.6f), m.height + 1.0f, -0.9f, side * 12f, 0.85f, side * 4f, true);
            AddAtMouth(crags, m, Kind.rock_c, side * (2.9f), m.height + 0.3f, -0.6f, side * 100f, 0.95f, 0f, false);
        }

        /// <summary>두 기둥과 그 위에 걸친 판. side가 -1이면 좌우를 바꾼다.</summary>
        private static void DressPillars(List<Crag> crags, CaveShape.Mouth m, float half, float side)
        {
            // 두 기둥이 양옆에 서고 그 위에 판 하나가 걸쳐 있다.
            AddAtMouth(crags, m, Kind.rock_mega_a, side * (-half - 2.5f), -0.8f, 1.0f, side * 15f, 1.25f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_b, side * (-half - 2.3f), -0.4f, 3.4f, side * 70f, 0.90f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_rubble_a, side * (-half - 1.4f), -0.1f, 4.6f, side * 20f, 0.9f, 0f, false);
            AddAtMouth(crags, m, Kind.rock_mega_b, side * (half + 2.3f), -1.0f, 0.6f, side * 190f, 1.20f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_d, side * (half + 2.7f), -0.2f, 3.4f, side * 30f, 0.90f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_e, side * (half + 4.9f), -0.6f, 1.2f, side * 75f, 1.05f, side * 6f, true);
            AddAtMouth(crags, m, Kind.rockform_l, side * (0.6f), m.height + 0.50f, -0.7f, side * -8f, 0.90f, side * -6f, true);
            AddAtMouth(crags, m, Kind.rock_d, side * (-half - 0.6f), m.height + 0.1f, -0.2f, side * 40f, 1.10f, side * -12f, true);
            AddAtMouth(crags, m, Kind.rock_c, side * (1.2f), m.height + 0.9f, -1.5f, side * 65f, 1.15f, 0f, false);
        }

        /// <summary>물러난 낮은 절벽과 켜켜이 쌓인 돌. side가 -1이면 좌우를 바꾼다.</summary>
        private static void DressBroken(List<Crag> crags, CaveShape.Mouth m, float half, float side)
        {
            // 낮은 절벽이 한쪽으로 물러나 있고, 다른 쪽에는 켜켜이 쌓인 돌과 떨어진 덩어리가 있다.
            AddAtMouth(crags, m, Kind.rock_cliff_a, side * (-half - 4.7f), -1.2f, 0.3f, side * 18f, 0.95f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_a, side * (-half - 1.8f), -0.2f, 3.5f, side * 50f, 0.95f, 0f, false);
            AddAtMouth(crags, m, Kind.rock_stack_a, side * (half + 2.3f), -0.7f, 0.9f, side * 30f, 1.25f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_c, side * (half + 2.6f), -0.5f, 3.5f, side * 110f, 0.85f, side * 7f, true);
            AddAtMouth(crags, m, Kind.rock_rubble_b, side * (half + 1.6f), -0.1f, 5.2f, side * 100f, 1.1f, 0f, false);
            AddAtMouth(crags, m, Kind.rock_b, side * (half + 4.8f), -0.5f, 1.8f, side * 15f, 1.0f, 0f, true);
            AddAtMouth(crags, m, Kind.rock_cliff_b, side * (1.5f), m.height + 0.7f, -1.2f, side * -10f, 0.75f, side * -4f, true);
            AddAtMouth(crags, m, Kind.rock_d, side * (-half - 0.4f), m.height - 0.1f, 0.1f, side * 110f, 1.0f, side * -14f, true);
        }

        /// <summary>입구 기준 자리에 놓는다. across는 밖을 볼 때 오른쪽, up은 바닥 위 높이, outward는 밖으로 나온 거리다.</summary>
        private static void AddAtMouth(List<Crag> crags, CaveShape.Mouth m, Kind kind, float across, float up, float outward,
            float turn, float scale, float roll, bool solid)
        {
            float a = m.yaw * MathF.PI / 180f, ox = MathF.Sin(a), oz = MathF.Cos(a);
            crags.Add(new Crag
            {
                kind = kind, x = m.x + ox * outward + oz * across, y = m.floorY + up, z = m.z + oz * outward - ox * across,
                yaw = m.yaw + turn, scale = scale, roll = roll, solid = solid,
            });
        }

        // ── 도구 ────────────────────────────────────────────────────────────────

        /// <summary>땅에 놓는다. 발자국 안에서 가장 낮은 땅에 맞춘 뒤 높이의 sink만큼 더 묻어, 비탈에서도 밑이 뜨지 않는다.</summary>
        private static void AddOnGround(IslandTerrainShape land, List<Crag> crags, Kind kind, float x, float z,
            float yaw, float scale, float sink, bool solid)
        {
            float reach = Math.Min(Sizes[(int)kind, 0], Sizes[(int)kind, 2]) * 0.4f * scale;
            float low = land.Height(x, z);
            for (int i = 0; i < 6; i++)
                low = Math.Min(low, land.Height(x + reach * MathF.Cos(i * 1.0472f), z + reach * MathF.Sin(i * 1.0472f)));
            low = Math.Max(low, land.Height(x, z) - Sizes[(int)kind, 1] * scale * 0.55f);
            crags.Add(new Crag { kind = kind, x = x, z = z, y = low - Sizes[(int)kind, 1] * scale * sink, yaw = yaw, scale = scale, solid = solid });
        }

        /// <summary>바위가 차지하는 원의 반지름. 풀숲과 자원이 이 안을 피한다.</summary>
        public static float Footprint(Crag c)
        {
            return (Sizes[(int)c.kind, 0] + Sizes[(int)c.kind, 2]) * 0.25f * c.scale;
        }

        /// <summary>방향 벡터를 yaw(도)로 바꾼다.</summary>
        private static float Degrees(float x, float z)
        {
            return MathF.Atan2(x, z) * 180f / MathF.PI;
        }

        /// <summary>정수 셋에서 0~1 값을 만든다.</summary>
        private static float Hash(int a, int b, int c)
        {
            unchecked
            {
                uint h = (uint)a * 0x9E3779B1u ^ (uint)b * 0x85EBCA77u ^ (uint)c * 0xC2B2AE3Du;
                h = (h ^ (h >> 15)) * 0x2C1B3C6Du;
                h = (h ^ (h >> 12)) * 0x297A2D39u;
                return ((h ^ (h >> 15)) & 0xFFFFFFu) / 16777216f;
            }
        }
    }
}
