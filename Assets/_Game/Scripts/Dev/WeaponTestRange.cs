using System.Collections;
using System.Collections.Generic;
using Game.Server;
using Game.Shared;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Game.Dev
{
    /// <summary>
    /// Runs the weapon test range (WeaponTest.unity, built by Game.Editor.WeaponTestSetup): press
    /// Play on that scene and you stand on a flat floor with the real Player prefab, the real
    /// weapons and the real shot and impact effects, and nothing else: no menu, no lobby, no
    /// match, no HUD, no bots that fight back.
    ///
    /// It starts a host on the scene's bare NetworkManager (no NetworkBootstrap, so ServerGame and
    /// its round loop never start), does the two things of the server loop a weapon needs
    /// (<see cref="ServerCombat.Tick"/>, respawning), puts a standing dummy on every child of
    /// "DummySpots" and hands out weapons on Q / E, with unlimited ammo.
    ///
    /// Editor only (the assembly is not compiled into builds), created from code, in no scene.
    /// </summary>
    public sealed class WeaponTestRange : MonoBehaviour
    {
        private const ushort Port = 7791; // not the game's 7777, so a local server can stay up
        private const string StartName = "PlayerStart";
        private const string DummySpotsName = "DummySpots";

        private NetworkManager _manager;
        private Vector3 _start;
        private bool _placed;
        private int _weapon;
        private readonly List<PlayerAvatar> _dummies = new();
        private GUIStyle _label;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Boot()
        {
            if (SceneManager.GetActiveScene().name != SceneNames.WeaponTest) return;
            new GameObject("WeaponTestRange").AddComponent<WeaponTestRange>();
        }

        private IEnumerator Start()
        {
            // One frame, so NGO has registered its serializers (see ServerBootstrap).
            yield return null;

            _manager = NetworkManager.Singleton;
            if (_manager == null)
            {
                Debug.LogError("[Range] No NetworkManager in the scene. Rebuild it: Lucky Number > Setup > Build Weapon Test Scene.");
                yield break;
            }

            var startPoint = GameObject.Find(StartName);
            _start = startPoint != null ? startPoint.transform.position : Vector3.zero;

            var transport = _manager.GetComponent<UnityTransport>();
            transport.UseWebSockets = true;
            transport.UseEncryption = false;
            transport.SetConnectionData(true, "127.0.0.1", Port, "127.0.0.1");
            if (!_manager.StartHost())
            {
                Debug.LogError("[Range] Could not start the local host (see the log above).");
                yield break;
            }

            SpawnDummies();
        }

        private void SpawnDummies()
        {
            var spots = GameObject.Find(DummySpotsName);
            var prefab = _manager.NetworkConfig.PlayerPrefab;
            if (spots == null || prefab == null) return;

            var index = 0;
            foreach (Transform spot in spots.transform)
            {
                var go = Instantiate(prefab, spot.position, spot.rotation);
                var avatar = go.GetComponent<PlayerAvatar>();
                // As MatchDirector.SpawnBot does, minus the brain: it only stands there.
                avatar.IsBot.Value = true;
                avatar.ColorIndex.Value = index + 1;
                avatar.NameIndex.Value = PlayerAvatar.FreeNameIndex();
                avatar.OutfitIndex.Value = (byte)(index * 7 + 3);
                go.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
                _dummies.Add(avatar);
                index++;
            }
        }

        private void Update()
        {
            if (_manager == null || !_manager.IsServer) return;
            var now = _manager.ServerTime.Time;
            ServerCombat.Tick(now);

            var me = PlayerAvatar.Local;
            if (me != null && me.IsSpawned && !_placed)
            {
                // The avatar puts itself in the pen when it spawns; there is no pen here.
                _placed = true;
                me.TeleportRpc(_start);
                GiveAll();
            }

            // What ServerGame does outside a match: the dead come back after a moment.
            foreach (var avatar in PlayerAvatar.All)
            {
                if (!avatar.IsSpawned || avatar.IsAlive.Value || now < avatar.RespawnAt.Value) continue;
                avatar.Health.Value = PlayerAvatar.MaxHealth;
                avatar.IsAlive.Value = true;
                if (avatar == me) avatar.TeleportRpc(_start);
            }

            var keyboard = Keyboard.current;
            var count = WeaponCount;
            if (keyboard == null || count == 0 || !_placed) return;
            var step = (keyboard.eKey.wasPressedThisFrame ? 1 : 0) - (keyboard.qKey.wasPressedThisFrame ? 1 : 0);
            if (step == 0) return;
            _weapon = ((_weapon + step) % count + count) % count;
            GiveAll();
        }

        private int WeaponCount
        {
            get
            {
                var me = PlayerAvatar.Local;
                return me != null && me.Catalog != null ? me.Catalog.Count : 0;
            }
        }

        /// <summary>The chosen weapon, unlimited, to the player and to the dummies (so it is seen from the front too).</summary>
        private void GiveAll()
        {
            var me = PlayerAvatar.Local;
            if (me == null || me.Catalog == null) return;
            var weapon = me.Catalog.Get(_weapon);
            if (weapon == null) return;
            foreach (var avatar in PlayerAvatar.All)
                if (avatar.IsSpawned) DiceRoller.Give(avatar, weapon, -1);
        }

        private void OnGUI()
        {
            var me = PlayerAvatar.Local;
            if (me == null || !_placed) return;
            _label ??= new GUIStyle(GUI.skin.label) { fontSize = 16, richText = true };

            var weapon = me.Weapon;
            GUILayout.BeginArea(new Rect(12f, 12f, 420f, 64f), GUI.skin.box);
            GUILayout.Label($"<b>{(weapon != null ? weapon.DisplayName : "-")}</b>   ({_weapon + 1} of {WeaponCount})", _label);
            GUILayout.Label("Q / E: previous / next weapon.  Unlimited ammo.");
            GUILayout.EndArea();
        }
    }
}
