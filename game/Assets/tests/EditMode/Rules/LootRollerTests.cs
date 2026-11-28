using System;
using System.Collections.Generic;
using EscapeFromWork.Rules;
using NUnit.Framework;

namespace EscapeFromWork.Tests
{
    /// <summary>容器掉落：档位权重、件数区间、同 seed 可重放。</summary>
    public sealed class LootRollerTests
    {
        [Test]
        public void Determinism_SameSeedSameSequence()
        {
            LootRoller a = new LootRoller(new Random(4242));
            LootRoller b = new LootRoller(new Random(4242));
            for (int i = 0; i < 100; i++)
            {
                List<ItemStack> ra = a.Roll(ContainerKind.ServerRack);
                List<ItemStack> rb = b.Roll(ContainerKind.ServerRack);
                Assert.That(rb.Count, Is.EqualTo(ra.Count));
                for (int j = 0; j < ra.Count; j++)
                {
                    Assert.That(rb[j].Def.Id, Is.EqualTo(ra[j].Def.Id));
                    Assert.That(rb[j].Count, Is.EqualTo(ra[j].Count));
                }
            }
        }

        [Test]
        public void GlobalTierShare_MatchesSixtyTwentyFiveTenFourOne()
        {
            LootRoller roller = new LootRoller(new Random(99));
            int[] counts = new int[5];
            const int Rolls = 20000;
            for (int i = 0; i < Rolls; i++)
            {
                counts[(int)roller.RollTierGlobal()]++;
            }

            float[] expected = { 0.60f, 0.25f, 0.10f, 0.04f, 0.01f };
            for (int tier = 0; tier < 5; tier++)
            {
                float share = counts[tier] / (float)Rolls;
                Assert.That(share, Is.EqualTo(expected[tier]).Within(0.02f), "档位 " + tier + " 占比偏了");
            }
        }

        [Test]
        public void Roll_RespectsItemCountRange()
        {
            LootRoller roller = new LootRoller(new Random(7));
            foreach (ContainerKind kind in Enum.GetValues(typeof(ContainerKind)))
            {
                LootProfile profile = LootTuning.Profile(kind);
                for (int i = 0; i < 200; i++)
                {
                    List<ItemStack> stacks = roller.Roll(kind);
                    Assert.That(stacks.Count, Is.InRange(profile.MinItems, profile.MaxItems), kind + " 件数越界");
                }
            }
        }

        [Test]
        public void Profile_EachKindHasWeightsSummingPositive()
        {
            foreach (ContainerKind kind in Enum.GetValues(typeof(ContainerKind)))
            {
                LootProfile profile = LootTuning.Profile(kind);
                Assert.That(profile, Is.Not.Null, kind + " 没有画像");
                Assert.That(profile.TierWeights.Length, Is.EqualTo(5), kind + " 权重长度应为 5");
                Assert.That(profile.TotalWeight, Is.GreaterThan(0), kind + " 权重和应为正");
            }
        }

        [Test]
        public void PickItem_ReturnsItemOfRequestedTier()
        {
            LootRoller roller = new LootRoller(new Random(11));
            for (int tier = 0; tier < 5; tier++)
            {
                LootTier lootTier = (LootTier)tier;
                for (int i = 0; i < 20; i++)
                {
                    ItemDef item = roller.PickItem(lootTier);
                    Assert.That(item, Is.Not.Null, "档位 " + lootTier + " 应该有物品");
                    Assert.That(item.Tier, Is.EqualTo(lootTier));
                }
            }
        }
    }
}
