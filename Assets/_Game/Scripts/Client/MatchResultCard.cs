using System.Collections.Generic;
using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// The card that sums up your match (Sahan's mock-up, 2026-11-13). A second after you
    /// are eliminated it comes up over the map, headed ELIMINATED, with your placement, the
    /// gold you banked, your eliminations and how long you lasted, and two buttons: SPECTATE
    /// (closes the card, and only then does the <see cref="SpectatorController"/> leave your body
    /// for a survivor: <see cref="Holding"/>) and MAIN MENU (<see cref="ClientBootstrap.LeaveToMenu"/>).
    /// Whoever is still standing when the match ends gets the same card a second into Results,
    /// headed VICTORY! for the winner (TIME'S UP for the others at the time cap), with MAIN
    /// MENU only: there is nobody left to watch.
    ///
    /// Once per match. While it is up the HUD is hidden, clicks do not switch the spectated
    /// player and the escape menu does not open (<see cref="Open"/>); Esc does nothing until a
    /// button has been pressed. After SPECTATE, Esc is the escape menu again.
    ///
    /// Purely local: reads replicated state (Placement, Banked, Kills), sends nothing. How
    /// long you lasted is measured here, from the moment the round took you in.
    /// Built in code on a canvas of its own, like <see cref="PauseMenu"/>, with the card, the
    /// button and the font borrowed from Resources/UI_Menu. On the ClientBootstrap object.
    /// </summary>
    public sealed class MatchResultCard : MonoBehaviour
    {
        private enum Kind { Eliminated, Victory, TimeUp }

        /// <summary>From dying to the card (the body falls and the camera lingers first).</summary>
        private const float DeathDelay = 1f;
        /// <summary>From the end of the match to the card, for those still standing. Results last 8 s in all.</summary>
        private const float EndDelay = 1f;

        // Sizes are the mock-up's, measured and scaled to the 1920 x 1080 reference.
        private const string TemplateName = "UI_Menu";
        private const float Width = 627f, Height = 824f, ShortHeight = 720f, Inset = 54f, RuleInset = 60f;
        private const float PopSeconds = 0.36f, StepSeconds = 0.09f, RiseSeconds = 0.3f, Rise = 22f;
        private const float CountDelay = 0.55f, CountSeconds = 0.8f;

        private static readonly Color Cream = new Color32(0xFF, 0xF4, 0xDC, 0xFF);
        private static readonly Color Yellow = new Color32(0xFF, 0xCE, 0x35, 0xFF);
        private static readonly Color YellowLip = new Color32(0xD9, 0x92, 0x16, 0xFF);
        private static readonly Color YellowText = new Color32(0x2A, 0x1A, 0x08, 0xFF);
        private static readonly Color GreenFace = new Color32(0x3A, 0x9A, 0x62, 0xFF);
        private static readonly Color GreenLip = new Color32(0x1C, 0x5A, 0x3C, 0xFF);
        private static readonly Color StatLabel = new Color32(0xA9, 0xD8, 0x9A, 0xFF);
        private static readonly Color Rule = new Color32(0x3F, 0x9A, 0x7C, 0xFF);

        /// <summary>The card is up: clicks belong to it, the HUD and the escape menu stay away.</summary>
        public static bool Open { get; private set; }

        /// <summary>
        /// The local player is out and has not pressed SPECTATE yet (the card is on its way, or
        /// up): the camera stays on their body and nothing switches it (Sahan, 2026-11-13).
        /// </summary>
        public static bool Holding
        {
            get
            {
                if (Open) return true;
                var me = PlayerAvatar.Local;
                return _instance != null && !_instance._done && me != null && me.IsSpawned && !me.IsAlive.Value && me.InRound.Value;
            }
        }

        private static MatchResultCard _instance;

        private void Awake() => _instance = this;

        private sealed class Section
        {
            public RectTransform Rect;
            public CanvasGroup Group;
        }

        private GameObject _root;
        private RectTransform _card;
        private CanvasGroup _cardGroup, _scrimGroup;
        private readonly List<Section> _sections = new();
        private RectTransform _buttons, _spectate, _mainMenu, _goldRow, _coin;
        private int _goldCentredFor = -1;
        private TMP_Text _title, _place, _of, _gold, _kills, _survivedText;

        // The round the local player is in.
        private bool _tracking, _done;
        private float _roundStart, _survived, _dueAt = -1f;
        private Kind _dueKind;
        private float _openedAt;
        private int _goldShown = -1;
        private float _goldLandedAt = -10f;

        private void OnDestroy()
        {
            Open = false;
            if (_instance == this) _instance = null;
            if (_root != null) Destroy(_root);
        }

        private void Update()
        {
            var me = PlayerAvatar.Local;
            var match = MatchState.Instance;
            var phase = match != null ? match.Phase : MatchPhase.Warmup;
            var inRound = me != null && me.IsSpawned && me.InRound.Value
                && (phase == MatchPhase.InMatch || phase == MatchPhase.Results)
                && !LobbyController.Showing && !ScreenFade.Covering;
            if (!inRound)
            {
                // Out of the round (back in the menu, the next lobby): ready for the next match.
                _tracking = false;
                _dueAt = -1f;
                if (Open) Hide();
                return;
            }

            if (!_tracking)
            {
                _tracking = true;
                _roundStart = Time.time;
                _dueAt = -1f;
                // Someone who is already out when first seen gets no card for a death they did not watch.
                _done = !me.IsAlive.Value;
            }

            if (!_done && _dueAt < 0f)
            {
                if (!me.IsAlive.Value) Schedule(Kind.Eliminated, DeathDelay);
                else if (phase == MatchPhase.Results) Schedule(Kind.Victory, EndDelay);
            }
            if (_dueAt >= 0f && Time.time >= _dueAt)
            {
                _dueAt = -1f;
                _done = true;
                var kind = _dueKind;
                // Who won is read now, not when the match ended: it may arrive a tick after the phase.
                if (kind != Kind.Eliminated && match.WinnerObjectId.Value != me.NetworkObjectId) kind = Kind.TimeUp;
                Show(kind);
            }

            if (Open) Draw(me.Placement.Value, match.ParticipantCount.Value, me.Banked.Value, me.Kills.Value, Time.unscaledTime - _openedAt);
        }

        private void Schedule(Kind kind, float delay)
        {
            _survived = Time.time - _roundStart;
            _dueKind = kind;
            _dueAt = Time.time + delay;
        }

        private void Show(Kind kind)
        {
            if (_root == null) Build();
            if (_root == null) return;

            // Still standing: nobody to watch, so MAIN MENU alone, in SPECTATE's place, on a shorter card.
            var eliminated = kind == Kind.Eliminated;
            _title.text = eliminated ? "ELIMINATED" : kind == Kind.Victory ? "VICTORY!" : "TIME'S UP";
            _title.color = kind == Kind.Victory ? Yellow : Cream;
            _spectate.gameObject.SetActive(eliminated);
            _card.sizeDelta = new Vector2(Width, eliminated ? Height : ShortHeight);
            _mainMenu.anchoredPosition = new Vector2(0f, eliminated ? -705f : -597f);
            Paint(_mainMenu, eliminated ? GreenFace : Yellow, eliminated ? GreenLip : YellowLip, eliminated ? Cream : YellowText);
            _survivedText.text = Clock(_survived);

            Open = true;
            _openedAt = Time.unscaledTime;
            _goldShown = -1;
            _goldCentredFor = -1;
            _goldLandedAt = -10f;
            _root.SetActive(true);
            // The match has no EventSystem of its own (the menu's went with the menu scene).
            if (EventSystem.current == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es.transform.SetParent(_root.transform, false);
            }
        }

        private void Hide()
        {
            Open = false;
            if (_root != null) _root.SetActive(false);
        }

        private void Leave()
        {
            Hide();
            if (ClientBootstrap.Instance != null) ClientBootstrap.Instance.LeaveToMenu();
        }

        /// <summary>
        /// The numbers as they are now and the animation <paramref name="age"/> seconds in: the
        /// card pops, its rows rise in one after another, the gold counts up and lands with a bump.
        /// </summary>
        private void Draw(int placement, int participants, int gold, int kills, float age)
        {
            var pop = Mathf.Clamp01(age / PopSeconds);
            _card.localScale = Vector3.one * Mathf.LerpUnclamped(0.82f, 1f, Overshoot(pop));
            _cardGroup.alpha = Mathf.Clamp01(age / (PopSeconds * 0.6f));
            _scrimGroup.alpha = Mathf.Clamp01(age / 0.3f);
            for (var i = 0; i < _sections.Count; i++)
            {
                var t = Mathf.Clamp01((age - 0.12f - i * StepSeconds) / RiseSeconds);
                var eased = 1f - (1f - t) * (1f - t) * (1f - t);
                _sections[i].Group.alpha = eased;
                _sections[i].Rect.anchoredPosition = new Vector2(0f, -Rise * (1f - eased));
            }

            Set(_place, placement > 0 ? $"#{placement}" : "#-");
            Set(_of, $"OF {Mathf.Max(participants, placement)}");
            Set(_kills, kills.ToString());

            // The gold counts up from nothing; a share that arrives late (it is replicated) is followed.
            var counted = Mathf.Clamp01((age - CountDelay) / CountSeconds);
            var showing = Mathf.RoundToInt(gold * (1f - (1f - counted) * (1f - counted)));
            if (showing != _goldShown)
            {
                _goldShown = showing;
                _gold.text = "$" + showing;
                if (counted >= 1f) _goldLandedAt = Time.unscaledTime;
            }
            else if (counted >= 1f && _goldLandedAt < 0f) _goldLandedAt = Time.unscaledTime;
            // The number is centred for the final number, so the row does not creep as it counts.
            if (gold != _goldCentredFor)
            {
                _goldCentredFor = gold;
                // It is cash ("$250"), so the gold coin that stood beside the number is not shown.
                var left = -_gold.GetPreferredValues("$" + gold).x * 0.5f;
                _gold.rectTransform.anchoredPosition = new Vector2(left, 0f);
            }
            var bump = Mathf.Clamp01(1f - (Time.unscaledTime - _goldLandedAt) / 0.3f);
            _goldRow.localScale = Vector3.one * (1f + 0.16f * bump * bump);
        }

        private static float Overshoot(float t)
        {
            const float back = 1.70158f;
            var u = t - 1f;
            return 1f + (back + 1f) * u * u * u + back * u * u;
        }

        private static string Clock(float seconds)
        {
            var s = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return $"{s / 60:00}:{s % 60:00}";
        }

        private static void Set(TMP_Text label, string value)
        {
            if (label != null && label.text != value) label.text = value;
        }

        // ---- Building ------------------------------------------------------------------------------

        private void Build()
        {
            var template = Resources.Load<GameObject>(TemplateName);
            var t = template != null ? template.transform : null;
            var sampleCard = t != null ? t.Find("Character/Card")?.GetComponent<Image>() : null;
            var sampleBack = t != null ? t.Find("Character/Card/Back")?.GetComponent<Image>() : null;
            var sampleText = t != null ? t.Find("Character/Subtitle")?.GetComponent<TMP_Text>() : null;
            var sampleButton = t != null ? t.Find("Buttons/HowTo") : null;
            var rounded = sampleCard != null ? sampleCard.sprite : null;
            var font = sampleText != null ? sampleText.font : null;

            _root = new GameObject("MatchResultCard", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _root.transform.SetParent(transform, false);
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 480; // over the map and the HUD, under the escape menu and the black fade
            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            // The map goes dim behind the card, and takes no clicks.
            var scrim = PauseMenu.Box("Scrim", _root.transform, new Color(0.02f, 0.07f, 0.05f, 0.5f), null);
            scrim.anchorMin = Vector2.zero;
            scrim.anchorMax = Vector2.one;
            scrim.offsetMin = scrim.offsetMax = Vector2.zero;
            scrim.GetComponent<Image>().raycastTarget = true;
            _scrimGroup = scrim.gameObject.AddComponent<CanvasGroup>();

            _card = PauseMenu.Box("Card", _root.transform, sampleCard != null ? sampleCard.color : Rule, rounded);
            _card.anchorMin = _card.anchorMax = _card.pivot = new Vector2(0.5f, 0.5f);
            _card.sizeDelta = new Vector2(Width, Height);
            _cardGroup = _card.gameObject.AddComponent<CanvasGroup>();
            var face = PauseMenu.Box("Back", _card, sampleBack != null ? sampleBack.color : new Color32(0x0F, 0x3A, 0x33, 0xFF), rounded);
            face.anchorMin = Vector2.zero;
            face.anchorMax = Vector2.one;
            face.offsetMin = new Vector2(4f, 4f);
            face.offsetMax = new Vector2(-4f, -4f);

            // ---- Title, and the line under it.
            var head = Group("Head", face);
            _title = Text("Title", head, font, "ELIMINATED", 80f, Cream);
            _title.characterSpacing = 2f;
            Row(_title.rectTransform, 0f, 67f, Width, 100f);
            Line("Rule", head, 131f);

            // ---- Placement.
            var placement = Group("Placement", face);
            Row(Text("Label", placement, font, "YOUR PLACEMENT", 26f, Cream).rectTransform, 0f, 170f, Width, 36f);
            _place = Text("Place", placement, font, "#3", 60f, Yellow);
            _place.alignment = TextAlignmentOptions.Right;
            Row(_place.rectTransform, -112f, 226f, 200f, 70f);
            _of = Text("Of", placement, font, "OF 12", 34f, Cream);
            _of.alignment = TextAlignmentOptions.Left;
            Row(_of.rectTransform, 112f, 230f, 200f, 46f);
            Line("Rule", placement, 273f);

            // ---- Gold: the coin and the number, side by side.
            var gold = Group("Gold", face);
            Row(Text("Label", gold, font, "CASH COLLECTED", 27f, Cream).rectTransform, 0f, 312f, Width, 36f);
            _goldRow = new GameObject("Row", typeof(RectTransform)).GetComponent<RectTransform>();
            _goldRow.SetParent(gold, false);
            Row(_goldRow, 0f, 388f, Width, 110f);
            var coin = PauseMenu.Box("Coin", _goldRow, Color.white, null);
            coin.GetComponent<Image>().sprite = Coin();
            coin.anchorMin = coin.anchorMax = new Vector2(0.5f, 0.5f);
            coin.pivot = new Vector2(1f, 0.5f);
            coin.anchoredPosition = new Vector2(-62f, 0f);
            coin.sizeDelta = new Vector2(94f, 94f);
            _coin = coin;
            coin.gameObject.SetActive(false); // cash, not gold (Sahan, 2026-11-13)
            _gold = Text("Value", _goldRow, font, "$250", 104f, Yellow);
            _gold.alignment = TextAlignmentOptions.Left;
            _gold.rectTransform.anchorMin = _gold.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _gold.rectTransform.pivot = new Vector2(0f, 0.5f);
            _gold.rectTransform.anchoredPosition = new Vector2(-34f, 0f);
            _gold.rectTransform.sizeDelta = new Vector2(420f, 110f);

            // ---- Eliminations | survived.
            var stats = Group("Stats", face);
            _kills = Text("Kills", stats, font, "4", 54f, Cream);
            Row(_kills.rectTransform, -142f, 495f, 260f, 62f);
            Row(Text("KillsLabel", stats, font, "ELIMINATIONS", 22f, StatLabel).rectTransform, -142f, 542f, 260f, 30f);
            _survivedText = Text("Survived", stats, font, "03:33", 54f, Cream);
            Row(_survivedText.rectTransform, 142f, 495f, 260f, 62f);
            Row(Text("SurvivedLabel", stats, font, "SURVIVED", 22f, StatLabel).rectTransform, 142f, 542f, 260f, 30f);
            var divider = PauseMenu.Box("Divider", stats, Rule, null);
            Row(divider, 0f, 516f, 2f, 92f);

            // ---- SPECTATE (the call to action, yellow) and MAIN MENU.
            _buttons = Group("Buttons", face);
            _spectate = Button(_buttons, sampleButton, font, "Spectate", "SPECTATE", -597f, Hide);
            if (_spectate != null) Paint(_spectate, Yellow, YellowLip, YellowText);
            _mainMenu = Button(_buttons, sampleButton, font, "MainMenu", "MAIN MENU", -705f, Leave);
            if (_mainMenu != null) Paint(_mainMenu, GreenFace, GreenLip, Cream);

            _root.SetActive(false);
        }

        /// <summary>One row of the card, the full size of it, that fades and rises in on its own.</summary>
        private RectTransform Group(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            _sections.Add(new Section { Rect = rect, Group = go.GetComponent<CanvasGroup>() });
            return rect;
        }

        /// <summary>Centred <paramref name="x"/> right of the card's middle and <paramref name="y"/> below its top edge.</summary>
        private static void Row(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Line(string name, Transform parent, float y)
        {
            var line = PauseMenu.Box(name, parent, Rule, null);
            Row(line, 0f, y, Width - RuleInset * 2f, 2f);
        }

        private static TMP_Text Text(string name, Transform parent, TMP_FontAsset font, string value, float size, Color color) =>
            PauseMenu.Line(name, parent, font, value, size, color, TextAlignmentOptions.Center);

        /// <summary>One of the menu's buttons, relabelled, centred, across the card.</summary>
        private static RectTransform Button(Transform parent, Transform sample, TMP_FontAsset font, string name, string label, float y, UnityEngine.Events.UnityAction action)
        {
            if (sample == null) return null;
            var button = (RectTransform)Instantiate(sample, parent);
            button.name = name;
            if (button.TryGetComponent<LayoutElement>(out var element)) Destroy(element);
            button.anchorMin = new Vector2(0f, 1f);
            button.anchorMax = new Vector2(1f, 1f);
            button.pivot = new Vector2(0.5f, 1f);
            button.anchoredPosition = new Vector2(0f, y);
            button.sizeDelta = new Vector2(-Inset * 2f, 84f);
            button.localScale = Vector3.one;
            var text = button.GetComponentInChildren<TMP_Text>(true);
            if (text != null)
            {
                text.text = label;
                text.alignment = TextAlignmentOptions.Center;
                text.fontSize = 40f;
                text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
            }
            if (button.TryGetComponent<Button>(out var click))
            {
                click.onClick.RemoveAllListeners();
                click.onClick.AddListener(action);
            }
            if (!button.TryGetComponent<MenuButtonFx>(out _)) button.gameObject.AddComponent<MenuButtonFx>();
            return button;
        }

        private static void Paint(RectTransform button, Color face, Color lip, Color text)
        {
            if (button == null) return;
            if (button.TryGetComponent<Image>(out var lipImage)) lipImage.color = lip;
            var faceRect = button.Find("Face");
            if (faceRect != null && faceRect.TryGetComponent<Image>(out var faceImage)) faceImage.color = face;
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.color = text;
        }

        /// <summary>A gold coin with a four-leaf clover on it, drawn here: the game has no coin art.</summary>
        private static Sprite Coin()
        {
            const int size = 128;
            var rim = new Color32(0xC9, 0x86, 0x10, 0xFF);
            var ring = new Color32(0xFF, 0xD8, 0x55, 0xFF);
            var faceColor = new Color32(0xF2, 0xAE, 0x18, 0xFF);
            var leaf = new Color32(0xFF, 0xE2, 0x7A, 0xFF);
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[size * size];
            var half = size * 0.5f;
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                // -1..1 across the coin; distances in pixels for the soft edges.
                var px = (x + 0.5f - half) / half;
                var py = (y + 0.5f - half) / half;
                var d = Mathf.Sqrt(px * px + py * py);
                Color c = faceColor;
                c = Color.Lerp(c, ring, Mathf.Clamp01((d - 0.70f) * half));
                c = Color.Lerp(c, rim, Mathf.Clamp01((d - 0.84f) * half));
                // Four round leaves about the middle.
                var leafDistance = float.MaxValue;
                for (var i = 0; i < 4; i++)
                {
                    var lx = (i % 2 == 0 ? -1f : 1f) * 0.19f;
                    var ly = (i < 2 ? -1f : 1f) * 0.19f;
                    leafDistance = Mathf.Min(leafDistance, Mathf.Sqrt((px - lx) * (px - lx) + (py - ly) * (py - ly)));
                }
                c = Color.Lerp(c, leaf, Mathf.Clamp01((0.2f - leafDistance) * half));
                c.a = Mathf.Clamp01((0.97f - d) * half);
                pixels[y * size + x] = c;
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
