using NUnit.Framework;

public class SessionStatsTests
{
    private static SessionStats.MatchLine Line(string name, bool won, int points, int capshots = 0, int deaths = 0) =>
        new SessionStats.MatchLine { name = name, won = won, points = points, capshots = capshots, deaths = deaths };

    [SetUp]
    public void Fresh() => SessionStats.Use("test-" + System.Guid.NewGuid());

    [Test]
    public void SameRoom_KeepsRecord_NewRoomClearsIt()
    {
        SessionStats.Use("ROOM1");
        SessionStats.CountDuel("Ava", true);
        SessionStats.Use("ROOM1");
        Assert.AreEqual("1–0", SessionStats.Record(SessionStats.Find("Ava")));
        SessionStats.Use("ROOM2");
        Assert.IsNull(SessionStats.Find("Ava"));
        Assert.AreEqual(0, SessionStats.Matches);
    }

    [Test]
    public void Mvp_NeedsTwoMatches_AndRanksWinsThenPoints()
    {
        SessionStats.CountMatch(new[] { Line("Ava", true, 20), Line("Bo", false, 25) });
        Assert.IsNull(SessionStats.Mvp());
        SessionStats.CountMatch(new[] { Line("Ava", false, 10), Line("Bo", true, 20) });
        // One win each: Bo has more points
        Assert.AreEqual("Bo", SessionStats.Mvp().name);
        Assert.AreEqual(2, SessionStats.Find("Bo").matches);
    }

    [Test]
    public void Mvp_IsNullOnAFullTie()
    {
        SessionStats.CountMatch(new[] { Line("Ava", true, 10), Line("Bo", false, 5) });
        SessionStats.CountMatch(new[] { Line("Ava", false, 5), Line("Bo", true, 10) });
        Assert.IsNull(SessionStats.Mvp());
    }

    [Test]
    public void NemesisAndPrey_NeedTwoUp()
    {
        SessionStats.CountDuel("Ava", false);
        SessionStats.CountDuel("Ava", false);
        SessionStats.CountDuel("Bo", true);
        Assert.AreEqual("Ava", SessionStats.Nemesis("Me").name);
        Assert.IsNull(SessionStats.Prey("Me"));
        SessionStats.CountDuel("Bo", true);
        Assert.AreEqual("Bo", SessionStats.Prey("Me").name);
        Assert.AreEqual("0–2", SessionStats.Record(SessionStats.Find("Ava")));
    }

    [Test]
    public void Standings_LeaveOutPlayersWithOnlyDuels()
    {
        SessionStats.CountDuel("Ghost", true);
        SessionStats.CountMatch(new[] { Line("Ava", false, 3) });
        Assert.AreEqual(1, SessionStats.Standings().Count);
    }
}
