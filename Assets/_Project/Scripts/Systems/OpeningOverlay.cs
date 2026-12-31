using UnityEngine;
using UnityEngine.UI;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 오프닝 위에 덮는 화면: 암전, 위아래 영화 띠, 눈꺼풀, 건너뛰기 안내.
    /// 오프닝이 끝난 뒤에도 남은 암전을 스스로 걷어 내고 사라진다.
    /// </summary>
    public class OpeningOverlay : MonoBehaviour
    {
        // 메뉴(15)와 설정(16)보다 위. UI 쪽 규칙상 14 이하는 타이틀 동안 숨겨지므로 그보다 커야 한다.
        private const int SortOrder = 30;
        private const float BarFraction = 0.105f; // 16:9 화면이 약 2.25:1로 보이는 높이

        private Image black;
        private Image dim;
        private RectTransform barTop;
        private RectTransform barBottom;
        private RectTransform lidTop;
        private RectTransform lidBottom;
        private Texture2D lidTexture;
        private Sprite lidSprite;
        private Text hint;
        private float bars;
        private bool closing;

        /// <summary>화면을 만들고 모두 보이지 않는 상태로 둔다.</summary>
        public static OpeningOverlay Create()
        {
            Canvas canvas = UIBuilder.CreateCanvas("OpeningOverlay", SortOrder);
            var overlay = canvas.gameObject.AddComponent<OpeningOverlay>();
            overlay.Build(canvas.transform);
            return overlay;
        }

        private void Build(Transform canvas)
        {
            dim = MakeBar(canvas, "Dim").GetComponent<Image>();
            SetDim(0f);
            BakeLid();
            lidTop = MakeLid(canvas, "LidTop", true);
            lidBottom = MakeLid(canvas, "LidBottom", false);
            barTop = MakeBar(canvas, "BarTop");
            barBottom = MakeBar(canvas, "BarBottom");
            black = MakeBar(canvas, "Black").GetComponent<Image>();
            Stretch(black.rectTransform, Vector2.zero, Vector2.one);
            SetBlack(0f);

            hint = UIBuilder.CreateText(canvas, "SkipHint", "Space  건너뛰기", 20, new Color(1f, 1f, 1f, 0f), TextAnchor.LowerRight);
            hint.raycastTarget = false;
            RectTransform rt = hint.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(1f, 0f);
            rt.sizeDelta = new Vector2(420f, 40f);
            rt.anchoredPosition = new Vector2(-48f, 34f);

            SetEyes(1f);
            SetBars(0f);
        }

        /// <summary>암전 정도(0 = 투명, 1 = 완전히 검음).</summary>
        public void SetBlack(float alpha)
        {
            black.color = new Color(0f, 0f, 0f, Mathf.Clamp01(alpha));
            black.enabled = alpha > 0.001f;
        }

        /// <summary>지금 암전 정도. 건너뛸 때 이미 검은 화면이 밝아지지 않게 한다.</summary>
        public float BlackAlpha => black.color.a;

        /// <summary>
        /// 태풍 속의 어둑함(0~1). 하늘, 안개, 바다의 색을 따로 낮추면 수평선에 이음매가 생기므로 화면 전체를 낮춘다.
        /// </summary>
        public void SetDim(float alpha)
        {
            dim.color = new Color(0.01f, 0.02f, 0.04f, Mathf.Clamp01(alpha));
            dim.enabled = alpha > 0.001f;
        }

        /// <summary>영화 띠가 내려온 정도(0~1).</summary>
        public void SetBars(float amount)
        {
            bars = Mathf.Clamp01(amount);
            float height = BarFraction * OpeningShots.Smooth(bars);
            Stretch(barTop, new Vector2(0f, 1f - height), Vector2.one);
            Stretch(barBottom, Vector2.zero, new Vector2(1f, height));
        }

        /// <summary>눈을 뜬 정도(0 = 감음, 1 = 완전히 뜸). 가장자리가 둥글고 흐린 눈꺼풀이 위아래로 움직인다.</summary>
        public void SetEyes(float open)
        {
            bool visible = open < 0.999f;
            lidTop.gameObject.SetActive(visible);
            lidBottom.gameObject.SetActive(visible);
            if (!visible)
                return;
            // 감으면 두 눈꺼풀이 겹쳐 틈이 없고, 뜨면 화면 밖으로 나간다.
            Stretch(lidTop, new Vector2(-0.1f, Mathf.Lerp(0.30f, 1.0f, open)), new Vector2(1.1f, Mathf.Lerp(1.02f, 1.72f, open)));
            Stretch(lidBottom, new Vector2(-0.1f, Mathf.Lerp(-0.02f, -0.72f, open)), new Vector2(1.1f, Mathf.Lerp(0.70f, 0.0f, open)));
        }

        /// <summary>건너뛰기 안내의 진하기.</summary>
        public void SetHint(float alpha)
        {
            hint.color = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
        }

        /// <summary>오프닝이 끝났다. 남은 암전과 띠를 걷어 내고 사라진다.</summary>
        public void CloseAndDestroy()
        {
            closing = true;
            SetHint(0f);
            SetDim(0f);
            SetEyes(1f);
        }

        private void Update()
        {
            if (!closing)
                return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            SetBlack(black.color.a - dt / 0.7f);
            SetBars(bars - dt / 0.6f);
            if (black.color.a <= 0f && bars <= 0f)
                Destroy(gameObject);
        }

        private void OnDestroy()
        {
            Destroy(lidSprite);
            Destroy(lidTexture);
        }

        private static RectTransform MakeBar(Transform parent, string name)
        {
            RectTransform rt = UIBuilder.CreatePanel(parent, name, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.black);
            rt.GetComponent<Image>().raycastTarget = false;
            return rt;
        }

        private RectTransform MakeLid(Transform parent, string name, bool top)
        {
            RectTransform rt = MakeBar(parent, name);
            var image = rt.GetComponent<Image>();
            image.sprite = lidSprite;
            image.type = Image.Type.Simple;
            if (!top)
                rt.localScale = new Vector3(1f, -1f, 1f);
            return rt;
        }

        private static void Stretch(RectTransform rt, Vector2 min, Vector2 max)
        {
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        /// <summary>위 눈꺼풀 모양을 굽는다. 아래 가장자리가 가운데에서 위로 휘고 흐릿하다.</summary>
        private void BakeLid()
        {
            const int Size = 64;
            lidTexture = new Texture2D(Size, Size, TextureFormat.RGBA32, false) { name = "MG_OpeningLid" };
            lidTexture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    float u = (x + 0.5f) / Size * 2f - 1f;
                    float v = (y + 0.5f) / Size;
                    float edge = 0.20f * (1f - u * u);
                    byte alpha = (byte)(OpeningShots.Smooth((v - edge) / 0.14f) * 255f);
                    pixels[y * Size + x] = new Color32(255, 255, 255, alpha);
                }
            }
            lidTexture.SetPixels32(pixels);
            lidTexture.Apply(false, true);
            lidSprite = Sprite.Create(lidTexture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f));
        }
    }
}
