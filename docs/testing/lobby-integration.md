# Lobby integration acceptance matrix

Run against the same release version on all peers. CI includes offline transport and pure-rule tests; it does **not** establish Photon cloud behavior or visual quality. Record build, platform, graphics setting, host region, client count, result and logs for each run.

| Case | Procedure | Pass condition |
| --- | --- | --- |
| Invite and discovery | Create unlisted room, open QR/projector, scan from Android and iOS, copy region-aware link, enter code manually; switch public/unlisted | Same room code/region, no accidental room creation, unlisted absent in discovery |
| Join while moving | Open invite during deployment, rematch and return; repeat with full/missing room | Bounded retries only for closed/missing; full room fails immediately; no duplicate runners |
| Squad setup | Join 1, 2, 4, 8, 16 humans where supported; change map/mode/bots; choose teams; change cosmetic | All peers agree on rules/roster, readiness resets as designed, actual teams match deployment, no unregistered connection blocks indefinitely |
| Social | Same-name players chat; mute one, send 50 messages, toggle ready repeatedly, page older chat; leave/rejoin with recycled actor | Independent bounded histories, no duplicate entries, mute only selected connection, stale confirmation rejected |
| Moderation | Remove player in hangar and match; attempt rejoin from same install; migrate host | Removal survives normal scene rotation and replicated hash survives migration; unrelated same-name players unaffected |
| PvP loop | Finish 10 matches, including Rematch, Next Map Now, default return and explicit End Lobby | Same session/code until explicit close; rematch ignores vote; selected next map matches vote; XP awarded once; readiness fresh on return |
| Outbreak loop | Start four survivors, finish/lose run, retry and change operation | Correct next map/mode, fresh run state, records retained, no first-wave stalls |
| Host migration | Host leaves in hangar, countdown, loading, active gameplay, victory, POTG, voting and return | One recovery destination, no permanent loading overlay; stable active match follows gameplay recovery; interrupted transition prefers hangar |
| Failure injection | Delay room metadata and scene load, disconnect a peer during transition | Pre-load deployment rollback or safe session shutdown; no divergent reopened rooms |
| Layout | 16:9, 21:9, mobile portrait/landscape, gamepad/mouse/touch; all hats/faces; results four actions | Legible safe-area layout, no clipped controls or hats, correct focus, stage suspended under hidden tabs/dialogs |
| Performance | WebGL low/medium and native; 4/8/16 humans; ten lobby visits and repeated page/cosmetic changes | Record frame times, memory/heap, first deployment spikes; at most four active squad avatars; track remote rebuilds across pages and local model identity; no persistent resource growth; compare actual transport counters |
| Platform sharing | Android native share, Web Share where supported, clipboard fallback | Correct invite copied/shared, no browser or Android exceptions |

Do not mark a case passed until observed on the stated build. Retain failure logs and note which clients saw different states. Re-run affected cases after fixes.

## Host-only lobby regression

Immediately after creating a lobby, before a guest connects, verify the host is counted (1 / capacity), the host's equipped drone is rendered, and Ready and Deploy work. Repeat with a delayed local actor assignment and after returning from a match. The host-local actor is registered independently of the remote committed-player filter; guests still require committed connections. If the host is missing, capture the `Lobby host registration waiting` and `Lobby registered host actor` browser console lines. For landscape, verify the full-bleed squad scene and left-side controls at 16:9 and ultrawide; for portrait, verify tabs, hidden-stage suspension and rotation back to landscape. Test solo camera composition and four occupied pads; ensure names/controls do not overlap.

## Immersive squad scene refinement

Verify the shared lunar sky/habitat in landscape and portrait, one player and four visible players, every tall hat, changing roster pages and teams. Bounds fit should leave the menu and action controls clear; clickable nameplates should show the correct cosmetics and level. Verify a newly registered host begins ready, can toggle it off, and rule/team changes still reset readiness. With two clients, aim at opposite corners and stop; remote guns should ease toward the bounded aim and settle, while menu clicks, controller triggers on the menu, and text input do not fire. Inspect a player, let them leave, and verify mute does not target a new connection. Verify unread chat highlight and invite QR/projector access. No extra gameplay scene, bots, or global sky changes should occur.

## Final hangar polish regression

Preview locked and unlocked hats/faces in the live cosmetic panel without equipping; verify other peers retain the actual equipped cosmetics. Equip an unlocked item, close the modal, and check restoration of normal composition. Change a tall hat while crouched, stand/jump/cheer, inspect a drone with mouse and touch, rotate the screen, and test nameplates with four players. Verify the three-stage countdown and its cancellation without any extra scene-transition delay. Send aim-only updates from multiple peers while observing that structural UI updates are skipped. Check reduced-motion idle render counters, low-quality Earth shading, lazy QR allocation and navigation focus cleanup; re-enter the same room after a match and confirm the chosen page/category is restored. These checks require a live build; offline rules/tests cannot establish visual quality or FPS.

## Shared main-menu scene

The dedicated lobby now uses Menu.unity (build index 0). The old empty Match Lobby scene remains in Build Settings for index stability, but is no longer the party destination. Only an initial online start from an ordinary menu enables Fusion's existing scene takeover; after its load-done callback the option is disabled. The party UI waits for scene completion and menu presentation readiness; the regular Launcher UI and its background bots are hidden when the party takes over. The existing menu camera, lighting, terrain, station and sky remain. Landscape renders directly through that camera; portrait and cosmetic close-ups reuse the bounded texture path. Returning from a match or recovering after host migration still loads a fresh Menu scene, and playing/rematching still loads a fresh gameplay scene. Test host create, guest join by code and QR, browser/quick play/practice, disconnect/leave, host migration in the hangar and during deployment, ten return/rematch cycles, and screen rotation; confirm no old gameplay Manager, duplicate camera, background bots, home buttons or stale lobby root remain. Measure connection-to-lobby latency and desktop frame time against the previous release. No live result is asserted by these tests.

### Shared menu refinement pass

- Verify a host migration with the ready-up bit temporarily cleared; host-local return intent permits entry, guests wait for the authoritative flags. Force a missing scene callback or scenery initialization and confirm a bounded recovery instead of an endless overlay. Discovery and practice must not trigger this timeout.
- Verify camera lease release during suspension, disconnect, migration and scene destruction; the original culling mask, render target, camera pose, aspect, shadow/post settings and menu scenery must be restored if the scene survives. Old stages must never release a replacement stage's camera.
- Compare one/two/four player framing, ultrawide and rotated phone layout, tall hats, jumps and nameplate alignment. Check landing/departure and deployment motion, including reduced motion and cosmetic modal entry/exit. Four pooled avatars remain the limit, so departures immediately replaced by another member may rebind instead of animating.
- Check low-quality WebGL/mobile shadow and post-processing reductions, normal-quality visual parity, and direct-versus-preview render diagnostics. Measure FPS and input latency in an actual build; no live performance result is asserted.


## Continuous hangar and launch follow-up

- Initial PvP/Outbreak host create and join-by-code/list should keep the menu visible while the connection is pending. Failed/full rooms restore input; joining a game already in progress still uses normal map loading. Check scene handle and local drone instance identity before/after successful menu adoption. Explicit voluntary leave returns to a fresh Home scene after runner shutdown; seamless scene adoption remains for initial entry, not for exit.
- Test local avatar ownership on page changes, team changes, cosmetic equip/preview, repeated leave/rejoin, deployment and scene destruction. Verify local shell, head, hat, hands, satellites and starting weapon remain correctly aligned; no duplicate or missing hat/model, no altered menu layers, no leftover camera lease. Check original model is restored before its lobby holder is destroyed.
- Test desktop 16:9, ultrawide, Android portrait and landscape. The cosmetic dock should leave the direct scene visible on sufficiently wide displays, show the actual local drone, and restore ordinary framing; portrait uses the existing bounded texture. Inline comms should preserve mute/rate-limit rules, history and input focus; typing must not trigger ready or pose shortcuts. Resize and close while typing or customizing.
- Start, cancel at each countdown step, then start again on the host and guests (including delayed reliable snapshots). Verify slow lift, accelerating off-screen boost, colour-matched exhaust, trails/energy motes, ring, audio stop/reset, and fixed host scene deadline. Reduced motion must not launch or spawn effects. Low quality should suppress trails/motes/ship; measure WebGL frame time, allocations and latency against the previous version.
- Compare repeated solo/squad entry and exit, and live match load/prewarm timing. No speculative additive map loads: the existing prewarmer and authoritative Fusion transition remain the only map-loading mechanisms.

### Visibility and host-exit regression

- Create a private lobby, verify it is absent from a second peer's discovery list but joinable by code/QR. Create a public lobby, verify discovery and quick-play eligibility from the first advertised snapshot. Change visibility in the hangar as host; guests see the replicated label but cannot change it. Verify persistence of the Create Lobby choice and Reset Defaults restoring private.
- As solo host and host with a guest, leave the hangar and immediately create another lobby. Repeat ten times, including after editing cosmetics, opening inline comms, and switching portrait/landscape. Verify the original local menu drone is returned to its parent before the lobby hierarchy is disabled; the new lobby must use the authored lunar stage, not the fallback studio. Check that the old lobby root and camera lease are gone, that the menu's controls remain responsive, and that guest migration or disconnect still behaves normally.
- Verify the fresh-menu recovery path on every voluntary exit, including rapid re-create while room discovery is connecting. Confirm the launch and cancellation sequence remain unchanged.

These are acceptance checks, not observed live results. Do not mark them passed without the corresponding Unity/Photon build and device measurements.


### Lobby UX and deployment review

- Verify wide desktop, short landscape, Android landscape, and narrow/portrait tabs. Back, visibility, player count, match summary, copy/QR/share, and the pinned host Deploy or guest Ready action must be legible and accessible with mouse, touch and gamepad. Check solo, two, three, four and multi-page squads; the solo hero remains prominent, additional occupied bays get a bounded invitation bay where capacity allows, and ready pads are green.
- Open the invite, customization, moderation, setup and chat surfaces as a guest when a host starts a match. The local dialog and secondary controls must clear without invoking actions; a portrait guest on Match/Invite must see the launch. Cancel during ignition/lift/thrust and verify controls, focus and the previously selected tab return; guests may unready to cancel non-forced deployments. Verify reduced-motion behavior and host migration updates role-specific controls.
- Test copy, native/web share with clipboard fallback, open-bay invite, nameplate mute and host remove (including a player leaving/rejoining while a confirmation is open), persistent visibility and rules-change notification. Close customization after moving to the local drone page and verify the previous page is restored without changing camera ownership after suspension.
- Measure real touch target sizes and verify text, icons, nameplates and safe-area edges on the release build. These are manual acceptance cases, not completed live tests.

### Mobile landscape recording regression

- Check the lobby heading and selected map name render in the phone browser, the thumbnail and controls are legible, Ready/Unready does not wrap and chat history is readable. Test landscape and portrait, with one and multiple players.
- Create as host, leave and create again immediately at least ten times. Verify Home has the local drone, discovery completes, each new room has a fresh code and the integrated stage renders. Capture browser logs if a connection remains pending. Verify failed discovery and host migration do not leave a stale input shield. Runtime validation is still required.

### Connection cancellation and compact layout follow-up

- With throttled or disconnected network, cancel Create, Join by code, Find Match join and Outbreak creation during asset warmup, discovery, StartGame, and code-join retry delay. Confirm a fresh Home, no late room creation, no overlapping live runners, and an immediately usable next connection. Discovery has a 20-second deadline, manual starts wait at most 15 seconds for discovery, connection startup has a 45-second deadline, scene load has a 90-second deadline, and lobby presentation has a 30-second deadline. The visible party overlay has a 65-second pre-load watchdog, extended on scene load. A 12-second incomplete shutdown quarantines the process. Verify late shutdown callbacks cannot clear a replacement runner or refresh its room list. If the SDK refuses shutdown, do not open another peer; verify restart guidance instead.
- Verify host full-width Deploy and separate readiness toggle on landscape/portrait, with guest Ready/Unready and countdown cancellation. Verify map title, static headings, progress, notices, room code and invite buttons do not overlap. Check compact chat has three legible message rows, pagination, and readable input; desktop inline chat and history still work. Confirm smaller safe-area layouts hide only optional social preview and preserve critical rule-change feedback.

- Simulate slow scene loads (more than 45 but under 90 seconds), host migration shutdown/start failures, and duplicate leave/cancel requests. Confirm a genuine shutdown stall shows a non-dismissible reload/quit action and never allocates a replacement peer; verify rejoin offers after a connection loss. Check chat composition with the native or browser keyboard, including browsers that resize the canvas rather than report an occlusion. EditMode tests exercise pure deadline, generation, shutdown-eligibility and geometry rules; the full asynchronous SDK behavior still requires real peers.
