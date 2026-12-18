using System.Collections.Generic;
using Game.Shared;
using UnityEngine;

namespace Game.Trailer
{
    /// <summary>
    /// The shots of the staged gameplay: each one is the weapon's own projectile and impact prefab,
    /// flown by the game's maths (Game.Shared.ProjectileMath) and put away the way
    /// Game.Client.ProjectileEffects does it (which needs the network: a rocket's smoke thins out
    /// instead of vanishing, an impact that is a mesh pops and shrinks, a splash impact is scaled
    /// to the blast). Unlike the game, where a shot lands is decided by the timeline, not by
    /// physics: it flies to the point it was aimed at and does the damage it was told to. Only a
    /// shot with no damage to do is stopped by the cover in its way.
    ///
    /// Made by the first shot; lives on its own object.
    /// </summary>
    public sealed class TrailerShots : MonoBehaviour
    {
        private const float ImpactSeconds = 0.3f;
        /// <summary>
        /// How a blast throws a body, in multiples of a bullet's kill (5.5 m/s along, 1.6 m/s up):
        /// about 12 m/s along and 7 m/s up, from a point this many metres back along the shot.
        /// </summary>
        private const float BlastForce = 2.2f, BlastLift = 4.5f, BlastSetBack = 1.5f;

        private sealed class Flying
        {
            public WeaponDefinition Weapon;
            public GameObject Visual;
            public Vector3 Origin, Velocity;
            public float Age, Reach;
            public TrailerActor Shooter, Victim;
            public int Damage;
            public bool Lead;
            public Vector3 Last;
        }

        private sealed class Pop
        {
            public GameObject Visual;
            public Vector3 FullScale;
            public float Age;
        }

        private static TrailerShots s_Instance;
        private static ushort s_NextId = 1;
        private readonly List<Flying> _flying = new();
        private readonly List<Pop> _pops = new();

        private static TrailerShots Instance
        {
            get
            {
                if (s_Instance == null) s_Instance = new GameObject("TrailerShots").AddComponent<TrailerShots>();
                return s_Instance;
            }
        }

        /// <summary>
        /// One pull of the trigger by <paramref name="shooter"/> at <paramref name="point"/>.
        /// <paramref name="damage"/> goes to <paramref name="victim"/> when the shot arrives, or,
        /// for a weapon with a blast, to every actor inside it. Zero damage is a shot that only looks.
        /// </summary>
        public static void Fire(TrailerActor shooter, Vector3 point, TrailerActor victim, int damage)
        {
            var weapon = shooter != null ? shooter.Weapon : null;
            if (weapon == null || !Application.isPlaying) return;
            shooter.Attack();
            var origin = shooter.Muzzle;

            // Fists, bat, pan: no projectile, the blow lands at once.
            if (weapon.ProjectileVisual == null)
            {
                Instance.Impact(weapon, point, origin - point, shooter, victim, damage, true);
                return;
            }

            var aim = point - origin;
            var flat = new Vector3(aim.x, 0f, aim.z);
            var pellets = Mathf.Max(1, weapon.Pellets);
            var id = s_NextId;
            s_NextId += (ushort)pellets;
            for (var i = 0; i < pellets; i++)
            {
                var shot = new Flying { Weapon = weapon, Origin = origin, Shooter = shooter, Lead = i == 0, Last = origin };
                if (weapon.Gravity > 0f || weapon.LaunchAngle > 0f)
                {
                    // An arc: launched as the game launches it, it comes down where it comes down.
                    shot.Velocity = ProjectileMath.LaunchVelocity(ProjectileMath.SpreadDirection(flat.normalized, weapon.SpreadDegrees, id, i), weapon);
                    shot.Reach = -1f;
                }
                else
                {
                    var direction = pellets > 1 ? ProjectileMath.SpreadDirection(aim.normalized, weapon.SpreadDegrees, id, i) : aim.normalized;
                    shot.Velocity = direction * weapon.Speed;
                    shot.Reach = aim.magnitude;
                }
                if (shot.Lead)
                {
                    shot.Victim = victim;
                    shot.Damage = damage;
                }
                shot.Visual = Instantiate(weapon.ProjectileVisual, origin, Quaternion.LookRotation(shot.Velocity));
                Instance._flying.Add(shot);
            }
        }

        /// <summary>Seconds and metres an arcing weapon's shot flies before it comes down, fired level from <paramref name="height"/>.</summary>
        public static void ArcLanding(WeaponDefinition weapon, float height, out float seconds, out float metres)
        {
            var v = ProjectileMath.LaunchVelocity(Vector3.forward, weapon);
            var g = Mathf.Max(0.01f, weapon.Gravity);
            seconds = (v.y + Mathf.Sqrt(v.y * v.y + 2f * g * height)) / g;
            metres = new Vector2(v.x, v.z).magnitude * seconds;
        }

        private void Update()
        {
            var dt = Time.deltaTime;
            for (var i = _flying.Count - 1; i >= 0; i--)
            {
                var shot = _flying[i];
                shot.Age += dt;
                var weapon = shot.Weapon;
                var position = ProjectileMath.PositionAt(shot.Origin, shot.Velocity, weapon.Gravity, shot.Age);
                var velocity = shot.Velocity + Vector3.down * (weapon.Gravity * shot.Age);
                var arrived = shot.Reach >= 0f ? weapon.Speed * shot.Age >= shot.Reach : position.y <= 0.1f;

                // A shot that is only for show stops on whatever cover is in its way, as in the game.
                // One that has damage to do always arrives: the timeline has decided that it hits.
                if (shot.Damage <= 0 && !arrived)
                {
                    var step = position - shot.Last;
                    if (step.sqrMagnitude > 1e-6f &&
                        Physics.SphereCast(shot.Last, Mathf.Max(0.02f, weapon.Radius), step.normalized, out var wall, step.magnitude, PhysicsLayers.Solid, QueryTriggerInteraction.Ignore))
                    {
                        if (shot.Lead || weapon.Pellets > 1) Impact(weapon, wall.point, -velocity, shot.Shooter, null, 0, false);
                        Retire(shot.Visual);
                        _flying.RemoveAt(i);
                        continue;
                    }
                }
                shot.Last = position;
                if (arrived || shot.Age >= weapon.Lifetime)
                {
                    if (shot.Reach >= 0f) position = shot.Origin + shot.Velocity.normalized * shot.Reach;
                    else position.y = Mathf.Max(position.y, 0.1f);
                    if (arrived && (shot.Lead || weapon.Pellets > 1))
                        Impact(weapon, position, -velocity, shot.Shooter, shot.Victim, shot.Damage, shot.Victim != null);
                    Retire(shot.Visual);
                    _flying.RemoveAt(i);
                    continue;
                }
                if (shot.Visual != null)
                    shot.Visual.transform.SetPositionAndRotation(position, velocity.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(velocity) : Quaternion.identity);
            }

            for (var i = _pops.Count - 1; i >= 0; i--)
            {
                var pop = _pops[i];
                pop.Age += dt;
                var t = pop.Age / ImpactSeconds;
                if (t >= 1f || pop.Visual == null)
                {
                    if (pop.Visual != null) Destroy(pop.Visual);
                    _pops.RemoveAt(i);
                    continue;
                }
                var s = t < 0.3f ? Mathf.Lerp(0.3f, 1f, t / 0.3f) : Mathf.Lerp(1f, 0f, (t - 0.3f) / 0.7f);
                pop.Visual.transform.localScale = pop.FullScale * s;
            }
        }

        private void Impact(WeaponDefinition weapon, Vector3 point, Vector3 back, TrailerActor shooter, TrailerActor victim, int damage, bool hitPlayer)
        {
            var prefab = weapon.ImpactVisual;
            if (prefab != null)
            {
                if (prefab.TryGetComponent<ParticleSystem>(out _))
                {
                    GameObject burst;
                    if (weapon.SplashRadius > 0f)
                    {
                        burst = Instantiate(prefab, point, Quaternion.identity);
                        burst.transform.localScale = prefab.transform.localScale * weapon.SplashRadius;
                    }
                    else
                    {
                        back.y = 0f;
                        var facing = back.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(back.normalized + Vector3.up * 0.35f) : Quaternion.identity;
                        burst = Instantiate(prefab, point, facing);
                        burst.transform.localScale = prefab.transform.localScale * (hitPlayer ? 1.3f : 1f);
                    }
                    var seconds = 0f;
                    foreach (var ps in burst.GetComponentsInChildren<ParticleSystem>())
                        seconds = Mathf.Max(seconds, ps.main.startDelay.constantMax + ps.main.startLifetime.constantMax);
                    Destroy(burst, seconds + 0.1f);
                }
                else
                {
                    var full = weapon.SplashRadius > 0f ? Vector3.one * (weapon.SplashRadius * 2f) : prefab.transform.localScale * (hitPlayer ? 1.6f : 1f);
                    var visual = Instantiate(prefab, point, Quaternion.identity);
                    visual.transform.localScale = full * 0.3f;
                    _pops.Add(new Pop { Visual = visual, FullScale = full });
                }
            }

            if (damage <= 0) return;
            if (weapon.SplashRadius > 0f)
            {
                // A blast throws its dead much harder and higher than a bullet does: off their feet,
                // away from the blast and on along the way the shot was flying. (Thrown from a point
                // a little back along the shot, so a body the blast lands right under still has a way to go.)
                back.y = 0f;
                var from = point + (back.sqrMagnitude > 1e-6f ? back.normalized * BlastSetBack : Vector3.zero);
                for (var i = TrailerActor.All.Count - 1; i >= 0; i--)
                {
                    var actor = TrailerActor.All[i];
                    if (actor == shooter || (actor.transform.position - point).magnitude > weapon.SplashRadius + 0.5f) continue;
                    actor.Hit(damage, shooter, weapon, from, BlastForce, BlastLift);
                }
            }
            else if (victim != null)
            {
                victim.Hit(damage, shooter, weapon, shooter != null ? shooter.transform.position : point - back);
            }
        }

        /// <summary>Smoke and sparks thin out instead of vanishing with the projectile (ProjectileEffects.Retire).</summary>
        private static void Retire(GameObject visual)
        {
            if (visual == null) return;
            var systems = visual.GetComponentsInChildren<ParticleSystem>();
            if (systems.Length == 0)
            {
                Destroy(visual);
                return;
            }
            var linger = 0f;
            foreach (var ps in systems)
            {
                ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
                linger = Mathf.Max(linger, ps.main.startLifetime.constantMax);
            }
            foreach (var mesh in visual.GetComponentsInChildren<MeshRenderer>()) mesh.enabled = false;
            Destroy(visual, linger);
        }
    }
}
