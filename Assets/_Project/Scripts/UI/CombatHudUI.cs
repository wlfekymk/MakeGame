using UnityEngine;
using UnityEngine.UI;
using MakeGame.Player;
using MakeGame.Systems;

namespace MakeGame.UI
{
    /// <summary>
    /// 싸우는 동안에만 보이는 표시: 마지막으로 때린 적(또는 덤벼든 보스)의 이름과 체력, 맞은 방향,
    /// 힘을 모으는 정도, 짧은 안내 한 줄. 싸우지 않을 때는 아무것도 보이지 않는다.
    /// </summary>
    public class CombatHudUI : MonoBehaviour
    {
        private const int SortOrder = 11;
        private const float TargetSeconds = 4f;
        private const float NoticeSeconds = 1.3f;
        private const float NoticeHeight = 190f;   // 화면 가운데에서 위로
        private const float NoticeEdge = 46f;      // 아래로 비켰을 때 화면 끝에서 띄우는 거리
        private const float HurtSeconds = 0.9f;
        private const float HurtRadius = 210f;

        private static CombatHudUI instance;

        private CanvasGroup targetGroup;
        private RectTransform targetRoot;
        private Text targetName;
        private Image targetFill;
        private Image targetTrail;
        private HazardSource target;
        private BossCreature boss;
        private float targetTimer;
        private float hurtAgo = 999f;

        private Text notice;
        private RectTransform noticePlate;
        private CanvasGroup noticeGroup;
        private float noticeTimer;

        private Image hurtMark;
        private Vector3 hurtFrom;
        private float hurtTimer;

        private RectTransform chargeRoot;
        private Image chargeFill;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

        /// <summary>때린 적의 이름과 체력을 잠시 띄운다. 보스와 싸우는 중이면 보스를 계속 보여 준다.</summary>
        public static void ShowTarget(HazardSource hazard)
        {
            CombatHudUI hud = Ensure();
            if (hud.boss != null && hud.targetTimer > 0f && hazard != hud.target)
                return;
            hud.SetTarget(hazard, hazard.GetComponent<BossCreature>());
        }

        /// <summary>덤벼든 보스의 체력을 띄워 둔다. 보스가 쫓는 동안 계속 부른다.</summary>
        public static void ShowBoss(HazardSource hazard, BossCreature creature) => Ensure().SetTarget(hazard, creature);

        /// <summary>화면 가운데 위쪽에 짧은 안내를 띄운다.</summary>
        public static void ShowNotice(string message)
        {
            CombatHudUI hud = Ensure();
            hud.notice.text = message;
            hud.noticePlate.sizeDelta = new Vector2(hud.notice.preferredWidth + 48f, 44f);
            hud.noticeTimer = NoticeSeconds;
            hud.PlaceNotice();
        }

        /// <summary>이 적의 이름과 체력을 화면 위에 띄우고 있는가. 그동안은 가운데의 공격 안내를 감춰 무기와 겹치지 않게 한다.</summary>
        public static bool IsShowing(HazardSource hazard) =>
            instance != null && hazard != null && instance.target == hazard && instance.targetTimer > 0f;

        /// <summary>방금 때렸거나 맞아 싸우는 중인가. 그동안은 먹이 주기나 낚시처럼 싸움과 상관없는 안내를 감춘다.</summary>
        public static bool InFight =>
            instance != null && (instance.hurtAgo < TargetSeconds
                || instance.targetTimer > 0f && instance.target != null && instance.target.IsActive);

        /// <summary>맞은 방향을 화면 가운데 둘레에 표시한다.</summary>
        public static void ShowHurtFrom(Vector3 from)
        {
            CombatHudUI hud = Ensure();
            hud.hurtFrom = from;
            hud.hurtTimer = HurtSeconds;
            hud.hurtAgo = 0f;
        }

        /// <summary>힘을 모은 정도(0~1). 0이면 감춘다.</summary>
        public static void ShowCharge(float ratio)
        {
            if (instance == null && ratio <= 0f)
                return;
            CombatHudUI hud = Ensure();
            if (hud.chargeRoot.gameObject.activeSelf != ratio > 0f)
                hud.chargeRoot.gameObject.SetActive(ratio > 0f);
            hud.chargeFill.fillAmount = ratio;
            hud.chargeFill.color = ratio >= 1f ? new Color(1f, 0.80f, 0.36f) : UITheme.TextPrimary;
        }

        /// <summary>처음 쓸 때 만든다. 씬이 바뀌면 함께 사라지고 다음에 다시 만든다.</summary>
        private static CombatHudUI Ensure()
        {
            if (instance == null)
            {
                Canvas canvas = UIBuilder.CreateCanvas("CombatHudCanvas", SortOrder);
                instance = canvas.gameObject.AddComponent<CombatHudUI>();
                instance.Build(canvas.transform);
            }
            return instance;
        }

        private void Build(Transform canvas)
        {
            var middle = new Vector2(0.5f, 0.5f);
            var top = new Vector2(0.5f, 1f);

            // 적 이름과 체력. 출혈 경고(40~78)와 해 질 녘 예고(84~122) 아래.
            targetRoot = new GameObject("Target", typeof(RectTransform)).GetComponent<RectTransform>();
            targetRoot.SetParent(canvas, false);
            targetRoot.anchorMin = targetRoot.anchorMax = targetRoot.pivot = top;
            targetRoot.anchoredPosition = new Vector2(0f, -140f);
            targetGroup = targetRoot.gameObject.AddComponent<CanvasGroup>();
            targetGroup.alpha = 0f;
            targetGroup.blocksRaycasts = false;

            // 하늘과 구름 위에서도 읽히도록 짙은 판을 깐다.
            RectTransform backing = UIBuilder.CreateHudPlate(targetRoot, "Plate");
            backing.anchorMin = Vector2.zero;
            backing.anchorMax = Vector2.one;
            backing.offsetMin = new Vector2(-14f, -9f);
            backing.offsetMax = new Vector2(14f, 5f);

            targetName = Label(targetRoot, "Name", 20, UITheme.TextPrimary);
            Place(targetName.rectTransform, top, new Vector2(0f, -13f), new Vector2(600f, 26f));
            targetTrail = UIBuilder.CreateProgressBar(targetRoot, "Trail", new Color(0f, 0f, 0f, 0.55f), new Color(0.95f, 0.82f, 0.62f, 0.75f));
            Stretch(targetTrail.transform.parent, 30f);
            targetFill = UIBuilder.CreateProgressBar(targetRoot, "Health", Color.clear, new Color(0.74f, 0.20f, 0.16f));
            targetFill.transform.parent.GetComponent<Mask>().showMaskGraphic = false;
            targetFill.transform.parent.GetComponent<Image>().color = Color.white;    // 마스크는 투명한 그림으로는 가려지지 않는다
            Stretch(targetFill.transform.parent, 30f);

            noticePlate = UIBuilder.CreateHudPlate(canvas, "Notice");
            Place(noticePlate, middle, new Vector2(0f, NoticeHeight), new Vector2(300f, 44f));
            noticeGroup = noticePlate.gameObject.AddComponent<CanvasGroup>();
            noticeGroup.alpha = 0f;
            noticeGroup.blocksRaycasts = false;
            notice = Label(noticePlate, "Text", 24, UITheme.TextPrimary);
            Place(notice.rectTransform, middle, Vector2.zero, new Vector2(900f, 34f));

            hurtMark = UIBuilder.CreateGradient(canvas, "HurtFrom", UIBuilder.FadeBoth, Color.clear,
                middle, middle, new Vector2(-85f, -7f), new Vector2(85f, 7f));

            chargeRoot = new GameObject("Charge", typeof(RectTransform)).GetComponent<RectTransform>();
            chargeRoot.SetParent(canvas, false);
            Place(chargeRoot, middle, new Vector2(0f, -30f), new Vector2(74f, 6f));
            chargeFill = UIBuilder.CreateProgressBar(chargeRoot, "Bar", new Color(0f, 0f, 0f, 0.5f), UITheme.TextPrimary);
            Stretch(chargeFill.transform.parent, 0f);
            chargeRoot.gameObject.SetActive(false);

            foreach (Graphic graphic in GetComponentsInChildren<Graphic>(true))
                graphic.raycastTarget = false;    // 화면 가운데라 클릭을 가로채면 안 된다
        }

        private static Text Label(Transform parent, string name, int size, Color color)
        {
            Text text = UIBuilder.CreateText(parent, name, "", size, color, TextAnchor.MiddleCenter);
            UIBuilder.AddHudShadow(text);
            return text;
        }

        private static void Place(RectTransform rt, Vector2 anchor, Vector2 position, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = anchor;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
        }

        /// <summary>부모를 위에서 fromTop만큼 남기고 채운다.</summary>
        private static void Stretch(Transform child, float fromTop)
        {
            var rt = (RectTransform)child;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = new Vector2(0f, -fromTop);
        }

        private void SetTarget(HazardSource hazard, BossCreature creature)
        {
            if (hazard != target)
            {
                target = hazard;
                boss = creature;
                targetRoot.sizeDelta = creature != null ? new Vector2(560f, 42f) : new Vector2(260f, 38f);
                targetName.text = InteractionPromptUI.GetHazardDisplayName(hazard);
                targetTrail.fillAmount = Ratio();
            }
            targetTimer = TargetSeconds;
        }

        private float Ratio() => target != null && target.maxHealth > 0f ? Mathf.Clamp01(target.currentHealth / target.maxHealth) : 0f;

        private void Update()
        {
            float dt = Time.deltaTime;

            targetTimer -= dt;
            targetGroup.alpha = Mathf.MoveTowards(targetGroup.alpha, targetTimer > 0f ? 1f : 0f, dt * 4f);
            if (targetGroup.alpha > 0f)
            {
                targetFill.fillAmount = Ratio();
                targetTrail.fillAmount = Mathf.MoveTowards(targetTrail.fillAmount, targetFill.fillAmount, dt * 0.6f);
                if (target == null)
                    targetTimer = Mathf.Min(targetTimer, 0f);
                else if (!target.IsActive)
                    targetTimer = Mathf.Min(targetTimer, 1f);
            }

            noticeTimer -= dt;
            noticeGroup.alpha = Mathf.Clamp01(noticeTimer / 0.4f);
            if (noticeTimer > 0f)
                PlaceNotice();

            hurtTimer -= dt;
            hurtAgo += dt;
            float strength = Mathf.Clamp01(hurtTimer / HurtSeconds);
            hurtMark.color = new Color(0.86f, 0.16f, 0.12f, strength);
            if (strength > 0f)
                PlaceHurtMark();
        }

        /// <summary>안내 줄의 자리. 평소에는 가운데 위쪽이고, 창이 그 자리를 덮고 있으면 창이 없는 곳으로 비킨다.</summary>
        private void PlaceNotice()
        {
            Rect canvas = ((RectTransform)transform).rect;
            float bottom = NoticeEdge - canvas.height * 0.5f;
            float side = canvas.width * 0.5f - 24f - noticePlate.sizeDelta.x * 0.5f;

            if (!TryPlaceNotice(new Vector2(0f, NoticeHeight))
                && !TryPlaceNotice(new Vector2(0f, bottom))
                && !TryPlaceNotice(new Vector2(side, bottom))
                && !TryPlaceNotice(new Vector2(0f, canvas.height * 0.5f - 64f)))
                noticePlate.anchoredPosition = new Vector2(0f, NoticeHeight);
        }

        private bool TryPlaceNotice(Vector2 position)
        {
            Vector2 size = noticePlate.sizeDelta;
            if (UIBuilder.OverlapsOpenWindow(transform, new Rect(position - size * 0.5f, size)))
                return false;

            if (noticePlate.anchoredPosition != position)
                noticePlate.anchoredPosition = position;
            return true;
        }

        /// <summary>돌아보면 표시도 함께 돈다. 위쪽이 정면이다.</summary>
        private void PlaceHurtMark()
        {
            Transform player = GroundWalker.FindPlayer();
            if (player == null)
                return;
            Vector3 to = player.InverseTransformDirection(hurtFrom - player.position);
            float angle = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            Quaternion turn = Quaternion.Euler(0f, 0f, -angle);
            hurtMark.rectTransform.localRotation = turn;
            hurtMark.rectTransform.anchoredPosition = turn * Vector3.up * HurtRadius;
        }
    }
}
