using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Marks a launch-pad trigger (Outbreak's generated pads, Test Site 07's and Downtown's tower pads, Orbit's centre pads) with its launch
// and landing point. Player.Move keeps the upward speed and aims the horizontal one at the landing
// from where the body stands (Core/MovementRules.PadLaunch). Counts the pads in the loaded map, so Player skips its per-tick pad
// query on maps without any. Sizes its own trigger (a body is launched once it stands on the plate);
// FlightClear lets a map test a spot's flights before it puts a pad there.
// Every pad is drawn here, so they look alike on every map: a dark plate, two lit rails with chevrons
// pointing at the landing (red and still while Outbreak's Reactor power is off), two faint wave rings
// rising on a loop while powered (so a pad reads as one from a distance) and a bright rising pulse on a
// launch. Visuals are local, collider-free and reuse the WorldRibbon shader.
public sealed class OutbreakLaunchPad : MonoBehaviour
{
    public Vector3 LaunchVelocity { get; set; }
    public Vector3 Landing { get; set; }
    // Bots may plan through it (BotNavigation.Links adds a link up and one back down)
    public bool BotLink { get; set; }

    private static readonly List<OutbreakLaunchPad> pads = new List<OutbreakLaunchPad>();
    public static int Count => pads.Count;

    private const int PlateLayer = 0, RailLayer = 1, OfflineLayer = 2, BurstLayer = 3;
    private static Mesh plate, rails, offlineRails, burst;
    private static Material plateMaterial;
    private static readonly int Tint = Shader.PropertyToID("_Color");
    private MaterialPropertyBlock tint;
    private MeshRenderer guides, pulse;
    private readonly MeshRenderer[] updraft = new MeshRenderer[2];
    private MeshFilter guideMesh;
    private float launchedAt = -1f;
    private const float Duration = .48f;
    // One idle ring's climb; the second runs half a loop behind
    private const float UpdraftLoop = 1.6f;

    // The trigger is the 3 m plate less the 0.8 m Player.FindLaunchPad reaches past it, so a body is
    // launched once it stands on the plate: at most LaunchReach from the pad's middle
    private const float TriggerSize = 1.4f, LaunchReach = TriggerSize * .5f + .8f;
    // The drone's controller with its skin
    private const float BodyRadius = .58f, BodyHeight = 2f;

    private void Awake()
    {
        BoxCollider box = GetComponent<BoxCollider>();
        if (box == null) box = gameObject.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.center = Vector3.up * .5f;
        box.size = new Vector3(TriggerSize, 1f, TriggerSize);
    }

    // Whether launches at up m/s from a pad at this spot come down on the landing untouched. wholePad
    // also tries the points round it that a body can be launched from (skipping any with no room to
    // stand), not only its middle.
    internal static bool FlightClear(Vector3 pad, Vector3 landing, float up, bool wholePad)
    {
        if (!FlightClearFrom(pad, landing, up)) return false;
        if (!wholePad) return true;
        for (int x = -2; x <= 2; x++)
        for (int z = -2; z <= 2; z++)
        {
            if (x == 0 && z == 0) continue;
            // The trigger's corners are rounded off by the body's reach
            float reach = (Mathf.Abs(x) == 2 && Mathf.Abs(z) == 2 ? LaunchReach - .23f : LaunchReach) * .5f;
            Vector3 from = pad + new Vector3(x * reach, 0f, z * reach);
            if (Physics.CheckCapsule(from + Vector3.up * (BodyRadius + .1f), from + Vector3.up * (BodyHeight - BodyRadius),
                    BodyRadius, ~0, QueryTriggerInteraction.Ignore))
                continue;
            if (!FlightClearFrom(from, landing, up)) return false;
        }
        return true;
    }

    // One flight as Player simulates it at 40 ticks a second (MovementRules.PadLaunch without air drag:
    // for launches slower than a sprint), swept with the body until just above the landing
    private static bool FlightClearFrom(Vector3 feet, Vector3 landing, float up)
    {
        const float dt = 1f / 40f, lift = .05f;
        float gravity = Physics.gravity.y;
        Vector3 velocity = MovementRules.PadLaunch(feet, landing, up, gravity, 0f, float.MaxValue, dt);
        // Straight up: the arc never rises to the landing
        if (velocity.x == 0f && velocity.z == 0f) return false;
        for (int tick = 0; tick < 400; tick++)
        {
            velocity.y += gravity * dt;
            Vector3 step = velocity * dt;
            if (velocity.y < 0f && feet.y + step.y <= landing.y + .15f) return true;
            if (Physics.CapsuleCast(feet + Vector3.up * (BodyRadius + lift), feet + Vector3.up * (BodyHeight - BodyRadius + lift),
                    BodyRadius, step.normalized, step.magnitude, ~0, QueryTriggerInteraction.Ignore))
                return false;
            feet += step;
        }
        return false;
    }

    private void OnEnable() => pads.Add(this);

    private void OnDisable()
    {
        pads.Remove(this);
        launchedAt = -1f;
        if (pulse != null) pulse.enabled = false;
        if (guides != null) guides.enabled = false;
        foreach (MeshRenderer ring in updraft)
            if (ring != null) ring.enabled = false;
    }

    internal static void PulseAt(Vector3 position)
    {
        foreach (var pad in pads)
        {
            if ((pad.transform.position - position).sqrMagnitude > .04f) continue;
            pad.Pulse();
            return;
        }
    }

    internal void Pulse() => launchedAt = Time.time;

    private void Start()
    {
        if (Application.isBatchMode || HoverVisuals.RibbonMaterial() == null) return;
        if (plate == null) plate = BuildMesh(PlateLayer);
        if (rails == null) rails = BuildMesh(RailLayer);
        if (offlineRails == null) offlineRails = BuildMesh(OfflineLayer);
        if (burst == null) burst = BuildMesh(BurstLayer);
        if (plateMaterial == null)
        {
            // Its own queue, one before the ribbons': the plate always draws under the rails
            plateMaterial = new Material(HoverVisuals.RibbonMaterial()) { name = "Launch Plate" };
            plateMaterial.renderQueue = HoverVisuals.RibbonMaterial().renderQueue - 1;
        }
        tint = new MaterialPropertyBlock();
        Vector3 heading = Vector3.ProjectOnPlane(Landing - transform.position, Vector3.up);
        Quaternion facing = heading.sqrMagnitude > .001f ? Quaternion.LookRotation(heading) : Quaternion.identity;
        Surface(plate, facing, .02f, plateMaterial).enabled = true;
        guides = Surface(rails, facing, .04f, HoverVisuals.RibbonMaterial());
        guideMesh = guides.GetComponent<MeshFilter>();
        pulse = Surface(burst, facing, .04f, HoverVisuals.RibbonMaterial());
        for (int i = 0; i < updraft.Length; i++) updraft[i] = Surface(burst, facing, .04f, HoverVisuals.RibbonMaterial());
    }

    private MeshRenderer Surface(Mesh mesh, Quaternion facing, float lift, Material material)
    {
        var part = new GameObject(mesh.name) { layer = gameObject.layer };
        part.transform.SetPositionAndRotation(transform.position + Vector3.up * lift, facing);
        part.transform.SetParent(transform, true);
        part.AddComponent<MeshFilter>().sharedMesh = mesh;
        var surface = part.AddComponent<MeshRenderer>();
        surface.sharedMaterial = material;
        surface.shadowCastingMode = ShadowCastingMode.Off;
        surface.receiveShadows = false;
        surface.enabled = false;
        return surface;
    }

    private void LateUpdate()
    {
        if (guides == null) return;
        Manager match = Manager.Instance;
        bool ready = match != null && match.Object != null && match.Object.IsValid;
        bool online = ready && match.LaunchPadsPowered;
        if (guides.enabled != ready) guides.enabled = ready;
        Mesh look = online ? rails : offlineRails;
        if (guideMesh.sharedMesh != look) guideMesh.sharedMesh = look;
        float age = (Time.time - launchedAt) / Duration;
        bool firing = online && age < 1f;
        if (pulse.enabled != firing) pulse.enabled = firing;
        // The idle updraft yields to a launch's own wave
        bool drafting = online && !firing;
        foreach (MeshRenderer ring in updraft)
            if (ring.enabled != drafting) ring.enabled = drafting;
        if (!ready) return;

        if (!firing && !guides.isVisible && !(drafting && (updraft[0].isVisible || updraft[1].isVisible))) return;
        float idle = online ? .7f + .12f * Mathf.Sin(Time.time * 3f) : .6f;
        tint.SetColor(Tint, new Color(1f, 1f, 1f, firing ? 1f : idle));
        guides.SetPropertyBlock(tint);
        if (drafting)
        {
            for (int i = 0; i < updraft.Length; i++)
            {
                // Each ring widens a little as it climbs to about 2 m and fades in and out
                float t = Mathf.Repeat(Time.time / UpdraftLoop + i * .5f, 1f);
                float radius = Mathf.Lerp(.9f, 1.3f, t);
                updraft[i].transform.position = transform.position + Vector3.up * (.08f + t * 1.9f);
                updraft[i].transform.localScale = new Vector3(radius, .35f, radius);
                tint.SetColor(Tint, new Color(1f, 1f, 1f, .42f * Mathf.Sin(t * Mathf.PI)));
                updraft[i].SetPropertyBlock(tint);
            }
            return;
        }
        if (!firing) return;
        float ease = 1f - (1f - age) * (1f - age);
        float radius = Mathf.Lerp(.48f, 1.46f, ease);
        pulse.transform.position = transform.position + Vector3.up * (.13f + age * .84f);
        pulse.transform.localScale = new Vector3(radius, .25f + ease, radius);
        tint.SetColor(Tint, new Color(1f, 1f, 1f, 1f - age * age));
        pulse.SetPropertyBlock(tint);
    }

    // A single batched set of strips per layer. UV.y spans the bright core and soft shoulders.
    private static Mesh BuildMesh(int layer)
    {
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uv = new List<Vector2>();
        var triangles = new List<int>();
        bool offline = layer == OfflineLayer;
        Color cyan = offline ? new Color(.78f, .07f, .05f) : new Color(.04f, .78f, 1f);
        Color ice = offline ? new Color(1f, .34f, .26f) : new Color(.63f, .97f, 1f);

        // across: one place in the ribbon's cross-section for the whole strip, instead of its full width
        void Strip(Vector3 a, Vector3 b, Vector3 halfWidth, Color start, Color end, float across = -1f)
        {
            int i = vertices.Count;
            vertices.Add(a - halfWidth); vertices.Add(a + halfWidth);
            vertices.Add(b - halfWidth); vertices.Add(b + halfWidth);
            colors.Add(start); colors.Add(start); colors.Add(end); colors.Add(end);
            uv.Add(new Vector2(0f, across < 0f ? 0f : across)); uv.Add(new Vector2(0f, across < 0f ? 1f : across));
            uv.Add(new Vector2(1f, across < 0f ? 0f : across)); uv.Add(new Vector2(1f, across < 0f ? 1f : across));
            triangles.Add(i); triangles.Add(i + 1); triangles.Add(i + 2);
            triangles.Add(i + 2); triangles.Add(i + 1); triangles.Add(i + 3);
        }

        if (layer == PlateLayer)
        {
            // The trigger's footprint in the ribbon's flat shoulder tone (no core highlight), twice over
            // so the floor's own colour barely shows through
            Color dark = new Color(.025f, .04f, .065f);
            for (int i = 0; i < 2; i++)
                Strip(Vector3.back * 1.5f, Vector3.forward * 1.5f, Vector3.right * 1.5f, dark, dark, .26f);
        }
        else if (layer == BurstLayer)
        {
            for (int i = 0; i < 40; i++)
            {
                Vector3 a = Quaternion.Euler(0f, 9f * i, 0f) * Vector3.forward;
                Vector3 b = Quaternion.Euler(0f, 9f * (i + 1), 0f) * Vector3.forward;
                Strip(a, b, (a + b) * .048f, ice, cyan);
                if (i % 4 != 0) continue;
                Vector3 tip = a * 1.18f + Vector3.up * (i % 8 == 0 ? 1.15f : .68f);
                Strip(a, tip, Vector3.Cross(Vector3.up, a) * .075f, ice, new Color(0f, .7f, 1f, 0f));
            }
        }
        else
        {
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 rail = Vector3.right * (side * 1.23f);
                for (int i = 0; i < 5; i++)
                {
                    Vector3 a = rail + Vector3.forward * (-1.17f + i * .42f);
                    Strip(a, a + Vector3.forward * .34f, Vector3.right * .11f, cyan, ice);
                }
                Strip(rail + Vector3.forward * .94f, rail * .72f + Vector3.forward * 1.27f,
                    new Vector3(.085f * side, 0f, .085f), cyan, ice);
                for (int i = 0; i < 2; i++)
                {
                    Vector3 tip = Vector3.forward * (.78f + .36f * i);
                    Strip(tip + new Vector3(side * .49f, 0f, -.27f), tip,
                        Vector3.forward * .125f, cyan, ice);
                }
            }
        }
        Mesh mesh = new Mesh
        {
            name = layer == PlateLayer ? "Launch plate" : layer == BurstLayer ? "Launch wave" : offline ? "Launch guides (offline)" : "Launch guides"
        };
        mesh.SetVertices(vertices);
        mesh.SetUVs(0, uv);
        mesh.SetColors(colors);
        mesh.SetTriangles(triangles, 0);
        mesh.UploadMeshData(true);
        return mesh;
    }
}
