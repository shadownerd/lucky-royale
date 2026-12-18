using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// "WELCOME! What should we call you?": the dialog a player without a name gets when the
    /// game starts (Sahan's mock-up, 2026-11-13). A card in the middle of the main menu with one
    /// text field and CONTINUE; the menu behind it does not take clicks until a name is given.
    /// The name is cleaned by <see cref="PlayerNameRules"/>, kept in PlayerPrefs
    /// (<see cref="ProfileClient.PlayerName"/>) and sent to the server when a session starts.
    ///
    /// Built in code on the menu's canvas; the card and the button are borrowed from the
    /// character screen of Resources/UI_Menu so they match, and the prefab is not touched.
    /// </summary>
    public sealed class NameDialog : MonoBehaviour
    {
        private const float Width = 760f, Height = 400f, Pad = 54f;
        private static readonly Color Cream = new Color32(0xFF, 0xF4, 0xDC, 0xFF);
        private static readonly Color Yellow = new Color32(0xFF, 0xCE, 0x35, 0xFF);
        private static readonly Color FieldFill = new Color32(0x07, 0x1F, 0x1B, 0xFF);
        private static readonly Color Placeholder = new Color32(0x7F, 0x9C, 0x94, 0xFF);

        private GameObject _root;
        private TMP_InputField _field;
        private Button _continue;
        private CanvasGroup _continueGroup;

        public static bool Showing { get; private set; }

        public void Open(Transform ui)
        {
            if (_root != null) return;
            var sampleCard = ui.Find("Character/Card")?.GetComponent<Image>();
            var sampleBack = ui.Find("Character/Card/Back")?.GetComponent<Image>();
            var sampleTitle = ui.Find("Character/Title")?.GetComponent<TMP_Text>();
            var sampleLine = ui.Find("Character/Subtitle")?.GetComponent<TMP_Text>();
            var sampleButton = ui.Find("Character/Card/Equip");
            var rounded = sampleCard != null ? sampleCard.sprite : null;

            // Everything behind the card is dimmed a little and out of reach.
            _root = new GameObject("NameDialog", typeof(RectTransform), typeof(Image));
            var rootRect = (RectTransform)_root.transform;
            rootRect.SetParent(ui, false);
            Stretch(rootRect, 0f);
            _root.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);

            var rim = Box("Card", rootRect, sampleCard != null ? sampleCard.color : new Color32(0x2F, 0x80, 0x68, 0xFF), rounded);
            rim.anchorMin = rim.anchorMax = rim.pivot = new Vector2(0.5f, 0.5f);
            rim.sizeDelta = new Vector2(Width, Height);
            var face = Box("Back", rim, sampleBack != null ? sampleBack.color : new Color32(0x0F, 0x3A, 0x33, 0xFF), rounded);
            Stretch(face, 3f);

            var title = Line("Title", face, sampleTitle, "WELCOME!", 62f, Cream, -Pad + 8f, 70f);
            title.fontStyle = FontStyles.Bold;
            Line("Question", face, sampleLine, "What should we call you?", 32f, Cream, -Pad - 64f, 42f);

            // The field: a yellow rim round a dark face, the text inside.
            var fieldRim = Box("Field", face, Yellow, rounded);
            Across(fieldRim, -Pad - 122f, 74f);
            var fieldFace = Box("Face", fieldRim, FieldFill, rounded);
            Stretch(fieldFace, 3f);
            var area = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
            var areaRect = (RectTransform)area.transform;
            areaRect.SetParent(fieldFace, false);
            Stretch(areaRect, 0f);
            areaRect.offsetMin = new Vector2(26f, 6f);
            areaRect.offsetMax = new Vector2(-26f, -6f);
            var text = FieldText("Text", areaRect, sampleLine, Color.white);
            var hint = FieldText("Placeholder", areaRect, sampleLine, Placeholder);
            hint.text = "Your name";

            _field = fieldRim.gameObject.AddComponent<TMP_InputField>();
            _field.textViewport = areaRect;
            _field.textComponent = text;
            _field.placeholder = hint;
            _field.lineType = TMP_InputField.LineType.SingleLine;
            _field.characterLimit = PlayerNameRules.MaxLength;
            _field.caretColor = Yellow;
            _field.customCaretColor = true;
            _field.caretWidth = 3;
            _field.selectionColor = new Color(1f, 0.81f, 0.21f, 0.35f);
            _field.targetGraphic = fieldRim.GetComponent<Image>();
            _field.transition = Selectable.Transition.None;
            _field.onValueChanged.AddListener(_ => Refresh());
            _field.onSubmit.AddListener(_ => Confirm());

            // CONTINUE: the character screen's yellow button, relabelled.
            if (sampleButton != null)
            {
                var button = Instantiate(sampleButton, face);
                button.name = "Continue";
                var rect = (RectTransform)button;
                Across(rect, -Pad - 216f, 84f);
                var label = button.Find("Face/Label")?.GetComponent<TMP_Text>();
                if (label == null) label = button.GetComponentInChildren<TMP_Text>(true);
                if (label != null) label.text = "CONTINUE";
                _continue = button.GetComponent<Button>();
                _continueGroup = button.gameObject.AddComponent<CanvasGroup>();
                if (_continue != null)
                {
                    _continue.onClick.RemoveAllListeners();
                    _continue.onClick.AddListener(Confirm);
                }
            }

            Showing = true;
            Refresh();
            _field.Select();
            _field.ActivateInputField();
        }

        private void OnDestroy()
        {
            Showing = false;
            if (_root != null) Destroy(_root);
        }

        private void Update()
        {
            if (_root == null) return;
            // Return confirms even when the field has lost focus (a click on the card).
            var keyboard = Keyboard.current;
            if (keyboard != null && !_field.isFocused && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame)) Confirm();
        }

        private void Refresh()
        {
            var usable = PlayerNameRules.Clean(_field.text).Length > 0;
            if (_continue != null) _continue.interactable = usable;
            if (_continueGroup != null) _continueGroup.alpha = usable ? 1f : 0.45f;
        }

        private void Confirm()
        {
            var name = PlayerNameRules.Clean(_field.text);
            if (name.Length == 0) return;
            ProfileClient.PlayerName = name;
            Showing = false;
            Destroy(_root);
            _root = null;
            Destroy(this);
        }

        // ---- Building ------------------------------------------------------------------------------

        private static RectTransform Box(string name, Transform parent, Color color, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            if (sprite != null)
            {
                image.sprite = sprite;
                image.type = Image.Type.Sliced;
            }
            return (RectTransform)go.transform;
        }

        private static void Stretch(RectTransform rect, float inset)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = new Vector2(inset, inset);
            rect.offsetMax = new Vector2(-inset, -inset);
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

        private static TMP_Text Line(string name, Transform parent, TMP_Text sample, string value, float size, Color color, float y, float height)
        {
            var text = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            text.transform.SetParent(parent, false);
            if (sample != null) text.font = sample.font;
            text.fontSize = size;
            text.color = color;
            text.alignment = TextAlignmentOptions.Left;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            text.text = value;
            Across(text.rectTransform, y, height);
            return text;
        }

        private static TextMeshProUGUI FieldText(string name, RectTransform parent, TMP_Text sample, Color color)
        {
            var text = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            text.transform.SetParent(parent, false);
            if (sample != null) text.font = sample.font;
            text.fontSize = 34f;
            text.color = color;
            text.alignment = TextAlignmentOptions.Left;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            // No rich text: what is typed is shown as typed.
            text.richText = false;
            Stretch(text.rectTransform, 0f);
            return text;
        }
    }
}
