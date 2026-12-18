using System.Collections.Generic;
using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// The map: a square panel in the middle of the screen, shown while Tab is held (it replaced
    /// the small corner minimap, Sahan 2026-11-12).
    ///
    /// The picture is the arena itself seen from straight above, photographed once by a camera
    /// that is switched on for a frame or two as the first match starts, so it always matches
    /// the scene as it is, hand edits included, and costs nothing afterwards. Not earlier: in the
    /// lobby the menu street stands on the same ground and the arena's sun is off. The pads, the
    /// holograms and the circle's wall are on <see cref="HiddenLayer"/>, which that camera does
    /// not see, and fog is off while it looks. The picture is taken again 1.5 and 5 seconds later,
    /// in case something was not ready the first time. On it: the names of the map's set
    /// pieces (every object under "Map" called Section_Something), the free power-up pads as
    /// their icons, the circle (red beyond the wall, a dashed ring where it is heading) and the
    /// shown player as an arrow. Other players are not on it. A legend names the five power-ups.
    ///
    /// Built in code under the HUD's canvas (reference 1920 × 1080) by <see cref="HudController"/>;
    /// the shapes are small uGUI graphics defined below, so it needs no sprites of its own.
    /// </summary>
    public sealed class MapOverlay : MonoBehaviour
    {
        /// <summary>Metres across the picture: the arena and a strip of what lies beyond its fence.</summary>
        public const float WorldSize = PlayArea.ArenaHalfExtent * 2f + 8f;
        private const float MapPixels = 760f;
        private const int TexturePixels = 1024;
        private const float Margin = 14f, HeaderHeight = 44f, LegendHeight = 50f;
        /// <summary>
        /// Layer for things that move or come and go in a match and so must not be in the map's
        /// picture (Unity's built-in "TransparentFX"; every other camera draws it as usual).
        /// </summary>
        public const int HiddenLayer = 1;
        /// <summary>Frames to let the match's first moments settle (street gone, sun back) before the picture is taken.</summary>
        private const int SettleFrames = 8;
        /// <summary>Seconds after the first picture at which it is taken again.</summary>
        private static readonly float[] Retakes = { 1.5f, 5f };
        /// <summary>Share of the legend's width each power-up gets, in <see cref="PowerUps.Kinds"/> order: the long name needs more.</summary>
        private static readonly float[] LegendShare = { 0.17f, 0.28f, 0.17f, 0.20f, 0.18f };

        private static readonly Color Panel = new(0.06f, 0.08f, 0.11f, 0.94f);
        private static readonly Color Yellow = new Color32(0xF5, 0xC6, 0x3D, 0xFF);
        private static readonly Color Ink = new(0.05f, 0.06f, 0.08f, 0.92f);

        private GameObject _root;
        private RectTransform _map;
        private RawImage _picture;
        private ZoneGraphic _zone;
        private RectTransform _player;
        private readonly RectTransform[] _pads = new RectTransform[PowerUps.MaxPads];
        private readonly PolyGraphic[] _padIcons = new PolyGraphic[PowerUps.MaxPads];
        private readonly PowerUpKind[] _padKinds = new PowerUpKind[PowerUps.MaxPads];
        /// <summary>Closed chests (GAME_DESIGN.md §4.6): a small gold box each; an opened one is not shown.</summary>
        private readonly RectTransform[] _chests = new RectTransform[Loot.MaxChests];
        private TMP_Text _template;
        private RectTransform _labels;

        private Camera _camera;
        private RenderTexture _texture;
        private int _framesToShoot = -1;
        private int _settled, _taken;
        private float _firstAt;
        private bool _shot, _fogWas;
#if UNITY_EDITOR
        private bool _asyncWas;
#endif

        /// <summary>True while the map is up (the HUD could dim other things; nothing needs it yet).</summary>
        public static bool Showing { get; private set; }

        public void Init(RectTransform hud, TMP_Text template)
        {
            _template = template;
            Build(hud);
            _root.SetActive(false);
        }

        private void OnDestroy()
        {
            Showing = false;
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= BeforeCamera;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= AfterCamera;
            if (_camera != null) Discard(_camera.gameObject);
            if (_texture != null) { _texture.Release(); Discard(_texture); }
        }

        // An editor preview builds and drops this outside Play mode, where Destroy is not allowed.
        private static void Discard(Object thing)
        {
            if (Application.isPlaying) Destroy(thing);
            else DestroyImmediate(thing);
        }

        private void OnDisable()
        {
            Showing = false;
            if (_root != null && _root.activeSelf) _root.SetActive(false);
        }

        private void Update()
        {
            if (_root == null) return;
            var match = MatchState.Instance;
            // The arena as it is in a match: not while the lobby's street is still standing on it.
            var inMatch = match != null && !LobbyController.Showing && (match.Phase == MatchPhase.InMatch || match.Phase == MatchPhase.Results);
            if (!_shot && inMatch && ++_settled > SettleFrames) Photograph();
            // Taken again a little later, twice: whatever was not ready the first time (a shader
            // still compiling, a texture still streaming in) is by then.
            if (_shot && inMatch && _taken <= Retakes.Length && Time.unscaledTime >= _firstAt + Retakes[_taken - 1])
            {
                _shot = false;
                _framesToShoot = -2;
                Photograph();
            }

            var keyboard = Keyboard.current;
            var show = keyboard != null && keyboard.tabKey.isPressed && match != null;
            if (_root.activeSelf != show) _root.SetActive(show);
            Showing = show;
            if (show) Draw(match);
        }

        // ---- The photograph ---------------------------------------------------------------------

        /// <summary>
        /// Switches a camera on for one frame, looking straight down at the arena with north (+z)
        /// up, and keeps what it saw. Letting the pipeline render it in its normal turn works in
        /// every build; asking a camera to render on the spot does not everywhere.
        /// </summary>
        private void Photograph()
        {
            if (_framesToShoot == -1)
            {
                _texture = new RenderTexture(TexturePixels, TexturePixels, 24) { name = "MapPicture" };
                var go = new GameObject("MapCamera");
                go.transform.SetPositionAndRotation(new Vector3(0f, 150f, 0f), Quaternion.Euler(90f, 0f, 0f));
                _camera = go.AddComponent<Camera>();
                _camera.orthographic = true;
                _camera.orthographicSize = WorldSize * 0.5f;
                _camera.nearClipPlane = 1f;
                _camera.farClipPlane = 400f;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0.16f, 0.22f, 0.12f);
                _camera.cullingMask = ~((1 << 5) | (1 << HiddenLayer)); // no UI (nameplates), nothing that comes and goes
                _camera.depth = -50f;
                _camera.targetTexture = _texture;
                _picture.texture = _texture;
                CollectPlaces();
                _framesToShoot = -2;
            }

            if (_framesToShoot == -2)
            {
                // A take starts: the camera on, and fog off while it looks.
                _camera.enabled = true;
                UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering += BeforeCamera;
                UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += AfterCamera;
                _framesToShoot = 2;
                return;
            }

            if (--_framesToShoot > 0) return;
            _camera.enabled = false;
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= BeforeCamera;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= AfterCamera;
            if (_taken == 0) _firstAt = Time.unscaledTime;
            _taken++;
            _shot = true;
        }

        // From 150 m up, the scene's fog would wash the whole picture out.
        private void BeforeCamera(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera) return;
            _fogWas = RenderSettings.fog;
            RenderSettings.fog = false;
#if UNITY_EDITOR
            // Without fog the ground needs a shader variant nothing else has asked for. The editor
            // compiles variants in the background and draws bright cyan meanwhile, which is what
            // the first picture was made of (Sahan, 2026-11-12): make it wait for this camera.
            _asyncWas = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
#endif
        }

        private void AfterCamera(UnityEngine.Rendering.ScriptableRenderContext context, Camera camera)
        {
            if (camera != _camera) return;
            RenderSettings.fog = _fogWas;
#if UNITY_EDITOR
            UnityEditor.ShaderUtil.allowAsyncCompilation = _asyncWas;
#endif
        }

        /// <summary>The map's set pieces: whatever under "Map" is called Section_Something, by name and place.</summary>
        private void CollectPlaces()
        {
            var map = GameObject.Find("Map");
            if (map == null || _template == null) return;
            var seen = new List<Vector2>();
            foreach (var t in map.GetComponentsInChildren<Transform>(false))
            {
                if (!t.name.StartsWith("Section_", System.StringComparison.Ordinal)) continue;
                var at = ToMap(t.position);
                if (Mathf.Abs(at.x) > MapPixels * 0.5f || Mathf.Abs(at.y) > MapPixels * 0.5f) continue;
                // A section inside a section would be the same place twice.
                var twice = false;
                foreach (var other in seen) twice |= (other - at).sqrMagnitude < 4f;
                if (twice) continue;
                seen.Add(at);

                var label = Label(PlaceName(t.name), _labels, 12.5f, TextAlignmentOptions.Center, new Vector2(150f, 18f));
                label.rectTransform.anchoredPosition = at + new Vector2(0f, -1f);
                label.color = new Color(1f, 1f, 1f, 0.92f);
                label.characterSpacing = 4f;
            }
        }

        /// <summary>"Section_BusStop (2)" → "BUS STOP".</summary>
        private static string PlaceName(string objectName)
        {
            var raw = objectName.Substring("Section_".Length);
            var name = new System.Text.StringBuilder();
            foreach (var c in raw)
            {
                if (c == '(' || char.IsDigit(c)) break;
                if (c == '_' || c == ' ') { if (name.Length > 0 && name[name.Length - 1] != ' ') name.Append(' '); continue; }
                if (char.IsUpper(c) && name.Length > 0 && name[name.Length - 1] != ' ') name.Append(' ');
                name.Append(char.ToUpperInvariant(c));
            }
            return name.ToString().Trim();
        }

        // ---- Every frame it is up ----------------------------------------------------------------

        private static Vector2 ToMap(Vector3 world) => new Vector2(world.x, world.z) * (MapPixels / WorldSize);

        private void Draw(MatchState match)
        {
            var circle = match.Circle;
            DrawZone(match.CircleActive, match.CircleCentre, circle.Radius, circle.TargetRadius);
            for (var i = 0; i < _pads.Length; i++) DrawPad(i, match.GetPad(i));
            for (var i = 0; i < _chests.Length; i++)
            {
                var chest = match.GetChest(i);
                if (_chests[i].gameObject.activeSelf != chest.Closed) _chests[i].gameObject.SetActive(chest.Closed);
                if (chest.Closed) _chests[i].anchoredPosition = ToMap(chest.Position);
            }

            var shown = SpectatorController.Watching != null ? SpectatorController.Watching : PlayerAvatar.Local;
            DrawPlayer(shown != null, shown != null ? shown.transform.position : Vector3.zero, shown != null ? shown.transform.eulerAngles.y : 0f);
        }

        private void DrawZone(bool active, Vector3 centre, float radius, float targetRadius)
        {
            var scale = MapPixels / WorldSize;
            _zone.Set(active, ToMap(centre), radius * scale, targetRadius * scale);
        }

        private void DrawPad(int i, PowerUpPad pad)
        {
            if (_pads[i].gameObject.activeSelf != pad.Available) _pads[i].gameObject.SetActive(pad.Available);
            if (!pad.Available) return;
            _pads[i].anchoredPosition = ToMap(pad.Position);
            if (_padKinds[i] == pad.Kind) return;
            _padKinds[i] = pad.Kind;
            IconShape(pad.Kind, out var points, out var triangles);
            _padIcons[i].SetShape(points, triangles);
            _padIcons[i].color = PowerUps.Color(pad.Kind);
        }

        private void DrawPlayer(bool visible, Vector3 position, float yaw)
        {
            if (_player.gameObject.activeSelf != visible) _player.gameObject.SetActive(visible);
            if (!visible) return;
            var half = MapPixels * 0.5f - 10f;
            var at = ToMap(position);
            // In the pen, south of the fence: keep the arrow on the map's edge.
            _player.anchoredPosition = new Vector2(Mathf.Clamp(at.x, -half, half), Mathf.Clamp(at.y, -half, half));
            _player.localRotation = Quaternion.Euler(0f, 0f, -yaw);
        }

        /// <summary>
        /// Shows the map with made-up contents, photographing the scene on the spot: for an editor
        /// render without Play mode (the map scene has to be loaded). Pads are dealt one of each
        /// kind in the order given.
        /// </summary>
        public void Preview(Vector3 circleCentre, float radius, float targetRadius, Vector3[] pads, Vector3 player, float yaw)
        {
            _framesToShoot = -1;
            Photograph();
            _camera.Render();
            _camera.enabled = false;
            UnityEngine.Rendering.RenderPipelineManager.beginCameraRendering -= BeforeCamera;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= AfterCamera;
            _shot = true;
            _root.SetActive(true);
            DrawZone(true, circleCentre, radius, targetRadius);
            for (var i = 0; i < _pads.Length; i++)
                DrawPad(i, i < pads.Length
                    ? new PowerUpPad { Active = true, Kind = PowerUps.Kinds[i % PowerUps.Kinds.Length], Position = pads[i] }
                    : default);
            DrawPlayer(true, player, yaw);
        }

        // ---- Building it -------------------------------------------------------------------------

        private void Build(RectTransform hud)
        {
            _root = new GameObject("MapOverlay", typeof(RectTransform));
            var root = (RectTransform)_root.transform;
            root.SetParent(hud, false);
            Stretch(root);

            // The game behind goes a little darker, so the map is what you read.
            var dim = Box("Dim", root, new Color(0f, 0f, 0f, 0.38f));
            Stretch(dim.rectTransform);

            var width = MapPixels + Margin * 2f;
            var height = MapPixels + Margin * 2f + HeaderHeight + LegendHeight;
            var frame = Box("Frame", root, Panel).rectTransform;
            Place(frame, Vector2.zero, new Vector2(width, height));

            var title = Label("MAP", frame, 24f, TextAlignmentOptions.Left, new Vector2(300f, 34f));
            title.fontStyle = FontStyles.Bold;
            title.characterSpacing = 10f;
            title.rectTransform.anchoredPosition = new Vector2(-width * 0.5f + Margin + 152f, height * 0.5f - Margin - HeaderHeight * 0.5f + 6f);
            var hint = Label("RELEASE TAB TO CLOSE", frame, 13f, TextAlignmentOptions.Right, new Vector2(300f, 24f));
            hint.color = new Color(1f, 1f, 1f, 0.55f);
            hint.characterSpacing = 5f;
            hint.rectTransform.anchoredPosition = new Vector2(width * 0.5f - Margin - 152f, height * 0.5f - Margin - HeaderHeight * 0.5f + 6f);

            var area = new GameObject("Map", typeof(RectTransform), typeof(RectMask2D));
            _map = (RectTransform)area.transform;
            _map.SetParent(frame, false);
            Place(_map, new Vector2(0f, (LegendHeight - HeaderHeight) * 0.5f), new Vector2(MapPixels, MapPixels));

            var picture = new GameObject("Picture", typeof(RectTransform));
            picture.transform.SetParent(_map, false);
            Stretch((RectTransform)picture.transform);
            _picture = picture.AddComponent<RawImage>();
            _picture.raycastTarget = false;
            _picture.color = new Color(0.86f, 0.88f, 0.86f); // a touch darker, so the marks stand out
            // A fine grid, to judge distance by: one square is a tenth of the picture.
            for (var i = 1; i < 10; i++)
            {
                var v = Box("GridV", _map, new Color(1f, 1f, 1f, 0.07f)).rectTransform;
                Place(v, new Vector2((i / 10f - 0.5f) * MapPixels, 0f), new Vector2(1f, MapPixels));
                var h = Box("GridH", _map, new Color(1f, 1f, 1f, 0.07f)).rectTransform;
                Place(h, new Vector2(0f, (i / 10f - 0.5f) * MapPixels), new Vector2(MapPixels, 1f));
            }

            _zone = Shape<ZoneGraphic>("Zone", _map);
            Stretch(_zone.rectTransform);

            _labels = (RectTransform)new GameObject("Places", typeof(RectTransform)).transform;
            _labels.SetParent(_map, false);
            Place(_labels, Vector2.zero, new Vector2(MapPixels, MapPixels));

            Circle(out var round, out var roundTriangles, 28);
            for (var i = 0; i < _pads.Length; i++)
            {
                var pad = (RectTransform)new GameObject($"Pad_{i}", typeof(RectTransform)).transform;
                pad.SetParent(_map, false);
                Place(pad, Vector2.zero, new Vector2(40f, 40f));
                var rim = Shape<PolyGraphic>("Rim", pad);
                Stretch(rim.rectTransform);
                rim.SetShape(round, roundTriangles);
                rim.color = new Color(1f, 1f, 1f, 0.9f);
                var back = Shape<PolyGraphic>("Back", pad);
                Place(back.rectTransform, Vector2.zero, new Vector2(35f, 35f));
                back.SetShape(round, roundTriangles);
                back.color = Ink;
                _padIcons[i] = Shape<PolyGraphic>("Icon", pad);
                Place(_padIcons[i].rectTransform, Vector2.zero, new Vector2(25f, 25f));
                _pads[i] = pad;
                pad.gameObject.SetActive(false);
            }

            // Closed chests: a gold box with a dark edge and a dark band where the lid meets the body.
            var box = new[] { new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f), new Vector2(0.5f, 0.5f), new Vector2(-0.5f, 0.5f) };
            var boxTriangles = new[] { 0, 2, 1, 0, 3, 2 };
            for (var i = 0; i < _chests.Length; i++)
            {
                var chest = (RectTransform)new GameObject($"Chest_{i}", typeof(RectTransform)).transform;
                chest.SetParent(_map, false);
                Place(chest, Vector2.zero, new Vector2(22f, 17f));
                var rim = Shape<PolyGraphic>("Rim", chest);
                Stretch(rim.rectTransform);
                rim.SetShape(box, boxTriangles);
                rim.color = Ink;
                var body = Shape<PolyGraphic>("Body", chest);
                Place(body.rectTransform, Vector2.zero, new Vector2(17f, 12f));
                body.SetShape(box, boxTriangles);
                body.color = Yellow;
                var band = Shape<PolyGraphic>("Band", chest);
                Place(band.rectTransform, new Vector2(0f, 1.5f), new Vector2(17f, 2f));
                band.SetShape(box, boxTriangles);
                band.color = Ink;
                _chests[i] = chest;
                chest.gameObject.SetActive(false);
            }

            // You: a yellow arrow with a dark edge, pointing the way you face.
            _player = (RectTransform)new GameObject("Player", typeof(RectTransform)).transform;
            _player.SetParent(_map, false);
            Place(_player, Vector2.zero, new Vector2(30f, 30f));
            var arrow = new[] { new Vector2(0f, 0.5f), new Vector2(0.4f, -0.45f), new Vector2(0f, -0.22f), new Vector2(-0.4f, -0.45f) };
            var arrowTriangles = new[] { 0, 1, 2, 0, 2, 3 };
            var edge = Shape<PolyGraphic>("Edge", _player);
            Place(edge.rectTransform, new Vector2(0f, -1f), new Vector2(40f, 40f));
            edge.SetShape(arrow, arrowTriangles);
            edge.color = Ink;
            var fill = Shape<PolyGraphic>("Fill", _player);
            Stretch(fill.rectTransform);
            fill.SetShape(arrow, arrowTriangles);
            fill.color = Yellow;

            // A thin frame round the picture.
            foreach (var side in new[] { new Vector4(0f, 0.5f, 1f, 0f), new Vector4(0f, -0.5f, 1f, 0f), new Vector4(0.5f, 0f, 0f, 1f), new Vector4(-0.5f, 0f, 0f, 1f) })
            {
                var line = Box("Border", frame, new Color(1f, 1f, 1f, 0.5f)).rectTransform;
                Place(line, _map.anchoredPosition + new Vector2(side.x, side.y) * MapPixels, new Vector2(side.z * MapPixels + 2f, side.w * MapPixels + 2f));
            }

            // The legend: what each icon is, since nothing is written over the pads themselves.
            var y = -height * 0.5f + Margin + LegendHeight * 0.5f - 4f;
            var left = -MapPixels * 0.5f;
            for (var i = 0; i < PowerUps.Kinds.Length; i++)
            {
                var kind = PowerUps.Kinds[i];
                var slot = MapPixels * (i < LegendShare.Length ? LegendShare[i] : 1f / PowerUps.Kinds.Length);
                var x = left + 14f;
                left += slot;
                var icon = Shape<PolyGraphic>($"Legend_{kind}", frame);
                Place(icon.rectTransform, new Vector2(x, y), new Vector2(24f, 24f));
                IconShape(kind, out var points, out var triangles);
                icon.SetShape(points, triangles);
                icon.color = PowerUps.Color(kind);
                var name = Label(PowerUps.Name(kind), frame, 13f, TextAlignmentOptions.Left, new Vector2(slot - 36f, 22f));
                name.rectTransform.anchoredPosition = new Vector2(x + 18f + (slot - 36f) * 0.5f, y);
                name.characterSpacing = 3f;
            }
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        /// <summary>Centred on its parent's middle plus <paramref name="position"/>.</summary>
        private static void Place(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static Image Box(string boxName, Transform parent, Color color)
        {
            var go = new GameObject(boxName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static T Shape<T>(string shapeName, Transform parent) where T : Graphic
        {
            // A Graphic of our own does not bring its CanvasRenderer along the way Image does.
            var go = new GameObject(shapeName, typeof(RectTransform), typeof(CanvasRenderer));
            go.transform.SetParent(parent, false);
            var graphic = go.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        /// <summary>A line of text in the HUD's own font and shadow, copied from one of its labels.</summary>
        private TMP_Text Label(string text, Transform parent, float size, TextAlignmentOptions alignment, Vector2 box)
        {
            var label = Instantiate(_template, parent);
            label.name = "Text";
            label.transform.localScale = Vector3.one;
            Place(label.rectTransform, Vector2.zero, box);
            label.enableAutoSizing = false;
            label.fontSize = size;
            label.fontStyle = FontStyles.Normal;
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Overflow;
            label.color = Color.white;
            label.raycastTarget = false;
            label.text = text;
            return label;
        }

        // ---- Shapes ------------------------------------------------------------------------------

        private static void Circle(out Vector2[] points, out int[] triangles, int sides)
        {
            points = new Vector2[sides + 1];
            triangles = new int[sides * 3];
            points[0] = Vector2.zero;
            for (var i = 0; i < sides; i++)
            {
                var a = i / (float)sides * Mathf.PI * 2f;
                points[i + 1] = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 0.5f;
                triangles[i * 3] = 0;
                triangles[i * 3 + 1] = i + 1;
                triangles[i * 3 + 2] = (i + 1) % sides + 1;
            }
        }

        /// <summary>A power-up's icon as a flat shape in a unit square: the front of its code-built slab.</summary>
        private static void IconShape(PowerUpKind kind, out Vector2[] points, out int[] triangles)
        {
            var mesh = PowerUpIcons.GetFlat(kind);
            var vertices = mesh.vertices;
            var all = mesh.triangles;
            var bounds = mesh.bounds;
            var size = Mathf.Max(0.01f, Mathf.Max(bounds.size.x, bounds.size.y));
            points = new Vector2[vertices.Length];
            for (var i = 0; i < vertices.Length; i++)
                points[i] = new Vector2(vertices[i].x - bounds.center.x, vertices[i].y - bounds.center.y) / size;

            var front = new List<int>(all.Length / 3);
            for (var i = 0; i < all.Length; i += 3)
            {
                if (vertices[all[i]].z >= 0f || vertices[all[i + 1]].z >= 0f || vertices[all[i + 2]].z >= 0f) continue;
                front.Add(all[i]); front.Add(all[i + 1]); front.Add(all[i + 2]);
            }
            triangles = front.ToArray();
        }

        /// <summary>A flat shape: points in a unit square (-0.5 to 0.5) stretched over the rect, one colour.</summary>
        private sealed class PolyGraphic : MaskableGraphic
        {
            private Vector2[] _points = System.Array.Empty<Vector2>();
            private int[] _triangles = System.Array.Empty<int>();

            public void SetShape(Vector2[] points, int[] triangles)
            {
                _points = points ?? System.Array.Empty<Vector2>();
                _triangles = triangles ?? System.Array.Empty<int>();
                SetVerticesDirty();
            }

            protected override void OnPopulateMesh(VertexHelper vh)
            {
                vh.Clear();
                var rect = rectTransform.rect;
                Color32 tint = color;
                foreach (var p in _points)
                    vh.AddVert(new Vector3(rect.center.x + p.x * rect.width, rect.center.y + p.y * rect.height), tint, Vector2.zero);
                for (var i = 0; i + 2 < _triangles.Length; i += 3)
                    vh.AddTriangle(_triangles[i], _triangles[i + 1], _triangles[i + 2]);
            }
        }

        /// <summary>
        /// The circle on the map: everything beyond the wall darkened, the wall as a white line,
        /// and the radius it is closing to as a dashed ring. Clipped by the map's mask.
        /// </summary>
        private sealed class ZoneGraphic : MaskableGraphic
        {
            private const int Sides = 96;
            private static readonly Color32 Outside = new Color32(0x38, 0x08, 0x10, 0x8C);
            private static readonly Color32 Wall = new Color32(0xFF, 0xFF, 0xFF, 0xF0);
            private static readonly Color32 Next = new Color32(0xFF, 0xFF, 0xFF, 0x90);

            private bool _active;
            private Vector2 _centre;
            private float _radius, _target;

            public void Set(bool active, Vector2 centre, float radius, float target)
            {
                if (active == _active && (!active || (centre == _centre && Mathf.Approximately(radius, _radius) && Mathf.Approximately(target, _target)))) return;
                _active = active;
                _centre = centre;
                _radius = radius;
                _target = target;
                SetVerticesDirty();
            }

            protected override void OnPopulateMesh(VertexHelper vh)
            {
                vh.Clear();
                if (!_active) return;
                var middle = rectTransform.rect.center + _centre;
                Ring(vh, middle, _radius, _radius + 4000f, Outside, 1);
                Ring(vh, middle, Mathf.Max(0f, _radius - 1.5f), _radius + 1.5f, Wall, 1);
                if (_target < _radius - 3f && _target > 2f) Ring(vh, middle, _target - 1f, _target + 1f, Next, 2);
            }

            /// <param name="every">1 = a whole ring; 2 = every other stretch (dashes).</param>
            private static void Ring(VertexHelper vh, Vector2 middle, float inner, float outer, Color32 tint, int every)
            {
                for (var i = 0; i < Sides; i += every)
                {
                    var a = i / (float)Sides * Mathf.PI * 2f;
                    var b = (i + 1) / (float)Sides * Mathf.PI * 2f;
                    var da = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    var db = new Vector2(Mathf.Cos(b), Mathf.Sin(b));
                    var start = vh.currentVertCount;
                    vh.AddVert(middle + da * inner, tint, Vector2.zero);
                    vh.AddVert(middle + da * outer, tint, Vector2.zero);
                    vh.AddVert(middle + db * outer, tint, Vector2.zero);
                    vh.AddVert(middle + db * inner, tint, Vector2.zero);
                    vh.AddTriangle(start, start + 1, start + 2);
                    vh.AddTriangle(start, start + 2, start + 3);
                }
            }
        }
    }
}
