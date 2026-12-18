using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// Obstacle sections (Sahan, 2026-11-12): the map's cover is not single props dropped at
    /// random but a handful of designed set pieces, each made of many items arranged on purpose:
    /// one or two big masses that are the actual cover, medium pieces leaning on them, small
    /// things lying about, a little planting. Each is a prefab in Prefabs/Sections; the map
    /// builder scatters instances of them and turns each to a random heading.
    ///
    /// The prefabs are written by <see cref="Build"/> only when they do not exist, so a section
    /// can be rearranged by hand in the prefab and survives a map rebuild. Pass force to
    /// rewrite them from the code here.
    ///
    /// In a section +Z is the front. Shots fly at 1.2 m: a piece is cover from about 1.6 m up.
    /// Pieces placed with <c>solid: false</c> lose their colliders and are walked through.
    /// </summary>
    public static class SectionSetup
    {
        public const string Folder = "Assets/_Game/Prefabs/Sections";
        private const string Palm = "Assets/Synty/PolygonPalmCity/Prefabs/";
        private const string Generic = "Assets/Synty/PolygonGeneric/Prefabs/";
        private const string Royale = "Assets/PolygonBattleRoyale/Prefabs/";

        /// <summary>One section: its prefab name, the radius of ground it takes up, whether it belongs on a beach, and whether it is a landmark (placed half as often).</summary>
        public readonly struct Section
        {
            public readonly string Name; public readonly float Radius; public readonly bool Beach; public readonly bool Landmark; public readonly System.Action Lay;
            public Section(string name, float radius, bool beach, System.Action lay, bool landmark = false) { Name = name; Radius = radius; Beach = beach; Lay = lay; Landmark = landmark; }
            public string Path => $"{Folder}/Section_{Name}.prefab";
        }

        public static readonly Section[] All =
        {
            new("BusStop", 4.6f, false, BusStop),
            new("ParkedCars", 5.2f, false, ParkedCars),
            new("DeliveryDrop", 4.8f, false, DeliveryDrop),
            new("BackAlley", 4.2f, false, BackAlley),
            new("RoadWorks", 5.0f, false, RoadWorks),
            new("MarketRow", 4.4f, false, MarketRow),
            new("JuiceBar", 5.0f, false, JuiceBar, true),
            new("FountainSquare", 5.4f, false, FountainSquare, true),
            new("BeachCamp", 4.8f, true, BeachCamp),
            new("LifeguardPost", 5.0f, true, LifeguardPost),
            new("BonfireCircle", 4.6f, true, BonfireCircle),
            new("PalmRocks", 4.8f, true, PalmRocks),
            new("SurfTrip", 4.8f, true, SurfTrip),
        };

        private static Transform _root;

        [MenuItem("Lucky Number/Setup/Rewrite Obstacle Sections (overwrites hand edits)")]
        public static void Rewrite() => Build(true);

        /// <summary>Makes the section prefabs that are missing; with <paramref name="force"/>, all of them again.</summary>
        public static void Build(bool force = false)
        {
            MainSceneSetup.EnsureFolder(Folder);
            var made = 0;
            foreach (var section in All)
            {
                if (!force && AssetDatabase.LoadAssetAtPath<GameObject>(section.Path) != null) continue;
                // Assembled in a preview scene, so the open scene is never touched.
                var scene = EditorSceneManager.NewPreviewScene();
                try
                {
                    var root = new GameObject("Section_" + section.Name);
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
                    _root = root.transform;
                    section.Lay();
                    PrefabUtility.SaveAsPrefabAsset(root, section.Path);
                    made++;
                }
                finally
                {
                    EditorSceneManager.ClosePreviewScene(scene);
                }
            }
            if (made > 0) Debug.Log($"[Setup] Obstacle sections: {made} prefab(s) written to {Folder}.");
        }

        // ---- The sections ----------------------------------------------------------------------

        /// <summary>A bus shelter with its bench, backed by a billboard; lamp, bin, paper stand, hydrant.</summary>
        private static void BusStop()
        {
            City("Props/SM_Prop_Billboard_01", 0f, -1.9f, 0f);              // 6.4 x 3.5 m: the big cover
            City("Props/SM_Prop_Shelter_01", 0.2f, 0.2f, 0f);               // 3.3 x 2.2 x 2.2 m
            City("Props/SM_Prop_Bench_Seat_01", 0.2f, 0.1f, 0f);
            City("Props/SM_Prop_Trash_Bin_01", 2.6f, 0.4f, 10f);
            City("Props/SM_Prop_Newspaper_Stand_01", -2.3f, 0.5f, -8f);
            City("Props/SM_Prop_Street_Lamp_03", -3.3f, -1.2f, 0f);
            City("Props/SM_Prop_Fire_Hydrant_01", 3.3f, 1.9f, 30f);
            City("Props/SM_Prop_Planter_01", 3.5f, -1.4f, 0f);
            City("Environment/SM_Env_Bush_03", 3.5f, -1.4f, 40f, 0.8f, 0.45f, false);
            City("Props/SM_Prop_Street_Sign_01", -1.7f, 2.4f, 15f);
            City("Environment/SM_Env_Bush_01", -3.2f, 1.6f, 0f, 0.8f, 0f, false);
        }

        /// <summary>Two cars nose to tail at an angle, meters and bollards along the kerb side, cones where one pulled out.</summary>
        private static void ParkedCars()
        {
            City("Vehicles/SM_Veh_Sedan_01_Preset_Taxi", -1.4f, 0.6f, 8f);  // 5.6 m long, 1.6 m tall
            City("Vehicles/SM_Veh_Suv_01", 1.7f, -0.6f, 186f);              // 5.7 m long, 2.4 m tall
            City("Props/SM_Prop_Parking_Meter_01", -3.0f, 2.2f, 90f);
            City("Props/SM_Prop_Parking_Meter_01", -3.1f, -1.4f, 90f);
            for (var i = 0; i < 4; i++) City("Props/SM_Prop_Bollard_01", 3.6f, -3.0f + i * 1.5f, 0f);
            City("Props/SM_Prop_Cone_01", 0.2f, 3.9f, 0f);
            City("Props/SM_Prop_Cone_01", -1.2f, 4.1f, 40f);
            City("Props/SM_Prop_Cone_02", 1.3f, 3.6f, 0f, 1f, 0f, false);
            City("Props/SM_Prop_Barrier_01", 0.4f, -4.1f, 170f);
            City("Props/SM_Prop_Trash_Bag_01", -3.2f, 0.5f, 20f, 1f, 0f, false);
        }

        /// <summary>A delivery van with its load half unpacked: crates in a stepped stack, a pallet, barriers round the work.</summary>
        private static void DeliveryDrop()
        {
            City("Vehicles/SM_Veh_Van_01", -1.2f, 0f, 0f);                  // 6.1 m long, 2.2 m tall
            Crate(1.5f, -1.6f, 6f, 1.7f);
            Crate(1.6f, 0.2f, -4f, 1.7f);
            Crate(1.55f, -0.7f, 20f, 1.0f, 1.7f);                           // on top of the two
            Crate(3.0f, -0.6f, 28f, 1.25f);
            Crate(1.9f, 1.9f, 50f, 1.0f);
            Put(Royale + "Props/SM_Prop_Pallet_01", 3.2f, 1.5f, 15f);
            Put(Royale + "Props/SM_Prop_PalletStack_01", 2.9f, -2.5f, -10f);
            City("Props/SM_Prop_Barrier_01", 0.6f, 3.7f, 5f);
            City("Props/SM_Prop_Barrier_01", -1.6f, 3.9f, -12f);
            City("Props/SM_Prop_Cone_01", -3.0f, 3.2f, 0f);
            City("Props/SM_Prop_Junk_Cardboard_01", 3.4f, 3.2f, 35f, 0.8f, 0f, false);
        }

        /// <summary>Two dumpsters in an L with bins, bags and rubbish spilling out, a crate and pallets against the back.</summary>
        private static void BackAlley()
        {
            City("Props/SM_Prop_Trash_Bin_03", -0.6f, -0.9f, 0f);           // 2.4 x 1.8 x 1.4 m
            City("Props/SM_Prop_Trash_Bin_03", 1.7f, 0.5f, 90f);
            City("Props/SM_Prop_Trash_Bin_01", -2.5f, -0.7f, -10f);         // 1.6 m
            City("Props/SM_Prop_Trash_Bin_02", -2.6f, 0.6f, 25f);
            Crate(0.2f, -2.5f, 12f, 1.7f);
            Put(Royale + "Props/SM_Prop_PalletStack_01", 1.9f, -2.0f, 80f);
            City("Props/SM_Prop_Trash_Bag_01", -0.9f, 0.5f, 0f, 1f, 0f, false);
            City("Props/SM_Prop_Trash_Bag_01", -0.2f, 0.8f, 130f, 0.9f, 0f, false);
            City("Props/SM_Prop_Trash_Bag_Open_01", 0.4f, 1.6f, 60f, 1f, 0f, false);
            City("Props/SM_Prop_RubbishPile_01", -1.5f, 1.7f, 20f, 1.2f, 0f, false);
            City("Props/SM_Prop_Junk_Cardboard_01", 0.4f, 2.9f, -25f, 0.8f, 0f, false);
            City("Props/SM_Prop_Cone_01", 3.0f, 2.4f, 0f);
            City("Props/SM_Prop_Barrier_01", 3.3f, -1.3f, 80f);
        }

        /// <summary>A works pickup behind a line of barriers and cones, materials stacked beside it. No hedges or other plant walls anywhere (Sahan, 2026-11-12).</summary>
        private static void RoadWorks()
        {
            City("Vehicles/SM_Veh_Pickup_01_Preset_Construction", -1.3f, -0.4f, 12f); // 6.9 m long, 2.3 m tall
            // The long barrier runs 2.5 m from its pivot along local -X.
            City("Props/SM_Prop_Barrier_03", 0.6f, 3.6f, 4f);
            City("Props/SM_Prop_Barrier_03", 3.3f, 3.3f, -14f);
            City("Props/SM_Prop_Barrier_01", 4.1f, 1.6f, 80f);
            City("Props/SM_Prop_Barrier_01", -3.2f, 3.4f, 20f);
            City("Props/SM_Prop_Cone_01", 4.3f, 0.1f, 0f);
            City("Props/SM_Prop_Cone_01", 4.2f, -1.4f, 30f);
            City("Props/SM_Prop_Cone_01", -2.0f, 4.3f, 0f);
            City("Props/SM_Prop_Cone_02", 1.4f, 4.6f, 0f, 1f, 0f, false);
            Crate(2.0f, -0.6f, -6f, 1.7f);
            Crate(2.2f, -2.3f, 18f, 1.25f);
            Put(Royale + "Props/SM_Prop_PalletStack_01", 0.6f, -3.7f, 8f);
            Put(Royale + "Props/SM_Prop_Wirespool_01", 2.6f, 1.4f, 40f);
            City("Props/SM_Prop_Trash_Bag_01", -3.4f, -2.2f, 0f, 1f, 0f, false);
        }

        /// <summary>A market counter with stands either side, two tables in front, one under a parasol, stock in crates behind.</summary>
        private static void MarketRow()
        {
            City("Props/SM_Prop_Counter_01", 1.3f, -0.4f, 0f);              // 2.6 x 2.3 m, runs along -X from its pivot
            City("Props/SM_Prop_Shop_Stand_03", -2.2f, 0f, 20f);
            City("Props/SM_Prop_Shop_Stand_05", 2.4f, 0.1f, -20f);
            City("Props/SM_Prop_Sunglasses_Stand_01", -3.0f, 1.2f, 40f);
            City("Props/SM_Prop_Shop_Stand_01", 3.2f, 1.3f, -40f);
            City("Props/SM_Prop_ATM_01", 3.4f, -1.0f, -90f);
            City("Props/SM_Prop_Umbrella_01", -2.0f, 2.3f, 0f);             // one parasol, off to the side so the stalls show
            City("Props/SM_Prop_Table_05", -1.6f, 1.9f, 0f);
            City("Props/SM_Prop_Table_05", 1.6f, 1.9f, 0f);
            Crate(-0.9f, -2.0f, 8f, 1.7f);
            Crate(0.7f, -2.1f, -14f, 1.25f);
            Crate(-2.3f, -1.7f, 30f, 1.0f);
            City("Props/SM_Prop_Menu_Stand_01", 0f, 3.6f, 180f);
        }

        /// <summary>The pineapple juice cart with picnic tables under umbrellas, a menu board, coolers and bins.</summary>
        private static void JuiceBar()
        {
            City("Vehicles/SM_Veh_Juice_Cart_01", -1.0f, -0.8f, 20f);       // 4 m across, 6 m tall
            City("Props/SM_Prop_Table_Outdoor_01", 2.6f, 1.4f, 30f);
            City("Props/SM_Prop_Umbrella_01", 2.6f, 1.4f, 0f);
            City("Props/SM_Prop_Table_Outdoor_01", 0.6f, 3.4f, -60f);
            City("Props/SM_Prop_Menu_Stand_01", -2.4f, 2.4f, 150f);
            City("Props/SM_Prop_Trash_Bin_01", 2.9f, -1.6f, 0f);
            City("Props/SM_Prop_Drinks_Cooler_01", -3.4f, 0.2f, 70f);
            City("Props/SM_Prop_Drinks_Cooler_02", 1.9f, -2.7f, 10f);
            Crate(-0.2f, -3.6f, 15f, 1.7f);
            Crate(-1.7f, -3.7f, -20f, 1.0f);
            City("Props/SM_Prop_Planter_02", 4.0f, -0.2f, 0f);
            City("Environment/SM_Env_Tree_Palm_Sapling_01", 4.0f, -0.2f, 0f, 0.9f, 0.5f, false);
        }

        /// <summary>The fountain with four benches facing it and planters between them.</summary>
        private static void FountainSquare()
        {
            City("Props/SM_Prop_Fountain_01", 0f, 0f, 0f);                  // 4.8 m across
            for (var i = 0; i < 4; i++)
            {
                var a = (45f + i * 90f) * Mathf.Deg2Rad;
                City("Props/SM_Prop_Bench_Seat_01", Mathf.Sin(a) * 4.0f, Mathf.Cos(a) * 4.0f, 45f + i * 90f + 180f);
                var b = i * 90f * Mathf.Deg2Rad;
                City("Props/SM_Prop_Planter_01", Mathf.Sin(b) * 4.4f, Mathf.Cos(b) * 4.4f, 0f);
                City("Environment/SM_Env_Bush_03", Mathf.Sin(b) * 4.4f, Mathf.Cos(b) * 4.4f, i * 50f, 0.75f, 0.5f, false);
            }
        }

        /// <summary>Two umbrellas with loungers, a cooler and a stereo between them, towels, a sandcastle, a boulder at the back.</summary>
        private static void BeachCamp()
        {
            City("Props/SM_Prop_Umbrella_01", -1.2f, 0.2f, 0f);
            City("Props/SM_Prop_Deck_Chair_01", -1.9f, 0.2f, 170f);
            City("Props/SM_Prop_Beach_Chair_01", -0.4f, 0.5f, 195f);
            City("Props/SM_Prop_Umbrella_02", 2.2f, -0.6f, 30f);
            City("Props/SM_Prop_Beach_Chair_02", 2.3f, -0.2f, 150f);
            City("Props/SM_Prop_Drinks_Cooler_02", 0.6f, -0.5f, 15f);
            City("Props/SM_Prop_Stereo_01", 0.7f, 0.4f, 200f, 1f, 0f, false);
            City("Props/SM_Prop_Towel_01", -0.2f, 2.8f, 12f, 1f, 0.01f, false);
            City("Props/SM_Prop_Towel_02", 1.4f, 2.6f, -8f, 1f, 0.01f, false);
            City("Props/SM_Prop_Beach_Ball_01", 2.9f, 2.2f, 0f, 1f, 0.25f, false);
            City("Props/SM_Prop_Sandcastle_01", -3.0f, 2.4f, 40f);
            City("Props/SM_Prop_Bucket_01", -2.0f, 3.2f, 0f, 1f, 0f, false);
            City("Props/SM_Prop_Spade_01", -2.4f, 3.5f, 60f, 1f, 0f, false);
            Rock(-0.6f, -2.8f, 30f, 2.3f);
            Rock(1.2f, -3.1f, 200f, 1.9f);
            SmallRock(-2.4f, -2.6f, 80f);
            City("Environment/SM_Env_Tree_Palm_Sapling_02", 2.6f, -3.0f, 0f, 1f, 0f, false);
        }

        /// <summary>The lifeguard hut with flags at its front corners, boards laid out in a row, a rescue buoy, floats.</summary>
        private static void LifeguardPost()
        {
            City("Props/SM_Prop_Shelter_02", 0f, -0.6f, 0f);                // 4 x 3.1 x 4 m
            City("Props/SM_Prop_Lifeguard_Flag_01", 2.6f, 2.0f, 0f);
            City("Props/SM_Prop_Lifeguard_Flag_02", -2.6f, 2.0f, 180f);
            City("Props/SM_Prop_Beach_Chair_02", 0f, -0.4f, 180f);
            for (var i = 0; i < 3; i++)
                City(i == 1 ? "Props/SM_Prop_PaddleBoard_01" : "Props/SM_Prop_Surfboard_02", 3.3f + i * 0.95f, -1.0f, 6f - i * 5f, 1f, 0.25f, false);
            City("Props/SM_Prop_Rescue_Buoy_01", 1.4f, 2.6f, 50f, 1f, 0f, false);
            City("Props/SM_Prop_Inflatable_01", -3.4f, -0.4f, 0f);
            City("Props/SM_Prop_Inflatable_05", -3.6f, -2.2f, 30f, 1f, 0f, false);
            City("Props/SM_Prop_Drinks_Cooler_01", -1.6f, 2.2f, 20f);
            Rock(-1.2f, -3.6f, 110f, 2.0f);
            SmallRock(0.6f, -3.9f, 10f);
        }

        /// <summary>A bonfire ringed by benches and a log, a boulder and a crate at its back as the cover, young palms at the corners.</summary>
        private static void BonfireCircle()
        {
            City("Props/SM_Prop_Bonfire_01", 0f, 0.4f, 0f);
            for (var i = 0; i < 3; i++)
            {
                var a = (-70f + i * 70f) * Mathf.Deg2Rad;
                City("Props/SM_Prop_Pier_Bench_01", Mathf.Sin(a) * 2.2f, 0.4f + Mathf.Cos(a) * 2.2f, -70f + i * 70f + 180f);
            }
            Put(Generic + "Environment/SM_Gen_Env_Log_02", -2.1f, -0.9f, 60f);
            Rock(0.3f, -2.6f, 45f, 2.4f);
            Rock(2.1f, -2.0f, 160f, 1.9f);
            Crate(-1.7f, -2.7f, 20f, 1.7f);
            SmallRock(3.2f, -0.6f, 0f);
            City("Props/SM_Prop_Stereo_01", 2.3f, 0.2f, 240f, 1f, 0f, false);
            City("Props/SM_Prop_Drinks_Cooler_02", -2.8f, 1.2f, 100f);
            City("Environment/SM_Env_Tree_Palm_Sapling_02", -3.3f, -2.2f, 0f, 1.2f, 0f, false);
            City("Environment/SM_Env_Tree_Palm_Sapling_03", 3.4f, -2.6f, 0f, 1f, 0f, false);
        }

        /// <summary>Three boulders packed together under two leaning palms, smaller rocks and bushes round the foot.</summary>
        private static void PalmRocks()
        {
            Rock(-0.7f, 0.1f, 20f, 2.6f);
            Rock(1.2f, -0.4f, 130f, 2.1f);
            Rock(0.1f, 1.7f, 250f, 1.9f);
            SmallRock(2.5f, 0.9f, 0f);
            SmallRock(-2.3f, 1.4f, 90f);
            SmallRock(1.9f, -2.0f, 200f);
            City("Environment/SM_Env_Tree_Palm_01", -1.9f, -1.6f, 0f);
            City("Environment/SM_Env_Tree_Palm_03", 2.6f, -1.0f, 140f, 0.85f);
            City("Environment/SM_Env_Bush_02", -2.8f, 0.2f, 0f, 0.9f, 0f, false);
            City("Environment/SM_Env_Bush_02", 1.6f, 2.6f, 80f, 0.8f, 0f, false);
            City("Environment/SM_Env_Bush_01", -1.2f, 3.0f, 0f, 0.8f, 0f, false);
            City("Environment/SM_Env_Tree_Palm_Sapling_01", 3.3f, 1.8f, 0f, 1f, 0f, false);
        }

        /// <summary>A beach buggy pulled up by a jet ski on the sand, boards and gear unloaded beside them, a rock behind.</summary>
        private static void SurfTrip()
        {
            City("Vehicles/SM_Veh_Buggy_01", -1.3f, -0.2f, 15f);            // 3.9 m long, 1.8 m tall
            City("Vehicles/SM_Veh_Jetski_01", 1.8f, 0.6f, -25f);
            City("Props/SM_Prop_Surfboard_01", 0.3f, 2.6f, 80f, 1f, 0.25f, false);
            City("Props/SM_Prop_Surfboard_01_Alt_01", 0.5f, 3.4f, 86f, 1f, 0.25f, false);
            City("Props/SM_Prop_BoogieBoard_01", -1.8f, 2.8f, 20f, 1f, 0.02f, false);
            City("Props/SM_Prop_Drinks_Cooler_02", -3.0f, 1.4f, 70f);
            City("Props/SM_Prop_Towel_01", 3.4f, 2.6f, 30f, 1f, 0.01f, false);
            City("Props/SM_Prop_Beach_Chair_01", 3.3f, -1.2f, 240f);
            City("Props/SM_Prop_Umbrella_02", 3.6f, -0.2f, 0f);
            Rock(0.6f, -2.8f, 70f, 2.2f);
            SmallRock(-1.2f, -3.0f, 0f);
            City("Environment/SM_Env_Tree_Palm_Sapling_01", -3.2f, -2.4f, 0f, 1.2f, 0f, false);
            City("Environment/SM_Env_Bush_02", -2.6f, -3.2f, 0f, 0.8f, 0f, false);
        }

        // ---- Helpers ---------------------------------------------------------------------------

        private static GameObject City(string name, float x, float z, float yaw, float scale = 1f, float y = 0f, bool solid = true) =>
            Put(Palm + name, x, z, yaw, scale, y, solid);

        private static GameObject Put(string path, float x, float z, float yaw, float scale = 1f, float y = 0f, bool solid = true)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path + ".prefab");
            if (prefab == null) { Debug.LogError($"[Setup] Obstacle sections: missing prefab {path}."); return new GameObject("Missing"); }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _root);
            go.transform.localPosition = new Vector3(x, y, z);
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = prefab.transform.localScale * scale;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = true;
            if (!solid)
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            return go;
        }

        /// <summary>The pack's 0.9 m crate scaled to <paramref name="side"/> metres; <paramref name="y"/> stacks it.</summary>
        private static void Crate(float x, float z, float yaw, float side, float y = 0f) =>
            Put(Generic + "Props/SM_Gen_Prop_Crate_03", x, z, yaw, side / 0.9f, y);

        // The compact rocks: about as wide as they are tall.
        private static readonly string[] BigRocks = { "Rock_04", "Rock_08", "Rock_09", "Rock_10" };
        private static readonly string[] SmallRocks = { "Rock_01", "Rock_02", "Rock_03" };

        /// <summary>A boulder <paramref name="height"/> metres tall, sunk a little, in the light stone material. Which rock it is follows from where it stands.</summary>
        private static void Rock(float x, float z, float yaw, float height)
        {
            var go = Put(Generic + "Environment/SM_Gen_Env_" + BigRocks[Mathf.Abs(Mathf.RoundToInt(x * 7f + z * 13f)) % BigRocks.Length], x, z, yaw);
            var renderers = go.GetComponentsInChildren<Renderer>();
            var bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            go.transform.localScale = Vector3.one * (height + 0.25f) / bounds.size.y;
            go.transform.localPosition += Vector3.down * 0.25f;
            MeadowMapSetup.Stone(go);
        }

        private static void SmallRock(float x, float z, float yaw) =>
            MeadowMapSetup.Stone(Put(Generic + "Environment/SM_Gen_Env_" + SmallRocks[Mathf.Abs(Mathf.RoundToInt(x * 5f + z * 11f)) % SmallRocks.Length], x, z, yaw, 0.85f, -0.08f));

        /// <summary>
        /// Renders every section from the game camera's angle into one sheet, for checking the
        /// arrangements without Play mode. Each cell is labelled by its place in <see cref="All"/>.
        /// </summary>
        public static string RenderSheet(string file, int cell = 512)
        {
            const int columns = 4;
            var rows = (All.Length + columns - 1) / columns;
            var sheet = new Texture2D(columns * cell, rows * cell, TextureFormat.RGB24, false);
            var rt = new RenderTexture(cell, cell, 24);
            var camGo = new GameObject("SectionCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            cam.targetTexture = rt; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.72f, 0.62f, 0.45f); cam.fieldOfView = 30f;
            var rotation = Quaternion.Euler(58f, 0f, 0f);
            try
            {
                for (var i = 0; i < All.Length; i++)
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(All[i].Path);
                    if (prefab == null) continue;
                    var at = new Vector3(0f, 3000f, 0f);
                    var go = Object.Instantiate(prefab, at, Quaternion.identity);
                    go.hideFlags = HideFlags.HideAndDontSave;
                    var focus = at + Vector3.up * 1f;
                    camGo.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * 26f, rotation);
                    cam.Render();
                    RenderTexture.active = rt;
                    sheet.ReadPixels(new Rect(0, 0, cell, cell), i % columns * cell, (rows - 1 - i / columns) * cell);
                    RenderTexture.active = null;
                    Object.DestroyImmediate(go);
                }
                sheet.Apply();
                System.IO.File.WriteAllBytes(file, sheet.EncodeToJPG(88));
            }
            finally
            {
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(sheet);
            }
            return file;
        }
    }
}
