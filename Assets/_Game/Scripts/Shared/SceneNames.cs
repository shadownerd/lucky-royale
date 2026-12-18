namespace Game.Shared
{
    /// <summary>
    /// The two scenes. Menu is first in the client's build list; Main holds the NetworkManager,
    /// the arena and the pen. The dedicated server only ever runs Main.
    /// </summary>
    public static class SceneNames
    {
        public const string Menu = "Menu";
        public const string Main = "Main";
        /// <summary>Editor only, in no build: the weapon test range (Game.Dev's WeaponTestRange).</summary>
        public const string WeaponTest = "WeaponTest";
        /// <summary>Editor only, in no build: the trailer's staged shots (Game.Trailer, built by Game.Editor.TrailerSetup).</summary>
        public const string Trailer = "Trailer";
    }
}
