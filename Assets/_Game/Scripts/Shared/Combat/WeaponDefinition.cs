using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// A weapon as data (TECHNICAL_DESIGN.md §5.4). Every ranged weapon fires projectiles that
    /// every peer simulates from the same start (origin, direction, server fire time), see
    /// <see cref="ProjectileMath"/>. Melee weapons are the same thing with a very short range and
    /// no visible projectile. Which tier a weapon belongs to and how much ammo it comes with is
    /// not here: that is the pools' job (<see cref="MatchConfig"/>).
    /// </summary>
    [CreateAssetMenu(menuName = "Lucky Number/Weapon", fileName = "Weapon_New")]
    public sealed class WeaponDefinition : ScriptableObject
    {
        public string DisplayName = "Pistol";

        [Header("Firing")]
        [Tooltip("Seconds between shots. 0.25 = 4 shots per second.")]
        [Min(0.02f)] public float FireInterval = 0.25f;

        [Tooltip("Hold the fire button to keep shooting.")]
        public bool Automatic = true;

        [Tooltip("Projectiles per shot (shotgun). Each one is a full projectile; one round of ammo per shot.")]
        [Range(1, 12)] public int Pellets = 1;

        [Tooltip("Total fan in degrees the projectiles are scattered over. 0 = dead straight.")]
        [Range(0f, 60f)] public float SpreadDegrees;

        [Tooltip("A swing, not a shot: bots close in, and the HUD shows no ammo.")]
        public bool Melee;

        [Header("Carrying it")]
        [Tooltip("Run speed while this weapon is held, as a share of the normal speed. 1 = no penalty; better weapons are heavier, so whoever holds one can be outrun.")]
        [Range(0.5f, 1f)] public float MoveSpeedFactor = 1f;

        [Header("Projectile")]
        [Tooltip("Metres per second at launch.")]
        [Min(1f)] public float Speed = 40f;

        [Tooltip("Degrees above horizontal at launch. 0 for bullets, ~20 for thrown rocks.")]
        [Range(0f, 60f)] public float LaunchAngle;

        [Tooltip("Downward acceleration in m/s². 0 flies straight.")]
        [Min(0f)] public float Gravity;

        [Tooltip("Collision sphere radius in metres. Bigger is easier to hit with, harder to dodge.")]
        [Min(0.01f)] public float Radius = 0.12f;

        [Tooltip("Distance after which the projectile disappears.")]
        [Min(1f)] public float Range = 30f;

        [Header("Damage")]
        [Tooltip("Damage to a player hit directly.")]
        [Min(0)] public int Damage = 20;

        [Tooltip("0 = no explosion. Otherwise players within this radius of the impact take splash damage.")]
        [Min(0f)] public float SplashRadius;

        [Tooltip("Splash damage at the centre, falling off linearly to 0 at the edge.")]
        [Min(0)] public int SplashDamage;

        [Tooltip("Rocket jumping is not a thing here: true means you can blow yourself up.")]
        public bool SplashHurtsShooter = true;

        [Header("Presentation (client only reads these)")]
        [Tooltip("Mesh/trail shown in flight. No colliders, no scripts.")]
        public GameObject ProjectileVisual;

        [Tooltip("Shown where the server ends the projectile. Scaled to the splash radius if it explodes.")]
        public GameObject ImpactVisual;

        [Tooltip("White silhouette shown on the HUD (made by Game.Editor.WeaponIconSetup from the model).")]
        public Sprite Icon;

        [Header("In the hands (client only reads these; see Game.Client.WeaponHoldIk)")]
        [Tooltip("Model shown in the hands: pivot at the grip, barrel along +Z. None = empty hands.")]
        public GameObject Model;

        [Tooltip("Where the grip pivot sits, in character space (metres, x right, y up, z forward).")]
        public Vector3 MountPosition = new(0.02f, 1.38f, 0.58f);

        [Tooltip("Tilt of the weapon relative to the character's facing (degrees). 0 = pointing where shots go.")]
        public Vector3 MountEuler;

        [Tooltip("Tip of the barrel relative to the grip pivot. Projectiles start here (PlayerAvatar.MuzzlePosition).")]
        public Vector3 Muzzle = new(0f, 0.04f, 0.3f);

        [Tooltip("Right wrist relative to the weapon, the direction wrist → knuckles, and the direction the back of the hand faces.")]
        public Vector3 RightWrist = new(0.03f, -0.01f, -0.08f);
        public Vector3 RightFingers = new(-0.15f, -0.25f, 1f);
        public Vector3 RightBackOfHand = new(1f, 0.3f, 0f);

        [Tooltip("No model, but the arms are still posed (fists): both hands up in a guard at the grip markers, and an attack is a punch with one hand, then the other.")]
        public bool BareHands;

        [Tooltip("Thrown by hand (the rock): the arm whips forward when it is fired and the model is out of the hand until the arm is back.")]
        public bool Thrown;

        [Tooltip("Off = held in the right hand only; the left arm keeps its run animation.")]
        public bool TwoHanded = true;
        public Vector3 LeftWrist = new(-0.06f, -0.07f, -0.06f);
        public Vector3 LeftFingers = new(0.75f, 0.1f, 0.65f);
        public Vector3 LeftBackOfHand = new(-0.6f, -0.5f, 0.6f);

        /// <summary>Seconds of flight before it expires (range / speed).</summary>
        public float Lifetime => Range / Speed;
    }
}
