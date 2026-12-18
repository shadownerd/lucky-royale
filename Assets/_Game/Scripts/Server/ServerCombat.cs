using System.Collections.Generic;
using Game.Shared;
using Unity.Netcode;
using UnityEngine;

namespace Game.Server
{
    /// <summary>
    /// Fire validation, projectile simulation and damage (TECHNICAL_DESIGN.md §5.4).
    ///
    /// A fire request is checked (alive, holds that weapon, has ammo, off cooldown, muzzle near
    /// the shooter), costs one round, its fire time is clamped to at most <see cref="FireRules.MaxRewindSeconds"/> in
    /// the past, and the launch is relayed to every other peer. The server then sweeps a sphere
    /// along the closed-form path each frame (<see cref="ProjectileMath"/>) against its own view
    /// of the world; it alone decides hits. No projectile is a NetworkObject.
    /// </summary>
    public static class ServerCombat
    {
        private sealed class LiveProjectile
        {
            public ProjectileShot Shot;
            public Vector3 Velocity;
            public Vector3 LastPosition;
        }

        private static readonly Dictionary<ulong, double> s_LastFire = new();
        private static readonly List<LiveProjectile> s_Live = new();
        private static readonly RaycastHit[] s_Hits = new RaycastHit[32];
        private static readonly Collider[] s_Overlaps = new Collider[64];
        private static readonly HashSet<PlayerAvatar> s_Splashed = new();
        private static readonly List<ProjectileShot> s_Expanded = new();

        /// <summary>
        /// Nobody takes damage: set by <see cref="MatchDirector"/> while the last player standing
        /// collects the cash on the ground, so a stray grenade or the circle cannot undo the win.
        /// </summary>
        public static bool Ceasefire;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Register()
        {
            Ceasefire = false;
            s_LastFire.Clear();
            s_Live.Clear();
            ServerHooks.Fire = OnFire;
            ServerHooks.LuckyNumberPicked = DiceRoller.OnLuckyNumberPicked;
            ServerHooks.OpenChest = LootDirector.OnOpenRequest;
            PlayerAvatar.Despawned -= Forget;
            PlayerAvatar.Despawned += Forget;
        }

        private static void Forget(PlayerAvatar avatar)
        {
            // Leaving a match alive counts as dying: the cash carried splits the same way (GAME_DESIGN.md §4.6).
            if (avatar.IsAlive.Value) LootDirector.OnDeath(avatar, leaving: true);
            WalletService.Forget(avatar);
            s_LastFire.Remove(avatar.NetworkObjectId);
            s_Live.RemoveAll(p => p.Shot.Shooter == avatar);
        }

        private static void OnFire(PlayerAvatar shooter, ushort shotId, byte weaponId, Vector3 origin, Vector3 aimDirection, double fireTime)
        {
            var nm = shooter.NetworkManager;
            if (nm == null || !nm.IsServer) return;
            if (!shooter.IsAlive.Value || weaponId != shooter.WeaponId.Value) return;

            var weapon = shooter.Weapon;
            if (weapon == null) return;
            if (!FireRules.OriginPlausible((origin - shooter.EyePosition).sqrMagnitude)) return;
            if (aimDirection.sqrMagnitude < 1e-6f || float.IsNaN(aimDirection.x)) return;

            var now = nm.ServerTime.Time;
            var last = s_LastFire.TryGetValue(shooter.NetworkObjectId, out var t) ? t : double.NegativeInfinity;
            if (!FireRules.CooldownElapsed(last, now, weapon.FireInterval)) return;
            if (shooter.Ammo.Value == 0) return;
            s_LastFire[shooter.NetworkObjectId] = now;

            // One round per trigger pull, however many pellets it throws.
            var runsDry = false;
            if (shooter.Ammo.Value > 0 && shooter.Power != PowerUpKind.UnlimitedAmmo)
            {
                shooter.Ammo.Value--;
                runsDry = shooter.Ammo.Value == 0;
            }

            var clamped = FireRules.ClampFireTime(fireTime, now);
            s_Expanded.Clear();
            PlayerAvatar.ExpandShot(shooter, shotId, weaponId, weapon, origin, aimDirection, clamped, s_Expanded);
            // The muzzle is up to a metre in front of the shooter. Start the first sweep at the
            // shooter's own axis, so a barrel poked through a wall or crate hits that cover
            // instead of firing from its far side.
            var sweepStart = new Vector3(shooter.transform.position.x, origin.y, shooter.transform.position.z);
            foreach (var pellet in s_Expanded)
                s_Live.Add(new LiveProjectile { Shot = pellet, Velocity = pellet.Velocity, LastPosition = sweepStart });

            shooter.ProjectileSpawnRpc(shotId, weaponId, origin, aimDirection, clamped);

            // Empty: drop to the unlimited fallback so nobody stands there with nothing (GAME_DESIGN.md §4.4).
            if (runsDry) DiceRoller.GiveFallback(shooter);
        }

        /// <summary>Advance every projectile to the current server time. Called by <see cref="ServerGame"/>.</summary>
        public static void Tick(double now)
        {
            if (s_Live.Count == 0) return;

            // Remote avatars are moved by NetworkTransform; make sure physics sees where they are.
            Physics.SyncTransforms();

            for (var i = s_Live.Count - 1; i >= 0; i--)
            {
                var p = s_Live[i];
                var shot = p.Shot;
                if (shot.Shooter == null || !shot.Shooter.IsSpawned)
                {
                    s_Live.RemoveAt(i);
                    continue;
                }

                var weapon = shot.Weapon;
                var age = (float)(now - shot.FireTime);
                var expired = age >= weapon.Lifetime;
                if (expired) age = weapon.Lifetime;

                var next = ProjectileMath.PositionAt(shot.Origin, p.Velocity, weapon.Gravity, age);
                if (Sweep(shot, p.LastPosition, next, out var point, out var victim))
                {
                    s_Live.RemoveAt(i);
                    Resolve(shot, point, victim);
                    continue;
                }

                p.LastPosition = next;
                if (expired) s_Live.RemoveAt(i);
            }
        }

        /// <summary>Nearest thing the projectile touches between two points, ignoring its shooter and the dead.</summary>
        private static bool Sweep(ProjectileShot shot, Vector3 from, Vector3 to, out Vector3 point, out PlayerAvatar victim)
        {
            point = to;
            victim = null;
            var delta = to - from;
            var distance = delta.magnitude;
            if (distance < 1e-5f) return false;

            var count = Physics.SphereCastNonAlloc(from, shot.Weapon.Radius, delta / distance, s_Hits, distance, PhysicsLayers.Solid, QueryTriggerInteraction.Ignore);
            var best = float.MaxValue;
            var found = false;
            for (var i = 0; i < count; i++)
            {
                var hit = s_Hits[i];
                if (hit.collider.transform.IsChildOf(shot.Shooter.transform)) continue;
                var avatar = hit.collider.GetComponentInParent<PlayerAvatar>();
                if (avatar != null && !avatar.IsAlive.Value) continue;
                if (hit.distance >= best) continue;

                best = hit.distance;
                found = true;
                victim = avatar;
                // distance 0 means the sphere started overlapping; use the start point.
                point = hit.distance > 0f ? from + delta / distance * hit.distance : from;
            }
            return found;
        }

        private static void Resolve(ProjectileShot shot, Vector3 point, PlayerAvatar victim)
        {
            var weapon = shot.Weapon;
            var shooter = shot.Shooter;

            if (victim != null) ApplyDamage(victim, weapon.Damage, shooter);

            if (weapon.SplashRadius > 0f && weapon.SplashDamage > 0)
            {
                s_Splashed.Clear();
                var count = Physics.OverlapSphereNonAlloc(point, weapon.SplashRadius, s_Overlaps, PhysicsLayers.Solid, QueryTriggerInteraction.Ignore);
                for (var i = 0; i < count; i++)
                {
                    var avatar = s_Overlaps[i].GetComponentInParent<PlayerAvatar>();
                    if (avatar == null || avatar == victim || !s_Splashed.Add(avatar)) continue;
                    if (avatar == shooter && !weapon.SplashHurtsShooter) continue;

                    var centre = avatar.transform.position + Vector3.up;
                    var damage = FireRules.SplashDamage(weapon.SplashDamage, Vector3.Distance(point, centre), weapon.SplashRadius);
                    if (damage > 0) ApplyDamage(avatar, damage, shooter);
                }
            }

            shooter.ProjectileImpactRpc(shot.ShotId, shot.WeaponId, point, victim != null);
        }

        /// <summary>Server only. Also used later for circle damage and melee.</summary>
        public static void ApplyDamage(PlayerAvatar victim, int damage, PlayerAvatar attacker)
        {
            if (!victim.IsAlive.Value || Ceasefire) return;

            // Power-ups: the attacker's damage boost first, then the victim's shield takes what it can.
            var config = MatchState.Instance != null ? MatchState.Instance.Config : null;
            if (attacker != null && attacker != victim && attacker.Power == PowerUpKind.Damage && config != null)
                damage = PowerUps.Boosted(damage, config.DamageMultiplier);
            if (victim.Shield.Value > 0)
            {
                var shield = victim.Shield.Value;
                damage = PowerUps.Absorb(ref shield, damage);
                victim.Shield.Value = shield;
                // Shot away: the shield is gone for good, and its pad stays empty until the next roll.
                if (shield == 0 && victim.Power == PowerUpKind.Shield) victim.PowerUp.Value = (byte)PowerUpKind.None;
                if (damage <= 0) return;
            }

            var health = FireRules.ApplyDamage(victim.Health.Value, damage);
            victim.Health.Value = health;
            if (health > 0) return;

            victim.IsAlive.Value = false;
            victim.Deaths.Value++;
            victim.RespawnAt.Value = victim.NetworkManager.ServerTime.Time + PlayerAvatar.RespawnDelaySeconds;
            if (attacker != null && attacker != victim) attacker.Kills.Value++;

            LootDirector.OnDeath(victim);
            victim.KilledRpc(attacker != null ? attacker.NetworkObjectId : 0UL);
            Debug.Log($"[Server] {(attacker != null ? attacker.DisplayName : "?")} killed {victim.DisplayName}");
        }
    }
}
