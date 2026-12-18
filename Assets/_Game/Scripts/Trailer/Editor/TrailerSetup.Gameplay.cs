using System.Collections.Generic;
using Game.Editor;
using Game.Shared;
using Unity.Cinemachine;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Rendering;
using UnityEngine.Timeline;

namespace Game.Trailer.Editor
{
    /// <summary>
    /// The staged gameplay of the trailer, 20 s to 52 s on the timeline, in the order a match
    /// goes: the map and a firefight, four quick looks at other weapons, a chest opened and its
    /// opener blown up, a shield picked up and tested, and the last four among the cover of the
    /// closing circle, won with a frying pan.
    ///
    /// Each moment is a "scene": its own group of actors and props at its own spot on the meadow,
    /// switched on only for its seconds. Positions inside a scene are in metres from the scene's
    /// origin (X east, Z north, as the match camera sees it). The spots were chosen from the cover
    /// islands of the map as built on 2026-11-12; the open ground of each is given where it is made.
    ///
    /// Most scenes are seen through the match's own camera with the real HUD over them. Nothing is
    /// simulated by the game: who shoots, who is hit and for how much is written here.
    /// </summary>
    public static partial class TrailerSetup
    {
        // What the helpers below build into; set for the length of BuildGameplay.
        private static TimelineAsset s_Timeline;
        private static PlayableDirector s_Director;
        private static OutfitCatalog s_Catalog;
        private static CinemachineTrack s_Shots;
        private static TrackAsset s_CameraGroup, s_Group;
        private static Transform s_GameplayRoot, s_Scene, s_Marks;
        private static double s_SceneStart, s_SceneEnd;
        private static TrailerHud s_Hud;
        private static TrailerHudTrack s_HudTrack;
        private static float s_MatchFov;
        private static readonly Dictionary<TrailerActor, TrailerMoveTrack> s_MoveTracks = new();
        private static readonly Dictionary<TrailerActor, TrailerFireTrack> s_FireTracks = new();
        /// <summary>How fast each actor may move: the game's run speed with the weapon he holds.</summary>
        private static readonly Dictionary<TrailerActor, float> s_Speed = new();
        private static int s_MarkCount;

        private static void BuildGameplay(TimelineAsset timeline, PlayableDirector director, Transform stage, OutfitCatalog catalog,
            CinemachineTrack shots, TrackAsset cameraGroup, VolumeProfile dof, float matchFov)
        {
            s_Timeline = timeline;
            s_Director = director;
            s_Catalog = catalog;
            s_Shots = shots;
            s_CameraGroup = cameraGroup;
            s_MatchFov = matchFov;
            s_MoveTracks.Clear();
            s_FireTracks.Clear();
            s_Speed.Clear();
            s_MarkCount = 0;
            s_GameplayRoot = Child(stage, "Gameplay");

            var hudGo = new GameObject("HUD");
            hudGo.transform.SetParent(stage, false);
            s_Hud = hudGo.AddComponent<TrailerHud>();
            s_HudTrack = timeline.CreateTrack<TrailerHudTrack>(null, "HUD");
            director.SetGenericBinding(s_HudTrack, s_Hud);
            var mapTrack = timeline.CreateTrack<TrailerMapTrack>(null, "Map (Tab)");
            director.SetGenericBinding(mapTrack, s_Hud);

            // The player is one character all the way through: the Islander (Sahan, 2026-11-15), lucky number 4. What he
            // holds changes from scene to scene, as it does when the die is rolled between them.
            const string You = "Sunny";
            const int YourNumber = 4, Islander = 0;
            // The pads of scene 4, in the world: the map marks them too.
            var padsAt = new Vector3(16f, 0f, 24f);
            var padPlaces = new[] { new Vector3(0f, 0f, 0f), new Vector3(5f, 0f, -4f), new Vector3(-4f, 0f, 6f) };

            // ---- 1. The map, then a firefight, 20–26 -----------------------------------------------
            // East of the road works (29, -4), south of the parked cars (39, 10). Open ground, from
            // this origin: a strip z 1.5..4 to the west, then x -1..7, z -9..4.
            Scene("1_Firefight", new Vector3(36f, 0f, 1f), 20.0, 26.0);
            {
                var you = NewActor(You, YourNumber, Islander, "Weapon_AssaultRifle", new Vector3(-9f, 0f, 3f), 90f, true);
                var smg = NewActor("Rusty", 3, 3, "Weapon_SMG", new Vector3(9f, 0f, -1f), -90f);
                var bat = NewActor("Tofu", 1, 8, "Weapon_Bat", new Vector3(2.5f, 0f, -6.5f), -30f);

                // She jogs in with the map open (the match has just begun: the whole circle is on it).
                Route(you, 20.0, new Vector3(-9f, 0f, 3f), new Vector3(-3f, 0f, 2.5f));
                Go(you, 22.3, 23.4, new Vector3(-3f, 0f, 2.5f), new Vector3(-2f, 0f, 0.8f));
                Go(you, 23.6, 25.2, new Vector3(-2f, 0f, 0.8f), new Vector3(-3.5f, 0f, 3f));
                Go(smg, 20.9, 21.9, new Vector3(9f, 0f, -1f), new Vector3(6f, 0f, 0.5f));
                Go(smg, 22.05, 23.0, new Vector3(6f, 0f, 0.5f), new Vector3(5f, 0f, -2.5f));
                // The SMG opens up; the rifle answers and wins.
                Fire(smg, 21.9, 23.1, you, 4, 0.09f);
                Fire(you, 22.0, 23.3, smg, 10, 0.11f);
                // The man with the bat gets there, and gets two swings in before the rifle stops him.
                Route(bat, 21.4, new Vector3(2.5f, 0f, -6.5f), new Vector3(-2.2f, 0f, 1.6f));
                Fire(bat, 23.9, 24.5, you, 12, 0.4f);
                Fire(you, 23.5, 24.4, bat, 14, 0.11f);

                GameView(you, 20.0, 26.0, new Vector3(2f, 0f, 0f));
                Hud(20.0, 26.0, you, 12, 205f, 38f, 14f, 4, 2);

                var map = mapTrack.CreateClip<TrailerMapClip>();
                map.start = 20.1;
                map.duration = 1.5;
                map.displayName = "Map open";
                var mapAsset = (TrailerMapClip)map.asset;
                mapAsset.Centre = new Vector3(4f, 0f, -6f);
                mapAsset.Radius = 58f;
                mapAsset.TargetRadius = 46f;
                mapAsset.Pads = new[] { padsAt + padPlaces[0], padsAt + padPlaces[1], padsAt + padPlaces[2] };
            }

            // ---- 2. Four weapons, a second each, 26–30 ---------------------------------------------
            // South of the first stage, between the beach camp, the lifeguard post, the market row
            // and the bus stop: open x -8..7, z -7..7 from this origin.
            var range = new Vector3(2f, 0f, -11f);

            Scene("2a_FryingPan", range, 26.0, 27.0);
            {
                // Neither stands still: they go sideways together, face to face, the pan landing twice.
                var pan = NewActor("Pickle", 6, 15, "Weapon_Pan", new Vector3(-0.6f, 0f, -1.6f), 90f);
                var sorry = NewActor("Nacho", 5, 2, "Weapon_Pistol", new Vector3(0.75f, 0f, -1.6f), -90f);
                Go(pan, 26.0, 27.0, new Vector3(-0.6f, 0f, -1.6f), new Vector3(-0.3f, 0f, 1.5f));
                Go(sorry, 26.0, 27.0, new Vector3(0.75f, 0f, -1.6f), new Vector3(1.05f, 0f, 1.5f));
                Fire(pan, 26.15, 26.95, sorry, 30, 0.4f);
                // He gets one shot off, wide.
                Fire(sorry, 26.0, 27.0, pan, 0, 0.45f, new Vector3(0f, 0.5f, 0.9f));
                CloseView("Cam_2a", 26.0, 27.0, new Vector3(0.9f, 1.5f, -5.2f), new Vector3(0.9f, 1.5f, -2.6f),
                    new Vector3(0.1f, 1.4f, -1.4f), 38f, null, default, new Vector3(0.4f, 1.4f, 1.2f));
            }

            Scene("2b_Sniper", range, 27.0, 28.0);
            {
                var sniper = NewActor("Ghost", 2, 10, "Weapon_Sniper", new Vector3(-4f, 0f, 0f), 90f);
                var runner = NewActor("Otter", 3, 16, "Weapon_SMG", new Vector3(7f, 0f, 0.5f), -90f);
                Route(runner, 27.0, new Vector3(7f, 0f, 0.5f), new Vector3(3.5f, 0f, 0.5f));
                // One bullet.
                Fire(sniper, 27.35, 27.45, runner, 100, 1f);
                CloseView("Cam_2b", 27.0, 28.0, new Vector3(-6.2f, 1.8f, -1.0f), new Vector3(-5.9f, 1.8f, -0.9f),
                    new Vector3(5f, 1.1f, 0.4f), 40f, null, default);
            }

            Scene("2c_MachineGun", range, 28.0, 29.0);
            {
                var gunner = NewActor("Blitz", 4, 5, "Weapon_MachineGun", new Vector3(-1f, 0f, -1f), 90f);
                var downrange = Mark(s_Marks, "Spray", new Vector3(9f, 0f, -0.5f), Quaternion.identity);
                Go(gunner, 28.0, 29.0, new Vector3(-1f, 0f, -1f), new Vector3(0.4f, 0f, -1f));
                Fire(gunner, 28.0, 29.0, downrange, 0, 0.08f);
                CloseView("Cam_2c", 28.0, 29.0, new Vector3(2.8f, 1.25f, -3.6f), new Vector3(2.5f, 1.25f, -3.3f),
                    new Vector3(-0.2f, 1.35f, -1f), 40f, dof, new Vector3(-0.3f, 1.35f, -1f));
            }

            // The grenade goes where the launcher's arc puts it, so the scene is laid out from the
            // weapon's own numbers: the two it lands on stand at the landing point.
            {
                var launcher = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(WeaponFolder + "Weapon_GrenadeLauncher.asset");
                var muzzle = launcher != null ? launcher.MountPosition + Quaternion.Euler(launcher.MountEuler) * launcher.Muzzle : new Vector3(0f, 1.4f, 1.2f);
                var flight = 0.6f;
                var reach = 10f;
                if (launcher != null) TrailerShots.ArcLanding(launcher, muzzle.y, out flight, out reach);
                const double bang = 29.45;
                var fired = bang - flight;
                // South of the market row and the bus stop, clear to the west along z = -3: open
                // x -8..8, z -7..7 from this origin.
                Scene("2d_GrenadeLauncher", new Vector3(8f, 0f, -29f), System.Math.Min(28.5, fired - 0.4), 30.0);
                var landing = new Vector3(4f, 0f, -3f);
                var from = landing - new Vector3(reach + muzzle.z, 0f, 0f);
                var thrower = NewActor("Rocket", 4, 14, "Weapon_GrenadeLauncher", from, 90f);
                // The two it lands on are not waiting for it: they are busy with each other, circling,
                // the bat swinging, and are simply where it comes down when it comes down.
                var rock = NewActor("Waffle", 2, 7, "Weapon_Rock", landing, 180f);
                var club = NewActor("Ziggy", 6, 11, "Weapon_Bat", landing, 0f);
                const double circling = 28.6;
                void Circle(TrailerActor actor, Vector3 atTheBang, Vector3 velocity)
                {
                    var before = (float)(bang - circling);
                    Go(actor, circling, bang + 0.4, landing + atTheBang - velocity * before, landing + atTheBang + velocity * 0.4f);
                }
                Circle(rock, new Vector3(0.3f, 0f, 0.7f), new Vector3(1.3f, 0f, -0.7f));
                Circle(club, new Vector3(0.5f, 0f, -0.7f), new Vector3(-1.1f, 0f, 0.9f));
                Fire(club, circling, bang + 0.4, rock, 12, 0.45f);
                Fire(rock, circling, bang + 0.4, club, 0, 0.9f, new Vector3(0f, 0.6f, 0f));
                var aimAt = Mark(s_Marks, "Landing", landing, Quaternion.identity);
                Fire(thrower, fired, fired + 0.1, aimAt, 100, 5f);
                CloseView("Cam_2d", 29.0, 30.0, landing + new Vector3(-4.5f, 1.7f, -7.5f), landing + new Vector3(-4f, 1.8f, -7f),
                    landing + new Vector3(-1.5f, 1.2f, 0f), 46f, null, default);
            }

            // ---- 3. The chest, 30–35.5 -------------------------------------------------------------
            // West of the beach camp, south of the juice bar: open x -3..3, z -14..7 from this origin.
            Scene("3_Chest", new Vector3(-18f, 0f, 1f), 30.0, 35.5);
            {
                var chestGo = new GameObject("Chest");
                chestGo.transform.SetParent(s_Scene, false);
                chestGo.transform.localPosition = new Vector3(0f, 0f, 2.6f);
                chestGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                var chest = chestGo.AddComponent<TrailerChest>();

                var looter = NewActor("Echo", 4, 1, "Weapon_Pistol", new Vector3(1f, 0f, -3.2f), 0f);
                var you = NewActor(You, YourNumber, Islander, "Weapon_TestRocket", new Vector3(2.6f, 0f, -17f), 0f, true);
                Route(looter, 30.0, new Vector3(1f, 0f, -3.2f), new Vector3(0f, 0f, 1.3f));
                // The die shows his number too: the chest pays him triple. He never gets to spend it.
                Open(looter, 31.3, 33.8, chest, 540, true);
                // She turns up at the last moment (Sahan, 2026-11-15): out of sight below the frame
                // (which reaches about 12 m south of the camera's focus) until a second before she
                // fires, then in from the bottom as the chest pays out, firing on the move and still
                // moving afterwards. At an RPG's 2.95 m/s she has to set off at 32.1 to do it.
                Route(you, 32.1, new Vector3(2.6f, 0f, -17f), new Vector3(1.2f, 0f, -9.5f));
                Fire(you, 34.1, 34.2, looter, 100, 5f);

                // The camera holds the ground between them, so she comes into it rather than leading it.
                GameView(Mark(s_Marks, "Cam_3_Focus", new Vector3(0.5f, 0f, -2.5f), Quaternion.identity), 30.0, 35.5, Vector3.zero);
                Hud(30.0, 35.5, you, 8, 151f, 9f, 16f, 4, 2);
            }

            // ---- 4. The shield, 35.5–39.5 ----------------------------------------------------------
            // North-east: between the surf trip, the delivery drop and the road works. Open x -8..14,
            // z -6..9 from this origin.
            Scene("4_Shield", padsAt, 35.5, 39.5);
            {
                Pad(PowerUpKind.Shield, padPlaces[0]);
                Pad(PowerUpKind.Speed, padPlaces[1]);
                Pad(PowerUpKind.Heal, padPlaces[2]);

                var you = NewActor(You, YourNumber, Islander, "Weapon_Shotgun", new Vector3(-4.6f, 0f, -1.4f), 70f, true);
                var smg = NewActor("Bandit", 2, 3, "Weapon_SMG", new Vector3(13f, 0f, 6f), -100f);
                Route(you, 35.5, new Vector3(-4.6f, 0f, -1.4f), new Vector3(0f, 0f, 0f));
                Go(you, 37.0, 38.6, new Vector3(0f, 0f, 0f), new Vector3(2.5f, 0f, 1.5f));
                Go(smg, 35.5, 36.9, new Vector3(13f, 0f, 6f), new Vector3(9f, 0f, 4.5f));
                // The bubble takes fifty; she walks into the fire and puts him down with the shotgun.
                Fire(smg, 37.0, 38.5, you, 4, 0.1f);
                Fire(you, 37.6, 38.8, smg, 40, 0.55f);

                GameView(you, 35.5, 39.5, new Vector3(3f, 0f, 1f));
                Hud(35.5, 39.5, you, 6, 97f, 31f, 9f, 3, 1);
            }

            // ---- 5. The last four, then the result card, 39.5–52 -------------------------------------------------------
            // The fountain square (1, -42) faces the delivery drop (20, -38) across twelve metres of
            // open ground, and the circle has closed on the two. From this origin (world 10, -40):
            // the fountain is x -11.9..-5.9, z -5.4..0.5; the van x 6.4..12.8, z 1.6..5.1; the crates
            // x 7.5..11.1, z -0.5..1.6.
            //
            // Two behind the fountain, two behind the van and the crates. They lean out, shoot and
            // duck back; the player has rolled a frying pan, so she goes round the long way.
            //   B (SMG) trades with C (shotgun) and loses most of his health; D (revolver) finishes him.
            //   C comes round the van and shoots D at arm's length; D gets one into him first.
            //   The player arrives behind C, takes his last shell, and wins it with the pan.
            Scene("5_LastFour", new Vector3(10f, 0f, -40f), 39.5, Length);
            {
                // The ring holds the whole fight (Sahan, 2026-11-15: nobody outside it). The farthest
                // anyone stands from its centre is 14 m (behind the van, behind the fountain), so it
                // closes from 17.5 m to 15.5 m and no further.
                var circleGo = new GameObject("Circle");
                circleGo.transform.SetParent(s_Scene, false);
                circleGo.transform.localPosition = new Vector3(0.8f, 0f, -1f);
                var circle = circleGo.AddComponent<TrailerCircle>();
                circle.Director = director;
                circle.Radius = AnimationCurve.Linear(39.5f, 17.5f, (float)Length, 15.5f);

                var playerPeek = new Vector3(-9.3f, 0f, -7.3f);   // between the planter and the bench
                var bHide = new Vector3(-12.4f, 0f, -1f);
                var bPeek = new Vector3(-11f, 0f, 1.8f);
                var cHide = new Vector3(13.8f, 0f, 3.4f);
                var cPeek = new Vector3(12.8f, 0f, 6.2f);
                var cRound = new Vector3(14.2f, 0f, 3f);
                var cClose = new Vector3(13.6f, 0f, -0.8f);
                var dHide = new Vector3(12.4f, 0f, 0.4f);
                var dPeek = new Vector3(11.8f, 0f, -2f);

                var you = NewActor(You, YourNumber, Islander, "Weapon_Pan", playerPeek, 90f, true);
                var b = NewActor("Marble", 2, 6, "Weapon_SMG", bHide, 90f);
                var c = NewActor("Koala", 2, 14, "Weapon_Shotgun", cHide, -90f);
                var d = NewActor("Juno", 6, 10, "Weapon_Revolver", dHide, -90f);

                // Everything here is at the game's pace, so the fight is paced by how long the player
                // needs to cross: 23 m at 3.78 m/s is six seconds.
                //
                // She is looking round the fountain when D leans out and puts three near her; she breaks
                // south round the fountain and the long way across.
                Go(d, 39.5, 40.2, dHide, dPeek);
                Fire(d, 40.2, 40.95, you, 8, 0.35f);
                Go(d, 41.0, 41.7, dPeek, dHide);
                var arrives = Route(you, 39.9, playerPeek, new Vector3(-2f, 0f, -7.5f),
                    new Vector3(7f, 0f, -5f), new Vector3(13f, 0f, -2.3f));

                // B and C: B leans out first and rakes the van; C leans out and they trade.
                Go(b, 39.7, 40.65, bHide, bPeek);
                Fire(b, 40.65, 41.3, c, 0, 0.09f);
                Go(c, 40.4, 41.3, cHide, cPeek);
                Fire(c, 41.3, 42.0, b, 30, 0.55f);
                Fire(b, 41.3, 42.0, c, 3, 0.09f);
                Go(b, 42.0, 42.95, bPeek, bHide);
                // D leans out again and catches B on his way back.
                Go(d, 41.7, 42.4, dHide, dPeek);
                Fire(d, 42.45, 42.55, b, 40, 1f);

                // C comes round the end of the van on D. One each; C's second ends it.
                Go(c, 42.4, 43.45, cPeek, cRound);
                Go(c, 43.45, 44.62, cRound, cClose);
                Fire(c, 44.7, 45.4, d, 55, 0.55f);
                Fire(d, 44.9, 45.0, c, 45, 1f);

                // He sees her coming across the open ground and gets two shells into her. It is not
                // enough: she arrives swinging.
                Fire(c, 45.4, 46.0, you, 30, 0.55f);
                Fire(you, arrives + 0.1, arrives + 0.95, c, 30, 0.4f);

                // One second after the last of them falls (her second swing, 0.4 s after the first),
                // the game's own result card comes up over the scene and stays to the end. The HUD
                // gives way to it, as it does in a match.
                var won = arrives + 0.5;
                var cardAt = won + 1.0;
                var cardGo = new GameObject("ResultCard");
                cardGo.transform.SetParent(stage, false);
                var cardTrack = timeline.CreateTrack<TrailerResultTrack>(null, "Result card");
                director.SetGenericBinding(cardTrack, cardGo.AddComponent<TrailerResultCard>());
                var card = cardTrack.CreateClip<TrailerResultClip>();
                card.start = cardAt;
                card.duration = Length - cardAt;
                card.displayName = "VICTORY!";
                var result = (TrailerResultClip)card.asset;
                result.Placement = 1;
                result.Participants = 12;
                result.Cash = 860;
                result.Kills = 5;
                result.SurvivedSeconds = 192f;

                GameView(you, 39.5, Length, new Vector3(3f, 0f, 6f));
                Hud(39.5, cardAt, you, 4, 34f, 4.5f, 19f, 1, 5);
            }

            s_Timeline = null;
            s_Director = null;
        }

        // ---- What a scene is made with -------------------------------------------------------------

        /// <summary>
        /// Starts a scene: a group at <paramref name="origin"/> (world space) that is on stage only
        /// from <paramref name="start"/> to <paramref name="end"/>. Everything made until the next
        /// call belongs to it.
        /// </summary>
        private static void Scene(string name, Vector3 origin, double start, double end)
        {
            s_Scene = Child(s_GameplayRoot, name);
            s_Scene.position = origin;
            s_Marks = Child(s_Scene, "Marks");
            s_SceneStart = start;
            s_SceneEnd = end;
            s_Group = s_Timeline.CreateTrack<GroupTrack>(null, name);
            var staged = s_Timeline.CreateTrack<ActivationTrack>(s_Group, "On stage");
            s_Director.SetGenericBinding(staged, s_Scene.gameObject);
            staged.postPlaybackState = ActivationTrack.PostPlaybackState.Inactive;
            var on = staged.CreateDefaultClip();
            on.start = start;
            on.duration = end - start;
            on.displayName = name;
            s_Scene.gameObject.SetActive(false);
        }

        /// <summary>
        /// An actor of the current scene, holding <paramref name="weapon"/> for the whole of it.
        /// <paramref name="you"/>: the player the HUD belongs to, who wears no nameplate.
        /// </summary>
        private static TrailerActor NewActor(string name, int number, int outfit, string weapon, Vector3 at, float yaw, bool you = false)
        {
            var go = new GameObject($"Actor_{number}_{name}");
            go.transform.SetParent(s_Scene, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var character = CharacterSetup.AddCharacter(go.transform);
            if (s_Catalog != null) s_Catalog.Apply(character.transform, outfit);
            var actor = go.AddComponent<TrailerActor>();
            actor.LuckyNumber = number;
            actor.DisplayName = name;
            actor.ShowPlate = !you;

            var definition = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(WeaponFolder + weapon + ".asset");
            if (definition == null) Debug.LogError($"[Trailer] Weapon missing: {weapon}");
            var track = s_Timeline.CreateTrack<TrailerWeaponTrack>(s_Group, $"{name} ({number}): weapon");
            s_Director.SetGenericBinding(track, actor);
            var clip = track.CreateClip<TrailerWeaponClip>();
            // From before the scene, so the weapon is simply in the hands when the scene cuts in (no pop).
            clip.start = System.Math.Max(0.0, s_SceneStart - 1.0);
            clip.duration = s_SceneEnd - clip.start;
            clip.displayName = definition != null ? definition.DisplayName : weapon;
            ((TrailerWeaponClip)clip.asset).Weapon = definition;
            s_Speed[actor] = SpeedWith(weapon);
            return actor;
        }

        private static TrailerMoveTrack MovesOf(TrailerActor actor)
        {
            if (s_MoveTracks.TryGetValue(actor, out var track)) return track;
            track = MoveTrack(s_Timeline, s_Director, s_Group, $"{actor.DisplayName} ({actor.LuckyNumber}): move", actor.transform);
            s_MoveTracks[actor] = track;
            return track;
        }

        /// <summary>
        /// From one point to another between two times, facing the way he goes (unless he is
        /// shooting: then he faces his target and the legs strafe). Never faster than he could run
        /// in the game with what he holds: a move that asks for more is an error in the log.
        /// </summary>
        private static void Go(TrailerActor actor, double start, double end, Vector3 from, Vector3 to, AnimationCurve ease = null)
        {
            var asked = (to - from).magnitude / (float)(end - start);
            if (asked > s_Speed[actor] * 1.01f)
                Debug.LogError($"[Trailer] {s_Scene.name}: {actor.DisplayName} is asked to move at {asked:0.00} m/s from {start:0.00} s; the game allows {s_Speed[actor]:0.00}.");
            var facing = (to - from).sqrMagnitude > 1e-4f ? Quaternion.LookRotation(to - from) : actor.transform.localRotation;
            var id = ++s_MarkCount;
            var a = Mark(s_Marks, $"{actor.DisplayName}_{id}_From", from, facing);
            var b = Mark(s_Marks, $"{actor.DisplayName}_{id}_To", to, facing);
            Move(s_Director, MovesOf(actor), start, end, a, b, ease ?? Linear);
        }

        /// <summary>Through the points at his run speed in the game, from <paramref name="start"/>. Returns when he arrives.</summary>
        private static double Route(TrailerActor actor, double start, params Vector3[] points)
        {
            var time = start;
            var speed = s_Speed[actor];
            for (var i = 0; i + 1 < points.Length; i++)
            {
                var seconds = (points[i + 1] - points[i]).magnitude / speed;
                Go(actor, time, time + seconds, points[i], points[i + 1]);
                time += seconds;
            }
            return time;
        }

        /// <summary>
        /// He shoots at <paramref name="target"/> from <paramref name="start"/> to <paramref name="end"/>,
        /// every <paramref name="interval"/> seconds, each hit taking <paramref name="damage"/> of the
        /// target's hundred.
        /// </summary>
        private static void Fire(TrailerActor actor, double start, double end, Component target, int damage, float interval, Vector3 aimOffset = default)
        {
            if (!s_FireTracks.TryGetValue(actor, out var track))
            {
                track = s_Timeline.CreateTrack<TrailerFireTrack>(s_Group, $"{actor.DisplayName} ({actor.LuckyNumber}): fire");
                s_Director.SetGenericBinding(track, actor);
                s_FireTracks[actor] = track;
            }
            var clip = track.CreateClip<TrailerFireClip>();
            clip.start = start;
            clip.duration = end - start;
            clip.displayName = $"At {target.name}" + (damage > 0 ? $" ({damage} a hit)" : " (for show)");
            var fire = (TrailerFireClip)clip.asset;
            fire.Target = Expose(s_Director, target.transform);
            fire.Interval = interval;
            fire.Damage = damage;
            fire.AimOffset = aimOffset;
        }

        private static void Open(TrailerActor actor, double start, double end, TrailerChest chest, int cash, bool jackpot)
        {
            var track = s_Timeline.CreateTrack<TrailerOpenTrack>(s_Group, $"{actor.DisplayName} ({actor.LuckyNumber}): chest");
            s_Director.SetGenericBinding(track, actor);
            var clip = track.CreateClip<TrailerOpenClip>();
            clip.start = start;
            clip.duration = end - start;
            clip.displayName = jackpot ? $"Opens it: JACKPOT +${cash}" : $"Opens it: +${cash}";
            var open = (TrailerOpenClip)clip.asset;
            open.Chest = Expose(s_Director, chest);
            open.Cash = cash;
            open.Jackpot = jackpot;
        }

        private static void Pad(PowerUpKind kind, Vector3 at)
        {
            var go = new GameObject($"Pad_{kind}");
            go.transform.SetParent(s_Scene, false);
            go.transform.localPosition = at;
            go.AddComponent<TrailerPad>().Kind = kind;
        }

        /// <summary>The match's own camera on <paramref name="follow"/>, centred <paramref name="lead"/> ahead of him.</summary>
        private static void GameView(TrailerActor follow, double start, double end, Vector3 lead) => GameView(follow.transform, start, end, lead);

        /// <summary>The same camera on any point of the scene: it stands still if the point does.</summary>
        private static void GameView(Transform follow, double start, double end, Vector3 lead)
        {
            var camera = Vcam(s_Scene, $"Cam_{s_Scene.name}_MatchView", s_MatchFov, null, null, 0f);
            var view = camera.gameObject.AddComponent<TrailerFollow>();
            view.Target = follow;
            view.Lead = lead;
            view.Place();
            Shot(s_Director, s_Shots, camera, start, end);
        }

        /// <summary>
        /// A close camera that drifts from one place to another, looking at a point of the scene
        /// (or from one point to <paramref name="lookAtEnd"/>, to keep up with people who move).
        /// </summary>
        private static void CloseView(string name, double start, double end, Vector3 from, Vector3 to, Vector3 lookAt, float fov,
            VolumeProfile dof, Vector3 focusAt, Vector3? lookAtEnd = null)
        {
            var focus = dof != null ? Mark(s_Marks, name + "_Focus", focusAt, Quaternion.identity) : null;
            var camera = Vcam(s_Scene, name, fov, dof, focus, 0f);
            Shot(s_Director, s_Shots, camera, start, end);
            var track = MoveTrack(s_Timeline, s_Director, s_Group, name, camera.transform);
            Move(s_Director, track, start, end, MarkLooking(s_Marks, name + "_From", from, lookAt), MarkLooking(s_Marks, name + "_To", to, lookAtEnd ?? lookAt), Linear);
        }

        private static void Hud(double start, double end, TrailerActor you, int alive, float clock, float zone, float rollIn, int roll, int next)
        {
            var clip = s_HudTrack.CreateClip<TrailerHudClip>();
            clip.start = start;
            clip.duration = end - start;
            clip.displayName = $"{you.DisplayName}'s HUD";
            var hud = (TrailerHudClip)clip.asset;
            hud.Player = Expose(s_Director, you);
            hud.Alive = alive;
            hud.ClockSeconds = clock;
            hud.ZoneSeconds = zone;
            hud.RollIn = rollIn;
            hud.Roll = roll;
            hud.NextRoll = next;
        }
    }
}
