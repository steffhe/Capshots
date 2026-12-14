# Player: movement, health, damage and spawning

Main script: `Assets/Scripts/Player.cs` (`NetworkBehaviour`, `[RequireComponent(typeof(CharacterController))]`) on `Assets/Resources/Player.prefab`. Networking rules: [fusion.md](../networking/fusion.md).

## Movement (`Player.Move`, called from `FixedUpdateNetwork`)

- Unity `CharacterController` driven per tick with `Runner.DeltaTime`, synced by `NetworkTransform`; the owner predicts it.
- States: walk, sprint (forward + grounded; the Sprint input bit is held, or toggled locally by `GameInput.SprintWanted`), crouch (toggle), slide (sprint + crouch), jump. One Crouch input (C in a browser; Ctrl or C on desktop, and rebinding it drops the hidden C, as rebinding Sprint drops the right Shift; B on a controller; a slide key rebound before this keeps sliding) sets both the Crouch and Slide bits (`InputCollector`), and the simulation slides when sprinting, otherwise crouches. A controller's D-pad right is an extra slide-only input. Velocity is kept in `[Networked] Velocity`.
- Speeds are legacy values multiplied by `LegacyStep` (0.02) to get m/s (`Player.WalkSpeed`, `Player.SprintSpeed`). Prefab values: `speed` 500 (10 m/s), `sprintModifier` 1.5 (15 m/s), `crouchModifier` 0.5, `slideModifier` 1.8 (a slide starts at 18 m/s), `lengthOfSlide` 0.75 s, `jumpForce` 520 (10.4 m/s, a jump rises about 2.6 m with the project's gravity of -20 and lasts about 1 s).
- `Weapon.MoveSpeedMultiplier()` scales speed by the gun form (`Gun.moveSpeedMultiplier`) and while aiming (`Gun.aimMoveSpeedMultiplier`).
- How far the move input is pushed scales the speed (a half-pushed stick walks at half speed). Keyboard input is always full; touch reaches full speed at 70% of the stick (`TouchControls.MoveStick`).
- When the match is `Ending`, input is zeroed (the body brakes to a stop) but gravity still applies.
- Crouching swaps the capsule (`standingHeight`/`crouchingHeight`) and the active hitbox set. Standing up (crouch toggle, jump, sprint, a slide ending) only happens if the standing capsule's top fits (`Player.TryStand`/`HasHeadroom`, a capsule check against `WorldMask`); otherwise the body stays crouched, and sprinting falls back to crouching speed.
- **Jump:** coyote time (`coyoteTime` 0.1 s after the body last stood on something, `[Networked] LastGroundedTick`) and a jump buffer (`jumpBufferTime` 0.1 s, a press is kept in `[Networked] JumpPressTick`). A jump uses up both, so there's no second jump.
- **Slide** (Crouch while sprinting, not during `slideCooldown`): starts at the larger of the current speed and `slideModifier` x walking speed x the gun's multiplier, slows by `slideFriction` (17 m/s per second) down to crouching speed and turns towards the input at up to `slideSteering` (90 degrees a second) (`MovementRules.SlideStep`). It ends when `lengthOfSlide` is up, on leaving the ground, on jumping (momentum carries on under the air rules), or when slowed to crouching speed (a wall does that). Then `SlideTimer` runs the `slideCooldown` (0.6 s). On average a slide is slower than sprinting; it's a burst and a lower hitbox, not a way to travel.
- Players hover visually only (see *Hover look and sound* below); the simulated body is the capsule.

### Acceleration, braking and air control (`Core/MovementRules`)

Horizontal speed is not set directly from input; each tick it moves towards what the input asks for. Rates are Inspector fields under *Movement feel* (script defaults; not overridden in the prefab), in m/s per second:

| Field | Default | Effect |
| --- | --- | --- |
| `groundAcceleration` | 140 | Standing to walking speed in 3 ticks |
| `groundBraking` | 160 | Walking to a stop with no input in 3 ticks |
| (both together) | 300 | Pushing against the current movement (counter-strafe, sideways drift after turning): stops in 2 ticks, A to D reversal in 4 |
| `slowDownRate` | 40 | Dropping to a lower speed while moving (letting go of sprint, crouching, aiming, a slide ending) |
| `sprintAcceleration` | 20 | Walking to sprinting speed in about 0.25 s |
| `airAcceleration` | 25 | Steering in the air; it never takes the speed above the larger of the wanted speed and the current speed |
| `airDrag` | 8 | In the air, speed above sprinting speed (with the current gun) bleeds off |

- In the air momentum is kept: a sprint jump carries sprinting speed, and no input means no braking.
- A slide follows its own rules while it lasts (see *Slide* above); afterwards the speed slows down at `slowDownRate` on the ground or `airDrag` in the air.
- When the controller hits something sideways, the horizontal velocity is cut to what the body actually moved (`MovementRules.LimitToActual`), so pushing into a wall stores no speed and the gun's spread (`Player.MoveSpeedRatio`) follows the real speed.
- **Ground snapping:** a body that was grounded, isn't jumping and ends a move off the ground is moved down onto ground found within `groundSnapDistance` (0.5 m) by a sphere cast (`Player.SnapToGround`), so running down stairs and ramps stays grounded.
- **Players don't collide with each other.** `Player.LetPlayersPassThrough` turns off collisions between the `LocalPlayer` and `RemotePlayer` layers at runtime (`Physics.IgnoreLayerCollision`); infected bodies are on `RemotePlayer` too. Shots are unaffected (hitboxes). Bodies still don't stay inside each other: each tick a live drone steps out of half of any horizontal overlap with another live drone or infected (`Player.StepApart`, `Core/MovementRules.StepApart`, moved by its `CharacterController` so walls still stop it), and the host moves the infected out of the other half (`InfectedDrone.StepOutOfPlayers`). Patient Zero and energy nodes hold their ground, so the drone takes the whole step. Walking into someone shoves them instead of blocking. Downed drones are skipped. Dead bodies (`DeadPlayer`) are on the `Ragdoll` layer (12), which players, shots, ground checks, grenades, cap drops and spawn sight checks ignore, because each machine simulates its own copy in its own place.

- **Ground check** (`Player.OnGround`): the controller touched ground on its last move, or a 0.15 m ray from `groundDetector` hits any scenery (`Player.WorldMask`: everything but players, guns and hitboxes; the `ground` mask is included but no longer limits it). It runs before the move (can jump, can sprint, ground or air rules) and after it; `[Networked] Grounded` holds the after-move result, so the gun's airborne spread and the HUD follow this tick.
- **Physics sync:** before the first tick of each batch, `Player.SyncPhysicsBeforeFirstTick` calls `Physics.SyncTransforms()` once (for all bodies). `NetworkTransform` puts bodies back where the simulation had them before ticks run, and with `Physics.autoSyncTransforms` off the `CharacterController` would otherwise move from a stale position.

Tests: `MovementRulesTests` (rates, air rules, slide, coyote/buffer window, and that the prefab's jump reaches the Prototype decks but not its crates).

### Hover look and sound (local, every client)

Measured in `LateUpdate` from how the body moved on this machine (after Fusion places it), so it needs no network traffic.

- `HoverVisuals` (added at runtime): the body model floats `lift` (5 cm) up and bobs `bobHeight` (3 cm), less while moving (`movingBob`). It leans into its movement (`leanPerSpeed`, `maxLean` 8°) on a spring (`leanFrequency`, `leanDamping`), so it tips into a start and rocks back a little when braking. A hover cushion (`Suspension`) sinks the body on landing and as it lifts off (about 3.5 cm for a full jump, at most `cushionDown` 7 cm) and springs back; the local player's gun rides it (`Player.UpdateWeaponHover`), the camera doesn't. The glow and its small point light (lit only on the 4 drones nearest the camera, `HoverVisuals.MaxLitDrones`) are placed on the ground below by a ray (`Player.WorldMask`), fading out and widening up to `glowFadeHeight` (4 m), so a player in the air shows where they are over. During a slide, the ground glow stretches behind the drone along its direction of travel. Hitboxes don't move with any of this, so it's kept small.
- Hits rock the body on the lean's spring (`HoverVisuals.Jolt`, from the health drop the host syncs, in a random direction; half with reduced motion).
- `WarpFlash`: a body spawning while protected (a respawn, or everyone at the match start; not bodies already there when you join) and a body leaving without dying while the match goes on (a player leaving, a bot making way) get a column of light in the player's colour with a flash and sparks, rising in or collapsing out.
- `PlayerSounds`: the hover loop's pitch and loudness follow speed (`Player.WalkSpeed`/`SprintSpeed`); a thrust sound when leaving the ground upwards faster than 5 m/s (a jump); a landing sound whose loudness and pitch follow the fastest fall since leaving the ground. Ground for sounds is any scenery, like the simulation. A slide's start scrapes (`Player.IsSliding`), and a new body materialises with a rising sweep; the rest is in [Sound and music](ui-audio-visuals.md#sound-and-music).

## Health, damage and death

- `maxHealth` 1000 (prefab). `[Networked] Health`.
- `TakeDamage(damage, attacker, weaponName, headshot, bulletDirection, hitOffset)` is **host only** and returns whether it killed. Ignored while dead or spawn-protected.
- Regeneration: after `regenDelay` (5 s) without damage, `regenPerSecond` (150) via a fractional `RegenBuffer`.
- Spawn protection: `spawnProtectionTime` 3 s; firing ends it (`EndSpawnProtection`). The protected player sees a countdown and remaining-time bar above the health panel. Other players see a translucent drone inside a cyan field that follows its stance. A soft band rises across the field while protection is active. Reduced Motion keeps the field steady.
- Falling below `Manager.killHeight` (-25 by default) kills, even when protected (`CheckFellOut`).
- Death is two-step: `Dead`/`DeathTick` set on the killing tick; `FinishDeath` on the next tick spawns the ragdoll and dropped cap, calls `Manager.PlayerKilled` and despawns the body. This allows trades.
- Feedback: `RPC_Damaged` (victim's screen, `FeedbackUI`), `Weapon.RPC_HitConfirm` / `RPC_ShieldHit` (shooter). Bots get `BotBrain.OnDamaged` instead.
- Ragdoll: `DeadPlayer` (local physics, not networked). The death camera first follows the flying cap or ragdoll, then cuts to the killer’s recorded first-person view when the host has a clip. The replay starts three seconds before impact and reconstructs both players’ gunfire, the victim’s gun and the same ragdoll and cap effects used in live gameplay. The impact frame uses the lag-compensated hitbox pose for player-fired shots. At detachment, playback uses the host’s live ragdoll origin, yaw, hit offset and launch seed. Later collisions run locally in the replay physics scene. The killcam displays the host’s respawn countdown. Press Jump to skip to the usual death camera or spectator view. The host’s respawn timer continues during playback. Falls and self-kills use the usual death camera.

## Spawning (`Manager.Spawning.cs`)

- Host spawns bodies with `Runner.Spawn(playerPrefab, ..., inputAuthority: player)`; bots with `PlayerRef.None` (`Manager.Bots`).
- Delays: `joinSpawnTime` 3 s after joining, `respawnTime` 5 s after dying (`TickTimer`s in `pendingSpawns`).
- Spawn point scoring penalizes points near or visible to enemies (`spawnSightPenalty`, `spawnRandomness`). Optional `SpawnSide` components give team sides a bonus (`ownSideSpawnBonus`). Glass doesn't block sight for this.

## Appearance (local only)

`DroneBody` (body, face screen, `Core/Faces`, `Core/FaceDesigns`), `DroneHands`, `PlayerCap` (hats from `Core/Hats`, unlocked by level; the four exclusive Outbreak hats, the Patient Zero Crown, Archivist, Evacuation Commander and Nightmare Sentinel, are earned from Outbreak records instead, see [match-and-modes.md](match-and-modes.md); earned exclusives are marked NEW in Customize once, tracked in PlayerPrefs `cosmetics.seenExclusives`), `HatMotion`/`HatDangle`/`HatSpinner`/`HatArcs`, `NeckSparks`, `KillSpark`, `CapshotBurst`. Colours come from `PlayerCap.ColorFor(actor)` or the team colour (`Manager.Teams`). Team accents share the player colour. The hat models also use fixed material colours for elements such as mushroom spots, felt, steel, frosting and the Golden Cap. Hats never change hitboxes. Face moods (`FaceMood`, local only): Hurt when hit, Surprised (wide eyes and a gasp, or a "!" on the faces drawn whole) on the first hit at full health, Happy after a kill (and for whoever grabs a dropped cap), Tired below 35% health, Win (a big grin and twinkles) on the winners from the end of a match (`Manager.ShowWinnerFaces`; none on a draw or in co-op), and CapLost (drooping eyes, worried brows and a frown, or a bead of sweat on the faces drawn whole) for 2 s on the player whose dropped cap someone else grabs (`RPC_CapTaken`; if they're down, when they respawn), while the grabber gets Happy. The award stage's match winners show Win. Mustache, Cat, Equalizer and Skull unlock at levels 42, 44, 46 and 48 respectively. The Viking Striker cap (level 44) is polished-gold slicked-back hair over a shaved undercut, with a banded top-knot whose long ponytail is a four-link `HatDangle` chain; the matching Striker face (level 33) has a heavy brow ridge over small deep-set eyes, a long nose and big thick lips that roar open on Happy. Equalizer shows one continuous row of bars across the face, with a different height pattern for each mood. Customize's Faces tab (main menu) has a REACTION button under the model that steps the model's face through every mood.

The drone, all cosmetic and local (hitboxes unchanged):
- **Colour:** a wide band of the player's colour (the skirt) round the lower body, so players read apart at range. In team modes the shell takes 45% of the team colour.
- **Jets:** miniature versions of the lobby launch exhaust use a coloured emissive plume and a bright inner core. The lower nozzle flares on jump take-off, settling into a short airborne flame; both rear pods flare above the current weapon-adjusted walking speed, with stronger thrust in a fast slide. Both are driven locally by `HoverVisuals` through `DroneBody.SetThrust`, reset on large position snaps, death and downing. The redesigned nozzles have bevelled ion rings, recessed throats and ceramic rear shrouds. Live thrust and ribbons share the same speed curve and use interpolated movement snapshots for remote players. Replay thrust is inferred from recorded positions and eased on the replay clock; interactive lobby and award jumps use the same small exhaust. Each rear engine bell pivots independently, with its plume and ribbon anchored to the outlet, and the ion rings brighten under load. The lobby deployment uses the actual lift outlet after stance changes. Exhaust width grows with jump and slide intensity. Low quality, reduced motion and distant drones use fixed merged rear bells, rings and plumes with neutral outlet anchors; nearby detailed drones keep independent vectoring. High quality allows a few independently phased, precomputed mesh motes under the existing light-selection budget. Replays reset thrust and ribbons at invalid position segments and dissipate exhaust on the aftermath clock. First-person-hidden exhaust is suspended, and downed hardware returns to rest. No extra particle systems, lights or network fields are needed.
- **Damage:** up to seven soot scorches appear as health drops below 85%, 75% and so on down to 25%, the last two with a glowing crack. They are placed at random per drone on the body and the sides and back of the head, and go again as it heals (`DroneBody.SetHealth`).
- **Draw calls:** parts that share a material and a colour and never move on their own are merged into one mesh each (`DroneBody.Merge`: trim, body lights, ears, ear lights, rear shrouds, and each engine bell and its motes). The merged meshes are cached and shared between drones.

## Modifying safely

- Keep simulation in `FixedUpdateNetwork` and networked properties; keep visuals in `Render`/`Update` and gated by `IsLocal` where personal.
- Tunables live on the prefab; script defaults may differ. Check `Player.prefab` before relying on a default.
- New per-player state that must survive host migration also needs `Manager.HostMigration` changes.

## PvP combat refinements

In team PvP modes, effective damage of at least 20% of maximum health within eight seconds of a teammate's kill earns an elimination assist (50 XP, no match score). The host clears damage history on full regeneration, death or disconnect; earned assists are replicated and carried with the player's stats. TDM shows assists on the scoreboard and personal results preserve K/D. Weapon mastery is independent local progression for each of the four gun forms (one point per kill, a second for a capshot), shown on Customize's weapon cards; mastery has no combat advantages or cosmetic unlocks yet. Warmup, the range and Outbreak do not count. In PvP a jump takeoff uses airborne control immediately, keeping sprint and slide momentum without granting extra speed. Damage indicators in PvP use the shot origin where available and vary size and persistence with effective damage. Unity multiplayer and visual tests are still required.
