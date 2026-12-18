using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// The actor on its <see cref="TrailerOpenTrack"/> opens <see cref="Chest"/>: for the length of
    /// the clip he holds E (the prompt and its bar fill over his head), and at its end the chest
    /// opens and <see cref="Cash"/> rises off him. The game takes 2.5 seconds over it.
    /// </summary>
    public sealed class TrailerOpenClip : PlayableAsset, ITimelineClipAsset
    {
        public ExposedReference<TrailerChest> Chest;
        public int Cash = 120;
        [Tooltip("The die shows his lucky number: the prompt says JACKPOT and the figure is bigger.")]
        public bool Jackpot;

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
