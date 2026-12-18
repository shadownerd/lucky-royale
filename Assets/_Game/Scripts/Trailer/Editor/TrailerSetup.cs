using System.IO;
using Game.Editor;
using Game.Shared;
using Unity.Cinemachine;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
using UnityEditor.Recorder.Timeline;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.Timeline;

namespace Game.Trailer.Editor
{
    /// <summary>
    /// Builds Trailer.unity, the staged part of the trailer (the opening here, the gameplay that
    /// follows it in TrailerSetup.Gameplay.cs): the meadow of Main.unity as it is
    /// on disk (hand edits included) with the network and match objects taken out, six actors, the
    /// die, five Cinemachine cameras and one Timeline (Assets/_Game/Trailer/Cinematic.playable)
    /// that runs the lot and records it. Press Play on the scene: the timeline plays once, a
    /// movie lands in Recordings/Trailer/, and Play mode ends.
    ///
    /// The scene is in no build. Rebuilding overwrites the scene and the timeline; hand edits to
    /// either (markers moved, clips retimed) must be copied into this file first. The depth of
    /// field profile is written only when missing.
    ///
    ///   unity command script eval 'Game.Trailer.Editor.TrailerSetup.Build();'
    ///
    /// Everything of the stage hangs under "Trailer" and is placed in that object's space:
    /// +Z is the way the cameras look, and the way the match camera looks (world +Z), so the last
    /// shot can rise into the match's own view.
    /// </summary>
    public static partial class TrailerSetup
    {
        public const string ScenePath = "Assets/_Game/Scenes/" + SceneNames.Trailer + ".unity";
        public const string Folder = "Assets/_Game/Trailer";
        public const string TimelinePath = Folder + "/Cinematic.playable";
        public const string DofPath = Folder + "/TrailerDof.asset";
        private const string DiePath = "Assets/_Game/Art/Models/Props/SM_Menu_Die.fbx";
        private const string DieBodyPath = "Assets/_Game/Art/Materials/MenuDie.mat";
        private const string DiePipsPath = "Assets/_Game/Art/Materials/MenuDiePips.mat";
        private const string WeaponFolder = "Assets/_Game/Data/Weapons/";
        private const string FxFolder = "Assets/_Game/Prefabs/FX/";

        /// <summary>
        /// Where on the meadow the stage stands (world space). Chosen from the cover islands of the
        /// map as built on 2026-11-12: the line stands at world z = 11 in the gap north of the beach
        /// camp (-10, 1) and the lifeguard post (9, 3), with the bus stop (-8, 18) behind its left
        /// end, and every run below keeps clear of the islands around it. Move the stage, or
        /// rebuild the map, and the runs have to be checked again.
        /// </summary>
        public static readonly Vector3 StageOrigin = new(-0.5f, 0f, 6f);
        /// <summary>Frames a second of the timeline and the recording.</summary>
        public const double FrameRate = 60.0;

        // ---- The cut: seconds on the timeline --------------------------------------------------
        private const double LineupStart = 0.0;
        private const double DieStart = 3.5;       // cut to the die
        private const double DieThrown = 3.6;      // it starts to fall
        private const double JackpotStart = 6.4;   // cut to the player whose number came up
        private const double Swap = 6.9;           // every weapon appears
        private const double MissStart = 9.8;      // cut to the player with the frying pan
        private const double RunnerTurns = 11.3;   // he starts to turn and to run at once
        private const double RunnerRuns = 11.8;    // facing the way he goes, at full speed
        private const double HandoffStart = 12.8;  // cut to behind the rocket launcher
        private const double RocketFired = 14.0;
        private const double CraneStart = 14.9;
        private const double CraneEnd = 19.0;
        private const double Act1End = 20.0;       // cut from the staged opening to the staged gameplay
        private const double Length = 52.0;

        private const float RocketSpeed = 28f;     // the RPG's, metres a second
        /// <summary>
        /// The game's run speed, metres a second (PlayerAvatar.moveSpeed). Nobody in the trailer
        /// moves faster than this times the MoveSpeedFactor of the weapon he holds (SpeedWith):
        /// 3.78 with fists or a Miss weapon, down to 2.72 with the machine gun.
        /// </summary>
        public const float GameSpeed = 3.78125f;
        /// <summary>Seconds a runner takes to turn and get up to speed.</summary>
        private const double KickSeconds = RunnerRuns - RunnerTurns;

        /// <summary>How fast a player holding this weapon runs in the game.</summary>
        private static float SpeedWith(string weaponAsset)
        {
            var weapon = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(WeaponFolder + weaponAsset + ".asset");
            return GameSpeed * (weapon != null ? Mathf.Clamp(weapon.MoveSpeedFactor, 0.5f, 1f) : 1f);
        }

        // ---- The cast ----------------------------------------------------------------------------
        // Lucky number, name, outfit (index in OutfitCatalog), weapon after the roll of a 4, and
        // where in the line they stand (metres along X; the line is at Z = LineZ, facing -Z).
        private static readonly (int Number, string Name, int Outfit, string Weapon, float X)[] Cast =
        {
            (2, "Biscuit", 5, "Weapon_Rock", -5f),      // Biker
            (6, "Noodle", 12, "Weapon_Bat", -3f),       // Jester
            (4, "Mango", 13, "Weapon_TestRocket", -1f), // Samurai: the jackpot (the RPG)
            (1, "Pickle", 15, "Weapon_Pan", 1f),        // Mummy: the miss
            (5, "Comet", 14, "Weapon_Shotgun", 3f),     // Astronaut: one away
            (3, "Dusty", 4, "Weapon_Pistol", 5f),       // Captain: one away
        };
        private const int Hero = 2, Runner = 3;
        private const float LineZ = 5f;
        private const int Rolled = 4;

        [MenuItem("Lucky Number/Trailer/Build Trailer Scene (overwrites)")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[Trailer] Leave Play mode first.");
                return;
            }
            if (SceneManager.GetActiveScene().isDirty)
            {
                Debug.LogError("[Trailer] The open scene has unsaved changes; save or discard them first.");
                return;
            }

            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/_Game", "Trailer");

            // The meadow exactly as Main.unity has it. The file is copied over (the .meta stays, so
            // the scene keeps its GUID), then everything of the network and the match is removed.
            File.Copy(MainSceneSetup.ScenePath, ScenePath, true);
            AssetDatabase.ImportAsset(ScenePath, ImportAssetOptions.ForceUpdate);
            var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.GetComponentInChildren<NetworkObject>(true) != null ||
                    root.GetComponentInChildren<NetworkManager>(true) != null)
                    Object.DestroyImmediate(root);
            }

            var camera = Camera.main;
            if (camera == null)
            {
                Debug.LogError("[Trailer] Main.unity has no main camera.");
                return;
            }
            var matchFov = camera.fieldOfView;
            camera.allowHDR = true;
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            data.antialiasingQuality = AntialiasingQuality.High;
            var brain = camera.gameObject.AddComponent<CinemachineBrain>();
            brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);

            var stage = new GameObject("Trailer").transform;
            stage.position = StageOrigin;

            var timeline = NewTimeline();
            var directorGo = new GameObject("Director");
            directorGo.transform.SetParent(stage, false);
            var director = directorGo.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.extrapolationMode = DirectorWrapMode.None;
            directorGo.AddComponent<TrailerStage>().Director = director;

            var marks = Child(stage, "Marks");
            var dof = EnsureDof();

            // ---- Actors -------------------------------------------------------------------------
            var actorsRoot = Child(stage, "Actors");
            var catalog = AssetDatabase.LoadAssetAtPath<OutfitCatalog>(OutfitSetup.CatalogPath);
            var actors = new TrailerActor[Cast.Length];
            var actorGroup = timeline.CreateTrack<GroupTrack>(null, "Actors");
            for (var i = 0; i < Cast.Length; i++)
            {
                var (number, name, outfit, weaponName, x) = Cast[i];
                var go = new GameObject($"Actor_{number}_{name}");
                go.transform.SetParent(actorsRoot, false);
                go.transform.localPosition = new Vector3(x, 0f, LineZ);
                go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                var character = CharacterSetup.AddCharacter(go.transform);
                if (catalog != null) catalog.Apply(character.transform, outfit);
                var actor = go.AddComponent<TrailerActor>();
                actor.LuckyNumber = number;
                actor.DisplayName = name;
                actors[i] = actor;

                var weapon = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(WeaponFolder + weaponName + ".asset");
                if (weapon == null) Debug.LogError($"[Trailer] Weapon missing: {weaponName}");
                var track = timeline.CreateTrack<TrailerWeaponTrack>(actorGroup, $"{name} ({number}): weapon");
                director.SetGenericBinding(track, actor);
                var clip = track.CreateClip<TrailerWeaponClip>();
                clip.start = Swap;
                clip.duration = Act1End - Swap;
                clip.displayName = weapon != null ? weapon.DisplayName : weaponName;
                ((TrailerWeaponClip)clip.asset).Weapon = weapon;
            }
            var hero = actors[Hero].transform;
            var runner = actors[Runner].transform;
            var heroAt = hero.localPosition;
            var runnerAt = runner.localPosition;

            // The runner (frying pan) bolts: he is already moving off as he turns (KickSeconds, from a
            // standstill up to the game's run speed), then runs flat out, north-east past the road
            // works (world 2, 32). He does not get there: the rocket catches him.
            var runnerSpeed = SpeedWith(Cast[Runner].Weapon);
            var runnerEnd = new Vector3(11.5f, 0f, 27f);
            var runnerWay = (runnerEnd - runnerAt).normalized;
            var runnerKick = runnerAt + runnerWay * (runnerSpeed * (float)KickSeconds * 0.5f);
            var runnerSeconds = (runnerEnd - runnerKick).magnitude / runnerSpeed;
            var runnerFacing = Quaternion.LookRotation(runnerWay);
            var runnerLine = Mark(marks, "Runner_Line", runnerAt, Quaternion.Euler(0f, 180f, 0f));
            var runnerOff = Mark(marks, "Runner_Off", runnerKick, runnerFacing);
            var runnerGone = Mark(marks, "Runner_Gone", runnerEnd, runnerFacing);
            var runnerTrack = MoveTrack(timeline, director, actorGroup, "Pickle (1): move", runner);
            Move(director, runnerTrack, RunnerTurns, RunnerRuns, runnerLine, runnerOff, Accelerate);
            Move(director, runnerTrack, RunnerRuns, RunnerRuns + runnerSeconds, runnerOff, runnerGone, Linear);

            Vector3 RunnerPositionAt(double time) =>
                Vector3.Lerp(runnerKick, runnerEnd, Mathf.Clamp01((float)((time - RunnerRuns) / runnerSeconds)));
            var aim = RunnerPositionAt(RocketFired);

            // The hero (RPG) does not stand and shoot: he turns after the runner while stepping out to
            // his left, strafes across to line up the shot, fires, and strafes back off the spot,
            // facing his target all the way (so the legs strafe, as they do in a match). At the pace
            // of a man carrying an RPG: 2.95 m/s.
            var heroOut = heroAt + new Vector3(2f, 0f, 0.5f);
            var heroFire = heroAt + new Vector3(-0.9f, 0f, 1.3f);
            var heroAfter = heroAt + new Vector3(0.8f, 0f, 0.2f);
            Quaternion Aimed(Vector3 from) => Quaternion.LookRotation(aim - from);

            var heroLine = Mark(marks, "Hero_Line", heroAt, Quaternion.Euler(0f, 180f, 0f));
            var heroOutMark = Mark(marks, "Hero_StepOut", heroOut, Aimed(heroOut));
            var heroFireMark = Mark(marks, "Hero_Fire", heroFire, Aimed(heroFire));
            var heroAfterMark = Mark(marks, "Hero_After", heroAfter, Aimed(heroAfter));
            var heroTrack = MoveTrack(timeline, director, actorGroup, "Mango (4): move", hero);
            Move(director, heroTrack, RunnerRuns + 0.3, HandoffStart + 0.1, heroLine, heroOutMark, Linear);
            Move(director, heroTrack, HandoffStart + 0.1, RocketFired, heroOutMark, heroFireMark, Linear);
            Move(director, heroTrack, RocketFired + 0.35, RocketFired + 1.6, heroFireMark, heroAfterMark, Linear);

            // The rocket is a real shot (TrailerShots): aimed where the runner will be when it gets
            // there, it blows him up (Sahan, 2026-11-15) and the blast throws the body.
            var rocketSeconds = (aim - heroFire).magnitude / RocketSpeed;
            var lead = RunnerPositionAt(RocketFired + rocketSeconds) - aim;
            var heroFires = timeline.CreateTrack<TrailerFireTrack>(actorGroup, "Mango (4): fire");
            director.SetGenericBinding(heroFires, actors[Hero]);
            var rocketShot = heroFires.CreateClip<TrailerFireClip>();
            rocketShot.start = RocketFired;
            rocketShot.duration = 0.1;
            rocketShot.displayName = "RPG at the runner";
            var rocketFire = (TrailerFireClip)rocketShot.asset;
            rocketFire.Target = Expose(director, runner);
            rocketFire.Interval = 5f;
            rocketFire.Damage = 100;
            rocketFire.AimOffset = new Vector3(lead.x, -0.9f, lead.z);

            // The other four scatter with him.
            // Two go west between the beach camp and the bus stop (nobody goes south: the last camera
            // stands there); one north-east toward the surf trip; one east along the lifeguard post.
            // All four go at the moment the runner does (Sahan, 2026-11-15: not after a pause).
            Scatter(timeline, director, actorGroup, marks, actors[0], new Vector3(-17.5f, 0f, 3f), RunnerTurns, SpeedWith(Cast[0].Weapon));
            Scatter(timeline, director, actorGroup, marks, actors[1], new Vector3(-16f, 0f, 6.8f), RunnerTurns, SpeedWith(Cast[1].Weapon));
            Scatter(timeline, director, actorGroup, marks, actors[4], new Vector3(16.5f, 0f, 18f), RunnerTurns, SpeedWith(Cast[4].Weapon));
            Scatter(timeline, director, actorGroup, marks, actors[5], new Vector3(16f, 0f, 6f), RunnerTurns, SpeedWith(Cast[5].Weapon));

            // ---- The die ------------------------------------------------------------------------
            var dieGo = new GameObject("Die");
            dieGo.transform.SetParent(stage, false);
            var die = dieGo.AddComponent<TrailerDie>();
            var dieSource = AssetDatabase.LoadAssetAtPath<GameObject>(DiePath);
            if (dieSource != null)
            {
                const float scale = 0.9f;
                var model = (GameObject)PrefabUtility.InstantiatePrefab(dieSource);
                model.name = "Model";
                model.transform.SetParent(dieGo.transform, false);
                model.transform.localScale = Vector3.one * scale;
                var body = AssetDatabase.LoadAssetAtPath<Material>(DieBodyPath);
                var pips = AssetDatabase.LoadAssetAtPath<Material>(DiePipsPath);
                var renderer = model.GetComponentInChildren<Renderer>();
                if (renderer != null && body != null && pips != null) renderer.sharedMaterials = new[] { body, pips };
                die.Model = model.transform;
                die.HalfEdge = 0.52f * scale;
                die.Pose(100f, Rolled);
            }
            var dieTrack = timeline.CreateTrack<TrailerDieTrack>(null, "Die");
            director.SetGenericBinding(dieTrack, die);
            var thrown = dieTrack.CreateClip<TrailerDieClip>();
            thrown.start = DieThrown;
            thrown.duration = Act1End - DieThrown;
            thrown.displayName = $"Lands on {Rolled}";
            ((TrailerDieClip)thrown.asset).Result = Rolled;
            var dieFocus = Mark(marks, "Focus_Die", new Vector3(0f, 0.5f, 0f), Quaternion.identity);

            // ---- Cameras ------------------------------------------------------------------------
            var camerasRoot = Child(stage, "Cameras");
            var cameraGroup = timeline.CreateTrack<GroupTrack>(null, "Cameras");
            var shots = timeline.CreateTrack<CinemachineTrack>(cameraGroup, "Shots");
            director.SetGenericBinding(shots, brain);

            // 1. The line: a slow track along the six players and the numbers over their heads.
            var lineup = Vcam(camerasRoot, "Cam_1_Lineup", 42f, dof, null, 3.6f);
            Shot(director, shots, lineup, LineupStart, DieStart);
            var lineupTrack = MoveTrack(timeline, director, cameraGroup, "Cam_1_Lineup", lineup.transform);
            Move(director, lineupTrack, LineupStart, DieStart,
                MarkLooking(marks, "Cam_1_From", new Vector3(-5.4f, 1.8f, 1.4f), new Vector3(-4.2f, 1.75f, LineZ)),
                MarkLooking(marks, "Cam_1_To", new Vector3(3.6f, 1.8f, 1.4f), new Vector3(4.8f, 1.75f, LineZ)),
                Linear);

            // 2. The die: it drops in front of the line (out of focus behind it) and shows its number.
            var dieCam = Vcam(camerasRoot, "Cam_2_Die", 36f, dof, dieFocus, 0f);
            Shot(director, shots, dieCam, DieStart, JackpotStart);
            var dieCamTrack = MoveTrack(timeline, director, cameraGroup, "Cam_2_Die", dieCam.transform);
            Move(director, dieCamTrack, DieStart, JackpotStart,
                MarkLooking(marks, "Cam_2_From", new Vector3(2.5f, 2.7f, -3.6f), new Vector3(0f, 0.9f, 0f)),
                MarkLooking(marks, "Cam_2_To", new Vector3(1.6f, 2.3f, -2.5f), new Vector3(0f, 0.5f, 0f)),
                EaseOut, 36f, 32f);

            // 3. The jackpot: the player whose number came up, as the RPG appears in his hands.
            var heroHead = Mark(marks, "Focus_Hero", heroAt + new Vector3(0f, 1.6f, 0f), Quaternion.identity);
            var jackpot = Vcam(camerasRoot, "Cam_3_Jackpot", 34f, dof, heroHead, 0f);
            Shot(director, shots, jackpot, JackpotStart, MissStart);
            var jackpotTrack = MoveTrack(timeline, director, cameraGroup, "Cam_3_Jackpot", jackpot.transform);
            Move(director, jackpotTrack, JackpotStart, MissStart,
                MarkLooking(marks, "Cam_3_From", heroAt + new Vector3(-1.9f, 1.75f, -3.6f), heroAt + new Vector3(0f, 1.85f, 0f)),
                MarkLooking(marks, "Cam_3_To", heroAt + new Vector3(-1.3f, 1.7f, -2.9f), heroAt + new Vector3(0f, 1.85f, 0f)),
                EaseOut);

            // 4. The miss: the player next to him looks at his frying pan, turns and runs.
            var runnerHead = Mark(marks, "Focus_Runner", runnerAt + new Vector3(0f, 1.6f, 0f), Quaternion.identity);
            var miss = Vcam(camerasRoot, "Cam_4_Miss", 36f, dof, runnerHead, 0f);
            Shot(director, shots, miss, MissStart, HandoffStart);
            var missTrack = MoveTrack(timeline, director, cameraGroup, "Cam_4_Miss", miss.transform);
            Move(director, missTrack, MissStart, HandoffStart,
                MarkLooking(marks, "Cam_4_From", runnerAt + new Vector3(2.1f, 1.7f, -3.3f), runnerAt + new Vector3(-0.25f, 1.85f, 0f)),
                MarkLooking(marks, "Cam_4_To", runnerAt + new Vector3(1.7f, 1.7f, -3.0f), runnerAt + new Vector3(-0.25f, 1.85f, 0f)),
                EaseOut);

            // 5. The handoff: from behind the RPG (far enough back to hold his strafe: he crosses from
            // the right of the frame to left of centre, where he fires), then up and back into the match's own
            // camera (pitch 58, 22 m out, looking along world +Z), where the gameplay footage takes over.
            var handoff = Vcam(camerasRoot, "Cam_5_Handoff", 44f, null, null, 0f);
            Shot(director, shots, handoff, HandoffStart, Act1End);
            var handoffTrack = MoveTrack(timeline, director, cameraGroup, "Cam_5_Handoff", handoff.transform);
            var behind = MarkLooking(marks, "Cam_5_Behind", heroAt + new Vector3(-2.6f, 2.1f, -4.2f), aim + Vector3.up * 1.2f);
            var behindLate = MarkLooking(marks, "Cam_5_BehindLate", heroAt + new Vector3(-2.4f, 2.3f, -4.6f), aim + Vector3.up * 1.2f);
            var matchRotation = Quaternion.Euler(58f, 0f, 0f);
            var matchFocus = stage.TransformPoint(heroAfter + new Vector3(0f, 0f, 3f));
            var top = Mark(marks, "Cam_5_MatchView", Vector3.zero, Quaternion.identity);
            top.SetPositionAndRotation(matchFocus - matchRotation * Vector3.forward * 22f, matchRotation);
            Move(director, handoffTrack, HandoffStart, CraneStart, behind, behindLate, Linear, 44f, 44f);
            // On the way up the camera keeps the man with the RPG in frame.
            var craneSubject = Mark(marks, "Focus_Crane", heroAfter + new Vector3(0f, 1f, 1.2f), Quaternion.identity);
            Move(director, handoffTrack, CraneStart, CraneEnd, behindLate, top, AnimationCurve.EaseInOut(0f, 0f, 1f, 1f), 44f, matchFov, craneSubject);

            // ---- The opening leaves the stage when the gameplay starts --------------------------
            var openingGroup = timeline.CreateTrack<GroupTrack>(null, "Opening: on stage");
            foreach (var part in new[] { actorsRoot.gameObject, dieGo })
            {
                var staged = timeline.CreateTrack<ActivationTrack>(openingGroup, part.name);
                director.SetGenericBinding(staged, part);
                staged.postPlaybackState = ActivationTrack.PostPlaybackState.Inactive;
                var on = staged.CreateDefaultClip();
                on.start = 0.0;
                on.duration = Act1End;
                on.displayName = "On stage";
            }

            BuildGameplay(timeline, director, stage, catalog, shots, cameraGroup, dof, matchFov);

            // ---- Recording ----------------------------------------------------------------------
            var recorder = timeline.CreateTrack<RecorderTrack>(null, "Recorder (mute to preview without a file)");
            var take = recorder.CreateClip<RecorderClip>();
            take.start = 0.0;
            take.duration = Length;
            take.displayName = "1080p movie";
            var movie = ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name = "Cinematic";
            movie.Enabled = true;
            movie.EncoderSettings = new CoreEncoderSettings
            {
                Codec = CoreEncoderSettings.OutputCodec.MP4,
                EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.High,
            };
            movie.ImageInputSettings = new GameViewInputSettings { OutputWidth = 1920, OutputHeight = 1080 };
            movie.CaptureAudio = false;
            movie.FrameRate = (float)FrameRate;
            movie.FrameRatePlayback = FrameRatePlayback.Constant;
            movie.CapFrameRate = true;
            var project = Path.GetDirectoryName(Application.dataPath);
            movie.OutputFile = Path.Combine(project, "Recordings", "Trailer", "cinematic_" + DefaultWildcard.Date + "_" + DefaultWildcard.Time);
            var recorderClip = (RecorderClip)take.asset;
            recorderClip.settings = movie;
            AssetDatabase.AddObjectToAsset(movie, recorderClip);

            EditorUtility.SetDirty(timeline);
            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Trailer] Built {ScenePath} and {TimelinePath}: {Length:0.#} s at {FrameRate:0} fps. Press Play on the scene to record a take.");
        }

        /// <summary>
        /// Renders the open Trailer scene at the given seconds of the timeline through whichever
        /// camera has the shot then, into <paramref name="folder"/> as still_SS.SS.png: a check of
        /// framing and of who stands where, without Play mode. The bodies stand in their idle pose
        /// and hold nothing (the weapon hold and the nameplates only exist in Play mode), and there
        /// is no depth of field. The scene is reopened from disk afterwards.
        /// </summary>
        public static string RenderStills(string folder, params double[] times)
        {
            var scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath) return "Open " + ScenePath + " first.";
            var director = Object.FindAnyObjectByType<PlayableDirector>();
            var main = Camera.main;
            if (director == null || main == null) return "No director or camera in the scene.";
            var timeline = (TimelineAsset)director.playableAsset;

            foreach (var animator in director.transform.parent.GetComponentsInChildren<Animator>(true))
            {
                animator.enabled = true;
                animator.Rebind();
                animator.Update(0f);
            }

            var camGo = new GameObject("PreviewCamera") { hideFlags = HideFlags.HideAndDontSave };
            var cam = camGo.AddComponent<Camera>();
            cam.CopyFrom(main);
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            var report = "";
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                director.RebuildGraph();
                foreach (var time in times)
                {
                    director.time = time;
                    director.Evaluate();
                    CinemachineVirtualCameraBase live = null;
                    foreach (var track in timeline.GetOutputTracks())
                    {
                        if (track is not CinemachineTrack) continue;
                        foreach (var clip in track.GetClips())
                            if (time >= clip.start && time < clip.end)
                                live = ((CinemachineShot)clip.asset).VirtualCamera.Resolve(director);
                    }
                    if (live == null) { report += $"{time:0.00}: no shot\n"; continue; }
                    if (live.TryGetComponent<TrailerFollow>(out var follow)) follow.Place();
                    camGo.transform.SetPositionAndRotation(live.transform.position, live.transform.rotation);
                    if (live is CinemachineCamera lensed) cam.fieldOfView = lensed.Lens.FieldOfView;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    var file = Path.Combine(folder, $"still_{time:00.00}.png");
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    report += $"{time:0.00}: {live.name} at {live.transform.position} fov {cam.fieldOfView:0} -> {file}\n";
                }
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = true;
                RenderTexture.active = null;
                cam.targetTexture = null;
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(camGo);
                director.Stop();
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            return report;
        }

        // ---- Timeline helpers ---------------------------------------------------------------------

        private static readonly AnimationCurve Linear = AnimationCurve.Linear(0f, 0f, 1f, 1f);
        /// <summary>From a standstill up to full speed: ends at the slope a Linear move of the same speed carries on with.</summary>
        private static readonly AnimationCurve Accelerate = new(new Keyframe(0f, 0f, 0f, 0f), new Keyframe(1f, 1f, 2f, 2f));
        /// <summary>Quick at first, settling: a push-in that comes to rest.</summary>
        private static readonly AnimationCurve EaseOut = new(new Keyframe(0f, 0f, 0f, 1.6f), new Keyframe(1f, 1f, 0.3f, 0f));

        private static TimelineAsset NewTimeline()
        {
            AssetDatabase.DeleteAsset(TimelinePath);
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            AssetDatabase.CreateAsset(timeline, TimelinePath);
            timeline.editorSettings.frameRate = FrameRate;
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = Length;
            return timeline;
        }

        private static ExposedReference<T> Expose<T>(PlayableDirector director, T value) where T : Object
        {
            var name = new PropertyName(GUID.Generate().ToString());
            director.SetReferenceValue(name, value);
            return new ExposedReference<T> { exposedName = name };
        }

        private static TrailerMoveTrack MoveTrack(TimelineAsset timeline, PlayableDirector director, TrackAsset group, string name, Transform bound)
        {
            var track = timeline.CreateTrack<TrailerMoveTrack>(group, name);
            director.SetGenericBinding(track, bound);
            return track;
        }

        private static void Move(PlayableDirector director, TrailerMoveTrack track, double start, double end,
            Transform from, Transform to, AnimationCurve ease = null, float fovFrom = 0f, float fovTo = 0f, Transform lookAt = null)
        {
            var clip = track.CreateClip<TrailerMoveClip>();
            clip.start = start;
            clip.duration = end - start;
            clip.displayName = $"{from.name} > {to.name}";
            var move = (TrailerMoveClip)clip.asset;
            move.From = Expose(director, from);
            move.To = Expose(director, to);
            if (ease != null) move.Ease = new AnimationCurve(ease.keys);
            move.FovFrom = fovFrom;
            move.FovTo = fovTo;
            if (lookAt != null) move.LookAt = Expose(director, lookAt);
        }

        private static void Shot(PlayableDirector director, CinemachineTrack track, CinemachineCamera camera, double start, double end)
        {
            var clip = track.CreateClip<CinemachineShot>();
            clip.start = start;
            clip.duration = end - start;
            clip.displayName = camera.name;
            var shot = (CinemachineShot)clip.asset;
            shot.DisplayName = camera.name;
            shot.VirtualCamera = Expose<CinemachineVirtualCameraBase>(director, camera);
        }

        private static void Scatter(TimelineAsset timeline, PlayableDirector director, TrackAsset group, Transform marks,
            TrailerActor actor, Vector3 end, double start, float speed)
        {
            var from = actor.transform.localPosition;
            var way = (end - from).normalized;
            var facing = Quaternion.LookRotation(way);
            var off = from + way * (speed * (float)KickSeconds * 0.5f);
            var name = actor.DisplayName;
            var line = Mark(marks, name + "_Line", from, actor.transform.localRotation);
            var offMark = Mark(marks, name + "_Off", off, facing);
            var gone = Mark(marks, name + "_Gone", end, facing);
            var track = MoveTrack(timeline, director, group, $"{name} ({actor.LuckyNumber}): move", actor.transform);
            // Moving off as they turn, like the runner.
            Move(director, track, start, start + KickSeconds, line, offMark, Accelerate);
            Move(director, track, start + KickSeconds, start + KickSeconds + (end - off).magnitude / speed, offMark, gone, Linear);
        }

        // ---- Scene helpers ------------------------------------------------------------------------

        private static Transform Child(Transform parent, string name)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            return child;
        }

        /// <summary>A marker at a pose in the stage's space (its parent's, which sits at the stage's origin).</summary>
        private static Transform Mark(Transform parent, string name, Vector3 position, Quaternion rotation)
        {
            var mark = Child(parent, name);
            mark.localPosition = position;
            mark.localRotation = rotation;
            return mark;
        }

        private static Transform MarkLooking(Transform parent, string name, Vector3 position, Vector3 target) =>
            Mark(parent, name, position, Quaternion.LookRotation(target - position));

        /// <summary>
        /// A Cinemachine camera of one shot. With <paramref name="dof"/> it blurs what is off its
        /// focus: <paramref name="focus"/> if given, else a point <paramref name="focusAhead"/> metres in front of it.
        /// </summary>
        private static CinemachineCamera Vcam(Transform parent, string name, float fov, VolumeProfile dof, Transform focus, float focusAhead)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var camera = go.AddComponent<CinemachineCamera>();
            var lens = LensSettings.Default;
            lens.FieldOfView = fov;
            lens.NearClipPlane = 0.1f;
            lens.FarClipPlane = 900f;
            camera.Lens = lens;
            if (dof == null) return camera;

            if (focus == null)
            {
                focus = Child(go.transform, "Focus");
                focus.localPosition = new Vector3(0f, 0f, focusAhead);
            }
            var volume = go.AddComponent<CinemachineVolumeSettings>();
            volume.Profile = dof;
            volume.FocusTracking = CinemachineVolumeSettings.FocusTrackingMode.CustomTarget;
            volume.FocusTarget = focus;
            return camera;
        }

        /// <summary>The close shots' depth of field. Written once; after that it is tuned in the Inspector.</summary>
        private static VolumeProfile EnsureDof()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(DofPath);
            if (profile != null) return profile;
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, DofPath);
            var dof = profile.Add<DepthOfField>(true);
            dof.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(dof, profile);
            dof.mode.Override(DepthOfFieldMode.Bokeh);
            dof.focusDistance.Override(4f);
            dof.focalLength.Override(70f);
            dof.aperture.Override(4f);
            dof.bladeCount.Override(7);
            EditorUtility.SetDirty(dof);
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
            return profile;
        }
    }
}
