# Containment 09 map generator

Containment 09 is the dedicated Outbreak map: a lunar research facility in a 3 × 3 grid of sections
round a central Hub. It has the same 80 m square as Prototype, so it reuses that scene's boundary
walls and Moon look (`MapLook`, `MoonSurface`).

![Top-down: squad spawns blue, infected spawns orange (dark: behind a door), Workshop mint, boss pad pink](preview.png)

## Layout

| Section | Where | Access | What's there |
| --- | --- | --- | --- |
| Hub | middle | open, squad spawns | Lit command block, four low walls; openings to every side |
| Workshop | south | open | The upgrade terminal (scrap upgrades are bought here), shelving, a low wall at the entrance |
| Containment A / B | west + south-west, east + south-east (mirrored) | open | Sample tanks, cell blocks, a perch 2.5 m up in the far corner |
| Reactor | north-east | scrap door from Containment B (250) | Reactor core, an L-shaped catwalk 2.5 m up with steps at both ends |
| Research | north-west | scrap door from Containment A (350); restores power: upgrades 20% cheaper | Lab benches, the generator, an office deck 2.5 m up |
| Extraction | north | blast doors from the Hub, Research and Reactor; open when the first boss wave starts | Boss arena: four pillars and the landing pad where Patient Zero comes in |

The south half is a loop (Hub, wings, annexes, Workshop) from the start. Opening the Reactor and
Research, and then Extraction, adds the north loop. Every open section has infected spawns, and the
Hub has none, so there is no permanently safe spot.

Heights: steps at most 0.25 m, low walls 1.2 m, decks 2.5 m, openings and doors 4.5 m with a
lintel above (where the signs are), walls 6 m.

## Outbreak lines

On top of the Office map format (see `Core/OfficeMapData`):

- `d id cost effect material x y z sx sy sz NAME`: a door block. Effects are `route`, `power` and `boss`. Boxes with the same id open together.
- `e x y z door`: an infected spawn, used once `door` is open (0 means open from the start).
- `w x y z`: a Workshop terminal.
- `a x y z`: where Patient Zero lands.

`OfficeMap` builds the doors and spawn markers and hands them to the Manager (`Manager.CoopMap.cs`).

## Changing the map

1. Edit `layout()` in `generate.py`. Units are metres: x runs west to east, z south to north, y up.
2. Run it from the repository root (Python 3, standard library only):
   ```bash
   python3 Tools/ContainmentMap/generate.py --preview
   ```
   It writes `Containment 09.txt` and redraws `preview.png`. It fails if any of these stands on nothing, is blocked or is outside the map:
   - a spawn,
   - the Workshop,
   - the arena point.
3. `ContainmentMapTests` (EditMode) checks the generated file.
