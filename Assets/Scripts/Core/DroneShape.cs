using System.Collections.Generic;
using UnityEngine;

// The drone's shape as plain maths and vertex data (DroneBody makes the meshes): a seamless egg of a shell with an open
// top, split by a slanted seam with the player's colour in it, and a head that floats over it, round on top and flatter
// underneath, with a face screen that swells gently out of its front. The head is given in head radii, the face along +z.
public static class DroneShape
{
    public sealed class Surface
    {
        public readonly List<Vector3> vertices = new List<Vector3>(), normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> triangles = new List<int>();

        // A grid of rows of columns, wound so that it's seen from where the normals point (rows up, columns round from the front to +x)
        internal void Stitch(int first, int rows, int columns)
        {
            for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
            {
                int a = first + row * (columns + 1) + column, b = a + columns + 1;
                triangles.Add(a); triangles.Add(a + 1); triangles.Add(b);
                triangles.Add(a + 1); triangles.Add(b + 1); triangles.Add(b);
            }
        }
    }

    #region Head

    // How much flatter the head is below its middle
    public const float HeadSquash = 0.74f;

    // The head's surface in a direction (a unit vector)
    public static Vector3 OnHead(Vector3 way, out Vector3 normal)
    {
        normal = way.y < 0f ? new Vector3(way.x, way.y / HeadSquash, way.z).normalized : way;
        return new Vector3(way.x, way.y < 0f ? way.y * HeadSquash : way.y, way.z);
    }

    // patternStart: where a skin's pattern starts up it, in turns round it (as the shell's)
    public static Surface Head(float patternStart)
    {
        const int rows = 24, columns = 40;
        var surface = new Surface();
        for (int row = 0; row <= rows; row++)
        for (int column = 0; column <= columns; column++)
        {
            float pitch = Mathf.PI * ((float)row / rows - 0.5f), yaw = 2f * Mathf.PI * column / columns;
            surface.vertices.Add(OnHead(new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch)), out Vector3 normal));
            surface.normals.Add(normal);
            surface.uvs.Add(new Vector2((float)column / columns, patternStart + 0.25f + pitch / (2f * Mathf.PI)));
        }
        surface.Stitch(0, rows, columns);
        return surface;
    }

    // The face screen's middle and half its size: across as an angle round the head (radians), and up
    public static readonly Vector2 ScreenCentre = new Vector2(0f, -0.04f), ScreenSize = new Vector2(0.977f, 0.46f);
    private const float ScreenRise = 0.085f, ScreenEdge = 1.012f, ScreenCorners = 2.3f;

    // A point of the screen, from how far round the head (radians, towards +x) and how high up, and the way out of it there
    public static Vector3 OnScreen(Vector2 at, out Vector3 normal)
    {
        const float step = 0.004f;
        Vector3 across = ScreenPoint(at.x + step, at.y) - ScreenPoint(at.x - step, at.y), up = ScreenPoint(at.x, at.y + step) - ScreenPoint(at.x, at.y - step);
        normal = Vector3.Cross(across * 100f, up * 100f).normalized;
        return ScreenPoint(at.x, at.y);
    }

    private static Vector3 ScreenPoint(float yaw, float y)
    {
        float u = Mathf.Abs((yaw - ScreenCentre.x) / ScreenSize.x), v = Mathf.Abs((y - ScreenCentre.y) / ScreenSize.y);
        float out01 = Mathf.Pow(Mathf.Pow(u, ScreenCorners) + Mathf.Pow(v, ScreenCorners), 1f / ScreenCorners);
        // Flatter towards the top, where caps come down over it
        float rise = ScreenRise * (1f - 0.85f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.15f, 0.32f, y)));
        float reach = ScreenEdge + rise * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(out01, 2.6f)));
        float pitch = y < 0f ? y / HeadSquash : y, round = Mathf.Sqrt(Mathf.Max(0f, 1f - pitch * pitch));
        return new Vector3(Mathf.Sin(yaw) * round, y, Mathf.Cos(yaw) * round) * reach;
    }

    // The screen itself, its rim sunk into the head so the shell runs straight into it
    public static Surface Screen()
    {
        const int rings = 11, columns = 56;
        var surface = new Surface();
        for (int ring = 0; ring <= rings; ring++)
        for (int column = 0; column <= columns; column++)
        {
            // Rings closer together near the rim, where it curves most
            bool rim = ring == 0;
            float t = rim ? 1f : Mathf.Sin(0.5f * Mathf.PI * (rings - ring) / (rings - 1f)), turn = 2f * Mathf.PI * column / columns;
            float c = Mathf.Cos(turn), s = Mathf.Sin(turn);
            Vector2 at = ScreenCentre + new Vector2(ScreenSize.x * t * Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), 2f / ScreenCorners), ScreenSize.y * t * Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), 2f / ScreenCorners));
            Vector3 point = OnScreen(at, out Vector3 normal);
            surface.vertices.Add(rim ? point * (0.985f / ScreenEdge) : point);
            surface.normals.Add(normal);
            surface.uvs.Add(at);
        }
        surface.Stitch(0, rings, columns);
        return surface;
    }

    #endregion

    #region Shell

    // The shell's outline from its tip to its rim: how far up (0 to 1) and how wide, as a part of its radius
    private static readonly Vector2[] outline =
    {
        new Vector2(0f, 0f), new Vector2(0.019f, 0.28f), new Vector2(0.095f, 0.545f), new Vector2(0.22f, 0.745f), new Vector2(0.391f, 0.90f),
        new Vector2(0.573f, 0.99f), new Vector2(0.744f, 1.02f), new Vector2(0.887f, 0.99f), new Vector2(1f, 0.915f),
    };
    // Up the shell: where the lower half ends, the coloured belt in the seam, where the upper half starts, and how high its panels reach
    public const float LowerStart = 0.03f, LowerEnd = 0.335f, BeltStart = 0.358f, BeltEnd = 0.472f, UpperStart = 0.495f, PanelEnd = 0.85f;
    // How far the seam dips at the front and rises at the back, in the same measure
    public const float Slant = 0.052f;
    // How far the halves and the belt stand off the dark core, in metres
    public const float ShellRise = 0.014f, BeltRise = 0.012f;
    public const int Columns = 48;

    private const int TableSize = 128;
    private static float[] widths;

    // How wide the shell is this far up it (0 to 1), as a part of its radius
    public static float Width(float up)
    {
        if (widths == null)
        {
            var table = new float[TableSize + 1];
            int filled = 0;
            // A smooth curve through the outline, read off at even heights
            Vector2 last = outline[0];
            const int steps = 40;
            for (int i = 0; i < (outline.Length - 1) * steps; i++)
            {
                int k = i / steps;
                float t = (i % steps + 1f) / steps;
                Vector2 a = outline[Mathf.Max(k - 1, 0)], b = outline[k], c = outline[k + 1], d = outline[Mathf.Min(k + 2, outline.Length - 1)];
                // At the tip it sets off straight across
                Vector2 from = k == 0 ? new Vector2(0f, 2f * (c.y - b.y)) : (c - a) * 0.5f, to = (d - b) * 0.5f;
                float t2 = t * t, t3 = t2 * t;
                Vector2 at = b * (2f * t3 - 3f * t2 + 1f) + from * (t3 - 2f * t2 + t) + c * (3f * t2 - 2f * t3) + to * (t3 - t2);
                while (filled <= TableSize && filled / (float)TableSize <= at.x + 1e-5f)
                {
                    table[filled] = Mathf.Lerp(last.y, at.y, Mathf.InverseLerp(last.x, at.x, filled / (float)TableSize));
                    filled++;
                }
                last = at;
            }
            for (; filled <= TableSize; filled++) table[filled] = outline[outline.Length - 1].y;
            widths = table;
        }
        float place = Mathf.Clamp01(up) * TableSize;
        int below = Mathf.Min((int)place, TableSize - 1);
        return Mathf.Lerp(widths[below], widths[below + 1], place - below);
    }

    // One drone's shell: from its tip to its rim (metres up from the capsule's middle) and its radius
    public readonly struct Shell
    {
        public readonly float bottom, top, radius;
        public Shell(float bottom, float top, float radius)
        {
            this.bottom = bottom;
            this.top = top;
            this.radius = radius;
        }
        public float Height(float up) => Mathf.LerpUnclamped(bottom, top, up);
        public float Radius(float y) => radius * Width(Mathf.InverseLerp(bottom, top, y));
        // How far up its surface, in turns round it, so a skin's pattern keeps its shape
        public float Pattern(float y) => Mathf.InverseLerp(bottom, top, y) * (top - bottom) * 1.12f / (2f * Mathf.PI * radius);
    }

    // A band of the shell from one height to another, slanted as the seam (fading out to the rim), standing rise off the
    // core. Columns first to last of Columns go round from the front towards +x. Its lower and upper edges turn in to the core if asked.
    public static Surface Band(Shell shell, float from, float to, float rise, int first = 0, int last = Columns, bool lowerEdge = true, bool upperEdge = true, int rows = 8)
    {
        var heights = new List<float>();
        if (lowerEdge) heights.Add(from);
        for (int i = 0; i <= rows; i++) heights.Add(Mathf.Lerp(from, to, i / (float)rows));
        if (upperEdge) heights.Add(to);
        var surface = new Surface();
        for (int row = 0; row < heights.Count; row++)
        {
            bool edge = (lowerEdge && row == 0) || (upperEdge && row == heights.Count - 1);
            AddRing(surface, shell, heights[row], edge ? -0.004f : rise, first, last);
        }
        surface.Stitch(0, heights.Count - 1, last - first);
        return surface;
    }

    // The upper half's top: from the panels up, over the rolled rim and a little way down inside
    public static Surface Rim(Shell shell, int rows = 4)
    {
        var surface = new Surface();
        const float end = 0.955f;
        for (int row = 0; row <= rows; row++) AddRing(surface, shell, Mathf.Lerp(PanelEnd, end, row / (float)rows), ShellRise, 0, Columns);
        float y = shell.Height(end), outside = shell.Radius(y) + ShellRise;
        const int turns = 7;
        const float half = 0.021f;
        // Sets off along the shell's own lean, so there's no crease
        float lean = Mathf.Atan2(shell.Radius(y - 0.01f) - shell.Radius(y + 0.01f), 0.02f);
        for (int i = 1; i <= turns + 1; i++)
        {
            float turn = Mathf.Lerp(lean, Mathf.PI, Mathf.Min(i, turns) / (float)turns);
            float r = outside + half * (Mathf.Cos(turn) - Mathf.Cos(lean)), up = y + half * 1.5f * (Mathf.Sin(turn) - Mathf.Sin(lean));
            if (i > turns) up -= 0.05f;
            for (int column = 0; column <= Columns; column++)
            {
                float yaw = 2f * Mathf.PI * column / Columns;
                Vector3 way = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
                surface.vertices.Add(way * r + Vector3.up * up);
                surface.normals.Add((way * Mathf.Cos(turn) + Vector3.up * (Mathf.Sin(turn) / 1.5f)).normalized);
                surface.uvs.Add(new Vector2((float)column / Columns, shell.Pattern(y) + (turn - lean) * half / (2f * Mathf.PI * shell.radius)));
            }
        }
        surface.Stitch(0, rows + turns + 1, Columns);
        return surface;
    }

    // The dark core the halves sit on, with a floor inside the open top
    public static Surface Core(Shell shell)
    {
        var surface = new Surface();
        const int rows = 14;
        for (int row = 0; row <= rows; row++)
        {
            float t = row / (float)rows;
            AddRing(surface, shell, t * t * 0.3f + t * 0.66f, 0f, 0, Columns, false);
        }
        float floor = shell.Height(0.96f) - 0.01f, r = shell.Radius(floor);
        int first = surface.vertices.Count;
        for (int ring = 0; ring <= 1; ring++)
        for (int column = 0; column <= Columns; column++)
        {
            float yaw = 2f * Mathf.PI * column / Columns;
            surface.vertices.Add(new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)) * (ring == 0 ? r : 0f) + Vector3.up * floor);
            surface.normals.Add(Vector3.up);
            surface.uvs.Add(Vector2.zero);
        }
        surface.Stitch(0, rows, Columns);
        surface.Stitch(first, 1, Columns);
        return surface;
    }

    private static void AddRing(Surface surface, Shell shell, float up, float rise, int first, int last, bool slanted = true)
    {
        // The seam's slant fades out to the tip and the rim
        float fade = slanted ? Mathf.Clamp01(up < UpperStart ? up / LowerEnd : (PanelEnd - up) / (PanelEnd - UpperStart)) : 0f;
        for (int column = first; column <= last; column++)
        {
            float yaw = 2f * Mathf.PI * column / Columns;
            float y = shell.Height(up - Slant * Mathf.Cos(yaw) * fade), slope = (shell.Radius(y + 0.008f) - shell.Radius(y - 0.008f)) / 0.016f, r = Mathf.Max(0f, shell.Radius(y) + rise);
            Vector3 way = new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            surface.vertices.Add(way * r + Vector3.up * y);
            surface.normals.Add((way - Vector3.up * slope).normalized);
            surface.uvs.Add(new Vector2((float)column / Columns, shell.Pattern(y)));
        }
    }

    #endregion
}
