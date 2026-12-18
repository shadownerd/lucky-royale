using Game.Shared;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Drives the character's Animator on this client from what the avatar is seen to do
    /// (TECHNICAL_DESIGN.md §6, §9.2): velocity measured from the (replicated, interpolated)
    /// transform, expressed relative to the facing, feeds a 2D strafe blend tree.
    /// Nothing about animation is sent over the network: every peer derives the same pose from
    /// the position and yaw it already receives, for the local player, remote players and bots alike.
    /// The arms are not animated at all: <see cref="WeaponHoldIk"/> poses them on the weapon afterwards.
    /// The Animator is disabled in the prefab and switched on here, so the dedicated server
    /// (which never loads Game.Client) does not animate anybody.
    /// Attached at runtime by <see cref="ClientBootstrap"/>.
    /// </summary>
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class CharacterAnimator : MonoBehaviour
    {
        // Parameter names are shared with Game.Editor.CharacterSetup, which builds the controller.
        private static readonly int MoveX = Animator.StringToHash("MoveX");
        private static readonly int MoveZ = Animator.StringToHash("MoveZ");

        /// <summary>Seconds for the blend to follow a change of direction; hides network jitter.</summary>
        private const float Damp = 0.08f;
        /// <summary>
        /// Leg speed at full run, as a multiple of the clips' authored speed. The run clips are
        /// made for 2.6 m/s and the avatar runs at 7 m/s, so matching the feet to the ground
        /// would need 2.7×, which looks frantic (1.6 was still too fast for Sahan, 2026-11-10).
        /// Lower = calmer legs but more foot sliding, which the top-down camera mostly hides.
        /// </summary>
        private const float FullSpeedPlayback = 1.0f;

        private PlayerAvatar _avatar;
        private Animator _animator;
        private Vector3 _lastPosition;

        private void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();
            _animator = _avatar.VisualRoot.GetComponentInChildren<Animator>(true);
            if (_animator == null || _animator.runtimeAnimatorController == null)
            {
                enabled = false;
                return;
            }
            _animator.applyRootMotion = false;
            _animator.enabled = true;
            if (!_animator.TryGetComponent<WeaponHoldIk>(out _))
                _animator.gameObject.AddComponent<WeaponHoldIk>();
            _lastPosition = transform.position;
        }

        private void LateUpdate()
        {
            var dt = Time.deltaTime;
            if (dt <= 0f) return;

            var position = transform.position;
            var velocity = (position - _lastPosition) / dt;
            _lastPosition = position;
            velocity.y = 0f;

            // 1 = full run speed. Clamped so a teleport does not read as a sprint.
            var local = transform.InverseTransformDirection(velocity) / Mathf.Max(0.01f, _avatar.MoveSpeed);
            var move = Vector2.ClampMagnitude(new Vector2(local.x, local.z), 1f);
            if (!_avatar.IsAlive.Value) move = Vector2.zero;

            _animator.SetFloat(MoveX, move.x, Damp, dt);
            _animator.SetFloat(MoveZ, move.y, Damp, dt);

            var amount = new Vector2(_animator.GetFloat(MoveX), _animator.GetFloat(MoveZ)).magnitude;
            // The speed power-up moves the legs faster by as much as it moves the player.
            _animator.speed = Mathf.Lerp(1f, FullSpeedPlayback * _avatar.SpeedFactor * _avatar.WeaponSpeedFactor, Mathf.Clamp01(amount));
        }
    }
}
