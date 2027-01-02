using UnityEngine;

// The hat every player wears (see Hats for the list): the baseball cap to start with, and more as
// they level up. Built from primitives and a few generated meshes. Each part is made of a surface
// (Surface): cotton twill, knit, felt, satin, glossy plastic, metal or hammered metal, each a
// material in Resources/Hats with its own shine and a tiling normal map (Tools/SurfaceTextures),
// clear glass for the fishbowl, or a glow for the halo and other glowing bits. It sits on the
// head, so on a dead player's ragdoll it flies off together with the head (or on its own, on a
// headshot). Hats are mostly the team colour in team modes,
// otherwise a colour picked from the player's actor number, so every client shows the same colour
// for the same player without sending anything. Only small details (visors, flames, bells, the golden cap) keep fixed colours.
public partial class PlayerCap : MonoBehaviour
{
    // Main, Dark and Light follow the player colour. The remaining swatches describe the material.
    private enum Shade { Main, Dark, Light, Gold, White, Steel, Chestnut, Cream, Ember, Charcoal, Ochre, Bronze }
    private static readonly Color Steel = new Color(0.48f, 0.51f, 0.55f);
    private static readonly Color Chestnut = new Color(0.52f, 0.31f, 0.18f);
    private static readonly Color Cream = new Color(0.98f, 0.86f, 0.64f);
    private static readonly Color Ember = new Color(0.78f, 0.19f, 0.12f);
    private static readonly Color Charcoal = new Color(0.22f, 0.20f, 0.23f);
    private static readonly Color Ochre = new Color(0.95f, 0.61f, 0.15f);
    private static readonly Color Gold = new Color(1f, 0.76f, 0.24f);
    private static readonly Color Bronze = new Color(0.62f, 0.38f, 0.12f);
    private static readonly Color White = new Color(0.93f, 0.94f, 0.96f);

    // What a part is made of: a material in Resources/Hats ("Hat" + the name), or the glow
    private enum Surface { Twill, Knit, Felt, Satin, Plastic, Metal, Hammered, Glass, Glow }
    private static readonly System.Collections.Generic.Dictionary<Surface, Material> surfaceMaterials = new System.Collections.Generic.Dictionary<Surface, Material>();
    // How brightly a glowing part (the halo) glows, in its light shade (HatMotion pulses it from this)
    internal const float GlowStrength = 1.8f;
    // How see-through glass is: its colour's alpha
    private const float GlassAlpha = 0.2f;
    // A locked hat's preview (ShowLocked): see-through grey
    private static readonly Color LockedGrey = new Color(0.62f, 0.62f, 0.64f);
    private const float LockedAlpha = 0.35f;
    private bool locked;
    public bool IsLocked => locked;

    private Renderer[] renderers;
    private Shade[] shades;
    private Surface[] surfaces;
    private float[] glows;
    private static Material capMaterial;
    private static Material previewMaterial;

    // The hat this is (see Hats)
    public int Hat { get; private set; }

    // While building: the parts so far, and whether they get colliders (a ragdoll's hat)
    private readonly System.Collections.Generic.List<Renderer> parts = new System.Collections.Generic.List<Renderer>();
    private readonly System.Collections.Generic.List<Shade> partShades = new System.Collections.Generic.List<Shade>();
    private readonly System.Collections.Generic.List<Surface> partSurfaces = new System.Collections.Generic.List<Surface>();
    private readonly System.Collections.Generic.List<float> partGlows = new System.Collections.Generic.List<float>();
    // What the parts being built are made of (set by each hat as it builds)
    private Surface surface = Surface.Twill;
    // How much brighter than usual glowing parts being built glow (the halo glows the most)
    private float glowBoost = 1f;
    private bool solid;
    // The head's radius (metres), while building
    private float headRadius;
    private SpriteRenderer[] goldenSparkles;
    private float goldenSparkleScale;
    // How many prints this hat has made so far, while building (see Print)
    private int printCount;

    // Puts a hat on a head made from Unity's sphere mesh, sized to it and drawn on the head's layer.
    // solid gives the hat colliders, for a ragdoll: on the head it tips over onto its brim instead of
    // sinking into the floor, and knocked off it lands on its own. A living player's hat has no
    // colliders, so it never changes what a shot hits: only the head itself counts.
    public static PlayerCap Attach(Transform head, Color color, bool solid = false, int hat = Hats.Cap) =>
        AttachCore(head, color, solid, hat, true);

    // Pickups have their own orbit, so never add a second set to the hat mesh.
    internal static PlayerCap AttachPickup(Transform head, Color color, int hat) =>
        AttachCore(head, color, false, hat, false);

    private static PlayerCap AttachCore(Transform head, Color color, bool solid, int hat, bool wearableSparkles)
    {
        if (head == null) return null;
        if (!Hats.IsValid(hat)) hat = Hats.Cap;

        GameObject root = new GameObject("Cap");
        root.layer = head.gameObject.layer;
        root.transform.SetParent(head, false);
        // Cancel the head's (and its parents') scale, so the hat's parts can be sized in metres
        Vector3 lossy = head.lossyScale;
        root.transform.localScale = new Vector3(1f / lossy.x, 1f / lossy.y, 1f / lossy.z);

        // Head radius in metres: the sphere mesh has a radius of 0.5
        float r = 0.5f * Mathf.Max(lossy.x, lossy.z);

        PlayerCap cap = root.AddComponent<PlayerCap>();
        cap.Hat = hat;
        cap.solid = solid;
        cap.Build(hat, r);
        root.transform.localPosition = Vector3.up * (Lift(hat) * r / lossy.y);
        cap.renderers = cap.parts.ToArray();
        cap.shades = cap.partShades.ToArray();
        cap.surfaces = cap.partSurfaces.ToArray();
        cap.glows = cap.partGlows.ToArray();
        cap.parts.Clear();
        cap.partShades.Clear();
        cap.partSurfaces.Clear();
        cap.partGlows.Clear();
        cap.SetColor(color);
        if (wearableSparkles && !solid && hat == Hats.GoldenCap)
        {
            // Stay outside the crown, above the face and within the hat silhouette's scale.
            float sparkleDiameter = Mathf.Clamp(0.48f * r, 0.12f, 0.24f) * CapPickup.ObjectiveCapSparkleSizeFactor;
            cap.goldenSparkles = CapPickup.CreateSparkles(root.transform, sparkleDiameter, 1.55f * r, 1.2f * r, out cap.goldenSparkleScale);
            cap.UpdateGoldenSparkles();
        }
        return cap;
    }

    private bool replaySparkles;
    private void LateUpdate()
    {
        if (!replaySparkles) UpdateGoldenSparkles();
    }

    private void UpdateGoldenSparkles() => SampleGoldenSparkles(Time.time);

    internal void SampleReplaySparkles(float time)
    {
        replaySparkles = true;
        SampleGoldenSparkles(time);
    }

    private void SampleGoldenSparkles(float time)
    {
        if (goldenSparkles == null || locked) return;
        CapPickup.TwinkleSparkles(goldenSparkles, goldenSparkleScale, time);
    }

    public void SetColor(Color color)
    {
        if (renderers == null) return;
        if (locked) color = LockedGrey;
        Color dark = Color.Lerp(color, Color.black, 0.35f);
        Color light = Color.Lerp(color, Color.white, 0.45f);
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == null) continue;
            Color c = shades[i] switch
            {
                Shade.Dark => dark,
                Shade.Light => light,
                Shade.White => White,
                Shade.Gold => Gold,
                Shade.Steel => Steel,
                Shade.Chestnut => Chestnut,
                Shade.Cream => Cream,
                Shade.Ember => Ember,
                Shade.Charcoal => Charcoal,
                Shade.Ochre => Ochre,
                Shade.Bronze => Bronze,
                _ => color
            };
            if (locked && shades[i] != Shade.Dark && shades[i] != Shade.Light) c = LockedGrey;
            Surface kind = surfaces != null ? surfaces[i] : Surface.Twill;
            if (locked) c.a = LockedAlpha;
            else if (kind == Surface.Glass) c.a = GlassAlpha;
            renderers[i].GetPropertyBlock(block);
            if (!locked && Hat == Hats.VikingHelmet && kind == Surface.Hammered)
            {
                block.SetFloat("_Smoothness", 0.38f);
            }
            if (!locked && PolishedGold && shades[i] == Shade.Gold && kind == Surface.Metal)
            {
                c = new Color(0.98f, 0.63f, 0.17f);
                block.SetFloat("_Metallic", 0.78f);
                block.SetFloat("_Smoothness", 0.61f);
            }
            block.SetColor("_BaseColor", c); // URP
            block.SetColor("_Color", c);     // built-in shaders
            block.SetColor("_EmissionColor", kind == Surface.Glow && !locked ? c * (GlowStrength * GlowOf(i)) : Color.black);
            renderers[i].SetPropertyBlock(block);
        }
    }

    // Hats whose gold parts get the Golden Cap's polished finish
    private bool PolishedGold => Hat == Hats.GoldenCap || Hat == Hats.VikingStriker;

    private float GlowOf(int part) => glows != null && part < glows.Length ? glows[part] : 1f;

    // How much brighter than usual this part glows (1 for most; HatMotion's pulses start from it)
    internal float GlowOf(Renderer part)
    {
        if (renderers == null) return 1f;
        for (int i = 0; i < renderers.Length; i++)
        {
            if (renderers[i] == part) return GlowOf(i);
        }
        return 1f;
    }

    // Shows the hat as a see-through grey ghost of itself, without its glow: the Customize menu's
    // preview of a hat that isn't unlocked yet. Its moving parts still move.
    public void ShowLocked()
    {
        if (locked || renderers == null || renderers.Length == 0) return;
        locked = true;
        if (goldenSparkles != null)
            foreach (SpriteRenderer star in goldenSparkles) star.gameObject.SetActive(false);
        if (previewMaterial == null) previewMaterial = Resources.Load<Material>("Hats/HatPreview");
        foreach (Renderer r in renderers)
        {
            if (r == null) continue;
            r.SetPropertyBlock(null);
            r.sharedMaterial = previewMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        SetColor(LockedGrey);
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer part in renderers) bounds.Encapsulate(part.bounds);
    }

    #region Parts

    // The dome most hats are built on, hugging the top of the head. On a ragdoll its collider is a
    // coarser convex copy: a convex collider's hull must stay small, and nobody sees it.
    // panels: made of that many wedges taking turns in shade and alternate, the first turned yaw
    // degrees, side by side in one surface (not laid over a whole dome, where they'd flicker).
    private void Crown(Vector3 scale, Shade shade = Shade.Main, int panels = 0, Shade alternate = Shade.Light, float yaw = 0f)
    {
        Renderer crown = null;
        if (panels > 0)
        {
            for (int i = 0; i < panels; i++)
            {
                Renderer panel = Generated(i == 0 ? "Crown" : "Crown Panel", DomeSlice(360f / panels), i % 2 == 0 ? shade : alternate, Vector3.zero, scale, new Vector3(0f, yaw + 360f * i / panels, 0f), false);
                if (crown == null) crown = panel;
            }
        }
        else crown = Generated("Crown", Dome(), shade, Vector3.zero, scale, Vector3.zero, false);
        Line(crown, LiningDome());
        if (solid)
        {
            MeshCollider collider = crown.gameObject.AddComponent<MeshCollider>();
            if (colliderDome == null) colliderDome = ProceduralAssets.Mesh("HatColliderDome");
            if (colliderDome == null) colliderDome = BuildDome(4, 12, "Cap Crown Collider", false);
            collider.sharedMesh = colliderDome;
            collider.convex = true; // needed on a moving Rigidbody
        }
    }

    private static float Sum(float[] values)
    {
        float total = 0f;
        foreach (float v in values) total += v;
        return total;
    }

    // Inset the inward-facing mesh so it shows when the cap tumbles or lands upside down.
    private void Line(Renderer outer, Mesh inside)
    {
        Surface was = surface;
        bool golden = Hat == Hats.GoldenCap;
        surface = golden ? Surface.Metal : Surface.Satin;
        Transform t = outer.transform;
        Vector3 s = t.localScale;
        Generated(outer.name + " Lining", inside, golden ? Shade.Gold : Shade.Dark, t.localPosition, new Vector3(s.x * 0.985f, s.y * 0.99f, s.z * 0.985f), t.localEulerAngles, false, t.parent);
        surface = was;
    }

    // Seams over the top of a dome of radius radius (of the head's), count of them crossing at the top
    // so they split it into twice as many panels. stretch: how much taller than wide the dome is.
    // Each is raised piping: a thin tube (thickness across, in the dome's radii) from the dome's edge
    // over the top to the far edge, half sunk into it, so it crosses the surface instead of lying a
    // hair above it and flickering. yaw turns the first one (0: side to side).
    private void Seams(float r, float radius, int count, Shade shade, float stretch = 1f, float thickness = 0.024f, float yaw = 0f)
    {
        Transform frame = Pivot("Seams", Vector3.zero);
        frame.localScale = new Vector3(radius * r, radius * stretch * r, radius * r);
        // A ring arc from 12 degrees above +x over the top to 12 degrees above -x: the dome's edge
        Quaternion stand = Quaternion.Euler(-90f, 0f, 0f) * Quaternion.Euler(0f, -12f, 0f);
        for (int i = 0; i < count; i++)
        {
            Generated("Seam", Torus(thickness, 156f), shade, Vector3.zero, Vector3.one, (Quaternion.Euler(0f, yaw + 180f * i / count, 0f) * stand).eulerAngles, false, frame);
        }
    }

    // Upright ribs round a frustum part (bottom at y, bottom radius radius, top radius taper of that,
    // height height): count thin bars of width width standing on its side
    // rounded: soft round folds (cylinders) instead of square-edged bars
    private void Ribs(string name, Shade shade, float y, float radius, float taper, float height, int count, float width, Transform parent = null, bool rounded = false)
    {
        float middle = radius * (1f + taper) * 0.5f;
        float lean = Mathf.Atan2(radius * (1f - taper), height) * Mathf.Rad2Deg;
        for (int i = 0; i < count; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 360f * i / count, 0f);
            Primitive(name, rounded ? PrimitiveType.Cylinder : PrimitiveType.Cube, shade, around * Vector3.forward * middle + Vector3.up * (y + height * 0.5f), new Vector3(width, height * (rounded ? 0.51f : 1.02f), width * 0.8f), (around * Quaternion.Euler(-lean, 0f, 0f)).eulerAngles, false, parent);
        }
    }

    // A horn (or anything like one) of joined tapering pieces: from root, each piece going the next
    // way for its length, from radius at the root down to a point at the tip. collide: the first
    // piece gets a collider on a ragdoll's hat.
    private void Horn(string name, Vector3 root, Vector3[] ways, float[] lengths, float radius, Shade shade, bool collide, Transform parent = null)
    {
        float total = 0f;
        foreach (float l in lengths) total += l;
        Vector3 at = root;
        float done = 0f;
        for (int i = 0; i < ways.Length; i++)
        {
            float from = radius * (1f - done / total);
            done += lengths[i];
            float to = radius * (1f - done / total);
            Vector3 way = ways[i].normalized;
            Generated(name, Frustum(from > 0f ? Mathf.Round(to / from * 50f) / 50f : 0f, false), shade, at, new Vector3(from, lengths[i], from), Quaternion.FromToRotation(Vector3.up, way).eulerAngles, collide && i == 0, parent);
            // A ball in each bend, so the pieces join smoothly
            // A ball in each bend, so the pieces join smoothly, and one closing the root
            Primitive(name + (i > 0 ? " Joint" : " Root"), PrimitiveType.Sphere, shade, at, Vector3.one * (2f * from), Vector3.zero, false, parent);
            at += way * lengths[i];
        }
    }

    // The i-th of n directions spread evenly over a sphere
    private static Vector3 Fibonacci(int i, int n)
    {
        float y = 1f - 2f * (i + 0.5f) / n;
        float ring = Mathf.Sqrt(1f - y * y);
        float a = i * Mathf.PI * (3f - Mathf.Sqrt(5f));
        return new Vector3(Mathf.Cos(a) * ring, y, Mathf.Sin(a) * ring);
    }

    // A band round a frustum part (bottom at y, bottom radius radius, top radius taper of that, height
    // height), from from to to above its bottom, a hair outside it. depth stretches it front to back,
    // for a part stretched the same way.
    private void Stripe(string name, Shade shade, float y, float radius, float taper, float height, float from, float to, float depth = 1f, Transform parent = null)
    {
        float r0 = radius * (1f - (1f - taper) * from / height) * 1.02f;
        float r1 = radius * (1f - (1f - taper) * to / height) * 1.02f;
        Generated(name, Frustum(r1 / r0, false), shade, new Vector3(0f, y + from, 0f), new Vector3(r0, to - from, r0 * depth), Vector3.zero, false, parent);
    }

    // Prints: flat shapes on a hat's surface, like paint, print or embroidery (see SurfacePrint),
    // following its curve a hair out from it instead of standing off it. A shape printed over another
    // goes a layer further out. In head radii: the first layer's lift, each next one's, and the
    // longest edge in a print's mesh.
    private const float PrintLift = 0.009f, PrintLayerStep = 0.006f, PrintStep = 0.03f;

    // Prints an outline (head radii across the surface, see SurfacePrint) where map puts it. The part
    // sits at the print's middle, so it scales round it (a twinkling star).
    // A hat is built the same way every time, so its n-th print on a head this size (and whether
    // it's a ragdoll's, whose parts sit differently) is always the same: made once, then shared by
    // every hat like it.
    private Renderer Print(string name, Shade shade, SurfacePrint.Map map, System.Collections.Generic.List<Vector2> outline, int layer = 0, Transform parent = null)
    {
        float r = headRadius;
        string key = Hat + (solid ? " solid " : " ") + Mathf.RoundToInt(r * 1000f) + " " + printCount++;
        if (!prints.TryGetValue(key, out SharedPrint print) || print.mesh == null)
        {
            string assetKey = PrintKey(key);
            Mesh baked = ProceduralAssets.Mesh(assetKey);
            if (baked != null && ProceduralAssets.TryPrintOffset(assetKey, out Vector3 offset))
            {
                print = new SharedPrint { mesh = baked, at = offset };
                prints[key] = print;
                return Generated(name, print.mesh, shade, print.at, Vector3.one, Vector3.zero, false, parent);
            }
            for (int k = 0; k < outline.Count; k++) outline[k] *= r;
            Mesh mesh = SurfacePrint.Build("Hat " + name, outline, map, (PrintLift + layer * PrintLayerStep) * r, PrintStep * r, 0.3f / r, out Vector3 at);
            // Kept between scenes: it's shared, and made again only if it's gone
            mesh.hideFlags = HideFlags.DontUnloadUnusedAsset;
            print = new SharedPrint { mesh = mesh, at = at };
            prints[key] = print;
        }
        return Generated(name, print.mesh, shade, print.at, Vector3.one, Vector3.zero, false, parent);
    }

    private struct SharedPrint
    {
        public Mesh mesh;
        public Vector3 at;
    }
    private static readonly System.Collections.Generic.Dictionary<string, SharedPrint> prints = new System.Collections.Generic.Dictionary<string, SharedPrint>();

    // A shape for Print: an outline (head radii) moved to x, y across the surface and turned by roll
    private static System.Collections.Generic.List<Vector2> At(System.Collections.Generic.List<Vector2> outline, float x, float y, float roll = 0f) => SurfacePrint.Turned(outline, x, y, roll);

    // The surface of a dome (an ellipsoid round centre with these radii, metres) for Print, with the
    // print's middle where the way out from the centre is way. across and up: which ways the print's
    // x and y go there (along the surface, as near as they can), or by default up as near world up
    // as it can be.
    private static SurfacePrint.Map OnEllipsoid(Vector3 centre, Vector3 radii, Vector3 way, Vector3 across = default, Vector3 up = default)
    {
        Vector3 dir = way.normalized;
        Vector3 local = dir / new Vector3(dir.x / radii.x, dir.y / radii.y, dir.z / radii.z).magnitude;
        Vector3 normal = new Vector3(local.x / (radii.x * radii.x), local.y / (radii.y * radii.y), local.z / (radii.z * radii.z)).normalized;
        if (across == Vector3.zero) SurfacePrint.Frame(normal, out across, out up);
        else
        {
            Vector3 wanted = up;
            across = Vector3.ProjectOnPlane(across, normal).normalized;
            up = Vector3.Cross(normal, across).normalized;
            // Keep up the way it was asked for (the cross could point it the other way)
            if (Vector3.Dot(up, wanted) < 0f) up = -up;
        }
        return SurfacePrint.Ellipsoid(centre, radii, centre + local, across, up);
    }

    // A part made from one of Unity's primitives. collide: gets a box collider on a ragdoll's hat.
    private Renderer Primitive(string name, PrimitiveType type, Shade shade, Vector3 position, Vector3 scale, Vector3 euler, bool collide, Transform parent = null)
    {
        // No collider: the hat must never block bullets, movement or the ragdoll
        GameObject part = SetDressing.Primitive(name, type);
        return AddPart(part, name, shade, position, scale, euler, collide, parent);
    }

    // A part with a generated mesh
    private Renderer Generated(string name, Mesh mesh, Shade shade, Vector3 position, Vector3 scale, Vector3 euler, bool collide, Transform parent = null)
    {
        GameObject part = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        part.GetComponent<MeshFilter>().sharedMesh = mesh;
        return AddPart(part, name, shade, position, scale, euler, collide, parent);
    }

    // An empty object for moving parts to go under (spinning, swinging or bobbing): parts placed under
    // it are placed from it, and move with it. Moving parts never get colliders (see StillBox).
    private Transform Pivot(string name, Vector3 position, Vector3 euler = default, Transform parent = null)
    {
        GameObject pivot = new GameObject(name);
        pivot.layer = gameObject.layer;
        pivot.transform.SetParent(parent != null ? parent : transform, false);
        pivot.transform.localPosition = position;
        pivot.transform.localRotation = Quaternion.Euler(euler);
        return pivot.transform;
    }

    // On a ragdoll's hat: a still box collider round moving parts, so the hat lands on them instead of
    // sinking them into the floor. (A collider moving inside a rigidbody every frame makes it jitter.)
    private void StillBox(Vector3 centre, Vector3 size)
    {
        if (!solid) return;
        BoxCollider box = gameObject.AddComponent<BoxCollider>();
        box.center = centre;
        box.size = size;
    }

    private Renderer AddPart(GameObject part, string name, Shade shade, Vector3 position, Vector3 scale, Vector3 euler, bool collide, Transform parent)
    {
        part.name = name;
        part.layer = gameObject.layer;
        part.transform.SetParent(parent != null ? parent : transform, false);
        part.transform.localPosition = position;
        part.transform.localRotation = Quaternion.Euler(euler);
        part.transform.localScale = scale;
        // A box fitted round the part's mesh: enough for a hat tumbling on the floor
        if (solid && collide) part.AddComponent<BoxCollider>();

        Renderer renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = SurfaceMaterial(surface, renderer.sharedMaterial);
        parts.Add(renderer);
        partShades.Add(shade);
        partSurfaces.Add(surface);
        partGlows.Add(glowBoost);
        return renderer;
    }

    #endregion

    // The colour of the cap in the logo, used on the main menu's player model
    public static readonly Color LogoColor = new Color(0.01f, 0.42f, 0.68f);

    // Puts a hat on every player head in the scene, e.g. the main menu's player model, which is a copy
    // of the player without the Player script. Run again, it swaps the hat they wear for this one.
    // locked: as the grey preview of a hat not unlocked yet (see ShowLocked).
    public static void AttachToSceneHeads(Color color, int hat = Hats.Cap, bool locked = false)
    {
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!t.CompareTag("Head")) continue;
            if (t.GetComponent<MeshFilter>() == null) continue; // only visible sphere heads
            foreach (PlayerCap old in t.GetComponentsInChildren<PlayerCap>(true)) Destroy(old.gameObject);
            PlayerCap cap = Attach(t, color, false, hat);
            if (locked && cap != null) cap.ShowLocked();
        }
    }

    private static readonly Color[] SafeColors =
    {
        new Color(0.90f, 0.62f, 0f),    // orange
        new Color(0.34f, 0.71f, 0.91f), // sky blue
        new Color(0f, 0.62f, 0.45f),    // bluish green
        new Color(0.94f, 0.89f, 0.26f), // yellow
        new Color(0f, 0.45f, 0.70f),    // blue
        new Color(0.84f, 0.37f, 0f),    // vermillion
        new Color(0.80f, 0.47f, 0.65f), // reddish purple
        new Color(0.92f, 0.92f, 0.92f), // white
    };

    // The cap colour for a player, the same on every client
    public static Color ColorFor(int actor)
    {
        Manager m = Manager.Instance;
        if (m != null && m.IsRangeTarget(actor)) return LogoColor;
        if (m != null && m.IsTeamMode)
        {
            int team = m.GetTeam(actor);
            if (team >= 0) return Manager.TeamColors[team % 2];
        }
        // With the colour blind setting: the Okabe-Ito colours, which stay apart with any colour vision
        if (GameSettings.Colourblind) return SafeColors[((actor % SafeColors.Length) + SafeColors.Length) % SafeColors.Length];
        // Golden-ratio steps round the colour wheel keep neighbouring actor numbers far apart in colour
        float hue = Mathf.Repeat(actor * 0.618034f, 1f);
        return Color.HSVToRGB(hue, 0.7f, 0.9f);
    }

    // The material for a surface, white: each hat's colour comes from a property block. Falls back
    // to the plain shared material if its asset is missing.
    private static Material SurfaceMaterial(Surface kind, Material fallback)
    {
        Material material;
        if (surfaceMaterials.TryGetValue(kind, out material) && material != null) return material;
        material = kind == Surface.Glow ? DroneBody.GlowMaterial : Resources.Load<Material>("Hats/Hat" + kind);
        if (material == null) material = SharedMaterial(fallback);
        // A copy, as the cel shading changes its shader and an asset would keep that in the editor
        else if (kind != Surface.Glow && kind != Surface.Glass) material = ToonLook.Follow(new Material(material) { name = material.name }, true);
        surfaceMaterials[kind] = material;
        return material;
    }

    // One shared white URP material; each cap's colour comes from a property block
    internal static Material SharedMaterial(Material fallback)
    {
        if (capMaterial != null) return capMaterial;

        Shader lit = Shader.Find("Universal Render Pipeline/Lit");
        capMaterial = lit != null ? new Material(lit) : new Material(fallback);
        capMaterial.name = "Cap";
        if (capMaterial.HasProperty("_BaseMap")) capMaterial.SetTexture("_BaseMap", null);
        if (capMaterial.HasProperty("_Smoothness")) capMaterial.SetFloat("_Smoothness", 0.15f);
        // No ink: scenery, flat decals and sparks share it
        ToonLook.Follow(capMaterial, false);
        return capMaterial;
    }
}
