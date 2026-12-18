using UnityEngine;

namespace Game.Shared
{
    /// <summary>
    /// The models for chests and cash on the ground (GAME_DESIGN.md §4.6), from the Synty packs.
    /// Lives in Resources so the client can load it without a scene reference; filled in by
    /// Game.Editor.MainSceneSetup.EnsureLootModels.
    /// </summary>
    public sealed class LootModelSet : ScriptableObject
    {
        public const string ResourceName = "LootModelSet";

        [Tooltip("A chest with a child whose name contains 'Lid'; the client swings it open.")]
        public GameObject Chest;
        [Tooltip("Loose notes lying on the ground where somebody died.")]
        public GameObject Pile;
        [Tooltip("A bundle of notes; a few of them are heaped on the loose ones.")]
        public GameObject Stack;
    }
}
