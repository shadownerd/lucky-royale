using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;

namespace Game.Trailer
{
    /// <summary>
    /// While this clip lasts the map is open over the HUD (as holding Tab opens it in a match),
    /// showing this circle, these pads and the HUD's player. Needs a HUD clip at the same time.
    /// </summary>
    public sealed class TrailerMapClip : PlayableAsset, ITimelineClipAsset
    {
        [Tooltip("World position of the circle's centre.")]
        public Vector3 Centre;
        public float Radius = 27f;
        [Tooltip("The radius the circle is closing to (the inner ring on the map).")]
        public float TargetRadius = 13f;
        [Tooltip("World positions of power-up pads to mark.")]
        public Vector3[] Pads = new Vector3[0];

        public ClipCaps clipCaps => ClipCaps.None;

        public override Playable CreatePlayable(PlayableGraph graph, GameObject owner) => Playable.Create(graph);
    }
}
