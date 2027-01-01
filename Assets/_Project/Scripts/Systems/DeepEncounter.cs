using UnityEngine;
using UnityEngine.SceneManagement;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 난바다를 항해할 때 가끔 일어나는 만남. 배보다 훨씬 큰 그림자가 뒤에서 나타나 배 밑을 지나가거나,
    /// 고래가 옆에서 떠올라 숨을 뿜고 꼬리를 들며 잠긴다. 공격도 충돌도 없고 저장하지도 않는다.
    ///
    /// 물 위에서는 깊은 물체가 거의 비치지 않으므로 그림자는 바다 셰이더(MGOcean)가 전역 값 두 개를 읽어
    /// 그린다. 그 밑에는 실제 고래 모델이 헤엄치고 있어 물에 뛰어들면 정체가 보인다.
    /// 난수는 이 컴포넌트만 쓰는 System.Random이라 월드 생성 순서에 영향이 없다.
    /// </summary>
    public class DeepEncounter : MonoBehaviour
    {
        private enum Phase { Waiting, Shadow, Whale }

        private const float OpenSeaDistance = 300f;     // 섬에서 이만큼 떨어져야 시간이 쌓인다
        private const float AbortDistance = 130f;       // 섬에 이만큼 다가가면 서둘러 사라진다(바닥에 묻히지 않게)
        private const float ShadowScale = 1.9f;         // 그림자의 주인은 길이 27m. 떠오르는 고래(14m)보다 훨씬 크다
        private const float ShadowHalfLength = 7.1f * ShadowScale;

        private static readonly int ShadowId = Shader.PropertyToID("_MG_DeepShadow");
        private static readonly int ShadowDirId = Shader.PropertyToID("_MG_DeepShadowDir");

        private readonly System.Random rng = new System.Random();
        private Phase state = Phase.Waiting;
        private float waitLeft;
        private bool metOnce;

        private DeepCreatureVisual creature;
        private ParticleSystem jet;     // 솟는 물줄기
        private ParticleSystem drops;   // 낱낱이 보이는 물방울
        private ParticleSystem mist;    // 줄기를 감싸고 뒤에 남는 흰 김
        private float blowing = -1f;    // 숨을 뿜기 시작한 뒤의 시간(초). 음수면 쉬는 중
        private AudioSource voice;
        private AudioClip call;
        private AudioClip blow;
        private WorldMapManager worldMap;

        private Vector3 anchor;         // 배를 부드럽게 따라가는 기준점
        private Vector3 lastRaft;
        private Vector3 raftDirection = Vector3.forward;
        private Vector3 direction;
        private Vector3 sideways;
        private float lateral;
        private float along;
        private float time;
        private float fade;
        private float tail;
        private int cue;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            ClearShadow();
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                if (FindAnyObjectByType<DeepEncounter>() == null)
                    new GameObject("DeepEncounter").AddComponent<DeepEncounter>();
            };
        }

        private static void ClearShadow() => Shader.SetGlobalVector(ShadowId, Vector4.zero);

        private void Start()
        {
            waitLeft = Range(25f, 55f);
        }

        private void OnDestroy() => ClearShadow();

        private float Range(float min, float max) => Mathf.Lerp(min, max, (float)rng.NextDouble());

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            RaftSailing sailing = RaftSailing.Active;
            bool aboard = sailing != null && sailing.TryGetComponent(out RaftStructure raft) && raft.IsRiderAboard;

            if (state == Phase.Waiting)
            {
                if (!aboard || sailing.NearestIslandDistance < OpenSeaDistance)
                    return;
                TrackHeading(sailing, dt);
                waitLeft -= dt;
                if (waitLeft <= 0f)
                    Begin(!metOnce || rng.NextDouble() < 0.7 ? Phase.Shadow : Phase.Whale, sailing);
                return;
            }

            if (sailing != null)
            {
                // 배에서 뛰어내려 들여다보는 동안에도 만남은 끝까지 이어진다.
                anchor = Vector3.Lerp(anchor, sailing.transform.position, 1f - Mathf.Exp(-3f * dt));
                if (sailing.NearestIslandDistance < AbortDistance)
                    fade = Mathf.Max(0f, fade - dt * 0.5f);
            }

            time += dt;
            bool running = state == Phase.Shadow ? UpdateShadow(dt) : UpdateWhale(dt);
            if (!running || fade <= 0f || creature == null)
                End();
        }

        /// <summary>촬영과 자동 검사용. 기다리지 않고 바로 시작한다. 배가 없거나 이미 만나는 중이면 false.</summary>
        public static bool StartNow(bool whale)
        {
            var self = FindAnyObjectByType<DeepEncounter>();
            RaftSailing sailing = RaftSailing.Active;
            if (self == null || sailing == null || self.state != Phase.Waiting)
                return false;
            self.raftDirection = Vector3.ProjectOnPlane(sailing.transform.forward, Vector3.up).normalized;
            self.Begin(whale ? Phase.Whale : Phase.Shadow, sailing);
            return self.state != Phase.Waiting;
        }

        private void TrackHeading(RaftSailing sailing, float dt)
        {
            Vector3 position = sailing.transform.position;
            Vector3 moved = Vector3.ProjectOnPlane(position - lastRaft, Vector3.up);
            lastRaft = position;
            if (moved.magnitude > 0.3f * dt && moved.magnitude < 20f * dt)
                raftDirection = Vector3.Slerp(raftDirection, moved.normalized, 1f - Mathf.Exp(-2f * dt));
        }

        private void Begin(Phase next, RaftSailing sailing)
        {
            creature = DeepCreatureVisual.Create(transform, DeepCreature.Whale);
            if (creature == null)
            {
                waitLeft = 60f; // 모델을 아직 못 읽었다. 나중에 다시 해 본다
                return;
            }

            state = next;
            time = 0f;
            cue = 0;
            fade = 1f;
            anchor = sailing.transform.position;
            float side = rng.NextDouble() < 0.5 ? -1f : 1f;
            direction = Quaternion.Euler(0f, side * Range(8f, 24f), 0f) * raftDirection;
            direction = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
            sideways = Vector3.Cross(Vector3.up, direction) * side;
            lateral = next == Phase.Shadow ? Range(-2f, 3f) : Range(24f, 32f);
            along = next == Phase.Shadow ? ShadowStart : Range(2f, 12f);
            creature.transform.localScale = Vector3.one * (next == Phase.Shadow ? ShadowScale : 1f);
        }

        private void End()
        {
            ClearShadow();
            if (creature != null)
                Destroy(creature.gameObject);
            creature = null;
            metOnce = true;
            state = Phase.Waiting;
            blowing = -1f;
            waitLeft = Range(200f, 380f);
        }

        // ── 그림자 ───────────────────────────────────────────────────────────────

        private const float ShadowStart = -62f;
        private const float ShadowEnd = 78f;

        /// <summary>배를 기준으로 한 그림자의 앞지르는 빠르기(m/s). 배 밑에서는 거의 나란히 흐르며 머문다.</summary>
        public static float ShadowSpeed(float along) =>
            Mathf.Lerp(1.5f, 4.4f, Mathf.SmoothStep(0f, 1f, (Mathf.Abs(along - 2f) - 6f) / 16f));

        /// <summary>그림자 주인의 깊이(m). 배 밑을 지날 때 가장 얕고, 앞으로 빠져나가며 깊이 잠긴다.</summary>
        public static float ShadowDepth(float along)
        {
            float near = Mathf.SmoothStep(0f, 1f, 1f - Mathf.Abs(along) / 62f);
            return Mathf.Lerp(24f, 12.5f, near) + 16f * Mathf.SmoothStep(0f, 1f, (along - 40f) / 38f);
        }

        private bool UpdateShadow(float dt)
        {
            float speed = ShadowSpeed(along);
            along += speed * dt;
            float depth = ShadowDepth(along);
            Vector3 position = anchor + direction * along + sideways * (lateral + 5f * Mathf.Sin(along * 0.03f));
            position.y = SeaLevel() - depth;

            float pitch = Mathf.Atan2(ShadowDepth(along + 1f) - depth, 2.2f) * Mathf.Rad2Deg;
            creature.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction, Vector3.up) * Quaternion.Euler(pitch, 0f, 0f));
            creature.Swim(dt, 0.75f, 1f, 0f);
            tail += 0.75f * dt;

            float strength = Mathf.Clamp01((along - ShadowStart) / 22f) * (1f - Mathf.SmoothStep(0f, 1f, (along - 44f) / 32f));
            Shader.SetGlobalVector(ShadowId, new Vector4(position.x, position.z, ShadowHalfLength, strength * fade));
            Shader.SetGlobalVector(ShadowDirId, new Vector4(direction.x, direction.z, Mathf.Sin(tail),
                1f - DayNightCycle.RainDaylight01));

            if (cue == 0 && along > -34f)
            {
                cue = 1;
                Say(true, position, 0.55f, 0.72f);
            }
            if (cue == 1 && along > -12f)
            {
                cue = 2;
                if (!metOnce)
                    CombatHudUI.ShowNotice("배 밑으로 거대한 그림자가 지나갑니다.");
            }
            return along < ShadowEnd;
        }

        // ── 떠오르는 고래 ────────────────────────────────────────────────────────

        private const float RiseSeconds = 7f;
        private const float BreathSeconds = 11f;
        private const int Breaths = 3;
        private const float DiveAt = RiseSeconds + BreathSeconds * Breaths - 3f;
        private const float WhaleSeconds = DiveAt + 13f;

        /// <summary>떠오르는 고래의 자세. height는 수면 기준 몸통 중심(m), pitch는 숙인 각(도), lift는 꼬리를 든 정도(m).</summary>
        public static void WhalePose(float t, out float height, out float pitch, out float lift)
        {
            float rise = Mathf.SmoothStep(0f, 1f, t / RiseSeconds);
            float cycle = Mathf.Cos((t - RiseSeconds) / BreathSeconds * Mathf.PI * 2f);
            float cruise = Mathf.Lerp(-2.3f, -0.75f, 0.5f + 0.5f * cycle);
            height = Mathf.Lerp(-15f, cruise, rise);
            pitch = -24f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / RiseSeconds));
            lift = 0f;
            if (t < DiveAt)
                return;
            float u = t - DiveAt;
            height = Mathf.Lerp(height, -3.4f, Mathf.SmoothStep(0f, 1f, u / 4f)) - 2.2f * Mathf.Pow(Mathf.Max(0f, u - 5f), 1.35f);
            pitch = 52f * Mathf.SmoothStep(0f, 1f, u / 4.2f);
            lift = 0.9f * Mathf.SmoothStep(0f, 1f, (u - 1f) / 3f);
        }

        private bool UpdateWhale(float dt)
        {
            WhalePose(time, out float height, out float pitch, out float lift);
            bool diving = time > DiveAt;
            along += (diving ? 0.9f : 0.5f) * dt;
            Vector3 position = anchor + direction * along + sideways * (lateral + time * 0.12f);
            position.y = OceanWaves.VisualSurfaceY(position, SeaLevel()) + height - (1f - fade) * 12f;
            creature.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction, Vector3.up) * Quaternion.Euler(pitch, 0f, 0f));
            creature.Swim(dt, 1.1f, diving ? 0.35f : 0.8f, lift);

            if (cue < Breaths && time > RiseSeconds + cue * BreathSeconds - 0.3f)
            {
                cue++;
                blowing = 0f;
                Say(false, creature.transform.TransformPoint(DeepCreatureVisual.WhaleBlowhole), 0.9f, Range(0.92f, 1.06f));
            }
            if (blowing >= 0f)
                Blow(dt);
            if (cue == Breaths && time > DiveAt + 6.5f)
            {
                cue++;
                Say(true, position, 0.5f, 1f);
            }
            return time < WhaleSeconds;
        }

        private const float BlowSeconds = 1.5f;

        /// <summary>
        /// 한 번 뿜는 동안 매 프레임 숨구멍에서 조금씩 내보낸다. 한꺼번에 터뜨리면 덩어리째 떠올라
        /// 몸에서 떨어져 보인다. 처음이 가장 세고 갈수록 낮아진다.
        /// </summary>
        private void Blow(float dt)
        {
            if (jet == null)
                BuildSpray();
            float u = blowing / BlowSeconds;
            blowing += dt;
            if (u >= 1f)
            {
                blowing = -1f;
                return;
            }

            Vector3 from = creature.transform.TransformPoint(DeepCreatureVisual.WhaleBlowhole);
            from.y = Mathf.Max(from.y, OceanWaves.VisualSurfaceY(from, SeaLevel()) + 0.05f); // 물결에 잠긴 순간에도 수면에서 솟는다
            float light = Mathf.Lerp(0.16f, 1f, DayNightCycle.RainDaylight01);
            float power = Mathf.Lerp(1f, 0.55f, u);
            float step = Mathf.Min(dt, 0.1f);
            Puff(jet, 110f * step, from, 3f * power, 12f * power, 0.17f, 0.22f, 0.46f, 0.9f, 1.7f, 0.65f, 0.95f, light);
            Puff(drops, 150f * step, from, 4f * power, 13f * power, 0.20f, 0.07f, 0.17f, 0.9f, 1.9f, 0.75f, 1f, light);
            Puff(mist, 55f * step, from, 0.6f, 9f * power, 0.24f, 0.45f, 0.9f, 1.3f, 2.8f, 0.30f, 0.50f, light);
        }

        private void Puff(ParticleSystem ps, float count, Vector3 from, float slow, float fast, float spread, float small, float big,
            float shortLife, float longLife, float faint, float solid, float light)
        {
            int whole = Mathf.FloorToInt(count + (float)rng.NextDouble()); // 프레임 속도와 상관없이 같은 양
            for (int i = 0; i < whole; i++)
            {
                float speed = Range(slow, fast);
                float turn = Range(0f, Mathf.PI * 2f), lean = Range(0f, spread);
                Vector3 velocity = new Vector3(Mathf.Cos(turn) * lean, 1f, Mathf.Sin(turn) * lean) * speed - direction * (0.06f * speed);
                float white = Range(0.90f, 1f) * light;
                var emit = new ParticleSystem.EmitParams
                {
                    position = from + velocity * Range(0f, 0.016f),
                    velocity = velocity,
                    startSize = Range(small, big),
                    startLifetime = Range(shortLife, longLife),
                    startColor = new Color(white * 0.97f, white * 0.99f, white, Range(faint, solid)),
                };
                ps.Emit(emit, 1);
            }
        }

        private void BuildSpray()
        {
            // 물방울과 김의 그림은 회색이 섞여 있어 그대로 쓰면 연기처럼 보인다. 재질 색으로 흰빛까지 올린다.
            Material water = OpeningEffects.MakeMaterial(OpeningEffects.BakeDrops(), false);
            water.SetVector("_BaseColor", new Vector4(1.5f, 1.5f, 1.5f, 1f));
            Material soft = OpeningEffects.MakeMaterial(OpeningEffects.BakePuff(), false);
            soft.SetVector("_BaseColor", new Vector4(2.3f, 2.3f, 2.3f, 1f));

            jet = OpeningEffects.Make("WhaleJet", transform, Vector3.zero, water, 240);
            OpeningEffects.Grow(jet, 0.7f, 2.6f, 0f);
            Fall(jet, 0.8f, 0.5f, 0.06f, 1.4f);
            drops = OpeningEffects.Make("WhaleDrops", transform, Vector3.zero, soft, 340);
            OpeningEffects.Grow(drops, 1f, 0.6f, 0f);
            Fall(drops, 1.1f, 0.25f, 0.03f, 1.2f);
            mist = OpeningEffects.Make("WhaleMist", transform, Vector3.zero, soft, 180);
            OpeningEffects.Grow(mist, 0.6f, 2.8f, 0.05f);
            OpeningEffects.Drag(mist, 1.7f);
            var main = mist.main;
            main.gravityModifier = 0.06f;
        }

        /// <summary>무게와 공기 저항을 주고, 날아가는 쪽으로 늘여 물줄기로 보이게 한다.</summary>
        private static void Fall(ParticleSystem ps, float gravity, float drag, float stretch, float length)
        {
            var main = ps.main;
            main.gravityModifier = gravity;
            OpeningEffects.Drag(ps, drag);
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = stretch;
            renderer.lengthScale = length;
        }

        // ── 소리와 참조 ──────────────────────────────────────────────────────────

        private void Say(bool isCall, Vector3 position, float volume, float pitch)
        {
            if (voice == null)
            {
                var child = new GameObject("WhaleVoice");
                child.transform.SetParent(transform, false);
                voice = child.AddComponent<AudioSource>();
                voice.playOnAwake = false;
                voice.spatialBlend = 0.8f;
                voice.rolloffMode = AudioRolloffMode.Linear;
                voice.minDistance = 12f;
                voice.maxDistance = 120f;
                voice.dopplerLevel = 0f;
                call = Resources.Load<AudioClip>("Audio/Deep/whale_call");
                blow = Resources.Load<AudioClip>("Audio/Deep/whale_blow");
            }
            AudioClip clip = isCall ? call : blow;
            if (clip == null)
                return;
            // 물 위에서는 울음이 뱃바닥을 타고 낮게 들린다. 물속에서는 온몸으로 들린다.
            if (isCall && UnderwaterAmbience.IsUnderwater)
                volume = 1f;
            voice.transform.position = position;
            voice.pitch = pitch;
            voice.PlayOneShot(clip, volume * (AudioManager.Instance != null ? AudioManager.Instance.sfxVolume : 0.7f));
        }

        private float SeaLevel()
        {
            if (worldMap == null)
                worldMap = FindAnyObjectByType<WorldMapManager>();
            return worldMap != null ? worldMap.seaLevel : 0f;
        }
    }
}
