using Game.Server;
using Game.Shared;
using NUnit.Framework;

namespace Game.Tests
{
    public class WalletTests
    {
        private const string Ann = "0123456789abcdef0123456789abcdef";
        private const string Bob = "fedcba9876543210fedcba9876543210";

        [Test]
        public void PlayerId_IsThirtyTwoHexDigits_AndSurvivesTheWire()
        {
            Assert.IsTrue(ProfileGateway.IsValidId(Ann));
            Assert.IsFalse(ProfileGateway.IsValidId(null));
            Assert.IsFalse(ProfileGateway.IsValidId("abc"));
            Assert.IsFalse(ProfileGateway.IsValidId("0123456789abcdef0123456789abcdeg"));
            Assert.IsFalse(ProfileGateway.IsValidId("../../etc/passwd/0123456789abcdef"));

            Assert.IsTrue(ProfileGateway.TrySplitId(Bob, out var high, out var low));
            Assert.AreEqual(Bob, ProfileGateway.JoinId(high, low));
            var fresh = System.Guid.NewGuid().ToString("N");
            Assert.IsTrue(ProfileGateway.TrySplitId(fresh, out high, out low));
            Assert.AreEqual(fresh, ProfileGateway.JoinId(high, low));
        }

        [Test]
        public void Credit_AddsToBalanceAndToEarned()
        {
            var store = new WalletStore();
            store.Credit(Ann, 400);
            store.Credit(Ann, 250);
            store.Credit(Ann, 0);
            store.Credit(Ann, -90);
            store.Credit("not an id", 500);
            var profile = store.Profile(Ann);
            Assert.AreEqual(650, profile.balance);
            Assert.AreEqual(650, profile.earned);
            Assert.IsNull(store.Profile("not an id"));
        }

        [Test]
        public void BuyingASkin_SpendsTheBalance_ButNotTheRank()
        {
            var store = new WalletStore();
            store.Credit(Ann, 1000);
            store.Credit(Bob, 800);

            Assert.IsNull(store.Buy(Ann, 3, 500));
            var ann = store.Profile(Ann);
            Assert.AreEqual(500, ann.balance);
            Assert.AreEqual(1000, ann.earned, "the leaderboard counts what was earned, not what is left");
            Assert.AreEqual(1, ann.rank);
            Assert.AreEqual(2, store.Profile(Bob).rank);
            Assert.IsTrue(ann.Owns(3));
            Assert.IsFalse(ann.Owns(4));

            Assert.IsNotNull(store.Buy(Ann, 3, 500), "already owned");
            Assert.IsNotNull(store.Buy(Ann, 5, 2500), "cannot afford it");
            Assert.AreEqual(500, store.Profile(Ann).balance, "a refused purchase costs nothing");
        }

        [Test]
        public void Leaderboard_IsByCashEarned_BestFirst_WithoutThoseWhoEarnedNothing()
        {
            var store = new WalletStore();
            store.Credit(Ann, 300);
            store.Credit(Bob, 900);
            store.SetName(Ann, 4, "Bolt");
            store.Profile("00000000000000000000000000000001"); // looked at the menu, never banked

            var top = store.Top(10);
            Assert.AreEqual(2, top.entries.Length);
            Assert.AreEqual(900, top.entries[0].earned);
            Assert.AreEqual("Bolt #0123", top.entries[1].name);
            Assert.AreEqual(1, store.Top(1).entries.Length);
            Assert.AreEqual(0, store.Profile("00000000000000000000000000000001").rank, "unranked until something is banked");
        }

        [Test]
        public void Wallets_AreStillThereAfterARestart()
        {
            var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lucky_wallet_test_" + System.Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var store = new WalletStore(path);
                store.Credit(Ann, 1200);
                store.Buy(Ann, 3, 500);
                store.SetName(Ann, 7, "Yeti");

                var again = new WalletStore(path);
                var profile = again.Profile(Ann);
                Assert.AreEqual(700, profile.balance);
                Assert.AreEqual(1200, profile.earned);
                Assert.IsTrue(profile.Owns(3));
                Assert.AreEqual(7, again.NameIndexOf(Ann));
                Assert.AreEqual("Yeti #0123", profile.name);
            }
            finally
            {
                if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
                if (System.IO.File.Exists(path + ".tmp")) System.IO.File.Delete(path + ".tmp");
            }
        }

        [Test]
        public void Requests_AnswerInJson_AndRefuseNonsense()
        {
            Assert.AreEqual(0, SkinShop.Price(0));
            Assert.IsTrue(SkinShop.IsFree(1));
            Assert.Greater(SkinShop.Price(2), 0);
            Assert.Greater(SkinShop.Price(200), 0, "an index past the table costs the most, it is not free");

            StringAssert.Contains("error", WalletService.Handle("/api/nothing"));
            StringAssert.Contains("Unknown player", WalletService.Handle("/api/profile?id=nope"));
            StringAssert.Contains("This one is free", WalletService.Handle($"/api/buy?id={Ann}&skin=0"));
            StringAssert.Contains("Unknown skin", WalletService.Handle($"/api/buy?id={Ann}&skin=banana"));
        }

        [Test]
        public void TypedName_IsCleaned_AndSurvivesTheWire()
        {
            Assert.AreEqual("Sahan", PlayerNameRules.Clean("  Sahan \n"));
            Assert.AreEqual("Big Mango", PlayerNameRules.Clean("Big    Mango"));
            Assert.AreEqual("bhi/b", PlayerNameRules.Clean("<b>hi</b>"), "no angle brackets, so no rich text tags in a name");
            Assert.AreEqual("", PlayerNameRules.Clean("   "));
            Assert.AreEqual("", PlayerNameRules.Clean(null));
            Assert.AreEqual(PlayerNameRules.MaxLength, PlayerNameRules.Clean(new string('x', 40)).Length);

            foreach (var name in new[] { "Sahan", "Big Mango 99", "Zoë", "සහන්", new string('w', 16), "" })
            {
                var clean = PlayerNameRules.Clean(name);
                PlayerNameRules.Encode(name, out var a, out var b, out var c);
                Assert.AreEqual(clean, PlayerNameRules.Decode(a, b, c), name);
            }

            // A long name in a script of three bytes a letter is cut to what fits, never garbled.
            var cut = PlayerNameRules.Clean(new string('ස', 16));
            Assert.LessOrEqual(System.Text.Encoding.UTF8.GetByteCount(cut), 24);
            PlayerNameRules.Encode(cut, out var x, out var y, out var z);
            Assert.AreEqual(cut, PlayerNameRules.Decode(x, y, z));
            Assert.AreEqual("", PlayerNameRules.Decode(0, 0, 0));
        }

        [Test]
        public void TypedName_StandsAsItIs_OnTheLeaderboard()
        {
            var store = new WalletStore();
            store.Credit(Ann, 300);
            store.SetName(Ann, 4, "Sahan", typed: true);
            Assert.AreEqual("Sahan", store.Top(10).entries[0].name);
            Assert.AreEqual("Sahan", store.Profile(Ann).name);
        }
    }
}
