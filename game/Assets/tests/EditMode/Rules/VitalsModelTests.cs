using EscapeFromWork.Rules;
using NUnit.Framework;

namespace EscapeFromWork.Tests
{
    /// <summary>倒地 / 流血 / 救起 / 自救的生命状态机（06 §8 #14）。</summary>
    public sealed class VitalsModelTests
    {
        private static DamageResult Hit(float hp)
        {
            return new DamageResult { HpDamage = hp, Zone = HitZone.Thorax };
        }

        private static VitalsModel Downed()
        {
            VitalsModel vitals = new VitalsModel();
            vitals.ApplyDamage(Hit(200f));
            return vitals;
        }

        [Test]
        public void Damage_BelowZeroGoesDownedWith60sBleed()
        {
            VitalsModel vitals = new VitalsModel();
            vitals.ApplyDamage(Hit(120f));
            Assert.That(vitals.State, Is.EqualTo(VitalState.Downed));
            Assert.That(vitals.Health, Is.EqualTo(0f));
            Assert.That(vitals.BleedRemaining, Is.EqualTo(60f).Within(1e-4f));
            Assert.That(vitals.IsBleedingOut, Is.True);
        }

        [Test]
        public void Downed_BleedsOutToDeadIn60s()
        {
            VitalsModel vitals = Downed();
            vitals.Tick(59.5f);
            Assert.That(vitals.State, Is.EqualTo(VitalState.Downed));
            vitals.Tick(0.6f);
            Assert.That(vitals.State, Is.EqualTo(VitalState.Dead));
            Assert.That(vitals.BleedRemaining, Is.EqualTo(0f));
        }

        [Test]
        public void Downed_TakingDamageDiesImmediately()
        {
            VitalsModel vitals = Downed();
            vitals.ApplyDamage(Hit(1f));
            Assert.That(vitals.State, Is.EqualTo(VitalState.Dead));
        }

        [Test]
        public void Revive_RestoresFortyPercent()
        {
            VitalsModel vitals = Downed();
            Assert.That(vitals.Revive(), Is.True);
            Assert.That(vitals.State, Is.EqualTo(VitalState.Alive));
            Assert.That(vitals.Health, Is.EqualTo(40f).Within(1e-4f));
            Assert.That(vitals.IsBleedingOut, Is.False);
        }

        [Test]
        public void SelfRescue_SoloOnceOnly()
        {
            VitalsModel vitals = Downed();
            Assert.That(vitals.TrySelfRescue(), Is.False, "没带自救针不该能自救");

            vitals = new VitalsModel();
            vitals.SelfRescueCharges = VitalsTuning.SoloSelfRescueCharges;
            vitals.ApplyDamage(Hit(200f));
            Assert.That(vitals.TrySelfRescue(), Is.True);
            Assert.That(vitals.State, Is.EqualTo(VitalState.Alive));
            Assert.That(vitals.Health, Is.EqualTo(40f).Within(1e-4f));

            vitals.ApplyDamage(Hit(200f));
            Assert.That(vitals.State, Is.EqualTo(VitalState.Downed));
            Assert.That(vitals.TrySelfRescue(), Is.False, "单排只有一支自救针");
        }

        [Test]
        public void Dead_IgnoresDamage()
        {
            VitalsModel vitals = Downed();
            vitals.ApplyDamage(Hit(5f));
            Assert.That(vitals.State, Is.EqualTo(VitalState.Dead));

            vitals.ApplyDamage(Hit(1000f));
            Assert.That(vitals.State, Is.EqualTo(VitalState.Dead));
            Assert.That(vitals.Health, Is.EqualTo(0f));
        }

        [Test]
        public void CanShoot_FalseWhileDowned()
        {
            VitalsModel vitals = new VitalsModel();
            Assert.That(vitals.CanShoot, Is.True);
            vitals.ApplyDamage(Hit(200f));
            Assert.That(vitals.CanShoot, Is.False);
            vitals.ApplyDamage(Hit(1f));
            Assert.That(vitals.State, Is.EqualTo(VitalState.Dead));
            Assert.That(vitals.CanShoot, Is.False);
        }
    }
}
