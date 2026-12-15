// Test Site 07 only. Identical solid geometry for the editor build, preview and all peers
// loading a scene saved before the route pass. Install before the host collects navigation.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class TestSiteRoutes
{
    private const string Group = "Survey routes";
    public const float DeckHeight = 1.75f;
    public const float DeckZ = 35.8f;
    public const float DeckX = 36.5f;

    public static Transform Install(Scene scene)
    {
        if (scene.name != "Test Site 07") return null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name != "Map") continue;
            Transform site = root.transform.Find("Test Site 07");
            if (site == null) continue;
            Transform existing = site.Find(Group);
            if (existing != null) return existing;
            Build(site);
            return site.Find(Group);
        }
        return null;
    }

    private static void Build(Transform site)
    {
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
        void Box(string name, string finish, Vector3 centre, Vector3 size, bool solid = true, float yaw = 0f)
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
        }

        void Stripe(Vector3 centre, float width, float depth, float yaw = 0f)
            => Box("Route paint", "Paint", centre, new Vector3(width, .012f, depth), false, yaw);

        void Arrow(Vector3 centre, float yaw)
        {
            foreach (int side in new[] { -1, 1 })
                Stripe(centre + Quaternion.Euler(0f, yaw, 0f) * new Vector3(side * .235f, 0f, 0f),
                    .56f, .12f, yaw + side * 32f);
        }

        // Parallel crossings outside the courtyard. The 2 m decks leave 1.5 m on
        // either side of the 5 m pavement. The centre stays open for lateral traffic.
        foreach (float x in new[] { DeckX, 120f - DeckX })
        foreach (int sign in new[] { 1, -1 })
        {
            float z = sign > 0 ? DeckZ : 90f - DeckZ;
            float yaw = sign > 0 ? 0f : 180f;
            Box("Survey stand", "Concrete", new Vector3(x, DeckHeight / 2f, z), new Vector3(2f, DeckHeight, 3.6f));
            for (int i = 0; i < 6; i++)
            {
                float top = .25f * (i + 1);
                float stepZ = z - sign * (4f - i * .4f);
                Box("Survey step", "Sidewalk", new Vector3(x, top / 2f, stepZ), new Vector3(2f, top, .4f));
            }
            // Dark recessed-looking belt and ochre end caps identify both landing faces.
            Box("Survey belt", "Asphalt", new Vector3(x, 1.29f, z), new Vector3(2.024f, .46f, 3.624f), false);
            Box("Survey lip", "Yellow", new Vector3(x, 1.62f, z), new Vector3(2.036f, .14f, 3.636f), false);
            foreach (int side in new[] { -1, 1 })
                Stripe(new Vector3(x + side * .84f, DeckHeight + .012f, z), .075f, 3.4f);
            Arrow(new Vector3(x, DeckHeight + .012f, z + sign * .45f), yaw);
            Arrow(new Vector3(x, DeckHeight + .012f, z + sign * 1.05f), yaw);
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
