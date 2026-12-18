# Lucky Royale — Game Design Document

(The game was called "Lucky Number" until 2026-11-13; the theme of the jam is still Lucky Number, and code, menus in the editor and the server's file names keep the old name.)

Working title: **Lucky Number** (alternatives to consider: *Roll Royale*, *Snake Eyes Arena*).
Jam theme: **Lucky Number**. Target: Unity Game Jam entry and a portfolio piece.

Status: design agreed in discussion on 2026-11-07. Items marked **OPEN** are deliberate
playtest decisions, not gaps.

---

## 1. One-sentence pitch

An online top-down battle royale for 10–12 players where everyone's weapon is decided by
one shared die roll every few seconds. Your luck can change in an instant, and so can who
is chasing whom.

## 2. Pillars

1. **Shared fate, private outcome.** One public die roll produces a different result for
   every player. Everyone sees the same number land; what it means is personal.
2. **Reversals over fairness.** Wildly unequal matchups are the point. The rock-versus-RPG
   moment and the sudden flip of who is running are the memories we are designing for.
3. **Chaos that reads.** Ten-plus players, short matches, constant weapon churn, but every
   player can always answer: what do I have, what do they have, when is the next roll.
4. **Playable alone at 3 a.m.** A judge who opens the page by themselves gets a full
   12-player match within seconds. Bots fill every empty slot. There is never a waiting
   screen that depends on other humans.

## 3. Core loop

```
Open page → Main menu → PLAY
          → Lobby on the menu street (pick lucky number; players and bots walk in)
          → Countdown hits zero with 12 in the lobby, drop into arena
          → Die rolls on a timer; everyone's weapon swaps; circle shrinks
          → Last player standing wins
          → Results screen → back to the main menu; PLAY for the next one
```

Match length target: **3–4 minutes**. (Changed by Sahan on 2026-11-11: the lobby moved from a
warm-up pen in the game scene to the main menu, and a match now ends at the menu, not in an
automatic next round.)

## 4. The lucky number mechanic

### 4.1 Choosing a number

- Each player picks a lucky number **1–6** in the lobby. It locks when the match
  starts and lasts the whole match.
- Numbers **repeat** across players. With 12 players and 6 faces that is unavoidable and
  desirable: every roll produces a few jackpots, several near misses and a crowd of misses.
- Assignment rule: you arrive with number 1 already selected, then **free choice, no limit** (changed by Sahan on 2026-11-11; there was a cap
  of 2 players per number). Only bots are restricted: each takes the number the fewest players
  hold, so the numbers stay spread out and every one is occupied.
- Other players' lucky numbers are **visible above their heads**. Knowing that the player
  in front of you is a 4 when a 4 just landed is a chase-or-flee decision with no extra
  systems.

### 4.2 The roll

- One global six-sided die. The server rolls; everyone sees the same result land at the
  same time.
- **Interval: start at 25 seconds** and tune. Shorter intervals mean more reversals per
  match; a 3-minute match at 25 s gives seven swings. **OPEN**: tune between 20 and 40 s.
- **Telegraph: 3 seconds.** The die visibly winds up (rattle, camera cue, rising audio)
  before it lands. This is where the interesting decisions happen: commit to the fight or
  bail before your gun turns into a stick.
- A visible countdown to the next roll is always on the HUD.
- **The first roll comes 10 seconds into the match** (Sahan, 2026-11-13), not as it starts.
  Until then everyone has bare fists; after it the rolls follow the normal interval.
- The swap happens **even mid-fight**. No grace period. The telegraph is the grace period.

### 4.3 Tiers

The tier rule is a single pure function `Tier(luckyNumber, roll)` and is deliberately
swappable. Three variants exist; the default for the first playtest is **three tiers**.

**Default — three tiers ("how close did it land"):**

| Result                    | Tier      | Odds |
|---------------------------|-----------|------|
| Roll equals your number   | Jackpot   | 1/6  |
| Roll is a neighbour (±1, wrapping 6↔1) | Near miss | 2/6  |
| Anything else             | Miss      | 3/6  |

Explains in one sentence, keeps a visible ladder, produces the stick-vs-RPG spread.

**Variant A — two tiers:** hit = Good, else = Bad. Maximum readability, maximum jackpot
moment, but most rolls put everyone in the same bucket and the game drifts toward
"king of the hill". Keep as a playtest option.

**Variant B — six tiers (original concept):** the number after yours is worst, each step
up improves, your number is best (lucky 6: 1→2→3→4→5→6 worst to best). Richest gradient,
hardest to read in the moment. Needs the HUD dial (see 7.2) to be viable.

**OPEN**: lock the tier count after the first playtest with real players. Build all three.

### 4.4 Weapons

- **No looting.** Weapons come only from the die and last only until the next roll.
- Each tier has a **pool**. On each roll the server draws one weapon per player from
  their tier's pool, so two players with the same lucky number can hold different things.
- **Ammo is a value lever.** A sniper with one bullet is a Miss-tier weapon. A pistol with
  30 rounds is Near-miss. Pools are data (ScriptableObjects) and are expected to change
  constantly during tuning.
- **Everyone always has a fallback melee** (punch/shove, low damage, short range). Running
  dry never means standing there with nothing to do.

Starting pools (first draft, expect heavy iteration):

| Tier      | Pool                                                                     |
|-----------|--------------------------------------------------------------------------|
| Miss      | Rock (3 throws), Stick, Knife, Frying pan, Sniper (1 round), Flare gun    |
| Near miss | Bow (12 arrows), Pistol (24), Revolver (12), Shotgun (6), Crossbow (6)    |
| Jackpot   | Assault rifle (90), Shotgun (20), RPG (3), Grenade launcher (6), Minigun (200) |

**As built in M3 (2026-11-10):** Miss = Rock (3), Bat, Machete, Frying pan, Sniper (1), Flare
gun (2); Near miss = Pistol (24), Revolver (12), Shotgun (6), SMG (40); Jackpot = Assault rifle
(90), Shotgun (20), RPG (3), Grenade launcher (6), Machine gun (200). The bow and crossbow are
out because the art pack has no models for them. The fallback melee is Fists, given
automatically when a weapon runs dry (no separate melee button). Numbers are untuned; the pools
live in `Assets/_Game/Data/MatchConfig.asset`.

**Better weapons are heavier (2026-11-13).** Each weapon has a run speed factor
(`WeaponDefinition.MoveSpeedFactor`), so whoever holds a good one can be outrun: fists, melee,
rock, flare gun and sniper 100%; pistol 95%, revolver 93%, SMG 90%, shotgun 88%; assault rifle
82%, grenade launcher 80%, RPG 78%, machine gun 72%. It multiplies with the speed power-up, and
goes back to 100% the moment the weapon runs dry and becomes fists. Changed the same day, none
of it play-tested: pistol fires every 0.25 s (was 0.2; it out-shot the rest of its pool), an RPG
direct hit does 100 (was 40, less than its own blast; the blast is 70, was 50), a grenade
launcher direct hit does 60 (was 30). The one hit by the round itself takes no blast on top.

Design intent per tier: Miss weapons are for hiding, baiting and comedy. Near-miss weapons
are competent and make most fights fair. Jackpot weapons make one or two players the
monster for 25 seconds and everyone knows it.

### 4.5 Power-up pads (added 2026-11-12)

Five pads lie on the map, like the pick-ups on the track in *Death Race*: walk over one to take
what it offers.

- **Where:** laid at random walkable spots when the match starts. A pad never moves after that
  (Sahan, 2026-11-13); one the circle has passed is out of play. One pad is always laid near
  the circle's centre, so one stays in play to the end; the others keep to the inner part of
  the circle, none by the edge.
- **Every roll** the five power-ups are shuffled across the five pads, so each kind is on the
  map exactly once and only where it lies is luck. Whatever players were holding ends.
- **Collecting:** the first player (or bot) to walk onto a pad takes it; the pad then stays
  empty for everybody until the next roll. One power-up per player at a time: taking
  a pad of another kind gives up the one held (changed 2026-11-13; before, a player who held
  one could not take another).

| Power-up       | Effect                                                              |
|----------------|---------------------------------------------------------------------|
| Shield         | Soaks up 50 damage (circle damage too), then breaks                 |
| Unlimited ammo | The held weapon uses no rounds (no use on a melee weapon or fists)  |
| Speed          | Runs 35% faster                                                     |
| Damage         | Every hit does 50% more                                             |
| Heal           | Full health at once. Not held; only somebody who is hurt can take it |

Infinite ammo for everybody was tried first and dropped the same day: with it the worst tier's
one-round Sniper beat most Jackpot weapons, because ammo is the lever that sorts the tiers (§4.4).

### 4.6 Chests and cash (added 2026-11-12)

Chests lie on the map from the start of a match. Cash is the one thing a player takes out of a
match; the die still decides the weapons.

- **Chests:** ten, placed when the match starts, more of them toward the middle of the circle.
  They never move and never come back. A chest the circle has passed is still there, for
  whoever dares.
- **Opening:** stand next to one and **hold E** for 2.5 seconds. "Open chest (Hold E)" stands
  over your head, where a name tag would be, and a bar fills under it (your own avatar wears
  no name tag: only other players and bots do; Sahan, 2026-11-13). You cannot walk
  while it does. Let go, get pushed off or die and it starts from nothing next time. The first
  player to finish gets the cash; the chest stays open and empty for everybody else. Others
  can see a chest being worked on: its lid lifts and shakes. (Sahan, 2026-11-12: opening at a
  key press was too easy.)
- **Look:** an orange hard case. A closed one gives off a few gold glints and rattles now and
  then; nothing floats over it (a gold "$" on top was turned down, 2026-11-12).
- **What is inside:** a random amount (50–150), worth more the further the circle has closed:
  +50% of that for every shrink that has started. The amount is decided at the moment of
  opening, so a chest left alone gets richer.
- **Jackpot:** if the die shows your lucky number at the moment the chest opens, it pays ×3. Everyone can
  see your number over your head, so they know when you will go for it.
- **Dying:** you keep 40% of what you carry (it is banked on the spot) and 60% falls on the
  ground as a pile. Anyone who walks over a pile takes it. Cash picked up is carried like any
  other and splits the same way again. Leaving the match counts as dying.
- **Winning:** the winner banks everything they carry. If the time cap ends the match, the
  other survivors bank the 40%.
- **The last drop:** when one human is left standing and cash lies on the ground, the match
  runs on for up to 10 seconds so they can collect it (Sahan, 2026-11-12). Nobody takes damage
  in that time, the die and the circle stop, and it ends as soon as the ground is clear.
- **Bots** open chests too (Sahan, 2026-11-13): a wandering bot with nobody in sight walks to
  a nearby closed chest and opens it the way a player does, and lets go if a fight starts.
  So a bot can carry cash and drops its 60% when it dies. Bots do not pick up piles.
- **On the map:** closed chests show on the Tab map as small gold boxes; an opened one is gone.
- **After the match:** banked cash goes to the player's permanent money (§4.7).

Numbers on `MatchConfig` under "Chests and cash".

### 4.7 Permanent money, leaderboard and skins (added 2026-11-13)

- **Wallet:** cash banked in a match is added to the player's wallet the moment it is banked
  (on dying, or on winning), whether or not they stay to the end. The game server keeps the
  wallets; there is no outside service.
- **Who a player is:** a random id made the first time the game runs on a machine and kept in
  its local storage. No account, no password. Clearing the browser's site data starts a new
  player with nothing. Real accounts are a post-jam job.
- **Name:** a player without a name is asked for one when the game starts: a card in the
  middle of the menu, "WELCOME! What should we call you?", one field and CONTINUE (Sahan's
  mock-up, 2026-11-13). The menu waits behind it. Up to 16 characters; it is the name over
  their head, in the kill feed and on the leaderboard. Two players may pick the same name;
  there is no word filter and no way to change it yet. A wallet from before the dialog shows
  its dealt nickname with four digits of the id ("Bolt #3F2A") until its player joins again.
- **Leaderboard:** a page of its own (Sahan's mock-up, 2026-11-13): RANK, PLAYER, GOLD, the
  eight who have collected the most in total, ranks one to three in gold, silver and bronze,
  your own row lit up and marked YOU. If you are ranked but not among the eight, the last row
  is you with your real rank. It asks the server again every time it is opened. It is reached
  from the LEADERBOARD button in the main menu's column, under CHARACTER. The card in the top
  right corner shows your name in large letters with your cash and rank in a small line over it.
  Buying skins lowers the balance, never the rank. (The page says "gold"; the match says "$".)
- **In a match the cash on the HUD is always your own**, also while you spectate: what you
  carry, then "YOU BANKED" once you are out.
- **Skins:** the character screen is also the shop. The first two outfits (a man and a woman) are free; the
  others cost $500, $1,200 and $2,500 of banked cash. An outfit that is not owned shows its
  price, and the big button reads BUY instead of EQUIP.
- **Not worried about cheaters:** the id is the only key to a wallet.

## 5. The arena

- **Since 2026-11-12 the map is an open meadow, 120 m square** (Sahan: "mostly flat, small
  obstacles for cover, grassy"; TECHNICAL_DESIGN §9.5). Flat grass with dirt tracks and small
  islands of cover: boulders, crates and barrels, ruined wall, logs. No buildings, no water.
  The points below describe the town maps that came before it and are kept as history.
  **OPEN**: map size, cover density and circle timing after the first play test.
- **Size: 200 m square (changed 2026-11-10).** The first design was a compact arena with first
  contact inside ~15 seconds; Sahan asked for a larger map ("it's a battle royale after all"),
  so it became a town. Since 2026-11-11 the map is a 200 m square of the Palm City pack's own
  demo city: streets and shops north of a river, a marina, and a mansion estate to the south
  (TECHNICAL_DESIGN §9.5). **OPEN**: with 12 players
  first contact comes much later; circle timing, round length and possibly player count need
  tuning in play tests.
- **One level, dry land only (2026-11-11).** Everyone plays on street level. Nobody walks on
  or into the water, and nobody climbs to another height: no roofs, upper floors, ramps or
  docks. You stop at the edge and slide along it. The river splits the map in two; the bridge,
  lowered flat, is the one crossing, so it is a deliberate choke point. **OPEN**: whether one
  crossing is enough, and whether the invisible edges need something to see (kerb, railing, buoys).
- **You cannot leave the map.** Invisible walls stand on all four sides of the square, with a
  wire fence drawn where the edge crosses open ground.
- **Readable cover.** Cars, crates, low walls, building corners. Cover is for Miss-tier
  players to survive a roll; it should be plentiful but never let someone hide for a
  whole match.
- **Clear routes and escape options.** Alleys and loops so that a reversal lets the new
  predator actually chase and the new prey actually run.
- **Shrinking safe zone.** Standard battle-royale circle; outside it you take steady
  damage. It shrinks on a fixed schedule aligned so the final circle is reached at roughly
  the 3-minute mark (currently closed at 3:02, round capped at 4:00).
- **No warm-up pen to play in (2026-11-11).** Waiting happens in the lobby on the menu street
  (§6). The fenced pen still exists in the scene, but only as the unseen place avatars stand
  until the match starts.

## 6. Players, bots and the round

- **Lobby size: 12 slots.** Minimum 10 to feel chaotic; bots guarantee the count.
- **Bots** are the same networked player prefab, controlled by the server. Behaviour:
  move toward the safe zone, pick fights when their weapon tier is higher than the
  target's, flee or hide when it is lower, wander otherwise. They pick lucky numbers to
  fill gaps.
- **The lobby (2026-11-11)** is the main menu's street. You stand in front; everyone else who
  is waiting stands around you with their name and lucky number over their head. Bots arrive
  one at a time at random moments of the countdown, under ordinary nicknames from the same
  list humans get, so it does not feel like a bot lobby. If the lobby is full and a human
  joins, a bot leaves to make room.
- **Countdown rule:** starts at 20 s the moment one human is present; each additional
  human shortens it; 12 humans start almost immediately. **OPEN**: 20 s is a first guess.
- **Joining while a match runs:** you wait in the lobby for the next one.
- **Where a match starts (2026-11-13):** everyone is placed at the rim of the map, spread
  evenly along it, so nobody starts next to anybody. A point outside the first circle is pulled
  inside it.
- **Run speed 3.78 m/s** (2026-11-13, Sahan's call: halved from 5.5 to 2.75, then raised by a
  quarter and by a tenth; 7 before 2026-11-12).
- **One life.** Eliminated players spectate (free camera or follow a random survivor) until
  the round ends, or leave.
- **Disconnect = elimination.** No rejoin. Short matches make this acceptable.
- **Results:** who won, in the middle of the screen, and nothing else (2026-11-13: the
  "luckiest" / "unluckiest" lines were dropped at Sahan's request). Your own placement, gold,
  eliminations and time are on the result card that comes up when you die or win. Then back to
  the main menu, where PLAY joins the next match.

## 7. Presentation

### 7.1 Visual style

- **Synty-style low poly** characters, props and environment.
- **Plain low-poly shading** (changed by Sahan on 2026-11-11): the packs' own materials with
  standard lighting, no cel bands and no outlines. Cel shading with outlines (Flat Kit) was the
  first plan and was built, then removed. Colourful, saturated, high contrast between players
  and environment.
- **Camera:** top-down at an angle (roughly 55–65° pitch), follows the player, slight pull-
  back when aiming. No camera rotation.
- Players are colour-coded and their lucky number floats above their head.
- **Outfits (2026-11-11):** a CHARACTER screen in the main menu lets a player choose one of six
  looks. It is cosmetic only, saved on their machine, and everyone sees it in the lobby and in
  the match. Bots wear random ones.

### 7.2 Feedback that must exist

- **Death is a ragdoll** (2026-11-13): a killed player goes limp and is thrown away from
  whoever killed them; the body lies where it lands. Bodies block nothing.
- **Menu ↔ match goes through black** (2026-11-13): a short fade when the lobby gives way to
  the match and when the results give way to the menu.
- **Esc in a match** opens a small menu (volume, LEAVE MATCH); the match runs on behind it.
  Leaving alive counts as dying for the cash carried (§4.6).

- **The roll is shown as a die** in the corner of the HUD (changed by Sahan on 2026-11-12; it
  replaces the luck strip of 2026-11-10): a 3D die that rests with the number last rolled flat toward the
  player, a ring round it that empties toward the next roll; it rattles through the 3-second
  warning, then tumbles and settles on the new number.
- **The HUD does not show tiers** for now (no Jackpot / Near miss / Miss label, pill or badge
  colour). Sahan has another idea for showing them and removed them on 2026-11-12.
- **Weapon swap moment:** flash, puff, short freeze or hit-stop, distinct sound per tier
  (sad trombone for Miss, fanfare for Jackpot). Everyone's weapon model swaps visibly.
- **Countdown** to the next roll, large and legible, pulsing in the last 3 seconds.
- **Shots, hits and kills** need clear, chunky feedback: muzzle flashes, tracers, hit
  flashes, kill popup. Movement should feel snappy (no acceleration ramps longer than
  ~0.1 s).
- **Circle** edge is a visible wall of colour, with a HUD warning when outside.

### 7.3 Audio (built 2026-11-13)

- **The tone is a battle royale's, not a cozy game's** (Sahan, 2026-11-13, after rejecting a
  first, synthesised set): guns sound like real firearms, hits and deaths are physical, stingers
  are war drums and brass. The first plan's comedy sounds (sad trombone, fanfare) are out.
- **Every weapon has its own shot**; melee weapons swing, and the frying pan clangs.
- **The roll:** the die rattles through the 3-second warning and lands; then a short stinger tells
  you your tier (brass and drums for Jackpot, a snare for Near miss, a low brass fall for Miss).
  With no tier on the HUD (§7.2), the stinger is the only thing that says how the roll went.
- **You:** a grunt when hit, a tick when your shot lands, a sting on a kill, death.
- **Pick-ups:** power-up, heal, shield breaking, chest latches, cash, a coin pour on a jackpot chest.
- **The circle:** two alarm beeps every second and a half while you are outside it.
- **Lobby and menu:** buttons click; the countdown ticks through its last five seconds; a soft
  whoosh when somebody joins. A lucky number makes the ordinary button click and nothing else,
  and nothing sounds when the match starts (both Sahan's calls).
- **Music:** one track, "Battle Epic" by Alex Shulgin (Pixabay), on the menu, in the lobby and,
  quieter, in the match; silent under the results. Sources are in [CREDITS.md](CREDITS.md).
- **M mutes**, and so does SOUND ON / OFF in the menu's bottom right corner. No volume slider.
- Not built: footsteps, reload or empty-gun clicks, a sound for the weapon swap itself, ambience.

## 8. Platform and distribution

- **WebGL**, playable in-browser from the itch.io jam page and later from
  `game.sahanrandula.com`.
- Keyboard + mouse. Gamepad is a stretch.
- Download budget **under 60 MB** compressed. Judges leave at 200 MB.

## 9. Scope guardrails for the jam

Must ship:
- Online play against a persistent server with bot fill
- Lucky number pick, shared roll, tier → weapon pools, timed swap with telegraph
- Shrinking circle, one life, a server that starts a new lobby whenever someone presses PLAY
- A clean low-poly look, readable HUD, roll/swap feedback

Should ship if time allows:
- Spectating after death
- Results-screen comedy stats

Explicitly cut from the jam build:
- Rejoin after disconnect
- Multiple concurrent matches / matchmaking
- Progression, cosmetics, accounts
- Anti-cheat beyond server authority

## 10. Post-jam expansion ideas

- **Multiple dice:** separate global rolls for weapon, equipment (armour, speed boots) and
  utility (grenades, traps), giving each player a temporary combination.
- Underdog bonus: lowest tier gets a small speed boost. Test only if Miss-tier players
  report feeling helpless rather than sneaky.
- Multiple server instances behind a matchmaker (the Apex architecture).
