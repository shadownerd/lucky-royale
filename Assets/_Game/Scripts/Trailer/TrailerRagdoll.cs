using System.Collections.Generic;
using Game.Client;
using Game.Shared;
using UnityEngine;

namespace Game.Trailer
{
    /// <summary>
    /// The death of a <see cref="TrailerActor"/>: the same ragdoll the game gives a dead player
    /// (a copy of the building code of Game.Client.PlayerRagdoll, which needs a networked avatar:
    /// eleven bodies on the humanoid rig, the same sizes, masses, joints and throw). A trailer
    /// body never gets up again, so there is no way back.
    /// </summary>
    public static class TrailerRagdoll
    {
        private const float KickSpeed = 5.5f, KickLift = 1.6f, UpperBodyKick = 1.35f;

        private sealed class Part
        {
            public Transform Bone;
            public Rigidbody Body;
            public Collider Collider;
            public bool Upper;
        }

        /// <summary>
        /// Drops the character of <paramref name="animator"/> as a ragdoll, thrown along
        /// <paramref name="away"/> (flat; zero just drops it) <paramref name="force"/> times as
        /// hard, and <paramref name="lift"/> times as high, as a bullet throws a body in the game
        /// (5.5 m/s along, 1.6 m/s up). False when the rig is not humanoid.
        /// </summary>
        public static bool GoLimp(Animator animator, Vector3 away, float force = 1f, float lift = 1f)
        {
            var parts = new List<Part>();
            Transform Bone(HumanBodyBones bone) => animator.GetBoneTransform(bone);
            var hips = Bone(HumanBodyBones.Hips);
            var spine = Bone(HumanBodyBones.Spine);
            if (spine == null) spine = Bone(HumanBodyBones.Chest);
            var head = Bone(HumanBodyBones.Head);
            if (hips == null || spine == null || head == null) return false;

            Transform mount = null;
            foreach (var t in animator.GetComponentsInChildren<Transform>(true))
                if (t.name == WeaponHoldIk.MountName) { mount = t; break; }

            // Nothing may pose the bones any more: not the Animator, not the weapon hold.
            if (animator.TryGetComponent<WeaponHoldIk>(out var hold)) hold.enabled = false;
            animator.enabled = false;

            // The weapon stays in the hand it was in.
            var hand = Bone(HumanBodyBones.RightHand);
            if (mount != null && hand != null) mount.SetParent(hand, true);

            var hipsPart = Ball(parts, hips, hips.position, 0.14f, 12f, false);
            var torso = Ball(parts, spine, (spine.position + head.position) * 0.5f, 0.17f, 15f, true);
            Tie(torso, hipsPart, 25f, 25f);
            var skull = Ball(parts, head, head.position + Vector3.up * 0.08f, 0.12f, 4f, true);
            Tie(skull, torso, 35f, 30f);
            Limb(parts, animator, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, torso, 0.06f, 2f, 1.5f, true);
            Limb(parts, animator, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, torso, 0.06f, 2f, 1.5f, true);
            Limb(parts, animator, HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, hipsPart, 0.08f, 6f, 4f, false);
            Limb(parts, animator, HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, hipsPart, 0.08f, 6f, 4f, false);

            away.y = 0f;
            var kick = away.sqrMagnitude > 1e-4f ? away.normalized * (KickSpeed * force) + Vector3.up * (KickLift * lift) : Vector3.zero;
            foreach (var part in parts)
                part.Body.linearVelocity = kick * (part.Upper ? UpperBodyKick : 1f);
            return true;
        }

        private static void Limb(List<Part> parts, Animator animator, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end,
            Part root, float radius, float upperMass, float lowerMass, bool upperBody)
        {
            var a = animator.GetBoneTransform(upper);
            var b = animator.GetBoneTransform(lower);
            var c = animator.GetBoneTransform(end);
            if (a == null || b == null || c == null) return;
            var first = Capsule(parts, a, b.position, radius, upperMass, upperBody);
            Tie(first, root, 70f, 40f);
            var second = Capsule(parts, b, c.position, radius * 0.85f, lowerMass, upperBody);
            Tie(second, first, 60f, 15f);
        }

        private static Part Ball(List<Part> parts, Transform bone, Vector3 centre, float radius, float mass, bool upperBody)
        {
            var sphere = bone.gameObject.AddComponent<SphereCollider>();
            sphere.center = bone.InverseTransformPoint(centre);
            sphere.radius = radius / Scale(bone);
            return Add(parts, bone, sphere, mass, upperBody);
        }

        private static Part Capsule(List<Part> parts, Transform bone, Vector3 end, float radius, float mass, bool upperBody)
        {
            var along = bone.InverseTransformPoint(end);
            var axis = 0;
            if (Mathf.Abs(along.y) > Mathf.Abs(along[axis])) axis = 1;
            if (Mathf.Abs(along.z) > Mathf.Abs(along[axis])) axis = 2;
            var capsule = bone.gameObject.AddComponent<CapsuleCollider>();
            capsule.direction = axis;
            capsule.center = along * 0.5f;
            capsule.radius = radius / Scale(bone);
            capsule.height = Mathf.Max(along.magnitude, capsule.radius * 2f);
            return Add(parts, bone, capsule, mass, upperBody);
        }

        private static Part Add(List<Part> parts, Transform bone, Collider collider, float mass, bool upperBody)
        {
            var part = new Part { Bone = bone, Collider = collider, Upper = upperBody };
            bone.gameObject.layer = PhysicsLayers.Ragdoll;
            var body = bone.gameObject.AddComponent<Rigidbody>();
            body.mass = mass;
            body.linearDamping = 0.15f;
            body.angularDamping = 0.6f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.maxDepenetrationVelocity = 3f;
            part.Body = body;
            parts.Add(part);
            return part;
        }

        private static void Tie(Part part, Part parent, float swing, float twist)
        {
            var joint = part.Bone.gameObject.AddComponent<CharacterJoint>();
            joint.connectedBody = parent.Body;
            joint.enablePreprocessing = false;
            joint.enableProjection = true;
            joint.lowTwistLimit = new SoftJointLimit { limit = -twist };
            joint.highTwistLimit = new SoftJointLimit { limit = twist };
            joint.swing1Limit = new SoftJointLimit { limit = swing };
            joint.swing2Limit = new SoftJointLimit { limit = swing };
        }

        private static float Scale(Transform bone)
        {
            var s = bone.lossyScale;
            return Mathf.Max(1e-4f, (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f);
        }
    }
}
