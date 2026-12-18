using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// Character art for the Player prefab (TECHNICAL_DESIGN.md §9.2): the Synty POLYGON Palm
    /// City character rig and an Animator Controller built from the Synty Base Locomotion clips.
    ///
    /// The controller is one 2D strafe blend tree (idle in the middle, eight run directions
    /// around it) driven by MoveX / MoveZ, which Game.Client.CharacterAnimator sets from the
    /// avatar's velocity relative to its facing. It is created once and then left alone, so it
    /// can be tuned in the Animator window; delete the asset to regenerate it.
    ///
    ///   unity command script eval 'Game.Editor.MainSceneSetup.RebuildPlayerPrefab();'
    /// </summary>
    public static class CharacterSetup
    {
        /// <summary>
        /// The rig every player wears: a Palm City character (since 2026-11-11; the Battle Royale
        /// pack's body before). Which of its bodies shows is the player's outfit, applied at
        /// runtime (Game.Shared.OutfitCatalog); this prefab is outfit 0.
        /// </summary>
        public const string CharacterPrefabPath = "Assets/Synty/PolygonPalmCity/Prefabs/Characters/SM_Chr_City_Male_01.prefab";
        public const string ControllerPath = "Assets/_Game/Art/Animation/PlayerLocomotion.controller";


        /// <summary>Names Game.Client.WeaponHoldIk looks up at runtime; keep in step with it.</summary>
        public const string MountName = "WeaponMount";
        public const string RightGripName = "RightHandGrip";
        public const string LeftGripName = "LeftHandGrip";

        private const string ClipFolder = "Assets/Synty/AnimationBaseLocomotion/Animations/Polygon/Masculine/";

        // In-place clips (the "_RootMotion" twins move the root; we move the avatar ourselves).
        // Forward half from the forward-facing strafe set, backward half from the backpedal set.
        private static readonly (string File, Vector2 Position)[] Clips =
        {
            ("Idle/A_Idle_Standing_Masc", new Vector2(0f, 0f)),
            ("Locomotion/Run/A_Run_FwdStrafeF_Masc", new Vector2(0f, 1f)),
            ("Locomotion/Run/A_Run_FwdStrafeFL_Masc", new Vector2(-0.707f, 0.707f)),
            ("Locomotion/Run/A_Run_FwdStrafeFR_Masc", new Vector2(0.707f, 0.707f)),
            ("Locomotion/Run/A_Run_FwdStrafeL_Masc", new Vector2(-1f, 0f)),
            ("Locomotion/Run/A_Run_FwdStrafeR_Masc", new Vector2(1f, 0f)),
            ("Locomotion/Run/A_Run_BckStrafeB_Masc", new Vector2(0f, -1f)),
            ("Locomotion/Run/A_Run_BckStrafeBL_Masc", new Vector2(-0.707f, -0.707f)),
            ("Locomotion/Run/A_Run_BckStrafeBR_Masc", new Vector2(0.707f, -0.707f)),
        };

        /// <summary>True when both Synty packs are imported; without them the Player prefab falls back to a capsule.</summary>
        public static bool PacksPresent =>
            AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPrefabPath) != null &&
            LoadClip(Clips[0].File) != null;

        public static AnimatorController EnsureController()
        {
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller != null) return controller;

            if (!AssetDatabase.IsValidFolder("Assets/_Game/Art/Animation"))
                AssetDatabase.CreateFolder("Assets/_Game/Art", "Animation");

            controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("MoveX", AnimatorControllerParameterType.Float);
            controller.AddParameter("MoveZ", AnimatorControllerParameterType.Float);

            controller.CreateBlendTreeInController("Locomotion", out var tree);
            tree.blendType = BlendTreeType.FreeformDirectional2D;
            tree.blendParameter = "MoveX";
            tree.blendParameterY = "MoveZ";
            foreach (var (file, position) in Clips)
            {
                var clip = LoadClip(file);
                if (clip == null)
                {
                    Debug.LogError($"[Setup] Animation clip missing: {ClipFolder}{file}.fbx");
                    continue;
                }
                tree.AddChild(clip, position);
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            return controller;
        }

        /// <summary>
        /// Adds the character rig under <paramref name="visual"/> as a nested prefab instance.
        /// The Animator is left disabled: Game.Client switches it on, the server never animates.
        /// <paramref name="prefabPath"/> picks another character of the pack (they all share the rig
        /// and avatar; the menu's other characters use it); the default is the one the Player prefab
        /// is built from. The body keeps the pack's own material.
        /// </summary>
        public static GameObject AddCharacter(Transform visual, string prefabPath = CharacterPrefabPath)
        {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (source == null)
            {
                Debug.LogError($"[Setup] Character prefab missing: {prefabPath}; using the default body.");
                source = AssetDatabase.LoadAssetAtPath<GameObject>(CharacterPrefabPath);
            }
            var character = (GameObject)PrefabUtility.InstantiatePrefab(source);
            character.name = "Character";
            character.transform.SetParent(visual, false);
            character.transform.localPosition = Vector3.zero;
            character.transform.localRotation = Quaternion.identity;

            var animator = character.GetComponent<Animator>();
            if (animator == null) animator = character.AddComponent<Animator>();
            animator.runtimeAnimatorController = EnsureController();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            animator.enabled = false;

            AddWeapon(character, animator);
            return character;
        }

        /// <summary>
        /// Adds the weapon rig under the character root (not under a bone): <see cref="MountName"/>
        /// with the two grip markers. Empty in the prefab: at runtime Game.Client.WeaponView puts
        /// the held weapon's model under the mount and Game.Client.WeaponHoldIk places the mount
        /// and markers from that weapon's hold data (WeaponDefinition) and solves the arms onto them.
        /// </summary>
        private static void AddWeapon(GameObject character, Animator animator)
        {
            var mount = new GameObject(MountName).transform;
            mount.SetParent(character.transform, false);
            mount.localPosition = new Vector3(0.02f, 1.38f, 0.58f);

            AddGrip(mount, RightGripName);
            AddGrip(mount, LeftGripName);
        }

        private static void AddGrip(Transform mount, string name)
        {
            var grip = new GameObject(name).transform;
            grip.SetParent(mount, false);
        }

        /// <summary>
        /// Renders the Player prefab holding <paramref name="weapon"/> (arms, hands, fingers posed
        /// by the client's hold code; the legs stay in the bind pose because the Animator does
        /// not evaluate in edit mode) into PNGs named <paramref name="tag"/>_*.png from several
        /// angles, so a hold can be tuned without entering Play mode.
        /// </summary>
        public static string RenderPosePreview(string folder, Game.Shared.WeaponDefinition weapon, string tag = "pose", float thrown = 0f, float punch = 0f, bool punchLeft = false)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MainSceneSetup.PrefabPath);
            var instance = Object.Instantiate(prefab, new Vector3(0f, 500f, 0f), Quaternion.identity);
            instance.hideFlags = HideFlags.HideAndDontSave;
            var mount = instance.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == MountName);
            if (weapon != null && weapon.Model != null && mount != null) Object.Instantiate(weapon.Model, mount);
            // Game.Client is not referenced by Game.Editor (it is compiled out on the server profile).
            var holdType = System.Type.GetType("Game.Client.WeaponHoldIk, Game.Client");
            if (holdType != null)
            {
                var hold = instance.GetComponentInChildren<Animator>(true).gameObject.AddComponent(holdType);
                holdType.GetMethod("Configure").Invoke(hold, new object[] { weapon });
                // 0–1 through the follow-through of a throw, to see that pose too.
                holdType.GetField("Throw").SetValue(hold, thrown);
                holdType.GetField("Punch").SetValue(hold, punch);
                holdType.GetField("PunchLeft").SetValue(hold, punchLeft);
                holdType.GetMethod("Apply").Invoke(hold, null);
            }
            var lightGo = new GameObject("PreviewLight") { hideFlags = HideFlags.HideAndDontSave };
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            lightGo.transform.rotation = Quaternion.Euler(50f, 160f, 0f);
            var camGo = new GameObject("PreviewCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.35f, 0.4f, 0.45f);
            cam.fieldOfView = 30f;
            var rt = new RenderTexture(900, 900, 24);
            cam.targetTexture = rt;

            var report = "";
            var focus = instance.transform.position + Vector3.up * 1.25f;
            var views = new (string Name, Vector3 Dir, float Dist)[]
            {
                ("front", new Vector3(0.6f, 0.25f, 1f), 3.4f),
                ("side", new Vector3(1f, 0.1f, 0.1f), 3.4f),
                ("top", Quaternion.Euler(58f, 0f, 0f) * Vector3.back, 5f),
                ("left", new Vector3(-1f, 0.15f, 0.25f), 2.2f),
            };
            try
            {
                foreach (var (name, dir, dist) in views)
                {
                    var target = focus;
                    camGo.transform.position = target + dir.normalized * dist;
                    camGo.transform.LookAt(target);
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    var file = System.IO.Path.Combine(folder, $"{tag}_{name}.png");
                    System.IO.File.WriteAllBytes(file, tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    report += file + "\n";
                }
            }
            finally
            {
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(lightGo);
                Object.DestroyImmediate(instance);
            }
            return report;
        }

        private static AnimationClip LoadClip(string file) =>
            AssetDatabase.LoadAllAssetsAtPath(ClipFolder + file + ".fbx")
                .OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview__"));
    }
}
