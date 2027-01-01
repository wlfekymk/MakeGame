using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 뗏목 한 대의 저장 단위. 위치·방향까지 담는 것이 v3의 핵심이다 - 예전에는 자리가 코드에서
    /// 유도되는 값(시작 섬 물가)이라 저장할 것이 없었지만, 이제는 플레이어가 정한 값이라
    /// 저장하지 않으면 불러올 때마다 뗏목이 사라진다.
    ///
    /// 위치를 Vector3가 아니라 float 셋으로 두는 이유: JsonUtility는 Vector3를 직렬화하지만
    /// 이 파일의 다른 좌표들이 전부 float 셋 관례를 쓰고 있어 형식을 맞춘다.
    /// </summary>
    [System.Serializable]
    public class RaftSaveEntry
    {
        public float posX;
        public float posY;
        public float posZ;

        /// <summary>뱃머리 방향(도). 뗏목은 수평으로만 놓이므로 yaw 하나면 자세가 정해진다.</summary>
        public float yaw;

        /// <summary>바닥판 칸 수(0 ~ RaftStructure.MaxBaseTiles). 복원 시 범위 밖 값은 잘린다.</summary>
        public int baseTileCount;

        /// <summary>장착 부품 비트 플래그((int)RaftPart). 돛=1 · 키=2 · 닻=4 · 노=8 · 모터=16.</summary>
        public int installedParts;

        /// <summary>
        /// 격자 순번대로 한 칸에 정수 하나. 하위 3비트 = RaftBaseTileKind(1=통나무 · 2=부력통 ·
        /// 3=드럼통), 8비트(값 8) = 갑판 바닥재가 깔림. 목록 길이는 baseTileCount와 같다.
        /// </summary>
        public List<int> baseTiles = new List<int>();

        /// <summary>
        /// [뗏목 v4 - **맨 끝에 추가만 했다**] 이 뗏목의 불변 식별자. 갑판 위에 지은 건축 조각이
        /// 이 값으로 자기 소속 뗏목을 되찾는다. 이 필드가 없는 옛 세이브는 ""로 읽히고, 그러면
        /// 복원이 대표 뗏목에 귀속시킨다 - 뗏목이 한 대뿐이던 시절과 정확히 같은 동작이다.
        /// </summary>
        public string raftId;

        /// <summary>뒤집힌 채 떠 있는가. 옛 저장에는 없어 false로 읽힌다.</summary>
        public bool capsized;
    }

    /// <summary>
    /// 저장 파일 하나에 담기는 전체 게임 상태.
    /// JsonUtility로 직렬화되므로 모든 필드가 값 타입이거나 [System.Serializable] 클래스여야 한다.
    /// B2-15 1단계: 플레이어가 설치한 구조물(모닥불/쉼터/물 증류기)의 위치·상태를 저장·복원 대상에
    /// 추가했다(structures 필드, 아래 StructureSaveEntry). 자원 노드 채집 상태와 위험 요소·사냥감의
    /// 처치/재등장 상태는 여전히 이번 범위에서 제외한다 - 둘 다 시드 기반 절차적 생성 순서에 의존하는
    /// "섬 인덱스 + 생성 순번" 키가 필요해 설계 난이도가 높고, 절반만 동작하는 상태로 남기는 위험을
    /// 피하기 위해 다음 배치로 미뤘다(자세한 내용은 SaveLoadController 보고 참고). 섬/자원/위험요소
    /// "배치"(위치) 자체는 worldSeed로 다시 생성되어 동일하게 재현되지만, 그 중 무엇을 이미
    /// 채집/처치했는지는 아직 기억하지 못한다.
    /// 하위호환: JsonUtility.FromJson은 대상 타입을 필드 초기값으로 먼저 만든 뒤 JSON에 있는 필드만
    /// 덮어쓰므로, structures처럼 나중에 추가된 필드가 없는 옛 세이브 파일을 불러와도 초기화 구문
    /// (= new List&lt;...&gt;())대로 빈 리스트가 되어 NullReferenceException 없이 안전하게 동작한다 -
    /// discoveredIslandIds/skills/inventory 등 기존 리스트 필드들도 이미 동일한 방식에 의존한다.
    /// [세이브 키 v2] 세이브 키 스키마 버전 필드(saveKeyVersion, 파일 맨 끝)가 하나 있다 - 절차 생성
    /// 개체(자원/위험요소/사냥감)의 키가 러닝 카운터에서 안정 해시(StableSpawnKey)로 바뀌면서 옛 목록을
    /// 구분하기 위해서다. 그 외 필드는 여전히 "추가만, 맨 끝에" 관례로 하위호환을 지킨다.
    /// </summary>
    [System.Serializable]
    public class SaveData
    {
        [Tooltip("섬/자원/위험요소 배치를 재현하기 위한 난수 시드")]
        public int worldSeed;

        [Tooltip("SurvivalClock의 경과 게임 내 시간(초)")]
        public float elapsedSeconds;

        [Tooltip("플레이어가 현재 위치한 섬 번호")]
        public int currentIslandId;

        [Tooltip("지금까지 발견한(방문한) 섬 번호 목록. worldSeed로 섬을 다시 만들면 IslandInstance가" +
            " 전부 새로 생성되어 isDiscovered가 초기값(false)으로 리셋되므로, 불러올 때 이 목록으로" +
            " 다시 발견 상태를 복원해야 미니맵 섬 목록이 방문 기록을 잃지 않는다.")]
        public List<int> discoveredIslandIds = new List<int>();

        [Tooltip("첫 엔딩(배 제작 완성) 달성 여부")]
        public bool hasCompletedFirstEnding;

        [Header("플레이어 위치")]
        public float playerX;
        public float playerY;
        public float playerZ;
        public float playerRotY;

        [Header("생존 수치")]
        public float health;
        public float maxHealth;
        public float hunger;
        public float thirst;
        public float sunstroke;
        public float oxygen;
        public bool isPoisoned;
        public bool isBleeding;
        public bool hasBrokenBone;

        [Header("스킬")]
        public List<SkillSaveEntry> skills = new List<SkillSaveEntry>();

        [Header("인벤토리")]
        public List<InventorySaveEntry> inventory = new List<InventorySaveEntry>();

        // ── 배 제작 진행 (제거됨) ──────────────────────────────────────────────────
        // 3단계 도면-작업대 배 시스템(BoatConstructionSystem)이 통째로 삭제되면서 여기 있던 다섯 필드
        // (boatCurrentStage / boatHasBlueprint / boatHighestCompletedStage / boatIsFullyComplete /
        // boatCollectedMaterials)도 함께 없앴다. **옛 세이브를 여는 데는 아무 문제가 없다** -
        // JsonUtility.FromJson은 대상 타입에 없는 JSON 키를 조용히 버리므로, 옛 파일의 boat* 값은
        // 읽히지 않고 사라질 뿐 예외도 경고도 나지 않는다. 새 뗏목 상태는 파일 맨 끝에 추가했다
        // (아래 raftBaseTileCount/raftInstalledParts - "추가만, 맨 끝에" 관례).

        [Header("경비행기 수리 진행")]
        public bool aircraftRepairComplete;

        // [B25] 건축 시스템(바닥/벽/문/창문)이 놓은 조각 전체. BuildingSystem이 스스로 JsonUtility로
        // 직렬화한 문자열을 그대로 담는다. **추가만 했다** - JsonUtility는 JSON에 없는 필드를 건드리지
        // 않으므로 옛 세이브를 읽으면 ""로 남고, RestoreFromJson은 ""/null에서 표만 비우고 끝낸다.
        public string buildStructureJson = "";
        public List<ItemCountEntry> aircraftCollectedMaterials = new List<ItemCountEntry>();

        [Header("설치 구조물 (B2-15 1단계)")]
        [Tooltip("플레이어가 설치한 모닥불/쉼터/물 증류기/제작대·용광로·베틀 각각의 위치·회전·상태 목록.")]
        public List<StructureSaveEntry> structures = new List<StructureSaveEntry>();

        [Header("자원 노드 채집 상태 (B3-4)")]
        [Tooltip("완전한 상태(remainingHarvestCount == maxHarvestCount)가 아닌 자원 노드만 기록한다.\n" +
            "특대 섬 하나에만 최대 수백 개의 노드가 나올 수 있어(섬 8개면 수천 개), 대부분을 차지하는" +
            " '아직 하나도 안 캔 노드'까지 전부 저장하면 세이브 파일이 불필요하게 커진다. 목록에 없는" +
            " (islandIndex, stableKey)는 '온전한 상태'로 간주한다(RestoreResourceNodes 참고).")]
        public List<ResourceNodeSaveEntry> partialResourceNodes = new List<ResourceNodeSaveEntry>();

        [Header("위험요소 처치 상태 (B3-5)")]
        [Tooltip("현재 처치되어(isDefeated) 재등장 대기 중인 위험 요소의 (islandIndex, stableKey) 키 목록.\n" +
            "모든 위험 요소 종류는 시간이 지나면 자동으로 재등장하므로(HazardSource.Update, 영구 제거되는" +
            " 종류 없음) '처치됨' 여부만 기록하면 충분하다. 재등장까지 남은 시간은 저장하지 않고 불러올 때" +
            " respawnTimer를 0으로 되돌린다 - 실시간(벽시계) 경과는 반영하지 않는다는 뜻이다. 자세한 근거는" +
            " SaveLoadController.RestoreHazardsAndCreatures 주석 참고.")]
        public List<SpawnKeySaveEntry> defeatedHazards = new List<SpawnKeySaveEntry>();

        [Header("사냥감 포획 상태 (B3-5)")]
        [Tooltip("현재 잡혀서(isCaught) 재등장 대기 중인 사냥감/물고기의 (islandIndex, stableKey) 키 목록.\n" +
            "위험 요소와 동일하게 '잡힘' 여부만 기록하고 재등장까지 남은 시간은 저장하지 않는다.")]
        public List<SpawnKeySaveEntry> caughtCreatures = new List<SpawnKeySaveEntry>();

        // ── 보관 상자 (배치 39) ────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다.** 기존 필드는 하나도 지우거나 이름을 바꾸지 않았다 - JsonUtility는
        // JSON에 없는 필드를 손대지 않으므로, 이 필드가 없던 옛 세이브를 불러오면 초기화 구문
        // (= new List<>())대로 빈 목록이 되어 경고 하나 없이 열린다(structures를 처음 넣을 때와 같은 관례).
        //
        // 상자는 건축 조각(buildStructureJson)이 아니라 여기에 담긴다. 조각 목록은 "격자 위 형상"만
        // 다루는데 상자는 등급과 내용물을 함께 실어야 하고, 두 곳에 다 쓰면 불러올 때 상자가 둘이 된다.
        // 격자 자리(공간/셀/층)와 회전은 그대로 저장하므로 조각과 같은 격자 위에 그대로 되살아난다.

        [Header("보관 상자 (배치 39)")]
        [Tooltip("설치된 보관 상자 각각의 격자 자리·회전·등급·내용물. 옛 세이브에는 이 필드가 없어" +
            " 빈 목록으로 읽히며, 그 경우 BuildingSystem.RestoreChests는 아무것도 하지 않는다.")]
        public List<ChestSaveEntry> storageChests = new List<ChestSaveEntry>();

        // ── 세이브 키 스키마 버전 ─────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 규칙). 이 필드가 없는 옛 세이브는 0으로 읽힌다.
        //
        // v2(현재): 자원 노드/위험 요소/사냥감의 세이브 키가 (islandIndex, spawnOrder=생성 순서
        // 러닝 카운터)에서 (islandIndex, stableKey=결정론적 안정 해시)로 바뀌었다(StableSpawnKey 참고).
        // v1(0으로 읽히는 세이브 포함) 파일의 partialResourceNodes/defeatedHazards/caughtCreatures는
        // 새 키와 대조할 수 없으므로 로드 시 **그 세 목록만** 버린다(경고 로그 1줄). 인벤토리·건축·
        // 상자·퀘스트·구조물 등 나머지는 전부 그대로 복원된다 - 월드 자체는 worldSeed로 재생성되는
        // 구조라 세 목록을 버려도 "채집/처치/포획 진행이 온전한 상태로 리셋"될 뿐 깨지는 것이 없다.
        // 마이그레이션은 하지 않는다(사용자가 옛 세이브 포기를 허락했다 - v1 spawnOrder를 새 키로
        // 환산하려면 당시 스폰 구성을 완벽 재현해야 해서 그 자체가 새 세금이 된다).
        [Tooltip("세이브 키 스키마 버전. 0(필드 없음)/1 = 옛 러닝 카운터 키, 2 = 안정 해시 키." +
            " 로드 시 2 미만이면 채집/처치/포획 목록만 버리고 나머지는 그대로 복원한다.")]
        public int saveKeyVersion;

        /// <summary>현재 세이브 키 스키마 버전. Save()가 기록하고 Load()가 비교한다.</summary>
        public const int CurrentSaveKeyVersion = 2;

        // ── 뗏목 (해안 건조) ────────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 관례). 이 필드가 없는 옛 세이브는 전부 0으로 읽히고,
        // 그것이 정확히 "아직 뗏목을 한 칸도 안 깔았다"는 뜻이라 별도 마이그레이션이 필요 없다.

        // [자유 배치 · v3] 뗏목이 한 대가 아니게 되면서 스칼라 세 필드로는 표현할 수 없게 됐다.
        // 아래 rafts 목록이 그 자리를 대신한다. 옛 필드는 **지웠다** - 세이브 호환을 유지하지 않기로
        // 한 결정(2026-08-19)에 따라 마이그레이션 코드를 남기지 않는다. 옛 세이브를 읽으면 rafts가
        // 비어 있어 "뗏목을 아직 한 대도 안 지었다"가 되고, 그건 크래시가 아니라 정상적인 무동작이다.

        // ── 콘텐츠 스키마 버전 ───────────────────────────────────────────────────────
        // saveKeyVersion과 **일부러 분리했다.** 그쪽은 "절차 생성 개체의 대조 키" 전용이고, 값이
        // 올라가면 로드 시 채집/처치/포획 목록을 통째로 버린다. 배→뗏목 전환은 그 목록들과 아무 관계가
        // 없으므로, 거기에 얹어서 올리면 멀쩡한 진행을 이유 없이 날리게 된다.
        [Tooltip("게임 콘텐츠 스키마 버전. 0(필드 없음) = 3단계 도면-작업대 배 시스템 시절의 세이브," +
            " 1 = 해안 뗏목 시스템(칸 수만 기록), 2 = 칸별 구성(종류·바닥재)까지 기록.\n" +
            "로드 시 0이면 배 진행이 사라졌다는 안내 로그를, 1이면 칸별 구성이 없어 통나무 바닥판으로" +
            " 승격했다는 안내 로그를 남긴다. 어느 경우든 그 외 모든 데이터는 그대로 복원한다.")]
        public int saveContentVersion;

        /// <summary>현재 콘텐츠 스키마 버전. v3 = 뗏목 자유 배치(여러 대 + 위치).</summary>
        public const int CurrentSaveContentVersion = 3;

        /// <summary>뗏목이 목록이 된 버전. 이 미만이면 rafts가 비어 있다(= 뗏목 없음).</summary>
        public const int RaftFreePlacementContentVersion = 3;

        /// <summary>3단계 도면-작업대 배 시스템이 사라진 버전(뗏목 도입). 이 미만이면 배 진행이 없어진다.</summary>
        public const int RaftContentVersion = 1;

        /// <summary>바닥판 칸별 구성이 들어간 버전. 이 미만이면 raftBaseTiles가 비어 있다.</summary>
        public const int RaftTileDetailContentVersion = 2;

        // ── 뗏목 바닥판 칸별 구성 (콘텐츠 v2) ──────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 관례). 이 필드가 없는 v1 세이브는 빈 목록으로 읽히고,
        // RaftStructure.ApplySavedState가 그 경우를 "통나무 바닥판 + 갑판 바닥재 n칸"으로 승격한다
        // (승격 규칙은 그 메서드 한 곳에만 있다 - 로드 경로마다 다르게 채우면 갑판이 갈라진다).
        //
        // 왜 raftBaseTileCount 하나로는 부족한가: 이제 칸마다 **종류**(통나무/부력통/드럼통)와
        // **갑판 바닥재 유무**가 따로 있고, 종류는 부력(항해 성능)까지 정한다. 칸 수만 저장하면
        // 드럼통 8칸으로 만든 뗏목이 불러오기 한 번에 통나무 8칸이 된다.

        [Header("뗏목 목록 (콘텐츠 v3 · 자유 배치)")]
        [Tooltip("월드에 세워진 뗏목들. 위치·방향까지 기록하므로 어디에 몇 대를 세우든 그대로 복원된다.")]
        public List<RaftSaveEntry> rafts = new List<RaftSaveEntry>();

        // ── 엔드게임 보스 ────────────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 관례 - 위 필드들과 같은 이유). 이 두 필드가 없는 옛
        // 세이브는 빈 목록으로 읽히고, BossCreature.ApplySavedProgress가 그것을 "아직 한 마리도
        // 잡지 않았다"로 읽는다. 정확히 옛 세이브의 진실이므로 마이그레이션이 필요 없다.
        //
        // **saveContentVersion을 올리지 않는다.** 그 값은 "복원 규칙이 달라졌다"는 신호이고
        // (뗏목 v1→v2가 그런 경우다 - 없던 정보를 승격해 채워야 했다), 여기서는 없으면 없는 대로
        // 정답이 나오므로 올릴 이유가 없다. 올리면 오히려 옛 세이브에 불필요한 안내 로그가 뜬다.
        //
        // 인덱스는 BossKind의 값 순서(0 = 거대 상어 / 1 = 대왕 곰치 / 2 = 심해 괴수)다. 그래서
        // BossKind에 값을 중간 삽입하면 저장된 진행도가 다른 보스로 옮겨 붙는다 - 그 enum 주석에
        // "맨 뒤에만 추가"라고 못 박아 둔 이유가 이것이다. 목록이 짧아도(옛 파일·손상 파일)
        // ApplySavedProgress가 길이를 확인하고 읽으므로 예외가 나지 않는다.
        //
        // bool 목록을 쓰는 이유: 보스가 3마리뿐이라 비트마스크로 접을 이득이 없고, JsonUtility가
        // List&lt;bool&gt;을 그대로 직렬화하므로 파싱 코드(= 버그 자리)가 필요 없다(raftBaseTiles와 같은 판단).

        [Header("엔드게임 보스")]
        [Tooltip("보스 3종의 처치 여부(인덱스 = BossKind). 처치한 보스는 다시 배치되지 않는다.")]
        public List<bool> bossDefeated = new List<bool>();

        [Tooltip("보스 3종의 전리품 수거 여부(인덱스 = BossKind). 셋을 모두 모으면 세 번째 엔딩" +
            "(정복)이 열린다. 처치했지만 아직 안 주운 전리품은 그 보스가 지키던 자리에 다시 놓인다.")]
        public List<bool> bossTrophyCollected = new List<bool>();

        // ── 훈연기 (식량 루프) ───────────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 관례 - 위 필드들과 같은 이유). 이 필드가 없는 옛 세이브는
        // 빈 목록으로 읽히고, 그것이 정확히 "아직 훈연기를 하나도 안 놓았다"는 뜻이라 마이그레이션이
        // 필요 없다. saveContentVersion도 올리지 않는다(bossDefeated와 같은 판단).
        //
        // **structures(StructureSaveEntry) 목록에 넣지 않고 별도 목록으로 나가는 이유는 하나다:**
        // 그쪽에 넣으려면 종류 구분자인 Data.StructureType에 값을 하나 추가해야 하는데 그 파일이 이
        // 작업의 락 밖이다(보고서 [막힘] 항목). 목록을 따로 두면 enum을 한 글자도 건드리지 않고
        // 저장할 수 있고, 기존 세 구조물의 복원 규칙도 한 줄도 바뀌지 않는다.

        [Header("훈연기 (식량 루프)")]
        [Tooltip("설치된 훈연기 각각의 위치·회전·불 상태·훈연 진행 상황.")]
        public List<SmokerSaveEntry> smokers = new List<SmokerSaveEntry>();

        // ── 지도 표식 (카토그래피) ────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 관례 - bossDefeated·smokers를 추가할 때와 완전히 같은
        // 판단). 이 필드가 없는 옛 세이브는 초기화식대로 **빈 목록**으로 읽히고, 그것이 정확히
        // "아직 지도에 아무 표식도 남기지 않았다"는 뜻이라 마이그레이션이 필요 없다.
        // saveContentVersion도 올리지 않는다 - 없으면 없는 대로 정답이 나오므로, 올리면 옛 세이브에
        // 불필요한 안내 로그만 뜬다(bossDefeated와 같은 근거).
        //
        // **표식이 없는 섬은 아예 항목을 만들지 않는다**(mark == 0은 저장하지 않는다). 섬이 50개라도
        // 실제로 표시를 남긴 몇 개만 실리므로 파일이 커지지 않고, 로드 쪽도 "목록에 없으면 표식 없음"
        // 한 줄로 끝난다.
        //
        // discoveredIslandIds와 나란히 두고 싶지만 그 자리는 파일 앞이라 손댈 수 없다(맨 끝 추가만).

        [Header("지도 표식 (카토그래피)")]
        [Tooltip("전체 지도([M])에서 섬에 남긴 표식. 표식을 지운 섬은 목록에 실리지 않는다.")]
        public List<IslandMarkSaveEntry> islandMarks = new List<IslandMarkSaveEntry>();

        // ── 밭 (농사) ─────────────────────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 관례 - bossDefeated·smokers·islandMarks를 추가할 때와
        // 완전히 같은 판단). 이 필드가 없는 옛 세이브는 초기화식대로 **빈 목록**으로 읽히고, 그것이
        // 정확히 "아직 밭을 하나도 놓지 않았다"는 뜻이라 마이그레이션이 필요 없다.
        // saveContentVersion도 올리지 않는다 - 그 값은 "기존 항목의 복원 규칙이 달라졌다"는 신호인데
        // (뗏목 v1→v2가 그런 경우다), 여기서는 기존 어떤 항목의 복원 규칙도 한 줄 바뀌지 않았다.
        // 올리면 옛 세이브에 불필요한 안내 로그만 뜬다(bossDefeated·smokers와 같은 근거).
        //
        // **structures(StructureSaveEntry) 목록에 넣지 않고 별도 목록으로 나가는 이유는 훈연기와 같다:**
        // 그쪽에 넣으려면 종류 구분자인 Data.StructureType에 값을 추가해야 하는데 그 파일이 이 작업의
        // 락 밖이다. 목록을 따로 두면 enum을 한 글자도 건드리지 않고 저장할 수 있다.

        [Header("밭 (농사)")]
        [Tooltip("설치된 밭 각각의 위치·회전과 심어 둔 작물·성장 진행도.")]
        public List<FarmPlotSaveEntry> farmPlots = new List<FarmPlotSaveEntry>();

        // ── 상태 이상의 남은 시간 ─────────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 관례). 이 필드가 없는 옛 세이브는 0으로 읽히고,
        // SurvivalStats.RestoreStatusEffects가 "상태는 켜져 있는데 0"을 처음 값(출혈 30초·중독 45초)으로 채운다.

        [Header("상태 이상 남은 시간")]
        [Tooltip("중독이 저절로 나을 때까지 남은 시간(초).")]
        public float poisonSecondsRemaining;

        [Tooltip("출혈이 저절로 멎을 때까지 남은 시간(초).")]
        public float bleedingSecondsRemaining;

        // ── 목표 완료 기록 ────────────────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다**(JsonUtility 관례). 이 필드가 없는 옛 세이브는 빈 목록으로 읽히고,
        // QuestSystem.RestoreCompleted가 현재 상태로 다시 판정한다. saveContentVersion은 올리지 않는다.

        [Header("목표 완료 기록")]
        [Tooltip("한 번 완료하면 유지되는 목표의 id 목록(QuestSystem).")]
        public List<string> completedQuestIds = new List<string>();

        // ── 지형 판 번호 ──────────────────────────────────────────────────────────────────
        // 지형이 바뀌면 옛 저장의 플레이어·건축물·상자 좌표가 땅속이나 공중이 된다. 옮겨 주지 않고
        // **불러오지 않는다**(사용자 결정, 2026-12-31: 옛 저장과의 호환은 포기한다). 이 필드가 없는
        // 저장은 0으로 읽혀 "이전 지형"이 된다. 파일은 지우지 않는다.

        [Header("지형 판 번호")]
        [Tooltip("저장할 때의 지형 판 번호. 지금 번호와 다르면 이어할 수 없다.")]
        public int terrainVersion;

        /// <summary>
        /// 지금 지형의 판 번호. **섬의 높이나 모양, 위치가 바뀌는 작업을 합칠 때마다 1씩 올린다**
        /// (색·재질·풀만 바뀌면 올리지 않는다). 올리면 그 전의 저장은 모두 이어할 수 없게 된다.
        /// </summary>
        public const int CurrentTerrainVersion = 10;

        // ── 본 엔딩 기록 ──────────────────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다.** 이 필드가 없는 옛 세이브는 0으로 읽히고, 엔딩을 이미 본 저장이면
        // EndingChecker.RestoreSeenEndings가 지금 성립해 있는 엔딩을 본 것으로 적는다.

        [Header("본 엔딩 기록")]
        [Tooltip("이미 본 엔딩의 비트마스크(비트 번호 = EndingKind 값).")]
        public int seenEndings;

        // **맨 끝에 추가만 했다.** 이 필드가 없는 옛 세이브는 빈 목록으로 읽히고, 애완동물이 없다는 뜻이다.

        [Header("애완동물")]
        [Tooltip("길들인 동물 목록. 야생 짐승과 친해지던 정도는 저장하지 않는다.")]
        public List<PetSaveEntry> pets = new List<PetSaveEntry>();

        // ── 깊은 바다 난파선 ──────────────────────────────────────────────────────────────
        // **맨 끝에 추가만 했다.** 이 필드가 없는 옛 세이브는 빈 목록으로 읽히고, 그때는 모든 지점이 가득 찬 상태다.

        [Header("깊은 바다 난파선")]
        [Tooltip("손댄 수거 지점의 남은 개수(DeepWreckSpawner).")]
        public List<DeepWreckLootEntry> deepWreckLoot = new List<DeepWreckLootEntry>();

        [Header("시작 비행기 잔해")]
        [Tooltip("손댄 수거 지점의 남은 개수(AirlinerWreck).")]
        public List<WreckLootEntry> wreckLoot = new List<WreckLootEntry>();

        // **맨 끝에 추가만 했다.** 이 필드가 없는 옛 세이브는 빈 목록으로 읽히고, 그때는 모든 지점이 가득 찬 상태다.

        [Header("해구")]
        [Tooltip("손댄 발광석과 조개의 남은 개수(DeepTrench).")]
        public List<DeepWreckLootEntry> trenchLoot = new List<DeepWreckLootEntry>();

        [Header("들에 놓아둔 것")]
        [Tooltip("통발과 새덫(FoodTrap).")]
        public List<FoodTrapSaveEntry> foodTraps = new List<FoodTrapSaveEntry>();

        [Tooltip("가방에서 내려놓은 물건(GroundBundle).")]
        public List<FieldCargoSaveEntry> groundBundles = new List<FieldCargoSaveEntry>();

        [Tooltip("끄는 궤짝(DragCrate).")]
        public List<FieldCargoSaveEntry> dragCrates = new List<FieldCargoSaveEntry>();
    }

    /// <summary>내려놓은 꾸러미나 궤짝 하나. 배 위의 것은 잔잔할 때의 자리로 적는다(DeckSeat.SavePosition).</summary>
    [System.Serializable]
    public class FieldCargoSaveEntry
    {
        public float posX, posY, posZ, yaw;
        public bool floating;
        public bool onDeck;
        [Tooltip("궤짝 등급. 꾸러미는 0.")]
        public int tier;
        public List<ChestItemSaveEntry> items = new List<ChestItemSaveEntry>();
    }

    /// <summary>통발이나 새덫 하나. kind = FoodTrapKind, depth = 놓은 자리의 물 깊이(m).</summary>
    [System.Serializable]
    public class FoodTrapSaveEntry
    {
        public int kind;
        public float posX, posY, posZ, yaw;
        public float depth;
        public float progressSeconds;
        public int caught;
        public bool baited;
    }

    /// <summary>시작 비행기 잔해의 수거 지점 하나. point = 오브젝트 이름.</summary>
    [System.Serializable]
    public class WreckLootEntry
    {
        public string point;
        public int remaining;

        /// <summary>이 지점의 남은 개수. 적혀 있지 않으면 -1(손대지 않음).</summary>
        public static int Find(List<WreckLootEntry> entries, string point)
        {
            for (int i = 0; entries != null && i < entries.Count; i++)
            {
                if (entries[i].point == point)
                    return entries[i].remaining;
            }
            return -1;
        }
    }

    /// <summary>깊은 난파선 수거 지점 하나. key = 섬 번호 x 100 + 지점 번호.</summary>
    [System.Serializable]
    public class DeepWreckLootEntry
    {
        public int key;
        public int remaining;
    }

    /// <summary>
    /// 밭 한 칸의 저장 항목.
    ///
    /// 작물 종류를 enum(FarmCropKind)이 아니라 **int로 저장한다** - raftInstalledParts / islandMarks와
    /// 같은 규약이다. 저장 계층에서 정수로 고정해 두면 나중에 열거자 이름이 바뀌어도 파일 형식이
    /// 흔들리지 않는다. 다만 **값 자체는 여전히 고정이다**(FarmCropKind 주석: 추가는 맨 끝에만) -
    /// 중간에 끼워 넣으면 저장된 야자 묘목이 해조류로 되살아난다. 모르는 값(미래 버전 파일)은
    /// FarmPlot.ApplySavedState가 "빈 밭"으로 떨어뜨린다.
    ///
    /// **마지막 정산 시각은 저장하지 않는다.** 불러오면 시계(elapsedSeconds)도 저장 시점으로 함께
    /// 되돌아가므로, 복원 후 첫 정산에서 현재 시계로 기준점을 다시 잡으면 경과가 정확히 0이 된다.
    /// 저장했다가 어긋나면 없던 시간이 통째로 자라 버리는 쪽이 더 위험하다(Shelter의 저장궤 정산이
    /// lastSettleSeconds를 일부러 빼 둔 것과 완전히 같은 판단이다).
    /// </summary>
    [System.Serializable]
    public class FarmPlotSaveEntry
    {
        [Header("위치/회전")]
        public float posX;
        public float posY;
        public float posZ;
        public float rotY;

        [Header("심어 둔 작물")]
        [Tooltip("작물이 심겨 있는지. false이면 아래 두 값은 무시된다(빈 밭).")]
        public bool hasCrop;

        [Tooltip("작물 종류(= FarmCropKind의 정수값). 0 = 야자 묘목 · 1 = 해조류 · 2 = 약초 · 3 = 고구마 · 4 = 옥수수 · 5 = 토마토 · 6 = 딸기.")]
        public int cropKind;

        [Tooltip("지금까지 쌓인 성장 시간(게임 내 초). 작물의 총 성장 시간에 도달하면 수확할 수 있다.")]
        public float growthSeconds;

        [Tooltip("물주기 효과가 남아 있는 시간(게임 내 초). 0이면 마른 상태다.")]
        public float wateredSecondsRemaining;

        [Tooltip("이번 수확에 쓸 거름을 줬는지.")]
        public bool fertilized;

        [Tooltip("이 포기에서 이미 거둔 횟수(여러 번 따는 작물).")]
        public int harvestsTaken;
    }

    /// <summary>
    /// 섬 하나에 남긴 지도 표식(카토그래피) 저장 항목.
    ///
    /// 섬 자체는 worldSeed로 다시 만들어지므로(IslandInstance는 매번 새 객체다) 표식도
    /// discoveredIslandIds와 **같은 방식**으로 islandId를 키 삼아 따로 저장해 두었다가 로드 후
    /// 되돌린다. 표식 종류를 enum이 아니라 int로 저장하는 이유는 raftInstalledParts와 같다 -
    /// 나중에 열거자 이름이 바뀌어도 저장 파일 형식이 흔들리지 않게 저장 계층에서는 정수로 고정한다.
    /// 값 규약(MinimapUI.IslandMark): 0 = 없음 · 1 = 고갈됨 · 2 = 자원 있음 · 3 = 위험.
    /// 모르는 값(미래 버전 파일)은 로드 쪽에서 "없음"으로 떨어진다.
    /// </summary>
    [System.Serializable]
    public class IslandMarkSaveEntry
    {
        public int islandId;
        public int mark;
    }

    /// <summary>
    /// 훈연기 한 대의 저장 항목.
    ///
    /// 불(점화 상태·남은 연료)은 훈연기가 같은 오브젝트에 달고 있는 Campfire의 값이다. 그래서 훈연기는
    /// **모닥불 목록(structures)에 저장되지 않는다** - SaveLoadController가 Campfire를 훑을 때 Smoker가
    /// 달린 것을 건너뛰고, 대신 이 항목이 불 상태까지 함께 싣는다(두 곳에 다 실으면 불러올 때 훈연기
    /// 자리에 모닥불이 하나 더 생긴다).
    ///
    /// 재료/완성품은 인벤토리(InventorySaveEntry)와 같은 관례대로 itemName + 개수로만 적는다
    /// (ItemData는 직렬화할 수 없다). 훈연은 개수만 의미가 있고 개체별 상태가 없으므로 접어도 잃는
    /// 정보가 없다 - 훈제품은 부패하지 않아 나이를 따로 실을 필요도 없다.
    /// </summary>
    [System.Serializable]
    public class SmokerSaveEntry
    {
        [Header("위치/회전")]
        public float posX;
        public float posY;
        public float posZ;
        public float rotY;

        [Header("불 (같은 오브젝트의 Campfire 값)")]
        public bool isLit;
        public float remainingFuelSeconds;

        [Header("훈연 진행")]
        [Tooltip("훈연대에 걸려 있는(아직 안 된) 재료의 이름+개수.")]
        public List<ItemCountEntry> pendingRaw = new List<ItemCountEntry>();

        [Tooltip("다 됐지만 아직 플레이어에게 넘기지 못한 완성품의 이름+개수.")]
        public List<ItemCountEntry> readyOutput = new List<ItemCountEntry>();

        [Tooltip("지금 처리 중인 재료의 진행 시간(초).")]
        public float progressSeconds;
    }

    /// <summary>
    /// 보관 상자 하나의 저장 항목. 좌표는 그 상자가 속한 **공간의 로컬 값**이다
    /// (Ground면 월드 좌표, Deck이면 뗏목 로컬 좌표 - 건축 조각의 BuildPieceSaveEntry와 같은 규약).
    /// </summary>
    [System.Serializable]
    public class ChestSaveEntry
    {
        [Tooltip("BuildSpace (0=지면 / 1=뗏목 갑판)")]
        public int space;

        [Header("격자 자리")]
        public int cellX;
        public int cellZ;

        [Tooltip("상자가 딛고 선 바닥의 층 번호")]
        public int level;

        [Header("좌표/회전")]
        public float posX;
        public float posY;
        public float posZ;
        public float yaw;

        [Tooltip("등급(0=소형 50칸 / 1=중형 100 / 2=대형 150 / 3=특대 200). 범위를 벗어난 값은 복원 시 잘린다.")]
        public int tier;

        [Tooltip("상자에 든 아이템(이름 + 개수 + 남은 사용 횟수).")]
        public List<ChestItemSaveEntry> items = new List<ChestItemSaveEntry>();

        [Tooltip("[뗏목 v4] 갑판 위 상자의 소속 뗏목 식별자. 지면 상자는 빈 문자열이다.")]
        public string raftId;
    }

    /// <summary>
    /// 상자에 든 아이템 한 줄. InventorySaveEntry와 같은 규약이다 - ItemData는 직렬화할 수 없으므로
    /// 이름으로 적어 두고 불러올 때 ItemDataRegistry로 되찾는다. 남은 사용 횟수가 다른 도구는
    /// 한 줄로 접지 않으므로(BuildingSystem.AppendChestItems) 내구도가 뭉개지지 않는다.
    /// </summary>
    [System.Serializable]
    public class ChestItemSaveEntry
    {
        public string itemName;

        [Tooltip("이 줄이 나타내는 개수. 0 이하이면 1개로 해석한다(InventorySaveEntry와 같은 안전장치).")]
        public int count = 1;

        public int remainingUses;

        [Tooltip("넣을 때의 부패 경과 시간(초). 상자 안에서는 늘지 않는다.")]
        public float spoilAgeSeconds;

        /// <summary>실제 개수. 0 이하는 1로 해석한다.</summary>
        public int Count => count > 0 ? count : 1;
    }

    /// <summary>스킬 하나의 저장 항목(종류, 레벨, 경험치).</summary>
    [System.Serializable]
    public class SkillSaveEntry
    {
        public SkillType type;
        public int level;
        public float experience;
    }

    /// <summary>인벤토리 아이템 하나의 저장 항목. ItemData 자체는 저장할 수 없으므로 이름으로 기록해두고,
    /// 불러올 때 이름으로 다시 ItemData 에셋을 찾아 연결한다.</summary>
    [System.Serializable]
    public class InventorySaveEntry
    {
        public string itemName;
        public int remainingUses;

        // ── 스택 (정착 배치 3) ───────────────────────────────────────────────────────────
        // **추가만 했다.** itemName/remainingUses는 이름·타입·의미 전부 그대로다.
        //
        // 옛 세이브 호환이 이 필드의 전부다: 예전에는 야자잎 42개가 항목 42줄로 나열됐고 그 줄들에는
        // count 키가 없다. JsonUtility는 JSON에 없는 필드를 건드리지 않으므로 그 줄들의 count는 0으로
        // 읽힌다 - 그래서 **필드를 직접 읽지 말고 반드시 Count 프로퍼티를 거쳐야 한다**(0을 1로 해석).
        // 이 폴백이 없으면 옛 세이브의 아이템이 전부 0개가 되어 통째로 사라진다.
        // 필드 초기값(= 1)에도 같은 안전장치를 걸어 뒀지만, JsonUtility가 역직렬화 시 생성자를 거치는지에
        // 의존하지 않기 위해 판정은 프로퍼티 쪽에 둔다.

        [Tooltip("이 항목이 나타내는 개수(스택). 0 이하이면 옛 세이브 형식으로 보고 1개로 해석한다.")]
        public int count = 1;

        /// <summary>실제 개수. 0 이하(= count 키가 없던 옛 세이브)는 1로 해석한다.</summary>
        public int Count => count > 0 ? count : 1;

        // ── 부패 (식량 루프) ─────────────────────────────────────────────────────────────
        // **추가만 했다.** 위 세 필드는 이름·타입·의미 전부 그대로다.
        //
        // 옛 세이브에는 이 키가 없어 0으로 읽히고, 0은 정확히 "갓 만든 것"이라는 뜻이다 -
        // 즉 **옛 세이브의 음식은 전부 신선한 상태로 복원된다**(마이그레이션 불필요, 안내 로그 불필요).
        // 그래서 saveContentVersion도 올리지 않는다(bossDefeated를 추가할 때와 같은 판단 - 없으면
        // 없는 대로 정답이 나오는 필드는 복원 규칙이 달라진 것이 아니다).
        //
        // 한 줄(=한 칸)에 값이 하나뿐인 것은 의도적이다. 스택의 신선도는 "그 칸에서 가장 오래된 것"
        // 하나로 정의돼 있으므로(InventoryStack.oldest 주석) 접을 때 잃는 정보가 없다. 복원하면 그 칸
        // 전체가 가장 오래된 것의 나이를 갖게 되는데, 이는 플레이어에게 불리한 방향이라 안전하다
        // (반대로 평균이나 최솟값을 쓰면 저장/불러오기를 반복해 신선도를 되돌리는 악용이 가능해진다).
        [Tooltip("이 줄의 부패 경과 시간(초). 그 칸에서 가장 오래된 것 기준이며, 0이면 갓 만든 것이다.")]
        public float spoilAgeSeconds;
    }

    /// <summary>아이템 이름 + 개수 쌍 (경비행기 수리 투입 재료·저장궤 내용물 등 수량 기반 저장에 사용).</summary>
    [System.Serializable]
    public class ItemCountEntry
    {
        public string itemName;
        public int count;
    }

    /// <summary>
    /// 플레이어가 설치한 구조물(모닥불/쉼터/물 증류기/제작대·용광로·베틀) 하나의 저장 항목.
    ///
    /// [제작 시설 3종 - 필드를 하나도 늘리지 않았다] 제작대/용광로/베틀은 위치·회전 외에 저장할 상태가
    /// 없다(연료도, 내용물도, 진행도도 없다). 그래서 StructureType에 값 셋을 **맨 끝에** 추가하는 것으로
    /// 끝났고, 이 클래스의 필드 목록은 예전과 완전히 동일하다 - 즉 세이브 파일의 JSON 스키마 자체가
    /// 바뀌지 않아, 새 세이브를 옛 빌드에서 열어도(그럴 일은 없지만) 깨지는 필드가 없다.
    /// 옛 세이브는 그저 type이 3~5인 항목이 없을 뿐이라 마이그레이션도, 버전 상승도 필요 없다
    /// (saveContentVersion을 올리지 않은 이유 - 그 값은 "복원 규칙이 달라졌다"는 신호이고, 여기서는
    /// 기존 항목의 복원 규칙이 한 줄도 달라지지 않았다. storageChests를 처음 넣을 때와 같은 판단이다).
    /// 세 종류 모두 필요한 필드가 조금씩 달라(Campfire는 점화 상태, WaterStill은 저장된 물), 종류별로
    /// 클래스를 나누는 대신 하나의 평평한(flat) 구조체에 전부 담고 type으로 구분한다 - JsonUtility는
    /// 다형성(상속 기반 직렬화)을 지원하지 않으므로, 이 프로젝트의 기존 저장 항목들(SkillSaveEntry,
    /// InventorySaveEntry, ItemCountEntry)과 동일하게 평평한 구조를 따랐다. 해당 없는 필드는 기본값
    /// (false/0)으로 남는다(예: Shelter 항목의 isLit/remainingFuelSeconds/storedWater는 항상 무시됨).
    /// </summary>
    [System.Serializable]
    public class StructureSaveEntry
    {
        [Tooltip("구조물 종류")]
        public StructureType type;

        [Header("위치/회전")]
        public float posX;
        public float posY;
        public float posZ;
        public float rotY;

        [Header("모닥불 전용")]
        public bool isLit;
        public float remainingFuelSeconds;

        [Header("물 증류기 전용")]
        public float storedWater;

        // ── 쉼터 전용 (정착 배치 1) ───────────────────────────────────────────────────────
        // **추가만 했다.** 기존 필드는 하나도 제거·개명하지 않았다 - JsonUtility는 JSON에 없는 필드를
        // 기본값으로 채우므로 필드 추가는 옛 세이브와 호환되지만(level 0 / slotMask 0으로 읽힌다),
        // 제거·개명은 그 필드를 통째로 잃는 파괴적 변경이다(AGENT_BRIEF 3장).

        [Header("쉼터 전용")]
        [Tooltip("쉼터 단계(1=쉼터 / 2=오두막 / 3=집). 이 필드가 없던 옛 세이브는 0으로 읽히며," +
            " Shelter.ApplySavedState가 0을 Lv1로 해석한다.")]
        public int level;

        [Tooltip("설치된 슬롯 비트마스크. bit0=문 / bit1=침상 / bit2=저장궤 (Shelter.SlotDoor 등 상수 참고).")]
        public int slotMask;

        // ── 저장궤 (정착 배치 2) ──────────────────────────────────────────────────────────
        // 여기도 **추가만 했다.** 리스트 필드는 초기화 구문(= new List<>())이 있으므로 이 필드가 없던
        // 옛 세이브를 읽어도 빈 리스트가 되어 NRE 없이 안전하다 - structures 필드를 처음 추가할 때와
        // 완전히 같은 관례다(이 파일 맨 위 하위호환 설명 참고). 저장궤가 없는 쉼터/모닥불/증류기
        // 항목에서는 세 필드 모두 비어 있는 채로 무시된다.
        //
        // 마지막 정산 시각(Shelter.lastSettleSeconds)은 **일부러 저장하지 않는다.** 불러오면 시계도
        // 저장 시점으로 함께 되돌아가므로, 복원 후 첫 정산에서 현재 시계로 기준점을 다시 잡으면
        // 경과가 정확히 0이 된다. 저장했다가 어긋나면 없던 시간이 통째로 익혀지는 쪽이 더 위험하다.

        [Header("쉼터 저장궤 전용 (정착 배치 2)")]
        [Tooltip("저장궤에 보관 중인 재료(연료/물통/생식품)의 이름+개수 목록.")]
        public List<ItemCountEntry> chestItems = new List<ItemCountEntry>();

        [Tooltip("저장궤가 밤사이 모아 둔, 아직 수거하지 않은 결과물(생수/익힌 음식)의 이름+개수 목록.")]
        public List<ItemCountEntry> chestYield = new List<ItemCountEntry>();

        [Tooltip("생식품 훈연 진행도(게임 내 초). dryingSecondsPerItem에 도달할 때마다 1개가 익는다.")]
        public float chestDryingProgress;
    }

    /// <summary>
    /// 절차적으로 생성되는 자원 노드/위험 요소/사냥감을 다시 가리키기 위한 안정적인 키.
    ///
    /// [세이브 키 v2] 실제 대조 키는 (islandIndex, stableKey)다. stableKey는
    /// StableSpawnKey.Compute(섬 번호, 종류 이름/HazardType, 그 종류 안에서의 생성 순번)의 순수 해시라,
    /// 다른 종류의 개수·순서가 바뀌어도(엔트리 추가/증량) 이 종류의 키는 밀리지 않는다 -
    /// v1 키였던 spawnOrder(섬 전체 러닝 카운터)가 콘텐츠 변경마다 "rng 소비 순서를 비트 단위로
    /// 보존해야 한다"는 세금을 강요하던 문제를 없앴다.
    /// spawnOrder 필드는 디버깅 참고용으로 계속 기록하지만 복원 대조에는 더 이상 쓰지 않는다
    /// (필드 제거는 파괴적 변경이라 하지 않는다 - 이 파일 상단 하위호환 관례 참고).
    /// 섬에 속하지 않는 개체(예: 상어)는 islandIndex가 -1일 수 있다.
    /// </summary>
    [System.Serializable]
    public class SpawnKeySaveEntry
    {
        public int islandIndex;
        public int spawnOrder;

        // [세이브 키 v2] **맨 끝에 추가만 했다.** 이 필드가 없는 옛(v1) 세이브는 0으로 읽히지만,
        // 어차피 로드 시 saveKeyVersion 검사에서 v1의 채집/처치/포획 목록은 통째로 버려지므로
        // 0 값이 대조에 쓰이는 일은 없다(SaveLoadController.Load 참고).
        [Tooltip("결정론적 안정 키. StableSpawnKey.Compute(islandIndex, 종류, 종류 내 순번)의 해시값.")]
        public int stableKey;
    }

    /// <summary>
    /// 자원 노드 하나의 부분/소진 채집 상태 저장 항목. SpawnKeySaveEntry에 남은 채집 가능 횟수를 더한
    /// 형태다 - 단순 bool(소진 여부)이 아니라 remainingHarvestCount 자체를 저장해, maxHarvestCount가
    /// 3인 노드를 1번만 캔 "부분 채집" 상태도 정확히 복원할 수 있게 했다.
    /// [세이브 키 v2] 대조 키는 (islandIndex, stableKey)다 - SpawnKeySaveEntry 주석 참고.
    /// </summary>
    [System.Serializable]
    public class ResourceNodeSaveEntry
    {
        public int islandIndex;
        public int spawnOrder;
        public int remainingHarvestCount;

        // [세이브 키 v2] 맨 끝에 추가만 했다(위 SpawnKeySaveEntry.stableKey와 같은 규칙).
        [Tooltip("결정론적 안정 키. StableSpawnKey.Compute(islandIndex, 아이템 이름, 종류 내 순번)의 해시값.")]
        public int stableKey;
    }

    /// <summary>
    /// [세이브 키 v2] 절차 생성 개체(자원 노드/위험 요소/사냥감)의 결정론적 안정 키 계산기.
    ///
    /// 키 공식: Hash(islandIndex, 종류 식별자, perTypeIndex)
    ///  - 종류 식별자: 자원/사냥감은 아이템 이름(문자열 → FNV-1a), 위험 요소는 (int)HazardType.
    ///  - perTypeIndex: **같은 종류 안에서** 몇 번째로 생성됐는지(0부터). 같은 종류 안에서만 세므로
    ///    다른 종류의 개수가 바뀌어도(엔트리 추가/증량) 이 종류의 키는 밀리지 않는다 - 이것이
    ///    v1 키(섬 전체 러닝 카운터 spawnOrder)와의 유일하고 결정적인 차이다.
    ///
    /// 순수 함수다: System.Random/UnityEngine.Random을 일절 쓰지 않고(월드 생성 rng 소비량 0),
    /// 같은 입력이면 언제나 같은 출력이다. 해시 구조는 이 프로젝트에 이미 있는
    /// HazardSpawner.IsBearCubIndividual(소수 곱 → xorshift-곱 finalizer)을 그대로 따랐다 -
    /// 입력 세 값이 전부 작은 정수라 단순 덧셈으로는 상관이 남기 때문에 섞는다.
    ///
    /// 충돌: int 해시라 이론상 충돌이 가능하다. (islandIndex, stableKey) 쌍으로 저장/대조하므로
    /// 실질 확률은 무시 가능한 수준이지만, 로드 시 같은 쌍이 2개 발견되면 SaveLoadController가
    /// 경고 로그를 남긴다(먼저 발견된 개체를 유지).
    /// </summary>
    public static class StableSpawnKey
    {
        /// <summary>위험 요소용: 종류 식별자가 정수((int)HazardType)인 형태.</summary>
        public static int Compute(int islandIndex, int typeId, int perTypeIndex)
        {
            unchecked
            {
                uint h = (uint)(islandIndex * 73856093) ^ (uint)(typeId * 19349663)
                    ^ (uint)(perTypeIndex * 83492791) ^ 0x9E3779B9u;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (int)h;
            }
        }

        /// <summary>자원 노드/사냥감용: 종류 식별자가 이름(아이템 이름 등 문자열)인 형태.</summary>
        public static int Compute(int islandIndex, string typeName, int perTypeIndex)
        {
            return Compute(islandIndex, HashName(typeName), perTypeIndex);
        }

        /// <summary>
        /// 문자열 → 결정적 int 해시(FNV-1a). string.GetHashCode()를 쓰지 않는 이유: .NET 런타임/버전에
        /// 따라 값이 달라질 수 있어(해시 무작위화) 세이브 파일에 남는 키로는 부적합하다. FNV-1a는
        /// 문자 값만으로 계산하는 순수 함수라 빌드/플랫폼이 바뀌어도 같은 이름이면 같은 값이다.
        /// </summary>
        public static int HashName(string name)
        {
            unchecked
            {
                uint h = 2166136261u;
                if (!string.IsNullOrEmpty(name))
                {
                    for (int i = 0; i < name.Length; i++)
                    {
                        h ^= name[i];
                        h *= 16777619u;
                    }
                }
                return (int)h;
            }
        }
    }
}
