using System;
using System.Collections.Generic;
using System.IO;
using Game.Shared;
using UnityEngine;

namespace Game.Server
{
    /// <summary>One player's permanent record as it is kept on disk.</summary>
    [Serializable]
    public sealed class Wallet
    {
        public string id;
        public string name;
        /// <summary>The nickname (index into PlayerNames) this player goes by, so they keep it from match to match.</summary>
        public int nameIndex;
        /// <summary>The player typed <see cref="name"/> themselves; otherwise it is the nickname the server dealt.</summary>
        public bool typed;
        public int balance;
        public int earned;
        public List<int> skins = new();
    }

    /// <summary>
    /// The wallets (GAME_DESIGN.md §4.7): cash banked in matches, kept per player id in one JSON
    /// file on the server. Plain C#, no scene objects; safe to call from the HTTP threads and
    /// the game loop alike (one lock). Every change is written out at once: the file is small
    /// and a crash must not lose a match's winnings. With no path it only lives in memory (tests).
    /// </summary>
    public sealed class WalletStore
    {
        [Serializable]
        private sealed class FileFormat
        {
            public List<Wallet> wallets = new();
        }

        private readonly object _lock = new();
        private readonly Dictionary<string, Wallet> _wallets = new();
        private readonly string _path;

        public WalletStore(string path = null)
        {
            _path = path;
            if (string.IsNullOrEmpty(_path) || !File.Exists(_path)) return;
            try
            {
                var file = JsonUtility.FromJson<FileFormat>(File.ReadAllText(_path));
                if (file?.wallets == null) return;
                foreach (var wallet in file.wallets)
                    if (wallet != null && ProfileGateway.IsValidId(wallet.id)) _wallets[wallet.id] = wallet;
            }
            catch (Exception e)
            {
                // Keep the unreadable file for a look; never start over on top of it.
                Debug.LogError($"[Wallet] Could not read {_path}: {e.Message}. Starting empty; the file is kept as .broken");
                try { File.Copy(_path, _path + ".broken", true); } catch { /* nothing more to do */ }
            }
        }

        public int Count { get { lock (_lock) return _wallets.Count; } }

        /// <summary>The player's record, made on first sight. Null for an id that is not one.</summary>
        public PlayerProfile Profile(string id)
        {
            if (!ProfileGateway.IsValidId(id)) return null;
            lock (_lock) return ToProfile(Touch(id));
        }

        /// <summary>The nickname index this player goes by, 0 if none is on record.</summary>
        public int NameIndexOf(string id)
        {
            if (!ProfileGateway.IsValidId(id)) return 0;
            lock (_lock) return _wallets.TryGetValue(id, out var wallet) ? wallet.nameIndex : 0;
        }

        public void SetName(string id, int nameIndex, string name, bool typed = false)
        {
            if (!ProfileGateway.IsValidId(id)) return;
            lock (_lock)
            {
                var wallet = Touch(id);
                if (wallet.nameIndex == nameIndex && wallet.name == name && wallet.typed == typed) return;
                wallet.nameIndex = nameIndex;
                wallet.name = name;
                wallet.typed = typed;
                Save();
            }
        }

        /// <summary>Cash banked in a match: onto the balance and onto the total earned.</summary>
        public void Credit(string id, int amount)
        {
            if (amount <= 0 || !ProfileGateway.IsValidId(id)) return;
            lock (_lock)
            {
                var wallet = Touch(id);
                wallet.balance += amount;
                wallet.earned += amount;
                Save();
            }
        }

        /// <summary>Buys a skin from the balance. Returns null when done, or why not. The total earned is untouched.</summary>
        public string Buy(string id, int skin, int price)
        {
            if (!ProfileGateway.IsValidId(id)) return "Unknown player.";
            lock (_lock)
            {
                var wallet = Touch(id);
                if (price <= 0 || wallet.skins.Contains(skin)) return "You already own this.";
                if (wallet.balance < price) return "Not enough cash.";
                wallet.balance -= price;
                wallet.skins.Add(skin);
                Save();
                return null;
            }
        }

        /// <summary>The top earners, best first; only those who have earned something.</summary>
        public Leaderboard Top(int count)
        {
            lock (_lock)
            {
                var ranked = new List<Wallet>();
                foreach (var wallet in _wallets.Values)
                    if (wallet.earned > 0) ranked.Add(wallet);
                ranked.Sort((a, b) => b.earned != a.earned ? b.earned.CompareTo(a.earned) : string.CompareOrdinal(a.id, b.id));
                var entries = new LeaderboardEntry[Math.Min(Math.Max(0, count), ranked.Count)];
                for (var i = 0; i < entries.Length; i++)
                    entries[i] = new LeaderboardEntry { name = DisplayName(ranked[i]), earned = ranked[i].earned, tag = ranked[i].id.Substring(0, 4) };
                return new Leaderboard { entries = entries };
            }
        }

        // ---- Inside the lock ---------------------------------------------------------------------

        private Wallet Touch(string id)
        {
            if (_wallets.TryGetValue(id, out var wallet)) return wallet;
            wallet = new Wallet { id = id };
            _wallets[id] = wallet;
            return wallet;
        }

        private PlayerProfile ToProfile(Wallet wallet)
        {
            var rank = 0;
            if (wallet.earned > 0)
            {
                rank = 1;
                foreach (var other in _wallets.Values)
                    if (other.earned > wallet.earned) rank++;
            }
            return new PlayerProfile
            {
                id = wallet.id,
                name = DisplayName(wallet),
                balance = wallet.balance,
                earned = wallet.earned,
                rank = rank,
                skins = wallet.skins.ToArray(),
            };
        }

        /// <summary>
        /// A name the player typed stands as it is. A dealt nickname repeats between players, so
        /// the board adds the first four digits of the id to it: "Bolt #3F2A".
        /// </summary>
        private static string DisplayName(Wallet wallet) =>
            wallet.typed && !string.IsNullOrEmpty(wallet.name)
                ? wallet.name
                : $"{(string.IsNullOrEmpty(wallet.name) ? "Player" : wallet.name)} #{wallet.id.Substring(0, 4).ToUpperInvariant()}";

        private void Save()
        {
            if (string.IsNullOrEmpty(_path)) return;
            try
            {
                var file = new FileFormat();
                file.wallets.AddRange(_wallets.Values);
                // Written beside the file and swapped in, so a crash mid-write leaves the old one whole.
                var temp = _path + ".tmp";
                File.WriteAllText(temp, JsonUtility.ToJson(file));
                if (File.Exists(_path)) File.Delete(_path);
                File.Move(temp, _path);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Wallet] Could not write {_path}: {e.Message}");
            }
        }
    }
}
