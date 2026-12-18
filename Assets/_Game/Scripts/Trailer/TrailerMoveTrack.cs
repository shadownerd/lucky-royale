using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// Moves a Transform (an actor, a camera, a rocket) through <see cref="TrailerMoveClip"/>s.
    /// Before the first clip the object waits at that clip's From; after a clip it stays at that
    /// clip's To until the next one begins. Where the object is depends only on the timeline's
    /// time, so scrubbing and every take give the same picture.
    /// </summary>
    [TrackColor(0.36f, 0.72f, 0.45f)]
    [TrackClipType(typeof(TrailerMoveClip))]
    [TrackBindingType(typeof(Transform))]
    public sealed class TrailerMoveTrack : TrackAsset
    {
        public override Playable CreateTrackMixer(PlayableGraph graph, GameObject go, int inputCount)
        {
            var playable = ScriptPlayable<TrailerMoveMixer>.Create(graph, inputCount);
            var mixer = playable.GetBehaviour();
            mixer.Director = go.GetComponent<PlayableDirector>();
            var resolver = graph.GetResolver();
            foreach (var clip in GetClips())
            {
                if (clip.asset is not TrailerMoveClip move) continue;
                mixer.Moves.Add(new TrailerMoveMixer.Move
                {
                    Start = clip.start,
                    End = clip.end,
                    From = move.From.Resolve(resolver),
                    To = move.To.Resolve(resolver),
                    LookAt = move.LookAt.Resolve(resolver),
                    Ease = move.Ease,
                    FovFrom = move.FovFrom,
                    FovTo = move.FovTo,
                });
            }
            mixer.Moves.Sort((a, b) => a.Start.CompareTo(b.Start));
            return playable;
        }

        public override void GatherProperties(PlayableDirector director, IPropertyCollector driver)
        {
            var bound = director.GetGenericBinding(this) as Transform;
            if (bound == null) return;
            driver.AddFromName<Transform>(bound.gameObject, "m_LocalPosition");
            driver.AddFromName<Transform>(bound.gameObject, "m_LocalRotation");
            if (bound.TryGetComponent<CinemachineCamera>(out _))
                driver.AddFromName<CinemachineCamera>(bound.gameObject, "Lens.FieldOfView");
        }
    }

    public sealed class TrailerMoveMixer : PlayableBehaviour
    {
        public struct Move
        {
            public double Start, End;
            public Transform From, To, LookAt;
            public AnimationCurve Ease;
            public float FovFrom, FovTo;
        }

        public PlayableDirector Director;
        public readonly List<Move> Moves = new();
        private TrailerActor _actor;
        private bool _looked;

        public override void ProcessFrame(Playable playable, FrameData info, object playerData)
        {
            var bound = playerData as Transform;
            if (bound == null || Director == null || Moves.Count == 0) return;
            // A dead actor lies where he fell; his body is no longer the timeline's to move.
            if (!_looked)
            {
                _looked = true;
                bound.TryGetComponent(out _actor);
            }
            if (_actor != null && _actor.Dead) return;
            var time = Director.time;

            // The clip that is running, else the last one that has ended, else the first to come.
            var index = 0;
            for (var i = 0; i < Moves.Count; i++)
                if (Moves[i].Start <= time) index = i;
            var move = Moves[index];
            if (move.From == null || move.To == null) return;

            var length = move.End - move.Start;
            var linear = length <= 0.0 ? 1f : Mathf.Clamp01((float)((time - move.Start) / length));
            var t = move.Ease != null && move.Ease.length > 0 ? move.Ease.Evaluate(linear) : linear;

            var position = Vector3.LerpUnclamped(move.From.position, move.To.position, t);
            var rotation = Quaternion.SlerpUnclamped(move.From.rotation, move.To.rotation, t);
            if (move.LookAt != null && (move.LookAt.position - position).sqrMagnitude > 0.0001f)
            {
                // Wholly the markers' rotation at both ends, wholly on the subject half way.
                var facing = Quaternion.LookRotation(move.LookAt.position - position);
                rotation = Quaternion.Slerp(rotation, facing, Mathf.Sin(Mathf.Clamp01(t) * Mathf.PI));
            }
            bound.SetPositionAndRotation(position, rotation);

            if (move.FovFrom > 0f && move.FovTo > 0f && bound.TryGetComponent<CinemachineCamera>(out var camera))
                camera.Lens.FieldOfView = Mathf.LerpUnclamped(move.FovFrom, move.FovTo, t);
        }
    }
}
