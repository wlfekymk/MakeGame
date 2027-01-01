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
        public const string DisplayVersion = "0.8.02";

        // [슬롯 3개] 예전에는 저장 파일 이름("makegame_save.json")을 여기에 복사해 두고 직접 File.Exists로
        // 확인했다. 같은 문자열이 두 파일에 살아 있는 것은 이 프로젝트가 반복해서 낸 사고 유형이라,
        // 슬롯이 생기면서 판정을 파일의 주인(SaveLoadController.SlotHasSave)에게 넘겼다.
        // 이제 이 파일에는 저장 경로 지식이 한 글자도 없다.

        /// <summary>세이브 슬롯 버튼들(길이 = SaveLoadController.SlotCount). 아트/폴백 화면 양쪽에서 쓴다.</summary>
        private Button[] slotButtons;
        private Text[] slotButtonLabels;

        // 슬롯을 바꾸면 "이어하기" 버튼의 활성/잠금 표시도 같이 바뀌어야 하므로 참조를 들고 있는다.
        private Button continueButton;
        private Image continueBorder;
        private Text continueKoreanLabel;
        private Text continueEnglishLabel;
        private GameObject continueLockIcon;

        /// <summary>슬롯 버튼의 평소 색과 "지금 쓰는 슬롯" 색.</summary>
        private static readonly Color SlotIdleColor = new Color(0.04f, 0.05f, 0.06f, 0.55f);
        private static readonly Color SlotSelectedColor = UITheme.SlotInUse;

        // ── 메뉴 단의 자리(1920x1080 기준 px, 화면 오른쪽 위에서부터). 캔버스가 이보다 작아지지 않으므로
        //    (UIBuilder.CreateCanvas의 Expand) 어떤 화면 비율에서도 잘리지 않는다.
        private const float ColumnRight = 90f;
        private const float ColumnWidth = 440f;
        private const float LogoTop = 64f;
        private const float LogoWidth = 740f;
        private const float TitleTop = 110f;
        private const float ButtonsTop = 300f;
        private const float ButtonHeight = 64f;
        private const float ButtonGap = 10f;
        private const float SlotsTop = 640f;
        private const float SlotHeight = 54f;

        /// <summary>메뉴가 처음 나타나는 시간(초, 실시간).</summary>
        private const float FadeInSeconds = 0.6f;

        private static readonly Color ButtonNormalColor = new Color(0.04f, 0.05f, 0.06f, 0.55f);
        private static readonly Color ButtonHoverColor = new Color(0.30f, 0.24f, 0.18f, 0.92f);
        private static readonly Color ButtonPressedColor = new Color(0.16f, 0.13f, 0.10f, 0.95f);
        private static readonly Color ButtonLockedColor = new Color(0.04f, 0.05f, 0.06f, 0.35f);
        private static readonly Color AccentIdleColor = new Color(1f, 1f, 1f, 0.25f);
        private static readonly Color AccentHoverColor = new Color(1f, 0.72f, 0.42f, 1f);
        private static readonly Color AccentLockedColor = new Color(1f, 1f, 1f, 0.08f);
        private static readonly Color LabelKoreanColor = new Color(0.97f, 0.95f, 0.91f, 1f);
        private static readonly Color LabelEnglishColor = new Color(0.85f, 0.82f, 0.76f, 0.75f);
        private static readonly Color LabelKoreanLockedColor = new Color(0.62f, 0.60f, 0.56f, 0.8f);
        private static readonly Color LabelEnglishLockedColor = new Color(0.50f, 0.49f, 0.46f, 0.6f);

        /// <summary>글자가 없는 정지 배경(Resources/UI/MainMenu_Background). 없으면 단색으로 대신한다.</summary>
        private Sprite backgroundSprite;

        /// <summary>정지 배경 묶음. LiveBackdrop이면 꺼진다.</summary>
        private GameObject stillBackdrop;
        private CanvasGroup menuGroup;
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
        /// 메뉴가 떠 있는 동안 배경 종류를 따라가고, 처음 한 번 서서히 나타나게 한다.
        /// timeScale이 0이라 실시간으로 센다.
        /// </summary>
        private void Update()
        {
            if (!isMenuOpen || menuGroup == null)
                return;

            if (stillBackdrop.activeSelf == LiveBackdrop)
                stillBackdrop.SetActive(!LiveBackdrop);

            if (menuGroup.alpha < 1f)
                menuGroup.alpha = Mathf.MoveTowards(menuGroup.alpha, 1f, Time.unscaledDeltaTime / FadeInSeconds);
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
            if (slotButtons == null)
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

                if (slotButtonLabels[i] != null)
                    slotButtonLabels[i].text = slot == currentSlot
                        ? $"슬롯 {slot} · 사용 중\n{body}"
                        : $"슬롯 {slot}\n{body}";

                var background = slotButtons[i] != null ? slotButtons[i].GetComponent<Image>() : null;
                if (background != null)
                    background.color = slot == currentSlot ? SlotSelectedColor : SlotIdleColor;
            }

            RefreshContinueButton();
        }

        /// <summary>
        /// [슬롯 3개] 고른 슬롯이 비어 있거나 이어할 수 없는 저장이면 "이어하기"를 잠근다(그림과 같은 어두운 바탕 + 자물쇠).
        /// 예전에는 화면을 만들 때 한 번만 판정했지만, 이제 슬롯을 바꿀 때마다 다시 판정해야 한다.
        /// </summary>
        private void RefreshContinueButton()
        {
            if (continueButton == null)
                return;

            bool hasSave = HasSaveFile();
            continueButton.interactable = hasSave;

            if (continueBorder != null)
                continueBorder.color = hasSave ? AccentIdleColor : AccentLockedColor;

            if (continueKoreanLabel != null)
                continueKoreanLabel.color = hasSave ? LabelKoreanColor : LabelKoreanLockedColor;

            if (continueEnglishLabel != null)
                continueEnglishLabel.color = hasSave ? LabelEnglishColor : LabelEnglishLockedColor;

            if (continueLockIcon != null)
                continueLockIcon.SetActive(!hasSave);
        }

        /// <summary>[슬롯 3개] 버튼 아래에 저장 칸 3개를 세로로 놓는다.</summary>
        private void BuildSlotSelector(RectTransform column)
        {
            var title = UIBuilder.CreateText(column, "SlotTitle", "저장 칸  (F5 저장 · F9 불러오기)", 15,
                LabelKoreanColor, TextAnchor.LowerLeft);
            title.raycastTarget = false;
            UIBuilder.AddHudShadow(title);
            PlaceRow(title.rectTransform, SlotsTop - 30f, 24f);

            int slotCount = SaveLoadController.SlotCount;
            slotButtons = new Button[slotCount];
            slotButtonLabels = new Text[slotCount];

            for (int i = 0; i < slotCount; i++)
            {
                // 클로저가 캡처할 지역 변수는 반복문 안에서 새로 만든다(밖의 i를 캡처하면 전부 마지막 값이 된다).
                int slot = i + 1;
                var button = UIBuilder.CreateButton(column, "SlotButton" + slot, "", () => SelectSlot(slot));
                PlaceRow(button.GetComponent<RectTransform>(), SlotsTop + i * (SlotHeight + 8f), SlotHeight);

                var label = button.GetComponentInChildren<Text>();
                label.fontSize = 14;
                label.alignment = TextAnchor.MiddleLeft;
                label.raycastTarget = false;
                label.rectTransform.offsetMin = new Vector2(20f, 0f);

                slotButtons[i] = button;
                slotButtonLabels[i] = label;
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
        /// 캔버스와 타이틀 화면을 만든다: [정지 배경] → [오른쪽 그늘] → [메뉴 단] → [버전].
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

            // 배경이 밝은 하늘이든 노을이든 글자가 읽히게 오른쪽만 어둡게 깐다.
            UIBuilder.CreateGradient(menu, "Shade", UIBuilder.FadeRight, new Color(0.02f, 0.025f, 0.03f, 0.92f),
                new Vector2(0.42f, 0f), Vector2.one, Vector2.zero, Vector2.zero);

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
            CreateVersionLabel(menu);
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

        /// <summary>
        /// 제목. 나무와 금속 글자 로고(원래 타이틀 그림에서 따낸 것)를 쓰고, 없으면 글자로 적는다.
        /// 로고는 단보다 넓어 오른쪽 끝을 버튼에 맞추고 왼쪽으로 뻗는다.
        /// </summary>
        private void BuildTitle(RectTransform column)
        {
            var logo = Resources.Load<Sprite>("UI/title_logo");
            if (logo != null)
            {
                var logoImage = UIBuilder.CreatePanel(column, "Logo", Vector2.one, Vector2.one, Vector2.zero, Vector2.zero, Color.white).GetComponent<Image>();
                logoImage.sprite = logo;
                logoImage.preserveAspect = true;
                logoImage.raycastTarget = false;
                // 밝은 하늘이 뒤에 오면 금속 글자가 묻힌다. 그림자로 윤곽을 세운다.
                var logoShadow = logoImage.gameObject.AddComponent<Shadow>();
                logoShadow.effectColor = new Color(0f, 0f, 0f, 0.7f);
                logoShadow.effectDistance = new Vector2(3f, -4f);
                var logoRt = logoImage.rectTransform;
                logoRt.pivot = Vector2.one;
                logoRt.sizeDelta = new Vector2(LogoWidth, LogoWidth * logo.rect.height / Mathf.Max(1f, logo.rect.width));
                logoRt.anchoredPosition = new Vector2(10f, -LogoTop);
                return;
            }

            var title = UIBuilder.CreateText(column, "Title", TitleText, 54, LabelKoreanColor, TextAnchor.LowerLeft);
            title.fontStyle = FontStyle.Bold;
            title.raycastTarget = false;
            title.horizontalOverflow = HorizontalWrapMode.Overflow;
            UIBuilder.AddHudShadow(title);
            PlaceRow(title.rectTransform, TitleTop, 72f);

            var subtitle = UIBuilder.CreateText(column, "Subtitle", SubtitleText, 26, AccentHoverColor, TextAnchor.UpperLeft);
            subtitle.raycastTarget = false;
            UIBuilder.AddHudShadow(subtitle);
            PlaceRow(subtitle.rectTransform, TitleTop + 80f, 40f);
        }

        /// <summary>메뉴 버튼 네 개.</summary>
        private void BuildButtons(RectTransform column)
        {
            bool hasSave = HasSaveFile();

            CreateMenuButton(column, 0, "NewGameButton", "새 게임", "NEW GAME", true, BeginNewGame);
            continueButton = CreateMenuButton(column, 1, "ContinueButton", "이어하기", "CONTINUE", hasSave, ContinueGame);

            // 슬롯을 바꾸면 이 버튼의 잠금 상태가 달라지므로 갱신할 부품의 참조를 들고 있는다.
            var buttonRt = continueButton.GetComponent<RectTransform>();
            continueBorder = buttonRt.Find("Accent").GetComponent<Image>();
            continueKoreanLabel = buttonRt.Find("Label").GetComponent<Text>();
            continueEnglishLabel = buttonRt.Find("LabelEn").GetComponent<Text>();
            continueLockIcon = CreateLockIcon(buttonRt);
            continueLockIcon.SetActive(!hasSave);

            bool hasSettings = settingsMenu != null;
            UnityEngine.Events.UnityAction openSettings = null;
            if (hasSettings)
                openSettings = settingsMenu.Open;

            CreateMenuButton(column, 2, "SettingsButton", "설정", "SETTINGS", hasSettings, openSettings);
            CreateMenuButton(column, 3, "QuitButton", "나가기", "QUIT", true, QuitGame);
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
        /// 메뉴 버튼 하나: 반투명 바탕 + 왼쪽 강조 막대(Accent) + 한글(Label) + 영문(LabelEn).
        /// 바탕의 상태색은 Button의 ColorTint가, 강조 막대는 AttachAccentGlow가 맡는다.
        /// </summary>
        private Button CreateMenuButton(RectTransform column, int index, string name, string korean, string english,
            bool interactable, UnityEngine.Events.UnityAction onClick)
        {
            var button = UIBuilder.CreateButton(column, name, korean, onClick);
            var rt = button.GetComponent<RectTransform>();
            PlaceRow(rt, ButtonsTop + index * (ButtonHeight + ButtonGap), ButtonHeight);

            // ColorTint가 흰색에 곱해지므로 실제 색은 전부 ColorBlock에 있다.
            button.GetComponent<Image>().color = Color.white;
            var colors = button.colors;
            colors.normalColor = ButtonNormalColor;
            colors.highlightedColor = ButtonHoverColor;
            colors.pressedColor = ButtonPressedColor;
            colors.selectedColor = ButtonNormalColor; // 클릭 후 계속 밝게 남아 있는 것 방지
            colors.disabledColor = ButtonLockedColor;
            colors.fadeDuration = 0.08f;
            button.colors = colors;
            button.interactable = interactable;

            var accent = UIBuilder.CreatePanel(rt, "Accent",
                anchorMin: Vector2.zero, anchorMax: new Vector2(0f, 1f),
                offsetMin: new Vector2(0f, 12f), offsetMax: new Vector2(4f, -12f),
                color: interactable ? AccentIdleColor : AccentLockedColor).GetComponent<Image>();
            accent.raycastTarget = false;

            var koreanLabel = rt.Find("Label").GetComponent<Text>();
            koreanLabel.fontSize = 28;
            koreanLabel.fontStyle = FontStyle.Bold;
            koreanLabel.alignment = TextAnchor.MiddleLeft;
            koreanLabel.color = interactable ? LabelKoreanColor : LabelKoreanLockedColor;
            koreanLabel.raycastTarget = false;
            koreanLabel.rectTransform.offsetMin = new Vector2(24f, 0f);

            var englishLabel = UIBuilder.CreateText(rt, "LabelEn", english, 15,
                interactable ? LabelEnglishColor : LabelEnglishLockedColor, TextAnchor.MiddleRight);
            englishLabel.raycastTarget = false;
            englishLabel.rectTransform.anchorMin = Vector2.zero;
            englishLabel.rectTransform.anchorMax = Vector2.one;
            englishLabel.rectTransform.offsetMin = Vector2.zero;
            englishLabel.rectTransform.offsetMax = new Vector2(-56f, 0f);

            AttachAccentGlow(button, accent);
            return button;
        }

        /// <summary>
        /// 마우스를 올리면 왼쪽 막대가 노을빛으로 켜진다. 잠긴 버튼은 반응하지 않는다.
        /// 잠금 여부는 그 순간에 다시 읽는다(슬롯을 바꾸면 이어하기의 잠금이 달라진다).
        /// </summary>
        private void AttachAccentGlow(Button button, Image accent)
        {
            var trigger = button.gameObject.AddComponent<EventTrigger>();

            var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
            enter.callback.AddListener(_ =>
            {
                if (button.interactable)
                    accent.color = AccentHoverColor;
            });
            trigger.triggers.Add(enter);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => accent.color = button.interactable ? AccentIdleColor : AccentLockedColor);
            trigger.triggers.Add(exit);
        }

        /// <summary>
        /// 잠긴 "이어하기" 버튼 오른쪽에 그림과 같은 자물쇠 표시를 그린다. 아이콘 에셋이 없으므로
        /// 몸통 1개 + 고리 3개(좌/상/우)의 작은 사각형 조합으로 만든다. 전부 raycastTarget=false다.
        /// [슬롯 3개] 만든 오브젝트를 돌려준다 - 호출부가 슬롯 상태에 따라 보였다 숨겼다 한다.
        /// </summary>
        private GameObject CreateLockIcon(RectTransform buttonRt)
        {
            var lockRoot = new GameObject("LockIcon", typeof(RectTransform));
            lockRoot.transform.SetParent(buttonRt, false);

            var lockRt = lockRoot.GetComponent<RectTransform>();
            lockRt.anchorMin = new Vector2(1f, 0.5f);
            lockRt.anchorMax = new Vector2(1f, 0.5f);
            lockRt.pivot = new Vector2(0.5f, 0.5f);
            lockRt.sizeDelta = new Vector2(18f, 23f);
            lockRt.anchoredPosition = new Vector2(-28f, 0f);

            Color lockColor = new Color(0.72f, 0.68f, 0.60f, 0.9f);

            CreateLockPart(lockRt, "Body", new Vector2(0f, 0f), new Vector2(1f, 0.55f), lockColor);
            CreateLockPart(lockRt, "ShackleLeft", new Vector2(0.22f, 0.55f), new Vector2(0.36f, 0.9f), lockColor);
            CreateLockPart(lockRt, "ShackleRight", new Vector2(0.64f, 0.55f), new Vector2(0.78f, 0.9f), lockColor);
            CreateLockPart(lockRt, "ShackleTop", new Vector2(0.22f, 0.86f), new Vector2(0.78f, 1f), lockColor);

            return lockRoot;
        }

        /// <summary>자물쇠를 이루는 작은 사각형 하나.</summary>
        private void CreateLockPart(RectTransform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Color color)
        {
            var part = UIBuilder.CreatePanel(parent, name, anchorMin, anchorMax, Vector2.zero, Vector2.zero, color);
            var image = part.GetComponent<Image>();
            image.raycastTarget = false;
        }

        /// <summary>오른쪽 아래에 실제 버전을 적는다.</summary>
        private void CreateVersionLabel(RectTransform menu)
        {
            var text = UIBuilder.CreateText(menu, "VersionText", "Version " + DisplayVersion, 14, LabelEnglishColor, TextAnchor.LowerRight);
            text.raycastTarget = false;

            var rt = text.rectTransform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(ColumnWidth, 24f);
            rt.anchoredPosition = new Vector2(-ColumnRight, 24f);
        }
    }
}
