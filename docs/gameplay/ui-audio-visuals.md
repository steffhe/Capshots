# UI, audio and visuals

These systems are local presentation: they never decide gameplay and send nothing over the network (except where noted).

## Key pattern: built at runtime

Most UI, visuals and all sound are **created or restyled in code** so scenes and prefabs rarely change:

- `UITheme` / `UITheme.Hud` restyle the original scene UI (colours, Barlow fonts, rounded shapes). `Launcher.Style`, `Launcher.Home` rearrange the main menu at runtime.
- `SettingsMenu`, `CustomizeMenu` (via `MenuPanel`), `ChatUI`, `FeedbackUI`, `HudFeedback`, `LoadingScreen`, `ControlsHint`, `FpsCounter`, `OptionPicker` build their objects in code.
- Drone, hands, hats, faces, gun body and effects are built from primitives and generated meshes (`DroneBody`, `DroneHands`, `PlayerCap`, `SurfacePrint`, `GunModel`, `GunParts`).
- Sounds and music are synthesized in code (`PlayerSounds`, `MenuAudio`, `MenuMusic`, `VictoryMusic`, `MatchMusic`). `MenuSoundHook` attaches menu blips to buttons.

When adding UI, follow this pattern and `UITheme` helpers instead of adding new scene objects, unless the feature clearly needs authored layout.

## Where things live

| Area | Scripts |
| --- | --- |
| Main menu | `Launcher.cs` (rooms, create/join, settings fields wired in `Menu.unity`), `Launcher.Home.cs`, `Launcher.Style.cs`, `MainMenu`, `MenuScenery`, `MenuBattle` (cosmetic bots), `RotateTowards` |
| In-match menus | `Pause.cs` (button column, match summary card, leave confirmation), `SettingsMenu`, `CustomizeMenu`, `Manager.Scoreboard`, `Manager.Voting`, `AwardStage` |
| Menu design system | `UITheme.Menu` (tokens, panel chrome, section headers, switches), `UITheme.Components` (shared factories: layout, cards, tabs, setting rows, sliders, switches, selectors, tags, profile, input hints, safe area, map thumbnails), `UITheme.StyleButton*` (button styles), `MenuDialog` (modal confirmations), `MenuButtonFx` (hover / focus rail), `MenuReveal` (screen fade-in), `MenuNavigation` (controller focus brackets, modal scope), `Core/MenuRules` (pure layout and card-state rules) |
| HUD and feedback | `UITheme.Hud` (layout and tokens), `HudFeedback` (health, weapon cluster, crosshair, kill confirmation), `FeedbackUI` (damage flash, kill feed, death card, elimination/objective cards, callouts, start countdown), `UITheme.Announce` (announcement tokens, sparkle and shield sprites, cards, cinematic bands), `Manager.ScoreStrip`, `Manager.CapArrows`, `Manager.Minimap`, `Manager.Lobby` (lobby card), `Core/HudRules` |
| Controller / touch / browser | `MenuNavigation` (controller menus), `TouchControls`, `BrowserGamepad`, `Browser` + `Assets/Plugins/WebGL/Browser.jslib`, `BrowserGraphics` |
| Cameras | `Look` (player view), `DeathCam`, `MapCamera` (directed spectator/results camera) |
| Effects | `ShotEffects` (pooled), `BeamFade`, `KillSpark`, `CapshotBurst`, `NeckSparks`, `HoverVisuals` |
| Settings and saves | `GameSettings` (PlayerPrefs), `Data` (profile JSON; PlayerPrefs on WebGL), `GameInput` (rebinds in PlayerPrefs `input.bindings`) |

## Menu design system

Every menu (main menu and its tabs, settings, customize, option lists, pause menu, lobby card, results and the vote) is styled from `UITheme` at runtime, so the look lives in code, not in scenes. `Resources/UI/CapshotsWordmark`, `CapshotIcon` and `CapshotSparkleTrio` provide the shared brand and capshot artwork; the WebGL template uses its matching white horizontal logo and blue app icon:

- **Typography** (`UITheme.FontRole`): Barlow Condensed Bold for major headings and achievements, Barlow SemiBold for HUD values, scores and timers, Barlow Medium for interface text, and Barlow Regular for descriptions and secondary lines. The bundled fonts and license are in `Assets/Resources/Fonts`; Liberation Sans supplies missing glyphs. Player names and world signs share a runtime TextMesh Pro Barlow atlas with the original TMP font as fallback.
- **Tokens** (`UITheme.Menu`): type scale `MenuDisplaySize` 56 / `MenuTitleSize` 34 / `MenuHeadingSize` 20 / `MenuBodySize` 18 / `MenuLabelSize` 15 / `MenuCaptionSize` 13; spacing `Space1`-`Space6` on a 4-unit grid; `ControlRadius` 9 and `PanelRadius` 14. Palette (`UITheme`): navy `Backdrop` #101925, `Panel` #182536, `Surface` #26374A, `Border` #425367, accent cyan #70CBFF (`AccentInk` #101925 is the text on it), `Opponent` orange #FFA66C, `Success` mint #75DFCA, `Reward` gold #FFDC80, text #F4F8FC and muted #A1B2C5, plus `Hairline`, `Bracket`, `SurfaceHover`, `DangerText` and `DangerSurface`. Cyan means primary actions, selection and "you"; mint means ready / saved / recommended; gold is kept for unlocks, rewards and cap shots.
- **Buttons** (`UITheme.ButtonStyle`): `Primary` (cyan with ink text; the one main action on a screen: QUICK PLAY, CREATE LOBBY, DONE, RESUME), `Secondary` (dark surface, lighter on hover), `Ghost` (quiet: BACK, QUIT, RESET TAB TO DEFAULTS, leaving the results) and `Danger` (red text and hover: LEAVE MATCH and the confirm in leave / reset dialogs). Every styled button gets an accent rail on its left edge while pointed at, or selected with a controller (`MenuButtonFx`; a mouse click's leftover selection doesn't show it). Selectors that open a list keep a downward chevron; buttons that step through values (`UITheme.StyleCycle`) point onwards; on / off settings show a switch.
- **Sliders** (`UITheme.StyleSlider`): a thin track, an accent fill from the track's start to the handle's centre, and a round 20-unit white handle. The handle's slide area has no height, because Unity's `Slider` stretches the handle over that area's height.
- **Components** (`UITheme.Components`): `NewButton`, `NewCard` (title, description, optional art and chevron: home actions, mode cards, cosmetic cards, the welcome's range card), `SetSelected` (cyan outline and wash), `NewTabs` (horizontal or vertical, LB / RB via `Step`), `NewSettingRow` + `NewSlider` / `NewSwitch` / `NewSelector`, `NewTag` (EQUIPPED, NEW, LVL n, READY), `NewProfile` (name, level, XP bar), `NewScroll`, `Stack` / `Columns`, `NewGradient` (cheap contrast behind controls, no blur), `NewSafeArea` (`MenuSafeArea`, one per screen) and `MenuInputHints` (keyboard or controller hints, refreshed only when the device changes; hidden on touch-only devices). Textures (gradients, outline, map thumbnails from `Resources/MapThumbnails/<build index>`) are made or loaded once and cached.
- **Dialogs** (`MenuDialog.Open`): a modal on its own canvas (sorting order 900) with a click-blocking dim layer; `MenuNavigation.PushModal` keeps the controller inside it, Esc / B cancels when it has a cancel, and closing hands focus back. `MenuDialog.IsOpen` (also true in the frame it closed) lets menus underneath leave Esc / B alone. Used for leaving a match, resetting a settings tab and the first-visit welcome (whose RANDOM NAME button lets a controller-only player get past the name).
- **Panels** (`UITheme.PanelChrome`): the navy plate with a short accent tab on its top edge; corner brackets only where asked (used sparingly). The controller's selection is shown with brackets in the accent (`MenuNavigation`).
- **Corners and sliders:** rounded fills and selection outlines compensate for each canvas's reference pixels per unit, preserving their canvas-unit radii across legacy scenes and new UI. Create Match and Settings share `StyleSlider`: a 6-unit track, accent fill and 18-unit round handle.
- **Section headings** (`UITheme.SectionHeader`): caption size, accent, with a hairline running on to the right.
- **Transitions** (`MenuReveal`, added with `UITheme.Reveal`): screens fade in over 0.18 s as they open (the main menu's tabs also settle from 98.5% scale), in unscaled time. Only alpha and scale change, so input works throughout. **Reduced motion** (`GameSettings.ReducedMotion`, in Settings) shortens the fade to 0.1 s with no scale and stills the menu camera's drift.
- Removed for restraint: the Quick Play glow outline and pulse, and the NEW badge's pulse.

- The gameplay and final scoreboards share columns (per mode, see [match and modes](match-and-modes.md)) and a cyan-tinted local-player row. The gameplay board also shows pings and the room code when available.

### Results and awards

The results screen groups the outcome and team scores, personal metrics, scrollable scoreboard, map vote, XP and cosmetic rewards on flat navy panels. Selected votes have a cyan outline and checkmark; leading and tied counts remain visible. The next-map countdown and leave/end-lobby controls stay in the footer.

The awards stage keeps its animated 3D drones, interaction and sequential reveals. Its title band sits above the stage, and each winner has a rounded card with stacked award rows, a four-point star and the award's detail. The local player's card is outlined in cyan; Capshot King and Untouchable use gold, Punching Bag is muted, and other awards use cyan.

### Main menu (`Launcher.Home`, `Launcher.Style`)

A persistent top bar (wordmark, PLAY / CUSTOMIZE / SETTINGS tabs, stepped through with a controller's LT / RT, profile with level and XP bar, next-unlock chip) over the live 3D drone and scenery, with a left gradient for contrast. The backdrop is a lunar station built in code round the menu model (`MenuStation`, from `MenuScenery`). It switches off the scene's town (`Town Backdrop` and the `Envirnoment` floor) and builds a landing pad at the same height, with a collider so `MenuBattle`'s bots still find ground. Around the pad: habitat modules, a dome, a comms mast with a dish and a blinking beacon, solar arrays, a parked lander and fuel tanks, all clear of the bots' arena, on `MoonSurface`. The Moon's sky has the Earth placed above and to the right of the camera's view and a low sun from the left. The rim light on the model is a cool earthlight. The old dusk fog only applies if the station can't be built (no model). The drone is shifted right to clear the menu cards. Home: a PLAY heading and vertical action cards (REJOIN MATCH first for five minutes after a dropped connection), with QUICK PLAY primary, followed by Create Match, Join Match, Shooting Range (Range Tutorial until done) and Practice. Quit is hidden on WebGL. Create: a non-scrolling panel with mode cards above three columns (arena thumbnail and match name, RULES, BOTS); BACK and CREATE LOBBY stay visible in its footer. The complete panel scales to the available safe width and height. The groups follow the picked mode: the target reads kills or caps, Gun Game's ladder hides it, each group has a note on the mode's rules and bot behaviour, and BOT SKILL only shows while bots are on. Create and Join are both panels docked on the left like Customize: 80 units in from the screen's left edge, centred top to bottom, and scaled down to fit (`Launcher.DockLeft`). Join is a JOIN MATCH panel (no logo, as it's in the top bar) with the room-code field and its status line (with a controller and nothing typed, JOIN opens a code picker: a slot per letter, up / down changes the letter, left / right moves, A joins), then the open match list in a lighter well, rows 640 wide. Under the next-unlock chip, the challenges card (`Launcher.Challenges`, with an accent stripe down its left edge) has a gold NEW badge the first time a day's set is shown, a larger CHALLENGES heading with how many are done (e.g. 2/4) and body-size challenge titles, then lists the three daily challenges and the weekly one with progress bars and their XP reward in gold, the hours until the next daily set, and a lifetime line (matches, win rate, K/D, time played).

### Customize (`CustomizeMenu`)

Tabs HATS / FACES / WEAPON (LB / RB), each a scrolling grid of cards; hats and faces use three columns. Card states: available, hovered (previews on the live drone), selected (keyboard / controller focus), EQUIPPED (cyan), PREVIEW (a locked item pinned on the drone), LVL n (locked, dimmed; preview only, `MenuRules.CanEquip` blocks equipping), NEW (gold, unlocked since last opened). On the menu's drone, a locked hat previews as a see-through grey ghost, and a locked face as a dim grey hologram on the screen that pulses slowly (`DroneBody.SetFace(face, lockedPreview)`). The label under the model reads LOCKED PREVIEW · LVL n, dimmed, instead of PREVIEW. Weapon cards show the gun's own image and a stats line. Hat and face cards show a small picture above the name (`CosmeticIcons`), made by the game the first time Customize opens, one per frame, the open tab first, and kept for the session. A face is drawn from its normal-mood shapes (`FaceDesigns`) on the dark visor. A hat is rendered once off-screen on layer 14 (`Layers.IconRender`), on an unseen head, three-quarters from the front and framed to its bounds. Locked items' pictures are dimmed. No image files are involved, so they always match the 3D hats and faces.

### Pause menu (`Pause`, `UITheme.StylePause`)

The match keeps running visibly behind a navy wash. A rounded button card on the left contains RESUME, lobby READY / START MATCH NOW for the host only, range options, SETTINGS, CUSTOMIZE, LEAVE MATCH, and the room code with COPY INVITE LINK. On the right a CURRENT MATCH card shows the map thumbnail, mode, map, clock, score, goal and player count, read from `Manager`'s presentation accessors (`MapDisplayName`, `ClockLabel`, `ScoreSummary`, `GoalSummary`) four times a second while open; it hides while Settings or Customize is open. Both cards are centred and scaled together to fit the safe area, including additional lobby/range controls. LEAVE MATCH asks in a `MenuDialog` (END LOBBY for the host on the results screen).

### Lobby card (`Manager.Lobby`)

Top left during a lobby's warmup: MATCH LOBBY with a room-code card, the ready count over a mint bar, a row per person (you tinted cyan; the host with a gold HOST tag and star; a mint READY or grey WAITING pill), bots listed as always ready, the cyan countdown, the status line and how to ready up. Presentation only: ready and start still go through `RPC_SetReady` / `ForceStart` on the host.

### Loading screen (`LoadingScreen`)

Full screen over the glow backdrop: the map's thumbnail (when the map is one of `Launcher.Maps`) behind a lower information band containing the mode, map name, tip, spinner, real status line (FINDING A MATCH, JOINING ..., LOADING MAP, RETURNING TO MENU) and an indeterminate bar. Content sits in the safe area.

### Settings (`SettingsMenu`)

Four category cards down the left under the title, with a scrollable settings page on the right; LB / RB steps through the categories and the panel opens on the tab it was left on.

| Tab | Contents |
| --- | --- |
| GAME | Look sensitivity X / Y, stick sensitivity, aim sensitivity, field of view; sprint (hold / toggle), invert Y, camera effects |
| AUDIO & VIDEO | Master, effects and music volume; graphics quality, frame rate (30 / 60 / 120, phone builds only), colours (standard / colour blind), FPS counter |
| HUD | Crosshair size (75-150%), colour (white, green, yellow, cyan, magenta), centre dot, spread ticks, dynamic spread (off pins the ticks at the minimum gap), extra gap (0-12 px), thickness (1-4), outline, with a preview on a mid-grey plate. Saved in `GameSettings.Crosshair*`; `HudFeedback` applies them live (`CrosshairChanged`). HUD size (75-125%, scales the health, weapon and form panels; never the crosshair), panel opacity (40-100%), HUD animations (off stops the readout pops/pulses and the cap shot stamp's motion, like reduced motion) and kill feed visibility, and an optional minimap (off by default). Saved in `GameSettings.Hud*`/`ShowKillFeed`/`ShowMinimap`; applied live (`HudChanged`) |
| CONTROLS | Every keyboard / mouse binding in two columns (`GameInput.Rebindable`, including the form keys and chat), the controller's buttons in a third (`GameInput.GamepadRebindable`: the actions with a gamepad binding plus next / previous form), and RESET CONTROLS |

Controller rebinding (`GameInput.StartGamepadRebind`) waits for the A that pressed the row to be let go, takes any button but stick directions, and is cancelled by Start or after 8 seconds; Start and Pause stay unbindable so a menu can always be reached. Bindings are saved with the keyboard ones (`input.bindings`).

### Errors and connection

- A start or join that fails (`LoadingScreen.Fail`) stays on the loading screen with the reason in red and PRESS ANY KEY TO CONTINUE, until a key, click, tap or controller button, or 8 seconds.
- If the room list can't connect (`NetworkSession.LobbyFailed`), it says COULDN'T REACH THE MATCH SERVER and retries every 5 seconds; practice still works offline.
- A match lost to a dropped connection says CONNECTION LOST · REJOIN FROM THE MENU; the menu's REJOIN MATCH card joins the same room code again (see [fusion.md](../networking/fusion.md#rejoining-after-a-dropped-connection)).

### Startup and audio

- The welcome `MenuDialog` asks players using DEFAULT USERNAME to enter a name. A browser invite resumes after the name is saved. The first regular menu launch also shows a RECOMMENDED Shooting Range card if the tutorial is still incomplete; the player can start it or continue with LET'S PLAY. The offer is remembered in PlayerPrefs.
- Buttons and toggles in the main menu, pause menu and results use the same soft hover and press cues. The press has a lower pitch and gentler attack. These cues and the range completion chime follow Effects Volume.
- The Shooting Range plays the menu loop at 28% of its menu level and gives a chime once when the tutorial is completed. Music follows Music Volume and fades under loading.

### Player-typed text

Names and match titles are cleaned (`Core/TextRules.CleanName`: no `<` or `>`, control characters or runs of spaces; at most 20 characters for a name, 32 for a title) by the menu as they're typed and saved, and by the host for every name it's sent (`Manager.RPC_Register`), so nobody can put rich text tags into other players' screens. Room titles from other machines are escaped in the room list, names in the kill feed, scoreboard and award cards, and name tags render as plain text.

## Combat HUD

Laid out by `UITheme.StyleHud` on the map's `HUD` prefab when the map loads (the prefab objects stay where `Player`, `Weapon` and `Manager` look them up by path; only their look and place change), then driven by `HudFeedback`, `FeedbackUI` and `Manager`. Four clusters round a clear centre, canvas units at 1080 high:

| Where | What | Driven by |
| --- | --- | --- |
| Bottom left | Health panel (360 × 112, `UITheme.StyleCombatPanel`): HEALTH, "72 / 100 HP" from `Player.maxHealth`, a slim bar marked in quarters with a red trail for damage just taken, and the spawn shield's countdown in its top right corner | `Player.RefreshHealthBar` → `HudFeedback.SetHealth`; shield: `HudFeedback.SetProtection` |
| Bottom right | Weapon panel: the form's name (always), ENERGY %, shots left (`HUD/Ammo/Text`) with a separate status line left of it (SWAPPING CELL / TRANSFORMING › next form / NO ENERGY), a segmented energy meter under both; the form strip above (`HUD/Arsenal`) and the plasma grenade panel above that | `Weapon.RefreshAmmo` → `HudFeedback.SyncWeapon` / `SetGunState`; grenade: `Weapon.RefreshGrenadeIndicator` |
| Top centre | Match score strip: one panel with the clock in the middle and a side either side, the goal line under it; stays up while dead, hidden during a kill cam and the results | `Manager.RefreshTimerUI`, `Manager.ScoreStrip` |
| Top right | Kill feed | `FeedbackUI` |
| Centre | Dot, spread ticks, hit marker, kill ring, Capshot stamp | `Weapon` (dot alpha, hit marker), `HudFeedback` |

### Announcements (`UITheme.Announce`)

Gameplay announcements share one style: the Barlow type family, dark navy surfaces (`AnnounceSurface`, #101B29 at 86%) with a short accent bar, white primary text, muted secondary text, blue for the interface and your progress, gold for Capshots and achievements, and red for death. Floating text uses a radial shadow or a cinematic band that fades towards both screen edges, not a box. The sparkle uses the supplied artwork, with `CapshotBurst.StarOutline` as a fallback; the shield, radial shadow and band are rasterised once and cached. Small Capshot and reward indicators in the feed, scoreboard, lobby and results use the same sparkle. Each kind has its own region:

| Region | Announcement | Built by |
| --- | --- | --- |
| Upper band (66% height) | Map intro, MATCH COMPLETE | `Manager.BuildMapIntro`, `Manager.BuildMatchComplete` |
| Below the score strip (`CalloutTop`, plus the top safe inset, plus `FeedbackUI.TopClearance`: Domination's A/B/C chips) | Streak/multi-kill callouts and Gun Game forms; the start countdown (GET READY / DEPLOYING) | `FeedbackUI.Callout`, `FeedbackUI.Countdown` |
| Under the callouts (`CalloutBottom`) | Message popup on a plate sized to its text (gold accent for LEVEL UP) | `Manager.ShowMessage` |
| Above the crosshair | Capshot stamp: one large sparkle with two small ones, CAPSHOT! | `HudFeedback` |
| Below the crosshair (`AnnounceBelowCrosshair`) | Capshot victim and XP, or the elimination card | `HudFeedback.CapshotNamed`, `FeedbackUI.KillAnnounced` |
| Second row below the crosshair (`AnnounceSecondRow`, 168 down, clear of the elimination card) | Domination's capture status; the objective card (CAP COLLECTED / CAP DENIED / POINT CAPTURED / POINT LOST) in the same row, or stacked under the capture status while it shows (`Manager.CaptureStatusHeight`) | `Manager.DominationHud`, `FeedbackUI.Objective` |
| Centre | Death card (while dead) | `FeedbackUI.ShowDeath` |

- **Priorities:** a Capshot takes priority over the elimination card. Ordinary kills while its stamp shows join the stamp, and a card already up is hidden. The kill cam's overlay replaces the death card (`KillReplayView.Showing`). The death card clears the elimination and objective cards. `FeedbackUI.ClearCombat` clears the combat notifications, kill feed, markers and damage effects when the match ends, and suppresses late combat feedback for the rest of the match. The HUD re-enabling on a new life clears the stamp and markers.
- **Map intro:** the mode as a blue heading, the map's name at up to 80 units, the goal and then the rules (time limit with a kill limit, the teams). It holds 3.5 s and fades, or fades quickly once the local player hits or is hit (`FeedbackUI.CombatEvents`). It is not shown after a host change. The root stays `Canvas/Map Intro` (`HudPaths.MapIntro`).
- **MATCH COMPLETE:** a band with why the match ended (TIME LIMIT / KILL LIMIT / CAP LIMIT REACHED), held before the final replay.
- **Start countdown:** driven by `Manager.RefreshTimerUI` during Starting and Deploying, and not in the lobby, which has its own. Its accent sits on the card's bottom edge and the number pops on each second.

- **Colour means one thing each** (tokens in `UITheme.Hud`): text #EBF3FF and its muted shade for information, accent #73C7FF for you and the interface, `Capshot` gold (#FFCC4D) only for cap shots, `Danger` red (#FF4D42) only for being hurt or out of energy, `Warning` amber (#FFC74D) for running low, `Shield` light blue for spawn protection. Health is white, amber from half and red from a quarter (`HudRules.StateFor`), as steps rather than a blend.
- **Panels and type:** flat #101B29 panels at 78% opacity with 12-unit corners (`StyleCombatPanel`, which registers them for the opacity setting); values 56, clock 34, score 36, labels 18, captions 14; 32-unit margin, 12-unit bars, 52-unit form slots. `HudFeedback` owns the bar's width and colour; `Player` only hands over health and maximum health. A new life (`HudFeedback.NewLife`, and the HUD re-enabling) clears the damage trail and flash; a hit pulses the number by about 8%.
- **Energy meter:** one segment per shot in a full cell; a form with more than 12 (the machine gun) gets a smooth bar (`HudRules.EnergySegments`). The segment being refilled is drawn faint until that shot is ready. Swapping the cell sweeps an accent bar across the meter.
- **Form strip:** one slot per form with its number key; the active one is raised and underlined, a change of form fills the underline in under the new one. In Gun Game the forms the ladder hasn't given you are dimmed without keys. Hidden with touch controls (the SWAP button covers it), as is the grenade.
- **Plasma grenade:** a small panel; ready is a dot in your colour in a full ring, recharging fills the ring in tenths with PLASMA and the seconds left, cooking runs the ring down in red with the fuse in tenths.
- **Score strip:** built inside the clock's `Timer` object, whose backdrop is the strip's single panel; the Manager shows or hides it as one group. Team modes show your team on the left, the other on the right, and "YOU'RE BLUE · FIRST TO 50 KILLS". Free for all and Cap Grab show YOU against the LEADER, or the 2ND while you lead outright (`HudRules.OpponentLabel`). Gun Game shows the form each is on ("2/4") and the kills to the next form. Under each score is a progress bar toward the target only when there is one (a kill or cap limit, the Gun Game ladder); a timed match reads MOST KILLS WINS with a short line in the side's colour instead. The sides show from the countdown on (the panel narrows to the clock before that); the goal line throughout.
- **Death card** (`FeedbackUI.ShowDeath`): a dark card with a red accent: a small red ELIMINATED BY, the killer's name large (best fit for long names), a divider, the weapon's icon and name, the gold sparkle and CAPSHOT for a cap shot, and the respawn countdown with a red progress bar along the bottom edge. The countdown starts when the kill feed message arrives and runs `Manager.respawnTime`, so it's an estimate of the host's respawn; at zero it reads RESPAWNING until the body appears. A fall reads YOU FELL, your own grenade SELF-ELIMINATED, and a death without a killer just ELIMINATED. The kill cam's killer card (`KillReplayView.BuildOverlay`) shares the weapon, Capshot and respawn styling and reads the replay's host-provided respawn timer.
- **Ultrawide:** the HUD and kill feed keep to a centred area no wider than twice the height (`HudRules.SafeInset`), so on 21:9 and wider the corners don't drift away from the crosshair. The damage flash and low-health pulse still follow the physical screen edges.
- **Phones:** the Android / iOS build and phone browsers draw every screen-scaled canvas (menus, HUD, dialogs, loading screen) up to 20% larger (`UITheme.PhoneScale`: as much as the screen is wider than 16:9, so canvases stay at least 1920 wide). The touch controls (`TouchControls`) show on phones and tablets in a browser and in the Android / iOS build; using a mouse, trackpad or controller hides them and touching the screen brings them back. The HUD and kill feed also keep inside `Screen.safeArea` (`HudRules.EdgeInsets`, rechecked only when the canvas or safe area changes). While the touch controls are in use (`TouchControls.UsingTouch`) the health and weapon clusters shrink to 85% of the HUD size setting and the weapon cluster moves to the bottom centre, clear of the fire, jump and crouch buttons; the touch pause and scoreboard buttons sit just outside the score strip's widest span (`HudRules.TopButtonOffset`).
- **Minimap** (`Manager.Minimap`, `GameSettings.ShowMinimap`, off by default): a 168-unit square combat panel top left, centred on you and turned with your view, showing 40 m each way (`HudRules.RadarPoint`). It shows you (an arrow), all living teammates in team modes (cyan dots), enemies for three seconds after their latest shot (orange dots), and dropped caps in Cap Grab (rings: white for yours or your team's, otherwise the owner's colour), and Domination's points (A/B/C badges in the owner's colour, dark while neutral, under the dots); anything out of range is pinned, faded, to the edge. Enemy reveals use `Weapon.MinimapReveal`, a replicated timer refreshed only by host-confirmed shots, including bots; they do not depend on the unreliable cosmetic shot RPC. Death/respawn and host migration start with a fresh body and no reveal. There is no map art or camera (there are no overhead map textures yet), just a faint cross. Hidden in the lobby warmup, the shooting range and whenever the HUD is.
- The player's own name and the kills / deaths lines are still in the prefab and still written to, but not drawn (`Text.enabled = false`); the scoreboard and score strip carry that information. The XP popup is copied from the Kills text and turns its copy back on; a separate plate sibling (`XP Plate`) is drawn behind it.
- **Message popup** (under the callouts, `Manager.ShowMessage`): match information, level-ups and objective XP take turns by importance (`Core/PopupQueue`). Urgent (CONNECTION LOST, a host change) show at once and clear the rest; info (team, STUCK!, match state) wait their turn but cut an XP message short; XP replaces XP and waits behind info. Repeats are dropped, at most 3 wait, and a message holds 1 s instead of 1.5 s while others wait. A level-up reads LEVEL UP in gold over the new level large and NEW LEVEL, then any unlocked caps. Kill and cap XP aren't shown here; they are on the elimination, Capshot and objective feedback.
- **Scoreboard** (`Manager.Scoreboard`): level, name (YOU, ping), cap shots (gold when above 0; the host counts them in `PlayerStats.Capshots`), score (KILLS, or CAPS in Cap Grab) and deaths. Ties are ordered by cap shots, then fewer deaths, then join order, the same on every machine. Rows are made once and reused.
- **FPS counter** (`FpsCounter`): bottom centre, clear of the kill feed.

## Combat feedback

Local presentation driven only by the host's RPCs, so it shows what the host decided (never a predicted hit that didn't count) and each event once.

| Event | Source (host) | Shown by | When |
| --- | --- | --- | --- |
| Hit / kill confirmation | `Weapon.RPC_HitConfirm` → shooter (once per target a shot or blast hurt; host forward ticks only, per-target damage merged per shot) | `FeedbackUI.ConfirmHit` → `HudFeedback.HitMarker`, `Confirmed`; hit / kill sound | Tick of the hit |
| Spawn shield hit | `Weapon.RPC_ShieldHit` → shooter | `FeedbackUI.ShieldHit` | Tick of the hit |
| Damage taken | `Player.RPC_Damaged` → victim (from the attacker, or a grenade's blast via `TakeDamage`'s `damageSource`) | `FeedbackUI.Damaged`: edge flash, directional chevron | Tick of the hit |
| Kill | `Manager.RPC_KillFeed` → everyone (from `FinishDeath`, the tick after the kill) | Kill feed row; for the killer the elimination card (or the Capshot stamp's details), callouts, XP; for the victim the death card | Tick after the kill |

- **One per frame:** confirmations that land in the same frame (a shotgun blast or grenade catching several players) are merged in `FeedbackUI.LateUpdate`: one marker for the strongest (`HudRules.TierFor`) and one sound, and one view punch (`Weapon.RPC_HitConfirm`).
- **Hit marker tiers** (`HudFeedback`, four diagonal ticks that snap in round the crosshair): hit (white, sized and held by the hit's share of the target's health), head hit (amber diamond), kill (white, heavier, drifting out, with a ring), cap shot kill (gold, heaviest; then the Capshot stamp: a gold sparkle flashes on the crosshair with the gold ring; one large curved sparkle with two independently twinkling smaller ones and a bold gold CAPSHOT! pop in above the crosshair by 0.22 s over a soft radial shadow; ELIMINATED and the victim, and the gold XP, fade in under the crosshair once the kill feed names them (`HudFeedback.CapshotNamed`; a late or repeated announcement adds to the details without restarting the stamp); holds to 1.2 s and fades by 1.5 s; reduced motion or disabling HUD animations drops the flash, scaling and rotation), spawn shield (small, light blue). The dot, spread ticks and markers have a dark outline for bright scenery. A stronger hit marker keeps its hold if a weaker confirmation follows. The scene's own `Hitmark` image is kept hidden.
- **Kill sound once:** it plays with the kill's hit confirmation. The kill feed plays it only when that can't have arrived because the shooter's body is gone (a trade, or a grenade thrown before dying) and none has just played (`HudRules.KillSoundFallback`).
- **Elimination card:** under the crosshair, from the kill feed: ELIMINATED, the victim's name and the XP in blue. Kills within 1.15 s list up to three names and add their XP. A Capshot's victim and XP go in the Capshot stamp instead. The card is gold only if the stamp couldn't show.
- **Callouts** (`FeedbackUI.Callout`): a dark card with gold sparkles (one per kill for a multi-kill), the name (DOUBLE KILL, a streak name, SHUTDOWN) and a detail line (2 ELIMINATIONS, 5 KILL STREAK). Gun Game form changes use the blue accent without sparkles, except for the last form.
- **Objective feedback** (`FeedbackUI.Objective`): CAP COLLECTED / +1 / TEAM SCORE · XP, or CAP DENIED with the XP, under the elimination card.
- **Spawn protection:** a rounded shield card above the health panel with SPAWN PROTECTION and the seconds left (`HudFeedback.SetProtection`); it follows the HUD size and panel opacity settings.
- **Damage:** a brief red flash and a softer low-health pulse tint the outer 10% of each edge. Outlined coral chevrons point towards each source as you turn. Hits within 35 degrees of an active chevron refresh it (`HudRules.SameDirection`); up to four at once. A grenade points at the blast, including your own; one stuck to you has no direction.
- **Enemy rim light:** a narrow warm band on living opponents’ body and head shells helps them stand out against sky and shadow. Walls occlude it, and protected drones keep their ghost appearance.
- **Kill feed:** at most 5 pooled rows, right to left: victim, a gold four-point sparkle for a cap shot, the weapon's white icon (the gun form's `Gun.image` from the Player prefab's loadout, horizontally flipped to face the victim; a ring for the plasma grenade), killer. A weapon without an icon is an escaped upper-case tag, so a death nobody else caused reads "[FELL]  NAME". Names are escaped and cut to 14 characters or shorter if needed to fit the available safe width; your own name is accented in free for all (team colours in team modes), and rows involving you get a raised plate and accent stripe. New rows slide in.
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

The killcam shows the killer’s name above a timeline framed by slim top and bottom bands. The timeline shows clip time, including the slowdown in final replays. The gold tick marks the lethal hit. Personal replays show the respawn countdown and can be dismissed with Jump or the Skip button when pointer input is available. Test Site 07 records the surface family and dominant impact normal for the representative pellet already carried per shot. Local and replay effects share the same particle shapes and colours. Live capshot bursts retain up to eight idle sets of confetti and stars for reuse.
