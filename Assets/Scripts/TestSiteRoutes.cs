// Test Site 07 only. Identical solid geometry for the editor build, preview and all peers
// loading a scene saved before the route pass. Install before the host collects navigation.
// Also the two tower jump pads up to the shot cab's deck, a collider on the deck's top rail, and
// invisible side-rail colliders on the workshop's two kit stairs.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class TestSiteRoutes
{
    private const string Group = "Survey routes";
    public const float DeckHeight = 1.75f;
    public const float DeckBack = 32.5f;
    public const float DeckFront = 38.75f;
    public const float DeckZ = (DeckBack + DeckFront) * .5f;
    public const float Depth = DeckFront - DeckBack;
    public const float TakeoffZ = DeckFront - .42f;
    public const float StairStart = DeckBack - 6 * .4f;
    public const float DeckX = 36.5f;
    // Local to the workshop. Leave a full 2 m to turn north at the top of the indoor flight.
    public const float WorkshopStairX = 11.7f;
    public const float WorkshopLandingX = WorkshopStairX + 8f;
    public const float WorkshopWallX = 21.7f;
    // The shot cab's deck top (world) and where on it the pads land: 2.9 m out from the tower's
    // middle (square distance), between the cab (2.1 m) and the deck's rail (3.95 m, 1.06 m tall), on
    // the side facing the pad. 24 m/s up peaks about 3.3 m over the deck and comes down steeply, so
    // the body clears the rail by 0.2 m or more (22.5 m/s and 3.1 m out brushed it)
    public const float TowerDeckTop = 10.95f;
    public const float TowerLandingReach = 2.9f;
    public const float TowerPadSpeed = 24f;
    private static readonly Vector3 TowerBase = new Vector3(60f, 0f, 45f);

    public static Transform Install(Scene scene)
    {
        if (scene.name != "Test Site 07") return null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name != "Map") continue;
            Transform site = root.transform.Find("Test Site 07");
            if (site == null) continue;
            Transform existing = site.Find(Group);
            if (existing != null)
            {
                // A scene saved by the kit keeps the pads but not their (unserialized) launch data
                foreach (OutbreakLaunchPad pad in existing.GetComponentsInChildren<OutbreakLaunchPad>(true)) ConfigureTowerPad(pad);
                return existing;
            }
            Build(site);
            return site.Find(Group);
        }
        return null;
    }

    // Where a pad at this spot lands: the point of the deck's ring facing it
    private static Vector3 TowerLanding(Vector3 pad)
    {
        Vector3 reach = new Vector3(pad.x - TowerBase.x, 0f, pad.z - TowerBase.z);
        float square = Mathf.Max(Mathf.Abs(reach.x), Mathf.Abs(reach.z));
        if (square < .01f) reach = Vector3.back;
        else reach *= TowerLandingReach / square;
        return new Vector3(TowerBase.x + reach.x, TowerDeckTop, TowerBase.z + reach.z);
    }

    private static void ConfigureTowerPad(OutbreakLaunchPad pad)
    {
        pad.LaunchVelocity = Vector3.up * TowerPadSpeed;
        pad.Landing = TowerLanding(pad.transform.position);
        pad.BotLink = true;
    }

    private static void Build(Transform site)
    {
        // Also align the checked-in scene until the next kit rebuild. Match only
        // the original street props, leaving identical yard props alone.
        foreach (string half in new[] { "South", "North" })
        {
            Transform street = site.Find(half);
            if (street == null) continue;
            bool south = half == "South";
            foreach (Transform prop in street)
            {
                Vector3 at = prop.position;
                float x = south ? at.x : 120f - at.x;
                float z = south ? at.z : 90f - at.z;
                if (prop.name.StartsWith("Jersey Barrier", System.StringComparison.Ordinal) &&
                    Mathf.Abs(x - 85f) < .01f && Mathf.Abs(z - 30.6f) < .01f)
                    prop.position = new Vector3(south ? 86.6f : 33.4f, at.y, south ? 27.8f : 62.2f);
                if (prop.name.StartsWith("Car Turquoise", System.StringComparison.Ordinal) &&
                    Mathf.Abs(x - 40.5f) < .01f && Mathf.Abs(z - 31f) < .01f)
                    prop.position = new Vector3(south ? 42f : 78f, at.y, at.z);
                if (prop.name.StartsWith("Pickup Truck", System.StringComparison.Ordinal) &&
                    Mathf.Abs(x - 80.5f) < .01f && Mathf.Abs(z - 27.6f) < .01f)
                    prop.position = new Vector3(south ? 79.2f : 40.8f, at.y, at.z);
            }
        }

        // The kit already ships these instanced materials. Reuse them even on WebGL.
        Transform ground = site.Find("Ground");
        var palette = new Dictionary<string, Material>();
        foreach (string block in new[] { "Block Concrete", "Block Sidewalk", "Slab Asphalt", "Slab Paint", "Slab Yellow" })
        {
            Transform tile = ground.Find(block);
            if (tile == null)
            {
                Debug.LogError($"Test Site 07 missing {block}. Check survey route materials.");
                continue;
            }
            palette[block.Substring(block.IndexOf(' ') + 1)] = tile.GetComponent<MeshRenderer>().sharedMaterial;
        }
        var parent = new GameObject(Group);
        SceneManager.MoveGameObjectToScene(parent, site.gameObject.scene);
        parent.transform.SetParent(site, false);
        int layer = LayerMask.NameToLayer("Ground");
        Mesh cube = null;

        // The first solid supplies Unity's unit mesh. All remaining pieces use the same
        // mesh, with colliders only on the actual steps, cover and landing surfaces.
        Transform Box(string name, string finish, Vector3 centre, Vector3 size, bool solid = true, float yaw = 0f)
        {
            GameObject part;
            if (cube == null)
            {
                part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                cube = part.GetComponent<MeshFilter>().sharedMesh;
            }
            else
            {
                part = new GameObject();
                part.AddComponent<MeshFilter>().sharedMesh = cube;
                part.AddComponent<MeshRenderer>();
                if (solid) part.AddComponent<BoxCollider>();
            }
            part.name = name;
            part.layer = layer;
            if (part.scene != parent.scene) SceneManager.MoveGameObjectToScene(part, parent.scene);
            part.transform.SetParent(parent.transform, false);
            part.transform.SetPositionAndRotation(centre, Quaternion.Euler(0f, yaw, 0f));
            part.transform.localScale = size;
            MeshRenderer renderer = part.GetComponent<MeshRenderer>();
            if (palette.TryGetValue(finish, out Material material)) renderer.sharedMaterial = material;
            if (!solid) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part.transform;
        }

        void Stripe(Vector3 centre, float width, float depth, float yaw = 0f)
            => Box("Route paint", "Paint", centre, new Vector3(width, .012f, depth), false, yaw);

        void Arrow(Vector3 centre, float yaw)
        {
            foreach (int side in new[] { -1, 1 })
                Stripe(centre + Quaternion.Euler(0f, yaw, 0f) * new Vector3(side * .235f, 0f, 0f),
                    .56f, .12f, yaw + side * 32f);
        }

        // Tower jump pads: one in front of the test tower on each team's side of the courtyard,
        // launching onto the edge of the shot cab's deck (10.95 m). Only the deck's top rail is solid
        // (below), so you jump it to drop off. Bots get a link up the pad and one back down
        // (BotNavigation.Links). A Golden Cap carrier can't use them (Player.FindLaunchPad).
        // The courtyard is full of cover, so search a ring round the tower (nearest the south-north
        // axis first) for a spot that is clear on the south side and, turned half round the tower
        // like the rest of the map, on the north side too.
        Physics.SyncTransforms();
        bool Clear(Vector3 spot, out float floorY)
        {
            floorY = 0f;
            if (Physics.CheckBox(spot + Vector3.up * 1.2f, new Vector3(1.6f, 1f, 1.6f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore) ||
                !Physics.Raycast(spot + Vector3.up * 3f, Vector3.down, out RaycastHit floor, 4f, ~0, QueryTriggerInteraction.Ignore) ||
                floor.point.y > .6f)
                return false;
            floorY = floor.point.y;
            return true;
        }
        void Pad(Vector3 at)
        {
            var trigger = new GameObject("Tower Launch Pad") { layer = layer };
            trigger.transform.SetParent(parent.transform, false);
            trigger.transform.position = at;
            ConfigureTowerPad(trigger.AddComponent<OutbreakLaunchPad>());
        }
        // The deck's top rail (TestSite07.Props: 8 m long, 1.4 m over the tower's 10.4 m legs, 3.95 m
        // out) gets a collider so you can't walk off through it; the posts and the gap under the rail
        // stay open to shots. Bots jump it on their way down (BotNavigation.Links).
        // (the courtyard's own tower; another stands far off in the backdrop)
        Transform tower = null;
        foreach (Transform prop in site.GetComponentsInChildren<Transform>(true))
            if (prop.name == "Test Tower" && (prop.position - TowerBase).sqrMagnitude < 4f) { tower = prop; break; }
        if (tower != null)
            for (int side = 0; side < 4; side++)
            {
                Quaternion q = Quaternion.Euler(0f, side * 90f, 0f);
                var rail = new GameObject("Tower rail collider") { layer = layer };
                rail.transform.SetParent(parent.transform, false);
                rail.transform.SetPositionAndRotation(tower.TransformPoint(q * new Vector3(0f, 11.8f, 3.95f)), tower.rotation * q);
                rail.AddComponent<BoxCollider>().size = new Vector3(8.1f, .12f, .12f);
            }
        else Debug.LogWarning("Test Site 07: no Test Tower found for its rail colliders");
        // The rail colliders above count in the flights
        Physics.SyncTransforms();
        bool placed = false;
        // First a spot whose launches all land, from anywhere on the pad (OutbreakLaunchPad.FlightClear,
        // which the tower's legs, deck edge and rail rule out close in); failing that, any clear floor
        foreach (bool flights in new[] { true, false })
        foreach (float radius in new[] { 7.5f, 8.5f, 9.5f, 6.5f, 10.5f })
        {
            for (int k = 0; k <= 12 && !placed; k++)
            {
                float angle = (k % 2 == 0 ? 1f : -1f) * ((k + 1) / 2) * 12f * Mathf.Deg2Rad;
                Vector3 offset = new Vector3(Mathf.Sin(angle), 0f, -Mathf.Cos(angle)) * radius;
                Vector3 south = TowerBase + offset, north = TowerBase - offset;
                if (!Clear(south, out float southY) || !Clear(north, out float northY)) continue;
                south.y = southY;
                north.y = northY;
                if (flights && (!OutbreakLaunchPad.FlightClear(south, TowerLanding(south), TowerPadSpeed, true) ||
                    !OutbreakLaunchPad.FlightClear(north, TowerLanding(north), TowerPadSpeed, true)))
                    continue;
                Pad(south);
                Pad(north);
                placed = true;
            }
            if (placed) break;
        }
        if (!placed) Debug.LogWarning("Test Site 07: no clear spot for the tower jump pads");

        // Stencilled numerals face the opposite landing. No runtime fonts or canvases.
        void Number(int id, Vector3 face, int sign)
        {
            int mask = id == 1 ? 6 : id == 2 ? 91 : id == 3 ? 79 : 102;
            for (int bit = 0; bit < 7; bit++)
            {
                if ((mask & (1 << bit)) == 0) continue;
                bool bar = bit == 0 || bit == 3 || bit == 6;
                float dx = bar ? 0f : bit <= 2 ? -.13f : .13f;
                float dy = bar ? (bit == 0 ? .26f : bit == 3 ? -.26f : 0f) :
                    bit == 1 || bit == 5 ? .13f : -.13f;
                Box("Station " + id, "Paint", face + new Vector3(sign * dx, dy, 0f),
                    bar ? new Vector3(.22f, .05f, .012f) : new Vector3(.05f, .21f, .012f), false);
            }
        }

        int station = 0;
        // Parallel crossings outside the courtyard. The 2 m decks leave 1.5 m on
        // either side of the 5 m pavement. The centre stays open for lateral traffic.
        foreach (float x in new[] { DeckX, 120f - DeckX })
        foreach (int sign in new[] { 1, -1 })
        {
            float z = sign > 0 ? DeckZ : 90f - DeckZ;
            float yaw = sign > 0 ? 0f : 180f;
            Box("Survey stand", "Concrete", new Vector3(x, DeckHeight / 2f, z), new Vector3(2f, DeckHeight, Depth));
            for (int i = 0; i < 6; i++)
            {
                float top = .25f * (i + 1);
                float stepZ = z - sign * (Depth * .5f + 2.2f - i * .4f);
                Box("Survey step", "Sidewalk", new Vector3(x, top / 2f, stepZ), new Vector3(2f, top, .4f));
            }
            float face = z + sign * Depth * .5f;
            Box("Survey belt", "Asphalt", new Vector3(x, 1.18f, z), new Vector3(2.024f, .74f, Depth + .024f), false);
            Box("Survey lip", "Yellow", new Vector3(x, 1.65f, z), new Vector3(2.036f, .12f, Depth + .036f), false);
            Number(++station, new Vector3(x, 1.18f, face + sign * .024f), sign);
            foreach (int side in new[] { -1, 1 })
            {
                Box("Steel corner", "Sidewalk", new Vector3(x + side * .92f, .91f, face - sign * .06f),
                    new Vector3(.22f, 1.32f, .18f), false);
                Box("Access panel", "Asphalt", new Vector3(x + side * 1.01f, .49f, z),
                    new Vector3(.026f, .5f, 1.38f), false);
                Box("Latch", "Yellow", new Vector3(x + side * 1.031f, .5f, z + .47f),
                    new Vector3(.022f, .18f, .075f), false);
                Stripe(new Vector3(x + side * .84f, DeckHeight + .012f, z), .075f, Depth - .2f);
            }
            Arrow(new Vector3(x, DeckHeight + .012f, face - sign * 1.47f), yaw);
            Arrow(new Vector3(x, DeckHeight + .012f, face - sign * .88f), yaw);
            Box("Takeoff line", "Yellow", new Vector3(x, DeckHeight + .012f, face - sign * .42f),
                new Vector3(1.54f, .012f, .13f), false);
        }

        // A short return on the outside of each blast wall shields the street entry
        // without enclosing B. A low end lets a pilot crouch, vault or peel outside.
        foreach (int sign in new[] { 1, -1 })
        {
            float x = sign > 0 ? 45.4f : 74.6f;
            float z = sign > 0 ? 41.95f : 48.05f;
            Box("Courtyard return", "Concrete", new Vector3(x, .78f, z), new Vector3(.76f, 1.26f, 2f));
            Box("Return cap", "Sidewalk", new Vector3(x, 1.45f, z), new Vector3(.8f, .08f, 2.04f), false);
            Stripe(new Vector3(x, 1.505f, z), .12f, 1.7f);

            // A lower foothold at the rounded end of each trailer makes its flat roof
            // accessible without asking pilots to clear the entire 2.6 m in one jump.
            float trailerX = sign > 0 ? 3.5f : 116.5f;
            float end = sign > 0 ? 47.3f : 42.7f;
            Box("Trailer locker", "Asphalt", new Vector3(trailerX, .55f, end), new Vector3(1.9f, 1.1f, 1.6f));
            Box("Locker lid", "Yellow", new Vector3(trailerX, 1.07f, end), new Vector3(1.94f, .09f, 1.64f), false);
            float front = end + sign * .82f;
            Box("Locker door", "Concrete", new Vector3(trailerX, .54f, front), new Vector3(1.66f, .77f, .032f), false);
            foreach (float side in new[] { -.64f, .64f })
                Box("Locker catch", "Yellow", new Vector3(trailerX + side, .54f, front + sign * .03f),
                    new Vector3(.085f, .26f, .036f), false);
            // Face the approach from the alley, below the roof sightline.
            for (int i = 0; i < 2; i++)
            foreach (int side in new[] { -1, 1 })
            {
                Transform mark = Box("Climb mark", "Paint", new Vector3(trailerX + side * .17f, .4f + i * .24f, front + sign * .026f),
                    new Vector3(.37f, .065f, .012f), false);
                mark.rotation = Quaternion.Euler(0f, 0f, -side * 26f);
            }
            Arrow(new Vector3(trailerX, 1.13f, end), sign > 0 ? 180f : 0f);
        }

        // Match the two 3 m openings in each yard fence. Keep the stepping stones
        // and the actual gaps clear. These flank marks have no collision.
        foreach (float gate in new[] { 8.5f, 22.5f })
        foreach (float edge in new[] { gate - 1.15f, gate + 1.15f })
        {
            Stripe(new Vector3(edge, .045f, 13f), .15f, 1.65f);
            Stripe(new Vector3(120f - edge, .045f, 77f), .15f, 1.65f);
        }

        // Mark the existing ground-level bypasses at each courtyard mouth.
        foreach (int sign in new[] { 1, -1 })
        foreach (float lane in new[] { 50f, 70f })
        {
            Arrow(new Vector3(lane, .165f, sign > 0 ? 36.3f : 53.7f), sign > 0 ? 0f : 180f);
        }

        // The workshop's outside stair remains intact. Open one 2 m bay opposite
        // the trailer, leaving the other rails in place along the exposed edge.
        Transform landmarks = site.Find("Landmarks");
        foreach (Transform building in landmarks)
        {
            if (!building.name.StartsWith("Radio Workshop", System.StringComparison.Ordinal)) continue;
            // The shipped workshop predates the landing. Only move its original indoor flight.
            // Rebuilt kits already carry the new flight position and their own floor mesh.
            foreach (Transform stair in building)
            {
                if (!stair.name.StartsWith("Stair", System.StringComparison.Ordinal) ||
                    (stair.localPosition - new Vector3(12.4f, 0f, 1.65f)).sqrMagnitude > .001f) continue;
                stair.localPosition = new Vector3(WorkshopStairX, 0f, 1.65f);
                float end = WorkshopWallX;
                // Intermediate kit builds already filled the final 1.3 m.
                Transform collision = building.Find("Collision");
                if (collision != null)
                    foreach (BoxCollider slab in collision.GetComponents<BoxCollider>())
                        if ((slab.center - new Vector3(21.05f, 4.35f, 1.625f)).sqrMagnitude < .001f)
                            end = slab.center.x - slab.size.x * .5f;
                Box("Workshop stair landing", "Sidewalk",
                    building.TransformPoint(new Vector3((WorkshopLandingX + end) * .5f, 4.35f, 1.625f)),
                    new Vector3(end - WorkshopLandingX, .3f, 2.65f));
                break;
            }
            // Stair side rails: the kit's rails are visual only, so add an invisible 1 m collider along
            // each side of both workshop stairs (the same standard as Downtown's stairs), after the
            // indoor flight has moved. Values match TestSite07.Props: rises 4.5 m over 8 m along local
            // +z, 2.6 m wide, rails at x +/-1.25.
            float slope = Mathf.Atan2(4.5f, 8f) * Mathf.Rad2Deg;
            foreach (Transform stair in building)
            {
                if (!stair.name.StartsWith("Stair", System.StringComparison.Ordinal)) continue;
                foreach (float x in new[] { -1.25f, 1.25f })
                {
                    var rail = new GameObject("Stair rail collider") { layer = layer };
                    rail.transform.SetParent(parent.transform, false);
                    rail.transform.SetPositionAndRotation(stair.TransformPoint(new Vector3(x, 2.8f, 4f)),
                        stair.rotation * Quaternion.Euler(-slope, 0f, 0f));
                    rail.AddComponent<BoxCollider>().size = new Vector3(.1f, 1f, Mathf.Sqrt(4.5f * 4.5f + 8f * 8f));
                }
            }
            // Paint the turn on the flat landing, beyond the stair's side rails.
            Arrow(building.TransformPoint(new Vector3(20.7f, 4.512f, 1.65f)), 0f);
            Arrow(building.TransformPoint(new Vector3(20.7f, 4.512f, 2.35f)), 0f);
            foreach (Transform rail in building)
            {
                if (!rail.name.StartsWith("Railing 2m", System.StringComparison.Ordinal) ||
                    (rail.position - new Vector3(111.45f, 4.5f, 47.05f)).sqrMagnitude > .01f) continue;
                rail.gameObject.SetActive(false);
                Stripe(new Vector3(111.36f, 4.512f, 47.05f), .16f, 1.94f);
                Arrow(new Vector3(115.95f, 2.615f, 47.05f), -90f);
                Arrow(new Vector3(110.72f, 4.512f, 47.05f), 90f);
                return;
            }
        }
        Debug.LogWarning("Test Site 07 workshop rail moved. Check the balcony approach.");
    }
}
