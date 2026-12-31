using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 배경음악 전체를 맡는 컴포넌트. 타이틀에서는 사용자가 넣은 피아노곡을 반복하고, 게임이 시작되면
    /// 지금 상황(낮, 해질녘·새벽, 밤, 폭풍, 위험)에 맞는 섬 음악을 골라 서로 겹치며 바꾼다.
    ///
    /// 곡 사이에는 일부러 쉬는 시간을 둔다. 음악이 끊임없이 깔리면 파도와 새 소리(IslandAmbience)가
    /// 들릴 틈이 없고, 짧은 곡이 반복되는 것도 금방 티가 난다.
    ///
    /// 음원은 Resources/Audio/Music의 BGM_*.ogg이고 Tools/audio/island_music.py가 만든다. 파일이 없으면
    /// 있는 곡만 쓰고, 하나도 없으면 예전처럼 절차 합성곡(BackgroundMusicGenerator)으로 대체한다.
    ///
    /// ★ 이 오브젝트에 직접 붙은 AudioSource는 **피아노 전용 하나뿐**이어야 한다. 불시착 오프닝
    ///   (OpeningSequence)이 GetComponent로 그것을 잡아 폭발 순간에 끄고 눈뜰 때 다시 켠다. 그래서
    ///   메뉴가 열려 있는 동안(연출이 끝날 때까지) 이쪽은 멈춘 피아노를 되살리지 않는다.
    /// </summary>
    public class BackgroundMusicPlayer : MonoBehaviour
    {
        private enum Mood { Title, Day, Dusk, Night, Storm, Danger }

        private const string BgmVolumePrefKey = "MakeGame_BgmVolume";
        private const string MusicPath = "Audio/Music/";

        // 사용자가 제공한 외부 트랙. 출처와 라이선스는 아직 확인되지 않았다(Docs/Attribution.md).
        private const string PianoTrack = "BGM_StayHerePiano";
        private const string DangerTrack = "BGM_Danger";

        /// <summary>분위기별 곡 목록(Mood 순서). 차례대로 돌아간다.</summary>
        private static readonly string[][] Playlists =
        {
            new[] { PianoTrack },
            new[] { "BGM_IslandShore", "BGM_JungleTrail" },
            new[] { "BGM_HorizonDusk" },
            new[] { "BGM_StarlitNight", PianoTrack },
            new[] { "BGM_StormFront" },
            new[] { DangerTrack },
        };

        [Tooltip("외부 트랙이 없을 때 쓸 절차적 합성 BGM 루프 전체 길이(초)")]
        public float loopDurationSeconds = 48f;

        [Tooltip("배경음 볼륨 슬라이더 값 대비 음악의 상대 볼륨 배율.")]
        [Range(0f, 1f)]
        public float musicVolumeScale = 0.7f;

        [Tooltip("평온한 곡이 끝난 뒤 다음 곡까지 자연의 소리만 들리는 시간(초). x~y 사이에서 고른다.")]
        public Vector2 silenceSeconds = new Vector2(25f, 55f);

        [Tooltip("폭풍 음악을 다시 틀 수 있을 때까지의 시간(초). 비가 자주 와서 매번 틀면 질린다.")]
        public float stormMusicCooldown = 360f;

        [Tooltip("쫓아오는 곰을 위협으로 볼 거리(m).")]
        public float bearThreatDistance = 24f;

        [Tooltip("보스를 위협으로 볼 거리(m).")]
        public float bossThreatDistance = 38f;

        private const float DuskStart = 0.66f, DuskEnd = 0.80f, DawnStart = 0.20f, DawnEnd = 0.28f;
        private const float ThreatHoldSeconds = 7f;      // 위협이 사라진 뒤에도 음악을 이만큼 더 둔다
        private const float ThreatScanSeconds = 0.25f;
        private const float ThreatListSeconds = 3f;      // 씬 전체에서 곰과 보스를 다시 찾는 주기
        private const float ChaseSpeed = 3f;             // 곰: 배회 1.2, 추격 5.3 m/s
        private const float StormRain = 0.6f;

        /// <summary>한 곡을 내는 자리. 페이드 정도(level)를 따로 들고 있어 곡끼리 겹칠 수 있다.</summary>
        private class Voice
        {
            public AudioSource source;
            public AudioLowPassFilter lowPass;
            public float level;
            public float target;
            public float fadeSeconds = 3f;
            public bool started;
        }

        private struct Threat
        {
            public HazardSource hazard;
            public bool boss;
            public Vector3 lastPosition;
        }

        private Voice piano;
        private readonly Voice[] decks = new Voice[2];
        private Voice current;

        private Mood mood = Mood.Title;
        private readonly int[] nextTrack = new int[6];
        private float silence;             // 다음 곡까지 남은 시간
        private float startedAt;           // 지금 곡을 튼 시각

        private float lastStormTime = -9999f;
        private float threatHold;
        private float threatScanTimer;
        private float threatListTimer;
        private float lastScanTime;
        private readonly List<Threat> threats = new List<Threat>();

        private MakeGame.UI.MainMenuController menu;
        private SurvivalClock clock;
        private Camera view;
        private float findTimer;
        private float muffle;

        /// <summary>
        /// 씬이 로드된 직후 자동으로 호출되어 BGM 재생 전용 GameObject를 만들고 이 컴포넌트를 붙인다.
        /// 이미 존재하면(씬 재로드 등) 중복 생성하지 않는다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (Object.FindAnyObjectByType<BackgroundMusicPlayer>() != null)
                return;

            var go = new GameObject("BackgroundMusicPlayer");
            go.AddComponent<BackgroundMusicPlayer>();
            DontDestroyOnLoad(go);
        }

        /// <summary>피아노 자리(이 오브젝트)와 섬 음악 자리 둘(자식)을 만들고 타이틀 음악을 시작한다.</summary>
        private void Start()
        {
            piano = MakeVoice(gameObject);
            piano.source.clip = LoadPiano();
            piano.source.loop = true;
            for (int i = 0; i < decks.Length; i++)
            {
                var go = new GameObject("MusicDeck" + i);
                go.transform.SetParent(transform, false);
                decks[i] = MakeVoice(go);
            }

            current = piano;
            piano.level = piano.target = 1f;
            piano.started = true;
            ApplyVolumes();
            piano.source.Play();
        }

        private static Voice MakeVoice(GameObject go)
        {
            var voice = new Voice { source = go.AddComponent<AudioSource>() };
            voice.source.playOnAwake = false;
            voice.source.spatialBlend = 0f; // 플레이어 위치에 따라 좌우로 흐르면 안 된다
            voice.source.priority = 16;     // 효과음이 많을 때 음악이 끊기지 않게 한다
            voice.lowPass = go.AddComponent<AudioLowPassFilter>();
            voice.lowPass.cutoffFrequency = 22000f;
            return voice;
        }

        /// <summary>사용자가 넣은 피아노곡. 파일이 없으면 절차 합성곡으로 대체한다(사용자 지시로 남겨 둔 예비).</summary>
        private AudioClip LoadPiano()
        {
            var clip = Resources.Load<AudioClip>(MusicPath + PianoTrack);
            return clip != null ? clip : BackgroundMusicGenerator.CreateIslandTheme(loopDurationSeconds);
        }

        /// <summary>
        /// 분위기를 정하고 곡을 바꾼다. 설정 화면과 타이틀은 timeScale이 0이므로 전부 실제 시간으로 돈다.
        /// </summary>
        private void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            FindReferences(dt);

            // 씬을 다시 여는 동안에는 메뉴를 아직 못 찾는다. 그사이 게임 음악이 튀어나오지 않게 타이틀로 본다.
            bool inMenu = menu == null || menu.isMenuOpen;
            Mood wanted = inMenu ? Mood.Title : ReadMood(dt);
            if (wanted != mood)
                ChangeMood(wanted);

            if (mood != Mood.Title)
                KeepPlaying(dt);

            Fade(piano, dt);
            foreach (Voice deck in decks)
                Fade(deck, dt);
            muffle = Mathf.MoveTowards(muffle, UnderwaterAmbience.IsUnderwater ? 1f : 0f, dt / 0.6f);
            ApplyVolumes();
        }

        private void FindReferences(float dt)
        {
            findTimer -= dt;
            if (findTimer > 0f)
                return;
            findTimer = 0.25f;
            if (menu == null)
                menu = FindAnyObjectByType<MakeGame.UI.MainMenuController>();
            if (clock == null)
                clock = FindAnyObjectByType<SurvivalClock>();
            if (view == null)
                view = Camera.main;
        }

        /// <summary>지금 상황에 맞는 분위기. 위험이 폭풍보다, 폭풍이 시간대보다 앞선다.</summary>
        private Mood ReadMood(float dt)
        {
            if (ThreatNear(dt))
                return Mood.Danger;

            WeatherSystem weather = WeatherSystem.Active;
            bool pouring = weather != null && weather.RainIntensity01 >= StormRain;
            if (mood == Mood.Storm && pouring)
                return Mood.Storm;
            if (pouring && Time.unscaledTime - lastStormTime > stormMusicCooldown)
                return Mood.Storm;

            float t = clock != null ? clock.TimeOfDay01 : 0.5f;
            if ((t >= DuskStart && t < DuskEnd) || (t >= DawnStart && t < DawnEnd))
                return Mood.Dusk;
            return t >= DawnEnd && t < DuskStart ? Mood.Day : Mood.Night;
        }

        /// <summary>분위기가 바뀌었을 때 지금 곡을 끊을지, 끝까지 둘지 정한다.</summary>
        private void ChangeMood(Mood next)
        {
            Mood previous = mood;
            mood = next;
            if (previous == Mood.Storm)
                lastStormTime = Time.unscaledTime;

            switch (next)
            {
                case Mood.Title:
                    // 게임을 끝내고 타이틀로 돌아왔다. 처음부터 다시 튼다.
                    StopDecks(1.5f);
                    piano.source.Stop();
                    piano.source.loop = true;
                    piano.source.Play();
                    piano.started = true;
                    piano.level = 0f;
                    piano.fadeSeconds = 2f;
                    piano.target = 1f;
                    current = piano;
                    return;

                case Mood.Danger:
                    PlayNext(0.6f);
                    return;

                case Mood.Storm:
                    PlayNext(4f);
                    return;
            }

            if (previous == Mood.Title)
            {
                PlayNext(4f); // 게임을 막 시작했다. 첫 곡은 기다리지 않는다
            }
            else if (previous == Mood.Danger || previous == Mood.Storm)
            {
                FadeOutCurrent(previous == Mood.Danger ? 4f : 8f);
                silence = Random.Range(8f, 18f); // 긴장이 풀린 뒤 잠깐은 섬의 소리만 남긴다
            }
            else if (previous != Mood.Dusk)
            {
                // 낮→해질녘, 밤→새벽은 천천히 넘어간다. 해질녘 곡은 짧으니 끝까지 둔다.
                FadeOutCurrent(8f);
                silence = 6f;
            }
        }

        /// <summary>곡이 끝나면 쉬었다가 다음 곡을 튼다.</summary>
        private void KeepPlaying(float dt)
        {
            if (current != null)
            {
                // 막 튼 곡은 아직 읽는 중이라 재생 중이 아닌 것으로 나올 수 있다. 끝난 것으로 착각하지 않게 기다린다.
                if (current.source.isPlaying || Time.unscaledTime - startedAt < 5f)
                    return;
                current.level = current.target = 0f;
                current.started = false;
                current = null;
                silence = Random.Range(silenceSeconds.x, silenceSeconds.y);
            }

            silence -= dt;
            if (silence <= 0f)
                PlayNext(1.5f);
        }

        /// <summary>지금 분위기의 다음 곡을 비어 있는 자리에서 시작하고, 울리던 곡은 줄인다.</summary>
        private void PlayNext(float crossfade)
        {
            string[] list = Playlists[(int)mood];
            string track = list[nextTrack[(int)mood] % list.Length];
            nextTrack[(int)mood]++;

            AudioClip clip = track == PianoTrack ? piano.source.clip : Resources.Load<AudioClip>(MusicPath + track);
            if (clip == null)
            {
                silence = 5f; // 파일이 빠졌다. 잠시 뒤 목록의 다음 곡을 본다
                return;
            }

            Voice voice = track == PianoTrack ? piano : FreeDeck();
            if (voice != current)
                FadeOutCurrent(crossfade);
            voice.source.Stop();
            voice.source.clip = clip;
            voice.source.loop = track == DangerTrack;
            voice.source.Play();
            startedAt = Time.unscaledTime;
            voice.started = true;
            voice.level = 0f;
            voice.target = 1f;
            voice.fadeSeconds = Mathf.Max(0.3f, crossfade * 0.5f);
            current = voice;
        }

        /// <summary>쉬고 있거나 더 작게 울리는 자리.</summary>
        private Voice FreeDeck()
        {
            if (decks[0] == current)
                return decks[1];
            if (decks[1] == current)
                return decks[0];
            return decks[0].level <= decks[1].level ? decks[0] : decks[1];
        }

        private void FadeOutCurrent(float seconds)
        {
            if (current == null)
                return;
            current.target = 0f;
            current.fadeSeconds = Mathf.Max(0.3f, seconds);
            current = null;
        }

        private void StopDecks(float seconds)
        {
            foreach (Voice deck in decks)
            {
                deck.target = 0f;
                deck.fadeSeconds = seconds;
            }
        }

        /// <summary>페이드를 진행하고, 다 줄어든 곡은 멈춘다.</summary>
        private static void Fade(Voice voice, float dt)
        {
            if (!voice.started)
                return;
            voice.level = Mathf.MoveTowards(voice.level, voice.target, dt / voice.fadeSeconds);
            if (voice.target <= 0f && voice.level <= 0f)
            {
                voice.source.Stop();
                voice.started = false;
            }
        }

        /// <summary>
        /// 볼륨 슬라이더, 비, 동굴, 물속을 반영한다. 슬라이더는 AudioManager가 들고 있는 값을 매 프레임 읽으므로
        /// 설정 화면(timeScale 0)에서 움직여도 바로 바뀐다.
        /// </summary>
        private void ApplyVolumes()
        {
            float slider = AudioManager.Instance != null
                ? AudioManager.Instance.bgmVolume
                : Mathf.Clamp01(PlayerPrefs.GetFloat(BgmVolumePrefKey, 0.3f));

            float duck = 1f;
            if (mood == Mood.Day || mood == Mood.Dusk || mood == Mood.Night)
            {
                float rain = WeatherSystem.Active != null ? WeatherSystem.Active.RainIntensity01 : 0f;
                duck = Mathf.Lerp(1f, 0.6f, rain) * Mathf.Lerp(1f, 0.45f, IslandAmbience.CaveLevel);
            }
            duck *= Mathf.Lerp(1f, 0.65f, muffle);

            float cutoff = Mathf.Exp(Mathf.Lerp(Mathf.Log(22000f), Mathf.Log(700f), muffle));
            ApplyVoice(piano, slider * duck, cutoff);
            foreach (Voice deck in decks)
                ApplyVoice(deck, slider * duck, cutoff);
        }

        private void ApplyVoice(Voice voice, float volume, float cutoff)
        {
            // 소리 크기는 등감각 곡선(제곱근)으로 섞어야 겹치는 동안 가운데가 꺼지지 않는다.
            voice.source.volume = volume * musicVolumeScale * Mathf.Sqrt(voice.level);
            voice.lowPass.cutoffFrequency = cutoff;
            voice.lowPass.enabled = cutoff < 21000f;
        }

        // ── 위험 판정 ────────────────────────────────────────────────────────────

        /// <summary>
        /// 곰이 쫓아오거나 보스가 가까이 있는지. 곰은 내부 상태를 읽지 않고 "달리고 있는가"로
        /// 본다. 생물 코드를 건드리지 않아도 되고, 가만히 있는 곰 옆을 지나갈 때는 음악이 바뀌지 않는다.
        /// </summary>
        private bool ThreatNear(float dt)
        {
            // 멈춘 화면(설정, 게임 오버, 엔딩)에서 북소리가 끝없이 울리지 않게 한다.
            bool paused = Time.timeScale <= 0f;
            threatHold -= dt;
            threatListTimer -= dt;
            threatScanTimer -= dt;
            if (paused || view == null || threatScanTimer > 0f)
                return threatHold > 0f;

            float sinceScan = Time.time - lastScanTime;
            lastScanTime = Time.time;
            threatScanTimer = ThreatScanSeconds;
            if (threatListTimer <= 0f)
            {
                threatListTimer = ThreatListSeconds;
                RebuildThreats();
            }

            Vector3 here = view.transform.position;
            for (int i = 0; i < threats.Count; i++)
            {
                Threat threat = threats[i];
                if (threat.hazard == null || !threat.hazard.isActiveAndEnabled || !threat.hazard.IsActive)
                    continue;
                Vector3 position = threat.hazard.transform.position;
                float distance = Vector3.Distance(here, position);
                float speed = Vector3.Distance(position, threat.lastPosition) / Mathf.Max(0.01f, sinceScan);
                // 곰은 멈춰서 앞발을 휘두르므로, 이미 쫓기는 중이면 가까이 있는 것만으로 이어진다.
                bool close = threat.boss
                    ? distance < bossThreatDistance
                    : distance < bearThreatDistance && (speed > ChaseSpeed || (distance < 6f && threatHold > 0f));
                threat.lastPosition = position;
                threats[i] = threat;
                if (close)
                    threatHold = ThreatHoldSeconds;
            }
            return threatHold > 0f;
        }

        private void RebuildThreats()
        {
            threats.Clear();
            foreach (HazardSource hazard in FindObjectsByType<HazardSource>(FindObjectsInactive.Exclude))
            {
                bool boss = hazard.GetComponent<BossCreature>() != null;
                if (!boss && (hazard.hazardType != HazardType.Bear || hazard.isBearCub))
                    continue;
                threats.Add(new Threat
                {
                    hazard = hazard,
                    boss = boss,
                    lastPosition = hazard.transform.position,
                });
            }
        }
    }
}
