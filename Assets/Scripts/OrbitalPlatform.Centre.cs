using System.Collections.Generic;
using UnityEngine;

// Orbit's central command structure (the StarterAssets Structure_Prefab in the Environment prefab):
// a two-storey block whose deck is 7.38 m up, reached by the big stair on its north-east side, with a
// roof block on top at 11.07 m. Two parts:
// - The jump pad (gameplay, built with the maintenance routes in Manager.Awake on every peer, before
//   navigation): one pad on the ground in the open pocket west of the structure, on team 0's
//   (south-west) side, since the stair up is on team 1's side. It throws a pilot onto the roof block's
//   west edge. The roof has no cover and you can drop off anywhere. Domination B and the middle Golden
//   Cap site stand on the ground under the deck, so neither can be played from up there. Bots get a
//   link up and one back down (BotNavigation.Links); a Golden Cap carrier can't use it (Player).
// - The visual pass (cosmetic, from Dress in MapLook): panel seams, grooves, kick plates, copings and
//   service hatches on the structure's walls, glowing trims along its floor edges and wall tops,
//   ceiling lamps under the decks, deck plate seams, and a landing ring with beacons on the roof
//   block. Read from the structure's own renderers, so it follows the scene. A few merged renderers.
public partial class OrbitalPlatform
{
    // World point on the roof block, 1.6 m in from its west edge: room to stop, and the bots' drop
    // link (2 m back toward the pad) goes off the edge
    private static readonly Vector3 CentreLanding = new Vector3(7.6f, 11.07f, 17.6f);
    private const float CentrePadSpeed = 23f;

    private void BuildCentrePad(int layer)
    {
        Physics.SyncTransforms();
        Vector3 landing = CentreLanding;
        if (!Physics.Raycast(landing + Vector3.up * 3f, Vector3.down, out RaycastHit roof, 4f, ~0, QueryTriggerInteraction.Ignore) ||
            Mathf.Abs(roof.point.y - landing.y) > .5f)
        {
            Debug.LogWarning("Orbit: no roof found for the centre jump pad");
            return;
        }
        landing.y = roof.point.y;
        foreach (Vector2 c in new[] { new Vector2(-1.5f, 17.6f), new Vector2(-.5f, 17.6f), new Vector2(-2.5f, 17.6f), new Vector2(-1.5f, 16.4f), new Vector2(-1.5f, 18.8f) })
        {
            Vector3 at = new Vector3(c.x, 0f, c.y);
            if (Physics.CheckBox(at + Vector3.up * 1.2f, new Vector3(1.6f, 1f, 1.6f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore) ||
                !Physics.Raycast(at + Vector3.up * 3f, Vector3.down, out RaycastHit floor, 4f, ~0, QueryTriggerInteraction.Ignore) ||
                floor.point.y > .5f)
                continue;
            at.y = floor.point.y;
            float yaw = Mathf.Atan2(landing.x - at.x, landing.z - at.z) * Mathf.Rad2Deg;
            Quaternion facing = Quaternion.Euler(0f, yaw, 0f);
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            void Plate(Color tint, Vector3 offset, Vector3 size, float turn = 0f)
                => serviceAssets.Add(PrimitiveType.Cube, tint, toLocal * Matrix4x4.TRS(at + facing * offset, Quaternion.Euler(0f, yaw + turn, 0f), size));

            var glow = new List<Matrix4x4>();
            void Glow(Vector3 offset, Vector3 size, float turn = 0f)
                => glow.Add(Matrix4x4.TRS(at + facing * offset, Quaternion.Euler(0f, yaw + turn, 0f), size));

            Plate(HullDark, new Vector3(0f, .015f, 0f), new Vector3(3.2f, .03f, 3.2f));
            foreach (int edge in new[] { -1, 1 })
            {
                Glow(new Vector3(edge * 1.5f, .035f, 0f), new Vector3(.14f, .012f, 3.1f));
                Glow(new Vector3(0f, .036f, edge * 1.5f), new Vector3(2.86f, .012f, .14f));
            }
            foreach (float v in new[] { -.55f, .35f })
            foreach (int side in new[] { -1, 1 })
                Plate(Amber, new Vector3(side * .3f, .038f, v), new Vector3(.16f, .012f, .9f), -side * 35f);

            var trigger = new GameObject("Centre Launch Pad") { layer = layer };
            trigger.transform.SetParent(transform, true);
            trigger.transform.position = at;
            BoxCollider box = trigger.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = Vector3.up * .5f;
            box.size = new Vector3(3f, 1f, 3f);
            OutbreakLaunchPad pad = trigger.AddComponent<OutbreakLaunchPad>();
            pad.LaunchVelocity = Vector3.up * CentrePadSpeed;
            pad.Landing = landing;
            pad.BotLink = true;
            Merged("Centre pad lights", PrimitiveType.Cube, glow, Cyan, true);
            return;
        }
        Debug.LogWarning("Orbit: no clear spot for the centre jump pad");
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

    private void BuildCentreDetail()
    {
        Transform structure = null;
        foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            if ((structure = FindNamed(root.transform, "Structure_Prefab")) != null) break;
        if (structure == null) return;

        var trims = new List<Matrix4x4>();
        var lamps = new List<Matrix4x4>();
        bool haveRoof = false;
        Bounds roof = default;
        foreach (MeshRenderer r in structure.GetComponentsInChildren<MeshRenderer>())
        {
            if (r.transform == structure || !r.enabled) continue;
            Bounds b = r.bounds;
            float thin = Mathf.Min(b.size.x, b.size.z);
            if (thin < .7f) WallDetail(b, trims);
            else if (b.size.y <= 2.5f) SlabDetail(b, trims, lamps);
            else
            {
                BlockDetail(b, trims);
                if (!haveRoof || b.max.y > roof.max.y) roof = b;
                haveRoof = true;
            }
        }
        if (haveRoof) RoofMarkings(roof, trims);
        serviceAssets.Flush(this, "Command structure");
        if (trims.Count > 0) Merged("Command structure trims", PrimitiveType.Cube, trims, Cyan, true);
        if (lamps.Count > 0) Merged("Command structure lamps", PrimitiveType.Cube, lamps, WorkLight, true);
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

        Detail(Frame, P(0f, b.max.y + .04f, 0f), Size(length + .04f, .08f, thick + .08f));
        if (b.size.y < 1.5f) return;
        int bays = Mathf.Max(1, Mathf.RoundToInt(length / 2.4f));
        foreach (int side in new[] { -1, 1 })
        {
            float face = side * (thick * .5f + .007f);
            for (int k = 1; k < bays; k++)
                Detail(HullDark, P(-length * .5f + k * length / bays, b.center.y, face), Size(.06f, b.size.y - .16f, .014f));
            for (float y = b.min.y + 1.845f; y < b.max.y - .4f; y += 1.845f)
                Detail(HullDark, P(0f, y, face), Size(length - .04f, .05f, .014f));
            if (b.min.y < .1f)
            {
                Detail(Frame, P(0f, .16f, face + side * .004f), Size(length - .02f, .32f, .02f));
                if (b.size.y > 3f)
                    for (int k = 0; k < bays; k += 2)
                    {
                        float l = -length * .5f + (k + .5f) * length / bays;
                        Detail(HullDark, P(l, 1.35f, face), Size(.72f, .9f, .02f));
                        Detail(Amber, P(l + .22f, 1.9f, face), Size(.16f, .06f, .024f));
                    }
            }
            if (b.max.y > 6f) trims.Add(Matrix4x4.TRS(P(0f, b.max.y - .14f, face + side * .006f), Quaternion.identity, Size(length - .02f, .05f, .02f)));
        }
    }

    // A floor slab: glowing trims along its edges, deck plate seams on top, and ceiling lamps under it
    // where there's room below
    private void SlabDetail(Bounds b, List<Matrix4x4> trims, List<Matrix4x4> lamps)
    {
        Vector3 c = b.center, s = b.size;
        float trimY = b.max.y - .16f;
        foreach (int side in new[] { -1, 1 })
        {
            trims.Add(Matrix4x4.TRS(new Vector3(c.x, trimY, c.z + side * (s.z * .5f + .012f)), Quaternion.identity, new Vector3(s.x, .06f, .02f)));
            trims.Add(Matrix4x4.TRS(new Vector3(c.x + side * (s.x * .5f + .012f), trimY, c.z), Quaternion.identity, new Vector3(.02f, .06f, s.z)));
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
    private void BlockDetail(Bounds b, List<Matrix4x4> trims)
    {
        Vector3 c = b.center, s = b.size;
        foreach (int side in new[] { -1, 1 })
        {
            float zFace = c.z + side * (s.z * .5f + .007f), xFace = c.x + side * (s.x * .5f + .007f);
            for (float y = b.min.y + .62f; y < b.max.y - .3f; y += .62f)
            {
                Detail(HullDark, new Vector3(c.x, y, zFace), new Vector3(s.x - .04f, .05f, .014f));
                Detail(HullDark, new Vector3(xFace, y, c.z), new Vector3(.014f, .05f, s.z - .04f));
            }
            trims.Add(Matrix4x4.TRS(new Vector3(c.x, b.max.y - .12f, zFace + side * .006f), Quaternion.identity, new Vector3(s.x, .06f, .02f)));
            trims.Add(Matrix4x4.TRS(new Vector3(xFace + side * .006f, b.max.y - .12f, c.z), Quaternion.identity, new Vector3(.02f, .06f, s.z)));
        }
    }

    // The top: a landing ring round the jump pad's landing (when it's on this block) and a red beacon
    // blinking at each corner
    private void RoofMarkings(Bounds b, List<Matrix4x4> trims)
    {
        float top = b.max.y + .008f;
        Vector3 ring = new Vector3(CentreLanding.x, top, CentreLanding.z);
        if (!b.Contains(new Vector3(ring.x, b.center.y, ring.z))) ring = new Vector3(b.center.x, top, b.center.z);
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
