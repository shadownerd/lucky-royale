using System.IO;
using System.Linq;
using Game.Shared;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    /// <summary>
    /// Builds Main.unity, the Player prefab, the M1 pistol and the connection profiles from
    /// code so the scene is reproducible and reviewable. Safe to re-run: the scene and the
    /// Player prefab are rebuilt (prefab GUID kept), other assets are reused.
    ///
    ///   unity command script eval 'Game.Editor.MainSceneSetup.BuildMainScene();'
    /// </summary>
    public static class MainSceneSetup
    {
        public const string ScenePath = "Assets/_Game/Scenes/Main.unity";
        public const string PrefabPath = "Assets/_Game/Prefabs/Player.prefab";
        public const string WeaponFolder = "Assets/_Game/Data/Weapons";
        public const string CatalogPath = WeaponFolder + "/WeaponCatalog.asset";
        public const string FxFolder = "Assets/_Game/Prefabs/FX";
        public const string LocalProfilePath = "Assets/_Game/Data/Connection_Local.asset";
        public const string ProductionProfilePath = "Assets/_Game/Data/Connection_Production.asset";
        public const string NavMeshPath = "Assets/_Game/Scenes/Main_NavMesh.asset";
        public const string DefaultPrefabListPath = "Assets/DefaultNetworkPrefabs.asset";

        private const string MaterialFolder = "Assets/_Game/Art/Materials";

        // M0 leftovers removed on rebuild.
        private const string LegacyCubePrefabPath = "Assets/_Game/Prefabs/PlayerCube.prefab";
        private const string LegacyCubeMaterialPath = MaterialFolder + "/PlayerCube.mat";
        private const string LegacyTracerMaterialPath = MaterialFolder + "/Tracer.mat";

        /// <summary>
        /// Remote-player smoothing (M1 tuning item). Lerp keeps a steady time-to-target;
        /// 0.03 s second-phase smoothing removes the "eases to a stop" feel of the M0 defaults
        /// (LegacyLerp, 0.1 s). Change here and rebuild, or tweak live on the prefab.
        /// </summary>
        public const NetworkTransform.InterpolationTypes RemoteInterpolation = NetworkTransform.InterpolationTypes.Lerp;
        public const float RemoteMaxInterpolationTime = 0.03f;

        [MenuItem("Lucky Number/Setup/Build Main Scene")]
        public static void BuildMainScene()
        {
            EnsureFolder("Assets/_Game/Scenes");
            EnsureFolder("Assets/_Game/Prefabs");
            EnsureFolder(WeaponFolder);
            EnsureFolder(FxFolder);
            EnsureFolder(MaterialFolder);

            var local = EnsureProfile(LocalProfilePath, "127.0.0.1", 7777, false);
            var production = EnsureProfile(ProductionProfilePath, "play.sahanrandula.com", 443, true);

            var bodyMat = EnsureLitMaterial("PlayerBody", Color.white);
            var gunMat = EnsureLitMaterial("Gun", new Color(0.12f, 0.12f, 0.14f));
            var penMat = EnsureLitMaterial("PenGround", new Color(0.24f, 0.32f, 0.24f));
            EnsureCircleMaterial();
            EnsureHologramMaterial();
            EnsurePadMaterial();
            EnsurePowerUpIcons();
            EnsureLootModels();
            var catalog = EnsureWeapons();
            var weaponCount = catalog.Count;
            var prefab = BuildPlayerPrefab(bodyMat, gunMat, catalog);
            RemoveLegacyAssets();
            var prefabList = EnsurePrefabList(prefab);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            var camera = Camera.main;
            if (camera != null)
            {
                camera.transform.position = new Vector3(0f, 26f, -17f);
                camera.transform.rotation = Quaternion.Euler(58f, 0f, 0f);
                camera.clearFlags = CameraClearFlags.Skybox;
                camera.farClipPlane = 900f;
            }

            ApplyLighting();
            ApplyMapLook();
            BuildWorld(penMat);
            ApplyMapMatchNumbers(WeaponSetup.EnsureMatchConfig(catalog));

            // Replicated round state (in-scene NetworkObject). It owns the corridor gate.
            var matchGo = new GameObject("MatchState");
            matchGo.AddComponent<NetworkObject>();
            var match = matchGo.AddComponent<MatchState>();
            var matchSo = new SerializedObject(match);
            matchSo.FindProperty("config").objectReferenceValue = WeaponSetup.EnsureMatchConfig(catalog);
            matchSo.ApplyModifiedPropertiesWithoutUndo();

            var netGo = new GameObject("NetworkManager");
            var nm = netGo.AddComponent<NetworkManager>();
            var transport = netGo.AddComponent<UnityTransport>();
            var bootstrap = netGo.AddComponent<NetworkBootstrap>();

            transport.UseWebSockets = true;
            transport.UseEncryption = false;
            transport.ConnectionData = new UnityTransport.ConnectionAddressData
            {
                Address = "127.0.0.1",
                Port = 7777,
                ServerListenAddress = "0.0.0.0",
            };

            nm.NetworkConfig.NetworkTransport = transport;
            nm.NetworkConfig.PlayerPrefab = prefab;
            nm.NetworkConfig.TickRate = 30;
            nm.NetworkConfig.ConnectionApproval = false;
            nm.NetworkConfig.EnableSceneManagement = true;
            if (prefabList != null && !nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(prefabList))
                nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabList);

            var so = new SerializedObject(bootstrap);
            so.FindProperty("defaultProfile").objectReferenceValue = production;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            // In-scene NetworkObjects get their GlobalObjectIdHash from the saved scene; reopen
            // so OnValidate computes it, then save again.
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            MenuSetup.EnsureBuildScenes(); // Menu first (if it exists), then Main
            AssetDatabase.SaveAssets();

            Debug.Log($"[Setup] Built {ScenePath}: prefab={PrefabPath}, weapons={weaponCount}, navmesh={NavMeshPath}, default profile={ProductionProfilePath}");
        }

        /// <summary>
        /// Replaces only the world (map, pen, NavMesh), the lighting and the circle's numbers in the
        /// existing Main.unity. The network objects, the player prefab and the weapons are left as they are.
        /// </summary>
        [MenuItem("Lucky Number/Setup/Rebuild Map Only")]
        public static void RebuildWorld()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogError("[Setup] Leave Play mode before rebuilding the map."); return; }
            for (var i = 0; i < EditorSceneManager.sceneCount; i++)
                if (EditorSceneManager.GetSceneAt(i).isDirty)
                {
                    Debug.LogError($"[Setup] {EditorSceneManager.GetSceneAt(i).path} has unsaved changes; save or discard them before rebuilding the map.");
                    return;
                }
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            var old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "World");
            if (old != null) Object.DestroyImmediate(old);
            ApplyLighting();
            ApplyMapLook();
            BuildWorld(EnsureLitMaterial("PenGround", new Color(0.24f, 0.32f, 0.24f)));
            // The circle belongs to the map's size, so it follows the map.
            ApplyMapMatchNumbers(AssetDatabase.LoadAssetAtPath<MatchConfig>("Assets/_Game/Data/MatchConfig.asset"));
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] Rebuilt the world in {ScenePath}.");
        }

        public const string MapVolumePath = "Assets/_Game/Art/Rendering/MapVolume.asset";
        private const string PcRendererPath = "Assets/Settings/PC_Renderer.asset";

        /// <summary>
        /// The match's look in the open scene: a global post-processing volume (the menu's grade,
        /// lighter, no depth of field), post-processing on the camera, and the Decal renderer
        /// feature on the PC renderer so the map's grime and crack decals draw.
        /// </summary>
        private static void ApplyMapLook()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(MapVolumePath);
            if (profile == null)
            {
                EnsureFolder("Assets/_Game/Art/Rendering");
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, MapVolumePath);
                T Add<T>() where T : VolumeComponent
                {
                    var created = profile.Add<T>(true);
                    created.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
                    AssetDatabase.AddObjectToAsset(created, profile);
                    return created;
                }
                // Written once: after that the asset is Sahan's to tune in the Inspector.
                Add<Tonemapping>().mode.Override(TonemappingMode.Neutral);
                var bloom = Add<Bloom>();
                bloom.threshold.Override(1f); bloom.intensity.Override(0.25f); bloom.scatter.Override(0.6f);
                var colour = Add<ColorAdjustments>();
                colour.postExposure.Override(0.15f); colour.contrast.Override(10f); colour.saturation.Override(16f);
                Add<WhiteBalance>().temperature.Override(8f);
                var vignette = Add<Vignette>();
                vignette.intensity.Override(0.16f); vignette.smoothness.Override(0.45f);
                foreach (var c in profile.components) EditorUtility.SetDirty(c);
                EditorUtility.SetDirty(profile);
                AssetDatabase.SaveAssets();
            }

            if (Map == MapKind.Meadow) profile = MeadowMapSetup.EnsureVolumeProfile();

            var go = GameObject.Find("Post Processing");
            if (UseDemoMap)
            {
                // The Demo scene brings its own global volume.
                if (go != null) Object.DestroyImmediate(go);
            }
            else
            {
                if (go == null) go = new GameObject("Post Processing");
                var volume = go.GetComponent<Volume>() ?? go.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.sharedProfile = profile;
            }

            var camera = Camera.main;
            if (camera != null)
            {
                camera.allowHDR = true;
                var data = camera.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = true;
                data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            }

            // The pack's water shader reads the scene's depth and colour behind it; without these
            // two textures it draws the sea as blotchy sand. Desktop pipeline asset only.
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>("Assets/Settings/PC_RPAsset.asset");
            if (pipeline != null && (!pipeline.supportsCameraDepthTexture || !pipeline.supportsCameraOpaqueTexture))
            {
                pipeline.supportsCameraDepthTexture = true;
                pipeline.supportsCameraOpaqueTexture = true;
                EditorUtility.SetDirty(pipeline);
            }

            // The feature class is internal to URP, so it is made by name.
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(PcRendererPath);
            var type = typeof(UniversalRendererData).Assembly.GetType("UnityEngine.Rendering.Universal.DecalRendererFeature");
            if (renderer == null || type == null) { Debug.LogWarning("[Setup] Could not add the Decal renderer feature; map decals will not draw."); return; }
            if (renderer.rendererFeatures.Any(f => f != null && f.GetType() == type)) return;
            var feature = (ScriptableRendererFeature)ScriptableObject.CreateInstance(type);
            feature.name = "Decal";
            AssetDatabase.AddObjectToAsset(feature, renderer);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
            var so = new SerializedObject(renderer);
            var features = so.FindProperty("m_RendererFeatures");
            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
            var map = so.FindProperty("m_RendererFeatureMap");
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(renderer);
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// The circle and its timing for the 200 m map, written into the existing MatchConfig
        /// asset (its other fields, the weapon pools above all, are left as tuned).
        /// </summary>
        private static void ApplyMapMatchNumbers(MatchConfig config)
        {
            if (config == null) return;
            var fresh = ScriptableObject.CreateInstance<MatchConfig>(); // the code defaults
            config.CircleStartRadius = fresh.CircleStartRadius;
            config.CircleCentreSpread = fresh.CircleCentreSpread;
            config.Circle = fresh.Circle.Select(c => c).ToList();
            Object.DestroyImmediate(fresh);
            EditorUtility.SetDirty(config);
        }

        // ---- World: the map, the warm-up pen, the NavMesh (see PlayArea, MapSetup) --------------

        /// <summary>
        /// Meadow: flat grass with islands of cover (MeadowMapSetup; Sahan's choice, 2026-11-12).
        /// Demo: the Palm City pack's Demo scene (DemoMapSetup), with its own lighting, sky and
        /// post-processing. Town: the code-built seafront town (MapSetup). The last two were built
        /// for a 200 m square: set PlayArea.ArenaHalfExtent to 100 and the circle to match first.
        /// </summary>
        public enum MapKind { Meadow, Demo, Town }

        public const MapKind Map = MapKind.Meadow;
        public const bool UseDemoMap = Map == MapKind.Demo;

        private static void ApplyLighting()
        {
            if (Map == MapKind.Meadow) MeadowMapSetup.ApplyLighting();
            else if (Map == MapKind.Town) MapSetup.ApplyLighting();
        }

        private static void BuildWorld(Material penMat)
        {
            var root = new GameObject("World").transform;
            var pen = PlayArea.PenCenter;
            const float p = PlayArea.PenHalfExtent;

            // The map first (the code-built town leaves a clearing in its tree belt for the pen).
            var keepClear = Rect.MinMaxRect(pen.x - p - 4f, pen.z - p - 4f, pen.x + p + 4f, pen.z + p + 4f);
            if (Map == MapKind.Meadow) MeadowMapSetup.Build(root, keepClear);
            else if (UseDemoMap) DemoMapSetup.Build(root);
            else MapSetup.BuildMap(root, keepClear);

            // The pen: its own fenced square outside the map. Nobody walks between the two; the
            // server teleports players in and out, so there is no corridor or gate any more.
            var penRoot = new GameObject("Pen").transform;
            penRoot.SetParent(root, false);
            Box(penRoot, "PenFloor", new Vector3(pen.x, -0.08f, pen.z), new Vector3(p * 2f, 0.2f, p * 2f), penMat);
            MapSetup.FenceSquare(penRoot, pen, p);

            BakeNavMesh(root.gameObject);
        }

        /// <summary>Bakes walkable ground from the colliders and saves the data next to the scene.</summary>
        private static void BakeNavMesh(GameObject root)
        {
            // Objects were just created and moved in this frame; without a sync the physics shapes
            // the bake reads can still sit at their creation pose (bots spawned inside buildings, 2026-11-08).
            Physics.SyncTransforms();

            // A volume, not "everything": the ground runs on for hundreds of metres past the fence.
            var a = PlayArea.ArenaHalfExtent;
            var south = PlayArea.PenCenter.z - PlayArea.PenHalfExtent - 3f;
            var surface = root.AddComponent<Unity.AI.Navigation.NavMeshSurface>();
            surface.collectObjects = Unity.AI.Navigation.CollectObjects.Volume;
            surface.center = new Vector3(0f, 2f, (a + 3f + south) / 2f);
            surface.size = new Vector3((a + 3f) * 2f, 14f, a + 3f - south);
            surface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
            surface.BuildNavMesh();
            VerifyNavMesh();

            if (AssetDatabase.LoadAssetAtPath<UnityEngine.AI.NavMeshData>(NavMeshPath) != null)
                AssetDatabase.DeleteAsset(NavMeshPath);
            AssetDatabase.CreateAsset(surface.navMeshData, NavMeshPath);
            surface.navMeshData = AssetDatabase.LoadAssetAtPath<UnityEngine.AI.NavMeshData>(NavMeshPath);
        }

        /// <summary>
        /// Reports how much of the map bots can reach from the central crossroads, and checks
        /// the things that must hold: the pen is walkable, the sea is not, the spawn ring works.
        /// </summary>
        private static void VerifyNavMesh()
        {
            var path = new UnityEngine.AI.NavMeshPath();
            if (!UnityEngine.AI.NavMesh.SamplePosition(PlayArea.SpawnAnchor, out var anchor, 10f, UnityEngine.AI.NavMesh.AllAreas))
            {
                Debug.LogError("[Setup] NavMesh: nothing walkable at the central crossroads.");
                return;
            }
            bool Reachable(Vector3 point, float within) =>
                UnityEngine.AI.NavMesh.SamplePosition(point, out var hit, within, UnityEngine.AI.NavMesh.AllAreas)
                && UnityEngine.AI.NavMesh.CalculatePath(anchor.position, hit.position, UnityEngine.AI.NavMesh.AllAreas, path)
                && path.status == UnityEngine.AI.NavMeshPathStatus.PathComplete;

            var rng = new System.Random(5);
            int onMesh = 0, reachable = 0;
            const int samples = 2000;
            for (var i = 0; i < samples; i++)
            {
                var point = PlayArea.RandomArenaPoint(rng, 3f);
                if (!UnityEngine.AI.NavMesh.SamplePosition(point, out _, 1f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                onMesh++;
                if (Reachable(point, 1f)) reachable++;
            }
            var ring = MatchRules.RingPoints(24, MatchRules.SpawnRingRadius, 7f).Count(pt => Reachable(pt, 5f));
            var sea = Map != MapKind.Meadow && UnityEngine.AI.NavMesh.SamplePosition(UseDemoMap ? DemoMapSetup.WaterProbe : MapSetup.SeaProbe, out _, 1.5f, UnityEngine.AI.NavMesh.AllAreas);
            var levels = 0; // walkable ground outside the street-level band
            foreach (var v in UnityEngine.AI.NavMesh.CalculateTriangulation().vertices)
                if (UseDemoMap && PlayArea.IsInArena(v) && (v.y < PlayArea.MinGroundY - 0.4f || v.y > PlayArea.MaxGroundY + 0.4f)) levels++;
            var bridge = !UseDemoMap || (Reachable(DemoMapSetup.BridgeProbe, 1f) && Reachable(DemoMapSetup.EstateProbe, 2f));
            var pen = UnityEngine.AI.NavMesh.SamplePosition(PlayArea.PenCenter, out _, 1f, UnityEngine.AI.NavMesh.AllAreas);
            var outside = Reachable(new Vector3(0f, 0f, PlayArea.ArenaHalfExtent + 2.5f), 1f);
            var message = $"[Setup] NavMesh: {onMesh * 100 / samples}% of the map is walkable, {(onMesh == 0 ? 0 : reachable * 100 / onMesh)}% of that is reachable from the crossroads; "
                + $"{ring}/24 spawn ring points reachable within 5 m; sea walkable={sea}; pen walkable={pen}; outside the fence reachable={outside}; bridge and estate gate passable={bridge}; NavMesh points off street level={levels}.";
            if (sea || !pen || outside || !bridge || levels > 0 || onMesh == 0 || reachable * 100 / onMesh < 90) Debug.LogError(message);
            else Debug.Log(message);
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

        // ---- Player prefab -------------------------------------------------------------------

        /// <summary>Rebuilds only the Player prefab (GUID kept), leaving Main.unity and the NavMesh alone.</summary>
        [MenuItem("Lucky Number/Setup/Rebuild Player Prefab")]
        public static void RebuildPlayerPrefab()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WeaponCatalog>(CatalogPath);
            if (catalog == null)
            {
                Debug.LogError("[Setup] Weapon catalog missing; run Build Main Scene first.");
                return;
            }
            BuildPlayerPrefab(EnsureLitMaterial("PlayerBody", Color.white), EnsureLitMaterial("Gun", new Color(0.12f, 0.12f, 0.14f)), catalog);
            AssetDatabase.SaveAssets();
            Debug.Log("[Setup] Player prefab rebuilt.");
        }

        private static GameObject BuildPlayerPrefab(Material bodyMat, Material gunMat, WeaponCatalog catalog)
        {
            var go = new GameObject("Player");

            var visual = new GameObject("Visual").transform;
            visual.SetParent(go.transform, false);

            if (CharacterSetup.PacksPresent)
            {
                CharacterSetup.AddCharacter(visual);
            }
            else
            {
                Debug.LogWarning("[Setup] Synty packs not found; Player prefab built with the placeholder capsule.");
                var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                body.name = "Body";
                Object.DestroyImmediate(body.GetComponent<Collider>());
                body.transform.SetParent(visual, false);
                body.transform.localPosition = new Vector3(0f, 1f, 0f);
                body.transform.localScale = new Vector3(0.9f, 1f, 0.9f);
                body.GetComponent<Renderer>().sharedMaterial = bodyMat;

                var gun = GameObject.CreatePrimitive(PrimitiveType.Cube);
                gun.name = "Gun";
                Object.DestroyImmediate(gun.GetComponent<Collider>());
                gun.transform.SetParent(visual, false);
                gun.transform.localPosition = new Vector3(0.25f, PlayerAvatar.EyeHeight, 0.55f);
                gun.transform.localScale = new Vector3(0.15f, 0.15f, 0.7f);
                gun.GetComponent<Renderer>().sharedMaterial = gunMat;
            }

            var cc = go.AddComponent<CharacterController>();
            cc.height = 2f;
            cc.radius = 0.45f;
            cc.center = new Vector3(0f, 1f, 0f);
            cc.stepOffset = 0.3f;
            cc.skinWidth = 0.05f;

            go.AddComponent<NetworkObject>();

            var nt = go.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
            nt.Interpolate = true;
            nt.SyncRotAngleX = false;
            nt.SyncRotAngleZ = false;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.PositionInterpolationType = RemoteInterpolation;
            nt.RotationInterpolationType = RemoteInterpolation;
            nt.PositionLerpSmoothing = true;
            nt.RotationLerpSmoothing = true;
            nt.PositionMaxInterpolationTime = RemoteMaxInterpolationTime;
            nt.RotationMaxInterpolationTime = RemoteMaxInterpolationTime;

            var avatar = go.AddComponent<PlayerAvatar>();
            var so = new SerializedObject(avatar);
            so.FindProperty("catalog").objectReferenceValue = catalog;
            so.FindProperty("visualRoot").objectReferenceValue = visual;
            so.ApplyModifiedPropertiesWithoutUndo();
            EnsureHitBox(go);

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
            Object.DestroyImmediate(go);
            return prefab;
        }

        // The hit box: one size for everybody. The bodies are up to 0.67 m deep and 1.9 m tall and
        // hold their weapon out in front; this covers the body with a hand's width to spare and
        // most of the arms. The walking capsule (the CharacterController, radius 0.45) is unchanged.
        public const string HitBoxName = "HitBox";
        public const float HitBoxRadius = 0.6f;
        public const float HitBoxHeight = 2.1f;

        /// <summary>Adds (or resizes) the "HitBox" child of a Player root and tells its PlayerAvatar and CharacterController about it.</summary>
        private static void EnsureHitBox(GameObject player)
        {
            EnsureLayerName(PhysicsLayers.HitBox, "HitBox");

            var child = player.transform.Find(HitBoxName);
            if (child == null)
            {
                child = new GameObject(HitBoxName).transform;
                child.SetParent(player.transform, false);
            }
            child.gameObject.layer = PhysicsLayers.HitBox;
            // Not "??": a missing component is a fake null that the operator does not see.
            if (!child.TryGetComponent<CapsuleCollider>(out var capsule)) capsule = child.gameObject.AddComponent<CapsuleCollider>();
            capsule.direction = 1;
            capsule.radius = HitBoxRadius;
            capsule.height = HitBoxHeight;
            capsule.center = new Vector3(0f, HitBoxHeight * 0.5f, 0f);
            capsule.isTrigger = false;

            player.GetComponent<CharacterController>().excludeLayers |= 1 << PhysicsLayers.HitBox;
            var so = new SerializedObject(player.GetComponent<PlayerAvatar>());
            so.FindProperty("hitBox").objectReferenceValue = capsule;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Puts the hit box on the existing Player prefab in place, without rebuilding the rest of it.</summary>
        [MenuItem("Lucky Number/Setup/Add Hit Box To Player Prefab")]
        public static void AddHitBoxToPlayerPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                EnsureHitBox(root);
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.SaveAssets();
        }

        private static void EnsureLayerName(int layer, string name)
        {
            var manager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            var slot = manager.FindProperty("layers").GetArrayElementAtIndex(layer);
            if (slot.stringValue == name) return;
            if (!string.IsNullOrEmpty(slot.stringValue))
                Debug.LogWarning($"[Setup] Layer {layer} was '{slot.stringValue}'; it is now '{name}'.");
            slot.stringValue = name;
            manager.ApplyModifiedPropertiesWithoutUndo();
        }

        private static NetworkPrefabsList EnsurePrefabList(GameObject playerPrefab)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(DefaultPrefabListPath);
            if (list == null) return null;

            foreach (var stale in list.PrefabList.Where(p => p.Prefab == null).ToList())
                list.Remove(stale);
            if (!list.Contains(playerPrefab))
                list.Add(new NetworkPrefab { Prefab = playerPrefab });

            EditorUtility.SetDirty(list);
            return list;
        }

        private static void RemoveLegacyAssets()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(LegacyCubePrefabPath) != null)
                AssetDatabase.DeleteAsset(LegacyCubePrefabPath);
            if (AssetDatabase.LoadAssetAtPath<Material>(LegacyCubeMaterialPath) != null)
                AssetDatabase.DeleteAsset(LegacyCubeMaterialPath);
            if (AssetDatabase.LoadAssetAtPath<Material>(LegacyTracerMaterialPath) != null)
                AssetDatabase.DeleteAsset(LegacyTracerMaterialPath);
        }

        // ---- Data assets ---------------------------------------------------------------------

        /// <summary>
        /// The M1.5 test weapons: a fast straight bullet, a slow splash rocket and a lobbed rock.
        /// Numbers are only written when an asset is first created, so hand-tuning in the
        /// Inspector survives a rebuild; visuals and the catalog are always refreshed.
        /// Catalog order is the network id: append, never reorder.
        /// </summary>
        private static WeaponCatalog EnsureWeapons() => WeaponSetup.EnsureWeapons(false);

        internal static WeaponDefinition EnsureWeapon(string assetName, System.Action<WeaponDefinition> firstTimeValues)
        {
            var path = $"{WeaponFolder}/{assetName}.asset";
            var w = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(path);
            if (w != null) return w;
            w = ScriptableObject.CreateInstance<WeaponDefinition>();
            firstTimeValues(w);
            AssetDatabase.CreateAsset(w, path);
            return w;
        }

        /// <summary>A collider-free mesh (optionally with a trail) used as a projectile or impact visual.</summary>
        internal static GameObject BuildFxPrefab(string name, PrimitiveType shape, Vector3 scale, Material mat, Material trailMat, Color trailColor, float trailWidth, float trailTime)
        {
            var go = GameObject.CreatePrimitive(shape);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.localScale = scale;
            var renderer = go.GetComponent<Renderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            if (trailMat != null && trailTime > 0f)
            {
                var trail = go.AddComponent<TrailRenderer>();
                trail.sharedMaterial = trailMat;
                trail.time = trailTime;
                // Trail width is in world units, independent of the stretched mesh scale.
                trail.widthMultiplier = trailWidth;
                trail.startColor = trailColor;
                trail.endColor = new Color(trailColor.r, trailColor.g, trailColor.b, 0f);
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                trail.minVertexDistance = 0.1f;
            }

            var path = $"{FxFolder}/{name}.prefab";
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab;
        }

        private static ConnectionProfile EnsureProfile(string path, string address, ushort port, bool tls)
        {
            var asset = AssetDatabase.LoadAssetAtPath<ConnectionProfile>(path);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<ConnectionProfile>();
                AssetDatabase.CreateAsset(asset, path);
            }
            asset.Address = address;
            asset.Port = port;
            asset.UseEncryption = tls;
            EditorUtility.SetDirty(asset);
            return asset;
        }

        /// <summary>
        /// Renders the open scene from the game camera's angle (58° pitch, 22 m) to a PNG through
        /// the active URP renderer, so the look can be checked without Play mode.
        /// An instance of the Player prefab is dropped at <paramref name="focus"/> for scale.
        /// </summary>
        public static string RenderScenePreview(string file, Vector3 focus, float distance = 22f, int width = 1280, int height = 720)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MainSceneSetup.PrefabPath);
            var player = prefab != null ? Object.Instantiate(prefab, focus, Quaternion.Euler(0f, 30f, 0f)) : null;
            if (player != null) player.hideFlags = HideFlags.HideAndDontSave;

            var camGo = new GameObject("PreviewCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            var rotation = Quaternion.Euler(58f, 0f, 0f);
            camGo.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * distance, rotation);
            var main = Camera.main;
            if (main != null)
            {
                cam.fieldOfView = main.fieldOfView;
                cam.clearFlags = main.clearFlags;
                cam.backgroundColor = main.backgroundColor;
            }
            // With the scene's post-processing, as the game camera draws it.
            cam.allowHDR = true;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            var rt = new RenderTexture(width, height, 24);
            cam.targetTexture = rt;
            try
            {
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
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(camGo);
                if (player != null) Object.DestroyImmediate(player);
            }
            return file;
        }

        internal static Material EnsureLitMaterial(string name, Color color)
        {
            var path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", 0.1f);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        internal static Material EnsureUnlitMaterial(string name, Color color)
        {
            var path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetColor("_BaseColor", color);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>
        /// Sprites/Default honours Trail/LineRenderer vertex colours (fade-out) and works under URP.
        /// Referenced through weapon assets, so the shader ships in the WebGL build.
        /// </summary>
        internal static Material EnsureSpriteMaterial(string name)
        {
            var path = $"{MaterialFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Sprites/Default"));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>
        /// Material for the circle's wall, loaded at runtime by Game.Client.CircleView. Sprites/Default:
        /// always in a build, alpha-blended, two-sided and tinted by vertex colour, which is all the wall needs.
        /// </summary>
        public static Material EnsureCircleMaterial()
        {
            const string folder = "Assets/_Game/Art/Resources";
            const string path = folder + "/CircleWall.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/_Game/Art", "Resources");
            mat = new Material(Shader.Find("Sprites/Default"));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>The power-up icons' hologram material (Resources/Hologram, shader Game/Hologram); Game.Client.PowerUpPadsView loads it.</summary>
        public static Material EnsureHologramMaterial()
        {
            const string folder = "Assets/_Game/Art/Resources";
            const string path = folder + "/Hologram.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            var shader = Shader.Find("Game/Hologram");
            if (shader == null)
            {
                Debug.LogError("[Setup] Shader Game/Hologram not found (Assets/_Game/Art/Shaders/Hologram.shader).");
                return null;
            }
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/_Game/Art", "Resources");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>The power-up pads' plate material (Resources/PowerUpPad: URP Lit, no gloss); Game.Client.PowerUpPadsView tints it per part.</summary>
        public static Material EnsurePadMaterial()
        {
            const string folder = "Assets/_Game/Art/Resources";
            const string path = folder + "/PowerUpPad.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/_Game/Art", "Resources");
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetFloat("_Smoothness", 0f);
            mat.SetFloat("_SpecularHighlights", 0f);
            mat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            mat.SetColor("_BaseColor", new Color(0.20f, 0.22f, 0.26f));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        /// <summary>
        /// Resources/PowerUpIconSet: the power-up icon models (Art/Models/PowerUps/SM_PowerUp_*.fbx,
        /// exported by Art-Source/power_up_icons.py) by kind. Run again after a new export.
        /// </summary>
        /// <summary>Resources/LootModelSet: the chest and the pile of cash the client draws (GAME_DESIGN.md §4.6).</summary>
        public static LootModelSet EnsureLootModels()
        {
            const string folder = "Assets/_Game/Art/Resources";
            const string path = folder + "/" + LootModelSet.ResourceName + ".asset";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/_Game/Art", "Resources");
            var set = AssetDatabase.LoadAssetAtPath<LootModelSet>(path);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<LootModelSet>();
                AssetDatabase.CreateAsset(set, path);
            }

            GameObject Model(string assetPath)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                if (prefab == null) Debug.LogWarning($"[Setup] Loot model '{assetPath}' not found.");
                return prefab;
            }
            // The orange case, not the pirate chest: it reads from the game camera and suits the town.
            set.Chest = Model("Assets/Synty/PolygonGeneric/Prefabs/Props/SM_Gen_Prop_Chest_02.prefab");
            set.Pile = Model("Assets/Synty/PolygonPalmCity/Prefabs/Props/SM_Prop_Money_Pile_01.prefab");
            set.Stack = Model("Assets/Synty/PolygonPalmCity/Prefabs/Props/SM_Prop_Money_Stack_01.prefab");
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssetIfDirty(set);
            return set;
        }

        public static PowerUpIconSet EnsurePowerUpIcons()
        {
            const string folder = "Assets/_Game/Art/Resources";
            const string path = folder + "/" + PowerUpIconSet.ResourceName + ".asset";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder("Assets/_Game/Art", "Resources");
            var set = AssetDatabase.LoadAssetAtPath<PowerUpIconSet>(path);
            if (set == null)
            {
                set = ScriptableObject.CreateInstance<PowerUpIconSet>();
                AssetDatabase.CreateAsset(set, path);
            }

            Mesh Model(string name)
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>($"Assets/_Game/Art/Models/PowerUps/SM_PowerUp_{name}.fbx");
                if (mesh == null) Debug.LogWarning($"[Setup] Power-up icon model '{name}' not found.");
                return mesh;
            }
            set.Shield = Model("Shield");
            set.UnlimitedAmmo = Model("UnlimitedAmmo");
            set.Speed = Model("Speed");
            set.Damage = Model("Damage");
            set.Heal = Model("Heal");
            EditorUtility.SetDirty(set);
            AssetDatabase.SaveAssetIfDirty(set);
            return set;
        }

        internal static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
