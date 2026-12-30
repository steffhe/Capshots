using System.Collections.Generic;
using UnityEngine;

// What the maps' walls, floors and props are made of: small tileable detail textures (relief, tone and
// gloss, all in one) made once (in the menu's warmup, or when a map first needs one) and drawn by
// Resources/MapSurface.shader, so there is nothing to download and no extra draw call. OfficeMap uses it for the generated maps' solid materials, and
// ApplyTestSite swaps the Test Site 07 kit's plain colours at load (Orbit's restyled arena: OrbitalPlatform.SurfaceArena).
// Flat is the one material of every flat piece lying on a floor (SetDressing.StaticGeometry.AddFlat).
// Window makes the dark window glass that mirrors the day sky (Resources/MapWindow.shader).
// Shaded copies also darken by the mesh's vertex colours (OfficeMap's corner shading). Local and cosmetic:
// colliders, bullet impact surfaces (material names) and the saved scenes don't change.
public static class MapSurface
{
    private const int Size = 256;
    private static readonly Dictionary<string, Texture2D> details = new Dictionary<string, Texture2D>();
    private static Shader shader, windowShader;
    // Everything Detail can draw, for GamePrewarmer
    internal static readonly string[] Kinds = { "tile", "plaster", "concrete", "panels", "metal", "wood", "boards", "carpet",
        "checker", "pavement", "brick", "asphalt", "grass", "gravel", "sand", "regolith" };

    private static Shader Shader
    {
        get
        {
            if (shader == null)
            {
                shader = Resources.Load<Shader>("MapSurface");
                ApplyQuality();
            }
            return shader;
        }
    }

    public static bool Supported => Shader != null && Shader.isSupported;

    // Low quality draws the tone only
    public static void ApplyQuality()
    {
        if (shader != null) shader.maximumLOD = QualitySettings.GetQualityLevel() <= 0 ? 100 : 600;
    }

    // A generated map's material: from its pattern, or for a plain one from its name. null: leave it plain
    // (mirror-like finishes, and frost).
    public static string KindOf(string name, string pattern, float smoothness)
    {
        if (smoothness >= 0.6f || name == "solar" || name == "scorch") return null;
        if (name.Contains("brick")) return "brick";
        if (name == "asphalt") return "asphalt";
        switch (pattern)
        {
            case "none": break;
            case "mountains": return null;
            default: return pattern;
        }
        if (name == "wood") return "wood";
        if (name == "steel" || name == "metal" || name == "frame" || name == "trim" || name == "server" || name == "locker" || name == "rail")
            return "metal";
        return "plaster";
    }

    // One repeat in metres, for the kinds that don't come with a tile size of their own
    private static float SpanOf(string kind)
    {
        switch (kind)
        {
            case "asphalt": case "regolith": return 2.5f;
            case "brick": return 1.92f;
            case "wood": return 2.4f;
            case "metal": return 1.5f;
            case "sand": case "grass": case "concrete": return 3f;
            default: return 2f;
        }
    }

    // patternSpan: the metres one unit of the mesh's UVs covers, or 0 to follow world position.
    // ownSpan: keep that as the repeat (the material was drawn with a pattern of that size)
    public static Material Create(string kind, Color color, float smoothness, float patternSpan, bool ownSpan)
    {
        Material material = new Material(Shader);
        material.SetColor("_BaseColor", color);
        material.SetColor("_SpecColor", new Color(0f, 0f, 0f, smoothness));
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Cutoff", patternSpan > 0f ? 0f : 1f);
        material.SetTexture("_BaseMap", Detail(kind));
        float scale = ownSpan ? 1f : (patternSpan > 0f ? patternSpan : 1f) / SpanOf(kind);
        material.SetTextureScale("_BaseMap", new Vector2(scale, scale));
        return material;
    }

    private static readonly Dictionary<string, string> siteKinds = new Dictionary<string, string>
    {
        { "Asphalt", "asphalt" }, { "Bark", "wood" }, { "Brick", "brick" }, { "Burlap", "carpet" }, { "Concrete", "concrete" },
        { "Coral", "plaster" }, { "Cream", "plaster" }, { "Dark", "plaster" }, { "Foliage", "grass" }, { "FoliageDark", "grass" },
        { "DarkGreen", "plaster" }, { "Grass", "grass" }, { "Mesa", "concrete" }, { "OffWhite", "plaster" }, { "Orange", "plaster" },
        { "Paint", "plaster" }, { "Red", "plaster" }, { "RoofFlat", "concrete" }, { "RoofRed", "concrete" }, { "RoofSlate", "concrete" },
        { "Sand", "sand" }, { "SandDark", "sand" }, { "Sidewalk", "pavement" }, { "Turquoise", "plaster" }, { "Wood", "wood" }, { "Yellow", "plaster" },
    };

    private static Material flat;

    // Flat pieces lying on floors and streets (SetDressing.StaticGeometry.AddFlat): one material for every
    // colour, which the mesh carries. null if it can't be drawn
    public static Material Flat()
    {
        if (flat != null || !Supported) return flat;
        flat = Tinted("plaster", 0.1f);
        flat.name = "Flat floor pieces";
        return flat;
    }

    // A surface whose colour is the mesh's vertex colour (alpha 0, or AddFlat's layer)
    public static Material Tinted(string kind, float smoothness)
    {
        Material material = Create(kind, Color.white, smoothness, 0f, false);
        material.SetColor("_SpecColor", new Color(0f, 1f, 0f, smoothness));
        return material;
    }

    // Leaves and grass that bend in the map's wind (MapLife): one shared material per colour, for
    // SetDressing's tints. Empty if they can't be drawn
    private static readonly Dictionary<Color, Material> foliage = new Dictionary<Color, Material>();

    public static Dictionary<Color, Material> Foliage(params Color[] colors)
    {
        var made = new Dictionary<Color, Material>();
        if (!Supported) return made;
        foreach (Color color in colors)
        {
            if (!foliage.TryGetValue(color, out Material material) || material == null)
                foliage[color] = material = Swaying(Create("grass", color, 0.1f, 0f, false));
            made[color] = material;
        }
        return made;
    }

    // The same surface, bending in the wind
    public static Material Swaying(Material surface)
    {
        Color spec = surface.GetColor("_SpecColor");
        spec.b = 1f;
        surface.SetColor("_SpecColor", spec);
        return surface;
    }

    // How far, and which way, the top of a tree leans in metres
    public static void SetWind(Vector3 lean) => Shader.SetGlobalVector("_MapWind", lean);

    // Dark window glass that mirrors the day sky and a hint of skyline (Resources/MapWindow.shader).
    // null if it can't be drawn
    public static Material Window(Color color)
    {
        if (windowShader == null) windowShader = Resources.Load<Shader>("MapWindow");
        if (windowShader == null || !windowShader.isSupported) return null;
        var material = new Material(windowShader);
        material.SetColor("_BaseColor", color);
        return material;
    }

    public static bool IsSurface(Material material) => material != null && shader != null && material.shader == shader;

    // A copy that also darkens by the mesh's vertex colours (OfficeMap's corner shading): only for
    // meshes that have them
    public static Material Shaded(Material surface)
    {
        var material = new Material(surface) { name = surface.name };
        Color spec = material.GetColor("_SpecColor");
        material.SetColor("_SpecColor", new Color(1f, 0f, 0f, spec.a));
        return material;
    }

    // Test Site 07's kit has plain colours: the same renderers with the same colours, on a surface. Metal,
    // glass, chain link and lamps keep their own shader.
    public static void ApplyTestSite(UnityEngine.SceneManagement.Scene scene)
    {
        if (!Supported) return;
        var swapped = new Dictionary<Material, Material>();
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            Material[] shared = renderer.sharedMaterials;
            // A pine's lower tiers share the lamp posts' green
            bool pine = renderer.name.StartsWith("Tree Pine");
            bool changed = false;
            for (int i = 0; i < shared.Length; i++)
            {
                Material old = shared[i];
                if (old == null) continue;
                if (pine && old.name == "DarkGreen")
                {
                    Color green = old.GetColor("_BaseColor");
                    shared[i] = Foliage(green)[green];
                    changed = true;
                    continue;
                }
                if (!swapped.TryGetValue(old, out Material made))
                {
                    if (siteKinds.TryGetValue(old.name, out string kind) && old.shader.name == "Universal Render Pipeline/Lit")
                    {
                        made = Create(kind, old.GetColor("_BaseColor"), old.GetFloat("_Smoothness"), 0f, false);
                        made.name = old.name;
                        if (old.name.StartsWith("Foliage")) Swaying(made);
                    }
                    else if (old.name == "WindowDark")
                    {
                        made = Window(old.GetColor("_BaseColor"));
                        if (made != null) made.name = old.name;
                    }
                    swapped[old] = made;
                }
                if (made == null) continue;
                shared[i] = made;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = shared;
        }
    }

    #region Textures

    // Shared by every kind, so each costs one pass over the pixels: broad clouds, grain a few pixels
    // wide, and speckle
    private static float[] clouds, grain, speckle;

    private static void MakeNoise()
    {
        if (clouds != null) return;
        clouds = Noise(11, 3, 3);
        grain = Noise(29, 64, 2);
        speckle = new float[Size * Size];
        var random = new System.Random(5);
        for (int i = 0; i < speckle.Length; i++) speckle[i] = (float)random.NextDouble();
    }

    // Wood fibre: fine lines along 'along', drifting slowly, from 0 to 1
    private static float Fibre(int along, int across, int shift)
    {
        float at = (along + shift) / 32f;
        int cell = (int)at;
        float t = at - cell;
        int row = across * Size;
        float line = Mathf.Lerp(speckle[row + cell % 8 + shift % 200], speckle[row + (cell + 1) % 8 + shift % 200], t);
        return 0.7f * line + 0.3f * grain[row + (along / 6 + shift) % Size];
    }

    // Smooth noise from 0 to 1 that repeats at the edges: octaves of random lattices, starting with
    // 'cells' across
    internal static float[] Noise(int seed, int cells, int octaves)
    {
        var random = new System.Random(seed);
        float[] sum = new float[Size * Size];
        float weight = 1f, total = 0f;
        for (int o = 0; o < octaves; o++, cells *= 2, weight *= 0.5f)
        {
            float[] lattice = new float[cells * cells];
            for (int i = 0; i < lattice.Length; i++) lattice[i] = (float)random.NextDouble();
            total += weight;
            for (int y = 0; y < Size; y++)
            {
                float fy = y * cells / (float)Size;
                int y0 = (int)fy, y1 = (y0 + 1) % cells;
                fy -= y0; fy = fy * fy * (3f - 2f * fy);
                for (int x = 0; x < Size; x++)
                {
                    float fx = x * cells / (float)Size;
                    int x0 = (int)fx, x1 = (x0 + 1) % cells;
                    fx -= x0; fx = fx * fx * (3f - 2f * fx);
                    float top = lattice[y0 * cells + x0] + (lattice[y0 * cells + x1] - lattice[y0 * cells + x0]) * fx;
                    float low = lattice[y1 * cells + x0] + (lattice[y1 * cells + x1] - lattice[y1 * cells + x0]) * fx;
                    sum[y * Size + x] += (top + (low - top) * fy) * weight;
                }
            }
        }
        for (int i = 0; i < sum.Length; i++) sum[i] /= total;
        return sum;
    }

    // 0 in a joint 'width' pixels wide at every multiple of 'step', rising to 1 past its bevel
    private static float Joint(int at, int step, float width, float bevel)
    {
        int d = at % step;
        float distance = Mathf.Min(d, step - d);
        return Mathf.Clamp01((distance - width * 0.5f) / bevel);
    }

    private static float Tint(int id) => (id * 7919 % 97) / 96f;

    // Height (pixels, for the relief) and tone (1 = the material's colour) of one kind at a pixel
    private static void Sample(string kind, int x, int y, out float height, out float tone)
    {
        int i = y * Size + x;
        float c = clouds[i], g = grain[i], s = speckle[i];
        switch (kind)
        {
            case "wood":
            {
                // Planks along x, their ends staggered
                int plank = y / 32;
                int along = (x + plank * 97) % Size;
                float gap = Mathf.Min(Joint(y, 32, 1f, 1.4f), Joint(along, Size, 1f, 1.4f));
                float fibre = Fibre(x, y, plank * 31);
                height = gap * 1.6f + fibre * 0.9f;
                tone = (0.76f + 0.22f * Tint(plank + 3) + 0.27f * (fibre - 0.5f)) * (0.55f + 0.45f * gap);
                break;
            }
            case "boards":
            {
                int board = x * 6 / Size;
                float gap = Joint(x, Size / 6, 1.5f, 1.4f);
                float fibre = Fibre(y, x, board * 31);
                height = gap * 1.7f + fibre * 0.9f;
                tone = (0.84f + 0.15f * Tint(board + 2) + 0.2f * (fibre - 0.5f)) * (0.52f + 0.48f * gap);
                break;
            }
            case "carpet":
                height = s * 0.7f + ((x + y) % 4 < 2 ? 0.35f : 0f);
                tone = 0.86f + 0.13f * s + 0.05f * (c - 0.5f);
                break;
            case "checker":
            {
                bool turned = (((x >> 6) + (y >> 6)) & 1) != 0;
                float seam = Mathf.Min(Joint(x, 64, 0.6f, 1.2f), Joint(y, 64, 0.6f, 1.2f));
                height = s * 0.6f + ((turned ? x : y) % 4 < 2 ? 0.35f : 0f) + seam * 0.5f;
                tone = (turned ? 0.84f : 0.965f) * (0.92f + 0.08f * s) * (0.94f + 0.06f * seam);
                break;
            }
            case "tile":
            {
                float joint = Mathf.Min(Joint(x, Size, 2f, 1f), Joint(y, Size, 2f, 1f));
                height = joint * 2f + c * 2f + g * 0.25f;
                tone = (0.965f + 0.07f * (c - 0.5f) + 0.035f * (g - 0.5f) + 0.025f * (s - 0.5f)) * (0.76f + 0.24f * joint);
                break;
            }
            case "pavement":
            {
                float joint = Mathf.Min(Joint(x, Size / 2, 2f, 1.6f), Joint(y, Size / 2, 2f, 1.6f));
                height = joint * 1.8f + g * 0.7f + s * 0.4f;
                tone = (0.91f + 0.08f * Tint(x * 2 / Size + 2 * (y * 2 / Size) + 5) + 0.08f * (g - 0.5f) + 0.07f * (s - 0.5f)) * (0.7f + 0.3f * joint);
                break;
            }
            case "panels":
            {
                float joint = Joint(x, Size / 2, 2.4f, 1.6f);
                height = joint * 2f + c * 1.5f + g * 0.2f;
                tone = (0.975f + 0.06f * (c - 0.5f) + 0.03f * (g - 0.5f) + 0.025f * (s - 0.5f)) * (0.55f + 0.45f * joint);
                break;
            }
            case "brick":
            {
                // 16 courses of 4, every second course shifted by half
                int course = y / 16;
                int along = (x + (course & 1) * 32) % Size;
                float joint = Mathf.Min(Joint(y, 16, 1.4f, 1.2f), Joint(along, 64, 1.4f, 1.2f));
                height = joint * 1.7f + g * 0.7f + s * 0.3f;
                tone = (0.84f + 0.17f * Tint(course * 5 + along / 64 + 1) + 0.1f * (g - 0.5f) + 0.07f * (s - 0.5f)) * (0.72f + 0.28f * joint);
                break;
            }
            case "concrete":
            {
                // Clouded, with a few air holes
                float hole = Mathf.Clamp01((0.17f - g) * 14f);
                height = g * 0.6f + s * 0.35f - hole * 1.6f + c;
                tone = 0.945f + 0.12f * (c - 0.5f) + 0.06f * (g - 0.5f) + 0.07f * (s - 0.5f) - 0.14f * hole;
                break;
            }
            case "asphalt":
                height = s * 0.9f + g * 1.1f;
                tone = 0.9f + 0.2f * (s - 0.5f) + 0.12f * (g - 0.5f) + (s > 0.965f ? 0.16f : 0f);
                break;
            case "grass":
                height = g * 1.8f + s * 1.1f;
                tone = 0.86f + 0.26f * (g - 0.5f) + 0.24f * (s - 0.5f) + 0.1f * (c - 0.5f);
                break;
            case "gravel":
                height = g * 2.6f + s * 0.9f;
                tone = 0.78f + 0.42f * (g - 0.5f) + 0.28f * (s - 0.5f);
                break;
            case "sand":
                height = c * 5f + s * 0.6f + g * 0.4f;
                tone = 0.95f + 0.11f * (s - 0.5f) + 0.06f * (g - 0.5f) + 0.07f * (c - 0.5f);
                break;
            case "regolith":
            {
                // Moon dust: fine grain and small pits, and nothing broad enough to show the repeat
                float pit = Mathf.Clamp01((0.2f - g) * 12f);
                height = g * 1.7f + s * 0.7f - pit * 1.2f;
                tone = 0.9f + 0.2f * (g - 0.5f) + 0.1f * (s - 0.5f) - 0.1f * pit;
                break;
            }
            case "metal":
                // Painted steel: a fine even coat
                height = c * 1.2f + s * 0.12f;
                tone = 0.98f + 0.05f * (c - 0.5f) + 0.025f * (s - 0.5f);
                break;
            default:
                // Plaster and paint: a roller's fine texture
                height = g * 0.34f + s * 0.16f;
                tone = 0.985f + 0.04f * (c - 0.5f) + 0.025f * (g - 0.5f) + 0.025f * (s - 0.5f);
                break;
        }
    }

    public static Texture2D Detail(string kind)
    {
        if (details.TryGetValue(kind, out Texture2D cached) && cached != null) return cached;
        MakeNoise();
        float[] height = new float[Size * Size], tone = new float[Size * Size];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                Sample(kind, x, y, out height[y * Size + x], out tone[y * Size + x]);

        var pixels = new Color32[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            int up = (y + 1) % Size * Size, down = (y + Size - 1) % Size * Size;
            for (int x = 0; x < Size; x++)
            {
                int i = y * Size + x;
                float sx = height[y * Size + (x + Size - 1) % Size] - height[y * Size + (x + 1) % Size];
                float sy = height[down + x] - height[up + x];
                pixels[i] = new Color32(Byte(0.5f + sx * 0.16f), Byte(0.5f + sy * 0.16f), Byte(tone[i] * 0.8f), Byte(0.7f + 0.6f * (clouds[i] - 0.5f)));
            }
        }
        // Linear: these are numbers, not a picture
        var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { name = "Map surface " + kind };
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Trilinear;
        texture.anisoLevel = 4;
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        details[kind] = texture;
        return texture;
    }

    private static byte Byte(float v) => (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);

    #endregion
}
