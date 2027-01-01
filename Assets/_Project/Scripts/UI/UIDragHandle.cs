using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MakeGame.UI
{
    /// <summary>
    /// 창(패널)을 마우스로 끌어 옮기는 손잡이. 제목 표시줄 같은 "잡는 곳"에 붙이고, 실제로 움직일
    /// 창(target)과 화면 경계로 쓸 캔버스(bounds)를 지정한다.
    ///
    /// EventTrigger가 아니라 인터페이스 구현을 쓰는 이유: EventTrigger는 붙은 오브젝트에서 이벤트를
    /// 가로채 상위로 올리지 않는다. 제목 표시줄 안에 닫기(X) 버튼이 들어 있으므로, 버튼 위에서 시작한
    /// 드래그도 창 이동으로 이어져야 자연스럽다. Button은 IPointerDown은 먹지만 IBeginDrag/IDrag는
    /// 구현하지 않으므로, 이 손잡이가 상위에서 드래그만 받아 처리하면 두 기능이 충돌 없이 공존한다.
    /// (그래서 잡은 지점 보정은 OnPointerDown이 아니라 OnBeginDrag를 기준으로 삼는다 - 버튼 위에서
    /// 시작하면 OnPointerDown이 이 컴포넌트까지 오지 않기 때문이다.)
    ///
    /// 전제: target은 앵커가 한 점(anchorMin == anchorMax)이고 피벗이 (0.5, 1)인 고정 크기 창이다.
    /// InventoryUI가 그렇게 만든다. 클램프 계산이 이 전제를 그대로 쓴다.
    /// </summary>
    public class UIDragHandle : MonoBehaviour, IPointerDownHandler, IBeginDragHandler, IDragHandler
    {
        /// <summary>실제로 움직일 창.</summary>
        public RectTransform target;

        /// <summary>화면 경계로 쓸 캔버스의 RectTransform.</summary>
        public RectTransform bounds;

        /// <summary>제목 표시줄 높이. 세로 클램프는 "이 높이만큼은 화면 안에 남는다"를 보장한다.</summary>
        public float handleHeight = 34f;

        /// <summary>가로로 화면 안에 반드시 남겨둘 최소 폭. 창을 완전히 화면 밖으로 밀어낼 수 없게 한다.</summary>
        public float minVisibleWidth = 96f;

        /// <summary>화면 안에 다 들어오게 맞출 때 가장자리에 남기는 여백. 나무 테두리가 창 밖으로 8px 나와 있다.</summary>
        private const float FitMargin = 8f;

        /// <summary>사용자가 끌어 놓은 자리와, 그때의 캔버스 크기.</summary>
        private struct Placement
        {
            public Vector2 position;
            public Vector2 canvasSize;
        }

        /// <summary>
        /// 창 이름별로 세션 동안 기억한 자리. 창 컴포넌트는 씬 로드마다 새로 생기므로 static이어야 한다.
        /// **사용자가 끌었을 때만** 적는다. 처음 자리까지 적으면 그 순간의 화면 크기로 계산한 값이 굳어,
        /// 화면이 좁아진 뒤에도 그 자리에 열려 창이 밖으로 나간다.
        /// </summary>
        private static readonly Dictionary<string, Placement> placements = new Dictionary<string, Placement>();

        private Func<Vector2> homePosition;
        private Action onScreenChanged;
        private Vector2 placedCanvasSize;
        private Vector2 grabOffset;

        /// <summary>
        /// 자리 기억과 화면 크기 따라가기를 켠다. 부르지 않은 창(화면을 꽉 채우는 지도)은 건드리지 않는다.
        /// </summary>
        /// <param name="home">끌어 놓은 적이 없을 때의 자리. 캔버스 크기에 따라 달라지므로 열 때마다 다시 묻는다.</param>
        /// <param name="screenChanged">열린 채 화면 크기가 바뀌어 자리를 다시 맞춘 뒤 부른다(창 높이를 화면에 맞추는 창용).</param>
        public void Remember(Func<Vector2> home, Action screenChanged = null)
        {
            homePosition = home;
            onScreenChanged = screenChanged;
        }

        /// <summary>
        /// 창을 열 때 자리를 정한다. 같은 화면 크기에서 끌어 놓은 자리면 일부가 밖에 있어도 그대로 두고,
        /// 화면 크기가 달라졌거나 처음 자리면 창 전체가 화면 안에 들어오게 맞춘다.
        /// </summary>
        public void Place()
        {
            if (target == null || bounds == null || homePosition == null)
                return;

            placedCanvasSize = bounds.rect.size;

            if (!placements.TryGetValue(target.name, out Placement saved))
                target.anchoredPosition = FitInside(homePosition());
            else if (SameSize(saved.canvasSize, placedCanvasSize))
                target.anchoredPosition = Clamp(saved.position);
            else
                target.anchoredPosition = FitInside(saved.position);
        }

        /// <summary>창이 열려 있는 동안 해상도나 창 모드가 바뀌면 자리를 다시 맞춘다(닫힌 창은 열 때 맞춘다).</summary>
        private void LateUpdate()
        {
            if (homePosition == null || bounds == null || SameSize(placedCanvasSize, bounds.rect.size))
                return;

            Place();
            onScreenChanged?.Invoke();
        }

        private static bool SameSize(Vector2 a, Vector2 b)
        {
            return Mathf.Abs(a.x - b.x) < 0.5f && Mathf.Abs(a.y - b.y) < 0.5f;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            CaptureGrabOffset(eventData);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            CaptureGrabOffset(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (target == null || bounds == null)
                return;

            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(bounds, eventData.position, eventData.pressEventCamera, out var local))
                return;

            target.anchoredPosition = Clamp(local + grabOffset);
            placements[target.name] = new Placement { position = target.anchoredPosition, canvasSize = bounds.rect.size };
        }

        /// <summary>지금 위치를 화면 안으로 다시 밀어 넣는다(창 높이가 바뀌었을 때). 기억한 자리는 건드리지 않는다.</summary>
        public void ClampNow()
        {
            if (target == null || bounds == null)
                return;

            target.anchoredPosition = Clamp(target.anchoredPosition);
        }

        private void CaptureGrabOffset(PointerEventData eventData)
        {
            if (target == null || bounds == null)
                return;

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(bounds, eventData.position, eventData.pressEventCamera, out var local))
                grabOffset = target.anchoredPosition - local;
        }

        /// <summary>
        /// 창 전체가 화면 안에 들어오는 자리로 옮긴다. 창이 화면보다 크면 제목줄이 있는 위쪽을 맞추고
        /// 가로는 가운데에 둔다.
        /// </summary>
        private Vector2 FitInside(Vector2 position)
        {
            Vector2 half = bounds.rect.size * 0.5f;
            Vector2 window = target.rect.size;

            // 피벗이 (0.5, 1)이므로 position.y는 창의 위쪽 모서리, position.x는 가로 중앙이다.
            float roomX = half.x - FitMargin - window.x * 0.5f;
            position.x = roomX > 0f ? Mathf.Clamp(position.x, -roomX, roomX) : 0f;

            float top = half.y - FitMargin;
            float lowest = -half.y + FitMargin + window.y;
            position.y = lowest < top ? Mathf.Clamp(position.y, lowest, top) : top;
            return position;
        }

        /// <summary>
        /// 창의 위치를 "제목 표시줄이 항상 화면 안에 남는" 범위로 자른다. 한 번 화면 밖으로 완전히
        /// 나가면 다시 잡을 방법이 없기 때문에, 되돌릴 수 없는 상태 자체를 만들지 않는다.
        /// </summary>
        public Vector2 Clamp(Vector2 position)
        {
            if (target == null || bounds == null)
                return position;

            Vector2 canvasSize = bounds.rect.size;
            Vector2 windowSize = target.rect.size;
            float halfWindow = windowSize.x * 0.5f;
            float visible = Mathf.Min(minVisibleWidth, windowSize.x);

            // 피벗이 (0.5, 1)이므로 position.y는 창의 위쪽 모서리, position.x는 가로 중앙이다.
            float minY = -canvasSize.y * 0.5f + handleHeight; // 제목 표시줄 아래끝이 화면 아래를 넘지 않게
            float maxY = canvasSize.y * 0.5f;                 // 위쪽 모서리가 화면 위를 넘지 않게
            float minX = -canvasSize.x * 0.5f + visible - halfWindow;
            float maxX = canvasSize.x * 0.5f - visible + halfWindow;

            position.x = Mathf.Clamp(position.x, minX, maxX);
            position.y = Mathf.Clamp(position.y, minY, maxY);
            return position;
        }
    }
}
