using System.Collections.Generic;
using System.Linq;
using Game.Shared;
using UnityEngine;

namespace Game.Server
{
    /// <summary>
    /// The lucky-number mechanic on the server (GAME_DESIGN.md §4, TECHNICAL_DESIGN.md §5.2):
    /// locks lucky numbers at match start, rolls the shared die on a timer (the first roll a
    /// few seconds into the match, until then everyone is unarmed), and on every roll
    /// hands each living participant a weapon drawn from the pool of the tier the roll gave them.
    ///
    /// Replicated through <see cref="MatchState"/> (CurrentRoll, RollSerial, NextRollAt) and each
    /// <see cref="PlayerAvatar"/> (WeaponId, Ammo, WeaponSerial, LuckyNumber). The telegraph is
    /// not a separate state: clients know NextRollAt and warn during the last few seconds.
    /// </summary>
    public sealed class DiceRoller
    {
        private readonly float _intervalOverride;
        private System.Random _rng = new();
        // Per participant (NetworkObjectId): rolls that hit their number, rolls that left them in the worst rank.
        private readonly Dictionary<ulong, (int Best, int Worst)> _luck = new();

        /// <param name="intervalOverride">Seconds between rolls from the command line; 0 or less uses the config.</param>
        public DiceRoller(float intervalOverride)
        {
            _intervalOverride = intervalOverride;
        }

        private float Interval(MatchConfig config) =>
            _intervalOverride > 0f ? _intervalOverride : config != null ? config.RollIntervalSeconds : LaunchArgs.DefaultRollInterval;

        // ---- Lucky numbers -----------------------------------------------------------------------

        /// <summary>A human asks for a number while not in a match. Always granted: any number of humans may share one.</summary>
        public static void OnLuckyNumberPicked(PlayerAvatar avatar, byte number)
        {
            if (avatar == null || !avatar.IsSpawned || avatar.InRound.Value || avatar.IsBot.Value) return;
            if (!TierRule.IsFace(number)) return;
            avatar.LuckyNumber.Value = number;
        }

        /// <summary>
        /// A bot's number, dealt as it joins the lobby so it shows over its head: the face the
        /// fewest players (humans and bots) hold at that moment.
        /// </summary>
        public static byte NumberForBot(System.Random rng)
        {
            var numbers = PlayerAvatar.All.Where(a => a.IsSpawned && !a.InRound.Value).Select(a => (int)a.LuckyNumber.Value)
                .Where(TierRule.IsFace).ToList();
            numbers.Add(LuckyNumberRules.Unassigned);
            LuckyNumberRules.AssignLeftovers(numbers, rng);
            return (byte)numbers[numbers.Count - 1];
        }

        /// <summary>Match start: everyone who has not chosen (bots included) is dealt the least-used faces.</summary>
        private void LockNumbers(IReadOnlyList<PlayerAvatar> participants)
        {
            var numbers = participants.Select(p => (int)p.LuckyNumber.Value).ToList();
            LuckyNumberRules.AssignLeftovers(numbers, _rng);
            for (var i = 0; i < participants.Count; i++)
                participants[i].LuckyNumber.Value = (byte)numbers[i];
        }

        // ---- Rolling -----------------------------------------------------------------------------

        /// <summary>
        /// Call when a match starts: lock numbers. Nobody is rolled a weapon yet (Sahan,
        /// 2026-11-13): everyone starts with bare hands (the fallback weapon), the first die
        /// lands <see cref="MatchConfig.FirstRollSeconds"/> later and the rest follow at the
        /// normal interval.
        /// </summary>
        public void Begin(MatchState state, IReadOnlyList<PlayerAvatar> participants, int round, double now)
        {
            _rng = new System.Random(unchecked(System.Environment.TickCount * 397 ^ round));
            _luck.Clear();
            LockNumbers(participants);

            foreach (var p in participants)
                if (p != null && p.IsSpawned) GiveFallback(p);
            var config = state.Config;
            state.CurrentRoll.Value = 0;
            state.NextRollAt.Value = now + (config != null ? config.FirstRollSeconds : MatchConfig.DefaultFirstRollSeconds);
        }

        public void Tick(MatchState state, IReadOnlyList<PlayerAvatar> participants, double now)
        {
            if (state.NextRollAt.Value > 0 && now >= state.NextRollAt.Value) Roll(state, participants, now);
        }

        /// <summary>Match over: no more rolls; everyone goes back to the warm-up weapon.</summary>
        public void End(MatchState state)
        {
            state.NextRollAt.Value = 0;
            state.CurrentRoll.Value = 0;
        }

        private void Roll(MatchState state, IReadOnlyList<PlayerAvatar> participants, double now)
        {
            var config = state.Config;
            var roll = _rng.Next(1, TierRule.Faces + 1);

            foreach (var p in participants)
            {
                if (p == null || !p.IsSpawned || !p.IsAlive.Value) continue;
                var rank = TierRule.Rank(state.Rule, p.LuckyNumber.Value, roll);
                _luck.TryGetValue(p.NetworkObjectId, out var luck);
                if (rank == TierRule.RankCount(state.Rule) - 1) luck.Best++;
                if (rank == 0) luck.Worst++;
                _luck[p.NetworkObjectId] = luck;

                var tier = TierRule.Pool(state.Rule, rank);
                var entry = config != null ? config.PoolFor(tier).Draw(_rng) : null;
                if (entry != null) Give(p, entry.Weapon, entry.Ammo);
                else GiveFallback(p);
            }

            // Face first, then the serial that announces it (see MatchState.OnRollSerialChanged).
            state.CurrentRoll.Value = (byte)roll;
            state.NextRollAt.Value = now + Interval(config);
            state.RollSerial.Value++;
            Debug.Log($"[Dice] Rolled {roll}");
        }

        /// <summary>
        /// The comedy stats for the results screen (GAME_DESIGN.md §6): who saw their number come
        /// up most, and who was left in the worst tier most. Only rolls a player was alive for count.
        /// </summary>
        public void WriteLuckStats(MatchState state)
        {
            ulong luckiest = 0, unluckiest = 0;
            int best = 0, worst = 0;
            foreach (var pair in _luck)
            {
                if (pair.Value.Best > best) { best = pair.Value.Best; luckiest = pair.Key; }
                if (pair.Value.Worst > worst) { worst = pair.Value.Worst; unluckiest = pair.Key; }
            }
            state.LuckiestObjectId.Value = luckiest;
            state.LuckiestCount.Value = best;
            state.UnluckiestObjectId.Value = unluckiest;
            state.UnluckiestCount.Value = worst;
        }

        // ---- Handing out weapons -----------------------------------------------------------------

        /// <summary>Server only. False (and nothing changes) if the weapon is not in the avatar's catalog.</summary>
        public static bool Give(PlayerAvatar avatar, WeaponDefinition weapon, int ammo)
        {
            var id = avatar.Catalog != null ? avatar.Catalog.IndexOf(weapon) : -1;
            if (id < 0 || id > byte.MaxValue)
            {
                Debug.LogWarning($"[Dice] Weapon '{(weapon != null ? weapon.name : "null")}' is not in the catalog.");
                return false;
            }
            // Order matters: WeaponSerial is what peers react to, and it must arrive last.
            avatar.WeaponId.Value = (byte)id;
            avatar.Ammo.Value = ammo;
            avatar.WeaponSerial.Value++;
            return true;
        }

        /// <summary>The unlimited weapon you are left with when the magazine is empty.</summary>
        public static void GiveFallback(PlayerAvatar avatar)
        {
            var config = MatchState.Instance != null ? MatchState.Instance.Config : null;
            if (config != null && config.FallbackWeapon != null) Give(avatar, config.FallbackWeapon, -1);
        }

        /// <summary>What everyone holds in the pen and between matches.</summary>
        public static void GiveWarmup(PlayerAvatar avatar)
        {
            var config = MatchState.Instance != null ? MatchState.Instance.Config : null;
            if (config != null && config.WarmupWeapon != null) Give(avatar, config.WarmupWeapon, -1);
        }
    }
}
