using UnityEngine;

// A cap lying where a player died in Cap Grab (Manager.CapGrab.cs): their own hat, in their colour,
// floating at head height and turning slowly over a glowing ring, with a column of light above it so
// it can be found from across the map. It blinks for its last few seconds, then vanishes. Every
// client makes its own copy when the host says a cap dropped; the host decides who takes it.
// On a cap shot it doesn't just appear: it's knocked off the head, flies up tumbling and flutters
// down to where it rests (the same path on every machine), and only then can it be taken.
public class CapPickup : MonoBehaviour
{
    public const float PickupRadius = 1.4f;
    private const float FloatHeight = 0.9f;
    private const float BlinkTime = 3f;
    private const float CollectTime = 0.3f;
    // A cap shot off a head: how long it flies, how high above the head it goes, and how long the
    // ring and column of light take to come up once it lands
    public const float FlightTime = 1.1f;
    private const float FlightHeight = 2.6f;
    private const float AppearTime = 0.3f;

    public int Id { get; private set; }
    public int OwnerActor { get; private set; }
    // Where it rests on the ground, without its bobbing
    public Vector3 BasePosition { get; private set; }
    // The hat itself, e.g. for the death camera to watch it fly
    public Transform Pivot => pivot;
    // Down where it can be taken (always, unless it was shot off a head and is still flying)
    public bool Landed => Time.time >= landsAt;

    private Transform pivot;
    private PlayerCap hatVisual;
    private Renderer[] renderers;
    private LineRenderer beam, ring;
    private static Material markerMaterial;
    private float markerSize;
    private Light glow;
    private Color color;
    private float expiresAt;
    private float collectedAt = -1f;
    private Vector3 collectFrom;
    private MaterialPropertyBlock block;
    // A flight off a head: where from, when it lands, and which way it tumbles
    private bool flying;
    private Vector3 flightFrom;
    private TrailRenderer flightTrail;
    private float launchedAt, landsAt = -1f;
    private Vector3 tumbleAxis = Vector3.right;
    private float glowIntensity;

    // mine: the local player's own cap, whose column of light is white, so it's easy to tell apart
    // flyFrom: knocked off a head there by a cap shot, so it flies to position first (and its time on
    // the ground starts when it lands)
    public static CapPickup Create(int id, Vector3 position, int ownerActor, int hat, Color color, float lifetime, bool mine, Vector3 flyFrom)
    {
        GameObject root = new GameObject("Cap Pickup " + id);
        root.transform.position = position;
        CapPickup pickup = root.AddComponent<CapPickup>();
        pickup.Id = id;
        pickup.OwnerActor = ownerActor;
        pickup.BasePosition = position;
        pickup.color = color;
        pickup.Build(hat, mine);
        pickup.Launch(flyFrom, lifetime);
        return pickup;
    }

    private void Build(int hat, bool mine)
    {
        block = new MaterialPropertyBlock();

        // The hat sits on an invisible head the size of a player's
        pivot = new GameObject("Head").transform;
        pivot.SetParent(transform, false);
        pivot.localPosition = Vector3.up * FloatHeight;
        pivot.localScale = Vector3.one * 0.7f;
        hatVisual = PlayerCap.Attach(pivot, color, false, hat);

        Color beamColor = mine ? Color.white : color;
        ring = MarkerLine("Landing ring", color, Texture2D.whiteTexture);
        ring.loop = true;
        ring.positionCount = 48;
        ring.alignment = LineAlignment.TransformZ;
        ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        ring.transform.localPosition = Vector3.up * 0.025f;
        for (int i = 0; i < ring.positionCount; i++)
        {
            float angle = i * (2f * Mathf.PI / ring.positionCount);
            ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * 0.66f);
        }
        ring.startWidth = ring.endWidth = 0.045f;

        // A soft shaft above the hat keeps its silhouette clear from the side.
        beam = MarkerLine("Pickup beacon", beamColor, HoverVisuals.GlowTexture());
        beam.positionCount = 2;
        beam.transform.localPosition = Vector3.up * (FloatHeight + 0.5f);
        beam.SetPosition(0, Vector3.zero);
        beam.SetPosition(1, Vector3.up * 4.8f);
        beam.startWidth = 0.65f;
        beam.endWidth = 0.12f;

        glow = gameObject.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = color;
        glow.range = 3f;
        glow.intensity = glowIntensity = 1.6f;
        glow.shadows = LightShadows.None;

        renderers = GetComponentsInChildren<Renderer>(true);
    }

    private void Launch(Vector3 from, float lifetime)
    {
        flying = true;
        flightFrom = from;
        launchedAt = Time.time;
        landsAt = launchedAt + FlightTime;
        expiresAt = landsAt + lifetime;
        // End over end along the way it flies (or any way, flying straight up)
        Vector3 travel = BasePosition - from;
        travel.y = 0f;
        Vector3 axis = Vector3.Cross(Vector3.up, travel);
        tumbleAxis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Quaternion.Euler(0f, OwnerActor * 137.5f, 0f) * Vector3.right;
        // The ground marks come up once it lands
        ring.enabled = beam.enabled = false;
        glow.intensity = 0f;
        Fly(launchedAt);
        flightTrail = CapshotBurst.AttachTrail(hatVisual, color);
    }

    // The cap tumbles along the shot direction and settles upright.
    internal void ReplayFlight(float elapsed) => Fly(launchedAt + elapsed);

    private void Fly(float time)
    {
        float s = Mathf.Clamp01((time - launchedAt) / FlightTime);
        Vector3 rest = transform.position + Vector3.up * FloatHeight;
        pivot.position = CapFlight.Position(flightFrom, rest, tumbleAxis, FlightHeight, s);
        pivot.rotation = Quaternion.AngleAxis(CapFlight.Tumble(s), tumbleAxis);
        if (flightTrail != null && flightTrail.emitting && s >= 0.65f) flightTrail.emitting = false;
        // A bit smaller off the head, growing to the pickup's size
        pivot.localScale = Vector3.one * Mathf.Lerp(0.6f, 0.7f, s);
    }

    private LineRenderer MarkerLine(string label, Color tint, Texture texture)
    {
        GameObject part = new GameObject(label);
        part.transform.SetParent(transform, false);
        LineRenderer line = part.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        if (markerMaterial == null)
        {
            markerMaterial = new Material(HoverVisuals.GlowMaterial()) { name = "Cap pickup light" };
            markerMaterial.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            markerMaterial.EnableKeyword("_EMISSION");
        }
        line.sharedMaterial = markerMaterial;
        line.generateLightingData = true;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        block.SetTexture("_BaseMap", texture);
        block.SetTexture("_MainTex", texture);
        block.SetColor("_BaseColor", tint);
        block.SetColor("_Color", tint);
        block.SetColor("_EmissionColor", tint * 1.5f);
        line.SetPropertyBlock(block);
        return line;
    }

    // Someone took it: it shoots up and shrinks away. denied: its owner got it back.
    public void Collected(bool denied)
    {
        if (collectedAt >= 0f) return;
        collectedAt = Time.time;
        if (flightTrail != null) flightTrail.emitting = false;
        collectFrom = pivot.localPosition;
        if (beam != null) beam.enabled = false;
        ring.enabled = markerSize > 0f;
        if (glow != null) glow.color = denied ? Color.white : color;
        Destroy(gameObject, CollectTime);
    }

    private void Update()
    {
        float time = Time.time;

        if (collectedAt >= 0f)
        {
            float t = Mathf.Clamp01((time - collectedAt) / CollectTime);
            ring.transform.localScale = Vector3.one * (markerSize * (1f - t));
            pivot.localPosition = collectFrom + Vector3.up * (t * 1.2f);
            pivot.localScale = Vector3.one * (0.7f * (1f - t));
            pivot.Rotate(0f, 720f * Time.deltaTime, 0f, Space.World);
            if (glow != null) glow.intensity = 3f * (1f - t);
            return;
        }

        if (flying)
        {
            if (time < landsAt)
            {
                Fly(time);
                return;
            }
            // Landed: the ring, column of light and glow come up
            flying = false;
            Fly(landsAt);
            pivot.localRotation = Quaternion.identity;
            pivot.localScale = Vector3.one * 0.7f;
            ring.enabled = beam.enabled = true;
        }
        float landedFor = time - landsAt;
        float rise = Mathf.SmoothStep(0f, 1f, landedFor / AppearTime);
        float pulse = Mathf.Sin(landedFor * 3f);
        markerSize = rise * (1f + 0.08f * pulse);
        ring.transform.localScale = Vector3.one * markerSize;
        beam.SetPosition(1, Vector3.up * (4.8f * rise));
        beam.widthMultiplier = rise * (1f + 0.12f * pulse);
        glow.intensity = glowIntensity * (1f + 0.15f * pulse + (1f - rise));

        if (time >= expiresAt)
        {
            Destroy(gameObject);
            return;
        }

        // Turn and bob, like a hat on a hovering drone
        pivot.localPosition = Vector3.up * (FloatHeight + Mathf.Sin(landedFor * 2.2f) * 0.08f);
        pivot.Rotate(0f, 70f * Time.deltaTime, 0f, Space.World);

        // Blink faster and faster in its last seconds
        float left = expiresAt - time;
        bool visible = left > BlinkTime || Mathf.Repeat(time * Mathf.Lerp(8f, 3f, left / BlinkTime), 1f) > 0.35f;
        foreach (Renderer r in renderers) if (r != null) r.enabled = visible;
        if (glow != null) glow.enabled = visible;
    }
}
