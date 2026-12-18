using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Game.Editor
{
    /// <summary>
    /// Single source of truth for builds (TECHNICAL_DESIGN.md §7.1).
    /// Profiles: Assets/Settings/Build Profiles/{WebGL Client, Linux Server}.asset.
    ///
    ///   unity command script eval 'Game.Editor.Builder.EnsureProfiles();'
    ///   unity command script eval 'Game.Editor.Builder.BuildWebGL();'
    ///   unity command script eval 'Game.Editor.Builder.BuildServer();'
    ///   unity build --profile "WebGL Client" --output-path Builds/WebGL      (editor closed)
    /// </summary>
    public static class Builder
    {
        public const string ProfileFolder = "Assets/Settings/Build Profiles";
        public const string WebGLProfileName = "WebGL Client";
        public const string ServerProfileName = "Linux Server";
        /// <summary>
        /// The desktop client: same game, the PC quality level (Settings/PC_RPAsset: the better
        /// shadows, ambient occlusion and post-processing; WebGL runs the Mobile level). Needs
        /// "Windows Build Support (Mono)" installed through the Unity Hub and an editor restart.
        /// </summary>
        public const string WindowsProfileName = "Windows Client";

        public const string WebGLOutput = "Builds/WebGL";
        public const string ServerOutput = "Builds/Server/LuckyNumberServer.x86_64";
        public const string WindowsOutput = "Builds/Windows/LuckyRoyale.exe";

        private static string ProfilePath(string name) => $"{ProfileFolder}/{name}.asset";

        [MenuItem("Lucky Number/Build/Ensure Build Profiles")]
        public static void EnsureProfiles()
        {
            ConfigurePlayerSettings();

            if (!AssetDatabase.IsValidFolder("Assets/Settings")) AssetDatabase.CreateFolder("Assets", "Settings");
            if (!AssetDatabase.IsValidFolder(ProfileFolder)) AssetDatabase.CreateFolder("Assets/Settings", "Build Profiles");

            var web = EnsureProfile(WebGLProfileName, p => p.displayName.Equals("Web", StringComparison.OrdinalIgnoreCase)
                                                        || p.displayName.IndexOf("WebGL", StringComparison.OrdinalIgnoreCase) >= 0);
            var server = EnsureProfile(ServerProfileName, p => p.displayName.IndexOf("Linux", StringComparison.OrdinalIgnoreCase) >= 0
                                                            && p.displayName.IndexOf("Server", StringComparison.OrdinalIgnoreCase) >= 0);

            // Windows, but not the Windows Server platform.
            var windows = EnsureProfile(WindowsProfileName, p => p.displayName.IndexOf("Windows", StringComparison.OrdinalIgnoreCase) >= 0
                                                              && p.displayName.IndexOf("Server", StringComparison.OrdinalIgnoreCase) < 0);

            // Players start in the menu (the shared scene list: Menu, Main). The dedicated server
            // has no use for the menu: its profile overrides the list with Main alone.
            MenuSetup.EnsureBuildScenes();
            if (server != null)
            {
                server.overrideGlobalScenes = true;
                server.scenes = new[] { new EditorBuildSettingsScene(MainSceneSetup.ScenePath, true) };
                EditorUtility.SetDirty(server);
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[Builder] Profiles: WebGL={(web != null ? "ok" : "MISSING")} LinuxServer={(server != null ? "ok" : "MISSING — install Linux Dedicated Server Build Support and restart the editor")} Windows={(windows != null ? "ok" : "missing (only needed for the desktop build: install Windows Build Support (Mono) and restart the editor)")}");
        }

        private static BuildProfile EnsureProfile(string name, Func<InstalledPlatformInfo, bool> match)
        {
            var path = ProfilePath(name);
            var existing = BuildProfile.GetBuildProfileAtPath(path);
            if (existing != null) return existing;

            var platforms = BuildProfile.GetInstalledPlatformModules();
            var platform = platforms.FirstOrDefault(match);
            if (string.IsNullOrEmpty(platform.displayName))
            {
                Debug.LogWarning($"[Builder] No installed platform for '{name}'. Installed: {string.Join(", ", platforms.Select(p => p.displayName))}");
                return null;
            }

            // The callback must be a persistent UnityEvent listener (UnityEngine.Object target), so pass none.
            // Second argument is the profile NAME; Unity saves it under Assets/Settings/Build Profiles.
            var created = BuildProfile.CreateBuildProfile(platform.platformGuid, name, null);
            AssetDatabase.SaveAssets();
            if (created == null) created = BuildProfile.GetBuildProfileAtPath(path);
            Debug.Log($"[Builder] Created profile '{name}' for platform '{platform.displayName}' at {path}");
            return created;
        }

        /// <summary>Global player settings the profiles inherit (TECHNICAL_DESIGN.md §7.2).</summary>
        public static void ConfigurePlayerSettings()
        {
            PlayerSettings.companyName = "Sahan Randula";
            PlayerSettings.productName = "Lucky Royale";
            PlayerSettings.runInBackground = true;

            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = true;
            PlayerSettings.WebGL.threadsSupport = false;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;

            PlayerSettings.SetScriptingBackend(NamedBuildTarget.WebGL, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.High);
            // Windows from a Mac can only be built with Mono (IL2CPP needs a Windows machine).
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Server, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.Server, ManagedStrippingLevel.Low);
        }

        [MenuItem("Lucky Number/Build/WebGL Client")]
        public static void BuildWebGL() => Build(WebGLProfileName, WebGLOutput);

        [MenuItem("Lucky Number/Build/Linux Server")]
        public static void BuildServer() => Build(ServerProfileName, ServerOutput);

        [MenuItem("Lucky Number/Build/Windows Client")]
        public static void BuildWindows() => Build(WindowsProfileName, WindowsOutput);

        /// <summary>
        /// The compiled code next to a Linux player (GameAssembly.so) must have been written by
        /// this build. Returns what is wrong, or null (also for targets that have no such file).
        /// </summary>
        private static string StaleCode(string playerPath, DateTime buildStartedUtc)
        {
            var code = Path.Combine(Path.GetDirectoryName(playerPath) ?? "", "GameAssembly.so");
            if (!File.Exists(code)) return null;
            var written = File.GetLastWriteTimeUtc(code);
            return written < buildStartedUtc.AddSeconds(-5)
                ? $"GameAssembly.so was not rebuilt (it is from {written.ToLocalTime():yyyy-MM-dd HH:mm})"
                : null;
        }

        public static BuildReport Build(string profileName, string outputPath)
        {
            EnsureProfiles();
            var profile = BuildProfile.GetBuildProfileAtPath(ProfilePath(profileName));
            if (profile == null)
                throw new InvalidOperationException($"Build profile '{profileName}' does not exist; see the Builder log above.");

            var fullOutput = Path.GetFullPath(Path.Combine(Directory.GetParent(Application.dataPath).FullName, outputPath));
            Directory.CreateDirectory(Path.GetDirectoryName(fullOutput));

            var options = new BuildPlayerWithProfileOptions
            {
                buildProfile = profile,
                locationPathName = fullOutput,
                options = BuildOptions.None,
            };

            // Building with a profile makes it the active profile, which also changes the editor's
            // scripting defines (the Server subtarget defines UNITY_SERVER and compiles Game.Client out).
            // Remember what was active and put it back afterwards.
            var previousProfile = BuildProfile.GetActiveBuildProfile();
            var previousTarget = EditorUserBuildSettings.activeBuildTarget;
            var previousSubtarget = EditorUserBuildSettings.standaloneBuildSubtarget;

            Debug.Log($"[Builder] Building '{profileName}' → {fullOutput}");
            var startedAt = DateTime.UtcNow;
            var report = BuildPipeline.BuildPlayer(options);
            var s = report.summary;
            var line = $"[Builder] {profileName}: {s.result} in {s.totalTime.TotalSeconds:F0}s, {s.totalSize / (1024.0 * 1024.0):F1} MB, {s.totalErrors} errors, {s.totalWarnings} warnings → {s.outputPath}";

            // Unity can report "Succeeded" for a build whose code step was interrupted: the data
            // files are new, the compiled code (GameAssembly.so) is the old one, and the player
            // crashes on start because the two no longer match (the VPS, 2026-11-13: "Tundra
            // build interrupted", then SIGABRT in il2cpp_array_new). So errors count as failure,
            // and the compiled code must be from this build.
            var problem = s.result != BuildResult.Succeeded ? "the build did not succeed"
                : s.totalErrors > 0 ? $"the build logged {s.totalErrors} error(s)"
                : StaleCode(fullOutput, startedAt);
            if (problem == null)
            {
                Debug.Log(line);
            }
            else
            {
                Debug.LogError($"{line}\n[Builder] DO NOT DEPLOY this build: {problem}. Build again and let it finish.");
                if (!Application.isBatchMode)
                    EditorUtility.DisplayDialog("Build is not usable", $"{profileName}: {problem}.\n\nDo not deploy it. Build again and let it finish.", "OK");
            }

            RestoreEditorTarget(previousProfile, previousTarget, previousSubtarget);
            return report;
        }

        private static void RestoreEditorTarget(BuildProfile previousProfile, BuildTarget previousTarget, StandaloneBuildSubtarget previousSubtarget)
        {
            if (Application.isBatchMode) return;

            if (previousProfile != null)
            {
                if (BuildProfile.GetActiveBuildProfile() != previousProfile)
                {
                    BuildProfile.SetActiveBuildProfile(previousProfile);
                    Debug.Log($"[Builder] Restored active build profile '{previousProfile.name}'.");
                }
                return;
            }

            if (previousTarget == BuildTarget.StandaloneLinux64 && previousSubtarget == StandaloneBuildSubtarget.Server)
            {
                // Never leave the editor on the Server subtarget: Game.Client would stay compiled out.
                var webgl = BuildProfile.GetBuildProfileAtPath(ProfilePath(WebGLProfileName));
                if (webgl != null) BuildProfile.SetActiveBuildProfile(webgl);
                return;
            }

            EditorUserBuildSettings.standaloneBuildSubtarget = previousSubtarget;
            EditorUserBuildSettings.SwitchActiveBuildTarget(BuildPipeline.GetBuildTargetGroup(previousTarget), previousTarget);
            Debug.Log($"[Builder] Restored active build target {previousTarget}/{previousSubtarget}.");
        }

        /// <summary>CLI entry: -executeMethod Game.Editor.Builder.BuildFromCommandLine -profile "WebGL Client" -buildOutput Builds/WebGL</summary>
        public static void BuildFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            string Arg(string key)
            {
                var i = Array.IndexOf(args, key);
                return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
            }

            var profile = Arg("-profile") ?? WebGLProfileName;
            var output = Arg("-buildOutput") ?? (profile == ServerProfileName ? ServerOutput : profile == WindowsProfileName ? WindowsOutput : WebGLOutput);
            var report = Build(profile, output);
            if (Application.isBatchMode)
                EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
