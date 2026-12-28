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
// - The visual pass (cosmetic, from Dress in MapLook). What's drawn is one mesh, the prefab's shell; its
//   greybox cubes are switched off. The shell becomes a dark core, and its upright faces, found in the mesh
//   and sampled so nothing crosses an opening, get white armour plates, louvred service bays and lit window
//   bands on storeys shared by the whole building, a plinth and a belt in the flank's colour (cyan west,
//   amber east), lit doorway headers and a white coping. Floors get deck plates and ceilings lamps. On top:
//   "ORBITAL COMMAND" boards, a comms mast, a landing ring and beacons on the roof block, and a slowly
//   turning hologram globe above the jump pads' landing. Nothing has a collider; what's within reach
//   stands at most 0.1 m off its wall.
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
    private static readonly Color CommandCore = new Color(0.21f, 0.27f, 0.35f);
    private static readonly Color PlateShade = new Color(0.56f, 0.62f, 0.70f);
    private static readonly Color FloorPlate = new Color(0.33f, 0.40f, 0.48f), FloorPlateDark = new Color(0.29f, 0.35f, 0.43f);
    // Window glass is dim, so a drone in front of it still stands out
    private static readonly Color GlassCool = new Color(0.07f, 0.17f, 0.24f);
    private static readonly Color GlassWarm = new Color(0.46f, 0.32f, 0.16f);

    private readonly List<Matrix4x4> glassCool = new(), glassWarm = new(), cyanTrims = new(), amberTrims = new(), ceilingLamps = new();
    // The sign boards, which plates and windows leave room for
    private readonly List<Bounds> signBoards = new();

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

        Bounds all = parts[0].bounds;
        int faces = 0;
        foreach (MeshRenderer r in parts)
        {
            all.Encapsulate(r.bounds);
            Retint(r, CommandCore, .35f, .4f, "command shell");
            faces += ShellDetail(r);
        }
        int stairs = RetintAttached(all, parts);
        Debug.Log($"OrbitalPlatform: command structure restyled ({parts.Count} parts, {stairs} attached, {faces} shell faces, {signBoards.Count} signs)");
        // The roof block's own top, not the shell's bounds: its highest walls stand above it
        var roof = new Bounds(new Vector3(RoofMiddle.x, RoofTop - .5f, RoofMiddle.y), new Vector3(5.5f, 1f, 6.4f));
        RoofMarkings(roof, cyanTrims);
        Hologram(roof);
        CommandMast(all);
        // The plates cover most of the walls, so they take the building's own shadow
        serviceAssets.Flush(this, "Command structure", true);
        void Lights(string name, List<Matrix4x4> batch, Color color)
        {
            if (batch.Count > 0) Merged(name, PrimitiveType.Cube, batch, color, true);
        }
        Lights("Command structure trims", cyanTrims, Cyan);
        Lights("Command structure amber trims", amberTrims, Amber);
        Lights("Command structure windows", glassCool, GlassCool);
        Lights("Command structure lit windows", glassWarm, GlassWarm);
        Lights("Command structure lamps", ceilingLamps, WorkLight);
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
                StepEdges(r);
                count++;
            }
        }
        return count;
    }

    // A light edge on every step of a stair, so it can be read on the dark steel. Its steps are even, about
    // 0.365 m high, and counted from its height: its own mesh can be batched away, and its collider is a
    // plain ramp, which only says which way it climbs.
    private void StepEdges(MeshRenderer r)
    {
        Bounds b = r.bounds;
        if (b.size.y < 1f || !r.TryGetComponent(out Collider ramp)) return;
        Vector3 climb = Vector3.zero;
        float highest = float.MinValue;
        foreach (Vector3 way in new[] { Vector3.left, Vector3.right, Vector3.forward, Vector3.back })
        {
            Vector3 end = b.center + Vector3.Scale(way, b.extents - Vector3.one * .1f);
            end.y = b.max.y + 1f;
            if (!ramp.Raycast(new Ray(end, Vector3.down), out RaycastHit hit, b.size.y + 2f) || hit.point.y <= highest) continue;
            highest = hit.point.y;
            climb = way;
        }
        if (climb == Vector3.zero) return;
        bool alongX = climb.x != 0f;
        int steps = Mathf.RoundToInt(b.size.y / .365f);
        float run = (alongX ? b.size.x : b.size.z) / steps, rise = b.size.y / steps;
        for (int k = 0; k < steps; k++)
        {
            Vector3 at = b.center + climb * (-(alongX ? b.extents.x : b.extents.z) + k * run + .05f);
            at.y = b.min.y + (k + 1) * rise + .004f;
            Detail(PlateShade, at, alongX ? new Vector3(.1f, .012f, b.size.z - .2f) : new Vector3(b.size.x - .2f, .012f, .1f));
        }
    }

    private void Retint(MeshRenderer r, Color color, float metallic, float smoothness, string variant)
    {
        Material[] materials = r.sharedMaterials;
        for (int i = 0; i < materials.Length; i++)
            if (materials[i] != null) materials[i] = Copy(materials[i], color, metallic, smoothness, variant, true);
        r.sharedMaterials = materials;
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

    // The storeys every wall shares, in metres over the floor, so plates and windows line up all round
    private const float BeltFrom = 5.04f, BeltTo = 5.54f, Coping = .34f, ShellGrid = .25f;
    private static readonly (float from, float to, bool window)[] CommandRows =
    {
        (.6f, 2.3f, false), (2.42f, 3.72f, true), (3.84f, 4.94f, false),
        (5.64f, 7.28f, false), (7.4f, 8.72f, false), (8.84f, 10.34f, true), (10.46f, 12.6f, false),
    };

    // One upright face of the shell. Pieces are placed by u (metres along it, world x or z) and y.
    private sealed class ShellFace
    {
        public MeshCollider shell;
        public bool alongX;
        public float plane, sign, from, to, bottom, top;
        private readonly Dictionary<(int, int), bool> known = new();
        public Vector3 Normal => alongX ? new Vector3(0f, 0f, sign) : new Vector3(sign, 0f, 0f);
        public Vector3 At(float u, float y, float proud) => (alongX ? new Vector3(u, y, plane) : new Vector3(plane, y, u)) + Normal * proud;
        public Vector3 Size(float u, float h, float proud) => alongX ? new Vector3(u, h, proud) : new Vector3(proud, h, u);

        // Whether this face is really there: a short ray back onto it, against the shell alone
        public bool Solid(float u, float y)
        {
            var key = (Mathf.RoundToInt(u * 100f), Mathf.RoundToInt(y * 100f));
            if (known.TryGetValue(key, out bool solid)) return solid;
            solid = shell.Raycast(new Ray(At(u, y, .3f), -Normal), out RaycastHit hit, .36f)
                && Mathf.Abs(hit.distance - .3f) < .02f && Vector3.Dot(hit.normal, Normal) > .98f;
            return known[key] = solid;
        }

        public bool SolidSpan(float u, float y0, float y1)
        {
            for (float y = y0; y < y1; y += ShellGrid) if (!Solid(u, y)) return false;
            return Solid(u, y1);
        }
    }

    // Finds the shell's upright faces from its collider's mesh (static batching can swap the renderer's)
    // and dresses each, then its floors and ceilings. Returns the faces dressed.
    private int ShellDetail(MeshRenderer r)
    {
        if (!r.TryGetComponent(out MeshCollider shell) || !shell.enabled || shell.sharedMesh == null
            || !shell.sharedMesh.isReadable) return 0;
        Physics.SyncTransforms();
        Vector3[] vertices = shell.sharedMesh.vertices;
        int[] triangles = shell.sharedMesh.triangles;
        Matrix4x4 world = r.transform.localToWorldMatrix;
        var found = new List<ShellFace>();
        for (int t = 0; t + 2 < triangles.Length; t += 3)
        {
            Vector3 a = world.MultiplyPoint3x4(vertices[triangles[t]]);
            Vector3 b = world.MultiplyPoint3x4(vertices[triangles[t + 1]]);
            Vector3 c = world.MultiplyPoint3x4(vertices[triangles[t + 2]]);
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-6f) continue;
            n.Normalize();
            bool alongX = Mathf.Abs(n.z) > .999f;
            if (!alongX && Mathf.Abs(n.x) < .999f) continue;
            int sign = (alongX ? n.z : n.x) > 0f ? 1 : -1;
            float plane = alongX ? a.z : a.x;
            // Walls a few millimetres apart are one face, or their plates would overlap
            ShellFace face = found.Find(f => f.alongX == alongX && f.sign == sign && Mathf.Abs(f.plane - plane) < .015f);
            if (face == null)
                found.Add(face = new ShellFace { shell = shell, alongX = alongX, plane = plane, sign = sign,
                    from = float.MaxValue, to = float.MinValue, bottom = float.MaxValue, top = float.MinValue });
            foreach (Vector3 v in new[] { a, b, c })
            {
                float u = alongX ? v.x : v.z;
                face.from = Mathf.Min(face.from, u);
                face.to = Mathf.Max(face.to, u);
                face.bottom = Mathf.Min(face.bottom, v.y);
                face.top = Mathf.Max(face.top, v.y);
            }
        }
        var faces = new List<ShellFace>();
        foreach (ShellFace face in found)
            if (face.to - face.from >= 1f && face.top - face.bottom >= .8f) faces.Add(face);
        CommandSign(faces, true, -1f);
        CommandSign(faces, false, 1f);
        foreach (ShellFace face in faces) DressFace(face);
        FloorsAndCeilings(shell);
        return faces.Count;
    }

    private void DressFace(ShellFace face)
    {
        int columns = Mathf.FloorToInt((face.to - face.from) / ShellGrid);
        float u0 = face.from + (face.to - face.from - columns * ShellGrid) * .5f;
        bool west = (face.alongX ? (face.from + face.to) * .5f : face.plane) < deck.center.x;
        List<Matrix4x4> code = west ? cyanTrims : amberTrims;
        void On(Color tint, float u, float y, float width, float height, float proud)
            => Detail(tint, face.At(u, y, proud * .5f - .01f), face.Size(width, height, proud + .02f));
        void Lit(List<Matrix4x4> batch, float u, float y, float width, float height, float proud)
            => batch.Add(Matrix4x4.TRS(face.At(u, y, proud * .5f - .01f), Quaternion.identity, face.Size(width, height, proud + .02f)));

        // Each sampled column's lowest and highest solid height, to the centimetre
        var lows = new float[columns + 1];
        var tops = new float[columns + 1];
        for (int i = 0; i <= columns; i++)
        {
            float u = Mathf.Clamp(u0 + i * ShellGrid, face.from + .02f, face.to - .02f);
            lows[i] = float.MaxValue;
            tops[i] = float.MinValue;
            for (float y = face.bottom + .02f; y < face.top; y += ShellGrid)
                if (face.Solid(u, y)) { lows[i] = Mathf.Min(lows[i], y); tops[i] = y; }
            if (tops[i] == float.MinValue) continue;
            for (int k = 0; k < 24 && face.Solid(u, tops[i] + .01f); k++) tops[i] += .01f;
            for (int k = 0; k < 24 && face.Solid(u, lows[i] - .01f); k++) lows[i] -= .01f;
        }
        float U(int i) => Mathf.Clamp(u0 + i * ShellGrid, face.from + .02f, face.to - .02f);
        // Every stretch at least 'least' long whose columns all pass
        void Runs(System.Func<int, bool> pass, float least, System.Action<float, float, int> build)
        {
            for (int i = 0; i <= columns; i++)
            {
                if (!pass(i)) continue;
                int last = i;
                while (last < columns && pass(last + 1)) last++;
                // Out to the face's own ends, which the grid stops just short of
                float a = i == 0 ? face.from : U(i), b = last == columns ? face.to : U(last);
                if (b - a >= least) build(a, b, i);
                i = last;
            }
        }
        // The same, split wherever the height changes
        void Levels(float[] heights, System.Func<int, bool> pass, float least, System.Action<float, float, float> build)
        {
            var done = new HashSet<int>();
            for (int i = 0; i <= columns; i++)
            {
                int level = Mathf.RoundToInt(heights[i] * 20f);
                if (tops[i] == float.MinValue || !done.Add(level)) continue;
                float height = heights[i];
                Runs(k => tops[k] != float.MinValue && Mathf.Abs(heights[k] - height) < .04f && pass(k), least, (a, b, _) => build(a, b, height));
            }
        }

        Levels(tops, _ => true, 1f, (a, b, top) =>
        {
            On(Hull, (a + b) * .5f, top - .12f, b - a + .06f, .24f, .08f);
            if (top > floor + 6f) Lit(code, (a + b) * .5f, top - .29f, b - a - .1f, .06f, .06f);
        });
        Runs(i => face.SolidSpan(U(i), floor + .06f, floor + .46f), 1f, (a, b, _) =>
        {
            On(HullDark, (a + b) * .5f, floor + .24f, b - a, .48f, .1f);
            Lit(code, (a + b) * .5f, floor + .5f, b - a - .1f, .04f, .08f);
        });
        // The lower edge over an opening is lit, so the ways in read from a distance
        Levels(lows, i => lows[i] > floor + 2f && lows[i] < floor + BeltTo + .1f, 1.5f, (a, b, low) =>
            Lit(code, (a + b) * .5f, low + .07f, b - a - .1f, .1f, .1f));
        Runs(i => tops[i] > floor + BeltTo + Coping && face.SolidSpan(U(i), floor + BeltFrom, floor + BeltTo - .02f), 1f, (a, b, _) =>
        {
            On(HullDark, (a + b) * .5f, floor + (BeltFrom + BeltTo) * .5f, b - a, BeltTo - BeltFrom, .08f);
            Lit(code, (a + b) * .5f, floor + (BeltFrom + BeltTo) * .5f, b - a - .1f, .1f, .1f);
        });

        foreach (var row in CommandRows)
        {
            float y0 = floor + row.from, y1 = floor + row.to;
            // What each column has of this row: all of it, or the part up to the coping or down to an opening
            var lower = new float[columns + 1];
            var upper = new float[columns + 1];
            for (int i = 0; i <= columns; i++)
            {
                lower[i] = upper[i] = 0f;
                if (tops[i] == float.MinValue) continue;
                float a = Mathf.Max(y0, lows[i] + .16f), b = Mathf.Min(y1, tops[i] - Coping);
                if (b - a < .4f || !face.SolidSpan(U(i), a, b)) continue;
                lower[i] = a;
                upper[i] = b;
            }
            for (int i = 0; i <= columns; i++)
            {
                if (upper[i] == 0f) continue;
                int last = i;
                while (last < columns && Mathf.Abs(upper[last + 1] - upper[i]) < .04f && Mathf.Abs(lower[last + 1] - lower[i]) < .04f) last++;
                float a = i == 0 ? face.from : U(i), b = last == columns ? face.to : U(last);
                if (b - a >= .7f) Bays(face, row.window && upper[i] - lower[i] > y1 - y0 - .05f, row.from, a, b, lower[i], upper[i], west, code, On, Lit);
                i = last;
            }
        }
    }

    // One stretch of a row, split into bays about 2.3 m wide: windows, or plates with louvred bays among them
    private void Bays(ShellFace face, bool window, float row, float from, float to, float y0, float y1, bool west, List<Matrix4x4> code,
        System.Action<Color, float, float, float, float, float> on, System.Action<List<Matrix4x4>, float, float, float, float, float> lit)
    {
        int bays = Mathf.Max(1, Mathf.RoundToInt((to - from) / 2.3f));
        float span = (to - from) / bays, plate = span - .12f, height = y1 - y0, y = (y0 + y1) * .5f;
        for (int k = 0; k < bays; k++)
        {
            float u = from + (k + .5f) * span;
            var area = new Bounds(face.At(u, y, 0f), face.Size(plate, height, .2f));
            if (signBoards.Exists(sign => sign.Intersects(area))) continue;
            if (window && span > 1.3f)
            {
                CommandWindow(on, lit, u, y, plate, height, k);
                continue;
            }
            if (row < 1f && k % 3 == 1 && span > 1.5f && height > 1.5f)
            {
                // A louvred service bay, with its flank's one or two marks
                on(Frame, u, y, plate, height, .05f);
                on(HullDark, u, y - .12f, plate - .24f, height - .5f, .065f);
                for (int slat = 0; slat < 6; slat++)
                    on(Frame, u, y - .12f + (slat - 2.5f) * .19f, plate - .34f, .07f, .085f);
                for (int i = 0; i < (west ? 1 : 2); i++)
                    lit(code, u - plate * .5f + .24f + i * .2f, y1 - .15f, .12f, .1f, .07f);
                continue;
            }
            Color tint = row > 5f && row < 6f || (k + (row > 3f ? 1 : 0)) % 4 == 3 ? PlateShade : Hull;
            // A plate with notched corners
            const float notch = .13f;
            on(tint, u, y, plate - notch * 2f, height, .06f);
            on(tint, u, y, plate, height - notch * 2f, .06f);
        }
    }

    // A framed window of three panes; a few are lit warm
    private void CommandWindow(System.Action<Color, float, float, float, float, float> on,
        System.Action<List<Matrix4x4>, float, float, float, float, float> lit, float l, float y, float width, float height, int bay)
    {
        on(HullDark, l, y, width, height, .04f);
        float pane = (width - .28f) / 3f;
        for (int i = 0; i < 3; i++)
            lit((bay * 5 + i * 3 + (y > 5f ? 2 : 0)) % 11 == 0 ? glassWarm : glassCool, l + (i - 1) * (pane + .06f), y, pane, height - .24f, .055f);
        on(Frame, l, y + height * .5f - .04f, width, .08f, .09f);
        on(Frame, l, y - height * .5f + .04f, width, .08f, .09f);
    }

    // "ORBITAL COMMAND" on a dark board, on the highest outside wall facing this way with room for it
    private void CommandSign(List<ShellFace> faces, bool alongX, float sign)
    {
        const float height = 1.5f;
        foreach (float width in new[] { 12.4f, 10f, 8f })
            for (float y = floor + 11.7f; y > floor + 6.5f; y -= .3f)
                foreach (ShellFace face in faces)
                {
                    if (face.alongX != alongX || face.sign != sign || face.top < y + height * .5f) continue;
                    for (float u = (face.from + face.to) * .5f, step = 0f; step < 3f; step += .5f)
                    {
                        float at = u + step;
                        if (!SignFits(face, at, y, width, height)) at = u - step;
                        if (!SignFits(face, at, y, width, height)) continue;
                        Vector3 middle = face.At(at, y, 0f), size = face.Size(width, height, .1f);
                        Detail(HullDark, middle, size);
                        foreach (int end in new[] { -1, 1 })
                            cyanTrims.Add(Matrix4x4.TRS(middle + Vector3.up * end * .68f, Quaternion.identity, face.Size(width - .3f, .05f, .13f)));
                        TextMeshPro text = DowntownDistrict.WorldLabel(transform, "ORBITAL COMMAND", face.At(at, y, .07f),
                            Quaternion.LookRotation(-face.Normal), width - .8f, 1.5f);
                        text.color = WorkLight;
                        text.characterSpacing = 8f;
                        signBoards.Add(new Bounds(middle, size));
                        return;
                    }
                }
    }

    private static bool SignFits(ShellFace face, float u, float y, float width, float height)
    {
        for (float du = -.5f; du <= .5f; du += .125f)
        {
            // With the coping clear above it
            if (!face.Solid(u + du * width, y + height * .5f + Coping)) return false;
            for (int dy = -1; dy <= 1; dy++)
                if (!face.Solid(u + du * width, y + dy * height * .5f)) return false;
        }
        // Outside: nothing of the building in front of it
        return !face.shell.Raycast(new Ray(face.At(u, y, .05f), face.Normal), out _, 30f);
    }

    // Deck plates on the building's floors, in two tones of steel, and lamps on its ceilings
    private void FloorsAndCeilings(MeshCollider shell)
    {
        Bounds b = shell.bounds;
        bool Level(Vector3 from, Vector3 way, float reach, float hx, float hz, out float y)
        {
            y = 0f;
            for (int i = 0; i < 9; i++)
            {
                Vector3 at = from + new Vector3((i % 3 - 1) * hx, 0f, (i / 3 - 1) * hz);
                if (!shell.Raycast(new Ray(at, way), out RaycastHit hit, reach) || Vector3.Dot(hit.normal, way) > -.99f) return false;
                if (i == 0) y = hit.point.y;
                else if (Mathf.Abs(hit.point.y - y) > .02f) return false;
            }
            return true;
        }
        const float cell = 1.6f;
        int nx = Mathf.FloorToInt(b.size.x / cell), nz = Mathf.FloorToInt(b.size.z / cell);
        for (int i = 0; i < nx; i++)
        for (int j = 0; j < nz; j++)
        {
            float x = b.min.x + (i + .5f) * b.size.x / nx, z = b.min.z + (j + .5f) * b.size.z / nz;
            float w = b.size.x / nx - .08f, d = b.size.z / nz - .08f;
            if (Level(new Vector3(x, b.max.y + 1f, z), Vector3.down, 12f, w * .5f, d * .5f, out float top) && top > floor + 3f)
                Detail((i * 3 + j * 5) % 4 == 0 ? FloorPlateDark : FloorPlate, new Vector3(x, top + .004f, z), new Vector3(w, .012f, d));
            if (i % 2 == 0 && j % 2 == 0 && Level(new Vector3(x, floor + 2f, z), Vector3.up, 8f, .75f, .4f, out float ceiling))
            {
                Detail(Frame, new Vector3(x, ceiling - .012f, z), new Vector3(1.4f, .024f, .7f));
                ceilingLamps.Add(Matrix4x4.TRS(new Vector3(x, ceiling - .03f, z), Quaternion.identity, new Vector3(1.2f, .02f, .5f)));
            }
        }
    }

    // A turning globe of light with a tilted orbit and its satellite, over the roof block: the arena's landmark.
    // It hangs above the jump pads' flights and the mast's arms, and has no collider.
    private void Hologram(Bounds roof)
    {
        const float radius = 2.1f;
        var globe = new GameObject("Command Hologram").AddComponent<SetDressing>();
        globe.transform.SetParent(transform, false);
        globe.transform.position = new Vector3(roof.center.x, roof.max.y + HologramHeight, roof.center.z);
        var lines = new List<Matrix4x4>();
        var orbit = new List<Matrix4x4>();
        void Circle(List<Matrix4x4> batch, Vector3 at, Quaternion turn, float r, float width)
        {
            const int segments = 40;
            for (int i = 0; i < segments; i++)
            {
                Quaternion step = turn * Quaternion.Euler(0f, i * 360f / segments, 0f);
                batch.Add(Matrix4x4.TRS(globe.transform.position + at + step * Vector3.forward * r, step,
                    new Vector3(2f * Mathf.PI * r / segments * 1.04f, width, width)));
            }
        }
        for (int i = 0; i < 4; i++) Circle(lines, Vector3.zero, Quaternion.Euler(0f, i * 45f, 0f) * Quaternion.Euler(90f, 0f, 0f), radius, .035f);
        foreach (float latitude in new[] { -50f, -25f, 0f, 25f, 50f })
        {
            float a = latitude * Mathf.Deg2Rad;
            Circle(lines, Vector3.up * Mathf.Sin(a) * radius, Quaternion.identity, Mathf.Cos(a) * radius, .035f);
        }
        Quaternion tilt = Quaternion.Euler(24f, 0f, 12f);
        Circle(orbit, Vector3.zero, tilt, radius * 1.5f, .07f);
        orbit.Add(Matrix4x4.TRS(globe.transform.position + tilt * Vector3.forward * radius * 1.5f, tilt, Vector3.one * .34f));
        foreach (Renderer r in new[] { globe.Merged("Hologram globe", PrimitiveType.Cube, lines, Cyan, true),
            globe.Merged("Hologram orbit", PrimitiveType.Cube, orbit, Amber, true) })
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        globe.gameObject.AddComponent<Spin>().speed = 9f;
    }

    private const float HologramHeight = 8.6f;

    // The top: a landing ring in the middle and a red beacon blinking at each corner
    private void RoofMarkings(Bounds b, List<Matrix4x4> trims)
    {
        float top = b.max.y + .022f;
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
            Vector3 at = new Vector3(b.center.x + sx * (b.extents.x - .35f), b.max.y + .08f, b.center.z + sz * (b.extents.z - .35f));
            Blink(Box("Roof beacon", at, new Vector3(.2f, .16f, .2f), Red, lit: true), Red, 2.4f, beacon++ * .25f);
        }
    }
}
