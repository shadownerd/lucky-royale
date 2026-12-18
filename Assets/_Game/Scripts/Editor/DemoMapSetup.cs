using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    /// <summary>
    /// The gameplay map made from the Palm City pack's own Demo scene (Sahan, 2026-11-11: he wants
    /// the detail of the pack's promo shots, which are that scene). The Demo scene's content is
    /// moved into Main.unity as it is, prefab links kept, and shifted so that a 200 m square of it
    /// sits on the play area: the city north of the canal, the bridge and marina, the mansion
    /// estate and the golf clubhouse south of it.
    ///
    /// What is added round it: invisible boundary walls on the square's four sides with a wire
    /// fence where they cross dry land. The pack's lighting, sky, water and post-processing
    /// volume come with the scene. The demo's people are removed.
    ///
    /// Play is on street level only (Sahan, 2026-11-11: no walking on water, no other
    /// elevations). The NavMesh is cut to the band PlayArea.MinGroundY..MaxGroundY, and players
    /// as well as bots are held on it (PlayArea.StepOnGround). So the water, the shores below
    /// the band, roofs, upper floors and ramps are all out. The drawbridge, which stood open as
    /// two ramps, is lowered flat and is the one crossing between the city and the estate.
    ///
    /// Tall buildings and palms hide players from the top-down camera; Game.Client.SightClearer
    /// hides whatever stands between the camera and the player being followed.
    /// </summary>
    public static class DemoMapSetup
    {
        private const string DemoScenePath = "Assets/Synty/PolygonPalmCity/Scenes/Demo.unity";
        private const string FencePrefab = "Assets/Synty/PolygonPalmCity/Prefabs/Buildings/SM_Bld_Fence_01.prefab";
        private const string PillarPrefab = "Assets/Synty/PolygonPalmCity/Prefabs/Buildings/SM_Bld_Fence_01_Pillar_01.prefab";

        private const float Half = Game.Shared.PlayArea.ArenaHalfExtent;

        /// <summary>Demo scene point (30, 0, 60), in the marina by the bridge, becomes the map's origin.</summary>
        public static readonly Vector3 Offset = new(-30f, 0f, -60f);

        /// <summary>The water surface is y = -2.7. A catch floor this far down stops anything that gets past the NavMesh hold from falling out of the world.</summary>
        public const float WadeFloorY = -3.9f;

        /// <summary>Mid-river, west of the bridge. Must not be walkable.</summary>
        public static readonly Vector3 WaterProbe = new(-60f, -2.7f, -20f);

        /// <summary>The mansion's forecourt, inside the estate gate. Must be reachable.</summary>
        public static readonly Vector3 EstateProbe = new(-12f, 0f, -74.5f);

        /// <summary>The middle of the lowered bridge. Must be walkable.</summary>
        public static readonly Vector3 BridgeProbe = new(-31f, 0f, -22f);

        private static readonly string[] Roots = { "Environment", "Estate", "City", "Particles", "Lighting", "Global Volume", "Reflection Probe", "Terrain_URP" };

        /// <summary>Builds the map under <paramref name="parent"/> in the active scene and returns its root.</summary>
        public static Transform Build(Transform parent)
        {
            var main = SceneManager.GetActiveScene();
            var demo = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Additive);
            var map = new GameObject("Map").transform;
            SceneManager.MoveGameObjectToScene(map.gameObject, main);
            map.SetParent(parent, false);
            try
            {
                CopyRenderSettings(demo, main);
                foreach (var root in demo.GetRootGameObjects())
                {
                    if (!Roots.Contains(root.name)) continue;
                    // Moved, not copied: prefab links survive and the scene file stays small.
                    SceneManager.MoveGameObjectToScene(root, main);
                    root.transform.SetParent(map, true);
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(demo, true); // never saved
            }
            map.position = Offset;

            // The scene's own sun replaces the default light.
            var sun = map.GetComponentsInChildren<Light>(false).FirstOrDefault(l => l.type == LightType.Directional);
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (light.type == LightType.Directional && !light.transform.IsChildOf(map)) light.gameObject.SetActive(sun == null);
            if (sun != null) RenderSettings.sun = sun;

            // No bystanders (they would read as players), no second camera or listener.
            var people = new HashSet<GameObject>();
            foreach (var skin in map.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                people.Add(PrefabUtility.GetOutermostPrefabInstanceRoot(skin.gameObject) ?? skin.transform.root.gameObject);
            foreach (var t in map.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("SM_Chr_") || t.name.StartsWith("Character_")) people.Add(PrefabUtility.GetOutermostPrefabInstanceRoot(t.gameObject) ?? t.gameObject);
            var removed = 0;
            foreach (var person in people)
            {
                if (person == null || person.transform == map || !person.transform.IsChildOf(map) || person.transform.parent == map) continue;
                Object.DestroyImmediate(person); removed++;
            }
            foreach (var c in map.GetComponentsInChildren<Camera>(true)) Object.DestroyImmediate(c.gameObject);
            foreach (var a in map.GetComponentsInChildren<AudioListener>(true)) Object.DestroyImmediate(a);

            StreetLevelOnly(map);
            Physics.SyncTransforms();
            BuildBoundary(parent);

            Debug.Log($"[Setup] Demo map: {map.GetComponentsInChildren<Renderer>().Length} renderers, {map.GetComponentsInChildren<Collider>().Length} colliders, {removed} bystanders removed.");
            return map;
        }

        /// <summary>Lowers the drawbridge, takes the floor out of the water (sea, pools, fountains) and opens the estate gate.</summary>
        private static void StreetLevelOnly(Transform map)
        {
            int leaves = 0, water = 0;
            foreach (var t in map.GetComponentsInChildren<Transform>(true))
            {
                // The two leaves stand open at 24 degrees; flat, they meet mid-river at road height.
                if (!t.name.StartsWith("SM_Env_Drawbridge_01")) continue;
                var e = t.localEulerAngles;
                t.localEulerAngles = new Vector3(0f, e.y, e.z);
                leaves++;
            }
            foreach (var r in map.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.sharedMaterial == null || !r.sharedMaterial.name.StartsWith("Water_")) continue;
                // The sea plane came with a collider: people walked on the water and the NavMesh covered it.
                foreach (var c in r.GetComponents<Collider>()) { Object.DestroyImmediate(c); water++; }
            }
            // The mansion estate's only entrance is a closed gate: swing both doors open, into the estate (east).
            var doors = 0;
            foreach (var t in map.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != "SM_Bld_Villa_Fence_Gate_01_Door_01") continue;
                var renderer = t.GetComponent<Renderer>();
                var closed = t.localEulerAngles;
                t.localEulerAngles = closed + new Vector3(0f, 90f, 0f);
                if (renderer != null && renderer.bounds.center.x < t.position.x) t.localEulerAngles = closed - new Vector3(0f, 90f, 0f);
                doors++;
            }
            // Car park barrier arms are down across the road at chest height: no collider, people pass.
            foreach (var c in map.GetComponentsInChildren<Collider>(true))
                if (c.name.StartsWith("SM_Prop_Barrier_Gate_01_Arm")) Object.DestroyImmediate(c);
            if (doors != 2) Debug.LogError($"[Setup] Demo map: expected 2 estate gate doors, found {doors}.");
            if (leaves != 2) Debug.LogError($"[Setup] Demo map: expected 2 drawbridge leaves, found {leaves}.");
            Debug.Log($"[Setup] Demo map: drawbridge lowered, {water} water colliders removed.");
        }

        private static void CopyRenderSettings(Scene from, Scene to)
        {
            SceneManager.SetActiveScene(from);
            var skybox = RenderSettings.skybox; var ambientMode = RenderSettings.ambientMode;
            var sky = RenderSettings.ambientSkyColor; var equator = RenderSettings.ambientEquatorColor; var ground = RenderSettings.ambientGroundColor;
            var ambientLight = RenderSettings.ambientLight; var ambientIntensity = RenderSettings.ambientIntensity;
            var fog = RenderSettings.fog; var fogMode = RenderSettings.fogMode; var fogColor = RenderSettings.fogColor;
            var fogDensity = RenderSettings.fogDensity; var fogStart = RenderSettings.fogStartDistance; var fogEnd = RenderSettings.fogEndDistance;
            var reflectionMode = RenderSettings.defaultReflectionMode; var reflection = RenderSettings.customReflectionTexture; var reflectionIntensity = RenderSettings.reflectionIntensity;
            SceneManager.SetActiveScene(to);
            RenderSettings.skybox = skybox; RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientSkyColor = sky; RenderSettings.ambientEquatorColor = equator; RenderSettings.ambientGroundColor = ground;
            RenderSettings.ambientLight = ambientLight; RenderSettings.ambientIntensity = ambientIntensity;
            // The demo's fog is tuned for a street-level camera; from 20 m up it would grey the ground out.
            RenderSettings.fog = false; RenderSettings.fogMode = fogMode; RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = fogDensity; RenderSettings.fogStartDistance = fogStart; RenderSettings.fogEndDistance = fogEnd;
            RenderSettings.defaultReflectionMode = reflectionMode; RenderSettings.customReflectionTexture = reflection; RenderSettings.reflectionIntensity = reflectionIntensity;
        }

        /// <summary>The square's edge: a fence wherever it crosses dry open ground, walls all round, a floor under the water.</summary>
        private static void BuildBoundary(Transform parent)
        {
            var root = new GameObject("Boundary").transform;
            root.SetParent(parent, false);

            var fence = AssetDatabase.LoadAssetAtPath<GameObject>(FencePrefab);
            var pillar = AssetDatabase.LoadAssetAtPath<GameObject>(PillarPrefab);
            var fenceRoot = new GameObject("Fence").transform;
            fenceRoot.SetParent(root, false);
            const float piece = 2.5f;
            var count = Mathf.RoundToInt(Half * 2f / piece);
            // start corner, step, yaw (the panel's body runs along its local -X from the pivot)
            var sides = new (Vector3 Start, Vector3 Step, float Yaw)[]
            {
                (new Vector3(-Half, 0f, -Half), Vector3.right, 180f),
                (new Vector3(Half, 0f, -Half), Vector3.forward, 90f),
                (new Vector3(Half, 0f, Half), Vector3.left, 0f),
                (new Vector3(-Half, 0f, Half), Vector3.back, 270f),
            };
            var panels = 0;
            foreach (var (start, step, yaw) in sides)
                for (var i = 0; i < count; i++)
                {
                    var at = start + step * (piece * i);
                    // Only where both ends stand on open ground near street level: not on roofs, not in the water.
                    if (!Ground(at, out var y0) || !Ground(at + step * piece, out var y1) || Mathf.Abs(y0 - y1) > 0.6f) continue;
                    var y = Mathf.Min(y0, y1);
                    Place(fence, fenceRoot, new Vector3(at.x, y - 0.2f, at.z), yaw);
                    Place(pillar, fenceRoot, new Vector3(at.x, y, at.z), yaw);
                    panels++;
                }

            Wall(root, "Wall S", new Vector3(0f, 14f, -Half - 0.5f), new Vector3(Half * 2f + 2f, 60f, 1f));
            Wall(root, "Wall N", new Vector3(0f, 14f, Half + 0.5f), new Vector3(Half * 2f + 2f, 60f, 1f));
            Wall(root, "Wall W", new Vector3(-Half - 0.5f, 14f, 0f), new Vector3(1f, 60f, Half * 2f + 2f));
            Wall(root, "Wall E", new Vector3(Half + 0.5f, 14f, 0f), new Vector3(1f, 60f, Half * 2f + 2f));

            // Street level only: everything above and below the band is cut out of the NavMesh.
            Level(root, "Above Street Level", Game.Shared.PlayArea.MaxGroundY, 60f);
            Level(root, "Below Street Level", -40f, Game.Shared.PlayArea.MinGroundY);

            // The catch floor: under the water everywhere, under the land too (where it does nothing).
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Wade Floor";
            floor.transform.SetParent(root, false);
            floor.transform.position = new Vector3(0f, WadeFloorY - 0.5f, 0f);
            floor.transform.localScale = new Vector3(Half * 2f + 10f, 1f, Half * 2f + 10f);
            Object.DestroyImmediate(floor.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(floor.GetComponent<MeshFilter>());
            Debug.Log($"[Setup] Demo map boundary: {panels} fence panels.");
        }

        private static void Level(Transform parent, string name, float fromY, float toY)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var volume = go.AddComponent<Unity.AI.Navigation.NavMeshModifierVolume>();
            volume.center = new Vector3(0f, (fromY + toY) / 2f, 0f);
            volume.size = new Vector3(Half * 2f + 10f, toY - fromY, Half * 2f + 10f);
            volume.area = 1; // Not Walkable
        }

        private static bool Ground(Vector3 at, out float y)
        {
            y = 0f;
            if (!Physics.Raycast(new Vector3(at.x, 80f, at.z), Vector3.down, out var hit, 200f, ~0, QueryTriggerInteraction.Ignore)) return false;
            y = hit.point.y;
            return y > -1.6f && y < 1.2f;
        }

        private static void Place(GameObject prefab, Transform parent, Vector3 position, float yaw)
        {
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false; // the walls do the blocking
        }

        private static void Wall(Transform parent, string name, Vector3 centre, Vector3 size)
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            wall.name = name;
            wall.transform.SetParent(parent, false);
            wall.transform.position = centre;
            wall.transform.localScale = size;
            Object.DestroyImmediate(wall.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(wall.GetComponent<MeshFilter>());
            var modifier = wall.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1; // Not Walkable
        }
    }
}
