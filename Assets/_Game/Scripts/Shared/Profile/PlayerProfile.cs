using System;

namespace Game.Shared
{
    /// <summary>
    /// A player's permanent record as the server reports it (GAME_DESIGN.md §4.7): what they can
    /// spend, what they have earned in all (the leaderboard ranks by this, so spending costs no
    /// rank) and the skins they own. Sent as JSON; the field names are the wire format.
    /// </summary>
    [Serializable]
    public sealed class PlayerProfile
    {
        public string id;
        public string name;
        /// <summary>Cash to spend.</summary>
        public int balance;
        /// <summary>Cash banked over all matches; never goes down.</summary>
        public int earned;
        /// <summary>Place on the leaderboard, 1 = top. 0 = has not earned anything yet.</summary>
        public int rank;
        /// <summary>Outfit indices bought (the free ones are not listed).</summary>
        public int[] skins = Array.Empty<int>();
        /// <summary>Set instead of the rest when a request could not be served.</summary>
        public string error;

        public bool Owns(int skin)
        {
            if (SkinShop.IsFree(skin)) return true;
            if (skins == null) return false;
            foreach (var owned in skins)
                if (owned == skin) return true;
            return false;
        }
    }

    [Serializable]
    public sealed class LeaderboardEntry
    {
        public string name;
        public int earned;
        /// <summary>The first four digits of the player's id: enough for a client to pick out its own row, names being free to repeat.</summary>
        public string tag;
    }

    [Serializable]
    public sealed class Leaderboard
    {
        public LeaderboardEntry[] entries = Array.Empty<LeaderboardEntry>();
    }

    /// <summary>What each outfit of the <see cref="OutfitCatalog"/> costs, by its index. The server charges by the same table.</summary>
    public static class SkinShop
    {
        /// <summary>
        /// The first two outfits (a man and a woman) are free; the rest are bought with banked
        /// cash, the first few for little. In the catalog's order (Game.Editor.OutfitSetup).
        /// </summary>
        private static readonly int[] Prices =
        {
            0, 0,                           // Islander, Tourist
            200, 300, 400, 500,             // Beach Bum, Outlaw, Captain, Biker
            700, 900, 1200, 1500,           // Villager, Crew, Rider, Ghillie
            1800, 2200, 2500, 3000,         // Ninja, Assassin, Jester, Samurai
            3500, 4000, 4500, 5000,         // Astronaut, Mummy, King, Anubis
            7000, 7000,                     // Clown, Harlequin
        };

        public static int Price(int skin) => skin < 0 ? 0 : Prices[Math.Min(skin, Prices.Length - 1)];
        public static bool IsFree(int skin) => Price(skin) == 0;
    }

    /// <summary>
    /// How the menu reaches the wallets. On the public server it is HTTP (Game.Server's
    /// WalletHttp, behind Caddy under /api/). In the editor there is no server while the menu is
    /// up, so Game.Server (which is compiled into the editor) answers directly through
    /// <see cref="Local"/>, from the same handler.
    /// </summary>
    public static class ProfileGateway
    {
        public const ushort DefaultApiPort = 7778;
        public const string ProfilePath = "/api/profile";
        public const string LeaderboardPath = "/api/leaderboard";
        public const string BuyPath = "/api/buy";

        /// <summary>Path and query in, JSON out. Assigned by Game.Server where it exists.</summary>
        public static Func<string, string> Local;

        /// <summary>A player id is 32 hex digits (a GUID without dashes). Anything else is refused.</summary>
        public static bool IsValidId(string id)
        {
            if (id == null || id.Length != 32) return false;
            foreach (var c in id)
                if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        /// <summary>The id as the two numbers that go over the game connection (no strings in RPCs).</summary>
        public static bool TrySplitId(string id, out ulong high, out ulong low)
        {
            high = low = 0;
            return IsValidId(id)
                   && ulong.TryParse(id.Substring(0, 16), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out high)
                   && ulong.TryParse(id.Substring(16, 16), System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out low);
        }

        public static string JoinId(ulong high, ulong low) => high.ToString("x16") + low.ToString("x16");
    }
}
