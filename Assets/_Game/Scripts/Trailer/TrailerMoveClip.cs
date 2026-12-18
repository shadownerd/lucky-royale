using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// One move on a <see cref="TrailerMoveTrack"/>: over the clip the bound object goes from the
    /// pose of one marker to the pose of another (position and rotation, in world space). To
    /// change a move, move its markers in the scene; to retime it, drag the clip.
    /// </summary>
    public sealed class TrailerMoveClip : PlayableAsset, ITimelineClipAsset
    {
        public ExposedReference<Transform> From;
        public ExposedReference<Transform> To;
        [Tooltip("Progress over the clip: 0 at From, 1 at To.")]
        public AnimationCurve Ease = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [Tooltip("Field of view at the start and the end, for a Cinemachine camera. 0 leaves it alone.")]
        public float FovFrom;
        public float FovTo;
        [Tooltip("Optional. Through the middle of the move the object turns to face this, and at both ends it has its markers' rotation: for a camera that travels far and should keep its subject in frame on the way.")]
        public ExposedReference<Transform> LookAt;

        public ClipCaps clipCaps => ClipCaps.None;

        // The track's mixer does the work from the clips' times; a clip needs no playable of its own.
        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
