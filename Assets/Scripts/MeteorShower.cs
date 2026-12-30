using UnityEngine;
using UnityEngine.SceneManagement;

// A meteor shower over Lunar Outpost near the end of a match (MatchMoment): streaks across the black sky,
// thickening as time runs out, some of them striking the plains far outside the station with a flash and a
// plume of dust. Silent: there is no air. Seeded, so everyone sees the same ones. One dynamic mesh and
// one set of soft sprites; cosmetic and local. Built by MapLook.
public sealed class MeteorShower : MatchMoment
{
    private const int Count = 96, Seed = 7707;
    private const float Showing = 50f, Sky = 520f, Tail = 0.5f;

    private struct Meteor
    {
        public float start, time, width;
        public Vector3 from, to;
        public bool strikes;
    }

    private Meteor[] meteors;
    private readonly Vector3[] vertices = new Vector3[Count * 4];
    private readonly Color[] colors = new Color[Count * 4];
    private Mesh mesh;
    private MeshRenderer drawn;
    private Material material;
    private SoftSprites dust;
    private float last;

    protected override float Length => Showing + 8f;

    public static void Build(Scene scene)
    {
        Shader shader = Resources.Load<Shader>("WorldRibbon");
        if (shader == null) return;
        var go = new GameObject("Meteor Shower", typeof(MeshFilter), typeof(MeshRenderer));
        SceneManager.MoveGameObjectToScene(go, scene);
        var shower = go.AddComponent<MeteorShower>();
        shower.material = new Material(shader) { name = "Meteors" };
        shower.Plan();
        shower.mesh = new Mesh { name = "Meteors" };
        shower.mesh.MarkDynamic();
        var uvs = new Vector2[Count * 4];
        var triangles = new int[Count * 6];
        for (int i = 0; i < Count; i++)
        {
            int v = i * 4, n = i * 6;
            uvs[v + 1] = uvs[v + 3] = Vector2.up;
            triangles[n] = v; triangles[n + 1] = v + 1; triangles[n + 2] = v + 2;
            triangles[n + 3] = v + 2; triangles[n + 4] = v + 1; triangles[n + 5] = v + 3;
        }
        shower.mesh.vertices = shower.vertices;
        shower.mesh.uv = uvs;
        shower.mesh.triangles = triangles;
        shower.mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000f);
        go.GetComponent<MeshFilter>().sharedMesh = shower.mesh;
        shower.drawn = go.GetComponent<MeshRenderer>();
        shower.drawn.sharedMaterial = shower.material;
        shower.drawn.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        shower.drawn.enabled = false;
    }

    // All heading the same way, in view from every side of the station
    private void Plan()
    {
        var random = new System.Random(Seed);
        float Range(float a, float b) => a + (float)random.NextDouble() * (b - a);
        Vector3 heading = new Vector3(0.62f, -0.52f, 0.38f).normalized;
        meteors = new Meteor[Count];
        for (int i = 0; i < Count; i++)
        {
            float bearing = (i * 137.5f + Range(-20f, 20f)) * Mathf.Deg2Rad;
            var way = new Vector3(Mathf.Cos(bearing), 0f, Mathf.Sin(bearing));
            Vector3 along = (heading + new Vector3(Range(-0.08f, 0.08f), Range(-0.08f, 0.08f), Range(-0.08f, 0.08f))).normalized;
            Meteor m = new Meteor
            {
                // More and more of them
                start = Showing * Mathf.Pow((i + 0.5f) / Count, 0.72f),
                time = Range(1.3f, 2.1f),
                width = Range(1.8f, 3.2f),
                strikes = i % 5 == 1,
            };
            if (m.strikes)
            {
                m.to = way * Range(300f, 400f) + Vector3.up * 3f;
                m.from = m.to - along * 330f;
                m.width *= 1.3f;
            }
            else
            {
                m.from = Quaternion.AngleAxis(Range(16f, 48f), Vector3.Cross(way, Vector3.up)) * way * Sky;
                m.to = m.from + along * Range(200f, 340f);
            }
            meteors[i] = m;
        }
    }

    protected override void Show(float at, float dt)
    {
        if (dust == null) dust = new SoftSprites(transform);
        if (dt == 0f) last = at;
        bool calm = GameSettings.ReducedMotion, any = false;
        for (int i = 0; i < Count; i++)
        {
            Meteor m = meteors[i];
            int v = i * 4;
            float t = (at - m.start) / m.time;
            // With Reduced Motion, half of them
            if (t <= 0f || t >= 1f + Tail || (calm && i % 2 == 0))
            {
                vertices[v] = vertices[v + 1] = vertices[v + 2] = vertices[v + 3] = Vector3.zero;
                continue;
            }
            any = true;
            Vector3 head = Vector3.Lerp(m.from, m.to, t), tail = Vector3.Lerp(m.from, m.to, t - Tail);
            Vector3 side = Vector3.Cross(m.to - m.from, head).normalized * (m.width * 0.5f);
            // In the sky they flare up and die away; the ones that strike keep burning to the ground
            float bright = m.strikes ? Mathf.Clamp01(t * 5f) : Mathf.Clamp01(t * 5f) * Mathf.Clamp01((1f + Tail - t) * 1.6f);
            vertices[v] = tail - side * 0.1f; vertices[v + 1] = tail + side * 0.1f;
            vertices[v + 2] = head - side; vertices[v + 3] = head + side;
            colors[v] = colors[v + 1] = new Color(1f, 0.62f, 0.30f, 0f);
            colors[v + 2] = colors[v + 3] = new Color(1f, 0.93f, 0.80f, bright);
        }
        for (int i = 0; i < Count; i++)
        {
            Meteor m = meteors[i];
            float strike = m.start + m.time;
            if (!m.strikes || strike <= last || strike > at || (calm && i % 2 == 0)) continue;
            dust.Add(SoftSprites.Kind.Glow, m.to, Vector3.zero, Vector3.zero, 22f, 60f, 1.1f, new Color(1f, 0.82f, 0.58f), calm ? 0.5f : 1.6f);
            for (int p = 0; p < 5; p++)
                dust.Add(SoftSprites.Kind.Puff, m.to, Vector3.zero, new Vector3((p - 2) * 24f, 45f + p % 2 * 60f, (p % 3 - 1) * 24f),
                    9f, 24f + p * 3f, 6.5f, new Color(0.62f, 0.61f, 0.60f), 0.8f);
        }
        last = at;
        if (drawn.enabled != any) drawn.enabled = any;
        if (any)
        {
            mesh.vertices = vertices;
            mesh.colors = colors;
        }
        dust.Step(dt);
    }

    protected override void Clear()
    {
        drawn.enabled = false;
        dust?.Step(100f);
    }

    private void OnDestroy()
    {
        dust?.Release();
        if (mesh != null) Destroy(mesh);
        if (material != null) Destroy(material);
    }
}
