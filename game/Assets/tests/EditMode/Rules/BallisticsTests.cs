using EscapeFromWork.Rules;
using NUnit.Framework;

namespace EscapeFromWork.Tests
{
    /// <summary>弹道下坠与瞄准角的纯函数测试（无引擎依赖，可离线算）。</summary>
    public sealed class BallisticsTests
    {
        [Test]
        public void TimeOfFlight_IsDistanceOverVelocity()
        {
            Assert.That(Ballistics.TimeOfFlight(100f, 400f), Is.EqualTo(0.25f).Within(1e-5f));
            Assert.That(Ballistics.TimeOfFlight(50f, 500f), Is.EqualTo(0.1f).Within(1e-5f));
        }

        [Test]
        public void Drop_At400MsAnd100mIsAboutZero31m()
        {
            float drop = Ballistics.Drop(100f, 400f);
            Assert.That(drop, Is.EqualTo(0.3066f).Within(0.001f));
        }

        [Test]
        public void TryGetAimAngle_OutOfRangeReturnsFalse()
        {
            // 9.81 * 1000 / (10 * 10) = 98.1 > 1：初速不够，打不到
            float angle;
            Assert.That(Ballistics.TryGetAimAngle(1000f, 10f, out angle), Is.False);
        }

        [Test]
        public void TryGetAimAngle_ZeroDistanceIsZero()
        {
            float angle = 1f;
            Assert.That(Ballistics.TryGetAimAngle(0f, 400f, out angle), Is.True);
            Assert.That(angle, Is.EqualTo(0f));
        }
    }
}
