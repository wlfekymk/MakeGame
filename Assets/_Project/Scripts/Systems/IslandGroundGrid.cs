using System.Threading.Tasks;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬 지면의 정점 배치. 가운데 정점 하나와 간격이 같은 고리들로 이뤄지고, 고리마다 칸 수가 다르다.
    /// 바깥 고리의 칸 수에서 안으로 갈수록 절반씩 줄여, 어디서나 삼각형 크기가 비슷하다.
    ///
    /// 정점 순서: 0번 = 가운데, 그다음 고리 1, 2, … 순서. 고리 안에서는 0번이 +X축이고 반시계 방향이다.
    /// 맨 바깥 고리는 반지름 위에 정확히 놓인 등간격 정점이라 SeabedGenerator가 해저 바닥을 이어 붙인다.
    ///
    /// 풀, 하늘 노출처럼 광선 없이 높이가 필요한 곳은 Of로 메시의 배치를 얻고 SampleHeight로 읽는다.
    /// 삼각형 면 위의 값을 그대로 돌려주므로 보이는 지면과 충돌 면에 정확히 붙는다.
    /// </summary>
    public sealed class IslandGroundGrid
    {
        private const float Tau = Mathf.PI * 2f;

        public readonly float radius;
        public readonly int ringCount;
        public readonly int rimSegments;
        public readonly int vertexCount;

        private readonly int[] segments;   // 고리별 칸 수(0번은 안 씀)
        private readonly int[] starts;     // 고리별 첫 정점 번호(0번 = 가운데 정점)

        /// <summary>반지름과 원하는 정점 간격(m)으로 배치를 정한다.</summary>
        public static IslandGroundGrid Create(float radius, float spacing)
        {
            int rings = Mathf.Max(6, Mathf.RoundToInt(radius / spacing));
            // 바깥 칸 수는 8의 배수에 2를 여러 번 곱한 값이라야 안쪽에서 계속 반으로 줄일 수 있다.
            float wanted = Tau * radius / (spacing * 1.12f);
            int rim = 8;
            while (rim * 2 <= wanted) rim *= 2;
            if (rim * 1.5f <= wanted) rim = rim * 3 / 2;
            else if (rim * 1.25f <= wanted) rim = rim * 5 / 4;
            return new IslandGroundGrid(radius, rings, rim);
        }

        /// <summary>고리 수와 바깥 칸 수에서 나머지를 계산한다. 같은 입력이면 늘 같은 배치다.</summary>
        private IslandGroundGrid(float radius, int ringCount, int rimSegments)
        {
            this.radius = radius;
            this.ringCount = ringCount;
            this.rimSegments = rimSegments;
            segments = new int[ringCount + 1];
            starts = new int[ringCount + 1];

            float spacing = radius / ringCount;
            float widest = Mathf.Max(1.3f * spacing, Tau * radius / rimSegments * 1.02f);
            int count = rimSegments;
            for (int ring = ringCount; ring >= 1; ring--)
            {
                segments[ring] = count;
                float next = (ring - 1) * spacing;
                if (count % 2 == 0 && count > 6 && Tau * next / (count / 2) <= widest)
                    count /= 2;
            }

            int index = 1;
            segments[0] = 1;
            for (int ring = 1; ring <= ringCount; ring++)
            {
                starts[ring] = index;
                index += segments[ring];
            }
            vertexCount = index;
        }

        /// <summary>섬 번호별 지면 메시와 그 배치.</summary>
        private struct Entry
        {
            public Mesh mesh;
            public IslandGroundGrid grid;
        }

        private static readonly System.Collections.Generic.Dictionary<int, Entry> byIsland =
            new System.Collections.Generic.Dictionary<int, Entry>();

        /// <summary>플레이를 다시 시작할 때 지난 기록을 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetEntries()
        {
            byIsland.Clear();
        }

        /// <summary>
        /// 이 메시가 이 배치로 만들어졌다고 적어 둔다. 월드를 다시 만들어 같은 번호의 섬이 새로 생기면
        /// 쓰지 않게 된 옛 메시를 지운다.
        /// </summary>
        public void Attach(int islandId, Mesh mesh)
        {
            if (byIsland.TryGetValue(islandId, out Entry old) && old.mesh != null && old.mesh != mesh)
                Object.Destroy(old.mesh);
            byIsland[islandId] = new Entry { mesh = mesh, grid = this };
        }

        /// <summary>메시의 정점 배치. 이 클래스가 만든 메시가 아니면 null이다.</summary>
        public static IslandGroundGrid Of(Mesh mesh)
        {
            if (mesh == null)
                return null;
            foreach (var pair in byIsland)
            {
                if (pair.Value.mesh == mesh)
                    return pair.Value.grid;
            }
            return null;
        }

        private readonly System.Collections.Generic.List<Vector3> holes = new System.Collections.Generic.List<Vector3>();

        /// <summary>지면이 뚫린 원(섬 로컬 x, z, 반지름). 이 안의 높이를 물으면 메시 밖이라고 답해 풀이 나지 않는다.</summary>
        public void AddHole(float x, float z, float holeRadius)
        {
            holes.Add(new Vector3(x, holeRadius, z));
        }

        /// <summary>뚫린 원 안인가.</summary>
        private bool InHole(float x, float z)
        {
            for (int i = 0; i < holes.Count; i++)
            {
                float dx = x - holes[i].x, dz = z - holes[i].z;
                if (dx * dx + dz * dz < holes[i].y * holes[i].y)
                    return true;
            }
            return false;
        }

        /// <summary>모든 정점의 자리와 높이를 계산한다. 고리마다 독립이라 여러 스레드로 나눈다.</summary>
        public Vector3[] BuildVertices(IslandTerrainShape shape)
        {
            var vertices = new Vector3[vertexCount];
            vertices[0] = new Vector3(0f, shape.Height(0f, 0f), 0f);
            Parallel.For(1, ringCount + 1, ring =>
            {
                float r = radius * ring / ringCount;
                int count = segments[ring];
                int start = starts[ring];
                for (int s = 0; s < count; s++)
                {
                    float angle = (float)s / count * Tau;
                    float x = Mathf.Cos(angle) * r;
                    float z = Mathf.Sin(angle) * r;
                    vertices[start + s] = new Vector3(x, shape.Height(x, z), z);
                }
            });
            return vertices;
        }

        /// <summary>
        /// 위를 향하는 삼각형 목록. 칸 수가 두 배로 늘어나는 고리 사이는 안쪽 한 칸에 세 장을 써서 틈 없이 잇는다.
        /// 감는 방향을 뒤집으면 지면이 위에서 보이지 않고 콜라이더도 뚫린다.
        /// </summary>
        public int[] BuildTriangles()
        {
            int total = segments[1];
            for (int ring = 1; ring < ringCount; ring++)
                total += segments[ring] + segments[ring + 1];

            var triangles = new int[total * 3];
            int t = 0;
            for (int s = 0; s < segments[1]; s++)
            {
                triangles[t++] = 0;
                triangles[t++] = Index(1, s + 1);
                triangles[t++] = Index(1, s);
            }

            for (int ring = 1; ring < ringCount; ring++)
            {
                bool split = segments[ring + 1] != segments[ring];
                for (int s = 0; s < segments[ring]; s++)
                {
                    int a = Index(ring, s), b = Index(ring, s + 1);
                    if (split)
                    {
                        int c0 = Index(ring + 1, s * 2), c1 = Index(ring + 1, s * 2 + 1), c2 = Index(ring + 1, s * 2 + 2);
                        triangles[t++] = a; triangles[t++] = c1; triangles[t++] = c0;
                        triangles[t++] = a; triangles[t++] = b; triangles[t++] = c1;
                        triangles[t++] = b; triangles[t++] = c2; triangles[t++] = c1;
                    }
                    else
                    {
                        int c = Index(ring + 1, s), d = Index(ring + 1, s + 1);
                        triangles[t++] = a; triangles[t++] = b; triangles[t++] = d;
                        triangles[t++] = a; triangles[t++] = d; triangles[t++] = c;
                    }
                }
            }
            return triangles;
        }

        /// <summary>고리와 칸 번호를 정점 번호로 바꾼다. 칸 번호는 한 바퀴를 넘으면 처음으로 돈다.</summary>
        private int Index(int ring, int segment)
        {
            return ring <= 0 ? 0 : starts[ring] + segment % segments[ring];
        }

        /// <summary>(x, z)의 지면 높이. 메시 밖이면 outside를 돌려준다.</summary>
        public float SampleHeight(Vector3[] vertices, float x, float z, float outside)
        {
            if (!Locate(x, z, out int i0, out int i1, out int i2, out Vector3 w, vertices))
                return outside;
            return vertices[i0].y * w.x + vertices[i1].y * w.y + vertices[i2].y * w.z;
        }

        /// <summary>(x, z)를 덮는 삼각형의 세 정점과 무게중심 좌표를 찾는다. 메시 밖이면 false.</summary>
        public bool Locate(float x, float z, out int i0, out int i1, out int i2, out Vector3 weight, Vector3[] vertices)
        {
            i0 = i1 = i2 = 0;
            weight = Vector3.zero;
            if (InHole(x, z))
                return false;
            float r = Mathf.Sqrt(x * x + z * z);
            float angle = Mathf.Atan2(z, x);
            if (angle < 0f)
                angle += Tau;

            // 고리는 실제로는 다각형이라 현이 원보다 안쪽이다. 한 칸 어긋날 수 있어 안팎 고리도 살핀다.
            int guess = Mathf.Min(ringCount - 1, (int)(r / radius * ringCount));
            for (int k = 0; k < 3; k++)
            {
                int ring = k == 0 ? guess : k == 1 ? guess + 1 : guess - 1;
                if (ring >= 0 && ring < ringCount && LocateInRing(ring, angle, x, z, vertices, ref i0, ref i1, ref i2, ref weight))
                    return true;
            }
            return false;
        }

        /// <summary>고리 ring과 그 바깥 고리 사이에서 점을 덮는 삼각형을 찾는다.</summary>
        private bool LocateInRing(int ring, float angle, float x, float z, Vector3[] vertices,
            ref int i0, ref int i1, ref int i2, ref Vector3 weight)
        {
            if (ring == 0)
            {
                int spoke = (int)(angle / Tau * segments[1]);
                return Inside(0, Index(1, spoke + 1), Index(1, spoke), x, z, vertices, ref i0, ref i1, ref i2, ref weight);
            }

            int s = (int)(angle / Tau * segments[ring]) % segments[ring];
            int a = Index(ring, s), b = Index(ring, s + 1);
            if (segments[ring + 1] != segments[ring])
            {
                int c0 = Index(ring + 1, s * 2), c1 = Index(ring + 1, s * 2 + 1), c2 = Index(ring + 1, s * 2 + 2);
                return Inside(a, b, c1, x, z, vertices, ref i0, ref i1, ref i2, ref weight)
                    || Inside(a, c1, c0, x, z, vertices, ref i0, ref i1, ref i2, ref weight)
                    || Inside(b, c2, c1, x, z, vertices, ref i0, ref i1, ref i2, ref weight);
            }

            int c = Index(ring + 1, s), d = Index(ring + 1, s + 1);
            return Inside(a, b, d, x, z, vertices, ref i0, ref i1, ref i2, ref weight)
                || Inside(a, d, c, x, z, vertices, ref i0, ref i1, ref i2, ref weight);
        }

        /// <summary>점이 삼각형 안(경계 포함)이면 정점과 무게중심 좌표를 채운다.</summary>
        private static bool Inside(int a, int b, int c, float x, float z, Vector3[] vertices,
            ref int i0, ref int i1, ref int i2, ref Vector3 weight)
        {
            Vector3 p = vertices[a], q = vertices[b], s = vertices[c];
            float d = (q.z - s.z) * (p.x - s.x) + (s.x - q.x) * (p.z - s.z);
            if (Mathf.Abs(d) < 1e-9f)
                return false;
            float u = ((q.z - s.z) * (x - s.x) + (s.x - q.x) * (z - s.z)) / d;
            float v = ((s.z - p.z) * (x - s.x) + (p.x - s.x) * (z - s.z)) / d;
            float w = 1f - u - v;
            const float Slack = -1e-3f;
            if (u < Slack || v < Slack || w < Slack)
                return false;
            i0 = a; i1 = b; i2 = c;
            weight = new Vector3(u, v, w);
            return true;
        }
    }
}
