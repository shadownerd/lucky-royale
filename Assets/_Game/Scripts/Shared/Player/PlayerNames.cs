using System.Collections.Generic;

namespace Game.Shared
{
    /// <summary>
    /// The nicknames players and bots go by (GAME_DESIGN.md §6). Humans and bots draw from the
    /// same list, so a lobby filled with bots does not read as one. Only the index goes over
    /// the wire (<see cref="PlayerAvatar.NameIndex"/>): replicated strings broke the IL2CPP
    /// server build once (see <see cref="MatchState"/>).
    ///
    /// The order is part of the protocol: appending is fine, reordering or removing needs a
    /// <see cref="NetProtocol.Version"/> bump.
    /// </summary>
    public static class PlayerNames
    {
        /// <summary>Index 0 means "no name yet".</summary>
        public const int None = 0;

        private static readonly string[] Names =
        {
            "",
            "Mango", "Dusty", "Pixel", "Noodle", "Biscuit", "Rocket", "Waffle", "Ziggy",
            "Pepper", "Bandit", "Comet", "Tofu", "Maverick", "Pickle", "Echo", "Juno",
            "Rusty", "Koala", "Blitz", "Nacho", "Sunny", "Ghost", "Marble", "Otter",
            "Viper", "Peanut", "Turbo", "Luna", "Gizmo", "Cricket", "Bolt", "Mochi",
            "Ranger", "Pudding", "Ace", "Fig", "Storm", "Taco", "Whiskey", "Jinx",
            "Bruno", "Kiwi", "Moose", "Nova", "Scout", "Dizzy", "Flint", "Olive",
            "Rex", "Sprout", "Tango", "Velvet", "Yeti", "Zorro", "Dash", "Cosmo",
            "Banjo", "Clover", "Havoc", "Indy", "Lucky Lou", "Sixer", "Snake Eyes", "Boxcar",
        };

        /// <summary>How many real names there are; valid indices are 1..Count.</summary>
        public static int Count => Names.Length - 1;

        /// <summary>The name for an index, or null when it is <see cref="None"/> or out of range.</summary>
        public static string Get(int index) => index > 0 && index < Names.Length ? Names[index] : null;

        /// <summary>
        /// A random name nobody in <paramref name="used"/> has. If every name is taken (more
        /// players than names), any name: a duplicate is better than nothing.
        /// </summary>
        public static int PickUnused(ICollection<int> used, System.Random rng)
        {
            var free = new List<int>(Count);
            for (var i = 1; i <= Count; i++)
                if (used == null || !used.Contains(i)) free.Add(i);
            return free.Count > 0 ? free[rng.Next(free.Count)] : 1 + rng.Next(Count);
        }
    }
}
