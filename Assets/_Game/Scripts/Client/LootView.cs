using System.Collections.Generic;
using Game.Shared;
using TMPro;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Draws chests and cash from replicated state only (GAME_DESIGN.md §4.6;
    /// <see cref="MatchState.GetChest"/>, <see cref="MatchState.GetPile"/>,
    /// <see cref="PlayerAvatar.OpeningChest"/>, <see cref="PlayerAvatar.CashChanged"/>).
    ///
    /// A chest is the orange case from Resources/LootModelSet. Closed, it gives itself away with
    /// a few gold glints rising off it and a short rattle every few seconds; nothing floats over
    /// it (Sahan did not like a gold "$" on top: 2026-11-12). While somebody is opening it the
    /// lid lifts and shakes, so others can see it happening; opened, the lid swings back, gold
    /// bursts out and the glints stop. A pile is a heap of notes with its amount written over
    /// it. When somebody gains or drops cash, the amount rises from them and fades.
    /// Over the head of the player this peer plays, where the name tag would be, stands
    /// "Open chest (Hold E)" while a chest is in reach, and a bar that fills while it opens
    /// (Sahan, 2026-11-13: there, not on the HUD).
    ///
    /// The models' colliders are removed: the server has no chests in its world, and movement is
    /// simulated by the owner, so a collider here would block only the local player.
    /// Everything is on <see cref="MapOverlay.HiddenLayer"/>: chests differ from match to match
    /// and must not be in the map's photograph. The glints are plain squares drawn with
    /// Resources/CircleWall (vertex colour, no texture), turned to stand on a corner.
    /// Created at runtime by <see cref="ClientBootstrap"/>.
    /// </summary>
    public sealed class LootView : MonoBehaviour
    {
        private const string GlintMaterialName = "CircleWall";
        private static readonly Color Gold = new Color32(0xF5, 0xC6, 0x3D, 0xFF);
        private static readonly Color GlintColor = new(1f, 0.86f, 0.35f, 1f);
        private static readonly Color Red = new Color32(0xE2, 0x4B, 0x41, 0xFF);
        /// <summary>Degrees the lid swings back, and how long it takes.</summary>
        private const float LidAngle = 105f, LidSeconds = 0.35f;
        /// <summary>How far the lid lifts while somebody works on it, and how much it shakes.</summary>
        private const float PryAngle = 9f, PryShake = 4f;
        /// <summary>A closed chest rattles for this long, this often.</summary>
        private const float RattleSeconds = 0.45f, RattleEvery = 3.6f, RattleDegrees = 4f;
        private const float PileLabelHeight = 1.0f;
        /// <summary>Where the name tag would be (Nameplate.Offset): your own avatar has none, so the prompt goes there.</summary>
        private const float PromptHeight = 2.7f;
        private const float BarWidth = 1.7f, BarHeight = 0.16f, BarInset = 0.03f, BarDrop = 0.42f;
        private static readonly Color BarBack = new(0.06f, 0.08f, 0.10f, 0.85f);
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private const float PopupSeconds = 1.6f, PopupRise = 1.4f, PopupHeight = 3.3f;

        private sealed class ChestView
        {
            public GameObject Root;
            public Transform Model, Lid;
            public Quaternion LidClosed;
            public ParticleSystem Glints, Burst;
            /// <summary>0 = closed, 1 = fully open.</summary>
            public float Open;
            public bool Seen, WasOpened;
        }

        private sealed class PileView
        {
            public GameObject Root;
            public TextMeshPro Label;
            public int Amount = -1;
        }

        private struct Popup
        {
            public TextMeshPro Label;
            public Vector3 From;
            public float Start;
        }

        private readonly ChestView[] _chests = new ChestView[Loot.MaxChests];
        private readonly PileView[] _piles = new PileView[Loot.MaxPiles];
        private readonly bool[] _worked = new bool[Loot.MaxChests];
        private readonly List<Popup> _popups = new();
        // Over the head of the player this peer plays (or watches): "Open chest (Hold E)" and the bar that fills.
        private GameObject _prompt;
        private TextMeshPro _promptText;
        private GameObject _bar;
        private Transform _barFill;
        private LootModelSet _models;
        private Material _glint;
        private Camera _camera;

        private void Awake()
        {
            _models = Resources.Load<LootModelSet>(LootModelSet.ResourceName);
            if (_models == null) Debug.LogWarning("[Client] Resources/LootModelSet missing; run MainSceneSetup.EnsureLootModels. Chests are drawn as boxes.");
            _glint = Resources.Load<Material>(GlintMaterialName);
        }

        private void OnEnable() => PlayerAvatar.CashChanged += OnCashChanged;
        private void OnDisable() => PlayerAvatar.CashChanged -= OnCashChanged;

        private void OnDestroy()
        {
            foreach (var c in _chests) if (c != null && c.Root != null) Destroy(c.Root);
            foreach (var p in _piles) if (p != null && p.Root != null) Destroy(p.Root);
            foreach (var p in _popups) if (p.Label != null) Destroy(p.Label.gameObject);
            _popups.Clear();
            if (_prompt != null) Destroy(_prompt);
        }

        private void LateUpdate()
        {
            var state = MatchState.Instance;
            if (_camera == null) _camera = Camera.main;
            var facing = _camera != null ? _camera.transform.rotation : Quaternion.identity;

            // Which chests somebody is working on right now.
            for (var i = 0; i < _worked.Length; i++) _worked[i] = false;
            foreach (var avatar in PlayerAvatar.All)
            {
                if (avatar == null || !avatar.IsSpawned || !avatar.IsAlive.Value) continue;
                var slot = avatar.OpeningChest.Value - 1;
                if (slot >= 0 && slot < _worked.Length) _worked[slot] = true;
            }

            for (var i = 0; i < Loot.MaxChests; i++)
            {
                var chest = state != null ? state.GetChest(i) : default;
                var view = _chests[i];
                // The chests stand in Main, which is loaded afresh for every match, while this
                // component lives on across them: one whose object went with the old scene is built again.
                if (view != null && view.Root == null) view = _chests[i] = null;
                if (!chest.Active)
                {
                    if (view != null && view.Root.activeSelf) view.Root.SetActive(false);
                    if (view != null) view.Seen = false;
                    continue;
                }
                view ??= _chests[i] = BuildChest(_models, _glint, $"Chest_{i}");
                if (!view.Root.activeSelf) view.Root.SetActive(true);

                // A chest first seen already open (a spectator who joined late) neither swings nor bursts.
                if (!view.Seen)
                {
                    view.Seen = true;
                    view.Open = chest.Opened ? 1f : 0f;
                    view.WasOpened = chest.Opened;
                    view.Root.transform.SetPositionAndRotation(chest.Position, Quaternion.Euler(0f, Yaw(chest.Position), 0f));
                }
                if (chest.Opened && !view.WasOpened && view.Burst != null) view.Burst.Emit(30);
                view.WasOpened = chest.Opened;

                view.Open = Mathf.MoveTowards(view.Open, chest.Opened ? 1f : 0f, Time.deltaTime / LidSeconds);
                Pose(view, view.Open, !chest.Opened && _worked[i], Time.time, i * 1.3f);

                if (view.Glints != null)
                {
                    var emission = view.Glints.emission;
                    if (emission.enabled == chest.Opened) emission.enabled = !chest.Opened;
                }
            }

            for (var i = 0; i < Loot.MaxPiles; i++)
            {
                var pile = state != null ? state.GetPile(i) : default;
                var view = _piles[i];
                if (view != null && view.Root == null) view = _piles[i] = null;
                if (!pile.Active)
                {
                    if (view != null && view.Root.activeSelf) view.Root.SetActive(false);
                    continue;
                }
                view ??= _piles[i] = BuildPile(_models, _glint, $"CashPile_{i}");
                if (!view.Root.activeSelf) view.Root.SetActive(true);
                view.Root.transform.position = pile.Position;
                if (view.Amount != pile.Amount)
                {
                    view.Amount = pile.Amount;
                    view.Label.text = $"${pile.Amount}";
                }
                view.Label.transform.SetPositionAndRotation(pile.Position + Vector3.up * PileLabelHeight, facing);
            }

            DrawPrompt(state, facing);

            for (var i = _popups.Count - 1; i >= 0; i--)
            {
                var popup = _popups[i];
                var t = (Time.time - popup.Start) / PopupSeconds;
                if (t >= 1f || popup.Label == null)
                {
                    if (popup.Label != null) Destroy(popup.Label.gameObject);
                    _popups.RemoveAt(i);
                    continue;
                }
                popup.Label.transform.SetPositionAndRotation(popup.From + Vector3.up * (PopupRise * (1f - (1f - t) * (1f - t))), facing);
                popup.Label.alpha = t < 0.6f ? 1f : 1f - (t - 0.6f) / 0.4f;
            }
        }

        /// <summary>
        /// Over your own head, where the name tag used to be: "Open chest (Hold E)" while a closed
        /// chest is in reach, and under it the bar while it is being opened. A spectator sees the
        /// bar (not the prompt) over whoever they watch.
        /// </summary>
        private void DrawPrompt(MatchState state, Quaternion facing)
        {
            var me = PlayerAvatar.Local;
            var playing = me != null && me.IsSpawned && me.IsAlive.Value && me.InRound.Value;
            var shown = playing ? me : SpectatorController.Watching;
            var live = state != null && state.Config != null && state.Phase == MatchPhase.InMatch
                       && shown != null && shown.IsSpawned && shown.IsAlive.Value && shown.InRound.Value;
            var opening = live && shown.IsOpening;
            var offer = live && playing && (opening || state.ChestInReach(shown.transform.position) >= 0);

            if (!offer && !opening)
            {
                if (_prompt != null && _prompt.activeSelf) _prompt.SetActive(false);
                return;
            }
            if (_prompt == null) BuildPrompt();
            if (!_prompt.activeSelf) _prompt.SetActive(true);
            _prompt.transform.SetPositionAndRotation(shown.transform.position + Vector3.up * PromptHeight, facing);

            if (_promptText.gameObject.activeSelf != offer) _promptText.gameObject.SetActive(offer);
            if (offer)
            {
                var text = Loot.IsJackpot(shown.LuckyNumber.Value, state.CurrentRoll.Value)
                    ? $"Open chest (Hold E)\n<size=75%><color=#F5C63D>JACKPOT ×{state.Config.ChestJackpotMultiplier:0.#}</color></size>"
                    : "Open chest (Hold E)";
                if (_promptText.text != text) _promptText.text = text;
            }

            if (_bar.activeSelf != opening) _bar.SetActive(opening);
            if (opening)
            {
                var progress = Loot.OpenProgress(shown.OpeningSince.Value, state.NetworkManager.ServerTime.Time, state.Config.ChestOpenSeconds);
                var width = (BarWidth - BarInset * 2f) * progress;
                _barFill.localScale = new Vector3(Mathf.Max(0.0001f, width), BarHeight - BarInset * 2f, 1f);
                _barFill.localPosition = new Vector3(-BarWidth * 0.5f + BarInset + width * 0.5f, 0f, -0.01f);
            }
        }

        private void BuildPrompt()
        {
            _prompt = new GameObject("ChestPrompt") { layer = MapOverlay.HiddenLayer };
            _promptText = Label("Text", "Open chest (Hold E)", 4.2f, Color.white);
            _promptText.transform.SetParent(_prompt.transform, false);
            _promptText.alignment = TextAlignmentOptions.Bottom;
            _promptText.rectTransform.pivot = new Vector2(0.5f, 0f);
            _promptText.transform.localPosition = Vector3.zero;

            _bar = new GameObject("Bar") { layer = MapOverlay.HiddenLayer };
            _bar.transform.SetParent(_prompt.transform, false);
            _bar.transform.localPosition = new Vector3(0f, -BarDrop * 0.5f, 0f);
            var back = Quad("Back", _bar.transform, BarBack, 0);
            back.localScale = new Vector3(BarWidth, BarHeight, 1f);
            _barFill = Quad("Fill", _bar.transform, Gold, 1);
            _bar.SetActive(false);
        }

        /// <summary>A flat rectangle in one colour (Resources/CircleWall), facing whatever its parent faces.</summary>
        private Transform Quad(string name, Transform parent, Color color, int order)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            go.layer = MapOverlay.HiddenLayer;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            var renderer = go.GetComponent<MeshRenderer>();
            if (_glint != null) renderer.sharedMaterial = _glint;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingOrder = order;
            var block = new MaterialPropertyBlock();
            block.SetColor(ColorId, color);
            renderer.SetPropertyBlock(block);
            return go.transform;
        }

        /// <summary>The lid and the body at a moment: swung open by <paramref name="open"/>, pried at while worked on, rattling now and then while left alone.</summary>
        private static void Pose(ChestView view, float open, bool worked, float time, float phase)
        {
            var lid = LidAngle * Mathf.SmoothStep(0f, 1f, open);
            var tilt = 0f;
            if (open <= 0f)
            {
                if (worked)
                {
                    lid = PryAngle + PryShake * Mathf.Sin(time * 37f);
                }
                else
                {
                    var since = Mathf.Repeat(time + phase, RattleEvery);
                    if (since < RattleSeconds)
                        tilt = RattleDegrees * Mathf.Sin(since * 42f) * (1f - since / RattleSeconds);
                }
            }
            if (view.Lid != null) view.Lid.localRotation = view.LidClosed * Quaternion.Euler(-lid, 0f, 0f);
            if (view.Model != null) view.Model.localRotation = Quaternion.Euler(0f, 0f, tilt);
        }

        // ---- Events --------------------------------------------------------------------------------

        private void OnCashChanged(PlayerAvatar avatar, int amount, CashSource source)
        {
            if (avatar == null || amount == 0) return;
            var text = source switch
            {
                CashSource.JackpotChest => $"JACKPOT\n+${amount}",
                CashSource.Dropped => $"-${-amount}",
                _ => $"+${amount}",
            };
            var label = Label("CashPopup", text, source == CashSource.JackpotChest ? 7f : 5.5f, source == CashSource.Dropped ? Red : Gold);
            _popups.Add(new Popup { Label = label, From = avatar.transform.position + Vector3.up * PopupHeight, Start = Time.time });
        }

        // ---- Building ------------------------------------------------------------------------------

        private static ChestView BuildChest(LootModelSet models, Material glint, string name)
        {
            var view = new ChestView { Root = new GameObject(name) };
            var model = Model(models != null ? models.Chest : null, view.Root.transform, new Vector3(1.2f, 0.6f, 0.9f), new Color(0.9f, 0.55f, 0.1f));
            view.Model = model.transform;
            foreach (var t in model.GetComponentsInChildren<Transform>())
            {
                if (t.name.IndexOf("Lid", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                view.Lid = t;
                view.LidClosed = t.localRotation;
                break;
            }
            if (glint != null && Application.isPlaying)
            {
                view.Glints = Glints(view.Root.transform, glint, new Vector3(1.3f, 1.1f, 0.1f), 0.55f, 5f);
                view.Burst = Burst(view.Root.transform, glint);
            }
            SetLayer(view.Root);
            return view;
        }

        /// <summary>Loose notes with a few bundles heaped on them, so a drop reads from the game camera.</summary>
        private static PileView BuildPile(LootModelSet models, Material glint, string name)
        {
            var view = new PileView { Root = new GameObject(name) };
            var loose = Model(models != null ? models.Pile : null, view.Root.transform, new Vector3(0.9f, 0.1f, 0.8f), new Color(0.45f, 0.75f, 0.45f));
            loose.transform.localScale *= 1.5f;
            if (models != null && models.Stack != null)
            {
                // x, height, z, turn: three on the ground, two across them.
                var spots = new[]
                {
                    new Vector4(-0.22f, 0f, 0.05f, 15f), new Vector4(0.24f, 0f, -0.08f, -35f), new Vector4(0.02f, 0f, 0.3f, 80f),
                    new Vector4(0f, 0.17f, 0.02f, 60f), new Vector4(0.1f, 0.34f, 0.08f, -10f),
                };
                foreach (var spot in spots)
                {
                    var stack = Model(models.Stack, view.Root.transform, Vector3.one, Color.white);
                    stack.transform.localPosition = new Vector3(spot.x, spot.y, spot.z);
                    stack.transform.localRotation = Quaternion.Euler(0f, spot.w, 0f);
                    stack.transform.localScale *= 2.2f;
                }
            }
            if (glint != null && Application.isPlaying) Glints(view.Root.transform, glint, new Vector3(0.9f, 0.9f, 0.1f), 0.35f, 3f);
            view.Label = Label(name + "_Label", "", 4.5f, Gold);
            view.Label.transform.SetParent(view.Root.transform, true);
            SetLayer(view.Root);
            return view;
        }

        /// <summary>For editor previews (no Play mode): a chest, closed or open, or a pile with an amount, built under <paramref name="parent"/>.</summary>
        public static GameObject BuildSample(Transform parent, Vector3 localPosition, float yaw, bool pile, float open, Camera camera)
        {
            var models = Resources.Load<LootModelSet>(LootModelSet.ResourceName);
            GameObject root;
            if (pile)
            {
                var view = BuildPile(models, null, "CashPileSample");
                view.Label.text = "$240";
                view.Label.transform.localPosition = Vector3.up * PileLabelHeight;
                if (camera != null) view.Label.transform.rotation = camera.transform.rotation;
                root = view.Root;
            }
            else
            {
                var view = BuildChest(models, null, "ChestSample");
                Pose(view, open, false, 100f, 0f);
                root = view.Root;
            }
            root.transform.SetParent(parent, false);
            root.transform.localPosition = localPosition;
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return root;
        }

        /// <summary>The pack's model without its colliders, or a plain box of the given size when the set is missing.</summary>
        private static GameObject Model(GameObject prefab, Transform parent, Vector3 fallbackSize, Color fallbackColor)
        {
            GameObject model;
            if (prefab != null)
            {
                model = Instantiate(prefab, parent);
                model.transform.localPosition = Vector3.zero;
            }
            else
            {
                model = GameObject.CreatePrimitive(PrimitiveType.Cube);
                model.transform.SetParent(parent, false);
                model.transform.localScale = fallbackSize;
                model.transform.localPosition = Vector3.up * (fallbackSize.y * 0.5f);
                model.GetComponent<Renderer>().material.color = fallbackColor;
            }
            model.transform.localRotation = Quaternion.identity;
            foreach (var collider in model.GetComponentsInChildren<Collider>())
            {
                if (Application.isPlaying) Destroy(collider);
                else DestroyImmediate(collider);
            }
            return model;
        }

        /// <summary>A few gold glints rising from a box of the given size (width, depth, thickness) at a height.</summary>
        private static ParticleSystem Glints(Transform parent, Material material, Vector3 box, float height, float perSecond)
        {
            var ps = NewParticles("Glints", parent, material);
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.0f, 1.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.07f, 0.14f);
            main.maxParticles = 32;
            var emission = ps.emission;
            emission.rateOverTime = perSecond;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = box;
            shape.position = new Vector3(0f, height, 0f);
            shape.rotation = new Vector3(-90f, 0f, 0f); // the box lies flat and sends them up
            Fade(ps, 0.25f);
            ps.Play();
            return ps;
        }

        /// <summary>Gold thrown up out of a chest as it opens; fired by hand with Emit.</summary>
        private static ParticleSystem Burst(Transform parent, Material material)
        {
            var ps = NewParticles("Burst", parent, material);
            var main = ps.main;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 5.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.1f, 0.2f);
            main.gravityModifier = 1.3f;
            main.maxParticles = 64;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = 0.3f;
            shape.position = new Vector3(0f, 0.4f, 0f);
            shape.rotation = new Vector3(-90f, 0f, 0f);
            Fade(ps, 0.05f);
            ps.Play();
            return ps;
        }

        private static ParticleSystem NewParticles(string name, Transform parent, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startColor = GlintColor;
            main.startRotation = 45f * Mathf.Deg2Rad; // a square on its corner
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return ps;
        }

        /// <summary>In over the first <paramref name="fadeIn"/> of its life, out over the last third.</summary>
        private static void Fade(ParticleSystem ps, float fadeIn)
        {
            var colour = ps.colorOverLifetime;
            colour.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, fadeIn), new GradientAlphaKey(1f, 0.66f), new GradientAlphaKey(0f, 1f) });
            colour.color = gradient;
        }

        /// <summary>Text in the world, outlined so it reads over grass and road alike. The caller turns it to the camera.</summary>
        private static TextMeshPro Label(string name, string text, float size, Color color)
        {
            var go = new GameObject(name) { layer = MapOverlay.HiddenLayer };
            var label = go.AddComponent<TextMeshPro>();
            label.rectTransform.sizeDelta = new Vector2(8f, 3f);
            label.alignment = TextAlignmentOptions.Center;
            label.fontSize = size;
            label.fontStyle = FontStyles.Bold;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.color = color;
            label.outlineColor = new Color32(0x10, 0x14, 0x1A, 0xFF);
            label.outlineWidth = 0.25f;
            label.text = text;
            return label;
        }

        private static void SetLayer(GameObject root)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = MapOverlay.HiddenLayer;
        }

        /// <summary>Which way a chest faces: fixed by where it stands, so every peer turns it alike.</summary>
        private static float Yaw(Vector3 position) =>
            Mathf.Repeat(Mathf.Round(position.x * 10f) * 37f + Mathf.Round(position.z * 10f) * 101f, 360f);
    }
}
