using System.Collections.Generic;
using System.IO;
using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;
using MakeGame.Managers;

namespace MakeGame.Systems
{
    /// <summary>
    /// 게임 진행 상황을 저장/불러오기하는 시스템.
    /// SaveData를 JsonUtility로 직렬화해 Application.persistentDataPath에 파일로 기록하고,
    /// 불러올 때는 씬을 재시작하지 않고 현재 오브젝트들의 값을 저장된 상태로 되돌려 적용한다.
    /// 섬/자원/위험요소/사냥감 배치는 저장된 worldSeed로 WorldMapManager.RegenerateWorld를 호출해
    /// 저장 시점과 동일하게 다시 만들어낸다 (재현 가능).
    /// B2-15 1단계: 플레이어가 설치한 구조물(모닥불/쉼터/물 증류기)의 위치·상태를 저장·복원한다
    /// (SaveStructures/RestoreStructures 참고).
    /// B3-4/B3-5: IslandResourceSpawner/HazardSpawner/CreatureSpawner가 섬별 결정적 System.Random을
    /// 쓰도록 바뀌어(B3-3) 같은 worldSeed로 재생성하면 항상 같은 개체가 같은 자리에 나온다는 전제가
    /// 성립하게 되면서, 자원 노드의 부분/완전 채집 상태(SaveResourceNodes/RestoreResourceNodes)와
    /// 위험 요소·사냥감의 처치/포획 상태(SaveHazardsAndCreatures/RestoreHazardsAndCreatures)도
    /// 저장·복원 대상에 추가했다.
    /// [세이브 키 v2] 대조 키가 (islandIndex, spawnOrder=생성 순서 러닝 카운터)에서 (islandIndex,
    /// stableKey=Hash(섬, 종류, 종류 내 순번))로 바뀌었다(SaveData.StableSpawnKey / saveKeyVersion 참고).
    /// 옛(v1) 세이브는 로드 시 채집/처치/포획 목록만 버리고 나머지는 전부 살린다(Load의 버전 검사).
    /// [슬롯 3개] 저장 위치가 슬롯 1~3으로 늘었다. **슬롯 1은 기존 단일 세이브 파일(makegame_save.json)
    /// 그 자체**라 기존 진행이 아무 작업 없이 그대로 이어진다(SlotFilePath 주석). 파일 내용 형식은
    /// 한 글자도 바뀌지 않았고, F5/F9는 항상 "현재 슬롯"(GameSettings.SaveSlot)에 작용한다.
    /// </summary>
    public partial class SaveLoadController : MonoBehaviour
    {
        [Header("연결")]
        public Transform player;
        public SurvivalStats survivalStats;
        public PlayerSkills playerSkills;
        public PlayerInventory playerInventory;
        public AircraftRepairSystem aircraftRepair;
        public SurvivalClock survivalClock;
        public IslandTravel islandTravel;
        public WorldMapManager worldMapManager;

        [Header("설치 구조물 프리팹 (B2-15 1단계)")]
        [Tooltip("불러오기 시 저장된 모닥불을 재생성할 프리팹. ItemData(모닥불키트).placementPrefab과" +
            " 같은 프리팹을 연결해야 한다. 비워두면 저장된 모닥불을 복원하지 못하고 경고만 남긴다.")]
        public GameObject campfirePrefab;

        [Tooltip("불러오기 시 저장된 쉼터를 재생성할 프리팹. ItemData(쉼터키트).placementPrefab과" +
            " 같은 프리팹을 연결해야 한다. 비워두면 저장된 쉼터를 복원하지 못하고 경고만 남긴다.")]
        public GameObject shelterPrefab;

        [Tooltip("불러오기 시 저장된 물 증류기를 재생성할 프리팹. ItemData(물증류기키트).placementPrefab과" +
            " 같은 프리팹을 연결해야 한다. 비워두면 저장된 물 증류기를 복원하지 못하고 경고만 남긴다.")]
        public GameObject waterStillPrefab;

        [Header("단축키")]
        [Tooltip("빠른 저장 단축키. 저장되는 곳은 언제나 '현재 슬롯'이다(설정/타이틀에서 고른다).")]
        public KeyCode saveKey = KeyCode.F5;
        [Tooltip("빠른 불러오기 단축키. 불러오는 곳도 '현재 슬롯'이다.")]
        public KeyCode loadKey = KeyCode.F9;

        // ── 세이브 슬롯 3개 ──────────────────────────────────────────────────────────────────────
        //
        // [기존 세이브 호환 - 마이그레이션을 하지 않는 이유] 슬롯 1의 파일 이름을 **기존 단일 세이브
        // 파일 이름 그대로** 둔다. 그러면 이미 게임을 하던 사용자의 makegame_save.json이 아무것도
        // 옮기지 않아도 그 순간부터 "슬롯 1"로 읽힌다 - 파일을 복사·개명하는 마이그레이션 코드는
        // 도중에 죽으면 진행이 사라질 수 있는데, 이 방식은 파일을 단 한 번도 건드리지 않으므로
        // 사라질 경로 자체가 없다. .bak/.tmp 규약(WriteSaveFileSafely)도 슬롯마다 그대로 적용된다.
        //
        // 슬롯 2·3만 이름 뒤에 번호가 붙는다(makegame_save_slot2.json). 옛 빌드로 되돌아가도
        // 옛 빌드는 슬롯 1 파일만 보므로 조용히 예전처럼 동작한다.

        /// <summary>슬롯 1 = 기존 단일 세이브 파일. 이 이름은 절대 바꾸지 않는다(옛 세이브가 곧 슬롯 1이다).</summary>
        private const string SaveFileName = "makegame_save.json";

        /// <summary>슬롯 2 이상의 파일 이름 형식.</summary>
        private const string SlotFileNameFormat = "makegame_save_slot{0}.json";

        /// <summary>슬롯 개수(1 ~ SlotCount). 값의 주인은 GameSettings다 - 여기서 다시 정의하지 않는다.</summary>
        public const int SlotCount = GameSettings.SaveSlotCount;

        /// <summary>지금 F5/F9와 타이틀 "이어하기"가 쓰는 슬롯 번호. 설정/타이틀에서 바꾼다.</summary>
        public static int CurrentSlot => GameSettings.SaveSlot;

        /// <summary>슬롯의 저장 파일 전체 경로 (플랫폼별 영구 저장 폴더 아래).</summary>
        public static string SlotFilePath(int slot)
        {
            int clamped = GameSettings.ClampSlot(slot);
            string fileName = clamped <= 1 ? SaveFileName : string.Format(SlotFileNameFormat, clamped);
            return Path.Combine(Application.persistentDataPath, fileName);
        }

        /// <summary>슬롯의 직전 저장본(.bak). 본 파일이 깨졌을 때 Load가 여기로 폴백한다.</summary>
        public static string SlotBackupPath(int slot) => SlotFilePath(slot) + ".bak";

        /// <summary>
        /// 그 슬롯에 이어할 것이 있는지. 본 파일이 깨져도 .bak만 있으면 Load가 되살리므로 둘 중 하나면 참이다
        /// (Load의 폴백 경로와 같은 판정 - 타이틀의 "이어하기" 활성 여부가 이 값을 쓴다).
        /// </summary>
        public static bool SlotHasSave(int slot)
        {
            return FileOrBackupExists(SlotFilePath(slot)) || FileOrBackupExists(AutoSaveFilePath(slot));
        }

        /// <summary>이전 지형의 저장을 불러오려 할 때 플레이어에게 보여 줄 문구.</summary>
        public const string OldTerrainMessage = "이전 지형의 저장이라 이어할 수 없음";

        /// <summary>
        /// 그 슬롯의 저장을 지금 이어할 수 있는지. 읽을 수 있고 지형 판 번호가 같아야 참이다.
        /// 파일을 읽으므로 매 프레임 부르지 않는다(타이틀·설정 화면을 그릴 때만 쓴다).
        /// </summary>
        public static bool SlotCanLoad(int slot)
        {
            return CanLoadPath(SlotFilePath(slot)) || CanLoadPath(AutoSaveFilePath(slot));
        }

        /// <summary>지금 지형에서 만든 저장인지 확인한다(판 번호가 없는 옛 저장은 0이라 거짓이다).</summary>
        private static bool IsCurrentTerrain(SaveData data)
        {
            return data.terrainVersion == SaveData.CurrentTerrainVersion;
        }

        /// <summary>
        /// 슬롯의 저장을 읽는다. 본 파일이 없거나 깨졌으면 직전 저장본(.bak)을 쓴다 - 저장이 쓰다 만 채로
        /// 중단돼도 한 판이 통째로 날아가지 않게 하는 마지막 방어선이다(WriteSaveFileSafely 참고).
        /// </summary>
        private static SaveData ReadWithBackup(string path, out bool fromBackup)
        {
            SaveData data = ReadSaveData(path);
            fromBackup = data == null;
            return data ?? ReadSaveData(path + ".bak");
        }

        /// <summary>가장 최근 저장/불러오기 결과 메시지 (디버그 HUD 등에서 표시할 수 있도록 보관).</summary>
        public string lastStatusMessage = "";

        /// <summary>매 프레임 저장/불러오기 단축키 입력을 감시한다.</summary>
        private void Update()
        {
            TickAutoSave();

            bool savePressed = Input.GetKeyDown(saveKey);
            bool loadPressed = Input.GetKeyDown(loadKey);
            if ((!savePressed && !loadPressed) || IsTitleOpen())
                return;

            if (savePressed)
                Save();

            if (loadPressed)
                Load();
        }

        /// <summary>
        /// 타이틀 화면이나 새 게임 연출이 떠 있는지. 이때 저장하면 아직 시작하지 않은 새 월드가 현재
        /// 슬롯의 진행을 덮어쓰므로 단축키를 막는다. 키를 누른 순간에만 부르므로 참조를 들고 있지 않는다.
        /// </summary>
        private static bool IsTitleOpen()
        {
            var menu = FindAnyObjectByType<MakeGame.UI.MainMenuController>();
            return menu != null && menu.isMenuOpen;
        }

        /// <summary>
        /// 현재 슬롯(GameSettings.SaveSlot)에 저장한다. F5와 기존 호출부가 쓰는 진입점이다.
        /// </summary>
        public void Save()
        {
            SaveToSlot(CurrentSlot);
        }

        /// <summary>
        /// 현재 슬롯에서 직접 저장한 것을 불러온다(F9). 타이틀 "이어하기"는 자동 저장까지 보는 LoadNewest를 쓴다.
        /// </summary>
        public void Load()
        {
            // 직접 저장한 것이 없으면 자동 저장이라도 불러온다.
            if (!FileOrBackupExists(SlotFilePath(CurrentSlot)) && FileOrBackupExists(AutoSaveFilePath(CurrentSlot)))
                LoadFromPath(CurrentSlot, AutoSaveFilePath(CurrentSlot));
            else
                LoadFromSlot(CurrentSlot);
        }

        /// <summary>
        /// 현재 게임 상태(플레이어 위치, 생존 수치, 스킬, 인벤토리, 배 제작 진행, 경과 일수, 현재 섬, 엔딩 달성 여부,
        /// 월드 시드)를 SaveData로 모아 지정한 슬롯의 JSON 파일로 기록한다.
        /// **저장 내용(SaveData의 형식)은 슬롯이 생겨도 1비트도 바뀌지 않는다** - 달라지는 것은 파일 이름뿐이다.
        /// </summary>
        public void SaveToSlot(int slot)
        {
            slot = GameSettings.ClampSlot(slot);
            string path = SlotFilePath(slot);
            if (!WriteSave(path))
            {
                lastStatusMessage = $"슬롯 {slot} 저장에 실패했습니다(파일 기록 오류).";
                return;
            }

            lastStatusMessage = $"슬롯 {slot} 저장 완료 ({System.DateTime.Now:HH:mm:ss})";
            AudioManager.Instance?.PlaySaveOrLoadFeedback(); // 저장 완료 확인음
            Debug.Log($"[SaveLoadController] 게임을 저장했습니다: {path}");
        }

        /// <summary>현재 게임 상태를 모아 지정한 파일에 기록한다. 직접 저장과 자동 저장이 함께 쓴다.</summary>
        private bool WriteSave(string path)
        {
            var data = new SaveData
            {
                worldSeed = worldMapManager != null ? worldMapManager.worldSeed : 0,
                elapsedSeconds = survivalClock != null ? survivalClock.elapsedSeconds : 0f,
                currentIslandId = islandTravel != null ? islandTravel.currentIslandId : 0,
                hasCompletedFirstEnding = GameManager.Instance != null && GameManager.Instance.HasCompletedFirstEnding,
                // [세이브 키 v2] 이 파일의 채집/처치/포획 목록이 안정 키(stableKey)로 기록됐음을 표시.
                saveKeyVersion = SaveData.CurrentSaveKeyVersion,
                // [뗏목 v1] 이 파일이 해안 뗏목 시스템으로 기록됐음을 표시(옛 배 진행 필드는 없다).
                saveContentVersion = SaveData.CurrentSaveContentVersion,
                // 지형이 바뀐 뒤 이 저장을 걸러 내기 위한 번호(SaveData.terrainVersion 주석).
                terrainVersion = SaveData.CurrentTerrainVersion,
            };

            // 발견한 섬 목록을 함께 저장한다. RegenerateWorld는 섬을 처음부터 다시 만들기 때문에
            // 이 목록이 없으면 불러왔을 때 이미 가 봤던 섬도 전부 "미발견"으로 되돌아가 버린다.
            if (worldMapManager != null)
            {
                foreach (var island in worldMapManager.islands)
                {
                    if (island.isDiscovered)
                        data.discoveredIslandIds.Add(island.islandId);
                }
            }

            // [카토그래피] 지도에 남긴 섬 표식을 함께 저장한다. 발견 목록과 완전히 같은 이유다 -
            // RegenerateWorld가 IslandInstance를 전부 새로 만들기 때문에, 따로 적어 두지 않으면
            // 불러오기 한 번에 표식이 통째로 사라진다. 표식이 없는 섬은 항목을 만들지 않으므로
            // (MinimapUI.WriteMarksTo) 섬이 50개여도 실제로 표시한 몇 개만 파일에 실린다.
            MakeGame.UI.MinimapUI.WriteMarksTo(data.islandMarks);

            if (player != null)
            {
                data.playerX = player.position.x;
                data.playerY = player.position.y;
                data.playerZ = player.position.z;
                data.playerRotY = player.eulerAngles.y;
            }

            if (survivalStats != null)
            {
                data.health = survivalStats.health;
                data.maxHealth = survivalStats.maxHealth;
                data.hunger = survivalStats.hunger;
                data.thirst = survivalStats.thirst;
                data.sunstroke = survivalStats.sunstroke;
                data.oxygen = survivalStats.oxygen;
                data.isPoisoned = survivalStats.isPoisoned;
                data.isBleeding = survivalStats.isBleeding;
                data.poisonSecondsRemaining = survivalStats.PoisonSecondsRemaining;
                data.bleedingSecondsRemaining = survivalStats.BleedingSecondsRemaining;
                data.hasBrokenBone = survivalStats.hasBrokenBone;
            }

            if (playerSkills != null)
            {
                foreach (var skill in playerSkills.skills)
                    data.skills.Add(new SkillSaveEntry { type = skill.type, level = skill.level, experience = skill.experience });
            }

            if (playerInventory != null)
            {
                // 스택 단위로 접어 기록한다(정착 배치 3). 야자잎 42개가 42줄이 아니라 3줄이 된다.
                // 한 스택 안의 remainingUses가 대표값 하나로 접혀도 정보가 사라지지 않는 이유:
                // 스택으로 묶이는 것은 ItemData.IsStackable(maxUses <= 1)뿐이고, 이들은 인벤토리에
                // 있는 동안 remainingUses가 항상 같은 값이다(무제한 -1 또는 1회용 1). 내구도가 닳는
                // 도구(창/손도끼/라이터)는 스택되지 않아 인스턴스마다 한 줄씩 그대로 기록된다.
                foreach (var stack in playerInventory.GetStacks())
                {
                    if (stack.data == null)
                        continue;
                    data.inventory.Add(new InventorySaveEntry
                    {
                        itemName = stack.data.itemName,
                        remainingUses = stack.RemainingUses,
                        count = stack.count,
                        // [식량 루프] 한 칸의 부패 경과는 **그 칸에서 가장 오래된 것**의 값을 적는다
                        // (스택 신선도의 정의 자체가 그것이다 - InventoryStack.oldest 주석).
                        // 부패 대상이 아닌 아이템은 나이가 늘지 않으므로 항상 0이 나간다.
                        spoilAgeSeconds = stack.oldest != null ? stack.oldest.spoilAgeSeconds : 0f,
                    });
                }
            }

            // [자유 배치 v3] 뗏목 목록. 이제 뗏목은 여러 대이고 자리도 플레이어가 정하므로,
            // **위치·방향까지** 저장하지 않으면 불러올 때 통째로 사라진다.
            //
            // 좌표는 transform.position이 아니라 AnchorPosition을 쓴다 - 그쪽에는 그 프레임의 파도
            // 흔들림이 섞여 있어 저장/불러오기를 반복할 때마다 뗏목이 조금씩 위아래로 옮겨 앉는다.
            data.rafts.Clear();

            var rafts = RaftStructure.All;
            for (int i = 0; i < rafts.Count; i++)
            {
                RaftStructure raft = rafts[i];
                if (raft == null)
                    continue;

                // ★ 아직 자리를 못 잡은 뗏목은 저장하지 않는다. 그런 뗏목은 원점에 서 있고
                //   (섬 지형이 만들어지기를 기다리는 중이다), 그 좌표를 저장하면 불러올 때
                //   PlaceAt이 원점에서 정박을 확정해 버려 말뚝 표시가 월드 원점에 영구히 박힌다.
                if (!raft.IsPlaced)
                    continue;

                Vector3 anchor = raft.AnchorPosition;
                var entry = new RaftSaveEntry
                {
                    posX = anchor.x,
                    posY = anchor.y,
                    posZ = anchor.z,
                    yaw = raft.AnchorYaw,
                    baseTileCount = raft.BaseTileCount,
                    installedParts = (int)raft.InstalledParts,

                    // [뗏목 v4] 갑판 위 건축 조각이 소속을 되찾는 열쇠. 조각 저장(buildStructureJson)
                    // 보다 반드시 먼저 기록돼야 하는 값은 아니지만, 같은 세이브 안에서 짝이 맞아야 한다.
                    raftId = raft.RaftId,
                    capsized = raft.Sailing != null && raft.Sailing.Capsized,
                };

                raft.WriteBaseTileCodes(entry.baseTiles);
                data.rafts.Add(entry);
            }

            // [B25] 건축 조각. BuildingSystem은 RuntimeInitializeOnLoadMethod로 스스로 생기므로
            // 씬 배선이 없다 - Instance로만 접근한다. 아무것도 안 지었으면 ""가 저장된다.
            data.buildStructureJson = BuildingSystem.Instance != null
                ? BuildingSystem.Instance.SerializeToJson()
                : "";

            // [배치 39] 보관 상자. 조각 JSON과 달리 등급·내용물까지 실어야 해서 별도 목록으로 나간다
            // (SaveData.storageChests). BuildingSystem이 없으면 목록은 비어 있는 채로 저장된다.
            if (BuildingSystem.Instance != null)
                BuildingSystem.Instance.SerializeChests(data.storageChests);

            if (aircraftRepair != null)
            {
                data.aircraftRepairComplete = aircraftRepair.isRepairComplete;

                foreach (var entry in aircraftRepair.collectedMaterials)
                {
                    if (entry.item == null)
                        continue;
                    data.aircraftCollectedMaterials.Add(new ItemCountEntry { itemName = entry.item.itemName, count = entry.quantity });
                }
            }

            SaveStructures(data);
            SaveSmokers(data); // [식량 루프] 훈연기는 StructureType을 늘리지 않으려고 별도 목록으로 나간다.
            SaveFarmPlots(data); // [농사] 밭도 같은 이유로 별도 목록이다(SaveData.farmPlots 주석 참고).
            SaveFieldObjects(data);
            SaveResourceNodes(data);
            SaveHazardsAndCreatures(data);
            SaveBossProgress(data);

            // [목표 안내] 완료 기록. 없으면 손도끼가 닳은 뒤 불러왔을 때 첫 목표로 되돌아간다.
            if (QuestSystem.Instance != null)
                QuestSystem.Instance.WriteCompletedTo(data.completedQuestIds);

            // [엔딩] 본 엔딩. 없으면 불러올 때마다 조건이 차 있는 엔딩이 다시 나온다.
            if (EndingChecker.Active != null)
                data.seenEndings = EndingChecker.Active.SeenEndings;

            if (PetSystem.Instance != null)
                PetSystem.Instance.WriteTo(data.pets);

            string json = JsonUtility.ToJson(data, true);
            return WriteSaveFileSafely(json, path);
        }

        /// <summary>
        /// 저장 파일을 "임시 파일에 전부 쓰고 → 기존 파일을 .bak으로 물린 뒤 → 임시 파일의 이름을 바꾼다"
        /// 순서로 기록한다. 성공하면 true.
        /// 예전에는 File.WriteAllText가 기존 파일을 먼저 잘라내고 그 자리에 바로 썼기 때문에, 쓰는 도중에
        /// 게임이 죽거나(크래시/강제 종료) 디스크가 꽉 차면 하나뿐인 세이브 파일이 반쯤 잘린 채 남아
        /// 그 판이 통째로 사라졌다. 이 순서라면 어느 순간에 멈추더라도 본 파일 또는 .bak 중
        /// 최소 한 쪽은 항상 온전한 파일이다(Load가 본 파일 → .bak 순으로 시도한다).
        /// [세이브 호환성] 파일의 "내용" 형식은 1비트도 바뀌지 않는다 - 기존 makegame_save.json을 그대로
        /// 읽고 그대로 쓴다. 늘어나는 것은 옆에 생기는 .bak/.tmp 파일뿐이다.
        /// </summary>
        private static bool WriteSaveFileSafely(string json, string savePath)
        {
            // 슬롯마다 본 파일 / .tmp / .bak 세 짝이 따로 존재한다. 규약 자체는 한 글자도 바뀌지 않았고,
            // 대상 경로만 슬롯에서 나온다(슬롯 1은 기존 makegame_save.json 그대로).
            string tempSavePath = savePath + ".tmp";
            string backupSavePath = savePath + ".bak";

            try
            {
                File.WriteAllText(tempSavePath, json);

                if (File.Exists(savePath))
                {
                    // File.Replace가 가장 깔끔하지만 플랫폼/파일시스템에 따라 지원되지 않을 수 있어
                    // 실패하면 "기존 파일을 .bak으로 옮기고 임시 파일을 본 파일로 옮기는" 방식으로 떨어진다.
                    try
                    {
                        File.Replace(tempSavePath, savePath, backupSavePath);
                        return true;
                    }
                    // [B12 qa 지적] IOException 한정이면 File.Replace가 UnauthorizedAccessException /
                    // PlatformNotSupportedException을 던지는 플랫폼에서 폴백 경로를 못 타고 바깥 catch로
                    // 빠져 매번 저장 실패한다. 본 파일은 안 깨지지만 .tmp 잔여물만 쌓인다.
                    catch (System.Exception)
                    {
                        if (File.Exists(backupSavePath))
                            File.Delete(backupSavePath);
                        File.Move(savePath, backupSavePath);
                    }
                }

                File.Move(tempSavePath, savePath);
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[SaveLoadController] 저장 파일을 기록하지 못했습니다: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// 저장 파일 하나를 읽어 SaveData로 되돌린다. 파일이 없거나 내용이 깨져 있으면 null을 반환한다.
        /// JsonUtility.FromJson은 잘린/망가진 JSON에 대해 null이 아니라 예외를 던지므로, 예전 코드의
        /// "null이면 실패" 검사만으로는 걸러지지 않고 F9를 누를 때마다 예외가 그대로 터져 나왔다.
        /// </summary>
        private static SaveData ReadSaveData(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
                return null;

            try
            {
                return JsonUtility.FromJson<SaveData>(File.ReadAllText(path));
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[SaveLoadController] 저장 파일을 읽지 못했습니다({path}): {e.Message}");
                return null;
            }
        }

        /// <summary>
        /// 저장 파일이 있으면 읽어와 현재 게임 상태(플레이어 위치, 생존 수치, 스킬, 인벤토리, 배 제작 진행,
        /// 경과 일수, 현재 섬, 엔딩 달성 여부)에 되돌려 적용한다. 파일이 없으면 아무 것도 하지 않는다.
        /// </summary>
        public void LoadFromSlot(int slot)
        {
            slot = GameSettings.ClampSlot(slot);
            LoadFromPath(slot, SlotFilePath(slot));
        }

        /// <summary>저장 파일 하나를 읽어 현재 게임에 적용한다. 직접 저장과 자동 저장이 함께 쓴다.</summary>
        private void LoadFromPath(int slot, string savePath)
        {
            SaveData data = ReadWithBackup(savePath, out bool fromBackup);
            if (data != null && fromBackup)
                Debug.LogWarning("[SaveLoadController] 본 저장 파일을 읽지 못해 직전 백업(.bak)으로 불러옵니다.");

            if (data == null)
            {
                lastStatusMessage = File.Exists(savePath)
                    ? $"슬롯 {slot}의 저장 파일을 읽는 데 실패했습니다."
                    : $"슬롯 {slot}에 저장 파일이 없습니다.";
                Debug.LogWarning($"[SaveLoadController] {lastStatusMessage}");
                return;
            }

            // 지형이 다르면 여기서 멈춘다. 이 아래는 현재 게임을 바꾸기 시작하므로 반드시 그 앞이어야 한다.
            // 파일은 건드리지 않는다 - 그 슬롯에 직접 저장(F5)할 때만 새 저장으로 바뀐다.
            if (!IsCurrentTerrain(data))
            {
                lastStatusMessage = $"슬롯 {slot}: {OldTerrainMessage}";
                Debug.LogWarning($"[SaveLoadController] {lastStatusMessage}" +
                    $" (저장 {data.terrainVersion}, 현재 {SaveData.CurrentTerrainVersion})");
                MakeGame.UI.SaveNoticeUI.Show(lastStatusMessage);
                return;
            }

            CancelAutoSave();
            ThrownWeapon.ClearAll();

            // [세이브 키 v2] 옛(v1 이하) 세이브의 채집/처치/포획 목록은 러닝 카운터(spawnOrder) 키로
            // 기록돼 있어 새 안정 키(stableKey)와 대조할 수 없다. **그 세 목록만 버리고** 나머지
            // (인벤토리·건축·상자·구조물·뗏목/비행기 진행·시계·발견 섬 등)는 전부 그대로 복원한다 -
            // 월드는 worldSeed로 재생성되므로 세 목록을 버리면 노드/위험요소/사냥감이 전부 "온전한
            // 상태"로 시작할 뿐, 다른 진행은 아무것도 잃지 않는다. 마이그레이션은 하지 않는다
            // (SaveData.saveKeyVersion 주석 참고 - 사용자가 옛 세이브 포기를 허락했다).
            if (data.saveKeyVersion < SaveData.CurrentSaveKeyVersion)
            {
                Debug.LogWarning($"[SaveLoadController] 옛 세이브 키 버전(v{data.saveKeyVersion})입니다." +
                    " 자원 채집/위험요소 처치/사냥감 포획 상태만 초기화하고 나머지는 그대로 불러옵니다.");
                data.partialResourceNodes?.Clear();
                data.defeatedHazards?.Clear();
                data.caughtCreatures?.Clear();
            }

            // [뗏목 v1] 3단계 도면-작업대 배 시스템 시절의 세이브(saveContentVersion 없음 = 0)를 열었다.
            // 옛 boat* 키는 JsonUtility가 조용히 버리므로 데이터가 깨지지는 않지만, 플레이어 입장에서는
            // "배 진행이 사라졌다"로 보이므로 로그 한 줄로 이유를 남긴다. 그 외 모든 진행은 그대로다.
            //
            // [콘텐츠 v2] 버전이 둘로 늘었으므로 **단계별로** 안내한다. 예전처럼
            // "< CurrentSaveContentVersion" 하나로 묶으면, 배 진행과 아무 상관없는 v1(해안 뗏목) 세이브를
            // 열 때마다 "배 단계가 사라졌다"는 엉뚱한 경고가 나온다.
            // [자유 배치 v3] 이제 뗏목은 위치까지 저장하는 목록이다. v3 미만 세이브에는 그 목록이
            // 없으므로 뗏목이 한 대도 복원되지 않는다 - 세이브 호환을 유지하지 않기로 한 결정
            // (2026-08-19)에 따라 승격 코드를 만들지 않고, 대신 무슨 일이 일어났는지만 알린다.
            if (data.saveContentVersion < SaveData.RaftFreePlacementContentVersion)
            {
                Debug.LogWarning("[SaveLoadController] 뗏목 자유 배치 이전의 세이브입니다." +
                    " 예전 뗏목은 자리가 코드에서 정해지는 값이라 위치가 저장돼 있지 않아 되살릴 수" +
                    " 없습니다. 뗏목은 없는 상태로 시작하고, 건축 메뉴에서 원하는 물가에 새로 세우면" +
                    " 됩니다. 나머지 진행(인벤토리·건축·구조물·시계 등)은 그대로 불러옵니다.");
            }

            // 저장된 worldSeed로 섬/바다/자원/위험요소/사냥감 배치를 처음부터 다시 만들어, 저장 시점과
            // 동일한 섬 배치를 재현한다. (예전에는 필드 값만 갱신하고 실제로 재생성하지 않아 이 기능이
            // 이름만 있고 실제로는 아무 효과가 없는 죽은 기능이었다.)
            if (worldMapManager != null)
            {
                worldMapManager.RegenerateWorld(data.worldSeed);

                // 방금 새로 만든 섬들은 전부 isDiscovered=false 상태이므로, 저장해 둔 발견 목록으로
                // 다시 표시해 미니맵 섬 목록이 방문 기록을 잃지 않게 한다. 혹시 currentIslandId가
                // 목록에 빠져 있어도(구버전 저장 파일 등) 최소한 지금 서 있는 섬은 발견 상태로 맞춰준다.
                foreach (int islandId in data.discoveredIslandIds)
                    worldMapManager.DiscoverIsland(islandId);
                worldMapManager.DiscoverIsland(data.currentIslandId);

                // [카토그래피] 표식도 **RegenerateWorld 직후**에 되돌린다. 이 호출이 표식 저장소의
                // 기준 worldSeed까지 함께 세우므로, 미니맵이 다음 프레임에 하는 월드 대조
                // (MinimapUI.SyncMarkWorld)에서 방금 복원한 표식이 "다른 월드 것"으로 오해받아
                // 지워지는 일이 없다. 표식 필드가 없는 옛 세이브는 빈 목록 = 표식 없음이 된다.
                MakeGame.UI.MinimapUI.ReadMarksFrom(data.islandMarks, data.worldSeed);
            }

            // [엔드게임 보스] 보스 진행도는 **RegenerateWorld 직후**에 되돌린다. 위 재생성이
            // BossSpawner가 만들어 둔 보스/전리품을 통째로 파괴하고, 스포너는 그것을 감지해
            // 다음 폴링(0.5초)에서 다시 배치하는데 - 그때 읽는 값이 바로 여기서 세우는 플래그다.
            // 순서가 뒤집히면 이미 잡은 보스가 한 번 되살아났다가 사라진다.
            RestoreBossProgress(data);

            if (player != null)
                TeleportPlayer(new Vector3(data.playerX, data.playerY, data.playerZ), data.playerRotY);

            if (survivalStats != null)
            {
                survivalStats.health = data.health;
                survivalStats.maxHealth = data.maxHealth;
                survivalStats.hunger = data.hunger;
                survivalStats.thirst = data.thirst;
                survivalStats.sunstroke = data.sunstroke;
                survivalStats.oxygen = data.oxygen;
                survivalStats.RestoreStatusEffects(data.isPoisoned, data.poisonSecondsRemaining,
                    data.isBleeding, data.bleedingSecondsRemaining);
                survivalStats.hasBrokenBone = data.hasBrokenBone;
            }

            if (playerSkills != null)
            {
                foreach (var saved in data.skills)
                {
                    foreach (var skill in playerSkills.skills)
                    {
                        if (skill.type != saved.type)
                            continue;
                        skill.level = saved.level;
                        skill.experience = saved.experience;
                        break;
                    }
                }
            }

            if (playerInventory != null)
            {
                playerInventory.items.Clear();
                foreach (var saved in data.inventory)
                {
                    ItemData itemData = FindItemDataByName(saved.itemName);
                    if (itemData == null)
                        continue;

                    // saved.Count는 옛 세이브(count 키가 없어 0으로 읽히는 항목)를 1개로 해석한다.
                    // 따라서 야자잎이 42줄로 나열된 옛 세이브도 42개 그대로 복원되고, 복원된 뒤
                    // 스택 뷰(GetStacks)에서 3칸으로 접혀 보인다 - 아이템이 사라지는 경로가 없다.
                    // 용량 검사를 거치지 않는 AddItemIgnoringCapacity를 쓰는 이유는 PlayerInventory
                    // 쪽 주석 참고(넘치면 버리는 대신 넘친 채로 복원하고 경고만 남긴다).
                    // [식량 루프] 부패 경과도 함께 되돌린다. 옛 세이브에는 이 키가 없어 0으로 읽히므로
                    // 예전 세이브의 음식은 전부 "신선"으로 복원된다(SaveData.InventorySaveEntry 주석).
                    int count = saved.Count;
                    for (int i = 0; i < count; i++)
                        playerInventory.AddItemIgnoringCapacity(itemData, saved.remainingUses, saved.spoilAgeSeconds);
                }

                playerInventory.NotifyInventoryChanged();

                if (playerInventory.UsedSlots > playerInventory.SlotCapacity)
                {
                    Debug.LogWarning($"[SaveLoad] 복원된 인벤토리가 칸 상한을 넘었다" +
                        $" ({playerInventory.UsedSlots}/{playerInventory.SlotCapacity}칸)." +
                        " 아이템은 그대로 두고, 칸이 빌 때까지 새로 줍는 것만 막힌다.");
                }
            }

            // 뗏목 상태 복원. **건축 조각 복원보다 반드시 앞이어야 한다** - 갑판(BuildSpace.Deck) 위에
            // 지은 조각은 뗏목에 갑판이 있어야만 되살아나고(BuildingSystem.IsDeckReady), 갑판 유무는
            // 바로 아래에서 되돌리는 바닥판 칸 수가 정한다. 순서가 뒤집히면 갑판 조각이 전부
            // pendingDeckEntries로 밀려 그 세션 동안 보이지 않는다.
            //
            // [자유 배치 v3] 세이브에 적힌 대로 뗏목을 다시 세운다.
            //
            // **먼저 전부 없앤다.** 이 세션에서 지어 둔 뗏목이 남아 있으면 세이브의 뗏목과 겹쳐
            // 두 배로 늘어난다. DestroyAll은 명부에서 즉시 빼므로(Destroy는 프레임 끝이라)
            // 바로 아래에서 세우는 새 뗏목이 "이미 뗏목이 있다"에 걸리지 않는다.
            RaftStructure.DestroyAll();

            for (int i = 0; i < data.rafts.Count; i++)
            {
                RaftSaveEntry entry = data.rafts[i];
                if (entry == null)
                    continue;

                RaftStructure raft = RaftStructure.Create();

                // [뗏목 v4] **식별자를 가장 먼저** 물린다. 아래 RestoreFromJson이 갑판 조각의
                // 소속 뗏목을 이 값으로 찾으므로, 자리보다도 먼저 정해져 있어야 한다.
                raft.AssignId(entry.raftId);

                // 자리를 먼저 준다. PlaceAt이 정박을 확정하므로 그 뒤의 ApplySavedState가 만드는
                // 외형이 곧바로 제자리에 선다(자리 없이 상태만 넣으면 원점에 한 프레임 나타난다).
                raft.PlaceAt(new Vector3(entry.posX, entry.posY, entry.posZ),
                    Quaternion.Euler(0f, entry.yaw, 0f));

                // ApplySavedState 하나로 값 대입 + 외형 재생성 + ProgressChanged 발행이 끝난다.
                raft.ApplySavedState(entry.baseTileCount, (RaftPart)entry.installedParts, entry.baseTiles);
                if (entry.capsized && raft.Sailing != null)
                    raft.Sailing.RestoreCapsized();
            }

            // ★ 세이브에 뗏목이 하나도 없으면 한 대 세운다.
            //   불러오기는 씬 로드가 아니므로 RaftStructure의 씬 로드 훅이 다시 돌지 않는다.
            //   이 줄이 없으면 v3 이전 세이브(또는 뗏목을 아직 안 지은 세이브)를 연 세션은
            //   뗏목이 0대인 채로 남고, 거기서 다시 저장하면 뗏목이 영영 사라진다.
            //   규칙은 씬 로드 훅과 같다("한 대도 없으면 한 대").
            if (RaftStructure.Count == 0)
                RaftStructure.Create();

            // [B25] 건축 조각 복원. **반드시 RegenerateWorld(위쪽) 뒤여야 한다** -
            // 순서가 뒤집히면 새 지형을 만드는 도중의 레이캐스트에 방금 되살린 조각이 섞인다.
            // 조각은 저장된 절대 좌표로 되살아나므로 지형 재생성 자체에는 의존하지 않는다.
            if (BuildingSystem.Instance != null)
            {
                BuildingSystem.Instance.RestoreFromJson(data.buildStructureJson);

                // [배치 39] 상자는 **조각 복원 뒤**여야 한다 - RestoreFromJson이 격자 표를 통째로 비우므로
                // 순서가 뒤집히면 방금 세운 상자가 그대로 지워진다. 옛 세이브에는 이 목록이 없어 빈 채로
                // 읽히고, 그때 RestoreChests는 아무것도 하지 않는다(경고도 나지 않는다).
                BuildingSystem.Instance.RestoreChests(data.storageChests);
            }

            if (aircraftRepair != null)
            {
                aircraftRepair.isRepairComplete = data.aircraftRepairComplete;

                aircraftRepair.collectedMaterials.Clear();
                foreach (var saved in data.aircraftCollectedMaterials)
                {
                    ItemData itemData = FindItemDataByName(saved.itemName);
                    if (itemData == null)
                        continue;

                    aircraftRepair.collectedMaterials.Add(
                        new AircraftRepairSystem.MaterialRequirement { item = itemData, quantity = saved.count });
                }
            }

            if (survivalClock != null)
                survivalClock.elapsedSeconds = data.elapsedSeconds;

            if (islandTravel != null)
                islandTravel.currentIslandId = data.currentIslandId;

            if (data.hasCompletedFirstEnding && GameManager.Instance != null)
                GameManager.Instance.CompleteEnding();

            RestoreStructures(data);
            // [식량 루프] 반드시 RestoreStructures **뒤**여야 한다 - 그 안의 ClearExistingStructures가
            // 씬에 남아 있던 훈연기를 먼저 지운다(순서가 뒤집히면 방금 되살린 훈연기가 그대로 지워진다).
            RestoreSmokers(data);
            // [농사] 훈연기와 같은 이유로 RestoreStructures **뒤**여야 한다 - 그 안의
            // ClearExistingStructures가 씬에 남아 있던 밭을 먼저 지운다.
            RestoreFarmPlots(data);
            RestoreFieldObjects(data);
            RestoreResourceNodes(data);
            RestoreHazardsAndCreatures(data);

            // [목표 안내] 구조물·섬·인벤토리를 모두 되돌린 뒤에 완료 기록을 넣는다(판정은 다음 프레임).
            if (QuestSystem.Instance != null)
                QuestSystem.Instance.RestoreCompleted(data.completedQuestIds);
            if (EndingChecker.Active != null)
                EndingChecker.Active.RestoreSeenEndings(data.seenEndings, data.hasCompletedFirstEnding);
            if (PetSystem.Instance != null)
                PetSystem.Instance.Restore(data.pets);

            lastStatusMessage = $"슬롯 {slot} 불러오기 완료 ({System.DateTime.Now:HH:mm:ss})";
            AudioManager.Instance?.PlaySaveOrLoadFeedback(); // 불러오기 완료 확인음
            Debug.Log($"[SaveLoadController] 게임을 불러왔습니다(슬롯 {slot}).");
        }

        /// <summary>
        /// 슬롯 하나의 요약("3일차 · 발견한 섬 4곳 · 08/18 21:40")을 만든다. 저장된 것이 없으면 false.
        /// 타이틀/설정 화면이 슬롯 버튼을 만들 때만 호출한다(파일을 읽으므로 매 프레임 호출 금지).
        ///
        /// 경과 일수는 **씬의 SurvivalClock.secondsPerDay로 나눈다** - 하루 길이를 여기에 숫자로 적어두면
        /// 씬 값이 바뀌는 날 조용히 어긋난다(이 프로젝트의 반복 사고 유형). 시계를 못 찾으면 일수를
        /// 빼고 저장 시각만 보여준다 - 틀린 일수를 보여주는 것보다 낫다.
        /// </summary>
        public bool TryGetSlotSummary(int slot, out string summary)
        {
            summary = "";

            string path = NewestPath(slot);
            if (!File.Exists(path))
                path += ".bak";
            if (!File.Exists(path))
                return false;

            string savedAt;
            try
            {
                savedAt = File.GetLastWriteTime(path).ToString("MM/dd HH:mm");
            }
            catch (System.Exception)
            {
                savedAt = "";
            }

            SaveData data = ReadSaveData(path);
            if (data == null)
            {
                // 파일은 있는데 못 읽는다. Load는 본 파일 → .bak 순으로 한 번 더 시도하므로 여기서
                // "없음"으로 단정하지 않고, 사용자에게 상태만 알린다.
                summary = string.IsNullOrEmpty(savedAt) ? "손상됨" : $"손상됨 · {savedAt}";
                return true;
            }

            if (!IsCurrentTerrain(data))
            {
                summary = string.IsNullOrEmpty(savedAt) ? OldTerrainMessage : $"{OldTerrainMessage} · {savedAt}";
                return true;
            }

            var clock = survivalClock != null ? survivalClock : FindAnyObjectByType<SurvivalClock>();
            int islandCount = data.discoveredIslandIds != null ? data.discoveredIslandIds.Count : 0;

            if (clock != null && clock.secondsPerDay > 0f)
            {
                int day = Mathf.FloorToInt(data.elapsedSeconds / clock.secondsPerDay) + 1;
                summary = string.IsNullOrEmpty(savedAt)
                    ? $"{day}일차 · 섬 {islandCount}곳"
                    : $"{day}일차 · 섬 {islandCount}곳 · {savedAt}";
            }
            else
            {
                summary = string.IsNullOrEmpty(savedAt)
                    ? $"섬 {islandCount}곳"
                    : $"섬 {islandCount}곳 · {savedAt}";
            }

            return true;
        }

        /// <summary>
        /// 저장된 위치/시선으로 플레이어를 순간이동시킨다.
        /// CharacterController가 붙어 있으면 잠깐 껐다가 다시 켠다 - CharacterController는 PhysX 쪽에
        /// 자기 위치를 따로 들고 있어서, 켜진 채로 transform.position만 대입하면 다음 Move()에서 옛
        /// 위치로 되돌아갈 수 있다(이 프로젝트는 Physics.autoSyncTransforms가 기본 false라 더 잘 걸린다 -
        /// AGENT_BRIEF 4장). 껐다 켜면 활성화 시점의 transform 값으로 내부 위치가 다시 잡힌다.
        /// 컨트롤러는 이 메서드 안에서 동기적으로 다시 켜지므로 PlayerController.Update가 끼어들 틈이 없다.
        /// 마지막에 Physics.SyncTransforms를 불러, 같은 프레임 안에서 이어지는 구조물/자원 복원이 옛
        /// 위치의 콜라이더를 보지 않게 한다.
        /// </summary>
        private void TeleportPlayer(Vector3 position, float rotationY)
        {
            CragField.BuildAround(position);

            var controller = player.GetComponent<CharacterController>();
            bool wasEnabled = controller != null && controller.enabled;
            if (wasEnabled)
                controller.enabled = false;

            player.position = position;
            player.eulerAngles = new Vector3(0f, rotationY, 0f);

            if (wasEnabled)
                controller.enabled = true;

            Physics.SyncTransforms();
        }

        /// <summary>
        /// 이름 → ItemData 조회 캐시. 최초 조회 시 1회만 구축하고 이후에는 이 캐시를 재사용한다.
        /// null이면 아직 구축 전(EnsureItemDataCache가 채워야 함)임을 뜻한다.
        /// </summary>
        private Dictionary<string, ItemData> itemDataByName;

        /// <summary>
        /// 이름으로 ItemData 에셋을 찾는다.
        /// 성능 개선(#4): 예전에는 Load()가 인벤토리/배 제작/경비행기 수리 재료를 복원할 때마다
        /// (아이템 개수만큼 반복 호출되므로) 매번 Resources.FindObjectsOfTypeAll로 메모리의 모든 ItemData를
        /// 처음부터 순회했다(O(n) 반복 호출 = O(n·m)). 최초 1회만 이름→ItemData 딕셔너리를 구축해
        /// 캐싱해두고, 이후 호출은 O(1) 딕셔너리 조회로 처리한다.
        /// 근본 한계(캐싱으로 해결되지 않는 부분)는 이 메서드가 아니라 EnsureItemDataCache의 XML 주석에
        /// 남겨 두었다 - 코디네이터 보고의 [요청] 항목 참고.
        /// </summary>
        private ItemData FindItemDataByName(string itemName)
        {
            EnsureItemDataCache();

            itemDataByName.TryGetValue(itemName, out ItemData found);
            return found;
        }

        /// <summary>
        /// itemDataByName 캐시가 비어 있으면(최초 호출) 이름→ItemData 딕셔너리를 구축한다.
        /// B2-16: 근본 한계 해결 - ItemDataRegistry(Resources/ 아래 배치될 SO, allItems 리스트로 모든
        /// ItemData를 직접 참조)를 우선 사용한다. Unity는 레지스트리 에셋을 로드하는 순간 그 리스트가
        /// 참조하는 ItemData를 전부 함께 로드하므로, 씬의 어떤 컴포넌트도 참조하지 않는 ItemData라도
        /// 레지스트리에만 등록돼 있으면 찾을 수 있다(예전 FindObjectsOfTypeAll의 "지금 메모리에 로드된
        /// 것만 찾는다"는 한계를 없앤다).
        /// [주의] 레지스트리 `.asset` 인스턴스는 아직 만들어지지 않았다(1단계: 클래스+로딩 경로만,
        /// 실제 에셋 생성/등록은 game-designer 담당 - 코디네이터 보고서의 [요청] 항목 참고). 레지스트리가
        /// 없으면 LoadFromResources()가 null을 반환하므로, 그 경우 이전 방식(FindObjectsOfTypeAll로 현재
        /// 로드된 모든 ItemData 순회)으로 안전하게 폴백한다 - 레지스트리가 생기기 전까지는 동작이 전혀
        /// 바뀌지 않는다.
        /// </summary>
        private void EnsureItemDataCache()
        {
            if (itemDataByName != null)
                return;

            itemDataByName = new Dictionary<string, ItemData>();

            ItemDataRegistry registry = ItemDataRegistry.LoadFromResources();
            if (registry != null)
            {
                foreach (var item in registry.allItems)
                    AddToItemDataCache(item);
            }
            else
            {
                // 레지스트리 에셋이 아직 없다(B2-16 1단계 상태) - 예전과 동일한 폴백 방식을 그대로 쓴다.
                var allItems = Resources.FindObjectsOfTypeAll<ItemData>();
                foreach (var item in allItems)
                    AddToItemDataCache(item);
            }
        }

        /// <summary>
        /// itemDataByName 캐시에 ItemData 하나를 추가한다. 이름이 비어 있으면 무시하고, 이름이 같은
        /// ItemData가 이미 있으면(설정 실수 등) 먼저 등록된 것을 유지하고 경고만 남긴다.
        /// </summary>
        private void AddToItemDataCache(ItemData item)
        {
            if (item == null || string.IsNullOrEmpty(item.itemName))
                return;

            if (itemDataByName.ContainsKey(item.itemName))
            {
                Debug.LogWarning($"[SaveLoadController] 이름이 중복된 ItemData를 발견했습니다: {item.itemName}. 먼저 찾은 항목을 사용합니다.");
                return;
            }

            itemDataByName.Add(item.itemName, item);
        }

        /// <summary>
        /// B2-15 1단계: 씬에 현재 설치돼 있는 모닥불/쉼터/물 증류기를 전부 찾아 위치·회전·상태를
        /// data.structures에 기록한다. 구조물은 InteractionController.PlaceFirstPlaceableItem이
        /// Instantiate(prefab, pos, rot) 로 부모 없이(루트로) 생성하므로, WorldMapManager 자식만 찾는
        /// 방식으로는 찾을 수 없어 FindObjectsByType으로 씬 전체에서 직접 찾는다.
        /// </summary>
        private void SaveStructures(SaveData data)
        {
            foreach (var cf in Object.FindObjectsByType<Campfire>(FindObjectsInactive.Exclude))
            {
                // [식량 루프] 훈연기는 E(점화)/R(투입) 경로를 물려받으려고 같은 오브젝트에 Campfire를
                // 달고 있다(Smoker 클래스 주석). 여기서 걸러내지 않으면 훈연기 한 대가 모닥불로도
                // 저장되어, 불러올 때 같은 자리에 모닥불이 한 채 더 생긴다. 훈연기의 불 상태는
                // SaveSmokers가 SmokerSaveEntry에 함께 싣는다.
                if (cf.GetComponent<Smoker>() != null)
                    continue;

                data.structures.Add(new StructureSaveEntry
                {
                    type = StructureType.Campfire,
                    posX = DeckSeat.SavePosition(cf.transform).x,
                    posY = DeckSeat.SavePosition(cf.transform).y,
                    posZ = DeckSeat.SavePosition(cf.transform).z,
                    rotY = DeckSeat.SaveYaw(cf.transform),
                    isLit = cf.isLit,
                    remainingFuelSeconds = cf.remainingFuelSeconds,
                });
            }

            foreach (var sh in Object.FindObjectsByType<Shelter>(FindObjectsInactive.Exclude))
            {
                data.structures.Add(new StructureSaveEntry
                {
                    type = StructureType.Shelter,
                    posX = DeckSeat.SavePosition(sh.transform).x,
                    posY = DeckSeat.SavePosition(sh.transform).y,
                    posZ = DeckSeat.SavePosition(sh.transform).z,
                    rotY = DeckSeat.SaveYaw(sh.transform),
                    // 정착 배치 1: 단계와 슬롯. 슬롯은 좌표가 아니라 인덱스라 집 한 채가 여전히
                    // StructureSaveEntry 1개 + 정수 1개로 끝난다(Design_Settlement 2-1).
                    level = sh.level,
                    slotMask = sh.slotMask,
                    // 정착 배치 2: 저장궤의 보관물/결과물/훈연 진행도. ItemData는 직렬화할 수 없으므로
                    // 인벤토리(InventorySaveEntry)와 같은 관례대로 itemName으로만 기록한다.
                    chestItems = ToItemCountEntries(sh.ChestStock),
                    chestYield = ToItemCountEntries(sh.ChestYield),
                    chestDryingProgress = sh.DryingProgressSeconds,
                });
            }

            foreach (var ws in Object.FindObjectsByType<WaterStill>(FindObjectsInactive.Exclude))
            {
                data.structures.Add(new StructureSaveEntry
                {
                    type = StructureType.WaterStill,
                    posX = DeckSeat.SavePosition(ws.transform).x,
                    posY = DeckSeat.SavePosition(ws.transform).y,
                    posZ = DeckSeat.SavePosition(ws.transform).z,
                    rotY = DeckSeat.SaveYaw(ws.transform),
                    storedWater = ws.storedWater,
                });
            }

            // [제작 시설 3종] 위 셋과 달리 **FindObjectsByType을 쓰면 안 된다.** CraftStation은 설치 원본
            // (템플릿) 3개를 DontDestroyOnLoad로 y = -5000에 세워 두는데, 그 원본들도 활성 오브젝트라
            // FindObjectsByType에 그대로 잡힌다. 그러면 저장할 때마다 지하 -5000m에 제작대 3개가
            // 기록되고 불러올 때마다 유령 시설이 3개씩 늘어난다.
            // CraftStation.Active는 원본을 등록하지 않는 목록이므로(IsPlacementTemplate 검사) 이 함정을
            // 구조적으로 피한다. 게다가 제작 시스템이 반경 판정에 쓰는 바로 그 목록이라, "제작에 쓰이는
            // 시설"과 "저장되는 시설"이 정의상 항상 같아진다.
            var stations = CraftStation.Active;
            for (int i = 0; i < stations.Count; i++)
            {
                CraftStation station = stations[i];
                if (station == null)
                    continue;

                data.structures.Add(new StructureSaveEntry
                {
                    type = ToStructureType(station.kind),
                    posX = DeckSeat.SavePosition(station.transform).x,
                    posY = DeckSeat.SavePosition(station.transform).y,
                    posZ = DeckSeat.SavePosition(station.transform).z,
                    rotY = DeckSeat.SaveYaw(station.transform),
                    // 나머지 필드는 전부 기본값으로 둔다 - 제작 시설에는 연료도 내용물도 진행도도 없다.
                });
            }
        }

        /// <summary>
        /// 제작 시설 종류를 세이브의 구조물 종류로 바꾼다(저장 방향).
        /// 두 열거형을 하나로 합치지 않는 이유: CraftStationKind는 씬에 직렬화되는 런타임 값이고
        /// StructureType은 세이브 파일에 직렬화되는 저장 값이라, 한쪽 사정으로 다른 쪽 정수가 밀리면
        /// 안 된다(양쪽 다 "맨 끝에만 추가" 규칙을 각자 지킨다). 그 대가가 이 표 두 개다.
        /// </summary>
        private static StructureType ToStructureType(CraftStationKind kind)
        {
            switch (kind)
            {
                case CraftStationKind.Furnace: return StructureType.Furnace;
                case CraftStationKind.Loom: return StructureType.Loom;
                default: return StructureType.Workbench;
            }
        }

        /// <summary>
        /// 세이브의 구조물 종류가 제작 시설이면 그 종류를 알려준다(복원 방향, ToStructureType의 역).
        /// 제작 시설이 아니면 false - 모닥불/쉼터/증류기는 각자의 복원 경로가 따로 있다.
        /// </summary>
        private static bool TryGetCraftStationKind(StructureType type, out CraftStationKind kind)
        {
            switch (type)
            {
                case StructureType.Workbench:
                    kind = CraftStationKind.Workbench;
                    return true;
                case StructureType.Furnace:
                    kind = CraftStationKind.Furnace;
                    return true;
                case StructureType.Loom:
                    kind = CraftStationKind.Loom;
                    return true;
                default:
                    kind = CraftStationKind.Workbench;
                    return false;
            }
        }

        /// <summary>
        /// B2-15 1단계: 저장된 구조물 목록을 복원한다.
        /// [주의] RegenerateWorld는 WorldMapManager 자신의 자식만 지우므로(WorldMapManager.cs의 for문 참고), 부모 없이
        /// 루트로 생성되는 구조물은 그 청소 대상에 포함되지 않는다. 그래서 복원 전에 먼저
        /// ClearExistingStructures로 "불러오기 시점에 씬에 이미 남아있던" 구조물을 명시적으로 지워야,
        /// 불러온 뒤 옛 구조물과 복원된 구조물이 겹쳐 남는 중복 생성을 막을 수 있다.
        /// [B3-4/B3-5로 해소됨] 예전에는 여기서 자원 노드 채집 상태·위험 요소/사냥감 처치 상태를
        /// 다음 배치로 미뤘었다 - 절차적 생성(IslandResourceSpawner/HazardSpawner/CreatureSpawner)이
        /// "같은 worldSeed로 다시 생성했을 때 정확히 같은 순번으로 같은 노드/위험요소가 나온다"는
        /// 전제가 100% 보장돼야 개별 상태를 안정적인 키로 저장할 수 있는데, 당시 코드에는 위치 지터·
        /// 크기 지터처럼 시드 없는 UnityEngine.Random이 섞여 있어 그 순서 보장을 확신할 수 없었다.
        /// B3-3에서 5개 스포너 전부가 섬별 결정적 System.Random 스트림을 쓰도록 바뀌어 그 전제가
        /// 성립하게 되면서, 이제 RestoreResourceNodes/RestoreHazardsAndCreatures가 (islandIndex,
        /// spawnOrder) 키로 자원 노드 채집 상태·위험 요소/사냥감 처치 상태까지 복원한다.
        /// </summary>
        private void RestoreStructures(SaveData data)
        {
            ClearExistingStructures();

            if (data.structures == null)
                return;

            foreach (var entry in data.structures)
            {
                switch (entry.type)
                {
                    case StructureType.Campfire:
                        RestoreCampfire(entry);
                        break;
                    case StructureType.Shelter:
                        RestoreShelter(entry);
                        break;
                    case StructureType.WaterStill:
                        RestoreWaterStill(entry);
                        break;
                    // [제작 시설 3종] 셋 다 복원 절차가 완전히 같고 종류만 다르므로 한 곳으로 모은다.
                    case StructureType.Workbench:
                    case StructureType.Furnace:
                    case StructureType.Loom:
                        RestoreCraftStation(entry);
                        break;
                }
            }
        }

        /// <summary>
        /// 불러오기 시작 시점에 씬에 이미 설치돼 있던 모닥불/쉼터/물 증류기를 전부 제거한다.
        /// RegenerateWorld가 지우지 못하는 대상이라(위 RestoreStructures 주석 참고) 여기서 직접
        /// 정리해야, 복원된 구조물과 기존 구조물이 겹쳐서 이중으로 남지 않는다.
        /// </summary>
        private void ClearExistingStructures()
        {
            foreach (var cf in Object.FindObjectsByType<Campfire>(FindObjectsInactive.Include))
            {
                // [식량 루프] 훈연기의 불은 훈연기와 같은 오브젝트다. 여기서 지우면 훈연 진행/완성품까지
                // 함께 사라지므로 건너뛰고, 훈연기는 바로 아래에서 Smoker.Active로 따로 정리한다
                // (그 목록은 설치 원본(템플릿)을 포함하지 않아 원본이 파괴되는 사고도 막는다 -
                //  CraftStation이 FindObjectsByType을 피한 것과 정확히 같은 이유).
                if (cf.GetComponent<Smoker>() != null)
                    continue;

                Destroy(cf.gameObject);
            }

            var smokers = Smoker.Active;
            for (int i = smokers.Count - 1; i >= 0; i--)
            {
                Smoker smoker = smokers[i];
                if (smoker != null)
                    Destroy(smoker.gameObject);
            }

            // [농사] 밭도 훈연기/제작 시설과 같은 이유로 FindObjectsByType을 쓰지 않는다 - 그것을 쓰면
            // DontDestroyOnLoad로 살아 있는 설치 원본(FarmPlotTemplate)까지 지워버려, 불러오기 한 번
            // 뒤부터는 밭키트를 아예 설치할 수 없게 된다(원본이 사라지면 placementPrefab이 파괴된
            // 참조가 되고, EnsureKitPlacementTemplate은 "비어 있을 때만" 다시 채운다).
            var farmPlots = FarmPlot.Active;
            for (int i = farmPlots.Count - 1; i >= 0; i--)
            {
                FarmPlot plot = farmPlots[i];
                if (plot != null)
                    Destroy(plot.gameObject);
            }

            foreach (var sh in Object.FindObjectsByType<Shelter>(FindObjectsInactive.Include))
                Destroy(sh.gameObject);

            foreach (var ws in Object.FindObjectsByType<WaterStill>(FindObjectsInactive.Include))
                Destroy(ws.gameObject);

            // [제작 시설 3종] 저장 때와 같은 이유로 여기서도 FindObjectsByType을 쓰지 않는다 - 그것을 쓰면
            // DontDestroyOnLoad로 살아 있는 설치 원본(템플릿) 3개까지 지워버려, 불러오기 한 번 뒤부터는
            // 세 키트를 아예 설치할 수 없게 된다(원본이 사라지면 placementPrefab이 파괴된 참조가 된다).
            // 뒤에서부터 도는 이유는 관례상의 안전장치다 - Destroy는 프레임 끝에 반영되므로 이 반복문
            // 도중에 목록이 줄지는 않지만, 목록을 건드리는 코드에서 앞에서부터 도는 습관을 남기지 않는다.
            var stations = CraftStation.Active;
            for (int i = stations.Count - 1; i >= 0; i--)
            {
                CraftStation station = stations[i];
                if (station != null)
                    Destroy(station.gameObject);
            }
        }

        private bool campfirePrefabMissingWarned = false;
        private bool shelterPrefabMissingWarned = false;
        private bool waterStillPrefabMissingWarned = false;

        /// <summary>저장된 모닥불 한 채를 campfirePrefab으로 재생성하고 점화 상태/남은 연료를 되돌린다.</summary>
        private void RestoreCampfire(StructureSaveEntry entry)
        {
            if (campfirePrefab == null)
            {
                if (!campfirePrefabMissingWarned)
                {
                    Debug.LogError("[SaveLoadController] campfirePrefab이 연결되지 않아 저장된 모닥불을 복원할 수 없습니다. " +
                        "Inspector에서 ItemData(모닥불키트)와 같은 프리팹을 연결하세요.");
                    campfirePrefabMissingWarned = true;
                }
                return;
            }

            Vector3 position = new Vector3(entry.posX, entry.posY, entry.posZ);
            GameObject go = Instantiate(campfirePrefab, position, Quaternion.Euler(0f, entry.rotY, 0f));
            var campfire = go.GetComponent<Campfire>();
            if (campfire != null)
            {
                campfire.isLit = entry.isLit;
                campfire.remainingFuelSeconds = entry.remainingFuelSeconds;
            }
        }

        /// <summary>
        /// 저장된 쉼터 한 채를 shelterPrefab으로 재생성한다.
        /// 주의: Shelter.Awake()가 인스턴스화 직후 스스로 transform.position을 roofHeight만큼 위로
        /// 이동시킨다(지붕을 바닥에서 띄우기 위함). 저장해 둔 위치는 이미 그 보정이 끝난 "최종 위치"이므로,
        /// 그대로 다시 Instantiate하면 Awake가 또 한 번 roofHeight를 더해 저장/불러오기를 반복할 때마다
        /// 지붕이 계속 위로 떠오르는 누적 버그가 생긴다. 프리팹의 roofHeight 값을 미리 읽어 스폰 위치에서
        /// 빼 둠으로써, Awake 보정 후 정확히 저장된 위치로 돌아오게 한다.
        /// </summary>
        private void RestoreShelter(StructureSaveEntry entry)
        {
            if (shelterPrefab == null)
            {
                if (!shelterPrefabMissingWarned)
                {
                    Debug.LogError("[SaveLoadController] shelterPrefab이 연결되지 않아 저장된 쉼터를 복원할 수 없습니다. " +
                        "Inspector에서 ItemData(쉼터키트)와 같은 프리팹을 연결하세요.");
                    shelterPrefabMissingWarned = true;
                }
                return;
            }

            var prefabShelter = shelterPrefab.GetComponent<Shelter>();
            float roofHeight = prefabShelter != null ? prefabShelter.roofHeight : 0f;

            Vector3 savedPosition = new Vector3(entry.posX, entry.posY, entry.posZ);
            Vector3 spawnPosition = savedPosition - Vector3.up * roofHeight;
            GameObject go = Instantiate(shelterPrefab, spawnPosition, Quaternion.Euler(0f, entry.rotY, 0f));

            // 정착 배치 1: 단계/슬롯 복원. Awake는 이미 Lv1 비주얼을 그린 상태이므로 ApplySavedState가
            // 값을 되돌린 뒤 BuildVisual로 다시 그린다(재료는 소모하지 않는다). level 0은 이 필드가
            // 없던 옛 세이브라는 뜻이며 Lv1로 해석된다. 위치 보정은 Awake 1회뿐이라 여기서 다시
            // 떠오르는 일은 없다.
            var shelter = go.GetComponent<Shelter>();
            if (shelter != null)
            {
                shelter.ApplySavedState(entry.level, entry.slotMask);

                // 정착 배치 2: 저장궤 상태. 이름 → ItemData 해석은 이미 캐시를 들고 있는 이쪽에서 한다
                // (Shelter가 같은 캐시를 또 만들지 않도록). 이름이 풀리지 않는 항목은 조용히 버려진다 -
                // 인벤토리 복원(RestoreInventory)이 이름 미해결 항목을 다루는 방식과 같은 규칙이다.
                shelter.RestoreChestState(
                    ToShelterStacks(entry.chestItems),
                    ToShelterStacks(entry.chestYield),
                    entry.chestDryingProgress);
            }
        }

        /// <summary>Shelter의 저장궤 묶음 목록을 이름+개수 저장 항목으로 바꾼다(ItemData는 직렬화 불가).</summary>
        private static List<ItemCountEntry> ToItemCountEntries(IReadOnlyList<ShelterItemStack> stacks)
        {
            var entries = new List<ItemCountEntry>();
            if (stacks == null)
                return entries;

            for (int i = 0; i < stacks.Count; i++)
            {
                ShelterItemStack stack = stacks[i];
                if (stack == null || stack.data == null || stack.count <= 0)
                    continue;

                entries.Add(new ItemCountEntry { itemName = stack.data.itemName, count = stack.count });
            }

            return entries;
        }

        /// <summary>저장된 이름+개수 목록을 ItemData 참조가 붙은 저장궤 묶음으로 되돌린다.</summary>
        private List<ShelterItemStack> ToShelterStacks(List<ItemCountEntry> entries)
        {
            var stacks = new List<ShelterItemStack>();
            if (entries == null)
                return stacks;

            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.itemName) || entry.count <= 0)
                    continue;

                ItemData data = FindItemDataByName(entry.itemName);
                if (data == null)
                {
                    Debug.LogWarning($"[SaveLoadController] 저장궤에 있던 '{entry.itemName}'의 ItemData를 찾지 못해 복원하지 못했습니다.");
                    continue;
                }

                stacks.Add(new ShelterItemStack(data, entry.count));
            }

            return stacks;
        }

        /// <summary>저장된 물 증류기 한 대를 waterStillPrefab으로 재생성하고 저장된 물의 양을 되돌린다.</summary>
        private void RestoreWaterStill(StructureSaveEntry entry)
        {
            if (waterStillPrefab == null)
            {
                if (!waterStillPrefabMissingWarned)
                {
                    Debug.LogError("[SaveLoadController] waterStillPrefab이 연결되지 않아 저장된 물 증류기를 복원할 수 없습니다. " +
                        "Inspector에서 ItemData(물증류기키트)와 같은 프리팹을 연결하세요.");
                    waterStillPrefabMissingWarned = true;
                }
                return;
            }

            Vector3 position = new Vector3(entry.posX, entry.posY, entry.posZ);
            GameObject go = Instantiate(waterStillPrefab, position, Quaternion.Euler(0f, entry.rotY, 0f));
            var waterStill = go.GetComponent<WaterStill>();
            if (waterStill != null)
                waterStill.storedWater = entry.storedWater;
        }

        /// <summary>
        /// 저장된 제작 시설(제작대/용광로/베틀) 하나를 되살린다.
        ///
        /// **프리팹 필드를 새로 만들지 않는다.** 위 세 구조물은 인스펙터에 배선된 프리팹을 Instantiate하지만
        /// 제작 시설에는 프리팹 에셋 자체가 없다(CraftStation이 런타임에 원본을 만들어 쓴다). 그래서 설치
        /// 경로인 InteractionController.TrySpawnCraftStation과 **완전히 같은 절차**로 코드로 세운다 -
        /// 배치와 복원이 서로 다른 방법으로 시설을 만들면 언젠가 한쪽만 고쳐진다.
        ///
        /// 활성화 순서가 그 절차의 핵심이다: 비활성으로 만들어 위치·회전·kind를 채운 **다음** 켠다.
        /// 활성 오브젝트에 AddComponent를 하면 그 자리에서 Awake가 돌아 (a) kind가 기본값(제작대)인 채로
        /// 외형/콜라이더가 조립되고 (b) 아직 원점인 위치에서 지면 스냅이 일어난다.
        /// 지면 스냅(Awake의 TerrainSampler.SnapToGround)이 복원 위치를 다시 건드리는 것은 문제가 되지
        /// 않는다 - 저장된 좌표는 설치 때 이미 스냅된 값이라 같은 xz에서 같은 높이가 나온다(멱등).
        /// 활성 목록 등록(OnEnable)도 SetActive가 알아서 한다.
        /// </summary>
        private void RestoreCraftStation(StructureSaveEntry entry)
        {
            if (!TryGetCraftStationKind(entry.type, out CraftStationKind kind))
                return;

            var go = new GameObject("CraftStation_" + kind);
            go.SetActive(false);
            go.transform.SetPositionAndRotation(
                new Vector3(entry.posX, entry.posY, entry.posZ),
                Quaternion.Euler(0f, entry.rotY, 0f));

            var station = go.AddComponent<CraftStation>();
            station.kind = kind;
            station.useRadius = CraftStation.DefaultUseRadius;

            go.SetActive(true);
        }

        // ── 훈연기 (식량 루프) ────────────────────────────────────────────────────────────

        /// <summary>
        /// 설치된 훈연기를 전부 data.smokers에 기록한다.
        ///
        /// **FindObjectsByType을 쓰지 않는다.** Smoker도 CraftStation처럼 설치 원본(템플릿)을
        /// DontDestroyOnLoad로 y = -5000에 세워 두는데, 그 원본까지 잡히면 저장할 때마다 지하에
        /// 훈연기가 한 대씩 기록되고 불러올 때마다 유령이 늘어난다. Smoker.Active는 원본을 등록하지
        /// 않는 목록이라 그 함정을 구조적으로 피한다(CraftStation.Active와 같은 규약).
        ///
        /// 불(점화 상태·남은 연료)은 같은 오브젝트의 Campfire에서 읽어 함께 싣는다. 그쪽은
        /// SaveStructures가 건너뛰므로 두 곳에 겹쳐 저장되지 않는다.
        /// </summary>
        private void SaveSmokers(SaveData data)
        {
            var smokers = Smoker.Active;
            for (int i = 0; i < smokers.Count; i++)
            {
                Smoker smoker = smokers[i];
                if (smoker == null)
                    continue;

                Campfire fire = smoker.Fire;

                data.smokers.Add(new SmokerSaveEntry
                {
                    posX = DeckSeat.SavePosition(smoker.transform).x,
                    posY = DeckSeat.SavePosition(smoker.transform).y,
                    posZ = DeckSeat.SavePosition(smoker.transform).z,
                    rotY = DeckSeat.SaveYaw(smoker.transform),
                    isLit = fire != null && fire.isLit,
                    remainingFuelSeconds = fire != null ? fire.remainingFuelSeconds : 0f,
                    pendingRaw = ToItemCountEntriesFromItems(smoker.PendingRaw),
                    readyOutput = ToItemCountEntriesFromItems(smoker.ReadyOutput),
                    progressSeconds = smoker.ProgressSeconds,
                });
            }
        }

        /// <summary>
        /// 저장된 훈연기를 되살린다. **RestoreStructures 뒤에 불러야 한다** - 그 안의
        /// ClearExistingStructures가 씬에 남아 있던 훈연기를 먼저 정리하기 때문이다.
        ///
        /// 프리팹 필드를 새로 만들지 않는다(프리팹 에셋 자체가 없다 - AGENT_BRIEF 1장). 설치 경로와
        /// 완전히 같은 절차로 코드로 세운다: 비활성으로 만들어 위치·회전을 채운 **다음** 켠다.
        /// 활성 오브젝트에 AddComponent를 하면 그 자리에서 Awake가 돌아 아직 원점인 위치에서 지면
        /// 스냅이 일어난다(RestoreCraftStation과 같은 이유). 불 상태는 Awake가 Campfire를 붙인
        /// **뒤**라야 쓸 수 있으므로 SetActive 다음에 넣는다.
        /// </summary>
        private void RestoreSmokers(SaveData data)
        {
            if (data.smokers == null)
                return;

            foreach (var entry in data.smokers)
            {
                if (entry == null)
                    continue;

                var go = new GameObject("Smoker");
                go.SetActive(false);
                go.transform.SetPositionAndRotation(
                    new Vector3(entry.posX, entry.posY, entry.posZ),
                    Quaternion.Euler(0f, entry.rotY, 0f));

                var smoker = go.AddComponent<Smoker>();
                go.SetActive(true);

                Campfire fire = smoker.Fire;
                if (fire != null)
                {
                    fire.isLit = entry.isLit;
                    fire.remainingFuelSeconds = entry.remainingFuelSeconds;
                }

                smoker.ApplySavedState(
                    ToItemDataList(entry.pendingRaw),
                    ToItemDataList(entry.readyOutput),
                    entry.progressSeconds);
            }
        }

        // ── 밭 (농사) ─────────────────────────────────────────────────────────────────────

        /// <summary>
        /// 설치된 밭을 전부 data.farmPlots에 기록한다.
        ///
        /// **FindObjectsByType을 쓰지 않는다.** FarmPlot도 CraftStation/Smoker처럼 설치 원본(템플릿)을
        /// DontDestroyOnLoad로 y = -5000에 세워 두는데, 그 원본까지 잡히면 저장할 때마다 지하에 밭이
        /// 한 칸씩 기록되고 불러올 때마다 유령이 늘어난다. FarmPlot.Active는 원본을 등록하지 않는
        /// 목록이라 그 함정을 구조적으로 피한다(SaveSmokers와 같은 규약).
        ///
        /// 아이템 이름은 한 글자도 싣지 않는다 - 작물 종류(int) 하나로 씨앗·수확물이 모두 결정되므로
        /// (FarmPlot의 작물 표) 이름을 저장하면 같은 사실이 두 곳에 적혀 갈라질 자리만 생긴다.
        /// </summary>
        private void SaveFarmPlots(SaveData data)
        {
            var plots = FarmPlot.Active;
            for (int i = 0; i < plots.Count; i++)
            {
                FarmPlot plot = plots[i];
                if (plot == null)
                    continue;

                data.farmPlots.Add(new FarmPlotSaveEntry
                {
                    posX = DeckSeat.SavePosition(plot.transform).x,
                    posY = DeckSeat.SavePosition(plot.transform).y,
                    posZ = DeckSeat.SavePosition(plot.transform).z,
                    rotY = DeckSeat.SaveYaw(plot.transform),
                    hasCrop = plot.HasCrop,
                    cropKind = (int)plot.CropKind,
                    growthSeconds = plot.GrowthSeconds,
                    wateredSecondsRemaining = plot.WateredSecondsRemaining,
                    fertilized = plot.IsFertilized,
                    harvestsTaken = plot.HarvestsTaken,
                });
            }
        }

        /// <summary>
        /// 저장된 밭을 되살린다. **RestoreStructures 뒤에 불러야 한다** - 그 안의
        /// ClearExistingStructures가 씬에 남아 있던 밭을 먼저 정리하기 때문이다.
        ///
        /// 프리팹 필드를 새로 만들지 않는다(프리팹 에셋 자체가 없다 - AGENT_BRIEF 1장). 설치 경로와
        /// 완전히 같은 절차로 코드로 세운다: 비활성으로 만들어 위치·회전을 채운 **다음** 켠다.
        /// 활성 오브젝트에 AddComponent를 하면 그 자리에서 Awake가 돌아 아직 원점인 위치에서 지면
        /// 스냅이 일어난다(RestoreSmokers/RestoreCraftStation과 같은 이유). 작물 상태는 Awake가
        /// 외형을 조립한 **뒤**라야 포기가 제대로 서므로 SetActive 다음에 넣는다.
        /// </summary>
        private void RestoreFarmPlots(SaveData data)
        {
            if (data.farmPlots == null)
                return;

            foreach (var entry in data.farmPlots)
            {
                if (entry == null)
                    continue;

                var go = new GameObject("FarmPlot");
                go.SetActive(false);
                go.transform.SetPositionAndRotation(
                    new Vector3(entry.posX, entry.posY, entry.posZ),
                    Quaternion.Euler(0f, entry.rotY, 0f));

                var plot = go.AddComponent<FarmPlot>();
                go.SetActive(true);

                plot.ApplySavedState(entry.hasCrop, entry.cropKind, entry.growthSeconds,
                    entry.wateredSecondsRemaining, entry.fertilized, entry.harvestsTaken);
            }
        }

        /// <summary>
        /// 아이템 목록(1개 = 1항목)을 이름+개수로 접는다. 훈연 재료/완성품은 개체별 상태가 없어
        /// 접어도 잃는 정보가 없다(훈제품은 부패하지 않으므로 나이도 필요 없다).
        /// </summary>
        private static List<ItemCountEntry> ToItemCountEntriesFromItems(IReadOnlyList<ItemData> items)
        {
            var entries = new List<ItemCountEntry>();
            if (items == null)
                return entries;

            for (int i = 0; i < items.Count; i++)
            {
                ItemData item = items[i];
                if (item == null || string.IsNullOrEmpty(item.itemName))
                    continue;

                ItemCountEntry found = null;
                for (int e = 0; e < entries.Count; e++)
                {
                    if (entries[e].itemName == item.itemName)
                    {
                        found = entries[e];
                        break;
                    }
                }

                if (found != null)
                    found.count++;
                else
                    entries.Add(new ItemCountEntry { itemName = item.itemName, count = 1 });
            }

            return entries;
        }

        /// <summary>
        /// 이름+개수 목록을 ItemData 목록(1개 = 1항목)으로 되돌린다. 이름이 풀리지 않는 항목은 조용히
        /// 버려진다 - 인벤토리 복원이 미해결 이름을 다루는 방식과 같은 규칙이다.
        /// </summary>
        private List<ItemData> ToItemDataList(List<ItemCountEntry> entries)
        {
            var items = new List<ItemData>();
            if (entries == null)
                return items;

            foreach (var entry in entries)
            {
                if (entry == null || string.IsNullOrEmpty(entry.itemName) || entry.count <= 0)
                    continue;

                ItemData data = FindItemDataByName(entry.itemName);
                if (data == null)
                {
                    Debug.LogWarning($"[SaveLoadController] 훈연기에 있던 '{entry.itemName}'의 ItemData를 찾지 못해 복원하지 못했습니다.");
                    continue;
                }

                for (int i = 0; i < entry.count; i++)
                    items.Add(data);
            }

            return items;
        }

        /// <summary>
        /// 섬 인덱스와 안정 키를 딕셔너리 키로 쓸 수 있는 long 하나로 합친다. islandIndex를 상위
        /// 32비트, stableKey를 하위 32비트에 넣는다 - islandIndex는 음수(-1, 섬에 속하지 않는 상어
        /// 등)일 수 있어 그대로 두고, stableKey는 부호와 무관한 해시 비트열이므로 uint로 캐스팅해
        /// 부호 확장으로 상위 비트가 오염되지 않게 한다.
        /// [세이브 키 v2] 두 번째 인자가 spawnOrder(러닝 카운터)에서 stableKey(종류별 안정 해시)로
        /// 바뀌었다. (islandIndex, stableKey) 쌍으로 대조하므로 32비트 해시 충돌은 같은 섬 안에서만
        /// 문제가 되고, 실질 확률은 무시 가능하다(섬 하나의 개체 수백 개 기준 ~1e-5 수준). 그래도
        /// 같은 쌍이 2개 발견되면 복원 딕셔너리를 만들 때 경고 로그를 남긴다.
        /// </summary>
        private static long CombineSpawnKey(int islandIndex, int stableKey)
        {
            return ((long)islandIndex << 32) | (uint)stableKey;
        }

        /// <summary>
        /// B3-4: 씬에 있는 모든 ResourceNode 중 "온전한 상태(remainingHarvestCount == maxHarvestCount)"가
        /// 아닌 노드만 골라 (islandIndex, stableKey, remainingHarvestCount)로 기록한다
        /// ([세이브 키 v2] spawnOrder도 디버깅 참고용으로 함께 적지만 대조에는 쓰지 않는다).
        /// 온전한 노드까지 전부 저장하지 않는 이유: 특대 섬 하나에만 자원 노드가 최대 수백 개(예: 나뭇가지
        /// baseCount=3 x extraLargeMultiplier=4 = 12개 같은 항목이 resourceEntries 개수만큼) 나올 수 있고
        /// 섬이 8개라면 전체 노드 수가 수천 개에 이를 수 있는데, 그중 대다수는 플레이어가 아직 손대지
        /// 않은 "완전 채집 가능" 상태다. 목록에 없는 (islandIndex, spawnOrder)는 RestoreResourceNodes가
        /// "온전한 상태로 남겨둔다"로 해석하므로, 부분/완전 소진된 노드만 저장해도 정보 손실이 없다.
        /// spawnOrder가 음수인 노드(스포너를 거치지 않고 수동 배치된 노드 등, ResourceNode.islandIndex/
        /// spawnOrder 주석의 -1 기본값 참고)는 안정적인 키가 없으므로 저장 대상에서 제외한다.
        /// </summary>
        private void SaveResourceNodes(SaveData data)
        {
            foreach (var node in Object.FindObjectsByType<ResourceNode>(FindObjectsInactive.Include))
            {
                if (node.spawnOrder < 0)
                    continue;

                if (node.remainingHarvestCount == node.maxHarvestCount)
                    continue;

                data.partialResourceNodes.Add(new ResourceNodeSaveEntry
                {
                    islandIndex = node.islandIndex,
                    spawnOrder = node.spawnOrder,
                    remainingHarvestCount = node.remainingHarvestCount,
                    stableKey = node.stableKey,
                });
            }
        }

        /// <summary>
        /// B3-4: RegenerateWorld로 새로 생성된 자원 노드들 중, 저장된 (islandIndex, stableKey) 키와
        /// 일치하는 노드를 찾아 remainingHarvestCount를 되돌린다.
        /// [세이브 키 v2] stableKey는 (섬, 아이템 이름, 같은 아이템 안에서의 순번)의 순수 해시라
        /// (StableSpawnKey 참고), 같은 worldSeed로 재생성하면 같은 노드가 항상 같은 키를 받는다 -
        /// 게다가 종류 안에서만 순번을 세므로 다른 종류의 엔트리 추가/증량에도 키가 밀리지 않는다.
        /// 목록에 없는 노드는 손대지 않는다(스폰 직후의 기본값 그대로 = 온전한 상태이므로 맞다).
        /// 버그 수정: 이 메서드는 WorldMapManager.RegenerateWorld 호출 직후, 같은 Load() 호출 안에서(=
        /// 같은 프레임 안에서) 실행된다. Destroy()는 프레임 끝까지 지연되므로, 이 시점에는 RegenerateWorld가
        /// 막 지운 "옛" 자원 노드와 방금 새로 생성한 "새" 자원 노드가 동일한 (islandIndex, stableKey) 키로
        /// 동시에 씬에 존재할 수 있다. FindObjectsInactive.Include로 둘 다 주웠다면 어느 쪽이 딕셔너리에
        /// 최종적으로 남는지가 Unity의 열거 순서에 암묵적으로 의존하게 되고, 하필 옛(파괴 예정) 노드가
        /// 남으면 그 노드에 채집 상태를 복원한 뒤 프레임 끝에 함께 파괴되어 방금 복원한 진행도가 조용히
        /// 사라진다. WorldMapManager.RegenerateWorld는 Destroy 예약 직전에 옛 오브젝트를 SetActive(false)로
        /// 먼저 비활성화하므로(WorldMapManager.cs 주석 참고), "지금 active인 노드 = 방금 새로 생성된 진짜
        /// 노드"라는 구분이 성립한다. FindObjectsInactive.Exclude로 바꿔 비활성 상태(=파괴 예정인 옛 노드)를
        /// 아예 조회 대상에서 뺐다. ResourceNode 자신은 채집이 소진되어도 gameObject.SetActive(false)를
        /// 스스로 호출하지 않으므로(ResourceNode.cs 확인 - Tick/Harvest 모두 데이터 필드만 바꾼다) Exclude로
        /// 바꿔도 정상적으로 살아있는 노드가 걸러지는 부작용은 없다.
        /// [주의] 이 필터링은 WorldMapManager.RegenerateWorld가 Destroy 전에 SetActive(false)를 호출한다는
        /// 전제에 의존한다 - 그 SetActive(false) 호출이 나중에 제거되면 이 구분이 조용히 무너진다.
        /// </summary>
        private void RestoreResourceNodes(SaveData data)
        {
            if (data.partialResourceNodes == null || data.partialResourceNodes.Count == 0)
                return;

            var nodesByKey = new Dictionary<long, ResourceNode>();
            foreach (var node in Object.FindObjectsByType<ResourceNode>(FindObjectsInactive.Exclude))
            {
                if (node.spawnOrder < 0)
                    continue;

                // [세이브 키 v2] 해시 충돌 감시: 같은 (islandIndex, stableKey) 쌍이 2개면 경고를 남기고
                // 먼저 발견된 노드를 유지한다(뒤 노드는 대조에서 빠져 온전한 상태로 남는다 - 데이터가
                // 엉뚱한 노드에 붙는 것보다 안전한 실패다).
                long key = CombineSpawnKey(node.islandIndex, node.stableKey);
                if (nodesByKey.ContainsKey(key))
                {
                    Debug.LogWarning($"[SaveLoadController] 자원 노드 안정 키 충돌: island {node.islandIndex}," +
                        $" stableKey {node.stableKey} ({node.name}). 먼저 발견된 노드를 유지합니다.");
                    continue;
                }
                nodesByKey.Add(key, node);
            }

            foreach (var saved in data.partialResourceNodes)
            {
                if (nodesByKey.TryGetValue(CombineSpawnKey(saved.islandIndex, saved.stableKey), out ResourceNode node))
                    node.remainingHarvestCount = Mathf.Clamp(saved.remainingHarvestCount, 0, node.maxHarvestCount);
            }
        }

        /// <summary>
        /// B3-5: 씬에 있는 모든 HazardSource/HuntableCreature 중 현재 처치/포획된 것만 (islandIndex,
        /// stableKey) 키로 기록한다([세이브 키 v2] spawnOrder는 디버깅 참고용으로만 함께 적는다).
        /// 온전한(살아있는/잡히지 않은) 개체는 저장하지 않는다 - 자원 노드와
        /// 같은 이유로 목록에 없는 키는 "온전한 상태"로 간주되기 때문이다.
        /// </summary>
        private void SaveHazardsAndCreatures(SaveData data)
        {
            foreach (var hazard in Object.FindObjectsByType<HazardSource>(FindObjectsInactive.Include))
            {
                if (hazard.spawnOrder < 0 || hazard.IsActive)
                    continue;

                data.defeatedHazards.Add(new SpawnKeySaveEntry
                {
                    islandIndex = hazard.islandIndex,
                    spawnOrder = hazard.spawnOrder,
                    stableKey = hazard.stableKey,
                });
            }

            foreach (var creature in Object.FindObjectsByType<HuntableCreature>(FindObjectsInactive.Include))
            {
                if (creature.spawnOrder < 0 || creature.IsAvailable)
                    continue;

                data.caughtCreatures.Add(new SpawnKeySaveEntry
                {
                    islandIndex = creature.islandIndex,
                    spawnOrder = creature.spawnOrder,
                    stableKey = creature.stableKey,
                });
            }
        }

        /// <summary>
        /// B3-5: RegenerateWorld로 새로 생성된 위험 요소/사냥감 중, 저장된 키와 일치하는 대상을 찾아
        /// 처치/포획 상태로 되돌린다(HazardSource.RestoreDefeatedState / HuntableCreature.RestoreCaughtState).
        /// [설계 결정 - 오프라인 경과 시간 미반영] HazardSource/HuntableCreature 모두 모든 종류가 시간이
        /// 지나면 자동으로 재등장하며(HazardSource.Update 확인 결과 영구 제거되는 위험 요소 종류는 없다 -
        /// 전투 불가 종류인 독사/전갈/함정도 그냥 isDefeated가 될 수 없을 뿐 별도의 "영구 제거" 코드 경로가
        /// 없다), 저장 시점에 처치/포획 상태였던 respawnTimer 진행분은 저장하지 않고 항상 0으로 되돌린다.
        /// 즉 "저장하고 나서 실제로(현실 시간으로) 얼마나 지났는지"는 재등장 진행에 전혀 반영하지 않는다.
        /// 이렇게 결정한 이유: (1) 이 프로젝트의 다른 시간 기반 시스템(WaterStill의 증류 진행, Campfire의
        /// 남은 연료)도 저장된 값을 그대로 복원할 뿐 저장~로드 사이의 실시간 경과를 반영하는 벽시계
        /// 인프라가 전혀 없다 - 여기서만 오프라인 진행을 계산하면 시스템 간 동작이 일관되지 않는다.
        /// (2) SurvivalClock.elapsedSeconds도 게임 내 시간일 뿐 실제 시스템 시계를 기록/비교하지 않는다.
        /// (3) 오프라인 진행을 도입하려면 저장 시각(System.DateTime)을 SaveData에 별도로 추가해야 하는데,
        /// 이는 이번 B3-5 범위를 넘어서는 새 설계이고, 굳이 필요하다면 다음 배치에서 다른 시스템들과 함께
        /// 일관되게 재설계하는 편이 낫다고 판단했다.
        /// 버그 수정: RestoreResourceNodes와 동일한 이유로 FindObjectsInactive.Include를 Exclude로 바꿨다.
        /// 이 메서드도 WorldMapManager.RegenerateWorld 직후 같은 프레임에 실행되어, Destroy 예약만 되고
        /// 아직 실제로 파괴되지 않은 옛 HazardSource/HuntableCreature가 새로 생성된 것과 같은 (islandIndex,
        /// stableKey) 키로 공존할 수 있다 - Include였다면 처치/포획 상태가 하필 옛(파괴 예정) 개체에
        /// 복원되어 프레임 끝에 함께 사라지는 조용한 진행도 손실이 생길 수 있었다. HazardSource는 처치돼도
        /// SetVisualActive에서 Renderer/Collider의 enabled만 끄고 gameObject.SetActive(false)는 호출하지
        /// 않으며(HazardSource.cs 확인), HuntableCreature는 잡혀도 데이터 필드(isCaught)만 바꿀 뿐 아예
        /// SetActive를 호출하지 않으므로(HuntableCreature.cs 확인), "지금 active인 개체 = 방금 새로 생성된
        /// 진짜 개체"라는 구분이 정상적인 게임플레이 상태(처치/포획 여부)와 상관없이 성립한다. 즉 Exclude로
        /// 바꿔도 이미 처치/포획된 살아있는 개체가 걸러지는 부작용은 없다 - 씬에 남아있는 한 여전히 active다.
        /// [주의] 이 필터링은 WorldMapManager.RegenerateWorld가 Destroy 전에 SetActive(false)를 호출한다는
        /// 전제에 의존한다 - 그 SetActive(false) 호출이 나중에 제거되면 이 구분이 조용히 무너진다.
        /// </summary>
        private void RestoreHazardsAndCreatures(SaveData data)
        {
            // [세이브 키 v2] 아래 두 딕셔너리 모두 (islandIndex, stableKey)로 대조한다. 해시 충돌
            // (같은 쌍 2개)은 경고를 남기고 먼저 발견된 개체를 유지한다(RestoreResourceNodes와 같은 규칙).
            if (data.defeatedHazards != null && data.defeatedHazards.Count > 0)
            {
                var hazardsByKey = new Dictionary<long, HazardSource>();
                foreach (var hazard in Object.FindObjectsByType<HazardSource>(FindObjectsInactive.Exclude))
                {
                    if (hazard.spawnOrder < 0)
                        continue;

                    long key = CombineSpawnKey(hazard.islandIndex, hazard.stableKey);
                    if (hazardsByKey.ContainsKey(key))
                    {
                        Debug.LogWarning($"[SaveLoadController] 위험 요소 안정 키 충돌: island {hazard.islandIndex}," +
                            $" stableKey {hazard.stableKey} ({hazard.name}). 먼저 발견된 개체를 유지합니다.");
                        continue;
                    }
                    hazardsByKey.Add(key, hazard);
                }

                foreach (var saved in data.defeatedHazards)
                {
                    if (hazardsByKey.TryGetValue(CombineSpawnKey(saved.islandIndex, saved.stableKey), out HazardSource hazard))
                        hazard.RestoreDefeatedState(true);
                }
            }

            if (data.caughtCreatures != null && data.caughtCreatures.Count > 0)
            {
                var creaturesByKey = new Dictionary<long, HuntableCreature>();
                foreach (var creature in Object.FindObjectsByType<HuntableCreature>(FindObjectsInactive.Exclude))
                {
                    if (creature.spawnOrder < 0)
                        continue;

                    long key = CombineSpawnKey(creature.islandIndex, creature.stableKey);
                    if (creaturesByKey.ContainsKey(key))
                    {
                        Debug.LogWarning($"[SaveLoadController] 사냥감 안정 키 충돌: island {creature.islandIndex}," +
                            $" stableKey {creature.stableKey} ({creature.name}). 먼저 발견된 개체를 유지합니다.");
                        continue;
                    }
                    creaturesByKey.Add(key, creature);
                }

                foreach (var saved in data.caughtCreatures)
                {
                    if (creaturesByKey.TryGetValue(CombineSpawnKey(saved.islandIndex, saved.stableKey), out HuntableCreature creature))
                        creature.RestoreCaughtState(true);
                }
            }
        }

        // ── [엔드게임 보스] 진행도 ───────────────────────────────────────────────────
        //
        // 위 SaveHazardsAndCreatures와 **완전히 분리한다.** 보스도 HazardSource를 달고 있지만
        // spawnOrder가 -1이라 그쪽 순회에 구조적으로 잡히지 않는다(BossCreature 클래스 주석).
        // 그렇게 만든 이유가 여기 있다: 위험 요소 세이브는 (섬, 안정 키)로 대조하는데 보스는
        // 섬에 속하지 않고 월드당 한 마리씩뿐이라, 종류 인덱스 세 개짜리 bool 목록이면 충분하다.

        /// <summary>
        /// 보스 3종의 처치/전리품 진행도를 기록한다. 값의 단일 소스는 BossCreature의 static 플래그다
        /// (씬을 훑지 않는다 - 처치된 보스는 오브젝트 자체가 이미 사라져 있어 훑을 대상이 없다).
        /// </summary>
        private static void SaveBossProgress(SaveData data)
        {
            data.bossDefeated.Clear();
            data.bossTrophyCollected.Clear();

            for (int kind = 0; kind < BossCreature.KindCount; kind++)
            {
                data.bossDefeated.Add(BossCreature.IsDefeated(kind));
                data.bossTrophyCollected.Add(BossCreature.HasTrophy(kind));
            }

            DeepWreckSpawner.WriteTo(data.deepWreckLoot);
            DeepTrench.WriteTo(data.trenchLoot);
            AirlinerWreck.WriteTo(data.wreckLoot);
        }

        /// <summary>
        /// 저장된 보스 진행도를 되돌린다. 옛 세이브에는 두 목록이 아예 없어 빈 목록이 오고,
        /// ApplySavedProgress가 그것을 "아직 한 마리도 잡지 않았다"로 읽는다(길이 검사 포함).
        /// </summary>
        private static void RestoreBossProgress(SaveData data)
        {
            BossCreature.ApplySavedProgress(data.bossDefeated, data.bossTrophyCollected);
            DeepWreckSpawner.RestoreFrom(data.deepWreckLoot);
            DeepTrench.RestoreFrom(data.trenchLoot);
            AirlinerWreck.RestoreFrom(data.wreckLoot);
        }
    }
}
