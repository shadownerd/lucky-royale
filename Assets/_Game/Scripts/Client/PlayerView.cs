using Game.Shared;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Presentation for every avatar on this client: the hit flash and greying out when
    /// dead (the fall itself is <see cref="PlayerRagdoll"/>). Driven only by replicated state (TECHNICAL_DESIGN.md §6).
    /// Attached at runtime by <see cref="ClientBootstrap"/>.
    ///
    /// The body is a Palm City character dressed in the outfit the player chose
    /// (<see cref="OutfitCatalog"/>, <see cref="PlayerAvatar.OutfitIndex"/>); this applies it and
    /// follows changes. The atlas material cannot carry a player tint, so the player colour is
    /// shown on the nameplate only.
    /// </summary>
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class PlayerView : MonoBehaviour
    {
        private const float FlashSeconds = 0.08f;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        // The atlas is multiplied by the base colour, so "flash white" is not possible; flash red.
        private static readonly Color FlashColor = new(1f, 0.25f, 0.25f);
        private static readonly Color DeadColor = new(0.45f, 0.45f, 0.45f);

        private PlayerAvatar _avatar;
        private Transform _character;
        private readonly System.Collections.Generic.List<Renderer> _body = new();
        private MaterialPropertyBlock _block;
        private float _flashUntil;
        private float _deathTilt;
        private PlayerRagdoll _ragdoll;
        private int _shownOutfit = -1;
        private Color _shownColor = Color.white;

        public float LastDamagedTime { get; private set; } = -10f;

        private void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _block = new MaterialPropertyBlock();
            var animator = _avatar.VisualRoot.GetComponentInChildren<Animator>(true);
            _character = animator != null ? animator.transform : _avatar.VisualRoot;
        }

        /// <summary>Puts the chosen outfit on, and notes which renderers are the body (for the hit flash).</summary>
        private void Dress()
        {
            _shownOutfit = _avatar.OutfitIndex.Value;
            var catalog = OutfitCatalog.Load();
            if (catalog != null) catalog.Apply(_character, _shownOutfit);

            _body.Clear();
            var mount = FindChild(_character, WeaponHoldIk.MountName);
            foreach (var r in _character.GetComponentsInChildren<Renderer>(false))
            {
                // Not the held weapon: it lives under the mount and has its own materials.
                if (mount != null && r.transform.IsChildOf(mount)) continue;
                _body.Add(r);
            }
            _shownColor = Color.white;
        }

        private static Transform FindChild(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        private void OnEnable() => _avatar.Damaged += OnDamaged;
        private void OnDisable() => _avatar.Damaged -= OnDamaged;

        private void OnDamaged(int amount)
        {
            _flashUntil = Time.time + FlashSeconds;
            LastDamagedTime = Time.time;
        }

        private void Update()
        {
            if (_shownOutfit != _avatar.OutfitIndex.Value) Dress();
            ApplyColor();

            // Death is the ragdoll's (PlayerRagdoll). Only a character it cannot make limp is
            // tipped over sideways instead, and stood back up on respawn.
            if (_ragdoll == null) TryGetComponent(out _ragdoll);
            var target = _avatar.IsAlive.Value || (_ragdoll != null && _ragdoll.Supported) ? 0f : 90f;
            _deathTilt = Mathf.MoveTowards(_deathTilt, target, 540f * Time.deltaTime);
            _avatar.VisualRoot.localRotation = Quaternion.Euler(0f, 0f, _deathTilt);
        }

        private void ApplyColor()
        {
            Color c;
            if (Time.time < _flashUntil) c = FlashColor;
            else c = _avatar.IsAlive.Value ? Color.white : DeadColor;
            if (c == _shownColor) return;
            _shownColor = c;
            foreach (var r in _body)
                if (r != null) SetColor(r, c);
        }

        private void SetColor(Renderer target, Color color)
        {
            target.GetPropertyBlock(_block);
            _block.SetColor(BaseColorId, color);
            target.SetPropertyBlock(_block);
        }
    }
}
