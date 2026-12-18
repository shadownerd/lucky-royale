using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// For as long as this clip lasts the actor on its <see cref="TrailerFireTrack"/> faces
    /// <see cref="Target"/> and attacks it with whatever he holds, one shot (or swing) every
    /// <see cref="Interval"/> seconds, the first at the start of the clip.
    /// </summary>
    public sealed class TrailerFireClip : PlayableAsset, ITimelineClipAsset
    {
        [Tooltip("Whom or what he shoots at: an actor, or any marker.")]
        public ExposedReference<Transform> Target;
        [Tooltip("Seconds between shots. 0 uses the weapon's own rate of fire.")]
        public float Interval;
        [Tooltip("Health each hit takes from the target (100 is a full bar). 0: the shots are for show.")]
        public int Damage;
        [Tooltip("Added to the point he aims at (the target's chest): a way to miss.")]
        public Vector3 AimOffset;

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
