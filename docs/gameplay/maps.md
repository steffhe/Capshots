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

Generated files are checked in; edit the generator, not the output. `OfficeMapTests`, `PrototypeMapTests` and `ContainmentMapTests` check the generated data.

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
| Downtown, Proving Ground (plus Test Site 07 props and the menu scenery) | The SimplePoly town texture is remapped from the untouched original in `Tools/MapPalette/source/` by `apply.py`; Proving Ground's own and the StarterAssets grid materials get colours from `apply.py`'s table. |
| Office | Not yet converted (`Tools/OfficeMap` materials). |

### Lighting, fog and sky (`MapLook`)

`MapLook` overrides each match scene's own Lighting settings when it loads (by scene name). The main menu borrows the Moon preset through `MapLook.ApplyMenuMoon` for its lunar station backdrop (`MenuStation`), with the sun and the Earth placed for the menu camera. Local and cosmetic.

- **Earth maps** (Downtown, Test Site 07, Office, Shooting Range) share one clear day: warm-neutral sun (intensity 1.25), cool trilight ambient, exponential-squared fog in the Haze horizon colour (density 0.0045), and the procedural sky `Resources/Sky.shader` (muted blue top, Haze horizon, Slate below, a sun disc). The Office and the range get 1.2× ambient and +0.3 exposure for their interiors.
- **Test Site 07 keeps the day**, with a rocket launch complex out on its eastern flats (`LaunchSite`, built at load by `MapLook`).
  - The pad is centred at (190, 66), in the gap between the backdrop's eastern mesas and about 140 m from the arena, so both teams see it side-on through the haze.
  - On the pad: a two-stage rocket with two boosters (about 65 m), a 74 m service gantry with swing arms and a beacon, two 84 m lightning masts with beacons, and a flame trench.
  - On the arena side: propellant spheres, a blockhouse and a radar dish aimed at the rocket.
  - Code-built in the map palette, with no colliders and no shadows. The rest of the backdrop is the kit's (`Editor/TestSite07/Layout.cs`).
- **Downtown keeps the day**, with outskirts round the town (`TownOutskirts`, built at load, outside the walls, no colliders or shadows, merged by colour into a few dozen draw calls): ground out to the fog, a ring road and four roads leading away with lane dashes and street lights, apartment blocks and warehouses along the ring road, a suburb of gabled houses and trees, a power line on pylons to the west, a water tower, billboards facing the town, a skyline of towers in the haze (red lights on the tallest) and hills on the horizon. Laid out from a fixed seed. The view east stays low for the distant rocket: `LaunchSite`'s pad, rocket, gantry and lightning masts (not the support buildings), about 190 m east at (190, 25), at the end of the east road, turned so the gantry stands beside the rocket as seen from the town.
  - `DowntownDistrict` adds bounded Barlow shop signs on sampled planar building faces and sampled road markings on the central boulevard; the Town Pack assets, cover and collision are unchanged. `TownOutskirts` gives the ring blocks individual window bays, retail fronts and loading-door details, and adds two civic skyline anchors (a stepped office tower and a transit hall) with reserved lots. The eastern rocket sightline stays clear.
- **Proving Ground is a platform in orbit** (`MapLook.Orbit`, `OrbitalPlatform`). The sky is space with stars and a huge Earth high in the sky (about 36° up, its lower edge just above the horizon), placed opposite the sun so its day side faces the arena. There is no fog, the sun is white, and the ambient light has a blue earthshine from below.
  - The arena is the rectangle of the see-through boundary walls (`BoundaryField` on `Design`). The huge StarterAssets ground plane is cropped to that rectangle plus 5 m. Its UVs and lightmap UVs are carried over by a planar fit, so the grid and bake line up. Its collider stays whole, so movement and bot navigation are unchanged.
  - Every other renderer wholly outside the walls is switched off: the grass tile and the props round the old field.
  - Inside, the arena is restyled as a satellite (`OrbitalPlatform.RestyleArena`), per scene, because these materials are shared with Test Site 07 and the menu:
    - Renderers move onto copies of their own materials, so textures and lightmaps stay.
    - The floor (the cropped ground, `GridBlue`, the arena's own `Ground` plane, `GreyBlue`, and any other wide flat renderer) and `GridWhite` become a darker steel deck, the grid kept as panel seams.
    - `Concrete` (walls, blocks) becomes white hull panelling.
    - `GridOrange` (crates, tunnel) becomes white modules, every third one gold foil, each crate standing square to the world with a band of muted blue lights near its top (merged into one mesh).
    - The other `Blue`, `GridBlue` and `GreyBlue` parts (the floor borders) become muted blue lane lights.
  - Around the deck, all code-built with no colliders: a segmented satellite bus with insulated avionics and attitude-control thrusters, two articulated photovoltaic wings (four hinged blankets per side, individual blue cells and busbars), a concave high-gain reflector with a focal feed, angled finned radiators, recessed white work lights, a docked robotic servicing vehicle and two telemetry reflectors on masts. The repeated cell, truss, cladding and radiator geometry is combined into meshes by material to limit draw calls. The solar arrays and radiators are angled to be recognizable from the arena; the playable rectangle and colliders are unchanged.
  - The crop needs the ground mesh readable and unbatched: `Ground_Mesh.fbx` has Read/Write on, and its instance in `Environment_Prefab` is no longer batching-static. Otherwise the ground is hidden and a plain deck slab is drawn instead (no baked floor shadows), with a warning.
  - Its baked lighting was made under the old day sky. The sun keeps its angle, but the bake's bounce light and reflections need a rebake to match space (not done).
- **The Earth** (menu, Prototype, Proving Ground) is drawn by the sky shader (`Resources/Sky.shader`): warped fractal-noise continents with sand inland and ice near the poles, ocean lighter in the shallows with a sun glint, wispy clouds and a soft day/night line.
- **Containment 09** uses Prototype's Moon preset and surface, with a little more ambient light, a softer sun and +0.15 exposure. At runtime its atmosphere zones override the ambient light and fog per area (`ContainmentAtmosphere`, see [match-and-modes.md](match-and-modes.md)) and restore the scene's values when the map is unloaded. Its scene boundaries and generated facility cover 140 × 120 m; the surface mesh leaves that rectangle out (`Preset.surfaceHole`) so it doesn't cover the map's pits.
- **Prototype is a station on the Moon:** black sky with stars, a faint galaxy band and the lit Earth; no fog; a hard white sun at a low angle (32°); dim sky ambient with more bounce from the ground. `MoonSurface` builds the lunar surface round it: a ring mesh out to 900 m, a levelled pad under the station, rolling ground, 70 seeded craters and ridges at the horizon, in grey regolith. It has no collider, so bots and shots ignore it.
- A global volume per map applies neutral tone mapping and the map's exposure (priority -10, under the end-of-match and menu looks). This replaces the Office's own ACES volume.
- Sun angles are left as they are on maps with baked lighting (Proving Ground, Office, Shooting Range), so their bakes still match; only colour and intensity change. Rebaking those scenes brings their baked bounce light and reflections in line with the new sky (unverified how far they differ now).

## Map features

- Office glass (`OfficeGlass`, `Manager.Glass`, layer 11 `Glass`): cracks on the first hit, shatters on the second; blocks movement, not shots or spawn sight checks.
- `BoundaryField`: renders boundary colliders as force fields (per-map setup described in its header comment). Away from the player the field is all but hidden (`farVisibility`, 0.12 by default; the shader's `_FarVisibility`) and fades in within its reveal radius or where it's shot; the colliders still block everyone the same, so prediction is unchanged. `BoundaryEdge` builds the map's own edge just behind the panels so the boundary reads from afar: Downtown roadworks barriers with a mesh fence, striped boards and cones; Proving Ground a deck railing with a glowing foot strip; Test Site 07 a perimeter fence with barbed wire and concrete blocks. Stretches where a building stands against the wall are skipped.
- `SpawnSide`: optional per-spawn-point team side.
- `ObjectiveMarker`: capture point markers on Test Site 07, used by Domination (`Manager.Domination`). Maps without markers get three points laid out between their farthest spawn points (see [Domination](match-and-modes.md#domination)).
- Bots need no baked NavMesh (`BotNavigation` builds it at runtime).
