using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 다 벤 대나무 포기에 남는 그루터기. 모델의 줄기가 땅에서 나온 자리마다 곧고 짧은 통 하나를 세우고
    /// 윗면은 속이 빈 밝은 단면으로 둔다. 모델 여덟 가지마다 메시 한 장을 만들어 나눠 쓴다.
    /// </summary>
    internal static class BambooStumps
    {
        private const int Sides = 9;
        private const float Buried = 0.1f;
        private const float HoleDepth = 0.05f;

        // 줄기마다 x, z, 반지름(m). Models/bamboo_a~h.obj의 밑면에서 쟀고, Unity가 OBJ의 x를 뒤집으므로 x의 부호를 바꿨다.
        // 대나무 모델을 다시 만들면 함께 고친다.
        private static readonly float[][] Culms =
        {
            new[] { 0.01f, 0.10f, 0.057f,  -0.11f, -0.19f, 0.055f,  0.27f, 0.06f, 0.067f,  -0.32f, 0.13f, 0.054f,  0.12f, -0.37f, 0.052f,  0.24f, 0.36f, 0.060f,  -0.47f, -0.08f, 0.056f }, // a
            new[] { 0.02f, 0.11f, 0.066f,  -0.11f, -0.20f, 0.048f,  0.29f, 0.03f, 0.070f,  -0.35f, 0.13f, 0.051f,  -0.02f, -0.41f, 0.059f,  0.22f, 0.40f, 0.053f,  -0.50f, -0.07f, 0.054f,  0.47f, -0.25f, 0.060f,  -0.15f, 0.56f, 0.057f }, // b
            new[] { 0.00f, 0.11f, 0.061f,  -0.15f, -0.19f, 0.050f,  0.30f, 0.07f, 0.051f,  -0.22f, 0.30f, 0.053f,  0.00f, -0.43f, 0.071f,  0.20f, 0.43f, 0.066f,  -0.51f, -0.11f, 0.052f,  0.52f, -0.17f, 0.062f,  -0.20f, 0.56f, 0.059f,  -0.08f, -0.62f, 0.067f }, // c
            new[] { -0.00f, 0.13f, 0.058f,  -0.19f, -0.21f, 0.051f,  0.36f, -0.06f, 0.059f,  -0.37f, 0.25f, 0.062f,  0.08f, -0.50f, 0.051f,  0.33f, 0.45f, 0.048f,  -0.62f, -0.10f, 0.064f,  0.47f, -0.46f, 0.052f,  -0.37f, 0.61f, 0.067f,  -0.26f, -0.70f, 0.046f,  0.66f, 0.42f, 0.048f,  -0.83f, 0.09f, 0.056f }, // d
            new[] { 0.01f, 0.11f, 0.058f,  -0.16f, -0.18f, 0.057f,  0.31f, -0.02f, 0.057f,  -0.30f, 0.25f, 0.065f,  0.19f, -0.39f, 0.051f,  0.22f, 0.43f, 0.069f,  -0.54f, -0.01f, 0.050f,  0.42f, -0.37f, 0.056f,  -0.23f, 0.57f, 0.054f,  -0.22f, -0.61f, 0.070f,  0.54f, 0.41f, 0.048f }, // e
            new[] { -0.03f, 0.08f, 0.059f,  -0.16f, -0.10f, 0.051f,  0.23f, -0.03f, 0.055f,  -0.21f, 0.20f, 0.054f,  0.00f, -0.33f, 0.069f,  0.15f, 0.33f, 0.070f,  -0.35f, -0.21f, 0.070f,  0.36f, -0.22f, 0.053f }, // f
            new[] { 0.03f, 0.14f, 0.068f,  -0.24f, -0.19f, 0.049f,  0.39f, 0.07f, 0.051f,  -0.46f, 0.17f, 0.066f,  0.08f, -0.54f, 0.049f,  0.41f, 0.44f, 0.066f,  -0.67f, -0.05f, 0.066f,  0.58f, -0.40f, 0.057f,  -0.36f, 0.67f, 0.049f,  -0.49f, -0.65f, 0.062f,  0.74f, 0.39f, 0.059f,  -0.79f, 0.42f, 0.059f,  0.44f, -0.81f, 0.064f }, // g
            new[] { -0.04f, 0.12f, 0.052f,  -0.13f, -0.23f, 0.066f,  0.33f, 0.10f, 0.067f,  -0.37f, 0.21f, 0.066f,  -0.01f, -0.48f, 0.049f,  0.38f, 0.36f, 0.055f,  -0.51f, -0.28f, 0.066f,  0.58f, -0.22f, 0.048f,  -0.13f, 0.65f, 0.063f,  -0.41f, -0.57f, 0.051f,  0.68f, 0.28f, 0.065f,  -0.77f, 0.13f, 0.046f }, // h
        };

        private static readonly Mesh[] meshes = new Mesh[Culms.Length];

        /// <summary>variant번 모델의 그루터기. 서브메시 0은 줄기, 1은 잘린 면이다. 모르는 번호면 null이다.</summary>
        internal static Mesh Get(int variant)
        {
            if (variant < 0 || variant >= Culms.Length)
                return null;
            if (meshes[variant] == null)
                meshes[variant] = Build(variant);
            return meshes[variant];
        }

        private static Mesh Build(int variant)
        {
            var points = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var bark = new List<int>();
            var cut = new List<int>();
            float[] culms = Culms[variant];
            for (int i = 0; i + 2 < culms.Length; i += 3)
            {
                int n = i / 3;
                var at = new Vector3(culms[i], 0f, culms[i + 1]);
                float radius = culms[i + 2];
                // 키와 잘린 기울기는 번호로 정한다. 같은 모델이면 늘 같은 모습이다.
                float height = 0.19f + 0.15f * Mathf.Repeat(n * 0.618f + variant * 0.37f, 1f);
                float turn = n * 2.4f + variant;
                var slope = new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)) * (0.15f + 0.3f * Mathf.Repeat(n * 0.414f, 1f));

                var wall = new Shape { points = points, normals = normals, uvs = uvs, at = at };
                wall.Band(bark, radius * 1.05f, -Buried, Vector2.zero, radius, height, slope, 0f);
                wall.Band(cut, radius, height, slope, radius * 0.7f, height, slope, 1f);
                wall.Band(cut, radius * 0.7f, height, slope, radius * 0.6f, height - HoleDepth, slope, -0.3f);
                wall.Band(cut, radius * 0.6f, height - HoleDepth, slope, 0f, height - HoleDepth, slope, 1f);
            }

            var mesh = new Mesh { name = "BambooStumps" + variant };
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(bark, 0);
            mesh.SetTriangles(cut, 1);
            mesh.RecalculateTangents();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>통 하나를 이루는 띠를 쌓는다.</summary>
        private struct Shape
        {
            public List<Vector3> points, normals;
            public List<Vector2> uvs;
            public Vector3 at;

            /// <summary>아래(또는 바깥) 고리에서 위(또는 안쪽) 고리까지의 띠. up은 법선이 위를 보는 정도이고 음수면 안쪽 벽이다.</summary>
            public void Band(List<int> triangles, float r0, float y0, Vector2 slope0, float r1, float y1, Vector2 slope1, float up)
            {
                int first = points.Count;
                for (int i = 0; i <= Sides; i++)
                {
                    float angle = i * Mathf.PI * 2f / Sides;
                    var side = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    Vector3 normal = up >= 1f ? new Vector3(-slope1.x, 1f, -slope1.y).normalized
                        : up < 0f ? (Vector3.up * -up - side).normalized : side;
                    Add(side, r0, y0, slope0, normal, i);
                    Add(side, r1, y1, slope1, normal, i);
                }
                for (int i = 0; i < Sides; i++)
                {
                    int a = first + i * 2;
                    triangles.AddRange(new[] { a, a + 1, a + 3, a, a + 3, a + 2 });
                }
            }

            private void Add(Vector3 side, float radius, float y, Vector2 slope, Vector3 normal, int step)
            {
                Vector3 offset = side * radius;
                points.Add(at + offset + Vector3.up * (y + offset.x * slope.x + offset.z * slope.y));
                normals.Add(normal);
                uvs.Add(new Vector2(step / (float)Sides, y + radius));
            }
        }
    }
}
