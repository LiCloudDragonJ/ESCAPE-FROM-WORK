using System;
using EscapeFromWork.Rules;
using NUnit.Framework;

namespace EscapeFromWork.Tests
{
    /// <summary>
    /// 护甲等级 × 子弹等级的伤害结算回归。数值全是 DamageTuning 里的占位值，
    /// 矩阵定稿后这些期望值会一起改，但"谁该挡住谁"的语义不该变。
    /// </summary>
    public sealed class DamageModelTests
    {
        /// <summary>把掷骰钉死的 Random：0 = 必穿透，接近 1 = 必被挡。</summary>
        private sealed class FixedRandom : Random
        {
            private readonly double _value;

            public FixedRandom(double value)
            {
                _value = value;
            }

            public override double NextDouble()
            {
                return _value;
            }
        }

        private static DamagePacket Packet(float baseDamage, AmmoTier ammo, HitZone zone)
        {
            return new DamagePacket(baseDamage, ammo, zone);
        }

        [Test]
        public void Unarmored_AlwaysPenetrates()
        {
            DamagePacket packet = Packet(25f, AmmoTier.T2, HitZone.Thorax);
            Assert.That(DamageResolver.PenetrationChance(packet, null), Is.EqualTo(1f));
            Assert.That(DamageResolver.PenetrationChance(packet, new ArmorState(ArmorTier.Unarmored)), Is.EqualTo(1f));

            DamageResult result = DamageResolver.Resolve(packet, null, new FixedRandom(0.999));
            Assert.That(result.Penetrated, Is.True);
            Assert.That(result.HpDamage, Is.EqualTo(25f).Within(1e-4f));
            Assert.That(result.ArmorDurabilityLoss, Is.EqualTo(0f));
        }

        [Test]
        public void Head_SkipsArmorAndUsesMultiplier()
        {
            DamagePacket packet = Packet(30f, AmmoTier.T4, HitZone.Head);
            ArmorState armor = new ArmorState(ArmorTier.Class4);
            Assert.That(armor.Covers(HitZone.Head), Is.False);
            Assert.That(DamageResolver.PenetrationChance(packet, armor), Is.EqualTo(1f));

            DamageResult result = DamageResolver.Resolve(packet, armor, new FixedRandom(0.999));
            Assert.That(result.Penetrated, Is.True);
            Assert.That(result.HpDamage, Is.EqualTo(60f).Within(1e-4f));
            Assert.That(result.ArmorDurabilityLoss, Is.EqualTo(0f));
            Assert.That(armor.Durability, Is.EqualTo(armor.MaxDurability));
        }

        [Test]
        public void Blocked_HitDealsBluntDamageAndWearsArmor()
        {
            DamagePacket packet = Packet(30f, AmmoTier.T1, HitZone.Thorax);
            ArmorState armor = new ArmorState(ArmorTier.Class3);
            Assert.That(DamageResolver.PenetrationChance(packet, armor), Is.EqualTo(0.30f).Within(1e-4f));

            DamageResult result = DamageResolver.Resolve(packet, armor, new FixedRandom(0.99));
            Assert.That(result.Penetrated, Is.False);
            Assert.That(result.HpDamage, Is.EqualTo(4.5f).Within(1e-4f));
            Assert.That(result.ArmorDurabilityLoss, Is.EqualTo(1.5f).Within(1e-4f));
            Assert.That(armor.Durability, Is.EqualTo(armor.MaxDurability - 1.5f).Within(1e-4f));
        }

        [Test]
        public void BrokenArmor_TreatedAsUnarmored()
        {
            DamagePacket packet = Packet(20f, AmmoTier.T4, HitZone.Thorax);
            ArmorState armor = new ArmorState(ArmorTier.Class4, 160f);
            armor.Durability = 0f;
            Assert.That(armor.IsBroken, Is.True);
            Assert.That(DamageResolver.PenetrationChance(packet, armor), Is.EqualTo(1f));

            DamageResult result = DamageResolver.Resolve(packet, armor, new FixedRandom(0.99));
            Assert.That(result.Penetrated, Is.True);
            Assert.That(result.HpDamage, Is.EqualTo(20f).Within(1e-4f));
            Assert.That(result.ArmorDurabilityLoss, Is.EqualTo(0f));
        }

        [Test]
        public void ShotsToKill_ThirtyDamageNeedsFourShots()
        {
            DamagePacket packet = Packet(30f, AmmoTier.T2, HitZone.Thorax);
            Assert.That(DamageResolver.ShotsToKill(100f, packet, true), Is.EqualTo(4));
        }

        [Test]
        public void SecondsToKill_FourShotsAt600RpmIsPointThree()
        {
            Assert.That(DamageResolver.SecondsToKill(4, 600f), Is.EqualTo(0.3f).Within(1e-4f));
        }

        [Test]
        public void Resolve_IsDeterministicForSameSeed()
        {
            Random a = new Random(2024);
            Random b = new Random(2024);
            ArmorState armorA = new ArmorState(ArmorTier.Class2);
            ArmorState armorB = new ArmorState(ArmorTier.Class2);

            for (int i = 0; i < 30; i++)
            {
                DamagePacket packet = Packet(18f, AmmoTier.T2, HitZone.Thorax);
                DamageResult ra = DamageResolver.Resolve(packet, armorA, a);
                DamageResult rb = DamageResolver.Resolve(packet, armorB, b);
                Assert.That(rb.HpDamage, Is.EqualTo(ra.HpDamage).Within(1e-6f));
                Assert.That(rb.ArmorDurabilityLoss, Is.EqualTo(ra.ArmorDurabilityLoss).Within(1e-6f));
                Assert.That(rb.Penetrated, Is.EqualTo(ra.Penetrated));
            }
        }
    }
}
