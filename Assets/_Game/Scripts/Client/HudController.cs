using System.Collections.Generic;
using Game.Shared;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace Game.Client
{
    /// <summary>
    /// Drives the uGUI HUD prefab (Resources/UI_HUD, TECHNICAL_DESIGN.md §9.3) from replicated
    /// state only: <see cref="MatchState"/>, the local or spectated <see cref="PlayerAvatar"/> and
    /// kill events. The prefab holds no scripts; children are found by the names
    /// Game.Editor.HudSetup gives them, so it can be restyled as long as the names stay.
    ///
    /// Elements: Stats (alive, clock, zone) top-left (the map is <see cref="MapOverlay"/>, on Tab), KillFeed top-right, Player
    /// (lucky number, health) bottom-left, Spectate bottom-centre, Weapon (icon, ammo) and Roll
    /// (a 3D die showing the last roll inside a ring that empties toward the next one)
    /// bottom-right, plus the centre and warning texts and the carried cash over the Player
    /// panel. The HUD does not show tiers.
    /// </summary>
    public sealed class HudController : MonoBehaviour
    {
        private const string PrefabName = "UI_HUD";
        private const float FeedSeconds = 6f;
        private const float PunchSeconds = 0.35f;
        /// <summary>How long the die tumbles before it lies still on the roll, and through how many degrees.</summary>
        private const float TumbleSeconds = 1.0f;
        private const float TumbleDegrees = 1260f;

        // ---- Palette (matches Game.Editor.HudSetup) ----------------------------------------------
        private static readonly Color Yellow = new Color32(0xF5, 0xC6, 0x3D, 0xFF);
        private static readonly Color Green = new Color32(0x4C, 0xD1, 0x37, 0xFF);
        private static readonly Color Red = new Color32(0xE2, 0x4B, 0x41, 0xFF);

        private struct FeedEntry
        {
            public string Killer, Victim;
            public Sprite Icon;
            public float Time;
        }

        private struct FeedRow
        {
            public GameObject Root;
            public TMP_Text Killer, Victim;
            public Image Icon;
        }

        private GameObject _hud;
        // Stats
        private TMP_Text _aliveText, _timeValue, _zoneText;
        private Image _zoneIcon;
        // Player and weapon
        private TMP_Text _badgeNumber, _nameText, _healthText, _weaponName, _ammoValue, _ammoMax;
        private Image _healthFillImage, _weaponIcon;
        private RectTransform _healthFill, _ammoFill, _weaponRect;
        // Roll
        private RectTransform _dieRect;
        private DieGraphic _die;
        private Quaternion _tumbleFrom = Quaternion.identity;
        private Vector3 _tumbleAxis = Vector3.right;
        private Image _rollRing;
        private TMP_Text _rollValue;
        // The held power-up: made here from the weapon's name, not in the prefab.
        private TMP_Text _powerUpText;
        private PlayerAvatar _powerUpOwner;
        private PowerUpKind _powerUpShown;
        private float _powerUpChangedAt = -10f;
        // Cash (GAME_DESIGN.md §4.6): made here from the player's name, not in the prefab. The chest prompt is LootView's.
        private TMP_Text _cashText;
        private PlayerAvatar _cashOwner;
        private int _cashShown;
        private float _cashChangedAt = -10f;
        // Messages
        private GameObject _spectate;
        private TMP_Text _center, _warning, _spectateTitle, _spectateSub;
        private readonly List<FeedRow> _feedRows = new();
        private readonly List<FeedEntry> _feed = new();

        private string _killedBy;
        private float _rolledAt = -10f;
        // Length of the wait for the next roll, measured when the server announces it.
        private bool _rollSeen;
        private double _nextRollSeen;
        private float _rollWindow = 25f;
        private float _weaponChangedAt = -10f;
        // Ammo the shown player's weapon came with, remembered per (player, weapon serial).
        private PlayerAvatar _ammoOwner;
        private int _ammoSerial = -1, _ammoFull;

        private void Start()
        {
            var prefab = Resources.Load<GameObject>(PrefabName);
            if (prefab == null)
            {
                Debug.LogError($"[Client] HUD prefab Resources/{PrefabName} missing; run Lucky Number → Setup → Create HUD Prefabs.");
                enabled = false;
                return;
            }

            _hud = Instantiate(prefab, transform);

            _aliveText = Find<TMP_Text>("Stats/AliveText");
            _timeValue = Find<TMP_Text>("Stats/TimeValue");
            _zoneText = Find<TMP_Text>("Stats/ZoneText");
            _zoneIcon = Find<Image>("Stats/ZoneIcon");

            _badgeNumber = Find<TMP_Text>("Player/Badge/Number");
            _nameText = Find<TMP_Text>("Player/NameText");
            _healthFill = Find<RectTransform>("Player/HealthBack/HealthFill");
            _healthFillImage = Find<Image>("Player/HealthBack/HealthFill");
            _healthText = Find<TMP_Text>("Player/HealthText");

            _weaponRect = Find<RectTransform>("Weapon");
            _weaponIcon = Find<Image>("Weapon/Icon");
            _weaponName = Find<TMP_Text>("Weapon/WeaponName");
            _ammoFill = Find<RectTransform>("Weapon/AmmoBack/AmmoFill");
            _ammoValue = Find<TMP_Text>("Weapon/AmmoValue");
            _ammoMax = Find<TMP_Text>("Weapon/AmmoMax");

            _dieRect = Find<RectTransform>("Roll/Die");
            // The prefab holds no game scripts: the component that draws the die is added here.
            if (_dieRect != null)
            {
                _die = _dieRect.gameObject.AddComponent<DieGraphic>();
                _die.Rotation = DieGraphic.Rest(1);
            }
            _rollRing = Find<Image>("Roll/Ring");
            _rollValue = Find<TMP_Text>("Roll/RollValue");

            // A HUD prefab from before the map moved to Tab still has the corner minimap in it.
            var oldMinimap = _hud.transform.Find("Minimap");
            if (oldMinimap != null) oldMinimap.gameObject.SetActive(false);
            if (_weaponName != null) _hud.AddComponent<MapOverlay>().Init((RectTransform)_hud.transform, _weaponName);

            BuildPowerUpElements();

            _spectate = _hud.transform.Find("Spectate")?.gameObject;
            _spectateTitle = Find<TMP_Text>("Spectate/Title");
            _spectateSub = Find<TMP_Text>("Spectate/Sub");
            _center = Find<TMP_Text>("CenterText");
            _warning = Find<TMP_Text>("WarningText");
            BuildCashElements();
            for (var i = 0; i < 5; i++)
            {
                var row = _hud.transform.Find($"KillFeed/Row{i}");
                if (row == null) continue;
                _feedRows.Add(new FeedRow
                {
                    Root = row.gameObject,
                    Killer = row.Find("Killer")?.GetComponent<TMP_Text>(),
                    Victim = row.Find("Victim")?.GetComponent<TMP_Text>(),
                    Icon = row.Find("Icon")?.GetComponent<Image>(),
                });
            }
            _hud.SetActive(false);
        }

        private void OnEnable()
        {
            PlayerAvatar.Killed += OnKilled;
            MatchState.Rolled += OnRolled;
        }

        private void OnDisable()
        {
            PlayerAvatar.Killed -= OnKilled;
            MatchState.Rolled -= OnRolled;
        }

        private T Find<T>(string path) where T : Component
        {
            var t = _hud.transform.Find(path);
            if (t == null)
            {
                Debug.LogWarning($"[Client] HUD element '{path}' not found; was it renamed? (Lucky Number → Setup → Rebuild HUD Prefabs)");
                return null;
            }
            return t.GetComponent<T>();
        }

        private void OnKilled(PlayerAvatar victim, PlayerAvatar killer)
        {
            // No killer means the circle did it (the only damage without an attacker). The icon
            // is the weapon the killer holds as the news arrives; the weapon that fired is not sent.
            var killerName = killer != null ? killer.DisplayName : "Zone";
            var weapon = killer != null ? killer.Weapon : null;
            _feed.Add(new FeedEntry
            {
                Killer = killerName,
                Victim = victim.DisplayName,
                Icon = weapon != null ? weapon.Icon : null,
                Time = Time.time,
            });
            if (_feed.Count > _feedRows.Count) _feed.RemoveAt(0);
            if (victim == PlayerAvatar.Local) _killedBy = killer == victim ? "yourself" : killer != null ? killerName : "the zone";
        }

        private void OnRolled(int face)
        {
            _rolledAt = Time.time;
            if (_die != null) _tumbleFrom = _die.Rotation;
            _tumbleAxis = Random.onUnitSphere;
        }

        private void Update()
        {
            if (_hud == null) return;
            var nm = NetworkManager.Singleton;
            var connected = nm != null && nm.IsListening && (nm.IsServer || nm.IsConnectedClient);
            // The lobby (menu street) has its own panel; the HUD is for the match.
            // And it steps aside for the card that sums up your match (MatchResultCard).
            var show = connected && !LobbyController.Showing && !MatchResultCard.Open;
            if (_hud.activeSelf != show) _hud.SetActive(show);
            if (!show) return;

            var match = MatchState.Instance;
            var me = PlayerAvatar.Local;
            var phase = match != null ? match.Phase : MatchPhase.Warmup;
            // While spectating, the luck strip and the bottom panels describe the player being watched.
            var shown = SpectatorController.Watching != null ? SpectatorController.Watching : me;

            DrawStats(match, phase);
            DrawRoll(match, phase, shown, nm);
            DrawPlayer(shown);
            DrawWeapon(shown);
            DrawPowerUp(shown);
            DrawCash(match, phase, shown, me);
            DrawFeed();
            DrawSpectate(me);
            Set(_center, CenterLine(match, phase, me, nm));
            Set(_warning, WarningLine(match, phase, me));
        }

        // ---- Stats ---------------------------------------------------------------------------------

        private void DrawStats(MatchState match, MatchPhase phase)
        {
            var inMatch = phase == MatchPhase.InMatch || phase == MatchPhase.Results;
            Set(_aliveText, inMatch
                ? $"<b>{match.AliveCount.Value}</b> <color=#E3E8EF>/ {match.ParticipantCount.Value}</color>  <cspace=0.08em>ALIVE</cspace>"
                : $"<b>{PlayerAvatar.All.Count}</b>  <cspace=0.08em>IN LOBBY</cspace>");
            Set(_timeValue, phase == MatchPhase.Warmup || match == null ? "--:--" : Clock(match.SecondsLeft));

            var zone = "Zone opens with the match";
            var zoneColor = Color.white;
            if (match != null && phase == MatchPhase.InMatch && match.CircleActive)
            {
                var circle = match.Circle;
                var seconds = Mathf.CeilToInt(circle.SecondsLeft);
                if (circle.Finished) { zone = "<color=#E24B41>Zone closed</color>"; zoneColor = Red; }
                else if (circle.Shrinking) { zone = $"<color=#E24B41>Zone closing</color>  <color=#F5C63D><b>{seconds}s</b></color>"; zoneColor = Red; }
                else { zone = $"Zone closes  <color=#F5C63D><b>{seconds}s</b></color>"; zoneColor = Yellow; }
            }
            Set(_zoneText, zone);
            if (_zoneIcon != null) _zoneIcon.color = zoneColor;
        }

        // ---- The roll: a die inside a countdown ring -----------------------------------------------

        private void DrawRoll(MatchState match, MatchPhase phase, PlayerAvatar shown, NetworkManager nm)
        {
            if (match == null) { _rollSeen = false; return; }
            var inRound = shown != null && shown.InRound.Value;
            var roll = inRound || phase == MatchPhase.Results ? match.CurrentRoll.Value : (byte)0;
            var pending = inRound && phase == MatchPhase.InMatch && match.RollPending;
            var telegraph = pending && match.InTelegraph;

            // How long this wait is in all: the time left at the moment the server set the next
            // roll. Someone who arrives in the middle of a wait falls back on the configured interval.
            var next = match.NextRollAt.Value;
            if (!_rollSeen)
            {
                _rollSeen = true;
                _nextRollSeen = next;
                if (match.Config != null) _rollWindow = match.Config.RollIntervalSeconds;
            }
            else if (next != _nextRollSeen)
            {
                _nextRollSeen = next;
                if (next > 0) _rollWindow = Mathf.Max(1f, (float)(next - nm.ServerTime.Time));
            }

            // The ring is what is left of the wait: full after a roll, empty as the next one lands.
            if (_rollRing != null)
            {
                _rollRing.fillAmount = pending ? Mathf.Clamp01(match.SecondsToRoll / _rollWindow) : 0f;
                _rollRing.color = telegraph ? Red : Yellow;
            }
            Set(_rollValue, pending ? $"{Mathf.CeilToInt(match.SecondsToRoll)}s" : "");
            if (_rollValue != null) _rollValue.color = telegraph ? Red : Color.white;

            // The die comes to rest with the rolled number flat toward the player. When a roll
            // lands it spins down out of a tumble; through the warning it rattles.
            var sinceRoll = Time.time - _rolledAt;
            var tumbling = roll != 0 && sinceRoll >= 0f && sinceRoll < TumbleSeconds;
            var rest = DieGraphic.Rest(roll != 0 ? roll : 1);
            var rotation = rest;
            var scale = 1f;
            if (tumbling)
            {
                var t = sinceRoll / TumbleSeconds;
                var left = 1f - t;
                var spin = rest * Quaternion.AngleAxis(left * left * left * TumbleDegrees, _tumbleAxis);
                // Leave the old face smoothly, then follow the spin down onto the new one.
                rotation = Quaternion.Slerp(_tumbleFrom, spin, Mathf.SmoothStep(0f, 1f, t / 0.2f));
                scale += 0.16f * Mathf.Sin(t * Mathf.PI);
            }
            else
            {
                scale += 0.14f * Punch(_rolledAt + TumbleSeconds);
                if (telegraph)
                {
                    var urgency = 1f - Mathf.Clamp01(match.SecondsToRoll / Mathf.Max(0.1f, match.TelegraphSeconds));
                    var swing = 5f + 13f * urgency;
                    rotation = rest * Quaternion.Euler(Mathf.Sin(Time.time * 31f) * swing, Mathf.Sin(Time.time * 23f + 1f) * swing, Mathf.Sin(Time.time * 17f) * swing * 0.5f);
                }
            }
            if (_die != null)
            {
                _die.Rotation = rotation;
                // No roll yet: the die waits, dimmed.
                _die.Alpha = roll != 0 ? 1f : 0.4f;
            }
            if (_dieRect != null) _dieRect.localScale = Vector3.one * scale;
        }

        /// <summary>1 at the moment given, easing to 0 over <see cref="PunchSeconds"/>.</summary>
        private static float Punch(float since)
        {
            var t = (Time.time - since) / PunchSeconds;
            return t < 0f || t >= 1f ? 0f : (1f - t) * (1f - t);
        }

        // ---- Player and weapon panels ------------------------------------------------------------

        private void DrawPlayer(PlayerAvatar shown)
        {
            if (shown == null) return;
            var lucky = shown.LuckyNumber.Value;
            Set(_badgeNumber, lucky == 0 ? "?" : lucky.ToString());
            Set(_nameText, shown.DisplayName.ToUpperInvariant());

            var hp = Mathf.Max(0, shown.Health.Value);
            Set(_healthText, $"{hp} <color=#C9D1DC>/ {PlayerAvatar.MaxHealth}</color>");
            if (_healthFill != null)
            {
                var max = _healthFill.anchorMax;
                max.x = Mathf.Clamp01(hp / (float)PlayerAvatar.MaxHealth);
                _healthFill.anchorMax = max;
            }
            if (_healthFillImage != null) _healthFillImage.color = hp <= 30 ? Red : Green;
        }

        private void DrawWeapon(PlayerAvatar shown)
        {
            if (shown == null) return;
            var weapon = shown.Weapon;
            Set(_weaponName, weapon != null ? weapon.DisplayName.ToUpperInvariant() : "–");

            if (_weaponIcon != null)
            {
                var icon = weapon != null ? weapon.Icon : null;
                if (_weaponIcon.sprite != icon) _weaponIcon.sprite = icon;
                if (_weaponIcon.enabled != (icon != null)) _weaponIcon.enabled = icon != null;
            }

            // "4 / 8": what is left of what the weapon came with.
            if (_ammoOwner != shown || _ammoSerial != shown.WeaponSerial.Value)
            {
                // A new weapon in the same hands makes the panel jump; switching who is watched does not.
                if (_ammoOwner == shown) _weaponChangedAt = Time.time;
                _ammoOwner = shown;
                _ammoSerial = shown.WeaponSerial.Value;
                _ammoFull = shown.Ammo.Value;
            }
            var ammo = shown.AmmoShown;
            var limited = weapon != null && !weapon.Melee && ammo >= 0;
            var full = Mathf.Max(_ammoFull, ammo, 1);
            var low = limited && ammo <= Mathf.Max(1, _ammoFull / 5);
            Set(_ammoValue, limited ? ammo.ToString() : "");
            Set(_ammoMax, limited ? $"/ {full}" : "");
            if (_ammoValue != null) _ammoValue.color = low ? Red : Color.white;
            if (_ammoFill != null)
            {
                var max = _ammoFill.anchorMax;
                max.x = limited ? Mathf.Clamp01(ammo / (float)full) : 1f;
                _ammoFill.anchorMax = max;
            }
            if (_weaponRect != null) _weaponRect.localScale = Vector3.one * (1f + 0.14f * Punch(_weaponChangedAt));
        }

        // ---- Power-ups -------------------------------------------------------------------------

        /// <summary>The power-up line above the weapon's name, copied from it so they share a look.</summary>
        private void BuildPowerUpElements()
        {
            if (_weaponName != null)
            {
                _powerUpText = Instantiate(_weaponName, _weaponName.transform.parent);
                _powerUpText.name = "PowerUpText";
                _powerUpText.rectTransform.anchoredPosition = _weaponName.rectTransform.anchoredPosition + new Vector2(0f, 44f);
                _powerUpText.rectTransform.sizeDelta = new Vector2(300f, 30f);
                _powerUpText.fontStyle = FontStyles.Bold;
                _powerUpText.text = "";
            }
        }

        private void DrawPowerUp(PlayerAvatar shown)
        {
            if (_powerUpText == null) return;
            var kind = shown != null && shown.IsAlive.Value ? shown.Power : PowerUpKind.None;
            if (_powerUpOwner != shown || _powerUpShown != kind)
            {
                // Collecting one makes the line jump; switching who is watched does not.
                if (_powerUpOwner == shown && kind != PowerUpKind.None) _powerUpChangedAt = Time.time;
                _powerUpOwner = shown;
                _powerUpShown = kind;
            }

            if (kind == PowerUpKind.None) { Set(_powerUpText, ""); return; }
            var line = kind == PowerUpKind.Shield ? $"{PowerUps.Name(kind)} {shown.Shield.Value}" : PowerUps.Name(kind);
            Set(_powerUpText, line);
            _powerUpText.color = PowerUps.Color(kind);
            _powerUpText.rectTransform.localScale = Vector3.one * (1f + 0.25f * Punch(_powerUpChangedAt));
        }

        // ---- Cash -------------------------------------------------------------------------------

        /// <summary>The carried cash over the player panel.</summary>
        private void BuildCashElements()
        {
            if (_nameText != null)
            {
                _cashText = Instantiate(_nameText, _nameText.transform.parent);
                _cashText.name = "CashText";
                _cashText.rectTransform.anchoredPosition = _nameText.rectTransform.anchoredPosition + new Vector2(0f, 50f);
                _cashText.color = Yellow;
                _cashText.text = "";
            }
        }

        private void DrawCash(MatchState match, MatchPhase phase, PlayerAvatar shown, PlayerAvatar me)
        {
            // Always your own cash, also while you watch somebody else: what you carry, and once
            // you are out (or the match is over) what you banked. It showed the watched player's
            // before, which read as if a dead player still had cash (Sahan, 2026-11-13).
            var inRound = me != null && me.InRound.Value && (phase == MatchPhase.InMatch || phase == MatchPhase.Results);
            var carrying = inRound && me.IsAlive.Value && phase == MatchPhase.InMatch;
            var cash = !inRound ? 0 : carrying ? me.Money.Value : me.Banked.Value;
            if (_cashOwner != me || _cashShown != cash)
            {
                if (_cashOwner == me) _cashChangedAt = Time.time;
                _cashOwner = me;
                _cashShown = cash;
            }
            if (_cashText != null)
            {
                Set(_cashText, !inRound ? "" : carrying ? $"${cash}" : $"<size=70%>YOU BANKED</size>  ${cash}");
                _cashText.rectTransform.localScale = Vector3.one * (1f + 0.25f * Punch(_cashChangedAt));
            }
        }

        // ---- Messages ----------------------------------------------------------------------------

        private static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);

        /// <summary>You are outside the wall and losing health: say so, loudly.</summary>
        private static string WarningLine(MatchState match, MatchPhase phase, PlayerAvatar me)
        {
            if (match == null || me == null || phase != MatchPhase.InMatch) return "";
            if (!me.InRound.Value || !me.IsAlive.Value || !match.IsOutsideCircle(me.transform.position)) return "";
            var alpha = Mathf.RoundToInt(Mathf.Lerp(140f, 255f, Mathf.Abs(Mathf.Sin(Time.time * 6f))));
            return $"<color=#FF3B30{alpha:X2}>OUTSIDE THE ZONE</color>";
        }

        /// <summary>
        /// Who won, and nothing else (Sahan, 2026-11-13): the luckiest / unluckiest lines are gone,
        /// and your own placement and gold are on the result card (<see cref="MatchResultCard"/>).
        /// </summary>
        private static string ResultsLine(MatchState match) => $"{match.WinnerName} wins!";

        private string CenterLine(MatchState match, MatchPhase phase, PlayerAvatar me, NetworkManager nm)
        {
            if (match != null && phase == MatchPhase.Results) return ResultsLine(match);
            if (me == null || match == null) return "";

            if (!me.IsAlive.Value)
            {
                if (me.InRound.Value)
                {
                    // Once the camera has moved on to someone, the line at the bottom says who.
                    return SpectatorController.Watching != null ? "" : $"Eliminated by {_killedBy ?? "?"}";
                }
                var left = Mathf.Max(0f, (float)(me.RespawnAt.Value - nm.ServerTime.Time));
                return $"Eliminated by {_killedBy ?? "?"}\n<size=60%>back in the pen in {left:0.0} s</size>";
            }

            // Everyone else is out but the match runs on: the cash on the ground is yours to collect.
            if (phase == MatchPhase.InMatch && me.InRound.Value && match.AliveCount.Value <= 1 && match.AnyPile)
                return $"<size=55%>Last one standing\n<color=#{Hex(Yellow)}>collect the cash</color>  {Mathf.CeilToInt(match.SecondsLeft)}s</size>";

            if (phase == MatchPhase.Countdown && match.SecondsLeft <= 3f) return Mathf.CeilToInt(match.SecondsLeft).ToString();
            if (phase == MatchPhase.InMatch && !me.InRound.Value) return "<size=55%>Match in progress\nyou join the next round</size>";
            return "";
        }

        private static string Clock(float seconds)
        {
            var s = Mathf.CeilToInt(seconds);
            return $"{s / 60:00}:{s % 60:00}";
        }

        /// <summary>Bottom centre, once you are out and the camera follows someone else.</summary>
        private void DrawSpectate(PlayerAvatar me)
        {
            if (_spectate == null) return;
            var watching = SpectatorController.Watching;
            var show = watching != null && me != null && !me.IsAlive.Value && me.InRound.Value;
            if (_spectate.activeSelf != show) _spectate.SetActive(show);
            if (!show) return;
            Set(_spectateTitle, $"SPECTATING  {watching.DisplayName.ToUpperInvariant()}");
            Set(_spectateSub, $"Eliminated by {_killedBy ?? "?"}   •   You banked ${me.Banked.Value}   •   Click to switch");
        }

        private void DrawFeed()
        {
            var row = 0;
            for (var i = _feed.Count - 1; i >= 0 && row < _feedRows.Count; i--)
            {
                if (Time.time - _feed[i].Time > FeedSeconds) continue;
                var target = _feedRows[row];
                if (!target.Root.activeSelf) target.Root.SetActive(true);
                Set(target.Killer, _feed[i].Killer);
                Set(target.Victim, _feed[i].Victim);
                if (target.Icon != null)
                {
                    // No weapon (the zone): the zone marker stands in.
                    var icon = _feed[i].Icon != null ? _feed[i].Icon : _zoneIcon != null ? _zoneIcon.sprite : null;
                    if (target.Icon.sprite != icon) target.Icon.sprite = icon;
                }
                row++;
            }
            for (; row < _feedRows.Count; row++)
                if (_feedRows[row].Root.activeSelf) _feedRows[row].Root.SetActive(false);
        }

        private static void Set(TMP_Text label, string value)
        {
            if (label != null && label.text != value) label.text = value;
        }
    }
}
