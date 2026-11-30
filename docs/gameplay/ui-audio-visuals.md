# UI, audio and visuals

These systems are local presentation: they never decide gameplay and send nothing over the network (except where noted).

## Key pattern: built at runtime

Most UI, visuals and all sound are **created or restyled in code** so scenes and prefabs rarely change:

- `UITheme` / `UITheme.Hud` restyle the original scene UI (colours, Jura font, rounded shapes). `Launcher.Style`, `Launcher.Home` rearrange the main menu at runtime.
- `SettingsMenu`, `CustomizeMenu` (via `MenuPanel`), `ChatUI`, `FeedbackUI`, `HudFeedback`, `LoadingScreen`, `ControlsHint`, `FpsCounter`, `OptionPicker` build their objects in code.
- Drone, hands, hats, faces, gun body and effects are built from primitives and generated meshes (`DroneBody`, `DroneHands`, `PlayerCap`, `SurfacePrint`, `GunModel`, `GunParts`).
- Sounds and music are synthesized in code (`PlayerSounds`, `MenuAudio`, `MenuMusic`, `VictoryMusic`, `MatchMusic`). `MenuSoundHook` attaches menu blips to buttons.

When adding UI, follow this pattern and `UITheme` helpers instead of adding new scene objects, unless the feature clearly needs authored layout.

## Where things live

| Area | Scripts |
| --- | --- |
| Main menu | `Launcher.cs` (rooms, create/join, settings fields wired in `Menu.unity`), `Launcher.Home.cs`, `Launcher.Style.cs`, `MainMenu`, `MenuScenery`, `MenuBattle` (cosmetic bots), `RotateTowards` |
| In-match menus | `Pause.cs`, `SettingsMenu`, `CustomizeMenu`, `Manager.Scoreboard`, `Manager.Voting`, `AwardStage` |
| Menu design system | `UITheme.Menu` (tokens, panel chrome, section headers, switches), `UITheme.StyleButton*` (button styles), `MenuButtonFx` (hover / focus rail), `MenuReveal` (screen fade-in), `MenuNavigation` (controller focus brackets) |
| HUD and feedback | `UITheme.Hud` (layout and tokens), `HudFeedback` (health, weapon cluster, crosshair, kill confirmation), `FeedbackUI` (damage flash, kill feed, death screen), `Manager.ScoreStrip`, `Manager.CapArrows`, `Manager.Lobby` (lobby card), `Core/HudRules` |
| Controller / touch / browser | `MenuNavigation` (controller menus), `TouchControls`, `BrowserGamepad`, `Browser` + `Assets/Plugins/WebGL/Browser.jslib`, `BrowserGraphics` |
| Cameras | `Look` (player view), `DeathCam`, `MapCamera` (directed spectator/results camera) |
| Effects | `ShotEffects` (pooled), `BeamFade`, `KillSpark`, `CapshotBurst`, `NeckSparks`, `HoverVisuals` |
| Settings and saves | `GameSettings` (PlayerPrefs), `Data` (profile JSON; PlayerPrefs on WebGL), `GameInput` (rebinds in PlayerPrefs `input.bindings`) |

## Menu design system

Every menu (main menu and its tabs, settings, customize, option lists, pause menu, lobby card, results and the vote) is styled from `UITheme` at runtime, so the look lives in code, not in scenes:

- **Tokens** (`UITheme.Menu`): type scale `MenuDisplaySize` 56 / `MenuTitleSize` 34 / `MenuHeadingSize` 20 / `MenuBodySize` 18 / `MenuLabelSize` 15 / `MenuCaptionSize` 13; spacing `Space1`-`Space6` on a 4-unit grid; `ControlRadius` 6 and `PanelRadius` 10. Colours are the palette in `UITheme` plus `Hairline`, `Bracket`, `SurfaceHover`, `DangerText` and `DangerSurface`. Accent blue means interface and "you"; gold stays for cap shots.
- **Buttons** (`UITheme.ButtonStyle`): `Primary` (accent; the one main action on a screen: QUICK PLAY, CREATE MATCH, DONE, BACK TO MATCH), `Secondary` (dark surface, lighter on hover), `Ghost` (quiet: BACK, QUIT, RESET CONTROLS, leaving the results) and `Danger` (red text and hover: LEAVE MATCH, the host leaving the results). Every styled button gets an accent rail on its left edge while pointed at, or selected with a controller (`MenuButtonFx`; a mouse click's leftover selection doesn't show it). Selectors that open a list keep a downward chevron; buttons that step through values (`UITheme.StyleCycle`) point onwards; on / off settings show a switch (`UITheme.AddSwitch` / `SetSwitch`).
- **Panels** (`UITheme.PanelChrome`): the dark plate with corner brackets just inside each corner and a short accent tab on its top edge. Settings, Customize, the profile card, the XP summary and the vote have it; the lobby card and option lists have the brackets only. The controller's selection is shown with the same brackets in the accent (`MenuNavigation`).
- **Section headings** (`UITheme.SectionHeader`): caption size, accent, with a hairline running on to the right.
- **Transitions** (`MenuReveal`, added with `UITheme.Reveal`): the main menu's tabs, Settings, Customize and the pause menu fade in over 0.16 s as they open (the tabs also settle from 98.5% scale), in unscaled time. Only alpha and scale change, so input works throughout; scale is left off where code sets the scale (the settings panel's fit to the screen).
- Removed for restraint: the Quick Play glow outline and pulse, and the NEW badge's pulse.

- The scoreboard's header and the award stage's cards use the panel frame; award titles are in the accent and your own card is deep accent blue (gold stays for cap shots). The loading screen keeps its own full-screen look in the same palette.

### Settings (`SettingsMenu`)

Four tabs under the title, LB / RB to step through them; the panel opens on the tab it was left on.

| Tab | Contents |
| --- | --- |
| GAME | Look sensitivity X / Y, stick sensitivity, aim sensitivity, field of view; sprint (hold / toggle), invert Y, camera effects |
| AUDIO & VIDEO | Master, effects and music volume; graphics quality, colours (standard / colour blind), FPS counter |
| HUD | Crosshair size (75-150%), colour (white, green, yellow, cyan, magenta), centre dot, spread ticks, with a preview on a mid-grey plate. Saved in `GameSettings.Crosshair*`; `HudFeedback` applies them live (`CrosshairChanged`) |
| CONTROLS | Every keyboard / mouse binding in two columns (`GameInput.Rebindable`, including the form keys and chat), the controller's buttons in a third (`GameInput.GamepadRebindable`: the actions with a gamepad binding plus next / previous form), and RESET CONTROLS |

Controller rebinding (`GameInput.StartGamepadRebind`) waits for the A that pressed the row to be let go, takes any button but stick directions, and is cancelled by Start or after 8 seconds; Start and Pause stay unbindable so a menu can always be reached. Bindings are saved with the keyboard ones (`input.bindings`).

### Errors and connection

- A start or join that fails (`LoadingScreen.Fail`) stays on the loading screen with the reason in red and PRESS ANY KEY TO CONTINUE, until a key, click, tap or controller button, or 8 seconds.
- If the room list can't connect (`NetworkSession.LobbyFailed`), it says COULDN'T REACH THE MATCH SERVER and retries every 5 seconds; practice still works offline.

### Startup and audio

- The welcome dialog asks players using DEFAULT USERNAME to enter a name. A browser invite resumes after the name is saved. The first regular menu launch offers the offline Shooting Range tutorial if it is still incomplete. The player can start the tutorial or continue to the main menu. The offer is remembered in PlayerPrefs.
- Buttons and toggles in the main menu, pause menu and results use the same soft hover and press cues. The press has a lower pitch and gentler attack. These cues and the range completion chime follow Effects Volume.
- The Shooting Range plays the menu loop at 28% of its menu level and gives a chime once when the tutorial is completed. Music follows Music Volume and fades under loading.

### Player-typed text

Names and match titles are cleaned (`Core/TextRules.CleanName`: no `<` or `>`, control characters or runs of spaces; at most 20 characters for a name, 32 for a title) by the menu as they're typed and saved, and by the host for every name it's sent (`Manager.RPC_Register`), so nobody can put rich text tags into other players' screens. Room titles from other machines are escaped in the room list, names in the kill feed, scoreboard and award cards, and name tags render as plain text.

## Combat HUD

Laid out by `UITheme.StyleHud` on the map's `HUD` prefab when the map loads (the prefab objects stay where `Player`, `Weapon` and `Manager` look them up by path; only their look and place change), then driven by `HudFeedback`, `FeedbackUI` and `Manager`. Four clusters round a clear centre, canvas units at 1080 high:

| Where | What | Driven by |
| --- | --- | --- |
| Bottom left | Health: the number over a slim bar marked in quarters, with a red trail for damage just taken | `Player.RefreshHealthBar` → `HudFeedback.SetHealth` |
| Bottom right | Weapon: shots left (`HUD/Ammo/Text`), a status line left of it (the form's name, or SWAPPING CELL / TRANSFORMING / NO ENERGY), a segmented energy meter under both, the form strip above (`HUD/Arsenal`) and the plasma grenade above that | `Weapon.RefreshAmmo` → `HudFeedback.SyncWeapon` / `SetGunState`; grenade: `Weapon.RefreshGrenadeIndicator` |
| Top centre | Match clock with a score plate either side and the goal line under it; stays up while dead | `Manager.RefreshTimerUI`, `Manager.ScoreStrip` |
| Top right | Kill feed | `FeedbackUI` |
| Centre | Dot, spread ticks, hit marker, kill ring, cap shot stamp | `Weapon` (dot alpha, hit marker), `HudFeedback` |

- **Colour means one thing each** (tokens in `UITheme.Hud`): white and muted white for information, accent blue for you and the interface, `Capshot` gold only for cap shots, `Danger` red only for being hurt or out of energy, `Warning` amber for running low, `Shield` light blue for spawn protection. Health is white, amber from half and red from a quarter (`HudRules.StateFor`), as steps rather than a blend.
- **Energy meter:** one segment per shot in a full cell; a form with more than 12 (the machine gun) gets a smooth bar (`HudRules.EnergySegments`). The segment being refilled is drawn faint until that shot is ready. Swapping the cell sweeps an accent bar across the meter.
- **Form strip:** one slot per form with its number key; the active one is lit and underlined, a change of form fills the underline in under the new one. In Gun Game the forms the ladder hasn't given you are dimmed without keys. Hidden with touch controls (the SWAP button covers it), as is the grenade.
- **Score strip:** team modes show your team on the left, the other on the right, and "YOU'RE BLUE · FIRST TO 50 KILLS". Free for all and Cap Grab show YOU against the LEADER, or the 2ND while you lead outright (`HudRules.OpponentLabel`). Gun Game shows the form each is on ("2/4") and the kills to the next form. The plates show from the countdown on; the goal line throughout.
- **Death screen** (`FeedbackUI.ShowDeath`): ELIMINATED BY and the killer's name, the weapon (and CAPSHOT), and a respawn countdown. The countdown starts when the kill feed message arrives and runs `Manager.respawnTime`, so it's an estimate of the host's respawn; at zero it reads RESPAWNING until the body appears. A fall reads YOU FELL, your own grenade SELF-ELIMINATED.
- **Ultrawide:** the HUD and kill feed keep to a centred area no wider than twice the height (`HudRules.SafeInset`), so on 21:9 and wider the corners don't drift away from the crosshair. The damage flash and low-health pulse still follow the physical screen edges.
- The player's own name and the kills / deaths lines are still in the prefab and still written to, but not drawn (`Text.enabled = false`); the scoreboard and score strip carry that information. The XP popup is copied from the Kills text and turns its copy back on.
- **Message popup** (under the callouts, `Manager.ShowMessage`): match information, level-ups and objective XP take turns by importance (`Core/PopupQueue`). Urgent (CONNECTION LOST, a host change) show at once and clear the rest; info (team, STUCK!, match state) wait their turn but cut an XP message short; XP replaces XP and waits behind info. Repeats are dropped, at most 3 wait, and a message holds 1 s instead of 1.5 s while others wait.
- **Scoreboard** (`Manager.Scoreboard`): level, name (YOU, ping), cap shots (gold when above 0; the host counts them in `PlayerStats.Capshots`), score (KILLS, or CAPS in Cap Grab) and deaths. Ties are ordered by cap shots, then fewer deaths, then join order, the same on every machine. Rows are made once and reused.
- **FPS counter** (`FpsCounter`): bottom centre, clear of the kill feed.

## Combat feedback

Local presentation driven only by the host's RPCs, so it shows what the host decided (never a predicted hit that didn't count) and each event once.

| Event | Source (host) | Shown by | When |
| --- | --- | --- | --- |
| Hit / kill confirmation | `Weapon.RPC_HitConfirm` → shooter (once per target a shot or blast hurt; host forward ticks only, per-target damage merged per shot) | `FeedbackUI.ConfirmHit` → `HudFeedback.HitMarker`, `ConfirmKill`; hit / kill sound | Tick of the hit |
| Spawn shield hit | `Weapon.RPC_ShieldHit` → shooter | `FeedbackUI.ShieldHit` | Tick of the hit |
| Damage taken | `Player.RPC_Damaged` → victim (from the attacker, or a grenade's blast via `TakeDamage`'s `damageSource`) | `FeedbackUI.Damaged`: edge flash, directional chevron | Tick of the hit |
| Kill | `Manager.RPC_KillFeed` → everyone (from `FinishDeath`, the tick after the kill) | Kill feed row; for the killer "ELIMINATED name", callouts, XP; for the victim the death screen | Tick after the kill |

- **One per frame:** confirmations that land in the same frame (a shotgun blast or grenade catching several players) are merged in `FeedbackUI.LateUpdate`: one marker for the strongest (`HudRules.TierFor`) and one sound, and one view punch (`Weapon.RPC_HitConfirm`).
- **Hit marker tiers** (`HudFeedback`, four diagonal ticks that snap in round the crosshair): hit (white, sized and held by the hit's share of the target's health), head hit (amber diamond), kill (white, heavier, drifting out, with a ring), cap shot kill (gold, heaviest, with a gold ring), spawn shield (small, light blue). The dot, spread ticks and markers have a dark outline for bright scenery. A stronger hit marker keeps its hold if a weaker confirmation follows. The scene's own `Hitmark` image is kept hidden.
- **Kill sound once:** it plays with the kill's hit confirmation. The kill feed plays it only when that can't have arrived because the shooter's body is gone (a trade, or a grenade thrown before dying) and none has just played (`HudRules.KillSoundFallback`).
- **Capshot stamp:** the cap logo and CAPSHOT briefly pop above the crosshair. Consecutive Capshot eliminations within four seconds of each other use the same stamp with a count, such as CAPSHOT ×2. A regular kill or respawn resets the count. When the count covers the whole multi-kill, the stamp takes the place of the usual multi-kill callout.
- **Capshot burst:** five large four-point logo stars fan out from the head as an energy ring expands and fades. A spatial metallic pop leads into a rising energy sound. The detached cap gets a brief trail and kicks along the shot with extra loft. In Cap Grab, the same trail follows the cap on its flight to the host-selected pickup location.
- **ELIMINATED line:** under the crosshair, from the kill feed, the victim's name (gold for a cap shot); kills within 1.15 s list up to three names and add their XP in the same line.
- **Damage:** a brief red flash and a softer low-health pulse tint the outer 10% of each edge. Outlined coral chevrons point towards each source as you turn. Hits within 35 degrees of an active chevron refresh it (`HudRules.SameDirection`); up to four at once. A grenade points at the blast, including your own; one stuck to you has no direction.
- **Enemy rim light:** a narrow warm band on living opponents’ body and head shells helps them stand out against sky and shadow. Walls occlude it, and protected drones keep their ghost appearance.
- **Kill feed:** names escaped (`TextRules.Escape`), weapons upper case, gold only for cap shots, your own name in the accent in free for all (team colours in team modes) and an accent stripe on rows involving you. A death nobody else caused reads "[FELL]  NAME". New rows slide in.
- While the HUD is hidden (dead), markers aren't started, so nothing replays on the next spawn; sounds and the kill feed still play.

## Player camera and look (`Look`, `Player.UpdateCamera`, local player only)

- **Mouse:** no smoothing or acceleration. Degrees per count = sensitivity x `GameInput.MouseScale` (0.1) / 60 (`Look.DegreesPerCount`); the settings show the X value as cm per 360 at 800 DPI (`LookRules.CentimetresPer360`). New profiles start at 60 (0.1 degrees per count, about 11 cm per turn); saved profiles keep theirs. The DPI readout assumes raw mouse counts; browsers' pointer-lock movement may be scaled by the OS (unverified).
- **Gamepad stick:** separate from the mouse. A response curve (`LookRules.StickResponse`, exponent 2, round the stick so diagonals keep their direction) after the Input System's deadzone: half a push turns at a quarter speed. A full push turns `Look.StickYawSpeed` (180) and `StickPitchSpeed` (120) degrees a second times STICK SENSITIVITY (`GameSettings.StickSensitivity`, 0.3-2.5, default 1, shown in degrees a second). Aim assist slowdown and zoom-matched aiming apply as for the mouse.
- **Latency:** the mouse is read once per frame by `Look.SampleLook`, called from `Look.Update` and from `InputCollector.Take` before it sends `Yaw`/`Pitch`, whichever runs first, so a tick's shots use the aim drawn that frame. The view is applied in `LateUpdate`.
- **Sprint** is held, or toggled with the SPRINT setting (`GameSettings.ToggleSprint`); a controller's stick click always toggles. A toggled sprint stops when the player stops moving forwards (`GameInput.SprintWanted`).
- **Pitch** is limited to +-`Look.maxAngle` (85 in the prefab), which `InputRules.Sanitize` also enforces on the host.
- **Aiming:** turning slows by the zoom (`LookRules.ZoomSensitivity`: the ratio of the half-angle tangents of the aim and normal views; the scope's `Gun.scopeFov` or `Player.AimFovMultiplier` x the setting), times the AIM SENSITIVITY multiplier.
- **Field of view:** the setting (60-110, vertical), narrowed while aiming. With CAMERA EFFECTS on, up to +5 degrees at sprinting speed (from the real speed, `Player.HorizontalSpeed`) and +8 while sliding, capped at 120. Eased with `LookRules.Ease`, which matches the old 60 FPS feel at any frame rate.
- **Shake:** firing shake (`Gun.shake`) and the kill/grenade punch only roll the view, which leaves the crosshair on the real aim; their up and sideways kick moves the gun model. Off with CAMERA EFFECTS (`GameSettings.ScreenShake`). Recoil moves the real aim and is always on.
- **Crouching** lowers the view within about 0.15 s, matching shots, which start from the crouched height straight away (`Player.EyePosition`).
- No head bob; the gun drifts and trails slightly (`Player.UpdateWeaponHover`) and rides the hover cushion. The camera sits inside the 0.5 m capsule (near clip 0.2), so it doesn't clip walls; as players pass through each other, it can end up inside another player's body.

## Notes

- Colour-blind mode changes team and player colours (`PlayerCap.ColorFor`, team colours); use those helpers rather than hard-coded colours.
- HUD scales with screen height (phones and wide screens).
- Editor capture tools: **Tools → Capture UI Screenshots** (`UICapture`), **Tools → Capture Hats** (`HatCapture`).

## Visual review in Play Mode

Open the Shooting Range or an offline Test Site 07 match, then choose **Capshots → Visual Preview** in the Unity editor. Select the hat, face, weapon form, distance and action. **Replay from start** repeats the selected launch seed. **Loop** repeats the action. The range has 3, 10 and 18 metre views. Test Site 07 adds 25 metres and keeps the subject in front of the same cottage. Closing the window removes its camera, render target and separate physics scene.

The killcam timeline shows clip time, including the slowdown in final replays. The gold tick marks the lethal shot. Test Site 07 records the surface family and dominant impact normal for the representative pellet already carried per shot. Local and replay effects share the same particle shapes and colours. Live capshot bursts retain up to eight idle sets of confetti and stars for reuse.
