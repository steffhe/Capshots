# Capshots – Agent Instructions

Shared development instructions for Codex, Claude Code and other coding agents.

## Project overview

Multiplayer FPS in **Unity 6000.6.9f1** (URP, Input System) networked with **Photon Fusion 2 in Host mode**. Players are hovering drones with one transforming energy gun (shotgun / machine gun / pistol / sniper). Modes include FFA, TDM, Cap Grab, Team Cap Grab, Gun Game, Domination, Golden Cap and Cap Heist, plus co-op Outbreak, with host-run bots. Ships as WebGL and Windows via GitHub Actions (GameCI).

## Development priorities

- Maximize completed functionality per token. Prioritize implementation over planning, exploration, verification and reporting.
- Start implementing as soon as sufficient context is available.
- Complete all requested functionality before considering optional improvements.
- Reuse existing architecture, utilities, components and conventions.
- Prefer simple, maintainable solutions over unnecessary abstractions.
- Make reasonable assumptions for non-critical decisions. Ask questions only when genuinely blocked.
- Keep changes focused. Do not fix unrelated issues, perform unsolicited refactoring or expand the requested scope.
- Never sacrifice correctness, multiplayer integrity or implementation completeness to save tokens.
- Explicit task instructions override workflow defaults, but architecture invariants must be preserved unless intentionally changed.

## Architecture rules (verified, preserve them)

- **Host is authoritative.** Authoritative gameplay state changes only in `FixedUpdateNetwork` and only where `HasStateAuthority`. Damage, kills, scores, spawns, bots, grenades and glass are host-only.
- **Input drives simulation:** `GameInput` → `InputCollector` → `PlayerInputData` → `Player`/`Weapon.FixedUpdateNetwork`. Bots feed the same struct from `BotBrain` on the host. Sanitize client input via `Core/InputRules`.
- **Prediction:** The owner predicts its `Player`/`Weapon`. Gate one-time work (raycasts, damage, effects, stat counts) with `Runner.IsForward`. Use `[Networked]` + `TickTimer`, never `Time`/`Update` for network simulation. Seeded randomness only (`ShotRules`).
- Only `Player`, `Weapon`, `Manager` and Outbreak's dedicated `InfectedDrone` are custom `NetworkBehaviour`s. Infected enemies never occupy player slots or scoreboard entries. Cosmetics (ragdolls, grenade visuals, shot effects) are local copies driven by RPCs. `RPC_Shot` is unreliable and must stay cosmetic.
- **Append-only:** `MatchMode`, `InputButton`, `Hats`, `Faces` and room property values are saved/sent over the network. Never reorder or renumber.
- 40 Hz tick: Every `Gun.fireRate` must be a whole number of ticks (tested).
- Bots use fake `PlayerRef`s (raw ≥ 101) with no input authority. Host migration rebuilds state from `Manager.HostMigration`'s `MigrationCarry`. New per-player/host state must handle both.
- `Launcher.maps` (in `Menu.unity`) stores **build indices**; `Resources.Load` uses asset names; `Manager` finds HUD objects by path. Renames/reorders break at runtime.
- Pure rules belong in `Assets/Scripts/Core/` (`Capshots.Core`, no scene access). Preserve existing EditMode test coverage.
- UI, visuals and audio are mostly **built in code** (`UITheme`, `DroneBody`, `PlayerCap`, synthesized sounds). Extend that pattern instead of editing scenes/prefabs.
- Consider host vs client, prediction/resimulation, bots, host migration and WebGL when changing affected systems.

## Code conventions

- Global namespace, except where existing code uses a dedicated namespace.
- 4 spaces, Allman braces.
- `PascalCase` types, members and `[Networked]` properties.
- `camelCase` private fields.
- `RPC_` prefix for RPC methods.
- Public Inspector fields; never rename serialized fields without explicit migration.
- Large classes are `partial` per topic (`Manager.*.cs`). Follow existing file organization.
- Each script starts with a header comment describing what it does and where it runs. Keep it accurate.
- Avoid unnecessary comments, wrappers, abstractions and duplicated logic.
- Do not rewrite public APIs unless required by the task.

Additional details: `docs/technical/coding-standards.md`.

## Token-efficient workflow

### 1. Explore only what is necessary

- Use targeted searches in `Assets/Scripts/` to locate relevant implementations, references and dependencies.
- Read script header comments first when practical.
- Read only files or sections relevant to the task.
- Read documentation on demand using the index below.
- For networked code, always consult `docs/networking/fusion.md`.
- Do not repeatedly read unchanged files or repeat equivalent searches.
- Do not perform repository-wide audits unless explicitly requested.
- Avoid dumping entire large files when targeted searches or line ranges are sufficient.
- Prefer concise command output. Limit verbose logs, search results and diffs.
- Batch related searches and file operations when practical.

Exclude the following from routine searches unless directly relevant:

- `Assets/Photon/`
- `Library/`
- `Temp/`
- `Logs/`
- `Obj/`
- `Builds/`
- `.git/`
- Generated files and third-party dependencies.
- `*.unity`, `*.prefab`, `*.meta` and serialized asset files.

### 2. Implement directly

- Avoid lengthy preliminary plans. Use a short internal plan only when task complexity requires it.
- Make focused changes using existing systems and patterns.
- Implement all requested requirements, including necessary integration and wiring.
- Do not leave placeholders, TODO implementations, disconnected features or unfinished requirements merely to save tokens.
- Do not hand-edit scene/prefab/asset YAML or GUIDs unless trivial and certain.
- Do not modify `Assets/Photon/` (vendor SDK).
- Avoid unnecessary file creation, renaming, formatting and architectural changes.
- Preserve existing behavior outside the requested scope.

### 3. Testing and verification

Default to implementation-first mode. The developer and CI handle runtime verification.

Unless explicitly requested:

- Do not run automated tests.
- Do not write new tests.
- Do not run Unity builds or launch the Unity Editor.
- Do not install dependencies or tooling.
- Do not run repository-wide linting or formatting.
- Do not run map generator previews or other validation scripts.
- Do not perform exhaustive reviews or repeated self-review cycles.
- Do not investigate unrelated existing failures.
- Do not spend time attempting to configure an unavailable Unity environment.

Perform one lightweight, targeted source-level sanity check of the changed code:

- Check imports, references, method signatures and obvious compilation issues.
- Check affected call sites and integration points.
- Check relevant architecture and networking invariants.
- Check that all requested requirements are implemented.

Update existing tests only when necessary to reflect intentional behavior or contract changes. Never weaken, remove or bypass tests to hide defects.

For high-risk changes, identify any important verification that should be performed locally or in CI rather than silently assuming correctness.

Unity compilation and gameplay verification are performed locally by the developer. EditMode tests run in CI on PRs.

When map generators are changed, recommend running `python3 Tools/<Map>/generate.py --preview` locally.

Never claim tests, compilation or runtime behavior have been verified unless they actually have.

### 4. Documentation

- Update the directly affected documentation when behavior, architecture, contracts or setup materially change.
- Make targeted documentation edits rather than rewriting entire documents.
- Do not update documentation for minor implementation details that do not affect documented behavior.
- Do not read unrelated documentation to look for possible updates.
- Keep documentation accurate and concise.

### 5. Completion and reporting

Stop when the requested implementation is complete and the lightweight source-level sanity check is finished.

Do not initiate additional improvement passes, speculative fixes or broad reviews.

Keep progress messages and the final response concise. Report only:

- Implemented changes.
- Important assumptions, limitations or risks.
- Verification performed or skipped.
- Required manual verification, if any.
- Unfinished requirements or blockers, if any.

Do not provide lengthy explanations, full code listings, redundant file-by-file summaries or speculative recommendations unless requested.

## Docs index (read on demand)

| Topic | File |
| --- | --- |
| Networking, authority, prediction, RPCs, pitfalls | `docs/networking/fusion.md` |
| System map, project layout, scene/prefab wiring | `docs/architecture/overview.md` |
| Movement, health, damage, spawning | `docs/gameplay/player.md` |
| Guns, balance values, grenades | `docs/gameplay/weapons.md` |
| Match states, modes, lobby, XP, awards | `docs/gameplay/match-and-modes.md` |
| Bots | `docs/gameplay/bots.md` |
| Maps, build indices, generators | `docs/gameplay/maps.md` |
| Menus, HUD, audio, effects, browser/touch | `docs/gameplay/ui-audio-visuals.md` |
| Unity/Photon setup, CI, releases | `docs/technical/unity-setup.md` |
| Coding conventions | `docs/technical/coding-standards.md` |
| Tests | `docs/technical/testing.md` |
| Performance | `docs/technical/performance.md` |
| Decisions / known issues | `docs/development/decisions.md`, `docs/development/known-issues.md` |

## Documentation rules

- Docs describe the implementation as it is. Mark anything unverified as unverified.
- Never document assumptions as facts.
- One home per fact; link instead of duplicating.
- Remove outdated text when replacing it.
- `README.md` = player-facing introduction and getting started.
- `AGENTS.md` = shared agent instructions and development workflow.
- `CLAUDE.md` = reference to shared instructions and optional Claude-specific overrides.
- `docs/` = detailed technical documentation.
- Do not duplicate shared instructions across agent-specific files.
