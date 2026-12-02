using System.Collections.Generic;
using UnityEngine;

// The map's own edge along its boundary walls, so the boundary reads as part of the place rather
// than only as a force field (which BoundaryField now shows mostly when the player is near it).
// Built by BoundaryField once its panels are laid out, just behind each panel, inside the wall's
// collider or beyond it, so nothing here narrows the play area:
//  - Downtown: roadworks: concrete barriers with a mesh fence on them, striped boards and cones.
//  - Proving Ground (Map 2): the deck's railing: posts, two rails, a kick plate and a glowing strip.
//  - Test Site 07: a perimeter fence: posts, rails, wires, barbed wire, and concrete blocks with
//    hazard stripes.
// Where a building stands against the wall (the ground just behind the panel is well above the
// field's foot), that stretch is left out. Scenery only: merged by colour, no colliders, no shadows.
public class BoundaryEdge : SetDressing
{
    private enum Style { None, Roadworks, Railing, Fence }

    private static readonly Color Ink = new Color(0.118f, 0.157f, 0.208f), Slate = new Color(0.290f, 0.345f, 0.412f);
    private static readonly Color Steel = new Color(0.424f, 0.478f, 0.545f), Mist = new Color(0.596f, 0.647f, 0.706f);
    private static readonly Color Haze = new Color(0.765f, 0.800f, 0.839f), Light = new Color(0.890f, 0.910f, 0.933f);
    private static readonly Color Ochre = new Color(0.804f, 0.682f, 0.431f), Rose = new Color(0.722f, 0.447f, 0.420f);
    private static readonly Color Cone = new Color(0.93f, 0.48f, 0.22f), Cyan = new Color(0.12f, 0.91f, 1f);

    private readonly Dictionary<(PrimitiveType, Color, bool), List<Matrix4x4>> batches = new Dictionary<(PrimitiveType, Color, bool), List<Matrix4x4>>();

    // The current stretch's frame: a point along the panel, its direction, and outwards (away from play)
    private Vector3 along, outward;
    private Quaternion facing;

    public static void Build(BoundaryField field, List<BoundaryPanel> panels, List<float> bottoms)
    {
        Style style = StyleFor(field.gameObject.scene.name);
        if (style == Style.None) return;
        BoundaryEdge edge = new GameObject("Boundary Edge").AddComponent<BoundaryEdge>();
        edge.transform.SetParent(field.transform, true);
        for (int i = 0; i < panels.Count; i++) edge.Lay(style, panels[i], bottoms[i]);
        foreach (KeyValuePair<(PrimitiveType, Color, bool), List<Matrix4x4>> batch in edge.batches)
        {
            Renderer r = edge.Merged("Boundary Edge " + batch.Key.Item1, batch.Key.Item1, batch.Value, batch.Key.Item2, batch.Key.Item3);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
    }

    private static Style StyleFor(string scene)
    {
        switch (scene)
        {
            case "Downtown": return Style.Roadworks;
            case "Map 2": return Style.Railing;
            case "Test Site 07": return Style.Fence;
            default: return Style.None;
        }
    }

    private void Add(PrimitiveType type, Color color, Vector3 position, Vector3 scale, bool lit = false, Quaternion? rotation = null)
    {
        var key = (type, color, lit);
        if (!batches.TryGetValue(key, out List<Matrix4x4> list)) batches[key] = list = new List<Matrix4x4>();
        list.Add(Matrix4x4.TRS(position, rotation ?? facing, scale));
    }

    // The ground just behind the panel at a point along it, or null where something stands well above
    // the field's foot there (a building against the wall)
    private static float? GroundAt(Vector3 at, float top, float bottom)
    {
        Vector3 from = new Vector3(at.x, top - 0.5f, at.z);
        if (!Physics.Raycast(from, Vector3.down, out RaycastHit hit, top - bottom + 5f, ~0, QueryTriggerInteraction.Ignore)) return bottom;
        return hit.point.y > bottom + 1.2f ? (float?)null : hit.point.y;
    }

    private void Lay(Style style, BoundaryPanel panel, float bottom)
    {
        Vector3 a = new Vector3(panel.start.x, 0f, panel.start.z), b = new Vector3(panel.end.x, 0f, panel.end.z);
        float length = Vector3.Distance(a, b);
        if (length < 1f) return;
        along = (b - a) / length;
        outward = -panel.inward.normalized;
        facing = Quaternion.LookRotation(outward);
        float step = style == Style.Railing ? 2.5f : 3f;
        int count = Mathf.Max(1, Mathf.RoundToInt(length / step));
        step = length / count;
        for (int i = 0; i < count; i++)
        {
            float d = (i + 0.5f) * step;
            Vector3 mid = a + along * d + outward * (style == Style.Railing ? 0.15f : 0.4f);
            float? ground = GroundAt(mid, panel.top, bottom);
            if (!ground.HasValue) continue;
            Vector3 at = new Vector3(mid.x, ground.Value, mid.z);
            switch (style)
            {
                case Style.Roadworks: Roadworks(at, step, i); break;
                case Style.Railing: Railing(at, step, i); break;
                case Style.Fence: Fence(at, step, i); break;
            }
        }
    }

    private Vector3 Up(Vector3 at, float y) => at + Vector3.up * y;

    // A concrete barrier with a mesh fence clamped on top; every few a striped board and cones
    private void Roadworks(Vector3 at, float length, int i)
    {
        float w = length - 0.1f;
        Quaternion run = Quaternion.LookRotation(along);
        // (in the run's frame: x across, y up, z along the wall)
        Add(PrimitiveType.Cube, Haze, Up(at, 0.18f), new Vector3(0.7f, 0.36f, w), rotation: run);
        Add(PrimitiveType.Cube, Haze, Up(at, 0.6f), new Vector3(0.34f, 0.5f, w), rotation: run);
        Add(PrimitiveType.Cube, Mist, Up(at, 0.9f), new Vector3(0.24f, 0.12f, w), rotation: run);
        // The fence: posts at the ends, a frame and a fine mesh of wires
        Add(PrimitiveType.Cube, Steel, Up(at, 1.95f) - along * (w * 0.5f), new Vector3(0.07f, 2.1f, 0.07f), rotation: run);
        foreach (float y in new[] { 1.0f, 2.95f }) Add(PrimitiveType.Cube, Steel, Up(at, y), new Vector3(0.05f, 0.05f, w), rotation: run);
        for (float y = 1.25f; y < 2.9f; y += 0.25f) Add(PrimitiveType.Cube, Slate, Up(at, y), new Vector3(0.015f, 0.015f, w), rotation: run);
        for (float x = -w * 0.5f + 0.3f; x < w * 0.5f; x += 0.3f) Add(PrimitiveType.Cube, Slate, Up(at, 1.95f) + along * x, new Vector3(0.015f, 1.9f, 0.015f), rotation: run);
        if (i % 4 == 1)
        {
            // A striped board on the fence, facing the play area
            Vector3 board = Up(at, 1.6f) - outward * 0.12f;
            Add(PrimitiveType.Cube, Light, board, new Vector3(2.2f, 0.5f, 0.04f), rotation: Quaternion.LookRotation(-outward));
            for (int s = 0; s < 4; s++)
                Add(PrimitiveType.Cube, Rose, board + along * ((s - 1.5f) * 0.55f) - outward * 0.03f, new Vector3(0.22f, 0.62f, 0.02f), rotation: Quaternion.LookRotation(-outward) * Quaternion.Euler(0f, 0f, 40f));
        }
        if (i % 5 == 3)
        {
            Vector3 cone = at - outward * 0.75f + along * 0.6f;
            Add(PrimitiveType.Cube, Ink, Up(cone, 0.02f), new Vector3(0.45f, 0.04f, 0.45f), rotation: Quaternion.identity);
            Add(PrimitiveType.Cylinder, Cone, Up(cone, 0.3f), new Vector3(0.26f, 0.28f, 0.26f), rotation: Quaternion.identity);
            Add(PrimitiveType.Cylinder, Light, Up(cone, 0.38f), new Vector3(0.24f, 0.05f, 0.24f), rotation: Quaternion.identity);
        }
    }

    // The deck's railing: a post per bay, two rails, a kick plate and a glowing strip at its foot
    private void Railing(Vector3 at, float length, int i)
    {
        Quaternion run = Quaternion.LookRotation(along);
        Add(PrimitiveType.Cube, Steel, Up(at, 0.55f) - along * (length * 0.5f), new Vector3(0.09f, 1.1f, 0.09f), rotation: run);
        Add(PrimitiveType.Cube, Light, Up(at, 1.1f), new Vector3(0.08f, 0.07f, length), rotation: run);
        Add(PrimitiveType.Cube, Steel, Up(at, 0.6f), new Vector3(0.04f, 0.04f, length), rotation: run);
        Add(PrimitiveType.Cube, Slate, Up(at, 0.12f), new Vector3(0.05f, 0.24f, length), rotation: run);
        Add(PrimitiveType.Cube, Cyan, Up(at, 0.02f) - outward * 0.06f, new Vector3(0.05f, 0.04f, length), true, run);
    }

    // A perimeter fence: posts, a top rail, wires, barbed wire on outward arms, and every few bays
    // a concrete block at its foot with a hazard stripe
    private void Fence(Vector3 at, float length, int i)
    {
        Quaternion run = Quaternion.LookRotation(along);
        Vector3 post = at - along * (length * 0.5f);
        Add(PrimitiveType.Cylinder, Steel, Up(post, 1.3f), new Vector3(0.09f, 1.3f, 0.09f), rotation: Quaternion.identity);
        // An arm leaning outwards for the barbed wire
        Add(PrimitiveType.Cube, Steel, Up(post, 2.75f) + outward * 0.2f, new Vector3(0.05f, 0.5f, 0.05f), rotation: Quaternion.FromToRotation(Vector3.up, (Vector3.up + outward * 0.84f).normalized));
        Add(PrimitiveType.Cube, Steel, Up(at, 2.55f), new Vector3(0.06f, 0.06f, length), rotation: run);
        for (float y = 0.25f; y < 2.5f; y += 0.45f) Add(PrimitiveType.Cube, Slate, Up(at, y), new Vector3(0.015f, 0.015f, length), rotation: run);
        for (int k = 0; k < 2; k++)
            Add(PrimitiveType.Cube, Ink, Up(at, 2.8f + k * 0.15f) + outward * (0.2f + k * 0.12f), new Vector3(0.025f, 0.025f, length), rotation: run);
        if (i % 4 == 2)
        {
            Vector3 block = at - outward * 0.2f;
            Add(PrimitiveType.Cube, Mist, Up(block, 0.45f), new Vector3(1.6f, 0.9f, 0.8f), rotation: run * Quaternion.Euler(0f, 90f, 0f));
            Add(PrimitiveType.Cube, Ochre, Up(block, 0.72f), new Vector3(1.62f, 0.16f, 0.82f), rotation: run * Quaternion.Euler(0f, 90f, 0f));
        }
    }
}
