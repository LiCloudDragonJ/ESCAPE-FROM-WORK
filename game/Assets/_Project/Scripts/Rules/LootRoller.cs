using System;
using System.Collections.Generic;

namespace EscapeFromWork.Rules
{
    /// <summary>
    /// 容器掉落：档位按权重掷，档内等权挑物品，可堆叠的给 1–min(MaxStack, 30) 件。
    /// 随机唯一来源是构造时注入的 System.Random，同 seed 同序列（联机重放 / 回归用）。
    /// </summary>
    public sealed class LootRoller
    {
        private readonly System.Random _rng;

        /// <summary>注入随机源。</summary>
        public LootRoller(System.Random rng)
        {
            _rng = rng ?? throw new ArgumentNullException(nameof(rng));
        }

        /// <summary>按全局权重掷一个档位。</summary>
        public LootTier RollTierGlobal()
        {
            return RollTier(LootTuning.GlobalTierWeights);
        }

        /// <summary>按某个容器的画像掷一个档位。</summary>
        public LootTier RollTier(LootProfile profile)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            return RollTier(profile.TierWeights);
        }

        /// <summary>档内等权挑一件物品（该档为空时返回 null）。</summary>
        public ItemDef PickItem(LootTier tier)
        {
            IReadOnlyList<ItemDef> pool = ItemDb.ByTier(tier);
            if (pool.Count == 0)
            {
                return null;
            }

            return pool[_rng.Next(pool.Count)];
        }

        /// <summary>滚一整个容器：先定件数，再逐件定档位与物品。</summary>
        public List<ItemStack> Roll(ContainerKind kind)
        {
            LootProfile profile = LootTuning.Profile(kind);
            int count = profile.MinItems >= profile.MaxItems
                ? profile.MinItems
                : _rng.Next(profile.MinItems, profile.MaxItems + 1);

            List<ItemStack> result = new List<ItemStack>(count);
            for (int i = 0; i < count; i++)
            {
                LootTier tier = RollTier(profile);
                ItemDef def = PickItem(tier);
                if (def == null)
                {
                    continue;
                }

                int stack = 1;
                if (def.Stackable)
                {
                    int max = Math.Min(def.MaxStack, LootTuning.MaxRollStack);
                    stack = _rng.Next(1, max + 1);
                }

                result.Add(new ItemStack(def, stack));
            }

            return result;
        }

        private LootTier RollTier(int[] weights)
        {
            int total = 0;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] > 0)
                {
                    total += weights[i];
                }
            }

            if (total <= 0)
            {
                return LootTier.T0;
            }

            int roll = _rng.Next(total);
            for (int i = 0; i < weights.Length; i++)
            {
                int weight = weights[i] > 0 ? weights[i] : 0;
                if (roll < weight)
                {
                    return (LootTier)i;
                }

                roll -= weight;
            }

            return LootTier.T0;
        }
    }
}
