using UnityEngine;

// A Domination capture point as every client draws it: a ring on the floor the size of the capture
// area with a soft pool of light inside it, a see-through glowing column of light (BeaconPillar) and
// the point's letter floating above it, in the owner's team colour (white while neutral). The column
// fades out as the camera nears it, so whoever stands on the point can see across it. When it changes
// hands, the ring, column and light flash, sparks fly, the column shoots up and a wave runs out over the
// floor in the new colour; when it's only neutralised, a wave in the lost colour closes in on the middle
// instead (neither moves with reduced motion). An arc just
// inside the ring fills in the colour of the side capturing it as the capture goes (smoothed between
// the host's once-a-second steps), and the ring flickers while both teams contest it. Local visuals
// only, made by Manager.Domination.cs; nothing here is networked or has a collider. While it's being
// taken it hums, rising in pitch as the capture fills, and while contested it gives a sour beating
// (GameSfx loops, heard from about 30 m).
public class DominationPoint : MonoBehaviour
{
    private const int RingSegments = 64;
    private const float PillarHeight = 9f;
    private const float PillarRadius = 0.4f;
    // The column is nearly gone this close to the camera (metres along the floor), and whole this far off
    private const float PillarClear = 4.5f, PillarWhole = 9f, PillarNearest = 0.08f;

    private LineRenderer ring;
    private LineRenderer arc;
    private LineRenderer wave;
    private Color waveColor;
    private bool waveOut;
    private float waveAt = -10f;
    private const float WaveOutTime = 0.75f, WaveInTime = 0.5f, WaveReach = 2.4f, WaveWidth = 0.32f;
    private readonly LineRenderer[] sectors = new LineRenderer[8];
    private Renderer pool;
    private BeaconPillar pillar;
    private TextMesh letter;
    private MaterialPropertyBlock block;
    private Light glow;
    private float radius;
    private int arcShown = -1;

    // The progress drawn, easing towards the host's (-FullCapture .. +FullCapture)
    public float DisplayedProgress { get; private set; }

    private AudioSource hum;
    // The owner last drawn, and when the point last changed hands (for the capture flash)
    private int shownOwner = int.MinValue;
    private float capturedAt = -10f;
    private const float CaptureFlashTime = 0.9f;
    private float humLevel;
    private const float CaptureHumVolume = 0.034f, ContestedHumVolume = 0.029f;

    private static Material material;

    public static DominationPoint Create(string label, Vector3 position, float radius)
    {
        GameObject root = new GameObject("Control Point " + label);
        root.transform.position = position;
        DominationPoint point = root.AddComponent<DominationPoint>();
        point.Build(label, radius);
        return point;
    }

    private void Build(string label, float radius)
    {
        this.radius = radius;
        block = new MaterialPropertyBlock();

        ring = Line("Ring", Texture2D.whiteTexture, 0.05f);
        ring.loop = true;
        ring.positionCount = RingSegments;
        for (int i = 0; i < RingSegments; i++)
        {
            float angle = i * (2f * Mathf.PI / RingSegments);
            ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius);
        }
        ring.startWidth = ring.endWidth = 0.14f;
        for (int i = 0; i < sectors.Length; i++)
        {
            LineRenderer segment = Line("Control pad sector", Texture2D.whiteTexture, 0.065f);
            segment.startWidth = segment.endWidth = 0.09f;
            segment.positionCount = 6;
            for (int j = 0; j < 6; j++)
            {
                float a = (i + 0.12f + 0.76f * j / 5f) * Mathf.PI * 2f / sectors.Length;
                segment.SetPosition(j, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * Mathf.Max(0.1f, radius - 0.45f));
            }
            sectors[i] = segment;
        }

        arc = Line("Capture", Texture2D.whiteTexture, 0.06f);
        arc.startWidth = arc.endWidth = 0.22f;
        arc.positionCount = 0;

        // A little higher than the rest, so it isn't lost in slight steps in the floor
        wave = Line("Capture wave", Texture2D.whiteTexture, 0.1f);
        wave.loop = true;
        wave.positionCount = RingSegments;
        wave.enabled = false;

        pool = FloorPool(radius);
        // A low-profile control terminal plate, visually distinct from the cap pickup.
        var deck = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        deck.name = "Control terminal deck";
        deck.transform.SetParent(transform, false);
        deck.transform.localPosition = Vector3.up * 0.009f;
        float deckSize = Mathf.Min(2.2f, radius * 1.25f);
        deck.transform.localScale = new Vector3(deckSize, 0.012f, deckSize);
        Collider deckCollider = deck.GetComponent<Collider>();
        deckCollider.enabled = false;
        Destroy(deckCollider);
        var deckRenderer = deck.GetComponent<Renderer>();
        deckRenderer.sharedMaterial = DroneBody.ShellMaterial;
        deckRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        block.Clear();
        block.SetColor("_BaseColor", new Color(0.10f, 0.15f, 0.20f));
        deckRenderer.SetPropertyBlock(block);

        pillar = BeaconPillar.Create(transform, Vector3.up * 0.02f, PillarHeight, PillarRadius, Color.white);

        GameObject text = new GameObject("Letter");
        text.transform.SetParent(transform, false);
        text.transform.localPosition = Vector3.up * 4.2f;
        letter = text.AddComponent<TextMesh>();
        letter.text = label;
        letter.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        letter.GetComponent<MeshRenderer>().sharedMaterial = letter.font.material;
        letter.fontSize = 64;
        letter.characterSize = 0.08f;
        letter.anchor = TextAnchor.MiddleCenter;
        letter.alignment = TextAlignment.Center;
        letter.fontStyle = FontStyle.Bold;

        // On a child: moving the light's own transform would carry the whole point away from its spot
        GameObject lightObject = new GameObject("Light");
        lightObject.transform.SetParent(transform, false);
        lightObject.transform.localPosition = Vector3.up * 1f;
        glow = lightObject.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.range = radius + 2f;
        glow.intensity = 1.2f;
        glow.shadows = LightShadows.None;

        Show(DominationRules.Neutral, 0, DominationRules.Neutral, 0f);
        // The first real owner isn't a capture (joining a match, or a new host)
        shownOwner = int.MinValue;
    }

    private static Material SharedMaterial()
    {
        if (material == null && HoverVisuals.GlowMaterial() != null)
        {
            material = new Material(HoverVisuals.GlowMaterial()) { name = "Control point light" };
            material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            material.EnableKeyword("_EMISSION");
        }
        return material;
    }

    private LineRenderer Line(string name, Texture texture, float height)
    {
        GameObject part = new GameObject(name);
        part.transform.SetParent(transform, false);
        part.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        part.transform.localPosition = Vector3.up * height;
        LineRenderer line = part.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.alignment = LineAlignment.TransformZ;
        line.sharedMaterial = SharedMaterial();
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        block.SetTexture("_BaseMap", texture);
        block.SetTexture("_MainTex", texture);
        line.SetPropertyBlock(block);
        return line;
    }

    // A flat quad on the floor painted with a round falloff: a faint pool of light filling the ring
    private Renderer FloorPool(float radius)
    {
        GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Quad);
        disc.name = "Pool";
        DestroyImmediate(disc.GetComponent<Collider>());
        disc.transform.SetParent(transform, false);
        disc.transform.localPosition = Vector3.up * 0.03f;
        disc.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        disc.transform.localScale = new Vector3(radius * 2.3f, radius * 2.3f, 1f);
        Renderer r = disc.GetComponent<Renderer>();
        r.sharedMaterial = HoverVisuals.PoolMaterial();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        block.SetTexture("_BaseMap", HoverVisuals.GlowTexture());
        block.SetTexture("_MainTex", HoverVisuals.GlowTexture());
        r.SetPropertyBlock(block);
        return r;
    }

    // Every frame. owner: 0, 1 or neutral; progress: -FullCapture (team 1) .. +FullCapture (team 0);
    // presence: who is on it (DominationRules.Presence: a team, Neutral for nobody, 2 contested)
    public void Show(int owner, int progress, int presence, float deltaTime)
    {
        // Ease towards the host's progress over about its one-second step
        float gap = progress - DisplayedProgress;
        DisplayedProgress = deltaTime <= 0f ? progress : Mathf.MoveTowards(DisplayedProgress, progress, Mathf.Max(30f, Mathf.Abs(gap) * 1.6f) * deltaTime);

        Color ownerColor = owner >= 0 ? Manager.TeamColors[owner] : new Color(0.92f, 0.92f, 0.92f);
        // Taken: a flash through the ring, column and light, and a spray of sparks in the new colour
        if (shownOwner != int.MinValue && owner != shownOwner && owner >= 0)
        {
            capturedAt = Time.time;
            KillSpark.SpawnSmall(transform.position + Vector3.up * 0.6f, Vector3.up, ownerColor, GameSettings.ReducedMotion ? 4 : 10);
            StartWave(ownerColor, true);
        }
        else if (shownOwner >= 0 && owner < 0) StartWave(Manager.TeamColors[shownOwner], false);
        shownOwner = owner;
        DrawWave();
        float flash = 1f - Mathf.Clamp01((Time.time - capturedAt) / CaptureFlashTime);
        flash *= flash;
        Color leaning = DisplayedProgress >= 0f ? Manager.TeamColors[0] : Manager.TeamColors[1];
        float share = Mathf.Clamp01(Mathf.Abs(DisplayedProgress) / DominationRules.FullCapture);
        bool settled = owner >= 0 && share >= 0.999f;
        float time = Time.time;

        // Contested: the ring flickers between the two teams' colours
        Color ringColor = ownerColor;
        if (presence == 2) ringColor = Color.Lerp(Manager.TeamColors[0], Manager.TeamColors[1], GameSettings.ReducedMotion ? 0.5f : 0.5f + 0.5f * Mathf.Sin(time * 10f));
        Paint(ring, ringColor, (presence >= 0 ? 2.2f : 1.5f) + 6f * flash);
        ring.widthMultiplier = 1f + 1.5f * flash;
        for (int i = 0; i < sectors.Length; i++)
            Paint(sectors[i], presence == 2 ? Manager.TeamColors[i % 2] : ringColor, 0.7f + 1.5f * flash);

        // The capture arc: from the top, clockwise, as far as the capture has gone (gone once it's owned)
        float arcShare = settled ? 0f : share;
        DrawArc(arcShare);
        if (arc.positionCount > 0) Paint(arc, leaning, 2.4f + 0.6f * Mathf.Sin(time * 6f));

        Color poolColor = settled ? ownerColor : Color.Lerp(ownerColor, leaning, share * 0.6f);
        poolColor.a = 0.16f + (presence >= 0 ? 0.08f : 0f);
        // No emission: it isn't faded by the round falloff, so it would light up the whole square quad
        Paint(pool, poolColor, 0f);

        // The column: the owner's colour, stronger while someone stands in it
        pillar.SetColor(new Color(ownerColor.r, ownerColor.g, ownerColor.b, owner >= 0 ? 0.6f : 0.4f), (presence >= 0 ? 1.3f : 1f) + 2.5f * flash);
        pillar.Surge(GameSettings.ReducedMotion ? 1f : (Time.time - capturedAt) / CaptureFlashTime);
        glow.intensity = 1.2f + 4f * flash;
        letter.color = ownerColor;
        glow.color = settled || share < 0.01f ? ownerColor : Color.Lerp(ownerColor, leaning, 0.5f);

        UpdateHum(presence, owner, share);
    }

    private void StartWave(Color color, bool outwards)
    {
        if (GameSettings.ReducedMotion) return;
        waveColor = color;
        waveOut = outwards;
        waveAt = Time.time;
    }

    // The wave over the floor: out past the ring and thinning away, or from the ring in to the middle
    private void DrawWave()
    {
        float t = (Time.time - waveAt) / (waveOut ? WaveOutTime : WaveInTime);
        wave.enabled = t < 1f;
        if (!wave.enabled) return;
        float eased = 1f - (1f - t) * (1f - t);
        float r = waveOut ? Mathf.Lerp(radius, radius * WaveReach, eased) : Mathf.Lerp(radius, 0.3f, eased);
        for (int i = 0; i < RingSegments; i++)
        {
            float angle = i * (2f * Mathf.PI / RingSegments);
            wave.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * r);
        }
        wave.startWidth = wave.endWidth = (waveOut ? WaveWidth : WaveWidth * 0.6f) * (1f - t);
        Paint(wave, new Color(waveColor.r, waveColor.g, waveColor.b, 1f - t), (waveOut ? 5f : 2.5f) * (1f - t));
    }

    // Taken (someone on it who doesn't fully own it yet), contested, or quiet
    private void UpdateHum(int presence, int owner, float share)
    {
        bool contested = presence == 2;
        bool capturing = presence >= 0 && presence < 2 && !(presence == owner && share >= 0.999f);
        if (hum == null)
        {
            if (!contested && !capturing) return;
            hum = GameSfx.NewLoop(gameObject, GameSfx.CaptureLoop, 30f);
        }
        AudioClip wanted = contested ? GameSfx.ContestedLoop : GameSfx.CaptureLoop;
        if ((contested || capturing) && hum.clip != wanted)
        {
            hum.clip = wanted;
            hum.Play();
        }
        humLevel = Mathf.MoveTowards(humLevel, contested || capturing ? 1f : 0f, Time.deltaTime * 3f);
        if (humLevel <= 0f)
        {
            if (hum.isPlaying) hum.Stop();
            return;
        }
        if (!hum.isPlaying) hum.Play();
        hum.volume = (contested ? ContestedHumVolume : CaptureHumVolume) * humLevel;
        hum.pitch = contested ? 1f : Mathf.Lerp(0.8f, 1.35f, share);
    }

    private void DrawArc(float share)
    {
        int segments = Mathf.Clamp(Mathf.CeilToInt(share * RingSegments), 0, RingSegments);
        if (segments == arcShown) return;
        arcShown = segments;
        float r = Mathf.Max(0.3f, radius - 0.22f);
        arc.loop = segments >= RingSegments;
        arc.positionCount = segments == 0 ? 0 : arc.loop ? RingSegments : segments + 1;
        for (int i = 0; i < arc.positionCount; i++)
        {
            float angle = Mathf.PI / 2f - i * (2f * Mathf.PI / RingSegments);
            arc.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * r);
        }
    }

    private void Paint(Renderer target, Color color, float emission)
    {
        target.GetPropertyBlock(block);
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", color * emission);
        target.SetPropertyBlock(block);
    }

    private void LateUpdate()
    {
        Camera cam = Manager.ViewCamera;
        if (cam == null || letter == null) return;
        Vector3 away = letter.transform.position - cam.transform.position;
        away.y = 0f;
        pillar.SetFade(Mathf.Lerp(PillarNearest, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(PillarClear, PillarWhole, away.magnitude))));
        if (away.sqrMagnitude > 0.01f) letter.transform.rotation = Quaternion.LookRotation(away);
    }
}
