using System;
using MakeGame.Data;
using MakeGame.Player;

namespace MakeGame.Systems
{
    /// <summary>맞은 순간의 소리와 파편을 고르는 무기 갈래.</summary>
    public enum WeaponFamily { Fist, Knife, Hatchet, Spear }

    /// <summary>
    /// 무기 갈래별 손맛의 단일 소스. 피해량은 아이템(ItemData.weaponDamage)이 정하고, 여기서는
    /// 얼마나 빠르고, 멀리 닿고, 넓게 베고, 크게 밀치는지를 정한다.
    ///
    /// 칼은 빠르고 모르는 적의 급소를 찌른다. 손도끼는 느리지만 여럿을 한꺼번에 베고 크게 밀친다.
    /// 창은 멀리 닿지만 겨냥이 좁다. 맨손은 약하지만 무기가 없어도 싸울 수 있게 해 준다.
    /// </summary>
    public sealed class WeaponProfile
    {
        public WeaponFamily family;
        public float swingSeconds;    // 한 번 휘두르는 전체 시간. 다음 공격까지의 간격이기도 하다
        public float reach;           // 눈에서 닿는 거리(m)
        public float halfAngle;       // 겨냥에서 벗어나도 맞는 각도(도)
        public int maxTargets;
        public float push;            // 밀치는 거리(m)
        public float stagger;         // 움찔하는 시간의 배수
        public float heavyMultiplier;
        public float unawareMultiplier;

        /// <summary>맨손 피해량. 무기 아이템이 없어 여기서 정한다.</summary>
        public const float FistDamage = 4f;

        private static readonly WeaponProfile Fist = new WeaponProfile
        {
            family = WeaponFamily.Fist, swingSeconds = 0.42f, reach = 2.3f, halfAngle = 30f, maxTargets = 1,
            push = 0.25f, stagger = 0.6f, heavyMultiplier = 2f, unawareMultiplier = 1f,
        };

        private static readonly WeaponProfile Knife = new WeaponProfile
        {
            family = WeaponFamily.Knife, swingSeconds = 0.38f, reach = 2.5f, halfAngle = 30f, maxTargets = 1,
            push = 0.2f, stagger = 0.7f, heavyMultiplier = 2f, unawareMultiplier = 2.5f,
        };

        private static readonly WeaponProfile Hatchet = new WeaponProfile
        {
            family = WeaponFamily.Hatchet, swingSeconds = 0.68f, reach = 2.7f, halfAngle = 48f, maxTargets = 3,
            push = 0.9f, stagger = 1.5f, heavyMultiplier = 2.1f, unawareMultiplier = 1.3f,
        };

        private static readonly WeaponProfile Spear = new WeaponProfile
        {
            family = WeaponFamily.Spear, swingSeconds = 0.62f, reach = 3.8f, halfAngle = 15f, maxTargets = 1,
            push = 0.45f, stagger = 1f, heavyMultiplier = 1.9f, unawareMultiplier = 1.5f,
        };

        /// <summary>아이템에 맞는 손맛. 모르는 무기는 칼처럼 다룬다. null이면 맨손이다.</summary>
        public static WeaponProfile For(ItemData item)
        {
            if (item == null)
                return Fist;
            string name = item.itemName ?? string.Empty;
            if (name.EndsWith(CombatSystem.HatchetItemName, StringComparison.Ordinal))
                return Hatchet;
            if (name.EndsWith(CombatSystem.SpearItemName, StringComparison.Ordinal))
                return Spear;
            return Knife;
        }
    }

    /// <summary>
    /// 지금 손에 쥔 무기. 마우스 휠로 고르며, 고르지 않았거나 고른 것이 없어지면 가장 센 무기다.
    /// 공격, 손 모습, 조준 안내가 모두 여기에 물어서 서로 다른 무기를 말하지 않는다. 저장하지 않는다.
    /// </summary>
    public static class WeaponSelection
    {
        private static string chosenName;

        [UnityEngine.RuntimeInitializeOnLoadMethod(UnityEngine.RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => chosenName = null;

        /// <summary>쥔 무기 한 자루. 없으면 null(맨손).</summary>
        public static InventoryItem Current(PlayerInventory inventory)
        {
            if (inventory == null)
                return null;

            InventoryItem best = null, chosen = null;
            var items = inventory.items;
            for (int i = 0; i < items.Count; i++)
            {
                InventoryItem item = items[i];
                if (item == null || item.data == null || !item.data.isWeapon)
                    continue;
                if (chosen == null && chosenName != null && item.data.itemName == chosenName)
                    chosen = item;
                if (best == null || item.data.weaponDamage > best.data.weaponDamage)
                    best = item;
            }
            return chosen ?? best;
        }

        /// <summary>가진 무기를 가방 순서대로 돌려 쥔다. 바뀌었으면 새 무기를 돌려준다.</summary>
        public static ItemData Cycle(PlayerInventory inventory, int direction)
        {
            InventoryItem current = Current(inventory);
            if (current == null)
                return null;

            var names = new System.Collections.Generic.List<ItemData>();
            foreach (InventoryItem item in inventory.items)
            {
                if (item == null || item.data == null || !item.data.isWeapon)
                    continue;
                if (!names.Exists(known => known.itemName == item.data.itemName))
                    names.Add(item.data);
            }
            if (names.Count < 2)
                return null;

            int index = names.FindIndex(known => known.itemName == current.data.itemName);
            ItemData next = names[(index + direction + names.Count) % names.Count];
            chosenName = next.itemName;
            return next;
        }
    }
}
