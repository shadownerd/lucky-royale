using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>One weapon in a tier pool. Ammo is a value lever: a sniper with one round is a Miss weapon.</summary>
    [Serializable]
    public sealed class PoolEntry
    {
        public WeaponDefinition Weapon;
        [Tooltip("Rounds handed out with it. -1 = unlimited (melee).")]
        public int Ammo = -1;
        [Tooltip("Relative chance within the pool.")]
        [Min(0f)] public float Weight = 1f;
    }

    /// <summary>The weapons one tier draws from (GAME_DESIGN.md §4.4).</summary>
    [Serializable]
    public sealed class TierPool
    {
        public List<PoolEntry> Entries = new();

        /// <summary>A weighted random entry, or null if the pool has nothing usable.</summary>
        public PoolEntry Draw(System.Random rng)
        {
            var total = 0f;
            foreach (var e in Entries)
                if (e != null && e.Weapon != null && e.Weight > 0f) total += e.Weight;
            if (total <= 0f) return null;

            var roll = (float)(rng.NextDouble() * total);
            PoolEntry last = null;
            foreach (var e in Entries)
            {
                if (e == null || e.Weapon == null || e.Weight <= 0f) continue;
                last = e;
                roll -= e.Weight;
                if (roll < 0f) return e;
            }
            return last; // floating-point edge: roll landed exactly on the total
        }
    }

    /// <summary>
    /// Everything about the lucky-number mechanic that is expected to change while tuning
    /// (GAME_DESIGN.md §4–§6): the tier rule, the roll timing, the three weapon pools, the
    /// countdown and the circle.
    /// One asset, referenced by the in-scene <see cref="MatchState"/>, so server and clients
    /// read the same numbers from the same build.
    /// </summary>
    [CreateAssetMenu(menuName = "Lucky Number/Match Config", fileName = "MatchConfig")]
    public sealed class MatchConfig : ScriptableObject
    {
        [Header("Tier rule")]
        public TierRuleKind TierRule = TierRuleKind.ThreeTier;

        [Header("Roll")]
        [Tooltip("Seconds between rolls. The dedicated server's -rollInterval flag overrides it.")]
        [Min(3f)] public float RollIntervalSeconds = 25f;

        public const float DefaultFirstRollSeconds = 10f;
        [Tooltip("Seconds from match start to the first roll. Until then everyone holds the fallback weapon (bare hands).")]
        [Min(0f)] public float FirstRollSeconds = DefaultFirstRollSeconds;

        [Tooltip("Seconds of warning before each roll lands.")]
        [Min(0f)] public float TelegraphSeconds = 3f;

        [Header("Countdown (seconds from the first human to the match start)")]
        [Min(0f)] public float CountdownBaseSeconds = 20f;
        [Tooltip("Taken off for each human after the first.")]
        [Min(0f)] public float CountdownPerExtraHuman = 3f;
        [Min(0f)] public float CountdownMinSeconds = 8f;
        [Tooltip("When every slot is a human.")]
        [Min(0f)] public float CountdownFullSeconds = 3f;

        [Header("Circle")]
        [Tooltip("Radius at match start. 85 covers the whole 120 m square map.")]
        [Min(1f)] public float CircleStartRadius = 85f;
        [Tooltip("The centre is picked at random within this distance of the arena's middle.")]
        [Min(0f)] public float CircleCentreSpread = 20f;
        [Tooltip("Health lost per second outside the circle.")]
        [Min(0)] public int CircleDamagePerSecond = 5;
        [Tooltip("Hold, then shrink to a radius, in order. Must finish inside the round's time cap.")]
        public List<CirclePhase> Circle = new()
        {
            // 182 s in all; the fastest shrink closes at about 1.3 m/s against a 3.78 m/s run.
            new CirclePhase(20f, 30f, 46f),
            new CirclePhase(15f, 28f, 27f),
            new CirclePhase(12f, 24f, 13f),
            new CirclePhase(10f, 20f, 5f),
            new CirclePhase(8f, 15f, 0f),
        };

        [Header("Weapons")]
        [Tooltip("Held in the warm-up pen and by anyone not in the match.")]
        public WeaponDefinition WarmupWeapon;

        [Tooltip("What you are left with when a weapon runs dry. Unlimited.")]
        public WeaponDefinition FallbackWeapon;

        [Header("Power-up pads")]
        [Tooltip("Pads on the map. Every roll deals each one a new power-up; the first player to walk over one takes it until the next roll. 0 = none.")]
        [Range(0, PowerUps.MaxPads)] public int PowerUpPads = PowerUps.MaxPads;
        [Tooltip("How close (metres) a player has to be to a pad's middle to collect it.")]
        [Min(0.3f)] public float PadRadius = 1.3f;
        [Tooltip("Pads are placed at least this far apart while the circle leaves room for it.")]
        [Min(0f)] public float PadSpacing = 18f;
        [Tooltip("Damage a shield soaks up before it breaks.")]
        [Min(1)] public int ShieldPoints = 50;
        [Tooltip("Run speed with the speed power-up, as a multiple of the normal speed.")]
        [Min(1f)] public float SpeedMultiplier = 1.35f;
        [Tooltip("Damage dealt with the damage power-up, as a multiple of the weapon's.")]
        [Min(1f)] public float DamageMultiplier = 1.5f;

        [Header("Chests and cash")]
        [Tooltip("Chests on the map, placed when the match starts. 0 = none.")]
        [Range(0, Loot.MaxChests)] public int Chests = Loot.MaxChests;
        [Tooltip("Chests are placed within this distance (metres) of the circle's centre, more of them toward the middle.")]
        [Min(5f)] public float ChestSpread = 60f;
        [Tooltip("Chests are placed at least this far apart.")]
        [Min(0f)] public float ChestSpacing = 12f;
        [Tooltip("How close (metres) a player has to stand to open a chest.")]
        [Min(0.5f)] public float ChestOpenRadius = 2.2f;
        [Tooltip("Seconds a player has to stand still holding the open key. Letting go, moving off or dying starts it over.")]
        [Min(0f)] public float ChestOpenSeconds = 2.5f;
        [Tooltip("When one player is left and cash lies on the ground, the match runs on this long (no damage) so the winner can collect it. Ends early once the ground is clear. 0 = off.")]
        [Min(0f)] public float VictoryLootSeconds = 10f;
        [Tooltip("The least a chest holds before the circle and the jackpot are counted in.")]
        [Min(0)] public int ChestMinCash = 50;
        [Tooltip("The most a chest holds before the circle and the jackpot are counted in.")]
        [Min(0)] public int ChestMaxCash = 150;
        [Tooltip("Added to a chest's amount for every shrink of the circle that has started, as a share of the amount (0.5 = +50% each).")]
        [Min(0f)] public float ChestStageGrowth = 0.5f;
        [Tooltip("A chest opened while the die shows the opener's lucky number pays this many times over.")]
        [Min(1f)] public float ChestJackpotMultiplier = 3f;
        [Tooltip("Share of the carried cash a player keeps (banks) when they die; the rest falls on the ground.")]
        [Range(0f, 1f)] public float DeathKeepShare = 0.4f;
        [Tooltip("How close (metres) a player has to be to a pile of cash to pick it up.")]
        [Min(0.3f)] public float PileRadius = 1.3f;

        [Header("Weapon pools")]
        public TierPool Miss = new();
        public TierPool NearMiss = new();
        public TierPool Jackpot = new();

        public float CountdownFor(int humans, int maxPlayers) =>
            MatchRules.CountdownSeconds(humans, maxPlayers, CountdownBaseSeconds, CountdownPerExtraHuman, CountdownMinSeconds, CountdownFullSeconds);

        public TierPool PoolFor(WeaponTier tier) =>
            tier == WeaponTier.Jackpot ? Jackpot : tier == WeaponTier.NearMiss ? NearMiss : Miss;
    }
}
