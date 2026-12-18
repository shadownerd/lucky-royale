using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// When a <see cref="TrailerActor"/> shoots, at whom, and how much it hurts
    /// (<see cref="TrailerFireClip"/>). Play mode only, and only forwards: a shot is a thing that
    /// happens, so scrubbing back does not take it back.
    /// </summary>
    [TrackColor(0.85f, 0.25f, 0.2f)]
    [TrackClipType(typeof(TrailerFireClip))]
    [TrackBindingType(typeof(TrailerActor))]
    public sealed class TrailerFireTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var playable = ScriptPlayable<TrailerFireMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.Director = go.GetComponent<PlayableDirector>();
            var resolver = graph.GetResolver();
            foreach (var clip in GetClips())
            {
                if (clip.asset is not TrailerFireClip fire) continue;
                mixer.Bursts.Add(new TrailerFireMixer.Burst
                {
                    Start = clip.start,
                    End = clip.end,
                    Target = fire.Target.Resolve(resolver),
                    Interval = fire.Interval,
                    Damage = fire.Damage,
                    AimOffset = fire.AimOffset,
                });
            }
            return playable;
        }
    }

    public sealed class TrailerFireMixer : PlayableBehaviour
    {
        public sealed class Burst
        {
            public double Start, End;
            public Transform Target;
            public float Interval;
            public int Damage;
            public Vector3 AimOffset;
            public int Fired;
            public TrailerActor Victim;
            public bool Looked;
        }

        public PlayableDirector Director;
        public readonly List<Burst> Bursts = new();

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var actor = playerData as TrailerActor;
            if (actor == null || Director == null || !Application.isPlaying) return;
            var time = Director.time;
            Transform facing = null;
            foreach (var burst in Bursts)
            {
                if (time < burst.Start) { burst.Fired = 0; continue; }
                if (burst.Target == null || actor.Dead || actor.Weapon == null) continue;
                if (!burst.Looked)
                {
                    burst.Looked = true;
                    burst.Target.TryGetComponent(out burst.Victim);
                }
                if (time < burst.End) facing = burst.Target;

                var interval = burst.Interval > 0f ? burst.Interval : Mathf.Max(0.05f, actor.Weapon.FireInterval);
                var until = System.Math.Min(time, burst.End - 1e-4);
                var due = (int)System.Math.Floor((until - burst.Start) / interval) + 1;
                // At most two a frame: a hitch must not become a volley.
                for (var n = 0; burst.Fired < due && n < 2; n++)
                {
                    burst.Fired++;
                    if (burst.Victim != null && burst.Victim.Dead) continue;
                    var point = burst.Target.position + Vector3.up * 1.2f + burst.AimOffset;
                    TrailerShots.Fire(actor, point, burst.Victim, burst.Damage);
                }
            }
            actor.AimTarget = facing;
        }
    }
}
