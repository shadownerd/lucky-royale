using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>A <see cref="TrailerActor"/> opening chests (<see cref="TrailerOpenClip"/>). Play mode only.</summary>
    [TrackColor(0.96f, 0.78f, 0.24f)]
    [TrackClipType(typeof(TrailerOpenClip))]
    [TrackBindingType(typeof(TrailerActor))]
    public sealed class TrailerOpenTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var playable = ScriptPlayable<TrailerOpenMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.Director = go.GetComponent<PlayableDirector>();
            var resolver = graph.GetResolver();
            foreach (var clip in GetClips())
            {
                if (clip.asset is not TrailerOpenClip open) continue;
                mixer.Opens.Add(new TrailerOpenMixer.Open
                {
                    Start = clip.start,
                    End = clip.end,
                    Chest = open.Chest.Resolve(resolver),
                    Cash = open.Cash,
                    Jackpot = open.Jackpot,
                });
            }
            return playable;
        }
    }

    public sealed class TrailerOpenMixer : PlayableBehaviour
    {
        public sealed class Open
        {
            public double Start, End;
            public TrailerChest Chest;
            public int Cash;
            public bool Jackpot;
            public bool Paid;
        }

        public PlayableDirector Director;
        public readonly List<Open> Opens = new();

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var actor = playerData as TrailerActor;
            if (actor == null || Director == null || !Application.isPlaying) return;
            var time = Director.time;
            var progress = -1f;
            foreach (var open in Opens)
            {
                if (open.Chest == null) continue;
                // Killed over the chest: it stays shut.
                var working = time >= open.Start && time < open.End && !actor.Dead;
                if (working) progress = (float)((time - open.Start) / (open.End - open.Start));
                var opened = time >= open.End && (open.Paid || !actor.Dead);
                open.Chest.Pose(working, opened ? (float)(time - open.End) : -1f);
                if (opened && !open.Paid)
                {
                    open.Paid = true;
                    actor.CashPopup(open.Cash, open.Jackpot);
                }
                if (working && open.Jackpot) actor.ShowOpening(progress, true);
                else if (working) actor.ShowOpening(progress, false);
            }
            if (progress < 0f) actor.ShowOpening(-1f, false);
        }
    }
}
