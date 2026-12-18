using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Slides and fades one piece of menu UI in or out (the menu opening, the menu turning into
    /// the lobby). Added at runtime by <see cref="MenuController"/> and <see cref="LobbyController"/>;
    /// the prefab holds no scripts. Only for elements placed by their own anchored position,
    /// not for children of a layout group.
    /// </summary>
    public sealed class UiSlide : MonoBehaviour
    {
        /// <summary>A frame longer than this counts as this long, so a loading stall does not swallow the animation.</summary>
        private const float MaxStep = 1f / 30f;

        private RectTransform _rect;
        private CanvasGroup _group;
        private Vector2 _home, _offset;
        private bool _hasHome, _leaving;
        private float _delay, _duration, _time;

        /// <summary>Comes in from <paramref name="from"/> (relative to where it belongs) after <paramref name="delay"/> seconds.</summary>
        public static void In(Transform target, Vector2 from, float delay, float duration = 0.4f)
        {
            if (target == null) return;
            target.gameObject.SetActive(true);
            Get(target).Begin(from, delay, duration, false);
        }

        /// <summary>Goes out towards <paramref name="to"/> and is switched off when it has gone.</summary>
        public static void Out(Transform target, Vector2 to, float duration = 0.22f)
        {
            if (target == null || !target.gameObject.activeSelf) return;
            Get(target).Begin(to, 0f, duration, true);
        }

        private static UiSlide Get(Transform target) =>
            target.TryGetComponent<UiSlide>(out var slide) ? slide : target.gameObject.AddComponent<UiSlide>();

        private void Begin(Vector2 offset, float delay, float duration, bool leaving)
        {
            _rect = (RectTransform)transform;
            if (!TryGetComponent(out _group)) _group = gameObject.AddComponent<CanvasGroup>();
            if (!_hasHome)
            {
                _home = _rect.anchoredPosition;
                _hasHome = true;
            }
            _offset = offset;
            _delay = delay;
            _duration = Mathf.Max(0.01f, duration);
            _leaving = leaving;
            _time = 0f;
            // Nothing that is on its way out, or not there yet, takes clicks.
            _group.interactable = _group.blocksRaycasts = false;
            enabled = true;
            Apply(0f);
        }

        private void Update()
        {
            _time += Mathf.Min(Time.unscaledDeltaTime, MaxStep);
            var t = Mathf.Clamp01((_time - _delay) / _duration);
            Apply(t);
            if (t < 1f) return;

            enabled = false;
            if (_leaving)
            {
                gameObject.SetActive(false);
                // Back where it belongs, in case it is shown again.
                _rect.anchoredPosition = _home;
                _group.alpha = 1f;
            }
            _group.interactable = _group.blocksRaycasts = true;
        }

        private void Apply(float t)
        {
            if (_leaving)
            {
                var eased = t * t; // gathers speed as it goes
                _rect.anchoredPosition = _home + _offset * eased;
                _group.alpha = 1f - eased;
            }
            else
            {
                var u = 1f - t;
                var eased = 1f - u * u * u; // arrives fast, settles gently
                _rect.anchoredPosition = _home + _offset * (1f - eased);
                _group.alpha = Mathf.Clamp01(t * 1.6f);
            }
        }
    }
}
