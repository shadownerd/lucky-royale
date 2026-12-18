using Game.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public class MatchRulesTests
    {
        [Test]
        public void Bots_FillToMax()
        {
            Assert.AreEqual(11, MatchRules.BotsNeeded(1, 12));
            Assert.AreEqual(0, MatchRules.BotsNeeded(12, 12));
            Assert.AreEqual(0, MatchRules.BotsNeeded(14, 12), "never negative");
        }

        [Test]
        public void Decided_AtOneOrNoneAlive()
        {
            Assert.IsTrue(MatchRules.IsDecided(1));
            Assert.IsTrue(MatchRules.IsDecided(0));
            Assert.IsFalse(MatchRules.IsDecided(2));
        }

        [Test]
        public void RingPoints_EvenlySpacedInsideArena()
        {
            var points = MatchRules.RingPoints(12, MatchRules.SpawnRingRadius, 17f);
            Assert.AreEqual(12, points.Count);
            for (var i = 0; i < points.Count; i++)
            {
                Assert.AreEqual(MatchRules.SpawnRingRadius, points[i].magnitude, 1e-3f);
                Assert.IsTrue(PlayArea.IsInArena(points[i]));
                var next = points[(i + 1) % points.Count];
                Assert.AreEqual(Vector3.Distance(points[0], points[1]), Vector3.Distance(points[i], next), 1e-3f);
            }
            Assert.AreEqual(0, MatchRules.RingPoints(0, 5f).Count);
        }

        [Test]
        public void ArenaPoints_RespectMargin()
        {
            var rng = new System.Random(7);
            for (var i = 0; i < 500; i++)
            {
                var p = PlayArea.RandomArenaPoint(rng, 3f);
                Assert.LessOrEqual(Mathf.Abs(p.x), PlayArea.ArenaHalfExtent - 3f);
                Assert.LessOrEqual(Mathf.Abs(p.z), PlayArea.ArenaHalfExtent - 3f);
                Assert.IsFalse(PlayArea.IsInPen(p));
            }
        }

        [Test]
        public void EdgePoints_LieOnTheSquare_EvenlySpacedRoundIt()
        {
            const float half = 54f;
            foreach (var count in new[] { 1, 2, 5, 12 })
            {
                var points = MatchRules.EdgePoints(count, half, 0.37f);
                Assert.AreEqual(count, points.Count);
                foreach (var p in points)
                {
                    Assert.AreEqual(0f, p.y);
                    Assert.AreEqual(half, Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.z)), 1e-3f, "on the edge of the square");
                }
            }

            // Twelve on a 108 m square: 36 m apart along the edge, so never closer than a corner cut of that.
            var twelve = MatchRules.EdgePoints(12, half, 0.37f);
            for (var i = 0; i < twelve.Count; i++)
                for (var j = i + 1; j < twelve.Count; j++)
                    Assert.Greater(Vector3.Distance(twelve[i], twelve[j]), 36f / Mathf.Sqrt(2f) - 0.01f);
            Assert.AreEqual(0, MatchRules.EdgePoints(0, half).Count);
        }

        [Test]
        public void StartPoints_ArePulledInsideTheFirstCircle()
        {
            var centre = new Vector3(20f, 0f, 0f);
            var inside = new Vector3(-30f, 0f, 10f);
            Assert.AreEqual(inside, MatchRules.InsideCircle(inside, centre, 85f, 6f));

            var corner = new Vector3(-54f, 0f, -54f);
            var pulled = MatchRules.InsideCircle(corner, centre, 85f, 6f);
            Assert.AreEqual(79f, Vector3.Distance(pulled, centre), 1e-3f);
            Assert.Less(Vector3.Angle(corner - centre, pulled - centre), 0.01f, "pulled straight toward the centre");
        }
    }
}
