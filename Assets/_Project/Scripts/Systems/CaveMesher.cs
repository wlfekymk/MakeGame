using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// CaveShape를 메시로 바꾼다. 두 가지를 만든다.
    ///  · 벽: 빈 곳의 경계면. 안쪽을 향하고, 지면 위로 나온 부분은 잘라 낸다.
    ///  · 구멍: 지면 삼각형에서 빈 곳에 걸친 부분을 잘라 낸다.
    /// 두 절단선이 같은 곡선(빈 곳의 경계와 지면이 만나는 선)이라 입구와 천장 구멍이 이어진다.
    /// </summary>
    public static class CaveMesher
    {
        /// <summary>벽 격자 한 칸(m).</summary>
        private const float Cell = 0.34f;

        /// <summary>벽을 지면보다 이만큼(m) 더 남겨 두 절단선 사이의 실금을 가린다.</summary>
        private const float Lip = 0.035f;

        /// <summary>빈 곳 값이 이보다 크면 지면을 뚫는다. 앞마당 바닥처럼 굴 바닥과 겹치는 면은 남는다.</summary>
        private const float CutLevel = 0.09f;

        /// <summary>메시 하나 분량의 정점과 삼각형.</summary>
        public sealed class Data
        {
            public readonly List<Vector3> vertices = new List<Vector3>();
            public readonly List<int> triangles = new List<int>();
        }

        // ── 벽 ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// 빈 곳의 경계면을 만든다. 칸마다 정점 하나를 두고 이웃 칸과 이어 붙이는 방식이라 각이 지지 않는다.
        /// ground는 섬 로컬 (x, z)의 지면 높이다.
        /// </summary>
        public static Data BuildWalls(CaveShape cave, Func<float, float, float> ground, float top)
        {
            cave.Bounds(top, out float x0, out float y0, out float z0, out float x1, out float y1, out float z1);
            int nx = (int)MathF.Ceiling((x1 - x0) / Cell) + 1, ny = (int)MathF.Ceiling((y1 - y0) / Cell) + 1;
            int nz = (int)MathF.Ceiling((z1 - z0) / Cell) + 1;

            var air = new float[nx * ny * nz];
            Parallel.For(0, nz, k =>
            {
                for (int j = 0; j < ny; j++)
                    for (int i = 0; i < nx; i++)
                        air[(k * ny + j) * nx + i] = cave.Air(x0 + i * Cell, y0 + j * Cell, z0 + k * Cell);
            });

            var raw = new Data();
            var above = new List<float>();
            var slot = new int[air.Length];
            for (int i = 0; i < slot.Length; i++)
                slot[i] = -1;

            for (int k = 0; k < nz - 1; k++)
                for (int j = 0; j < ny - 1; j++)
                    for (int i = 0; i < nx - 1; i++)
                    {
                        if (!TryCellPoint(air, nx, ny, i, j, k, out Vector3 local))
                            continue;
                        var p = new Vector3(x0 + (i + local.x) * Cell, y0 + (j + local.y) * Cell, z0 + (k + local.z) * Cell);
                        slot[(k * ny + j) * nx + i] = raw.vertices.Count;
                        raw.vertices.Add(p);
                        above.Add(p.y - ground(p.x, p.z) - Lip);
                    }

            for (int k = 1; k < nz - 1; k++)
                for (int j = 1; j < ny - 1; j++)
                    for (int i = 1; i < nx - 1; i++)
                    {
                        int at = (k * ny + j) * nx + i;
                        bool here = air[at] > 0f;
                        // 격자 변 셋을 본다. 변의 양 끝이 빈 곳과 바위로 갈리면 둘레 네 칸의 정점을 잇는다.
                        AddQuad(raw, slot, here, air[at + 1] > 0f, at, nx, nx * ny);
                        AddQuad(raw, slot, here, air[at + nx] > 0f, at, nx * ny, 1);
                        AddQuad(raw, slot, here, air[at + nx * ny] > 0f, at, 1, nx);
                    }

            return ClipBelow(raw, above);
        }

        /// <summary>칸의 여덟 모서리 사이에서 경계가 지나는 자리의 평균(칸 안 0~1). 경계가 없으면 false.</summary>
        private static bool TryCellPoint(float[] air, int nx, int ny, int i, int j, int k, out Vector3 local)
        {
            local = Vector3.zero;
            int at = (k * ny + j) * nx + i, dz = nx * ny;
            int count = 0;
            for (int e = 0; e < 12; e++)
            {
                // 변 0~3은 x축, 4~7은 y축, 8~11은 z축 방향이다.
                int axis = e >> 2, u = e & 1, v = (e >> 1) & 1;
                int ox = axis == 0 ? 0 : u, oy = axis == 1 ? 0 : axis == 0 ? u : v, oz = axis == 2 ? 0 : v;
                int from = at + ox + oy * nx + oz * dz;
                int to = from + (axis == 0 ? 1 : axis == 1 ? nx : dz);
                float a = air[from], b = air[to];
                if (a > 0f == b > 0f)
                    continue;
                float t = a / (a - b);
                local.x += ox + (axis == 0 ? t : 0f);
                local.y += oy + (axis == 1 ? t : 0f);
                local.z += oz + (axis == 2 ? t : 0f);
                count++;
            }
            if (count == 0)
                return false;
            local.x /= count;
            local.y /= count;
            local.z /= count;
            return true;
        }

        /// <summary>격자 변 하나를 둘러싼 네 칸을 사각형으로 잇는다. 앞면은 빈 곳을 향한다.</summary>
        private static void AddQuad(Data mesh, int[] slot, bool here, bool there, int at, int stepU, int stepV)
        {
            if (here == there)
                return;
            int a = slot[at - stepU - stepV], b = slot[at - stepV], c = slot[at], d = slot[at - stepU];
            if (a < 0 || b < 0 || c < 0 || d < 0)
                return;
            if (here)
            {
                int swap = b;
                b = d;
                d = swap;
            }
            mesh.triangles.Add(a); mesh.triangles.Add(b); mesh.triangles.Add(c);
            mesh.triangles.Add(a); mesh.triangles.Add(c); mesh.triangles.Add(d);
        }

        /// <summary>value가 0보다 큰 쪽을 잘라 내고 쓰는 정점만 남긴다.</summary>
        private static Data ClipBelow(Data raw, List<float> value)
        {
            var result = new Data();
            var map = new Dictionary<long, int>();
            var polygon = new List<int>(4);
            for (int t = 0; t < raw.triangles.Count; t += 3)
            {
                polygon.Clear();
                for (int e = 0; e < 3; e++)
                {
                    int a = raw.triangles[t + e], b = raw.triangles[t + (e + 1) % 3];
                    float va = value[a], vb = value[b];
                    if (va <= 0f)
                        polygon.Add(Keep(raw, result, map, a, a, 0f));
                    if (va <= 0f != vb <= 0f)
                        polygon.Add(a < b ? Keep(raw, result, map, a, b, va / (va - vb)) : Keep(raw, result, map, b, a, vb / (vb - va)));
                }
                for (int i = 2; i < polygon.Count; i++)
                {
                    result.triangles.Add(polygon[0]);
                    result.triangles.Add(polygon[i - 1]);
                    result.triangles.Add(polygon[i]);
                }
            }
            return result;
        }

        /// <summary>원래 정점이나 변 위의 새 정점을 결과에 한 번만 넣고 번호를 돌려준다.</summary>
        private static int Keep(Data raw, Data result, Dictionary<long, int> map, int a, int b, float t)
        {
            // (a << 32) | b는 a와 b가 같을 때 해시가 모두 0이 되어 찾기가 느려진다.
            long key = (long)a * 4194304L + (b - a);
            if (map.TryGetValue(key, out int index))
                return index;
            Vector3 p = raw.vertices[a], q = raw.vertices[b];
            index = result.vertices.Count;
            result.vertices.Add(new Vector3(p.x + (q.x - p.x) * t, p.y + (q.y - p.y) * t, p.z + (q.z - p.z) * t));
            map[key] = index;
            return index;
        }

        /// <summary>종유석과 석순을 한 메시로 만든다. 마디마다 굵기를 흔들어 매끈한 원뿔로 보이지 않게 한다.</summary>
        public static Data BuildSpikes(List<CaveShape.Spike> spikes)
        {
            const int Sides = 7, Rings = 6;
            var data = new Data();
            for (int s = 0; s < spikes.Count; s++)
            {
                CaveShape.Spike spike = spikes[s];
                int first = data.vertices.Count;
                float sign = spike.up ? 1f : -1f;
                for (int ring = 0; ring < Rings; ring++)
                {
                    float t = (float)ring / Rings;
                    float wave = 1f + 0.22f * MathF.Sin(ring * 2.3f + s * 1.7f);
                    float r = spike.radius * wave * (MathF.Pow(1f - t, 1.5f) * 0.9f + 0.1f * (1f - t));
                    float bend = spike.length * 0.06f * t * MathF.Sin(s * 2.9f);
                    for (int k = 0; k < Sides; k++)
                    {
                        float a = MathF.PI * 2f * k / Sides + s + ring * 0.25f;
                        data.vertices.Add(new Vector3(spike.x + bend + MathF.Cos(a) * r,
                            spike.y + sign * spike.length * t, spike.z + MathF.Sin(a) * r));
                    }
                }
                int tip = data.vertices.Count;
                data.vertices.Add(new Vector3(spike.x + spike.length * 0.06f * MathF.Sin(s * 2.9f), spike.y + sign * spike.length, spike.z));
                for (int ring = 0; ring < Rings; ring++)
                    for (int k = 0; k < Sides; k++)
                    {
                        int a = first + ring * Sides + k, b = first + ring * Sides + (k + 1) % Sides;
                        int c = ring == Rings - 1 ? tip : a + Sides, d = ring == Rings - 1 ? tip : b + Sides;
                        AddFace(data, a, c, b, spike.up);
                        if (ring < Rings - 1)
                            AddFace(data, b, c, d, spike.up);
                    }
            }
            return data;
        }

        /// <summary>삼각형 하나를 더한다. keep이 false면 감는 방향을 뒤집는다.</summary>
        private static void AddFace(Data data, int a, int b, int c, bool keep)
        {
            data.triangles.Add(a);
            data.triangles.Add(keep ? b : c);
            data.triangles.Add(keep ? c : b);
        }

        // ── 지면의 구멍 ─────────────────────────────────────────────────────────

        /// <summary>지면에 새로 생긴 정점. 원래 정점 세 개를 섞은 값이라 어떤 속성이든 같은 무게로 옮길 수 있다.</summary>
        public struct Mix
        {
            public int a, b, c;
            public float wa, wb, wc;
        }

        /// <summary>
        /// 지면 삼각형에서 빈 곳에 걸친 부분을 잘라 낸다. 원래 정점의 번호는 그대로 두고 새 정점만 뒤에 붙인다.
        /// added에는 새 정점을 만드는 법이 순서대로 들어간다. 자른 곳이 없으면 원래 목록을 그대로 돌려준다.
        /// </summary>
        public static int[] CutGround(CaveShape cave, Vector3[] vertices, int[] triangles, float top, List<Mix> added)
        {
            cave.Bounds(top, out float x0, out _, out float z0, out float x1, out _, out float z1);
            var result = new List<int>(triangles.Length + 3000);
            var points = new List<Corner>(6);
            var clipped = new List<Corner>(6);
            var ids = new Dictionary<(int, int, int, int, int), int>();
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int ia = triangles[t], ib = triangles[t + 1], ic = triangles[t + 2];
                Vector3 a = vertices[ia], b = vertices[ib], c = vertices[ic];
                bool near = Math.Max(a.x, Math.Max(b.x, c.x)) > x0 && Math.Min(a.x, Math.Min(b.x, c.x)) < x1
                    && Math.Max(a.z, Math.Max(b.z, c.z)) > z0 && Math.Min(a.z, Math.Min(b.z, c.z)) < z1;
                if (!near || !Touches(cave, a, b, c))
                {
                    result.Add(ia); result.Add(ib); result.Add(ic);
                    continue;
                }

                // 삼각형 하나를 Split×Split으로 잘게 나눈 뒤 조각마다 자른다.
                for (int i = 0; i < Split; i++)
                    for (int j = 0; j < Split - i; j++)
                    {
                        AddPiece(cave, a, b, c, ia, ib, ic, i, j, i + 1, j, i, j + 1, points, clipped, ids, added, vertices.Length, result);
                        if (i + j < Split - 1)
                            AddPiece(cave, a, b, c, ia, ib, ic, i + 1, j, i + 1, j + 1, i, j + 1, points, clipped, ids, added, vertices.Length, result);
                    }
            }
            return result.ToArray();
        }

        /// <summary>구멍 가까운 지면 삼각형을 한 변에 몇 조각으로 나누는가.</summary>
        private const int Split = 8;

        /// <summary>조각의 꼭짓점 하나. 원래 삼각형의 무게중심 좌표와 빈 곳 값.</summary>
        private struct Corner
        {
            public float u, v, value;
        }

        /// <summary>지면 삼각형이 빈 곳에 닿는지 잘게 찍어 본다.</summary>
        private static bool Touches(CaveShape cave, Vector3 a, Vector3 b, Vector3 c)
        {
            for (int i = 0; i <= Split; i++)
                for (int j = 0; j <= Split - i; j++)
                {
                    if (Value(cave, a, b, c, (float)i / Split, (float)j / Split) > 0f)
                        return true;
                }
            return false;
        }

        /// <summary>무게중심 좌표(u는 b 쪽, v는 c 쪽)의 빈 곳 값.</summary>
        private static float Value(CaveShape cave, Vector3 a, Vector3 b, Vector3 c, float u, float v)
        {
            float w = 1f - u - v;
            return cave.Air(a.x * w + b.x * u + c.x * v, a.y * w + b.y * u + c.y * v, a.z * w + b.z * u + c.z * v) - CutLevel;
        }

        /// <summary>잘게 나눈 조각 하나를 빈 곳 경계에서 잘라 남는 부분을 더한다.</summary>
        private static void AddPiece(CaveShape cave, Vector3 a, Vector3 b, Vector3 c, int ia, int ib, int ic,
            int i0, int j0, int i1, int j1, int i2, int j2, List<Corner> points, List<Corner> clipped,
            Dictionary<(int, int, int, int, int), int> ids, List<Mix> added, int first, List<int> result)
        {
            points.Clear();
            points.Add(MakeCorner(cave, a, b, c, i0, j0));
            points.Add(MakeCorner(cave, a, b, c, i1, j1));
            points.Add(MakeCorner(cave, a, b, c, i2, j2));
            clipped.Clear();
            for (int e = 0; e < 3; e++)
            {
                Corner p = points[e], q = points[(e + 1) % 3];
                if (p.value <= 0f)
                    clipped.Add(p);
                if (p.value <= 0f != q.value <= 0f)
                {
                    float s = p.value / (p.value - q.value);
                    clipped.Add(new Corner { u = p.u + (q.u - p.u) * s, v = p.v + (q.v - p.v) * s });
                }
            }
            for (int k = 2; k < clipped.Count; k++)
            {
                result.Add(CornerId(clipped[0], ia, ib, ic, ids, added, first));
                result.Add(CornerId(clipped[k - 1], ia, ib, ic, ids, added, first));
                result.Add(CornerId(clipped[k], ia, ib, ic, ids, added, first));
            }
        }

        /// <summary>나눈 격자 번호에서 꼭짓점을 만든다.</summary>
        private static Corner MakeCorner(CaveShape cave, Vector3 a, Vector3 b, Vector3 c, int i, int j)
        {
            var corner = new Corner { u = (float)i / Split, v = (float)j / Split };
            corner.value = Value(cave, a, b, c, corner.u, corner.v);
            return corner;
        }

        /// <summary>꼭짓점의 정점 번호. 원래 꼭짓점이면 원래 번호를 쓰고, 아니면 같은 자리끼리 하나를 나눠 쓴다.</summary>
        private static int CornerId(Corner p, int ia, int ib, int ic, Dictionary<(int, int, int, int, int), int> ids,
            List<Mix> added, int first)
        {
            const float Grid = 8192f;
            int u = (int)MathF.Round(p.u * Grid), v = (int)MathF.Round(p.v * Grid), full = (int)Grid;
            if (u == 0 && v == 0) return ia;
            if (u == full) return ib;
            if (v == full) return ic;

            // 변 위의 점은 이웃 삼각형과 같은 번호가 되도록 변의 두 끝(작은 번호 먼저)으로 적는다.
            (int, int, int, int, int) key = default;
            if (v == 0) key = EdgeKey(ia, ib, u, full);
            else if (u == 0) key = EdgeKey(ia, ic, v, full);
            else if (u + v == full) key = EdgeKey(ib, ic, v, full);
            else key = (ia, ib, ic, u, v);

            if (ids.TryGetValue(key, out int id))
                return id;
            id = first + added.Count;
            added.Add(new Mix { a = ia, b = ib, c = ic, wa = 1f - p.u - p.v, wb = p.u, wc = p.v });
            ids[key] = id;
            return id;
        }

        /// <summary>변 위의 점을 방향과 상관없이 같은 값으로 적는다. t는 b 쪽 비율(정수)이다.</summary>
        private static (int, int, int, int, int) EdgeKey(int a, int b, int t, int full)
        {
            return a < b ? (a, b, -1, t, 0) : (b, a, -1, full - t, 0);
        }
    }
}
