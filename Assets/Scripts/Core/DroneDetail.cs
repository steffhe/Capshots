using System.Collections.Generic;
using UnityEngine;

// The drone head's panels, as plain vertex data (DroneBody makes the meshes): raised plates round the back, sides and chin,
// the dark joints under them and the lip round the face screen. On a head of radius 1, the face along +z. The plates and the
// lip go into the head's own mesh and the joints into the screen's, so none of it is another draw. They keep below the caps'
// brims, and the face stays clear.
public static class DroneDetail
{
    public sealed class Surface
    {
        public readonly List<Vector3> vertices = new List<Vector3>(), normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> triangles = new List<int>();
    }

    private readonly struct Plate
    {
        public readonly float yaw, span, low, high;
        public Plate(float yaw, float span, float low, float high)
        {
            this.yaw = yaw;
            this.span = span;
            this.low = low;
            this.high = high;
        }
    }

    // Degrees: round from the face, how wide, and from how low to how high
    private static readonly Plate[] plates =
    {
        new Plate(180f, 62f, -36f, 10f), new Plate(127f, 36f, -36f, 10f), new Plate(-127f, 36f, -36f, 10f),
        new Plate(84f, 40f, -52f, -20f), new Plate(-84f, 40f, -52f, -20f), new Plate(0f, 62f, -66f, -47f),
    };
    public const float PlateRise = 0.026f, JointRise = 0.008f, LipSize = 0.03f;
    private const float JointWidth = 2.6f;

    public static Surface Plates(float patternStart)
    {
        var surface = new Surface();
        foreach (Plate plate in plates) Patch(surface, plate.yaw, plate.span, plate.low, plate.high, PlateRise, patternStart);
        return surface;
    }

    public static Surface Joints()
    {
        var surface = new Surface();
        foreach (Plate plate in plates)
            Patch(surface, plate.yaw, plate.span + 2f * JointWidth / Mathf.Cos((plate.low + plate.high) * 0.5f * Mathf.Deg2Rad), plate.low - JointWidth, plate.high + JointWidth, JointRise, 0f);
        return surface;
    }

    // A panel on the sphere, its edges bevelled down to it
    private static void Patch(Surface surface, float yaw, float span, float low, float high, float rise, float patternStart)
    {
        const int cols = 10, rows = 6;
        int first = surface.vertices.Count;
        for (int row = 0; row <= rows; row++)
        for (int col = 0; col <= cols; col++)
        {
            // The outermost ring of cells is the bevel
            float u = Bevelled(col, cols, 1.1f / span), v = Bevelled(row, rows, 1.1f / (high - low));
            bool edge = row == 0 || row == rows || col == 0 || col == cols;
            float a = (yaw + (u - 0.5f) * span) * Mathf.Deg2Rad, e = Mathf.Lerp(low, high, v) * Mathf.Deg2Rad;
            Vector3 normal = new Vector3(Mathf.Sin(a) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(a) * Mathf.Cos(e));
            surface.vertices.Add(normal * (1f + (edge ? -0.004f : rise)));
            surface.normals.Add(normal);
            // As the head under it, so a skin's pattern runs on
            surface.uvs.Add(new Vector2(a / (2f * Mathf.PI), patternStart + 0.25f + e / (2f * Mathf.PI)));
        }
        for (int row = 0; row < rows; row++)
        for (int col = 0; col < cols; col++)
        {
            int a = first + row * (cols + 1) + col, b = a + cols + 1;
            surface.triangles.Add(a); surface.triangles.Add(a + 1); surface.triangles.Add(b);
            surface.triangles.Add(a + 1); surface.triangles.Add(b + 1); surface.triangles.Add(b);
        }
    }

    private static float Bevelled(int index, int count, float bevel) =>
        index == 0 ? 0f : index == count ? 1f : Mathf.Lerp(bevel, 1f - bevel, (index - 1f) / (count - 2f));

    // A rounded rim where the face screen (an ellipsoid) comes out of the head
    public static Surface VisorLip(Vector3 centre, Vector3 radii, float patternStart)
    {
        const int around = 56, sides = 6;
        var surface = new Surface();
        var line = new Vector3[around];
        for (int i = 0; i < around; i++)
        {
            float angle = 2f * Mathf.PI * i / around;
            // Out over the head from the screen's middle to where the head comes up through the screen
            Vector3 middle = new Vector3(centre.x, centre.y, 0f);
            float inside = 0f, outside = 1f;
            for (int step = 0; step < 18; step++)
            {
                float t = (inside + outside) * 0.5f;
                if (OverScreen(middle + new Vector3(Mathf.Cos(angle) * radii.x, Mathf.Sin(angle) * radii.y, 0f) * t, centre, radii)) inside = t;
                else outside = t;
            }
            Vector3 at = middle + new Vector3(Mathf.Cos(angle) * radii.x, Mathf.Sin(angle) * radii.y, 0f) * inside;
            at.z = Mathf.Sqrt(Mathf.Max(0f, 1f - at.x * at.x - at.y * at.y));
            line[i] = at;
        }
        for (int i = 0; i <= around; i++)
        {
            Vector3 at = line[i % around], along = (line[(i + 1) % around] - line[(i + around - 1) % around]).normalized;
            Vector3 up = at.normalized, across = Vector3.Cross(along, up).normalized;
            for (int j = 0; j <= sides; j++)
            {
                float turn = 2f * Mathf.PI * j / sides;
                Vector3 normal = across * Mathf.Cos(turn) + up * Mathf.Sin(turn);
                surface.vertices.Add(at + normal * LipSize);
                surface.normals.Add(normal);
                surface.uvs.Add(new Vector2(Mathf.Atan2(at.x, at.z) / (2f * Mathf.PI), patternStart + 0.25f + Mathf.Asin(Mathf.Clamp(at.y, -1f, 1f)) / (2f * Mathf.PI)));
            }
        }
        for (int i = 0; i < around; i++)
        for (int j = 0; j < sides; j++)
        {
            int a = i * (sides + 1) + j, b = a + sides + 1;
            surface.triangles.Add(a); surface.triangles.Add(b); surface.triangles.Add(a + 1);
            surface.triangles.Add(a + 1); surface.triangles.Add(b); surface.triangles.Add(b + 1);
        }
        return surface;
    }

    // Whether the screen's front lies over the head at this x and y
    private static bool OverScreen(Vector3 at, Vector3 centre, Vector3 radii)
    {
        float x = (at.x - centre.x) / radii.x, y = (at.y - centre.y) / radii.y, flat = 1f - x * x - y * y, head = 1f - at.x * at.x - at.y * at.y;
        return flat > 0f && (head <= 0f || centre.z + radii.z * Mathf.Sqrt(flat) > Mathf.Sqrt(head));
    }
}
