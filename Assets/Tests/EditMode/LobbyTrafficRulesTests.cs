using NUnit.Framework;
public class LobbyTrafficRulesTests
{
    [TestCase(5, 5, 5, 6, true)]
    [TestCase(5, 5, 6, 8, true)]
    [TestCase(5, 5, 8, 7, false)]
    [TestCase(5, 6, 6, 8, false)]
    [TestCase(0, 0, 0, 1, false)]
    [TestCase(5, 5, 5, 5, false)]
    public void DeltasAreIndependentAndCannotRewind(int baseline, int required, int current, int incoming, bool expected)
        => Assert.AreEqual(expected, LobbyTrafficRules.CanApplyDelta(baseline, required, current, incoming));

    [Test]
    public void PreviewUsesBoundedQualityAwareBudgets()
    {
        Assert.AreEqual(512, LobbyTrafficRules.PreviewWidth(true, 0));
        Assert.AreEqual(720, LobbyTrafficRules.PreviewWidth(true, 2));
        Assert.AreEqual(20, LobbyTrafficRules.PreviewHz(true, 0, true));
        Assert.AreEqual(30, LobbyTrafficRules.PreviewHz(true, 2, true));
        Assert.AreEqual(45, LobbyTrafficRules.PreviewHz(false, 2, true));
        Assert.AreEqual(8, LobbyTrafficRules.PreviewHz(false, 2, false));
    }

    [Test]
    public void PatchIndexesRejectDuplicatesAndOutOfBounds()
    {
        Assert.IsTrue(LobbyTrafficRules.ValidIndexes(new[] { 0, 2 }, 3, 2));
        Assert.IsTrue(LobbyTrafficRules.ValidIndexes(new int[0], 3, 0));
        Assert.IsFalse(LobbyTrafficRules.ValidIndexes(new[] { 0, 0 }, 3, 2));
        Assert.IsFalse(LobbyTrafficRules.ValidIndexes(new[] { 2, 1 }, 3, 2));
        Assert.IsFalse(LobbyTrafficRules.ValidIndexes(new[] { -1 }, 3, 1));
        Assert.IsFalse(LobbyTrafficRules.ValidIndexes(new[] { 3 }, 3, 1));
        Assert.IsFalse(LobbyTrafficRules.ValidIndexes(new[] { 0 }, 3, 2));
    }
}
