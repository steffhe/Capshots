using UnityEngine;

// The patterns of drone skins and weapon finishes, drawn in code. Each is worked out a pixel at a time as how much of two
// inks covers it, in big flat shapes with antialiased edges, so they read at a distance and under the cel shading.
// Pure maths; DroneBody and GunParts make the textures and materials.
//
// On a drone u runs once round it from its front, and v is the height up its surface in the same unit: the tip at 0, the
// coloured belt at about 0.22 to 0.29, the shell's rim at 0.55, and the head from 0.5 to 1 with its face in front.
// Patterns for guns repeat seamlessly both ways.
public static class SurfacePatterns
{
    public enum Pattern
    {
        None, Carbon, Camo, Hex, Stripes, Flames,
        // Drones
        Contours, Trellis, Facets, Peaks,
        // Both
        Nebula, Ice, Mended,
        // Guns
        Stars, Patina, Engraved, Veins, Frost, Licks,
    }

    // The inks on a white base, to be multiplied by the base colour (and a team tint): each is stored as its share of the
    // base in linear light, so the plain base shows the ink exactly. 0 is a plain darker shade of the base.
    public static Color32[] Shares(Pattern pattern, int size, int seed, int baseRgb, int inkRgb, int ink2Rgb)
    {
        Color under = Linear(baseRgb);
        Color ink = Share(inkRgb, under, 0.45f), ink2 = Share(ink2Rgb, under, 0.72f);
        return Draw(pattern, size, seed, (a, b) => Color.Lerp(Color.Lerp(Color.white, ink2, b), ink, a).gamma);
    }

    // The inks by themselves, with how much they cover in the alpha. For inks brighter than what's under them.
    public static Color32[] Cover(Pattern pattern, int size, int seed, int inkRgb, int ink2Rgb)
    {
        Color ink = Rgb(inkRgb), ink2 = Rgb(ink2Rgb == 0 ? inkRgb : ink2Rgb);
        return Draw(pattern, size, seed, (a, b) =>
        {
            float under = b * (1f - a), all = a + under;
            Color c = all > 0.001f ? Color.Lerp(ink2, ink, a / all) : ink2;
            c.a = all;
            return c;
        });
    }

    private static Color32[] Draw(Pattern pattern, int size, int seed, System.Func<float, float, Color> paint)
    {
        float px = 1f / size;
        Vector3[] cells = pattern == Pattern.Camo || pattern == Pattern.Facets ? Scatter(SplinterCells, seed)
            : pattern == Pattern.Ice ? Scatter(IceCells, seed) : pattern == Pattern.Mended ? Scatter(MendedCells, seed)
            : pattern == Pattern.Frost ? Scatter(FrostCells, seed) : pattern == Pattern.Stars || pattern == Pattern.Nebula ? Scatter(StarCells, seed) : null;
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            At(pattern, (x + .5f) * px, (y + .5f) * px, px, seed, cells, out float a, out float b);
            Color c = paint(Mathf.Clamp01(a), Mathf.Clamp01(b));
            pixels[y * size + x] = new Color32(Byte(c.r), Byte(c.g), Byte(c.b), Byte(c.a));
        }
        return pixels;
    }

    private static byte Byte(float x) => (byte)Mathf.RoundToInt(Mathf.Clamp01(x) * 255f);

    // How much of each ink covers a point (ink over ink2 over the base); px is the size of a pixel
    private static void At(Pattern pattern, float u, float v, float px, int seed, Vector3[] cells, out float a, out float b)
    {
        a = b = 0f;
        switch (pattern)
        {
            case Pattern.Carbon: Carbon(u, v, px, out a); break;
            case Pattern.Camo: Splinters(cells, SplinterCells, u, u + v, px, .42f, .72f, out a, out b); break;
            case Pattern.Frost: Splinters(cells, FrostCells, u, v + u, px, .5f, .8f, out a, out b); break;
            case Pattern.Hex: Hex(u, v, px, out a, out b); break;
            case Pattern.Stripes: Stripes(u, v, px, out a, out b); break;
            case Pattern.Flames: Flames(u, v, px, out a, out b); break;
            case Pattern.Licks: Licks(u, v, px, out a, out b); break;
            case Pattern.Contours: Contours(u, v, px, seed, out a, out b); break;
            case Pattern.Trellis: Trellis(u, v, px, out a, out b); break;
            case Pattern.Facets: Facets(cells, u, v, px, out a, out b); break;
            case Pattern.Peaks: Peaks(u, v, px, out a, out b); break;
            case Pattern.Nebula: Nebula(cells, u, v, px, seed, out a, out b); break;
            case Pattern.Ice: Ice(cells, u, v, px, seed, out a, out b); break;
            case Pattern.Mended: Mended(cells, u, v, px, seed, out a); break;
            case Pattern.Stars: Stars(cells, u, v, px, out a, out b); break;
            case Pattern.Patina: Patina(u, v, px, seed, out a, out b); break;
            case Pattern.Engraved: Engraved(u, v, px, seed, out a, out b); break;
            case Pattern.Veins: Veins(u, v, px, seed, out a, out b); break;
        }
    }

    #region Patterns

    // 2x2 twill: each tow passes over two crossings and the weave steps one each row, giving the diagonal ribs of real
    // carbon. The two directions are two flat tones, as one of them catches the light, a little darker towards a tow's sides.
    private static void Carbon(float u, float v, float px, out float a)
    {
        const int cells = 8;
        float gx = u * cells, gy = v * cells;
        int cx = Mathf.FloorToInt(gx), cy = Mathf.FloorToInt(gy);
        bool warp = ((cx - cy) & 3) < 2;
        float across = warp ? gx - cx : gy - cy, side = Mathf.Abs(across - .5f) * 2f;
        a = (warp ? .25f : .78f) + .12f * side * side;
        // A hairline gap between tows
        a = Mathf.Max(a, 1f - Mathf.SmoothStep(0f, 1f, Mathf.Min(across, 1f - across) / (px * cells * 1.6f)));
    }

    // Hexagonal plates with engraved grooves, twelve round the drone. They're dark and close to solid at the tip and
    // thin out to scattered ones towards the top. A hexagon's place is found from the two nearest of a triangular grid.
    private static void Hex(float u, float v, float px, out float a, out float b)
    {
        const float across = 12f;
        Vector2 q = new Vector2(u, v) * across;
        float nearest = float.MaxValue, second = float.MaxValue;
        Vector2 middle = default;
        for (int i = -1; i <= 1; i++)
        for (int j = -1; j <= 1; j++)
        for (int k = 0; k < 2; k++)
        {
            Vector2 at = new Vector2(Mathf.Floor(q.x) + i + .5f * k, (Mathf.Floor(q.y / Sqrt3) + j + .5f * k) * Sqrt3);
            float d = (q - at).sqrMagnitude;
            if (d < nearest) { second = nearest; nearest = d; middle = at; }
            else if (d < second) second = d;
        }
        float gap = Mathf.Sqrt(second) - Mathf.Sqrt(nearest), w = px * across * 1.5f;
        int column = Mathf.RoundToInt(Mathf.Repeat(middle.x, across) * 2f) % 24, row = Mathf.RoundToInt(middle.y * 2f / Sqrt3);
        float chance = Chance(column, row, 2), up = middle.y / across;
        float plate = Mathf.SmoothStep(0f, 1f, (gap - .07f) / w + .5f);
        // The head starts over: a few on its crown
        float dark = up < .5f ? Mathf.Lerp(1.15f, -.1f, up / .5f) : Mathf.Lerp(-.1f, .45f, (up - .65f) / .3f);
        a = chance < dark ? plate : 0f;
        b = chance < dark ? 1f : chance < dark + .28f ? plate * .8f : (1f - plate) * .5f;
    }

    // One broad racing stripe with a pinstripe beside it, off centre, over the front and back; a chequered band round the
    // tip and a number plate on each side
    private static void Stripes(float u, float v, float px, out float a, out float b)
    {
        float w = px * 1.5f, half = Mathf.Repeat(u * 2f + .5f, 1f) * .5f - .25f; // metres round from the middle of the front or back, in turns
        a = Band(half, -.034f, .026f, w);
        b = Band(half, .037f, .047f, w);
        // Chequers
        const int around = 32;
        int cx = Mathf.FloorToInt(u * around), cy = Mathf.FloorToInt((v - .085f) * around);
        if (v > .085f && v < .085f + 2f / around)
        {
            a = ((cx + cy) & 1) == 0 ? 1f : 0f;
            b = 0f;
        }
        // The number plate: a dark round with a 7 left out of it, and a ring
        float x = Mathf.Repeat(u * 2f, 1f) * .5f - .25f, y = v - .415f;
        // Read from outside, u runs to the left
        x = -x;
        float r = Mathf.Sqrt(x * x + y * y), disc = 1f - Mathf.SmoothStep(0f, 1f, (r - .066f) / w + .5f);
        float seven = Mathf.Min(Away(x, y, -.026f, .032f, .026f, .032f), Away(x, y, .026f, .032f, -.008f, -.038f));
        a = Mathf.Max(a * (1f - disc), disc * Mathf.SmoothStep(0f, 1f, (seven - .0085f) / w + .5f));
        b = Mathf.Max(b, Band(r, .074f, .082f, w));
    }

    // Tongues of flame licking up from the tip, each leaning over and ending in a point, ink with an edge of ink2
    private static void Flames(float u, float v, float px, out float a, out float b)
    {
        float w = px * 2f;
        a = b = 0f;
        // They climb the shell, and the head again from underneath
        bool head = v > .6f;
        float foot = head ? .63f : .25f, tall = head ? .24f : .27f;
        a = Step(Flame(u, v, 9f, foot, tall, head ? 5 : 0), 0f, w);
        b = Step(Flame(u, v, 9f, foot + .03f, tall + .012f, head ? 5 : 0), 0f, w);
    }

    // How far below the flames' edge a point is (negative: above): 'count' tongues round, rising 'tall' at most from 'foot'
    private static float Flame(float u, float v, float count, float foot, float tall, int seed)
    {
        float best = float.MinValue;
        int near = Mathf.FloorToInt(u * count);
        for (int i = near - 1; i <= near + 2; i++)
        {
            int lick = (int)Mathf.Repeat(i, count);
            float high = tall * (.45f + .55f * Chance(lick, 1, seed + 1)), up = Mathf.Clamp01((v - foot) / high);
            // Its middle bends over as it rises, then back at the point
            float middle = (i + .5f) / count + .035f * Mathf.Sin(up * 4.6f) - .012f * up;
            // Wide at the foot, drawn out to a point; the hollows between are round
            float wide = .5f / count * 1.35f * Mathf.Pow(1f - up, .9f) * (1f - .35f * Mathf.Sin(up * Mathf.PI));
            float across = wide - Mathf.Abs(u - middle);
            best = Mathf.Max(best, v < foot ? foot - v + .02f : up >= 1f ? -.02f : across * .7f);
        }
        return best;
    }

    // The same for guns: rows of tongues swept along u, repeating both ways
    private static void Licks(float u, float v, float px, out float a, out float b)
    {
        float w = px * 2.5f;
        a = b = 0f;
        for (int row = 0; row < 3; row++)
        for (int i = -1; i <= 1; i++)
        for (int j = -1; j <= 1; j++)
        {
            float x = u - (Chance(row, 3, 7) + i), y = v - ((row + .5f) / 3f + j);
            float along = Mathf.InverseLerp(0f, .85f, x), length = .7f + .3f * Chance(row, 5, 7);
            if (x < 0f || along > length) continue;
            along /= length;
            float sway = .05f * Mathf.Sin(along * 7f + row * 2f), wide = .155f * Mathf.Pow(along, .35f) * Mathf.Pow(1f - along, .8f) * 1.6f;
            float inside = wide - Mathf.Abs(y - sway);
            b = Mathf.Max(b, Mathf.SmoothStep(0f, 1f, inside / w + .5f));
            a = Mathf.Max(a, Mathf.SmoothStep(0f, 1f, (inside - .04f - .05f * along) / w + .5f));
        }
    }

    // A map's height lines: thin ones, every fourth heavy, over ground that steps darker downhill
    private static void Contours(float u, float v, float px, int seed, out float a, out float b)
    {
        const float lines = 9f;
        float high = Hills(u, v, seed) * lines, slope = Mathf.Max(.001f, Mathf.Max(Mathf.Abs(Hills(u + px, v, seed) * lines - high), Mathf.Abs(Hills(u, v + px, seed) * lines - high)));
        float from = Mathf.Abs(high - Mathf.Round(high)) / slope;
        bool heavy = (Mathf.RoundToInt(high) & 3) == 0;
        a = 1f - Mathf.SmoothStep(0f, 1f, from - (heavy ? 2.2f : .9f) + .5f);
        b = high < 4.5f ? 1f : 0f;
    }

    private static float Hills(float u, float v, int seed) => .68f * Noise(u, v, 4, seed) + .32f * Noise(u, v, 8, seed + 1);

    // A jeweller's egg: a diamond trellis with a bead at each crossing round the lower half, swags and drops hung from the
    // rim, and a beaded crown on the head
    private static void Trellis(float u, float v, float px, out float a, out float b)
    {
        float w = px * 1.5f;
        a = b = 0f;
        if (v < .225f)
        {
            const float around = 16f;
            float p = (u + v) * around, q = (u - v) * around;
            float dp = Mathf.Abs(p - Mathf.Round(p)) / around * .707f, dq = Mathf.Abs(q - Mathf.Round(q)) / around * .707f;
            a = Mathf.Max(Line(Mathf.Min(dp, dq), .0022f, w), Line(Mathf.Sqrt(dp * dp + dq * dq), .0075f, w));
            return;
        }
        if (v < .535f)
        {
            // Swags: a double chain hanging between the points they're pinned at, a drop under each point
            const float swags = 10f;
            float t = Mathf.Repeat(u * swags + .5f, 1f), sag = 4f * t * (1f - t), x = (t - Mathf.Round(t)) / swags;
            float steep = Mathf.Sqrt(1f + Mathf.Pow(.055f * 4f * (1f - 2f * t) * swags, 2f));
            a = Line(Mathf.Abs(v - (.50f - .055f * sag)) / steep, .0032f, w);
            a = Mathf.Max(a, Line(Mathf.Abs(v - (.485f - .038f * sag)) / steep, .0014f, w));
            a = Mathf.Max(a, Line(Mathf.Sqrt(x * x + (v - .497f) * (v - .497f)), .011f, w));
            // The drop: a teardrop, a stone in it
            float y = (v - .448f) / .032f, wide = .012f * Mathf.Sqrt(Mathf.Max(0f, 1f - y * y)) * (y > 0f ? 1f - .55f * y : 1f);
            if (y > -1f && y < 1f) a = Mathf.Max(a, Line(Mathf.Abs(x), wide, w));
            a = Mathf.Max(a, Line(Mathf.Abs(v - .525f), .0028f, w));
            return;
        }
        // The crown: points all round with beads on them, standing on a band
        const float points = 14f;
        float c = Mathf.Abs(Mathf.Repeat(u * points, 1f) - .5f) * 2f, top = .895f + .035f * Mathf.Pow(1f - c, 1.4f);
        a = Mathf.Max(Band(v, .88f, top, w), Band(v, .864f, .871f, w));
        float bx = c * .5f / points * Mathf.Cos((v - .75f) * 2f * Mathf.PI), by = v - .94f;
        a = Mathf.Max(a, Line(Mathf.Sqrt(bx * bx + by * by), .006f, w));
    }

    // Knapped glass: straight-edged flakes, each darkening across itself to one side, with a bright hairline on some edges
    private static void Facets(Vector3[] cells, float u, float v, float px, out float a, out float b)
    {
        Nearest(cells, SplinterCells, u, v + .5f * u * 2f, out Vector2 offset, out Vector3 cell, out _, out float edge);
        float turn = cell.z * 6.283f, lean = offset.x * Mathf.Cos(turn) + offset.y * Mathf.Sin(turn);
        a = Mathf.Clamp01(.5f + 1.1f * lean);
        b = cell.z > .6f ? .8f : .15f;
        if (edge < .035f && cell.z < .45f) { a = 0f; b = 0f; }
    }

    // Two ranges of peaks round the drone under a pale sky, ink in front and ink2 behind, their snow left bare; snow drifts
    // round the bottom of the head
    private static void Peaks(float u, float v, float px, out float a, out float b)
    {
        float w = px * 1.5f;
        if (v > .6f)
        {
            a = 0f;
            b = .55f * (1f - Step(v, .70f + .022f * Mathf.Sin(u * 6f * Mathf.PI) + .012f * Mathf.Sin(u * 14f * Mathf.PI + 1f), w));
            return;
        }
        Range(u, v, .13f, .14f, 9, 3, w, out float front, out float frontSnow);
        Range(u + .05f, v, .29f, .22f, 6, 9, w, out float back, out float backSnow);
        float sky = v < .5f ? .42f : .2f;
        a = front * (1f - frontSnow);
        b = Mathf.Lerp(Mathf.Lerp(sky, 1f - backSnow, back), 0f, front * frontSnow);
    }

    // A range of peaks: how much of it covers the point, and how much of that is snow
    private static void Range(float u, float v, float foot, float tall, int count, int seed, float w, out float covers, out float snow)
    {
        float at = Mathf.Repeat(u, 1f) * count, best = -1f, peak = 0f, side = 0f;
        for (int i = Mathf.FloorToInt(at) - 1; i <= Mathf.FloorToInt(at) + 2; i++)
        {
            int k = (i % count + count) % count;
            float x = at - (i + .6f * (Chance(k, 0, seed) - .5f)), high = foot + tall * (.35f + .65f * Chance(k, 1, seed));
            float ridge = high - Mathf.Abs(x) * tall * 1.05f;
            if (ridge > best) { best = ridge; peak = high; side = x; }
        }
        covers = Mathf.SmoothStep(0f, 1f, (best - v) / w + .5f);
        // Snow lies lower on one side and ends in a zigzag
        float line = peak - tall * (.28f + .09f * (Mathf.Abs(Mathf.Repeat(side * 3.2f, 1f) - .5f) * 4f - 1f) + (side > 0f ? .1f : -.04f));
        snow = Mathf.SmoothStep(0f, 1f, (v - line) / w + .5f);
    }

    // Clouds of gas in flat layers, stars scattered over them
    private static void Nebula(Vector3[] cells, float u, float v, float px, int seed, out float a, out float b)
    {
        float wx = Noise(u, v, 3, seed + 2) - .5f, wy = Noise(u, v, 3, seed + 3) - .5f;
        float gas = Cloud(u + .22f * wx, v + .22f * wy, seed);
        b = .5f * Step(gas, .52f, px * 9f) + .5f * Step(gas, .63f, px * 9f);
        Stars(cells, u, v, px, out a, out _);
    }

    // Stars: big ones with four points, small round ones, and in ink2 the lines of a few constellations
    private static void Stars(Vector3[] cells, float u, float v, float px, out float a, out float b)
    {
        a = b = 0f;
        float x = u * StarCells, y = v * StarCells, w = px * StarCells * 1.5f;
        int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y);
        for (int i = -1; i <= 1; i++)
        for (int j = -1; j <= 1; j++)
        {
            Vector3 star = CellAt(cells, StarCells, cx + i, cy + j);
            Vector2 at = new Vector2(cx + i + star.x, cy + j + star.y);
            float dx = Mathf.Abs(x - at.x), dy = Mathf.Abs(y - at.y);
            if (star.z > .72f)
            {
                // Four points: inside an astroid
                float big = .30f + .5f * (star.z - .72f), reach = Mathf.Sqrt(dx) + Mathf.Sqrt(dy);
                a = Mathf.Max(a, Mathf.SmoothStep(0f, 1f, (big - reach * reach) / (w * 2.2f) + .5f));
            }
            else if (star.z > .2f) a = Mathf.Max(a, Line(Mathf.Sqrt(dx * dx + dy * dy), .025f + .05f * star.z, w));
            // A line on to the star in the next cell
            if (star.z > .45f)
            {
                Vector3 next = CellAt(cells, StarCells, cx + i + 1, cy + j);
                if (next.z > .2f) b = Mathf.Max(b, Line(Away(x, y, at.x, at.y, cx + i + 1 + next.x, cy + j + next.y), .012f, w));
            }
        }
    }

    // Cracks in clear ice: a few deep ones and a finer web, with frosted plates between
    private static void Ice(Vector3[] cells, float u, float v, float px, int seed, out float a, out float b)
    {
        float wx = .03f * (Noise(u, v, 12, seed + 4) - .5f), wy = .03f * (Noise(u, v, 12, seed + 5) - .5f);
        Nearest(cells, IceCells, u + wx, v + wy + u, out Vector2 offset, out Vector3 cell, out Vector3 other, out float edge);
        float w = px * IceCells * 1.3f, deep = Mathf.Repeat(cell.z * 7f + other.z * 7f, 1f);
        // Each crack swells and thins along its length, and some are only hairlines
        float wide = deep > .55f ? .02f + .07f * Noise(u, v, 9, seed + 6) : deep > .32f ? .012f : 0f;
        a = wide > 0f ? Line(edge, wide, w) : 0f;
        // Plates frost over towards one side
        float turn = cell.z * 6.283f, lean = offset.x * Mathf.Cos(turn) + offset.y * Mathf.Sin(turn);
        b = cell.z > .45f ? .22f * Step(lean, .05f, w) + .12f : 0f;
    }

    // Broken porcelain joined with gold: big crooked shards, the seams thick and uneven with a bead where they meet
    private static void Mended(Vector3[] cells, float u, float v, float px, int seed, out float a)
    {
        float wx = .10f * (Noise(u, v, 6, seed + 4) - .5f) + .03f * (Noise(u, v, 20, seed + 7) - .5f);
        float wy = .10f * (Noise(u, v, 6, seed + 5) - .5f) + .03f * (Noise(u, v, 20, seed + 8) - .5f);
        Nearest(cells, MendedCells, u + wx, v + wy, out _, out _, out _, out float edge, out float corner);
        float w = px * MendedCells * 1.3f;
        a = Line(edge, .016f + .026f * Noise(u, v, 11, seed + 6) + .035f * (1f - Mathf.SmoothStep(0f, 1f, corner / .14f)), w);
    }

    // Verdigris on copper: patches with a dark rim, pitted near their edges
    private static void Patina(float u, float v, float px, int seed, out float a, out float b)
    {
        float patch = Cloud(u, v, seed) + .07f * (Noise(u, v, 32, seed + 9) - .5f), w = px * 8f;
        a = Step(patch, .565f, w);
        b = Step(patch, .535f, w);
    }

    // Engraver's scrollwork: quarter circles in a grid of tiles turned either way, which join into endless loops, each cut
    // as a pair of lines, a dot in the gaps
    private static void Engraved(float u, float v, float px, int seed, out float a, out float b)
    {
        const int tiles = 6;
        float x = u * tiles, y = v * tiles, w = px * tiles * 1.5f;
        int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y);
        float fx = x - cx, fy = y - cy;
        if (Chance(cx, cy, seed) > .5f) fx = 1f - fx;
        float r1 = Mathf.Sqrt(fx * fx + fy * fy), r2 = Mathf.Sqrt((1f - fx) * (1f - fx) + (1f - fy) * (1f - fy));
        float r = Mathf.Abs(Mathf.Min(r1, r2) - .5f);
        a = Mathf.Max(Band(r, .07f, .115f, w), Line(Mathf.Sqrt((fx - .5f) * (fx - .5f) + (fy - .5f) * (fy - .5f)), r > .15f ? .05f : 0f, w));
        b = r < .09f ? 1f : 0f;
    }

    // Polished stone: long thin veins that fork and fade
    private static void Veins(float u, float v, float px, int seed, out float a, out float b)
    {
        float wx = .34f * (Noise(u, v, 3, seed) - .5f) + .1f * (Noise(u, v, 9, seed + 1) - .5f);
        float wy = .34f * (Noise(u, v, 3, seed + 2) - .5f) + .1f * (Noise(u, v, 9, seed + 3) - .5f);
        float along = Mathf.Abs(Mathf.Repeat(u + 2f * v + 2f * wx + wy, 1f) - .5f), across = Mathf.Abs(Mathf.Repeat(2f * u - v + 1.4f * wy, 1f) - .5f);
        a = Line(along, .03f * Mathf.Max(0f, Noise(u, v, 5, seed + 4) - .1f), px * 3f);
        b = Mathf.Max(a, .8f * Line(across, .026f * Mathf.Max(0f, Noise(u, v, 4, seed + 5) - .2f), px * 3f));
    }

    #endregion

    #region Tools

    private const float Sqrt3 = 1.7320508f;
    private const int SplinterCells = 9, IceCells = 7, MendedCells = 4, FrostCells = 7, StarCells = 7;

    // A point in every cell of a grid (x, y within its cell), and a number of its own (z)
    private static Vector3[] Scatter(int count, int seed)
    {
        var cells = new Vector3[count * count];
        for (int y = 0; y < count; y++)
        for (int x = 0; x < count; x++)
            cells[y * count + x] = new Vector3(.1f + .8f * Chance(x, y, seed), .1f + .8f * Chance(x, y, seed + 7), Chance(x, y, seed + 3));
        return cells;
    }

    private static Vector3 CellAt(Vector3[] cells, int count, int x, int y) => cells[(y % count + count) % count * count + (x % count + count) % count];

    private static void Nearest(Vector3[] cells, int count, float u, float v, out Vector2 offset, out Vector3 cell, out Vector3 other, out float edge) =>
        Nearest(cells, count, u, v, out offset, out cell, out other, out edge, out _);

    // The nearest of the scattered points, the next one, and how far it is to the line between the two; corner: to the third
    private static void Nearest(Vector3[] cells, int count, float u, float v, out Vector2 offset, out Vector3 cell, out Vector3 other, out float edge, out float corner)
    {
        Vector2 p = new Vector2(u, v) * count;
        int cx = Mathf.FloorToInt(p.x), cy = Mathf.FloorToInt(p.y);
        float first = float.MaxValue, second = float.MaxValue, third = float.MaxValue;
        Vector2 at = default, at2 = default;
        cell = other = default;
        for (int i = -1; i <= 1; i++)
        for (int j = -1; j <= 1; j++)
        {
            Vector3 s = CellAt(cells, count, cx + i, cy + j);
            Vector2 middle = new Vector2(cx + i + s.x, cy + j + s.y);
            float d = (p - middle).sqrMagnitude;
            if (d < first)
            {
                third = second;
                second = first; at2 = at; other = cell;
                first = d; at = middle; cell = s;
            }
            else if (d < second) { third = second; second = d; at2 = middle; other = s; }
            else if (d < third) third = d;
        }
        offset = p - at;
        edge = (second - first) / (2f * Mathf.Max(1e-4f, Vector2.Distance(at, at2)));
        corner = Mathf.Sqrt(third) - Mathf.Sqrt(second);
    }

    // Straight-edged splinters in three flat tones: plain below 'mid', ink2, and ink above 'dark'
    private static void Splinters(Vector3[] cells, int count, float u, float v, float px, float mid, float dark, out float ink, out float ink2)
    {
        Nearest(cells, count, u, v, out _, out Vector3 cell, out Vector3 other, out float edge);
        int tone = cell.z < mid ? 0 : cell.z < dark ? 1 : 2, tone2 = other.z < mid ? 0 : other.z < dark ? 1 : 2;
        float share = .5f + .5f * Mathf.SmoothStep(0f, 1f, edge / (px * count * 1.2f));
        ink = (tone == 2 ? share : 0f) + (tone2 == 2 ? 1f - share : 0f);
        float middle = (tone == 1 ? share : 0f) + (tone2 == 1 ? 1f - share : 0f);
        ink2 = ink < 1f ? Mathf.Min(1f, middle / Mathf.Max(1e-4f, 1f - ink)) : 0f;
    }

    // Smooth noise, 0 to 1, that repeats after one unit both ways
    private static float Noise(float u, float v, int cells, int seed)
    {
        float x = u * cells, y = v * cells;
        int cx = Mathf.FloorToInt(x), cy = Mathf.FloorToInt(y);
        float fx = x - cx, fy = y - cy;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        int x0 = (cx % cells + cells) % cells, y0 = (cy % cells + cells) % cells, x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
        return Mathf.Lerp(Mathf.Lerp(Chance(x0, y0, seed), Chance(x1, y0, seed), fx), Mathf.Lerp(Chance(x0, y1, seed), Chance(x1, y1, seed), fx), fy);
    }

    private static float Cloud(float u, float v, int seed) => .5f * Noise(u, v, 4, seed) + .32f * Noise(u, v, 8, seed + 1) + .18f * Noise(u, v, 16, seed + 6);

    // 0 to 1, always the same for the same numbers
    private static float Chance(int x, int y, int seed)
    {
        unchecked
        {
            uint n = (uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 2147483647u;
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xffffu) / 65535f;
        }
    }

    private static float Step(float x, float edge, float w) => Mathf.SmoothStep(0f, 1f, (x - edge) / w + .5f);

    // 1 closer than 'half', with an antialiased edge w wide
    private static float Line(float from, float half, float w) => half <= 0f ? 0f : 1f - Mathf.SmoothStep(0f, 1f, (from - half) / w + .5f);

    // 1 between from and to, with antialiased edges w wide
    private static float Band(float x, float from, float to, float w) =>
        Mathf.SmoothStep(0f, 1f, (x - from) / w + .5f) * (1f - Mathf.SmoothStep(0f, 1f, (x - to) / w + .5f));

    // How far a point is from the line between two others
    private static float Away(float x, float y, float ax, float ay, float bx, float by)
    {
        float dx = bx - ax, dy = by - ay, t = Mathf.Clamp01(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy));
        float ex = x - ax - t * dx, ey = y - ay - t * dy;
        return Mathf.Sqrt(ex * ex + ey * ey);
    }

    private static Color Rgb(int rgb) => new Color(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);
    private static Color Linear(int rgb) => Rgb(rgb).linear;

    private static Color Share(int rgb, Color under, float shade)
    {
        if (rgb == 0) return new Color(shade, shade, shade);
        Color ink = Linear(rgb);
        return new Color(Mathf.Clamp01(ink.r / Mathf.Max(under.r, .001f)), Mathf.Clamp01(ink.g / Mathf.Max(under.g, .001f)), Mathf.Clamp01(ink.b / Mathf.Max(under.b, .001f)));
    }

    #endregion
}
