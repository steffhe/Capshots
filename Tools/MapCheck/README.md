# Map geometry check

`mapgeom.py` checks the box-built maps (the `OfficeMapData` format) for geometry that looks wrong in game, and can fix most of it. Standard library only.

    python3 Tools/MapCheck/mapgeom.py Assets/Resources/Maps/Downtown.txt [--limit N] [--strict]

| Problem | What it means | Fixed by `resolve()` |
| --- | --- | --- |
| `dup` | Two identical drawn boxes | Yes: one is dropped |
| `hidden` | A drawn box entirely inside another, never seen (a face flush with the outer one counts only if it's an underside or looks the same: a flush panel of another colour is meant to show, so it's pushed proud instead) | Yes: dropped, or kept as an invisible collider if only it collides |
| `zfight` | Two drawn faces facing the same way in one plane (under 7.5 mm apart), overlapping, with different looks, where you can see them: they flicker | Yes: the smaller or non-colliding box's face is pushed 8 mm proud (undersides are lifted instead, so nothing grows through a floor) |
| `float` | A drawn box touching nothing (no face within 3 cm of another box or the ground) | No: someone has to decide what holds it up |
| `spawn` | A spawn point inside a collider | No |

Boxes that rest on a floor don't count as flickering underneath, identical untextured surfaces don't count as flickering at all, and boxes fixed to glass panes or next to machines the game builds at load (Outbreak stations, terminals, facility props) aren't reported as floating. `--strict` exits with 1 when any dup, hidden, zfight or spawn problem is left (floats are only reported).

Trims and panels seated into a wall are left alone: their buried part is never seen, and pulling them out would open seams.

Where it's used:

- `Tools/ContainmentMap/generate.py` and `Tools/OfficeMap/generate.py` run `resolve()` on the layout before validating and writing it, so the layout code can place trims flush.
- `Downtown.txt` (written by hand) and `Prototype.txt` were cleaned with it and are checked by the Map Geometry workflow.
