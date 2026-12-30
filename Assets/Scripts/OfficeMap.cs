using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

// Builds the Office map (the 3rd floor of an office building) when its scene loads, from the
// boxes in Assets/Resources/Maps/Office.txt. That file is made by Tools/OfficeMap/generate.py
// from a layout traced off the floor plan; change the layout there and run the script again.
// The Prototype map is built by it too, from Assets/Resources/Maps/Prototype.txt (made by
// Tools/PrototypeMap/generate.py): set as its layout on the Arena object in Prototype.unity. So is
// Containment 09 (Tools/ContainmentMap), whose Outbreak doors, spawns and interaction points are
// handed to the Manager (Manager.CoopMap.cs opens the doors), while its deterministic traversal pads
// are built locally (as are Downtown's two tower jump pads, from the same "j" lines). Door detail includes status lights, restored power and moving door leaves. Boxes can
// be turned about y; a turned box with a collider gets its own turned BoxCollider. Pulsing glow
// materials (warnings, restored power) breathe slowly in Update, the only per-frame work
// here, and only on maps that have them. Containment 09's atmosphere zones and kinetic prop groups go
// to a ContainmentAtmosphere (local, cosmetic) that animates them, each area's light and sound, and
// dims the main lights (sun and room lamps) until Outbreak power is restored.
//
// Boxes with the same material are merged into one mesh per 32 m square (or the layout's own size, "g"), with UVs from world
// position so floor and wall patterns line up and keep their scale. Boxes on a floor or against a ceiling get corner
// shading in their vertex colours (AddShadedBox) on map surface materials. Colliders are plain box
// colliders: on the Ground layer, or on the Glass layer for glass, which blocks players but lets
// shots through (Weapon.canBeShot leaves it out). Every player builds the same map from the same
// file, so nothing here is networked. The spawn points and the map camera are set on the Manager;
// capture points become ObjectiveMarkers for Domination.
//
// The floor can also be baked in the editor (Capshots > Bake Office Map, see OfficeMapBaker): the
// meshes, colliders and signs are then saved as a prefab placed under this object, so the scene can
// have baked lighting and occlusion culling and loads without building them. The glass panes, spawn
// points and map camera still come from the layout when the scene loads. A bake made from an older
// layout is ignored (and the floor built here as before), so a stale bake can't go out of step.
public class OfficeMap : MonoBehaviour
{
    [Tooltip("The generated map (Assets/Resources/Maps/Office.txt). Loaded from Resources if empty.")]
    public TextAsset layout;
    [Tooltip("A transparent URP Lit material to copy for glass")]
    public Material glassTemplate;
    [Tooltip("An emissive URP Lit material to copy for lights and screens")]
    public Material glowTemplate;
    [Tooltip("Gets the spawn points and the map camera position")]
    public Manager manager;
    [Tooltip("The baked floor (set by Capshots > Bake Office Map). Empty: the floor is built when the scene loads.")]
    public OfficeBake baked;

    // Boxes are merged into one mesh per material per square this size, so frustum (and occlusion)
    // culling can still leave out what's out of sight; far scenery in bigger squares (fewer draw calls)
    private const float CellSize = 32f, FarCellSize = 160f;
    // How bright glowing materials are: the ceiling panels light the rooms in baked lighting
    private const float GlowStrength = 2.2f;
    private const int CollidersPerObject = 256;

    private static readonly Dictionary<string, Texture2D> textures = new Dictionary<string, Texture2D>();
    // Pulsing glow materials and their full emission colour
    private readonly List<(Material material, Color emission)> pulsing = new List<(Material, Color)>();
    private const float PulsePeriod = 3.2f;
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
    private float nextPulseAt;

    private void Awake()
    {
        if (layout == null) layout = Resources.Load<TextAsset>("Maps/Office");
        if (layout == null)
        {
            Debug.LogError("OfficeMap: no layout (Assets/Resources/Maps/Office.txt)");
            return;
        }
        Build(OfficeMapData.Parse(layout.text), LayoutHash(layout));
    }

    // Identifies a layout, so a bake can tell whether it was made from this one
    public static string LayoutHash(TextAsset asset)
    {
        return asset != null ? Hash128.Compute(asset.text).ToString() : "";
    }

    private void Build(OfficeMapData data, string hash)
    {
        Material glass, frost;
        Material[] built = null;
        if (baked != null && baked.layoutHash == hash)
        {
            glass = baked.glass;
            frost = baked.frost;
            if (layout.name == "Office" || layout.name == "Downtown")
            {
                Transform signs = baked.transform.Find("Signs");
                if (signs != null)
                {
                    for (int i = 0; i < data.signs.Count && i < signs.childCount; i++)
                    {
                        TextMeshPro text = signs.GetChild(i).GetComponent<TextMeshPro>();
                        FitOfficeSign(text, data.signs[i]);
                        if (layout.name == "Downtown") UITheme.MakeWorldSignSingleSided(text);
                    }
                }
            }
        }
        else
        {
            if (baked != null)
            {
                Debug.LogWarning("OfficeMap: the baked floor is from an older layout, so it's built at load instead. Run Capshots > Bake Office Map again.");
                // Gone at once, so its colliders don't linger until the end of the frame
                baked.gameObject.SetActive(false);
                Destroy(baked.gameObject);
                baked = null;
            }
            built = BuildStatic(data, transform, false);
            glass = MaterialNamed(data, built, "glass");
            frost = MaterialNamed(data, built, "frost");
        }

        SetDressing.BuildPropKit(gameObject.scene, data);
        List<(MeshRenderer light, string area)> lampLight = MapArtPass.BuildGenerated(gameObject.scene, data);
        RegisterImpactSurfaces(data, baked != null ? baked.transform : transform);
        BuildGlass(data, glass, frost);
        BuildSpawns(data);
        // Materials made later (door detail, kinetic parts) are shared, so a pulsing one still pulses
        Material[] shared = built ?? new Material[data.materials.Count];
        BuildCoopMap(data, shared);
        BuildAtmosphere(data, shared, lampLight);
        if (built != null)
        {
            for (int i = 0; i < data.materials.Count; i++)
            {
                if (data.materials[i].pulse && built[i] != null && built[i].HasProperty("_EmissionColor")) pulsing.Add((built[i], built[i].GetColor("_EmissionColor")));
            }
        }
        enabled = pulsing.Count > 0;

        if (data.hasCamera && manager != null && manager.mapcam != null)
        {
            manager.mapcam.transform.SetPositionAndRotation(data.cameraPosition, Quaternion.Euler(data.cameraPitch, data.cameraYaw, 0f));
        }
    }

    // The parts of the floor that never change: meshes, colliders and signs, under root. Returns the
    // materials, one per layout material. forAssets: they'll be saved as assets in the editor, so
    // meshes stay readable (for lightmap UVs) and the pattern textures aren't shared with the game.
    public Material[] BuildStatic(OfficeMapData data, Transform root, bool forAssets)
    {
        if (forAssets) textures.Clear();
        Material[] materials = new Material[data.materials.Count];
        for (int i = 0; i < materials.Length; i++) materials[i] = CreateMaterial(data.materials[i], forAssets, data);

        BuildMeshes(data, materials, root, !forAssets);
        BuildColliders(data, root);
        BuildSigns(data, root);
        if (forAssets) textures.Clear();
        return materials;
    }

    // Slow breathing, never a flash: from 65% to full over a few seconds (local, cosmetic)
    private void Update()
    {
        // Slow decorative pulse: 30 Hz material writes are enough even on high-refresh displays.
        float now = Time.time;
        if (now < nextPulseAt) return;
        nextPulseAt = now + 1f / 30f;
        float k = 0.825f + 0.175f * Mathf.Sin(now * (2f * Mathf.PI / PulsePeriod));
        foreach (var (material, emission) in pulsing) material.SetColor(EmissionColorId, emission * k);
    }

    private static Material MaterialNamed(OfficeMapData data, Material[] materials, string name)
    {
        int index = data.materials.FindIndex(m => m.name == name);
        return index >= 0 ? materials[index] : null;
    }

    #region Materials

    private static Material mapGlow;
    private const string ReactorCoreName = "reactor_core";

    // Containment 09's plasma column (Resources/ReactorCore.shader), round the middle of the boxes that
    // make it up. null if it can't be drawn: it then glows like any lamp
    private Material ReactorCore(OfficeMapData data)
    {
        Shader shader = Resources.Load<Shader>("ReactorCore");
        if (shader == null || !shader.isSupported) return null;
        int index = data.materials.FindIndex(m => m.name == ReactorCoreName);
        int box = data.boxes.FindIndex(b => b.material == index);
        if (box < 0) return null;
        Vector3 middle = data.boxes[box].center, size = data.boxes[box].size;
        var material = new Material(shader) { name = "Office " + ReactorCoreName };
        material.SetVector("_BaseColor", new Vector4(middle.x, middle.z, Mathf.Max(size.x, size.z) * 0.5f, 1f));
        material.SetColor(EmissionColorId, Color.white);
        return material;
    }

    // forAssets: a bake needs a shader that reads lightmaps
    private Material CreateMaterial(OfficeMapData.MaterialDef def, bool forAssets = false, OfficeMapData data = null)
    {
        Material material;
        if (def.name == ReactorCoreName && !forAssets && data != null && (material = ReactorCore(data)) != null) return material;
        if (def.kind == OfficeMapData.MaterialKind.Opaque && !forAssets && MapSurface.Supported)
        {
            if (def.name == "window" && (material = MapSurface.Window(def.color)) != null)
            {
                material.name = "Office window";
                return material;
            }
            string surface = MapSurface.KindOf(def.name, def.texture, def.smoothness);
            if (surface != null)
            {
                material = MapSurface.Create(surface, def.color, def.smoothness, def.tile, surface == def.texture);
                material.name = "Office " + def.name;
                return material;
            }
        }
        switch (def.kind)
        {
            case OfficeMapData.MaterialKind.Glass:
                material = new Material(glassTemplate);
                break;
            case OfficeMapData.MaterialKind.Glow:
                // Simple Lit with emission (Resources/MapGlow.mat, which also keeps that shader variant in
                // the build): the glow is almost all emission, so Lit's reflections and highlights only
                // cost per-pixel work on thousands of lamps and strips. The Lit template if it's missing.
                if (mapGlow == null) mapGlow = Resources.Load<Material>("MapGlow");
                material = new Material(mapGlow != null ? mapGlow : glowTemplate);
                break;
            default:
                // Simple Lit: flat colours and patterns need no PBR, and it is much cheaper per pixel in
                // the browser (already in the build through the town pack's material); Lit if missing
                Shader lit = Shader.Find("Universal Render Pipeline/Simple Lit");
                if (lit == null) lit = Shader.Find("Universal Render Pipeline/Lit");
                // The fallback is the glow material with its glow turned off below
                material = lit != null ? new Material(lit) : new Material(glowTemplate);
                material.DisableKeyword("_EMISSION");
                break;
        }
        material.name = "Office " + def.name;

        Color color = def.color;
        SetColor(material, "_BaseColor", color);
        SetColor(material, "_Color", color);
        if (def.kind == OfficeMapData.MaterialKind.Glow)
        {
            SetColor(material, "_EmissionColor", new Color(color.r, color.g, color.b) * GlowStrength);
        }
        // The ceiling panels are what lights the rooms in the lightmaps, as the ceiling shuts out the sky
        material.globalIlluminationFlags = def.kind == OfficeMapData.MaterialKind.Glow
            ? MaterialGlobalIlluminationFlags.BakedEmissive
            : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", def.smoothness);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
        if (material.HasProperty("_BaseMap"))
        {
            material.SetTexture("_BaseMap", Pattern(def.texture));
            material.SetTextureScale("_BaseMap", Vector2.one);
        }
        if (material.HasProperty("_BumpMap")) material.SetTexture("_BumpMap", null);
        if (def.kind == OfficeMapData.MaterialKind.Opaque && !forAssets) ToonLook.Follow(material, false);
        if (def.kind == OfficeMapData.MaterialKind.Glass && !forAssets) ToonLook.FollowGlass(material);
        return material;
    }

    private static void SetColor(Material material, string property, Color color)
    {
        if (material.HasProperty(property)) material.SetColor(property, color);
    }

    // Light grey patterns that tint the material's colour: planks, carpet weave, tiles and so on.
    // null for plain materials. "mountains" is the frosted film on the glass walls: see Mountains.
    internal static Texture2D Pattern(string kind)
    {
        if (kind == "none") return null;
        if (textures.TryGetValue(kind, out Texture2D cached) && cached != null) return cached;
        if (kind == "mountains") return textures[kind] = Mountains();

        const int size = 256;
        var random = new System.Random(kind.GetHashCode() & 0x7fffffff);
        var pixels = new Color32[size * size];
        float[] noise = new float[size * size];
        for (int i = 0; i < noise.Length; i++) noise[i] = (float)random.NextDouble();

        // Per-plank tints and offsets for the wood
        const int planks = 8;
        float[] plankTint = new float[planks];
        float[] plankShift = new float[planks];
        for (int i = 0; i < planks; i++)
        {
            plankTint[i] = 0.82f + 0.18f * (float)random.NextDouble();
            plankShift[i] = (float)random.NextDouble();
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float v = 1f;
                float n = noise[y * size + x];
                switch (kind)
                {
                    case "wood":
                    {
                        int plank = y * planks / size;
                        float along = (x / (float)size + plankShift[plank]) % 1f;
                        float grain = 0.93f + 0.07f * Mathf.Sin((y * 0.9f + noise[(y * size + x / 16) % noise.Length] * 3f));
                        v = plankTint[plank] * grain * (0.97f + 0.03f * n);
                        // Gaps between planks and staggered plank ends
                        if (y % (size / planks) == 0 || along < 0.006f) v *= 0.6f;
                        break;
                    }
                    case "carpet":
                        v = 0.86f + 0.14f * n;
                        if (((x + y) & 3) == 0) v *= 0.95f;
                        break;
                    case "tile":
                        v = 0.95f + 0.05f * n;
                        if (x < 3 || y < 3) v *= 0.82f;
                        break;
                    case "concrete":
                    {
                        float smooth = (noise[y * size + x] + noise[((y + 1) % size) * size + x] + noise[y * size + (x + 1) % size]) / 3f;
                        v = 0.88f + 0.12f * smooth;
                        break;
                    }
                    case "grass":
                        v = 0.72f + 0.28f * n;
                        break;
                    case "checker":
                        // Carpet tiles laid in alternating directions: a soft check
                        v = ((((x >> 6) + (y >> 6)) & 1) == 0 ? 1f : 0.88f) * (0.9f + 0.1f * n);
                        break;
                    case "panels":
                        // Facade panels: two to a repeat, with a dark joint between them
                        v = 0.94f + 0.06f * n;
                        if (x % (size / 2) < 3) v *= 0.55f;
                        break;
                    case "boards":
                        // Wide boards running one way (decking, paving, weathered cladding)
                    {
                        int board = x * 6 / size;
                        v = (0.85f + 0.15f * ((board * 37) % 7) / 7f) * (0.95f + 0.05f * n);
                        if (x % (size / 6) < 2) v *= 0.55f;
                        break;
                    }
                    case "gravel":
                        v = 0.65f + 0.35f * n * n + (noise[(x * 7 + y * 13) % noise.Length] < 0.08f ? 0.2f : 0f);
                        break;
                }
                byte b = (byte)Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
                pixels[y * size + x] = new Color32(b, b, b, 255);
            }
        }

        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Office " + kind };
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Trilinear;
        texture.anisoLevel = 4;
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        textures[kind] = texture;
        return texture;
    }

    // The film's mountains: (middle, half width, height in m, tone) along one 6 m repeat
    private const float MountainFoot = 0.95f;
    private static readonly float[,] peaks =
    {
        { 0.08f, 0.20f, 2.55f, 1f }, { 0.40f, 0.24f, 2.25f, 1f }, { 0.74f, 0.17f, 2.65f, 1f },
        { 0.25f, 0.09f, 1.75f, 0.86f }, { 0.58f, 0.11f, 1.95f, 0.86f }, { 0.93f, 0.10f, 1.70f, 0.86f },
    };

    // The film's tone at u (0 to 1 along the repeat) and h metres up, or 0 where the glass is clear.
    // OfficeGlass uses it too, so bots can't see through what players can't.
    internal static float MountainTone(float u, float h)
    {
        if (h < MountainFoot) return 0f;
        float best = 0f, tone = 0f;
        for (int i = 0; i < peaks.GetLength(0); i++)
        {
            float du = Mathf.Abs(u - peaks[i, 0]);
            du = Mathf.Min(du, 1f - du);
            float ridge = peaks[i, 2] - du / peaks[i, 1] * (peaks[i, 2] - MountainFoot);
            if (ridge > h && ridge > best) { best = ridge; tone = peaks[i, 3]; }
        }
        return tone;
    }

    // The frosted film on the glass walls, as in the real offices: a range of mountains from 0.95 m
    // up to about 2.6 m (two tones, the far peaks lighter), with a row of small orange rings at 0.72
    // m, clear glass everywhere else. One repeat covers 6 m by 6 m of wall (the frost material's
    // tile) with v = 0 at the floor, so the panes are drawn with world-position UVs.
    private static Texture2D Mountains()
    {
        const int size = 512, fine = 4;
        const float span = 6f;
        // The film at a point of the repeat (0 to 1 both ways); clear where alpha is 0
        Color32 Film(float u, float v)
        {
            float h = span * v;
            // Rings: 24 to a repeat (one every 25 cm)
            float rx = ((u * 24f) % 1f - 0.5f) * (span / 24f), ry = h - 0.72f;
            float r = Mathf.Sqrt(rx * rx + ry * ry);
            if (r > 0.04f && r < 0.065f) return new Color32(235, 125, 45, 255);
            float tone = MountainTone(u, h);
            byte grey = (byte)Mathf.RoundToInt(tone * 255f);
            return tone > 0f ? new Color32(grey, grey, grey, 255) : new Color32(255, 255, 255, 0);
        }

        var plain = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            plain[y * size + x] = Film((x + 0.5f) / size, (y + 0.5f) / size);

        // Pixels on an edge get the average of finer samples, so the slopes and rings aren't stepped up close
        var pixels = (Color32[])plain.Clone();
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Color32 here = plain[y * size + x];
            bool Differs(int nx, int ny)
            {
                Color32 c = plain[(ny + size) % size * size + (nx + size) % size];
                return c.a != here.a || c.r != here.r || c.b != here.b;
            }
            if (!Differs(x - 1, y) && !Differs(x + 1, y) && !Differs(x, y - 1) && !Differs(x, y + 1)) continue;
            int red = 0, green = 0, blue = 0, covered = 0;
            for (int j = 0; j < fine; j++)
            for (int i = 0; i < fine; i++)
            {
                Color32 c = Film((x + (i + 0.5f) / fine) / size, (y + (j + 0.5f) / fine) / size);
                if (c.a == 0) continue;
                red += c.r; green += c.g; blue += c.b; covered++;
            }
            if (covered > 0)
                pixels[y * size + x] = new Color32((byte)(red / covered), (byte)(green / covered), (byte)(blue / covered),
                    (byte)(255 * covered / (fine * fine)));
        }
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Office mountains" };
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Trilinear;
        texture.anisoLevel = 4;
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    #endregion

    #region Meshes

    internal class MeshBuilder
    {
        public readonly List<Vector3> vertices = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> triangles = new List<int>();
        // Corner shading (AddShadedBox), empty when nothing in the mesh has any
        public readonly List<Color32> colors = new List<Color32>();
        // How far each face's four edges are, in metres plus 1, for the cel shading's lines on map
        // surfaces (InkEdges), kept in uv3; null for a mesh without them, zero for a vertex without them
        public List<Vector4> edges;

        public void Clear()
        {
            vertices.Clear(); normals.Clear(); uvs.Clear(); triangles.Clear(); colors.Clear(); edges?.Clear();
        }

        public void PadEdges()
        {
            while (edges != null && edges.Count < vertices.Count) edges.Add(Vector4.zero);
        }

        // Unshaded (white) up to the vertices added so far
        public void PadColors()
        {
            while (colors.Count < vertices.Count) colors.Add(new Color32(255, 255, 255, 255));
        }

        // Puts the geometry into a mesh, replacing what it had
        public void Fill(Mesh mesh)
        {
            mesh.Clear();
            if (vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
        }
    }

    private void AddStationFrame(Transform emblem, CoopMod kind, Material material)
    {
        int sides;
        float width = 1.24f, height = 1.24f;
        switch (kind)
        {
            case CoopMod.ShieldPlus: sides = 6; break;
            case CoopMod.QuickCharge: sides = 3; width = 1.34f; break;
            case CoopMod.Reboot: sides = 20; break;
            case CoopMod.Overdrive: sides = 5; break;
            case CoopMod.CapAmplifier: sides = 8; break;
            case CoopMod.AmmoForge: sides = 4; width = 1.42f; height = 1.05f; break;
            default: sides = 4; break;
        }
        var frame = new GameObject("Equipment hologram frame");
        frame.layer = gameObject.layer;
        frame.transform.SetParent(emblem, false);
        frame.transform.localRotation = Quaternion.Euler(-45f, 0f, -45f);
        var line = frame.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.useWorldSpace = false;
        line.loop = true;
        line.positionCount = sides;
        line.startWidth = line.endWidth = 0.055f;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        Color color = Manager.StationColor(kind);
        line.startColor = line.endColor = color;
        for (int i = 0; i < sides; i++)
        {
            float angle = Mathf.PI * 0.5f + Mathf.PI * 2f * i / sides;
            float radius = kind == CoopMod.CapAmplifier && i % 2 != 0 ? 0.77f : 1f;
            line.SetPosition(i, new Vector3(Mathf.Cos(angle) * width * radius, Mathf.Sin(angle) * height * radius, 0f));
        }
    }

    private void BuildMeshes(OfficeMapData data, Material[] materials, Transform root, bool upload)
    {
        // Merge boxes by material, shadow casting and square
        var groups = new Dictionary<(int material, bool shadows, bool far, int cx, int cz), MeshBuilder>();
        // Map surface materials get corner shading in their meshes' vertex colours
        var shaded = new Material[materials.Length];
        for (int i = 0; i < materials.Length; i++)
            if (MapSurface.IsSurface(materials[i])) shaded[i] = MapSurface.Shaded(materials[i]);
        var solid = new bool[materials.Length];
        for (int i = 0; i < materials.Length; i++) solid[i] = data.materials[i].kind == OfficeMapData.MaterialKind.Opaque && !IsPlant(data.materials[i].name);
        var ink = new InkEdges(data, solid);
        MeshBuilder NewBuilder(int material) => new MeshBuilder { edges = solid[material] ? new List<Vector4>() : null };
        int cargoTrim = data.materials.FindIndex(m => m.name == "trim");
        int cargoFrame = data.materials.FindIndex(m => m.name == "frame");
        if (cargoFrame < 0) cargoFrame = data.materials.FindIndex(m => m.name == "edge");
        foreach (OfficeMapData.Box box in data.boxes)
        {
            if (box.material < 0) continue;
            float cell = box.far ? FarCellSize : data.cellSize > 0f ? data.cellSize : CellSize;
            var key = (box.material, box.castShadows, box.far, Mathf.FloorToInt(box.center.x / cell), Mathf.FloorToInt(box.center.z / cell));
            if (!groups.TryGetValue(key, out MeshBuilder builder)) groups[key] = builder = NewBuilder(box.material);
            int start = builder.vertices.Count;
            float bevel = OfficeMapData.CargoChamfer(box, data.materials[box.material].name);
            if (bevel > 0f)
            {
                int trim = cargoTrim >= 0 ? cargoTrim : box.material;
                int frame = cargoFrame >= 0 ? cargoFrame : trim;
                MeshBuilder Section(int material)
                {
                    var section = (material, box.castShadows, box.far, key.Item4, key.Item5);
                    if (!groups.TryGetValue(section, out MeshBuilder result)) groups[section] = result = NewBuilder(material);
                    return result;
                }
                AddCargoHull(builder, Section(trim), Section(frame), box, data.materials[box.material].tile,
                    data.materials[trim].tile, data.materials[frame].tile, bevel);
            }
            else if (shaded[box.material] != null && !box.far && box.pitch == 0f && (!box.drawBottom || !box.drawTop))
                AddShadedBox(builder, box, data.materials[box.material].tile);
            else AddBox(builder, box.center, box.size, data.materials[box.material].tile, box.drawBottom, box.drawTop, box.yaw);
            if (bevel <= 0f && builder.edges != null) ink.Trim(builder, start, box);
        }

        Transform parent = new GameObject("Meshes").transform;
        parent.SetParent(root, false);
        foreach (var entry in groups)
        {
            MeshBuilder b = entry.Value;
            var mesh = new Mesh { name = "Office " + data.materials[entry.Key.material].name };
            if (b.vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
            mesh.SetVertices(b.vertices);
            mesh.SetNormals(b.normals);
            mesh.SetUVs(0, b.uvs);
            bool shade = b.colors.Count > 0;
            if (shade)
            {
                b.PadColors();
                mesh.SetColors(b.colors);
            }
            if (b.edges != null)
            {
                b.PadEdges();
                mesh.SetUVs(3, b.edges);
            }
            mesh.SetTriangles(b.triangles, 0);
            mesh.RecalculateBounds();
            if (upload) mesh.UploadMeshData(true);

            var go = new GameObject(mesh.name);
            go.layer = gameObject.layer;
            go.transform.SetParent(parent, false);
            go.isStatic = true;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = shade ? shaded[entry.Key.material] : materials[entry.Key.material];
            renderer.shadowCastingMode = entry.Key.shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = data.materials[entry.Key.material].kind != OfficeMapData.MaterialKind.Glow;
        }
    }

    // Six faces, each with UVs taken from world position along the face (divided by the tile size),
    // or running 0 to 1 across each face when tile is 0
    // (No tangents: the map's materials have no normal maps.) bottom/top: false leaves out a face that
    // can never be seen.
    internal static void AddBox(MeshBuilder b, Vector3 c, Vector3 s, float tile, bool bottom = true, bool top = true)
    {
        Vector3 h = s * 0.5f;
        Vector3 min = c - h, max = c + h;
        // normal, then two corners spanning the face via its u and v axes
        if (top) AddFace(b, Vector3.up, new Vector3(min.x, max.y, min.z), Vector3.right * s.x, Vector3.forward * s.z, tile);
        if (bottom) AddFace(b, Vector3.down, new Vector3(min.x, min.y, max.z), Vector3.right * s.x, Vector3.back * s.z, tile);
        AddFace(b, Vector3.forward, new Vector3(max.x, min.y, max.z), Vector3.left * s.x, Vector3.up * s.y, tile);
        AddFace(b, Vector3.back, new Vector3(min.x, min.y, min.z), Vector3.right * s.x, Vector3.up * s.y, tile);
        AddFace(b, Vector3.right, new Vector3(max.x, min.y, min.z), Vector3.forward * s.z, Vector3.up * s.y, tile);
        AddFace(b, Vector3.left, new Vector3(min.x, min.y, max.z), Vector3.back * s.z, Vector3.up * s.y, tile);
    }

    // The same, turned by yaw degrees about y round its centre. Side faces keep UVs from the unturned
    // box, so patterns line up with its edges; tops and bottoms take them from world position like
    // unturned boxes, so where turned pieces overlap on a plane (prisms, rings, chamfered corners) they
    // draw the same pattern and their depth fight can't be seen
    internal static void AddBox(MeshBuilder b, Vector3 c, Vector3 s, float tile, bool bottom, bool top, float yaw)
    {
        int start = b.vertices.Count;
        AddBox(b, c, s, tile, bottom, top);
        if (yaw == 0f) return;
        Quaternion turn = Quaternion.Euler(0f, yaw, 0f);
        for (int i = start; i < b.vertices.Count; i++)
        {
            b.vertices[i] = c + turn * (b.vertices[i] - c);
            b.normals[i] = turn * b.normals[i];
            if (tile > 0f && Mathf.Abs(b.normals[i].y) > 0.5f) b.uvs[i] = new Vector2(b.vertices[i].x, b.vertices[i].z) / tile;
        }
    }

    // Baked corner shading, for a box standing on a floor (drawBottom off) or pressed against a ceiling
    // (drawTop off): its sides darken towards that edge, in a band split off the face (the whole side on
    // a low box), so walls, cover and props sit into the floor and ceiling without real ambient
    // occlusion. Undrawn faces stay out, as in AddBox; the shade is in the vertex colours.
    private const float FootBand = .45f, CrownBand = .35f;
    private static readonly byte FootWall = 204, FootLow = 184, Crown = 219;

    private static void AddShadedBox(MeshBuilder b, OfficeMapData.Box box, float tile)
    {
        b.PadColors();
        int start = b.vertices.Count;
        Vector3 c = box.center, s = box.size, h = s * 0.5f;
        Vector3 min = c - h, max = c + h;
        if (box.drawTop) AddFace(b, Vector3.up, new Vector3(min.x, max.y, min.z), Vector3.right * s.x, Vector3.forward * s.z, tile);
        if (box.drawBottom) AddFace(b, Vector3.down, new Vector3(min.x, min.y, max.z), Vector3.right * s.x, Vector3.back * s.z, tile);
        b.PadColors();

        // Heights up the side (from its foot) where the shade changes, and the shade at each
        float foot = box.drawBottom ? 0f : Mathf.Min(FootBand, s.y * (box.drawTop ? 1f : 0.5f));
        float crown = box.drawTop ? 0f : Mathf.Min(CrownBand, s.y - foot);
        byte footShade = box.drawBottom ? (byte)255 : s.y > 2.2f ? FootWall : FootLow;
        byte crownShade = box.drawTop ? (byte)255 : Crown;
        var heights = new List<float> { 0f };
        var shades = new List<byte> { footShade };
        if (foot > 0f && foot < s.y) { heights.Add(foot); shades.Add(255); }
        if (crown > 0f && s.y - crown > heights[heights.Count - 1] + 0.01f) { heights.Add(s.y - crown); shades.Add(255); }
        heights.Add(s.y);
        shades.Add(crownShade);

        void Side(Vector3 normal, Vector3 origin, Vector3 u)
        {
            for (int k = 0; k + 1 < heights.Count; k++)
            {
                int at = b.vertices.Count;
                AddFace(b, normal, origin + Vector3.up * heights[k], u, Vector3.up * (heights[k + 1] - heights[k]), tile);
                // The band's edges are the whole side's
                for (int i = at; b.edges != null && i < at + 4; i++) b.edges[i] += new Vector4(0f, heights[k], 0f, s.y - heights[k + 1]);
                byte low = shades[k], high = shades[k + 1];
                b.colors.Add(new Color32(low, low, low, 255)); b.colors.Add(new Color32(low, low, low, 255));
                b.colors.Add(new Color32(high, high, high, 255)); b.colors.Add(new Color32(high, high, high, 255));
            }
        }
        Side(Vector3.forward, new Vector3(max.x, min.y, max.z), Vector3.left * s.x);
        Side(Vector3.back, new Vector3(min.x, min.y, min.z), Vector3.right * s.x);
        Side(Vector3.right, new Vector3(max.x, min.y, min.z), Vector3.forward * s.z);
        Side(Vector3.left, new Vector3(min.x, min.y, max.z), Vector3.back * s.z);

        if (box.yaw == 0f) return;
        Quaternion turn = Quaternion.Euler(0f, box.yaw, 0f);
        for (int i = start; i < b.vertices.Count; i++)
        {
            b.vertices[i] = c + turn * (b.vertices[i] - c);
            b.normals[i] = turn * b.normals[i];
            if (tile > 0f && Mathf.Abs(b.normals[i].y) > 0.5f) b.uvs[i] = new Vector2(b.vertices[i].x, b.vertices[i].z) / tile;
        }
    }

    // Eight-sided cargo hull with full-height broad faces and a flat top at exactly the authored
    // cover height. It uses the existing material/sector mesh, not an extra renderer per crate.
    private static void AddCargoHull(MeshBuilder b, MeshBuilder trim, MeshBuilder frame, OfficeMapData.Box box,
        float tile, float trimTile, float frameTile, float bevel)
    {
        float x = box.size.x * 0.5f, z = box.size.z * 0.5f, y = box.size.y * 0.5f;
        Vector2[] outline = {
            new(-x + bevel, -z), new(x - bevel, -z), new(x, -z + bevel), new(x, z - bevel),
            new(x - bevel, z), new(-x + bevel, z), new(-x, z - bevel), new(-x, -z + bevel)
        };
        Quaternion turn = box.Rotation;
        Vector3 Point(Vector2 p, float height) => box.center + turn * new Vector3(p.x, height, p.y);
        for (int i = 0; i < outline.Length; i++)
        {
            Vector3 a = Point(outline[i], -y), next = Point(outline[(i + 1) % outline.Length], -y);
            Vector3 u = next - a, v = Vector3.up * box.size.y;
            Vector3 normal = Vector3.Cross(v, u).normalized;
            // Partition the actual hull surface instead of layering coplanar decals.
            // Corners and structural rails retain the crate's exact original extents.
            if ((i & 1) != 0)
            {
                AddFace(frame, normal, a, u, v, frameTile);
                continue;
            }
            Vector3 foot = v * 0.12f, crown = v * 0.10f;
            Vector3 middle = v - foot - crown;
            Vector3 side = u * Mathf.Min(0.09f, 0.075f / u.magnitude);
            AddFace(trim, normal, a, u, foot, trimTile);
            AddFace(trim, normal, a + v - crown, u, crown, trimTile);
            AddFace(frame, normal, a + foot, side, middle, frameTile);
            AddFace(frame, normal, a + foot + u - side, side, middle, frameTile);
            AddFace(b, normal, a + foot + side, u - side * 2f, middle, tile);
        }
        void Cap(float height, bool top)
        {
            int start = b.vertices.Count;
            foreach (Vector2 p in outline)
            {
                Vector3 point = Point(p, height);
                b.vertices.Add(point);
                b.normals.Add(top ? Vector3.up : Vector3.down);
                b.uvs.Add(tile > 0f ? new Vector2(point.x, point.z) / tile :
                    new Vector2((p.x + x) / box.size.x, (p.y + z) / box.size.z));
            }
            for (int i = 1; i < outline.Length - 1; i++)
            {
                b.triangles.Add(start);
                b.triangles.Add(start + (top ? i + 1 : i));
                b.triangles.Add(start + (top ? i : i + 1));
            }
        }
        if (box.drawTop) Cap(y, true);
        if (box.drawBottom) Cap(-y, false);
    }

    // Plants get no lines: they'd draw every box of a bush
    private static bool IsPlant(string material) =>
        material == "leaves" || material == "leaves2" || material == "shrub" || material == "shrub2" || material == "conifer" || material == "twig" || material == "reed";

    // Which face edges get a line from the cel shading (Resources/MapSurface.shader): not one where the next
    // box carries the same surface on, so floors and walls laid out in pieces don't show their seams
    private sealed class InkEdges
    {
        private const float Cell = 4f, None = 1000f;
        private readonly Dictionary<(int material, int x, int z), List<OfficeMapData.Box>> cells =
            new Dictionary<(int material, int x, int z), List<OfficeMapData.Box>>();

        public InkEdges(OfficeMapData data, bool[] solid)
        {
            foreach (OfficeMapData.Box box in data.boxes)
            {
                if (box.material < 0 || !solid[box.material] || box.far || box.yaw != 0f || box.pitch != 0f) continue;
                Vector3 min = box.center - box.size * 0.5f, max = box.center + box.size * 0.5f;
                for (int x = Mathf.FloorToInt(min.x / Cell); x <= Mathf.FloorToInt(max.x / Cell); x++)
                for (int z = Mathf.FloorToInt(min.z / Cell); z <= Mathf.FloorToInt(max.z / Cell); z++)
                {
                    var key = (box.material, x, z);
                    if (!cells.TryGetValue(key, out var list)) cells[key] = list = new List<OfficeMapData.Box>();
                    list.Add(box);
                }
            }
        }

        // The faces the box just added, from vertex 'start' on (four vertices each)
        public void Trim(MeshBuilder b, int start, OfficeMapData.Box box)
        {
            for (int f = start; f + 3 < b.vertices.Count; f += 4)
            {
                Vector3 normal = b.normals[f];
                bool flat = Mathf.Abs(normal.y) > 0.5f;
                // Far scenery, and the overlapping tops of turned pieces (prisms, rings): no lines. Their
                // sides keep the top and bottom ones.
                bool none = box.far || box.pitch != 0f || (box.yaw != 0f && flat);
                if (none)
                {
                    for (int i = f; i < f + 4; i++) b.edges[i] = Vector4.zero;
                    continue;
                }
                Vector4 hide = Vector4.zero;
                if (box.yaw != 0f) hide = new Vector4(None, 0f, None, 0f);
                else
                {
                    Vector3 p0 = b.vertices[f], p1 = b.vertices[f + 1], p2 = b.vertices[f + 2], p3 = b.vertices[f + 3];
                    Vector3 right = (p1 - p0).normalized, up = (p3 - p0).normalized;
                    if (GoesOn(box.material, p0, p3, -right, normal)) hide.x = None;
                    if (GoesOn(box.material, p0, p1, -up, normal)) hide.y = None;
                    if (GoesOn(box.material, p1, p2, right, normal)) hide.z = None;
                    if (GoesOn(box.material, p3, p2, up, normal)) hide.w = None;
                }
                if (hide != Vector4.zero) for (int i = f; i < f + 4; i++) b.edges[i] += hide;
            }
        }

        // The same surface carries on past the whole edge from a to b
        private bool GoesOn(int material, Vector3 a, Vector3 b, Vector3 outward, Vector3 normal)
        {
            for (int i = 1; i <= 3; i++)
            {
                Vector3 beside = Vector3.Lerp(a, b, i * 0.25f) + outward * 0.02f;
                if (!Carries(material, beside - normal * 0.005f, beside + normal * 0.005f)) return false;
            }
            return true;
        }

        // A box of this material holds the point just under the surface but not the one just above it
        private bool Carries(int material, Vector3 under, Vector3 above)
        {
            if (!cells.TryGetValue((material, Mathf.FloorToInt(under.x / Cell), Mathf.FloorToInt(under.z / Cell)), out var list)) return false;
            foreach (OfficeMapData.Box box in list)
                if (Holds(box, under) && !Holds(box, above)) return true;
            return false;
        }

        private static bool Holds(OfficeMapData.Box box, Vector3 p)
        {
            Vector3 d = p - box.center;
            return Mathf.Abs(d.x) * 2f < box.size.x && Mathf.Abs(d.y) * 2f < box.size.y && Mathf.Abs(d.z) * 2f < box.size.z;
        }
    }

    private static void AddFace(MeshBuilder b, Vector3 normal, Vector3 origin, Vector3 u, Vector3 v, float tile)
    {
        int start = b.vertices.Count;
        if (b.edges != null)
        {
            b.PadEdges();
            float width = u.magnitude, height = v.magnitude;
            b.edges.Add(new Vector4(1f, 1f, 1f + width, 1f + height));
            b.edges.Add(new Vector4(1f + width, 1f, 1f, 1f + height));
            b.edges.Add(new Vector4(1f + width, 1f + height, 1f, 1f));
            b.edges.Add(new Vector4(1f, 1f + height, 1f + width, 1f));
        }
        Vector3[] corners = { origin, origin + u, origin + u + v, origin + v };
        foreach (Vector3 p in corners)
        {
            b.vertices.Add(p);
            b.normals.Add(normal);
        }
        if (tile > 0f)
        {
            foreach (Vector3 p in corners) b.uvs.Add(WorldUv(p, normal) / tile);
        }
        else
        {
            b.uvs.Add(new Vector2(0f, 0f)); b.uvs.Add(new Vector2(1f, 0f));
            b.uvs.Add(new Vector2(1f, 1f)); b.uvs.Add(new Vector2(0f, 1f));
        }
        // u and v are the face's right and up as seen from outside, so these are clockwise from there
        b.triangles.Add(start); b.triangles.Add(start + 2); b.triangles.Add(start + 1);
        b.triangles.Add(start); b.triangles.Add(start + 3); b.triangles.Add(start + 2);
    }

    private static Vector2 WorldUv(Vector3 p, Vector3 normal)
    {
        if (normal.y != 0f) return new Vector2(p.x, p.z);
        if (normal.z != 0f) return new Vector2(p.x, p.y);
        return new Vector2(p.z, p.y);
    }

    #endregion

    #region Colliders, signs and spawns

    private static void RegisterImpactSurfaces(OfficeMapData data, Transform root)
    {
        Transform holder = root.Find("Colliders");
        if (holder == null) return;
        // A stable geometry key maps the generated or baked colliders to their source boxes.
        var materials = new Dictionary<(Vector3 center, Vector3 size, Quaternion rotation), string>();
        foreach (OfficeMapData.Box box in data.boxes)
            if (box.collider && box.material >= 0)
                materials[(box.center, box.size, box.Rotation)] = data.materials[box.material].name;
        foreach (BoxCollider collider in holder.GetComponentsInChildren<BoxCollider>(true))
        {
            var key = (collider.transform.TransformPoint(collider.center), collider.size, collider.transform.rotation);
            if (materials.TryGetValue(key, out string material)) ShotEffects.RegisterSurface(collider, material);
        }
    }

    private void BuildColliders(OfficeMapData data, Transform root)
    {
        int glassLayer = LayerMask.NameToLayer("Glass");
        if (glassLayer < 0) glassLayer = Layers.Glass;
        Transform parent = new GameObject("Colliders").transform;
        parent.SetParent(root, false);

        GameObject solid = null, glass = null;
        int solidCount = 0, glassCount = 0;
        foreach (OfficeMapData.Box box in data.boxes)
        {
            if (!box.collider) continue;
            GameObject holder;
            if (box.glass)
            {
                if (glass == null || glassCount++ % CollidersPerObject == 0) glass = Holder(parent, "Glass", glassLayer);
                holder = glass;
            }
            else
            {
                if (solid == null || solidCount++ % CollidersPerObject == 0) solid = Holder(parent, "Solid", gameObject.layer);
                holder = solid;
            }
            if (box.yaw != 0f || box.pitch != 0f)
            {
                // A rotated collider needs a transform of its own.
                var turned = new GameObject("Turned") { layer = holder.layer, isStatic = true };
                turned.transform.SetParent(parent, false);
                turned.transform.SetPositionAndRotation(box.center, box.Rotation);
                BoxCollider rotated = turned.AddComponent<BoxCollider>();
                rotated.size = box.size;
                continue;
            }
            BoxCollider collider = holder.AddComponent<BoxCollider>();
            collider.center = box.center;
            collider.size = box.size;
        }
    }

    private static GameObject Holder(Transform parent, string name, int layer)
    {
        var go = new GameObject(name) { layer = layer, isStatic = true };
        go.transform.SetParent(parent, false);
        return go;
    }

    // The breakable glass panes: OfficeGlass draws them and breaks them as the Manager says
    private void BuildGlass(OfficeMapData data, Material glass, Material frost)
    {
        if (data.panes.Count == 0) return;
        if (glass == null || frost == null)
        {
            Debug.LogError("OfficeMap: the layout has glass panes but no glass or frost material");
            return;
        }
        int glassLayer = LayerMask.NameToLayer("Glass");
        if (glassLayer < 0) glassLayer = Layers.Glass;
        int frostIndex = data.materials.FindIndex(m => m.name == "frost");
        float frostTile = frostIndex >= 0 && data.materials[frostIndex].texture != "none" ? data.materials[frostIndex].tile : 0f;
        gameObject.AddComponent<OfficeGlass>().Build(data.panes, glass, frost, glassLayer, frostTile);
    }

    private void BuildSigns(OfficeMapData data, Transform root)
    {
        Transform parent = new GameObject("Signs").transform;
        parent.SetParent(root, false);
        foreach (OfficeMapData.Sign sign in data.signs)
        {
            var go = new GameObject("Sign " + sign.text);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(sign.position, Quaternion.Euler(0f, sign.yaw, 0f));
            TextMeshPro text = go.AddComponent<TextMeshPro>();
            if (Application.isPlaying) UITheme.SetWorldFont(text);
            text.text = sign.text;
            // TextMeshPro's 3D text is a tenth of a unit per point; this makes capitals about 'height' tall
            text.fontSize = sign.height * 13f;
            text.color = sign.color;
            text.alignment = TextAlignmentOptions.Center;
            text.rectTransform.sizeDelta = new Vector2(30f, sign.height * 2f);
            text.overflowMode = TextOverflowModes.Overflow;
            if (layout == null || layout.name == "Office" || layout.name == "Downtown") FitOfficeSign(text, sign);
            if (layout != null && layout.name == "Downtown") UITheme.MakeWorldSignSingleSided(text);
        }
    }

    private static void FitOfficeSign(TextMeshPro text, OfficeMapData.Sign sign)
    {
        if (text == null) return;
        if (Application.isPlaying) UITheme.SetWorldFont(text);
        // Match the backing plates in Tools/OfficeMap/generate.py, leaving an inset on every edge.
        float width = Mathf.Max(0.6f, sign.text.Length * sign.height * 0.62f + 0.25f);
        text.rectTransform.sizeDelta = new Vector2(width - 0.12f, sign.height * 1.4f);
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.fontStyle = FontStyles.Bold;
        text.enableAutoSizing = true;
        text.fontSizeMax = sign.height * 13f;
        text.fontSizeMin = sign.height * 2f;
        text.overflowMode = TextOverflowModes.Truncate;
        text.alignment = TextAlignmentOptions.Center;
        text.margin = new Vector4(.03f, .025f, .03f, .025f);
        // Downtown has audited outward-facing text. Keep older Office sign orientations
        // unchanged until their authored directions can be checked separately.
        // The caller applies culling only to Downtown.
    }

    private void BuildSpawns(OfficeMapData data)
    {
        Transform parent = new GameObject("Spawns").transform;
        parent.SetParent(transform, false);
        var points = new Transform[data.spawns.Count];
        for (int i = 0; i < points.Length; i++)
        {
            var go = new GameObject("Spawn Point (" + i + ")");
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(data.spawns[i].position, Quaternion.Euler(0f, data.spawns[i].yaw, 0f));
            // A team's own side: in team modes its players come in there (Manager.ChooseSpawnPoint)
            if (data.spawns[i].team >= 0) go.AddComponent<SpawnSide>().team = data.spawns[i].team;
            points[i] = go.transform;
        }
        if (manager != null && points.Length > 0) manager.spawnPoints = points;
        // Domination finds these by type (Manager.BuildDominationPoints)
        foreach (OfficeMapData.CapturePoint point in data.capturePoints)
        {
            var go = new GameObject("Capture Point " + point.label);
            go.transform.SetParent(transform, false);
            go.transform.position = point.position;
            ObjectiveMarker marker = go.AddComponent<ObjectiveMarker>();
            marker.label = point.label;
            marker.radius = point.radius;
        }
    }

    // Outbreak's doors (each a solid block under an unscaled root that the door's leaf detail moves
    // with; on maps without signs of their own, the name and price on both faces: Containment 09 signs
    // its rooms above the doors and the HUD prompt gives the price), the detail shown by door state, the infected spawn
    // points, arc traps, modification stations' emblems, Workshop, Reactor objective points, boss
    // landing point and main-quest markers, for the Manager
    // Independent of the moving leaves and the main light circuit. Static luminous inlays
    // share one mesh per sector colour and add no lights, colliders or shadow casters.
    private readonly List<Mesh> routeMeshes = new List<Mesh>();

    private void OnDestroy()
    {
        foreach (Mesh mesh in routeMeshes) if (mesh != null) Destroy(mesh);
    }

    private void BuildRouteLights(Transform parent, OfficeMapData data)
    {
        var routes = new Dictionary<Color, MeshBuilder>();
        Color hub = new Color(.26f, .62f, .76f);
        Color reactor = new Color(.94f, .53f, .16f);
        Color engineering = new Color(.63f, .43f, .87f);
        foreach (var door in data.doors)
        {
            if (door.cost <= 0 || door.id == 10 || door.id == 11 || door.size.y < 3f) continue;
            Color tint = door.id switch
            {
                1 => engineering,
                2 => new Color(.87f, .42f, .54f),
                4 or 6 => new Color(.22f, .76f, .51f),
                5 or 7 => reactor,
                8 or 12 or 13 => new Color(.42f, .53f, .94f),
                9 => new Color(.9f, .73f, .35f),
                _ => hub
            };
            if (!routes.TryGetValue(tint, out MeshBuilder mesh)) routes[tint] = mesh = new MeshBuilder();
            bool alongX = door.size.x > door.size.z;
            Vector3 across = alongX ? Vector3.right : Vector3.forward;
            Vector3 normal = alongX ? Vector3.forward : Vector3.right;
            float width = Mathf.Max(door.size.x, door.size.z);
            Vector3 sill = door.center - Vector3.up * (door.size.y * .5f);
            for (int side = -1; side <= 1; side += 2)
            {
                for (int edge = -1; edge <= 1; edge += 2)
                {
                    Vector3 foot = sill + across * ((width * .5f - .24f) * edge);
                    AddBox(mesh, foot + normal * (side * 1.42f) + Vector3.up * .024f,
                        normal * 1.54f + across * .055f + Vector3.up * .018f, 1f);
                    AddBox(mesh, sill + across * (width * .5f * edge) + normal * (side * .59f)
                        + Vector3.up * 1.08f, across * .055f + Vector3.up * 1.76f + normal * .035f, 1f);
                    // Two half strokes meet at the tip, pointing into the opening.
                    AddBox(mesh, sill + normal * (side * 1.65f) + across * (edge * .21f) + Vector3.up * .028f,
                        new Vector3(.52f, .017f, .065f), 1f, true, true, (alongX ? 0f : 90f) + (alongX ? -1f : 1f) * side * edge * 32f);
                }
            }
        }
        foreach (var route in routes)
        {
            var go = new GameObject("Emergency route", typeof(MeshFilter), typeof(MeshRenderer)) { layer = gameObject.layer };
            go.transform.SetParent(parent, false);
            var mesh = new Mesh { name = "Threshold inlays" };
            route.Value.Fill(mesh);
            mesh.UploadMeshData(true);
            routeMeshes.Add(mesh);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = DroneBody.GlowMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            var block = new MaterialPropertyBlock();
            block.SetColor("_BaseColor", route.Key * .55f);
            block.SetColor("_EmissionColor", route.Key * .4f);
            renderer.SetPropertyBlock(block);
        }

        // The blind returns at the two approaches to the Hub.
        foreach (var zone in data.zones)
        {
            if (zone.name != "hub") continue;
            for (int side = -1; side <= 1; side += 2)
            {
                var sign = new GameObject("Hub turn", typeof(TextMeshPro)) { layer = gameObject.layer };
                sign.transform.SetParent(parent, false);
                sign.transform.localPosition = new Vector3(27f * side, 2.15f, -19.52f);
                var text = sign.GetComponent<TextMeshPro>();
                UITheme.SetWorldFont(text);
                text.richText = false;
                text.text = side < 0 ? "CENTRAL HUB  >>" : "<<  CENTRAL HUB";
                text.fontSize = 4.2f;
                text.color = hub;
                text.rectTransform.sizeDelta = new Vector2(4.7f, .62f);
                UITheme.FitWorldSign(text);
            }
            break;
        }
    }

    private void BuildCoopMap(OfficeMapData data, Material[] materials)
    {
        if (data.doors.Count == 0 && data.infectedSpawns.Count == 0 && data.launchPads.Count == 0 && data.traps.Count == 0
            && data.workshops.Count == 0 && data.stations.Count == 0 && data.questPoints.Count == 0
            && data.coolingTerminals.Count == 0 && !data.hasPowerConsole && !data.hasAmmoStation && !data.hasArena) return;
        Transform parent = new GameObject("Outbreak").transform;
        parent.SetParent(transform, false);
        if (materials == null) materials = new Material[data.materials.Count];
        Material Get(int index) => materials[index] != null ? materials[index] : materials[index] = CreateMaterial(data.materials[index], false, data);

        if (data.questPoints.Count > 0 && data.hasPowerConsole) BuildRouteLights(parent, data);
        var doors = new List<CoopMapDoor>();
        foreach (OfficeMapData.Door door in data.doors)
        {
            int effectiveCost = data.hasPowerConsole && data.questPoints.Count > 0 ? FacilityBalance.DoorCost(door.id, door.cost) : door.cost;
            var root = new GameObject("Door " + door.name) { layer = gameObject.layer };
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(door.center, Quaternion.identity);
            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = "Block";
            block.layer = gameObject.layer;
            block.transform.SetParent(root.transform, false);
            block.transform.localScale = door.size;
            block.GetComponent<MeshFilter>().sharedMesh = SetDressing.SceneryMesh(PrimitiveType.Cube, true);
            int materialIndex = data.materials.FindIndex(m => m.name == door.material);
            if (materialIndex >= 0) block.GetComponent<MeshRenderer>().sharedMaterial = Get(materialIndex);
            string label = door.effect == CoopMapDoor.VaultEffect ? $"{door.name}\n<size=60%>SEALED  ·  {effectiveCost} SCRAP</size>"
                : door.cost > 0 ? $"{door.name}\n<size=60%>{effectiveCost} SCRAP</size>" : $"{door.name}\n<size=60%>OPENS FOR THE BOSS</size>";
            // Text on the long faces, facing out both ways, sized to fit the face (wrapping if it must),
            // unless the map signs its doors itself (the quest map, Containment 09)
            bool alongX = door.size.x >= door.size.z;
            float faceWidth = Mathf.Max(door.size.x, door.size.z);
            bool signedMap = data.questPoints.Count > 0;
            for (int side = -1; side <= 1 && !signedMap; side += 2)
            {
                var go = new GameObject("Label");
                go.transform.SetParent(root.transform, false);
                Vector3 normal = alongX ? new Vector3(0f, 0f, side) : new Vector3(side, 0f, 0f);
                float depth = (alongX ? door.size.z : door.size.x) / 2f + 0.06f;
                go.transform.SetPositionAndRotation(door.center + normal * depth + Vector3.up * door.size.y * 0.2f, Quaternion.LookRotation(-normal));
                TextMeshPro text = go.AddComponent<TextMeshPro>();
                UITheme.SetWorldFont(text);
                text.text = label;
                text.color = new Color(0.12f, 0.16f, 0.21f);
                text.alignment = TextAlignmentOptions.Center;
                text.rectTransform.sizeDelta = new Vector2(Mathf.Max(0.5f, faceWidth - 0.7f), Mathf.Max(0.5f, door.size.y * 0.36f));
                text.textWrappingMode = TextWrappingModes.Normal;
                text.enableAutoSizing = true;
                text.fontSizeMin = 2f;
                text.fontSizeMax = 8f;
                text.overflowMode = TextOverflowModes.Overflow;
            }
            doors.Add(new CoopMapDoor
            {
                id = door.id,
                cost = effectiveCost,
                effect = door.effect,
                name = door.name,
                bounds = door.Bounds,
                body = root,
                collider = block.GetComponent<Collider>(),
                restPosition = door.center,
            });
        }

        // Door and objective detail: merged per state and material. Leaf parts go under the door block
        // they touch, so they move with it.
        var visuals = new List<CoopMapDoorVisual>();
        var groups = new Dictionary<(int door, string state, int material, int leaf), MeshBuilder>();
        foreach (OfficeMapData.DoorVisual visual in data.doorVisuals)
        {
            int leaf = -1;
            if (visual.state == "leaf")
            {
                for (int i = 0; i < doors.Count; i++)
                {
                    Bounds near = doors[i].bounds;
                    near.Expand(0.5f);
                    if (doors[i].id == visual.door && near.Contains(visual.center)) leaf = i;
                }
                if (leaf < 0) continue;
            }
            var key = (visual.door, visual.state, visual.material, leaf);
            if (!groups.TryGetValue(key, out MeshBuilder builder)) groups[key] = builder = new MeshBuilder();
            Vector3 origin = leaf >= 0 ? doors[leaf].restPosition : Vector3.zero;
            AddBox(builder, visual.center - origin, visual.size, data.materials[visual.material].tile, true, true, visual.yaw);
        }
        foreach (var entry in groups)
        {
            var go = new GameObject($"Door {entry.Key.door} {entry.Key.state}") { layer = gameObject.layer };
            go.transform.SetParent(entry.Key.leaf >= 0 ? doors[entry.Key.leaf].body.transform : parent, false);
            var mesh = new Mesh { name = go.name };
            entry.Value.Fill(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = Get(entry.Key.material);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            if (entry.Key.state == "leaf") continue;
            bool whenOpen = entry.Key.state == "open";
            go.SetActive(!whenOpen);
            visuals.Add(new CoopMapDoorVisual { id = entry.Key.door, whenOpen = whenOpen, body = go });
        }

        var infected = new List<CoopMapSpawn>();
        for (int i = 0; i < data.infectedSpawns.Count; i++)
        {
            var go = new GameObject("Infected Spawn (" + i + ")");
            go.transform.SetParent(parent, false);
            go.transform.position = data.infectedSpawns[i].position;
            CoopMapSpawn entry = new CoopMapSpawn { point = go.transform, door = data.infectedSpawns[i].door };
            if (data.hasPowerConsole && i < CoopRules.MaxBreachEntrances)
            {
                // Low-profile entrance variants, authored by section. No new obstacle or collider.
                int metal = data.materials.FindIndex(m => m.name == "frame");
                int glow = data.materials.FindIndex(m => m.name == "glow_warm");
                Material frame = metal >= 0 ? Get(metal) : GunParts.MaterialOf(GunDesign.Finish.Graphite);
                Material light = glow >= 0 ? Get(glow) : DroneBody.GlowMaterial;
                Vector3 floor = go.transform.position - Vector3.up * 1.2f;
                GameObject HatchPart(string name, Vector3 offset, Vector3 scale, Material material)
                {
                    GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    part.name = name;
                    part.transform.SetParent(go.transform, false);
                    part.transform.position = floor + offset;
                    part.transform.localScale = scale;
                    part.GetComponent<Collider>().enabled = false;
                    var renderer = part.GetComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    return part;
                }
                entry.entrance = AtmosphereRules.Entrance(entry.door);
                entry.leafTravel = entry.entrance == FacilityEntrance.Pod ? Vector3.up * 0.55f : Vector3.right * 1.7f;
                HatchPart("Entrance frame", Vector3.up * 0.025f, new Vector3(2.1f, 0.05f, 2.1f), frame);
                entry.breachCore = HatchPart("Exposed breach core", Vector3.up * 0.065f, new Vector3(1.52f, 0.035f, 1.52f), light);
                entry.breachCore.SetActive(false);
                entry.leaf = HatchPart(entry.entrance.ToString() + " cover", Vector3.up * 0.12f, new Vector3(1.75f, 0.08f, 1.75f), frame).transform;
                void CoverDetail(string name, Vector3 offset, Vector3 scale, Material material)
                {
                    var detail = HatchPart(name, offset, scale, material);
                    detail.transform.SetParent(entry.leaf, true);
                }
                if (entry.entrance == FacilityEntrance.Vent)
                {
                    for (int slat = -2; slat <= 2; slat++)
                        CoverDetail("Vent slat", new Vector3(0f, 0.19f, slat * 0.29f), new Vector3(1.55f, 0.05f, 0.09f), light);
                }
                else if (entry.entrance == FacilityEntrance.Pod)
                {
                    CoverDetail("Pod window", Vector3.up * 0.19f, new Vector3(0.8f, 0.06f, 1.28f), light);
                    for (int side = -1; side <= 1; side += 2)
                        HatchPart("Pod rail", new Vector3(side * 0.97f, 0.16f, 0f), new Vector3(0.12f, 0.28f, 1.85f), frame);
                }
                else if (entry.entrance == FacilityEntrance.Fabricator)
                {
                    for (int side = -1; side <= 1; side += 2)
                        HatchPart("Fabricator actuator", new Vector3(side * 0.98f, 0.28f, 0f), new Vector3(0.13f, 0.55f, 1.75f), frame);
                    CoverDetail("Fabricator track", Vector3.up * 0.19f, new Vector3(1.4f, 0.06f, 0.18f), light);
                }
                else CoverDetail("Service hatch stripe", Vector3.up * 0.19f, new Vector3(1.5f, 0.05f, 0.12f), light);
                entry.leafRest = entry.leaf.localPosition;
                entry.warning = HatchPart("Breach warning", new Vector3(0f, 0.13f, 0.95f), new Vector3(1.5f, 0.06f, 0.12f), light);
                entry.warning.SetActive(false);
                entry.bars = new GameObject[CoopRules.BarricadeMaxIntegrity];
                for (int bar = 0; bar < entry.bars.Length; bar++)
                {
                    entry.bars[bar] = HatchPart("Reinforcement bar", new Vector3(0f, 0.19f, -0.58f + bar * 0.58f), new Vector3(1.95f, 0.12f, 0.16f), frame);
                    entry.bars[bar].SetActive(false);
                }
            }
            infected.Add(entry);
        }
        for (int i = 0; i < data.launchPads.Count; i++)
        {
            OfficeMapData.LaunchPad launchPad = data.launchPads[i];
            var go = new GameObject("Launch Pad (" + i + ")") { layer = gameObject.layer };
            go.transform.SetParent(parent, false);
            go.transform.position = launchPad.position;
            OutbreakLaunchPad pad = go.AddComponent<OutbreakLaunchPad>();
            pad.LaunchVelocity = launchPad.velocity;
            pad.Landing = launchPad.landing;
            // Bots plan through them; Reactor-powered ones only once the power is on (BotBrain.PlanPath)
            pad.BotLink = true;
        }
        var traps = new List<CoopMapTrap>();
        int warningMaterial = data.materials.FindIndex(m => m.name == "glow_warm");
        int activeMaterial = data.materials.FindIndex(m => m.name == "glow_red");
        if (data.traps.Count > 0 && (warningMaterial < 0 || activeMaterial < 0))
            throw new System.InvalidOperationException("Outbreak traps require glow_warm and glow_red materials.");
        for (int i = 0; i < data.traps.Count; i++)
        {
            OfficeMapData.Trap trap = data.traps[i];
            var root = new GameObject("Arc Trap (" + i + ")") { layer = gameObject.layer };
            root.transform.SetParent(parent, false);
            root.transform.position = trap.center;
            GameObject warning = CreateTrapVisual(root.transform, "Warning", Get(warningMaterial));
            GameObject active = CreateTrapVisual(root.transform, "Energized", Get(activeMaterial));
            warning.SetActive(false);
            active.SetActive(false);
            traps.Add(new CoopMapTrap
            {
                bounds = new Bounds(trap.center, trap.size),
                phaseOffsetTicks = trap.phaseOffsetTicks,
                paidOnly = trap.paidOnly,
                warningVisual = warning,
                activeVisual = active,
            });
        }
        // Each machine's emblem, lit in its own colour (the "station_<kind>" glow), which the Manager spins
        var stations = new List<CoopMapStation>();
        foreach (OfficeMapData.Station station in data.stations)
        {
            if (!StationRules.IsValid(station.kind)) continue;
            GameObject emblem = GameObject.CreatePrimitive(PrimitiveType.Cube);
            emblem.name = "Station Emblem " + (CoopMod)station.kind;
            emblem.layer = gameObject.layer;
            emblem.transform.SetParent(parent, false);
            emblem.transform.SetPositionAndRotation(station.emblem, Quaternion.Euler(45f, 0f, 45f));
            emblem.transform.localScale = Vector3.one * 0.32f;
            emblem.GetComponent<Collider>().enabled = false;
            MeshRenderer emblemRenderer = emblem.GetComponent<MeshRenderer>();
            emblemRenderer.shadowCastingMode = ShadowCastingMode.Off;
            int glow = data.materials.FindIndex(m => m.name == "station_" + station.kind);
            if (glow >= 0) emblemRenderer.sharedMaterial = Get(glow);
            // Use the same equipment silhouette as the purchase cards and personal ledger.
            // Two opposed sprites remain readable from either side; the old collider is disabled.
            emblemRenderer.enabled = false;
            for (int face = 0; face < 2; face++)
            {
                GameObject sign = new GameObject("Equipment icon");
                sign.layer = gameObject.layer;
                sign.transform.SetParent(emblem.transform, false);
                sign.transform.localRotation = Quaternion.Euler(-45f, face * 180f, -45f);
                SpriteRenderer sprite = sign.AddComponent<SpriteRenderer>();
                sprite.sprite = UITheme.EquipmentIcon(station.kind, true);
                sprite.color = Manager.StationColor((CoopMod)station.kind);
                sprite.shadowCastingMode = ShadowCastingMode.Off;
                // Sized by the sprite's bounds: the capshot star's texture is far larger than the others
                StationMachine.FitSprite(sprite, 1.8f);
            }
            // A holographic outline identifies the equipment class even when its sprite is small.
            // It follows the existing powered visibility, rotation and upgrade-tier scale.
            AddStationFrame(emblem.transform, (CoopMod)station.kind, glow >= 0 ? Get(glow) : DroneBody.GlowMaterial);
            StationMachine machine = StationMachine.BuildStation(parent, station);
            if (machine != null)
            {
                Transform meshRoot = (baked != null ? baked.transform : transform).Find("Meshes");
                machine.BindLegacyLights(meshRoot, (CoopMod)station.kind);
            }
            stations.Add(new CoopMapStation { kind = (CoopMod)station.kind, position = station.position, emblem = emblem.transform, machine = machine });
        }
        // The gantry carries its own emblem. Only unrecognized consoles need a fallback beacon.
        var workshopMachines = new List<StationMachine>();
        foreach (Vector3 workshop in data.workshops)
        {
            StationMachine machine = StationMachine.BuildWorkshop(parent, workshop, data);
            if (machine != null)
            {
                workshopMachines.Add(machine);
                continue;
            }
            GameObject beacon = new GameObject("Workshop Beacon");
            beacon.layer = gameObject.layer;
            beacon.transform.SetParent(parent, false);
            beacon.transform.position = workshop + Vector3.up * 3.1f;
            // Four faces so it reads from any side
            for (int face = 0; face < 4; face++)
            {
                GameObject sign = new GameObject("Upgrade icon");
                sign.layer = gameObject.layer;
                sign.transform.SetParent(beacon.transform, false);
                sign.transform.localRotation = Quaternion.Euler(0f, face * 90f, 0f);
                SpriteRenderer sprite = sign.AddComponent<SpriteRenderer>();
                sprite.sprite = UITheme.UpgradeIcon;
                sprite.color = Manager.UpgradeColor;
                sprite.shadowCastingMode = ShadowCastingMode.Off;
                StationMachine.FitSprite(sprite, 0.55f);
            }
        }
        // The main quest's locations: a floating holographic marker each (no collider), which the
        // Manager tints and hides by quest state
        var quest = new List<CoopQuestPoint>();
        int questGlow = data.materials.FindIndex(m => m.name == "glow_white");
        foreach (OfficeMapData.QuestPoint point in data.questPoints)
        {
            PrimitiveType shape = point.kind == QuestPointKind.Extraction ? PrimitiveType.Cylinder :
                point.kind == QuestPointKind.Device || point.kind == QuestPointKind.Decoder ? PrimitiveType.Sphere : PrimitiveType.Cube;
            GameObject marker = GameObject.CreatePrimitive(shape);
            marker.name = "Quest " + point.kind;
            marker.layer = gameObject.layer;
            marker.transform.SetParent(parent, false);
            Collider markerCollider = marker.GetComponent<Collider>();
            markerCollider.enabled = false;
            float height, size;
            switch (point.kind)
            {
                case QuestPointKind.Log: height = 1.0f; size = 0.22f; break;
                case QuestPointKind.Device: height = 1.6f; size = 0.7f; break;
                case QuestPointKind.Extraction: height = 1.35f; size = 0.18f; break;
                case QuestPointKind.Conduit: height = 1.5f; size = 0.3f; break;
                default: height = 2.1f; size = 0.38f; break;
            }
            marker.transform.SetPositionAndRotation(point.position + Vector3.up * height, Quaternion.Euler(45f, 0f, 45f));
            marker.transform.localScale = point.kind == QuestPointKind.Extraction ? new Vector3(size, 1.25f, size) : Vector3.one * size;
            MeshRenderer markerRenderer = marker.GetComponent<MeshRenderer>();
            markerRenderer.shadowCastingMode = ShadowCastingMode.Off;
            markerRenderer.sharedMaterial = questGlow >= 0 ? Get(questGlow) : DroneBody.GlowMaterial;
            if (point.kind == QuestPointKind.Extraction) marker.transform.rotation = Quaternion.identity;
            quest.Add(new CoopQuestPoint { kind = point.kind, position = point.position, marker = marker.transform, glow = markerRenderer });
        }
        if (manager != null)
        {
            manager.SetCoopMap(doors, visuals, infected, traps, stations, data.workshops, data.coolingTerminals,
                data.hasPowerConsole ? data.powerConsole : (Vector3?)null,
                data.hasAmmoStation ? data.ammoStation : (Vector3?)null, data.hasArena ? data.arena : (Vector3?)null);
            manager.SetWorkshopMachines(workshopMachines);
            manager.SetCoopQuest(quest);
            manager.SetFacilityZones(data.zones);
            if (data.hasPowerConsole && data.questPoints.Count > 0)
            {
                manager.BuildFacilitySystems(parent, data.facilityAnchors);
                manager.BuildContainmentSecrets(parent, data.facilityAnchors);
            }
        }
    }

    // Containment 09's visual identity: the kinetic groups (merged per material under a pivot each, no
    // colliders or shadows) and the ContainmentAtmosphere that moves them and sets each area's light,
    // fog and ambience
    private void BuildAtmosphere(OfficeMapData data, Material[] materials, List<(MeshRenderer light, string area)> lampLight)
    {
        if (data.zones.Count == 0 && data.kinetics.Count == 0) return;
        var root = new GameObject("Atmosphere") { layer = gameObject.layer };
        root.transform.SetParent(transform, false);
        Material Get(int index) => materials[index] != null ? materials[index] : materials[index] = CreateMaterial(data.materials[index], false, data);

        var groups = new List<ContainmentAtmosphere.KineticGroup>();
        var pivots = new Dictionary<int, Transform>();
        foreach (OfficeMapData.Kinetic kinetic in data.kinetics)
        {
            if (pivots.ContainsKey(kinetic.id)) continue;
            var pivot = new GameObject("Kinetic " + kinetic.id) { layer = gameObject.layer };
            pivot.transform.SetParent(root.transform, false);
            pivot.transform.localPosition = kinetic.pivot;
            pivots[kinetic.id] = pivot.transform;
            OfficeMapData.Kinetic motion = kinetic;
            motion.axis = kinetic.axis.sqrMagnitude > 0f ? kinetic.axis.normalized : Vector3.up;
            groups.Add(new ContainmentAtmosphere.KineticGroup { pivot = pivot.transform, restPosition = kinetic.pivot, data = motion });
        }
        var parts = new Dictionary<(int group, int material), MeshBuilder>();
        foreach (OfficeMapData.KineticPart part in data.kineticParts)
        {
            if (!pivots.TryGetValue(part.group, out Transform pivot)) continue;
            var key = (part.group, part.material);
            if (!parts.TryGetValue(key, out MeshBuilder builder)) parts[key] = builder = new MeshBuilder();
            AddBox(builder, part.center - pivot.localPosition, part.size, data.materials[part.material].tile, true, true, part.yaw);
        }
        foreach (var entry in parts)
        {
            var go = new GameObject($"Kinetic {entry.Key.group} {data.materials[entry.Key.material].name}") { layer = gameObject.layer };
            go.transform.SetParent(pivots[entry.Key.group], false);
            var mesh = new Mesh { name = go.name };
            entry.Value.Fill(mesh);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = Get(entry.Key.material);
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }
        // The main lamps go dim on emergency power: each area's own lamp ("{zone}_glow") and the generic
        // white and warm ones, and the reactor's core (status lights, signals, stations and equipment glows stay lit)
        var lamps = new List<(Material material, string area)>();
        for (int i = 0; i < data.materials.Count; i++)
        {
            OfficeMapData.MaterialDef def = data.materials[i];
            if (def.kind != OfficeMapData.MaterialKind.Glow || def.pulse || materials[i] == null) continue;
            if (def.name == "glow_white" || def.name == "glow_warm") lamps.Add((materials[i], ""));
            else if (def.name == ReactorCoreName) lamps.Add((materials[i], "reactor"));
            else if (def.name.EndsWith("_glow"))
            {
                string area = def.name.Substring(0, def.name.Length - "_glow".Length);
                if (data.zones.Exists(z => z.name == area)) lamps.Add((materials[i], area));
            }
        }
        root.AddComponent<ContainmentAtmosphere>().Init(manager, data.zones, groups, lamps, lampLight);
    }

    private GameObject CreateTrapVisual(Transform parent, string name, Material material)
    {
        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
        visual.name = name;
        visual.layer = gameObject.layer;
        visual.transform.SetParent(parent, false);
        visual.transform.localPosition = Vector3.down * 0.85f;
        visual.transform.localScale = new Vector3(3.6f, 0.06f, 3.6f);
        visual.GetComponent<Collider>().enabled = false;
        visual.GetComponent<MeshRenderer>().sharedMaterial = material;
        return visual;
    }

    #endregion
}
