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
    public void BallisticJumpUsesAwardTimingAndReturnsToGround()
    {
        float apexTime=LobbyShowcaseRules.JumpSpeed/LobbyShowcaseRules.JumpGravity;
        Assert.AreEqual(0f,LobbyShowcaseRules.JumpHeight(-1f));
        Assert.AreEqual(0f,LobbyShowcaseRules.JumpHeight(0f));
        Assert.AreEqual(LobbyShowcaseRules.JumpApex,LobbyShowcaseRules.JumpHeight(apexTime),.0001f);
        Assert.AreEqual(LobbyShowcaseRules.JumpHeight(apexTime*.5f),LobbyShowcaseRules.JumpHeight(apexTime*1.5f),.0001f);
        Assert.AreEqual(0f,LobbyShowcaseRules.JumpHeight(apexTime*2f+.001f),.0001f);
        Assert.AreEqual(.5f,LobbyShowcaseRules.JumpTravel(LobbyShowcaseRules.JumpApex*.5f),.0001f);
        Assert.AreEqual(0f,LobbyShowcaseRules.JumpTravel(-1f));
        Assert.AreEqual(1f,LobbyShowcaseRules.JumpTravel(100f));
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
