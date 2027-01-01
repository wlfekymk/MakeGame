using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 식인종, 독사, 전갈, 대왕 크랩, 벌떼, 일반 상어의 싸움. 알아채고, 다가오고, **예고한 뒤** 공격하고,
    /// 빈틈을 보이며 물러난다. 곰은 HazardSource.BearAI, 바다악어는 CrocodileBrain이 따로 맡는다.
    ///
    /// 피해, 체력, 재등장은 HazardSource가 그대로 갖는다. 여기서는 루트를 옮기고 기울이기만 하고, 맞는 순간에
    /// HazardSource.Strike를 부른다. 그래서 스치기만 해도 다치던 접촉 피해는 끈다(ContactSuspended).
    /// 이 생물들의 루트는 가로세로 배율이 달라 자식을 돌리면 찌그러지므로 기울임도 루트에만 준다.
    /// </summary>
    public partial class HazardBrain : MonoBehaviour
    {
        private enum Phase { Idle, Wander, Notice, Approach, Circle, Windup, Strike, Recover, Flee, Return }

        /// <summary>종류별 싸움 성격. 거리는 몸 중심 사이의 수평 거리(m), 시간은 초.</summary>
        private struct Style
        {
            public float sight, leash;
            public float walk, run, turn;
            public float noticeSeconds;
            public float circleSeconds;      // 바로 덤비지 않고 옆으로 도는 시간. 0이면 바로 덤빈다
            public float attackRange;        // 이 안에 들면 예고를 시작한다
            public float windup;             // 예고. 이 동안 피할 수 있다
            public float strikeSeconds, strikeSpeed, strikeReach;
            public float recover;            // 공격 뒤의 빈틈
            public float leanBack, leanForward;
            public float radius;
            public float push;               // 맞은 플레이어가 밀리는 세기
            public bool lying;               // 캡슐을 눕힌 몸. 로컬 +Y가 머리다
            public bool flying, swimming, armored, coward;
            public float keep;               // 몸 중심이 이보다 가까이 붙지 않는다(m). 더 붙으면 카메라가 몸속으로 들어간다
            public float wade;               // 물속으로 이 깊이까지 걸어 들어간다(m). 0이면 마른 땅에만 머문다
            public CombatSound noticeSound, windupSound;
        }

        private const float ThinkDistance = 70f;
        private const float MaxClimb = 0.75f;
        private const float ShoreMargin = 0.2f;
        private const float RetreatSpeed = 4f;
        private const float GiveUpSeconds = 2.5f;
        private const float FleeHealth = 0.35f;
        /// <summary>여럿이 한꺼번에 덤비지 않도록, 누가 공격을 시작하면 다른 적은 이만큼 기다린다.</summary>
        private const float AttackStagger = 0.7f;
        /// <summary>밤에 플레이어를 찾아다니는 걸음의 최저 속도(m/s). 플레이어의 걷기보다 느리다.</summary>
        private const float ProwlSpeed = 1.6f;
        /// <summary>찾아다니다가 플레이어에게서 이만큼 앞에 멈춰 선다(m). 벽 너머에 있을 때의 이야기다.</summary>
        private const float ProwlStop = 3f;
        /// <summary>찾아다니다가 불빛에서 이만큼 바깥에 멈춰 선다(m).</summary>
        private const float FireEdge = 2.5f;

        private static readonly float[] SteerAngles = { 0f, 40f, -40f, 80f, -80f, 125f, -125f };
        private static float nextAttackTime;

        private HazardSource hazard;
        private Style style;
        private Phase phase;
        private float timer;
        private float blockedTimer;
        private float facing;            // 머리가 향한 방향(도)
        private float lean, targetLean;
        private float height;            // 땅에서 루트 중심까지
        private float seaLevel;
        private float circleSide = 1f;
        private float gait;
        private Vector3 home;
        private Vector3 strikeDirection;
        private Vector3 wanderTarget;
        private Vector3 push;
        private bool struck;
        private bool fled;
        private bool circled;            // 이번 공격 전에 이미 한 번 둘레를 돌았다
        private bool ready;
        private bool wasActive = true;
        private uint noise;

        /// <summary>플레이어를 아직 모른다. 이때 맞으면 급소를 찔린다.</summary>
        public bool Unaware => phase == Phase.Idle || phase == Phase.Wander || phase == Phase.Return;

        /// <summary>몸이 보여 줄 위협 자세(0~1). 공격을 예고하고 덮치는 동안에만 끝까지 올라가, 자세만 보고도 피할 때를 안다.</summary>
        public float Menace
        {
            get
            {
                if (hazard != null && hazard.IsDying)
                    return 0f;
                switch (phase)
                {
                    case Phase.Windup:
                    case Phase.Strike:
                        return 1f;
                    case Phase.Notice:
                    case Phase.Approach:
                    case Phase.Circle:
                        return 0.35f;
                    default:
                        return 0f;
                }
            }
        }

        /// <summary>머리가 향한 방향.</summary>
        public Vector3 Forward => Quaternion.Euler(0f, facing, 0f) * Vector3.forward;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => nextAttackTime = 0f;

        /// <summary>스스로 싸우는 종류면 붙이고 돌려준다. 함정처럼 움직이지 않는 것은 null이다.</summary>
        public static HazardBrain TryAttach(HazardSource hazard)
        {
            if (!TryGetStyle(hazard.hazardType, out Style style))
                return null;
            var brain = hazard.gameObject.AddComponent<HazardBrain>();
            brain.hazard = hazard;
            brain.style = style;
            hazard.ContactSuspended = true;
            return brain;
        }

        private static bool TryGetStyle(HazardType type, out Style style)
        {
            switch (type)
            {
                case HazardType.Cannibal:
                    style = new Style
                    {
                        sight = 16f, leash = 34f, walk = 1.2f, run = 6.2f, turn = 300f, noticeSeconds = 0.7f, circleSeconds = 1.1f,
                        attackRange = 2.9f, windup = 0.55f, strikeSeconds = 0.26f, strikeSpeed = 6.5f, strikeReach = 1.9f, keep = 1.5f,
                        recover = 1.1f, leanBack = -16f, leanForward = 24f, radius = 0.35f, push = 2.5f, coward = true,
                        noticeSound = CombatSound.Shout, windupSound = CombatSound.SwingHeavy,
                    };
                    return true;
                case HazardType.VenomousSnake:
                    style = new Style
                    {
                        sight = 5f, leash = 9f, walk = 0.5f, run = 1.7f, turn = 260f, noticeSeconds = 0.6f,
                        attackRange = 2.1f, windup = 0.7f, strikeSeconds = 0.20f, strikeSpeed = 6.5f, strikeReach = 0.95f, keep = 0.75f,
                        recover = 1.7f, leanBack = -20f, leanForward = 4f, radius = 0.12f, push = 0f, lying = true,
                        noticeSound = CombatSound.Hiss, windupSound = CombatSound.Hiss,
                    };
                    return true;
                case HazardType.Scorpion:
                    style = new Style
                    {
                        sight = 4f, leash = 8f, walk = 0.4f, run = 1.4f, turn = 320f, noticeSeconds = 0.4f,
                        attackRange = 1.5f, windup = 0.6f, strikeSeconds = 0.18f, strikeSpeed = 4f, strikeReach = 1.0f, keep = 0.65f,
                        recover = 1.4f, leanBack = -14f, leanForward = 8f, radius = 0.12f, push = 0f, lying = true,
                        noticeSound = CombatSound.Clack, windupSound = CombatSound.Clack,
                    };
                    return true;
                case HazardType.GiantCrab:
                    style = new Style
                    {
                        sight = 8f, leash = 14f, walk = 0.8f, run = 2.0f, turn = 90f, noticeSeconds = 0.6f,
                        attackRange = 2.7f, windup = 0.95f, strikeSeconds = 0.25f, strikeSpeed = 3.5f, strikeReach = 2.3f, keep = 1.9f,
                        recover = 1.9f, leanBack = -14f, leanForward = 10f, radius = 0.6f, push = 4f, armored = true, wade = 0.6f,
                        noticeSound = CombatSound.Clack, windupSound = CombatSound.Clack,
                    };
                    return true;
                case HazardType.BeeSwarm:
                    style = new Style
                    {
                        sight = 7f, leash = 14f, walk = 0.6f, run = 3.4f, turn = 999f, noticeSeconds = 0.5f,
                        attackRange = 1.6f, windup = 0.45f, strikeSeconds = 0.35f, strikeSpeed = 5f, strikeReach = 1.1f, keep = 0.75f,
                        recover = 1.6f, radius = 0.3f, push = 0f, flying = true,
                        noticeSound = CombatSound.Buzz, windupSound = CombatSound.Buzz,
                    };
                    return true;
                case HazardType.Shark:
                    style = new Style
                    {
                        sight = 20f, leash = 45f, walk = 1.6f, run = 4.2f, turn = 110f, noticeSeconds = 0.4f, circleSeconds = 3.2f,
                        attackRange = 7f, windup = 0.7f, strikeSeconds = 1.0f, strikeSpeed = 9f, strikeReach = 2.1f, keep = 1.75f,
                        recover = 2.6f, leanForward = 0f, radius = 0.5f, push = 4f, lying = true, swimming = true,
                        noticeSound = CombatSound.WaterRush, windupSound = CombatSound.WaterRush,
                    };
                    return true;
                default:
                    style = default;
                    return false;
            }
        }

        private void Start()
        {
            home = transform.position;
            seaLevel = SpawnLandPlacement.ResolveSeaLevel();
            noise = unchecked((uint)(hazard.stableKey * 73856093) ^ 0x9E3779B9u) | 1u;

            // 눕힌 몸은 로컬 +Y가 월드 -X로 누워 있다. 머리 방향으로 바꿔 기억한다.
            facing = transform.eulerAngles.y + (style.lying ? -90f : 0f);
            if (style.lying)
            {
                Vector3 head = transform.up;
                facing = Mathf.Atan2(head.x, head.z) * Mathf.Rad2Deg;
            }

            height = style.flying ? 1.4f : 0.4f;
            if (!style.swimming)
            {
                Vector3 ground = CaveVolume.SnapToGround(home);
                float above = home.y - ground.y;
                if (above > 0.02f && above < 2.5f)
                    height = above;
            }
            circleSide = Roll() < 0.5f ? -1f : 1f;
            ready = true;
            Enter(Phase.Idle);
        }

        /// <summary>0~1 난수. 재현되는 값이고, 플레이 중 재컴파일에도 살아남도록 정수 하나로만 든다.</summary>
        private float Roll()
        {
            noise ^= noise << 13;
            noise ^= noise >> 17;
            noise ^= noise << 5;
            return (noise & 0xFFFFFF) / 16777216f;
        }

        /// <summary>처음 자리와 땅 높이를 재고 나서 움직일 준비가 끝났는가.</summary>
        public bool IsReady => ready;

        /// <summary>맞았다. 플레이어를 알아채고 밀려나며, 센 공격이면 준비하던 공격이 끊긴다.</summary>
        public void OnHit(Vector3 away, float distance, bool interrupt)
        {
            push = away * (distance * 7f);   // 아래 감쇠(7/초)와 곱하면 모두 합쳐 distance만큼 밀린다
            if (BreakRaid())
                return;
            if (Unaware)
                Enter(Phase.Approach);
            else if (interrupt && (phase == Phase.Windup || phase == Phase.Circle))
                Enter(Phase.Recover);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (!ready || dt <= 0f || hazard == null || !hazard.enabled)
                return;

            if (TickRaid(dt))      // 배를 들이받으러 온 상어
                return;

            if (hazard.IsActive != wasActive)
            {
                wasActive = hazard.IsActive;
                if (wasActive)
                {
                    transform.position = home;
                    lean = targetLean = 0f;
                    push = Vector3.zero;
                    fled = false;
                    Enter(Phase.Idle);
                    Pose(1f);
                }
            }
            if (!wasActive)
                return;

            Transform player = GroundWalker.FindPlayer();
            if (player == null)
                return;
            Vector3 toPlayer = player.position + Vector3.up * 0.9f - transform.position;
            if (toPlayer.sqrMagnitude > ThinkDistance * ThinkDistance)
                return;

            ApplyPush(dt);
            if (hazard.IsStaggered)
            {
                targetLean = style.leanBack;
                Pose(dt);
                return;
            }

            Think(dt, player, toPlayer);
            KeepApart(dt, player);
            hazard.IncomingScale = IncomingScale(toPlayer);
            Pose(dt);
        }

        /// <summary>
        /// 지금 맞으면 피해가 몇 배인가. 단단한 등딱지를 가진 게는 앞에서 때리면 절반만 들어가고,
        /// 집게를 내려친 뒤의 빈틈에는 더 들어간다. 세게 치면 등딱지를 무시한다(HazardSource가 처리).
        /// </summary>
        private float IncomingScale(Vector3 toPlayer)
        {
            if (phase == Phase.Recover)
                return style.armored ? 1.5f : 1.2f;
            if (!style.armored)
                return 1f;
            toPlayer.y = 0f;
            return Vector3.Angle(Forward, toPlayer) < 75f ? 0.5f : 1f;
        }

        private void Enter(Phase next)
        {
            phase = next;
            blockedTimer = 0f;
            switch (next)
            {
                case Phase.Idle:
                    timer = 2.5f + Roll() * 4f;
                    targetLean = 0f;
                    break;
                case Phase.Wander:
                {
                    float angle = Roll() * Mathf.PI * 2f, range = (style.swimming ? 10f : 3f) + Roll() * (style.swimming ? 12f : 5f);
                    wanderTarget = home + new Vector3(Mathf.Cos(angle) * range, 0f, Mathf.Sin(angle) * range);
                    timer = 9f;
                    break;
                }
                case Phase.Notice:
                    timer = style.noticeSeconds;
                    targetLean = style.leanBack * 0.5f;
                    CombatSounds.PlayAt(style.noticeSound, transform.position, 0.9f);
                    break;
                case Phase.Approach:
                    timer = 0f;
                    targetLean = style.leanForward * 0.25f;
                    break;
                case Phase.Circle:
                    circled = true;
                    timer = style.circleSeconds * (0.5f + Roll());
                    circleSide = Roll() < 0.4f ? -circleSide : circleSide;
                    targetLean = 0f;
                    break;
                case Phase.Windup:
                    timer = style.windup;
                    targetLean = style.leanBack;
                    nextAttackTime = Time.time + AttackStagger;
                    CombatSounds.PlayAt(style.windupSound, transform.position, 0.85f, 1.1f);
                    break;
                case Phase.Strike:
                    timer = style.strikeSeconds;
                    struck = false;
                    targetLean = style.leanForward;
                    break;
                case Phase.Recover:
                    circled = false;
                    timer = style.recover;
                    targetLean = style.leanForward * 0.4f;
                    break;
                case Phase.Flee:
                    timer = 3f;
                    fled = true;
                    targetLean = style.leanForward * 0.5f;
                    break;
                case Phase.Return:
                    timer = 20f;
                    targetLean = 0f;
                    break;
            }
        }

        private void Think(float dt, Transform player, Vector3 toPlayer)
        {
            Vector3 flat = toPlayer;
            flat.y = 0f;
            float distance = flat.magnitude;
            Vector3 toHome = home - transform.position;
            toHome.y = 0f;
            timer -= dt;

            bool reachable = CanReach(player, toPlayer);
            // 모닥불 곁의 플레이어에게는 먼저 덤비지 않는다. 맞은 직후에는 불빛도 막지 못한다.
            bool repelled = !style.swimming && !hazard.Provoked && NightRules.IsFirelit(player.position);
            float sight = style.swimming ? style.sight : style.sight * NightRules.SightScale;
            bool fighting = phase != Phase.Idle && phase != Phase.Wander && phase != Phase.Return;
            if (fighting && phase != Phase.Strike && phase != Phase.Windup
                && (!reachable || repelled || toHome.magnitude > style.leash || distance > sight * 1.7f || blockedTimer > GiveUpSeconds))
            {
                Enter(Phase.Return);
                return;
            }

            switch (phase)
            {
                case Phase.Idle:
                case Phase.Wander:
                case Phase.Return:
                    if (reachable && !repelled && toHome.magnitude < style.leash * 0.7f && Sees(flat, distance, sight, player))
                    {
                        Enter(Phase.Notice);
                        break;
                    }
                    if (hazard.Prowling && Prowl(dt, flat, distance))
                        break;
                    Roam(dt, toHome);
                    break;

                case Phase.Notice:
                    Face(flat, dt);
                    if (timer <= 0f)
                        Enter(Phase.Approach);
                    break;

                case Phase.Approach:
                {
                    if (style.coward && !fled && hazard.currentHealth < hazard.maxHealth * FleeHealth)
                    {
                        Enter(Phase.Flee);
                        break;
                    }
                    Face(flat, dt);
                    float hold = style.circleSeconds > 0f && !circled ? style.attackRange + 1.2f : style.attackRange;
                    if (distance > hold)
                        Move(toPlayer, style.run, dt);
                    else if (style.circleSeconds > 0f && !circled)
                        Enter(Phase.Circle);
                    else if (Time.time >= nextAttackTime)
                        Enter(Phase.Windup);
                    break;
                }

                case Phase.Circle:
                {
                    // 거리를 지키며 옆으로 돈다. 틈을 보다가 차례가 오면 덤빈다.
                    Face(style.swimming ? Vector3.Cross(Vector3.up, flat) * circleSide : flat, dt);
                    Vector3 around = Vector3.Cross(Vector3.up, flat).normalized * circleSide;
                    float wanted = style.attackRange + 0.6f;
                    Vector3 drift = flat.normalized * Mathf.Clamp(distance - wanted, -1f, 1f);
                    Vector3 heading = around + drift;
                    if (style.swimming)
                        heading.y = Mathf.Clamp(toPlayer.y, -1f, 1f) * 0.5f;
                    if (!Move(heading, style.swimming ? style.run * 0.9f : 2f, dt))
                        circleSide = -circleSide;
                    if (distance > style.attackRange + 4f)
                        Enter(Phase.Approach);
                    else if (timer <= 0f && Time.time >= nextAttackTime)
                        Enter(Phase.Windup);
                    break;
                }

                case Phase.Windup:
                    Face(flat, dt);
                    if (!style.armored && !style.lying && distance > style.strikeReach)
                        Move(toPlayer, style.run * 0.5f, dt);    // 다가서며 팔을 치켜든다
                    strikeDirection = toPlayer.normalized;
                    // 옆으로 돌던 상어는 몸을 돌리는 데 시간이 걸린다. 다 돌아본 뒤에야 덮친다.
                    if (distance > style.attackRange * 1.6f)
                        Enter(Phase.Approach);
                    else if (timer <= 0f && (Vector3.Angle(Forward, flat) < 30f || timer < -1.5f))
                        Enter(Phase.Strike);
                    break;

                case Phase.Strike:
                    // 방향은 예고가 끝난 순간에 정해졌다. 그래서 옆으로 비키면 빗나간다.
                    // 상어만 스쳐 지나가고, 나머지는 몸이 닿기 전에 멈춘다.
                    if (style.swimming)
                        Move(PassBy(strikeDirection, flat, distance), style.strikeSpeed, dt, false);
                    else if (distance > style.keep)
                        Move(strikeDirection, Mathf.Min(style.strikeSpeed, (distance - style.keep) / dt), dt, false);
                    if (!struck && InReach(player, toPlayer))
                    {
                        struck = true;
                        hazard.Strike(style.push);
                    }
                    if (timer <= 0f)
                        Enter(Phase.Recover);
                    break;

                case Phase.Recover:
                    if (style.swimming)
                    {
                        // 물고 지나쳐 멀어진 뒤 다시 돌아온다.
                        Vector3 on = Forward;
                        on.y = 0f;
                        on = PassBy(on, flat, distance);
                        Face(on, dt, 2f);
                        Move(on, style.run, dt);
                    }
                    else if (timer < style.recover * 0.5f && distance < style.attackRange && !style.armored)
                        Move(-flat, style.flying ? style.run : 1.4f, dt);
                    if (timer <= 0f)
                        Enter(Phase.Approach);
                    break;

                case Phase.Flee:
                    Face(-flat, dt);
                    Move(-flat, style.run * 1.05f, dt);
                    if (timer <= 0f)
                        Enter(Phase.Approach);
                    break;
            }
        }

        /// <summary>플레이어가 파고들면 그만큼 물러선다. 겹치면 카메라가 몸속으로 들어가 속이 빈 껍데기가 보인다.</summary>
        private void KeepApart(float dt, Transform player)
        {
            if (style.swimming || Unaware)
                return;
            Vector3 away = transform.position - player.position;
            away.y = 0f;
            float gap = style.keep - away.magnitude;
            if (gap <= 0.02f)
                return;
            away = away.sqrMagnitude > 0.0001f ? away.normalized : -Forward;
            Step(away * Mathf.Min(gap, RetreatSpeed * dt), away);    // 벽에 막히면 그대로 둔다
        }

        /// <summary>플레이어에게 닿을 만큼 가까우면 곧장 뚫고 가지 않고 옆으로 비켜 지나가는 방향.</summary>
        private Vector3 PassBy(Vector3 heading, Vector3 toPlayer, float distance)
        {
            if (distance > style.keep + 0.3f || distance < 0.01f)
                return heading;
            Vector3 toward = toPlayer / distance;
            float into = Vector3.Dot(heading, toward);
            if (into <= 0f)
                return heading;
            Vector3 aside = heading - toward * into;
            if (aside.sqrMagnitude < 0.09f)
                aside += Vector3.Cross(Vector3.up, toward) * circleSide;
            if (distance < style.keep)
                aside -= toward * 0.5f;
            return aside.normalized;
        }

        /// <summary>
        /// 밤손님의 걸음. 플레이어 쪽으로 다가가며 머물 자리도 함께 옮긴다. 불빛 가장자리와 코앞에서는
        /// 멈춰 서서 바라본다. 길이 막혔으면 false이고, 그때는 평소처럼 서성이며 다른 길을 찾는다.
        /// </summary>
        private bool Prowl(float dt, Vector3 flat, float distance)
        {
            if (blockedTimer > GiveUpSeconds)
                return false;

            home = transform.position;
            Face(flat, dt);
            if (distance < ProwlStop || NightRules.IsFirelit(transform.position, FireEdge))
                return true;
            Move(flat, Mathf.Max(ProwlSpeed, style.walk), dt);
            return true;
        }

        /// <summary>싸우지 않을 때. 제자리를 지키거나 둘레를 어슬렁거린다.</summary>
        private void Roam(float dt, Vector3 toHome)
        {
            if (phase == Phase.Return)
            {
                Face(toHome, dt);
                if (toHome.magnitude < 1.5f || timer <= 0f || !Move(home - transform.position, style.walk * 1.8f, dt) && blockedTimer > GiveUpSeconds)
                    Enter(Phase.Idle);
                return;
            }
            if (phase == Phase.Idle)
            {
                if (style.swimming)
                    Move(Forward, style.walk * 0.6f, dt);
                if (timer <= 0f)
                    Enter(Phase.Wander);
                return;
            }

            Vector3 to = wanderTarget - transform.position;
            to.y = 0f;
            Face(to, dt, 0.35f);
            if (to.magnitude < 1f || timer <= 0f || !Move(style.swimming ? Forward : to, style.walk, dt))
                Enter(Phase.Idle);
        }

        /// <summary>이 생물이 플레이어에게 갈 수 있는 곳에 플레이어가 있는가.</summary>
        private bool CanReach(Transform player, Vector3 toPlayer)
        {
            float surface = OceanWaves.VisualSurfaceY(player.position, seaLevel);
            float submersion = surface - player.position.y;
            if (style.swimming)
                return submersion > 0.9f && Mathf.Abs(toPlayer.y) < 14f;
            return submersion < 0.9f && Mathf.Abs(toPlayer.y) < 3.5f;
        }

        /// <summary>눈앞이면 멀리서도, 등 뒤면 가까이 와야 알아챈다.</summary>
        private bool Sees(Vector3 flat, float distance, float sight, Transform player)
        {
            float range = style.flying || Vector3.Angle(Forward, flat) < 95f ? sight : sight * 0.4f;
            return distance < range && PlayerCombat.HasLineOfSight(transform.position + Vector3.up * 0.4f, player.position + Vector3.up * 0.9f, transform);
        }

        private bool InReach(Transform player, Vector3 toPlayer)
        {
            Vector3 flat = toPlayer;
            flat.y = 0f;
            float vertical = style.swimming ? 1.4f : 1.7f;
            return flat.magnitude <= style.strikeReach && Mathf.Abs(toPlayer.y) <= vertical
                && (flat.magnitude < 0.6f || Vector3.Angle(strikeDirection, toPlayer) < 65f)
                && PlayerCombat.HasLineOfSight(transform.position + Vector3.up * 0.3f, player.position + Vector3.up * 0.9f, transform);
        }

        private void Face(Vector3 direction, float dt, float rate = 1f)
        {
            if (direction.x * direction.x + direction.z * direction.z < 0.0001f)
                return;
            facing = Mathf.MoveTowardsAngle(facing, Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg, style.turn * rate * dt);
        }

        /// <summary>그쪽으로 나아간다. 막혔으면 옆으로 돌아가고, 갈 곳이 없으면 false다.</summary>
        private bool Move(Vector3 direction, float speed, float dt, bool steer = true)
        {
            if (style.swimming)
                return Swim(direction, speed, dt);

            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return true;
            direction.Normalize();

            int tries = steer ? SteerAngles.Length : 1;
            for (int i = 0; i < tries; i++)
            {
                Vector3 candidate = Quaternion.Euler(0f, SteerAngles[i], 0f) * direction;
                if (!Step(candidate * (speed * dt), candidate))
                    continue;
                blockedTimer = i < 3 ? 0f : blockedTimer + dt;
                gait += speed * dt;
                return true;
            }
            blockedTimer += dt;
            return false;
        }

        /// <summary>한 걸음. 물, 절벽, 벽이 막으면 움직이지 않고 false다.</summary>
        private bool Step(Vector3 delta, Vector3 direction)
        {
            Vector3 here = transform.position;
            Vector3 centre = here + Vector3.up * Mathf.Max(0f, style.radius + 0.25f - height);
            Vector3 step = CreatureMotion.ResolveObstacleMotion(transform, centre, delta, style.radius, out bool blocked);
            if (blocked)
                return false;

            Vector3 next = here + step;
            float feet = here.y - height;
            Vector3 probe = next + direction * (style.radius + 0.25f) + Vector3.down * height;
            if (!GroundWalker.Ground(probe, out float ahead) || Mathf.Abs(ahead - feet) > MaxClimb)
                return false;
            // 물가에 놓인 생물은 처음부터 이 한계보다 낮은 곳에 서 있을 수 있다. 더 높은 곳으로 가는 걸음은 막지 않는다.
            float lowest = seaLevel + (style.wade > 0f ? -style.wade : ShoreMargin);
            if (ahead < lowest && ahead <= feet + 0.01f)
                return false;
            if (GroundWalker.Ground(next + Vector3.down * height, out float ground))
                next.y = Mathf.Lerp(here.y, ground + height, 0.35f);
            transform.position = next;
            return true;
        }

        /// <summary>물속에서는 수면과 바닥 사이에서 위아래로도 움직인다.</summary>
        private bool Swim(Vector3 direction, float speed, float dt)
        {
            if (direction.sqrMagnitude < 0.0001f)
                return true;
            Vector3 next = transform.position + direction.normalized * (speed * dt);
            bool hasBed = SeabedGenerator.TrySampleSeabed(next, out float seabed);
            if (hasBed && seabed > seaLevel - 1.6f)
            {
                blockedTimer += dt;
                return false;    // 너무 얕은 곳까지는 따라오지 않는다
            }
            float top = seaLevel - 0.55f, bottom = hasBed ? seabed + 0.6f : seaLevel - 40f;
            next.y = Mathf.Clamp(next.y, Mathf.Min(bottom, top), top);
            Vector3 step = next - transform.position;
            Vector3 flat = CreatureMotion.ResolveObstacleMotion(transform, transform.position, step, style.radius, out bool blocked);
            if (blocked)
            {
                blockedTimer += dt;
                return false;
            }
            transform.position += new Vector3(flat.x, step.y, flat.z);
            gait += speed * dt;
            blockedTimer = 0f;
            return true;
        }

        private void ApplyPush(float dt)
        {
            if (push.sqrMagnitude < 0.01f)
                return;
            if (style.swimming)
                Swim(push, push.magnitude, dt);
            else if (!Step(push * dt, push.normalized))
                push = Vector3.zero;
            push *= Mathf.Exp(-7f * dt);
        }

        /// <summary>머리 방향과 기울임을 몸에 준다. 벌떼는 HazardSource가 돌리므로 회전하지 않는다.</summary>
        private void Pose(float dt)
        {
            if (style.flying)
                return;
            float rate = phase == Phase.Strike ? 26f : 9f;
            lean = Mathf.Lerp(lean, targetLean, 1f - Mathf.Exp(-rate * dt));
            float sway = Mathf.Sin(gait * (style.swimming ? 1.6f : 4.2f)) * (style.lying ? 7f : 3f);
            Quaternion body = Quaternion.Euler(0f, facing, 0f);
            // 눕힌 몸은 구불거리도록 좌우로, 선 몸은 걸음에 맞춰 옆으로 기운다.
            body *= style.lying ? Quaternion.Euler(lean, sway, 0f) : Quaternion.Euler(lean, 0f, sway);
            transform.rotation = style.lying ? body * LyingBody : body;
        }

        /// <summary>HazardSpawner가 캡슐을 눕힌 회전(z 90도)에서 머리(+Y)가 앞(+Z)을 보게 하는 회전.</summary>
        private static readonly Quaternion LyingBody = Quaternion.Euler(0f, 90f, 0f) * Quaternion.Euler(0f, 0f, 90f);
    }
}
