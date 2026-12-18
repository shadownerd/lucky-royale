using System.Collections.Generic;
using Game.Shared;
using UnityEngine;
using UnityEngine.AI;

namespace Game.Server
{
    /// <summary>
    /// Chests and cash on the server (GAME_DESIGN.md §4.6; rules in <see cref="Loot"/>, numbers in
    /// <see cref="MatchConfig"/>). At match start it lays the chests, more of them toward the
    /// middle of the circle. A player who asks to open one (<see cref="ServerHooks.OpenChest"/>)
    /// gets what it pays at that moment. A participant who dies or leaves banks a share of what
    /// they carry and drops the rest as a pile; the first living human to walk over a pile takes
    /// it. When the match ends the winner banks everything.
    ///
    /// Bots open chests too when nobody is near (BotBrain), so a bot can carry cash and drops
    /// its share when it dies. Piles are for humans: a bot walks over one without taking it.
    ///
    /// Replicated through <see cref="MatchState"/> (Chest0–9, Pile0–7) and each
    /// <see cref="PlayerAvatar"/> (Money, Banked; <see cref="PlayerAvatar.CashRpc"/> for the moment).
    /// </summary>
    public sealed class LootDirector
    {
        private const int PlaceAttempts = 80;
        /// <summary>Half the width of a chest, and the open ground wanted round it.</summary>
        private const float ChestRadius = 0.7f, Clearance = 0.6f;
        /// <summary>Chests keep this far inside the map's fence, and this far from a power-up pad.</summary>
        private const float EdgeMargin = 3f, PadGap = 4f;
        /// <summary>A drop this close to a pile already on the ground joins it.</summary>
        private const float MergeDistance = 1.5f;

        /// <summary>The director of the running match, for the static entry points. Null outside a match.</summary>
        private static LootDirector s_Active;

        private readonly System.Random _rng = new();
        private readonly NavMeshPath _path = new();
        private readonly Chest[] _scratch = new Chest[Loot.MaxChests];
        /// <summary>Where each opener stood when they started; moving off calls the opening off.</summary>
        private readonly Dictionary<PlayerAvatar, Vector3> _openers = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => s_Active = null;

        /// <summary>Match start: nobody carries anything, the chests are laid.</summary>
        public void Begin(MatchState state, IReadOnlyList<PlayerAvatar> participants)
        {
            s_Active = this;
            foreach (var p in participants)
            {
                if (p == null || !p.IsSpawned) continue;
                if (p.Money.Value != 0) p.Money.Value = 0;
                if (p.Banked.Value != 0) p.Banked.Value = 0;
                StopOpening(p);
            }
            _openers.Clear();
            for (var i = 0; i < Loot.MaxPiles; i++) state.SetPile(i, default);
            PlaceChests(state);
        }

        public void Tick(MatchState state, IReadOnlyList<PlayerAvatar> participants, double now)
        {
            var config = state.Config;
            if (config == null) return;

            // Openings under way: called off if the opener died, walked off or was beaten to it; paid when the time is up.
            foreach (var p in participants)
            {
                if (p == null || !p.IsSpawned || !p.IsOpening) continue;
                var index = p.OpeningChest.Value - 1;
                var chest = state.GetChest(index);
                var position = p.transform.position;
                if (!p.IsAlive.Value || !chest.Closed || !_openers.TryGetValue(p, out var startedAt)
                    || !Loot.StayedPut(startedAt, position) || !Loot.InReach(position, chest.Position, config.ChestOpenRadius + Loot.OpenSlack))
                {
                    StopOpening(p);
                    continue;
                }
                if (Loot.OpenProgress(p.OpeningSince.Value, now, config.ChestOpenSeconds) < 1f) continue;
                StopOpening(p);
                Pay(state, p, index, chest);
            }

            for (var i = 0; i < Loot.MaxPiles; i++)
            {
                var pile = state.GetPile(i);
                if (!pile.Active) continue;

                // Two on the pile in the same frame: the nearer one gets it.
                PlayerAvatar taker = null;
                var best = float.MaxValue;
                foreach (var p in participants)
                {
                    if (p == null || !p.IsSpawned || !p.IsAlive.Value || p.IsBot.Value) continue;
                    var position = p.transform.position;
                    if (!Loot.InReach(position, pile.Position, config.PileRadius)) continue;
                    var flat = position - pile.Position;
                    flat.y = 0f;
                    if (flat.sqrMagnitude >= best) continue;
                    best = flat.sqrMagnitude;
                    taker = p;
                }
                if (taker == null) continue;

                state.SetPile(i, default);
                taker.Money.Value += pile.Amount;
                taker.CashRpc(pile.Amount, (byte)CashSource.Pile);
                Debug.Log($"[Loot] {taker.DisplayName} picked up {pile.Amount}");
            }
        }

        /// <summary>
        /// Match over: the winner banks everything they carry; anyone else still standing (the
        /// time cap) banks the share a death would have left them. Chests and piles go. Money
        /// and Banked stay on the avatars through Results, for the payout screen.
        /// </summary>
        public void End(MatchState state, PlayerAvatar winner, IReadOnlyList<PlayerAvatar> survivors)
        {
            var keep = state.Config != null ? state.Config.DeathKeepShare : 0f;
            foreach (var p in survivors)
            {
                if (p == null || !p.IsSpawned || p.Money.Value <= 0) continue;
                var kept = p.Money.Value;
                if (p != winner) Loot.SplitOnDeath(p.Money.Value, keep, out kept, out _);
                p.Banked.Value += kept;
                p.Money.Value = 0;
                WalletService.Credit(p, kept);
                Debug.Log($"[Loot] {p.DisplayName} banked {kept}{(p == winner ? " (winner)" : "")}");
            }
            foreach (var p in PlayerAvatar.All)
                if (p != null && p.IsSpawned) StopOpening(p);
            _openers.Clear();
            for (var i = 0; i < Loot.MaxChests; i++) state.SetChest(i, default);
            for (var i = 0; i < Loot.MaxPiles; i++) state.SetPile(i, default);
            if (s_Active == this) s_Active = null;
        }

        // ---- Entry points from the rest of the server ---------------------------------------------

        /// <summary>
        /// <see cref="ServerHooks.OpenChest"/>: the open key went down (start on the nearest closed
        /// chest within reach, if any) or came up (call the opening off).
        /// </summary>
        public static void OnOpenRequest(PlayerAvatar avatar, bool begin)
        {
            if (avatar == null || !avatar.IsSpawned) return;
            if (!begin)
            {
                StopOpening(avatar);
                return;
            }
            var state = MatchState.Instance;
            if (s_Active == null || state == null || !state.IsSpawned || state.Phase != MatchPhase.InMatch) return;
            if (!avatar.InRound.Value || !avatar.IsAlive.Value || avatar.IsOpening) return;
            s_Active.StartOpening(state, avatar);
        }

        private static void StopOpening(PlayerAvatar avatar)
        {
            if (avatar.OpeningChest.Value != 0) avatar.OpeningChest.Value = 0;
        }

        /// <summary>A participant died (<see cref="ServerCombat.ApplyDamage"/>) or left the match: bank a share, drop the rest.</summary>
        public static void OnDeath(PlayerAvatar victim, bool leaving = false)
        {
            var state = MatchState.Instance;
            if (s_Active == null || state == null || !state.IsSpawned || state.Phase != MatchPhase.InMatch) return;
            if (victim == null || !victim.InRound.Value || victim.Money.Value <= 0) return;
            if (state.NetworkManager == null || state.NetworkManager.ShutdownInProgress) return;

            Loot.SplitOnDeath(victim.Money.Value, state.Config != null ? state.Config.DeathKeepShare : 0f, out var kept, out var dropped);
            var position = victim.transform.position;
            // An avatar on its way out (a disconnect) is not written to any more; its pile still falls.
            if (!leaving && victim.IsSpawned)
            {
                StopOpening(victim);
                victim.Banked.Value += kept;
                victim.Money.Value = 0;
                if (dropped > 0) victim.CashRpc(-dropped, (byte)CashSource.Dropped);
            }
            // Banked is banked: it goes to the player's wallet now, whether they stay to watch or not.
            WalletService.Credit(victim, kept);
            if (dropped > 0) s_Active.Drop(state, position, dropped);
            Debug.Log($"[Loot] {victim.DisplayName} kept {kept}, dropped {dropped}");
        }

        // ---- Chests --------------------------------------------------------------------------------

        private void StartOpening(MatchState state, PlayerAvatar avatar)
        {
            var position = avatar.transform.position;
            var index = state.ChestInReach(position);
            if (index < 0) return;
            _openers[avatar] = position;
            // The time before the chest: peers react to the chest.
            avatar.OpeningSince.Value = state.NetworkManager.ServerTime.Time;
            avatar.OpeningChest.Value = (byte)(index + 1);
        }

        /// <summary>The opening ran its time: the chest pays what it is worth at this moment.</summary>
        private void Pay(MatchState state, PlayerAvatar avatar, int index, Chest chest)
        {
            var config = state.Config;
            chest.Opened = true;
            state.SetChest(index, chest);

            var jackpot = Loot.IsJackpot(avatar.LuckyNumber.Value, state.CurrentRoll.Value);
            var stage = state.CircleStage;
            var amount = Loot.ChestValue(Loot.Draw(config.ChestMinCash, config.ChestMaxCash, _rng), stage, config.ChestStageGrowth, jackpot, config.ChestJackpotMultiplier);
            avatar.Money.Value += amount;
            avatar.CashRpc(amount, (byte)(jackpot ? CashSource.JackpotChest : CashSource.Chest));
            Debug.Log($"[Loot] {avatar.DisplayName} opened chest {index}: {amount} (stage {stage}{(jackpot ? ", jackpot" : "")})");
        }

        private void PlaceChests(MatchState state)
        {
            var config = state.Config;
            var count = config != null ? Mathf.Clamp(config.Chests, 0, Loot.MaxChests) : 0;
            var centre = state.CircleActive ? state.CircleCentre : Vector3.zero;

            for (var i = 0; i < Loot.MaxChests; i++) _scratch[i] = default;
            var placed = 0;
            for (var i = 0; i < count; i++)
            {
                if (!TryPlace(state, i, centre, config.ChestSpread, config.ChestSpacing, out var position)) continue;
                _scratch[i] = new Chest { Active = true, Position = position };
                placed++;
            }
            for (var i = 0; i < Loot.MaxChests; i++) state.SetChest(i, _scratch[i]);
            Debug.Log($"[Loot] {placed} chest(s) placed");
        }

        /// <summary>
        /// A random point within <paramref name="spread"/> of the circle's centre, nearer the
        /// middle more often than not (the distance is drawn evenly, not the area), that is inside
        /// the map, on open walkable ground, reachable from the middle of the map and clear of the
        /// other chests and the power-up pads. The spacing is given up halfway through the attempts.
        /// </summary>
        private bool TryPlace(MatchState state, int index, Vector3 centre, float spread, float spacing, out Vector3 position)
        {
            position = default;
            var haveAnchor = NavMesh.SamplePosition(PlayArea.SpawnAnchor, out var anchor, 10f, NavMesh.AllAreas);
            var inner = PlayArea.ArenaHalfExtent - EdgeMargin;

            for (var attempt = 0; attempt < PlaceAttempts; attempt++)
            {
                var angle = _rng.NextDouble() * System.Math.PI * 2.0;
                var distance = _rng.NextDouble() * spread;
                var candidate = centre + new Vector3((float)(System.Math.Cos(angle) * distance), 0f, (float)(System.Math.Sin(angle) * distance));
                if (Mathf.Abs(candidate.x) > inner || Mathf.Abs(candidate.z) > inner) continue;
                if (!NavMesh.SamplePosition(candidate, out var hit, 3f, NavMesh.AllAreas)) continue;
                if (!PowerUpDirector.IsOpenGround(hit.position, ChestRadius, attempt < PlaceAttempts * 3 / 4 ? Clearance : 0.1f)) continue;
                if (haveAnchor && !(NavMesh.CalculatePath(anchor.position, hit.position, NavMesh.AllAreas, _path)
                                    && _path.status == NavMeshPathStatus.PathComplete)) continue;

                var wanted = attempt < PlaceAttempts / 2 ? spacing : 3f;
                var crowded = false;
                for (var i = 0; i < Loot.MaxChests && !crowded; i++)
                    crowded = i != index && _scratch[i].Active && FlatSqr(_scratch[i].Position, hit.position) < wanted * wanted;
                for (var i = 0; i < PowerUps.MaxPads && !crowded; i++)
                {
                    var pad = state.GetPad(i);
                    crowded = pad.Active && FlatSqr(pad.Position, hit.position) < PadGap * PadGap;
                }
                if (crowded) continue;

                position = hit.position;
                return true;
            }
            return false;
        }

        // ---- Piles ---------------------------------------------------------------------------------

        /// <summary>Cash falls at a point: onto a pile already there, into a free slot, or (all slots in use) onto the nearest pile.</summary>
        private void Drop(MatchState state, Vector3 position, int amount)
        {
            var free = -1;
            var nearest = -1;
            var best = float.MaxValue;
            for (var i = 0; i < Loot.MaxPiles; i++)
            {
                var pile = state.GetPile(i);
                if (!pile.Active)
                {
                    if (free < 0) free = i;
                    continue;
                }
                var gap = FlatSqr(pile.Position, position);
                if (gap >= best) continue;
                best = gap;
                nearest = i;
            }

            if (nearest >= 0 && (free < 0 || best <= MergeDistance * MergeDistance))
            {
                var pile = state.GetPile(nearest);
                pile.Amount += amount;
                state.SetPile(nearest, pile);
                return;
            }
            if (free < 0) return;
            if (NavMesh.SamplePosition(position, out var hit, 2f, NavMesh.AllAreas)) position = hit.position;
            state.SetPile(free, new CashPile { Active = true, Amount = amount, Position = position });
        }

        private static float FlatSqr(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
