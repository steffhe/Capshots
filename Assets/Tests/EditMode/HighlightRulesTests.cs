using NUnit.Framework;

public class HighlightRulesTests
{
    [Test]
    public void MultikillOutranksRoutineAndSingleCapshot()
    {
        Assert.Greater(HighlightRules.Score(2, 0, false, false), HighlightRules.Score(1, 0, true, false));
        Assert.Greater(HighlightRules.Score(1, 0, true, false), HighlightRules.Score(1, 0, false, false));
    }

    [Test]
    public void SnatchAndShutdownAreRecognized()
    {
        Assert.AreEqual(2, HighlightRules.Reason(1, 0, false, true));
        Assert.AreEqual(3, HighlightRules.Reason(1, 4, false, false));
        Assert.AreEqual(1, HighlightRules.Reason(2, 4, true, true));
    }

    [Test]
    public void RoutineKillsDoNotQualifyAndOverlappingPlaysAreNotRepeated()
    {
        Assert.IsFalse(HighlightRules.Qualifies(1, 0, false, false));
        Assert.IsTrue(HighlightRules.Qualifies(2, 0, false, false));
        Assert.IsTrue(HighlightRules.Qualifies(1, 3, false, false));
        Assert.IsTrue(HighlightRules.Qualifies(1, 0, false, true));
        Assert.IsTrue(HighlightRules.Overlaps(7, 400, 7, 700, 360));
        Assert.IsFalse(HighlightRules.Overlaps(7, 400, 8, 400, 360));
        Assert.IsFalse(HighlightRules.Overlaps(7, 400, 7, 761, 360));
    }

    [Test]
    public void FinishDurationIncludesBothIndependentReplaySlots()
    {
        Assert.AreEqual(18.1f, HighlightRules.FinishSeconds(1.5f, 4.8f, 0f, 10.2f, 1.6f), 1e-4f);
        Assert.AreEqual(3.1f, HighlightRules.FinishSeconds(1.5f, 0f, 0f, 0f, 1.6f), 1e-4f);
    }

    [Test]
    public void SelectionIsStableAndBonusesAreBounded()
    {
        Assert.IsFalse(HighlightRules.Prefer(30, 30));
        Assert.IsTrue(HighlightRules.Prefer(31, 30));
        Assert.AreEqual(HighlightRules.Score(4, 10, true, true), HighlightRules.Score(100, 100, true, true));
    }
}
