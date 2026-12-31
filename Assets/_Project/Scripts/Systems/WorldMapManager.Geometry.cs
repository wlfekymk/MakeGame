using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// WorldMapManager의 지오메트리 팩토리 파트 (0.2.34 감사 분리, 순수 이동).
    /// 바다 평면 메시, 절차적 섬 지형/해안선 띠 메시, 해안선 그라데이션 텍스처·머티리얼 생성을 담당한다.
    /// 공유 필드(oceanSize, seaLevel, terrainMaxHeight, shorelineBand* 등)는 본체(WorldMapManager.cs)에 있다.
    /// </summary>
    public partial class WorldMapManager
    {
        /// <summary>모든 섬이 공유하는 해안선 띠 머티리얼(색/텍스처가 같으므로 하나면 충분하다).</summary>
        private Material shorelineBandMaterial;

        /// <summary>방사형 바다 메시 캐시. 월드를 다시 만들어도 모양이 같으므로 한 번만 만든다.</summary>
        private Mesh oceanRadialMesh;

        /// <summary>방사형 격자의 방위 분할 수. 200m 밖에서 한 칸이 약 4m라 최단 파장(21m)을 표현한다.</summary>
        private const int OceanRadialSegments = 320;

        /// <summary>
        /// [파도 v6] 중심이 촘촘하고 바깥이 성긴 원형 바다 메시를 만든다(y = 0). 고리 간격은 방위 칸
        /// 폭과 같게 키워 삼각형이 정사각에 가깝고, 파도 변위가 꺼지는 420m 밖에서는 빠르게 넓힌다.
        /// 중심은 원점에 있지 않고 살짝 비껴 두어 카메라 바로 아래에 정점이 놓이지 않는다
        /// (CreateOcean의 흰 세로선 주석과 같은 이유).
        /// </summary>
        private Mesh GetOceanRadialMesh(float outerRadius)
        {
            if (oceanRadialMesh != null)
                return oceanRadialMesh;

            var radii = new System.Collections.Generic.List<float>();
            float r = 0.6f;
            while (r < outerRadius)
            {
                radii.Add(r);
                float step = Mathf.Max(0.6f, r * 2f * Mathf.PI / OceanRadialSegments);
                r += r < 450f ? step : r * 0.25f;
            }
            radii.Add(outerRadius);

            int rings = radii.Count;
            var vertices = new Vector3[rings * OceanRadialSegments + 1];
            var normals = new Vector3[vertices.Length];
            var triangles = new int[((rings - 1) * 2 + 1) * OceanRadialSegments * 3];

            var center = new Vector3(0.13f, 0f, 0.07f);
            vertices[0] = center;
            for (int i = 0; i < rings; i++)
            {
                for (int s = 0; s < OceanRadialSegments; s++)
                {
                    // 고리마다 반 칸씩 어긋내 방사 방향으로 이어지는 긴 모서리를 없앤다.
                    float a = (s + (i & 1) * 0.5f) * 2f * Mathf.PI / OceanRadialSegments;
                    vertices[1 + i * OceanRadialSegments + s] =
                        center + new Vector3(Mathf.Cos(a) * radii[i], 0f, Mathf.Sin(a) * radii[i]);
                }
            }
            for (int i = 0; i < normals.Length; i++)
                normals[i] = Vector3.up;

            // 감김: 위에서 볼 때 시계 방향이 앞면이다(각도는 반시계로 증가하므로 다음 칸이 먼저 온다).
            int t = 0;
            for (int s = 0; s < OceanRadialSegments; s++)
            {
                int next = (s + 1) % OceanRadialSegments;
                triangles[t++] = 0;
                triangles[t++] = 1 + next;
                triangles[t++] = 1 + s;
            }
            for (int i = 0; i < rings - 1; i++)
            {
                int inner = 1 + i * OceanRadialSegments;
                int outer = inner + OceanRadialSegments;
                bool odd = (i & 1) == 1;
                for (int s = 0; s < OceanRadialSegments; s++)
                {
                    int next = (s + 1) % OceanRadialSegments;
                    int a = inner + s, b = inner + next, c = outer + s, d = outer + next;
                    if (!odd)
                    {
                        // 바깥 고리가 반 칸 앞서 있다: 대각선 b-c
                        triangles[t++] = a; triangles[t++] = b; triangles[t++] = c;
                        triangles[t++] = b; triangles[t++] = d; triangles[t++] = c;
                    }
                    else
                    {
                        // 안쪽 고리가 반 칸 앞서 있다: 대각선 a-d
                        triangles[t++] = a; triangles[t++] = d; triangles[t++] = c;
                        triangles[t++] = a; triangles[t++] = b; triangles[t++] = d;
                    }
                }
            }

            oceanRadialMesh = new Mesh
            {
                name = "OceanRadialMesh",
                indexFormat = UnityEngine.Rendering.IndexFormat.UInt32,
                vertices = vertices,
                normals = normals,
                triangles = triangles,
                // 정점은 셰이더가 올린다. 폭풍 마루(성분합 1.45m)를 넉넉히 덮는 높이를 준다.
                bounds = new Bounds(Vector3.zero, new Vector3(outerRadius * 2f + 2f, 12f, outerRadius * 2f + 2f)),
            };
            return oceanRadialMesh;
        }

        /// <summary>
        /// 한 변이 size인 수평 격자 평면 메시를 만든다(y = 0, 위를 향한 법선).
        ///
        /// UV는 내장 Plane과 동일하게 평면 전체에 0~1로 정규화한다 - CreateOceanMaterial의
        /// mainTextureScale(oceanSize/10)과 Update의 스크롤 오프셋 의미가 한 글자도 바뀌지 않게 하기
        /// 위해서다("1타일 = 월드 10미터"라는 인스펙터 툴팁이 계속 사실이어야 한다).
        ///
        /// 격자 위상: 정점이 x = -size/2 + (i + 0.37)·cell, z = -size/2 + (j + 0.23)·cell 에 놓인다.
        /// x/z에 서로 다른 비율을 쓰는 것이 핵심이다 - 같은 비율이면 칸의 대각선이 z = x 직선이 되어
        /// 월드 원점(플레이어 시작 지점)을 그대로 지나간다. 두 값이 다르면 원점은 정점도 모서리도
        /// 대각선도 아닌 칸 내부의 한 점이 된다(CreateOcean의 흰 세로선 주석 참고).
        /// </summary>
        private static Mesh GenerateOceanMesh(float size, int cells)
        {
            cells = Mathf.Clamp(cells, 2, 200);
            float cell = size / cells;
            float half = size * 0.5f;
            const float phaseX = 0.37f;
            const float phaseZ = 0.23f;

            int lineCount = cells + 1;
            var vertices = new Vector3[lineCount * lineCount];
            var normals = new Vector3[vertices.Length];
            var uvs = new Vector2[vertices.Length];
            var triangles = new int[cells * cells * 6];

            for (int j = 0; j < lineCount; j++)
            {
                float z = -half + (j + phaseZ) * cell;
                for (int i = 0; i < lineCount; i++)
                {
                    float x = -half + (i + phaseX) * cell;
                    int index = j * lineCount + i;
                    vertices[index] = new Vector3(x, 0f, z);
                    normals[index] = Vector3.up;
                    uvs[index] = new Vector2(x / size + 0.5f, z / size + 0.5f);
                }
            }

            int t = 0;
            for (int j = 0; j < cells; j++)
            {
                for (int i = 0; i < cells; i++)
                {
                    int a = j * lineCount + i;          // (i,   j)
                    int b = a + 1;                      // (i+1, j)
                    int c = a + lineCount;              // (i,   j+1)
                    int d = c + 1;                      // (i+1, j+1)

                    // 왼손 좌표계에서 위를 향한 면의 감김. 반대로 감으면 바다가 통째로 사라진다
                    // (IslandMeshGenerator / GenerateShorelineBandMesh와 같은 함정).
                    triangles[t++] = a;
                    triangles[t++] = c;
                    triangles[t++] = b;

                    triangles[t++] = b;
                    triangles[t++] = c;
                    triangles[t++] = d;
                }
            }

            var mesh = new Mesh();
            mesh.name = "OceanGrid";
            // 65,535 정점을 넘길 일은 없지만(64칸 = 4,225), cells 상한이 바뀌어도 안전하게 32비트로 둔다.
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// 지정한 반지름/위치에 절차적 섬 지형 메시를 생성한다.
        /// MeshFilter/MeshRenderer/MeshCollider를 직접 붙여 플레이어가 실제로 걸어다닐 수 있게 한다.
        ///
        /// </summary>
        private GameObject CreateProceduralIslandTerrain(IslandSize size, Vector3 position, int islandId)
        {
            var go = new GameObject("IslandTerrain");
            go.transform.SetParent(transform);
            go.transform.position = position;

            var watch = System.Diagnostics.Stopwatch.StartNew();
            float radius = GetSizeScale(size);
            IslandDraft draft;
            using (WorldClock.Measure("지형 모양 계산"))
                draft = TakeDraft(islandId, size);
            IslandTerrainShape shape = draft.shape;
            IslandTerrainForms.Place(islandId, position);
            var grid = IslandGroundGrid.Create(radius, GroundSpacing(size, islandId == 0));
            Mesh mesh;
            using (WorldClock.Measure("지형 메시"))
                mesh = IslandMeshGenerator.GenerateIslandMesh(shape, grid);
            grid.Attach(islandId, mesh);
            CaveShape cave = draft.cave;
            if (cave != null)
            {
                using (WorldClock.Measure("동굴"))
                    IslandCaves.CutGround(mesh, cave);
            }

            var meshFilter = go.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = mesh;

            var meshRenderer = go.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = terrainMaterial != null ? terrainMaterial : CreateDefaultTerrainMaterial(radius);

            // 보이는 면과 충돌 면이 같은 메시라 발과 물체가 정확히 지면에 붙는다. 정점이 이미 하나로 이어져 있어
            // 합치기와 정리 단계는 필요 없고, 끄면 섬을 만드는 시간이 줄어든다.
            var meshCollider = go.AddComponent<MeshCollider>();
            meshCollider.cookingOptions = MeshColliderCookingOptions.UseFastMidphase
                | MeshColliderCookingOptions.CookForFasterSimulation;
            using (WorldClock.Measure("지형 충돌체"))
                meshCollider.sharedMesh = mesh;
            if (cave != null)
            {
                using (WorldClock.Measure("동굴"))
                    IslandCaves.Build(go.transform, grid, shape, cave, draft.walls,
                        IslandArchetypes.Get(IslandArchetypes.For(worldSeed, islandId, size)).groundColor);
            }

            CragField field = CragField.Attach(go, draft.crags, radius,
                IslandArchetypes.Get(IslandArchetypes.For(worldSeed, islandId, size)));
            if (islandId == 0)
            {
                using (WorldClock.Measure("시작 섬 바위 만들기"))
                    field.BuildNow();
            }

            CreateShorelineBand(go.transform, radius, 120);
            ReportTerrain(shape, grid, mesh, watch.Elapsed.TotalMilliseconds);
            return go;
        }

        /// <summary>절벽과 비탈에 놓을 바위를 정하고, 그 자리를 지형에 적어 자원과 초목이 바위 속에 생기지 않게 한다.</summary>
        private static List<CragLayout.Crag> PlanCrags(IslandTerrainShape shape, CaveShape cave, int islandId)
        {
            List<CragLayout.Crag> crags = CragLayout.Build(shape, cave, islandId + 1);
            shape.ClearBoulders();
            for (int i = 0; i < crags.Count; i++)
            {
                CragLayout.Crag c = crags[i];
                shape.AddBoulder(c.x, c.z, CragLayout.Footprint(c) + (c.solid ? 0.5f : -0.2f));
            }
            return crags;
        }

        /// <summary>
        /// 지면 정점 간격(m). 이웃 섬은 1km 넘게 떨어져 그리는 거리(1000m) 밖이므로 먼 섬용 메시는 따로 없다.
        /// </summary>
        private static float GroundSpacing(IslandSize size, bool isStart)
        {
            if (isStart)
                return 1.25f;
            return IslandSizeMetrics.SelectBySize(size, 1.6f, 1.7f, 1.9f, 2.0f);
        }

        private static int reportFrame = -1;
        private static int reportIslands, reportVertices, reportTriangles;
        private static double reportMilliseconds;

        /// <summary>지면 생성 시간과 크기를 한 월드에 한 줄씩 누적해 남긴다(마지막 섬에서 합계를 찍는다).</summary>
        private void ReportTerrain(IslandTerrainShape shape, IslandGroundGrid grid, Mesh mesh, double milliseconds)
        {
            if (reportFrame != Time.frameCount)
            {
                reportFrame = Time.frameCount;
                reportIslands = reportVertices = reportTriangles = 0;
                reportMilliseconds = 0;
            }
            int triangles = (int)(mesh.GetIndexCount(0) / 3);
            reportIslands++;
            reportVertices += grid.vertexCount;
            reportTriangles += triangles;
            reportMilliseconds += milliseconds;
            if (reportIslands == 1 || reportIslands == MaldivesLayout.Islands.Length)
            {
                Debug.Log($"[섬 지형] {shape.form} 반지름 {grid.radius:F0}m 최고 {mesh.bounds.max.y:F1}m " +
                    $"정점 {grid.vertexCount} 삼각형 {triangles} · 누적 {reportIslands}개 섬 " +
                    $"정점 {reportVertices} 삼각형 {reportTriangles} {reportMilliseconds:F0}ms");
            }
        }

        /// <summary>
        /// 퀄리티 개선(바다): 섬을 두르는 얕은 물 띠(고리 메시)를 해수면 바로 위에 깐다.
        /// 그동안 바다는 수평선까지 완전한 단색 평면이라, 물이 얕은 해안과 깊은 바다가 시각적으로
        /// 전혀 구분되지 않았다(어디까지 걸어 들어가도 되는지 색으로 알 수 없었다).
        /// 셰이더를 새로 만들 수 없으므로, 절차적 고리 메시 + 코드로 생성한 반경 방향 알파 그라데이션
        /// 텍스처 조합으로 "안쪽은 밝고 바깥으로 갈수록 스르르 사라지는 띠"를 만든다.
        /// 콜라이더가 없는 순수 시각 요소이고, 해수면(seaLevel) 판정은 PlayerController가 y좌표만으로
        /// 하므로 수영/잠수 판정에는 아무 영향이 없다.
        ///
        /// [바다 v3] MGOcean 셰이더가 살아 있으면(oceanCustomShaderActive) 이 띠를 만들지 않는다 -
        /// 셰이더의 깊이 기반 해안 거품/얕은 물 흡수색이 "여기부터 얕다"를 실제 지형 깊이 그대로
        /// 표현하므로 원형 고리 띠는 중복이고, 반투명 바다와 반투명 띠가 겹치면 정렬(소트) 문제도
        /// 생긴다. 셰이더 로드 실패 폴백(URP Lit, 불투명)에서는 기존대로 띠를 만든다 - 폴백 경로 보존.
        /// </summary>
        private void CreateShorelineBand(Transform islandTransform, float radius, int radialSegments)
        {
            if (oceanCustomShaderActive)
                return;

            if (shorelineBandOuterScale <= 1f || radius <= 0f)
                return;

            var go = new GameObject("ShorelineBand");
            go.transform.SetParent(islandTransform, false);
            // 섬 중심의 XZ는 그대로 두고 높이만 해수면 바로 위로 올린다(바다 평면과의 z-파이팅 회피).
            // localPosition이 아니라 월드 position으로 지정해, 부모 트랜스폼에 어떤 값이 들어 있어도 항상 해수면에 맞는다.
            go.transform.position = new Vector3(
                islandTransform.position.x, seaLevel + shorelineBandHeight, islandTransform.position.z);

            var meshFilter = go.AddComponent<MeshFilter>();
            meshFilter.sharedMesh = GenerateShorelineBandMesh(
                radius * 0.95f, radius * shorelineBandOuterScale, radialSegments);

            var meshRenderer = go.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = GetShorelineBandMaterial();
            // 얕은 물 띠가 그림자를 드리우거나 받으면 평평한 판때기가 도드라져 보인다.
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
        }

        /// <summary>
        /// 안쪽 반지름 innerRadius, 바깥 반지름 outerRadius인 납작한 고리(annulus) 메시를 만든다.
        /// UV는 u = 반경 방향 진행도(0=안쪽, 1=바깥), v = 각도로 잡아, 알파 그라데이션 텍스처 한 장을
        /// 반경 방향으로 그대로 입힐 수 있게 한다.
        /// </summary>
        private static Mesh GenerateShorelineBandMesh(float innerRadius, float outerRadius, int radialSegments)
        {
            radialSegments = Mathf.Clamp(radialSegments, 12, 120);

            var mesh = new Mesh();
            mesh.name = "ShorelineBand";

            var vertices = new Vector3[radialSegments * 2];
            var uvs = new Vector2[radialSegments * 2];
            var triangles = new int[radialSegments * 6];

            for (int seg = 0; seg < radialSegments; seg++)
            {
                float angle = (float)seg / radialSegments * Mathf.PI * 2f;
                float cos = Mathf.Cos(angle);
                float sin = Mathf.Sin(angle);
                float v = (float)seg / radialSegments;

                int inner = seg * 2;
                int outer = inner + 1;

                vertices[inner] = new Vector3(cos * innerRadius, 0f, sin * innerRadius);
                vertices[outer] = new Vector3(cos * outerRadius, 0f, sin * outerRadius);
                uvs[inner] = new Vector2(0f, v);
                uvs[outer] = new Vector2(1f, v);
            }

            for (int seg = 0; seg < radialSegments; seg++)
            {
                int inner = seg * 2;
                int outer = inner + 1;
                int nextInner = ((seg + 1) % radialSegments) * 2;
                int nextOuter = nextInner + 1;

                int t = seg * 6;
                // IslandMeshGenerator와 같은 이유로 감는 방향에 주의한다 - 반대로 감으면 위에서 봤을 때
                // 뒷면 컬링으로 띠가 통째로 사라진다.
                triangles[t + 0] = inner;
                triangles[t + 1] = nextOuter;
                triangles[t + 2] = outer;

                triangles[t + 3] = inner;
                triangles[t + 4] = nextInner;
                triangles[t + 5] = nextOuter;
            }

            mesh.vertices = vertices;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            return mesh;
        }

        /// <summary>
        /// 해안선 띠용 반투명 머티리얼을 만들어 캐시한다. 모든 섬이 같은 색/텍스처를 쓰므로 하나만 만든다.
        /// URP Lit은 기본이 Opaque라 알파가 무시되므로, EffectBuilder.GetParticleMaterial()이 실측으로
        /// 검증해 둔 것과 같은 순서로 투명 모드 프로퍼티/키워드를 직접 세팅한다.
        /// </summary>
        private Material GetShorelineBandMaterial()
        {
            if (shorelineBandMaterial != null)
                return shorelineBandMaterial;

            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var material = new Material(shader != null ? shader : Shader.Find("Standard"));
            material.color = shorelineBandColor;
            material.mainTexture = CreateShorelineGradientTexture();

            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", 0.6f);
            if (material.HasProperty("_Metallic"))
                material.SetFloat("_Metallic", 0f);

            if (material.HasProperty("_Surface"))
                material.SetFloat("_Surface", 1f); // 0=Opaque, 1=Transparent
            if (material.HasProperty("_Blend"))
                material.SetFloat("_Blend", 0f); // Alpha 블렌드
            if (material.HasProperty("_SrcBlend"))
                material.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (material.HasProperty("_DstBlend"))
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (material.HasProperty("_ZWrite"))
                material.SetFloat("_ZWrite", 0f);
            material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            material.DisableKeyword("_ALPHATEST_ON");
            material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

            shorelineBandMaterial = material;
            return shorelineBandMaterial;
        }

        /// <summary>
        /// 가로(u) 방향으로만 알파가 변하는 그라데이션 텍스처를 코드로 생성한다.
        /// u=0(해안 쪽)에서 가장 진하고 u=1(먼바다 쪽)에서 완전히 투명해지는 2차 감쇠 곡선이라,
        /// 띠의 바깥 경계가 선으로 보이지 않고 깊은 바다색에 자연스럽게 녹아든다.
        /// 세로(v) 방향으로는 변화가 없으므로 높이 2픽셀이면 충분하다.
        /// </summary>
        private static Texture2D CreateShorelineGradientTexture()
        {
            const int width = 64;
            const int height = 2;
            const float peakAlpha = 0.55f;

            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.name = "ShorelineGradient";
            texture.wrapMode = TextureWrapMode.Clamp; // 반복시키면 u=1(투명)과 u=0(불투명)이 맞닿아 경계선이 생긴다.
            texture.filterMode = FilterMode.Bilinear;
            texture.hideFlags = HideFlags.HideAndDontSave;

            var pixels = new Color32[width * height];
            for (int x = 0; x < width; x++)
            {
                float u = (float)x / (width - 1);
                float fade = (1f - u) * (1f - u);
                byte alpha = (byte)Mathf.RoundToInt(Mathf.Clamp01(peakAlpha * fade) * 255f);
                var pixel = new Color32(255, 255, 255, alpha);

                for (int y = 0; y < height; y++)
                    pixels[y * width + x] = pixel;
            }

            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        /// <summary>
        /// 섬 지형용 머티리얼이 지정되지 않았을 때 사용할 기본 URP Lit 머티리얼을 만든다.
        /// radius: 이 섬의 실제 반지름(미터). UV가 0~1로 정규화돼 있어(IslandMeshGenerator),
        /// 타일 반복 횟수를 고정값으로 두면 섬이 커질수록 텍스처 한 칸이 늘어나 흐릿해 보인다.
        /// 반지름에 비례해서 반복 횟수를 늘려 무늬 한 칸의 실제 크기가 섬 크기와 무관하게 일정하도록 한다.
        ///
        /// [B11] 기본색이 모래(0.76, 0.7, 0.5)에서 **Meadow Green(= IslandMeshGenerator.GrassCap 기준색)**
        /// 으로 바뀌었다. 실기 "밝은 황갈색 각진 얼룩" 신고의 정체가 **지면 캡이 덮지 않은 자리로 비치는
        /// 이 모래색 본체**였기 때문이다(값과 배제 근거는 IslandMeshGenerator.BuildGroundCaps 본문 주석).
        /// 모래는 이제 전부 덮개(DrySandCap/WetSandCap)가 그리므로 지형 본체가 모래일 이유가 없고,
        /// 본체를 풀밭과 같은 색으로 두면 **덮개에 어떤 구멍·틈·이음매가 생겨도 드러나는 것이 같은 초록**
        /// 이라 같은 종류의 사고가 원리적으로 재발하지 않는다.
        /// 텍스처/타일링도 GrassCap과 같은 규격("leaf", radius×0.75)으로 맞춘다 - 나중에
        /// Resources/Textures가 실제로 추가되면 본체와 덮개의 무늬가 어긋나면 안 되기 때문이다
        /// (현재 프로젝트에 Resources/Textures 폴더 자체가 없어 두 경로 모두 null 폴백이다).
        /// </summary>
        private Material CreateDefaultTerrainMaterial(float radius)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var material = new Material(shader != null ? shader : Shader.Find("Standard"));
            material.color = IslandMeshGenerator.NaturalGround(StructureVisualBuilder.MeadowGreen);

            var surfaceTexture = Resources.Load<Texture2D>("Textures/leaf");
            if (surfaceTexture != null)
            {
                material.mainTexture = surfaceTexture;
                float tiling = radius * 0.75f; // GrassCap과 동일한 배수
                material.mainTextureScale = new Vector2(tiling, tiling);
            }

            // 정하지 않으면 URP Lit 기본값 0.5가 남아 마른 풀밭이 비닐처럼 번들거린다(다른 덮개는 모두 이 값이다).
            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", StructureVisualBuilder.DefaultSmoothness);

            // [지형 질감] 셰이더가 있으면 월드 좌표 기반 지형 셰이더로 바꾼다(없으면 위의 Lit 그대로).
            IslandMeshGenerator.TryApplyTerrainShader(material);

            // [실사감 E1] 섬 지면도 비에 젖는다. 화면에서 가장 넓은 면이라, 여기가 안 젖으면
            // 오두막과 바위만 어두워지고 그 아래 땅은 뽀송한 어색한 그림이 된다.
            // (모래는 MGShoreline이 _MG_Wetness를 직접 읽으므로 이 경로에 들어오지 않는다.)
            SurfaceWetness.Register(material);

            return material;
        }
    }
}
