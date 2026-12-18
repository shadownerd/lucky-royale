using System;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// The one place that configures UnityTransport and starts NGO in a given role.
    /// Lives on the NetworkManager GameObject in Main.unity. Role-specific assemblies
    /// (Game.Server / Game.Client) call into it; it never calls into them.
    /// Transport is always WebSocket: the browser can only speak ws/wss, and the Linux
    /// server listens on plain ws behind Caddy, which terminates TLS.
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    [RequireComponent(typeof(UnityTransport))]
    [DisallowMultipleComponent]
    public sealed class NetworkBootstrap : MonoBehaviour
    {
        public static NetworkBootstrap Instance { get; private set; }

        [SerializeField] private ConnectionProfile defaultProfile;

        public ConnectionProfile DefaultProfile => defaultProfile;
        public NetworkManager Manager { get; private set; }
        public UnityTransport Transport { get; private set; }

        /// <summary>Human-readable state for HUD/console. Updated from NGO callbacks.</summary>
        public string Status { get; private set; } = "Idle";

        public event Action<string> StatusChanged;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[Net] Duplicate NetworkBootstrap destroyed.");
                Destroy(gameObject);
                return;
            }

            Instance = this;
            Manager = GetComponent<NetworkManager>();
            Transport = GetComponent<UnityTransport>();
            // Set here, not in the scene, so the number lives in one place for client and server.
            Manager.NetworkConfig.ProtocolVersion = NetProtocol.Version;

            Manager.OnServerStarted += () => SetStatus($"Server listening on ws://{Transport.ConnectionData.ServerListenAddress}:{Transport.ConnectionData.Port}");
            Manager.OnClientConnectedCallback += id => SetStatus(Manager.IsServer
                ? $"Client {id} connected ({Manager.ConnectedClientsIds.Count} total)"
                : $"Connected as client {Manager.LocalClientId}");
            Manager.OnClientDisconnectCallback += id =>
            {
                if (Manager.IsServer)
                    SetStatus($"Client {id} left ({Manager.ConnectedClientsIds.Count} total)");
                else
                    SetStatus(string.IsNullOrEmpty(Manager.DisconnectReason)
                        ? "Disconnected"
                        : $"Disconnected: {Manager.DisconnectReason}");
            };
            Manager.OnTransportFailure += () => SetStatus("Transport failure (see log)");
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Connect to a server. Works in the editor, standalone and WebGL.</summary>
        public bool StartClient(string address, ushort port, bool useEncryption)
        {
            if (Manager.IsListening)
            {
                SetStatus("Already running; shut down first.");
                return false;
            }

            address = (address ?? string.Empty).Trim();
            if (address.Length == 0)
            {
                SetStatus("Address is empty.");
                return false;
            }

            Transport.UseWebSockets = true;
            Transport.UseEncryption = useEncryption;
            if (useEncryption)
            {
                // The common name is what the TLS layer (or the browser URL) validates against.
                Transport.SetClientSecrets(address);
            }
            Transport.SetConnectionData(forceOverrideCommandLineArgs: true, address, port);

            SetStatus($"Connecting to {(useEncryption ? "wss" : "ws")}://{address}:{port} ...");
            var ok = Manager.StartClient();
            if (!ok) SetStatus("StartClient failed (see log)");
            return ok;
        }

        public bool StartClient(ConnectionProfile profile) =>
            StartClient(profile.Address, profile.Port, profile.UseEncryption);

        /// <summary>Dedicated server: plain WebSocket on all interfaces. TLS is Caddy's job.</summary>
        public bool StartServer(ushort port, string listenAddress)
        {
            if (Manager.IsListening)
            {
                SetStatus("Already running; shut down first.");
                return false;
            }

            Transport.UseWebSockets = true;
            Transport.UseEncryption = false;
            Transport.SetConnectionData(forceOverrideCommandLineArgs: true, "127.0.0.1", port, listenAddress);

            SetStatus($"Starting server on ws://{listenAddress}:{port} ...");
            var ok = Manager.StartServer();
            if (!ok) SetStatus("StartServer failed (see log)");
            return ok;
        }

        /// <summary>Editor / standalone development: server and local client in one process.</summary>
        public bool StartHost(ushort port)
        {
            if (Manager.IsListening)
            {
                SetStatus("Already running; shut down first.");
                return false;
            }

            Transport.UseWebSockets = true;
            Transport.UseEncryption = false;
            Transport.SetConnectionData(forceOverrideCommandLineArgs: true, "127.0.0.1", port, "0.0.0.0");

            SetStatus($"Starting host on ws://0.0.0.0:{port} ...");
            var ok = Manager.StartHost();
            if (!ok) SetStatus("StartHost failed (see log)");
            return ok;
        }

        public void Shutdown()
        {
            if (!Manager.IsListening) return;
            Manager.Shutdown();
            SetStatus("Shut down");
        }

        private void SetStatus(string status)
        {
            Status = status;
            Debug.Log($"[Net] {status}");
            StatusChanged?.Invoke(status);
        }
    }
}
