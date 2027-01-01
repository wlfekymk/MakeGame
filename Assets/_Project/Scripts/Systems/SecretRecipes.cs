using System;

namespace MakeGame.Systems
{
    /// <summary>
    /// 때가 될 때까지 제작 창에 나오지 않는 제작법. 여객기 잔해에서 처음부터 줍는 이상한 재료(금 간 유리알,
    /// 가는 구리선, 주름진 고무관, 은빛 얇은 막)가 어디에 쓰이는지는 제작 기술이 오른 뒤에야 드러난다.
    /// </summary>
    public static class SecretRecipes
    {
        private static readonly string[] Names = { "이마등", "잠수 호흡기", "잠수등" };
        private static readonly string[] Materials = { "금 간 유리알", "가는 구리선", "주름진 고무관", "은빛 얇은 막" };

        /// <summary>잔해에서 한 번만 나와 잃으면 다시 구할 수 없는 재료인가. 가방에서 버릴 때 한 번 더 묻는다.</summary>
        public static bool IsOneOfAKind(string itemName)
        {
            return Array.IndexOf(Materials, itemName) >= 0;
        }

        /// <summary>바다에 쏟아지지 않는 짐인가. 한 번뿐인 재료와 그것으로 만든 물건은 잃으면 되찾을 길이 없어 상자에 걸려 남는다.</summary>
        public static bool StaysInCargo(string itemName)
        {
            return IsOneOfAKind(itemName) || Array.IndexOf(Names, itemName) >= 0;
        }

        /// <summary>아직 감춰 둘 제작법인가. 기술이 닿으면 재료가 없어도 보여, 무엇을 찾아야 하는지 알 수 있다.</summary>
        public static bool IsHidden(string recipeName, int skillLevel, int requiredLevel)
        {
            return skillLevel < requiredLevel && Array.IndexOf(Names, recipeName) >= 0;
        }
    }
}
