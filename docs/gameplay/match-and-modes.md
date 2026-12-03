# Match flow and game modes

The match is one `NetworkBehaviour`, `Manager`, split into partial files by topic. There is one `Manager` (with a `NetworkObject`) in every map scene; the host owns it. Networking rules: [fusion.md](../networking/fusion.md).

## Manager files

| File | Responsibility |
| --- | --- |
| `Manager.cs` | Room settings (kill limit, match length), `GameState` machine, timer, `Stats` dictionary, registration, `PlayerKilled`, end of match |
| `Manager.Lobby.cs` + `Core/LobbyRules` | Ready-up lobby for rooms made in the create tab; host can force-start |
| `Manager.Spawning.cs` | Spawn timers, spawn point choice, ragdolls |
| `Manager.Teams.cs` | Teams, balancing, team score and colours |
| `Manager.CapGrab.cs`, `Manager.CapArrows.cs`, `CapPickup.cs`, `Core/CapFlight` | Cap Grab and Team Cap Grab |
| `Manager.GunGame.cs` + `Core/GunGameRules` | Gun Game ladder |
| `Manager.Domination.cs` + `Core/DominationRules`, `DominationPoint.cs`, `Manager.DominationHud.cs` | Domination capture points, team score, A/B/C chips, point markers and capture status |
| `Manager.Coop.cs`, `InfectedDrone.cs`, `Core/WaveRules` | Outbreak phases, enemy budget/spawning, chase/melee AI, survivor recovery and migration carry |
| `Manager.Challenges.cs` + `Core/Challenges` | Daily/weekly challenges and lifetime stats (local) |
| `Manager.Rejoin.cs` | Keeping a departed player's score for a rejoin; player key |
| `Manager.ScoreStrip.cs` | Score plates either side of the match clock and the goal line under it (all modes; see [ui-audio-visuals.md](ui-audio-visuals.md#combat-hud)) |
| `Manager.Bots.cs` | Filling the room with bots (see [bots.md](bots.md)) |
| `Manager.Grenades.cs` | Plasma grenades (see [weapons.md](weapons.md)) |
| `Manager.Glass.cs` | Office glass pane state |
| `Manager.Chat.cs` | Kill feed, chat, ping |
| `Manager.Scoreboard.cs`, `Manager.ModeStats.cs` | Scoreboard UI; per-mode columns and the host counts behind them |
| `Manager.Xp.cs` + `Core/ProfileData`, `Core/KillStreaks` | XP, levels, streak callouts |
| `Manager.Awards.cs` + `Core/MatchAwards`, `AwardStage.cs` | End-of-match awards |
| `Manager.Voting.cs` | Next-map vote (3 options, 15 s) and `Runner.LoadScene` |
| `Manager.Presentation.cs` | Intro, ending freeze, VICTORY/DEFEAT, music handoff |
| `Manager.Cues.cs` | Match-flow sounds and in-map music choice (lobby, final stretch, time warnings, lead, match point, room blips; see [ui-audio-visuals.md](ui-audio-visuals.md#sound-and-music)) |
| `Manager.HostMigration.cs` | Rebuilding the match on a new host |

## Game state (`GameState`, host drives it once a second)

`Waiting` (warmup until `minPlayersToStart` 2, or lobby ready-up) → `Starting` (`startCountdown` 5 s; stats reset at the end) → `Playing` → `Ending` (players frozen, awards, results, vote). When the countdown completes, the host respawns all players and bots at fresh spawn points. In lobby matches, the view fades in at the new spawn during a three-second host-synced countdown. Movement and weapons unlock when the match clock starts. On entering Ending, scoring stops and the HUD stays up briefly for the final play. After the final score hold, everyone sees the last available kill replay from the live match, including when time or a cap pickup ends the match. Playback eases to 15% speed as the lethal hit approaches and stays slow through the aftermath. When the cap detaches, the replay camera follows its flight. Live audio is lowered while the replay plays. A short cue introduces the result banner, then the view fades to black before switching to the awards or results camera.

The host publishes tick deadlines for the finish view, results opening and voting close. Results give every player the same 22-second vote window. Players can revise their votes while the window is open. Leaving during voting removes that player's ballot while keeping their final scoreboard row. The host randomly chooses among tied leaders, including all options when nobody votes.

Awards group by player. The stage shows up to four distinct winners (`MatchAwards.MaxShowcasedPlayers`) in award priority order, with the highest-priority winner centered in a group of three (and centre-left of four). Each drone is scaled down if needed so its hat (and your own drone's jump) stays below the title band (`AwardStage.CeilingY`). Untouchable requires zero deaths and at least three eliminations. The host's scoring rules continue to decide placements and team outcomes.

Results use tracked eliminations and deaths for personal K/D. In Cap Grab and Gun Game, the public scoreboard follows mode scoring. Reward animation reads the saved profile. Players can skip it and equip unlocked hats or faces through the existing profile settings. A remote player can leave independently. The host's confirmed end-lobby action closes the session, following the existing policy for host departure during results.

### Match-end validation

Exercise a kill-limit finish, a timed finish without a replay, a team draw and a Cap Grab finish. Use a host and a client to verify the deadline and late-vote rejection, change votes on both peers, disconnect a voter, and play a second match. Verify that cancelling the host action leaves the lobby open. Test multi-level XP, skipped animations, equipping each type of unlock and the award stage with one to four winners.

Review 1280 × 720, 1920 × 1080, 2560 × 1440, 3440 × 1440 and smaller WebGL viewports. Check scrolling with 16 rows and controller navigation through rewards, voting and the footer.

Each map's image is `Assets/Resources/MapThumbnails/<build index>.png` (1280×720), shown on the create tab's map card, the voting cards, the pause menu and the loading screen. **Capshots → Capture all map overviews** (`Editor/CaptureMapOverviews`) opens every map in the build in Play Mode in turn (not the menu or the Shooting Range), waits for it to build and for the map camera to scout, and renders the vantage point that shows the most of the map (`MapCamera.BestOverview`: the scouted view seeing the most spawn and interest points, or the scene's own camera view if that scores higher), without players or UI. **Capshots → Capture map voting thumbnail** saves the map camera's current view of the map open in Play Mode instead, to hand-pick one. Proving Ground and Downtown have no image until one of these is run (as of this change; unverified which images are committed later). Cards display names and vote states when art is unavailable.

Win conditions come from room properties set in `Launcher`: kills (up to 50, default 20, clock counts up) or time (1–20 minutes, default 5, most kills wins). `Manager.killcount` / `matchlength` hold them; 0 means no limit of that kind.

## Game modes (`MatchMode` in `MatchTypes.cs`)

| Value | Mode | Notes |
| --- | --- | --- |
| 0 | Free For All | Kills score |
| 1 | Team Deathmatch | Blue vs red, auto-balanced, no friendly fire, team kill limit |
| 2 | Cap Grab | Only a lethal capshot drops the victim's cap. Collecting an enemy cap scores a point. Other kills award kill XP and leave the hat on the body. The cap flies off for 1.35 s (`CapPickup.FlightTime`, path in `Core/CapFlight`) and can be caught in the air from 0.15 s after it leaves the head (within `PickupRadius` of the flying hat), or taken once it rests. Caps vanish 15 s after landing (`CapLifetime`). A cap snatched from behind ([weapons](weapons.md#cap-snatch-and-shove-weaponsnatch-coresnatchrules)) scores for the snatcher at once |
| 3 | Gun Game | Ladder of forms, `KillsPerStep` 2 gun kills per form (8). Then the player is unarmed (`GunGameRules.Unarmed`: gun and its pieces hidden, can't fire, aim, reload or throw; the hand orbs float empty) and only a snatch or shove kill wins (`KillsToWin` 9, `KillCounts`). Grenade kills never count; snatches and shoves don't count before the last step. HUD shows steps out of 5 and SNATCH OR SHOVE A KILL TO WIN; unarmed bots flank their target and grab whenever in reach |
| 4 | Team Cap Grab | Cap Grab in teams; picking up a teammate's cap denies it |
| 5 | Domination | Teams hold capture points A, B and C. See below |
| 6 | Outbreak | Co-op foundation: solo/offline or 1–4 online survivors, ten waves on Test Site 07 |

### Outbreak foundation

The home menu's **Co-op / Outbreak** card offers an online ready-up lobby, offline solo, and a co-op room list with room-code entry. Competitive quick play and room browsing exclude Outbreak sessions (`coop` room property: 0 competitive, 1 co-op). All four existing weapon forms remain available. No competitive bot fill, team balancing, kill/time-limit victory or next-map voting runs in Outbreak.

`GameState` still owns the match lifecycle. `CoopPhase` moves from `Inactive` to `Preparing` to `WaveActive`, repeating until `Victory` after wave 10 or `Defeat` when no living survivor remains. Preparation lasts 25 seconds, heals living survivors and respawns eliminated or waiting players. During a wave, elimination removes the body and shows the map camera; there is no killcam or automatic timed respawn. Late joins/rejoins wait for the next preparation. Revives and self-revives are not part of this foundation. If the enemy prefab can't be loaded, the host shows OUTBREAK ENEMY PREFAB IS MISSING once and holds the match in `Inactive` (no waves) instead of ending it as a defeat.

Each infected costs one threat point. `WaveRules.Budget` scales the total by wave and squad size, with at most 12 enemies alive and groups of up to three every 1.25 seconds. The host chooses reachable, unoccupied navigation-snapped spawn markers away from survivors. Trapped or fallen enemies are recycled without kill credit. Navigation is built by `BotNavigation`; target/path decisions are staggered every 0.3 seconds. Infected chase, telegraph a melee attack for 0.65 seconds, then recover for 0.9 seconds. Health and attack damage do not scale into bullet sponges.

Dedicated infected objects have no `PlayerRef`, scoreboard entry, predicted weapon or replay recording. They reuse `DroneBody`, glitch faces, caps and ragdolls; capshot eliminations launch their caps using existing death effects. Shared combat preserves pellet aggregation, capshot detection and hit confirmations. Snatching from behind is lethal, frontal shoves interrupt melee, and plasma grenades stick to infected and damage enemies through the usual blast/occlusion rules. Survivors cannot hurt one another, but their own grenades and falling remain dangerous.

The score strip shows wave progress, total infected remaining (including unspawned budget) and preparation time. Results announce the squad outcome rather than a competitive winner, with the existing completion/victory XP. Per-kill PvE rewards, scrap, upgrades, other enemy types, bosses, difficulties and Endless are deferred. Host migration carries the run as described in [fusion.md](../networking/fusion.md#host-migration-managerhostmigration-networksessiononhostmigration); Unity compilation, cross-platform networking and browser-host performance still require local/CI verification.

### Domination

Two teams (auto-balanced, no friendly fire, like Team Deathmatch). The points are the map's `ObjectiveMarker`s sorted by label (Test Site 07: A, B, C, 4 m radius), or, on other maps, three 4 m points laid along the line between the two spawns farthest apart (20%, 50% and 80% of the way, `DominationRules.LineStops`), each moved to the nearest clear, flat floor around its stop (`Manager.FindPointFloor`, fixed scenery only so every machine agrees; a spawn point from `DominationRules.PickFromSpawns` if none is found). Ten times a second (`DominationRules.CaptureStepsPerSecond`, from `FixedUpdateNetwork`) in warmup, the countdown and the match, the host counts living drones of each team on each point (`DominationRules.Step`): one team alone moves the point's progress 20 a second towards it (30 with two drones, 40 with three or more), both or neither hold it. Warmup captures make no kill-feed notes and give no XP. 100 captures (5 s from neutral); an owned point goes neutral once pushed back to 0, so flipping takes 10 s. While the match is played (not in warmup or the countdown, whose captures are reset when the match starts), each owned point earns its team 1 point a second. Won at 200 (`DominationRules.ScoreToWin`, fixed: the create tab shows SCORE (200 POINTS) and hides the slider, like Gun Game's ladder) or by the higher score when time runs out. Kills still count on the scoreboard (column KILLS) and give kill XP, but don't score. Capturing a point you stand on gives 75 XP (`xpPerPointCapture`).

When a point changes hands its ring, column and light flash and sparks fly in the new colour (`DominationPoint`). Networked on `Manager`: `PointOwners` (owner + 1), `PointProgress`, `PointPresence` (`DominationRules.Presence` + 1: nobody, a team or contested) and `TeamScores`; capture and neutralise notes go through `RPC_PointChanged`. Every client draws the rings with a capture arc that fills in the capturing side's colour, a see-through glowing column (`BeaconPillar`) and letters (`DominationPoint`, local, progress eased between the host's steps), the A/B/C chips under the score strip, and (`Manager.DominationHud.cs`) a marker over each point with its letter in the owner's colour and the distance in metres, pinned to the screen edge with an arrow when out of view and pulsing while your team's point is being taken. Standing on a point shows CAPTURING / NEUTRALISING / CONTESTED / HOLDING with a bar on a combat panel under the crosshair. When your team loses a point (neutralised or taken), everyone on the team gets a POINT X LOST objective card. Host migration carries owners, progress and score (`MigrationCarry.domination`); presence is recomputed on the next step.

Values are sent in room properties and read by older builds: **never renumber**. Competitive display order in the create tab comes from `Core/ModeOrder`; Outbreak has its own menu entry. Adding a mode means a new enum value at the end, the relevant menu entry, `LoadingScreen.ModeName`, scoring/win rules in the relevant `Manager` partials, bot behaviour, and tests.

## Room properties

Set in `Launcher` and read by `Manager` on spawn (e.g. `map`, `mapname`, mode, bots, bot skill, win condition). Quick play joins any open competitive room regardless of its competitive rules; it filters out co-op. Practice uses the same properties offline.

### Shooting range

The home menu shows **Range Tutorial** until the first drill is complete, then **Shooting Range**. The offline station lane has a solid roof, cyan and violet ceiling fixtures, and distance gantries. The off-white drone has blue lights and wears the standard blue cap throughout the seven-step drill. Players practice moving, looking and firing at 8 m, then aiming while strafing. At 13 m they can reload or switch gun forms before taking another shot. The drone then starts moving for the fourth capshot. Body hits prompt the player to aim higher. On the fourth capshot, the cap flies off and settles over a glowing pickup ring. It stays there until the player walks over it, using the same pickup radius and feedback as Cap Grab. Collecting it moves on to the grab steps (`Manager.RangeGrab`), with the drone standing still at 8 m: step 6 is a shove from the front (a snatch from behind there gets a hint), then the drone turns its back and step 7 is a cap snatch from behind (a shove gets a hint). The snatch completes the drill and saves progress (`ProfileData.completedRangeDrill` and `completedGrabDrill`). Players who finished the drill before the grab steps existed get only steps 6 and 7 on their next range visit. In free practice the dummy wears a different random hat each time it spawns. Returning players enter free practice and can choose **Replay Tutorial** in the range pause menu.

Pause to keep shooting or start an Easy Cap Grab match, first to ten collected caps. Free practice also offers stationary or moving targets at marks 8, 13 and 18 metres from the firing line. Range capshots use the normal weapon hitboxes and pellet rules. They do not award match XP or advance a multiplayer score.


## XP and progression

`Manager.Xp` awards XP on the player's own game (amounts are `xp*` fields on `Manager`: kill, cap shot bonus, cap grab, deny, match complete, win); `ProfileData` stores level/XP and is saved by `Data`. Hats (`Core/Hats`, 37, the last at level 40) and faces (`Core/Faces`, 19, the last at level 40) unlock by level and are identified by list index, which is saved and sent over the network, so new entries go at the end.

- Kill streaks (`Core/KillStreaks`): multi-kills within 4 s (DOUBLE … MULTI KILL); streaks every 5 kills (KILLING SPREE, RAMPAGE, UNSTOPPABLE, LEGENDARY); ending a streak of 5+ is a SHUTDOWN (100 XP); the match's first kill of one player by another is FIRST BLOOD (100 XP, and a kill-feed note for everyone); killing whoever last killed you is PAYBACK (50 XP, and a note for the victim). The killer's callout is the biggest of these (`KillStreaks.Headline`: streak, multi-kill, first blood, shutdown, payback); the bonuses add up. The host keeps who last killed whom (`Manager.KillEvents`), cleared when the match starts and not carried through a host migration (the new host counts first blood as taken once anyone has died); `RPC_KillFeed` carries first blood and payback as bits of `extras`.
- Awards (`Core/MatchAwards`, up to 6): CAPSHOT KING, ON A ROLL, CHAIN REACTION (best multi-kill, 2+), STICKY FINGERS, CAP THIEF (caps snatched), UNTOUCHABLE, PUNCHING BAG, FIRST BLOOD, AVENGER (2+ paybacks); the last two come last so they never push another award off. The host counts the inputs in `Manager.Awards` (not carried through a host migration).
- Idle players (`Manager.Idle`, `Core/IdleRules`): while a match is being played, a person with no movement, view turning (over 0.5 degrees) or button for 60 s is warned (and again at 80 s), then disconnected at 90 s; a bot takes the place as for anyone leaving, and they're told REMOVED FOR BEING AWAY (no rejoin offer). The host, bots and practice matches are exempt; warmup, the countdown and the end don't count, and a host migration starts everyone's clock again.
- Cap shot: a kill where the head took at least half the shot's damage (`ShotRules.IsCapshot`). The host counts each player's cap shot kills while the match is played (`PlayerStats.Capshots`, reset with kills and deaths when it starts, carried through host migration) for the scoreboard; they count in every mode, whether or not the mode scores the kill.
- Per-mode scoreboard columns (`Manager.ModeStats`, after # and PLAYER): free for all / TDM: CAPSHOTS, KILLS, DEATHS, K/D. Cap Grab: CAPSHOTS, CAPS, SNATCHES, DENIES. Gun Game: CAPSHOTS, STEP (n/5, SNATCH when unarmed), KILLS, DEATHS. Domination: CAPTURES, ZONE TIME (M:SS), KILLS, DEATHS, each team ranked by captures, then zone time. The host counts, while the match is played: snatches (`PlayerStats.Snatches`, every mode), caps taken back (`Denies`), a capture for every living drone of the capturing team on the point (`Captures`), and whole seconds alive on any point (`ZoneSeconds`, from the capture steps). Reset at match start; carried through rejoining and host migration like kills.
- Challenges (`Core/Challenges`, `Manager.Challenges`): three daily challenges and one weekly, picked from a seed of the UTC day/week so everyone gets the same ones (weeks start on Monday). Each pays XP once on completion (200–300 daily, 1200–1500 weekly). Counted locally from the player's own events in any match but the range (practice included): eliminations, capshot kills, enemy caps grabbed, points captured, finished matches, wins, grenade kills and multi kills. Pool indices are saved: append only.
- Lifetime stats (`LifetimeStats`, saved in the profile): matches, wins, kills, deaths, capshots, caps grabbed, points captured, best streak, time played (from FIGHT to the end or leaving) and challenges completed. They're local to the device or browser; there is no server-side analytics.
- End banner in free for all: a tie for the top score reads TIED FOR 1ST (for those sharing it) or TIE AT THE TOP, rather than naming one winner. XP is unchanged: everyone on the top score gets the win bonus, as before.
