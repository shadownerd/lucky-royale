using System;
using System.Collections;
using Game.Shared;
using UnityEngine;
using UnityEngine.Networking;

namespace Game.Client
{
    /// <summary>
    /// The menu's line to the wallets (GAME_DESIGN.md §4.7): who this player is, what they have,
    /// the leaderboard, buying a skin. Lives on the <see cref="MenuController"/>'s object; what it
    /// last heard is kept in statics, so the menu shows it at once when it comes back after a match.
    ///
    /// The player is a random id made on first run and kept in PlayerPrefs (in a browser: that
    /// site's storage, so clearing site data starts a new player). It is all the server knows
    /// them by; there are no accounts.
    ///
    /// Requests go over HTTP to the game server (Game.Server's WalletService, /api/ behind
    /// Caddy). In the editor no server runs while the menu is up, so the same handler is called
    /// directly (<see cref="ProfileGateway.Local"/>): the editor has its own wallets file.
    /// </summary>
    public sealed class ProfileClient : MonoBehaviour
    {
        private const string IdKey = "player_id";
        private const int TimeoutSeconds = 8;

        public static ProfileClient Instance { get; private set; }
        /// <summary>The last profile the server sent, or null if it never answered.</summary>
        public static PlayerProfile Profile { get; private set; }
        public static Leaderboard Board { get; private set; }
        /// <summary>The profile or the leaderboard changed.</summary>
        public static event Action Changed;

        /// <summary>This player's id: 32 hex digits, made on first use.</summary>
        public static string PlayerId
        {
            get
            {
                var id = PlayerPrefs.GetString(IdKey, "");
                if (ProfileGateway.IsValidId(id)) return id;
                id = Guid.NewGuid().ToString("N");
                PlayerPrefs.SetString(IdKey, id);
                PlayerPrefs.Save();
                return id;
            }
        }

        private const string NameKey = "player_name";

        /// <summary>The name this player typed for themselves (cleaned), or empty if they have not been asked yet.</summary>
        public static string PlayerName
        {
            get => PlayerNameRules.Clean(PlayerPrefs.GetString(NameKey, ""));
            set
            {
                PlayerPrefs.SetString(NameKey, PlayerNameRules.Clean(value));
                PlayerPrefs.Save();
                // The menu's card shows the name.
                Changed?.Invoke();
            }
        }

        private void Awake() => Instance = this;

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start() => Refresh();

        /// <summary>Ask again for the profile and the leaderboard.</summary>
        public void Refresh()
        {
            StartCoroutine(Send($"{ProfileGateway.ProfilePath}?id={PlayerId}", false, json =>
            {
                var profile = Parse<PlayerProfile>(json);
                if (profile == null || !string.IsNullOrEmpty(profile.error)) return;
                Profile = profile;
                Changed?.Invoke();
            }));
            StartCoroutine(Send(ProfileGateway.LeaderboardPath, false, json =>
            {
                var board = Parse<Leaderboard>(json);
                if (board == null) return;
                Board = board;
                Changed?.Invoke();
            }));
        }

        /// <summary>Buy a skin. <paramref name="done"/> gets null when it worked, or why it did not.</summary>
        public void Buy(int skin, Action<string> done)
        {
            StartCoroutine(Send($"{ProfileGateway.BuyPath}?id={PlayerId}&skin={skin}", true, json =>
            {
                var profile = Parse<PlayerProfile>(json);
                if (profile == null) { done?.Invoke("The server did not answer."); return; }
                if (!string.IsNullOrEmpty(profile.error)) { done?.Invoke(profile.error); return; }
                Profile = profile;
                Changed?.Invoke();
                done?.Invoke(null);
            }));
        }

        private static T Parse<T>(string json) where T : class
        {
            if (string.IsNullOrEmpty(json)) return null;
            try { return JsonUtility.FromJson<T>(json); }
            catch { return null; }
        }

        /// <summary>One request; <paramref name="onJson"/> gets the answer, or null if there was none.</summary>
        private IEnumerator Send(string pathAndQuery, bool post, Action<string> onJson)
        {
#if UNITY_EDITOR
            if (ProfileGateway.Local != null)
            {
                yield return null;
                onJson(ProfileGateway.Local(pathAndQuery));
                yield break;
            }
#endif
            // The server's address comes with Main, which the menu loads underneath itself a frame or two in.
            var waited = 0f;
            while (NetworkBootstrap.Instance == null && waited < 5f)
            {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            var url = BaseUrl() + pathAndQuery;
            using var request = post ? UnityWebRequest.PostWwwForm(url, "") : UnityWebRequest.Get(url);
            request.timeout = TimeoutSeconds;
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[Client] Wallet request {pathAndQuery.Split('?')[0]} failed: {request.error}");
                onJson(null);
                yield break;
            }
            onJson(request.downloadHandler.text);
        }

        /// <summary>
        /// Where the wallet requests go: the game server's host, through Caddy (https, /api/) when
        /// the connection profile is the encrypted one, else straight to the wallet port. A page
        /// served from this machine (local multi-client tests) talks to this machine.
        /// </summary>
        private static string BaseUrl()
        {
            var page = Application.absoluteURL;
            if (!string.IsNullOrEmpty(page) && (page.StartsWith("http://localhost") || page.StartsWith("http://127.0.0.1")))
                return $"http://127.0.0.1:{ProfileGateway.DefaultApiPort}";
            var profile = NetworkBootstrap.Instance != null ? NetworkBootstrap.Instance.DefaultProfile : null;
            if (profile == null) return $"http://127.0.0.1:{ProfileGateway.DefaultApiPort}";
            return profile.UseEncryption ? $"https://{profile.Address}" : $"http://{profile.Address}:{ProfileGateway.DefaultApiPort}";
        }
    }
}
