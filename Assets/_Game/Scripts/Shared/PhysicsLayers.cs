namespace Game.Shared
{
    /// <summary>
    /// The one physics layer the game sets apart. Everything solid (the map, players, chests) is
    /// on Default; the limbs of a dead player's ragdoll (Game.Client's PlayerRagdoll) are on
    /// <see cref="Ragdoll"/>, so a body lies on the ground without stopping shots, sight lines
    /// or pad placement. On a host the ragdolls share the physics world with the server's
    /// queries, so every such query uses <see cref="Solid"/> and not ~0.
    /// </summary>
    public static class PhysicsLayers
    {
        /// <summary>Named "Ragdoll" in the project's Tags and Layers.</summary>
        public const int Ragdoll = 8;

        /// <summary>
        /// Named "HitBox" in the project's Tags and Layers: the capsule shots are judged against
        /// (the Player prefab's "HitBox" child), a little larger than the body. It is part of
        /// <see cref="Solid"/>; the players' CharacterControllers ignore it, so it takes up no
        /// room when walking.
        /// </summary>
        public const int HitBox = 9;

        /// <summary>Layer mask for shots, sight lines and placement checks: everything but the ragdolls.</summary>
        public const int Solid = ~(1 << Ragdoll);
    }
}
