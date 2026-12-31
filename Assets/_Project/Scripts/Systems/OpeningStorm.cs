using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 오프닝의 태풍. 하늘, 바다, 바람, 빗소리는 게임의 날씨 세기를 빌려 바꾸고(WeatherSystem.HoldStormLook),
    /// 여기서는 빠르게 나는 카메라에 맞는 비바람, 스쳐 가는 구름 조각, 용오름, 눈에 보이는 벼락 줄기를 만든다.
    /// 게임의 빗줄기는 서 있는 사람 머리 위에서 떨어지는 것이라 초속 68m로 나는 카메라에는 보이지 않는다.
    /// </summary>
    public class OpeningStorm
    {
        /// <summary>벼락 하나. side = 화면 가운데에서 옆으로 벗어난 각도, 거리 0 = 엔진에 직접.</summary>
        private struct Bolt
        {
            public float time;
            public float side;
            public float distance;
        }

        private static readonly Bolt[] Bolts =
        {
            new Bolt { time = 0.7f, side = -17f, distance = 260f },
            new Bolt { time = 2.2f, side = 14f, distance = 210f },
            new Bolt { time = OpeningShots.ExplosionTime - 0.06f, side = 0f, distance = 0f },
            new Bolt { time = 5.9f, side = -13f, distance = 240f },
            new Bolt { time = OpeningShots.ChaseEnd + 1.1f, side = 12f, distance = 230f },
            new Bolt { time = OpeningShots.TouchdownTime - 0.5f, side = -15f, distance = 250f },
            new Bolt { time = OpeningShots.TouchdownEnd + 0.7f, side = 9f, distance = 240f },
        };

        // 태풍 동안의 안개 밀도. 게임의 비 안개(0.006)는 용오름과 섬까지 지워 버려서 옅게 바꾼다.
        private const float StormFogDensity = 0.0034f;
        private const float ClearingSeconds = 11f;
        // 눈을 뜨기 시작할 때의 젖음. 흠뻑 젖은 채(1)로 두면 조작을 시작할 때도 0.67이 남아 모래가 마른 때의 절반도 안 되게
        // 어두웠다(0.7.02의 61번). 0.45면 조작을 시작할 때 0.26쯤 남고 1분 안에 마른다.
        private const float WakeWetness = 0.45f;
        private const float BoltSeconds = 0.34f;
        private const int BoltPoints = 18;

        private readonly Transform root;
        private readonly ParticleSystem rain;
        private readonly ParticleSystem scud;
        private readonly ParticleSystem funnel;
        private readonly ParticleSystem.Particle[] funnelPuffs = new ParticleSystem.Particle[OpeningShots.FunnelCount];
        private readonly LineRenderer[] lines = new LineRenderer[3];
        private readonly Material boltMaterial;
        private readonly Vector3 wind;
        private readonly WeatherSystem weather;
        private readonly float gameFogDensity;
        private readonly SkySystem sky;
        private readonly float gameCloudSeconds;
        private float boltAge = BoltSeconds;

        /// <param name="heading">잔해 기준 좌표 → 월드 회전. 바람은 비행기의 오른쪽 앞에서 불어온다.</param>
        public OpeningStorm(Quaternion heading, Material blend, Material glow)
        {
            root = new GameObject("OpeningStorm").transform;
            wind = heading * new Vector3(-17f, 0f, -9f);

            rain = OpeningEffects.Make("Rain", root, Vector3.zero, blend, 900);
            var main = rain.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local; // 카메라와 함께 움직이고 속도만 상대속도로 준다
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.035f, 0.08f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.72f, 0.78f, 0.85f, 0.5f), new Color(0.6f, 0.67f, 0.75f, 0.25f));
            main.startRotation = 0f;
            var emission = rain.emission;
            emission.rateOverTime = 1700f;
            var shape = rain.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box; // 상자는 +Z로 뿜는다
            shape.scale = new Vector3(40f, 30f, 40f);
            var streak = rain.GetComponent<ParticleSystemRenderer>();
            streak.renderMode = ParticleSystemRenderMode.Stretch;
            streak.velocityScale = 0.03f;
            streak.lengthScale = 1f;

            scud = OpeningEffects.Make("Scud", root, Vector3.zero, blend, 60);
            var scudMain = scud.main;
            scudMain.startLifetime = new ParticleSystem.MinMaxCurve(1.2f, 2.2f);
            scudMain.startSpeed = 0f;
            scudMain.startSize = new ParticleSystem.MinMaxCurve(16f, 34f);
            scudMain.startColor = new ParticleSystem.MinMaxGradient(new Color(0.42f, 0.46f, 0.51f, 0.20f), new Color(0.28f, 0.31f, 0.36f, 0.12f));
            var scudShape = scud.shape;
            scudShape.enabled = true;
            scudShape.shapeType = ParticleSystemShapeType.Box;
            scudShape.scale = new Vector3(110f, 60f, 60f);
            var fade = scud.colorOverLifetime;
            fade.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.35f), new GradientAlphaKey(0f, 1f) });
            fade.color = gradient;

            funnel = OpeningEffects.Make("Funnel", root, Vector3.zero, blend, OpeningShots.FunnelCount);
            var funnelMain = funnel.main;
            funnelMain.simulationSpace = ParticleSystemSimulationSpace.Local;
            funnel.GetComponent<ParticleSystemRenderer>().sortingFudge = 60f;

            boltMaterial = new Material(glow) { name = "MG_OpeningBolt", hideFlags = HideFlags.DontSave };
            boltMaterial.mainTexture = Texture2D.whiteTexture;
            if (boltMaterial.HasProperty("_BaseMap"))
                boltMaterial.SetTexture("_BaseMap", Texture2D.whiteTexture);
            boltMaterial.SetVector("_BaseColor", new Vector4(5f, 5.6f, 7f, 1f));
            for (int i = 0; i < lines.Length; i++)
            {
                var go = new GameObject("Bolt" + i);
                go.transform.SetParent(root, false);
                LineRenderer line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = boltMaterial;
                line.positionCount = BoltPoints;
                line.useWorldSpace = true;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.enabled = false;
                lines[i] = line;
            }

            sky = Object.FindAnyObjectByType<SkySystem>();
            if (sky != null)
                gameCloudSeconds = sky.coverageFollowSeconds;
            weather = WeatherSystem.Active;
            if (weather != null)
            {
                gameFogDensity = weather.rainFogDensity;
                weather.rainFogDensity = StormFogDensity;
                weather.HoldStormLook(1f);
            }
        }

        /// <summary>
        /// 장면표의 시각 t에 맞춰 태풍을 움직인다. 카메라 자리를 정한 뒤에 부른다.
        /// cameraVelocity = 카메라의 월드 속도, planeGround = 비행기 바로 아래 수면.
        /// </summary>
        public void Tick(float before, float t, float dt, Transform view, Vector3 cameraVelocity,
            Vector3 planeGround, Quaternion heading, Vector3 engine)
        {
            foreach (Bolt bolt in Bolts)
            {
                if (before < bolt.time && t >= bolt.time)
                    Strike(bolt, view, engine);
            }
            FadeBolt(dt);

            bool falling = t < OpeningShots.CrashTime;
            if (!falling)
            {
                // 암전 속에서 태풍이 지나간다. 눈을 뜰 때는 하늘이 개고 땅만 조금 젖어 있다.
                Calm(Mathf.Clamp01(1f - (t - OpeningShots.CrashTime) / 0.8f));
                if (t < OpeningShots.WakeStart)
                    RainWetness.DryDownTo(WakeWetness);
                root.gameObject.SetActive(false);
                if (sky != null)
                    sky.coverageFollowSeconds = ClearingSeconds; // 눈을 뜨는 동안 먹구름이 걷힌다
                return;
            }

            // 비: 상자를 카메라 앞에 두고 상대속도 방향으로 뿜는다.
            Vector3 fall = wind * 1.4f + Vector3.down * 21f - cameraVelocity;
            rain.transform.SetPositionAndRotation(view.position + view.forward * 15f, Quaternion.LookRotation(fall));
            var main = rain.main;
            main.startSpeed = fall.magnitude;
            if (!rain.isPlaying)
                rain.Play();

            // 구름 조각은 나는 동안에만. 카메라 앞에 생겨 뒤로 흘러간다.
            scud.transform.SetPositionAndRotation(view.position + cameraVelocity * 1.1f + view.forward * 40f, heading);
            var scudEmission = scud.emission;
            scudEmission.rateOverTime = t < OpeningShots.ChaseEnd ? 16f : 0f;
            if (!scud.isPlaying)
                scud.Play();

            UpdateFunnel(t, planeGround, heading);
        }

        private void UpdateFunnel(float t, Vector3 planeGround, Quaternion heading)
        {
            bool visible = t < OpeningShots.ChaseEnd;
            if (funnel.gameObject.activeSelf != visible)
                funnel.gameObject.SetActive(visible);
            if (!visible)
                return;

            funnel.transform.SetPositionAndRotation(planeGround + heading * OpeningShots.FunnelOffset(t), heading);
            float lit = 1f + 1.6f * StormEffects.FlashIntensity01;
            for (int i = 0; i < funnelPuffs.Length; i++)
            {
                OpeningShots.FunnelPuff(i, t, out Vector3 position, out float size, out float alpha);
                bool spray = i < OpeningShots.FunnelSpray;
                // 줄기는 뒤 하늘보다 조금만 어둡게. 더 어두우면 검은 연기로 읽힌다.
                float shade = (spray ? 0.68f : 0.29f + 0.05f * Mathf.Sin(i * 1.7f)) * lit;
                funnelPuffs[i].position = position;
                funnelPuffs[i].startSize = size;
                funnelPuffs[i].startColor = new Color(shade, shade * 1.08f, shade * 1.2f, (spray ? 0.34f : 0.5f) * alpha);
                funnelPuffs[i].rotation = i * 47f + t * 40f;
                funnelPuffs[i].startLifetime = 100f;
                funnelPuffs[i].remainingLifetime = 50f;
            }
            if (!funnel.isPlaying)
                funnel.Play();
            funnel.SetParticles(funnelPuffs, funnelPuffs.Length);
        }

        /// <summary>벼락 줄기를 긋고 하늘을 번쩍이게 한다.</summary>
        private void Strike(Bolt bolt, Transform view, Vector3 engine)
        {
            Vector3 foot;
            Vector3 top;
            float width;
            if (bolt.distance <= 0f)
            {
                foot = engine;
                top = engine + view.up * 75f + view.right * 22f + view.forward * 30f;
                width = 0.55f;
            }
            else
            {
                Vector3 flat = view.forward;
                flat.y = 0f;
                Vector3 away = Quaternion.Euler(0f, bolt.side, 0f) * flat.normalized;
                foot = view.position + away * bolt.distance;
                foot.y = 0f;
                top = foot + Vector3.up * (view.position.y + 130f) + view.right * (bolt.side > 0f ? 35f : -35f);
                width = 1.7f;
            }

            var random = new System.Random(Mathf.RoundToInt(bolt.time * 100f)); // 게임 난수를 쓰지 않는다
            Vector3[] trunk = Jagged(top, foot, 0.075f, random);
            SetLine(lines[0], trunk, width);
            float length = Vector3.Distance(top, foot);
            for (int i = 1; i < lines.Length; i++)
            {
                Vector3 from = trunk[4 + i * 3];
                Vector3 side = view.right * ((i == 1 ? 1f : -1f) * length * 0.22f) + Vector3.down * (length * 0.24f);
                SetLine(lines[i], Jagged(from, from + side, 0.10f, random), width * 0.45f);
            }
            boltAge = 0f;

            StormEffects storm = StormEffects.Active;
            if (storm != null)
                storm.Strike(Mathf.Max(60f, bolt.distance), 1f);
        }

        /// <summary>두 점 사이를 삐죽삐죽한 선으로 잇는다. 양 끝은 정확히 맞는다.</summary>
        private static Vector3[] Jagged(Vector3 from, Vector3 to, float amount, System.Random random)
        {
            var points = new Vector3[BoltPoints];
            float reach = Vector3.Distance(from, to) * amount;
            for (int i = 0; i < BoltPoints; i++)
            {
                float k = i / (BoltPoints - 1f);
                float loose = Mathf.Sin(k * Mathf.PI) * reach;
                points[i] = Vector3.Lerp(from, to, k) + new Vector3(
                    ((float)random.NextDouble() - 0.5f) * 2f, ((float)random.NextDouble() - 0.5f) * 0.6f,
                    ((float)random.NextDouble() - 0.5f) * 2f) * loose;
            }
            return points;
        }

        private static void SetLine(LineRenderer line, Vector3[] points, float width)
        {
            line.SetPositions(points);
            line.startWidth = width;
            line.endWidth = width * 0.45f;
            line.enabled = true;
        }

        /// <summary>번쩍 켜졌다가 한 번 꺼질 듯하고 다시 빛난 뒤 사라진다.</summary>
        private void FadeBolt(float dt)
        {
            if (boltAge >= BoltSeconds)
                return;
            boltAge += dt;
            float k = boltAge / BoltSeconds;
            float light = k >= 1f ? 0f : (k > 0.35f && k < 0.5f ? 0.25f : 1f - k * k);
            foreach (LineRenderer line in lines)
            {
                line.startColor = line.endColor = new Color(light, light, light, light);
                line.enabled = light > 0f;
            }
        }

        /// <summary>장면이 바뀌면 앞 장면의 비와 구름을 지운다.</summary>
        public void Cut()
        {
            rain.Clear();
            scud.Clear();
            boltAge = BoltSeconds;
            foreach (LineRenderer line in lines)
                line.enabled = false;
        }

        private void Calm(float storm01)
        {
            if (weather != null)
                weather.HoldStormLook(storm01);
        }

        /// <summary>날씨를 돌려놓고 만든 것을 지운다. 끝까지 봤든 건너뛰었든 불린다.</summary>
        public void Release()
        {
            Calm(0f);
            RainWetness.DryDownTo(WakeWetness); // 건너뛰어도 끝까지 본 때와 같은 땅에서 시작한다
            if (weather != null)
                weather.rainFogDensity = gameFogDensity;
            if (sky != null)
                sky.coverageFollowSeconds = gameCloudSeconds;
            Object.Destroy(boltMaterial);
            if (root != null) // 연출 도중 플레이를 멈추면 먼저 지워져 있을 수 있다
                Object.Destroy(root.gameObject);
        }
    }
}
