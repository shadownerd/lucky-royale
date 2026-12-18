using System.Collections.Generic;
using System.Linq;
using Game.Shared;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace Game.Server
{
    /// <summary>
    /// The round loop on the server (TECHNICAL_DESIGN.md §5.1):
    ///
    ///   Warmup ──(≥1 human)──► Countdown, the lobby (20 s, shorter with more humans) ──► InMatch ──(≤1 alive or the time cap)──► Results (8 s) ──► Warmup
    ///
    /// The lobby (since 2026-11-11): bots join one at a time at random moments of the countdown,
    /// each with a nickname and a lucky number, so the lobby fills up the way one with real
    /// players would; a human who joins a full lobby pushes a bot out. Avatars wait in the pen,
    /// unseen: clients show the lobby on the menu street. InMatch tops the slots up with bots,
    /// teleports every participant to a start point at the rim of the map and switches respawning off.
    /// Results despawns the bots; the clients that played go back to their main menu by
    /// themselves. Writes <see cref="MatchState"/> for the lobby and the HUD.
    /// The die (<see cref="DiceRoller"/>), the power-up pads (<see cref="PowerUpDirector"/>), chests and cash
    /// (<see cref="LootDirector"/>) and the
    /// circle run for the length of InMatch; placements
    /// are written as players are eliminated.
    /// </summary>
    public sealed class MatchDirector
    {
        private readonly NetworkManager _manager;
        private readonly System.Random _rng = new();
        private readonly int _maxPlayers;
        private readonly List<PlayerAvatar> _bots = new();
        private readonly List<PlayerAvatar> _participants = new();
        private readonly DiceRoller _dice;
        private readonly PowerUpDirector _powerUps = new();
        private readonly LootDirector _loot = new();
        private int _round;
        private double _countdownStartedAt;
        // When each bot joins the lobby, as shares of the countdown (MatchRules.LobbyArrivals).
        private List<float> _lobbyArrivals = new();
        private double _nextCircleDamageAt;
        /// <summary>The match is decided and the winner is collecting what lies on the ground (GAME_DESIGN.md §4.6).</summary>
        private bool _looting;

        /// <param name="rollIntervalOverride">Seconds between rolls from -rollInterval; 0 or less uses the MatchConfig.</param>
        public MatchDirector(NetworkManager manager, int maxPlayers, float rollIntervalOverride)
        {
            _manager = manager;
            _maxPlayers = Mathf.Max(2, maxPlayers);
            _dice = new DiceRoller(rollIntervalOverride);
        }

        private static IEnumerable<PlayerAvatar> Humans => PlayerAvatar.All.Where(a => a.IsSpawned && !a.IsBot.Value);
        private static IEnumerable<PlayerAvatar> Participants => PlayerAvatar.All.Where(a => a.IsSpawned && a.InRound.Value);

        public void Tick(double now)
        {
            var state = MatchState.Instance;
            if (state == null || !state.IsSpawned) return;

            var humans = Humans.Count();
            if (state.MaxPlayers.Value != _maxPlayers) state.MaxPlayers.Value = _maxPlayers;

            switch (state.Phase)
            {
                case MatchPhase.Warmup:
                    if (humans > 0)
                    {
                        _countdownStartedAt = now;
                        _lobbyArrivals = MatchRules.LobbyArrivals(_maxPlayers - 1, _rng);
                        Enter(state, MatchPhase.Countdown, now + CountdownFor(state, humans));
                    }
                    break;

                case MatchPhase.Countdown:
                    if (humans == 0)
                    {
                        DespawnBots();
                        Enter(state, MatchPhase.Warmup, 0);
                        break;
                    }
                    // The countdown runs from the first human and gets shorter as more arrive (§5.1).
                    var length = CountdownFor(state, humans);
                    var endsAt = System.Math.Max(now, _countdownStartedAt + length);
                    if (System.Math.Abs(endsAt - state.PhaseEndsAt.Value) > 0.05) state.PhaseEndsAt.Value = endsAt;
                    TickLobbyBots(humans, length > 0f ? (float)((now - _countdownStartedAt) / length) : 1f);
                    if (now >= state.PhaseEndsAt.Value) StartMatch(state, now);
                    break;

                case MatchPhase.InMatch:
                {
                    _participants.RemoveAll(a => a == null || !a.IsSpawned);
                    // Once the match is decided the die and the circle stop; only the cash is still in play.
                    if (!_looting)
                    {
                        _dice.Tick(state, _participants, now);
                        TickCircle(state, now);
                    }
                    _powerUps.Tick(state, _participants, now);
                    _loot.Tick(state, _participants, now);
                    var alive = Participants.Count(a => a.IsAlive.Value);
                    state.AliveCount.Value = alive;
                    // Whoever has just died finishes one place behind those still standing.
                    foreach (var p in _participants)
                        if (!p.IsAlive.Value && p.Placement.Value == 0)
                            p.Placement.Value = (byte)Mathf.Min(byte.MaxValue, MatchRules.Placement(alive));
                    if (now >= state.PhaseEndsAt.Value || humans == 0)
                    {
                        FinishMatch(state, now);
                    }
                    else if (MatchRules.IsDecided(alive))
                    {
                        // The last one standing gets a moment to pick up what the others dropped:
                        // no damage, the clock shows what is left, and it ends as soon as the ground is clear.
                        if (!_looting && MayLoot(state))
                        {
                            _looting = true;
                            ServerCombat.Ceasefire = true;
                            state.PhaseEndsAt.Value = now + state.Config.VictoryLootSeconds;
                            Debug.Log("[Match] Decided; the winner may collect the cash");
                        }
                        if (!_looting || !state.AnyPile) FinishMatch(state, now);
                    }
                    break;
                }

                case MatchPhase.Results:
                    if (now >= state.PhaseEndsAt.Value) ReturnToWarmup(state);
                    break;
            }
        }

        /// <summary>Dead players only come back outside a match (warm-up, results, late joiners).</summary>
        public static bool MayRespawn(PlayerAvatar avatar) => !avatar.InRound.Value;

        /// <summary>A human is the last one standing and there is cash on the ground for them.</summary>
        private bool MayLoot(MatchState state)
        {
            var config = state.Config;
            if (config == null || config.VictoryLootSeconds <= 0f || !state.AnyPile) return false;
            return Participants.Any(a => a.IsAlive.Value && !a.IsBot.Value);
        }

        // ---- Transitions -------------------------------------------------------------------------

        private static void Enter(MatchState state, MatchPhase phase, double endsAt)
        {
            state.SetPhase(phase);
            state.PhaseEndsAt.Value = endsAt;
            Debug.Log($"[Match] {phase}");
        }

        private void StartMatch(MatchState state, double now)
        {
            _round++;
            _looting = false;
            ServerCombat.Ceasefire = false;
            var humans = Humans.ToList();
            // The lobby has usually filled up already; this covers a countdown cut short.
            _bots.RemoveAll(b => b == null || !b.IsSpawned);
            var botCount = MatchRules.BotsNeeded(humans.Count, _maxPlayers);
            while (_bots.Count > botCount) DespawnLastBot();
            while (_bots.Count < botCount) SpawnBot();

            // The circle: a random centre near the middle, closing in from now (§5.5). Picked
            // before the start points, which have to lie inside it.
            var config = state.Config;
            var spread = config != null ? config.CircleCentreSpread : 0f;
            var angle = _rng.NextDouble() * System.Math.PI * 2.0;
            var offset = System.Math.Sqrt(_rng.NextDouble()) * spread;
            var centre = new Vector3((float)(System.Math.Cos(angle) * offset), 0f, (float)(System.Math.Sin(angle) * offset));

            // Everyone starts at the rim of the map, spread evenly along it (Sahan, 2026-11-13).
            var participants = humans.Concat(_bots).ToList();
            var points = MatchRules.EdgePoints(participants.Count, PlayArea.ArenaHalfExtent - MatchRules.SpawnEdgeInset, (float)_rng.NextDouble());
            if (config != null)
                for (var i = 0; i < points.Count; i++)
                    points[i] = MatchRules.InsideCircle(points[i], centre, config.CircleStartRadius, MatchRules.SpawnCircleMargin);
            Shuffle(participants);

            for (var i = 0; i < participants.Count; i++)
            {
                var p = participants[i];
                p.InRound.Value = true;
                p.Placement.Value = 0;
                p.Health.Value = PlayerAvatar.MaxHealth;
                p.IsAlive.Value = true;
                p.TeleportRpc(SnapToNavMesh(points[i]));
            }

            state.ParticipantCount.Value = participants.Count;
            state.AliveCount.Value = participants.Count;
            state.WinnerObjectId.Value = 0;
            Enter(state, MatchPhase.InMatch, now + MatchRules.TimeCapSeconds);

            state.CircleCentreX.Value = centre.x;
            state.CircleCentreZ.Value = centre.z;
            state.CircleStartAt.Value = now;
            _nextCircleDamageAt = now + 1.0;

            // Lucky numbers lock as the match starts; the first die lands a few seconds in (DiceRoller.Begin).
            _participants.Clear();
            _participants.AddRange(participants);
            _dice.Begin(state, _participants, _round, now);
            _powerUps.Begin(state, _participants, now);
            _loot.Begin(state, _participants);
            Debug.Log($"[Match] Round {_round}: {humans.Count} human(s) + {botCount} bot(s)");
        }

        private void FinishMatch(MatchState state, double now)
        {
            _looting = false;
            ServerCombat.Ceasefire = false;
            var alive = Participants.Where(a => a.IsAlive.Value).ToList();
            PlayerAvatar winner = alive.Count == 1
                ? alive[0]
                : alive.OrderByDescending(a => a.Health.Value).FirstOrDefault(); // time cap: healthiest wins

            // Placements for everyone still standing: the winner first, then by health (time cap).
            var place = 1;
            foreach (var survivor in alive.OrderByDescending(a => a == winner).ThenByDescending(a => a.Health.Value))
                survivor.Placement.Value = (byte)place++;
            _dice.WriteLuckStats(state);
            _powerUps.End(state);
            _loot.End(state, winner, alive);

            var name = winner != null ? winner.DisplayName : "Nobody";
            state.WinnerObjectId.Value = winner != null ? winner.NetworkObjectId : 0UL;
            state.AliveCount.Value = alive.Count;
            // The last roll stays on screen through Results; only the timer stops.
            state.NextRollAt.Value = 0;
            Enter(state, MatchPhase.Results, now + MatchRules.ResultsSeconds);
            Debug.Log($"[Match] Round {_round} winner: {name}");
        }

        private void ReturnToWarmup(MatchState state)
        {
            DespawnBots();

            // Clients that played leave for their main menu now; whoever joined during the
            // match is still here and gets the next lobby.
            foreach (var human in Humans.ToList())
            {
                human.InRound.Value = false;
                human.Health.Value = PlayerAvatar.MaxHealth;
                human.IsAlive.Value = true;
                human.TeleportRpc(PlayArea.RandomPenPoint(_rng));
                DiceRoller.GiveWarmup(human);
            }

            _participants.Clear();
            _dice.End(state);
            state.CircleStartAt.Value = 0;
            state.ParticipantCount.Value = 0;
            state.AliveCount.Value = 0;
            Enter(state, MatchPhase.Warmup, 0);
        }

        // ---- Countdown and circle -------------------------------------------------------------

        private float CountdownFor(MatchState state, int humans)
        {
            var config = state.Config;
            return config != null ? config.CountdownFor(humans, _maxPlayers) : 5f;
        }

        /// <summary>Once a second, everyone alive outside the wall loses health (GAME_DESIGN.md §5).</summary>
        private void TickCircle(MatchState state, double now)
        {
            if (!state.CircleActive || now < _nextCircleDamageAt) return;
            _nextCircleDamageAt = now + 1.0;

            var damage = state.Config.CircleDamagePerSecond;
            if (damage <= 0) return;
            var centre = state.CircleCentre;
            var radius = state.Circle.Radius;
            foreach (var p in _participants)
            {
                if (p == null || !p.IsSpawned || !p.IsAlive.Value) continue;
                if (CircleSchedule.IsOutside(p.transform.position, centre, radius))
                    ServerCombat.ApplyDamage(p, damage, null);
            }
        }

        // ---- Bots ------------------------------------------------------------------------------

        /// <summary>Lets bots into the lobby as their moments come, and takes one out when a human needs its slot.</summary>
        private void TickLobbyBots(int humans, float progress)
        {
            _bots.RemoveAll(b => b == null || !b.IsSpawned);
            var wanted = MatchRules.LobbyBotsWanted(progress, _lobbyArrivals, humans, _maxPlayers);
            while (_bots.Count > MatchRules.BotsNeeded(humans, _maxPlayers)) DespawnLastBot();
            // One a frame is plenty; a jump in the countdown (another human joined) catches up over a few frames.
            if (_bots.Count < wanted) SpawnBot();
        }

        private void DespawnLastBot()
        {
            var bot = _bots[_bots.Count - 1];
            _bots.RemoveAt(_bots.Count - 1);
            if (bot != null && bot.IsSpawned) bot.NetworkObject.Despawn(destroy: true);
        }

        private void DespawnBots()
        {
            while (_bots.Count > 0) DespawnLastBot();
        }

        /// <summary>A bot joins: in the pen like everyone who waits, already named and holding a lucky number.</summary>
        private void SpawnBot()
        {
            var prefab = _manager.NetworkConfig.PlayerPrefab;
            var go = Object.Instantiate(prefab, PlayArea.RandomPenPoint(_rng), Quaternion.identity);
            var avatar = go.GetComponent<PlayerAvatar>();

            // Written before Spawn() so every peer receives them with the spawn.
            avatar.IsBot.Value = true;
            avatar.ColorIndex.Value = _rng.Next(PlayerAvatar.Palette.Length);
            avatar.NameIndex.Value = PlayerAvatar.FreeNameIndex();
            avatar.OutfitIndex.Value = (byte)_rng.Next(240); // clients wrap it by the number of outfits
            avatar.LuckyNumber.Value = DiceRoller.NumberForBot(_rng);

            go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
            go.AddComponent<BotBrain>().Init(_rng.Next());
            _bots.Add(avatar);
        }

        /// <summary>
        /// Walkable ground near a start point that can actually be walked to from the middle
        /// of the map. A start point can fall in the river, in a building or on a patch the bake
        /// left cut off (a walled yard, the strip outside the fence); the nearest NavMesh point
        /// alone is not enough. Tries the point, then rings of points round it,
        /// <paramref name="ringStep"/> metres apart (bots that got stuck are put back with a small step).
        /// </summary>
        internal static Vector3 SnapToNavMesh(Vector3 point, float ringStep = 5f)
        {
            var path = new NavMeshPath();
            var haveAnchor = NavMesh.SamplePosition(PlayArea.SpawnAnchor, out var anchor, 10f, NavMesh.AllAreas);
            for (var ring = 0; ring <= 6; ring++)
            {
                var steps = ring == 0 ? 1 : 8;
                for (var i = 0; i < steps; i++)
                {
                    var angle = i * Mathf.PI * 2f / steps;
                    var candidate = point + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (ring * ringStep);
                    if (!PlayArea.IsInArena(candidate)) continue;
                    if (!NavMesh.SamplePosition(candidate, out var hit, Mathf.Min(4f, ringStep), NavMesh.AllAreas)) continue;
                    if (!haveAnchor) return hit.position;
                    if (NavMesh.CalculatePath(anchor.position, hit.position, NavMesh.AllAreas, path)
                        && path.status == NavMeshPathStatus.PathComplete)
                        return hit.position;
                }
            }
            return haveAnchor ? anchor.position : point;
        }


        private void Shuffle<T>(IList<T> list)
        {
            for (var i = list.Count - 1; i > 0; i--)
            {
                var j = _rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
