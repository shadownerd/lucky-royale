using System.Collections.Generic;
using Game.Shared;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Shows the weapon an avatar holds (GAME_DESIGN.md §7.2: "everyone's weapon model swaps
    /// visibly"). Reacts to the server handing out a weapon (<see cref="PlayerAvatar.WeaponChanged"/>):
    /// puts that weapon's model under the character's "WeaponMount", tells <see cref="WeaponHoldIk"/>
    /// how it is held, and pops the model's scale so the swap reads from the top-down camera.
    /// It also plays the swing of a melee weapon when its owner attacks.
    /// Purely local presentation. Attached at runtime by <see cref="ClientBootstrap"/>, after
    /// <see cref="CharacterAnimator"/> (which creates the hold component).
    /// </summary>
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class WeaponView : MonoBehaviour
    {
        private const float PopSeconds = 0.25f;
        private const float PopScale = 1.6f;

        private PlayerAvatar _avatar;
        private WeaponHoldIk _hold;
        private Transform _mount;
        private readonly Dictionary<WeaponDefinition, GameObject> _models = new();
        private GameObject _current;
        private float _popUntil;
        private float _swingStart = -10f;
        private const float SwingSeconds = 0.22f;
        // A throw (the rock): the arm whips out, hangs a moment and comes back; the next rock is
        // in the hand shortly before it is cocked again. Shares of the weapon's fire interval.
        // A punch (bare hands): one fist out fast and back, the other on the next attack.
        private float _punchStart = -10f;
        private bool _punchLeft = true;
        private const float PunchSeconds = 0.24f;
        private float _throwStart = -10f;
        private const float ThrowOut = 0.15f, ThrowHold = 0.3f, ThrowBack = 0.75f, ThrowRearm = 0.6f;

        private void Start()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _hold = _avatar.VisualRoot.GetComponentInChildren<WeaponHoldIk>(true);
            foreach (var t in _avatar.VisualRoot.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != WeaponHoldIk.MountName) continue;
                _mount = t;
                break;
            }
            _avatar.WeaponChanged += Show;
            PlayerAvatar.ProjectileFired += OnFired;
            Show();
        }

        private void OnDestroy()
        {
            if (_avatar != null) _avatar.WeaponChanged -= Show;
            PlayerAvatar.ProjectileFired -= OnFired;
        }

        /// <summary>A melee "shot" by this avatar is a swing: play it on the held weapon.</summary>
        private void OnFired(ProjectileShot shot)
        {
            if (shot.Shooter != _avatar || shot.Weapon == null) return;
            if (shot.Weapon.BareHands)
            {
                _punchStart = Time.time;
                _punchLeft = !_punchLeft;
            }
            else if (shot.Weapon.Melee) _swingStart = Time.time;
            else if (shot.Weapon.Thrown) _throwStart = Time.time;
        }

        private void Show()
        {
            var weapon = _avatar.Weapon;
            if (_current != null) _current.SetActive(false);
            _current = null;

            if (_mount != null && weapon != null && weapon.Model != null)
            {
                if (!_models.TryGetValue(weapon, out var model) || model == null)
                {
                    model = Instantiate(weapon.Model, _mount);
                    model.transform.localPosition = Vector3.zero;
                    model.transform.localRotation = Quaternion.identity;
                    _models[weapon] = model;
                }
                model.SetActive(true);
                _current = model;
                _popUntil = Time.time + PopSeconds;
            }

            if (_hold != null) _hold.Configure(weapon);
            _throwStart = -10f;
        }

        private void Update()
        {
            if (_hold != null)
            {
                // Out fast, back slower: 0 → 1 in the first third, then down to 0.
                var t = (Time.time - _swingStart) / SwingSeconds;
                _hold.Swing = t < 0f || t > 1f ? 0f : t < 0.33f ? t / 0.33f : 1f - (t - 0.33f) / 0.67f;
            }
            // The throw: 0 = cocked, 1 = arm flung out. The rock is gone from the hand until the arm is nearly back.
            var weapon = _avatar.Weapon;
            var throwing = 0f;
            var emptyHanded = false;
            if (weapon != null && weapon.Thrown)
            {
                var t = (Time.time - _throwStart) / Mathf.Max(0.1f, weapon.FireInterval);
                if (t >= 0f && t < ThrowBack)
                {
                    throwing = t < ThrowOut ? t / ThrowOut
                        : t < ThrowHold ? 1f
                        : Mathf.SmoothStep(1f, 0f, (t - ThrowHold) / (ThrowBack - ThrowHold));
                    emptyHanded = t < ThrowRearm;
                }
            }
            if (_hold != null)
            {
                _hold.Throw = throwing;
                // Out in the first third, back over the rest.
                var p = (Time.time - _punchStart) / PunchSeconds;
                _hold.Punch = p < 0f || p > 1f ? 0f : p < 0.33f ? p / 0.33f : 1f - (p - 0.33f) / 0.67f;
                _hold.PunchLeft = _punchLeft;
            }

            if (_current == null) return;
            if (_current.activeSelf == emptyHanded)
            {
                _current.SetActive(!emptyHanded);
                if (!emptyHanded) _popUntil = Time.time + PopSeconds;
            }
            var left = _popUntil - Time.time;
            var scale = left > 0f ? Mathf.Lerp(1f, PopScale, left / PopSeconds) : 1f;
            _current.transform.localScale = Vector3.one * scale;
        }
    }
}
