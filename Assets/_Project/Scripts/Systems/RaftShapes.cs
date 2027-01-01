using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 뗏목에 쓰는 통나무·밧줄·돛 메시. 매끈한 원기둥 대신 굵기가 조금씩 다르고 살짝 휜 모양을 만든다.
    /// 같은 크기와 씨앗이면 같은 메시를 돌려주므로, 뗏목을 다시 만들어도 메시가 쌓이지 않는다.
    /// UV는 미터 기준이라 긴 통나무에서도 결이 늘어나지 않는다.
    /// </summary>
    public static class RaftShapes
    {
        private const int Sides = 14;
        private static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        /// <summary>만든 메시를 모두 버린다. RaftStructure.ResetStatics가 부른다.</summary>
        public static void Clear()
        {
            cache.Clear();
        }

        /// <summary>+Z로 누운 통나무(원점 = 가운데). 서브메시 0은 껍질, 1은 잘린 양 끝이다.</summary>
        public static Mesh Log(float length, float radius, int seed)
        {
            length = Mathf.Round(length * 20f) / 20f;
            seed &= 7;
            string key = "log" + Mathf.RoundToInt(length * 20f) + "_" + Mathf.RoundToInt(radius * 1000f) + "_" + seed;
            if (cache.TryGetValue(key, out Mesh known) && known != null)
                return known;

            int rings = Mathf.Max(2, Mathf.CeilToInt(length / 0.4f)) + 1;
            float wraps = Mathf.Max(1f, Mathf.Round(2f * Mathf.PI * radius / 0.8f));
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var bark = new List<int>();
            var ends = new List<int>();

            for (int r = 0; r < rings; r++)
            {
                float t = r / (float)(rings - 1);
                Vector3 middle = LogCenter(t, length, radius, seed);
                for (int s = 0; s <= Sides; s++)
                {
                    vertices.Add(middle + LogRim(t, s, radius, seed));
                    uvs.Add(new Vector2(s / (float)Sides * wraps, t * length / 1.2f + seed * 0.13f));
                }
            }

            int row = Sides + 1;
            for (int r = 0; r < rings - 1; r++)
            {
                for (int s = 0; s < Sides; s++)
                {
                    int a = r * row + s;
                    bark.Add(a); bark.Add(a + 1); bark.Add(a + row);
                    bark.Add(a + 1); bark.Add(a + row + 1); bark.Add(a + row);
                }
            }

            for (int end = 0; end < 2; end++)
            {
                Vector3 middle = LogCenter(end, length, radius, seed);
                int hub = vertices.Count;
                vertices.Add(middle);
                uvs.Add(new Vector2(0.5f, 0.5f));
                for (int s = 0; s <= Sides; s++)
                {
                    Vector3 rim = LogRim(end, s, radius, seed);
                    vertices.Add(middle + rim);
                    uvs.Add(new Vector2(0.5f + rim.x, 0.5f + rim.y));
                }
                for (int s = 1; s <= Sides; s++)
                {
                    ends.Add(hub);
                    ends.Add(end == 0 ? hub + s + 1 : hub + s);
                    ends.Add(end == 0 ? hub + s : hub + s + 1);
                }
            }

            Mesh mesh = Finish(key, vertices, uvs, bark, ends);
            SealSeam(mesh, rings, row);
            return mesh;
        }

        private static Vector3 LogCenter(float t, float length, float radius, int seed)
        {
            float bend = Mathf.Min(0.12f * radius, length * 0.01f);
            return new Vector3(Mathf.Sin(t * 3.1f + seed) * bend, Mathf.Sin(t * 4.3f + seed * 1.7f) * bend * 0.6f,
                (t - 0.5f) * length);
        }

        private static Vector3 LogRim(float t, int side, float radius, int seed)
        {
            float angle = (side % Sides) * 2f * Mathf.PI / Sides;
            float r = radius * (1f - 0.1f * t
                + 0.035f * Mathf.Sin(angle * 2f + seed * 1.3f + t * 2f)
                + 0.03f * Mathf.Sin(angle * 3f - t * 9f + seed)
                + 0.025f * Mathf.Sin(t * 17f + seed * 2.1f));
            return new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, 0f);
        }

        /// <summary>통나무를 감은 밧줄 세 가닥(축 = Z, 원점 = 가운데). rope 그림의 세 줄과 가닥이 맞는다.</summary>
        public static Mesh Coil(float radius, float width)
        {
            string key = "coil" + Mathf.RoundToInt(radius * 1000f) + "_" + Mathf.RoundToInt(width * 1000f);
            if (cache.TryGetValue(key, out Mesh known) && known != null)
                return known;

            const int Strands = 3;
            const int PerStrand = 4;
            const int Across = Strands * PerStrand + 1;
            const int Around = 20;
            float strand = width / Strands * 0.5f;
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            float wraps = Mathf.Max(1f, Mathf.Round(2f * Mathf.PI * radius / (width * 1.1f)));

            for (int i = 0; i < Across; i++)
            {
                float t = i / (float)(Across - 1);
                float bump = Mathf.Abs(Mathf.Sin(t * Mathf.PI * Strands)) * strand * 1.6f;
                for (int s = 0; s <= Around; s++)
                {
                    float angle = (s % Around) * 2f * Mathf.PI / Around;
                    float r = radius + bump;
                    vertices.Add(new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, (t - 0.5f) * width));
                    uvs.Add(new Vector2(s / (float)Around * wraps, t));
                }
            }

            for (int i = 0; i < Across - 1; i++)
            {
                for (int s = 0; s < Around; s++)
                {
                    int a = i * (Around + 1) + s;
                    int b = a + Around + 1;
                    triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                    triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
                }
            }

            Mesh mesh = Finish(key, vertices, uvs, triangles, null);
            SealSeam(mesh, Across, Around + 1);
            return mesh;
        }

        /// <summary>
        /// 위아래 활대 사이에 걸린 천(원점 = 위쪽 가운데, 아래로 height). +Z로 1m 부푼 모양이라
        /// z 배율이 곧 부푼 깊이(m)다. 앞뒤가 모두 보여야 해서 얇게 띄운 두 겹이다.
        /// </summary>
        public static Mesh Cloth(float width, float height)
        {
            string key = "cloth" + Mathf.RoundToInt(width * 100f) + "_" + Mathf.RoundToInt(height * 100f);
            if (cache.TryGetValue(key, out Mesh known) && known != null)
                return known;

            const int Columns = 14;
            const int Rows = 12;
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();

            for (int layer = 0; layer < 2; layer++)
            {
                int start = vertices.Count;
                for (int y = 0; y <= Rows; y++)
                {
                    float v = y / (float)Rows;
                    for (int x = 0; x <= Columns; x++)
                    {
                        float u = x / (float)Columns;
                        float hang = Mathf.Sin(v * Mathf.PI);
                        float belly = hang * (0.35f + 0.65f * Mathf.Sin(u * Mathf.PI));
                        float fold = 0.05f * Mathf.Sin(u * 21f) * (1f - v);
                        float pinch = 1f - 0.07f * hang;       // 양옆이 바람에 안쪽으로 당겨진다
                        vertices.Add(new Vector3((u - 0.5f) * width * pinch, -v * height,
                            belly + fold + (layer == 0 ? 0.02f : 0f)));
                        uvs.Add(new Vector2(u * width, v * height));
                    }
                }

                for (int y = 0; y < Rows; y++)
                {
                    for (int x = 0; x < Columns; x++)
                    {
                        int a = start + y * (Columns + 1) + x;
                        int b = a + Columns + 1;
                        // 0번 겹은 +Z를, 1번 겹은 -Z를 본다
                        if (layer == 0)
                        {
                            triangles.Add(a); triangles.Add(b); triangles.Add(a + 1);
                            triangles.Add(a + 1); triangles.Add(b); triangles.Add(b + 1);
                        }
                        else
                        {
                            triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                            triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
                        }
                    }
                }
            }

            return Finish(key, vertices, uvs, triangles, null);
        }

        private static Mesh Finish(string key, List<Vector3> vertices, List<Vector2> uvs, List<int> first, List<int> second)
        {
            var mesh = new Mesh { name = "Raft_" + key };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = second != null ? 2 : 1;
            mesh.SetTriangles(first, 0);
            if (second != null)
                mesh.SetTriangles(second, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            cache[key] = mesh;
            return mesh;
        }

        /// <summary>둘레의 첫 줄과 마지막 줄은 같은 자리다. 법선을 평균 내지 않으면 세로로 이음매가 보인다.</summary>
        private static void SealSeam(Mesh mesh, int rings, int row)
        {
            Vector3[] normals = mesh.normals;
            for (int r = 0; r < rings; r++)
            {
                int a = r * row;
                int b = a + row - 1;
                normals[a] = normals[b] = (normals[a] + normals[b]).normalized;
            }
            mesh.normals = normals;
        }
    }
}
