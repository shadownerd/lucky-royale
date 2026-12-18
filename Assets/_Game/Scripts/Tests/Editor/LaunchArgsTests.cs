using Game.Shared;
using NUnit.Framework;

namespace Game.Tests
{
    public class LaunchArgsTests
    {
        [Test]
        public void Defaults_WhenNoArgs()
        {
            var a = LaunchArgs.Parse(new string[0]);
            Assert.AreEqual(LaunchArgs.DefaultPort, a.Port);
            Assert.AreEqual(LaunchArgs.DefaultMaxPlayers, a.MaxPlayers);
            Assert.AreEqual(LaunchArgs.DefaultRollInterval, a.RollInterval);
            Assert.AreEqual(LaunchArgs.DefaultListenAddress, a.ListenAddress);
        }

        [Test]
        public void Parses_SpaceSeparatedValues()
        {
            var a = LaunchArgs.Parse(new[] { "./LuckyNumberServer.x86_64", "-batchmode", "-nographics", "-port", "8080", "-maxPlayers", "8", "-rollInterval", "30.5", "-listen", "10.0.0.5" });
            Assert.AreEqual(8080, a.Port);
            Assert.AreEqual(8, a.MaxPlayers);
            Assert.AreEqual(30.5f, a.RollInterval);
            Assert.AreEqual("10.0.0.5", a.ListenAddress);
        }

        [Test]
        public void Parses_EqualsSyntax_CaseInsensitive()
        {
            var a = LaunchArgs.Parse(new[] { "-PORT=9000", "-MaxPlayers=4" });
            Assert.AreEqual(9000, a.Port);
            Assert.AreEqual(4, a.MaxPlayers);
        }

        [Test]
        public void Ignores_InvalidAndUnknownValues()
        {
            var a = LaunchArgs.Parse(new[] { "-port", "notanumber", "-port", "0", "-maxPlayers", "-5", "-unknown", "x", "-logFile", "/var/log/x.log" });
            Assert.AreEqual(LaunchArgs.DefaultPort, a.Port);
            Assert.AreEqual(LaunchArgs.DefaultMaxPlayers, a.MaxPlayers);
        }

        [Test]
        public void FlagWithoutValue_DoesNotConsumeNextFlag()
        {
            var a = LaunchArgs.Parse(new[] { "-nographics", "-port", "7001" });
            Assert.AreEqual(7001, a.Port);
        }
    }
}
