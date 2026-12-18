using UnityEditor;

namespace Game.Trailer.Editor
{
    /// <summary>
    /// Switches for recording the trailer's menu clips by hand. They live in EditorPrefs (this
    /// machine, this editor) and the code they switch is compiled only in the editor, so no build
    /// is affected.
    /// </summary>
    public static class TrailerMenu
    {
        // Game.Client.CharacterScreen reads these; it cannot be referenced from here on the server profile.
        private const string AutoTurnPref = "LuckyNumber.Trailer.AutoTurn";
        private const string AutoTurnRatePref = "LuckyNumber.Trailer.AutoTurnRate";
        private const string AutoTurnItem = "Lucky Number/Trailer/Auto-rotate Character Screen";
        private const string FakeBoardPref = "LuckyNumber.Trailer.FakeBoard";
        private const string FakeBoardItem = "Lucky Number/Trailer/Fake Leaderboard";
        private const string HideHostPref = "LuckyNumber.Trailer.HideHost";
        private const string HideHostItem = "Lucky Number/Trailer/Hide HOST GAME";

        /// <summary>The character on the CHARACTER screen turns by itself, and keeps turning as outfits are picked.</summary>
        [MenuItem(AutoTurnItem)]
        private static void ToggleAutoTurn() => EditorPrefs.SetBool(AutoTurnPref, !EditorPrefs.GetBool(AutoTurnPref, false));

        [MenuItem(AutoTurnItem, true)]
        private static bool ToggleAutoTurnValidate()
        {
            Menu.SetChecked(AutoTurnItem, EditorPrefs.GetBool(AutoTurnPref, false));
            return true;
        }

        /// <summary>The LEADERBOARD page shows a full made-up board with the player third (Game.Client.LeaderboardScreen).</summary>
        [MenuItem(FakeBoardItem)]
        private static void ToggleFakeBoard() => EditorPrefs.SetBool(FakeBoardPref, !EditorPrefs.GetBool(FakeBoardPref, false));

        [MenuItem(FakeBoardItem, true)]
        private static bool ToggleFakeBoardValidate()
        {
            Menu.SetChecked(FakeBoardItem, EditorPrefs.GetBool(FakeBoardPref, false));
            return true;
        }

        /// <summary>The main menu has no HOST GAME button, as in the browser (Game.Client.MenuController). Takes effect when the menu next loads.</summary>
        [MenuItem(HideHostItem)]
        private static void ToggleHideHost() => EditorPrefs.SetBool(HideHostPref, !EditorPrefs.GetBool(HideHostPref, false));

        [MenuItem(HideHostItem, true)]
        private static bool ToggleHideHostValidate()
        {
            Menu.SetChecked(HideHostItem, EditorPrefs.GetBool(HideHostPref, false));
            return true;
        }

        [MenuItem("Lucky Number/Trailer/Auto-rotate Speed/Slow (25° a second)")]
        private static void Slow() => EditorPrefs.SetFloat(AutoTurnRatePref, 25f);

        [MenuItem("Lucky Number/Trailer/Auto-rotate Speed/Normal (40° a second)")]
        private static void Normal() => EditorPrefs.SetFloat(AutoTurnRatePref, 40f);

        [MenuItem("Lucky Number/Trailer/Auto-rotate Speed/Fast (70° a second)")]
        private static void Fast() => EditorPrefs.SetFloat(AutoTurnRatePref, 70f);
    }
}
