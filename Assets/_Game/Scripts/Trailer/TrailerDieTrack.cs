using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// Throws the <see cref="TrailerDie"/>. Before the first <see cref="TrailerDieClip"/> the die is
    /// not there; from the start of a clip it falls, and it then lies where it landed.
    /// </summary>
    [TrackColor(0.9f, 0.85f, 0.7f)]
    [TrackClipType(typeof(TrailerDieClip))]
    [TrackBindingType(typeof(TrailerDie))]
    public sealed class TrailerDieTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var playable = ScriptPlayable<TrailerDieMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.Director = go.GetComponent<PlayableDirector>();
            foreach (var clip in GetClips())
                if (clip.asset is TrailerDieClip thrown)
                    mixer.Throws.Add((clip.start, thrown.Result));
            mixer.Throws.Sort((a, b) => a.Start.CompareTo(b.Start));
            return playable;
        }

        public override void GatherProperties(PlayableDirector director, IPropertyCollector driver)
        {
            var die = director.GetGenericBinding(this) as TrailerDie;
            if (die == null || die.Model == null) return;
            driver.AddFromName<Transform>(die.Model.gameObject, "m_LocalPosition");
            driver.AddFromName<Transform>(die.Model.gameObject, "m_LocalRotation");
            driver.AddFromName(die.Model.gameObject, "m_IsActive");
        }
    }

    public sealed class TrailerDieMixer : PlayableBehaviour
    {
        public PlayableDirector Director;
        public readonly List<(double Start, int Result)> Throws = new();

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var die = playerData as TrailerDie;
            if (die == null || die.Model == null || Director == null) return;
            var time = Director.time;

            var index = -1;
            for (var i = 0; i < Throws.Count; i++)
                if (Throws[i].Start <= time) index = i;

            var shown = index >= 0;
            if (die.Model.gameObject.activeSelf != shown) die.Model.gameObject.SetActive(shown);
            if (shown) die.Pose((float)(time - Throws[index].Start), Throws[index].Result);
        }
    }
}
