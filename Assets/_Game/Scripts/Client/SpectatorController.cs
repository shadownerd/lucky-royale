using System.Collections.Generic;
using Game.Shared;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Client
{
    /// <summary>
    /// Spectating after elimination (GAME_DESIGN.md §6, TECHNICAL_DESIGN.md §6). While the local
    /// player is dead, still part of the round and has pressed SPECTATE on the result card
    /// (<see cref="MatchResultCard.Holding"/>), the <see cref="FollowCamera"/> follows a
    /// survivor: first whoever killed you, then whoever killed them, and so on. Left / right
    /// mouse (or gamepad shoulders) cycle through the survivors by hand.
    /// Purely local: reads replicated state only, sends nothing.
    /// Added next to FollowCamera at runtime by <see cref="ClientBootstrap"/>.
    /// </summary>
    [RequireComponent(typeof(FollowCamera))]
    public sealed class SpectatorController : MonoBehaviour
    {
        /// <summary>Seconds the camera stays on a body (yours or the watched player's) before moving on.</summary>
        private const float DeathLingerSeconds = 1.5f;

        /// <summary>The player being watched, or null when not spectating (yet).</summary>
        public static PlayerAvatar Watching { get; private set; }

        private FollowCamera _camera;
        private InputAction _next, _previous;
        private readonly List<PlayerAvatar> _candidates = new();

        private bool _wasSpectating;
        private float _switchAt = -1f;
        // Who to jump to when the linger ends: the killer of whoever the camera is on.
        private PlayerAvatar _suggested;

        private void Awake()
        {
            _camera = GetComponent<FollowCamera>();

            _next = new InputAction("SpectateNext", InputActionType.Button);
            _next.AddBinding("<Mouse>/leftButton");
            _next.AddBinding("<Gamepad>/rightShoulder");
            _previous = new InputAction("SpectatePrevious", InputActionType.Button);
            _previous.AddBinding("<Mouse>/rightButton");
            _previous.AddBinding("<Gamepad>/leftShoulder");
        }

        private void OnEnable()
        {
            _next.Enable();
            _previous.Enable();
            PlayerAvatar.Killed += OnKilled;
        }

        private void OnDisable()
        {
            _next.Disable();
            _previous.Disable();
            PlayerAvatar.Killed -= OnKilled;
            Stop();
        }

        private void OnDestroy()
        {
            _next.Dispose();
            _previous.Dispose();
        }

        private void OnKilled(PlayerAvatar victim, PlayerAvatar killer)
        {
            if (victim == null || killer == victim) return;
            if (victim == PlayerAvatar.Local || (Watching != null && victim == Watching)) _suggested = killer;
        }

        private void Update()
        {
            var me = PlayerAvatar.Local;
            var spectating = me != null && me.IsSpawned && !me.IsAlive.Value && me.InRound.Value;
            if (!spectating)
            {
                if (_wasSpectating) Stop();
                return;
            }

            if (MatchResultCard.Holding)
            {
                // The result card is coming or up: the camera stays on your own body, and no key
                // or click moves it, until SPECTATE is pressed. Then it leaves at once.
                _wasSpectating = true;
                Watching = null;
                _switchAt = Time.time;
                _camera.SpectateTarget = null;
                return;
            }

            if (!_wasSpectating)
            {
                // Just died: hold on your own body for a moment before leaving it.
                _wasSpectating = true;
                Watching = null;
                _switchAt = Time.time + DeathLingerSeconds;
            }
            else if (Watching != null && !IsWatchable(Watching, me) && _switchAt < 0f)
            {
                // The watched player died: hold on them, then move on.
                _switchAt = Time.time + DeathLingerSeconds;
            }

            if (_switchAt >= 0f && Time.time >= _switchAt)
            {
                _switchAt = -1f;
                var from = Watching != null ? Watching : me;
                var next = IsWatchable(_suggested, me) ? _suggested : Nearest(from.transform.position, me);
                // Nobody left (round over, bots despawned): stay where we are.
                if (next != null) Watch(next);
            }
            else if (!ClientBootstrap.PointerOverPanel && !PauseMenu.Open && !MatchResultCard.Open)
            {
                if (_next.WasPressedThisFrame()) Cycle(+1, me);
                else if (_previous.WasPressedThisFrame()) Cycle(-1, me);
            }

            // A despawned target (bots leave at Results) reads as null; fall back to your own body.
            _camera.SpectateTarget = Watching;
        }

        private void Watch(PlayerAvatar target)
        {
            Watching = target;
            _suggested = null;
            _switchAt = -1f;
            _camera.SpectateTarget = target;
        }

        private void Stop()
        {
            _wasSpectating = false;
            _suggested = null;
            _switchAt = -1f;
            Watching = null;
            if (_camera != null) _camera.SpectateTarget = null;
        }

        private static bool IsWatchable(PlayerAvatar avatar, PlayerAvatar me) =>
            avatar != null && avatar != me && avatar.IsSpawned && avatar.IsAlive.Value && avatar.InRound.Value;

        /// <summary>Survivors in a stable order, so next / previous always walk the same ring.</summary>
        private void CollectCandidates(PlayerAvatar me)
        {
            _candidates.Clear();
            var all = PlayerAvatar.All;
            for (var i = 0; i < all.Count; i++)
                if (IsWatchable(all[i], me)) _candidates.Add(all[i]);
            _candidates.Sort((a, b) => a.NetworkObjectId.CompareTo(b.NetworkObjectId));
        }

        private PlayerAvatar Nearest(Vector3 from, PlayerAvatar me)
        {
            CollectCandidates(me);
            PlayerAvatar best = null;
            var bestSqr = float.MaxValue;
            foreach (var candidate in _candidates)
            {
                var sqr = (candidate.transform.position - from).sqrMagnitude;
                if (sqr >= bestSqr) continue;
                bestSqr = sqr;
                best = candidate;
            }
            return best;
        }

        private void Cycle(int step, PlayerAvatar me)
        {
            CollectCandidates(me);
            if (_candidates.Count == 0) return;

            var index = Watching != null ? _candidates.IndexOf(Watching) : -1;
            if (index < 0)
            {
                // Not on a survivor (still on a body): start from the nearest one to the camera's subject.
                var from = Watching != null ? Watching : me;
                Watch(Nearest(from.transform.position, me));
                return;
            }
            Watch(_candidates[(index + step + _candidates.Count) % _candidates.Count]);
        }
    }
}
