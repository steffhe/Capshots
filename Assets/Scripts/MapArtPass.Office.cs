using UnityEngine;

// Office wing colours (runs on every peer at load, cosmetic, no colliders, layout untouched): each of
// the four wings round the courtyard gets its own accent, a waist band and a top trim on the exposed
// faces of its full-height walls, so a screenshot shows which wing it was taken in. North teal, west
// plum (with the narrow corridor down to the south wing), east amber, south green. Wing rectangles are
// Tools/OfficeMap/layout.py's SLABS in world metres. Rooms, room numbers and signs don't change.
// Skirting, wall items, desk props, ceiling fixtures, contact shading, the garden and the streets below
// are in MapArtPass.OfficeDetail.cs.
public sealed partial class MapArtPass
{
    private static readonly Color[] WingColors =
    {
        new Color(.36f, .66f, .66f),
        new Color(.58f, .42f, .70f),
        new Color(.90f, .60f, .26f),
        new Color(.44f, .66f, .38f),
    };

    // 0 north, 1 west, 2 east, 3 south, -1 courtyard or outside
    private static int OfficeWing(Vector3 p)
    {
        float x = p.x, z = p.z;
        if (x < -50.04f || x > 50.04f || z < -41.4f || z > 41.4f) return -1;
        if (z > 18.44f) return x >= -7.96f ? 0 : -1;
        if (z > -21.08f)
        {
            if (x >= -7.96f && x <= 11.88f && z > -10.6f) return 1;
            if (x >= 9.32f && x <= 11.88f) return 1;
            if (x >= 30.12f) return 2;
            return -1;
        }
        return 3;
    }

    private void OfficeWingTrim(OfficeMapData.Box b, string name)
    {
        if (name != "wall" && name != "grey_wall") return;
        if (b.center.y - b.size.y * .5f > .2f || b.center.y + b.size.y * .5f < 3f) return;
        for (int side = 0; side < 4; side++)
        {
            if (!Face(b, side, out Vector3 face, out Quaternion q, out float width) || width < .6f) continue;
            int wing = OfficeWing(face + q * Vector3.forward * .5f);
            if (wing < 0 || !ClearFace(face, q, width, b.size.y)) continue;
            StaticGeometry batch = Batch(face);
            Color color = WingColors[wing];
            Panel(batch, color, face, q, 0f, 1.05f - b.center.y, .006f, width - .02f, .12f, .012f);
            Panel(batch, color, face, q, 0f, 3.1f - b.center.y, .006f, width - .02f, .08f, .012f);
        }
    }
}
