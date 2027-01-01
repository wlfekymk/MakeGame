using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>플레이어의 근접 공격 한 번이 적에게 전하는 것.</summary>
    public struct MeleeHit
    {
        public float damage;
        public Vector3 from;
        public Vector3 point;
        public float push;
        public float stagger;
        public bool heavy;
    }

    /// <summary>HazardSource의 전투 부분: 맞기, 번쩍임, 쓰러짐, 전리품, 예고한 공격이 맞는 순간.</summary>
    public partial class HazardSource
    {
        private const float FallSeconds = 0.55f;
        private const float LieSeconds = 1.5f;
        private const float SinkSeconds = 1.0f;
        private const float SinkMeters = 0.8f;
        private const float FlashSeconds = 0.11f;
        /// <summary>피해가 이보다 크면 단단한 등딱지도 뚫는다(다이너마이트).</summary>
        private const float PiercingDamage = 28f;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static MaterialPropertyBlock flashBlock;

        private HazardBrain brain;
        private readonly List<Renderer> flashing = new List<Renderer>();
        private float flashTimer;
        private float deathTimer = -1f;
        private Vector3 deathPosition;
        private Quaternion deathRotation;
        private Vector3 deathAxis;
        private float deathAngle, deathDrop;

        /// <summary>지금 맞으면 피해가 몇 배인가. 빈틈이면 1보다 크고, 단단한 앞면이면 작다.</summary>
        public float IncomingScale { get; set; } = 1f;

        /// <summary>보스처럼 쓰러지는 모습을 스스로 보여 주는 대상. true면 물리쳐도 몸을 감추지 않는다.</summary>
        public bool ManagesOwnDeath { get; set; }

        /// <summary>쓰러지는 중이라 아직 몸이 보인다.</summary>
        public bool IsDying => deathTimer >= 0f;

        /// <summary>아직 플레이어를 모른다. 이때의 공격은 급소에 들어간다.</summary>
        public bool IsUnaware => brain != null ? brain.Unaware
            : bearAiReady && !isBearCub && (bearState == BearState.Idle || bearState == BearState.Wander || bearState == BearState.Return);

        /// <summary>종류에 맞는 싸움 방식을 붙인다. Start가 한 번 부른다.</summary>
        private void SetupCombat()
        {
            if (ManagesOwnDeath)
                return;    // 보스는 스스로 움직인다
            brain = HazardBrain.TryAttach(this);
            HazardSleep.Register(this);
            if (hazardType == HazardType.Bear && !isBearCub)
                ContactSuspended = true;    // 다 큰 곰은 앞발을 내려치는 순간에만 다친다(HazardSource.BearAI)
        }

        // ── 밤과 모닥불(NightRules) ───────────────────────────────────────────────────

        /// <summary>맞은 뒤 이 시간(초) 동안은 모닥불 불빛을 두려워하지 않는다.</summary>
        private const float ProvokedSeconds = 6f;

        private float provokedUntil;

        /// <summary>방금 플레이어에게 맞았는지.</summary>
        public bool Provoked => Time.time < provokedUntil;

        /// <summary>밤에 플레이어를 찾아다니는 개체인지(NightProwlers). 잠들지 않고 저장되지 않는다.</summary>
        public bool Prowling { get; set; }

        // ── 맞기 ────────────────────────────────────────────────────────────────────

        /// <summary>근접 공격에 맞았다. 실제로 들어간 피해를 돌려주고, 맞지 않는 상태면 음수다.</summary>
        public float TakeMeleeHit(MeleeHit hit, PlayerSkills skills)
        {
            if (isDefeated)
                return -1f;
            ReactToHit(hit.from, hit.push, hit.stagger, hit.heavy);
            if (!isCombatTarget)
            {
                CombatFeedbackUI.Instance?.TriggerAttackConfirm(0f, false);
                return 0f;
            }
            return ApplyDamage(hit.damage, hit.heavy, skills);
        }

        /// <summary>
        /// 던진 창이나 폭발에 맞았다. 전투 대상이 아닌 함정도 반응은 하지만 물리칠 수는 없다.
        /// </summary>
        /// <returns>체력이 실제로 깎였으면 true.</returns>
        public bool TakeProjectileHit(float damage, Vector3 fromPosition, PlayerSkills skills)
        {
            if (isDefeated)
                return false;

            ReactToHit(fromPosition, hitKnockbackDistance, 1f, damage >= PiercingDamage);
            EffectBuilder.PlayHitBurst(transform.position + Vector3.up * 0.4f);
            CombatSounds.PlayAt(CombatSound.HitBlade, transform.position);
            if (!isCombatTarget)
            {
                CombatFeedbackUI.Instance?.TriggerAttackConfirm(0f, false);
                return false;
            }
            ApplyDamage(damage, false, skills);
            return true;
        }

        private float ApplyDamage(float damage, bool heavy, PlayerSkills skills)
        {
            bool piercing = heavy || damage >= PiercingDamage;
            float dealt = damage * (piercing ? Mathf.Max(1f, IncomingScale) : IncomingScale);
            currentHealth = Mathf.Max(0f, currentHealth - dealt);

            if (isBearCub)
            {
                cubAlarmTimer = 0f;
                AlarmNearbyAdults();    // 새끼의 비명은 쿨다운을 무시하고 어미를 부른다
            }

            CombatFeedbackUI.Instance?.TriggerAttackConfirm(dealt, currentHealth <= 0f);
            CombatHudUI.ShowTarget(this);

            if (currentHealth <= 0f)
            {
                Defeat(skills);
                return dealt;
            }

            StartFlash();
            if (isBearCub)
                EnterBearCubState(BearState.Chase);
            else if (bearAiReady && IsUnaware)
                EnterBearState(BearState.Alert);    // 몰래 맞은 곰은 포효하고 달려든다
            return dealt;
        }

        private void Defeat(PlayerSkills skills)
        {
            isDefeated = true;
            respawnTimer = 0f;
            ClearHitReaction();
            EndFlash();
            if (bearMotion != null)
            {
                bearMotion.StopAndReset();
                bearMotion.enabled = false;
            }
            if (!ManagesOwnDeath)
                BeginDeath();
            if (skills != null)
                skills.AddExperience(SkillType.Physical, defeatExperience);
            GrantLoot();
        }

        // ── 번쩍임 ──────────────────────────────────────────────────────────────────

        /// <summary>맞은 몸이 아주 잠깐 밝아진다. 재질은 공유물이라 개체별 값(MaterialPropertyBlock)만 쓴다.</summary>
        private void StartFlash()
        {
            EndFlash();
            if (flashBlock == null)
                flashBlock = new MaterialPropertyBlock();
            foreach (Renderer part in GetComponentsInChildren<Renderer>())
            {
                Material material = part.sharedMaterial;
                // 이미 개체별 값을 쓰는 파츠는 지울 때 그 값까지 사라지므로 건드리지 않는다.
                if (!part.enabled || material == null || part.HasPropertyBlock() || !material.HasProperty(BaseColorId))
                    continue;
                Color color = material.GetColor(BaseColorId);
                flashBlock.SetColor(BaseColorId, new Color(color.r * 1.5f + 0.35f, color.g * 1.1f + 0.10f, color.b * 1.1f + 0.08f, color.a));
                part.SetPropertyBlock(flashBlock);
                flashing.Add(part);
            }
            flashTimer = FlashSeconds;
        }

        private void EndFlash()
        {
            for (int i = 0; i < flashing.Count; i++)
            {
                if (flashing[i] != null)
                    flashing[i].SetPropertyBlock(null);
            }
            flashing.Clear();
            flashTimer = 0f;
        }

        // ── 쓰러짐 ──────────────────────────────────────────────────────────────────

        /// <summary>바로 사라지지 않고 쓰러져 누웠다가 땅으로 가라앉는다. 판정은 이 순간에 꺼진다.</summary>
        private void BeginDeath()
        {
            deathTimer = 0f;
            deathPosition = transform.position;
            deathRotation = transform.rotation;
            deathAxis = brain != null ? brain.Forward : Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
            deathDrop = 0f;
            switch (hazardType)
            {
                case HazardType.Cannibal:      // 뒤로 넘어진다
                    deathAxis = Vector3.Cross(Vector3.up, deathAxis);
                    deathAngle = -86f;
                    deathDrop = 0.62f;
                    break;
                case HazardType.Bear:          // 옆으로 눕는다
                    deathAngle = 82f;
                    deathDrop = isBearCub ? 0.12f : 0.35f;
                    break;
                case HazardType.BeeSwarm:
                    deathAngle = 0f;
                    deathDrop = 1.25f;
                    break;
                case HazardType.Crocodile:     // 발밑이 회전축이라 뒤집으면 땅에 박힌다. 옆으로 조금만 기운다
                    deathAngle = 14f;
                    break;
                default:                       // 배를 보이고 뒤집힌다
                    deathAngle = 172f;
                    break;
            }

            var body = GetComponent<Collider>();
            if (body != null)
                body.enabled = false;
            CombatSounds.PlayAt(CombatSound.BodyFall, transform.position, hazardType == HazardType.Bear ? 1f : 0.6f);
        }

        /// <summary>쓰러지는 모습을 진행한다. 다 가라앉으면 몸을 감추고 원래 자세로 되돌려 둔다.</summary>
        private void UpdateDeath(float dt)
        {
            if (deathTimer < 0f)
                return;
            deathTimer += dt;
            if (deathTimer >= FallSeconds + LieSeconds + SinkSeconds)
            {
                FinishDeath();
                return;
            }

            float fall = Mathf.Clamp01(deathTimer / FallSeconds);
            fall *= fall;      // 무게가 실려 점점 빨리 넘어간다
            float sink = Mathf.Clamp01((deathTimer - FallSeconds - LieSeconds) / SinkSeconds);
            transform.SetPositionAndRotation(
                deathPosition + Vector3.down * (deathDrop * fall + SinkMeters * sink * sink),
                Quaternion.AngleAxis(deathAngle * fall, deathAxis) * deathRotation);
        }

        private void FinishDeath()
        {
            deathTimer = -1f;
            SetVisualActive(false);
            transform.SetPositionAndRotation(deathPosition, deathRotation);
        }

        // ── 전리품 ──────────────────────────────────────────────────────────────────

        /// <summary>물리친 짐승에게서 얻는 것. 사냥처럼 바로 가방에 들어가고, 가득 차면 못 챙긴다.</summary>
        private void GrantLoot()
        {
            if (ManagesOwnDeath)
                return;    // 보스는 트로피를 남긴다
            switch (hazardType)
            {
                case HazardType.Bear: Give("생고기", isBearCub ? 1 : 3); break;
                case HazardType.Crocodile: Give("생고기", 2); break;
                case HazardType.VenomousSnake: Give("생고기", 1); break;
                case HazardType.GiantCrab: Give("생선", 2); break;
                case HazardType.Shark: Give("생선", 3); break;
                case HazardType.Cannibal: Give("노끈", 1); break;
            }
        }

        private static void Give(string itemName, int count)
        {
            var inventory = FindAnyObjectByType<PlayerInventory>();
            ItemDataRegistry registry = ItemDataRegistry.LoadFromResources();
            ItemData item = registry != null ? registry.allItems.Find(data => data != null && data.itemName == itemName) : null;
            if (inventory == null || item == null)
                return;

            int taken = 0;
            while (taken < count && inventory.TryAddItem(item))
                taken++;
            if (taken == 0)
                return;
            AudioManager.Instance?.PlayPickup();
            CombatHudUI.ShowNotice($"{itemName} {taken}개를 얻었다");
        }

        // ── 때리기 ──────────────────────────────────────────────────────────────────

        /// <summary>
        /// 예고한 공격이 플레이어에게 닿은 순간. 구르거나 물속에서 대시하는 동안이면 빗나간다.
        /// </summary>
        /// <returns>실제로 맞았으면 true.</returns>
        public bool Strike(float pushStrength)
        {
            Transform player = GroundWalker.FindPlayer();
            SurvivalStats stats = player != null ? player.GetComponent<SurvivalStats>() : null;
            if (isDefeated || stats == null)
                return false;

            ContactCount++;    // 빗나가도 공격 한 번은 끝난 것이다
            if (PlayerCombat.TryEvade())
                return false;
            ApplyHazardEffect(stats);
            PlayerCombat.NotifyHurt(transform.position, pushStrength);
            return true;
        }
    }
}
