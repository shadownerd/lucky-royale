using Game.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public class ProjectileMathTests
    {
        private const float Eps = 1e-4f;

        [Test]
        public void Straight_TravelsSpeedTimesTime()
        {
            var v = ProjectileMath.LaunchVelocity(Vector3.right, 40f, 0f);
            var p = ProjectileMath.PositionAt(Vector3.up, v, 0f, 0.5f);
            Assert.That(Vector3.Distance(p, new Vector3(20f, 1f, 0f)), Is.LessThan(Eps));
        }

        [Test]
        public void AimDirection_IsFlattenedAndNormalised()
        {
            var v = ProjectileMath.LaunchVelocity(new Vector3(3f, 5f, 4f), 10f, 0f);
            Assert.AreEqual(0f, v.y, Eps);
            Assert.AreEqual(10f, v.magnitude, Eps);
            Assert.That(Vector3.Distance(v.normalized, new Vector3(0.6f, 0f, 0.8f)), Is.LessThan(Eps));
        }

        [Test]
        public void LaunchAngle_TiltsUpKeepingSpeed()
        {
            var v = ProjectileMath.LaunchVelocity(Vector3.forward, 10f, 30f);
            Assert.AreEqual(10f, v.magnitude, Eps);
            Assert.AreEqual(5f, v.y, Eps);
        }

        [Test]
        public void Gravity_ProducesArcThatComesBackDown()
        {
            var v = new Vector3(0f, 10f, 10f);
            const float g = 20f;
            // Apex at t = v.y / g = 0.5 s, back at launch height at t = 1 s.
            var apex = ProjectileMath.PositionAt(Vector3.zero, v, g, 0.5f);
            var land = ProjectileMath.PositionAt(Vector3.zero, v, g, 1f);
            Assert.AreEqual(2.5f, apex.y, Eps);
            Assert.AreEqual(0f, land.y, Eps);
            Assert.AreEqual(10f, land.z, Eps);
        }

        [Test]
        public void NegativeTime_StaysAtOrigin()
        {
            var p = ProjectileMath.PositionAt(Vector3.one, Vector3.forward * 10f, 5f, -1f);
            Assert.That(Vector3.Distance(p, Vector3.one), Is.LessThan(Eps));
        }
    }
}
