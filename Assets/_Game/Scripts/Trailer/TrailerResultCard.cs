using System;
using System.Reflection;
using Game.Client;
using UnityEngine;

namespace Game.Trailer
{
    /// <summary>
    /// The game's own match result card (Game.Client.MatchResultCard: VICTORY!, placement, cash,
    /// eliminations, survived, MAIN MENU) at the end of the staged gameplay. The real component
    /// builds and animates the card; it is kept switched off, because left to itself it looks for
    /// a match, finds none and hides the card, and its private Show and Draw are called from here
    /// instead (the way TECHNICAL_DESIGN §9.4d says to look at the card without playing).
    /// Driven by a <see cref="TrailerResultTrack"/>.
    /// </summary>
    public sealed class TrailerResultCard : MonoBehaviour
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        private MatchResultCard _card;
        private MethodInfo _show, _draw, _hide;
        private bool _shown;

        /// <summary>The winner's card, <paramref name="age"/> seconds after it came up.</summary>
        public void Show(int placement, int participants, int cash, int kills, float survivedSeconds, float age)
        {
            if (_card == null && !Make()) return;
            if (!_shown)
            {
                _shown = true;
                typeof(MatchResultCard).GetField("_survived", Hidden)?.SetValue(_card, survivedSeconds);
                var kind = typeof(MatchResultCard).GetNestedType("Kind", BindingFlags.NonPublic);
                _show.Invoke(_card, new[] { Enum.Parse(kind, "Victory") });
            }
            _draw.Invoke(_card, new object[] { placement, participants, cash, kills, Mathf.Max(0f, age) });
        }

        public void Hide()
        {
            if (!_shown) return;
            _shown = false;
            _hide?.Invoke(_card, null);
        }

        private bool Make()
        {
            var type = typeof(MatchResultCard);
            _show = type.GetMethod("Show", Hidden);
            _draw = type.GetMethod("Draw", Hidden);
            _hide = type.GetMethod("Hide", Hidden);
            if (_show == null || _draw == null)
            {
                Debug.LogError("[Trailer] MatchResultCard no longer has the Show and Draw this was written against.");
                return false;
            }
            var go = new GameObject("MatchResultCard");
            go.transform.SetParent(transform, false);
            _card = go.AddComponent<MatchResultCard>();
            _card.enabled = false;
            return true;
        }
    }
}
