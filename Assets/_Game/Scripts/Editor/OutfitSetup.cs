using System.Collections.Generic;
using System.Linq;
using Game.Shared;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Game.Editor
{
    /// <summary>
    /// Builds the outfit catalog (Resources/OutfitCatalog, TECHNICAL_DESIGN.md §9.2a) from Synty
    /// character prefabs, and renders a portrait of each for the character screen.
    /// An outfit is read off a prefab: which skinned meshes are switched on and with which
    /// material, and the rigid pieces on its bones; a character of another pack than Palm City
    /// brings its body mesh along. Overwrites the catalog and the portraits.
    ///
    ///   unity command script eval 'Game.Editor.OutfitSetup.Build();'
    /// </summary>
    public static class OutfitSetup
    {
        public const string CatalogPath = "Assets/_Game/Data/Resources/" + OutfitCatalog.ResourceName + ".asset";
        private const string ThumbFolder = HudSetup.SpriteFolder + "/Outfits";
        private const string PalmCity = "Assets/Synty/PolygonPalmCity/Prefabs/Characters/";
        private const string BattleRoyale = "Assets/PolygonBattleRoyale/Prefabs/Characters/";
        private const string Carnival = "Assets/Synty/PolygonHorrorCarnival/Prefabs/Characters/";
        private const string Samurai = "Assets/Synty/PolygonSamurai/Prefabs/Characters/FixedScaleCharacters/";
        private const string Egypt = "Assets/Synty/PolygonAncientEgypt/Prefabs/Characters/";
        private const string Kingdom = "Assets/Synty/PolygonFantasyKingdom/Prefabs/Characters/";
        private const string SciFi = "Assets/Synty/PolygonSciFiHorror/Prefabs/Characters/";
        private const int ThumbSize = 384;

        /// <summary>
        /// Name shown on the character screen, and the pack prefab it is taken from. The order is
        /// what players have saved, what they have bought (SkinShop prices go by index) and what
        /// goes over the wire: append, do not reorder.
        /// The first one must be the prefab the Player prefab is built from (CharacterSetup).
        /// Characters of the other packs were copied in from a scratch project, only the files
        /// they need (2026-11-13): the Samurai ones are the pack's fixed-scale variants, whose
        /// skeleton is in metres like ours.
        /// Reordered once, on 2026-11-13 before release (Sahan: Drifter, Clubhouse, Surfer and
        /// Local out; a free man and a free woman first, the rest dearer as they go, the two clowns dearest).
        /// </summary>
        private static readonly (string Name, string Prefab)[] Outfits =
        {
            ("ISLANDER", PalmCity + "SM_Chr_City_Male_01"),
            ("TOURIST", PalmCity + "SM_Chr_City_Female_02"),
            ("BEACH BUM", PalmCity + "SM_Chr_Surfer_Male_01"),
            ("OUTLAW", PalmCity + "SM_Chr_Gang_Female_01"),
            ("CAPTAIN", PalmCity + "SM_Chr_SeaCaptain_Male_01"),
            ("BIKER", PalmCity + "SM_Chr_Gang_Male_01"),
            ("VILLAGER", Samurai + "Character_Village_Man_Black_FixedScale"),
            ("CREW", SciFi + "SM_Chr_Crew_01_F"),
            ("RIDER", Kingdom + "SM_Chr_Rider_01"),
            ("GHILLIE", BattleRoyale + "Character_GhillieSuit_01"),
            ("NINJA", Samurai + "Character_Ninja_Brown_FixedScale"),
            ("ASSASSIN", Egypt + "SM_Chr_Assassin_01"),
            ("JESTER", Kingdom + "SM_Chr_Jester_01"),
            ("SAMURAI", Samurai + "Character_Samurai_Warrior_Black_FixedScale"),
            ("ASTRONAUT", SciFi + "SM_Chr_Space_Suit_02_F"),
            ("MUMMY", Egypt + "SM_Chr_Mummy_02"),
            ("KING", Kingdom + "SM_Chr_King_01"),
            ("ANUBIS", Egypt + "SM_Chr_God_01"),
            ("CLOWN", Carnival + "SM_Chr_Clown_Male_01"),
            ("HARLEQUIN", Carnival + "SM_Chr_Clown_Female_01"),
        };

        [MenuItem("Lucky Number/Setup/Build Outfits")]
        public static void Build()
        {
            HudSetup.EnsureFolder("Assets/_Game/Data/Resources");
            HudSetup.EnsureFolder(ThumbFolder);

            var catalog = AssetDatabase.LoadAssetAtPath<OutfitCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<OutfitCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.Outfits.Clear();

            // The rig everything is worn on: the character the Player prefab is built from.
            var rig = AssetDatabase.LoadAssetAtPath<GameObject>(Outfits[0].Prefab + ".prefab");
            if (rig == null)
            {
                Debug.LogError("[Setup] Outfit rig missing: " + Outfits[0].Prefab);
                return;
            }

            for (var i = 0; i < Outfits.Length; i++)
            {
                var (name, prefabPath) = Outfits[i];
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath + ".prefab");
                if (prefab == null)
                {
                    Debug.LogError($"[Setup] Outfit prefab missing: {prefabPath}");
                    continue;
                }
                var outfit = Read(prefab, rig);
                outfit.Name = name;
                catalog.Outfits.Add(outfit);
                outfit.Thumbnail = RenderThumbnail(rig, catalog, catalog.Outfits.Count - 1, $"{ThumbFolder}/Outfit_{i:00}.png");
            }

            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Setup] Outfit catalog built: {catalog.Outfits.Count} outfits.");
        }

        /// <summary>
        /// Writes down what <paramref name="prefab"/> wears, for wearing on <paramref name="rig"/>.
        /// A skinned mesh the rig itself carries is switched on by name; any other one (another
        /// pack's character) is taken along as a body, its bones renamed to the rig's.
        /// </summary>
        private static Outfit Read(GameObject prefab, GameObject rig)
        {
            var rigBones = new HashSet<string>(rig.GetComponentsInChildren<Transform>(true).Select(t => t.name));
            var rigSkins = rig.GetComponentsInChildren<SkinnedMeshRenderer>(true).ToDictionary(s => s.name, s => s.sharedMesh);

            var outfit = new Outfit();
            foreach (var skin in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (skin.sharedMesh == null) continue;
                if (rigSkins.TryGetValue(skin.name, out var own) && own == skin.sharedMesh)
                {
                    outfit.Skins.Add(new OutfitSkin { Name = skin.name, Material = skin.sharedMaterial });
                    continue;
                }

                var body = new OutfitBody
                {
                    Mesh = skin.sharedMesh,
                    Materials = skin.sharedMaterials,
                    Bounds = skin.localBounds,
                };
                body.Bones = skin.bones.Select(b => RigName(b, prefab.transform, rigBones, body.ExtraBones)).ToArray();
                body.RootBone = skin.rootBone != null ? RigName(skin.rootBone, prefab.transform, rigBones, body.ExtraBones) : "Root";
                var lost = body.Bones.Count(string.IsNullOrEmpty);
                if (lost > 0) Debug.LogWarning($"[Setup] {prefab.name}/{skin.name}: {lost} bones have no place on the rig.");
                outfit.Bodies.Add(body);
            }

            foreach (var renderer in prefab.GetComponentsInChildren<MeshRenderer>(false))
            {
                var filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                // On the nearest bone above it: a piece can hang from another piece (a helmet's glass).
                var t = renderer.transform;
                var bone = t.parent;
                while (bone != null && bone != prefab.transform && !rigBones.Contains(Renamed(bone, rigBones) ?? string.Empty)) bone = bone.parent;
                if (bone == null || bone == prefab.transform)
                {
                    Debug.LogWarning($"[Setup] {prefab.name}/{t.name}: not on a bone of the rig, left out.");
                    continue;
                }
                var local = bone.worldToLocalMatrix * t.localToWorldMatrix;
                outfit.Props.Add(new OutfitProp
                {
                    Bone = Renamed(bone, rigBones),
                    Mesh = filter.sharedMesh,
                    Material = renderer.sharedMaterial,
                    Position = local.GetColumn(3),
                    Rotation = local.rotation,
                    Scale = local.lossyScale,
                });
            }
            return outfit;
        }

        /// <summary>
        /// The rig's name for a bone of another pack's skeleton, or null if the rig has no such
        /// bone. The older packs name the fingers of both hands alike (Finger_01 under Hand_L and
        /// under Hand_R, which Unity imports as "Finger_01" and "Finger_01 1"); ours end in _L and _R.
        /// </summary>
        private static string Renamed(Transform bone, HashSet<string> rigBones)
        {
            if (rigBones.Contains(bone.name)) return bone.name;
            for (var t = bone.parent; t != null; t = t.parent)
            {
                if (t.name != "Hand_L" && t.name != "Hand_R") continue;
                var sided = System.Text.RegularExpressions.Regex.Replace(bone.name, @" \d+$", string.Empty) + t.name.Substring(4);
                return rigBones.Contains(sided) ? sided : null;
            }
            return null;
        }

        /// <summary>As <see cref="Renamed"/>, and a bone the rig lacks (a cape's) is noted in <paramref name="extra"/>, parents first, to be made when the body goes on.</summary>
        private static string RigName(Transform bone, Transform top, HashSet<string> rigBones, List<OutfitBone> extra)
        {
            var name = Renamed(bone, rigBones);
            if (name != null) return name;
            if (bone == top || bone.parent == null) return null;
            if (extra.Any(e => e.Name == bone.name)) return bone.name;
            var parent = RigName(bone.parent, top, rigBones, extra);
            if (parent == null) return null;
            extra.Add(new OutfitBone
            {
                Name = bone.name,
                Parent = parent,
                Position = bone.localPosition,
                Rotation = bone.localRotation,
                Scale = bone.localScale,
            });
            return bone.name;
        }

        /// <summary>
        /// Every outfit of the catalog on the rig, whole body, in rows of <paramref name="perRow"/>,
        /// written to a PNG: a look at how each one sits on the rig without going into play.
        ///   unity command script eval 'Game.Editor.OutfitSetup.RenderLineup("Docs/Preview/outfits.png", 8);'
        /// </summary>
        public static void RenderLineup(string file, int perRow)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<OutfitCatalog>(CatalogPath);
            var rig = AssetDatabase.LoadAssetAtPath<GameObject>(Outfits[0].Prefab + ".prefab");
            if (catalog == null || rig == null) return;
            var rows = (catalog.Count + perRow - 1) / perRow;
            const float stepX = 1.5f, stepY = 2.3f;
            var origin = new Vector3(0f, 3000f, 0f);
            var made = new List<Object>();
            var idle = MenuSetup.EnsureIdleController();
            var clip = idle != null ? idle.animationClips.FirstOrDefault() : null;
            for (var i = 0; i < catalog.Count; i++)
            {
                var holder = new GameObject("LineupHolder") { hideFlags = HideFlags.HideAndDontSave };
                made.Add(holder);
                var at = origin + new Vector3((i % perRow - (perRow - 1) * 0.5f) * stepX, -(i / perRow) * stepY, 0f);
                holder.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, 160f, 0f));
                var instance = Object.Instantiate(rig, holder.transform);
                instance.hideFlags = HideFlags.HideAndDontSave;
                catalog.Apply(instance.transform, i);
                if (clip != null) clip.SampleAnimation(instance, 0f);
                foreach (var skin in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    skin.forceMatrixRecalculationPerRender = true;
            }

            var lightGo = new GameObject("LineupLight") { hideFlags = HideFlags.HideAndDontSave };
            made.Add(lightGo);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.0f;
            lightGo.transform.rotation = Quaternion.Euler(28f, 20f, 0f);

            var camGo = new GameObject("LineupCamera") { hideFlags = HideFlags.HideAndDontSave };
            made.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.16f, 0.2f, 0.22f, 1f);
            cam.orthographic = true;
            cam.orthographicSize = rows * stepY * 0.5f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 40f;
            cam.allowHDR = false;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            camGo.transform.position = origin + new Vector3(0f, -(rows - 1) * stepY * 0.5f + 0.95f, -10f);
            camGo.transform.rotation = Quaternion.identity;

            int width = perRow * 240, height = Mathf.RoundToInt(width * (rows * stepY) / (perRow * stepX));
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            var previousAmbientMode = RenderSettings.ambientMode;
            var previousAmbient = RenderSettings.ambientLight;
            var previousFog = RenderSettings.fog;
            try
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.42f, 0.44f, 0.48f);
                RenderSettings.fog = false;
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
                RenderSettings.ambientMode = previousAmbientMode;
                RenderSettings.ambientLight = previousAmbient;
                RenderSettings.fog = previousFog;
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                foreach (var o in made) Object.DestroyImmediate(o);
            }
        }

        /// <summary>Head and shoulders on a clear background, in the menu's idle pose, lit from the front.</summary>
        private static Sprite RenderThumbnail(GameObject rig, OutfitCatalog catalog, int index, string path)
        {
            var origin = new Vector3(0f, 3000f, 0f);
            // Under a holder: sampling a humanoid clip puts the character at its parent's origin, facing along it.
            var holder = new GameObject("ThumbHolder") { hideFlags = HideFlags.HideAndDontSave };
            holder.transform.SetPositionAndRotation(origin, Quaternion.Euler(0f, 180f, 0f));
            // The rig wearing the outfit, as in the game: what the portrait shows is what the player gets.
            var instance = Object.Instantiate(rig, holder.transform);
            instance.hideFlags = HideFlags.HideAndDontSave;
            catalog.Apply(instance.transform, index);
            var idle = MenuSetup.EnsureIdleController();
            var clip = idle != null ? idle.animationClips.FirstOrDefault() : null;
            if (clip != null) clip.SampleAnimation(instance, 0f);
            foreach (var skin in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                skin.forceMatrixRecalculationPerRender = true;

            var lightGo = new GameObject("ThumbLight") { hideFlags = HideFlags.HideAndDontSave };
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.0f;
            light.color = new Color(1f, 0.96f, 0.9f);
            lightGo.transform.rotation = Quaternion.Euler(28f, 20f, 0f);

            var camGo = new GameObject("ThumbCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.fieldOfView = 24f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 20f;
            cam.allowHDR = false;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;
            var focus = origin + new Vector3(0f, 1.52f, 0f);
            camGo.transform.position = focus + new Vector3(0.2f, 0.08f, -1.75f);
            camGo.transform.LookAt(focus);

            var rt = new RenderTexture(ThumbSize, ThumbSize, 24, RenderTextureFormat.ARGB32);
            cam.targetTexture = rt;
            var previousAmbientMode = RenderSettings.ambientMode;
            var previousAmbient = RenderSettings.ambientLight;
            var previousFog = RenderSettings.fog;
            try
            {
                RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.42f, 0.44f, 0.48f);
                RenderSettings.fog = false;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(ThumbSize, ThumbSize, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, ThumbSize, ThumbSize), 0, 0);
                tex.Apply();
                System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                RenderSettings.ambientMode = previousAmbientMode;
                RenderSettings.ambientLight = previousAmbient;
                RenderSettings.fog = previousFog;
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(camGo);
                Object.DestroyImmediate(lightGo);
                Object.DestroyImmediate(holder);
            }

            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
    }
}
