using UnityEngine;
using UnityEngine.UI;

namespace MakeGame.UI
{
    /// <summary>
    /// 캔버스 배율이 바뀌면 그 안의 글자를 새 크기로 다시 그리게 한다.
    ///
    /// Text는 글자 모양을 만들 때의 배율로 굽는다. 자리와 크기가 고정된 글자는 배율만 바뀌면 다시 그리라는
    /// 신호를 받지 못할 수 있어, 작은 창에서 만든 글자가 창을 키운 뒤에도 흐리게 늘어난 채 남는다.
    /// 배율이 그대로인 프레임에는 값 하나만 비교한다. UIBuilder.CreateCanvas가 모든 캔버스에 붙인다.
    /// </summary>
    [RequireComponent(typeof(Canvas))]
    public class CanvasTextSharpener : MonoBehaviour
    {
        private Canvas canvas;
        private float shownScale;

        private void Awake()
        {
            canvas = GetComponent<Canvas>();
        }

        private void LateUpdate()
        {
            float scale = canvas.scaleFactor;
            if (Mathf.Approximately(scale, shownScale))
                return;
            shownScale = scale;

            foreach (Text label in GetComponentsInChildren<Text>(true))
                label.SetAllDirty();
        }
    }
}
