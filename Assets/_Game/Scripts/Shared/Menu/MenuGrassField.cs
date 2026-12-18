using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Shared
{
    /// <summary>
    /// The menu's lawn: a carpet of short two-faced spikes, built into one mesh when the object is
    /// enabled (nothing is stored on disk). The field is a wedge in front of the menu camera, which
    /// sits at this object's origin looking along +Z. Blades grow and thin out with distance so they
    /// stay about the same size on screen, then sink into the ground colour before the far edge.
    /// Colour comes from vertex colours multiplied into the material's colour: dark at the root,
    /// full at the tip, one face a little darker than the other.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class MenuGrassField : MonoBehaviour
    {
        public int Seed = 2026;
        [Header("Wedge in front of the camera (metres)")]
        public float Near = 2.3f;
        public float Far = 26f;
        public float FadeStart = 13f;
        public float HalfWidthPerMetre = 0.72f;
        public float HalfWidthMargin = 1.2f;
        [Header("Blades at the reference distance")]
        public float ReferenceDistance = 3.5f;
        public float Spacing = 0.085f;
        public float Height = 0.17f;
        public float Width = 0.085f;
        public Color RootTint = new Color(0.36f, 0.60f, 0.42f);
        public float DarkFace = 0.80f;

        private Mesh _mesh;

        private void OnEnable() => Rebuild();

        private void OnDisable()
        {
            if (_mesh == null) return;
            if (Application.isPlaying) Destroy(_mesh); else DestroyImmediate(_mesh);
            _mesh = null;
        }

        private void OnValidate()
        {
            if (isActiveAndEnabled && _mesh != null) Rebuild();
        }

        public void Rebuild()
        {
            if (_mesh == null)
                _mesh = new Mesh { name = "MenuGrass", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            _mesh.Clear();

            var rng = new System.Random(Seed);
            float Next(float min, float max) => min + (float)rng.NextDouble() * (max - min);

            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var colors = new List<Color>();
            var triangles = new List<int>();

            void Face(Vector3 a, Vector3 b, Vector3 tip, Color root, Color top)
            {
                // Unity's front face is clockwise; these all have to face the camera (-Z).
                var n = Vector3.Cross(b - a, tip - a).normalized;
                if (n.z > 0f) { (a, b) = (b, a); n = -n; }
                var i = vertices.Count;
                vertices.Add(a); vertices.Add(b); vertices.Add(tip);
                normals.Add(n); normals.Add(n); normals.Add(n);
                colors.Add(root); colors.Add(root); colors.Add(top);
                triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
            }

            for (var z = Near; z < Far;)
            {
                var size = Mathf.Sqrt(Mathf.Max(1f, z / ReferenceDistance));
                var step = Spacing * size;
                // 0 near, 1 at the far edge: blades shrink and take the ground's colour.
                var fade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(FadeStart, Far, z));
                var half = z * HalfWidthPerMetre + HalfWidthMargin;
                for (var x = -half; x < half; x += step)
                {
                    var foot = new Vector3(x + Next(-0.5f, 0.5f) * step, 0f, z + Next(-0.5f, 0.5f) * step);
                    var h = Height * size * Next(0.7f, 1.25f) * Mathf.Lerp(1f, 0.35f, fade);
                    var w = Width * size * Next(0.85f, 1.2f);
                    var turn = Quaternion.Euler(0f, Next(-32f, 32f), 0f);
                    var left = foot + turn * new Vector3(-w * 0.5f, 0f, 0f);
                    var right = foot + turn * new Vector3(w * 0.5f, 0f, 0f);
                    var ridge = foot + turn * new Vector3(0f, 0f, -w * 0.45f);
                    var tip = foot + new Vector3(Next(-0.3f, 0.3f) * w, h, Next(-0.2f, 0.3f) * w);

                    var shade = Next(0.9f, 1.05f);
                    var top = Color.Lerp(Color.white * shade, Color.white, fade);
                    var root = Color.Lerp(RootTint * shade, Color.white, fade);
                    var dark = Mathf.Lerp(DarkFace, 1f, fade);
                    Face(left, ridge, tip, root, top);
                    Face(ridge, right, tip, root * dark, top * dark);
                }
                z += step * 0.8f;
            }

            _mesh.SetVertices(vertices);
            _mesh.SetNormals(normals);
            _mesh.SetColors(colors);
            _mesh.SetTriangles(triangles, 0);
            _mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }
    }
}
