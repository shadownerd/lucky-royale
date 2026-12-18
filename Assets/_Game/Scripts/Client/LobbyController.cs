using System.Collections.Generic;
using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// The lobby, shown on the menu street (GAME_DESIGN.md §6, TECHNICAL_DESIGN.md §9.4a). Added
    /// next to the <see cref="MenuController"/> the moment PLAY or HOST GAME is pressed, and up
    /// until the local player's match starts: through connecting, the countdown, and for
    /// someone who joined while a match is running, until the next one.
    ///
    /// The menu scene is never left on the way in, so there is no cut and no loading screen:
    /// the panel changes at once. Main (where the NetworkManager and the map are) has been
    /// sitting underneath the menu, hidden, since the menu opened
    /// (<see cref="MenuController.AttachMain"/>). Everyone's avatar stands in Main's pen, unseen;
    /// the street keeps its own camera and lighting:
    /// - every waiting player (human or bot) is one of the street's posed characters
    ///   (<see cref="MenuFighter"/>, "Slot_00" … in the scene); you are always Slot_00, the
    ///   others take the nearest free slot as they join and give it back when they leave;
    /// - a tag over each head carries the name and the lucky number;
    /// - the lobby panel of Resources/UI_Menu (built by Game.Editor.MenuSetup) has the number
    ///   picker, the tier every roll would give the picked number, the countdown, the player
    ///   count and EXIT (back to the main menu).
    /// When the local player's match starts, Main is shown and the menu scene, this included, is unloaded.
    /// Purely local: reads replicated state, and sends only the lucky number pick.
    /// </summary>
    public sealed class LobbyController : MonoBehaviour
    {
        /// <summary>Where the menu street is moved to (by <see cref="MenuController"/>, as the menu opens), clear of the 200 m map round the origin.</summary>
        public static readonly Vector3 StageOffset = new(2000f, 0f, 2000f);
        private const float PopSeconds = 0.28f;
        private const float BadgePunchSeconds = 0.3f;
        /// <summary>The countdown throbs through its last seconds.</summary>
        private const float HurrySeconds = 5f;
        /// <summary>How fast a tag glides to a new place (per second, exponential).</summary>
        private const float TagFollow = 10f;
        /// <summary>The tier strip: how fast the frame slides to the picked roll and colours fade (per second, exponential).</summary>
        private const float TierFrameFollow = 16f;
        private const float TierFade = 12f;
        /// <summary>A cell whose tier changed hops; the hops run outward from the pick, this far apart per cell.</summary>
        private const float TierHopSeconds = 0.28f;
        private const float TierRipple = 0.045f;

        // ---- Palette (matches Game.Editor.MenuSetup) ---------------------------------------------
        private static readonly Color PlayFace = new Color32(0xFF, 0xCE, 0x35, 0xFF);
        private static readonly Color PlayLip = new Color32(0xD9, 0x92, 0x16, 0xFF);
        private static readonly Color PlayText = new Color32(0x2A, 0x1A, 0x08, 0xFF);
        private static readonly Color GreenFace = new Color32(0x22, 0x62, 0x55, 0xFF);
        private static readonly Color GreenLip = new Color32(0x12, 0x3A, 0x33, 0xFF);
        private static readonly Color Cream = new Color32(0xFF, 0xF4, 0xD6, 0xFF);
        // The tier strip: best tier yellow and full size, the next white, the worst fainter and smaller still.
        private static readonly Color TierNear = new Color(1f, 1f, 1f, 0.9f);
        private static readonly Color TierMiss = new Color(1f, 1f, 1f, 0.5f);
        private const float TierNearScale = 0.88f, TierMissScale = 0.78f;

        /// <summary>The lobby is what the player sees: no HUD, no movement, no shooting.</summary>
        public static bool Showing { get; private set; }
        public static LobbyController Instance { get; private set; }

        private struct NumberButton
        {
            public Image Lip, Face;
            public TMP_Text Label;
            public GameObject Check;
        }

        /// <summary>One roll of the die in the strip under the picker: what it would give you.</summary>
        private sealed class TierCell
        {
            public RectTransform Root;
            public TMP_Text Number, Tier;
            /// <summary>The colours it is fading to.</summary>
            public Color ColorTo;
            /// <summary>The size it is settling to (smaller for the lesser tiers) and where it is now.</summary>
            public float ScaleTo = 1f, Scale = 1f;
            /// <summary>When its tier last changed (a moment after the pick, further cells later): it hops.</summary>
            public float ChangedAt = -10f;
        }

        private sealed class Tag
        {
            public RectTransform Root;
            public TMP_Text Name, Number;
            public GameObject Badge;
            /// <summary>When the number on the badge last changed; it jumps for a moment.</summary>
            public float NumberChangedAt = -10f;
            /// <summary>Has been placed at least once since it was shown.</summary>
            public bool Settled;
        }

        private sealed class Slot
        {
            public Transform Root;
            public Animator Animator;
            public Tag Tag;
            public PlayerAvatar Occupant;
            public float ShownAt;
            /// <summary>The outfit the character is wearing for its occupant; -1 = not dressed for anyone yet.</summary>
            public int Outfit = -1;
            /// <summary>Slot_00: the character already standing in the menu. It is never hidden, so nothing blinks on the way in.</summary>
            public bool Fixed;
        }

        private bool _tornDown;
        private Camera _stageCamera;

        private GameObject _ui;
        private RectTransform _tagLayer;
        private TMP_Text _subtitle, _count, _timerLabel, _timerValue;
        private RectTransform _timerFill;
        private readonly NumberButton[] _numbers = new NumberButton[TierRule.Faces + 1];
        private readonly TierCell[] _tiers = new TierCell[TierRule.Faces + 1];
        /// <summary>The pick and rule the strip was last written for; -1 = not yet.</summary>
        private int _tiersShown = -1;
        private RectTransform _tierFrame;
        private CanvasGroup _tierFrameGroup;
        private float _tierFrameX, _tierFrameAlpha, _tierFrameMovedAt = -10f;
        private readonly List<Slot> _slots = new();
        private readonly List<PlayerAvatar> _waiting = new();
        private readonly List<Slot> _tagSlots = new();
        private readonly List<LobbyLayout.TagBox> _tagBoxes = new();
        private readonly List<Vector2> _tagPositions = new();
        private double _countdownEndsAt;
        private float _countdownLength;

        /// <summary>Takes over the menu's own UI and characters. Called by <see cref="MenuController"/> right after adding this.</summary>
        public void Begin(GameObject ui, Camera stageCamera)
        {
            Instance = this;
            Showing = true;
            _ui = ui;
            _stageCamera = stageCamera;

            var fighters = new List<MenuFighter>();
            foreach (var root in gameObject.scene.GetRootGameObjects())
                fighters.AddRange(root.GetComponentsInChildren<MenuFighter>(true));
            fighters.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            for (var i = 0; i < fighters.Count; i++)
            {
                // The menu's other characters step out; they come back as players join.
                if (i > 0) fighters[i].gameObject.SetActive(false);
                _slots.Add(new Slot { Root = fighters[i].transform, Animator = fighters[i].GetComponentInChildren<Animator>(true), Fixed = i == 0 });
            }
            SetUpUi();
        }

        private void OnDestroy()
        {
            // Unloaded with the menu scene: the match has started, or the player is on the way back to a fresh menu.
            if (Instance == this) Instance = null;
            Showing = false;
        }

        /// <summary>The match is starting for the local player: Main as it is meant to look, the menu scene (this included) gone.</summary>
        private void TearDown()
        {
            if (_tornDown) return;
            _tornDown = true;
            Showing = false;

            if (TryGetComponent<MenuController>(out var menu)) menu.ReleaseMain();
            // Unloading takes a few frames; nothing of the menu may draw over Main meanwhile.
            if (_ui != null) _ui.SetActive(false);
            if (_stageCamera != null) _stageCamera.gameObject.SetActive(false);
            enabled = false;
            SceneManager.UnloadSceneAsync(gameObject.scene);
        }

        // ---- The panel -----------------------------------------------------------------------------

        private void SetUpUi()
        {
            if (_ui == null) return;
            var root = _ui.transform;

            // The same prefab as the main menu, with the lobby in place of the buttons and the big logo.
            // The menu's buttons and big logo leave to the left; the lobby's pieces follow them in, one after another.
            var left = new Vector2(-90f, 0f);
            UiSlide.Out(root.Find("Buttons"), left);
            UiSlide.Out(root.Find("Logo"), left);
            SetActive(root, "HowToPanel", false);
            var lobby = root.Find("Lobby");
            if (lobby == null)
            {
                Debug.LogError("[Client] UI_Menu has no Lobby panel; run Lucky Number → Setup → Rebuild Menu UI.");
                return;
            }
            lobby.gameObject.SetActive(true);
            var delay = 0.12f;
            foreach (var piece in new[] { "Logo", "Title", "Subtitle", "Card", "Tiers" })
            {
                UiSlide.In(lobby.Find(piece), left, delay);
                delay += 0.06f;
            }
            UiSlide.In(lobby.Find("Timer"), new Vector2(0f, -70f), 0.3f);
            UiSlide.In(lobby.Find("ExitSlot"), new Vector2(0f, -70f), 0.36f);
            UiSlide.In(lobby.Find("Count"), new Vector2(0f, 70f), 0.3f);

            _subtitle = Find<TMP_Text>(lobby, "Subtitle");
            _count = Find<TMP_Text>(lobby, "Count/Text");
            _timerLabel = Find<TMP_Text>(lobby, "Timer/Label");
            _timerValue = Find<TMP_Text>(lobby, "Timer/Value");
            _timerFill = Find<RectTransform>(lobby, "Timer/Track/Fill");
            _tagLayer = Find<RectTransform>(lobby, "Tags");

            for (var n = 1; n <= TierRule.Faces; n++)
            {
                var button = lobby.Find($"Card/Numbers/N{n}");
                if (button == null) continue;
                _numbers[n] = new NumberButton
                {
                    Lip = button.GetComponent<Image>(),
                    Face = Find<Image>(button, "Face"),
                    Label = Find<TMP_Text>(button, "Face/Label"),
                    Check = button.Find("Face/Check")?.gameObject,
                };
                var number = n;
                Bind(button, () =>
                {
                    var me = PlayerAvatar.Local;
                    if (me != null) me.PickLuckyNumber(number);
                    // No sound of its own: a number clicks like any menu button (Sahan, 2026-11-13).
                });
                // And only clicks: going from one number to the next, the hover tick and then the
                // click were two sounds for one pick.
                if (button.TryGetComponent<MenuButtonFx>(out var fx)) fx.QuietHover = true;
            }
            for (var n = 1; n <= TierRule.Faces; n++)
            {
                var cell = lobby.Find($"Tiers/R{n}");
                if (cell == null) continue;
                _tiers[n] = new TierCell
                {
                    Root = (RectTransform)cell,
                    Number = Find<TMP_Text>(cell, "Number"),
                    Tier = Find<TMP_Text>(cell, "Tier"),
                };
            }
            _tierFrame = Find<RectTransform>(lobby, "Tiers/Frame");
            if (_tierFrame != null) _tierFrameGroup = _tierFrame.gameObject.AddComponent<CanvasGroup>();
            Bind(lobby.Find("ExitSlot/Exit"), () =>
            {
                if (ClientBootstrap.Instance != null) ClientBootstrap.Instance.LeaveToMenu();
            });

            // One tag per slot, cloned from the template in the prefab. Back slots first, so the
            // tags of the front row are drawn over those behind them.
            var template = _tagLayer != null ? _tagLayer.Find("Tag") : null;
            if (template == null) return;
            for (var i = _slots.Count - 1; i >= 0; i--)
            {
                var slot = _slots[i];
                var go = Instantiate(template.gameObject, _tagLayer);
                go.SetActive(false);
                slot.Tag = new Tag
                {
                    Root = (RectTransform)go.transform,
                    Name = Find<TMP_Text>(go.transform, "Name"),
                    Badge = go.transform.Find("Badge")?.gameObject,
                    Number = Find<TMP_Text>(go.transform, "Badge/Number"),
                };
            }
            template.gameObject.SetActive(false);
        }

        private static void Bind(Transform t, UnityEngine.Events.UnityAction action)
        {
            var button = t != null ? t.GetComponent<Button>() : null;
            if (button == null) return;
            button.onClick.AddListener(action);
            if (!t.TryGetComponent<MenuButtonFx>(out _)) t.gameObject.AddComponent<MenuButtonFx>();
        }

        private static void SetActive(Transform root, string path, bool active)
        {
            var t = root.Find(path);
            if (t != null) t.gameObject.SetActive(active);
        }

        private static T Find<T>(Transform root, string path) where T : Component
        {
            var t = root != null ? root.Find(path) : null;
            return t != null ? t.GetComponent<T>() : null;
        }

        // ---- Every frame ---------------------------------------------------------------------------

        private void Update()
        {
            var me = PlayerAvatar.Local;
            if (me != null && me.IsSpawned && me.InRound.Value)
            {
                // Through black, not a cut (Sahan, 2026-11-13): the street fades out, the map fades in.
                if (!_tornDown && !ScreenFade.Black)
                {
                    ScreenFade.Out();
                    return;
                }
                TearDown();
                ScreenFade.In();
                return;
            }
            if (_tornDown || _ui == null) return;

            var match = MatchState.Instance;
            var phase = match != null ? match.Phase : MatchPhase.Warmup;

            _waiting.Clear();
            foreach (var avatar in PlayerAvatar.All)
                if (avatar != null && avatar.IsSpawned && !avatar.InRound.Value) _waiting.Add(avatar);

            SeatPlayers(me);
            DrawPanel(match, phase, me);
        }

        /// <summary>Who stands where: you in front, everyone else in the nearest free slot, kept for as long as they stay.</summary>
        private void SeatPlayers(PlayerAvatar me)
        {
            for (var i = 0; i < _slots.Count; i++)
            {
                var slot = _slots[i];
                if (slot.Occupant == null) continue; // also true for a despawned avatar
                if (!_waiting.Contains(slot.Occupant) || slot.Fixed != (slot.Occupant == me)) Vacate(slot);
            }

            foreach (var avatar in _waiting)
            {
                if (IndexOf(avatar) >= 0) continue;
                if (avatar == me)
                {
                    if (_slots.Count > 0) Seat(_slots[0], avatar);
                    continue;
                }
                for (var i = 1; i < _slots.Count; i++)
                {
                    if (_slots[i].Occupant != null) continue;
                    Seat(_slots[i], avatar);
                    break;
                }
            }

            // A slot whose occupant despawned between frames reads as empty above; hide it here.
            foreach (var slot in _slots)
                if (slot.Occupant == null && !slot.Fixed && slot.Root.gameObject.activeSelf) Vacate(slot);
        }

        private int IndexOf(PlayerAvatar avatar)
        {
            for (var i = 0; i < _slots.Count; i++)
                if (_slots[i].Occupant == avatar) return i;
            return -1;
        }

        private void Seat(Slot slot, PlayerAvatar avatar)
        {
            slot.Occupant = avatar;
            slot.Outfit = -1;
            if (slot.Fixed) return; // already standing there, idling, in the outfit this player equipped
            slot.ShownAt = Time.unscaledTime;
            slot.Root.localScale = Vector3.zero;
            slot.Root.gameObject.SetActive(true);
            if (slot.Animator != null)
            {
                slot.Animator.applyRootMotion = false;
                slot.Animator.speed = Random.Range(0.85f, 1.1f); // so they do not breathe in step
                slot.Animator.enabled = true;
            }
        }

        private static void Vacate(Slot slot)
        {
            slot.Occupant = null;
            if (!slot.Fixed) slot.Root.gameObject.SetActive(false);
            if (slot.Tag != null)
            {
                slot.Tag.Root.gameObject.SetActive(false);
                slot.Tag.Settled = false;
            }
        }

        private void DrawPanel(MatchState match, MatchPhase phase, PlayerAvatar me)
        {
            // ---- Text.
            var max = match != null ? match.MaxPlayers.Value : LaunchArgs.DefaultMaxPlayers;
            Set(_count, $"{Mathf.Max(1, _waiting.Count)} / {max} PLAYERS");

            var seconds = match != null ? match.SecondsLeft : 0f;
            // Until the local player has spawned there is no session to describe yet.
            if (me == null) phase = MatchPhase.Warmup;
            switch (phase)
            {
                case MatchPhase.Countdown:
                    Set(_subtitle, "Match starting soon...");
                    Set(_timerLabel, "MATCH STARTS IN");
                    Set(_timerValue, Clock(seconds));
                    break;
                case MatchPhase.InMatch:
                case MatchPhase.Results:
                    Set(_subtitle, "A match is running. You are in the next one.");
                    // Short enough to stay clear of the clock ("MATCH ENDS WITHIN" ran into it). The clock is
                    // the running match's time limit, so the next one may come sooner.
                    Set(_timerLabel, "NEXT MATCH IN");
                    Set(_timerValue, Clock(seconds));
                    break;
                default:
                    Set(_subtitle, me == null ? "Connecting..." : "Getting the lobby ready...");
                    Set(_timerLabel, "MATCH STARTS IN");
                    Set(_timerValue, "--:--");
                    break;
            }

            // The bar fills over the countdown. Its length is not replicated, only its end, and
            // the end moves when more players join: measure from the longest wait seen for this end.
            var fill = 0f;
            if (phase == MatchPhase.Countdown && match != null)
            {
                if (System.Math.Abs(match.PhaseEndsAt.Value - _countdownEndsAt) > 0.25)
                {
                    _countdownEndsAt = match.PhaseEndsAt.Value;
                    _countdownLength = Mathf.Max(_countdownLength, seconds);
                }
                if (_countdownLength > 0.01f) fill = 1f - Mathf.Clamp01(seconds / _countdownLength);
            }
            else
            {
                _countdownEndsAt = 0;
                _countdownLength = 0f;
            }
            if (_timerValue != null)
            {
                var hurry = phase == MatchPhase.Countdown && seconds <= HurrySeconds;
                _timerValue.rectTransform.localScale = Vector3.one * (hurry ? 1f + 0.12f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * Mathf.PI * 2f)) : 1f);
            }
            if (_timerFill != null)
            {
                var anchor = _timerFill.anchorMax;
                anchor.x = fill;
                _timerFill.anchorMax = anchor;
            }

            // ---- The picker: your number is the yellow one.
            var lucky = me != null ? me.LuckyNumber.Value : (byte)0;
            for (var n = 1; n <= TierRule.Faces; n++)
            {
                var button = _numbers[n];
                if (button.Face == null) continue;
                var own = n == lucky;
                button.Face.color = own ? PlayFace : GreenFace;
                if (button.Lip != null) button.Lip.color = own ? PlayLip : GreenLip;
                if (button.Label != null) button.Label.color = own ? PlayText : Cream;
                if (button.Check != null && button.Check.activeSelf != own) button.Check.SetActive(own);
            }

            DrawTiers(match != null ? match.Rule : TierRuleKind.ThreeTier, lucky);
        }

        /// <summary>
        /// Under the picker, what each roll would give the picked number. A new pick is not a cut:
        /// the frame slides to it, the colours fade, and every cell whose tier changed hops, the
        /// hops running outward from the pick.
        /// </summary>
        private void DrawTiers(TierRuleKind rule, int lucky)
        {
            var now = Time.unscaledTime;
            var picked = TierRule.IsFace(lucky);
            var key = lucky + ((int)rule << 4);
            var first = _tiersShown < 0;
            if (key != _tiersShown)
            {
                _tiersShown = key;
                for (var n = 1; n <= TierRule.Faces; n++)
                {
                    var cell = _tiers[n];
                    if (cell == null) continue;
                    var rank = TierRule.Rank(rule, lucky, n);
                    var pool = picked ? TierRule.Pool(rule, rank) : WeaponTier.Miss;
                    cell.ColorTo = pool == WeaponTier.Jackpot ? PlayFace : pool == WeaponTier.NearMiss ? TierNear : TierMiss;
                    cell.ScaleTo = pool == WeaponTier.Jackpot ? 1f : pool == WeaponTier.NearMiss ? TierNearScale : TierMissScale;
                    var label = picked ? $"TIER {rank + 1}" : "-";
                    if (cell.Tier != null && cell.Tier.text != label)
                    {
                        cell.Tier.text = label;
                        if (!first) cell.ChangedAt = now + Mathf.Abs(n - lucky) * TierRipple;
                    }
                    if (first)
                    {
                        if (cell.Number != null) cell.Number.color = cell.ColorTo;
                        if (cell.Tier != null) cell.Tier.color = cell.ColorTo;
                        cell.Scale = cell.ScaleTo;
                    }
                }
                if (picked && _tiers[lucky] != null)
                {
                    _tierFrameX = _tiers[lucky].Root.anchoredPosition.x;
                    // Nothing to slide from when it was not showing: it appears in place.
                    if (_tierFrame != null && (first || _tierFrameAlpha < 0.05f))
                        _tierFrame.anchoredPosition = new Vector2(_tierFrameX, _tierFrame.anchoredPosition.y);
                    else _tierFrameMovedAt = now;
                }
            }

            var dt = Time.unscaledDeltaTime;
            var fade = 1f - Mathf.Exp(-TierFade * dt);
            for (var n = 1; n <= TierRule.Faces; n++)
            {
                var cell = _tiers[n];
                if (cell == null) continue;
                if (cell.Number != null) cell.Number.color = Color.Lerp(cell.Number.color, cell.ColorTo, fade);
                if (cell.Tier != null) cell.Tier.color = Color.Lerp(cell.Tier.color, cell.ColorTo, fade);
                cell.Scale = Mathf.Lerp(cell.Scale, cell.ScaleTo, fade);
                var hop = (now - cell.ChangedAt) / TierHopSeconds;
                var lift = hop > 0f && hop < 1f ? Mathf.Sin(hop * Mathf.PI) : 0f;
                cell.Root.localScale = Vector3.one * (cell.Scale * (1f + 0.14f * lift));
            }

            if (_tierFrame == null) return;
            _tierFrameAlpha = Mathf.MoveTowards(_tierFrameAlpha, picked ? 1f : 0f, dt * 8f);
            if (_tierFrameGroup != null) _tierFrameGroup.alpha = _tierFrameAlpha;
            var at = _tierFrame.anchoredPosition;
            at.x = Mathf.Lerp(at.x, _tierFrameX, 1f - Mathf.Exp(-TierFrameFollow * dt));
            _tierFrame.anchoredPosition = at;
            // Stretched along the way while it travels, and a small bounce as it lands.
            var stretch = Mathf.Clamp01(Mathf.Abs(_tierFrameX - at.x) / 120f);
            var land = Mathf.Clamp01((now - _tierFrameMovedAt) / 0.32f);
            var bounce = land < 1f ? Mathf.Sin(land * Mathf.PI) * 0.08f : 0f;
            _tierFrame.localScale = new Vector3(1f + 0.25f * stretch + bounce, 1f - 0.12f * stretch + bounce, 1f);
        }

        private void LateUpdate()
        {
            // The camera's slow drift is still the MenuController's.
            if (_tornDown || _stageCamera == null || _ui == null) return;

            var me = PlayerAvatar.Local;
            _tagSlots.Clear();
            _tagBoxes.Clear();
            foreach (var slot in _slots)
            {
                if (slot.Occupant == null || !slot.Root.gameObject.activeSelf) continue;

                // Pop in: a quick overshoot, so an arrival catches the eye.
                if (!slot.Fixed)
                {
                    var age = (Time.unscaledTime - slot.ShownAt) / PopSeconds;
                    slot.Root.localScale = Vector3.one * (age >= 1f ? 1f : PopCurve(age));
                }

                // Everyone stands there in the outfit they chose (bots are dealt one).
                if (!slot.Fixed && slot.Animator != null && slot.Outfit != slot.Occupant.OutfitIndex.Value)
                {
                    slot.Outfit = slot.Occupant.OutfitIndex.Value;
                    var catalog = OutfitCatalog.Load();
                    if (catalog != null) catalog.Apply(slot.Animator.transform, slot.Outfit);
                }

                MeasureTag(slot, slot.Occupant == me);
            }

            // Tags of the people at the back go on top of the tags in front of them (LobbyLayout).
            while (_tagPositions.Count < _tagBoxes.Count) _tagPositions.Add(default);
            LobbyLayout.ResolveTags(_tagBoxes, _tagPositions);
            var blend = 1f - Mathf.Exp(-TagFollow * Time.unscaledDeltaTime);
            for (var i = 0; i < _tagSlots.Count; i++)
            {
                var tag = _tagSlots[i].Tag;
                // A tag that has just appeared starts in place; after that it glides, so a
                // reshuffle when someone joins or leaves is not a jump.
                tag.Root.anchoredPosition = tag.Settled ? Vector2.Lerp(tag.Root.anchoredPosition, _tagPositions[i], blend) : _tagPositions[i];
                tag.Settled = true;
            }
        }

        private static float PopCurve(float t)
        {
            t = Mathf.Clamp01(t);
            const float overshoot = 1.70158f;
            var u = t - 1f;
            return 1f + (overshoot + 1f) * u * u * u + overshoot * u * u;
        }

        /// <summary>Fills in a slot's tag and notes where it wants to be; <see cref="LateUpdate"/> places them all together.</summary>
        private void MeasureTag(Slot slot, bool mine)
        {
            var tag = slot.Tag;
            if (tag == null || _tagLayer == null) return;

            var head = slot.Root.position + Vector3.up * (LobbyLayout.TagHeight * slot.Root.localScale.y);
            var screen = _stageCamera.WorldToScreenPoint(head);
            var visible = screen.z > 0.1f;
            if (tag.Root.gameObject.activeSelf != visible)
            {
                tag.Root.gameObject.SetActive(visible);
                tag.Settled = false;
            }
            if (!visible) return;

            var avatar = slot.Occupant;
            var label = avatar.DisplayName.ToUpperInvariant();
            Set(tag.Name, mine ? $"{label} · YOU" : label);
            var lucky = avatar.LuckyNumber.Value;
            var number = TierRule.IsFace(lucky) ? lucky.ToString() : "?";
            if (tag.Number != null && tag.Number.text != number)
            {
                tag.Number.text = number;
                if (tag.Settled) tag.NumberChangedAt = Time.unscaledTime;
            }
            if (tag.Badge != null)
            {
                var punch = Mathf.Clamp01(1f - (Time.unscaledTime - tag.NumberChangedAt) / BadgePunchSeconds);
                tag.Badge.transform.localScale = Vector3.one * (1f + 0.45f * punch * punch);
            }

            // Tags shrink a little with distance, so the back row does not shout over the front.
            var scale = LobbyLayout.TagScale(screen.z);
            tag.Root.localScale = Vector3.one * scale;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_tagLayer, screen, null, out var local);
            _tagSlots.Add(slot);
            _tagBoxes.Add(new LobbyLayout.TagBox { Anchor = local, Size = tag.Root.rect.size * scale, Distance = screen.z });
        }

        private static string Clock(float seconds)
        {
            var s = Mathf.CeilToInt(seconds);
            return $"{s / 60:00}:{s % 60:00}";
        }

        private static void Set(TMP_Text label, string value)
        {
            if (label != null && label.text != value) label.text = value;
        }
    }
}
