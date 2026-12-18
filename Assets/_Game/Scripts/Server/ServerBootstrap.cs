using System.Collections;
using Game.Shared;
using Unity.Netcode;
using UnityEngine;

namespace Game.Server
{
    /// <summary>
    /// Dedicated-server entry point. The whole body is compiled only into the Linux
    /// Dedicated Server build (UNITY_SERVER); the assembly itself also compiles in the
    /// editor so server systems can be written and host-tested there, but this
    /// auto-start never runs in the editor. Nothing here is placed in a scene.
    ///
    ///   ./LuckyNumberServer.x86_64 -batchmode -nographics -port 7777 -logFile /var/log/luckynumber/server.log
    ///
    /// The server starts one frame after load, not inside the load callback: NGO registers its
    /// NetworkVariable serializers from code-generated [RuntimeInitializeOnLoadMethod] methods
    /// that run in the same AfterSceneLoad phase, in no defined order. Starting immediately
    /// spawned the in-scene MatchState before they existed and StartServer threw
    /// "Serialization has not been generated" (2026-11-08).
    /// </summary>
    public sealed class ServerBootstrap : MonoBehaviour
    {
#if UNITY_SERVER && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            // Headless: cap the loop at the network tick rate instead of spinning.
            Application.targetFrameRate = 30;
            QualitySettings.vSyncCount = 0;

            var go = new GameObject("ServerBootstrap");
            DontDestroyOnLoad(go);
            go.AddComponent<ServerBootstrap>();
        }

        private IEnumerator Start()
        {
            // Let every other AfterSceneLoad initializer (NGO serialization included) run first.
            yield return null;

            var args = LaunchArgs.FromEnvironment();
            Debug.Log($"[Server] Launch args: {args}");

            // The NetworkManager lives in Main. The server profile lists Main alone (Builder), but
            // if a build ever starts in the menu scene, move on to Main rather than quit.
            if (NetworkBootstrap.Instance == null)
            {
                Debug.Log("[Server] Not in the game scene; loading Main.");
                UnityEngine.SceneManagement.SceneManager.LoadScene(SceneNames.Main);
                yield return null;
                yield return null;
            }

            var net = NetworkBootstrap.Instance;
            if (net == null)
            {
                Debug.LogError("[Server] No NetworkBootstrap in the scene; quitting.");
                Application.Quit(2);
                yield break;
            }

            net.Manager.OnClientConnectedCallback += id =>
                Debug.Log($"[Server] client {id} connected, {net.Manager.ConnectedClientsIds.Count} online");
            net.Manager.OnClientDisconnectCallback += id =>
                Debug.Log($"[Server] client {id} disconnected, {net.Manager.ConnectedClientsIds.Count} online");

            if (!net.StartServer(args.Port, args.ListenAddress))
            {
                Debug.LogError("[Server] Could not start listening; quitting.");
                Application.Quit(1);
            }
        }
#endif
    }
}
