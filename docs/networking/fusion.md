# Networking: Photon Fusion 2 (Host mode)

Read this before changing anything in `Player`, `Weapon`, `Manager*`, `NetworkSession`, `PlayerInputData` or bots.

## Configuration (verified)

`Assets/Photon/Fusion/Resources/NetworkProjectConfig.fusion`:

| Setting | Value | Why |
| --- | --- | --- |
| Tick rate | 40 Hz | Every `Gun.fireRate` is a whole number of ticks (asserted by `NetworkConfigTests`) |
| Lag compensation | on, `HitboxBufferLengthInMs` 400 | Rewinds hitboxes up to 400 ms (test asserts ≥ 400) |
| `ClientsOnlyRollbackUpdatedObjects` | true | Clients only resimulate objects that changed |
| `ClientsCanAddInputDelayToLimitResims` | true, `ClientMaxResimsPerFrame` 8 | A client far behind adds input delay instead of ever more resims |
| `AllowClientServerModesInWebGL` | true | Fusion blocks Host mode in WebGL by default; the browser build needs it |
| `PlayerCount` | 10 | Default session size |
| `HostMigration.EnableAutoUpdate` | true | Needed for host migration |

`NetworkSession.AppSettings()` sets Photon `AppVersion` to `Application.version` (the release tag in CI), so different releases never share a room.

## Session lifecycle (`NetworkSession`)

- One static, `DontDestroyOnLoad` `NetworkSession` owns at most one `NetworkRunner`; `CreateRunner()` shuts down any previous one.
- `JoinLobby()` → `JoinSessionLobby(SessionLobby.ClientServer)` for the room list (`SessionListUpdated` event).
- `Host(...)` → `GameMode.Host` with a new 4-letter room code (`Core/RoomCodes`) as the session name; retries on `GameIdAlreadyExists`.
- `JoinRandomOrHost(...)` (quick play) → tries up to two rooms from the lobby's last session list, best first (`Core/QuickPlayRules`: Windows hosts before browser hosts, running matches before ready-up lobbies, then the fullest), then Fusion's random join, else hosts one. No region is fixed in `PhotonAppSettings`, so the first connection (normally the menu's lobby) picks the best region and `NetworkSession` pins every later runner to it; otherwise quick play's fresh host runner could land in another region, where room codes and invite links don't reach it. An invite link waits for the lobby connection before joining. Every host sets the session property `web` (1 for a browser host, which always uses the relay); a new host after a migration updates it.
- Manually hosted rooms load `Assets/Scenes/Match Lobby.unity` first (appended build index). `LobbyRoom` is a scene-local, presentation and session-control component, not a gameplay NetworkBehaviour. The authoritative host tracks real committed players, validates bounded reliable registration/ready requests and sends versioned roster snapshots. Players register again and readiness resets after lobby host migration. No match Manager, bots, or gameplay physics are loaded. Showcase jump, crouch and decorative fire requests are host-validated, rate-limited and carried in the existing roster snapshot; these never spawn gameplay weapons or affect progression. A single local 3D stage renders at a capped rate with at most four drone models per page; aiming is local presentation. The host applies validated settings drafts to the existing Photon properties, keeping the ten-property limit (inactive PvP limit is zero). Settings revisions reject stale readiness/team requests; readiness resets on rule or team changes. Initial balanced team assignments are handed to the first gameplay scene on the same runner, never serialized into cloud metadata. A dedicated party returns to the hangar after results by default (including Outbreak), with the voted map selected and the same runner, code, region and discovery policy. Host may choose immediate rotation. Each return increments a lobby-generation field in the upper bits of `lobby`; reliable message keys use that generation. Acknowledged local team preferences are scoped to the runner and re-registered after return/migration; readiness and poses are fresh. Explicit End Lobby closes the party; completed-match host migration targets the hangar rather than replaying a completed match. Local hat/face changes use existing profile unlocks and registration. Deployment uses the existing runner and scene manager, clears only the ready-up bit and retains the dedicated-room flag (bit 2) and discovery policy. Quick Play and offline practice retain direct map loading. Dedicated rooms can start with one human; subsequent map votes remain automatic.
- `JoinByCode` / `Join` → `GameMode.Client` with a session name. New browser invitations carry the host's Photon region and the launcher applies it before its first discovery connection; legacy code-only URLs still work in the selected region.
- Created PvP and online Outbreak rooms default to unlisted, but are open by code/link. The existing `lobby` property is a bitfield: bit 0 = ready-up, bit 1 = unlisted. The host can change discovery in the invitation dialog during warmup; votes clear only the ready-up bit. `SetOpen` restores visibility independently of admission. Quick Play remains public.
- `Practice(...)` → Fusion single-player mode, no Photon connection.
- The scene to load is passed as a build index (`SceneRef.FromIndex`). Map voting loads the next map with `Runner.LoadScene` (`Manager.Voting`).

## Authority model

- **Host = state authority** for `Player`, `Weapon`, `Manager` and Outbreak's `InfectedDrone`. Damage, kills, scores, spawns, bots, infected AI, grenades, glass and match state are decided only where `HasStateAuthority` is true.
- **Owner = input authority** of their own `Player`/`Weapon`. `HasInputAuthority` (`Player.IsLocal`) gates camera, HUD and local-only feedback.
- **Bots** have no input authority. Their bodies are spawned with `PlayerRef.None` and carry a made-up id in `Player.BotId` (raw values from `Manager.BotRawBase` = 101). `Manager.IsBot(...)` / `IsBotActor(...)` identify them. Never hand those ids to Fusion as real players.

## Input and simulation

1. `InputCollector.Update()` (every rendered frame) latches pressed buttons so taps between ticks aren't lost.
2. `NetworkSession.OnInput` → `InputCollector.Take()` builds one `PlayerInputData` per tick: `Buttons` (`InputButton` enum), `Move`, `Yaw`, `Pitch`, `WeaponSlot`.
3. `Player.ReadInput` returns that input (or `BotBrain.InputForTick` for bots on the host) and runs `Core/InputRules.Sanitize` on it, since a modified client could send NaN or out-of-range values.
4. `Player.FixedUpdateNetwork` / `Weapon.FixedUpdateNetwork` simulate from it. Button edges use a `[Networked] PreviousButtons` and `NetworkButtons.GetPressed`.
   - **Missing input (host):** when a real player's input for a tick hasn't arrived, `Player.ReadMovementInput` repeats their last input for up to `MissingInputTicks` (4 ticks, 100 ms): movement, yaw, pitch, Sprint and Aim only, no presses, and `PreviousButtons` is left alone. `Weapon` reads `Player.ReadInput`, which doesn't bridge, so a missing tick never fires or changes form. After that the body brakes. The last input is a plain host-side field (bots don't need it; host migration respawns everyone).
5. `Look` applies yaw/pitch locally every frame, so turning never waits for a tick.

Adding a control means: a `GameInput` action → latch in `InputCollector` → field/bit in `PlayerInputData`/`InputButton` → read in `FixedUpdateNetwork`. Bots must then produce it too (`BotBrain`).

## Prediction and resimulation

- The owner's client predicts its own `Player` and `Weapon`; the host's state corrects it and Fusion resimulates.
- Anything that must happen **once** (raycasts for hits, damage, sounds, effects, stat counting) is gated with `Runner.IsForward`. Example: `Weapon` updates cooldown/energy/`ShotCount` on every run of a tick but skips the raycasts on resimulation. The host never resimulates.
- Player movement (`Player.Move`, `Core/MovementRules`) only reads `Velocity`, `Grounded`, the input and the scenery, so a resimulated tick gives the same result. Before the first tick of each batch `Player` calls `Physics.SyncTransforms()`, because `NetworkTransform` restores bodies but the `CharacterController` doesn't see transform changes with `Physics.autoSyncTransforms` off (Fusion's `NetworkCharacterController` handles the same thing). Players don't collide with each other (`Player.LetPlayersPassThrough`): a client sees other bodies slightly in the past, so body blocking would mispredict. Instead each body steps out of its share of an overlap (`Player.StepApart`), computed only from positions and never stored in `Velocity`, so resimulation repeats it; the client's step uses the others' past positions, so small corrections are expected.
- Containment 09's arc traps derive warning/discharge phases from the shared Fusion tick. The host applies each pulse to occupants during `FixedUpdateNetwork`; clients only render the matching phase, so local trigger timing never decides damage.
- State that resimulation restores must be `[Networked]` (timers are `TickTimer`). `Player` re-applies the capsule shape when `Runner.IsResimulation` because `Crouched` is rolled back.

## Lag compensation and hits

- Shots use `Runner.LagCompensation.Raycast` with `HitOptions.IncludePhysX | IgnoreInputAuthority | SubtickAccuracy` against the `Hitbox` layer (10) plus scenery. Player body colliders are excluded.
- Bots shoot with `RaycastAll` on the host, skipping their own `HitboxRoot` (no rewind needed, bots live on the host).
- Body boxes and head spheres are `Hitbox`es; headshots are detected by a `Head` tag up the hierarchy. Only the standing or crouching set is active (`Player.SetHitboxes`, host only).
- `IDamageTarget` lets the same lag-compensated shot and pellet aggregation hit players or infected drones. PvP retains its replay-aware damage overload. Infected have separate body/head hitboxes, support cap snatching and sticky grenade damage, and never record player replays. Survivor friendly fire is disabled without enabling competitive team logic.
- Pellet spread is deterministic from a seed (`ShotCount`, `Object.Id`) via `ShotRules.PelletDirection`, so every machine draws the same pellets.
- **Trades:** a kill sets `Dead` and `DeathTick`; the body is removed and the kill counted on the *next* tick (`FinishDeath`), so a shot the victim fires in the same tick still lands.

## Networked state (where to look)

| Object | `[Networked]` state |
| --- | --- |
| `Player` | `Health`, `Crouched`, `Sliding`, `SlideTimer`, `SlideDirection`, `Velocity`, `Grounded`, Outbreak `LaunchPadLatched`, `Pitch`, `ProtectionTimer`, regen timers, `PreviousButtons`, `Dead`, `DeathTick`, Outbreak `Downed`, `DownedTimer`, `ReviveProgress` and `ReviveTargetActor`, `BotId` (transform via `NetworkTransform`) |
| `Weapon` | `Equipped` (with `OnChangedRender`), `Energy`, regen/morph/fire/reload/burst timers, `Aiming`, `ShotCount`, minimap reveal timer, starting-form window, grenade count/recharge/throw/cook timers |
| `Manager` | `State` (`GameState`), `MatchTime`, `Heartbeat`, `Stats` (`NetworkDictionary<PlayerRef, PlayerStats>`, capacity `Manager.MaxPlayers` = 16), `HostPlayer`, `TeamScoreAdjust` (team score kept from players moved to even the teams), `AwardCards`, Domination's `PointOwners` / `PointProgress` / `PointPresence` / `TeamScores` |
| `Manager` (Outbreak) | `OutbreakPhase`, `OutbreakWave`, `InfectedToSpawn`, `InfectedAlive`, composition cursor and squad size, preparation and spawn `TickTimer`s, `SoloReviveUsed`, `OpenDoors` (Containment 09's 13-door `ushort` bitmask), door contributions, cooling-terminal mask, Reactor defense start/progress/contest and restored-power state, whether the current wave started powered (`CoopPoweredWave`), per-trap Scrap boost and cooldown ticks (`TrapBoostTicks`, `TrapCooldownTicks`), main-quest progress (`QuestLogs`, `QuestCharge`, `DeviceReinforcements`, `QuestDecoded`, `QuestComplete`), the Vault-encounter flag (`CoopQuestWave`) and the preparation's remaining Vault gather hold (`VaultGatherTicks`), the device's reinforcements, and extraction (`ExtractionStarted`, `ExtractionTicks`, `CoopExtracted`); per player in `Stats`: `Scrap`, `Upgrades`, `UpgradeWave`, `FreePicks`, `Revives`, `Downs`, `ScrapEarned`, station levels `Mods` (read by `Player`/`Weapon` prediction) |
| `InfectedDrone` | `Health`, `Kind`, `AttackTimer`, `Telegraphing`, ranged-attack target position, shove velocity, `SpawnHealth`, `BossAttack`, `ArmorPlates`, `PlateHealth`, `Shielded`, the quest boss's `QuestBoss`, `BossPhase` and summon/phase timers, the glitch dash's `Move`, `MoveTimer` and `MoveDirection` (not carried through migration); interpolated `NetworkTransform`. No input authority or player statistics row |

`PlayerStats` (in `MatchTypes.cs`) is the synced scoreboard row (name, level, kills, deaths, team, ping, hat, face, ready, cap shots, snatches, denies, captures, zone seconds; new fields go at the end); `PlayerInfo` is the local copy rebuilt when `Stats` changes. The host cleans every name it's sent (`Core/TextRules`) before it goes into `Stats`.

## RPCs and non-networked objects

- RPCs are named `RPC_*`. Most are `RpcSources.StateAuthority → RpcTargets.All` (events) or `→ InputAuthority` (personal feedback like `RPC_Damaged`, `RPC_HitConfirm`). Client requests use `RpcSources.All → RpcTargets.StateAuthority` (register, hat/face, ready, vote, XP). Chat goes `RPC_SendChat` (`All → StateAuthority`, flood-checked with `Core/ChatRules`) then `RPC_Chat` (`StateAuthority → All`, with the sender's actor number).
- Kill replays use a bounded per-body pose history recorded on the host. The victim receives a reliable targeted RPC after a confirmed kill, and the end-of-match clip is replicated with `Manager.State` so all peers reserve the same presentation time. Playback reconstructs the camera, primary victim, both participants’ shots and the lethal effect in the current map. It also prioritizes recent victims and nearby participants, recording their sampled weapon/stance state, bounded shot contacts and muzzle positions, and reconstructing secondary deaths in isolated replay physics scenes. Pose history starts fresh after host migration.
- `Weapon.RPC_Shot` is **unreliable** and cosmetic: other clients re-trace the shot locally from a seed. Never put gameplay decisions in it. `Manager.RPC_OverchargeFx` (Overcharger arcs and sparks) is unreliable and cosmetic too; the host has already applied the damage.
- Ragdolls (`DeadPlayer`), plasma grenades (`PlasmaGrenade`), cap pickups and shot effects are **not** network objects: each client spawns its own copy from an RPC; the host corrects grenades via RPCs. Ragdolls collide, so they sit on the `Ragdoll` layer (`Layers.Ragdoll` = 12), which players don't collide with and every simulation query leaves out (`Player.WorldMask`, `Weapon.canBeShot`, `PlasmaGrenade` masks, cap drops, spawn sight); otherwise the host's own copy could block a shot or a body that the other machines never saw.
- **Remote bodies are drawn consistently:** `NetworkTransform` interpolates their position; `Crouched` and `Pitch` are read from the same two snapshots (`TryGetSnapshotsBuffers` + `GetPropertyReader`, `Player.RenderedCrouch`/`RenderedPitch`) instead of the newest value, which is about the interpolation delay ahead. The crouched model therefore appears when the body (and the lag-compensated hitboxes a shooter is checked against) gets there.
- Office glass state is packed into networked words (`Manager.Glass`, 2 bits per pane).

## Host migration (`Manager.HostMigration`, `NetworkSession.OnHostMigration`)

Fusion's host-migration snapshot is **not** used, because players get new `PlayerRef`s. Every client keeps a `MigrationCarry` (state, clock, players by old actor id, glass, XP, departed players' scores) and the new host rebuilds the match from it as players re-register with their old actor id. The map reloads and everyone respawns. A match already in results/voting ends instead.

Outbreak additionally carries its phase, wave, unspawned count, deterministic composition cursor and squad size, preparation time, living enemies' kinds, positions, health, spawn health, boss attack and armour plates, telegraph targets and attack timers, every player's scrap and upgrades (through `PlayerInfo`, like scores), the actor IDs of living survivors, each downed survivor's remaining bleed-out time, which Containment 09 doors are open (`MigrationCarry.coopDoors`), each door's team Scrap contribution, the activated Reactor cooling terminals, whether console defense started, its accumulated ticks, whether power was restored, whether the current wave started powered, and each arc trap's boost and cooldown (`MigrationCarry.coopTrapBoost`, `coopTrapCooldown`), and the main quest's progress and Vault-encounter flag (`MigrationCarry.quest*`; enemies keep their quest-boss flag and phase, energy nodes come back as enemies; the Vault gather budget and a running extraction are carried too); station levels travel in `PlayerInfo` with the rest of `Stats`. The live contesting state is recalculated by the new host. The selected Normal or Hard difficulty and the Endless flag persist in the room properties. Only those survivors respawn during an active wave; eliminated players still wait for preparation. The new host pauses enemy simulation and wave completion for 12 seconds while peers register; restored downed timers include that grace period. Survivor bodies otherwise use the existing fresh-spawn migration policy; in-flight grenades are not carried. Cross-platform spawning uses the committed, complete enemy prefab (`Resources/Infected Drone.prefab`: NetworkObject, NetworkTransform, InfectedDrone, CharacterController, HitboxRoot, body/head visuals and hitboxes), which Fusion bakes and labels `FusionPrefab` on import. `Editor/OutbreakSetup` regenerates it only if its NetworkObject is missing.

## Rejoining after a dropped connection (`Manager.Rejoin`, `NetworkSession.PendingRejoin`)

- Every install has a random player key (`PlayerPrefs` `player.key`), sent in `RPC_Register`.
- When a session ends mid-match because the connection dropped (`Manager.IsConnectionLoss`: connection, cloud or operation timeout, or error), `NetworkSession` keeps the room code for 5 minutes and the menu shows REJOIN MATCH, which joins it by code.
- The host keeps the kills, deaths, cap shots and team of a player who leaves while the match is played, by key, until the next match starts. A player registering with that key gets them back (kill feed: NAME REJOINED). If the old connection is still there (the host hadn't timed it out yet), the host disconnects it and moves its score over; a second tab of the same browser replaces the first in the same way.
- The host also sends every peer a copy (`RPC_Departed`, keyed by a salted hash of the key so peers can't claim it; removed by `RPC_DepartedGone` on return or at match start). Each peer's copy is carried in `MigrationCarry.departed`, so a player who rejoins after a host migration keeps their score. Peers who joined after the departure don't have a copy, so they can't restore it if they become host.

## Common pitfalls

- Changing gameplay state outside `FixedUpdateNetwork`, or without `HasStateAuthority`, desyncs or gets overwritten.
- Using `Time.deltaTime` / `Update` for simulation instead of `Runner.DeltaTime` / ticks.
- Spawning effects or counting stats without `Runner.IsForward` (duplicates on resimulation).
- Random numbers in simulation: use deterministic seeds like `ShotRules`. `UnityEngine.Random` is only used for local looks (recoil sideways, sparks, flash).
- Changing a `Gun.fireRate` to a value that isn't a whole number of 40 Hz ticks (test fails).
- Reordering enums or index lists that are sent over the network or saved (`MatchMode`, `InputButton`, `Hats`, `Faces`, room properties). Append only.
- More than 10 custom session properties (or over 500 bytes): Fusion refuses to start an online session, while an offline one (solo, practice) still starts. `NetworkSession.Host` adds `web` to whatever the caller sends. Outbreak sends 8 (no `killcount`, `matchlength` or `bots`); Create Match and quick play send only the limit the match is won on (`killcount` or `matchlength`; `Manager.ReadMatchSettings` reads the missing one as 0), and leave `mapname` out on maps from the menu's list (`NetworkSession.MapName` names them from `map`), so a hosted lobby sends 9.
- Forgetting bots: anything keyed by `PlayerRef` must handle bot ids and bodies with no input authority.
- A new local-only physics object that collides (like ragdolls) must not be on a layer that players or simulation queries use; put it on `Ragdoll` or a layer of its own.
- Forgetting host migration: new host-only state that should survive must be added to `MigrationCarry`.
- Changing networked layout (fields, RPC signatures) breaks compatibility with other releases; the app version already separates releases.

### End-of-match highlights

The host retains nine seconds of replay history and keeps at most eight distinct exceptional candidates. It rebases the latest three seconds into the existing compact death/final replay format (including shot/trigger ticks, extra drones and grenade paths). The selected long combat highlight travels once via a reliable-large RPC. Objective highlights also capture the scorer and nearby combatants; the selected context travels once via reliable-large RPC, with the compact scoring camera track remaining a fallback. Extra tracks are bounded to four for short clips and eight for extended clips, with shared extra-shot budgets of 48 and 144 respectively. Pickup replay tracks carry the original hat, owner, landing/launch positions, spawn and removal ticks, lifetime, collection/denial flags and objective carrier. The replay samples the live pickup visual state machine (including flight ribbons, landing, sparks, beacons, hover, expiry and collection) instead of displaying the current map's pickups. Short clips retain up to 24 pickup intervals and extended clips up to 48, prioritizing objective and decisive caps. The host also snapshots the selected highlight player's name, hat, face, team and weapon form; a six-second player showcase is reserved in the finish-view deadline before the selected replay. The presentation uses the same drone builder as match awards and does not require the large replay payload to introduce the player. Featured-player interaction is local presentation only; it does not mutate networked gameplay or the host's shared deadline. Missing or late highlight data falls back or is skipped without extending the host deadline. A host migration starts new cosmetic replay history, while saved account XP and participation time carry over.

The replay world has a fixed transform independent of the first-person rig. A bounded additional cosmetic stream (64 short / 160 extended events, three vectors each) records sampled secondary grenade paths, detonations, grabs, spawn/warp events, glass damage, shield contact and Heist base state. It is trimmed and rebased with the main clip. The first-person attacker also has a world-body track for cinematic cuts; distinct previous lives can be included within the actor budget. Glass proxies are visual-only and do not rewind the live glass collider or navigation state. Final and objective playback cache live effect references, bound physics catch-up and restore audio listener state on close. Exact replay physics and dynamic world state are intentionally approximate; test performance on browser and mobile.
