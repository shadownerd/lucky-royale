using System.Collections.Generic;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>One chest as every peer sees it.</summary>
    public struct Chest
    {
        /// <summary>False = this slot has no chest (outside a match, or no room was found for it).</summary>
        public bool Active;
        /// <summary>Somebody opened it; it stays open and empty for the rest of the match.</summary>
        public bool Opened;
        public Vector3 Position;

        public bool Closed => Active && !Opened;
    }

    /// <summary>Cash lying on the ground where somebody died.</summary>
    public struct CashPile
    {
        public bool Active;
        public int Amount;
        public Vector3 Position;
    }

    /// <summary>Where a player's cash came from, for what the client shows. Sent as a byte.</summary>
    public enum CashSource : byte
    {
        Chest,
        /// <summary>A chest opened while the die showed the opener's lucky number.</summary>
        JackpotChest,
        /// <summary>Picked up from the ground.</summary>
        Pile,
        /// <summary>Negative amount: what fell on the ground when this player died.</summary>
        Dropped,
    }

    /// <summary>
    /// The pure rules of chests and cash (GAME_DESIGN.md §4.6): chests lie on the map from the
    /// start, the first player to open one gets a random amount that grows as the circle closes
    /// and triples on the opener's lucky number; a player who dies banks a share of what they
    /// carry and drops the rest as a pile anyone can pick up; the winner banks everything.
    /// The numbers are in <see cref="MatchConfig"/>; the server side is Game.Server's LootDirector.
    /// </summary>
    public static class Loot
    {
        /// <summary>Chest slots replicated by <see cref="MatchState"/>.</summary>
        public const int MaxChests = 10;
        /// <summary>Pile slots replicated by <see cref="MatchState"/>. When all are in use a new drop joins the nearest pile.</summary>
        public const int MaxPiles = 8;

        // ---- Over the wire (MatchState only replicates built-in types) ----------------------------
        // Position: bits 0–10 x, 11–21 z (0.1 m steps, ±102 m), 22–26 y (0.1 m steps from -1 m).
        // A chest is a uint: position, bit 30 opened, bit 31 active. 0 = no chest.
        // A pile is a ulong: position, bits 27–57 the amount, bit 63 active. 0 = no pile.

        private const float Step = 0.1f;
        private const float FlatOffset = 102.4f;
        private const float HeightOffset = 1f;
        private const uint PositionMask = (1u << 27) - 1u;

        private static uint EncodePosition(Vector3 position)
        {
            var x = (uint)Mathf.Clamp(Mathf.RoundToInt((position.x + FlatOffset) / Step), 0, 2047);
            var z = (uint)Mathf.Clamp(Mathf.RoundToInt((position.z + FlatOffset) / Step), 0, 2047);
            var y = (uint)Mathf.Clamp(Mathf.RoundToInt((position.y + HeightOffset) / Step), 0, 31);
            return x | z << 11 | y << 22;
        }

        private static Vector3 DecodePosition(uint code) => new(
            (code & 2047u) * Step - FlatOffset,
            (code >> 22 & 31u) * Step - HeightOffset,
            (code >> 11 & 2047u) * Step - FlatOffset);

        public static uint Encode(Chest chest)
        {
            if (!chest.Active) return 0u;
            return EncodePosition(chest.Position) | (chest.Opened ? 1u << 30 : 0u) | 1u << 31;
        }

        public static Chest DecodeChest(uint code)
        {
            if ((code & 1u << 31) == 0) return default;
            return new Chest { Active = true, Opened = (code & 1u << 30) != 0, Position = DecodePosition(code & PositionMask) };
        }

        public static ulong Encode(CashPile pile)
        {
            if (!pile.Active || pile.Amount <= 0) return 0ul;
            return EncodePosition(pile.Position) | (ulong)(uint)pile.Amount << 27 | 1ul << 63;
        }

        public static CashPile DecodePile(ulong code)
        {
            if ((code & 1ul << 63) == 0) return default;
            return new CashPile
            {
                Active = true,
                Amount = (int)(code >> 27 & 0x7FFFFFFFul),
                Position = DecodePosition((uint)(code & PositionMask)),
            };
        }

        // ---- Rules -------------------------------------------------------------------------------

        /// <summary>The die shows this player's lucky number right now.</summary>
        public static bool IsJackpot(int luckyNumber, int roll) => TierRule.IsFace(roll) && luckyNumber == roll;

        /// <summary>
        /// What a chest pays: the amount drawn for it, plus <paramref name="stageGrowth"/> of that
        /// for every shrink of the circle that has started, times the jackpot multiplier when the
        /// die shows the opener's number.
        /// </summary>
        public static int ChestValue(int drawn, int stage, float stageGrowth, bool jackpot, float jackpotMultiplier)
        {
            if (drawn <= 0) return 0;
            var value = drawn * (1f + Mathf.Max(0f, stageGrowth) * Mathf.Max(0, stage));
            if (jackpot) value *= Mathf.Max(1f, jackpotMultiplier);
            return Mathf.RoundToInt(value);
        }

        /// <summary>A whole amount between the two, both included.</summary>
        public static int Draw(int min, int max, System.Random rng)
        {
            if (max < min) (min, max) = (max, min);
            return rng.Next(Mathf.Max(0, min), Mathf.Max(0, max) + 1);
        }

        /// <summary>
        /// A player dies carrying <paramref name="carried"/>: <paramref name="kept"/> is banked,
        /// <paramref name="dropped"/> falls on the ground. The two always add up to what was carried.
        /// </summary>
        public static void SplitOnDeath(int carried, float keepShare, out int kept, out int dropped)
        {
            carried = Mathf.Max(0, carried);
            kept = Mathf.Clamp(Mathf.RoundToInt(carried * Mathf.Clamp01(keepShare)), 0, carried);
            dropped = carried - kept;
        }

        /// <summary>How far along an opening is, 0 to 1. With no time to wait it is done at once.</summary>
        public static float OpenProgress(double since, double now, float seconds) =>
            seconds <= 0f ? 1f : Mathf.Clamp01((float)((now - since) / seconds));

        /// <summary>
        /// An opening holds only while the opener stays put: within <see cref="OpenSlack"/> of
        /// where they started (flat distance). Movement is simulated by the owner, so the server checks.
        /// </summary>
        public static bool StayedPut(Vector3 startedAt, Vector3 now)
        {
            var dx = now.x - startedAt.x;
            var dz = now.z - startedAt.z;
            return dx * dx + dz * dz <= OpenSlack * OpenSlack;
        }

        /// <summary>Metres an opener may drift (lag, being nudged) before the opening is called off.</summary>
        public const float OpenSlack = 0.6f;

        /// <summary>Close enough to open a chest or pick up a pile: flat distance, and on the same level.</summary>
        public static bool InReach(Vector3 player, Vector3 target, float radius) => PowerUps.IsOn(player, target, radius);

        /// <summary>The closed chest nearest to <paramref name="player"/> within <paramref name="radius"/>, or -1.</summary>
        public static int NearestClosed(IReadOnlyList<Chest> chests, Vector3 player, float radius)
        {
            var found = -1;
            var best = float.MaxValue;
            for (var i = 0; i < chests.Count; i++)
            {
                if (!chests[i].Closed || !InReach(player, chests[i].Position, radius)) continue;
                var flat = chests[i].Position - player;
                flat.y = 0f;
                if (flat.sqrMagnitude >= best) continue;
                best = flat.sqrMagnitude;
                found = i;
            }
            return found;
        }
    }
}
