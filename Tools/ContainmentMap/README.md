# Containment 09 map generator

Containment 09 is the dedicated Outbreak map: a lunar survival facility rebuilt as a 140 × 120 m
greybox on three levels (ground y=0, Hub balconies y=5, underground y=-4) in the resized Containment
scene. Each area has its own room shape and palette (`generate.py` `AREAS`). Before validating and writing, `generate.py` runs [Tools/MapCheck](../MapCheck/README.md) over the boxes, so flush trims and panels are pushed apart instead of flickering. It keeps the Moon look (`MapLook`, `MoonSurface`) and
uses the existing host-authoritative Outbreak doors and Reactor objective.

![Top-down: squad spawns blue, infected spawns orange (dark: behind a door), Workshop mint, boss pad pink](preview.png)

## Layout

| Area | Where | Access and landmarks |
| --- | --- | --- |
| Landing Bay | South centre | Chamfered hangar round a crashed shuttle (solid hull cover); free weapon-energy refill console and crate cover. |
| Engineering Workshop | South-west | Door 1 (400 Scrap); Workshop terminal, a glazed skylight, fabrication benches, robotic arms and the hatch down to tunnel 10. |
| Crew Quarters | South-east | Door 2 (400 Scrap); bunks, lockers, medical storage, Workshop terminal, a glazed skylight and the hatch down to tunnel 11. |
| Central Hub | Centre | Door 3 (600 Scrap) from either early branch; 9 m atrium with two balconies (y=5), stairs, a one-way drop, launch pads between the balconies, a hologram plinth and four low cover islands. |
| Research Laboratories | West centre | Door 4 (800 Scrap) from the Hub and door 10 (300 Scrap, power) through tunnel 10 from Engineering; specimen tanks, benches, a glazed skylight, Workshop terminal and the operation's containment device with conduits A–C. |
| Reactor Core | East centre | Door 5 (800 Scrap) from the Hub and door 11 (300 Scrap, power) through tunnel 11 from Crew Quarters; a 4 m pit round the core with two stairs, three cooling terminals in the pit and the power console on the ledge. |
| Biodome | North-west | Door 6 (1000 Scrap, power required) from Research and door 8 (600 Scrap) over a skybridge to the Observatory; ring path round the central tree, planters, raised walkway and workshop terminal. |
| External Cargo Yard | North-east | Door 7 (1000 Scrap, power required) from the Reactor and door 13 (600 Scrap) over a skybridge to the Observatory; two container islands make a figure-eight, arc traps, fenced edges, a gantry crane and a Workshop cabinet. |
| Observatory | North centre | Door 12 (400 Scrap, power required) from the Hub; tiered telescope platform (the quest's release-code receiver on its top deck), overcharger console and the Vault's blast doors. |
| Containment Vault | North, sunken | Door 9, sealed until the main quest decodes the release code, which opens it; a round arena 4 m below the ground floor, reached by two stairs from a railed ledge, with a raised north platform, pillars and three low cover blocks clear of the boss's energy-node ring. |

Doors 1–8 and 10–13 are team-funded routes. The two Hub entrance gates share door 3, so buying the
Hub opens both; the Observatory's two side gates are separate purchases. Shortcuts 10–12 require
power. The prices listed are the effective ones the game charges (`CoopRules.DoorPrices`, by door ID); the generator still writes older authored costs into the map file, which the runtime replaces. Prices are provisional. A solo Normal run earns approximately 310 Scrap through wave 3 and
770 through wave 5 from kills alone, assuming each enemy is credited without capshots or other bonuses;
actual play, upgrade spending and squad-size scaling need balancing. The Vault's floor is at y=-4 m. Its door
(effect `vault`) stays sealed until Operation: Patient Zero decodes the release code, which opens it
(`Manager.CoopQuest.cs`); `facility.py`'s `_quest` places the operation's two research log terminals (Crew Quarters, tunnel 10;
the Warden carries the third log), the containment device with its three conduits (A–C, round the
device in the Labs), the release-code receiver and the extraction point; `_operation_equipment` dresses
them (the caged device column, conduit cabinets with cable runs, the log terminals; decorative, no colliders). The
generated floor is bounded at x=±70 m and z=±60 m; the scene boundary walls and floor match it.

Room walls are 6 m high (Landing Bay, Reactor and Biodome 7 m, Observatory 8 m, Hub 9 m). The Hub's
south and north balconies (y=5 m) are joined by stairs and by two launch pads across
the atrium (red and inactive until Reactor power is restored). The game keeps a pad's upward speed and
aims the rest at its landing point from where the player stands on it (`MovementRules.PadLaunch`, with
the air drag), so the whole trigger lands in the same spot, under the balcony ceilings; the railing gaps in
front of the pads are as wide as a body on the trigger's edge. A marked gap in the north railing is a one-way drop to the floor. Tunnels 10 and 11 run
under the ground floor (floor y=-4 m, 3 m clearance under the slab) from hatch houses in Engineering
and Crew Quarters to the Labs and the Reactor pit; each is closed by its own powered door blocks.
The Reactor pit and the Vault are holes in the ground slab; `MapLook` leaves the lunar surface mesh
out under the map so it doesn't cover them. Decorative panels have no collider; floors, barriers,
doors, stairs, balconies, roofs and selected machinery do.

Every building is roofed (`_roof`: a ceiling slab on the walls with beams and light strips under it
and air handlers, vent stacks and an aerial on top). Engineering, Crew Quarters and the Labs have a
low glazed skylight each (`_skylight`), and outer walls 5.5 m or taller carry a row of lit window
slits outside (`_wall`), so the facades don't read as bare slabs. Roofs have colliders, so the map and death
cameras stop under them, but cast no shadow, so the rooms are lit as before. Special roofs: the
Landing Bay's is torn open over the crashed shuttle (`BREACH`), the Reactor's core rises through a
collared vent (`REACTOR_VENT`), the Hub, Biodome and Observatory have glazed lanterns (the Hub's at
11.2 m, above the launch pads' arcs, which peak at about 10 m), and the Vault has a sealed
containment cap. Only the Cargo Yard is open to the sky. Outside, the regolith carries solar
fields, a comms mast, a tank farm, a spare landing pad, a coolant line, boulders and a wrecked
rover, none reachable. Signs given a width (`kit.sign(..., width)`, `_label`, the props' panels)
shrink to fit it, measured with the world font's advances (`kit.ADVANCE`, Barlow Medium).

At load, `MapArtPass.ContainmentDetail.cs` adds cosmetic detail on top of the generated map (not in the
map file, so the generator and **MapCheck** don't see it): contact shading (two darker bands of the
floor's own colour round walls, machines, cover and props), darker scuffs and lighter traffic patches on
open floor, dark skirting on the room walls, low vent grilles, and pipe runs with brackets and junction
boxes high on walls of 4.5 m or more. No colliders and no emission, so the emergency power and Blackout
darken it with the rooms. Floor pieces sit 12 mm apart above the floor and skip paint, accents, hazard
strips and other slabs; wall pieces skip anything mounted on the wall. One batch per area, hidden with
the art pass's other batches beyond 65 m (42 m on phones). Placement unverified in play.

Faces sharing a plane flicker (z-fighting), so the kit avoids them: chamfered corners of floors and
roofs are stepped slices tucked under the chamfer wall rather than overlapping turned strips, caps and
bands stand a little proud of what they wrap, and `OfficeMap` gives the tops and bottoms of turned
boxes world-space UVs, so where prisms and rings overlap themselves they draw identical pixels.
The powered Cargo Yard contains three staggered arc-grid floor traps. Once Reactor power is restored,
they warn for 1.5 seconds, discharge for one second, and repeat every eight seconds during active waves.
Each discharge deals 25 damage to survivors and 40 to infected inside the marked floor area.

## Combat-layout revision

The room graph and thirteen gate IDs are retained. The six drone modifications are sold in the Workshop menu at every Workshop rather than on wall stations, so only the Observatory's Overcharger remains a `u` station. Cargo now has a Workshop, giving the eastern late-game branch the same upgrade access as the Biodome. Six low cover islands improve routes through the Hub, Labs, Biodome and Cargo. Optional anchors are redistributed away from upgrade prompts and breach points, including the recovery pickup and Reactor discharge. The containment device sits farther inside the Labs, while extraction has a dedicated east-side boarding zone distinct from the basic refill console. Main mission machinery has visible low-poly equipment housings, colour-coded floor interfaces, and sector route/utility markings. Unity adds the threshold strips and arrows from door bounds in `OfficeMap.BuildRouteLights`. The Hub turn signs use the walls at z = -19. The Engineering repair cradle in `StationMachine.BuildRepairJig` fits the shell at (-29, 1, -48.5) and uses the existing bench collider. Keep those placements in sync when moving the corridor walls or workbench. The room geometry, gate prices, quest IDs and power rules otherwise remain unchanged. Revised ambient light and lower fog density improve sightlines in dark areas without removing their emergency lighting. Objective markers use calmer motion and a smaller extraction beacon. Generator checks also enforce 3.5 m separation between optional anchors and same-deck spawn or upgrade positions.

## Phase 12C navigation pass

Lower tunnel floors now have distinct Engineering/Crew illuminated inlays and distance ticks. The inlays are non-colliding and do not change the traversable geometry. The traversal validator only marks cells actually supported by the floor footprint, instead of treating its radius-expanded broad phase as floor. Runtime infected spawn selection requires the authored deck and excludes occupied fallback and arena points. The grid remains an approximation of Unity's baked NavMesh; rendered and runtime traversal verification is still required.

## Arena cover pass

`_arena_cover` adds two low cover islands on the Hub floor (east side, clear of the gates, stairs,
one-way drop and launch-pad arcs) and three in the Vault pit, kept off the ring at 8 m where the quest
boss's energy nodes spawn (`InfectedRules.EnergyNodeRadius`). The Landing Bay's two side infected
entrances moved south, from about 6 m to about 10–11 m from the squad spawns, so wave 1 no longer
appears beside the squad (the west one is offset to keep 3.5 m from archive 0).

## Interior art pass

`_dress_walls` (run after `art_pass.layout()`) dresses every long inner wall face recorded by
`_wall` with a non-colliding `{area}_panel` wainscot and trim rail, framed pilasters every 3.6 m, and
on faces at least 4.5 m tall a backed area-coloured light band. A pilaster is skipped where a box,
door or sign sits within 0.7 m of the wall, so dressing never covers doorways, stations or signage;
a blocked pilaster first shifts up to 0.9 m along the wall, and the end pilasters frame corners and
jambs. `validate.py` rejects stations other than the Overcharger and quest calibration points.
`kit.stairs` adds risers and side stringers to every flight. `_sign_boards` puts backing boards (and
posts where free-standing) behind signs that floated on open space; "07 / CARGO SERVICE" now faces
into the map. The Labs cover island moved north off the tunnel 10 stair exit, and the Biodome planter
labels are numbered HYDRO 01–05.

## Files

- `generate.py`: materials, door costs, the output and top-down preview.
- `facility.py`: the ten named areas on three levels, boundaries, gates, landmarks and objectives.
- `art_pass.py`: collision-free industrial art layer: directional bulkheads, individual machine finishes, mission hardware, sector panels, cargo detailing and the 7 m boarding perimeter (clipped to the usable hangar).
- `kit.py`: boxes (optionally turned about y), n-sided prisms and rings, stairs, posted decks,
  railings, pipes, I-beams, columns, stripes and floor arrows; the lists everything goes into.
- `props.py`: crates, consoles, server racks, lockers, lab tables, energy cells, containment tanks,
  drone shells, charging racks, arms, warning panels, vents and debris.
- `validate.py`: the checks (below).
- `thumbnail.py`: renders the map view to `view.png` and the menu/pause thumbnail
  (`Assets/Resources/MapThumbnails/7.png`, the scene's build index). Needs Pillow.

## Phase 6G traversal pass

With the current movement (2.6 m jump plus the 0.3 m step, air dashes, slide jumps and Overdrive),
`generate.py --movement` found one way out of the facility: from the Cargo Yard's 5.4 m container stacks
a jump and air dash cleared the yard's 6 m walls, onto the roofs and the regolith, where nothing led
back. Invisible colliders now carry the yard's walls and fences to 10 m (`CARGO_FENCE`). The launch pads
fell about a metre short under the air drag, and from the back of the trigger caught the far railing; they
are aimed now (above). The Reactor pit, where the three cooling terminals are worked under attack, had
only its two corner stairs: two coolant blocks in its north-east corner (1.3 m and 2.6 m) and a gap in
the railing above make a jump-up service exit that the infected's navigation can't use. No jump or air
dash reaches a section behind a shut door, and no dead end was found. Infected navigation needed no
change: a door's collider goes when it opens and the host rebuilds the navigation tiles it covered.

## Lines in the map file

On top of the Office map format (see `Core/OfficeMapData`), which Containment 09 extends:

- `b ...` takes an optional yaw (degrees about y) after its flags: a turned box. A turned box with a
  collider gets its own turned `BoxCollider`.
- A material kind `pulse` is a glow that breathes slowly (`OfficeMap.Update`): the reactor core and
  restored power.
- `g size`: merge meshes in squares this big (72: one per quadrant of the ±70 m map, about 230 draw groups; 48 gave a 4 × 4 grid and about 460).

Outbreak lines:

- `d id cost effect material x y z sx sy sz NAME`: a door block. Effects are `route`, `powered`, `vault`
  (sold once the main quest unseals it) and `boss` (older maps may use `power`). Blocks with the same id open together.
- `v id state material x y z sx sy sz [yaw]`: detail that follows door `id`, with no collider:
  `closed` (shown while locked), `open` (shown once open) or `leaf` (moves with the door block it
  touches).
- `e x y z door`: an infected spawn, used once `door` is open (0 means open from the start).
- `w x y z`: a Workshop terminal.
- `q x y z`: a Reactor cooling-terminal interaction point.
- `r x y z`: the Reactor console interaction point.
- `n x y z`: the free weapon-energy refill station.
- `j x y z vx vy vz lx ly lz`: a launch pad at `x y z`, with launch velocity `vx vy vz` and landing
  point `lx ly lz`. The game uses `vy` and aims the horizontal speed at the landing from where the
  player stands (`vx vz` is the pad centre's, for reference).
- `t x y z sx sy sz phase [paid]`: a power-gated arc trap volume and its phase offset in simulation
  ticks. With `paid` it only discharges once a survivor pays Scrap to activate it.
- `u kind x y z ex ey ez`: an Outbreak machine (`CoopMod` value: the Weapon Overcharger; the format
  also allows a modification station, which Containment 09 no longer places), used from `x y z`, with its emblem spinning at `ex ey ez`. Its colour is the
  material `station_<kind>`.
- `a x y z`: where Patient Zero lands.
- `o kind x y z`: a main-quest location (`QuestRules`): `log`, `device`, `decode` or
  `extract` (`calibrate`, from older versions, is ignored), standing at `x y z`. OfficeMap floats a holographic marker over each.
- `z name x0 x1 y0 y1 z0 z1 ar ag ab fr fg fb density sound dark`: an atmosphere zone. Ambient
  light, fog colour and density and an ambience loop (`GameSfx.Ambience(sound)`) for an area; `dark`
  1 runs it dim and emergency-red until Reactor power is restored. The smallest zone round the
  camera wins. Moods are in generate.py's `ATMOSPHERE`, rectangles in facility.py's `ZONES`.
- `k id motion power px py pz ax ay az speed amount phase`: a kinetic group. `spin` (speed turns a
  second), `swing` (amount degrees each way) about the axis through the pivot, or `bob` (amount
  metres along it); `always`, `powered` (still until power, then spins up) or `faulty` (twitches
  until power). Made with `kit.kinetic(...)`.
- `x id material x y z sx sy sz [yaw]`: a box moving with kinetic group `id` (no collider, no
  shadow).

Door-detail ids -10, -11 and -12 are the infection's growths (`props.growth`), shown ("open") from
infection stage 1, 2 and 3 (waves 5, 10 and 15).

`OfficeMap` builds the doors, door detail, spawn markers and launch-pad triggers, and the kinetic
groups and `ContainmentAtmosphere` (cosmetic and local: zone moods, motion, ambience, the PA). `Player.Move`
applies pad launches (aimed from the body's predicted position) during predicted and host simulation; the pad's per-player latch is networked
so resimulation cannot retrigger it.
Trap phases are derived from Fusion ticks on every peer; only the host applies their damage.

## Changing the map

1. Edit `facility.py`. Units are metres: x runs west to east, z south to north, y up. The footprint
   is 140 × 120 m.
2. Run it from the repository root (Python 3, standard library only):
   ```bash
   python3 Tools/ContainmentMap/generate.py --preview [--movement]
   python3 Tools/ContainmentMap/thumbnail.py
   ```
   It writes `Containment 09.txt` and redraws `preview.png`. It reports a problem if:
   - a spawn, Workshop, cooling terminal, quest location or arena point stands on nothing, is blocked or is outside the map;
   - a sign can't fit the width it's given without going below 0.12 m;
   - an infected spawn is in the Hub, or a door opens no spawns;
   - a material is unknown or a box sticks out of the map;
   - walking on a 0.25 m grid with the player's size and 0.3 m step, from the Landing Bay, can't
     reach the open spawns, Hub balconies or newly opened sections through the planned progression;
   - a tunnel (10 or 11) is reachable with every other door open but its own; each jump pad and
     landing point is reachable through normal map routes;
   - each arc trap stands clear and is reachable only after the powered Cargo Yard door opens;
   - either early branch cannot reach the Hub through its gate, or the Hub is reachable without one;
   - in any order the doors can be opened in (route doors once walked to, powered doors once the
     Reactor's terminals and console can be, the Vault once the operation's locations can be; about
     870 states, on the graph of walking areas between doors), something an open door has opened,
     an infected spawn above all, can't be walked to from the Landing Bay, or a door can never open.
     It also lists, without failing, the doors whose sections can be walked to another way first
     (Engineering and Crew Quarters through the Hub, the Labs through tunnel 10, the Biodome and
     Observatory over the skybridges): their infected spawns wait for their own door;
   - a launch pad's aimed flight, from the trigger's edges and with any gun's air cap, touches a
     railing or ceiling or misses its landing by over 1.5 m.

   `--movement` (about a minute and a half more) also jumps, at speeds up to a slide jump with an air dash, in 16
   directions from every edge of the walkable area, with no doors open, every route door but the Vault,
   and all of them. It reports a jump that leaves the facility or lands on a roof, one that reaches
   something behind a shut door, and any area of 40 or more cells that no walk, jump or drop leads back
   from. Air drag and air steering are left out, so it errs towards finding too much.
3. `ContainmentMapTests` (EditMode) checks the generated file.

The grid walk is a rough stand-in for Unity's navigation mesh: actual movement, the bots' and
infected's paths, the boss in the arena and how the rooms look still need a play test in Unity.
