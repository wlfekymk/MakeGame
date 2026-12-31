using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace MakeGame.Systems
{
    /// <summary>
    /// 모닥불(Campfire)에 붙어 불꽃/연기/불빛을 켜고 끄는 시각 전용 컴포넌트 (B4-11).
    ///
    /// 왜 Campfire.cs 안에 직접 넣지 않았나: Campfire는 연료·조리·저장 같은 게임플레이 상태를 다루는
    /// 클래스다. 거기에 파티클과 조명 코드를 섞으면 이후 밸런스 수정 때마다 시각 코드를 함께 읽어야
    /// 하고, 반대로 이펙트를 손볼 때 게임플레이 로직을 건드릴 위험이 생긴다. 이 컴포넌트는
    /// Campfire.isLit을 "읽기만" 하고 아무 것도 되돌려 쓰지 않으므로, 통째로 삭제해도 게임플레이는
    /// 100% 동일하게 동작한다(시각 전용 코드의 기준선).
    ///
    /// 프리팹(.prefab)을 편집하지 않고도 붙는 이유: Campfire.Awake가 EnsureAttached를 한 번 호출한다.
    /// 씬 배치·아이템 설치·세이브 복원 어느 경로로 생성되든 Awake는 반드시 지나가므로 누락이 없다.
    /// </summary>
    public class CampfireEffect : MonoBehaviour
    {
        [Tooltip("불꽃/연기/불빛을 모닥불 원점 기준 어디에 놓을지 (장작 더미 위쪽)")]
        public Vector3 flameLocalOffset = new Vector3(0f, 0.3f, 0f);

        [Tooltip("모닥불 불빛이 닿는 반경(m). 밤에 '여기가 안전지대'라는 신호가 닿는 거리다")]
        public float lightRange = 9f;

        [Tooltip("밤이나 굴 속에서 불빛이 닿는 반경(m)")]
        public float nightLightRange = 15f; // 그림자를 그릴 물체 수가 이 거리로 정해진다. 20m에서는 그림자가 1.27ms였다

        [Tooltip("밤이나 굴 속에서의 기준 밝기. 낮에는 햇빛에 묻히므로 lightIntensity를 쓴다")]
        public float nightLightIntensity = 11f;

        [Tooltip("이 거리(m) 안에서 가장 가까운 모닥불 하나만 그림자를 드리운다")]
        public float shadowDistance = 11f;

        [Tooltip("모닥불 불빛의 기준 밝기 (실제 밝기는 이 값 주변에서 흔들린다)")]
        public float lightIntensity = 1.6f;

        private Campfire campfire;
        private ParticleSystem flame;
        private ParticleSystem smoke;
        private Light fireLight;
        private AudioSource crackle;
        private bool lastLitState;
        private ParticleSystem glow;
        private Vector3 lightRestPosition;
        private float darkness;
        private bool castsShadow;

        // 그림자를 맡을 불을 고르려면 켜진 불을 모두 알아야 한다.
        private static readonly List<CampfireEffect> Burning = new List<CampfireEffect>();
        private static float nextShadowPick;

        /// <summary>도메인 리로드를 끈 플레이에서 지난 실행의 목록이 남지 않게 비운다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Burning.Clear();
            nextShadowPick = 0f;
        }

        /// <summary>
        /// 대상 오브젝트에 이 컴포넌트가 없으면 붙이고, 이미 있으면 그것을 그대로 돌려준다.
        /// 세이브 복원처럼 같은 오브젝트에 대해 초기화가 두 번 일어날 수 있는 경로가 있어,
        /// 중복으로 불꽃이 두 겹 생기지 않도록 반드시 이 진입점을 거치게 한다.
        /// </summary>
        public static CampfireEffect EnsureAttached(GameObject target)
        {
            if (target == null)
                return null;

            var existing = target.GetComponent<CampfireEffect>();
            if (existing != null)
                return existing;

            return target.AddComponent<CampfireEffect>();
        }

        /// <summary>파티클/조명을 만들어 두고, 처음에는 꺼진 상태로 시작한다.</summary>
        private void Awake()
        {
            campfire = GetComponent<Campfire>();
            BuildVisuals();
            ApplyLitState(campfire != null && campfire.isLit, true);
        }

        /// <summary>불꽃 파티클·연기 파티클·점광원을 자식으로 만든다.</summary>
        private void BuildVisuals()
        {
            flame = EffectBuilder.CreateCampfireFlame(transform, flameLocalOffset);
            glow = EffectBuilder.CreateCampfireGlow(transform, flameLocalOffset + new Vector3(0f, 0.5f, 0f));
            smoke = EffectBuilder.CreateCampfireSmoke(transform, flameLocalOffset + new Vector3(0f, 0.35f, 0f));

            var lightGo = new GameObject("CampfireLight");
            lightGo.transform.SetParent(transform, false);
            // 장작보다 위에 두어야 바닥이 넓게 물들고, 장작과 돌 테두리의 그림자가 둘레를 가리지 않는다.
            lightRestPosition = flameLocalOffset + new Vector3(0f, 0.65f, 0f);
            lightGo.transform.localPosition = lightRestPosition;

            fireLight = lightGo.AddComponent<Light>();
            fireLight.type = LightType.Point;
            fireLight.color = EffectBuilder.FoodOrange; // 팔레트 Food Orange #D98C33
            fireLight.range = lightRange;
            fireLight.intensity = lightIntensity;
            fireLight.shadows = LightShadows.None; // 가장 가까운 불 하나만 PickShadowCaster가 켠다
            fireLight.shadowNearPlane = 0.7f; // 장작 더미와 돌 테두리는 그림자를 만들지 않게 건너뛴다
            fireLight.shadowStrength = 0.85f;
            var lightData = lightGo.AddComponent<UniversalAdditionalLightData>();
            lightData.additionalLightsShadowResolutionTier =
                UniversalAdditionalLightData.AdditionalLightsShadowResolutionTierLow;
            // 불꽃이 일렁이며 그림자도 흔들리므로 낮은 해상도와 네 번 읽는 흐림으로 충분하다. 여섯 방향을 매번 새로 그린다.
            lightData.softShadowQuality = SoftShadowQuality.Low;
            fireLight.enabled = false;

            BuildSound();
        }

        /// <summary>장작 타는 소리. 가까이 가야 들리도록 불 자리에서 나는 3D 소리로 붙인다. 파일이 없으면 조용하다.</summary>
        private void BuildSound()
        {
            var clip = Resources.Load<AudioClip>("Audio/Ambience/campfire");
            if (clip == null)
                return;

            var soundGo = new GameObject("CampfireSound");
            soundGo.transform.SetParent(transform, false);
            soundGo.transform.localPosition = flameLocalOffset;
            crackle = soundGo.AddComponent<AudioSource>();
            crackle.clip = clip;
            crackle.loop = true;
            crackle.playOnAwake = false;
            crackle.spatialBlend = 1f;
            crackle.dopplerLevel = 0f;
            crackle.rolloffMode = AudioRolloffMode.Linear;
            crackle.minDistance = 1.2f;
            crackle.maxDistance = 14f;
        }

        /// <summary>
        /// 점화 상태가 바뀌는 순간에만 파티클을 켜고 끄고, 켜져 있는 동안에는 불빛을 미세하게 흔든다.
        /// 매 프레임 Play/Stop을 호출하면 파티클이 계속 초기화되므로 반드시 상태 변화 시에만 전환한다.
        /// </summary>
        private void Update()
        {
            bool lit = campfire != null && campfire.isLit;
            if (lit != lastLitState)
                ApplyLitState(lit, false);

            if (lit && crackle != null)
                crackle.volume = 0.55f * (AudioManager.Instance != null ? AudioManager.Instance.sfxVolume : 0.7f);

            if (lit && fireLight != null)
            {
                // 일정한 밝기의 점광원은 형광등처럼 보인다. PerlinNoise로 부드럽게 흔들어 불꽃이
                // 살아 있는 것처럼 만든다(Random을 쓰면 프레임마다 튀어 오히려 거슬린다).
                float flicker = 0.85f + Mathf.PerlinNoise(Time.time * 5.5f, 0f) * 0.3f;
                // 해가 지면 불빛이 멀리까지 번진다. 굴 속은 낮에도 어두우므로 밤처럼 다룬다.
                float target = CaveVolume.At(transform.position) != null ? 1f : 1f - DayNightCycle.RainDaylight01;
                darkness = Mathf.MoveTowards(darkness, target, Time.deltaTime * 0.5f);
                fireLight.range = Mathf.Lerp(lightRange, nightLightRange, darkness);
                fireLight.intensity = Mathf.Lerp(lightIntensity, nightLightIntensity, darkness) * flicker;

                // 불빛이 나오는 자리도 조금씩 흔들려야 그림자가 일렁인다.
                float sway = Time.time * 2.3f;
                fireLight.transform.localPosition = lightRestPosition + new Vector3(
                    Mathf.PerlinNoise(sway, 3.1f) - 0.5f,
                    (Mathf.PerlinNoise(sway, 7.7f) - 0.5f) * 0.6f,
                    Mathf.PerlinNoise(sway, 11.3f) - 0.5f) * 0.10f;

                SetGlow(darkness > 0.35f);
                PickShadowCaster();
                fireLight.shadows = castsShadow ? LightShadows.Soft : LightShadows.None;
            }
        }

        /// <summary>빛무리를 켜고 끈다. 낮에는 하늘보다 탁한 얼룩으로 보이므로 어두울 때만 켠다.</summary>
        private void SetGlow(bool on)
        {
            if (glow == null || glow.isEmitting == on)
                return;
            if (on)
                glow.Play();
            else
                glow.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        /// <summary>
        /// 점광원 그림자는 여섯 방향을 그려야 해서 비싸다. 0.5초마다 카메라에서 가장 가까운 불 하나에만
        /// 그림자를 맡긴다. 낮에는 불빛이 햇빛에 묻히므로 아무 불에도 맡기지 않는다.
        /// </summary>
        private static void PickShadowCaster()
        {
            if (Time.unscaledTime < nextShadowPick && nextShadowPick - Time.unscaledTime < 1f)
                return;
            nextShadowPick = Time.unscaledTime + 0.5f;

            Camera camera = Camera.main;
            CampfireEffect nearest = null;
            float best = float.MaxValue;
            foreach (CampfireEffect fire in Burning)
            {
                fire.castsShadow = false;
                if (camera == null || fire.darkness < 0.5f)
                    continue;
                float distance = Vector3.Distance(camera.transform.position, fire.transform.position);
                if (distance < fire.shadowDistance && distance < best)
                {
                    best = distance;
                    nearest = fire;
                }
            }

            if (nearest != null)
                nearest.castsShadow = true;
        }

        /// <summary>꺼지거나 사라지는 불을 그림자 후보에서 뺀다.</summary>
        private void OnDisable()
        {
            Burning.Remove(this);
        }

        /// <summary>다시 켜진 오브젝트의 불이 타고 있으면 그림자 후보로 되돌린다.</summary>
        private void OnEnable()
        {
            if (lastLitState && !Burning.Contains(this))
                Burning.Add(this);
        }

        /// <summary>불이 켜졌/꺼졌을 때 파티클과 조명을 한꺼번에 전환한다.</summary>
        private void ApplyLitState(bool lit, bool immediate)
        {
            lastLitState = lit;

            Burning.Remove(this);
            if (lit)
                Burning.Add(this);
            else
                SetGlow(false);
            castsShadow = false;

            if (flame != null)
            {
                if (lit)
                    flame.Play();
                else
                    flame.Stop(true, immediate
                        ? ParticleSystemStopBehavior.StopEmittingAndClear
                        : ParticleSystemStopBehavior.StopEmitting); // 이미 떠 있는 불티는 자연스럽게 사그라들게 둔다
            }

            if (smoke != null)
            {
                if (lit)
                    smoke.Play();
                else
                    smoke.Stop(true, immediate
                        ? ParticleSystemStopBehavior.StopEmittingAndClear
                        : ParticleSystemStopBehavior.StopEmitting);
            }

            if (crackle != null)
            {
                if (lit)
                {
                    if (crackle.clip.loadState == AudioDataLoadState.Loaded)
                        crackle.time = Random.value * crackle.clip.length * 0.9f; // 모닥불 여럿이 똑같이 튀지 않게 한다
                    crackle.Play();
                }
                else
                {
                    crackle.Stop();
                }
            }

            if (fireLight != null)
            {
                fireLight.enabled = lit;
                fireLight.intensity = lightIntensity;
            }
        }
    }
}
