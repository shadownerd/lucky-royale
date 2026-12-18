using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// The 3D models that float over the power-up pads, one per <see cref="PowerUpKind"/>
    /// (Art/Models/PowerUps, built by Art-Source/power_up_icons.py in Blender). Lives in
    /// Resources so the client can load it without a scene reference; filled in by
    /// Game.Editor.MainSceneSetup.EnsurePowerUpIcons.
    /// </summary>
    public sealed class PowerUpIconSet : ScriptableObject
    {
        public const string ResourceName = "PowerUpIconSet";

        public Mesh Shield, UnlimitedAmmo, Speed, Damage, Heal;

        public Mesh Get(PowerUpKind kind) => kind switch
        {
            PowerUpKind.Shield => Shield,
            PowerUpKind.UnlimitedAmmo => UnlimitedAmmo,
            PowerUpKind.Speed => Speed,
            PowerUpKind.Damage => Damage,
            PowerUpKind.Heal => Heal,
            _ => null,
        };
    }
}
