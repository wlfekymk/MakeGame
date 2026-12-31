using UnityEngine;
using UnityEngine.UI;

namespace MakeGame.UI
{
    /// <summary>
    /// 불러오기를 거절한 이유를 화면 위쪽에 잠깐 띄우는 한 줄 안내. 처음 필요할 때 스스로 만들어지고,
    /// 문구가 사라지면 함께 없어진다. 클릭을 가로채지 않는다.
    /// </summary>
    public class SaveNoticeUI : MonoBehaviour
    {
        /// <summary>문구가 떠 있는 시간(초, 실시간).</summary>
        private const float VisibleSeconds = 4f;

        /// <summary>마지막에 서서히 사라지는 시간(초).</summary>
        private const float FadeSeconds = 0.6f;

        /// <summary>사망(20)·엔딩(21) 화면 위에서도 읽혀야 한다.</summary>
        private const int SortOrder = 22;

        private static SaveNoticeUI current;

        private CanvasGroup group;
        private Text label;
        private float remaining;

        /// <summary>문구를 띄운다. 이미 떠 있으면 내용을 바꾸고 시간을 다시 센다.</summary>
        public static void Show(string message)
        {
            if (current == null)
            {
                var canvas = UIBuilder.CreateCanvas("SaveNoticeCanvas", SortOrder);
                current = canvas.gameObject.AddComponent<SaveNoticeUI>();
                current.Build(canvas.transform);
            }

            current.label.text = message;
            current.remaining = VisibleSeconds;
            current.group.alpha = 1f;
        }

        /// <summary>어두운 띠와 글자를 만든다.</summary>
        private void Build(Transform parent)
        {
            group = gameObject.AddComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;

            var panel = UIBuilder.CreatePanel(parent, "Notice",
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero,
                UIBuilder.WindowBackgroundColor);
            panel.pivot = new Vector2(0.5f, 1f);
            panel.sizeDelta = new Vector2(520f, 48f);
            panel.anchoredPosition = new Vector2(0f, -120f);
            UIBuilder.ApplyDriftwoodPanel(panel.GetComponent<Image>(), slim: true);

            label = UIBuilder.CreateText(panel, "Label", "", UITheme.FontHeading, Color.white, TextAnchor.MiddleCenter);
            label.raycastTarget = false;
            var rt = label.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        /// <summary>시간이 지나면 흐려지다가 스스로 없앤다. 멈춘 화면(timeScale 0)에서도 흘러야 해서 실시간으로 센다.</summary>
        private void Update()
        {
            remaining -= Time.unscaledDeltaTime;
            group.alpha = Mathf.Clamp01(remaining / FadeSeconds);
            if (remaining <= 0f)
                Destroy(gameObject);
        }
    }
}
