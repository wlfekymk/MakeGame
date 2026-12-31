using System.Collections.Generic;
using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>
    /// 길들인 동물 한 마리의 몸과 움직임. 곁을 따라다니고, 기다리고, 먹이를 받아먹고, 종류에 따라 돕는다.
    /// 다치거나 죽지 않는다. 배가 고프면 돕지 않을 뿐 떠나지 않는다.
    /// 언제 부르고 무엇을 주워 오는지는 PetSystem이 정한다.
    /// </summary>
    public class PetCompanion : GroundWalker
    {
        private const float StartFollowDistance = 5.5f;
        private const float StopFollowDistance = 2.4f;
        private const float SlotGap = 1.8f;             // 같은 쪽에 서는 앞뒤 두 마리의 간격
        private const float RunSpeed = 8.8f;            // 플레이어가 달려도 뒤처지지 않는다
        private const float LostDistance = 45f;
        private const float StuckDistance = 9f;
        private const float StuckSeconds = 5f;
        private const float ChargeSpeed = 6.5f;
        private const float ChargeSeconds = 4f;
        private const float ChargeReach = 2f;
        /// <summary>한 번 비켜설 때 걷는 시간과, 자리가 없을 때 쉬었다 다시 해 보는 시간(초).</summary>
        private const float YieldSeconds = 4f;
        private const float YieldRest = 1f;
        /// <summary>막혔을 때 다른 쪽을 고르기 전에 몸을 돌릴 틈(초)과, 차례로 살펴보는 방향(도).</summary>
        private const float DetourSeconds = 0.5f;
        private static readonly float[] DetourAngles = { 0f, 70f, -70f, 140f, -140f };

        /// <summary>나와 있는 애완동물 모두. 서로 비켜설 때 본다.</summary>
        private static readonly List<PetCompanion> all = new List<PetCompanion>();
        private static readonly List<(float x, float z)> near = new List<(float x, float z)>();

        /// <summary>플레이어 뒤에서부터 살펴보는 방향(도).</summary>
        private static readonly float[] ArriveAngles = { 180f, 150f, 210f, 120f, 240f, 90f, 270f, 45f, 315f };

        public WildlifeModel Model { get; private set; }
        public int Seed { get; private set; }
        public bool Following { get; private set; } = true;
        /// <summary>배부름(초). 0이면 배가 고프다.</summary>
        public float FullSeconds { get; private set; }
        /// <summary>다음 선물까지 남은 시간(초).</summary>
        public float GiftSeconds { get; set; }
        /// <summary>몇 번째로 따라오는가. 서는 자리를 나누는 데만 쓴다.</summary>
        public int Slot { get; set; }

        private SphereCollider aimCollider;
        private RaftStructure raft;
        private bool dangerNear;
        private bool aboard;               // 뗏목이 부서져 raft가 사라져도 남는다
        private float arriveTimer;
        private HazardSource chargeTarget;
        private float chargeTimer;
        private float chargeRest;
        private bool walking;
        private float stuckTimer;
        private float eatingUntil;
        private float luredUntil;
        private float alertUntil;
        private Vector3 alertPoint;
        private bool yielding;             // 다른 애완동물과 겹쳐 비켜서는 중
        private float yieldTimer;
        private float yieldRest;
        private float detourTimer;
        private int detour;                // 막힐 때마다 넘어가는 DetourAngles의 차례
        private float glanceTimer;
        private float glanceYaw;

        public bool IsHungry => FullSeconds <= 0f;
        public bool IsEating => Time.time < eatingUntil;
        public bool IsAboard => aboard;

        /// <summary>지금 도울 수 있는가. 따라오는 중이고 배가 고프지 않고 땅 위에 있어야 한다.</summary>
        public bool CanHelp => Following && !IsHungry && !IsAboard;

        public string DisplayName => WildlifeAgent.DisplayName(Model);

        /// <summary>애완동물을 만든다. seed가 야생 때와 같으면 털빛도 같다.</summary>
        public static PetCompanion Create(WildlifeModel model, int seed, Vector3 position, float yaw, float scale, float fullSeconds)
        {
            var go = new GameObject("Pet_" + model);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * scale;
            var pet = go.AddComponent<PetCompanion>();
            pet.Model = model;
            pet.Seed = seed;
            pet.FullSeconds = Mathf.Clamp(fullSeconds, 0f, PetRules.MaxFullSeconds);
            pet.bodyRadius = model == WildlifeModel.Monkey ? 0.16f : 0.32f;
            pet.shoreMargin = 0.2f;
            pet.seaLevel = SpawnLandPlacement.ResolveSeaLevel();
            pet.Configure(model, seed);

            // 조준만 받는 트리거라 플레이어의 길을 막지 않고, 던진 창도 그대로 지나간다.
            pet.aimCollider = go.AddComponent<SphereCollider>();
            pet.aimCollider.isTrigger = true;
            pet.aimCollider.radius = model == WildlifeModel.Monkey ? 0.38f : 0.55f;
            pet.aimCollider.center = Vector3.up * (model == WildlifeModel.Monkey ? 0.35f : 0.65f);
            return pet;
        }

        private void OnEnable()
        {
            if (!all.Contains(this))
                all.Add(this);
        }

        private void OnDisable() => all.Remove(this);

        /// <summary>따라오기와 기다리기를 바꾼다.</summary>
        public void SetFollowing(bool follow)
        {
            Following = follow;
            chargeTarget = null;
            walking = false;
            stuckTimer = 0f;
        }

        /// <summary>먹이가 보이는 동안 PetSystem이 매 프레임 부른다.</summary>
        public void Lure() => luredUntil = Time.time + 0.3f;

        /// <summary>먹이 하나를 먹는다.</summary>
        public void Eat()
        {
            FullSeconds = PetRules.AfterMeal(FullSeconds);
            eatingUntil = Time.time + PetRules.EatSeconds;
        }

        /// <summary>시간이 흐른 만큼 배가 꺼진다. 방금 배가 고파졌으면 true다.</summary>
        public bool TickHunger(float dt)
        {
            if (FullSeconds <= 0f)
                return false;
            FullSeconds -= dt;
            if (FullSeconds > 0f)
                return false;
            FullSeconds = 0f;
            return true;
        }

        /// <summary>위험한 쪽을 보고 멈춰 선다(사슴).</summary>
        public void StareAt(Vector3 point)
        {
            alertPoint = point;
            alertUntil = Time.time + 3.5f;
        }

        /// <summary>
        /// 떨어진 동물을 데려온다. PetSystem이 매 프레임 부른다.
        /// 플레이어가 물 위의 뗏목에 있으면 함께 타고, 뭍에 내리면 곁으로 온다.
        /// </summary>
        /// <param name="playerOnLand">플레이어가 뭍에 서 있는가.</param>
        /// <param name="playerRaft">플레이어가 물 위에서 타고 있는 뗏목. 없으면 null.</param>
        public void KeepUp(Transform player, bool playerOnLand, RaftStructure playerRaft)
        {
            if (!Following)
            {
                if (aboard)
                    LeaveRaft();
                return;
            }
            if (playerRaft != null)
            {
                if (raft != playerRaft)
                    BoardRaft(playerRaft);
                return;
            }
            if (!playerOnLand)
                return;    // 헤엄치는 동안에는 물가나 뗏목에서 기다린다

            float distance = (player.position - transform.position).magnitude;
            arriveTimer -= Time.deltaTime;
            if (arriveTimer <= 0f && (aboard || distance > LostDistance || stuckTimer > StuckSeconds))
            {
                arriveTimer = 0.5f;    // 자리를 못 찾아도 매 프레임 다시 찾지 않는다
                if (ArriveNear(player))
                    LeaveRaft();
            }
        }

        private void BoardRaft(RaftStructure target)
        {
            raft = target;
            aboard = true;
            chargeTarget = null;
            currentSpeed = 0f;
            stuckTimer = 0f;
            RefreshAim();
            PlaceOnRaft();
        }

        /// <summary>
        /// 플레이어 가까이에 위험이 있는지 PetSystem이 알려 준다. 싸우는 동안에는 조준을 받지 않는다.
        /// 공격도 E라서, 앞에 끼어든 동물이 공격을 가로채 "기다리기"로 바뀌는 것을 막는다.
        /// </summary>
        public void SetDangerNear(bool near)
        {
            dangerNear = near;
            RefreshAim();
        }

        /// <summary>갑판 위, 싸움 중, 들이받는 중에는 조준을 받지 않는다.</summary>
        private void RefreshAim() => aimCollider.enabled = !aboard && !dangerNear && chargeTarget == null;

        /// <summary>타고 있던 뗏목이 바다에서 부서지면 뭍에 오를 때까지 보이지 않는다.</summary>
        protected override bool ShouldShow() => !aboard || raft != null;

        private void LeaveRaft()
        {
            raft = null;
            aboard = false;
            stuckTimer = 0f;
            walking = false;
            RefreshAim();
        }

        /// <summary>뗏목이 이번 프레임에 다 움직인 뒤에 맞춰 옮긴다. 먼저 옮기면 갑판 위에서 떨린다.</summary>
        private void LateUpdate()
        {
            if (raft != null)
                PlaceOnRaft();
        }

        private void PlaceOnRaft()
        {
            Vector2 size = raft.DeckLocalSize;
            Vector2 center = raft.DeckCenterLocal;
            float side = (Slot & 1) == 0 ? -1f : 1f;
            float x = center.x + side * size.x * 0.25f;
            float z = center.y + size.y * (0.36f - 0.24f * (Slot / 2));
            int cellX = Mathf.FloorToInt(x / RaftStructure.BaseTilePitch);
            int cellZ = Mathf.FloorToInt(z / RaftStructure.BaseTilePitch);
            if (!raft.HasBaseTileAt(cellX, cellZ))
            {
                x = 0f;    // 바닥판이 드문드문한 뗏목에서는 물 위에 서지 않게 가운데로 모인다
                z = (Slot - 1.5f) * 0.4f;
            }
            Transform deck = raft.DeckRoot;
            transform.SetPositionAndRotation(deck.TransformPoint(new Vector3(x, raft.DeckTopLocalY, z)),
                deck.rotation * Quaternion.Euler(0f, side * -25f, 0f));
        }

        /// <summary>플레이어 뒤쪽의 걸을 수 있는 자리로 온다. 마땅한 자리가 없으면 false이고 다음에 다시 찾는다.</summary>
        private bool ArriveNear(Transform player)
        {
            Vector3 origin = player.position;
            Vector3 forward = Quaternion.Euler(0f, player.eulerAngles.y, 0f) * Vector3.forward;
            for (int ring = 0; ring < 2; ring++)
            {
                float reach = ring == 0 ? 6f : 3f;
                for (int i = 0; i < ArriveAngles.Length; i++)
                {
                    Vector3 spot = origin + Quaternion.Euler(0f, ArriveAngles[i] + Slot * 12f, 0f) * forward * reach;
                    if (!Ground(spot, out float y) || y < seaLevel + shoreMargin + 0.1f || Mathf.Abs(y - origin.y) > 2f)
                        continue;
                    if (Crowded(spot, PetSpacing.Enough, false, out _))
                        continue;
                    spot.y = y;
                    // 벽이나 바위 너머로는 오지 않는다.
                    if (Physics.Linecast(origin + Vector3.up * 1.2f, spot + Vector3.up * 0.7f, Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore))
                        continue;
                    transform.SetPositionAndRotation(spot, Quaternion.Euler(0f, player.eulerAngles.y, 0f));
                    currentSpeed = 0f;
                    return true;
                }
            }
            return false;
        }

        /// <summary>그 자리에 선 사람이 뭍에 있는가. 뗏목 갑판이나 물속이면 false다.</summary>
        public static bool IsLand(Vector3 feet, float seaLevel)
        {
            return feet.y > seaLevel - 0.1f && Ground(feet, out float y) && y > seaLevel + 0.1f && feet.y - y < 6f;
        }

        protected override void Think(float dt, Transform player, Vector3 toPlayer)
        {
            toPlayer.y = 0f;
            float distance = toPlayer.magnitude;
            chargeRest -= dt;

            if (aboard)
            {
                Glance(dt, toPlayer, distance);
                visual.PoseGround(dt, 0f, 0f, glanceYaw, 0f);
                return;
            }
            if (IsEating)
            {
                walking = false;    // 멈춰 선 동물로 보고 다른 동물이 비켜선다
                Drive(Vector3.zero, 0f, 0f, dt);
                visual.PoseGround(dt, currentSpeed, 45f, 0f, 0f);
                return;
            }
            if (Time.time < luredUntil)
            {
                walking = false;
                Drive(toPlayer, distance > PetRules.FeedDistance * 0.75f ? Mathf.Clamp(distance, 1.2f, 4f) : 0f, 260f, dt);
                visual.PoseGround(dt, currentSpeed, 0f, YawTo(toPlayer), 0f);
                return;
            }
            if (chargeTarget != null && Charge(dt))
                return;
            if (Time.time < alertUntil && distance < 14f)
            {
                Drive(Vector3.zero, 0f, 0f, dt);
                visual.PoseGround(dt, currentSpeed, -8f, YawTo(alertPoint - transform.position), 0f);
                return;
            }

            if (Following)
                Follow(dt, player, toPlayer, distance);
            else
                Stand(dt, toPlayer);

            Glance(dt, toPlayer, distance);
            visual.PoseGround(dt, currentSpeed, IsHungry && currentSpeed < 0.1f ? 24f : 0f, currentSpeed > 1f ? 0f : glanceYaw, 0f);
        }

        /// <summary>플레이어의 비스듬한 뒤를 따라간다. 가까우면 멈춰 서서 앞을 막지 않는다.</summary>
        private void Follow(float dt, Transform player, Vector3 toPlayer, float distance)
        {
            float side = (Slot & 1) == 0 ? 1f : -1f;
            Vector3 place = Quaternion.Euler(0f, player.eulerAngles.y, 0f) * new Vector3(side * 1.9f, 0f, -1.3f - SlotGap * (Slot / 2));
            Vector3 toPlace = toPlayer + place;
            float left = toPlace.magnitude;

            if (!walking && distance > StartFollowDistance)
                walking = true;
            else if (walking && (left < 0.6f || distance < StopFollowDistance
                || (left < 2.5f && Crowded(transform.position, PetSpacing.TooClose, true, out _))))
                walking = false;    // 설 자리에 다른 동물이 먼저 와 있어도 멈추고, 거기서 비켜선다

            if (!walking)
            {
                stuckTimer = Mathf.Max(0f, stuckTimer - dt);
                Stand(dt, toPlayer);
                return;
            }
            yielding = false;
            // 나란히 걷는 동안에도 조금씩 벌어진다. 옆으로 밀 뿐 가는 방향은 바꾸지 않는다.
            Vector3 heading = toPlace.normalized;
            if (Crowded(transform.position, PetSpacing.Enough, false, out Vector3 away))
                heading += Vector3.ClampMagnitude(away - heading * Vector3.Dot(away, heading), 0.7f);
            bool open = Drive(heading, Mathf.Clamp(left * 1.1f, 1f, RunSpeed), 300f, dt);
            // 길이 막혔거나 한참 따라잡지 못하면 PetSystem이 곁으로 데려온다.
            bool behind = distance > StuckDistance && (!open || currentSpeed < 1f);
            stuckTimer = behind ? stuckTimer + dt : Mathf.Max(0f, stuckTimer - dt);
        }

        /// <summary>제자리에 선다. 다른 애완동물과 겹쳐 있으면 몇 걸음 비켜선다.</summary>
        private void Stand(float dt, Vector3 toPlayer)
        {
            yieldRest -= dt;
            bool crowded = Crowded(transform.position, yielding ? PetSpacing.Enough : PetSpacing.TooClose, true, out Vector3 away);
            if (!yielding && crowded && yieldRest <= 0f)
            {
                yielding = true;
                yieldTimer = YieldSeconds;
                detourTimer = DetourSeconds;
            }
            else if (yielding && !crowded)
            {
                yielding = false;
            }
            if (!yielding)
            {
                Drive(Vector3.zero, 0f, 0f, dt);
                return;
            }

            // 비켜서다가 플레이어 발밑으로 들어가지 않는다.
            if (toPlayer.sqrMagnitude < PetSpacing.Enough * PetSpacing.Enough)
                away -= toPlayer.normalized;
            yieldTimer -= dt;
            detourTimer -= dt;
            Vector3 heading = Quaternion.Euler(0f, DetourAngles[detour % DetourAngles.Length], 0f) * away;
            // 도는 동안에는 보고 있는 쪽의 돌이나 나무에 막힐 수 있다. 다 돌고도 막히면 다른 쪽으로 간다.
            if (!Drive(heading, 1.1f, 300f, dt) && detourTimer <= 0f)
            {
                detour++;
                detourTimer = DetourSeconds;
            }
            if (yieldTimer <= 0f)
            {
                yielding = false;    // 좁은 데서 계속 맴돌지 않는다
                yieldRest = YieldRest;
            }
        }

        /// <summary>그 자리에서 within 안에 다른 애완동물이 있는가. 있으면 멀어지는 쪽도 알려 준다.</summary>
        /// <param name="standing">true면 서 있는 동물만 본다. 지나가는 동물은 곧 비켜 간다.</param>
        private bool Crowded(Vector3 at, float within, bool standing, out Vector3 away)
        {
            near.Clear();
            for (int i = 0; i < all.Count; i++)
            {
                PetCompanion other = all[i];
                if (other == null || other == this || other.aboard || (standing && (other.walking || other.chargeTarget != null)))
                    continue;
                Vector3 position = other.transform.position;
                if (Mathf.Abs(position.y - at.y) < 2f)
                    near.Add((position.x, position.z));
            }
            bool crowded = PetSpacing.Away(at.x, at.z, all.IndexOf(this), near, within, out float x, out float z);
            away = new Vector3(x, 0f, z);
            return crowded;
        }

        /// <summary>들이받으러 간다. 이미 가는 중이거나 쉬는 중이면 무시한다.</summary>
        public void TryCharge(HazardSource target)
        {
            if (target == null || chargeTarget != null || chargeRest > 0f || IsEating)
                return;
            chargeTarget = target;
            chargeTimer = ChargeSeconds;
            RefreshAim();
        }

        /// <summary>true면 이번 프레임의 움직임을 여기서 끝냈다.</summary>
        private bool Charge(float dt)
        {
            chargeTimer -= dt;
            if (!chargeTarget.IsActive || chargeTimer <= 0f)
            {
                chargeTarget = null;
                chargeRest = 2f;
                return false;
            }
            Vector3 toTarget = chargeTarget.transform.position - transform.position;
            toTarget.y = 0f;
            Drive(toTarget, ChargeSpeed, 360f, dt);
            visual.PoseGround(dt, currentSpeed, 14f, 0f, 0f);
            if (toTarget.magnitude < ChargeReach)
            {
                chargeTarget.TakePetHit(PetRules.ChargeDamage, transform.position);
                chargeTarget = null;
                chargeRest = PetRules.ChargeCooldown;
                currentSpeed = 0f;
            }
            return true;
        }

        /// <summary>서 있을 때 가끔 플레이어를 보고 가끔 두리번거린다.</summary>
        private void Glance(float dt, Vector3 toPlayer, float distance)
        {
            glanceTimer -= dt;
            if (glanceTimer > 0f)
                return;
            glanceTimer = 1.5f + Roll() * 3f;
            glanceYaw = distance < 8f && Roll() < 0.6f ? YawTo(toPlayer) : (Roll() - 0.5f) * 70f;
            if (Mathf.Abs(glanceYaw) > 100f)
                glanceYaw = 0f;
        }
    }
}
