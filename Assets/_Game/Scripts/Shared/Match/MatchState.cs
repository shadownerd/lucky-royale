using System;
using Unity.Netcode;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// Replicated round state (TECHNICAL_DESIGN.md §4.1, §5.1). An in-scene NetworkObject in
    /// Main.unity; Game.Server's MatchDirector writes it, clients read it for the HUD.
    /// Times are server time stamps (§4.3), never "seconds remaining".
    /// Also closes the corridor gate during a match so late joiners stay in the pen (§4.4);
    /// the gate is toggled on every peer because player movement is owner-simulated.
    ///
    /// Only built-in primitive types are replicated here. A NetworkVariable of a custom enum
    /// (and FixedString) worked in the editor but threw "Serialization has not been generated"
    /// in the IL2CPP Linux server build and killed StartServer (2026-11-08).
    /// </summary>
    public sealed class MatchState : NetworkBehaviour
    {
        public static MatchState Instance { get; private set; }

        /// <summary>Raised on every peer when the phase changes (previous, current).</summary>
        public static event Action<MatchPhase, MatchPhase> PhaseChanged;
        /// <summary>Raised on every peer when the die lands (the face, 1–6).</summary>
        public static event Action<int> Rolled;

        [Tooltip("Tier rule, roll timing and weapon pools. The same asset on server and clients.")]
        [SerializeField] private MatchConfig config;
        public MatchConfig Config => config;

        [Tooltip("Collider + mesh that closes the corridor between pen and arena during a match.")]
        [SerializeField] private GameObject corridorGate;

        /// <summary>A <see cref="MatchPhase"/> stored as a byte; read <see cref="Phase"/>, write with <see cref="SetPhase"/>.</summary>
        public readonly NetworkVariable<byte> PhaseValue = new((byte)MatchPhase.Warmup, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<double> PhaseEndsAt = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> AliveCount = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> ParticipantCount = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Slots in a match (the server's -maxPlayers); the lobby shows "3 / 12".</summary>
        public readonly NetworkVariable<int> MaxPlayers = new(LaunchArgs.DefaultMaxPlayers, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>NetworkObjectId of the last round's winner; 0 = nobody.</summary>
        public readonly NetworkVariable<ulong> WinnerObjectId = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // ---- The die (TECHNICAL_DESIGN.md §5.2). Written by Game.Server's DiceRoller. ----------
        /// <summary>Face showing now, 1–6. 0 = no roll yet (warm-up, countdown).</summary>
        public readonly NetworkVariable<byte> CurrentRoll = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Goes up by one on every roll, so two identical faces in a row are still two events.</summary>
        public readonly NetworkVariable<int> RollSerial = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Server time of the next roll. 0 = none scheduled.</summary>
        public readonly NetworkVariable<double> NextRollAt = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // ---- The circle (TECHNICAL_DESIGN.md §5.5). Only where and since when; the rest is CircleSchedule. ----
        public readonly NetworkVariable<float> CircleCentreX = new(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<float> CircleCentreZ = new(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Server time the schedule started. 0 = no circle (outside a match).</summary>
        public readonly NetworkVariable<double> CircleStartAt = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // ---- Results (written once when a match ends). Ids are NetworkObjectIds, 0 = nobody. ----
        public readonly NetworkVariable<ulong> LuckiestObjectId = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>How many times the luckiest player's number came up.</summary>
        public readonly NetworkVariable<int> LuckiestCount = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<ulong> UnluckiestObjectId = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>How many rolls left the unluckiest player in the worst tier.</summary>
        public readonly NetworkVariable<int> UnluckiestCount = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // ---- Power-up pads. One uint each (PowerUps.Encode); written by Game.Server's PowerUpDirector. ----
        public readonly NetworkVariable<uint> Pad0 = new(0u, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<uint> Pad1 = new(0u, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<uint> Pad2 = new(0u, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<uint> Pad3 = new(0u, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<uint> Pad4 = new(0u, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        private NetworkVariable<uint> PadVariable(int index) => index switch
        {
            0 => Pad0, 1 => Pad1, 2 => Pad2, 3 => Pad3, 4 => Pad4, _ => null,
        };

        /// <summary>Pad <paramref name="index"/> (0 to <see cref="PowerUps.MaxPads"/> - 1) as this peer knows it.</summary>
        public PowerUpPad GetPad(int index)
        {
            var variable = PadVariable(index);
            return variable != null && IsSpawned ? PowerUps.Decode(variable.Value) : default;
        }

        /// <summary>Server only.</summary>
        public void SetPad(int index, PowerUpPad pad)
        {
            var variable = PadVariable(index);
            if (variable == null) return;
            var code = PowerUps.Encode(pad);
            if (variable.Value != code) variable.Value = code;
        }

        // ---- Chests and cash piles (GAME_DESIGN.md §4.6). Written by Game.Server's LootDirector. ----
        // One uint per chest (Loot.Encode), one ulong per pile. Read and write: the server.
        public readonly NetworkVariable<uint> Chest0 = new(), Chest1 = new(), Chest2 = new(), Chest3 = new(), Chest4 = new(),
            Chest5 = new(), Chest6 = new(), Chest7 = new(), Chest8 = new(), Chest9 = new();
        public readonly NetworkVariable<ulong> Pile0 = new(), Pile1 = new(), Pile2 = new(), Pile3 = new(),
            Pile4 = new(), Pile5 = new(), Pile6 = new(), Pile7 = new();

        private NetworkVariable<uint>[] _chests;
        private NetworkVariable<ulong>[] _piles;
        private NetworkVariable<uint>[] ChestVariables => _chests ??= new[] { Chest0, Chest1, Chest2, Chest3, Chest4, Chest5, Chest6, Chest7, Chest8, Chest9 };
        private NetworkVariable<ulong>[] PileVariables => _piles ??= new[] { Pile0, Pile1, Pile2, Pile3, Pile4, Pile5, Pile6, Pile7 };

        /// <summary>Chest <paramref name="index"/> (0 to <see cref="Loot.MaxChests"/> - 1) as this peer knows it.</summary>
        public Chest GetChest(int index) =>
            IsSpawned && index >= 0 && index < Loot.MaxChests ? Loot.DecodeChest(ChestVariables[index].Value) : default;

        /// <summary>Server only.</summary>
        public void SetChest(int index, Chest chest)
        {
            if (index < 0 || index >= Loot.MaxChests) return;
            var code = Loot.Encode(chest);
            if (ChestVariables[index].Value != code) ChestVariables[index].Value = code;
        }

        private readonly Chest[] _chestScratch = new Chest[Loot.MaxChests];

        /// <summary>The closed chest a player standing at <paramref name="position"/> could open, or -1.</summary>
        public int ChestInReach(Vector3 position)
        {
            if (!IsSpawned || config == null) return -1;
            for (var i = 0; i < Loot.MaxChests; i++) _chestScratch[i] = GetChest(i);
            return Loot.NearestClosed(_chestScratch, position, config.ChestOpenRadius);
        }

        /// <summary>Cash lies on the ground somewhere.</summary>
        public bool AnyPile
        {
            get
            {
                if (!IsSpawned) return false;
                foreach (var pile in PileVariables)
                    if (pile.Value != 0ul) return true;
                return false;
            }
        }

        /// <summary>Pile <paramref name="index"/> (0 to <see cref="Loot.MaxPiles"/> - 1) as this peer knows it.</summary>
        public CashPile GetPile(int index) =>
            IsSpawned && index >= 0 && index < Loot.MaxPiles ? Loot.DecodePile(PileVariables[index].Value) : default;

        /// <summary>Server only.</summary>
        public void SetPile(int index, CashPile pile)
        {
            if (index < 0 || index >= Loot.MaxPiles) return;
            var code = Loot.Encode(pile);
            if (PileVariables[index].Value != code) PileVariables[index].Value = code;
        }

        /// <summary>How many shrinks of the circle have started (0 outside a match). Chests pay by it.</summary>
        public int CircleStage => CircleActive
            ? CircleSchedule.Stage(config.Circle, Mathf.Max(0f, (float)(NetworkManager.ServerTime.Time - CircleStartAt.Value)))
            : 0;

        public MatchPhase Phase => (MatchPhase)PhaseValue.Value;

        public bool CircleActive => IsSpawned && CircleStartAt.Value > 0 && config != null;
        public Vector3 CircleCentre => new(CircleCentreX.Value, 0f, CircleCentreZ.Value);

        /// <summary>What the circle is doing right now on this peer's synced clock.</summary>
        public CircleStatus Circle
        {
            get
            {
                if (!CircleActive) return new CircleStatus { Radius = float.MaxValue, TargetRadius = float.MaxValue, Finished = true };
                var t = (float)(NetworkManager.ServerTime.Time - CircleStartAt.Value);
                return CircleSchedule.Evaluate(config.Circle, config.CircleStartRadius, Mathf.Max(0f, t));
            }
        }

        public bool IsOutsideCircle(Vector3 position) =>
            CircleActive && CircleSchedule.IsOutside(position, CircleCentre, Circle.Radius);

        /// <summary>Display name of a spawned avatar by NetworkObjectId, or null.</summary>
        public string NameOf(ulong objectId)
        {
            if (objectId == 0 || !IsSpawned) return null;
            return NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(objectId, out var obj) && obj.TryGetComponent<PlayerAvatar>(out var avatar)
                ? avatar.DisplayName
                : null;
        }

        public TierRuleKind Rule => config != null ? config.TierRule : TierRuleKind.ThreeTier;
        public float TelegraphSeconds => config != null ? config.TelegraphSeconds : 3f;

        /// <summary>A roll is scheduled (a match is running).</summary>
        public bool RollPending => IsSpawned && NextRollAt.Value > 0;
        /// <summary>Seconds until the next roll, from this peer's synced clock.</summary>
        public float SecondsToRoll => RollPending ? Mathf.Max(0f, (float)(NextRollAt.Value - NetworkManager.ServerTime.Time)) : 0f;
        /// <summary>The warning window before a roll lands: the moment to commit or bail (GAME_DESIGN.md §4.2).</summary>
        public bool InTelegraph => RollPending && SecondsToRoll <= TelegraphSeconds;

        /// <summary>
        /// How the current roll treated this player: rank under the active rule (0 = worst).
        /// False while there is no roll or the player is not in the match.
        /// </summary>
        public bool TryGetRank(PlayerAvatar avatar, out int rank)
        {
            rank = 0;
            if (avatar == null || !avatar.InRound.Value || CurrentRoll.Value == 0) return false;
            rank = TierRule.Rank(Rule, avatar.LuckyNumber.Value, CurrentRoll.Value);
            return true;
        }

        /// <summary>Weapon pool the current roll gives this player (Miss when there is no roll).</summary>
        public WeaponTier TierOf(PlayerAvatar avatar) =>
            TryGetRank(avatar, out var rank) ? TierRule.Pool(Rule, rank) : WeaponTier.Miss;

        /// <summary>Server only.</summary>
        public void SetPhase(MatchPhase phase) => PhaseValue.Value = (byte)phase;

        /// <summary>Winner's display name, resolved on this peer (bots stay spawned through Results).</summary>
        public string WinnerName
        {
            get
            {
                var id = WinnerObjectId.Value;
                if (id == 0 || !IsSpawned) return "Nobody";
                return NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(id, out var obj) && obj.TryGetComponent<PlayerAvatar>(out var avatar)
                    ? avatar.DisplayName
                    : "?";
            }
        }

        /// <summary>Seconds until the current phase ends, from this peer's synced clock.</summary>
        public float SecondsLeft => IsSpawned ? Mathf.Max(0f, (float)(PhaseEndsAt.Value - NetworkManager.ServerTime.Time)) : 0f;

        public override void OnNetworkSpawn()
        {
            Instance = this;
            PhaseValue.OnValueChanged += OnPhaseChanged;
            RollSerial.OnValueChanged += OnRollSerialChanged;
            ApplyGate(Phase);
        }

        public override void OnNetworkDespawn()
        {
            PhaseValue.OnValueChanged -= OnPhaseChanged;
            RollSerial.OnValueChanged -= OnRollSerialChanged;
            if (Instance == this) Instance = null;
            ApplyGate(MatchPhase.Warmup);
        }

        private void OnPhaseChanged(byte previous, byte current)
        {
            ApplyGate((MatchPhase)current);
            PhaseChanged?.Invoke((MatchPhase)previous, (MatchPhase)current);
        }

        // CurrentRoll is declared before RollSerial, so it already holds the new face here.
        private void OnRollSerialChanged(int previous, int current)
        {
            if (CurrentRoll.Value != 0) Rolled?.Invoke(CurrentRoll.Value);
        }

        private void ApplyGate(MatchPhase phase)
        {
            if (corridorGate != null)
                corridorGate.SetActive(phase == MatchPhase.InMatch || phase == MatchPhase.Results);
        }
    }
}
