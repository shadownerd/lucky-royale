# Lucky Number — Technical Design Document

Companion to [GAME_DESIGN.md](GAME_DESIGN.md). This document is the contract every agent
and contributor works against. Decisions here were agreed on 2026-11-07; items marked
**VERIFY EARLY** are known risks that must be proven in the first milestone.

---

## 1. Architecture in one paragraph

A single **dedicated, server-authoritative** Unity build runs forever on a small VPS and
hosts one 12-slot match at a time, looping rounds. **WebGL clients** served from itch.io
connect to it over **secure WebSockets** through a Caddy reverse proxy on
`play.sahanrandula.com`. Netcode for GameObjects (NGO) replicates state. Bots run on the
server as ordinary player prefabs. Server-only code lives in its own assembly and is
compiled out of every client build.

```
 Browser (WebGL, itch.io HTTPS)
     │  wss://play.sahanrandula.com:443
     ▼
 Caddy (TLS termination, Let's Encrypt)
     │  ws://localhost:7777
     ▼
 Unity Dedicated Server build (Linux, headless)   ← bots, dice, round loop, validation
```

## 2. Project facts

| Item                | Value                                                        |
|---------------------|--------------------------------------------------------------|
| Unity version       | **6000.6.7f1** (Unity 6.6) — do not upgrade during the jam    |
| Render pipeline     | URP 17.6 (already configured, PC_RPAsset / Mobile_RPAsset)   |
| Input               | Input System 1.20 (`Assets/InputSystem_Actions.inputactions`) |
| UI                  | uGUI 2.6 is present; UI Toolkit also available. Decide per 9.3 |
| Scripting backend   | IL2CPP (forced on WebGL; use it for the server build too)     |
| Project path        | `(project root)`                          |
| Version control     | Local git repository, no remote yet. Unity `.gitignore` in place. |

### 2.1 Packages to add

| Package                              | Why                                                   |
|--------------------------------------|-------------------------------------------------------|
| `com.unity.netcode.gameobjects`      | Replication, RPCs, NetworkVariables                   |
| `com.unity.transport`                | Pulled in by NGO; WebSocket mode for WebGL            |
| `com.unity.multiplayer.playmode`     | Virtual players in the editor (no builds to test 2–4 clients) |
| `com.unity.multiplayer.tools`        | Network profiler, runtime net stats (dev only)        |
| `com.unity.dedicated-server`         | Content selection / stripping for the server target   |
| `com.unity.toolchain.macos-arm64-linux` + `com.unity.sdk.linux-x86_64` (+ `com.unity.sysroot.base`) | IL2CPP cross-compile toolchain and Linux sysroot for building the Linux server on the Apple Silicon Mac. **The editor adds these itself** on the first Linux build; do not add the legacy `com.unity.toolchain.macos-arm64-linux-x86_64` / `com.unity.sysroot` packages, they duplicate the same GUIDs and break compilation. |
| `com.unity.ai.navigation`            | NavMesh for bots                                      |
| Synty packs (Asset Store, owned)     | Characters, props, environment                        |
| `com.unity.shadergraph`              | Needed by the Synty Palm City materials (shader graphs) used on the main menu (§9.4) |

Editor modules required: **WebGL Build Support** and **Linux Dedicated Server Build
Support** (install with `unity install-modules`).

### 2.2 Folder layout

```
Assets/_Game/
  Scripts/
    Shared/     Game.Shared.asmdef   (no define constraint)
    Client/     Game.Client.asmdef   (define constraint: !UNITY_SERVER)
    Server/     Game.Server.asmdef   (define constraint: UNITY_SERVER)
    Editor/     Game.Editor.asmdef   (editor only; build scripts, tooling)
  Data/         ScriptableObjects: weapons, tier pools, match config
  Prefabs/      Player, Bot (same prefab, see 5.3), weapons, projectiles, props
  Scenes/       Menu.unity (main menu and lobby backdrop, §9.4, §9.4a) and Main.unity (pen + arena)
  Art/          Models, Materials, Shaders, VFX, Textures, Audio
  UI/           HUD prefabs / UXML
Docs/           This folder. Not imported by Unity.
Builds/         Output of `unity build` (git-ignored)
Server/         Caddyfile, systemd unit, deploy script
```

## 3. Assembly split and conditional compilation

The point of the split is architecture discipline, not anti-cheat (the user has explicitly
deprioritised cheating). Rules:

- **Game.Shared** holds every `NetworkBehaviour`, every RPC *declaration*, every
  `NetworkVariable`, all ScriptableObject types, the tier function, weapon definitions,
  and enums. Both builds compile it, so NGO's message hashes match.
- **Game.Server** (only compiled when `UNITY_SERVER` is defined, i.e. the Dedicated Server
  build target) holds: round state machine, dice roller, weapon assignment, bot AI,
  circle controller, hit/damage resolution, spawn logic.
- **Game.Client** (compiled when `UNITY_SERVER` is *not* defined) holds: camera, input,
  HUD (with the roll die, §9.3), VFX/audio reactions to replicated state, local prediction
  cosmetics.
- **Guard bodies, not declarations.** An RPC lives in Shared; its body forwards into
  Server behind `#if UNITY_SERVER`. Example:

```csharp
// Game.Shared
[Rpc(SendTo.Server)]
public void FireRpc(Vector3 origin, Vector3 dir, ulong hitNetId, RpcParams p = default)
{
#if UNITY_SERVER
    ServerCombat.ResolveShot(this, origin, dir, hitNetId, p.Receive.SenderClientId);
#endif
}
```

- The Dedicated Server build target defines `UNITY_SERVER` automatically. Never define it
  by hand in Player Settings.
- **Reference direction (M0 implementation note).** Server and Client reference Shared;
  Shared references neither, so Shared code cannot call `ServerCombat.ResolveShot` directly
  as in the example above. Two patterns are used instead: (a) role assemblies register
  themselves from code with `[RuntimeInitializeOnLoadMethod]` (`ServerBootstrap`,
  `ClientBootstrap`) and subscribe to events/NetworkVariables declared in Shared, so no
  role-specific component is ever placed in a scene or prefab; (b) where Shared must hand
  off (an RPC body), it raises a static event or delegate hook declared in Shared that the
  Server assembly assigns at startup. Both keep NGO message hashes identical across builds.
- Nothing in Server may reference rendering, audio or input APIs. Nothing in Client may
  own gameplay state.

## 4. Networking model

### 4.1 Authority

| Thing                      | Authority                     | Mechanism                                |
|----------------------------|-------------------------------|------------------------------------------|
| Player position / rotation | **Owner (client)**            | `ClientNetworkTransform` (owner-authoritative). Server does not clamp — accepted trade-off. |
| Bot position               | Server                        | `NetworkTransform`                       |
| Health, alive state        | Server                        | `NetworkVariable<int>`, `NetworkVariable<bool>` |
| Current weapon + ammo      | Server                        | `NetworkVariable<WeaponState>` per player |
| Lucky number               | Server (set on client request)| RPC to server → `NetworkVariable<byte>`  |
| Die roll, next roll time   | Server                        | `MatchState.CurrentRoll` (byte), `RollSerial` (int), `NextRollAt` (double, server time). See §5.2 |
| Lucky number, weapon, ammo | Server                        | `PlayerAvatar.LuckyNumber` (byte), `WeaponId` (byte), `Ammo` (int), `WeaponSerial` (byte) |
| Match state, countdown     | Server                        | `NetworkVariable<MatchState>` + server time stamps |
| Circle centre/radius       | Server                        | NetworkVariables with target + end time, clients interpolate |
| Shots (all ranged weapons) | **Server-simulated projectiles, not NetworkObjects** | Owner sends `FireRpc(shotId, weaponId, origin, aimDir, fireTime)` and draws its projectile at once. Server validates, relays the launch to everyone, sweeps the closed-form path each frame and alone decides hits and damage. Decided 2026-11-08: projectiles everywhere, so shots can be dodged. See §5.4. |
| Bouncing projectiles (grenades), if ever needed | Server | The one case for a networked `NetworkObject` per projectile. Not needed so far: the M3 grenade launcher and flare gun are lobbed projectiles that explode on first contact |

- **Never start the server inside a `RuntimeInitializeOnLoadMethod` callback.** NGO registers its
  NetworkVariable serializers from generated `[RuntimeInitializeOnLoadMethod]` methods in the same
  AfterSceneLoad phase, in undefined order. On 2026-11-08 the Linux build started inside that
  phase, spawned the in-scene `MatchState` first and `StartServer` threw "Serialization has not
  been generated" (first for an enum, then even for `byte`). `ServerBootstrap` now waits one frame.
  The editor never showed it because hosting starts from a button.
- Prefer built-in primitive types in `NetworkVariable<T>`: enums as `byte` behind a typed
  property, ids instead of strings. Anything custom must be checked in an IL2CPP build.

### 4.2 Transport

- Unity Transport in **WebSocket mode** on both ends.
- Server listens on **plain `ws://0.0.0.0:7777`** inside the VPS. TLS is Caddy's job.
- Client connects to `play.sahanrandula.com` port 443 with encryption enabled so the
  browser opens `wss://`.
- **VERIFY EARLY:** confirm that the WebGL client can connect to the Caddy endpoint *by
  hostname* and that certificate validation passes. NGO's `UnityTransport` connection data
  has historically expected IP addresses; if the hostname path fails, the fallbacks are
  (a) a thin custom WebSocket transport that takes a URL, or (b) Unity Relay with the server
  acting as Relay host. Prove this in Milestone 0 before writing gameplay.
- **Verified 2026-11-07:** WebGL connects to `wss://play.sahanrandula.com:443` by hostname
  with the stock UnityTransport (no custom transport, no Relay). One wrinkle: desktop clients
  (editor, standalone) send the resolved IP as the HTTP `Host` header, so the Caddyfile needs
  a `:443` catch-all block in addition to the named site (see Server/Caddyfile).
- Tick rate: 30 Hz server tick, NetworkTransform at 20–30 Hz. Revisit only if bandwidth
  for 12 players is a problem (it should not be).

### 4.3 Time

All countdowns (roll, match start, circle phases) are expressed as **server time stamps**
(`NetworkManager.ServerTime`), never as replicated "seconds remaining". Clients derive the
display from their synced clock, which is smooth and resilient to packet loss.

### 4.4 Connection lifecycle

- Client connects → server spawns its player prefab in the **pen**, where avatars wait unseen:
  the client shows the lobby on the menu street instead (§9.4a). If a match is running, the
  player waits in that lobby for the next one.
- When the results of a match end, the clients that played disconnect and return to their main
  menu by themselves (Sahan, 2026-11-11); PLAY joins the next lobby.
- Disconnect during a match → server despawns the player and counts it as an elimination.
- No reconnect/rejoin logic. A refresh is a new player.
- Connection approval (cap humans at 12 with a "room full" message): **not built.** It needs
  `NetworkConfig.ConnectionApproval` switched on for server and clients alike, a change to the
  connection path with nothing to gain at jam scale. A 13th human simply joins the lobby, and the match then has 13 players.

## 5. Server-side systems

### 5.1 Round state machine (Game.Server)

```
Waiting ──(≥1 human)──► Countdown ──(t=0)──► InMatch ──(1 alive, or time cap)──► Results ──(8 s)──► Waiting
```

- **Countdown = the lobby** (built M4, reworked 2026-11-11): `MatchRules.CountdownSeconds` with
  numbers from `MatchConfig`: 20 s from the first human (45 s until 2026-11-11), 3 s less per
  further human, floor 8 s, a full lobby 3 s. It runs from when the first human arrived and is
  recomputed as humans join or leave. Lucky numbers lock at t=0.
- **Bots join during the countdown, not at the start of the match** (2026-11-11), so the lobby
  fills up the way one with real players would. `MatchRules.LobbyArrivals` deals each of the
  `maxPlayers − 1` possible bots a random moment between 6% and 80% of the countdown;
  `MatchRules.LobbyBotsWanted` says how many should be present now (never more than the slots
  humans leave free), and `MatchDirector.TickLobbyBots` spawns one a frame toward that number
  and despawns the newest bot when a human joins a full lobby. A lobby bot is a normal bot
  avatar standing in the pen with `BotBrain` idle (it does nothing while `InRound` is false),
  already carrying a nickname and a lucky number. If every human leaves, the bots are despawned.
- **InMatch start:** top the slots up with bots if the countdown was cut short, deal lucky
  numbers to whoever has none, teleport everyone to spawn points, hand everyone the
  fallback weapon and schedule the first die (`MatchConfig.FirstRollSeconds`, 10 s), start the
  circle schedule.
- **Results** (built M4): `PlayerAvatar.Placement` (byte, 1 = winner) is written as each
  participant is eliminated (one behind those still standing) and for survivors at the end
  (winner, then by health). `DiceRoller.WriteLuckStats` fills `MatchState.LuckiestObjectId` /
  `LuckiestCount` (most rolls on their own number) and `UnluckiestObjectId` / `UnluckiestCount`
  (most rolls in the worst rank). NetworkVariables, not an RPC, so late joiners see them too.
  The luck stats are still written but no longer shown: since 2026-11-13 the HUD's results text
  is only "<winner> wins!" (`HudController.ResultsLine`); placement and gold are on the result
  card (§9.4d).
- A hard time cap (**4 min**, `MatchRules.TimeCapSeconds`; 2 min until the 200 m map on
  2026-11-10, when it was doubled without a play test) ends a round regardless; the healthiest survivor wins. The HUD shows "Round ends in m:ss" and,
  during Results, the seconds until it returns to the menu. The M4 circle schedule must close inside this cap.

### 5.2 Dice and weapons

Built in M3 (2026-11-10). Rules are pure and unit-tested in Shared; the server applies them.

- **Tier rule:** `Shared/Match/TierRule` (static). `Rank(kind, lucky, roll)` is how well a roll
  treated a number (0 = worst) under `ThreeTier` (default), `TwoTier` or `SixTier`; `Pool(kind,
  rank)` maps a rank onto one of the three weapon pools (`WeaponTier` Miss / NearMiss / Jackpot).
  Two tiers: Good = Jackpot pool, Bad = Miss pool. Six tiers share the three pools (rank 5
  Jackpot, 2–4 Near miss, 0–1 Miss). `Label` gives the HUD text.
- **Config:** `Shared/Match/MatchConfig` (`Data/MatchConfig.asset`): tier rule, roll interval
  (25 s), telegraph (3 s), warm-up weapon (Rock), fallback weapon
  (Fists) and the three `TierPool`s of `PoolEntry` (weapon, ammo, weight). Referenced by the
  in-scene `MatchState`, so server and clients read the same asset. The dedicated server's
  `-rollInterval` overrides the interval only when given a non-default value.
- **Lucky numbers:** `PlayerAvatar.LuckyNumber` (byte, 0 = none). Humans pick with keys 1–6
  while not in a match (`PickLuckyNumberRpc` → `DiceRoller.OnLuckyNumberPicked`, cap per
  number from the config). At match start `LuckyNumberRules.AssignLeftovers` deals everyone
  without a number (bots included) the least-used faces. Numbers persist between rounds.
- **Rolling:** `Server/DiceRoller`, driven by `MatchDirector` during InMatch, seeded per round.
  First roll `MatchConfig.FirstRollSeconds` (10) after the match starts (`DiceRoller.Begin`
  gives everyone the fallback weapon and leaves `CurrentRoll` at 0 until then), then every interval. Replicated on `MatchState`:
  `CurrentRoll` (byte), `RollSerial` (int, +1 per roll so a repeated face is still an event;
  raises `MatchState.Rolled` on every peer) and `NextRollAt` (server time). There is no
  telegraph state: clients warn while `SecondsToRoll <= TelegraphSeconds`.
- **Handing out weapons:** on each roll, every living participant gets
  `config.PoolFor(TierRule.Evaluate(rule, lucky, roll)).Draw(rng)`. `DiceRoller.Give` writes
  `WeaponId`, `Ammo`, then `WeaponSerial` (always last: peers react to the serial through
  `PlayerAvatar.WeaponChanged`, when the other two are already current). The dead get nothing.
- **Ammo:** `PlayerAvatar.Ammo` (int, −1 = unlimited), spent by `ServerCombat` one round per
  trigger pull. The owner counts its own shots (`AmmoShown`) so it stops instantly. At zero
  the server gives the fallback weapon, so nobody is ever empty-handed.
- Clients compute tiers only for display: `MatchState.TryGetRank` / `TierOf`.
- **Weapons and pools are created by** `Editor/WeaponSetup` (menu Lucky Number → Setup → Create
  Weapons And Pools). Gameplay numbers and the pools are written only when an asset is first
  created, so Inspector tuning survives; hold data only while a weapon has no model (or with
  `Apply(true)`). Catalog ids: 0 Pistol, 1 RPG (asset `Weapon_TestRocket`), 2 Rock, 3 Fists,
  4 Bat, 5 Machete, 6 Frying Pan, 7 Sniper, 8 Flare Gun, 9 Revolver, 10 Shotgun, 11 SMG,
  12 Assault Rifle, 13 Grenade Launcher, 14 Machine Gun. Append only.
- Not built: the bow and crossbow from the first-draft pools (no model in the pack; the SMG
  stands in) and tier stingers (M5). The roll is shown by the HUD's die (§9.3). Results-screen luck stats arrived in M4.

### 5.2a Power-up pads (GAME_DESIGN.md §4.5)

- **Rules, pure and unit-tested:** `Shared/Match/PowerUps` (`PowerUpKind`, the shuffle `Deal`,
  `CanCollect`, `Absorb` for the shield, `Boosted` for the damage boost, `IsOn`). Numbers are on
  `MatchConfig` under "Power-up pads": pad count (0–5), pad radius 1.3 m, spacing 18 m, shield
  50, speed ×1.35, damage ×1.5.
- **Replication:** `MatchState.Pad0`–`Pad4`, one `uint` each (`PowerUps.Encode`: x and z in
  0.1 m steps, y, kind, taken, active; 0 = no pad), because MatchState only replicates built-in
  types (§4.1). Read with `MatchState.GetPad(i)`. Per player: `PlayerAvatar.Shield` (points
  left) and `PlayerAvatar.PowerUp` (byte; read `Power`), declared in that order so the points
  are current when the kind's callback runs. Protocol 5.
- **Server:** `Server/PowerUpDirector`, owned by `MatchDirector` (`Begin` at match start,
  `Tick` in InMatch, `End` in `FinishMatch`). It notices a roll by `MatchState.RollSerial`,
  clears what players hold and deals each pad a new power-up. Pads are placed once, in `Begin`,
  and never move (Sahan, 2026-11-13); one the circle has passed is out of play. Placement:
  one pad within 12% of the circle's radius (at least 10 m) of its centre, the others within
  60% of it (none by the edge); each a random point there, on the NavMesh, with a complete
  path from `PlayArea.SpawnAnchor`, and on open ground: the pad's radius plus 0.8 m from every
  NavMesh edge and no collider in the box over the plate and icon (a point picked inside a
  prop is otherwise snapped hard against it). The spacing is given up after half the attempts
  and the 0.8 m after three quarters; the empty box never is. It logs
  `[PowerUp] Dealt: …` once a roll and `[PowerUp] X took Y` per pick-up.
- **Where each effect is applied:** speed in `PlayerAvatar.MoveSpeed` (owner-side, so it reads
  the replicated kind; `CharacterAnimator` speeds the legs up by the same factor); unlimited
  ammo in `ServerCombat.OnFire` and the owner's own count (`PlayerAvatar.TryFire`, `AmmoShown`);
  the damage boost and the shield in `ServerCombat.ApplyDamage` (a shield shot to 0 clears the
  kind); the heal in `PowerUpDirector.Collect`.
- **Bots** (`BotBrain.UpdatePadGoal`): only while wandering, a bot walks to the nearest free pad
  within 40 m that is inside the circle and of use to it (`CanCollect`). Each roll a bot decides
  afresh whether it cares (75%), so the twelve do not all run for the pads.
- **Client** (`Client/PowerUpPadsView`, added by `ClientBootstrap`): per pad a lit sixteen-sided
  stone plate on the ground (Resources/PowerUpPad, URP Lit) with a ring in the power-up's
  colour, and above it the power-up's model turning and bobbing in the hologram material
  (Resources/Hologram, shader `Game/Hologram`: depth pre-pass, then additive rim and
  scanlines). A taken pad keeps a grey plate, and throws out a ring of light as it is taken.
  A holder carries a small copy of the hologram over the nameplate (it pops in); a shielded
  player stands in a faint bubble that dims with the shield (a copy of the hologram material
  without its depth pass). No name is written over a pad. All of it is on layer 1
  (`MapOverlay.HiddenLayer`) so the map's photograph leaves it out.
- **Icon models:** `Art/Models/PowerUps/SM_PowerUp_*.fbx`, built and exported by
  `Art-Source/power_up_icons.py` (run it in Blender; source `Art-Source/PowerUpIcons.blend`),
  listed by kind in Resources/PowerUpIconSet (`MainSceneSetup.EnsurePowerUpIcons`, run again
  after an export). `Client/PowerUpIcons` falls back to flat code-built shapes if it is missing.
- **HUD** (`HudController`): the held power-up's name above the weapon (the shield with its
  points), made at runtime from the weapon-name text. The pads are on the map (§9.3, Map).
- **Preview without Play mode:** `PowerUpPadsView.BuildSample` builds one pad and
  `BuildHolderSample` what a holder carries, for an editor render.


### 5.2b Chests and cash (GAME_DESIGN.md §4.6, added 2026-11-12)

- **Rules, pure and unit-tested:** `Shared/Match/Loot` (`Chest`, `CashPile`, the wire codes,
  `ChestValue`, `IsJackpot`, `SplitOnDeath`, `NearestClosed`) and `CircleSchedule.Stage` (shrinks
  started). Numbers on `MatchConfig` under "Chests and cash".
- **Replication:** `MatchState.Chest0`–`Chest9` (one `uint` each: position, opened, active) and
  `Pile0`–`Pile7` (one `ulong` each: position, amount, active); `PlayerAvatar.Money` (carried)
  and `PlayerAvatar.Banked` (made safe this match; stays through Results). The moment itself
  goes out as `PlayerAvatar.CashRpc(amount, source)` → `PlayerAvatar.CashChanged`.
- **Server:** `Server/LootDirector`, owned by `MatchDirector` (`Begin` after the pads, `Tick`,
  `End` in `FinishMatch`). Chests are placed within `ChestSpread` of the circle's centre, the
  distance drawn evenly so the middle gets more, on open reachable ground clear of each other
  and of the pads. Opening takes `ChestOpenSeconds`: the owner sends `OpenChestRpc(true)` when E
  goes down and `(false)` when it comes up; `ServerHooks.OpenChest` → `LootDirector.OnOpenRequest`
  starts on the nearest closed chest within `ChestOpenRadius` and writes
  `PlayerAvatar.OpeningSince` / `OpeningChest` (slot + 1). `LootDirector.Tick` calls it off if the
  opener died, drifted more than `Loot.OpenSlack` from where they started or was beaten to it,
  and pays when the time is up. The owner cannot walk while `IsOpening` (`PlayerAvatar.Move`;
  `LocalPlayerController` also roots it while E is held next to a chest). Dying:
  `ServerCombat.ApplyDamage` → `LootDirector.OnDeath` (also from `ServerCombat.Forget` for a
  participant who leaves alive). Piles: eight slots; a drop within 1.5 m of a pile, or with no
  slot free, joins the nearest one. Bots are skipped for chests and piles. Logs `[Loot] …`.
- **The last drop:** in `MatchDirector`, a decided match with a human standing and a pile on the
  ground sets `_looting`: `ServerCombat.Ceasefire` (no damage at all), no die, no circle,
  `PhaseEndsAt` = now + `VictoryLootSeconds`; `FinishMatch` when that passes or
  `MatchState.AnyPile` turns false.
- **Client:** `Client/LootView` (added by `ClientBootstrap`): the models from
  Resources/LootModelSet (`MainSceneSetup.EnsureLootModels`; Synty Generic `Chest_02`, the orange
  case, and Palm City notes and bundles heaped into a pile) with their colliders removed. A
  closed chest has gold glints (particles, squares drawn with Resources/CircleWall) and a
  rattle; its lid lifts and shakes while somebody opens it, swings back when it opens, with a
  burst. The amount is written over a pile and rises from whoever gained or dropped cash. All
  on `MapOverlay.HiddenLayer`. `LootView.BuildSample` builds a chest or a pile for a preview
  render without Play mode. `HudController`: carried cash over the Player panel (banked once
  out), "Last one standing, collect the cash", "You take home" on the results line. The prompt
  is not on the HUD: `LootView.DrawPrompt` writes "Open chest (Hold E)" in the world over the
  local player's head at the name tag's height, with the bar under it while it opens (a
  spectator sees the bar over whoever they watch). `Nameplate` is hidden on the avatar this
  peer plays.
- **Bots** (`BotBrain`): in Wander, after the pads, `UpdateChestGoal` picks the nearest closed
  chest within 35 m inside the circle (60% of bots care, decided each roll); `WorkOnChest`
  stands at 0.65 of the open radius and calls `BeginOpenChest`; any other mode cancels it.
  Piles skip bots.
- **The Tab map** (`MapOverlay`): one gold box per closed chest, drawn under the player's arrow.

### 5.2d Wallets, leaderboard and skins (GAME_DESIGN.md §4.7, added 2026-11-13)

- **Store:** `Server/WalletStore`: plain C#, one lock, one JSON file (`wallets.json` in the
  persistent data folder; `-walletFile <path>` overrides, and the VPS unit sets it to
  `/var/lib/luckynumber/wallets.json`, because the service user's home is the build folder that
  `deploy.sh` rsyncs with `--delete`), rewritten on every change by
  writing a `.tmp` beside it and swapping. A wallet is id, name, name index, balance, earned,
  owned skins. A file that cannot be read is copied to `.broken` and the store starts empty.
- **Identity:** `ProfileClient.PlayerId` (client): a GUID in PlayerPrefs (`player_id`). On
  spawning, the owner calls `PlayerAvatar.Identify` → `IdentifyRpc(high, low)` (two ulongs, no
  strings over the wire) → `ServerHooks.Identify` → `WalletService.OnIdentify`, which binds the
  avatar's NetworkObjectId to the id and gives the avatar the nickname on record if it is free.
- **Typed names:** `Client/NameDialog` (opened by `MenuController.Start` when
  `ProfileClient.PlayerName`, PlayerPrefs `player_name`, is empty; built in code, borrowing the
  character screen's card and button). `Shared/Player/PlayerNameRules`: `Clean` (no control
  characters or angle brackets, single spaces, 16 characters, 24 bytes of UTF-8) and
  `Encode`/`Decode` to three ulongs. The name rides on `IdentifyRpc(high, low, a, b, c)`; the
  server cleans it again and writes `PlayerAvatar.NameA`–`NameC`; `DisplayName` returns it when
  set, else the dealt nickname. The wallet records it with `typed = true`, and then the board
  shows it without the id's digits. Protocol 9.
- **Crediting:** `LootDirector` calls `WalletService.Credit(avatar, amount)` wherever `Banked`
  goes up (`OnDeath`, also for someone leaving; `End`). Bots and unidentified players: nothing.
- **Requests** (`WalletService.Handle`, path and query in, JSON out): `/api/profile?id=`,
  `/api/leaderboard` (top 10 by `earned`), `/api/buy?id=&skin=` (POST over HTTP; price from
  `SkinShop.Price`). Types in `Shared/Profile/PlayerProfile.cs` (`PlayerProfile`, `Leaderboard`,
  `SkinShop`, `ProfileGateway`).
- **HTTP:** `WalletService.StartHttp` (from `ServerGame.OnServerStarted`): a
  `System.Net.HttpListener` on `http://*:7778/` (`-apiPort`), answering on its own threads,
  `Access-Control-Allow-Origin: *`. Caddy forwards `/api/*` to it (§7.4). If the port cannot be
  opened the game still runs; the menu shows no numbers.
- **In the editor** no server runs while the menu is up, so `ProfileClient` calls
  `ProfileGateway.Local` (= `WalletService.Handle`, registered because Game.Server is compiled
  into the editor) instead of HTTP. The editor therefore has its own wallets file, also when it
  joins the public server with PLAY.
- **Client:** `Client/ProfileClient` (on the MenuController's object; last answers kept in
  statics), `Client/MenuWallet` (the card top right: name, cash, rank), the LEADERBOARD button
  (`MenuController.AddLeaderboardButton`: a copy of CHARACTER put under it; the column's green
  buttons go from 86 to 76 high and its spacing from 30 to 16 so six fit) and `Client/LeaderboardScreen` (the page: eight rows, own row found by
  `LeaderboardEntry.tag`, the first four digits of the id; `Open` calls `ProfileClient.Refresh`
  every time). All built in code, the prefab is untouched; `MenuWallet.Show` and
  `LeaderboardScreen.ShowForPreview` take made-up numbers for `MenuSetup.PreviewExtra` renders.
  `CharacterScreen`: a price strip on outfits not owned, BUY on the button, and an equipped
  outfit that turns out not to be owned comes off. The server does not check ownership when an
  outfit is worn in a match.
- **Protocol 8.**
- **Verified on the VPS, 2026-11-13** (Sahan deployed and played; checked from outside with
  `curl`): `HttpListener` runs in the IL2CPP Linux server build (`server: Mono-HTTPAPI`),
  Caddy forwards `/api/*`, and a player who typed a name and banked cash appears on
  `/api/leaderboard`.
- **Not verified:** PlayerPrefs surviving in the browser when the page is embedded on another
  site; many requests at once.

### 5.2c Start points, run speed and stuck bots (2026-11-13)

- **Start points:** `MatchRules.EdgePoints` spaces the participants evenly round a square
  `SpawnEdgeInset` (6 m) inside the fence, turned by a random share each match;
  `MatchRules.InsideCircle` pulls a point outside the first circle to 6 m inside its wall (the
  circle's centre is random, so a far corner can be outside); `MatchDirector.SnapToNavMesh`
  then finds reachable ground. The circle's centre is now picked before the start points.
  `SpawnRingRadius` is only used by the scene builder's check.
- **Run speed:** `PlayerAvatar.moveSpeed` 3.78125 (prefab and default; 2.75 × 1.25 × 1.1). The fastest shrink of the
  circle is 1.3 m/s. The run clips still play at full rate (`CharacterAnimator.FullSpeedPlayback`).
- **Stuck bots:** `BotBrain.CheckStuck` counts windows (1.2 s) in which the bot wanted to move
  and did not. Two in a row: `ClearestDirection` (eight sphere casts, NavMesh-checked) and walk
  that way for 1.1 s. Four in a row, or 3 s in Wander with no complete path to anywhere:
  `Rescue` teleports it to the nearest ground with a path to `PlayArea.SpawnAnchor`
  (`SnapToNavMesh` with 2 m rings) and logs `[Bot] X was stuck …`. Suspected cause of the case
  Sahan saw (a bot under the tent): `PlayArea.StepOnGround` snaps to the nearest NavMesh within
  1.5 m, which can be a patch walled in by props; from there every path is partial. Not fixed
  at the root. With no path, a bot now drifts one way for a second instead of a new way each frame.

### 5.3 Players and bots

- **Names** (2026-11-11): `Shared/Player/PlayerNames` is one list of 64 nicknames for humans
  and bots alike, so a lobby of bots does not read as one ("Bot 3" and "P1" are gone
  everywhere: tags, nameplates, kill feed, results). The server deals an unused one at spawn
  and replicates only its index (`PlayerAvatar.NameIndex`, ushort): replicated strings broke
  the IL2CPP server build before (§4.1). The list is append-only without a protocol bump.
- **Lucky numbers** (2026-11-11): a human joins with number 1 already selected and may
  change it; they may take any number, however many already hold it
  (the cap of two per number is gone, `MatchConfig.MaxPerNumber` removed). A bot is dealt the
  least-held face as it joins the lobby (`DiceRoller.NumberForBot`), which keeps the numbers
  spread; humans without a number at the start get the same treatment.

- **One prefab** for human and bot. A `NetworkVariable<bool> IsBot` toggles which
  controller runs on the server (`BotBrain`, Server assembly) vs which input path is live
  on the owning client.
- Bots are server-owned NetworkObjects moved by `NetworkTransform`. Humans are owned by
  their client.
- `BotBrain` (as built, M2 + M3): Wander → Engage (visible enemy) → Hunt (last seen position).
  Tier-aware since M3: it keeps the range its weapon wants (melee closes to arm's length, short
  guns come nearer than long ones), backs away from a target holding a better tier when within
  16 m, and its aim wobble scales with its own tier (×1.25 Miss, ×1 Near miss, ×0.7 Jackpot).
  `SeekZone` arrived with the circle (§5.5). Not built: `Hide` behind cover.

### 5.4 Combat

- Weapons are data: `WeaponDefinition` ScriptableObject (name, fire interval, automatic,
  projectile speed / launch angle / gravity / radius / range, direct damage, splash radius
  and damage, pellets and spread, a melee flag, projectile and impact visuals, and how it is
  held: model, mount, grips, muzzle). Tier and ammo are not on the weapon: they belong to the
  pools in `MatchConfig` (§5.2). SFX arrive in M5.
  `WeaponCatalog` lists them; the index is the one-byte network weapon id (append only).
- **Every ranged weapon fires projectiles** (no hitscan). A projectile is one RPC, not a
  NetworkObject: its position is a pure function of (origin, launch velocity, gravity,
  time since the server fire time) in `ProjectileMath`, so every peer draws it in the same
  place with no per-frame traffic.
  1. Owner: `TryFire` draws its own projectile immediately and sends
     `FireRpc(shotId, weaponId, origin, aimDir, fireTime)`.
  2. Server (`ServerCombat`): checks alive, holds that weapon, cooldown, muzzle within 3 m of
     the shooter (and ammo > 0 once ammo exists); clamps `fireTime` to at most 0.25 s in the
     past; drops failures silently. Relays `ProjectileSpawnRpc` to everyone but the shooter.
  3. Server, every frame: sphere-sweeps each projectile from its last to its current position
     (no tunnelling at 40 m/s) against its own view of the world, skipping the shooter and the
     dead. On contact: direct damage, splash with linear falloff (`SplashHurtsShooter`), then
     `ProjectileImpactRpc` to everyone.
  4. Clients: fast-forward remote shots by their synced server clock; walls stop the visual,
     players never do. Only the server's impact removes a projectile on a hit and plays the
     impact effect.
- Accepted trade-off: hits are judged against the server's slightly old view of each player
  (half the shooter's ping plus interpolation), so a dodge that looked clean on your screen
  can occasionally still hit. Tune with projectile speed and radius, not netcode.
- **Muzzle:** projectiles start at `PlayerAvatar.MuzzlePosition`, the barrel tip computed from
  the weapon's hold data (`MountPosition`, `MountEuler`, `Muzzle`) and the avatar's position and
  facing only, never from the animated model, so owner, server and bots agree. No model (rock):
  a fixed throwing point; melee: the body centre. Because the muzzle is up to a metre in front
  of the shooter, the server's (and the client's) first sweep starts at the shooter's own axis,
  so a barrel poked through thin cover hits that cover. `WeaponSetup` derives `Muzzle` from the
  model's length.
- **Pellets and spread:** `WeaponDefinition.Pellets` / `SpreadDegrees`. One trigger pull is one
  RPC; `PlayerAvatar.ExpandShot` turns it into projectiles with consecutive shot ids, fanned
  out by `ProjectileMath.SpreadDirection` (a hash of the shot id), identically on the shooter,
  the server and every receiver.
- **Melee** is a weapon definition with `Melee` set: a fat, invisible projectile that lives for
  about 2 m, through the same server path as a bullet. The fallback (Fists) is given
  automatically when a weapon runs dry; there is no second input.
- Damage outside the circle: 5 HP/s, applied server-side.

### 5.5 Circle

Built in M4 (2026-11-10).

- `Shared/Match/CircleSchedule` is a pure function of time: `MatchConfig.Circle` is a list of
  `CirclePhase` (hold seconds, shrink seconds, radius) starting from `CircleStartRadius` (142 m
  covers the 200 m square). Default: 75 m by 0:50, 40 m by 1:33, 18 m by 2:09, 6 m by 2:39,
  closed at 3:02, which leaves 20 s for the circle to finish anyone off before the 4-minute cap
  (a unit test checks the default fits the cap). These are first guesses for the new map (§9.5).
- The server replicates only `MatchState.CircleCentreX` / `CircleCentreZ` (a random point within
  `CircleCentreSpread` of the middle) and `CircleStartAt` (server time, 0 = none). Every peer
  evaluates the same schedule (`MatchState.Circle`, `IsOutsideCircle`), so the wall drawn and
  the damage dealt come from one formula with no per-phase traffic.
- Damage: `MatchDirector.TickCircle`, once a second, `CircleDamagePerSecond` (5) to every living
  participant outside, through `ServerCombat.ApplyDamage` with no attacker (clients show that
  as "the circle").
- Client: `CircleView` draws a translucent tube built in code with `Resources/CircleWall`
  (Sprites/Default). HUD: `Stats/ZoneText` (shrinks in / closing; was `TopLeft/CircleText` before the restyle) and `WarningText`
  ("OUTSIDE THE CIRCLE").
- Bots: `BotBrain` mode `SeekZone` overrides fighting while within 3 m of the wall or outside
  it, and wander goals are picked inside 80 % of the radius the circle is heading for.

## 6. Client-side systems

- **Input** via Input System (`LocalPlayerController`, actions built in code): WASD / arrows /
  left stick move, mouse aim (ray onto a plane at eye height), LMB / right trigger fire,
  keys 1–6 pick a lucky number while not in a match. While eliminated, LMB / RMB (or gamepad
  shoulders) cycle the spectated player. There is no melee button: melee weapons fire like any
  other, and fists replace an empty gun. Dodge is not built.
- **Camera**: fixed-pitch follow camera, Cinemachine optional. Slight offset toward aim.
- **HUD** (as built, §9.3): the map on Tab, alive count and round clock, zone status and warning,
  kill feed with weapon icons, player (number box, name, health), spectating line, weapon
  (icon, ammo), the roll die inside its countdown ring. No tier display; no crosshair yet.
- **Feedback**: tier stingers, swap VFX, hit flashes, hit-stop on kill, screen shake on
  Jackpot weapons. All driven by observing NetworkVariable changes, never by local
  authority.
- **Spectate** (`SpectatorController`, built 2026-11-10): on death in a round the camera holds
  on the body, then follows the killer; clicks cycle survivors. No free camera.
- **Characters, animation and weapon hold** are client-only and never networked: see §9.2.
- **Death** (`Client/PlayerRagdoll`, 2026-11-13): when `IsAlive` goes false the Animator, the
  weapon hold and `CharacterAnimator` are switched off and the body becomes a ragdoll, thrown
  away from the killer named by `PlayerAvatar.Killed` (no killer: it just drops); back to normal
  when the avatar lives again. Built in code on the humanoid rig the first time it is needed
  (eleven bodies, sphere and capsule colliders sized from the bones, CharacterJoints with
  generic limits); simulated for 6 s, then left as it lies. Local to each peer, nothing
  networked, so poses differ between screens. The limbs are on layer 8 "Ragdoll"
  (`Shared/PhysicsLayers`): **every physics query in the game passes `PhysicsLayers.Solid`,
  never `~0`**, because on a host the ragdolls share the physics world with the server's shots,
  bot sight lines and pad placement; CharacterControllers exclude the layer, so nobody trips
  over a body. A character without a humanoid rig is tipped over by `PlayerView` as before.
- **Fade** (`Client/ScreenFade`, 2026-11-13, on the ClientBootstrap object so it survives the
  scene load): black between lobby and match (`LobbyController.Update`: out, tear down, in) and
  between match and menu (`ClientBootstrap`: out over the last 0.45 s of Results and in
  `ReturnToMenu`; in when Main has landed underneath the new menu). `ReturnToMenu` also
  switches the `FollowCamera` off, so the avatar's move to the pen is never on screen.
- **Escape menu**: §9.4c.
- **Sound**: §6.1.

### 6.1 Sound (`Client/GameAudio`, built 2026-11-13; GAME_DESIGN.md §7.3)

- **One component, client only**, added to the `ClientBootstrap` object in its `Awake`, so it
  lives through the menu and every match. Nothing is networked for sound and the protocol
  version did not change: it listens to what the visuals already use
  (`PlayerAvatar.ProjectileFired` / `ProjectileImpacted` / `Killed` / `CashChanged`, each avatar's
  `Damaged` and `PowerUpChanged`, `MatchState.Rolled` / `PhaseChanged`) and polls the rest in
  `Update` (the telegraph, the countdown's seconds, being outside the circle, health going up).
- **Clips are found by file name** in `Assets/_Game/Audio/Resources/Audio`
  (`Resources.Load("Audio/<name>")`, cached). A missing clip is silence, not an error;
  `<name>_2`, `<name>_3` … are variations picked at random. So a sound is replaced, added or
  removed as a file. A weapon's shot is `fire_` + its asset name without `Weapon_`, lower case
  (`fire_assaultrifle`); without such a file a melee weapon plays `swing`, anything else `fire_pistol`.
- **World sounds are placed by hand, not by Unity's 3D audio.** The camera hangs 22 m over the
  player, so `At(name, position)` sets loudness from the distance to the followed player (yourself,
  or `SpectatorController.Watching`): full inside 8 m, gone at 55 m; left / right from the X offset
  (the camera never turns). All sources are 2D: 24 pooled voices, one for music, one for the rattle.
  `Ui(name)` plays without a place.
- **One bang per shot:** a shotgun's pellets arrive as separate shots and a host can raise its own
  shot twice, so a shooter's shots within 30 ms make one sound.
- **The rattle** starts when the telegraph does, at an offset that makes it end on the roll.
  **The tier stinger** follows the landing by 0.45 s, for the local player only, alive and in the round.
- **A listener of its own:** the scenes' cameras carry the `AudioListener`s and `MenuController`
  switches them off and on; `GameAudio` enables a fallback listener only while no other is enabled
  (two at once make Unity warn every frame).
- **Music:** `music` loops for everything except the results; `MenuMusicVolume` 0.17 and
  `MatchMusicVolume` 0.08 at the top of the file. The file is the artist's mp3, unedited.
- **Mute:** `GameAudio.SetMuted` sets `AudioListener.volume` and saves `audio.muted` in PlayerPrefs.
  The M key (not while a text field has focus) and `Client/SoundToggle` (text button built in code
  on the menu canvas, copying the `Version` line's font) both call it.
- **Menu buttons:** `MenuButtonFx` plays `ui_hover` and `ui_click`. `QuietHover` switches the hover
  tick off; the lobby's number buttons set it.
- **Where the clips come from:** generated with ElevenLabs through the creative connector
  (AGENT_TOOLING.md §5), one take each, as mp3 in `Art-Source/SoundsRaw` with `prompts.txt`.
  `Art-Source/trim_sounds.py` (standard library; `afconvert` makes the WAVs it reads) keeps the
  one wanted event, cuts to a set length, fades and levels; its `SPEC` table has a line per clip.
  The generator often returns several events or a burst in one file, hence the cutting.

## 7. Builds and deployment

### 7.1 Build targets

Unity 6 builds are driven by **Build Profiles**. The Dedicated Server target is not a
separate `--target` in the CLI; it is the Linux platform with the *Server* subtarget, which
only a build profile can express. So: create two profiles once, build with `--profile`.

| Profile (in `Assets/Settings/Build Profiles/`) | Platform                      | Purpose                |
|-----------------------------------------------|-------------------------------|------------------------|
| `WebGL Client`                                 | WebGL                         | Client (itch + domain) |
| `Linux Server`                                 | Linux Dedicated Server x86_64 | VPS server             |
| `Windows Client` (added 2026-11-13; created by `Builder.EnsureProfiles` once "Windows Build Support (Mono)" is installed) | Windows x86_64, Mono | Desktop download; runs the PC quality level (`PC_RPAsset`), WebGL the Mobile one. Menu Lucky Number → Build → Windows Client → `Builds/Windows/LuckyRoyale.exe` |

```bash
unity build --create-profile WebGL --no-banner          # once; then set Brotli etc. in the profile
unity build --list-profiles --no-banner
unity build --profile "WebGL Client"  --output-path Builds/WebGL  --no-banner
unity build --profile "Linux Server"  --output-path Builds/Server --no-banner
```

The Linux Server profile must be created in the editor (Build Profiles window → Linux →
Dedicated Server) because `--create-profile` takes a platform name, not a subtarget;
verify with `unity build --list-profiles`. Alternatively a `Game.Editor` static method
(`Builder.BuildServer`) can be invoked with `--execute-method` and is the single source of
truth for CI, agents and humans. Prefer the profile route; it is what the CLI expects.

Builds run for minutes; run them in the background and read the log in `Logs/`.

### 7.2 WebGL settings

- Compression: **Brotli**, with decompression fallback enabled. Target < 60 MB.
- Graphics API: WebGL 2 only. **No compute shaders**, no WebGPU for the jam.
- Code stripping: High. Exceptions: "Explicitly thrown exceptions only".
- Texture compression: ASTC/DXT per platform defaults; Synty atlases are small anyway.
- URP assets: **render scale 1.0 and upscaling filter Linear** (both PC_RPAsset and
  Mobile_RPAsset; WebGL uses the Mobile quality level). With render scale 0.8 + "Auto" the
  build stripped the FSR and UberPost shaders and the WebGL client drew only the clear
  colour (2026-11-07). If a lower render scale is ever wanted for weak laptops, pick FSR
  explicitly so the stripper keeps the shaders, and verify in a browser.
- Run in background: enabled, so a client tab does not stall when unfocused (the browser
  will still throttle timers; this is acceptable for clients, which is why the host is
  never a browser).

### 7.3 Server runtime

```
./LuckyNumberServer.x86_64 -batchmode -nographics -port 7777 -logFile /var/log/luckynumber/server.log
```

- Runs as a `systemd` service with `Restart=always`.
- Reads `-port` and optional `-maxPlayers`, `-rollInterval` from the command line so the
  live server can be tuned without a rebuild.
- Logs round summaries as single JSON lines for post-jam analysis.

### 7.3a Protocol version

`Shared/NetProtocol.Version` is written into `NetworkConfig.ProtocolVersion` by
`NetworkBootstrap.Awake` on both sides. Netcode hashes it into the connection request and the
server drops a client whose hash differs, so the client lands back on the menu with "Could not
join the server. It may be offline or running a different version." Bump the number in the same
commit as any change to synced data (NetworkVariables, RPC signatures, wire structs), then
rebuild and redeploy both client and server. Version 3 (2026-11-11) is the lobby change:
`PlayerAvatar.NameIndex`, `MatchState.MaxPlayers`. Version 5 (2026-11-12) is the power-up pads:
`MatchState.Pad0`–`Pad4`, `PlayerAvatar.Shield`, `PlayerAvatar.PowerUp`.
Version 6 (2026-11-12) is chests and cash: `MatchState.Chest0`–`Chest9`, `Pile0`–`Pile7`,
`PlayerAvatar.Money`, `Banked`, `OpenChestRpc`, `CashRpc`. Version 7 (same day): opening takes
time (`PlayerAvatar.OpeningSince`, `OpeningChest`, `OpenChestRpc(bool)`).

### 7.4 VPS and Caddy

- Provider: Hetzner CX or DigitalOcean basic droplet (≈ $5–6/month). Region: central
  Europe or US-East depending on expected judges.
- DNS: `play.sahanrandula.com` → A record → VPS IP. (`game.sahanrandula.com` optionally
  serves the WebGL build after the jam.)
- Caddyfile:

```
play.sahanrandula.com {
    # Wallet requests (profile, leaderboard, buy) go to the server's HTTP port; the rest is the game's WebSocket.
    handle /api/* {
        reverse_proxy localhost:7778
    }
    handle {
        reverse_proxy localhost:7777
    }
}

game.sahanrandula.com {
    root * /var/www/luckynumber
    file_server
    encode zstd gzip
    header /*.br Content-Encoding br
}
```

Caddy obtains and renews the Let's Encrypt certificate automatically and proxies
WebSocket upgrades without extra configuration.

- Deploy script: build server → `rsync` to VPS → `systemctl restart luckynumber`.

### 7.5 itch.io

- Upload the WebGL folder as an HTML5 game. Enable "SharedArrayBuffer support" only if
  threads are used (they are not planned). Set the viewport to the game's resolution.
- The itch page is served over HTTPS, which is why `wss://` is mandatory.

## 8. Development workflow

- **Day-to-day:** press Play in the editor. The editor instance runs as a *host* (server
  + client in one process, with `UNITY_SERVER` code paths available via a dev-only define
  `DEV_HOST` that mirrors the server assembly in-editor — see note). Bots fill the lobby.
  This feels like single-player development on top of a networked architecture.
- **Editor stays on the `WebGL Client` profile.** The Linux Server profile's subtarget defines
  `UNITY_SERVER` inside the editor, which compiles `Game.Client` out. `Builder.Build` switches
  back automatically after a server build.
- **Note on editor hosting:** the `Game.Server` assembly is excluded when `UNITY_SERVER`
  is undefined, which includes the editor. To allow host-mode in the editor, set the
  Server asmdef's define constraint to `UNITY_SERVER || UNITY_EDITOR`. Client builds
  still exclude it.
- **Multi-client tests:** editor host + the WebGL build served locally
  (`python3 -m http.server 8080` in `Builds/WebGL`, open
  `http://localhost:8080/?server=127.0.0.1&port=7777&tls=0&auto=1`). Multiplayer Play Mode
  virtual players fail on 6000.6.7f1 here (clone cannot load URP shaders, 2026-11-08); retry
  only after an editor update.
- **Milestone tests:** a real WebGL build on the second laptop connecting to the VPS, plus
  bots to 12. Watch server bandwidth and client frame time in that configuration.
- **Who tests:** Sahan runs every manual and play test. Agents write code, keep it
  compiling, run automated tests, and end their turn with a precise test request (format in
  AGENT_TOOLING.md §0). Agents do not enter Play mode to try things or drive builds.
- **Unity CLI**: the editor is driven live through `unity command` / `unity command eval`;
  tests via `unity test`; builds via `unity build`. See [AGENT_TOOLING.md](AGENT_TOOLING.md).

## 9. Rendering and content

### 9.1 Surfaces and look

**No cel shading and no outlines** (Flat Kit removed on 2026-11-11 at Sahan's request, branch
`remove-flatkit`; approved by him the same day). The whole game is drawn with stock URP:

- **Surfaces:** every material under `Art/Materials` is `Universal Render Pipeline/Lit` (smoothness
  0.1). `MainSceneSetup.EnsureLitMaterial` and `MapSetup.Solid` make new ones the same way.
- **Synty props, characters and weapons** use the packs' own materials directly. There are no
  copies: the Player prefab's body uses `PolygonBattleRoyale_01_A`, the `W_*` weapon prefabs the
  pack's weapon and character atlases, and map props whatever their prefab carries (glass is the
  exception: one opaque colour, `Art/Materials/Map/MapGlass`).
- **Renderers:** `Settings/PC_Renderer` (editor, desktop) keeps its stock ambient occlusion feature
  and nothing else; `Settings/Mobile_Renderer` (the WebGL quality level) has no features. Each
  pipeline asset lists one renderer. Layer 6 is unnamed again.
- **What was removed with Flat Kit:** `Assets/FlatKit`, `Editor/ToonSetup` (the menu item "Apply
  Toon Look"), the `FlatKitOutline` and `CharacterOutlineSoftening` renderer features,
  `Art/Rendering/OutlineSettings.asset`, the `ToonCharacter` / `ToonWeapon` / `ToonCharacterOverlay`
  materials, the toon copies of pack materials in `Art/Materials/Map`, the `Character` layer,
  `PlayerView.OutlineSoftening`, and `Settings/Menu_Renderer` (it existed only to keep the outline
  off the menu). The history is in PROGRESS.md (2026-11-10 entries).
- `MainSceneSetup.RenderScenePreview(file, focus, distance)` renders the open scene from the game
  camera's angle through the real renderer to a PNG, for checking the look without Play mode.
- Not yet done in the match: post-processing (the menu has it, §9.4), a brighter palette. The
  look without Flat Kit has not been checked in a WebGL build.
- Lighting: one directional light, real-time shadows.

### 9.2 Content pipeline

- Synty prefabs imported selectively; only used assets stay in the project (download
  budget).
- Custom props or kitbashes: Blender → FBX → `Art/Models`. See AGENT_TOOLING.md.
- **Packs in the project** (private repo, committed as imported): `Assets/PolygonBattleRoyale`
  (Synty POLYGON Battle Royale: characters, weapons, props) and
  `Assets/Synty/AnimationBaseLocomotion`. Since 2026-11-11 also `Assets/Synty/PolygonPalmCity`
  with `PolygonGeneric` and `PNB_Core` (shared Synty content it depends on), used by the main menu
  only (§9.4). Only what `_Game` references ends up in a build.
- **Characters** (`Game.Editor.CharacterSetup`, 2026-11-10): the Player prefab nests a character
  prefab (humanoid rig) under `Visual`. Until 2026-11-11 that was the Battle Royale pack's
  `Character_ToplessMale_01`, worn by everyone; now it is the Palm City rig and each player
  wears the outfit they chose (§9.4b). The atlas material cannot be tinted per player, so the player colour is on
  the nameplate only (a ring at the feet was tried and rejected).
- **Animation is never networked.** `Art/Animation/PlayerLocomotion.controller` is one 2D
  strafe blend tree (idle + 8 in-place run clips) on `MoveX` / `MoveZ`, a single layer. `Client/CharacterAnimator`
  sets them on every peer from the avatar's measured velocity relative to its facing, so the
  local player, remote players and bots all animate from the position and yaw already
  replicated. The Animator is disabled in the prefab and enabled by Game.Client only; the
  dedicated server does not animate. No NetworkAnimator.
- **Holding a weapon** (2026-11-10): fully procedural, client-side, nothing networked, no hold
  animation (a Mixamo pistol clip on an upper-body layer was tried and rejected for its look).
  `Client/WeaponHoldIk` runs in LateUpdate after the Animator has posed the body for locomotion:
  1. `WeaponMount` (under the character root, not a bone) is put in front of the upper chest
     with the character's rotation, so the weapon points exactly where shots go and rides the
     body's bob but not its lean.
  2. Each arm is solved with two-bone IK (fixed elbow direction) onto the weapon's
     `RightHandGrip` / `LeftHandGrip` marker; the hand takes the marker's orientation. A marker
     is the wrist: +Z wrist → knuckles, +Y out of the back of the hand. No left marker =
     one-handed, that arm keeps its animation.
  3. The fingers of each gripping hand are curled (fixed angles per joint; the rig has thumb,
     index and one "mitten" finger). Hand axes are derived from the bind pose (T-pose, palms
     down), so the component must first bind before the Animator has run.
  A weapon is therefore data: model under the mount (pivot at the grip, barrel +Z, as the
  Synty weapons are), mount position, grip markers.
  Since M3 the hold data lives on each `WeaponDefinition` (model, mount position and tilt,
  right and left wrist markers, one or two hands). `Client/WeaponView` puts the held weapon's
  model (`Prefabs/Weapons/W_*`, copies of the pack's weapons made by `WeaponSetup`) under
  the mount when `PlayerAvatar.WeaponChanged` fires and calls `WeaponHoldIk.Configure`; it also
  plays a melee swing by tipping the mount. Hold presets in `WeaponSetup.ApplyHold`: Pistol,
  Long (stock to the shoulder), Shoulder (RPG), Melee (one hand). No model = empty hands.
  `CharacterSetup.RenderPosePreview(folder, weapon, tag)` renders the prefab holding a weapon
  to PNGs (legs stay in T-pose); this is how the grips were tuned without Play mode.
- `MainSceneSetup.RebuildPlayerPrefab()` rebuilds just the prefab (scene and NavMesh untouched).
- 2D: weapon icons are rendered from the models (`WeaponIconSetup`, §9.3); panel shapes are
  generated sprites (`HudSetup`). Other HUD icons via Aseprite or generated references.

### 9.3 UI framework

**Decided 2026-11-08: uGUI + TextMeshPro** for HUD, nameplates and menus. Reasons: the HUD is
mostly juice (swap flash, pulsing countdown, tier stingers, the die), world-space nameplates
over 12 players are trivial with uGUI canvases, Synty UI packs are uGUI, and Sahan can edit
prefabs directly in the editor. Do not mix with UI Toolkit on the same screen.

- Prefabs live in `Assets/_Game/UI/Resources/` (`UI_HUD`, `UI_Nameplate`) and contain only
  uGUI/TMP components, no game scripts, so they load in any build. Game.Client
  (`HudController`, `Nameplate`) loads them with `Resources.Load` and finds children by name.
- **Style (2026-11-12, from Sahan's second mockup):** no panels; white text with a drop shadow
  straight over the game, yellow accents, soft dark bands along the top and bottom edge. Built
  by `Editor/HudSetup` from generated sprites (`UI/Sprites/Rounded`, `RoundedOutline`, `Circle`,
  `Ring`, `Fade`, `Target`), so it needs no imported UI art. Every HUD label
  uses `UI/HudText.mat`, a copy of the default font material with TMP's underlay on (the
  builder rewrites it). `HudSetup.Rebuild()` regenerates both prefabs from code and overwrites
  hand edits; `CreateIfMissing()` never overwrites.
- **HUD elements** (names are the contract with `HudController`):
  `Stats` (AliveText, TimeValue, ZoneIcon, ZoneText) · `KillFeed/Row0..4` (Killer, Icon, Victim) ·
  `Player` (Badge/Number, NameText, HealthBack/HealthFill, HealthText) · `Spectate` (Title, Sub) ·
  `Weapon` (Icon, WeaponName, AmmoBack/AmmoFill, AmmoValue, AmmoMax) · `Roll` (Ring,
  `Die/N1..N6`, RollValue) · `CenterText` · `WarningText`.
- **The roll is a die in the bottom-right corner** (Sahan, 2026-11-12; it replaces the luck
  strip of 2026-11-10). It rests with the number of `MatchState.CurrentRoll` flat toward the
  player; when a roll lands it tumbles for 1 s (1260° about a random axis, easing out) and
  settles on the new number. `Roll/Ring` is a radial-filled image: full after a roll, empty as
  the next one lands, red and with the die rattling through the telegraph; the seconds stand
  under it. The length of the wait is measured when `NextRollAt` changes (so `-rollInterval` is
  honoured); a client that arrives mid-wait uses `MatchConfig.RollIntervalSeconds`.
- **The die is 3D but plain uGUI** (`Client/DieGraphic`, a `MaskableGraphic` that `HudController`
  adds to `Roll/Die` at runtime): a rounded cube is turned on the CPU, the triangles facing the
  viewer are flattened onto the canvas and shaded per vertex from a fixed light, and the six TMP
  numerals `Roll/Die/N1..N6` are turned with it and hidden on faces turned away. No camera, no
  render texture, no layer (Sahan ruled the render texture out as too expensive); the mesh is
  rebuilt only while the rotation changes. `DieGraphic.Rest(n)` is the rotation that shows n.
- **No tiers on the HUD** (Sahan, 2026-11-12, "I have an idea for it later"): the tier pill, the
  weapon panel's tier tag, the roll message in the centre and the tier colour of the number
  badges are gone. Tiers still decide the weapons; only the display went.
- **Kill feed:** killer, weapon icon, victim, no backing. The icon is the weapon the killer
  holds when the kill event arrives (the weapon that fired is not replicated); zone kills show
  the zone marker.
- **Weapon icons:** `Editor/WeaponIconSetup.RenderAll()` renders each weapon model side-on into
  a white silhouette sprite (`UI/Sprites/Weapons/Icon_*`) and assigns `WeaponDefinition.Icon`.
  Re-run it when a weapon model is added.
- **Map** (`Client/MapOverlay`, added to the HUD by `HudController`; since 2026-11-12 in place
  of the corner minimap): a square panel in the middle of the screen while Tab is held, built
  in code under the HUD's canvas. The picture is the arena photographed from straight above
  (orthographic, 128 m across, north up, 1024 px) by a camera switched on for two frames
  once the first match is under way, and again 1.5 s and 5 s later. Not in the lobby: the
  menu street stands on the same ground and the arena's sun is off. Fog is off for that camera
  (`RenderPipelineManager` callbacks); in the editor it also compiles shaders synchronously,
  because the no-fog variant of the ground was otherwise still compiling and came out cyan.
  Drawn over it: the name of every object under `Map` called `Section_*`, the free pads as
  flat icons (`PowerUpIcons.GetFlat`: the imported models are not readable at run time), the
  circle (dark beyond the wall, a dashed ring at the radius it is closing to), the shown
  player as an arrow, and a legend. No other players. Its shapes are two small `Graphic`s in
  the same file; they need a `CanvasRenderer` added by hand. `MapOverlay.Preview` fills it
  with made-up contents for an editor render (load Main additively and switch the Menu
  scene's roots off first, or the street is in the picture).
- The minimap was taken out of `UI_HUD.prefab` by `HudSetup.RemoveMinimapFromPrefab()`, which
  touches nothing else, and `Stats` moved to (30, −34); `BuildHud` no longer makes one.
- **Nameplate:** `Badge/Number` (lucky number on a yellow badge), `NameBack/Name` (white),
  `NameBack/BarBack/BarFill` (red at 30 health or less).
- `HudSetup.RenderPreview(file)` renders the HUD prefab's sample content over the open scene to
  a PNG, to compare with a mockup without Play mode.
- Font is TMP's default LiberationSans. A rounder display font would be closer to the
  mockup; not imported.
- TMP Essential Resources are imported at `Assets/TextMesh Pro/` (LiberationSans SDF default).
- The IMGUI connect panel in `ClientBootstrap` is a dev tool. Since the main menu (§9.4) it is
  drawn only when Main.unity is opened directly (pressing Play on Main in the editor), and only
  before a session. A session started from the menu never shows it.

### 9.4 Main menu

Built 2026-11-10 after Sahan's mockup; rebuilt on 2026-11-11 as a Palm City street, with a restyled UI. **Approved by Sahan on 2026-11-11.**

- **Two scenes.** `Menu.unity` is first in the shared build list, `Main.unity` second
  (`MenuSetup.EnsureBuildScenes`). The NetworkManager stays in Main, so the menu never touches
  the network: it only records what was asked for. The `Linux Server` profile overrides the
  scene list with Main alone (`Builder.EnsureProfiles`); `ServerBootstrap` also loads Main by
  itself if it ever starts elsewhere.
- **Flow** (`Client/ClientBootstrap`, kept across scene loads): Menu → `Play()` or `Host()` →
  the menu turns into the lobby in place (§9.4a; the "CONNECTING" cover screen was removed on
  2026-11-11, Sahan wanted no cut). Main is already loaded underneath: `EnterMenu` loads it
  additively as the menu opens, because loading it on PLAY froze the game for a second. One
  frame after PLAY, start the client (the production `ConnectionProfile`, with the page URL's
  `?server=&port=&tls=` overrides) or the local host. If the connection cannot be made (12 s limit) or drops later, the NetworkManager
  is shut down and destroyed and the menu is loaded again with a one-line reason
  (`ClientBootstrap.MenuMessage`). `?auto=1` skips the menu once, so the local multi-client
  test URL still works (it presses PLAY once by itself). After the results of a match the
  player took part in, the same path returns to the menu with no message. Going back to the
  menu is a plain scene load with no cover: the last frame holds for a moment. There is no way back to the menu from the middle of a match yet.
- **Menu items** (`Client/MenuController`): PLAY (public server), HOW TO PLAY (rules, tiers,
  controls), HOST GAME (local game with bots) and QUIT. The last two are hidden in WebGL, which
  can neither host nor quit. The mockup's JOIN GAME and SETTINGS are not built: there is
  nothing to set yet, and joining a custom address is covered by the URL overrides and the
  dev panel.
- **UI:** `UI/Resources/UI_Menu.prefab`, uGUI + TMP only, built by `Editor/MenuSetup.RebuildUi()`
  (overwrites). Names are the contract with `MenuController`: `Logo`, `Buttons/Play|HowTo|Host|
  Quit|Status`, `Version`, `HowToPanel/CloseSlot/Close`. Restyled on 2026-11-11 after Sahan's
  third mockup (same items, new look): a dark `Scrim` fading out from the
  left edge, a smaller logo, soft rounded buttons with no dark outline (yellow PLAY with an
  arrow, deep teal HOW TO PLAY and HOST GAME with left-aligned labels), QUIT as plain text. The
  How To panel was rebuilt after a further mockup the same day: a die and title header with an X
  (`HowToPanel/CloseX`, wired by `MenuController` alongside GOT IT), four numbered steps with a
  heading and a sub-line, the three tiers as cards with their colour along the top, the controls
  as key caps, and GOT IT bottom centre. The shaded button face and the scrim are generated sprites
  (`UI/Sprites/Menu/RoundedShade`, `ScrimGradient`), rewritten on every rebuild. The scrim's alpha
  is computed for linear-space blending. `RenderPreview` draws the UI through the camera, so in
  previews the UI picks up the scene's post-processing (text over blurred areas smears); in the
  game the canvas is an overlay and does not. `MenuController` creates the
  EventSystem (`InputSystemUIInputModule`) at runtime; nothing else in the project takes UI clicks.
  The logo (`UI/Sprites/Menu/Logo.png`) is a render from `Art-Source/MenuProps.blend`, scene
  `LogoRender` (Arial Rounded Bold, the die model with an inverted-hull outline). It reads
  "LUCKY ROYALE", as in the mockup; the product name elsewhere is still "Lucky Number".
- **Backdrop** (rebuilt 2026-11-11 after Sahan's second mockup):
  `MenuSetup.BuildMenuScene()` (overwrites the scene) builds a Palm City seafront street from the
  Synty POLYGON Palm City pack only (`Assets/Synty/PolygonPalmCity`, with `PolygonGeneric` and
  `PNB_Core` that it depends on). One `Street` root, turned 8° so the shop fronts on the left show
  their faces: pavement tiles with yellow kerbs, a road, palms on both kerbs, a promenade railing,
  the sea with boats and a far skyline, parked cars, a cafe front. The look constants (camera, sun,
  ambient, fog, street yaw) sit together at the top of the scene section in `MenuSetup`.
  - **Buildings:** the pack has no assembled buildings as prefabs, only the kit and a Demo scene.
    `MenuSetup.ImportDemoBuildings()` opens that scene additively and saves the groups it needs
    (`City/Apartment_03`, `Hotel_02`, `Hotel_01`, `Restaurant_01`, and `Skyscraper_02`, the tower
    that stands across the end of the street at 1.9× scale to fill the sky behind the centre
    character) as `Prefabs/Menu/MenuBld_*`
    (nested kit prefabs; decal projectors, colliders and lights removed). It runs by itself when
    a prefab is missing.
  - **Materials:** the props and characters keep the pack's own materials (Synty shader graphs,
    which is why `com.unity.shadergraph` is in the manifest). The menu camera uses the default
    renderer like every other camera.
  - **Lighting and post:** one warm directional sun with soft shadows, trilight ambient (sky
    blue above, warm below), linear fog as distance haze, the `FS000_Day_05` skybox (Sahan's pick). The camera
    has post-processing and SMAA on; a global Volume uses `Art/Rendering/MenuVolume.asset`
    (neutral tonemapping, bloom, colour adjustments, white balance, shadows/highlights tint,
    vignette, and Gaussian depth of field that keeps the characters sharp and blurs the street
    from about 20 m out; Sahan tuned that and the tint in the Inspector, and the code now carries his values). `EnsureVolumeProfile` rewrites the values on every build: tune them in code.
  - Not checked in a WebGL build yet: the Synty shader graphs, post-processing (see §7.2 for
    the earlier stripped-shader problem) and frame rate with about 3,800 renderers.
  - **Shadows in WebGL:** WebGL runs on the Mobile quality level. `Settings/Mobile_RPAsset` was
    raised on 2026-11-11 (Sahan's call) from a 1024 px hard shadow map to 2048 px with soft
    shadows, still one cascade over 50 m. The asset is shared, so the match gets the same.
  - **Hand edits and rebuilds.** `BuildMenuScene` regenerates the whole scene, so anything Sahan
    changes in `Menu.unity` by hand must be copied into `MenuSetup` or the next rebuild loses it.
    On 2026-11-11 that was three palms at the far end of the street, the skybox and the tower's
    position; all three are now in the builder. Before rebuilding, check the open scene for
    unsaved or uncommitted changes (AGENT_TOOLING §6).
  - The meadow backdrop is gone. Its pieces are still in the project but unused:
    `Shared/Menu/MenuGrassField`, `Art/Models/Props/SM_Menu_*`, the `Menu*` materials.
- **Characters:** three `Shared/MenuFighter` objects, each a Palm City body
  (`SM_Chr_City_Male_01`, `SM_Chr_City_Male_02`, `SM_Chr_Rich_Male_01`; same humanoid setup as the
  Player prefab through `CharacterSetup.AddCharacter(visual, prefab)`). They hold no
  weapons (Sahan, 2026-11-11) and play the Synty Base Locomotion standing idle
  (`A_Idle_Standing_Masc`) from the one-state `Art/Animation/MenuIdle.controller`
  (`MenuSetup.EnsureIdleController`). A Mixamo idle was tried the same day and did not work. The Animator is disabled in the saved scene, so they stand
  in the T-pose there; `MenuController` enables it at runtime. `MenuFighter.Weapon` still exists:
  a fighter given a weapon would get the procedural hold as before.
- `MenuSetup.RenderPreview(file, withUi, howTo, width, height, lobby)` renders the open Menu
  scene with the UI on top to a PNG, posing the characters for the shot and reloading the scene
  afterwards. `lobby: true` draws the lobby instead: all twelve slots, a tag over each, the panel.

### 9.4a The lobby, on the menu street

Built 2026-11-11 after Sahan's mockup; **approved by him the same day** after playing it in the editor. It replaces the
warm-up pen as the place players wait and pick their number.

- **What the player sees:** PLAY or HOST GAME → the buttons give way to the lobby panel at once
  (small logo, LOBBY, the six-number picker, under it a strip with the tier each roll 1–6 would
  give the picked number (`Lobby/Tiers/R1…R6`; "TIER n" is `TierRule.Rank` + 1 under the match's
  rule, rewritten by `LobbyController.DrawTiers` when the pick changes: `Lobby/Tiers/Frame`
  slides to the picked roll, colours fade, and cells whose tier changed hop in a ripple outward
  from the pick),
  "MATCH STARTS IN" with a bar at the bottom centre by your character's legs (moved there on
  2026-11-12) with EXIT under it (an underlined word, back to the main menu; it replaced BACK in the
  left column), a player count top right); the street, the camera and the character in front do not change, and there is no
  loading screen. The panel reads "Connecting..." until the player has spawned. They stand
  front and centre; every other waiting player, human or bot, is one of the street's characters
  with a tag over the head: name, and the lucky number in a yellow badge ("?" until one is
  chosen). Bots pop in one at a time. At zero the street is gone and the match is on screen.
- **How:** the menu scene is not left. `MenuController.Awake` moves the whole street 2 km from
  the origin (`LobbyController.StageOffset`; nothing in that scene is static), because Main's
  map sits at the origin. As the menu opens, `ClientBootstrap.EnterMenu` loads `Main.unity`
  additively (it lands on the second frame, so the stall is part of start-up). In the
  `sceneLoaded` callback, before anything of Main is drawn,
  `MenuController.AttachMain` makes Main the active scene (the session needs that: Netcode in
  single-scene client synchronisation keeps the active scene if it is the one the server names,
  and instantiates spawned objects into it), copies the menu scene's render settings (skybox,
  trilight ambient, fog, sun) over Main's, and switches Main's cameras, audio listener,
  directional lights and global volumes off. `MenuController.GameCamera` is Main's camera for
  as long as `Camera.main` is the street's. So the whole time the menu is up, Main and an idle
  NetworkManager sit underneath it. On PLAY, `MenuController.EnterLobby` adds a
  `Client/LobbyController` that takes over the menu's UI instance and its characters, and
  `ClientBootstrap.Launch` starts the session. When the local avatar's `InRound` turns true, Main
  gets its own settings and components back (`MenuController.ReleaseMain`) and the menu scene is unloaded, taking the
  MenuController, the LobbyController, the UI and the EventSystem with it.
- **Netcode must not see the street.** A host hands every loaded scene to joining clients;
  `ClientBootstrap.KeepStreetOutOfSync` sets `NetworkSceneManager.VerifySceneBeforeLoading` to
  refuse `Menu` on every peer.
- **Slots:** `MenuSetup.Slots` places twelve characters (`Slot_00` … `Slot_11`, each a
  `MenuFighter` with a different Palm City body). The first is the main menu's
  character (there were three until 2026-11-13); the rest are saved inactive. In the lobby you are always `Slot_00`; the others
  take the lowest free slot as they appear and give it back when they leave. Each is dressed in
  its occupant's outfit (§9.4b), so the slot's own body only shows in the main menu.
- **Tags:** screen-space, in `UI_Menu`'s `Lobby/Tags` layer, cloned from `Lobby/Tags/Tag`. From
  the low menu camera the back rows are half hidden and their tags would land on the faces in
  front, so `Shared/Menu/LobbyLayout.ResolveTags` keeps a tag over its own head unless a nearer
  character has a tag in the same column, and then stacks it on top of that one. The preview
  uses the same function.
- **Input and HUD:** while `LobbyController.Showing`, the HUD is hidden and
  `LocalPlayerController` neither moves nor fires; keys 1–6 and the panel's buttons pick the
  number (`PlayerAvatar.PickLuckyNumber`, always granted outside a match).
- **Joining during a match:** the same lobby, reading "A match is running. You are in the next
  one." with the time the match can still last. Watching that match from the lobby is not built.
- **Opening Main.unity directly** in the editor has no street and so no lobby: the HUD shows
  over the pen as before the change, keys 1–6 pick the number, and the session still returns to
  the menu after the results.
- **Unverified:** the in-place transition has not run in Play mode or in a WebGL build. Open
  risks: the menu's second frame takes about a second (Main loading), which in the browser may
  show as a stalled first frame; both scenes are in memory for as long as the menu is up; the street's reflections come from Main's environment,
  not its own; the far slots are partly hidden behind the near ones.

### 9.4b Character screen and outfits

Built 2026-11-11 after Sahan's mockup; **approved by him the same day** after trying it in the editor.

- **Menu item CHARACTER** (between HOW TO PLAY and HOST GAME) opens "Choose your look": six
  outfit portraits, the name of the one picked, EQUIP, BACK. The front character stands alone
  on the street, wears whatever is picked, and turns when the street is dragged. EQUIP saves
  the choice on this machine (`PlayerPrefs` key `outfit`); BACK without EQUIP puts the equipped
  one back on. `Client/CharacterScreen`, panel `Character` in `UI_Menu` (`MenuSetup.BuildCharacter`).
- **20 outfits, other Synty packs (2026-11-13, not yet approved):** the grid is four to a row in
  a scrolling window (`Card/Outfits` is a `ScrollRect`, cells under `Card/Outfits/Content`;
  `MenuSetup.RebuildOutfitGrid()` rebuilds only that). Six outfits are Palm City's (Drifter, Clubhouse, Surfer and Local were taken out and the
  list reordered: a free man and a free woman first, then dearer as it goes); the other
  fourteen are characters of Battle Royale, Horror Carnival, Samurai (fixed-scale variants),
  Ancient Egypt, Fantasy Kingdom and Sci-Fi Horror. Those packs have the same skeleton as ours
  (same bones, same proportions; the older ones only name the fingers differently), so such a
  character is an `OutfitBody`: its skinned mesh bound to our rig's bones by name by
  `OutfitCatalog.Apply`, with the rig's own meshes switched off. Bones only it has (the King's
  cape) are made under the rig bone they hang from. Only the files those characters need were
  copied in from a scratch project (about 38 MB under `Assets/Synty/`). Prices by index are in
  `SkinShop`. `OutfitSetup.RenderLineup` renders all of them whole (`Docs/Preview/outfits.png`).
  The two clowns are last and dearest. An outfit not owned says only "Locked" under its name
  (the button has the price, the corner the cash). "Drag to rotate" is gone: Sahan's turn icon
  (`UI/Sprites/Menu/Turn.png`, `Character/TurnMark` in the prefab) sits over the character
  instead, placed once when the screen opens above the spot the character stands on, so it
  does not move with the idle animation. The main menu shows only the player's character
  (`Slot_00`); `Slot_01` and `Slot_02` are saved inactive like the rest, for the lobby.
- **What an outfit is:** every Palm City character prefab is the same rig carrying all 22 of
  the pack's skinned meshes with one switched on, plus rigid pieces (hat, hair, beard) on the
  head bone. `Shared/Player/OutfitCatalog` (`Data/Resources/OutfitCatalog.asset`, built by
  `Editor/OutfitSetup.Build()` from six pack prefabs) records, per outfit, which skins are on,
  their material, and the rigid pieces; `OutfitCatalog.Apply(character, index)` puts one on any
  Palm City character. The portraits (`UI/Sprites/Outfits/Outfit_NN.png`) are rendered by the
  same builder. The list is append-only: its order is saved on players' machines and sent over
  the wire.
- **The match body changed to make this possible:** the Player prefab is now built from the
  Palm City rig (`CharacterSetup.CharacterPrefabPath` = `SM_Chr_City_Male_01`), not the Battle
  Royale pack's `Character_ToplessMale_01`. The weapon hold reads humanoid bones and came out
  the same in `CharacterSetup.RenderPosePreview` (assault rifle checked; the other weapons were
  not looked at one by one).
- **Sync:** `PlayerAvatar.OutfitIndex` (byte, server-written). The owner sends its equipped
  outfit once when it spawns (`PickOutfit`, accepted outside a match); bots get a random one.
  Any value is valid: it is wrapped by the catalog's length where it is applied, so the server
  never needs the catalog's size. `Client/PlayerView` dresses each avatar and re-collects the
  renderers the hit flash tints; `LobbyController` dresses the street characters the same way,
  so the lobby shows everyone's real outfit (your own slot uses the saved choice directly).
  Protocol version 4.
- **Unverified:** all of it in Play mode. In particular outfits changing on an animating
  character, hats and hair on other players in a match, and the hold of weapons other than the
  assault rifle on the new rig.

### 9.4c The escape menu of a match (`Client/PauseMenu`)

Esc opens and closes it whenever the local player is on the map (the lobby has EXIT instead).
Nothing pauses: the match runs on behind it, only clicks stop firing and stop switching the
spectated player (`PauseMenu.Open`). A card in the middle of the screen after Sahan's mock-up of
2026-11-13: the title MENU, VOLUME with a slider in steps of 5% (`GameAudio.SetVolume`, kept in
PlayerPrefs; a master volume on `AudioListener`, next to the M mute), LEAVE MATCH (`ClientBootstrap.LeaveToMenu`, a disconnect; the
server splits the cash of someone who leaves alive as on a death, `ServerCombat.Forget`), "ESC to close".
- Built in code on its own overlay canvas (sorting order 500), on the ClientBootstrap object;
  there is no prefab. The card sprite, the font and the button are borrowed from
  `Resources/UI_Menu` (`Character/Card`, `Buttons/HowTo`), so a menu UI rebuild that renames
  those changes this menu too.
- Sizes are the mock-up's scaled to 1920 x 1080: card 532 x 366. LEAVE MATCH is a brighter green
  than the menu's buttons so it stands out from the card.
- The slider's knob is a disc drawn at run time; Unity's built-in knob sprite is editor-only.
- To look at it without playing, add the component to a temporary object in the editor and
  invoke its private `Build` by reflection, switch the canvas to the scene camera and render.

### 9.4d The match result card (`Client/MatchResultCard`)

After Sahan's mock-up of 2026-11-13. One second after the local player is eliminated (the body
falls first) a card comes up over the dimmed map: ELIMINATED, "YOUR
PLACEMENT #n OF m" (`Placement`, `ParticipantCount`), GOLD COLLECTED with a coin (`Banked`: the
share kept on dying, everything on winning), ELIMINATIONS (`Kills`) and SURVIVED, then SPECTATE
and MAIN MENU. Whoever is still standing when the match ends gets it one second into Results
(which last 8 s), headed VICTORY! for the winner and TIME'S UP for the other survivors at the
time cap, with MAIN MENU only.
- **SPECTATE** closes the card and starts spectating. Until it is pressed
  (`MatchResultCard.Holding`: from the death until the card is dismissed) `SpectatorController`
  keeps the camera on the player's own body and ignores the switch keys; on release it goes
  straight to the killer, or the nearest survivor. **MAIN MENU** is `ClientBootstrap.LeaveToMenu`, the same disconnect as the
  escape menu's LEAVE MATCH.
- **Once per match**, purely local, nothing sent. SURVIVED is measured on the client from the
  moment the round took the player in. Someone already dead when first seen gets no card.
- **While it is up** (`MatchResultCard.Open`): the HUD is hidden (so the "Eliminated by" line,
  the spectate strip and the results text do not sit under it), clicks do not switch the
  spectated player or fire, and the escape menu cannot open; Esc does nothing until a button is
  pressed. An escape menu that is open when the card is due closes. After SPECTATE, Esc is the
  escape menu again.
- **Animation:** the card pops with a small overshoot, its five rows fade and rise in one after
  another, the gold counts up and lands with a bump. Unscaled time.
- Built in code on its own overlay canvas (sorting order 480, under the escape menu's 500), on
  the ClientBootstrap object; no prefab. Card, font and buttons are borrowed from
  `Resources/UI_Menu` as in §9.4c (`PauseMenu.Box` / `Line` are shared). The coin is drawn at
  run time; the game has no coin art.
- To look at it without playing: in the editor add the component to a temporary object, invoke
  its private `Show` and `Draw` by reflection, switch the canvas to the scene camera and render.

### 9.5 The map: the meadow (`MeadowMapSetup`, in `Main.unity`)

Since 2026-11-12 (Sahan's mockup; built, awaiting his play test). `MainSceneSetup.Map` picks the
map: `Meadow` (current), `Demo` (§9.5b) or `Town` (§9.5a). The last two were made for a 200 m
square; going back needs `PlayArea.ArenaHalfExtent = 100` and the old circle numbers.

- **Size:** 120 m square (`PlayArea.ArenaHalfExtent` 60). Circle: start radius 85, centre spread
  20, phases to 46 / 27 / 13 / 5 / 0 with the old timings (`MatchConfig` defaults, written into
  the asset by `RebuildWorld` and `BuildMainScene`). The map (§9.3) covers the square plus 8 m.
- **Look:** an even, clean green floor after Sahan's second mockup (2026-11-12), then, at his
  request the same day, sand sections and Palm City pieces so the match shares the menu's
  seaside-town look. No flowers.
- **Colours** of the floor, fence and rocks are calibrated against pixel samples of that mockup
  (floor 90/122/45, fence rail 146/106/75, lit rock 127/123/118, as sRGB 0..255): render with
  `RenderScenePreview`, average the same regions, scale the albedo by the ratio. Rocks wear our
  own flat light-grey `MeadowRock` material, since the pack's rock grey is much darker.
- **Ground:** one flat Unity Terrain at y = 0, 208 m across (44 m of margin for the palm belt and
  the pen), data in `Scenes/Main_Terrain.asset`, 2048 px alphamap. Three layers in `Art/Terrain`
  (grass, a slightly lighter grass in broad faint patches, sand); their textures are painted in
  code on every build, the layer assets (tile size) are written once. Sand is the tracks that
  join neighbouring islands, a ragged section 7 to 11 m in radius round every fourth island,
  and a pad under some of the others (`MeadowMapSetup.SandAt`).
- **Cover is obstacle sections** (Sahan, 2026-11-12: no single props dropped at random; each
  obstacle is a designed set piece of many items, placed whole and turned at random).
  `Editor/SectionSetup` lays out 13 of them and saves each as `Prefabs/Sections/Section_*.prefab`:
  BusStop, ParkedCars, DeliveryDrop, BackAlley, RoadWorks, MarketRow, JuiceBar, FountainSquare
  (town), BeachCamp, LifeguardPost, BonfireCircle, PalmRocks, SurfTrip (beach). Each has one or
  two big masses that are the cover (a vehicle, a billboard, dumpsters, boulders, a crate stack),
  medium pieces round them and small things lying about; 8 to 11 m across. In a section +Z is
  the front. Shots fly at 1.2 m, so a piece is cover from about 1.6 m up. Small things (bags,
  towels, boards) have no collider.
  - **The prefabs are written only when missing**, so Sahan can rearrange a section by hand in
    the prefab and it survives map rebuilds. Lucky Number → Setup → Rewrite Obstacle Sections
    (or `SectionSetup.Build(true)`) rewrites them from code and loses hand edits.
    `SectionSetup.RenderSheet(file)` renders all of them to one image.
  - No hedges, topiary or other plant walls (Sahan, 2026-11-12).
  - **Placement** (`MeadowMapSetup.PlaceIslands`): 37 islands from a fixed seed
    (`System.Random(2026)`), at least 16.5 m apart, none within 6 m of the middle
    (`PlayArea.SpawnAnchor`). Each kind comes round before any repeats; JuiceBar and
    FountainSquare half as often. Every fourth island is a beach section in a wide stretch of
    sand; the others stand in the grass, about one in three on a pad of sand its own size.
  - Instances sit under `Map/Cover`, which carries one Not Walkable `NavMeshModifier`. A change
    to a section's colliders needs a map rebuild for the NavMesh (which is the playable ground).
    Tall palms are hidden by `SightClearer` when they cover the player.
- **Grass** (`Art/Models/Meadow`, built in code): low tufts, each a rosette of curved leaves that
  fan out and droop; every normal points up, so it takes light as the floor does. It covers all
  the green and none of the sand (Sahan, 2026-11-12): `MeadowGrassTile_1..4` (2.5 m, 16 tufts)
  on every grid square clear of sand and cover, out to 5 m beyond the fence, and
  `MeadowGrassPatch_1..4` (1.5 m round) singly in squares the sand or a prop cuts into. About 9,000 objects under `Map/Grass`, deliberately not
  static (static batching would bake that many mesh copies into the build); frame rate with
  them is unmeasured. The first model's upright blades were rejected ("pointed upwards which
  makes it ugly"); so were the packs' grey-green tufts. No pebbles, no flowers.
- **Edge:** invisible walls on the square, a wooden post-and-rail fence just outside
  (`MeadowFence_1..3`, built in code, material `MeadowFenceWood`), a belt of Palm City palms
  and flowering bushes behind.
- **Lighting and grade:** `MeadowMapSetup.ApplyLighting` (a high, near-white sun from the
  camera's left, trilight ambient, the menu's skybox) and `Art/Rendering/MeadowVolume.asset`
  (neutral tonemapping and small amounts of exposure, contrast, saturation, bloom and vignette),
  written once and then tuned in the Inspector. `RenderScenePreview` draws with post-processing.
  The street-level hold (`PlayArea.StepOnGround`) still applies; on this map it only keeps
  players 0.5 m off cover and inside the square.
- Rebuild: Lucky Number → Setup → Rebuild Map Only. Last bake: 98% walkable, all of it reachable.

### 9.5b The earlier map: the Palm City demo scene (`DemoMapSetup`)

**Current map (2026-11-11, `MainSceneSetup.UseDemoMap = true`): the Palm City pack's own Demo
scene.** Sahan wanted the detail of the pack's promo shots, which are that scene, and dropped
the WebGL requirement for it. The code-built seafront town described further down
(`MapSetup` + `MapAssets`) is kept as the fallback when the flag is false.

- **Build:** `MainSceneSetup.RebuildWorld()` (menu: Lucky Number → Setup → Rebuild Map Only).
  `DemoMapSetup.Build` opens `Synty/PolygonPalmCity/Scenes/Demo.unity` additively, *moves* its
  content roots into `Main.unity` (prefab links kept; the Demo scene is never saved), and
  shifts them by `DemoMapSetup.Offset` (-30, 0, -60) so a 200 m square of it sits on the play
  area: the city north of the canal, the bridge and marina, the mansion estate and the golf
  clubhouse to the south. About 25,500 renderers and 17,300 colliders; `Main.unity` is 62 MB.
- **Look:** the Demo scene's sun, ambient, sky dome, water, reflection probe and global
  post-processing volume come with it; its fog is switched off (tuned for street level).
  `ApplyMapLook` still turns on camera post-processing, the Decal feature on `PC_Renderer`
  and the depth / opaque textures on `PC_RPAsset` (the water and decals need them).
- **Boundary:** invisible walls on the square's four sides; a wire fence is drawn only where
  the edge crosses open ground near street level (153 panels).
- **Street level only (Sahan, 2026-11-11: no walking on water, no other elevations):** play is
  on ground between `PlayArea.MinGroundY` (-0.8) and `MaxGroundY` (1.7); the mansion's terrace
  (about 1 m) is inside. Two `NavMeshModifierVolume`s under `World/Boundary` cut everything above
  and below out of the bake, so the NavMesh *is* the playable ground. Every avatar's owner,
  human or bot, holds itself to it in `PlayerAvatar.Move` via `PlayArea.StepOnGround` (NavMesh
  raycast, slides along the edge). So water, shores below the band, roofs, upper floors, ramps
  and closed-off interiors cannot be walked into; the edge is invisible. The NavMesh keeps
  0.5 m off walls, so players do too.
- **Changed in the demo content (`DemoMapSetup.StreetLevelOnly`):** the drawbridge's two
  leaves are lowered flat (the one crossing between city and estate, 10 m wide); colliders on
  everything with a `Water_` material are removed (the sea plane had one at y = -2.7, which
  people walked on); the mansion estate's gate doors are swung open (its only entrance); car
  park barrier arms lose their colliders. A catch floor stays at y = -3.9 (`WadeFloorY`).
- **Seeing the player (`Client/SightClearer`, called by `FollowCamera`):** pieces of the map
  between the camera and the followed player (walls on the line of sight, and roofs, upper
  floors and palm crowns near it) are switched to shadows-only and restored afterwards.
- **Spawns and NavMesh:** `PlayArea.SpawnAnchor` (-30, 0, 25), on the city's main street,
  replaces the old crossroads constant in `MatchDirector` and the bake check. Last bake: 58% of
  sampled points on the NavMesh, 88% of that reachable from the anchor (the rest is building
  interiors with no open door), 14/24 spawn ring points within 5 m (the others fall in the
  river; `SnapToNavMesh` looks further). The check also fails if the water is walkable, the
  bridge or estate gate is not passable, or any NavMesh point lies outside the band.
- **Pen:** unchanged, at `PlayArea.PenCenter`, which falls on the road south of the estate.
- **Not done:** one river crossing only; no visible barrier at the water's edge or at the
  foot of ramps; nothing here has been played.

### 9.5a The fallback map: code-built seafront town (`MapSetup` + `MapAssets`)

The map is a seafront town built from the Synty POLYGON Palm City pack (2026-11-11; it replaced
the Battle Royale pack town, which Sahan did not like). Same size and constants as before: a
200 m square, `PlayArea.ArenaHalfExtent = 100`, pen and match numbers unchanged.

- **Rebuild:** `MainSceneSetup.RebuildWorld()` (menu: Lucky Number → Setup → Rebuild Map Only)
  replaces only the `World` root (map, pen, NavMesh) and the lighting in the existing
  `Main.unity`; network objects, player prefab, weapons and match config are untouched. It
  refuses to run in Play mode or with unsaved scene changes. `BuildMainScene()` still builds
  everything from scratch and uses the same map.
- **Ground:** an asphalt plane under the land, and raised boxes cut on a grid for the land, so
  roads are the gaps in the land (`MapSetup.Roads`, all 10 m wide with a 2.5 m pavement). The
  boxes are the floor people stand on; the map root is lowered by the kerb height (0.1 m, the
  pack's kerb), so the land's surface is y = 0. What is *seen* is the packs' own pieces
  (`MapSetup.BuildTiles`): two-lane road pieces with markings, plain asphalt and zebra
  crossings at junctions, kerbed pavement tiles round every block, pavement tiles over the
  rest of the paved land, asphalt car parks. About 2,850 tiles, merged by
  `MapAssets.BakeChunks` into about 100 meshes (`Art/Models/Map/Ground_Tiles.asset`). Lawn and
  sand are the land boxes with the pack's tiling `Grass_Triplanar_01` / `Sand_01` materials.
- **Lawns (`MapSetup.BuildScatter`):** about 12,000 of the pack's grass clumps, thick in
  patches, merged into `Art/Models/Map/Ground_Grass.asset`; flower bushes in drifts, low
  stones, and kerbed planter strips along the edges of the paved blocks.
- **Sea:** the pack's `Water_Mat_Basic` on a flat quad over a sand bed that slopes from the
  shore down to 18 m. The shader shades by depth, so it needs the bed, and it needs the depth
  and opaque textures, which `ApplyMapLook` switches on in `Settings/PC_RPAsset`.
- **Detail (`MapSetup.BuildDetail`):** manholes, litter, leaves, and the pack's grime and crack
  decals projected on to roads and paving. Decals need the Decal renderer feature, which
  `ApplyMapLook` adds to `Settings/PC_Renderer` (not to the mobile renderer).
- **Look (`MainSceneSetup.ApplyMapLook`):** a global volume `Art/Rendering/MapVolume.asset`
  (neutral tonemapping, light bloom, colour adjustments, white balance, vignette; written once,
  then Sahan's to tune) and post-processing with SMAA on the match camera.
- **Target:** desktop. Sahan dropped the WebGL requirement for the map on 2026-11-11 in return
  for detail; decals, the water shader and post-processing are not set up for the mobile /
  WebGL pipeline asset.
- **Layout:** Main Street and Palm Avenue cross at `MapSetup.Crossroads`; North, South
  and West Street make a ring with Ocean Drive (x 55–65). East of it: promenade, beach, a
  pier, the sea. Inside the ring: shops, car park, gym and court (NE); fountain plaza,
  restaurant, diner (NW); car yard, parking lot, back-street shops (SW); park with courts
  (SE). Outside: restaurant terrace, shops and car park (N), beach car park and market (S),
  hedged gardens (W).
- **Buildings (`MapAssets.ImportAll()`):** the pack has only modular pieces, so the assembled
  buildings are taken from its Demo scene and baked to `Prefabs/Map/Map_*.prefab`: one merged
  mesh per material (`Art/Models/Map/Map_*.asset`, about 139 MB as text) and a few box
  colliders over the footprint. Buildings are solid; nobody goes inside. Vehicles, boats and
  the Ferris wheel are baked the same way with one box each. A 300-piece shop becomes
  about 20 renderers.
- **Height rule:** the camera looks north from above, so anything tall hides whoever stands
  north of it. Only low buildings (`MapAssets.Buildings`) and short palms stand inside the
  fence; towers (`MapAssets.Towers`), tall palms and the Ferris wheel stand outside it or
  against a building.
- **Boundary:** a fence on the north, west and south sides (panels are for show; one invisible
  3 m wall per side blocks). The sea closes the east: waist-high invisible blocks over the
  water from x = 87.5, except the pier, which is walkable out to x = 97.5. Shots cross them.
- **Pen:** a separate fenced 10 m square outside the map (`PlayArea.PenCenter`), same fence and
  invisible walls. Players only move between pen and map by teleport.
- **NavMesh:** baked from physics colliders inside a volume covering the map and the pen. Every
  prop with a collider carries a Not Walkable `NavMeshModifier`. The build logs how much of the
  map is walkable and reachable from the crossroads and fails loudly if `MapSetup.SeaProbe`
  is walkable, the pen is not, or the far side of the fence is reachable. Last build: 88%
  walkable, 100% of that reachable, 24/24 spawn ring points, 3,857 renderers, 1,455 colliders.
- **Spawns:** ring points at 75 m; `MatchDirector.SnapToNavMesh` only accepts ground with a
  complete path to the crossroads (points that land in the sea are moved inland).
- **Lighting:** the menu's skybox (`FS000_Day_05`), warm sun and trilight ambient, no fog.
- **Previews:** `MapSetup.RenderPreviews()` (with `Main.unity` open) writes a plan, an overview
  and game-camera shots to `Docs/Preview/map_*.png`.
- The Battle Royale pack is still used for the character and weapons, not for the map.

## 10. Testing

### 10.1 Unit tests (EditMode, `unity test`)

Existing (48 tests, run with `unity command test run --mode editor --filter-type assembly
--filter Game.Tests.Editor` while the editor is open):

- `LaunchArgsTests`, `FireRulesTests`, `ProjectileMathTests`, `MatchRulesTests`.
- `TierRuleTests`: all 36 (lucky, roll) combinations for each of the three variants.
- `LuckyNumberRulesTests`, `TierPoolTests` (only its own entries; respects weights), `SpreadTests`.

- `CircleScheduleTests` (never grows, holds then shrinks, default fits the time cap),
  `CountdownRuleTests` (human count → seconds, placement).
- `PowerUpsTests` (a pad survives the wire; five pads get each power-up once; shield, damage
  boost, who may collect what). 65 tests in all (2026-11-12).

### 10.2 PlayMode / integration

- Host starts, 11 bots spawn, a round completes within the time cap with one winner.
- A second virtual player connects, receives the same `currentRoll`, gets a weapon from
  the tier its lucky number implies.

### 10.3 Manual milestone checks (performed by Sahan on agent request)

- Browser → VPS connection by hostname (M0).
- 12 slots at 30 Hz: server CPU and bandwidth; client frame time on an integrated GPU.
- WebGL build size.

## 11. Milestones

| #  | Milestone                                                                 | Done when |
|----|---------------------------------------------------------------------------|-----------|
| M0 | Network skeleton: NGO + WebSocket transport, assembly split, server build with `-port`, Caddy on VPS | WebGL build on laptop B joins the VPS by hostname and sees a cube move that laptop A moved |
| M1 | Networked player: move, aim, fire (hitscan in M1, replaced by projectiles 2026-11-08), damage, death, respawn in pen. Also tune remote NetworkTransform interpolation (M0 default LegacyLerp + 0.1 s smoothing makes remote players ease to a stop; try Lerp/SmoothDampening and ~0.03 s). | Two Multiplayer Play Mode players can kill each other |
| M2 | Bots as the same prefab, NavMesh arena blockout, HUD skeleton             | Press Play alone → 11 bots → someone wins |
| M3 | Dice, tiers (all three variants), pools, timed swap with telegraph        | Weapons change for everyone on the same beat; HUD shows roll and countdown |
| M4 | Circle, round state machine, warm-up pen, results, auto-loop             | Server runs rounds unattended for an hour |
| M5 | Art pass: Synty, VFX, audio, HUD look (roll die)                        | Looks like the pitch; build < 60 MB |
| M6 | Polish, playtest, tune interval/tiers/pools, itch page, server hardening  | Shipped |

Networking and architecture are front-loaded by design. Art is last by design.

**Status 2026-11-10 (evening):** M0–M4 complete and approved, except M4's "done when": the
one-hour unattended server run and the 12-player CPU / bandwidth numbers are still owed (they
need a Linux Server build of the current branch on the VPS). Done from M5: the Synty character
with locally driven animation, the procedural weapon hold, weapon models (§9.2; the Flat Kit cel
shading that came with them was removed on 2026-11-11, §9.1), the HUD restyle (§9.3; the luck strip became a roll die on 2026-11-12; built,
awaiting Sahan's play test) and the main menu (§9.4; Palm City street, own renderer and post-processing, restyled UI; approved 2026-11-11). M5 still owns: arena dressing and palette, post, combat feedback
and VFX (muzzle flash, hit and kill feedback, swap moment), audio (roll rattle, tier stingers,
weapon sounds), a death animation, a rounder HUD font, weapon icons in the kill feed (needs the killing weapon replicated)
and a crosshair. M6: tuning, itch page, server hardening.

**Status 2026-11-13:** audio is built (§6.1). Still owed from M5: combat VFX (muzzle flash, kill
feedback, the swap moment), a death animation, a crosshair. The newest line of work is the branch
`menu-lobby`; see PROGRESS.md.

**Branches:** `main` holds everything up to the muzzle fix. `m4-circle-round-flow` (off main)
adds M4. `hud-restyle` (off the M4 branch) adds the HUD restyle and the hidden connect panel;
it is the newest line of work. Neither is merged into `main` yet: ask Sahan before merging.
What was actually built, by date, is in [PROGRESS.md](PROGRESS.md).

## 12. Risks

| Risk                                                       | Mitigation |
|------------------------------------------------------------|------------|
| wss by hostname fails through UnityTransport in WebGL      | Prove in M0; fallbacks in 4.2 |
| Linux Dedicated Server module missing / build fails on Mac | Module `linux-server` installed 2026-11-07. The first Linux build fails with "Unable to find an Linux Sysroot" while the editor auto-installs `com.unity.toolchain.macos-arm64-linux` and `com.unity.sdk.linux-x86_64`; simply build again. Never add the legacy `com.unity.toolchain.*-linux-x86_64` / `com.unity.sysroot` packages alongside (GUID conflicts). |
| WebGL build > 60 MB                                        | Import Synty selectively, Brotli, strip unused shaders/variants |
| Twelve NetworkTransforms saturate WebSocket bandwidth      | Lower send rate to 20 Hz, quantise positions; measured at M2 |
| Bots get stuck / round never ends                          | Hard 2-minute cap; bots always drift to circle centre |
| Editor Safe Mode blocks the Unity CLI                      | Fix compile errors first; see AGENT_TOOLING.md |
| Single server region → high ping for half the judges       | Accept for jam; note in itch description |
