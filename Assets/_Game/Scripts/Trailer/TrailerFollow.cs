using UnityEngine;

namespace Game.Trailer
{
    /// <summary>
    /// Puts a Cinemachine camera where the match's own camera would be (Game.Client.FollowCamera):
    /// pitched 58 degrees, 22 m out, looking along world +Z at <see cref="Target"/> plus
    /// <see cref="Lead"/>. Without that camera's smoothing: the actors' moves are smooth already.
    /// After the actors have moved, before the weapon hold and Cinemachine read anything.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public sealed class TrailerFollow : MonoBehaviour
    {
        public Transform Target;
        [Tooltip("Metres the view is centred ahead of the target (the match's camera leans toward the cursor).")]
        public Vector3 Lead;
        public float Pitch = 58f;
        public float Distance = 22f;

        private void LateUpdate() => Place();

        /// <summary>Also called by the editor's still renderer, where LateUpdate does not run.</summary>
        public void Place()
        {
            if (Target == null) return;
            var rotation = Quaternion.Euler(Pitch, 0f, 0f);
            var focus = Target.position + Lead;
            focus.y = 0f;
            transform.SetPositionAndRotation(focus - rotation * Vector3.forward * Distance, rotation);
        }
    }
}
