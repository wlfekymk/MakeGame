using System.Collections;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>전투 효과음의 종류.</summary>
    public enum CombatSound
    {
        SwingLight, SwingHeavy, HitFlesh, HitBlade, HitChop, HitShell, HitWood, HitGround,
        Hurt, Evade, Charged, Hiss, Clack, Shout, Growl, BossRoar, WaterRush, Buzz, BodyFall, Rustle,
        Count
    }

    /// <summary>
    /// 전투 효과음을 만들고 들려준다. 다른 효과음처럼 코드로 소리를 만들어 외부 파일이 없다.
    /// 내 손에서 나는 소리는 귀에 바로, 적의 소리는 적이 있는 자리에서 들려 방향을 알 수 있다.
    /// 같은 소리가 되풀이되어 들리지 않도록 매번 높이를 조금씩 바꾼다.
    /// </summary>
    public class CombatSounds : MonoBehaviour
    {
        private const int Rate = 44100;
        private const int VoiceCount = 10;

        private static CombatSounds instance;
        private readonly AudioClip[] clips = new AudioClip[(int)CombatSound.Count];
        private readonly AudioSource[] voices = new AudioSource[VoiceCount];
        private int nextVoice;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (instance != null)
                return;
            var go = new GameObject("CombatSounds");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<CombatSounds>();
        }

        private void Awake()
        {
            for (int i = 0; i < voices.Length; i++)
            {
                var child = new GameObject("Voice" + i);
                child.transform.SetParent(transform, false);
                AudioSource source = child.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.rolloffMode = AudioRolloffMode.Linear;
                source.minDistance = 3f;
                source.maxDistance = 45f;
                source.dopplerLevel = 0f;
                voices[i] = source;
            }
        }

        /// <summary>한 프레임에 하나씩 미리 만들어 첫 공격에서 멈칫하지 않게 한다.</summary>
        private IEnumerator Start()
        {
            for (int i = 0; i < clips.Length; i++)
            {
                EnsureClip((CombatSound)i);
                yield return null;
            }
        }

        /// <summary>내 귀에 바로 들리는 소리.</summary>
        public static void Play(CombatSound sound, float volume = 1f, float pitch = 1f)
        {
            if (instance != null)
                instance.PlayVoice(sound, Vector3.zero, false, volume, pitch);
        }

        /// <summary>월드의 한 자리에서 나는 소리.</summary>
        public static void PlayAt(CombatSound sound, Vector3 position, float volume = 1f, float pitch = 1f)
        {
            if (instance != null)
                instance.PlayVoice(sound, position, true, volume, pitch);
        }

        private void PlayVoice(CombatSound sound, Vector3 position, bool spatial, float volume, float pitch)
        {
            AudioSource voice = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Length;
            if (voice == null)
                return;

            voice.Stop();
            voice.transform.position = position;
            voice.spatialBlend = spatial ? 1f : 0f;
            voice.clip = EnsureClip(sound);
            voice.volume = volume * (AudioManager.Instance != null ? AudioManager.Instance.sfxVolume : 0.7f);
            voice.pitch = pitch * Random.Range(0.93f, 1.07f);
            voice.Play();
        }

        private AudioClip EnsureClip(CombatSound sound)
        {
            int index = (int)sound;
            if (clips[index] == null)
            {
                float[] samples = CombatSynth.Render(sound, Rate);
                clips[index] = AudioClip.Create("Combat_" + sound, samples.Length, 1, Rate, false);
                clips[index].SetData(samples, 0);
            }
            return clips[index];
        }
    }

    /// <summary>전투 소리의 파형을 계산한다. Unity 없이도 돌려 들어볼 수 있게 재생과 나눠 두었다.</summary>
    public static class CombatSynth
    {
        /// <summary>소리 하나를 -1~1 표본으로 만든다. 같은 종류는 늘 같은 파형이다.</summary>
        public static float[] Render(CombatSound sound, int rate)
        {
            var s = new Voice(rate, 1701 + (int)sound * 97);
            switch (sound)
            {
                case CombatSound.SwingLight:
                    s.Length(0.20f); s.Whoosh(700f, 2600f, 0.45f, 1f); return s.Finish(0.40f);
                case CombatSound.SwingHeavy:
                    s.Length(0.34f); s.Whoosh(320f, 1500f, 0.5f, 1f); s.Thump(0.10f, 90f, 60f, 0.12f, 0.25f); return s.Finish(0.55f);
                case CombatSound.HitFlesh:
                    s.Length(0.22f); s.Thump(0f, 150f, 55f, 0.10f, 1f); s.Noise(0f, 900f, 0.030f, 0.7f); return s.Finish(0.80f);
                case CombatSound.HitBlade:
                    s.Length(0.24f); s.Noise(0f, 3800f, 0.045f, 0.8f); s.Thump(0.005f, 170f, 65f, 0.09f, 0.8f);
                    s.Noise(0.035f, 1400f, 0.07f, 0.35f); return s.Finish(0.75f);
                case CombatSound.HitChop:
                    s.Length(0.30f); s.Thump(0f, 125f, 42f, 0.14f, 1f); s.Noise(0f, 1500f, 0.05f, 0.9f);
                    s.Noise(0.02f, 500f, 0.10f, 0.5f); return s.Finish(0.88f);
                case CombatSound.HitShell:
                    s.Length(0.26f); s.Ring(1180f, 0.05f, 0.7f); s.Ring(1930f, 0.03f, 0.5f); s.Noise(0f, 2500f, 0.012f, 0.8f);
                    s.Thump(0f, 210f, 120f, 0.05f, 0.5f); return s.Finish(0.70f);
                case CombatSound.HitWood:
                    s.Length(0.22f); s.Ring(310f, 0.05f, 0.8f); s.Ring(540f, 0.03f, 0.5f); s.Noise(0f, 1600f, 0.015f, 0.8f); return s.Finish(0.65f);
                case CombatSound.HitGround:
                    s.Length(0.22f); s.Thump(0f, 110f, 60f, 0.06f, 0.8f); s.Noise(0f, 700f, 0.07f, 0.7f); return s.Finish(0.55f);
                case CombatSound.Hurt:
                    s.Length(0.34f); s.Thump(0f, 100f, 38f, 0.18f, 1f); s.Noise(0f, 600f, 0.06f, 0.6f); return s.Finish(0.88f);
                case CombatSound.Evade:
                    s.Length(0.30f); s.Whoosh(250f, 900f, 0.35f, 1f); return s.Finish(0.45f);
                case CombatSound.Charged:
                    s.Length(0.16f); s.Ring(620f, 0.05f, 0.5f); s.Ring(930f, 0.04f, 0.3f); return s.Finish(0.22f);
                case CombatSound.Hiss:
                    s.Length(0.75f); s.Breath(5200f, 0.10f, 0.35f, 1f, 0f); return s.Finish(0.45f);
                case CombatSound.Clack:
                    s.Length(0.34f);
                    for (int i = 0; i < 3; i++)
                    {
                        s.RingAt(i * 0.095f, 900f + i * 60f, 0.022f, 0.8f);
                        s.Noise(i * 0.095f, 2400f, 0.010f, 0.7f);
                    }
                    return s.Finish(0.60f);
                case CombatSound.Shout:
                    s.Length(0.55f); s.Throat(150f, 230f, 120f, 760f, 1150f, 0.35f); return s.Finish(0.70f);
                case CombatSound.Growl:
                    s.Length(0.80f); s.Throat(62f, 74f, 48f, 420f, 800f, 0.6f); return s.Finish(0.75f);
                case CombatSound.BossRoar:
                    s.Length(1.70f); s.Throat(46f, 58f, 30f, 240f, 520f, 0.5f); s.Breath(380f, 0.25f, 0.9f, 0.5f, 7f); return s.Finish(0.90f);
                case CombatSound.WaterRush:
                    s.Length(0.55f); s.Breath(650f, 0.08f, 0.30f, 1f, 23f); return s.Finish(0.55f);
                case CombatSound.Buzz:
                    s.Length(0.45f); s.Throat(205f, 235f, 190f, 900f, 2300f, 0.2f); return s.Finish(0.35f);
                case CombatSound.Rustle:
                    // 풀숲을 스치는 걸음 세 번.
                    s.Length(0.75f); s.Noise(0f, 3000f, 0.045f, 0.6f); s.Noise(0.17f, 4200f, 0.070f, 1f);
                    s.Noise(0.24f, 2400f, 0.050f, 0.5f); s.Noise(0.43f, 3400f, 0.085f, 0.7f); return s.Finish(0.55f);
                default:
                    s.Length(0.45f); s.Thump(0f, 80f, 34f, 0.20f, 1f); s.Noise(0.01f, 450f, 0.12f, 0.5f); return s.Finish(0.80f);
            }
        }

        /// <summary>소리 하나를 쌓아 올리는 작은 합성기.</summary>
        private sealed class Voice
        {
            private readonly int rate;
            private readonly System.Random rng;
            private float[] data;

            public Voice(int rate, int seed)
            {
                this.rate = rate;
                rng = new System.Random(seed);
            }

            public void Length(float seconds) => data = new float[(int)(seconds * rate)];

            private float White() => (float)(rng.NextDouble() * 2.0 - 1.0);

            /// <summary>빠르게 낮아지는 북 같은 울림.</summary>
            public void Thump(float at, float from, float to, float decay, float gain)
            {
                float phase = 0f;
                for (int i = (int)(at * rate); i < data.Length; i++)
                {
                    float t = i / (float)rate - at;
                    phase += Mathf.Lerp(to, from, Mathf.Exp(-t * 22f)) / rate;
                    data[i] += Mathf.Sin(phase * Mathf.PI * 2f) * Mathf.Exp(-t / decay * 2.3f) * Mathf.Min(1f, t * 900f) * gain;
                }
            }

            /// <summary>짧은 거친 소리. cutoff보다 높은 소리는 줄인다.</summary>
            public void Noise(float at, float cutoff, float decay, float gain)
            {
                float low = 0f, k = 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / rate);
                float makeup = Mathf.Sqrt((2f - k) / k) * 0.5f;
                for (int i = (int)(at * rate); i < data.Length; i++)
                {
                    float t = i / (float)rate - at;
                    low += (White() - low) * k;
                    data[i] += low * makeup * Mathf.Exp(-t / decay) * gain;
                }
            }

            public void Ring(float frequency, float decay, float gain) => RingAt(0f, frequency, decay, gain);

            /// <summary>딱딱한 것이 울리는 소리.</summary>
            public void RingAt(float at, float frequency, float decay, float gain)
            {
                for (int i = (int)(at * rate); i < data.Length; i++)
                {
                    float t = i / (float)rate - at;
                    data[i] += Mathf.Sin(t * frequency * Mathf.PI * 2f) * Mathf.Exp(-t / decay) * Mathf.Min(1f, t * 1500f) * gain;
                }
            }

            /// <summary>공기를 가르는 소리. 가운데(peak)에서 가장 빠르고 높다.</summary>
            public void Whoosh(float low, float high, float peak, float gain)
            {
                float band = 0f, held = 0f;
                for (int i = 0; i < data.Length; i++)
                {
                    float t = i / (float)data.Length;
                    float rise = t < peak ? t / peak : (1f - t) / (1f - peak);
                    float f = 2f * Mathf.Sin(Mathf.PI * Mathf.Lerp(low, high, rise * rise) / rate);
                    held += f * band;
                    float highpass = White() - held - 0.55f * band;
                    band += f * highpass;
                    data[i] += band * rise * rise * gain;
                }
            }

            /// <summary>숨이나 물처럼 길게 이어지는 거친 소리. flutter는 초당 떨림 수다.</summary>
            public void Breath(float centre, float attack, float hold, float gain, float flutter)
            {
                float band = 0f, held = 0f, f = 2f * Mathf.Sin(Mathf.PI * centre / rate);
                float total = data.Length / (float)rate;
                for (int i = 0; i < data.Length; i++)
                {
                    float t = i / (float)rate;
                    float envelope = Mathf.Min(1f, t / attack) * (t < hold ? 1f : Mathf.Max(0f, 1f - (t - hold) / (total - hold)));
                    held += f * band;
                    band += f * (White() - held - 0.8f * band);
                    float shake = flutter > 0f ? 0.7f + 0.3f * Mathf.Sin(t * flutter * Mathf.PI * 2f) : 1f;
                    data[i] += band * envelope * shake * gain;
                }
            }

            /// <summary>목에서 나는 소리. 톱니파를 두 공명으로 거르고 거친 숨을 섞는다.</summary>
            public void Throat(float from, float middle, float to, float formantA, float formantB, float rough)
            {
                float phase = 0f, bandA = 0f, lowA = 0f, bandB = 0f, lowB = 0f, wobble = 0f;
                float fa = 2f * Mathf.Sin(Mathf.PI * formantA / rate), fb = 2f * Mathf.Sin(Mathf.PI * formantB / rate);
                for (int i = 0; i < data.Length; i++)
                {
                    float t = i / (float)data.Length;
                    float pitch = t < 0.3f ? Mathf.Lerp(from, middle, t / 0.3f) : Mathf.Lerp(middle, to, (t - 0.3f) / 0.7f);
                    wobble += (White() - wobble) * 0.004f;
                    phase = Mathf.Repeat(phase + pitch * (1f + wobble * rough * 3f) / rate, 1f);
                    float source = (phase * 2f - 1f) * (1f - rough * 0.4f) + White() * rough * 0.5f;
                    lowA += fa * bandA;
                    bandA += fa * (source - lowA - 0.35f * bandA);
                    lowB += fb * bandB;
                    bandB += fb * (source - lowB - 0.35f * bandB);
                    float envelope = Mathf.Min(1f, t * 14f) * Mathf.Pow(1f - t, 0.8f);
                    data[i] += (bandA + bandB * 0.6f) * envelope;
                }
            }

            /// <summary>가장 큰 곳을 peak에 맞추고 끝을 부드럽게 닫는다.</summary>
            public float[] Finish(float peak)
            {
                float max = 0.0001f;
                int fade = Mathf.Min(data.Length, rate / 100);
                for (int i = 0; i < fade; i++)
                    data[data.Length - 1 - i] *= i / (float)fade;
                foreach (float v in data)
                    max = Mathf.Max(max, Mathf.Abs(v));
                for (int i = 0; i < data.Length; i++)
                    data[i] *= peak / max;
                return data;
            }
        }
    }
}
