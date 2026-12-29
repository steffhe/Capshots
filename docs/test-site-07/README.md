# Test Site 07

A compact three-lane map for 6v6: a 1950s desert town built as a nuclear test site, in flat-shaded
muted low-poly in the shared [map palette](../gameplay/maps.md#map-style). 120 x 90 m, one Unity unit per metre (x west to east, z south to north).

![Top-down overview: team A spawns at the bottom (blue), team B at the top (red), free-for-all lane spawns in grey, capture points A, B and C in yellow](overview.png)

![The map from behind team A's spawn](hero.png)

## Layout

| Area | Where (x, z) | What's there |
| --- | --- | --- |
| Team A spawn | 35-85, 3-14 | Visitor car park, 12 spawn points. Screened by two cottages and the welcome sign, with five ways out |
| Team B spawn | 35-85, 76-87 | The same, turned round |
| West lane | 0-36 | Backyards with picket fences, sheds, trees and a laundry line; the **Atomic Diner** (12-34, 33-51); the garden path down its west side; the civil defence depot behind it |
| Central lane | 37-83 | Two streets crossing the map (z 26-33 and 57-64) with parked cars, a camper and a bakery van; the **courtyard** (39-81, 35-55) with the test tower in the middle |
| East lane | 84-120 | Garage and service yard with transformers and a water tank; the **radio workshop** (86-108, 39-57); the service alley; utility yards |

The south half (team A's spawn up to the middle of the courtyard) is placed, then placed again
turned 180 degrees about the centre for team B, so both teams get the same cover at the same
distances. Turned round, a garden yard becomes a utility yard (picket fence to chain link, shed to
pump house), so the west lane stays gardens and the east lane stays industrial.

Three ways to rotate between lanes without going back to spawn: the two streets and the courtyard
(entrances on all four sides). The diner and the workshop each open onto the courtyard and the
streets.

**Buildings**

- **Diner** (one storey): dining room with booths, tables and a jukebox; a serving counter; the
  kitchen behind a wall with two doors and a serving hatch. Front double door, rear kitchen door,
  side doors to the courtyard and the alley, and windows on every side you can jump through (sill
  0.9 m, opening 2.4 m).
- **Radio workshop** (two storeys): workshop floor with benches and racks, a storage room, doors
  on all four sides, and a stair along the south wall. A 2 m landing (local x 19.7–21.7)
  gives room to turn north at the painted arrows. The route installer also fills the gap in older prefabs. Upstairs, the radio control room, glazed all
  round (shots go through the glass both ways, players don't), with a door to a balcony and an
  outside stair down into the alley. So the high ground has two ways up and can always be shot back at. Both stairs have invisible 1 m side-rail colliders along their visual rails (added at load by `TestSiteRoutes`), so you can't step off the side.
- **Garage / civil defence depot**: through-routes with a wide door, a back door and a side door.
- **Courtyard**: planter walls and low walls round the edge, a kiosk, blast walls and sandbags
  inside, and the test tower over point B (walk under it between the legs). Two jump pads, one on each team's side of the courtyard (placed at load on the first clear floor round the tower whose launches all land, `OutbreakLaunchPad.FlightClear`, or failing that on the first clear floor; the north one turned half round from the south one), launch you 24 m/s up onto the shot cab's deck (10.95 m), landing 2.9 m out from the tower's middle on the side of the deck facing the pad. The deck has no cover besides the cab and only its top rail is solid (posts and the gap under it stay open to shots), so you jump the rail to drop off; bots do too. Point B can't be captured from the deck (Domination counts 4 m up at most), and a Golden Cap carrier can't use the pads. Bots use them (a nav link up each pad and one back down). Built at load by `TestSiteRoutes`.

## Survey routes

- The four 1.75 m survey stands flank the courtyard. Approach from either street, take the six steps, sprint past the double arrows, jump at the yellow line and dash toward the opposite stand. The open gap is 12.5 m, and each stand is 6.25 m long to catch a dash straight after take-off. Ground bypasses remain on either side. Two waist-high returns extend the blast walls near B.
- The two outer trailers have a locker step with white climb chevrons. On the service alley side, jump from the trailer roof toward the marked gap in the radio balcony rail. Both original stairs remain. White marks identify the yard gates and courtyard approaches.
- `TestSiteRoutes.Install` uses the map kit materials. The scene builder and build processor include the route group. The manager installs it on scene load if missing, before navigation. Validation and preview use the same geometry. Rebuild the map from the kit to replace a previously saved route group.

## Gameplay checks

Run **Capshots > Test Site 07 > Validate** to write `Temp/TestSite07/validation.txt`. The report checks scene references, bounds, spawn clearance, matching floor heights, walking routes, lane rotations and sightlines at standing, intermediate and apex eye heights.

The report checks front and side access, stair treads, both ground bypasses and acceleration from rest on each deck. For each equipped form at unaimed speed it sweeps both directions on the two crossings with a dash one tick after jumping, and the walking jump from the trailer to the radio balcony. Landings must touch the intended collider. Playtest with slower forms, at different approach speeds and with bots contesting B. Check sightlines from the balcony and the ground entrances to the workshop.

Traversal reads the Player prefab and project gravity. At 40 Hz, takeoff at 10.4 m/s with gravity of −20 m/s² gives a peak rise of 2.575 m before controller step handling. Walking, sprinting and slide entries are sampled with and without a single directional burst. Each candidate needs a connected takeoff or a previously reached top, a clear standing capsule sweep and a supported landing. The report traces candidate routes above 3 m outside the allowed workshop area and flags exterior tops.

These are sampled routes with assumed entry speed. Reproduce flagged routes in play mode to check runway length, steering and controller contact. A clean scan cannot exclude every launch angle, crouched path, boost or collision-assisted shortcut.

## How it fits the game

- **Scene:** `Assets/Scenes/Test Site 07.unity`, made from the Prototype scene, so it keeps the same
  networked Manager, HUD canvas, event system and map camera. Build scene 5, and in the menu's map list.
- **Spawning:** the game's own spawn picker (farthest from enemies, out of their sight). Spawn points
  carry a new `SpawnSide`: in team modes a team prefers its own side (`Manager.ownSideSpawnBonus`,
  25 m), and the six lane spawns are free for all only. Maps without `SpawnSide` aren't affected.
- **Objectives:** A (27, 43, inside the diner), B (60, 45, under the tower) and C (93, 47, inside
  the workshop) are `ObjectiveMarker` transforms (label and 4 m radius), the capture points of
  Domination (see [match-and-modes](../gameplay/match-and-modes.md)).
- **Boundary:** four invisible walls shown as force fields (`BoundaryField`), like the other outdoor maps.
- **Sectors:** each lane has a colour and number so a screenshot shows where it was taken: 1 Gardens (west, green), 2 Test Range (centre, amber), 3 Signals (east, violet). Numbered sector pylons at spawn exits and courtyard corners (kept 3 m from the town's signs), lane bands and painted numbers on the streets, spawn exit chevrons, and rooftop boards with number and name on the diner and workshop. Built at load by `MapArtPass.TestSite.cs` (cosmetic, no colliders, one batch; pylons nudge or skip when a prop is in the way), so **Build Everything** leaves it alone. Placement unverified in play.
- **Environment detail:** built at load by `MapArtPass.TestSiteDetail.cs` (cosmetic, no colliders, so collision, bots and the layout are unchanged; **Build Everything** leaves it alone). Streets get curb faces and lips, gutters, storm drains, manholes, stop bars, lane arrows, asphalt patches, cracks and oil stains; pavements and the courtyard get expansion joints and stains; grass and sand get colour patches, tufts and pebbles. Depth comes from contact shading: darker bands of each surface's own colour round buildings, walls, cover and vehicles and under trees. Buildings get a darker plinth, drip caps and sill shadows on windows, parapet coping and roof shading, vents, hatches, skylights, downpipes and glowing lamps over the doors; cottages get gutters, downpipes and porch lamps. The test tower gets collars, base plates, hazard bands, deck joists and edge stripes, cab windows, a conduit and red warning lamps. Each tree gets seeded extra canopy lumps and tints. Inside: the diner's menu board, clock, pendant lamps, condiments, register and kitchen hoods; pegboards, posters and strip lights in the workshop, garage and depot (wall items only where a raycast finds the wall clear). Outside the fence: mounds, scrub, rocks, cacti, Joshua trees, varied trees, access tracks, bunkers, a radar dish, highway billboards and low hills. Ground pieces are placed on the flat surface blocks found at load and skip markings and the sector paint. Merged into one mesh per colour (an estimated 100 or so extra draw calls; ground and building pieces receive shadows, none cast them). Placement unverified in play.
- **Launch complex:** a rocket, gantry and pad on the eastern flats, built at load by `LaunchSite` (not by the kit, so **Build Everything** leaves it alone). See [map style](../gameplay/maps.md#map-style).
- **Bots:** they build their navigation from the colliders when a match starts, as on every map.

## Art and performance

- Flat colours only (no textures except the diner's checker floor): about 35 shared URP Lit
  materials with GPU instancing, in `Assets/Prefabs/Test Site 07/Materials`. Their colours are
  set in `Kit.cs` from the map palette; `python3 Tools/MapPalette/apply.py` copies them into the saved materials.
- Every prefab's visual parts are merged into one mesh with one sub-mesh per material; collision is
  separate, as primitive box colliders on child objects. Everything static is marked for static
  batching, lightmapping and occlusion. About 1,900 objects, 81,000 triangles. Static batching is on for
  WebGL too; small props (under 1.2 m) cast no shadows (`MapShadows`).
- Reused from the SimplePoly Town Pack: the dumpster, electrical panel and AC unit.
- Lighting: one real-time sun (mixed: baked bounce light, real-time shadows), trilight ambient,
  light fog, a light probe grid. The lighting settings (`Test Site 07 Lighting`) are ready for a
  bake, but nothing is baked yet, like Prototype and Downtown.

## Changing the map

Everything is generated by the editor scripts in `Assets/Editor/TestSite07`:

| File | What it makes |
| --- | --- |
| `Kit.cs` | Materials, flat-shaded shapes, and the prefab builder |
| `Props.cs` | Wall modules (wall, window, glazed window, door, corner, fascia) for each building style, and the props |
| `Buildings.cs` | Diner, radio workshop, garage, depot, roadside signs |
| `Layout.cs` | Where everything goes |
| `Builder.cs` | `Build Kit`, `Build Scene`, `Register In Build And Menu`, `Build Everything` |
| `Validator.cs` | `Validate` and `Capture Views` (pictures in `Temp/TestSite07`) |

Edit, run **Capshots > Test Site 07 > Build Everything**, then **Validate**. Assets are updated in
place, so their GUIDs and the references to them hold; a scene rebuild only replaces the scene's
`Map` object.
