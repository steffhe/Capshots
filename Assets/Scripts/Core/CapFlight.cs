using UnityEngine;

// Cap Grab: the path of a cap shot off a head (CapPickup). The same on every machine, so everyone
// sees it land where the host put the pickup. Kept here so the EditMode tests can check it.
public static class CapFlight
{
    public static int NextRun(int previous, float elapsed) => previous > 0 && elapsed >= 0f && elapsed <= 8f ? previous + 1 : 1;

    public static bool AssistEligible(int shooter, int collector, int owner, bool eligibleTeam) =>
        eligibleTeam && shooter >= 0 && shooter != collector && shooter != owner;

    // Squared distances: nearest wins, with a stable actor tie-break for equal reach.
    public static bool PreferCollector(float distance, int actor, float best, int bestActor) =>
        distance < best || (distance == best && actor < bestActor);

    // Share of the flight spent rising to the top of the arc
    public const float RiseShare = 0.38f;
    // Share of the fall (after the top) spent drifting down; the rest is the settle
    public const float DriftShare = 0.8f;
    // How far the cap dips below its resting point as it settles, in metres
    public const float SettleDip = 0.07f;
    // Share of the flight the two flips take, so it is upright before it settles
    public const float TumbleShare = 0.85f;

    // Where the cap is at s (0 when it's knocked off, 1 when it rests). Across: most of the way early,
    // like something thrown, slowing to a stop. Height: a quick but finite kick up to 'height' above
    // the higher end, easing into the top; then, being light, it drifts down, slow at first and slowing
    // again as it arrives, dips a few centimetres and settles back, arriving with no speed at all.
    // Sways a little sideways (along side) on the way, but not at either end.
    public static Vector3 Position(Vector3 from, Vector3 to, Vector3 side, float height, float s)
    {
        s = Mathf.Clamp01(s);
        float across = 1f - (1f - s) * (1f - s) * (1f - s);
        Vector3 p = Vector3.Lerp(from, to, across);
        p.y = Height(from.y, to.y, height, s);
        float sway = Mathf.Sin(s * Mathf.PI * 3f) * 0.18f * s * (1f - s) * 4f;
        return p + side * sway;
    }

    public static float Height(float fromY, float toY, float height, float s)
    {
        s = Mathf.Clamp01(s);
        float peak = Mathf.Max(fromY, toY) + height;
        if (s <= RiseShare)
        {
            float u = s / RiseShare;
            return fromY + (peak - fromY) * (1f - (1f - u) * (1f - u));
        }
        float v = (s - RiseShare) / (1f - RiseShare);
        if (v <= DriftShare) return Mathf.LerpUnclamped(peak, toY, Smoother(v / DriftShare));
        float w = Mathf.Sin(Mathf.PI * (v - DriftShare) / (1f - DriftShare));
        return toY - SettleDip * w * w;
    }

    // Two end-over-end turns, easing out so it's upright (720 degrees) before it settles
    public static float Tumble(float s)
    {
        float t = Mathf.Clamp01(s / TumbleShare);
        return 720f * (1f - (1f - t) * (1f - t));
    }

    // 0 to 1 with no speed at either end, and no jolt either
    private static float Smoother(float x) => x * x * x * (x * (x * 6f - 15f) + 10f);
}
