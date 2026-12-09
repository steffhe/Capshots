using NUnit.Framework;

public class LobbySetupRulesTests
{
    [TestCase(1, true)]
    [TestCase(4, true)]
    [TestCase(5, true)]
    [TestCase(8, true)]
    [TestCase(6, false)]
    [TestCase(7, false)]
    public void TeamsFollowActualModes(int mode, bool teams)
    {
        Assert.AreEqual(teams, LobbySetupRules.IsTeamMode(mode));
    }

    [Test]
    public void PreferencesAreHonoredWhenBalanced()
    {
        CollectionAssert.AreEqual(new[] { 1, 0, 1, 0 }, LobbySetupRules.AssignTeams(new[] { 1, 0, 1, -1 }));
        CollectionAssert.AreEqual(new[] { 1, 1, 0 }, LobbySetupRules.AssignTeams(new[] { 1, 1, 1 }));
    }

    [Test]
    public void AllPreferenceCombinationsRemainBalanced()
    {
        for (int size = 1; size <= 8; size++)
        {
            int combinations = 1;
            for (int i = 0; i < size; i++) combinations *= 3;
            for (int pattern = 0; pattern < combinations; pattern++)
            {
                var preferences = new int[size];
                int value = pattern;
                for (int i = 0; i < size; i++) { preferences[i] = value % 3 - 1; value /= 3; }
                int blue = 0, red = 0;
                foreach (int team in LobbySetupRules.AssignTeams(preferences))
                {
                    Assert.That(team, Is.InRange(0, 1));
                    if (team == 0) blue++; else red++;
                }
                Assert.LessOrEqual(System.Math.Abs(blue - red), 1);
            }
        }
    }

    [Test]
    public void LimitsStayWithinExistingMenuBounds()
    {
        Assert.AreEqual(3, LobbySetupRules.BotLimit(true, 4));
        Assert.AreEqual(1, LobbySetupRules.BotLimit(false, 2));
        Assert.AreEqual(7, LobbySetupRules.BotLimit(false, 16));
        Assert.AreEqual(20, LobbySetupRules.ClampLimit(55, true));
        Assert.AreEqual(50, LobbySetupRules.ClampLimit(55, false));
        Assert.IsFalse(LobbySetupRules.ValidPvP(6));
        Assert.IsFalse(LobbySetupRules.ValidTeam(2));
    }
}
