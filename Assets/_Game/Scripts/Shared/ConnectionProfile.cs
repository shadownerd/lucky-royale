using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// Where a client connects. Two assets live in Assets/_Game/Data:
    /// Connection_Local (127.0.0.1:7777, plain ws) for editor/host testing and
    /// Connection_Production (play.sahanrandula.com:443, wss through Caddy).
    /// </summary>
    [CreateAssetMenu(menuName = "Lucky Number/Connection Profile", fileName = "Connection_New")]
    public sealed class ConnectionProfile : ScriptableObject
    {
        [Tooltip("Hostname or IP the client connects to. Hostnames are resolved by Unity Transport (Unity 6.1+), or by the browser on WebGL.")]
        public string Address = "127.0.0.1";

        [Tooltip("TCP port. 443 when going through Caddy, 7777 when talking to the server directly.")]
        public ushort Port = 7777;

        [Tooltip("True opens wss:// (TLS terminated by Caddy). False opens plain ws://.")]
        public bool UseEncryption;

        public override string ToString() => $"{(UseEncryption ? "wss" : "ws")}://{Address}:{Port}";
    }
}
