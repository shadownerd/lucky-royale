using System;
using System.Collections.Generic;
using Game.Client;
using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Trailer
{
    /// <summary>
    /// A player of the trailer's staged shots (Trailer.unity, built by Game.Trailer.Editor.TrailerSetup):
    /// the game's character rig, outfit, weapon hold and nameplate without anything of the network.
    /// It is moved by a <see cref="TrailerMoveTrack"/>, armed by a <see cref="TrailerWeaponTrack"/>
    /// and made to shoot by a <see cref="TrailerFireTrack"/>; the legs come from the game's own
    /// locomotion controller, fed with the speed it is seen to move at, exactly as
    /// Game.Client.CharacterAnimator does for a real avatar. It takes damage, wears a power-up
    /// and dies into the game's ragdoll, all as the game draws them (Game.Client's PlayerView,
    /// WeaponView, PowerUpPadsView and PlayerRagdoll, which need a networked avatar).
    ///
    /// Runs before the weapon hold, so the hold sees this frame's facing.
    /// Editor only (the assembly is in no build).
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class TrailerActor : MonoBehaviour
    {
        private static readonly int MoveX = Animator.StringToHash("MoveX");
        private static readonly int MoveZ = Animator.StringToHash("MoveZ");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private const string PlatePrefab = "UI_Nameplate";
        private const int MaxHealth = 100;
        private const float FlashSeconds = 0.08f;
        private static readonly Color FlashColor = new(1f, 0.25f, 0.25f);
        private static readonly Color DeadColor = new(0.45f, 0.45f, 0.45f);
        private static readonly Color Green = new Color32(0x4C, 0xD1, 0x37, 0xFF);
        private static readonly Color Red = new Color32(0xE2, 0x4B, 0x41, 0xFF);
        private static readonly Vector3 ThrowPoint = new(0.28f, 1.45f, 0.35f);

        /// <summary>Every actor that is switched on, for splash damage and the pads.</summary>
        public static readonly List<TrailerActor> All = new();
        /// <summary>Killer (may be null), victim, the weapon it was done with.</summary>
        public static event Action<TrailerActor, TrailerActor, WeaponDefinition> Killed;

        [Range(1, 6)] public int LuckyNumber = 1;
        public string DisplayName = "Player";
        [Tooltip("Metres a second that count as a full run with empty hands: the game's PlayerAvatar.moveSpeed. A weapon's MoveSpeedFactor lowers it, as in the game.")]
        public float RunSpeed = 3.78125f;
        [Tooltip("Height of the plate with the lucky number over the feet (the game's is 2.7).")]
        public float PlateHeight = 2.7f;
        [Tooltip("Off for the player the HUD belongs to: in the game your own character wears no plate.")]
        public bool ShowPlate = true;
        [Tooltip("Seconds the weapon takes to shrink back from its pop when it appears.")]
        public float PopSeconds = 0.25f;
        public float PopScale = 1.6f;

        public int Health { get; private set; } = MaxHealth;
        public int Shield { get; private set; }
        public bool Dead { get; private set; }
        public WeaponDefinition Weapon => _weapon;
        public PowerUpKind Power { get; private set; }
        /// <summary>Set every frame by a <see cref="TrailerFireTrack"/> while it has this actor shooting: he faces it.</summary>
        [NonSerialized] public Transform AimTarget;

        private Animator _animator;
        private WeaponHoldIk _hold;
        private Transform _mount;
        private GameObject _plate;
        private RectTransform _plateFill;
        private Image _plateFillImage;
        private Camera _camera;
        private Vector3 _lastPosition;
        private readonly Dictionary<WeaponDefinition, GameObject> _models = new();
        private WeaponDefinition _weapon;
        private GameObject _model;
        private bool _ready;
        private Renderer[] _renderers;
        private MaterialPropertyBlock _block;
        private float _flashUntil = -1f;
        private bool _tinted;
        private float _attackAt = -10f;
        private bool _punchLeft = true;
        private GameObject _holder;
        private Transform _holderIcon;
        private GameObject _prompt;
        private TMP_Text _promptText;
        private Transform _promptFill;

        private void Awake()
        {
            _animator = GetComponentInChildren<Animator>(true);
            if (_animator == null) return;
            foreach (var t in _animator.GetComponentsInChildren<Transform>(true))
                if (t.name == WeaponHoldIk.MountName) _mount = t;

            // The hold binds to the bones in their bind pose, so before the Animator first runs.
            if (!_animator.TryGetComponent(out _hold)) _hold = _animator.gameObject.AddComponent<WeaponHoldIk>();
            _animator.applyRootMotion = false;
            // Never culled: a body that was off screen must not be caught in its bind pose on a cut.
            _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            _animator.enabled = true;
            _lastPosition = transform.position;

            var renderers = new List<Renderer>();
            foreach (var r in _animator.GetComponentsInChildren<Renderer>(true))
                if (_mount == null || !r.transform.IsChildOf(_mount)) renderers.Add(r);
            _renderers = renderers.ToArray();
            _block = new MaterialPropertyBlock();

            var prefab = Resources.Load<GameObject>(PlatePrefab);
            if (prefab != null && ShowPlate)
            {
                _plate = Instantiate(prefab, transform);
                _plate.transform.localPosition = new Vector3(0f, PlateHeight, 0f);
                var name = _plate.transform.Find("NameBack/Name")?.GetComponent<TMP_Text>();
                if (name != null) name.text = DisplayName;
                var number = _plate.transform.Find("Badge/Number")?.GetComponent<TMP_Text>();
                if (number != null) number.text = LuckyNumber.ToString();
                _plateFill = _plate.transform.Find("NameBack/BarBack/BarFill") as RectTransform;
                if (_plateFill != null) _plateFillImage = _plateFill.GetComponent<Image>();
            }
            _ready = true;
        }

        private void OnEnable() => All.Add(this);
        private void OnDisable() => All.Remove(this);

        // ---- Weapon ------------------------------------------------------------------------------

        /// <summary>
        /// The weapon held at this moment of the timeline, and for how long it has been held (the
        /// model pops as it appears). Null is empty hands hanging by the sides. Called every frame
        /// by <see cref="TrailerWeaponTrack"/>; outside Play mode it does nothing.
        /// </summary>
        public void Hold(WeaponDefinition weapon, float heldSeconds)
        {
            if (!_ready || Dead) return;
            if (weapon != _weapon || (_model == null && weapon != null && weapon.Model != null))
            {
                _weapon = weapon;
                if (_model != null) _model.SetActive(false);
                _model = null;
                if (weapon != null && weapon.Model != null && _mount != null)
                {
                    if (!_models.TryGetValue(weapon, out _model) || _model == null)
                    {
                        _model = Instantiate(weapon.Model, _mount);
                        _model.transform.localPosition = Vector3.zero;
                        _model.transform.localRotation = Quaternion.identity;
                        _models[weapon] = _model;
                    }
                    _model.SetActive(true);
                }
                _hold.Configure(weapon);
            }
            if (_model != null)
            {
                var left = PopSeconds - heldSeconds;
                _model.transform.localScale = Vector3.one * (left > 0f && PopSeconds > 0f ? Mathf.Lerp(1f, PopScale, left / PopSeconds) : 1f);
            }
        }

        /// <summary>Where this actor's shots start: the game's rule (PlayerAvatar.MuzzlePosition), from the body, not the animated weapon.</summary>
        public Vector3 Muzzle
        {
            get
            {
                if (_weapon == null || _weapon.Melee) return transform.position + Vector3.up * 1.2f;
                if (_weapon.Model == null) return transform.TransformPoint(ThrowPoint);
                return transform.TransformPoint(_weapon.MountPosition + Quaternion.Euler(_weapon.MountEuler) * _weapon.Muzzle);
            }
        }

        /// <summary>The swing, punch or throw that goes with an attack (guns have none in the game).</summary>
        public void Attack()
        {
            _attackAt = Time.time;
            _punchLeft = !_punchLeft;
        }

        // ---- Damage ------------------------------------------------------------------------------

        /// <summary>
        /// Damage from <paramref name="by"/> (may be null), arriving from <paramref name="from"/>.
        /// A shield soaks it up first. At no health the body becomes a ragdoll thrown away from
        /// <paramref name="from"/>, <paramref name="force"/> times as hard and <paramref name="lift"/>
        /// times as high as a bullet's kill throws it.
        /// </summary>
        public void Hit(int damage, TrailerActor by, WeaponDefinition weapon, Vector3 from, float force = 1f, float lift = 1f)
        {
            if (!_ready || Dead || damage <= 0) return;
            if (Shield > 0)
            {
                var soaked = Mathf.Min(Shield, damage);
                Shield -= soaked;
                damage -= soaked;
                if (Shield <= 0 && Power == PowerUpKind.Shield) GivePowerUp(PowerUpKind.None);
            }
            if (damage <= 0) return;
            Health = Mathf.Max(0, Health - damage);
            _flashUntil = Time.time + FlashSeconds;
            if (_plateFill != null)
            {
                var max = _plateFill.anchorMax;
                max.x = Health / (float)MaxHealth;
                _plateFill.anchorMax = max;
                if (_plateFillImage != null) _plateFillImage.color = Health <= 30 ? Red : Green;
            }
            if (Health > 0) return;

            Dead = true;
            AimTarget = null;
            if (_plate != null) _plate.SetActive(false);
            if (_prompt != null) _prompt.SetActive(false);
            GivePowerUp(PowerUpKind.None);
            TrailerRagdoll.GoLimp(_animator, transform.position - from, force, lift);
            Killed?.Invoke(by, this, weapon);
        }

        // ---- Power-up ----------------------------------------------------------------------------

        /// <summary>The icon over the head and, for a shield, the bubble: the game's own, from PowerUpPadsView.</summary>
        public void GivePowerUp(PowerUpKind kind)
        {
            if (_holder != null) Destroy(_holder);
            _holder = null;
            _holderIcon = null;
            Power = kind;
            Shield = kind == PowerUpKind.Shield ? 50 : 0;
            if (kind == PowerUpKind.None || Dead) return;
            if (kind == PowerUpKind.Heal) Health = MaxHealth;
            _holder = PowerUpPadsView.BuildHolderSample(transform, Vector3.zero, (int)kind);
            if (_holder != null) _holderIcon = _holder.transform.Find("Icon");
        }

        // ---- Chest prompt ------------------------------------------------------------------------

        /// <summary>
        /// The prompt and bar the game draws over a player opening a chest (LootView.DrawPrompt),
        /// <paramref name="progress"/> 0–1 full; negative hides it.
        /// </summary>
        public void ShowOpening(float progress, bool jackpot)
        {
            if (!_ready || Dead) return;
            if (progress < 0f)
            {
                if (_prompt != null) _prompt.SetActive(false);
                return;
            }
            if (_prompt == null) BuildPrompt();
            _prompt.SetActive(true);
            _promptText.text = jackpot
                ? "Open chest (Hold E)\n<size=75%><color=#F5C63D>JACKPOT ×3</color></size>"
                : "Open chest (Hold E)";
            const float width = 1.7f, height = 0.16f, inset = 0.03f;
            var filled = (width - inset * 2f) * Mathf.Clamp01(progress);
            _promptFill.localScale = new Vector3(Mathf.Max(0.0001f, filled), height - inset * 2f, 1f);
            _promptFill.localPosition = new Vector3(-width * 0.5f + inset + filled * 0.5f, 0f, -0.01f);
        }

        private void BuildPrompt()
        {
            _prompt = new GameObject("ChestPrompt");
            _prompt.transform.SetParent(transform, false);
            _prompt.transform.localPosition = Vector3.up * 2.7f;
            _promptText = TrailerText.Label(_prompt.transform, "", 4.2f, Color.white);
            var bar = new GameObject("Bar").transform;
            bar.SetParent(_prompt.transform, false);
            bar.localPosition = new Vector3(0f, -0.21f, 0f);
            var back = TrailerText.Quad(bar, new Color(0.06f, 0.08f, 0.10f, 0.85f), 0);
            back.localScale = new Vector3(1.7f, 0.16f, 1f);
            _promptFill = TrailerText.Quad(bar, TrailerText.Gold, 1);
        }

        /// <summary>The cash figure that rises off a player (LootView.OnCashChanged).</summary>
        public void CashPopup(int amount, bool jackpot)
        {
            var text = jackpot ? $"JACKPOT\n+${amount}" : $"+${amount}";
            TrailerText.Popup(transform.position + Vector3.up * 3.3f, text, jackpot ? 7f : 5.5f, TrailerText.Gold);
        }

        // ---- Every frame -------------------------------------------------------------------------

        private void LateUpdate()
        {
            if (!_ready) return;
            if (_camera == null) _camera = Camera.main;

            // Hit flash, then grey for the dead (PlayerView).
            var flashing = Time.time < _flashUntil;
            if (flashing || Dead || _tinted)
            {
                _tinted = flashing || Dead;
                _block.SetColor(BaseColor, flashing ? FlashColor : Dead ? DeadColor : Color.white);
                foreach (var r in _renderers)
                    if (r != null) r.SetPropertyBlock(_block);
            }
            if (Dead) return;

            if (AimTarget != null)
            {
                var to = AimTarget.position - transform.position;
                to.y = 0f;
                if (to.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(to);
            }

            var dt = Time.deltaTime;
            if (dt > 0f)
            {
                var position = transform.position;
                var velocity = (position - _lastPosition) / dt;
                _lastPosition = position;
                velocity.y = 0f;
                // As Game.Client.CharacterAnimator: 1 is a full run with this weapon, and a heavier
                // weapon slows the legs by as much as it slows the player.
                var weight = _weapon != null ? Mathf.Clamp(_weapon.MoveSpeedFactor, 0.5f, 1f) : 1f;
                var local = transform.InverseTransformDirection(velocity) / Mathf.Max(0.01f, RunSpeed * weight);
                var move = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1f);
                _animator.SetFloat(MoveX, move.x, 0.08f, dt);
                _animator.SetFloat(MoveZ, move.y, 0.08f, dt);
                var amount = new Vector2(_animator.GetFloat(MoveX), _animator.GetFloat(MoveZ)).magnitude;
                _animator.speed = Mathf.Lerp(1f, weight, Mathf.Clamp01(amount));
            }

            // Swing, punch and throw, as WeaponView times them.
            var since = Time.time - _attackAt;
            float OutAndBack(float t) => t < 0f || t > 1f ? 0f : t < 0.33f ? t / 0.33f : 1f - (t - 0.33f) / 0.67f;
            _hold.Swing = _weapon != null && _weapon.Melee && !_weapon.BareHands ? OutAndBack(since / 0.22f) : 0f;
            _hold.Punch = _weapon != null && _weapon.BareHands ? OutAndBack(since / 0.24f) : 0f;
            _hold.PunchLeft = _punchLeft;
            var thrown = 0f;
            if (_weapon != null && _weapon.Thrown)
            {
                var t = since / Mathf.Max(0.1f, _weapon.FireInterval);
                if (t >= 0f && t < 0.75f)
                    thrown = t < 0.15f ? t / 0.15f : t < 0.3f ? 1f : Mathf.SmoothStep(1f, 0f, (t - 0.3f) / 0.45f);
                if (_model != null) _model.SetActive(!(t >= 0f && t < 0.6f));
            }
            _hold.Throw = thrown;

            if (_camera != null)
            {
                if (_plate != null) _plate.transform.rotation = _camera.transform.rotation;
                if (_prompt != null) _prompt.transform.rotation = _camera.transform.rotation;
            }
            if (_holderIcon != null)
            {
                _holderIcon.localPosition = new Vector3(0f, 3.55f + 0.06f * Mathf.Sin(Time.time * 2.4f), 0f);
                _holderIcon.localRotation = Quaternion.Euler(0f, Time.time * 110f, 0f);
            }
        }
    }
}
