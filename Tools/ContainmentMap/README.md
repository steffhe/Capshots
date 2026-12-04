# Containment 09 map generator

Containment 09 is the dedicated Outbreak map: a lunar survival facility rebuilt as a 140 × 120 m
greybox in the resized Containment scene. It keeps the Moon look (`MapLook`, `MoonSurface`) and
uses the existing host-authoritative Outbreak doors and Reactor objective.

![Top-down: squad spawns blue, infected spawns orange (dark: behind a door), Workshop mint, boss pad pink](preview.png)

## Layout

| Area | Where | Access and landmarks |
| --- | --- | --- |
| Landing Bay | South centre | Start area with shuttle wreckage, free weapon-energy refill console and cover. |
| Engineering Workshop | South-west | Door 1 (300 Scrap); upgrade terminal, lab bench and robotic arm. |
| Crew Quarters | South-east | Door 2 (300 Scrap); lockers, medical storage and upgrade terminal. |
| Central Hub | Centre | Door 3 (400 Scrap) from either early branch; octagonal console, hologram, raised catwalks, jump pads and a crawl tunnel. |
| Research Laboratories | West centre | Door 4 (600 Scrap) from the Hub and door 10 (400 Scrap) from Engineering; specimen tanks, bench and upgrade terminal. |
| Reactor Core | East centre | Door 5 (600 Scrap) from the Hub and door 11 (400 Scrap) from Crew Quarters; catwalk, three cooling terminals and defended power console. |
| Biodome | North-west | Door 6 (750 Scrap, power required) from Research and door 8 (900 Scrap) to the Observatory; central greenhouse feature, perimeter walk and workshop terminal. |
| External Cargo Yard | North-east | Door 7 (750 Scrap, power required) from the Reactor and door 13 (900 Scrap) to the Observatory; cargo stacks and marked machinery. |
| Observatory | North centre | Door 12 (300 Scrap, power required) from the Hub; decorative overcharger console and the stair to the Vault. |
| Containment Vault | Upper level | Door 9 opens for the first boss wave; Patient Zero's pad and containment-breach landmarks. |

Doors 1–8 and 10–13 are team-funded routes. The two Hub entrance gates share door 3, so buying the
Hub opens both; the Observatory's two side gates are separate purchases. Shortcuts 10–12 require
power. Prices are provisional. A solo Normal run earns approximately 310 Scrap through wave 3 and
770 through wave 5 from kills alone, assuming each enemy is credited without capshots or other bonuses;
actual play, upgrade spending and squad-size scaling need balancing. The Vault occupies the upper level (floor at y=8 m). Its boss door
is event-opened rather than sold, so Patient Zero's existing wave behavior is preserved. The
generated floor is bounded at x=±70 m and z=±60 m; the scene boundary walls and floor match it.

The outer walls are 6 m high, the upper Vault walls reach y=14 m, and the Observatory stair rises
to the Vault. The Hub has linked catwalks and stairs, two deterministic jump pads across the upper
catwalk gap, marked one-way drops, and a 1.75 m-clearance maintenance tunnel below the Hub floor.
The tunnel is reachable only after entering the Hub and requires crouching; it does not bypass a
progression gate. The Reactor catwalk is 2.5 m high. Decorative panels have no collider; floors,
barriers, doors, stairs, catwalks and selected machinery do.
The powered Cargo Yard contains three staggered arc-grid floor traps. Once Reactor power is restored,
they warn for 1.5 seconds, discharge for one second, and repeat every eight seconds during active waves.
Each discharge deals 25 damage to survivors and 40 to infected inside the marked floor area.

## Files

- `generate.py`: materials, door costs, the output and top-down preview.
- `facility.py`: the ten named areas, boundaries, gates, landmarks and objectives.
- `kit.py`: boxes (optionally turned about y), n-sided prisms and rings, stairs, posted decks,
  railings, pipes, I-beams, columns, stripes and floor arrows; the lists everything goes into.
- `props.py`: crates, consoles, server racks, lockers, lab tables, energy cells, containment tanks,
  drone shells, charging racks, arms, warning panels, vents and debris.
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

- `d id cost effect material x y z sx sy sz NAME`: a door block. Effects are `route`, `powered` and `boss`
  (older maps may use `power`). Blocks with the same id open together.
- `v id state material x y z sx sy sz [yaw]`: detail that follows door `id`, with no collider:
  `closed` (shown while locked), `open` (shown once open) or `leaf` (moves with the door block it
  touches).
- `e x y z door`: an infected spawn, used once `door` is open (0 means open from the start).
- `w x y z`: a Workshop terminal.
- `q x y z`: a Reactor cooling-terminal interaction point.
- `r x y z`: the Reactor console interaction point.
- `n x y z`: the free weapon-energy refill station.
- `j x y z vx vy vz lx ly lz`: a launch pad at `x y z`, with deterministic launch velocity `vx vy vz`
  and expected landing point `lx ly lz`.
- `t x y z sx sy sz phase`: a power-gated arc trap volume and its phase offset in simulation ticks.
- `a x y z`: where Patient Zero lands.

`OfficeMap` builds the doors, door detail, spawn markers and launch-pad triggers. `Player.Move`
applies pad impulses during predicted and host simulation; the pad's per-player latch is networked
so resimulation cannot retrigger it.
Trap phases are derived from Fusion ticks on every peer; only the host applies their damage.

## Changing the map

1. Edit `facility.py`. Units are metres: x runs west to east, z south to north, y up. The footprint
   is 140 × 120 m.
2. Run it from the repository root (Python 3, standard library only):
   ```bash
   python3 Tools/ContainmentMap/generate.py --preview
   python3 Tools/ContainmentMap/thumbnail.py
   ```
   It writes `Containment 09.txt` and redraws `preview.png`. It reports a problem if:
   - a spawn, Workshop, cooling terminal or arena point stands on nothing, is blocked or is outside the map;
   - an infected spawn is in the Hub, or a door opens no spawns;
   - a material is unknown or a box sticks out of the map;
   - walking on a 0.25 m grid with the player's size and 0.3 m step, from the Landing Bay, can't
     reach the open spawns, Hub catwalks or newly opened sections through the planned progression;
   - the tunnel is reachable with crouch clearance after the Hub opens, and each jump pad and
     landing point is reachable through normal map routes;
   - each arc trap stands clear and is reachable only after the powered Cargo Yard door opens;
   - either early branch cannot reach the Hub through its gate, or the Hub is reachable without one.
3. `ContainmentMapTests` (EditMode) checks the generated file.

The grid walk is a rough stand-in for Unity's navigation mesh: actual movement, the bots' and
infected's paths, the boss in the arena and how the rooms look still need a play test in Unity.
