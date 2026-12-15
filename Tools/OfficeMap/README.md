# Office map generator

The Office map is the 3rd floor of an office building, traced from its floor plan. It isn't
modelled in the editor: `Assets/Scenes/Office.unity` holds an `Office` object whose `OfficeMap`
component builds the floor when the scene loads, from the boxes listed in
`Assets/Resources/Maps/Office.txt`.

That file is generated. To change the map:

1. Edit `layout.py`. Rooms, blocks, furniture, spawn points and the map camera are all in floor
   plan pixels (the plan is about 1430 x 1120 px, x to the right, y down; 1 px = 0.08 m).
2. Run the generator from the repository root (Python 3, standard library only):
   ```bash
   python3 Tools/OfficeMap/generate.py --preview
   ```
   It writes `Office.txt`, redraws `preview.png` (a top-down view: spawn points blue, red or white
   by team, capture points as yellow rings) and fails if a spawn point is off the floor, blocked or
   within 6 m of an objective, or an objective can't be walked to. It also walks the floor on a 25 cm grid
   with the player's size and step height and notes any room (or the courtyard, or the garden
   house) nobody can walk into. Doors go on runs with at least 80 cm of corridor in front of them
   (`DOOR_DEPTH`) when a room has one, so every room can be entered today.
3. Optionally bake it in Unity: **Capshots → Bake Office Map** (`Assets/Editor/OfficeMapBaker.cs`).
   It builds the floor's meshes, colliders and signs with the same code that runs at load and saves
   them as a prefab (`Assets/Prefabs/Office Floor/`, with its meshes, materials and textures),
   placed under the `Office` object in `Office.unity`. The scene then loads the floor instead of
   building it, and Unity can bake lighting (Window → Rendering → Lighting → Generate Lighting) and
   occlusion culling (Window → Rendering → Occlusion Culling → Bake) for it.

   The glass panes, spawn points and map camera still come from `Office.txt` at load. A bake
   remembers which `Office.txt` it was made from: after a layout change without baking again, the
   game ignores the old bake and builds the floor at load (with a warning in the console), so it
   can't go out of step. **Capshots → Remove Office Map Bake** goes back to no bake.

## Gameplay

The layout, rooms and room numbers follow the real floor and stay as they are; gameplay changes go
in the corridors and lounges.

- Spawns (`SPAWNS`) carry a team: 0 (blue) in the south wing, 1 (red) in the north and east wings,
  -1 for the few in the middle by walking distance. No two spawns of opposing teams see each other
  at eye height through solid geometry (the garden's glass is see-through, as in game).
- Objectives (`CAP_BASES`, `GOLDEN_CAP`, `POINTS`) stay clear of the spawns. Cap Heist bases are by
  the south print room and where the north and east corridors meet; Golden Cap and Domination B are
  in the courtyard garden, Domination A by the south print room and C in the east lounge. The cap
  anchors are also in `Manager.PreferredCapSites` (metres), so change both together.
- Felt screens and lockers in the south corridor break its long sight lines.

What the generator works out by itself:

- Walls: each side of a room facing a corridor gets a glass wall with the frosted film, facing
  another room a solid partition, and on the outside of the building nothing (the outside wall
  with its windows is there).
- Doors: on the longest corridor-facing side with room to walk in front of it, in the middle (two
  doors on sides over 13 m).
- Geometry: before writing, it runs `Tools/MapCheck` on the boxes (the glass panes take part but
  never move), dropping buried boxes and pushing coplanar faces 9 mm apart, so nothing flickers.
- Furniture: desk clusters that fit each office and keep clear of the doors, a table and chairs
  in meeting rooms, and so on. Corridor furniture is listed in `layout.py`.

## What it looks like

Taken from photos of the real offices:

- Glass walls with thin black frames. Every room but the print rooms has the frosted film: a
  mountain range from about 1 m to 2.6 m with a row of small orange rings below it, clear above and
  below (you see feet and heads). Each room's number or letter is in copper over its door, its name
  on a small plate beside the door.
- Oak floors in the corridors, grey check carpet in the offices, dark carpet in meeting rooms.
- Solid walls are white in offices (and the other rooms) and grey in meeting rooms; a room against
  a closed block (stairs, lift, WC) gets a lining in its own colour. In the corridors the closed
  blocks are half white, half grey. No plants stand in the corridors.
- Lounges with black ring lamps over the sofas, and black wingback chairs on a round rug by
  meeting room K.
- White desks with black legs and grey felt screens.
- The courtyard garden, on the same level as the floor and part of the fight: walled in glass that
  breaks, with doors on all four sides. Gravel, dark paving paths, planted beds with corten edges,
  clipped yews, shrubs and bare young trees, benches, bollard lights, a vent stack and, in the
  middle, the weathered wooden garden house with a glass roof, open at both ends so you can run
  through it. Round it the terracotta facade rises three more floors, with dark window frames,
  louvres and lit rooms.
- The building: terracotta facade on the two floors below and two above, a dark roof with rows of
  solar panels and plant rooms.
- Round it, two floors down, after the satellite view of the real place: the street with red cycle
  lanes along the north side and one along the west, a park with an artificial pitch and the
  stadium beyond the street, the harbour with its marina to the north-west, apartment towers to the
  west, the railway to the east, a park with a playground in the corner of the L, a car park and
  woods to the south. None of it has a collider.
- Brighter than before: the sun (1.1), the ambient light and the exposure (+0.35) in
  `Office.unity`, and the glow of the ceiling panels (`OfficeMap.GlowStrength`), which light the
  rooms once lighting is baked.

## Performance

`OfficeMap` merges the boxes into one mesh per material per 32 m square (far scenery, flagged `f`,
per 160 m square), so there are about 500 meshes rather than one per box, and frustum and occlusion
culling still leave out what's out of sight. The generator flags bottom and top faces that lie
against a floor or the ceiling (`b`, `t`) and the builder leaves them out: about 3,400 faces that
can never be seen. A face is only left out when the floor or ceiling reaches at least 2 cm past it
all round, since where edges meet exactly it fills hairline cracks along the seam; renders with and
without them are identical. The meshes have no tangents (no normal maps).

## Glass

Glass is on the `Glass` layer: players can't walk through it, but shots go through, and it
doesn't hide a spawn point from enemies. The glass walls inside the floor are written as separate
panes (`p` lines, one between each pair of mullions and one above each door). A pane cracks the
first time it's shot and shatters the second time (`OfficeGlass`, with the state kept on the
Manager in `Manager.Glass.cs`). The courtyard's glass walls and the garden house's glass side
break too. The outside windows don't, so nobody can fall out of the building. The frosted film is drawn by the `mountains` texture
(`OfficeMap.Mountains`) with world-position UVs, so its pattern runs on from pane to pane. A map
can have at most 1024 panes (`OfficeMapData.MaxPanes`).
