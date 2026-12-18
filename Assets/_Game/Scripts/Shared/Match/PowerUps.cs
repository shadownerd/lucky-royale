using System.Collections.Generic;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>What a pad hands out. Stored as a byte on <see cref="PlayerAvatar.PowerUp"/> and inside a pad's code.</summary>
    public enum PowerUpKind : byte
    {
        None,
        /// <summary>Extra points that soak up damage until they are gone.</summary>
        Shield,
        /// <summary>The held weapon does not use up rounds.</summary>
        UnlimitedAmmo,
        /// <summary>Runs faster.</summary>
        Speed,
        /// <summary>Every hit this player lands does more damage.</summary>
        Damage,
        /// <summary>Back to full health at once. Not held: it is used up as it is collected.</summary>
        Heal,
    }

    /// <summary>One power-up pad as every peer sees it.</summary>
    public struct PowerUpPad
    {
        /// <summary>False = this slot has no pad (outside a match, or no room was found for it).</summary>
        public bool Active;
        /// <summary>Somebody collected it; it stays empty until the next roll.</summary>
        public bool Taken;
        public PowerUpKind Kind;
        public Vector3 Position;

        public bool Available => Active && !Taken && Kind != PowerUpKind.None;
    }

    /// <summary>
    /// The pure rules of the power-up pads: pads lie on the map, every dice roll deals each one
    /// a new power-up, the first player to walk over a pad takes it and keeps it until the next
    /// roll or until they take another (a shield also ends when it is shot away; the heal is used up on the spot). The numbers are in <see cref="MatchConfig"/>;
    /// the server side is Game.Server's PowerUpDirector.
    /// </summary>
    public static class PowerUps
    {
        /// <summary>Pad slots replicated by <see cref="MatchState"/>.</summary>
        public const int MaxPads = 5;

        public static readonly PowerUpKind[] Kinds =
        {
            PowerUpKind.Shield, PowerUpKind.UnlimitedAmmo, PowerUpKind.Speed, PowerUpKind.Damage, PowerUpKind.Heal,
        };

        public static string Name(PowerUpKind kind) => kind switch
        {
            PowerUpKind.Shield => "SHIELD",
            PowerUpKind.UnlimitedAmmo => "UNLIMITED AMMO",
            PowerUpKind.Speed => "SPEED",
            PowerUpKind.Damage => "DAMAGE",
            PowerUpKind.Heal => "HEAL",
            _ => "",
        };

        public static Color Color(PowerUpKind kind) => kind switch
        {
            PowerUpKind.Shield => new Color(0.30f, 0.70f, 1.00f),
            PowerUpKind.UnlimitedAmmo => new Color(1.00f, 0.82f, 0.20f),
            PowerUpKind.Speed => new Color(0.72f, 0.45f, 1.00f),
            PowerUpKind.Damage => new Color(1.00f, 0.30f, 0.25f),
            PowerUpKind.Heal => new Color(0.30f, 1.00f, 0.45f),
            _ => new Color(0.6f, 0.6f, 0.6f),
        };

        // ---- A pad as one uint (MatchState only replicates built-in types) -----------------------
        // bits 0–10 x, 11–21 z (0.1 m steps, ±102 m), 22–26 y (0.1 m steps from -1 m), 27–29 kind,
        // 30 taken, 31 active. 0 = no pad.

        private const float Step = 0.1f;
        private const float FlatOffset = 102.4f;
        private const float HeightOffset = 1f;

        public static uint Encode(PowerUpPad pad)
        {
            if (!pad.Active) return 0u;
            var x = (uint)Mathf.Clamp(Mathf.RoundToInt((pad.Position.x + FlatOffset) / Step), 0, 2047);
            var z = (uint)Mathf.Clamp(Mathf.RoundToInt((pad.Position.z + FlatOffset) / Step), 0, 2047);
            var y = (uint)Mathf.Clamp(Mathf.RoundToInt((pad.Position.y + HeightOffset) / Step), 0, 31);
            var kind = (uint)pad.Kind & 7u;
            return x | z << 11 | y << 22 | kind << 27 | (pad.Taken ? 1u << 30 : 0u) | 1u << 31;
        }

        public static PowerUpPad Decode(uint code)
        {
            if ((code & 1u << 31) == 0) return default;
            return new PowerUpPad
            {
                Active = true,
                Taken = (code & 1u << 30) != 0,
                Kind = (PowerUpKind)(code >> 27 & 7u),
                Position = new Vector3(
                    (code & 2047u) * Step - FlatOffset,
                    (code >> 22 & 31u) * Step - HeightOffset,
                    (code >> 11 & 2047u) * Step - FlatOffset),
            };
        }

        // ---- Rules -------------------------------------------------------------------------------

        /// <summary>
        /// What each pad gets on a roll: the kinds shuffled, so with up to five pads every
        /// power-up is in play exactly once and only where it lies is luck. More pads than kinds
        /// start a second shuffled round.
        /// </summary>
        public static List<PowerUpKind> Deal(int pads, System.Random rng)
        {
            var dealt = new List<PowerUpKind>(Mathf.Max(0, pads));
            var round = new List<PowerUpKind>();
            while (dealt.Count < pads)
            {
                if (round.Count == 0)
                {
                    round.AddRange(Kinds);
                    for (var i = round.Count - 1; i > 0; i--)
                    {
                        var j = rng.Next(i + 1);
                        (round[i], round[j]) = (round[j], round[i]);
                    }
                }
                dealt.Add(round[round.Count - 1]);
                round.RemoveAt(round.Count - 1);
            }
            return dealt;
        }

        /// <summary>A hit lands on a shield first: returns the damage that gets through and lowers <paramref name="shield"/>.</summary>
        public static int Absorb(ref int shield, int damage)
        {
            if (damage <= 0) return 0;
            if (shield <= 0) return damage;
            var soaked = damage < shield ? damage : shield;
            shield -= soaked;
            return damage - soaked;
        }

        /// <summary>Damage dealt by a player holding the damage power-up (never less than the plain hit).</summary>
        public static int Boosted(int damage, float multiplier)
        {
            if (damage <= 0 || multiplier <= 1f) return damage;
            return Mathf.RoundToInt(damage * multiplier);
        }

        /// <summary>
        /// May a player holding <paramref name="held"/> at this health take a pad of <paramref name="kind"/>?
        /// One power-up at a time, and a new one replaces the one held (Sahan, 2026-11-13); the
        /// kind already held is left alone. The heal is not held, so anybody who is hurt may
        /// take it, and somebody at full health leaves it for whoever needs it.
        /// </summary>
        public static bool CanCollect(PowerUpKind kind, PowerUpKind held, int health, int maxHealth) => kind switch
        {
            PowerUpKind.None => false,
            PowerUpKind.Heal => health < maxHealth,
            _ => kind != held,
        };

        /// <summary>Close enough to a pad to collect it: flat distance, and on the same level.</summary>
        public static bool IsOn(Vector3 player, Vector3 pad, float radius)
        {
            var dx = player.x - pad.x;
            var dz = player.z - pad.z;
            return dx * dx + dz * dz <= radius * radius && Mathf.Abs(player.y - pad.y) <= 2.5f;
        }
    }
}
