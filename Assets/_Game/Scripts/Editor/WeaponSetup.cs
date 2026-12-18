using System.Collections.Generic;
using Game.Shared;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// The weapon set for the lucky-number mechanic (GAME_DESIGN.md §4.4): weapon definitions,
    /// the catalog, model prefabs made from the Synty pack, how each is held, and the
    /// MatchConfig with the three tier pools.
    ///
    /// What is overwritten on a re-run:
    /// - gameplay numbers (damage, speed, …): only when the asset is first created, so Inspector
    ///   tuning survives;
    /// - model and hold data: only while a weapon has no model yet, unless
    ///   <c>overwriteHold</c> is true (used while tuning grips from code);
    /// - catalog order: always (ids are positions; append new weapons at the end);
    /// - MatchConfig pools: only when the asset is first created.
    ///
    ///   unity command script eval 'Game.Editor.WeaponSetup.Apply(false);'
    /// </summary>
    public static class WeaponSetup
    {
        public const string ConfigPath = "Assets/_Game/Data/MatchConfig.asset";
        public const string ModelFolder = "Assets/_Game/Prefabs/Weapons";
        private const string PackWeapons = "Assets/PolygonBattleRoyale/Prefabs/Weapons/SM_Wep_";

        private enum Hold { None, Pistol, Long, Shoulder, Melee, Throw, Fists }

        /// <summary>Where a thrown rock leaves the hand, in character space. Must stay equal to PlayerAvatar.ThrowPoint, which bots and old servers use.</summary>
        private static readonly Vector3 ThrowPoint = new(0.28f, 1.45f, 0.35f);
        private const string RockSource = "Assets/PolygonBattleRoyale/Prefabs/Environments/SM_Env_Rock_01.prefab";

        /// <summary>Menu / CLI entry: weapons, models, config, and the config reference on the open scene's MatchState.</summary>
        [MenuItem("Lucky Number/Setup/Create Weapons And Pools")]
        public static void ApplyFromMenu() => Apply(false);

        public static void Apply(bool overwriteHold)
        {
            var catalog = EnsureWeapons(overwriteHold);
            var config = EnsureMatchConfig(catalog);

            var state = Object.FindAnyObjectByType<MatchState>();
            if (state != null)
            {
                var so = new SerializedObject(state);
                var prop = so.FindProperty("config");
                if (prop.objectReferenceValue != config)
                {
                    prop.objectReferenceValue = config;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    EditorSceneManager.MarkSceneDirty(state.gameObject.scene);
                    EditorSceneManager.SaveScene(state.gameObject.scene);
                }
            }
            else
            {
                Debug.LogWarning("[Setup] No MatchState in the open scene; open Main.unity and run again to link the MatchConfig.");
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] Weapons: {catalog.Count} in catalog, config at {ConfigPath}.");
        }

        public const string HitFxPath = MainSceneSetup.FxFolder + "/BulletHit.prefab";

        /// <summary>
        /// What a bullet leaves where it lands: a burst of a dozen small bright cubes thrown back
        /// the way the shot came, falling and shrinking away (Game.Client's ProjectileEffects turns
        /// it to face the shooter and plays it). Made once; after that the prefab is Sahan's to
        /// tune in the Inspector, and this leaves it alone. Delete the prefab to get this one back.
        /// </summary>
        public static GameObject EnsureHitFx()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(HitFxPath);
            if (existing != null) return existing;

            var go = new GameObject("BulletHit");
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.duration = 0.5f;
            main.loop = false;
            main.playOnAwake = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3f, 8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.gravityModifier = 1.6f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Local;
            main.maxParticles = 32;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 12) });

            // A cone along +Z: ProjectileEffects points +Z back along the shot.
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 38f;
            shape.radius = 0.03f;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0f));

            var spin = ps.rotationOverLifetime;
            spin.enabled = true;
            spin.separateAxes = true;
            spin.x = new ParticleSystem.MinMaxCurve(-8f, 8f);
            spin.y = new ParticleSystem.MinMaxCurve(-8f, 8f);
            spin.z = new ParticleSystem.MinMaxCurve(-8f, 8f);

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Mesh;
            renderer.mesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            // Brighter than white, so the map's bloom gives it a little glow.
            renderer.sharedMaterial = MainSceneSetup.EnsureUnlitMaterial("FxHit", new Color(2.4f, 1.8f, 0.7f));
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, HitFxPath);
            Object.DestroyImmediate(go);
            return prefab;
        }

        public static WeaponCatalog EnsureWeapons(bool overwriteHold)
        {
            MainSceneSetup.EnsureFolder(MainSceneSetup.WeaponFolder);
            MainSceneSetup.EnsureFolder(MainSceneSetup.FxFolder);
            MainSceneSetup.EnsureFolder(ModelFolder);

            var trailMat = MainSceneSetup.EnsureSpriteMaterial("Trail");
            var bulletFx = MainSceneSetup.BuildFxPrefab("Bullet", PrimitiveType.Sphere, new Vector3(0.14f, 0.14f, 0.45f), MainSceneSetup.EnsureUnlitMaterial("FxBullet", new Color(1f, 0.92f, 0.45f)), trailMat, new Color(1f, 0.9f, 0.4f), 0.08f, 0.07f);
            var rocketFx = MainSceneSetup.BuildFxPrefab("Rocket", PrimitiveType.Cube, new Vector3(0.25f, 0.25f, 0.7f), MainSceneSetup.EnsureUnlitMaterial("FxRocket", new Color(0.75f, 0.2f, 0.15f)), trailMat, new Color(1f, 0.6f, 0.2f), 0.22f, 0.25f);
            var rockFx = MainSceneSetup.BuildFxPrefab("Rock", PrimitiveType.Sphere, Vector3.one * 0.4f, MainSceneSetup.EnsureLitMaterial("FxRock", new Color(0.45f, 0.42f, 0.4f)), null, Color.clear, 0f, 0f);
            var sparkFx = MainSceneSetup.BuildFxPrefab("Spark", PrimitiveType.Sphere, Vector3.one * 0.45f, MainSceneSetup.EnsureUnlitMaterial("FxSpark", new Color(1f, 0.95f, 0.7f)), null, Color.clear, 0f, 0f);
            var hitFx = EnsureHitFx();
            var rpgRocketFx = WeaponFxSetup.EnsureRocket();
            var blastFx = WeaponFxSetup.EnsureExplosion();
            var meleeHitFx = WeaponFxSetup.EnsureMeleeHit();
            var rockHitFx = WeaponFxSetup.EnsureRockHit();
            // Guns do not all land alike: the pistol's cubes, sparks for the fast guns, a puff per
            // shotgun pellet, a heavy burst for the sniper and the revolver.
            var sparkHitFx = WeaponFxSetup.EnsureSparkHit();
            var pelletHitFx = WeaponFxSetup.EnsurePelletHit();
            var heavyHitFx = WeaponFxSetup.EnsureHeavyHit();
            var flareFx = WeaponFxSetup.EnsureFlare();
            var flareBurstFx = WeaponFxSetup.EnsureFlareBurst();
            var grenadeFx = WeaponFxSetup.EnsureGrenade();
            var explosionFx = MainSceneSetup.BuildFxPrefab("Explosion", PrimitiveType.Sphere, Vector3.one, MainSceneSetup.EnsureUnlitMaterial("FxExplosion", new Color(1f, 0.55f, 0.15f)), null, Color.clear, 0f, 0f);

            var list = new List<WeaponDefinition>();

            WeaponDefinition Add(string asset, System.Action<WeaponDefinition> firstTime, GameObject projectile, GameObject impact,
                Hold hold, string packModel = null, Vector3 modelOffset = default, System.Action<WeaponDefinition> holdTweak = null)
            {
                var w = MainSceneSetup.EnsureWeapon(asset, firstTime);
                w.ProjectileVisual = projectile;
                w.ImpactVisual = impact;
                if (overwriteHold || w.Model == null)
                {
                    w.Model = packModel != null ? EnsureModel(asset.Replace("Weapon_", "W_"), packModel, modelOffset) : null;
                    ApplyHold(w, hold);
                    holdTweak?.Invoke(w);
                }
                // Barrel tip from the model's size, unless it has been set by hand already.
                if (w.Model != null && !w.Melee && !w.Thrown && (overwriteHold || w.Muzzle == DefaultMuzzle))
                    w.Muzzle = MuzzleOf(w.Model);
                EditorUtility.SetDirty(w);
                list.Add(w);
                return w;
            }

            // ---- ids 0–2 existed before M3; keep their order ------------------------------------
            Add("Weapon_Pistol", w =>
            {
                w.DisplayName = "Pistol";
                w.FireInterval = 0.25f; w.Automatic = true;
                w.Speed = 40f; w.Radius = 0.12f; w.Range = 25f;
                w.Damage = 20; w.MoveSpeedFactor = 0.95f;
            }, bulletFx, hitFx, Hold.Pistol, "Pistol_Heavy_01");

            var rpg = Add("Weapon_TestRocket", w =>
            {
                w.FireInterval = 1f; w.Automatic = false;
                w.Speed = 28f; w.Radius = 0.25f; w.Range = 30f;
                // A direct hit kills (the one hit takes no splash on top); the blast alone does not.
                w.Damage = 100; w.SplashRadius = 3.5f; w.SplashDamage = 70; w.SplashHurtsShooter = true;
                w.MoveSpeedFactor = 0.78f;
            }, rpgRocketFx, blastFx, Hold.Shoulder, "RPG_01");
            rpg.DisplayName = "RPG"; // was "Rocket (test)" before the pools existed

            var rock = Add("Weapon_Rock", w =>
            {
                w.DisplayName = "Rock";
                w.FireInterval = 0.6f; w.Automatic = false;
                // Nearly flat: it tops out at 1.7 m, head height, and comes down at the end of its range.
                w.Speed = 16f; w.LaunchAngle = 5f; w.Gravity = 4f; w.Radius = 0.2f; w.Range = 22f;
                w.Damage = 25;
            }, EnsureRock("ThrownRock", MainSceneSetup.FxFolder, 0.3f, true), rockHitFx, Hold.None);
            // Held cocked by the right shoulder and thrown (Game.Client's WeaponView / WeaponHoldIk).
            rock.Thrown = true;
            if (overwriteHold || rock.Model == null)
            {
                rock.Model = EnsureRock("W_Rock", ModelFolder, 0.2f, true);
                ApplyHold(rock, Hold.Throw);
            }

            // ---- M3 ----------------------------------------------------------------------------
            // A melee swing is a short, fat, invisible projectile: same server path as a bullet.
            void Swing(WeaponDefinition w, string name, int damage, float interval, float reach)
            {
                w.DisplayName = name; w.Melee = true;
                w.FireInterval = interval; w.Automatic = true;
                w.Speed = 22f; w.Radius = 0.55f; w.Range = reach;
                w.Damage = damage;
            }

            // No model, but the arms are posed: a guard, and a punch per attack (Game.Client's WeaponView / WeaponHoldIk).
            Add("Weapon_Fists", w => Swing(w, "Fists", 12, 0.45f, 1.9f), null, meleeHitFx, Hold.Fists).BareHands = true;
            Add("Weapon_Bat", w => Swing(w, "Bat", 30, 0.6f, 2.4f), null, meleeHitFx, Hold.Melee, "Bat_01", new Vector3(0f, -0.12f, 0f));
            Add("Weapon_Machete", w => Swing(w, "Machete", 40, 0.55f, 2.3f), null, meleeHitFx, Hold.Melee, "Machete_01", new Vector3(0f, 0.06f, 0f));
            Add("Weapon_Pan", w => Swing(w, "Frying Pan", 35, 0.7f, 2.2f), null, meleeHitFx, Hold.Melee, "Pan_01", new Vector3(0f, 0.42f, 0f));

            Add("Weapon_Sniper", w =>
            {
                w.DisplayName = "Sniper";
                w.FireInterval = 1.4f; w.Automatic = false;
                w.Speed = 90f; w.Radius = 0.1f; w.Range = 70f;
                w.Damage = 90;
            }, bulletFx, heavyHitFx, Hold.Long, "Sniper_01", default, w => w.LeftWrist.z = 0.36f);

            Add("Weapon_FlareGun", w =>
            {
                w.DisplayName = "Flare Gun";
                w.FireInterval = 1f; w.Automatic = false;
                w.Speed = 20f; w.LaunchAngle = 8f; w.Gravity = 6f; w.Radius = 0.2f; w.Range = 30f;
                w.Damage = 30; w.SplashRadius = 1.5f; w.SplashDamage = 15; w.SplashHurtsShooter = true;
            }, flareFx, flareBurstFx, Hold.Pistol, "Pistol_Flare_01");

            Add("Weapon_Revolver", w =>
            {
                w.DisplayName = "Revolver";
                w.FireInterval = 0.45f; w.Automatic = false;
                w.Speed = 48f; w.Radius = 0.12f; w.Range = 30f;
                w.Damage = 34; w.MoveSpeedFactor = 0.93f;
            }, bulletFx, heavyHitFx, Hold.Pistol, "Pistol_Revolver_01");

            Add("Weapon_Shotgun", w =>
            {
                w.DisplayName = "Shotgun";
                w.FireInterval = 0.85f; w.Automatic = false;
                w.Pellets = 7; w.SpreadDegrees = 18f;
                w.Speed = 36f; w.Radius = 0.1f; w.Range = 13f;
                w.Damage = 12; w.MoveSpeedFactor = 0.88f;
            }, bulletFx, pelletHitFx, Hold.Long, "Shotgun_01", default, w => w.LeftWrist.z = 0.38f);

            Add("Weapon_SMG", w =>
            {
                w.DisplayName = "SMG";
                w.FireInterval = 0.08f; w.Automatic = true;
                w.SpreadDegrees = 7f;
                w.Speed = 40f; w.Radius = 0.1f; w.Range = 20f;
                w.Damage = 9; w.MoveSpeedFactor = 0.9f;
            }, bulletFx, sparkHitFx, Hold.Long, "SubMGun_01", default, w => w.LeftWrist.z = 0.20f);

            Add("Weapon_AssaultRifle", w =>
            {
                w.DisplayName = "Assault Rifle";
                w.FireInterval = 0.1f; w.Automatic = true;
                w.SpreadDegrees = 3f;
                w.Speed = 52f; w.Radius = 0.11f; w.Range = 34f;
                w.Damage = 16; w.MoveSpeedFactor = 0.82f;
            }, bulletFx, sparkHitFx, Hold.Long, "Rifle_Assault_01");

            Add("Weapon_GrenadeLauncher", w =>
            {
                w.DisplayName = "Grenade Launcher";
                w.FireInterval = 0.9f; w.Automatic = false;
                w.Speed = 19f; w.LaunchAngle = 22f; w.Gravity = 18f; w.Radius = 0.22f; w.Range = 30f;
                w.Damage = 60; w.SplashRadius = 3.2f; w.SplashDamage = 55; w.SplashHurtsShooter = true;
                w.MoveSpeedFactor = 0.8f;
            }, grenadeFx, blastFx, Hold.Long, "Grenade_Launcher_01", default, w => w.LeftWrist.z = 0.28f);

            Add("Weapon_MachineGun", w =>
            {
                w.DisplayName = "Machine Gun";
                w.FireInterval = 0.06f; w.Automatic = true;
                w.SpreadDegrees = 9f;
                w.Speed = 46f; w.Radius = 0.11f; w.Range = 30f;
                w.Damage = 11; w.MoveSpeedFactor = 0.72f;
            }, bulletFx, sparkHitFx, Hold.Long, "MachineGun_01", default, w => w.LeftWrist.z = 0.34f);

            var catalog = AssetDatabase.LoadAssetAtPath<WeaponCatalog>(MainSceneSetup.CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<WeaponCatalog>();
                AssetDatabase.CreateAsset(catalog, MainSceneSetup.CatalogPath);
            }
            catalog.Weapons = list.ToArray();
            EditorUtility.SetDirty(catalog);
            return catalog;
        }

        // ---- Holds -------------------------------------------------------------------------------
        //
        // All in character space / weapon space as documented on WeaponDefinition. The weapon's
        // origin is its grip and +Z its barrel; a marker is a wrist (+Z toward the knuckles,
        // +Y out of the back of the hand). Tuned by eye with CharacterSetup.RenderPosePreview.

        private static void ApplyHold(WeaponDefinition w, Hold hold)
        {
            // Right hand wrapped round a roughly vertical grip, from behind and the right.
            w.RightWrist = new Vector3(0.03f, -0.01f, -0.08f);
            w.RightFingers = new Vector3(-0.15f, -0.25f, 1f);
            w.RightBackOfHand = new Vector3(1f, 0.3f, 0f);
            w.MountEuler = Vector3.zero;

            switch (hold)
            {
                case Hold.Pistol:
                    // Both fists on the grip, arms out in front of the upper chest.
                    w.MountPosition = new Vector3(0.02f, 1.38f, 0.58f);
                    w.TwoHanded = true;
                    w.LeftWrist = new Vector3(-0.06f, -0.07f, -0.06f);
                    w.LeftFingers = new Vector3(0.75f, 0.1f, 0.65f);
                    w.LeftBackOfHand = new Vector3(-0.6f, -0.5f, 0.6f);
                    break;

                case Hold.Long:
                    // Stock toward the right shoulder, left hand cupped under the fore-end.
                    w.MountPosition = new Vector3(0.13f, 1.30f, 0.30f);
                    w.TwoHanded = true;
                    w.LeftWrist = new Vector3(-0.07f, -0.05f, 0.30f);
                    w.LeftFingers = new Vector3(1f, 0.25f, 0.15f);
                    w.LeftBackOfHand = new Vector3(-0.35f, -1f, 0f);
                    break;

                case Hold.Shoulder:
                    // Tube resting on the right shoulder.
                    w.MountPosition = new Vector3(0.19f, 1.47f, 0.22f);
                    w.TwoHanded = true;
                    w.LeftWrist = new Vector3(-0.07f, -0.08f, 0.28f);
                    w.LeftFingers = new Vector3(1f, 0.25f, 0.15f);
                    w.LeftBackOfHand = new Vector3(-0.35f, -1f, 0f);
                    break;

                case Hold.Melee:
                    // One hand, low on the right, the business end tipped forward.
                    w.MountPosition = new Vector3(0.30f, 1.10f, 0.30f);
                    w.MountEuler = new Vector3(35f, 0f, 0f);
                    w.TwoHanded = false;
                    break;

                case Hold.Fists:
                    // A guard: both fists up in front of the chest, the left a little ahead and
                    // higher, knuckles up, backs of the hands turned outward.
                    w.MountPosition = new Vector3(0f, 1.34f, 0.30f);
                    w.TwoHanded = true;
                    w.RightWrist = new Vector3(0.13f, -0.03f, 0f);
                    w.RightFingers = new Vector3(-0.25f, 1f, 0.35f);
                    w.RightBackOfHand = new Vector3(1f, 0.15f, 0.3f);
                    w.LeftWrist = new Vector3(-0.13f, 0.03f, 0.08f);
                    w.LeftFingers = new Vector3(0.25f, 1f, 0.35f);
                    w.LeftBackOfHand = new Vector3(-1f, 0.15f, 0.3f);
                    break;

                case Hold.Throw:
                    // A rock in the right hand, cocked beside the head, palm forward: the wrist
                    // is under and behind the rock, fingers up over it.
                    w.MountPosition = new Vector3(0.36f, 1.56f, 0.02f);
                    w.TwoHanded = false;
                    w.RightWrist = new Vector3(0.01f, -0.09f, -0.07f);
                    w.RightFingers = new Vector3(0f, 1f, 0.3f);
                    w.RightBackOfHand = new Vector3(0f, 0.3f, -1f);
                    // The rock still leaves from the same point as before it had a model.
                    w.Muzzle = ThrowPoint - w.MountPosition;
                    break;

                default:
                    w.TwoHanded = false;
                    break;
            }
        }

        /// <summary>
        /// The pack's boulder shrunk to <paramref name="size"/> metres across and centred on the
        /// prefab's origin: once for the hand, once (a little bigger, to read from above) for the
        /// flight. Made only when missing.
        /// </summary>
        private static GameObject EnsureRock(string name, string folder, float size, bool shadows)
        {
            var path = $"{folder}/{name}.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) return existing;

            var source = AssetDatabase.LoadAssetAtPath<GameObject>(RockSource);
            var filter = source != null ? source.GetComponentInChildren<MeshFilter>() : null;
            if (filter == null)
            {
                Debug.LogWarning($"[Setup] Rock model missing: {RockSource}");
                return AssetDatabase.LoadAssetAtPath<GameObject>($"{MainSceneSetup.FxFolder}/Rock.prefab");
            }

            var bounds = filter.sharedMesh.bounds;
            var scale = size / Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            var root = new GameObject(name);
            var mesh = new GameObject("Mesh");
            mesh.transform.SetParent(root.transform, false);
            mesh.transform.localScale = Vector3.one * scale;
            mesh.transform.localPosition = -bounds.center * scale;
            mesh.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
            var renderer = mesh.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = filter.GetComponent<MeshRenderer>().sharedMaterials;
            renderer.shadowCastingMode = shadows ? UnityEngine.Rendering.ShadowCastingMode.On : UnityEngine.Rendering.ShadowCastingMode.Off;

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        private static readonly Vector3 DefaultMuzzle = new(0f, 0.04f, 0.3f);

        /// <summary>
        /// Tip of the barrel in weapon space: the front of the model along +Z, a little above the
        /// grip pivot where the Synty barrels sit.
        /// </summary>
        private static Vector3 MuzzleOf(GameObject model)
        {
            var front = 0f;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                var bounds = filter.sharedMesh.bounds;
                // Corners of the mesh bounds in the model root's space.
                for (var i = 0; i < 8; i++)
                {
                    var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var inRoot = model.transform.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if (inRoot.z > front) front = inRoot.z;
                }
            }
            return new Vector3(0f, 0.05f, front);
        }

        /// <summary>
        /// A copy of a pack weapon: no collider, wrapped so the prefab
        /// origin is where the hand goes (<paramref name="offset"/> moves the mesh under the wrapper).
        /// </summary>
        private static GameObject EnsureModel(string name, string packName, Vector3 offset)
        {
            var path = $"{ModelFolder}/{name}.prefab";
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(PackWeapons + packName + ".prefab");
            if (source == null)
            {
                Debug.LogWarning($"[Setup] Pack weapon missing: {PackWeapons}{packName}.prefab");
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }

            var root = new GameObject(name);
            var mesh = Object.Instantiate(source, root.transform);
            mesh.name = "Mesh";
            mesh.transform.localPosition = offset;
            mesh.transform.localRotation = Quaternion.identity;
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(collider);

            // The pack's own materials stay on the mesh (guns: the weapon atlas, melee props: the character atlas).
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;

            var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ---- Pools -------------------------------------------------------------------------------

        public static MatchConfig EnsureMatchConfig(WeaponCatalog catalog)
        {
            var config = AssetDatabase.LoadAssetAtPath<MatchConfig>(ConfigPath);
            if (config != null) return config;

            WeaponDefinition W(string asset) =>
                AssetDatabase.LoadAssetAtPath<WeaponDefinition>($"{MainSceneSetup.WeaponFolder}/Weapon_{asset}.asset");
            PoolEntry E(string asset, int ammo, float weight = 1f) => new() { Weapon = W(asset), Ammo = ammo, Weight = weight };

            config = ScriptableObject.CreateInstance<MatchConfig>();
            config.TierRule = TierRuleKind.ThreeTier;
            config.RollIntervalSeconds = 25f;
            config.TelegraphSeconds = 3f;
            config.WarmupWeapon = W("Rock");
            config.FallbackWeapon = W("Fists");

            // First draft from GAME_DESIGN.md §4.4 (bow and crossbow have no model in the pack; SMG stands in).
            config.Miss.Entries.AddRange(new[]
            {
                E("Rock", 3), E("Bat", -1), E("Machete", -1), E("Pan", -1), E("Sniper", 1), E("FlareGun", 2),
            });
            config.NearMiss.Entries.AddRange(new[]
            {
                E("Pistol", 24), E("Revolver", 12), E("Shotgun", 6), E("SMG", 40),
            });
            config.Jackpot.Entries.AddRange(new[]
            {
                E("AssaultRifle", 90), E("Shotgun", 20), E("TestRocket", 3), E("GrenadeLauncher", 6), E("MachineGun", 200),
            });

            AssetDatabase.CreateAsset(config, ConfigPath);
            return config;
        }
    }
}
