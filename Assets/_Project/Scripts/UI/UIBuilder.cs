using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace MakeGame.UI
{
    /// <summary>
    /// 런타임에 코드로 uGUI 요소(캔버스/패널/텍스트/버튼)를 만들어내는 공용 헬퍼.
    /// 이 게임의 다른 시스템들(스포너 등)처럼 씬에 미리 배치하지 않고 필요한 UI를 스스로 생성하는 방식을 위해 사용한다.
    /// </summary>
    public static class UIBuilder
    {
        // ────────────────────────────────────────────────────────────────────────
        // 창(윈도) 표준 팔레트. InventoryUI(B19)가 확립한 격자 창 표준의 색을 여기 한 곳에
        // 모아 두고, 창을 만드는 모든 화면이 같은 값을 참조한다. 창마다 색을 다시 적으면
        // 한쪽만 고쳐졌을 때 "인벤토리는 안 비치는데 제작 창은 비친다" 같은 어긋남이 생긴다.
        // ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 창 배경색. 알파 0.93은 **뒤의 HUD 글자가 비쳐 읽히지 않게** 하기 위한 값이다
        /// (ArtDirection 4.3의 0.75는 짧게 뜨는 알림/확인 패널 기준이고, 정보 밀도가 높은
        /// 창에는 부족하다 - 실기에서 격자 사이로 HUD 막대가 그대로 읽혔다).
        /// </summary>
        public static readonly Color WindowBackgroundColor = new Color(0.10f, 0.082f, 0.066f, 0.97f);

        /// <summary>제목 표시줄 배경(창 배경 위에 아주 옅게 얹는 띠).</summary>
        public static readonly Color WindowTitleBarColor = new Color(1f, 1f, 1f, 0.07f);

        // 격자 칸 배경 3단계. 색상이 아니라 **밝기**로만 구분해 색맹 대응과 야간 가독성을 함께 지킨다.
        public static readonly Color SlotEmptyColor = new Color(0.095f, 0.080f, 0.065f, 0.95f);
        public static readonly Color SlotFilledColor = new Color(0.205f, 0.170f, 0.132f, 1f);
        public static readonly Color SlotHoverColor = new Color(0.36f, 0.295f, 0.215f, 1f);

        /// <summary>Danger Red #CC3333 (ArtDirection.md 1.3).</summary>
        public static readonly Color DangerRed = new Color(0.8f, 0.2f, 0.2f, 1f);

        /// <summary>Medic Green #4FA87A (ArtDirection.md 1.1 - UI/아이콘 전용).</summary>
        public static readonly Color MedicGreen = new Color(0.31f, 0.659f, 0.478f, 1f);

        /// <summary>
        /// 화면 전체를 덮는 Screen Space Overlay 캔버스를 새로 생성한다.
        /// 씬에 EventSystem이 없으면(버튼 클릭 등 UI 입력 처리에 필요) 함께 생성한다.
        /// </summary>
        // ── 9-slice 스킨 스프라이트 ─────────────────────────────────────────────
        // 이 프로젝트에는 원래 스프라이트가 한 장도 없어서 UI가 전부 각진 사각형이었다.
        // Tools 없이 파이썬(PIL)으로 구운 둥근 모서리 9-slice 5장을 Resources/UI에 넣고
        // 여기서만 읽는다. **흰색 + 알파 모양**이라 Image.color로 어떤 색이든 입힐 수 있다.
        private static Sprite panelSprite;
        private static Sprite slotSprite;
        private static Sprite slotFrameSprite;
        private static Sprite buttonSprite;
        private static Sprite chipSprite;
        private static int spriteProbeFrame = -1;

        /// <summary>
        /// 스킨 스프라이트를 확보한다. 한 프레임에 한 번만 시도하고 **실패를 래치하지 않는다** —
        /// Resources가 아직 준비되지 않은 프레임에 한 번 실패했다고 영원히 각진 UI로 굳으면 안 된다.
        /// 스프라이트가 없으면 조용히 예전 모습(단색 사각형)으로 돌아간다.
        /// **쓰는 자리에서 부른다** - Start()에서만 채우고 다른 경로에서 읽는 구조는
        /// CompassUI에서 매 프레임 NullReferenceException을 쏟아낸 전례가 있다.
        /// </summary>
        private static void EnsureSkinSprites()
        {
            if (spriteProbeFrame == Time.frameCount)
                return;
            spriteProbeFrame = Time.frameCount;

            if (panelSprite == null) panelSprite = Resources.Load<Sprite>("UI/ui_panel");
            if (slotSprite == null) slotSprite = Resources.Load<Sprite>("UI/ui_slot");
            if (slotFrameSprite == null) slotFrameSprite = Resources.Load<Sprite>("UI/ui_slot_frame");
            if (buttonSprite == null) buttonSprite = Resources.Load<Sprite>("UI/ui_button");
            if (chipSprite == null) chipSprite = Resources.Load<Sprite>("UI/ui_chip");
        }

        /// <summary>둥근 모서리를 입힌다. 스프라이트가 없으면 아무 것도 하지 않는다(= 예전 각진 모습).</summary>
        private static void ApplySliced(Image image, Sprite sprite)
        {
            if (image == null || sprite == null)
                return;

            image.sprite = sprite;
            image.type = Image.Type.Sliced;
            // 스프라이트가 32~48px이고 모서리 여백이 10~16px이라, 배율 1이면 화면에서도
            // 그만한 픽셀 반경이 된다(칸 62px에 반경 약 10px). 창이 커져도 모서리는 안 늘어난다.
            image.pixelsPerUnitMultiplier = 1f;
        }

        /// <summary>
        /// 도메인 리로드를 끈 플레이 모드에서 static 스프라이트 참조가 이전 실행의 파괴된 객체를
        /// 들고 시작하지 않게 비운다(R1 규칙).
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetSkinSprites()
        {
            panelSprite = null;
            slotSprite = null;
            slotFrameSprite = null;
            buttonSprite = null;
            chipSprite = null;
            spriteProbeFrame = -1;
            skinSprites.Clear();
            uiFont = null;
            softGlowSprite = null;
            fadeRightSprite = null;
            fadeTailSprite = null;
            fadeBothSprite = null;
            hudCanvases.Clear();
            hudVisible = true;
        }

        // ── 무인도 재질(표류목·밧줄·돛천·해도) ────────────────────────────────
        // 그림은 Tools/ui/castaway_ui.py가 화면 px의 2배로 굽는다. 그래서 배율 2로 되돌려 쓴다.
        private const float SkinScale = 2f;
        private static readonly System.Collections.Generic.Dictionary<string, Sprite> skinSprites =
            new System.Collections.Generic.Dictionary<string, Sprite>();

        /// <summary>Resources/UI의 재질 그림을 읽는다. 실패는 기억하지 않는다(다음에 다시 찾는다).</summary>
        public static Sprite SkinSprite(string name)
        {
            Sprite sprite;
            if (skinSprites.TryGetValue(name, out sprite) && sprite != null)
                return sprite;

            sprite = Resources.Load<Sprite>("UI/" + name);
            if (sprite != null)
                skinSprites[name] = sprite;
            return sprite;
        }

        /// <summary>
        /// 이미지에 짙은 돛천을 깔고 표류목 테를 두른다. 그림이 없으면 단색 그대로 둔다.
        /// slim은 안내문처럼 작은 판에 쓰는 가는 테이고, 아니면 모서리를 밧줄로 묶은 창틀이다.
        /// </summary>
        public static void ApplyDriftwoodPanel(Image image, bool slim)
        {
            Sprite cloth = SkinSprite("ui_cloth");
            if (image == null || cloth == null)
                return;

            image.sprite = cloth;
            image.type = Image.Type.Tiled;
            image.pixelsPerUnitMultiplier = SkinScale;
            image.color = new Color(1f, 1f, 1f, slim ? 0.93f : 1f);
            AddDriftwoodFrame(image.rectTransform, slim);
        }

        /// <summary>표류목 테만 두른다(안쪽은 비어 있다). 레이아웃과 클릭에는 끼어들지 않는다.</summary>
        public static Image AddDriftwoodFrame(RectTransform target, bool slim)
        {
            Sprite sprite = SkinSprite(slim ? "ui_frame_thin" : "ui_frame");
            if (target == null || sprite == null)
                return null;

            float outset = slim ? 3f : 8f;
            var rt = CreatePanel(target, "DriftwoodFrame", Vector2.zero, Vector2.one,
                new Vector2(-outset, -outset), new Vector2(outset, outset), Color.white);
            rt.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            var frame = rt.GetComponent<Image>();
            frame.sprite = sprite;
            frame.type = Image.Type.Sliced;
            frame.fillCenter = true; // 안쪽 가장자리의 그림자까지 그린다(가운데는 투명하다)
            frame.pixelsPerUnitMultiplier = SkinScale;
            frame.raycastTarget = false;
            return frame;
        }

        /// <summary>낡은 해도 종이를 깔고 그을린 가장자리를 얹을 때 쓰는 바탕. 가장자리는 AddChartEdge로 맨 위에 얹는다.</summary>
        public static void ApplyChartPaper(Image image)
        {
            Sprite paper = SkinSprite("ui_chart");
            if (image == null || paper == null)
                return;

            image.sprite = paper;
            image.type = Image.Type.Tiled;
            image.pixelsPerUnitMultiplier = 1f;
        }

        /// <summary>해도의 그을린 가장자리. scale이 클수록 좁게 탄다.</summary>
        public static void AddChartEdge(RectTransform target, float scale)
        {
            Sprite sprite = SkinSprite("ui_chart_edge");
            if (sprite == null)
                return;

            var edge = CreatePanel(target, "ChartEdge", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.white)
                .GetComponent<Image>();
            edge.sprite = sprite;
            edge.type = Image.Type.Sliced;
            edge.pixelsPerUnitMultiplier = scale;
            edge.raycastTarget = false;
        }

        // ── 글꼴 ────────────────────────────────────────────────────────────────
        private static Font uiFont;

        /// <summary>
        /// UI 공용 글꼴. 기본 글꼴(LegacyRuntime)은 라틴 전용이라 한글만 다른 글꼴로 대체되어 한 줄 안에서
        /// 굵기와 높이가 어긋난다. 한글과 라틴이 함께 든 글꼴을 PC에서 먼저 찾고, 없으면 예전 글꼴을 쓴다.
        /// </summary>
        public static Font UIFont
        {
            get
            {
                if (uiFont == null)
                    uiFont = Font.CreateDynamicFontFromOSFont(
                        new[] { "Pretendard", "Noto Sans KR", "Malgun Gothic", "Apple SD Gothic Neo", "Arial" }, 16);
                if (uiFont == null)
                    uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                return uiFont;
            }
        }

        // ── 그라데이션 스프라이트(코드 생성, 에셋 없음) ──────────────────────────
        private static Sprite softGlowSprite;
        private static Sprite fadeRightSprite;
        private static Sprite fadeBothSprite;

        /// <summary>가운데가 진하고 가장자리로 사라지는 원형 번짐. 상자 없이 글자 뒤를 어둡게 할 때 쓴다.</summary>
        public static Sprite SoftGlow
        {
            get
            {
                if (softGlowSprite == null)
                    softGlowSprite = BuildGradient(64, 64, (u, v) =>
                    {
                        float d = Mathf.Clamp01(1f - new Vector2(u * 2f - 1f, v * 2f - 1f).magnitude);
                        return d * d * (3f - 2f * d);
                    });
                return softGlowSprite;
            }
        }

        /// <summary>왼쪽은 투명, 오른쪽으로 갈수록 진해지는 띠(타이틀 메뉴 뒤).</summary>
        public static Sprite FadeRight
        {
            get
            {
                if (fadeRightSprite == null)
                    fadeRightSprite = BuildGradient(128, 4, (u, v) => u * u * (3f - 2f * u));
                return fadeRightSprite;
            }
        }

        private static Sprite fadeTailSprite;

        /// <summary>글자가 놓이는 왼쪽 60%는 고르게 진하고 오른쪽 끝에서만 사라지는 띠(지금 할 일).</summary>
        public static Sprite FadeTail
        {
            get
            {
                if (fadeTailSprite == null)
                    fadeTailSprite = BuildGradient(128, 4, (u, v) => Mathf.SmoothStep(0f, 1f, (1f - u) / 0.4f));
                return fadeTailSprite;
            }
        }

        /// <summary>양 끝이 사라지는 가로 띠(나침반 배경).</summary>
        public static Sprite FadeBoth
        {
            get
            {
                if (fadeBothSprite == null)
                    fadeBothSprite = BuildGradient(128, 4, (u, v) => Mathf.SmoothStep(0f, 1f, Mathf.Min(u, 1f - u) * 4f));
                return fadeBothSprite;
            }
        }

        /// <summary>흰색에 알파만 있는 작은 텍스처를 만든다. 색은 Image.color로 입힌다.</summary>
        private static Sprite BuildGradient(int width, int height, System.Func<float, float, float> alphaAt)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.hideFlags = HideFlags.HideAndDontSave;

            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float alpha = alphaAt((x + 0.5f) / width, (y + 0.5f) / height);
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha) * 255f));
                }
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);

            var sprite = Sprite.Create(texture, new Rect(0f, 0f, width, height), new Vector2(0.5f, 0.5f), 100f);
            sprite.hideFlags = HideFlags.HideAndDontSave;
            return sprite;
        }

        /// <summary>장식용 그라데이션 이미지를 만든다. 클릭은 받지 않는다.</summary>
        public static Image CreateGradient(Transform parent, string name, Sprite sprite, Color color,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var image = CreatePanel(parent, name, anchorMin, anchorMax, offsetMin, offsetMax, color).GetComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>패널에 공용 둥근 모서리를 입힌다(창과 같은 반경).</summary>
        public static void ApplyRounded(Image image)
        {
            EnsureSkinSprites();
            ApplySliced(image, slotSprite);
        }

        /// <summary>
        /// 월드 위 짧은 글자 뒤에 까는 짙은 판. 밝은 모래나 구름 위에서는 그림자만으로 읽히지 않는다.
        /// </summary>
        public static RectTransform CreateHudPlate(Transform parent, string name)
        {
            var plate = CreatePanel(parent, name, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero,
                UITheme.HudPlate);
            var image = plate.GetComponent<Image>();
            ApplySliced(image, SkinSprite("ui_slot"));
            image.pixelsPerUnitMultiplier = 2f; // 낮은 판이라 모서리 반경을 절반으로 줄인다
            image.raycastTarget = false;
            return plate;
        }

        private static readonly System.Collections.Generic.List<RectTransform> windows = new System.Collections.Generic.List<RectTransform>();
        private static readonly Vector3[] corners = new Vector3[4];

        /// <summary>창틀이 창 밖으로 나오는 폭까지 넣은 여유.</summary>
        private const float WindowClearance = 16f;

        /// <summary>canvas의 좌표(가운데가 0)로 준 네모가 지금 열려 있는 창(공용 골격으로 만든 것)과 겹치는가. 화면 픽셀로 재지 않아 캔버스를 카메라로 그릴 때도 맞다.</summary>
        public static bool OverlapsOpenWindow(Transform canvas, Rect rect)
        {
            for (int i = windows.Count - 1; i >= 0; i--)
            {
                RectTransform window = windows[i];
                if (window == null)
                {
                    windows.RemoveAt(i); // 씬이 바뀌며 사라진 창
                    continue;
                }
                if (!window.gameObject.activeInHierarchy)
                    continue;

                window.GetWorldCorners(corners);
                Vector3 min = canvas.InverseTransformPoint(corners[0]);
                Vector3 max = canvas.InverseTransformPoint(corners[2]);
                if (rect.xMax > min.x - WindowClearance && rect.xMin < max.x + WindowClearance
                    && rect.yMax > min.y - WindowClearance && rect.yMin < max.y + WindowClearance)
                    return true;
            }
            return false;
        }

        /// <summary>상자 없이 월드 위에 놓이는 글자에 그림자를 붙인다.</summary>
        public static void AddHudShadow(Text text)
        {
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = UITheme.HudShadow;
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
        }

        // ── 플레이 화면 표시 숨김 ────────────────────────────────────────────────
        // 타이틀(15)보다 아래 캔버스는 전부 플레이 중 표시다. 예전에는 타이틀 그림이 화면을 덮어 가려
        // 줬지만, 타이틀 뒤에 실제 게임 장면이 보이면 HUD가 그대로 비치므로 명시적으로 끈다.
        private const int GameplayCanvasMaxOrder = 14;
        private static readonly System.Collections.Generic.List<Canvas> hudCanvases = new System.Collections.Generic.List<Canvas>();
        private static bool hudVisible = true;

        /// <summary>플레이 중 표시가 켜져 있는지. 타이틀과 오프닝 동안에는 false다.</summary>
        public static bool GameplayHudVisible => hudVisible;

        /// <summary>
        /// 플레이 중 표시(HUD, 지도, 창)를 한꺼번에 숨기거나 보인다. 숨긴 동안 새로 만들어진 캔버스도
        /// 숨은 채로 시작한다(HUD들의 Start 순서에 기대지 않는다). 오브젝트가 아니라 Canvas만 끈다.
        /// </summary>
        public static void SetGameplayHudVisible(bool visible)
        {
            hudVisible = visible;
            hudCanvases.RemoveAll(canvas => canvas == null);
            for (int i = 0; i < hudCanvases.Count; i++)
                hudCanvases[i].enabled = visible;
        }

        public static Canvas CreateCanvas(string name, int sortOrder = 0)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasTextSharpener));
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortOrder;

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            // 기본값(가로 기준)은 21:9에서 캔버스 세로가 약 800까지 줄어 할 일 창처럼 긴 창의 아래가 잘린다.
            // Expand는 어떤 비율에서도 캔버스를 1920x1080보다 작게 만들지 않는다(16:9와 16:10은 예전과 같다).
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            if (sortOrder <= GameplayCanvasMaxOrder)
            {
                hudCanvases.Add(canvas);
                canvas.enabled = hudVisible;
            }

            EnsureEventSystem();
            return canvas;
        }

        /// <summary>
        /// 씬에 EventSystem이 하나도 없으면 새로 생성한다. 버튼 클릭 등 uGUI 입력 처리에 반드시 필요하다.
        /// </summary>
        public static void EnsureEventSystem()
        {
            if (Object.FindAnyObjectByType<EventSystem>() != null)
                return;

            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        }

        /// <summary>
        /// 지정한 앵커/오프셋 범위에 단색 배경 패널(Image)을 생성한다.
        /// 개선(B4-14, ArtDirection.md 4.3): addTopBorder를 true로 주면 패널 상단에 두께 2px, 흰색
        /// 알파 12%인 얇은 선을 추가해 "이것은 카드형 패널이다"라는 시각적 신호를 준다. 기본값은
        /// false로 두어(하위 호환), 슬라이더 트랙/핸들처럼 CreatePanel을 내부 부품 조립에 재사용하는
        /// 곳이나 화면 전체를 덮는 투명/반투명 배경 오버레이(카드가 아닌 배경 그 자체)에는 실수로
        /// 테두리가 그려지지 않게 했다 - 실제 "카드형" 패널(HUD/레이더/목록/인벤토리/제작 패널 등)을
        /// 만드는 호출부에서만 명시적으로 true를 넘긴다.
        /// </summary>
        public static RectTransform CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color color, bool addTopBorder = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(parent, false);

            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;

            go.GetComponent<Image>().color = color;

            if (addTopBorder)
                CreateTopBorder(rt);

            return rt;
        }

        /// <summary>
        /// 패널 상단에 두께 2px, 색 #FFFFFF 알파 12%인 얇은 선을 하나 붙인다(ArtDirection.md 4.3).
        /// 패널마다 다른 강조색을 넣지 않고 이 값 하나로 고정해, 화면 전체의 "카드형 패널" 신호를 통일한다.
        /// </summary>
        private static void CreateTopBorder(RectTransform panelRt)
        {
            var borderGo = new GameObject("TopBorder", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            borderGo.transform.SetParent(panelRt, false);

            var borderRt = borderGo.GetComponent<RectTransform>();
            borderRt.anchorMin = new Vector2(0f, 1f);
            borderRt.anchorMax = new Vector2(1f, 1f);
            borderRt.pivot = new Vector2(0.5f, 1f);
            borderRt.sizeDelta = new Vector2(0f, 2f);
            borderRt.anchoredPosition = Vector2.zero;

            borderGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.12f);
        }

        /// <summary>
        /// 텍스트 오브젝트를 생성한다. 부모의 레이아웃 그룹 안에서 쓸 수도, 절대 위치로 배치할 수도 있다.
        /// </summary>
        public static Text CreateText(Transform parent, string name, string content, int fontSize, Color color, TextAnchor alignment)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.transform.SetParent(parent, false);

            var text = go.GetComponent<Text>();
            text.font = UIFont;
            // 한글 글꼴은 줄 높이가 기본 글꼴보다 커서, 높이를 고정해 둔 여러 줄 글이 아래를 덮지 않게 줄인다.
            text.lineSpacing = 0.88f;
            text.text = content;
            text.fontSize = fontSize;
            text.color = color;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            return text;
        }

        /// <summary>
        /// 아이템을 시각적으로 구분하기 위한 작은 정사각형 "아이콘"을 생성한다.
        /// 실제 아이콘 이미지 에셋이 없으므로, 카테고리별 색상 배경 + 아이템 이름 첫 글자로 대체 표시한다.
        /// LayoutElement가 붙어 있어 HorizontalLayoutGroup 등 레이아웃 그룹 안에서 고정 크기로 배치된다.
        /// </summary>
        public static RectTransform CreateIcon(Transform parent, string name, float size, Color backgroundColor, string letter)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);

            go.GetComponent<Image>().color = backgroundColor;

            var layoutElement = go.GetComponent<LayoutElement>();
            layoutElement.preferredWidth = size;
            layoutElement.preferredHeight = size;
            layoutElement.minWidth = size;
            layoutElement.minHeight = size;

            if (!string.IsNullOrEmpty(letter))
            {
                var label = CreateText(go.transform, "Letter", letter, Mathf.RoundToInt(size * 0.55f), Color.white, TextAnchor.MiddleCenter);
                var labelRt = label.rectTransform;
                labelRt.anchorMin = Vector2.zero;
                labelRt.anchorMax = Vector2.one;
                labelRt.offsetMin = Vector2.zero;
                labelRt.offsetMax = Vector2.zero;
            }

            return go.GetComponent<RectTransform>();
        }

        /// <summary>
        /// CreateIcon으로 만든 아이콘에 ItemData.icon 스프라이트를 적용한다.
        /// 아이템에 아이콘 이미지가 있으면 실제 그림으로 바꾸고(색은 흰색, 문자 placeholder는 숨김),
        /// 없으면 아무것도 하지 않아 CreateIcon이 만들어둔 카테고리 색상 + 문자 placeholder가 그대로 남는다.
        /// (CraftingUI처럼 한 번만 만들고 다시 갱신하지 않는 정적인 아이콘에서 사용)
        /// </summary>
        public static void ApplyItemIcon(RectTransform iconRt, MakeGame.Data.ItemData item)
        {
            if (iconRt == null || item == null || item.icon == null)
                return;

            var image = iconRt.GetComponent<Image>();
            if (image != null)
            {
                image.sprite = item.icon;
                image.color = Color.white;
                image.type = Image.Type.Simple;
                image.preserveAspect = true;
            }

            var letter = iconRt.Find("Letter");
            if (letter != null)
                letter.gameObject.SetActive(false);
        }

        /// <summary>
        /// 아이템 분류 카테고리. 인벤토리 UI의 정렬/필터 순환 순서와 아이콘 배경색 규칙이 함께 이 값을 기준으로 삼는다.
        /// 개선(#9): 이전에는 InventoryUI.GetCategory와 UIBuilder.GetItemCategoryColor가 동일한 우선순위 판정
        /// 로직을 각자 구현하고 있어, 한쪽만 고치면 조용히 어긋날 위험이 있었다. 이 열거형과 GetItemCategory를
        /// 단일 소스로 두고 양쪽 모두 이걸 참조하게 통합했다. 필터 인덱스 계산(InventoryUI의
        /// (ItemCategory)(currentFilterIndex - 1))이 정수값에 의존하므로, 각 값의 순서/번호는 절대 바꾸면 안 된다.
        /// </summary>
        public enum ItemCategory
        {
            Weapon = 0,
            Cure = 1,
            Food = 2,
            Drink = 3,
            Placeable = 4,
            Vehicle = 5,
            Material = 6,
        }

        /// <summary>
        /// 아이템 하나의 분류 카테고리를 판정한다. GetItemCategoryColor(색상 규칙)와 InventoryUI(정렬/필터)가
        /// 공통으로 사용하는 단일 판정 로직이다. item이 null인 호출은 이 프로젝트 안에서 나오지 않으므로
        /// (호출부가 미리 null 체크를 하거나 null이 아님을 보장) 방어적으로만 Material로 폴백한다.
        /// </summary>
        public static ItemCategory GetItemCategory(MakeGame.Data.ItemData item)
        {
            if (item == null)
                return ItemCategory.Material;

            if (item.isWeapon)
                return ItemCategory.Weapon;

            // 버그 수정: 붕대/부목/해독제 같은 치료 아이템이 별도 분류가 없어 전부 맨 아래
            // "일반 채집 재료"로 취급됐다. 별도 카테고리로 분리해 인벤토리 UI 카테고리 점과
            // 아이콘 배경 색이 일치하게 했다.
            if (item.curesBleeding || item.curesPoison || item.curesBrokenBone)
                return ItemCategory.Cure;

            if (item.hungerRestoreAmount > 0f)
                return ItemCategory.Food;

            if (item.thirstRestoreAmount > 0f)
                return ItemCategory.Drink;

            if (item.isPlaceable)
                return ItemCategory.Placeable;

            if (item.blockedFromLargeIslandsByCurrent)
                return ItemCategory.Vehicle;

            return ItemCategory.Material;
        }

        /// <summary>
        /// 아이템의 종류(무기/음식/음료/설치형/일반 재료)에 따라 아이콘 배경색을 정한다.
        /// 실제 아이콘 이미지가 없는 상태에서 최소한의 시각적 구분을 주기 위한 임시 규칙이다.
        /// 분류 판정 자체는 GetItemCategory에 위임하고, 여기서는 카테고리별 색상만 담당한다.
        /// </summary>
        public static Color GetItemCategoryColor(MakeGame.Data.ItemData item)
        {
            if (item == null)
                return new Color(0.5f, 0.5f, 0.5f, 1f);

            switch (GetItemCategory(item))
            {
                case ItemCategory.Weapon:
                    // 개선(ArtDirection.md 1.3): "위급/전투"를 뜻하는 빨강이 코드 곳곳에서 4종
                    // (#CC4040/#D93333/#CC1A1A/#FF2626)으로 흩어져 있던 것을 Danger Red #CC3333로 통일.
                    return new Color(0.8f, 0.2f, 0.2f, 1f); // Danger Red #CC3333: 무기

                case ItemCategory.Cure:
                    return new Color(0.31f, 0.66f, 0.48f, 1f); // 초록: 의료 아이템

                case ItemCategory.Food:
                    return new Color(0.85f, 0.55f, 0.2f, 1f); // 주황: 음식

                case ItemCategory.Drink:
                    return new Color(0.25f, 0.55f, 0.85f, 1f); // 파랑: 음료

                case ItemCategory.Placeable:
                    return new Color(0.3f, 0.7f, 0.6f, 1f); // 청록: 설치형(빌드) 아이템

                case ItemCategory.Vehicle:
                    return new Color(0.6f, 0.5f, 0.85f, 1f); // 보라: 이동 수단(고무보트 등)

                default:
                    // 품질 개선(#327): 나뭇가지~엔진부품까지 8종이 넘는 "일반 재료"가 전부 똑같은 갈색
                    // 한 가지로만 표시돼, 인벤토리/제작 UI에서 실루엣 아이콘이 아니면 재료 계열을 구분할
                    // 방법이 없었다. 재질 계열(나무/돌/금속/식물·천/기계부품)별로 색조를 살짝 나눠서
                    // IslandResourceSpawner가 월드에 심는 실제 오브젝트 색상과 동일한 기준으로 일치시켰다.
                    return GetMaterialSubCategoryColor(item.itemName);
            }
        }

        /// <summary>
        /// "일반 재료" 대분류 안에서 재질 계열별로 세분화된 색상을 반환한다. 이름에 재질 키워드가
        /// 없는 새 재료가 추가되면 기존 갈색으로 안전하게 폴백한다. IslandResourceSpawner의
        /// GetSurfaceTextureName과 동일한 재질 그룹 기준(나무/돌/금속/식물)을 그대로 따라가되
        /// 여기서는 색상만 담당한다(질감 텍스처는 스포너 쪽 책임).
        /// </summary>
        private static Color GetMaterialSubCategoryColor(string itemName)
        {
            if (string.IsNullOrEmpty(itemName))
                return new Color(0.55f, 0.45f, 0.35f, 1f); // 갈색: 기본값

            if (itemName.Contains("나뭇가지") || itemName.Contains("대나무"))
                return new Color(0.55f, 0.4f, 0.25f, 1f); // 짙은 갈색: 목재 계열

            if (itemName.Contains("돌조각") || itemName.Contains("부싯돌"))
                return new Color(0.5f, 0.5f, 0.52f, 1f); // 회색: 석재 계열

            if (itemName.Contains("금속조각") || itemName.Contains("엔진부품"))
                return new Color(0.45f, 0.5f, 0.58f, 1f); // 강청회색: 금속/기계 부품 계열

            if (itemName.Contains("야자잎") || itemName.Contains("천조각"))
                return new Color(0.58f, 0.55f, 0.3f, 1f); // 올리브: 식물/섬유 계열

            if (itemName.Contains("코코넛"))
                return new Color(0.5f, 0.38f, 0.22f, 1f); // 갈색-크림: 열매 계열

            if (itemName.Contains("부력통") || itemName.Contains("비상식량") || itemName.Contains("연료"))
                return new Color(0.35f, 0.45f, 0.4f, 1f); // 군용 카키그린: 표류 보급품 계열

            return new Color(0.55f, 0.45f, 0.35f, 1f); // 갈색: 그 외 미분류 재료 기본값
        }

        /// <summary>
        /// 체력/허기/갈증처럼 0~1 비율로 변하는 수치를 가로 막대(배경 + 채움 이미지)로 표시하는
        /// 프로그레스 바를 생성한다. 반환되는 Fill Image의 fillAmount(0~1)를 매 프레임 갱신하면
        /// 막대가 늘고 줄어드는 것처럼 보인다. HUD처럼 raw 숫자보다 한눈에 들어오는 시각 표시가
        /// 필요한 곳에서 쓴다.
        /// 퀄리티 개선: 예전엔 각진 사각형 막대라 밋밋했다. 배경에 둥근 캡슐 9-slice 스프라이트
        /// (bar_rounded)를 씌우고 Mask 컴포넌트를 달아, 안쪽 Fill 이미지가 그 캡슐 모양 그대로
        /// 잘려서 보이게 했다(Fill 자체는 Filled 타입이라 9-slice를 직접 지원하지 않기 때문).
        /// </summary>
        public static Image CreateProgressBar(Transform parent, string name, Color backgroundColor, Color fillColor)
        {
            var bgGo = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Mask));
            bgGo.transform.SetParent(parent, false);
            var bgImage = bgGo.GetComponent<Image>();
            bgImage.color = backgroundColor;

            var barSprite = Resources.Load<Sprite>("Sprites/bar_rounded");
            if (barSprite != null)
            {
                bgImage.sprite = barSprite;
                bgImage.type = Image.Type.Sliced;
            }

            var mask = bgGo.GetComponent<Mask>();
            mask.showMaskGraphic = true; // 배경(트랙)도 그대로 보이면서, 자식 Fill만 이 캡슐 모양으로 클리핑한다

            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            fillGo.transform.SetParent(bgGo.transform, false);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;

            var fillImage = fillGo.GetComponent<Image>();
            fillImage.color = fillColor;
            // ★ 스프라이트가 없으면 Unity의 Image는 type과 fillAmount를 **통째로 무시하고**
            //   사각형을 꽉 채운다(OnPopulateMesh가 sprite == null이면 곧장 기본 사각형을 그린다).
            //   그래서 이 막대들은 값을 매 프레임 정확히 계산해 넣고도 화면에서는 한 번도
            //   움직인 적이 없었다 - 생존 HUD 5줄과 격자 칸 내구도 막대가 전부 그랬다.
            //   트랙과 같은 스프라이트를 물려 Filled가 실제로 동작하게 한다.
            if (barSprite != null)
                fillImage.sprite = barSprite;
            fillImage.type = Image.Type.Filled;
            fillImage.fillMethod = Image.FillMethod.Horizontal;
            fillImage.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImage.fillAmount = 1f;

            return fillImage;
        }

        /// <summary>
        /// 클릭 시 콜백을 실행하는 버튼을 생성한다 (배경 + 가운데 정렬 라벨 텍스트 포함).
        /// 개선(B4-14, ArtDirection.md 4.3): interactable=false일 때 Unity 기본 ColorBlock이 회색
        /// disabledColor로 자동 전환하던 것을, 우리 팔레트 안에 머물도록 버튼 기본색의 알파 40%로
        /// 명시 설정했다. normal/highlighted/pressed 등 나머지 상태색은 Button 기본값(흰 배경 곱연산)을
        /// 그대로 두고 disabledColor만 바꾼다.
        /// </summary>
        public static Button CreateButton(Transform parent, string name, string label, UnityEngine.Events.UnityAction onClick)
        {
            EnsureSkinSprites();
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);

            Color baseColor = UITheme.ButtonIdle;
            var background = go.GetComponent<Image>();
            background.color = baseColor;
            ApplySliced(background, buttonSprite);

            var button = go.GetComponent<Button>();

            // [B27] **targetGraphic을 명시하지 않으면 ColorBlock이 통째로 죽는다.**
            // Selectable.targetGraphic을 채워 주는 Reset()은 에디터에서 인스펙터로 컴포넌트를 붙일 때만
            // 호출된다. 이 프로젝트의 UI는 100% 런타임 생성이라 지금까지 모든 버튼의 targetGraphic이
            // null이었고, 그래서 아래에서 정성껏 맞춰 둔 disabledColor(알파 40%)도, 마우스 오버 시
            // 밝아지는 highlighted도 **화면에 단 한 번도 나타난 적이 없다.**
            // (ui-engineer가 타이틀 화면 작업 중 발견했다. UIBuilder.cs:368의 주석은 4배치 동안 거짓말을
            //  하고 있었다 - 이 프로젝트 사고 유형 그대로다.)
            button.targetGraphic = background;
            if (onClick != null)
                button.onClick.AddListener(onClick);

            var colors = button.colors;
            // 상태색은 바탕색에 곱해진다. 기본값은 마우스를 올려도 거의 그대로라, 평소를 살짝 눌러 두고
            // 올렸을 때 원래 밝기로 켜지게 한다.
            colors.normalColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.selectedColor = colors.normalColor;
            colors.highlightedColor = Color.white;
            colors.pressedColor = new Color(0.6f, 0.6f, 0.6f, 1f);
            colors.disabledColor = new Color(0.6f, 0.6f, 0.6f, 0.4f);
            button.colors = colors;

            var labelText = CreateText(go.transform, "Label", label, 16, Color.white, TextAnchor.MiddleCenter);
            var labelRt = labelText.rectTransform;
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = Vector2.zero;
            labelRt.offsetMax = Vector2.zero;

            return button;
        }

        /// <summary>
        /// 가로형 슬라이더(배경 트랙 + 채움 + 핸들)를 생성한다. 개선(B2-13): SettingsMenuController가
        /// OnGUI의 GUI.HorizontalSlider 대신 쓸 정식 UGUI Slider가 필요해 추가했다. Unity 기본 UI 프리팹의
        /// Slider 구조(Background/Fill Area/Fill, Handle Slide Area/Handle)를 코드로 그대로 재현한다.
        /// 반환된 Slider의 value를 그대로 읽거나 onValueChanged를 구독해서 쓴다.
        /// </summary>
        public static Slider CreateSlider(Transform parent, string name, float minValue, float maxValue, float value,
            Color trackColor, Color fillColor, Color handleColor)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Slider));
            go.transform.SetParent(parent, false);

            var slider = go.GetComponent<Slider>();
            slider.minValue = minValue;
            slider.maxValue = maxValue;
            slider.wholeNumbers = false;
            slider.direction = Slider.Direction.LeftToRight;

            // 배경(트랙): 슬라이더 세로 중앙에 얇게 깔린다.
            var bgRt = CreatePanel(go.transform, "Background",
                new Vector2(0f, 0.32f), new Vector2(1f, 0.68f), Vector2.zero, Vector2.zero, trackColor);

            // Fill Area: 안쪽 여백을 살짝 두고, 그 안의 Fill을 Slider 컴포넌트가 값에 따라 자동으로 늘였다 줄인다.
            var fillAreaGo = new GameObject("Fill Area", typeof(RectTransform));
            fillAreaGo.transform.SetParent(go.transform, false);
            var fillAreaRt = fillAreaGo.GetComponent<RectTransform>();
            fillAreaRt.anchorMin = new Vector2(0f, 0.32f);
            fillAreaRt.anchorMax = new Vector2(1f, 0.68f);
            fillAreaRt.offsetMin = new Vector2(5f, 0f);
            fillAreaRt.offsetMax = new Vector2(-5f, 0f);

            var fillRt = CreatePanel(fillAreaRt, "Fill", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, fillColor);

            // Handle Slide Area: 핸들이 좌우로 오갈 수 있는 전체 폭. Handle은 고정 너비로 세로만 꽉 채운다.
            var handleAreaGo = new GameObject("Handle Slide Area", typeof(RectTransform));
            handleAreaGo.transform.SetParent(go.transform, false);
            var handleAreaRt = handleAreaGo.GetComponent<RectTransform>();
            handleAreaRt.anchorMin = Vector2.zero;
            handleAreaRt.anchorMax = Vector2.one;
            handleAreaRt.offsetMin = new Vector2(10f, 0f);
            handleAreaRt.offsetMax = new Vector2(-10f, 0f);

            var handleRt = CreatePanel(handleAreaGo.transform, "Handle",
                new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, Vector2.zero, handleColor);
            handleRt.sizeDelta = new Vector2(16f, 0f);
            handleRt.pivot = new Vector2(0.5f, 0.5f);

            slider.fillRect = fillRt;
            slider.handleRect = handleRt;
            slider.targetGraphic = handleRt.GetComponent<Image>();

            // value는 fillRect/handleRect를 다 연결한 뒤에 설정해야 슬라이더가 시각적으로도 올바른 위치에서 시작한다.
            slider.value = value;

            return slider;
        }

        // ────────────────────────────────────────────────────────────────────────
        // 창(윈도) 표준 부품
        //
        // InventoryUI(B19)가 세운 "창 UI 표준"을 다른 창(제작·퀘스트 등)이 **코드를 복사하지 않고**
        // 그대로 쓰도록 공용 팩토리로 뽑아낸 것이다. 표준의 다섯 요소 중 네 개가 여기 있다:
        //   1) 알파 0.97 어두운 패널        → CreateWindow
        //   2) 제목 표시줄 + 빨간 X 닫기    → CreateTitleBar / CreateCloseButton
        //   3) 마우스로 창 이동             → AttachDragHandle (UIDragHandle)
        //   4) 아이콘 + 우하단 개수 격자 칸 → CreateItemSlot (InventorySlotView)
        // 나머지 하나(hover 툴팁)는 ItemTooltipUI가 이미 창과 무관한 단일 인스턴스라 그대로 쓰면 된다.
        //
        // 기존 호출부에 영향이 없도록 **추가만** 했다. 기존 시그니처는 하나도 건드리지 않았다.
        // ────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 표준 창 패널을 만든다. 화면 한쪽에 못 박지 않고 **한 점 앵커 + 고정 크기**로 만들기 때문에
        /// 드래그가 anchoredPosition 하나만 움직이면 되고, UIDragHandle의 클램프 계산도 그 전제를 쓴다
        /// (pivot (0.5, 1) = position.y가 창의 위쪽 모서리).
        /// </summary>
        public static RectTransform CreateWindow(Transform parent, string name, float width, float height)
        {
            var rt = CreatePanel(parent, name,
                anchorMin: new Vector2(0.5f, 0.5f), anchorMax: new Vector2(0.5f, 0.5f),
                offsetMin: Vector2.zero, offsetMax: Vector2.zero,
                color: WindowBackgroundColor);

            rt.pivot = new Vector2(0.5f, 1f);
            rt.sizeDelta = new Vector2(width, height);

            EnsureSkinSprites();
            ApplySliced(rt.GetComponent<Image>(), panelSprite);
            ApplyDriftwoodPanel(rt.GetComponent<Image>(), slim: false);
            return rt;
        }

        /// <summary>
        /// 모든 열고 닫는 창이 공유하는 골격. 창마다 제목줄 높이·여백·닫기 버튼 자리를 따로 박아 두면
        /// 두 창을 같이 띄웠을 때 서로 다른 게임의 UI처럼 보인다(실기에서 확인된 문제). 여기 하나로 모은다.
        ///
        /// 구성(위→아래): 헤더 44 → 구분선 1 → 본문(좌우·아래 여백 14, 위 여백 12).
        /// 호출자는 **본문 크기만** 말한다 - 창 전체 크기는 여기서 여백을 더해 정한다.
        /// 본문 좌표계의 (0,0)은 본문 왼쪽 위이므로, 호출자는 더 이상 제목줄 높이를 계산에 넣지 않는다.
        /// </summary>
        public class WindowFrame
        {
            public RectTransform window;
            public RectTransform header;
            public RectTransform separator;
            public Text title;
            public Text status;      // 헤더 오른쪽 보조 정보(용량·개수·날짜 등). 기본은 빈 문자열.
            public Button close;
            public UIDragHandle drag;
            public RectTransform body;   // 자식은 전부 여기에 붙인다
        }

        /// <summary>
        /// 공용 골격 창을 만든다. bodyWidth/bodyHeight는 **본문 안쪽 크기**다.
        /// canvasRect가 null이면 드래그 손잡이를 달지 않는다(화면에 고정된 창).
        /// </summary>
        public static WindowFrame CreateSkinnedWindow(Transform parent, string name,
            float bodyWidth, float bodyHeight, string title,
            RectTransform canvasRect, UnityEngine.Events.UnityAction onClose)
        {
            var frame = new WindowFrame();

            frame.window = CreateWindow(parent, name,
                bodyWidth + UITheme.ChromeWidth,
                bodyHeight + UITheme.ChromeTop + UITheme.ChromeBottom);
            windows.Add(frame.window);

            frame.header = CreatePanel(frame.window, "Header",
                anchorMin: new Vector2(0f, 1f), anchorMax: new Vector2(1f, 1f),
                offsetMin: new Vector2(0f, -UITheme.HeaderHeight), offsetMax: Vector2.zero,
                color: UITheme.HeaderBackground);

            // 헤더에도 같은 스프라이트를 쓴다. 각진 사각형을 얹으면 창의 둥근 위쪽 모서리를
            // 헤더가 덮어 네모로 잘린다(반경이 같아야 위쪽 두 모서리가 정확히 겹친다).
            Sprite plank = SkinSprite("ui_plank");
            var headerImage = frame.header.GetComponent<Image>();
            ApplySliced(headerImage, plank != null ? plank : panelSprite);
            if (plank != null)
            {
                headerImage.color = Color.white;
                headerImage.pixelsPerUnitMultiplier = SkinScale;
                frame.header.SetAsFirstSibling(); // 창틀이 판자 위에 얹힌다
            }

            // 제목 글자는 raycastTarget을 끈다 - 드래그 입력은 헤더 자체가 받아야 한다.
            frame.title = CreateText(frame.header, "Title", title, UITheme.FontTitle, UITheme.TextPrimary, TextAnchor.MiddleLeft);
            frame.title.raycastTarget = false;
            frame.title.fontStyle = FontStyle.Bold;
            AddHudShadow(frame.title);
            frame.title.horizontalOverflow = HorizontalWrapMode.Overflow;
            frame.title.rectTransform.anchorMin = Vector2.zero;
            frame.title.rectTransform.anchorMax = Vector2.one;
            frame.title.rectTransform.offsetMin = new Vector2(UITheme.WindowPadding + 10f, 0f);
            frame.title.rectTransform.offsetMax = new Vector2(-190f, 0f);

            // 보조 정보는 제목 **옆**이다. 본문 첫 줄에 두면 창마다 다른 자리에 놓이게 된다.
            frame.status = CreateText(frame.header, "Status", "", UITheme.FontBody, UITheme.TextPrimary, TextAnchor.MiddleRight);
            frame.status.raycastTarget = false;
            frame.status.horizontalOverflow = HorizontalWrapMode.Overflow;
            var statusRt = frame.status.rectTransform;
            statusRt.anchorMin = new Vector2(1f, 0f);
            statusRt.anchorMax = new Vector2(1f, 1f);
            statusRt.pivot = new Vector2(1f, 0.5f);
            statusRt.sizeDelta = new Vector2(260f, 0f);
            statusRt.anchoredPosition = new Vector2(-56f, 0f);

            frame.close = CreateButton(frame.header, "Close", "X", onClose);
            var closeRt = frame.close.GetComponent<RectTransform>();
            closeRt.anchorMin = new Vector2(1f, 1f);
            closeRt.anchorMax = new Vector2(1f, 1f);
            closeRt.pivot = new Vector2(1f, 1f);
            closeRt.sizeDelta = new Vector2(30f, 24f);
            closeRt.anchoredPosition = new Vector2(-18f, -12f);
            var closeImage = frame.close.GetComponent<Image>();
            if (closeImage != null)
            {
                closeImage.color = new Color(0.60f, 0.22f, 0.15f, 1f); // 녹슨 붉은색
            }

            frame.separator = CreateSeparator(frame.window, "HeaderSeparator", UITheme.HeaderHeight);

            var bodyGo = new GameObject("Body", typeof(RectTransform));
            bodyGo.transform.SetParent(frame.window, false);
            frame.body = bodyGo.GetComponent<RectTransform>();
            frame.body.anchorMin = Vector2.zero;
            frame.body.anchorMax = Vector2.one;
            frame.body.pivot = new Vector2(0.5f, 1f);
            frame.body.offsetMin = new Vector2(UITheme.WindowPadding, UITheme.ChromeBottom);
            frame.body.offsetMax = new Vector2(-UITheme.WindowPadding, -UITheme.ChromeTop);

            // 창 전체가 아니라 헤더만 손잡이인 이유: 격자 칸을 클릭·우클릭하는 조작과 드래그가
            // 같은 영역에서 겹치면, 버리려고 우클릭하다 창이 딸려 움직인다.
            if (canvasRect != null)
                frame.drag = AttachDragHandle(frame.header, frame.window, canvasRect, UITheme.HeaderHeight);

            return frame;
        }

        /// <summary>
        /// 본문 오른쪽(또는 왼쪽)에 붙는 보조 단. 인벤토리의 상세 패널과 같은 재질·같은 폭 규칙을
        /// 다른 창도 쓰게 한다. 반환값의 좌표계 (0,0)은 이 단의 왼쪽 위다.
        /// </summary>
        public static RectTransform CreateSidePane(RectTransform body, string name, float width, bool onRight = true)
        {
            var pane = CreatePanel(body, name,
                anchorMin: new Vector2(onRight ? 1f : 0f, 0f),
                anchorMax: new Vector2(onRight ? 1f : 0f, 1f),
                offsetMin: Vector2.zero, offsetMax: Vector2.zero,
                color: UITheme.PaneBackground);
            pane.pivot = new Vector2(onRight ? 1f : 0f, 1f);
            pane.sizeDelta = new Vector2(width, 0f);
            pane.anchoredPosition = Vector2.zero;

            // 창은 둥근데 안쪽 단만 각지면 덧댄 것처럼 보인다. 칸과 같은 반경(8px)을 쓴다.
            EnsureSkinSprites();
            ApplySliced(pane.GetComponent<Image>(), slotSprite);
            return pane;
        }

        /// <summary>
        /// 창 위쪽에 제목 표시줄을 붙이고 그 RectTransform을 돌려준다. 제목 글자는 raycastTarget을
        /// 꺼서 드래그 입력을 가로채지 않게 한다(입력은 표시줄 자체가 받는다). 오른쪽 40px은
        /// 닫기(X) 버튼 자리로 비워 둔다.
        /// </summary>
        public static RectTransform CreateTitleBar(RectTransform window, string title, float height)
        {
            var bar = CreatePanel(window, "TitleBar",
                anchorMin: new Vector2(0f, 1f), anchorMax: new Vector2(1f, 1f),
                offsetMin: new Vector2(0f, -height), offsetMax: Vector2.zero,
                color: WindowTitleBarColor);

            var text = CreateText(bar, "Title", title, 20, Color.white, TextAnchor.MiddleLeft);
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;

            var textRt = text.rectTransform;
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(12f, 0f);
            textRt.offsetMax = new Vector2(-40f, 0f);

            return bar;
        }

        /// <summary>
        /// 제목 표시줄 우상단에 빨간 X 닫기 버튼을 붙인다. 마우스만으로 창을 닫는 유일한 확실한
        /// 수단이라 모든 창에서 같은 자리·같은 색이어야 한다. Danger Red는 "되돌릴 수 없는 행동"이
        /// 아니라 창 닫기라는 관습적 의미로 쓴다.
        /// </summary>
        public static Button CreateCloseButton(RectTransform titleBar, UnityEngine.Events.UnityAction onClick)
        {
            var close = CreateButton(titleBar, "Close", "X", onClick);

            var rt = close.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.sizeDelta = new Vector2(30f, 24f);
            rt.anchoredPosition = new Vector2(-5f, -5f);

            var image = close.GetComponent<Image>();
            if (image != null)
            {
                Color closeColor = DangerRed;
                closeColor.a = 0.75f;
                image.color = closeColor;
            }

            return close;
        }

        /// <summary>
        /// 제목 표시줄을 드래그 손잡이로 만든다. 창 전체를 잡게 하지 않는 이유: 격자 칸을 클릭·우클릭
        /// 하는 조작과 드래그가 같은 영역에서 겹치면, 조작하려다 창이 딸려 움직인다.
        /// </summary>
        public static UIDragHandle AttachDragHandle(RectTransform titleBar, RectTransform window, RectTransform canvasRect, float handleHeight)
        {
            var handle = titleBar.gameObject.AddComponent<UIDragHandle>();
            handle.target = window;
            handle.bounds = canvasRect;
            handle.handleHeight = handleHeight;
            return handle;
        }

        /// <summary>
        /// 격자 칸 하나가 들고 있는 화면 부품 묶음. 소유자(InventoryUI/CraftingUI 등)는 여기 담긴
        /// 참조만 갱신하면 되고, 칸을 그리는 계층 구조 자체는 다시 만들지 않는다.
        /// </summary>
        public class SlotVisual
        {
            public GameObject go;
            public RectTransform rect;
            public Image frame;              // 바깥 1px 테두리(칸 전체를 두르는 링)
            public Image background;         // 테두리 안쪽 면
            public Outline outline;          // 선택 테두리(꺼둔 상태로 시작)
            public Image categoryStrip;      // 왼쪽 세로 색 띠
            public Image icon;
            public Text letterLabel;         // 아이콘 스프라이트가 없을 때의 폴백(이름 첫 글자)
            public Text countLabel;          // 우하단 개수
            public GameObject durabilityBarGo;
            public Image durabilityFill;
            public InventorySlotView input;  // 들어옴/나감/좌클릭/우클릭 어댑터
            public UISlotHover hover;        // 호버 확대 연출(스케일만 담당, 색은 소유자 몫)
        }

        /// <summary>
        /// 표준 격자 칸을 만든다. 구성(아래→위): 배경 → 카테고리 색 띠 → 아이콘 → 폴백 글자 →
        /// (선택) 내구도 막대 → 개수. 개수와 내구도 막대는 둘 다 칸 아래쪽이지만 y가 겹치지 않게
        /// 띄워 둔다(막대 3~7px, 개수 8px부터).
        ///
        /// 크기는 부모 GridLayoutGroup의 cellSize가 정한다(여기서 sizeDelta를 만지지 않는다).
        /// withDurabilityBar는 도구 내구도를 보여줄 격자에서만 true로 준다 - 제작 창처럼 내구도가
        /// 의미 없는 격자에서 막대를 만들어 두면 꺼져 있어도 오브젝트만 늘어난다.
        /// </summary>
        public static SlotVisual CreateItemSlot(Transform parent, string name, bool withDurabilityBar = false)
        {
            var slot = new SlotVisual();

            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image),
                typeof(Outline), typeof(InventorySlotView), typeof(UISlotHover));
            go.transform.SetParent(parent, false);
            slot.go = go;
            slot.rect = go.GetComponent<RectTransform>();

            // 뿌리 Image는 이제 **테두리**다. 안쪽 면을 1px 작은 자식으로 덮어 링만 남긴다.
            // (스프라이트 9-slice가 없는 프로젝트라 이게 테두리를 만드는 가장 싼 방법이다.
            //  Outline 컴포넌트는 '선택' 표시 전용으로 계속 남겨 둔다 — 용도가 다르다.)
            // 뿌리가 클릭 판정을 계속 맡으므로 raycastTarget은 여기만 켜져 있다.
            EnsureSkinSprites();
            slot.frame = go.GetComponent<Image>();
            slot.frame.color = UITheme.SlotFrameIdle;
            // 링 스프라이트는 가운데가 뚫려 있어 **테두리만** 남는다. 예전에는 뿌리 이미지를
            // 꽉 찬 사각형으로 두고 1px 작은 자식으로 덮어 링을 흉내냈는데, 그 방식은
            // 자식(Body)을 끄는 순간 꽉 찬 원반이 드러나는 문제가 있었다(상세 지도에서 겪었다).
            ApplySliced(slot.frame, slotFrameSprite);

            var bodyGo = new GameObject("Body", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            bodyGo.transform.SetParent(go.transform, false);
            var bodyRt = bodyGo.GetComponent<RectTransform>();
            bodyRt.anchorMin = Vector2.zero;
            bodyRt.anchorMax = Vector2.one;
            bodyRt.offsetMin = new Vector2(UITheme.SlotFrameThickness, UITheme.SlotFrameThickness);
            bodyRt.offsetMax = new Vector2(-UITheme.SlotFrameThickness, -UITheme.SlotFrameThickness);
            slot.background = bodyGo.GetComponent<Image>();
            slot.background.raycastTarget = false;   // 클릭은 뿌리(frame)가 받는다
            slot.background.color = SlotEmptyColor;
            ApplySliced(slot.background, slotSprite);

            slot.hover = go.GetComponent<UISlotHover>();

            // 스프라이트 9-slice 없이 테두리를 만들려면 Outline이 가장 싸다(사각 이미지 복사본 4장을
            // 바깥으로 민다). useGraphicAlpha를 끄지 않으면 배경 알파 0.04가 곱해져 사실상 안 보인다.
            slot.outline = go.GetComponent<Outline>();
            slot.outline.effectColor = MedicGreen;
            slot.outline.effectDistance = new Vector2(2f, 2f);
            slot.outline.useGraphicAlpha = false;
            slot.outline.enabled = false;

            var stripGo = new GameObject("CategoryStrip", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            stripGo.transform.SetParent(go.transform, false);
            var stripRt = stripGo.GetComponent<RectTransform>();
            stripRt.anchorMin = new Vector2(0f, 0f);
            stripRt.anchorMax = new Vector2(0f, 1f);
            stripRt.pivot = new Vector2(0f, 0.5f);
            stripRt.sizeDelta = new Vector2(3f, 0f);
            stripRt.anchoredPosition = Vector2.zero;
            slot.categoryStrip = stripGo.GetComponent<Image>();
            slot.categoryStrip.raycastTarget = false;
            slot.categoryStrip.color = Color.clear;

            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            iconGo.transform.SetParent(go.transform, false);
            var iconRt = iconGo.GetComponent<RectTransform>();
            iconRt.anchorMin = Vector2.zero;
            iconRt.anchorMax = Vector2.one;
            iconRt.offsetMin = new Vector2(7f, 7f); // 왼쪽은 색 띠, 아래쪽은 막대 자리
            iconRt.offsetMax = new Vector2(-4f, -4f);
            slot.icon = iconGo.GetComponent<Image>();
            slot.icon.raycastTarget = false;
            slot.icon.preserveAspect = true;
            slot.icon.enabled = false;

            slot.letterLabel = CreateText(go.transform, "Letter", "", 20, Color.white, TextAnchor.MiddleCenter);
            slot.letterLabel.raycastTarget = false;
            var letterRt = slot.letterLabel.rectTransform;
            letterRt.anchorMin = Vector2.zero;
            letterRt.anchorMax = Vector2.one;
            letterRt.offsetMin = Vector2.zero;
            letterRt.offsetMax = Vector2.zero;
            slot.letterLabel.gameObject.SetActive(false);

            if (withDurabilityBar)
            {
                slot.durabilityFill = CreateProgressBar(go.transform, "Durability",
                    new Color(1f, 1f, 1f, 0.15f), Color.white);
                var barRt = (RectTransform)slot.durabilityFill.transform.parent;
                barRt.anchorMin = new Vector2(0f, 0f);
                barRt.anchorMax = new Vector2(1f, 0f);
                barRt.pivot = new Vector2(0.5f, 0f);
                barRt.sizeDelta = new Vector2(-10f, 4f);
                barRt.anchoredPosition = new Vector2(0f, 3f);
                slot.durabilityBarGo = barRt.gameObject;
                slot.durabilityBarGo.SetActive(false);
            }

            // 개수: 우하단. 밝은 아이콘 위에서도 읽히도록 그림자를 깐다(색을 하나 더 만들지 않는 방법).
            slot.countLabel = CreateText(go.transform, "Count", "", UITheme.FontHeading, Color.white, TextAnchor.LowerRight);
            slot.countLabel.raycastTarget = false;
            slot.countLabel.horizontalOverflow = HorizontalWrapMode.Overflow;
            var countRt = slot.countLabel.rectTransform;
            countRt.anchorMin = new Vector2(1f, 0f);
            countRt.anchorMax = new Vector2(1f, 0f);
            countRt.pivot = new Vector2(1f, 0f);
            countRt.sizeDelta = new Vector2(60f, 22f);
            countRt.anchoredPosition = new Vector2(-6f, 7f);
            // 사진 같은 그림 위에 글자가 얹히므로 그림자 한 겹으로는 묻힌다. 사방을 두른다.
            var countOutline = slot.countLabel.gameObject.AddComponent<Outline>();
            countOutline.effectColor = new Color(0f, 0f, 0f, 0.95f);
            countOutline.effectDistance = new Vector2(1.5f, -1.5f);
            slot.countLabel.gameObject.SetActive(false);

            slot.input = go.GetComponent<InventorySlotView>();

            return slot;
        }

        /// <summary>
        /// 세로 스크롤 영역. 내용이 다 보이면 막대가 저절로 숨는다. 돌려주는 ScrollRect의 content에 내용을 붙인다.
        /// 막대는 영역 오른쪽 바깥 2px 자리에 서므로 부르는 쪽이 그만큼 비워 둔다.
        /// </summary>
        public static ScrollRect CreateVerticalScroll(RectTransform parent, string name, RectTransform content, float wheelStep)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(ScrollRect));
            go.transform.SetParent(parent, false);
            var root = go.GetComponent<RectTransform>();
            root.anchorMin = new Vector2(0f, 1f);
            root.anchorMax = new Vector2(0f, 1f);
            root.pivot = new Vector2(0f, 1f);

            // 투명하지만 클릭은 받는다. 그래야 빈 곳에서도 휠과 끌기가 먹는다.
            var viewport = CreatePanel(root, "Viewport", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            var mask = viewport.gameObject.AddComponent<RectMask2D>();
            mask.padding = new Vector4(-4f, -4f, -4f, -4f); // 커서를 올린 칸은 조금 커지므로 가장자리에서 잘리지 않게 한다

            if (content == null)
                content = new GameObject("Content", typeof(RectTransform)).GetComponent<RectTransform>();
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(0f, 1f);
            content.pivot = new Vector2(0f, 1f);
            content.anchoredPosition = Vector2.zero;

            var track = CreatePanel(root, "ScrollBar", new Vector2(1f, 0f), Vector2.one,
                new Vector2(3f, 0f), new Vector2(8f, 0f), new Color(0.33f, 0.28f, 0.22f, 1f));
            var handle = CreatePanel(track, "Handle", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero,
                new Color(1f, 0.9f, 0.4f, 1f));
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.handleRect = handle;
            bar.targetGraphic = handle.GetComponent<Image>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.navigation = new Navigation { mode = Navigation.Mode.None };

            var scroll = go.GetComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = wheelStep;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            return scroll;
        }

        /// <summary>
        /// 창을 가로지르는 1px 구분선. ArtDirection 4.3의 "패널 테두리는 흰색 알파 0.12" 규칙을
        /// 창 안쪽 구획에도 그대로 쓴다. topOffset은 창 위에서부터의 거리(px).
        /// </summary>
        public static RectTransform CreateSeparator(RectTransform window, string name, float topOffset, float sideInset = 0f)
        {
            var rt = CreatePanel(window, name,
                new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(sideInset, -topOffset - UITheme.SeparatorThickness),
                new Vector2(-sideInset, -topOffset),
                UITheme.Separator);
            rt.GetComponent<Image>().raycastTarget = false;
            return rt;
        }

        /// <summary>
        /// 고정 열 수 격자 컨테이너를 만든다. 창 위쪽에서 topOffset 만큼 내려온 자리에 붙고,
        /// 높이는 ResizeGrid가 실제 칸 수에 맞춰 정한다.
        /// </summary>
        public static RectTransform CreateSlotGrid(RectTransform window, string name, int columns, float slotSize, float spacing, float topOffset)
        {
            var gridGo = new GameObject(name, typeof(RectTransform), typeof(GridLayoutGroup));
            gridGo.transform.SetParent(window, false);

            var rt = gridGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -topOffset);
            rt.sizeDelta = new Vector2(columns * slotSize + (columns - 1) * spacing, slotSize);

            var grid = gridGo.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(slotSize, slotSize);
            grid.spacing = new Vector2(spacing, spacing);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = columns;
            grid.childAlignment = TextAnchor.UpperLeft;

            return rt;
        }
    }
}
