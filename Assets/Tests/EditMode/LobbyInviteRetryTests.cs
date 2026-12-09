using NUnit.Framework;
public class LobbyInviteRetryTests
{
    [TestCase(true,false,1,0f,4f)]
    [TestCase(true,false,5,16f,4f)]
    [TestCase(true,false,6,20f,0f)]
    [TestCase(true,false,2,21f,0f)]
    [TestCase(false,true,1,0f,2f)]
    [TestCase(false,true,2,2f,0f)]
    [TestCase(false,false,1,0f,0f)]
    [TestCase(true,false,0,0f,0f)]
    [TestCase(true,false,1,-1f,0f)]
    public void RetryOnlyTransientNamedRoomFailures(bool closed, bool missing, int attempts, float elapsed, float expected)
        => Assert.AreEqual(expected, LobbyInviteRetry.Delay(closed, missing, attempts, elapsed));

    [Test]
    public void RepeatedDeploymentAndReturnKeepInviteAndDiscovery()
    {
        const string code = "KXQT";
        string url = RoomCodes.InviteLink("https://steffhe.github.io/Capshots/", code, "eu");
        int flags = LobbyRules.EnterDedicated(LobbyRules.FriendsLobby);
        for (int i = 0; i < 10; i++)
        {
            int playing = LobbyRules.WithTransition(LobbyRules.AfterVote(flags), true);
            Assert.IsTrue(LobbyRules.RecoverToLobby(playing, false, false, false));
            Assert.IsFalse(LobbyRules.NeedsReadyUp(playing));
            Assert.IsTrue(LobbyRules.IsUnlisted(playing));
            playing = LobbyRules.WithTransition(playing, false);
            Assert.IsFalse(LobbyRules.RecoverToLobby(playing, false, false, false));
            flags = LobbyRules.NextLobby(playing);
            Assert.AreEqual(i + 1, LobbyRules.Generation(flags));
            Assert.AreEqual(code, RoomCodes.FromUrl(url));
            Assert.AreEqual("eu", RoomCodes.RegionFromUrl(url));
            Assert.IsNotNull(InviteQr.Encode(url));
        }
    }
}
