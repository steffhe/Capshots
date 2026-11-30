using NUnit.Framework;

public class MatchResultsTests
{
    [TestCase(0, 0, "—")]
    [TestCase(4, 0, "∞")]
    [TestCase(0, 4, "0.00")]
    [TestCase(5, 2, "2.50")]
    [SetCulture("en-US")]
    public void KillDeathRatioHandlesNoDeathsAndZeroActivity(int kills, int deaths, string expected)
    {
        Assert.AreEqual(expected, MatchResults.KillDeathRatio(kills, deaths));
    }

    [Test]
    public void TiedMapVoteKeepsEveryEligibleLeader()
    {
        CollectionAssert.AreEqual(new[] { 0, 2 }, MatchResults.VoteLeaders(new[] { 3, 2, 3 }));
    }

    [Test]
    public void NoVoteTiesOnlyTheAvailableMaps()
    {
        CollectionAssert.AreEqual(new[] { 0, 2 }, MatchResults.VoteLeaders(new[] { 0, -1, 0 }));
        Assert.IsEmpty(MatchResults.VoteLeaders(new[] { -1, -1, -1 }));
    }
}
