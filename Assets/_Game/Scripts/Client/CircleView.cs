using Game.Shared;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// The visible wall of the shrinking circle (GAME_DESIGN.md §5, §7.2): a translucent
    /// cylinder at the radius every peer computes from <see cref="MatchState.Circle"/>, so what
    /// you see is exactly where the server starts hurting you. Hidden outside a match.
    /// The mesh is built in code (an open tube of radius 1, fading out toward the top) and the
    /// material comes from Resources/CircleWall (made by Game.Editor.MainSceneSetup).
    /// Created at runtime by <see cref="ClientBootstrap"/>.
    /// </summary>
    public sealed class CircleView : MonoBehaviour
    {
        private const string MaterialName = "CircleWall";
        private const int Segments = 128;
        private const float Height = 7f;
        private static readonly Color Bottom = new(1f, 0.22f, 0.32f, 0.55f);
        private static readonly Color Top = new(1f, 0.22f, 0.32f, 0f);

        private GameObject _wall;

        private void Start()
        {
            var material = Resources.Load<Material>(MaterialName);
            if (material == null)
            {
                Debug.LogWarning($"[Client] Resources/{MaterialName} missing; the circle wall will not be drawn. Run Lucky Number → Setup → Build Main Scene (or MainSceneSetup.EnsureCircleMaterial).");
                enabled = false;
                return;
            }

            _wall = new GameObject("CircleWall");
            _wall.layer = MapOverlay.HiddenLayer; // it moves: not for the map's photograph
            _wall.transform.SetParent(transform, false);
            _wall.AddComponent<MeshFilter>().sharedMesh = BuildTube();
            var renderer = _wall.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            _wall.SetActive(false);
        }

        private void LateUpdate()
        {
            if (_wall == null) return;
            var state = MatchState.Instance;
            var show = state != null && state.CircleActive;
            if (_wall.activeSelf != show) _wall.SetActive(show);
            if (!show) return;

            var radius = Mathf.Max(0.05f, state.Circle.Radius);
            _wall.transform.position = state.CircleCentre;
            _wall.transform.localScale = new Vector3(radius, 1f, radius);
        }

        /// <summary>Open cylinder, radius 1, from the ground up; vertex colours fade it out toward the top.</summary>
        private static Mesh BuildTube()
        {
            var vertices = new Vector3[(Segments + 1) * 2];
            var colors = new Color[vertices.Length];
            var triangles = new int[Segments * 6];
            for (var i = 0; i <= Segments; i++)
            {
                var a = i / (float)Segments * Mathf.PI * 2f;
                var x = Mathf.Cos(a);
                var z = Mathf.Sin(a);
                vertices[i * 2] = new Vector3(x, 0.02f, z);
                vertices[i * 2 + 1] = new Vector3(x, Height, z);
                colors[i * 2] = Bottom;
                colors[i * 2 + 1] = Top;
            }
            for (var i = 0; i < Segments; i++)
            {
                var v = i * 2;
                var t = i * 6;
                triangles[t] = v; triangles[t + 1] = v + 1; triangles[t + 2] = v + 2;
                triangles[t + 3] = v + 1; triangles[t + 4] = v + 3; triangles[t + 5] = v + 2;
            }

            var mesh = new Mesh { name = "CircleWall" };
            mesh.vertices = vertices;
            mesh.colors = colors;
            mesh.triangles = triangles;
            // The tube is scaled up to 58 m; make sure it is never culled as a 1 m object.
            mesh.bounds = new Bounds(new Vector3(0f, Height * 0.5f, 0f), new Vector3(2f, Height, 2f));
            return mesh;
        }
    }
}
