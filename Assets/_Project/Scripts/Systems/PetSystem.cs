using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using MakeGame.Data;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 애완동물 전체를 맡는다. 먹이 내밀기(H를 누르고 있기), 길들이기, 데리고 다니기, 도움, 저장.
    ///
    ///  · 먹이를 내밀면 가까운 짐승 하나가 달아나지 않고 다가와 받아먹는다. 몇 번 먹으면 길든다.
    ///  · 종류마다 한 마리까지 데리고 다닌다. 기다리게 둔 동물이 있을 때 같은 종류를 새로 길들이면 바뀐다.
    ///  · 수치와 먹이는 PetRules, 야생일 때의 상태는 WildBond, 몸과 움직임은 PetCompanion에 있다.
    /// </summary>
    public class PetSystem : MonoBehaviour
    {
        private const float HintDistance = 9f;
        private const float WarnDistance = 26f;
        private const float WarnRepeatSeconds = 45f;
        /// <summary>다른 위험이라도 이 시간 안에는 다시 알리지 않는다(초).</summary>
        private const float WarnGapSeconds = 12f;
        /// <summary>이 안에 살아 있는 위험이 있으면 싸움 중으로 보고 동물이 조준을 가리지 않는다(m).</summary>
        private const float FightDistance = 10f;
        private const float GuardDistance = 7f;
        /// <summary>먹이를 받아먹기 전에 손 앞에서 망설이는 시간(초).</summary>
        private const float SniffSeconds = 0.8f;

        public static PetSystem Instance { get; private set; }

        /// <summary>먹이를 내미는 키. 누르고 있는 동안만 내민다.</summary>
        public KeyCode feedKey = KeyCode.H;

        private readonly List<PetCompanion> pets = new List<PetCompanion>();
        private readonly Dictionary<HazardSource, float> warnedAt = new Dictionary<HazardSource, float>();

        private PlayerController player;
        private InteractionController interaction;
        private Dictionary<string, ItemData> itemsByName;
        private float seaLevel;
        private float searchTimer;
        private float landTimer;
        private float helpTimer;
        private float nextWarningAt;
        private bool onLand = true;
        private RaftStructure playerRaft;
        private Vector3 lastPlayerPosition;
        private float playerSpeed;

        private bool offering;
        private WildBond wildTarget;
        private PetCompanion petTarget;
        private float sniffTimer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            Instance = null;
            SceneManager.sceneLoaded -= CreateForScene;
            SceneManager.sceneLoaded += CreateForScene;
        }

        /// <summary>씬마다 새로 만든다. 다시 시작하면 애완동물도 처음부터다.</summary>
        private static void CreateForScene(Scene scene, LoadSceneMode mode)
        {
            if (Instance == null)
                new GameObject("PetSystem").AddComponent<PetSystem>();
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        private PlayerInventory Inventory => interaction != null ? interaction.inventory : null;

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || !FindPlayer(dt))
                return;

            Vector3 moved = player.transform.position - lastPlayerPosition;
            lastPlayerPosition = player.transform.position;
            moved.y = 0f;
            playerSpeed = Mathf.Lerp(playerSpeed, moved.magnitude / dt, 1f - Mathf.Exp(-10f * dt));

            UpdateOffer(dt);
            if (pets.Count == 0)
                return;

            UpdateWhereabouts(dt);
            for (int i = pets.Count - 1; i >= 0; i--)
            {
                PetCompanion pet = pets[i];
                if (pet == null)
                {
                    pets.RemoveAt(i);
                    continue;
                }
                pet.Slot = i;
                pet.KeepUp(player.transform, onLand, playerRaft);
                if (pet.TickHunger(dt))
                    SaveNoticeUI.Show($"{PetRules.Josa(pet.DisplayName, "이", "가")} 배고파합니다. [{feedKey}]로 먹이를 주세요");
                TickGift(pet, dt);
            }

            helpTimer -= dt;
            if (helpTimer <= 0f)
            {
                helpTimer = 0.4f;
                WatchForDanger();
            }
        }

        private bool FindPlayer(float dt)
        {
            if (player != null && interaction != null)
                return true;
            searchTimer -= dt;
            if (searchTimer > 0f)
                return false;
            searchTimer = 1f;
            player = FindAnyObjectByType<PlayerController>();
            interaction = FindAnyObjectByType<InteractionController>();
            if (player == null || interaction == null)
                return false;
            lastPlayerPosition = player.transform.position;
            seaLevel = SpawnLandPlacement.ResolveSeaLevel();
            return true;
        }

        /// <summary>플레이어가 뭍에 있는지, 물 위의 뗏목에 있는지 가끔 다시 본다.</summary>
        private void UpdateWhereabouts(float dt)
        {
            landTimer -= dt;
            if (landTimer > 0f)
                return;
            landTimer = 0.3f;
            onLand = PetCompanion.IsLand(player.transform.position, seaLevel);
            playerRaft = null;
            if (onLand)
                return;
            var rafts = RaftStructure.All;
            for (int i = 0; i < rafts.Count; i++)
            {
                if (rafts[i] != null && rafts[i].IsRiderAboard)
                    playerRaft = rafts[i];
            }
        }

        // ── 먹이 내밀기와 길들이기 ─────────────────────────────────────────────

        private void UpdateOffer(float dt)
        {
            bool wasOffering = offering;
            offering = Input.GetKey(feedKey) && !CursorLockController.IsWindowOpen
                && (RaftSailing.Active == null || !RaftSailing.Active.IsSteering);
            if (!offering)
            {
                wildTarget = null;
                petTarget = null;
                return;
            }

            if (!wasOffering || !IsStillInterested())
            {
                sniffTimer = 0f;
                PickTarget();
            }
            if (wildTarget == null && petTarget == null)
                return;
            // 뛰면 야생 짐승은 놀라 달아난다. 걷는 것은 괜찮다.
            if (wildTarget != null && IsRunning())
            {
                sniffTimer = 0f;
                return;
            }

            Transform target = wildTarget != null ? wildTarget.transform : petTarget.transform;
            if (wildTarget != null)
                wildTarget.Lure();
            else
                petTarget.Lure();
            bool busy = wildTarget != null ? wildTarget.IsEating : petTarget.IsEating;
            if (busy || FlatDistance(target.position) > PetRules.FeedDistance)
            {
                sniffTimer = 0f;
                return;
            }
            sniffTimer += dt;
            if (sniffTimer >= SniffSeconds)
            {
                sniffTimer = 0f;
                Feed();
            }
        }

        private void Feed()
        {
            WildlifeModel model = wildTarget != null ? wildTarget.Model : petTarget.Model;
            ItemData food = FindFood(model);
            if (food == null || !Inventory.RemoveItems(food, 1))
                return;
            AudioManager.Instance?.PlayEat();

            if (petTarget != null)
            {
                petTarget.Eat();
                return;
            }
            wildTarget.Eat();
            int needed = PetRules.Of(model).feedings;
            if (wildTarget.Trust < needed)
                return;

            Tame(wildTarget);
            wildTarget = null;
        }

        private void Tame(WildBond bond)
        {
            PetCompanion old = FindPet(bond.Model);
            if (old != null)
            {
                pets.Remove(old);
                Destroy(old.gameObject);
            }

            Transform body = bond.transform;
            PetCompanion pet = PetCompanion.Create(bond.Model, bond.Seed, body.position, body.eulerAngles.y, body.localScale.x,
                PetRules.FoodSeconds * 2f);
            PetRules.Kind kind = PetRules.Of(bond.Model);
            pet.GiftSeconds = kind.giftSeconds;
            pet.Slot = pets.Count;
            pets.Add(pet);
            bond.LeaveWild();
            AudioManager.Instance?.PlayStageComplete();
            SaveNoticeUI.Show(old != null
                ? $"새 {PetRules.Josa(pet.DisplayName, "이", "가")} 따라옵니다. 기다리던 {PetRules.Josa(pet.DisplayName, "은", "는")} 숲으로 돌아갔습니다"
                : $"{PetRules.Josa(pet.DisplayName, "이", "가")} 따라옵니다 · {kind.help}");
        }

        private bool IsRunning()
        {
            float walk = player.moveSpeed;
            if (interaction.skills != null)
                walk *= interaction.skills.GetPhysicalMoveSpeedMultiplier();
            return playerSpeed > walk * 1.15f;
        }

        /// <summary>고른 짐승이 아직 가까이 있고 먹일 것도 남아 있는가.</summary>
        private bool IsStillInterested()
        {
            if (petTarget != null)
                return FlatDistance(petTarget.transform.position) < PetRules.LureDistance
                    && (petTarget.IsEating || PetRules.WantsFood(petTarget.FullSeconds)) && FindFood(petTarget.Model) != null;
            return wildTarget != null && wildTarget.isActiveAndEnabled && wildTarget.IsPresent
                && FlatDistance(wildTarget.transform.position) < PetRules.LureDistance * 1.2f && FindFood(wildTarget.Model) != null;
        }

        /// <summary>배고픈 내 동물이 곁에 있으면 먼저, 아니면 가장 가까운 야생 짐승을 고른다.</summary>
        private void PickTarget()
        {
            petTarget = null;
            float best = PetRules.FeedDistance * 2f;
            foreach (PetCompanion pet in pets)
            {
                if (pet == null || pet.IsAboard || !PetRules.WantsFood(pet.FullSeconds) || FindFood(pet.Model) == null)
                    continue;
                float distance = FlatDistance(pet.transform.position);
                if (distance < best)
                {
                    best = distance;
                    petTarget = pet;
                }
            }
            wildTarget = petTarget == null ? NearestWild(PetRules.LureDistance, true) : null;
            if (petTarget != null || wildTarget != null)
                return;

            // 곁에 아무도 없으면 조금 떨어진 내 동물이라도 부른다.
            foreach (PetCompanion pet in pets)
            {
                if (pet != null && !pet.IsAboard && PetRules.WantsFood(pet.FullSeconds) && FindFood(pet.Model) != null
                    && FlatDistance(pet.transform.position) < PetRules.LureDistance)
                    petTarget = pet;
            }
        }

        private WildBond NearestWild(float radius, bool withFood)
        {
            WildBond found = null;
            float best = radius;
            IReadOnlyList<WildBond> wild = WildBond.All;
            for (int i = 0; i < wild.Count; i++)
            {
                WildBond bond = wild[i];
                if (bond == null)
                    continue;
                float distance = FlatDistance(bond.transform.position);
                if (distance >= best || !CanTame(bond) || (withFood && FindFood(bond.Model) == null))
                    continue;
                best = distance;
                found = bond;
            }
            return found;
        }

        /// <summary>같은 종류를 이미 데리고 다니면 더 길들일 수 없다.</summary>
        private bool CanTame(WildBond bond)
        {
            if (!bond.IsPresent)
                return false;
            PetCompanion same = FindPet(bond.Model);
            return same == null || !same.Following;
        }

        private PetCompanion FindPet(WildlifeModel model)
        {
            foreach (PetCompanion pet in pets)
            {
                if (pet != null && pet.Model == model)
                    return pet;
            }
            return null;
        }

        /// <summary>가방에서 이 동물이 가장 좋아하는 먹이를 찾는다.</summary>
        private ItemData FindFood(WildlifeModel model)
        {
            PlayerInventory inventory = Inventory;
            PetRules.Kind kind = PetRules.Of(model);
            if (inventory == null || kind == null)
                return null;
            ItemData found = null;
            int best = int.MaxValue;
            foreach (InventoryItem item in inventory.items)
            {
                if (item == null || item.data == null || item.data == found)
                    continue;
                int rank = PetRules.FoodRank(kind, item.data.itemName);
                if (rank < 0 || rank >= best)
                    continue;
                best = rank;
                found = item.data;
            }
            return found;
        }

        private float FlatDistance(Vector3 point)
        {
            Vector3 offset = point - player.transform.position;
            return Mathf.Abs(offset.y) > 4f ? float.MaxValue : new Vector2(offset.x, offset.z).magnitude;
        }

        // ── 도움 ───────────────────────────────────────────────────────────────

        /// <summary>원숭이와 들염소가 가끔 물건을 주워 온다. 가방이 가득 차 있으면 자리가 날 때까지 기다린다.</summary>
        private void TickGift(PetCompanion pet, float dt)
        {
            PetRules.Kind kind = PetRules.Of(pet.Model);
            if (kind.giftSeconds <= 0f || !pet.CanHelp || !onLand || FlatDistance(pet.transform.position) > 20f)
                return;
            pet.GiftSeconds -= dt;
            if (pet.GiftSeconds > 0f)
                return;

            ItemData gift = FindItem(kind.gifts[Random.Range(0, kind.gifts.Length)]);
            PlayerInventory inventory = Inventory;
            if (gift == null || inventory == null || !inventory.CanAccept(gift))
            {
                pet.GiftSeconds = 20f;
                return;
            }
            pet.GiftSeconds = kind.giftSeconds;
            if (!inventory.TryAddItem(gift))
                return;
            AudioManager.Instance?.PlayPickup();
            SaveNoticeUI.Show($"{PetRules.Josa(pet.DisplayName, "이", "가")} {PetRules.Josa(gift.itemName, "을", "를")} 찾아 왔습니다");
        }

        /// <summary>사슴은 위험을 알리고 멧돼지는 들이받는다.</summary>
        private void WatchForDanger()
        {
            Vector3 here = player.transform.position;
            bool fighting = HazardSource.FindNearest(here, FightDistance, false, true) != null;
            foreach (PetCompanion pet in pets)
                pet.SetDangerNear(fighting);

            PetCompanion deer = FindPet(WildlifeModel.Deer);
            if (deer != null && deer.CanHelp && Time.time >= nextWarningAt && FlatDistance(deer.transform.position) < 20f)
            {
                HazardSource danger = HazardSource.FindNearest(here, WarnDistance, false);
                if (danger != null && (!warnedAt.TryGetValue(danger, out float last) || Time.time - last > WarnRepeatSeconds))
                {
                    if (warnedAt.Count > 64)
                        warnedAt.Clear();
                    warnedAt[danger] = Time.time;
                    nextWarningAt = Time.time + WarnGapSeconds;
                    Vector3 offset = danger.transform.position - here;
                    float angle = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg - player.transform.eulerAngles.y;
                    string name = InteractionPromptUI.GetHazardDisplayName(danger.hazardType);
                    deer.StareAt(danger.transform.position);
                    SaveNoticeUI.Show($"사슴이 귀를 세웁니다. {PetRules.DirectionName(angle)}에 {PetRules.Josa(name, "이", "가")} 있습니다");
                }
            }

            PetCompanion boar = FindPet(WildlifeModel.Boar);
            if (boar != null && boar.CanHelp && FlatDistance(boar.transform.position) < 12f)
                boar.TryCharge(HazardSource.FindNearest(here, GuardDistance, true));
        }

        private ItemData FindItem(string itemName)
        {
            if (itemsByName == null)
            {
                itemsByName = new Dictionary<string, ItemData>();
                ItemDataRegistry registry = ItemDataRegistry.LoadFromResources();
                if (registry != null)
                {
                    foreach (ItemData item in registry.allItems)
                    {
                        if (item != null && !string.IsNullOrEmpty(item.itemName))
                            itemsByName[item.itemName] = item;
                    }
                }
            }
            return itemsByName.TryGetValue(itemName, out ItemData found) ? found : null;
        }

        // ── 안내 문구(InteractionPromptUI가 부른다) ─────────────────────────────

        /// <summary>먹이를 내미는 동안의 안내. 무엇을 조준하고 있든 이것이 먼저다.</summary>
        public bool TryBuildOfferPrompt(out string main, out string sub, out bool blocked)
        {
            main = $"[{feedKey}] 먹이 내미는 중";
            sub = "";
            blocked = false;
            if (!offering || player == null)
                return false;

            if (petTarget != null)
            {
                sub = petTarget.IsEating ? $"{petTarget.DisplayName} · 먹는 중" : $"{PetRules.Josa(petTarget.DisplayName, "이", "가")} 다가온다";
                return true;
            }
            if (wildTarget != null)
            {
                string name = WildlifeAgent.DisplayName(wildTarget.Model);
                string state = IsRunning() ? "뛰면 놀란다" : wildTarget.IsEating ? "먹는 중" : "가만히 있으면 다가온다";
                sub = $"{name} · {state} · 친해짐 {wildTarget.Trust}/{PetRules.Of(wildTarget.Model).feedings}";
                return true;
            }

            blocked = true;
            WildBond hungry = NearestWild(PetRules.LureDistance, false);
            sub = hungry != null
                ? $"{WildlifeAgent.DisplayName(hungry.Model)}에게 줄 먹이가 없다 · {FoodNames(hungry.Model)}"
                : "먹이를 받아먹을 동물이 가까이에 없다";
            return true;
        }

        /// <summary>아무것도 조준하지 않았을 때, 앞에 길들일 수 있는 짐승이 보이면 띄우는 안내.</summary>
        public bool TryBuildNearbyPrompt(out string main, out string sub, out bool blocked)
        {
            main = sub = "";
            blocked = false;
            if (player == null || interaction == null || interaction.interactionCamera == null)
                return false;
            WildBond bond = NearestWild(HintDistance, false);
            if (bond == null)
                return false;
            Transform view = interaction.interactionCamera.transform;
            if (Vector3.Angle(view.forward, bond.transform.position + Vector3.up * 0.5f - view.position) > 22f)
                return false;

            main = $"[{feedKey}] {WildlifeAgent.DisplayName(bond.Model)}에게 먹이 내밀기 (누르고 있기)";
            blocked = FindFood(bond.Model) == null;
            sub = blocked ? $"먹이 필요 · {FoodNames(bond.Model)}" : $"친해짐 {bond.Trust}/{PetRules.Of(bond.Model).feedings}";
            return true;
        }

        /// <summary>사냥 안내 뒤에 붙이는 말. 길들일 수 없는 대상이면 빈 문자열이다.</summary>
        public string DescribeTaming(GameObject creature)
        {
            var bond = creature.GetComponent<WildBond>();
            return bond != null && CanTame(bond) ? $" · [{feedKey}] 먹이로 길들이기" : "";
        }

        /// <summary>내 동물을 조준했을 때의 안내.</summary>
        public void BuildPetPrompt(PetCompanion pet, string key, out string main, out string sub)
        {
            main = pet.Following ? $"{key} {pet.DisplayName} 기다리게 하기" : $"{key} {pet.DisplayName} 따라오게 하기";
            string state = pet.IsHungry ? $"배고픔 · {FoodNames(pet.Model)}"
                : $"배부름 {Mathf.CeilToInt(pet.FullSeconds / PetRules.MaxFullSeconds * 100f)}% · {PetRules.Of(pet.Model).help}";
            sub = PetRules.WantsFood(pet.FullSeconds) ? $"{state} · [{feedKey}] 먹이" : state;
        }

        /// <summary>게임에 실제로 있는 먹이 이름만 앞에서부터 세 개 적는다.</summary>
        private string FoodNames(WildlifeModel model)
        {
            FindItem("");    // 목록을 준비한다
            string names = "";
            int count = 0;
            foreach (string food in PetRules.Of(model).foods)
            {
                if (count >= 3 || !itemsByName.ContainsKey(food))
                    continue;
                names += count == 0 ? food : ", " + food;
                count++;
            }
            return names;
        }

        // ── 저장 ───────────────────────────────────────────────────────────────

        /// <summary>지금 데리고 있는 동물을 저장 목록에 적는다.</summary>
        public void WriteTo(List<PetSaveEntry> entries)
        {
            foreach (PetCompanion pet in pets)
            {
                if (pet == null)
                    continue;
                Vector3 position = pet.transform.position;
                entries.Add(new PetSaveEntry
                {
                    kind = pet.Model.ToString(), posX = position.x, posY = position.y, posZ = position.z,
                    yaw = pet.transform.eulerAngles.y, scale = pet.transform.localScale.x, seed = pet.Seed,
                    following = pet.Following, fullSeconds = pet.FullSeconds, giftSeconds = pet.GiftSeconds
                });
            }
        }

        /// <summary>지금 있는 동물을 치우고 저장된 동물을 되살린다. 모르는 종류는 건너뛴다.</summary>
        public void Restore(List<PetSaveEntry> entries)
        {
            foreach (PetCompanion pet in pets)
            {
                if (pet != null)
                    Destroy(pet.gameObject);
            }
            pets.Clear();
            warnedAt.Clear();
            wildTarget = null;
            petTarget = null;
            landTimer = 0f;
            if (player != null)
                lastPlayerPosition = player.transform.position;
            if (entries == null)
                return;

            foreach (PetSaveEntry entry in entries)
            {
                if (!System.Enum.TryParse(entry.kind, out WildlifeModel model) || PetRules.Of(model) == null || FindPet(model) != null)
                    continue;
                PetCompanion pet = PetCompanion.Create(model, entry.seed, new Vector3(entry.posX, entry.posY, entry.posZ), entry.yaw,
                    entry.scale > 0.1f ? entry.scale : 1f, entry.fullSeconds);
                pet.SetFollowing(entry.following);
                pet.GiftSeconds = entry.giftSeconds;
                pet.Slot = pets.Count;
                pets.Add(pet);
            }
        }
    }
}
