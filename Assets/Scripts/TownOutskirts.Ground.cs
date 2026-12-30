using System.Collections.Generic;
using UnityEngine;

// The ground of Downtown's backdrop (built with the rest of it, once per scene, on every peer; cosmetic,
// no colliders): one mesh of lawn, mottled by vertex colours, that turns into a patchwork of fields
// further out, and paved forecourts with hedges and street trees along the ring road's blocks.
public partial class TownOutskirts
{
    private const float LawnTop = -0.1f, LawnCell = 11f, FieldsFrom = 215f;
    private Mesh lawn;
    private readonly List<Material> ownMaterials = new List<Material>();
    private Dictionary<Color, Material> tintMaterials;
    // Counts trees, so their shapes vary without disturbing the seeded layout
    private int shapes;

    private void Flush(string zone)
    {
        if (tintMaterials == null)
        {
            Material pane = MapSurface.Window(Pane);
            if (pane != null) ownMaterials.Add(pane);
            tintMaterials = MapSurface.Foliage(Leaf, LeafDark, Pine);
            tintMaterials[Pane] = pane;
        }
        geometry.Flush(this, zone, false, tintMaterials);
    }

    private void BuildGround()
    {
        if (!MapSurface.Supported)
        {
            Add(PrimitiveType.Cylinder, Moss, new Vector3(Centre.x, LawnTop - 0.05f, Centre.y), Quaternion.identity, new Vector3(GroundRadius * 2f, 0.05f, GroundRadius * 2f));
            return;
        }
        int cells = Mathf.CeilToInt(GroundRadius * 2f / LawnCell), row = cells + 1;
        var vertices = new Vector3[row * row];
        var normals = new Vector3[vertices.Length];
        var colors = new Color32[vertices.Length];
        for (int z = 0, i = 0; z < row; z++)
        {
            for (int x = 0; x < row; x++, i++)
            {
                Vector2 p = new Vector2(x - cells * 0.5f, z - cells * 0.5f) * LawnCell;
                vertices[i] = new Vector3(Centre.x + p.x, LawnTop, Centre.y + p.y);
                normals[i] = Vector3.up;
                colors[i] = LawnColor(p);
            }
        }
        var triangles = new List<int>();
        for (int z = 0; z < cells; z++)
        {
            for (int x = 0; x < cells; x++)
            {
                Vector2 middle = new Vector2(x + 0.5f - cells * 0.5f, z + 0.5f - cells * 0.5f) * LawnCell;
                if (middle.magnitude > GroundRadius) continue;
                int a = z * row + x, b = a + row;
                triangles.Add(a); triangles.Add(b); triangles.Add(b + 1);
                triangles.Add(a); triangles.Add(b + 1); triangles.Add(a + 1);
            }
        }
        lawn = new Mesh { name = "Town lawn" };
        lawn.vertices = vertices;
        lawn.normals = normals;
        lawn.colors32 = colors;
        lawn.SetTriangles(triangles, 0);
        lawn.UploadMeshData(true);
        Material grass = MapSurface.Tinted("grass", 0.03f);
        ownMaterials.Add(grass);
        var go = new GameObject("Town lawn", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = lawn;
        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = grass;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // p: metres from the town's middle
    private static Color32 LawnColor(Vector2 p)
    {
        float broad = Mathf.PerlinNoise(p.x * 0.011f + 40f, p.y * 0.011f + 70f), fine = Mathf.PerlinNoise(p.x * 0.047f + 9f, p.y * 0.047f + 23f);
        // Lush in places, dry in others
        Color color = Color.Lerp(Leaf, Moss, Mathf.InverseLerp(0.25f, 0.65f, broad));
        color = Color.Lerp(color, SandDark, 0.35f * Mathf.InverseLerp(0.55f, 0.85f, broad * 0.5f + fine * 0.5f));
        color *= 0.9f + 0.2f * fine;
        // Fields at an angle to the streets
        float u = p.x * 0.94f + p.y * 0.34f, v = p.y * 0.94f - p.x * 0.34f;
        int cell = Mathf.FloorToInt(u / 58f) * 73 + Mathf.FloorToInt(v / 40f) * 31;
        Color field = (((cell % 5) + 5) % 5) switch { 0 => Ochre * 0.92f, 1 => LeafDark, 2 => Moss, 3 => SandDark, _ => Leaf };
        color = Color.Lerp(color, field, 0.75f * Mathf.InverseLerp(FieldsFrom, FieldsFrom + 30f, p.magnitude));
        color.a = 0f;
        return color;
    }

    // Between a block of flats and the ring road's sidewalk: paving to the doors, a hedge each side of
    // it and a street tree at the lot's edge
    private void Forecourt(Vector3 at, Quaternion turn, float w, float d)
    {
        const float sidewalk = 9.5f;
        float front = d * 0.5f, deep = sidewalk - front;
        if (deep < 1f) return;
        geometry.AddFlat(LawnTop, at + turn * new Vector3(0f, 0f, front + deep * 0.5f), turn, w, deep, Mist * 0.9f, 0.012f);
        for (int side = -1; side <= 1; side += 2)
            Box(LeafDark, at, turn, new Vector3(side * (w * 0.5f + 0.5f), -0.1f, 1.5f), new Vector3(0.8f, 1.15f, d * 0.5f + 5f));
        float size = 0.75f + 0.25f * Mathf.PerlinNoise(at.x * 0.3f, at.z * 0.3f);
        int shape = shapes++;
        Vector3 foot = at + turn * new Vector3(11f, 0f, sidewalk - 1.4f);
        Add(PrimitiveType.Cylinder, Bark, foot + Vector3.up * (1.2f * size), Quaternion.identity, new Vector3(0.36f * size, 1.35f * size, 0.36f * size));
        geometry.Add(FoliageMesh.Puff(shape % 3, true), shape % 2 == 0 ? Leaf : LeafDark,
            Matrix4x4.TRS(foot + Vector3.up * (4.1f * size), Quaternion.Euler(0f, shape * 77f, 0f), new Vector3(3.9f, 4.2f, 3.9f) * size));
    }
}
