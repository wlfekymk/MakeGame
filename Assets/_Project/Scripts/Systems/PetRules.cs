using System.Collections.Generic;

namespace MakeGame.Systems
{
    /// <summary>저장 파일에 담는 애완동물 한 마리. 종류는 이름으로 적는다(열거형 순서가 바뀌어도 그대로 읽힌다).</summary>
    [System.Serializable]
    public class PetSaveEntry
    {
        public string kind;
        public float posX;
        public float posY;
        public float posZ;
        public float yaw;
        public float scale;
        public int seed;
        public bool following;
        public float fullSeconds;
        public float giftSeconds;
    }

    /// <summary>
    /// 애완동물의 규칙과 수치(먹이, 친해지는 횟수, 배부름, 선물). Unity 물체를 만지지 않는 계산만 둔다.
    /// 수치를 고칠 곳은 여기 하나다.
    /// </summary>
    public static class PetRules
    {
        /// <summary>배부름이 가득 찼을 때 버티는 시간(초). 게임 속 이틀이다.</summary>
        public const float MaxFullSeconds = 1200f;
        /// <summary>먹이 하나로 차는 배부름(초).</summary>
        public const float FoodSeconds = 400f;
        /// <summary>먹이를 내밀면 알아채고 다가오는 거리(m).</summary>
        public const float LureDistance = 14f;
        /// <summary>손에서 먹이를 받아먹는 거리(m).</summary>
        public const float FeedDistance = 2.8f;
        /// <summary>먹는 데 걸리는 시간(초).</summary>
        public const float EatSeconds = 4f;
        /// <summary>한 번 먹은 뒤 달아나지 않고 곁에 머무는 시간(초). 먹는 시간도 들어 있다.</summary>
        public const float CalmSeconds = 20f;

        /// <summary>멧돼지가 한 번 들이받을 때의 피해와 쉬는 시간(초).</summary>
        public const float ChargeDamage = 8f;
        public const float ChargeCooldown = 8f;

        /// <summary>한 종류의 규칙.</summary>
        public class Kind
        {
            public string[] foods;          // 좋아하는 순서의 아이템 이름. 아직 없는 아이템은 무시된다
            public int feedings;            // 길들이는 데 필요한 횟수
            public string help;             // 안내에 쓰는 도움 설명
            public float giftSeconds;       // 선물을 가져오는 간격(초). 0이면 가져오지 않는다
            public string[] gifts;          // 고르게 뽑는다. 같은 이름을 여러 번 적으면 그만큼 자주 나온다
        }

        private static readonly Dictionary<WildlifeModel, Kind> Kinds = new Dictionary<WildlifeModel, Kind>
        {
            { WildlifeModel.Monkey, new Kind { foods = new[] { "바나나", "산딸기", "블루베리", "딸기", "코코넛" }, feedings = 3,
                help = "코코넛이나 나뭇가지를 주워 온다", giftSeconds = 150f,
                gifts = new[] { "코코넛", "코코넛", "나뭇가지", "나뭇가지", "야자잎" } } },
            { WildlifeModel.Deer, new Kind { foods = new[] { "야자잎", "산딸기", "블루베리", "딸기", "해조류", "약초" }, feedings = 3,
                help = "가까운 위험을 먼저 알려 준다" } },
            { WildlifeModel.Goat, new Kind { foods = new[] { "야자잎", "해조류", "산딸기", "딸기", "바나나" }, feedings = 3,
                help = "약초를 찾아 온다", giftSeconds = 270f, gifts = new[] { "약초" } } },
            { WildlifeModel.Boar, new Kind { foods = new[] { "고구마", "옥수수", "코코넛", "바나나", "산딸기", "딸기", "비상식량" }, feedings = 4,
                help = "위험한 동물을 들이받아 밀어낸다" } },
        };

        /// <summary>길들일 수 있는 종류면 그 규칙, 아니면 null.</summary>
        public static Kind Of(WildlifeModel model) => Kinds.TryGetValue(model, out Kind kind) ? kind : null;

        /// <summary>
        /// 이 아이템이 몇 번째로 좋아하는 먹이인가. 먹지 않으면 -1이다. 이름이 똑같아야 한다.
        /// 딸기조림이나 딸기소스생선처럼 공들인 요리를 먹이로 써 버리지 않기 위해서다.
        /// </summary>
        public static int FoodRank(Kind kind, string itemName)
        {
            return kind == null ? -1 : System.Array.IndexOf(kind.foods, itemName);
        }

        /// <summary>먹이를 더 받아먹을 만큼 배가 비었는가.</summary>
        public static bool WantsFood(float fullSeconds) => fullSeconds <= MaxFullSeconds - FoodSeconds * 0.5f;

        /// <summary>먹이 하나를 먹은 뒤의 배부름.</summary>
        public static float AfterMeal(float fullSeconds)
        {
            float next = (fullSeconds > 0f ? fullSeconds : 0f) + FoodSeconds;
            return next < MaxFullSeconds ? next : MaxFullSeconds;
        }

        /// <summary>바라보는 쪽을 기준으로 한 방향 이름. 각도는 오른쪽이 +다.</summary>
        public static string DirectionName(float degrees)
        {
            degrees = ((degrees % 360f) + 540f) % 360f - 180f;
            float size = degrees < 0f ? -degrees : degrees;
            if (size <= 45f)
                return "앞쪽";
            if (size >= 135f)
                return "뒤쪽";
            return degrees > 0f ? "오른쪽" : "왼쪽";
        }

        /// <summary>받침이 있으면 withFinal("이"), 없으면 without("가")을 붙인다.</summary>
        public static string Josa(string word, string withFinal, string without)
        {
            if (string.IsNullOrEmpty(word))
                return word;
            char last = word[word.Length - 1];
            bool final = last >= '가' && last <= '힣' && (last - '가') % 28 != 0;
            return word + (final ? withFinal : without);
        }
    }
}
