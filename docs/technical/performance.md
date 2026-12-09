# Performance

Targets that shape the code: a 40 Hz network tick with client resimulation, up to 16 bodies (people + bots), and a WebGL build on phones and low-end browsers.

## Existing measures (verified)

- **Resimulation cost:** `ClientsOnlyRollbackUpdatedObjects`; shot raycasts/damage/effects skipped when `!Runner.IsForward`; clients add input delay rather than exceeding `ClientMaxResimsPerFrame` 8 (`NetworkProjectConfig.fusion`).
- **One message per shot:** `Weapon.RPC_Shot` (unreliable) sends a seed; clients re-trace pellets locally instead of receiving 8 pellet results.
- **Pooling:** `ShotEffects` reuses beams, scorch marks and sparks.
- **Shared meshes/materials:** `GunParts` builds unit meshes once for every gun; `MaterialPropertyBlock` for per-player tints and ghosting.
- **No per-shot allocations:** static reusable lists in `Weapon` (`pelletHits`, `botHits`).
- **Runtime NavMesh** is built in the background over several frames (`BotNavigation`), host only.
- **Browser:** `BrowserGraphics` adaptive world render scale (down to 0.6), bounded hard shadows (20/30/40 m and 512/1024/2048 shadow maps by preset), FXAA. `FpsCounter` shows frame time and world resolution when enabled.
- **Office map:** optional baked floor (**Capshots → Bake Office Map**) enables baked lighting and occlusion culling.
- **One scene camera at a time:** while a kill replay or the awards stage covers the screen, the map camera and the death camera are disabled (camera only; the audio listener keeps running) so the world isn't rendered twice.
- **Invisible overlays aren't drawn:** the full-screen damage flash and low-health edge cull themselves at alpha 0 (`cullTransparentMesh`).
- **Sparks without physics:** hit, kill and neck sparks (`KillSpark.NewSparkCube`) are plain mesh objects sharing one cube mesh and material, never primitives with a collider; silent hit sparks get no `AudioSource` and are pooled (`KillSpark.SpawnSmall`): a finished one turns its light off, hides its cubes and is reused by the next hit.
- **Static batching on WebGL** (Player Settings, build time): scenery marked Batching Static is combined per scene, so Test Site 07's ~1,000 renderers (2,300 material slots) no longer draw one by one. Makes the build somewhat larger (unmeasured).
- **Small props cast no shadows** on Test Site 07 (`MapShadows`: under 1.2 m on every side), trimming the shadow pass.
- **Office, Prototype and Containment 09 surfaces use URP Simple Lit** (`OfficeMap.CreateMaterial`), not Lit. Glow surfaces copy `Resources/MapGlow.mat` (Simple Lit with `_EMISSION`, saved so the variant isn't stripped from builds), falling back to the Lit glow template if it's missing. Glass keeps its template. Office's baked floor keeps the materials it was baked with until it's baked again.
- **Office glass** (`Materials/Office Glass.mat`, Office's own glass template; the bake copies it into `Prefabs/Office Floor/Materials`) doesn't receive shadows and has specular highlights and environment reflections off, so its transparent pixels skip shadow sampling and the reflection probe. The other maps' glass (`Materials/Transparent.mat`) keeps both. Shattered panes throw 6–16 shards each, at most 250 at once (`OfficeGlass.MaxShards`), drawn in one instanced call; the crack and shatter sounds are made when the map loads, not on the first break.
- URP Forward rendering (`Assets/Settings/ForwardRenderer.asset`, `m_RenderingMode: 0`): with one sun and a few short-lived effect lights, Forward+'s per-pixel light clusters cost more on WebGL than they save.

- **Synthesized audio is made off the hot path:** `GameSfx.Prewarm` makes the match's effect clips one a frame when the map loads; `TensionMusic` is built and mixed in slices during the warmup (`MatchMusic.PrepareTension`), so the final minute never stalls on it; the menu and victory loops were already built a step a frame.
- **Containment 09 moods without lights:** area moods are ambient and fog changes (`ContainmentAtmosphere`, written only while a blend is still moving, not every frame), not real-time lights; its map meshes are merged by quadrant (`g 72`, about 230 renderers; the earlier 48 m cells made a 4 × 4 grid of about 460 once the map grew to ±70 m); moving machinery is about 25 merged meshes with no shadows or colliders, and the ambience loops are made once when the map is built.
- **Launch-pad check only where there are pads:** `Player.FindLaunchPad` (an overlap query per body per tick, resimulation included) is skipped while the map has no `OutbreakLaunchPad` (`OutbreakLaunchPad.Count`), i.e. on every non-Outbreak map.
- **Bot walkability checks share one snap:** a bot's "can I walk straight there" checks in a tick (path corners, sidesteps, backing off, slides) snap its feet onto the navigation mesh once (`BotBrain.CanWalkStraight`, `BotNavigation.ClearFromSnapped`) instead of once per check.
- **Drone ground lights budgeted:** every drone's ground glow has a point light, but only the 4 drones nearest the camera have it on (`HoverVisuals.MaxLitDrones`, chosen once a frame). One light per drone gave every mesh near one, including large merged map meshes, extra per-pixel lights (URP per-object limit 4), so the cost rose with each bot on every machine.
- **Warp lights capped:** at most two `WarpFlash` point lights at once (everyone warps in together at the match start).
- **Muzzle-flash lights budgeted:** your own flash always lights the scene; everyone else's (bots included) share 3 point lights, given once a frame to the flashes nearest the camera (`GunFlash.MaxLitFlashes`). The others show only their glowing core. Kill replay flashes aren't budgeted.
- **Gun forms kept, not rebuilt:** each body makes a form's model (prefab, `GunModel` parts, layers) the first time it's shown and then hides it on a change of form instead of destroying it (`Weapon.FormModelFor` / `HideGun`). A model put away mid-transformation is finished at once (`GunMorph.Complete`); one shown again is reset to how a new one starts (pose, anchor, `GunModel.Rest`).
- **Cached lookups on the shot path:** the body's `HitboxRoot` is looked up once (`Weapon.Awake`) for bot shots and grabs; the head check stops at the hit's own root; muzzle-flash shader properties use IDs.

## Input latency (verified by reading the code; not measured)

- **Mouse look** is read once a frame, before the input is sent and before the view is drawn (`Look.SampleLook`), so a turn shows the same frame and the tick's shots use it.
- **Browser mouse:** the pointer lock asks for raw input (`unadjustedMovement`, in the WebGL template), which skips the system's pointer path and acceleration where the browser offers it (Chrome and Edge).
- **Browser controller:** `BrowserGamepad` queues the browser's gamepad state in `InputSystem.onBeforeUpdate`, so it's processed in the same frame's input update (queued from `Update` it waited a frame).
- **Desktop (Windows):** at most one frame queued for the GPU (`QualitySettings.maxQueuedFrames = 1`), and a VSYNC setting (on by default; off caps at 240 FPS) in `GameSettings.ApplyVSync`.
- **Inherent:** input reaches the simulation at the 40 Hz tick (up to 25 ms); the owner predicts movement and shot effects, but hit markers wait for the host's confirmation (a round trip). Clients add input delay rather than resimulating more than `ClientMaxResimsPerFrame` (8 ticks, about 200 ms of round trip).

## UI (verified by reading the code; not profiled)

- **Canvas rebuilds:** everything in a map scene's `Canvas` (HUD, scoreboard, menus) is one batch, so any change re-batches it all. The parts that change often have nested canvases of their own (`UITheme.IsolateCanvas`): the crosshair, the weapon readout (`HUD/Ammo`), health, the form strip, the clock and score strip, the cap arrows' layer and the whole of `FeedbackUI` (flashes, damage arcs, hit text, kill feed). Nested canvases are drawn in the same order; they aren't raycast by the root canvas's `GraphicRaycaster`, so only parts nobody clicks are isolated.
- **Write only on change:** per-frame HUD code compares before it moves, resizes, recolours or re-texts anything (`HudFeedback` helpers `SetScaleX` / `SetColor`, `Player.RefreshHealthBar`, the weapon label, the grenade label, spawn protection). Text is rebuilt only when the value shown changes.
- **No per-event objects in a match:** hit markers, kill ring, cap shot stamp, damage arcs, cap arrows, kill feed rows (`FeedbackUI.feedPool`), scoreboard rows (`Manager.boardRows`) and lobby rows are made once and reused; the room list's rows in the menu too (`Launcher.roomRows`).
- **Idle menus cost nothing per frame:** button rails (`MenuButtonFx`) have no update of their own; one `MenuButtonFxDriver` animates only the buttons that are changing. `MenuReveal` runs a short coroutine when shown.
- **Menu sound hooks:** `MenuAudio` hooks new buttons from Unity's list of active selectables (`Selectable.AllSelectablesNoAlloc`) rather than searching the scene every 0.3 s.
- **Loading screen:** its status line is re-texted only when the animated dots change.
- **Settings reads:** values read every frame (field of view, sensitivities, invert Y, camera effects, colour blind colours) are cached by `GameSettings` instead of calling `PlayerPrefs` each time; setting one writes both.
- **Networked data to UI:** match state reaches the UI through `Manager.Render`'s `ChangeDetector` (Stats, State, MatchTime), not polling; the local player's own values (`Health`, `Energy`, timers) are read once a frame by `Player` / `Weapon` and handed to `HudFeedback`. A `Stats` change (pings included, at most about once a second per player) rebuilds the small `playerInfo` list (at most 16 entries); judged too small to be worth reusing, not measured.
- **Text:** legacy uGUI `Text` with `Shadow` / `Outline` components (each multiplies the vertex count); best fit is off everywhere (`UITheme.StyleText`). TextMeshPro is only used for the name tags, which are re-texted only when the name changes. Moving the UI to TextMeshPro is not planned.

## Guidelines for hot paths

Hot paths: `FixedUpdateNetwork` (runs several times per frame during resimulation), `Render`/`Update`/`LateUpdate` on per-player components, `BotBrain.InputForTick`.

- Avoid allocations (LINQ, closures, `new List`, string building) in those paths; reuse static buffers.
- Cache components in `Spawned`/`Awake`; avoid `GetComponent`, `Find*` and `Resources.Load` per frame.
- Don't add new per-shot or per-tick network objects; prefer networked counters/seeds + local effects.
- Check WebGL impact for anything rendering-heavy (lights, post-processing, transparent overdraw).

## Browser combat frame capture

In a **Development Build**, open Test Site 07 with seven bots and press **F8** in the focused game to start a 30-second sample. Use the same browser viewport, graphics settings and resolution for each run. The browser console reports sample count, mean and worst frame time for ordinary frames, gunfire, capshots, multiple capshots in one frame and entry into replay. Each frame belongs to the highest applicable category in that order. Peak managed allocation per category is reported when Unity exposes its GC recorder. Compare a cold run with a repeat in the same room to distinguish first-use costs from pooled effects.

## Browser performance controls

Settings → Video offers Competitive (Low, 75%), Balanced (Medium, 90%) and Ultra (High, 100%) presets. World Resolution selects a fixed scale or an adaptive ceiling; Adaptive FPS Goal (30/60/120) changes the resolution controller's budget, not the browser's refresh rate or FPS cap. Existing users retain their saved quality and the previous 100% adaptive ceiling until they select a preset. The controller clears its history on scene/focus/settings changes and does not sample map warmup. The HUD uses the canvas resolution, and essential effects are not disabled by these settings.

Particle Quality independently selects Reduced (50%), Standard (75%) or Full (100%) for secondary impact sparks, kill/neck sparks, warp rings, capshot confetti and glass debris. Capshot stars, beams/tracers, pickup and objective indicators, sounds, damage and network simulation are untouched. New effects use the selected density; active glass debris above its new budget retires immediately. Postprocessing can be toggled separately: URP camera/stack postprocessing is suppressed only during rendering, preserving the source settings that new cameras copy. Competitive selects Reduced and postprocessing off, Balanced Standard and on, Ultra Full and on. Existing users keep full particles and postprocessing on until changed.

Frame Rate Limit offers Browser Native (default), 30 or 60 FPS as a best-effort Unity Web target; browsers can pace or throttle differently. The adaptive goal is clamped to the chosen limit so the controller does not lower resolution in pursuit of a deliberately unattainable frame rate. Changing presets preserves the explicit frame limit. Reset Video restores native pacing, full particles and postprocessing on.

The release-build benchmark in Settings → Video starts after a five-second countdown. Return to gameplay during the countdown; use a consistent map, bot count, viewport, browser and gameplay workload. It samples 30 seconds of frames and reports average FPS, 1% low, p99/max frame time, >33ms spikes, scale range and local browser/GPU diagnostics. Changing focus, scene, canvas dimensions or graphics settings cancels the sample. Copy Performance Report copies the last result (or current diagnostics before the first run). Reports remain local, and the existing development combat capture is unchanged. Browser/Unity runtime validation remains to be performed.

### RuntimeSpeed versus RuntimeSpeedLTO

Run the manual **WebGL optimization comparison** workflow on the same trusted commit. It builds both release optimization modes in parallel without publishing a tag, changing Pages, or uploading a release. Download the two separately named artifacts; serve their game directories over separate local HTTP origins/ports with the same browser, viewport, bot count, map and graphics settings. Compare the 30-second reports after one cold match and several warm repetitions; also compare build duration and output bytes in each job summary. Use offline practice to avoid mixing different builds in public multiplayer. Do not switch the production release optimization until measurements justify it. Unity's browser pacing and runtime FPS differences must be verified on actual hardware.
