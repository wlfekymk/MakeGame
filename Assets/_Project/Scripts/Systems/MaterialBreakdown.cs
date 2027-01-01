using System;
using System.Collections.Generic;
using MakeGame.Data;

namespace MakeGame.Systems
{
    /// <summary>
    /// 제작법 하나에 드는 재료를 하위 재료까지 펼친다. 모자란 재료에 제작법이 있으면 그 모자란 개수만큼 만드는 데
    /// 드는 재료를 이어서 센다. 들고 있는 물건은 한 번만 쓴다. 곧바로 드는 재료가 먼저 가져가고, 남은 것이 하위 재료의 몫이다.
    /// </summary>
    public sealed class MaterialBreakdown
    {
        /// <summary>끝없이 이어지는 제작법이 생겨도 멈추는 깊이.</summary>
        private const int MaxDepth = 6;

        public struct Row
        {
            public ItemData item;
            public int depth;

            /// <summary>이 줄에 쓸 수 있는 개수. 맨 윗단은 들고 있는 개수 그대로다.</summary>
            public int have;
            public int need;

            /// <summary>모자라지만 들고 있는 재료로 만들어 채울 수 있는가.</summary>
            public bool coveredByCrafting;

            public int Missing => Math.Max(0, need - have);
        }

        /// <summary>위에서 아래로 그릴 줄. 하위 재료는 depth가 1씩 깊다.</summary>
        public readonly List<Row> rows = new List<Row>();

        /// <summary>만들 수 없어 직접 모아야 하는 재료와 그 모자란 개수의 합(need).</summary>
        public readonly List<Row> toGather = new List<Row>();

        /// <summary>하위 재료까지 펼친 줄이 하나라도 있는가.</summary>
        public bool HasSubMaterials { get; private set; }

        private readonly Dictionary<ItemData, int> stock = new Dictionary<ItemData, int>();
        private readonly List<ItemData> path = new List<ItemData>();
        private Func<ItemData, int> countOf;
        private Func<ItemData, CraftingRecipe> recipeFor;

        public void Clear()
        {
            rows.Clear();
            toGather.Clear();
            stock.Clear();
            path.Clear();
            HasSubMaterials = false;
        }

        /// <param name="count">지금 들고 있는 개수</param>
        /// <param name="findRecipe">그 재료를 만드는 제작법. 없으면 null</param>
        public void Build(CraftingRecipe recipe, Func<ItemData, int> count, Func<ItemData, CraftingRecipe> findRecipe)
        {
            Clear();
            if (recipe is null)
                return;

            countOf = count;
            recipeFor = findRecipe;
            if (!(recipe.resultItem is null))
                path.Add(recipe.resultItem);
            Expand(recipe, 1, 0);
        }

        /// <summary>한 단을 펼친다. 모자란 것을 전부 채울 수 있으면 true.</summary>
        private bool Expand(CraftingRecipe recipe, int crafts, int depth)
        {
            var materials = recipe.requiredMaterials;
            if (materials == null)
                return true;

            // 같은 단의 재료가 먼저 제 몫을 챙긴 뒤에야 하위 재료를 센다.
            var available = new int[materials.Count];
            for (int i = 0; i < materials.Count; i++)
            {
                if (!IsUsable(materials[i]))
                    continue;

                available[i] = StockOf(materials[i].item);
                stock[materials[i].item] = Math.Max(0, available[i] - materials[i].quantity * crafts);
            }

            bool covered = true;
            for (int i = 0; i < materials.Count; i++)
            {
                if (!IsUsable(materials[i]))
                    continue;

                var row = new Row { item = materials[i].item, depth = depth, have = available[i], need = materials[i].quantity * crafts };
                int index = rows.Count;
                rows.Add(row);
                if (row.Missing == 0)
                    continue;

                var sub = depth + 1 < MaxDepth && !path.Contains(row.item) ? recipeFor(row.item) : null;
                if (sub is null)
                {
                    AddToGather(row);
                    covered = false;
                    continue;
                }

                HasSubMaterials = true;
                int batch = Math.Max(1, sub.resultQuantity);
                path.Add(row.item);
                row.coveredByCrafting = Expand(sub, (row.Missing + batch - 1) / batch, depth + 1);
                path.RemoveAt(path.Count - 1);
                rows[index] = row;
                covered &= row.coveredByCrafting;
            }

            return covered;
        }

        private static bool IsUsable(CraftingRecipe.MaterialRequirement requirement)
        {
            return requirement != null && !(requirement.item is null) && requirement.quantity > 0;
        }

        private int StockOf(ItemData item)
        {
            if (!stock.TryGetValue(item, out int count))
                stock[item] = count = countOf(item);
            return count;
        }

        private void AddToGather(Row row)
        {
            for (int i = 0; i < toGather.Count; i++)
            {
                if (!ReferenceEquals(toGather[i].item, row.item))
                    continue;

                var sum = toGather[i];
                sum.need += row.Missing;
                toGather[i] = sum;
                return;
            }

            toGather.Add(new Row { item = row.item, need = row.Missing });
        }
    }
}
