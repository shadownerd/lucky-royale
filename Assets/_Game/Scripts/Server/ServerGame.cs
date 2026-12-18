using Game.Shared;
using Unity.Netcode;
using UnityEngine;

namespace Game.Server
{
    /// <summary>
    /// Per-frame server loop: advances projectiles (<see cref="ServerCombat.Tick"/>), runs the
    /// round loop (<see cref="MatchDirector"/>) and brings dead players back in the pen (where
    /// avatars wait, unseen, while their clients show the lobby) after
    /// <see cref="PlayerAvatar.RespawnDelaySeconds"/> when they are not in a match.
    ///
    /// Created from code whenever this process becomes a server (dedicated build or editor
    /// host), never placed in a scene, so client builds carry no reference to it.
    /// </summary>
    public sealed class ServerGame : MonoBehaviour
    {
        private static ServerGame s_Instance;
        private readonly System.Random _rng = new();
        private NetworkManager _manager;
        private MatchDirector _match;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            // The NetworkManager lives in Main, which is no longer the first scene: a session
            // started from the menu loads it later, and loads a fresh one for every session.
            // Hooking up only once at start-up left a menu-started host with no round loop.
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
            Register();
        }

        private static void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode) => Register();

        private static void Register()
        {
            var net = NetworkBootstrap.Instance;
            if (net == null) return;
            net.Manager.OnServerStarted -= OnServerStarted;
            net.Manager.OnServerStarted += OnServerStarted;
            if (net.Manager.IsServer) OnServerStarted();
        }

        private static void OnServerStarted()
        {
            if (s_Instance != null) return;
            var go = new GameObject("ServerGame");
            DontDestroyOnLoad(go);
            s_Instance = go.AddComponent<ServerGame>();
            s_Instance._manager = NetworkManager.Singleton;
            var args = LaunchArgs.FromEnvironment();
            // The flag only counts when it was actually given a non-default value; otherwise the MatchConfig decides.
            var rollOverride = Mathf.Approximately(args.RollInterval, LaunchArgs.DefaultRollInterval) ? 0f : args.RollInterval;
            s_Instance._match = new MatchDirector(s_Instance._manager, args.MaxPlayers, rollOverride);
            WalletService.StartHttp(args.ApiPort);
            Debug.Log("[Server] ServerGame running.");
        }

        private void Update()
        {
            if (_manager == null || !_manager.IsServer)
            {
                // Host stopped (editor "Disconnect"); a later start creates a fresh instance.
                Destroy(gameObject);
                return;
            }

            var now = _manager.ServerTime.Time;
            ServerCombat.Tick(now);
            _match.Tick(now);

            foreach (var avatar in PlayerAvatar.All)
            {
                if (!avatar.IsSpawned) continue;
                // A freshly spawned human (serial still 0) gets the warm-up weapon once MatchState is up.
                if (avatar.WeaponSerial.Value == 0 && !avatar.InRound.Value && MatchState.Instance != null)
                    DiceRoller.GiveWarmup(avatar);
                if (avatar.IsAlive.Value) continue;
                if (!MatchDirector.MayRespawn(avatar) || now < avatar.RespawnAt.Value) continue;

                avatar.Health.Value = PlayerAvatar.MaxHealth;
                avatar.IsAlive.Value = true;
                avatar.TeleportRpc(PlayArea.RandomPenPoint(_rng));
            }
        }

        private void OnDestroy()
        {
            if (s_Instance == this) WalletService.StopHttp();
            if (s_Instance == this) s_Instance = null;
        }
    }
}
