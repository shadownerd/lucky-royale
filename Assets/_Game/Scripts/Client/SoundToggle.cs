using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// "SOUND ON / OFF" in the bottom right corner of the main menu, the twin of the version line
    /// in the bottom left (it copies that line's font, size and colour). Clicking it does what
    /// the M key does anywhere (<see cref="GameAudio.SetMuted"/>). Built in code on the menu's
    /// canvas, so the UI_Menu prefab is not touched. Hidden while the lobby or the leaderboard is up.
    /// </summary>
    public sealed class SoundToggle : MonoBehaviour
    {
        private GameObject _root;
        private TMP_Text _label;

        /// <param name="ui">The menu's canvas root (the UI_Menu instance).</param>
        public void Init(Transform ui)
        {
            var version = ui.Find("Version") != null ? ui.Find("Version").GetComponent<TMP_Text>() : null;

            _root = new GameObject("Sound", typeof(RectTransform));
            _root.transform.SetParent(ui, false);
            _label = _root.AddComponent<TextMeshProUGUI>();
            if (version != null)
            {
                _label.font = version.font;
                _label.fontSharedMaterial = version.fontSharedMaterial;
                _label.fontSize = version.fontSize;
                _label.fontStyle = version.fontStyle;
                _label.color = version.color;
            }
            else
            {
                _label.fontSize = 24f;
                _label.fontStyle = FontStyles.Bold;
            }
            _label.alignment = TextAlignmentOptions.BottomRight;
            _label.textWrappingMode = TextWrappingModes.NoWrap;
            _label.raycastTarget = true;

            var rect = _label.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-48f, 44f);
            rect.sizeDelta = new Vector2(300f, 40f);

            var button = _root.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = _label;
            button.onClick.AddListener(() => GameAudio.SetMuted(!GameAudio.Muted));
            _root.AddComponent<MenuButtonFx>();

            GameAudio.MutedChanged += Draw;
            Draw();
        }

        private void OnDestroy() => GameAudio.MutedChanged -= Draw;

        private void Update()
        {
            if (_root == null) return;
            var show = !LobbyController.Showing && !LeaderboardScreen.Showing;
            if (_root.activeSelf != show) _root.SetActive(show);
        }

        private void Draw()
        {
            if (_label != null) _label.text = GameAudio.Muted ? "SOUND OFF  ·  M" : "SOUND ON  ·  M";
        }
    }
}
