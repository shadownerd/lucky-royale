using System.Collections.Generic;
using Game.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public class LootTests
    {
        private static Vector3 RandomPoint(System.Random rng) => new(
            (float)(rng.NextDouble() * 2 - 1) * PlayArea.ArenaHalfExtent,
            (float)(rng.NextDouble() * (PlayArea.MaxGroundY - PlayArea.MinGroundY)) + PlayArea.MinGroundY,
            (float)(rng.NextDouble() * 2 - 1) * PlayArea.ArenaHalfExtent);

        [Test]
        public void Chest_SurvivesTheWire_ToWithinFiveCentimetres()
        {
            var rng = new System.Random(11);
            for (var n = 0; n < 500; n++)
            {
                var chest = new Chest { Active = true, Opened = rng.Next(2) == 0, Position = RandomPoint(rng) };
                var back = Loot.DecodeChest(Loot.Encode(chest));
                Assert.IsTrue(back.Active);
                Assert.AreEqual(chest.Opened, back.Opened);
                Assert.AreEqual(chest.Closed, back.Closed);
                Assert.AreEqual(chest.Position.x, back.Position.x, 0.051f);
                Assert.AreEqual(chest.Position.y, back.Position.y, 0.051f);
                Assert.AreEqual(chest.Position.z, back.Position.z, 0.051f);
            }
        }

        [Test]
        public void Pile_SurvivesTheWire_WithItsAmount()
        {
            var rng = new System.Random(12);
            for (var n = 0; n < 500; n++)
            {
                var pile = new CashPile { Active = true, Amount = 1 + rng.Next(n % 2 == 0 ? 2000 : int.MaxValue - 1), Position = RandomPoint(rng) };
                var back = Loot.DecodePile(Loot.Encode(pile));
                Assert.IsTrue(back.Active);
                Assert.AreEqual(pile.Amount, back.Amount);
                Assert.AreEqual(pile.Position.x, back.Position.x, 0.051f);
                Assert.AreEqual(pile.Position.y, back.Position.y, 0.051f);
                Assert.AreEqual(pile.Position.z, back.Position.z, 0.051f);
            }
        }

        [Test]
        public void Nothing_IsZero_AndZeroIsNothing()
        {
            Assert.AreEqual(0u, Loot.Encode(default(Chest)));
            Assert.AreEqual(0ul, Loot.Encode(default(CashPile)));
            Assert.AreEqual(0ul, Loot.Encode(new CashPile { Active = true, Amount = 0 }), "an empty pile is no pile");
            Assert.IsFalse(Loot.DecodeChest(0u).Active);
            Assert.IsFalse(Loot.DecodePile(0ul).Active);
            Assert.AreNotEqual(0u, Loot.Encode(new Chest { Active = true }), "a chest at the origin is still a chest");
        }

        [Test]
        public void DeathSplit_KeepsFortyPercent_AndLosesNothing()
        {
            Loot.SplitOnDeath(1000, 0.4f, out var kept, out var dropped);
            Assert.AreEqual(400, kept);
            Assert.AreEqual(600, dropped);

            for (var carried = 0; carried < 400; carried++)
            {
                Loot.SplitOnDeath(carried, 0.4f, out kept, out dropped);
                Assert.AreEqual(carried, kept + dropped);
                Assert.GreaterOrEqual(kept, 0);
                Assert.GreaterOrEqual(dropped, 0);
            }

            Loot.SplitOnDeath(-50, 0.4f, out kept, out dropped);
            Assert.AreEqual(0, kept + dropped);
        }

        [Test]
        public void ChestValue_GrowsWithTheCircle_AndTriplesOnTheJackpot()
        {
            Assert.AreEqual(100, Loot.ChestValue(100, 0, 0.5f, false, 3f));
            Assert.AreEqual(150, Loot.ChestValue(100, 1, 0.5f, false, 3f));
            Assert.AreEqual(350, Loot.ChestValue(100, 5, 0.5f, false, 3f));
            Assert.AreEqual(300, Loot.ChestValue(100, 0, 0.5f, true, 3f));
            Assert.AreEqual(1050, Loot.ChestValue(100, 5, 0.5f, true, 3f));
            Assert.AreEqual(0, Loot.ChestValue(0, 5, 0.5f, true, 3f));
        }

        [Test]
        public void Jackpot_OnlyWhenTheDieShowsYourNumber()
        {
            Assert.IsTrue(Loot.IsJackpot(4, 4));
            Assert.IsFalse(Loot.IsJackpot(4, 5));
            Assert.IsFalse(Loot.IsJackpot(0, 0), "no roll yet, no number picked");
        }

        [Test]
        public void Draw_StaysBetweenTheTwo_BothIncluded()
        {
            var rng = new System.Random(3);
            var seen = new HashSet<int>();
            for (var n = 0; n < 2000; n++) seen.Add(Loot.Draw(50, 53, rng));
            CollectionAssert.AreEquivalent(new[] { 50, 51, 52, 53 }, seen);
            Assert.AreEqual(7, Loot.Draw(7, 7, rng));
        }

        [Test]
        public void CircleStage_CountsTheShrinksThatHaveStarted()
        {
            var phases = new List<CirclePhase> { new(20f, 30f, 46f), new(15f, 28f, 27f) };
            Assert.AreEqual(0, CircleSchedule.Stage(phases, 0f));
            Assert.AreEqual(0, CircleSchedule.Stage(phases, 19.9f));
            Assert.AreEqual(1, CircleSchedule.Stage(phases, 20f));
            Assert.AreEqual(1, CircleSchedule.Stage(phases, 64.9f));
            Assert.AreEqual(2, CircleSchedule.Stage(phases, 65f));
            Assert.AreEqual(2, CircleSchedule.Stage(phases, 1000f));
            Assert.AreEqual(0, CircleSchedule.Stage(null, 50f));
        }

        [Test]
        public void Opening_TakesItsTime_AndOnlyWhileStandingStill()
        {
            Assert.AreEqual(0f, Loot.OpenProgress(10.0, 10.0, 2.5f));
            Assert.AreEqual(0.5f, Loot.OpenProgress(10.0, 11.25, 2.5f), 0.001f);
            Assert.AreEqual(1f, Loot.OpenProgress(10.0, 12.5, 2.5f));
            Assert.AreEqual(1f, Loot.OpenProgress(10.0, 99.0, 2.5f));
            Assert.AreEqual(1f, Loot.OpenProgress(10.0, 10.0, 0f), "no wait configured: open at once");

            var start = new Vector3(5f, 0f, 5f);
            Assert.IsTrue(Loot.StayedPut(start, start));
            Assert.IsTrue(Loot.StayedPut(start, start + new Vector3(0.3f, 1f, 0.3f)), "lag and a step in height do not count");
            Assert.IsFalse(Loot.StayedPut(start, start + new Vector3(1f, 0f, 0f)));
        }

        [Test]
        public void NearestClosed_SkipsOpenedChests_AndThoseOutOfReach()
        {
            var chests = new[]
            {
                new Chest { Active = true, Opened = true, Position = new Vector3(0.5f, 0f, 0f) },
                new Chest { Active = true, Position = new Vector3(1.5f, 0f, 0f) },
                new Chest { Active = true, Position = new Vector3(1f, 0f, 0f) },
                new Chest { Active = true, Position = new Vector3(30f, 0f, 0f) },
                default,
            };
            Assert.AreEqual(2, Loot.NearestClosed(chests, Vector3.zero, 2.2f));
            Assert.AreEqual(-1, Loot.NearestClosed(chests, new Vector3(0f, 0f, 10f), 2.2f));
            Assert.AreEqual(3, Loot.NearestClosed(chests, new Vector3(29f, 0f, 0f), 2.2f));
        }
    }
}
