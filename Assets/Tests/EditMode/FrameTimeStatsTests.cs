using NUnit.Framework;

public class FrameTimeStatsTests
{
    [Test]
    public void EffectsRecoverAtEightyFpsWithA120HzGoalAndNoScaleHeadroom()
    {
        bool refresh = BrowserPerformanceRules.StableWindow(120f / 80f, 1f, 0f, false);
        bool effects = BrowserPerformanceRules.StableWindow(60f / 80f, 0f, 0f, false);
        int windows = 0;
        for (int i = 0; i < 32; i++)
            windows = BrowserPerformanceRules.EffectRecoveryWindows(windows, effects, refresh, false, true);
        Assert.AreEqual(32, windows);
        Assert.AreEqual(0, BrowserPerformanceRules.EffectRecoveryWindows(windows, false, refresh, false, true));
        Assert.AreEqual(0, BrowserPerformanceRules.EffectRecoveryWindows(windows, effects, refresh, false, false));
        Assert.AreEqual(0, BrowserPerformanceRules.EffectRecoveryWindows(windows, effects, true, false, true));
        Assert.AreEqual(1, BrowserPerformanceRules.EffectRecoveryWindows(0, effects, true, true, false));
    }

    [TestCase(0.7f, 0.9f, false, true, true, 0.7f)]
    [TestCase(0.9f, 0.75f, false, true, true, 0.75f)]
    [TestCase(0.7f, 0.9f, false, true, false, 0.9f)]
    [TestCase(0.7f, 0.9f, true, true, true, 0.9f)]
    [TestCase(0.7f, 0.9f, false, false, true, 0.9f)]
    public void RenderScalePreservesLearningUnlessModeOrCeilingRequiresChange(float current, float ceiling, bool first, bool wasAdaptive, bool adaptive, float expected)
    {
        Assert.AreEqual(expected, BrowserPerformanceRules.SelectScale(current, ceiling, first, wasAdaptive, adaptive), 0.001f);
    }

    [TestCase(40, 12, 0.5f, 20)]
    [TestCase(3, 1, 0.5f, 2)]
    [TestCase(1, 2, 0.5f, 1)]
    [TestCase(0, 1, 0.5f, 0)]
    public void CosmeticDensityPreservesMinimumWithoutExceedingOriginal(int original, int minimum, float density, int expected)
    {
        Assert.AreEqual(expected, BrowserPerformanceRules.ParticleCount(original, minimum, density));
    }

    [Test]
    public void PresetRequiresMatchingIndependentQualityControls()
    {
        Assert.AreEqual(1, BrowserPerformanceRules.MatchingPreset(1, 100, true, 2, 1, 2, true, 0));
        Assert.AreEqual(-1, BrowserPerformanceRules.MatchingPreset(1, 100, true, 2, 2, 2, true, 0));
        Assert.AreEqual(-1, BrowserPerformanceRules.MatchingPreset(1, 100, true, 2, 1, 2, true, 60));
        Assert.AreEqual(-1, BrowserPerformanceRules.MatchingPreset(1, 100, true, 2, 1, 2, true, 0, 2));
    }

    [Test]
    public void EveryPresetMatchesItselfOnItsPlatforms()
    {
        foreach (bool desktop in new[] { false, true })
        for (int level = 0; level < 4; level++)
        {
            BrowserPerformanceRules.Preset(level, desktop, out int shadows, out int particles, out int post, out int msaa);
            Assert.AreEqual(level < 3 || desktop ? level : -1,
                BrowserPerformanceRules.MatchingPreset(level, BrowserPerformanceRules.PresetScale, !desktop, particles, shadows, post, true, 0, msaa, desktop));
        }
    }

    [TestCase(1, true, true, 1)]
    [TestCase(2, true, true, 2)]
    [TestCase(4, true, true, 4)]
    [TestCase(4, true, false, 2)]
    [TestCase(4, false, false, 1)]
    [TestCase(2, false, true, 1)]
    [TestCase(8, true, true, 1)]
    [TestCase(0, true, true, 1)]
    public void MsaaNeverExceedsRequestedSupportedSamples(int requested, bool supports2, bool supports4, int expected)
    {
        Assert.AreEqual(expected, BrowserPerformanceRules.ResolveMsaa(requested, supports2, supports4));
    }

    [TestCase(120, 60, -1, 60)]
    [TestCase(0, 144, -1, 60)]
    [TestCase(0, 50, -1, 50)]
    [TestCase(120, 144, -1, 120)]
    [TestCase(0, 144, 60, 60)]
    [TestCase(0, 120, 60, 60)]
    [TestCase(0, 90, 30, 30)]
    [TestCase(0, 60, 45, 45)]
    [TestCase(0, 90, 45, 45)]
    [TestCase(0, 120, 90, 60)]
    [TestCase(120, 120, 90, 90)]
    [TestCase(120, 0, -1, 60)]
    [TestCase(30, 144, -1, 30)]
    public void EffectiveGoalRespectsObservedCadenceAndLimit(int requested, int observed, int limit, int expected)
    {
        Assert.AreEqual(expected, FrameTimeStats.EffectiveRefreshGoal(requested, observed, limit));
    }

    [Test]
    public void PointOneLowUsesSlowestPointOnePercent()
    {
        float[] samples = new float[1000];
        for (int i = 0; i < samples.Length; i++) samples[i] = 10f;
        samples[0] = 100f;
        FrameTimeStats.Summarize(samples, samples.Length, out _, out _, out float low);
        Assert.AreEqual(10f, low, 0.001f);
    }

    [TestCase(1.00f, .00f, .00f, false, false, false)]
    [TestCase(1.07f, .10f, .00f, false, false, true)]
    [TestCase(1.07f, .08f, .00f, false, true, true)]
    [TestCase(1.02f, .02f, .02f, false, false, false)]
    [TestCase(1.10f, .10f, .08f, true, false, false)]
    [TestCase(1.08f, .20f, .01f, true, false, true)]
    [TestCase(1.50f, .40f, .30f, false, false, true)]
    public void AdaptivePressureDistinguishesLateFramesFromIsolatedHitches(float mean, float late, float hitches, bool gc, bool competitive, bool expected)
    {
        Assert.AreEqual(expected, BrowserPerformanceRules.ShouldLower(mean, late, hitches, gc, competitive));
    }

    [Test]
    public void RecoveryNeedsStableCadence()
    {
        Assert.IsTrue(BrowserPerformanceRules.StableWindow(1.01f, 0f, 0f, false));
        Assert.IsFalse(BrowserPerformanceRules.StableWindow(1.01f, .01f, .01f, false));
        Assert.IsFalse(BrowserPerformanceRules.StableWindow(1f, 0f, 0f, true));
    }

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
