using System.Collections.Generic;
using TMPro;
using UnityEngine;

// Orbit's central command structure (the StarterAssets Structure_Prefab in the Environment prefab):
// a two-storey block whose deck is 7.38 m up, reached by the big stair on its north-east side, with a
// roof block on top at 11.07 m. Two parts:
// - The jump pads (gameplay, built with the maintenance routes in Manager.Awake on every peer, before
//   navigation): one per team on the ground, west of the structure for team 0 (south-west) and north
//   of it for team 1 (north-east), each found by a search for clear ground with a clear flight and
//   throwing a pilot onto the roof block's edge facing it. The roof has no cover and you can drop off
//   anywhere. Domination B and the middle Golden Cap site stand on the ground under the deck, so
//   neither can be played from up there. Bots get a link up and one back down (BotNavigation.Links);
//   a Golden Cap carrier can't use them (Player).
// - The visual pass (cosmetic, from Dress in MapLook): white thin walls and shell (its solid faces, found by raycasts, get
//   big framed panels, vents, light channels and hatches), blocks dressed like the cargo modules, dark steel
//   floors and the stairs against it, panel seams, grooves, kick plates, copings and hatches on the walls, cyan light
//   bars and trims on the tall walls and floor edges over amber hazard bands, ceiling lamps under the
//   decks, deck plate seams, "ORBITAL COMMAND" lettering on the south and east faces, a comms mast,
//   and a landing ring with beacons on the roof block. Read from the structure's own renderers, so
//   it follows the scene. A few merged renderers and two text labels.
public partial class OrbitalPlatform
{
    // The roof block's middle (world x/z) and top. Each pad is found by a search round it, on its
    // team's side, nearest the preferred bearing first and at most 40 degrees off it: west for team 0
    // (south-west), north for team 1 (north-east), at least 12 m apart. A spot must be clear ground,
    // and the flights to its landing (1.6 m in from where its line meets the roof edge, so the bots'
    // drop link 2 m back goes off the edge) must miss everything (OutbreakLaunchPad.FlightClear).
    private static readonly Vector2 RoofMiddle = new Vector2(8.77f, 16.84f);
    private const float RoofTop = 11.07f;
    private const float CentrePadSpeed = 23f;

    private void BuildCentrePad(int layer)
    {
        Physics.SyncTransforms();
        bool Roof(Vector2 at, out float top)
        {
            top = 0f;
            if (!Physics.Raycast(new Vector3(at.x, RoofTop + 3f, at.y), Vector3.down, out RaycastHit hit, 4f, ~0, QueryTriggerInteraction.Ignore) ||
                Mathf.Abs(hit.point.y - RoofTop) > .4f)
                return false;
            top = hit.point.y;
            return true;
        }
        // Pads already built: the other team's pad stays at least 12 m away
        var placed = new List<Vector3>();
        bool Search(float bearing, bool wholePad, out Vector3 pad, out Vector3 landing)
        {
            pad = landing = default;
            foreach (float radius in new[] { 10.3f, 12f, 14f, 16f, 18f, 20f, 22f, 24f })
            for (int k = 0; k <= 8; k++)
            {
                float angle = (bearing + (k % 2 == 0 ? 1f : -1f) * ((k + 1) / 2) * 10f) * Mathf.Deg2Rad;
                Vector2 toward = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
                Vector2 spot = RoofMiddle + toward * radius;
                Vector3 at = new Vector3(spot.x, 0f, spot.y);
                if (placed.Exists(other => (other - at).sqrMagnitude < 144f)) continue;
                if (Physics.CheckBox(at + Vector3.up * 1.2f, new Vector3(1.6f, 1f, 1.6f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore) ||
                    !Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out RaycastHit floor, 4f, ~0, QueryTriggerInteraction.Ignore) ||
                    floor.point.y > .5f)
                    continue;
                at.y = floor.point.y;
                // Walk in from the spot toward the roof's middle to its edge
                float edge = -1f;
                for (float d = 0f; d < radius; d += .1f)
                    if (Roof(spot - toward * d, out _)) { edge = d; break; }
                if (edge < 0f) continue;
                Vector2 land = spot - toward * (edge + 1.6f);
                if (!Roof(land, out float top) || Roof(spot - toward * (edge - .6f), out _)) continue;
                landing = new Vector3(land.x, top, land.y);
                if (!OutbreakLaunchPad.FlightClear(at, landing, CentrePadSpeed, wholePad)) continue;
                pad = at;
                return true;
            }
            return false;
        }
        for (int team = 0; team < 2; team++)
        {
            float bearing = team == 0 ? 270f : 0f;
            // Launched from anywhere on the pad if such a spot exists, else from its middle at least
            if (Search(bearing, true, out Vector3 pad, out Vector3 landing) || Search(bearing, false, out pad, out landing))
            {
                BuildLaunchPad(pad, landing, layer);
                placed.Add(pad);
            }
            else Debug.LogWarning("Orbit: no clear spot for team " + team + "'s centre jump pad");
        }
    }

    private void BuildLaunchPad(Vector3 at, Vector3 landing, int layer)
    {
        var trigger = new GameObject("Centre Launch Pad") { layer = layer };
        trigger.transform.SetParent(transform, true);
        trigger.transform.position = at;
        OutbreakLaunchPad pad = trigger.AddComponent<OutbreakLaunchPad>();
        pad.LaunchVelocity = Vector3.up * CentrePadSpeed;
        pad.Landing = landing;
        pad.BotLink = true;
    }

    private static Transform FindNamed(Transform parent, string name)
    {
        if (parent.name == name) return parent;
        foreach (Transform child in parent)
        {
            Transform found = FindNamed(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private static void FindAllNamed(Transform parent, string name, List<Transform> found)
    {
        if (parent.name == name) found.Add(parent);
        foreach (Transform child in parent) FindAllNamed(child, name, found);
    }

    private static readonly Color CommandSlab = new Color(0.27f, 0.33f, 0.41f);

    private void BuildCentreDetail()
    {
        // Every object of that name counts (the first match can be an empty or hidden copy), and so
        // does a renderer on the structure's own root
        var structures = new List<Transform>();
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            FindAllNamed(root.transform, "Structure_Prefab", structures);
        var parts = new List<MeshRenderer>();
        int disabled = 0;
        foreach (Transform structure in structures)
            foreach (MeshRenderer r in structure.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy) { disabled++; continue; }
                if (!parts.Contains(r)) parts.Add(r);
            }
        if (parts.Count == 0)
        {
            Debug.LogWarning($"OrbitalPlatform: {structures.Count} Structure_Prefab found with no visible parts ({disabled} hidden); the command structure keeps its plain look");
            return;
        }

        var trims = new List<Matrix4x4>();
        var lamps = new List<Matrix4x4>();
        var walls = new List<Bounds>();
        bool haveRoof = false, any = false;
        float roofCoping = 0f;
        int shellPanels = 0;
        Bounds roof = default, all = default;
        foreach (MeshRenderer r in parts)
        {
            Bounds b = r.bounds;
            if (!any) all = b;
            else all.Encapsulate(b);
            any = true;
            float thin = Mathf.Min(b.size.x, b.size.z);
            if (thin < .7f)
            {
                Retint(r, HullPanel, .18f, .38f, "command wall");
                WallDetail(b, trims);
                walls.Add(b);
            }
            else if (b.size.y <= 2.5f)
            {
                // Two-tone: the floors in dark steel against the white hull walls
                Retint(r, CommandSlab, .45f, .5f, "command slab");
                SlabDetail(b, trims, lamps);
            }
            else
            {
                // The prefab's own shell (Structure_Mesh, a MeshCollider) has doorways, recesses and stair
                // wells inside its bounds: paint it only, in the cargo modules' off-white. The cube blocks
                // (BoxCollider, so their bounds are their shape) get the cargo-module dressing (BlockDetail).
                bool block = r.TryGetComponent(out BoxCollider _);
                if (block)
                {
                    Retint(r, Frame, .3f, .42f, "command block");
                    BlockDetail(b, trims);
                }
                else
                {
                    Retint(r, HullPanel, .18f, .38f, "command wall");
                    shellPanels += ShellDetail(r, trims);
                }
                if (!haveRoof || b.max.y > roof.max.y) { roof = b; roofCoping = block ? BlockCoping : 0f; }
                haveRoof = true;
            }
        }
        if (!any) return;
        int stairs = RetintAttached(all, parts);
        Debug.Log($"OrbitalPlatform: command structure restyled ({parts.Count} parts, {walls.Count} walls, {stairs} attached, {shellPanels} shell panels)");
        if (haveRoof) RoofMarkings(roof, roofCoping, trims);
        CommandSigns(all, walls);
        CommandMast(all);
        serviceAssets.Flush(this, "Command structure");
        if (trims.Count > 0) Merged("Command structure trims", PrimitiveType.Cube, trims, Cyan, true);
        if (lamps.Count > 0) Merged("Command structure lamps", PrimitiveType.Cube, lamps, WorkLight, true);
    }

    // The stairs up to the deck and roof are separate prefabs with the same prototype grid: anything
    // with that StarterAssets material standing against the structure gets the dark steel of its floors
    private int RetintAttached(Bounds structure, List<MeshRenderer> parts)
    {
        Bounds near = structure;
        near.Expand(new Vector3(1f, 0f, 1f));
        int count = 0;
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
        {
            if (root.transform == transform) continue;
            foreach (MeshRenderer r in root.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled || parts.Contains(r) || !near.Intersects(r.bounds)) continue;
                Bounds b = r.bounds;
                // Not the deck under everything
                if (b.size.x > structure.size.x * 1.5f || b.size.z > structure.size.z * 1.5f) continue;
                bool grid = false;
                foreach (Material m in r.sharedMaterials)
                    if (m != null && (m.name.StartsWith("BuiltInTriplanar") || m.name.StartsWith("GridWhite") || m.name.StartsWith("ShaderGraphGrid")))
                        grid = true;
                if (!grid) continue;
                Retint(r, CommandSlab, .45f, .5f, "command stair");
                count++;
            }
        }
        return count;
    }

    private void Retint(MeshRenderer r, Color color, float metallic, float smoothness, string variant)
    {
        Material[] materials = r.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
            if (materials[i] != null) materials[i] = Copy(materials[i], color, metallic, smoothness, variant, true);
        r.sharedMaterials = materials;
    }

    // "ORBITAL COMMAND" along the structure's south and east faces, facing out, high up so it reads
    // from the spawns: over the tall walls on that face, below the lowest of their tops, so it never
    // hangs in front of a gap
    private void CommandSigns(Bounds all, List<Bounds> walls)
    {
        void Face(bool alongX, float plane, bool outwardPositive, Quaternion facing)
        {
            bool any = false;
            float from = 0f, to = 0f, lowestTop = float.MaxValue, highestBottom = float.MinValue;
            foreach (Bounds w in walls)
            {
                bool runs = alongX ? w.size.x > w.size.z : w.size.z > w.size.x;
                float outer = alongX ? (outwardPositive ? w.max.z : w.min.z) : (outwardPositive ? w.max.x : w.min.x);
                if (!runs || w.size.y < 4f || Mathf.Abs(outer - plane) > .1f) continue;
                float min = alongX ? w.min.x : w.min.z, max = alongX ? w.max.x : w.max.z;
                from = any ? Mathf.Min(from, min) : min;
                to = any ? Mathf.Max(to, max) : max;
                lowestTop = Mathf.Min(lowestTop, w.max.y);
                highestBottom = Mathf.Max(highestBottom, w.min.y);
                any = true;
            }
            float y = lowestTop - 1.2f;
            if (!any || to - from < 4f || y - .9f < highestBottom) return;
            float mid = (from + to) * .5f, offset = outwardPositive ? .03f : -.03f;
            Vector3 at = alongX ? new Vector3(mid, y, plane + offset) : new Vector3(plane + offset, y, mid);
            TextMeshPro text = DowntownDistrict.WorldLabel(transform, "ORBITAL COMMAND", at, facing, Mathf.Min(to - from - 1f, 12f), 1.6f);
            text.color = Cyan;
            text.characterSpacing = 8f;
        }
        Face(true, all.min.z, false, Quaternion.identity);
        Face(false, all.max.x, true, Quaternion.Euler(0f, -90f, 0f));
    }

    // A comms mast on the structure's highest south-east corner: lattice legs, cross-arms, a dish and
    // a blinking red beacon on top, out of reach above the roof
    private void CommandMast(Bounds all)
    {
        Vector3 foot = new Vector3(all.max.x - .25f, all.max.y, all.min.z + .25f);
        const float height = 5.5f;
        Detail(Frame, foot + Vector3.up * .1f, new Vector3(.7f, .2f, .7f));
        foreach (int sx in new[] { -1, 1 })
        foreach (int sz in new[] { -1, 1 })
            Detail(Frame, foot + new Vector3(sx * .2f, height / 2f, sz * .2f), new Vector3(.07f, height, .07f));
        for (float y = 1f; y < height; y += 1.1f)
            Detail(HullDark, foot + Vector3.up * y, new Vector3(.48f, .06f, .48f));
        Detail(Frame, foot + Vector3.up * (height - 1.2f), new Vector3(2.4f, .08f, .08f));
        Detail(Frame, foot + Vector3.up * (height - .6f), new Vector3(.08f, .08f, 1.8f));
        serviceAssets.Add(PrimitiveType.Sphere, Hull, Matrix4x4.TRS(foot + new Vector3(-.6f, height - 2.4f, .6f),
            Quaternion.Euler(0f, -45f, 0f) * Quaternion.Euler(35f, 0f, 0f), new Vector3(1.6f, 1.6f, .35f)));
        Blink(Box("Mast beacon", foot + Vector3.up * (height + .15f), new Vector3(.26f, .26f, .26f), Red, lit: true), Red, 1.6f, 0f);
    }

    private void Detail(Color tint, Vector3 at, Vector3 size)
        => serviceAssets.Add(PrimitiveType.Cube, tint, Matrix4x4.TRS(at, Quaternion.identity, size));

    // A thin wall: a panel grid (vertical seams and grooves at each storey of the old greybox grid)
    // on both faces, a coping on top, a kick plate and service hatches at ground level, and a glowing
    // trim under the top of the high walls
    private void WallDetail(Bounds b, List<Matrix4x4> trims)
    {
        bool alongX = b.size.x >= b.size.z;
        float length = alongX ? b.size.x : b.size.z, thick = alongX ? b.size.z : b.size.x;
        Vector3 Size(float l, float h, float n) => alongX ? new Vector3(l, h, n) : new Vector3(n, h, l);
        Vector3 P(float l, float y, float n) => new Vector3(b.center.x, y, b.center.z) + (alongX ? new Vector3(l, 0f, n) : new Vector3(n, 0f, l));

        // Wrap the lip around the existing edge so low cover keeps its sightline.
        Detail(Frame, P(0f, b.max.y - .025f, 0f), Size(length + .02f, .08f, thick + .05f));
        if (b.size.y < 1.5f) return;
        int bays = Mathf.Max(1, Mathf.RoundToInt(length / 2.4f));
        foreach (int side in new[] { -1, 1 })
        {
            float face = side * (thick * .5f + .007f);
            for (int k = 1; k < bays; k++)
                Detail(HullDark, P(-length * .5f + k * length / bays, b.center.y, face), Size(.06f, b.size.y - .16f, .014f));
            for (float y = b.min.y + 1.845f; y < b.max.y - .4f; y += 1.845f)
                Detail(HullDark, P(0f, y, face), Size(length - .04f, .05f, .014f));
            // A continuous dark plinth ties the bays together. Keep the service cassettes
            // inside individual panels so the command entrances stay open.
            if (b.min.y <= floor + .1f && length > .6f)
            {
                float baseY = Mathf.Max(floor, b.min.y);
                Detail(HullDark, P(0f, baseY + .22f, face + side * .006f), Size(length - .04f, .44f, .024f));
                Detail(Frame, P(0f, baseY + .49f, face + side * .006f), Size(length - .04f, .09f, .024f));
                float span = length / bays;
                if (span >= 1.55f && b.max.y >= baseY + 1.85f)
                {
                    Color code = b.center.x < deck.center.x ? Cyan : Amber;
                    for (int k = 0; k < bays; k++)
                    {
                        float l = -length * .5f + (k + .5f) * span;
                        float y = baseY + 1.16f;
                        // Alternate the vents with flush equipment doors under the signs.
                        // One or two side marks echo the transfer landing on this flank.
                        if (k % 2 != 0)
                        {
                            float width = Mathf.Min(1.65f, span - .38f);
                            Detail(Frame, P(l, y, face + side * .007f), Size(width, 1.08f, .024f));
                            Detail(Hull, P(l, y, face + side * .021f), Size(width - .1f, .96f, .02f));
                            Detail(HullDark, P(l, y + .21f, face + side * .034f), Size(width - .1f, .23f, .018f));
                            int bars = b.center.x < deck.center.x ? 1 : 2;
                            for (int i = 0; i < bars; i++)
                                Detail(code, P(l - width * .5f + .22f + i * .16f, y + .21f, face + side * .047f),
                                    Size(.09f, .15f, .016f));
                            continue;
                        }
                        Detail(Frame, P(l, y, face + side * .007f), Size(.98f, .94f, .024f));
                        Detail(HullDark, P(l, y, face + side * .021f), Size(.84f, .8f, .024f));
                        for (int slat = -2; slat <= 1; slat++)
                            Detail(Frame, P(l, y + slat * .12f, face + side * .035f), Size(.65f, .045f, .02f));
                        Detail(code, P(l, y + .29f, face + side * .035f), Size(.65f, .08f, .02f));
                    }
                }
            }
            if (b.max.y > 6f) trims.Add(Matrix4x4.TRS(P(0f, b.max.y - .2f, face + side * .01f), Quaternion.identity, Size(length - .02f, .14f, .03f)));
            // Light bars up both ends of the taller walls
            if (b.size.y > 3f && length > 1.5f)
                foreach (int end in new[] { -1, 1 })
                    trims.Add(Matrix4x4.TRS(P(end * (length * .5f - .2f), b.center.y, face + side * .01f), Quaternion.identity, Size(.12f, b.size.y - .3f, .03f)));
        }
    }

    // A floor slab: glowing trims along its edges, deck plate seams on top, and ceiling lamps under it
    // where there's room below
    private void SlabDetail(Bounds b, List<Matrix4x4> trims, List<Matrix4x4> lamps)
    {
        Vector3 c = b.center, s = b.size;
        float trimY = b.max.y - .14f;
        // Hazard band below the trim: amber blocks every 1.2 m along each edge, the slab's dark steel between
        float bandTop = b.max.y - .26f, bandHeight = Mathf.Min(.5f, s.y - .4f);
        foreach (int side in new[] { -1, 1 })
        {
            trims.Add(Matrix4x4.TRS(new Vector3(c.x, trimY, c.z + side * (s.z * .5f + .015f)), Quaternion.identity, new Vector3(s.x + .04f, .14f, .03f)));
            trims.Add(Matrix4x4.TRS(new Vector3(c.x + side * (s.x * .5f + .015f), trimY, c.z), Quaternion.identity, new Vector3(.03f, .14f, s.z + .04f)));
            if (bandHeight < .15f) continue;
            float bandY = bandTop - bandHeight * .5f;
            for (float x = b.min.x + .3f; x + .6f <= b.max.x; x += 1.2f)
                Detail(Amber, new Vector3(x + .3f, bandY, c.z + side * (s.z * .5f + .012f)), new Vector3(.6f, bandHeight, .02f));
            for (float z = b.min.z + .3f; z + .6f <= b.max.z; z += 1.2f)
                Detail(Amber, new Vector3(c.x + side * (s.x * .5f + .012f), bandY, z + .3f), new Vector3(.02f, bandHeight, .6f));
        }
        for (float x = b.min.x + 2.4f; x < b.max.x - .5f; x += 2.4f)
            Detail(HullDark, new Vector3(x, b.max.y + .006f, c.z), new Vector3(.05f, .012f, s.z - .1f));
        for (float z = b.min.z + 2.4f; z < b.max.z - .5f; z += 2.4f)
            Detail(HullDark, new Vector3(c.x, b.max.y + .006f, z), new Vector3(s.x - .1f, .012f, .05f));
        for (float x = b.min.x + 1.6f; x < b.max.x - 1f; x += 3.2f)
        for (float z = b.min.z + 1.6f; z < b.max.z - 1f; z += 3.2f)
        {
            Vector3 under = new Vector3(x, b.min.y - .05f, z);
            if (Physics.Raycast(under, Vector3.down, 2.2f, ~0, QueryTriggerInteraction.Ignore)) continue;
            Detail(Frame, new Vector3(x, b.min.y - .012f, z), new Vector3(1.4f, .024f, .7f));
            lamps.Add(Matrix4x4.TRS(new Vector3(x, b.min.y - .03f, z), Quaternion.identity, new Vector3(1.2f, .02f, .5f)));
        }
    }

    // A chunky block (the roof block): horizontal grooves round its sides and a glowing trim round its top
    // A tall block, dressed like the deck's cargo modules (CargoModule): a frame coping over the
    // top, corner posts, a dark plinth, and on each face a grid of large bays (about 4 m by two storeys,
    // 3.69 m) holding off-white framed panels, every fourth a ribbed louvre, some with an amber tag;
    // a cyan light channel under the coping. Faces against another block are hidden, so harmless.
    private const float BlockCoping = .06f, PanelHeight = 3.69f, ShellGrid = .25f;

    private void BlockDetail(Bounds b, List<Matrix4x4> trims)
    {
        Vector3 c = b.center, s = b.size;
        Detail(Frame, new Vector3(c.x, b.max.y + BlockCoping * .5f, c.z), new Vector3(s.x + .06f, BlockCoping, s.z + .06f));
        // A dark inset top, as on the cargo modules, so the walkable top doesn't glare
        Detail(HullDark, new Vector3(c.x, b.max.y + BlockCoping + .006f, c.z), new Vector3(s.x - .22f, .012f, s.z - .22f));
        for (int i = 0; i < 4; i++)
        {
            bool zFace = i < 2;
            float side = i % 2 == 0 ? -1f : 1f;
            Vector3 normal = zFace ? new Vector3(0f, 0f, side) : new Vector3(side, 0f, 0f);
            Vector3 along = zFace ? Vector3.right : Vector3.forward;
            float width = zFace ? s.x : s.z, depth = zFace ? s.z : s.x;
            if (width < .7f) continue;
            Vector3 face = new Vector3(c.x, 0f, c.z) + normal * (depth * .5f);
            FacePanels(face, along, normal, width, b.min.y, b.max.y);
            trims.Add(Matrix4x4.TRS(new Vector3(face.x, b.max.y - .16f, face.z) + normal * .017f, Quaternion.identity,
                zFace ? new Vector3(s.x + .03f, .16f, .03f) : new Vector3(.03f, .16f, s.z + .03f)));
        }
    }

    private void FacePanels(Vector3 face, Vector3 along, Vector3 normal, float width, float bottom, float top)
    {
        Vector3 Size(float u, float h, float n) => along * u + Vector3.up * h + new Vector3(Mathf.Abs(normal.x), 0f, Mathf.Abs(normal.z)) * n;
        Vector3 At(float u, float y, float n) => face + along * u + Vector3.up * y + normal * n;

        // Corner posts, proud of the face like the cargo modules' corner guards
        foreach (int end in new[] { -1, 1 })
            Detail(Frame, At(end * (width * .5f - .08f), (bottom + top) * .5f, .02f), Size(.16f, top - bottom, .04f));
        float panelsFrom = bottom;
        if (bottom <= floor + .1f)
        {
            float baseY = Mathf.Max(floor, bottom);
            Detail(HullDark, At(0f, baseY + .22f, .012f), Size(width - .3f, .44f, .024f));
            Detail(Frame, At(0f, baseY + .49f, .014f), Size(width - .3f, .09f, .028f));
            panelsFrom = baseY + .54f;
        }
        float usable = width - .32f;
        int bays = Mathf.Max(1, Mathf.RoundToInt(usable / 4f));
        float bayWidth = usable / bays;
        int storey = 0;
        for (float y0 = panelsFrom; y0 + .9f < top - .34f; y0 += PanelHeight, storey++)
        {
            float y1 = Mathf.Min(y0 + PanelHeight, top - .34f);
            if (top - .34f - y1 < 1.2f) y1 = top - .34f;
            float h = y1 - y0, mid = (y0 + y1) * .5f;
            for (int k = 0; k < bays; k++)
            {
                float u = -usable * .5f + (k + .5f) * bayWidth;
                // The recess round each panel
                Detail(HullDark, At(u, mid, .008f), Size(bayWidth - .08f, h - .08f, .016f));
                if ((k + storey) % 4 == 1)
                {
                    // Ribbed louvre on a frame backing
                    Detail(Frame, At(u, mid, .018f), Size(bayWidth - .26f, h - .26f, .012f));
                    int ribs = Mathf.Max(3, Mathf.RoundToInt((h - .3f) / .3f));
                    for (int r = 0; r < ribs; r++)
                        Detail(HullDark, At(u, y0 + .15f + (r + .5f) * (h - .3f) / ribs, .026f), Size(bayWidth - .32f, .045f, .012f));
                }
                else
                {
                    Detail(Hull, At(u, mid, .02f), Size(bayWidth - .22f, h - .22f, .016f));
                    if ((k * 7 + storey * 3) % 5 == 0)
                        Detail(Amber, At(u, y1 - .26f, .03f), Size(Mathf.Min(.5f, bayWidth * .3f), .08f, .012f));
                }
            }
            if (y1 >= top - .34f) break;
        }
    }

    // The prefab's shell mesh: find its upright faces from the mesh, sample each with short raycasts
    // against its own MeshCollider, and lay panels only over solid wall of that face, so nothing
    // crosses a doorway, window or recess: big panels about 4 m by PanelHeight, then one storey, then
    // small hatches in what's left. Returns the pieces.
    private int ShellDetail(MeshRenderer r, List<Matrix4x4> trims)
    {
        // The collider's mesh: static batching can swap the renderer's mesh for a combined one
        if (!r.TryGetComponent(out MeshCollider shell) || !shell.enabled || shell.sharedMesh == null
            || !shell.sharedMesh.isReadable) return 0;
        Physics.SyncTransforms();
        Mesh mesh = shell.sharedMesh;
        Vector3[] vertices = mesh.vertices;
        int[] triangles = mesh.triangles;
        Matrix4x4 world = r.transform.localToWorldMatrix;
        // Plane key: axis (0 = x, 1 = z), outward sign, offset in 5 mm steps -> along-face and height range
        var faces = new Dictionary<(int, int, int), Vector4>();
        for (int t = 0; t + 2 < triangles.Length; t += 3)
        {
            Vector3 a = world.MultiplyPoint3x4(vertices[triangles[t]]);
            Vector3 b = world.MultiplyPoint3x4(vertices[triangles[t + 1]]);
            Vector3 c = world.MultiplyPoint3x4(vertices[triangles[t + 2]]);
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-6f) continue;
            n.Normalize();
            int axis;
            if (Mathf.Abs(n.x) > .999f) axis = 0;
            else if (Mathf.Abs(n.z) > .999f) axis = 1;
            else continue;
            int sign = (axis == 0 ? n.x : n.z) > 0f ? 1 : -1;
            float offset = axis == 0 ? a.x : a.z;
            var key = (axis, sign, Mathf.RoundToInt(offset * 200f));
            Vector4 span = faces.TryGetValue(key, out Vector4 had) ? had : new Vector4(float.MaxValue, float.MinValue, float.MaxValue, float.MinValue);
            foreach (Vector3 v in new[] { a, b, c })
            {
                float u = axis == 0 ? v.z : v.x;
                span = new Vector4(Mathf.Min(span.x, u), Mathf.Max(span.y, u), Mathf.Min(span.z, v.y), Mathf.Max(span.w, v.y));
            }
            faces[key] = span;
        }

        int pieces = 0, bayIndex = 0;
        foreach (var face in faces)
        {
            (int axis, int sign, int step) = face.Key;
            Vector4 span = face.Value;
            float plane = step / 200f;
            Vector3 normal = axis == 0 ? new Vector3(sign, 0f, 0f) : new Vector3(0f, 0f, sign);
            Vector3 along = axis == 0 ? Vector3.forward : Vector3.right;
            Vector3 Point(float u, float y) => (axis == 0 ? new Vector3(plane, y, u) : new Vector3(u, y, plane));
            Vector3 Size(float u, float h, float n) => along * u + Vector3.up * h + new Vector3(Mathf.Abs(normal.x), 0f, Mathf.Abs(normal.z)) * n;
            float width = span.y - span.x, height = span.w - span.z;
            if (width < 1f || height < 1f) continue;
            // Sample the face every ShellGrid: a point is solid if a short ray back onto it hits this
            // face of the shell; a cell is solid if all four corners are
            int nu = Mathf.FloorToInt(width / ShellGrid), ny = Mathf.FloorToInt(height / ShellGrid);
            float u0 = span.x + (width - nu * ShellGrid) * .5f, y0 = span.z + (height - ny * ShellGrid) * .5f;
            var hits = new bool[nu + 1, ny + 1];
            for (int i = 0; i <= nu; i++)
            for (int j = 0; j <= ny; j++)
                hits[i, j] = shell.Raycast(new Ray(Point(u0 + i * ShellGrid, y0 + j * ShellGrid) + normal * .3f, -normal), out RaycastHit hit, .36f)
                    && Mathf.Abs(hit.distance - .3f) < .02f && Vector3.Dot(hit.normal, normal) > .98f;
            var used = new bool[nu, ny];
            bool Free(int i, int j) => !used[i, j] && hits[i, j] && hits[i + 1, j] && hits[i, j + 1] && hits[i + 1, j + 1];

            // Bands of two storeys, then one, then hatch height: each run of free cells across the
            // band becomes panels about 4 m wide; a hatch takes the middle of a run
            foreach ((float band, bool hatch) in new[] { (PanelHeight, false), (PanelHeight * .5f, false), (1.2f, true) })
            {
                int bh = Mathf.RoundToInt(band / ShellGrid);
                for (int j = 0; j + bh <= ny;)
                {
                    bool placed = false;
                    for (int i = 0; i < nu;)
                    {
                        bool ColumnFree(int column) { for (int row = j; row < j + bh; row++) if (!Free(column, row)) return false; return true; }
                        if (!ColumnFree(i)) { i++; continue; }
                        int k = i;
                        while (k < nu && ColumnFree(k)) k++;
                        int first = i, last = k;
                        if ((last - first) * ShellGrid >= (hatch ? 1.2f : 1f))
                        {
                            if (hatch)
                            {
                                int w = Mathf.Min(last - first, Mathf.RoundToInt(1.6f / ShellGrid));
                                first = (first + last - w) / 2;
                                last = first + w;
                            }
                            int count = hatch ? 1 : Mathf.Max(1, Mathf.RoundToInt((last - first) * ShellGrid / 4f));
                            for (int n = 0; n < count; n++)
                            {
                                float a = u0 + (first + (last - first) * n / count) * ShellGrid, b = u0 + (first + (last - first) * (n + 1) / count) * ShellGrid;
                                if (hatch) ShellHatch(Point((a + b) * .5f, y0 + (j + bh * .5f) * ShellGrid), normal, Size, b - a, bh * ShellGrid, bayIndex++);
                                else ShellPanel(Point((a + b) * .5f, y0 + (j + bh * .5f) * ShellGrid), normal, Size, b - a, bh * ShellGrid, bayIndex++, trims);
                                pieces++;
                            }
                            for (int c = first; c < last; c++)
                                for (int y = j; y < j + bh; y++) used[c, y] = true;
                            placed = true;
                        }
                        i = k;
                    }
                    j += placed ? bh : 1;
                }
            }
        }
        return pieces;
    }

    private delegate Vector3 FaceSize(float along, float height, float depth);

    // One big framed panel (or, every fourth, a ribbed vent) centred on mid, with a cyan light channel
    // along its top and now and then an amber tag
    private void ShellPanel(Vector3 mid, Vector3 normal, FaceSize size, float bw, float bh, int index, List<Matrix4x4> trims)
    {
        Detail(HullDark, mid + normal * .008f, size(bw - .08f, bh - .08f, .016f));
        if (index % 4 == 1)
        {
            Detail(Frame, mid + normal * .018f, size(bw - .26f, bh - .26f, .012f));
            int ribs = Mathf.Max(3, Mathf.RoundToInt((bh - .3f) / .3f));
            for (int i = 0; i < ribs; i++)
                Detail(HullDark, mid + Vector3.up * (-bh * .5f + .15f + (i + .5f) * (bh - .3f) / ribs) + normal * .026f, size(bw - .32f, .045f, .012f));
            return;
        }
        Detail(Hull, mid + normal * .02f, size(bw - .22f, bh - .22f, .016f));
        if (bh >= 1.6f)
            trims.Add(Matrix4x4.TRS(mid + Vector3.up * (bh * .5f - .3f) + normal * .034f, Quaternion.identity, size(bw * .55f, .07f, .016f)));
        if (index % 5 == 0)
            Detail(Amber, mid + Vector3.up * (-bh * .5f + .45f) + normal * .034f, size(Mathf.Min(.6f, bw * .3f), .09f, .012f));
    }

    // A small service hatch: louvred, or plain with an amber tag
    private void ShellHatch(Vector3 mid, Vector3 normal, FaceSize size, float w, float h, int index)
    {
        w -= .2f; h -= .25f;
        Detail(Frame, mid + normal * .008f, size(w, h, .016f));
        Detail(HullDark, mid + normal * .02f, size(w - .12f, h - .12f, .016f));
        if (index % 2 == 0)
            for (int i = -1; i <= 1; i++)
                Detail(Frame, mid + Vector3.up * (i * h * .22f) + normal * .032f, size(w - .24f, .05f, .012f));
        else
            Detail(Amber, mid + Vector3.up * (h * .5f - .14f) + normal * .032f, size(w * .5f, .06f, .012f));
    }

    // The top: a landing ring in the middle and a red beacon blinking at each corner
    private void RoofMarkings(Bounds b, float coping, List<Matrix4x4> trims)
    {
        // On the coping of a dressed block (BlockDetail)
        float top = b.max.y + coping + (coping > 0f ? .02f : .008f);
        Vector3 ring = new Vector3(b.center.x, top, b.center.z);
        const int segments = 24;
        const float radius = 1.35f;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * 360f / segments;
            Quaternion turn = Quaternion.Euler(0f, angle, 0f);
            trims.Add(Matrix4x4.TRS(ring + turn * Vector3.forward * radius, turn, new Vector3(radius * 2f * Mathf.PI / segments * .7f, .012f, .1f)));
        }
        Detail(Amber, ring, new Vector3(.9f, .012f, .14f));
        Detail(Amber, ring, new Vector3(.14f, .012f, .9f));
        int beacon = 0;
        foreach (int sx in new[] { -1, 1 })
        foreach (int sz in new[] { -1, 1 })
        {
            Vector3 at = new Vector3(b.center.x + sx * (b.extents.x - .35f), b.max.y + coping + .08f, b.center.z + sz * (b.extents.z - .35f));
            Blink(Box("Roof beacon", at, new Vector3(.2f, .16f, .2f), Red, lit: true), Red, 2.4f, beacon++ * .25f);
        }
    }
}
