using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// While this clip lasts the HUD is up and belongs to <see cref="Player"/>. The clock, the zone
    /// and the roll are given as they stand at the start of the clip and run on from there; when
    /// <see cref="RollIn"/> runs out inside the clip, the die tumbles from <see cref="Roll"/> to
    /// <see cref="NextRoll"/>.
    /// </summary>
    public sealed class TrailerHudClip : PlayableAsset, ITimelineClipAsset
    {
        public ExposedReference<TrailerActor> Player;
        public int Alive = 8;
        public int Participants = 12;
        [Tooltip("Seconds of the match left at the start of the clip.")]
        public float ClockSeconds = 150f;
        [Tooltip("Seconds until the zone has closed, at the start of the clip.")]
        public float ZoneSeconds = 30f;
        [Tooltip("Seconds until the next roll, at the start of the clip.")]
        public float RollIn = 12f;
        public float RollWindow = 25f;
        [Range(1, 6)] public int Roll = 4;
        [Range(1, 6)] public int NextRoll = 2;

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
