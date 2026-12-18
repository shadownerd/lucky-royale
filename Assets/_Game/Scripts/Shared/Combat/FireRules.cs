namespace Game.Shared
{
    /// <summary>
    /// Pure server-side checks for a fire request (TECHNICAL_DESIGN.md §5.4). No Unity
    /// dependencies beyond plain numbers so they are unit-tested in EditMode.
    /// </summary>
    public static class FireRules
    {
        /// <summary>
        /// Shots may arrive up to this fraction of an interval early. RPCs bunch up in
        /// transit, so a strict check would drop honest shots.
        /// </summary>
        public const float CooldownTolerance = 0.25f;

        /// <summary>
        /// How far (metres) the reported muzzle may be from where the server thinks the
        /// shooter is. The server sees an interpolated, slightly old position.
        /// </summary>
        public const float MaxOriginOffset = 3f;

        /// <summary>
        /// Furthest the server will rewind a shot to the shooter's reported fire time.
        /// Covers ordinary latency without letting a client fire into the past.
        /// </summary>
        public const double MaxRewindSeconds = 0.25;

        public static bool CooldownElapsed(double lastFireTime, double now, float fireInterval)
        {
            if (double.IsNegativeInfinity(lastFireTime)) return true;
            return now - lastFireTime >= fireInterval * (1f - CooldownTolerance);
        }

        public static bool OriginPlausible(float sqrDistanceFromShooter) =>
            sqrDistanceFromShooter <= MaxOriginOffset * MaxOriginOffset;

        /// <summary>The fire time the server uses: the client's claim, kept within [now - rewind, now].</summary>
        public static double ClampFireTime(double reported, double now)
        {
            if (double.IsNaN(reported) || reported > now) return now;
            var earliest = now - MaxRewindSeconds;
            return reported < earliest ? earliest : reported;
        }

        /// <summary>Linear falloff: full at the centre, zero at the edge.</summary>
        public static int SplashDamage(int maxDamage, float distance, float radius)
        {
            if (radius <= 0f || distance >= radius || maxDamage <= 0) return 0;
            var scaled = maxDamage * (1f - distance / radius);
            return scaled < 1f ? 1 : (int)(scaled + 0.5f);
        }

        /// <summary>New health after a hit, never below zero.</summary>
        public static int ApplyDamage(int health, int damage) => damage >= health ? 0 : health - damage;
    }
}
