using System;
using System.Collections.Generic;
using Game.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace Game.Client
{
    /// <summary>
    /// Every sound of the game, on the client only (GAME_DESIGN.md §7.3). Lives on the
    /// <see cref="ClientBootstrap"/> object, so it survives the menu and the match.
    ///
    /// - <b>Clips are found by name</b> in <c>Resources/Audio</c> (<c>fire_pistol</c>,
    ///   <c>tier_miss</c> …). A file called <c>name_2</c>, <c>name_3</c> … is a variation, picked
    ///   at random. A missing clip is silence, never an error, so sounds can be added, replaced or
    ///   removed as files with no code change. The clips are generated with ElevenLabs (raw files
    ///   and prompts in <c>Art-Source/SoundsRaw</c>) and cut to length by <c>Art-Source/trim_sounds.py</c>.
    /// - <b>Nothing is networked for sound.</b> It listens to the same events the visuals use
    ///   (<see cref="PlayerAvatar.ProjectileFired"/>, <see cref="MatchState.Rolled"/> …).
    /// - <b>World sounds are placed by hand, not by Unity's 3D audio:</b> the camera hangs 22 m
    ///   over the player, so loudness and left/right come from the distance to the player being
    ///   followed (yourself, or whoever you are spectating), not to the camera.
    /// - <b>M mutes.</b> Saved in PlayerPrefs.
    /// </summary>
    public sealed class GameAudio : MonoBehaviour
    {
        public static GameAudio Instance { get; private set; }

        private const string Folder = "Audio/";
        private const string MutedKey = "audio.muted";
        private const string VolumeKey = "audio.volume";

        private const int Voices = 24;
        /// <summary>Full loudness inside this distance of the followed player; silent beyond the far one (metres).</summary>
        private const float NearDistance = 8f, FarDistance = 55f;
        /// <summary>A sound this far to the side is as far left or right as it goes.</summary>
        private const float PanDistance = 22f, MaxPan = 0.65f;

        private const float MenuMusicVolume = 0.17f, MatchMusicVolume = 0.08f;
        /// <summary>Seconds for music to fade out or in when the track changes.</summary>
        private const float MusicFade = 0.7f;

        private const float ZoneWarningEvery = 1.5f;
        /// <summary>The tier stinger follows the die's landing by this much, so the two do not pile up.</summary>
        private const float StingerDelay = 0.45f;
        private const float ResultsDelay = 0.5f;

        public static bool Muted { get; private set; }
        /// <summary>Raised when <see cref="Muted"/> changes.</summary>
        public static event Action MutedChanged;

        private readonly Dictionary<string, AudioClip[]> _clips = new();
        private readonly Dictionary<WeaponDefinition, string> _fireNames = new();
        private readonly Dictionary<ulong, float> _lastShot = new();
        private readonly Dictionary<PlayerAvatar, Hooks> _hooks = new();
        private AudioSource[] _voices;
        private int _nextVoice;
        private AudioSource _music, _rattle;
        private AudioListener _ownListener;
        private string _musicPlaying;
        private float _listenerCheckAt;

        private double _rattleFor;
        private float _stingerAt = -1f, _resultsAt = -1f, _zoneAt, _lastHurt, _lastJoin;
        private int _lastTick = -1;
        private bool _played;
        private int _lastHealth = -1;
        private bool _lastAlive;

        private sealed class Hooks
        {
            public Action<int> Damaged;
            public Action<PowerUpKind, PowerUpKind> PowerUp;
        }

        // ---- Life cycle ------------------------------------------------------------------------

        private void Awake()
        {
            Instance = this;
            Muted = PlayerPrefs.GetInt(MutedKey, 0) != 0;
            Volume = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKey, 1f));
            AudioListener.volume = Muted ? 0f : Volume;

            _voices = new AudioSource[Voices];
            for (var i = 0; i < Voices; i++) _voices[i] = NewSource();
            _music = NewSource();
            _music.loop = true;
            _music.volume = 0f;
            _rattle = NewSource();

            // Used only while no camera in the scenes is listening (between the menu and a match).
            var ear = new GameObject("FallbackListener");
            ear.transform.SetParent(transform, false);
            _ownListener = ear.AddComponent<AudioListener>();
            _ownListener.enabled = false;
        }

        private AudioSource NewSource()
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            return source;
        }

        private void OnEnable()
        {
            PlayerAvatar.Spawned += OnSpawned;
            PlayerAvatar.Despawned += OnDespawned;
            PlayerAvatar.ProjectileFired += OnFired;
            PlayerAvatar.ProjectileImpacted += OnImpacted;
            PlayerAvatar.Killed += OnKilled;
            PlayerAvatar.CashChanged += OnCash;
            MatchState.Rolled += OnRolled;
            MatchState.PhaseChanged += OnPhaseChanged;
            foreach (var avatar in PlayerAvatar.All) Hook(avatar);
        }

        private void OnDisable()
        {
            PlayerAvatar.Spawned -= OnSpawned;
            PlayerAvatar.Despawned -= OnDespawned;
            PlayerAvatar.ProjectileFired -= OnFired;
            PlayerAvatar.ProjectileImpacted -= OnImpacted;
            PlayerAvatar.Killed -= OnKilled;
            PlayerAvatar.CashChanged -= OnCash;
            MatchState.Rolled -= OnRolled;
            MatchState.PhaseChanged -= OnPhaseChanged;
            foreach (var pair in _hooks)
            {
                if (pair.Key == null) continue;
                pair.Key.Damaged -= pair.Value.Damaged;
                pair.Key.PowerUpChanged -= pair.Value.PowerUp;
            }
            _hooks.Clear();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ---- Playing -----------------------------------------------------------------------------

        /// <summary>A sound with no place: menus, your own pick-ups, stingers. Safe to call when there is no audio yet.</summary>
        public static void Ui(string name, float volume = 1f, float pitch = 1f)
        {
            if (Instance != null) Instance.Play(name, volume, pitch, 0f);
        }

        /// <summary>A sound somewhere on the map, as loud as its distance from the followed player allows.</summary>
        public void At(string name, Vector3 position, float volume = 1f, float pitchJitter = 0.05f)
        {
            var pan = 0f;
            var listener = SpectatorController.Watching != null ? SpectatorController.Watching : PlayerAvatar.Local;
            if (listener != null)
            {
                var offset = position - listener.transform.position;
                offset.y = 0f;
                var distance = offset.magnitude;
                if (distance >= FarDistance) return;
                if (distance > NearDistance)
                {
                    var fall = 1f - (distance - NearDistance) / (FarDistance - NearDistance);
                    volume *= fall * fall;
                }
                // The camera never turns, so screen right is world +X.
                pan = Mathf.Clamp(offset.x / PanDistance, -1f, 1f) * MaxPan;
            }
            if (volume < 0.01f) return;
            var pitch = pitchJitter > 0f ? 1f + UnityEngine.Random.Range(-pitchJitter, pitchJitter) : 1f;
            Play(name, volume, pitch, pan);
        }

        private void Play(string name, float volume, float pitch, float pan)
        {
            var clip = Pick(name);
            if (clip == null) return;

            // A free voice, else the one that has been playing longest.
            AudioSource voice = null;
            for (var i = 0; i < Voices; i++)
            {
                var candidate = _voices[(_nextVoice + i) % Voices];
                if (candidate.isPlaying) continue;
                voice = candidate;
                _nextVoice = (_nextVoice + i + 1) % Voices;
                break;
            }
            if (voice == null)
            {
                voice = _voices[_nextVoice];
                _nextVoice = (_nextVoice + 1) % Voices;
            }

            voice.clip = clip;
            voice.volume = Mathf.Clamp01(volume);
            voice.pitch = pitch;
            voice.panStereo = pan;
            voice.Play();
        }

        private bool Has(string name) => Pick(name) != null;

        private AudioClip Pick(string name)
        {
            if (!_clips.TryGetValue(name, out var set))
            {
                var found = new List<AudioClip>();
                var first = Resources.Load<AudioClip>(Folder + name);
                if (first != null) found.Add(first);
                for (var i = 2; i <= 8 && found.Count > 0; i++)
                {
                    var more = Resources.Load<AudioClip>($"{Folder}{name}_{i}");
                    if (more == null) break;
                    found.Add(more);
                }
                set = found.ToArray();
                _clips[name] = set;
            }
            return set.Length == 0 ? null : set[UnityEngine.Random.Range(0, set.Length)];
        }

        public static void SetMuted(bool muted)
        {
            if (Muted == muted) return;
            Muted = muted;
            AudioListener.volume = muted ? 0f : Volume;
            PlayerPrefs.SetInt(MutedKey, muted ? 1 : 0);
            MutedChanged?.Invoke();
        }

        /// <summary>The volume of everything, 0–1 (the escape menu's slider). Saved in PlayerPrefs. Moving it up from silence also unmutes.</summary>
        public static float Volume { get; private set; } = 1f;

        public static void SetVolume(float volume)
        {
            volume = Mathf.Clamp01(volume);
            if (Mathf.Approximately(volume, Volume)) return;
            Volume = volume;
            PlayerPrefs.SetFloat(VolumeKey, volume);
            if (Muted && volume > 0f) SetMuted(false);
            else AudioListener.volume = Muted ? 0f : volume;
        }

        // ---- Every frame -------------------------------------------------------------------------

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.mKey.wasPressedThisFrame && !Typing()) SetMuted(!Muted);

            KeepAListener();

            var match = MatchState.Instance;
            if (match != null && !match.IsSpawned) match = null;
            var phase = match != null ? match.Phase : MatchPhase.Warmup;
            var me = PlayerAvatar.Local;
            if (me != null && !me.IsSpawned) me = null;
            var playing = me != null && me.InRound.Value && phase == MatchPhase.InMatch;
            if (playing) _played = true;

            // One track for the menu, the lobby and the match (Sahan's pick, 2026-11-13; Docs/CREDITS.md), turned
            // down under the fighting and silent under the results, after which it starts again on the menu.
            TickMusic(phase == MatchPhase.Results && _played ? null : "music",
                playing ? MatchMusicVolume : MenuMusicVolume);
            TickRattle(match, phase);
            TickCountdown(match, phase, me);
            TickZone(match, me, playing);
            TickHeal(me, playing);

            if (_stingerAt >= 0f && Time.unscaledTime >= _stingerAt)
            {
                _stingerAt = -1f;
                if (match != null && me != null && me.IsAlive.Value && match.TryGetRank(me, out _))
                {
                    var tier = match.TierOf(me);
                    Ui(tier == WeaponTier.Jackpot ? "tier_jackpot" : tier == WeaponTier.NearMiss ? "tier_nearmiss" : "tier_miss", 0.75f);
                }
            }

            if (_resultsAt >= 0f && Time.unscaledTime >= _resultsAt)
            {
                _resultsAt = -1f;
                if (_played && match != null)
                {
                    var won = me != null && match.WinnerObjectId.Value == me.NetworkObjectId;
                    Ui(won ? "victory" : "defeat", 0.85f);
                }
            }
        }

        private static bool Typing()
        {
            var selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.GetComponentInParent<TMP_InputField>() != null;
        }

        /// <summary>
        /// The scenes' cameras carry the listeners and are switched off and on as the menu and the
        /// match change places; for the moments when none is on, ours fills in. Two at once would
        /// make Unity complain every frame, so ours is only ever on alone.
        /// </summary>
        private void KeepAListener()
        {
            if (Time.unscaledTime < _listenerCheckAt) return;
            _listenerCheckAt = Time.unscaledTime + 0.5f;
            var other = false;
            foreach (var listener in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
            {
                if (listener == _ownListener || !listener.enabled) continue;
                other = true;
                break;
            }
            if (_ownListener.enabled == other) _ownListener.enabled = !other;
        }

        private void TickMusic(string wanted, float volume)
        {
            var step = Time.unscaledDeltaTime / MusicFade;
            if (_musicPlaying != wanted)
            {
                // Out first, then the new track from its start.
                _music.volume = Mathf.MoveTowards(_music.volume, 0f, step * 0.4f);
                if (_music.volume > 0.001f && _music.isPlaying) return;
                _music.Stop();
                _musicPlaying = wanted;
                var clip = wanted != null ? Pick(wanted) : null;
                _music.clip = clip;
                if (clip != null) _music.Play();
                return;
            }
            if (_music.clip != null) _music.volume = Mathf.MoveTowards(_music.volume, volume, step * volume);
        }

        /// <summary>The die rattles through the warning before a roll, timed to end as it lands.</summary>
        private void TickRattle(MatchState match, MatchPhase phase)
        {
            if (match == null || phase != MatchPhase.InMatch || !match.InTelegraph) return;
            var left = match.SecondsToRoll;
            if (left < 0.1f || match.NextRollAt.Value == _rattleFor) return;
            _rattleFor = match.NextRollAt.Value;
            var clip = Pick("dice_rattle");
            if (clip == null) return;
            _rattle.clip = clip;
            _rattle.volume = 0.6f;
            _rattle.time = Mathf.Clamp(clip.length - left, 0f, Mathf.Max(0f, clip.length - 0.05f));
            _rattle.Play();
        }

        /// <summary>The lobby's countdown ticks through its last five seconds.</summary>
        private void TickCountdown(MatchState match, MatchPhase phase, PlayerAvatar me)
        {
            if (match == null || phase != MatchPhase.Countdown || me == null)
            {
                _lastTick = -1;
                return;
            }
            var second = Mathf.CeilToInt(match.SecondsLeft);
            if (second == _lastTick) return;
            _lastTick = second;
            if (second >= 1 && second <= 5) Ui("tick", 0.6f);
        }

        private void TickZone(MatchState match, PlayerAvatar me, bool playing)
        {
            if (!playing || !me.IsAlive.Value || !match.IsOutsideCircle(me.transform.position))
            {
                _zoneAt = 0f;
                return;
            }
            if (Time.unscaledTime < _zoneAt) return;
            _zoneAt = Time.unscaledTime + ZoneWarningEvery;
            Ui("zone_warning", 0.45f);
        }

        /// <summary>Health going up while alive in a match is the heal pad; nothing else gives health back.</summary>
        private void TickHeal(PlayerAvatar me, bool playing)
        {
            if (!playing)
            {
                _lastHealth = -1;
                return;
            }
            var health = me.Health.Value;
            var alive = me.IsAlive.Value;
            if (_lastHealth > 0 && _lastAlive && alive && health > _lastHealth) Ui("heal", 0.8f);
            _lastHealth = health;
            _lastAlive = alive;
        }

        // ---- Events ------------------------------------------------------------------------------

        private void OnSpawned(PlayerAvatar avatar)
        {
            Hook(avatar);
            // Somebody walked into the lobby (a batch arriving at once makes one sound).
            var match = MatchState.Instance;
            if (match == null || !match.IsSpawned || match.Phase != MatchPhase.Countdown) return;
            if (Time.unscaledTime - _lastJoin < 0.15f) return;
            _lastJoin = Time.unscaledTime;
            Ui("lobby_join", 0.45f);
        }

        private void OnDespawned(PlayerAvatar avatar)
        {
            if (!_hooks.TryGetValue(avatar, out var hooks)) return;
            avatar.Damaged -= hooks.Damaged;
            avatar.PowerUpChanged -= hooks.PowerUp;
            _hooks.Remove(avatar);
            _lastShot.Remove(avatar.NetworkObjectId);
        }

        private void Hook(PlayerAvatar avatar)
        {
            if (avatar == null || _hooks.ContainsKey(avatar)) return;
            var hooks = new Hooks
            {
                Damaged = amount => OnDamaged(avatar, amount),
                PowerUp = (previous, current) => OnPowerUp(avatar, previous, current),
            };
            avatar.Damaged += hooks.Damaged;
            avatar.PowerUpChanged += hooks.PowerUp;
            _hooks[avatar] = hooks;
        }

        private void OnFired(ProjectileShot shot)
        {
            if (shot.Weapon == null || shot.Shooter == null) return;
            // A shotgun's pellets arrive as one shot each, and a host can hear its own shot twice: one bang.
            var id = shot.Shooter.NetworkObjectId;
            var window = Mathf.Min(0.03f, shot.Weapon.FireInterval * 0.5f);
            if (_lastShot.TryGetValue(id, out var last) && Time.unscaledTime - last < window) return;
            _lastShot[id] = Time.unscaledTime;

            var rapid = shot.Weapon.FireInterval < 0.15f;
            At(FireName(shot.Weapon), shot.Origin, rapid ? 0.5f : 0.8f, 0.06f);
        }

        /// <summary>"fire_" + the weapon asset's name without "Weapon_", lower case; a swing for melee, the pistol for anything without its own.</summary>
        private string FireName(WeaponDefinition weapon)
        {
            if (_fireNames.TryGetValue(weapon, out var name)) return name;
            name = "fire_" + weapon.name.Replace("Weapon_", "").ToLowerInvariant();
            if (!Has(name)) name = weapon.Melee ? "swing" : "fire_pistol";
            _fireNames[weapon] = name;
            return name;
        }

        private void OnImpacted(ProjectileImpact impact)
        {
            var weapon = impact.Weapon;
            if (weapon == null) return;
            if (weapon.SplashRadius > 0f) At("explosion", impact.Point, 1f, 0.08f);
            else if (impact.HitPlayer)
            {
                var name = !weapon.Melee ? "hit_body" : weapon.name.Contains("Pan") ? "pan_hit" : "melee_hit";
                At(name, impact.Point, 0.8f, 0.08f);
            }
            else if (!weapon.Melee) At("hit_wall", impact.Point, 0.35f, 0.12f);

            // Your own shot landed on somebody.
            if (impact.HitPlayer && impact.Shooter != null && impact.Shooter == PlayerAvatar.Local) Ui("hitmarker", 0.55f);
        }

        private void OnDamaged(PlayerAvatar avatar, int amount)
        {
            if (avatar != PlayerAvatar.Local) return;
            // The circle's steady drain has its own warning; this is for being hit.
            var match = MatchState.Instance;
            if (match != null && match.IsSpawned && match.Config != null && amount <= match.Config.CircleDamagePerSecond
                && match.IsOutsideCircle(avatar.transform.position)) return;
            if (Time.unscaledTime - _lastHurt < 0.1f) return;
            _lastHurt = Time.unscaledTime;
            Ui("hurt", 0.7f);
        }

        private void OnKilled(PlayerAvatar victim, PlayerAvatar killer)
        {
            if (victim == null) return;
            if (victim == PlayerAvatar.Local) Ui("death", 0.9f);
            else
            {
                At("death", victim.transform.position, 0.6f, 0.1f);
                if (killer != null && killer == PlayerAvatar.Local) Ui("kill", 0.8f);
            }
        }

        private void OnPowerUp(PlayerAvatar avatar, PowerUpKind previous, PowerUpKind current)
        {
            var mine = avatar == PlayerAvatar.Local;
            if (current != PowerUpKind.None)
            {
                if (mine) Ui("powerup", 0.8f);
                else At("powerup", avatar.transform.position, 0.5f);
                return;
            }

            // A shield that went because it was shot away, not because the roll took every power-up back.
            if (previous != PowerUpKind.Shield || !avatar.IsAlive.Value) return;
            var match = MatchState.Instance;
            if (match == null || !match.IsSpawned || match.Phase != MatchPhase.InMatch) return;
            var toRoll = match.SecondsToRoll;
            var interval = match.Config != null ? match.Config.RollIntervalSeconds : 25f;
            if (match.RollPending && (toRoll < 0.3f || toRoll > interval - 1f)) return;
            if (mine) Ui("shield_break", 0.8f);
            else At("shield_break", avatar.transform.position, 0.7f);
        }

        private void OnCash(PlayerAvatar avatar, int amount, CashSource source)
        {
            if (avatar == null || amount <= 0) return;
            var mine = avatar == PlayerAvatar.Local;
            var position = avatar.transform.position;
            switch (source)
            {
                case CashSource.Chest:
                    if (mine) { Ui("chest_open", 0.8f); Ui("cash", 0.8f); }
                    else At("chest_open", position, 0.6f);
                    break;
                case CashSource.JackpotChest:
                    if (mine) { Ui("chest_open", 0.8f); Ui("cash_jackpot", 0.9f); }
                    else At("cash", position, 0.6f);
                    break;
                case CashSource.Pile:
                    if (mine) Ui("cash", 0.8f);
                    else At("cash", position, 0.4f);
                    break;
            }
        }

        private void OnRolled(int face)
        {
            _rattle.Stop();
            var match = MatchState.Instance;
            if (match == null || match.Phase != MatchPhase.InMatch) return;
            Ui("dice_land", 0.8f);
            _stingerAt = Time.unscaledTime + StingerDelay;
        }

        private void OnPhaseChanged(MatchPhase previous, MatchPhase current)
        {
            switch (current)
            {
                case MatchPhase.InMatch:
                    // No sound for the match starting (Sahan removed the war horn, 2026-11-13).
                    _played = false;
                    break;
                case MatchPhase.Results:
                    _rattle.Stop();
                    _stingerAt = -1f;
                    _resultsAt = Time.unscaledTime + ResultsDelay;
                    break;
                default:
                    _played = false;
                    break;
            }
        }
    }
}
