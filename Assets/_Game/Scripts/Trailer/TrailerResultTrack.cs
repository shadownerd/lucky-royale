using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>When the match result card is up (<see cref="TrailerResultClip"/>). Play mode only.</summary>
    [TrackColor(1f, 0.8f, 0.2f)]
    [TrackClipType(typeof(TrailerResultClip))]
    [TrackBindingType(typeof(TrailerResultCard))]
    public sealed class TrailerResultTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var playable = ScriptPlayable<TrailerResultMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.Director = go.GetComponent<PlayableDirector>();
            foreach (var clip in GetClips())
                if (clip.asset is TrailerResultClip result)
                    mixer.Spans.Add((clip.start, clip.end, result));
            return playable;
        }
    }

    public sealed class TrailerResultMixer : PlayableBehaviour
    {
        public PlayableDirector Director;
        public readonly List<(double Start, double End, TrailerResultClip Result)> Spans = new();

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var card = playerData as TrailerResultCard;
            if (card == null || Director == null || !Application.isPlaying) return;
            var time = Director.time;
            foreach (var (start, end, result) in Spans)
            {
                if (time < start || time >= end) continue;
                card.Show(result.Placement, result.Participants, result.Cash, result.Kills, result.SurvivedSeconds, (float)(time - start));
                return;
            }
            card.Hide();
        }
    }
}
