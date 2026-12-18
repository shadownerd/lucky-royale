using Game.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public class FireRulesTests
    {
        [Test]
        public void FirstShot_AlwaysAllowed()
        {
            Assert.IsTrue(FireRules.CooldownElapsed(double.NegativeInfinity, 0.0, 0.2f));
        }

        [Test]
        public void Cooldown_AllowsSlightlyEarlyShots_RejectsSpam()
        {
            const float interval = 0.2f;
            Assert.IsTrue(FireRules.CooldownElapsed(10.0, 10.0 + interval, interval));
            Assert.IsTrue(FireRules.CooldownElapsed(10.0, 10.0 + interval * 0.8, interval), "within tolerance");
            Assert.IsFalse(FireRules.CooldownElapsed(10.0, 10.0 + interval * 0.5, interval), "too early");
            Assert.IsFalse(FireRules.CooldownElapsed(10.0, 10.0, interval));
        }

        [Test]
        public void Origin_MustBeNearShooter()
        {
            Assert.IsTrue(FireRules.OriginPlausible(0f));
            Assert.IsTrue(FireRules.OriginPlausible(FireRules.MaxOriginOffset * FireRules.MaxOriginOffset));
            Assert.IsFalse(FireRules.OriginPlausible(16f));
        }

        [Test]
        public void FireTime_ClampedToRewindWindow()
        {
            const double now = 100.0;
            Assert.AreEqual(99.9, FireRules.ClampFireTime(99.9, now), 1e-9, "ordinary latency kept");
            Assert.AreEqual(now - FireRules.MaxRewindSeconds, FireRules.ClampFireTime(90.0, now), 1e-9, "too far in the past");
            Assert.AreEqual(now, FireRules.ClampFireTime(101.0, now), 1e-9, "future claim");
            Assert.AreEqual(now, FireRules.ClampFireTime(double.NaN, now), 1e-9);
        }

        [Test]
        public void Splash_FallsOffLinearly()
        {
            Assert.AreEqual(50, FireRules.SplashDamage(50, 0f, 4f));
            Assert.AreEqual(25, FireRules.SplashDamage(50, 2f, 4f));
            Assert.AreEqual(0, FireRules.SplashDamage(50, 4f, 4f));
            Assert.AreEqual(1, FireRules.SplashDamage(50, 3.99f, 4f), "edge still scratches");
            Assert.AreEqual(0, FireRules.SplashDamage(50, 1f, 0f), "no splash radius");
        }

        [Test]
        public void Damage_ClampsAtZero()
        {
            Assert.AreEqual(80, FireRules.ApplyDamage(100, 20));
            Assert.AreEqual(0, FireRules.ApplyDamage(20, 20));
            Assert.AreEqual(0, FireRules.ApplyDamage(5, 20));
        }

        [Test]
        public void PenPoints_StayInsidePen()
        {
            var rng = new System.Random(1234);
            for (var i = 0; i < 500; i++)
            {
                var p = PlayArea.RandomPenPoint(rng);
                Assert.IsTrue(PlayArea.IsInPen(p), $"{p} outside pen");
                Assert.AreEqual(0f, p.y);
            }
            Assert.IsFalse(PlayArea.IsInPen(Vector3.zero), "arena centre is not the pen");
        }
    }
}
