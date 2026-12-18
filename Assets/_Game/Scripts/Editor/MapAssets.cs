using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// Turns Palm City pack content into cheap map blocks for <see cref="MapSetup"/>.
    ///
    /// The pack ships buildings only as modular pieces; its Demo scene has them assembled, a few
    /// hundred renderers and colliders each. <see cref="ImportAll"/> copies each assembled group
    /// out of the Demo scene and bakes it: one merged mesh per material, and the colliders
    /// replaced by a handful of boxes over the footprint (buildings are solid; nobody goes
    /// inside, the camera could not see them there). Vehicles and other many-part props are
    /// baked the same way with a single box each.
    ///
    /// Results: Prefabs/Map/Map_*.prefab, meshes in Art/Models/Map/Map_*.asset. The prefab's
    /// origin is the middle of the footprint at ground level, turned as in the Demo scene.
    ///
    ///   unity command script eval 'Game.Editor.MapAssets.ImportAll();'
    /// </summary>
    public static class MapAssets
    {
        public const string PrefabFolder = "Assets/_Game/Prefabs/Map";
        public const string MeshFolder = "Assets/_Game/Art/Models/Map";
        private const string DemoScenePath = "Assets/Synty/PolygonPalmCity/Scenes/Demo.unity";
        private const string PalmFolder = "Assets/Synty/PolygonPalmCity/Prefabs/";

        /// <summary>
        /// Low buildings for the playable town: groups under "City" in the Demo scene, baked with
        /// their dressing (signs, planters, tables), minus the parked cars and trees.
        /// </summary>
        public static readonly string[] Buildings =
        {
            "Store_01", "Store_02", "Store_03", "Diner", "Gym", "Toilet", "CarYard", "Restaurant_01", "Restaurant_02",
        };

        /// <summary>
        /// Tall buildings, structure only. They stand outside the fence as a skyline: inside it
        /// they would hide whoever stands north of them from the game camera.
        /// </summary>
        public static readonly string[] Towers = { "Apartment_01", "Apartment_02", "Hotel_02", "Skyscraper_01", "Skyscraper_02" };

        /// <summary>Pack prefabs made of many parts, baked to one object with one box collider.</summary>
        public static readonly string[] Props =
        {
            "Vehicles/SM_Veh_Sedan_01", "Vehicles/SM_Veh_Sedan_01_Preset_Taxi", "Vehicles/SM_Veh_Sedan_01_Preset_Police",
            "Vehicles/SM_Veh_Pickup_01", "Vehicles/SM_Veh_Suv_01", "Vehicles/SM_Veh_Van_01", "Vehicles/SM_Veh_Supercar_02",
            "Vehicles/SM_Veh_Buggy_01", "Vehicles/SM_Veh_Golf_Cart_01", "Vehicles/SM_Veh_Hot_Dog_Cart_01",
            "Vehicles/SM_Veh_Juice_Cart_01", "Vehicles/SM_Veh_Moped_01",
            "Vehicles/SM_Veh_Power_Boat_01", "Vehicles/SM_Veh_Sailboat_01", "Vehicles/SM_Veh_Jetski_01", "Vehicles/SM_Veh_Super_Yacht_01",
            "Props/SM_Prop_Ferris_Wheel_01",
        };

        /// <summary>Blocks with open ground inside them that stays walkable: a fenced lot, an arcade.</summary>
        private static readonly string[] OpenPlan = { "Map_CarYard", "Map_Restaurant_01" };

        public static string BuildingPath(string group) => $"{PrefabFolder}/Map_{group}.prefab";
        public static string PropPath(string packPath) => $"{PrefabFolder}/Map_{System.IO.Path.GetFileName(packPath).Replace("SM_", "")}.prefab";

        public static bool AllPresent =>
            Buildings.Concat(Towers).All(b => AssetDatabase.LoadAssetAtPath<GameObject>(BuildingPath(b)) != null)
            && Props.All(p => AssetDatabase.LoadAssetAtPath<GameObject>(PropPath(p)) != null);

        [MenuItem("Lucky Number/Setup/Import Palm City Map Blocks")]
        public static void ImportAll()
        {
            MainSceneSetup.EnsureFolder(PrefabFolder);
            MainSceneSetup.EnsureFolder(MeshFolder);
            // Start clean, so nothing baked from an earlier list is left behind.
            foreach (var guid in AssetDatabase.FindAssets("Map_", new[] { PrefabFolder, MeshFolder }))
                AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));

            var demo = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Additive);
            try
            {
                Physics.SyncTransforms();
                var city = demo.GetRootGameObjects().FirstOrDefault(g => g.name == "City");
                foreach (var name in Buildings.Concat(Towers))
                {
                    var source = city != null ? city.transform.Find(name) : null;
                    if (source == null) { Debug.LogError($"[Setup] Demo scene has no City/{name}."); continue; }
                    var tower = Towers.Contains(name);
                    // Decal projectors and the group's parked cars are not part of the block.
                    var parts = source.Cast<Transform>().Where(t => t.name == "Building" || (!tower && t.name == "Dressing")).ToArray();
                    Bake($"Map_{name}", BuildingPath(name), parts, solidFootprint: true);
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(demo, true);
            }

            foreach (var path in Props)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PalmFolder + path + ".prefab");
                if (prefab == null) { Debug.LogError($"[Setup] Missing pack prefab {path}."); continue; }
                var instance = Object.Instantiate(prefab);
                try { Bake(System.IO.Path.GetFileNameWithoutExtension(PropPath(path)), PropPath(path), new[] { instance.transform }, solidFootprint: false); }
                finally { Object.DestroyImmediate(instance); }
            }
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Bakes everything under <paramref name="parts"/> into one prefab at <paramref name="prefabPath"/>.
        /// Buildings get their origin moved to the footprint's middle; props keep their own.
        /// </summary>
        private static bool _filterDressing;

        private static void Bake(string name, string prefabPath, Transform[] parts, bool solidFootprint)
        {
            _filterDressing = solidFootprint; // a vehicle baked as a prop is itself made of SM_Veh_ parts
            var renderers = parts.SelectMany(VisibleRenderers).ToList();
            if (renderers.Count == 0) { Debug.LogError($"[Setup] {name}: nothing to bake."); return; }

            // Origin: for a building, the middle of the structure's footprint on the ground it stands on.
            var origin = Matrix4x4.identity;
            if (solidFootprint)
            {
                var structure = parts.FirstOrDefault(p => p.name == "Building") ?? parts[0];
                var sb = Encapsulate(VisibleRenderers(structure).Select(r => r.bounds));
                origin = Matrix4x4.Translate(new Vector3(sb.center.x, parts[0].parent.position.y, sb.center.z));
            }
            else origin = parts[0].localToWorldMatrix;
            var toLocal = origin.inverse;

            // One merged mesh per material.
            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            var temporary = new List<Mesh>();
            foreach (var r in renderers)
            {
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                var matrix = toLocal * r.transform.localToWorldMatrix;
                // A mirrored piece (negative scale) needs its triangles turned round.
                if (matrix.determinant < 0f) { mesh = Flipped(mesh); temporary.Add(mesh); }
                var mats = r.sharedMaterials;
                for (var s = 0; s < Mathf.Min(mesh.subMeshCount, mats.Length); s++)
                {
                    if (mats[s] == null) continue;
                    if (!byMaterial.TryGetValue(mats[s], out var list)) byMaterial[mats[s]] = list = new List<CombineInstance>();
                    list.Add(new CombineInstance { mesh = mesh, subMeshIndex = s, transform = matrix });
                }
            }

            var meshPath = $"{MeshFolder}/{name}.asset";
            AssetDatabase.DeleteAsset(meshPath);
            var root = new GameObject(name);
            var first = true;
            var vertices = 0;
            foreach (var (material, list) in byMaterial.OrderBy(p => p.Key.name))
            {
                // The index format has to be chosen first: changing it afterwards empties the mesh.
                var big = list.Sum(c => c.mesh.vertexCount) > 65000;
                var mesh = new Mesh { name = $"{name}_{material.name}" };
                mesh.indexFormat = big ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                mesh.CombineMeshes(list.ToArray(), true, true, false);
                if (!UsesNormalMap(material)) mesh.tangents = null;
                mesh.uv2 = null; mesh.uv3 = null; mesh.uv4 = null;
                mesh.RecalculateBounds();
                mesh.Optimize();
                vertices += mesh.vertexCount;
                if (first) { AssetDatabase.CreateAsset(mesh, meshPath); first = false; }
                else AssetDatabase.AddObjectToAsset(mesh, meshPath);

                var part = new GameObject(material.name);
                part.transform.SetParent(root.transform, false);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.AddComponent<MeshRenderer>().sharedMaterial = material;
            }
            foreach (var m in temporary) Object.DestroyImmediate(m);

            int boxes;
            if (solidFootprint) boxes = AddFootprintBoxes(root, parts, toLocal);
            else
            {
                var b = Encapsulate(root.GetComponentsInChildren<Renderer>().Select(r => r.bounds));
                var box = root.AddComponent<BoxCollider>();
                // Up to the roof line of a car, not the tip of a mast; a little inside the outline.
                var top = Mathf.Min(b.max.y, 3f);
                box.center = new Vector3(b.center.x, top * 0.5f, b.center.z);
                box.size = new Vector3(b.size.x * 0.92f, top, b.size.z * 0.92f);
                boxes = 1;
            }

            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            var size = Encapsulate(root.GetComponentsInChildren<Renderer>().Select(r => r.bounds)).size;
            Object.DestroyImmediate(root);
            Debug.Log($"[Setup] Baked {name}: {renderers.Count} renderers -> {byMaterial.Count}, {vertices} vertices, {boxes} box collider(s), {size.x:F0} x {size.z:F0} m, {size.y:F0} m high.");
        }

        /// <summary>
        /// Merges every mesh under <paramref name="group"/> (in the open scene) into one mesh per
        /// material per <paramref name="cell"/>-metre square, saved as Art/Models/Map/{name}.asset,
        /// and replaces the group's children with those. For ground laid from thousands of tiles;
        /// the tiles' own colliders go with them, so something else has to be the floor.
        /// </summary>
        public static void BakeChunks(Transform group, string name, float cell)
        {
            MainSceneSetup.EnsureFolder(MeshFolder);
            _filterDressing = false;
            var toLocal = group.worldToLocalMatrix;
            var buckets = new Dictionary<(Material, int, int), List<CombineInstance>>();
            var temporary = new List<Mesh>();
            var pieces = 0;
            foreach (var r in VisibleRenderers(group))
            {
                pieces++;
                var mesh = r.GetComponent<MeshFilter>().sharedMesh;
                var matrix = toLocal * r.transform.localToWorldMatrix;
                if (matrix.determinant < 0f) { mesh = Flipped(mesh); temporary.Add(mesh); }
                var centre = r.bounds.center;
                var cx = Mathf.FloorToInt(centre.x / cell); var cz = Mathf.FloorToInt(centre.z / cell);
                var mats = r.sharedMaterials;
                for (var s = 0; s < Mathf.Min(mesh.subMeshCount, mats.Length); s++)
                {
                    if (mats[s] == null) continue;
                    var key = (mats[s], cx, cz);
                    if (!buckets.TryGetValue(key, out var list)) buckets[key] = list = new List<CombineInstance>();
                    list.Add(new CombineInstance { mesh = mesh, subMeshIndex = s, transform = matrix });
                }
            }
            for (var i = group.childCount - 1; i >= 0; i--) Object.DestroyImmediate(group.GetChild(i).gameObject);

            var meshPath = $"{MeshFolder}/{name}.asset";
            AssetDatabase.DeleteAsset(meshPath);
            var first = true;
            var vertices = 0;
            foreach (var ((material, cx, cz), list) in buckets)
            {
                var big = list.Sum(c => c.mesh.vertexCount) > 65000;
                var mesh = new Mesh { name = $"{name}_{material.name}_{cx}_{cz}" };
                mesh.indexFormat = big ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
                mesh.CombineMeshes(list.ToArray(), true, true, false);
                if (!UsesNormalMap(material)) mesh.tangents = null;
                mesh.uv2 = null; mesh.uv3 = null; mesh.uv4 = null;
                mesh.RecalculateBounds();
                mesh.Optimize();
                vertices += mesh.vertexCount;
                if (first) { AssetDatabase.CreateAsset(mesh, meshPath); first = false; }
                else AssetDatabase.AddObjectToAsset(mesh, meshPath);
                var part = new GameObject(mesh.name);
                part.transform.SetParent(group, false);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = part.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; // flat ground
            }
            foreach (var m in temporary) Object.DestroyImmediate(m);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] Baked {name}: {pieces} pieces -> {buckets.Count} meshes, {vertices} vertices.");
        }

        /// <summary>Mesh renderers that are drawn: active, enabled, and only the top level of detail.</summary>
        private static IEnumerable<MeshRenderer> VisibleRenderers(Transform root)
        {
            var lower = new HashSet<Renderer>();
            foreach (var group in root.GetComponentsInChildren<LODGroup>())
            {
                var lods = group.GetLODs();
                for (var i = 1; i < lods.Length; i++)
                    foreach (var r in lods[i].renderers) if (r != null && !lods[0].renderers.Contains(r)) lower.Add(r);
            }
            return root.GetComponentsInChildren<MeshRenderer>()
                .Where(r => r.enabled && !lower.Contains(r) && !Skipped(r.transform, root) && r.GetComponent<MeshFilter>() is { sharedMesh: not null });
        }

        /// <summary>Dressing the map places for itself (cars, trees) or that is too small to see (litter).</summary>
        private static bool Skipped(Transform t, Transform root)
        {
            if (!_filterDressing) return false;
            for (; t != null && t != root; t = t.parent)
                if (t.name.StartsWith("SM_Veh_") || t.name.StartsWith("SM_Env_Tree_") || t.name.StartsWith("SM_Gen_Prop_Papers")) return true;
            return false;
        }

        private static Bounds Encapsulate(IEnumerable<Bounds> all)
        {
            var have = false; var b = new Bounds();
            foreach (var x in all) { if (!have) { b = x; have = true; } else b.Encapsulate(x); }
            return b;
        }

        private static Mesh Flipped(Mesh source)
        {
            var mesh = Object.Instantiate(source);
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                var t = mesh.GetTriangles(s);
                for (var i = 0; i + 2 < t.Length; i += 3) (t[i], t[i + 1]) = (t[i + 1], t[i]);
                mesh.SetTriangles(t, s);
            }
            return mesh;
        }

        private static bool UsesNormalMap(Material material)
        {
            foreach (var property in material.GetTexturePropertyNames())
            {
                var lower = property.ToLowerInvariant();
                if ((lower.Contains("normal") || lower.Contains("bump")) && material.GetTexture(property) != null) return true;
            }
            return false;
        }

        /// <summary>
        /// Solid boxes over everything that blocks at body height: the source colliders' bounds
        /// are drawn on a half-metre grid, enclosed space (the inside of the building) is filled
        /// in, and the cells are merged into as few boxes as a simple sweep finds.
        /// </summary>
        private static int AddFootprintBoxes(GameObject root, Transform[] parts, Matrix4x4 toLocal)
        {
            const float cell = 0.5f;
            const float height = 5f;
            var bounds = new List<Bounds>();
            var floor = parts[0].parent.position.y;
            foreach (var c in parts.SelectMany(p => p.GetComponentsInChildren<Collider>().Where(c => !Skipped(c.transform, p))))
            {
                if (!c.enabled || c.isTrigger) continue;
                var b = c.bounds;
                // Blocks a standing body: reaches above the knee and starts below the head.
                if (b.max.y - floor < 0.6f || b.min.y - floor > 1.6f) continue;
                b.center = toLocal.MultiplyPoint3x4(b.center); // translation only
                bounds.Add(b);
            }
            if (bounds.Count == 0) return 0;

            var all = Encapsulate(bounds);
            var x0 = Mathf.Floor(all.min.x / cell) - 1; var z0 = Mathf.Floor(all.min.z / cell) - 1;
            var w = Mathf.CeilToInt(all.max.x / cell) - (int)x0 + 2; var h = Mathf.CeilToInt(all.max.z / cell) - (int)z0 + 2;
            var solid = new bool[w, h];
            foreach (var b in bounds)
            {
                // A cell counts when the collider covers its middle (thin walls still take one cell).
                var ax = Mathf.FloorToInt(b.min.x / cell) - (int)x0; var bx = Mathf.FloorToInt((b.max.x - 0.001f) / cell) - (int)x0;
                var az = Mathf.FloorToInt(b.min.z / cell) - (int)z0; var bz = Mathf.FloorToInt((b.max.z - 0.001f) / cell) - (int)z0;
                for (var x = ax; x <= bx; x++) for (var z = az; z <= bz; z++) solid[x, z] = true;
            }

            // Flood the outside from the border; what the flood cannot reach is inside.
            var outside = new bool[w, h];
            var queue = new Queue<(int, int)>();
            queue.Enqueue((0, 0)); outside[0, 0] = true;
            while (queue.Count > 0)
            {
                var (x, z) = queue.Dequeue();
                foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    var nx = x + dx; var nz = z + dz;
                    if (nx < 0 || nz < 0 || nx >= w || nz >= h || outside[nx, nz] || solid[nx, nz]) continue;
                    outside[nx, nz] = true; queue.Enqueue((nx, nz));
                }
            }
            for (var x = 0; x < w; x++) for (var z = 0; z < h; z++) solid[x, z] = !outside[x, z];

            // Most blocks are simple shapes with a raised floor or a doorway the flood gets in by:
            // close them up, so any cell with solid cells on all four sides is solid too.
            if (!OpenPlan.Contains(root.name))
                for (var changed = true; changed;)
                {
                    changed = false;
                    var left = new bool[w, h]; var right = new bool[w, h]; var down = new bool[w, h]; var up = new bool[w, h];
                    for (var z = 0; z < h; z++)
                    {
                        for (var x = 1; x < w; x++) left[x, z] = left[x - 1, z] || solid[x - 1, z];
                        for (var x = w - 2; x >= 0; x--) right[x, z] = right[x + 1, z] || solid[x + 1, z];
                    }
                    for (var x = 0; x < w; x++)
                    {
                        for (var z = 1; z < h; z++) down[x, z] = down[x, z - 1] || solid[x, z - 1];
                        for (var z = h - 2; z >= 0; z--) up[x, z] = up[x, z + 1] || solid[x, z + 1];
                    }
                    for (var x = 0; x < w; x++)
                        for (var z = 0; z < h; z++)
                            if (!solid[x, z] && left[x, z] && right[x, z] && down[x, z] && up[x, z]) { solid[x, z] = true; changed = true; }
                }

            // Merge: take the first free cell, grow right, then grow down while the whole row fits.
            var holder = new GameObject("Colliders");
            holder.transform.SetParent(root.transform, false);
            var count = 0;
            for (var z = 0; z < h; z++)
                for (var x = 0; x < w; x++)
                {
                    if (!solid[x, z]) continue;
                    var x1 = x; while (x1 + 1 < w && solid[x1 + 1, z]) x1++;
                    var z1 = z;
                    while (z1 + 1 < h && Enumerable.Range(x, x1 - x + 1).All(i => solid[i, z1 + 1])) z1++;
                    for (var i = x; i <= x1; i++) for (var j = z; j <= z1; j++) solid[i, j] = false;
                    var box = holder.AddComponent<BoxCollider>();
                    var min = new Vector2((x + x0) * cell, (z + z0) * cell);
                    var max = new Vector2((x1 + 1 + x0) * cell, (z1 + 1 + z0) * cell);
                    box.center = new Vector3((min.x + max.x) * 0.5f, height * 0.5f, (min.y + max.y) * 0.5f);
                    box.size = new Vector3(max.x - min.x, height, max.y - min.y);
                    count++;
                }
            return count;
        }
    }
}
