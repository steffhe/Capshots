using NUnit.Framework;
using UnityEngine;

public class DominationRulesTests
{
    [Test]
    public void Step_OneDroneTakesFiveSecondsFromNeutral()
    {
        int progress = 0, owner = DominationRules.Neutral;
        for (int s = 0; s < 4; s++)
        {
            progress = DominationRules.Step(progress, 1, 0);
            owner = DominationRules.Owner(owner, progress);
        }
        Assert.AreEqual(DominationRules.Neutral, owner);
        progress = DominationRules.Step(progress, 1, 0);
        Assert.AreEqual(0, DominationRules.Owner(owner, progress));
    }

    [Test]
    public void Step_MoreDronesCaptureFasterUpToTheCap()
    {
        Assert.AreEqual(20, DominationRules.Step(0, 1, 0));
        Assert.AreEqual(30, DominationRules.Step(0, 2, 0));
        Assert.AreEqual(40, DominationRules.Step(0, 3, 0));
        Assert.AreEqual(40, DominationRules.Step(0, 6, 0));
        Assert.AreEqual(-30, DominationRules.Step(0, 0, 2));
    }

    [Test]
    public void Step_ContestedOrEmptyPointHolds()
    {
        Assert.AreEqual(60, DominationRules.Step(60, 1, 1));
        Assert.AreEqual(-60, DominationRules.Step(-60, 0, 0));
    }

    [Test]
    public void Step_ClampsAtFullCapture()
    {
        Assert.AreEqual(DominationRules.FullCapture, DominationRules.Step(DominationRules.FullCapture, 3, 0));
        Assert.AreEqual(-DominationRules.FullCapture, DominationRules.Step(-DominationRules.FullCapture + 5, 0, 1));
    }

    [Test]
    public void Owner_FlipsThroughNeutral()
    {
        Assert.AreEqual(0, DominationRules.Owner(0, 40), "still blue while red pushes it back");
        Assert.AreEqual(DominationRules.Neutral, DominationRules.Owner(0, 0));
        Assert.AreEqual(DominationRules.Neutral, DominationRules.Owner(DominationRules.Neutral, -60));
        Assert.AreEqual(1, DominationRules.Owner(DominationRules.Neutral, -DominationRules.FullCapture));
        Assert.AreEqual(DominationRules.Neutral, DominationRules.Owner(1, 0));
    }

    [Test]
    public void ScorePerSecond_CountsOwnedPoints()
    {
        int[] owners = { 0, 1, 0 };
        Assert.AreEqual(2, DominationRules.ScorePerSecond(owners, 0));
        Assert.AreEqual(1, DominationRules.ScorePerSecond(owners, 1));
        Assert.AreEqual(0, DominationRules.ScorePerSecond(new[] { -1, -1, -1 }, 0));
    }

    [Test]
    public void PickFromSpawns_FarthestPairAndTheMiddle()
    {
        Vector3[] spawns = { new Vector3(0, 0, 0), new Vector3(50, 0, 0), new Vector3(24, 0, 2), new Vector3(10, 0, 0), new Vector3(100, 0, 0) };
        CollectionAssert.AreEqual(new[] { 0, 1, 4 }, DominationRules.PickFromSpawns(spawns));
        Assert.AreEqual(0, DominationRules.PickFromSpawns(new Vector3[0]).Length);
        Assert.AreEqual(2, DominationRules.PickFromSpawns(new[] { Vector3.zero, Vector3.one }).Length);
    }

    [Test]
    public void Letter_IsABC()
    {
        Assert.AreEqual("A", DominationRules.Letter(0));
        Assert.AreEqual("C", DominationRules.Letter(2));
    }
}
