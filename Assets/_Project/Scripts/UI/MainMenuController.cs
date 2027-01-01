using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using MakeGame.Player;
using MakeGame.Systems;

namespace MakeGame.UI
{
    /// <summary>
    /// 게임 시작 시 표시되는 타이틀(메인 메뉴) 화면을 담당한다.
    /// 씬은 바로 로드되어 섬/월드가 생성되지만, 플레이어가 "시작하기"를 누르기 전까지는
    /// 시간을 멈추고 이동/상호작용 조작을 막아 준비되지 않은 상태에서 조작이 들어가지 않게 한다.
    /// 개선(B2-13): OnGUI(레거시 IMGUI)로 직접 그리던 것을 UIBuilder 기반 UGUI로 옮겼다. IMGUI는
    /// Screen Space Overlay Canvas보다 항상 나중에(최상단에) 그려져 다른 UGUI 화면을 가려버리는 문제가
    /// 있었기 때문에(GameOverController.OnGUI 사례 참고) OnGUI를 완전히 제거했다. Time.timeScale = 0인
    /// 동안에도 UGUI 버튼 클릭은 EventSystem이 Time.deltaTime과 무관하게 처리하므로 정상 동작한다
    /// (GameOverUI에서 이미 검증된 패턴과 동일).
    /// SettingsMenuController도 이제 스스로 자기 캔버스를 갖고 있어, 예전처럼 이 클래스가 설정 화면을
    /// 대신 그려줄 필요가 없다 - "설정" 버튼은 그냥 settingsMenu.Open()만 호출한다.
    ///
    /// 메뉴는 화면 오른쪽 한 단(제목 → 버튼 → 저장 칸)으로 놓이고, 뒤에는 정지 그림 또는 실제 게임 장면이
    /// 온다(LiveBackdrop). 예전 그림에는 제목과 버튼, 마우스 커서까지 그려져 있어 진짜 버튼을 그 위에
    /// 겹쳐야 했다. 지금 그림에는 글자가 없고, 제목과 버튼은 전부 여기서 그린다.
    /// </summary>
    public class MainMenuController : MonoBehaviour
    {
        // 예전 인스펙터 필드(gameTitle/gameSubtitle)는 씬에 옛 이름이 저장돼 있어 쓰지 않고 상수로 둔다.
        private const string TitleText = "LOST SURVIVOR";
        private const string SubtitleText = "홀로 남은 섬";

        [Tooltip("시작 전 비활성화할 이동/시점 컨트롤러")]
        public PlayerController playerController;

        [Tooltip("시작 전 비활성화할 상호작용 컨트롤러")]
        public InteractionController interactionController;

        [Tooltip("메뉴에서 '설정' 버튼을 눌렀을 때 열고 닫을 설정 화면 (비워두면 설정 버튼을 표시하지 않는다)")]
        public SettingsMenuController settingsMenu;

        [Tooltip("'이어하기'가 호출할 불러오기 시스템. 비워두면 시작할 때 씬에서 자동으로 찾는다.")]
        public SaveLoadController saveLoadController;

        /// <summary>현재 타이틀 화면이 표시 중인지 여부. "새 게임" 연출(NewGameIntro)이 도는 동안에도 true다.</summary>
        public bool isMenuOpen = true;

        /// <summary>
        /// "새 게임" 연출 연결점. 등록돼 있으면 메뉴를 숨긴 뒤 이것을 부르고, 연출이 넘겨받은 콜백을 부르면
        /// 게임이 시작된다. 비어 있으면 바로 시작한다. 이어하기는 연출을 거치지 않는다.
        /// 등록과 해제는 연출 쪽 책임이다(여기서 비우면 부트스트랩 순서에 따라 등록이 지워질 수 있다).
        /// </summary>
        public static System.Action<System.Action> NewGameIntro;

        /// <summary>true면 정지 그림을 깔지 않고 카메라가 비추는 장면을 그대로 메뉴 배경으로 쓴다.</summary>
        public static bool LiveBackdrop;

        /// <summary>
        /// 우측 하단에 표시할 버전 문자열. 프로젝트 루트의 VERSION 파일이 진실이지만 런타임에는 읽을 수
        /// 없으므로 여기 한 곳에만 둔다(VERSION이 올라가면 이 값도 같이 올린다). PlayerSettings의
        /// bundleVersion이 VERSION과 동기화되어 있다면 Application.version으로 바꿔도 된다.
        /// </summary>
        public const string DisplayVersion = "0.9.01";

        // [슬롯 3개] 예전에는 저장 파일 이름("makegame_save.json")을 여기에 복사해 두고 직접 File.Exists로
        // 확인했다. 같은 문자열이 두 파일에 살아 있는 것은 이 프로젝트가 반복해서 낸 사고 유형이라,
        // 슬롯이 생기면서 판정을 파일의 주인(SaveLoadController.SlotHasSave)에게 넘겼다.
        // 이제 이 파일에는 저장 경로 지식이 한 글자도 없다.

        /// <summary>세이브 슬롯 카드들(길이 = SaveLoadController.SlotCount).</summary>
        private Button[] slotButtons;
        private Text[] slotButtonLabels;
        private Text[] slotButtonTitles;
        private Image[] slotMarks;

        /// <summary>메뉴 한 줄. 상자 없이 글자만 두고, 고른 줄만 막대와 번짐으로 드러낸다.</summary>
        private class MenuItem
        {
            public Button button;
            public RectTransform content;
            public Text label;
            public Text detail;
            public Image glow;
            public Image bar;
            public UnityEngine.Events.UnityAction action;
            public bool detailAlways;
            public float focus;
        }

        private readonly System.Collections.Generic.List<MenuItem> items = new System.Collections.Generic.List<MenuItem>();
        private MenuItem continueItem;
        private int focused = -1;

        // ── 메뉴 단의 자리(1920x1080 기준 px, 화면 오른쪽 위에서부터). 캔버스가 이보다 작아지지 않으므로
        //    (UIBuilder.CreateCanvas의 Expand) 어떤 화면 비율에서도 잘리지 않는다.
        //    제목, 메뉴, 저장 칸이 모두 단의 왼쪽 끝에 맞춰 선다.
        private const float ColumnRight = 90f;
        private const float ColumnWidth = 560f;
        private const float LogoWidth = 740f;
        private const float LogoPad = 12f;      // 로고 그림에서 글자 왼쪽에 둔 그림자 여백
        private const float TitleTop = 84f;
        private const float ItemsTop = 336f;
        private const float ItemHeight = 72f;
        private const float SlotsTop = 726f;
        private const float SlotHeight = 92f;
        private const float SlotGap = 12f;

        /// <summary>고른 줄이 안쪽으로 들어오는 거리(px).</summary>
        private const float FocusShift = 22f;

        // 처음 나타날 때 위에서부터 차례로 들어온다(초, 실시간).
        private const float EnterSeconds = 0.5f;
        private const float EnterStagger = 0.07f;
        private const float EnterSlide = 36f;

        private static readonly Color AccentColor = new Color(1f, 0.72f, 0.42f, 1f);
        private static readonly Color LabelColor = new Color(0.97f, 0.95f, 0.91f, 0.82f);
        private static readonly Color LabelFocusColor = Color.white;
        private static readonly Color LabelLockedColor = new Color(0.62f, 0.62f, 0.62f, 0.75f);
        private static readonly Color DetailColor = new Color(0.90f, 0.86f, 0.79f, 1f);
        private static readonly Color HintColor = new Color(0.90f, 0.87f, 0.81f, 0.8f);
        private static readonly Color SlotIdleColor = new Color(0.02f, 0.025f, 0.03f, 0.62f);
        private static readonly Color SlotSelectedColor = new Color(0.10f, 0.082f, 0.066f, 0.94f);

        /// <summary>글자가 없는 정지 배경(Resources/UI/MainMenu_Background). 없으면 단색으로 대신한다.</summary>
        private Sprite backgroundSprite;

        /// <summary>정지 배경 묶음. LiveBackdrop이면 꺼진다.</summary>
        private GameObject stillBackdrop;
        private CanvasGroup menuGroup;
        private readonly System.Collections.Generic.List<(CanvasGroup group, RectTransform rt, Vector2 home)> entering =
            new System.Collections.Generic.List<(CanvasGroup, RectTransform, Vector2)>();
        private float enterClock;
        private bool startRequested;

        private GameObject panelRoot;

        /// <summary>
        /// 시작하자마자 조작을 막고 시간을 멈춰 타이틀 화면 상태로 진입한다.
        /// 섬/월드 생성(WorldMapManager 등)은 Time.timeScale과 무관하게 Awake/Start에서 그대로 진행되므로,
        /// 플레이어가 "시작하기"를 누르는 순간 이미 준비된 월드로 바로 들어갈 수 있다.
        /// </summary>
        private void Start()
        {
            if (!isMenuOpen)
            {
                UIBuilder.SetGameplayHudVisible(true);
                return;
            }

            SetGameplayEnabled(false);
            Time.timeScale = 0f;
            UIBuilder.SetGameplayHudVisible(false);

            backgroundSprite = Resources.Load<Sprite>("UI/MainMenu_Background");

            BuildUI();
        }

        /// <summary>
        /// 이동/상호작용 컨트롤러를 한꺼번에 켜거나 끈다.
        /// </summary>
        private void SetGameplayEnabled(bool enabled)
        {
            if (playerController != null)
                playerController.enabled = enabled;

            if (interactionController != null)
                interactionController.enabled = enabled;
        }

        /// <summary>
        /// "시작하기"("새 게임") 버튼을 눌렀을 때 호출한다. 타이틀 화면을 닫고 시간을 다시 흐르게 하며
        /// 조작을 활성화한다. 이어하기도 이 흐름을 그대로 통과한 뒤 불러오기만 덧붙인다.
        /// </summary>
        private void StartGame()
        {
            isMenuOpen = false;
            Time.timeScale = 1f;
            SetGameplayEnabled(true);
            UIBuilder.SetGameplayHudVisible(true);

            if (panelRoot != null)
                panelRoot.SetActive(false);
        }

        /// <summary>
        /// "새 게임" 버튼. 연출이 등록돼 있으면 메뉴를 숨기고 연출에 넘긴 뒤, 끝났다는 콜백에서 시작한다.
        /// 콜백이 두 번 불려도(끝과 건너뛰기가 겹치는 경우) 시작은 한 번만 한다.
        /// </summary>
        private void BeginNewGame()
        {
            if (startRequested)
                return;
            startRequested = true;

            if (NewGameIntro == null)
            {
                StartGame();
                return;
            }

            if (panelRoot != null)
                panelRoot.SetActive(false);

            NewGameIntro(() =>
            {
                if (this != null && isMenuOpen)
                    StartGame();
            });
        }

        /// <summary>
        /// 메뉴가 떠 있는 동안 배경 종류를 따라가고, 들어오는 움직임과 고른 줄의 표시를 진행한다.
        /// timeScale이 0이라 실시간으로 센다.
        /// </summary>
        private void Update()
        {
            if (!isMenuOpen || menuGroup == null || !panelRoot.activeSelf)
                return;

            if (stillBackdrop.activeSelf == LiveBackdrop)
                stillBackdrop.SetActive(!LiveBackdrop);

            // 월드를 만드는 동안 한 프레임이 길어져도 움직임이 통째로 건너뛰지 않게 한다.
            float dt = Mathf.Min(Time.unscaledDeltaTime, 1f / 30f);
            TickEnter(dt);
            TickFocus(dt);

            if (settingsMenu == null || !settingsMenu.isOpen)
                ReadKeys();
        }

        /// <summary>제목 → 메뉴 → 저장 칸 순서로 조금씩 늦게, 오른쪽에서 밀려 들어오며 나타난다.</summary>
        private void TickEnter(float dt)
        {
            if (entering.Count == 0)
                return;

            enterClock += dt;
            menuGroup.alpha = Mathf.Clamp01(enterClock / EnterSeconds);
            bool done = true;
            for (int i = 0; i < entering.Count; i++)
            {
                float t = Mathf.Clamp01((enterClock - i * EnterStagger) / EnterSeconds);
                float eased = 1f - (1f - t) * (1f - t) * (1f - t);
                entering[i].group.alpha = eased;
                entering[i].rt.anchoredPosition = entering[i].home + new Vector2(EnterSlide * (1f - eased), 0f);
                done &= t >= 1f;
            }
            if (done)
                entering.Clear();
        }

        /// <summary>고른 줄은 안으로 들어오며 밝아지고, 나머지는 제자리로 돌아간다.</summary>
        private void TickFocus(float dt)
        {
            for (int i = 0; i < items.Count; i++)
            {
                MenuItem item = items[i];
                bool usable = item.button.interactable;
                item.focus = Mathf.MoveTowards(item.focus, i == focused && usable ? 1f : 0f, dt * 7f);
                float f = Mathf.SmoothStep(0f, 1f, item.focus);

                item.content.anchoredPosition = new Vector2(FocusShift * f, 0f);
                item.label.color = usable ? Color.Lerp(LabelColor, LabelFocusColor, f) : LabelLockedColor;
                SetAlpha(item.detail, item.detailAlways ? Mathf.Lerp(0.72f, 1f, f) : f);
                SetAlpha(item.glow, 0.18f * f);
                item.bar.rectTransform.localScale = new Vector3(1f, f, 1f);
            }
        }

        private static void SetAlpha(Graphic graphic, float alpha)
        {
            Color color = graphic.color;
            if (Mathf.Approximately(color.a, alpha))
                return;
            color.a = alpha;
            graphic.color = color;
        }

        /// <summary>
        /// 위아래(또는 W/S)로 고르고 Enter로 실행한다. 숫자 1~3은 저장 칸이다. Space와 Esc는 쓰지 않는다 -
        /// Space는 새 게임 연출의 건너뛰기, Esc는 설정 화면이 이미 쓰고 있다.
        /// </summary>
        private void ReadKeys()
        {
            // 마우스로 누른 버튼이 '선택됨'으로 남으면 Enter가 그 버튼까지 한 번 더 누른다.
            var events = EventSystem.current;
            if (events != null && events.currentSelectedGameObject != null)
                events.SetSelectedGameObject(null);

            if (Input.GetKeyDown(KeyCode.DownArrow) || Input.GetKeyDown(KeyCode.S))
                MoveFocus(1);
            else if (Input.GetKeyDown(KeyCode.UpArrow) || Input.GetKeyDown(KeyCode.W))
                MoveFocus(-1);

            for (int i = 0; i < SaveLoadController.SlotCount; i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                    SelectSlot(i + 1);
            }

            if ((Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                && focused >= 0 && items[focused].button.interactable)
                items[focused].action?.Invoke();
        }

        /// <summary>잠긴 줄은 건너뛰고, 끝에서는 반대쪽으로 돈다.</summary>
        private void MoveFocus(int step)
        {
            for (int n = 1; n <= items.Count; n++)
            {
                int next = ((focused + step * n) % items.Count + items.Count) % items.Count;
                if (!items[next].button.interactable)
                    continue;
                focused = next;
                return;
            }
        }

        /// <summary>
        /// "이어하기" 버튼. 새 게임과 똑같이 게임을 시작한 뒤(시간·조작 복구) 곧바로 저장 파일을 불러온다.
        /// SaveLoadController.LoadNewest()는 Time.timeScale에 의존하지 않지만, 불러온 뒤 바로 조작이 가능해야
        /// 하므로 순서는 반드시 "시작 → 불러오기"다.
        /// </summary>
        private void ContinueGame()
        {
            StartGame();

            var loader = ResolveSaveLoadController();
            if (loader != null)
                loader.LoadNewest();
            else
                Debug.LogWarning("[MainMenuController] SaveLoadController를 찾지 못해 이어하기를 처리하지 못했습니다.");
        }

        /// <summary>
        /// "종료" 버튼을 눌렀을 때 호출한다. 에디터에서는 Play 모드를 종료하고, 빌드에서는 애플리케이션을 종료한다.
        /// </summary>
        private void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>
        /// 이어하기가 쓸 SaveLoadController를 구한다. 인스펙터 연결이 있으면 그것을, 없으면 씬에서 한 번만
        /// 찾아 캐시한다(씬에 1개 존재 - SampleScene.unity의 SaveLoadController 컴포넌트).
        /// </summary>
        private SaveLoadController ResolveSaveLoadController()
        {
            if (saveLoadController == null)
                saveLoadController = Object.FindAnyObjectByType<SaveLoadController>();

            return saveLoadController;
        }

        /// <summary>
        /// 지금 고른 슬롯에 이어할 수 있는 저장이 있는지 판정한다(이전 지형의 저장은 이어할 수 없다). 판정은 파일의 주인인 SaveLoadController가 한다
        /// (본 파일이 깨졌을 때 .bak으로 폴백하는 Load의 규칙까지 그쪽 한 곳에 모여 있다).
        /// </summary>
        private static bool HasSaveFile()
        {
            return SaveLoadController.SlotCanLoad(GameSettings.SaveSlot);
        }

        /// <summary>
        /// [슬롯 3개] 슬롯을 고른다. 고른 슬롯은 PlayerPrefs에 남아 F5/F9와 다음 실행까지 그대로 이어진다.
        /// </summary>
        private void SelectSlot(int slot)
        {
            GameSettings.SaveSlot = slot;
            RefreshSlotButtons();
        }

        /// <summary>
        /// [슬롯 3개] 슬롯 버튼 3개의 라벨(요약)과 선택 표시, 그리고 "이어하기" 버튼 상태를 다시 그린다.
        /// **화면을 만들 때와 슬롯을 바꿀 때만 호출한다** - 안에서 세이브 파일을 읽으므로 매 프레임 호출 금지다.
        /// </summary>
        private void RefreshSlotButtons()
        {
            if (slotButtons == null || continueItem == null)
                return;

            // 타이틀이 이미 닫힌 뒤(플레이 중 설정 화면에서 슬롯을 바꾼 경우)에는 다시 그릴 화면이 없다.
            // 여기서 막지 않으면 슬롯을 바꿀 때마다 보이지도 않는 패널 때문에 세이브 파일 3개를 다시 읽는다.
            if (!isMenuOpen)
                return;

            var loader = ResolveSaveLoadController();
            int currentSlot = GameSettings.SaveSlot;

            for (int i = 0; i < slotButtons.Length; i++)
            {
                int slot = i + 1;
                bool hasSave;
                string summary = null;

                // 요약(경과 일수·발견한 섬·저장 시각)은 세이브를 읽을 수 있는 쪽이 만든다. 씬에
                // SaveLoadController가 없으면(있어야 정상) 존재 여부만이라도 알려준다.
                if (loader != null)
                    hasSave = loader.TryGetSlotSummary(slot, out summary);
                else
                    hasSave = SaveLoadController.SlotHasSave(slot);

                string body = hasSave
                    ? (string.IsNullOrEmpty(summary) ? "저장됨" : summary)
                    : "비어 있음";

                bool selected = slot == currentSlot;
                // 저장 시각은 좁은 카드에서 둘째 줄로 내린다.
                int split = body.LastIndexOf(" · ", System.StringComparison.Ordinal);
                slotButtonLabels[i].text = split > 0 ? body.Substring(0, split) + "\n" + body.Substring(split + 3) : body;
                slotButtonLabels[i].color = hasSave ? DetailColor : LabelLockedColor;
                slotButtonTitles[i].color = selected ? AccentColor : DetailColor;
                slotButtons[i].GetComponent<Image>().color = selected ? SlotSelectedColor : SlotIdleColor;
                slotMarks[i].enabled = selected;

                if (selected)
                    continueItem.detail.text = hasSave ? body : "저장 없음";
            }

            RefreshContinueButton();
        }

        /// <summary>
        /// [슬롯 3개] 고른 슬롯이 비어 있거나 이어할 수 없는 저장이면 "이어하기"를 잠근다.
        /// 슬롯을 바꿀 때마다 다시 판정한다. 고르고 있던 줄이 잠기면 쓸 수 있는 첫 줄로 옮긴다.
        /// </summary>
        private void RefreshContinueButton()
        {
            bool hasSave = HasSaveFile();
            bool changed = continueItem.button.interactable != hasSave;
            continueItem.button.interactable = hasSave;

            if (focused < 0 || changed)
                focused = hasSave ? items.IndexOf(continueItem) : items.IndexOf(continueItem) + 1;
        }

        /// <summary>[슬롯 3개] 메뉴 아래에 저장 칸 카드 세 장을 나란히 놓는다.</summary>
        private void BuildSlotSelector(RectTransform column)
        {
            RectTransform row = CreateRow(column, "Slots", SlotsTop, SlotHeight + 32f);

            var title = UIBuilder.CreateText(row, "SlotTitle", "저장 칸", 15, HintColor, TextAnchor.UpperLeft);
            title.raycastTarget = false;
            UIBuilder.AddHudShadow(title);
            PlaceRow(title.rectTransform, 0f, 24f);

            int slotCount = SaveLoadController.SlotCount;
            slotButtons = new Button[slotCount];
            slotButtonLabels = new Text[slotCount];
            slotButtonTitles = new Text[slotCount];
            slotMarks = new Image[slotCount];
            float width = (ColumnWidth - SlotGap * (slotCount - 1)) / slotCount;

            for (int i = 0; i < slotCount; i++)
            {
                // 클로저가 캡처할 지역 변수는 반복문 안에서 새로 만든다(밖의 i를 캡처하면 전부 마지막 값이 된다).
                int slot = i + 1;
                var button = UIBuilder.CreateButton(row, "SlotButton" + slot, "", () => SelectSlot(slot));
                UIBuilder.ApplyRounded(button.GetComponent<Image>());
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                var rt = button.GetComponent<RectTransform>();
                rt.anchorMin = new Vector2(0f, 1f);
                rt.anchorMax = new Vector2(0f, 1f);
                rt.pivot = new Vector2(0f, 1f);
                rt.sizeDelta = new Vector2(width, SlotHeight);
                rt.anchoredPosition = new Vector2(i * (width + SlotGap), -32f);

                var number = UIBuilder.CreateText(rt, "Number", slot.ToString(), 18, DetailColor, TextAnchor.UpperLeft);
                number.fontStyle = FontStyle.Bold;
                number.raycastTarget = false;
                number.rectTransform.anchorMin = Vector2.zero;
                number.rectTransform.anchorMax = Vector2.one;
                number.rectTransform.offsetMin = new Vector2(14f, 0f);
                number.rectTransform.offsetMax = new Vector2(-8f, -9f);

                var label = rt.Find("Label").GetComponent<Text>();
                label.fontSize = 14;
                label.alignment = TextAnchor.LowerLeft;
                label.raycastTarget = false;
                label.rectTransform.offsetMin = new Vector2(14f, 11f);
                label.rectTransform.offsetMax = new Vector2(-8f, 0f);

                slotMarks[i] = UIBuilder.CreatePanel(rt, "Mark", new Vector2(0f, 1f), Vector2.one,
                    new Vector2(12f, -3f), new Vector2(-12f, 0f), AccentColor).GetComponent<Image>();
                slotMarks[i].raycastTarget = false;

                slotButtons[i] = button;
                slotButtonLabels[i] = label;
                slotButtonTitles[i] = number;
            }

            RefreshSlotButtons();
        }

        /// <summary>
        /// 설정 화면에서도 슬롯을 바꿀 수 있으므로(플레이 중 F5 대상 변경), 그쪽에서 바뀐 값이 타이틀
        /// 화면에도 즉시 반영되도록 구독한다. 설정을 아무도 만지지 않으면 한 번도 발행되지 않아 비용이 0이다.
        /// </summary>
        private void OnEnable()
        {
            GameSettings.Changed += RefreshSlotButtons;
        }

        /// <summary>정적 이벤트 구독을 반드시 푼다(파괴된 컴포넌트가 계속 불려 나오는 것을 막는다).</summary>
        private void OnDisable()
        {
            GameSettings.Changed -= RefreshSlotButtons;
        }

        /// <summary>
        /// 캔버스와 타이틀 화면을 만든다: [정지 배경] → [오른쪽 그늘] → [메뉴 단: 제목, 메뉴, 저장 칸, 조작 안내].
        /// </summary>
        private void BuildUI()
        {
            // SettingsCanvas(16)보다 아래에 있어야, 설정 화면이 열렸을 때 그 뒤로 자연스럽게 가려진다.
            var canvas = UIBuilder.CreateCanvas("MainMenuCanvas", sortOrder: 15);

            var root = UIBuilder.CreatePanel(
                canvas.transform, "MainMenuPanel",
                anchorMin: Vector2.zero, anchorMax: Vector2.one,
                offsetMin: Vector2.zero, offsetMax: Vector2.zero,
                color: Color.clear);
            panelRoot = root.gameObject;

            BuildStillBackdrop(root);

            var menuGo = new GameObject("Menu", typeof(RectTransform), typeof(CanvasGroup));
            menuGo.transform.SetParent(root, false);
            var menu = menuGo.GetComponent<RectTransform>();
            menu.anchorMin = Vector2.zero;
            menu.anchorMax = Vector2.one;
            menu.offsetMin = Vector2.zero;
            menu.offsetMax = Vector2.zero;
            menuGroup = menuGo.GetComponent<CanvasGroup>();
            menuGroup.alpha = 0f;

            // 글자 뒤만 어둡게 깐다. 상자가 없으므로 글자가 시작하는 자리에서 이미 충분히 어두워야 한다.
            // 메뉴 단과 같은 쪽에 붙여, 화면이 넓어져도 그늘이 글자와 어긋나지 않는다.
            var shade = new Color(0.012f, 0.018f, 0.025f, 0.82f);
            const float solid = ColumnWidth + ColumnRight - 60f;
            UIBuilder.CreateGradient(menu, "ShadeEdge", UIBuilder.FadeRight, shade,
                new Vector2(1f, 0f), Vector2.one, new Vector2(-solid - 620f, 0f), new Vector2(-solid, 0f));
            UIBuilder.CreateGradient(menu, "Shade", null, shade,
                new Vector2(1f, 0f), Vector2.one, new Vector2(-solid, 0f), Vector2.zero);

            var columnGo = new GameObject("Column", typeof(RectTransform));
            columnGo.transform.SetParent(menu, false);
            var column = columnGo.GetComponent<RectTransform>();
            column.anchorMin = new Vector2(1f, 0f);
            column.anchorMax = Vector2.one;
            column.pivot = new Vector2(1f, 1f);
            column.sizeDelta = new Vector2(ColumnWidth, 0f);
            column.anchoredPosition = new Vector2(-ColumnRight, 0f);

            BuildTitle(column);
            BuildButtons(column);
            BuildSlotSelector(column);
            CreateFooter(column);
            TickEnter(0f);
            TickFocus(1f);
        }

        /// <summary>단 안에 차례로 나타날 한 묶음을 만든다. 만든 순서가 나타나는 순서다.</summary>
        private RectTransform CreateRow(RectTransform column, string name, float top, float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            go.transform.SetParent(column, false);
            var rt = go.GetComponent<RectTransform>();
            PlaceRow(rt, top, height);
            entering.Add((go.GetComponent<CanvasGroup>(), rt, rt.anchoredPosition));
            return rt;
        }

        /// <summary>
        /// 정지 배경을 화면에 꽉 채운다(비율 유지, 넘치는 쪽은 잘림). 그림이 없으면 단색이 그대로 보인다.
        /// </summary>
        private void BuildStillBackdrop(RectTransform root)
        {
            var baseRt = UIBuilder.CreatePanel(root, "StillBackdrop", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
                new Color(0.05f, 0.07f, 0.09f, 1f));
            stillBackdrop = baseRt.gameObject;
            stillBackdrop.SetActive(!LiveBackdrop);

            if (backgroundSprite == null)
                return;

            var artGo = new GameObject("TitleArt", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(AspectRatioFitter));
            artGo.transform.SetParent(baseRt, false);

            var artImage = artGo.GetComponent<Image>();
            artImage.sprite = backgroundSprite;
            artImage.raycastTarget = false;

            var fitter = artGo.GetComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = backgroundSprite.rect.width / Mathf.Max(1f, backgroundSprite.rect.height);
        }

        /// <summary>제목 로고. 그림이 없으면 글자로 적는다.</summary>
        private void BuildTitle(RectTransform column)
        {
            RectTransform row = CreateRow(column, "Title", TitleTop, 200f);

            var logo = Resources.Load<Sprite>("UI/title_logo");
            if (logo != null)
            {
                var logoImage = UIBuilder.CreatePanel(row, "Logo", new Vector2(0f, 1f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, Color.white).GetComponent<Image>();
                logoImage.sprite = logo;
                logoImage.preserveAspect = true;
                logoImage.raycastTarget = false;
                var logoRt = logoImage.rectTransform;
                logoRt.pivot = new Vector2(0f, 1f);
                logoRt.sizeDelta = new Vector2(LogoWidth, LogoWidth * logo.rect.height / Mathf.Max(1f, logo.rect.width));
                logoRt.anchoredPosition = new Vector2(-LogoPad, 0f);
                return;
            }

            var english = UIBuilder.CreateText(row, "TitleEn", TitleText, 24, AccentColor, TextAnchor.UpperLeft);
            english.raycastTarget = false;
            UIBuilder.AddHudShadow(english);
            PlaceRow(english.rectTransform, 0f, 32f);

            var title = UIBuilder.CreateText(row, "TitleKo", SubtitleText, 84, Color.white, TextAnchor.UpperLeft);
            title.fontStyle = FontStyle.Bold;
            title.raycastTarget = false;
            UIBuilder.AddHudShadow(title);
            PlaceRow(title.rectTransform, 40f, 110f);
        }

        /// <summary>메뉴 네 줄. 이어하기가 맨 위이고, 저장이 없으면 새 게임부터 고른 채로 시작한다.</summary>
        private void BuildButtons(RectTransform column)
        {
            continueItem = CreateMenuItem(column, "ContinueButton", "이어하기", "", true, HasSaveFile(), ContinueGame);
            CreateMenuItem(column, "NewGameButton", "새 게임", "추락 장면부터 시작", false, true, BeginNewGame);

            bool hasSettings = settingsMenu != null;
            UnityEngine.Events.UnityAction openSettings = null;
            if (hasSettings)
                openSettings = settingsMenu.Open;

            CreateMenuItem(column, "SettingsButton", "설정", "소리 · 그래픽 · 조작", false, hasSettings, openSettings);
            CreateMenuItem(column, "QuitButton", "나가기", "", false, true, QuitGame);
        }

        /// <summary>메뉴 단 안에서 위에서부터의 거리로 한 줄을 놓는다(폭은 단 전체).</summary>
        private static void PlaceRow(RectTransform rt, float top, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(0f, height);
            rt.anchoredPosition = new Vector2(0f, -top);
        }

        /// <summary>
        /// 메뉴 한 줄을 만든다: 투명한 누름 영역 위에 번짐(Glow), 막대(Bar), 이름(Label), 설명(Detail).
        /// 상태 표시는 전부 TickFocus가 하므로 Button의 색 전환은 끈다.
        /// </summary>
        private MenuItem CreateMenuItem(RectTransform column, string name, string label, string detail, bool detailAlways,
            bool interactable, UnityEngine.Events.UnityAction action)
        {
            int index = items.Count;
            RectTransform row = CreateRow(column, name + "Row", ItemsTop + index * ItemHeight, ItemHeight);

            var button = UIBuilder.CreateButton(row, name, label, action);
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.interactable = interactable;
            var rt = button.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            button.GetComponent<Image>().color = Color.clear; // 보이지 않지만 클릭은 받는다.

            var glow = UIBuilder.CreateGradient(rt, "Glow", UIBuilder.FadeTail, AccentColor,
                Vector2.zero, Vector2.one, new Vector2(0f, 6f), new Vector2(0f, -6f));
            glow.transform.SetAsFirstSibling();

            var bar = UIBuilder.CreatePanel(rt, "Bar", Vector2.zero, new Vector2(0f, 1f),
                new Vector2(0f, 6f), new Vector2(4f, -6f), AccentColor).GetComponent<Image>();
            bar.raycastTarget = false;

            var contentGo = new GameObject("Content", typeof(RectTransform));
            contentGo.transform.SetParent(rt, false);
            var content = contentGo.GetComponent<RectTransform>();
            content.anchorMin = Vector2.zero;
            content.anchorMax = Vector2.one;
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            var labelText = rt.Find("Label").GetComponent<Text>();
            labelText.transform.SetParent(content, false);
            labelText.fontSize = 34;
            labelText.fontStyle = FontStyle.Bold;
            labelText.alignment = TextAnchor.MiddleLeft;
            labelText.raycastTarget = false;
            UIBuilder.AddHudShadow(labelText);

            // 설명은 단의 오른쪽 끝에 고정한다(이름과 함께 밀리지 않는다).
            var detailText = UIBuilder.CreateText(rt, "Detail", detail, 16, DetailColor, TextAnchor.MiddleRight);
            detailText.raycastTarget = false;
            detailText.rectTransform.anchorMin = Vector2.zero;
            detailText.rectTransform.anchorMax = Vector2.one;
            detailText.rectTransform.offsetMin = new Vector2(190f, 0f);
            detailText.rectTransform.offsetMax = Vector2.zero;
            UIBuilder.AddHudShadow(detailText);

            var item = new MenuItem
            {
                button = button, content = content, label = labelText, detail = detailText, glow = glow, bar = bar,
                action = action, detailAlways = detailAlways,
            };
            items.Add(item);

            // 마우스를 올리면 그 줄을 고른다. 벗어나도 마지막에 고른 줄은 남는다(키보드와 같은 한 가지 상태).
            var trigger = button.gameObject.AddComponent<EventTrigger>();
            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ =>
            {
                if (button.interactable)
                    focused = index;
            });
            trigger.triggers.Add(enter);
            return item;
        }

        /// <summary>맨 아래 한 줄: 왼쪽에 조작 안내, 오른쪽에 실제 버전.</summary>
        private void CreateFooter(RectTransform column)
        {
            var footer = new GameObject("Footer", typeof(RectTransform)).GetComponent<RectTransform>();
            footer.SetParent(column, false);
            footer.anchorMin = Vector2.zero;
            footer.anchorMax = new Vector2(1f, 0f);
            footer.pivot = new Vector2(0.5f, 0f);
            footer.sizeDelta = new Vector2(0f, 24f);
            footer.anchoredPosition = new Vector2(0f, 44f);

            CreateFooterText(footer, "Hints", "↑ ↓  이동     Enter  선택     1 2 3  저장 칸", TextAnchor.MiddleLeft);
            CreateFooterText(footer, "VersionText", DisplayVersion, TextAnchor.MiddleRight);
        }

        private static void CreateFooterText(RectTransform footer, string name, string content, TextAnchor alignment)
        {
            var text = UIBuilder.CreateText(footer, name, content, 14, HintColor, alignment);
            text.raycastTarget = false;
            text.rectTransform.anchorMin = Vector2.zero;
            text.rectTransform.anchorMax = Vector2.one;
            text.rectTransform.offsetMin = Vector2.zero;
            text.rectTransform.offsetMax = Vector2.zero;
            UIBuilder.AddHudShadow(text);
        }
    }
}
