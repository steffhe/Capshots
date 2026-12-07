using NUnit.Framework;

public class CapObjectiveRulesTests
{
    [Test] public void HeistSpawnsPreferOwnSideAndAvoidEnemyBase()
    {
        Assert.IsFalse(CapObjectiveRules.SafeHeistSpawn(20f, 4f));
        Assert.IsTrue(CapObjectiveRules.SafeHeistSpawn(5f, 20f));
        Assert.Greater(CapObjectiveRules.HeistSpawnBias(5f, 20f),CapObjectiveRules.HeistSpawnBias(20f, 5f));
    }
    [Test] public void DeckDirectionsIgnoreSmallHeightChanges()
    {
        Assert.AreEqual(0,CapObjectiveRules.DeckDirection(1f));
        Assert.AreEqual(1,CapObjectiveRules.DeckDirection(3f));
        Assert.AreEqual(-1,CapObjectiveRules.DeckDirection(-3f));
    }

    [Test] public void ObjectiveDeckToleranceRejectsRoofsAndOtherFloors()
    {
        Assert.IsTrue(CapObjectiveRules.SameDeck(0f, .25f));
        Assert.IsFalse(CapObjectiveRules.SameDeck(0f, 3.2f));
        Assert.IsFalse(CapObjectiveRules.SameDeck(5f, 0f));
    }

    [Test] public void GoldenCapIsFreeForAll()
    {
        Assert.IsTrue(CapObjectiveRules.CanTake(0, -1, true, true));
        Assert.AreEqual(60, CapObjectiveRules.GoldenScoreToWin);
    }

    [Test] public void TeamCapsCanOnlyBeStolenByOpponents()
    {
        Assert.IsFalse(CapObjectiveRules.CanTake(0, 0, false, true));
        Assert.IsTrue(CapObjectiveRules.CanTake(0, 1, false, true));
        Assert.IsFalse(CapObjectiveRules.CanTake(0, -1, false, false));
        Assert.IsTrue(CapObjectiveRules.CanReturn(0, 0, false));
        Assert.IsFalse(CapObjectiveRules.CanReturn(0, 0, true));
        Assert.IsFalse(CapObjectiveRules.CanReturn(0, 1, false));
    }

    [Test] public void CaptureRequiresOwnCapHomeAndCarrierInBase()
    {
        Assert.IsTrue(CapObjectiveRules.CanCapture(0, 1, true, true));
        Assert.IsFalse(CapObjectiveRules.CanCapture(0, 1, false, true));
        Assert.IsFalse(CapObjectiveRules.CanCapture(0, 1, true, false));
        Assert.IsFalse(CapObjectiveRules.CanCapture(0, 0, true, true));
        Assert.AreEqual(3, CapObjectiveRules.HeistScoreToWin);
    }
}
