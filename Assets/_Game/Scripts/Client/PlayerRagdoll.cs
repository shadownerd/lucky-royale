using System.Collections.Generic;
using Game.Shared;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Death as a ragdoll (Sahan, 2026-11-13): when an avatar dies its body goes limp and is
    /// thrown away from whoever killed it; when it lives again (respawn, next lobby) it stands
    /// up as before. Purely local presentation: every peer simulates its own ragdolls from
    /// what it already knows (<see cref="PlayerAvatar.IsAlive"/>, <see cref="PlayerAvatar.Killed"/>),
    /// so bodies do not lie in exactly the same pose on every screen. Nothing is networked.
    ///
    /// The ragdoll is built in code on the humanoid rig the first time it is needed: eleven
    /// bodies (hips, torso, head, upper and lower arms and legs) with capsule and sphere
    /// colliders sized from the bones, tied by CharacterJoints. The limbs are on
    /// <see cref="PhysicsLayers.Ragdoll"/>: they lie on the map, but shots, sight lines and
    /// walking players pass through them.
    /// Attached at runtime by <see cref="ClientBootstrap"/>.
    /// </summary>
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class PlayerRagdoll : MonoBehaviour
    {
        /// <summary>Metres per second the body is thrown at, away from the killer, and how much of that goes upward.</summary>
        private const float KickSpeed = 5.5f, KickLift = 1.6f;
        /// <summary>The upper body gets this much more than the legs, so it goes over backwards instead of sliding.</summary>
        private const float UpperBodyKick = 1.35f;
        /// <summary>A kill report this long after (or before) the death still throws the body.</summary>
        private const float KickWindow = 1f;
        /// <summary>After this long a body is left as it lies (no more simulation).</summary>
        private const float SettleSeconds = 6f;

        private sealed class Part
        {
            public Transform Bone;
            public Rigidbody Body;
            public Collider Collider;
            public bool Upper;
            public Vector3 LocalPosition;
            public Quaternion LocalRotation;
        }

        private PlayerAvatar _avatar;
        private Animator _animator;
        private WeaponHoldIk _hold;
        private CharacterAnimator _locomotion;
        private readonly List<Part> _parts = new();
        private bool _built, _limp, _settled, _locomotionWasOn, _holdWasOn;
        private float _limpAt;

        private Vector3 _kick;
        private float _kickAt = -10f;

        private Transform _mount, _mountParent;
        private Vector3 _mountPosition;
        private Quaternion _mountRotation;

        /// <summary>False when this character has no humanoid rig to make limp; <see cref="PlayerView"/> then tips it over as before.</summary>
        public bool Supported { get; private set; }

        private void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _animator = _avatar.VisualRoot.GetComponentInChildren<Animator>(true);
            Supported = _animator != null && _animator.isHuman && _animator.GetBoneTransform(HumanBodyBones.Hips) != null;

            // Nobody trips over a body: living players walk through the limbs.
            if (TryGetComponent<CharacterController>(out var controller))
                controller.excludeLayers |= 1 << PhysicsLayers.Ragdoll;
        }

        private void OnEnable() => PlayerAvatar.Killed += OnKilled;
        private void OnDisable() => PlayerAvatar.Killed -= OnKilled;

        private void OnKilled(PlayerAvatar victim, PlayerAvatar killer)
        {
            if (victim != _avatar) return;
            var away = Vector3.zero;
            if (killer != null && killer != victim)
            {
                away = victim.transform.position - killer.transform.position;
                away.y = 0f;
                away = away.sqrMagnitude > 1e-4f ? away.normalized : Vector3.zero;
            }
            // The circle, or one's own rocket: no throw, the body just drops (with a nudge so it does not fold straight down).
            _kick = away != Vector3.zero
                ? away * KickSpeed + Vector3.up * KickLift
                : Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward * 0.8f;
            _kickAt = Time.time;
            // The kill report and the death arrive in either order; if the body is already down, throw it now.
            if (_limp && Time.time - _limpAt <= KickWindow) Throw();
        }

        private void Update()
        {
            if (!Supported || !_avatar.IsSpawned) return;
            var dead = !_avatar.IsAlive.Value;
            if (dead && !_limp) GoLimp();
            else if (!dead && _limp) StandUp();

            if (_limp && !_settled && Time.time - _limpAt > SettleSeconds)
            {
                _settled = true;
                foreach (var part in _parts) part.Body.isKinematic = true;
            }
        }

        // ---- Down and up ---------------------------------------------------------------------------

        private void GoLimp()
        {
            if (!_built && !Build())
            {
                Supported = false;
                return;
            }
            _limp = true;
            _settled = false;
            _limpAt = Time.time;

            // Nothing may pose the bones any more: not the Animator, not the weapon hold.
            if (_locomotion == null) TryGetComponent(out _locomotion);
            _locomotionWasOn = _locomotion != null && _locomotion.enabled;
            if (_locomotion != null) _locomotion.enabled = false;
            if (_hold == null) _hold = _animator.GetComponent<WeaponHoldIk>();
            _holdWasOn = _hold != null && _hold.enabled;
            if (_hold != null) _hold.enabled = false;
            _animator.enabled = false;

            // The weapon stays in the hand it was in.
            var hand = _animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (_mount != null && hand != null)
            {
                _mountParent = _mount.parent;
                _mountPosition = _mount.localPosition;
                _mountRotation = _mount.localRotation;
                _mount.SetParent(hand, true);
            }

            foreach (var part in _parts)
            {
                part.LocalPosition = part.Bone.localPosition;
                part.LocalRotation = part.Bone.localRotation;
                part.Collider.enabled = true;
                part.Body.isKinematic = false;
                part.Body.detectCollisions = true;
                part.Body.linearVelocity = Vector3.zero;
                part.Body.angularVelocity = Vector3.zero;
            }
            if (Time.time - _kickAt <= KickWindow) Throw();
        }

        private void Throw()
        {
            if (_settled) return;
            foreach (var part in _parts)
                part.Body.linearVelocity = _kick * (part.Upper ? UpperBodyKick : 1f);
            _kickAt = -10f;
        }

        private void StandUp()
        {
            _limp = false;
            foreach (var part in _parts)
            {
                part.Body.isKinematic = true;
                part.Body.detectCollisions = false;
                part.Collider.enabled = false;
            }
            // Parents before children (the order they were built in).
            foreach (var part in _parts)
            {
                part.Bone.localPosition = part.LocalPosition;
                part.Bone.localRotation = part.LocalRotation;
            }
            if (_mount != null && _mountParent != null)
            {
                _mount.SetParent(_mountParent, false);
                _mount.localPosition = _mountPosition;
                _mount.localRotation = _mountRotation;
            }
            _animator.enabled = true;
            if (_hold != null) _hold.enabled = _holdWasOn;
            if (_locomotion != null) _locomotion.enabled = _locomotionWasOn;
        }

        // ---- Building it -----------------------------------------------------------------------------

        private bool Build()
        {
            _built = true;
            Transform Bone(HumanBodyBones bone) => _animator.GetBoneTransform(bone);

            var hips = Bone(HumanBodyBones.Hips);
            var spine = Bone(HumanBodyBones.Spine);
            if (spine == null) spine = Bone(HumanBodyBones.Chest);
            var head = Bone(HumanBodyBones.Head);
            if (hips == null || spine == null || head == null) return false;

            foreach (var t in _animator.GetComponentsInChildren<Transform>(true))
            {
                if (t.name != WeaponHoldIk.MountName) continue;
                _mount = t;
                break;
            }

            var hipsPart = Ball(hips, hips.position, 0.14f, 12f, false);
            var torso = Ball(spine, (spine.position + head.position) * 0.5f, 0.17f, 15f, true);
            Tie(torso, hipsPart, 25f, 25f);
            var skull = Ball(head, head.position + Vector3.up * 0.08f, 0.12f, 4f, true);
            Tie(skull, torso, 35f, 30f);

            Limb(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, torso, 0.06f, 2f, 1.5f, true);
            Limb(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, torso, 0.06f, 2f, 1.5f, true);
            Limb(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, hipsPart, 0.08f, 6f, 4f, false);
            Limb(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, hipsPart, 0.08f, 6f, 4f, false);

            foreach (var part in _parts)
            {
                part.Body.isKinematic = true;
                part.Body.detectCollisions = false;
                part.Collider.enabled = false;
            }
            return true;
        }

        /// <summary>Upper and lower half of an arm or a leg, hung from <paramref name="root"/>.</summary>
        private void Limb(HumanBodyBones upper, HumanBodyBones lower, HumanBodyBones end, Part root, float radius, float upperMass, float lowerMass, bool upperBody)
        {
            var a = _animator.GetBoneTransform(upper);
            var b = _animator.GetBoneTransform(lower);
            var c = _animator.GetBoneTransform(end);
            if (a == null || b == null || c == null) return;
            var first = Capsule(a, b.position, radius, upperMass, upperBody);
            Tie(first, root, 70f, 40f);
            var second = Capsule(b, c.position, radius * 0.85f, lowerMass, upperBody);
            Tie(second, first, 60f, 15f);
        }

        private Part Ball(Transform bone, Vector3 centre, float radius, float mass, bool upperBody)
        {
            var sphere = bone.gameObject.AddComponent<SphereCollider>();
            sphere.center = bone.InverseTransformPoint(centre);
            sphere.radius = radius / Scale(bone);
            return Add(bone, sphere, mass, upperBody);
        }

        /// <summary>A capsule from <paramref name="bone"/> to <paramref name="end"/> (the next joint), along whichever of the bone's axes runs that way.</summary>
        private Part Capsule(Transform bone, Vector3 end, float radius, float mass, bool upperBody)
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
            return Add(bone, capsule, mass, upperBody);
        }

        private Part Add(Transform bone, Collider collider, float mass, bool upperBody)
        {
            var part = new Part { Bone = bone, Collider = collider, Upper = upperBody };
            bone.gameObject.layer = PhysicsLayers.Ragdoll;
            var body = bone.gameObject.AddComponent<Rigidbody>();
            body.mass = mass;
            body.linearDamping = 0.15f;
            body.angularDamping = 0.6f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            // A death against a wall starts with limbs inside it: ease them out, do not fire them out.
            body.maxDepenetrationVelocity = 3f;
            part.Body = body;
            _parts.Add(part);
            return part;
        }

        /// <summary>A loose joint between two parts: <paramref name="swing"/> degrees off the bone's line, <paramref name="twist"/> about it.</summary>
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
