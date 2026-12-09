using NUnit.Framework;

public class LobbyShowcaseRulesTests
{
    [TestCase(1, 1)]
    [TestCase(4, 1)]
    [TestCase(5, 2)]
    [TestCase(8, 2)]
    [TestCase(16, 4)]
    public void PageCountBoundsRendering(int capacity, int pages)
    {
        Assert.AreEqual(pages, LobbyShowcaseRules.PageCount(capacity));
        Assert.AreEqual(pages - 1, LobbyShowcaseRules.WrapPage(-1, capacity));
        Assert.AreEqual(0, LobbyShowcaseRules.WrapPage(pages, capacity));
        Assert.LessOrEqual(LobbyShowcaseRules.SlotsOnPage(0, capacity), LobbyShowcaseRules.PageSize);
    }

    [Test]
    public void LastPageAndPositionsRemainCentered()
    {
        Assert.AreEqual(1, LobbyShowcaseRules.SlotsOnPage(4, 5));
        Assert.AreEqual(0, LobbyShowcaseRules.SlotsOnPage(8, 5));
        Assert.AreEqual(0, LobbyShowcaseRules.SlotX(0, 1, 2.25f));
        Assert.AreEqual(-LobbyShowcaseRules.SlotX(0, 4, 2.25f), LobbyShowcaseRules.SlotX(3, 4, 2.25f));
    }

    [Test]
    public void CosmeticActionsDoNotAcceptUnknownValues()
    {
        Assert.IsFalse(LobbyShowcaseRules.ValidAction(0));
        Assert.IsFalse(LobbyShowcaseRules.ValidAction(255));
        Assert.IsTrue(LobbyShowcaseRules.ValidAction(LobbyShowcaseRules.Fire));
        Assert.IsTrue(LobbyShowcaseRules.NextCrouch(false, LobbyShowcaseRules.Crouch));
        Assert.IsFalse(LobbyShowcaseRules.NextCrouch(true, LobbyShowcaseRules.Crouch));
        Assert.IsFalse(LobbyShowcaseRules.NextCrouch(true, LobbyShowcaseRules.Jump));
        Assert.IsTrue(LobbyShowcaseRules.NextCrouch(true, LobbyShowcaseRules.Fire));
    }
}
