using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 다이너마이트 던지기 입력과 폭발 결과(게임 규칙)를 맡는다. 재료와 제작은 모두 가상의 것이다.
    /// 씬을 고치지 않고 HeldToolView처럼 스스로 생성된다.
    /// </summary>
    public class DynamiteSystem : MonoBehaviour
    {
        /// <summary>Item_다이너마이트.asset의 itemName.</summary>
        public const string ItemName = "다이너마이트";

        /// <summary>던지는 키. 설정 화면의 조작 안내도 이 값을 읽는다.</summary>
        public const KeyCode ThrowKey = KeyCode.N;

        /// <summary>폭발이 닿는 반지름(m).</summary>
        public const float BlastRadius = 5f;

        private const float CreatureDamageCenter = 90f;
        private const float CreatureDamageEdge = 30f;
        private const float PlayerDamageCenter = 45f;
        private const float PlayerDamageEdge = 8f;
        private const float ThrowSpeed = 15f;
        private const float UnderwaterSpeedRatio = 0.4f;
        private const float CooldownSeconds = 1f;

        private static readonly Collider[] overlap = new Collider[256];
        private static readonly HashSet<Component> handled = new HashSet<Component>();

        private PlayerController player;
        private PlayerInventory inventory;
        private PlayerSkills skills;
        private SurvivalStats stats;
        private float cooldown;
        private float nextLookup;

        /// <summary>게임이 시작되면 씬 전환에도 남는 오브젝트 하나를 만든다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            var go = new GameObject("DynamiteSystem");
            DontDestroyOnLoad(go);
            go.AddComponent<DynamiteSystem>();
        }

        /// <summary>던지기 키를 읽는다. 창 던지기와 같은 조건(멈춤, 창 열림, 조종, 건축 중)에서는 던지지 않는다.</summary>
        private void Update()
        {
            cooldown = Mathf.Max(0f, cooldown - Time.deltaTime);
            if (!Input.GetKeyDown(ThrowKey) || cooldown > 0f || Time.timeScale <= 0f
                || Cursor.lockState != CursorLockMode.Locked)
                return;

            if (!FindPlayer() || player.MovementSuspended || (stats != null && stats.IsDead))
                return;

            var building = BuildingSystem.Instance;
            if (building == null || !building.IsBuildModeOn)
                TryThrow();
        }

        /// <summary>플레이어 참조를 찾는다. 씬이 바뀌면 다시 찾고, 못 찾으면 1초 쉬었다 찾는다.</summary>
        private bool FindPlayer()
        {
            if (player != null && inventory != null)
                return true;
            if (Time.unscaledTime < nextLookup)
                return false;

            nextLookup = Time.unscaledTime + 1f;
            player = FindAnyObjectByType<PlayerController>();
            inventory = FindAnyObjectByType<PlayerInventory>();
            skills = FindAnyObjectByType<PlayerSkills>();
            stats = FindAnyObjectByType<SurvivalStats>();
            return player != null && inventory != null;
        }

        /// <summary>가방에서 다이너마이트 하나를 빼서 보는 쪽으로 던진다. 없으면 아무 일도 하지 않는다.</summary>
        private void TryThrow()
        {
            InventoryItem stick = null;
            for (int i = 0; i < inventory.items.Count && stick == null; i++)
            {
                InventoryItem item = inventory.items[i];
                if (item != null && item.data != null && item.data.itemName == ItemName)
                    stick = item;
            }
            if (stick == null || !inventory.RemoveItem(stick))
                return;

            Transform view = player.cameraTransform != null ? player.cameraTransform : player.transform;
            Vector3 origin = view.position + view.forward * 0.6f;
            float speed = origin.y < player.waterLevel ? ThrowSpeed * UnderwaterSpeedRatio : ThrowSpeed;
            // 벽에 붙어 던져도 벽 너머에서 시작하지 않게 눈 위치에서부터 막힌 곳을 살핀다.
            ThrownDynamite.Launch(view.position, origin, (view.forward + Vector3.up * 0.15f).normalized * speed,
                player.transform, inventory, skills, stats);
            HeldToolView.NotifyThrow();
            cooldown = CooldownSeconds;
        }

        /// <summary>
        /// 폭발 한 번의 결과를 적용한다. 돌과 광석은 도구 없이 남은 양을 한꺼번에 얻고, 위험한 동물·보스·
        /// 사냥감과 플레이어는 가까울수록 크게 다친다. 지형, 풍경 바위, 건물, 뗏목은 그대로 둔다.
        /// </summary>
        public static void Explode(Vector3 center, Transform playerBody, PlayerInventory inventory,
            PlayerSkills skills, SurvivalStats stats)
        {
            BlastEffect.Play(center);
            AudioManager.Instance?.PlayExplosion(center);

            handled.Clear();
            int count = Physics.OverlapSphereNonAlloc(center, BlastRadius, overlap, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < count; i++)
            {
                Collider hit = overlap[i];
                if (hit == null)
                    continue;

                float ratio = Mathf.Clamp01(Vector3.Distance(center, hit.bounds.ClosestPoint(center)) / BlastRadius);
                float damage = Mathf.Lerp(CreatureDamageCenter, CreatureDamageEdge, ratio);

                var hazard = hit.GetComponentInParent<HazardSource>();
                if (hazard != null)
                {
                    if (hazard.IsActive && handled.Add(hazard))
                        hazard.TakeProjectileHit(damage, center, skills);
                    continue;
                }

                var creature = hit.GetComponentInParent<HuntableCreature>();
                if (creature != null)
                {
                    if (creature.IsAvailable && handled.Add(creature))
                        creature.TakeProjectileHit(damage, center, inventory, skills);
                    continue;
                }

                var node = hit.GetComponentInParent<ResourceNode>();
                if (node != null && handled.Add(node))
                    node.BlastHarvest(inventory, skills);
            }
            handled.Clear();

            if (stats == null || playerBody == null || stats.IsDead)
                return;

            float distance = Vector3.Distance(center, playerBody.position + Vector3.up * 0.9f);
            if (distance < BlastRadius)
                stats.TakeDamage(Mathf.Lerp(PlayerDamageCenter, PlayerDamageEdge, distance / BlastRadius),
                    DamageCause.Explosion);
        }
    }

    /// <summary>
    /// 던져진 다이너마이트 하나. 날아가다 단단한 곳에 닿으면 멈추고, 정해진 시간이 지나면 터진다.
    /// ThrownWeapon처럼 Rigidbody 없이 속도와 중력만 계산한다. 저장되지 않는다.
    /// </summary>
    public class ThrownDynamite : MonoBehaviour
    {
        private const float FuseSeconds = 2.8f;
        private const float Gravity = -18f;
        private const float Radius = 0.1f;

        private static readonly RaycastHit[] hits = new RaycastHit[16];
        private static readonly Collider[] supports = new Collider[8];
        private static Material stickMaterial;
        private static Material bandMaterial;
        private static Material glowMaterial;

        private Vector3 velocity;
        private float timer;
        private bool resting;
        private Transform thrower;
        private PlayerInventory inventory;
        private PlayerSkills skills;
        private SurvivalStats stats;
        private Transform glow;

        /// <summary>다이너마이트를 만들어 던진다. eye에서 origin 사이가 막혀 있으면 막힌 자리에서 시작한다.</summary>
        public static void Launch(Vector3 eye, Vector3 origin, Vector3 velocity, Transform thrower,
            PlayerInventory inventory, PlayerSkills skills, SurvivalStats stats)
        {
            var go = new GameObject("ThrownDynamite");
            go.transform.position = eye;
            var stick = go.AddComponent<ThrownDynamite>();
            stick.velocity = velocity;
            stick.thrower = thrower;
            stick.inventory = inventory;
            stick.skills = skills;
            stick.stats = stats;
            stick.BuildVisual();
            stick.Move(origin - eye);
        }

        /// <summary>붉은 막대 세 개를 묶고 끝에 빛나는 알갱이를 붙인 모양을 만든다.</summary>
        private void BuildVisual()
        {
            if (stickMaterial == null)
                stickMaterial = StructureVisualBuilder.CreateColorMaterial(new Color(0.62f, 0.14f, 0.10f), "noise");
            if (bandMaterial == null)
                bandMaterial = StructureVisualBuilder.CreateColorMaterial(StructureVisualBuilder.PalmFiber, "leaf");
            if (glowMaterial == null)
                glowMaterial = ResourceNode.CreateGlowMaterial(new Color(0.45f, 0.75f, 1f), 2f);

            for (int i = 0; i < 3; i++)
            {
                float angle = i * Mathf.PI * 2f / 3f;
                StructureVisualBuilder.CreateVisualPart(transform, "Stick", PrimitiveType.Cylinder,
                    new Vector3(Mathf.Cos(angle) * 0.026f, 0f, Mathf.Sin(angle) * 0.026f),
                    new Vector3(0.048f, 0.11f, 0.048f), stickMaterial);
            }
            StructureVisualBuilder.CreateVisualPart(transform, "Band", PrimitiveType.Cylinder,
                Vector3.zero, new Vector3(0.112f, 0.018f, 0.112f), bandMaterial);
            glow = StructureVisualBuilder.CreateVisualPart(transform, "Glow", PrimitiveType.Sphere,
                new Vector3(0f, 0.135f, 0f), Vector3.one * 0.05f, glowMaterial).transform;
        }

        /// <summary>날아가고, 남은 시간이 줄수록 빠르게 깜빡이다 터진다. 게임이 멈추면 함께 멈춘다.</summary>
        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            timer += dt;
            if (timer >= FuseSeconds)
            {
                DynamiteSystem.Explode(transform.position, thrower, inventory, skills, stats);
                Destroy(gameObject);
                return;
            }

            if (glow != null)
                glow.localScale = Vector3.one * (0.05f + 0.03f * Mathf.Sin(timer * timer * 14f));

            if (resting)
            {
                // 받치던 돌이 깨지거나 동물이 비키면 공중에 남지 않고 다시 떨어진다.
                if (HasSupport())
                    return;
                resting = false;
                velocity = Vector3.zero;
            }

            velocity.y += Gravity * dt;
            Move(velocity * dt);
            if (!resting)
                transform.Rotate(320f * dt, 0f, 90f * dt, Space.Self);
        }

        /// <summary>바로 아래에 받치는 것이 있는가. 멈춘 뒤에만 부른다.</summary>
        private bool HasSupport()
        {
            int count = Physics.OverlapSphereNonAlloc(transform.position + Vector3.down * 0.05f, Radius, supports, ~0,
                QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (thrower == null || !supports[i].transform.IsChildOf(thrower))
                    return true;
            }
            return false;
        }

        /// <summary>한 걸음 움직인다. 던진 사람과 판정용 상자는 지나가고, 벽에 맞으면 떨어지고, 바닥에 닿으면 멈춘다.</summary>
        private void Move(Vector3 step)
        {
            float length = step.magnitude;
            if (length < 0.0001f)
                return;

            Vector3 direction = step / length;
            int count = Physics.SphereCastNonAlloc(transform.position, Radius, direction, hits, length, ~0,
                QueryTriggerInteraction.Ignore);
            int best = -1;
            for (int i = 0; i < count; i++)
            {
                if (hits[i].distance <= 0f || (thrower != null && hits[i].collider.transform.IsChildOf(thrower)))
                    continue;
                if (best < 0 || hits[i].distance < hits[best].distance)
                    best = i;
            }

            if (best < 0)
            {
                transform.position += step;
                return;
            }

            transform.position += direction * Mathf.Max(0f, hits[best].distance - 0.01f);
            if (hits[best].normal.y > 0.5f)
            {
                resting = true;
                transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 90f);
                return;
            }
            velocity = Vector3.ProjectOnPlane(velocity, hits[best].normal) * 0.4f;
        }
    }
}
