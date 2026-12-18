using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// The HUD's roll die (TECHNICAL_DESIGN.md §9.3): a 3D die drawn as ordinary uGUI geometry, so
    /// it needs no camera, render texture or layer. A rounded cube is turned by
    /// <see cref="Rotation"/> on the CPU, its faces toward the viewer are flattened onto the
    /// canvas and shaded per vertex from a fixed light, and the numerals (TMP children N1..N6 of
    /// this object, made by Game.Editor.HudSetup) are turned with it. The mesh is only rebuilt
    /// when the rotation changes, so a die at rest costs nothing.
    ///
    /// Canvas space: +X right, +Y up, +Z away from the viewer. The rect is the face of the die
    /// at rest; a tumbling die reaches past it.
    ///
    /// Added to Roll/Die at runtime by <see cref="HudController"/>; the HUD prefab holds no game
    /// scripts.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class DieGraphic : MaskableGraphic
    {
        /// <summary>Corner rounding, as a share of half the die's width, and how finely it is cut.</summary>
        private const float Bevel = 0.24f;
        private const int BevelSteps = 4;

        private static readonly Color Body = new Color32(0xF6, 0xEE, 0xDB, 0xFF);
        private static readonly Color Shade = new Color32(0xA9, 0x9A, 0x80, 0xFF);
        /// <summary>Toward the light: above the viewer's left shoulder.</summary>
        private static readonly Vector3 Light = new Vector3(-0.4f, 0.6f, -0.7f).normalized;

        /// <summary>Outward normal of each number's face (index 1–6); opposite faces add up to seven.</summary>
        private static readonly Vector3[] FaceNormals =
            { default, Vector3.back, Vector3.up, Vector3.right, Vector3.left, Vector3.down, Vector3.forward };
        private static readonly Vector3[] FaceUps =
            { default, Vector3.up, Vector3.forward, Vector3.up, Vector3.up, Vector3.back, Vector3.up };

        private static Vector3[] s_Positions, s_Normals;
        private static int[] s_Triangles;
        private static Vector3[] s_Turned;

        private readonly TMP_Text[] _numerals = new TMP_Text[7];
        private Quaternion _rotation = Quaternion.identity;
        private bool _placed;

        /// <summary>Text on a face reads upright from outside when turned like this.</summary>
        private static Quaternion NumeralRotation(int number) => Quaternion.LookRotation(-FaceNormals[number], FaceUps[number]);

        /// <summary>The die rotation that lays <paramref name="number"/> flat toward the viewer, upright.</summary>
        public static Quaternion Rest(int number) => Quaternion.Inverse(NumeralRotation(Mathf.Clamp(number, 1, 6)));

        public Quaternion Rotation
        {
            get => _rotation;
            set
            {
                if (_placed && value == _rotation) return;
                _rotation = value;
                SetVerticesDirty();
                PlaceNumerals();
            }
        }

        /// <summary>Opacity of the whole die, numerals included (dimmed while no roll has happened).</summary>
        public float Alpha
        {
            get => color.a;
            set
            {
                var c = color;
                if (_placed && Mathf.Approximately(c.a, value)) return;
                c.a = value;
                color = c;
                PlaceNumerals();
            }
        }

        private void PlaceNumerals()
        {
            if (!_placed)
            {
                _placed = true;
                raycastTarget = false;
                for (var n = 1; n <= 6; n++)
                {
                    var child = transform.Find($"N{n}");
                    if (child != null) _numerals[n] = child.GetComponent<TMP_Text>();
                }
            }
            var rect = rectTransform.rect;
            var half = Mathf.Min(rect.width, rect.height) * 0.5f;
            for (var n = 1; n <= 6; n++)
            {
                var text = _numerals[n];
                if (text == null) continue;
                var normal = _rotation * FaceNormals[n];
                // Faces turned away carry no numeral; one that is nearly edge-on fades out.
                var facing = Mathf.Clamp01(-normal.z * 5f);
                var show = facing > 0.01f;
                if (text.enabled != show) text.enabled = show;
                if (!show) continue;
                text.rectTransform.localPosition = new Vector3(rect.center.x + normal.x * half, rect.center.y + normal.y * half, 0f);
                text.rectTransform.localRotation = _rotation * NumeralRotation(n);
                text.alpha = facing * color.a;
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            EnsureGeometry();
            var rect = rectTransform.rect;
            var half = Mathf.Min(rect.width, rect.height) * 0.5f;
            var centre = rect.center;
            var tint = color;

            for (var i = 0; i < s_Positions.Length; i++)
            {
                var p = _rotation * s_Positions[i];
                var lit = Mathf.Clamp01(Vector3.Dot(_rotation * s_Normals[i], Light) * 1.4f);
                s_Turned[i] = p;
                vh.AddVert(new Vector3(centre.x + p.x * half, centre.y + p.y * half, 0f), (Color32)(Color.Lerp(Shade, Body, lit) * tint), Vector4.zero);
            }

            // The die is convex: drawing only the triangles that face the viewer is all the
            // hidden-surface removal it needs.
            for (var t = 0; t < s_Triangles.Length; t += 3)
            {
                var a = s_Turned[s_Triangles[t]];
                var b = s_Turned[s_Triangles[t + 1]];
                var c = s_Turned[s_Triangles[t + 2]];
                var normalZ = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                if (normalZ < 0f) vh.AddTriangle(s_Triangles[t], s_Triangles[t + 1], s_Triangles[t + 2]);
            }
        }

        /// <summary>A cube from -1 to 1 with rounded edges and corners, built once for every die.</summary>
        private static void EnsureGeometry()
        {
            if (s_Positions != null) return;

            // Grid lines across a face: close together over the rounding, one span over the flat.
            var lines = new List<float>();
            for (var k = 0; k <= BevelSteps; k++) lines.Add(-1f + Bevel * k / BevelSteps);
            for (var k = BevelSteps; k >= 0; k--) lines.Add(1f - Bevel * k / BevelSteps);
            var count = lines.Count;
            var inner = 1f - Bevel;

            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var triangles = new List<int>();
            foreach (var n in new[] { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
            {
                var u = new Vector3(n.y, n.z, n.x);
                var v = Vector3.Cross(n, u);
                var start = positions.Count;
                for (var j = 0; j < count; j++)
                for (var i = 0; i < count; i++)
                {
                    var p = n + u * lines[i] + v * lines[j];
                    var core = new Vector3(Mathf.Clamp(p.x, -inner, inner), Mathf.Clamp(p.y, -inner, inner), Mathf.Clamp(p.z, -inner, inner));
                    var normal = (p - core).normalized;
                    positions.Add(core + normal * Bevel);
                    normals.Add(normal);
                }
                for (var j = 0; j < count - 1; j++)
                for (var i = 0; i < count - 1; i++)
                {
                    var a = start + j * count + i;
                    var b = a + 1;
                    var c = a + count;
                    var d = c + 1;
                    // Wound so that Cross(b - a, c - a) points out of the die.
                    triangles.AddRange(new[] { a, b, c, b, d, c });
                }
            }
            s_Positions = positions.ToArray();
            s_Normals = normals.ToArray();
            s_Triangles = triangles.ToArray();
            s_Turned = new Vector3[s_Positions.Length];
        }
    }
}
