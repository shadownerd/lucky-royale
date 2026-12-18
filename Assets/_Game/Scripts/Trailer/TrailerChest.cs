using Game.Shared;
using UnityEngine;

namespace Game.Trailer
{
    /// <summary>
    /// A chest of the staged gameplay: the game's own model (LootModelSet) and the way
    /// Game.Client.LootView moves it: the lid wobbles while someone works on it and swings up
    /// when it opens, with a burst of gold; until then it glints.
    /// Driven by a <see cref="TrailerOpenTrack"/>.
    /// </summary>
    public sealed class TrailerChest : MonoBehaviour
    {
        private const float LidAngle = 105f, LidSeconds = 0.35f, PryAngle = 9f, PryShake = 4f;
        private static readonly Color GlintColor = new(1f, 0.86f, 0.35f);

        private Transform _lid;
        private Quaternion _lidClosed;
        private ParticleSystem _glints, _burst;
        private bool _burstDone;

        private void Awake()
        {
            var models = Resources.Load<LootModelSet>(LootModelSet.ResourceName);
            if (models == null || models.Chest == null) return;
            var model = Instantiate(models.Chest, transform);
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            foreach (var c in model.GetComponentsInChildren<Collider>()) Destroy(c);
            foreach (var t in model.GetComponentsInChildren<Transform>())
            {
                if (t.name.IndexOf("Lid", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                _lid = t;
                _lidClosed = t.localRotation;
                break;
            }
            _glints = Sparkle("Glints", 0.55f, true);
            _burst = Sparkle("Burst", 0.4f, false);
        }

        /// <summary>
        /// The chest at this moment: being worked on, or open for <paramref name="openSeconds"/>
        /// (negative: still shut).
        /// </summary>
        public void Pose(bool prying, float openSeconds)
        {
            if (_lid == null) return;
            var lid = 0f;
            if (openSeconds >= 0f) lid = LidAngle * Mathf.SmoothStep(0f, 1f, openSeconds / LidSeconds);
            else if (prying) lid = PryAngle + PryShake * Mathf.Sin(Time.time * 37f);
            _lid.localRotation = _lidClosed * Quaternion.Euler(-lid, 0f, 0f);

            if (openSeconds >= 0f && !_burstDone)
            {
                _burstDone = true;
                if (_glints != null) _glints.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                if (_burst != null) _burst.Emit(30);
            }
        }

        private ParticleSystem Sparkle(string name, float height, bool looping)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * height;
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = looping;
            main.playOnAwake = false;
            main.maxParticles = 48;
            main.startColor = GlintColor;
            main.startRotation = 45f * Mathf.Deg2Rad;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = looping ? new ParticleSystem.MinMaxCurve(1f, 1.6f) : new ParticleSystem.MinMaxCurve(0.6f, 1f);
            main.startSpeed = looping ? new ParticleSystem.MinMaxCurve(0.35f, 0.75f) : new ParticleSystem.MinMaxCurve(3f, 5.5f);
            main.startSize = looping ? new ParticleSystem.MinMaxCurve(0.07f, 0.14f) : new ParticleSystem.MinMaxCurve(0.1f, 0.2f);
            main.gravityModifier = looping ? 0f : 1.3f;
            var emission = ps.emission;
            emission.rateOverTime = looping ? 5f : 0f;
            var shape = ps.shape;
            if (looping)
            {
                shape.shapeType = ParticleSystemShapeType.Box;
                shape.scale = new Vector3(1.3f, 1.1f, 0.1f);
            }
            else
            {
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 32f;
                shape.radius = 0.3f;
            }
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = Resources.Load<Material>("CircleWall");
            if (looping) ps.Play();
            return ps;
        }
    }
}
