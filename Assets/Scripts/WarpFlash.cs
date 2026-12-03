using UnityEngine;

// A drone warping in (spawning) or out (leaving the match, or a bot making way): a column of light in the
// player's colour shoots up from the floor and fades, with a flash of light and a few sparks. Arriving,
// the column narrows as it fades; leaving, it collapses back into the floor. Made by Player (Spawned,
// Despawned) on every client; local visuals only, nothing networked. Its own object, so it outlives the
// body that made it.
public class WarpFlash : MonoBehaviour
{
    private const float Duration = 0.75f, Height = 3.2f, Radius = 0.35f;

    private BeaconPillar pillar;
    private Light flash;
    private Color color;
    private bool arriving;
    private float age;

    public static void Spawn(Vector3 feet, Color color, bool arriving)
    {
        WarpFlash warp = new GameObject(arriving ? "Warp In" : "Warp Out").AddComponent<WarpFlash>();
        warp.transform.position = feet;
        warp.color = color;
        warp.arriving = arriving;
        warp.pillar = BeaconPillar.Create(warp.transform, Vector3.zero, Height, Radius, new Color(color.r, color.g, color.b, 0.8f), 2.5f);
        warp.pillar.SetRise(arriving ? 0f : 1f);

        warp.flash = warp.gameObject.AddComponent<Light>();
        warp.flash.type = LightType.Point;
        warp.flash.color = color;
        warp.flash.range = 5f;
        warp.flash.shadows = LightShadows.None;
        warp.flash.intensity = 0f;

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
        if (t >= 1f) Destroy(gameObject);
    }
}
