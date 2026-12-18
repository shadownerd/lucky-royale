using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// A black sheet over everything, for the two cuts between the menu street and the map
    /// (Sahan, 2026-11-13): lobby → match (<see cref="LobbyController"/>) and match → menu
    /// (<see cref="ClientBootstrap"/>). Lives on the ClientBootstrap object, so it stays black
    /// across the scene load in between.
    /// </summary>
    public sealed class ScreenFade : MonoBehaviour
    {
        public const float OutSeconds = 0.35f, InSeconds = 0.5f;
        /// <summary>A frame that took longer than this (a scene load) counts as this much, so the fade is seen and not skipped.</summary>
        private const float MaxStep = 1f / 30f;

        private static ScreenFade _instance;
        private CanvasGroup _group;
        private float _target, _seconds = OutSeconds;

        /// <summary>Fully black (also true when there is no fade at all, so nobody waits for one for ever).</summary>
        public static bool Black => _instance == null || _instance._group.alpha >= 1f;

        /// <summary>Black or on its way there: the scene is changing, nothing new should open.</summary>
        public static bool Covering => _instance != null && _instance._target > 0f;

        /// <summary>Fade to black and stay there until <see cref="In"/>.</summary>
        public static void Out(float seconds = OutSeconds) => Go(1f, seconds);

        /// <summary>Fade back from black. Does nothing if the screen is clear.</summary>
        public static void In(float seconds = InSeconds) => Go(0f, seconds);

        private static void Go(float target, float seconds)
        {
            if (_instance == null) return;
            _instance._target = target;
            _instance._seconds = Mathf.Max(0.01f, seconds);
            _instance.enabled = true;
        }

        private void Awake()
        {
            _instance = this;
            var go = new GameObject("ScreenFade", typeof(Canvas), typeof(CanvasGroup));
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = short.MaxValue; // over the HUD and the menu
            _group = go.GetComponent<CanvasGroup>();
            _group.alpha = 0f;
            _group.blocksRaycasts = false;
            _group.interactable = false;

            var sheet = new GameObject("Black", typeof(RectTransform), typeof(Image));
            sheet.transform.SetParent(go.transform, false);
            var rect = (RectTransform)sheet.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var image = sheet.GetComponent<Image>();
            image.color = Color.black;
            image.raycastTarget = false;

            go.SetActive(false);
            enabled = false;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            var step = Mathf.Min(Time.unscaledDeltaTime, MaxStep) / _seconds;
            var alpha = Mathf.MoveTowards(_group.alpha, _target, step);
            _group.alpha = alpha;
            _group.gameObject.SetActive(alpha > 0f);
            if (Mathf.Approximately(alpha, _target)) enabled = false;
        }
    }
}
