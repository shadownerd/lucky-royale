using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// The escape menu of a match (Sahan's mock-up, 2026-11-13): Esc opens it, Esc closes it.
    /// A card in the middle of the screen headed MENU, with a volume slider
    /// (<see cref="GameAudio.SetVolume"/>) and LEAVE MATCH. The match goes on behind it: nothing
    /// is paused, the player can still walk; only clicks stop firing (<see cref="Open"/>).
    ///
    /// LEAVE MATCH is a disconnect (<see cref="ClientBootstrap.LeaveToMenu"/>). The server
    /// treats someone who leaves alive as dead for their cash: the kept share is banked to the
    /// wallet, the rest falls as a pile (ServerCombat, LootDirector.OnDeath).
    ///
    /// Available whenever the local player is on the map (not in the lobby, which has EXIT).
    /// Built in code on a canvas of its own; the card, the button and the font are borrowed
    /// from Resources/UI_Menu so it matches the menu, and the prefab is not touched. Sizes are
    /// the mock-up's, measured and scaled to the 1920 x 1080 reference.
    /// On the ClientBootstrap object.
    /// </summary>
    public sealed class PauseMenu : MonoBehaviour
    {
        private const string TemplateName = "UI_Menu";
        private const float Width = 532f, Height = 366f, Pad = 52f;
        private static readonly Color Cream = new Color32(0xFF, 0xF4, 0xDC, 0xFF);
        private static readonly Color Yellow = new Color32(0xFF, 0xCE, 0x35, 0xFF);
        private static readonly Color Track = new Color32(0x2F, 0x80, 0x68, 0xFF);
        private static readonly Color Hint = new Color32(0xB9, 0xD2, 0xC4, 0xFF);
        /// <summary>LEAVE MATCH stands out from the card: a brighter green than the menu's buttons.</summary>
        private static readonly Color LeaveFace = new Color32(0x3A, 0x9A, 0x62, 0xFF);
        private static readonly Color LeaveLip = new Color32(0x1C, 0x5A, 0x3C, 0xFF);

        /// <summary>The menu is up: clicks belong to it, not to the weapon or the spectator camera.</summary>
        public static bool Open { get; private set; }

        private GameObject _root;
        private Slider _slider;
        private TMP_Text _percent;

        private void OnDestroy()
        {
            Open = false;
            if (_root != null) Destroy(_root);
        }

        private void Update()
        {
            if (Open && !Available())
            {
                Show(false);
                return;
            }
            var keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.escapeKey.wasPressedThisFrame) return;
            if (Open) Show(false);
            else if (Available()) Show(true);
        }

        /// <summary>The local player is on the map: in a match or its results, alive or watching.</summary>
        private static bool Available()
        {
            var me = PlayerAvatar.Local;
            // Not over the card that sums up your match: it has its own MAIN MENU, and Esc must not stack a second panel on it.
            return me != null && me.IsSpawned && !LobbyController.Showing && !ScreenFade.Covering && !MatchResultCard.Open;
        }

        private void Show(bool show)
        {
            if (show && _root == null) Build();
            if (_root == null) return;
            Open = show;
            _root.SetActive(show);
            if (!show) return;

            // The match has no EventSystem of its own (the menu's went with the menu scene).
            if (EventSystem.current == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es.transform.SetParent(_root.transform, false);
            }
            _slider.SetValueWithoutNotify(GameAudio.Volume);
            DrawPercent();
        }

        private void Leave()
        {
            Show(false);
            if (ClientBootstrap.Instance != null) ClientBootstrap.Instance.LeaveToMenu();
        }

        private void DrawPercent()
        {
            if (_percent != null) _percent.text = $"{Mathf.RoundToInt(GameAudio.Volume * 100f)}%";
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

            _root = new GameObject("PauseMenu", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            _root.transform.SetParent(transform, false);
            var canvas = _root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500; // over the HUD and the map, under the black fade
            var scaler = _root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;

            // The card: a lighter rim round a dark face, as on the character screen.
            var rim = Box("Card", _root.transform, sampleCard != null ? sampleCard.color : Track, rounded);
            rim.anchorMin = rim.anchorMax = rim.pivot = new Vector2(0.5f, 0.5f);
            rim.sizeDelta = new Vector2(Width, Height);
            var face = Box("Back", rim, sampleBack != null ? sampleBack.color : new Color32(0x0F, 0x3A, 0x33, 0xFF), rounded);
            face.anchorMin = Vector2.zero;
            face.anchorMax = Vector2.one;
            face.offsetMin = new Vector2(4f, 4f);
            face.offsetMax = new Vector2(-4f, -4f);
            // The card takes the clicks that miss its controls; the map behind does not.
            face.GetComponent<Image>().raycastTarget = true;

            var title = Line("Title", face, font, "MENU", 84f, Cream, TextAlignmentOptions.Center);
            title.characterSpacing = 2f;
            Across(title.rectTransform, -12f, 96f);

            var label = Line("VolumeLabel", face, font, "VOLUME", 28f, Cream, TextAlignmentOptions.Left);
            Across(label.rectTransform, -113f, 40f);
            _percent = Line("VolumeValue", face, font, "", 28f, Cream, TextAlignmentOptions.Right);
            Across(_percent.rectTransform, -113f, 40f);

            BuildSlider(face, rounded);

            // LEAVE MATCH: one of the menu's green buttons, relabelled and centred.
            if (sampleButton != null)
            {
                var button = Instantiate(sampleButton, face);
                button.name = "Leave";
                if (button.TryGetComponent<LayoutElement>(out var element)) Destroy(element);
                Across((RectTransform)button, -209f, 78f);
                if (button.TryGetComponent<Image>(out var lip)) lip.color = LeaveLip;
                var buttonFace = button.Find("Face");
                if (buttonFace != null && buttonFace.TryGetComponent<Image>(out var faceImage)) faceImage.color = LeaveFace;
                var text = button.GetComponentInChildren<TMP_Text>(true);
                if (text != null)
                {
                    text.text = "LEAVE MATCH";
                    text.alignment = TextAlignmentOptions.Center;
                    text.fontSize = 36f;
                    text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
                }
                if (button.TryGetComponent<Button>(out var click))
                {
                    click.onClick.RemoveAllListeners();
                    click.onClick.AddListener(Leave);
                }
                if (!button.TryGetComponent<MenuButtonFx>(out _)) button.gameObject.AddComponent<MenuButtonFx>();
            }

            var hint = Line("Hint", face, font, "ESC to close", 24f, Hint, TextAlignmentOptions.Center);
            Across(hint.rectTransform, -303f, 36f);

            _root.SetActive(false);
        }

        private void BuildSlider(RectTransform face, Sprite rounded)
        {
            var holder = new GameObject("Volume", typeof(RectTransform));
            var rect = (RectTransform)holder.transform;
            rect.SetParent(face, false);
            Across(rect, -152f, 34f);

            var track = Box("Track", rect, Track, rounded);
            Bar(track);
            var fillArea = new GameObject("Fill Area", typeof(RectTransform));
            var fillRect = (RectTransform)fillArea.transform;
            fillRect.SetParent(rect, false);
            Bar(fillRect);
            var fill = Box("Fill", fillRect, Yellow, rounded);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.offsetMin = fill.offsetMax = Vector2.zero;

            var handleArea = new GameObject("Handle Area", typeof(RectTransform));
            var handleRect = (RectTransform)handleArea.transform;
            handleRect.SetParent(rect, false);
            handleRect.anchorMin = Vector2.zero;
            handleRect.anchorMax = Vector2.one;
            handleRect.offsetMin = new Vector2(16f, 0f);
            handleRect.offsetMax = new Vector2(-16f, 0f);
            var handle = Box("Handle", handleRect, Cream, null);
            handle.sizeDelta = new Vector2(34f, 0f);
            var knob = handle.GetComponent<Image>();
            knob.sprite = Disc();
            knob.raycastTarget = true;

            _slider = holder.AddComponent<Slider>();
            _slider.fillRect = fill;
            _slider.handleRect = handle;
            _slider.targetGraphic = knob;
            _slider.direction = Slider.Direction.LeftToRight;
            _slider.minValue = 0f;
            _slider.maxValue = 1f;
            var nav = _slider.navigation;
            nav.mode = Navigation.Mode.None;
            _slider.navigation = nav;
            _slider.onValueChanged.AddListener(value =>
            {
                // In steps of 5%, as the number next to it reads.
                GameAudio.SetVolume(Mathf.Round(value * 20f) / 20f);
                DrawPercent();
            });
            // A click anywhere on the track moves the handle there.
            track.GetComponent<Image>().raycastTarget = true;
        }

        /// <summary>The thin bar of the slider, in the middle of its (taller) row.</summary>
        private static void Bar(RectTransform rect)
        {
            rect.anchorMin = new Vector2(0f, 0.5f);
            rect.anchorMax = new Vector2(1f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(0f, 18f);
        }

        /// <summary>A round white knob, drawn here: the built-in UI knob sprite does not exist in a player build.</summary>
        private static Sprite Disc()
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color32[size * size];
            var middle = (size - 1) * 0.5f;
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var distance = Mathf.Sqrt((x - middle) * (x - middle) + (y - middle) * (y - middle));
                var alpha = Mathf.Clamp01(size * 0.5f - 1f - distance);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            return Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        internal static RectTransform Box(string name, Transform parent, Color color, Sprite sprite)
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

        /// <summary>From edge to edge of the card (less the padding), <paramref name="y"/> below its top.</summary>
        private static void Across(RectTransform rect, float y, float height)
        {
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(1f, 1f);
            rect.pivot = new Vector2(0.5f, 1f);
            rect.anchoredPosition = new Vector2(0f, y);
            rect.sizeDelta = new Vector2(-Pad * 2f, height);
            rect.localScale = Vector3.one;
        }

        internal static TMP_Text Line(string name, Transform parent, TMP_FontAsset font, string value, float size, Color color, TextAlignmentOptions alignment)
        {
            var text = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            text.transform.SetParent(parent, false);
            if (font != null) text.font = font;
            text.fontSize = size;
            text.fontStyle = FontStyles.Bold;
            text.color = color;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            text.text = value;
            return text;
        }
    }
}
