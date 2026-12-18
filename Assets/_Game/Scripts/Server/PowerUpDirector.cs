using System.Collections.Generic;
using Game.Shared;
using UnityEngine;
using UnityEngine.AI;

namespace Game.Server
{
    /// <summary>
    /// The power-up pads on the server (rules in <see cref="PowerUps"/>, numbers in
    /// <see cref="MatchConfig"/>). At match start it lays the pads at random walkable points, where
    /// they stay for the whole match; on every dice roll it takes back whatever players collected
    /// and deals each pad a new power-up; in between it hands a pad to the first
    /// living participant who walks over it, and nobody else can take that pad until the next roll.
    /// A player holds one power-up at a time: taking another gives up the one held (a shield's
    /// points go with it). The heal is not held (full health at once).
    ///
    /// Replicated through <see cref="MatchState"/> (Pad0–Pad4) and each <see cref="PlayerAvatar"/>
    /// (PowerUp, Shield). What the power-ups do is applied where the thing happens: speed in
    /// <see cref="PlayerAvatar.Move"/>, ammo, damage and the shield in <see cref="ServerCombat"/>,
    /// the heal here.
    /// </summary>
    public sealed class PowerUpDirector
    {
        private const int PlaceAttempts = 80;
        /// <summary>Open ground wanted beyond the pad's own edge: room to walk round it.</summary>
        private const float Clearance = 0.8f;
        /// <summary>The box that must be empty over a pad: from above low grass and kerbs to over the floating icon.</summary>
        private const float ClearFrom = 0.3f, ClearTo = 3f;
        /// <summary>Pads keep this far inside the wall and inside the map's fence.</summary>
        private const float EdgeMargin = 3f;
        /// <summary>Once the circle is smaller than this, pads are laid within this distance of its centre anyway.</summary>
        private const float MinPlaceRadius = 4f;
        /// <summary>One pad lies within this share of the circle's radius from its centre (and never needs to be nearer than the metres given).</summary>
        private const float CentrePadShare = 0.12f, CentrePadRadius = 10f;
        /// <summary>The other pads lie within this share of the radius: none out by the edge, which the circle takes first.</summary>
        private const float InnerShare = 0.6f;

        private readonly System.Random _rng = new();
        private readonly NavMeshPath _path = new();
        private int _rollSerial;

        /// <summary>Match start: lay the pads and deal them. The first roll, a few seconds in, deals them again.</summary>
        public void Begin(MatchState state, IReadOnlyList<PlayerAvatar> participants, double now)
        {
            for (var i = 0; i < PowerUps.MaxPads; i++) state.SetPad(i, default);
            Deal(state, participants, place: true);
        }

        public void Tick(MatchState state, IReadOnlyList<PlayerAvatar> participants, double now)
        {
            if (state.RollSerial.Value != _rollSerial) Deal(state, participants, place: false);
            Collect(state, participants);
        }

        /// <summary>Match over: no pads, and nobody keeps anything.</summary>
        public void End(MatchState state)
        {
            for (var i = 0; i < PowerUps.MaxPads; i++) state.SetPad(i, default);
            foreach (var avatar in PlayerAvatar.All)
                if (avatar != null && avatar.IsSpawned) Clear(avatar);
        }

        public static void Clear(PlayerAvatar avatar)
        {
            if (avatar.Shield.Value != 0) avatar.Shield.Value = 0;
            if (avatar.PowerUp.Value != 0) avatar.PowerUp.Value = (byte)PowerUpKind.None;
        }

        // ---- A roll --------------------------------------------------------------------------------

        /// <param name="place">Match start: find each pad its spot. On a roll the pads stay where they are and only get a new power-up.</param>
        private void Deal(MatchState state, IReadOnlyList<PlayerAvatar> participants, bool place)
        {
            _rollSerial = state.RollSerial.Value;
            foreach (var p in participants)
                if (p != null && p.IsSpawned) Clear(p);

            var config = state.Config;
            var count = config != null ? Mathf.Clamp(config.PowerUpPads, 0, PowerUps.MaxPads) : 0;
            var kinds = PowerUps.Deal(count, _rng);

            // Where the wall will be when the next roll comes: the pads are laid inside that.
            var centre = state.CircleActive ? state.CircleCentre : Vector3.zero;
            var radius = PlayArea.ArenaHalfExtent * 1.5f;
            if (state.CircleActive)
            {
                var atNextRoll = (float)(state.NextRollAt.Value - state.CircleStartAt.Value);
                radius = CircleSchedule.RadiusAt(config.Circle, config.CircleStartRadius, Mathf.Max(0f, atNextRoll));
            }
            var placeRadius = Mathf.Max(MinPlaceRadius, radius - EdgeMargin);

            var pads = new PowerUpPad[PowerUps.MaxPads];
            for (var i = 0; i < PowerUps.MaxPads; i++) pads[i] = i < count ? state.GetPad(i) : default;

            for (var i = 0; i < count; i++)
            {
                var pad = pads[i];
                // A pad is put down once, as the match starts, and never moves after that (Sahan,
                // 2026-11-13), also not when the circle leaves it behind: it is then out of play.
                // The first pad lies near the circle's centre, so one is in play to the end; the
                // others keep to the inner part of the map, none out by the edge.
                if (place)
                {
                    var within = i == 0 ? Mathf.Max(CentrePadRadius, placeRadius * CentrePadShare) : placeRadius * InnerShare;
                    pad.Active = TryPlace(pads, i, centre, Mathf.Min(within, placeRadius), config.PadSpacing, config.PadRadius, out pad.Position);
                    // Nowhere open that close in (buildings): anywhere inside the circle beats no pad.
                    if (!pad.Active) pad.Active = TryPlace(pads, i, centre, placeRadius, config.PadSpacing, config.PadRadius, out pad.Position);
                }
                pad.Kind = kinds[i];
                pad.Taken = false;
                pads[i] = pad;
            }

            for (var i = 0; i < PowerUps.MaxPads; i++) state.SetPad(i, pads[i]);

            // One line per roll: what lies where, to check a report against.
            var layout = new System.Text.StringBuilder("[PowerUp] Dealt:");
            for (var i = 0; i < PowerUps.MaxPads; i++)
            {
                var pad = state.GetPad(i);
                layout.Append(pad.Active ? $" {PowerUps.Name(pad.Kind)} ({pad.Position.x:0}, {pad.Position.z:0})" : " (no pad)").Append(i < PowerUps.MaxPads - 1 ? ";" : "");
            }
            Debug.Log(layout.ToString());
        }

        /// <summary>
        /// A random point within <paramref name="radius"/> of the circle's centre that is inside
        /// the map, on the NavMesh, reachable from the middle of the map, on open ground and clear
        /// of the other pads. The spacing is given up halfway through the attempts, so a small
        /// circle still gets its pads.
        ///
        /// Open ground: a point picked inside a crate or a wall is snapped by the NavMesh to the
        /// nearest walkable spot, which is hard against that obstacle, and the plate (wider than
        /// a player) then lies half inside it (Sahan, 2026-11-12). So the pad must be its own
        /// radius plus <see cref="Clearance"/> from every NavMesh edge, and no collider may stand
        /// in the space the plate and its icon take up (that also catches a NavMesh island on
        /// top of a low prop).
        /// </summary>
        private bool TryPlace(PowerUpPad[] pads, int index, Vector3 centre, float radius, float spacing, float padRadius, out Vector3 position)
        {
            position = default;
            spacing = Mathf.Min(spacing, radius * 0.6f);
            var haveAnchor = NavMesh.SamplePosition(PlayArea.SpawnAnchor, out var anchor, 10f, NavMesh.AllAreas);
            var inner = PlayArea.ArenaHalfExtent - EdgeMargin;

            for (var attempt = 0; attempt < PlaceAttempts; attempt++)
            {
                var angle = _rng.NextDouble() * System.Math.PI * 2.0;
                var distance = System.Math.Sqrt(_rng.NextDouble()) * radius;
                var candidate = centre + new Vector3((float)(System.Math.Cos(angle) * distance), 0f, (float)(System.Math.Sin(angle) * distance));
                if (Mathf.Abs(candidate.x) > inner || Mathf.Abs(candidate.z) > inner) continue;
                if (!NavMesh.SamplePosition(candidate, out var hit, 3f, NavMesh.AllAreas)) continue;
                if (CircleSchedule.IsOutside(hit.position, centre, radius)) continue;
                // The walking room is given up for the last quarter of the attempts (a tight final
                // circle between buildings); standing inside something never is.
                if (!IsOpenGround(hit.position, padRadius, attempt < PlaceAttempts * 3 / 4 ? Clearance : 0.1f)) continue;
                if (haveAnchor && !(NavMesh.CalculatePath(anchor.position, hit.position, NavMesh.AllAreas, _path)
                                    && _path.status == NavMeshPathStatus.PathComplete)) continue;

                var wanted = attempt < PlaceAttempts / 2 ? spacing : 2f;
                var crowded = false;
                for (var i = 0; i < pads.Length && !crowded; i++)
                {
                    if (i == index || !pads[i].Active) continue;
                    var gap = pads[i].Position - hit.position;
                    gap.y = 0f;
                    crowded = gap.sqrMagnitude < wanted * wanted;
                }
                if (crowded) continue;

                position = hit.position;
                return true;
            }
            return false;
        }

        /// <summary>Also used by <see cref="LootDirector"/> for the chests.</summary>
        internal static bool IsOpenGround(Vector3 point, float padRadius, float clearance)
        {
            if (NavMesh.FindClosestEdge(point, out var edge, NavMesh.AllAreas) && edge.distance < padRadius + clearance) return false;
            var half = new Vector3(padRadius, (ClearTo - ClearFrom) * 0.5f, padRadius);
            var middle = point + Vector3.up * ((ClearFrom + ClearTo) * 0.5f);
            return !Physics.CheckBox(middle, half, Quaternion.identity, PhysicsLayers.Solid, QueryTriggerInteraction.Ignore);
        }

        // ---- Between rolls -----------------------------------------------------------------------

        private static void Collect(MatchState state, IReadOnlyList<PlayerAvatar> participants)
        {
            var config = state.Config;
            if (config == null) return;

            for (var i = 0; i < PowerUps.MaxPads; i++)
            {
                var pad = state.GetPad(i);
                if (!pad.Available) continue;

                // Two on the pad in the same frame: the one nearer its middle gets it.
                PlayerAvatar taker = null;
                var best = float.MaxValue;
                foreach (var p in participants)
                {
                    if (p == null || !p.IsSpawned || !p.IsAlive.Value) continue;
                    if (!PowerUps.CanCollect(pad.Kind, p.Power, p.Health.Value, PlayerAvatar.MaxHealth)) continue;
                    var position = p.transform.position;
                    if (!PowerUps.IsOn(position, pad.Position, config.PadRadius)) continue;
                    var flat = position - pad.Position;
                    flat.y = 0f;
                    if (flat.sqrMagnitude >= best) continue;
                    best = flat.sqrMagnitude;
                    taker = p;
                }
                if (taker == null) continue;

                // Shield points before the kind: peers react to the kind.
                if (pad.Kind == PowerUpKind.Heal)
                {
                    taker.Health.Value = PlayerAvatar.MaxHealth;
                }
                else
                {
                    // Whatever was held is given up; a shield's points go with it.
                    var shield = pad.Kind == PowerUpKind.Shield ? config.ShieldPoints : 0;
                    if (taker.Shield.Value != shield) taker.Shield.Value = shield;
                    taker.PowerUp.Value = (byte)pad.Kind;
                }
                pad.Taken = true;
                state.SetPad(i, pad);
                Debug.Log($"[PowerUp] {taker.DisplayName} took {PowerUps.Name(pad.Kind)}");
            }
        }
    }
}
