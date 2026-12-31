using System.Collections.Generic;

namespace MakeGame.Systems
{
    /// <summary>
    /// 자유 건축 부품의 종류. 값을 **명시적으로 고정**해 둔다 - 세이브/UI가 이 정수를 그대로 쓰기 때문에
    /// 중간에 끼워 넣거나 순서를 바꾸면 기존 데이터의 의미가 통째로 밀린다(AGENT_BRIEF 3장 resourceEntries와 같은 함정).
    /// 추가는 반드시 맨 끝에.
    /// </summary>
    public enum BuildPieceType
    {
        Floor = 0,
        Wall = 1,
        Doorway = 2,
        Window = 3,
        Stair = 4,

        /// <summary>
        /// [배치 38] 한쪽으로 기운 지붕(shed roof). 셀 하나를 덮고 로컬 원점이 **처마 밑면**이라
        /// position.y가 곧 그 층의 천장 높이다(= 벽 꼭대기 / 위층 바닥 윗면과 같은 평면).
        /// 회전이 곧 경사 방향이며, 기울기는 메시 정점에 구워져 있다(회전으로 기울이지 않는다).
        /// **값 5는 맨 끝이다 - 새 부품은 반드시 이 아래에만 붙인다.**
        /// </summary>
        Roof = 5,

        /// <summary>
        /// [배치 39] 보관 상자. 셀 하나를 차지하고 **바닥(또는 갑판) 위에만** 놓이며, 로컬 원점이
        /// 밑면이라 position.y가 곧 딛고 선 바닥의 윗면이다. 회전은 상자가 바라보는 방향이다.
        ///
        /// **구조물이 아니다.** 지붕이 roofByKey로 분리돼 바닥 조회에 섞이지 않는 것과 같은 이유로
        /// 상자도 BuildingSystem의 chestByKey에만 들어가고, 딛는 면 조회(TryGetFloorTopY)와
        /// 천장 조회(HasCeilingAt), 실내 판정에는 절대 들어가지 않는다 - 상자 위에 벽·지붕이 서면 안 된다.
        ///
        /// 등급(소·중·대·특대)은 이 열거형이 아니라 <see cref="MakeGame.Systems.StorageChest"/>의 Tier가
        /// 들고 있다. 등급마다 값을 만들면 세이브에 박힌 정수가 등급 개수만큼 늘어나고, 업그레이드가
        /// "부품 종류를 바꾸는 일"이 되어 격자 표를 다시 써야 한다.
        /// **값 6은 맨 끝이다 - 새 부품은 반드시 이 아래에만 붙인다.**
        /// </summary>
        Chest = 6,
    }

    /// <summary>
    /// 부품을 무엇으로 짓는가. 같은 지붕이라도 고른 재료에 따라 모양이 달라진다.
    /// Basic은 재료를 고르기 전부터 있던 모양이다(널빤지 부품과 야자잎 지붕).
    /// **정수값이 세이브에 그대로 들어간다. 바꾸지 말고 끝에만 더할 것.** 옛 세이브에는 값이 없어 0(Basic)으로 읽힌다.
    /// </summary>
    public enum BuildPieceStyle
    {
        Basic = 0,
        Bamboo = 1,
        Log = 2,
        Leaf = 3,
        Cloth = 4,
        Board = 5,

        // 아래 셋은 승급 등급과 같은 모양을 처음부터 짓는다. 값은 나무부터 차례로 올린 만큼 든다.
        Stone = 6,
        Steel = 7,
        Marble = 8,
    }

    /// <summary>부품 하나를 짓는 데 필요한 재료 한 줄. itemName은 ItemData.itemName과 문자 그대로 대조된다.</summary>
    [System.Serializable]
    public struct BuildPieceCost
    {
        public string itemName;
        public int count;

        public BuildPieceCost(string itemName, int count)
        {
            this.itemName = itemName;
            this.count = count;
        }
    }

    /// <summary>
    /// 건축 부품의 격자 규격 · 표시 이름 · 재료표를 들고 있는 단일 소스.
    ///
    /// **재료 이름은 전부 Assets/_Project/ScriptableObjects/Item_*.asset 에 실제로 존재하는 itemName이다**
    /// (나뭇가지 / 노끈 / 대나무). 인벤토리 대조는 Shelter.CountByName과 동일하게 문자열 비교라,
    /// 오타 하나가 "영원히 못 짓는 부품"이 된다. 이름을 고칠 일이 있으면 에셋을 먼저 확인해라.
    ///
    /// 난이도 감각([건축 4티어]에서 신축비를 대폭 내렸다):
    /// - 재료를 고르지 않은 신축은 1티어(나무)고(재료별 값은 GetCost(type, style)), 바닥·벽은 나뭇가지 3개면 놓인다 - 형태를 잡는 비용은 싸게,
    ///   내구/외관의 값은 티어 승급비(석재/강철/대리석)가 담당한다.
    /// - 문만 결속(노끈)이 붙고(경첩 부위), 문·계단은 부재가 더 들어 벽보다 한 단계 비싸다.
    /// - 비교 기준: 쉼터 Lv2 승급이 나뭇가지6+야자잎4+노끈3+천조각2 (Shelter.cs:118). 부품은 수십 개를
    ///   놓는 물건이므로 그보다 한참 싸야 한다.
    /// </summary>
    public static class BuildPieceCatalog
    {
        /// <summary>바닥 한 칸의 한 변(m). 격자 원점은 월드 (0,0,0).</summary>
        public const float CellSize = 2f;

        /// <summary>한 층의 높이(m) = 벽 높이. 바닥 윗면에서 다음 층 바닥 윗면까지의 거리다.</summary>
        public const float LevelHeight = 2.5f;

        // ── 재료표 ────────────────────────────────────────────────────────────────
        // UI가 매 프레임 폴링하므로 호출마다 new 하지 않는다. 정적 배열을 한 번만 만들어 그대로 돌려준다.
        // (배열이지만 IReadOnlyList로만 노출하므로 호출부가 실수로 갈아끼울 수 없다.)

        // [건축 4티어] 기본 신축은 1티어(나무)이고 "일단 형태를 잡는 값"이다. 상위 티어는 **제자리 승급**
        // (GetPieceUpgradeCost)으로 올리거나, 그 값을 한 번에 내고 바로 짓는다(GetHardCost).

        private static readonly BuildPieceCost[] FloorCost =
        {
            new BuildPieceCost("나뭇가지", 3),
        };

        private static readonly BuildPieceCost[] WallCost =
        {
            new BuildPieceCost("나뭇가지", 3),
        };

        private static readonly BuildPieceCost[] DoorwayCost =
        {
            new BuildPieceCost("나뭇가지", 4),
            new BuildPieceCost("노끈", 1),
        };

        private static readonly BuildPieceCost[] WindowCost =
        {
            new BuildPieceCost("나뭇가지", 3),
            new BuildPieceCost("대나무", 1),
        };

        private static readonly BuildPieceCost[] StairCost =
        {
            new BuildPieceCost("나뭇가지", 4),
            new BuildPieceCost("대나무", 2),
        };

        // 지붕은 이엉으로 덮으므로 야자잎이 들어간다 - 야자잎은 야자나무에서 도구 없이 얻는 가장 흔한
        // 재료라 실질 난이도는 벽과 비슷하다. 집 한 채에 지붕이 여러 장 필요한 물건이라 싸게 유지한다.
        private static readonly BuildPieceCost[] RoofCost =
        {
            new BuildPieceCost("나뭇가지", 3),
            new BuildPieceCost("야자잎", 3),
        };

        // ── 부품 티어 승급표 (건축 4티어: 1 나무 / 2 돌 / 3 강철 / 4 대리석) ─────
        // 재료 이름 "석재"/"강철"/"대리석"은 같은 웨이브의 신규 ItemData 에셋 이름과 문자 그대로
        // 대조된다(카탈로그는 이름 문자열 기반 - BuildPieceCost.itemName 주석 참고).
        // 돌과 대리석은 가벼운 부품(바닥/벽/창/지붕) 3개, 무거운 부품(문/계단 - 부재가 더 든다) 4개다.
        // 강철은 2개/3개로 둔다 - 금속조각이 대형 섬 이상에서만 나오고 재생도 느려서(IslandResourceSpawner.
        // GetRespawnSeconds) 개수까지 올리면 대리석보다 오래 걸린다. 근거 계산: 집 2x2칸 기준 등급별 채집 시간.
        // 4티어 지붕만 마감용 석재 1이 더 붙는다.

        private static readonly BuildPieceCost[] UpgradeStoneLight = { new BuildPieceCost("석재", 3) };
        private static readonly BuildPieceCost[] UpgradeStoneHeavy = { new BuildPieceCost("석재", 4) };
        private static readonly BuildPieceCost[] UpgradeSteelLight = { new BuildPieceCost("강철", 2) };
        private static readonly BuildPieceCost[] UpgradeSteelHeavy = { new BuildPieceCost("강철", 3) };
        private static readonly BuildPieceCost[] UpgradeMarbleLight = { new BuildPieceCost("대리석", 3) };
        private static readonly BuildPieceCost[] UpgradeMarbleHeavy = { new BuildPieceCost("대리석", 4) };
        private static readonly BuildPieceCost[] UpgradeMarbleRoof =
        {
            new BuildPieceCost("대리석", 3),
            new BuildPieceCost("석재", 1),
        };

        // ── 보관 상자 (배치 39) ──────────────────────────────────────────────────
        // 지을 수 있는 것은 **소형뿐이다.** 중·대·특대는 이미 놓인 상자를 업그레이드해야만 도달한다
        // (감독이 사용자와 확정). 그래서 GetCost(Chest)는 언제나 소형 설치비를 돌려주고, 승급비는
        // 별도의 GetChestUpgradeCost로만 나간다 - 건축 메뉴가 상자 슬롯에 띄우는 값은 소형 설치비다.
        //
        // 난이도 감각(비교 기준): 벽 한 장 = 나뭇가지3, 쉼터 Lv2 승급 = 나뭇가지6+야자잎4+노끈3+천조각2.
        // · 소형(50칸)은 쉼터 Lv2와 비슷한 값이다. 인벤토리가 30칸이므로 첫 상자 하나로 숨통이 트여야 한다.
        // · 승급마다 재료가 한 단계씩 상위 계열로 옮겨 간다(나뭇가지 → 대나무 → 금속조각). 금속조각은
        //   경비행기 잔해에서만 나오는 희귀재라, 대형 이상은 확실히 중반 이후 목표가 된다.
        private static readonly BuildPieceCost[] ChestCost =
        {
            new BuildPieceCost("나뭇가지", 8),
            new BuildPieceCost("노끈", 3),
            new BuildPieceCost("야자잎", 4),
        };

        private static readonly BuildPieceCost[] ChestUpgradeToMedium =
        {
            new BuildPieceCost("나뭇가지", 10),
            new BuildPieceCost("대나무", 6),
            new BuildPieceCost("노끈", 4),
        };

        private static readonly BuildPieceCost[] ChestUpgradeToLarge =
        {
            new BuildPieceCost("대나무", 12),
            new BuildPieceCost("금속조각", 4),
            new BuildPieceCost("노끈", 6),
            new BuildPieceCost("천조각", 3),
        };

        private static readonly BuildPieceCost[] ChestUpgradeToHuge =
        {
            new BuildPieceCost("대나무", 16),
            new BuildPieceCost("금속조각", 10),
            new BuildPieceCost("노끈", 8),
            new BuildPieceCost("천조각", 6),
        };

        private static readonly BuildPieceCost[] EmptyCost = new BuildPieceCost[0];

        // ── 부품 티어 조회 (상자와 별개 - 상자는 자체 등급 ChestTier가 있다) ──────

        /// <summary>구조 부품의 티어 수(1=나무 2=돌 3=강철 4=대리석). 상자 등급과 무관하다.</summary>
        public const int PieceTierCount = 4;

        /// <summary>티어별 재질 이름. 인덱스 = 티어 - 1.</summary>
        private static readonly string[] PieceTierNames = { "나무", "돌", "강철", "대리석" };

        /// <summary>
        /// 부품 티어를 1~4로 자른다. **0 이하는 1로 해석한다** - 티어 필드가 없던 옛 세이브는
        /// JsonUtility가 0으로 읽는데, 그것이 곧 "티어 개념이 생기기 전의 나무 부품(1티어)"이다.
        /// </summary>
        public static int ClampPieceTier(int tier)
        {
            if (tier < 1)
                return 1;
            if (tier > PieceTierCount)
                return PieceTierCount;
            return tier;
        }

        /// <summary>티어의 재질 이름("나무"/"돌"/"강철"/"대리석"). 프롬프트가 "2티어(돌)"처럼 쓴다.</summary>
        public static string GetPieceTierDisplayName(int tier)
        {
            return PieceTierNames[ClampPieceTier(tier) - 1];
        }

        /// <summary>
        /// 이 부품이 티어 승급 대상인지. **상자는 아니다** - 상자는 자체 등급(소~특대,
        /// GetChestUpgradeCost)이 따로 있고, 두 승급이 한 부품에 겹치면 E 키의 의미가 갈라진다.
        /// </summary>
        public static bool IsTierUpgradable(BuildPieceType type)
        {
            switch (type)
            {
                case BuildPieceType.Floor:
                case BuildPieceType.Wall:
                case BuildPieceType.Doorway:
                case BuildPieceType.Window:
                case BuildPieceType.Stair:
                case BuildPieceType.Roof:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>문/계단은 부재가 더 들어 승급비가 한 단계 비싸다(재료표의 "무거운 부품").</summary>
        private static bool IsHeavyPiece(BuildPieceType type)
        {
            return type == BuildPieceType.Doorway || type == BuildPieceType.Stair;
        }

        /// <summary>
        /// currentTier에서 currentTier+1로 올리는 데 드는 재료. **최고 티어(4)거나 승급 대상이
        /// 아닌 부품(상자 등)이면 빈 목록**이다(null이 아니다 - GetChestUpgradeCost와 같은 규약).
        /// 매 호출 같은 배열 인스턴스를 돌려주므로 UI가 폴링해도 할당이 없다.
        /// </summary>
        public static IReadOnlyList<BuildPieceCost> GetPieceUpgradeCost(BuildPieceType type, int currentTier)
        {
            if (!IsTierUpgradable(type))
                return EmptyCost;

            switch (ClampPieceTier(currentTier))
            {
                case 1: return IsHeavyPiece(type) ? UpgradeStoneHeavy : UpgradeStoneLight;
                case 2: return IsHeavyPiece(type) ? UpgradeSteelHeavy : UpgradeSteelLight;
                case 3:
                    if (type == BuildPieceType.Roof)
                        return UpgradeMarbleRoof;
                    return IsHeavyPiece(type) ? UpgradeMarbleHeavy : UpgradeMarbleLight;
                default: return EmptyCost; // 4티어 = 끝
            }
        }

        /// <summary>보관 상자의 등급 수(0=소 1=중 2=대 3=특대).</summary>
        public const int ChestTierCount = 4;

        /// <summary>등급별 칸 수. 인덱스가 곧 Tier다.</summary>
        private static readonly int[] ChestCapacities = { 50, 100, 150, 200 };

        private static readonly string[] ChestTierNames = { "소형 상자", "중형 상자", "대형 상자", "특대 상자" };

        /// <summary>등급을 0~3으로 자른다(세이브가 이상한 값을 들고 와도 표를 벗어나지 않게).</summary>
        public static int ClampChestTier(int tier)
        {
            if (tier < 0)
                return 0;
            if (tier > ChestTierCount - 1)
                return ChestTierCount - 1;
            return tier;
        }

        /// <summary>등급별 보관 칸 수(50 / 100 / 150 / 200).</summary>
        public static int GetChestCapacity(int tier)
        {
            return ChestCapacities[ClampChestTier(tier)];
        }

        /// <summary>등급별 한국어 이름("소형 상자" 등).</summary>
        public static string GetChestTierDisplayName(int tier)
        {
            return ChestTierNames[ClampChestTier(tier)];
        }

        /// <summary>
        /// tier에서 tier+1로 올리는 데 드는 재료. **최고 등급(3)이면 빈 목록**이다(null이 아니다).
        /// 매 호출 같은 배열 인스턴스를 돌려주므로 UI가 폴링해도 할당이 없다.
        /// </summary>
        public static IReadOnlyList<BuildPieceCost> GetChestUpgradeCost(int tier)
        {
            switch (tier)
            {
                case 0: return ChestUpgradeToMedium;
                case 1: return ChestUpgradeToLarge;
                case 2: return ChestUpgradeToHuge;
                default: return EmptyCost;
            }
        }

        // ── 재료별 모양 ──────────────────────────────────────────────────────────
        // 1단계 재료의 값은 모으는 품이 기본과 비슷하게 맞췄다(나뭇가지 3개가 채집 한 번). 성능 차이는 없고 모양만 다르다.
        // 돌은 나무 뼈대 대신 석재 하나를 더 쓰고, 강철과 대리석은 거기에 승급비를 그대로 얹는다.
        // 그래서 바로 지어도 차례로 올린 것보다 싸지 않고, 철거 반환도 낸 값의 절반을 넘지 않는다.

        private static readonly BuildPieceStyle[] FloorStyles =
        {
            BuildPieceStyle.Basic, BuildPieceStyle.Bamboo, BuildPieceStyle.Log,
            BuildPieceStyle.Stone, BuildPieceStyle.Steel, BuildPieceStyle.Marble,
        };
        private static readonly BuildPieceStyle[] WallStyles =
        {
            BuildPieceStyle.Basic, BuildPieceStyle.Bamboo, BuildPieceStyle.Log, BuildPieceStyle.Leaf,
            BuildPieceStyle.Stone, BuildPieceStyle.Steel, BuildPieceStyle.Marble,
        };
        private static readonly BuildPieceStyle[] DoorwayStyles =
        {
            BuildPieceStyle.Basic, BuildPieceStyle.Bamboo, BuildPieceStyle.Log, BuildPieceStyle.Leaf, BuildPieceStyle.Cloth,
            BuildPieceStyle.Stone, BuildPieceStyle.Steel, BuildPieceStyle.Marble,
        };
        private static readonly BuildPieceStyle[] RoofStyles =
        {
            BuildPieceStyle.Basic, BuildPieceStyle.Bamboo, BuildPieceStyle.Board, BuildPieceStyle.Cloth,
            BuildPieceStyle.Stone, BuildPieceStyle.Steel, BuildPieceStyle.Marble,
        };
        private static readonly BuildPieceStyle[] OnlyBasic = { BuildPieceStyle.Basic };

        /// <summary>이 부품을 지을 수 있는 재료 목록. 메뉴에 이 순서로 나온다. 첫 번째는 언제나 Basic이다.</summary>
        public static IReadOnlyList<BuildPieceStyle> GetStyles(BuildPieceType type)
        {
            switch (type)
            {
                case BuildPieceType.Floor:
                case BuildPieceType.Stair: return FloorStyles;
                case BuildPieceType.Wall:
                case BuildPieceType.Window: return WallStyles;
                case BuildPieceType.Doorway: return DoorwayStyles;
                case BuildPieceType.Roof: return RoofStyles;
                default: return OnlyBasic;
            }
        }

        /// <summary>저장된 값이나 다른 부품의 재료를 이 부품이 쓸 수 있는 재료로 바꾼다. 없으면 Basic이다.</summary>
        public static BuildPieceStyle ClampStyle(BuildPieceType type, int style)
        {
            IReadOnlyList<BuildPieceStyle> styles = GetStyles(type);
            for (int i = 0; i < styles.Count; i++)
            {
                if ((int)styles[i] == style)
                    return styles[i];
            }
            return BuildPieceStyle.Basic;
        }

        /// <summary>이 재료로 지었을 때 시작하는 등급(1 나무, 2 돌, 3 강철, 4 대리석).</summary>
        public static int GetStartTier(BuildPieceStyle style)
        {
            switch (style)
            {
                case BuildPieceStyle.Stone: return 2;
                case BuildPieceStyle.Steel: return 3;
                case BuildPieceStyle.Marble: return 4;
                default: return 1;
            }
        }

        /// <summary>메뉴에 띄우는 재료 이름.</summary>
        public static string GetStyleDisplayName(BuildPieceType type, BuildPieceStyle style)
        {
            switch (style)
            {
                case BuildPieceStyle.Bamboo: return "대나무";
                case BuildPieceStyle.Log: return "통나무";
                case BuildPieceStyle.Leaf: return "야자잎";
                case BuildPieceStyle.Cloth: return "돛천";
                case BuildPieceStyle.Board: return "널빤지";
                case BuildPieceStyle.Stone: return "돌";
                case BuildPieceStyle.Steel: return "강철";
                case BuildPieceStyle.Marble: return "대리석";
                default: return type == BuildPieceType.Roof ? "야자잎" : "널빤지";
            }
        }

        /// <summary>재료 칸에 그릴 아이콘의 itemName. 그 모양을 대표하는 재료다.</summary>
        public static string GetStyleIconItemName(BuildPieceType type, BuildPieceStyle style)
        {
            switch (style)
            {
                case BuildPieceStyle.Bamboo: return "대나무";
                case BuildPieceStyle.Leaf: return "야자잎";
                case BuildPieceStyle.Cloth: return "천조각";
                case BuildPieceStyle.Stone: return "석재";
                case BuildPieceStyle.Steel: return "강철";
                case BuildPieceStyle.Marble: return "대리석";
                case BuildPieceStyle.Basic: return type == BuildPieceType.Roof ? "야자잎" : "나뭇가지";
                default: return "나뭇가지";
            }
        }

        private static readonly BuildPieceCost[] FloorBamboo = { new BuildPieceCost("대나무", 3) };
        private static readonly BuildPieceCost[] FloorLog = { new BuildPieceCost("나뭇가지", 4) };
        private static readonly BuildPieceCost[] WallBamboo = { new BuildPieceCost("대나무", 3) };
        private static readonly BuildPieceCost[] WallLog = { new BuildPieceCost("나뭇가지", 4) };
        private static readonly BuildPieceCost[] WallLeaf = { new BuildPieceCost("나뭇가지", 2), new BuildPieceCost("야자잎", 2) };
        private static readonly BuildPieceCost[] DoorwayBamboo = { new BuildPieceCost("대나무", 4), new BuildPieceCost("노끈", 1) };
        private static readonly BuildPieceCost[] DoorwayLog = { new BuildPieceCost("나뭇가지", 5), new BuildPieceCost("노끈", 1) };
        private static readonly BuildPieceCost[] DoorwayLeaf =
        {
            new BuildPieceCost("나뭇가지", 3), new BuildPieceCost("야자잎", 2), new BuildPieceCost("노끈", 1),
        };
        private static readonly BuildPieceCost[] DoorwayCloth = { new BuildPieceCost("나뭇가지", 4), new BuildPieceCost("천조각", 1) };
        private static readonly BuildPieceCost[] WindowBamboo = { new BuildPieceCost("대나무", 4) };
        private static readonly BuildPieceCost[] WindowLog = { new BuildPieceCost("나뭇가지", 5) };
        private static readonly BuildPieceCost[] WindowLeaf = { new BuildPieceCost("나뭇가지", 3), new BuildPieceCost("야자잎", 2) };
        private static readonly BuildPieceCost[] StairBamboo = { new BuildPieceCost("대나무", 6) };
        private static readonly BuildPieceCost[] StairLog = { new BuildPieceCost("나뭇가지", 7) };
        private static readonly BuildPieceCost[] RoofBamboo = { new BuildPieceCost("나뭇가지", 2), new BuildPieceCost("대나무", 4) };
        private static readonly BuildPieceCost[] RoofBoard = { new BuildPieceCost("나뭇가지", 6) };
        private static readonly BuildPieceCost[] RoofCloth = { new BuildPieceCost("나뭇가지", 3), new BuildPieceCost("천조각", 2) };

        /// <summary>바로 짓는 돌·강철·대리석의 재료표 캐시. 승급표에서 계산하므로 승급비를 고치면 따라 바뀐다.</summary>
        private static readonly Dictionary<int, BuildPieceCost[]> hardCosts = new Dictionary<int, BuildPieceCost[]>();

        /// <summary>
        /// 재료를 골라 지을 때의 재료표. 같은 인자에는 같은 배열을 돌려준다(할당 없음).
        /// 그 부품에 없는 재료를 주면 Basic의 값이다.
        /// </summary>
        public static IReadOnlyList<BuildPieceCost> GetCost(BuildPieceType type, BuildPieceStyle style)
        {
            style = ClampStyle(type, (int)style);
            if (GetStartTier(style) > 1)
                return GetHardCost(type, GetStartTier(style));

            switch (type)
            {
                case BuildPieceType.Floor:
                    if (style == BuildPieceStyle.Bamboo) return FloorBamboo;
                    if (style == BuildPieceStyle.Log) return FloorLog;
                    break;
                case BuildPieceType.Wall:
                    if (style == BuildPieceStyle.Bamboo) return WallBamboo;
                    if (style == BuildPieceStyle.Log) return WallLog;
                    if (style == BuildPieceStyle.Leaf) return WallLeaf;
                    break;
                case BuildPieceType.Doorway:
                    if (style == BuildPieceStyle.Bamboo) return DoorwayBamboo;
                    if (style == BuildPieceStyle.Log) return DoorwayLog;
                    if (style == BuildPieceStyle.Leaf) return DoorwayLeaf;
                    if (style == BuildPieceStyle.Cloth) return DoorwayCloth;
                    break;
                case BuildPieceType.Window:
                    if (style == BuildPieceStyle.Bamboo) return WindowBamboo;
                    if (style == BuildPieceStyle.Log) return WindowLog;
                    if (style == BuildPieceStyle.Leaf) return WindowLeaf;
                    break;
                case BuildPieceType.Stair:
                    if (style == BuildPieceStyle.Bamboo) return StairBamboo;
                    if (style == BuildPieceStyle.Log) return StairLog;
                    break;
                case BuildPieceType.Roof:
                    if (style == BuildPieceStyle.Bamboo) return RoofBamboo;
                    if (style == BuildPieceStyle.Board) return RoofBoard;
                    if (style == BuildPieceStyle.Cloth) return RoofCloth;
                    break;
            }
            return GetCost(type);
        }

        /// <summary>나무 뼈대를 대신하는 석재 1에 startTier까지의 승급비를 모두 더한 값.</summary>
        private static BuildPieceCost[] GetHardCost(BuildPieceType type, int startTier)
        {
            int key = (int)type * 8 + startTier;
            if (hardCosts.TryGetValue(key, out BuildPieceCost[] cached))
                return cached;

            var sum = new List<BuildPieceCost> { new BuildPieceCost("석재", 1) };
            for (int tier = 1; tier < startTier; tier++)
            {
                IReadOnlyList<BuildPieceCost> step = GetPieceUpgradeCost(type, tier);
                for (int i = 0; i < step.Count; i++)
                {
                    int at = sum.FindIndex(line => line.itemName == step[i].itemName);
                    if (at < 0)
                        sum.Add(step[i]);
                    else
                        sum[at] = new BuildPieceCost(step[i].itemName, sum[at].count + step[i].count);
                }
            }
            cached = sum.ToArray();
            hardCosts.Add(key, cached);
            return cached;
        }

        /// <summary>메뉴/미리보기에 띄우는 한국어 이름.</summary>
        public static string GetDisplayName(BuildPieceType type)
        {
            switch (type)
            {
                case BuildPieceType.Floor: return "바닥";
                case BuildPieceType.Wall: return "벽";
                case BuildPieceType.Doorway: return "문";
                case BuildPieceType.Window: return "창문";
                case BuildPieceType.Stair: return "계단";
                case BuildPieceType.Roof: return "지붕";
                case BuildPieceType.Chest: return "보관 상자";
                default: return "건축 부품";
            }
        }

        /// <summary>
        /// 부품 하나의 재료표. **매 호출마다 같은 배열 인스턴스**를 돌려준다(할당 없음).
        /// 알 수 없는 타입이면 빈 목록이다 - null을 돌려주지 않으므로 호출부에 null 검사가 필요 없다.
        /// </summary>
        public static IReadOnlyList<BuildPieceCost> GetCost(BuildPieceType type)
        {
            switch (type)
            {
                case BuildPieceType.Floor: return FloorCost;
                case BuildPieceType.Wall: return WallCost;
                case BuildPieceType.Doorway: return DoorwayCost;
                case BuildPieceType.Window: return WindowCost;
                case BuildPieceType.Stair: return StairCost;
                case BuildPieceType.Roof: return RoofCost;
                // 상자는 소형만 지을 수 있다. 상위 등급은 GetChestUpgradeCost로만 간다.
                case BuildPieceType.Chest: return ChestCost;
                default: return EmptyCost;
            }
        }

        /// <summary>
        /// 아이콘으로 빌려 쓸 ItemData의 itemName. 이 프로젝트에는 건축 부품 전용 아이콘 에셋이 없어
        /// 부품을 대표하는 재료 아이콘을 빌린다. 전부 실재하는 이름이므로 null이 나오는 경로는 지금 없지만,
        /// 시그니처는 "없으면 null"을 유지한다(나중에 아이콘 없는 부품이 생겨도 호출부가 안 깨진다).
        /// </summary>
        public static string GetIconItemName(BuildPieceType type)
        {
            switch (type)
            {
                case BuildPieceType.Floor: return "나뭇가지";
                case BuildPieceType.Wall: return "나뭇가지";
                case BuildPieceType.Doorway: return "노끈";
                case BuildPieceType.Window: return "대나무";
                case BuildPieceType.Stair: return "나뭇가지";
                case BuildPieceType.Roof: return "야자잎";
                case BuildPieceType.Chest: return "노끈";
                default: return null;
            }
        }
    }
}
