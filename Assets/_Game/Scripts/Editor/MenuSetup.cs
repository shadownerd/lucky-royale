using System.Collections.Generic;
using System.Linq;
using Game.Shared;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Game.Editor
{
    /// <summary>
    /// Builds the main menu (2026-11-10, after Sahan's mockup): the backdrop scene Menu.unity and
    /// the uGUI prefab Resources/UI_Menu.
    ///
    /// The scene is a Palm City seafront street (2026-11-11, Sahan's second mockup), built only
    /// from the Synty POLYGON Palm City pack: shop fronts lifted from the pack's Demo scene
    /// (<see cref="ImportDemoBuildings"/>), pavement, road, palms, a promenade and the sea, and
    /// twelve Palm City characters: three stand in the main menu, all twelve are the slots the
    /// lobby seats players in (Game.Client.LobbyController). The pack's own materials, a warm sun with trilight ambient and
    /// distance haze, and a post-processing volume
    /// (<see cref="EnsureVolumeProfile"/>). It contains no game scripts except the data-only
    /// <see cref="MenuFighter"/>; Game.Client.MenuController brings it to life at runtime.
    ///
    /// The prefab holds only uGUI/TMP components; MenuController finds children by the names
    /// used below (Logo, Buttons/Play|HowTo|Host|Quit|Status, Version, HowToPanel/CloseSlot/Close, HowToPanel/CloseX).
    /// The same prefab carries the lobby (<see cref="BuildLobby"/>, hidden until LobbyController shows it)
    /// and the character screen (<see cref="BuildCharacter"/>, shown by Game.Client.CharacterScreen).
    /// Both builders overwrite: hand edits to the scene or the prefab are lost on a rebuild.
    ///
    ///   unity command script eval 'Game.Editor.MenuSetup.BuildMenuScene();'
    ///   unity command script eval 'Game.Editor.MenuSetup.RebuildUi();'
    /// </summary>
    public static class MenuSetup
    {
        public const string ScenePath = "Assets/_Game/Scenes/Menu.unity";
        public const string UiPath = HudSetup.Folder + "/UI_Menu.prefab";
        public const string LogoPath = HudSetup.SpriteFolder + "/Menu/Logo.png";

        private const string SkyboxPath = "Assets/Fantasy Skybox FREE/Cubemaps/Classic/FS000_Day_05.mat"; // Sahan's pick, 2026-11-11 (was Day_02)

        // ---- Menu palette (Sahan's third mockup, 2026-11-11: soft yellow call to action, deep teal
        // buttons, cream type, a dark scrim down the left so the column reads over the bright street) ----
        private static readonly Color Edge = new Color32(0x0A, 0x1C, 0x1B, 0xFF);
        private static readonly Color PlayFace = new Color32(0xFF, 0xCE, 0x35, 0xFF);
        private static readonly Color PlayLip = new Color32(0xD9, 0x92, 0x16, 0xFF);
        private static readonly Color PlayText = new Color32(0x2A, 0x1A, 0x08, 0xFF);
        private static readonly Color GreenFace = new Color32(0x22, 0x62, 0x55, 0xFF);
        private static readonly Color GreenLip = new Color32(0x12, 0x3A, 0x33, 0xFF);
        private static readonly Color Cream = new Color32(0xFF, 0xF4, 0xD6, 0xFF);
        private static readonly Color PanelGreen = new Color32(0x10, 0x2E, 0x2B, 0xF4);
        private static readonly Color ScrimColor = new Color32(0x05, 0x12, 0x14, 0xFF);

        // ---- Scene ---------------------------------------------------------------------------------

        [MenuItem("Lucky Number/Setup/Build Menu Scene")]
        public static void BuildMenuScene()
        {
            if (!CharacterSetup.PacksPresent || AssetDatabase.LoadAssetAtPath<GameObject>(PalmFolder + "Environment/SM_Env_Sidewalk_01.prefab") == null)
            {
                Debug.LogError("[Setup] The menu scene needs the Synty packs (Battle Royale, Base Locomotion, Palm City).");
                return;
            }

            if (DemoGroups.Any(b => AssetDatabase.LoadAssetAtPath<GameObject>(BuildingPath(b)) == null)) ImportDemoBuildings();
            var profile = EnsureVolumeProfile();

            var sky = AssetDatabase.LoadAssetAtPath<Material>(SkyboxPath);
            if (sky == null) sky = RenderSettings.skybox; // whatever the open scene uses

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // ---- Lighting: a warm afternoon sun, sky-blue fill from above, warm bounce from the pavement.
            RenderSettings.skybox = sky;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = AmbientSky;
            RenderSettings.ambientEquatorColor = AmbientEquator;
            RenderSettings.ambientGroundColor = AmbientGround;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = FogColor;
            RenderSettings.fogStartDistance = FogStart;
            RenderSettings.fogEndDistance = FogEnd;

            var camera = Camera.main;
            camera.transform.SetPositionAndRotation(CameraPosition, Quaternion.Euler(CameraEuler));
            camera.fieldOfView = CameraFov;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 1500f;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.allowHDR = true;
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cameraData.antialiasingQuality = AntialiasingQuality.High;

            var light = Object.FindAnyObjectByType<Light>();
            light.transform.rotation = Quaternion.Euler(SunEuler);
            light.color = SunColor;
            light.intensity = SunIntensity;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.85f;
            RenderSettings.sun = light;

            var volumeGo = new GameObject("Post Processing");
            var volume = volumeGo.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = profile;

            BuildBackdrop();
            BuildFighters();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EnsureBuildScenes();
            if (AssetDatabase.LoadAssetAtPath<GameObject>(UiPath) == null) RebuildUi();
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] Built {ScenePath}.");
        }

        // ---- Look: everything worth tuning is here ---------------------------------------------------
        private static readonly Vector3 CameraPosition = new(0f, 1.05f, 0f);
        private static readonly Vector3 CameraEuler = new(-3f, 0f, 0f);
        private const float CameraFov = 38f;
        /// <summary>The street runs away from the camera, turned a little so the shop fronts on the left show their faces.</summary>
        private const float StreetYaw = 8f;
        private static readonly Vector3 StreetOrigin = new(0f, 0f, 0f);

        private static readonly Vector3 SunEuler = new(42f, -28f, 0f);
        private static readonly Color SunColor = new(1f, 0.93f, 0.80f);
        private const float SunIntensity = 1.3f;
        private static readonly Color AmbientSky = new(0.62f, 0.76f, 0.95f);
        private static readonly Color AmbientEquator = new(0.74f, 0.70f, 0.66f);
        private static readonly Color AmbientGround = new(0.50f, 0.43f, 0.36f);
        private static readonly Color FogColor = new(0.74f, 0.86f, 0.96f);
        private const float FogStart = 70f, FogEnd = 600f;

        /// <summary>Menu first (what a player build opens), Main second. The server profile lists Main only (Builder).</summary>
        public static void EnsureBuildScenes()
        {
            var list = new List<EditorBuildSettingsScene>();
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
                list.Add(new EditorBuildSettingsScene(ScenePath, true));
            list.Add(new EditorBuildSettingsScene(MainSceneSetup.ScenePath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        // ---- Post-processing ---------------------------------------------------------------------------

        /// <summary>
        /// The menu's grade. Values are written on every build, so an Inspector change to the volume
        /// asset must be copied here or the next build undoes it (depth of field start / radius and the
        /// shadows / highlights tint below are Sahan's Inspector values from 2026-11-11).
        /// </summary>
        public static VolumeProfile EnsureVolumeProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }

            T Get<T>() where T : VolumeComponent
            {
                if (profile.TryGet<T>(out var existing)) return existing;
                var created = profile.Add<T>(true);
                created.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                AssetDatabase.AddObjectToAsset(created, profile);
                return created;
            }

            var tone = Get<Tonemapping>();
            tone.mode.Override(TonemappingMode.Neutral);

            var bloom = Get<Bloom>();
            bloom.threshold.Override(0.95f);
            bloom.intensity.Override(0.35f);
            bloom.scatter.Override(0.65f);

            var colour = Get<ColorAdjustments>();
            colour.postExposure.Override(0.25f);
            colour.contrast.Override(12f);
            colour.saturation.Override(22f);

            var balance = Get<WhiteBalance>();
            balance.temperature.Override(10f);
            balance.tint.Override(2f);

            // Warm highlights, slightly cool shadows: the late-afternoon postcard look.
            var smh = Get<ShadowsMidtonesHighlights>();
            smh.shadows.Override(new Vector4(0.9056604f, 0.9339623f, 1f, 0f));
            smh.highlights.Override(new Vector4(1f, 0.9615385f, 0.9038462f, 0f));

            // Depth of field: the three characters (3.8 to 7 m) and the cafe front stay sharp, the
            // street behind them softens with distance. Gaussian mode: far blur only, cheap in WebGL.
            var dof = Get<DepthOfField>();
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(20f);
            dof.gaussianEnd.Override(48f);
            dof.gaussianMaxRadius.Override(0.995f);
            dof.highQualitySampling.Override(true);

            var vignette = Get<Vignette>();
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.45f);

            foreach (var c in profile.components) EditorUtility.SetDirty(c);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }

        // ---- Buildings lifted from the pack's demo scene ---------------------------------------------

        private const string PalmFolder = "Assets/Synty/PolygonPalmCity/Prefabs/";
        private const string PalmMaterials = "Assets/Synty/PolygonPalmCity/Materials/";
        private const string DemoScenePath = "Assets/Synty/PolygonPalmCity/Scenes/Demo.unity";
        private const string BuildingFolder = "Assets/_Game/Prefabs/Menu";
        private const string VolumeProfilePath = "Assets/_Game/Art/Rendering/MenuVolume.asset";

        /// <summary>Groups under "City" in the pack's Demo scene, in street order from the camera.</summary>
        private static readonly string[] Buildings = { "Apartment_03", "Hotel_02", "Hotel_01", "Restaurant_01" };

        /// <summary>
        /// The tower that closes the street behind the centre character, where there was only empty
        /// sky (Sahan, 2026-11-11). Also a group under "City" in the Demo scene.
        /// </summary>
        private const string Landmark = "Skyscraper_02";
        private const float LandmarkScale = 1.9f, LandmarkYaw = 180f;
        /// <summary>Where the tower's root sits in street space: Sahan moved it here by hand (left and 0.4 m down).</summary>
        private static readonly Vector3 LandmarkPosition = new(-9.8f, -0.4f, 130.9f);

        private static IEnumerable<string> DemoGroups => Buildings.Append(Landmark);

        private static string BuildingPath(string name) => $"{BuildingFolder}/MenuBld_{name}.prefab";

        /// <summary>
        /// The pack ships no assembled buildings as prefabs, only the kit and a Demo scene built from
        /// it. This saves the Demo's buildings we use as prefabs of our own (nested kit prefabs, so
        /// no mesh is copied), without their decal projectors, colliders and lights.
        /// </summary>
        [MenuItem("Lucky Number/Setup/Import Menu Buildings From Palm City Demo")]
        public static void ImportDemoBuildings()
        {
            HudSetup.EnsureFolder(BuildingFolder);
            var demo = EditorSceneManager.OpenScene(DemoScenePath, OpenSceneMode.Additive);
            try
            {
                var city = demo.GetRootGameObjects().FirstOrDefault(g => g.name == "City");
                foreach (var name in DemoGroups)
                {
                    var source = city != null ? city.transform.Find(name) : null;
                    if (source == null) { Debug.LogError($"[Setup] Demo scene has no City/{name}."); continue; }
                    var path = BuildingPath(name);
                    PrefabUtility.SaveAsPrefabAsset(source.gameObject, path);

                    var contents = PrefabUtility.LoadPrefabContents(path);
                    contents.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                    // The children keep their Demo-scene offsets from the group's root, which is all that matters.
                    foreach (var t in contents.GetComponentsInChildren<Transform>(true).Where(t => t != null && t.name == "Decals").ToArray())
                        Object.DestroyImmediate(t.gameObject);
                    foreach (var c in contents.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                    foreach (var l in contents.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(l);
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(demo, true);
            }
            AssetDatabase.SaveAssets();
        }

        // ---- Backdrop --------------------------------------------------------------------------------
        //
        // Street space: +Z runs away from the camera, the shop fronts stand along x = FacadeX facing +X,
        // the pavement lies between them and the kerb at x = KerbX, then the road, a second kerb, the
        // promenade railing and the sea. The whole street is one root, turned by StreetYaw at the end.

        private const float FacadeX = -4.0f;
        private const float KerbX = 3.5f;
        private const float RoadWidth = 7.5f;
        private const float StreetStart = -7.5f, StreetEnd = 110f;
        private const float Tile = 2.5f;
        private const float SeaLevel = -1.4f;

        /// <summary>Only the player's character stands in the main menu (Sahan, 2026-11-13: there were three); the rest are switched off until the lobby seats someone there.</summary>
        private const int MenuFighters = 1;

        /// <summary>
        /// Where characters stand, in the order the lobby fills them ("Slot_00" is the local
        /// player, then front to back). Placed so each head shows between those in front of it
        /// from the menu camera, and clear of the left third of the screen, which the panel covers.
        /// Pulled 27% closer to Slot_00 on 2026-11-12 (Sahan: the group stood too far from the player);
        /// at about 32% the back rows disappear behind the front ones.
        /// </summary>
        private static readonly (Vector3 Position, float Yaw, string Body)[] Slots =
        {
            (new Vector3(0.56f, 0f, 4.25f), 190f, "SM_Chr_City_Male_01"),
            (new Vector3(-0.36f, 0f, 5.53f), 195f, "SM_Chr_City_Male_02"),
            (new Vector3(1.57f, 0f, 5.53f), 170f, "SM_Chr_Rich_Male_01"),
            (new Vector3(0.11f, 0f, 6.77f), 186f, "SM_Chr_Surfer_Female_01"),
            (new Vector3(2.49f, 0f, 5.75f), 160f, "SM_Chr_Surfer_Male_01"),
            (new Vector3(-1.09f, 0f, 6.91f), 198f, "SM_Chr_City_Female_01"),
            (new Vector3(2.52f, 0f, 7.13f), 166f, "SM_Chr_Gang_Male_01"),
            (new Vector3(1.83f, 0f, 8.16f), 174f, "SM_Chr_Rich_Female_01"),
            (new Vector3(0.41f, 0f, 8.37f), 183f, "SM_Chr_Salesman_01"),
            (new Vector3(-1.24f, 0f, 8.74f), 196f, "SM_Chr_Surfer_Male_02"),
            (new Vector3(2.63f, 0f, 8.89f), 168f, "SM_Chr_City_Female_02"),
            (new Vector3(-0.51f, 0f, 9.76f), 190f, "SM_Chr_Detective_Male_01"),
        };

        private static Bounds BoundsOf(Transform t)
        {
            var renderers = t.GetComponentsInChildren<Renderer>(false);
            if (renderers.Length == 0) return new Bounds(t.position, Vector3.zero);
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            return b;
        }

        private static void BuildBackdrop()
        {
            var street = new GameObject("Street").transform;

            GameObject Put(string path, Vector3 position, float yaw = 0f, float scale = 1f, Transform parent = null)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path.StartsWith("Assets/") ? path : PalmFolder + path + ".prefab");
                if (prefab == null) { Debug.LogWarning($"[Setup] Missing prop {path}"); return null; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent != null ? parent : street);
                go.transform.localPosition = position;
                go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                go.transform.localScale = Vector3.one * scale;
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
                foreach (var l in go.GetComponentsInChildren<Light>(true)) Object.DestroyImmediate(l);
                return go;
            }

            Transform Group(string name)
            {
                var g = new GameObject(name).transform;
                g.SetParent(street, false);
                return g;
            }

            GameObject Slab(string name, Material material, float x0, float x1, float z0, float z1, float y, Transform parent)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = name;
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.transform.SetParent(parent, false);
                go.transform.localPosition = new Vector3((x0 + x1) * 0.5f, y - 0.5f, (z0 + z1) * 0.5f);
                go.transform.localScale = new Vector3(x1 - x0, 1f, z1 - z0);
                go.GetComponent<Renderer>().sharedMaterial = material;
                return go;
            }

            var roadMat = AssetDatabase.LoadAssetAtPath<Material>(PalmMaterials + "Buildings/Road_Grey_01.mat");
            var paveMat = AssetDatabase.LoadAssetAtPath<Material>(PalmMaterials + "Buildings/Concrete_Bright_01.mat");
            var lineMat = MainSceneSetup.EnsureLitMaterial("MenuRoadLine", new Color(0.93f, 0.91f, 0.84f));
            var farKerbX = KerbX + RoadWidth;          // kerb of the promenade across the road
            var railX = farKerbX + Tile;               // sea-side edge of the promenade

            // ---- Ground: road slab, pavement tiles with a yellow kerb on both sides of the road.
            var ground = Group("Ground");
            Slab("Road", roadMat, KerbX - 0.2f, farKerbX + 0.2f, StreetStart - 40f, StreetEnd + 120f, -0.12f, ground);
            Slab("Land", paveMat, -260f, KerbX - 0.2f, StreetStart - 40f, StreetEnd + 120f, -0.02f, ground);
            Slab("Seawall", paveMat, farKerbX + 0.2f, railX + 0.15f, StreetStart - 40f, StreetEnd + 120f, -0.02f, ground);
            for (var z = StreetStart; z < StreetEnd; z += Tile)
            {
                // Sidewalk tile: pivot on a corner, covering x [-2.5, 0], z [0, 2.5].
                for (var x = KerbX - Tile; x > FacadeX - Tile; x -= Tile)
                    Put("Environment/SM_Env_Sidewalk_01", new Vector3(x, 0f, z), 0f, 1f, ground);
                // Edge tile: its yellow kerb is on the local +Z side; a quarter turn points it at the road.
                Put("Environment/SM_Env_Sidewalk_Edge_01", new Vector3(KerbX - Tile, 0f, z), 90f, 1f, ground);
                Put("Environment/SM_Env_Sidewalk_Edge_01", new Vector3(railX, 0f, z + Tile), 270f, 1f, ground);
            }
            // Centre line, dashed.
            for (var z = StreetStart; z < StreetEnd + 60f; z += 6f)
            {
                var dash = GameObject.CreatePrimitive(PrimitiveType.Quad);
                dash.name = "Dash";
                Object.DestroyImmediate(dash.GetComponent<Collider>());
                dash.transform.SetParent(ground, false);
                dash.transform.localPosition = new Vector3(KerbX + RoadWidth * 0.5f, -0.11f, z);
                dash.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                dash.transform.localScale = new Vector3(0.16f, 2.6f, 1f);
                var dashRenderer = dash.GetComponent<Renderer>();
                dashRenderer.sharedMaterial = lineMat;
                dashRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            // ---- Shop fronts on the left, back to back along the street, facing the road.
            var buildings = Group("Buildings");
            var cursor = BuildingsStart;
            foreach (var name in Buildings)
            {
                var go = Put(BuildingPath(name), Vector3.zero, 90f, 1f, buildings);
                if (go == null) continue;
                var shell = go.transform.Find("Building");
                var b = BoundsOf(shell != null ? shell : go.transform);
                go.transform.localPosition = new Vector3(FacadeX - b.max.x, 0f, cursor - b.min.z);
                cursor += b.size.z + 0.4f;
            }

            // ---- The tower at the end of the street: it stands across the street's axis, so from the
            // camera it rises behind the centre character and fills the sky above their head.
            var tower = Put(BuildingPath(Landmark), Vector3.zero, LandmarkYaw, LandmarkScale, buildings);
            if (tower != null) tower.transform.localPosition = LandmarkPosition;

            // ---- Promenade: railing, then the sea with boats and a far skyline.
            var promenade = Group("Promenade");
            for (var z = StreetStart; z < StreetEnd; z += Tile)
                Put("Buildings/SM_Bld_Wall_Railing_01", new Vector3(railX - 0.1f, 0f, z), 90f, 1f, promenade);
            var sea = Put("Assets/Synty/PNB_Core/Prefabs/SM_Env_Water_Plane_01.prefab", new Vector3(0f, SeaLevel, 0f), 0f, 1f, promenade);
            Put("Vehicles/SM_Veh_Sailboat_01", new Vector3(46f, SeaLevel, 74f), 70f, 1f, promenade);
            Put("Vehicles/SM_Veh_Sailboat_01", new Vector3(95f, SeaLevel, 150f), 200f, 1f, promenade);
            Put("Vehicles/SM_Veh_Super_Yacht_01", new Vector3(120f, SeaLevel, 240f), 100f, 1f, promenade);
            Put("Vehicles/SM_Veh_Power_Boat_01", new Vector3(30f, SeaLevel, 42f), 150f, 1f, promenade);
            Put("Environment/SM_Env_Skyline_01", new Vector3(60f, 0f, 250f), 180f, 1f, promenade);

            // ---- Palms along both kerbs, the tall one behind the heroes first.
            var palms = Group("Palms");
            var palmKinds = new[] { "SM_Env_Tree_Palm_03", "SM_Env_Tree_Palm_01", "SM_Env_Tree_Palm_04", "SM_Env_Tree_Palm_02" };
            var rng = new System.Random(11);
            for (var i = 0; i < 9; i++)
            {
                var z = 10.5f + i * 11f;
                Put("Environment/" + palmKinds[i % palmKinds.Length], new Vector3(KerbX - 0.9f, 0f, z), rng.Next(360), 0.85f + (float)rng.NextDouble() * 0.2f, palms);
                Put("Environment/" + palmKinds[(i + 2) % palmKinds.Length], new Vector3(farKerbX + 1.2f, 0f, z + 5.5f), rng.Next(360), 0.85f + (float)rng.NextDouble() * 0.2f, palms);
            }

            // Three palms Sahan placed by hand at the far end of the street (2026-11-11), kept here so a rebuild keeps them.
            Put("Environment/SM_Env_Tree_Palm_02", new Vector3(-11.21f, 0f, 97.20f), 210f, 1.038f, palms);
            Put("Environment/SM_Env_Tree_Palm_03", new Vector3(-14.62f, 0f, 90.44f), 259f, 0.903f, palms);
            Put("Environment/SM_Env_Tree_Palm_03", new Vector3(-3.74f, 0f, 92.56f), 259f, 0.903f, palms);

            // ---- Street dressing.
            var props = Group("Props");
            // Lamp with the Palm City banner, across the road on the right of the frame.
            Put("Props/SM_Prop_Street_Lamp_03", new Vector3(farKerbX + 0.7f, 0f, 9.5f), 0f, 1f, props);
            Put("Props/SM_Prop_Street_Flag_Sign_02", new Vector3(farKerbX + 0.7f, 3.3f, 9.5f), 90f, 1f, props);
            for (var i = 1; i < 6; i++)
            {
                Put("Props/SM_Prop_Street_Lamp_03", new Vector3(farKerbX + 0.7f, 0f, 9.5f + i * 22f), 0f, 1f, props);
                Put("Props/SM_Prop_Street_Lamp_08", new Vector3(KerbX - 0.6f, 0f, 16f + i * 22f), 0f, 1f, props);
            }
            // Parked cars on the near side of the road.
            Put("Vehicles/SM_Veh_Sedan_01", new Vector3(KerbX + 1.5f, -0.12f, 13.5f), 180f, 1f, props);
            Put("Vehicles/SM_Veh_Supercar_02", new Vector3(KerbX + 1.5f, -0.12f, 31f), 180f, 1f, props);
            Put("Vehicles/SM_Veh_Van_01", new Vector3(farKerbX - 1.6f, -0.12f, 48f), 0f, 1f, props);
            // A cafe front on the first building: striped awnings, planters with young palms either
            // side, a table and a menu stand. The wall there is about 5 cm behind FacadeX.
            foreach (var z in new[] { 8.6f, 11.1f })
                Put("Buildings/SM_Bld_Awning_01", new Vector3(FacadeX - 0.1f, 2.45f, z), 90f, 1f, props);
            foreach (var z in new[] { 8.1f, 14.2f, 19.5f })
            {
                Put("Props/SM_Prop_Planter_03", new Vector3(FacadeX + 0.75f, 0f, z), 0f, 1.25f, props);
                Put("Environment/SM_Env_Tree_Palm_Sapling_0" + (1 + (int)z % 3), new Vector3(FacadeX + 0.75f, 0.55f, z), z * 40f, 0.8f, props);
            }
            Put("Props/SM_Prop_Table_05", new Vector3(FacadeX + 1.0f, 0f, 11.2f), 0f, 1f, props);
            Put("Props/SM_Prop_Chair_02", new Vector3(FacadeX + 1.0f, 0f, 10.3f), 0f, 1f, props);
            Put("Props/SM_Prop_Chair_02", new Vector3(FacadeX + 1.0f, 0f, 12.1f), 180f, 1f, props);
            Put("Props/SM_Prop_Menu_Stand_01", new Vector3(FacadeX + 1.3f, 0f, 9.2f), 110f, 1f, props);
            Put("Props/SM_Prop_Bench_Seat_01", new Vector3(KerbX - 0.8f, 0f, 17f), 90f, 1f, props);
            Put("Props/SM_Prop_Fire_Hydrant_01", new Vector3(KerbX - 0.5f, 0f, 6.2f), 0f, 1f, props);
            Put("Props/SM_Prop_Trash_Bin_01", new Vector3(KerbX - 0.7f, 0f, 21f), 90f, 1f, props);

            street.SetPositionAndRotation(StreetOrigin, Quaternion.Euler(0f, StreetYaw, 0f));
            // The sea is one huge plane: keep it level and centred whatever the street's turn.
            if (sea != null) sea.transform.rotation = Quaternion.identity;
        }

        /// <summary>Street z at which the first shop front begins; the first building runs past the camera on purpose.</summary>
        private const float BuildingsStart = -22f;

        private const string IdleClipPath = "Assets/Synty/AnimationBaseLocomotion/Animations/Polygon/Masculine/Idle/A_Idle_Standing_Masc.fbx";
        private const string IdleControllerPath = "Assets/_Game/Art/Animation/MenuIdle.controller";

        /// <summary>
        /// The menu characters' idle: the standing idle from the Synty Base Locomotion pack (the
        /// one the Player prefab idles with) in a one-state controller. A Mixamo idle was tried
        /// on 2026-11-11 and did not work on this rig (Sahan).
        /// </summary>
        public static RuntimeAnimatorController EnsureIdleController()
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath(IdleClipPath).OfType<AnimationClip>().FirstOrDefault(c => !c.name.StartsWith("__preview__"));
            if (clip == null) { Debug.LogError($"[Setup] {IdleClipPath} has no animation clip."); return null; }

            var controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(IdleControllerPath);
            if (controller == null) controller = UnityEditor.Animations.AnimatorController.CreateAnimatorControllerAtPath(IdleControllerPath);
            var machine = controller.layers[0].stateMachine;
            var state = machine.states.Select(s => s.state).FirstOrDefault(s => s.name == "Idle") ?? machine.AddState("Idle");
            state.motion = clip;
            machine.defaultState = state;
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        private static void BuildFighters()
        {
            var root = new GameObject("Fighters").transform;
            var idle = EnsureIdleController();
            // The camera looks along +Z; yaw 180 faces it.
            for (var i = 0; i < Slots.Length; i++)
            {
                var slot = Slots[i];
                // Two digits: the lobby sorts them by name.
                var go = Fighter(root, $"Slot_{i:00}", idle, slot.Position, slot.Yaw, PalmFolder + "Characters/" + slot.Body + ".prefab");
                go.SetActive(i < MenuFighters);
            }
        }

        private static GameObject Fighter(Transform parent, string name, RuntimeAnimatorController idle, Vector3 position, float yaw, string bodyPath)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            go.AddComponent<MenuFighter>(); // no weapon: empty hands (Sahan, 2026-11-11)

            // Same rig as the Player prefab (a Palm City body, the pack's own material): character
            // with a disabled Animator, here playing the menu idle instead of the locomotion tree.
            var character = CharacterSetup.AddCharacter(go.transform, bodyPath);
            if (idle != null) character.GetComponent<Animator>().runtimeAnimatorController = idle;
            return go;
        }

        // ---- UI prefab -----------------------------------------------------------------------------
        //
        // Reference resolution 1920 × 1080, everything hangs off the left edge like the mockup.

        [MenuItem("Lucky Number/Setup/Rebuild Menu UI (overwrites)")]
        public static void RebuildUi()
        {
            HudSetup.EnsureFolder(HudSetup.Folder);
            HudSetup.EnsureSprites();
            var logo = EnsureLogoSprite();
            var arrow = HudSetup.EnsureSprite("Menu/Arrow", 64, 0, ArrowAlpha);

            var root = new GameObject("UI_Menu", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 20;
            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f; // by height: the column keeps its size on wide windows
            var r = root.transform;
            var topLeft = new Vector2(0f, 1f);

            // Scrim: dark on the left edge, gone by the middle of the screen. First child, so it is behind everything.
            var scrim = HudSetup.Image("Scrim", r, ScrimColor, EnsureGradientSprite("Menu/ScrimGradient", ScrimPixel));
            scrim.rectTransform.anchorMin = Vector2.zero;
            scrim.rectTransform.anchorMax = new Vector2(0.6f, 1f);
            scrim.rectTransform.offsetMin = scrim.rectTransform.offsetMax = Vector2.zero;

            var logoImage = HudSetup.Image("Logo", r, Color.white, logo);
            logoImage.preserveAspect = true;
            var logoRect = logoImage.rectTransform;
            logoRect.anchorMin = logoRect.anchorMax = logoRect.pivot = topLeft;
            logoRect.anchoredPosition = new Vector2(108f, -112f);
            logoRect.sizeDelta = new Vector2(410f, 240f);

            var buttons = HudSetup.Rect("Buttons", r, topLeft, topLeft, topLeft, new Vector2(102f, -398f), new Vector2(416f, 620f));
            var layout = buttons.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 30f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            layout.childForceExpandHeight = false;

            var shade = EnsureGradientSprite("Menu/RoundedShade", ShadePixel, ShadeBorder);
            MenuButton("Play", buttons, "PLAY", 122f, 62f, PlayFace, PlayLip, PlayText, shade, arrow);
            MenuButton("HowTo", buttons, "HOW TO PLAY", 86f, 36f, GreenFace, GreenLip, Cream, shade, null, leftAligned: true);
            MenuButton("Character", buttons, "CHARACTER", 86f, 36f, GreenFace, GreenLip, Cream, shade, null, leftAligned: true);
            MenuButton("Host", buttons, "HOST GAME", 86f, 36f, GreenFace, GreenLip, Cream, shade, null, leftAligned: true);
            MenuButton("Quit", buttons, "QUIT", 64f, 34f, GreenFace, GreenLip, Cream, shade, null, leftAligned: true, plain: true);

            // A line under the buttons for "could not reach the server" and the like.
            var status = HudSetup.Image("Status", buttons, new Color32(0x0A, 0x1C, 0x1B, 0xE0), HudSetup.Rounded);
            status.pixelsPerUnitMultiplier = 1.4f;
            status.gameObject.AddComponent<LayoutElement>().preferredHeight = 58f;
            var statusText = HudSetup.Text("Text", status.transform, "Could not reach the server.", 24, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-24f, 0f));
            statusText.color = new Color32(0xFF, 0xB0, 0x9A, 0xFF);
            statusText.textWrappingMode = TextWrappingModes.Normal;
            statusText.enableAutoSizing = true;
            statusText.fontSizeMin = 16f;
            statusText.fontSizeMax = 24f;
            status.gameObject.SetActive(false);

            var version = HudSetup.Text("Version", r, "v0.1 · GAME JAM BUILD", 24, FontStyles.Bold, TextAlignmentOptions.BottomLeft, Vector2.zero, Vector2.zero, new Vector2(240f, 44f), new Vector2(400f, 40f));
            version.color = new Color(Cream.r, Cream.g, Cream.b, 0.85f);
            version.characterSpacing = 3f;

            BuildHowTo(r);
            BuildLobby(r, shade, arrow, logo);
            BuildCharacter(r, shade, arrow, logo);

            PrefabUtility.SaveAsPrefabAsset(root, UiPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] Menu UI rebuilt: {UiPath}");
        }

        /// <summary>
        /// A soft rounded button: a darker "lip" showing along the bottom, a face shaded lighter at
        /// the top that the uGUI Button tints on hover and press, a label (centred with an arrow on
        /// the call to action, left-aligned otherwise). <paramref name="plain"/> is a text-only
        /// button (QUIT): no face, the label itself is tinted.
        /// </summary>
        private static void MenuButton(string name, Transform parent, string label, float height, float fontSize, Color face, Color lip, Color text,
            Sprite shade, Sprite arrow, bool leftAligned = false, bool plain = false)
        {
            const float lipHeight = 7f, inset = 50f;
            var back = HudSetup.Image(name, parent, plain ? Color.clear : lip, HudSetup.Rounded);
            back.pixelsPerUnitMultiplier = 0.85f;
            back.raycastTarget = true;
            back.gameObject.AddComponent<LayoutElement>().preferredHeight = height;

            Transform content = back.transform;
            Graphic target;
            if (plain)
            {
                target = null;
            }
            else
            {
                var faceImage = HudSetup.Image("Face", back.transform, face, shade);
                faceImage.type = Image.Type.Sliced;
                faceImage.pixelsPerUnitMultiplier = 1.1f;
                HudSetup.Stretch(faceImage.rectTransform);
                faceImage.rectTransform.offsetMin = new Vector2(0f, lipHeight);
                faceImage.rectTransform.offsetMax = Vector2.zero;
                content = faceImage.transform;
                target = faceImage;
            }

            var tmp = HudSetup.Text("Label", content, label, fontSize, FontStyles.Bold,
                leftAligned ? TextAlignmentOptions.Left : TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            tmp.color = text;
            tmp.characterSpacing = 4f;
            if (leftAligned) tmp.rectTransform.offsetMin = new Vector2(plain ? inset - 18f : inset, 0f);
            if (arrow != null)
            {
                // Label a little left of centre, arrow to its right.
                tmp.rectTransform.offsetMax = new Vector2(-64f, 0f);
                var icon = HudSetup.Image("Arrow", content, text, arrow);
                HudSetup.Place(icon.rectTransform, new Vector2(1f, 0.5f), new Vector2(-104f, 0f), new Vector2(44f, 44f));
            }
            if (target == null) target = tmp;

            var button = back.gameObject.AddComponent<Button>();
            button.targetGraphic = target;
            var colors = button.colors;
            colors.normalColor = new Color(0.94f, 0.94f, 0.94f);
            colors.highlightedColor = Color.white;
            colors.selectedColor = colors.normalColor;
            colors.pressedColor = new Color(0.72f, 0.72f, 0.72f);
            colors.fadeDuration = 0.06f;
            button.colors = colors;
            var nav = button.navigation;
            nav.mode = Navigation.Mode.None;
            button.navigation = nav;
        }

        // ---- Generated menu sprites (RGB carries the shading, so they cannot come from HudSetup.EnsureSprite) ----

        private const int ShadeSize = 96, ShadeBorder = 36;

        /// <summary>Rounded rectangle, lighter at the top than the bottom; sliced, tinted by the Image colour.</summary>
        private static Color ShadePixel(int x, int y, int size)
        {
            var t = (y + 0.5f) / size;                         // 0 bottom, 1 top
            var v = Mathf.Lerp(0.80f, 1f, Mathf.SmoothStep(0f, 1f, t));
            if (t > 0.93f) v = 1f;                             // a thin bright rim along the top edge
            return new Color(v, v, v, HudSetup.RoundedAlpha(x, y, size, 26f));
        }

        /// <summary>A yellow die face showing five, tilted a few degrees, with one pixel of anti-aliasing on every edge.</summary>
        private static Color DiePixel(int x, int y, int size)
        {
            const float tilt = 9f * Mathf.Deg2Rad;
            var c = size * 0.5f;
            var dx = x + 0.5f - c;
            var dy = y + 0.5f - c;
            // Into the die's own frame.
            var u = dx * Mathf.Cos(tilt) + dy * Mathf.Sin(tilt);
            var v = -dx * Mathf.Sin(tilt) + dy * Mathf.Cos(tilt);

            var half = size * 0.40f;
            var radius = size * 0.11f;
            var qx = Mathf.Abs(u) - (half - radius);
            var qy = Mathf.Abs(v) - (half - radius);
            var d = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude - radius;
            var alpha = Mathf.Clamp01(0.5f - d);

            // Face: a little lighter towards the top, like the buttons.
            var face = Color.Lerp(PlayLip, PlayFace, Mathf.Clamp01(0.55f + v / (half * 1.6f)));
            var pipRadius = size * 0.062f;
            var spread = size * 0.2f;
            var pip = 0f;
            foreach (var centre in new[] { new Vector2(-spread, spread), new Vector2(spread, spread), Vector2.zero, new Vector2(-spread, -spread), new Vector2(spread, -spread) })
                pip = Mathf.Max(pip, Mathf.Clamp01(0.5f - (Vector2.Distance(new Vector2(u, v), centre) - pipRadius)));
            var colour = Color.Lerp(face, PlayText, pip);
            colour.a = alpha;
            return colour;
        }

        /// <summary>A white X with round ends, anti-aliased; tinted by the Image colour.</summary>
        private static Color CrossPixel(int x, int y, int size)
        {
            var c = size * 0.5f;
            var px = Mathf.Abs(x + 0.5f - c);
            var py = Mathf.Abs(y + 0.5f - c);
            // By symmetry only one diagonal bar is needed: distance from the point to the segment (0,0)-(reach,reach).
            var reach = size * 0.36f;
            var t = Mathf.Clamp((px + py) * 0.5f, 0f, reach);
            var d = Vector2.Distance(new Vector2(px, py), new Vector2(t, t)) - size * 0.075f;
            return new Color(1f, 1f, 1f, Mathf.Clamp01(0.5f - d));
        }

        /// <summary>Opaque at the left edge, clear at the right; a little heavier towards the bottom.</summary>
        private static Color ScrimPixel(int x, int y, int size)
        {
            var u = (x + 0.5f) / size;
            var v = (y + 0.5f) / size;
            // How dark it should look (0 none, 1 black), then the alpha that gives that: the UI is
            // blended in linear space, where a dark layer needs far more alpha than it looks like.
            var darkness = 0.9f * Mathf.Pow(1f - u, 1.35f) * Mathf.Lerp(1f, 0.85f, v);
            var a = 1f - Mathf.Pow(1f - Mathf.Clamp01(darkness), 2.2f);
            return new Color(1f, 1f, 1f, Mathf.Clamp01(a));
        }

        private static Sprite EnsureGradientSprite(string name, System.Func<int, int, int, Color> pixel, int border = 0)
        {
            var path = $"{HudSetup.SpriteFolder}/{name}.png";
            var size = border > 0 ? ShadeSize : 128;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
                tex.SetPixel(x, y, pixel(x, y, size));
            tex.Apply();
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG()); // rewritten on every rebuild, so the shading is tuned here
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer.textureType != TextureImporterType.Sprite || importer.spriteBorder.x != border || importer.mipmapEnabled)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.spriteBorder = new Vector4(border, border, border, border);
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static readonly Color PanelRim = new Color32(0x3F, 0x9A, 0x7C, 0xFF);
        private static readonly Color PanelFill = new Color32(0x0D, 0x38, 0x32, 0xFA);
        private static readonly Color CardFill = new Color32(0x0A, 0x2E, 0x29, 0xFF);
        private static readonly Color CardRim = new Color32(0x2F, 0x80, 0x68, 0xFF);
        private static readonly Color SoftText = new Color32(0xE4, 0xEE, 0xE2, 0xFF);

        /// <summary>
        /// Replaces only the How To panel inside the saved UI_Menu prefab, in its old place among
        /// its siblings; everything else in the prefab, hand edits included, is left as it is.
        /// </summary>
        [MenuItem("Lucky Number/Setup/Rebuild How To Panel Only")]
        public static void RebuildHowTo()
        {
            // The rounded and round sprites the panel is drawn with (RebuildUi does the same first).
            HudSetup.EnsureFolder(HudSetup.Folder);
            HudSetup.EnsureSprites();
            var root = PrefabUtility.LoadPrefabContents(UiPath);
            try
            {
                var old = root.transform.Find("HowToPanel");
                var index = old != null ? old.GetSiblingIndex() : root.transform.childCount;
                if (old != null) Object.DestroyImmediate(old.gameObject);
                BuildHowTo(root.transform);
                root.transform.Find("HowToPanel").SetSiblingIndex(index);
                PrefabUtility.SaveAsPrefabAsset(root, UiPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            Debug.Log("[Setup] How To panel rebuilt in " + UiPath);
        }

        /// <summary>
        /// The rules in five steps, the three tiers as cards, the controls as key caps (Sahan's
        /// mockup, 2026-11-11; brought up to the game as it is on 2026-11-13: tiers by number as
        /// the lobby shows them, the roll's timing, chests, cash and power-up pads, E / Tab / Esc).
        /// Hidden until "How to play" is pressed; closed by GOT IT or the X.
        /// Positions are in panel space, measured from its top-left corner.
        /// </summary>
        private static void BuildHowTo(Transform root)
        {
            const float width = 1030f, height = 905f;
            var centre = new Vector2(0.5f, 0.5f);
            var topLeft = new Vector2(0f, 1f);
            var rim = HudSetup.Image("HowToPanel", root, PanelRim, HudSetup.Rounded);
            rim.pixelsPerUnitMultiplier = 0.7f;
            rim.raycastTarget = true; // swallow clicks meant for nothing
            HudSetup.Place(rim.rectTransform, centre, new Vector2(314f, 4f), new Vector2(width, height));
            var panel = HudSetup.Image("Back", rim.transform, PanelFill, HudSetup.Rounded);
            panel.pixelsPerUnitMultiplier = 0.74f;
            HudSetup.Stretch(panel.rectTransform);
            panel.rectTransform.offsetMin = new Vector2(4f, 4f);
            panel.rectTransform.offsetMax = new Vector2(-4f, -4f);
            var p = rim.transform;

            // Left-aligned text whose left edge and vertical centre are given.
            TextMeshProUGUI Line(string name, Transform parent, string text, float size, FontStyles style, float x, float y, float w, Color color)
            {
                var t = HudSetup.Text(name, parent, text, size, style, TextAlignmentOptions.Left, topLeft, topLeft, new Vector2(x, -y), new Vector2(w, size * 1.5f));
                t.rectTransform.pivot = new Vector2(0f, 0.5f);
                t.color = color;
                return t;
            }

            // ---- Header: a die, the title, the X.
            // The die is one baked sprite, tilt and pips included: a rotated uGUI image has no
            // anti-aliasing on its edges and looked jagged.
            var die = HudSetup.Image("Die", p, Color.white, EnsureGradientSprite("Menu/DieIcon", DiePixel));
            HudSetup.Place(die.rectTransform, topLeft, new Vector2(84f, -62f), new Vector2(76f, 76f));
            var title = Line("Title", p, "HOW TO PLAY", 58f, FontStyles.Bold, 140f, 62f, 700f, Cream);
            title.characterSpacing = 2f;

            var closeX = HudSetup.Image("CloseX", p, Color.clear, null);
            closeX.raycastTarget = true;
            HudSetup.Place(closeX.rectTransform, new Vector2(1f, 1f), new Vector2(-58f, -52f), new Vector2(64f, 64f));
            // Baked for the same reason as the die: two bars turned 45° would have jagged edges.
            var cross = HudSetup.Image("Cross", closeX.transform, Cream, EnsureGradientSprite("Menu/CrossIcon", CrossPixel));
            HudSetup.Place(cross.rectTransform, centre, Vector2.zero, new Vector2(44f, 44f));
            var closeButton = closeX.gameObject.AddComponent<Button>();
            closeButton.targetGraphic = cross;
            var closeNav = closeButton.navigation;
            closeNav.mode = Navigation.Mode.None;
            closeButton.navigation = closeNav;

            // ---- The four steps.
            var steps = new (string Head, string Sub, float Y)[]
            {
                ("PICK YOUR LUCKY NUMBER", "Choose 1–6 in the lobby, before the match starts.", 152f),
                ("ONE ROLL. EVERYONE.", "You start with fists. One die is rolled for all, every 25 seconds.", 244f),
                ("CLOSER ROLL. BETTER WEAPON.", null, 336f),
                ("GRAB CASH. SURVIVE TO KEEP IT.", "Open chests, walk over pads. Win to bank it all; die and you lose some.", 518f),
                ("BE THE LAST ONE STANDING", "Stay inside the circle. Better weapons are heavier: outrun them.", 610f),
            };
            for (var i = 0; i < steps.Length; i++)
            {
                var (head, sub, y) = steps[i];
                var badge = HudSetup.Image($"Step{i + 1}", p, PlayFace, HudSetup.Circle);
                HudSetup.Place(badge.rectTransform, topLeft, new Vector2(82f, -y), new Vector2(58f, 58f));
                HudSetup.Text("Number", badge.transform, (i + 1).ToString(), 34, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero).color = PlayText;
                Line($"Head{i + 1}", p, head, 31f, FontStyles.Bold, 142f, y - 17f, 860f, Cream).characterSpacing = 3f;
                if (sub != null) Line($"Sub{i + 1}", p, sub, 25f, FontStyles.Normal, 144f, y + 18f, 860f, SoftText).characterSpacing = 2f;
            }

            // ---- The three tiers as cards under step 3, each with its colour along the top.
            var tiers = new (string Name, string Hint, Color Color)[]
            {
                ("TIER 3", "Your number", HudSetup.Green),
                ("TIER 2", "One away", HudSetup.Yellow),
                ("TIER 1", "Anything else", HudSetup.Red),
            };
            const float cardWidth = 266f, cardHeight = 108f, cardGap = 21f, cardLeft = 146f, cardTop = 354f;
            for (var i = 0; i < tiers.Length; i++)
            {
                var strip = HudSetup.Image($"Tier{i}", p, tiers[i].Color, HudSetup.Rounded);
                strip.pixelsPerUnitMultiplier = 1.3f;
                var rt = strip.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = topLeft;
                rt.anchoredPosition = new Vector2(cardLeft + i * (cardWidth + cardGap), -cardTop);
                rt.sizeDelta = new Vector2(cardWidth, cardHeight);

                var cardRim = HudSetup.Image("Rim", strip.transform, CardRim, HudSetup.Rounded);
                cardRim.pixelsPerUnitMultiplier = 1.3f;
                HudSetup.Stretch(cardRim.rectTransform);
                cardRim.rectTransform.offsetMax = new Vector2(0f, -9f);
                var fill = HudSetup.Image("Fill", strip.transform, CardFill, HudSetup.Rounded);
                fill.pixelsPerUnitMultiplier = 1.4f;
                HudSetup.Stretch(fill.rectTransform);
                fill.rectTransform.offsetMin = new Vector2(2.5f, 2.5f);
                fill.rectTransform.offsetMax = new Vector2(-2.5f, -10f);

                HudSetup.Text("Name", strip.transform, tiers[i].Name, 29, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(cardWidth, 40f)).color = Cream;
                var hint = HudSetup.Text("Hint", strip.transform, tiers[i].Hint, 25, FontStyles.Normal, TextAlignmentOptions.Center, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -78f), new Vector2(cardWidth, 36f));
                hint.color = SoftText;
                hint.characterSpacing = 2f;
            }

            // ---- Controls: key caps with what they do, separated by short rules.
            HudSetup.Bar("Divider", p, new Vector2(0.5f, 1f), new Vector2(0f, -674f), new Vector2(width - 90f, 2.5f), new Color(1f, 0.96f, 0.84f, 0.75f), false);
            var keys = new (string Key, string Does, float X, float W)[]
            {
                ("WASD", "Move", 104f, 116f),
                ("MOUSE", "Aim", 268f, 130f),
                ("LMB", "Fire", 432f, 96f),
                ("HOLD E", "Open chest", 598f, 136f),
                ("TAB", "Map", 764f, 96f),
                ("ESC", "Menu", 926f, 96f),
            };
            for (var i = 0; i < keys.Length; i++)
            {
                var cap = HudSetup.Image($"Key{i}", p, Cream, HudSetup.Rounded);
                cap.pixelsPerUnitMultiplier = 1.6f;
                HudSetup.Place(cap.rectTransform, topLeft, new Vector2(keys[i].X, -720f), new Vector2(keys[i].W, 46f));
                var inside = HudSetup.Image("Inside", cap.transform, new Color(PanelFill.r, PanelFill.g, PanelFill.b, 1f), HudSetup.Rounded);
                inside.pixelsPerUnitMultiplier = 1.9f;
                HudSetup.Stretch(inside.rectTransform);
                inside.rectTransform.offsetMin = new Vector2(3f, 3f);
                inside.rectTransform.offsetMax = new Vector2(-3f, -3f);
                var keyText = HudSetup.Text("Text", cap.transform, keys[i].Key, 25, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                keyText.color = Cream;
                keyText.characterSpacing = 3f;
                var does = HudSetup.Text($"Does{i}", p, keys[i].Does, 25, FontStyles.Normal, TextAlignmentOptions.Center, topLeft, topLeft, new Vector2(keys[i].X, -766f), new Vector2(240f, 36f));
                does.color = SoftText;
                does.characterSpacing = 2f;
                if (i > 0)
                    HudSetup.Bar($"Rule{i}", p, topLeft, new Vector2((keys[i - 1].X + keys[i].X) * 0.5f, -742f), new Vector2(2.5f, 60f), new Color(1f, 0.96f, 0.84f, 0.6f), false);
            }

            // ---- GOT IT, bottom centre. (Path HowToPanel/CloseSlot/Close is the contract with MenuController.)
            var close = HudSetup.Rect("CloseSlot", p, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 26f), new Vector2(292f, 78f));
            MenuButton("Close", close, "GOT IT", 78f, 36f, PlayFace, PlayLip, PlayText, EnsureGradientSprite("Menu/RoundedShade", ShadePixel, ShadeBorder), null);
            var closeRect = (RectTransform)close.Find("Close");
            HudSetup.Stretch(closeRect);

            rim.gameObject.SetActive(false);
        }

        // ---- Lobby (Sahan's mockup, 2026-11-11) -----------------------------------------------------

        /// <summary>
        /// The lobby, shown by Game.Client.LobbyController in place of the buttons: a small logo,
        /// the title, the lucky number picker, the tier each roll would give, the countdown (bottom
        /// centre) with EXIT under it, the player count (top right)
        /// and the layer the name tags are placed in, with one tag as a template. Hidden in the prefab.
        /// Names it is found by: Lobby/Subtitle, Lobby/Card/Numbers/N1…N6 (Face, Face/Label,
        /// Face/Check), Lobby/Tiers/Frame, Lobby/Tiers/R1…R6 (Number, Tier), Lobby/Timer/Label|Value|Track/Fill, Lobby/ExitSlot/Exit, Lobby/Count/Text,
        /// Lobby/Tags/Tag (Name, Badge/Number).
        /// </summary>
        private static void BuildLobby(Transform root, Sprite shade, Sprite arrow, Sprite logo)
        {
            var topLeft = new Vector2(0f, 1f);
            var lobby = HudSetup.Rect("Lobby", root, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var l = lobby.transform;

            TextMeshProUGUI Line(string name, Transform parent, string text, float size, FontStyles style, float x, float y, float w, Color color)
            {
                var t = HudSetup.Text(name, parent, text, size, style, TextAlignmentOptions.Left, topLeft, topLeft, new Vector2(x, -y), new Vector2(w, size * 1.5f));
                t.rectTransform.pivot = new Vector2(0f, 0.5f);
                t.color = color;
                return t;
            }

            // A rimmed panel, like the How To Play one; returns the rim, which children hang off.
            Transform Panel(string name, Transform parent, float x, float y, float w, float h)
            {
                var rim = HudSetup.Image(name, parent, PanelRim, HudSetup.Rounded);
                rim.pixelsPerUnitMultiplier = 0.9f;
                var rt = rim.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = topLeft;
                rt.anchoredPosition = new Vector2(x, -y);
                rt.sizeDelta = new Vector2(w, h);
                var back = HudSetup.Image("Back", rim.transform, PanelFill, HudSetup.Rounded);
                back.pixelsPerUnitMultiplier = 0.95f;
                HudSetup.Stretch(back.rectTransform);
                back.rectTransform.offsetMin = new Vector2(3f, 3f);
                back.rectTransform.offsetMax = new Vector2(-3f, -3f);
                return rim.transform;
            }

            // ---- Name tags: first, so they pass behind the panel if one drifts that far left.
            var tags = HudSetup.Rect("Tags", l, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            BuildTag(tags);

            // ---- Left column.
            var small = HudSetup.Image("Logo", l, Color.white, logo);
            small.preserveAspect = true;
            small.rectTransform.anchorMin = small.rectTransform.anchorMax = small.rectTransform.pivot = topLeft;
            small.rectTransform.anchoredPosition = new Vector2(84f, -40f);
            small.rectTransform.sizeDelta = new Vector2(256f, 150f);

            var title = Line("Title", l, "LOBBY", 82f, FontStyles.Bold, 84f, 246f, 500f, Cream);
            title.characterSpacing = 2f;
            Line("Subtitle", l, "Match starting soon...", 30f, FontStyles.Normal, 88f, 308f, 620f, SoftText);

            // ---- The picker.
            const float cardX = 85f, cardY = 350f, cardW = 455f, cardH = 430f;
            var card = Panel("Card", l, cardX, cardY, cardW, cardH);
            Line("Heading", card, "YOUR LUCKY NUMBER", 33f, FontStyles.Bold, 32f, 48f, 400f, Cream).characterSpacing = 1.5f;
            Line("Hint", card, "Pick a number before the match.", 24f, FontStyles.Normal, 34f, 92f, 400f, SoftText);

            const float cellW = 120f, cellH = 104f, gap = 18f;
            var numbers = HudSetup.Rect("Numbers", card, topLeft, topLeft, topLeft, new Vector2((cardW - (cellW * 3f + gap * 2f)) * 0.5f, -128f), new Vector2(cellW * 3f + gap * 2f, cellH * 2f + gap));
            var check = HudSetup.EnsureSprite("Menu/Check", 64, 0, CheckAlpha);
            for (var n = 1; n <= TierRule.Faces; n++)
            {
                var column = (n - 1) % 3;
                var row = (n - 1) / 3;
                NumberButton(numbers, n, new Vector2(column * (cellW + gap), -row * (cellH + gap)), new Vector2(cellW, cellH), shade, check);
            }

            var footer = HudSetup.Text("Footer", card, "Closer rolls give better weapons.", 24f, FontStyles.Normal, TextAlignmentOptions.Center,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 38f), new Vector2(cardW - 40f, 36f));
            footer.color = SoftText;

            // ---- What each roll of the die would give, for the number picked. LobbyController
            // rewrites it as the pick changes and slides Frame to the picked roll; saved here
            // showing a pick of 4.
            const float tiersY = 798f, tiersH = 128f, tiersPad = 10f;
            var tiers = Panel("Tiers", l, cardX, tiersY, cardW, tiersH);
            var span = (cardW - tiersPad * 2f) / TierRule.Faces;
            var middle = new Vector2(0.5f, 0.5f);
            var leftMiddle = new Vector2(0f, 0.5f);
            var frame = HudSetup.Image("Frame", tiers, PlayFace, HudSetup.RoundedOutline);
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = 1.3f;
            HudSetup.Place(frame.rectTransform, leftMiddle, new Vector2(tiersPad + span * 3.5f, 0f), new Vector2(span, tiersH - tiersPad * 2f));
            for (var n = 1; n <= TierRule.Faces; n++)
            {
                var rank = TierRule.Rank(TierRuleKind.ThreeTier, 4, n);
                var cell = HudSetup.Rect($"R{n}", tiers, leftMiddle, leftMiddle, middle,
                    new Vector2(tiersPad + span * (n - 0.5f), 0f), new Vector2(span, tiersH - tiersPad * 2f));
                // Best tier yellow and full size, the next white, the worst fainter and smaller still (as LobbyController).
                var tint = rank == 2 ? PlayFace : new Color(1f, 1f, 1f, rank == 1 ? 0.9f : 0.5f);
                cell.localScale = Vector3.one * (rank == 2 ? 1f : rank == 1 ? 0.88f : 0.78f);
                var number = HudSetup.Text("Number", cell, n.ToString(), 44f, FontStyles.Bold, TextAlignmentOptions.Center, middle, middle, new Vector2(0f, 17f), new Vector2(span, 54f));
                number.color = tint;
                var tier = HudSetup.Text("Tier", cell, $"TIER {rank + 1}", 13.5f, FontStyles.Bold, TextAlignmentOptions.Center, middle, middle, new Vector2(0f, -30f), new Vector2(span, 24f));
                tier.color = tint;
                tier.characterSpacing = 1f;
            }

            // ---- The countdown: bottom centre, by the legs of the character in front (you).
            const float timerH = 104f;
            var timer = Panel("Timer", l, 0f, 0f, cardW, timerH);
            var timerRect = (RectTransform)timer;
            timerRect.anchorMin = timerRect.anchorMax = timerRect.pivot = new Vector2(0.5f, 0f);
            timerRect.anchoredPosition = new Vector2(166f, 166f);
            Line("Label", timer, "MATCH STARTS IN", 25f, FontStyles.Bold, 28f, 42f, 280f, Cream).characterSpacing = 1.5f;
            var value = HudSetup.Text("Value", timer, "00:15", 46f, FontStyles.Bold, TextAlignmentOptions.Right, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, -42f), new Vector2(200f, 60f));
            value.rectTransform.pivot = new Vector2(1f, 0.5f);
            value.color = PlayFace;
            var track = HudSetup.Image("Track", timer, new Color(1f, 1f, 1f, 0.16f), HudSetup.Rounded);
            track.pixelsPerUnitMultiplier = 6f;
            track.rectTransform.anchorMin = track.rectTransform.anchorMax = track.rectTransform.pivot = topLeft;
            track.rectTransform.anchoredPosition = new Vector2(28f, -76f);
            track.rectTransform.sizeDelta = new Vector2(cardW - 56f, 8f);
            var fill = HudSetup.Image("Fill", track.transform, PlayFace, HudSetup.Rounded);
            fill.pixelsPerUnitMultiplier = 6f;
            fill.rectTransform.anchorMin = Vector2.zero;
            fill.rectTransform.anchorMax = new Vector2(0.65f, 1f);
            fill.rectTransform.offsetMin = fill.rectTransform.offsetMax = Vector2.zero;

            // ---- EXIT, under the countdown: back to the main menu. A word with a line under it, no
            // face; the Button tints the word on hover and press. (Path Lobby/ExitSlot/Exit is the
            // contract with LobbyController.)
            var exitSlot = HudSetup.Rect("ExitSlot", l, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(166f, 94f), new Vector2(170f, 60f));
            var exit = HudSetup.Image("Exit", exitSlot, Color.clear, null);
            exit.raycastTarget = true;
            HudSetup.Stretch(exit.rectTransform);
            var exitLabel = HudSetup.Text("Label", exit.transform, "EXIT", 34f, FontStyles.Bold | FontStyles.Underline, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            exitLabel.color = Cream;
            exitLabel.characterSpacing = 3f;
            // It stands on the bright pavement, not on the scrim: the HUD's drop shadow keeps it readable.
            var shadowed = AssetDatabase.LoadAssetAtPath<Material>(HudSetup.TextMaterialPath);
            if (shadowed != null) exitLabel.fontSharedMaterial = shadowed;
            var exitButton = exit.gameObject.AddComponent<Button>();
            exitButton.targetGraphic = exitLabel;
            var exitColors = exitButton.colors;
            exitColors.normalColor = new Color(0.86f, 0.86f, 0.86f);
            exitColors.highlightedColor = Color.white;
            exitColors.selectedColor = exitColors.normalColor;
            exitColors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            exitColors.fadeDuration = 0.06f;
            exitButton.colors = exitColors;
            var exitNav = exitButton.navigation;
            exitNav.mode = Navigation.Mode.None;
            exitButton.navigation = exitNav;

            // ---- Player count, top right.
            var count = HudSetup.Image("Count", l, PanelRim, HudSetup.Rounded);
            count.pixelsPerUnitMultiplier = 0.9f;
            count.rectTransform.anchorMin = count.rectTransform.anchorMax = count.rectTransform.pivot = new Vector2(1f, 1f);
            count.rectTransform.anchoredPosition = new Vector2(-26f, -44f);
            count.rectTransform.sizeDelta = new Vector2(372f, 64f);
            var countBack = HudSetup.Image("Back", count.transform, PanelFill, HudSetup.Rounded);
            countBack.pixelsPerUnitMultiplier = 0.95f;
            HudSetup.Stretch(countBack.rectTransform);
            countBack.rectTransform.offsetMin = new Vector2(3f, 3f);
            countBack.rectTransform.offsetMax = new Vector2(-3f, -3f);
            var people = HudSetup.Image("Icon", count.transform, Cream, HudSetup.EnsureSprite("Menu/People", 96, 0, PeopleAlpha));
            HudSetup.Place(people.rectTransform, new Vector2(0f, 0.5f), new Vector2(52f, 0f), new Vector2(46f, 46f));
            var countText = HudSetup.Text("Text", count.transform, "3 / 12 PLAYERS", 28f, FontStyles.Bold, TextAlignmentOptions.Left, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            countText.rectTransform.offsetMin = new Vector2(96f, 0f);
            countText.color = Cream;
            countText.characterSpacing = 2f;

            lobby.gameObject.SetActive(false);
        }

        /// <summary>One number of the picker. LobbyController recolours Face, the lip and the label, and shows Check, for the chosen one.</summary>
        private static void NumberButton(Transform parent, int number, Vector2 position, Vector2 size, Sprite shade, Sprite check)
        {
            const float lipHeight = 7f;
            var topLeft = new Vector2(0f, 1f);
            var lip = HudSetup.Image($"N{number}", parent, GreenLip, HudSetup.Rounded);
            lip.pixelsPerUnitMultiplier = 0.85f;
            lip.raycastTarget = true;
            lip.rectTransform.anchorMin = lip.rectTransform.anchorMax = lip.rectTransform.pivot = topLeft;
            lip.rectTransform.anchoredPosition = position;
            lip.rectTransform.sizeDelta = size;
            // Scale from the middle when hovered (MenuButtonFx), not from the corner it is placed by.
            lip.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            lip.rectTransform.anchoredPosition = position + new Vector2(size.x * 0.5f, -size.y * 0.5f);

            var face = HudSetup.Image("Face", lip.transform, GreenFace, shade);
            face.type = Image.Type.Sliced;
            face.pixelsPerUnitMultiplier = 1.1f;
            HudSetup.Stretch(face.rectTransform);
            face.rectTransform.offsetMin = new Vector2(0f, lipHeight);

            var label = HudSetup.Text("Label", face.transform, number.ToString(), 56f, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            label.color = Cream;

            var tick = HudSetup.Image("Check", face.transform, PlayText, check);
            HudSetup.Place(tick.rectTransform, new Vector2(1f, 1f), new Vector2(-24f, -24f), new Vector2(30f, 30f));
            tick.gameObject.SetActive(false);

            var button = lip.gameObject.AddComponent<Button>();
            button.targetGraphic = face;
            var colors = button.colors;
            colors.normalColor = new Color(0.94f, 0.94f, 0.94f);
            colors.highlightedColor = Color.white;
            colors.selectedColor = colors.normalColor;
            colors.pressedColor = new Color(0.72f, 0.72f, 0.72f);
            colors.fadeDuration = 0.06f;
            button.colors = colors;
            var nav = button.navigation;
            nav.mode = Navigation.Mode.None;
            button.navigation = nav;
        }

        /// <summary>
        /// The tag over a character's head: name, then the lucky number in a yellow badge. Sized by
        /// its content; pivot at the bottom centre, which LobbyController puts over the head.
        /// </summary>
        private static void BuildTag(Transform parent)
        {
            var rim = HudSetup.Image("Tag", parent, PanelRim, HudSetup.Rounded);
            rim.pixelsPerUnitMultiplier = 1.5f;
            rim.rectTransform.anchorMin = rim.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            rim.rectTransform.pivot = new Vector2(0.5f, 0f);
            rim.rectTransform.sizeDelta = new Vector2(260f, 52f);

            var back = HudSetup.Image("Back", rim.transform, PanelFill, HudSetup.Rounded);
            back.pixelsPerUnitMultiplier = 1.6f;
            HudSetup.Stretch(back.rectTransform);
            back.rectTransform.offsetMin = new Vector2(3f, 3f);
            back.rectTransform.offsetMax = new Vector2(-3f, -3f);
            back.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;

            var layout = rim.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(22, 9, 7, 7);
            layout.spacing = 14f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childControlWidth = layout.childControlHeight = true;
            layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            var fitter = rim.gameObject.AddComponent<ContentSizeFitter>();
            fitter.horizontalFit = fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var name = HudSetup.Text("Name", rim.transform, "PLAYER · YOU", 26f, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            name.color = Cream;
            name.characterSpacing = 2f;

            var badge = HudSetup.Image("Badge", rim.transform, PlayFace, HudSetup.Rounded);
            badge.pixelsPerUnitMultiplier = 2.2f;
            var badgeSize = badge.gameObject.AddComponent<LayoutElement>();
            badgeSize.preferredWidth = badgeSize.minWidth = 40f;
            badgeSize.preferredHeight = badgeSize.minHeight = 38f;
            var number = HudSetup.Text("Number", badge.transform, "4", 26f, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            number.color = PlayText;
        }

        // ---- Character screen (Sahan's mockup, 2026-11-11) -------------------------------------------

        /// <summary>How many outfits the grid has cells for; the screen hides the ones past the catalog's end.</summary>
        public const int OutfitCells = 20;
        private const int OutfitColumns = 4;
        private const float OutfitGap = 12f;
        /// <summary>Height of the grid's window in the card; the rows past it are scrolled to.</summary>
        private const float OutfitGridHeight = 358f;

        public const string TurnIconPath = HudSetup.SpriteFolder + "/Menu/Turn.png";

        /// <summary>
        /// The sign over the character's head that it can be turned: Sahan's icon (Menu/Turn.png,
        /// white on clear). CharacterScreen puts it over the character when the screen opens;
        /// it stays where it is put, it does not follow the idle animation.
        /// </summary>
        private static void BuildTurnMark(Transform screen)
        {
            var old = screen.Find("TurnMark");
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var mark = HudSetup.Image("TurnMark", screen, new Color(1f, 1f, 1f, 0.8f), AssetDatabase.LoadAssetAtPath<Sprite>(TurnIconPath));
            mark.preserveAspect = true;
            mark.rectTransform.anchorMin = mark.rectTransform.anchorMax = mark.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            mark.rectTransform.anchoredPosition = new Vector2(204f, 319f); // where CharacterScreen puts it at 16:9
            mark.rectTransform.sizeDelta = new Vector2(104f, 104f);
            mark.transform.SetSiblingIndex(1); // over the drag area, under everything else
        }

        /// <summary>
        /// Adds the turn mark to UI_Menu's character screen in place (and takes the old "Drag to
        /// rotate" line out), leaving the rest of the prefab alone.
        ///   unity command script eval 'Game.Editor.MenuSetup.RebuildTurnMark();'
        /// </summary>
        public static void RebuildTurnMark()
        {
            var root = PrefabUtility.LoadPrefabContents(UiPath);
            try
            {
                var screen = root.transform.Find("Character");
                var hint = screen.Find("Hint");
                if (hint != null) Object.DestroyImmediate(hint.gameObject);
                BuildTurnMark(screen);
                PrefabUtility.SaveAsPrefabAsset(root, UiPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        /// <summary>
        /// Puts the outfit grid of UI_Menu's character screen back from this code, leaving the rest
        /// of the prefab (and whatever was tuned in it by hand) alone.
        ///   unity command script eval 'Game.Editor.MenuSetup.RebuildOutfitGrid();'
        /// </summary>
        [MenuItem("Lucky Number/Setup/Rebuild Outfit Grid Only")]
        public static void RebuildOutfitGrid()
        {
            HudSetup.EnsureFolder(HudSetup.Folder);
            HudSetup.EnsureSprites();
            var shade = EnsureGradientSprite("Menu/RoundedShade", ShadePixel, ShadeBorder);
            var root = PrefabUtility.LoadPrefabContents(UiPath);
            try
            {
                var card = root.transform.Find("Character/Card");
                var old = card.Find("Outfits");
                var index = old != null ? old.GetSiblingIndex() : card.childCount;
                var width = old != null ? ((RectTransform)old).sizeDelta.x : 544f;
                var left = old != null ? ((RectTransform)old).anchoredPosition.x : 28f;
                if (old != null) Object.DestroyImmediate(old.gameObject);
                BuildOutfitGrid(card, shade, width, left);
                card.Find("Outfits").SetSiblingIndex(index);
                PrefabUtility.SaveAsPrefabAsset(root, UiPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            Debug.Log("[Setup] Outfit grid rebuilt in " + UiPath);
        }

        /// <summary>
        /// The outfit portraits: four to a row in a window that scrolls (wheel or drag), since
        /// there are more outfits than fit. Card/Outfits is the window, Card/Outfits/Content/O0…
        /// the cells (Frame, Thumb, Check).
        /// </summary>
        private static void BuildOutfitGrid(Transform card, Sprite shade, float width, float left)
        {
            var topLeft = new Vector2(0f, 1f);
            var gap = OutfitGap;
            var cell = (width - gap * (OutfitColumns - 1)) / OutfitColumns;
            var rows = (OutfitCells + OutfitColumns - 1) / OutfitColumns;

            // A clear image, so the gaps between the cells take the wheel and the drag too.
            var window = HudSetup.Image("Outfits", card, Color.clear, null);
            window.raycastTarget = true;
            window.rectTransform.anchorMin = window.rectTransform.anchorMax = window.rectTransform.pivot = topLeft;
            window.rectTransform.anchoredPosition = new Vector2(left, -84f);
            window.rectTransform.sizeDelta = new Vector2(width, OutfitGridHeight);
            window.gameObject.AddComponent<RectMask2D>();

            var content = HudSetup.Rect("Content", window.transform, topLeft, new Vector2(1f, 1f), topLeft, Vector2.zero, new Vector2(0f, rows * (cell + gap) - gap));
            var grid = content.transform;

            var scroll = window.gameObject.AddComponent<ScrollRect>();
            scroll.content = (RectTransform)content.transform;
            scroll.viewport = window.rectTransform;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;

            var check = HudSetup.EnsureSprite("Menu/Check", 64, 0, CheckAlpha);
            for (var i = 0; i < OutfitCells; i++)
            {
                var position = new Vector2(i % OutfitColumns * (cell + gap) + cell * 0.5f, -(i / OutfitColumns) * (cell + gap) - cell * 0.5f);

                // The frame is the button: yellow round the outfit being looked at, the card's rim colour otherwise.
                var frame = HudSetup.Image($"O{i}", grid, CardRim, HudSetup.Rounded);
                frame.pixelsPerUnitMultiplier = 1.1f;
                frame.raycastTarget = true;
                frame.rectTransform.anchorMin = frame.rectTransform.anchorMax = topLeft;
                frame.rectTransform.pivot = new Vector2(0.5f, 0.5f);
                frame.rectTransform.anchoredPosition = position;
                frame.rectTransform.sizeDelta = new Vector2(cell, cell);

                var face = HudSetup.Image("Frame", frame.transform, new Color32(0x1E, 0x58, 0x4C, 0xFF), shade);
                face.type = Image.Type.Sliced;
                face.pixelsPerUnitMultiplier = 1.25f;
                HudSetup.Stretch(face.rectTransform);
                face.rectTransform.offsetMin = new Vector2(4f, 4f);
                face.rectTransform.offsetMax = new Vector2(-4f, -4f);

                // The portrait is cut off by the cell's rounded shape.
                var mask = face.gameObject.AddComponent<Mask>();
                mask.showMaskGraphic = true;
                var thumb = HudSetup.Image("Thumb", face.transform, Color.white, null);
                thumb.preserveAspect = true;
                HudSetup.Stretch(thumb.rectTransform);
                thumb.rectTransform.offsetMin = new Vector2(-8f, -14f);
                thumb.rectTransform.offsetMax = new Vector2(8f, 2f);

                // The tick marks the outfit that is equipped.
                var badge = HudSetup.Image("Check", frame.transform, PlayFace, HudSetup.Circle);
                HudSetup.Place(badge.rectTransform, new Vector2(1f, 1f), new Vector2(-21f, -21f), new Vector2(30f, 30f));
                var tick = HudSetup.Image("Tick", badge.transform, PlayText, check);
                HudSetup.Place(tick.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(20f, 20f));
                badge.gameObject.SetActive(false);

                var button = frame.gameObject.AddComponent<Button>();
                button.targetGraphic = face;
                var colors = button.colors;
                colors.normalColor = new Color(0.9f, 0.9f, 0.9f);
                colors.highlightedColor = Color.white;
                colors.selectedColor = colors.normalColor;
                colors.pressedColor = new Color(0.72f, 0.72f, 0.72f);
                colors.fadeDuration = 0.06f;
                button.colors = colors;
                var nav = button.navigation;
                nav.mode = Navigation.Mode.None;
                button.navigation = nav;
            }
        }

        /// <summary>
        /// "Choose your look": a grid of outfit portraits, the name of the one picked, EQUIP, BACK,
        /// and an invisible area over the street to drag the character round by. Hidden in the
        /// prefab; shown by Game.Client.CharacterScreen, which also fills in the portraits from the
        /// outfit catalog. Names it is found by: Character/Card/Outfits/Content/O0… (Frame, Thumb, Check),
        /// Character/Card/Name, Character/Card/State, Character/Card/Equip (Face/Label),
        /// Character/Back, Character/DragArea, Character/TurnMark.
        /// </summary>
        private static void BuildCharacter(Transform root, Sprite shade, Sprite arrow, Sprite logo)
        {
            var topLeft = new Vector2(0f, 1f);
            var screen = HudSetup.Rect("Character", root, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var c = screen.transform;

            TextMeshProUGUI Line(string name, Transform parent, string text, float size, FontStyles style, float x, float y, float w, Color color)
            {
                var t = HudSetup.Text(name, parent, text, size, style, TextAlignmentOptions.Left, topLeft, topLeft, new Vector2(x, -y), new Vector2(w, size * 1.5f));
                t.rectTransform.pivot = new Vector2(0f, 0.5f);
                t.color = color;
                return t;
            }

            // First, so everything else is in front of it: dragging anywhere on the street turns the character.
            var drag = HudSetup.Image("DragArea", c, Color.clear, null);
            drag.raycastTarget = true;
            drag.rectTransform.anchorMin = new Vector2(0.36f, 0f);
            drag.rectTransform.anchorMax = Vector2.one;
            drag.rectTransform.offsetMin = drag.rectTransform.offsetMax = Vector2.zero;

            var small = HudSetup.Image("Logo", c, Color.white, logo);
            small.preserveAspect = true;
            small.rectTransform.anchorMin = small.rectTransform.anchorMax = small.rectTransform.pivot = topLeft;
            small.rectTransform.anchoredPosition = new Vector2(84f, -24f);
            small.rectTransform.sizeDelta = new Vector2(212f, 124f);

            var title = Line("Title", c, "CHARACTER", 64f, FontStyles.Bold, 84f, 180f, 600f, Cream);
            title.characterSpacing = 2f;
            Line("Subtitle", c, "Choose your look.", 30f, FontStyles.Normal, 88f, 230f, 600f, SoftText);

            // ---- The card.
            const float cardX = 85f, cardY = 266f, cardW = 600f, cardH = 672f, pad = 28f;
            var card = HudSetup.Image("Card", c, PanelRim, HudSetup.Rounded);
            card.pixelsPerUnitMultiplier = 0.9f;
            card.raycastTarget = true; // clicks between the cells are not drags
            card.rectTransform.anchorMin = card.rectTransform.anchorMax = card.rectTransform.pivot = topLeft;
            card.rectTransform.anchoredPosition = new Vector2(cardX, -cardY);
            card.rectTransform.sizeDelta = new Vector2(cardW, cardH);
            var cardBack = HudSetup.Image("Back", card.transform, PanelFill, HudSetup.Rounded);
            cardBack.pixelsPerUnitMultiplier = 0.95f;
            HudSetup.Stretch(cardBack.rectTransform);
            cardBack.rectTransform.offsetMin = new Vector2(3f, 3f);
            cardBack.rectTransform.offsetMax = new Vector2(-3f, -3f);
            var k = card.transform;

            Line("Heading", k, "OUTFITS", 34f, FontStyles.Bold, pad + 4f, 46f, 400f, Cream).characterSpacing = 1.5f;

            BuildOutfitGrid(k, shade, cardW - pad * 2f, pad);

            // The grid's window is as tall as the two rows of three it first had: nothing under it moved.
            var gridBottom = 84f + OutfitGridHeight;
            var divider = HudSetup.Image("Divider", k, new Color(PanelRim.r, PanelRim.g, PanelRim.b, 0.6f), null);
            divider.rectTransform.anchorMin = divider.rectTransform.anchorMax = divider.rectTransform.pivot = topLeft;
            divider.rectTransform.anchoredPosition = new Vector2(pad, -(gridBottom + 20f));
            divider.rectTransform.sizeDelta = new Vector2(cardW - pad * 2f, 2f);

            Line("Name", k, "ISLANDER", 40f, FontStyles.Bold, pad + 4f, gridBottom + 60f, 500f, Cream).characterSpacing = 1.5f;
            Line("State", k, "Selected outfit", 25f, FontStyles.Normal, pad + 5f, gridBottom + 100f, 500f, SoftText);

            // EQUIP: the menu's yellow button, placed by hand (the card is not a layout group).
            MenuButton("Equip", k, "EQUIP", 84f, 42f, PlayFace, PlayLip, PlayText, shade, null);
            var equip = (RectTransform)k.Find("Equip");
            equip.anchorMin = equip.anchorMax = new Vector2(0.5f, 0f);
            equip.pivot = new Vector2(0.5f, 0.5f);
            equip.anchoredPosition = new Vector2(0f, 24f + 42f);
            equip.sizeDelta = new Vector2(cardW - pad * 2f, 84f);

            // ---- BACK, as in the lobby.
            var back = HudSetup.Image("Back", c, Color.clear, null);
            back.raycastTarget = true;
            back.rectTransform.anchorMin = back.rectTransform.anchorMax = back.rectTransform.pivot = new Vector2(0f, 0f);
            back.rectTransform.anchoredPosition = new Vector2(60f, 68f);
            back.rectTransform.sizeDelta = new Vector2(220f, 60f);
            var backArrow = HudSetup.Image("Arrow", back.transform, Cream, arrow);
            HudSetup.Place(backArrow.rectTransform, new Vector2(0f, 0.5f), new Vector2(26f, 0f), new Vector2(34f, 34f));
            backArrow.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            var backLabel = HudSetup.Text("Label", back.transform, "BACK", 34f, FontStyles.Bold, TextAlignmentOptions.Left, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            backLabel.rectTransform.offsetMin = new Vector2(58f, 0f);
            backLabel.color = Cream;
            backLabel.characterSpacing = 3f;
            var backButton = back.gameObject.AddComponent<Button>();
            backButton.targetGraphic = backLabel;
            var backColors = backButton.colors;
            backColors.normalColor = new Color(0.9f, 0.9f, 0.9f);
            backColors.highlightedColor = Color.white;
            backColors.selectedColor = backColors.normalColor;
            backColors.pressedColor = new Color(0.7f, 0.7f, 0.7f);
            backColors.fadeDuration = 0.06f;
            backButton.colors = backColors;
            var backNav = backButton.navigation;
            backNav.mode = Navigation.Mode.None;
            backButton.navigation = backNav;

            BuildTurnMark(c);

            screen.gameObject.SetActive(false);
        }

        private static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector2.Distance(p, a + ab * t);
        }

        /// <summary>A tick with round ends.</summary>
        private static float CheckAlpha(int x, int y)
        {
            const float size = 64f;
            var p = new Vector2(x + 0.5f, y + 0.5f);
            var corner = new Vector2(size * 0.40f, size * 0.24f);
            var d = Mathf.Min(SegmentDistance(p, new Vector2(size * 0.16f, size * 0.50f), corner),
                SegmentDistance(p, corner, new Vector2(size * 0.86f, size * 0.80f))) - size * 0.085f;
            return Mathf.Clamp01(0.5f - d);
        }

        /// <summary>Two heads and shoulders, the one behind smaller: "players".</summary>
        private static float PeopleAlpha(int x, int y)
        {
            const float size = 96f;
            var p = new Vector2(x + 0.5f, y + 0.5f);
            float Person(Vector2 head, float headRadius, float shoulderHalfWidth)
            {
                var d = Vector2.Distance(p, head) - headRadius;
                // Shoulders: a wide capsule under the head, cut off flat at the bottom.
                var shoulderY = head.y - headRadius * 2.35f;
                var body = SegmentDistance(p, new Vector2(head.x - shoulderHalfWidth, shoulderY), new Vector2(head.x + shoulderHalfWidth, shoulderY)) - headRadius * 1.05f;
                if (p.y < shoulderY - headRadius * 0.55f) body = 1f;
                return Mathf.Min(d, body);
            }
            var front = Person(new Vector2(size * 0.38f, size * 0.66f), size * 0.15f, size * 0.13f);
            var behind = Person(new Vector2(size * 0.74f, size * 0.62f), size * 0.12f, size * 0.09f);
            // The one behind stops short of the one in front, leaving a gap between them.
            if (front < size * 0.05f) behind = 1f;
            return Mathf.Clamp01(0.5f - Mathf.Min(front, behind));
        }

        /// <summary>A right-pointing triangle with soft edges.</summary>
        private static float ArrowAlpha(int x, int y)
        {
            const float size = 64f;
            var px = (x + 0.5f) / size;
            var py = Mathf.Abs((y + 0.5f) / size - 0.5f) * 2f; // 0 on the centre line, 1 at top/bottom
            var d = (1f - px * 0.92f - 0.06f) - py;              // > 0 inside
            return px < 0.08f ? 0f : Mathf.Clamp01(d * size * 0.5f);
        }

        private static Sprite EnsureLogoSprite()
        {
            var importer = AssetImporter.GetAtPath(LogoPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogError($"[Setup] Logo missing at {LogoPath} (rendered from Art-Source/MenuProps.blend, scene LogoRender).");
                return null;
            }
            if (importer.textureType != TextureImporterType.Sprite || importer.mipmapEnabled)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.maxTextureSize = 2048;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(LogoPath);
        }

        // ---- Preview -------------------------------------------------------------------------------

        /// <summary>
        /// Renders the open Menu scene with the UI prefab on top to a PNG, without Play mode. The
        /// characters are posed for the shot the way MenuController does it at runtime (idle clip,
        /// then the weapon hold) and put back afterwards, so the scene is not changed.
        /// </summary>
        /// <param name="lobby">Draw the lobby instead of the main menu: every slot filled, a tag over each head, the lobby panel.</param>
        /// <param name="character">Draw the character screen: its panel with the outfit portraits, the player's character alone.</param>
        /// <summary>Called with the preview's UI before it is drawn: lets a render add what the game builds in code (the wallet card).</summary>
        public static System.Action<Transform> PreviewExtra;

        public static string RenderPreview(string file, bool withUi = true, bool howTo = false, int width = 1920, int height = 1080, bool lobby = false, bool character = false)
        {
            var cam = Camera.main;
            if (cam == null) return "No camera in the open scene.";
            var scene = EditorSceneManager.GetActiveScene();
            var wasDirty = scene.isDirty;

            var activated = new List<GameObject>();
            var hidden = new List<GameObject>();
            if (lobby)
            {
                foreach (var slot in Object.FindObjectsByType<MenuFighter>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (slot.gameObject.activeSelf) continue;
                    slot.gameObject.SetActive(true);
                    activated.Add(slot.gameObject);
                }
            }

            var restore = new List<(Transform T, Vector3 P, Quaternion R)>();
            var temporary = new List<Object>();
            var holdType = System.Type.GetType("Game.Client.WeaponHoldIk, Game.Client");
            foreach (var fighter in Object.FindObjectsByType<MenuFighter>(FindObjectsSortMode.None))
            {
                var animator = fighter.GetComponentInChildren<Animator>(true);
                if (animator == null || holdType == null) continue;
                foreach (var t in animator.GetComponentsInChildren<Transform>(true)) restore.Add((t, t.localPosition, t.localRotation));

                // Skinning is normally redone once per editor frame, not per Camera.Render: without
                // this a scene that has already been drawn once comes out in the T-pose.
                foreach (var skin in animator.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    skin.forceMatrixRecalculationPerRender = true;
                Component hold = null;
                if (fighter.Weapon != null)
                {
                    hold = animator.gameObject.AddComponent(holdType);
                    hold.hideFlags = HideFlags.DontSave;
                    temporary.Add(hold);
                    holdType.GetMethod("Configure").Invoke(hold, new object[] { fighter.Weapon }); // binds in the T-pose
                }
                var idle = animator.runtimeAnimatorController != null
                    ? animator.runtimeAnimatorController.animationClips.FirstOrDefault(c => c.name.Contains("Idle"))
                    : null;
                if (idle != null) idle.SampleAnimation(animator.gameObject, 0f);
                if (hold != null) holdType.GetMethod("Apply").Invoke(hold, null);
            }

            GameObject ui = null;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(UiPath);
            if (withUi && prefab != null)
            {
                ui = Object.Instantiate(prefab);
                ui.hideFlags = HideFlags.HideAndDontSave;
                var canvas = ui.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceCamera;
                canvas.worldCamera = cam;
                canvas.planeDistance = 0.15f;
                PreviewExtra?.Invoke(ui.transform);
                if (howTo) ui.transform.Find("HowToPanel")?.gameObject.SetActive(true);
                if (character)
                {
                    ui.transform.Find("Buttons")?.gameObject.SetActive(false);
                    ui.transform.Find("Logo")?.gameObject.SetActive(false);
                    var panel = ui.transform.Find("Character");
                    panel?.gameObject.SetActive(true);
                    var catalog = OutfitCatalog.Load();
                    for (var i = 0; panel != null && catalog != null && i < OutfitCells && i < catalog.Count; i++)
                        panel.Find($"Card/Outfits/Content/O{i}/Frame/Thumb").GetComponent<Image>().sprite = catalog.Get(i).Thumbnail;
                    if (panel != null)
                    {
                        panel.Find("Card/Outfits/Content/O0").GetComponent<Image>().color = PlayFace;
                        panel.Find("Card/Outfits/Content/O0/Check").gameObject.SetActive(true);
                    }
                    // The screen shows the player's character alone.
                    foreach (var other in Object.FindObjectsByType<MenuFighter>(FindObjectsSortMode.None).OrderBy(f => f.name).Skip(1))
                    {
                        other.gameObject.SetActive(false);
                        hidden.Add(other.gameObject);
                    }
                }
                if (lobby)
                {
                    ui.transform.Find("Buttons")?.gameObject.SetActive(false);
                    ui.transform.Find("Logo")?.gameObject.SetActive(false);
                    ui.transform.Find("Lobby")?.gameObject.SetActive(true);
                }
            }

            var rt = new RenderTexture(width, height, 24);
            var previousTarget = cam.targetTexture;
            cam.targetTexture = rt;
            try
            {
                Canvas.ForceUpdateCanvases();
                if (lobby && ui != null) PlacePreviewTags(ui.transform, cam);
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                System.IO.File.WriteAllBytes(file, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = previousTarget;
                Object.DestroyImmediate(rt);
                if (ui != null) Object.DestroyImmediate(ui);
                foreach (var o in temporary) Object.DestroyImmediate(o);
                foreach (var go in activated)
                    if (go != null) go.SetActive(false);
                foreach (var go in hidden)
                    if (go != null) go.SetActive(true);
                foreach (var (t, p, r) in restore)
                {
                    if (t == null) continue;
                    t.localPosition = p;
                    t.localRotation = r;
                }
            }
            // Posing touched the scene's objects; if it was clean before, take the saved copy back.
            if (!wasDirty && !string.IsNullOrEmpty(scene.path)) EditorSceneManager.OpenScene(scene.path, OpenSceneMode.Single);
            return file;
        }

        /// <summary>
        /// For the lobby preview: a tag over every slot, placed with the numbers the client uses
        /// (<see cref="LobbyLayout"/>), with stand-in names and numbers, and the picker showing a choice.
        /// </summary>
        private static void PlacePreviewTags(Transform ui, Camera cam)
        {
            var layer = ui.Find("Lobby/Tags") as RectTransform;
            var template = layer != null ? layer.Find("Tag") : null;
            if (template == null) return;

            var slots = Object.FindObjectsByType<MenuFighter>(FindObjectsSortMode.None).OrderBy(f => f.name).ToList();
            var tags = new RectTransform[slots.Count];
            var boxes = new List<LobbyLayout.TagBox>();
            for (var i = slots.Count - 1; i >= 0; i--)
            {
                var tag = (RectTransform)Object.Instantiate(template.gameObject, layer).transform;
                tags[i] = tag;
                var name = (PlayerNames.Get(1 + i * 5 % PlayerNames.Count) ?? "Player").ToUpperInvariant();
                tag.Find("Name").GetComponent<TMP_Text>().text = i == 0 ? $"{name} · YOU" : name;
                tag.Find("Badge/Number").GetComponent<TMP_Text>().text = (1 + (i * 5 + 3) % TierRule.Faces).ToString();
                LayoutRebuilder.ForceRebuildLayoutImmediate(tag);
            }
            for (var i = 0; i < slots.Count; i++)
            {
                var screen = cam.WorldToScreenPoint(slots[i].transform.position + Vector3.up * LobbyLayout.TagHeight);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, screen, cam, out var local);
                var scale = LobbyLayout.TagScale(screen.z);
                tags[i].localScale = Vector3.one * scale;
                boxes.Add(new LobbyLayout.TagBox { Anchor = local, Size = tags[i].rect.size * scale, Distance = screen.z });
            }
            var positions = new Vector2[slots.Count];
            LobbyLayout.ResolveTags(boxes, positions);
            for (var i = 0; i < slots.Count; i++) tags[i].anchoredPosition = positions[i];
            template.gameObject.SetActive(false);

            var chosen = ui.Find("Lobby/Card/Numbers/N4");
            if (chosen != null)
            {
                chosen.GetComponent<Image>().color = PlayLip;
                chosen.Find("Face").GetComponent<Image>().color = PlayFace;
                chosen.Find("Face/Label").GetComponent<TMP_Text>().color = PlayText;
                chosen.Find("Face/Check").gameObject.SetActive(true);
            }
            Canvas.ForceUpdateCanvases();
        }
    }
}
