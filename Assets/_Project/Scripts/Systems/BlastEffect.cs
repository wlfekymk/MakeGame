using UnityEngine;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 다이너마이트 폭발의 겉모습. 섬광, 불덩이, 불티, 흙덩이, 바닥을 훑는 먼지, 피어오르는 연기, 빛과 화면 흔들림을
    /// 차례로 내고 스스로 사라진다. 피해와 채집 같은 규칙은 DynamiteSystem.Explode가 맡는다.
    /// 텍스처와 입자 도우미는 불시착 오프닝(OpeningEffects)의 것을 나눠 쓴다.
    /// </summary>
    public class BlastEffect : MonoBehaviour
    {
        private const float LifeSeconds = 6.5f;
        private const float SmokeDelay = 0.14f;    // 연기가 먼저 나오면 불덩이를 가린다
        // 한낮은 햇빛이 세서 60이면 되고, 어두운 밤에는 눈에 띄게 세야 둘레의 땅과 나무가 물든다. 굴은 노출을 이미 올려 두었다.
        private const float LightPeak = 60f, NightLightPeak = 130f, CaveLightPeak = 30f;
        private const float DayFlash = 1f, NightFlash = 0.58f, CaveFlash = 0.33f; // 노출 0.6EV에 곱해 0.6, 0.35, 0.2EV
        private const float LightFade = 2.6f;      // 클수록 빛이 빨리 준다
        private const float LightHoldUntil = 0.55f, LightOffAt = 1.1f; // 불덩이가 사라질 때 빛도 함께 꺼진다
        private const float FlashSeconds = 0.18f;
        private const float FlashReach = 25f;      // 이보다 먼 폭발은 화면을 번쩍이게 하지 않는다
        private const float ShakeNear = 7f, ShakeFar = 32f;
        private const float ShakeSeconds = 0.75f;

        private static Material blend;   // 연기와 먼지
        private static Material clod;    // 흙덩이. 작아서 땅 가까이에서도 흐려지지 않게 한다
        private static Material flame;
        private static Material glow;
        private static Material spark;
        private static float flashUntil;
        private static float flashStrength;

        private ParticleSystem smoke;
        private Light lamp;
        private float peak;
        private float fire = 1f; // 빛을 더하는 불의 세기. 어두운 곳에서는 겹친 불이 하얗게 날아가므로 줄인다
        private float shade; // 먼지와 연기는 빛을 받지 않는 재질이라, 밤과 굴 안에서는 색을 직접 어둡게 한다
        private float age;
        private bool smoked;

        /// <summary>폭발 섬광이 화면 밝기에 더할 세기(0~1). AtmospherePostFX가 노출에 쓴다.</summary>
        public static float Flash01 => flashStrength * Mathf.Clamp01((flashUntil - Time.time) / FlashSeconds);

        /// <summary>도메인 리로드를 끈 플레이 모드에서 이전 실행의 재질과 섬광이 남지 않게 한다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            blend = clod = flame = glow = spark = null;
            flashUntil = flashStrength = 0f;
        }

        /// <summary>폭발 하나를 보여 준다. 물속이면 불과 먼지 대신 거품과 물안개를 낸다.</summary>
        public static void Play(Vector3 center)
        {
            EnsureMaterials();
            var go = new GameObject("BlastEffect");
            go.transform.position = center;
            var effect = go.AddComponent<BlastEffect>();
            effect.shade = Mathf.Lerp(0.2f, 1f, DayNightCycle.RainDaylight01) * Mathf.Lerp(1f, 0.35f, IslandAmbience.CaveLevel);
            effect.fire = Mathf.Lerp(Mathf.Lerp(0.4f, 1f, DayNightCycle.RainDaylight01), 0.4f, IslandAmbience.CaveLevel);
            bool underwater = center.y < SpawnLandPlacement.ResolveSeaLevel() - 0.3f;
            if (underwater)
                effect.BurstUnderwater();
            else
                effect.BurstOnLand();
            effect.AddLamp(underwater);
            effect.ShakeCamera(underwater);
            Destroy(go, LifeSeconds);
        }

        /// <summary>
        /// 재질을 한 번만 만든다. 빛을 더하는 불(glow)은 밝은 모래 위에서 묻히므로, 뒤를 가리는 불(flame)을 함께 쓴다.
        /// </summary>
        private static void EnsureMaterials()
        {
            if (blend != null && clod != null && flame != null && glow != null && spark != null)
                return;
            Texture2D puff = OpeningEffects.BakePuff();
            blend = MakeMaterial(puff, false, 1f, 2f);
            clod = MakeMaterial(puff, false, 1f, 0.1f);
            flame = MakeMaterial(puff, false, 2.2f, 2f);
            glow = MakeMaterial(puff, true, 2.4f, 2f);
            spark = MakeMaterial(puff, true, 2.4f, 0.1f);
        }

        /// <summary>
        /// 땅과 만나는 자리가 부드러운 재질(MGBlast)을 만든다. 셰이더를 못 쓰면 오프닝의 입자 재질로 대신한다.
        /// 입자 색은 1에서 잘리므로 밝기는 재질 색으로 올린다(OpeningEffects와 같은 이유로 SetVector).
        /// </summary>
        private static Material MakeMaterial(Texture2D puff, bool additive, float brightness, float softDistance)
        {
            Material material = OpeningEffects.MakeMaterial(puff, additive);
            var shader = Resources.Load<Shader>("Shaders/MGBlast");
            if (shader != null && shader.isSupported)
            {
                material.shader = shader;
                material.SetTexture("_BaseMap", puff);
                material.SetFloat("_DstBlend", (float)(additive ? UnityEngine.Rendering.BlendMode.One
                    : UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha));
                material.SetFloat("_SoftDistance", softDistance);
                material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            material.SetVector("_BaseColor", new Vector4(brightness, brightness, brightness, 1f));
            return material;
        }

        /// <summary>땅 위의 폭발. 연기는 여기서 준비만 하고 조금 뒤에 뿜는다.</summary>
        private void BurstOnLand()
        {
            ParticleSystem flash = Create("Flash", glow, 4, 0f, 0.10f, 0.17f, 5f, 7.5f,
                new Color(1f, 0.74f, 0.40f, 0.8f), new Color(1f, 0.60f, 0.26f, 0.7f), 0.6f, 1.3f, 0f, 0.1f, 1f);
            flash.Emit(3);

            ParticleSystem fire = Create("Fire", flame, 40, 9f, 0.35f, 0.75f, 1.3f, 2.6f,
                new Color(1f, 0.52f, 0.14f, 1f), new Color(0.92f, 0.25f, 0.05f, 0.95f), 0.55f, 1.6f, 0f, 0.7f, 2.5f);
            fire.GetComponent<ParticleSystemRenderer>().sortingFudge = -20f; // 연기보다 앞에 그린다
            fire.Emit(34);

            ParticleSystem core = Create("Core", glow, 16, 5f, 0.22f, 0.45f, 1.4f, 2.6f,
                new Color(1f, 0.55f, 0.18f, 0.7f), new Color(1f, 0.38f, 0.09f, 0.6f), 0.6f, 1.4f, 0f, 0.5f, 2.5f);
            core.Emit(10);

            ParticleSystem sparks = Create("Sparks", spark, 80, 20f, 0.5f, 1.3f, 0.10f, 0.24f,
                new Color(1f, 0.62f, 0.24f, 1f), new Color(1f, 0.36f, 0.08f, 1f), 1f, 0.3f, 1.2f, 0.4f, 0f);
            var streak = sparks.GetComponent<ParticleSystemRenderer>();
            streak.renderMode = ParticleSystemRenderMode.Stretch;
            streak.velocityScale = 0.05f;
            streak.lengthScale = 1.5f;
            sparks.Emit(70);

            ParticleSystem clods = Create("Clods", clod, 50, 16f, 0.9f, 1.7f, 0.10f, 0.32f,
                new Color(0.34f, 0.25f, 0.17f, 1f), new Color(0.20f, 0.15f, 0.11f, 1f), 1f, 0.8f, 1.6f, 0.4f, 0f);
            AimUp(clods, 0.5f, 38f);
            clods.Emit(45);

            ParticleSystem dust = Create("Dust", blend, 60, 15f, 1.1f, 2.6f, 1.2f, 2.4f,
                new Color(0.74f, 0.63f, 0.47f, 0.75f), new Color(0.55f, 0.45f, 0.33f, 0.6f), 0.5f, 2.2f, 0f, 0f, 3f);
            AimUp(dust, 1f, 80f);
            var ring = dust.shape;
            ring.shapeType = ParticleSystemShapeType.Circle; // 위로 솟지 않고 땅을 따라 퍼지는 고리
            ring.randomDirectionAmount = 0.12f;
            dust.Emit(48);

            smoke = Create("Smoke", blend, 40, 6f, 2.4f, 4.6f, 1.8f, 3.2f,
                new Color(0.34f, 0.31f, 0.28f, 0.75f), new Color(0.58f, 0.52f, 0.45f, 0.5f), 0.5f, 2.4f, -0.05f, 1.5f, 1.6f);
            AimUp(smoke, 1.5f, 50f);
        }

        /// <summary>물속의 폭발. 흰 물안개가 부풀고 거품이 떠오른다.</summary>
        private void BurstUnderwater()
        {
            Create("Surge", blend, 40, 8f, 0.7f, 1.8f, 1.2f, 2.6f,
                new Color(0.86f, 0.94f, 0.97f, 0.7f), new Color(0.60f, 0.78f, 0.84f, 0.5f), 0.5f, 1.9f, -0.05f, 0.6f, 3f).Emit(34);
            Create("Bubbles", blend, 90, 7f, 1.2f, 2.8f, 0.08f, 0.26f,
                new Color(1f, 1f, 1f, 0.9f), new Color(0.80f, 0.92f, 1f, 0.7f), 1f, 1.2f, -0.35f, 0.8f, 2.5f).Emit(80);
        }

        /// <summary>
        /// 한꺼번에 뿜는 입자 하나를 만든다. grow는 수명 동안의 크기 배율(처음, 끝), drag는 공기에 막혀 느려지는 정도다.
        /// </summary>
        private ParticleSystem Create(string label, Material material, int max, float speed, float lifeMin, float lifeMax,
            float sizeMin, float sizeMax, Color a, Color b, float growFrom, float growTo, float gravity, float radius, float drag)
        {
            ParticleSystem ps = OpeningEffects.Make(label, transform, Vector3.zero, material, max);
            if (material == glow)
            {
                a.a *= fire;
                b.a *= fire;
            }
            else if (material == blend || material == clod)
            {
                a = new Color(a.r * shade, a.g * shade, a.b * shade, a.a);
                b = new Color(b.r * shade, b.g * shade, b.b * shade, b.a);
            }
            OpeningEffects.Shape(ps, speed, lifeMin, lifeMax, sizeMin, sizeMax, a, b);
            OpeningEffects.Grow(ps, growFrom, growTo, 0f);
            OpeningEffects.Emitter(ps, Mathf.Max(0.05f, radius), 0f);
            var main = ps.main;
            main.gravityModifier = gravity;
            if (drag > 0f)
            {
                var limit = ps.limitVelocityOverLifetime;
                limit.enabled = true;
                limit.limit = 100f;
                limit.dampen = 0f;
                limit.drag = drag;
                limit.multiplyDragByParticleSize = false;
                limit.multiplyDragByParticleVelocity = false;
            }
            // 바로 옆에서 터져도 한 장이 화면 전체를 여러 번 덮어 느려지지 않게 한다.
            ps.GetComponent<ParticleSystemRenderer>().maxParticleSize = 1.5f;
            return ps;
        }

        /// <summary>위를 향한 원뿔로 뿜게 한다. angle이 80이면 거의 바닥을 따라 퍼진다.</summary>
        private static void AimUp(ParticleSystem ps, float radius, float angle)
        {
            ps.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            OpeningEffects.Emitter(ps, radius, angle);
        }

        /// <summary>둘레를 비추는 짧은 빛. 그림자는 켜지 않는다.</summary>
        private void AddLamp(bool underwater)
        {
            var go = new GameObject("BlastLight");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * 2f; // 낮으면 땅을 스치듯 비춰 둘레가 어둡다
            lamp = go.AddComponent<Light>();
            lamp.type = LightType.Point;
            lamp.color = underwater ? new Color(0.70f, 0.90f, 1f) : new Color(1f, 0.66f, 0.32f);
            lamp.range = 22f;
            peak = Mathf.Lerp(Mathf.Lerp(NightLightPeak, LightPeak, DayNightCycle.RainDaylight01), CaveLightPeak, IslandAmbience.CaveLevel);
            lamp.intensity = peak;
            lamp.shadows = LightShadows.None;
        }

        /// <summary>가까울수록 화면을 크게 흔들고 번쩍이게 한다. 흔들림의 상한은 CameraShake가 지킨다.</summary>
        private void ShakeCamera(bool underwater)
        {
            Camera view = Camera.main;
            if (view == null)
                return;
            float distance = Vector3.Distance(view.transform.position, transform.position);
            float near = 1f - Mathf.InverseLerp(ShakeNear, ShakeFar, distance);
            var shake = view.GetComponentInParent<CameraShake>();
            if (shake != null && near > 0.05f)
                shake.Shake(near, ShakeSeconds);
            if (underwater || distance > FlashReach)
                return;
            // 굴 안은 이미 노출을 올려 두었으므로 조금만 더한다.
            float scene = Mathf.Lerp(Mathf.Lerp(NightFlash, DayFlash, DayNightCycle.RainDaylight01), CaveFlash, IslandAmbience.CaveLevel);
            flashStrength = scene * (1f - distance / FlashReach);
            flashUntil = Time.time + FlashSeconds;
        }

        /// <summary>빛을 줄이고, 불덩이가 부푼 뒤에 연기를 뿜는다. 게임이 멈추면 함께 멈춘다.</summary>
        private void Update()
        {
            age += Time.deltaTime;
            if (lamp != null)
            {
                lamp.intensity = peak * Mathf.Exp(-age * LightFade) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(LightHoldUntil, LightOffAt, age)));
                if (age >= LightOffAt)
                    Destroy(lamp.gameObject);
            }
            if (smoke != null && !smoked && age >= SmokeDelay)
            {
                smoked = true;
                smoke.Emit(30);
            }
        }
    }
}
