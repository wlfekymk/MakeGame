using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 놓아두고 나중에 거두는 덫. 통발은 물에 띄워 생선을, 새덫은 땅에 놓아 낮 동안 새를 잡는다.
    /// E로 거두거나(통발이 비었으면 미끼를 넣고) Shift+E로 걷어 키트를 돌려받는다.
    /// 잡는 속도는 TrapRules, 놓을 수 있는 자리는 CanPlace가 정한다. 저장은 SaveLoadController.FieldObjects.
    /// 시간은 SurvivalClock의 차이로 세므로 자고 일어난 시간도 들어간다.
    /// </summary>
    public class FoodTrap : MonoBehaviour
    {
        public const string FishKitItemName = "통발키트";
        public const string BirdKitItemName = "새덫키트";
        private const string FishItemName = "생선";
        private const string BirdItemName = "생고기";

        private const float SettleSeconds = 1f;          // 시계를 들여다보는 간격
        private const float BobDistance = 90f;           // 이보다 멀면 찌를 출렁이지 않는다
        private const float CatchExperience = 6f;
        private const float MaxRopeMeters = 3.5f;        // 바구니를 매단 줄. 깊은 곳에서는 바닥에 닿지 않는다

        private static readonly List<FoodTrap> active = new List<FoodTrap>();

        /// <summary>놓여 있는 덫(저장용).</summary>
        public static IReadOnlyList<FoodTrap> Active => active;

        private FoodTrapKind kind;
        private float depth;
        private float progress;
        private int caught;
        private bool baited;

        private SurvivalClock clock;
        private double lastElapsed = -1;
        private float settleTimer;
        private Transform player;
        private GameObject caughtBird;

        public FoodTrapKind Kind => kind;
        public float Depth => depth;
        public float ProgressSeconds => progress;
        public int Caught => caught;
        public bool Baited => baited;

        /// <summary>화면에 보일 이름.</summary>
        public string DisplayName => kind == FoodTrapKind.Fish ? "통발" : "새덫";

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => active.Clear();

        private void OnEnable() => active.Add(this);

        private void OnDisable() => active.Remove(this);

        // ── 놓기 ─────────────────────────────────────────────────────────────────

        /// <summary>키트 이름이 어느 덫인지.</summary>
        public static bool TryGetKind(string itemName, out FoodTrapKind kind)
        {
            kind = itemName == BirdKitItemName ? FoodTrapKind.Bird : FoodTrapKind.Fish;
            return itemName == BirdKitItemName || itemName == FishKitItemName;
        }

        /// <summary>그 자리에 놓을 수 있는지. 안 되면 까닭을 reason에 적는다.</summary>
        public static bool CanPlace(FoodTrapKind kind, SurfaceSpot spot, out string reason)
        {
            reason = null;
            if (kind == FoodTrapKind.Fish)
            {
                if (!spot.water || spot.depth < TrapRules.FishMinDepth)
                    reason = "통발은 허벅지보다 깊은 물에 놓아야 한다";
                else if (spot.depth > TrapRules.FishMaxDepth)
                    reason = "물이 너무 깊어 통발이 닿지 않는다";
            }
            else if (spot.water || spot.raft != null || spot.position.y < OceanWaves.SeaLevel + 0.2f)
                reason = "새덫은 마른 땅에 놓아야 한다";
            else if (CaveVolume.IsCovered(spot.position))
                reason = "동굴 안에는 새가 오지 않는다";
            else if (spot.normal.y < 0.75f)
                reason = "땅이 너무 가팔라 새덫을 놓을 수 없다";

            if (reason == null)
            {
                for (int i = 0; i < active.Count; i++)
                {
                    if (active[i].kind == kind && Flat(active[i].transform.position - spot.position).magnitude < 1.5f)
                    {
                        reason = "바로 옆에 이미 덫이 있다";
                        break;
                    }
                }
            }
            return reason == null;
        }

        /// <summary>덫을 세운다. 처음 놓을 때와 저장을 불러올 때 함께 쓴다.</summary>
        public static FoodTrap Create(FoodTrapKind kind, Vector3 position, float yaw, float depth)
        {
            var go = new GameObject("FoodTrap_" + kind);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            var trap = go.AddComponent<FoodTrap>();
            trap.kind = kind;
            trap.depth = depth;
            trap.Build();
            return trap;
        }

        /// <summary>저장된 상태를 넣는다.</summary>
        public void ApplySavedState(float savedProgress, int savedCaught, bool savedBaited)
        {
            progress = Mathf.Max(0f, savedProgress);
            caught = Mathf.Clamp(savedCaught, 0, TrapRules.MaxCatch(kind));
            baited = savedBaited && kind == FoodTrapKind.Fish;
            RefreshCatchVisual();
        }

        /// <summary>불러오기 전에 모두 치운다.</summary>
        public static void ClearAll()
        {
            for (int i = active.Count - 1; i >= 0; i--)
                Destroy(active[i].gameObject);
            active.Clear();
        }

        // ── 시간 ─────────────────────────────────────────────────────────────────

        private void Update()
        {
            if (kind == FoodTrapKind.Fish)
                Bob();
            settleTimer -= Time.deltaTime;
            if (settleTimer > 0f)
                return;
            settleTimer = SettleSeconds;
            Settle();
        }

        /// <summary>지난번에 본 뒤로 흐른 게임 시간만큼 진행한다.</summary>
        private void Settle()
        {
            if (clock == null)
                clock = FindAnyObjectByType<SurvivalClock>();
            if (clock == null)
                return;
            double now = clock.elapsedSeconds;
            if (lastElapsed < 0 || now < lastElapsed)
                lastElapsed = now;      // 처음이거나 저장을 불러와 시계가 되감겼다
            float passed = kind == FoodTrapKind.Bird
                ? TrapRules.DaylightBetween(lastElapsed, now, clock.secondsPerDay)
                : (float)(now - lastElapsed);
            lastElapsed = now;
            if (TrapRules.Advance(kind, passed, depth, CountNeighbours(), ref progress, ref caught, ref baited) > 0)
                RefreshCatchVisual();
        }

        /// <summary>먹잇감을 나눠 갖는 가까운 덫의 수.</summary>
        private int CountNeighbours()
        {
            int count = 0;
            for (int i = 0; i < active.Count; i++)
            {
                FoodTrap other = active[i];
                if (other != this && other.kind == kind
                    && Flat(other.transform.position - transform.position).sqrMagnitude < TrapRules.CrowdRadius * TrapRules.CrowdRadius)
                    count++;
            }
            return count;
        }

        /// <summary>통발의 찌를 물결에 맞춰 띄운다.</summary>
        private void Bob()
        {
            if (player == null)
                player = GroundWalker.FindPlayer();
            Vector3 at = transform.position;
            if (player == null || (player.position - at).sqrMagnitude > BobDistance * BobDistance)
                return;
            at.y = OceanWaves.VisualSurfaceY(at, OceanWaves.SeaLevel);
            transform.position = at;
        }

        // ── 거두기 ───────────────────────────────────────────────────────────────

        /// <summary>E를 눌렀을 때. 잡은 것이 있으면 거두고, 빈 통발이면 미끼를 넣는다.</summary>
        public void Interact(PlayerInventory inventory, PlayerSkills skills)
        {
            Settle();
            if (inventory == null)
                return;
            if (caught > 0)
            {
                Collect(inventory, skills);
                return;
            }
            if (CanBait(inventory) && inventory.RemoveItems(FieldKits.FindItem(FishingSystem.BaitItemName), 1))
            {
                baited = true;
                AudioManager.Instance?.PlayPickup();
                return;
            }
            AudioManager.Instance?.PlayActionFail();
        }

        /// <summary>덫을 걷어 키트로 돌려받는다. 잡은 것이 남아 있으면 먼저 거둔다.</summary>
        public void PackUp(PlayerInventory inventory, PlayerSkills skills)
        {
            Settle();
            ItemData kit = FieldKits.FindItem(kind == FoodTrapKind.Fish ? FishKitItemName : BirdKitItemName);
            if (inventory == null || kit == null || caught > 0 && !Collect(inventory, skills))
                return;
            if (!inventory.TryAddItem(kit))
                return;     // 가방이 찼다는 안내는 가방이 한다
            AudioManager.Instance?.PlayPickup();
            Destroy(gameObject);
        }

        /// <summary>잡은 것을 가방에 넣는다. 자리가 모자라면 들어가는 만큼만. 모두 거뒀으면 true.</summary>
        private bool Collect(PlayerInventory inventory, PlayerSkills skills)
        {
            ItemData food = FieldKits.FindItem(kind == FoodTrapKind.Fish ? FishItemName : BirdItemName);
            int taken = 0;
            while (food != null && caught > 0 && inventory.TryAddItem(food))
            {
                caught--;
                taken++;
            }
            if (taken > 0)
            {
                skills?.AddExperience(SkillType.Hunting, CatchExperience * taken);
                AudioManager.Instance?.PlayPickup();
                CombatHudUI.ShowNotice($"{food.itemName} {taken}개를 거뒀다");
                RefreshCatchVisual();
            }
            return caught == 0;
        }

        private bool CanBait(PlayerInventory inventory)
        {
            ItemData bait = FieldKits.FindItem(FishingSystem.BaitItemName);
            return kind == FoodTrapKind.Fish && !baited && bait != null && inventory.GetItemCount(bait) > 0;
        }

        /// <summary>조준했을 때의 안내문. Interact와 같은 순서로 판단한다.</summary>
        public void BuildPrompt(PlayerInventory inventory, string key, out string main, out string sub, out bool blocked)
        {
            blocked = false;
            string packUp = "Shift+E로 걷기";
            if (caught > 0)
            {
                main = $"{key} {DisplayName} 거두기";
                sub = (kind == FoodTrapKind.Fish ? $"생선 {caught}/{TrapRules.FishMax}마리" : "새가 걸렸다") + " · " + packUp;
                return;
            }
            if (inventory != null && CanBait(inventory))
            {
                main = $"{key} 미끼 넣기";
                sub = "비어 있다. 미끼를 넣으면 두 배 빨리 잡힌다 · " + packUp;
                return;
            }
            main = DisplayName;
            blocked = true;
            sub = (kind == FoodTrapKind.Bird ? "아직 비어 있다. 새는 낮에만 온다"
                : baited ? "미끼를 넣어 두었다. 나중에 다시 와 보자" : "아직 비어 있다. 나중에 다시 와 보자")
                + (CountNeighbours() > 0 ? " · 가까운 덫과 먹이를 나눈다" : "") + " · " + packUp;
        }

        // ── 모습 ─────────────────────────────────────────────────────────────────

        /// <summary>모델과 조준용 충돌체를 만든다. 충돌체는 트리거라 길을 막지 않는다.</summary>
        private void Build()
        {
            var box = gameObject.AddComponent<BoxCollider>();
            box.isTrigger = true;
            if (kind == FoodTrapKind.Bird)
            {
                box.center = new Vector3(0f, 0.4f, 0f);
                box.size = new Vector3(0.9f, 0.8f, 0.9f);
                StationModels.Attach(transform, "birdsnare");
                return;
            }

            box.size = new Vector3(0.8f, 0.7f, 0.8f);
            StationModels.Attach(transform, "trapfloat");
            float rope = Mathf.Clamp(depth - 0.35f, 0.3f, MaxRopeMeters);
            StationModels.Attach(transform, "fishtrap", new Vector3(0f, -rope, 0f), Quaternion.identity, Vector3.one);
            StructureVisualBuilder.CreateVisualPart(transform, "Rope", PrimitiveType.Cylinder,
                new Vector3(0f, -rope * 0.5f, 0f), new Vector3(0.016f, rope * 0.5f, 0.016f), new Color(0.62f, 0.50f, 0.33f));
        }

        /// <summary>새덫에 걸린 새를 보이거나 감춘다.</summary>
        private void RefreshCatchVisual()
        {
            if (kind != FoodTrapKind.Bird)
                return;
            if (caught > 0 && caughtBird == null)
            {
                caughtBird = new GameObject("CaughtBird");
                caughtBird.transform.SetParent(transform, false);
                caughtBird.transform.localPosition = new Vector3(0.05f, 0.12f, 0.10f);
                caughtBird.transform.localRotation = Quaternion.Euler(0f, 35f, 82f);     // 옆으로 누운 갈매기
                WildlifeVisual.Create(caughtBird.transform, WildlifeModel.GullSitting, Color.white, 0.3f);
            }
            if (caughtBird != null)
                caughtBird.SetActive(caught > 0);
        }

        private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);
    }
}
