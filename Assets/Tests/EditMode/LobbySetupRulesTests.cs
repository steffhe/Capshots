using NUnit.Framework;

public class LobbySetupRulesTests
{
    [TestCase(false, 37, 12, 0, 37)]
    [TestCase(true, 37, 12, 0, 12)]
    [TestCase(false, 37, 12, 200, 200)]
    [TestCase(true, 37, 12, 200, 12)]
    [TestCase(false, 99, 12, 0, 50)]
    [TestCase(true, 37, 99, 0, 20)]
    public void DraftLimitPreservesIndependentValuesAndFixedObjectives(bool timed, int score, int minutes, int fixedTarget, int expected)
    {
        Assert.AreEqual(expected, LobbySetupRules.DraftLimit(timed, score, minutes, fixedTarget));
    }

    [TestCase(true, 1000f, 2)]
    [TestCase(false, 600f, 2)]
    [TestCase(false, 860f, 4)]
    public void ModeGridAdaptsToPhoneAndAvailableWidth(bool phone, float width, int expected)
    {
        Assert.AreEqual(expected, LobbySetupRules.ModeColumns(phone, width));
    }

    [TestCase(0)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(7)]
    public void SoloModesIgnoreRetainedTeamAssignments(int mode)
    {
        Assert.IsTrue(LobbySetupRules.AreEnemies(mode, 0, 1, 0, 0));
        Assert.IsTrue(LobbySetupRules.AreEnemies(mode, 0, 100, 0, 0));
        Assert.IsTrue(LobbySetupRules.AreEnemies(mode, 100, 101, 1, 1));
        Assert.IsFalse(LobbySetupRules.AreEnemies(mode, 0, 0, -1, -1));
    }

    [TestCase(1)]
    [TestCase(4)]
    [TestCase(5)]
    [TestCase(8)]
    public void TeamModesPreserveFriendlyFireProtection(int mode)
    {
        Assert.IsFalse(LobbySetupRules.AreEnemies(mode, 0, 1, 0, 0));
        Assert.IsTrue(LobbySetupRules.AreEnemies(mode, 0, 1, 0, 1));
        Assert.IsTrue(LobbySetupRules.AreEnemies(mode, 0, 1, -1, 1));
        Assert.IsFalse(LobbySetupRules.AreEnemies(mode, 0, 0, 0, 1));
    }

    [Test]
    public void OutbreakSurvivorsAreNeverEnemies()
    {
        Assert.IsFalse(LobbySetupRules.AreEnemies(6, 0, 1, 0, 1));
        Assert.IsFalse(LobbySetupRules.AreEnemies(6, 0, 100, -1, -1));
    }

    [TestCase(0, false)]
    [TestCase(2, false)]
    [TestCase(3, false)]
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
