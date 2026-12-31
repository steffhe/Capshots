using System;

// Shared frame-time metrics for the development capture and FPS readout. Sorts the caller's
// scratch buffer in place so there are no per-frame allocations.
public static class FrameTimeStats
{
    // What the adaptive goal's Auto aims for on every platform: chasing a faster screen would cost sharpness
    public const int AutoGoal = 60;

    public static int EffectiveRefreshGoal(int requested, int observed, int limit)
    {
        int refresh = observed > 0 ? observed : 60;
        int goal = Math.Min(requested > 0 ? requested : AutoGoal, refresh);
        if (limit > 0) goal = Math.Min(goal, limit);
        // A browser may schedule every Nth refresh for a requested limit. Allow a close lower divisor.
        if (limit > 0 && observed > limit)
        {
            int divisor = (int)Math.Ceiling((double)observed / limit);
            int cadence = observed / divisor;
            if (cadence >= limit * 0.85f) goal = Math.Min(goal, cadence);
        }
        return Math.Max(1, goal);
    }

    public static void Summarize(float[] samples, int count, out float lowFps, out float p99)
        => Summarize(samples, count, out lowFps, out p99, out _);

    public static void Summarize(float[] samples, int count, out float lowFps, out float p99, out float lowPointOne)
    {
        lowFps = p99 = lowPointOne = 0f;
        if (samples == null || count <= 0) return;
        count = Math.Min(count, samples.Length);
        int valid = 0;
        for (int i = 0; i < count; i++)
        {
            float value = samples[i];
            if (value > 0f && !float.IsNaN(value) && !float.IsInfinity(value)) samples[valid++] = value;
        }
        if (valid == 0) return;
        Array.Sort(samples, 0, valid);
        int tail = Math.Max(1, (int)Math.Ceiling(valid * 0.01d));
        double sum = 0d;
        for (int i = valid - tail; i < valid; i++) sum += samples[i];
        lowFps = (float)(1000d / (sum / tail));
        p99 = samples[Math.Max(0, (int)Math.Ceiling(valid * 0.99d) - 1)];
        int tailPointOne = Math.Max(1, (int)Math.Ceiling(valid * 0.001d));
        double sumPointOne = 0d;
        for (int i = valid - tailPointOne; i < valid; i++) sumPointOne += samples[i];
        lowPointOne = (float)(1000d / (sumPointOne / tailPointOne));
    }
}
