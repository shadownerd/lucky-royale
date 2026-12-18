using System.Collections.Generic;
using Game.Shared;
using UnityEngine;
using UnityEngine.AI;

namespace Game.Server
{
    /// <summary>
    /// M2 bot: drives a server-owned <see cref="PlayerAvatar"/> through exactly the same
    /// Move / AimAt / TryFire calls a human's input uses (TECHNICAL_DESIGN.md §5.3).
    /// Added by <see cref="MatchDirector"/> on the server only; clients never see it.
    ///
    /// States:
    /// - Wander: walk NavMesh paths to random arena points.
    /// - Engage: a visible enemy. Keep 7–14 m, strafe (direction checked against the NavMesh
    ///   so it never grinds into a wall), shoot in bursts with human-like aim error.
    /// - SeekZone: at or beyond the circle's wall. Overrides the others until back inside.
    /// - Hunt: the enemy just broke line of sight. Walk to where it was last seen for a few
    ///   seconds, then go back to wandering.
    /// While wandering, a bot that cares this roll (most do) walks to the nearest pad nobody has
    /// taken yet that it can use: a power-up if it holds none, the heal if it is hurt. A fight or
    /// the circle still comes first.
    /// A wandering bot with nobody in sight also goes for the nearest closed chest (most do,
    /// decided afresh each roll): it walks up, stands still and opens it the way a player does,
    /// and lets go the moment a fight or the circle calls.
    /// Stuck: a bot that wants to move and does not first steps off in the clearest direction;
    /// if that fails, or it has had no way to anywhere for a few seconds (it slipped onto a
    /// patch of ground walled in by props), it is put back on the nearest ground that connects
    /// to the rest of the map.
    /// The current target is sticky: a bot only switches to a clearly closer enemy, so it does
    /// not keep restarting its reaction delay. Tier-aware: a bot keeps the range its weapon
    /// wants (melee closes in), backs off from a target holding a better tier, and its aim
    /// tightens with its own tier.
    /// No NavMeshAgent: paths come from NavMesh.CalculatePath and are walked with the avatar's
    /// own CharacterController, so bots move exactly like players.
    /// </summary>
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class BotBrain : MonoBehaviour
    {
        // ---- Tuning (all in one place) --------------------------------------------------------
        private const float SightRange = 24f;
        private const float PreferredMin = 7f;
        private const float PreferredMax = 14f;
        /// <summary>Only switch target if the new one is this much closer than the current one.</summary>
        private const float SwitchRatio = 0.6f;
        private const float RetargetInterval = 0.3f;
        private const float HuntSeconds = 3f;

        private const float ReactionMin = 0.45f, ReactionMax = 0.8f;
        /// <summary>Base aim wobble in degrees; grows when the target moves fast or is far away.</summary>
        private const float AimErrorBase = 9f;
        private const float AimErrorMoving = 7f;
        private const float AimErrorFar = 4f;
        private const float AimWobbleSpeed = 45f;
        private const float LeadMin = 0.1f, LeadMax = 0.9f;
        private const float BurstMin = 0.5f, BurstMax = 1.1f;
        private const float RestMin = 0.5f, RestMax = 1.3f;

        // ---- Tier awareness (TECHNICAL_DESIGN.md §5.3) -----------------------------------------
        /// <summary>A bot holding a worse tier than its target backs away inside this distance.</summary>
        private const float FleeRange = 16f;
        /// <summary>Aim wobble multiplier by own tier: Miss, Near miss, Jackpot. Jackpot bots are scary, not perfect.</summary>
        private static readonly float[] TierAimError = { 1.25f, 1f, 0.7f };
        /// <summary>How close a melee bot tries to get.</summary>
        private const float MeleeReach = 1.3f;

        private const float StuckWindow = 1.2f;
        private const float StuckDistance = 0.4f;
        /// <summary>Stuck for this many windows in a row: step off in the clearest direction for a moment.</summary>
        private const int StuckToSidestep = 2;
        private const float SidestepSeconds = 1.1f;
        /// <summary>Still stuck after this many windows, or this long with no path to anywhere: put back on connected ground.</summary>
        private const int StuckToRescue = 4;
        private const float NoPathToRescue = 3f;
        /// <summary>With no path, a bot drifts one way for this long before trying another.</summary>
        private const float DriftSeconds = 1f;

        // ---- The circle ----------------------------------------------------------------------
        /// <summary>A bot this close to the wall (or outside it) drops everything and heads in.</summary>
        private const float ZoneMargin = 3f;
        /// <summary>Wander goals are picked within this fraction of the radius the circle is heading for.</summary>
        private const float ZoneWanderFraction = 0.8f;

        // ---- Power-up pads ---------------------------------------------------------------------
        /// <summary>A wandering bot goes for a free pad within this distance.</summary>
        private const float PadSeekRange = 40f;
        /// <summary>Share of rolls on which a bot bothers with the pads at all.</summary>
        private const float PadInterest = 0.75f;
        private const float PadCheckInterval = 0.5f;

        // ---- Chests ------------------------------------------------------------------------------
        /// <summary>A wandering bot goes for a closed chest within this distance.</summary>
        private const float ChestSeekRange = 35f;
        /// <summary>Share of rolls on which a bot bothers with chests at all.</summary>
        private const float ChestInterest = 0.6f;
        /// <summary>A bot stops this share of the open radius from the chest, well within reach.</summary>
        private const float ChestStandFraction = 0.65f;

        private enum Mode { Wander, Engage, Hunt, SeekZone }

        private PlayerAvatar _self;
        private System.Random _rng;
        // Not a field initializer: NavMeshPath's constructor is a native call Unity forbids in
        // MonoBehaviour constructors; it threw and left every later field null (2026-11-08).
        private NavMeshPath _path;
        private readonly List<Vector3> _corners = new();
        private int _corner;
        private float _pathExpires;

        private Mode _mode;
        private PlayerAvatar _target;
        private Vector3 _lastSeenPos;
        private float _huntUntil;
        private Vector3 _targetLastPos, _targetVelocity;
        private float _nextRetarget, _reactionUntil;

        private float _strafeSign = 1f, _strafeFlipAt;
        private float _aimError, _aimErrorGoal, _nextAimGoal, _lead;
        private bool _bursting;
        private float _burstUntil;

        private Vector3 _stuckCheckPos;
        private float _stuckCheckAt;
        private bool _wantedToMove;

        private int _padGoal = -1;
        private int _padRollSerial = -1;
        private bool _wantsPad;
        private float _nextPadCheck;

        private int _chestGoal = -1;
        private bool _wantsChest;
        private float _nextOpenTry;

        private int _stuckCount;
        private float _noPathSince = -1f;
        private Vector3 _sidestep, _drift;
        private float _sidestepUntil, _driftUntil;

        public void Init(int seed) => _rng = new System.Random(seed);

        private void Awake()
        {
            _self = GetComponent<PlayerAvatar>();
            _path = new NavMeshPath();
            _rng ??= new System.Random(System.Guid.NewGuid().GetHashCode());
        }

        private void Update()
        {
            if (_self == null || !_self.IsSpawned || !_self.IsServer) return;
            var dt = Time.deltaTime;

            // In the lobby a bot only stands and waits: clients show it on the menu street.
            if (!_self.InRound.Value)
            {
                _self.Move(Vector2.zero, dt);
                return;
            }

            if (!_self.IsAlive.Value)
            {
                _target = null;
                _mode = Mode.Wander;
                _corners.Clear();
                _self.Move(Vector2.zero, dt);
                return;
            }

            // The circle first: while heading back in, a bot does not pick fights.
            UpdateZone();
            if (_mode != Mode.SeekZone && Time.time >= _nextRetarget)
            {
                _nextRetarget = Time.time + RetargetInterval;
                UpdateTarget();
            }

            if (_mode == Mode.Wander && Time.time >= _nextPadCheck)
            {
                _nextPadCheck = Time.time + PadCheckInterval;
                UpdatePadGoal();
                UpdateChestGoal();
            }

            // A chest is only for a quiet moment: a fight or the circle and the bot lets go of it.
            if (_mode != Mode.Wander && _self.IsOpening) _self.CancelOpenChest();

            _wantedToMove = false;
            if (Time.time < _sidestepUntil)
            {
                // Getting unstuck comes before whatever the bot was doing.
                MoveDir(_sidestep, dt);
            }
            else switch (_mode)
            {
                case Mode.SeekZone: SeekZone(dt); break;
                case Mode.Engage: Engage(dt); break;
                case Mode.Hunt: Hunt(dt); break;
                default: Wander(dt); break;
            }

            CheckStuck();
        }

        // ---- The circle ------------------------------------------------------------------------

        /// <summary>Outside the wall, or about to be: getting back in beats any fight.</summary>
        private void UpdateZone()
        {
            var state = MatchState.Instance;
            var active = state != null && state.CircleActive && _self.InRound.Value;
            var circle = active ? state.Circle : default;
            // Once the circle is too small to stand in, there is nowhere to go: fight it out.
            var mustMove = active && circle.Radius > ZoneMargin + 1f
                           && CircleSchedule.IsOutside(_self.transform.position, state.CircleCentre, circle.Radius - ZoneMargin);

            if (mustMove && _mode != Mode.SeekZone)
            {
                _mode = Mode.SeekZone;
                _corners.Clear();
            }
            else if (!mustMove && _mode == Mode.SeekZone)
            {
                _mode = Mode.Wander;
                _corners.Clear();
            }
        }

        private void SeekZone(float dt)
        {
            if (_corner >= _corners.Count || Time.time >= _pathExpires)
            {
                var state = MatchState.Instance;
                if (state == null || !PlanPath(ZonePoint(state, 0.5f)))
                {
                    // No path: walk straight at the centre and let the controller slide along walls.
                    if (state != null)
                    {
                        var dir = state.CircleCentre - _self.transform.position;
                        dir.y = 0f;
                        if (dir.sqrMagnitude > 0.01f) MoveDir(dir.normalized, dt);
                    }
                    return;
                }
            }
            FollowPath(dt);
        }

        /// <summary>A random point inside the circle the wall is heading for.</summary>
        private Vector3 ZonePoint(MatchState state, float fraction)
        {
            var radius = Mathf.Max(1f, state.Circle.TargetRadius * fraction);
            var angle = Range(0f, Mathf.PI * 2f);
            var distance = Mathf.Sqrt((float)_rng.NextDouble()) * radius;
            return state.CircleCentre + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * distance;
        }

        // ---- Power-up pads ---------------------------------------------------------------------

        /// <summary>
        /// Keeps <see cref="_padGoal"/> pointing at the nearest pad worth walking to, or at none:
        /// the pad must still be free, inside the circle and of use to the bot.
        /// Each roll the bot decides afresh whether it cares, so not all twelve run for the pads.
        /// </summary>
        private void UpdatePadGoal()
        {
            var state = MatchState.Instance;
            if (state == null) { _padGoal = -1; return; }

            if (state.RollSerial.Value != _padRollSerial)
            {
                _padRollSerial = state.RollSerial.Value;
                _wantsPad = _rng.NextDouble() < PadInterest;
                _wantsChest = _rng.NextDouble() < ChestInterest;
                DropPadGoal();
            }

            if (_padGoal >= 0 && !PadWorthIt(state, state.GetPad(_padGoal), out _)) DropPadGoal();
            if (_padGoal >= 0 || !_wantsPad) return;

            var best = -1;
            var bestDistance = PadSeekRange;
            for (var i = 0; i < PowerUps.MaxPads; i++)
            {
                if (!PadWorthIt(state, state.GetPad(i), out var distance) || distance >= bestDistance) continue;
                bestDistance = distance;
                best = i;
            }
            if (best < 0 || !PlanPath(state.GetPad(best).Position)) return;
            _padGoal = best;
        }

        private bool PadWorthIt(MatchState state, PowerUpPad pad, out float distance)
        {
            distance = float.MaxValue;
            if (!pad.Available || !PowerUps.CanCollect(pad.Kind, _self.Power, _self.Health.Value, PlayerAvatar.MaxHealth)) return false;
            // A bot keeps what it holds: it does not go looking for a swap.
            if (pad.Kind != PowerUpKind.Heal && _self.Power != PowerUpKind.None) return false;
            if (state.CircleActive && CircleSchedule.IsOutside(pad.Position, state.CircleCentre, state.Circle.Radius - ZoneMargin)) return false;
            distance = Vector3.Distance(pad.Position, _self.transform.position);
            return true;
        }

        private void DropPadGoal()
        {
            if (_padGoal < 0) return;
            _padGoal = -1;
            // The path led to the pad; pick an ordinary wander goal next.
            if (_mode == Mode.Wander) _corners.Clear();
        }

        // ---- Chests ------------------------------------------------------------------------------

        /// <summary>
        /// Keeps <see cref="_chestGoal"/> pointing at the nearest closed chest worth walking to, or
        /// at none. A pad comes first. Whether the bot cares is decided with the pads, once a roll.
        /// </summary>
        private void UpdateChestGoal()
        {
            var state = MatchState.Instance;
            if (state == null || state.Phase != MatchPhase.InMatch) { DropChestGoal(); return; }

            if (_chestGoal >= 0 && !ChestWorthIt(state, state.GetChest(_chestGoal), out _)) DropChestGoal();
            if (_chestGoal >= 0 || !_wantsChest || _padGoal >= 0) return;

            var best = -1;
            var bestDistance = ChestSeekRange;
            for (var i = 0; i < Loot.MaxChests; i++)
            {
                if (!ChestWorthIt(state, state.GetChest(i), out var distance) || distance >= bestDistance) continue;
                bestDistance = distance;
                best = i;
            }
            if (best < 0 || !PlanPath(state.GetChest(best).Position)) return;
            _chestGoal = best;
        }

        private bool ChestWorthIt(MatchState state, Chest chest, out float distance)
        {
            distance = float.MaxValue;
            if (!chest.Closed) return false;
            if (state.CircleActive && CircleSchedule.IsOutside(chest.Position, state.CircleCentre, state.Circle.Radius - ZoneMargin)) return false;
            distance = Vector3.Distance(chest.Position, _self.transform.position);
            return true;
        }

        private void DropChestGoal()
        {
            if (_chestGoal < 0) return;
            _chestGoal = -1;
            if (_self.IsOpening) _self.CancelOpenChest();
            if (_mode == Mode.Wander) _corners.Clear();
        }

        /// <summary>At the chest: stand still and hold it open, as a player holds the key. True while the bot is busy with it.</summary>
        private bool WorkOnChest(float dt)
        {
            var state = MatchState.Instance;
            if (_chestGoal < 0 || state == null || state.Config == null) return false;
            var chest = state.GetChest(_chestGoal);
            if (!chest.Closed) return false;
            if (!_self.IsOpening && !Loot.InReach(_self.transform.position, chest.Position, state.Config.ChestOpenRadius * ChestStandFraction)) return false;

            _self.Move(Vector2.zero, dt);
            _self.AimAt(chest.Position);
            if (!_self.IsOpening && Time.time >= _nextOpenTry)
            {
                _nextOpenTry = Time.time + 0.5f;
                _self.BeginOpenChest();
            }
            return true;
        }

        // ---- Targeting -----------------------------------------------------------------------

        private void UpdateTarget()
        {
            var currentValid = _target != null && _target.IsSpawned && _target.IsAlive.Value;
            var currentVisible = currentValid && Distance(_target) <= SightRange * 1.2f && CanSee(_target);

            var candidate = FindNearestVisible(out var candidateDistance);

            if (currentVisible)
            {
                // Sticky: only switch to someone clearly closer.
                if (candidate != null && candidate != _target && candidateDistance < Distance(_target) * SwitchRatio)
                    Acquire(candidate);
                _lastSeenPos = _target.transform.position;
                _mode = Mode.Engage;
                return;
            }

            if (candidate != null)
            {
                Acquire(candidate);
                _mode = Mode.Engage;
                return;
            }

            if (currentValid && _mode == Mode.Engage)
            {
                // Lost sight: go and look where it was.
                _mode = Mode.Hunt;
                _huntUntil = Time.time + HuntSeconds;
                _corners.Clear();
                return;
            }

            if (_mode == Mode.Hunt && (Time.time < _huntUntil) && currentValid) return;

            _target = null;
            if (_mode != Mode.Wander)
            {
                _mode = Mode.Wander;
                _corners.Clear();
            }
        }

        private void Acquire(PlayerAvatar target)
        {
            var fromNothing = _target == null || !_target.IsAlive.Value;
            _target = target;
            _lastSeenPos = target.transform.position;
            _targetLastPos = target.transform.position;
            _targetVelocity = Vector3.zero;
            // Reaction delay only when the bot was not already fighting someone.
            if (fromNothing) _reactionUntil = Time.time + Range(ReactionMin, ReactionMax);
            _bursting = false;
            _burstUntil = _reactionUntil;
        }

        private PlayerAvatar FindNearestVisible(out float distance)
        {
            PlayerAvatar best = null;
            distance = SightRange;
            foreach (var other in PlayerAvatar.All)
            {
                if (other == _self || !other.IsSpawned || !other.IsAlive.Value) continue;
                if (other.InRound.Value != _self.InRound.Value) continue;
                var d = Distance(other);
                if (d >= distance || !CanSee(other)) continue;
                distance = d;
                best = other;
            }
            return best;
        }

        /// <summary>Weapon tier the current roll gave an avatar (Miss when there is no roll).</summary>
        private static WeaponTier Tier(PlayerAvatar avatar)
        {
            var state = MatchState.Instance;
            return state != null ? state.TierOf(avatar) : WeaponTier.Miss;
        }

        private float Distance(PlayerAvatar other) => Vector3.Distance(other.transform.position, _self.transform.position);

        private bool CanSee(PlayerAvatar other)
        {
            var from = _self.EyePosition;
            var delta = other.EyePosition - from;
            if (!Physics.Raycast(from, delta.normalized, out var hit, delta.magnitude, PhysicsLayers.Solid, QueryTriggerInteraction.Ignore))
                return true;
            return hit.collider.transform.IsChildOf(other.transform) || hit.collider.transform.IsChildOf(_self.transform);
        }

        // ---- Engage ----------------------------------------------------------------------------

        private void Engage(float dt)
        {
            if (_target == null) { _mode = Mode.Wander; return; }

            var me = _self.transform.position;
            var them = _target.transform.position;
            if (dt > 0f) _targetVelocity = Vector3.Lerp(_targetVelocity, (them - _targetLastPos) / dt, 0.15f);
            _targetLastPos = them;

            var toTarget = them - me;
            toTarget.y = 0f;
            var distance = toTarget.magnitude;
            var dir = distance > 0.01f ? toTarget / distance : _self.transform.forward;

            // Movement: range keeping + strafing, steered away from walls.
            if (Time.time >= _strafeFlipAt)
            {
                _strafeFlipAt = Time.time + Range(0.7f, 1.8f);
                if (_rng.NextDouble() < 0.5) _strafeSign = -_strafeSign;
            }
            // Range to keep depends on what the die handed out: melee closes in, short guns
            // come nearer than long ones. Outgunned (worse tier than the target): back off.
            var weapon = _self.Weapon;
            var melee = weapon != null && weapon.Melee;
            var min = melee ? 0f : Mathf.Min(PreferredMin, (weapon != null ? weapon.Range : 25f) * 0.3f);
            var max = melee ? MeleeReach : Mathf.Min(PreferredMax, (weapon != null ? weapon.Range : 25f) * 0.6f);
            var outgunned = Tier(_target) > Tier(_self) && distance < FleeRange;

            float forward;
            if (outgunned) forward = -1f;
            else forward = distance > max ? 1f : distance < min ? -0.8f : 0f;
            // Melee and fleeing bots go straight; everyone else circles.
            var move = melee && !outgunned && distance > max ? (IsOpen(dir, 1.5f) ? dir : SafeStrafe(dir, forward)) : SafeStrafe(dir, forward);
            MoveDir(move, dt);

            Aim(me, them, distance, dt);
            Shoot(distance);
        }

        /// <summary>Strafe direction that the NavMesh says is open; flips or backs off if not.</summary>
        private Vector3 SafeStrafe(Vector3 toTarget, float forward)
        {
            var side = Vector3.Cross(Vector3.up, toTarget);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var candidate = (toTarget * forward + side * _strafeSign * 0.9f).normalized;
                if (IsOpen(candidate, 1.5f)) return candidate;
                _strafeSign = -_strafeSign;
            }
            // Both sides blocked (corner): just adjust range, or step back out of the corner.
            var fallback = forward != 0f ? toTarget * forward : -toTarget;
            return IsOpen(fallback, 1.5f) ? fallback : Vector3.zero;
        }

        private bool IsOpen(Vector3 direction, float distance)
        {
            if (direction.sqrMagnitude < 0.01f) return false;
            var from = _self.transform.position;
            if (!NavMesh.SamplePosition(from, out var start, 1.5f, NavMesh.AllAreas)) return true; // unknown: let the controller try
            return !NavMesh.Raycast(start.position, start.position + direction.normalized * distance, out _, NavMesh.AllAreas);
        }

        private void Aim(Vector3 me, Vector3 them, float distance, float dt)
        {
            var weapon = _self.Weapon;
            var flight = weapon != null && weapon.Speed > 0f ? distance / weapon.Speed : 0f;
            var aimPoint = them + _targetVelocity * (flight * _lead);

            // Wobble: a new random offset a few times a second, approached at a limited speed.
            if (Time.time >= _nextAimGoal)
            {
                _nextAimGoal = Time.time + Range(0.2f, 0.45f);
                var speed = new Vector2(_targetVelocity.x, _targetVelocity.z).magnitude;
                var spread = AimErrorBase
                             + AimErrorMoving * Mathf.Clamp01(speed / 6f)
                             + AimErrorFar * Mathf.Clamp01((distance - PreferredMin) / (SightRange - PreferredMin));
                spread *= TierAimError[Mathf.Clamp((int)Tier(_self), 0, TierAimError.Length - 1)];
                _aimErrorGoal = Range(-spread, spread);
            }
            _aimError = Mathf.MoveTowards(_aimError, _aimErrorGoal, AimWobbleSpeed * dt);

            var aimDir = Quaternion.Euler(0f, _aimError, 0f) * (aimPoint - me);
            _self.AimAt(me + aimDir);
        }

        /// <summary>Fire in bursts with pauses, after the reaction delay.</summary>
        private void Shoot(float distance)
        {
            var weapon = _self.Weapon;
            if (weapon == null || Time.time < _reactionUntil || distance > weapon.Range * 0.9f) return;

            if (Time.time >= _burstUntil)
            {
                _bursting = !_bursting;
                _burstUntil = Time.time + (_bursting ? Range(BurstMin, BurstMax) : Range(RestMin, RestMax));
                if (_bursting) _lead = Range(LeadMin, LeadMax);
            }
            if (_bursting) _self.TryFire();
        }

        // ---- Hunt / Wander -----------------------------------------------------------------------

        private void Hunt(float dt)
        {
            if (Time.time >= _huntUntil) { _mode = Mode.Wander; _corners.Clear(); return; }
            if (_corners.Count == 0 && !PlanPath(_lastSeenPos)) { _mode = Mode.Wander; return; }
            FollowPath(dt);
        }

        private void Wander(float dt)
        {
            if (WorkOnChest(dt)) return;

            if (_corner >= _corners.Count || Time.time >= _pathExpires)
            {
                if (!PickWanderGoal())
                {
                    // No path to anywhere. Drift one way for a moment rather than freeze (a new
                    // direction every frame went nowhere); if it lasts, the bot is on ground cut
                    // off from the map and is put back on the rest of it.
                    if (_noPathSince < 0f) _noPathSince = Time.time;
                    if (Time.time - _noPathSince >= NoPathToRescue) { Rescue("no path to anywhere"); return; }
                    if (Time.time >= _driftUntil || !IsOpen(_drift, 1f))
                    {
                        _drift = Quaternion.Euler(0f, Range(0f, 360f), 0f) * Vector3.forward;
                        _driftUntil = Time.time + DriftSeconds;
                    }
                    if (IsOpen(_drift, 1f)) MoveDir(_drift, dt);
                    return;
                }
                _noPathSince = -1f;
            }
            FollowPath(dt);
        }

        private void FollowPath(float dt)
        {
            var me = _self.transform.position;
            while (_corner < _corners.Count)
            {
                var flat = _corners[_corner] - me;
                flat.y = 0f;
                if (flat.magnitude > 0.6f) break;
                _corner++;
            }
            if (_corner >= _corners.Count) return;

            var dir = _corners[_corner] - me;
            dir.y = 0f;
            dir.Normalize();
            MoveDir(dir, dt);
            _self.AimAt(me + dir);
        }

        private bool PickWanderGoal()
        {
            // Still on the way to a pad or a chest (the path ran out, or a fight interrupted): carry on to it.
            if (_padGoal >= 0 && MatchState.Instance != null && PlanPath(MatchState.Instance.GetPad(_padGoal).Position)) return true;
            if (_chestGoal >= 0 && MatchState.Instance != null && PlanPath(MatchState.Instance.GetChest(_chestGoal).Position)) return true;

            for (var attempt = 0; attempt < 6; attempt++)
            {
                Vector3 candidate;
                var state = MatchState.Instance;
                if (!_self.InRound.Value) candidate = PlayArea.RandomPenPoint(_rng);
                // In a match, wander where the circle is going to be, not where it is about to leave.
                else if (state != null && state.CircleActive) candidate = ZonePoint(state, ZoneWanderFraction);
                else candidate = PlayArea.RandomArenaPoint(_rng, 3f);
                if (PlanPath(candidate)) return true;
            }
            return false;
        }

        private bool PlanPath(Vector3 goal)
        {
            _corners.Clear();
            _corner = 0;
            if (!NavMesh.SamplePosition(goal, out var to, 3f, NavMesh.AllAreas)) return false;
            if (!NavMesh.SamplePosition(_self.transform.position, out var from, 3f, NavMesh.AllAreas)) return false;
            if (!NavMesh.CalculatePath(from.position, to.position, NavMesh.AllAreas, _path)) return false;
            // Partial paths end at a wall short of the goal and leave the bot standing there.
            if (_path.status != NavMeshPathStatus.PathComplete || _path.corners.Length == 0) return false;

            _corners.AddRange(_path.corners);
            _corner = _corners.Count > 1 ? 1 : 0;
            _pathExpires = Time.time + Range(6f, 10f);
            return true;
        }

        // ---- Movement helpers -------------------------------------------------------------------

        private void MoveDir(Vector3 direction, float dt)
        {
            _wantedToMove = direction.sqrMagnitude > 0.01f;
            _self.Move(new Vector2(direction.x, direction.z), dt);
        }

        /// <summary>
        /// Tried to move but barely did: drop the path and flip the strafe. If it goes on, step off
        /// in the clearest direction; if that does not free the bot either, put it back on ground
        /// that connects to the rest of the map.
        /// </summary>
        private void CheckStuck()
        {
            if (Time.time - _stuckCheckAt < StuckWindow) return;
            var moved = (_self.transform.position - _stuckCheckPos).magnitude;
            var wasTrying = _wantedToMove;
            _stuckCheckPos = _self.transform.position;
            _stuckCheckAt = Time.time;
            if (!wasTrying || moved >= StuckDistance)
            {
                _stuckCount = 0;
                return;
            }

            _stuckCount++;
            _corners.Clear();
            _strafeSign = -_strafeSign;
            if (_mode == Mode.Hunt) _mode = Mode.Wander;
            // Whatever it was heading for is what it is stuck on the way to.
            _padGoal = -1;
            _chestGoal = -1;

            if (_stuckCount >= StuckToRescue) Rescue("stuck");
            else if (_stuckCount >= StuckToSidestep)
            {
                _sidestep = ClearestDirection();
                _sidestepUntil = Time.time + SidestepSeconds;
            }
        }

        /// <summary>
        /// Of eight directions, the one with the most room before a collider, among those the
        /// NavMesh allows: what a bot wedged against a prop walks along to get free. The NavMesh
        /// alone does not know about a collider that was not baked into it.
        /// </summary>
        private Vector3 ClearestDirection()
        {
            const float reach = 4f;
            var from = _self.transform.position + Vector3.up * 0.9f;
            var best = Vector3.zero;
            var bestRoom = -1f;
            var first = Range(0f, 360f);
            for (var i = 0; i < 8; i++)
            {
                var direction = Quaternion.Euler(0f, first + i * 45f, 0f) * Vector3.forward;
                if (!IsOpen(direction, 0.8f)) continue;
                var room = reach;
                foreach (var hit in Physics.SphereCastAll(from, 0.3f, direction, reach, PhysicsLayers.Solid, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider.transform.IsChildOf(_self.transform)) continue;
                    if (hit.distance < room) room = hit.distance;
                }
                if (room <= bestRoom) continue;
                bestRoom = room;
                best = direction;
            }
            return best;
        }

        /// <summary>
        /// Last resort: move the bot to the nearest ground that has a way to the middle of the
        /// map. Bots are owned by the server, so the teleport runs here. Rare, and only a few
        /// metres, but it is a jump: the log says when it happens.
        /// </summary>
        private void Rescue(string why)
        {
            var from = _self.transform.position;
            var to = MatchDirector.SnapToNavMesh(from, 2f);
            _stuckCount = 0;
            _noPathSince = -1f;
            _sidestepUntil = 0f;
            _corners.Clear();
            if ((to - from).sqrMagnitude < 0.25f * 0.25f)
            {
                // Already on connected ground: something else holds it; try the clearest way out again.
                _sidestep = ClearestDirection();
                _sidestepUntil = Time.time + SidestepSeconds;
                return;
            }
            _self.TeleportRpc(to);
            Debug.Log($"[Bot] {_self.DisplayName} was stuck ({why}) at ({from.x:0.0}, {from.z:0.0}); put back at ({to.x:0.0}, {to.z:0.0})");
        }

        private float Range(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
    }
}
