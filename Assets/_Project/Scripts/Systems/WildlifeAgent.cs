using UnityEngine;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>땅 위 생물 공통의 걷기. 땅에 붙고, 물과 절벽과 바위를 피해 돈다. 판단은 하위 클래스가 한다.</summary>
    public abstract class GroundWalker : MonoBehaviour
    {
        private const float ActiveDistance = 160f;
        private const float MaxClimb = 0.75f;
        private static readonly float[] SteerAngles = { 0f, 35f, -35f, 75f, -75f, 120f, -120f };

        private static PlayerController cachedPlayer;
        private static float nextPlayerSearch;

        /// <summary>도메인 리로드를 끈 에디터에서 이전 실행의 플레이어를 붙들지 않게 한다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            cachedPlayer = null;
            nextPlayerSearch = 0f;
        }

        /// <summary>플레이어 위치. 못 찾으면 null이고, 1초에 한 번만 다시 찾는다.</summary>
        public static Transform FindPlayer()
        {
            if (cachedPlayer == null && Time.unscaledTime >= nextPlayerSearch)
            {
                nextPlayerSearch = Time.unscaledTime + 1f;
                cachedPlayer = FindAnyObjectByType<PlayerController>();
            }
            return cachedPlayer != null ? cachedPlayer.transform : null;
        }

        protected WildlifeVisual visual;
        protected Vector3 home;
        protected float bodyRadius = 0.3f;
        protected float shoreMargin = 0.35f;
        protected float seaLevel;
        protected System.Random rng;
        protected float currentSpeed;

        private WildlifeModel model;
        private Color tint = Color.white;
        private float phaseSeed;
        private int phaseSlot;
        private float groundPitch;
        private Vector3 settledAt;
        private bool started;
        private bool settled;          // 선 자리에 다 붙어 땅을 다시 잴 필요가 없다
        private float farTime;         // 멀리 있어 건너뛴 시간
        private int debrisSeen;        // 마지막으로 비켜선 잔해 배치 번호

        /// <summary>종류와 개체 난수를 정한다. AddComponent 직후 한 번 부른다.</summary>
        protected void Configure(WildlifeModel wildlifeModel, int seed)
        {
            model = wildlifeModel;
            rng = new System.Random(seed);
            phaseSeed = (float)rng.NextDouble();
            phaseSlot = seed & 3;
            float shade = Mathf.Lerp(0.82f, 1.08f, (float)rng.NextDouble());
            float warm = Mathf.Lerp(-0.04f, 0.04f, (float)rng.NextDouble());
            tint = new Color(shade + warm, shade, shade - warm);
        }

        protected virtual void Start()
        {
            home = transform.position;
            seaLevel = SpawnLandPlacement.ResolveSeaLevel();
            started = true;
        }

        /// <summary>0~1 난수. 플레이 중 재컴파일로 rng가 사라지면 다시 만든다.</summary>
        protected float Roll()
        {
            if (rng == null)
                rng = new System.Random(GetHashCode());
            return (float)rng.NextDouble();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (!started || dt <= 0f)
                return;

            Transform player = FindPlayer();
            Vector3 toPlayer = player != null ? player.position - transform.position : Vector3.one * 9999f;
            bool near = toPlayer.sqrMagnitude < ActiveDistance * ActiveDistance;

            // 모델과 재질은 플레이어가 처음 다가올 때 만든다. 섬 50개의 생물을 시작할 때 다 만들지 않는다.
            if (near && visual == null && WildlifeVisual.ClaimBuildFrame())
            {
                visual = WildlifeVisual.Create(transform, model, tint, phaseSeed);
                if (visual == null)
                {
                    enabled = false;    // 재료가 없는 개체가 만들 차례를 계속 차지하지 않게 한다
                    return;
                }
            }
            if (visual == null)
                return;
            if (debrisSeen != CrashDebris.LayoutVersion)
            {
                debrisSeen = CrashDebris.LayoutVersion;
                StepOffDebris();
            }

            bool show = near && ShouldShow();
            if (visual.gameObject.activeSelf != show)
                visual.gameObject.SetActive(show);
            if (!near)
                return;

            // 45m 밖에서는 두 프레임, 90m 밖에서는 네 프레임에 한 번만 움직인다(건너뛴 시간은 다음에 합친다).
            farTime += dt;
            float range = toPlayer.magnitude;
            visual.SetDistance(range);
            int skip = range > 90f ? 3 : range > 45f ? 1 : 0;
            if (((Time.frameCount + phaseSlot) & skip) != 0)
                return;
            dt = Mathf.Min(farTime, 0.1f);
            farTime = 0f;
            Think(dt, player, toPlayer);
        }

        /// <summary>지금 몸이 보여야 하는가(잡혀서 사라진 동안 false).</summary>
        protected virtual bool ShouldShow() => true;

        /// <summary>한 프레임의 판단과 이동. 플레이어 근처에 있을 때만 불린다.</summary>
        protected abstract void Think(float dt, Transform player, Vector3 toPlayer);

        /// <summary>
        /// 방향 쪽으로 돌면서 나아간다. 갈 곳이 모두 막혀 있으면 멈추고 false를 돌려준다.
        /// </summary>
        protected bool Drive(Vector3 direction, float targetSpeed, float turnSpeed, float dt)
        {
            direction.y = 0f;
            bool open = true;
            if (targetSpeed > 0.01f && direction.sqrMagnitude > 0.0001f)
            {
                direction.Normalize();
                open = TrySteer(ref direction);
                if (!open)
                    targetSpeed = 0f;
                float wanted = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
                float yaw = Mathf.MoveTowardsAngle(transform.eulerAngles.y, wanted, turnSpeed * dt);
                float facing = Mathf.Abs(Mathf.DeltaAngle(yaw, wanted));
                targetSpeed *= Mathf.Lerp(1f, 0.2f, facing / 110f);    // 먼저 돌고 나서 속도를 낸다
                transform.rotation = Quaternion.Euler(groundPitch, yaw, 0f);
            }
            currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed, (targetSpeed > currentSpeed ? 6f : 9f) * dt);

            Vector3 position = transform.position;
            Vector3 forward = Quaternion.Euler(0f, transform.eulerAngles.y, 0f) * Vector3.forward;
            if (currentSpeed > 0.01f)
            {
                Vector3 step = CreatureMotion.ResolveObstacleMotion(transform, position + Vector3.up * (bodyRadius + 0.25f),
                    forward * (currentSpeed * dt), bodyRadius, out bool blocked);
                if (blocked)
                {
                    currentSpeed = 0f;
                    open = false;
                }
                position += step;
            }

            if (currentSpeed > 0.01f || (position - settledAt).sqrMagnitude > 0.0004f)
                settled = false;
            if (settled)
                return open;

            // 땅에 붙는다. 앞뒤 두 점의 높이차로 몸을 비탈에 맞춰 기울인다.
            if (Ground(position, out float y))
            {
                position.y = Mathf.Lerp(position.y, y, 1f - Mathf.Exp(-14f * dt));
                settled = currentSpeed <= 0.01f && Mathf.Abs(position.y - y) < 0.01f;
                settledAt = position;
                if (currentSpeed > 0.01f)
                {
                    float reach = Mathf.Max(bodyRadius, 0.25f);
                    if (Ground(position + forward * reach, out float ahead) && Ground(position - forward * reach, out float behind))
                    {
                        float slope = -Mathf.Atan2(ahead - behind, reach * 2f) * Mathf.Rad2Deg;
                        groundPitch = Mathf.Lerp(groundPitch, Mathf.Clamp(slope, -32f, 32f), 1f - Mathf.Exp(-6f * dt));
                    }
                }
            }
            transform.position = position;
            transform.rotation = Quaternion.Euler(groundPitch, transform.eulerAngles.y, 0f);
            return open;
        }

        /// <summary>물가·절벽이 아닌 방향을 고른다.</summary>
        private bool TrySteer(ref Vector3 direction)
        {
            float y = transform.position.y;
            float look = 0.9f + bodyRadius;
            bool inDebris = CrashDebris.Overlaps(transform.position, DebrisClearance);    // 이미 겹쳤으면 어느 쪽으로든 걸어 나온다
            for (int i = 0; i < SteerAngles.Length; i++)
            {
                Vector3 candidate = Quaternion.Euler(0f, SteerAngles[i], 0f) * direction;
                if (!Ground(transform.position + candidate * look, out float ahead))
                    continue;
                if (ahead < seaLevel + shoreMargin || Mathf.Abs(ahead - y) > MaxClimb)
                    continue;
                if (!inDebris && CrashDebris.Overlaps(transform.position + candidate * look, DebrisClearance))
                    continue;
                direction = candidate;
                return true;
            }
            return false;
        }

        /// <summary>좌석과 짐에서 몸 가운데를 띄우는 거리(m). 몸통은 옆보다 앞뒤로 길다.</summary>
        private float DebrisClearance => bodyRadius * 1.5f + 0.15f;

        /// <summary>
        /// 비행기 잔해는 짐승보다 나중에 흩어진다. 그 속에 서 있게 된 짐승을 가장 가까운 빈 땅으로 한 번 옮긴다.
        /// </summary>
        private void StepOffDebris()
        {
            Vector3 from = transform.position;
            if (!CrashDebris.Overlaps(from, DebrisClearance))
                return;
            for (int i = 0; i < 48; i++)
            {
                float reach = 0.8f + 0.8f * (i / 12);
                Vector3 to = from + Quaternion.Euler(0f, i * 30f + (i / 12) * 15f, 0f) * Vector3.forward * reach;
                if (CrashDebris.Overlaps(to, DebrisClearance) || !Ground(to, out float y)
                    || y < seaLevel + shoreMargin || Mathf.Abs(y - from.y) > MaxClimb
                    || Physics.CheckSphere(new Vector3(to.x, y + bodyRadius + 0.25f, to.z), bodyRadius,
                        Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    continue;
                home += to - from;
                to.y = y;
                transform.position = to;
                settled = false;
                return;
            }
        }

        /// <summary>그 자리의 땅 높이. 땅이 없으면 false.</summary>
        internal static bool Ground(Vector3 at, out float y)
        {
            // 동굴 안에서는 동굴 바닥을 쓴다(곰과 같은 규칙). 위에서 재면 동굴 위 산등성이로 튀어 오른다.
            if (CaveVolume.TryGetFloor(at, out y))
                return true;
            Vector3 snapped = SpawnLandPlacement.SnapToGroundWithHit(at, out bool hit);
            y = hit ? snapped.y + ForestDecor.CoverLift(snapped) : snapped.y;    // 보이는 모래는 지형보다 조금 위에 있다
            return hit;
        }

        /// <summary>고개를 이 지점으로 돌릴 각도(도).</summary>
        protected float YawTo(Vector3 offset)
        {
            return Mathf.DeltaAngle(transform.eulerAngles.y, Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg);
        }
    }

    /// <summary>
    /// 순한 짐승(사냥감과 구경거리). 풀을 뜯고, 어슬렁거리고, 플레이어가 다가오면 고개를 들었다가 달아난다.
    ///
    /// **사냥 규칙은 HuntableCreature가 그대로 갖는다.** 달아나는 속도는 플레이어보다 느리고 금방 지치므로
    /// 창을 들고 쫓아가면 언제나 잡을 수 있다. 여기서는 잡힌 동안 몸을 숨기는 것까지만 한다.
    /// </summary>
    public class WildlifeAgent : GroundWalker
    {
        private enum Mood { Rest, Walk, Flee }

        private const float BoltStamina = 0.35f;
        private const float TiredSeconds = 4.5f;

        /// <summary>종류별 성격.</summary>
        private struct Habit
        {
            public float walk, run, turn;      // m/s, m/s, 도/s
            public float notice, bolt;         // 알아채는 거리, 달아나기 시작하는 거리
            public float roam;                 // 처음 자리에서 돌아다니는 반경
            public float graze;                // 쉴 때 고개를 숙이는 각도
            public float radius, shore;
            public Vector3 colliderCenter;     // 사냥감만 쓴다
            public float colliderRadius, colliderLength;
        }

        private static Habit HabitOf(WildlifeModel model)
        {
            switch (model)
            {
                case WildlifeModel.Deer:
                    return new Habit { walk = 0.95f, run = 4.3f, turn = 190f, notice = 15f, bolt = 7f, roam = 14f, graze = 78f, radius = 0.32f, shore = 0.5f,
                        colliderCenter = new Vector3(0f, 0.78f, 0.05f), colliderRadius = 0.42f, colliderLength = 1.6f };
                case WildlifeModel.Boar:
                    return new Habit { walk = 0.8f, run = 3.9f, turn = 170f, notice = 11f, bolt = 5f, roam = 12f, graze = 30f, radius = 0.34f, shore = 0.4f,
                        colliderCenter = new Vector3(0f, 0.50f, 0.05f), colliderRadius = 0.42f, colliderLength = 1.6f };
                case WildlifeModel.Goat:
                    return new Habit { walk = 0.85f, run = 4.1f, turn = 200f, notice = 13f, bolt = 6f, roam = 13f, graze = 62f, radius = 0.30f, shore = 0.4f,
                        colliderCenter = new Vector3(0f, 0.62f, 0.05f), colliderRadius = 0.40f, colliderLength = 1.4f };
                case WildlifeModel.Monkey:
                    return new Habit { walk = 0.9f, run = 4.8f, turn = 320f, notice = 14f, bolt = 6.5f, roam = 11f, graze = 25f, radius = 0.16f, shore = 0.4f };
                case WildlifeModel.Turtle:
                    return new Habit { walk = 0.16f, run = 0.24f, turn = 22f, notice = 5f, bolt = 2.5f, roam = 7f, graze = 8f, radius = 0.4f, shore = 0.12f };
                default:
                    return new Habit { walk = 0.45f, run = 3.4f, turn = 210f, notice = 9f, bolt = 4.5f, roam = 10f, graze = 6f, radius = 0.2f, shore = 0.2f };
            }
        }

        private Habit habit;
        private HuntableCreature prey;
        private WildBond bond;             // 길들일 수 있는 종류만 있다
        private Mood mood = Mood.Rest;
        private float timer;
        private float stamina = 1f;
        private float tiredTimer;
        private float headTimer;
        private float headPitch;
        private float headYaw;
        private Vector3 goal;
        private bool wasAvailable = true;
        private float vanishTimer;

        /// <summary>화면에 보여 줄 이름.</summary>
        public static string DisplayName(WildlifeModel model)
        {
            switch (model)
            {
                case WildlifeModel.Deer: return "사슴";
                case WildlifeModel.Boar: return "멧돼지";
                case WildlifeModel.Goat: return "들염소";
                case WildlifeModel.Monkey: return "원숭이";
                case WildlifeModel.Turtle: return "바다거북";
                default: return "왕도마뱀";
            }
        }

        /// <summary>구경거리 생물을 만든다.</summary>
        public static void Spawn(Transform parent, WildlifeModel model, Vector3 position, float yaw, float scale, int seed)
        {
            var go = new GameObject("Wild_" + model);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * scale;
            Attach(go, model, seed);
        }

        /// <summary>
        /// CreatureSpawner가 만든 육상 사냥감 캡슐을 진짜 짐승으로 바꾼다. 캡슐 메시를 걷어 내고 콜라이더를
        /// 새 몸에 맞춘다. 모델이 없으면 false를 돌려주고 손대지 않는다(호출부가 예전 외형을 만든다).
        /// </summary>
        public static bool TryDressPrey(GameObject go, WildlifeModel model, Vector3 ground, float scale, int seed)
        {
            var capsule = go.GetComponent<CapsuleCollider>();
            if (capsule == null || !WildlifeVisual.IsReady(model))
                return false;

            DestroyImmediate(go.GetComponent<MeshRenderer>());
            DestroyImmediate(go.GetComponent<MeshFilter>());
            go.transform.localScale = Vector3.one * scale;
            go.transform.position = ground;
            Habit habit = HabitOf(model);
            capsule.direction = 2;
            capsule.center = habit.colliderCenter;
            capsule.radius = habit.colliderRadius;
            capsule.height = habit.colliderLength;
            Attach(go, model, seed);
            return true;
        }

        private static void Attach(GameObject go, WildlifeModel model, int seed)
        {
            var agent = go.AddComponent<WildlifeAgent>();
            agent.habit = HabitOf(model);
            agent.bodyRadius = agent.habit.radius;
            agent.shoreMargin = agent.habit.shore;
            agent.Configure(model, seed);
            agent.timer = agent.Roll() * 6f;
            agent.bond = WildBond.Attach(go, model, seed);
        }

        protected override void Start()
        {
            base.Start();
            prey = GetComponent<HuntableCreature>();
            wasAvailable = prey == null || prey.IsAvailable;
        }

        protected override bool ShouldShow() => prey == null || prey.IsAvailable || vanishTimer > 0f;

        protected override void Think(float dt, Transform player, Vector3 toPlayer)
        {
            float distance = new Vector2(toPlayer.x, toPlayer.z).magnitude;
            if (prey != null && !UpdateHunted(dt))
                return;
            if (bond != null && bond.IsCharmed)
            {
                ComeForFood(dt, toPlayer, distance);
                return;
            }

            timer -= dt;
            tiredTimer -= dt;
            stamina = Mathf.Min(1f, stamina + dt * 0.10f);
            switch (mood)
            {
                case Mood.Rest:
                    Drive(Vector3.zero, 0f, habit.turn, dt);
                    if (distance < habit.bolt && stamina > BoltStamina && tiredTimer <= 0f)
                        StartFlee(toPlayer);
                    else if (timer <= 0f)
                        StartWalk();
                    break;

                case Mood.Walk:
                {
                    Vector3 toGoal = goal - transform.position;
                    toGoal.y = 0f;
                    bool open = Drive(toGoal, habit.walk, habit.turn * 0.5f, dt);
                    if (distance < habit.bolt && stamina > BoltStamina)
                        StartFlee(toPlayer);
                    else if (!open || timer <= 0f || toGoal.sqrMagnitude < 0.5f)
                        StartRest(3f + Roll() * 8f);
                    break;
                }

                case Mood.Flee:
                {
                    // 멀어지되 처음 자리에서 너무 벗어나지 않게 조금 끌어당긴다.
                    Vector3 away = -new Vector3(toPlayer.x, 0f, toPlayer.z).normalized;
                    Vector3 back = home - transform.position;
                    back.y = 0f;
                    away += back * Mathf.Clamp01(back.magnitude / (habit.roam * 3f) - 0.4f) / Mathf.Max(back.magnitude, 0.01f) * 1.5f;
                    stamina -= dt * 0.30f;
                    bool open = Drive(away, habit.run, habit.turn, dt);
                    if (stamina <= 0f)
                    {
                        // 지치면 꼭 TiredSeconds 동안 서 있는다. 창을 들고 쫓아가면 반드시 따라잡는 구간이다.
                        tiredTimer = TiredSeconds;
                        StartRest(TiredSeconds + Roll() * 2f);
                    }
                    else if (!open || distance > habit.notice * 1.4f)
                        StartRest(1.5f + Roll() * 2f);
                    break;
                }
            }
            UpdateHead(dt, distance, toPlayer);
        }

        /// <summary>
        /// 사냥당한 뒤의 연출. 맞혔으면 바로 사라지고, 놓쳤으면 2.5초 동안 달아난 뒤 사라진다.
        /// 정상적으로 움직여도 되면 true.
        /// </summary>
        private bool UpdateHunted(float dt)
        {
            bool available = prey.IsAvailable;
            if (wasAvailable && !available)
                vanishTimer = prey.LastHuntSucceeded || (bond != null && bond.ConsumeLeft()) ? 0f : 2.5f;
            if (!wasAvailable && available)
                StartRest(4f);
            wasAvailable = available;

            var capsule = GetComponent<CapsuleCollider>();
            if (capsule != null && capsule.enabled != available)
                capsule.enabled = available;
            if (available)
                return true;

            if (vanishTimer > 0f)
            {
                vanishTimer -= dt;
                Transform player = FindPlayer();
                if (player != null)
                    Drive(transform.position - player.position, habit.run * 1.35f, habit.turn * 1.5f, dt);
                visual.PoseGround(dt, currentSpeed, 0f, 0f, 0f);
            }
            return false;
        }

        /// <summary>내민 먹이를 보고 다가오거나, 받아먹거나, 다 먹고 곁에 서 있는다. 이때는 달아나지 않는다.</summary>
        private void ComeForFood(float dt, Vector3 toPlayer, float distance)
        {
            StartRest(2f);
            bool eating = bond.IsEating;
            Drive(toPlayer, !eating && distance > PetRules.FeedDistance * 0.75f ? habit.walk * 1.8f : 0f, habit.turn, dt);
            float yaw = YawTo(toPlayer);
            visual.PoseGround(dt, currentSpeed, eating ? 45f : -4f, eating || Mathf.Abs(yaw) > 100f ? 0f : yaw, 0f);
        }

        private void StartRest(float seconds)
        {
            mood = Mood.Rest;
            timer = seconds;
            headTimer = 0f;
        }

        private void StartWalk()
        {
            float angle = Roll() * Mathf.PI * 2f;
            float radius = Mathf.Sqrt(Roll()) * habit.roam;
            goal = home + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            mood = Mood.Walk;
            timer = 6f + Roll() * 10f;
        }

        private void StartFlee(Vector3 toPlayer)
        {
            mood = Mood.Flee;
            headTimer = 0f;
        }

        /// <summary>고개: 뛸 때는 앞, 플레이어를 알아채면 그쪽, 아니면 풀을 뜯거나 두리번거린다.</summary>
        private void UpdateHead(float dt, float distance, Vector3 toPlayer)
        {
            headTimer -= dt;
            if (mood == Mood.Flee)
            {
                headPitch = 6f;
                headYaw = 0f;
            }
            else if (distance < habit.notice)
            {
                headPitch = -4f;
                headYaw = YawTo(toPlayer);
                if (Mathf.Abs(headYaw) > 100f)
                    headYaw = 0f;
            }
            else if (headTimer <= 0f)
            {
                headTimer = 2f + Roll() * 5f;
                bool graze = mood == Mood.Rest && Roll() < 0.6f;
                headPitch = graze ? habit.graze : Roll() * 8f;
                headYaw = graze ? 0f : (Roll() - 0.5f) * 70f;
            }
            visual.PoseGround(dt, currentSpeed, headPitch, headYaw, 0f);
        }
    }

    /// <summary>
    /// 바다악어의 움직임. 물가에 엎드려 입을 벌리고 있다가, 가까이 온 플레이어에게 짧게 돌진한다.
    /// 피해·체력·재등장은 HazardSource가 그대로 맡고(닿으면 피해), 여기서는 몸을 옮기기만 한다.
    /// </summary>
    public class CrocodileBrain : GroundWalker
    {
        private const float WatchDistance = 14f;
        private const float LungeDistance = 6.5f;
        private const float LeashDistance = 13f;
        private const float LungeSpeed = 6.2f;     // 플레이어가 달리면 벗어날 수 있도록 짧게만 낸다
        private const float LungeSeconds = 1.5f;
        private const float RestSeconds = 3.2f;
        /// <summary>덮치기 전 예고. 입을 한껏 벌리고 머리를 들어 몸을 튼다.</summary>
        private const float WarnSeconds = 0.75f;

        private HazardSource hazard;
        private float lungeTimer;
        private float restTimer;
        private float warnTimer;
        private int bitesBefore;
        private float snapTimer;
        private float gape;

        /// <summary>
        /// HazardSpawner가 만든 상자에서 보이는 메시를 걷고, 판정 상자를 머리와 몸통에 맞춘다(꼬리는 뺀다).
        /// </summary>
        public static void ShapeBody(GameObject go)
        {
            DestroyImmediate(go.GetComponent<MeshRenderer>());
            DestroyImmediate(go.GetComponent<MeshFilter>());
            var box = go.GetComponent<BoxCollider>();
            if (box == null)
                return;
            box.center = new Vector3(0f, 0.33f, 0.62f);
            box.size = new Vector3(0.95f, 0.72f, 2.9f);
        }

        /// <summary>HazardSpawner가 만든 위험 요소에 붙인다.</summary>
        public static void Attach(GameObject go, int seed)
        {
            var brain = go.AddComponent<CrocodileBrain>();
            brain.bodyRadius = 0.45f;
            brain.shoreMargin = 0.05f;
            brain.Configure(WildlifeModel.Crocodile, seed);
        }

        protected override void Start()
        {
            base.Start();
            hazard = GetComponent<HazardSource>();
            if (hazard != null)
                hazard.ContactSuspended = true;
        }

        protected override bool ShouldShow() => hazard == null || hazard.IsActive || hazard.IsDying;

        protected override void Think(float dt, Transform player, Vector3 toPlayer)
        {
            if (hazard != null && !hazard.IsActive)
            {
                lungeTimer = 0f;
                warnTimer = 0f;
                currentSpeed = 0f;
                // 쓰러지는 동안 몸은 HazardSource가 옮기고, 여기서는 힘없이 입을 벌린 자세만 잡는다.
                if (hazard.IsDying)
                    visual.PoseGround(dt, 0f, 0f, 0f, 0.6f);
                return;
            }

            // 맞아서 움찔하는 동안에는 멈춘다. 돌진도 끊긴다.
            if (hazard != null && hazard.IsStaggered)
            {
                if (lungeTimer > 0f)
                    restTimer = RestSeconds;
                lungeTimer = 0f;
                // warnTimer는 멈춰만 둔다. 0으로 되돌리면 연타하는 동안 한 번도 돌진하지 못한다.
                currentSpeed = 0f;
                hazard.ContactSuspended = true;
                visual.PoseGround(dt, 0f, 0f, 0f, 0.5f);
                return;
            }

            toPlayer.y = 0f;
            float distance = toPlayer.magnitude;
            Vector3 toHome = home - transform.position;
            toHome.y = 0f;
            restTimer -= dt;
            float yaw = 0f;

            if (lungeTimer > 0f)
            {
                // 돌진: 입을 벌리고 달려들어 코앞에서 다문다.
                lungeTimer -= dt;
                Drive(toPlayer, distance > 1.6f ? LungeSpeed : 0.6f, 150f, dt);
                snapTimer = distance < 2.6f ? Mathf.Repeat(snapTimer + dt, 0.7f) : 0f;
                gape = snapTimer < 0.45f ? 1f : 0f;
                bool bitten = hazard != null && hazard.ContactCount != bitesBefore;   // 돌진 한 번에 한 번만 문다
                if (bitten || lungeTimer <= 0f || toHome.magnitude > LeashDistance)
                {
                    lungeTimer = 0f;
                    restTimer = RestSeconds;
                }
            }
            else if (distance < LungeDistance && restTimer <= 0f)
            {
                // 덮치기 전에 몸부터 튼다. 이 짧은 순간이 플레이어에게는 경고다.
                Drive(toPlayer, 0.5f, 110f, dt);
                gape = 1f;
                warnTimer += dt;
                if (warnTimer >= WarnSeconds && Mathf.Abs(YawTo(toPlayer)) < 25f)
                {
                    warnTimer = 0f;
                    lungeTimer = LungeSeconds;
                    bitesBefore = hazard != null ? hazard.ContactCount : 0;
                }
            }
            else if (toHome.magnitude > 1.5f && distance > LungeDistance)
            {
                Drive(toHome, 0.7f, 45f, dt);
                gape = 0f;
            }
            else
            {
                Drive(Vector3.zero, 0f, 0f, dt);
                yaw = distance < WatchDistance ? YawTo(toPlayer) * 0.5f : 0f;
                gape = distance < WatchDistance ? 0.75f : 0.35f + 0.15f * Mathf.Sin(Time.time * 0.4f);   // 입을 벌려 몸을 식힌다
            }
            if (distance >= LungeDistance)
                warnTimer = 0f;
            if (hazard != null)
                hazard.ContactSuspended = lungeTimer <= 0f;   // 돌진할 때만 문다. 쉬는 동안 닿아도 피해가 없다

            // 배를 땅에 붙인 자세라 아래턱만 벌리면 땅에 박힌다. 벌린 만큼 머리를 함께 든다.
            visual.PoseGround(dt, currentSpeed, -14f * gape, Mathf.Clamp(yaw, -30f, 30f), gape);
        }
    }
}
