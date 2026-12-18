using System.Collections.Generic;
using Game.Client;
using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Trailer
{
    /// <summary>
    /// The game's HUD in the staged gameplay: the real prefab (Resources/UI_HUD) and the real map
    /// (Game.Client.MapOverlay), filled in by hand the way Game.Client.HudController fills them
    /// from a match (that script hides the HUD when there is no network session). What it shows
    /// comes from the <see cref="TrailerHudTrack"/>: whose HUD it is, how many are alive, the
    /// clock, the zone, the roll. Kills made while it is up go into the kill feed and come off
    /// the alive count.
    /// </summary>
    public sealed class TrailerHud : MonoBehaviour
    {
        private const float FeedSeconds = 6f, TumbleSeconds = 1f, TumbleDegrees = 1260f;
        /// <summary>Seconds the map takes to come up and to go, and the size its frame starts from.</summary>
        private const float MapInSeconds = 0.28f, MapOutSeconds = 0.22f, MapFromScale = 0.9f;
        private static readonly Color Yellow = new Color32(0xF5, 0xC6, 0x3D, 0xFF);
        private static readonly Color Red = new Color32(0xE2, 0x4B, 0x41, 0xFF);
        private static readonly Color Green = new Color32(0x4C, 0xD1, 0x37, 0xFF);

        /// <summary>What one clip of the HUD track says. Times are at the start of the clip and run on from there.</summary>
        public struct State
        {
            public TrailerActor Player;
            public int Alive, Participants;
            public float ClockSeconds, ZoneSeconds, RollIn, RollWindow;
            public int Roll, NextRoll;
        }

        private GameObject _hud;
        private TMP_Text _alive, _time, _zone, _number, _name, _healthText, _weaponName, _ammoValue, _ammoMax, _rollValue;
        private Image _zoneIcon, _healthFillImage, _weaponIcon, _ring;
        private RectTransform _healthFill, _ammoFill, _dieRect;
        private DieGraphic _die;
        private MapOverlay _map;
        private readonly Transform[] _rows = new Transform[5];
        private readonly List<(string Killer, string Victim, Sprite Icon, float At)> _feed = new();
        private int _killsSinceShown;
        private bool _shown, _mapOpen, _mapWanted;
        private float _mapShown;
        private CanvasGroup _mapGroup;
        private Transform _mapFrame;
        private TrailerActor _player;
        private Vector3 _tumbleAxis = Vector3.one.normalized;

        private void Awake()
        {
            var prefab = Resources.Load<GameObject>("UI_HUD");
            if (prefab == null) return;
            _hud = Instantiate(prefab, transform);
            T Find<T>(string path) where T : Component
            {
                var t = _hud.transform.Find(path);
                return t != null ? t.GetComponent<T>() : null;
            }
            _alive = Find<TMP_Text>("Stats/AliveText");
            _time = Find<TMP_Text>("Stats/TimeValue");
            _zone = Find<TMP_Text>("Stats/ZoneText");
            _zoneIcon = Find<Image>("Stats/ZoneIcon");
            _number = Find<TMP_Text>("Player/Badge/Number");
            _name = Find<TMP_Text>("Player/NameText");
            _healthFill = Find<RectTransform>("Player/HealthBack/HealthFill");
            _healthFillImage = Find<Image>("Player/HealthBack/HealthFill");
            _healthText = Find<TMP_Text>("Player/HealthText");
            _weaponIcon = Find<Image>("Weapon/Icon");
            _weaponName = Find<TMP_Text>("Weapon/WeaponName");
            _ammoFill = Find<RectTransform>("Weapon/AmmoBack/AmmoFill");
            _ammoValue = Find<TMP_Text>("Weapon/AmmoValue");
            _ammoMax = Find<TMP_Text>("Weapon/AmmoMax");
            _ring = Find<Image>("Roll/Ring");
            _rollValue = Find<TMP_Text>("Roll/RollValue");
            _dieRect = Find<RectTransform>("Roll/Die");
            if (_dieRect != null) _die = _dieRect.gameObject.AddComponent<DieGraphic>();
            for (var i = 0; i < _rows.Length; i++) _rows[i] = _hud.transform.Find($"KillFeed/Row{i}");

            // The prefab is saved with sample content showing.
            foreach (var path in new[] { "Spectate", "CenterText", "WarningText" })
            {
                var t = _hud.transform.Find(path);
                if (t != null) t.gameObject.SetActive(false);
            }

            if (_weaponName != null)
            {
                _map = _hud.AddComponent<MapOverlay>();
                _map.Init((RectTransform)_hud.transform, _weaponName);
                // Its own Update closes the map when there is no match; it is opened by hand below.
                _map.enabled = false;
            }
            _hud.SetActive(false);
            TrailerActor.Killed += OnKilled;
        }

        private void OnDestroy() => TrailerActor.Killed -= OnKilled;

        private void OnKilled(TrailerActor killer, TrailerActor victim, WeaponDefinition weapon)
        {
            if (!_shown) return;
            _killsSinceShown++;
            _feed.Insert(0, (killer != null ? killer.DisplayName : "Zone", victim.DisplayName, weapon != null ? weapon.Icon : null, Time.time));
            if (_feed.Count > _rows.Length) _feed.RemoveAt(_feed.Count - 1);
        }

        public void Hide()
        {
            if (!_shown || _hud == null) return;
            _shown = false;
            _hud.SetActive(false);
        }

        /// <summary>Draws the HUD for <paramref name="state"/>, <paramref name="since"/> seconds into its clip.</summary>
        public void Show(State state, float since, bool newClip)
        {
            if (_hud == null) return;
            if (!_shown || newClip)
            {
                _shown = true;
                _hud.SetActive(true);
                _killsSinceShown = 0;
                _feed.Clear();
            }
            _player = state.Player;

            var alive = Mathf.Max(1, state.Alive - _killsSinceShown);
            if (_alive != null) _alive.text = $"<b>{alive}</b> <color=#E3E8EF>/ {state.Participants}</color>  <cspace=0.08em>ALIVE</cspace>";
            var clock = Mathf.Max(0, Mathf.CeilToInt(state.ClockSeconds - since));
            if (_time != null) _time.text = $"{clock / 60:00}:{clock % 60:00}";
            var zone = Mathf.CeilToInt(state.ZoneSeconds - since);
            if (_zone != null)
                _zone.text = zone > 0 ? $"<color=#E24B41>Zone closing</color>  <color=#F5C63D><b>{zone}s</b></color>" : "<color=#E24B41>Zone closed</color>";
            if (_zoneIcon != null) _zoneIcon.color = Red;

            var player = state.Player;
            if (player != null)
            {
                if (_number != null) _number.text = player.LuckyNumber.ToString();
                if (_name != null) _name.text = player.DisplayName.ToUpperInvariant();
                if (_healthFill != null)
                {
                    var max = _healthFill.anchorMax;
                    max.x = player.Health / 100f;
                    _healthFill.anchorMax = max;
                }
                if (_healthFillImage != null) _healthFillImage.color = player.Health <= 30 ? Red : Green;
                if (_healthText != null) _healthText.text = $"{player.Health} <color=#C9D1DC>/ 100</color>";

                var weapon = player.Weapon;
                if (_weaponIcon != null)
                {
                    _weaponIcon.enabled = weapon != null && weapon.Icon != null;
                    if (_weaponIcon.enabled) _weaponIcon.sprite = weapon.Icon;
                }
                if (_weaponName != null) _weaponName.text = weapon != null ? weapon.DisplayName.ToUpperInvariant() : "–";
                // The staged shots do not count rounds: the bar stays full, as it does for a melee weapon.
                if (_ammoFill != null)
                {
                    var max = _ammoFill.anchorMax;
                    max.x = 1f;
                    _ammoFill.anchorMax = max;
                }
                if (_ammoValue != null) _ammoValue.text = "";
                if (_ammoMax != null) _ammoMax.text = "";
            }

            // The roll: the ring runs down, the die tumbles onto the next number, the ring starts again.
            var window = Mathf.Max(1f, state.RollWindow);
            var toRoll = state.RollIn - since;
            var rolled = toRoll <= 0f;
            var sinceRoll = -toRoll;
            if (rolled) toRoll += window;
            var telegraph = !rolled && toRoll <= 3f;
            if (_ring != null)
            {
                _ring.fillAmount = Mathf.Clamp01(toRoll / window);
                _ring.color = telegraph ? Red : Yellow;
            }
            if (_rollValue != null)
            {
                _rollValue.text = $"{Mathf.CeilToInt(toRoll)}s";
                _rollValue.color = telegraph ? Red : Color.white;
            }
            if (_die != null)
            {
                var face = rolled ? state.NextRoll : state.Roll;
                var rest = DieGraphic.Rest(face != 0 ? face : 1);
                var rotation = rest;
                var scale = 1f;
                if (rolled && sinceRoll < TumbleSeconds)
                {
                    var t = sinceRoll / TumbleSeconds;
                    var left = 1f - t;
                    rotation = rest * Quaternion.AngleAxis(left * left * left * TumbleDegrees, _tumbleAxis);
                    scale += 0.16f * Mathf.Sin(t * Mathf.PI);
                }
                else if (telegraph)
                {
                    var swing = 5f + 13f * (1f - Mathf.Clamp01(toRoll / 3f));
                    rotation = rest * Quaternion.Euler(Mathf.Sin(Time.time * 31f) * swing, Mathf.Sin(Time.time * 23f + 1f) * swing, Mathf.Sin(Time.time * 17f) * swing * 0.5f);
                }
                _die.Rotation = rotation;
                _die.Alpha = 1f;
                _dieRect.localScale = Vector3.one * scale;
            }

            for (var i = 0; i < _rows.Length; i++)
            {
                var row = _rows[i];
                if (row == null) continue;
                var on = i < _feed.Count && Time.time - _feed[i].At < FeedSeconds;
                if (row.gameObject.activeSelf != on) row.gameObject.SetActive(on);
                if (!on) continue;
                var killer = row.Find("Killer")?.GetComponent<TMP_Text>();
                var victim = row.Find("Victim")?.GetComponent<TMP_Text>();
                var icon = row.Find("Icon")?.GetComponent<Image>();
                if (killer != null) killer.text = _feed[i].Killer;
                if (victim != null) victim.text = _feed[i].Victim;
                if (icon != null)
                {
                    icon.enabled = _feed[i].Icon != null;
                    if (icon.enabled) icon.sprite = _feed[i].Icon;
                }
            }
        }

        /// <summary>
        /// Opens the game's map over the HUD with this circle and these pads on it (MapOverlay.Preview).
        /// Called every frame the map is wanted. The game shows its map at once; for the film it
        /// fades in while its frame grows the last tenth, and goes the same way (<see cref="LateUpdate"/>).
        /// </summary>
        public void OpenMap(Vector3 centre, float radius, float targetRadius, Vector3[] pads)
        {
            if (_map == null || _player == null) return;
            _mapWanted = true;
            if (_mapOpen) return;
            _mapOpen = true;
            _mapShown = 0f;
            _map.Preview(centre, radius, targetRadius, pads ?? new Vector3[0], _player.transform.position, _player.transform.eulerAngles.y);
            if (_mapGroup == null)
            {
                var root = _hud.transform.Find("MapOverlay");
                if (root != null)
                {
                    _mapGroup = root.gameObject.AddComponent<CanvasGroup>();
                    _mapGroup.interactable = false;
                    _mapGroup.blocksRaycasts = false;
                    _mapFrame = root.Find("Frame");
                }
            }
            ApplyMapShown();
        }

        /// <summary>The map is no longer wanted: it fades out, then closes.</summary>
        public void CloseMap() => _mapWanted = false;

        private void LateUpdate()
        {
            if (!_mapOpen) return;
            var seconds = _mapWanted ? MapInSeconds : MapOutSeconds;
            _mapShown = Mathf.MoveTowards(_mapShown, _mapWanted ? 1f : 0f, Time.deltaTime / seconds);
            ApplyMapShown();
            if (_mapWanted || _mapShown > 0f) return;
            _mapOpen = false;
            // Its OnDisable is what hides the map.
            _map.enabled = true;
            _map.enabled = false;
        }

        private void ApplyMapShown()
        {
            // Ease out: quick at first, settling.
            var eased = 1f - (1f - _mapShown) * (1f - _mapShown);
            if (_mapGroup != null) _mapGroup.alpha = eased;
            if (_mapFrame != null) _mapFrame.localScale = Vector3.one * Mathf.Lerp(MapFromScale, 1f, eased);
        }
    }
}
