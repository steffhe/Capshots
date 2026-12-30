# Cold-start performance

The first match should not be the first time a client synthesizes common sound effects, generates the weapon/face/hat geometry or renders common materials.

## What runs where

- The persistent GamePrewarmer begins after Launcher has built the menu. The first time the menu opens, the loading screen covers it (PREPARING and the current step) until the queue is done or for at most 20 seconds (`Launcher.OpenWhenWarm`); on a slower device the rest runs in the visible menu, one step per frame. While covered, steps share a 30 ms budget per frame, except world effects and graphics, which need a rendered frame each. Welcome, invite and Quick Play prompts wait for it. Going back to the menu later doesn't wait. The session entry path awaits the same task before connecting, so a player who clicks immediately sees preparation status in the existing loading screen. A second match reuses the queue. No simulation state is changed.
- PlayerSounds synthesis yields between groups/shot variants and has a synchronous fallback if an early player or preview needs the clips.
- Common gun meshes/materials, the selected hat and face plus the hats and faces bots can wear (unlocked by level 25, `BotLogic.MaxBotLevel`) for both poses, the capshot asset, shared SFX and endgame music are prepared.
- A small camera draws representative meshes/materials into a temporary render target. This reduces first-draw work but does not guarantee all pipeline states are warmed. An optional curated Resources/CapshotsWarmup.shadervariants collection is supported.
- Scene-local pools prime inactive spark/beam/mark objects, warp flashes, full and small kill sparks, capshot bursts, and plasma blasts in round-robin batches. Live and replay instances are isolated; warmup never plays effects or audio. Outbreak warms infected visual geometry using the actual prefab and same visual shape transformation.
- Unity's build callback bakes deterministic player, UI, match, grenade, ambience and music audio as PCM WAVs, plus weapon shape, star, beacon, all hat designs' shared geometry and the two lunar surface meshes into ignored GeneratedProcedural resources. Hat print geometry and its exact local offset are baked for ordinary standing/crouching and ragdoll head sizes, for both worn and solid hats. Runtime consumers load the baked version if present and otherwise use the original generator.
- No change to Fusion authority, tick rate, gameplay timings, graphics quality or VSync defaults.

## Validate in real players

Use a Development build and the same resolution, quality, VSync, bot count and map. Restart the process before each cold test. Automatic 30-second captures start when gameplay first becomes active on each Manager; F8 still starts a manual capture when idle. The FPS counter also shows a rolling 1% low after 60 samples. Read Player.log (Windows/Android) or browser console. Compare capture 1 to capture 2, and repeat with a different map and Outbreak. Use a Unity profiler connection to inspect Capshots.Warmup.Step, Capshots.PlayerSounds.BuildClipStep, Capshots.GameSfx.PrewarmClip, Capshots.Pool.Spark, GC.Alloc, shader/graphics markers and GPU frame time where available.

Test first shot for every gun, first capshot, grenade, death, respawn, remote custom hat, late join, map voting, host migration, and low-memory Android/WebGL. Verify no visible warmup geometry, audio, incorrect enemy scale, loading deadlock or pool reset. Check startup/menu latency and peak memory as well as FPS. Target first-vs-second 1% low within 10%, with substantially fewer >33ms and >50ms frames. Do not call these results achieved until measured.

## Bake and verify assets

Player builds automatically run the baker. To prepare editor play mode, select Capshots > Performance > Bake procedural assets in edit mode. The generated folder is deliberately ignored by Git. After changing a procedural generator, rebuild or rerun the menu command. The callback logs the number of assets baked; if a headless runner cannot synthesize/import audio it logs a warning, removes incomplete assets and retains runtime generation. Compare sound levels, loop seams and peak memory with the previous build. PCM avoids lossy compression but can increase build size; measure before choosing any compression overrides.

## Capture actual graphics states

1. Make a Development player build for the target platform/API (Windows D3D12 or Android Vulkan). Select a graphics quality level and keep it fixed while tracing.
2. On desktop, press F9 in the menu to start tracing, or launch with -capshots-trace-graphics to include startup. On Android, touch the menu with three fingers simultaneously. Press F9 / repeat the menu chord after completing the capture.
3. Exercise each map, all four guns, cosmetics, spawn/death, explosions, replay and Outbreak. The trace is written into Application.persistentDataPath with a filename containing platform, API and quality. The player log prints its exact path. On Android use adb to retrieve the file (run-as for a debuggable package if necessary).
4. Copy the captured JSON-formatted .graphicsstate file into Assets/Resources/GraphicsStates/, keeping the basename but using .json so Unity imports it as a TextAsset. Commit the capture and its Unity meta file. Do not reuse an editor, different API, different platform or different quality capture.
5. Build and repeat the cold test. The runtime validates the collection metadata and warms PSOs in batches of 32, yielding while each job runs. Unsupported APIs, unavailable parallel PSO creation or absent captures keep the existing representative render/shader-variant fallback. Capture again after changing shaders, render pipeline settings or Unity version.

Actual collection data cannot be generated by source code alone: it requires real gameplay and target graphics APIs. Offscreen rendering is not a substitute for this. See https://docs.unity.com/en-us/engine/6000.6/manual/materials-and-shaders/shaders/shader-troubleshooting/shader-reduce-stalling/shader-prevent-stutter/shader-pso-trace-warming/shader-prewarm .

## Third pass: ragdolls, cosmetics and map loading

- Ordinary remote player ragdolls are pooled by hat and headshot variant, including their detached head, cap, reusable rigidbodies and dressed geometry. Their age, gravity, collision ignores and transforms reset. The pool primes the common hat and keeps a bounded number of idle bodies. Local death-camera targets, snatched hats and infected bodies with unique poses/armour remain independent to preserve ownership and references. Replay bodies use a separate scene-local pool keyed by hat and headshot variant: prepare common bodies before the match, move each into its isolated physics scene before launch, clear collisions/effects and reassemble before returning to the map scene. Idle replay bodies are capped at four on mobile/browser and eight on desktop. Collision proxy setup and isolated scenes still have per-replay costs; verify head/cap detachment and cleanup across consecutive replays and map transitions.
- Rare hats use baked shared geometry including print offsets; unanticipated head sizes keep procedural fallback. The hat assembly, animation and tint still run from the original code.
- MoonSurface bakes both the standard surface and Containment 09's opening, caching the mesh rather than rebuilding crater geometry on every visit. Test Site 07 pre-indexes static collider surfaces and paved areas in the warmup queue. Decorative SetDressing parts no longer allocate colliders that are immediately destroyed.
- Bot navigation keeps closed doors in the source list, excludes cosmetic ragdolls from the source/bounds pass and cancels/releases native nav data when clearing a map. The existing asynchronous builder stays authoritative; no stale baked navigation data is introduced.

## Fourth pass: Office destructible glass

- Chunks build their pane vertices, normals and UVs once; changes update only cached triangle membership for the affected intact/cracked/frost meshes. Cracking does not rebuild frost. Visual changes still flush in the same LateUpdate, so no stale pane is deliberately left visible.
- Fixed-size shard storage (250 desktop high/medium, 150 WebGL, 100 mobile, 60 low quality, at most 16 without instancing) avoids allocations and list shifts. Up to four panes emit debris per frame. Resting shards cache transforms. A single known camera enables conservative frustum culling, with a distance limit on constrained profiles; multi-camera rendering retains all shards.
- Group nearby impacts by sound type within the frame and pre-create the world audio pool. Glass crack/shatter audio, shard mesh and crack texture are baked with independent runtime fallback. The actual glass and instanced shard materials are exercised in a hidden camera.
- On the host, intact and cracked panes carve box obstacles in the permanent navigation surface. Shattering a pane disables its obstacle and collider together. Opening a dynamic door still schedules a navigation build. Runtime glass meshes and materials are released on destruction.
- Profile Capshots.Glass.UpdateMeshes, Capshots.Glass.UpdateShards, navigation updates, GPU overdraw and audio when shooting a single pane, using a shotgun and detonating grenades among many panes. Compare the same camera/quality/map in cold and warm matches; verify late join, multiple impacts, replay and navigation around newly opened gaps.

## Fifth pass: world effects and warmup coverage

- The shared queue now exercises real regular/Golden Cap pickup renderers, Heist bases, the grenade projectile, replay blast, ribbons and beams in a hidden 128×128 render target. The hidden camera and sample lights are restricted to the warmup layer; audio and visual simulation are disabled. All standing faces and the Golden Cap are included; crouched variants remain selected/common. This is representative rendering, not an exhaustive platform graphics-state capture.
- Live plasma projectiles reuse scene-local instances (bounded to three mobile/six other idle projectiles; warmup targets one/three). Reset fuse, position, follow target, tail, tint, pulse, and audio before use; remove orphaned key mappings before return. Replay projectiles remain independent. Tail objects are now children of the grenade so cleanup and replay ownership include them.
- Heist pads use a single shared mesh for twelve illuminated segments instead of twelve line renderers, and reuse a material property block. Cap pickups retain the visual rings, beacons, trails and sparkles; only the nearest two browser/mobile or four desktop pickup lights are enabled. Renderer visibility is updated only when blinking changes.
- Map-local warmup prioritizes spawn effects and yields one batch per frame; when live gameplay is slow, defer further batches for at most three frames. This is best effort and does not delay an in-progress network match. Development captures report shared/map prep times, skipped steps, frames overlapping prep, peak active pickups, and grenade pool hit/miss counts.
- Check first grenade and repeated throw/stick/explode/expire cycles, scene change and host migration, regular/Golden Cap pickup visibility, Heist pad appearance, reduced motion, no warmup audio or geometry on screen, and browser/mobile cold-vs-warm captures. No frame-time reduction is claimed until profiled.

## Sixth pass: pickup reuse

- Live remote Cap Grab pickups and ground Golden Cap/Heist visuals reuse complete scene-local hierarchies keyed by hat and objective geometry, retinted on acquisition. The pool is bounded to six idle instances on mobile/browser and twelve on desktop; common regular, objective and Golden Cap variants are primed during map preparation. Clear expiry, collection, ring, flight, light and trail state before reuse. Local death-camera targets and replay pickups retain independent lifetimes, so a camera cannot accidentally follow a recycled pickup. Objective and cap dictionaries relinquish ownership before reuse. Development captures include pickup pool hits/misses.
- Validate repeated collecting, denying, expiring, respawning and returning objective caps, local death cameras, cap arrows/minimap, color and hat changes, map unload and late joins. Verify no stale trail or beacon and that idle pool capacity remains bounded.

## Remaining profiling-driven work

Measure local/replay/infected ragdoll lifetimes, map-specific construction, individual grenade flight visuals and pool hit rates before further expansion. Actual hardware PSO captures still require target devices. Compare frame times, memory, build size and startup latency before raising pool capacities. Never delay an already-running multiplayer match for a local warmup.
