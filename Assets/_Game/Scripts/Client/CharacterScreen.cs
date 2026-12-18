using System.Collections.Generic;
using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// The character screen of the main menu (TECHNICAL_DESIGN.md §9.4b): pick one of the outfits
    /// in the <see cref="OutfitCatalog"/> (the first two are free, the others are bought with
    /// banked cash: <see cref="SkinShop"/>, <see cref="ProfileClient"/>), see it on the character standing in front (alone on
    /// the street while this is open, and turned by dragging), EQUIP to keep it. The choice is
    /// saved on this machine (<see cref="OutfitCatalog.Equipped"/>) and sent to the server when
    /// the player joins a session, so the lobby and the match show it to everyone.
    /// Added next to the <see cref="MenuController"/>, which opens it from the CHARACTER button;
    /// drives the Character panel of Resources/UI_Menu (built by Game.Editor.MenuSetup).
    /// </summary>
    public sealed class CharacterScreen : MonoBehaviour
    {
        private const float DegreesPerPixel = 0.45f;
        private const float TurnFollow = 14f;
#if UNITY_EDITOR
        /// <summary>EditorPrefs keys of the trailer's auto-turn (see <see cref="Update"/>): on or off, and degrees a second.</summary>
        public const string AutoTurnPref = "LuckyNumber.Trailer.AutoTurn";
        public const string AutoTurnRatePref = "LuckyNumber.Trailer.AutoTurnRate";
#endif
        private static readonly string[] Pieces = { "Logo", "Title", "Subtitle", "Card", "Back" };

        private static readonly Color PlayFace = new Color32(0xFF, 0xCE, 0x35, 0xFF);
        private static readonly Color CardRim = new Color32(0x2F, 0x80, 0x68, 0xFF);

        private struct Cell
        {
            public Image Frame;
            public GameObject Check;
            /// <summary>The price across the bottom of an outfit that has to be bought; gone once it is owned.</summary>
            public GameObject PriceTag;
        }

        private Transform _ui, _panel;
        private Transform _stand;                   // Slot_00: what is turned
        private Transform _rig;                     // its character: what is dressed
        private RectTransform _turnMark;
        private CanvasGroup _turnFade;
        private readonly List<GameObject> _others = new();
        private readonly List<Cell> _cells = new();
        private OutfitCatalog _catalog;
        private TMP_Text _name, _state, _equipLabel;
        private Button _equip;
        private GameObject _dragArea;
        private Quaternion _home;
        private float _yaw, _yawTarget;
        private int _selected;
        private bool _buying;
        /// <summary>Why the last purchase did not go through, shown under the outfit's name until something else is picked.</summary>
        private string _notice;

        public bool IsOpen { get; private set; }

        /// <summary>Wires the panel up and dresses the menu's front character in the equipped outfit.</summary>
        public void Init(Transform ui, Transform stand, IEnumerable<GameObject> otherCharacters)
        {
            _ui = ui;
            _stand = stand;
            _others.AddRange(otherCharacters);
            _catalog = OutfitCatalog.Load();
            if (_stand != null)
            {
                _home = _stand.localRotation;
                var animator = _stand.GetComponentInChildren<Animator>(true);
                _rig = animator != null ? animator.transform : _stand;
            }
            Dress(OutfitCatalog.Equipped);

            _panel = _ui != null ? _ui.Find("Character") : null;
            if (_panel == null || _catalog == null) return;

            for (var i = 0; ; i++)
            {
                var cell = _panel.Find($"Card/Outfits/Content/O{i}");
                if (cell == null) break;
                if (i >= _catalog.Count)
                {
                    cell.gameObject.SetActive(false);
                    continue;
                }
                var thumb = cell.Find("Frame/Thumb")?.GetComponent<Image>();
                if (thumb != null) thumb.sprite = _catalog.Get(i).Thumbnail;
                _cells.Add(new Cell { Frame = cell.GetComponent<Image>(), Check = cell.Find("Check")?.gameObject, PriceTag = PriceTag(cell, i) });
                var index = i;
                Bind(cell, () => Select(index));
            }

            _name = _panel.Find("Card/Name")?.GetComponent<TMP_Text>();
            _state = _panel.Find("Card/State")?.GetComponent<TMP_Text>();
            var equip = _panel.Find("Card/Equip");
            _equip = equip != null ? equip.GetComponent<Button>() : null;
            _equipLabel = equip != null ? equip.Find("Face/Label")?.GetComponent<TMP_Text>() : null;
            Bind(equip, Equip);
            Bind(_panel.Find("Back"), Close);

            ProfileClient.Changed += OnProfileChanged;

            BuildTurnMark();
            _dragArea = _panel.Find("DragArea")?.gameObject;
            if (_dragArea != null) _dragArea.AddComponent<DragTurn>().Turned = pixels => _yawTarget -= pixels * DegreesPerPixel;
        }

        private void OnDestroy() => ProfileClient.Changed -= OnProfileChanged;

        /// <summary>The wallet answered (or a skin was bought): prices and the button follow, and an outfit that is not owned comes off.</summary>
        private void OnProfileChanged()
        {
            if (_catalog == null || _panel == null) return;
            var profile = ProfileClient.Profile;
            if (profile != null && !profile.Owns(_catalog.Wrap(OutfitCatalog.Equipped)))
            {
                OutfitCatalog.Equipped = 0;
                if (!IsOpen) Dress(0);
            }
            if (IsOpen) Refresh();
            else RefreshTags();
        }

        /// <summary>Owned by this player, as far as is known: the free ones always, the rest once the wallet says so.</summary>
        private static bool Owns(int index)
        {
            if (SkinShop.IsFree(index)) return true;
            var profile = ProfileClient.Profile;
            return profile != null && profile.Owns(index);
        }

        /// <summary>A dark strip with the price across the bottom of an outfit's picture; null for a free outfit.</summary>
        private GameObject PriceTag(Transform cell, int index)
        {
            var price = SkinShop.Price(index);
            if (price <= 0) return null;
            var strip = new GameObject("PriceTag", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)strip.transform;
            rect.SetParent(cell, false);
            rect.anchorMin = new Vector2(0f, 0f);
            rect.anchorMax = new Vector2(1f, 0f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = new Vector2(6f, 6f);
            rect.offsetMax = new Vector2(-6f, 30f);
            var image = strip.GetComponent<Image>();
            image.color = new Color(0.04f, 0.07f, 0.08f, 0.85f);
            image.raycastTarget = false;

            var label = new GameObject("Label", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(rect, false);
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            var sample = _panel.GetComponentInChildren<TMP_Text>(true);
            if (sample != null) label.font = sample.font;
            label.fontSize = 18f;
            label.fontStyle = FontStyles.Bold;
            label.alignment = TextAlignmentOptions.Center;
            label.color = PlayFace;
            label.raycastTarget = false;
            label.text = $"${price:N0}";
            return strip;
        }

        private void RefreshTags()
        {
            for (var i = 0; i < _cells.Count; i++)
                if (_cells[i].PriceTag != null) _cells[i].PriceTag.SetActive(!Owns(i));
        }

        private static void Bind(Transform t, UnityEngine.Events.UnityAction action)
        {
            var button = t != null ? t.GetComponent<Button>() : null;
            if (button == null) return;
            button.onClick.AddListener(action);
            if (!t.TryGetComponent<MenuButtonFx>(out _)) t.gameObject.AddComponent<MenuButtonFx>();
        }

        public void Open()
        {
            if (IsOpen || _panel == null) return;
            IsOpen = true;
            _selected = _catalog.Wrap(OutfitCatalog.Equipped);
            ScrollTo(_selected);
            PlaceTurnMark();

            // The menu's buttons leave, the screen's pieces come in after them; the other two characters step out.
            var left = new Vector2(-90f, 0f);
            UiSlide.Out(_ui.Find("Buttons"), left);
            UiSlide.Out(_ui.Find("Logo"), left);
            _panel.gameObject.SetActive(true);
            var delay = 0.12f;
            foreach (var piece in Pieces)
            {
                UiSlide.In(_panel.Find(piece), left, delay);
                delay += 0.06f;
            }
            if (_dragArea != null) _dragArea.SetActive(true);
            foreach (var other in _others)
                if (other != null) other.SetActive(false);
            Refresh();
        }

        public void Close()
        {
            if (!IsOpen) return;
            IsOpen = false;

            // Whatever was only being looked at comes off again.
            Dress(OutfitCatalog.Equipped);
            _yawTarget = Mathf.Round(_yaw / 360f) * 360f; // turn back the short way
            var left = new Vector2(-90f, 0f);
            foreach (var piece in Pieces) UiSlide.Out(_panel.Find(piece), left);
            if (_dragArea != null) _dragArea.SetActive(false);
            UiSlide.In(_ui.Find("Logo"), left, 0.12f);
            UiSlide.In(_ui.Find("Buttons"), left, 0.2f);
            foreach (var other in _others)
                if (other != null) other.SetActive(true);
        }

        /// <summary>Scrolls the grid so that the row of outfit <paramref name="index"/> is in its window.</summary>
        private void ScrollTo(int index)
        {
            var scroll = _panel.Find("Card/Outfits")?.GetComponent<ScrollRect>();
            var cell = _panel.Find($"Card/Outfits/Content/O{index}") as RectTransform;
            if (scroll == null || scroll.content == null || cell == null) return;
            var hidden = scroll.content.rect.height - ((RectTransform)scroll.transform).rect.height;
            if (hidden <= 0f) return;
            // The cell's top edge, measured down from the top of the content, with a little room above it.
            var top = -cell.anchoredPosition.y - cell.rect.height * 0.5f - 8f;
            scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, Mathf.Clamp(top, 0f, hidden));
        }

        private void Select(int index)
        {
            _notice = null;
            _selected = index;
            Dress(index);
            Refresh();
        }

        /// <summary>The big button: EQUIP for an outfit that is owned, BUY for one that is not.</summary>
        private void Equip()
        {
            if (Owns(_selected))
            {
                OutfitCatalog.Equipped = _selected;
                Refresh();
                return;
            }
            if (_buying || ProfileClient.Instance == null) return;
            _buying = true;
            _notice = null;
            var skin = _selected;
            Refresh();
            ProfileClient.Instance.Buy(skin, problem =>
            {
                _buying = false;
                _notice = problem;
                // Bought: it goes straight on.
                if (problem == null && _selected == skin) OutfitCatalog.Equipped = skin;
                if (IsOpen) Refresh();
            });
        }

        private void Dress(int index)
        {
            if (_catalog != null && _rig != null) _catalog.Apply(_rig, index);
        }

        private void Refresh()
        {
            var equipped = _catalog.Wrap(OutfitCatalog.Equipped);
            for (var i = 0; i < _cells.Count; i++)
            {
                if (_cells[i].Frame != null) _cells[i].Frame.color = i == _selected ? PlayFace : CardRim;
                if (_cells[i].Check != null) _cells[i].Check.SetActive(i == equipped);
            }
            RefreshTags();
            var worn = _selected == equipped;
            if (_name != null) _name.text = _catalog.Get(_selected).Name;

            if (Owns(_selected))
            {
                if (_state != null) _state.text = worn ? "Equipped" : "Selected outfit";
                if (_equipLabel != null) _equipLabel.text = worn ? "EQUIPPED" : "EQUIP";
                if (_equip != null) _equip.interactable = !worn;
                return;
            }

            // Not owned: the button buys it, if the wallet is known and holds enough.
            var price = SkinShop.Price(_selected);
            var profile = ProfileClient.Profile;
            var enough = profile != null && profile.balance >= price;
            // The button says what it costs and the corner what the player has: no sums here.
            if (_state != null)
                _state.text = !string.IsNullOrEmpty(_notice) ? _notice
                    : profile == null ? "Locked. Your cash is not available right now."
                    : "Locked";
            if (_equipLabel != null) _equipLabel.text = _buying ? "BUYING…" : $"BUY  ${price:N0}";
            if (_equip != null) _equip.interactable = enough && !_buying;
        }

        private void Update()
        {
            if (_stand == null) return;
#if UNITY_EDITOR
            // For recording the trailer only (never in a build): the character turns by itself
            // while the screen is open. It is the same yaw a drag turns, on the one stand every
            // outfit is put on, so picking another outfit does not start the turn again.
            // Switched by Lucky Number > Trailer > Auto-rotate Character Screen.
            if (IsOpen && UnityEditor.EditorPrefs.GetBool(AutoTurnPref, false))
                _yawTarget -= UnityEditor.EditorPrefs.GetFloat(AutoTurnRatePref, 40f) * Time.unscaledDeltaTime;
#endif
            _yaw = Mathf.Lerp(_yaw, _yawTarget, 1f - Mathf.Exp(-TurnFollow * Time.unscaledDeltaTime));
            _stand.localRotation = _home * Quaternion.Euler(0f, _yaw, 0f);
        }

        // ---- The turn mark: Sahan's icon over the character's head ("this can be turned").

        /// <summary>How far above the character's feet the mark sits, in metres: clear of hats, horns and helmets.</summary>
        private const float TurnMarkHeight = 2.15f;

        private void BuildTurnMark()
        {
            // The prefab's old "Drag to rotate" line, if a prefab from before still has it.
            var old = _panel.Find("Hint");
            if (old != null) old.gameObject.SetActive(false);
            _turnMark = _panel.Find("TurnMark") as RectTransform;
            if (_turnMark == null) return;
            _turnFade = _turnMark.gameObject.AddComponent<CanvasGroup>();
            _turnFade.alpha = 0f;
            _turnFade.blocksRaycasts = false;
            _turnFade.interactable = false;
        }

        /// <summary>
        /// Puts the mark over where the character stands, once: from the spot, not from the head,
        /// so it stays still while the character breathes and is turned.
        /// </summary>
        private void PlaceTurnMark()
        {
            var cam = Camera.main;
            if (_turnMark == null || _stand == null || cam == null) return;
            var screen = cam.WorldToScreenPoint(_stand.position + Vector3.up * TurnMarkHeight);
            var canvas = _panel.GetComponentInParent<Canvas>();
            var uiCamera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)_panel, screen, uiCamera, out var local))
                _turnMark.localPosition = local;
        }

        /// <summary>The mark fades in and out with the screen.</summary>
        private void LateUpdate()
        {
            if (_turnFade == null) return;
            _turnFade.alpha = Mathf.MoveTowards(_turnFade.alpha, IsOpen ? 1f : 0f, Time.unscaledDeltaTime * 3f);
        }

        /// <summary>Reports horizontal drags over the area it sits on.</summary>
        private sealed class DragTurn : MonoBehaviour, IDragHandler
        {
            public System.Action<float> Turned;
            public void OnDrag(PointerEventData eventData) => Turned?.Invoke(eventData.delta.x);
        }
    }
}
