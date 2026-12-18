using UnityEngine;
using UnityEngine.Playables;

namespace Game.Trailer
{
    /// <summary>
    /// Runs the staged shots of Trailer.unity: press Play on that scene and the timeline plays once
    /// from the start, then Play mode ends (so a take recorded by the timeline's Recorder track is
    /// one press of Play). Untick <see cref="ExitPlayModeAtEnd"/> to stay in Play mode and scrub.
    ///
    /// Editor only (the assembly is in no build).
    /// </summary>
    public sealed class TrailerStage : MonoBehaviour
    {
        public PlayableDirector Director;
        public bool ExitPlayModeAtEnd = true;

        private int _endedAtFrame = -1;

        private void Start()
        {
            if (Director == null) return;
            Director.stopped += OnStopped;
            Director.time = 0;
            Director.Play();
        }

        private void OnDestroy()
        {
            if (Director != null) Director.stopped -= OnStopped;
        }

        private void OnStopped(PlayableDirector director) => _endedAtFrame = Time.frameCount;

        private void Update()
        {
            // A few frames' grace, so a recording has closed its file.
            if (ExitPlayModeAtEnd && _endedAtFrame >= 0 && Time.frameCount > _endedAtFrame + 10)
                UnityEditor.EditorApplication.ExitPlaymode();
        }
    }
}
