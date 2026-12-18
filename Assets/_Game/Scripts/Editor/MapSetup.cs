using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// The gameplay map: a seafront town built from the Synty POLYGON Palm City pack.
    /// MainSceneSetup calls <see cref="BuildMap"/> to put it in Main.unity, then adds the warm-up
    /// pen, bakes the NavMesh and adds the network objects.
    ///
    /// The map is 200 m square (PlayArea.ArenaHalfExtent = 100, which Half below must equal), +Z
    /// north, the game camera looking north. One asphalt plane lies under everything and the land
    /// is raised boxes on top of it, so the roads are simply the gaps in the land:
    ///   - Main Street (east-west) and Palm Avenue (north-south) cross near the middle; North,
    ///     South and West Street make a ring with Ocean Drive, which runs along the beach;
    ///   - east of Ocean Drive: promenade, beach, a pier, and the sea, which is the boundary there;
    ///   - inside the ring: shops and a car park (north-east), the fountain plaza with the
    ///     restaurant and the diner (north-west), the car yard and a parking lot (south-west),
    ///     the park with its courts (south-east);
    ///   - outside it: restaurant terrace, shops and car parks to the north and south, hedged
    ///     gardens to the west;
    ///   - beyond the fence: apartment towers, a Ferris wheel, the skyline and palms.
    /// Buildings are the pack's Demo scene buildings baked by <see cref="MapAssets"/> (solid: no
    /// interiors). Only low ones stand inside the fence: the camera looks north from above, so a
    /// tall building hides whoever is behind it. Tall palms follow the same rule. Roads, land and
    /// markings are flat boxes and quads in solid colours matched to the pack.
    ///
    ///   unity command script eval 'Game.Editor.MainSceneSetup.RebuildWorld();'
    ///   unity command script eval 'return Game.Editor.MapSetup.RenderPreviews();'
    /// </summary>
    public static class MapSetup
    {
        private const string PalmFolder = "Assets/Synty/PolygonPalmCity/Prefabs/";
        private const string GenericFolder = "Assets/Synty/PolygonGeneric/Prefabs/";
        private const string PalmMaterials = "Assets/Synty/PolygonPalmCity/Materials/";
        private const string MaterialFolder = "Assets/_Game/Art/Materials/Map";
        private const string SkyboxPath = "Assets/Fantasy Skybox FREE/Cubemaps/Classic/FS000_Day_05.mat"; // as the menu

        private const float Half = Game.Shared.PlayArea.ArenaHalfExtent; // the playable square: 200 m a side
        private const float Outer = 420f;    // how far the land goes on past it
        private const float Wooded = 150f;   // palms are scattered out to here
        private const float Kerb = 0.1f;     // land sits this far above the asphalt: the height of the pack's kerb
        private const float Pavement = 2.5f; // one pavement tile
        private const float Promenade = 67.5f; // x: Ocean Drive's far pavement ends, the promenade starts
        private const float Sand = 72.5f;     // x: the beach starts
        private const float Shore = 87.5f;    // x: the sea starts; nobody gets past this line except on the pier
        private const float PierEnd = 97.5f;
        private const float PierHalf = 2.5f;

        /// <summary>Open road at the central crossroads: where the NavMesh checks and spawn snapping start from.</summary>
        public static readonly Vector3 Crossroads = new(6f, 0f, 0f);
        /// <summary>A point in the sea that must never be walkable.</summary>
        public static readonly Vector3 SeaProbe = new(94f, 0f, 30f);

        private static readonly List<Rect> Occupied = new(); // x/z rectangles the scatter keeps out of
        private static Transform _group;
        private static System.Random _rng;

        /// <summary>Skybox, ambient and the sun for the open scene: the menu's warm afternoon, without its haze.</summary>
        public static void ApplyLighting()
        {
            var sky = AssetDatabase.LoadAssetAtPath<Material>(SkyboxPath);
            if (sky != null) RenderSettings.skybox = sky;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.76f, 0.95f);
            RenderSettings.ambientEquatorColor = new Color(0.74f, 0.70f, 0.66f);
            RenderSettings.ambientGroundColor = new Color(0.50f, 0.43f, 0.36f);
            RenderSettings.fog = false;

            var light = Object.FindAnyObjectByType<Light>();
            if (light == null) return;
            // From behind the game camera's left shoulder: the faces the player sees are lit.
            light.transform.rotation = Quaternion.Euler(52f, 32f, 0f);
            light.color = new Color(1f, 0.95f, 0.84f);
            light.intensity = 1.25f;
            light.shadows = LightShadows.Soft;
            RenderSettings.sun = light;
        }

        /// <summary>
        /// Builds the whole map under <paramref name="parent"/> in the open scene and returns its
        /// root. The root is lowered by the kerb height, so the land's surface is y = 0 (where
        /// spawn points and the pen are) and the asphalt lies 12 cm below it.
        /// <paramref name="keepClear"/>: x/z rectangles the scatter and palm belt stay out of.
        /// </summary>
        public static Transform BuildMap(Transform parent, params Rect[] keepClear)
        {
            if (!MapAssets.AllPresent) MapAssets.ImportAll();
            MainSceneSetup.EnsureFolder(MaterialFolder);
            RemoveOldMaterials();
            Occupied.Clear();
            Occupied.AddRange(keepClear);
            _rng = new System.Random(77);

            var map = new GameObject("Map").transform;
            map.SetParent(parent, false);
            BuildGround(map);
            BuildCarParks(map);
            BuildCrossroads(map);
            BuildShops(map);
            BuildPlaza(map);
            BuildCarYard(map);
            BuildPark(map);
            BuildNorth(map);
            BuildSouth(map);
            BuildWest(map);
            BuildBeach(map);
            BuildStreets(map);
            BuildEdge(map);
            BuildScatter(map);
            BuildDetail(map);

            foreach (var t in map.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = true;
            map.position = new Vector3(0f, -Kerb, 0f);
            Debug.Log($"[Setup] Map: {map.GetComponentsInChildren<Renderer>().Length} renderers, {map.GetComponentsInChildren<Collider>().Count(c => c.enabled)} colliders.");
            return map;
        }

        /// <summary>A square of the boundary's fence, standing on y = 0, with solid walls behind it (the warm-up pen).</summary>
        public static void FenceSquare(Transform parent, Vector3 centre, float half)
        {
            _group = parent;
            var pieces = Mathf.RoundToInt(half * 2f / FencePiece);
            FenceSide(centre.x - half, centre.z - half, new Vector2(1, 0), 180f, pieces, 0f);
            FenceSide(centre.x + half, centre.z - half, new Vector2(0, 1), 90f, pieces, 0f);
            FenceSide(centre.x + half, centre.z + half, new Vector2(-1, 0), 0f, pieces, 0f);
            FenceSide(centre.x - half, centre.z + half, new Vector2(0, -1), 270f, pieces, 0f);
            Wall("PenWall", centre.x - half, centre.z - half - 0.25f, centre.x + half, centre.z - half + 0.25f, 0f);
            Wall("PenWall", centre.x - half, centre.z + half - 0.25f, centre.x + half, centre.z + half + 0.25f, 0f);
            Wall("PenWall", centre.x - half - 0.25f, centre.z - half, centre.x - half + 0.25f, centre.z + half, 0f);
            Wall("PenWall", centre.x + half - 0.25f, centre.z - half, centre.x + half + 0.25f, centre.z + half, 0f);
        }

        private const float FencePiece = 2.5f;

        /// <summary>A run of fence panels with posts. They are only for show: <see cref="Wall"/> does the blocking.</summary>
        private static void FenceSide(float x, float z, Vector2 step, float yaw, int pieces, float y)
        {
            for (var i = 0; i < pieces; i++)
            {
                var px = x + step.x * FencePiece * i; var pz = z + step.y * FencePiece * i;
                // The panel hangs 20 cm above its pivot; its body runs along local -X.
                P("Buildings/SM_Bld_Fence_01", px, pz, yaw, 1f, y - 0.2f, false, solid: false);
                P("Buildings/SM_Bld_Fence_01_Pillar_01", px, pz, yaw, 1f, y, false, solid: false);
            }
        }

        /// <summary>An invisible wall, 3 m high, that bots treat as not walkable.</summary>
        private static GameObject Wall(string name, float x0, float z0, float x1, float z1, float bottom, float height = 3f)
        {
            var wall = Box(name, x0, z0, x1, z1, bottom, bottom + height, null);
            Object.DestroyImmediate(wall.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(wall.GetComponent<MeshFilter>());
            NotWalkable(wall);
            return wall;
        }

        /// <summary>Marks an obstacle so the NavMesh bake treats it (and its top) as not walkable.</summary>
        private static void NotWalkable(GameObject go)
        {
            var modifier = go.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
            modifier.overrideArea = true;
            modifier.area = 1; // built-in "Not Walkable"
        }

        /// <summary>The follow camera's framing (FollowCamera: pitch 58, 22 m back) on a point of the map.</summary>
        private static void PlaceGameCamera(Camera camera, Vector3 target)
        {
            var rotation = Quaternion.Euler(58f, 0f, 0f);
            camera.transform.SetPositionAndRotation(target - rotation * Vector3.forward * 22f, rotation);
        }

        // ---- Materials -------------------------------------------------------------------------

        private static Material Solid(string name, Color color, float smoothness = 0.1f)
        {
            var path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetTexture("_BaseMap", null);
            mat.SetFloat("_Smoothness", smoothness);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        /// <summary>Solid colours the Battle Royale town used and this map does not.</summary>
        private static void RemoveOldMaterials()
        {
            foreach (var name in new[] { "MapDirt", "MapTrack", "MapConcrete", "MapGlass", "MapTuft", "MapTuftDry", "MapScorch", "MapPlaza", "MapSand", "MapGrass", "MapWater", "MapShallows" })
                AssetDatabase.DeleteAsset($"{MaterialFolder}/{name}.mat");
            foreach (var guid in AssetDatabase.FindAssets("MapField", new[] { MaterialFolder }))
                AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
        }

        // ---- Placing things --------------------------------------------------------------------

        private static Transform Group(Transform map, string name)
        {
            _group = new GameObject(name).transform;
            _group.SetParent(map, false);
            return _group;
        }

        private static float Next(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
        private static T Pick<T>(params T[] options) => options[_rng.Next(options.Length)];

        private static void Keep(float x0, float z0, float x1, float z1) =>
            Occupied.Add(Rect.MinMaxRect(Mathf.Min(x0, x1), Mathf.Min(z0, z1), Mathf.Max(x0, x1), Mathf.Max(z0, z1)));

        private static bool Free(float x, float z, float margin = 0f) =>
            !Occupied.Any(r => x > r.xMin - margin && x < r.xMax + margin && z > r.yMin - margin && z < r.yMax + margin);

        /// <summary>"Map_*" is a block baked by MapAssets, "Gen/*" a Polygon Generic prefab, anything else a Palm City one.</summary>
        private static GameObject Load(string path) => AssetDatabase.LoadAssetAtPath<GameObject>(
            path.StartsWith("Map_") ? $"{MapAssets.PrefabFolder}/{path}.prefab"
            : path.StartsWith("Gen/") ? GenericFolder + path.Substring(4) + ".prefab"
            : PalmFolder + path + ".prefab");

        /// <summary>
        /// A prop standing on the land. <paramref name="keepOut"/> stops the scatter growing through
        /// it; <paramref name="keep"/> (metres, half a side) replaces its outline for that, for
        /// things with a thin trunk and a wide crown. <paramref name="solid"/> false switches its
        /// colliders off (decoration you walk through).
        /// </summary>
        private static GameObject P(string path, float x, float z, float yaw = 0f, float scale = 1f, float y = Kerb, bool keepOut = true, bool solid = true, float keep = -1f)
        {
            var prefab = Load(path);
            if (prefab == null) { Debug.LogWarning($"[Setup] Missing prop {path}"); return null; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _group);
            go.transform.SetPositionAndRotation(new Vector3(x, y, z), Quaternion.Euler(0f, yaw, 0f));
            go.transform.localScale = Vector3.one * scale;
            var colliders = go.GetComponentsInChildren<Collider>(true);
            if (!solid) foreach (var c in colliders) c.enabled = false;
            // Bots must not path over roofs, car bonnets or through props.
            else if (colliders.Length > 0) NotWalkable(go);
            if (keepOut)
            {
                if (keep >= 0f) Keep(x - keep, z - keep, x + keep, z + keep);
                else
                {
                    var renderers = go.GetComponentsInChildren<Renderer>(true);
                    if (renderers.Length > 0)
                    {
                        var b = renderers[0].bounds;
                        foreach (var r in renderers) b.Encapsulate(r.bounds);
                        Keep(b.min.x, b.min.z, b.max.x, b.max.z);
                    }
                }
            }
            return go;
        }

        /// <summary>A prop on the asphalt instead of on the land.</summary>
        private static GameObject OnRoad(string path, float x, float z, float yaw = 0f, float scale = 1f) => P(path, x, z, yaw, scale, 0f);

        private static readonly string[] Cars =
        {
            "Sedan_01", "Sedan_01", "Sedan_01_Preset_Taxi", "Sedan_01_Preset_Police", "Pickup_01", "Suv_01", "Van_01", "Supercar_02",
        };

        /// <summary>A baked vehicle (MapAssets.Props) by its short name; its length runs along local Z.</summary>
        private static GameObject Car(string name, float x, float z, float yaw, bool onRoad = false) =>
            P("Map_Veh_" + name, x, z, yaw, 1f, onRoad ? 0f : Kerb);

        private static GameObject Building(string name, float x, float z, float yaw) => P("Map_" + name, x, z, yaw);

        /// <summary>A palm too tall to stand where it would hide players: only against buildings and outside the fence.</summary>
        private static void TallPalm(float x, float z, float scale = 1f) =>
            P("Environment/SM_Env_Tree_Palm_0" + (1 + _rng.Next(6)), x, z, Next(0f, 360f), scale * Next(0.85f, 1f), Kerb, true, true, 0.8f);

        /// <summary>A palm of about head-and-a-half height or less, safe anywhere.</summary>
        private static void SmallPalm(float x, float z) =>
            P("Environment/SM_Env_Tree_Palm_Small_0" + Pick(2, 4, 6), x, z, Next(0f, 360f), Next(0.6f, 0.8f), Kerb, true, true, 0.8f);

        private static GameObject Box(string name, float x0, float z0, float x1, float z1, float bottom, float top, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(_group, false);
            go.transform.position = new Vector3((x0 + x1) * 0.5f, (bottom + top) * 0.5f, (z0 + z1) * 0.5f);
            go.transform.localScale = new Vector3(Mathf.Abs(x1 - x0), top - bottom, Mathf.Abs(z1 - z0));
            if (mat != null) go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        /// <summary>A flat, shadowless rectangle lying at height y (markings, car parks, paths).</summary>
        private static GameObject Flat(string name, float x0, float z0, float x1, float z1, float y, Material mat, float yaw = 0f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(_group, false);
            go.transform.SetPositionAndRotation(new Vector3((x0 + x1) * 0.5f, y, (z0 + z1) * 0.5f), Quaternion.Euler(90f, yaw, 0f));
            go.transform.localScale = new Vector3(Mathf.Abs(x1 - x0), Mathf.Abs(z1 - z0), 1f);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go;
        }

        private enum Dir { East, North, West, South }

        /// <summary>
        /// A run of 2.5 m pieces (pivot at one end, body along local -X) from a start point.
        /// Pattern letters pick the piece: H tall hedge, W low wall, space = a gap.
        /// </summary>
        private static void Run(float x, float z, Dir dir, string pattern)
        {
            var step = dir switch { Dir.East => new Vector2(1, 0), Dir.North => new Vector2(0, 1), Dir.West => new Vector2(-1, 0), _ => new Vector2(0, -1) };
            var yaw = dir switch { Dir.East => 180f, Dir.North => 90f, Dir.West => 0f, _ => 270f };
            for (var i = 0; i < pattern.Length; i++)
            {
                var px = x + step.x * 2.5f * i;
                var pz = z + step.y * 2.5f * i;
                var piece = pattern[i] switch
                {
                    'H' => "Environment/SM_Env_Hedge_04",
                    'W' => "Buildings/SM_Bld_Wall_Retaining_01",
                    _ => null,
                };
                if (piece == null) continue;
                P(piece, px, pz, yaw);
                if (pattern[i] != 'W') continue;
                if (i == 0 || pattern[i - 1] != 'W') P("Buildings/SM_Bld_Wall_Retaining_Pillar_01", px, pz, yaw);
                if (i == pattern.Length - 1 || pattern[i + 1] != 'W')
                    P("Buildings/SM_Bld_Wall_Retaining_Pillar_01", px + step.x * 2.5f, pz + step.y * 2.5f, yaw);
            }
        }

        /// <summary>A cafe table under an umbrella with a few chairs.</summary>
        private static void CafeTable(float x, float z)
        {
            P("Props/SM_Prop_Umbrella_0" + (1 + _rng.Next(3)), x, z, Next(0f, 360f));
            var a = Next(0f, 360f);
            for (var i = 0; i < 3; i++)
            {
                var r = (a + i * 120f) * Mathf.Deg2Rad;
                P("Props/SM_Prop_Chair_0" + (1 + _rng.Next(4)), x + Mathf.Cos(r) * 1.3f, z + Mathf.Sin(r) * 1.3f, 270f - (a + i * 120f), 1f, Kerb, true, false);
            }
        }

        // ---- Ground, roads and sea --------------------------------------------------------------

        private static Material _pavement, _plaza, _grass, _sand, _white;

        private readonly struct Road
        {
            public readonly Rect Area;
            public Road(float x0, float z0, float x1, float z1) { Area = Rect.MinMaxRect(x0, z0, x1, z1); }
            public bool AlongX => Area.width > Area.height;
        }

        // Every road is 10 m wide (the pack's two-lane road piece) with a 2.5 m pavement on both
        // sides (one pavement tile). All edges sit on the 2.5 m tile grid, road ends on the 5 m one.
        private static readonly Road[] Roads =
        {
            new(-Outer, -5f, 65f, 5f),            // Main Street, west edge to the seafront
            new(0f, -Outer, 10f, Outer),          // Palm Avenue, north-south
            new(55f, -Outer, 65f, Outer),         // Ocean Drive, along the beach
            new(-75f, 45f, 55f, 55f),             // North Street
            new(-75f, -55f, 55f, -45f),           // South Street
            new(-75f, -55f, -65f, 55f),           // West Street
        };

        private static Rect R(float x0, float z0, float x1, float z1) => Rect.MinMaxRect(x0, z0, x1, z1);

        private static readonly Rect ParkLawn = R(12.5f, -42.5f, 52.5f, -7.5f);
        /// <summary>Paving inside the park's lawn: the two paths and the pavilion's floor.</summary>
        private static readonly Rect[] ParkPaving = { R(12.5f, -27.5f, 52.5f, -22.5f), R(32.5f, -42.5f, 37.5f, -7.5f), R(27.5f, -32.5f, 42.5f, -17.5f) };
        /// <summary>Asphalt car parks (sides are multiples of 5 m) and how full each is.</summary>
        private static readonly (Rect Area, float Filled)[] CarParks =
        {
            (R(15f, 20f, 35f, 35f), 0.45f),          // behind the Main Street shops
            (R(-60f, -25f, -30f, -10f), 0.5f),       // beside the car yard
            (R(-22.5f, 60f, -2.5f, 80f), 0.5f),      // north of North Street
            (R(12.5f, -75f, 52.5f, -60f), 0.5f),     // beach car park, two rows deep
            (R(12.5f, -95f, 52.5f, -80f), 0.4f),
        };

        private static bool Inside(Rect r, float x, float z, float grow = 0f) =>
            x > r.xMin - grow && x < r.xMax + grow && z > r.yMin - grow && z < r.yMax + grow;

        private static bool IsRoad(float x, float z) => Roads.Any(r => Inside(r.Area, x, z));
        private static bool OnRoadOrPavement(float x, float z) => Roads.Any(r => Inside(r.Area, x, z, Pavement));

        private enum Ground { None, Pavement, Plaza, Grass, Sand }

        /// <summary>What the land is made of at a point (roads and their pavements aside).</summary>
        private static Ground GroundAt(float x, float z)
        {
            if (x > Shore) return Ground.None;
            if (x > Sand) return Ground.Sand;
            if (x > Promenade) return Ground.Plaza;
            if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) > Half) return Ground.Grass; // beyond the fence
            if (x < -77.5f) return Ground.Grass;                                   // the gardens in the west
            if (ParkPaving.Any(r => Inside(r, x, z))) return Ground.Plaza;
            if (Inside(ParkLawn, x, z)) return Ground.Grass;                       // the park
            if (z > 57.5f && x < -52.5f) return Ground.Grass;
            if (z < -57.5f && x < -20f) return Ground.Grass;
            return Ground.Plaza;
        }

        /// <summary>Roads, sea, pavements, then everything else.</summary>
        private static Ground Kind(float x, float z)
        {
            if (IsRoad(x, z) || x > Shore) return Ground.None;
            return OnRoadOrPavement(x, z) ? Ground.Pavement : GroundAt(x, z);
        }

        private static void BuildGround(Transform map)
        {
            Group(map, "Ground");
            var asphalt = Solid("MapAsphalt", new Color(0.35f, 0.35f, 0.39f));
            _pavement = Solid("MapPavement", new Color(0.74f, 0.69f, 0.66f));
            _plaza = _pavement;
            _white = Solid("MapRoadPaint", new Color(0.90f, 0.90f, 0.86f));
            // Lawn, sand and sea use the pack's own tiling materials.
            _grass = AssetDatabase.LoadAssetAtPath<Material>(PalmMaterials + "Env/Grass_Triplanar_01.mat") ?? Solid("MapGrass", new Color(0.42f, 0.64f, 0.30f));
            _sand = AssetDatabase.LoadAssetAtPath<Material>(PalmMaterials + "Env/Sand_01.mat") ?? Solid("MapSand", new Color(0.94f, 0.85f, 0.63f));
            var water = AssetDatabase.LoadAssetAtPath<Material>("Assets/Synty/PNB_Core/Materials/Water_Mat_Basic.mat") ?? Solid("MapWater", new Color(0.13f, 0.62f, 0.74f), 0.85f);

            var plane = GameObject.CreatePrimitive(PrimitiveType.Plane);
            plane.name = "Asphalt";
            plane.transform.SetParent(_group, false);
            // The asphalt stops at the shore: the pack's water is see-through and shades by depth,
            // so the sea needs a real bed, sloping away from the beach.
            plane.transform.position = new Vector3((Shore - Outer) * 0.5f, 0f, 0f);
            plane.transform.localScale = new Vector3((Shore + Outer) * 0.1f, 1f, Outer * 0.2f);
            plane.GetComponent<Renderer>().sharedMaterial = asphalt;
            const float slope = 45f, depth = 18f;
            var shelf = Box("SeaShelf", Shore - 1f, -Outer, Shore + slope, Outer, -0.5f, 0f, _sand);
            Object.DestroyImmediate(shelf.GetComponent<Collider>());
            shelf.transform.position = new Vector3(Shore + slope * 0.5f - 0.5f, -depth * 0.5f - 0.3f, 0f);
            shelf.transform.rotation = Quaternion.Euler(0f, 0f, -Mathf.Atan2(depth, slope) * Mathf.Rad2Deg);
            var bed = Box("SeaBed", Shore + slope - 2f, -Outer, Outer * 2f, Outer, -depth - 1f, -depth, _sand);
            Object.DestroyImmediate(bed.GetComponent<Collider>());
            Flat("Sea", Shore - 0.5f, -Outer, Outer * 2f, Outer, 0.01f, water);

            // Land is whatever is not road or sea: cut the plane into a grid on every edge that
            // matters, give each cell a material, and merge runs of the same material into boxes.
            // The boxes are what people stand on. Where the land is paved, the pack's pavement
            // tiles lie 4 mm above them and are what is seen; lawn and sand are the boxes themselves.
            var xs = new SortedSet<float> { -Outer, Outer, -Half, Half, -77.5f, -52.5f, -20f, ParkLawn.xMin, ParkLawn.xMax, Promenade, Sand, Shore };
            var zs = new SortedSet<float> { -Outer, Outer, -Half, Half, 57.5f, -57.5f, ParkLawn.yMin, ParkLawn.yMax };
            foreach (var r in ParkPaving) { xs.Add(r.xMin); xs.Add(r.xMax); zs.Add(r.yMin); zs.Add(r.yMax); }
            foreach (var r in Roads)
                foreach (var g in new[] { 0f, Pavement })
                {
                    xs.Add(Mathf.Clamp(r.Area.xMin - g, -Outer, Outer)); xs.Add(Mathf.Clamp(r.Area.xMax + g, -Outer, Outer));
                    zs.Add(Mathf.Clamp(r.Area.yMin - g, -Outer, Outer)); zs.Add(Mathf.Clamp(r.Area.yMax + g, -Outer, Outer));
                }
            var xl = xs.ToList(); var zl = zs.ToList();
            var mats = new Dictionary<Ground, Material> { { Ground.Pavement, _pavement }, { Ground.Plaza, _plaza }, { Ground.Grass, _grass }, { Ground.Sand, _sand } };
            for (var zi = 0; zi + 1 < zl.Count; zi++)
            {
                var z0 = zl[zi]; var z1 = zl[zi + 1]; var zc = (z0 + z1) * 0.5f;
                var start = 0;
                while (start + 1 < xl.Count)
                {
                    var kind = Kind((xl[start] + xl[start + 1]) * 0.5f, zc);
                    var end = start + 1;
                    while (end + 1 < xl.Count && Kind((xl[end] + xl[end + 1]) * 0.5f, zc) == kind) end++;
                    if (kind != Ground.None) Box("Land", xl[start], z0, xl[end], z1, -0.3f, Kerb - 0.004f, mats[kind]);
                    start = end;
                }
            }
            foreach (var r in Roads) Keep(r.Area.xMin - Pavement, r.Area.yMin - Pavement, r.Area.xMax + Pavement, r.Area.yMax + Pavement);
            Keep(Shore - 0.5f, -Outer, Outer, Outer);

            BuildTiles(map);

            // The sea is drawn flat, so something has to stop people wading in: invisible blocks
            // over the water on both sides of the pier and off its end, waist high so shots cross.
            Group(map, "SeaBlocks");
            Wall("SeaBlock", Shore + 0.2f, -Half - 4f, Half + 4f, -PierHalf, -6f, 7f);
            Wall("SeaBlock", Shore + 0.2f, PierHalf, Half + 4f, Half + 4f, -6f, 7f);
            Wall("SeaBlock", PierEnd, -PierHalf, Half + 4f, PierHalf, -6f, 7f);
        }

        /// <summary>
        /// A ground tile from the packs: footprint x from -sx to 0 and z from 0 to sz in its own
        /// space (pivot on a corner), placed by the middle of the cell it covers and turned about it.
        /// </summary>
        private static void Tile(string path, float cx, float cz, float yaw, float y, float sx, float sz)
        {
            var prefab = Load(path);
            if (prefab == null) { Debug.LogWarning($"[Setup] Missing tile {path}"); return; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _group);
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.SetPositionAndRotation(new Vector3(cx, y, cz) - rotation * new Vector3(-sx * 0.5f, 0f, sz * 0.5f), rotation);
        }

        /// <summary>
        /// The visible ground of the town, laid from the packs' pieces on a 2.5 m grid and then
        /// merged into a few meshes per 25 m square (MapAssets.BakeChunks): road pieces with
        /// their lane markings, plain asphalt and zebra crossings at junctions, kerbed pavement
        /// round every block, pavement tiles over the rest of the paved land, asphalt car parks.
        /// </summary>
        private static void BuildTiles(Transform map)
        {
            var tiles = Group(map, "GroundTiles");
            const float t = 2.5f, extent = 125f, roadY = 0.004f;

            // Roads, in 5 m lengths.
            var plain = new HashSet<(int, int)>();
            void Asphalt(float cx, float cz)
            {
                if (plain.Add((Mathf.RoundToInt(cx * 2f), Mathf.RoundToInt(cz * 2f)))) Tile("Gen/Environment/SM_Gen_Env_Road_Small_03", cx, cz, 0f, roadY, 5f, 5f);
            }
            foreach (var r in Roads)
            {
                var others = Roads.Where(o => !o.Area.Equals(r.Area)).ToArray();
                var from = Mathf.Max(r.AlongX ? r.Area.xMin : r.Area.yMin, -extent);
                var to = Mathf.Min(r.AlongX ? r.Area.xMax : r.Area.yMax, extent);
                var mid = r.AlongX ? r.Area.center.y : r.Area.center.x;
                for (var d = from; d + 5f <= to + 0.01f; d += 5f)
                {
                    var m = d + 2.5f;
                    Vector2 At(float along, float across) => r.AlongX ? new Vector2(along, across) : new Vector2(across, along);
                    bool Junction(float along) { var p = At(along, mid); return others.Any(o => Inside(o.Area, p.x, p.y)); }
                    var a = At(m, mid - 2.5f); var b = At(m, mid + 2.5f);
                    if (Junction(m)) { Asphalt(a.x, a.y); Asphalt(b.x, b.y); }
                    else if ((Junction(m - 5f) || Junction(m + 5f)) && Mathf.Abs(a.x) < Half - 3f && Mathf.Abs(a.y) < Half - 3f)
                    {
                        Tile("Gen/Environment/SM_Gen_Env_Road_Crossing_01", a.x, a.y, r.AlongX ? 0f : 90f, roadY, 5f, 5f);
                        Tile("Gen/Environment/SM_Gen_Env_Road_Crossing_01", b.x, b.y, r.AlongX ? 0f : 90f, roadY, 5f, 5f);
                    }
                    else
                    {
                        var c = At(m, mid);
                        Tile("Gen/Environment/SM_Gen_Env_Road_Half_01", c.x, c.y, r.AlongX ? 0f : 90f, roadY, 5f, 10f);
                    }
                }
            }

            // Car parks: plain asphalt level with the pavement, bays painted on it.
            foreach (var (area, _) in CarParks)
            {
                for (var x = area.xMin; x < area.xMax - 0.01f; x += 5f)
                    for (var z = area.yMin; z < area.yMax - 0.01f; z += 5f)
                        Tile("Gen/Environment/SM_Gen_Env_Road_Small_03", x + 2.5f, z + 2.5f, 0f, Kerb, 5f, 5f);
                Keep(area.xMin, area.yMin, area.xMax, area.yMax);
            }

            // Pavement: a kerbed edge wherever a tile touches a road, plain tiles elsewhere.
            for (var x = -extent; x < Sand - 0.01f; x += t)
                for (var z = -extent; z < extent - 0.01f; z += t)
                {
                    var cx = x + t * 0.5f; var cz = z + t * 0.5f;
                    var kind = Kind(cx, cz);
                    if (kind != Ground.Pavement && kind != Ground.Plaza) continue;
                    if (CarParks.Any(p => Inside(p.Area, cx, cz))) continue;
                    bool n = IsRoad(cx, cz + t), e = IsRoad(cx + t, cz), s = IsRoad(cx, cz - t), w = IsRoad(cx - t, cz);
                    var count = (n ? 1 : 0) + (e ? 1 : 0) + (s ? 1 : 0) + (w ? 1 : 0);
                    const string folder = "Environment/SM_Env_Sidewalk_";
                    if (count >= 2) Tile(folder + "Corner_01", cx, cz, w && n ? 0f : n && e ? 90f : e && s ? 180f : 270f, Kerb, t, t);
                    else if (count == 1) Tile(folder + "Edge_01", cx, cz, n ? 0f : e ? 90f : s ? 180f : 270f, Kerb, t, t);
                    else if (IsRoad(cx - t, cz + t)) Tile(folder + "Corner_02", cx, cz, 0f, Kerb, t, t);
                    else if (IsRoad(cx + t, cz + t)) Tile(folder + "Corner_02", cx, cz, 90f, Kerb, t, t);
                    else if (IsRoad(cx + t, cz - t)) Tile(folder + "Corner_02", cx, cz, 180f, Kerb, t, t);
                    else if (IsRoad(cx - t, cz - t)) Tile(folder + "Corner_02", cx, cz, 270f, Kerb, t, t);
                    else Tile(folder + "01", cx, cz, Pick(0f, 90f, 180f, 270f), Kerb, t, t);
                }

            MapAssets.BakeChunks(tiles, "Ground_Tiles", 25f);

            Group(map, "RoadPaint");
            foreach (var (area, _) in CarParks)
            {
                const float bay = 2.9f, depth = 5.4f;
                var count = Mathf.FloorToInt((area.width - 0.4f) / bay);
                var start = area.center.x - count * bay * 0.5f;
                foreach (var north in new[] { true, false })
                {
                    var edge = north ? area.yMax : area.yMin;
                    var inner = north ? area.yMax - depth : area.yMin + depth;
                    for (var i = 0; i <= count; i++)
                        Flat("Bay", start + i * bay - 0.07f, Mathf.Min(edge, inner), start + i * bay + 0.07f, Mathf.Max(edge, inner), Kerb + 0.012f, _white);
                }
            }
        }

        /// <summary>Cars in some of the bays of every car park (the bays are laid out in BuildTiles).</summary>
        private static void BuildCarParks(Transform map)
        {
            Group(map, "CarParks");
            foreach (var (area, filled) in CarParks)
            {
                const float bay = 2.9f, depth = 5.4f;
                var count = Mathf.FloorToInt((area.width - 0.4f) / bay);
                var start = area.center.x - count * bay * 0.5f;
                foreach (var north in new[] { true, false })
                    for (var i = 0; i < count; i++)
                        if (_rng.NextDouble() < filled)
                            Car(Pick(Cars), start + (i + 0.5f) * bay, (north ? area.yMax - depth * 0.5f : area.yMin + depth * 0.5f) + Next(-0.3f, 0.3f), (north ? 0f : 180f) + Next(-4f, 4f));
                // A ticket machine and a charger by the entrance, a trolley's worth of litter.
                P("Props/SM_Prop_Parking_Console_02", area.xMin + 0.8f, area.center.y, 90f);
                P("Props/SM_Prop_EV_Charger_01", area.xMax - 0.8f, area.center.y + 1.5f, 270f);
            }
        }

        // ---- The crossroads: cover in the open --------------------------------------------------

        private static void BuildCrossroads(Transform map)
        {
            Group(map, "Crossroads");
            // A pile-up in the junction, and a police car across Main Street on either side.
            Car("Sedan_01_Preset_Taxi", 3.6f, -1.6f, 62f, true);
            Car("Van_01", 7.8f, 2f, 118f, true);
            Car("Sedan_01_Preset_Police", -13f, 0.8f, 20f, true);
            Car("Sedan_01_Preset_Police", 24f, -1f, 165f, true);
            Car("Pickup_01", 6.4f, 18f, 8f, true);
            Car("Suv_01", 3.6f, -20f, 196f, true);
            Car("Hot_Dog_Cart_01", -9f, 10.5f, 90f);
            // Water-filled barriers and cones round it.
            OnRoad("Props/SM_Prop_Barrier_02", -19f, -2.2f, 96f);
            OnRoad("Props/SM_Prop_Barrier_02", -19.4f, 2.6f, 84f);
            OnRoad("Props/SM_Prop_Barrier_02", 30f, 2.4f, 92f);
            OnRoad("Props/SM_Prop_Barrier_02", 30.4f, -2.4f, 80f);
            OnRoad("Props/SM_Prop_Barrier_02", 2.6f, 27f, 6f);
            OnRoad("Props/SM_Prop_Barrier_02", 7.6f, -29f, -8f);
            OnRoad("Props/SM_Prop_Barrier_01", 0.6f, 3.2f, 0f);
            OnRoad("Props/SM_Prop_Barrier_01", 9.6f, -3.2f, 0f);
            foreach (var (x, z) in new[] { (-16f, 0.4f), (-15.2f, -3.2f), (27f, 0.6f), (26.4f, 3.4f), (2f, 23f), (8f, -25f), (6.6f, -4.6f), (1.6f, 0.6f) })
                OnRoad("Props/SM_Prop_Cone_0" + (1 + _rng.Next(2)), x, z, Next(0f, 360f));
            // Planters on the corners: low cover you can shoot over.
            P("Props/SM_Prop_Planter_04", -3.6f, 6.3f, 0f, 1.3f);
            P("Props/SM_Prop_Planter_04", 13.6f, 6.3f, 0f, 1.3f);
            P("Props/SM_Prop_Planter_04", -3.6f, -6.3f, 0f, 1.3f);
            P("Props/SM_Prop_Planter_04", 13.6f, -6.3f, 0f, 1.3f);
            foreach (var (x, z, yaw) in new[] { (-0.8f, 5.8f, 225f), (10.8f, 5.8f, 135f), (-0.8f, -5.8f, 315f), (10.8f, -5.8f, 45f) })
                P("Props/SM_Prop_Traffic_Light_01", x, z, yaw);
        }

        // ---- North-east block: shops on Main Street, car park, gym, court -----------------------

        private static void BuildShops(Transform map)
        {
            Group(map, "Shops");
            // Shop fronts face south on to Main Street, which is the side the camera sees.
            Building("Store_02", 26f, 13f, 180f);
            Building("Store_01", 45f, 12.5f, 180f);
            TallPalm(13.6f, 6.6f); TallPalm(38f, 6.6f); TallPalm(52f, 6.6f);
            // Behind them: the car park off Palm Avenue, the open-air gym, a basketball court.
            Building("Gym", 44.5f, 29.5f, 0f);
            // Turned a quarter: the court's length runs east-west here (x 15 to 30, z 35 to 42.5).
            P("Environment/SM_Env_Court_BasketBall_01", 30f, 42.5f, 270f, 1f, Kerb + 0.03f, false);
            Keep(15f, 35f, 30f, 42.5f);
            P("Props/SM_Prop_Basketball_Hoop_01", 15.6f, 38.75f, 90f);
            P("Props/SM_Prop_Basketball_Hoop_01", 29.4f, 38.75f, 270f);
            Run(35.6f, 20f, Dir.North, "WW  WW");
            Run(31f, 36f, Dir.North, "HH");
            P("Props/SM_Prop_Powerbox_01", 38f, 18.5f, 0f);
            P("Props/SM_Prop_Trash_Bin_01", 14f, 18.4f, 0f);
            P("Props/SM_Prop_Trash_Bin_02", 15.1f, 18.4f, 0f);
            P("Props/SM_Prop_Bench_Seat_02", 33.5f, 41.6f, 180f);
            P("Props/SM_Prop_Bike_Stand_02", 39f, 20.4f, 0f);
            Car("Moped_01", 40.6f, 20.2f, 20f);
            P("Props/SM_Prop_ATM_01", 36.6f, 8.4f, 180f);
            P("Props/SM_Prop_Newspaper_Stand_01", 14.2f, 8.6f, 180f);
            SmallPalm(51f, 40.5f); SmallPalm(13.6f, 41f);
        }

        // ---- North-west block: the fountain plaza, restaurant, diner ----------------------------

        private static void BuildPlaza(Transform map)
        {
            Group(map, "Plaza");
            const float cx = -22f, cz = 20f;
            // The pack's ring of brick paving, the fountain in its middle.
            P("Environment/SM_Env_Road_Round_Preset_01", cx, cz, 0f, 1f, Kerb + 0.05f, false, false);
            P("Props/SM_Prop_Fountain_01", cx, cz, 0f, 1.6f);
            Keep(cx - 8.5f, cz - 8.5f, cx + 8.5f, cz + 8.5f);
            for (var i = 0; i < 4; i++)
            {
                var a = (45f + i * 90f) * Mathf.Deg2Rad;
                P("Props/SM_Prop_Planter_0" + (1 + i % 2), cx + Mathf.Cos(a) * 6.2f, cz + Mathf.Sin(a) * 6.2f, 0f, 1.5f);
                var b = i * 90f * Mathf.Deg2Rad;
                P("Props/SM_Prop_Bench_Seat_01", cx + Mathf.Cos(b) * 6.6f, cz + Mathf.Sin(b) * 6.6f, 90f - i * 90f);
            }
            // The restaurant closes the square to the north, its arcade looking down it.
            Building("Restaurant_01", -22f, 36f, 180f);
            TallPalm(-37f, 29.5f); TallPalm(-7f, 29.5f);
            // Cafe tables and stalls between the fountain and the street.
            CafeTable(-33f, 26f); CafeTable(-11.5f, 26.5f); CafeTable(-34f, 12f); CafeTable(-9.5f, 15f);
            Car("Juice_Cart_01", -6.5f, 21f, 250f);
            P("Props/SM_Prop_Pavilion_01", -41f, 20f, 90f);
            P("Props/SM_Prop_Shop_Stand_05", -27f, 9.5f, 0f);
            P("Props/SM_Prop_Shop_Stand_03", -17.5f, 9.2f, 0f);
            P("Props/SM_Prop_Menu_Stand_01", -22f, 28.5f, 180f);
            P("Props/SM_Prop_Sunglasses_Stand_01", -30f, 9.4f, 0f);
            Run(-47.5f, 20f, Dir.North, "HHH HHH");
            Run(-3.4f, 24f, Dir.North, "WWW");
            foreach (var (x, z) in new[] { (-12f, 8.4f), (-14.5f, 8.4f), (-32.5f, 8.4f), (-35f, 8.4f) })
                P("Props/SM_Prop_Bollard_01", x, z, 0f);

            // West of the square: the diner on the corner, the toilet block and a walled yard behind.
            Building("Diner", -53f, 14f, 180f);
            TallPalm(-61.6f, 6.6f);
            Building("Toilet", -55f, 38f, 180f);
            Run(-62.5f, 24.5f, Dir.East, "WW  WW");
            Car("Van_01", -53f, 28.5f, 80f);
            P("Props/SM_Prop_Trash_Bin_03", -61f, 22f, 0f);
            P("Props/SM_Prop_Trash_Bin_04", -59.6f, 22.1f, 0f);
            P("Props/SM_Prop_Crate_01", -48.5f, 31f, 20f, 2.2f);
            P("Props/SM_Prop_Crate_01", -49f, 32.6f, 70f, 2.2f);
            P("Props/SM_Prop_Pay_Phone_01", -44.6f, 9f, 180f);
            SmallPalm(-46f, 41f); SmallPalm(-3.6f, 41f); SmallPalm(-3.6f, 9f);
        }

        // ---- South-west block: car yard, parking lot, back-street shops -------------------------

        private static void BuildCarYard(Transform map)
        {
            Group(map, "CarYard");
            // The dealer's lot opens on to Main Street; its stock is good cover.
            Building("CarYard", -14f, -16f, 0f);
            Car("Supercar_02", -20f, -13.5f, 200f);
            Car("Supercar_02", -20.4f, -19f, 160f);
            Car("Suv_01", -14.5f, -20f, 100f);
            Car("Buggy_01", -9f, -20.5f, 60f);
            P("Props/SM_Prop_Tube_Man_01", -25.5f, -8.6f, 0f);
            Run(-62.5f, -28f, Dir.East, "HHHHH  HHHHH");

            // Two shops face South Street.
            Building("Store_01", -51f, -38.5f, 180f);
            Building("Store_03", -20f, -38.5f, 180f);
            TallPalm(-61.4f, -43.6f); TallPalm(-41f, -43.6f); TallPalm(-9f, -43.6f);
            P("Props/SM_Prop_Powerbox_01", -36f, -37f, 90f);
            P("Props/SM_Prop_Crate_01", -33.5f, -40f, 10f, 2.2f);
            P("Props/SM_Prop_Crate_01", -31.6f, -39.6f, 60f, 2.2f);
            P("Props/SM_Prop_Crate_01", -32.6f, -38f, 30f, 2.2f);
            P("Props/SM_Prop_Trash_Bin_01", -28.5f, -33f, 0f);
            P("Props/SM_Prop_RubbishPile_01", -38f, -33.5f, 40f);
            Car("Pickup_01", -6.5f, -35f, 170f);
            Run(-3.4f, -27f, Dir.South, "WW  WW");
            SmallPalm(-28f, -27f); SmallPalm(-3.6f, -41f);
        }

        // ---- South-east block: the park ---------------------------------------------------------

        private static void BuildPark(Transform map)
        {
            Group(map, "Park");
            // Two paths cross at the pavilion (the paving is in ParkPaving).
            foreach (var r in ParkPaving) Keep(r.xMin, r.yMin, r.xMax, r.yMax);
            P("Props/SM_Prop_Pavilion_01", 35f, -25f, 0f);

            // Tennis court in the south-east corner, basketball in the south-west.
            P("Environment/SM_Env_Court_Tennis_01", 51f, -41.5f, 0f, 1f, Kerb + 0.03f, false);
            Keep(43.5f, -41.5f, 51f, -29f);
            P("Props/SM_Prop_Tennis_Net_01", 47.25f, -35.25f, 0f);
            P("Environment/SM_Env_Court_BasketBall_01", 22f, -42f, 0f, 1f, Kerb + 0.03f, false);
            Keep(14.5f, -42f, 22f, -27.5f);
            P("Props/SM_Prop_Basketball_Hoop_01", 18.25f, -41.4f, 0f);
            P("Props/SM_Prop_Basketball_Hoop_01", 18.25f, -28.1f, 180f);
            Run(41.5f, -41.5f, Dir.North, "HHH");
            Run(25f, -42f, Dir.North, "HH HH");

            // North half: hedge rooms either side of the path, benches, a kiosk.
            Run(14f, -16.5f, Dir.East, "HHH  HH");
            Run(14f, -10f, Dir.East, "HH  HHH");
            Run(39f, -16.5f, Dir.East, "HH  HH");
            Run(39f, -10f, Dir.East, "HHH  H");
            P("Buildings/SM_Bld_Beach_Shop_02", 27f, -13.5f, 0f);
            P("Props/SM_Prop_Bench_Seat_02", 31.6f, -12f, 90f);
            P("Props/SM_Prop_Bench_Seat_02", 38.4f, -12f, 270f);
            P("Props/SM_Prop_Bench_Seat_02", 31.6f, -38f, 90f);
            P("Props/SM_Prop_Bench_Seat_02", 38.4f, -36f, 270f);
            P("Props/SM_Prop_Bench_Seat_03", 46f, -21.6f, 0f);
            P("Props/SM_Prop_Bench_Seat_03", 20f, -21.6f, 0f);
            P("Props/SM_Prop_Trash_Bin_02", 38.4f, -17f, 0f);
            for (var i = 0; i < 4; i++)
                P("Environment/SM_Env_Hedge_Topiary_0" + (1 + i), 44f + i * 2.4f, -13f, 0f, 1.2f);
            Car("Golf_Cart_01", 44f, -30f, 110f);
            SmallPalm(15f, -20f); SmallPalm(51f, -20f); SmallPalm(40f, -40f); SmallPalm(29f, -36f); SmallPalm(51f, -9f);
        }

        // ---- North of the ring: restaurant terrace, shops, car park -----------------------------

        private static void BuildNorth(Transform map)
        {
            Group(map, "North");
            // The big restaurant stands against the north fence with a terrace down to North Street.
            Building("Restaurant_02", -38f, 85.5f, 180f);
            Keep(-50f, 57.5f, -26f, 73f);
            CafeTable(-46f, 61f); CafeTable(-38f, 63f); CafeTable(-30f, 61f); CafeTable(-42f, 69.5f); CafeTable(-33f, 69f);
            Run(-51f, 58f, Dir.North, "WWW WW");
            Run(-25f, 58f, Dir.North, "WWW WW");
            TallPalm(-50f, 92f); TallPalm(-26f, 92f);
            Run(-22.5f, 82f, Dir.East, "HHHH");

            // East of Palm Avenue: shops facing the street, a yard behind them.
            Building("Store_02", 26f, 62.5f, 180f);
            Building("Store_03", 45.5f, 62.5f, 180f);
            TallPalm(13.6f, 56.4f); TallPalm(38.5f, 56.4f);
            Run(13f, 70f, Dir.East, "WWWW  WWWW  WWWW");
            Car("Pickup_01", 22f, 76f, 100f);
            Car("Van_01", 46f, 78f, 10f);
            P("Props/SM_Prop_Crate_01", 30f, 74f, 0f, 2.2f);
            P("Props/SM_Prop_Crate_01", 31.8f, 74.6f, 40f, 2.2f);
            P("Props/SM_Prop_Crate_01", 36f, 88f, 20f, 2.2f);
            P("Props/SM_Prop_Powerbox_01", 51.5f, 69f, 270f);
            P("Props/SM_Prop_Billboard_01", 30f, 96f, 180f);
            P("Props/SM_Prop_Shelter_02", 40f, 86f, 0f);
            P("Props/SM_Prop_RubbishPile_01", 16f, 73f, 0f);
            Run(13f, 84f, Dir.East, "HHH   HHH");
            // Their crowns hang over the fence, not the map.
            for (var x = -96f; x <= 50f; x += 15f)
            {
                var px = x + Next(-2f, 2f);
                if (!OnRoadOrPavement(px, 97f)) TallPalm(px, 97f);
            }

            // North-west lawn: hedged garden with a hot tub and loungers.
            Run(-92f, 62f, Dir.East, "HHHH  HHHH");
            Run(-92f, 86f, Dir.East, "HHHH  HHHH");
            Run(-92f, 62f, Dir.North, "HHH  HHHH");
            Run(-67f, 62f, Dir.North, "HHHH  HHH");
            P("Props/SM_Prop_Spa_01", -80f, 74f, 0f, 1.4f);
            P("Props/SM_Prop_Deck_Chair_01", -84f, 78f, 40f);
            P("Props/SM_Prop_Deck_Chair_02", -76f, 70f, 200f);
            P("Props/SM_Prop_Umbrella_02", -85.5f, 68f, 0f);
            P("Props/SM_Prop_Outdoor_Sofa_01", -74f, 80f, 220f);
            P("Props/SM_Prop_BBQ_01", -86f, 82f, 90f);
            SmallPalm(-89f, 65f); SmallPalm(-70f, 83f); SmallPalm(-60f, 61f); SmallPalm(-58f, 90f);
        }

        // ---- South of the ring: beach car park, shops, market ------------------------------------

        private static void BuildSouth(Transform map)
        {
            Group(map, "South");
            Run(13f, -77.5f, Dir.East, "HHH  HHHH  HHH");

            // West of Palm Avenue: a second diner and a shop on South Street, market stalls behind.
            Building("Store_03", -9f, -62f, 0f);
            Building("Diner", -47f, -63f, 0f);
            Keep(-40f, -92f, -4f, -72f);
            foreach (var (x, z) in new[] { (-35f, -77f), (-26f, -76f), (-16f, -77.5f), (-8f, -76f), (-31f, -87f), (-21f, -86f), (-11f, -87.5f) })
            {
                P("Props/SM_Prop_Shelter_0" + (1 + _rng.Next(2)), x, z, Pick(0f, 90f, 180f));
                P("Props/SM_Prop_Table_0" + (1 + _rng.Next(4)), x + 2.8f, z + Next(-0.6f, 0.6f), Next(0f, 360f));
                P("Props/SM_Prop_Crate_01", x - 2.6f, z + Next(-1f, 1f), Next(0f, 90f), 2f);
            }
            Car("Juice_Cart_01", -22f, -67f, 100f);
            Car("Hot_Dog_Cart_01", -30f, -94.5f, 90f);
            Run(-3.4f, -92f, Dir.North, "WWW  WWW");
            P("Props/SM_Prop_Billboard_01", -64f, -96f, 0f);
            SmallPalm(-3.6f, -70f); SmallPalm(-60f, -74f); SmallPalm(-90f, -70f); SmallPalm(-78f, -90f); SmallPalm(-50f, -80f);
            Run(-95f, -62f, Dir.East, "HHH  HHH");
        }

        // ---- West of the ring: gardens and a tennis court ---------------------------------------

        private static void BuildWest(Transform map)
        {
            Group(map, "West");
            P("Environment/SM_Env_Court_Tennis_01", -83f, 22f, 0f, 1f, Kerb + 0.03f, false);
            Keep(-90.5f, 22f, -83f, 34.5f);
            P("Props/SM_Prop_Tennis_Net_01", -86.75f, 28.25f, 0f);
            Run(-93f, 20f, Dir.East, "HH  HH");
            Run(-93f, 37f, Dir.East, "HH  HH");
            P("Props/SM_Prop_Bench_Seat_02", -81f, 28f, 270f);

            // Hedge rooms down the strip, a gap in each.
            foreach (var z in new[] { 8f, -8f, -24f, -40f })
                Run(-97f, z, Dir.East, z is -8f or -40f ? "HHH  HH" : "HH  HHH");
            Run(-87f, -24f, Dir.South, "HH HH");
            P("Props/SM_Prop_Pavilion_01", -88f, -16f, 90f);
            Car("Golf_Cart_01", -81f, -20.5f, 30f);
            Car("Golf_Cart_01", -91f, -31f, 200f);
            P("Props/SM_Prop_Spa_01", -92f, -46f, 0f, 1.4f);
            P("Props/SM_Prop_Deck_Chair_01", -88f, -44f, 300f);
            P("Props/SM_Prop_Bench_Seat_03", -80f, -34f, 90f);
            for (var i = 0; i < 5; i++)
                P("Environment/SM_Env_Hedge_Topiary_0" + (1 + i), -81f, 42f + i * 2.4f, 0f, 1.2f);
            SmallPalm(-94f, 14f); SmallPalm(-81f, 11f); SmallPalm(-93f, -18f); SmallPalm(-81f, -50f); SmallPalm(-92f, 52f);
        }

        // ---- East: promenade, beach, pier --------------------------------------------------------

        private static void BuildBeach(Transform map)
        {
            Group(map, "Beach");
            // Promenade: low palms, lamps and benches looking out to sea.
            for (var z = -90f; z <= 90f; z += 12f)
            {
                if (Mathf.Abs(z) < 7f) continue;
                SmallPalm(70f, z);
                P("Props/SM_Prop_Bench_Seat_02", 71f, z + 6f, 270f);
            }
            // Beach huts at the top of the sand.
            P("Buildings/SM_Bld_Beach_Shop_01", 78f, 22f, 90f);
            P("Buildings/SM_Bld_Beach_Shop_03", 78f, -31f, 90f);
            P("Buildings/SM_Bld_Beach_Shop_02", 78f, 68f, 90f);
            P("Buildings/SM_Bld_Beach_Shop_01", 78f, -72f, 90f);

            // Parasols and loungers in two ragged rows.
            for (var z = -92f; z <= 92f; z += 8f)
                foreach (var x in new[] { 77f, 83f })
                {
                    if (Mathf.Abs(z) < 7f || _rng.NextDouble() < 0.35) continue;
                    var px = x + Next(-1f, 1f); var pz = z + Next(-1.5f, 1.5f);
                    if (!Free(px, pz, 2f)) continue;
                    P("Props/SM_Prop_Umbrella_0" + (1 + _rng.Next(3)), px, pz, Next(0f, 360f));
                    P("Props/SM_Prop_Deck_Chair_0" + (1 + _rng.Next(2)), px + 0.9f, pz - 1.3f, 90f + Next(-20f, 20f));
                    if (_rng.Next(2) == 0) P("Props/SM_Prop_Beach_Chair_0" + (1 + _rng.Next(2)), px - 0.9f, pz - 1.3f, 90f + Next(-20f, 20f));
                }
            // Volleyball, a beach buggy, things washed up.
            P("Props/SM_Prop_VolleyBall_Net_01", 80f, 46f, 90f);
            P("Props/SM_Prop_VolleyBall_01", 81.5f, 44f, 0f, 1f, Kerb + 0.2f, false, false);
            Car("Buggy_01", 81f, -50f, 30f);
            Car("Buggy_01", 79f, 86f, 250f);
            P("Props/SM_Prop_Lifeguard_Flag_01", 85.5f, 12f, 0f);
            P("Props/SM_Prop_Lifeguard_Flag_02", 85.5f, -12f, 0f);
            foreach (var (x, z) in new[] { (85f, 30f), (84f, -22f), (85f, 58f), (84.5f, -64f), (85f, 78f), (85f, -86f) })
                P("Props/SM_Prop_Sandcastle_0" + (1 + _rng.Next(2)), x, z, Next(0f, 360f), 1.4f, Kerb, true, false);
            foreach (var (x, z) in new[] { (75f, 36f), (75f, -42f), (75.4f, 60f), (75f, -84f) })
                P("Props/SM_Prop_Surfboard_0" + (1 + _rng.Next(2)), x, z, Next(0f, 360f), 1f, Kerb, true, false);

            // The pier: a wooden deck from the sand out over the water, level with the land.
            Group(map, "Pier");
            // One plain box is the floor people walk on (deliberately not marked as an obstacle);
            // the pack's deck tiles lie on it for their planks.
            Box("PierDeck", Shore - 5f, -PierHalf, PierEnd, PierHalf, -0.4f, Kerb, Solid("MapPier", new Color(0.55f, 0.40f, 0.27f)));
            for (var x = Shore - 5f; x + 2.5f <= PierEnd + 0.01f; x += 2.5f)
                foreach (var z in new[] { -PierHalf, 0f })
                    P("Buildings/SM_Bld_Dock_Platform_0" + (1 + _rng.Next(2)), x + 2.5f, z, 0f, 1f, Kerb + 0.02f, false, false);
            Keep(Shore - 4.5f, -PierHalf, PierEnd, PierHalf);
            P("Props/SM_Prop_Pier_Lamp_01", 90f, 2.2f, 180f);
            P("Props/SM_Prop_Pier_Lamp_01", 95f, -2.2f, 0f);
            P("Props/SM_Prop_Pier_Bench_01", 93f, 2.1f, 180f);
            P("Props/SM_Prop_Crate_01", 96.4f, 1.4f, 20f, 2.2f);
            P("Props/SM_Prop_Crate_01", 96.2f, -0.2f, 70f, 2.2f);
            P("Props/SM_Prop_Arch_01", Shore - 5f, 0f, 90f);

            // Boats: moored at the pier and anchored off the beach, all out of reach.
            Group(map, "Boats");
            P("Map_Veh_Power_Boat_01", 93.5f, -6f, 90f, 1f, 0.05f, false);
            P("Map_Veh_Sailboat_01", 95f, 8f, 270f, 1f, 0.05f, false);
            P("Map_Veh_Jetski_01", 91f, 5.2f, 60f, 1f, 0.05f, false);
            P("Map_Veh_Jetski_01", 99f, 34f, 200f, 1f, 0.05f, false);
            P("Map_Veh_Sailboat_01", 104f, -44f, 20f, 1f, 0.05f, false);
            P("Map_Veh_Power_Boat_01", 101f, 66f, 140f, 1f, 0.05f, false);
            P("Map_Veh_Super_Yacht_01", 124f, 22f, 8f, 1f, 0.05f, false);
            P("Map_Veh_Sailboat_01", 118f, -84f, 300f, 1f, 0.05f, false);
            foreach (var (x, z) in new[] { (100f, -20f), (100f, 20f), (100f, -60f), (100f, 60f), (100f, -96f), (100f, 96f) })
                P("Props/SM_Prop_Buoy_0" + (1 + _rng.Next(2)), x, z, 0f, 0.7f, 0.05f, false);
        }

        // ---- Street furniture and parked cars along every road -----------------------------------

        private static void BuildStreets(Transform map)
        {
            Group(map, "Streets");
            foreach (var r in Roads)
            {
                var others = Roads.Where(o => !o.Area.Equals(r.Area)).ToArray();
                bool Junction(float x, float z, float within) => others.Any(o => Inside(o.Area, x, z, within));
                var from = Mathf.Max(r.AlongX ? r.Area.xMin : r.Area.yMin, -Half + 5f);
                var to = Mathf.Min(r.AlongX ? r.Area.xMax : r.Area.yMax, Half - 5f);
                var n = 0;
                for (var d = from + 4f; d < to; d += 9f, n++)
                {
                    // +1: the north or east pavement, -1: the south or west one.
                    var side = n % 2 == 0 ? 1 : -1;
                    var across = (r.AlongX ? (side > 0 ? r.Area.yMax : r.Area.yMin) : (side > 0 ? r.Area.xMax : r.Area.xMin)) + side * 1.25f;
                    var x = r.AlongX ? d : across; var z = r.AlongX ? across : d;
                    if (Junction(x, z, 3.5f) || Mathf.Abs(x) > Half - 3f || Mathf.Abs(z) > Half - 3f) continue;
                    // Facing the road: local +Z towards the carriageway.
                    var yaw = r.AlongX ? (side > 0 ? 180f : 0f) : (side > 0 ? 270f : 90f);
                    if (n % 2 == 0) P("Props/SM_Prop_Street_Lamp_01", x, z, yaw);
                    else
                        switch (_rng.Next(6))
                        {
                            case 0: P("Props/SM_Prop_Bench_Seat_02", x, z, yaw); break;
                            case 1: P("Props/SM_Prop_Trash_Bin_0" + (1 + _rng.Next(4)), x, z, yaw); break;
                            case 2: P("Props/SM_Prop_Planter_0" + (1 + _rng.Next(2)), x, z, 0f, 1.4f); break;
                            case 3: P("Props/SM_Prop_Fire_Hydrant_01", x, z, yaw); break;
                            case 4: P("Props/SM_Prop_Parking_Meter_01", x, z, yaw); break;
                            default: P("Props/SM_Prop_Mailbox_01", x, z, yaw); break;
                        }
                }
                // Cars left at the kerb, one side then the other.
                n = 0;
                for (var d = from + 12f; d < to - 6f; d += 15f, n++)
                {
                    if (_rng.NextDouble() < 0.4) continue;
                    var side = n % 2 == 0 ? -1 : 1;
                    var across = (r.AlongX ? (side > 0 ? r.Area.yMax : r.Area.yMin) : (side > 0 ? r.Area.xMax : r.Area.xMin)) - side * 1.4f;
                    var x = r.AlongX ? d : across; var z = r.AlongX ? across : d;
                    // Not in a junction, and not among the wrecks on the central crossroads.
                    if (Junction(x, z, 9f) || (Mathf.Abs(x - 5f) < 27f && Mathf.Abs(z) < 32f)) continue;
                    Car(Pick(Cars), x, z, (r.AlongX ? 90f : 0f) + (side > 0 ? 180f : 0f) + Next(-3f, 3f), true);
                }
            }
        }

        // ---- The edge of the map ----------------------------------------------------------------

        private static void BuildEdge(Transform map)
        {
            Group(map, "Edge");
            // Where the roads leave the square: road works.
            void Roadblock(float x, float z, bool acrossX)
            {
                var yaw = acrossX ? 90f : 0f;
                var side = acrossX ? new Vector2(0, 1) : new Vector2(1, 0);
                var inward = new Vector2(-Mathf.Sign(x) * (acrossX ? 1 : 0), -Mathf.Sign(z) * (acrossX ? 0 : 1));
                OnRoad("Props/SM_Prop_Barrier_02", x - side.x * 2.2f, z - side.y * 2.2f, yaw + 6f);
                OnRoad("Props/SM_Prop_Barrier_02", x + side.x * 2.4f, z + side.y * 2.4f, yaw - 5f);
                OnRoad("Props/SM_Prop_Cone_01", x + inward.x * 2.5f + side.x * 0.3f, z + inward.y * 2.5f + side.y * 0.3f, 30f);
                OnRoad("Props/SM_Prop_Cone_01", x + inward.x * 2.2f - side.x * 2.6f, z + inward.y * 2.2f - side.y * 2.6f, 70f);
                OnRoad("Signs/SM_Sign_Road_Closed_01", x + inward.x * 1.2f, z + inward.y * 1.2f, yaw + 90f + (acrossX ? (x < 0 ? 0f : 180f) : (z < 0 ? -90f : 90f)));
            }
            Roadblock(-Half + 4f, 0f, true);
            Roadblock(5f, Half - 4f, false); Roadblock(5f, -Half + 4f, false);
            Roadblock(60f, Half - 4f, false); Roadblock(60f, -Half + 4f, false);

            // The boundary: a fence along the north, west and south sides, running out into the
            // shallows at both ends; the sea closes the east. The panels are for show and one
            // invisible wall per side does the blocking.
            Group(map, "Fence");
            var across = Mathf.RoundToInt((Half + Shore + 5f) / FencePiece);
            float FenceY(float x, float z) => Roads.Any(r => Inside(r.Area, x, z)) || x > Shore ? 0f : Kerb;
            for (var i = 0; i < across; i++)
            {
                var x = -Half + i * FencePiece;
                FenceSide(x, -Half, new Vector2(1, 0), 180f, 1, FenceY(x + 1f, -Half));
                FenceSide(x + FencePiece, Half, new Vector2(-1, 0), 0f, 1, FenceY(x + 1f, Half));
            }
            for (var i = 0; i < Mathf.RoundToInt(Half * 2f / FencePiece); i++)
            {
                var z = Half - i * FencePiece;
                FenceSide(-Half, z, new Vector2(0, -1), 270f, 1, FenceY(-Half, z - 1f));
            }
            Wall("FenceWall", -Half - 0.5f, -Half - 0.5f, Half + 4f, -Half, 0f);
            Wall("FenceWall", -Half - 0.5f, Half, Half + 4f, Half + 0.5f, 0f);
            Wall("FenceWall", -Half - 0.5f, -Half, -Half, Half, 0f);
            Group(map, "Edge");

            // The skyline: apartment towers behind the north and west fences, the Ferris wheel by
            // the beach, the pack's distant skyline and hills behind them.
            Building("Apartment_01", -72f, 116f, 180f);
            Building("Skyscraper_02", -44f, 118f, 180f);
            Building("Apartment_02", -14f, 114f, 180f);
            Building("Hotel_02", 26f, 116f, 180f);
            Building("Skyscraper_01", 44f, 115f, 180f);
            Building("Apartment_02", -116f, 62f, 90f);
            Building("Hotel_02", -116f, 18f, 90f);
            Building("Apartment_01", -118f, -30f, 90f);
            Building("Skyscraper_01", -114f, -74f, 90f);
            P("Map_Prop_Ferris_Wheel_01", 86f, 120f, 0f);
            Keep(66f, 106f, 106f, 134f);
            P("Environment/SM_Env_Skyline_01", 0f, 60f, 180f, 1f, 0f, false);
            P("Environment/SM_Env_Skyline_01", -90f, 0f, 90f, 1f, 0f, false);
            P("Environment/SM_Env_MountainRange_01", -120f, 330f, 0f, 9f, 0f, false);
            P("Environment/SM_Env_MountainRange_02", 60f, 340f, 40f, 10f, 0f, false);
            P("Environment/SM_Env_MountainRange_03", -330f, 60f, 90f, 10f, 0f, false);
            P("Environment/SM_Env_MountainRange_01", -300f, -200f, 150f, 9f, 0f, false);
            P("Environment/SM_Env_MountainRange_02", -40f, -330f, 200f, 10f, 0f, false);

            // A belt of palms just outside the fence, thinning into the distance.
            for (var i = 0; i < 900; i++)
            {
                var x = Next(-Wooded, Promenade - 2f);
                var z = Next(-Wooded, Wooded);
                var outside = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) - Half;
                if (outside < 2f) continue;
                if (outside > 14f && _rng.Next(3) != 0) continue;
                if (!Free(x, z, 2f)) continue;
                TallPalm(x, z, Next(0.9f, 1.2f));
            }
        }

        // ---- Scatter: palms, plants and grass on whatever land is still free ---------------------

        private static void BuildScatter(Transform map)
        {
            Group(map, "Scatter");
            bool InTown(float x, float z) => Mathf.Abs(z) < Half - 1.5f && x > -Half + 1.5f && x < Promenade;

            for (var i = 0; i < 150; i++)
            {
                var x = Next(-Half, Promenade); var z = Next(-Half, Half);
                if (InTown(x, z) && Free(x, z, 2.6f)) SmallPalm(x, z);
            }
            // Plants you walk through: young palms, shrubs.
            for (var i = 0; i < 420; i++)
            {
                var x = Next(-Half, Shore - 2f); var z = Next(-Half, Half);
                if (Mathf.Abs(z) > Half - 1.5f || x < -Half + 1.5f || !Free(x, z, 1.2f)) continue;
                var grass = GroundAt(x, z) == Ground.Grass;
                var plant = grass && _rng.Next(2) == 0
                    ? "Environment/SM_Env_Bush_0" + (1 + _rng.Next(3))
                    : _rng.Next(3) == 0 ? "Environment/SM_Env_Tree_Palm_Small_0" + Pick(1, 3, 5) : "Environment/SM_Env_Tree_Palm_Sapling_0" + (1 + _rng.Next(3));
                P(plant, x, z, Next(0f, 360f), Next(0.8f, 1.2f), Kerb, true, false, 0.6f);
            }
            // Flower bushes in drifts on the lawns (walk-through, about chest high).
            for (var i = 0; i < 1800; i++)
            {
                var x = Next(-Half - 10f, Promenade); var z = Next(-Half - 10f, Half + 10f);
                if (GroundAt(x, z) != Ground.Grass || IsRoad(x, z) || OnRoadOrPavement(x, z) || !Free(x, z, 1.4f)) continue;
                if (Mathf.PerlinNoise(x * 0.11f + 40f, z * 0.11f + 7f) < 0.45f) continue;
                P("Environment/SM_Env_Bush_0" + (1 + _rng.Next(3)), x, z, Next(0f, 360f), Next(0.45f, 0.8f), Kerb, true, false, 0.7f);
            }
            // Low stones here and there.
            for (var i = 0; i < 90; i++)
            {
                var x = Next(-Half, Promenade); var z = Next(-Half, Half);
                if (GroundAt(x, z) != Ground.Grass || OnRoadOrPavement(x, z) || !Free(x, z, 1f)) continue;
                P("Gen/Environment/SM_Gen_Env_Rock_0" + (1 + _rng.Next(2)), x, z, Next(0f, 360f), Next(0.3f, 0.6f), Kerb, true, false, 0.5f);
            }

            // Grass: thousands of the pack's clumps over every lawn, thick in patches and thin
            // between, merged into a few meshes per 25 m square.
            var lawn = Group(map, "Grass");
            for (var i = 0; i < 110000; i++)
            {
                var x = Next(-Half - 16f, Promenade); var z = Next(-Half - 16f, Half + 16f);
                if (GroundAt(x, z) != Ground.Grass || OnRoadOrPavement(x, z) || !Free(x, z, 0.25f)) continue;
                var thick = Mathf.PerlinNoise(x * 0.07f + 13f, z * 0.07f + 29f);
                if (_rng.NextDouble() > Mathf.Lerp(0.45f, 1f, Mathf.InverseLerp(0.25f, 0.6f, thick))) continue;
                P("Environment/SM_Env_Grass_Clump_01", x, z, Next(0f, 360f), Next(0.7f, 1.5f), Kerb, false, false);
            }
            MapAssets.BakeChunks(lawn, "Ground_Grass", 25f);

            // Planted strips along the edges of the paved blocks: the pack's kerbed dividers.
            Group(map, "Planters");
            foreach (var r in Roads)
            {
                var from = Mathf.Max(r.AlongX ? r.Area.xMin : r.Area.yMin, -Half + 8f);
                var to = Mathf.Min(r.AlongX ? r.Area.xMax : r.Area.yMax, Half - 8f);
                var n = 0;
                for (var d = from + 9f; d < to - 9f; d += 17f, n++)
                    foreach (var side in new[] { 1, -1 })
                    {
                        var across = (r.AlongX ? (side > 0 ? r.Area.yMax : r.Area.yMin) : (side > 0 ? r.Area.xMax : r.Area.xMin)) + side * (Pavement + 1.1f);
                        var x = r.AlongX ? d : across; var z = r.AlongX ? across : d;
                        bool Clear(float along) { var px = r.AlongX ? x + along : x; var pz = r.AlongX ? z : z + along; return Kind(px, pz) == Ground.Plaza && Free(px, pz, 1.2f) && px < Promenade; }
                        if (!Clear(0f) || !Clear(-4.5f) || !Clear(4.5f) || _rng.Next(3) == 0) continue;
                        P("Environment/SM_Env_Divider_02", x, z, r.AlongX ? 0f : 90f);
                        // A young palm or a clipped bush growing out of each.
                        if (_rng.Next(2) == 0) P("Environment/SM_Env_Tree_Palm_Sapling_0" + (1 + _rng.Next(3)), x + (r.AlongX ? Next(-3f, 3f) : 0f), z + (r.AlongX ? 0f : Next(-3f, 3f)), Next(0f, 360f), 1.1f, Kerb + 0.35f, false, false);
                        else P("Environment/SM_Env_Hedge_Topiary_01", x, z, 0f, 0.8f, Kerb + 0.3f, false, false);
                    }
            }
        }

        // ---- Detail: litter, manholes, and the pack's grime and crack decals -----------------------

        private static void BuildDetail(Transform map)
        {
            Group(map, "Detail");
            bool InTown(float x, float z) => Mathf.Abs(z) < Half - 2f && x > -Half + 2f && x < Promenade + 4f;

            // Manholes and drain grates in the carriageway.
            for (var i = 0; i < 60; i++)
            {
                var x = Next(-Half, 65f); var z = Next(-Half, Half);
                if (InTown(x, z) && IsRoad(x, z)) P("Props/SM_Prop_Manhole_01", x, z, Next(0f, 360f), 1f, 0.006f, false, false);
            }
            // Litter where people have been: paper, cardboard, bin bags, fallen leaves.
            for (var i = 0; i < 520; i++)
            {
                var x = Next(-Half, Promenade + 4f); var z = Next(-Half, Half);
                if (!InTown(x, z) || IsRoad(x, z)) continue;
                var paved = Kind(x, z) is Ground.Pavement or Ground.Plaza;
                if (!paved)
                {
                    if (_rng.Next(3) == 0) P("Environment/SM_Env_Leaves_0" + (1 + _rng.Next(2)), x, z, Next(0f, 360f), Next(0.8f, 1.4f), Kerb + 0.01f, false, false);
                    continue;
                }
                switch (_rng.Next(8))
                {
                    case 0: if (Free(x, z, 0.6f)) P("Props/SM_Prop_Trash_Bag_01", x, z, Next(0f, 360f), 1f, Kerb, true, false); break;
                    case 1: P("Props/SM_Prop_Junk_Cardboard_01", x, z, Next(0f, 360f), 1f, Kerb + 0.005f, false, false); break;
                    case 2: P("Environment/SM_Env_Leaves_0" + (1 + _rng.Next(2)), x, z, Next(0f, 360f), Next(0.8f, 1.4f), Kerb + 0.01f, false, false); break;
                    default: P("Gen/Props/SM_Gen_Prop_Papers_0" + (1 + _rng.Next(6)), x, z, Next(0f, 360f), 1f, Kerb + 0.005f, false, false); break;
                }
            }

            // Decals: grime patches and cracks projected down on to roads and paving (they need the
            // Decal renderer feature, which MainSceneSetup adds to the PC renderer).
            var grunge = AssetDatabase.LoadAssetAtPath<Material>(PalmMaterials + "Decals/Decal_Grunge_01.mat");
            var cracks = new[] { "Crack_01", "Crack_02", "Crack_03", "Crack_04", "Crack_01_Alt", "Crack_02_Alt", "Crack_03_Alt", "Crack_04_Alt" }
                .Select(n => AssetDatabase.LoadAssetAtPath<Material>($"{PalmMaterials}Decals/Decal_{n}.mat")).Where(m => m != null).ToArray();
            void Decal(Material material, float x, float z, float size)
            {
                if (material == null) return;
                var go = new GameObject("Decal");
                go.transform.SetParent(_group, false);
                go.transform.SetPositionAndRotation(new Vector3(x, Kerb + 0.3f, z), Quaternion.Euler(90f, Next(0f, 360f), 0f));
                var projector = go.AddComponent<UnityEngine.Rendering.Universal.DecalProjector>();
                projector.material = material;
                projector.size = new Vector3(size, size, 0.6f);
                projector.pivot = new Vector3(0f, 0f, 0.3f); // from just above the pavement down to just below the road
            }
            for (var i = 0; i < 520; i++)
            {
                var x = Next(-Half, Promenade + 4f); var z = Next(-Half, Half);
                if (!InTown(x, z)) continue;
                var kind = Kind(x, z);
                if (kind is Ground.Grass or Ground.Sand) continue;
                if (i % 6 == 0) Decal(grunge, x, z, Next(3f, 6f));
                else if (i % 2 == 0 && cracks.Length > 0) Decal(cracks[_rng.Next(cracks.Length)], x, z, Next(2.5f, 4.5f));
            }
        }

        // ---- Previews --------------------------------------------------------------------------

        /// <summary>
        /// Renders the open map scene to Docs/Preview: one straight-down plan of the whole square,
        /// one high overview, and one shot per district from the game camera's angle. No Play mode.
        /// </summary>
        public static string RenderPreviews()
        {
            var cam = Camera.main;
            if (cam == null) return "No camera in the open scene.";
            var keepPos = cam.transform.position; var keepRot = cam.transform.rotation;
            var fov = cam.fieldOfView; var far = cam.farClipPlane;
            var async = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            var files = new List<string>();
            try
            {
                // The plan: straight down through a long lens.
                cam.fieldOfView = 12f;
                cam.farClipPlane = 3000f;
                cam.transform.SetPositionAndRotation(new Vector3(0f, (Half + 4f) / Mathf.Tan(6f * Mathf.Deg2Rad), 0f), Quaternion.Euler(90f, 0f, 0f));
                files.Add(Shot(cam, "Docs/Preview/map_plan.png", 2000, 2000));
                cam.fieldOfView = fov;
                cam.transform.SetPositionAndRotation(new Vector3(0f, 150f, -175f), Quaternion.Euler(42f, 0f, 0f));
                files.Add(Shot(cam, "Docs/Preview/map_overview.png", 1672, 941));
                cam.farClipPlane = far;

                var shots = new (string Name, Vector3 Target)[]
                {
                    ("crossroads", new Vector3(6f, 0f, 1f)),
                    ("shops", new Vector3(30f, 0f, 8f)),
                    ("carpark", new Vector3(30f, 0f, 30f)),
                    ("plaza", new Vector3(-22f, 0f, 22f)),
                    ("diner", new Vector3(-56f, 0f, 10f)),
                    ("caryard", new Vector3(-16f, 0f, -14f)),
                    ("backstreet", new Vector3(-36f, 0f, -44f)),
                    ("park", new Vector3(34f, 0f, -24f)),
                    ("terrace", new Vector3(-38f, 0f, 66f)),
                    ("north_shops", new Vector3(38f, 0f, 58f)),
                    ("market", new Vector3(-22f, 0f, -78f)),
                    ("beach_carpark", new Vector3(34f, 0f, -72f)),
                    ("gardens", new Vector3(-84f, 0f, 0f)),
                    ("seafront", new Vector3(66f, 0f, 2f)),
                    ("beach", new Vector3(80f, 0f, 40f)),
                    ("pier", new Vector3(92f, 0f, 0f)),
                    ("fence_north", new Vector3(6f, 0f, Half - 6f)),
                    ("fence_corner", new Vector3(-Half + 10f, 0f, Half - 8f)),
                    ("pen", Game.Shared.PlayArea.PenCenter),
                };
                foreach (var (name, target) in shots)
                {
                    PlaceGameCamera(cam, target);
                    files.Add(Shot(cam, $"Docs/Preview/map_{name}.png", 1672, 941));
                }
            }
            finally
            {
                cam.fieldOfView = fov;
                cam.farClipPlane = far;
                cam.transform.SetPositionAndRotation(keepPos, keepRot);
                ShaderUtil.allowAsyncCompilation = async;
            }
            return string.Join("\n", files);
        }

        private static string Shot(Camera cam, string file, int width, int height)
        {
            var rt = new RenderTexture(width, height, 24);
            var previous = cam.targetTexture;
            cam.targetTexture = rt;
            try
            {
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file));
                System.IO.File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = previous;
                Object.DestroyImmediate(rt);
            }
            return file;
        }
    }
}
