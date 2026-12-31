using UnityEngine;
using MakeGame.Data;
using MakeGame.Systems;
using MakeGame.UI;

namespace MakeGame.Player
{
    /// <summary>
    /// 플레이어의 근접 전투. 왼쪽 클릭으로 치고, 누르고 있으면 힘을 모아 세게 친다. E로도 칠 수 있다.
    ///
    /// 공격은 준비, 맞는 순간, 회수의 세 토막으로 흐르고 피해는 **맞는 순간**에 한 번만 들어간다. 판정은
    /// 조준선 하나가 아니라 무기마다 다른 거리와 폭(WeaponProfile)이라, 적의 몸 안에 들어와 있어도 맞는다.
    /// 적에게서 받은 피해의 화면 흔들림과 밀림, 피했을 때의 반격 기회도 여기서 다룬다.
    /// </summary>
    public class PlayerCombat : MonoBehaviour
    {
        private const float ChargeSeconds = 0.45f;       // 이만큼 모으면 센 공격이 된다
        private const float MaxHoldSeconds = 2.5f;       // 더 쥐고 있으면 저절로 나간다
        private const float HeavyStamina = 0.16f;
        private const float BufferSeconds = 0.35f;       // 휘두르는 중에 누른 공격을 기억하는 시간
        private const float ComboSeconds = 0.55f;        // 이 안에 다시 치면 이어 치기
        private const float ComboFinisher = 1.25f;
        private const float NextSwingAt = 0.80f;         // 다음 공격으로 넘어갈 수 있는 지점(0~1)
        private const float LightStop = 0.045f;          // 맞은 순간 손이 걸리는 시간
        private const float HeavyStop = 0.10f;
        private const float CounterSeconds = 1.6f;
        private const float CounterDamage = 1.5f;
        private const float NearbyRange = 3f;

        /// <summary>지금 플레이어의 전투. 플레이어가 없으면 null이다.</summary>
        public static PlayerCombat Active { get; private set; }

        private static readonly Collider[] nearby = new Collider[48];
        private static readonly RaycastHit[] sightHits = new RaycastHit[16];

        /// <summary>한 번에 맞는 대상 후보.</summary>
        private struct Candidate
        {
            public HazardSource hazard;
            public HuntableCreature creature;
            public Vector3 point;
            public float score;
        }

        private readonly Candidate[] candidates = new Candidate[12];
        private int candidateCount;

        private PlayerController controller;
        private PlayerInventory inventory;
        private PlayerSkills skills;
        private Transform view;
        private CameraShake shake;

        private WeaponProfile profile;
        private ItemData weapon;
        private float progress = -1f;      // 0~1, 음수면 쉬는 중
        private bool holding;              // 마우스를 누른 채 준비 자세에 있다
        private float holdTime;
        private bool heavy;
        private bool swung;
        private bool struck;
        private float stopTimer;
        private float bufferUntil = -1f;
        private int combo;
        private float comboUntil;
        private float counterUntil;
        private bool cursorWasLocked;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Active = null;

        /// <summary>PlayerController가 붙이면서 쓰는 것들을 넘겨준다.</summary>
        public void Configure(PlayerController owner, PlayerInventory bag, PlayerSkills playerSkills, Transform cameraTransform)
        {
            controller = owner;
            inventory = bag;
            skills = playerSkills;
            view = cameraTransform;
            shake = cameraTransform != null ? cameraTransform.GetComponent<CameraShake>() : null;
        }

        private void OnEnable() => Active = this;

        private void OnDisable()
        {
            Cancel();
            if (Active == this)
                Active = null;
        }

        // ── 입력 ────────────────────────────────────────────────────────────────────

        private void Update()
        {
            bool locked = Cursor.lockState == CursorLockMode.Locked;
            bool ready = CanFight() && locked && cursorWasLocked;    // 화면을 다시 잡는 클릭으로 휘두르지 않는다
            cursorWasLocked = locked;

            if (!CanFight())
            {
                Cancel();
                return;
            }

            if (ready)
            {
                float wheel = Input.mouseScrollDelta.y;
                if (Mathf.Abs(wheel) > 0.01f && progress < 0f)
                {
                    ItemData chosen = WeaponSelection.Cycle(inventory, wheel > 0f ? -1 : 1);
                    if (chosen != null)
                        CombatHudUI.ShowNotice(chosen.itemName);
                }
                if (Input.GetMouseButtonDown(0))
                    Attack(true);
            }
            if (holding && (!ready || !Input.GetMouseButton(0)))
                holding = false;

            Advance(Time.deltaTime);
        }

        /// <summary>싸울 수 있는 때인가. 멈춘 화면, 배 조종, 건축, 낚시 중에는 아니다.</summary>
        private bool CanFight()
        {
            if (controller == null || !controller.isActiveAndEnabled || view == null || Time.timeScale <= 0f || controller.MovementSuspended)
                return false;
            BuildingSystem building = BuildingSystem.Instance;
            if (building != null && building.IsBuildModeOn)
                return false;
            return FishingSystem.Active == null || !FishingSystem.Active.IsLineOut;
        }

        /// <summary>한 번 친다. 휘두르는 중이면 기억해 두었다가 이어서 친다.</summary>
        /// <param name="mouseHeld">누르고 있으면 힘을 모을 수 있는 입력(왼쪽 클릭)인가.</param>
        public void Attack(bool mouseHeld = false)
        {
            if (!CanFight())
                return;
            if (progress >= 0f)
            {
                bufferUntil = Time.time + BufferSeconds;
                return;
            }
            Begin(mouseHeld);
        }

        /// <summary>바로 앞에 살아 있는 적이 있으면 친다. 아무 데서나 E를 눌렀을 때 허공을 치지 않기 위한 것이다.</summary>
        public void AttackIfEnemyNear()
        {
            if (!CanFight())
                return;
            CollectCandidates(NearbyRange, 45f);
            for (int i = 0; i < candidateCount; i++)
            {
                if (candidates[i].hazard == null)
                    continue;
                Attack();
                return;
            }
        }

        // ── 휘두르기 ────────────────────────────────────────────────────────────────

        private void Begin(bool mouseHeld)
        {
            InventoryItem held = WeaponSelection.Current(inventory);
            weapon = held != null ? held.data : null;
            profile = WeaponProfile.For(weapon);
            combo = Time.time <= comboUntil ? (combo + 1) % 3 : 0;
            progress = 0f;
            holding = mouseHeld;
            holdTime = 0f;
            stopTimer = 0f;
            bufferUntil = -1f;
            heavy = swung = struck = false;
            HeldToolView.BeginMelee(weapon, combo == 1);
        }

        /// <summary>공격을 없던 일로 한다. 창이 열리거나 배를 잡는 등 싸울 수 없게 됐을 때.</summary>
        private void Cancel()
        {
            if (progress < 0f)
                return;
            progress = -1f;
            holding = false;
            bufferUntil = -1f;
            HeldToolView.MeleeTime(1f);
            CombatHudUI.ShowCharge(0f);
        }

        /// <summary>준비 자세의 끝과 맞는 순간(0~1). 손 동작(HeldToolView의 키)과 맞춘 값이다.</summary>
        private static void Timing(WeaponFamily family, out float ready, out float impact)
        {
            switch (family)
            {
                case WeaponFamily.Hatchet: ready = 0.28f; impact = 0.48f; break;
                case WeaponFamily.Spear: ready = 0.25f; impact = 0.45f; break;
                case WeaponFamily.Fist: ready = 0.20f; impact = 0.40f; break;
                default: ready = 0.22f; impact = 0.45f; break;
            }
        }

        private void Advance(float dt)
        {
            if (progress < 0f)
                return;
            if (stopTimer > 0f)
            {
                stopTimer -= dt;    // 맞은 순간 손이 잠깐 걸린다. 세상은 멈추지 않는다
                return;
            }

            Timing(profile.family, out float ready, out float impact);
            float next = progress + dt / profile.swingSeconds;

            if (holding && !swung)
            {
                bool wasCharged = holdTime >= ChargeSeconds;
                holdTime += dt;
                bool charged = holdTime >= ChargeSeconds;
                if (charged && !wasCharged)
                    CombatSounds.Play(CombatSound.Charged, 0.5f);
                CombatHudUI.ShowCharge(holdTime > 0.15f ? Mathf.Clamp01(holdTime / ChargeSeconds) : 0f);
                if (holdTime > MaxHoldSeconds)
                    holding = false;
                next = Mathf.Min(next, ready);
            }

            if (!holding && !swung && next >= ready)
            {
                swung = true;
                CombatHudUI.ShowCharge(0f);
                heavy = holdTime >= ChargeSeconds && controller.TrySpendStamina(HeavyStamina);
                bool weighty = heavy || profile.family == WeaponFamily.Hatchet;
                CombatSounds.Play(weighty ? CombatSound.SwingHeavy : CombatSound.SwingLight, 0.7f, 0.95f + 0.05f * combo);
            }

            progress = next;
            if (swung && !struck && progress >= impact)
            {
                struck = true;
                progress = impact;
                Impact();
            }

            bool chained = bufferUntil >= Time.time && progress >= NextSwingAt;
            if (progress >= 1f || chained)
            {
                progress = -1f;
                comboUntil = Time.time + ComboSeconds;
                HeldToolView.MeleeTime(1f);
                if (chained)
                    Begin(Input.GetMouseButton(0));
                return;
            }
            HeldToolView.MeleeTime(progress);
        }

        // ── 맞는 순간 ───────────────────────────────────────────────────────────────

        private void Impact()
        {
            CollectCandidates(profile.reach, heavy ? profile.halfAngle * 1.25f : profile.halfAngle);
            if (candidateCount == 0)
            {
                HitScenery();
                return;
            }

            // 가장 정면에 있는 것이 사냥감이면 그 한 마리만 노린다.
            if (candidates[0].creature != null)
            {
                if (candidates[0].creature.TryHunt(inventory, skills))
                    Landed(CombatSound.HitBlade, candidates[0].point);
                return;
            }

            bool countering = Time.time <= counterUntil;
            float damage = (weapon != null ? weapon.weaponDamage : WeaponProfile.FistDamage)
                * (heavy ? profile.heavyMultiplier : 1f)
                * (combo == 2 ? ComboFinisher : 1f)
                * (countering ? CounterDamage : 1f);

            int landed = 0;
            for (int i = 0; i < candidateCount && landed < profile.maxTargets; i++)
            {
                HazardSource hazard = candidates[i].hazard;
                if (hazard == null)
                    continue;
                bool unaware = hazard.IsUnaware && profile.unawareMultiplier > 1f;
                bool shell = hazard.hazardType == HazardType.GiantCrab && !heavy && hazard.IncomingScale < 1f;
                float dealt = hazard.TakeMeleeHit(new MeleeHit
                {
                    damage = unaware ? damage * profile.unawareMultiplier : damage,
                    from = transform.position,
                    point = candidates[i].point,
                    push = profile.push,
                    stagger = profile.stagger,
                    heavy = heavy,
                }, skills);
                if (dealt < 0f)
                    continue;

                landed++;
                EffectBuilder.PlayHitBurst(candidates[i].point);
                if (landed > 1)
                    continue;
                Landed(shell ? CombatSound.HitShell : HitSound(profile.family), candidates[i].point);
                if (unaware)
                    CombatHudUI.ShowNotice("급소를 찔렀다");
                else if (countering)
                    CombatHudUI.ShowNotice("반격!");
                else if (shell)
                    CombatHudUI.ShowNotice("껍데기가 단단하다. 세게 치거나 옆을 노리자");
            }

            if (landed == 0)
                return;
            if (countering)
                counterUntil = 0f;

            // 여럿을 베어도 한 번만 닳는다. 빗나간 공격은 닳지 않는다.
            InventoryItem used = WeaponSelection.Current(inventory);
            if (weapon != null && used != null && used.data == weapon)
                inventory.UseItem(used);
        }

        private static CombatSound HitSound(WeaponFamily family)
        {
            switch (family)
            {
                case WeaponFamily.Hatchet: return CombatSound.HitChop;
                case WeaponFamily.Fist: return CombatSound.HitFlesh;
                default: return CombatSound.HitBlade;
            }
        }

        /// <summary>맞힌 손맛: 소리, 손이 걸리는 짧은 멈춤, 화면의 작은 충격.</summary>
        private void Landed(CombatSound sound, Vector3 point)
        {
            CombatSounds.PlayAt(sound, point, heavy ? 1f : 0.85f, heavy ? 0.88f : 1f);
            stopTimer = heavy ? HeavyStop : LightStop;
            shake?.Shake(heavy ? 0.65f : 0.4f, heavy ? 0.22f : 0.13f);
            controller.AddViewKick(heavy ? 1.4f : 0.5f, combo == 1 ? 0.5f : -0.5f);
        }

        /// <summary>적이 없으면 앞의 나무, 바위, 땅에 부딪힌 소리만 난다. 무기는 닳지 않는다.</summary>
        private void HitScenery()
        {
            if (!Physics.Raycast(view.position, view.forward, out RaycastHit hit, Mathf.Min(profile.reach, 2.6f),
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return;
            if (hit.collider.GetComponentInParent<PlayerController>() != null)
                return;
            bool ground = hit.normal.y > 0.6f || hit.collider is TerrainCollider;
            CombatSounds.PlayAt(ground ? CombatSound.HitGround : CombatSound.HitWood, hit.point, 0.6f);
            stopTimer = LightStop;
        }

        // ── 판정 ────────────────────────────────────────────────────────────────────

        /// <summary>눈앞의 부채꼴 안에 있는 산 적과 사냥감을 모아 정면에 가까운 순서로 놓는다.</summary>
        private void CollectCandidates(float reach, float halfAngle)
        {
            candidateCount = 0;
            Physics.SyncTransforms();    // 적은 이번 프레임에도 움직였다
            Vector3 eye = view.position, forward = view.forward;
            int count = Physics.OverlapSphereNonAlloc(eye, reach, nearby, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count && candidateCount < candidates.Length; i++)
            {
                Collider body = nearby[i];
                var hazard = body.GetComponentInParent<HazardSource>();
                HuntableCreature creature = hazard == null ? body.GetComponentInParent<HuntableCreature>() : null;
                bool alive = hazard != null ? hazard.IsActive && hazard.hazardType != HazardType.Trap
                    : creature != null && creature.IsAvailable;
                if (!alive || Known(hazard, creature))
                    continue;

                // 조준선에서 가장 가까운 몸의 점. 몸 안에 들어와 있으면 거리가 0이라 늘 맞는다.
                float along = Mathf.Clamp(Vector3.Dot(body.bounds.center - eye, forward), 0.3f, reach);
                Vector3 point = ClosestPoint(body, eye + forward * along);
                Vector3 to = point - eye;
                float distance = to.magnitude;
                float angle = distance < 0.35f ? 0f : Vector3.Angle(forward, to);
                if (distance > reach || angle > halfAngle || !HasLineOfSight(eye, point, body.transform))
                    continue;
                candidates[candidateCount++] = new Candidate
                {
                    hazard = hazard, creature = creature, point = point, score = angle + distance * 4f,
                };
            }

            for (int i = 1; i < candidateCount; i++)
            {
                Candidate moving = candidates[i];
                int j = i - 1;
                for (; j >= 0 && candidates[j].score > moving.score; j--)
                    candidates[j + 1] = candidates[j];
                candidates[j + 1] = moving;
            }
        }

        private bool Known(HazardSource hazard, HuntableCreature creature)
        {
            for (int i = 0; i < candidateCount; i++)
            {
                if (candidates[i].hazard == hazard && candidates[i].creature == creature)
                    return true;
            }
            return false;
        }

        /// <summary>오목한 메시 콜라이더는 ClosestPoint를 쓸 수 없어 감싸는 상자로 대신한다.</summary>
        private static Vector3 ClosestPoint(Collider body, Vector3 to)
        {
            return body is MeshCollider mesh && !mesh.convex ? body.bounds.ClosestPoint(to) : body.ClosestPoint(to);
        }

        /// <summary>두 점 사이를 벽, 바위, 땅이 막지 않는가. 플레이어와 생물의 몸은 막는 것으로 치지 않는다.</summary>
        /// <param name="ignore">때리거나 맞는 쪽의 몸.</param>
        public static bool HasLineOfSight(Vector3 from, Vector3 to, Transform ignore)
        {
            Vector3 line = to - from;
            float length = line.magnitude;
            if (length < 0.05f)
                return true;
            int count = Physics.RaycastNonAlloc(from, line / length, sightHits, length - 0.03f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider wall = sightHits[i].collider;
                if (ignore != null && wall.transform.IsChildOf(ignore))
                    continue;
                if (wall is CharacterController || wall.GetComponentInParent<HazardSource>() != null
                    || wall.GetComponentInParent<HuntableCreature>() != null)
                    continue;
                return false;
            }
            return true;
        }

        // ── 맞을 때 ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// 적의 공격이 닿는 순간에 묻는다. 구르거나 물속에서 대시하는 중이면 빗나가고, 잠시 동안 다음 공격이 강해진다.
        /// </summary>
        public static bool TryEvade()
        {
            PlayerCombat self = Active;
            if (self == null || self.controller == null || !self.controller.IsEvading)
                return false;
            self.counterUntil = Time.time + CounterSeconds;
            CombatSounds.Play(CombatSound.Evade, 0.7f);
            CombatHudUI.ShowNotice("피했다! 지금 반격하자");
            return true;
        }

        /// <summary>적에게 맞았다. 맞은 쪽으로 화면이 꺾이고 몸이 밀리며, 어디서 맞았는지 화면에 표시한다.</summary>
        /// <param name="from">때린 적의 위치.</param>
        /// <param name="push">밀려나는 처음 속도(m/s).</param>
        public static void NotifyHurt(Vector3 from, float push)
        {
            AudioManager.Instance?.PlayDamage();
            PlayerCombat self = Active;
            if (self == null || self.controller == null)
                return;

            CombatSounds.Play(CombatSound.Hurt, 0.6f);
            CombatHudUI.ShowHurtFrom(from);
            Vector3 away = self.transform.position - from;
            away.y = 0f;
            away = away.sqrMagnitude > 0.0001f ? away.normalized : -self.transform.forward;
            if (push > 0f)
                self.controller.AddPush(away * push);
            float side = Vector3.Dot(self.transform.right, away);
            self.controller.AddViewKick(-1.6f, -2.4f * side);
            self.shake?.Shake(push >= 4f ? 0.8f : 0.55f, 0.25f);
        }
    }
}
