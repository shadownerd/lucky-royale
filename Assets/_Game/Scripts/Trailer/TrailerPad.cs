using Game.Client;
using Game.Shared;
using UnityEngine;

namespace Game.Trailer
{
    /// <summary>
    /// A power-up pad of the staged gameplay: the game's own pad and hologram
    /// (PowerUpPadsView.BuildSample), bobbing and turning as it does there. The first living actor
    /// to step on it takes the power-up: the hologram goes, the ring turns grey, and he wears it.
    /// </summary>
    public sealed class TrailerPad : MonoBehaviour
    {
        public PowerUpKind Kind = PowerUpKind.Shield;
        public float Radius = 1.3f;

        private GameObject _visual;
        private Transform _icon;
        private bool _taken;
        private float _phase;

        private void Start()
        {
            _phase = transform.position.x * 1.7f;
            Build(false);
        }

        private void Build(bool taken)
        {
            if (_visual != null) Destroy(_visual);
            _visual = PowerUpPadsView.BuildSample(transform, Vector3.zero, Camera.main, (int)Kind, taken, Radius);
            _icon = _visual != null && !taken ? _visual.transform.Find("Icon") : null;
        }

        private void Update()
        {
            if (_icon != null)
            {
                _icon.localPosition = new Vector3(0f, 1.75f + 0.12f * Mathf.Sin(Time.time * 2.1f + _phase), 0f);
                _icon.localRotation = Quaternion.Euler(0f, Time.time * 80f + _phase * 57f, 0f);
            }
            if (_taken) return;
            foreach (var actor in TrailerActor.All)
            {
                if (actor.Dead) continue;
                var to = actor.transform.position - transform.position;
                to.y = 0f;
                if (to.magnitude > Radius) continue;
                _taken = true;
                Build(true);
                actor.GivePowerUp(Kind);
                break;
            }
        }
    }
}
