using NUnit.Framework;

public class LobbyRulesTests
{
    [TestCase(1, 1, false, true)]
    [TestCase(3, 3, false, true)]
    [TestCase(3, 2, false, false)]
    [TestCase(3, 0, false, false)]
    [TestCase(0, 0, false, false)]
    [TestCase(3, 0, true, true)]
    [TestCase(0, 0, true, true)]
    public void CanStart_WhenEveryoneIsReady_OrTheHostForcesIt(int people, int ready, bool forced, bool expected)
    {
        Assert.AreEqual(expected, LobbyRules.CanStart(people, ready, forced));
    }

    [Test]
    public void Status_CountsWhoIsStillNotReady()
    {
        Assert.AreEqual("WAITING FOR 1 PLAYER TO READY UP", LobbyRules.Status(3, 2, false));
        Assert.AreEqual("WAITING FOR 3 PLAYERS TO READY UP", LobbyRules.Status(3, 0, false));
        Assert.AreEqual("EVERYONE'S READY", LobbyRules.Status(3, 3, false));
        Assert.AreEqual("WAITING FOR PLAYERS", LobbyRules.Status(0, 0, false));
    }

    [Test]
    public void Status_DuringTheCountdown_SaysWhoStartedIt()
    {
        Assert.AreEqual("EVERYONE'S READY", LobbyRules.Status(2, 2, true));
        Assert.AreEqual("THE HOST STARTED THE MATCH", LobbyRules.Status(2, 1, true));
    }

    [Test]
    public void DiscoveryPolicySurvivesMapVoteWithoutRequiringReadyUp()
    {
        int flags = LobbyRules.FriendsLobby;
        Assert.IsTrue(LobbyRules.NeedsReadyUp(flags));
        Assert.IsTrue(LobbyRules.IsUnlisted(flags));
        flags = LobbyRules.AfterVote(flags);
        Assert.IsFalse(LobbyRules.NeedsReadyUp(flags));
        Assert.IsTrue(LobbyRules.IsUnlisted(flags));
        Assert.AreEqual(LobbyRules.ReadyUp, LobbyRules.WithUnlisted(LobbyRules.FriendsLobby, false));
        Assert.AreEqual(0, LobbyRules.AfterVote(LobbyRules.ReadyUp));
    }

    [Test]
    public void DedicatedDeploymentRequiresRegisteredHumansEvenWhenForced()
    {
        Assert.IsFalse(LobbyRules.CanDeploy(0, 0, 0, true));
        Assert.IsFalse(LobbyRules.CanDeploy(3, 2, 2, true));
        Assert.IsFalse(LobbyRules.CanDeploy(3, 3, 2, false));
        Assert.IsTrue(LobbyRules.CanDeploy(3, 3, 2, true));
        Assert.IsTrue(LobbyRules.CanDeploy(1, 1, 1, false));
    }

    [Test]
    public void DedicatedIdentitySurvivesDeploymentAndDiscoveryChanges()
    {
        int flags = LobbyRules.EnterDedicated(LobbyRules.FriendsLobby);
        Assert.IsTrue(LobbyRules.IsDedicated(flags));
        Assert.IsTrue(LobbyRules.NeedsReadyUp(flags));
        flags = LobbyRules.AfterVote(flags);
        Assert.IsFalse(LobbyRules.NeedsReadyUp(flags));
        Assert.IsTrue(LobbyRules.IsDedicated(flags));
        Assert.IsTrue(LobbyRules.IsUnlisted(flags));
        Assert.IsTrue(LobbyRules.IsDedicated(LobbyRules.WithUnlisted(flags, false)));
    }

    [Test]
    public void PartyReturnPreservesDiscoveryAndIncrementsGeneration()
    {
        int flags = LobbyRules.EnterDedicated(LobbyRules.FriendsLobby);
        int playing = LobbyRules.AfterVote(flags);
        Assert.IsTrue(LobbyRules.ReturnsToLobby(playing, false));
        Assert.IsFalse(LobbyRules.ReturnsToLobby(playing, true));
        Assert.IsFalse(LobbyRules.ReturnsToLobby(0, false));
        int returned = LobbyRules.NextLobby(playing);
        Assert.IsTrue(LobbyRules.NeedsReadyUp(returned));
        Assert.IsTrue(LobbyRules.IsUnlisted(returned));
        Assert.IsTrue(LobbyRules.IsDedicated(returned));
        Assert.AreEqual(1, LobbyRules.Generation(returned));
        Assert.AreEqual(1, LobbyRules.Generation(LobbyRules.WithUnlisted(LobbyRules.AfterVote(returned), false)));
        Assert.AreEqual(2, LobbyRules.Generation(LobbyRules.NextLobby(LobbyRules.AfterVote(returned))));
    }

    [Test]
    public void PartyRotationUsesVoteOrRetainsCurrentMap()
    {
        Assert.AreEqual(3, LobbyRules.ReturnMap(1, 3, false));
        Assert.AreEqual(1, LobbyRules.ReturnMap(1, 3, true));
        Assert.AreEqual(1, LobbyRules.ReturnMap(1, -1, false));
    }
}
