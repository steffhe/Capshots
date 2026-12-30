using System.Collections.Generic;
using UnityEngine;

// Reuses scorch marks, laser beams and impact sparks instead of making and destroying them for every shot. A
// shotgun blast is 8 of each and the machine gun fires over 13 times a second, so in a full room that
// churn of objects (and the garbage it leaves) cost frames, most of all in the browser.
// Each impact also lights the surface round it for a moment and lifts a little dust, and a plasma grenade
// leaves light, low smoke and a fading scorch on the floor (SoftSprites).
// It's made on the first shot and belongs to the map's scene, so it goes with the map and the next
// map starts with a fresh one.
public class ShotEffects : MonoBehaviour
{
    private void Awake() => ReplayEffectRegistry.Register(this);
    // Enough for a long firefight; past this, the oldest mark is moved to the newest spot
    private const int MaxMarks = 96;
    private const float MarkLife = 5f;

    private static ShotEffects instance;

    private readonly GameObject[] marks = new GameObject[MaxMarks];
    private readonly float[] markExpiry = new float[MaxMarks];
    private int nextMark;

    private readonly Stack<BeamFade> freeBeams = new Stack<BeamFade>();

    // Sparks where a shot hits the world: small streaks moved here, like KillSpark's but made once
    // and reused. Past this many at once, the oldest is reused early.
    private const int MaxSparks = 160;
    private const float Gravity = 9.81f;
    private static readonly Color HotWhite = new Color(1f, 0.92f, 0.75f);

    private readonly Transform[] sparks = new Transform[MaxSparks];
    private readonly Renderer[] sparkRenderers = new Renderer[MaxSparks];
    private readonly Vector3[] sparkVelocity = new Vector3[MaxSparks];
    private readonly Vector3[] sparkScale = new Vector3[MaxSparks];
    private readonly float[] sparkLife = new float[MaxSparks];
    private readonly float[] sparkAge = new float[MaxSparks];
    private int nextSpark;
    private MaterialPropertyBlock sparkBlock;
    private SoftSprites soft;
    private SoftSprites Soft => soft ??= new SoftSprites(transform);

    private static ShotEffects Instance
    {
        get
        {
            if (instance == null) instance = new GameObject("Shot Effects").AddComponent<ShotEffects>();
            return instance;
        }
    }

    // A scorch mark at point, facing out along normal, for 5 seconds
    public static void Mark(GameObject prefab, Vector3 point, Vector3 normal)
    {
        if (prefab != null) Instance.PlaceMark(prefab, point, normal, Time.time);
    }

    internal void PlaceMark(GameObject prefab, Vector3 point, Vector3 normal, float now)
    {
        if (prefab == null) return;

        int i = nextMark;
        nextMark = (i + 1) % MaxMarks;

        GameObject mark = marks[i];
        if (mark == null)
        {
            mark = Instantiate(prefab, transform);
            marks[i] = mark;
        }
        mark.transform.position = point + normal * 0.001f;
        mark.transform.LookAt(point + normal);
        mark.SetActive(true);
        markExpiry[i] = now + MarkLife;
    }

    public enum Surface { Default, Metal, Plaster, Dirt, Glass }
    private readonly Dictionary<Collider, Surface> surfaces = new Dictionary<Collider, Surface>();
    private readonly List<Bounds> pavedGround = new List<Bounds>();
    private readonly HashSet<Collider> groundColliders = new HashSet<Collider>();
    private bool groundMapped;

    // The kit shares one physics slab below its flat road, paint and sand meshes.
    public static Surface SurfaceAt(Collider collider, Vector3 point)
    {
        if (collider == null) return Surface.Default;
        ShotEffects fx = Instance;
        Surface surface = fx.Classify(collider);
        if (surface == Surface.Dirt && fx.groundColliders.Contains(collider))
        {
            fx.MapGround(collider.transform.root);
            foreach (Bounds slab in fx.pavedGround)
                if (point.x >= slab.min.x && point.x <= slab.max.x && point.z >= slab.min.z && point.z <= slab.max.z)
                    return Surface.Default;
        }
        return surface;
    }

    // Generated maps share collider objects, but each Collider retains its own surface.
    internal static void RegisterSurface(Collider collider, string material)
    {
        if (collider == null || string.IsNullOrEmpty(material)) return;
        Surface surface = MaterialSurface(material);
        if (surface != Surface.Default) Instance.surfaces[collider] = surface;
    }

    internal static Surface MaterialSurface(string material)
    {
        string name = material.ToLowerInvariant();
        if (name.Contains("glass") || name == "frost") return Surface.Glass;
        if (name.Contains("metal") || name.Contains("steel") || name.Contains("cargo") || name.Contains("rail") ||
            name == "crate" || name == "locker" || name == "server" || name == "frame" || name == "hull" || name == "chrome") return Surface.Metal;
        if (name.Contains("concrete") || name.Contains("plaster") || name.Contains("brick") || name == "wall" ||
            name.StartsWith("wall_") || name.EndsWith("_wall")) return Surface.Plaster;
        if (name.Contains("sand") || name.Contains("soil") || name.Contains("regolith") || name == "gravel") return Surface.Dirt;
        return Surface.Default;
    }

    private Surface Classify(Collider collider)
    {
        if (surfaces.TryGetValue(collider, out Surface surface)) return surface;
        {
            // Read once per collider: a scene's name is a new string each time
            bool testSite = collider.gameObject.scene.name == "Test Site 07";
            for (Transform t = collider.transform; t != null; t = t.parent)
            {
                switch (t.name)
                {
                    case "Ground" when testSite && t.parent != null && t.parent.name == "Ground":
                        groundColliders.Add(collider);
                        surface = Surface.Dirt;
                        break;
                    case "Sandbags 3m": surface = Surface.Dirt; break;
                    case "Block Concrete": case "Block Sidewalk": case "Blast Wall 5m": case "Low Wall 4m": case "Depot Wall":
                    case "Garage Wall": case "Workshop Wall": case "Diner Wall":
                    case "Jersey Barrier": surface = Surface.Plaster; break;
                    case "Barrel Red": case "Barrel Yellow": case "Dumpster": case "AC Unit":
                    case "Electrical Panel": case "Water Tank": case "Mailbox":
                    case "Fire Hydrant": case "Delivery Van": surface = Surface.Metal; break;
                }
                if (surface == Surface.Default && !testSite)
                {
                    string name = t.name.ToLowerInvariant();
                    if (name.Contains("glass")) surface = Surface.Glass;
                    else if (name.Contains("metal") || name.Contains("steel") || name.Contains("cargo") || name.Contains("rail")) surface = Surface.Metal;
                    else if (name.Contains("concrete") || name.Contains("plaster") || name.Contains("brick")) surface = Surface.Plaster;
                }
                if (surface != Surface.Default) break;
            }
            surfaces.Add(collider, surface);
        }
        return surface;
    }

    private void MapGround(Transform root)
    {
        if (groundMapped) return;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
            if (r.name.StartsWith("Slab ", System.StringComparison.Ordinal) &&
                !r.name.StartsWith("Slab Sand", System.StringComparison.Ordinal) && r.name != "Slab Grass")
                pavedGround.Add(r.bounds);
        groundMapped = true;
    }

    // Test Site 07 uses a common ground collider and hundreds of differently surfaced props.
    // Move the expensive first-hit hierarchy scan out of gunfire. Classification stays lazy
    // for objects created later, and no colliders or visual effects are spawned by this pass.
    internal static System.Collections.IEnumerator PrepareMapSurfaces()
    {
        var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        if (scene.name != "Test Site 07") yield break;
        ShotEffects fx = Instance;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name != "Map") continue;
            Collider[] colliders = root.GetComponentsInChildren<Collider>(false);
            for (int i = 0; i < colliders.Length; i++)
            {
                if (fx == null) yield break;
                Collider collider = colliders[i];
                if (collider != null && !collider.isTrigger)
                {
                    fx.Classify(collider);
                    if (fx.groundColliders.Contains(collider)) fx.MapGround(collider.transform.root);
                }
                if ((i & 31) == 31) yield return null;
            }
        }
    }

    // A few sparks spat off a surface at point, mostly white-hot with some in the shooter's colour (a tight cone on
    // hard surfaces)
    public static void Sparks(Vector3 point, Vector3 normal, Color color, int count, Surface surface = Surface.Default, bool scenery = false)
    {
        Instance.Emit(point, normal, color, count, surface, scenery);
    }

    public void Emit(Vector3 point, Vector3 normal, Color color, int count, Surface surface, bool scenery = false)
    {
        ShotEffects fx = this;
        bool reduced = GameSettings.ReducedMotion;
        bool mobile = TouchControls.UsingTouch;
        count = GameSettings.CosmeticCount(reduced ? (count + 1) / 2 : count);
        if (mobile && count > 1) count = (count + 1) / 2;
        if (mobile && count > 1)
        {
            Camera camera = Manager.ViewCamera;
            if (camera != null && (camera.transform.position - point).sqrMagnitude > 40f * 40f)
                count = (count + 1) / 2;
        }
        bool dust = surface == Surface.Plaster || surface == Surface.Dirt;
        if (fx.sparkBlock == null) fx.sparkBlock = new MaterialPropertyBlock();
        Vector3 away = normal.sqrMagnitude > 0.001f ? normal.normalized : Vector3.up;
        Color tint = Color.Lerp(color, Color.white, 0.3f);

        for (int n = 0; n < count; n++)
        {
            int i = fx.nextSpark;
            fx.nextSpark = (i + 1) % MaxSparks;

            Transform spark = fx.EnsureSpark(i);

            Color c = n % 3 == 0 ? tint : HotWhite;
            if (surface == Surface.Metal) c = Color.Lerp(c, Color.white, 0.55f);
            if (surface == Surface.Glass) c = Color.Lerp(new Color(0.55f, 0.85f, 1f), Color.white, Random.value);
            if (dust) c = (surface == Surface.Dirt ? new Color(0.62f, 0.46f, 0.30f) : new Color(0.84f, 0.79f, 0.69f)) * Random.Range(0.9f, 1f);
            fx.sparkBlock.SetColor(DroneBody.BaseColorId, c);
            fx.sparkBlock.SetColor(DroneBody.ColorId, c);
            fx.sparkRenderers[i].SetPropertyBlock(fx.sparkBlock);

            // Spend one slot on the point of contact. The rest carry the surface response.
            bool contact = scenery && n == 0 && count > 1 && !dust;
            // Thin streaks flung off the surface in a cone, then falling
            float size = Random.Range(0.01f, 0.02f);
            fx.sparkScale[i] = dust ? new Vector3(size * 2f, size * 1.5f, size * 2f) : new Vector3(size, size, size * (surface == Surface.Metal ? 5f : surface == Surface.Glass ? 2f : 3.5f));
            // Hard surfaces throw a tighter cone, a little faster, so a hit reads as a point; dust and glass stay loose
            Vector3 direction = (away + Random.insideUnitSphere * (dust || surface == Surface.Glass ? 0.9f : 0.55f)).normalized;
            fx.sparkVelocity[i] = direction * (dust ? Random.Range(0.5f, 1.6f) :
                surface == Surface.Glass ? Random.Range(1.5f, 4f) : Random.Range(2f, 5f));
            fx.sparkLife[i] = Random.Range(0.15f, 0.35f) * (mobile ? .7f : 1f);
            if (contact)
            {
                float diameter = surface == Surface.Metal ? .085f : .06f;
                fx.sparkScale[i] = new Vector3(diameter, diameter, .012f);
                direction = away;
                fx.sparkVelocity[i] = Vector3.zero;
                fx.sparkLife[i] = .085f;
            }
            else
            {
                if (surface == Surface.Glass) fx.sparkScale[i] = new Vector3(size * 1.6f, size * .4f, size * 2.8f);
                if (surface == Surface.Metal) fx.sparkVelocity[i] *= 1.25f;
                if (reduced) fx.sparkVelocity[i] *= .45f;
            }
            fx.sparkAge[i] = 0f;

            spark.position = point + away * 0.02f;
            spark.rotation = Quaternion.LookRotation(direction);
            spark.localScale = fx.sparkScale[i];
            spark.gameObject.SetActive(true);
        }
        EmitSoft(point, away, tint, surface, scenery, reduced, mobile);
    }

    // How bright dust and smoke are where they aren't lit by the sprite itself
    private static float RoomLight => Mathf.Clamp(RenderSettings.ambientSkyColor.grayscale * 1.25f, 0.04f, 1f);

    private void EmitSoft(Vector3 point, Vector3 away, Color tint, Surface surface, bool scenery, bool reduced, bool mobile)
    {
        float bright = reduced ? 0.4f : 1f;
        // The hit itself: a small hot point
        Soft.Add(SoftSprites.Kind.Glow, point + away * 0.04f, Vector3.zero, Vector3.zero, 0.07f, 0.15f, 0.08f, Color.Lerp(tint, HotWhite, 0.5f), 1.3f * bright);
        if (!scenery) return;
        // Its light on the surface
        Soft.Add(SoftSprites.Kind.Glow, point + away * 0.012f, away, Vector3.zero, 0.16f, Random.Range(0.24f, 0.34f), 0.14f, tint, (surface == Surface.Metal ? 0.8f : 0.55f) * bright);
        if (mobile || surface == Surface.Metal || surface == Surface.Glass || GameSettings.CosmeticDensity < 0.75f) return;
        bool dust = surface == Surface.Plaster || surface == Surface.Dirt;
        Color puff = surface == Surface.Dirt ? new Color(0.62f, 0.5f, 0.36f) : new Color(0.8f, 0.77f, 0.72f);
        Soft.Add(SoftSprites.Kind.Puff, point + away * 0.08f, Vector3.zero, away * Random.Range(0.6f, 1.1f) + Random.insideUnitSphere * 0.3f, 0.05f, (dust ? 0.28f : 0.18f) * Random.Range(0.75f, 1.2f),
            dust ? 0.6f : 0.4f, puff * RoomLight, dust ? 0.3f : 0.16f);
    }

    // What an ordinary kill adds to its KillSpark: a hot point, a glow in the dead player's colour and a
    // wisp of smoke. Well under the cap shot burst; scale shrinks it close to the camera.
    public static void Kill(Vector3 position, Color color, float scale) => Instance.EmitKill(position, color, scale);

    // Two-tone smoke: every other puff a cooler, darker shade, so a cloud reads as drawn light and shade
    private static Color SmokeTone(Color smoke, int i) =>
        i % 2 == 0 ? smoke : new Color(smoke.r * 0.68f, smoke.g * 0.7f, smoke.b * 0.8f, smoke.a);

    internal void EmitKill(Vector3 position, Color color, float scale)
    {
        bool reduced = GameSettings.ReducedMotion;
        float bright = reduced ? 0.35f : 1f;
        Soft.Add(SoftSprites.Kind.Glow, position, Vector3.zero, Vector3.zero, 0.16f * scale, 0.4f * scale, 0.09f, HotWhite, 1.4f * bright);
        Soft.Add(SoftSprites.Kind.Glow, position, Vector3.zero, Vector3.zero, 0.35f * scale, 0.75f * scale, 0.18f, color, 0.4f * bright);
        int puffs = GameSettings.CosmeticCount(reduced ? 1 : 4);
        Color smoke = new Color(0.34f, 0.35f, 0.38f) * RoomLight;
        for (int i = 0; i < puffs; i++)
            Soft.Add(SoftSprites.Kind.Puff, position + Random.insideUnitSphere * (0.12f * scale), Vector3.zero, Random.insideUnitSphere * 0.7f + Vector3.up * 1.1f,
                0.1f * scale, Random.Range(0.25f, 0.4f) * scale, Random.Range(0.55f, 0.9f), SmokeTone(smoke, i), 0.32f);
    }

    // An air dash's ignition, once, at the body's middle: a flash at the nozzles, light on a floor close
    // below, and a trail of smoke carried after the drone. ownView: the camera is that drone, so instead
    // of the flash behind it, a few wisps of exhaust whip past the edges of the view (placed wide enough
    // that they never cross the middle of the screen), and the smoke starts further back and drifts
    // too slowly to catch up with the camera even if the drone stops dead.
    public static void Rocket(Vector3 position, Vector3 direction, Color color, bool ownView) => Instance.EmitRocket(position, direction, color, ownView);

    internal void EmitRocket(Vector3 position, Vector3 direction, Color color, bool ownView)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.01f) return;
        direction.Normalize();
        bool reduced = GameSettings.ReducedMotion;
        float bright = reduced ? 0.35f : 1f;
        Vector3 nozzle = position - direction * 0.45f + Vector3.down * 0.45f;
        if (!ownView)
        {
            Soft.Add(SoftSprites.Kind.Glow, nozzle, Vector3.zero, direction * 3f, 0.3f, 0.75f, 0.12f, HotWhite, 1.3f * bright);
            Soft.Add(SoftSprites.Kind.Glow, nozzle, Vector3.zero, direction * 5f, 0.5f, 1.2f, 0.26f, color, 0.5f * bright);
        }
        else if (!reduced)
        {
            Vector3 across = Vector3.Cross(Vector3.up, direction);
            int wisps = GameSettings.CosmeticCount(10);
            for (int i = 0; i < wisps; i++)
            {
                float ahead = Random.Range(1.5f, 4.5f);
                Vector3 at = position + direction * ahead + across * ((i & 1) == 0 ? 1f : -1f) * (ahead * Random.Range(1.05f, 1.35f) + 0.4f)
                    + Vector3.up * Random.Range(-0.5f, 0.7f);
                Soft.Add(SoftSprites.Kind.Glow, at, Vector3.zero, direction * 9f, 0.12f, Random.Range(0.35f, 0.6f), Random.Range(0.28f, 0.4f),
                    Color.Lerp(HotWhite, color, 0.6f), 1.1f);
            }
        }
        if (Physics.Raycast(nozzle, Vector3.down, out RaycastHit floor, 3f, PlasmaGrenade.WorldMask, QueryTriggerInteraction.Ignore) && floor.normal.y > 0.7f)
            Soft.Add(SoftSprites.Kind.Glow, floor.point + floor.normal * 0.04f, floor.normal, Vector3.zero, 0.8f,
                FloorReach(floor.point + floor.normal * 0.04f, floor.normal, 1.9f), 0.35f, color, 0.6f * bright * (1f - floor.distance / 3.5f));
        int puffs = GameSettings.CosmeticCount(reduced ? 3 : TouchControls.UsingTouch ? 5 : 10);
        // Lit a little by the flame, so it also shows in the dark
        Color smoke = Color.Lerp(new Color(0.62f, 0.64f, 0.68f), color, 0.15f) * RoomLight + Color.Lerp(HotWhite, color, 0.5f) * 0.13f;
        for (int i = 0; i < puffs; i++)
        {
            float along = (i + Random.value) / puffs;
            // Seen from inside, at most 4 m/s for SoftSprites' drag of 3/s: under 1.4 m of travel from 1.6 m back
            Soft.Add(SoftSprites.Kind.Puff, nozzle - direction * ((ownView ? 1.1f : 0.2f) + 0.3f * Random.value), Vector3.zero,
                direction * Mathf.Lerp(-3f, ownView ? 3.5f : 14f, along) + Random.insideUnitSphere * (ownView ? 0.4f : 0.7f), 0.12f, Random.Range(0.32f, 0.5f),
                Mathf.Lerp(0.75f, 0.45f, along) * Random.Range(0.85f, 1.1f), SmokeTone(smoke, i), 0.34f);
        }
    }

    // Thruster wash along the ground, at the feet: a ring blown outwards by a landing or a jump
    // (strength 0 to 1), or with a direction a single wisp left behind by a slide
    // On the Moon maps (MapLook): grey regolith that sprays out flat and far, with no air to lift it
    internal static bool LunarDust;

    public static void Wash(Vector3 ground, Vector3 direction, float strength)
    {
        if (TouchControls.UsingTouch || GameSettings.CosmeticDensity < 0.75f) return;
        bool moon = LunarDust;
        Color dust = (moon ? new Color(0.60f, 0.61f, 0.63f) : new Color(0.74f, 0.73f, 0.71f)) * RoomLight;
        SoftSprites soft = Instance.Soft;
        if (direction != Vector3.zero)
        {
            soft.Add(SoftSprites.Kind.Puff, ground + Vector3.up * 0.1f + Random.insideUnitSphere * 0.12f, Vector3.zero,
                -direction * 1.5f + Vector3.up * 0.6f, 0.08f, Random.Range(0.22f, 0.34f), Random.Range(0.35f, 0.5f), dust, 0.2f * strength);
            return;
        }
        int puffs = GameSettings.ReducedMotion ? 3 : 4 + Mathf.RoundToInt((moon ? 6f : 4f) * strength);
        for (int i = 0; i < puffs; i++)
        {
            Vector3 outward = Quaternion.AngleAxis((i + Random.value) * 360f / puffs, Vector3.up) * Vector3.forward;
            soft.Add(SoftSprites.Kind.Puff, ground + outward * 0.3f + Vector3.up * 0.08f, Vector3.zero,
                outward * Mathf.Lerp(1.6f, 3.6f, strength) * (moon ? 1.45f : 1f) * Random.Range(0.8f, 1.2f) + Vector3.up * (moon ? 0.1f : 0.3f),
                0.1f, Mathf.Lerp(0.2f, 0.36f, strength), Random.Range(0.35f, 0.55f), dust, Mathf.Lerp(0.14f, 0.28f, strength));
        }
    }

    // What a plasma grenade adds to its PlasmaBlast: a white-hot core, light on the floor, smoke low
    // along the ground and a scorch mark. In the air only the core.
    public static void Blast(Vector3 position, Color color) => Instance.EmitBlast(position, color);

    internal void EmitBlast(Vector3 position, Color color)
    {
        bool reduced = GameSettings.ReducedMotion;
        float bright = reduced ? 0.35f : 1f;
        Soft.Add(SoftSprites.Kind.Glow, position + Vector3.up * 0.2f, Vector3.zero, Vector3.zero, 0.5f, 1.3f, 0.12f, HotWhite, 1.4f * bright);
        Soft.Add(SoftSprites.Kind.Glow, position + Vector3.up * 0.2f, Vector3.zero, Vector3.zero, 0.8f, 1.8f, 0.25f, color, 0.25f * bright);
        if (!Physics.Raycast(position + Vector3.up * 0.2f, Vector3.down, out RaycastHit floor, 2f, PlasmaGrenade.WorldMask, QueryTriggerInteraction.Ignore)
            || floor.normal.y < 0.7f) return;

        Vector3 ground = floor.point + floor.normal * 0.04f;
        Soft.Add(SoftSprites.Kind.Glow, ground, floor.normal, Vector3.zero, 1.5f, FloorReach(ground, floor.normal, 3.6f), 0.5f, color, 0.9f * bright);
        float scorch = FloorReach(ground, floor.normal, 1.1f);
        if (scorch >= 0.5f) Soft.Add(SoftSprites.Kind.Burn, ground, floor.normal, Vector3.zero, scorch * 0.8f, scorch, MarkLife, Color.black, 0.6f);
        int puffs = GameSettings.CosmeticCount(reduced ? 4 : 9);
        Color smoke = Color.Lerp(new Color(0.5f, 0.52f, 0.56f), color, 0.2f) * RoomLight;
        for (int i = 0; i < puffs; i++)
        {
            Vector3 outward = Quaternion.AngleAxis((i + Random.value) * 360f / puffs, Vector3.up) * Vector3.forward;
            Soft.Add(SoftSprites.Kind.Puff, ground + outward * 0.4f + Vector3.up * 0.2f, Vector3.zero, outward * Random.Range(2.5f, 4.5f) + Vector3.up * 0.5f,
                0.3f, Random.Range(0.6f, 0.9f), Random.Range(0.7f, 1.1f), SmokeTone(smoke, i), 0.24f);
        }
    }

    // How far a flat mark can reach before it would hang over an edge
    private static float FloorReach(Vector3 ground, Vector3 normal, float wanted)
    {
        for (float reach = wanted; reach > 0.3f; reach *= 0.7f)
        {
            bool held = true;
            for (int i = 0; i < 4 && held; i++)
            {
                Vector3 side = Vector3.ProjectOnPlane(Quaternion.Euler(0f, i * 90f + 45f, 0f) * Vector3.forward, normal).normalized;
                held = Physics.Raycast(ground + side * reach + normal * 0.3f, -normal, 0.5f, PlasmaGrenade.WorldMask, QueryTriggerInteraction.Ignore);
            }
            if (held) return reach;
        }
        return 0.3f;
    }

    // Allocate only missing inactive slots. Never reset a live effect or consume the ring indices.
    private Transform EnsureSpark(int i)
    {
        Transform spark = sparks[i];
        if (spark == null)
        {
            GameObject go = SetDressing.Primitive("Impact Spark", PrimitiveType.Cube);
            go.transform.SetParent(transform, false);
            Renderer renderer = go.GetComponent<Renderer>();
            renderer.sharedMaterial = PlayerCap.SharedMaterial(renderer.sharedMaterial);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            spark = go.transform;
            sparks[i] = spark;
            sparkRenderers[i] = renderer;
            go.SetActive(false);
        }
        return spark;
    }

    internal static System.Collections.IEnumerator Prewarm(GameObject markPrefab)
    {
        ShotEffects fx = Instance;
        _ = fx.Soft;
        int sparkTarget = Application.isMobilePlatform ? 64 : 120;
        int markTarget = Application.isMobilePlatform ? 24 : 48;
        int beamTarget = Application.isMobilePlatform ? 16 : 32;
        for (int i = 0; i < sparkTarget; i++)
        {
            if (fx == null) yield break;
            using (new Unity.Profiling.ProfilerMarker("Capshots.Pool.Spark").Auto()) fx.EnsureSpark(i);
            if ((i & 3) == 3) yield return null;
        }
        for (int i = 0; markPrefab != null && i < markTarget; i++)
        {
            if (fx == null) yield break;
            if (fx.marks[i] == null)
            {
                GameObject mark = Instantiate(markPrefab, fx.transform);
                mark.SetActive(false);
                fx.marks[i] = mark;
            }
            if ((i & 3) == 3) yield return null;
        }
        for (int i = 0; i < beamTarget; i++)
        {
            if (fx == null) yield break;
            // The pool can be used while warming (late joins); only add idle capacity.
            if (fx.freeBeams.Count >= beamTarget) yield break;
            BeamFade beam = fx.CreateBeam();
            beam.gameObject.SetActive(false);
            fx.freeBeams.Push(beam);
            if ((i & 3) == 3) yield return null;
        }
    }

    private BeamFade CreateBeam()
    {
        GameObject beamObject = new GameObject("Laser");
        beamObject.transform.SetParent(transform, false);
        LineRenderer line = beamObject.AddComponent<LineRenderer>();
        line.sharedMaterial = HoverVisuals.RibbonMaterial();
        return beamObject.AddComponent<BeamFade>();
    }

    // A laser beam set up like template, on the given layer, ready for its positions and colour.
    // Call Begin on it to start the fade; it comes back here when it's done.
    public static BeamFade Beam(LineRenderer template, int layer)
    {
        ShotEffects fx = Instance;

        BeamFade beam = null;
        // A beam can be destroyed along with its scene, so skip any that are gone
        while (beam == null && fx.freeBeams.Count > 0) beam = fx.freeBeams.Pop();
        if (beam == null)
        {
            beam = fx.CreateBeam();
        }

        beam.gameObject.layer = layer;
        // StartTracer owns the ribbon style. Avoid copying material arrays and gradient
        // objects from a gun prefab for every pellet of every shot.
        beam.gameObject.SetActive(true);
        return beam;
    }

    // Puts a finished beam away, or removes it if it didn't come from here
    public static void Release(BeamFade beam)
    {
        if (instance != null && beam.transform.parent == instance.transform)
        {
            beam.gameObject.SetActive(false);
            instance.freeBeams.Push(beam);
        }
        else
        {
            Destroy(beam.gameObject);
        }
    }

    void Update()
    {
        float now = Time.time;
        for (int i = 0; i < MaxMarks; i++)
        {
            GameObject mark = marks[i];
            if (mark != null && mark.activeSelf && now >= markExpiry[i]) mark.SetActive(false);
        }

        StepSparks(Time.deltaTime);
    }

    internal void StepSparks(float dt)
    {
        for (int i = 0; i < MaxSparks; i++)
        {
            if (sparkLife[i] <= 0f) continue;
            Transform spark = sparks[i];
            if (spark == null) { sparkLife[i] = 0f; continue; }

            sparkAge[i] += dt;
            float left = sparkLife[i] - sparkAge[i];
            if (left <= 0f)
            {
                sparkLife[i] = 0f;
                spark.gameObject.SetActive(false);
                continue;
            }

            if (sparkVelocity[i] != Vector3.zero)
            {
                spark.position += sparkVelocity[i] * dt + Vector3.down * (.5f * Gravity * dt * dt);
                sparkVelocity[i] += Vector3.down * Gravity * dt;
                if (sparkVelocity[i].sqrMagnitude > 0.01f) spark.rotation = Quaternion.LookRotation(sparkVelocity[i]);
            }
            // Shrink as they burn out
            spark.localScale = sparkScale[i] * Mathf.Clamp01(left / 0.1f);
        }
        soft?.Step(dt);
    }

    void OnDestroy()
    {
        ReplayEffectRegistry.Unregister(this);
        soft?.Release();
        if (instance == this) instance = null;
    }
}
