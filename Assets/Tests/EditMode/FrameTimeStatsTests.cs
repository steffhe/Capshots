using NUnit.Framework;

public class FrameTimeStatsTests
{
    [Test]
    public void EmptyCaptureReturnsZero()
    {
        FrameTimeStats.Summarize(new float[8], 0, out float low, out float p99);
        Assert.AreEqual(0f, low);
        Assert.AreEqual(0f, p99);
    }

    [Test]
    public void ConstantFrameTimesHaveConstantLowFps()
    {
        float[] samples = { 20f, 20f, 20f, 20f };
        FrameTimeStats.Summarize(samples, samples.Length, out float low, out float p99);
        Assert.AreEqual(50f, low, 0.001f);
        Assert.AreEqual(20f, p99);
    }

    [Test]
    public void SlowestPercentIsAverageOfSlowestFrames()
    {
        float[] samples = new float[200];
        for (int i = 0; i < samples.Length; i++) samples[i] = 16f;
        samples[4] = 40f;
        samples[120] = 60f;
        FrameTimeStats.Summarize(samples, samples.Length, out float low, out float p99);
        Assert.AreEqual(20f, low, 0.001f);
        Assert.AreEqual(16f, p99);
    }

    [Test]
    public void InvalidAndUnusedSamplesDoNotAffectMetrics()
    {
        float[] samples = { 20f, float.NaN, 0f, 25f, float.PositiveInfinity, 999f };
        FrameTimeStats.Summarize(samples, 5, out float low, out float p99);
        Assert.AreEqual(40f, low, 0.001f);
        Assert.AreEqual(25f, p99);
    }
}
