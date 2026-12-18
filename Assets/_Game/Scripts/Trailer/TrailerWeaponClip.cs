using Game.Shared;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>For as long as this clip lasts, the actor on its <see cref="TrailerWeaponTrack"/> holds <see cref="Weapon"/>.</summary>
    public sealed class TrailerWeaponClip : PlayableAsset, ITimelineClipAsset
    {
        public WeaponDefinition Weapon;

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
