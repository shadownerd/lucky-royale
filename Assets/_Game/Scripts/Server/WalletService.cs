using System;
using System.Collections.Generic;
using System.Net;
using System.Text;
using Game.Shared;
using UnityEngine;

namespace Game.Server
{
    /// <summary>
    /// The server's side of permanent money (GAME_DESIGN.md §4.7), in three parts:
    /// - who is who: a client tells the server its player id when it spawns
    ///   (<see cref="ServerHooks.Identify"/>); from then on cash that avatar banks goes to that
    ///   wallet (<see cref="Credit"/>, called by <see cref="LootDirector"/>). With the id comes the
    ///   name the player typed, which goes on the avatar; one who typed none gets back the
    ///   nickname they had last time if nobody else is using it;
    /// - the requests the menu makes (<see cref="Handle"/>): profile, leaderboard, buy a skin;
    /// - the HTTP listener that serves those requests on the public server
    ///   (<see cref="StartHttp"/>; Caddy forwards /api/ to it). In the editor the menu calls
    ///   <see cref="Handle"/> directly through <see cref="ProfileGateway.Local"/>.
    ///
    /// The wallets are in wallets.json in the persistent data folder (-walletFile overrides).
    /// </summary>
    public static class WalletService
    {
        private const int LeaderboardSize = 10;

        private static WalletStore s_Store;
        private static string s_Path;
        private static readonly Dictionary<ulong, string> s_Bound = new();
        private static readonly object s_StoreLock = new();
        private static HttpListener s_Listener;

        public static WalletStore Store
        {
            get
            {
                lock (s_StoreLock) return s_Store ??= new WalletStore(s_Path);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            StopHttp();
            s_Bound.Clear();
            lock (s_StoreLock) s_Store = null;
            // Read here, on the main thread: the HTTP threads may not ask Unity for it.
            s_Path = PathFromArgs(Environment.GetCommandLineArgs()) ?? System.IO.Path.Combine(Application.persistentDataPath, "wallets.json");
            ServerHooks.Identify = OnIdentify;
            ProfileGateway.Local = Handle;
        }

        private static string PathFromArgs(string[] args)
        {
            if (args == null) return null;
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], "-walletFile", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(args[i + 1]))
                    return args[i + 1];
            return null;
        }

        // ---- Who is who ---------------------------------------------------------------------------

        private static void OnIdentify(PlayerAvatar avatar, ulong high, ulong low, string typedName)
        {
            if (avatar == null || !avatar.IsSpawned || avatar.IsBot.Value) return;
            var id = ProfileGateway.JoinId(high, low);
            if (!ProfileGateway.IsValidId(id) || (high == 0 && low == 0)) return;
            s_Bound[avatar.NetworkObjectId] = id;

            // A name the player typed is theirs, as typed: it goes on the avatar and on record.
            if (!string.IsNullOrEmpty(typedName))
            {
                PlayerNameRules.Encode(typedName, out var a, out var b, out var c);
                avatar.NameA.Value = a;
                avatar.NameB.Value = b;
                avatar.NameC.Value = c;
                Store.SetName(id, avatar.NameIndex.Value, avatar.DisplayName, typed: true);
                Debug.Log($"[Wallet] {avatar.DisplayName} is {id.Substring(0, 4)}…");
                return;
            }

            // The nickname from last time, unless somebody here already goes by it.
            var wanted = Store.NameIndexOf(id);
            if (wanted != 0 && wanted != avatar.NameIndex.Value && PlayerNames.Get(wanted) != null && !avatar.InRound.Value)
            {
                var taken = false;
                foreach (var other in PlayerAvatar.All)
                    taken |= other != null && other != avatar && other.IsSpawned && other.NameIndex.Value == wanted;
                if (!taken) avatar.NameIndex.Value = (ushort)wanted;
            }
            Store.SetName(id, avatar.NameIndex.Value, avatar.DisplayName, typed: false);
            Debug.Log($"[Wallet] {avatar.DisplayName} is {id.Substring(0, 4)}…");
        }

        /// <summary>Cash this avatar banked in a match goes to its player's wallet. Nothing happens for bots and for players who never said who they are.</summary>
        public static void Credit(PlayerAvatar avatar, int amount)
        {
            if (avatar == null || amount <= 0) return;
            if (!s_Bound.TryGetValue(avatar.NetworkObjectId, out var id)) return;
            Store.Credit(id, amount);
            Debug.Log($"[Wallet] {avatar.DisplayName} +{amount}");
        }

        public static void Forget(PlayerAvatar avatar)
        {
            if (avatar != null) s_Bound.Remove(avatar.NetworkObjectId);
        }

        // ---- Requests -----------------------------------------------------------------------------

        /// <summary>
        /// Serves one request: "/api/profile?id=…", "/api/leaderboard", "/api/buy?id=…&amp;skin=3".
        /// Always answers with JSON; a request that cannot be served gets {"error": "…"}.
        /// Called from the HTTP threads and, in the editor, from the menu.
        /// </summary>
        public static string Handle(string pathAndQuery)
        {
            try
            {
                var query = new Dictionary<string, string>();
                var path = pathAndQuery ?? "";
                var mark = path.IndexOf('?');
                if (mark >= 0)
                {
                    foreach (var pair in path.Substring(mark + 1).Split('&'))
                    {
                        var eq = pair.IndexOf('=');
                        if (eq > 0) query[pair.Substring(0, eq)] = Uri.UnescapeDataString(pair.Substring(eq + 1));
                    }
                    path = path.Substring(0, mark);
                }
                path = path.TrimEnd('/');
                query.TryGetValue("id", out var id);

                if (path == ProfileGateway.LeaderboardPath) return JsonUtility.ToJson(Store.Top(LeaderboardSize));

                if (path == ProfileGateway.ProfilePath)
                {
                    var profile = Store.Profile(id);
                    return profile != null ? JsonUtility.ToJson(profile) : Error("Unknown player.");
                }

                if (path == ProfileGateway.BuyPath)
                {
                    if (!query.TryGetValue("skin", out var text) || !int.TryParse(text, out var skin) || skin < 0 || skin > byte.MaxValue)
                        return Error("Unknown skin.");
                    var price = SkinShop.Price(skin);
                    var problem = price <= 0 ? "This one is free." : Store.Buy(id, skin, price);
                    if (problem != null) return Error(problem);
                    Debug.Log($"[Wallet] {id.Substring(0, 4)}… bought skin {skin} for {price}");
                    return JsonUtility.ToJson(Store.Profile(id));
                }

                return Error("No such request.");
            }
            catch (Exception e)
            {
                Debug.LogError($"[Wallet] Request '{pathAndQuery}' failed: {e.Message}");
                return Error("The server could not answer.");
            }
        }

        private static string Error(string message) => JsonUtility.ToJson(new PlayerProfile { error = message });

        // ---- HTTP ---------------------------------------------------------------------------------

        /// <summary>Starts answering the menu's requests on a port of its own. Failing to (port in use) costs the menu its numbers, not the game.</summary>
        public static void StartHttp(ushort port)
        {
            if (s_Listener != null) return;
            _ = Store; // loaded here, on the main thread
            try
            {
                var listener = new HttpListener();
                listener.Prefixes.Add($"http://*:{port}/");
                listener.Start();
                s_Listener = listener;
                listener.BeginGetContext(OnContext, listener);
                Debug.Log($"[Wallet] Answering on http://*:{port}{ProfileGateway.ProfilePath} ({Store.Count} wallets in {s_Path})");
            }
            catch (Exception e)
            {
                s_Listener = null;
                Debug.LogWarning($"[Wallet] Could not listen on port {port}: {e.Message}. The menu will show no cash or leaderboard.");
            }
        }

        public static void StopHttp()
        {
            var listener = s_Listener;
            s_Listener = null;
            if (listener == null) return;
            try { listener.Close(); } catch { /* already gone */ }
        }

        private static void OnContext(IAsyncResult result)
        {
            var listener = (HttpListener)result.AsyncState;
            HttpListenerContext context;
            try { context = listener.EndGetContext(result); }
            catch { return; } // closed
            try { if (listener.IsListening) listener.BeginGetContext(OnContext, listener); }
            catch { /* closed between the two */ }

            try
            {
                var response = context.Response;
                // The game page may be served from another origin (itch.io); nothing here is secret beyond the id itself.
                response.AddHeader("Access-Control-Allow-Origin", "*");
                response.AddHeader("Cache-Control", "no-store");
                if (context.Request.HttpMethod == "OPTIONS")
                {
                    response.AddHeader("Access-Control-Allow-Methods", "GET, POST");
                    response.StatusCode = 204;
                    response.Close();
                    return;
                }

                var url = context.Request.Url;
                var path = url != null ? url.PathAndQuery : "";
                // Buying changes something, so it has to be asked for with POST.
                var json = path.StartsWith(ProfileGateway.BuyPath, StringComparison.Ordinal) && context.Request.HttpMethod != "POST"
                    ? Error("Use POST.")
                    : Handle(path);
                var bytes = Encoding.UTF8.GetBytes(json);
                response.ContentType = "application/json";
                response.ContentLength64 = bytes.Length;
                response.OutputStream.Write(bytes, 0, bytes.Length);
                response.Close();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Wallet] HTTP request failed: {e.Message}");
                try { context.Response.Abort(); } catch { /* nothing more to do */ }
            }
        }
    }
}
