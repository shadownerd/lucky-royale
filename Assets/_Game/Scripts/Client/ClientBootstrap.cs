using System.Collections;
using Game.Shared;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Client
{
    /// <summary>
    /// Client-only entry point. Created from code (not placed in a scene) so the server build has
    /// no dangling script reference, and kept across scene loads.
    ///
    /// Two scenes (TECHNICAL_DESIGN.md §9.4):
    /// - <b>Menu</b> (first in a player build): this creates a <see cref="MenuController"/>. PLAY
    ///   Main, where the NetworkManager and the map live, is loaded underneath the menu as soon
    ///   as it opens and kept hidden. PLAY and HOST GAME call <see cref="Play"/> /
    ///   <see cref="Host"/>: the menu turns into the lobby on the spot
    ///   (<see cref="LobbyController"/>, no cut, no loading screen, no wait) and the session
    ///   starts in Main. The menu scene is unloaded when the match starts. When the results of a match
    ///   this player took part in are over, or the connection fails or drops, the
    ///   NetworkManager is destroyed and a fresh menu is loaded (with a one-line reason if
    ///   something went wrong).
    /// - <b>Main</b> opened directly (pressing Play on Main.unity in the editor): the old IMGUI
    ///   connect panel, for development. It is never shown in a session that came from the menu.
    /// </summary>
    public sealed class ClientBootstrap : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            // The trailer's staged scene has no game in it: no menu, no session, no HUD, no sound.
            if (SceneManager.GetActiveScene().name == SceneNames.Trailer) return;
            if (FindAnyObjectByType<ClientBootstrap>() != null) return;
            var go = new GameObject("ClientBootstrap");
            DontDestroyOnLoad(go);
            go.AddComponent<ClientBootstrap>();
        }

        public static ClientBootstrap Instance { get; private set; }

        /// <summary>Why the last session ended (shown by the menu), or null.</summary>
        public static string MenuMessage { get; private set; }

        private enum Session { None, Online, Host }

        /// <summary>Seconds to wait for the server before giving up; the transport's own limit is a minute.</summary>
        private const float ConnectTimeout = 12f;


        private string _address = "127.0.0.1";
        private string _port = "7777";
        private bool _tls;
        private bool _autoConnect;
        private NetworkBootstrap _net;

        private Session _pending;       // chosen in the menu, started once Main has loaded
        private bool _fromMenu;         // Main was entered from the menu (no dev panel, failures go back to it)
        private bool _sessionStarted, _wasConnected, _leaving;
        private float _startedAt;
        private bool _gameComponents, _directEntryDone, _urlAutoUsed;
        private bool _loading;          // Main is being loaded underneath the menu
        private bool _playedMatch;      // the local player was in the match that is running or just ended

        private void Awake()
        {
            Instance = this;
            // Sound for the menu and the match alike; it finds its own events.
            gameObject.AddComponent<GameAudio>();
            // The black sheet for menu ↔ match; here so it stays up across the scene load.
            gameObject.AddComponent<ScreenFade>();
            // Esc in a match: volume and LEAVE MATCH.
            gameObject.AddComponent<PauseMenu>();
            // Eliminated, or still standing at the end: the card with your placement and gold.
            gameObject.AddComponent<MatchResultCard>();
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void Start()
        {
            PlayerAvatar.Spawned += OnAvatarSpawned;
            PlayerAvatar.LocalPlayerSpawned += OnLocalPlayerSpawned;
            MatchState.PhaseChanged += OnPhaseChanged;
            EnterScene(SceneManager.GetActiveScene());
        }

        private void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            PlayerAvatar.Spawned -= OnAvatarSpawned;
            PlayerAvatar.LocalPlayerSpawned -= OnLocalPlayerSpawned;
            MatchState.PhaseChanged -= OnPhaseChanged;
            if (Instance == this) Instance = null;
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                EnterScene(scene);
                return;
            }

            // Main arriving underneath the menu (EnterMenu). Nothing of it has been drawn yet.
            if (scene.name != SceneNames.Main || !_loading) return;
            _loading = false;
            // Back from a match the screen is black; the menu fades in now that the stall of loading Main is over.
            ScreenFade.In();
            if (_leaving) return;
            if (MenuController.Instance != null) MenuController.Instance.AttachMain(scene);
            else SceneManager.SetActiveScene(scene);
            EnterMain();
        }

        private void EnterScene(Scene scene)
        {
            if (scene.name == SceneNames.WeaponTest)
            {
                // The weapon test range runs its own bare host (Game.Dev's WeaponTestRange): no
                // menu, no HUD, no match. Avatars still get their views below; shots are drawn here.
                if (!TryGetComponent<ProjectileEffects>(out _)) gameObject.AddComponent<ProjectileEffects>();
                return;
            }
            if (scene.name == SceneNames.Menu) EnterMenu();
            else EnterMain();
        }

        // ---- Menu ------------------------------------------------------------------------------

        private void EnterMenu()
        {
            _net = null;
            _pending = Session.None;
            _sessionStarted = _wasConnected = _leaving = _playedMatch = false;
            _fromMenu = true;

            new GameObject("MenuController").AddComponent<MenuController>();

            // Main, with the NetworkManager and the map, is brought in underneath the menu straight
            // away and kept hidden (MenuController.AttachMain). Loading it stalls the game for about
            // a second; here that is part of start-up, where pressing PLAY it was a visible freeze
            // (Sahan, 2026-11-11). It lands on the next frame.
            _loading = true;
            SceneManager.LoadScene(SceneNames.Main, LoadSceneMode.Additive);

            // ?auto=1 on the page URL presses PLAY once by itself (local multi-client tests).
            ApplyUrlOverrides();
            if (_autoConnect && !_urlAutoUsed)
            {
                _urlAutoUsed = true;
                StartCoroutine(AutoPlay());
            }
        }

        private IEnumerator AutoPlay()
        {
            yield return null; // the MenuController builds its UI in Start
            Play();
        }

        /// <summary>Menu → join the public server (the connection profile, or the page URL's overrides).</summary>
        public void Play() => Launch(Session.Online);

        /// <summary>Menu → a local game with bots, this process as host. Not available in the browser.</summary>
        public void Host() => Launch(Session.Host);

        /// <summary>
        /// No cut and no wait: the menu becomes the lobby at once, and the session starts in the
        /// Main that is already loaded underneath it. The player keeps looking at the street.
        /// </summary>
        private void Launch(Session session)
        {
            if (_pending != Session.None || _sessionStarted || _leaving) return;
            _pending = session;
            MenuMessage = null;
            if (MenuController.Instance != null) MenuController.Instance.EnterLobby();
            // If Main has not landed yet (PLAY within the first frame or two), EnterMain starts the session when it does.
            if (_net != null) StartCoroutine(BeginSession());
        }

        // ---- Main ------------------------------------------------------------------------------

        private void EnterMain()
        {
            _net = NetworkBootstrap.Instance;
            if (_net == null)
            {
                // Not "back to the menu": the menu loads Main again, and that would go round for ever.
                Debug.LogError("[Client] No NetworkBootstrap in the scene.");
                return;
            }

            if (!_gameComponents)
            {
                _gameComponents = true;
                gameObject.AddComponent<ProjectileEffects>();
                gameObject.AddComponent<HudController>();
                gameObject.AddComponent<CircleView>();
                gameObject.AddComponent<PowerUpPadsView>();
                gameObject.AddComponent<LootView>();
            }

            if (_fromMenu)
            {
                // Idempotent: NGO may load Main again while a client synchronises.
                if (_pending != Session.None && !_sessionStarted) StartCoroutine(BeginSession());
                return;
            }

            if (_directEntryDone) return;
            _directEntryDone = true;
#if UNITY_EDITOR
            // Day-to-day development hosts locally; builds point at the production profile.
            FillLocal();
#else
            FillFromProfile();
#endif
            ApplyUrlOverrides();
            if (_autoConnect) Connect();
        }

        private IEnumerator BeginSession()
        {
            var session = _pending;
            _pending = Session.None;
            // One frame, so everything in Main has started and NGO has registered its serializers.
            yield return null;
            if (_net == null) yield break;

            bool ok;
            if (session == Session.Host)
            {
                ok = _net.StartHost(LaunchArgs.DefaultPort);
            }
            else
            {
                FillFromProfile();
                ApplyUrlOverrides();
                ok = Connect();
            }
            _startedAt = Time.unscaledTime;
            _sessionStarted = true;

            if (!ok) ReturnToMenu(session == Session.Host ? "Could not start a local game." : "Could not start the connection.");
        }

        private void Update()
        {
            if (_net != null && !_leaving)
            {
                KeepStreetOutOfSync();
                // Remembered here, not read when the results end: by then the server has already taken the player out of the round.
                var me = PlayerAvatar.Local;
                if (me != null && me.IsSpawned && me.InRound.Value) _playedMatch = true;

                // The results are about to end: go black first. When they end the server puts
                // everyone back in the pen, and the camera must not be seen going there.
                var match = MatchState.Instance;
                if (_playedMatch && match != null && match.Phase == MatchPhase.Results && match.SecondsLeft <= ScreenFade.OutSeconds + 0.1f)
                    ScreenFade.Out();
            }

            if (!_fromMenu || !_sessionStarted || _leaving || _net == null) return;
            var manager = _net.Manager;
            if (manager.IsListening && (manager.IsServer || manager.IsConnectedClient))
            {
                _wasConnected = true;
                return;
            }
            if (manager.ShutdownInProgress) return;

            if (!manager.IsListening)
                ReturnToMenu(_wasConnected ? "Disconnected from the server." : "Could not join the server. It may be offline or running a different version.");
            else if (!_wasConnected && Time.unscaledTime - _startedAt > ConnectTimeout)
                ReturnToMenu("The server did not answer. Try again in a moment.");
        }

        /// <summary>BACK in the lobby: leave the session without a complaint on the menu.</summary>
        public void LeaveToMenu() => ReturnToMenu(null);

        /// <summary>
        /// A match the local player took part in has run its results: back to the main menu, where
        /// PLAY joins the next one (Sahan, 2026-11-11). Someone who joined during that match was
        /// not part of it and stays in the lobby.
        /// </summary>
        private void OnPhaseChanged(MatchPhase previous, MatchPhase current)
        {
            if (previous != MatchPhase.Results || !_playedMatch) return;
            _playedMatch = false;
            if (_net != null) ReturnToMenu(null);
        }

        /// <summary>
        /// The lobby loads Menu.unity on top of Main on this machine only. Netcode would otherwise
        /// hand every scene a host has loaded to the clients that join it, and load it on clients
        /// when told to; the street is never part of the session.
        /// </summary>
        private void KeepStreetOutOfSync()
        {
            var manager = _net.Manager;
            var scenes = manager != null && manager.IsListening ? manager.SceneManager : null;
            if (scenes != null && scenes.VerifySceneBeforeLoading == null)
                scenes.VerifySceneBeforeLoading = (index, sceneName, mode) => sceneName != SceneNames.Menu;
        }

        /// <summary>Ends whatever is running, removes the NetworkManager and loads the menu, which shows <paramref name="message"/>.</summary>
        private void ReturnToMenu(string message)
        {
            if (_leaving) return;
            _leaving = true;
            MenuMessage = message;
            // The camera stays where it is: the avatar it follows is sent to the pen as a match ends.
            foreach (var follow in FindObjectsByType<FollowCamera>(FindObjectsSortMode.None)) follow.enabled = false;
            ScreenFade.Out();
            StartCoroutine(Leave());
        }

        private IEnumerator Leave()
        {
            if (_net != null)
            {
                var manager = _net.Manager;
                if (manager != null && manager.IsListening) manager.Shutdown();
                var waited = 0f;
                while (manager != null && manager.ShutdownInProgress && waited < 2f)
                {
                    waited += Time.unscaledDeltaTime;
                    yield return null;
                }
                // Once started, NGO keeps its manager across scene loads. Main brings a fresh one
                // next time, so this one must go or there would be two.
                Destroy(_net.gameObject);
                _net = null;
            }
            yield return null;
            // Under black; the menu fades in once it is ready (OnSceneLoaded).
            while (!ScreenFade.Black) yield return null;
            SceneManager.LoadScene(SceneNames.Menu);
        }

        // ---- Players -----------------------------------------------------------------------------

        /// <summary>True while the mouse is over the connect panel (shown only before a session), so clicks there do not fire.</summary>
        public static bool PointerOverPanel { get; private set; }

        private static void OnAvatarSpawned(PlayerAvatar avatar)
        {
            if (!avatar.TryGetComponent<PlayerRagdoll>(out _))
                avatar.gameObject.AddComponent<PlayerRagdoll>();
            if (!avatar.TryGetComponent<PlayerView>(out _))
                avatar.gameObject.AddComponent<PlayerView>();
            if (!avatar.TryGetComponent<CharacterAnimator>(out _))
                avatar.gameObject.AddComponent<CharacterAnimator>();
            if (!avatar.TryGetComponent<WeaponView>(out _))
                avatar.gameObject.AddComponent<WeaponView>();
            if (!avatar.TryGetComponent<Nameplate>(out _))
                avatar.gameObject.AddComponent<Nameplate>();
        }

        private static void OnLocalPlayerSpawned(PlayerAvatar avatar)
        {
            if (!avatar.TryGetComponent<LocalPlayerController>(out _))
                avatar.gameObject.AddComponent<LocalPlayerController>();
            // The look chosen on the character screen, for everyone to see.
            avatar.PickOutfit(OutfitCatalog.Equipped);
            // Who this is, so cash banked in the match reaches their wallet.
            avatar.Identify(ProfileClient.PlayerId, ProfileClient.PlayerName);

            // In the lobby Camera.main is the street's camera; the game camera is switched off underneath.
            var cam = MenuController.GameCamera != null ? MenuController.GameCamera : Camera.main;
            if (cam == null) return;
            if (!cam.TryGetComponent<FollowCamera>(out var follow))
                follow = cam.gameObject.AddComponent<FollowCamera>();
            follow.Target = avatar;
            if (!cam.TryGetComponent<SpectatorController>(out _))
                cam.gameObject.AddComponent<SpectatorController>();
        }

        // ---- Where to connect --------------------------------------------------------------------

        /// <summary>
        /// WebGL: ?server=host&amp;port=443&amp;tls=1&amp;auto=1 on the page URL overrides the
        /// baked profile, so one itch build can be pointed at a test server. auto=1 also skips the menu.
        /// </summary>
        private void ApplyUrlOverrides()
        {
            var url = Application.absoluteURL;
            if (string.IsNullOrEmpty(url)) return;
            var q = url.IndexOf('?');
            if (q < 0) return;

            foreach (var pair in url.Substring(q + 1).Split('&'))
            {
                var eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                var key = pair.Substring(0, eq).ToLowerInvariant();
                var value = System.Uri.UnescapeDataString(pair.Substring(eq + 1));
                switch (key)
                {
                    case "server": _address = value; break;
                    case "port": _port = value; break;
                    case "tls": _tls = value == "1" || value.Equals("true", System.StringComparison.OrdinalIgnoreCase); break;
                    case "auto": _autoConnect = value == "1" || value.Equals("true", System.StringComparison.OrdinalIgnoreCase); break;
                }
            }
        }

        private void FillLocal()
        {
            _address = "127.0.0.1";
            _port = LaunchArgs.DefaultPort.ToString();
            _tls = false;
        }

        private void FillFromProfile()
        {
            var profile = _net != null ? _net.DefaultProfile : null;
            if (profile == null) return;
            _address = profile.Address;
            _port = profile.Port.ToString();
            _tls = profile.UseEncryption;
        }

        private bool Connect()
        {
            if (!ushort.TryParse(_port, out var port) || port == 0)
            {
                Debug.LogWarning("[Client] Invalid port.");
                return false;
            }
            return _net.StartClient(_address, port, _tls);
        }

        // ---- Development connect panel (Main opened directly) -------------------------------------

        private void OnGUI()
        {
            if (_net == null || _fromMenu) return;

            // In a session the panel is gone: nothing but the HUD during play. It comes back by
            // itself if the connection drops. (In the editor, leaving Play mode ends a session.)
            var manager = _net.Manager;
            if (manager.IsServer || manager.IsConnectedClient)
            {
                PointerOverPanel = false;
                return;
            }

            const float w = 340f;
            var panel = manager.IsListening ? new Rect(12f, 12f, w, 64f) : new Rect(12f, 12f, w, 250f);
            if (Event.current.type == EventType.Repaint)
                PointerOverPanel = panel.Contains(Event.current.mousePosition);

            GUILayout.BeginArea(panel, GUI.skin.box);
            GUILayout.Label("<b>Lucky Royale</b>", RichLabel());

            if (!_net.Manager.IsListening)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Server", GUILayout.Width(50f));
                _address = GUILayout.TextField(_address);
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label("Port", GUILayout.Width(50f));
                _port = GUILayout.TextField(_port, GUILayout.Width(70f));
                _tls = GUILayout.Toggle(_tls, " TLS (wss)");
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                GUILayout.Label("Fill", GUILayout.Width(50f));
                if (GUILayout.Button("Local")) FillLocal();
                if (GUILayout.Button("Production")) FillFromProfile();
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Connect", GUILayout.Height(28f))) Connect();
#if !UNITY_WEBGL || UNITY_EDITOR
                // Hosting always uses the local port, whatever the connect fields say, so a
                // browser client on 127.0.0.1:7777 can always reach an editor host.
                if (GUILayout.Button($"Host locally (:{LaunchArgs.DefaultPort})", GUILayout.Height(28f)))
                {
                    _net.StartHost(LaunchArgs.DefaultPort);
                }
#endif
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(6f);
            GUILayout.Label(_net.Status, RichLabel());
            GUILayout.EndArea();
        }

        private static GUIStyle _richLabel;
        private static GUIStyle RichLabel()
        {
            if (_richLabel == null)
            {
                _richLabel = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
            }
            return _richLabel;
        }
    }
}
