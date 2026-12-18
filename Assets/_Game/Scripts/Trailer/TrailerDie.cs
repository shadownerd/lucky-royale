using UnityEngine;

namespace Game.Trailer
{
    /// <summary>
    /// The die of the trailer's staged shots: it drops out of the sky, bounces twice and comes to
    /// rest with the rolled number on top. The whole throw is a function of the time since it
    /// began (<see cref="Pose"/>, driven by a <see cref="TrailerDieTrack"/>), so the timeline can be
    /// scrubbed and every take is the same.
    ///
    /// The object's own transform is where the die rests; the model is the child that moves.
    /// The model is Art/Models/Props/SM_Menu_Die: a 1.04 m cube about its centre with
    /// +Y = 1, -Y = 6, +X = 5, -X = 2, +Z = 4, -Z = 3.
    /// </summary>
    public sealed class TrailerDie : MonoBehaviour
    {
        private static readonly Vector3[] FaceNormals =
            { default, Vector3.up, Vector3.left, Vector3.back, Vector3.forward, Vector3.right, Vector3.down };

        public Transform Model;
        [Tooltip("Half the die's edge in metres, at the model's scale.")]
        public float HalfEdge = 0.52f;
        [Tooltip("Metres above the ground the throw starts from.")]
        public float DropHeight = 9f;
        [Tooltip("Where the throw starts, relative to where the die rests (the height is DropHeight).")]
        public Vector3 DropOffset = new(-2.2f, 0f, 1.2f);
        [Tooltip("Gravity of the throw; more than the real 9.8 reads better on a big die.")]
        public float Gravity = 22f;
        public float FirstBounce = 1.1f;
        public float SecondBounce = 0.3f;
        [Tooltip("Degrees the die turns through on its way down and over the bounces.")]
        public float Tumble = 1080f;
        public Vector3 TumbleAxis = new(1f, 0.35f, 0.6f);
        [Tooltip("Degrees the resting die is turned about the vertical.")]
        public float RestYaw = 20f;

        /// <summary>Seconds from the start of the throw to the die lying still.</summary>
        public float SettleSeconds => FallSeconds + BounceSeconds(FirstBounce) + BounceSeconds(SecondBounce);

        /// <summary>Seconds from the start of the throw to the first touch of the ground.</summary>
        public float FallSeconds => Mathf.Sqrt(2f * Mathf.Max(0.01f, DropHeight) / Gravity);

        private float BounceSeconds(float height) => 2f * Mathf.Sqrt(2f * Mathf.Max(0f, height) / Gravity);

        /// <summary>Puts the die where it is <paramref name="seconds"/> into a throw that ends on <paramref name="result"/>.</summary>
        public void Pose(float seconds, int result)
        {
            if (Model == null) return;
            result = Mathf.Clamp(result, 1, 6);
            var settle = SettleSeconds;
            var t = Mathf.Clamp(seconds, 0f, settle);

            // Height of the lowest point of the die over the ground.
            float lift;
            var fall = FallSeconds;
            var b1 = BounceSeconds(FirstBounce);
            if (t < fall) lift = DropHeight - 0.5f * Gravity * t * t;
            else if (t < fall + b1) lift = Arc(t - fall, b1, FirstBounce);
            else lift = Arc(t - fall - b1, BounceSeconds(SecondBounce), SecondBounce);

            // The turn runs down to nothing as the die settles, fast at first.
            var u = settle > 0f ? t / settle : 1f;
            var remaining = (1f - u) * (1f - u);
            var rest = Quaternion.AngleAxis(RestYaw, Vector3.up) * Quaternion.FromToRotation(FaceNormals[result], Vector3.up);
            var rotation = Quaternion.AngleAxis(Tumble * remaining, TumbleAxis.normalized) * rest;

            // A turned cube stands taller than one lying flat: keep its lowest corner on the ground.
            var up = Quaternion.Inverse(rotation) * Vector3.up;
            var extent = HalfEdge * (Mathf.Abs(up.x) + Mathf.Abs(up.y) + Mathf.Abs(up.z));

            var drift = new Vector3(DropOffset.x, 0f, DropOffset.z) * remaining;
            Model.localPosition = drift + Vector3.up * (extent + Mathf.Max(0f, lift));
            Model.localRotation = rotation;
        }

        private static float Arc(float t, float seconds, float height)
        {
            if (seconds <= 0f) return 0f;
            var x = Mathf.Clamp01(t / seconds);
            return 4f * height * x * (1f - x);
        }
    }
}
