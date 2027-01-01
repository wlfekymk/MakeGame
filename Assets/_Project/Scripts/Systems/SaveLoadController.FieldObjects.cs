using UnityEngine;

namespace MakeGame.Systems
{
    /// <summary>들에 놓아둔 것(덫, 내려놓은 물건, 궤짝)을 저장하고 되살린다.</summary>
    public partial class SaveLoadController
    {
        /// <summary>놓아둔 것을 저장 데이터에 적는다.</summary>
        private static void SaveFieldObjects(SaveData data)
        {
            foreach (FoodTrap trap in FoodTrap.Active)
            {
                Vector3 at = trap.transform.position;
                data.foodTraps.Add(new FoodTrapSaveEntry
                {
                    kind = (int)trap.Kind,
                    posX = at.x,
                    posY = trap.Kind == FoodTrapKind.Fish ? OceanWaves.SeaLevel : at.y,
                    posZ = at.z,
                    yaw = trap.transform.eulerAngles.y,
                    depth = trap.Depth,
                    progressSeconds = trap.ProgressSeconds,
                    caught = trap.Caught,
                    baited = trap.Baited,
                });
            }

            foreach (GroundBundle bundle in GroundBundle.Active)
                data.groundBundles.Add(ToCargoEntry(bundle.transform, bundle.Contents, bundle.Floating, bundle.OnDeck));
            foreach (DragCrate crate in DragCrate.Active)
                data.dragCrates.Add(ToCargoEntry(crate.transform, crate.Chest.State, crate.Floating, crate.OnDeck));
        }

        private static FieldCargoSaveEntry ToCargoEntry(Transform target, StorageChestState state, bool floating, bool onDeck)
        {
            Vector3 at = DeckSeat.SavePosition(target);
            var entry = new FieldCargoSaveEntry
            {
                posX = at.x,
                posY = floating ? OceanWaves.SeaLevel : at.y,
                posZ = at.z,
                yaw = DeckSeat.SaveYaw(target),
                floating = floating,
                onDeck = onDeck,
                tier = state.tier,
            };
            BuildingSystem.AppendChestItems(state, entry.items);
            return entry;
        }

        /// <summary>저장된 물건 목록을 되살린다. 아이템 이름이 사라졌으면 그 줄만 건너뛴다.</summary>
        private StorageChestState ToCargoState(FieldCargoSaveEntry entry)
        {
            var state = new StorageChestState { tier = entry.tier };
            if (entry.items == null)
                return state;
            foreach (ChestItemSaveEntry line in entry.items)
            {
                Data.ItemData item = line != null ? FindItemDataByName(line.itemName) : null;
                for (int i = 0; item != null && i < line.Count; i++)
                    state.items.Add(new Player.InventoryItem(item) { remainingUses = line.remainingUses, spoilAgeSeconds = line.spoilAgeSeconds });
            }
            return state;
        }

        /// <summary>지금 놓여 있는 것을 치우고 저장된 것을 세운다. 뗏목과 시계를 되돌린 뒤에 부른다.</summary>
        private void RestoreFieldObjects(SaveData data)
        {
            FoodTrap.ClearAll();
            if (data.foodTraps != null)
            {
                foreach (FoodTrapSaveEntry entry in data.foodTraps)
                {
                    if (entry == null || !System.Enum.IsDefined(typeof(FoodTrapKind), entry.kind))
                        continue;
                    FoodTrap.Create((FoodTrapKind)entry.kind, new Vector3(entry.posX, entry.posY, entry.posZ), entry.yaw, entry.depth)
                        .ApplySavedState(entry.progressSeconds, entry.caught, entry.baited);
                }
            }

            GroundBundle.ClearAll();
            if (data.groundBundles != null)
            {
                foreach (FieldCargoSaveEntry entry in data.groundBundles)
                {
                    StorageChestState state = ToCargoState(entry);
                    if (state.items.Count > 0)
                        GroundBundle.Create(state.items, new Vector3(entry.posX, entry.posY, entry.posZ), entry.yaw, entry.floating, entry.onDeck);
                }
            }

            DragCrate.ClearAll();
            if (data.dragCrates != null)
            {
                foreach (FieldCargoSaveEntry entry in data.dragCrates)
                    DragCrate.Create(new Vector3(entry.posX, entry.posY, entry.posZ), entry.yaw, ToCargoState(entry), entry.floating, entry.onDeck);
            }
        }
    }
}
