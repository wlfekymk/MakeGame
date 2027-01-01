using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using MakeGame.Data;
using MakeGame.Player;
using MakeGame.Systems;

namespace MakeGame.UI
{
    /// <summary>
    /// 보관 상자 창. 왼쪽에 상자 칸, 오른쪽에 플레이어 소지품 칸을 나란히 놓고 좌/우클릭으로 물건을
    /// 주고받는다. 상단에 등급 이름과 사용 칸 수, 하단에 업그레이드 버튼과 재료표가 붙는다.
    ///
    /// **여는 경로는 하나뿐이다.** 전용 토글 키를 만들지 않고 <see cref="InteractionController"/>의
    /// 기존 상호작용 키(기본 E)에 얹었다 - 상자를 조준하고 E를 누르면 열리고, 열려 있는 동안 E를 다시
    /// 누르면 닫힌다(InteractionController.Update 맨 앞의 CloseIfOpen 분기). 새 키를 만들면
    /// Tab/V/J/M/B/Esc가 이미 차 있는 키 표에 하나를 더 얹는 것이고, 상자는 조준했을 때만 의미가
    /// 있는 창이라 전역 토글 키를 줄 이유가 없다.
    ///
    /// **200칸 문제(이 창의 핵심).** 특대 상자는 200칸이고, 칸 뷰 하나가 GameObject 6개(배경/색 띠/
    /// 아이콘/글자/내구도 막대/개수)라 전부 만들면 1200개가 넘는다. 등급을 올릴 때마다 그걸 새로
    /// 만들면 프레임이 그대로 튄다. 그래서 격자를 GridLayoutGroup으로 깔지 않고 **화면에 실제로
    /// 보이는 줄 + 여유 2줄만큼만 칸 뷰를 만들어 스크롤에 따라 재사용(가상화)** 한다
    /// (<see cref="VirtualSlotGrid"/>). 만들어지는 칸 뷰는 상자 쪽 최대 48개로 고정이고,
    /// 50 → 100 → 150 → 200 어느 등급으로 올라가도 **칸 뷰는 단 하나도 새로 만들지 않는다**
    /// (콘텐츠 높이만 바뀐다).
    ///
    /// 이 프로젝트의 창 규칙을 그대로 따른다:
    /// · 프리팹 없이 100% 코드 생성. 창 껍데기(제목줄·닫기·여백)는 <see cref="UIBuilder.CreateSkinnedWindow"/>
    ///   하나로 받고, 이 파일은 **본문 안쪽만** 배치한다(창마다 다른 제목줄 높이를 없앤 이유).
    /// · <see cref="Time.timeScale"/>을 건드리지 않는다. 인벤토리·제작·퀘스트와 같은 "플레이 중 창"이고,
    ///   timeScale 0은 타이틀/설정/엔딩/사망 화면만 쓴다. 그래도 이 파일의 모든 타이머는 unscaled로 센다.
    /// · <see cref="Cursor"/>를 직접 만지지 않는다. 커서 잠금은 <see cref="CursorLockController"/>가 단독으로
    ///   결정하고, 그 판정 기준은 "활성 상태인 <see cref="UIDragHandle"/>이 있는가"다. 그래서 제목 표시줄에
    ///   드래그 손잡이를 붙이고 닫을 때 창 루트를 SetActive(false) 하는 것만으로 커서가 알아서 풀리고 잠긴다.
    /// · 씬에 인스턴스가 없다. RuntimeInitializeOnLoadMethod로 스스로 생성되므로 **코드 기본값이 유일한 진실**이다.
    /// </summary>
    public class ChestUI : MonoBehaviour
    {
        /// <summary>이 씬의 보관 상자 창(씬 리로드마다 새 인스턴스로 교체된다).</summary>
        public static ChestUI Instance { get; private set; }

        // ── 치수 (인벤토리 창과 같은 칸 크기·간격을 쓴다) ──────────────────────────
        private const int Columns = 6;
        private const float SlotSize = UITheme.ItemSlotSize;
        private const float SlotSpacing = 6f;

        /// <summary>한 줄이 차지하는 세로 길이(칸 + 간격). 가상화 계산의 기준 단위다.</summary>
        private const float RowStride = SlotSize + SlotSpacing;

        /// <summary>격자 한 쪽의 가로 폭(6열).</summary>
        private const float PanelWidth = Columns * SlotSize + (Columns - 1) * SlotSpacing;

        /// <summary>한 화면에 보이는 줄 수. 6줄 = 36칸이 항상 보이고 나머지는 스크롤한다.</summary>
        private const int VisibleRows = 6;

        /// <summary>스크롤 도중 위아래로 반쯤 걸치는 줄을 덮기 위한 여유 줄 수.</summary>
        private const int SpareRows = 2;

        private const float ViewportHeight = VisibleRows * SlotSize + (VisibleRows - 1) * SlotSpacing;

        /// <summary>두 격자 사이 간격. 창마다 제각각이던 값을 공용 규칙(UITheme)으로 맞췄다.</summary>
        private const float PanelGap = UITheme.PaneGap;

        private const float CaptionHeight = 18f;
        private const float UpgradeRowHeight = 30f;
        private const float MessageHeight = 18f;
        private const float HintHeight = 16f;
        private const float UpgradeButtonWidth = 150f;

        /// <summary>본문 안쪽 가로 폭. 창 전체 폭은 골격이 좌우 여백을 더해 정한다.</summary>
        private const float BodyWidth = PanelWidth * 2f + PanelGap;

        // 세로 배치: 기준점이 창 위가 아니라 **본문 왼쪽 위(0,0)**다 - 제목줄·구분선·윗여백은
        // 골격(UITheme.ChromeTop)이 이미 빼 두었으므로 여기서 다시 더하지 않는다.
        private const float CaptionTop = 0f;
        private const float GridTop = CaptionTop + CaptionHeight + 4f;
        private const float UpgradeTop = GridTop + ViewportHeight + 10f;
        private const float MessageTop = UpgradeTop + UpgradeRowHeight + 4f;
        private const float HintTop = MessageTop + MessageHeight + 4f;
        private const float BodyHeight = HintTop + HintHeight;

        /// <summary>기본 자리 계산에만 쓰는 창 전체 높이(본문 + 골격이 더하는 위아래 여백).</summary>
        private const float WindowHeight = BodyHeight + UITheme.ChromeTop + UITheme.ChromeBottom;

        /// <summary>
        /// 플레이어 소지품 쪽 저주파 갱신 주기(초). 인벤토리 창과 같은 이유다 - 내구도(remainingUses)가
        /// 1씩 줄어드는 평범한 사용에는 InventoryChanged가 발행되지 않아 이벤트만으로는 막대가 굳는다.
        /// **상자 쪽은 이 폴링을 타지 않는다.** 상자 안의 물건은 스스로 닳지 않으므로 StorageChest.Changed
        /// 하나면 충분하고, 200칸짜리 스택 목록을 0.2초마다 다시 만들 이유가 없다.
        /// </summary>
        private const float RefreshInterval = 0.2f;

        /// <summary>실패 사유/안내 문구를 띄워 두는 시간(초).</summary>
        private const float MessageDuration = 4f;

        /// <summary>플레이어가 이만큼 멀어지면 창이 저절로 닫힌다(상호작용 거리에 더하는 여유, m).</summary>
        private const float AutoCloseSlack = 2.5f;

        // 색: ArtDirection.md 팔레트 안에서만 쓴다(새 색을 만들지 않는다).
        private static readonly Color SunstrokeGold = new Color(0.902f, 0.749f, 0.2f, 1f);  // #E6BF33

        // 재료표 rich text에 쓰는 색 문자열(Text.supportRichText). 부족한 재료는 UITheme.DangerText와 같은 색이다.
        private const string HexOk = "CCCCCC";
        private const string HexShort = "FF9E94";

        /// <summary>
        /// 창 위치를 세션 동안 기억한다. static인 이유는 인벤토리 창과 같다 - 이 컴포넌트는 씬 로드마다
        /// 통째로 새로 생성되므로 인스턴스 필드에 두면 씬을 다시 불러올 때마다 처음 자리로 돌아간다.
        /// </summary>
        private static bool hasSavedWindowPosition;
        private static Vector2 savedWindowPosition;

        // ── 대상 ────────────────────────────────────────────────────────────────
        private StorageChest chest;
        private bool chestSubscribed;

        private PlayerInventory inventory;
        private bool inventorySubscribed;

        private InteractionController interaction;
        private KeyCode interactKey = KeyCode.E;

        // ── 화면 부품 ───────────────────────────────────────────────────────────
        private RectTransform canvasRect;
        private GameObject panelRoot;
        private RectTransform windowRt;
        private RectTransform body;
        private UIDragHandle dragHandle;
        private Text titleLabel;
        private Text statusLabel;
        private Text chestCaption;
        private Text playerCaption;
        private Button upgradeButton;
        private Text upgradeButtonLabel;
        private Text upgradeCostLabel;
        private Text messageLabel;
        private Text hintLabel;
        private ItemTooltipUI tooltip;

        private VirtualSlotGrid chestPanel;
        private VirtualSlotGrid playerPanel;

        private float refreshTimer;
        private float messageUntil = -1f;

        // 마지막으로 문자열을 다시 만들었을 때의 표시 조건. 실제로 바뀐 갱신에서만 다시 쓴다.
        private int lastHeaderUsed = -1;
        private int lastHeaderCapacity = -1;
        private string lastHeaderTier;
        private string lastCostText;
        private bool lastCanUpgrade;

        private readonly StringBuilder costBuilder = new StringBuilder(96);

        /// <summary>커서가 얹혀 있는 칸(툴팁·강조용). 어느 쪽 격자인지까지 함께 들고 있어야 한다.</summary>
        private VirtualSlotGrid hoverPanel;
        private int hoverIndex = -1;

        // 툴팁이 마지막으로 채워진 내용. 커서가 같은 칸에 머무는 동안 다시 만들지 않는다.
        private ItemData lastTooltipData;
        private int lastTooltipCount = -1;
        private int lastTooltipRemaining = int.MinValue;

        /// <summary>지금 창이 열려 있는지.</summary>
        public bool IsWindowOpen => panelRoot != null && panelRoot.activeSelf;

        /// <summary>지금 이 씬에서 보관 상자 창이 열려 있는지(다른 시스템이 입력을 양보할 때 쓴다).</summary>
        public static bool IsOpen => Instance != null && Instance.IsWindowOpen;

        // ────────────────────────────────────────────────────────────────────────
        // 부트스트랩 / 수명
        // ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 씬이 로드될 때마다 스스로 생성된다(QuestUI·CursorLockController와 같은 자기 완결 패턴).
        /// 씬 파일을 고칠 수 없으므로 이 방식이 아니면 이 창은 존재할 수 없다.
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                // 중복 생성 방지: 창이 두 개면 상자 하나에 두 창이 붙어 서로 다른 내용을 그린다.
                if (FindAnyObjectByType<ChestUI>() != null)
                    return;

                var go = new GameObject("ChestUI");
                go.AddComponent<ChestUI>();
            };
        }

        /// <summary>
        /// 인스턴스를 가져온다. 없으면(부트스트랩보다 먼저 상호작용이 일어난 경우) 그 자리에서 만든다.
        /// ItemTooltipUI.GetOrCreate와 같은 안전장치다.
        /// </summary>
        public static ChestUI GetOrCreate()
        {
            if (Instance != null)
                return Instance;

            var existing = FindAnyObjectByType<ChestUI>();
            if (existing != null)
                return existing;

            var go = new GameObject("ChestUI");
            return go.AddComponent<ChestUI>();
        }

        /// <summary>
        /// UI 계층을 만들고 닫힌 상태로 둔다. Start가 아니라 Awake인 이유: 같은 프레임에
        /// InteractionController가 OpenFor를 부를 수 있어(실행 순서는 보장되지 않는다) 그때 창이
        /// 이미 만들어져 있어야 한다.
        /// </summary>
        private void Awake()
        {
            Instance = this;

            BuildUI();
            SetOpen(false);
        }

        /// <summary>
        /// **static 이벤트 누수 방지.** 이 컴포넌트가 다시 활성화되는 경로(씬 리로드 사이의 재사용 등)
        /// 에서도 구독이 정확히 한 번만 살아 있게 OnEnable에서 다시 걸고 OnDisable에서 뗀다.
        /// 실제 구독 시점은 대부분 창을 여는 순간이지만, 여기 없으면 "비활성 → 활성" 왕복에서 죽은
        /// 구독이 남는다.
        /// </summary>
        private void OnEnable()
        {
            SubscribeChest();
            SubscribeInventory();
        }

        private void OnDisable()
        {
            UnsubscribeChest();
            UnsubscribeInventory();
        }

        private void OnDestroy()
        {
            UnsubscribeChest();
            UnsubscribeInventory();

            if (tooltip != null)
                tooltip.Hide();

            if (Instance == this)
                Instance = null;
        }

        // ────────────────────────────────────────────────────────────────────────
        // 열기 / 닫기 (InteractionController가 부르는 진입점)
        // ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 지정한 상자의 보관 창을 연다. 이미 다른 상자가 열려 있으면 대상만 갈아 끼운다
        /// (창을 닫았다 다시 여는 것보다 눈에 덜 튀고, 칸 뷰도 그대로 재사용된다).
        /// </summary>
        public static void OpenFor(StorageChest target)
        {
            if (target == null)
                return;

            GetOrCreate().Open(target);
        }

        /// <summary>
        /// 창이 열려 있으면 닫고 true를 반환한다. InteractionController가 상호작용 키를 소비할지
        /// 판단하는 데 쓴다 - true를 돌려받은 프레임에는 월드 상호작용을 하지 않는다.
        /// </summary>
        public static bool CloseIfOpen()
        {
            if (!IsOpen)
                return false;

            Instance.SetOpen(false);
            return true;
        }

        /// <summary>상자를 대상으로 잡고 창을 연다.</summary>
        public void Open(StorageChest target)
        {
            if (target == null)
                return;

            if (chest != target)
            {
                UnsubscribeChest();
                chest = target;
                SubscribeChest();

                // 대상이 바뀌면 이전 상자의 스크롤 위치·선택 잔상이 남지 않게 맨 위로 되돌린다.
                if (chestPanel != null)
                    chestPanel.ResetScroll();
            }

            EnsureInventory();
            EnsureInteraction();

            ClearMessage();
            SetOpen(true);
        }

        /// <summary>
        /// 창을 열거나 닫는다. **timeScale을 건드리지 않는다**(인벤토리·제작 창과 같은 정책).
        /// 커서도 직접 만지지 않는다 - 창 루트가 켜지면 그 안의 UIDragHandle이 활성 상태가 되고,
        /// CursorLockController가 그것을 보고 커서를 푼다. 닫으면 반대로 다시 잠긴다.
        /// </summary>
        public void SetOpen(bool open)
        {
            if (panelRoot == null)
                return;

            panelRoot.SetActive(open);

            if (!open)
            {
                hoverPanel = null;
                hoverIndex = -1;
                HideTooltip();
                return;
            }

            // 옮겨둔 자리를 복원하고, 해상도가 바뀌었을 경우를 대비해 화면 안으로 다시 맞춘다.
            windowRt.anchoredPosition = hasSavedWindowPosition ? savedWindowPosition : DefaultWindowPosition();
            if (dragHandle != null)
                dragHandle.ClampNow();

            refreshTimer = RefreshInterval;
            RefreshAll();
        }

        /// <summary>
        /// 처음 열 때의 기본 자리: 화면 한가운데(창이 1108px로 넓어 좌우 어느 쪽에도 붙일 수 없다).
        /// 피벗이 (0.5, 1)이라 y는 창의 위쪽 모서리다 - 높이의 절반만큼 올리면 세로 중앙에 온다.
        /// </summary>
        private static Vector2 DefaultWindowPosition()
        {
            return new Vector2(0f, WindowHeight * 0.5f);
        }

        // ────────────────────────────────────────────────────────────────────────
        // 구독
        // ────────────────────────────────────────────────────────────────────────

        /// <summary>상자 내용 변화 신호를 구독한다. 이미 걸려 있으면 아무 일도 하지 않는다(이중 구독 금지).</summary>
        private void SubscribeChest()
        {
            if (chest == null || chestSubscribed)
                return;

            chest.Changed += OnChestChanged;
            chestSubscribed = true;
        }

        private void UnsubscribeChest()
        {
            if (chest == null || !chestSubscribed)
            {
                chestSubscribed = false;
                return;
            }

            chest.Changed -= OnChestChanged;
            chestSubscribed = false;
        }

        private void SubscribeInventory()
        {
            if (inventory == null || inventorySubscribed)
                return;

            inventory.InventoryChanged += OnInventoryChanged;
            inventorySubscribed = true;
        }

        private void UnsubscribeInventory()
        {
            if (inventory == null || !inventorySubscribed)
            {
                inventorySubscribed = false;
                return;
            }

            inventory.InventoryChanged -= OnInventoryChanged;
            inventorySubscribed = false;
        }

        /// <summary>플레이어 인벤토리 참조를 확보하고 구독을 건다(창을 처음 열 때 한 번이면 충분하다).</summary>
        private void EnsureInventory()
        {
            if (inventory != null)
                return;

            inventory = FindAnyObjectByType<PlayerInventory>();
            SubscribeInventory();
        }

        /// <summary>상호작용 컨트롤러에서 실제 키와 플레이어 위치를 읽어 온다(키 문자열을 박아두지 않는다).</summary>
        private void EnsureInteraction()
        {
            if (interaction == null)
                interaction = FindAnyObjectByType<InteractionController>();

            if (interaction != null)
                interactKey = interaction.interactKey;
        }

        /// <summary>상자 내용/등급이 바뀐 순간 다시 그린다(매 프레임 폴링하지 않는 이유가 이것이다).</summary>
        private void OnChestChanged()
        {
            if (!IsWindowOpen)
                return;

            RefreshChestSide();
            UpdateUpgradeRow();
        }

        private void OnInventoryChanged()
        {
            if (!IsWindowOpen)
                return;

            RefreshPlayerSide();
            UpdateUpgradeRow();
        }

        // ────────────────────────────────────────────────────────────────────────
        // 매 프레임
        // ────────────────────────────────────────────────────────────────────────

        private void Update()
        {
            if (!IsWindowOpen)
                return;

            // 상자가 사라졌거나(철거·씬 정리) 플레이어가 멀어지면 창을 붙들고 있을 이유가 없다.
            if (chest == null || IsPlayerTooFar())
            {
                SetOpen(false);
                return;
            }

            // timeScale 0 화면 위에서도 멈추지 않도록 unscaled로 센다(프로젝트 공통 규칙).
            refreshTimer -= Time.unscaledDeltaTime;
            if (refreshTimer <= 0f)
            {
                refreshTimer = RefreshInterval;

                // 폴링은 **소지품 쪽만** 한다. 상자 쪽은 Changed 이벤트로 충분하다(위 주석 참고).
                RefreshPlayerSide();
                UpdateHeader();
                UpdateUpgradeRow();
                UpdateHoveredTooltip();
            }

            if (messageUntil > 0f && Time.unscaledTime > messageUntil)
                ClearMessage();
        }

        /// <summary>플레이어가 상자에서 너무 멀어졌는지. 상호작용 거리 + 여유를 넘으면 참이다.</summary>
        private bool IsPlayerTooFar()
        {
            if (interaction == null || chest == null)
                return false;

            float limit = interaction.interactionDistance + AutoCloseSlack;
            return (interaction.transform.position - chest.transform.position).sqrMagnitude > limit * limit;
        }

        // ────────────────────────────────────────────────────────────────────────
        // 생성
        // ────────────────────────────────────────────────────────────────────────

        /// <summary>캔버스 · 창 · 두 격자 · 업그레이드 줄 · 안내줄을 만든다.</summary>
        private void BuildUI()
        {
            // 인벤토리/제작 창과 같은 층(10). 툴팁(13)·설정(16)·게임오버(20)보다는 아래여야 한다.
            var canvas = UIBuilder.CreateCanvas("ChestCanvas", sortOrder: 10);
            canvasRect = canvas.GetComponent<RectTransform>();

            // 제목줄·닫기 버튼·드래그 손잡이·여백은 공용 골격이 만든다(창 6개가 각자 박아 두던 수치를 없앴다).
            UIBuilder.WindowFrame frame = UIBuilder.CreateSkinnedWindow(canvas.transform, "ChestWindow",
                BodyWidth, BodyHeight, "보관 상자", canvasRect, () => SetOpen(false));

            windowRt = frame.window;
            panelRoot = windowRt.gameObject;
            body = frame.body;
            titleLabel = frame.title;

            // 용량은 본문 첫 줄이 아니라 제목 옆이다 - 창마다 다른 자리에 놓이지 않게 골격이 자리를 정한다.
            statusLabel = frame.status;

            // 제목 표시줄이 곧 드래그 손잡이이자, CursorLockController가 "창이 열렸다"를 판정하는 근거다.
            dragHandle = frame.drag;
            dragHandle.onMoved = position =>
            {
                savedWindowPosition = position;
                hasSavedWindowPosition = true;
            };

            chestCaption = CreateColumnCaption("ChestCaption", 0f, "상자");
            playerCaption = CreateColumnCaption("PlayerCaption", PanelWidth + PanelGap, "내 소지품");

            // 두 단이 어디서 갈리는지 선 하나로 보여 준다 - 헤더 아래 구분선과 같은 규칙(1px, 알파 0.12).
            BuildColumnDivider();

            chestPanel = BuildGrid("ChestGrid", 0f);
            playerPanel = BuildGrid("PlayerGrid", PanelWidth + PanelGap);

            BuildUpgradeRow();

            messageLabel = CreateRow("Message", MessageTop, MessageHeight, UITheme.FontBody, SunstrokeGold);
            hintLabel = CreateRow("Hint", HintTop, HintHeight, UITheme.FontBody, UITheme.TextDim);

            tooltip = ItemTooltipUI.GetOrCreate();
        }

        /// <summary>
        /// 격자 한 쪽(상자 / 소지품)을 만든다. 두 격자는 규격이 완전히 같고 위치만 다르다.
        /// 실제 스크롤·칸 뷰 재사용은 공용 <see cref="VirtualSlotGrid"/>가 담당한다(인벤토리 창과 같은 구현).
        /// </summary>
        private VirtualSlotGrid BuildGrid(string name, float x)
        {
            var grid = new VirtualSlotGrid();
            grid.Build(body, name, PanelWidth, ViewportHeight, Columns, SlotSize, SlotSpacing, durabilityBars: true);
            grid.Root.anchoredPosition = new Vector2(x, -GridTop);

            // 콜백은 격자마다 어느 쪽인지를 함께 넘긴다(같은 처리기가 방향만 바꿔 쓴다).
            grid.onEnter = index => OnSlotEnter(grid, index);
            grid.onExit = index => OnSlotExit(grid, index);
            grid.onLeftClick = index => OnSlotActivated(grid, index, IsWholeStackModifierHeld());
            grid.onRightClick = index => OnSlotActivated(grid, index, true);
            grid.onStyle = cell => ApplyCellStyle(grid, cell);

            // 스크롤로 칸이 커서 밑에서 미끄러져 나가면 hover 강조와 툴팁을 정리한다
            // (uGUI는 이 경우 PointerExit를 발행하지 않는다).
            grid.onRowsChanged = () =>
            {
                if (hoverPanel != grid)
                    return;

                hoverPanel = null;
                hoverIndex = -1;
                HideTooltip();
            };

            return grid;
        }

        /// <summary>
        /// 칸 배경색(빈칸 / 채움 / hover). 이 창에는 선택 상태가 없다 - 클릭이 곧 이동이라 "고른 뒤
        /// 다시 누르는" 단계가 없기 때문이다(인벤토리 창의 버리기와 다른 점).
        /// </summary>
        private void ApplyCellStyle(VirtualSlotGrid grid, VirtualSlotGrid.Cell cell)
        {
            bool hovered = hoverPanel == grid && hoverIndex == cell.index && cell.index >= 0;
            Color target = hovered ? UIBuilder.SlotHoverColor
                : (cell.data != null ? UIBuilder.SlotFilledColor : UIBuilder.SlotEmptyColor);

            if (cell.visual.background.color != target)
                cell.visual.background.color = target;
        }

        /// <summary>본문 폭을 가득 채우는 한 줄짜리 글자를 만든다(메시지/안내줄 공통).</summary>
        private Text CreateRow(string name, float top, float height, int fontSize, Color color)
        {
            var text = UIBuilder.CreateText(body, name, "", fontSize, color, TextAnchor.MiddleLeft);
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;

            var rt = text.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(BodyWidth, height);
            rt.anchoredPosition = new Vector2(0f, -top);
            return text;
        }

        /// <summary>격자 위에 붙는 열 제목(상자 / 내 소지품).</summary>
        private Text CreateColumnCaption(string name, float x, string label)
        {
            var text = UIBuilder.CreateText(body, name, label, UITheme.FontBody, UITheme.TextDim, TextAnchor.MiddleLeft);
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;

            var rt = text.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(PanelWidth, CaptionHeight);
            rt.anchoredPosition = new Vector2(x, -CaptionTop);
            return text;
        }

        /// <summary>
        /// 상자 단과 소지품 단 사이의 1px 세로선. 두 격자가 같은 규격이라 선이 없으면 어디까지가
        /// 상자인지 눈으로 끊기지 않는다. 격자 아래(업그레이드 줄)는 두 단 공용이라 선을 내리지 않는다.
        /// </summary>
        private void BuildColumnDivider()
        {
            var rt = UIBuilder.CreatePanel(body, "ColumnDivider",
                anchorMin: new Vector2(0f, 1f), anchorMax: new Vector2(0f, 1f),
                offsetMin: Vector2.zero, offsetMax: Vector2.zero,
                color: UITheme.Separator);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(UITheme.SeparatorThickness, GridTop + ViewportHeight);
            rt.anchoredPosition = new Vector2(PanelWidth + PanelGap * 0.5f, 0f);
            rt.GetComponent<Image>().raycastTarget = false;
        }

        /// <summary>업그레이드 버튼 + 재료표 한 줄.</summary>
        private void BuildUpgradeRow()
        {
            upgradeButton = UIBuilder.CreateButton(body, "Upgrade", "등급 올리기", OnUpgradeClicked);
            var rt = upgradeButton.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(UpgradeButtonWidth, UpgradeRowHeight);
            rt.anchoredPosition = new Vector2(0f, -UpgradeTop);
            upgradeButtonLabel = upgradeButton.GetComponentInChildren<Text>();

            upgradeCostLabel = UIBuilder.CreateText(body, "UpgradeCost", "", UITheme.FontBody, UITheme.TextPrimary, TextAnchor.MiddleLeft);
            upgradeCostLabel.raycastTarget = false;
            upgradeCostLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            upgradeCostLabel.supportRichText = true; // 모자란 재료만 빨갛게 칠하기 위해(줄을 쪼개지 않는다)

            var costRt = upgradeCostLabel.rectTransform;
            costRt.anchorMin = new Vector2(0f, 1f);
            costRt.anchorMax = new Vector2(0f, 1f);
            costRt.pivot = new Vector2(0f, 1f);
            costRt.sizeDelta = new Vector2(BodyWidth - UpgradeButtonWidth - 10f, UpgradeRowHeight);
            costRt.anchoredPosition = new Vector2(UpgradeButtonWidth + 10f, -UpgradeTop);
        }

        // ────────────────────────────────────────────────────────────────────────
        // 갱신
        // ────────────────────────────────────────────────────────────────────────

        private void RefreshAll()
        {
            RefreshChestSide();
            RefreshPlayerSide();
            UpdateHeader();
            UpdateUpgradeRow();
            UpdateHint();
        }

        /// <summary>
        /// 상자 쪽 격자를 다시 그린다. 등급이 올라 칸 수가 바뀌어도 **칸 뷰를 새로 만들지 않고**
        /// 콘텐츠 높이와 스크롤 범위만 바꾼다(VirtualSlotGrid.SetCapacity).
        /// </summary>
        private void RefreshChestSide()
        {
            if (chestPanel == null || chest == null)
                return;

            chest.GetStacks(chestPanel.Buffer);
            chestPanel.SetCapacity(chest.SlotCapacity);
            chestPanel.Rebind(true);
        }

        private void RefreshPlayerSide()
        {
            if (playerPanel == null)
                return;

            EnsureInventory();
            if (inventory == null)
                return;

            inventory.GetStacks(playerPanel.Buffer);
            playerPanel.SetCapacity(inventory.SlotCapacity);
            playerPanel.Rebind(true);

            if (playerCaption != null)
            {
                int used = playerPanel.Buffer.Count;
                int capacity = inventory.SlotCapacity;
                playerCaption.text = $"내 소지품 {used}/{capacity}칸";
                playerCaption.color = used >= capacity ? UITheme.DangerText : UITheme.TextDim;
            }
        }

        /// <summary>등급 이름 + 사용 칸 수. 실제로 값이 바뀐 갱신에서만 문자열을 다시 만든다.</summary>
        private void UpdateHeader()
        {
            if (statusLabel == null || chest == null)
                return;

            int used = chest.UsedSlots;
            int capacity = chest.SlotCapacity;
            string tier = chest.TierDisplayName;

            if (used == lastHeaderUsed && capacity == lastHeaderCapacity && tier == lastHeaderTier)
                return;

            lastHeaderUsed = used;
            lastHeaderCapacity = capacity;
            lastHeaderTier = tier;

            statusLabel.text = $"{used} / {capacity}" + (used >= capacity ? "  (가득 참)" : "");
            statusLabel.color = used >= capacity ? UITheme.DangerText
                : (capacity > 0 && (float)used / capacity >= 0.8f ? SunstrokeGold : UITheme.TextPrimary);

            if (titleLabel != null)
                titleLabel.text = $"보관 상자 - {tier}";

            if (chestCaption != null)
                chestCaption.text = $"상자 {capacity}칸";
        }

        /// <summary>
        /// 업그레이드 버튼 상태와 재료표를 맞춘다. 버튼은 <c>CanUpgrade</c>가 true일 때만 눌린다
        /// (UIBuilder.CreateButton이 targetGraphic을 채워 두므로 비활성 틴트가 실제로 보인다).
        /// 재료 보유량은 **플레이어 소지품 기준**이다 - 건축/쉼터 승급이 전부 그 기준이고, 상자 안의
        /// 물건까지 세면 화면과 실제 판정(TryUpgrade)이 갈릴 수 있다.
        /// </summary>
        private void UpdateUpgradeRow()
        {
            if (upgradeButton == null || chest == null)
                return;

            bool canUpgrade = chest.CanUpgrade;
            IReadOnlyList<BuildPieceCost> cost = chest.UpgradeCost;

            string costText = BuildCostText(cost, canUpgrade);
            if (costText == lastCostText && canUpgrade == lastCanUpgrade)
                return;

            lastCostText = costText;
            lastCanUpgrade = canUpgrade;

            upgradeButton.interactable = canUpgrade;
            upgradeCostLabel.text = costText;

            if (upgradeButtonLabel != null)
            {
                // 재료가 모자라 CanUpgrade가 false인 것과 **더 올릴 등급이 없는** 것은 다른 상태다.
                // 재료표가 남아 있으면 "최고 등급"이라고 적지 않는다(거짓말이 되고, 옆의 빨간 재료줄과 어긋난다).
                bool hasNextTier = canUpgrade || (cost != null && cost.Count > 0);
                upgradeButtonLabel.text = hasNextTier ? "등급 올리기" : "최고 등급";
                upgradeButtonLabel.color = canUpgrade ? Color.white : UITheme.TextDim;
            }
        }

        /// <summary>
        /// "나뭇가지 4/10 · 대나무 6/6" 형태의 재료 줄을 만든다. 모자란 항목만 Danger Red로 칠하고
        /// 부족한 개수까지 적는다 - "4/10"만으로는 어느 쪽이 보유인지 읽는 사람마다 갈린다.
        /// </summary>
        private string BuildCostText(IReadOnlyList<BuildPieceCost> cost, bool canUpgrade)
        {
            if (!canUpgrade && (cost == null || cost.Count == 0))
                return "더 올릴 등급이 없다";

            if (cost == null || cost.Count == 0)
                return "재료 없이 올릴 수 있다";

            costBuilder.Length = 0;
            costBuilder.Append("재료: ");

            for (int i = 0; i < cost.Count; i++)
            {
                BuildPieceCost entry = cost[i];
                if (string.IsNullOrEmpty(entry.itemName))
                    continue;

                int have = CountOwned(entry.itemName);
                bool enough = have >= entry.count;

                if (i > 0)
                    costBuilder.Append("  ·  ");

                costBuilder.Append("<color=#").Append(enough ? HexOk : HexShort).Append('>');
                costBuilder.Append(entry.itemName).Append(' ').Append(have).Append('/').Append(entry.count);
                if (!enough)
                    costBuilder.Append(" (").Append(entry.count - have).Append("개 부족)");
                costBuilder.Append("</color>");
            }

            return costBuilder.ToString();
        }

        /// <summary>
        /// 플레이어가 그 이름의 재료를 몇 개 가지고 있는지 센다. BuildPieceCost.itemName은
        /// ItemData.itemName과 문자 그대로 대조된다(Shelter.CountByName과 완전히 같은 규칙).
        /// </summary>
        private int CountOwned(string itemName)
        {
            if (inventory == null || string.IsNullOrEmpty(itemName))
                return 0;

            int count = 0;
            var items = inventory.items;
            for (int i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (item != null && item.data != null && item.data.itemName == itemName)
                    count++;
            }

            return count;
        }

        private void UpdateHint()
        {
            if (hintLabel == null)
                return;

            hintLabel.text = $"좌클릭 1개 옮기기 · 우클릭/Shift+좌클릭 한 칸 전부 · 제목 표시줄을 끌어 창 이동 · [{interactKey}] 닫기";
            hintLabel.color = UITheme.TextDim;
        }

        // ────────────────────────────────────────────────────────────────────────
        // 조작
        // ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 칸을 클릭했을 때 물건을 옮긴다. 어느 쪽 격자인지에 따라 방향이 정해진다:
        /// 상자 칸 → 꺼내기(Withdraw), 소지품 칸 → 넣기(TryDeposit).
        /// **인벤토리와 상자 양쪽의 실제 이동은 전부 StorageChest가 한다** - UI는 개수만 정해 넘기고
        /// 결과(성공 여부 / 실제로 옮긴 개수)를 화면에 옮겨 적을 뿐이다.
        /// </summary>
        private void OnSlotActivated(VirtualSlotGrid panel, int index, bool whole)
        {
            if (chest == null)
                return;

            InventoryStack stack = panel.GetStack(index);
            if (stack == null || stack.data == null)
                return;

            int want = whole ? Mathf.Max(1, stack.count) : 1;

            if (panel == chestPanel)
                WithdrawFromChest(stack.data, want);
            else
                DepositToChest(stack.data, want);
        }

        /// <summary>상자 → 플레이어. 실제로 옮겨진 개수가 요청보다 적으면 그 사실을 그대로 알린다.</summary>
        private void WithdrawFromChest(ItemData data, int want)
        {
            int moved = chest.Withdraw(data, want);

            if (moved <= 0)
            {
                ShowMessage($"소지품 칸이 모자라 {data.itemName}을(를) 꺼내지 못했다", UITheme.DangerText);
                AudioManager.Instance?.PlayActionFail();
                return;
            }

            if (moved < want)
                ShowMessage($"{data.itemName} {moved}개만 꺼냈다 - 소지품 칸이 모자라다", SunstrokeGold);
            else
                ClearMessage();

            AudioManager.Instance?.PlayPickup();
        }

        /// <summary>플레이어 → 상자.</summary>
        private void DepositToChest(ItemData data, int want)
        {
            // 미리 물어볼 수 있는 것은 미리 물어본다(CanAccept는 상태를 바꾸지 않는다). 한 칸 전부가
            // 들어가지 않는 상황과 아예 못 넣는 상황을 다른 문구로 갈라 주기 위한 것이다.
            if (!chest.CanAccept(data, want))
            {
                bool anyRoom = want > 1 && chest.CanAccept(data, 1);
                ShowMessage(anyRoom
                    ? $"상자에 {data.itemName} {want}개가 다 들어가지 않는다 - 좌클릭으로 1개씩 넣어라"
                    : $"상자가 가득 차 {data.itemName}을(를) 넣지 못했다", UITheme.DangerText);
                AudioManager.Instance?.PlayActionFail();
                return;
            }

            if (!chest.TryDeposit(data, want))
            {
                ShowMessage($"{data.itemName}을(를) 상자에 넣지 못했다", UITheme.DangerText);
                AudioManager.Instance?.PlayActionFail();
                return;
            }

            ClearMessage();
            AudioManager.Instance?.PlayPickup();
        }

        /// <summary>업그레이드 버튼. 실패하면 상자가 돌려준 사유를 그대로 창에 띄운다(문구를 지어내지 않는다).</summary>
        private void OnUpgradeClicked()
        {
            if (chest == null)
                return;

            if (chest.TryUpgrade(out string failReason))
            {
                ShowMessage($"{chest.TierDisplayName}(으)로 올렸다 - {chest.SlotCapacity}칸", UIBuilder.MedicGreen);
                AudioManager.Instance?.PlayCraftSuccess();

                // 칸 수가 바뀌었으니 곧바로 반영한다(Changed도 오지만 순서를 기다리지 않는다).
                RefreshChestSide();
                UpdateHeader();
                UpdateUpgradeRow();
                return;
            }

            ShowMessage(string.IsNullOrEmpty(failReason) ? "지금은 등급을 올릴 수 없다" : failReason, UITheme.DangerText);
            AudioManager.Instance?.PlayActionFail();
        }

        private void ShowMessage(string text, Color color)
        {
            if (messageLabel == null)
                return;

            messageLabel.text = text;
            messageLabel.color = color;
            messageUntil = Time.unscaledTime + MessageDuration;
        }

        private void ClearMessage()
        {
            if (messageLabel != null)
                messageLabel.text = "";

            messageUntil = -1f;
        }

        // ────────────────────────────────────────────────────────────────────────
        // hover / 툴팁
        // ────────────────────────────────────────────────────────────────────────

        private void OnSlotEnter(VirtualSlotGrid panel, int index)
        {
            hoverPanel = panel;
            hoverIndex = index;

            chestPanel.RefreshStyles();
            playerPanel.RefreshStyles();
            ShowTooltipFor(panel, index);
        }

        private void OnSlotExit(VirtualSlotGrid panel, int index)
        {
            if (hoverPanel != panel || hoverIndex != index)
                return;

            hoverPanel = null;
            hoverIndex = -1;

            chestPanel.RefreshStyles();
            playerPanel.RefreshStyles();
            HideTooltip();
        }

        /// <summary>커서가 얹혀 있는 칸의 내용이 바뀌었을 수 있으므로(개수 변화) 다시 채운다.</summary>
        private void UpdateHoveredTooltip()
        {
            if (hoverPanel != null && hoverIndex >= 0)
                ShowTooltipFor(hoverPanel, hoverIndex);
        }

        private void ShowTooltipFor(VirtualSlotGrid panel, int index)
        {
            if (tooltip == null)
                return;

            InventoryStack stack = panel != null ? panel.GetStack(index) : null;
            if (stack == null || stack.data == null)
            {
                HideTooltip();
                return;
            }

            // 대표 인스턴스가 없는 칸(상자가 개수만 보관하는 구현)은 남은 사용 횟수를 알 수 없다.
            // 0을 넘기면 툴팁에 "남은 사용 0/20"이 찍히므로, 그럴 때는 최대치를 넘겨 오해를 만들지 않는다.
            int remaining = stack.representative != null
                ? stack.RemainingUses
                : (stack.data != null ? stack.data.maxUses : 0);

            if (stack.data == lastTooltipData && stack.count == lastTooltipCount && remaining == lastTooltipRemaining)
                return;

            lastTooltipData = stack.data;
            lastTooltipCount = stack.count;
            lastTooltipRemaining = remaining;

            string action = panel == chestPanel ? "좌클릭 = 1개 꺼내기" : "좌클릭 = 1개 넣기";
            tooltip.Show(stack.data, stack.count, remaining, action, "우클릭 / Shift+좌클릭 = 한 칸 전부");
        }

        private void HideTooltip()
        {
            lastTooltipData = null;
            lastTooltipCount = -1;
            lastTooltipRemaining = int.MinValue;

            if (tooltip != null)
                tooltip.Hide();
        }

        /// <summary>"한 칸 전부" 수식 키. 인벤토리 창의 버리기 수식 키와 같은 규칙(좌우 Shift 모두 인정)이다.</summary>
        private static bool IsWholeStackModifierHeld()
        {
            return Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        }

    }
}
