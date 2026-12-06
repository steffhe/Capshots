using NUnit.Framework;

// Mid-match team balancing (TeamBalance)
public class TeamBalanceTests
{
    [Test]
    public void OnlyAGapOfTwoMovesAnyone()
    {
        Assert.IsFalse(TeamBalance.ShouldMove(4, 4, false, 0));
        Assert.IsFalse(TeamBalance.ShouldMove(4, 3, false, 0), "an odd player count stays");
        Assert.IsTrue(TeamBalance.ShouldMove(4, 2, false, 0));
        Assert.IsFalse(TeamBalance.ShouldMove(2, 4, false, 0), "the smaller team never gives players away");
    }

    [Test]
    public void BotsMoveBeforePeople()
    {
        Assert.IsTrue(TeamBalance.ShouldMove(5, 2, true, 1));
        Assert.IsFalse(TeamBalance.ShouldMove(5, 2, false, 1), "wait for the bot");
        Assert.IsTrue(TeamBalance.ShouldMove(5, 2, false, 0));
    }
}
