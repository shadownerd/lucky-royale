using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>One step of the safe zone: wait, then shrink to a new radius.</summary>
    [Serializable]
    public struct CirclePhase
    {
        [Tooltip("Seconds the circle stays as it is before this shrink starts.")]
        [Min(0f)] public float HoldSeconds;
        [Tooltip("Seconds the shrink takes.")]
        [Min(0f)] public float ShrinkSeconds;
        [Tooltip("Radius in metres at the end of the shrink.")]
        [Min(0f)] public float Radius;

        public CirclePhase(float holdSeconds, float shrinkSeconds, float radius)
        {
            HoldSeconds = holdSeconds;
            ShrinkSeconds = shrinkSeconds;
            Radius = radius;
        }
    }

    /// <summary>What the circle is doing at a moment in time, for the HUD.</summary>
    public struct CircleStatus
    {
        public float Radius;
        /// <summary>True while the wall is moving.</summary>
        public bool Shrinking;
        /// <summary>Seconds until the current hold or shrink ends. 0 once the schedule is finished.</summary>
        public float SecondsLeft;
        /// <summary>Radius the circle is heading for (equal to Radius when finished).</summary>
        public float TargetRadius;
        public bool Finished;
    }

    /// <summary>
    /// The shrinking safe zone as a pure function of time since the match started
    /// (GAME_DESIGN.md §5, TECHNICAL_DESIGN.md §5.5). The server replicates only the centre and
    /// the start time; every peer evaluates the same schedule from the same config, so the wall
    /// the client draws and the damage the server deals come from one formula.
    /// </summary>
    public static class CircleSchedule
    {
        public static float TotalSeconds(IReadOnlyList<CirclePhase> phases)
        {
            var total = 0f;
            if (phases != null)
                foreach (var p in phases) total += Mathf.Max(0f, p.HoldSeconds) + Mathf.Max(0f, p.ShrinkSeconds);
            return total;
        }

        public static CircleStatus Evaluate(IReadOnlyList<CirclePhase> phases, float startRadius, float t)
        {
            var radius = startRadius;
            if (phases != null)
            {
                foreach (var p in phases)
                {
                    var hold = Mathf.Max(0f, p.HoldSeconds);
                    var shrink = Mathf.Max(0f, p.ShrinkSeconds);
                    // A schedule can only close in: a phase asking for a bigger circle holds instead.
                    var target = Mathf.Min(radius, Mathf.Max(0f, p.Radius));

                    if (t < hold)
                        return new CircleStatus { Radius = radius, Shrinking = false, SecondsLeft = hold - t, TargetRadius = target };
                    t -= hold;

                    if (t < shrink)
                        return new CircleStatus { Radius = Mathf.Lerp(radius, target, t / shrink), Shrinking = true, SecondsLeft = shrink - t, TargetRadius = target };
                    t -= shrink;

                    radius = target;
                }
            }
            return new CircleStatus { Radius = radius, Shrinking = false, SecondsLeft = 0f, TargetRadius = radius, Finished = true };
        }

        /// <summary>
        /// How far the circle has closed, as a count: the number of shrinks that have started
        /// (0 during the first hold, up to the number of phases). Chests pay by it.
        /// </summary>
        public static int Stage(IReadOnlyList<CirclePhase> phases, float t)
        {
            var stage = 0;
            if (phases == null) return stage;
            foreach (var p in phases)
            {
                t -= Mathf.Max(0f, p.HoldSeconds);
                if (t < 0f) break;
                stage++;
                t -= Mathf.Max(0f, p.ShrinkSeconds);
            }
            return stage;
        }

        public static float RadiusAt(IReadOnlyList<CirclePhase> phases, float startRadius, float t) =>
            Evaluate(phases, startRadius, t).Radius;

        /// <summary>Flat distance check: height never matters to the circle.</summary>
        public static bool IsOutside(Vector3 position, Vector3 centre, float radius)
        {
            var dx = position.x - centre.x;
            var dz = position.z - centre.z;
            return dx * dx + dz * dz > radius * radius;
        }
    }
}
