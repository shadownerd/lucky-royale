using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// One throw of the <see cref="TrailerDie"/>: it starts falling where the clip starts and ends
    /// on <see cref="Result"/>. How long the throw takes is the die's own business (its drop
    /// height and bounces); the clip only has to be at least that long.
    /// </summary>
    public sealed class TrailerDieClip : PlayableAsset, ITimelineClipAsset
    {
        [Range(1, 6)] public int Result = 4;

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
