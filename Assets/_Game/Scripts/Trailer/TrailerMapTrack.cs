using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>When the map is open (<see cref="TrailerMapClip"/>). Play mode only.</summary>
    [TrackColor(0.3f, 0.75f, 0.7f)]
    [TrackClipType(typeof(TrailerMapClip))]
    [TrackBindingType(typeof(TrailerHud))]
    public sealed class TrailerMapTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var playable = ScriptPlayable<TrailerMapMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.Director = go.GetComponent<PlayableDirector>();
            foreach (var clip in GetClips())
                if (clip.asset is TrailerMapClip map)
                    mixer.Spans.Add((clip.start, clip.end, map));
            return playable;
        }
    }

    public sealed class TrailerMapMixer : PlayableBehaviour
    {
        public PlayableDirector Director;
        public readonly List<(double Start, double End, TrailerMapClip Map)> Spans = new();

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var hud = playerData as TrailerHud;
            if (hud == null || Director == null || !Application.isPlaying) return;
            var time = Director.time;
            foreach (var (start, end, map) in Spans)
            {
                if (time < start || time >= end) continue;
                hud.OpenMap(map.Centre, map.Radius, map.TargetRadius, map.Pads);
                return;
            }
            hud.CloseMap();
        }
    }
}
