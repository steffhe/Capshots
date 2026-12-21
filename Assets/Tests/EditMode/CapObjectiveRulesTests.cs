using NUnit.Framework;
using UnityEngine;
using System.Reflection;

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


// Exercise the host's live physics queries without starting a Fusion session.
public class CapPickupPhysicsTests
{
    private static MethodInfo Query(string name) =>
        System.Type.GetType("Manager, Assembly-CSharp", true).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);

    private static bool Clear(Vector3 from, Vector3 to) =>
        (bool)Query("ClearCapPath").Invoke(null, new object[] { from, to });

    private static readonly Vector3 Center = new Vector3(500f, 300f, 500f);
    private BoxCollider barrier;

    [SetUp]
    public void CreateBarrier()
    {
        barrier = new GameObject("Pickup test barrier").AddComponent<BoxCollider>();
        barrier.transform.position = Center;
        barrier.size = new Vector3(.02f, 2f, 2f);
        Physics.SyncTransforms();
    }

    [TearDown]
    public void RemoveBarrier() => Object.DestroyImmediate(barrier.gameObject);

    [Test]
    public void GlassBlocksUntilItsColliderIsDisabled()
    {
        barrier.gameObject.layer = LayerMask.NameToLayer("Glass");
        Vector3 from = Center - Vector3.right * .5f;
        Vector3 to = Center + Vector3.right * .5f;
        Assert.IsFalse(Clear(from, to));
        Assert.IsFalse(Clear(from, Center));
        Assert.IsFalse(Clear(Center, to));
        barrier.enabled = false;
        Assert.IsTrue(Clear(from, to));
    }

    [Test]
    public void SolidEdgesBlockButOpeningsTriggersAndPlayersDoNot()
    {
        Vector3 from = Center - Vector3.right * .5f;
        Vector3 to = Center + Vector3.right * .5f;
        Assert.IsFalse(Clear(from, to));
        Vector3 edge = Vector3.forward * 1.02f;
        Assert.IsFalse(Clear(from + edge, to + edge));
        Vector3 opening = Vector3.forward * 1.3f;
        Assert.IsTrue(Clear(from + opening, to + opening));
        barrier.isTrigger = true;
        Assert.IsTrue(Clear(from, to));
        barrier.isTrigger = false;
        barrier.gameObject.layer = LayerMask.NameToLayer("Player");
        Assert.IsTrue(Clear(from, to));
    }

    [Test]
    public void FloorSeparatesBothDirections()
    {
        barrier.size = new Vector3(2f, .05f, 2f);
        Vector3 top = Center + Vector3.up * .5f;
        Vector3 bottom = Center - Vector3.up * .5f;
        Assert.IsFalse(Clear(top, bottom));
        Assert.IsFalse(Clear(bottom, top));
    }

    [Test]
    public void KnockedCapCannotSkipAcrossLowDivider()
    {
        barrier.size = new Vector3(.1f, .6f, 2f);
        var floor = new GameObject("Pickup test floor").AddComponent<BoxCollider>();
        try
        {
            floor.transform.position = Center - Vector3.up * .5f;
            floor.size = new Vector3(5f, .2f, 5f);
            Physics.SyncTransforms();
            Vector3 ground = Center - Vector3.right * .8f;
            object[] args = { ground, Vector3.right, ground + Vector3.up * .6f };
            var landing = Query("CapLanding");
            Assert.AreEqual(ground, (Vector3)landing.Invoke(null, args));
            barrier.enabled = false;
            Vector3 result = (Vector3)landing.Invoke(null, args);
            Assert.Less(Vector3.Distance(result, ground + Vector3.right * 1.6f), .001f);
        }
        finally
        {
            Object.DestroyImmediate(floor.gameObject);
        }
    }
}
