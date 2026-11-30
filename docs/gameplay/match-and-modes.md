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
| `Manager.ScoreStrip.cs` | Score plates either side of the match clock and the goal line under it (all modes; see [ui-audio-visuals.md](ui-audio-visuals.md#combat-hud)) |
| `Manager.Bots.cs` | Filling the room with bots (see [bots.md](bots.md)) |
| `Manager.Grenades.cs` | Plasma grenades (see [weapons.md](weapons.md)) |
| `Manager.Glass.cs` | Office glass pane state |
| `Manager.Chat.cs` | Kill feed, chat, ping |
| `Manager.Scoreboard.cs` | Scoreboard UI |
| `Manager.Xp.cs` + `Core/ProfileData`, `Core/KillStreaks` | XP, levels, streak callouts |
| `Manager.Awards.cs` + `Core/MatchAwards`, `AwardStage.cs` | End-of-match awards |
| `Manager.Voting.cs` | Next-map vote (3 options, 15 s) and `Runner.LoadScene` |
| `Manager.Presentation.cs` | Intro, ending freeze, VICTORY/DEFEAT, music handoff |
| `Manager.HostMigration.cs` | Rebuilding the match on a new host |

## Game state (`GameState`, host drives it once a second)

`Waiting` (warmup until `minPlayersToStart` 2, or lobby ready-up) → `Starting` (`startCountdown` 5 s; stats reset at the end) → `Playing` → `Ending` (players frozen, awards, results, vote). When the countdown completes, the host respawns all players and bots at fresh spawn points. In lobby matches, the view fades in at the new spawn during a three-second host-synced countdown. Movement and weapons unlock when the match clock starts. On entering Ending, scoring stops and the HUD stays up briefly for the final play. After the final score hold, everyone sees the last available kill replay from the live match, including when time or a cap pickup ends the match. Playback eases to 15% speed as the lethal hit approaches and stays slow through the aftermath. When the cap detaches, the replay camera follows its flight. Live audio is lowered while the replay plays. A short cue introduces the result banner, then the view fades to black before switching to the awards or results camera.

The host publishes tick deadlines for the finish view, results opening and voting close. Results give every player the same 22-second vote window. Players can revise their votes while the window is open. Leaving during voting removes that player's ballot while keeping their final scoreboard row. The host randomly chooses among tied leaders, including all options when nobody votes.

Awards group by player. The stage shows up to three distinct winners in award priority order, with the highest-priority winner centered in a group of three. Untouchable requires zero deaths and at least three eliminations. The host's scoring rules continue to decide placements and team outcomes.

Results use tracked eliminations and deaths for personal K/D. In Cap Grab and Gun Game, the public scoreboard follows mode scoring. Reward animation reads the saved profile. Players can skip it and equip unlocked hats or faces through the existing profile settings. A remote player can leave independently. The host's confirmed end-lobby action closes the session, following the existing policy for host departure during results.

### Match-end validation

Exercise a kill-limit finish, a timed finish without a replay, a team draw and a Cap Grab finish. Use a host and a client to verify the deadline and late-vote rejection, change votes on both peers, disconnect a voter, and play a second match. Verify that cancelling the host action leaves the lobby open. Test multi-level XP, skipped animations, equipping each type of unlock and the award stage with one, two and three winners.

Review 1280 × 720, 1920 × 1080, 2560 × 1440, 3440 × 1440 and smaller WebGL viewports. Check scrolling with 16 rows and controller navigation through rewards, voting and the footer.

The Prototype and Office cards use their map overviews. Test Site 07 uses its rendered hero view. To capture Proving Ground or Downtown, open that map in Play Mode, wait for its spectator camera to frame a clear view and choose **Capshots → Capture map voting thumbnail**. The command writes the map image to `Assets/Resources/MapThumbnails` using the build index. Cards display names and vote states when art is unavailable.

Win conditions come from room properties set in `Launcher`: kills (up to 50, default 20, clock counts up) or time (1–20 minutes, default 5, most kills wins). `Manager.killcount` / `matchlength` hold them; 0 means no limit of that kind.

## Game modes (`MatchMode` in `MatchTypes.cs`)

| Value | Mode | Notes |
| --- | --- | --- |
| 0 | Free For All | Kills score |
| 1 | Team Deathmatch | Blue vs red, auto-balanced, no friendly fire, team kill limit |
| 2 | Cap Grab | Only a lethal capshot drops the victim's cap. Collecting an enemy cap scores a point. Other kills award kill XP and leave the hat on the body. Caps vanish after 15 s (`CapLifetime`) |
| 3 | Gun Game | Ladder of forms, `KillsPerStep` 2 per form; grenade kills don't count |
| 4 | Team Cap Grab | Cap Grab in teams; picking up a teammate's cap denies it |

Values are sent in room properties and read by older builds: **never renumber**. Display order in the create tab comes from `Core/ModeOrder`. Adding a mode means a new enum value at the end, `ModeOrder`, `LoadingScreen.ModeName`, scoring/win rules in the relevant `Manager` partials, bot behaviour, and tests.

## Room properties

Set in `Launcher` and read by `Manager` on spawn (e.g. `map`, `mapname`, mode, bots, bot skill, win condition). Quick play joins any open room regardless of properties. Practice uses the same properties offline.

### Shooting range

The home menu shows **Range Tutorial** until the first drill is complete, then **Shooting Range**. The offline station lane has a solid roof, cyan and violet ceiling fixtures, and distance gantries. The off-white drone has blue lights and wears the standard blue cap throughout the five-step drill. Players practice moving, looking and firing at 8 m, then aiming while strafing. At 13 m they can reload or switch gun forms before taking another shot. The drone then starts moving for the fourth capshot. Body hits prompt the player to aim higher. On the fourth capshot, the cap flies off and settles over a glowing pickup ring. It stays there until the player walks over it, using the same pickup radius and feedback as Cap Grab. Collecting it completes the lesson and saves progress. In free practice the dummy wears a different random hat each time it spawns. Returning players enter free practice and can choose **Replay Tutorial** in the range pause menu.

Pause to keep shooting or start an Easy Cap Grab match, first to ten collected caps. Free practice also offers stationary or moving targets at marks 8, 13 and 18 metres from the firing line. Range capshots use the normal weapon hitboxes and pellet rules. They do not award match XP or advance a multiplayer score.


## XP and progression

`Manager.Xp` awards XP on the player's own game (amounts are `xp*` fields on `Manager`: kill, cap shot bonus, cap grab, deny, match complete, win); `ProfileData` stores level/XP and is saved by `Data`. Hats (`Core/Hats`, 30) and faces (`Core/Faces`, 12) unlock by level and are identified by list index, which is saved and sent over the network, so new entries go at the end.

- Kill streaks (`Core/KillStreaks`): multi-kills within 4 s (DOUBLE … MULTI KILL); streaks every 5 kills (KILLING SPREE, RAMPAGE, UNSTOPPABLE, LEGENDARY); ending a streak of 5+ is a SHUTDOWN (100 XP).
- Awards (`Core/MatchAwards`): CAPSHOT KING, ON A ROLL, STICKY FINGERS, UNTOUCHABLE, PUNCHING BAG; the host counts the inputs in `Manager.Awards`.
- Cap shot: a kill where the head took at least half the shot's damage (`ShotRules.IsCapshot`). The host counts each player's cap shot kills while the match is played (`PlayerStats.Capshots`, reset with kills and deaths when it starts, carried through host migration) for the scoreboard; they count in every mode, whether or not the mode scores the kill.
- End banner in free for all: a tie for the top score reads TIED FOR 1ST (for those sharing it) or TIE AT THE TOP, rather than naming one winner. XP is unchanged: everyone on the top score gets the win bonus, as before.
