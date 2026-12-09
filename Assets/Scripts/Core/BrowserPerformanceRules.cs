using System;

// Pure browser quality rules, shared with EditMode regression tests.
public static class BrowserPerformanceRules
{
    public static float SelectScale(float current, float ceiling, bool first, bool wasAdaptive, bool adaptive)
        => first || !adaptive || !wasAdaptive ? ceiling : Math.Min(current, ceiling);

    public static int ParticleCount(int original, int minimum, float density)
    {
        if (original <= 0) return original;
        return Math.Min(original, Math.Max(minimum, (int)Math.Round(original * density)));
    }

    public static int MatchingPreset(int quality, int scale, bool adaptive, int particles, int shadows, int post, bool fxaa, int target)
        => quality >= 0 && quality < 3 && scale == (quality == 0 ? 75 : quality == 1 ? 90 : 100) &&
            adaptive && particles == quality && shadows == quality && post == quality && fxaa && target == 0 ? quality : -1;
}
