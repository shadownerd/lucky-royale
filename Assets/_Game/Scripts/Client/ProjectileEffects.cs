using System.Collections.Generic;
using Game.Shared;
using Unity.Netcode;
using UnityEngine;

namespace Game.Client
{
    /// <summary>
    /// Draws projectiles from <see cref="PlayerAvatar.ProjectileFired"/> using the same
    /// closed-form path as the server (<see cref="ProjectileMath"/>), positioned by the synced
    /// server clock so every client sees them in the same place. Visual only:
    /// - a projectile stops (silently) at walls and floors, like on the server;
    /// - it flies through players; only the server's <see cref="PlayerAvatar.ProjectileImpacted"/>
    ///   removes it on a hit and plays the impact, so a dodge on your screen is never overruled
    ///   by a local guess.
    /// Placeholder look until the M5 VFX pass.
    /// </summary>
    public sealed class ProjectileEffects : MonoBehaviour
    {
        private const float ImpactSeconds = 0.3f;
        /// <summary>How long a finished shot id is remembered, so a late impact still finds it.</summary>
        private const float ForgetSeconds = 2f;

        private sealed class Flying
        {
            public ProjectileShot Shot;
            public Vector3 Velocity;
            public Vector3 LastPosition;
            public GameObject Visual;
        }

        private sealed class Impact
        {
            public GameObject Visual;
            public Vector3 FullScale;
            public float Start;
            /// <summary>How long it stays. A particle burst plays itself for this long; a mesh is popped and shrunk over it.</summary>
            public float Seconds;
            public bool Burst;
        }

        private readonly Dictionary<(ulong, ushort), Flying> _flying = new();
        private readonly Dictionary<(ulong, ushort), float> _ended = new();
        private readonly List<Impact> _impacts = new();
        /// <summary>Projectiles that have ended but whose smoke is still thinning out: the visual, and when it may be put away.</summary>
        private readonly List<(GameObject Visual, float Until)> _fading = new();
        private readonly Dictionary<GameObject, Stack<GameObject>> _pools = new();
        private readonly Dictionary<GameObject, GameObject> _prefabOf = new();
        private readonly List<(ulong, ushort)> _scratch = new();
        private readonly RaycastHit[] _hits = new RaycastHit[16];

        private void OnEnable()
        {
            PlayerAvatar.ProjectileFired += OnFired;
            PlayerAvatar.ProjectileImpacted += OnImpacted;
        }

        private void OnDisable()
        {
            PlayerAvatar.ProjectileFired -= OnFired;
            PlayerAvatar.ProjectileImpacted -= OnImpacted;
        }

        private static (ulong, ushort) Key(PlayerAvatar shooter, ushort shotId) =>
            (shooter != null ? shooter.NetworkObjectId : 0UL, shotId);

        private static double Now()
        {
            var nm = NetworkManager.Singleton;
            return nm != null && nm.IsListening ? nm.ServerTime.Time : 0.0;
        }

        private void OnFired(ProjectileShot shot)
        {
            if (shot.Weapon == null || shot.Weapon.ProjectileVisual == null) return;
            var key = Key(shot.Shooter, shot.ShotId);
            if (_flying.ContainsKey(key) || _ended.ContainsKey(key)) return;

            var velocity = shot.Velocity;
            var start = shot.PositionAt(Now());
            // Pooled visuals must be moved before they are switched on, or their trail draws a
            // streak from wherever the last projectile died to this muzzle.
            var visual = Rent(shot.Weapon.ProjectileVisual, start, Orientation(shot, velocity));
            // Remote shots arrive late and are fast-forwarded, and the muzzle can poke through
            // thin cover: begin the wall sweep at the shooter's own axis, as the server does.
            var sweepStart = shot.Shooter != null
                ? new Vector3(shot.Shooter.transform.position.x, shot.Origin.y, shot.Shooter.transform.position.z)
                : shot.Origin;
            var flying = new Flying { Shot = shot, Velocity = velocity, LastPosition = sweepStart, Visual = visual };
            _flying[key] = flying;
        }

        private void OnImpacted(ProjectileImpact impact)
        {
            var key = Key(impact.Shooter, impact.ShotId);
            // The way the shot came from: where it was flying, or failing that where its shooter stands.
            var back = impact.Shooter != null ? impact.Shooter.transform.position - impact.Point : Vector3.back;
            if (_flying.TryGetValue(key, out var flying))
            {
                back = -flying.Velocity;
                End(key, flying);
            }
            if (impact.Weapon != null && impact.Weapon.ImpactVisual != null) SpawnImpact(impact, back);
        }

        private void Update()
        {
            var now = Now();

            _scratch.Clear();
            foreach (var pair in _flying) _scratch.Add(pair.Key);
            foreach (var key in _scratch)
            {
                var f = _flying[key];
                var weapon = f.Shot.Weapon;
                var age = (float)(now - f.Shot.FireTime);
                if (age >= weapon.Lifetime || f.Shot.Shooter == null)
                {
                    End(key, f);
                    continue;
                }

                var next = ProjectileMath.PositionAt(f.Shot.Origin, f.Velocity, weapon.Gravity, age);
                if (HitsWorld(f, next))
                {
                    End(key, f);
                    continue;
                }
                Place(f, next);
            }

            TickImpacts();
            TickFading();
            ForgetOldShots();
        }

        /// <summary>Walls and floors stop the visual; players never do (the server decides those).</summary>
        private bool HitsWorld(Flying f, Vector3 next)
        {
            var delta = next - f.LastPosition;
            var distance = delta.magnitude;
            if (distance < 1e-5f) return false;

            var count = Physics.SphereCastNonAlloc(f.LastPosition, f.Shot.Weapon.Radius, delta / distance, _hits, distance, PhysicsLayers.Solid, QueryTriggerInteraction.Ignore);
            for (var i = 0; i < count; i++)
            {
                if (_hits[i].collider.GetComponentInParent<PlayerAvatar>() == null) return true;
            }
            return false;
        }

        private static void Place(Flying f, Vector3 position)
        {
            f.Visual.transform.SetPositionAndRotation(position, Orientation(f.Shot, f.Velocity));
            f.LastPosition = position;
        }

        /// <summary>Face along the current flight direction (gravity bends it over time).</summary>
        private static Quaternion Orientation(ProjectileShot shot, Vector3 launchVelocity)
        {
            var age = (float)(Now() - shot.FireTime);
            var velocity = launchVelocity + Vector3.down * (shot.Weapon.Gravity * Mathf.Max(0f, age));
            return velocity.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(velocity) : Quaternion.identity;
        }

        private void End((ulong, ushort) key, Flying f)
        {
            _flying.Remove(key);
            _ended[key] = Time.time;
            Retire(f.Visual);
        }

        /// <summary>
        /// A projectile with particles (the rocket's smoke) is not switched off the moment it
        /// lands: its mesh goes, it stops giving off new particles, and it is put away when the
        /// ones already in the air have faded.
        /// </summary>
        private void Retire(GameObject visual)
        {
            if (visual == null) return;
            var systems = visual.GetComponentsInChildren<ParticleSystem>();
            if (systems.Length == 0)
            {
                Return(visual);
                return;
            }

            var longest = 0f;
            foreach (var ps in systems)
            {
                ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                longest = Mathf.Max(longest, ps.main.startLifetime.constantMax);
            }
            foreach (var mesh in visual.GetComponentsInChildren<MeshRenderer>()) mesh.enabled = false;
            _fading.Add((visual, Time.time + longest));
        }

        private void TickFading()
        {
            for (var i = _fading.Count - 1; i >= 0; i--)
            {
                var (visual, until) = _fading[i];
                if (Time.time < until) continue;
                _fading.RemoveAt(i);
                if (visual == null) continue;
                foreach (var mesh in visual.GetComponentsInChildren<MeshRenderer>(true)) mesh.enabled = true;
                Return(visual);
            }
        }

        private void ForgetOldShots()
        {
            if (_ended.Count == 0) return;
            _scratch.Clear();
            foreach (var pair in _ended)
                if (Time.time - pair.Value > ForgetSeconds) _scratch.Add(pair.Key);
            foreach (var key in _scratch) _ended.Remove(key);
        }

        // ---- Impacts ---------------------------------------------------------------------------

        private void SpawnImpact(ProjectileImpact impact, Vector3 back)
        {
            var prefab = impact.Weapon.ImpactVisual;

            // A particle prefab is a burst, played once (Rent starts it) and put away when it has
            // run out. An explosion is built one metre in radius and scaled to the splash; a
            // bullet hit is thrown back toward the shooter and a little upward.
            if (prefab.TryGetComponent<ParticleSystem>(out _))
            {
                GameObject burst;
                if (impact.Weapon.SplashRadius > 0f)
                {
                    burst = Rent(prefab, impact.Point, Quaternion.identity);
                    burst.transform.localScale = prefab.transform.localScale * impact.Weapon.SplashRadius;
                }
                else
                {
                    back.y = 0f;
                    back = back.sqrMagnitude > 1e-6f ? back.normalized : Vector3.back;
                    burst = Rent(prefab, impact.Point, Quaternion.LookRotation(back + Vector3.up * 0.35f));
                    burst.transform.localScale = prefab.transform.localScale * (impact.HitPlayer ? 1.3f : 1f);
                }
                var seconds = 0f;
                foreach (var ps in burst.GetComponentsInChildren<ParticleSystem>())
                {
                    var main = ps.main;
                    seconds = Mathf.Max(seconds, main.startDelay.constantMax + main.startLifetime.constantMax);
                }
                _impacts.Add(new Impact { Visual = burst, Start = Time.time, Seconds = seconds + 0.1f, Burst = true });
                return;
            }

            var visual = Rent(prefab, impact.Point, Quaternion.identity);
            var scale = impact.Weapon.SplashRadius > 0f
                ? Vector3.one * (impact.Weapon.SplashRadius * 2f)
                : prefab.transform.localScale * (impact.HitPlayer ? 1.6f : 1f);
            visual.transform.localScale = scale * 0.3f;
            _impacts.Add(new Impact { Visual = visual, FullScale = scale, Start = Time.time, Seconds = ImpactSeconds });
        }

        private void TickImpacts()
        {
            for (var i = _impacts.Count - 1; i >= 0; i--)
            {
                var impact = _impacts[i];
                var t = (Time.time - impact.Start) / impact.Seconds;
                if (t >= 1f)
                {
                    Return(impact.Visual);
                    _impacts.RemoveAt(i);
                    continue;
                }
                if (impact.Burst) continue;
                // Pop out fast, then shrink away.
                var s = t < 0.3f ? Mathf.Lerp(0.3f, 1f, t / 0.3f) : Mathf.Lerp(1f, 0f, (t - 0.3f) / 0.7f);
                impact.Visual.transform.localScale = impact.FullScale * s;
            }
        }

        // ---- Pooling ---------------------------------------------------------------------------

        private GameObject Rent(GameObject prefab, Vector3 position, Quaternion rotation)
        {
            if (!_pools.TryGetValue(prefab, out var pool))
            {
                pool = new Stack<GameObject>();
                _pools[prefab] = pool;
            }

            GameObject go;
            if (pool.Count > 0)
            {
                go = pool.Pop();
                go.transform.SetPositionAndRotation(position, rotation);
            }
            else
            {
                go = Instantiate(prefab, position, rotation, transform);
            }
            _prefabOf[go] = prefab;
            go.transform.localScale = prefab.transform.localScale;
            go.SetActive(true);
            // Clear after the move and activation so no segment links the old and new spots.
            foreach (var trail in go.GetComponentsInChildren<TrailRenderer>()) trail.Clear();
            // Particles start afresh from the new spot (a pooled rocket would otherwise show its last flight's smoke).
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>())
            {
                ps.Clear(false);
                ps.Play(false);
            }
            return go;
        }

        private void Return(GameObject go)
        {
            if (go == null) return;
            go.SetActive(false);
            if (_prefabOf.TryGetValue(go, out var prefab)) _pools[prefab].Push(go);
            else Destroy(go);
        }
    }
}
