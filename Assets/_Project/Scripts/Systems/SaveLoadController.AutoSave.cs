using System.IO;
using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 자동 저장. 쉼터에서 잤을 때와 다른 섬에 도착했을 때 현재 슬롯의 자동 저장 파일에 기록한다.
    ///
    /// 직접 저장(F5)한 파일은 건드리지 않는다. 슬롯마다 파일이 따로 있어서 새 게임을 시작해도 예전
    /// 진행이 사라지지 않고, F9는 계속 직접 저장한 시점으로 돌아간다. "이어하기"만 둘 중 최근 것을 쓴다.
    /// </summary>
    public partial class SaveLoadController
    {
        /// <summary>자동 저장 파일 이름 형식.</summary>
        private const string AutoSaveFileNameFormat = "makegame_autosave_slot{0}.json";

        /// <summary>요청 뒤 실제로 저장하기까지의 시간(초). 이동과 취침 처리가 끝난 상태를 담는다.</summary>
        private const float AutoSaveDelaySeconds = 1f;

        /// <summary>저장할 수 없는 상태가 이 시간(초) 이어지면 그 요청은 버린다.</summary>
        private const float AutoSaveExpireSeconds = 180f;

        /// <summary>체력이 이 비율보다 낮으면 저장하지 않는다. 곧 죽을 상태로 이어지는 것을 막는다.</summary>
        private const float AutoSaveMinHealth = 0.3f;

        /// <summary>미뤄진 요청을 다시 살피는 간격(초).</summary>
        private const float AutoSaveRetrySeconds = 0.5f;

        private static bool autoSavePending;
        private static float autoSaveAt;
        private static float autoSaveExpiresAt;

        private bool islandWatchStarted;
        private int watchedIslandId;

        /// <summary>도메인 리로드를 끈 플레이에서 이전 실행의 요청이 남지 않게 한다.</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetAutoSave()
        {
            autoSavePending = false;
        }

        /// <summary>슬롯의 자동 저장 파일 경로.</summary>
        public static string AutoSaveFilePath(int slot)
        {
            return Path.Combine(Application.persistentDataPath,
                string.Format(AutoSaveFileNameFormat, GameSettings.ClampSlot(slot)));
        }

        /// <summary>
        /// 자동 저장을 부탁한다. 배에 타고 있거나 위급하면 그 상태가 끝날 때까지 미룬다.
        /// 섬 번호(IslandTravel.currentIslandId)가 바뀌는 도착은 스스로 알아채므로 따로 부르지 않아도 된다.
        /// </summary>
        public static void RequestAutoSave()
        {
            autoSavePending = true;
            autoSaveAt = Time.time + AutoSaveDelaySeconds;
            autoSaveExpiresAt = Time.time + AutoSaveExpireSeconds;
        }

        /// <summary>직접 저장과 자동 저장 중 이어할 수 있는 최근 것을 불러온다(타이틀 "이어하기").</summary>
        public void LoadNewest()
        {
            LoadFromPath(CurrentSlot, NewestPath(CurrentSlot));
        }

        /// <summary>불러오기 직전에 부른다. 남은 요청이 방금 불러온 상태를 다시 저장하지 않게 한다.</summary>
        private void CancelAutoSave()
        {
            autoSavePending = false;
            islandWatchStarted = false;
        }

        /// <summary>섬이 바뀌었는지 보고, 미뤄 둔 저장을 할 수 있으면 한다.</summary>
        private void TickAutoSave()
        {
            if (islandTravel != null)
            {
                int islandId = islandTravel.currentIslandId;
                if (islandWatchStarted && islandId != watchedIslandId)
                    RequestAutoSave();
                watchedIslandId = islandId;
                islandWatchStarted = true;
            }

            if (!autoSavePending || Time.time < autoSaveAt)
                return;

            // 배에 타고 있는 시간은 버리는 시간에 넣지 않는다. 오래 항해해도 내리면 저장된다.
            if (IsAboardRaft())
            {
                autoSaveAt = Time.time + AutoSaveRetrySeconds;
                autoSaveExpiresAt = Time.time + AutoSaveExpireSeconds;
                return;
            }

            if (Time.time > autoSaveExpiresAt)
            {
                autoSavePending = false;
                return;
            }

            if (!CanAutoSaveNow())
            {
                autoSaveAt = Time.time + AutoSaveRetrySeconds;
                return;
            }

            autoSavePending = false;
            if (WriteSave(AutoSaveFilePath(CurrentSlot)))
                MakeGame.UI.SaveNoticeUI.Show("자동 저장했습니다.");
            else
                MakeGame.UI.SaveNoticeUI.Show("자동 저장을 하지 못했습니다. F5로 저장해 주세요.");
        }

        /// <summary>지금 상태를 저장해도 되는지. 타이틀, 사망, 엔딩, 위급, 물속에서는 미룬다.</summary>
        private bool CanAutoSaveNow()
        {
            if (survivalStats == null || survivalStats.IsDead ||
                survivalStats.health < survivalStats.maxHealth * AutoSaveMinHealth ||
                survivalStats.oxygen < SurvivalStats.MaxStatValue)
                return false;

            if (EndingChecker.Active != null && EndingChecker.Active.IsShowingEnding)
                return false;

            return !IsTitleOpen();
        }

        /// <summary>플레이어가 배에 타고 있는지. 배가 기울거나 가라앉는 중의 상태를 담지 않으려고 본다.</summary>
        private static bool IsAboardRaft()
        {
            foreach (RaftStructure raft in RaftStructure.All)
            {
                if (raft != null && raft.IsRiderAboard)
                    return true;
            }
            return false;
        }

        /// <summary>본 파일이나 백업 중 하나라도 있는지.</summary>
        private static bool FileOrBackupExists(string path)
        {
            return File.Exists(path) || File.Exists(path + ".bak");
        }

        /// <summary>읽을 수 있고 지형 판이 같은 저장인지.</summary>
        private static bool CanLoadPath(string path)
        {
            SaveData data = ReadWithBackup(path, out _);
            return data != null && IsCurrentTerrain(data);
        }

        /// <summary>
        /// 슬롯에서 이어할 파일. 이어할 수 있는 것 중 최근 것이고, 둘 다 안 되면 직접 저장한 쪽이다.
        /// </summary>
        private static string NewestPath(int slot)
        {
            string manual = SlotFilePath(slot);
            string auto = AutoSaveFilePath(slot);

            if (!FileOrBackupExists(auto))
                return manual;
            if (!FileOrBackupExists(manual))
                return auto;
            if (!CanLoadPath(auto))
                return manual;
            if (!CanLoadPath(manual))
                return auto;

            return SavedAt(auto) > SavedAt(manual) ? auto : manual;
        }

        /// <summary>저장 시각. 본 파일이 없으면 백업의 시각이다.</summary>
        private static System.DateTime SavedAt(string path)
        {
            return File.GetLastWriteTimeUtc(File.Exists(path) ? path : path + ".bak");
        }
    }
}
