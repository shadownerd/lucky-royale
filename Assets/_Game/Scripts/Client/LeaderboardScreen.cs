using System.Collections.Generic;
using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// The leaderboard page of the main menu (GAME_DESIGN.md §4.7; Sahan's mock-up, 2026-11-13):
    /// a card in the middle with RANK, PLAYER and GOLD, the top earners best first, the first
    /// three ranks in gold, silver and bronze, and this player's own row lit up and marked YOU.
    /// Somebody who is not among the top rows still sees themselves, in the last row with
    /// their real rank. Every time the page is opened it asks the server again
    /// (<see cref="ProfileClient.Refresh"/>), so it is never older than the visit.
    ///
    /// Opened from the menu's LEADERBOARD button, closed with BACK. Built in code on the
    /// menu's canvas; the small logo, the title's font, the card's rounded sprite and BACK are
    /// borrowed from the character screen of Resources/UI_Menu, which is not touched.
    /// </summary>
    public sealed class LeaderboardScreen : MonoBehaviour
    {
        private const int Rows = 8;
        private const float Width = 1110f, Pad = 44f, TitleBand = 132f, HeaderHeight = 64f, RowHeight = 68f;
        private const float RankX = 62f, PlayerX = 232f, GoldRight = 24f;

        private static readonly Color Cream = new Color32(0xFF, 0xF4, 0xDC, 0xFF);
        private static readonly Color Soft = new Color32(0xD8, 0xE4, 0xDC, 0xFF);
        private static readonly Color Yellow = new Color32(0xFF, 0xCE, 0x35, 0xFF);
        private static readonly Color Silver = new Color32(0xC4, 0xCE, 0xD6, 0xFF);
        private static readonly Color Bronze = new Color32(0xE0, 0x8E, 0x3C, 0xFF);
        private static readonly Color Rim = new Color32(0x2F, 0x80, 0x68, 0xFF);
        private static readonly Color Face = new Color32(0x0F, 0x3A, 0x33, 0xF4);
        private static readonly Color HeaderBand = new Color32(0x1F, 0x5C, 0x4B, 0xFF);
        private static readonly Color OddBand = new Color32(0x14, 0x47, 0x3C, 0xFF);
        private static readonly Color MineBand = new Color32(0x3A, 0x80, 0x5E, 0xFF);

        private struct Row
        {
            public Image Band;
            public GameObject Bar;
            public TMP_Text Rank, Player, Gold;
        }

        private Transform _ui;
        private GameObject _panel;
        private Transform _logo, _cardRoot, _back;
        private TMP_Text _note;
        private readonly List<Row> _rows = new();

        public bool IsOpen { get; private set; }
        /// <summary>The page is up (the wallet card steps aside).</summary>
        public static bool Showing { get; private set; }

        public void Init(Transform ui)
        {
            _ui = ui;
            var character = ui.Find("Character");
            var sampleTitle = character != null ? character.Find("Title")?.GetComponent<TMP_Text>() : null;
            var sampleLine = character != null ? character.Find("Subtitle")?.GetComponent<TMP_Text>() : null;
            var rounded = character != null ? character.Find("Card")?.GetComponent<Image>()?.sprite : null;
            var bold = sampleTitle != null ? sampleTitle.font : null;
            var plain = sampleLine != null ? sampleLine.font : bold;

            _panel = new GameObject("Leaderboard", typeof(RectTransform));
            var panel = (RectTransform)_panel.transform;
            panel.SetParent(ui, false);
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.one;
            panel.offsetMin = panel.offsetMax = Vector2.zero;

            // The small logo and BACK sit where the character screen has them.
            if (character != null && character.Find("Logo") != null) _logo = Instantiate(character.Find("Logo"), panel);
            if (character != null && character.Find("Back") != null)
            {
                _back = Instantiate(character.Find("Back"), panel);
                if (_back.TryGetComponent<Button>(out var button))
                {
                    button.onClick.RemoveAllListeners();
                    button.onClick.AddListener(() => Close());
                }
                if (!_back.TryGetComponent<MenuButtonFx>(out _)) _back.gameObject.AddComponent<MenuButtonFx>();
            }

            var height = TitleBand + HeaderHeight + Rows * RowHeight + Pad;
            var rim = Box("Card", panel, Rim, rounded);
            rim.anchorMin = rim.anchorMax = rim.pivot = new Vector2(0.5f, 0.5f);
            rim.anchoredPosition = new Vector2(0f, 20f);
            rim.sizeDelta = new Vector2(Width, height);
            _cardRoot = rim;
            var face = Box("Back", rim, Face, rounded);
            face.anchorMin = Vector2.zero;
            face.anchorMax = Vector2.one;
            face.offsetMin = new Vector2(3f, 3f);
            face.offsetMax = new Vector2(-3f, -3f);

            var title = Text("Title", face, bold, "LEADERBOARD", 68f, Cream, TextAlignmentOptions.Left, Pad + 10f, -34f, 80f);
            title.fontStyle = FontStyles.Bold;
            _note = Text("Note", face, plain, "Total cash collected", 30f, Soft, TextAlignmentOptions.Right, Pad, -58f, 44f);

            var y = -TitleBand;
            var header = Band("Header", face, HeaderBand, rounded, y, HeaderHeight);
            Text("Rank", header, bold, "RANK", 28f, Soft, TextAlignmentOptions.Left, 30f, -12f, 40f).fontStyle = FontStyles.Bold;
            Text("Player", header, bold, "PLAYER", 28f, Soft, TextAlignmentOptions.Left, PlayerX - Pad, -12f, 40f).fontStyle = FontStyles.Bold;
            Text("Gold", header, bold, "CASH", 28f, Soft, TextAlignmentOptions.Right, GoldRight, -12f, 40f).fontStyle = FontStyles.Bold;
            y -= HeaderHeight;

            for (var i = 0; i < Rows; i++)
            {
                var band = Band($"Row{i}", face, OddBand, rounded, y, RowHeight - 6f);
                var bar = Box("Bar", band, Yellow, null);
                bar.anchorMin = new Vector2(0f, 0f);
                bar.anchorMax = new Vector2(0f, 1f);
                bar.pivot = new Vector2(0f, 0.5f);
                bar.sizeDelta = new Vector2(7f, 0f);
                bar.anchoredPosition = Vector2.zero;
                var row = new Row
                {
                    Band = band.GetComponent<Image>(),
                    Bar = bar.gameObject,
                    Rank = Text("Rank", band, bold, "", 40f, Cream, TextAlignmentOptions.Left, RankX - 6f, -8f, 50f),
                    Player = Text("Player", band, bold, "", 34f, Cream, TextAlignmentOptions.Left, PlayerX - Pad, -10f, 46f),
                    Gold = Text("Gold", band, bold, "", 36f, Cream, TextAlignmentOptions.Right, GoldRight, -9f, 48f),
                };
                row.Rank.fontStyle = row.Player.fontStyle = row.Gold.fontStyle = FontStyles.Bold;
                row.Player.characterSpacing = 3f;
                // The name gives way to the amount, never the other way round.
                row.Player.rectTransform.offsetMax = new Vector2(-250f, row.Player.rectTransform.offsetMax.y);
                _rows.Add(row);
                y -= RowHeight;
            }

            _panel.SetActive(false);
            ProfileClient.Changed += Draw;
        }

        private void OnDestroy()
        {
            ProfileClient.Changed -= Draw;
            if (IsOpen) Showing = false;
        }

        public void Open()
        {
            if (IsOpen || _panel == null) return;
            IsOpen = true;
            Showing = true;

            // Asked afresh on every visit; what was known before stands until the answer is in.
            if (ProfileClient.Instance != null) ProfileClient.Instance.Refresh();
            Draw();

            var left = new Vector2(-90f, 0f);
            UiSlide.Out(_ui.Find("Buttons"), left);
            UiSlide.Out(_ui.Find("Logo"), left);
            _panel.SetActive(true);
            UiSlide.In(_logo, left, 0.12f);
            UiSlide.In(_cardRoot, new Vector2(0f, -50f), 0.16f);
            UiSlide.In(_back, left, 0.24f);
        }

        public void Close(bool instantly = false)
        {
            if (!IsOpen) return;
            IsOpen = false;
            Showing = false;
            if (instantly)
            {
                _panel.SetActive(false);
                return;
            }
            var left = new Vector2(-90f, 0f);
            UiSlide.Out(_logo, left);
            UiSlide.Out(_cardRoot, new Vector2(0f, -50f));
            UiSlide.Out(_back, left);
            UiSlide.In(_ui.Find("Logo"), left, 0.12f);
            UiSlide.In(_ui.Find("Buttons"), left, 0.2f);
        }

        private void Draw()
        {
            if (!IsOpen) return;
#if UNITY_EDITOR
            // For recording the trailer only (never in a build): a full, made-up board with this
            // player third on it. Switched by Lucky Number > Trailer > Fake Leaderboard.
            if (UnityEditor.EditorPrefs.GetBool(FakeBoardPref, false))
            {
                ShowFake();
                return;
            }
#endif
            Show(ProfileClient.Profile, ProfileClient.Board, ProfileClient.PlayerId.Substring(0, 4));
        }

#if UNITY_EDITOR
        /// <summary>EditorPrefs key of the trailer's made-up board (see <see cref="Draw"/>).</summary>
        public const string FakeBoardPref = "LuckyNumber.Trailer.FakeBoard";

        private void ShowFake()
        {
            const string me = "self";
            var real = ProfileClient.Profile;
            var myName = real != null && !string.IsNullOrEmpty(real.name) ? real.name : "Sunny";
            var rows = new (string Name, int Cash)[]
            {
                ("Mango", 48250), ("Blitz", 41900), (null, 37640), ("Noodle", 33120),
                ("Pepper", 28475), ("Ziggy", 24300), ("Waffle", 19860), ("Ghost", 15240),
            };
            var board = new Leaderboard { entries = new LeaderboardEntry[rows.Length] };
            for (var i = 0; i < rows.Length; i++)
            {
                var mine = rows[i].Name == null;
                board.entries[i] = new LeaderboardEntry { name = mine ? myName : rows[i].Name, earned = rows[i].Cash, tag = mine ? me : "fake" };
            }
            Show(new PlayerProfile { name = myName, earned = 37640, rank = 3 }, board, me);
        }
#endif

        /// <summary>For an editor preview (no Play mode, so nothing slides): the page as it stands when open, with made-up numbers.</summary>
        public void ShowForPreview(PlayerProfile profile, Leaderboard board, string myTag)
        {
            if (_panel == null) return;
            _panel.SetActive(true);
            _ui.Find("Buttons")?.gameObject.SetActive(false);
            _ui.Find("Logo")?.gameObject.SetActive(false);
            Show(profile, board, myTag);
        }

        private void Show(PlayerProfile profile, Leaderboard board, string myTag)
        {
            var entries = board != null && board.entries != null ? board.entries : System.Array.Empty<LeaderboardEntry>();
            _note.text = board == null ? "Not available right now" : entries.Length == 0 ? "Nobody has banked any cash yet" : "Total cash collected";

            // Is this player among the rows shown? If not, and they are ranked, they take the last row.
            var mine = -1;
            for (var i = 0; i < entries.Length && i < Rows; i++)
                if (!string.IsNullOrEmpty(myTag) && entries[i].tag == myTag) { mine = i; break; }
            var appended = mine < 0 && profile != null && profile.rank > 0;

            for (var i = 0; i < Rows; i++)
            {
                var row = _rows[i];
                var rank = i + 1;
                string name = null;
                var gold = 0;
                var isMine = i == mine;
                if (appended && i == Rows - 1)
                {
                    rank = profile.rank;
                    name = profile.name;
                    gold = profile.earned;
                    isMine = true;
                }
                else if (i < entries.Length)
                {
                    name = entries[i].name;
                    gold = entries[i].earned;
                }

                var filled = name != null;
                row.Band.color = isMine ? MineBand : i % 2 == 1 ? OddBand : Color.clear;
                row.Bar.SetActive(isMine);
                row.Rank.text = filled ? rank.ToString() : "";
                row.Rank.color = rank == 1 ? Yellow : rank == 2 ? Silver : rank == 3 ? Bronze : Cream;
                row.Player.text = !filled ? "" : isMine ? $"<noparse>{name.ToUpperInvariant()}</noparse>  <size=80%>·  YOU</size>" : $"<noparse>{name.ToUpperInvariant()}</noparse>";
                row.Gold.text = filled ? "$" + gold.ToString("N0") : "";
                row.Gold.color = rank == 1 && filled ? Yellow : Cream;
            }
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

        /// <summary>A strip across the card inside its padding, <paramref name="y"/> below the card's top.</summary>
        private static RectTransform Band(string name, Transform parent, Color color, Sprite sprite, float y, float height)
        {
            var band = Box(name, parent, color, sprite);
            band.anchorMin = new Vector2(0f, 1f);
            band.anchorMax = new Vector2(1f, 1f);
            band.pivot = new Vector2(0.5f, 1f);
            band.anchoredPosition = new Vector2(0f, y);
            band.sizeDelta = new Vector2(-(Pad - 10f) * 2f, height);
            return band;
        }

        /// <summary>
        /// Text across its parent: <paramref name="inset"/> from the left edge when left-aligned,
        /// from the right edge when right-aligned; <paramref name="y"/> below the parent's top.
        /// </summary>
        private static TMP_Text Text(string name, Transform parent, TMP_FontAsset font, string value, float size, Color color, TextAlignmentOptions align, float inset, float y, float height)
        {
            var text = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            text.transform.SetParent(parent, false);
            if (font != null) text.font = font;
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
            var right = align == TextAlignmentOptions.Right;
            rect.offsetMin = new Vector2(right ? 0f : inset, y - height);
            rect.offsetMax = new Vector2(right ? -inset : 0f, y);
            return text;
        }
    }
}
