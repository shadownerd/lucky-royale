using UnityEngine;
using UnityEngine.Playables;

namespace Game.Trailer
{
    /// <summary>
    /// The circle in the staged gameplay, about this object's position, with the radius the curve
    /// gives for the timeline's time. No circle while the radius is zero.
    ///
    /// It starts from the red tube Game.Client.CircleView draws (which reads the match's state)
    /// and makes more of it for the film (Sahan, 2026-11-15): a bright line where the wall meets
    /// the ground, a stronger wall, and everything outside it under a red haze. The haze is a
    /// stack of faint flat sheets from the wall outward, at several heights, so it tints the
    /// ground, the cover and the people out there alike and has depth when the camera moves.
    /// The whole thing breathes slowly. The game itself is unchanged.
    /// </summary>
    public sealed class TrailerCircle : MonoBehaviour
    {
        private const int Segments = 128;
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        public PlayableDirector Director;
        [Tooltip("Radius in metres against seconds on the timeline.")]
        public AnimationCurve Radius = AnimationCurve.Constant(0f, 1f, 0f);

        [Header("Wall")]
        public float WallHeight = 8f;
        [Tooltip("Height of the bright band at the foot of the wall.")]
        public float LineHeight = 0.45f;
        public Color LineColor = new(1f, 0.42f, 0.45f, 0.95f);
        public Color WallColor = new(1f, 0.16f, 0.26f, 0.62f);

        [Header("Outside")]
        public Color HazeColor = new(0.9f, 0.04f, 0.1f, 1f);
        [Tooltip("How strongly each sheet of the haze tints what is under it; there are as many sheets as heights.")]
        [Range(0f, 0.4f)] public float HazePerSheet = 0.075f;
        public float[] HazeHeights = { 0.3f, 1.1f, 2.1f, 3.2f, 4.5f };
        [Tooltip("How far out the haze reaches, in circle radii.")]
        public float HazeReach = 8f;
        [Tooltip("Share by which the whole circle brightens and dims, and how often (cycles a second).")]
        [Range(0f, 0.5f)] public float Pulse = 0.12f;
        public float PulseRate = 0.45f;

        private GameObject _root;
        private MeshRenderer _wall, _haze;
        private MaterialPropertyBlock _block;

        private void Start() => Build();

        /// <summary>Makes the wall and the haze (once). Public so the editor can render a still of it.</summary>
        public void Build()
        {
            if (_root != null) return;
            var material = Resources.Load<Material>("CircleWall");
            _root = new GameObject("CircleVisual");
            _root.transform.SetParent(transform, false);
            _haze = Part("Haze", BuildHaze(), material, 0);
            _wall = Part("Wall", BuildWall(), material, 1);
            _block = new MaterialPropertyBlock();
        }

        /// <summary>Shows the circle at this radius, <paramref name="time"/> seconds into its breathing.</summary>
        public void Show(float radius, float time)
        {
            Build();
            var show = radius > 0.05f;
            if (_root.activeSelf != show) _root.SetActive(show);
            if (!show) return;
            _root.transform.localScale = new Vector3(radius, 1f, radius);
            var glow = 1f + Pulse * Mathf.Sin(time * PulseRate * Mathf.PI * 2f);
            _block.SetColor(ColorId, new Color(1f, 1f, 1f, Mathf.Clamp01(glow)));
            _haze.SetPropertyBlock(_block);
            _block.SetColor(ColorId, new Color(1f, 1f, 1f, Mathf.Clamp01(0.88f + (glow - 1f))));
            _wall.SetPropertyBlock(_block);
        }

        private void LateUpdate()
        {
            if (Director == null) return;
            Show(Radius.Evaluate((float)Director.time), Time.time);
        }

        private MeshRenderer Part(string name, Mesh mesh, Material material, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.sortingOrder = order;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return renderer;
        }

        /// <summary>An open tube of radius 1: a bright band at its foot, then the wall fading out toward the top.</summary>
        private Mesh BuildWall()
        {
            var heights = new[] { 0.02f, LineHeight, LineHeight + 0.05f, WallHeight };
            var colors = new[] { LineColor, LineColor, WallColor, new Color(WallColor.r, WallColor.g, WallColor.b, 0f) };
            var rows = heights.Length;
            var vertices = new Vector3[(Segments + 1) * rows];
            var tints = new Color[vertices.Length];
            var triangles = new int[Segments * (rows - 1) * 6];
            for (var i = 0; i <= Segments; i++)
            {
                var a = i / (float)Segments * Mathf.PI * 2f;
                for (var r = 0; r < rows; r++)
                {
                    vertices[i * rows + r] = new Vector3(Mathf.Cos(a), heights[r], Mathf.Sin(a));
                    tints[i * rows + r] = colors[r];
                }
            }
            var t = 0;
            for (var i = 0; i < Segments; i++)
            for (var r = 0; r < rows - 1; r++)
            {
                var v = i * rows + r;
                triangles[t++] = v; triangles[t++] = v + 1; triangles[t++] = v + rows;
                triangles[t++] = v + 1; triangles[t++] = v + rows + 1; triangles[t++] = v + rows;
            }
            var mesh = new Mesh { name = "TrailerCircleWall" };
            mesh.vertices = vertices;
            mesh.colors = tints;
            mesh.triangles = triangles;
            // Scaled up to the circle's radius: never to be culled as a 1 m object.
            mesh.bounds = new Bounds(new Vector3(0f, WallHeight * 0.5f, 0f), new Vector3(2f, WallHeight, 2f));
            return mesh;
        }

        /// <summary>Flat rings from radius 1 outward, one at each height; a little fainter right at the wall.</summary>
        private Mesh BuildHaze()
        {
            var radii = new[] { 1f, 1.25f, Mathf.Max(1.5f, HazeReach) };
            var strength = new[] { 0.55f, 1f, 1f };
            var rings = radii.Length;
            var sheets = HazeHeights.Length;
            var perSheet = (Segments + 1) * rings;
            var vertices = new Vector3[perSheet * sheets];
            var tints = new Color[vertices.Length];
            var triangles = new int[Segments * (rings - 1) * 6 * sheets];
            var t = 0;
            for (var s = 0; s < sheets; s++)
            {
                var first = s * perSheet;
                for (var i = 0; i <= Segments; i++)
                {
                    var a = i / (float)Segments * Mathf.PI * 2f;
                    for (var r = 0; r < rings; r++)
                    {
                        vertices[first + i * rings + r] = new Vector3(Mathf.Cos(a) * radii[r], HazeHeights[s], Mathf.Sin(a) * radii[r]);
                        tints[first + i * rings + r] = new Color(HazeColor.r, HazeColor.g, HazeColor.b, HazePerSheet * strength[r]);
                    }
                }
                for (var i = 0; i < Segments; i++)
                for (var r = 0; r < rings - 1; r++)
                {
                    var v = first + i * rings + r;
                    triangles[t++] = v; triangles[t++] = v + rings; triangles[t++] = v + 1;
                    triangles[t++] = v + 1; triangles[t++] = v + rings; triangles[t++] = v + rings + 1;
                }
            }
            var mesh = new Mesh { name = "TrailerCircleHaze" };
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = vertices;
            mesh.colors = tints;
            mesh.triangles = triangles;
            var reach = radii[rings - 1] * 2f;
            mesh.bounds = new Bounds(new Vector3(0f, 3f, 0f), new Vector3(reach, 8f, reach));
            return mesh;
        }
    }
}
