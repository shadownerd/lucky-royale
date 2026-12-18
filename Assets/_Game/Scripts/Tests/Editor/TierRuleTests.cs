using System.Collections.Generic;
using System.Linq;
using Game.Shared;
using NUnit.Framework;

namespace Game.Tests
{
    public class TierRuleTests
    {
        [Test]
        public void ThreeTier_AllThirtySixCombinations()
        {
            for (var lucky = 1; lucky <= 6; lucky++)
            for (var roll = 1; roll <= 6; roll++)
            {
                var gap = ((roll - lucky) % 6 + 6) % 6;
                var expected = gap == 0 ? WeaponTier.Jackpot : gap == 1 || gap == 5 ? WeaponTier.NearMiss : WeaponTier.Miss;
                Assert.AreEqual(expected, TierRule.Evaluate(TierRuleKind.ThreeTier, lucky, roll), $"lucky {lucky} roll {roll}");
            }
        }

        [Test]
        public void ThreeTier_NeighboursWrapAroundTheDie()
        {
            Assert.AreEqual(WeaponTier.NearMiss, TierRule.Evaluate(TierRuleKind.ThreeTier, 6, 1));
            Assert.AreEqual(WeaponTier.NearMiss, TierRule.Evaluate(TierRuleKind.ThreeTier, 1, 6));
            Assert.AreEqual(WeaponTier.Miss, TierRule.Evaluate(TierRuleKind.ThreeTier, 1, 3));
        }

        [Test]
        public void ThreeTier_OddsAreOneTwoThreeInSix()
        {
            for (var lucky = 1; lucky <= 6; lucky++)
            {
                var tiers = Enumerable.Range(1, 6).Select(r => TierRule.Evaluate(TierRuleKind.ThreeTier, lucky, r)).ToList();
                Assert.AreEqual(1, tiers.Count(t => t == WeaponTier.Jackpot));
                Assert.AreEqual(2, tiers.Count(t => t == WeaponTier.NearMiss));
                Assert.AreEqual(3, tiers.Count(t => t == WeaponTier.Miss));
            }
        }

        [Test]
        public void TwoTier_AllThirtySixCombinations()
        {
            for (var lucky = 1; lucky <= 6; lucky++)
            for (var roll = 1; roll <= 6; roll++)
            {
                Assert.AreEqual(roll == lucky ? 1 : 0, TierRule.Rank(TierRuleKind.TwoTier, lucky, roll));
                Assert.AreEqual(roll == lucky ? WeaponTier.Jackpot : WeaponTier.Miss, TierRule.Evaluate(TierRuleKind.TwoTier, lucky, roll));
            }
        }

        [Test]
        public void SixTier_LuckySix_RanksOneToSixWorstToBest()
        {
            for (var roll = 1; roll <= 6; roll++)
                Assert.AreEqual(roll - 1, TierRule.Rank(TierRuleKind.SixTier, 6, roll));
        }

        [Test]
        public void SixTier_EveryLuckyNumberSeesEachRankOnce_OwnNumberBest_NextWorst()
        {
            for (var lucky = 1; lucky <= 6; lucky++)
            {
                var ranks = new HashSet<int>();
                for (var roll = 1; roll <= 6; roll++) ranks.Add(TierRule.Rank(TierRuleKind.SixTier, lucky, roll));
                Assert.AreEqual(6, ranks.Count);
                Assert.AreEqual(5, TierRule.Rank(TierRuleKind.SixTier, lucky, lucky));
                Assert.AreEqual(0, TierRule.Rank(TierRuleKind.SixTier, lucky, lucky % 6 + 1));
            }
        }

        [Test]
        public void Ranks_StayInsideRankCount_AndPoolsNeverGoDownAsRankGoesUp()
        {
            foreach (var kind in new[] { TierRuleKind.ThreeTier, TierRuleKind.TwoTier, TierRuleKind.SixTier })
            {
                var count = TierRule.RankCount(kind);
                for (var lucky = 1; lucky <= 6; lucky++)
                for (var roll = 1; roll <= 6; roll++)
                    Assert.That(TierRule.Rank(kind, lucky, roll), Is.InRange(0, count - 1));

                for (var rank = 1; rank < count; rank++)
                    Assert.That(TierRule.Pool(kind, rank), Is.GreaterThanOrEqualTo(TierRule.Pool(kind, rank - 1)));
                Assert.AreEqual(WeaponTier.Jackpot, TierRule.Pool(kind, count - 1));
                Assert.AreEqual(WeaponTier.Miss, TierRule.Pool(kind, 0));
            }
        }

        [Test]
        public void InvalidNumbers_RankWorst()
        {
            Assert.AreEqual(0, TierRule.Rank(TierRuleKind.ThreeTier, 0, 3));
            Assert.AreEqual(0, TierRule.Rank(TierRuleKind.SixTier, 3, 7));
            Assert.AreEqual(WeaponTier.Miss, TierRule.Evaluate(TierRuleKind.TwoTier, 0, 0));
        }
    }
}
