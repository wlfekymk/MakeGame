using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 카메라 far clip(1000m) 밖의 섬을 수평선 위 옅은 윤곽으로 그린다.
    ///
    /// 이웃 섬은 가장 가까워도 1.1km 밖이라 지금까지 바다에는 늘 아무것도 없었다. 그리는 거리를 늘리면
    /// 나무와 풀까지 전부 비용이 되므로, 섬마다 실제 지형과 나무에서 **높이 격자**를 한 번 뽑아 두고
    /// 카메라 쪽에서 본 옆모습만 띠 메시로 만든다. 섬이 몇 개든 메시 하나, 드로우콜 하나다.
    ///
    /// 윤곽은 카메라에서 ShellDistance 위치로 당겨 그린다. 카메라 기준 닮음 변환이라 화면에서 보이는
    /// 자리는 실제 거리에 있을 때와 똑같다(크기는 fullDistance 밖에서만 일부러 부풀린다). 그래서 섬에 다가가면 윤곽이 제자리에서 실제 섬으로
    /// 이어지고, 가까워질수록 윤곽의 진하기를 줄여 넘어가는 순간이 튀지 않는다.
    ///
    /// 섬 데이터는 읽기만 하고 난수는 쓰지 않는다.
    /// </summary>
    public class DistantIslands : MonoBehaviour
    {
        [Tooltip("이 거리(m)보다 가까운 섬은 윤곽을 그리지 않는다. 실제 섬이 충분히 보이는 거리다.")]
        public float fadeOutNear = 650f;

        [Tooltip("이 거리(m)에서 윤곽이 가장 진하다. far clip과 맞춘다.")]
        public float fullDistance = 1000f;

        [Tooltip("이보다 먼 섬은 그리지 않는다(m).")]
        public float maxDistance = 6000f;

        [Tooltip("fullDistance에서의 진하기(0~1)")]
        [Range(0f, 1f)] public float opacity = 0.85f;

        [Tooltip("멀어질수록 옅어지는 거리 척도(m). 클수록 먼 섬까지 또렷하다.")]
        public float hazeDistance = 4500f;

        [Tooltip("낮 윤곽색(안개색에 곱하는 배수). 푸르게 가라앉는다.")]
        public Color dayTint = new Color(0.44f, 0.58f, 0.74f);

        [Tooltip("노을 윤곽색(안개색에 곱하는 배수). 보랏빛으로 가라앉는다.")]
        public Color goldenTint = new Color(0.46f, 0.38f, 0.62f);

        [Tooltip("먼 섬의 높이를 부풀리는 배수. 새 지형은 섬이 7~45m로 높아 조금만 키운다(8m 섬이던 때는 2.6).")]
        public float farHeightScale = 1.2f;

        [Tooltip("먼 섬의 폭을 부풀리는 배수. 높이보다 크게 키우면 산이 납작해진다.")]
        public float farWidthScale = 1f;

        /// <summary>윤곽을 실제로 그리는 거리(m). far clip 안쪽이면서 보통 풍경보다 멀어야 한다.</summary>
        private const float ShellDistance = 930f;

        /// <summary>섬 하나의 옆모습을 나누는 칸 수.</summary>
        private const int Columns = 56;

        /// <summary>한 번에 그리는 섬 수 상한. 넘치면 가까운 섬부터 그린다.</summary>
        private const int MaxVisible = 12;

        /// <summary>높이 격자 한 칸(m).</summary>
        private const float CellSize = 7f;

        /// <summary>섬 하나의 높이 격자와, 지금 보는 방향에서의 옆모습.</summary>
        private class Silhouette
        {
            public GameObject source;
            public Vector3 center;
            public float halfWidth;
            public readonly List<Vector3> cells = new List<Vector3>(); // xz = 중심 기준 위치, y = 해수면 위 높이
            public readonly float[] profile = new float[Columns + 1];
            public float bakedAngle = float.NaN;
            public float distance;
        }

        private static readonly int TintId = Shader.PropertyToID("_Tint");

        private readonly Dictionary<int, Silhouette> silhouettes = new Dictionary<int, Silhouette>();
        private readonly List<Silhouette> visible = new List<Silhouette>();
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Color> colors = new List<Color>();
        private readonly List<int> triangles = new List<int>();
        private readonly Dictionary<long, float> cellScratch = new Dictionary<long, float>();

        private WorldMapManager worldMap;
        private DayNightCycle dayNight;
        private Camera targetCamera;
        private Material material;
        private Mesh mesh;
        private MeshRenderer meshRenderer;
        private int builtQuadIslands = -1;

        /// <summary>씬이 로드될 때마다 하나를 만든다(DayNightCycle.Bootstrap과 같은 규칙).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (FindAnyObjectByType<DistantIslands>() != null)
                    return;

                var go = new GameObject("DistantIslands");
                go.AddComponent<DistantIslands>();
            };
        }

        /// <summary>런타임에 만든 머티리얼과 메시를 지운다.</summary>
        private void OnDestroy()
        {
            if (material != null) Destroy(material);
            if (mesh != null) Destroy(mesh);
        }

        /// <summary>카메라가 움직인 뒤 보이는 섬을 모아 윤곽 메시를 다시 만든다. 안 보일 때는 렌더러를 끈다.</summary>
        private void LateUpdate()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;
            if (Time.frameCount % 30 == 0)
            {
                if (worldMap == null) worldMap = FindAnyObjectByType<WorldMapManager>();
                if (dayNight == null) dayNight = FindAnyObjectByType<DayNightCycle>();
            }

            float strength = ResolveStrength();
            if (strength <= 0.01f || !EnsureRenderer())
            {
                if (meshRenderer != null)
                    meshRenderer.enabled = false;
                return;
            }

            CollectVisible(targetCamera.transform.position);
            BuildMesh(targetCamera.transform.position, strength);
            meshRenderer.enabled = visible.Count > 0;
        }

        /// <summary>날씨와 시간에 따른 전체 진하기. 비와 짙은 안개, 수중에서는 0에 가까워진다.</summary>
        private float ResolveStrength()
        {
            if (targetCamera == null || worldMap == null || dayNight == null)
                return 0f;
            Vector3 cameraPosition = targetCamera.transform.position;
            if (cameraPosition.y < OceanWaves.VisualSurfaceY(cameraPosition, worldMap.seaLevel))
                return 0f;

            var weather = WeatherSystem.Active;
            float rain = weather != null ? Mathf.Clamp01(weather.RainIntensity01) : 0f;

            // 새벽 안개가 짙어지면 그 비율만큼 옅어진다. 높이 올라가 안개가 걷히면 최대치까지 진해진다.
            float haze = dayNight.ClearFogDensity > 0f
                ? Mathf.Clamp01(dayNight.clearFogDensity / dayNight.ClearFogDensity)
                : 1f;
            float night = Mathf.InverseLerp(0.02f, -0.25f, dayNight.SunDirection.y);
            return (1f - rain) * (1f - rain) * haze * Mathf.Lerp(1f, 0.55f, night);
        }

        /// <summary>셰이더와 메시를 처음 한 번 준비한다. 실패를 캐시하지 않고 가끔 다시 찾는다.</summary>
        private bool EnsureRenderer()
        {
            if (meshRenderer != null)
                return true;
            if (Time.frameCount % 60 != 0)
                return false;

            Shader shader = Resources.Load<Shader>("Shaders/MGDistantIsland");
            if (shader == null || !shader.isSupported)
                return false;

            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            mesh = new Mesh { name = "MG_DistantIslands", hideFlags = HideFlags.HideAndDontSave };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            meshRenderer = gameObject.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
            meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return true;
        }

        /// <summary>
        /// 거리 안의 섬을 가까운 순으로 모은다. 높이 격자가 없는 섬은 한 프레임에 하나만 만들어
        /// 시작할 때 한꺼번에 멈추지 않게 한다.
        /// </summary>
        private void CollectVisible(Vector3 cam)
        {
            visible.Clear();
            bool baked = false;

            foreach (var island in worldMap.islands)
            {
                if (island == null || island.placeholderObject == null)
                    continue;

                Vector3 to = island.placeholderObject.transform.position - cam;
                to.y = 0f;
                float distance = to.magnitude;
                if (distance < fadeOutNear || distance > maxDistance)
                    continue;

                // 불러오기로 월드가 다시 만들어지면 오브젝트가 바뀌므로 그때 새로 굽는다.
                if (!silhouettes.TryGetValue(island.islandId, out var s) || s.source != island.placeholderObject)
                {
                    if (baked)
                        continue;
                    s = Bake(island);
                    silhouettes[island.islandId] = s;
                    baked = true;
                }

                if (s.cells.Count == 0)
                    continue;
                s.distance = distance;
                visible.Add(s);
            }

            visible.Sort((a, b) => a.distance.CompareTo(b.distance));
            if (visible.Count > MaxVisible)
                visible.RemoveRange(MaxVisible, visible.Count - MaxVisible);
            // 먼 섬부터 그려야 가까운 섬이 위에 겹친다.
            visible.Reverse();
        }

        /// <summary>
        /// 섬의 지형 정점과 나무, 바위의 경계 상자에서 칸별 최고 높이를 뽑는다.
        /// 지형 메시는 코드가 만든 것이라 빌드에서도 읽을 수 있고, 모델 메시는 정점을 읽지 않고
        /// 경계 상자만 쓴다(모델은 Read/Write가 꺼져 있다).
        /// </summary>
        private Silhouette Bake(IslandInstance island)
        {
            var root = island.placeholderObject;
            var s = new Silhouette { source = root, center = root.transform.position };
            float sea = worldMap.seaLevel;
            cellScratch.Clear();

            var filter = root.GetComponent<MeshFilter>();
            if (filter != null && filter.sharedMesh != null && filter.sharedMesh.isReadable)
            {
                foreach (var v in filter.sharedMesh.vertices)
                {
                    Vector3 w = root.transform.TransformPoint(v);
                    AddHeight(w.x - s.center.x, w.z - s.center.z, w.y - sea);
                }
            }

            foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                Bounds b = r.bounds;
                // 섬 전체를 덮는 해안 띠와 지형은 상자가 통째로 네모난 윤곽이 되므로 뺀다.
                if (b.extents.x > 14f || b.extents.z > 14f)
                    continue;

                float top = b.max.y - sea;
                float x = b.center.x - s.center.x;
                float z = b.center.z - s.center.z;
                AddHeight(x, z, top);
                // 나무갓은 가운데가 높고 가장자리가 낮다. 상자 끝에는 낮춘 높이를 넣어 둥글게 만든다.
                float edge = Mathf.Lerp(b.min.y, b.max.y, 0.72f) - sea;
                AddHeight(x + b.extents.x * 0.8f, z, edge);
                AddHeight(x - b.extents.x * 0.8f, z, edge);
                AddHeight(x, z + b.extents.z * 0.8f, edge);
                AddHeight(x, z - b.extents.z * 0.8f, edge);
            }

            foreach (var pair in cellScratch)
            {
                int ix = (int)(pair.Key >> 32);
                int iz = (int)(pair.Key & 0xffffffffL);
                var cell = new Vector3((ix + 0.5f) * CellSize, pair.Value, (iz + 0.5f) * CellSize);
                s.cells.Add(cell);
                s.halfWidth = Mathf.Max(s.halfWidth, new Vector2(cell.x, cell.z).magnitude + CellSize);
            }

            return s;
        }

        /// <summary>그 자리가 속한 격자 칸의 최고 높이를 갱신한다. 해수면 근처 이하는 버린다.</summary>
        private void AddHeight(float x, float z, float height)
        {
            if (height <= 0.2f)
                return;

            int ix = Mathf.FloorToInt(x / CellSize);
            int iz = Mathf.FloorToInt(z / CellSize);
            long key = ((long)ix << 32) | (uint)iz;
            if (!cellScratch.TryGetValue(key, out float old) || height > old)
                cellScratch[key] = height;
        }

        /// <summary>보는 방향이 1도 넘게 바뀐 섬만 옆모습을 다시 계산한다.</summary>
        private static void UpdateProfile(Silhouette s, Vector3 right, float angle)
        {
            if (!float.IsNaN(s.bakedAngle) && Mathf.Abs(Mathf.DeltaAngle(s.bakedAngle, angle)) < 1f)
                return;

            s.bakedAngle = angle;
            System.Array.Clear(s.profile, 0, s.profile.Length);
            float toColumn = Columns / (2f * s.halfWidth);
            float reach = Mathf.Max(1f, CellSize * 0.75f * toColumn);

            for (int i = 0; i < s.cells.Count; i++)
            {
                Vector3 c = s.cells[i];
                float column = (c.x * right.x + c.z * right.z + s.halfWidth) * toColumn;
                int from = Mathf.Max(0, Mathf.CeilToInt(column - reach));
                int to = Mathf.Min(Columns, Mathf.FloorToInt(column + reach));
                for (int k = from; k <= to; k++)
                {
                    float fall = 1f - 0.25f * Mathf.Abs(k - column) / reach;
                    s.profile[k] = Mathf.Max(s.profile[k], c.y * fall);
                }
            }
        }

        /// <summary>
        /// 보이는 섬 전부를 메시 하나로 만든다. 정점은 카메라 기준 좌표이고 오브젝트를 카메라 위치에 둔다.
        /// 섬마다 (아래, 위) 정점 쌍이 Columns+1개다.
        /// </summary>
        private void BuildMesh(Vector3 cam, float strength)
        {
            transform.SetPositionAndRotation(cam, Quaternion.identity);
            vertices.Clear();
            colors.Clear();
            float baseY = worldMap.seaLevel - cam.y;

            foreach (var s in visible)
            {
                Vector3 to = s.center - cam;
                to.y = 0f;
                Vector3 forward = to / s.distance;
                var right = new Vector3(forward.z, 0f, -forward.x);
                UpdateProfile(s, right, Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg);

                float near = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fadeOutNear, fullDistance, s.distance));
                float far = Mathf.Exp(-Mathf.Max(0f, s.distance - fullDistance) / Mathf.Max(1f, hazeDistance));
                float end = Mathf.InverseLerp(maxDistance, maxDistance * 0.8f, s.distance);
                float alpha = Mathf.Clamp01(opacity * near * far * end * strength);
                float shrink = ShellDistance / s.distance;

                // 실제 섬이 보이기 시작하는 거리(fullDistance)에서는 정확히 1배라야 윤곽과 섬이 이어진다.
                float far01 = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fullDistance, fullDistance * 1.5f, s.distance));
                float heightScale = Mathf.Lerp(1f, farHeightScale, far01);
                float widthScale = Mathf.Lerp(1f, farWidthScale, far01);

                for (int k = 0; k <= Columns; k++)
                {
                    Vector3 side = to + right * ((k / (float)Columns * 2f - 1f) * s.halfWidth * widthScale);
                    vertices.Add(new Vector3(side.x, baseY, side.z) * shrink);
                    vertices.Add(new Vector3(side.x, baseY + s.profile[k] * heightScale, side.z) * shrink);
                    // 물가 쪽은 습한 공기에 더 잠긴다. 윤곽이 수평선에서 떠오르는 느낌이 된다.
                    float solid = Mathf.Clamp01(s.profile[k] / 1.5f);
                    colors.Add(new Color(1f, 1f, 1f, alpha * 0.55f * solid));
                    colors.Add(new Color(1f, 1f, 1f, alpha * solid));
                }
            }

            if (visible.Count != builtQuadIslands)
            {
                builtQuadIslands = visible.Count;
                triangles.Clear();
                for (int n = 0; n < visible.Count; n++)
                {
                    for (int k = 0; k < Columns; k++)
                    {
                        int i = (n * (Columns + 1) + k) * 2;
                        triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
                        triangles.Add(i + 2); triangles.Add(i + 1); triangles.Add(i + 3);
                    }
                }
                mesh.Clear();
            }

            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (ShellDistance * 2.2f));

            material.SetColor(TintId, Color.Lerp(dayTint, goldenTint, dayNight.GoldenHour01));
        }
    }
}
