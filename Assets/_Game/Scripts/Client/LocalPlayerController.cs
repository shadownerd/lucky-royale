using Game.Shared;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Game.Client
{
    /// <summary>
    /// Input for the locally owned avatar (TECHNICAL_DESIGN.md §6): WASD / arrows / left stick
    /// to move, mouse to aim on the ground plane, left mouse / right trigger to fire, hold E / west
    /// button to open a chest, 1–6 to
    /// pick a lucky number while in the lobby.
    /// Actions are built in code so nothing depends on a serialized asset reference
    /// (this component is attached at runtime by <see cref="ClientBootstrap"/>).
    /// </summary>
    [RequireComponent(typeof(PlayerAvatar))]
    public sealed class LocalPlayerController : MonoBehaviour
    {
        private PlayerAvatar _avatar;
        private InputAction _move;
        private InputAction _fire;
        private InputAction _open;
        private Camera _camera;

        private void Awake()
        {
            _avatar = GetComponent<PlayerAvatar>();

            _move = new InputAction("Move", InputActionType.Value);
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            _move.AddBinding("<Gamepad>/leftStick");

            _fire = new InputAction("Fire", InputActionType.Button);
            _fire.AddBinding("<Mouse>/leftButton");
            _fire.AddBinding("<Gamepad>/rightTrigger");

            _open = new InputAction("Open", InputActionType.Button);
            _open.AddBinding("<Keyboard>/e");
            _open.AddBinding("<Gamepad>/buttonWest");
        }

        private void OnEnable()
        {
            _move.Enable();
            _fire.Enable();
            _open.Enable();
        }

        private void OnDisable()
        {
            _move.Disable();
            _fire.Disable();
            _open.Disable();
        }

        private void OnDestroy()
        {
            _move.Dispose();
            _fire.Dispose();
            _open.Dispose();
        }

        private void Update()
        {
            if (_camera == null) _camera = Camera.main;

            // In the lobby the avatar waits in the pen, unseen: no walking, no shooting, only the number keys.
            var lobby = LobbyController.Showing;
            // Holding the open key next to a closed chest roots the player at once, without
            // waiting for the server to say the opening has started (PlayerAvatar.Move holds them after that).
            var match = MatchState.Instance;
            var opening = !lobby && _open.IsPressed() && _avatar.InRound.Value && match != null && match.ChestInReach(transform.position) >= 0;
            _avatar.Move(lobby || opening ? Vector2.zero : _move.ReadValue<Vector2>(), Time.deltaTime);

            if (!lobby && TryGetAimPoint(out var aim)) _avatar.AimAt(aim);

            // Lucky number: keys 1–6 (the lobby panel has buttons for it too). The server only grants it outside a match.
            var kb = Keyboard.current;
            if (kb != null && !_avatar.InRound.Value)
            {
                for (var n = 1; n <= TierRule.Faces; n++)
                    if (kb[Key.Digit1 + (n - 1)].wasPressedThisFrame || kb[Key.Numpad1 + (n - 1)].wasPressedThisFrame)
                        _avatar.PickLuckyNumber(n);
            }

            // Chests (GAME_DESIGN.md §4.6): hold the key to open the one in reach; letting go calls it off.
            if (!lobby && _open.WasPressedThisFrame()) _avatar.BeginOpenChest();
            if (_open.WasReleasedThisFrame()) _avatar.CancelOpenChest();

            var weapon = _avatar.Weapon;
            var wantsFire = weapon != null && weapon.Automatic ? _fire.IsPressed() : _fire.WasPressedThisFrame();
            if (wantsFire && !lobby && !ClientBootstrap.PointerOverPanel && !PauseMenu.Open && !MatchResultCard.Open) _avatar.TryFire();
        }

        /// <summary>Mouse ray onto a horizontal plane at the avatar's eye height.</summary>
        private bool TryGetAimPoint(out Vector3 point)
        {
            point = default;
            var mouse = Mouse.current;
            if (mouse == null || _camera == null) return false;

            var ray = _camera.ScreenPointToRay(mouse.position.ReadValue());
            var plane = new Plane(Vector3.up, new Vector3(0f, _avatar.EyePosition.y, 0f));
            if (!plane.Raycast(ray, out var distance)) return false;
            point = ray.GetPoint(distance);
            return true;
        }
    }
}
