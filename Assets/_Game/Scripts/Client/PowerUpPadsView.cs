using System.Collections.Generic;
using Game.Shared;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Draws the power-up pads and who holds a power-up, from replicated state only
    /// (<see cref="MatchState.GetPad"/>, <see cref="PlayerAvatar.PowerUp"/>).
    ///
    /// A pad is a flat plate lying on the ground, in the look of the rest of the map: a low
    /// sixteen-sided slab of dark stone, lit like everything else, with a ring and a stud in the
    /// power-up's colour. Grass may poke over its edge. (Earlier tries, turned down by Sahan on
    /// 2026-11-12: glowing rings, dashes and a cone of light, which hid the pad; an unlit drum
    /// standing above the grass, which did not match the art style.) Above it floats a hologram
    /// of its power-up: a 3D icon from <see cref="PowerUpIcons"/> that stands upright, turns and
    /// bobs (it does not face the camera: Sahan found that odd). No name is written over it: the
    /// icons are meant to say it themselves. A taken pad keeps only its plate, its ring greyed, until the next roll.
    ///
    /// Picking one up: a ring of light bursts outward from the pad. While a player holds a
    /// power-up, a small copy of its hologram turns over their head (it pops in), and a shielded
    /// player stands inside a faint bubble that dims as the shield is shot away. (The first
    /// version, a coloured tube round the feet, Sahan did not like: 2026-11-12.)
    ///
    /// The plate uses Resources/PowerUpPad (URP Lit, no gloss), tinted per part with a property
    /// block; the icons and the bubble use Resources/Hologram (shader Game/Hologram); the burst is
    /// a mesh coloured by vertex with Resources/CircleWall.
    /// Created at runtime by <see cref="ClientBootstrap"/>.
    /// </summary>
    public sealed class PowerUpPadsView : MonoBehaviour
    {
        private const string FlatMaterialName = "CircleWall";
        private const string HologramMaterialName = "Hologram";
        private const string PadMaterialName = "PowerUpPad";
        private const int Segments = 64;
        private const float IconHeight = 1.75f;
        private const float IconSize = 1.6f;
        /// <summary>Degrees a second the icon turns.</summary>
        private const float IconTurn = 80f;
        /// <summary>Thickness of the plate. The grass is up to 0.22 m, so some of it shows over the edge.</summary>
        private const float PlateHeight = 0.13f;
        private const int PlateSides = 16;
        private static readonly Color PlateColor = new(0.20f, 0.22f, 0.26f);
        private static readonly Color TakenRingColor = new(0.42f, 0.44f, 0.47f);
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static Mesh s_SlabMesh, s_MarkMesh;
        /// <summary>How much brighter than its plain colour the hologram is drawn (HDR, so bloom picks it up).</summary>
        private const float HologramGlow = 1.3f;
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        // ---- On whoever holds a power-up ----
        /// <summary>Over the nameplate (2.7 m).</summary>
        private const float HolderIconHeight = 3.55f;
        private const float HolderIconSize = 0.8f;
        private const float HolderPopSeconds = 0.35f;
        /// <summary>Width, height and depth of the shield's bubble in metres.</summary>
        private static readonly Vector3 BubbleSize = new(1.7f, 2.3f, 1.7f);
        private const float BubbleCentre = 1.02f;
        // ---- The burst when a pad is taken ----
        private const float BurstSeconds = 0.55f;
        /// <summary>How many pad radii the ring has grown to when it fades out.</summary>
        private const float BurstReach = 3.2f;

        /// <summary>A mesh whose vertices each carry how opaque they are; painting gives them all one colour.</summary>
        private sealed class Painted
        {
            public Mesh Mesh;
            public float[] Alpha;
            /// <summary>How bright each vertex is, as a share of the painted colour.</summary>
            public float[] Shade;

            public void Paint(Color color, float strength = 1f)
            {
                var colors = new Color[Alpha.Length];
                for (var i = 0; i < colors.Length; i++)
                    colors[i] = new Color(color.r * Shade[i], color.g * Shade[i], color.b * Shade[i], Alpha[i] * strength);
                Mesh.colors = colors;
            }
        }

        /// <summary>One pad's objects. Also built on its own by <see cref="BuildSample"/> for editor previews.</summary>
        private sealed class PadVisual
        {
            public readonly GameObject Root;
            private readonly Transform _plate, _icon;
            private readonly MeshRenderer _mark;
            private readonly MaterialPropertyBlock _markBlock = new();
            private readonly MeshFilter _iconFilter;
            private readonly MeshRenderer _iconRenderer;
            private readonly MaterialPropertyBlock _block = new();
            private readonly Transform _burst;
            private readonly Painted _burstMesh;
            private float _burstAt = -10f;
            private float _radius = 1.3f;
            private PowerUpKind _kind = PowerUpKind.None;
            private bool _taken, _shown;

            public PadVisual(string name, Transform parent, Material pad, Material hologram, Material flat)
            {
                Root = new GameObject(name);
                Root.transform.SetParent(parent, false);

                // The slab and the coloured mark on it, both lit and shadowed like the map's props.
                if (s_SlabMesh == null) s_SlabMesh = BuildSlab();
                if (s_MarkMesh == null) s_MarkMesh = BuildMark();
                _plate = new GameObject("Plate").transform;
                _plate.SetParent(Root.transform, false);
                var slab = Part("Slab", _plate, s_SlabMesh, pad).GetComponent<MeshRenderer>();
                slab.receiveShadows = true;
                var slabBlock = new MaterialPropertyBlock();
                slabBlock.SetColor(BaseColorId, PlateColor);
                slabBlock.SetColor(ColorId, PlateColor);
                slab.SetPropertyBlock(slabBlock);
                _mark = Part("Mark", _plate, s_MarkMesh, pad).GetComponent<MeshRenderer>();
                _mark.receiveShadows = true;

                var icon = Part("Icon", Root.transform, null, hologram);
                _icon = icon.transform;
                _icon.localScale = Vector3.one * IconSize;
                _iconFilter = icon.GetComponent<MeshFilter>();
                _iconRenderer = icon.GetComponent<MeshRenderer>();

                _burstMesh = BuildBurst();
                _burst = Part("Burst", Root.transform, _burstMesh.Mesh, flat).transform;
                _burst.localPosition = new Vector3(0f, 0.3f, 0f);
                _burst.gameObject.SetActive(false);
            }

            public void Show(PowerUpKind kind, bool taken, float radius)
            {
                _plate.localScale = new Vector3(radius, 1f, radius);
                _radius = radius;
                if (_shown && kind == _kind && taken == _taken) return;
                // Somebody has just collected it (and not: a new roll dealt it afresh).
                if (_shown && taken && !_taken && kind == _kind) _burstAt = Time.time;
                _shown = true;
                _kind = kind;
                _taken = taken;

                var color = PowerUps.Color(kind);
                // A little deeper than the hologram's colour: it is paint on stone, not light.
                var paint = taken ? TakenRingColor : new Color(color.r * 0.85f, color.g * 0.85f, color.b * 0.85f);
                _markBlock.SetColor(BaseColorId, paint);
                _markBlock.SetColor(ColorId, paint);
                _mark.SetPropertyBlock(_markBlock);

                var free = !taken;
                if (_icon.gameObject.activeSelf != free) _icon.gameObject.SetActive(free);
                if (!free) return;

                _iconFilter.sharedMesh = PowerUpIcons.Get(kind);
                _block.SetColor(ColorId, new Color(color.r * HologramGlow, color.g * HologramGlow, color.b * HologramGlow, 1f));
                _iconRenderer.SetPropertyBlock(_block);
            }

            /// <param name="phase">Sets pads out of step with each other.</param>
            public void Animate(float time, float phase, Camera camera)
            {
                // The burst: a ring that races outward and fades.
                var burst = (time - _burstAt) / BurstSeconds;
                var bursting = burst >= 0f && burst < 1f;
                if (_burst.gameObject.activeSelf != bursting) _burst.gameObject.SetActive(bursting);
                if (bursting)
                {
                    var eased = 1f - (1f - burst) * (1f - burst);
                    var reach = _radius * Mathf.Lerp(0.6f, BurstReach, eased);
                    _burst.localScale = new Vector3(reach, 1f, reach);
                    _burstMesh.Paint(PowerUps.Color(_kind), (1f - burst) * (1f - burst));
                }

                if (_taken) return;
                _icon.localPosition = new Vector3(0f, IconHeight + 0.12f * Mathf.Sin(time * 2.1f + phase), 0f);
                _icon.localRotation = Quaternion.Euler(0f, time * IconTurn + phase * 57f, 0f);
            }
        }

        /// <summary>What is shown on one player while they hold a power-up.</summary>
        private sealed class Holder
        {
            public GameObject Root, Bubble;
            public Transform Icon;
            public MeshFilter IconFilter;
            public MeshRenderer IconRenderer, BubbleRenderer;
            public readonly MaterialPropertyBlock IconBlock = new(), BubbleBlock = new();
            public PowerUpKind Kind = PowerUpKind.None;
            public float Since;
            public Vector3 BubbleScale = Vector3.one;
        }

        private Material _flat, _hologram, _pad, _bubble;
        private readonly PadVisual[] _pads = new PadVisual[PowerUps.MaxPads];
        private readonly Dictionary<PlayerAvatar, Holder> _holders = new();
        private readonly List<PlayerAvatar> _gone = new();
        private Camera _camera;

        private void Start()
        {
            if (!LoadMaterials(out _flat, out _hologram, out _pad))
            {
                enabled = false;
                return;
            }
            for (var i = 0; i < _pads.Length; i++)
            {
                _pads[i] = new PadVisual($"PowerUpPad_{i}", transform, _pad, _hologram, _flat);
                _pads[i].Root.SetActive(false);
            }
            _bubble = BubbleMaterial(_hologram);
        }

        /// <summary>
        /// The hologram for the shield's bubble: barely any fill, so the player inside stays
        /// clear, and no depth pre-pass, so it does not hide the nameplate or anything else
        /// see-through behind it (a sphere has no inner faces to tangle anyway).
        /// </summary>
        private static Material BubbleMaterial(Material hologram)
        {
            var material = new Material(hologram) { name = "HologramBubble" };
            material.SetShaderPassEnabled("SRPDefaultUnlit", false);
            material.SetFloat("_Fill", 0.05f);
            material.SetFloat("_Rim", 1.0f);
            material.SetFloat("_RimPower", 2.6f);
            return material;
        }

        private static bool LoadMaterials(out Material flat, out Material hologram, out Material pad)
        {
            flat = Resources.Load<Material>(FlatMaterialName);
            hologram = Resources.Load<Material>(HologramMaterialName);
            pad = Resources.Load<Material>(PadMaterialName);
            if (flat == null)
            {
                Debug.LogWarning($"[Client] Resources/{FlatMaterialName} missing; the power-up pads will not be drawn.");
                return false;
            }
            if (hologram == null)
            {
                // Still playable: the icons are drawn flat-coloured instead of as holograms.
                Debug.LogWarning($"[Client] Resources/{HologramMaterialName} missing; run Game.Editor.MainSceneSetup.EnsureHologramMaterial().");
                hologram = flat;
            }
            if (pad == null)
            {
                Debug.LogWarning($"[Client] Resources/{PadMaterialName} missing; run Game.Editor.MainSceneSetup.EnsurePadMaterial().");
                pad = flat;
            }
            return true;
        }

        /// <summary>
        /// One pad as it looks in a match, standing at the origin of <paramref name="parent"/> and
        /// not animated: for rendering previews from the editor without Play mode.
        /// </summary>
        public static GameObject BuildSample(Transform parent, Vector3 localPosition, Camera camera, int kind, bool taken, float radius = 1.3f, float time = 0f)
        {
            if (!LoadMaterials(out var flat, out var hologram, out var padMaterial)) return null;
            var pad = new PadVisual($"PowerUpPadSample_{kind}", parent, padMaterial, hologram, flat);
            pad.Root.transform.localPosition = localPosition;
            pad.Show((PowerUpKind)kind, taken, radius);
            pad.Animate(time, kind, camera);
            return pad.Root;
        }

        /// <summary>
        /// What a player holding <paramref name="kind"/> carries, built under <paramref name="parent"/>
        /// as it looks once it has popped in: for editor previews. The caller destroys the returned
        /// object (its bubble material goes with it only in Play mode; in a preview, destroy
        /// the root and ignore the leak of one small material).
        /// </summary>
        public static GameObject BuildHolderSample(Transform parent, Vector3 localPosition, int kind, float shieldLeft = 1f, float time = 0f)
        {
            if (!LoadMaterials(out _, out var hologram, out _)) return null;
            var holder = CreateHolder(parent, hologram, BubbleMaterial(hologram));
            holder.Root.transform.localPosition = localPosition;
            ShowHolder(holder, (PowerUpKind)kind, shieldLeft, time + 10f, time);
            holder.Since = -10f;
            ShowHolder(holder, (PowerUpKind)kind, shieldLeft, time + 10f, time);
            return holder.Root;
        }

        private void OnDestroy()
        {
            foreach (var holder in _holders.Values)
                if (holder.Root != null) Destroy(holder.Root);
            _holders.Clear();
            if (_bubble != null) Destroy(_bubble);
        }

        private void LateUpdate()
        {
            var state = MatchState.Instance;
            if (_camera == null) _camera = Camera.main;
            var radius = state != null && state.Config != null ? state.Config.PadRadius : 1.3f;

            for (var i = 0; i < _pads.Length; i++)
            {
                var view = _pads[i];
                var pad = state != null ? state.GetPad(i) : default;
                if (view.Root.activeSelf != pad.Active) view.Root.SetActive(pad.Active);
                if (!pad.Active) continue;

                view.Root.transform.position = pad.Position;
                view.Show(pad.Kind, pad.Taken, radius);
                view.Animate(Time.time, i * 1.7f, _camera);
            }

            DrawHolders();
        }

        // ---- Holders -------------------------------------------------------------------------------

        private void DrawHolders()
        {
            var config = MatchState.Instance != null ? MatchState.Instance.Config : null;
            var fullShield = config != null ? Mathf.Max(1, config.ShieldPoints) : 50;

            foreach (var avatar in PlayerAvatar.All)
            {
                if (avatar == null) continue;
                var kind = avatar.IsSpawned && avatar.IsAlive.Value ? avatar.Power : PowerUpKind.None;
                _holders.TryGetValue(avatar, out var holder);
                if (kind == PowerUpKind.None && holder == null) continue;

                if (holder == null)
                {
                    // On the avatar's root, not its visual root, so it does not tip over with the body.
                    holder = CreateHolder(avatar.transform, _hologram, _bubble);
                    _holders[avatar] = holder;
                }
                ShowHolder(holder, kind, avatar.Shield.Value / (float)fullShield, Time.time, Time.time);
            }

            // Avatars that left took their effect with them (it was their child).
            _gone.Clear();
            foreach (var pair in _holders)
                if (pair.Key == null) _gone.Add(pair.Key);
            foreach (var avatar in _gone) _holders.Remove(avatar);
        }

        private static Holder CreateHolder(Transform parent, Material hologram, Material bubble)
        {
            var holder = new Holder { Root = new GameObject("PowerUpHeld") };
            holder.Root.transform.SetParent(parent, false);

            var icon = Part("Icon", holder.Root.transform, null, hologram);
            holder.Icon = icon.transform;
            holder.IconFilter = icon.GetComponent<MeshFilter>();
            holder.IconRenderer = icon.GetComponent<MeshRenderer>();

            var sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            // Sized from the mesh itself rather than trusting the built-in sphere to be 1 m across.
            var across = sphere != null ? Mathf.Max(0.01f, sphere.bounds.size.x) : 1f;
            holder.BubbleScale = BubbleSize / across;
            holder.Bubble = Part("Bubble", holder.Root.transform, sphere, bubble);
            holder.Bubble.transform.localPosition = new Vector3(0f, BubbleCentre, 0f);
            holder.BubbleRenderer = holder.Bubble.GetComponent<MeshRenderer>();
            holder.Root.SetActive(false);
            return holder;
        }

        /// <param name="shieldLeft">0–1: what is left of a shield.</param>
        /// <param name="now">The clock the pop-in is timed on.</param>
        /// <param name="time">The clock the turning and bobbing run on.</param>
        private static void ShowHolder(Holder holder, PowerUpKind kind, float shieldLeft, float now, float time)
        {
            var held = kind != PowerUpKind.None;
            if (holder.Root.activeSelf != held) holder.Root.SetActive(held);
            if (holder.Kind != kind)
            {
                holder.Kind = kind;
                holder.Since = now;
                if (held)
                {
                    var c = PowerUps.Color(kind);
                    holder.IconFilter.sharedMesh = PowerUpIcons.Get(kind);
                    holder.IconBlock.SetColor(ColorId, new Color(c.r * HologramGlow, c.g * HologramGlow, c.b * HologramGlow, 1f));
                    holder.IconRenderer.SetPropertyBlock(holder.IconBlock);
                }
                var shielded = kind == PowerUpKind.Shield;
                if (holder.Bubble.activeSelf != shielded) holder.Bubble.SetActive(shielded);
            }
            if (!held) return;

            // Pops in a little too big, then settles.
            var t = Mathf.Clamp01((now - holder.Since) / HolderPopSeconds);
            var pop = 1f + 2.4f * (t - 1f) * (t - 1f) * (t - 1f) + 1.4f * (t - 1f) * (t - 1f);
            holder.Icon.localScale = Vector3.one * (HolderIconSize * Mathf.Max(0f, pop));
            holder.Icon.localPosition = new Vector3(0f, HolderIconHeight + 0.06f * Mathf.Sin(time * 2.4f), 0f);
            holder.Icon.localRotation = Quaternion.Euler(0f, time * 110f, 0f);

            if (kind != PowerUpKind.Shield) return;
            // Bright when whole, faint when nearly gone; it breathes slightly.
            var colour = PowerUps.Color(kind);
            var strength = Mathf.Lerp(0.3f, 1f, Mathf.Clamp01(shieldLeft));
            holder.BubbleBlock.SetColor(ColorId, new Color(colour.r * HologramGlow, colour.g * HologramGlow, colour.b * HologramGlow, strength));
            holder.BubbleRenderer.SetPropertyBlock(holder.BubbleBlock);
            holder.Bubble.transform.localScale = holder.BubbleScale * (1f + 0.02f * Mathf.Sin(time * 3f));
        }

        // ---- Meshes --------------------------------------------------------------------------------

        private static GameObject Part(string partName, Transform parent, Mesh mesh, Material material)
        {
            var go = new GameObject(partName);
            go.transform.SetParent(parent, false);
            // Pads move and holograms come and go: not for the map's one photograph of the arena.
            go.layer = MapOverlay.HiddenLayer;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go;
        }

        private sealed class Builder
        {
            public readonly List<Vector3> Vertices = new();
            public readonly List<float> Alpha = new();
            public readonly List<float> Shades = new();
            /// <summary>Brightness given to the vertices added from here on.</summary>
            public float Shade = 1f;
            /// <summary>Height at which the flat bands added from here on lie.</summary>
            public float Height;
            public readonly List<int> Triangles = new();

            /// <summary>A flat band between two radii over a stretch of the circle (degrees), facing up.</summary>
            public void Band(float inner, float outer, float alphaInner, float alphaOuter, float fromDegrees = 0f, float toDegrees = 360f, int steps = Segments)
            {
                var start = Vertices.Count;
                for (var i = 0; i <= steps; i++)
                {
                    var a = Mathf.Lerp(fromDegrees, toDegrees, i / (float)steps) * Mathf.Deg2Rad;
                    var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    Vertices.Add(dir * inner + Vector3.up * Height); Alpha.Add(alphaInner); Shades.Add(Shade);
                    Vertices.Add(dir * outer + Vector3.up * Height); Alpha.Add(alphaOuter); Shades.Add(Shade);
                }
                for (var i = 0; i < steps; i++)
                {
                    var v = start + i * 2;
                    Triangles.Add(v); Triangles.Add(v + 2); Triangles.Add(v + 1);
                    Triangles.Add(v + 1); Triangles.Add(v + 2); Triangles.Add(v + 3);
                }
            }

            public Painted Finish(string meshName)
            {
                var mesh = new Mesh { name = meshName };
                mesh.MarkDynamic();
                mesh.SetVertices(Vertices);
                mesh.SetTriangles(Triangles, 0);
                mesh.colors = new Color[Vertices.Count];
                mesh.RecalculateBounds();
                return new Painted { Mesh = mesh, Alpha = Alpha.ToArray(), Shade = Shades.ToArray() };
            }
        }

        // ---- The plate (lit, flat-shaded, few sides: the map's low-poly look) ---------------------

        private static Vector3 Rim(int side, float radius, float y)
        {
            var a = side / (float)PlateSides * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(a) * radius, y, Mathf.Sin(a) * radius);
        }

        /// <summary>A flat ring (or disc, inner 0) facing up at height y, added to the lists.</summary>
        private static void LitRing(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, float inner, float outer, float y)
        {
            var start = vertices.Count;
            for (var i = 0; i <= PlateSides; i++)
            {
                vertices.Add(Rim(i, inner, y)); normals.Add(Vector3.up);
                vertices.Add(Rim(i, outer, y)); normals.Add(Vector3.up);
            }
            for (var i = 0; i < PlateSides; i++)
            {
                var v = start + i * 2;
                triangles.Add(v); triangles.Add(v + 2); triangles.Add(v + 1);
                triangles.Add(v + 1); triangles.Add(v + 2); triangles.Add(v + 3);
            }
        }

        /// <summary>A sloping side between two rings, each facet with its own normal (flat shading).</summary>
        private static void LitSide(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, float bottomRadius, float bottomY, float topRadius, float topY)
        {
            for (var i = 0; i < PlateSides; i++)
            {
                var a = Rim(i, bottomRadius, bottomY);
                var b = Rim(i + 1, bottomRadius, bottomY);
                var c = Rim(i + 1, topRadius, topY);
                var d = Rim(i, topRadius, topY);
                var normal = Vector3.Cross(d - a, b - a).normalized;
                var start = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                for (var k = 0; k < 4; k++) normals.Add(normal);
                triangles.Add(start); triangles.Add(start + 3); triangles.Add(start + 2);
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1);
            }
        }

        private static Mesh LitMesh(string meshName, List<Vector3> vertices, List<Vector3> normals, List<int> triangles)
        {
            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>The stone slab, radius 1: a chamfered sixteen-sided plate lying on the ground.</summary>
        private static Mesh BuildSlab()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            LitSide(v, n, t, 1f, 0f, 0.93f, PlateHeight);
            LitRing(v, n, t, 0f, 0.93f, PlateHeight);
            return LitMesh("PowerUpPadSlab", v, n, t);
        }

        /// <summary>What is painted in the power-up's colour: a raised ring and a stud in the middle.</summary>
        private static Mesh BuildMark()
        {
            var v = new List<Vector3>(); var n = new List<Vector3>(); var t = new List<int>();
            var top = PlateHeight + 0.025f;
            LitSide(v, n, t, 0.86f, PlateHeight, 0.83f, top);
            LitRing(v, n, t, 0.66f, 0.83f, top);
            LitSide(v, n, t, 0.66f, top, 0.63f, PlateHeight);
            LitSide(v, n, t, 0.26f, PlateHeight, 0.22f, top);
            LitRing(v, n, t, 0f, 0.22f, top);
            return LitMesh("PowerUpPadMark", v, n, t);
        }

        /// <summary>The ring that bursts out of a pad when it is taken: radius 1, soft on both edges.</summary>
        private static Painted BuildBurst()
        {
            var b = new Builder();
            b.Band(0.72f, 0.92f, 0f, 0.9f);
            b.Band(0.92f, 1f, 0.9f, 0f);
            return b.Finish("PowerUpBurst");
        }
    }
}
