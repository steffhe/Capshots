# Bots

Computer players that fill a room to the host's chosen count. They exist **on the host only**; clients see ordinary players. Networking context: [fusion.md](../networking/fusion.md#authority-model).

## Scripts

| Script | Role |
| --- | --- |
| `Manager.Bots.cs` | How many bots (setting, humans, room size), adding/removing them, spawning their bodies with `PlayerRef.None` and a fake id (`BotRawBase` 101+) in `Player.BotId` |
| `BotBrain.cs` | Per-tick decision making on the host; outputs a `PlayerInputData` via `InputForTick` |
| `BotBrain.Outbreak.cs` | The Outbreak squadmate routine (`ThinkCoop`), used instead of the competitive one when `Manager.IsCoop` |
| `BotNavigation.cs` | Builds a NavMesh at runtime from the map's colliders (AI Navigation package) when a match with bots starts; no baked NavMesh in scenes. Until ready, bots head straight for their goal. The agent climbs at most 0.3 m, the player capsule's step, so paths never use a ledge a body can't walk up |
| `Core/BotLogic.cs` | Pure, tested rules: desired bot count, form choice by distance, aim/steer maths, skills and personalities |

## Behaviour

- Bots produce the same input a person sends, so `Player` and `Weapon` treat them identically (movement, gun rules, damage, spawn protection).
- Names, levels and chat: callsigns like BOT Anna or BOT Håvard (`BotLogic.BotName`, starting at a random point in the list each match), a scoreboard level from their skill (`BotLogic.BotLevel`: Easy 2–8, Normal 5–15, Hard 10–25), one of the first ten hats and six faces. Now and then a bot says hello at the start, gg at the end, or reacts to a capshot it took or landed (`Manager.BotChat`, host only, through the normal chat RPC, muted by callsign from the PLAYERS list; lines that wait too long are dropped; rate-limited; not in Outbreak or the range).
- Lobby: the hangar shows the fill bots the match will add (after the people, on the pages, with a BOT badge and a looks-only card) and they lift off with the squad at Deploy. They aren't lobby members (never counted, readied or managed): every peer derives them from the setup and the host's `Roster.botSeed` (`LobbyRoom.StageState`). The host stages the seed for the match (`NetworkSession.StageLobbyBots`), so `Manager.AddBot` gives its first bots the same callsigns, hats, faces and levels (`BotLogic.LobbyBotNameStart`, `LobbyBotLook`). Teams shown are a prediction (each bot to the smaller side); the match still balances with `ChooseTeamForNewPlayer`.
- Count: up to 7 (`Launcher.MaxBots`); quick play fills an empty room with 5. A bot leaves when a person joins a full room and returns when they leave. Teams are filled evenly.
- Skill (`BotLogic.Easy/Normal/Hard`): reaction time, aim error and sight range. Bots fire when their aim, error included, is on the target, so the error makes them miss rather than just wait. Normal and Hard retreat to heal when badly hurt. Outbreak squadmates use their own, sharper table (`BotLogic.SquadmateSkill`).
- Personality by bot slot: Balanced, Rusher, Sniper, Grenadier (`BotLogic.Personality`).
- Form choice by distance: `ShotgunRange` 9 m, `PistolRange` 18 m, `SniperRange` 40 m thresholds in `BotLogic`.
- Bot shots use `Weapon.BotRaycast` (no lag-compensation rewind needed on the host).
- Bots briefly crouch during fights and slide while sprinting between fights or closing on an enemy along a clear stretch of NavMesh. Harder bots use both moves more often. The Shooting Range dummy uses its scripted movement.
- Bots go for nearby caps in Cap Grab modes (while fighting too, for a cap within 7 m) and throw grenades at mid range.
- Aim: chest, or the head for a cap shot on a share of targets chosen when the target is picked (`BotLogic.Skill.headAim`: Easy 5%, Normal 15%, Hard 30%; +30% in Cap Grab modes, where only cap shots drop caps; `BotLogic.HeadAimChance`).
- Getting unstuck: roaming, a bot that hasn't moved for a second jumps, then picks a new goal (`CheckStuck`). Fighting, one pushing against something without moving jumps after 0.6 s and after 1.2 s breaks off for 1.5 s along a walkable path to a spot within 8 m, still shooting (`CheckBlocked`). It only steps straight onto a nearby cap mid-fight when nothing is in the way.
- Navigation needs readable collision meshes: `BotNavigation` turns a mesh collider whose model has Read/Write off into a solid box the size of the mesh. The StarterAssets structure, ramp and stairs models on Orbit have Read/Write on for this; without it, bots treated the middle construction as one solid block and walked into its walls.
- Hearing: an enemy firing within 30 m (`Weapon.RevealedOnMinimap`) is noticed in any direction, like an attacker.
- Grenades (`Manager.GrenadeThreat`, host): a bot with a plasma grenade stuck to it sprints at the nearest enemy; Normal and Hard bots sprint clear of one within its blast radius plus 1.5 m (sideways if straight away is blocked).
- In Domination, a bot fighting on a point its team doesn't fully hold, or holds with an enemy on it (`Manager.PointToHold`), keeps inside 75% of the ring instead of drifting off it.
- Bots grab at an enemy within snatch reach in front of them, after a reaction delay: always from behind (taking the cap), and a shove from the front about a quarter of the time. Unarmed in Gun Game's last step, they don't shoot or throw, sprint round behind their target and grab (snatch or shove) whenever one is in reach.
- **Outbreak** (`BotBrain.Outbreak.cs`): the Co-op tab's BOTS dropdown (none, or up to 1–3; room property `bots`, sent only when above 0, making ten properties with `mapname`) fills a squad's empty places up to `WaveRules.MaxSurvivors` 4, solo runs included; a person joining takes a bot's place. Skill follows the run: Normal on Casual and Normal, Hard on Hard and Nightmare. Bots are full squadmates: they count towards squad size (wave budget), keep a run alive, can be downed, revived, followed by the spectate camera and targeted by infected, show on the teammates panel and downed markers, and can revive (they don't need to ready up, and don't count for the quest's whole-squad checks). Downed, a bot shoots the nearest infected in sight with the downed pistol. Up, it goes to the nearest downed squadmate within 25 m and holds Snatch within 1.8 m (not while infected are within 5 m, unless it's already in reach); otherwise it fights the nearest infected in sight (no field of view, any direction) with the competitive aim, gun-form, sidestep and grenade rules; between fights it keeps 4–8 m from the nearest person who's up, or hunts the nearest infected when no person is. They don't buy upgrades, open doors, use stations or ping. After a host migration a bot comes back alive at the next spawn (`RestoreBot`), losing a downed state.
- In Domination, three times in four when they pick a goal, bots head for the point with the lowest cost (`Manager.DominationGoal`): its distance, 30 m less for their team's point under attack, 60 m more for one their team holds safely, 20 m more per teammate already near it and 12 m less for the point each bot leans to by its id, so a team spreads over the points. They go to a spot inside its ring.

## Modifying safely

- Put tunable or decision maths in `BotLogic` and cover it in `BotLogicTests`.
- Anything new a player can do must be producible by `BotBrain`, or bots silently won't use it.
- Code keyed by `PlayerRef` must accept bot ids (`Manager.IsBot`) and bodies without input authority (no RPCs to `InputAuthority` for bots; see the `IsBot` checks in `Player.TakeDamage` and `Weapon`).
