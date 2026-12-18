using System;
using System.Collections.Generic;
using UnityEngine;

namespace Game.Shared
{
    /// <summary>A rigid piece worn on a bone: a hat, hair, a beard.</summary>
    [Serializable]
    public sealed class OutfitProp
    {
        public string Bone;
        public Mesh Mesh;
        public Material Material;
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Scale = Vector3.one;
    }

    /// <summary>One skinned mesh of the character rig that an outfit switches on, and the material it wears.</summary>
    [Serializable]
    public sealed class OutfitSkin
    {
        public string Name;
        public Material Material;
    }

    /// <summary>A bone a body needs that the character rig does not have (a cape's): made under <see cref="Parent"/> when the body goes on.</summary>
    [Serializable]
    public sealed class OutfitBone
    {
        public string Name;
        public string Parent;
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
        public Vector3 Scale = Vector3.one;
    }

    /// <summary>
    /// A skinned mesh from another Synty pack, worn on the character rig in place of its own
    /// meshes. The packs share the skeleton (same bones, same proportions), so the mesh is bound
    /// to this rig's bones by name; <see cref="Bones"/> is in the mesh's own bone order, already
    /// in this rig's names (the older packs call the fingers of both hands the same).
    /// </summary>
    [Serializable]
    public sealed class OutfitBody
    {
        public Mesh Mesh;
        public Material[] Materials = Array.Empty<Material>();
        public string[] Bones = Array.Empty<string>();
        public string RootBone;
        public Bounds Bounds;
        public List<OutfitBone> ExtraBones = new();
    }

    [Serializable]
    public sealed class Outfit
    {
        public string Name;
        public Sprite Thumbnail;
        public List<OutfitSkin> Skins = new();
        public List<OutfitBody> Bodies = new();
        public List<OutfitProp> Props = new();
    }

    /// <summary>
    /// The looks a player can choose (TECHNICAL_DESIGN.md §9.2a). Every Palm City character
    /// prefab is the same rig carrying all of the pack's body meshes, with one switched on, plus
    /// rigid pieces on the head; an outfit is that choice written down, taken from one of the
    /// pack's prefabs by Game.Editor.OutfitSetup. A character from another Synty pack is an
    /// outfit too: its body mesh is put on this rig (<see cref="OutfitBody"/>) and the rig's own
    /// meshes are all switched off. <see cref="Apply"/> puts it on any Palm City
    /// character: the Player prefab's, the menu's, the lobby's.
    ///
    /// Lives in Resources so the client can load it without a scene reference. Only the index
    /// goes over the wire (<see cref="PlayerAvatar.OutfitIndex"/>), and it is wrapped by the
    /// number of outfits here, so the server never needs to know how many there are.
    /// </summary>
    [CreateAssetMenu(menuName = "Lucky Number/Outfit Catalog", fileName = "OutfitCatalog")]
    public sealed class OutfitCatalog : ScriptableObject
    {
        public const string ResourceName = "OutfitCatalog";
        /// <summary>PlayerPrefs key for the outfit this player equipped.</summary>
        public const string PrefsKey = "outfit";
        /// <summary>Objects this class adds to a rig are named with this, so a later change can take them off again.</summary>
        private const string PropPrefix = "Outfit:";
        /// <summary>The pack's own rigid pieces on a character prefab.</summary>
        private const string PackPropPrefix = "SM_Chr_Attach_";

        public List<Outfit> Outfits = new();

        private static OutfitCatalog s_Loaded;

        public static OutfitCatalog Load()
        {
            if (s_Loaded == null) s_Loaded = Resources.Load<OutfitCatalog>(ResourceName);
            return s_Loaded;
        }

        public int Count => Outfits.Count;

        /// <summary>Any index is a valid choice: it wraps round the list.</summary>
        public int Wrap(int index) => Count == 0 ? 0 : ((index % Count) + Count) % Count;

        public Outfit Get(int index) => Count == 0 ? null : Outfits[Wrap(index)];

        /// <summary>The outfit this player equipped in the menu (0 until they choose).</summary>
        public static int Equipped
        {
            get => PlayerPrefs.GetInt(PrefsKey, 0);
            set
            {
                PlayerPrefs.SetInt(PrefsKey, value);
                PlayerPrefs.Save();
            }
        }

        /// <summary>
        /// Dresses <paramref name="character"/> (the root of a Palm City character: the object the
        /// skinned meshes are children of) in outfit <paramref name="index"/>. Does nothing to a
        /// rig that is not that character (none of the outfit's meshes, no such skeleton).
        /// </summary>
        public bool Apply(Transform character, int index)
        {
            var outfit = Get(index);
            if (outfit == null || character == null) return false;

            // What was put on by an earlier call comes off first. In play Destroy only happens at the
            // end of the frame, so those objects are also skipped by name below.
            var all = character.GetComponentsInChildren<Transform>(true);
            var bones = new Dictionary<string, Transform>();
            foreach (var t in all)
            {
                if (t == null || t == character || IsOurs(t)) continue;
                if (!bones.ContainsKey(t.name)) bones.Add(t.name, t);
            }

            var skins = new List<SkinnedMeshRenderer>();
            foreach (var skin in character.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (!IsOurs(skin.transform)) skins.Add(skin);

            var known = false;
            foreach (var skin in skins)
                if (Find(outfit, skin.name) != null) { known = true; break; }
            // Another pack's body: this is the rig for it if it has the skeleton (any of the body's bones).
            if (!known && skins.Count > 0)
            {
                foreach (var body in outfit.Bodies)
                {
                    foreach (var bone in body.Bones)
                        if (bone != null && bones.ContainsKey(bone)) { known = true; break; }
                    if (known) break;
                }
            }
            if (!known) return false;

            foreach (var t in all)
            {
                if (t == null || t == character) continue;
                if (t.name.StartsWith(PropPrefix))
                {
                    if (Application.isPlaying) Destroy(t.gameObject);
                    else DestroyImmediate(t.gameObject);
                }
                // The prefab's own rigid pieces are only hidden (it is a prefab instance).
                else if (t.name.StartsWith(PackPropPrefix) && t.GetComponent<MeshRenderer>() != null && t.gameObject.activeSelf)
                {
                    t.gameObject.SetActive(false);
                }
            }

            SkinnedMeshRenderer sample = null;
            foreach (var skin in skins)
            {
                if (sample == null) sample = skin;
                var wanted = Find(outfit, skin.name);
                if (skin.gameObject.activeSelf != (wanted != null)) skin.gameObject.SetActive(wanted != null);
                if (wanted != null && wanted.Material != null) skin.sharedMaterial = wanted.Material;
            }

            foreach (var body in outfit.Bodies)
                Wear(character, body, bones, sample);

            // An Animator that culls ("update transforms only while seen") goes by the renderers it
            // had when it started. With those all switched off and the body a renderer made just
            // now, it takes itself for unseen and never poses the skeleton: the character stands
            // in its bind pose. So a character in another pack's body is always animated.
            if (outfit.Bodies.Count > 0)
            {
                var animator = character.GetComponentInParent<Animator>(true);
                if (animator != null) animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            }

            foreach (var prop in outfit.Props)
            {
                if (prop.Mesh == null || !bones.TryGetValue(prop.Bone, out var bone)) continue;

                var go = new GameObject(PropPrefix + prop.Mesh.name);
                go.layer = character.gameObject.layer;
                go.transform.SetParent(bone, false);
                go.transform.localPosition = prop.Position;
                go.transform.localRotation = prop.Rotation;
                go.transform.localScale = prop.Scale;
                go.AddComponent<MeshFilter>().sharedMesh = prop.Mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = prop.Material;
            }
            return true;
        }

        /// <summary>Puts another pack's body mesh on this rig: a new skinned renderer bound to the rig's bones by name.</summary>
        private static void Wear(Transform character, OutfitBody body, Dictionary<string, Transform> rig, SkinnedMeshRenderer sample)
        {
            if (body.Mesh == null) return;

            // Bones only this body has (a cape's) are made under the rig bone they hang from.
            Dictionary<string, Transform> extra = null;
            foreach (var bone in body.ExtraBones)
            {
                Transform parent = null;
                if (extra == null || !extra.TryGetValue(bone.Parent, out parent)) rig.TryGetValue(bone.Parent, out parent);
                if (parent == null) continue;
                var made = new GameObject(PropPrefix + bone.Name).transform;
                made.SetParent(parent, false);
                made.localPosition = bone.Position;
                made.localRotation = bone.Rotation;
                made.localScale = bone.Scale;
                extra ??= new Dictionary<string, Transform>();
                extra[bone.Name] = made;
            }

            rig.TryGetValue(body.RootBone ?? string.Empty, out var root);
            var bound = new Transform[body.Bones.Length];
            for (var i = 0; i < bound.Length; i++)
            {
                Transform bone = null;
                if (extra == null || !extra.TryGetValue(body.Bones[i], out bone)) rig.TryGetValue(body.Bones[i], out bone);
                bound[i] = bone != null ? bone : root; // a bone this rig lacks: its vertices follow the root rather than vanish
            }

            var go = new GameObject(PropPrefix + body.Mesh.name);
            go.layer = character.gameObject.layer;
            go.transform.SetParent(character, false);
            var skin = go.AddComponent<SkinnedMeshRenderer>();
            skin.sharedMesh = body.Mesh;
            skin.sharedMaterials = body.Materials;
            skin.bones = bound;
            skin.rootBone = root;
            skin.localBounds = body.Bounds;
            if (sample != null)
            {
                skin.shadowCastingMode = sample.shadowCastingMode;
                skin.receiveShadows = sample.receiveShadows;
                skin.lightProbeUsage = sample.lightProbeUsage;
                skin.renderingLayerMask = sample.renderingLayerMask;
                skin.quality = sample.quality;
                skin.updateWhenOffscreen = sample.updateWhenOffscreen;
            }
        }

        /// <summary>Something an earlier <see cref="Apply"/> made, or a child of it.</summary>
        private static bool IsOurs(Transform t)
        {
            for (; t != null; t = t.parent)
                if (t.name.StartsWith(PropPrefix)) return true;
            return false;
        }

        private static OutfitSkin Find(Outfit outfit, string skinName)
        {
            foreach (var skin in outfit.Skins)
                if (skin.Name == skinName) return skin;
            return null;
        }
    }
}
