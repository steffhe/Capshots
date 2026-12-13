using NUnit.Framework;

public class TelemetryRulesTests
{
    [Test]
    public void FrameBin_ClampsToRange()
    {
        Assert.AreEqual(0, TelemetryRules.FrameBin(-1f));
        Assert.AreEqual(16, TelemetryRules.FrameBin(16.6f));
        Assert.AreEqual(TelemetryRules.FrameBins - 1, TelemetryRules.FrameBin(5000f));
    }

    [Test]
    public void OnePercentLow_AveragesSlowestFrames()
    {
        int[] bins = new int[TelemetryRules.FrameBins];
        bins[16] = 99;
        bins[49] = 1;
        // The slowest 1% of 100 frames is the single 49.5 ms frame
        Assert.AreEqual(1000f / 49.5f, TelemetryRules.OnePercentLow(bins, 100), 0.01f);
        Assert.AreEqual(0f, TelemetryRules.OnePercentLow(bins, 0));
    }

    [Test]
    public void ErrorReport_KeepsTypeAndFrameButNotMessage()
    {
        Assert.AreEqual("NullReferenceException", TelemetryRules.ErrorType("NullReferenceException: Object reference not set for Steffen"));
        Assert.AreEqual("Unknown", TelemetryRules.ErrorType("something went wrong"));
        Assert.AreEqual("Weapon.Fire ()", TelemetryRules.TopFrame("Weapon.Fire () (at Assets/Scripts/Weapon.cs:120)\nPlayer.Tick ()"));
        Assert.AreEqual("", TelemetryRules.TopFrame(null));
    }
}
