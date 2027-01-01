using UnityEngine;
using MakeGame.Data;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>
    /// 섬에 배치되는 채집 가능한 자원 하나(나무, 바위, 덤불 등)를 나타낸다.
    /// 상호작용 시 지정된 재료 아이템을 인벤토리에 지급하고 채집 스킬 경험치를 준다.
    /// 채집 가능 횟수가 모두 소진되면 일정 시간 후 다시 채집 가능한 상태로 재생된다.
    /// </summary>
    public partial class ResourceNode : MonoBehaviour
    {
        [Tooltip("이 노드를 채집했을 때 얻는 재료 아이템")]
        public ItemData yieldItem;

        [Tooltip("1회 채집 시 얻는 재료 개수")]
        public int yieldPerHarvest = 1;

        [Tooltip("재생되기 전까지 채집 가능한 총 횟수")]
        public int maxHarvestCount = 3;

        [Tooltip("현재 남은 채집 가능 횟수")]
        public int remainingHarvestCount = 3;

        [Tooltip("채집 시 지급할 채집(Harvesting) 스킬 경험치")]
        public float harvestExperience = 5f;

        [Tooltip("모두 소진된 뒤 다시 채집 가능해지기까지 걸리는 시간(초)")]
        public float respawnSeconds = 60f;

        [Tooltip("채집에 도구가 필요한지 여부. true면 requiredTool을 인벤토리에 보유해야 채집할 수 있다.")]
        public bool requiresTool = false;

        [Tooltip("채집에 필요한 도구 아이템 (requiresTool이 true일 때만 사용, 예: 손도끼)")]
        public ItemData requiredTool;

        // [game-designer 요청 - Design_BalancePass 3장] 보너스 도구(가산 방식). requiredTool과 목적이
        // 정반대라는 점이 이 두 필드의 전부다:
        //   requiredTool = 없으면 채집이 "거부"된다(GetHarvestFailure.MissingTool).
        //   bonusTool    = 없어도 채집은 100% 성공하고, 있으면 수확량만 늘어난다.
        // 그래서 bonusTool은 GetHarvestFailure에 절대 들어가지 않는다 - 판정에 한 번이라도 들어가는
        // 순간 "도구를 잃으면 그 자원 경로가 통째로 죽는다"는 잠금 위험이 되살아나고, 3장의 잠금 반증
        // (최악의 결과가 '느려짐'이지 '경로 소멸'이 아니다)이 무효가 된다.
        //
        // 기본값이 곧 "보너스 없음"이다(bonusTool = null, bonusYieldPerHarvest = 0). 두 조건을 AND로
        // 묶어 검사하므로 둘 중 어느 쪽이 비어 있어도 가산은 0이다 - 이 필드들이 추가되기 전부터
        // 존재하던 씬/세이브의 노드는 역직렬화 시 어느 쪽으로 채워지든(초기화식 값이든 0/null이든)
        // 결과가 같아서, 씬을 고치기 전까지 기존 동작이 1도 바뀌지 않는다.
        [Tooltip("보유하고 있으면 이 노드의 채집량이 늘어나는 보너스 도구 (예: 야자잎에 칼).\n" +
            "requiredTool과 달리 없어도 채집은 정상적으로 성공한다 - 수확량 가산에만 관여한다.")]
        public ItemData bonusTool;

        [Tooltip("bonusTool을 보유했을 때 1회 채집당 추가로 얻는 개수. 0이면 보너스가 없다(기본값).")]
        public int bonusYieldPerHarvest = 0;

        // B3-3: 이 노드를 배치한 섬 번호와, 그 섬 안에서 몇 번째로 생성됐는지(생성 순번). 절차적으로
        // 생성되는 노드라 고유한 프리팹/에셋 식별자가 없다. -1은 "아직 스포너가 설정하지 않음"을
        // 뜻하는 안전한 기본값(스포너 밖에서 수동으로 생성된 노드가 있어도 크래시하지 않도록).
        //
        // [세이브 키 v2] 세이브 키는 더 이상 (islandIndex, spawnOrder)가 아니라 (islandIndex, stableKey)다
        // (아래 stableKey 주석 참고). spawnOrder는 (1) "스포너가 만든 노드"의 판별값(음수면 세이브 제외 -
        // SaveLoadController.SaveResourceNodes)과 (2) 디버깅 참고용으로만 남는다. public 필드라 제거하지
        // 않는다(AGENT_BRIEF 2장).
        [Tooltip("이 노드를 배치한 섬 번호(IslandInstance.islandId). 세이브 키의 앞부분.")]
        public int islandIndex = -1;

        [Tooltip("이 섬 안에서 몇 번째로 생성된 노드인지(생성 순번, 0부터). 음수면 스포너 밖에서 생성된" +
            " 노드라는 뜻으로 세이브 대상에서 제외된다. v2부터 세이브 대조 키로는 쓰이지 않는다.")]
        public int spawnOrder = -1;

        // [세이브 키 v2] 결정론적 안정 키. 스포너가 StableSpawnKey.Compute(islandIndex, 아이템 이름,
        // 같은 아이템 안에서의 생성 순번)으로 계산해 붙인다. 같은 종류 안에서만 순번을 세므로, 다른
        // 종류의 개수·순서가 바뀌어도(엔트리 추가/증량) 이 노드의 키는 밀리지 않는다 - spawnOrder
        // (섬 전체 러닝 카운터)가 강요하던 "rng 소비 순서 보존" 세금이 세이브 키에 관한 한 사라졌다.
        [Tooltip("결정론적 안정 세이브 키(StableSpawnKey.Compute 해시). 0은 '스포너가 아직 설정하지 않음'.")]
        public int stableKey = 0;

        /// <summary>손으로 따는 열매인지. 정제 칼이나 손도끼가 있어도 수확량이 두 배가 되지 않는다.</summary>
        [System.NonSerialized] public bool handPicked = false;

        /// <summary>다 따면 숨기고 다시 열리면 켜는 열매 모델. 열매 식물만 갖는다(IslandResourceSpawner.Fruits.cs).</summary>
        [System.NonSerialized] public GameObject[] ripeVisuals;

        /// <summary>지금 딸 수 없을 때만 보이는 모습(갓을 오므린 달빛버섯). 없으면 비워 둔다.</summary>
        private GameObject unripeVisual;

        private float respawnTimer = 0f;

        // [채집 스킬] 확률 수치 자체는 여기에 두지 않는다 - 스킬 효과 수치의 단일 소스는
        // PlayerSkills(GetHarvestingBonusYieldChance)이며, Lv1 4% ~ Lv10 40%다. 곱배율이 아니라
        // 확률 가산이라 기대 수확량은 최대 +40%에 그치고, 정제 도구의 2배와 곱해져도 폭주하지 않는다
        // (정제 2배 × 스킬 기대 1.4배 = 2.8배가 상한).
        //
        // 이 확률은 GetEffectiveYield에 절대 들어가지 않는다 - 그 메서드는 조준 프롬프트가 매 프레임
        // 부르는 **결정론적** 표시값이고(호출마다 숫자가 흔들리면 "1회당 N개" 표시가 깜빡인다),
        // 인벤토리 여유 검사(GetHarvestFailure의 CanAccept)도 같은 값을 쓰기 때문이다. 실제 주사위는
        // 채집이 성공한 뒤 Harvest() 안에서 딱 한 번 굴린다.

        /// <summary>이 노드에 실루엣 보강 파츠를 이미 붙였는지(중복 생성 방지용).</summary>
        private bool silhouetteBuilt = false;

        /// <summary>
        /// 노드 하나가 쓸 수 있는 프리미티브 총 개수 상한(루트 포함). 섬 하나에 자원 노드가 수십 개
        /// 깔리므로(씬 실측 배율 1/2/3/4 × baseCount 합계 20 = 특대 섬 기준 80개 안팎) 노드당 파츠가
        /// 하나 늘 때마다 드로우콜이 80개씩 늘어난다. 아래 실루엣 보강은 항상 이 예산 안에서만 파츠를
        /// 추가하고, 예산이 남지 않으면 아무 것도 하지 않는다.
        /// </summary>
        private const int MaxVisualPrimitives = 4;

        /// <summary>
        /// [B28] "한 그루가 아니라 한 무리"로 조립하는 초목 노드의 예산(루트 포함).
        ///
        /// 왜 예산을 올려도 되는가 - 판돈을 다른 데서 갚았다:
        ///  (1) 머티리얼이 파츠마다 하나씩 생기던 것을 (색+텍스처)당 하나로 공유하게 바꿨다.
        ///      특대 섬 하나에서만 머티리얼 인스턴스가 약 320개였는데, 지금은 월드 전체(섬 9개)가
        ///      40개 안팎을 나눠 쓴다.
        ///  (2) 마디·옹이·잎맥처럼 예전에는 파츠를 겹쳐서 흉내 내던 디테일이 전부 메시 안으로 들어갔다.
        ///      대나무 줄기 하나에 마디가 5개 있어도 파츠는 1개다(예전엔 마디 하나가 파츠 하나였다).
        ///  (3) 코코넛 여분 열매를 0~2 → 0~1로 줄이고, 메시를 공유해 GPU 인스턴싱이 걸리게 했다.
        /// 실측(특대 섬, 자원 13종 × 노드 100개): 총 파츠 319 → 373 (+17%), 머티리얼 319 → 0(전부 공유).
        ///
        /// 이 예산은 **대나무·나뭇가지·야자잎·돌조각**에만 준다. 나머지 자원은 예전 그대로 4개다.
        /// </summary>
        private const int ClumpVisualPrimitives = 8;

        /// <summary>현재 채집이 가능한 상태인지 여부(남은 횟수가 있는지).</summary>
        public bool CanHarvest => remainingHarvestCount > 0 && !IsClosedForDay;

        /// <summary>밤에만 피는 자원인지(달빛버섯).</summary>
        [System.NonSerialized] public bool nightOnly = false;

        /// <summary>밤에만 피는 자원인데 지금이 낮인지.</summary>
        private bool IsClosedForDay => nightOnly && !NightRules.IsNight;

        /// <summary>
        /// [game-designer 최우선 요청] 채집 시도가 거부된 이유. Harvest()가 그냥 false를 반환하던 시절에는
        /// "왜 안 되는지"를 아무도 알 수 없었고(소리도 문구도 없었다) 플레이어는 그것을 버그로 읽었다.
        ///
        /// None을 제외한 값은 전부 "지금은 안 되지만 조건만 갖추면 된다"는 뜻이며, 밸런스 조건 자체는
        /// 예전과 100% 동일하다 - 이 enum은 이미 존재하던 판정의 결과를 이름 붙여 밖으로 내보낼 뿐이다.
        /// </summary>
        public enum HarvestFailure
        {
            /// <summary>실패가 아니다 - 지금 채집할 수 있다.</summary>
            None = 0,

            /// <summary>남은 채집 횟수가 0이다. respawnSeconds가 지나면 저절로 다시 찬다.</summary>
            Depleted = 1,

            /// <summary>requiredTool(예: 손도끼)을 인벤토리에 갖고 있지 않다.</summary>
            MissingTool = 2,

            /// <summary>인벤토리 참조가 없다(호출부 배선 오류). 플레이어가 해결할 수 있는 사유가 아니다.</summary>
            NoInventory = 3,

            /// <summary>이 노드에 지급할 yieldItem이 설정되지 않았다(스포너/데이터 오류). 역시 플레이어 잘못이 아니다.</summary>
            NoYieldItem = 4,

            /// <summary>
            /// 인벤토리에 빈 칸이 없어 수확물을 받을 수 없다.
            /// [B18] 용량 도입과 함께 생겼다. 이 검사가 없으면 Harvest()가 remainingHarvestCount를
            /// 깎은 뒤 AddItem이 조용히 거부해 **수확물이 증발한다** - 이 프로젝트가 이미 낸
            /// "채집이 반응 없이 무시된다" 사고와 같은 유형이다.
            /// </summary>
            InventoryFull = 5,

            /// <summary>밤에만 피는 자원인데 지금은 낮이다.</summary>
            OnlyAtNight = 6,
        }

        /// <summary>
        /// 채집 시도가 실패한 순간 발생한다. 첫 인자는 실패한 노드, 둘째는 그 사유다.
        /// 화면 표시(조준 시 사유 문구)는 InteractionPromptUI가 이미 담당하므로 이 이벤트는
        /// "E를 실제로 눌렀는데 거부당한 순간"에만 발생한다 - 조준만 하고 있을 때는 발생하지 않는다.
        /// 튜토리얼 힌트·실패 로그·통계 수집처럼 나중에 붙는 시스템이 구독할 수 있게 열어 둔다.
        ///
        /// 주의(static 이벤트): 씬을 다시 로드해도 구독은 자동으로 끊기지 않는다. 씬과 함께 생성되는
        /// MonoBehaviour가 구독한다면 반드시 OnDisable/OnDestroy에서 -= 로 해제할 것. 해제하지 않으면
        /// 파괴된 오브젝트를 가리키는 델리게이트가 남아 사망 후 재시작 시 MissingReferenceException이 난다.
        /// </summary>
        public static event System.Action<ResourceNode, HarvestFailure> HarvestFailed;

        /// <summary>
        /// 채집이 성공한 순간 발생한다(인자는 성공한 노드). 성공 효과음/파티클은 Harvest 안에서 이미
        /// 처리하므로 이 이벤트는 부가 시스템(퀘스트 진행도 등)을 위한 것이다.
        /// static 이벤트 해제 주의사항은 HarvestFailed와 동일하다.
        /// </summary>
        public static event System.Action<ResourceNode> Harvested;

        /// <summary>
        /// 스포너가 yieldItem을 채워 넣은 뒤(AddComponent 직후 대입되므로 Awake 시점에는 아직 비어 있다)
        /// 실행되는 시각 보강 단계. 게임플레이 값은 일절 건드리지 않는다.
        /// </summary>
        private void Start()
        {
            BuildSilhouetteAccents();
            SetUpLook();
        }

        /// <summary>
        /// 매 프레임 자동으로 재생 타이머를 진행시킨다.
        /// </summary>
        private void Update()
        {
            Tick(Time.deltaTime);
            UpdateRipeVisuals();
            UpdateLook(Time.deltaTime);
        }

        /// <summary>남은 횟수에 맞춰 열매를 켜고 끈다. 저장을 불러와 횟수가 바뀐 때에도 따라간다.</summary>
        private void UpdateRipeVisuals()
        {
            if (ripeVisuals == null)
                return;

            for (int i = 0; i < ripeVisuals.Length; i++)
            {
                // 여러 번 따는 버섯은 딴 만큼 갓이 줄어든다.
                bool show = CanHarvest && i * maxHarvestCount < ripeVisuals.Length * remainingHarvestCount;
                if (ripeVisuals[i] != null && ripeVisuals[i].activeSelf != show)
                    ripeVisuals[i].SetActive(show);
            }

            if (unripeVisual != null && unripeVisual.activeSelf == CanHarvest)
                unripeVisual.SetActive(!CanHarvest);
        }

        /// <summary>
        /// 자원 종류별로 "멀리서 실루엣만 보고 무엇인지 알 수 있게" 하는 보강 파츠를 붙인다.
        ///
        /// 왜 필요한가: IslandResourceSpawner.GetNodeShape가 이미 종류별로 프리미티브를 나눠 놓았지만,
        /// 실측해 보면 천조각(0.55×0.05×0.40)·부싯돌(0.32×0.10×0.42)·금속조각(0.50×0.06×0.34)이 전부
        /// "지면에 깔린 납작한 판"이라 20m 밖에서는 같은 형태다. 셋 다 크기도 0.3~0.5m로 비슷하다.
        /// 색(UIBuilder.GetItemCategoryColor)만으로는 (a) 색맹 대응이 안 되고 (b) 야간(nightIntensity
        /// 0.10)에는 색 자체가 읽히지 않는다 - ArtDirection 2장이 "형태 종류 + 배치 패턴"을 유일한
        /// 실루엣 전략으로 못박은 이유가 이것이다. 그래서 여기서는 색이 아니라 "높이"와 "형태 종류"를
        /// 각각 다르게 배분한다: 서 있는 천 / 각진 돌 파편 더미 / 세로 표식 막대.
        ///
        /// 특별 자원(금속조각·부력통·엔진부품)에는 공통으로 밝은 세로 표식 막대를 세운다. 이 셋은
        /// 대형 섬 이상에서만 나오고(금속조각은 손도끼까지 필요) 배 2·3단계와 경비행기 수리의 핵심
        /// 재료라, 못 찾으면 진행이 그대로 막힌다. 반면 실제 크기는 0.3~0.5m로 일반 자원 중에서도
        /// 작은 축이라 지면 잡동사니에 파묻힌다. 세로 0.95m 막대는 이 자원군에만 쓰는 전용 신호이며
        /// (다른 자원에는 절대 붙이지 않는다), 높이 + 밝은 미색이라 색과 무관하게, 밤에도 읽힌다.
        ///
        /// 게임플레이 영향 없음: 여기서 만드는 파츠는 StructureVisualBuilder.CreateVisualPart가
        /// 콜라이더를 즉시 제거한 순수 시각 오브젝트다. 채집 판정은 루트의 콜라이더 하나뿐이라
        /// 상호작용 범위/채집량/리스폰은 1도 바뀌지 않는다.
        /// </summary>
        private void BuildSilhouetteAccents()
        {
            if (silhouetteBuilt || yieldItem == null)
                return;
            silhouetteBuilt = true;

            Vector3 scale = transform.localScale;
            if (scale.x <= 0.0001f || scale.y <= 0.0001f || scale.z <= 0.0001f)
                return;

            // 루트 프리미티브의 바닥이 중심에서 몇 미터 아래인지. 큐브/구는 로컬 반높이가 0.5이고
            // 실린더/캡슐은 1이다(메시 높이가 2단위) - 이 차이를 반영하지 않으면 세워 붙인 파츠가
            // 공중에 뜨거나 땅에 묻힌다(IslandResourceSpawner.GetHalfHeight와 같은 보정).
            float bottom = -RootTopLocalY() * scale.y;
            int used = 1 + transform.childCount; // 루트 + 스포너가 이미 붙여둔 디테일 파츠

            switch (yieldItem.itemName)
            {
                case "금속조각":
                case "부력통":
                case "엔진부품":
                    // 엔진부품은 스포너가 볼트를 3~6개 붙여 이미 예산(4개)을 넘긴 상태다. 볼트는
                    // 5m 안에서만 보이는 근접 디테일이고 표식 막대는 20m 밖 식별용이므로,
                    // ArtDirection 2장 "디테일 밀도 규칙"(폴리곤은 언제나 멀리서 안 보이는 쪽에서 아낀다)
                    // 에 따라 볼트 개수를 줄여 그 예산을 막대에 넘긴다.
                    used = TrimDetailChildren(used, VisualBudget() - 1);
                    AddSalvageMarker(scale, bottom, ref used);
                    break;

                case "천조각":
                    // 납작한 판 + 위로 선 천자락 → 옆에서 봤을 때 ㄴ자. 같은 "납작한 판" 3종 중
                    // 유일하게 위로 솟은 부드러운 면을 갖는다.
                    AddAccent(ref used, "ClothFlap", PrimitiveType.Cube, scale,
                        new Vector3(-0.12f, bottom + 0.17f, 0.02f), new Vector3(0.30f, 0.34f, 0.03f),
                        StructureVisualBuilder.PalmFiber, "leaf");
                    break;

                case "부싯돌":
                    // 각진 파편이 서로 겹쳐 쌓인 낮은 더미. 천조각(부드럽게 선 면)·금속조각(세로 막대)과
                    // 달리 "낮고 각진 덩어리"로 읽힌다.
                    // [B28] 매끈한 큐브 → 정이십면체를 깨뜨린 파편 메시. 파츠 개수는 그대로 2개인데
                    // 면이 20개로 갈라져 "쪼개진 석기"로 읽힌다(밀도만 올리라는 이번 지시의 4순위).
                    AddAccent(ref used, "Shard1", PrimitiveType.Cube, scale,
                        new Vector3(0.06f, bottom + 0.07f, 0.04f), new Vector3(0.17f, 0.15f, 0.11f),
                        StructureVisualBuilder.WeatheredStone, "rock", ResourceVisualLibrary.StoneFlakeUnit(1));
                    AddAccent(ref used, "Shard2", PrimitiveType.Cube, scale,
                        new Vector3(-0.10f, bottom + 0.045f, -0.05f), new Vector3(0.11f, 0.10f, 0.17f),
                        ResourceVisualLibrary.Shade(StructureVisualBuilder.WeatheredStone, 0.8f), "rock",
                        ResourceVisualLibrary.StoneFlakeUnit(2));
                    break;

                case "코코넛":
                    // 모델에는 꼭지 받침이 들어 있다. 모델을 못 찾아 구로 보일 때만 꼭지 하나로 "열매"임을 표시한다.
                    if (ResourceVisualLibrary.CoconutUnit(0) != null)
                        break;
                    AddAccent(ref used, "Husk", PrimitiveType.Cube, scale,
                        new Vector3(0.04f, -bottom + 0.03f, 0.03f), new Vector3(0.07f, 0.09f, 0.07f),
                        ResourceVisualLibrary.Shade(StructureVisualBuilder.Driftwood, 0.8f), "thatch");
                    break;

                case "천둥석":
                    // 어두운 돌에서 솟은 푸른 결정 세 개. 현실에 없는 돌이라 밤에도 보이게 빛난다.
                    if (thunderGlow == null)
                        thunderGlow = CreateGlowMaterial(new Color(0.40f, 0.68f, 1f), 1.4f);
                    AddGlowAccent(ref used, "Crystal1", PrimitiveType.Cube, scale, new Vector3(0.02f, bottom + 0.36f, 0f),
                        new Vector3(0.13f, 0.42f, 0.13f), thunderGlow, ResourceVisualLibrary.StoneFlakeUnit(0));
                    AddGlowAccent(ref used, "Crystal2", PrimitiveType.Cube, scale, new Vector3(-0.14f, bottom + 0.27f, 0.06f),
                        new Vector3(0.10f, 0.28f, 0.10f), thunderGlow, ResourceVisualLibrary.StoneFlakeUnit(1));
                    AddGlowAccent(ref used, "Crystal3", PrimitiveType.Cube, scale, new Vector3(0.13f, bottom + 0.24f, -0.09f),
                        new Vector3(0.09f, 0.24f, 0.09f), thunderGlow, ResourceVisualLibrary.StoneFlakeUnit(2));
                    break;

                case "불씨버섯":
                    // 주황빛 갓을 쓴 큰 버섯과 곁에 난 작은 버섯.
                    if (emberGlow == null)
                        emberGlow = CreateGlowMaterial(new Color(1f, 0.42f, 0.14f), 1.1f);
                    AddGlowAccent(ref used, "Cap", PrimitiveType.Sphere, scale, new Vector3(0f, bottom + 0.27f, 0f),
                        new Vector3(0.36f, 0.18f, 0.36f), emberGlow, null);
                    AddAccent(ref used, "SmallStem", PrimitiveType.Cube, scale, new Vector3(0.20f, bottom + 0.06f, 0.08f),
                        new Vector3(0.05f, 0.12f, 0.05f), new Color(0.88f, 0.80f, 0.68f), "noise");
                    AddGlowAccent(ref used, "SmallCap", PrimitiveType.Sphere, scale, new Vector3(0.20f, bottom + 0.14f, 0.08f),
                        new Vector3(0.17f, 0.10f, 0.17f), emberGlow, null);
                    break;

                case "흑요석":
                    // 검은 유리 조각 세 개. 매끈해서 햇빛을 받으면 번뜩인다.
                    if (obsidianGlass == null)
                        obsidianGlass = CreateGlossMaterial(new Color(0.07f, 0.06f, 0.09f), 0.88f);
                    AddGlowAccent(ref used, "Shard1", PrimitiveType.Cube, scale, new Vector3(0.03f, bottom + 0.30f, 0.02f),
                        new Vector3(0.22f, 0.40f, 0.18f), obsidianGlass, ResourceVisualLibrary.StoneFlakeUnit(0));
                    AddGlowAccent(ref used, "Shard2", PrimitiveType.Cube, scale, new Vector3(-0.17f, bottom + 0.20f, 0.08f),
                        new Vector3(0.18f, 0.26f, 0.16f), obsidianGlass, ResourceVisualLibrary.StoneFlakeUnit(1));
                    AddGlowAccent(ref used, "Shard3", PrimitiveType.Cube, scale, new Vector3(0.14f, bottom + 0.16f, -0.14f),
                        new Vector3(0.20f, 0.20f, 0.22f), obsidianGlass, ResourceVisualLibrary.StoneFlakeUnit(2));
                    break;

                case "송진":
                    // 그루터기 옆과 위에 맺힌 호박색 방울.
                    if (resinGloss == null)
                        resinGloss = CreateGlossMaterial(new Color(0.94f, 0.56f, 0.12f), 0.85f);
                    AddGlowAccent(ref used, "Drop1", PrimitiveType.Sphere, scale, new Vector3(0.02f, -bottom, 0.03f),
                        new Vector3(0.24f, 0.13f, 0.22f), resinGloss, null);
                    AddGlowAccent(ref used, "Drop2", PrimitiveType.Sphere, scale, new Vector3(0.13f, 0.06f, 0.07f),
                        new Vector3(0.13f, 0.24f, 0.13f), resinGloss, null);
                    AddGlowAccent(ref used, "Drop3", PrimitiveType.Sphere, scale, new Vector3(-0.10f, bottom + 0.12f, -0.11f),
                        new Vector3(0.14f, 0.18f, 0.14f), resinGloss, null);
                    break;

                case "소금":
                    // 더미 위로 솟은 소금 결정. 모래와 구별되게 각지고 희다.
                    AddAccent(ref used, "Crystal1", PrimitiveType.Cube, scale, new Vector3(0.05f, bottom + 0.17f, 0.02f),
                        new Vector3(0.14f, 0.16f, 0.14f), Color.white, "noise");
                    AddAccent(ref used, "Crystal2", PrimitiveType.Cube, scale, new Vector3(-0.13f, bottom + 0.13f, 0.09f),
                        new Vector3(0.10f, 0.10f, 0.10f), Color.white, "noise");
                    break;

                case "달빛버섯":
                    BuildMoonMushroom(scale, bottom);
                    break;

                case "비상식량":
                    // 상자를 두른 결속 밴드 - 자연물에는 없는 "사람이 묶어 포장한 것" 신호.
                    AddAccent(ref used, "Strap", PrimitiveType.Cube, scale,
                        Vector3.zero, new Vector3(scale.x + 0.03f, scale.y + 0.03f, 0.06f),
                        StructureVisualBuilder.SupplyKhaki, "leaf");
                    break;

                case "연료":
                    // 손잡이 - 주둥이(스포너가 붙임)와 짝을 이뤄 제리캔 실루엣을 완성한다.
                    AddAccent(ref used, "Handle", PrimitiveType.Cube, scale,
                        new Vector3(-0.06f, -bottom + 0.02f, 0f), new Vector3(0.10f, 0.05f, 0.20f),
                        StructureVisualBuilder.SalvageMetal, "metal");
                    break;

                // [B28] 나뭇가지(흩어진 잔가지 더미)·대나무(마디 있는 줄기 3~5개 한 포기)·야자잎(잎맥 있는
                // 잎 3장)·돌조각(각진 파편 무더기) 네 종류는 스포너가 이미 무리 단위로 조립한다
                // (IslandResourceSpawner.AddResourceDetailParts). 여기서 파츠를 더 얹을 이유가 없고,
                // 얹으면 ClumpVisualPrimitives 예산을 넘긴다.
            }
        }

        /// <summary>
        /// 특별 자원(배 제작/비행기 수리 핵심 재료) 공용 표식. 노드 옆에 밝은 미색 세로 막대를 세우고,
        /// 예산이 남으면 가로대를 하나 더해 "누가 꽂아둔 표식"으로 읽히게 한다(자연물에는 없는 형태).
        /// 막대는 루트의 실제 가로폭 바깥에 세워 자원 자체를 가리지 않는다.
        /// </summary>
        private void AddSalvageMarker(Vector3 scale, float bottom, ref int used)
        {
            const float markerHeight = 0.95f;
            float lateral = Mathf.Max(scale.x, scale.z) * 0.5f + 0.1f;

            AddAccent(ref used, "SalvageMarker", PrimitiveType.Cube, scale,
                new Vector3(lateral, bottom + markerHeight * 0.5f, 0.04f),
                new Vector3(0.06f, markerHeight, 0.06f), StructureVisualBuilder.SalvageMarkerWhite, "noise");

            AddAccent(ref used, "SalvageMarkerBar", PrimitiveType.Cube, scale,
                new Vector3(lateral, bottom + markerHeight * 0.86f, 0.04f),
                new Vector3(0.22f, 0.05f, 0.05f), StructureVisualBuilder.SalvageMarkerWhite, "noise");
        }

        /// <summary>
        /// 예산이 남아 있을 때만 시각 파츠 하나를 붙인다. worldOffset/worldSize는 전부 미터 단위로
        /// 적으면 되도록, 루트의 비균일 스케일을 여기서 나눠 보정한다(IslandResourceSpawner.AddPart와
        /// 같은 방식). 회전은 일부러 지원하지 않는다 - 루트가 비균일 스케일(예: 0.5×0.06×0.34)이라
        /// 회전한 자식은 전단(shear)으로 찌그러지기 때문이다(CreatureVisualBuilder.AddBearDetails와 같은 이유).
        /// </summary>
        private void AddAccent(ref int used, string name, PrimitiveType primitive, Vector3 scale,
            Vector3 worldOffset, Vector3 worldSize, Color color, string textureName, Mesh meshOverride = null)
        {
            if (used >= VisualBudget())
                return;

            Vector3 localPosition = new Vector3(worldOffset.x / scale.x, worldOffset.y / scale.y, worldOffset.z / scale.z);
            Vector3 localScale = new Vector3(worldSize.x / scale.x, worldSize.y / scale.y, worldSize.z / scale.z);

            // [B28] 색 오버로드(파츠마다 머티리얼을 새로 만든다) 대신 공유 머티리얼 오버로드를 쓴다.
            // 자원 노드가 만드는 머티리얼을 (색+텍스처)당 하나로 모으는 작업의 일부다
            // (IslandResourceSpawner.ResourceVisualLibrary 주석 참고).
            var part = StructureVisualBuilder.CreateVisualPart(transform, name, primitive, localPosition, localScale,
                ResourceVisualLibrary.GetMaterial(color, textureName));

            // meshOverride는 프리미티브의 로컬 규격(큐브 |v|<=0.5)을 지키는 메시라 worldSize 의미가 그대로다.
            if (part != null && meshOverride != null)
            {
                var filter = part.GetComponent<MeshFilter>();
                if (filter != null)
                    filter.sharedMesh = meshOverride;
            }

            used++;
        }

        /// <summary>
        /// 달빛버섯 한 무리를 붙인다. 낮에는 갓을 오므린 모습, 밤에는 갓을 펼치고 빛나는 모습만 보인다.
        /// 루트 원기둥은 채집 판정과 접지 계산에만 쓰고 그리지 않는다.
        /// </summary>
        private void BuildMoonMushroom(Vector3 scale, float bottom)
        {
            if (TryGetComponent(out MeshRenderer root))
                root.enabled = false;

            ripeVisuals = new GameObject[MoonMushroomModel.StalkCount];
            for (int i = 0; i < ripeVisuals.Length; i++)
                ripeVisuals[i] = AddMoonMushroomPart("Cap" + i, scale, bottom, MoonMushroomModel.Open(i), MoonMushroomModel.GlowMaterial());

            unripeVisual = AddMoonMushroomPart("Buds", scale, bottom, MoonMushroomModel.Closed(), MoonMushroomModel.DullMaterial());
            UpdateRipeVisuals();
        }

        private GameObject AddMoonMushroomPart(string name, Vector3 scale, float bottom, Mesh mesh, Material material)
        {
            GameObject part = StructureVisualBuilder.CreateVisualPart(transform, name, PrimitiveType.Cube,
                new Vector3(0f, bottom / scale.y, 0f), new Vector3(1f / scale.x, 1f / scale.y, 1f / scale.z), material);
            part.GetComponent<MeshFilter>().sharedMesh = mesh;
            return part;
        }

        // 빛나는 재료의 공용 머티리얼. 노드마다 만들지 않고 종류당 하나만 쓴다.
        private static Material thunderGlow;
        private static Material emberGlow;
        private static Material obsidianGlass;
        private static Material resinGloss;

        /// <summary>매끈하게 번들거리는 머티리얼을 만든다.</summary>
        private static Material CreateGlossMaterial(Color color, float smoothness)
        {
            Material material = StructureVisualBuilder.CreateColorMaterial(color, null);
            if (material.HasProperty("_Smoothness"))
                material.SetFloat("_Smoothness", smoothness);
            material.enableInstancing = true;
            return material;
        }

        /// <summary>스스로 빛나는 머티리얼을 만든다(UnderwaterCaveSpawner의 발광 산호와 같은 방식).</summary>
        public static Material CreateGlowMaterial(Color color, float intensity)
        {
            Material material = StructureVisualBuilder.CreateColorMaterial(color, "noise");
            material.EnableKeyword("_EMISSION");
            if (material.HasProperty("_EmissionColor"))
                material.SetColor("_EmissionColor", color * intensity);
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            material.enableInstancing = true;
            return material;
        }

        /// <summary>AddAccent와 같은 미터 단위로 빛나는 파츠 하나를 붙인다.</summary>
        private void AddGlowAccent(ref int used, string name, PrimitiveType primitive, Vector3 scale,
            Vector3 worldOffset, Vector3 worldSize, Material material, Mesh meshOverride)
        {
            if (used >= VisualBudget())
                return;

            var part = StructureVisualBuilder.CreateVisualPart(transform, name, primitive,
                new Vector3(worldOffset.x / scale.x, worldOffset.y / scale.y, worldOffset.z / scale.z),
                new Vector3(worldSize.x / scale.x, worldSize.y / scale.y, worldSize.z / scale.z), material);
            if (part != null && meshOverride != null)
                part.GetComponent<MeshFilter>().sharedMesh = meshOverride;
            used++;
        }

        /// <summary>
        /// 이 노드가 쓸 수 있는 프리미티브 총 개수(루트 포함). 무리로 조립하는 초목 4종만 예산이 크다
        /// (ClumpVisualPrimitives 주석에 예산을 어디서 갚았는지 적어 두었다).
        /// 스포너가 만든 파츠가 이미 예산을 채웠다면 아래 실루엣 보강은 아무 것도 하지 않는다 -
        /// 실제로 이 4종에는 보강 파츠가 하나도 없으므로 예산 초과가 발생하지 않는다.
        /// </summary>
        private int VisualBudget()
        {
            if (yieldItem == null)
                return MaxVisualPrimitives;

            switch (yieldItem.itemName)
            {
                case "대나무":
                case "나뭇가지":
                case "야자잎":
                case "돌조각":
                    return ClumpVisualPrimitives;
                default:
                    return MaxVisualPrimitives;
            }
        }

        /// <summary>
        /// 이미 붙어 있는 디테일 파츠를 뒤에서부터 지워 총 프리미티브 수를 keepTotal 이하로 낮추고,
        /// 남은 개수를 반환한다. Destroy는 프레임 끝에 반영되어 transform.childCount가 즉시 줄지 않으므로
        /// 개수는 반환값으로 직접 추적한다.
        /// </summary>
        private int TrimDetailChildren(int used, int keepTotal)
        {
            for (int i = transform.childCount - 1; i >= 0 && used > keepTotal; i--)
            {
                Destroy(transform.GetChild(i).gameObject);
                used--;
            }
            return used;
        }

        /// <summary>
        /// 루트 프리미티브의 로컬 반높이(큐브/구=0.5, 실린더/캡슐=1).
        ///
        /// [B28] 판별을 **메시 이름 접두어에서 실제 경계상자로** 바꿨다. 스포너가 자원별로 절차 메시를
        /// 갈아 끼우기 시작했는데(IslandResourceSpawner.ApplyRootMesh), 이름 검사는 그 메시를 전부
        /// "Cylinder로 시작하지 않으니 0.5"로 잘못 읽어 실린더 계열 자원의 파츠가 절반 높이에 붙는다.
        /// bounds.max.y는 내장 메시에서도 정확히 같은 값(실린더/캡슐 1, 큐브/구 0.5)을 주므로
        /// 기존 자원의 결과는 1mm도 바뀌지 않으면서 새 메시까지 자동으로 따라간다.
        /// </summary>
        private float RootTopLocalY()
        {
            var meshFilter = GetComponent<MeshFilter>();
            if (meshFilter != null && meshFilter.sharedMesh != null)
            {
                // 위/아래 중 먼 쪽을 쓴다. 절차 메시는 위아래가 완전히 대칭이 아닐 수 있는데
                // (돌 파편처럼) 이 값이 뜻하는 것은 원래 "프리미티브의 반높이"이기 때문이다.
                Bounds bounds = meshFilter.sharedMesh.bounds;
                return Mathf.Max(0.0001f, Mathf.Max(bounds.max.y, -bounds.min.y));
            }

            return 0.5f;
        }

        /// <summary>
        /// 소진된 노드를 시간 경과에 따라 재생시킨다.
        /// </summary>
        public void Tick(float deltaTime)
        {
            if (remainingHarvestCount > 0)
                return;

            respawnTimer += deltaTime;
            if (respawnTimer >= respawnSeconds)
            {
                remainingHarvestCount = maxHarvestCount;
                respawnTimer = 0f;
            }
        }

        /// <summary>
        /// 이 노드를 채집한다. 도구가 필요한 경우 인벤토리에 도구가 있는지 먼저 확인한다.
        /// 성공 시 인벤토리에 재료를 지급하고 채집 스킬 경험치를 주며, 남은 횟수를 1 줄인다.
        /// 버그 수정: 손도끼처럼 채집에도 쓰이고 전투에도 쓰이는 도구가 채집으로는 전혀 닳지 않던 문제를
        /// 고쳤다 - 요구 도구를 실제로 보유한 InventoryItem 인스턴스 하나를 찾아 내구도를 1 소모시킨다.
        /// </summary>
        public bool Harvest(PlayerInventory inventory, PlayerSkills skills)
        {
            // [game-designer 최우선 요청] 조건 판정을 GetHarvestFailure 한 곳으로 모았다. 예전 코드와
            // 검사 항목·순서·조건이 완전히 동일하며(고갈 -> 인벤토리 -> yieldItem -> 도구), 달라진 것은
            // "왜 실패했는지"를 알 수 있게 된 것뿐이다. 채집 가능 조건 자체는 1도 건드리지 않았다.
            HarvestFailure failure = GetHarvestFailure(inventory);
            if (failure != HarvestFailure.None)
            {
                ReportHarvestFailure(failure);
                return false;
            }

            InventoryItem toolItem = null;
            if (requiresTool && requiredTool != null)
                toolItem = CombatSystem.FindTool(inventory, requiredTool); // 정제 등급도 인정한다

            // [game-designer 요청 - 3장] 보너스 도구 가산. 이 시점에는 이미 GetHarvestFailure가 None을
            // 돌려준 뒤이므로, 보너스는 "성공한 채집이 몇 개를 주는가"에만 영향을 준다.
            int totalYield = GetEffectiveYield(inventory);
            for (int i = 0; i < totalYield; i++)
                inventory.AddItem(yieldItem);

            // [채집 스킬 효과] 확률 보너스 1개. GetEffectiveYield(= 실패 판정의 CanAccept가 쓴 값)에는
            // 들어가지 않는 추가분이라 가방이 딱 맞게 찼을 수 있다. 그래서 굴리기 **전에** 여유를 먼저
            // 확인한다 - 순서를 바꾸면 AddItem이 거부하면서 실패음과 경고 로그가 나와, 성공한 채집이
            // 실패처럼 들린다(B18에서 고친 "수확물 증발"과 같은 유형의 사고).
            if (inventory.CanAccept(yieldItem, 1) && RollHarvestingSkillBonus(skills))
                inventory.AddItem(yieldItem);

            if (skills != null)
                skills.AddExperience(SkillType.Harvesting, harvestExperience);

            // 도구 내구도 소모: 무제한(IsUnlimited) 도구는 UseItem 내부에서 자동으로 소모되지 않는다.
            if (toolItem != null)
                inventory.UseItem(toolItem);

            remainingHarvestCount--;
            AudioManager.Instance?.PlayPickup(); // 채집 성공 효과음

            // B4-11: 채집이 성공한 그 순간, 노드 위치에 짧은 파티클 팝을 터뜨린다. 지금까지 채집 성공의
            // 유일한 신호가 효과음뿐이라 소리를 껐거나 여러 노드를 연달아 칠 때 "방금 게 먹혔는지"가
            // 보이지 않았다. 입자 색은 EffectBuilder가 노드 표면 색을 그대로 읽어 쓴다.
            // 나무와 돌은 입자 대신 조각이 튀고, 다 캐면 쓰러지거나 부서진다(ResourceNode.Look.cs).
            if (!PlayBreak(inventory.transform.position))
                EffectBuilder.PlayHarvestPop(gameObject);

            Harvested?.Invoke(this);
            return true;
        }

        /// <summary>
        /// 지금 이 인벤토리로 채집을 시도하면 1회 채집에 실제로 몇 개를 받게 되는지 알려준다
        /// (기본 수확량 + 보너스 도구 가산). Harvest()가 실제로 쓰는 바로 그 계산이며, 상태를 전혀
        /// 바꾸지 않으므로 조준 프롬프트가 매 프레임 호출해도 안전하다.
        ///
        /// [ui-engineer 요청 - Design_BalancePass 3장] "1회당 N개" 표시가 이 값을 쓰지 않으면
        /// 보너스 도구 설계 전체가 플레이어에게 보이지 않는 기능이 된다 - 발견 경로가 이 숫자 하나뿐이다.
        /// inventory가 null이면 보너스 없이 기본 수확량만 돌려준다.
        /// </summary>
        public int GetEffectiveYield(PlayerInventory inventory)
        {
            int bonus = 0;
            if (bonusTool != null && bonusYieldPerHarvest > 0 && inventory != null
                && inventory.FindItem(bonusTool) != null)
            {
                bonus = bonusYieldPerHarvest;
            }

            // [정제 도구 2배 배선] CombatSystem이 클래스 주석에 적어 둔 배선 방법 그대로다 - 곱이 아니라
            // 가산항으로 넣는다(가산량 = GetRefinedBonusYield(기본 수확량) = 기본 수확량, 합이 정확히 2배).
            // bonusTool 가산과는 서로 독립이며 둘 다 있으면 함께 붙는다(정제 칼 + 야자잎 칼 보너스처럼).
            // 이 항은 확률이 아니라 확정값이라 프롬프트의 "1회당 N개" 표시에 그대로 드러난다.
            if (!handPicked && HasRefinedHarvestTool(inventory))
                bonus += CombatSystem.GetRefinedBonusYield(yieldPerHarvest);

            // yieldPerHarvest 자체는 손대지 않는다 - 이 메서드가 하는 일은 "기존 수확량에 가산항을
            // 더하는 것" 하나뿐이며, 보너스가 없을 때의 반환값은 예전 for 루프의 상한과 완전히 동일하다.
            return yieldPerHarvest + bonus;
        }

        /// <summary>
        /// 인벤토리에 **정제 채집 도구**(정제 칼 / 정제 손도끼)가 한 자루라도 있는지.
        /// 정제 창은 채집 도구가 아니라 제외한다(CombatSystem 수치표에서도 창의 채집 배율은 1.0이다).
        ///
        /// 판정은 CombatSystem의 이름 규약 상수 하나에만 의존한다 - ItemData에 등급 필드가 없어서
        /// 문자열 규약이 유일한 소스이며(CombatSystem 클래스 주석), 여기서 따로 문자열을 적으면
        /// 규약이 두 군데로 갈라진다. IsRefined를 먼저 통과시키는 이유는 접두어가 없는 이름에서
        /// 문자열 비교 두 번을 아끼려는 것뿐이고 결과는 같다.
        /// 이 메서드는 상태를 바꾸지 않아 매 프레임 호출해도 안전하다(GetEffectiveYield 경유).
        /// </summary>
        private static bool HasRefinedHarvestTool(PlayerInventory inventory)
        {
            if (inventory == null)
                return false;

            var items = inventory.items;
            for (int i = 0; i < items.Count; i++)
            {
                InventoryItem item = items[i];
                if (item == null || !CombatSystem.IsRefined(item.data))
                    continue;

                if (item.data.itemName == CombatSystem.RefinedKnifeItemName
                    || item.data.itemName == CombatSystem.RefinedHatchetItemName)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// [채집 스킬 효과] 채집 레벨에 따라 "이번 채집에 1개 더 나오는가"를 굴린다.
        /// 확률은 PlayerSkills.GetHarvestingBonusYieldChance()가 정한다(Lv1 4% ~ Lv10 40%).
        ///
        /// rng는 <c>UnityEngine.Random</c>을 쓴다. 월드 생성 스트림(섬 시드 System.Random)은 재현성이
        /// 걸려 있어 절대 건드리면 안 되고, 반대로 플레이 중 확률은 이 프로젝트가 이미 UnityEngine.Random을
        /// 쓴다(ConsumptionSystem의 날음식 식중독 판정 = Random.value). 여기서 굴리는 주사위는 월드 생성이
        /// 끝난 뒤 플레이어 입력에만 반응하므로 섬 배치 결과를 밀지 않는다.
        /// </summary>
        private bool RollHarvestingSkillBonus(PlayerSkills skills)
        {
            if (skills == null)
                return false;

            float chance = skills.GetHarvestingBonusYieldChance();
            if (chance <= 0f)
                return false;

            return Random.value < chance;
        }

        /// <summary>다이너마이트로 깨지는 종류인지. 돌과 광석만 해당하고 식물과 표류물은 그대로 둔다.</summary>
        private bool IsBlastable()
        {
            switch (yieldItem != null ? yieldItem.itemName : null)
            {
                case "돌조각":
                case "부싯돌":
                case "금속조각":
                case "석재":
                case "대리석":
                case "천둥석":
                case "흑요석":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 폭발로 노드를 깬다. 도구 없이 남은 횟수를 한꺼번에 캔다. 가방이 차면 거기서 멈추고 나머지는 남는다.
        /// 도구 보너스는 붙지 않고, 재생 규칙은 평소 채집과 같다.
        /// </summary>
        /// <returns>하나라도 캤으면 true.</returns>
        public bool BlastHarvest(PlayerInventory inventory, PlayerSkills skills)
        {
            if (!IsBlastable() || inventory == null)
                return false;

            bool any = false;
            while (CanHarvest && inventory.CanAccept(yieldItem, yieldPerHarvest))
            {
                for (int i = 0; i < yieldPerHarvest; i++)
                    inventory.AddItem(yieldItem);
                if (skills != null)
                    skills.AddExperience(SkillType.Harvesting, harvestExperience);
                remainingHarvestCount--;
                any = true;
            }

            if (any && !PlayBreak(inventory.transform.position))
                EffectBuilder.PlayHarvestPop(gameObject);
            return any;
        }

        /// <summary>
        /// 지금 이 인벤토리로 채집을 시도하면 어떤 사유로 거부되는지 미리 알려준다(None이면 채집 가능).
        /// Harvest()가 실제로 쓰는 바로 그 판정이며, 유일한 판정 소스다 - UI가 같은 조건을 따로 구현하면
        /// 언젠가 화면 표시와 실제 동작이 갈라지므로 반드시 이 메서드를 통해 물어볼 것.
        /// 상태를 전혀 바꾸지 않으므로 매 프레임 호출해도 안전하다(소리도 나지 않는다).
        /// </summary>
        public HarvestFailure GetHarvestFailure(PlayerInventory inventory)
        {
            // 아래 순서는 예전 Harvest()의 조건 순서를 그대로 옮긴 것이다. 순서를 바꾸면 고갈된 노드에
            // 도구가 없을 때 표시되는 사유가 달라지므로 임의로 재배치하지 말 것.
            if (remainingHarvestCount <= 0)
                return HarvestFailure.Depleted;

            if (IsClosedForDay)
                return HarvestFailure.OnlyAtNight;

            if (inventory == null)
                return HarvestFailure.NoInventory;

            if (yieldItem == null)
                return HarvestFailure.NoYieldItem;

            if (requiresTool && requiredTool != null && CombatSystem.FindTool(inventory, requiredTool) == null)
                return HarvestFailure.MissingTool;

            // [B18] 도구 검사 **뒤**에 둔다. 도구도 없고 가방도 찼을 때는 도구 쪽을 먼저 알려주는 것이
            // 맞다(도구가 없으면 어차피 못 캔다). CanAccept는 상태를 바꾸지 않아 매 프레임 호출해도 안전하다.
            if (!inventory.CanAccept(yieldItem, GetEffectiveYield(inventory)))
                return HarvestFailure.InventoryFull;

            return HarvestFailure.None;
        }

        /// <summary>
        /// 실패 사유를 소리와 이벤트로 밖에 알린다. 화면 문구는 InteractionPromptUI가 조준 단계에서 이미
        /// 보여주므로 여기서 UI를 직접 만들지 않는다(UI 소유권 분리). 이 메서드가 하는 일은 두 가지뿐이다:
        /// (1) "입력은 분명히 처리됐고 다만 거부됐다"를 알리는 실패음 재생,
        /// (2) 다른 시스템이 붙을 수 있는 HarvestFailed 이벤트 발행.
        /// </summary>
        private void ReportHarvestFailure(HarvestFailure failure)
        {
            // 사유가 무엇이든 소리는 하나로 통일한다. 사유별로 음을 나누면 플레이어가 네 가지 소리를
            // 새로 외워야 하는데, 정확한 사유는 이미 조준 프롬프트에 글자로 떠 있으므로 이득이 없다.
            // 여기서 소리가 맡는 역할은 "무반응이 아니다"를 0.16초 안에 확실히 알리는 것 하나다.
            AudioManager.Instance?.PlayActionFail();

            HarvestFailed?.Invoke(this, failure);
        }
    }
}
