using UnityEngine;

// A drone warping in (spawning) or out (leaving the match, or a bot making way): a column of light in the
// player's colour shoots up from the floor and fades, with a flash of light and a few sparks. Arriving,
// the column narrows as it fades; leaving, it collapses back into the floor. Made by Player (Spawned,
// Despawned) on every client; local visuals only, nothing networked. Its own object, so it outlives the
// body that made it. At most MaxLights of them light the scene at once (everyone warps in together at
// the start of a match, and extra lights are costly in the browser's forward renderer).
public class WarpFlash : MonoBehaviour
{
    private const float Duration = 0.75f, Height = 3.2f, Radius = 0.35f;

    private BeaconPillar pillar;
    private Light flash;
    private Color color;
    private bool arriving;
    private float age;
    private const int MaxLights = 2;
    private static int lights;
    private bool ownsLight;
    private static readonly System.Collections.Generic.Stack<WarpFlash> idle = new System.Collections.Generic.Stack<WarpFlash>();
    private const int MaxIdle = 12;

    private static WarpFlash Create()
    {
        WarpFlash warp = new GameObject("Warp Flash").AddComponent<WarpFlash>();
        warp.gameObject.SetActive(false);
        warp.pillar = BeaconPillar.Create(warp.transform, Vector3.zero, Height, Radius, Color.clear, 0f);
        warp.flash = warp.gameObject.AddComponent<Light>();
        warp.flash.type = LightType.Point;
        warp.flash.range = 5f;
        warp.flash.shadows = LightShadows.None;
        warp.flash.enabled = false;
        return warp;
    }

    internal static System.Collections.IEnumerator Prewarm()
    {
        while (idle.Count > 0 && idle.Peek() == null) idle.Pop();
        int target = Application.isMobilePlatform ? 3 : 6;
        for (int i = 0; i < target && idle.Count < target; i++)
        {
            idle.Push(Create());
            yield return null;
        }
    }

    public static void Spawn(Vector3 feet, Color color, bool arriving)
    {
        WarpFlash warp = null;
        while (warp == null && idle.Count > 0) warp = idle.Pop();
        if (warp == null) warp = Create();
        warp.age = 0f;
        warp.gameObject.name = arriving ? "Warp In" : "Warp Out";
        warp.transform.position = feet;
        warp.color = color;
        warp.arriving = arriving;
        warp.pillar.SetColor(new Color(color.r, color.g, color.b, 0.8f), 2.5f);
        warp.gameObject.SetActive(true);
        warp.pillar.SetRise(arriving ? 0f : 1f);

        if (lights < MaxLights)
        {
            lights++;
            warp.ownsLight = true;
            warp.flash.color = color;
            warp.flash.intensity = 0f;
            warp.flash.enabled = true;
        }

        int sparks = GameSettings.ReducedMotion ? 3 : 7;
        KillSpark.SpawnSmall(feet + Vector3.up * 0.8f, Vector3.up, color, sparks);
    }

    private void Update()
    {
        age += Time.deltaTime;
        float t = Mathf.Clamp01(age / Duration);
        if (pillar != null)
        {
            // Arriving: up in the first fifth, then thinning out. Leaving: down into the floor.
            float rise = arriving ? Mathf.Min(1f, t / 0.2f) * (1f - 0.7f * Mathf.SmoothStep(0.2f, 1f, t)) : 1f - Mathf.SmoothStep(0f, 1f, t);
            pillar.SetRise(Mathf.Max(0.001f, rise));
            float fade = 1f - Mathf.SmoothStep(0.35f, 1f, t);
            pillar.SetColor(new Color(color.r, color.g, color.b, 0.8f * fade), 2.5f * fade);
        }
        if (flash != null) flash.intensity = 3f * Mathf.Sin(Mathf.PI * Mathf.Min(1f, t / 0.5f));
        if (t >= 1f)
        {
            gameObject.SetActive(false);
            if (idle.Count < MaxIdle) idle.Push(this);
            else Destroy(gameObject);
        }
    }

    private void OnDisable()
    {
        if (flash != null) flash.enabled = false;
        if (ownsLight) { lights = Mathf.Max(0, lights - 1); ownsLight = false; }
    }

    private void OnDestroy() => OnDisable();
}
