using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// Layout shared by the scene builder, the server and the clients: a square map at the
    /// origin, fenced all round, and a separate fenced warm-up pen outside it to the south
    /// (GAME_DESIGN.md §5). Players only move between the two by being teleported. The land's
    /// surface is y = 0.
    /// </summary>
    public static class PlayArea
    {
        /// <summary>
        /// Half the map's side. 60 = 120 × 120 m, the meadow (2026-11-12); the town maps were 100.
        /// After changing: rebuild the scene and scale the circle in MatchConfig.
        /// </summary>
        public const float ArenaHalfExtent = 60f;

        public const float PenHalfExtent = 5f;

        /// <summary>South of the map's edge, in a clearing in the trees.</summary>
        public static readonly Vector3 PenCenter = new(-30f, 0f, -(ArenaHalfExtent + 12f));

        /// <summary>
        /// Open ground that everything playable connects to: the middle of the meadow, which the
        /// map builder keeps free of cover. Spawn points and the NavMesh checks only accept ground
        /// with a path to here.
        /// </summary>
        public static readonly Vector3 SpawnAnchor = Vector3.zero;

        /// <summary>
        /// Play is on street level only: ground between these heights. The NavMesh is baked for
        /// this band alone, so water, shores, roofs, upper floors and ramps are not on it.
        /// The mansion's terrace (about 1 m) is inside the band.
        /// </summary>
        public const float MinGroundY = -0.8f;
        public const float MaxGroundY = 1.7f;

        /// <summary>
        /// Holds a walker on the NavMesh, which is the street-level ground: returns how much of
        /// the horizontal <paramref name="step"/> from <paramref name="position"/> can be taken,
        /// sliding along the edge where it is cut short. Used by the owner of every avatar, human
        /// or bot, before it moves. Somebody who is not on the NavMesh at all (never the case in
        /// play) is left alone rather than frozen.
        /// </summary>
        public static Vector3 StepOnGround(Vector3 position, Vector3 step)
        {
            step.y = 0f;
            if (step.sqrMagnitude < 1e-10f) return step;
            if (!UnityEngine.AI.NavMesh.SamplePosition(position, out var from, 1.5f, UnityEngine.AI.NavMesh.AllAreas)) return step;

            var start = from.position;
            var end = start + step;
            if (UnityEngine.AI.NavMesh.Raycast(start, end, out var hit, UnityEngine.AI.NavMesh.AllAreas))
            {
                // Stopped at an edge: spend the rest of the step along it.
                var rest = end - hit.position; rest.y = 0f;
                var normal = hit.normal; normal.y = 0f;
                var slide = normal.sqrMagnitude > 1e-6f ? rest - Vector3.Dot(rest, normal.normalized) * normal.normalized : Vector3.zero;
                // Start the slide a hair back from the edge, or it reports a hit at once.
                var back = hit.position - step.normalized * Mathf.Min(0.02f, hit.distance);
                end = back;
                if (slide.sqrMagnitude > 1e-8f)
                    end = UnityEngine.AI.NavMesh.Raycast(back, back + slide, out var second, UnityEngine.AI.NavMesh.AllAreas) ? second.position : back + slide;
            }

            var allowed = end - position;
            allowed.y = 0f;
            // Never more than was asked for (the pull back onto the mesh included).
            return Vector3.ClampMagnitude(allowed, step.magnitude);
        }

        /// <summary>Below this height a player has fallen out of the world.</summary>
        public const float KillPlaneY = -10f;

        /// <summary>A random standing point inside the pen, away from the fence.</summary>
        public static Vector3 RandomPenPoint(System.Random rng)
        {
            var inner = PenHalfExtent - 1f;
            var x = (float)(rng.NextDouble() * 2.0 - 1.0) * inner;
            var z = (float)(rng.NextDouble() * 2.0 - 1.0) * inner;
            return PenCenter + new Vector3(x, 0f, z);
        }

        /// <summary>A random point inside the arena, at least <paramref name="margin"/> from the walls.</summary>
        public static Vector3 RandomArenaPoint(System.Random rng, float margin = 2f)
        {
            var inner = ArenaHalfExtent - margin;
            var x = (float)(rng.NextDouble() * 2.0 - 1.0) * inner;
            var z = (float)(rng.NextDouble() * 2.0 - 1.0) * inner;
            return new Vector3(x, 0f, z);
        }

        public static bool IsInArena(Vector3 p) =>
            Mathf.Abs(p.x) <= ArenaHalfExtent && Mathf.Abs(p.z) <= ArenaHalfExtent;

        public static bool IsInPen(Vector3 p) =>
            Mathf.Abs(p.x - PenCenter.x) <= PenHalfExtent && Mathf.Abs(p.z - PenCenter.z) <= PenHalfExtent;
    }
}
