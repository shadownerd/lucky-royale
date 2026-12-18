using UnityEngine;

namespace Game.Shared
{
    /// <summary>A launched projectile, as every peer sees it. Position = ProjectileMath.PositionAt(...).</summary>
    public struct ProjectileShot
    {
        public PlayerAvatar Shooter;
        public ushort ShotId;
        public WeaponDefinition Weapon;
        public byte WeaponId;
        public Vector3 Origin;
        public Vector3 AimDirection;
        /// <summary>Server time (NetworkManager.ServerTime.Time) the projectile left the muzzle.</summary>
        public double FireTime;

        public Vector3 Velocity => ProjectileMath.LaunchVelocity(AimDirection, Weapon);
        public Vector3 PositionAt(double serverTime) =>
            ProjectileMath.PositionAt(Origin, Velocity, Weapon.Gravity, (float)(serverTime - FireTime));
    }

    /// <summary>Where and how the server ended a projectile.</summary>
    public struct ProjectileImpact
    {
        public PlayerAvatar Shooter;
        public ushort ShotId;
        public WeaponDefinition Weapon;
        public Vector3 Point;
        public bool HitPlayer;
    }
}
