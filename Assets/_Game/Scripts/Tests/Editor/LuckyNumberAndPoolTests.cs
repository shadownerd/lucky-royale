using System.Collections.Generic;
using System.Linq;
using Game.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public class LuckyNumberRulesTests
    {
        [Test]
        public void AssignLeftovers_TwelvePlayers_TwoOnEveryFace()
        {
            var numbers = new List<int> { 3, 3, 5, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
            LuckyNumberRules.AssignLeftovers(numbers, new System.Random(7));
            var counts = LuckyNumberRules.Count(numbers);
            Assert.AreEqual(0, counts[0]);
            for (var face = 1; face <= 6; face++) Assert.AreEqual(2, counts[face], $"face {face}");
            Assert.AreEqual(3, numbers[0]);
            Assert.AreEqual(5, numbers[2]);
        }

        [Test]
        public void AssignLeftovers_SixPlayers_EveryFaceOccupied()
        {
            var numbers = new List<int> { 0, 0, 0, 0, 0, 0 };
            LuckyNumberRules.AssignLeftovers(numbers, new System.Random(1));
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3, 4, 5, 6 }, numbers);
        }

        [Test]
        public void AssignLeftovers_MoreThanTwelve_NobodyLeftWithout()
        {
            var numbers = Enumerable.Repeat(0, 15).ToList();
            LuckyNumberRules.AssignLeftovers(numbers, new System.Random(3));
            Assert.IsTrue(numbers.All(TierRule.IsFace));
        }
    }

    public class TierPoolTests
    {
        private static WeaponDefinition Weapon(string name)
        {
            var w = ScriptableObject.CreateInstance<WeaponDefinition>();
            w.name = name;
            return w;
        }

        [Test]
        public void Draw_OnlyReturnsItsOwnEntries_AndSkipsEmptyOnes()
        {
            var a = Weapon("A");
            var b = Weapon("B");
            var pool = new TierPool();
            pool.Entries.Add(new PoolEntry { Weapon = a, Ammo = 3 });
            pool.Entries.Add(new PoolEntry { Weapon = null, Ammo = 9 });
            pool.Entries.Add(new PoolEntry { Weapon = b, Ammo = 5, Weight = 0f });

            var rng = new System.Random(11);
            for (var i = 0; i < 200; i++) Assert.AreSame(a, pool.Draw(rng).Weapon);

            Object.DestroyImmediate(a);
            Object.DestroyImmediate(b);
        }

        [Test]
        public void Draw_RespectsWeights()
        {
            var a = Weapon("A");
            var b = Weapon("B");
            var pool = new TierPool();
            pool.Entries.Add(new PoolEntry { Weapon = a, Weight = 3f });
            pool.Entries.Add(new PoolEntry { Weapon = b, Weight = 1f });

            var rng = new System.Random(5);
            var countA = 0;
            const int n = 4000;
            for (var i = 0; i < n; i++)
                if (pool.Draw(rng).Weapon == a) countA++;
            Assert.That(countA / (float)n, Is.InRange(0.70f, 0.80f));

            Object.DestroyImmediate(a);
            Object.DestroyImmediate(b);
        }

        [Test]
        public void Draw_EmptyPool_ReturnsNull()
        {
            Assert.IsNull(new TierPool().Draw(new System.Random(1)));
        }
    }

    public class SpreadTests
    {
        [Test]
        public void NoSpread_IsTheFlatAim()
        {
            var d = ProjectileMath.SpreadDirection(new Vector3(0f, 3f, 2f), 0f, 17, 0);
            Assert.That(Vector3.Distance(d, Vector3.forward), Is.LessThan(1e-5f));
        }

        [Test]
        public void Spread_IsDeterministic_Flat_UnitLength_AndInsideTheFan()
        {
            for (ushort shot = 0; shot < 200; shot += 7)
            for (var pellet = 0; pellet < 8; pellet++)
            {
                var a = ProjectileMath.SpreadDirection(Vector3.right, 20f, shot, pellet);
                var b = ProjectileMath.SpreadDirection(Vector3.right, 20f, shot, pellet);
                Assert.AreEqual(a, b);
                Assert.AreEqual(0f, a.y, 1e-6f);
                Assert.AreEqual(1f, a.magnitude, 1e-4f);
                Assert.That(Vector3.Angle(Vector3.right, a), Is.LessThanOrEqualTo(10.01f));
            }
        }

        [Test]
        public void Pellets_OfOneShot_FanOut()
        {
            var directions = new HashSet<Vector3>();
            for (var pellet = 0; pellet < 8; pellet++)
                directions.Add(ProjectileMath.SpreadDirection(Vector3.forward, 20f, 40, pellet));
            Assert.That(directions.Count, Is.GreaterThanOrEqualTo(6));
        }
    }
}
