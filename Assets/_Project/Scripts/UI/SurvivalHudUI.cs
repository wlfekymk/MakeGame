using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using MakeGame.Data;
using MakeGame.Player;
using MakeGame.Systems;

namespace MakeGame.UI
{
    /// <summary>
    /// 정식 UGUI 기반 생존 HUD. DebugHud(OnGUI로 숫자를 텍스트로 나열하던 "임시" 화면)를 대체하는
    /// 플레이어용 화면으로, 체력/허기/갈증/일사병/산소를 둥근 5칸 게이지로, 중독/출혈/골절 상태 이상을
    /// 활성화됐을 때만 나타나는 아이콘으로, 경과 일수와 **현재 할 일 한 줄**을 보여준다.
    /// 날짜와 목표는 왼쪽 위, 게이지는 왼쪽 아래에 놓이며, 씬에 미리 배치할 필요 없이 스스로 생성된다.
    ///
    /// [배치 24] 상시 노출되던 배/경비행기 진행도 두 줄은 여기서 빠졌다. 그 정보는 퀘스트 창(J)의
    /// "항해" 묶음으로 옮겨졌다(UI/QuestUI.cs · Systems/QuestSystem.cs). HUD에 남는 목표 관련
    /// 정보는 "지금 할 일" 한 줄뿐이고, 줄 끝의 [J]가 나머지 전부가 있는 곳을 가리킨다.
    /// 버그 관련: DontDestroyOnLoad 싱글턴(CombatFeedbackUI 방식)이 아니라 DayNightCycle과 동일한
    /// RuntimeInitializeLoadType.SubsystemRegistration + SceneManager.sceneLoaded 패턴을 쓴다.
    /// 이 HUD가 참조하는 SurvivalStats 등은 Player 오브젝트에 있는데, 사망 후 재시작(SceneManager.LoadScene)
    /// 시 씬 전체가 새로 만들어져 Player도 새 인스턴스가 되므로, AfterSceneLoad(최초 1회만 호출)로 만들면
    /// 재시작 후 HUD가 죽은 참조를 들고 있거나 아예 사라지는 문제가 생긴다. sceneLoaded 이벤트를 구독해
    /// 씬이 몇 번을 다시 로드되더라도 그때마다 새 HUD가 새 참조로 생성되게 한다.
    /// </summary>
    public class SurvivalHudUI : MonoBehaviour
    {
        private SurvivalStats survivalStats;
        private SurvivalClock survivalClock;
        private RaftStructure raftStructure;
        private AircraftRepairSystem aircraftRepair;

        /// <summary>둥근 게이지 하나를 이루는 부품 묶음. 고리를 5칸으로 쪼개 그린다.</summary>
        private class StatBar
        {
            public GameObject row;       // 게이지 전체(필요할 때만 보이는 수치를 켜고 끈다)
            public RectTransform body;   // 맞거나 회복할 때 톡 튀는 부분
            public Image fill;           // 실제 값
            public Image ghost;          // "방금 잃은 만큼"(뒤에서 천천히 따라온다)
            public Image preview;        // 고른 음식을 먹으면 찰 만큼
            public Image glow;           // 위험할 때 뒤에서 번지는 빛
            public Image icon;
            public Text value;           // 숫자
            public Text label;           // 이름 또는 경고 문구
            public GameObject labelPlate; // 문구 뒤의 짙은 판(문구와 함께 켜고 끈다)
            public bool alwaysLabel;     // 드물게 나타나는 수치는 이름을 늘 붙인다
            public float ghostRatio = 1f;
            public float lastRatio = -1f;
            public float popTimer;
            public int lastShownValue = int.MinValue;
        }

        /// <summary>
        /// 고리를 몇 칸으로 쪼갤지. 디렉터 지시 "5칸으로 분리해서 보이고".
        /// 칸이 나뉘어 있으면 매끈한 고리보다 **줄어드는 것이 눈에 띈다** — 칸 하나가 통째로
        /// 꺼지는 순간이 생기기 때문이다.
        /// </summary>
        private const int SegmentCount = 5;

        /// <summary>칸 사이 빈틈(도). 그림 hud_ring에 뚫린 틈과 같은 값이어야 한다(Tools/ui/castaway_ui.py).</summary>
        private const float SegmentGapDegrees = 7f;

        /// <summary>잃은 양(고스트)이 따라붙는 속도. 초당 비율. 0.6초 정도면 눈이 쫓아온다.</summary>
        private const float GhostCatchUpPerSecond = 0.55f;

        /// <summary>한 번에 이만큼(비율) 넘게 바뀌면 게이지가 톡 튄다. 서서히 주는 허기에는 반응하지 않는다.</summary>
        private const float PopThreshold = 0.02f;
        private const float PopSeconds = 0.28f;

        private const float LargeGauge = 96f;
        private const float SmallGauge = 74f;

        private static readonly Color BoneColor = new Color(0.93f, 0.88f, 0.78f, 1f);

        // 기력은 게임플레이 쪽이 매 프레임 넣어 준다. 음수는 "아직 받은 적 없음"이고 그동안 게이지를 숨긴다.
        private static float staminaRatio = -1f;
        private static bool staminaExhausted;
        private CanvasGroup staminaGroup;
        private static readonly Color StaminaColor = new Color(0.52f, 0.76f, 0.30f, 1f);

        /// <summary>
        /// 남은 기력(0~1)을 게이지에 보여준다. exhausted는 다 써서 달릴 수 없는 동안 true다.
        /// 매 프레임 불러도 할당이 없고, HUD가 만들어지기 전에 불러도 된다.
        /// </summary>
        public static void SetStamina(float ratio, bool exhausted)
        {
            staminaRatio = Mathf.Clamp01(ratio);
            staminaExhausted = exhausted;
        }

        // 인벤토리에서 마우스를 올린 음식. 먹으면 얼마나 차는지 게이지에 미리 보여준다.
        private static ItemData previewItem;
        private ConsumptionSystem consumption;

        /// <summary>먹으면 찰 만큼을 게이지에 미리 보여준다. null이면 지운다.</summary>
        public static void SetRestorePreview(ItemData item)
        {
            previewItem = item;
        }

        private StatBar healthBar;
        private StatBar hungerBar;
        private StatBar thirstBar;
        private StatBar staminaBar;
        private StatBar sunstrokeBar;
        private StatBar oxygenBar;

        // 각 막대의 평소 색상(경고 상태가 아닐 때로 되돌아갈 기준값). CreateStatBar에서 채워진다.
        private Color healthBaseColor;
        private Color hungerBaseColor;
        private Color thirstBaseColor;
        private Color sunstrokeBaseColor;
        private Color oxygenBaseColor;

        // 위험 수준일 때 막대가 이 색으로 깜빡인다 (선명한 경고색).
        private static readonly Color WarningColor = new Color(1f, 0.15f, 0.15f, 1f);

        private Text dayLabel;
        private Text objectiveLabel;
        private GameObject goalStrip;
        private GameObject goalMark;

        // 목표 1줄(Design_Progression.md 3장 5단계 체인)에 쓰는 상태.
        // 원칙: 이 UI는 "무엇이 목표인지"를 판정하지 않는다. 외부(systems)가 SetObjective로 넣어준
        // 문자열을 그대로 표시하는 것이 정상 경로이고, 아직 판정 API가 없는 동안에만 아래
        // ResolveFallbackObjective()가 "지금 있는 public 시그니처만" 읽어 대략적인 문구를 만든다.
        // 한 번이라도 SetObjective가 불리면 그 뒤로는 폴백을 완전히 끈다(외부 판정이 항상 이긴다).
        private bool objectiveInjected = false;
        private string lastDisplayedObjective = null;
        private float objectiveRefreshTimer = 0f;
        private PlayerInventory playerInventory;

        // 목표 문구 갱신 주기(초). 매 프레임 인벤토리를 훑으면 낭비라서 간격을 둔다.
        private const float ObjectiveRefreshInterval = 0.5f;

        /// <summary>
        /// 이 씬의 HUD 인스턴스. 진행 단계 판정 시스템이 매번 FindAnyObjectByType를 하지 않고
        /// 목표 문구를 넣을 수 있도록 노출한다(씬 리로드마다 새 인스턴스로 교체된다).
        /// </summary>
        public static SurvivalHudUI Instance { get; private set; }

        private GameObject poisonIcon;
        private GameObject bleedingIcon;
        private GameObject brokenBoneIcon;

        // 가방(인벤토리 칸) 상태 칩. 상태 이상 아이콘과 같은 줄에 살고, 상태 이상과 같은 규칙으로
        // **필요할 때만 나타난다**(ArtDirection.md 4.1의 "발생 시에만 나타남" = Tier 0 취급).
        private Text inventoryChip;
        private GameObject inventoryChipPlate;
        private float capacityRefreshTimer = 0f;
        private string lastDisplayedCapacityText = null;
        private Color lastDisplayedCapacityColor;

        // 칸이 차오르는 속도는 초 단위로 느리므로 매 프레임 UsedSlots(소지품 전수 순회)를 셀 이유가 없다.
        private const float CapacityRefreshInterval = 0.25f;

        // 이 비율 이상 차면 칩이 나타난다. **가득 찬 뒤에 알리면 이미 늦다** - 채집 도중에 한 칸씩
        // 줄어드는 것을 보고 정리할 시간을 주는 것이 이 칩의 존재 이유다.
        private const float CapacityWarnRatio = 0.8f;

        // 거부 문구를 화면에 남겨두는 시간(초).
        private const float RejectMessageDuration = 3f;
        private string rejectedItemName = null;
        private float rejectMessageUntil = -1f;

        // 색은 새로 만들지 않는다(ArtDirection.md 1장). 이 파일에 이미 있는 두 값을 그대로 쓴다.
        private static readonly Color CapacityWarnColor = new Color(1f, 0.9f, 0.4f, 1f);   // 목표 줄과 같은 옅은 금색
        private static readonly Color CapacityFullColor = UITheme.DangerText;

        // 성능 개선(#7): Update()가 매 프레임 값 변화와 무관하게 $"..." 문자열 보간으로 .text를 다시 만들면
        // 불필요한 GC 할당이 누적된다. 화면에 실제로 표시되는 값(정수 일수)을 캐시해두고, 그 표시용 값이
        // 실제로 바뀐 프레임에만 문자열을 새로 만들어 대입한다. 정수라 float 오차 없이 "==" 비교가 안전하다.
        // 다만 최초 1회는 반드시 갱신돼야 하므로 절대 나올 수 없는 값(-1)을 "아직 표시한 적 없음" 센티널로 둔다.
        private int lastDisplayedDay = -1;

        /// <summary>
        /// 씬이 로드될 때마다(최초 시작이든 재시작이든) 새 SurvivalHudUI를 생성한다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            staminaRatio = -1f;
            staminaExhausted = false;
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                var go = new GameObject("SurvivalHudUI");
                go.AddComponent<SurvivalHudUI>();
            };
        }

        /// <summary>
        /// 씬에서 표시할 대상 시스템들을 찾아 참조를 캐시하고 UI를 생성한다.
        /// </summary>
        private void Start()
        {
            Instance = this;

            survivalStats = FindAnyObjectByType<SurvivalStats>();
            survivalClock = FindAnyObjectByType<SurvivalClock>();
            raftStructure = RaftStructure.Active;
            aircraftRepair = FindAnyObjectByType<AircraftRepairSystem>();
            playerInventory = FindAnyObjectByType<PlayerInventory>();

            previewItem = null;
            consumption = FindAnyObjectByType<ConsumptionSystem>();

            BuildUI();

            // 용량 때문에 채집이 거부된 사실은 반드시 화면에 나가야 한다. 이 프로젝트는 이미
            // "채집이 소리도 텍스트도 없이 무시되는" 사고를 냈고, PlayerInventory가 그 통로로
            // AddRejected를 열어두었다(PlayerInventory.cs AddRejected 주석).
            if (playerInventory != null)
                playerInventory.AddRejected += OnInventoryAddRejected;
        }

        /// <summary>
        /// 씬이 다시 로드되면 이 인스턴스는 파괴되고 새 HUD가 생성되므로, 정적 참조가 죽은
        /// 오브젝트를 계속 가리키지 않게 정리한다(CombatFeedbackUI와 동일한 패턴).
        /// </summary>
        private void OnDestroy()
        {
            if (playerInventory != null)
                playerInventory.AddRejected -= OnInventoryAddRejected;

            if (Instance == this)
                Instance = null;
        }

        /// <summary>
        /// 인벤토리가 가득 차 아이템을 받지 못했을 때 호출된다(PlayerInventory.AddRejected).
        /// 새 패널을 만들지 않고, 가방 칩의 문구를 몇 초 동안 "무엇이 거부됐는지"로 덮어쓴다 -
        /// 용량 정보가 원래 살던 자리에서 그대로 사유를 말하게 하는 것이 가장 읽히는 배치다.
        /// </summary>
        private void OnInventoryAddRejected(ItemData itemData)
        {
            rejectedItemName = itemData != null && !string.IsNullOrEmpty(itemData.itemName)
                ? itemData.itemName
                : "아이템";
            rejectMessageUntil = Time.unscaledTime + RejectMessageDuration;

            // 다음 프레임에 곧바로 반영되도록 폴링 대기를 취소한다(0.25초 늦게 뜨면 채집한 순간과 어긋난다).
            capacityRefreshTimer = 0f;
        }

        /// <summary>
        /// 현재 목표 1줄을 외부에서 주입한다(Design_Progression.md 6장 [요청] ui-engineer).
        /// 진행 단계 판정은 전적으로 호출부의 책임이고, 이 UI는 받은 문자열을 그대로 한 줄로 표시만 한다.
        /// 한 번이라도 호출되면 내부 폴백 판정은 영구히 꺼진다 - 외부 판정과 폴백이 매 0.5초마다
        /// 서로 문구를 덮어쓰며 깜빡이는 상황을 원천 차단하기 위함이다.
        /// null이나 빈 문자열을 넣으면 목표 줄이 비워진다(주입 우선 상태는 그대로 유지).
        /// </summary>
        public void SetObjective(string objective)
        {
            objectiveInjected = true;
            ApplyObjectiveText(objective ?? "");
        }

        /// <summary>
        /// 캔버스와 패널, 5개 수치 막대, 상태 이상 아이콘 3종, 배/비행기 진행도 텍스트를 생성한다.
        /// </summary>
        private void BuildUI()
        {
            var canvas = UIBuilder.CreateCanvas("SurvivalHudCanvas", sortOrder: 5);

            BuildGoalArea(canvas.transform);
            var panel = BuildVitalsArea(canvas.transform);

            // 개선(ArtDirection.md 1.3/1.1): "위급/전투" 의미의 빨강이 #CC4040/#D93333/#CC1A1A/#FF2626로
            // 흩어져 있던 것 중, 체력 평상시 색을 Danger Red #CC3333로 통일한다. WarningColor(펄스
            // 목표값, #FF2626)만 의도적으로 더 밝게 유지해 "평상시"와 "지금 위험" 깜빡임을 밝기로 구분한다.
            healthBaseColor = new Color(0.8f, 0.2f, 0.2f, 1f); // Danger Red #CC3333
            hungerBaseColor = new Color(0.85f, 0.55f, 0.2f, 1f);
            thirstBaseColor = new Color(0.25f, 0.55f, 0.85f, 1f);
            sunstrokeBaseColor = new Color(0.9f, 0.75f, 0.2f, 1f);
            oxygenBaseColor = new Color(0.3f, 0.85f, 0.8f, 1f);

            // 상태 이상 아이콘 줄: 평소엔 숨겨져 있다가 중독/출혈/골절 상태일 때만 나타난다.
            var statusRowGo = new GameObject("StatusRow", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(LayoutElement));
            statusRowGo.transform.SetParent(panel, false);
            statusRowGo.GetComponent<LayoutElement>().minHeight = 28f;
            var statusHlg = statusRowGo.GetComponent<HorizontalLayoutGroup>();
            statusHlg.spacing = 6f;
            statusHlg.childForceExpandWidth = false;
            statusHlg.childForceExpandHeight = true;
            statusHlg.childAlignment = TextAnchor.MiddleLeft;

            poisonIcon = CreateStatusIcon(statusRowGo.transform, "중독", new Color(0.5f, 0.85f, 0.2f, 1f), "status_poison");
            // 개선(ArtDirection.md 1.3): 출혈 아이콘 색도 체력 바와 동일하게 Danger Red #CC3333로 통일.
            bleedingIcon = CreateStatusIcon(statusRowGo.transform, "출혈", new Color(0.8f, 0.2f, 0.2f, 1f), "status_bleeding");
            brokenBoneIcon = CreateStatusIcon(statusRowGo.transform, "골절", new Color(0.8f, 0.8f, 0.8f, 1f), "status_broken_bone");

            // 가방 칩. 상태 이상 아이콘과 같은 줄을 쓰는 이유는 (1) 그 줄이 이미 "조건부로만 나타나는 것들"의
            // 자리이고, (2) HUD 패널 높이를 늘리지 않아도 되기 때문이다 - 이 줄은 어차피 22px를 늘 비워두고
            // 있어서 새 정보를 넣어도 다른 수치가 밀리지 않는다. HUD에 상시 한 줄을 더하는 것은
            // ArtDirection.md 4.1(정보 위계)에 반한다: 가방 칸은 체력·허기·갈증과 같은 급이 아니다.
            var chipPlate = UIBuilder.CreateHudPlate(statusRowGo.transform, "InventoryCapacity");
            inventoryChipPlate = chipPlate.gameObject;
            var chipHlg = inventoryChipPlate.AddComponent<HorizontalLayoutGroup>(); // 글자 길이에 판을 맞춘다
            chipHlg.padding = new RectOffset(9, 9, 2, 2);
            chipHlg.childAlignment = TextAnchor.MiddleLeft;
            inventoryChip = UIBuilder.CreateText(chipPlate, "Label", "", 15,
                CapacityWarnColor, TextAnchor.MiddleLeft);
            // 좁은 HUD 폭(280)에서 문구가 두 줄로 접히면 22px 줄 높이를 넘어 아래 진행도 문구를 덮는다.
            inventoryChip.horizontalOverflow = HorizontalWrapMode.Overflow;
            inventoryChipPlate.SetActive(false);

            // 정보 위계 3단(ArtDirection.md 4.1). 체력이 가장 크고, 허기·갈증은 보통 크기로 항상 보인다.
            // 일사병·산소는 의미가 생겼을 때만 오른쪽 끝에 나타나므로 앞의 게이지들은 자리를 옮기지 않는다.
            var gaugeRowGo = new GameObject("GaugeRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
            gaugeRowGo.transform.SetParent(panel, false);
            var gaugeHlg = gaugeRowGo.GetComponent<HorizontalLayoutGroup>();
            gaugeHlg.spacing = 10f;
            gaugeHlg.childForceExpandWidth = false;
            gaugeHlg.childForceExpandHeight = false;
            gaugeHlg.childAlignment = TextAnchor.LowerLeft;

            var gauges = gaugeRowGo.transform;
            healthBar = CreateGauge(gauges, "체력 위험", healthBaseColor, "stat_health", LargeGauge);
            hungerBar = CreateGauge(gauges, "배고픔", hungerBaseColor, "stat_hunger", SmallGauge);
            thirstBar = CreateGauge(gauges, "목마름", thirstBaseColor, "stat_thirst", SmallGauge);
            staminaBar = CreateGauge(gauges, "숨이 참", StaminaColor, "stat_stamina", SmallGauge);
            staminaBar.row.SetActive(false);
            staminaGroup = staminaBar.row.AddComponent<CanvasGroup>();
            sunstrokeBar = CreateGauge(gauges, "일사병", sunstrokeBaseColor, "stat_sunstroke", SmallGauge, alwaysLabel: true);
            oxygenBar = CreateGauge(gauges, "산소", oxygenBaseColor, "stat_oxygen", SmallGauge, alwaysLabel: true);
            sunstrokeBar.row.SetActive(false);
            oxygenBar.row.SetActive(false);

            // [배치 24] 여기 있던 배/경비행기 진행도 두 줄(BoatLabel / AircraftLabel)은 제거했다.
            // 두 줄 다 "상시 노출할 만큼 급한 정보가 아니면서 HUD 높이의 16%를 먹고" 있었고,
            // 지금은 퀘스트 창(J)의 "항해" 묶음이 같은 값을 단계별 재료 진행도까지 붙여서 보여준다.
        }

        /// <summary>
        /// 왼쪽 위: 날짜와 지금 할 일. 상자 대신 부드러운 그늘과 글자 그림자로 읽히게 해 경치를 가리지 않는다.
        /// </summary>
        private void BuildGoalArea(Transform canvasTransform)
        {
            // 날짜는 표류목 팻말, 할 일은 그 아래 오른쪽으로 사라지는 띠에 적는다.
            var sign = UIBuilder.CreatePanel(canvasTransform, "DaySign", Vector2.zero, Vector2.zero,
                Vector2.zero, Vector2.zero, UIBuilder.WindowBackgroundColor);
            PlaceTopLeft(sign, 26f, 22f, 112f, 38f);
            var signImage = sign.GetComponent<Image>();
            signImage.raycastTarget = false;
            Sprite plank = UIBuilder.SkinSprite("ui_plank");
            if (plank != null)
            {
                signImage.sprite = plank;
                signImage.type = Image.Type.Sliced;
                signImage.pixelsPerUnitMultiplier = 2f;
                signImage.color = Color.white;
            }
            UIBuilder.AddDriftwoodFrame(sign, slim: true);

            dayLabel = UIBuilder.CreateText(sign, "DayLabel", "1일차", 21, BoneColor, TextAnchor.MiddleCenter);
            dayLabel.fontStyle = FontStyle.Bold;
            dayLabel.raycastTarget = false;
            dayLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            UIBuilder.AddHudShadow(dayLabel);
            dayLabel.rectTransform.anchorMin = Vector2.zero;
            dayLabel.rectTransform.anchorMax = Vector2.one;
            dayLabel.rectTransform.offsetMin = Vector2.zero;
            dayLabel.rectTransform.offsetMax = Vector2.zero;

            var strip = UIBuilder.CreateGradient(canvasTransform, "GoalStrip", UIBuilder.FadeTail,
                new Color(0.05f, 0.04f, 0.03f, 0.92f), Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            PlaceTopLeft(strip.rectTransform, 26f, 70f, 620f, 48f);

            var mark = UIBuilder.CreatePanel(canvasTransform, "GoalMark", Vector2.zero, Vector2.zero,
                Vector2.zero, Vector2.zero, new Color(1f, 0.82f, 0.38f, 1f));
            PlaceTopLeft(mark, 26f, 70f, 3f, 48f);
            mark.GetComponent<Image>().raycastTarget = false;

            // 금색은 "지금 할 일"에만 쓰는 기존 색이다. 길면 두 줄까지 접힌다.
            objectiveLabel = UIBuilder.CreateText(canvasTransform, "ObjectiveLabel", "", 17, new Color(1f, 0.9f, 0.4f, 1f), TextAnchor.MiddleLeft);
            objectiveLabel.raycastTarget = false;
            UIBuilder.AddHudShadow(objectiveLabel);
            PlaceTopLeft(objectiveLabel.rectTransform, 40f, 70f, 340f, 48f);

            goalStrip = strip.gameObject;
            goalMark = mark.gameObject;
            goalStrip.SetActive(false);
            goalMark.SetActive(false);
        }

        /// <summary>화면 왼쪽 위 기준으로 자리를 잡는다.</summary>
        private static void PlaceTopLeft(RectTransform rt, float left, float top, float width, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(left, -top);
            rt.sizeDelta = new Vector2(width, height);
        }

        /// <summary>
        /// 왼쪽 아래: 둥근 게이지와 상태 이상. 내용 높이에 맞춰 위로 자라므로 줄이 나타나도 체력 자리가 그대로다.
        /// </summary>
        private RectTransform BuildVitalsArea(Transform canvasTransform)
        {
            var go = new GameObject("SurvivalHudPanel", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            go.transform.SetParent(canvasTransform, false);
            var panel = go.GetComponent<RectTransform>();
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.zero;
            panel.pivot = Vector2.zero;
            panel.anchoredPosition = new Vector2(26f, 24f);
            panel.sizeDelta = new Vector2(520f, 0f);

            var vlg = go.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 24f; // 게이지 위에 뜨는 경고 문구 자리
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            vlg.childAlignment = TextAnchor.LowerLeft;

            go.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            return panel;
        }

        /// <summary>
        /// 둥근 게이지 하나를 만든다: 밧줄 테를 두른 숯빛 원판 + 5칸 고리 + 가운데 그림과 숫자.
        /// 바탕이 원판 자체라 밝은 모래나 하늘 위에서도 따로 그늘을 깔지 않고 읽힌다.
        /// </summary>
        private static StatBar CreateGauge(Transform parent, string label, Color color, string iconSpriteName,
            float size, bool alwaysLabel = false)
        {
            var bar = new StatBar { alwaysLabel = alwaysLabel };

            var rootGo = new GameObject($"Gauge_{label}", typeof(RectTransform), typeof(LayoutElement));
            rootGo.transform.SetParent(parent, false);
            bar.row = rootGo;
            var layout = rootGo.GetComponent<LayoutElement>();
            layout.minWidth = layout.preferredWidth = size;
            layout.minHeight = layout.preferredHeight = size;

            bar.glow = CreateGaugeLayer(rootGo.transform, "Glow", UIBuilder.SoftGlow, new Color(1f, 0.12f, 0.06f, 0f), size * 0.24f);

            var bodyGo = new GameObject("Body", typeof(RectTransform));
            bodyGo.transform.SetParent(rootGo.transform, false);
            bar.body = bodyGo.GetComponent<RectTransform>();
            bar.body.anchorMin = Vector2.zero;
            bar.body.anchorMax = Vector2.one;
            bar.body.offsetMin = Vector2.zero;
            bar.body.offsetMax = Vector2.zero;

            Sprite ring = UIBuilder.SkinSprite("hud_ring");
            CreateGaugeLayer(bar.body, "Disc", UIBuilder.SkinSprite("hud_disc"), Color.white, 0f);
            CreateGaugeLayer(bar.body, "Track", ring, new Color(0.29f, 0.25f, 0.20f, 1f), 0f);
            // 뒤에서부터: 먹으면 찰 만큼 → 방금 잃은 만큼 → 실제 값.
            bar.preview = CreateRingLayer(bar.body, "Preview", ring, new Color(color.r, color.g, color.b, 0f));
            bar.ghost = CreateRingLayer(bar.body, "Ghost", ring, new Color(1f, 0.93f, 0.80f, 0.45f));
            bar.fill = CreateRingLayer(bar.body, "Fill", ring, color);

            float iconSize = size * 0.32f;
            bar.icon = CreateGaugeLayer(bar.body, "Icon", Resources.Load<Sprite>($"Sprites/{iconSpriteName}"), BoneColor, 0f);
            bar.icon.preserveAspect = true;
            PlaceCentered(bar.icon.rectTransform, size * 0.12f, iconSize, iconSize);

            bar.value = UIBuilder.CreateText(bar.body, "Value", "100", Mathf.RoundToInt(size * 0.21f), Color.white, TextAnchor.MiddleCenter);
            bar.value.fontStyle = FontStyle.Bold;
            bar.value.raycastTarget = false;
            bar.value.horizontalOverflow = HorizontalWrapMode.Overflow;
            PlaceCentered(bar.value.rectTransform, size * -0.17f, size * 0.6f, size * 0.26f);

            var plate = UIBuilder.CreateHudPlate(rootGo.transform, "LabelPlate");
            bar.labelPlate = plate.gameObject;
            bar.label = UIBuilder.CreateText(plate, "Label", label, 15, BoneColor, TextAnchor.MiddleCenter);
            bar.label.fontStyle = FontStyle.Bold;
            bar.label.raycastTarget = false;
            bar.label.horizontalOverflow = HorizontalWrapMode.Overflow;
            bar.label.rectTransform.anchorMin = Vector2.zero;
            bar.label.rectTransform.anchorMax = Vector2.one;
            bar.label.rectTransform.offsetMin = Vector2.zero;
            bar.label.rectTransform.offsetMax = Vector2.zero;
            PlaceCentered(plate, size * 0.5f + 13f, bar.label.preferredWidth + 14f, 21f);
            bar.labelPlate.SetActive(alwaysLabel);

            return bar;
        }

        /// <summary>게이지를 꽉 채우는 그림 한 겹. grow만큼 바깥으로 넓힌다.</summary>
        private static Image CreateGaugeLayer(Transform parent, string name, Sprite sprite, Color color, float grow)
        {
            var image = UIBuilder.CreatePanel(parent, name, Vector2.zero, Vector2.one,
                new Vector2(-grow, -grow), new Vector2(grow, grow), color).GetComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            image.enabled = sprite != null; // 그림이 없으면 네모난 판으로 덮는 대신 숨긴다(숫자는 남는다)
            return image;
        }

        /// <summary>12시에서 시계 방향으로 차오르는 고리 한 겹.</summary>
        private static Image CreateRingLayer(Transform parent, string name, Sprite sprite, Color color)
        {
            var image = CreateGaugeLayer(parent, name, sprite, color, 0f);
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Radial360;
            image.fillOrigin = (int)Image.Origin360.Top;
            image.fillClockwise = true;
            image.fillAmount = 0f;
            return image;
        }

        /// <summary>부모 가운데를 기준으로 y만큼 옮겨 고정 크기로 놓는다.</summary>
        private static void PlaceCentered(RectTransform rt, float y, float width, float height)
        {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(width, height);
        }

        /// <summary>비율(0~1)을 고리의 채움 각도로 바꾼다. 칸 사이 빈틈은 건너뛰어 값이 틈에 숨지 않게 한다.</summary>
        private static float RingFill(float ratio)
        {
            float scaled = Mathf.Clamp01(ratio) * SegmentCount;
            int full = Mathf.FloorToInt(scaled);
            float part = scaled - full;
            float segment = 360f / SegmentCount;
            float degrees = full * segment;
            if (part > 0f)
                degrees += SegmentGapDegrees * 0.5f + part * (segment - SegmentGapDegrees);
            return degrees / 360f;
        }

        /// <summary>일사병은 이만큼 쌓였을 때부터, 산소는 이보다 줄었을 때부터 보인다.</summary>
        private const float SunstrokeShowRatio = 0.25f;
        private const float OxygenShowRatio = 0.99f;

        /// <summary>수치 줄을 켜고 끈다. 상태가 바뀐 프레임에만 레이아웃을 건드린다.</summary>
        private static void SetRowVisible(StatBar bar, bool visible)
        {
            if (bar.row.activeSelf != visible)
                bar.row.SetActive(visible);
        }

        /// <summary>
        /// 게이지 하나를 갱신한다. 실제 값은 즉시 반영하고, **잃은 양(고스트)만 천천히 따라온다** —
        /// 그 시차가 "지금 깎였다"를 눈에 보이게 만든다. 회복은 시차 없이 바로 채운다.
        /// previewGain은 고른 음식을 먹으면 더 찰 비율이다.
        /// </summary>
        private static void UpdateStatBar(StatBar bar, float ratio, float rawValue, Color baseColor,
            bool isDanger, float previewGain = 0f)
        {
            if (bar == null)
                return;

            ratio = Mathf.Clamp01(ratio);

            if (ratio >= bar.ghostRatio)
                bar.ghostRatio = ratio;
            else
                bar.ghostRatio = Mathf.MoveTowards(bar.ghostRatio, ratio,
                    GhostCatchUpPerSecond * Time.unscaledDeltaTime);

            if (bar.lastRatio >= 0f && Mathf.Abs(ratio - bar.lastRatio) > PopThreshold)
                bar.popTimer = PopSeconds;
            bar.lastRatio = ratio;

            if (bar.popTimer > 0f)
            {
                bar.popTimer = Mathf.Max(0f, bar.popTimer - Time.unscaledDeltaTime);
                float scale = 1f + 0.12f * Mathf.Sin(Mathf.PI * bar.popTimer / PopSeconds);
                bar.body.localScale = new Vector3(scale, scale, 1f);
            }

            bar.fill.fillAmount = RingFill(ratio);
            bar.fill.color = ResolvePulseColor(baseColor, isDanger);
            bar.ghost.fillAmount = RingFill(bar.ghostRatio);

            Color previewColor = baseColor;
            previewColor.a = previewGain > 0f ? 0.35f + 0.25f * Mathf.PingPong(Time.unscaledTime * 1.6f, 1f) : 0f;
            bar.preview.fillAmount = previewGain > 0f ? RingFill(ratio + previewGain) : 0f;
            bar.preview.color = previewColor;

            // 위험은 색만으로 알리지 않는다: 뒤의 번짐과 게이지 위 문구가 함께 나타난다.
            Color glowColor = bar.glow.color;
            glowColor.a = isDanger ? 0.25f + 0.35f * Mathf.PingPong(Time.unscaledTime * 2.5f, 1f) : 0f;
            bar.glow.color = glowColor;
            bar.icon.color = isDanger ? UITheme.DangerText : BoneColor;

            bool showLabel = isDanger || bar.alwaysLabel;
            if (bar.labelPlate.activeSelf != showLabel)
                bar.labelPlate.SetActive(showLabel);
            bar.label.color = isDanger ? UITheme.DangerText : BoneColor;

            // 숫자는 정수가 실제로 바뀐 프레임에만 새로 만든다(매 프레임 문자열 할당 방지).
            int shown = Mathf.RoundToInt(rawValue);
            if (shown != bar.lastShownValue)
            {
                bar.lastShownValue = shown;
                bar.value.text = shown.ToString();
            }
            bar.value.color = isDanger ? UITheme.DangerText : Color.white;
        }

        /// <summary>
        /// 기력은 자주 바닥나는 값이라 붉은 위험 표시를 쓰지 않는다. 가득 차 있으면 옅게 물러나고,
        /// 숨이 차서 못 달리는 동안에는 문구와 함께 천천히 흐려졌다 돌아온다.
        /// </summary>
        private void UpdateStaminaGauge()
        {
            staminaBar.alwaysLabel = staminaExhausted;
            UpdateStatBar(staminaBar, staminaRatio, staminaRatio * 100f, StaminaColor, false);

            if (staminaExhausted)
                staminaGroup.alpha = 0.55f + 0.45f * Mathf.PingPong(Time.unscaledTime * 1.5f, 1f);
            else
                staminaGroup.alpha = Mathf.MoveTowards(staminaGroup.alpha, staminaRatio >= 0.995f ? 0.45f : 1f,
                    Time.unscaledDeltaTime * 3f);
        }

        /// <summary>
        /// 막대의 색을 위험 여부에 따라 갱신한다. 위험하지 않으면 평소 색으로, 위험하면 평소 색과
        /// 경고색(WarningColor) 사이를 Mathf.PingPong으로 오가며 깜빡이는 색으로 바꾼다.
        /// 개선(B4-12, ArtDirection.md 4.1): safeAlpha 매개변수를 추가했다. Tier 3(일사병/산소)처럼
        /// "안전할 때는 흐리게" 표시해야 하는 막대는 safeAlpha를 0.4로 넘긴다 - 기본값 1f는 기존
        /// Tier 1/2 호출부(체력/허기/갈증)의 동작을 그대로 유지한다. 위험 상태 진입 시(isDanger=true)는
        /// Tier와 무관하게 항상 알파 1.0으로 펄스한다 - 안전 구간의 흐림과 위험 경고가 같은 임계값에서
        /// 전환되므로(Update() 참고), 흐림 때문에 위험 신호를 놓치는 프레임이 생기지 않는다.
        /// </summary>
        /// (막대가 칸 5개로 쪼개지면서 Image 하나에 직접 칠하던 것을 **색을 돌려주는** 형태로 바꿨다.
        ///  한 값으로 칸 5개를 같이 칠해야 하기 때문이다. 계산식은 한 글자도 바뀌지 않았다.)
        private static Color ResolvePulseColor(Color baseColor, bool isDanger, float safeAlpha = 1f)
        {
            if (!isDanger)
            {
                Color dimmed = baseColor;
                dimmed.a = safeAlpha;
                return dimmed;
            }

            float pulse = Mathf.PingPong(Time.unscaledTime * 2.5f, 1f);
            Color pulsedColor = Color.Lerp(baseColor, WarningColor, pulse);
            pulsedColor.a = 1f;
            return pulsedColor;
        }

        /// <summary>
        /// 상태 이상 하나를 나타내는 작은 아이콘을 만들되, 기본적으로는 비활성화(숨김) 상태로 둔다.
        /// 퀄리티 개선: 예전엔 색 배경 + 첫 글자(중/출/골) 조합이라 작은 크기에서 글자가 뭉개져 잘
        /// 안 읽혔다. 해골/핏방울/뼈 글리프로 바꿔 글자 없이도 상태를 구분할 수 있게 했다.
        /// </summary>
        private GameObject CreateStatusIcon(Transform parent, string label, Color color, string iconSpriteName)
        {
            // 초록과 빨강 그림이 모래나 풀 위에서 묻히지 않게 짙은 칸에 담는다.
            var plate = UIBuilder.CreateHudPlate(parent, $"Status_{label}");
            var plateLayout = plate.gameObject.AddComponent<LayoutElement>();
            plateLayout.minWidth = plateLayout.preferredWidth = 32f;
            plateLayout.minHeight = plateLayout.preferredHeight = 32f;

            var icon = UIBuilder.CreateIcon(plate, "Icon", 24f, color, "");
            PlaceCentered(icon, 0f, 24f, 24f);
            var iconSprite = Resources.Load<Sprite>($"Sprites/{iconSpriteName}");
            var image = icon.GetComponent<Image>();
            if (iconSprite != null && image != null)
            {
                // 알파가 있는 글리프라 배경은 자연히 투명해지고, color는 그대로 카테고리 색으로 유지해
                // 해골(중독)/핏방울(출혈)/뼈(골절)가 각자 지정된 색으로 그려지게 한다.
                image.sprite = iconSprite;
                image.type = Image.Type.Simple;
                image.preserveAspect = true;
            }
            plate.gameObject.SetActive(false);
            return plate.gameObject;
        }

        /// <summary>
        /// 매 프레임 생존 수치/상태 이상/진행도를 최신 값으로 갱신한다.
        /// </summary>
        private float referenceRetryTimer;

        private void Update()
        {
            // 참조를 Start에서 한 번만 찾고 끝내면, 그 순간 대상이 아직 없거나 비활성이면
            // **HUD가 영원히 굳는다**(값은 멀쩡한데 화면만 안 움직인다 - 이 프로젝트에서 가장
            // 알아채기 어려운 고장 유형이다). 못 찾았을 때만 1초에 한 번 다시 찾는다.
            // 정상 경로에서는 null 검사 한 번이라 비용이 없다.
            if (survivalStats == null || survivalClock == null)
            {
                referenceRetryTimer -= Time.unscaledDeltaTime;
                if (referenceRetryTimer <= 0f)
                {
                    referenceRetryTimer = 1f;
                    if (survivalStats == null) survivalStats = FindAnyObjectByType<SurvivalStats>();
                    if (survivalClock == null) survivalClock = FindAnyObjectByType<SurvivalClock>();
                }
            }

            if (survivalClock != null)
            {
                int day = survivalClock.ElapsedDays + 1;
                // 정수값이 실제로 바뀐 프레임에만 새 문자열을 만들어 대입한다 (그 외 프레임은 이전 프레임과
                // 화면에 보이는 결과가 완전히 동일하므로 매번 다시 만들 필요가 없다).
                if (day != lastDisplayedDay)
                {
                    dayLabel.text = $"{day}일차";
                    lastDisplayedDay = day;
                }
            }

            if (survivalStats != null)
            {
                float healthRatio = survivalStats.maxHealth > 0f
                    ? Mathf.Clamp01(survivalStats.health / survivalStats.maxHealth)
                    : 0f;
                // 개선(B2-9): 허기/갈증/일사병/산소의 최대치 100을 UI가 직접 알고 나누던 것을,
                // SurvivalStats가 단일 소스로 노출한 MaxStatValue 참조로 바꿨다(값은 100f로 동일).
                // health/maxHealth는 원래도 survivalStats.maxHealth를 실제로 읽고 있어 대상이 아니다.
                float hungerRatio = Mathf.Clamp01(survivalStats.hunger / SurvivalStats.MaxStatValue);
                float thirstRatio = Mathf.Clamp01(survivalStats.thirst / SurvivalStats.MaxStatValue);
                float sunstrokeRatio = Mathf.Clamp01(survivalStats.sunstroke / SurvivalStats.MaxStatValue);
                float oxygenRatio = Mathf.Clamp01(survivalStats.oxygen / SurvivalStats.MaxStatValue);

                // (막대 갱신은 아래 UpdateStatBar가 값·색·숫자를 한 번에 처리한다.)

                // 위험 수준(체력/허기/갈증/산소는 낮을 때, 일사병은 반대로 높을 때)일 때 막대 색을
                // 평소 색과 경고색 사이로 깜빡이게 해 raw 숫자를 보지 않아도 한눈에 위험을 알 수 있게 한다.
                // 개선(#10): 위험 임계값(0.25f/0.2f/0.8f)을 UI에 하드코딩해두면 SurvivalStats의 밸런스가
                // 바뀌어도 조용히 어긋날 수 있었다. SurvivalStats가 단일 소스로 노출한 public const를
                // 그대로 참조해, 게임 규칙 값 자체는 항상 시스템 쪽에서만 정의되게 했다(값은 기존과 동일).
                // 개선(B4-12, ArtDirection.md 4.1): Tier 3(일사병/산소)는 danger 판정과 같은 프레임에
                // safeAlpha(0.4)→1.0 전환이 함께 일어나도록 동일한 bool을 그대로 재사용한다(아래 참고).
                bool healthDanger = healthRatio < SurvivalStats.LowHealthRatio;
                bool hungerDanger = hungerRatio < SurvivalStats.LowHungerRatio;
                bool thirstDanger = thirstRatio < SurvivalStats.LowThirstRatio;
                bool sunstrokeDanger = sunstrokeRatio > SurvivalStats.HighSunstrokeRatio;
                bool oxygenDanger = oxygenRatio < SurvivalStats.LowOxygenRatio;

                float previewHunger = 0f, previewThirst = 0f;
                if (previewItem != null && consumption != null)
                    consumption.PreviewRestore(previewItem, out previewHunger, out previewThirst);

                UpdateStatBar(healthBar, healthRatio, survivalStats.health, healthBaseColor, healthDanger);
                UpdateStatBar(hungerBar, hungerRatio, survivalStats.hunger, hungerBaseColor, hungerDanger, previewHunger / SurvivalStats.MaxStatValue);
                UpdateStatBar(thirstBar, thirstRatio, survivalStats.thirst, thirstBaseColor, thirstDanger, previewThirst / SurvivalStats.MaxStatValue);
                // Tier 3: 의미가 생긴 동안만 줄을 보인다. 위험 판정이면 기준과 무관하게 반드시 보인다.
                UpdateStatBar(sunstrokeBar, sunstrokeRatio, survivalStats.sunstroke, sunstrokeBaseColor, sunstrokeDanger);
                UpdateStatBar(oxygenBar, oxygenRatio, survivalStats.oxygen, oxygenBaseColor, oxygenDanger);
                bool hasStamina = staminaRatio >= 0f;
                SetRowVisible(staminaBar, hasStamina);
                if (hasStamina)
                    UpdateStaminaGauge();
                SetRowVisible(sunstrokeBar, sunstrokeRatio >= SunstrokeShowRatio || sunstrokeDanger);
                SetRowVisible(oxygenBar, oxygenRatio < OxygenShowRatio || oxygenDanger);

                poisonIcon.SetActive(survivalStats.isPoisoned);
                bleedingIcon.SetActive(survivalStats.isBleeding);
                brokenBoneIcon.SetActive(survivalStats.hasBrokenBone);
            }

            // [배치 24] 배/경비행기 진행도 갱신 블록은 제거됐다(라벨 자체가 퀘스트 창으로 옮겨졌다).
            // raftStructure / aircraftRepair 참조는 그대로 남긴다 - 목표 1줄 판정(ProgressionTracker
            // 폴백)이 여전히 두 시스템을 읽는다.

            UpdateInventoryCapacityChip();
            UpdateObjectiveFallback();
        }

        /// <summary>
        /// 가방 칩을 갱신한다. 평소에는 아예 보이지 않고, 다음 두 경우에만 나타난다:
        /// · 칸이 CapacityWarnRatio(80%) 이상 찼다 → "가방 24/30"(금색), 꽉 차면 Danger Red.
        /// · 방금 용량 때문에 채집이 거부됐다 → 몇 초 동안 무엇이 거부됐는지를 그 자리에 표시.
        /// 창(Tab)을 열어야만 알 수 있으면 채집하다 가득 찬 것을 모른 채 계속 줍게 되므로 HUD에도 둔다.
        /// </summary>
        private void UpdateInventoryCapacityChip()
        {
            if (inventoryChip == null || playerInventory == null)
                return;

            capacityRefreshTimer -= Time.unscaledDeltaTime;
            if (capacityRefreshTimer > 0f)
                return;
            capacityRefreshTimer = CapacityRefreshInterval;

            int used = playerInventory.UsedSlots;
            int capacity = playerInventory.SlotCapacity;
            bool isFull = used >= capacity;
            bool isNearFull = capacity > 0 && (float)used / capacity >= CapacityWarnRatio;
            bool showReject = Time.unscaledTime <= rejectMessageUntil && !string.IsNullOrEmpty(rejectedItemName);

            bool show = showReject || isNearFull;
            if (inventoryChipPlate.activeSelf != show)
                inventoryChipPlate.SetActive(show);

            if (!show)
                return;

            string text = showReject
                ? $"가방 가득 참 · {rejectedItemName} 못 챙김"
                : $"가방 {used}/{capacity}";
            Color color = (showReject || isFull) ? CapacityFullColor : CapacityWarnColor;

            if (text != lastDisplayedCapacityText)
            {
                inventoryChip.text = text;
                lastDisplayedCapacityText = text;
            }

            if (color != lastDisplayedCapacityColor)
            {
                inventoryChip.color = color;
                lastDisplayedCapacityColor = color;
            }
        }

        /// <summary>
        /// 진행 단계 판정 API가 아직 없는 동안만 도는 최소 폴백. SetObjective가 한 번이라도 불렸으면
        /// 즉시 아무 일도 하지 않는다. Time.timeScale이 0인 화면(타이틀/설정/게임오버/엔딩) 위에서도
        /// 타이머가 멈추지 않도록 unscaledDeltaTime을 쓴다(Design_Ending.md 1장 제약 A).
        /// </summary>
        private void UpdateObjectiveFallback()
        {
            if (objectiveInjected || objectiveLabel == null)
                return;

            objectiveRefreshTimer -= Time.unscaledDeltaTime;
            if (objectiveRefreshTimer > 0f)
                return;

            objectiveRefreshTimer = ObjectiveRefreshInterval;
            ApplyObjectiveText(ResolveFallbackObjective());
        }

        /// <summary>
        /// 지금 이 코드베이스에 실제로 존재하는 public 시그니처(RaftStructure.BaseTileCount,
        /// AircraftRepairSystem.GetOverallProgress, PlayerInventory.items, SurvivalStats)만으로 만든
        /// 아주 단순한 단계 판정이다. Design_Progression.md 3장의 정식 진입 신호(도면 습득/금속조각
        /// 최초 획득 등)는 여기서 알 수 없으므로 근사치이며, 정식 판정 API가 들어오면
        /// SetObjective 주입이 이 폴백을 통째로 대체한다.
        /// </summary>
        private string ResolveFallbackObjective()
        {
            // [배치 24] 이제 "할 일" 판정의 정식 소유자는 QuestSystem이다(Systems/QuestSystem.cs).
            // 퀘스트 창(J)에 뜨는 목록 중 아직 완료되지 않은 첫 항목이 곧 HUD 한 줄이므로, 창과 HUD가
            // 서로 다른 말을 하는 상황이 구조적으로 생기지 않는다.
            // QuestSystem도 런타임 생성이라 실행 순서가 보장되지 않는다 → 아직 없으면 기존
            // ProgressionTracker 판정으로 떨어진다(첫 프레임 한두 번뿐이고, 문구 규격은 같다).
            var quests = MakeGame.Systems.QuestSystem.Instance;
            if (quests != null && !string.IsNullOrEmpty(quests.CurrentObjective))
                return quests.CurrentObjective;

            // [B6 디렉터] 이 메서드는 원래 판정 API가 없던 동안 쓰는 임시 폴백이었다. 이제
            // ProgressionTracker(systems-engineer-B, WorldMapManager.cs)가 들어왔으므로 그쪽으로 위임한다.
            //
            // 옛 임시 폴백에 실제 버그가 있었다: 배 단계 카운터의 초기값(1)을 "이미 1단계를 지었다"로
            // 읽어 게임 시작 0초에 곧바로 "탈출 준비" 목표가 떴다. 새 뗏목 계약에는 그런 함정이 없다 -
            // ProgressionTracker.Evaluate는 RaftStructure.Exists(= 바닥판 1칸 이상)를 보므로,
            // 아무것도 안 지은 상태는 명확히 false다.
            //
            // 뗏목 참조는 매번 다시 확인한다: 씬 리로드마다 새 인스턴스가 되므로 Start에서 잡아 둔
            // 참조가 죽어 있을 수 있다(전역 검색이 아니라 static 프로퍼티 읽기라 비용이 없다).
            // 뗏목이 여러 대가 되면서 "가장 완성된 것"이 바뀔 수 있다. null일 때만 잡아 두면
            // 나중에 더 좋은 뗏목을 지어도 진행도가 첫 뗏목에 묶인다(뗏목 다중화, 0.2.63).
            raftStructure = RaftStructure.Active;

            // 인자는 전부 null 허용이다. islandTravel 참조는 이 UI가 들고 있지 않아 null을 넘기는데,
            // 그러면 "시작 섬을 떠났다" 신호만 빠지고 손도끼 보유 신호로 3단계 판정이 유지된다.
            return ProgressionTracker.GetObjectiveText(
                playerInventory, survivalStats, raftStructure, aircraftRepair, null);
        }

        /// <summary>
        /// 목표 문구가 실제로 바뀐 경우에만 .text에 대입한다(#7과 동일한 GC 절약 패턴).
        /// [배치 24] 문구 끝에 퀘스트 창 단축키 힌트를 붙인다. 나머지 할 일이 전부 그 창에 있다는 것을
        /// 알려주는 유일한 경로이므로, 목표가 비어 있을 때(주입으로 일부러 지운 경우)는 붙이지 않는다 -
        /// 아무 문구도 없는 자리에 키 힌트만 떠 있으면 무엇에 대한 키인지 알 수 없다.
        /// 비교는 힌트를 붙이기 **전의** 원본으로 한다(힌트는 키가 고정이라 항상 같은 꼬리표다).
        /// </summary>
        private void ApplyObjectiveText(string objective)
        {
            if (objectiveLabel == null || objective == lastDisplayedObjective)
                return;

            lastDisplayedObjective = objective;
            bool hasObjective = !string.IsNullOrEmpty(objective);
            goalStrip.SetActive(hasObjective);
            goalMark.SetActive(hasObjective);
            objectiveLabel.text = string.IsNullOrEmpty(objective)
                ? ""
                : $"{objective}  [{ResolveQuestWindowKey()}]";
        }

        /// <summary>
        /// 퀘스트 창 단축키를 실제 소유자에게서 읽는다. 키를 여기 박아두면 QuestUI 쪽에서 바뀌었을 때
        /// HUD 힌트만 조용히 거짓말을 하게 된다(MinimapUI가 Esc 키를 SettingsMenuController에서
        /// 읽어오는 것과 같은 이유). 아직 QuestUI가 만들어지기 전이면 코드 기본값 J를 쓴다.
        /// </summary>
        private static KeyCode ResolveQuestWindowKey()
        {
            return QuestUI.Instance != null ? QuestUI.Instance.toggleKey : KeyCode.J;
        }
    }
}
