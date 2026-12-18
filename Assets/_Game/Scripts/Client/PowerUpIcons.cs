using System.Collections.Generic;
using Game.Shared;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// The 3D icons that float over the power-up pads. The real ones are models
    /// (<see cref="PowerUpIconSet"/>: a curved shield, rounds under an infinity sign, a pair of boots,
    /// a round with a plus, a plus). What is built in code below is only the stand-in for a
    /// project where that asset is missing: each is one or more flat
    /// outlines (about a metre tall, drawn in the XY plane) pushed out into a slab. A plus for
    /// the heal, a shield, bullets under an infinity sign for unlimited ammo, a pair of boots
    /// for speed and a bullet with a plus beside it for damage (Sahan's choices, 2026-11-12; no
    /// name is written over a pad, so each has to say what it is).
    /// Drawn with the hologram material by <see cref="PowerUpPadsView"/>.
    /// </summary>
    public static class PowerUpIcons
    {
        private const float Depth = 0.24f;
        private static readonly Dictionary<PowerUpKind, Mesh> s_Meshes = new();
        private static readonly Dictionary<PowerUpKind, Mesh> s_Flat = new();
        private static PowerUpIconSet s_Set;
        private static bool s_SetLooked;

        // Play mode without a domain reload keeps statics: start each session clean.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            s_Meshes.Clear();
            s_Flat.Clear();
            s_Set = null;
            s_SetLooked = false;
        }

        public static Mesh Get(PowerUpKind kind)
        {
            if (s_Meshes.TryGetValue(kind, out var mesh) && mesh != null) return mesh;
            if (s_Set == null && !s_SetLooked)
            {
                s_SetLooked = true;
                s_Set = Resources.Load<PowerUpIconSet>(PowerUpIconSet.ResourceName);
                if (s_Set == null) Debug.LogWarning($"[Client] Resources/{PowerUpIconSet.ResourceName} missing; run Game.Editor.MainSceneSetup.EnsurePowerUpIcons(). Using the flat stand-in icons.");
            }
            var model = s_Set != null ? s_Set.Get(kind) : null;
            if (model != null)
            {
                s_Meshes[kind] = model;
                return model;
            }
            mesh = GetFlat(kind);
            s_Meshes[kind] = mesh;
            return mesh;
        }

        /// <summary>
        /// The code-built slab for a kind, whether or not the models are there: its front face
        /// (z below 0) is the icon as a flat drawing, which is what the map uses (<see cref="MapOverlay"/>;
        /// the imported models cannot be read at run time).
        /// </summary>
        public static Mesh GetFlat(PowerUpKind kind)
        {
            if (s_Flat.TryGetValue(kind, out var mesh) && mesh != null) return mesh;
            var strokes = new List<Stroke>();
            mesh = Extrude(Outlines(kind, strokes), strokes, Depth);
            mesh.name = $"PowerUpIcon_{kind}";
            s_Flat[kind] = mesh;
            return mesh;
        }

        // ---- The outlines ----------------------------------------------------------------------

        /// <summary>A closed line of some width, for shapes with a hole in them (the loops of the infinity sign).</summary>
        private struct Stroke
        {
            public Vector2[] Path;
            public float Width;
        }

        private static List<Vector2[]> Outlines(PowerUpKind kind, List<Stroke> strokes)
        {
            var shapes = new List<Vector2[]>();
            switch (kind)
            {
                case PowerUpKind.Heal:
                    shapes.Add(Plus(0f, 0f, 0.52f, 0.18f));
                    break;
                case PowerUpKind.Shield:
                    shapes.Add(new[]
                    {
                        new Vector2(-0.46f, 0.50f), new Vector2(-0.22f, 0.44f), new Vector2(0f, 0.56f), new Vector2(0.22f, 0.44f),
                        new Vector2(0.46f, 0.50f), new Vector2(0.46f, 0.02f), new Vector2(0.34f, -0.28f), new Vector2(0f, -0.58f),
                        new Vector2(-0.34f, -0.28f), new Vector2(-0.46f, 0.02f),
                    });
                    break;
                case PowerUpKind.UnlimitedAmmo:
                {
                    // Three rounds standing side by side, the middle one taller, under an infinity sign.
                    shapes.Add(Bullet(-0.3f, -0.26f, 0.66f));
                    shapes.Add(Bullet(0f, -0.22f, 0.76f));
                    shapes.Add(Bullet(0.3f, -0.26f, 0.66f));
                    // The sign is a lemniscate: one line that crosses itself in the middle.
                    const int steps = 48;
                    const float reach = 0.56f;
                    var path = new Vector2[steps];
                    for (var i = 0; i < steps; i++)
                    {
                        var t = i / (float)steps * Mathf.PI * 2f;
                        var d = 1f + Mathf.Sin(t) * Mathf.Sin(t);
                        path[i] = new Vector2(reach * Mathf.Cos(t) / d, 0.46f + reach * 1.25f * Mathf.Sin(t) * Mathf.Cos(t) / d);
                    }
                    strokes.Add(new Stroke { Path = path, Width = 0.1f });
                    break;
                }
                case PowerUpKind.Speed:
                    // A pair of boots mid-stride: the far one behind and lower, the near one ahead and lifted.
                    shapes.Add(Boot(-0.27f, -0.12f, 0.62f));
                    shapes.Add(Boot(0.25f, 0.12f, 0.62f));
                    break;
                case PowerUpKind.Damage:
                    // One big round, and "more" beside it.
                    shapes.Add(Bullet(-0.2f, 0f, 1.15f));
                    shapes.Add(Plus(0.3f, 0.26f, 0.2f, 0.07f));
                    break;
                default:
                    shapes.Add(new[] { new Vector2(-0.3f, -0.3f), new Vector2(0.3f, -0.3f), new Vector2(0.3f, 0.3f), new Vector2(-0.3f, 0.3f) });
                    break;
            }
            return shapes;
        }

        /// <summary>A plus sign: <paramref name="size"/> is half its span, <paramref name="arm"/> half an arm's width.</summary>
        private static Vector2[] Plus(float x, float y, float size, float arm)
        {
            float a = arm, b = size;
            var outline = new[]
            {
                new Vector2(-a, b), new Vector2(a, b), new Vector2(a, a), new Vector2(b, a),
                new Vector2(b, -a), new Vector2(a, -a), new Vector2(a, -b), new Vector2(-a, -b),
                new Vector2(-a, -a), new Vector2(-b, -a), new Vector2(-b, a), new Vector2(-a, a),
            };
            for (var i = 0; i < outline.Length; i++) outline[i] += new Vector2(x, y);
            return outline;
        }

        /// <summary>A boot seen from the side, toe to the right: shaft, instep, toe cap, flat sole, heel.</summary>
        private static Vector2[] Boot(float x, float y, float scale)
        {
            var outline = new[]
            {
                new Vector2(-0.30f, 0.56f), new Vector2(0.06f, 0.56f), new Vector2(0.08f, 0.06f), new Vector2(0.28f, -0.04f),
                new Vector2(0.48f, -0.16f), new Vector2(0.56f, -0.32f), new Vector2(0.56f, -0.50f), new Vector2(0.02f, -0.50f),
                new Vector2(-0.02f, -0.40f), new Vector2(-0.14f, -0.40f), new Vector2(-0.16f, -0.50f), new Vector2(-0.34f, -0.50f),
                new Vector2(-0.36f, -0.10f),
            };
            for (var i = 0; i < outline.Length; i++) outline[i] = outline[i] * scale + new Vector2(x, y);
            return outline;
        }

        /// <summary>A round seen from the side: a case with a pointed tip, standing on its base.</summary>
        private static Vector2[] Bullet(float x, float y, float scale)
        {
            const float w = 0.13f;
            var outline = new[]
            {
                new Vector2(-w, -0.50f), new Vector2(w, -0.50f), new Vector2(w, 0.10f), new Vector2(w * 0.8f, 0.30f),
                new Vector2(0f, 0.50f), new Vector2(-w * 0.8f, 0.30f), new Vector2(-w, 0.10f),
            };
            for (var i = 0; i < outline.Length; i++) outline[i] = outline[i] * scale + new Vector2(x, y);
            return outline;
        }

        // ---- Outline to slab -------------------------------------------------------------------

        private static Mesh Extrude(List<Vector2[]> shapes, List<Stroke> strokes, float depth)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            var half = depth * 0.5f;

            foreach (var raw in shapes)
            {
                var shape = CounterClockwise(raw);
                var n = shape.Length;
                var caps = Triangulate(shape);

                // Front (toward -z) and back faces.
                for (var side = 0; side < 2; side++)
                {
                    var z = side == 0 ? -half : half;
                    var start = vertices.Count;
                    for (var i = 0; i < n; i++)
                    {
                        vertices.Add(new Vector3(shape[i].x, shape[i].y, z));
                        normals.Add(side == 0 ? Vector3.back : Vector3.forward);
                    }
                    for (var i = 0; i < caps.Count; i += 3)
                    {
                        triangles.Add(start + caps[i]);
                        triangles.Add(start + caps[side == 0 ? i + 1 : i + 2]);
                        triangles.Add(start + caps[side == 0 ? i + 2 : i + 1]);
                    }
                }

                // The edge all the way round, each stretch with its own flat normal.
                for (var i = 0; i < n; i++)
                {
                    var a = shape[i];
                    var b = shape[(i + 1) % n];
                    var edge = b - a;
                    var normal = new Vector3(edge.y, -edge.x, 0f).normalized;
                    var start = vertices.Count;
                    vertices.Add(new Vector3(a.x, a.y, -half));
                    vertices.Add(new Vector3(b.x, b.y, -half));
                    vertices.Add(new Vector3(b.x, b.y, half));
                    vertices.Add(new Vector3(a.x, a.y, half));
                    for (var k = 0; k < 4; k++) normals.Add(normal);
                    triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
                    triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
                }
            }

            // Strokes: a band along the line. Front and back faces, then the two edges.
            foreach (var stroke in strokes)
            {
                var path = stroke.Path;
                var n = path.Length;
                var left = new Vector2[n];
                var right = new Vector2[n];
                for (var i = 0; i < n; i++)
                {
                    var along = (path[(i + 1) % n] - path[(i + n - 1) % n]).normalized;
                    var across = new Vector2(-along.y, along.x) * (stroke.Width * 0.5f);
                    left[i] = path[i] + across;
                    right[i] = path[i] - across;
                }
                for (var i = 0; i < n; i++)
                {
                    var j = (i + 1) % n;
                    Quad(vertices, normals, triangles, Lift(left[i], -half), Lift(left[j], -half), Lift(right[j], -half), Lift(right[i], -half), Vector3.back);
                    Quad(vertices, normals, triangles, Lift(left[i], half), Lift(left[j], half), Lift(right[j], half), Lift(right[i], half), Vector3.forward);
                    var outward = (Vector3)(left[i] - path[i]).normalized;
                    Quad(vertices, normals, triangles, Lift(left[i], -half), Lift(left[j], -half), Lift(left[j], half), Lift(left[i], half), outward);
                    Quad(vertices, normals, triangles, Lift(right[i], -half), Lift(right[j], -half), Lift(right[j], half), Lift(right[i], half), -outward);
                }
            }

            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Vector3 Lift(Vector2 point, float z) => new(point.x, point.y, z);

        // Which way a quad winds does not matter: the hologram draws both faces.
        private static void Quad(List<Vector3> vertices, List<Vector3> normals, List<int> triangles, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
        {
            var start = vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            for (var k = 0; k < 4; k++) normals.Add(normal);
            triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
            triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
        }

        private static Vector2[] CounterClockwise(Vector2[] shape)
        {
            var area = 0f;
            for (var i = 0; i < shape.Length; i++)
            {
                var a = shape[i];
                var b = shape[(i + 1) % shape.Length];
                area += a.x * b.y - b.x * a.y;
            }
            if (area >= 0f) return shape;
            var reversed = (Vector2[])shape.Clone();
            System.Array.Reverse(reversed);
            return reversed;
        }

        /// <summary>Ear clipping for a simple counter-clockwise outline (it may be concave).</summary>
        private static List<int> Triangulate(Vector2[] p)
        {
            var result = new List<int>();
            var left = new List<int>(p.Length);
            for (var i = 0; i < p.Length; i++) left.Add(i);

            var guard = p.Length * p.Length + 8;
            while (left.Count > 3 && guard-- > 0)
            {
                var clipped = false;
                for (var i = 0; i < left.Count && !clipped; i++)
                {
                    var a = left[(i + left.Count - 1) % left.Count];
                    var b = left[i];
                    var c = left[(i + 1) % left.Count];
                    if (Cross(p[b] - p[a], p[c] - p[b]) <= 1e-7f) continue; // a dent, not an ear

                    var blocked = false;
                    foreach (var k in left)
                    {
                        if (k == a || k == b || k == c) continue;
                        if (Inside(p[k], p[a], p[b], p[c])) { blocked = true; break; }
                    }
                    if (blocked) continue;

                    result.Add(a); result.Add(b); result.Add(c);
                    left.RemoveAt(i);
                    clipped = true;
                }
                if (!clipped) break;
            }
            if (left.Count == 3) { result.Add(left[0]); result.Add(left[1]); result.Add(left[2]); }
            return result;
        }

        private static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        private static bool Inside(Vector2 point, Vector2 a, Vector2 b, Vector2 c) =>
            Cross(b - a, point - a) >= 0f && Cross(c - b, point - b) >= 0f && Cross(a - c, point - c) >= 0f;
    }
}
