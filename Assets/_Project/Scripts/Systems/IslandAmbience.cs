using UnityEngine;
using UnityEngine.SceneManagement;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬의 자연 소리. 파도, 바람, 낮의 새, 밤벌레, 동굴 다섯 층을 늘 같이 틀어 두고 지금 있는 곳과 시각,
    /// 날씨에 따라 크기만 바꾼다. 빗소리는 RainAudio, 물속 소리는 AudioManager가 따로 맡는다.
    ///
    ///  · 파도: 물가까지의 거리. 섬 안쪽으로 들어가면 작아지고 먹먹해진다.
    ///  · 바람: WindSystem의 세기(돌풍 포함). 바다 위에서는 잎이 없으므로 조금 줄인다.
    ///  · 새와 벌레: 시각에 따라 해질녘과 새벽에 서로 바뀐다. 비가 오거나 뭍에서 멀면 잦아든다.
    ///  · 동굴: 동굴을 만드는 쪽이 <see cref="CaveFactor"/>를 넣으면 바깥 소리가 줄고 물방울이 울린다.
    ///
    /// 음원은 Resources/Audio/Ambience이고 Tools/audio/island_ambience.py가 만든다. 배경음 슬라이더를 따른다.
    /// 화면이 멈춰도 소리는 이어지므로 전부 실제 시간으로 움직인다(RainAudio와 같은 규칙).
    /// </summary>
    public class IslandAmbience : MonoBehaviour
    {
        private const string ClipPath = "Audio/Ambience/";

        /// <summary>한 층: 반복 재생하는 소스 하나와 먹먹함 필터.</summary>
        private class Layer
        {
            public AudioSource source;
            public AudioLowPassFilter lowPass;
            public float level;
            public float cutoff = 22000f;
        }

        [Header("층별 크기(배경음 슬라이더에 곱한다)")]
        [Range(0f, 1.5f)] public float surfVolume = 1.0f;
        [Range(0f, 1.5f)] public float windVolume = 0.8f;
        [Range(0f, 1.5f)] public float birdVolume = 0.9f;
        [Range(0f, 1.5f)] public float insectVolume = 0.9f;
        [Range(0f, 1.5f)] public float caveVolume = 1.0f;

        /// <summary>파도 음원이 있는지. 있으면 AudioManager가 옛 합성 파도를 틀지 않는다.</summary>
        public static bool HasSurf => Resources.Load<AudioClip>(ClipPath + "surf") != null;

        /// <summary>
        /// 동굴 안에 있는 정도(0 = 밖, 1 = 깊은 안쪽). 동굴 쪽 코드가 들어갈 때 올리고 나올 때 0으로 돌린다.
        /// 급하게 바꿔도 소리는 부드럽게 따라간다.
        /// </summary>
        public static float CaveFactor { get; set; }

        /// <summary>실제로 소리에 쓰이는, 부드럽게 움직인 동굴 정도. 배경음악도 이 값으로 물러난다.</summary>
        public static float CaveLevel { get; private set; }

        // 물가 탐지: 여덟 방향으로 이 거리들을 짚어 보고 바다가 나오는 가장 가까운 거리를 쓴다.
        private static readonly float[] ShoreRings = { 8f, 20f, 40f, 75f };
        private const int ShoreDirections = 8;
        private const float ProbeSeconds = 0.08f; // 한 번에 한 방향만 보므로 한 바퀴에 약 0.6초
        private const float FarShore = 120f;

        private Layer surf, wind, birds, insects, cave;
        private readonly float[] shoreByDirection = new float[ShoreDirections];
        private readonly float[] landByDirection = new float[ShoreDirections];
        private int probeDirection;
        private float probeTimer;

        private WorldMapManager world;
        private SurvivalClock clock;
        private MakeGame.UI.MainMenuController menu;
        private Transform listener;
        private float findTimer;

        /// <summary>씬이 로드될 때마다 하나 만든다. AfterSceneLoad는 재시작 때 다시 불리지 않아 쓰지 않는다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            CaveFactor = 0f;
            CaveLevel = 0f;
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (FindAnyObjectByType<IslandAmbience>() != null)
                    return;
                new GameObject("IslandAmbience").AddComponent<IslandAmbience>();
            };
        }

        private void Awake()
        {
            CaveFactor = 0f;
            CaveLevel = 0f;
            for (int i = 0; i < ShoreDirections; i++)
                shoreByDirection[i] = 20f; // 첫 바퀴를 다 돌기 전에는 해변 근처로 본다(시작 자리가 해변이다)

            surf = MakeLayer("surf");
            wind = MakeLayer("wind");
            birds = MakeLayer("birds");
            insects = MakeLayer("night");
            cave = MakeLayer("cave");
        }

        /// <summary>층 하나. 필터가 섞이지 않도록 각각 자식 오브젝트에 만든다. 음원이 없으면 null이고 그 층만 조용하다.</summary>
        private Layer MakeLayer(string clipName)
        {
            var clip = Resources.Load<AudioClip>(ClipPath + clipName);
            if (clip == null)
                return null;

            var go = new GameObject("Ambience_" + clipName);
            go.transform.SetParent(transform, false);
            var source = go.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.priority = 32;
            source.volume = 0f;
            return new Layer { source = source, lowPass = go.AddComponent<AudioLowPassFilter>() };
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            FindReferences(dt);
            ProbeShore(dt);

            // 타이틀과 추락 연출에서는 비행기 소리가 주인공이다. 파도만 작게 남긴다.
            bool inMenu = menu == null || menu.isMenuOpen;
            bool under = UnderwaterAmbience.IsUnderwater;
            float rain = WeatherSystem.Active != null ? WeatherSystem.Active.RainIntensity01 : 0f;
            float indoor = RainAudio.Indoor01;
            CaveLevel = Mathf.MoveTowards(CaveLevel, under || inMenu ? 0f : Mathf.Clamp01(CaveFactor), dt / 1.5f);

            float shoreDistance = FarShore;
            float land = 0f;
            for (int i = 0; i < ShoreDirections; i++)
            {
                shoreDistance = Mathf.Min(shoreDistance, shoreByDirection[i]);
                land += landByDirection[i] / ShoreDirections;
            }

            // 물가 1, 20m 안쪽 약 0.6, 75m 안쪽 약 0.2. 섬 한가운데서도 먼 파도는 희미하게 들린다.
            float shore = Mathf.Lerp(0.14f, 1f, Mathf.Exp(-Mathf.Max(0f, shoreDistance - 8f) / 26f));
            float sea = Mathf.Lerp(0.35f, 1f, Mathf.Clamp01(land * 4f)); // 난바다에는 부서질 해변이 없다
            float rough = Mathf.Lerp(1f, 1.35f, OceanWaves.Roughness01);
            float gusts = Mathf.InverseLerp(0.4f, 2.6f, WindSystem.Strength);
            float foliage = Mathf.Lerp(0.55f, 1f, land);

            float t = clock != null ? clock.TimeOfDay01 : 0.5f;
            float day = Band(t, 0.21f, 0.27f, 0.68f, 0.76f);
            float dawnChorus = Band(t, 0.22f, 0.26f, 0.33f, 0.42f);
            float dark = 1f - Band(t, 0.22f, 0.28f, 0.71f, 0.79f);

            float outside = (1f - 0.88f * CaveLevel) * (1f - 0.35f * indoor);
            float life = inMenu ? 0f : land * outside * (under ? 0f : 1f); // 새와 벌레는 뭍에만 있다

            Set(surf, surfVolume * shore * sea * rough * outside * (inMenu ? 0.5f : 1f) * (under ? 0.5f : 1f),
                under ? 380f : Muffled(Mathf.Lerp(1500f, 20000f, shore), indoor), dt);
            Set(wind, inMenu ? 0f : windVolume * Mathf.Lerp(0.18f, 1.2f, gusts) * foliage * outside * (under ? 0f : 1f),
                Muffled(20000f, indoor), dt);
            Set(birds, birdVolume * day * (0.7f + 0.5f * dawnChorus) * (1f - rain) * life, Muffled(20000f, indoor), dt);
            Set(insects, insectVolume * dark * (1f - 0.85f * rain) * life, Muffled(20000f, indoor), dt);
            Set(cave, caveVolume * CaveLevel, 20000f, dt);
        }

        /// <summary>a~b에서 켜지고 c~d에서 꺼지는 띠(0~1).</summary>
        private static float Band(float t, float a, float b, float c, float d)
        {
            return Mathf.Clamp01((t - a) / (b - a)) * Mathf.Clamp01((d - t) / (d - c));
        }

        /// <summary>실내나 동굴 안쪽에서 들리는 바깥 소리의 필터 주파수.</summary>
        private static float Muffled(float open, float indoor)
        {
            return Mathf.Lerp(Mathf.Lerp(open, 1600f, indoor), 900f, CaveLevel);
        }

        /// <summary>층의 크기와 먹먹함을 목표로 부드럽게 옮긴다. 안 들리는 층은 멈춰 비용을 없앤다.</summary>
        private static void Set(Layer layer, float volume, float cutoff, float dt)
        {
            if (layer == null)
                return;

            layer.level = Mathf.Lerp(layer.level, volume, 1f - Mathf.Exp(-dt / 0.8f));
            layer.cutoff = Mathf.Lerp(layer.cutoff, cutoff, 1f - Mathf.Exp(-dt / 0.35f));
            layer.source.volume = Mathf.Clamp01(layer.level * Slider);
            layer.lowPass.cutoffFrequency = layer.cutoff;

            bool audible = layer.level > 0.004f;
            if (audible && !layer.source.isPlaying && layer.source.clip.loadState == AudioDataLoadState.Loaded)
            {
                layer.source.time = Random.value * layer.source.clip.length * 0.95f; // 늘 같은 새부터 울지 않게 한다
                layer.source.Play();
            }
            else if (!audible && layer.source.isPlaying && volume <= 0.004f)
            {
                layer.source.Stop();
            }
        }

        private static float Slider => AudioManager.Instance != null ? AudioManager.Instance.bgmVolume : 0.3f;

        private void FindReferences(float dt)
        {
            findTimer -= dt;
            if (findTimer > 0f)
                return;
            findTimer = 0.5f;
            if (world == null)
                world = FindAnyObjectByType<WorldMapManager>();
            if (clock == null)
                clock = FindAnyObjectByType<SurvivalClock>();
            if (menu == null)
                menu = FindAnyObjectByType<MakeGame.UI.MainMenuController>();
            if (listener == null && Camera.main != null)
                listener = Camera.main.transform;
        }

        /// <summary>
        /// 한 번에 한 방향씩, 가까운 곳부터 짚어 처음 바다가 나오는 거리를 적는다. 지형 모양을 직접 묻기 때문에
        /// 섬에 절벽이나 만이 생겨도 그대로 맞는다. 높이로 어림하면 해안 절벽 위에서 파도가 안 들린다.
        /// </summary>
        private void ProbeShore(float dt)
        {
            probeTimer -= dt;
            if (probeTimer > 0f || listener == null || world == null)
                return;
            probeTimer = ProbeSeconds;

            float angle = probeDirection * Mathf.PI * 2f / ShoreDirections;
            var direction = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            float found = FarShore;
            float landHits = 0f;
            for (int i = 0; i < ShoreRings.Length; i++)
            {
                if (!IsSea(listener.position + direction * ShoreRings[i]))
                    landHits++;
                else if (found >= FarShore)
                    found = ShoreRings[i];
            }
            shoreByDirection[probeDirection] = found;
            landByDirection[probeDirection] = landHits / ShoreRings.Length;
            probeDirection = (probeDirection + 1) % ShoreDirections;
        }

        /// <summary>이 자리의 섬 지면이 해수면보다 낮거나 아예 없으면 바다다.</summary>
        private bool IsSea(Vector3 position)
        {
            float seaLevel = world.seaLevel;
            // 지형이 없으면 넣은 높이(해수면)를 그대로 돌려준다.
            Vector3 ground = TerrainSampler.SnapToGround(new Vector3(position.x, seaLevel, position.z), 150f, 300f);
            return ground.y <= seaLevel + 0.05f;
        }
    }
}
