using System;

namespace EscapeFromWork.Rules
{
    /// <summary>容器类型（03-balance §2.2 的六类环境，共 15 种容器；全部占位）。</summary>
    public enum ContainerKind
    {
        DeskDrawer = 0,
        Pantry = 1,
        TrashBin = 2,
        FileCabinet = 3,
        Locker = 4,
        Toolbox = 5,
        ServerRack = 6,
        MedCabinet = 7,
        Safe = 8,
        LockedOffice = 9,
        DataCore = 10,
        OperatingRoom = 11,
        BossChest = 12,
        Vault = 13,
        PenthouseSafe = 14,
    }

    /// <summary>一种容器的掉落画像：五档权重 + 件数区间。</summary>
    public sealed class LootProfile
    {
        /// <summary>T0–T4 的相对权重。</summary>
        public readonly int[] TierWeights;

        /// <summary>这个容器最少出几件。</summary>
        public readonly int MinItems;

        /// <summary>这个容器最多出几件。</summary>
        public readonly int MaxItems;

        /// <summary>权重总和（构造时算好，掷骰不重复求和）。</summary>
        public readonly int TotalWeight;

        /// <summary>构造一个掉落画像。</summary>
        public LootProfile(int[] tierWeights, int minItems, int maxItems)
        {
            if (tierWeights == null || tierWeights.Length != 5)
            {
                throw new ArgumentException("需要 5 个档位权重", nameof(tierWeights));
            }

            if (minItems < 1 || maxItems < minItems)
            {
                throw new ArgumentOutOfRangeException(nameof(minItems), "件数区间不合法");
            }

            TierWeights = tierWeights;
            MinItems = minItems;
            MaxItems = maxItems;
            int total = 0;
            for (int i = 0; i < tierWeights.Length; i++)
            {
                total += tierWeights[i] < 0 ? 0 : tierWeights[i];
            }

            TotalWeight = total;
        }
    }

    /// <summary>
    /// 掉落数值表（03-balance §2.1 / §2.2 的占位翻译）。容器密度、价值区间与这里的权重
    /// 都是占位，等经济表拍板后整体替换；结构不变。
    /// </summary>
    public static class LootTuning
    {
        /// <summary>T0–T4 的全局权重：60 / 25 / 10 / 4 / 1。</summary>
        public static readonly int[] GlobalTierWeights = { 60, 25, 10, 4, 1 };

        /// <summary>单堆最多出多少个可堆叠物品。</summary>
        public const int MaxRollStack = 30;

        /// <summary>15 种容器的画像，下标 = ContainerKind。</summary>
        public static readonly LootProfile[] Profiles =
        {
            // 标准办公：抽屉 / 茶水间 / 垃圾桶 —— T0 为主，1–2 件
            new LootProfile(new[] { 85, 14, 1, 0, 0 }, 1, 2),
            new LootProfile(new[] { 85, 14, 1, 0, 0 }, 1, 2),
            new LootProfile(new[] { 85, 14, 1, 0, 0 }, 1, 2),

            // 办公储物：文件柜 / 储物柜 / 工具箱 —— T1 为主，1–3 件
            new LootProfile(new[] { 35, 50, 12, 3, 0 }, 1, 3),
            new LootProfile(new[] { 35, 50, 12, 3, 0 }, 1, 3),
            new LootProfile(new[] { 35, 50, 12, 3, 0 }, 1, 3),

            // 医疗 / 数据 / 物流：机柜 / 医疗柜 / 保险箱 —— T2 为主，1–3 件
            new LootProfile(new[] { 10, 30, 45, 14, 1 }, 1, 3),
            new LootProfile(new[] { 10, 30, 45, 14, 1 }, 1, 3),
            new LootProfile(new[] { 10, 30, 45, 14, 1 }, 1, 3),

            // 稀有：上锁办公室 / 数据核心 / 手术室 —— T3 为主，2–3 件
            new LootProfile(new[] { 0, 15, 35, 42, 8 }, 2, 3),
            new LootProfile(new[] { 0, 15, 35, 42, 8 }, 2, 3),
            new LootProfile(new[] { 0, 15, 35, 42, 8 }, 2, 3),

            // 传奇：Boss 箱 / 金库 / 观景层保险柜 —— T4 为主，1–2 件
            new LootProfile(new[] { 0, 0, 20, 50, 30 }, 1, 2),
            new LootProfile(new[] { 0, 0, 20, 50, 30 }, 1, 2),
            new LootProfile(new[] { 0, 0, 20, 50, 30 }, 1, 2),
        };

        /// <summary>取某种容器的画像。</summary>
        public static LootProfile Profile(ContainerKind kind)
        {
            return Profiles[(int)kind];
        }
    }
}
