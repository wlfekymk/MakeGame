using UnityEngine;

namespace MakeGame.UI
{
    /// <summary>
    /// 창 스킨 기준값을 한곳에 모은 표. 값 자체는 새로 지어낸 것이 아니라
    /// Docs/ArtDirection.md 4.3(폰트 4단계, 패널 테두리 흰색 알파 0.12, 강조색 남발 금지)과
    /// 기존 UIBuilder 색을 그대로 수치화한 것이다.
    ///
    /// 구조(헤더 / 구분선 / 좌우 2단 본문)는 UI Toolkit 튜토리얼
    /// gamedev-resources/ui-toolkit-pt2-inventory-design 의 레이아웃을 uGUI로 옮긴 것이다.
    /// 그 저장소의 파일·스프라이트는 하나도 가져오지 않았다(LICENSE 파일이 없고
    /// 아이콘은 제3자 KayKit 출처라 그대로 쓸 수 없다). 가져온 것은 "배치 규칙"뿐이다.
    ///
    /// 원본의 주황 강조색(#FF7C00)은 쓰지 않는다. ArtDirection 4.3이 "패널마다 다른 강조색을
    /// 넣지 않는다"로 못박았고, 우리 팔레트에서 주황(#D98C33)은 이미 "음식"을 뜻하기 때문이다.
    /// 대신 원본이 강조색으로 하던 일(칸을 색으로 구분하기)은 이미 게임에 있는
    /// UIBuilder.GetItemCategoryColor(카테고리색)로 대신한다 — 판타지 등급보다 생존 게임에
    /// 정보량이 크고, 팔레트를 하나도 늘리지 않는다.
    /// </summary>
    public static class UITheme
    {
        // ── 창 구조 ─────────────────────────────────────────────
        /// <summary>제목 줄 높이. 제목(20pt) 한 줄이 여백 포함해 들어가는 최소치.</summary>
        public const float HeaderHeight = 44f;

        /// <summary>헤더와 본문을 가르는 선 두께. 1px 이상은 두꺼워 보인다.</summary>
        public const float SeparatorThickness = 1f;

        /// <summary>본문 안쪽 여백(원본의 body padding 10에 대응, 우리 창은 조금 더 넉넉하게).</summary>
        public const float BodyPadding = 12f;

        /// <summary>오른쪽 상세 패널 폭. 아이템 이름(16pt)이 두 줄 안에 들어가는 값.</summary>
        public const float DetailPaneWidth = 248f;

        /// <summary>격자와 상세 패널 사이 간격.</summary>
        public const float PaneGap = 12f;

        /// <summary>창 테두리와 본문 사이 여백. 창 6개가 각자 14f를 박아 두던 것을 여기로 모았다.</summary>
        public const float WindowPadding = 14f;

        /// <summary>
        /// 창 위쪽이 본문에 앞서 잡아먹는 높이(헤더 + 구분선 + 본문 윗여백) = 57.
        /// 창 크기를 `const`로 계산하는 곳이 많아 메서드가 아니라 상수로 둔다.
        /// </summary>
        public const float ChromeTop = HeaderHeight + SeparatorThickness + BodyPadding;

        /// <summary>창 아래쪽 여백.</summary>
        public const float ChromeBottom = WindowPadding;

        /// <summary>창 좌우 여백 합.</summary>
        public const float ChromeWidth = WindowPadding * 2f;

        // ── 슬롯 ───────────────────────────────────────────────
        /// <summary>
        /// 아이템 칸 한 변. 인벤토리, 제작, 보관 상자가 함께 쓴다. 나란히 띄웠을 때 같은 물건이 같은 크기로 보여야 한다.
        /// </summary>
        public const float ItemSlotSize = 84f;

        /// <summary>
        /// 칸 테두리 두께. 안쪽 면(Body)을 이만큼 밀어 테두리를 드러낸다.
        /// 링 스프라이트(ui_slot_frame)의 실제 두께가 2px이라 그보다 얇게 밀면 링이 반쯤 가려진다.
        /// </summary>
        public const float SlotFrameThickness = 2f;

        /// <summary>마우스를 올렸을 때 칸이 커지는 배율(원본 USS transition 대응).</summary>
        public const float SlotHoverScale = 1.07f;

        /// <summary>호버 스케일 보간 속도. 값이 클수록 즉각적이다(0.1초 안에 도달).</summary>
        public const float SlotHoverSpeed = 16f;

        // ── 폰트 크기 4단계 (ArtDirection 4.3 고정) ──────────────
        public const int FontTitle = 20;
        public const int FontHeading = 16;
        public const int FontBody = 12;
        public const int FontButton = 16;

        // ── 색 ────────────────────────────────────────────────
        /// <summary>
        /// 버튼 바탕. 모든 버튼이 초록이면 "지금 쓰는 슬롯" 같은 **선택 표시**와 구분되지 않아
        /// 평소 버튼은 바랜 표류목 색으로 두고, 선택 표시에만 진한 색을 쓴다.
        /// </summary>
        public static readonly Color ButtonIdle = new Color(0.40f, 0.33f, 0.26f, 1f);

        /// <summary>지금 쓰는 저장 칸. 표류목 버튼 사이에서 구분되는 호박색이고 설정 화면도 같이 쓴다.</summary>
        public static readonly Color SlotInUse = new Color(0.66f, 0.42f, 0.16f, 1f);

        /// <summary>월드 위에 바로 얹히는 HUD 글자의 그림자(상자 없이도 밝은 모래 위에서 읽히게).</summary>
        public static readonly Color HudShadow = new Color(0f, 0f, 0f, 0.85f);

        /// <summary>설정 막대의 빈 부분과 찬 부분.</summary>
        public static readonly Color SliderTrack = new Color(0.20f, 0.165f, 0.125f, 1f);
        public static readonly Color SliderFill = new Color(0.72f, 0.50f, 0.22f, 1f);

        /// <summary>플레이 화면의 짧은 글자와 작은 그림 뒤에 까는 판. Linear라 이보다 옅으면 회색으로 뜬다.</summary>
        public static readonly Color HudPlate = new Color(0.05f, 0.04f, 0.03f, 0.92f);

        /// <summary>패널 구분선. 돛천 위의 짙은 나무색. Linear 색 공간에서는 옅은 흰색이 회색으로 떠 보인다.</summary>
        public static readonly Color Separator = new Color(0.36f, 0.29f, 0.21f, 1f);

        /// <summary>헤더 배경(제목 줄). 기존 UIBuilder.WindowTitleBarColor와 같은 값.</summary>
        public static readonly Color HeaderBackground = new Color(1f, 1f, 1f, 0.07f);

        /// <summary>상세 패널 배경. 본문보다 한 단계 어둡게 해 파인 칸처럼 읽히게 한다.</summary>
        public static readonly Color PaneBackground = new Color(0.082f, 0.068f, 0.055f, 0.92f);

        /// <summary>빈 칸 테두리. 있는지 없는지 겨우 보이는 정도.</summary>
        public static readonly Color SlotFrameIdle = new Color(0.62f, 0.52f, 0.38f, 0.28f);

        /// <summary>마우스를 올린 칸의 테두리.</summary>
        public static readonly Color SlotFrameHover = new Color(0.93f, 0.82f, 0.60f, 0.85f);

        /// <summary>본문 글자(뼈색).</summary>
        public static readonly Color TextPrimary = new Color(0.90f, 0.86f, 0.77f, 1f);

        /// <summary>부가 설명 글자.</summary>
        public static readonly Color TextDim = new Color(0.73f, 0.68f, 0.59f, 1f);

        /// <summary>부족·실패를 알리는 글자. Danger Red(#CC3333)는 막대와 버튼용이라 어두운 창 위의 작은 글자로는 읽기 어렵다.</summary>
        public static readonly Color DangerText = new Color(1f, 0.62f, 0.58f, 1f);

        // ── 해도(지도와 미니맵) ─────────────────────────────────
        /// <summary>종이 위의 잉크. 글자와 해안선.</summary>
        public static readonly Color ChartInk = new Color(0.16f, 0.10f, 0.06f, 1f);

        /// <summary>안 가 본 바다. 해도 그림에 곱하는 색이라 그을린 종이처럼 어두워진다.</summary>
        public static readonly Color ChartUnexplored = new Color(0.86f, 0.80f, 0.72f, 1f);

        /// <summary>가 본 바다. 어두운 종이 위에 얹는 밝은 번짐.</summary>
        public static readonly Color ChartExplored = new Color(0.93f, 0.88f, 0.72f, 1f);

        /// <summary>종이 위 글자 둘레의 밝은 테.</summary>
        public static readonly Color ChartGlow = new Color(0.93f, 0.86f, 0.70f, 0.75f);

        // ── 튜토리얼 레퍼런스에서 그대로 옮긴 값 ─────────────────
        // 출처: ui-toolkit-pt2~pt6의 ItemSlot.uss / ItemTooltip.uss (Docs/Attribution.md).
        // 위의 값들은 우리가 ArtDirection에서 정한 것이지만, 아래는 **원본 USS에 적힌 수치**를
        // 단위만 바꿔 옮긴 것이다. 손대면 원본과 달라진다는 것을 알고 손대라.

        /// <summary>드래그로 집어 든 원본 칸의 불투명도(.drag-active opacity: 0.4).</summary>
        public const float DragSourceAlpha = 0.4f;

        /// <summary>드래그한 물건을 받을 수 있는 칸의 테두리(.drop-target border-color rgb(255,224,130)).</summary>
        public static readonly Color DropTargetValid = new Color(1f, 0.878f, 0.510f, 1f);

        /// <summary>받을 수 없는 칸의 테두리(.drop-target--invalid rgb(220,70,70)).</summary>
        public static readonly Color DropTargetInvalid = new Color(0.863f, 0.275f, 0.275f, 1f);

        /// <summary>고스트(끌고 다니는 아이콘)의 불투명도. 원본은 슬롯을 그대로 복제해 띄운다.</summary>
        public const float DragGhostAlpha = 0.85f;

        /// <summary>툴팁 배경. 짙은 돛천 그림(ui_cloth)에 곱하는 색이라 흰색이다.</summary>
        public static readonly Color TooltipBackground = new Color(1f, 1f, 1f, 0.98f);

        /// <summary>툴팁 테두리 겸 툴팁 안 구분선(rgba(255,255,255,0.15)).</summary>
        public static readonly Color TooltipBorder = new Color(1f, 1f, 1f, 0.15f);

        /// <summary>툴팁 머리줄 아이콘 한 변(.tooltip-icon width/height: 48px).</summary>
        public const float TooltipIconSize = 72f;

        /// <summary>툴팁 머리줄에서 아이콘과 글자 사이 간격(.tooltip-header-text margin-left: 8px).</summary>
        public const float TooltipHeaderGap = 8f;

        /// <summary>툴팁 안쪽 여백(.padding: 8px 10px → 좌우 10, 상하 8).</summary>
        public const int TooltipPaddingX = 10;
        public const int TooltipPaddingY = 8;

        /// <summary>
        /// 칸 테두리 색을 상태로부터 정한다. 색상(hue)은 카테고리색 하나만 쓰고
        /// 상태 구분은 오직 **알파(밝기)**로 한다 — 색맹 대응과 야간 가독성을 위해
        /// 기존 슬롯 배경 4단계가 쓰던 규칙을 테두리에도 그대로 적용한 것이다.
        /// </summary>
        public static Color SlotFrame(Color categoryColor, bool filled, bool hovered, bool selected)
        {
            if (!filled) return hovered ? SlotFrameHover : SlotFrameIdle;

            float alpha = selected ? 1f : (hovered ? 0.85f : 0.45f);
            return new Color(categoryColor.r, categoryColor.g, categoryColor.b, alpha);
        }
    }
}
