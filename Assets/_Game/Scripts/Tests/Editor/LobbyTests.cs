using System.Collections.Generic;
using Game.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public class LobbyTests
    {
        [Test]
        public void Arrivals_AreSorted_AndInsideTheWindow()
        {
            var arrivals = MatchRules.LobbyArrivals(11, new System.Random(3));
            Assert.AreEqual(11, arrivals.Count);
            for (var i = 0; i < arrivals.Count; i++)
            {
                Assert.That(arrivals[i], Is.InRange(MatchRules.LobbyFirstBotAt, MatchRules.LobbyFullAt));
                if (i > 0) Assert.That(arrivals[i], Is.GreaterThanOrEqualTo(arrivals[i - 1]));
            }
        }

        [Test]
        public void BotsWanted_GrowsWithTheCountdown_AndFillsTheLobby()
        {
            var arrivals = MatchRules.LobbyArrivals(11, new System.Random(5));
            Assert.AreEqual(0, MatchRules.LobbyBotsWanted(0f, arrivals, 1, 12), "alone at first");
            var last = 0;
            for (var p = 0f; p <= 1f; p += 0.05f)
            {
                var wanted = MatchRules.LobbyBotsWanted(p, arrivals, 1, 12);
                Assert.That(wanted, Is.GreaterThanOrEqualTo(last));
                last = wanted;
            }
            Assert.AreEqual(11, MatchRules.LobbyBotsWanted(MatchRules.LobbyFullAt, arrivals, 1, 12), "full before the countdown ends");
        }

        [Test]
        public void BotsWanted_AHumanTakesABotsSlot()
        {
            var arrivals = MatchRules.LobbyArrivals(11, new System.Random(5));
            Assert.AreEqual(11, MatchRules.LobbyBotsWanted(1f, arrivals, 1, 12));
            Assert.AreEqual(10, MatchRules.LobbyBotsWanted(1f, arrivals, 2, 12));
            Assert.AreEqual(0, MatchRules.LobbyBotsWanted(1f, arrivals, 12, 12));
            Assert.AreEqual(0, MatchRules.LobbyBotsWanted(1f, arrivals, 15, 12), "never negative");
        }

        [Test]
        public void Names_AreUnusedWhileAnyAreFree()
        {
            var rng = new System.Random(11);
            var used = new HashSet<int>();
            for (var i = 0; i < PlayerNames.Count; i++)
            {
                var pick = PlayerNames.PickUnused(used, rng);
                Assert.IsNotNull(PlayerNames.Get(pick));
                Assert.IsTrue(used.Add(pick), $"'{PlayerNames.Get(pick)}' dealt twice");
            }
            // All taken: still a name, now a repeat.
            Assert.IsNotNull(PlayerNames.Get(PlayerNames.PickUnused(used, rng)));
            Assert.IsNull(PlayerNames.Get(PlayerNames.None));
        }

        [Test]
        public void Names_AreAllDifferent()
        {
            var seen = new HashSet<string>();
            for (var i = 1; i <= PlayerNames.Count; i++) Assert.IsTrue(seen.Add(PlayerNames.Get(i)), PlayerNames.Get(i));
        }

        [Test]
        public void Tags_ThoseBehindGoOnTopOfThoseInFront()
        {
            var size = new Vector2(160f, 50f);
            var tags = new List<LobbyLayout.TagBox>
            {
                new() { Anchor = new Vector2(0f, 100f), Size = size, Distance = 6f },      // front
                new() { Anchor = new Vector2(40f, 60f), Size = size, Distance = 10f },     // behind, same column, lower on screen
                new() { Anchor = new Vector2(500f, 60f), Size = size, Distance = 10f },    // behind, clear of everyone
            };
            var positions = new Vector2[tags.Count];
            LobbyLayout.ResolveTags(tags, positions);

            Assert.AreEqual(tags[0].Anchor, positions[0], "the nearest stays over its head");
            Assert.AreEqual(100f + size.y + LobbyLayout.TagGap, positions[1].y, 0.01f, "stacked on the one in front");
            Assert.AreEqual(40f, positions[1].x, 0.01f, "only ever moves up");
            Assert.AreEqual(tags[2].Anchor, positions[2], "nothing in the way");
        }
    }
}
