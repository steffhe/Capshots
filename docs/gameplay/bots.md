# Bots

Computer players that fill a room to the host's chosen count. They exist **on the host only**; clients see ordinary players. Networking context: [fusion.md](../networking/fusion.md#authority-model).

## Scripts

| Script | Role |
| --- | --- |
| `Manager.Bots.cs` | How many bots (setting, humans, room size), adding/removing them, spawning their bodies with `PlayerRef.None` and a fake id (`BotRawBase` 101+) in `Player.BotId` |
| `BotBrain.cs` | Per-tick decision making on the host; outputs a `PlayerInputData` via `InputForTick` |
| `BotNavigation.cs` | Builds a NavMesh at runtime from the map's colliders (AI Navigation package) when a match with bots starts; no baked NavMesh in scenes. Until ready, bots head straight for their goal. The agent climbs at most 0.3 m, the player capsule's step, so paths never use a ledge a body can't walk up |
| `Core/BotLogic.cs` | Pure, tested rules: desired bot count, form choice by distance, aim/steer maths, skills and personalities |

## Behaviour

- Bots produce the same input a person sends, so `Player` and `Weapon` treat them identically (movement, gun rules, damage, spawn protection).
- Count: up to 7 (`Launcher.MaxBots`); quick play fills an empty room with 5. A bot leaves when a person joins a full room and returns when they leave. Teams are filled evenly.
- Skill (`BotLogic.Easy/Normal/Hard`): reaction time, aim error and sight range. Normal and Hard retreat to heal when badly hurt.
- Personality by bot slot: Balanced, Rusher, Sniper, Grenadier (`BotLogic.Personality`).
- Form choice by distance: `ShotgunRange` 9 m, `PistolRange` 18 m, `SniperRange` 40 m thresholds in `BotLogic`.
- Bot shots use `Weapon.BotRaycast` (no lag-compensation rewind needed on the host).
- Bots briefly crouch during fights and slide while sprinting between fights or closing on an enemy along a clear stretch of NavMesh. Harder bots use both moves more often. The Shooting Range dummy uses its scripted movement.
- Bots go for nearby caps in Cap Grab modes (while fighting too, for a cap within 7 m) and throw grenades at mid range.
- Aim: chest, or the head for a cap shot on a share of targets chosen when the target is picked (`BotLogic.Skill.headAim`: Easy 10%, Normal 25%, Hard 50%; +30% in Cap Grab modes, where only cap shots drop caps; `BotLogic.HeadAimChance`).
- Hearing: an enemy firing within 30 m (`Weapon.RevealedOnMinimap`) is noticed in any direction, like an attacker.
- Grenades (`Manager.GrenadeThreat`, host): a bot with a plasma grenade stuck to it sprints at the nearest enemy; Normal and Hard bots sprint clear of one within its blast radius plus 1.5 m (sideways if straight away is blocked).
- In Domination, a bot fighting on a point its team doesn't fully hold, or holds with an enemy on it (`Manager.PointToHold`), keeps inside 75% of the ring instead of drifting off it.
- Bots grab at an enemy within snatch reach in front of them, after a reaction delay: always from behind (taking the cap), and a shove from the front about a quarter of the time. Unarmed in Gun Game's last step, they don't shoot or throw, sprint round behind their target and grab (snatch or shove) whenever one is in reach.
- In Domination, three times in four when they pick a goal, bots head for the point with the lowest cost (`Manager.DominationGoal`): its distance, 30 m less for their team's point under attack, 60 m more for one their team holds safely, 20 m more per teammate already near it and 12 m less for the point each bot leans to by its id, so a team spreads over the points. They go to a spot inside its ring.

## Modifying safely

- Put tunable or decision maths in `BotLogic` and cover it in `BotLogicTests`.
- Anything new a player can do must be producible by `BotBrain`, or bots silently won't use it.
- Code keyed by `PlayerRef` must accept bot ids (`Manager.IsBot`) and bodies without input authority (no RPCs to `InputAuthority` for bots; see the `IsBot` checks in `Player.TakeDamage` and `Weapon`).
