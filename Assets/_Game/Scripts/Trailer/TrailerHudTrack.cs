using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>When the HUD is on screen and what it says (<see cref="TrailerHudClip"/>). No clip, no HUD. Play mode only.</summary>
    [TrackColor(0.3f, 0.6f, 0.9f)]
    [TrackClipType(typeof(TrailerHudClip))]
    [TrackBindingType(typeof(TrailerHud))]
    public sealed class TrailerHudTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var playable = ScriptPlayable<TrailerHudMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.Director = go.GetComponent<PlayableDirector>();
            var resolver = graph.GetResolver();
            foreach (var clip in GetClips())
            {
                if (clip.asset is not TrailerHudClip hud) continue;
                mixer.Spans.Add((clip.start, clip.end, new TrailerHud.State
                {
                    Player = hud.Player.Resolve(resolver),
                    Alive = hud.Alive,
                    Participants = hud.Participants,
                    ClockSeconds = hud.ClockSeconds,
                    ZoneSeconds = hud.ZoneSeconds,
                    RollIn = hud.RollIn,
                    RollWindow = hud.RollWindow,
                    Roll = hud.Roll,
                    NextRoll = hud.NextRoll,
                }));
            }
            return playable;
        }
    }

    public sealed class TrailerHudMixer : PlayableBehaviour
    {
        public PlayableDirector Director;
        public readonly List<(double Start, double End, TrailerHud.State State)> Spans = new();
        private int _current = -1;

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var hud = playerData as TrailerHud;
            if (hud == null || Director == null || !Application.isPlaying) return;
            var time = Director.time;
            for (var i = 0; i < Spans.Count; i++)
            {
                var (start, end, state) = Spans[i];
                if (time < start || time >= end) continue;
                hud.Show(state, (float)(time - start), i != _current);
                _current = i;
                return;
            }
            _current = -1;
            hud.Hide();
        }
    }
}
