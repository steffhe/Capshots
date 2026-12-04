# Containment 09 map generator

Containment 09 is the dedicated Outbreak map: a lunar research facility, locked down after its
experimental drones were corrupted, in a 3 × 3 grid of sections round a central Hub. It has the same
80 m square as Prototype, so it reuses that scene's boundary walls and Moon look (`MapLook`,
`MoonSurface`).

![The map view: from outside the south-west corner, across the Hub to the reactor and hangar](view.png)

![Top-down: squad spawns blue, infected spawns orange (dark: behind a door), Workshop mint, boss pad pink](preview.png)

## Layout

| Section | Where | Access | Landmark and what's there |
| --- | --- | --- | --- |
| Command Hub | middle | open, squad spawns | Octagonal command console with a hologram of the nine sections (locked ones red), a truss ring overhead, four low barrier clusters, floor lines and arrows to every section, status panels |
| Workshop | south | open | The upgrade machine: calibration cradle, two articulated arms, the UPGRADES screen and terminal, a marked floor ring, conduits, the four gun forms on display, benches and tool lockers |
| Containment A | west | open | Experimental labs: three containment tanks (SUBJECT 002 broken), pipes between their crowns, a ceiling arm, an observation window, medical consoles, specimen lockers |
| Containment B | east | open | Robotics lab: a test cage with a giant damaged drone, portal frames, a diagnostic station, arms over benches with half-built shells, charging racks |
| Cell Block A | south-west | open | Quarantine storage: five numbered cells (C-02 and C-04 broken out), an observation platform 2.5 m up with stairs at both ends and a drop gap, storage, a toppled barrier |
| Cell Block B | south-east | open | Drone assembly: a production line with two press stations (walk round either side), a maintenance deck 2.5 m up with stairs at both ends, charging racks, crates |
| Reactor | north-east | scrap door from Containment B (250) | The reactor: layered octagonal housing, glowing energy chamber with ribs and rings, crown; four cooling pipes, two heat exchangers; an L of catwalk 2.5 m up (walkable under) with stairs at both ends and drop gaps |
| Research | north-west | scrap door from Containment A (350); restores power: upgrades 20% cheaper | The generator: two coils and a core, dark until power is restored, then glowing with ceiling conduits lit; server banks, an observation office deck with two stairs, lab benches |
| Extraction | north | blast doors from the Hub, Research and the Reactor; open when the first boss wave starts | Shuttle hangar, open to the sky: the landing pad where Patient Zero comes down, four pillars, the hangar door, a gantry crane, landing lights |

The south half is a loop (Hub, labs, cell blocks, Workshop) from the start. Opening the Reactor and
Research, and then Extraction, adds the north loop. Every open section has infected entrances (bays
built into the walls: broken containment chambers, maintenance hatches, drone docks, airlocks, cargo
openings; or a broken cell, a deck-level cargo opening, the tunnel under the reactor catwalk), and
the Hub has none, so there is no permanently safe spot. Every section has at least two ways in once
everything is open.

Heights: steps at most 0.25 m, low cover 1.1 m, decks 2.5 m (posted decks leave 2.3 m under them),
openings and doors 4.5 m with a lintel above (where the signs go), walls 6 m. Openings are 5 m
wide (6 m into the Hub's north and south). Decorative detail has no collider; colliders are kept to
walls, cover, machinery bodies, stairs, decks and railings (invisible).

## Files

- `generate.py`: materials, the build order, the output and the top-down preview.
- `kit.py`: boxes (optionally turned about y), n-sided prisms and rings, stairs, posted decks,
  railings, pipes, I-beams, columns, stripes and floor arrows; the lists everything goes into.
- `architecture.py`: the shell. Panelled walls (skirting, accent band, light strip, pilasters, cap),
  framed openings with signs naming the section beyond, the door blocks with their moving leaves
  and status lights, ceiling bands round each section, floor fields, thresholds.
- `props.py`: crates, consoles, server racks, lockers, lab tables, energy cells, containment tanks,
  drone shells, charging racks, arms, warning panels, vents, debris, and `bay` (an infected
  entrance with its spawn point).
- `rooms.py`: the nine sections.
- `validate.py`: the checks (below).
- `thumbnail.py`: renders the map view to `view.png` and the menu/pause thumbnail
  (`Assets/Resources/MapThumbnails/7.png`, the scene's build index). Needs Pillow.

## Lines in the map file

On top of the Office map format (see `Core/OfficeMapData`), which Containment 09 extends:

- `b ...` takes an optional yaw (degrees about y) after its flags: a turned box. A turned box with a
  collider gets its own turned `BoxCollider`.
- A material kind `pulse` is a glow that breathes slowly (`OfficeMap.Update`): the reactor core and
  restored power.
- `g size`: merge meshes in squares this big (48: one per quadrant, about 150 draw groups).

Outbreak lines:

- `d id cost effect material x y z sx sy sz NAME`: a door block. Effects are `route`, `power` and
  `boss`. Blocks with the same id open together.
- `v id state material x y z sx sy sz [yaw]`: detail that follows door `id`, with no collider:
  `closed` (shown while locked), `open` (shown once open) or `leaf` (moves with the door block it
  touches).
- `e x y z door`: an infected spawn, used once `door` is open (0 means open from the start).
- `w x y z`: a Workshop terminal.
- `a x y z`: where Patient Zero lands.

`OfficeMap` builds the doors, door detail and spawn markers and hands them to the Manager
(`Manager.CoopMap.cs`), which drives everything from the networked `OpenDoors`.

## Changing the map

1. Edit `rooms.py` (or the shell in `architecture.py`). Units are metres: x runs west to east,
   z south to north, y up. Section walls stand at ±13.
2. Run it from the repository root (Python 3, standard library only):
   ```bash
   python3 Tools/ContainmentMap/generate.py --preview
   python3 Tools/ContainmentMap/thumbnail.py
   ```
   It writes `Containment 09.txt` and redraws `preview.png`. It reports a problem if:
   - a spawn, the Workshop or the arena point stands on nothing, is blocked or is outside the map;
   - an infected spawn is in the Hub, or a door opens no spawns;
   - a material is unknown or a box sticks out of the map;
   - walking on a 0.25 m grid with the player's size and 0.3 m step, from the Hub with the doors
     closed, can't reach every open section's spawns and the Workshop, or can reach a locked
     section's spawns; or, with each door opened in turn and all of them, can't reach that door's
     spawns (and the arena).
3. `ContainmentMapTests` (EditMode) checks the generated file.

The grid walk is a rough stand-in for Unity's navigation mesh: actual movement, the bots' and
infected's paths, the boss in the arena and how the rooms look still need a play test in Unity.
