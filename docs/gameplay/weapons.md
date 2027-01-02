# Weapons and grenades

Every player carries **one transforming energy gun** with four forms (shortest range first): Shotgun, Machine Gun, Pistol, Sniper Rifle. Networking rules: [fusion.md](../networking/fusion.md). Visual design history: [weapon-redesign](../weapon-redesign/README.md).

## Scripts

| Script | Role |
| --- | --- |
| `Weapon.cs` (`NetworkBehaviour` on the Player prefab) | Firing, energy, cell swap, form changes, aiming, grenade cook/throw input; hit detection and damage on the host |
| `Core/Gun.cs` (`ScriptableObject`, menu **Create → Gun**) | Per-form stats; assets in `Assets/ScriptableObjects/Guns/`, referenced by `Weapon.loadout` |
| `Core/ShotRules.cs` | Spread/aim progress, deterministic pellet directions, recoil pattern, cap shot rule, hit weight |
| `Core/GunEnergy.cs` | Energy regen and when to auto-swap the cell |
| `Core/GunTransform.cs` | Form-change rules (`None` / `Instant` starting pick / `Morph`) and whether the gun may fire |
| `Core/GunForms.cs` | Loadout index lookups |
| `GunModel`, `GunParts`, `Core/GunDesign` | The gun's machined body, built in code from shared unit meshes |
| `GunMorph`, `GunSatellites`, `Core/GunSatelliteLayout` | Form-change animation and floating pieces (looks only) |
| `SoftSprites` | Soft glows, dust, smoke and scorch for `ShotEffects`, one mesh and draw call (`Resources/SoftSprite.shader`), stepped by its owner, so kill replays show them on the clip's clock. An impact gets a brief glow on the surface and a dust puff (not on metal, glass, touch or Reduced particle quality). A thrown grenade's blast gets a hot core, floor light, low smoke and a 5 s scorch when it's within 2 m of a floor. An ordinary kill gets a hot point, a glow in the dead player's colour and a wisp of smoke round its `KillSpark` rays, well under the Capshot burst. Sprites facing the camera are drawn up to 0.3 m nearer, so a drone's own body doesn't hide its kill glow. Glows are kept small so a drone behind them stays visible; Reduced Motion dims them |
| `GunFlash` (in `Weapon.cs`) | Muzzle flash: a point light, a small hot core and a soft flare in the shot's colour (one mesh, `Resources/SoftSprite.shader`), turned at random each shot. The flare shrinks to 40% as your own sights come up, halves with Reduced Motion and never shows through the sniper scope |
| `ShotEffects`, `BeamFade` | Pooled beams, scorch marks and sparks (hard surfaces throw a tight cone). A beam that passes close to the camera (not one leaving your own muzzle) is drawn thinner (to 50%), more see-through (to 20%) and clears sooner; beams far from the camera are up to 30% thicker. The scorch mark texture (`Textures/Bullethole.png`: a black hole, a heat-scorched lip and soot fading out) is drawn by `Tools/Bullethole/generate.py` |
| `Manager.Grenades.cs`, `PlasmaGrenade.cs`, `Core/PlasmaGrenadeRules.cs` | Plasma grenade flight, sticking and blast (host decides, clients show copies) |

The shotgun muzzle assembly recoils, the machine gun cycles its side modules, the pistol has a short muzzle stroke and the sniper extends its muzzle along the rail. The morph lock sound uses the same timing as the end of the parts’ travel.

## Gun assets (current values)

| Form | `damage` | `fireRate` (s) | `energyPerShot` | `burst` | `pellets` | Headshot × | Falloff start → end (m), min × | Move × |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| Shotgun | 160 / pellet | 0.5 | 14 | semi | 8 | 1.5 | 7 → 16, 0.25 | 1 |
| Machine Gun | 200 | 0.075 | 4 | auto | 1 | 1.75 | 12 → 30, 0.3 | 0.95 |
| Pistol | 400 | 0.2 | 10 | semi | 1 | 2 | 25 → 45, 0.4 | 1 |
| Sniper Rifle | 800 | 1.0 | 20 | semi | 1 | 2 | 100 → 200, 1 | 0.85 |

Players have 1000 health. `burst`: 0 semi, 1 auto, 2 burst. The sniper rifle has `scopeFov` 20 and `adsTime` 0.25 s (others 0.15). Each `fireRate` must be a whole number of 40 Hz ticks (`NetworkConfigTests`). Role expectations (shotgun one-shots point-blank, sniper one-shots headshots, etc.) are pinned by `GunBalanceTests` / `GunFormsTests`; update them deliberately when rebalancing.

The shotgun has bloom 58, 3.5° vertical camera kick and 9°/s recoil recovery. Its airborne spread scale is 0.7, so the shared 2× penalty becomes 1.4×; other forms retain 2×. Seven of eight body pellets kill through 7 m, but six do not. At 10 m even all eight body pellets cannot one-shot a full-health drone.

The machine gun keeps 200 body damage through 12 m and falls to 60 at 30 m. Its full movement spread multiplier is 1.35 (40.5 bloom at full speed). The pistol's full movement spread multiplier is 1.2 (24 bloom at full speed before ADS or airborne modifiers). These asset values apply to human players, bots and Outbreak.

Sniper field of view is a local setting from 20° (default) to 32°. Larger values reduce magnification. Replay uses the viewer's setting. Leaving deep zoom uses the faster scope easing. ADS spread and timing remain unchanged.

## PvP balance telemetry

The host aggregates trigger pulls, damaging trigger pulls, effective health damage, kills and mean damaging-contact distance by form, separately for human and bot shooters. Warmup, friendly fire, protected hits, range drills and Outbreak are excluded from damage statistics. Completed matches log a report and desktop builds append it to `weapon-balance.txt` under `Application.persistentDataPath`. No player identifiers or external upload. Host migration starts a new telemetry segment; incomplete matches are not guaranteed to be saved. Accuracy is per trigger pull, not per pellet. Each report ends with human and bot summaries (damage, kills, damage per combat second, clean wins and losses) and each form's share of equipped time on that map and mode.

Read each row as an aggregate across living players in that group. Empty samples show n/a.

- Combat time counts equipped ticks for two seconds after each trigger including misses. Windows overlap without double counting and end on a form change or death. Damage per combat second includes cooldown and reload time within those windows. Opening range averages damaging contacts against full health. Clean W/L pairs a clean TTK kill with the defender's equipped form at the lethal hit, excluding unarmed defenders. It does not require return fire.
- Equipped time includes transitions into a form. Active time excludes morphing, cell swaps and grenade cooking or throwing, but includes cooldowns and idle time. Damage per active second measures match usage. Switches count non-instant changes into the form per minute equipped, excluding forced Gun Game changes.
- Hip, raising and full ADS split all triggers by sight state. Clean time to kill runs from first damage at full health through lethal damage from the same body and form, excluding intervening healing or other damage. One-shot kills count as zero milliseconds.
- Estimated target samples use the closest angular opponent within roughly four degrees plus 0.45 m of body allowance before spread. A blocked centre or no candidate leaves range unknown. These are current host poses, so latency can skew results. Target accuracy requires damaging that candidate. Dash is the first 200 ms of a dash while airborne and overlaps airborne counts. Only triggers with no damage contribute to estimated miss ranges.
- In Cap Grab, scored includes any non-denied pickup, even by a different player. Shooter pickups are a subset. Unclaimed includes expired and outstanding drops at match end.

In the shooting range's free practice the target takes the same damage as a player in a match, and a line under the crosshair shows each hit's damage and the health left, then the hits and seconds the kill took from the first hit (`Manager.RangeTargetHit`). The guided lessons keep their own rule: only capshots, and plasma in the grenade step, count.

In **Settings → Video → Copy Weapon Balance Report**, the host can copy up to three completed reports from the current session, including in WebGL. Reports include version, map, mode, lethal capshots and effective damage per trigger. Each damaging target contributes one contact to a distance band (under 8 m, 8 to under 25 m, or 25 m and beyond). Misses count in overall accuracy only. Compare human samples from similar modes and maps. Contacts by range measure outcomes on hit and cannot establish accuracy by range.

## Local combat presentation

First-person and display guns use cached, recessed profiles on the receiver, slide or sleeve, rotary coupling, shotgun pump and sniper barrel. The parts keep their original bounds and share the existing finish materials. The prewarmer builds one profile per frame with recess depth in UV4 before upload. The studio shader evaluates tread only on grip materials and fades it at distance. All finishes but Titanium and Ceramic lay a pattern over the chassis, and some over the panels (`GunFinishes.CoatOf`, drawn by `Core/SurfacePatterns`): gold veins (Onyx), a star map (Midnight), verdigris (Copper), ice splinters (Arctic), scrollwork (Gold, on every part), flames (Afterburn), and the same-named drone skins' patterns. It's laid on from the side each face is turned to, in metres from the part's middle (`GunParts.Merge` keeps part sizes in UV3), so merged and separate parts look the same. Remote guns and replay bystanders use standard bodies, switching to simpler geometry beyond 12 m and back within 10 m of their local viewer or replay camera. The replay shooter keeps the first-person mesh. Settled guns in a match are drawn from merged meshes (`docs/technical/performance.md`).

Side lights follow their carrier's pivot through cell swaps. Muzzle and stock pieces share their respective idle phases. A shot sends a short pulse along the vents, sampled from shot age. Aiming attenuates the pulse and reduced motion removes it.

Hard scenery impacts with spare sparks use one slot for a brief contact mark. Metal throws fast streaks, glass scatters thin chips and soft surfaces keep their dust. Ordinary drone destruction opens a segmented discharge around the debris. Capshots keep their own burst.

Plasma trails use five tapered sections sampled from an 80 Hz visual history. Blast shells use a transparent rim without depth writes. Replay drone discharges follow clip time, including the slowed finish. With enough cosmetic density, the blast draws a short segmented ring using existing spark slots. Its radius is decorative. Reduced motion replaces the pulsing fuse with a steady charge cue, shortens the trail, suppresses both rings and softens the flashes.

The form change lifts parts clear of the housing and seats them at the existing lock cue. Reduced motion shortens the lift and removes overshoot. The pistol has a short return, the machine gun offsets its two sides, the shotgun fans open during recharge and the sniper draws back along the rail. These strokes use shot age for replay sampling.

Sensitivity tracks lens zoom through ADS entry and exit. Recoil damping integrates the coupled kick and recovery at the equivalent 60 Hz response. ADS kick reduction follows simulated aim progress and changing form resets the burst pattern. Shot cadence, damage, spread and transformation lock duration are unchanged.

### Viewmodel and replay motion

The model samples its return stroke from shot age. The automatic form settles in 135 ms, the pistol in 200 ms, the shotgun in 340 ms and the sniper in 400 ms. Reduced motion scales down the impulse and removes forward overshoot. Live and replay guns use the same positional recovery. This does not change the recoil applied to aim or the spread calculation.

The hip-to-sight travel eases into the authored alignment. Sprint, slide and hover offsets settle sooner as the sight comes up. The machine gun keeps the original dot centre under a thinner sight hood. Replay scope magnification uses the same tangent interpolation as the live viewmodel.

## Energy and forms (`Weapon` fields, script defaults)

- Shared pool `maxEnergy` 100; refills `regenRate` 40/s after `regenDelay` 0.9 s.
- During a swap, the hand follows the socket, the satellites fan out and the new cell aligns before insertion. The hand-held cell gives way to the core at 58% of the swap. Ejection uses the sampled reload progress so a replay can start mid-swap. Reduced motion limits roll, travel and flashes and suppresses the cell tumble.
- During form changes, machined parts slide along their guides and seat at the 80% lock cue. Only the release axis compresses briefly after lock, and only with normal motion.
- Cell swap (Reload, or firing on empty) takes `cellSwapTime` 1.8 s; `autoSwapPatience` 0.25 s waits for the refill when only slightly short.
- Changing form takes `morphTime` 0.35 s; the gun can't fire or aim meanwhile. A new body holds the form the player last chose this session (`GunFormRequest`, on their own game; Gun Game presses don't count), else the starting form (`GameSettings.StartingGun`, or `defaultStartingGun`). It may be taken instantly in the first `StartingFormSeconds` (1 s) after spawning.
- The requested form is sent in every input (`PlayerInputData.WeaponSlot`) so a lost input can't lose a change.
- Gun Game overrides the form from the ladder (`Manager.GunGame`, `Core/GunGameRules`).

## Firing pipeline (`Weapon.FixedUpdateNetwork` → shot)

1. Checks via `GunTransform` (not morphing, swapping, throwing or cooking), energy and `FireCooldown`.
2. Updates energy, cooldown and `ShotCount` on every run of the tick; ends spawn protection.
3. `if (!Runner.IsForward) return;` – raycasts, damage and effects happen once.
4. For each pellet: deterministic direction from `ShotRules.PelletDirection` with current bloom (aim progress, movement and airborne multipliers) → lag-compensated raycast (bots: `BotRaycast`).
5. Host: per-target damage summed over pellets with `Gun.DamageAt(distance, headshot)`; no friendly fire (`Manager.AreEnemies`); cap shot if the head took ≥ half the damage (`ShotRules.IsCapshot`); `Player.TakeDamage`; `RPC_HitConfirm` or `RPC_ShieldHit` to the shooter.
6. Glass: `OfficeGlass.Shoot` (shots pass through the Glass layer but crack/shatter panes).
7. Effects: shooter and host draw their own; observers get the sniper path in `RPC_SniperTrace` or re-trace other forms locally from `RPC_Shot`.
8. Shooter only: `KickView` recoil/shake from the `Gun` "Feel" fields.

### Sniper penetration

The first hitbox on each distinct enemy determines its hit zone. Allies, dead drones and glass cost no penetration. Solid scenery and protected enemies stop the beam. In PvP the first three enemies take 100%, 80% and 60% of normal damage. A Capshot stays lethal at each position. Outbreak allows five infected (then 40% and 20%), preserving infected damage rules and armor. One trigger contributes at most one accuracy hit.

PvP pays one bonus per shot in place of the rapid multikill bonus. Two kills earn **Collateral** (100 XP) or **Double Capshot** (200 XP). Three earn **Triple Collateral** (300 XP) or **Triple Capshot** (500 XP). Practice scaling applies. Each victim retains their own kill feed entry, score rules and cap drop. The play gets extra highlight weight and a slower impact sequence.

The career card tracks collateral eliminations, double and triple Capshots and most kills with one sniper shot. Permanent challenges unlock outside practice for two kills (Two Birds), two Capshots (Perfect Alignment) and three kills (Thread the Needle) in one sniper shot.

## Plasma grenade (`Core/PlasmaGrenadeRules`)

Carry `MaxCarried` 1; recharge `RechargeTime` 15 s. Fuse 3 s from button press (cooking); thrown on release. Sticks only to enemies; stuck fuse 1.5 s and a stuck grenade always kills (`StuckDamage`). Blast radius 6.5 m (1000 at centre down to 150 at edge, walls shield, teammates excluded, thrower included). Flight is simulated by the host in `Manager.Grenades`; `PlasmaGrenade` is a local visual corrected by host RPCs.

## Cap snatch and shove (`Weapon.Snatch`, `Core/SnatchRules`)

The Snatch button (E, right stick press, touch GRAB; rebindable) grabs with the free hand, whatever the gun is doing (not while cooking a grenade). Each press starts a 0.8 s cooldown (`SnatchCooldown`, networked) and ends spawn protection. The host picks the nearest living enemy whose body is within 2.8 m (flat) and 50° of the grabber's view, with clear line of sight, using a lag-compensated `OverlapSphere` so targets are where the grabber saw them (bots: no rewind, own hitboxes skipped).

- **From behind** (grabber within 60° of the target's back, using the target's rewound yaw): the cap is taken and the target dies (`Manager.SnatchWeaponName` "SNATCH"). Not a capshot. No cap drops: the ragdoll keeps the cap until the snatcher's hand reaches it (`DroneHands.SnatchReach`), then it shrinks away (`DeadPlayer.LoseCap`) as it appears in the hand. In Cap Grab and Team Cap Grab it scores 1 for the snatcher at once, with cap XP and the caps-grabbed challenge.
- **Otherwise: a shove.** 200 damage (`ShoveDamage`) and, if it doesn't kill, a push away of 16 m/s plus 5.5 m/s up (airborne about half a second, several metres) (`Player.Push`, host-only; the victim's prediction is corrected). A lethal shove is a plain kill named "SHOVE" (no cap, no Cap Grab score).
- Gun Game: after the last form you have no gun and a snatch or shove kill is the only way to win; earlier snatches and shoves don't count ([modes](match-and-modes.md)). Grab kills record a kill replay like gun kills: it plays the free hand's snatch or shove (and hides the gun for Gun Game's unarmed step), and its card names SNATCH or SHOVE (`KillReplayClip.SnatchFlag` / `ShoveFlag` / `UnarmedFlag` in `DeathFlags`). So a snatch that wins the match is the final kill cam.
- In the range the drill target takes no shove damage (it's only pushed); a snatch takes its cap. The drill's last two steps teach both (`Manager.RangeGrab`).
- Looks (`RPC_Grab`, cosmetic, to everyone; the grabber's own swing starts at once): the free hand lunges open and closes on air (`DroneHands.Grab`), lands a flat palm for a shove, or pinches the snatched cap by its visor, brim or lower rim (`DroneHands.MeasureCapHold`) and pulls it out to the left of the gun, well to the lower left of the crosshair (about 28% across and 75% down the screen) (`DroneHands.GrabHand`), then dips, throws it up, lets it flip once in the air (`HandMoves.CapAt`), catches it on an open palm and returns (one of six variations, and a seventh with gold sparks for a golden cap; see [Hands](ui-audio-visuals.md)) (`SnatchTime` 1 s; a miss or shove takes `GrabTime` 0.4 s). Synthesized whoosh, shove thump and snatch pop (`PlayerSounds.PlaySwipe` / `PlayGrabImpact`); sparks at the contact for a shove, the capshot burst for a snatch; the grabbed player's view jolts. The snatcher gets the Capshot stamp titled CAP SNATCHED! (`HudFeedback.ShowStamp`), with the capshot kill marker and sound. Kill feed icons: `UITheme.SnatchIcon` and `ShoveIcon`.

## Extending safely

- New stats belong on `Gun`; logic that can be pure belongs in `Core/` with a test.
- Adding a fifth form touches `Weapon.MaxGuns` (4), the loadout, input slots (`GameInput.Weapon1..4`, `InputCollector`), `GunDesign`/`GunSatelliteLayout`, `GunGameRules`, `BotLogic` form choice, HUD icons and tests.
- Keep cosmetic RPCs cosmetic; keep damage host-only.
