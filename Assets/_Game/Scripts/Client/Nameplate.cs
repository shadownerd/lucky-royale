using Game.Shared;
using TMPro;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// World-space uGUI plate over an avatar (Resources/UI_Nameplate): lucky-number badge,
    /// name, health bar.
    /// Faces the camera every frame; hidden while the avatar is dead, and always on the avatar
    /// this peer plays: only other players and bots wear one (so everyone does while you spectate).
    /// Attached at runtime by <see cref="ClientBootstrap"/>.
    /// </summary>
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class Nameplate : MonoBehaviour
    {
        private const string PrefabName = "UI_Nameplate";
        private static readonly Vector3 Offset = new(0f, 2.7f, 0f);
        private static GameObject s_Prefab;

        private PlayerAvatar _avatar;
        private GameObject _plate;
        private TMP_Text _name, _number;
        private UnityEngine.UI.Image _badge;
        private static readonly Color Green = new Color32(0x4C, 0xD1, 0x37, 0xFF);
        private static readonly Color Red = new Color32(0xE2, 0x4B, 0x41, 0xFF);
        private UnityEngine.UI.Image _fillImage;
        private RectTransform _fill;
        private Camera _camera;

        private void Start()
        {
            _avatar = GetComponent<PlayerAvatar>();
            if (s_Prefab == null) s_Prefab = Resources.Load<GameObject>(PrefabName);
            if (s_Prefab == null) { enabled = false; return; }

            // Parent to the avatar root, not the visual root, so it does not tip over on death.
            _plate = Instantiate(s_Prefab, transform);
            _plate.transform.localPosition = Offset;
            _name = _plate.transform.Find("NameBack/Name")?.GetComponent<TMP_Text>();
            _badge = _plate.transform.Find("Badge")?.GetComponent<UnityEngine.UI.Image>();
            _number = _plate.transform.Find("Badge/Number")?.GetComponent<TMP_Text>();
            _fill = _plate.transform.Find("NameBack/BarBack/BarFill") as RectTransform;
            if (_fill != null) _fillImage = _fill.GetComponent<UnityEngine.UI.Image>();
        }

        private void LateUpdate()
        {
            if (_plate == null) return;

            // Your own avatar carries no plate (Sahan, 2026-11-13): the HUD already says who you
            // are, and the space over your head is where the chest prompt goes (LootView).
            var alive = _avatar.IsAlive.Value && !_avatar.IsLocalHuman;
            if (_plate.activeSelf != alive) _plate.SetActive(alive);
            if (!alive) return;

            if (_camera == null) _camera = Camera.main;
            if (_camera != null) _plate.transform.rotation = _camera.transform.rotation;

            if (_name != null)
            {
                var label = _avatar.DisplayName;
                if (_name.text != label) _name.text = label;
            }

            // The lucky number is public knowledge (GAME_DESIGN.md §4.1).
            var lucky = _avatar.LuckyNumber.Value;
            if (_badge != null && _badge.gameObject.activeSelf != (lucky != 0)) _badge.gameObject.SetActive(lucky != 0);
            if (_number != null && lucky != 0)
            {
                var text = lucky.ToString();
                if (_number.text != text) _number.text = text;
            }

            if (_fill != null)
            {
                var max = _fill.anchorMax;
                max.x = Mathf.Clamp01(_avatar.Health.Value / (float)PlayerAvatar.MaxHealth);
                _fill.anchorMax = max;
                if (_fillImage != null) _fillImage.color = _avatar.Health.Value <= 30 ? Red : Green;
            }
        }
    }
}
