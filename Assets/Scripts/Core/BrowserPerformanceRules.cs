using System;

// Pure video quality rules for every platform, shared with EditMode regression tests.
public static class BrowserPerformanceRules
{
    public static float SelectScale(float current, float ceiling, bool first, bool wasAdaptive, bool adaptive)
        => first || !adaptive || !wasAdaptive ? ceiling : Math.Min(current, ceiling);

    // Prefer resolution recovery while the refresh goal is attainable. At the floor
    // or after a failed scale probe, judge effects against their own capped budget.
    public static int EffectRecoveryWindows(int previous, bool effectsStable, bool refreshStable,
        bool atCeiling, bool dropBlocked)
        => effectsStable && (refreshStable ? atCeiling : dropBlocked) ? previous + 1 : 0;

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

    // Up to 5% late frames still counts as stable: well under ShouldLower's 9%, so a match with the
    // odd slow frame can earn its resolution back instead of only ever losing it
    public const float StableLateFraction = .05f;

    public static bool StableWindow(float meanRatio, float lateFraction, float hitchFraction, bool collected)
        => !collected && meanRatio <= 1.025f && lateFraction <= StableLateFraction && hitchFraction == 0f;

    // Clearly inside the budget (frames at most 80% of it, almost none late): recovery counts double
    public static bool HeadroomWindow(float meanRatio, float lateFraction, float hitchFraction, bool collected)
        => StableWindow(meanRatio, lateFraction, hitchFraction, collected) && meanRatio <= .8f && lateFraction <= .01f;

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

    // What a graphics preset (0 Low, 1 Medium, 2 High, 3 Ultra: desktop only) sets, the same on every platform
    // but for two things: desktop multisamples from High up, and only the others adapt the resolution by default.
    // All keep the full resolution: Low gives up effects instead (also GameSettings.LowDetail). Medium is what a
    // new browser or phone player starts with.
    public const int PresetScale = 100;
    public static void Preset(int level, bool desktop, out int shadows, out int particles, out int post, out int msaa)
    {
        shadows = PresetShadows(level);
        particles = post = PresetEffects(level);
        msaa = PresetMsaa(level, desktop);
    }

    // Particles and postprocessing
    public static int PresetEffects(int level) => level <= 0 ? 0 : 2;

    // -1 is off
    public static int PresetShadows(int level) => level <= 0 ? -1 : level;

    public static int PresetMsaa(int level, bool desktop) => !desktop || level < 2 ? 1 : level == 2 ? 2 : 4;

    // The preset these settings add up to, or -1 for a mix of the player's own
    public static int MatchingPreset(int quality, int scale, bool adaptive, int particles, int shadows, int post,
        bool antiAliasing, int target, int msaa = 1, bool desktop = false)
    {
        if (quality < 0 || quality > (desktop ? 3 : 2)) return -1;
        Preset(quality, desktop, out int presetShadows, out int presetParticles, out int presetPost, out int presetMsaa);
        return scale == PresetScale && adaptive == !desktop && particles == presetParticles && shadows == presetShadows &&
            post == presetPost && antiAliasing && target == 0 && msaa == presetMsaa ? quality : -1;
    }

    // Automatic effect reductions, used one step at a time before the resolution is lowered. Each step lowers the next item from the player's own setting:
    // post-processing, shadows, post-processing, shadows, particles, particles, then shadows off
    // (-1), so the biggest draw-call savings come first. Steps that would change nothing are skipped.
    private static readonly byte[] EffectLadder = { 0, 1, 0, 1, 2, 2, 3 };
    public static int MaxEffectStep => EffectLadder.Length;

    public static void EffectiveEffects(int step, int post, int shadows, int particles,
        out int effectivePost, out int effectiveShadows, out int effectiveParticles)
    {
        effectivePost = post;
        effectiveShadows = shadows;
        effectiveParticles = particles;
        for (int i = 0; i < step && i < EffectLadder.Length; i++)
        {
            switch (EffectLadder[i])
            {
                case 0: effectivePost = Math.Max(0, effectivePost - 1); break;
                case 1: effectiveShadows = Math.Max(Math.Min(0, effectiveShadows), effectiveShadows - 1); break;
                case 2: effectiveParticles = Math.Max(0, effectiveParticles - 1); break;
                default: effectiveShadows = -1; break;
            }
        }
    }

    // The nearest step in the given direction (+1 lower, -1 restore) that changes an effect,
    // or the current step when there is none.
    public static int NextEffectStep(int step, int direction, int post, int shadows, int particles)
    {
        EffectiveEffects(step, post, shadows, particles, out int p0, out int s0, out int r0);
        for (int next = step + direction; next >= 0 && next <= EffectLadder.Length; next += direction)
        {
            EffectiveEffects(next, post, shadows, particles, out int p, out int s, out int r);
            if (p != p0 || s != s0 || r != r0) return direction < 0 ? LowestEquivalent(next, post, shadows, particles) : next;
        }
        return step;
    }

    // Restoring lands on the first step that gives those effects, so a later lowering starts there
    private static int LowestEquivalent(int step, int post, int shadows, int particles)
    {
        EffectiveEffects(step, post, shadows, particles, out int p0, out int s0, out int r0);
        while (step > 0)
        {
            EffectiveEffects(step - 1, post, shadows, particles, out int p, out int s, out int r);
            if (p != p0 || s != s0 || r != r0) break;
            step--;
        }
        return step;
    }
}
