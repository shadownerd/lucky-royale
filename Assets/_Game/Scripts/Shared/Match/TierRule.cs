namespace Game.Shared
{
    /// <summary>The three weapon pools (GAME_DESIGN.md §4.4). Higher is better.</summary>
    public enum WeaponTier : byte
    {
        Miss = 0,
        NearMiss = 1,
        Jackpot = 2,
    }

    /// <summary>Which tier rule a match uses (GAME_DESIGN.md §4.3). Swappable for playtests.</summary>
    public enum TierRuleKind : byte
    {
        /// <summary>Default. Roll = your number: Jackpot. A neighbour (±1, 6 wraps to 1): Near miss. Else: Miss.</summary>
        ThreeTier = 0,
        /// <summary>Roll = your number: Good. Anything else: Bad.</summary>
        TwoTier = 1,
        /// <summary>The number after yours is worst, each step on improves, your own is best.</summary>
        SixTier = 2,
    }

    /// <summary>
    /// The lucky-number rule as pure functions (GAME_DESIGN.md §4.3, TECHNICAL_DESIGN.md §5.2).
    /// <c>Rank</c> is how well a roll treated a lucky number under a rule, 0 = worst;
    /// <c>Pool</c> maps a rank onto one of the three weapon pools. The server uses
    /// <see cref="Evaluate"/> to hand out weapons; clients only use it to label the HUD.
    /// </summary>
    public static class TierRule
    {
        public const int Faces = 6;

        public static bool IsFace(int number) => number >= 1 && number <= Faces;

        /// <summary>Number of distinct ranks under a rule (3, 2 or 6).</summary>
        public static int RankCount(TierRuleKind kind) =>
            kind == TierRuleKind.TwoTier ? 2 : kind == TierRuleKind.SixTier ? 6 : 3;

        /// <summary>0 (worst) … RankCount − 1 (best). An invalid lucky number or roll ranks worst.</summary>
        public static int Rank(TierRuleKind kind, int lucky, int roll)
        {
            if (!IsFace(lucky) || !IsFace(roll)) return 0;

            switch (kind)
            {
                case TierRuleKind.TwoTier:
                    return roll == lucky ? 1 : 0;

                case TierRuleKind.SixTier:
                    // Lucky 6: rolls 1,2,3,4,5,6 rank 0..5. In general the face after yours is 0.
                    return ((roll - lucky - 1) % Faces + Faces) % Faces;

                default:
                {
                    if (roll == lucky) return 2;
                    var gap = ((roll - lucky) % Faces + Faces) % Faces; // 1..5 steps round the die
                    return gap == 1 || gap == Faces - 1 ? 1 : 0;
                }
            }
        }

        /// <summary>
        /// Which weapon pool a rank draws from. Two tiers: Good = Jackpot pool, Bad = Miss pool.
        /// Six tiers share the three pools: the best rank is Jackpot, the next three Near miss,
        /// the worst two Miss (a pool per rank would need thirty-odd tuned weapons).
        /// </summary>
        public static WeaponTier Pool(TierRuleKind kind, int rank)
        {
            switch (kind)
            {
                case TierRuleKind.TwoTier:
                    return rank >= 1 ? WeaponTier.Jackpot : WeaponTier.Miss;
                case TierRuleKind.SixTier:
                    return rank >= 5 ? WeaponTier.Jackpot : rank >= 2 ? WeaponTier.NearMiss : WeaponTier.Miss;
                default:
                    return rank >= 2 ? WeaponTier.Jackpot : rank == 1 ? WeaponTier.NearMiss : WeaponTier.Miss;
            }
        }

        public static WeaponTier Evaluate(TierRuleKind kind, int lucky, int roll) => Pool(kind, Rank(kind, lucky, roll));

        /// <summary>HUD label for a rank under a rule.</summary>
        public static string Label(TierRuleKind kind, int rank)
        {
            switch (kind)
            {
                case TierRuleKind.TwoTier: return rank >= 1 ? "LUCKY" : "UNLUCKY";
                case TierRuleKind.SixTier: return rank >= 5 ? "JACKPOT" : $"RUNG {rank + 1} / 6";
                default: return rank >= 2 ? "JACKPOT" : rank == 1 ? "NEAR MISS" : "MISS";
            }
        }
    }
}
