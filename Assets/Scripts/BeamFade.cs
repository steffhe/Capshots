using UnityEngine;

// Thins out and fades a laser beam, then puts it away (see ShotEffects)
public class BeamFade : MonoBehaviour
{
    private void OnDestroy() => ReplayEffectRegistry.Unregister(this);
    private void Awake() => ReplayEffectRegistry.Register(this);
    private LineRenderer beam;
    private float width, duration, age;
    private MaterialPropertyBlock block;
    private Color color;
    private Vector3 start, end;
    private GunSatelliteLayout.Form form;
    private static int cameraFrame = -1;
    private static Camera mainCamera;
    private static readonly AnimationCurve PistolProfile = Curve(0.16f, 0.90f, 1f, 0.30f);
    private static readonly AnimationCurve RotaryProfile = Curve(0.10f, 0.58f, 1f, 0.16f);
    private static readonly AnimationCurve PelletProfile = Curve(0.64f, 0.80f, 0.48f, 0.10f);
    private static readonly AnimationCurve RailProfile = Curve(0.62f, 0.94f, 0.94f, 0.66f);
    // World tracers contain only two vertices. The end widths must therefore carry the
    // visible shape; interior curve keys alone cannot make the beam wider in the middle.
    private static readonly AnimationCurve RibbonPistol = AnimationCurve.Linear(0f, 0.58f, 1f, 0.85f);
    private static readonly AnimationCurve RibbonRotary = AnimationCurve.Linear(0f, 0.36f, 1f, 0.66f);
    private static readonly AnimationCurve RibbonPellet = AnimationCurve.Linear(0f, 0.70f, 1f, 0.25f);
    private static readonly AnimationCurve RibbonRail = AnimationCurve.Linear(0f, 0.96f, 1f, 0.86f);

    private static AnimationCurve Curve(float a, float b, float c, float d) =>
        new AnimationCurve(new Keyframe(0f, a), new Keyframe(0.22f, b), new Keyframe(0.78f, c), new Keyframe(1f, d));

    // The beam's line, for beams that come from ShotEffects
    public LineRenderer Line
    {
        get
        {
            if (beam == null) beam = GetComponent<LineRenderer>();
            return beam;
        }
    }

    public void Begin(LineRenderer line, float startWidth, float seconds, GunSatelliteLayout.Form shotForm = GunSatelliteLayout.Form.Tight, bool softRibbon = false)
    {
        beam = line;
        width = startWidth;
        duration = Mathf.Max(0.01f, seconds);
        age = 0f;
        form = shotForm;
        start = beam.GetPosition(0);
        end = beam.GetPosition(1);
        beam.widthCurve = softRibbon
            ? (form == GunSatelliteLayout.Form.Orbit ? RibbonRotary : form == GunSatelliteLayout.Form.Fan ? RibbonPellet :
                form == GunSatelliteLayout.Form.Rail ? RibbonRail : RibbonPistol)
            : (form == GunSatelliteLayout.Form.Orbit ? RotaryProfile : form == GunSatelliteLayout.Form.Fan ? PelletProfile :
                form == GunSatelliteLayout.Form.Rail ? RailProfile : PistolProfile);
        if (block == null) block = new MaterialPropertyBlock();
        beam.GetPropertyBlock(block);
        color = block.GetColor("_BaseColor");
        SampleAge(0f);
        enabled = true;
    }

    void Update()
    {
        if (beam == null) { Destroy(gameObject); return; }

        age += Time.deltaTime;
        if (SampleAge(age)) ShotEffects.Release(this);
    }

    // Replays sample the same curve using clip time, including slow motion and skipped frames.
    internal bool SampleAge(float seconds)
    {
        float t = Mathf.Clamp01(seconds / duration);
        // Share the camera lookup across all active tracers in the same frame.
        if (cameraFrame != Time.frameCount)
        {
            cameraFrame = Time.frameCount;
            mainCamera = Manager.ViewCamera;
        }
        Camera cam = mainCamera;
        // How close the beam passes the camera, for beams that cross in front of or beside it; one that
        // starts ahead of the camera (your own shot, or one flying away) never covers the view.
        // Close beams are what hide a target, so they thin out, turn see-through and clear sooner; far
        // ones are drawn a little thicker so they still read as the distance shrinks them.
        float near = 1f, far = 0f;
        if (cam != null)
        {
            Vector3 ray = end - start;
            float along = ray.sqrMagnitude > 0.0001f ? Vector3.Dot(cam.transform.position - start, ray) / ray.sqrMagnitude : 0f;
            float distance = Vector3.Distance(cam.transform.position, start + ray * Mathf.Clamp01(along));
            if (along > 0f) near = Mathf.InverseLerp(0.3f, 5f, distance);
            far = Mathf.InverseLerp(8f, 40f, distance);
        }
        // Holds a readable core early, then fades towards the end (sooner when close to the camera).
        float faded = Mathf.Min(1f, t * Mathf.Lerp(1.7f, 1f, near));
        float left = 1f - faded * faded;
        // The first frame always shows the exact ray. Later frames retract the tail, never
        // move the impact point or suggest a projectile has hit something else.
        beam.SetPosition(0, Vector3.LerpUnclamped(start, end, GunSatelliteLayout.TracerRetraction(form, t)));
        beam.widthMultiplier = width * GunSatelliteLayout.TracerWidth(form, t) * Mathf.Lerp(0.5f, 1f, near) * Mathf.Lerp(1f, 1.3f, far);
        Color c = color;
        // A laser viewed almost edge-on can cover a large wedge of the near plane.
        // Only soften its opacity, never change the recorded ray or impact.
        c.a *= left * Mathf.Lerp(0.2f, 1f, near);
        block.SetColor("_BaseColor", c);
        block.SetColor("_Color", c);
        beam.SetPropertyBlock(block);

        return t >= 1f;
    }
}
