using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>While this clip lasts the winner's result card is up, with these numbers on it. It animates in from the start of the clip.</summary>
    public sealed class TrailerResultClip : PlayableAsset, ITimelineClipAsset
    {
        public int Placement = 1;
        public int Participants = 12;
        [Tooltip("Cash collected; the card counts up to it.")]
        public int Cash = 860;
        public int Kills = 5;
        [Tooltip("The SURVIVED clock, in seconds.")]
        public float SurvivedSeconds = 192f;

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
