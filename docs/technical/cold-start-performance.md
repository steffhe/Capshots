# Cold-start performance

The first match should not be the first time a client synthesizes common sound effects, generates the weapon/face/hat geometry or renders common materials.

## What runs where

- The persistent GamePrewarmer begins after Launcher has built the menu. The session entry path awaits the same task before connecting, so a player who clicks immediately sees preparation status in the existing loading screen. A second match reuses the queue. No simulation state is changed.
- PlayerSounds synthesis yields between groups/shot variants and has a synchronous fallback if an early player or preview needs the clips.
- Common gun meshes/materials, selected/bot hats and faces for both poses, the capshot asset, shared SFX and endgame music are prepared.
- A small camera draws representative meshes/materials into a temporary render target. This reduces first-draw work but does not guarantee all pipeline states are warmed. An optional curated Resources/CapshotsWarmup.shadervariants collection is supported.
- Scene-local pools prime inactive spark/beam/mark objects in batches, preserving active entries and the existing capacity/lifetime rules. Outbreak warms the infected visual geometry using the actual prefab and same visual shape transformation.
- No change to Fusion authority, tick rate, gameplay timings, graphics quality or VSync defaults.

## Validate in real players

Use a Development build and the same resolution, quality, VSync, bot count and map. Restart the process before each cold test. Automatic 30-second captures start when gameplay first becomes active on each Manager; F8 still starts a manual capture when idle. The FPS counter also shows a rolling 1% low after 60 samples. Read Player.log (Windows/Android) or browser console. Compare capture 1 to capture 2, and repeat with a different map and Outbreak. Use a Unity profiler connection to inspect Capshots.Warmup.Step, Capshots.PlayerSounds.BuildClipStep, Capshots.GameSfx.PrewarmClip, Capshots.Pool.Spark, GC.Alloc, shader/graphics markers and GPU frame time where available.

Test first shot for every gun, first capshot, grenade, death, respawn, remote custom hat, late join, map voting, host migration, and low-memory Android/WebGL. Verify no visible warmup geometry, audio, incorrect enemy scale, loading deadlock or pool reset. Check startup/menu latency and peak memory as well as FPS. Target first-vs-second 1% low within 10%, with substantially fewer >33ms and >50ms frames. Do not call these results achieved until measured.

## Next profiling-driven work

Capture actual shader variants from representative gameplay on each quality/API. For Vulkan/D3D12, record graphics states on target hardware using Unity GraphicsStateCollection and validate the captured collection before shipping. Offscreen rendering is not a substitute for this. Bake deterministic audio/meshes at build time if startup time is still excessive; no generated binary assets are included in this change. Expand other effect pools or stagger expensive scene-local presentation only after profiling and lifetime checks. Keep simulation authoritative and never delay an already-running multiplayer match for a local warmup.
