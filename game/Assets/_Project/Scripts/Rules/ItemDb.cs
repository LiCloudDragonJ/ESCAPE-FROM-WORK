using System;
using System.Collections.Generic;

namespace EscapeFromWork.Rules
{
    /// <summary>掉落档位 T0–T4（03-balance §2.1）。</summary>
    public enum LootTier
    {
        T0 = 0,
        T1 = 1,
        T2 = 2,
        T3 = 3,
        T4 = 4,
    }

    /// <summary>一件物品的静态定义。数值全部是占位，等 M3 经济表拍板后回填。</summary>
    public sealed class ItemDef
    {
        /// <summary>唯一 id（存档 / 网络同步用）。</summary>
        public string Id { get; }

        /// <summary>中文显示名。</summary>
        public string DisplayName { get; }

        /// <summary>占用格宽（未旋转）。</summary>
        public int Width { get; }

        /// <summary>占用格高（未旋转）。</summary>
        public int Height { get; }

        /// <summary>单件重量（kg）。</summary>
        public float WeightKg { get; }

        /// <summary>单摞上限（1 = 不可堆叠）。</summary>
        public int MaxStack { get; }

        /// <summary>单件价值（C = 10,000 为单位的内部整数，占位）。</summary>
        public int Value { get; }

        /// <summary>掉落档位。</summary>
        public LootTier Tier { get; }

        /// <summary>是否可堆叠。</summary>
        public bool Stackable => MaxStack > 1;

        /// <summary>构造一件物品定义。</summary>
        public ItemDef(string id, string displayName, int width, int height, float weightKg, int maxStack, int value, LootTier tier)
        {
            if (string.IsNullOrEmpty(id))
            {
                throw new ArgumentException("物品 id 不能为空", nameof(id));
            }

            if (width <= 0 || height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), "物品尺寸必须为正");
            }

            if (maxStack <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(maxStack), "单摞上限必须为正");
            }

            Id = id;
            DisplayName = displayName;
            Width = width;
            Height = height;
            WeightKg = weightKg;
            MaxStack = maxStack;
            Value = value;
            Tier = tier;
        }
    }

    /// <summary>背包里的一摞物品。</summary>
    public struct ItemStack
    {
        /// <summary>物品定义。</summary>
        public ItemDef Def;

        /// <summary>这一摞的件数。</summary>
        public int Count;

        /// <summary>构造一摞物品。</summary>
        public ItemStack(ItemDef def, int count)
        {
            Def = def;
            Count = count;
        }
    }

    /// <summary>
    /// 占位物品表：18 件，五档各至少 3 件，尺寸 1×1 到 2×3，可堆叠的给 5–30 上限。
    /// 价值单位 C = 10,000，档位区间按 03-balance §2.1（T0 100–300 / T1 500–1,200 / T2 2,000–5,000 /
    /// T3 8,000–20,000 / T4 30,000–80,000），等经济表拍板后整体替换。
    /// </summary>
    public static class ItemDb
    {
        private static readonly List<ItemDef> Items = new List<ItemDef>
        {
            // T0 · 废料
            new ItemDef("t0-office-mug", "办公马克杯", 1, 1, 0.4f, 1, 120, LootTier.T0),
            new ItemDef("t0-paper-stack", "打印纸", 1, 1, 0.8f, 10, 100, LootTier.T0),
            new ItemDef("t0-desk-toy", "桌上摆件", 1, 1, 0.3f, 1, 180, LootTier.T0),
            new ItemDef("t0-cable", "废网线", 1, 1, 0.2f, 10, 110, LootTier.T0),

            // T1 · 常用
            new ItemDef("t1-usb-drive", "U 盘", 1, 1, 0.05f, 5, 600, LootTier.T1),
            new ItemDef("t1-badge", "员工工牌", 1, 1, 0.05f, 1, 800, LootTier.T1),
            new ItemDef("t1-toolbox", "工具包", 2, 1, 2.5f, 1, 1000, LootTier.T1),
            new ItemDef("t1-tape", "封箱胶带", 1, 1, 0.2f, 5, 550, LootTier.T1),

            // T2 · 值钱
            new ItemDef("t2-laptop", "笔记本电脑", 2, 1, 1.8f, 1, 3000, LootTier.T2),
            new ItemDef("t2-router", "企业路由器", 2, 1, 1.4f, 1, 2500, LootTier.T2),
            new ItemDef("t2-medkit", "医疗包", 1, 1, 0.7f, 3, 2200, LootTier.T2),
            new ItemDef("t2-hard-drive", "硬盘", 1, 1, 0.6f, 2, 3500, LootTier.T2),

            // T3 · 稀有
            new ItemDef("t3-server-blade", "服务器刀片", 2, 3, 9f, 1, 12000, LootTier.T3),
            new ItemDef("t3-data-core", "数据核心", 1, 2, 3f, 1, 18000, LootTier.T3),
            new ItemDef("t3-encrypted-laptop", "加密笔记本", 2, 1, 1.8f, 1, 9000, LootTier.T3),

            // T4 · 传奇
            new ItemDef("t4-bearer-bond", "不记名债券", 1, 1, 0.05f, 5, 60000, LootTier.T4),
            new ItemDef("t4-exec-handbook", "高管手册", 1, 2, 1.2f, 1, 35000, LootTier.T4),
            new ItemDef("t4-oil-painting", "油画", 2, 2, 5f, 1, 50000, LootTier.T4),
        };

        private static readonly List<ItemDef>[] ByTierLists = BuildTierLists();
        private static readonly Dictionary<string, ItemDef> ById = BuildIndex();

        /// <summary>全部物品（只读）。</summary>
        public static IReadOnlyList<ItemDef> All => Items;

        /// <summary>按 id 取物品，找不到返回 null。</summary>
        public static ItemDef Get(string id)
        {
            if (string.IsNullOrEmpty(id))
            {
                return null;
            }

            ItemDef def;
            return ById.TryGetValue(id, out def) ? def : null;
        }

        /// <summary>某一档位的全部物品（只读）。</summary>
        public static IReadOnlyList<ItemDef> ByTier(LootTier tier)
        {
            return ByTierLists[(int)tier];
        }

        private static List<ItemDef>[] BuildTierLists()
        {
            List<ItemDef>[] lists =
            {
                new List<ItemDef>(), new List<ItemDef>(), new List<ItemDef>(), new List<ItemDef>(), new List<ItemDef>(),
            };

            for (int i = 0; i < Items.Count; i++)
            {
                lists[(int)Items[i].Tier].Add(Items[i]);
            }

            return lists;
        }

        private static Dictionary<string, ItemDef> BuildIndex()
        {
            Dictionary<string, ItemDef> index = new Dictionary<string, ItemDef>(Items.Count);
            for (int i = 0; i < Items.Count; i++)
            {
                index.Add(Items[i].Id, Items[i]);
            }

            return index;
        }
    }
}
