using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// Hand-off points from Shared RPC bodies into Game.Server (TECHNICAL_DESIGN.md §3,
    /// pattern b). Game.Server assigns these at startup; in a client build they stay null
    /// and the server-bound RPC bodies never run anyway.
    /// </summary>
    public static class ServerHooks
    {
        /// <param name="shooter">Avatar that fired.</param>
        /// <param name="shotId">Shooter-local id, echoed back so clients can match their predicted visual.</param>
        /// <param name="weaponId">Weapon the client believed it held (dropped if it no longer does).</param>
        /// <param name="origin">Muzzle position the client used.</param>
        /// <param name="aimDirection">Flat aim direction; the weapon's launch angle is applied on top.</param>
        /// <param name="fireTime">Client's estimate of server time when it fired.</param>
        public delegate void FireHandler(PlayerAvatar shooter, ushort shotId, byte weaponId, Vector3 origin, Vector3 aimDirection, double fireTime);

        public static FireHandler Fire;

        /// <summary>A player asked for a lucky number (1–6) in the warm-up pen.</summary>
        public delegate void LuckyNumberHandler(PlayerAvatar avatar, byte number);

        public static LuckyNumberHandler LuckyNumberPicked;

        /// <summary>
        /// A player pressed (<paramref name="begin"/>) or let go of "open" (GAME_DESIGN.md §4.6). On a
        /// press the server looks for a closed chest within reach and starts the opening.
        /// </summary>
        public delegate void OpenChestHandler(PlayerAvatar avatar, bool begin);

        public static OpenChestHandler OpenChest;

        /// <summary>A client said which player it is (GAME_DESIGN.md §4.7): its id as two numbers, and the name it typed (cleaned; empty for none).</summary>
        public delegate void IdentifyHandler(PlayerAvatar avatar, ulong high, ulong low, string typedName);

        public static IdentifyHandler Identify;
    }
}
