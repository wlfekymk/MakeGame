using System.Collections.Generic;
using UnityEngine;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 아무 데나 놓을 수 없는 설치 키트(통발, 새덫, 궤짝)를 G로 놓는 일을 맡는다. 자리가 맞는지 먼저 보고,
    /// 안 되면 까닭을 돌려준다. InteractionController가 부른다.
    /// </summary>
    public static class FieldKits
    {
        private const float PlaceDistance = 2.2f;
        private const float CrateDistance = 1.7f;
        private static Dictionary<string, ItemData> itemsByName;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => itemsByName = null;

        /// <summary>여기서 놓는 키트인지.</summary>
        public static bool IsKit(ItemData item) => item != null
            && (item.itemName == DragCrate.KitItemName || FoodTrap.TryGetKind(item.itemName, out _));

        /// <summary>플레이어 앞에 놓는다. 놓지 못하면 false와 까닭을 돌려주고 아무것도 바꾸지 않는다.</summary>
        public static bool TryPlace(ItemData kit, Transform player, out string reason)
        {
            reason = null;
            if (!IsKit(kit) || player == null)
                return false;
            if (kit.itemName == DragCrate.KitItemName)
            {
                SurfaceSpot at = SurfaceSpot.AheadOrDeck(player, CrateDistance);
                DragCrate.Create(at.position, player.eulerAngles.y + 180f, null, at.water, at.raft != null);
                return true;
            }
            SurfaceSpot spot = SurfaceSpot.Ahead(player, PlaceDistance);
            FoodTrap.TryGetKind(kit.itemName, out FoodTrapKind kind);
            if (!FoodTrap.CanPlace(kind, spot, out reason))
                return false;
            FoodTrap.Create(kind, spot.position, player.eulerAngles.y, spot.depth);
            return true;
        }

        /// <summary>이름으로 아이템을 찾는다. 없으면 null.</summary>
        public static ItemData FindItem(string itemName)
        {
            if (itemsByName == null)
            {
                ItemDataRegistry registry = ItemDataRegistry.LoadFromResources();
                if (registry == null || registry.allItems == null)
                    return null;
                itemsByName = new Dictionary<string, ItemData>();
                foreach (ItemData item in registry.allItems)
                {
                    if (item != null && !string.IsNullOrEmpty(item.itemName))
                        itemsByName[item.itemName] = item;
                }
            }
            itemsByName.TryGetValue(itemName, out ItemData found);
            return found;
        }
    }
}
