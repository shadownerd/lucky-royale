using System.Collections.Generic;
using Game.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public class CircleScheduleTests
    {
        private static readonly List<CirclePhase> Phases = new()
        {
            new CirclePhase(10f, 20f, 30f),
            new CirclePhase(5f, 10f, 10f),
            new CirclePhase(5f, 10f, 0f),
        };

        [Test]
        public void Radius_NeverGrows()
        {
            var last = float.MaxValue;
            for (var t = 0f; t <= 80f; t += 0.25f)
            {
                var r = CircleSchedule.RadiusAt(Phases, 58f, t);
                Assert.That(r, Is.LessThanOrEqualTo(last + 1e-4f), $"t={t}");
                last = r;
            }
        }

        [Test]
        public void Holds_ThenShrinksLinearly_ThenStaysFinished()
        {
            Assert.AreEqual(58f, CircleSchedule.RadiusAt(Phases, 58f, 0f), 1e-4f);
            Assert.AreEqual(58f, CircleSchedule.RadiusAt(Phases, 58f, 9.9f), 1e-4f);
            Assert.AreEqual(44f, CircleSchedule.RadiusAt(Phases, 58f, 20f), 1e-3f); // halfway 58 → 30
            Assert.AreEqual(30f, CircleSchedule.RadiusAt(Phases, 58f, 32f), 1e-4f); // holding at 30
            Assert.AreEqual(0f, CircleSchedule.RadiusAt(Phases, 58f, 60f), 1e-4f);
            Assert.AreEqual(0f, CircleSchedule.RadiusAt(Phases, 58f, 600f), 1e-4f);
            Assert.AreEqual(60f, CircleSchedule.TotalSeconds(Phases), 1e-4f);
        }

        [Test]
        public void Status_ReportsPhaseAndTimeLeft()
        {
            var hold = CircleSchedule.Evaluate(Phases, 58f, 4f);
            Assert.IsFalse(hold.Shrinking);
            Assert.AreEqual(6f, hold.SecondsLeft, 1e-4f);
            Assert.AreEqual(30f, hold.TargetRadius, 1e-4f);

            var shrink = CircleSchedule.Evaluate(Phases, 58f, 15f);
            Assert.IsTrue(shrink.Shrinking);
            Assert.AreEqual(15f, shrink.SecondsLeft, 1e-4f);

            Assert.IsTrue(CircleSchedule.Evaluate(Phases, 58f, 61f).Finished);
        }

        [Test]
        public void APhaseAskingForABiggerCircle_Holds()
        {
            var odd = new List<CirclePhase> { new(0f, 10f, 20f), new(0f, 10f, 40f) };
            Assert.AreEqual(20f, CircleSchedule.RadiusAt(odd, 58f, 15f), 1e-4f);
            Assert.AreEqual(20f, CircleSchedule.RadiusAt(odd, 58f, 25f), 1e-4f);
        }

        [Test]
        public void EmptySchedule_KeepsTheStartRadius()
        {
            Assert.AreEqual(58f, CircleSchedule.RadiusAt(null, 58f, 100f), 1e-4f);
            Assert.AreEqual(58f, CircleSchedule.RadiusAt(new List<CirclePhase>(), 58f, 100f), 1e-4f);
        }

        [Test]
        public void IsOutside_IgnoresHeight()
        {
            var centre = new Vector3(5f, 0f, 5f);
            Assert.IsFalse(CircleSchedule.IsOutside(new Vector3(8f, 50f, 9f), centre, 5.01f));
            Assert.IsTrue(CircleSchedule.IsOutside(new Vector3(8f, 0f, 9f), centre, 4.99f));
        }

        [Test]
        public void DefaultConfigSchedule_FinishesInsideTheTimeCap_WithRoomForTheCircleToKill()
        {
            var config = ScriptableObject.CreateInstance<MatchConfig>();
            var total = CircleSchedule.TotalSeconds(config.Circle);
            // Outside a closed circle a full-health player lasts MaxHealth / damage seconds.
            var toDie = PlayerAvatar.MaxHealth / (float)config.CircleDamagePerSecond;
            Assert.That(total + toDie, Is.LessThanOrEqualTo(MatchRules.TimeCapSeconds + 0.01f));
            Assert.AreEqual(0f, CircleSchedule.RadiusAt(config.Circle, config.CircleStartRadius, total), 1e-4f);
            Object.DestroyImmediate(config);
        }
    }

    public class CountdownRuleTests
    {
        [Test]
        public void HumanCount_ToSeconds()
        {
            float Rule(int humans) => MatchRules.CountdownSeconds(humans, 12, 45f, 5f, 10f, 3f);
            Assert.AreEqual(45f, Rule(1));
            Assert.AreEqual(40f, Rule(2));
            Assert.AreEqual(15f, Rule(7));
            Assert.AreEqual(10f, Rule(8));
            Assert.AreEqual(10f, Rule(11), "floor");
            Assert.AreEqual(3f, Rule(12), "full lobby");
            Assert.AreEqual(3f, Rule(20));
            Assert.AreEqual(45f, Rule(0));
        }

        [Test]
        public void Placement_IsOneBehindThoseStillStanding()
        {
            Assert.AreEqual(12, MatchRules.Placement(11));
            Assert.AreEqual(2, MatchRules.Placement(1));
            Assert.AreEqual(1, MatchRules.Placement(0));
        }
    }
}
