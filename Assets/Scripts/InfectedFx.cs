// Outbreak's infected attack and power effects, local and cosmetic on every peer. Markings are flat quads
// in the Infected Fx shader (Resources/InfectedFx.shader): danger zones that fill as an attack charges,
// a bolt's target, and the spinning sigils of Corruptor shields, elites and a Latcher's pin; InfectedDrone
// owns those, one or two per infected. The one-off strikes are pooled here: a shock ring rolling out of a
// slam, a Sentinel or boss bolt streaking to its target and splashing, a claw swipe for melee and lunges,
// a streak along a Phasing elite's blink, and a Spitter's acid pool for as long as it burns. Strikes are
// driven by InfectedDrone's unreliable cosmetic RPC (or its own Render), never by the simulation, and
// capped at MaxActive so a crowd can't pile them up (acid pools are always drawn: they hurt).
using System.Collections.Generic;
using UnityEngine;

public class InfectedFx : MonoBehaviour
{
    public const float Danger = 0f, Target = 1f, Shock = 2f, Sigil = 3f;
    private enum Strike { Shock, Bolt, Swipe, Streak, Pool }

    private const int MaxActive = 10, MaxIdle = 8, SwipePoints = 7;
    private static Material material;
    private static bool looked;
    private static Mesh quad;
    private static MaterialPropertyBlock block;
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int ParamsId = Shader.PropertyToID("_Params");
    private static readonly int MotionId = Shader.PropertyToID("_InfectedFxMotion");
    private static float shownMotion = -1f;
    private static readonly Stack<InfectedFx> idle = new Stack<InfectedFx>();
    private static int active;
    private static readonly AnimationCurve Even = AnimationCurve.Constant(0f, 1f, 1f);
    // A swipe tapers to a point behind its leading edge
    private static readonly AnimationCurve Taper = AnimationCurve.EaseInOut(0f, 0.15f, 1f, 1f);

    private Renderer ring;
    private LineRenderer line;
    private Strike strike;
    private Vector3 from, to, side;
    private Color color;
    private float radius, width, age, travel, duration;

    internal static Material SharedMaterial()
    {
        if (looked) return material;
        looked = true;
        Shader shader = Resources.Load<Shader>("InfectedFx");
        if (shader == null)
        {
            Debug.LogError("Outbreak: InfectedFx shader is missing; infected markings won't draw.");
            return null;
        }
        material = new Material(shader) { name = "Infected Fx" };
        return material;
    }

    private static Mesh Quad()
    {
        if (quad != null) return quad;
        quad = new Mesh { name = "Infected Fx Quad" };
        quad.vertices = new[] { new Vector3(-1f, 0f, -1f), new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, 1f), new Vector3(1f, 0f, -1f) };
        quad.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        quad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        quad.bounds = new Bounds(Vector3.zero, new Vector3(2f, 0.1f, 2f));
        return quad;
    }

    // A flat marking quad (hidden until placed), or null when the shader is missing
    internal static Renderer CreateMarking(Transform parent, string name)
    {
        if (SharedMaterial() == null) return null;
        GameObject go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = Layers.RemotePlayer };
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = Quad();
        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        renderer.enabled = false;
        return renderer;
    }

    // How fast markings pulse, spin and flicker: slowed right down by Reduced Motion
    internal static float Motion => GameSettings.ReducedMotion ? 0.25f : 1f;

    // Lays a marking flat on the floor at center (world space), radius metres from its middle to its edge
    internal static void Place(Renderer marking, Vector3 center, float radius, Color color, float style, float progress, float alpha = 1f, float seed = 0f)
    {
        Transform t = marking.transform;
        t.SetPositionAndRotation(center, Quaternion.identity);
        Vector3 parent = t.parent != null ? t.parent.lossyScale : Vector3.one;
        t.localScale = new Vector3(radius / Mathf.Max(0.01f, parent.x), 1f, radius / Mathf.Max(0.01f, parent.z));
        if (block == null) block = new MaterialPropertyBlock();
        float motion = Motion;
        if (motion != shownMotion)
        {
            shownMotion = motion;
            Shader.SetGlobalFloat(MotionId, motion);
        }
        // Brightness rides on the (HDR) rgb; alpha is the coverage, given by alpha
        color.a = 1f;
        block.SetColor(ColorId, color);
        block.SetVector(ParamsId, new Vector4(progress, style, seed, alpha));
        marking.SetPropertyBlock(block);
        if (!marking.enabled) marking.enabled = true;
    }

    // A ring rolling out over the floor from a slam, blast or landing
    internal static void ShockRing(Vector3 center, float radius, Color color, float seconds = 0.4f)
    {
        InfectedFx fx = Take();
        if (fx == null) return;
        fx.Begin(Strike.Shock, center, center, color, radius, 0f, seconds, 0f);
    }

    // A bolt streaking from a muzzle to where it lands, then splashing a ring of splash radius there
    internal static void Bolt(Vector3 muzzle, Vector3 landing, float splash, Color color, float width = 0.16f)
    {
        InfectedFx fx = Take();
        if (fx == null) return;
        float travel = Mathf.Clamp(Vector3.Distance(muzzle, landing) / 70f, 0.05f, 0.22f);
        fx.Begin(Strike.Bolt, muzzle, landing, color, splash, width, travel + 0.32f, travel);
    }

    // A claw swipe across the front of a melee or lunge at reach metres, from the attacker's facing
    internal static void Swipe(Vector3 origin, Vector3 forward, float reach, Color color)
    {
        InfectedFx fx = Take();
        if (fx == null) return;
        forward = Vector3.ProjectOnPlane(forward, Vector3.up);
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        fx.Begin(Strike.Swipe, origin, origin + forward.normalized * reach, color, reach, 0.22f, 0.26f, 0.09f);
    }

    // A fading streak along a blink or a dash, from one point to another
    internal static void Streak(Vector3 start, Vector3 end, Color color)
    {
        InfectedFx fx = Take();
        if (fx == null) return;
        fx.Begin(Strike.Streak, start, end, color, 0f, 0.5f, 0.3f, 0f);
    }

    // A Spitter's acid pool: spreads out, bubbles for seconds, then dries up
    internal static void Pool(Vector3 center, float radius, Color color, float seconds)
    {
        InfectedFx fx = Take(true);
        if (fx == null) return;
        fx.Begin(Strike.Pool, center, center, color, radius, 0f, seconds, 0f);
    }

    private static InfectedFx Take(bool always = false)
    {
        if ((!always && active >= MaxActive) || SharedMaterial() == null) return null;
        InfectedFx fx = null;
        while (fx == null && idle.Count > 0) fx = idle.Pop();
        if (fx == null)
        {
            fx = new GameObject("Infected Strike").AddComponent<InfectedFx>();
            fx.ring = CreateMarking(fx.transform, "Ring");
            fx.line = new GameObject("Streak", typeof(LineRenderer)) { layer = Layers.RemotePlayer }.GetComponent<LineRenderer>();
            fx.line.transform.SetParent(fx.transform, false);
            fx.line.sharedMaterial = HoverVisuals.RibbonMaterial();
            fx.line.useWorldSpace = true;
            fx.line.alignment = LineAlignment.View;
            fx.line.numCapVertices = 2;
            fx.line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            fx.line.receiveShadows = false;
        }
        active++;
        fx.gameObject.SetActive(true);
        return fx;
    }

    private void Begin(Strike kind, Vector3 start, Vector3 end, Color c, float size, float lineWidth, float seconds, float travelSeconds)
    {
        strike = kind;
        from = start;
        to = end;
        color = c;
        radius = size;
        width = lineWidth;
        duration = seconds;
        travel = travelSeconds;
        age = 0f;
        side = Vector3.Cross(Vector3.up, Vector3.ProjectOnPlane(end - start, Vector3.up).normalized);
        if (ring != null) ring.enabled = false;
        line.enabled = kind != Strike.Shock && kind != Strike.Pool;
        line.positionCount = kind == Strike.Swipe ? SwipePoints : 2;
        line.widthCurve = kind == Strike.Swipe ? Taper : Even;
        Tick();
    }

    private void Update()
    {
        age += Time.deltaTime;
        if (age >= duration)
        {
            active--;
            gameObject.SetActive(false);
            if (idle.Count < MaxIdle) idle.Push(this);
            else Destroy(gameObject);
            return;
        }
        Tick();
    }

    private void Tick()
    {
        Color hot = Color.Lerp(color, Color.white, 0.55f);
        switch (strike)
        {
            case Strike.Shock:
            {
                float f = age / duration;
                // Fast out, easing to a stop as it fades
                float eased = 1f - (1f - f) * (1f - f);
                Place(ring, from + Vector3.up * 0.07f, radius, color * 2f, Shock, Mathf.Lerp(0.15f, 1f, eased), 1f - f * f);
                break;
            }
            case Strike.Bolt:
            {
                float head = Mathf.Clamp01(age / travel), tail = Mathf.Clamp01((age - travel * 0.5f) / travel);
                bool flying = tail < 1f;
                line.enabled = flying;
                if (flying)
                {
                    line.widthMultiplier = width;
                    line.SetPosition(0, Vector3.Lerp(from, to, tail));
                    line.SetPosition(1, Vector3.Lerp(from, to, head));
                    line.startColor = new Color(color.r, color.g, color.b, 0.35f);
                    line.endColor = new Color(hot.r, hot.g, hot.b, 1f);
                }
                if (age >= travel)
                {
                    float f = Mathf.Clamp01((age - travel) / (duration - travel));
                    Place(ring, to + Vector3.up * 0.07f, radius * 1.15f, color * 2.2f, Shock, Mathf.Lerp(0.2f, 1f, 1f - (1f - f) * (1f - f)), 1f - f);
                }
                break;
            }
            case Strike.Swipe:
            {
                // Sweeps across in travel, then fades; a shallow arc bowed towards the target
                float sweep = Mathf.Clamp01(age / travel), fade = 1f - Mathf.Clamp01((age - travel) / (duration - travel));
                Vector3 forward = to - from;
                Vector3 centre = from + Vector3.up * 1.05f;
                for (int i = 0; i < SwipePoints; i++)
                {
                    float s = Mathf.Lerp(-1f, -1f + 2f * sweep, i / (float)(SwipePoints - 1));
                    Vector3 point = centre + forward * (0.75f + 0.25f * (1f - s * s)) + side * s * radius * 0.6f + Vector3.up * (s * 0.35f);
                    line.SetPosition(i, point);
                }
                line.widthMultiplier = width;
                line.startColor = new Color(color.r, color.g, color.b, 0f);
                line.endColor = new Color(hot.r, hot.g, hot.b, fade);
                break;
            }
            case Strike.Pool:
            {
                float spread = Mathf.Clamp01(age / 0.35f), dry = Mathf.Clamp01((duration - age) / 0.8f);
                float bubble = 0.8f + 0.12f * Mathf.Sin(age * 5f * Motion);
                Place(ring, from + Vector3.up * 0.05f, radius * Mathf.Lerp(0.4f, 1f, spread), color * 1.6f, Danger, bubble, 0.85f * dry, 3f);
                break;
            }
            case Strike.Streak:
            {
                float f = age / duration;
                line.widthMultiplier = width * (1f - f);
                line.SetPosition(0, from + Vector3.up);
                line.SetPosition(1, to + Vector3.up);
                line.startColor = new Color(color.r, color.g, color.b, 0.15f * (1f - f));
                line.endColor = new Color(hot.r, hot.g, hot.b, 0.8f * (1f - f));
                break;
            }
        }
    }

    private void OnDestroy()
    {
        if (gameObject.activeSelf) active--;
    }
}
