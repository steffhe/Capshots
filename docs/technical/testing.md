# Testing and validation

## Automated tests

- Location: `Assets/Tests/EditMode/` (assembly `Capshots.Tests.EditMode`, NUnit). Editor-only; references `Capshots.Core` and the Fusion DLLs.
- Run in Unity: **Window → General → Test Runner → EditMode → Run All**.
- CI runs them on every PR, push to `main` and release tag (`game-ci/unity-test-runner`, `testMode: editmode`); a release is only published if they pass.
- Run **PlayMode → Run All** for the UI and offline Fusion fixtures. Ready project PRs run PlayMode for simulation, Core rules, lobby, bot, map, scene, prefab, PlayMode test, Photon, package or project-setting changes. Manual runs can opt in. Pushes use `ENABLE_PLAYMODE_TESTS`. The exact path filter lives in `.github/workflows/build.yml`.
- CI requires nonempty Unity reports and checks that the bot match, host migration and Outbreak wave smoke tests passed in PlayMode. A missing or skipped required case fails the job. Keep the method list in sync when renaming a smoke test.
- `NetworkSmokeTests` starts real Fusion sessions in single-player mode (no Photon connection) on Test Site 07. It checks that a bot match starts with everyone in it, and that a host-migration rebuild keeps the clock, bots and scores. It also runs an Outbreak wave, checks Reinforced Shell's health, and checks that a rebuild keeps the wave, enemies, scrap and upgrades. The rebuild is the new host's side of a migration: `SaveForHostMigration`, a `HostMigration` shutdown, then a new session that resumes from the carry. It doesn't cover client reconnection or Photon's host-migration token; those still need play-testing. Gameplay types are reached by reflection because test assemblies can't reference `Assembly-CSharp`. Tests skip the menu, which loads the profile, and `Data.SaveProfile` saves nothing until then, so they can't overwrite your own `profile.json`.

The PlayMode input checks use a virtual gamepad and exercise the touch stick and aim state directly. They cover controller takeover, look input, missing touch IDs and held-state cleanup. Physical controller mapping, browser event delivery and touch placement still require a device. The arena checks report the overlapping colliders on a blocked spawn. Mode completion runs on Test Site 07, while route tests exercise all five competitive arenas separately.

EditMode tests cover `Assets/Scripts/Core/` and configuration. PlayMode tests can exercise Unity UI and scene behaviour.

| Area | Test files |
| --- | --- |
| Guns | `GunTests`, `GunBalanceTests`, `GunFormsTests`, `GunEnergyTests`, `GunTransformTests`, `GunDesignTests`, `GunSatelliteLayoutTests`, `ShotRulesTests` |
| Network config | `NetworkConfigTests` (40 Hz tick, fire rates fit ticks, ≥ 400 ms hitbox buffer), `HitboxLayoutTests`, `InputRulesTests` |
| Match | `DominationRulesTests`, `QuickPlayRulesTests`, `ChallengesTests`, `GunGameRulesTests`, `KillStreaksTests`, `LobbyRulesTests`, `MatchAwardsTests`, `ModeOrderTests`, `RoomCodesTests`, `CapFlightTests`, `PlasmaGrenadeRulesTests` |
| Outbreak | `WaveRulesTests` (budgets, Endless, final wave), `CoopRulesTests` (scrap table, Capshot Chains, upgrade packing, seeded offers, effects, records, Patient Zero waves, health, attacks and armour, Overloader/Corruptor unlocks, shields, co-op awards), `QuestRulesTests` (Containment 09's main quest steps, cores, Vault/extraction checks, the quest boss's phases, damage and encounter) |
| Bots / input | `BotLogicTests`, `AimAssistTests` |
| Profile / cosmetics | `ProfileDataTests`, `HatsTests`, `FacesTests`, `FaceDesignsTests`, `SurfacePrintTests` |
| Maps | `OfficeMapTests`, `PrototypeMapTests`, `ContainmentMapTests`, `BoundaryLayoutTests` |
| UI rules | `HudRulesTests` (safe width, energy segments, health states, score strip, hit marker tiers, damage arc merging, kill sound fallback), `PopupQueueTests`, `HudAttentionTests` (focus, priorities, waiting, callout replacement), `TextRulesTests` (name cleaning and escaping) |

## Other checks

- Map generators validate their output: `python3 Tools/OfficeMap/generate.py --preview`, `python3 Tools/PrototypeMap/generate.py --preview` (fail on blocked/off-floor spawns and spawns within 6 m of an objective).
- Test Site 07: **Capshots → Test Site 07 → Validate** (reach, sightlines, routes).

## What needs manual play-testing

Anything networked (prediction feel, hit registration under latency, host migration, bots in a full room), visuals, audio and UI layout. Test with at least two instances (see [unity-setup](unity-setup.md#testing-multiplayer-locally)); for browser-specific changes use the PR WebGL build.

### Network checklist

Run before a release that touches `Manager`, `Player`, `Weapon`, `NetworkSession` or bots, with a host and at least one client (one in the browser where possible), and `NetworkConditions` in `NetworkProjectConfig.fusion` turned on for some latency and loss:

1. **Host leaves mid-match** in Cap Grab and in Domination (with bots): the client becomes host, the clock, scores, teams, bots, glass and Domination's points carry on.
2. **Host leaves in warmup, countdown and results:** warmup starts over; results end the match for everyone.
3. **Client drops** (kill the process or turn the network off until CONNECTION LOST): REJOIN MATCH appears in the menu; rejoining restores kills, deaths and team. Rejoin before the host has timed the old connection out too.
4. **Rejoin after the match has ended:** THAT MATCH HAS ENDED, and the card is gone.
5. **Quick play** with one Windows-hosted and one browser-hosted room open: it joins the Windows one.
6. **Domination:** capture, contest (both teams on a point: no progress), neutralise and flip; the score limit and the time limit both end it; bots spread across the points.
7. **Browser tab in the background** for a minute mid-match: it times out or carries on, and REJOIN works when it times out.

Multiplayer Play Mode (`com.unity.multiplayer.playmode`) isn't in the project yet; adding it would let one editor run the host and clients for this list.

### Movement and feedback regression pass

- On host and client, land on a powered Outbreak pad with and without a spent dash. Expect one charge on ascent, no automatic dash from held jump and one burst on a new directional press. Check neutral input, coyote jumps, buffered landings and revives.
- In Team Cap Grab, check distance alone before 150 ms, then CATCH or DENY. Compare collections at 53 and 54 flight ticks against the host result in highlights. Check ordinary ground grabs and unrelated objective pickups too.
- Compare lateral and reverse dashes in live play, killcam, cinematic cuts and objective highlights. Listen for a single burst and check that respawns and replay starts do not retrigger old events.
- On WebGL, repeat Test Site 07 with seven bots and identical quality settings. Compare cold and repeat frame times, busy fights and replay playback. Compare open and covered enemies around 18 m and beyond 45 m.
- Fire once and idle for three seconds. Expect two combat seconds. Repeat with overlapping misses, a switch and a death. Verify paired clean wins and losses across human and bot rows and a fresh report segment after host migration.

## Without a Unity editor (e.g. cloud sessions)

Code cannot be compiled or tested locally. Validate by careful reading, keep changes small, run the Python generators if relevant, and rely on CI's EditMode run on the PR. Report clearly what was not verified.

Partial checks that do work without Unity (unverified as a general approach, used for the UI rules): `mcs --parse -langversion:experimental <file>` (Mono, `apt-get install mono-mcs`) catches syntax errors, but not C# 8 syntax (switch expressions, local functions), which it reports as errors in files that compile fine in Unity. Core rules that use only plain .NET (`TextRules`, `PopupQueue`) can be compiled and run together with their test files against a minimal stand-in for NUnit's `Test` / `TestCase` / `Assert`.
