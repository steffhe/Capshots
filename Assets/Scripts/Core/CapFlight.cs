using UnityEngine;

// Flight of a detached cap. Ragdolls launch under local physics. In Cap Grab, the scripted cap
// flight ends at the pickup location chosen by the host.
public static class CapFlight
{
    public static Vector3 LaunchVelocity(Vector3 momentum, Vector3 shotDirection, float knockback)
    {
        Vector3 shot = shotDirection.normalized;
        Vector3 lateral = new Vector3(shot.x, 0f, shot.z) * (2.8f + knockback * 0.95f);
        float lift = 7.7f + shot.y * 1.8f;
        return Vector3.ClampMagnitude(momentum, 8f) * 0.4f + lateral + Vector3.up * lift;
    }

    // Where the cap is at s (0 when it's knocked off, 1 when it lands): most of the way across early,
    // like something thrown; up quickly to height above the straight line, slowing at the top, then
    // fluttering down slower; swaying a little sideways (along side) on the way, but not at either end
    public static Vector3 Position(Vector3 from, Vector3 to, Vector3 side, float height, float s)
    {
        s = Mathf.Clamp01(s);
        float across = 1f - (1f - s) * (1f - s);
        Vector3 p = Vector3.Lerp(from, to, across);
        // The arc peaks about 40% of the way through
        float k = Mathf.Pow(s, 0.75f) * 2f - 1f;
        p.y += height * (1f - k * k);
        float sway = Mathf.Sin(s * Mathf.PI * 3f) * 0.18f * s * (1f - s) * 4f;
        return p + side * sway;
    }

    // Two end-over-end turns, easing out as the cap reaches its hover height.
    public static float Tumble(float s)
    {
        s = Mathf.Clamp01(s);
        return 720f * (1f - (1f - s) * (1f - s));
    }
}
