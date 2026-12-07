using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Street-level identity for Downtown's existing Town Pack buildings. Signs are attached only
// to verified planar collider surfaces, not arbitrary bounds; no geometry or collision changes
// to the original map. Local scenery built once per scene.
public sealed class DowntownDistrict : SetDressing
{
    private static readonly Color Ink = new Color(0.118f, 0.157f, 0.208f);
    private static readonly Color Navy = new Color(0.243f, 0.353f, 0.502f);
    private static readonly Color Teal = new Color(0.435f, 0.651f, 0.643f);
    private static readonly Color Ochre = new Color(0.68f, 0.55f, 0.35f);
    private static readonly Color Rose = new Color(0.56f, 0.36f, 0.35f);
    private static readonly Color Light = new Color(0.89f, 0.91f, 0.933f);
    private static readonly Color RoadPaint = new Color(0.66f, 0.70f, 0.74f);

    private static readonly Dictionary<string, (string title, string number, Color accent)> Shops = new()
    {
        { "sptp_building_09", ("METRO MARKET", "01", Teal) },
        { "sptp_building_08 (1)", ("NORTH CAFE", "03", Ochre) },
        { "sptp_building_08", ("CITY BOOKS", "05", Navy) },
        { "sptp_building_07", ("CENTRAL BANK", "02", Navy) },
        { "sptp_building_24 (2)", ("PHARMACY", "04", Teal) },
        { "sptp_building_11", ("STATION NEWS", "06", Rose) },
        { "sptp_building_10", ("METRO HOTEL", "08", Navy) },
        { "sptp_building_06 (1)", ("WORKSHOP", "W1", Ochre) },
        { "sptp_building_10 (3)", ("CITY SERVICES", "W2", Navy) },
        { "sptp_building_04", ("CORNER STORE", "E1", Teal) },
        { "sptp_building_05", ("NO. 5 DINER", "E2", Rose) },
        { "sptp_building_16", ("SOUTH GALLERY", "S1", Navy) },
        { "sptp_building_17", ("METRO SUPPLY", "S2", Ochre) }
    };

    private readonly List<Mesh> ownedMeshes = new();
    private readonly Dictionary<Color, List<Matrix4x4>> panels = new();

    public static void Build(Scene scene)
    {
        Transform town = null;
        TownOutskirts outskirts = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.GetComponent<DowntownDistrict>() != null) return;
            if (root.TryGetComponent(out TownOutskirts backdrop)) outskirts = backdrop;
            if (town != null) continue;
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
                if (child.name == "Town") { town = child; break; }
        }
        if (town == null) return;
        Physics.SyncTransforms();
        var go = new GameObject("Downtown District");
        SceneManager.MoveGameObjectToScene(go, scene);
        var district = go.AddComponent<DowntownDistrict>();
        var roads = new List<Collider>();
        foreach (Transform child in town.GetComponentsInChildren<Transform>())
        {
            if (Shops.TryGetValue(child.name, out var shop))
                district.DressBuilding(child, shop.title, shop.number, shop.accent);
            if (outskirts != null && (child.name == "sptp_building_10 (3)" || child.name == "sptp_building_16"))
                DressRoof(child, outskirts);
            if (child.name.StartsWith("sptp_road_segment_", StringComparison.Ordinal))
            {
                Collider collider = child.GetComponent<Collider>();
                if (collider != null && collider.enabled) roads.Add(collider);
            }
        }
        district.BuildStreetMarkings(roads);
        district.Flush();
        district.enabled = false;
    }

    private void Panel(Vector3 center, Quaternion rotation, Vector3 size, Color color)
    {
        if (!panels.TryGetValue(color, out var placements)) panels[color] = placements = new List<Matrix4x4>();
        placements.Add(Matrix4x4.TRS(center, rotation, size));
    }

    private void Flush()
    {
        foreach (var pair in panels)
        {
            Renderer renderer = Merged("District surface detail", PrimitiveType.Cube, pair.Value, pair.Key, false);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            ownedMeshes.Add(mesh);
            mesh.UploadMeshData(true);
        }
        panels.Clear();
    }

    private void OnDestroy()
    {
        foreach (Mesh mesh in ownedMeshes)
            if (mesh != null) Destroy(mesh);
    }

    private void DressBuilding(Transform building, string title, string number, Color accent)
    {
        Collider collider = building.GetComponent<Collider>();
        if (collider == null || !collider.enabled) return;
        Bounds bounds = collider.bounds;
        Vector3 towardRoad = new Vector3(-bounds.center.x, 0f, 0f);
        // Inner blocks face the main boulevard. Outer blocks face the nearest side street.
        if (Mathf.Abs(bounds.center.x) > 23f)
            towardRoad.x = Mathf.Sign(bounds.center.x) * (18f - Mathf.Abs(bounds.center.x));
        Vector3 preferred = towardRoad.x < 0f ? Vector3.left : Vector3.right;
        Vector3 secondary = bounds.center.z < 25f ? Vector3.forward : Vector3.back;
        foreach (Vector3 normal in new[] { preferred, secondary, -secondary, -preferred })
        {
            Vector3 right = Vector3.Cross(Vector3.up, normal);
            float span = Mathf.Abs(right.x) * bounds.size.x + Mathf.Abs(right.z) * bounds.size.z;
            float maxWidth = Mathf.Min(4.4f, span * 0.68f);
            if (maxWidth < 2.2f || bounds.size.y < 2.5f) continue;
            // Search a small set of elevations/offsets for a genuinely flat facade, skipping
            // window recesses, corners, roof overhangs and doors rather than covering them blindly.
            foreach (float width in new[] { maxWidth, Mathf.Max(2.2f, maxWidth * 0.72f) })
            foreach (float y in new[] { 3.45f, 4.15f, 2.75f })
            foreach (float shift in new[] { 0f, -0.18f, 0.18f })
            {
                Vector3 target = bounds.center + right * (span * shift);
                target.y = bounds.min.y + y;
                const float height = 0.64f;
                if (!FlatSurface(collider, target, normal, right, Vector3.up, width, height, out Vector3 hit)) continue;
                Quaternion rotation = Quaternion.LookRotation(-normal, Vector3.up);
                Panel(hit + normal * 0.025f, rotation, new Vector3(width, height, 0.04f), Ink);
                Panel(hit + normal * 0.051f + Vector3.up * (height * 0.5f - 0.055f), rotation,
                    new Vector3(width - 0.10f, 0.075f, 0.012f), accent);
                WorldLabel(transform, title + "  /  " + number, hit + normal * 0.058f - Vector3.up * 0.035f,
                    rotation, width - 0.24f, height - 0.19f);
                return;
            }
        }
    }

    private static void DressRoof(Transform building, TownOutskirts outskirts)
    {
        if (!building.TryGetComponent(out MeshCollider roof) || !roof.enabled) return;
        Bounds bounds = roof.bounds;
        // Only the highest flat tier qualifies. Keep the whole antenna footprint over the roof.
        foreach (float offset in new[] { -0.2f, 0.2f, 0f })
        {
            Vector3 target = bounds.center + Vector3.right * (bounds.size.x * offset);
            if (FlatSurface(roof, target, Vector3.up, building.right, building.forward, 3f, 4.8f, out Vector3 hit)
                && hit.y >= bounds.max.y - 0.25f && hit.y >= 6f)
            {
                outskirts.AddRoofAerial(hit, building.rotation);
                return;
            }
        }
    }

    private static bool FlatSurface(Collider collider, Vector3 target, Vector3 normal, Vector3 right, Vector3 vertical,
        float width, float height, out Vector3 point)
    {
        point = default;
        float reach = collider.bounds.size.magnitude + 1f;
        if (!collider.Raycast(new Ray(target + normal * reach, -normal), out RaycastHit center, reach * 2f)
            || Vector3.Dot(center.normal, normal) < 0.98f) return false;
        // Every point of this sample grid must hit the same plane. Prevent floating signage
        // over cut-outs and obvious facade irregularities.
        for (int i = -2; i <= 2; i++)
        for (int j = -1; j <= 1; j++)
        {
            Vector3 origin = target + right * (i * width * 0.25f) + vertical * (j * height * 0.5f) + normal * reach;
            if (!collider.Raycast(new Ray(origin, -normal), out RaycastHit sample, reach * 2f)
                || Vector3.Dot(sample.normal, normal) < 0.98f
                || Mathf.Abs(Vector3.Dot(sample.point - center.point, normal)) > 0.025f) return false;
        }
        point = center.point;
        return true;
    }

    internal static void WorldLabel(Transform parent, string label, Vector3 position, Quaternion rotation, float width, float height)
    {
        var go = new GameObject("District Sign " + label);
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position, rotation);
        var text = go.AddComponent<TextMeshPro>();
        UITheme.SetWorldFont(text);
        text.text = label;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(width, height);
        text.fontSizeMax = height * 10f;
        text.fontSizeMin = height * 0.5f;
        text.enableAutoSizing = true;
        text.overflowMode = TextOverflowModes.Truncate;
        text.color = Light;
        go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
    }

    private void BuildStreetMarkings(List<Collider> roads)
    {
        // Two crossings on the verified central boulevard, placed only on a flat road face.
        // Each stripe samples its corners and is skipped if it falls off the asphalt mesh.
        foreach (float z in new[] { 10.5f, 45.5f })
        for (int i = -3; i <= 3; i++)
            PaintRoad(roads, new Vector3(i * 0.55f, 0f, z), new Vector2(0.30f, 1.65f));
        // Small edge dashes define the boulevard without repainting the existing centre line.
        foreach (float z in new[] { 3.5f, 17.5f, 31.5f, 38.5f, 52.5f })
        foreach (float x in new[] { -2.15f, 2.15f })
            PaintRoad(roads, new Vector3(x, 0f, z), new Vector2(0.10f, 1.45f));
    }

    private void PaintRoad(List<Collider> roads, Vector3 center, Vector2 size)
    {
        if (!RoadHeight(roads, center, out float y)) return;
        foreach (int x in new[] { -1, 1 })
        foreach (int z in new[] { -1, 1 })
        {
            Vector3 corner = center + new Vector3(x * size.x * 0.5f, 0f, z * size.y * 0.5f);
            if (!RoadHeight(roads, corner, out float cornerY) || Mathf.Abs(cornerY - y) > 0.012f) return;
        }
        center.y = y + 0.009f;
        Panel(center, Quaternion.identity, new Vector3(size.x, 0.006f, size.y), RoadPaint);
    }

    private static bool RoadHeight(List<Collider> roads, Vector3 point, out float height)
    {
        height = float.NegativeInfinity;
        foreach (Collider road in roads)
        {
            Bounds b = road.bounds;
            if (point.x < b.min.x || point.x > b.max.x || point.z < b.min.z || point.z > b.max.z) continue;
            if (road.Raycast(new Ray(point + Vector3.up * 2f, Vector3.down), out RaycastHit hit, 3f)
                && hit.normal.y > 0.98f && hit.point.y < 0.35f)
                height = Mathf.Max(height, hit.point.y);
        }
        return !float.IsNegativeInfinity(height);
    }
}
