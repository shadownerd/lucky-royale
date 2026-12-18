using Game.Shared;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Client
{
    /// <summary>
    /// Fixed-pitch top-down follow camera with a slight lead toward the mouse
    /// (GAME_DESIGN.md §7.1, TECHNICAL_DESIGN.md §6). Added to Camera.main at runtime.
    /// </summary>
    public sealed class FollowCamera : MonoBehaviour
    {
        public PlayerAvatar Target;

        /// <summary>Set by <see cref="SpectatorController"/> while the local player is eliminated; wins over <see cref="Target"/>.</summary>
        public PlayerAvatar SpectateTarget;

        [SerializeField] private float pitch = 58f;
        [SerializeField] private float distance = 22f;
        [SerializeField] private float followSharpness = 12f;
        [Tooltip("How far (metres) the view leans toward the cursor at the screen edge.")]
        [SerializeField] private float aimLead = 3f;

        private Vector3 _focus;
        private bool _snapped;

        private void LateUpdate()
        {
            var spectating = SpectateTarget != null;
            var target = spectating ? SpectateTarget : Target;
            if (target == null) return;

            // No aim lead while spectating: the cursor is not aiming anything.
            var desired = target.transform.position + (spectating ? Vector3.zero : AimOffset());
            // Cut instead of panning across the map after a teleport (spawn, respawn).
            if (!_snapped || (desired - _focus).sqrMagnitude > SnapDistance * SnapDistance)
            {
                _focus = desired;
                _snapped = true;
            }
            else
            {
                // Frame-rate independent exponential follow.
                _focus = Vector3.Lerp(_focus, desired, 1f - Mathf.Exp(-followSharpness * Time.deltaTime));
            }

            var rotation = Quaternion.Euler(pitch, 0f, 0f);
            transform.SetPositionAndRotation(_focus - rotation * Vector3.forward * distance, rotation);

            // Hide whatever on the map stands between the camera and the player (SightClearer).
            if (_clearer == null) _clearer = gameObject.AddComponent<SightClearer>();
            _clearer.Clear(transform.position, target.transform.position);
        }

        private SightClearer _clearer;

        private Vector3 AimOffset()
        {
            var mouse = Mouse.current;
            if (mouse == null || Screen.width == 0 || Screen.height == 0) return Vector3.zero;
            var p = mouse.position.ReadValue();
            var nx = Mathf.Clamp(p.x / Screen.width * 2f - 1f, -1f, 1f);
            var ny = Mathf.Clamp(p.y / Screen.height * 2f - 1f, -1f, 1f);
            return new Vector3(nx, 0f, ny) * aimLead;
        }

        private const float SnapDistance = 10f;
    }
}
