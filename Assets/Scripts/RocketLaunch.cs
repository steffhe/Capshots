using UnityEngine;

// The launch complex's rocket taking off near the end of a match (MatchMoment), on Test Site 07 and
// Downtown: the gantry's arms swing back, the engines light, and it climbs away from the arena on a
// column of smoke with a low rumble. The pad stays empty until the next match. Made by LaunchSite, which
// hands over the rocket and the arms. Cosmetic and local.
public sealed class RocketLaunch : MatchMoment
{
    private const float Ignition = 1.5f, Liftoff = 4f, Gone = 27f;
    // Half the climb's acceleration (m/s2), and the quiet peak of the rumble (set without listening)
    private const float Climb = 1.3f, RumbleVolume = 0.1f;
    private const float TrailEvery = 0.2f, CloudEvery = 0.15f;
    // Lit and shaded puffs take turns, so the smoke has form against the pale sky
    private static readonly Color Smoke = new Color(0.96f, 0.95f, 0.94f), Shaded = new Color(0.66f, 0.66f, 0.68f), WarmSmoke = new Color(1f, 0.80f, 0.58f);

    private Transform rocket, arms, flame;
    private Vector3 pad, away, trench;
    private Quaternion rocketRest, armsRest;
    private Mesh flameMesh;
    private Material flameMaterial;
    private SoftSprites smoke;
    private AudioSource rumble;
    private float nextCloud, nextTrail;
    private int puffs;

    protected override float Length => Gone + 15f;

    // pad: the middle of the pad; trench: the way the flame trench runs; engines: their height above the pad
    public static void Create(Transform site, Transform rocket, Transform arms, Vector3 pad, Vector3 trench, float engines)
    {
        var launch = site.gameObject.AddComponent<RocketLaunch>();
        launch.rocket = rocket;
        launch.arms = arms;
        launch.pad = pad;
        launch.trench = trench;
        launch.away = new Vector3(pad.x, 0f, pad.z).normalized;
        launch.rocketRest = rocket.rotation;
        launch.armsRest = arms.rotation;
        launch.BuildFlame(engines);
    }

    // Soft discs in a tapering row under the engines, and a wide faint glow round them
    private void BuildFlame(float engines)
    {
        Material shared = SoftSprites.SharedMaterial();
        if (shared == null) return;
        const int discs = 11;
        var vertices = new Vector3[discs * 4];
        var uvs = new Vector3[vertices.Length];
        var colors = new Color[vertices.Length];
        var triangles = new int[discs * 6];
        for (int i = 0; i < discs; i++)
        {
            bool glow = i == discs - 1;
            float t = i / (discs - 2f);
            float size = glow ? 20f : Mathf.Lerp(6.5f, 3f, t);
            // Partly covering, or the bright sky behind would wash the colour out
            Color c = glow ? new Color(0.45f, 0.17f, 0.04f, 0.12f)
                : Color.Lerp(new Color(2.2f, 1.6f, 0.8f, 0.9f), new Color(1.1f, 0.30f, 0.04f, 0.6f), t);
            for (int corner = 0; corner < 4; corner++)
            {
                int v = i * 4 + corner;
                vertices[v] = Vector3.up * (engines - 1f - (glow ? 5f : t * 30f));
                uvs[v] = new Vector3(corner == 0 || corner == 3 ? -1f : 1f, corner < 2 ? -1f : 1f, size);
                colors[v] = c;
            }
            int n = i * 6, first = i * 4;
            triangles[n] = first; triangles[n + 1] = first + 1; triangles[n + 2] = first + 2;
            triangles[n + 3] = first; triangles[n + 4] = first + 2; triangles[n + 5] = first + 3;
        }
        flameMesh = new Mesh { name = "Rocket Flame", vertices = vertices, colors = colors, triangles = triangles };
        flameMesh.SetUVs(0, uvs);
        flameMesh.bounds = new Bounds(Vector3.up * (engines - 10f), Vector3.one * 60f);
        flameMaterial = new Material(shared) { name = "Rocket Flame" };
        flame = new GameObject("Rocket Flame", typeof(MeshFilter), typeof(MeshRenderer)).transform;
        flame.SetParent(rocket, false);
        flame.GetComponent<MeshFilter>().sharedMesh = flameMesh;
        MeshRenderer renderer = flame.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = flameMaterial;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        flame.gameObject.SetActive(false);
    }

    protected override void Show(float at, float dt)
    {
        if (smoke == null) smoke = new SoftSprites(transform);
        // Joined part-way: smoke from here on only
        if (dt == 0f) nextCloud = nextTrail = at;

        arms.rotation = Quaternion.AngleAxis(Mathf.SmoothStep(0f, 80f, at / 3f), Vector3.up) * armsRest;

        float t = Mathf.Max(0f, at - Liftoff), over = Mathf.Max(0f, t - 7f);
        Vector3 lean = Vector3.Cross(Vector3.up, away);
        rocket.SetPositionAndRotation(pad + Vector3.up * (Climb * t * t) + away * (0.16f * over * over),
            Quaternion.AngleAxis(Mathf.Min(over * 1.1f, 16f), lean) * rocketRest);
        bool flying = at < Gone;
        if (rocket.gameObject.activeSelf != flying) rocket.gameObject.SetActive(flying);

        float thrust = Mathf.Clamp01((at - Ignition) / 1.8f) * Mathf.Clamp01((Gone - at) / 4f);
        if (flame != null)
        {
            if (flame.gameObject.activeSelf != thrust > 0f) flame.gameObject.SetActive(thrust > 0f);
            float flicker = GameSettings.ReducedMotion ? 1f : 0.93f + 0.07f * Mathf.Sin(at * 47f) * Mathf.Sin(at * 31f);
            flameMaterial.SetVector("_Tint", Vector4.one * (thrust * flicker));
        }

        // Clouds rolling out of the trench and round the pad, then the trail
        for (; nextCloud < at && at < 9f; nextCloud += CloudEvery)
        {
            if (nextCloud < Ignition) continue;
            puffs++;
            bool down = puffs % 3 != 0;
            float turn = puffs * 2.4f;
            Vector3 way = down ? trench * (puffs % 2 == 0 ? 1f : 0.7f) : new Vector3(Mathf.Cos(turn), 0f, Mathf.Sin(turn)) * 0.8f;
            Vector3 from = pad + Vector3.up * 3f + way * (down ? 8f + puffs % 5 * 5f : 7f);
            smoke.Add(SoftSprites.Kind.Puff, from, Vector3.zero, way * 42f + Vector3.up * (6f + puffs % 4 * 5f), 8f, 24f + puffs % 3 * 5f, 13f,
                Color.Lerp(WarmSmoke, puffs % 2 == 0 ? Smoke : Shaded, Mathf.Clamp01((at - 3f) / 3f)), 0.9f);
        }
        for (; nextTrail < at && at < Gone - 2f; nextTrail += TrailEvery)
        {
            if (nextTrail < Liftoff) continue;
            puffs++;
            smoke.Add(SoftSprites.Kind.Puff, rocket.TransformPoint(Vector3.down * 26f), Vector3.zero,
                new Vector3(Mathf.Sin(puffs * 1.7f), -2f, Mathf.Cos(puffs * 2.3f)) * 4f, 6f, 15f + puffs % 3 * 4f, 15f, puffs % 3 == 0 ? Shaded : Smoke, 1f);
        }
        smoke.Step(dt);

        // The sound comes from the rocket's side, half a second behind it
        float loud = Mathf.Clamp01((at - Ignition - 0.5f) / 3f) * Mathf.Clamp01((Gone + 1f - at) / 16f);
        if (rumble == null && loud > 0f)
        {
            rumble = GameSfx.NewLoop(gameObject, GameSfx.RocketRumble, 5000f);
            rumble.spatialBlend = 0.6f;
            rumble.rolloffMode = AudioRolloffMode.Linear;
            rumble.minDistance = 4000f;
            rumble.Play();
        }
        if (rumble != null)
        {
            rumble.volume = loud * RumbleVolume;
            if (at > Gone + 1f && rumble.isPlaying) rumble.Stop();
            else if (loud > 0f && !rumble.isPlaying) rumble.Play();
        }
    }

    protected override void Clear()
    {
        rocket.SetPositionAndRotation(pad, rocketRest);
        rocket.gameObject.SetActive(true);
        arms.rotation = armsRest;
        if (flame != null) flame.gameObject.SetActive(false);
        if (rumble != null) rumble.Stop();
        smoke?.Step(100f);
    }

    private void OnDestroy()
    {
        smoke?.Release();
        if (flameMesh != null) Destroy(flameMesh);
        if (flameMaterial != null) Destroy(flameMaterial);
    }
}
