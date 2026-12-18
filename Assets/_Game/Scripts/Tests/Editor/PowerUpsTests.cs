using System.Linq;
using Game.Shared;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests
{
    public class PowerUpsTests
    {
        [Test]
        public void Pad_SurvivesTheWire_ToWithinFiveCentimetres()
        {
            var rng = new System.Random(7);
            for (var n = 0; n < 500; n++)
            {
                var pad = new PowerUpPad
                {
                    Active = true,
                    Taken = rng.Next(2) == 0,
                    Kind = PowerUps.Kinds[rng.Next(PowerUps.Kinds.Length)],
                    Position = new Vector3(
                        (float)(rng.NextDouble() * 2 - 1) * PlayArea.ArenaHalfExtent,
                        (float)(rng.NextDouble() * (PlayArea.MaxGroundY - PlayArea.MinGroundY)) + PlayArea.MinGroundY,
                        (float)(rng.NextDouble() * 2 - 1) * PlayArea.ArenaHalfExtent),
                };
                var back = PowerUps.Decode(PowerUps.Encode(pad));
                Assert.IsTrue(back.Active);
                Assert.AreEqual(pad.Taken, back.Taken);
                Assert.AreEqual(pad.Kind, back.Kind);
                Assert.AreEqual(pad.Position.x, back.Position.x, 0.051f);
                Assert.AreEqual(pad.Position.y, back.Position.y, 0.051f);
                Assert.AreEqual(pad.Position.z, back.Position.z, 0.051f);
            }
        }

        [Test]
        public void NoPad_IsZero_AndZeroIsNoPad()
        {
            Assert.AreEqual(0u, PowerUps.Encode(default));
            Assert.AreEqual(0u, PowerUps.Encode(new PowerUpPad { Active = false, Kind = PowerUpKind.Speed, Position = Vector3.one }));
            var pad = PowerUps.Decode(0u);
            Assert.IsFalse(pad.Active);
            Assert.IsFalse(pad.Available);
        }

        [Test]
        public void APadAtTheOrigin_IsNotMistakenForNoPad()
        {
            var code = PowerUps.Encode(new PowerUpPad { Active = true, Kind = PowerUpKind.Shield });
            Assert.AreNotEqual(0u, code);
            Assert.IsTrue(PowerUps.Decode(code).Available);
        }

        [Test]
        public void TakenPad_IsNotAvailable()
        {
            Assert.IsTrue(new PowerUpPad { Active = true, Kind = PowerUpKind.Heal }.Available);
            Assert.IsFalse(new PowerUpPad { Active = true, Kind = PowerUpKind.Heal, Taken = true }.Available);
            Assert.IsFalse(new PowerUpPad { Active = true, Kind = PowerUpKind.None }.Available);
        }

        [Test]
        public void Deal_FivePads_GetEachPowerUpOnce()
        {
            for (var seed = 0; seed < 50; seed++)
            {
                var dealt = PowerUps.Deal(PowerUps.MaxPads, new System.Random(seed));
                Assert.AreEqual(PowerUps.MaxPads, dealt.Count);
                CollectionAssert.AreEquivalent(PowerUps.Kinds, dealt);
            }
        }

        [Test]
        public void Deal_FewerPads_NoRepeats_AndEveryKindTurnsUpOverTime()
        {
            var seen = new System.Collections.Generic.HashSet<PowerUpKind>();
            for (var seed = 0; seed < 200; seed++)
            {
                var dealt = PowerUps.Deal(3, new System.Random(seed));
                Assert.AreEqual(3, dealt.Count);
                Assert.AreEqual(3, dealt.Distinct().Count());
                Assert.IsFalse(dealt.Contains(PowerUpKind.None));
                foreach (var kind in dealt) seen.Add(kind);
            }
            Assert.AreEqual(PowerUps.Kinds.Length, seen.Count);
            Assert.AreEqual(0, PowerUps.Deal(0, new System.Random(1)).Count);
        }

        [Test]
        public void Shield_SoaksDamage_ThenBreaks_AndTheRestGetsThrough()
        {
            var shield = 50;
            Assert.AreEqual(0, PowerUps.Absorb(ref shield, 20));
            Assert.AreEqual(30, shield);
            Assert.AreEqual(10, PowerUps.Absorb(ref shield, 40));
            Assert.AreEqual(0, shield);
            Assert.AreEqual(25, PowerUps.Absorb(ref shield, 25));
            Assert.AreEqual(0, shield);
        }

        [Test]
        public void Shield_IgnoresZeroAndNegativeDamage()
        {
            var shield = 50;
            Assert.AreEqual(0, PowerUps.Absorb(ref shield, 0));
            Assert.AreEqual(0, PowerUps.Absorb(ref shield, -5));
            Assert.AreEqual(50, shield);
        }

        [Test]
        public void DamageBoost_ScalesUp_NeverDown()
        {
            Assert.AreEqual(60, PowerUps.Boosted(40, 1.5f));
            Assert.AreEqual(40, PowerUps.Boosted(40, 1f));
            Assert.AreEqual(40, PowerUps.Boosted(40, 0.5f));
            Assert.AreEqual(0, PowerUps.Boosted(0, 1.5f));
        }

        [Test]
        public void OnePowerUpAtATime_ButTheHealIsForAnyoneWhoIsHurt()
        {
            Assert.IsTrue(PowerUps.CanCollect(PowerUpKind.Speed, PowerUpKind.None, 100, 100));
            // Another kind replaces the one held; the same kind is left on its pad.
            Assert.IsTrue(PowerUps.CanCollect(PowerUpKind.Speed, PowerUpKind.Shield, 40, 100));
            Assert.IsFalse(PowerUps.CanCollect(PowerUpKind.Speed, PowerUpKind.Speed, 40, 100));
            Assert.IsTrue(PowerUps.CanCollect(PowerUpKind.Heal, PowerUpKind.Shield, 40, 100));
            Assert.IsTrue(PowerUps.CanCollect(PowerUpKind.Heal, PowerUpKind.None, 99, 100));
            Assert.IsFalse(PowerUps.CanCollect(PowerUpKind.Heal, PowerUpKind.None, 100, 100));
            Assert.IsFalse(PowerUps.CanCollect(PowerUpKind.None, PowerUpKind.None, 10, 100));
        }

        [Test]
        public void IsOn_IsAFlatCircle_OnTheSameLevel()
        {
            var pad = new Vector3(10f, 0f, -4f);
            Assert.IsTrue(PowerUps.IsOn(new Vector3(11f, 0.1f, -4f), pad, 1.3f));
            Assert.IsFalse(PowerUps.IsOn(new Vector3(11.5f, 0f, -4f), pad, 1.3f));
            Assert.IsFalse(PowerUps.IsOn(new Vector3(10f, 4f, -4f), pad, 1.3f));
        }

        [Test]
        public void EveryKind_HasANameAndItsOwnColour()
        {
            foreach (var kind in PowerUps.Kinds) Assert.IsNotEmpty(PowerUps.Name(kind));
            Assert.AreEqual(PowerUps.Kinds.Length, PowerUps.Kinds.Select(PowerUps.Color).Distinct().Count());
            Assert.IsEmpty(PowerUps.Name(PowerUpKind.None));
        }
    }
}
