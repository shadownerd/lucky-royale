using System.Collections.Generic;
using Game.Shared;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// What a <see cref="TrailerActor"/> holds, clip by clip. Where there is no clip the hands are
    /// empty; the start of a clip is the moment the weapon pops into them (the die's swap).
    /// Only shows in Play mode: the hold is posed by the game's own code, which does not run in edit mode.
    /// </summary>
    [TrackColor(0.85f, 0.55f, 0.2f)]
    [TrackClipType(typeof(TrailerWeaponClip))]
    [TrackBindingType(typeof(TrailerActor))]
    public sealed class TrailerWeaponTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var playable = ScriptPlayable<TrailerWeaponMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.Director = go.GetComponent<PlayableDirector>();
            foreach (var clip in GetClips())
                if (clip.asset is TrailerWeaponClip held)
                    mixer.Spans.Add((clip.start, clip.end, held.Weapon));
            return playable;
        }
    }

    public sealed class TrailerWeaponMixer : PlayableBehaviour
    {
        public PlayableDirector Director;
        public readonly List<(double Start, double End, WeaponDefinition Weapon)> Spans = new();

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var actor = playerData as TrailerActor;
            if (actor == null || Director == null || !Application.isPlaying) return;
            var time = Director.time;
            foreach (var (start, end, weapon) in Spans)
            {
                if (time < start || time >= end) continue;
                actor.Hold(weapon, (float)(time - start));
                return;
            }
            actor.Hold(null, 0f);
        }
    }
}
