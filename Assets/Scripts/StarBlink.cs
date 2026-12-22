using UnityEngine;

// The logo's four-point sparkle as a brief star blink, for the squad's deployment: where a launched
// drone vanishes into the sky over the hangar (LobbyShowcase poses its own stars from the launch clock,
// Create and Pose) and where it comes out of the sky over the map (Player's sky arrival, Spawn: this
// component runs the blink and removes itself). Local visuals only, nothing networked.
public class StarBlink : MonoBehaviour
{
    // Seconds, over the map: long enough to be seen through the cut from the overview
    private const float Duration = 0.55f;
    // The yellow of the sparkle in the logo, reached as the star closes
    private static readonly Color Gold = new Color(1f, .94f, .76f);

    private SpriteRenderer star;
    private float age, size;

    internal static SpriteRenderer Create(Transform parent, int layer)
    {
        var go = new GameObject("Star blink", typeof(SpriteRenderer));
        go.layer = layer;
        go.transform.SetParent(parent, false);
        var sprite = go.GetComponent<SpriteRenderer>();
        sprite.sprite = UITheme.Sparkle;
        sprite.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        sprite.receiveShadows = false;
        sprite.enabled = false;
        return sprite;
    }

    // progress 0 to 1 through the blink (hidden outside it); size in metres across at its brightest
    internal static void Pose(SpriteRenderer star, float progress, float size, Vector3 position, Quaternion facing)
    {
        if (star == null) return;
        float flare = DeploymentRules.BlinkFlare(progress);
        bool show = flare > 0.001f && star.sprite != null;
        if (star.enabled != show) star.enabled = show;
        if (!show) return;
        // The sprite is UI artwork: normalize its imported dimensions instead of trusting its PPU
        Vector3 bounds = star.sprite.bounds.size;
        float scale = size / Mathf.Max(0.001f, Mathf.Max(bounds.x, bounds.y));
        bool motion = !GameSettings.ReducedMotion;
        star.transform.SetPositionAndRotation(position, facing * Quaternion.Euler(0f, 0f, motion ? 60f * progress : 0f));
        star.transform.localScale = Vector3.one * (scale * (motion ? flare : 1f));
        Color tint = Color.Lerp(Color.white, Gold, progress);
        tint.a = Mathf.Min(1f, flare * 1.6f);
        star.color = tint;
    }

    public static void Spawn(Vector3 position, float size)
    {
        var blink = new GameObject("Arrival Star").AddComponent<StarBlink>();
        blink.transform.position = position;
        blink.size = size;
        blink.star = Create(blink.transform, 0);
    }

    private void LateUpdate()
    {
        age += Time.deltaTime;
        if (age >= Duration)
        {
            Destroy(gameObject);
            return;
        }
        Camera view = Manager.Instance != null ? Manager.Instance.ViewCamera : Camera.main;
        Pose(star, age / Duration, size, transform.position, view != null ? view.transform.rotation : Quaternion.identity);
    }
}
