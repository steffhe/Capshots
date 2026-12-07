using System;

// Shared frame-time metrics for the development capture and FPS readout. Sorts the caller's
// scratch buffer in place so there are no per-frame allocations.
public static class FrameTimeStats
{
    public static void Summarize(float[] samples, int count, out float lowFps, out float p99)
    {
        lowFps = p99 = 0f;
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
    }
}
