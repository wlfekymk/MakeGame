using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 달빛버섯의 모양. 낮에는 갓을 오므린 버섯 세 송이, 밤에는 둥근 갓을 펼치고 은은히 빛나는 세 송이다.
    /// 갓, 주름, 대가 그림 한 장과 머티리얼 하나를 나눠 쓰고, 메시는 모든 섬이 함께 쓴다.
    /// 좌표는 미터이고 원점은 무리 한가운데의 땅이다.
    /// </summary>
    public static class MoonMushroomModel
    {
        /// <summary>한 무리의 송이 수.</summary>
        public const int StalkCount = 3;

        private const int Sides = 28;
        private const int TextureSize = 256;

        // 송이마다 밑동 자리(x, z), 대 높이, 갓 반지름, 갓이 기운 방향(도)과 각도(도).
        // 기울기가 서로 달라 어느 쪽에서 보아도 한 송이는 갓 아래 주름이 보인다.
        private static readonly float[,] Stalks =
        {
            {  0.00f,  0.00f, 0.230f, 0.125f,  70f, 13f },
            {  0.15f,  0.06f, 0.135f, 0.080f,  10f, 24f },
            { -0.11f,  0.11f, 0.095f, 0.062f, 200f, 26f },
        };

        private static readonly Mesh[] openMeshes = new Mesh[StalkCount];
        private static Mesh closedMesh;
        private static Material glowMaterial;
        private static Material dullMaterial;

        /// <summary>갓을 펼친 한 송이(0이 가장 크다).</summary>
        public static Mesh Open(int stalk)
        {
            if (openMeshes[stalk] == null)
            {
                var lathe = new Lathe();
                AddStalk(lathe, stalk, true);
                openMeshes[stalk] = lathe.Finish("Res_MoonMushroomOpen" + stalk);
            }
            return openMeshes[stalk];
        }

        /// <summary>갓을 오므린 세 송이를 합친 것.</summary>
        public static Mesh Closed()
        {
            if (closedMesh == null)
            {
                var lathe = new Lathe();
                for (int i = 0; i < StalkCount; i++)
                    AddStalk(lathe, i, false);
                closedMesh = lathe.Finish("Res_MoonMushroomClosed");
            }
            return closedMesh;
        }

        /// <summary>펼친 갓의 머티리얼. 가장자리와 주름이 밝고 꼭대기는 어두워 둥근 모양이 살아난다.</summary>
        public static Material GlowMaterial()
        {
            if (glowMaterial == null)
            {
                glowMaterial = ResourceNode.CreateGlowMaterial(Color.white, 1f);
                ApplyTexture(glowMaterial);
                if (glowMaterial.HasProperty("_EmissionMap"))
                    glowMaterial.SetTexture("_EmissionMap", Paint("MoonMushroomGlow", GlowAt));
            }
            return glowMaterial;
        }

        /// <summary>오므린 버섯의 머티리얼. 빛나지 않는다.</summary>
        public static Material DullMaterial()
        {
            if (dullMaterial == null)
            {
                dullMaterial = StructureVisualBuilder.CreateColorMaterial(Color.white);
                dullMaterial.enableInstancing = true;
                ApplyTexture(dullMaterial);
            }
            return dullMaterial;
        }

        private static Texture2D skin;

        private static void ApplyTexture(Material material)
        {
            if (skin == null)
                skin = Paint("MoonMushroomSkin", SkinAt);
            material.mainTexture = skin;
            material.mainTextureScale = Vector2.one;
        }

        private static void AddStalk(Lathe lathe, int stalk, bool open)
        {
            float height = Stalks[stalk, 2] * (open ? 1f : 0.82f);
            float radius = Stalks[stalk, 3];
            float heading = Stalks[stalk, 4] * Mathf.Deg2Rad;
            float tilt = Stalks[stalk, 5] * (open ? 1f : 0.45f) * Mathf.Deg2Rad;
            var side = new Vector3(Mathf.Cos(heading), 0f, Mathf.Sin(heading));
            Vector3 up = Vector3.up * Mathf.Cos(tilt) + side * Mathf.Sin(tilt);
            var foot = new Vector3(Stalks[stalk, 0], 0f, Stalks[stalk, 1]);
            Vector3 top = foot + Vector3.up * height + side * (height * 0.16f);

            // 대: 밑동이 통통하고 위로 갈수록 가늘며, 갓이 기운 쪽으로 살짝 휜다.
            float thick = radius * 0.17f + 0.004f;
            for (int i = 0; i <= 6; i++)
            {
                float t = i / 6f;
                Vector3 center = foot + Vector3.up * Mathf.Lerp(-0.015f, height, t) + side * (height * 0.16f * t * t);
                float bulge = thick * (1f + 0.75f * Mathf.Pow(1f - t, 3f));
                lathe.Ring(center, Vector3.up, bulge, 0f, Mathf.Lerp(0.77f, 0.98f, t), Vector3.up * 0.05f, 1f, i == 0);
            }

            // 갓 겉면: 펼치면 둥근 종 모양, 오므리면 대를 감싼 달걀 모양이다.
            float capRadius = open ? radius : radius * 0.50f;
            float capHeight = open ? radius * 0.92f : radius * 1.25f;
            float drop = open ? radius * 0.18f : radius * 0.55f;
            // 대 끝을 갓 속까지 이어 주름 가운데가 뚫려 보이지 않게 한다.
            lathe.Ring(top + up * (capHeight * 0.45f), up, thick, 0f, 0.985f, Vector3.zero, 1f, false);

            const int Rows = 10;
            for (int i = 0; i <= Rows; i++)
            {
                float t = i / (float)Rows;
                float angle = t * Mathf.PI * (open ? 0.53f : 0.66f);
                float r = Mathf.Max(0.0005f, capRadius * Mathf.Sin(angle));
                float y = capHeight * Mathf.Cos(angle) - (open ? 0f : drop * 0.2f);
                Vector3 slope = up * (Mathf.Cos(angle) * capRadius / capHeight);
                lathe.Ring(top + up * y, up, r, open ? 0.035f * t * t : 0f, Mathf.Lerp(0.02f, 0.47f, t),
                    slope, Mathf.Max(0.02f, Mathf.Sin(angle)), i == 0);
            }

            // 갓 아래 주름: 가장자리에서 대 쪽으로 오목하게 올라간다.
            float lipAngle = Mathf.PI * (open ? 0.53f : 0.66f);
            float lipRadius = capRadius * Mathf.Sin(lipAngle);
            float lipY = capHeight * Mathf.Cos(lipAngle) - (open ? 0f : drop * 0.2f);
            for (int i = 0; i <= 4; i++)
            {
                float t = i / 4f;
                float r = Mathf.Lerp(lipRadius, thick * 0.8f, t);
                float y = lipY + capHeight * (open ? 0.34f : 0.15f) * Mathf.Sin(t * Mathf.PI * 0.5f);
                lathe.Ring(top + up * y, up, r, open ? 0.035f * (1f - t) : 0f, Mathf.Lerp(0.53f, 0.72f, t),
                    -up, -0.45f, i == 0);
            }
        }

        // ── 그림 ──────────────────────────────────────────────────────────────
        // 세로로 0~0.5는 갓(꼭대기에서 가장자리로), 0.5~0.75는 주름, 0.75~1은 대다. 가로는 둘레 한 바퀴다.

        /// <summary>갓 위로 비치는 주름 줄. 1이 줄 한가운데다.</summary>
        private static float Stripe(float u, int count)
        {
            return Mathf.Pow(0.5f + 0.5f * Mathf.Cos(u * count * Mathf.PI * 2f), 2f);
        }

        /// <summary>갓의 둥근 점무늬. 1이 점 안이다.</summary>
        private static float Spot(float u, float t)
        {
            float best = 0f;
            for (int i = 0; i < 9; i++)
            {
                float spotU = (i * 0.382f) % 1f;
                float spotT = 0.24f + 0.13f * (i % 4);
                float du = Mathf.Abs(u - spotU);
                du = Mathf.Min(du, 1f - du) * Mathf.PI * 2f * Mathf.Sin(spotT * Mathf.PI * 0.5f);
                float dt = (t - spotT) * 1.5f;
                float size = 0.13f + 0.03f * (i % 3);
                best = Mathf.Max(best, Mathf.Clamp01((size - Mathf.Sqrt(du * du + dt * dt)) * 18f));
            }
            return best;
        }

        private static Color SkinAt(float u, float v)
        {
            if (v < 0.5f)
            {
                float t = Mathf.Clamp01((v - 0.02f) / 0.45f);
                Color cap = Color.Lerp(new Color(0.34f, 0.42f, 0.56f), new Color(0.66f, 0.76f, 0.82f), t * t);
                cap = Color.Lerp(cap, new Color(0.30f, 0.38f, 0.50f), Stripe(u, 24) * Mathf.Clamp01(t * 2f - 0.8f) * 0.7f);
                return Color.Lerp(cap, new Color(0.93f, 0.93f, 0.88f), Spot(u, t));
            }

            if (v < 0.75f)
                return Color.Lerp(new Color(0.88f, 0.90f, 0.86f), new Color(0.42f, 0.50f, 0.56f), Stripe(u, 32));

            return Color.Lerp(new Color(0.72f, 0.66f, 0.55f), new Color(0.93f, 0.90f, 0.82f),
                Mathf.Clamp01((v - 0.77f) * 6f)) * (1f - 0.12f * Stripe(u, 9));
        }

        private static Color GlowAt(float u, float v)
        {
            var teal = new Color(0.34f, 0.80f, 0.74f);
            if (v < 0.5f)
            {
                float t = Mathf.Clamp01((v - 0.02f) / 0.45f);
                float body = Mathf.Lerp(0.34f, 0.80f, t * t) * (1f - 0.42f * Stripe(u, 24) * Mathf.Clamp01(t * 2f - 0.8f));
                return teal * Mathf.Max(body, 0.95f * Spot(u, t));
            }

            if (v < 0.75f)
                return teal * (1f - 0.55f * Stripe(u, 32));

            return teal * Mathf.Lerp(0.12f, 0.55f, Mathf.Clamp01((v - 0.77f) / 0.21f));
        }

        private static Texture2D Paint(string name, System.Func<float, float, Color> at)
        {
            var pixels = new Color[TextureSize * TextureSize];
            for (int y = 0; y < TextureSize; y++)
            {
                for (int x = 0; x < TextureSize; x++)
                {
                    Color color = at((x + 0.5f) / TextureSize, (y + 0.5f) / TextureSize);
                    color.a = 1f;
                    pixels[y * TextureSize + x] = color;
                }
            }

            var texture = new Texture2D(TextureSize, TextureSize, TextureFormat.RGBA32, true);
            texture.name = name;
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.anisoLevel = 4;
            texture.SetPixels(pixels);
            texture.Apply(true, true);
            return texture;
        }

        /// <summary>고리를 차례로 이어 둥근 면을 만든다. 법선을 직접 주어 이음매가 보이지 않는다.</summary>
        private sealed class Lathe
        {
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<int> triangles = new List<int>();

            /// <summary>
            /// 고리 하나를 더하고 앞 고리와 잇는다(start면 잇지 않는다). 법선은 바깥 방향 × outward + axial이고,
            /// scallop은 가장자리가 물결치는 정도다.
            /// </summary>
            public void Ring(Vector3 center, Vector3 axis, float radius, float scallop, float v,
                Vector3 axial, float outward, bool start)
            {
                Vector3 right = Vector3.Cross(axis, Vector3.forward).normalized;
                Vector3 forward = Vector3.Cross(right, axis);
                int first = vertices.Count;
                for (int s = 0; s <= Sides; s++)
                {
                    float angle = (float)s / Sides * Mathf.PI * 2f;
                    Vector3 direction = right * Mathf.Cos(angle) + forward * Mathf.Sin(angle);
                    vertices.Add(center + direction * (radius * (1f + scallop * Mathf.Cos(angle * 7f))));
                    normals.Add((direction * outward + axial).normalized);
                    uvs.Add(new Vector2((float)s / Sides, v));
                }

                if (start)
                    return;

                int previous = first - (Sides + 1);
                for (int s = 0; s < Sides; s++)
                {
                    AddTriangle(previous + s, first + s, first + s + 1);
                    AddTriangle(previous + s, first + s + 1, previous + s + 1);
                }
            }

            private void AddTriangle(int a, int b, int c)
            {
                Vector3 face = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                bool flip = Vector3.Dot(face, normals[a] + normals[b] + normals[c]) < 0f;
                triangles.Add(a);
                triangles.Add(flip ? c : b);
                triangles.Add(flip ? b : c);
            }

            public Mesh Finish(string name)
            {
                var mesh = new Mesh();
                mesh.name = name;
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }
        }
    }
}
