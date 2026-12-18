using System.Collections.Generic;
using UnityEngine;

namespace Game.Shared
{
    public enum MatchPhase : byte
    {
        /// <summary>Nobody is waiting for a match (no human, or only the moment between rounds).</summary>
        Warmup,
        /// <summary>
        /// The lobby: at least one human waiting, bots joining one by one; the match starts at
        /// <see cref="MatchState.PhaseEndsAt"/>. Clients show it on the menu street.
        /// </summary>
        Countdown,
        /// <summary>Bots filled, everyone in the arena, one life.</summary>
        InMatch,
        /// <summary>Winner shown; back to Warmup at <see cref="MatchState.PhaseEndsAt"/>.</summary>
        Results,
    }

    /// <summary>
    /// Pure numbers and rules for the round loop (TECHNICAL_DESIGN.md §5.1). The tunable ones
    /// (countdown, circle) live in <see cref="MatchConfig"/>; these are the fixed ones.
    /// </summary>
    public static class MatchRules
    {
        public const float ResultsSeconds = 8f;

        /// <summary>
        /// Seconds from the first human arriving to the match starting: <paramref name="baseSeconds"/>
        /// alone, <paramref name="perExtraHuman"/> less for each further human, never below
        /// <paramref name="minSeconds"/>; a full lobby starts after <paramref name="fullSeconds"/>.
        /// </summary>
        public static float CountdownSeconds(int humans, int maxPlayers, float baseSeconds, float perExtraHuman, float minSeconds, float fullSeconds)
        {
            if (humans <= 0) return baseSeconds;
            if (humans >= maxPlayers) return fullSeconds;
            var seconds = baseSeconds - perExtraHuman * (humans - 1);
            return seconds < minSeconds ? minSeconds : seconds;
        }

        /// <summary>
        /// Place a player finishes in when they are eliminated: with <paramref name="aliveAfter"/>
        /// players still standing, they are one behind them. The winner is 1.
        /// </summary>
        public static int Placement(int aliveAfter) => aliveAfter + 1;
        /// <summary>Hard cap so stuck bots can never stall the loop (§5.1).</summary>
        public const float TimeCapSeconds = 240f; // 120 until the 200 m map (2026-11-10)

        /// <summary>A ring at three quarters of the way to the arena wall. Players spawned on it until 2026-11-13; the scene builder still checks it.</summary>
        public const float SpawnRingRadius = PlayArea.ArenaHalfExtent * 0.75f;

        /// <summary>Players start this far inside the map's fence, spread along it (<see cref="EdgePoints"/>).</summary>
        public const float SpawnEdgeInset = 6f;
        /// <summary>A start point outside the first circle is pulled this far inside its wall.</summary>
        public const float SpawnCircleMargin = 6f;

        /// <summary>
        /// Points evenly spaced along the edge of a square of half-side <paramref name="half"/>
        /// round the origin, at ground height: everyone starts at the rim of the map, as far from
        /// their neighbours as the rim allows. <paramref name="startFraction"/> (0 to 1) turns the
        /// whole set round the square, so the corners are not always taken.
        /// </summary>
        public static List<Vector3> EdgePoints(int count, float half, float startFraction = 0f)
        {
            var points = new List<Vector3>(Mathf.Max(0, count));
            if (count <= 0) return points;
            var side = half * 2f;
            for (var i = 0; i < count; i++)
            {
                // Distance walked round the square from its south-west corner, anticlockwise.
                var walked = Mathf.Repeat(startFraction + (float)i / count, 1f) * side * 4f;
                var leg = Mathf.Min(3, (int)(walked / side));
                var along = walked - leg * side - half;
                points.Add(leg switch
                {
                    0 => new Vector3(along, 0f, -half),
                    1 => new Vector3(half, 0f, along),
                    2 => new Vector3(-along, 0f, half),
                    _ => new Vector3(-half, 0f, -along),
                });
            }
            return points;
        }

        /// <summary>
        /// A start point no further than <paramref name="radius"/> - <paramref name="margin"/>
        /// from the circle's centre: the circle's centre is random, so a far corner of the map
        /// can lie outside the first wall, and nobody should start a match taking damage.
        /// </summary>
        public static Vector3 InsideCircle(Vector3 point, Vector3 centre, float radius, float margin)
        {
            var flat = new Vector3(point.x - centre.x, 0f, point.z - centre.z);
            var reach = Mathf.Max(0f, radius - margin);
            if (flat.sqrMagnitude <= reach * reach) return point;
            var pulled = centre + flat.normalized * reach;
            return new Vector3(pulled.x, point.y, pulled.z);
        }

        public static int BotsNeeded(int humans, int maxPlayers) =>
            humans >= maxPlayers ? 0 : maxPlayers - humans;

        /// <summary>The lobby is full of bots once this share of the countdown has run; the rest is a full lobby waiting.</summary>
        public const float LobbyFullAt = 0.8f;
        /// <summary>No bot walks in before this share of the countdown, so a player first sees themselves alone.</summary>
        public const float LobbyFirstBotAt = 0.06f;

        /// <summary>
        /// When each bot joins the lobby, as shares of the countdown (ascending): random moments
        /// between <see cref="LobbyFirstBotAt"/> and <see cref="LobbyFullAt"/>, so the lobby fills
        /// the way one with real players would, not on a beat.
        /// </summary>
        public static List<float> LobbyArrivals(int bots, System.Random rng)
        {
            var arrivals = new List<float>(Mathf.Max(0, bots));
            for (var i = 0; i < bots; i++)
                arrivals.Add(LobbyFirstBotAt + (float)rng.NextDouble() * (LobbyFullAt - LobbyFirstBotAt));
            arrivals.Sort();
            return arrivals;
        }

        /// <summary>
        /// How many bots should be standing in the lobby now: those whose moment has come, but
        /// never more than the slots humans leave free. A human who joins a full lobby therefore
        /// pushes a bot out. <paramref name="progress"/> is the share of the countdown that has run.
        /// </summary>
        public static int LobbyBotsWanted(float progress, IReadOnlyList<float> arrivals, int humans, int maxPlayers)
        {
            var arrived = 0;
            if (arrivals != null)
                for (var i = 0; i < arrivals.Count; i++)
                    if (arrivals[i] <= progress) arrived++;
            return Mathf.Clamp(arrived, 0, BotsNeeded(humans, maxPlayers));
        }

        /// <summary>The match is over when at most one participant is left alive.</summary>
        public static bool IsDecided(int aliveParticipants) => aliveParticipants <= 1;

        /// <summary>Evenly spaced points on a ring at ground height, starting at a given angle.</summary>
        public static List<Vector3> RingPoints(int count, float radius, float startDegrees = 0f)
        {
            var points = new List<Vector3>(count);
            if (count <= 0) return points;
            for (var i = 0; i < count; i++)
            {
                var a = (startDegrees + 360f * i / count) * Mathf.Deg2Rad;
                points.Add(new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius));
            }
            return points;
        }
    }
}
