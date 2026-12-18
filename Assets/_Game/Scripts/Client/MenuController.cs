using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// Runs the main menu in Menu.unity (TECHNICAL_DESIGN.md §9.4). Created from code by
    /// <see cref="ClientBootstrap"/> when that scene loads; the scene and the UI prefab
    /// (Resources/UI_Menu, built by Game.Editor.MenuSetup) hold no client scripts.
    ///
    /// - CHARACTER opens the outfit picker and skin shop (<see cref="CharacterScreen"/>).
    /// - LEADERBOARD (a button added in code, <see cref="AddLeaderboardButton"/>) opens the
    ///   leaderboard page (<see cref="LeaderboardScreen"/>). Top right: the player's name, cash
    ///   and rank (<see cref="MenuWallet"/>, <see cref="ProfileClient"/>).
    /// - PLAY joins the public server; HOST GAME starts a local game with bots (not in the
    ///   browser, which cannot host); HOW TO PLAY opens the rules; QUIT is hidden in the browser.
    ///   PLAY and HOST GAME turn this menu into the lobby in place (<see cref="EnterLobby"/>):
    ///   this object, its UI and the street live on until the match starts.
    /// - The posed characters (<see cref="MenuFighter"/>) get their idle animation and the same
    ///   procedural weapon hold as players in a match.
    /// Children of the prefab are found by name, like the HUD.
    /// </summary>
    public sealed class MenuController : MonoBehaviour
    {
        private const string PrefabName = "UI_Menu";

        public static MenuController Instance { get; private set; }
        /// <summary>Main's own camera while it is switched off underneath the menu (Camera.main is the street's then), else null.</summary>
        public static Camera GameCamera { get; private set; }

        private readonly System.Collections.Generic.List<Behaviour> _suspended = new();
        private Lighting _mainLighting;
        private bool _lightingSwapped;

        private GameObject _ui, _howTo;
        private Transform _camera;
        private Vector3 _cameraHome;
        private LobbyController _lobby;
        private CharacterScreen _character;
        private LeaderboardScreen _leaderboard;

        private void Awake()
        {
            Instance = this;
            // The whole street is moved away from the origin before anything is drawn: Main is
            // loaded underneath it (AttachMain), and its map sits at the origin.
            foreach (var root in gameObject.scene.GetRootGameObjects())
                if (root != gameObject) root.transform.position += LobbyController.StageOffset;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            GameCamera = null;
        }

        /// <summary>
        /// PLAY or HOST GAME was pressed: the buttons give way to the lobby, on the spot. The
        /// street, the camera and the character in front stay exactly as they are.
        /// </summary>
        public void EnterLobby()
        {
            if (_lobby != null || _ui == null) return;
            ShowHowTo(false);
            if (_character != null) _character.Close();
            if (_leaderboard != null) _leaderboard.Close(instantly: true);
            _lobby = gameObject.AddComponent<LobbyController>();
            _lobby.Begin(_ui, _camera != null ? _camera.GetComponent<Camera>() : null);
        }

        private void Start()
        {
            // The menu is the first thing in the project that takes clicks on uGUI.
            if (EventSystem.current == null)
            {
                var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
                es.transform.SetParent(transform, false);
            }

            WakeFighters();
            var cam = Camera.main;
            if (cam != null)
            {
                _camera = cam.transform;
                _cameraHome = _camera.position;
            }

            var prefab = Resources.Load<GameObject>(PrefabName);
            if (prefab == null)
            {
                Debug.LogError($"[Client] Menu prefab Resources/{PrefabName} missing; run Lucky Number → Setup → Rebuild Menu UI.");
                return;
            }
            _ui = Instantiate(prefab, transform);
            _howTo = _ui.transform.Find("HowToPanel")?.gameObject;

            // Permanent money: this player's cash and the leaderboard, top right (GAME_DESIGN.md §4.7).
            gameObject.AddComponent<ProfileClient>();
            _leaderboard = gameObject.AddComponent<LeaderboardScreen>();
            _leaderboard.Init(_ui.transform);
            gameObject.AddComponent<MenuWallet>().Init(_ui.transform);
            gameObject.AddComponent<SoundToggle>().Init(_ui.transform);
            // LEADERBOARD is one of the menu's own buttons (Sahan, 2026-11-13), under CHARACTER.
            if (AddLeaderboardButton(_ui.transform) != null)
            {
                Bind("Buttons/Leaderboard", () =>
                {
                    ShowHowTo(false);
                    if (_character != null && _character.IsOpen) return;
                    _leaderboard.Open();
                });
            }

            // Somebody who has no name yet is asked for one before anything else (Sahan, 2026-11-13).
            if (string.IsNullOrEmpty(ProfileClient.PlayerName)) gameObject.AddComponent<NameDialog>().Open(_ui.transform);

            var boot = ClientBootstrap.Instance;
            Bind("Buttons/Play", () => boot.Play());
            Bind("Buttons/HowTo", () => ShowHowTo(true));

            // The character screen; it also dresses the front character in the outfit the player equipped.
            var fighters = new System.Collections.Generic.List<MenuFighter>(FindObjectsByType<MenuFighter>(FindObjectsSortMode.None));
            fighters.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            var others = new System.Collections.Generic.List<GameObject>();
            for (var i = 1; i < fighters.Count; i++) others.Add(fighters[i].gameObject);
            _character = gameObject.AddComponent<CharacterScreen>();
            _character.Init(_ui.transform, fighters.Count > 0 ? fighters[0].transform : null, others);
            Bind("Buttons/Character", () =>
            {
                ShowHowTo(false);
                if (_leaderboard != null && _leaderboard.IsOpen) return;
                _character.Open();
            });
            Bind("HowToPanel/CloseSlot/Close", () => ShowHowTo(false));
            Bind("HowToPanel/CloseX", () => ShowHowTo(false));
#if UNITY_WEBGL && !UNITY_EDITOR
            // A browser tab can neither listen for connections nor quit.
            Hide("Buttons/Host");
            Hide("Buttons/Quit");
#else
            Bind("Buttons/Host", () => boot.Host());
            Bind("Buttons/Quit", Quit);
#endif
#if UNITY_EDITOR
            // For recording the trailer only (never in a build): the menu as the browser shows it,
            // without HOST GAME. Switched by Lucky Number > Trailer > Hide HOST GAME.
            if (UnityEditor.EditorPrefs.GetBool("LuckyNumber.Trailer.HideHost", false)) Hide("Buttons/Host");
#endif

            // The menu arrives from the left: logo first, then the buttons.
            UiSlide.In(_ui.transform.Find("Logo"), new Vector2(-90f, 0f), 0.1f);
            UiSlide.In(_ui.transform.Find("Buttons"), new Vector2(-90f, 0f), 0.2f);

            var version = _ui.transform.Find("Version")?.GetComponent<TMP_Text>();
            if (version != null) version.text = $"v{Application.version} · GAME JAM BUILD";

            // Why the last session ended, if it did not end well.
            var status = _ui.transform.Find("Buttons/Status");
            var message = ClientBootstrap.MenuMessage;
            if (status != null)
            {
                status.gameObject.SetActive(!string.IsNullOrEmpty(message));
                var text = status.Find("Text")?.GetComponent<TMP_Text>();
                if (text != null) text.text = message;
            }
        }

        // ---- Main, underneath ----------------------------------------------------------------------

        /// <summary>
        /// Main has just been loaded on top of the menu scene (same frame, nothing of it drawn
        /// yet). <see cref="ClientBootstrap"/> does that as the menu opens, not when PLAY is
        /// pressed, so that the wait is part of start-up and PLAY is instant. Make Main the
        /// active scene, which a session needs (Netcode keeps an active scene it finds already
        /// loaded, and puts spawned players into it), without letting anything of it show: its
        /// cameras, sun and post-processing are switched off until a match starts, and the
        /// street's sky, ambient light and fog, which are render settings of the menu scene and
        /// only apply while that is active, are laid over Main's.
        /// </summary>
        public void AttachMain(Scene main)
        {
            var street = Lighting.Read();
            if (!SceneManager.SetActiveScene(main)) return;
            _mainLighting = Lighting.Read();
            street.Apply();
            _lightingSwapped = true;

            foreach (var root in main.GetRootGameObjects())
            {
                foreach (var light in root.GetComponentsInChildren<Light>(false))
                    if (light.enabled && light.type == LightType.Directional) Suspend(light);
                foreach (var volume in root.GetComponentsInChildren<Volume>(false))
                    if (volume.enabled) Suspend(volume);
                foreach (var camera in root.GetComponentsInChildren<Camera>(false))
                {
                    if (!camera.enabled) continue;
                    if (GameCamera == null && camera.CompareTag("MainCamera")) GameCamera = camera;
                    if (camera.TryGetComponent<AudioListener>(out var listener) && listener.enabled) Suspend(listener);
                    Suspend(camera);
                }
            }
        }

        /// <summary>A match is starting: Main gets its own look back. The menu scene is unloaded right after (<see cref="LobbyController"/>).</summary>
        public void ReleaseMain()
        {
            if (_lightingSwapped) _mainLighting.Apply();
            _lightingSwapped = false;
            foreach (var behaviour in _suspended)
                if (behaviour != null) behaviour.enabled = true;
            _suspended.Clear();
            GameCamera = null;
        }

        private void Suspend(Behaviour behaviour)
        {
            behaviour.enabled = false;
            _suspended.Add(behaviour);
        }

        /// <summary>The part of a scene's render settings the street and the map differ in.</summary>
        private struct Lighting
        {
            private Material _skybox;
            private Light _sun;
            private AmbientMode _ambientMode;
            private Color _ambientSky, _ambientEquator, _ambientGround;
            private float _ambientIntensity;
            private bool _fog;
            private FogMode _fogMode;
            private Color _fogColor;
            private float _fogStart, _fogEnd, _fogDensity;

            public static Lighting Read() => new()
            {
                _skybox = RenderSettings.skybox,
                _sun = RenderSettings.sun,
                _ambientMode = RenderSettings.ambientMode,
                _ambientSky = RenderSettings.ambientSkyColor,
                _ambientEquator = RenderSettings.ambientEquatorColor,
                _ambientGround = RenderSettings.ambientGroundColor,
                _ambientIntensity = RenderSettings.ambientIntensity,
                _fog = RenderSettings.fog,
                _fogMode = RenderSettings.fogMode,
                _fogColor = RenderSettings.fogColor,
                _fogStart = RenderSettings.fogStartDistance,
                _fogEnd = RenderSettings.fogEndDistance,
                _fogDensity = RenderSettings.fogDensity,
            };

            public void Apply()
            {
                RenderSettings.skybox = _skybox;
                RenderSettings.sun = _sun;
                RenderSettings.ambientMode = _ambientMode;
                RenderSettings.ambientSkyColor = _ambientSky;
                RenderSettings.ambientEquatorColor = _ambientEquator;
                RenderSettings.ambientGroundColor = _ambientGround;
                RenderSettings.ambientIntensity = _ambientIntensity;
                RenderSettings.fog = _fog;
                RenderSettings.fogMode = _fogMode;
                RenderSettings.fogColor = _fogColor;
                RenderSettings.fogStartDistance = _fogStart;
                RenderSettings.fogEndDistance = _fogEnd;
                RenderSettings.fogDensity = _fogDensity;
                DynamicGI.UpdateEnvironment();
            }
        }

        // ---- Buttons ----------------------------------------------------------------------------------

        /// <summary>Height of the green buttons and the gap between buttons once there are six of them; the prefab's 86 and 30 are for five.</summary>
        private const float CompactButtonHeight = 76f, CompactSpacing = 16f;

        /// <summary>
        /// Puts a LEADERBOARD button into the menu's column, under CHARACTER: a copy of that
        /// button, so the UI_Menu prefab is not touched. The column was laid out for five
        /// buttons and a sixth would push QUIT off the bottom, so the green buttons and the gaps
        /// are made a little smaller. Static so an editor preview can build the same menu.
        /// </summary>
        public static Transform AddLeaderboardButton(Transform ui)
        {
            var column = ui.Find("Buttons");
            var pattern = column != null ? column.Find("Character") : null;
            if (pattern == null) return null;

            var button = Instantiate(pattern, column);
            button.name = "Leaderboard";
            button.SetSiblingIndex(pattern.GetSiblingIndex() + 1);
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = "LEADERBOARD";
            if (button.TryGetComponent<Button>(out var click)) click.onClick.RemoveAllListeners();

            if (column.TryGetComponent<VerticalLayoutGroup>(out var layout)) layout.spacing = CompactSpacing;
            foreach (var name in new[] { "HowTo", "Character", "Leaderboard", "Host" })
            {
                var child = column.Find(name);
                if (child != null && child.TryGetComponent<LayoutElement>(out var element)) element.preferredHeight = CompactButtonHeight;
            }
            return button;
        }

        private void Bind(string path, UnityEngine.Events.UnityAction action)
        {
            var t = _ui.transform.Find(path);
            var button = t != null ? t.GetComponent<Button>() : null;
            if (button == null)
            {
                Debug.LogWarning($"[Client] Menu element '{path}' not found; was it renamed? (Lucky Number → Setup → Rebuild Menu UI)");
                return;
            }
            button.onClick.AddListener(action);
            if (!t.TryGetComponent<MenuButtonFx>(out _)) t.gameObject.AddComponent<MenuButtonFx>();
        }

        private void Hide(string path)
        {
            var t = _ui.transform.Find(path);
            if (t != null) t.gameObject.SetActive(false);
        }

        private void ShowHowTo(bool show)
        {
            if (_howTo != null) _howTo.SetActive(show);
        }

        private static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        /// <summary>Switches on each character's idle animation; one that has a weapon also gets the hold, as WeaponView does it in a match.</summary>
        private static void WakeFighters()
        {
            foreach (var fighter in FindObjectsByType<MenuFighter>(FindObjectsSortMode.None))
            {
                var animator = fighter.GetComponentInChildren<Animator>(true);
                if (animator == null) continue;
                // The hold reads the bind pose when it is added, so it goes on before the Animator first runs.
                if (fighter.Weapon != null)
                {
                    if (!animator.TryGetComponent<WeaponHoldIk>(out var hold))
                        hold = animator.gameObject.AddComponent<WeaponHoldIk>();
                    hold.Configure(fighter.Weapon);
                }
                animator.applyRootMotion = false;
                animator.speed = Random.Range(0.85f, 1.1f); // so the three do not breathe in step
                animator.enabled = true;
            }
        }

        private void LateUpdate()
        {
            if (_camera == null) return;
            // A slow drift, a few centimetres: enough parallax to show the scene is 3D.
            var t = Time.unscaledTime;
            _camera.position = _cameraHome + new Vector3(Mathf.Sin(t * 0.23f) * 0.07f, Mathf.Sin(t * 0.17f) * 0.025f, 0f);
        }
    }

    /// <summary>Hover and press feedback for a menu button: it grows a little under the pointer and dips when pressed.</summary>
    public sealed class MenuButtonFx : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        private const float HoverScale = 1.045f, PressScale = 0.97f, Speed = 18f;
        private bool _over, _down;

        /// <summary>No tick when the pointer comes over this button; it still clicks when pressed (the lobby's lucky numbers).</summary>
        public bool QuietHover;

        public void OnPointerEnter(PointerEventData eventData)
        {
            _over = true;
            if (!QuietHover) GameAudio.Ui("ui_hover", 0.35f);
        }

        public void OnPointerExit(PointerEventData eventData) => _over = false;
        public void OnPointerDown(PointerEventData eventData)
        {
            _down = true;
            GameAudio.Ui("ui_click", 0.6f);
        }

        public void OnPointerUp(PointerEventData eventData) => _down = false;

        private void OnDisable()
        {
            _over = _down = false;
            transform.localScale = Vector3.one;
        }

        private void Update()
        {
            var target = _down ? PressScale : _over ? HoverScale : 1f;
            var scale = Mathf.Lerp(transform.localScale.x, target, 1f - Mathf.Exp(-Speed * Time.unscaledDeltaTime));
            transform.localScale = new Vector3(scale, scale, 1f);
        }
    }
}
