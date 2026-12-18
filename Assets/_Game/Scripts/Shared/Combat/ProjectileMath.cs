using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// Closed-form projectile flight shared by server (authoritative hits) and clients
    /// (visuals). Because position is a pure function of time since the server fire time,
    /// every peer draws the projectile in the same place without per-frame network traffic.
    /// </summary>
    public static class ProjectileMath
    {
        /// <summary>Launch velocity for an aim direction (flattened) and a weapon.</summary>
        public static Vector3 LaunchVelocity(Vector3 aimDirection, float speed, float launchAngleDegrees)
        {
            aimDirection.y = 0f;
            if (aimDirection.sqrMagnitude < 1e-6f) aimDirection = Vector3.forward;
            aimDirection.Normalize();

            var angle = launchAngleDegrees * Mathf.Deg2Rad;
            return (aimDirection * Mathf.Cos(angle) + Vector3.up * Mathf.Sin(angle)) * speed;
        }

        public static Vector3 LaunchVelocity(Vector3 aimDirection, WeaponDefinition weapon) =>
            LaunchVelocity(aimDirection, weapon.Speed, weapon.LaunchAngle);

        /// <summary>
        /// Aim direction of pellet <paramref name="index"/> of a shot: the flat aim turned by a
        /// pseudo-random yaw within ±half the spread. A pure function of the shot id, so the
        /// shooter, the server and every other client fan a shotgun blast out the same way
        /// without sending the pellets.
        /// </summary>
        public static Vector3 SpreadDirection(Vector3 aimDirection, float spreadDegrees, ushort shotId, int index)
        {
            aimDirection.y = 0f;
            if (aimDirection.sqrMagnitude < 1e-6f) aimDirection = Vector3.forward;
            aimDirection.Normalize();
            if (spreadDegrees <= 0f) return aimDirection;

            // Integer hash → [0, 1). Same result on every platform.
            unchecked
            {
                var h = (uint)(shotId + index) * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                var unit = (h & 0xFFFFFF) / 16777216f;
                var yaw = (unit - 0.5f) * spreadDegrees * Mathf.Deg2Rad;
                var cos = Mathf.Cos(yaw);
                var sin = Mathf.Sin(yaw);
                return new Vector3(aimDirection.x * cos + aimDirection.z * sin, 0f, aimDirection.z * cos - aimDirection.x * sin);
            }
        }

        /// <summary>Position <paramref name="t"/> seconds after launch.</summary>
        public static Vector3 PositionAt(Vector3 origin, Vector3 velocity, float gravity, float t)
        {
            if (t < 0f) t = 0f;
            return origin + velocity * t + Vector3.down * (0.5f * gravity * t * t);
        }
    }
}
