# Maps

## Scenes and build indices

`ProjectSettings/EditorBuildSettings.asset` (enabled scenes only get a build index):

| Build index | Scene | Menu name |
| --- | --- | --- |
| 0 | `Assets/Scenes/Menu.unity` | (main menu, must stay first: `NetworkSession.MenuScene = 0`) |
| 1 | `Assets/Scenes/Map 2.unity` | Orbit |
| 2 | `Assets/Scenes/Downtown.unity` | Downtown |
| 3 | `Assets/Scenes/Prototype.unity` | Lunar Outpost |
| 4 | `Assets/Scenes/Office.unity` | Office |
| 5 | `Assets/Scenes/Test Site 07.unity` | Test Site 07 |
| 6 | `Assets/Scenes/Shooting Range.unity` | (offline range) |
| 7 | `Assets/Scenes/Containment 09.unity` | Containment 09 (Outbreak only) |

The old disabled `Map.unity` and `Map 1.unity` were removed (they had no build index, so nothing moved); `Assets/Scenes/Map/` stays because `Map 2.unity` uses its lighting data. The `Launcher.maps` array in `Menu.unity` (name, scene index, enabled) is what the create tab and room list use; it stores **build indices**, so enabling, adding or reordering scenes requires updating it.

The Shooting Range is loaded by scene path and stays outside `Launcher.maps`. So does Containment 09: Outbreak's menu (`Launcher.Coop.coopMaps`) loads its maps by scene path, so it never shows in the competitive map picker or votes. Its scene is a copy of `Prototype.unity` whose `Arena` builds `Maps/Containment 09.txt`. `Manager.Range` builds the lane and its two spawn points in that scene. Replay reloads the range. Bot practice loads the map selected in the main menu.

Every match map scene needs a `Manager` with a `NetworkObject`, spawn points, a map camera and the HUD hierarchy `Manager` looks up by path.

## Generated maps

| Map | Source of truth | How to regenerate | Docs |
| --- | --- | --- | --- |
| Office | `Tools/OfficeMap/layout.py` → `Assets/Resources/Maps/Office.txt`, built at load by `OfficeMap.cs` (data parsing in `Core/OfficeMapData`) | `python3 Tools/OfficeMap/generate.py --preview`; optional **Capshots → Bake Office Map** | [Tools/OfficeMap](../../Tools/OfficeMap/README.md) |
| Prototype | `Tools/PrototypeMap/generate.py` → `Assets/Resources/Maps/Prototype.txt`, also built by `OfficeMap.cs` | `python3 Tools/PrototypeMap/generate.py --preview` | [Tools/PrototypeMap](../../Tools/PrototypeMap/README.md) |
| Containment 09 (Outbreak) | `Tools/ContainmentMap/generate.py` + `facility.py` (with `kit.py`, `props.py`, `validate.py`) → `Assets/Resources/Maps/Containment 09.txt`, built by `OfficeMap.cs`, plus Outbreak lines (doors, door detail, infected spawns, Workshops, modification stations, Reactor power objective, launch pads, arc traps, boss arena, main-quest locations); `thumbnail.py` renders `Resources/MapThumbnails/7.png` | `python3 Tools/ContainmentMap/generate.py --preview`, then `python3 Tools/ContainmentMap/thumbnail.py` (needs Pillow) | [Tools/ContainmentMap](../../Tools/ContainmentMap/README.md) |
| Test Site 07 | Editor code in `Assets/Editor/TestSite07/` (kit, layout, props, validator) | **Capshots → Test Site 07 → Build Everything / Validate** | [test-site-07](../test-site-07/README.md) |

Generated files are checked in; edit the generator, not the output. `OfficeMapTests`, `PrototypeMapTests` and `ContainmentMapTests` check the generated data. [Tools/MapCheck](../../Tools/MapCheck/README.md) checks Downtown, Prototype, Office and Containment 09 for flickering coplanar faces, buried and duplicate boxes and floating pieces (the Map Geometry workflow fails on any of the first three); the Office and Containment 09 generators fix them themselves before writing. Office's remaining floating pieces are bare-tree twigs, rooftop solar panels, parked cars and door name plates (which sit on glass panes the check doesn't count).

## Traversal checks

PlayMode `GameplayValidationTests` checks, on all five competitive arenas, that no spawn is within 5.5 m of a Cap Heist base or within a Domination point's radius + 1.5 m (the spawn code avoids 5 m and radius + 2 m), walking routes between competitive spawns and Cap Heist bases in both directions, Golden Cap access from each spawn, Domination access and connectivity between Containment landing bay spawns. On Orbit the same PlayMode pass checks two-way stair access, the lower routes and straight sprint dashes between transfer decks with each unaimed weapon profile. The spawn probes compare straight sprint jumps and early air dashes in eight directions with same-deck paths. Inspect the log for `shortcut candidate` when a landing has no walking route or the walking distance exceeds twice the straight distance. These are review leads for the starting layout, without upgrades, full steering, later door states or launch pads.

[Test Site 07](../test-site-07/README.md) also has a dedicated editor scan for elevated surfaces and chained jumps. Containment 09's generator checks walking access in every door order and the launch pads' flights, and with `--movement` where jumps and air dashes reach ([Tools/ContainmentMap](../../Tools/ContainmentMap/README.md#phase-6g-traversal-pass)).

## Map style

Every stage uses one palette, derived from the UI palette ([ui-audio-visuals](ui-audio-visuals.md)). The values live in `Tools/MapPalette/palette.py` (sRGB hex).

- **Neutrals carry the map.** Cool, navy-tinted greys from the UI ramp make up most surfaces: Ink #1E2835 (trim, window voids), Deep #2F3C4C (edges, asphalt), Slate #4A5869 (dark floors, roofs), Steel #6C7A8B (floors, metal), Mist #98A5B4 (cover, concrete), Haze #C3CCD6 (walls), Light #E3E8EE (landmarks, paint). Floors sit darker than walls.
- **Earth tones** for natural materials, pulled toward the neutrals: sand, clay, brick, bone, moss, leaf, pine, wood, bark, burlap.
- **Muted accents** give a district its identity: Teal #6FA6A4, Rose #B8726B, Ochre #CDAE6E, Navy #3E5A80, Glass #B8D3E0. Large surfaces stay under about 35% saturation and props under about 50%: saturated colour belongs to players, caps, effects and the UI.
- **Reserved colours** never go on geometry: cyan #70CBFF ("you"), orange #FFA66C (opponents, and the enemy rim) and gold #FFDC80 (caps and rewards; objective markers excepted).
- **Team sides** use muted team colours on large surfaces (Side Blue #4F76A8, Side Red #A85650) and the full team colours (#4D99FF, #FF594D) only on light strips. Colour-blind mode recolours players, not maps.
- **Emissive:** Lamp #F4F8FC for panels and strips, Lamp Warm #FFE6B8 for streetlights and dials, neon only in Mint #75DFCA or Rose #F08CA0.

Where each map gets it:

| Map | How |
| --- | --- |
| Prototype | `Tools/PrototypeMap/generate.py` imports the palette; regenerate. The Moon around it is `MoonSurface` (below). |
| Test Site 07 | `Kit.cs` material specs; `python3 Tools/MapPalette/apply.py` writes them into the saved materials (a kit rebuild does the same). |
| Proving Ground (plus Test Site 07 props and the menu scenery) | The SimplePoly town texture is remapped from the untouched original in `Tools/MapPalette/source/` by `apply.py`; Proving Ground's own and the StarterAssets grid materials get colours from `apply.py`'s table. |
| Office | `Tools/OfficeMap/generate.py` imports the palette for its `MATERIALS`; regenerate, then re-run **Capshots → Bake Office Map** (a bake made from an older `Office.txt` is ignored, so the floor is built at load without baked lighting until it's rebaked). |

### Lighting, fog and sky (`MapLook`)

`MapLook` overrides each match scene's own Lighting settings when it loads (by scene name). The main menu borrows the Moon preset through `MapLook.ApplyMenuMoon` for its lunar station backdrop (`MenuStation`), with the sun and the Earth placed for the menu camera. Local and cosmetic.

- **Earth maps** (Downtown, Test Site 07, Office, Shooting Range) share one clear day: warm-neutral sun (intensity 1.25), cool trilight ambient, exponential-squared fog in the Haze horizon colour (density 0.0045), and the procedural sky `Resources/Sky.shader` (muted blue top, Haze horizon, Slate below, a sun disc). The Office and the range get 1.2× ambient and +0.3 exposure for their interiors.
- **Test Site 07 keeps the day**, with a rocket launch complex out on its eastern flats (`LaunchSite`, built at load by `MapLook`).
  - The pad is centred at (190, 66), in the gap between the backdrop's eastern mesas and about 140 m from the arena, so both teams see it side-on through the haze.
  - On the pad: a two-stage rocket with two boosters (about 65 m), a 74 m service gantry with swing arms and a beacon, two 84 m lightning masts with beacons, and a flame trench.
  - On the arena side: propellant spheres, a blockhouse and a radar dish aimed at the rocket.
  - Code-built in the map palette, with no colliders and no shadows. The rest of the backdrop is the kit's (`Editor/TestSite07/Layout.cs`).
- **Downtown** is a custom-built aerospace city district near a launch complex. `Assets/Resources/Maps/Downtown.txt` defines its streets, six accessible buildings, storefronts, cover and 72 breakable panes. `OfficeMap` batches its geometry and uses the shared `OfficeGlass` system. The scene retains its original spawn points and boundary. `TownOutskirts` provides the surrounding city and launch site; no Town Pack prefab instances are needed in Downtown.
  - The ring road passes apartment blocks, warehouses and three illustrated aerospace billboards. Beyond it, the stepped Captech Aerospace research tower stands to the northwest, Orbital Transit to the southwest and the Moonlink communications centre to the northeast. Their roofs carry a telemetry mast, solar rack and parabolic tracking dish. Suburbs, a water tower, western power lines and distant hills frame the city.
  - The east road ends at the launch complex at (190, 25). A gap in the planted and built-up outskirts frames the two-stage rocket, service gantry, lightning towers and tank farm. A stationary research satellite with segmented blue wings sits above the northern skyline.
  - The scenery is deterministic and local. Opaque geometry is combined by tint within each new landmark, with shared primitive meshes and a bakeable low-detail reflector. The launch complex and satellite are static in all motion settings.
- **Proving Ground is a platform in orbit** (`MapLook.Orbit`, `OrbitalPlatform`). The sky is space with stars and a huge Earth high in the sky (about 36° up, its lower edge just above the horizon), placed opposite the sun so its day side faces the arena. There is no fog, the sun is white, and the ambient light has a blue earthshine from below.
  - The arena is the rectangle of the see-through boundary walls (`BoundaryField` on `Design`). The huge StarterAssets ground plane is cropped to that rectangle plus 5 m. Its UVs and lightmap UVs are carried over by a planar fit, so the grid and bake line up. Its collider stays whole, so movement and bot navigation are unchanged.
  - Every other renderer wholly outside the walls is switched off: the grass tile and the props round the old field.
  - Space views (`OrbitalPlatform.Views.cs`, cosmetic): a sunlit Moon with dark maria 650 m out, 110° round from the Earth, and a distant ring station 420 m out on the other side, tilted and turning slowly (still with reduced motion), with blinking beacons. Both are placed from the sun so they never overlap the Earth.
  - During Manager.Awake, Orbit adds two pairs of maintenance decks on the west and east flanks. The decks are 3 m high with 0.2 m steps and open space below for lateral movement. Sprint along the chevrons, jump at the amber stripe and dash toward the opposite deck across a 12.2 m gap. Four low power cabinets break up approaches to the centre. These boxes live under Map for bot navigation and minimap collection.
  - The central command structure (StarterAssets `Structure_Prefab`) has a deck at 7.38 m, reached by the big stair on its north-east (team 1) side, and a roof block at 11.07 m. With the maintenance routes, `OrbitalPlatform.Centre.cs` adds one jump pad on the ground in the pocket west of the structure, on team 0's side, throwing a pilot onto the roof block's west edge (launch 23 m/s up, aimed by `MovementRules.PadLaunch`). The roof has no cover; Domination B and the middle Golden Cap site stand under the deck, so neither can be played from the roof. Bots get a pad link and a drop link back down; a Golden Cap carrier can't use the pad. Cosmetically (MapLook), the structure gets panel seams, storey grooves, copings, kick plates and service hatches on its walls, glowing trims along its floor edges and high wall tops, ceiling lamps under the decks, deck plate seams, and a landing ring with four blinking beacons on the roof block. Placement was worked out from the prefab files, not in the editor: unverified in play.
  - In Spawned, on every peer, `Manager.Orbit.cs` adds 12 team-side spawn points (six per team, turned round the arena's middle) to the scene's seven, tags the far south-west and north-east scene points as team 0 and 1, and adds Domination A, B and C. Each is snapped to clear ground-level floor with the objective floor checks and kept 6 m from every other spawn, authored base anchor and capture point (capture points only in Domination); a target with no clear floor is skipped (with a warning) and PlayMode checks require at least 16 spawns, six per team. The Cap Heist bases and Golden Cap anchor sit about 7 m off the scene's spawn points.
  - Outside the boundary, four docking stations carry auxiliary solar panels and blinking approach lamps. Reduced motion holds the lamps steady. The panels use the existing service mesh batches.
  - Inside, the arena is restyled as a satellite (`OrbitalPlatform.RestyleArena`), per scene, because these materials are shared with Test Site 07 and the menu:
    - Renderers move onto copies of their own materials, so textures and lightmaps stay.
    - The floor (the cropped ground, `GridBlue`, the arena's own `Ground` plane, `GreyBlue`, and any other wide flat renderer) and `GridWhite` become a darker steel deck, the grid kept as panel seams.
    - `Concrete` (walls, blocks) becomes white hull panelling.
    - `GridOrange` (crates, tunnel) becomes white modules, every third one gold foil, each crate standing square to the world with a band of muted blue lights near its top (merged into one mesh).
    - The other `Blue`, `GridBlue` and `GreyBlue` parts (the floor borders) become muted blue lane lights.
  - Around the deck, all code-built with no colliders: a segmented satellite bus with insulated avionics and attitude-control thrusters, two articulated photovoltaic wings (four hinged blankets per side, individual blue cells and busbars), a concave high-gain reflector with a focal feed, angled finned radiators, recessed white work lights, a docked robotic servicing vehicle and two telemetry reflectors on masts. The repeated cell, truss, cladding and radiator geometry is combined into meshes by material to limit draw calls. The solar arrays and radiators are angled to be recognizable from the arena; the boundary stays fixed.
  - The crop needs the ground mesh readable and unbatched: `Ground_Mesh.fbx` has Read/Write on, and its instance in `Environment_Prefab` is no longer batching-static. Otherwise the ground is hidden and a plain deck slab is drawn instead (no baked floor shadows), with a warning.
  - Its baked lighting was made under the old day sky. The sun keeps its angle, but the bake's bounce light and reflections need a rebake to match space (not done).
- **The Earth** (menu, Prototype, Proving Ground) is drawn by the sky shader (`Resources/Sky.shader`): warped fractal-noise continents with sand inland and ice near the poles, ocean lighter in the shallows with a sun glint, wispy clouds and a soft day/night line.
- **Containment 09** uses Prototype's Moon preset and surface, with a little more ambient light, a softer sun and +0.15 exposure. At runtime its atmosphere zones override the ambient light and fog per area (`ContainmentAtmosphere`, see [match-and-modes.md](match-and-modes.md)) and restore the scene's values when the map is unloaded. Its scene boundaries and generated facility cover 140 × 120 m; the surface mesh leaves that rectangle out (`Preset.surfaceHole`) so it doesn't cover the map's pits.
- **Prototype is a station on the Moon:** black sky with stars, a faint galaxy band and the lit Earth; no fog; a hard white sun at a low angle (32°); dim sky ambient with more bounce from the ground. `MoonSurface` builds the lunar surface round it: a ring mesh out to 900 m, a levelled pad under the station, rolling ground, 70 seeded craters and ridges at the horizon, in grey regolith. It has no collider, so bots and shots ignore it.
  - `LunarOutpost` dresses this scene only: pressurized habitat modules on foundation cradles, elevated solar arrays, communications towers, a landing pad and robotic lander, resource tanks, and an arena with structural paneling, lane labels, service hatches and low-profile floor markings. All additions are collider-free, grouped by primitive/material and zone; the original arena and team symmetry are unchanged.
  - The two side lanes have their own identity: the west lane is the research wing (teal signs, a lit teal strip along the lane wall, a teal dashed lane line) and the east lane the excavation lane (amber signs, hazard slats on the wall base, an amber dashed lane line). The middle lane keeps LAB 02 / SERVICE and CONTROL. Cosmetic, no colliders.
- A global volume per map applies neutral tone mapping and the map's exposure (priority -10, under the end-of-match and menu looks). This replaces the Office's own ACES volume.
- Sun angles are left as they are on maps with baked lighting (Proving Ground, Office, Shooting Range), so their bakes still match; only colour and intensity change. Rebaking those scenes brings their baked bounce light and reflections in line with the new sky (unverified how far they differ now).

## Map features

- Office glass (`OfficeGlass`, `Manager.Glass`, layer 11 `Glass`): cracks on the first hit, shatters on the second; blocks movement, not shots or spawn sight checks.
  - On Office, the minimap draws intact panes in cyan and cracked panes in amber. Shattered panes reveal the underlying floor and fixed obstacles. A floor refreshes only when visible and its glass state has changed. The overlay tracks glass condition, so an opening may still have a sill or furniture behind it.
  - Fractures line up on the two faces of each Office pane. Shards spread away from the centre, with slower spin and less scatter under reduced motion.
- Office wing colours (`MapArtPass.Office.cs`, built at load on every peer, cosmetic): the four wings round the courtyard each have an accent colour, a waist band (1.05 m) and a trim just under the ceiling (3.1 m, above the room number plates) on the exposed faces of their full-height walls: north teal, west plum (including the narrow corridor to the south wing), east amber, south green. Rooms, room numbers and signs are unchanged, and the bake is unaffected.
- `BoundaryField`: renders boundary colliders as force fields (per-map setup described in its header comment). Away from the player the field is all but hidden (`farVisibility`, 0.12 by default; the shader's `_FarVisibility`) and fades in within its reveal radius or where it's shot; the colliders still block everyone the same, so prediction is unchanged. `BoundaryEdge` builds the map's own edge just behind the panels so the boundary reads from afar: Downtown roadworks barriers with a mesh fence, striped boards and cones; Proving Ground a deck railing with a glowing foot strip; Test Site 07 a perimeter fence with barbed wire and concrete blocks. Stretches where a building stands against the wall are skipped.
- `SpawnSide` overrides side preference. With no tag, team modes use the closer preferred base when the distance advantage exceeds 8 m. Cap Heist uses validated homes once available. Orbit's preferred sites are local to its Spawns group and converted to world coordinates before the floor and connectivity checks.
- The host ranks team eligibility, occupied bodies, a 0.65 s reservation, Heist safety and close enemies before scoring distance, side preference, sightlines, nearby exits, objectives, recent use and deaths. Crowded arenas can reuse a point as a last resort. Recent use (6 s) and lethal areas (9 s) reset on host migration. The shooting range keeps its fixed positions.
- `ObjectiveMarker`: capture point markers on Test Site 07 (in the scene) and on Office, Lunar Outpost and Downtown (`y` lines in the map file), used by Domination (`Manager.Domination`). Maps without markers get three points laid out between their farthest spawn points (see [Domination](match-and-modes.md#domination)).
- Bots need no baked NavMesh (`BotNavigation` builds it at runtime).

### Downtown – park and verticality pass

Orbit Park adds trees, benches, planted beds and clear side lanes. Service vans, freight cover, a transit shelter and individual market, cafe, office, laboratory and transit interiors introduce distinct landmarks. Metro Market has a playable upper floor at 3.72 m, accessed by two shallow external stair runs, and additional breakable glazing. Each exterior stair (Metro Market, Transit Hub, Moonlink Labs) tops out on a landing that runs on past the stair (about 3.4 m on the market, 2 m or more elsewhere), so a drone keeps its speed off the stair and turns into the doorway or terrace without stopping at an edge or rail (`Downtown_StairApproachesAndUpperTurnsAreClear`). Every stair and landing side that drops away, the observation tower's included, has the same railing: ink posts and a steel handrail 1 m up (visual), over an invisible 1 m collider (the "Stair railings" block in `Downtown.txt`). Sides against a building, a deck or a doorway have none. The Orbit Observation Tower has open decks at 3.12 and 6.12 m with stairs, guardrails, consoles and an antenna. The market's two gondolas are open double-sided shelves with stock on both faces (an invisible collider of their old size keeps the cover), ceiling light strips sit on the ceilings, the outer blocks' long facades toward the street have shopfronts, awnings and window rows, and the roofs carry HVAC units, vents and masts. Existing 16 scene spawns and boundary remain unchanged; shared Office mesh/material batching and glass networking are preserved. EditMode checks cover geometry/spawn clearance and stair rise; navigation, sightlines and art presentation require live testing.

A skywalk joins the market to the lower tower deck. Across the park, Moonlink Labs has a ground-level route between its west and east doors and a covered research gallery opening onto a roof terrace at 3.72 m. Approach the west stairs from the south or the east stairs from the north. Both use continuous collision ramps beneath the visible steps. The rooftop openings are offset by 5.6 m across a 10 m street gap. Follow the diagonal chevrons, jump at the amber stripe and dash early toward the opposite opening. This lets players cross from walking speed without a sprint run-up. The centre screens close the straight route and the street information board shields the nearby spawn from the gallery. Each roof has two walking approaches independent of the jump.

Interior floor patterns and ceiling trims distinguish each building. Decorative city detail is static and grouped by material. Domination points come from the `y` lines at the end of `Downtown.txt` (they replaced the markers `DowntownDistrict` used to build at (-1, -12), (-1, 39) and (-1, 62), where C sat 5 m from a spawn): A on the south street (-1, -6), B in the central plaza (-1, 28) and C on the north street (-1, 60), each 4 m and at least 7 m from the nearest spawn. The Cap Grab bases are A (-1, -12) and B (-6, 58), 10 m clear of the north spawn at (-1, 67) (`Manager.PreferredCapSites`).

### Downtown – landmarks

Each of the six buildings has a rooftop name board in its own colour, facing the boulevard, so a screenshot shows which block it was taken at: Metro Market rose, North Cafe ochre, Lunar Systems navy, City Services moss, Moonlink Labs teal, Transit Hub clay (on legs over the back of its roof terrace, high enough to walk under). The observation tower's beacon mast has a glowing halo. They are visual only (no colliders), in the "Landmark rooftop boards" block of `Downtown.txt`.

### Downtown – boulevard sightlines

Seven 2.9 m street information boards stand staggered along the central boulevard (the "Boulevard street boards" block in `Downtown.txt`). Before them, six strips of the boulevard had an unbroken 100 m line at eye height from the south end to the north end. Afterwards the longest such line is 76 m (static box scan at 1.75 m, colliders only), each board leaves at least 1.1 m to its neighbours and is at least 5.6 m from a spawn. Bot navigation around the boards and how they read in play are not verified.
