using Game.Shared;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Game.Editor
{
    /// <summary>
    /// Builds WeaponTest.unity, the weapon test range: a flat fenced floor, a few boxes for cover,
    /// a start point, three dummy spots and a bare NetworkManager. Press Play on it and
    /// Game.Dev's WeaponTestRange does the rest. The sun, the ambient light and the post-processing
    /// volume are the meadow's, so a weapon looks here as it does in a match.
    ///
    /// The scene is in no build. Rebuilding overwrites hand edits to it; everything in it may be
    /// moved, added or deleted by hand (the range finds "PlayerStart" and the children of
    /// "DummySpots" by name).
    ///
    ///   unity command script eval 'Game.Editor.WeaponTestSetup.Build();'
    /// </summary>
    public static class WeaponTestSetup
    {
        public const string ScenePath = "Assets/_Game/Scenes/" + SceneNames.WeaponTest + ".unity";
        private const float HalfExtent = 40f;

        [MenuItem("Lucky Number/Setup/Build Weapon Test Scene (overwrites)")]
        public static void Build()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MainSceneSetup.PrefabPath);
            var prefabList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(MainSceneSetup.DefaultPrefabListPath);
            if (prefab == null || prefabList == null)
            {
                Debug.LogError("[Setup] The Player prefab or the network prefab list is missing; run Lucky Number > Setup > Build Main Scene first.");
                return;
            }

            var ground = MainSceneSetup.EnsureLitMaterial("RangeGround", new Color(0.40f, 0.44f, 0.38f));
            var cover = MainSceneSetup.EnsureLitMaterial("RangeCover", new Color(0.78f, 0.72f, 0.62f));
            var fence = MainSceneSetup.EnsureLitMaterial("RangeFence", new Color(0.30f, 0.32f, 0.34f));

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // The match camera's angle; FollowCamera takes it over once the player has spawned.
            var camera = Camera.main;
            if (camera != null)
            {
                camera.transform.SetPositionAndRotation(new Vector3(0f, 18.7f, -11.7f), Quaternion.Euler(58f, 0f, 0f));
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.farClipPlane = 900f;
                camera.allowHDR = true;
                var data = camera.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = true;
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            }

            MeadowMapSetup.ApplyLighting();
            var volume = new GameObject("Post Processing").AddComponent<Volume>();
            volume.isGlobal = true;
            volume.sharedProfile = MeadowMapSetup.EnsureVolumeProfile();

            var world = new GameObject("World").transform;
            Box(world, "Ground", new Vector3(0f, -0.5f, 0f), new Vector3(HalfExtent * 2f, 1f, HalfExtent * 2f), ground);
            // A fence all round: nothing to fall off, and long shots end on something.
            Box(world, "Fence_N", new Vector3(0f, 1f, HalfExtent), new Vector3(HalfExtent * 2f, 2f, 0.5f), fence);
            Box(world, "Fence_S", new Vector3(0f, 1f, -HalfExtent), new Vector3(HalfExtent * 2f, 2f, 0.5f), fence);
            Box(world, "Fence_E", new Vector3(HalfExtent, 1f, 0f), new Vector3(0.5f, 2f, HalfExtent * 2f), fence);
            Box(world, "Fence_W", new Vector3(-HalfExtent, 1f, 0f), new Vector3(0.5f, 2f, HalfExtent * 2f), fence);

            var obstacles = new GameObject("Obstacles").transform;
            Box(obstacles, "Wall", new Vector3(0f, 1.25f, 12f), new Vector3(10f, 2.5f, 0.5f), cover);
            Box(obstacles, "LowCover", new Vector3(-6f, 0.5f, 5f), new Vector3(3f, 1f, 1f), cover);
            Box(obstacles, "Crate", new Vector3(5.5f, 0.75f, 6f), new Vector3(1.5f, 1.5f, 1.5f), cover);
            Box(obstacles, "Pillar", new Vector3(9f, 1.5f, 1f), new Vector3(1f, 3f, 1f), cover);
            Box(obstacles, "CrateTurned", new Vector3(-9f, 0.6f, 0f), new Vector3(1.2f, 1.2f, 1.2f), cover)
                .transform.localRotation = Quaternion.Euler(0f, 30f, 0f);

            new GameObject("PlayerStart").transform.position = Vector3.zero;

            // Each child gets a standing dummy, facing the way the child faces.
            var spots = new GameObject("DummySpots").transform;
            Spot(spots, "Dummy_1", new Vector3(-3f, 0f, 9f));
            Spot(spots, "Dummy_2", new Vector3(3f, 0f, 9f));
            Spot(spots, "Dummy_3", new Vector3(11f, 0f, 15f));

            // No NetworkBootstrap and no MatchState: without them neither the client's session code
            // nor the server's round loop starts. Scene management is off because this scene is in no build.
            var netGo = new GameObject("NetworkManager");
            var nm = netGo.AddComponent<NetworkManager>();
            var transport = netGo.AddComponent<UnityTransport>();
            transport.UseWebSockets = true;
            transport.UseEncryption = false;
            nm.NetworkConfig.NetworkTransport = transport;
            nm.NetworkConfig.PlayerPrefab = prefab;
            nm.NetworkConfig.TickRate = 30;
            nm.NetworkConfig.ConnectionApproval = false;
            nm.NetworkConfig.EnableSceneManagement = false;
            if (!nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(prefabList))
                nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabList);

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] Built {ScenePath}. Press Play on it; Q / E switch weapon.");
        }

        private static GameObject Box(Transform parent, string name, Vector3 position, Vector3 size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = position;
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            go.isStatic = true;
            return go;
        }

        private static void Spot(Transform parent, string name, Vector3 position)
        {
            var spot = new GameObject(name).transform;
            spot.SetParent(parent, false);
            // Facing the start point.
            spot.SetPositionAndRotation(position, Quaternion.LookRotation(Vector3.back));
        }
    }
}
