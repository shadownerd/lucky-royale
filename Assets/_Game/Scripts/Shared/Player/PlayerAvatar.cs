using System;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// The networked player (humans now, bots from M2 on the same prefab, TECHNICAL_DESIGN.md §5.3).
    ///
    /// Authority (§4.1):
    /// - Position and yaw: owner, via NetworkTransform in Owner mode. The owner moves with a
    ///   CharacterController so walls block it, and holds itself to the street-level NavMesh
    ///   (<see cref="PlayArea.StepOnGround"/>); the server does not clamp.
    /// - Health, alive, kills, respawn time, weapon, ammo, lucky number: server-written NetworkVariables.
    /// - Shooting: projectiles. The owner reports "fired" in <see cref="FireRpc"/> and draws its
    ///   own projectile at once; Game.Server validates, simulates the flight, decides hits and
    ///   relays spawn/impact to everyone (<see cref="ProjectileMath"/>, TECHNICAL_DESIGN.md §5.4).
    ///
    /// Input and presentation live in Game.Client, which attaches its components when
    /// <see cref="Spawned"/> / <see cref="LocalPlayerSpawned"/> fire. Nothing here reads input.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    [RequireComponent(typeof(NetworkTransform))]
    [RequireComponent(typeof(CharacterController))]
    public sealed class PlayerAvatar : NetworkBehaviour
    {
        public const int MaxHealth = 100;
        public const float RespawnDelaySeconds = 3f;
        public const float EyeHeight = 1.2f;

        public static readonly Color[] Palette =
        {
            new Color(0.95f, 0.30f, 0.25f), new Color(0.25f, 0.60f, 0.95f), new Color(0.35f, 0.85f, 0.40f),
            new Color(0.95f, 0.80f, 0.20f), new Color(0.80f, 0.35f, 0.90f), new Color(0.20f, 0.85f, 0.85f),
            new Color(0.95f, 0.55f, 0.20f), new Color(0.90f, 0.90f, 0.90f), new Color(0.55f, 0.35f, 0.20f),
            new Color(0.95f, 0.45f, 0.70f), new Color(0.45f, 0.95f, 0.75f), new Color(0.50f, 0.50f, 0.95f),
        };

        // ---- Registry and events (Game.Client / Game.Server subscribe) ---------------------

        private static readonly List<PlayerAvatar> s_All = new();
        public static IReadOnlyList<PlayerAvatar> All => s_All;
        public static PlayerAvatar Local { get; private set; }

        /// <summary>Every instance, on every peer, once spawned.</summary>
        public static event Action<PlayerAvatar> Spawned;
        public static event Action<PlayerAvatar> Despawned;
        /// <summary>The instance this peer owns and controls.</summary>
        public static event Action<PlayerAvatar> LocalPlayerSpawned;

        /// <summary>A projectile to draw. Raised instantly for the shooter, on relay for everyone else.</summary>
        public static event Action<ProjectileShot> ProjectileFired;
        /// <summary>The server resolved a projectile (hit, wall, explosion). Clients remove the visual.</summary>
        public static event Action<ProjectileImpact> ProjectileImpacted;
        /// <summary>Victim, killer (null if unknown).</summary>
        public static event Action<PlayerAvatar, PlayerAvatar> Killed;

        /// <summary>
        /// This avatar's carried cash changed for a reason worth showing (fires on every peer):
        /// who, how much (negative for what was dropped on dying), and where from.
        /// </summary>
        public static event Action<PlayerAvatar, int, CashSource> CashChanged;

        /// <summary>The server handed this avatar a weapon (fires on every peer, also for the same weapon again).</summary>
        public event Action WeaponChanged;
        /// <summary>Health went down by this much (fires on every peer).</summary>
        public event Action<int> Damaged;
        public event Action<bool> AliveChanged;

        // ---- Configuration ------------------------------------------------------------------

        [SerializeField] private WeaponCatalog catalog;
        [SerializeField] private float moveSpeed = 3.78125f;
        [SerializeField] private float gravity = 25f;

        [Tooltip("What shots hit: a capsule a little larger than the body, the same for every player whatever they wear. On the HitBox layer, which CharacterControllers walk through.")]
        [SerializeField] private Collider hitBox;

        [Tooltip("Child that holds the meshes. Tipped over on death by the client view.")]
        [SerializeField] private Transform visualRoot;

        public WeaponCatalog Catalog => catalog;
        /// <summary>The weapon currently held (server-assigned via <see cref="WeaponId"/>).</summary>
        public WeaponDefinition Weapon => catalog != null ? catalog.Get(WeaponId.Value) : null;
        public Transform VisualRoot => visualRoot != null ? visualRoot : transform;
        /// <summary>Full run speed in m/s right now (the speed power-up and the held weapon's weight included); the client scales the run animation by it.</summary>
        public float MoveSpeed => moveSpeed * SpeedFactor * WeaponSpeedFactor;
        /// <summary>
        /// The held weapon's <see cref="WeaponDefinition.MoveSpeedFactor"/>: 1 for fists and the
        /// Miss weapons, less for better ones. Every peer reads it from the replicated weapon id,
        /// so nothing extra goes over the wire.
        /// </summary>
        public float WeaponSpeedFactor
        {
            get
            {
                var weapon = Weapon;
                return weapon != null ? Mathf.Clamp(weapon.MoveSpeedFactor, 0.5f, 1f) : 1f;
            }
        }
        /// <summary>1, or the speed power-up's multiplier while this avatar holds it.</summary>
        public float SpeedFactor
        {
            get
            {
                if (Power != PowerUpKind.Speed) return 1f;
                var config = MatchState.Instance != null ? MatchState.Instance.Config : null;
                return config != null ? Mathf.Max(1f, config.SpeedMultiplier) : 1f;
            }
        }

        // ---- Replicated state (server writes) -----------------------------------------------

        /// <summary>Server-controlled bot (same prefab as humans, TECHNICAL_DESIGN.md §5.3). Set before spawn.</summary>
        public readonly NetworkVariable<bool> IsBot = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Taking part in the current match (false in warm-up and for late joiners).</summary>
        public readonly NetworkVariable<bool> InRound = new(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Index into <see cref="Catalog"/>. Server-written: the die hands weapons out (TECHNICAL_DESIGN.md §5.2).</summary>
        public readonly NetworkVariable<byte> WeaponId = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Rounds left in the held weapon. -1 = unlimited.</summary>
        public readonly NetworkVariable<int> Ammo = new(-1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>
        /// Goes up each time the server hands this player a weapon (even the same one again).
        /// Declared after <see cref="WeaponId"/> and <see cref="Ammo"/> so both are already
        /// current when its change callback runs.
        /// </summary>
        public readonly NetworkVariable<byte> WeaponSerial = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Place in the current or last match: 1 = winner. 0 = not placed (still alive, or did not take part).</summary>
        public readonly NetworkVariable<byte> Placement = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Lucky number 1–6 (GAME_DESIGN.md §4.1). 0 = not chosen yet.</summary>
        public readonly NetworkVariable<byte> LuckyNumber = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Index into <see cref="PlayerNames"/>; the server deals one to every human and bot. 0 = none yet.</summary>
        public readonly NetworkVariable<ushort> NameIndex = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>
        /// The name this player typed for themselves (<see cref="PlayerNameRules"/>), as 24 bytes of
        /// UTF-8 in three numbers; all zero = none, and <see cref="NameIndex"/> names them. Read <see cref="DisplayName"/>.
        /// </summary>
        public readonly NetworkVariable<ulong> NameA = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<ulong> NameB = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<ulong> NameC = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>
        /// The look this player chose in the menu, an index into <see cref="OutfitCatalog"/> (wrapped by
        /// its length where it is used, so any value is valid). Bots are dealt one before they spawn.
        /// </summary>
        public readonly NetworkVariable<byte> OutfitIndex = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> ColorIndex = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> Health = new(MaxHealth, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<bool> IsAlive = new(true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> Kills = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        public readonly NetworkVariable<int> Deaths = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Server time (NetworkManager.ServerTime.Time) at which a dead player comes back.</summary>
        public readonly NetworkVariable<double> RespawnAt = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Damage the shield power-up can still soak up. 0 = no shield.</summary>
        public readonly NetworkVariable<int> Shield = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>
        /// A <see cref="PowerUpKind"/> as a byte: what this player collected from a pad, held until
        /// the next roll. Declared after <see cref="Shield"/> so the points are already current
        /// when its change callback runs. Read <see cref="Power"/>.
        /// </summary>
        public readonly NetworkVariable<byte> PowerUp = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        /// <summary>Cash carried in this match (GAME_DESIGN.md §4.6): from chests and piles, at risk until it is banked.</summary>
        public readonly NetworkVariable<int> Money = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Cash this match has made safe: the share kept on dying, or everything on winning. Stays through Results.</summary>
        public readonly NetworkVariable<int> Banked = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        /// <summary>Server time this player started opening a chest. Only means something while <see cref="OpeningChest"/> is not 0.</summary>
        public readonly NetworkVariable<double> OpeningSince = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>The chest this player is opening, as its slot + 1; 0 = none. Declared after <see cref="OpeningSince"/> so the time is current when this changes.</summary>
        public readonly NetworkVariable<byte> OpeningChest = new(0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
        /// <summary>Busy opening a chest: cannot walk until it is open or called off.</summary>
        public bool IsOpening => OpeningChest.Value != 0;

        public PowerUpKind Power => (PowerUpKind)PowerUp.Value;
        /// <summary>Previous, current (fires on every peer).</summary>
        public event Action<PowerUpKind, PowerUpKind> PowerUpChanged;

        /// <summary>The nickname everyone sees. Bots and humans are named alike on purpose.</summary>
        public string DisplayName
        {
            get
            {
                // The name the player typed, if they have one; decoded once per change.
                var a = NameA.Value;
                var b = NameB.Value;
                var c = NameC.Value;
                if (a != 0 || b != 0 || c != 0)
                {
                    if (_typedName == null || a != _typedA || b != _typedB || c != _typedC)
                    {
                        _typedA = a; _typedB = b; _typedC = c;
                        _typedName = PlayerNameRules.Decode(a, b, c);
                    }
                    if (_typedName.Length > 0) return _typedName;
                }
                return PlayerNames.Get(NameIndex.Value) ?? "Player";
            }
        }

        private string _typedName;
        private ulong _typedA, _typedB, _typedC;

        private static readonly System.Random s_NameRng = new();

        /// <summary>Server only: a nickname no spawned avatar is using.</summary>
        public static ushort FreeNameIndex()
        {
            var used = new HashSet<int>();
            foreach (var a in s_All) used.Add(a.NameIndex.Value);
            return (ushort)PlayerNames.PickUnused(used, s_NameRng);
        }
        /// <summary>The human this peer controls (bots are owned by the server but are never "local").</summary>
        public bool IsLocalHuman => IsOwner && !IsBot.Value;
        public Color Color => Palette[Mathf.Abs(ColorIndex.Value) % Palette.Length];
        public Vector3 EyePosition => transform.position + Vector3.up * EyeHeight;

        /// <summary>Where a thrown projectile leaves the hand when the weapon has no model (a rock), in character space.</summary>
        private static readonly Vector3 ThrowPoint = new(0.28f, 1.45f, 0.35f);

        /// <summary>
        /// Where projectiles start: the tip of the held weapon's barrel. Worked out from the
        /// weapon's hold data and the avatar's position and facing only, never from the animated
        /// model, so the owner, the server (which does not animate) and bots all agree.
        /// Melee swings start at the body, so their reach is measured from the player.
        /// </summary>
        public Vector3 MuzzlePosition
        {
            get
            {
                var weapon = Weapon;
                if (weapon == null || weapon.Melee) return EyePosition;
                if (weapon.Model == null) return transform.TransformPoint(ThrowPoint);
                return transform.TransformPoint(weapon.MountPosition + Quaternion.Euler(weapon.MountEuler) * weapon.Muzzle);
            }
        }

        private CharacterController _controller;
        private NetworkTransform _networkTransform;
        private float _verticalVelocity;
        private float _nextLocalFireTime;
        private ushort _nextShotId;
        // The owner counts its own shots so it stops firing the instant the magazine is empty,
        // without waiting a round trip for the server's Ammo value.
        private int _localAmmo = -1;

        /// <summary>Rounds left as this peer best knows it: predicted for the owner, replicated for everyone else.</summary>
        public int AmmoShown
        {
            get
            {
                var ammo = IsOwner ? _localAmmo : Ammo.Value;
                return ammo != 0 && Power == PowerUpKind.UnlimitedAmmo ? -1 : ammo;
            }
        }

        private void Awake()
        {
            _controller = GetComponent<CharacterController>();
            // Hit boxes are wider than the bodies; walking is still decided by the controllers alone.
            _controller.excludeLayers |= 1 << PhysicsLayers.HitBox;
            _networkTransform = GetComponent<NetworkTransform>();
        }

        public override void OnNetworkSpawn()
        {
            name = $"Player_{OwnerClientId}";

            if (IsServer)
            {
                // Bots get their slot colour from the server before spawning.
                if (!IsBot.Value) ColorIndex.Value = (int)(OwnerClientId % (ulong)Palette.Length);
                // Bots are named by the MatchDirector before they spawn.
                if (NameIndex.Value == PlayerNames.None) NameIndex.Value = FreeNameIndex();
                // A human arrives in the lobby with number 1 already selected and may change it (Sahan, 2026-11-11).
                if (!IsBot.Value && !TierRule.IsFace(LuckyNumber.Value)) LuckyNumber.Value = 1;
                Health.Value = MaxHealth;
                IsAlive.Value = true;
            }

            Health.OnValueChanged += OnHealthChanged;
            IsAlive.OnValueChanged += OnAliveChanged;
            WeaponSerial.OnValueChanged += OnWeaponSerialChanged;
            PowerUp.OnValueChanged += OnPowerUpChanged;
            _localAmmo = Ammo.Value;
            ApplyAlive(IsAlive.Value);

            s_All.Add(this);

            if (IsLocalHuman)
            {
                // Owner-authoritative, so the owner picks its own spawn point in the pen
                // (TECHNICAL_DESIGN.md §4.4). Bots are placed by the server.
                PlaceAt(PlayArea.RandomPenPoint(new System.Random(Guid.NewGuid().GetHashCode())));
                Local = this;
            }

            Spawned?.Invoke(this);
            if (IsLocalHuman) LocalPlayerSpawned?.Invoke(this);
        }

        public override void OnNetworkDespawn()
        {
            Health.OnValueChanged -= OnHealthChanged;
            IsAlive.OnValueChanged -= OnAliveChanged;
            WeaponSerial.OnValueChanged -= OnWeaponSerialChanged;
            PowerUp.OnValueChanged -= OnPowerUpChanged;
            s_All.Remove(this);
            if (Local == this) Local = null;
            Despawned?.Invoke(this);
        }

        // ---- Owner-side control (called by Game.Client input, later by bots) ---------------

        /// <summary>Move in the ground plane. Ignored unless this peer owns the avatar and it is alive.</summary>
        public void Move(Vector2 direction, float deltaTime)
        {
            if (!IsOwner || !IsSpawned) return;

            if (!IsAlive.Value || IsOpening) direction = Vector2.zero;
            if (direction.sqrMagnitude > 1f) direction.Normalize();

            _verticalVelocity = _controller.isGrounded ? -1f : _verticalVelocity - gravity * deltaTime;
            // Street level only: the step is cut short at the edge of the NavMesh (water, ramps, roofs).
            var step = PlayArea.StepOnGround(transform.position, new Vector3(direction.x, 0f, direction.y) * (MoveSpeed * deltaTime));
            step.y = _verticalVelocity * deltaTime;
            if (_controller.enabled) _controller.Move(step);

            if (transform.position.y < PlayArea.KillPlaneY)
            {
                PlaceAt(PlayArea.RandomPenPoint(new System.Random(Guid.NewGuid().GetHashCode())));
            }
        }

        /// <summary>Turn to face a world point (yaw only).</summary>
        public void AimAt(Vector3 worldPoint)
        {
            if (!IsOwner || !IsSpawned || !IsAlive.Value) return;
            var flat = worldPoint - transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.0001f) return;
            transform.rotation = Quaternion.LookRotation(flat.normalized, Vector3.up);
        }

        public bool CanFireLocally => IsOwner && IsSpawned && IsAlive.Value && Weapon != null && _localAmmo != 0 && Time.time >= _nextLocalFireTime;

        /// <summary>
        /// Fire the held weapon along the facing direction. The local visual starts at once;
        /// the server decides what it hits. Returns false if on cooldown, out of ammo, dead or
        /// not the owner.
        /// </summary>
        public bool TryFire()
        {
            if (!CanFireLocally) return false;
            var weapon = Weapon;
            _nextLocalFireTime = Time.time + weapon.FireInterval;
            if (_localAmmo > 0 && Power != PowerUpKind.UnlimitedAmmo) _localAmmo--;

            var shotId = _nextShotId;
            _nextShotId += (ushort)Mathf.Max(1, weapon.Pellets);
            var origin = MuzzlePosition;
            var aim = transform.forward;
            var fireTime = NetworkManager.ServerTime.Time;

            RaiseShots(shotId, WeaponId.Value, weapon, origin, aim, fireTime);
            FireRpc(shotId, WeaponId.Value, origin, aim, fireTime);
            return true;
        }

        /// <summary>
        /// One trigger pull as projectiles: one per pellet, ids <paramref name="shotId"/> upward,
        /// fanned out by <see cref="ProjectileMath.SpreadDirection"/>. The same expansion runs on
        /// the shooter, on the server and on every receiver, so only the pull itself is sent.
        /// </summary>
        public static void ExpandShot(PlayerAvatar shooter, ushort shotId, byte weaponId, WeaponDefinition weapon, Vector3 origin, Vector3 aimDirection, double fireTime, List<ProjectileShot> into)
        {
            var pellets = Mathf.Max(1, weapon.Pellets);
            for (var i = 0; i < pellets; i++)
            {
                var id = (ushort)(shotId + i);
                into.Add(new ProjectileShot
                {
                    Shooter = shooter,
                    ShotId = id,
                    Weapon = weapon,
                    WeaponId = weaponId,
                    Origin = origin,
                    AimDirection = ProjectileMath.SpreadDirection(aimDirection, weapon.SpreadDegrees, id, i),
                    FireTime = fireTime,
                });
            }
        }

        private static readonly List<ProjectileShot> s_ShotScratch = new();

        private void RaiseShots(ushort shotId, byte weaponId, WeaponDefinition weapon, Vector3 origin, Vector3 aimDirection, double fireTime)
        {
            s_ShotScratch.Clear();
            ExpandShot(this, shotId, weaponId, weapon, origin, aimDirection, fireTime, s_ShotScratch);
            foreach (var shot in s_ShotScratch) ProjectileFired?.Invoke(shot);
        }

        /// <summary>Ask the server for a lucky number (1–6). Only honoured outside a match.</summary>
        public void PickLuckyNumber(int number)
        {
            if (!IsOwner || !IsSpawned || !TierRule.IsFace(number)) return;
            PickLuckyNumberRpc((byte)number);
        }

        /// <summary>Tell the server which outfit this player wears. Sent once by the owner when it spawns.</summary>
        public void PickOutfit(int index)
        {
            if (!IsOwner || !IsSpawned) return;
            PickOutfitRpc((byte)Mathf.Clamp(index, 0, byte.MaxValue));
        }

        /// <summary>
        /// The open key went down: ask the server to start opening the chest this player stands
        /// next to. It takes <see cref="MatchConfig.ChestOpenSeconds"/>; see <see cref="OpeningChest"/>.
        /// </summary>
        public void BeginOpenChest()
        {
            if (!IsOwner || !IsSpawned || !IsAlive.Value || !InRound.Value) return;
            OpenChestRpc(true);
        }

        /// <summary>The open key came up: an opening under way is called off and starts from nothing next time.</summary>
        public void CancelOpenChest()
        {
            if (!IsOwner || !IsSpawned) return;
            OpenChestRpc(false);
        }

        /// <summary>
        /// Tell the server which player this is, so cash banked here reaches their wallet
        /// (GAME_DESIGN.md §4.7), and the name they typed for themselves, if any. Sent once by the owner when it spawns.
        /// </summary>
        public void Identify(string playerId, string typedName)
        {
            if (!IsOwner || !IsSpawned || !ProfileGateway.TrySplitId(playerId, out var high, out var low)) return;
            PlayerNameRules.Encode(typedName, out var a, out var b, out var c);
            IdentifyRpc(high, low, a, b, c);
        }

        // ---- RPCs ----------------------------------------------------------------------------

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void IdentifyRpc(ulong high, ulong low, ulong nameA, ulong nameB, ulong nameC)
        {
            ServerHooks.Identify?.Invoke(this, high, low, PlayerNameRules.Decode(nameA, nameB, nameC));
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void OpenChestRpc(bool begin)
        {
            ServerHooks.OpenChest?.Invoke(this, begin);
        }

        /// <summary>Server → all clients: this avatar gained (or, dying, dropped) cash. <paramref name="source"/> is a <see cref="CashSource"/>.</summary>
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        public void CashRpc(int amount, byte source)
        {
            CashChanged?.Invoke(this, amount, (CashSource)source);
        }

        // Looks only, and any value is a valid outfit, so the server takes it as it comes.
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PickOutfitRpc(byte index)
        {
            if (!InRound.Value) OutfitIndex.Value = index;
        }

        /// <summary>Owner → server: "I fired this weapon from here, this way, at this server time".</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void FireRpc(ushort shotId, byte weaponId, Vector3 origin, Vector3 aimDirection, double fireTime)
        {
            ServerHooks.Fire?.Invoke(this, shotId, weaponId, origin, aimDirection, fireTime);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        private void PickLuckyNumberRpc(byte number)
        {
            ServerHooks.LuckyNumberPicked?.Invoke(this, number);
        }

        /// <summary>
        /// Server → everyone except the shooter (who already drew it): a projectile was launched.
        /// <paramref name="fireTime"/> is the server time it left the muzzle; receivers
        /// fast-forward to their own clock so it appears where it really is.
        /// </summary>
        [Rpc(SendTo.NotOwner, InvokePermission = RpcInvokePermission.Server)]
        public void ProjectileSpawnRpc(ushort shotId, byte weaponId, Vector3 origin, Vector3 aimDirection, double fireTime)
        {
            var weapon = catalog != null ? catalog.Get(weaponId) : null;
            if (weapon == null) return;
            RaiseShots(shotId, weaponId, weapon, origin, aimDirection, fireTime);
        }

        /// <summary>Server → all clients: projectile <paramref name="shotId"/> stopped at <paramref name="point"/>.</summary>
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        public void ProjectileImpactRpc(ushort shotId, byte weaponId, Vector3 point, bool hitPlayer)
        {
            ProjectileImpacted?.Invoke(new ProjectileImpact
            {
                Shooter = this,
                ShotId = shotId,
                Weapon = catalog != null ? catalog.Get(weaponId) : null,
                Point = point,
                HitPlayer = hitPlayer,
            });
        }

        /// <summary>Server → all clients: this avatar was killed by <paramref name="killerObjectId"/>.</summary>
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        public void KilledRpc(ulong killerObjectId)
        {
            PlayerAvatar killer = null;
            if (NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(killerObjectId, out var obj))
                obj.TryGetComponent(out killer);
            Killed?.Invoke(this, killer);
        }

        /// <summary>
        /// Server → owner: move to this point (owner-authoritative transform, so only the owner
        /// can). For bots the owner is the server, so this runs locally.
        /// </summary>
        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        public void TeleportRpc(Vector3 position)
        {
            PlaceAt(position);
        }

        // ---- Internals -----------------------------------------------------------------------

        private void PlaceAt(Vector3 position)
        {
            // A CharacterController overwrites a transform moved under it; switch it off around the move.
            var wasEnabled = _controller.enabled;
            _controller.enabled = false;
            _verticalVelocity = 0f;

            if (_networkTransform != null && _networkTransform.IsSpawned && _networkTransform.CanCommitToTransformPublic())
                _networkTransform.Teleport(position, transform.rotation, transform.localScale);
            else
                transform.position = position;

            _controller.enabled = wasEnabled;
        }

        private void OnHealthChanged(int previous, int current)
        {
            if (current < previous) Damaged?.Invoke(previous - current);
        }

        private void OnWeaponSerialChanged(byte previous, byte current)
        {
            _localAmmo = Ammo.Value;
            _nextLocalFireTime = 0f;
            WeaponChanged?.Invoke();
        }

        private void OnPowerUpChanged(byte previous, byte current)
        {
            // Shots fired before the owner heard about unlimited ammo were counted here but not by the server.
            _localAmmo = Ammo.Value;
            PowerUpChanged?.Invoke((PowerUpKind)previous, (PowerUpKind)current);
        }

        private void OnAliveChanged(bool previous, bool current)
        {
            ApplyAlive(current);
            AliveChanged?.Invoke(current);
        }

        private void ApplyAlive(bool alive)
        {
            // Dead bodies neither block movement nor absorb shots.
            _controller.enabled = alive;
            if (hitBox != null) hitBox.enabled = alive;
        }
    }

    internal static class NetworkTransformExtensions
    {
        /// <summary>Owner-mode NetworkTransform: only the owner may write (and teleport).</summary>
        public static bool CanCommitToTransformPublic(this NetworkTransform nt) =>
            nt.AuthorityMode == NetworkTransform.AuthorityModes.Owner ? nt.IsOwner : nt.IsServer;
    }
}
