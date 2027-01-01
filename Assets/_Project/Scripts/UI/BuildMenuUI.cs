using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using MakeGame.Data;
using MakeGame.Player;
using MakeGame.Systems;

namespace MakeGame.UI
{
    /// <summary>
    /// 건축 모드일 때만 화면 아래에 뜨는 부품 핫바. **판정은 하지 않는다** -
    /// <see cref="BuildingSystem"/>이 정한 선택/유효성/사유를 그대로 그리고, 클릭·숫자키 입력만 넘긴다.
    ///
    /// 창 껍데기(제목줄·닫기 버튼·드래그 손잡이·여백)는 <see cref="UIBuilder.CreateSkinnedWindow"/>
    /// 하나에서 받는다 - 이 파일은 **본문 안쪽만** 배치하므로 제목줄 높이나 창 여백을 스스로 알지 못한다.
    /// 칸만은 인벤토리보다 크게 두는데, 부품은 형태로 구별해야 해서 아이콘이 작으면 못 고른다.
    ///
    /// 씬에 인스턴스가 없다(씬 파일을 편집할 수 없다). QuestUI와 같은 RuntimeInitializeOnLoadMethod +
    /// sceneLoaded 패턴으로 씬 로드마다 스스로 생성되므로 **코드 기본값이 유일한 진실**이다.
    /// </summary>
    public class BuildMenuUI : MonoBehaviour
    {
        /// <summary>이 씬의 건축 핫바(씬 리로드마다 새 인스턴스로 교체된다).</summary>
        public static BuildMenuUI Instance { get; private set; }

        /// <summary>
        /// 핫바에 늘어놓을 부품 순서. **배치 26에서 계단이, 배치 38에서 지붕이 해금됐다** - 여섯 칸
        /// 전부 실제로 지을 수 있다. **새 부품은 끝에만 붙인다** - 숫자키와 아이콘 순서가 이 배열 하나로
        /// 정해지므로, 중간에 끼우면 손에 익은 단축키가 통째로 밀린다.
        /// </summary>
        /// <summary>
        /// 핫바 칸 하나가 가리키는 것. 대부분은 격자 부품이지만 **뗏목은 부품이 아니다** -
        /// 셀도 층도 없고 재료표도 다른(RaftBuildCatalog) 별개의 물건이라 BuildPieceType으로
        /// 표현할 수 없다. 그래서 칸의 식별자를 한 겹 감쌌다.
        /// </summary>
        private readonly struct MenuEntry
        {
            /// <summary>true면 뗏목 배치 항목이다(<see cref="type"/>은 의미가 없다).</summary>
            public readonly bool isRaft;

            public readonly BuildPieceType type;

            private MenuEntry(bool isRaft, BuildPieceType type)
            {
                this.isRaft = isRaft;
                this.type = type;
            }

            public static MenuEntry ForPiece(BuildPieceType type) => new MenuEntry(false, type);

            public static MenuEntry ForRaft() => new MenuEntry(true, default);
        }

        private static readonly MenuEntry[] SlotTypes =
        {
            MenuEntry.ForPiece(BuildPieceType.Floor),
            MenuEntry.ForPiece(BuildPieceType.Wall),
            MenuEntry.ForPiece(BuildPieceType.Doorway),
            MenuEntry.ForPiece(BuildPieceType.Window),
            MenuEntry.ForPiece(BuildPieceType.Stair),
            MenuEntry.ForPiece(BuildPieceType.Roof),
            MenuEntry.ForPiece(BuildPieceType.Chest),

            // [뗏목 자유 배치] 마지막 칸. 고르면 격자를 쓰지 않는 배치 모드로 넘어가, 물 위에
            // 발자국 고스트를 띄우고 좌클릭으로 그 자리에 뗏목을 세운다.
            MenuEntry.ForRaft(),
        };

        /// <summary>숫자키 선택. SlotTypes와 같은 순서다(계단 = 5, 지붕 = 6, 상자 = 7, 뗏목 = 8).</summary>
        private static readonly KeyCode[] SelectKeys =
        {
            KeyCode.Alpha1,
            KeyCode.Alpha2,
            KeyCode.Alpha3,
            KeyCode.Alpha4,
            KeyCode.Alpha5,
            KeyCode.Alpha6,
            KeyCode.Alpha7,
            KeyCode.Alpha8,
        };

        // ── 치수 ────────────────────────────────────────────────────────────────
        private const float SlotSize = 112f;
        private const float SlotHeight = 152f;  // 이름, 그림, 재료 세 줄
        private const float SlotSpacing = 8f;
        private const float HintHeight = 16f;
        private const float StyleHeight = 38f;

        // 세로 배치의 기준점은 창 위가 아니라 **본문 왼쪽 위(0,0)**다 - 제목줄·구분선·여백은
        // 골격(UITheme.ChromeTop/ChromeBottom)이 이미 빼 두었다.
        private const float GridTop = 0f;
        private const float StyleTop = GridTop + SlotHeight + 8f;
        private const float HintTop = StyleTop + StyleHeight + 8f;
        private const float BodyHeight = HintTop + HintHeight;                                       // 222

        /// <summary>
        /// 본문 폭은 **칸 수에서 계산한다**(예전에는 5칸을 상수로 박아 뒀다). 부품이 늘 때 배열만 고치면
        /// 창이 따라 넓어지고, 칸이 창 밖으로 삐져나오는 일이 없다. SlotTypes가 위에 먼저 선언돼 있어
        /// 정적 초기화 순서(선언 순서)상 안전하다.
        /// </summary>
        private static readonly float BodyWidth =
            SlotTypes.Length * SlotSize + (SlotTypes.Length - 1) * SlotSpacing;                      // 8칸 = 952

        /// <summary>기본 자리 계산에만 쓰는 창 전체 높이(본문 + 골격이 더하는 위아래 여백).</summary>
        private const float WindowHeight = BodyHeight + UITheme.ChromeTop + UITheme.ChromeBottom;

        // ── 색 (UIBuilder 표준 상수를 그대로 쓴다 - 새로 만들지 않는다) ─────────
        private static readonly Color DimGray = new Color(0.62f, 0.62f, 0.62f, 1f);
        private static readonly Color NeutralGray = new Color(0.82f, 0.82f, 0.82f, 1f);
        private static readonly Color HintGray = new Color(1f, 1f, 1f, 0.62f);

        /// <summary>창 위치를 세션 동안 기억한다(씬 로드마다 새로 생성되므로 static이어야 한다).</summary>
        private static bool hasSavedWindowPosition;
        private static Vector2 savedWindowPosition;

        /// <summary>핫바 칸 하나가 들고 있는 화면 부품.</summary>
        private class BuildSlot
        {
            public UIBuilder.SlotVisual visual;
            public Text costLabel;
            public bool locked;
            public bool hovered;

            // 지금 이 칸이 표시 중인 내용(문자열을 다시 만들지 판단하는 캐시).
            public string shownCost;
            public bool shownAffordable = true;
        }

        private readonly List<BuildSlot> slots = new List<BuildSlot>();

        /// <summary>재료 줄의 칸. 부품을 바꾸면 칸을 다시 만들지 않고 내용만 갈아 끼운다.</summary>
        private const int MaxStyles = 8;
        private readonly List<UIBuilder.SlotVisual> styleSlots = new List<UIBuilder.SlotVisual>();
        private readonly Dictionary<string, ItemData> iconItems = new Dictionary<string, ItemData>();
        private Text styleEmptyLabel;

        private BuildingSystem building;
        private PlayerInventory subscribedInventory;
        private bool subscribedToBuilding;

        private RectTransform canvasRect;
        private RectTransform windowRt;
        private RectTransform body;
        private GameObject panelRoot;
        private UIDragHandle dragHandle;
        private Text statusLabel;

        private BuildPieceType shownSelected = (BuildPieceType)(-1); // 첫 갱신을 강제하기 위한 초기값
        private bool shownRaftSelected;
        private string shownExtraReason = null; // null = 아직 한 번도 안 그렸다
        private BuildBlockReason shownReason = (BuildBlockReason)(-1);
        private bool shownCanPlace;
        private BuildSpace shownSpace = (BuildSpace)(-1);
        private bool shownIncludesLanding;

        private bool IsOpen => panelRoot != null && panelRoot.activeSelf;

        /// <summary>
        /// 이 창의 드래그 손잡이(읽기 전용). MakeGame.Systems.CursorLockController가 "열린 창" 목록에서
        /// 이 핫바만 골라내기 위해 참조한다 - 이 창은 플레이어가 여는 창이 아니라 건축 모드 동안 계속
        /// 떠 있는 핫바이고, 조준은 커서가 아니라 카메라 정면 레이(BuildingSystem.ResolveTarget)이므로
        /// 이 창 때문에 커서를 풀면 건축 모드 내내 시야가 얼어붙는다. 읽기 전용이라 창 조립에는 영향이 없다.
        /// </summary>
        public UIDragHandle WindowDragHandle => dragHandle;

        /// <summary>지금 건축 핫바가 떠 있는지(읽기 전용). 내부 IsOpen을 그대로 노출만 한다.</summary>
        public bool IsWindowOpen => IsOpen;

        /// <summary>씬이 로드될 때마다 새 BuildMenuUI를 만든다(QuestUI와 같은 패턴).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded += (scene, mode) =>
            {
                var go = new GameObject("BuildMenuUI");
                go.AddComponent<BuildMenuUI>();
            };
        }

        private void Start()
        {
            Instance = this;

            BuildUI();
            SetOpen(false);
        }

        private void OnDestroy()
        {
            if (subscribedInventory != null)
            {
                subscribedInventory.InventoryChanged -= OnInventoryChanged;
                subscribedInventory = null;
            }

            if (building != null && subscribedToBuilding)
            {
                building.Changed -= OnBuildingChanged;
                subscribedToBuilding = false;
            }

            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            // BuildingSystem도 런타임 생성이라 어느 쪽이 먼저 도는지 보장되지 않는다
            // (AGENT_BRIEF 4장: 실행 순서 미지정). 잡힐 때까지 매 프레임 싸게 확인만 한다.
            if (building == null)
            {
                building = BuildingSystem.Instance;
                if (building != null && !subscribedToBuilding)
                {
                    building.Changed += OnBuildingChanged;
                    subscribedToBuilding = true;
                    OnBuildingChanged();
                }
            }

            if (building == null || panelRoot == null)
                return;

            if (subscribedInventory == null)
            {
                PlayerInventory inventory = building.Inventory;
                if (inventory != null)
                {
                    subscribedInventory = inventory;
                    subscribedInventory.InventoryChanged += OnInventoryChanged;
                    RefreshSlots();
                }
            }

            bool shouldBeOpen = building.IsBuildModeOn;
            if (shouldBeOpen != IsOpen)
                SetOpen(shouldBeOpen);

            if (!shouldBeOpen)
                return;

            HandleSelectKeys();

            if (shownSelected != building.SelectedType || shownRaftSelected != building.IsRaftPlacementSelected)
            {
                RefreshSlots();
                RefreshStatus();  // 상태 줄에도 부품 이름이 들어간다
            }

            // 사유는 enum 비교로만 확인하고, 실제로 바뀐 순간에만 문자열을 만든다
            // (매 프레임 문자열 조립 금지 - AGENT_BRIEF 2장).
            // 뗏목 자리 사유는 문자열이지만 IsValidSite가 상수만 돌려주므로 참조 비교로 충분하다
            // (같은 사유가 이어지는 프레임에는 ReferenceEquals가 참이라 아무 일도 하지 않는다).
            else if (shownReason != building.BlockReason
                || shownCanPlace != building.CanPlaceNow
                || shownSpace != building.TargetSpace
                || shownIncludesLanding != building.TargetIncludesLanding
                || !ReferenceEquals(shownExtraReason, building.ExtraBlockReason))
                RefreshStatus();
        }

        /// <summary>칸 하나를 고른다. 부품이면 건축 시스템의 부품 선택, 뗏목이면 배치 모드로 넘어간다.</summary>
        private void SelectEntry(MenuEntry entry)
        {
            if (building == null)
                return;

            if (entry.isRaft)
                building.SelectRaftPlacement();
            else
                building.SelectType(entry.type);
        }

        private void HandleSelectKeys()
        {
            for (int i = 0; i < SelectKeys.Length && i < SlotTypes.Length; i++)
            {
                if (Input.GetKeyDown(SelectKeys[i]))
                {
                    // 이미 고른 부품의 숫자키를 한 번 더 누르면 재료가 바뀐다.
                    // 건축 중에는 커서가 잠겨 있어 재료 칸을 누를 수 없으므로 키보드만으로 고를 수 있어야 한다.
                    MenuEntry entry = SlotTypes[i];
                    if (!entry.isRaft && !building.IsRaftPlacementSelected && building.SelectedType == entry.type)
                        building.CycleStyle();
                    else
                        SelectEntry(entry);
                    return;
                }
            }
        }

        private void OnBuildingChanged()
        {
            if (building == null)
                return;

            bool shouldBeOpen = building.IsBuildModeOn;
            if (shouldBeOpen != IsOpen)
                SetOpen(shouldBeOpen);

            if (IsOpen)
            {
                RefreshSlots();
                RefreshStatus();
            }
        }

        private void OnInventoryChanged()
        {
            if (IsOpen)
                RefreshSlots();
        }

        /// <summary>
        /// 창을 열거나 닫는다. 인벤토리·퀘스트 창과 같은 규칙이다: 옮겨둔 자리를 복원하고, 해상도가
        /// 바뀌었을 경우를 대비해 화면 안으로 다시 맞춘 뒤 즉시 한 번 그린다.
        /// </summary>
        public void SetOpen(bool open)
        {
            if (panelRoot == null)
                return;

            panelRoot.SetActive(open);
            if (!open)
                return;

            windowRt.anchoredPosition = hasSavedWindowPosition ? savedWindowPosition : DefaultWindowPosition();
            dragHandle?.ClampNow();

            RefreshSlots();
            RefreshStatus();
        }

        /// <summary>처음 열 때의 자리: 화면 아래 가운데(핫바의 관례 위치). 좌우는 HUD가 쓴다.</summary>
        private Vector2 DefaultWindowPosition()
        {
            if (canvasRect == null)
                return Vector2.zero;

            // 창의 pivot이 (0.5, 1)이라 anchoredPosition.y는 창의 위쪽 모서리다.
            return new Vector2(0f, -canvasRect.rect.height * 0.5f + WindowHeight + 16f);
        }

        // ────────────────────────────────────────────────────────────────────────
        // 생성
        // ────────────────────────────────────────────────────────────────────────

        private void BuildUI()
        {
            // sortOrder 8: 생존 HUD(5)보다 위, 인벤토리/제작/퀘스트 창(10)보다 아래에 둔다.
            // 건축 중에도 인벤토리를 열 수 있고, 그때 핫바가 창을 덮으면 안 된다.
            var canvas = UIBuilder.CreateCanvas("BuildMenuCanvas", sortOrder: 8);
            canvasRect = canvas.GetComponent<RectTransform>();

            // 제목에 단축키를 함께 적는 것은 인벤토리/퀘스트 창과 같은 규칙이다("퀘스트 (J)").
            KeyCode titleKey = BuildingSystem.Instance != null ? BuildingSystem.Instance.toggleKey : KeyCode.B;

            UIBuilder.WindowFrame frame = UIBuilder.CreateSkinnedWindow(canvas.transform, "BuildMenuWindow",
                BodyWidth, BodyHeight, $"건축 ({titleKey})", canvasRect, CloseBuildMode);

            windowRt = frame.window;
            panelRoot = windowRt.gameObject;
            body = frame.body;

            // 고른 부품과 못 놓는 사유는 본문 아래가 아니라 제목 옆이다 - 창마다 다른 자리에 두지 않는다.
            statusLabel = frame.status;

            dragHandle = frame.drag;
            dragHandle.onMoved = position =>
            {
                savedWindowPosition = position;
                hasSavedWindowPosition = true;
            };

            RectTransform grid = UIBuilder.CreateSlotGrid(body, "PieceGrid", SlotTypes.Length, SlotSize, SlotSpacing, GridTop);
            grid.GetComponent<GridLayoutGroup>().cellSize = new Vector2(SlotSize, SlotHeight);
            grid.sizeDelta = new Vector2(grid.sizeDelta.x, SlotHeight);

            for (int i = 0; i < SlotTypes.Length; i++)
                slots.Add(CreateSlot(grid, i, SlotTypes[i]));

            BuildStyleRow();
            BuildHint();
        }

        /// <summary>고른 부품을 지을 수 있는 재료 줄. 작은 아이콘과 이름만 두고, 값은 위 부품 칸에 나온다.</summary>
        private void BuildStyleRow()
        {
            for (int i = 0; i < MaxStyles; i++)
            {
                UIBuilder.SlotVisual chip = UIBuilder.CreateItemSlot(body, $"Style_{i}");
                chip.rect.anchorMin = chip.rect.anchorMax = new Vector2(0f, 1f);
                chip.rect.pivot = new Vector2(0f, 1f);
                chip.rect.sizeDelta = new Vector2(SlotSize, StyleHeight);
                chip.rect.anchoredPosition = new Vector2(i * (SlotSize + SlotSpacing), -StyleTop);

                RectTransform iconRt = chip.icon.rectTransform;
                iconRt.anchorMin = Vector2.zero;
                iconRt.anchorMax = new Vector2(0f, 1f);
                iconRt.offsetMin = new Vector2(5f, 3f);
                iconRt.offsetMax = new Vector2(37f, -3f);

                chip.letterLabel.gameObject.SetActive(true);
                chip.letterLabel.fontSize = UITheme.FontBody;
                chip.letterLabel.alignment = TextAnchor.MiddleLeft;
                chip.letterLabel.rectTransform.offsetMin = new Vector2(41f, 0f);
                chip.letterLabel.rectTransform.offsetMax = new Vector2(-2f, 0f);

                chip.input.index = i;
                chip.input.onLeftClick = OnStyleLeftClick;
                styleSlots.Add(chip);
            }

            styleEmptyLabel = UIBuilder.CreateText(body, "StyleEmpty", "재료를 고를 수 없는 항목", UITheme.FontBody, HintGray, TextAnchor.MiddleCenter);
            styleEmptyLabel.raycastTarget = false;
            RectTransform rt = styleEmptyLabel.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, StyleHeight);
            rt.anchoredPosition = new Vector2(0f, -StyleTop);
        }

        /// <summary>재료 줄을 지금 부품에 맞춘다. 재료가 모자란 칸은 빨간 글자다.</summary>
        private void RefreshStyles()
        {
            IReadOnlyList<BuildPieceStyle> styles = BuildPieceCatalog.GetStyles(shownSelected);
            bool pickable = !shownRaftSelected && styles.Count > 1;
            styleEmptyLabel.gameObject.SetActive(!pickable);

            for (int i = 0; i < styleSlots.Count; i++)
            {
                UIBuilder.SlotVisual chip = styleSlots[i];
                bool used = pickable && i < styles.Count;
                if (chip.go.activeSelf != used)
                    chip.go.SetActive(used);
                if (!used)
                    continue;

                BuildPieceStyle style = styles[i];
                bool selected = style == building.SelectedStyle;
                chip.outline.enabled = selected;
                chip.background.color = selected ? UIBuilder.SlotFilledColor : UIBuilder.SlotEmptyColor;
                chip.letterLabel.text = BuildPieceCatalog.GetStyleDisplayName(shownSelected, style);
                chip.letterLabel.color = building.HasMaterialsFor(shownSelected, style) ? Color.white : UITheme.DangerText;

                ItemData item = IconItem(BuildPieceCatalog.GetStyleIconItemName(shownSelected, style));
                chip.icon.sprite = item != null ? item.icon : null;
                chip.icon.enabled = chip.icon.sprite != null;
            }
        }

        /// <summary>재료 아이콘을 이름으로 찾아 기억한다. 못 찾은 것은 기억하지 않아 다음에 다시 찾는다.</summary>
        private ItemData IconItem(string itemName)
        {
            if (iconItems.TryGetValue(itemName, out ItemData item) && item != null)
                return item;

            item = FindItemData(itemName);
            if (item != null)
                iconItems[itemName] = item;
            return item;
        }

        private void OnStyleLeftClick(int index)
        {
            if (building == null)
                return;

            IReadOnlyList<BuildPieceStyle> styles = BuildPieceCatalog.GetStyles(building.SelectedType);
            if (index >= 0 && index < styles.Count)
                building.SelectStyle(styles[index]);
        }

        /// <summary>부품 칸 하나. 공용 CreateItemSlot 위에 이름/재료 글자만 얹는다.</summary>
        private BuildSlot CreateSlot(RectTransform grid, int index, MenuEntry entry)
        {
            var slot = new BuildSlot();

            // 뗏목은 잠금 체계 밖이다(BuildPieceType이 아니므로 IsTypeUnlocked가 물어볼 대상이 없다).
            slot.locked = !entry.isRaft && !BuildingSystem.IsTypeUnlocked(entry.type);
            slot.visual = UIBuilder.CreateItemSlot(grid, $"Slot_{index}");

            UIBuilder.SlotVisual visual = slot.visual;

            string displayName = entry.isRaft ? "뗏목" : BuildPieceCatalog.GetDisplayName(entry.type);

            // 이름: 칸 위쪽.
            visual.letterLabel.gameObject.SetActive(true);
            visual.letterLabel.text = slot.locked
                ? $"{displayName} (잠김)"
                : displayName;
            visual.letterLabel.fontSize = UITheme.FontBody;
            visual.letterLabel.alignment = TextAnchor.UpperCenter;
            visual.letterLabel.color = slot.locked ? DimGray : Color.white;
            RectTransform nameRt = visual.letterLabel.rectTransform;
            nameRt.offsetMin = new Vector2(2f, SlotHeight - 22f);
            nameRt.offsetMax = new Vector2(-2f, -6f);

            // 아이콘: 가운데 좁은 띠. 카탈로그가 지정한 ItemData에 스프라이트가 있을 때만 켠다.
            RectTransform iconRt = visual.icon.rectTransform;
            iconRt.offsetMin = new Vector2(14f, 66f);
            iconRt.offsetMax = new Vector2(-14f, -22f);
            if (!entry.isRaft)
            {
                ApplyPieceIcon(slot, entry.type);
            }
            else
            {
                visual.icon.sprite = Resources.Load<Sprite>("Sprites/piece_Raft");
                visual.icon.enabled = visual.icon.sprite != null;
            }

            // 숫자키: 우상단(기본 자리인 우하단은 재료 글자와 겹친다).
            visual.countLabel.gameObject.SetActive(true);
            visual.countLabel.text = slot.locked ? "-" : (index + 1).ToString();
            visual.countLabel.fontSize = UITheme.FontBody;
            visual.countLabel.alignment = TextAnchor.UpperRight;
            visual.countLabel.color = slot.locked ? DimGray : HintGray;
            RectTransform countRt = visual.countLabel.rectTransform;
            countRt.anchorMin = new Vector2(1f, 1f);
            countRt.anchorMax = new Vector2(1f, 1f);
            countRt.pivot = new Vector2(1f, 1f);
            countRt.anchoredPosition = new Vector2(-5f, -4f);

            // 재료: 그림 아래부터 한 줄씩. 가장 긴 것이 세 줄이다.
            slot.costLabel = UIBuilder.CreateText(visual.go.transform, "Cost", "", UITheme.FontBody, NeutralGray, TextAnchor.UpperCenter);
            slot.costLabel.raycastTarget = false;
            slot.costLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            slot.costLabel.verticalOverflow = VerticalWrapMode.Overflow;
            RectTransform costRt = slot.costLabel.rectTransform;
            costRt.anchorMin = Vector2.zero;
            costRt.anchorMax = Vector2.one;
            costRt.offsetMin = new Vector2(4f, 8f);
            costRt.offsetMax = new Vector2(-4f, 62f - SlotHeight);

            visual.input.index = index;
            if (!slot.locked)
            {
                // 칸마다 델리게이트를 새로 만들지 않도록 메서드 그룹을 그대로 넘긴다(InventorySlotView 주석 참고).
                visual.input.onLeftClick = OnSlotLeftClick;
                visual.input.onEnter = OnSlotEnter;
                visual.input.onExit = OnSlotExit;
            }

            return slot;
        }

        /// <summary>카탈로그가 아이콘으로 쓰라고 지정한 ItemData의 스프라이트/색을 칸에 적용한다.</summary>
        private void ApplyPieceIcon(BuildSlot slot, BuildPieceType type)
        {
            string iconItemName = BuildPieceCatalog.GetIconItemName(type);
            if (string.IsNullOrEmpty(iconItemName))
                return;

            ItemData item = FindItemData(iconItemName);
            if (item == null)
                return;

            // 색 띠는 스프라이트가 없어도 계열을 알려 준다(인벤토리·제작 창과 같은 기준).
            Color stripColor = UIBuilder.GetItemCategoryColor(item);
            if (slot.locked)
                stripColor.a = 0.35f;
            slot.visual.categoryStrip.color = stripColor;

            // 부품 전용 그림(Resources/Sprites/piece_*)을 먼저 쓰고, 없으면 예전처럼 재료 아이콘을 빌린다.
            Sprite pieceIcon = Resources.Load<Sprite>($"Sprites/piece_{type}");
            if (pieceIcon == null)
                pieceIcon = item.icon;
            if (pieceIcon == null)
                return;

            slot.visual.icon.sprite = pieceIcon;
            slot.visual.icon.color = slot.locked ? new Color(1f, 1f, 1f, 0.35f) : Color.white;
            slot.visual.icon.enabled = true;
        }

        /// <summary>
        /// 아이콘용 ItemData를 이름으로 찾는다. 창을 만들 때 한 번만 부르므로 캐시를 두지 않는다.
        /// 인벤토리에 들고 있는 것 → 레지스트리 → 메모리 전수 조회 순으로 본다.
        /// </summary>
        private ItemData FindItemData(string itemName)
        {
            PlayerInventory inventory = building != null ? building.Inventory : FindAnyObjectByType<PlayerInventory>();
            if (inventory != null && inventory.items != null)
            {
                for (int i = 0; i < inventory.items.Count; i++)
                {
                    InventoryItem item = inventory.items[i];
                    if (item != null && item.data != null && item.data.itemName == itemName)
                        return item.data;
                }
            }

            ItemDataRegistry registry = ItemDataRegistry.LoadFromResources();
            if (registry != null && registry.allItems != null)
            {
                for (int i = 0; i < registry.allItems.Count; i++)
                {
                    ItemData data = registry.allItems[i];
                    if (data != null && data.itemName == itemName)
                        return data;
                }
            }

            var all = Resources.FindObjectsOfTypeAll<ItemData>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && all[i].itemName == itemName)
                    return all[i];
            }

            return null;
        }

        /// <summary>하단 조작 안내 한 줄(다른 창의 단축키 힌트 줄과 같은 형식).</summary>
        private void BuildHint()
        {
            KeyCode exitKey = BuildingSystem.Instance != null ? BuildingSystem.Instance.toggleKey : KeyCode.B;
            KeyCode rotate = BuildingSystem.Instance != null ? BuildingSystem.Instance.rotateKey : KeyCode.Q;

            var hint = UIBuilder.CreateText(body, "Hint",
                $"[좌클릭] 설치 · [우클릭] 철거(재료 절반 반환) · [휠/{rotate}] 90도 회전 · [1~{SlotTypes.Length}] 부품, 한 번 더 누르면 재료 · [{exitKey}] 나가기",
                UITheme.FontBody, HintGray, TextAnchor.MiddleCenter);
            hint.raycastTarget = false;
            hint.horizontalOverflow = HorizontalWrapMode.Overflow;

            RectTransform rt = hint.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, HintHeight);
            rt.anchoredPosition = new Vector2(0f, -HintTop);
        }

        // ────────────────────────────────────────────────────────────────────────
        // 갱신
        // ────────────────────────────────────────────────────────────────────────

        private void RefreshSlots()
        {
            if (building == null)
                return;

            shownSelected = building.SelectedType;
            shownRaftSelected = building.IsRaftPlacementSelected;

            for (int i = 0; i < slots.Count && i < SlotTypes.Length; i++)
                RefreshSlot(slots[i], SlotTypes[i]);

            RefreshStyles();
        }

        /// <summary>그 칸의 부품을 지금 지으면 쓰는 재료. 고른 부품은 지금 재료, 나머지는 골랐을 때 쓸 재료다.</summary>
        private BuildPieceStyle StyleOf(BuildPieceType type)
        {
            return !shownRaftSelected && type == building.SelectedType ? building.SelectedStyle : building.StyleFor(type);
        }

        private void RefreshSlot(BuildSlot slot, MenuEntry entry)
        {
            if (building == null || slot == null || slot.visual == null)
                return;

            bool selected = !slot.locked && (entry.isRaft
                ? shownRaftSelected
                : (!shownRaftSelected && entry.type == shownSelected));

            bool affordable = slot.locked || (entry.isRaft
                ? building.HasMaterialsForRaft()
                : building.HasMaterialsFor(entry.type, StyleOf(entry.type)));

            slot.visual.outline.enabled = selected;
            slot.visual.background.color = slot.locked
                ? UIBuilder.SlotEmptyColor
                : (slot.hovered ? UIBuilder.SlotHoverColor : (selected ? UIBuilder.SlotFilledColor : UIBuilder.SlotEmptyColor));

            if (slot.locked)
            {
                if (slot.shownCost != "다음 배치")
                {
                    slot.shownCost = "다음 배치";
                    slot.costLabel.text = slot.shownCost;
                    slot.costLabel.color = DimGray;
                }
                return;
            }

            string costText = BuildCostText(entry);
            if (costText != slot.shownCost || affordable != slot.shownAffordable)
            {
                slot.shownCost = costText;
                slot.shownAffordable = affordable;
                slot.costLabel.text = costText;
                slot.costLabel.color = affordable ? NeutralGray : UITheme.DangerText;
            }
        }

        /// <summary>"나뭇가지 4/6" 형태로 재료 줄을 만든다. 값이 실제로 바뀐 갱신에서만 불린다.</summary>
        private string BuildCostText(MenuEntry entry)
        {
            // 뗏목은 재료표가 아예 다른 타입이다(RaftBuildCost). 첫 바닥판 값을 그대로 보여 준다 -
            // 배치할 때 실제로 나가는 재료가 그것이기 때문이다(BuildingSystem.TryPlaceRaft).
            if (entry.isRaft)
                return BuildRaftCostText();

            BuildPieceType type = entry.type;

            IReadOnlyList<BuildPieceCost> cost = BuildPieceCatalog.GetCost(type, StyleOf(type));
            if (cost == null || cost.Count == 0)
                return "재료 없음";

            costBuilder.Length = 0;
            for (int i = 0; i < cost.Count; i++)
            {
                BuildPieceCost line = cost[i];
                if (string.IsNullOrEmpty(line.itemName) || line.count <= 0)
                    continue;

                if (costBuilder.Length > 0)
                    costBuilder.Append('\n');

                costBuilder.Append(line.itemName);
                costBuilder.Append(' ');
                costBuilder.Append(building.CountOwned(line.itemName));
                costBuilder.Append('/');
                costBuilder.Append(line.count);
            }

            // 계단은 꼭대기에 딛고 설 참(바닥)을 함께 깔고 그 재료도 함께 나간다(BuildingSystem.TryPlace).
            // 재료가 조용히 더 빠져나가는 일이 없도록 칸에 미리 적어 둔다.
            if (type == BuildPieceType.Stair)
            {
                // 재료가 세 줄이면 네 번째 줄이 칸을 넘으므로 마지막 줄에 잇는다.
                costBuilder.Append(cost.Count > 2 ? " +참" : "\n+ 참 바닥");
            }

            return costBuilder.Length == 0 ? "재료 없음" : costBuilder.ToString();
        }

        /// <summary>뗏목 한 대(첫 바닥판)의 재료 줄. 부품 쪽과 같은 "이름 보유/필요" 형식이다.</summary>
        private string BuildRaftCostText()
        {
            IReadOnlyList<RaftBuildCost> cost = RaftBuildCatalog.GetCost(RaftBuildEntry.BaseWood);
            if (cost == null || cost.Count == 0)
                return "재료 없음";

            costBuilder.Length = 0;
            for (int i = 0; i < cost.Count; i++)
            {
                RaftBuildCost line = cost[i];
                if (string.IsNullOrEmpty(line.itemName) || line.count <= 0)
                    continue;

                if (costBuilder.Length > 0)
                    costBuilder.Append('\n');

                costBuilder.Append(line.itemName);
                costBuilder.Append(' ');
                costBuilder.Append(building.CountOwned(line.itemName));
                costBuilder.Append('/');
                costBuilder.Append(line.count);
            }

            return costBuilder.Length == 0 ? "재료 없음" : costBuilder.ToString();
        }

        private readonly System.Text.StringBuilder costBuilder = new System.Text.StringBuilder(64);

        private void RefreshStatus()
        {
            if (building == null || statusLabel == null)
                return;

            shownReason = building.BlockReason;
            shownCanPlace = building.CanPlaceNow;
            shownSpace = building.TargetSpace;
            shownIncludesLanding = building.TargetIncludesLanding;
            shownExtraReason = building.ExtraBlockReason;

            // 갑판 위를 겨누고 있으면 그렇다고 알려 준다 - 같은 부품이 뗏목에 붙는지 땅에 박히는지는
            // 화면만 봐서는 구별이 어렵고, 배가 떠난 뒤에야 알게 되면 늦다.
            string where = shownSpace == BuildSpace.Deck ? "갑판 · " : "";

            // 계단은 참(바닥)이 함께 깔리고 그 재료도 함께 나간다. 조용히 더 나가면 안 되니 이름에 붙인다.
            string what = shownRaftSelected
                ? "뗏목"
                : BuildPieceCatalog.GetDisplayName(building.SelectedType);

            if (!shownRaftSelected && BuildPieceCatalog.GetStyles(building.SelectedType).Count > 1)
                what = BuildPieceCatalog.GetStyleDisplayName(building.SelectedType, building.SelectedStyle) + " " + what;

            if (shownIncludesLanding)
                what += " + 참(바닥)";

            // 구분자는 프로젝트의 다른 창들이 이미 쓰는 "·"를 그대로 쓴다(내장 LegacyRuntime 폰트에
            // 없을 수 있는 글자를 새로 들이지 않는다).
            // 뗏목 자리 사유는 enum으로 담을 수 없어 문장 그대로 온다. 있으면 그것이 더 구체적이다
            // ("물이 얕다 - 뗏목이 뜨지 않는다" vs "여기엔 놓을 수 없다").
            string why = string.IsNullOrEmpty(shownExtraReason)
                ? BuildingSystem.DescribeBlockReason(shownReason)
                : shownExtraReason;

            statusLabel.text = shownCanPlace
                ? $"{where}{what} · 설치 가능"
                : $"{where}{what} · {why}";

            statusLabel.color = shownCanPlace ? UIBuilder.MedicGreen : UITheme.DangerText;
        }

        // ────────────────────────────────────────────────────────────────────────
        // 입력
        // ────────────────────────────────────────────────────────────────────────

        private void OnSlotLeftClick(int index)
        {
            if (building == null || index < 0 || index >= SlotTypes.Length)
                return;

            SelectEntry(SlotTypes[index]);
            RefreshSlots();
        }

        private void OnSlotEnter(int index)
        {
            if (index < 0 || index >= slots.Count)
                return;

            slots[index].hovered = true;
            RefreshSlot(slots[index], SlotTypes[index]);
        }

        private void OnSlotExit(int index)
        {
            if (index < 0 || index >= slots.Count)
                return;

            slots[index].hovered = false;
            RefreshSlot(slots[index], SlotTypes[index]);
        }

        private void CloseBuildMode()
        {
            building?.SetBuildMode(false);
        }
    }
}
