# Architectural decisions

**Verified** decisions are visible in code/config (with the reason the code or its history gives). **Recommendations** are guidance, not existing decisions.

## Verified

1. **Photon Fusion 2 in Host mode (migrated from PUN 2).** Reason: lag compensation and host authority (hit registration, no client-decided damage), client prediction on a fixed tick, `[Networked]` state instead of hand-written sync. Shared mode was rejected because lag compensation needs Host/Server mode. PUN and Fusion 2 share Photon Realtime folders, so the migration was done in one change. (The original migration plan, `fusion-migration.md`, is in git history, last changed in commit 76f097b8; it was removed because its status and stages were out of date.)
2. **Unity `CharacterController` instead of Fusion's Simple KCC.** Driven in `FixedUpdateNetwork`, synced by `NetworkTransform`; no add-on needed. Old Rigidbody speeds were preserved via `Player.LegacyStep`.
3. **40 Hz tick** so every gun's fire interval is a whole number of ticks (enforced by `NetworkConfigTests`).
4. **400 ms hitbox history** so high-ping shots still count.
5. **Kill resolved one tick late** (`Dead` then `FinishDeath`) so simultaneous shots trade.
6. **Cosmetic shots via one unreliable seed RPC**; hits decided only on the host.
7. **Bots run on the host as fake `PlayerRef`s** (raw ≥ 101) that feed `PlayerInputData` through the same simulation as people.
8. **Custom host migration** from each client's last-seen state instead of Fusion's snapshot, because `PlayerRef`s change on the new host.
9. **Host mode allowed in WebGL** (`AllowClientServerModesInWebGL`) so browser and Windows players share rooms; browser hosts go through the relay.
10. **Pure rules in `Capshots.Core`** so they can be EditMode-tested without scenes or a running match.
11. **Runtime-built UI, visuals and synthesized audio** to avoid scene/prefab churn and art dependencies.
12. **Generated maps** (Office, Prototype from Python; Test Site 07 from editor code) with the generator as the source of truth.
13. **Runtime NavMesh** for bots instead of baked NavMeshes per scene.
14. **App version = release tag** so incompatible network code never matches.
15. **Append-only indices** for anything sent or saved (`MatchMode`, hats, faces, input buttons).
16. **Movement with acceleration, and players passing through each other** (2026-11). Horizontal speed eases towards the input (`Core/MovementRules`) instead of being set each tick, so stops, reversals and jumps carry momentum and accuracy rewards stopping well; sprint lowered to 1.5x walk and the jump to about 2.6 m. Players stopped colliding with each other because clients see other bodies slightly in the past, so body blocking mispredicted; overlapping bodies now step apart instead (2026-12), so walking into someone shoves them. Details: [player.md](../gameplay/player.md).
17. **Containment 09 runs as an objective chain, not numbered waves** (2026-12). A squad could finish the old quest by wave 3 and extract; Steffen chose 13 objective encounters with a hidden threat level instead (Test Site 07 and Office keep waves), active device stages instead of kill-charging, 45 s preparations, no Endless on Containment, and a one-time reset of Containment records.

## Recommendations

- Record new significant decisions here (one numbered line: what and why).
- If Multiplayer Play Mode is adopted for local testing, add it to `Packages/manifest.json` and document it in [unity-setup](../technical/unity-setup.md).
