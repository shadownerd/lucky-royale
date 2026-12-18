using System.Collections.Generic;
using Game.Shared;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Procedural weapon hold (TECHNICAL_DESIGN.md §9.2). No hold animation: every frame, after
    /// the Animator has posed the body for locomotion, this
    ///
    /// 1. places the "WeaponMount" in front of the chest with the character's rotation, so the
    ///    weapon always points exactly where the shots go, level and upright;
    /// 2. solves each arm (two-bone IK with an elbow direction) so the wrist lands on the
    ///    weapon's "RightHandGrip" / "LeftHandGrip" marker and takes the marker's orientation;
    /// 3. curls the fingers of each gripping hand.
    ///
    /// A weapon is therefore described by data only (the hold fields of <see cref="WeaponDefinition"/>,
    /// applied by <see cref="Configure"/>): where the mount sits, and one or two grip markers.
    /// A marker is the wrist: position = wrist position, +Z = from the wrist toward the knuckles,
    /// +Y = out of the back of the hand. A one-handed weapon leaves the left arm to its run
    /// animation; a weapon without a model (fists, a rock) leaves both.
    /// Added at runtime by <see cref="CharacterAnimator"/>; the bones must still be in the
    /// prefab's bind pose (T-pose, palms down) when it first binds.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public sealed class WeaponHoldIk : MonoBehaviour
    {
        public const string MountName = "WeaponMount";
        public const string RightGripName = "RightHandGrip";
        public const string LeftGripName = "LeftHandGrip";

        // Finger curl in degrees per joint, knuckle outward, for a hand wrapped round a grip.
        private static readonly float[] FingerCurl = { 60f, 75f, 45f };
        private static readonly float[] ThumbCurl = { 25f, 20f, 20f };
        // Where the elbows point, in character space: down and out, slightly back.
        private static readonly Vector3 RightElbow = new(0.7f, -1f, -0.3f);
        private static readonly Vector3 LeftElbow = new(-0.7f, -1f, -0.3f);

        private struct FingerJoint
        {
            public Transform Bone;
            public Quaternion BindLocalRotation;
            public Vector3 AxisLocal;
            public float Angle;
        }

        private sealed class Arm
        {
            public Transform Upper, Lower, Hand, Grip;
            public Vector3 Elbow;
            /// <summary>Hand-local frame whose +Z runs wrist → knuckles and +Y out of the back of the hand.</summary>
            public Quaternion HandFrame;
            public readonly List<FingerJoint> Fingers = new();
        }

        private readonly Arm _right = new() { Elbow = RightElbow };
        private readonly Arm _left = new() { Elbow = LeftElbow };
        private Transform _chest, _mount;
        private Vector3 _chestBindPosition; // character space
        private Vector3 _mountOffset;
        private Quaternion _mountRotation = Quaternion.identity;
        private bool _rigBound;
        private bool _armed, _twoHanded = true;

        /// <summary>0–1: how far through a melee swing the weapon is (0 = at rest). Set by <see cref="WeaponView"/>.</summary>
        public float Swing;
        private const float SwingDegrees = 80f;
        private const float SwingReach = 0.25f;

        /// <summary>0–1: how far through the follow-through of a throw the hand is (0 = cocked by the shoulder). Set by <see cref="WeaponView"/>.</summary>
        public float Throw;
        // Where the hand ends up, from where it started (character space), how far over it tips,
        // and how much the path bulges upward on the way, so the hand comes over the top.
        /// <summary>0–1: how far out the punching fist is (0 = in the guard). Set by <see cref="WeaponView"/> for bare hands.</summary>
        public float Punch;
        /// <summary>Which fist <see cref="Punch"/> moves.</summary>
        public bool PunchLeft;
        // A punch goes forward from the guard and in toward the middle; the fist turns knuckles first, back of the hand up.
        private const float PunchForward = 0.5f;
        private const float PunchInward = 0.1f;

        private static readonly Vector3 ThrowReach = new(-0.16f, -0.42f, 0.52f);
        private const float ThrowDegrees = 95f;
        private const float ThrowArc = 0.12f;

        private void Awake() => Bind();

        /// <summary>Finds the bones, the mount and the grip markers. Safe to call more than once.</summary>
        public void Bind()
        {
            if (_rigBound) return;
            var animator = GetComponent<Animator>();
            _chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
            if (_chest == null) _chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            BindArm(_right, animator, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, true);
            BindArm(_left, animator, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, false);

            foreach (var t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name == MountName) _mount = t;
                else if (t.name == RightGripName) _right.Grip = t;
                else if (t.name == LeftGripName) _left.Grip = t;
            }

            // Remember where the chest is in the bind pose, so a mount position given in
            // character space becomes an offset from the chest: the weapon then rides the
            // body's bob but never its lean.
            if (_chest != null) _chestBindPosition = transform.InverseTransformPoint(_chest.position);
            if (_mount != null) _mountOffset = transform.InverseTransformPoint(_mount.position) - _chestBindPosition;
            _rigBound = true;
        }

        /// <summary>
        /// Switch to the hold of <paramref name="weapon"/>: mount position and tilt, grip markers,
        /// one or two hands. Null or a weapon without a model means empty hands. The model itself
        /// is put under the mount by the caller (<see cref="WeaponView"/>).
        /// </summary>
        public void Configure(WeaponDefinition weapon)
        {
            Bind();
            _armed = weapon != null && (weapon.Model != null || weapon.BareHands) && _mount != null;
            if (!_armed) return;

            _mountOffset = weapon.MountPosition - _chestBindPosition;
            _mountRotation = Quaternion.Euler(weapon.MountEuler);
            _twoHanded = weapon.TwoHanded;
            Place(_right.Grip, weapon.RightWrist, weapon.RightFingers, weapon.RightBackOfHand);
            Place(_left.Grip, weapon.LeftWrist, weapon.LeftFingers, weapon.LeftBackOfHand);
        }

        private static void Place(Transform grip, Vector3 wrist, Vector3 fingers, Vector3 backOfHand)
        {
            if (grip == null || fingers.sqrMagnitude < 1e-6f || backOfHand.sqrMagnitude < 1e-6f) return;
            grip.localPosition = wrist;
            grip.localRotation = Quaternion.LookRotation(fingers.normalized, backOfHand.normalized);
        }

        private static void BindArm(Arm arm, Animator animator, HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones hand, bool isRight)
        {
            arm.Upper = animator.GetBoneTransform(upper);
            arm.Lower = animator.GetBoneTransform(lower);
            arm.Hand = animator.GetBoneTransform(hand);
            if (arm.Hand == null) return;

            // Every child chain of the hand is a digit; the Synty rig has thumb, index and one
            // "mitten" finger. Work the hand's own axes out from where the digits are.
            Transform thumb = null;
            var fingers = new List<Transform>();
            foreach (Transform child in arm.Hand)
            {
                if (child.name.Contains("Thumb")) thumb = child;
                else if (child.name.Contains("Finger")) fingers.Add(child);
            }
            if (fingers.Count == 0) return;

            var knuckles = Vector3.zero;
            foreach (var f in fingers) knuckles += f.position;
            var fingerDir = (knuckles / fingers.Count - arm.Hand.position).normalized;
            var thumbDir = thumb != null ? (thumb.position - arm.Hand.position).normalized : arm.Hand.forward;
            var palmNormal = Vector3.Cross(fingerDir, thumbDir).normalized * (isRight ? 1f : -1f);
            arm.HandFrame = Quaternion.Inverse(arm.Hand.rotation) * Quaternion.LookRotation(fingerDir, -palmNormal);

            // Turning a finger about this axis by a positive angle folds it into the palm.
            var curlAxis = Vector3.Cross(fingerDir, palmNormal).normalized;
            foreach (var f in fingers) AddChain(arm, f, curlAxis, FingerCurl);
            // The thumb closes across the palm, toward the fingers.
            if (thumb != null) AddChain(arm, thumb, Vector3.Cross(thumbDir, (fingerDir + palmNormal).normalized).normalized, ThumbCurl);
        }

        private static void AddChain(Arm arm, Transform bone, Vector3 axisWorld, float[] angles)
        {
            for (var i = 0; bone != null && i < angles.Length; i++)
            {
                arm.Fingers.Add(new FingerJoint
                {
                    Bone = bone,
                    BindLocalRotation = bone.localRotation,
                    AxisLocal = bone.InverseTransformDirection(axisWorld),
                    Angle = angles[i],
                });
                bone = bone.childCount > 0 ? bone.GetChild(0) : null;
            }
        }

        private void LateUpdate() => Apply();

        public void Apply()
        {
            if (!_armed || _mount == null || _chest == null) return;

            var facing = transform.rotation;
            // A swing tips the weapon forward and pushes it out; the arm follows through the IK.
            var swing = Mathf.Clamp01(Swing);
            var thrown = Mathf.Clamp01(Throw);
            var rotation = facing * Quaternion.Euler(swing * SwingDegrees + thrown * ThrowDegrees, 0f, 0f) * _mountRotation;
            var offset = _mountOffset + Vector3.forward * (swing * SwingReach)
                + ThrowReach * thrown + Vector3.up * (Mathf.Sin(thrown * Mathf.PI) * ThrowArc);
            var position = _chest.position + facing * offset;
            _mount.SetPositionAndRotation(position, rotation);

            var punch = Mathf.Clamp01(Punch);
            SolveArm(_right, facing, PunchLeft ? 0f : punch, -1f);
            if (_twoHanded) SolveArm(_left, facing, PunchLeft ? punch : 0f, 1f);
        }

        /// <param name="punch">0–1: how far this hand is thrown forward from its grip marker.</param>
        /// <param name="inward">Which way is toward the body's middle for this arm: -1 for the right, +1 for the left.</param>
        private static void SolveArm(Arm arm, Quaternion facing, float punch, float inward)
        {
            if (arm.Grip == null || arm.Upper == null || arm.Lower == null || arm.Hand == null) return;

            var gripPosition = arm.Grip.position + facing * new Vector3(inward * PunchInward * punch, 0f, PunchForward * punch);
            var gripRotation = punch > 0f ? Quaternion.Slerp(arm.Grip.rotation, facing, punch) : arm.Grip.rotation;

            var shoulder = arm.Upper.position;
            var a = Vector3.Distance(shoulder, arm.Lower.position);
            var b = Vector3.Distance(arm.Lower.position, arm.Hand.position);
            if (a < 1e-4f || b < 1e-4f) return;

            var toTarget = gripPosition - shoulder;
            var reach = Mathf.Clamp(toTarget.magnitude, Mathf.Abs(a - b) + 1e-3f, a + b - 1e-3f);
            var dir = toTarget.sqrMagnitude > 1e-8f ? toTarget.normalized : facing * Vector3.forward;

            // Elbow position from the triangle (shoulder, elbow, wrist), bent toward the pole.
            var cos = Mathf.Clamp((a * a + reach * reach - b * b) / (2f * a * reach), -1f, 1f);
            var sin = Mathf.Sqrt(1f - cos * cos);
            var pole = facing * arm.Elbow;
            var bend = pole - dir * Vector3.Dot(pole, dir);
            bend = bend.sqrMagnitude > 1e-8f ? bend.normalized : Vector3.down;
            var elbow = shoulder + dir * (a * cos) + bend * (a * sin);
            var wrist = shoulder + dir * reach;

            arm.Upper.rotation = Quaternion.FromToRotation(arm.Lower.position - shoulder, elbow - shoulder) * arm.Upper.rotation;
            arm.Lower.rotation = Quaternion.FromToRotation(arm.Hand.position - arm.Lower.position, wrist - arm.Lower.position) * arm.Lower.rotation;
            arm.Hand.rotation = gripRotation * Quaternion.Inverse(arm.HandFrame);

            foreach (var joint in arm.Fingers)
                joint.Bone.localRotation = joint.BindLocalRotation * Quaternion.AngleAxis(joint.Angle, joint.AxisLocal);
        }
    }
}
