using UnityEngine;
using UnityEngine.SceneManagement;
using MakeGame.Player;
using MakeGame.UI;

namespace MakeGame.Systems
{
    /// <summary>
    /// 농사를 처음 만나는 순간을 한 줄로 알려 준다. 전에는 밭이 있다는 말이 게임 어디에도 없어 지나치기 쉬웠다.
    ///  · 밭도 밭 키트도 없이 씨앗이나 고구마를 얻으면: 밭 키트를 만들 수 있다
    ///  · 밭 키트를 만들면: 놓는 키
    ///  · 작물이 다 자라면: 거둘 것이 있다(여러 칸이 이어서 익어도 간격을 두고 한 번씩)
    /// 앞의 둘은 한 번 플레이할 때 한 번씩만 뜬다. 저장하지 않는다. 밭이 하나라도 있으면 뜨지 않는다.
    /// </summary>
    public class FarmGuide : MonoBehaviour
    {
        private const float CheckSeconds = 1f;

        /// <summary>수확 안내 사이의 최소 간격(초).</summary>
        private const float RipeNoticeGap = 60f;

        private const string SweetPotatoItemName = "고구마";

        private PlayerInventory inventory;
        private float nextCheck;
        private float nextRipeNotice;
        private int ripeCount = -1;
        private bool toldKit;
        private bool toldPlace;

        /// <summary>씬이 열릴 때마다 스스로 생긴다(QuestSystem과 같은 방식).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Bootstrap()
        {
            SceneManager.sceneLoaded += (scene, mode) => new GameObject("FarmGuide").AddComponent<FarmGuide>();
        }

        private void Update()
        {
            // 타이틀, 설정, 사망 화면은 시간이 멈춰 있어 여기서 걸러진다.
            if (Time.timeScale <= 0f || Time.time < nextCheck)
                return;
            nextCheck = Time.time + CheckSeconds;

            if (inventory == null)
                inventory = FindAnyObjectByType<PlayerInventory>();
            if (inventory == null)
                return;

            NoticeRipe();
            if (FarmPlot.Active.Count == 0)
                NoticeFirstSteps();
        }

        /// <summary>밭이 없는 동안의 첫걸음 안내.</summary>
        private void NoticeFirstSteps()
        {
            if (ProgressionTracker.CountByName(inventory, FarmPlot.FarmPlotKitItemName) > 0)
            {
                if (!toldPlace)
                    SaveNoticeUI.Show("밭 키트는 G로 놓고 E로 씨앗을 심는다");
                toldPlace = true;
                return;
            }

            if (toldKit)
                return;

            if (FarmPlot.TryFindPlantableSeed(inventory, out _, out _))
                SaveNoticeUI.Show("씨앗이 있다. 밭 키트를 만들자 (제작 V)");
            else if (ProgressionTracker.CountByName(inventory, SweetPotatoItemName) > 0)
                SaveNoticeUI.Show("고구마는 밭에서 기를 수 있다 (제작 V)");
            else
                return;
            toldKit = true;
        }

        /// <summary>익은 밭이 늘었으면 알린다. 처음 셀 때(불러온 직후)는 세기만 한다.</summary>
        private void NoticeRipe()
        {
            int ripe = 0;
            string crop = "";
            var plots = FarmPlot.Active;
            for (int i = 0; i < plots.Count; i++)
            {
                if (plots[i] == null || !plots[i].IsRipe)
                    continue;
                ripe++;
                crop = plots[i].CropDisplayName;
            }

            if (ripeCount >= 0 && ripe > ripeCount && Time.time >= nextRipeNotice)
            {
                SaveNoticeUI.Show(ripe == 1 ? $"밭의 작물이 다 자랐다 ({crop})" : $"거둘 수 있는 밭이 {ripe}칸 있다");
                nextRipeNotice = Time.time + RipeNoticeGap;
            }
            ripeCount = ripe;
        }
    }
}
