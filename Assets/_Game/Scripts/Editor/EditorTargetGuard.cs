using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// Warns when the editor is parked on the Linux Server profile: that subtarget defines
    /// UNITY_SERVER in the editor, Game.Client is compiled out, and Play mode shows no connect
    /// panel. Day-to-day development runs on the WebGL Client profile (TECHNICAL_DESIGN.md §8).
    /// </summary>
    [InitializeOnLoad]
    public static class EditorTargetGuard
    {
        static EditorTargetGuard()
        {
            EditorApplication.delayCall += Check;
        }

        private static void Check()
        {
            if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneLinux64
                && EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server)
            {
                Debug.LogWarning("[Game] The active build profile is 'Linux Server'. UNITY_SERVER is defined in the editor and Game.Client is compiled out, so Play mode has no connect panel. Switch to 'WebGL Client' via Lucky Number → Build → Use WebGL Client Profile.");
            }
        }

        [MenuItem("Lucky Number/Build/Use WebGL Client Profile")]
        public static void UseWebGLProfile()
        {
            var profile = UnityEditor.Build.Profile.BuildProfile.GetBuildProfileAtPath($"{Builder.ProfileFolder}/{Builder.WebGLProfileName}.asset");
            if (profile == null)
            {
                Debug.LogError("[Game] WebGL Client profile missing; run Lucky Number → Build → Ensure Build Profiles.");
                return;
            }
            UnityEditor.Build.Profile.BuildProfile.SetActiveBuildProfile(profile);
        }
    }
}
