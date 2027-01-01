using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 불시착 오프닝 전용 입자와 빛. 엔진 불과 검은 연기, 폭발, 물기둥과 물안개, 모래 먼지, 잔해의 연기를 만든다.
    /// 텍스처는 코드로 두 장(뭉게구름, 물방울)만 굽고, 재질 네 개(보통 섞기, 빛 더하기, 뒤를 가리는 불꽃, 물보라)를 나눠 쓴다.
    /// 만든 것은 전부 root 아래에 있어 root를 지우면 함께 사라진다. 게임의 난수(UnityEngine.Random)는 쓰지 않는다.
    /// </summary>
    public class OpeningEffects
    {
        /// <summary>왼쪽 엔진 중심(비행기 기준). airliner_intact.py의 ENGINE_X/Y/Z와 같은 값이다.</summary>
        private static readonly Vector3 EngineLocal = new Vector3(-5.9f, -1.85f, 6.4f);

        /// <summary>같은 재질을 태풍(OpeningStorm)도 나눠 쓴다.</summary>
        public Material Blend => blend;
        public Material Glow => glow;

        private readonly Material blend;
        private readonly Material glow;
        private readonly Material flame; // 밝은 하늘 앞에서도 묻히지 않게 뒤를 가리는 불꽃
        private readonly Material spray;
        private readonly Texture2D puff;
        private readonly Texture2D drops;
        private readonly Transform root;
        private readonly Transform plane;

        private readonly ParticleSystem engineFire;
        private readonly ParticleSystem engineSmoke;
        private readonly ParticleSystem flash;
        private readonly ParticleSystem explosion;
        private readonly ParticleSystem explosionCore;
        private readonly ParticleSystem shards;
        private readonly ParticleSystem explosionSmoke;
        private readonly ParticleSystem sparks;
        private readonly ParticleSystem splashSheet;
        private readonly ParticleSystem splashDrops;
        private readonly ParticleSystem splashMist;
        private readonly ParticleSystem foam;
        private readonly ParticleSystem sand;
        private readonly ParticleSystem clods;
        private readonly Light fireLight;

        public OpeningEffects(Transform root, Transform plane)
        {
            this.root = root;
            this.plane = plane;
            puff = BakePuff();
            drops = BakeDrops();
            blend = MakeMaterial(puff, false);
            glow = MakeMaterial(puff, true);
            // 입자의 startColor는 8비트라 1을 넘는 값이 잘린다. 불꽃의 밝기는 재질 색으로 올린다.
            // SetColor는 값을 감마에서 선형으로 바꿔 3이 약 11이 되므로 SetVector로 그대로 넣는다.
            glow.SetVector("_BaseColor", new Vector4(2.4f, 2.4f, 2.4f, 1f));
            flame = MakeMaterial(puff, false);
            flame.SetVector("_BaseColor", new Vector4(2.2f, 2.2f, 2.2f, 1f));
            spray = MakeMaterial(drops, false);

            engineSmoke = Make("EngineSmoke", plane, EngineLocal + new Vector3(0f, 0.1f, -3.2f), blend, 700);
            Shape(engineSmoke, 0.5f, 1.9f, 3.4f, 2.0f, 3.2f, new Color(0.07f, 0.065f, 0.06f, 0.75f), new Color(0.16f, 0.15f, 0.14f, 0.55f));
            Grow(engineSmoke, 0.6f, 5.5f, 0.04f);
            RateByDistance(engineSmoke, 1.5f);
            Emitter(engineSmoke, 0.35f, 1.5f);

            engineFire = Make("EngineFire", plane, EngineLocal + new Vector3(0f, 0f, -1.4f), glow, 260);
            Shape(engineFire, 0.05f, 0.16f, 0.32f, 1.3f, 2.3f, new Color(1f, 0.39f, 0.09f, 0.9f), new Color(1f, 0.23f, 0.04f, 0.8f));
            Grow(engineFire, 1f, 0.35f, 0.1f);
            RateByDistance(engineFire, 2.6f);
            Emitter(engineFire, 0.4f, 1f);

            // 폭발은 섬광, 뒤를 가리는 불덩이, 속불, 불티와 쇳조각, 검은 연기 순서다(다이너마이트 BlastEffect와 같은 짜임).
            flash = Make("Flash", plane, EngineLocal, glow, 4);
            Shape(flash, 0f, 0.08f, 0.16f, 9f, 13f, new Color(1f, 0.74f, 0.40f, 0.75f), new Color(1f, 0.60f, 0.26f, 0.6f));
            Grow(flash, 0.6f, 1.3f, 0f);
            CarryWithPlane(flash, 1f);

            explosion = Make("Explosion", plane, EngineLocal, flame, 120);
            Shape(explosion, 17f, 0.45f, 1.15f, 2.6f, 5.0f, new Color(1f, 0.74f, 0.32f, 1f), new Color(1f, 0.50f, 0.14f, 0.95f));
            CarryWithPlane(explosion, 0.88f);
            Grow(explosion, 0.5f, 1.7f, 0f);
            Cool(explosion);
            Emitter(explosion, 1.2f, 3f);
            Drag(explosion, 3.2f);
            explosion.GetComponent<ParticleSystemRenderer>().sortingFudge = -20f; // 연기보다 앞에 그린다

            explosionCore = Make("ExplosionCore", plane, EngineLocal, glow, 40);
            Shape(explosionCore, 8f, 0.14f, 0.32f, 2.4f, 4.4f, new Color(1f, 0.88f, 0.60f, 0.9f), new Color(1f, 0.76f, 0.40f, 0.8f)); // 처음 0.2초의 흰 노랑
            CarryWithPlane(explosionCore, 0.92f);
            Grow(explosionCore, 0.6f, 1.4f, 0f);
            Emitter(explosionCore, 0.8f, 3f);
            Drag(explosionCore, 3f);

            explosionSmoke = Make("ExplosionSmoke", plane, EngineLocal, blend, 70);
            Shape(explosionSmoke, 12f, 1.6f, 3.4f, 2.6f, 5.6f, new Color(0.06f, 0.052f, 0.048f, 0.85f), new Color(0.17f, 0.145f, 0.125f, 0.65f));
            Grow(explosionSmoke, 0.5f, 2.6f, 0.06f);
            CarryWithPlane(explosionSmoke, 0.7f);
            Emitter(explosionSmoke, 1.6f, 3f);
            Drag(explosionSmoke, 1.6f);

            sparks = Make("Sparks", plane, EngineLocal, glow, 140);
            Shape(sparks, 40f, 0.4f, 1.5f, 0.06f, 0.20f, new Color(1f, 0.62f, 0.24f, 1f), new Color(1f, 0.36f, 0.08f, 1f));
            Grow(sparks, 1f, 0.3f, 0f);
            CarryWithPlane(sparks, 0.8f);
            var sparkMain = sparks.main;
            sparkMain.gravityModifier = 1.2f;
            var sparkRenderer = sparks.GetComponent<ParticleSystemRenderer>();
            sparkRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            sparkRenderer.velocityScale = 0.03f;
            sparkRenderer.lengthScale = 1.5f;
            Emitter(sparks, 0.6f, 3f);

            shards = Make("Shards", plane, EngineLocal, blend, 50);
            Shape(shards, 30f, 0.9f, 1.9f, 0.14f, 0.55f, new Color(0.10f, 0.095f, 0.09f, 1f), new Color(0.05f, 0.045f, 0.04f, 1f));
            CarryWithPlane(shards, 0.75f);
            Grow(shards, 1f, 0.8f, 0f);
            var shardMain = shards.main;
            shardMain.gravityModifier = 1.5f;
            Emitter(shards, 0.8f, 3f);

            // 물보라: 양옆으로 갈라져 솟는 물 자락, 흩어지는 물방울, 그 뒤에 남는 물안개, 수면의 흰 거품.
            // 물 자락과 물방울의 방향은 Throw가 하나씩 정한다.
            splashSheet = Make("SplashSheet", root, Vector3.zero, spray, 900);
            Grow(splashSheet, 0.45f, 2.0f, 0.03f);
            var sheetMain = splashSheet.main;
            sheetMain.gravityModifier = 1.3f;
            var sheetRenderer = splashSheet.GetComponent<ParticleSystemRenderer>();
            sheetRenderer.renderMode = ParticleSystemRenderMode.Stretch; // 날아가는 쪽으로 늘어나 물줄기로 보인다
            sheetRenderer.velocityScale = 0.05f;
            sheetRenderer.lengthScale = 1.25f;

            splashDrops = Make("SplashDrops", root, Vector3.zero, blend, 900);
            Grow(splashDrops, 1f, 0.6f, 0f);
            var dropMain = splashDrops.main;
            dropMain.gravityModifier = 1.5f;
            var dropRenderer = splashDrops.GetComponent<ParticleSystemRenderer>();
            dropRenderer.renderMode = ParticleSystemRenderMode.Stretch;
            dropRenderer.velocityScale = 0.025f;
            dropRenderer.lengthScale = 1.2f;

            splashMist = Make("SplashMist", root, Vector3.zero, blend, 260);
            Shape(splashMist, 6f, 1.4f, 3.2f, 5f, 10f, new Color(0.86f, 0.89f, 0.91f, 0.34f), new Color(0.74f, 0.78f, 0.81f, 0.20f));
            Grow(splashMist, 0.5f, 1.9f, 0.10f);
            splashMist.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Emitter(splashMist, 3.5f, 30f);

            foam = Make("Foam", root, Vector3.zero, spray, 260);
            Shape(foam, 0.6f, 3.5f, 5.5f, 5f, 10f, new Color(0.95f, 0.98f, 1f, 0.75f), new Color(0.86f, 0.92f, 0.95f, 0.55f));
            Grow(foam, 0.7f, 1.7f, 0.05f);
            Emitter(foam, 3f, 10f);
            foam.GetComponent<ParticleSystemRenderer>().renderMode = ParticleSystemRenderMode.HorizontalBillboard;

            sand = Make("Sand", root, Vector3.zero, blend, 1100);
            Shape(sand, 13f, 0.9f, 2.2f, 2f, 5.5f, new Color(0.72f, 0.60f, 0.43f, 0.8f), new Color(0.52f, 0.41f, 0.28f, 0.65f));
            Grow(sand, 0.5f, 1.9f, 0.03f);
            sand.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Emitter(sand, 3f, 42f);
            var sandMain = sand.main;
            sandMain.gravityModifier = 0.45f; // 흙덩이보다 오래 떠 있다

            clods = Make("Clods", root, Vector3.zero, blend, 900);
            Grow(clods, 1f, 0.8f, 0f);
            var clodMain = clods.main;
            clodMain.gravityModifier = 1.5f;

            var lightGo = new GameObject("EngineLight");
            lightGo.transform.SetParent(plane, false);
            lightGo.transform.localPosition = EngineLocal + new Vector3(-1.5f, 1.5f, -2f);
            fireLight = lightGo.AddComponent<Light>();
            fireLight.type = LightType.Point;
            fireLight.color = new Color(1f, 0.55f, 0.22f);
            fireLight.range = 26f;
            fireLight.shadows = LightShadows.None;
            fireLight.enabled = false;
        }

        private static readonly Vector3 SecondBurst = new Vector3(0f, 0.2f, -5f);

        /// <summary>터지는 엔진의 월드 위치. 벼락이 여기에 떨어진다.</summary>
        public Vector3 EnginePosition => sparks.transform.position;

        /// <summary>엔진이 터진다. 이때부터 불과 연기가 계속 나온다.</summary>
        public void Explode()
        {
            flash.Emit(3);
            explosion.Emit(48);
            explosionCore.Emit(12);
            sparks.Emit(80);
            shards.Emit(34);
            aftermath = 0;
            engineFire.Play();
            engineSmoke.Play();
            fireLight.enabled = true;
        }

        /// <summary>폭발 뒤 흐른 시간에 맞춰 불빛을 일렁이게 한다.</summary>
        public void UpdateFireLight(float sinceExplosion)
        {
            if (resumeFrames > 0 && --resumeFrames == 0)
            {
                engineFire.Play();
                engineSmoke.Play();
            }
            if (sinceExplosion < 0f)
                return;
            // 연기를 불덩이와 함께 뿜으면 검은 공이 불을 가린다. 불이 부풀고 난 뒤에 내보내고, 한 번 더 터뜨린다.
            if (aftermath == 0 && sinceExplosion > 0.2f)
            {
                aftermath = 1;
                explosionSmoke.Emit(34);
            }
            if (aftermath == 1 && sinceExplosion > 0.55f)
            {
                aftermath = 2;
                // 두 번째 불은 이미 뒤로 끌린 불길 속에서 터진다. 엔진 자리에서 터뜨리면 흰 속불만 불보다 앞에 떨어져 보인다.
                explosion.transform.localPosition = EngineLocal + SecondBurst;
                explosionCore.transform.localPosition = EngineLocal + SecondBurst + new Vector3(0f, 0f, -2f);
                var coreMain = explosionCore.main;
                coreMain.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.55f, 0.18f, 0.6f), new Color(1f, 0.42f, 0.10f, 0.5f));
                explosion.Emit(26);
                explosionCore.Emit(6);
                sparks.Emit(35);
                explosionSmoke.Emit(14);
            }
            float flicker = 1f + 0.25f * Mathf.Sin(sinceExplosion * 23f) + 0.15f * Mathf.Sin(sinceExplosion * 41f);
            fireLight.intensity = 20f * flicker + 300f * Mathf.Exp(-sinceExplosion * 6f);
        }

        /// <summary>
        /// 장면이 바뀌어 비행기가 순간이동했을 때 부른다. 지나온 거리에 비례해 뿜는 연기가 그 사이를
        /// 한 줄로 메우지 않도록 비우고, 이미 한참 타고 있던 것처럼 앞의 자취를 채운다.
        /// </summary>
        public void CutTo(Vector3 planePosition, Vector3 velocity, bool burning)
        {
            foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>())
            {
                ps.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            }
            if (!burning)
                return;

            resumeFrames = 2; // 새 자리에서 한 프레임 쉬고 다시 뿜는다

            Vector3 back = velocity.normalized * -1.5f;
            Vector3 nozzle = engineSmoke.transform.position;
            for (int i = 0; i < 90; i++)
            {
                float age = -back.magnitude * i / Mathf.Max(1f, velocity.magnitude);
                var trail = new ParticleSystem.EmitParams
                {
                    position = nozzle + back * i - Vector3.up * (0.004f * i * i * 0.05f),
                    startLifetime = 2.6f + age,
                    startSize = Mathf.Lerp(2f, 7.5f, i / 60f),
                };
                if (trail.startLifetime > 0.1f)
                    engineSmoke.Emit(trail, 1);
            }
        }

        /// <summary>배가 물에 처음 닿는 순간의 큰 물기둥.</summary>
        public void Splash(Vector3 surface)
        {
            Place(surface);
            slideFrom = surface;
            Throw(splashSheet, 34, 6, surface, 1.15f, TouchdownSpeed, SheetLook);
            Throw(splashDrops, 60, 7, surface, 1.45f, TouchdownSpeed, DropLook);
            splashMist.Emit(24);
            foam.Emit(18);
        }

        /// <summary>미끄러지는 동안 매 프레임 부른다. 물 위에서 물보라를 뿌린다(땅은 ThrowDirt).</summary>
        public void Slide(Vector3 surface, bool onSand, float seconds)
        {
            Place(surface);
            float speed = seconds > 0f ? Mathf.Min(TouchdownSpeed, (surface - slideFrom).magnitude / seconds) : 0f;
            slideFrom = surface;
            float power = Mathf.Lerp(0.4f, 1f, speed / TouchdownSpeed); // 느려질수록 물보라도 낮아진다
            slideDebt += seconds;
            const float Step = 1f / 60f; // 프레임 속도와 상관없이 같은 양이 나오게 한다
            while (slideDebt >= Step)
            {
                slideDebt -= Step;
                if (onSand)
                    continue; // 땅 위의 흙은 ThrowDirt가 자리마다 뿌린다
                Throw(splashSheet, 1, 6, surface, power, speed, SheetLook);
                Throw(splashDrops, 2, 4, surface, power * 1.25f, speed, DropLook);
                slideTick++;
                if (slideTick % 2 == 0)
                    splashMist.Emit(1);
                if (slideTick % 2 == 1)
                    foam.Emit(1);
            }
        }

        /// <summary>땅에 닿은 한 자리에서 양옆으로 흙먼지와 흙덩이를 튀긴다. 미끄러지는 동안 자리마다 매 프레임 부른다.</summary>
        public void ThrowDirt(Vector3 ground, float seconds)
        {
            // 프레임 속도와 상관없이 같은 양이 나오게, 남는 조각은 확률로 뿌린다.
            float due = Mathf.Min(seconds, 0.1f) * 60f;
            int jets = Mathf.FloorToInt(due + Next());
            float speed = SlideDirtSpeed;
            // 먼지는 큰 덩이라 줄기를 적게 뿌려도 이어진다. 동체 옆구리를 가릴 만큼 부풀린다.
            Throw(sand, Mathf.FloorToInt(due * 0.7f + Next()), 3, ground + Vector3.up * 0.3f, 0.62f, speed, DustLook);
            Throw(clods, jets, 3, ground + Vector3.up * 0.2f, 0.75f, speed, ClodLook);
        }

        /// <summary>물 자락이나 물방울 한 종류의 크기, 수명, 색의 범위.</summary>
        private struct SprayLook
        {
            public Vector2 size, life, alpha;
            public Color tint;
        }

        private static readonly SprayLook SheetLook = new SprayLook
        {
            size = new Vector2(1.1f, 3.4f), life = new Vector2(0.9f, 2.2f), alpha = new Vector2(0.55f, 0.9f),
            tint = new Color(0.96f, 0.985f, 1f),
        };
        private static readonly SprayLook DropLook = new SprayLook
        {
            size = new Vector2(0.07f, 0.26f), life = new Vector2(0.9f, 2.4f), alpha = new Vector2(0.6f, 0.95f),
            tint = new Color(0.96f, 0.985f, 1f),
        };
        private static readonly SprayLook DustLook = new SprayLook
        {
            size = new Vector2(2.6f, 6.5f), life = new Vector2(1.4f, 3.0f), alpha = new Vector2(0.45f, 0.72f),
            tint = new Color(0.64f, 0.54f, 0.41f),
        };
        private static readonly SprayLook ClodLook = new SprayLook
        {
            size = new Vector2(0.10f, 0.42f), life = new Vector2(0.6f, 1.6f), alpha = new Vector2(0.9f, 1f),
            tint = new Color(0.27f, 0.205f, 0.14f),
        };
        private const float SlideDirtSpeed = 24f;
        private const float TouchdownSpeed = 45f;

        /// <summary>
        /// 배가 물을 가르며 양옆으로 던지는 물줄기를 뿌린다. 한 줄기는 같은 쪽으로 빠르기만 다르게 날아가는 perJet개라
        /// 물이 뭉게구름이 아니라 손가락처럼 갈라져 솟는다. power는 솟는 높이, speed는 비행기의 빠르기(m/s)다.
        /// 난수는 이 오프닝만의 것이라 게임의 난수 순서를 건드리지 않는다.
        /// </summary>
        private void Throw(ParticleSystem ps, int jets, int perJet, Vector3 surface, float power, float speed, SprayLook look)
        {
            Vector3 forward = Vector3.ProjectOnPlane(plane.forward, Vector3.up).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            float gravity = ps.main.gravityModifier.constant * 9.81f;
            for (int jet = 0; jet < jets; jet++)
            {
                float side = Next() < 0.5f ? 1f : -1f;
                float reach = Next();
                Vector3 from = surface + right * (side * Mathf.Lerp(0.4f, 2.2f, Next())) + forward * Mathf.Lerp(-6f, 2f, Next());
                // 옆으로 멀리 나가는 물일수록 낮게 난다.
                Vector3 aim = (right * (side * Mathf.Lerp(2f, 15f, reach)) + Vector3.up * Mathf.Lerp(6f, 19f - 9f * reach, Next())) * power
                    + forward * (speed * Mathf.Lerp(0.05f, 0.45f, Next()));
                for (int i = 0; i < perJet; i++)
                {
                    float along = Mathf.Lerp(0.35f, 1f, (i + Next()) / perJet); // 줄기의 끝이 가장 빠르고 가늘다
                    float bright = Mathf.Lerp(0.66f, 1f, Next());
                    Vector3 velocity = aim * along + new Vector3(Next() - 0.5f, Next() - 0.5f, Next() - 0.5f) * 1.6f;
                    float falling = 2f * Mathf.Max(1f, velocity.y) / gravity + 0.12f; // 물이나 땅에 다시 떨어지면 사라진다
                    var emit = new ParticleSystem.EmitParams
                    {
                        position = from,
                        velocity = velocity,
                        startSize = Mathf.Lerp(look.size.y, look.size.x, along * 0.7f + 0.3f * Next()),
                        startLifetime = Mathf.Min(falling, Mathf.Lerp(look.life.x, look.life.y, Next())),
                        startColor = new Color(bright * look.tint.r, bright * look.tint.g, bright * look.tint.b, Mathf.Lerp(look.alpha.x, look.alpha.y, Next())),
                    };
                    ps.Emit(emit, 1);
                }
            }
        }

        /// <summary>0~1 난수.</summary>
        private float Next()
        {
            return (float)random.NextDouble();
        }

        private readonly System.Random random = new System.Random(3105);
        private Vector3 slideFrom;
        private int resumeFrames;
        private int aftermath = 2; // 폭발 뒤에 이어질 순서. 2 = 남은 것 없음
        private float slideDebt;
        private int slideTick;

        private void Place(Vector3 surface)
        {
            splashMist.transform.position = surface + Vector3.up * 0.5f;
            foam.transform.position = surface + Vector3.up * 0.25f;
            sand.transform.position = surface;
        }

        /// <summary>
        /// 깨어날 때 잔해에서 오르는 검은 연기와 작은 불. 게임이 시작된 뒤에도 이어지다가 저절로 잦아든다.
        /// 재질과 텍스처를 이 오브젝트가 들고 있다가 함께 지운다.
        /// </summary>
        public void LeaveWreckSmoke(Transform wreck, Vector3 breakLocal)
        {
            var holder = new GameObject("OpeningWreckSmoke");
            holder.transform.SetParent(wreck, false);
            holder.transform.localPosition = breakLocal;
            holder.transform.rotation = Quaternion.identity;

            var smoke = Make("Smoke", holder.transform, Vector3.zero, blend, 160);
            smoke.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Shape(smoke, 2.6f, 5f, 8f, 1.6f, 3f, new Color(0.08f, 0.075f, 0.07f, 0.6f), new Color(0.2f, 0.19f, 0.18f, 0.42f));
            Grow(smoke, 0.6f, 4.5f, 0f);
            Emitter(smoke, 0.7f, 10f);
            var wind = smoke.velocityOverLifetime;
            wind.enabled = true;
            wind.space = ParticleSystemSimulationSpace.World;
            wind.x = new ParticleSystem.MinMaxCurve(0.9f);
            wind.y = new ParticleSystem.MinMaxCurve(0.4f);
            wind.z = new ParticleSystem.MinMaxCurve(0.5f);
            EmitFor(smoke, 13f, WreckSmokeSeconds);

            var fire = Make("Fire", holder.transform, Vector3.zero, glow, 60);
            fire.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Shape(fire, 1.4f, 0.4f, 0.8f, 0.7f, 1.5f, new Color(1f, 0.38f, 0.08f, 0.8f), new Color(1f, 0.23f, 0.04f, 0.7f));
            Grow(fire, 1f, 0.3f, 0.1f);
            Emitter(fire, 0.8f, 8f);
            EmitFor(fire, 24f, WreckSmokeSeconds * 0.7f);

            holder.AddComponent<OpeningCleanup>().Own(WreckSmokeSeconds + 9f, blend, glow, puff);
            handedOver = true;
        }

        private const float WreckSmokeSeconds = 40f;
        private bool handedOver;

        /// <summary>비행 중 쓰던 재질을 지운다. 잔해 연기에 넘겼으면 그쪽이 지운다.</summary>
        public void Release()
        {
            Object.Destroy(flame);
            Object.Destroy(spray);
            Object.Destroy(drops);
            if (handedOver)
                return;
            Object.Destroy(blend);
            Object.Destroy(glow);
            Object.Destroy(puff);
        }

        // ── 입자 만들기 도우미 ──────────────────────────────────────────────────────────

        /// <summary>월드에 남는 입자 하나를 만든다. 기본은 뿜지 않는 상태다.</summary>
        public static ParticleSystem Make(string name, Transform parent, Vector3 local, Material material, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            var emission = ps.emission;
            emission.rateOverTime = 0f;
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.maxParticleSize = 4f; // 기본 0.5는 카메라 가까운 연기를 화면 절반으로 줄여 버린다
            // 값이 작을수록 다른 투명체보다 앞에 그려진다. 불이 연기에 파묻히지 않게 한다.
            renderer.sortingFudge = material.name.EndsWith("Glow") ? -40f : 0f;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return ps;
        }

        internal static void Shape(ParticleSystem ps, float speed, float lifeMin, float lifeMax, float sizeMin, float sizeMax, Color a, Color b)
        {
            var main = ps.main;
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.35f, speed);
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            main.startColor = new ParticleSystem.MinMaxGradient(a, b);
        }

        /// <summary>수명 동안 크기를 from배에서 to배로 바꾸고, fadeIn 비율 동안 나타났다가 끝에서 사라진다.</summary>
        internal static void Grow(ParticleSystem ps, float from, float to, float fadeIn)
        {
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            float peak = Mathf.Max(from, to);
            size.size = new ParticleSystem.MinMaxCurve(peak, AnimationCurve.EaseInOut(0f, from / peak, 1f, to / peak));

            var color = ps.colorOverLifetime;
            color.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[]
                {
                    new GradientAlphaKey(fadeIn > 0f ? 0f : 1f, 0f), new GradientAlphaKey(1f, Mathf.Max(0.001f, fadeIn)),
                    new GradientAlphaKey(0.7f, 0.45f), new GradientAlphaKey(0f, 1f),
                });
            color.color = gradient;
        }

        internal static void Emitter(ParticleSystem ps, float radius, float angle)
        {
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = angle > 5f ? ParticleSystemShapeType.Cone : ParticleSystemShapeType.Sphere;
            shape.radius = radius;
            shape.angle = Mathf.Min(angle, 80f);
        }

        /// <summary>불덩이가 식어 가며 노랑에서 주황, 검붉은색으로 바뀌게 한다. Grow 다음에 부른다.</summary>
        private static void Cool(ParticleSystem ps)
        {
            var color = ps.colorOverLifetime;
            Gradient gradient = color.color.gradient;
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.98f, 0.66f, 0.45f), 0.3f),
                    new GradientColorKey(new Color(0.62f, 0.36f, 0.28f), 1f),
                }, gradient.alphaKeys);
            color.color = gradient;
        }

        /// <summary>공기에 막혀 빠르게 느려지게 한다. 불덩이가 끝없이 퍼지지 않고 한자리에서 부푼다.</summary>
        internal static void Drag(ParticleSystem ps, float drag)
        {
            var limit = ps.limitVelocityOverLifetime;
            limit.enabled = true;
            limit.limit = 1000f;
            limit.dampen = 0f;
            limit.drag = drag;
            limit.multiplyDragByParticleSize = false;
            limit.multiplyDragByParticleVelocity = false;
        }

        /// <summary>날아가는 비행기의 속도를 share만큼 물려받아, 불덩이가 뒤에 혼자 남지 않게 한다.</summary>
        private static void CarryWithPlane(ParticleSystem ps, float share)
        {
            var inherit = ps.inheritVelocity;
            inherit.enabled = true;
            inherit.mode = ParticleSystemInheritVelocityMode.Initial;
            inherit.curve = new ParticleSystem.MinMaxCurve(share);
        }

        private static void RateByDistance(ParticleSystem ps, float perMeter)
        {
            var emission = ps.emission;
            emission.rateOverDistance = perMeter;
        }

        /// <summary>seconds 동안만 뿜고 멈춘다. 끝으로 갈수록 양이 준다.</summary>
        private static void EmitFor(ParticleSystem ps, float rate, float seconds)
        {
            var main = ps.main;
            main.loop = false;
            main.duration = seconds;
            var emission = ps.emission;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(rate, AnimationCurve.Linear(0f, 1f, 1f, 0.05f));
            ps.Play();
        }

        /// <summary>
        /// EffectBuilder의 입자 재질을 복제해 뭉게뭉게한 텍스처로 바꾼다(셰이더와 투명 설정은 검증된 것을 그대로 쓴다).
        /// additive면 밝은 부분만 더해져 불꽃이 빛나 보인다.
        /// </summary>
        internal static Material MakeMaterial(Texture2D texture, bool additive)
        {
            var material = new Material(EffectBuilder.GetParticleMaterial()) { name = "MG_Opening" + (additive ? "Glow" : "Blend") };
            material.hideFlags = HideFlags.DontSave;
            if (material.HasProperty("_BaseMap"))
                material.SetTexture("_BaseMap", texture);
            material.mainTexture = texture;
            if (additive && material.HasProperty("_DstBlend"))
                material.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            return material;
        }

        /// <summary>잘게 부서진 물방울 뭉치 한 장(128x128). 어느 쪽으로 늘여도 어색하지 않게 방향이 없다.</summary>
        internal static Texture2D BakeDrops()
        {
            const int Size = 128;
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "MG_OpeningDrops" };
            texture.hideFlags = HideFlags.DontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            var alpha = new float[Size * Size];
            var shade = new float[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float u = (x + 0.5f) / Size * 2f - 1f;
                    float v = (y + 0.5f) / Size * 2f - 1f;
                    float clump = Mathf.PerlinNoise(u * 2.3f + 5.2f, v * 2.3f + 8.4f);
                    float edge = 1f - Mathf.Sqrt(u * u + v * v);
                    alpha[y * Size + x] = 0.62f * OpeningShots.Smooth(edge * 1.35f + (clump - 0.5f) * 0.9f) * OpeningShots.Smooth(edge * 4f);
                    shade[y * Size + x] = 0.80f + (clump - 0.5f) * 0.3f + v * 0.07f;
                }
            }
            // 가운데는 뭉친 물안개, 바깥으로 갈수록 낱낱이 흩어진 방울
            var dice = new System.Random(977);
            for (int i = 0; i < 620; i++)
            {
                double turn = dice.NextDouble() * System.Math.PI * 2.0;
                float reach = Mathf.Pow((float)dice.NextDouble(), 0.62f) * 0.90f;
                float cx = (Mathf.Cos((float)turn) * reach * 0.5f + 0.5f) * Size;
                float cy = (Mathf.Sin((float)turn) * reach * 0.5f + 0.5f) * Size;
                float radius = Mathf.Lerp(0.8f, 3.1f, Mathf.Pow((float)dice.NextDouble(), 3f)) * (1.15f - 0.5f * reach);
                for (int y = Mathf.Max(0, (int)(cy - radius)); y <= Mathf.Min(Size - 1, (int)(cy + radius + 1f)); y++)
                {
                    for (int x = Mathf.Max(0, (int)(cx - radius)); x <= Mathf.Min(Size - 1, (int)(cx + radius + 1f)); x++)
                    {
                        float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                        float dot = OpeningShots.Smooth((1f - Mathf.Sqrt(dx * dx + dy * dy) / radius) * 1.6f);
                        int at = y * Size + x;
                        alpha[at] = Mathf.Max(alpha[at], dot * (0.95f - 0.35f * reach));
                        shade[at] = Mathf.Lerp(shade[at], 1f, dot * 0.7f);
                    }
                }
            }
            var pixels = new Color32[Size * Size];
            for (int i = 0; i < pixels.Length; i++)
            {
                byte grey = (byte)(Mathf.Clamp01(shade[i]) * 255f);
                pixels[i] = new Color32(grey, grey, grey, (byte)(Mathf.Clamp01(alpha[i]) * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        /// <summary>가장자리가 울퉁불퉁한 구름 덩어리 한 장(128x128)을 굽는다.</summary>
        internal static Texture2D BakePuff()
        {
            const int Size = 128;
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = "MG_OpeningPuff" };
            texture.hideFlags = HideFlags.DontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float u = (x + 0.5f) / Size * 2f - 1f;
                    float v = (y + 0.5f) / Size * 2f - 1f;
                    float noise = Mathf.PerlinNoise(u * 2.2f + 7.3f, v * 2.2f + 3.1f) * 0.55f
                        + Mathf.PerlinNoise(u * 5f + 1.7f, v * 5f + 9.2f) * 0.3f
                        + Mathf.PerlinNoise(u * 11f + 4.4f, v * 11f + 6.6f) * 0.15f;
                    float edge = 1f - Mathf.Sqrt(u * u + v * v);
                    float alpha = OpeningShots.Smooth((edge + (noise - 0.5f) * 0.9f * Mathf.Clamp01(edge * 4f)) * 1.7f)
                        * OpeningShots.Smooth(edge * 5f);
                    // 위쪽을 밝게 해 납작한 원판이 아니라 덩어리로 보이게 한다.
                    byte shade = (byte)(Mathf.Clamp01(0.66f + v * 0.16f + (noise - 0.5f) * 0.7f) * 255f);
                    pixels[y * Size + x] = new Color32(shade, shade, shade, (byte)(alpha * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
    }

    /// <summary>정해진 시간이 지나면 자신과, 맡은 재질과 텍스처를 지운다.</summary>
    public class OpeningCleanup : MonoBehaviour
    {
        private Object[] owned;

        public void Own(float seconds, params Object[] objects)
        {
            owned = objects;
            Destroy(gameObject, seconds);
        }

        private void OnDestroy()
        {
            if (owned == null)
                return;
            foreach (Object item in owned)
                Destroy(item);
        }
    }
}
