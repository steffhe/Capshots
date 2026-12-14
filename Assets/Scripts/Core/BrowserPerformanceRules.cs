using System;

// Pure browser quality rules, shared with EditMode regression tests.
public static class BrowserPerformanceRules
{
    public static float SelectScale(float current, float ceiling, bool first, bool wasAdaptive, bool adaptive)
        => first || !adaptive || !wasAdaptive ? ceiling : Math.Min(current, ceiling);

    // Budget-normalized pressure, with the mean capped by the caller.
    public static float FramePressure(float meanRatio, float lateFraction, float hitchFraction)
        => Math.Max(0f, meanRatio - 1f) + lateFraction * .75f + hitchFraction * .25f;

    public static bool ShouldLower(float meanRatio, float lateFraction, float hitchFraction, bool collected, bool competitive)
    {
        float ordinaryLate = Math.Max(0f, lateFraction - hitchFraction);
        if (collected && ordinaryLate < .12f) return false;
        float meanLimit = competitive ? 1.035f : 1.055f;
        float lateLimit = competitive ? .06f : .09f;
        return ordinaryLate >= lateLimit || (meanRatio >= meanLimit && ordinaryLate >= .035f) || hitchFraction >= .25f;
    }

    // One clean, badly overloaded window can react early. Isolated hitches, GC and
    // ordinary misses still use the standard sustained-pressure path.
    public static bool SevereWindow(float meanRatio, float lateFraction, float hitchFraction, bool collected)
        => !collected && hitchFraction < .12f && meanRatio >= 1.35f && lateFraction - hitchFraction >= .5f;

    public static bool StableWindow(float meanRatio, float lateFraction, float hitchFraction, bool collected)
        => !collected && meanRatio <= 1.025f && lateFraction <= .02f && hitchFraction == 0f;

    public static int ParticleCount(int original, int minimum, float density)
    {
        if (original <= 0) return original;
        return Math.Min(original, Math.Max(minimum, (int)Math.Round(original * density)));
    }

    public static int NormalizeMsaa(int samples) => samples == 2 || samples == 4 ? samples : 1;

    public static int ResolveMsaa(int requested, bool supports2, bool supports4)
    {
        int samples = NormalizeMsaa(requested);
        if (samples == 4 && supports4) return 4;
        if (samples >= 2 && supports2) return 2;
        return 1;
    }

    public static int MatchingPreset(int quality, int scale, bool adaptive, int particles, int shadows, int post, bool fxaa, int target, int msaa = 1)
        => quality >= 0 && quality < 3 && scale == (quality == 0 ? 75 : quality == 1 ? 90 : 100) &&
            adaptive && particles == quality && shadows == quality && post == quality && fxaa && target == 0 && msaa == 1 ? quality : -1;
}
