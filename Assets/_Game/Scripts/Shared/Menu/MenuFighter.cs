using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// Marks one of the posed characters in Menu.unity and says which weapon it holds (none =
    /// empty hands, which is what the menu uses since 2026-11-11). Plain
    /// data: Game.Client.MenuController switches the character's idle animation on and applies
    /// the weapon hold at runtime, the same way it is done for players in a match.
    /// </summary>
    public sealed class MenuFighter : MonoBehaviour
    {
        public WeaponDefinition Weapon;
    }
}
