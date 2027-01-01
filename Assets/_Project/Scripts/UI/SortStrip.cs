using System;
using UnityEngine;
using UnityEngine.UI;

namespace MakeGame.UI
{
    /// <summary>
    /// 격자 위에 놓는 정렬 단추 줄. 기준을 모두 펼쳐 놓고 지금 쓰는 것만 밝게 칠한다.
    ///
    /// 누를 때마다 다음 기준으로 넘어가는 단추 하나로 만들지 않은 이유: 어떤 기준이 있는지 눌러 보기
    /// 전에는 알 수 없고, 원하는 기준을 지나치면 한 바퀴를 더 돌아야 한다.
    /// 고른 기준은 PlayerPrefs에 남아 게임을 다시 켜도 이어진다.
    /// </summary>
    public class SortStrip
    {
        private const float CaptionWidth = 34f;
        private const float Gap = 4f;
        private static readonly Color SelectedText = new Color(0.902f, 0.749f, 0.2f, 1f); // #E6BF33

        private readonly string prefsKey;
        private readonly Button[] buttons;
        private readonly Text[] labels;
        private readonly Action onChanged;

        /// <summary>지금 고른 기준(이름 배열의 번호).</summary>
        public int Selected { get; private set; }

        /// <summary>parent의 왼쪽 위를 기준으로 x 자리에 width 폭으로 만든다.</summary>
        public SortStrip(Transform parent, string prefsKey, string[] names, float x, float width, float height, Action onChanged)
        {
            this.prefsKey = prefsKey;
            this.onChanged = onChanged;
            buttons = new Button[names.Length];
            labels = new Text[names.Length];

            var caption = UIBuilder.CreateText(parent, "SortCaption", "정렬", UITheme.FontBody, UITheme.TextDim, TextAnchor.MiddleLeft);
            caption.raycastTarget = false;
            Place(caption.rectTransform, x, CaptionWidth, height);

            float buttonWidth = (width - CaptionWidth - Gap * (names.Length - 1)) / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                int index = i;
                var button = UIBuilder.CreateButton(parent, "Sort" + i, names[i], () => Choose(index));
                Place(button.GetComponent<RectTransform>(), x + CaptionWidth + i * (buttonWidth + Gap), buttonWidth, height);

                // 누른 단추에 초점이 남으면 점프(Space)나 Enter가 정렬을 다시 누른다.
                button.navigation = new Navigation { mode = Navigation.Mode.None };

                buttons[i] = button;
                labels[i] = button.GetComponentInChildren<Text>();
                labels[i].fontSize = UITheme.FontBody;
                labels[i].horizontalOverflow = HorizontalWrapMode.Overflow;
            }

            Selected = Mathf.Clamp(PlayerPrefs.GetInt(prefsKey, 0), 0, names.Length - 1);
            ApplyStyles();
        }

        /// <summary>알리지 않고 기준만 바꾼다(칸을 끌어 "직접"으로 넘어갈 때처럼 부르는 쪽이 이미 처리 중일 때).</summary>
        public void SetWithoutNotify(int index)
        {
            if (Selected == index)
                return;

            Selected = index;
            PlayerPrefs.SetInt(prefsKey, index);
            ApplyStyles();
        }

        private void Choose(int index)
        {
            if (Selected == index)
                return;

            SetWithoutNotify(index);
            onChanged?.Invoke();
        }

        /// <summary>고른 기준은 밝은 바탕에 금색 글자, 나머지는 어두운 바탕에 흐린 글자로 둔다.</summary>
        private void ApplyStyles()
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                bool on = i == Selected;
                buttons[i].GetComponent<Image>().color = UIBuilder.SlotHoverColor;

                var colors = buttons[i].colors;
                float idle = on ? 1f : 0.5f;
                colors.normalColor = new Color(idle, idle, idle, 1f);
                colors.selectedColor = colors.normalColor;
                colors.highlightedColor = Color.white;
                colors.pressedColor = new Color(0.45f, 0.45f, 0.45f, 1f);
                buttons[i].colors = colors;

                labels[i].color = on ? SelectedText : UITheme.TextPrimary;
            }
        }

        private static void Place(RectTransform rt, float x, float width, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(x, 0f);
        }
    }
}
