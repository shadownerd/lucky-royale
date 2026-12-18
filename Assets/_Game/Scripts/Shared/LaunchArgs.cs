using System;
using System.Globalization;

namespace Game.Shared
{
    /// <summary>
    /// Command-line options understood by the dedicated server (TECHNICAL_DESIGN.md §7.3).
    /// Pure parsing, no Unity dependencies, so it is unit-tested in EditMode.
    /// Accepts both "-port 7777" and "-port=7777". Unknown flags are ignored.
    /// </summary>
    public sealed class LaunchArgs
    {
        public const ushort DefaultPort = 7777;
        public const int DefaultMaxPlayers = 12;
        public const float DefaultRollInterval = 25f;
        public const string DefaultListenAddress = "0.0.0.0";

        public ushort Port = DefaultPort;
        public int MaxPlayers = DefaultMaxPlayers;
        public float RollInterval = DefaultRollInterval;
        public string ListenAddress = DefaultListenAddress;
        /// <summary>Port the wallet requests are answered on (-apiPort); Caddy forwards /api/ to it.</summary>
        public ushort ApiPort = ProfileGateway.DefaultApiPort;

        public static LaunchArgs FromEnvironment() => Parse(Environment.GetCommandLineArgs());

        public static LaunchArgs Parse(string[] args)
        {
            var result = new LaunchArgs();
            if (args == null) return result;

            for (var i = 0; i < args.Length; i++)
            {
                var arg = args[i];
                if (string.IsNullOrEmpty(arg) || arg[0] != '-') continue;

                string key;
                string value = null;
                var eq = arg.IndexOf('=');
                if (eq > 0)
                {
                    key = arg.Substring(1, eq - 1);
                    value = arg.Substring(eq + 1);
                }
                else
                {
                    key = arg.Substring(1);
                    if (i + 1 < args.Length && (args[i + 1].Length == 0 || args[i + 1][0] != '-'))
                    {
                        value = args[++i];
                    }
                }

                if (value == null) continue;

                switch (key.ToLowerInvariant())
                {
                    case "port":
                        if (ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) && port > 0)
                            result.Port = port;
                        break;
                    case "maxplayers":
                        if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var max) && max > 0)
                            result.MaxPlayers = max;
                        break;
                    case "rollinterval":
                        if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var interval) && interval > 0f)
                            result.RollInterval = interval;
                        break;
                    case "apiport":
                        if (ushort.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var apiPort) && apiPort > 0)
                            result.ApiPort = apiPort;
                        break;
                    case "listen":
                        if (!string.IsNullOrWhiteSpace(value))
                            result.ListenAddress = value.Trim();
                        break;
                }
            }

            return result;
        }

        public override string ToString() =>
            $"port={Port} maxPlayers={MaxPlayers} rollInterval={RollInterval.ToString(CultureInfo.InvariantCulture)} listen={ListenAddress} apiPort={ApiPort}";
    }
}
