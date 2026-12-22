using System;

// The squad's deployment into a map, between the map's overview and the fight: how long the arrival
// and the 3-2-1 take, how high a drone comes in where its spawn point has open sky, its braked descent
// (the host simulates it and the owner predicts it, Player.Move) and the star blink it appears in
// (also the one it vanished in at the lobby launch). Used by Manager.Deployment, Player and StarBlink.
public static class DeploymentRules
{
    // The arrival (drones come down or warp in, held in place), then the 3-2-1 (still held)
    public const int ArrivalSeconds = 3, CountdownSeconds = 3;
    public const int Seconds = ArrivalSeconds + CountdownSeconds;

    // Metres above its spawn point a drone comes in from, and the clear width it needs all the way down
    public const float DropHeight = 30f, DropRadius = 0.5f;
    // Higher than this above the ground at spawn counts as coming in from the sky (for the effects)
    public const float SkyArrivalHeight = 6f;

    // The descent: full speed high up, braking in proportion to the height left, to a soft touchdown
    public const float MaxDescent = 22f, TouchdownSpeed = 2.5f, Braking = 1.6f;

    public static float DescentSpeed(float height)
        => Math.Min(MaxDescent, TouchdownSpeed + Braking * Math.Max(0f, height));

    // Seconds down from 'height' at DescentSpeed (the continuous answer; ticks land a moment later)
    public static float DescentSeconds(float height)
    {
        if (height <= 0f) return 0f;
        float brakeFrom = (MaxDescent - TouchdownSpeed) / Braking;
        float cruise = Math.Max(0f, height - brakeFrom) / MaxDescent;
        float braked = Math.Min(height, brakeFrom);
        return cruise + (float)Math.Log((TouchdownSpeed + Braking * braked) / TouchdownSpeed) / Braking;
    }

    // A drone drops in only while the whole arrival is still ahead (not one joining during the 3-2-1)
    public static bool CanDropIn(int secondsLeft) => secondsLeft >= Seconds;

    // The star blink, 0 to 1: how large the star is. It flares open quickly and closes more slowly.
    public const float BlinkPeak = 0.3f;

    public static float BlinkFlare(float progress)
    {
        if (progress <= 0f || progress >= 1f) return 0f;
        float t = progress < BlinkPeak ? progress / BlinkPeak : 1f - (progress - BlinkPeak) / (1f - BlinkPeak);
        return t * t * (3f - 2f * t);
    }
}
