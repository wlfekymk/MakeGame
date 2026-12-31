using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace MakeGame.Systems
{
    /// <summary>
    /// 동굴 천장 구멍으로 드는 빛. 표면·지형이 놓은 "CaveSkylight" 자리마다 빛기둥 하나, 바닥을 비추는 빛 하나,
    /// 벽에서 되비친 약한 빛 하나를 붙인다. 밤에는 희미한 달빛만 남고, 비가 오면 약해진다.
    ///
    /// 구멍은 좁고 바위가 걸려 있어 실제 햇빛은 한낮에만 잠깐 든다. 그림자 맵에 맡기면 하루 대부분 캄캄하므로
    /// 하늘빛을 광원으로 대신한다. 그림자는 만들지 않고, 카메라가 멀면 끈다.
    /// </summary>
    public class CaveLight : MonoBehaviour
    {
        [Tooltip("이 거리(m) 밖에서는 빛을 끈다.")]
        public float activeDistance = 45f;

        [Tooltip("한낮에 바닥을 비추는 빛의 세기")]
        public float floorIntensity = 9f;

        [Tooltip("한낮에 벽에서 되비치는 빛의 세기")]
        public float bounceIntensity = 5f;

        [Tooltip("한낮 빛기둥의 밝기. 해가 구멍 위에 있을 때의 값이고, 평소에는 이 값의 40%다. 크면 흰 원뿔이 그대로 드러난다.")]
        public float beamStrength = 0.11f;

        [Tooltip("한낮에 입구로 드는 하늘빛의 세기. 천장 구멍이 가까운 입구에서는 줄어든다")]
        public float mouthIntensity = 14f;

        [Tooltip("한낮에 굴 바위끼리 되비춘 빛의 세기. 깊은 곳의 벽이 이 빛으로 보인다")]
        public float fillStrength = 0.26f;

        /// <summary>구멍 하나에 딸린 것들.</summary>
        private class Skylight
        {
            public Transform root;
            public Light floor;
            public Light bounce;
            public Transform beam;
            public bool mouth; // 천장 구멍이 아니라 입구로 드는 빛
            public float share = 1f; // 입구 빛의 몫. 천장 구멍이 가까우면 그 빛으로 충분해 작아진다
        }

        private const string MarkerName = "CaveSkylight";
        private const string MouthName = "CaveMouthLight";
        private const float BeamLength = 4.2f;
        private static readonly int FillId = Shader.PropertyToID("_MG_CaveFill");
        private static readonly int BeamColorId = Shader.PropertyToID("_BeamColor");

        private readonly List<Skylight> skylights = new List<Skylight>();
        private readonly List<Vector3> holes = new List<Vector3>();
        private int seenVersion = -1;
        private Material beamMaterial;
        private Mesh beamMesh;
        private DayNightCycle dayNight;
        private Camera targetCamera;

        /// <summary>씬이 로드될 때마다 하나를 만든다(DayNightCycle.Bootstrap과 같은 규칙).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (FindAnyObjectByType<CaveLight>() == null)
                    new GameObject("CaveLight").AddComponent<CaveLight>();
            };
        }

        /// <summary>런타임에 만든 메시와 머티리얼을 지운다.</summary>
        private void OnDestroy()
        {
            if (beamMaterial != null) Destroy(beamMaterial);
            if (beamMesh != null) Destroy(beamMesh);
        }

        /// <summary>동굴이 새로 생겼으면 빛을 붙이고, 가까운 동굴의 빛을 시각과 날씨에 맞춘다.</summary>
        private void LateUpdate()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;
            if (dayNight == null && Time.frameCount % 30 == 0)
                dayNight = FindAnyObjectByType<DayNightCycle>();
            if (targetCamera == null || dayNight == null || !EnsureBeam())
                return;

            if (seenVersion != CaveVolume.Version)
            {
                seenVersion = CaveVolume.Version;
                Collect();
            }
            if (skylights.Count == 0)
                return;

            WeatherSystem weather = WeatherSystem.Active;
            float rain = weather != null ? Mathf.Clamp01(weather.RainIntensity01) : 0f;
            float day = DayNightCycle.RainDaylight01;
            // 해가 높이 떠야 구멍 안쪽까지 직접 든다.
            float direct = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.70f, 0.95f, dayNight.SunDirection.y)) * (1f - rain);
            Color sky = Color.Lerp(new Color(0.45f, 0.58f, 0.90f), new Color(0.80f, 0.90f, 1f), day);
            Color color = Color.Lerp(sky, dayNight.SunScatterColor, direct * 0.8f);
            float level = Mathf.Lerp(0.2f, 1f, day) * (1f - 0.45f * rain) * (0.7f + 0.3f * direct);
            float beam = beamStrength * (0.4f + 0.6f * direct) * Mathf.Lerp(0.35f, 1f, day) * (1f - 0.6f * rain);
            // 이미 선형으로 바꾼 값이다. SetColor는 한 번 더 바꿔 빛기둥을 거의 지우므로 벡터로 넣는다.
            beamMaterial.SetVector(BeamColorId, color.linear * beam);
            float fill = fillStrength * Mathf.Lerp(0.10f, 1f, day) * (1f - 0.35f * rain);
            Shader.SetGlobalVector(FillId, Color.Lerp(sky, new Color(1f, 0.92f, 0.80f), 0.6f).linear * fill);
            Vector3 down = Vector3.Lerp(Vector3.down, -dayNight.SunDirection, direct * 0.7f).normalized;

            Vector3 eye = targetCamera.transform.position;
            for (int i = 0; i < skylights.Count; i++)
            {
                Skylight s = skylights[i];
                if (s.root == null)
                    continue;
                bool near = (s.root.position - eye).sqrMagnitude < activeDistance * activeDistance;
                if (s.root.gameObject.activeSelf != near)
                    s.root.gameObject.SetActive(near);
                if (!near)
                    continue;

                if (s.mouth)
                {
                    s.floor.color = sky;
                    s.floor.intensity = mouthIntensity * s.share * Mathf.Lerp(0.12f, 1f, day) * (1f - 0.45f * rain);
                    continue;
                }

                s.floor.color = color;
                s.floor.intensity = floorIntensity * level;
                s.floor.transform.rotation = Quaternion.LookRotation(down, Vector3.forward);
                s.bounce.color = Color.Lerp(color, new Color(1f, 0.90f, 0.76f), 0.5f); // 바위에 부딪힌 빛은 조금 누렇다
                s.bounce.intensity = bounceIntensity * level;
                s.beam.rotation = Quaternion.FromToRotation(Vector3.down, down);
            }
        }

        /// <summary>아직 빛이 없는 구멍 자리에 빛을 붙인다. 사라진 섬의 것은 목록에서 뺀다.</summary>
        private void Collect()
        {
            skylights.RemoveAll(s => s.root == null);
            foreach (CaveVolume cave in FindObjectsByType<CaveVolume>(FindObjectsInactive.Exclude))
            {
                holes.Clear();
                bool hasMouths = false;
                foreach (Transform marker in cave.transform)
                {
                    if (marker.name == MouthName)
                        hasMouths = true; // 이미 입구 빛을 붙인 굴이다
                    if (marker.name != MarkerName)
                        continue;
                    holes.Add(marker.localPosition);
                    if (marker.childCount == 0)
                        skylights.Add(Create(marker));
                }

                if (hasMouths)
                    continue;
                // 구멍 빛은 10m쯤에서 끝난다. 긴 굴은 구멍이 있어도 입구 쪽이 한낮에 캄캄했다(0.7.00 후보 1의 150, 153, 154번).
                foreach (CaveVolume.Opening opening in cave.openings)
                {
                    float nearest = float.MaxValue;
                    foreach (Vector3 hole in holes)
                        nearest = Mathf.Min(nearest, new Vector2(hole.x - opening.floorCenter.x, hole.z - opening.floorCenter.z).magnitude);
                    float share = Mathf.InverseLerp(5f, 14f, nearest);
                    if (share <= 0.05f)
                        continue;
                    Skylight mouth = CreateMouth(cave.transform, opening);
                    mouth.share = share;
                    skylights.Add(mouth);
                }
            }
        }

        /// <summary>
        /// 굴의 입구에서 안쪽으로 비추는 하늘빛을 만든다. 없으면 몇 걸음 만에 벽이 보이지 않는다.
        /// </summary>
        private static Skylight CreateMouth(Transform cave, CaveVolume.Opening opening)
        {
            var root = new GameObject(MouthName).transform;
            root.SetParent(cave, false);
            Quaternion outward = Quaternion.Euler(0f, opening.yaw, 0f);
            root.localPosition = opening.floorCenter + Vector3.up * (opening.height * 0.7f) + outward * Vector3.forward * 1.5f;
            root.localRotation = outward * Quaternion.Euler(0f, 180f, 0f);

            var s = new Skylight { root = root, mouth = true };
            s.floor = AddLight(root, "Mouth", LightType.Spot, Vector3.zero, 22f);
            s.floor.spotAngle = 95f;
            s.floor.innerSpotAngle = 30f;
            return s;
        }

        /// <summary>천장 구멍 하나에 바닥 빛, 되비친 빛, 빛기둥을 붙인다.</summary>
        private Skylight Create(Transform marker)
        {
            var root = new GameObject("CaveDaylight").transform;
            root.SetParent(marker, false);

            float scale = Mathf.Max(0.01f, marker.localScale.x);
            var s = new Skylight { root = root };
            s.floor = AddLight(root, "Floor", LightType.Spot, new Vector3(0f, 0.4f, 0f), 11f);
            s.floor.spotAngle = 105f;
            s.floor.innerSpotAngle = 25f;
            s.bounce = AddLight(root, "Bounce", LightType.Point, new Vector3(0f, -1.6f / scale, 0f), 10f);

            var beam = new GameObject("Beam");
            beam.transform.SetParent(root, false);
            beam.transform.localPosition = new Vector3(0f, 1.2f / scale, 0f);
            beam.transform.localScale = new Vector3(1f, 1f / scale, 1f); // 넓이만 구멍을 따르고 길이는 그대로 둔다
            beam.AddComponent<MeshFilter>().sharedMesh = beamMesh;
            var renderer = beam.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = beamMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            s.beam = beam.transform;
            return s;
        }

        private static Light AddLight(Transform parent, string name, LightType type, Vector3 position, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            var light = go.AddComponent<Light>();
            light.type = type;
            light.range = range;
            light.shadows = LightShadows.None;
            return light;
        }

        /// <summary>빛기둥의 메시와 재질을 처음 한 번 만든다. 셰이더를 못 찾으면 가끔 다시 찾는다.</summary>
        private bool EnsureBeam()
        {
            if (beamMaterial != null)
                return true;
            if (Time.frameCount % 60 != 0)
                return false;

            Shader shader = Resources.Load<Shader>("Shaders/MGCaveBeam");
            if (shader == null || !shader.isSupported)
                return false;

            beamMaterial = new Material(shader) { name = "MG~CaveBeam", hideFlags = HideFlags.HideAndDontSave };
            beamMesh = CreateBeamMesh();
            return true;
        }

        /// <summary>아래로 벌어지는 원뿔대. UV y는 위에서 0, 아래에서 1이다.</summary>
        private static Mesh CreateBeamMesh()
        {
            const int Sides = 32;
            const float Top = 1.0f, Bottom = 2.5f;
            var vertices = new Vector3[(Sides + 1) * 2];
            var normals = new Vector3[vertices.Length];
            var uv = new Vector2[vertices.Length];
            var triangles = new int[Sides * 6];
            for (int i = 0; i <= Sides; i++)
            {
                float a = Mathf.PI * 2f * i / Sides;
                var side = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                vertices[i * 2] = side * Top;
                vertices[i * 2 + 1] = side * Bottom + Vector3.down * (BeamLength + 1.2f);
                normals[i * 2] = normals[i * 2 + 1] = side;
                uv[i * 2 + 1] = Vector2.up;
                if (i == Sides)
                    break;
                int t = i * 6, v = i * 2;
                triangles[t] = v; triangles[t + 1] = v + 2; triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 2; triangles[t + 5] = v + 3;
            }

            var mesh = new Mesh { name = "CaveBeam", hideFlags = HideFlags.HideAndDontSave };
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uv;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
