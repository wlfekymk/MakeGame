using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 모닥불. 발화 도구와 나뭇가지를 소모해 불을 붙이고, 불이 켜져 있는 동안 생음식을 조리할 수 있다.
    /// Stranded Deep 기준: 조리하지 않은 음식을 먹으면 식중독 위험이 있으므로, 요리(Cooking) 스킬 진행의 핵심 시설이다.
    ///
    /// B4-1 (Spec_15 3단계 배선): SurvivalBalanceConfig를 선택적(nullable) 참조로 받는다.
    /// 폴백으로 읽는 config 필드 — secondsPerFuel ← campfireSecondsPerFuel,
    /// cookingExperience ← campfireCookingExperience.
    /// 폴백은 해당 필드가 0 이하(미설정)일 때만 적용되므로 씬/프리팹 직렬화 값이 항상 이긴다
    /// (SurvivalStats.ApplyBalanceConfigFallback과 동일한 규칙).
    /// </summary>
    public class Campfire : MonoBehaviour
    {
        [Header("밸런스 config (선택, B4-1)")]
        [Tooltip("연결하면, 아래 secondsPerFuel/cookingExperience가 0 이하로(미설정) 남아있는 경우에" +
            " 한해 config의 campfireSecondsPerFuel/campfireCookingExperience 값을 대신 쓴다." +
            " 씬/프리팹에 이미 의미 있는(양수) 값이 직렬화돼 있으면 절대 덮어쓰지 않는다.")]
        public SurvivalBalanceConfig balanceConfig;

        [Tooltip("점화에 필요한 발화 도구 (파이어스타터, 무제한 사용 가능)")]
        public ItemData fireStarterItem;

        [Tooltip("대체 발화 도구 (라이터, 유한 사용 - 시작 아이템으로 지급됨). 버그 수정: 플레이어가 " +
            "불시착 직후 라이터를 들고 시작하는데도 점화 판정이 파이어스타터만 확인해 실제로는 전혀 쓰이지 " +
            "않는 죽은 시작 아이템이었다. 파이어스타터가 없으면 이 아이템으로도 점화할 수 있게 한다.")]
        public ItemData alternateFireStarterItem;

        [Tooltip("연료로 사용하는 아이템 (나뭇가지)")]
        public ItemData fuelItem;

        [Tooltip("연료 1개당 유지되는 시간(초)")]
        public float secondsPerFuel = 30f;

        [Tooltip("현재 불이 켜져 있는지 여부")]
        public bool isLit = false;

        [Tooltip("불이 꺼지기까지 남은 시간(초)")]
        public float remainingFuelSeconds = 0f;

        [Tooltip("조리 성공 시 지급할 요리(Cooking) 스킬 경험치")]
        public float cookingExperience = 8f;

        // ── 활성 모닥불 목록 (정착 배치 2) ─────────────────────────────────────────────────────
        //
        // 왜 필요한가: 저장궤가 홈 반경 안의 모닥불에 연료를 자동으로 넣어주려면(Design_Settlement 2-3
        // 3번) Shelter가 주기적으로 "내 반경 안의 모닥불"을 알아야 한다. FindObjectsByType을 주기적으로
        // 돌리는 대신 Shelter.activeShelters와 완전히 같은 방식의 정적 목록을 둔다 - 모닥불은 몇 채
        // 되지 않지만 씬 전체 순회는 프레임마다 하기에 비싸다.

        private static readonly List<Campfire> activeCampfires = new List<Campfire>();

        /// <summary>현재 씬에 살아 있는 모닥불 목록(읽기 전용).</summary>
        public static IReadOnlyList<Campfire> Active => activeCampfires;

        private void OnEnable()
        {
            if (!activeCampfires.Contains(this))
                activeCampfires.Add(this);
        }

        private void OnDisable()
        {
            activeCampfires.Remove(this);
        }

        /// <summary>
        /// 저장궤(Shelter의 SlotChest)가 보관 중인 연료를 대신 넣어준다. 인벤토리/발화 도구를 전혀
        /// 건드리지 않는 별도 경로다 - 소모 판정은 이미 저장궤 쪽에서 끝났고, 여기서는 그 결과만
        /// 반영한다. TryLight와 달리 발화 도구를 요구하지 않는 이유: 이 경로는 "플레이어가 한 번 붙여
        /// 놓은 불을 집이 계속 먹여 살린다"는 규칙이고(Shelter.TryRefuelCampfire 참고), 꺼진 지 오래인
        /// 차가운 모닥불을 저장궤가 스스로 점화하지는 않는다.
        /// </summary>
        /// <param name="units">넣을 연료 개수(1개당 secondsPerFuel).</param>
        public void AddFuelFromStorage(int units)
        {
            if (units <= 0)
                return;

            remainingFuelSeconds += secondsPerFuel * units;
            isLit = true;
        }

        /// <summary>
        /// 초기화 시점에 balanceConfig 폴백을 적용한다.
        /// </summary>
        private void Awake()
        {
            ApplyBalanceConfigFallback();
            DeckSeat.TrySeat(transform, true);

            // B4-11: 불꽃/연기/불빛 이펙트를 코드로 붙인다. CampfireEffect는 isLit을 읽기만 하는
            // 시각 전용 컴포넌트라 연료/조리 로직에는 아무 영향이 없다(이 한 줄을 지우면 이펙트만
            // 사라지고 게임플레이는 그대로다).
            CampfireEffect.EnsureAttached(gameObject);

            // 실물 모델(Models/campfire_a) 시각 교체 - CampfireEffect와 같은 시각 전용 훅.
            // [식량 루프] **훈연기 위에서는 붙이지 않는다.** 훈연기는 같은 오브젝트에 이 컴포넌트를 달아
            // E(점화)/R(투입) 경로를 물려받는데(Smoker 클래스 주석), 모델 교체까지 따라오면 훈연대
            // 밑에 모닥불 실물 모델이 통째로 겹쳐 서 버린다. 불꽃/연기 이펙트는 훈연기에도 맞으므로 그대로 둔다.
            if (GetComponent<Smoker>() == null && GetComponent<CampfireVisual>() == null)
                gameObject.AddComponent<CampfireVisual>();
        }

        /// <summary>
        /// balanceConfig가 있을 때, 0 이하로 남아있는(=미설정) 필드만 골라 config 값으로 채운다.
        /// secondsPerFuel이 0이면 불이 붙자마자 꺼지고 cookingExperience가 0이면 요리 스킬이 전혀
        /// 오르지 않으므로, 0 이하를 "아직 설정되지 않음"의 안전한 신호로 삼는다.
        /// balanceConfig가 비어 있으면 아무 것도 하지 않는다(기존 동작 100% 유지, NRE 없음).
        /// </summary>
        private void ApplyBalanceConfigFallback()
        {
            // B4-2: 인스펙터에서 연결되지 않았으면 Resources의 공용 에셋을 자동으로 집는다.
            // 런타임 생성 컴포넌트(WeatherSystem/Campfire/WaterStill 등)는 인스펙터 연결 수단이
            // 아예 없어서, 이 경로가 없으면 balanceConfig가 영원히 null로 남는다.
            if (balanceConfig == null)
                balanceConfig = SurvivalBalanceConfig.Active;
            if (balanceConfig == null)
                return;

            if (secondsPerFuel <= 0f) secondsPerFuel = balanceConfig.campfireSecondsPerFuel;
            if (cookingExperience <= 0f) cookingExperience = balanceConfig.campfireCookingExperience;
        }

        /// <summary>
        /// 매 프레임 자동으로 남은 연료 시간을 줄인다.
        /// </summary>
        private void Update()
        {
            Tick(Time.deltaTime);
        }

        /// <summary>
        /// 남은 연료 시간을 줄이고, 다 떨어지면 불을 끈다.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (!isLit)
                return;

            // [식량 루프] 이 불이 훈연기의 것이면 **태운 연료 시간만큼** 훈연을 진행시킨다.
            // 훈연 진행을 Smoker.Update의 Time.deltaTime이 아니라 여기 두는 이유: 이 Tick은 실시간
            // (Update)뿐 아니라 취침으로 건너뛴 시간(Shelter.SettleHomesForSkippedTime)과 우천 가속
            // (WeatherSystem)에서도 불린다. 훈연을 따로 재면 "자는 동안 연료만 타고 고기는 그대로"가
            // 되어 연료가 조용히 증발한다. "훈연 진행 = 실제로 탄 연료"로 묶으면 세 경로가 저절로 맞는다.
            // 남은 연료보다 더 진행하지는 않는다 - 60초치 연료로 300초를 건너뛰면 그 60초만 익는다.
            var smoker = GetComponent<Smoker>();
            if (smoker != null)
                smoker.AdvanceSmoking(Mathf.Min(deltaTime, Mathf.Max(0f, remainingFuelSeconds)));

            remainingFuelSeconds -= deltaTime;
            if (remainingFuelSeconds <= 0f)
            {
                remainingFuelSeconds = 0f;
                isLit = false;
            }
        }

        /// <summary>
        /// 인벤토리에서 발화 도구 보유 여부를 확인하고 연료 1개를 소모하여 모닥불을 켠다.
        /// 이미 켜져 있으면 연료를 추가로 소모해 유지 시간을 늘린다 (장작 추가).
        /// 버그 수정: 파이어스타터(무제한)가 없으면 라이터(유한, 시작 아이템)로도 점화할 수 있다 -
        /// 파이어스타터를 우선 사용해 유한 자원인 라이터를 최대한 아낀다. 실제로 소모되는 쪽만
        /// PlayerInventory.UseItem으로 내구도를 1 줄인다(파이어스타터는 무제한이라 사실상 그대로 유지).
        /// </summary>
        public bool TryLight(PlayerInventory inventory)
        {
            if (inventory == null)
                return false;

            InventoryItem starterItem = FindAvailableFireStarter(inventory);
            if (fireStarterItem != null || alternateFireStarterItem != null)
            {
                if (starterItem == null)
                    return false;
            }

            if (fuelItem != null)
            {
                if (inventory.GetItemCount(fuelItem) <= 0)
                    return false;
                inventory.RemoveItems(fuelItem, 1);
            }

            if (starterItem != null)
                inventory.UseItem(starterItem);

            isLit = true;
            remainingFuelSeconds += secondsPerFuel;

            // 연결(B-3): tech-artist가 AudioManager에 만들어 둔 전용 모닥불 점화 성공음으로 교체.
            // 예전에는 PlayCraftSuccess()를 재사용해 "제작"과 "점화"가 같은 소리로 구분이 안 됐다.
            AudioManager.Instance?.PlayCampfireLit();

            return true;
        }

        /// <summary>
        /// 보유한 발화 도구 중 실제로 사용할 인스턴스 하나를 찾는다. 무제한 도구(파이어스타터)를
        /// 우선하고, 없으면 유한 도구(라이터)를 사용한다. 어느 쪽도 지정/보유하지 않았으면 null.
        /// </summary>
        private InventoryItem FindAvailableFireStarter(PlayerInventory inventory)
        {
            if (fireStarterItem != null)
            {
                var item = inventory.FindItem(fireStarterItem);
                if (item != null)
                    return item;
            }

            if (alternateFireStarterItem != null)
            {
                var item = inventory.FindItem(alternateFireStarterItem);
                if (item != null)
                    return item;
            }

            return null;
        }

        /// <summary>
        /// 모닥불에서 R을 눌렀을 때 구울 재료. 생고기와 생선이 먼저이고, 없으면 구워 먹을 수 있는 열매다.
        /// 열매는 날로 먹어도 되는 음식(isRawFood가 아님)이라 고기보다 뒤로 미룬다. 화면 안내와 실제 조리가 함께 쓴다.
        /// </summary>
        public static ItemData FindCookable(PlayerInventory inventory)
        {
            if (inventory == null)
                return null;

            ItemData fruit = null;
            foreach (var item in inventory.items)
            {
                if (item.data == null || item.data.cookedResult == null)
                    continue;
                if (item.data.isRawFood)
                    return item.data;
                if (fruit == null)
                    fruit = item.data;
            }
            return fruit;
        }

        /// <summary>
        /// 재료 하나를 익힌 음식으로 조리한다. 불이 켜져 있어야 하고, 재료에 조리 결과(cookedResult)가 있어야 한다.
        /// 성공 시 인벤토리의 생음식 1개를 조리 결과 아이템으로 바꾸고 요리 스킬 경험치를 준다.
        /// </summary>
        public bool CookItem(PlayerInventory inventory, PlayerSkills skills, ItemData rawFood)
        {
            if (!isLit || inventory == null || rawFood == null)
                return false;

            // [식량 루프] 이 불이 훈연기의 것이면 즉시 굽지 않고 훈연대에 건다.
            // 조작(훈연기를 조준하고 R)과 입력 처리(InteractionController.CookFirstRawFoodAtTarget)를
            // 한 줄도 바꾸지 않고 훈연기를 얹기 위한 분기다 - 새 키도, 새 입력 분기도 없다.
            // 평범한 모닥불에는 Smoker가 없으므로 이 검사 한 번 외에는 예전과 완전히 같은 경로다.
            var smoker = GetComponent<Smoker>();
            if (smoker != null)
                return smoker.TryInsert(inventory, skills, rawFood);

            if (rawFood.cookedResult == null)
                return false;

            // [B18] **지우기 전에** 받을 수 있는지 본다. 순서를 지키지 않으면 생식품만 사라지고
            // 익힌 음식은 못 받는 경우가 생긴다(생식품 스택이 2개 이상이면 칸이 비지 않는다).
            if (!inventory.CanAccept(rawFood.cookedResult))
            {
                AudioManager.Instance?.PlayActionFail();
                Debug.Log("[Campfire] 가방이 가득 차 조리할 수 없다");
                return false;
            }

            if (!inventory.RemoveItems(rawFood, 1))
                return false;

            inventory.AddItem(rawFood.cookedResult);

            if (skills != null)
                skills.AddExperience(SkillType.Cooking, cookingExperience);

            return true;
        }
    }
}
