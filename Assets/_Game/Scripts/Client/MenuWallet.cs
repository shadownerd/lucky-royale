using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// The top right corner of the main menu (GAME_DESIGN.md §4.7), after Sahan's mock-up of
    /// 2026-11-13: this player's name in large white letters, and under it a dark pill with
    /// their cash ("$852") and rank ("Rank #1"). No card behind the name.
    /// Built here in code and hung on the menu's canvas, so the UI_Menu prefab is not touched.
    /// Hidden while the lobby, the leaderboard page (<see cref="LeaderboardScreen"/>) or the
    /// How To Play panel is up (the panel reaches into this corner). Fed by <see cref="ProfileClient"/>.
    /// </summary>
    public sealed class MenuWallet : MonoBehaviour
    {
        private const float Right = 48f, Top = 34f, NameHeight = 62f, PillHeight = 64f, PillPad = 30f, Gap = 20f;
        private static readonly Color PillFace = new Color32(0x0F, 0x3A, 0x33, 0xF2);
        private static readonly Color PillRim = new Color32(0x2F, 0x80, 0x68, 0xFF);
        private static readonly Color Yellow = new Color32(0xFF, 0xCE, 0x35, 0xFF);
        private static readonly Color Soft = new Color32(0xE4, 0xEA, 0xF0, 0xFF);
        private static readonly Color Shade = new Color(0f, 0f, 0f, 0.55f);

        private GameObject _card, _howTo;
        private TMP_FontAsset _font;
        private TMP_Text _cash, _rank, _name, _nameShade;
        private RectTransform _pill, _divider;

        /// <param name="ui">The menu's canvas root (the UI_Menu instance).</param>
        public void Init(Transform ui)
        {
            // Any text of the menu will do for the font; the version line is always there.
            var sample = ui.GetComponentInChildren<TMP_Text>(true);
            _font = sample != null ? sample.font : null;
            var howTo = ui.Find("HowToPanel");
            _howTo = howTo != null ? howTo.gameObject : null;

            var root = new GameObject("Wallet", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(ui, false);
            root.anchorMin = root.anchorMax = root.pivot = Vector2.one;
            root.anchoredPosition = new Vector2(-Right, -Top);
            root.sizeDelta = new Vector2(620f, NameHeight + 8f + PillHeight);
            _card = root.gameObject;

            // The name stands on the bright street with nothing behind it: a dark copy, a little
            // down and right, keeps it readable (a TMP underlay would need its own shader variant in the build).
            _nameShade = Text("NameShade", root, "", 50f, Shade, TextAlignmentOptions.Right, 0f, NameHeight);
            _nameShade.rectTransform.anchoredPosition += new Vector2(2.5f, -3f);
            _name = Text("Name", root, "", 50f, Color.white, TextAlignmentOptions.Right, 0f, NameHeight);
            foreach (var text in new[] { _name, _nameShade })
            {
                text.fontStyle = FontStyles.Bold;
                // A long name gets smaller letters rather than being cut off.
                text.enableAutoSizing = true;
                text.fontSizeMax = 50f;
                text.fontSizeMin = 22f;
                text.richText = false;
            }

            // The pill: a rim and a face, both a disc stretched sideways; as wide as what it holds (Show).
            var round = Pill();
            _pill = Box("Pill", root, PillRim, round);
            _pill.anchorMin = _pill.anchorMax = _pill.pivot = Vector2.one;
            _pill.anchoredPosition = new Vector2(0f, -(NameHeight + 8f));
            _pill.sizeDelta = new Vector2(300f, PillHeight);
            var face = Box("Face", _pill, PillFace, round);
            face.anchorMin = Vector2.zero;
            face.anchorMax = Vector2.one;
            face.offsetMin = new Vector2(2.5f, 2.5f);
            face.offsetMax = new Vector2(-2.5f, -2.5f);

            _cash = Inline("Cash", _pill, 31f, Yellow, TextAlignmentOptions.Left);
            _cash.fontStyle = FontStyles.Bold;
            _cash.rectTransform.anchorMin = _cash.rectTransform.anchorMax = new Vector2(0f, 0.5f);
            _cash.rectTransform.pivot = new Vector2(0f, 0.5f);
            _cash.rectTransform.anchoredPosition = new Vector2(PillPad, 0f);
            _rank = Inline("Rank", _pill, 28f, Soft, TextAlignmentOptions.Right);
            _rank.rectTransform.anchorMin = _rank.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            _rank.rectTransform.pivot = new Vector2(1f, 0.5f);
            _rank.rectTransform.anchoredPosition = new Vector2(-PillPad, 0f);
            _divider = Box("Divider", _pill, new Color(1f, 1f, 1f, 0.75f), null);
            _divider.anchorMin = _divider.anchorMax = new Vector2(0f, 0.5f);
            _divider.pivot = new Vector2(0.5f, 0.5f);
            _divider.sizeDelta = new Vector2(2f, 30f);

            ProfileClient.Changed += Draw;
            Draw();
        }

        private void OnDestroy() => ProfileClient.Changed -= Draw;

        private void Update()
        {
            if (_card == null) return;
            var show = !LobbyController.Showing && !LeaderboardScreen.Showing && (_howTo == null || !_howTo.activeInHierarchy);
            if (_card.activeSelf != show) _card.SetActive(show);
        }

        private void Draw() => Show(ProfileClient.Profile, ProfileClient.PlayerName);

        /// <summary>Fills the corner. Public so an editor preview can show it with made-up numbers.</summary>
        /// <param name="typedName">The name the player typed; without one, the name the server has on record.</param>
        public void Show(PlayerProfile profile, string typedName)
        {
            if (_card == null) return;
            _name.text = _nameShade.text = !string.IsNullOrEmpty(typedName) ? typedName : profile != null && !string.IsNullOrEmpty(profile.name) ? profile.name : "Player";
            _cash.text = profile != null ? $"${profile.balance:N0}" : "$–";
            _rank.text = profile == null ? "" : profile.rank > 0 ? $"Rank  <b><color=#FFCE35>#{profile.rank}</color></b>" : "Unranked";

            // Cash | rank, the pill just wide enough; with nothing known yet, the cash alone.
            var cashWidth = _cash.GetPreferredValues(_cash.text).x;
            var rankWidth = string.IsNullOrEmpty(_rank.text) ? 0f : _rank.GetPreferredValues(_rank.text).x;
            _cash.rectTransform.sizeDelta = new Vector2(cashWidth + 2f, PillHeight);
            _rank.rectTransform.sizeDelta = new Vector2(rankWidth + 2f, PillHeight);
            var hasRank = rankWidth > 0f;
            _divider.gameObject.SetActive(hasRank);
            _divider.anchoredPosition = new Vector2(PillPad + cashWidth + Gap, 0f);
            _pill.sizeDelta = new Vector2(PillPad * 2f + cashWidth + (hasRank ? Gap * 2f + rankWidth : 0f), PillHeight);
        }

        // ---- Building ------------------------------------------------------------------------------

        private static RectTransform Box(string name, Transform parent, Color color, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            if (sprite != null)
            {
                image.sprite = sprite;
                image.type = Image.Type.Sliced;
            }
            return (RectTransform)go.transform;
        }

        /// <summary>A white disc with sliced borders: stretched sideways it is a pill of any length.</summary>
        private static Sprite Pill()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[size * size];
            const float radius = size * 0.5f;
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var distance = Mathf.Sqrt((x + 0.5f - radius) * (x + 0.5f - radius) + (y + 0.5f - radius) * (y + 0.5f - radius));
                var alpha = Mathf.Clamp01(radius - distance);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(alpha * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            const float border = size * 0.5f - 1f;
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
        }

        /// <summary>A piece of text inside the pill; the caller anchors and sizes it.</summary>
        private TMP_Text Inline(string name, Transform parent, float size, Color color, TextAlignmentOptions align)
        {
            var text = Text(name, parent, "", size, color, align, 0f, PillHeight);
            text.overflowMode = TextOverflowModes.Overflow;
            return text;
        }

        /// <summary>A line of text across its parent, <paramref name="y"/> below its top edge.</summary>
        private TMP_Text Text(string name, Transform parent, string value, float size, Color color, TextAlignmentOptions align, float y, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            if (_font != null) text.font = _font;
            text.fontSize = size;
            text.color = color;
            text.alignment = align;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            text.text = value;
            var rect = text.rectTransform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, y);
            rect.sizeDelta = new Vector2(0f, height);
            return text;
        }
    }
}
