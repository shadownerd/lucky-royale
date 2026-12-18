using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// Every weapon in the game, indexed by id. The id is what goes over the network
    /// (one byte), so order matters: append, never reorder. Tier pools (MatchConfig) refer to these.
    /// </summary>
    [CreateAssetMenu(menuName = "Lucky Number/Weapon Catalog", fileName = "WeaponCatalog")]
    public sealed class WeaponCatalog : ScriptableObject
    {
        public WeaponDefinition[] Weapons = new WeaponDefinition[0];

        public int Count => Weapons.Length;

        /// <summary>Network id of a weapon, or -1 if it is not in the catalog.</summary>
        public int IndexOf(WeaponDefinition weapon) => weapon != null ? System.Array.IndexOf(Weapons, weapon) : -1;

        public WeaponDefinition Get(int id) =>
            id >= 0 && id < Weapons.Length ? Weapons[id] : null;
    }
}
