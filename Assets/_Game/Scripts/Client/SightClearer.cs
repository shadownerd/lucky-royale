using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Game.Client
{
    /// <summary>
    /// Keeps the followed player in view on a map with tall buildings and palms. The camera looks
    /// down from the south, so anything tall just south of the player covers them. Each frame this
    /// finds the map pieces standing between the camera and the player and draws only their
    /// shadows; they come back when they are out of the way.
    ///
    /// Two rules: a piece the line of sight passes through is hidden; so is a piece that is wholly
    /// above the player's head and close to that line (roofs, upper floors, palm crowns), which
    /// opens a wider hole than the bare line would. Pieces lower than 2.4 m are never touched.
    /// <see cref="FollowCamera"/> adds this to itself and calls <see cref="Clear"/>.
    /// </summary>
    public sealed class SightClearer : MonoBehaviour
    {
        private const float Cell = 16f;
        private const float MinTop = 2.4f;
        private const float Radius = 3.4f;

        private struct Piece { public Renderer Renderer; public Bounds Bounds; public ShadowCastingMode Mode; }

        private readonly Dictionary<Vector2Int, List<int>> _grid = new();
        private readonly List<Piece> _pieces = new();
        private readonly HashSet<int> _hidden = new();
        private readonly HashSet<int> _now = new();
        private readonly List<int> _restore = new();
        private bool _built;

        private void Build()
        {
            _built = true;
            var world = GameObject.Find("World");
            if (world == null) return;
            foreach (var r in world.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue;
                var b = r.bounds;
                // Not the ground, and not the far scenery (skyline, sea, sky).
                if (b.max.y < MinTop || b.size.x > 90f || b.size.z > 90f) continue;
                var index = _pieces.Count;
                _pieces.Add(new Piece { Renderer = r, Bounds = b, Mode = r.shadowCastingMode });
                for (var x = Mathf.FloorToInt(b.min.x / Cell); x <= Mathf.FloorToInt(b.max.x / Cell); x++)
                    for (var z = Mathf.FloorToInt(b.min.z / Cell); z <= Mathf.FloorToInt(b.max.z / Cell); z++)
                    {
                        var key = new Vector2Int(x, z);
                        if (!_grid.TryGetValue(key, out var list)) _grid[key] = list = new List<int>();
                        list.Add(index);
                    }
            }
        }

        /// <summary>Call once a frame with the camera's position and the followed player's feet.</summary>
        public void Clear(Vector3 eye, Vector3 feet)
        {
            if (!_built) Build();
            if (_pieces.Count == 0) return;

            var head = feet + Vector3.up * 1.3f;
            var toHead = head - eye;
            var length = toHead.magnitude;
            if (length < 0.01f) return;
            var ray = new Ray(eye, toHead / length);

            _now.Clear();
            var x0 = Mathf.FloorToInt((Mathf.Min(eye.x, head.x) - Radius) / Cell); var x1 = Mathf.FloorToInt((Mathf.Max(eye.x, head.x) + Radius) / Cell);
            var z0 = Mathf.FloorToInt((Mathf.Min(eye.z, head.z) - Radius) / Cell); var z1 = Mathf.FloorToInt((Mathf.Max(eye.z, head.z) + Radius) / Cell);
            for (var x = x0; x <= x1; x++)
                for (var z = z0; z <= z1; z++)
                {
                    if (!_grid.TryGetValue(new Vector2Int(x, z), out var list)) continue;
                    foreach (var index in list)
                    {
                        if (_now.Contains(index)) continue;
                        var b = _pieces[index].Bounds;
                        var hide = false;
                        if (!b.Contains(head) && b.IntersectRay(ray, out var distance) && distance < length - 0.3f) hide = true;
                        else if (b.min.y > feet.y + 2.2f)
                            for (var i = 0; i < 6 && !hide; i++)
                                hide = b.SqrDistance(Vector3.Lerp(eye, head, 0.3f + i * 0.14f)) < Radius * Radius;
                        if (hide) _now.Add(index);
                    }
                }

            foreach (var index in _now)
                if (_hidden.Add(index) && _pieces[index].Renderer != null) _pieces[index].Renderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            _restore.Clear();
            foreach (var index in _hidden) if (!_now.Contains(index)) _restore.Add(index);
            foreach (var index in _restore)
            {
                _hidden.Remove(index);
                if (_pieces[index].Renderer != null) _pieces[index].Renderer.shadowCastingMode = _pieces[index].Mode;
            }
        }
    }
}
