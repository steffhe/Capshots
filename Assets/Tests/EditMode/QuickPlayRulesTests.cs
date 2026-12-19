using System.Collections.Generic;
using NUnit.Framework;

public class QuickPlayRulesTests
{
    [Test]
    public void QuickPlaySkipsCachedRoomsUntilCurrentDiscoveryPublishes()
    {
        object oldRunner = new object();
        object current = new object();
        Assert.IsFalse(QuickPlayRules.CanUseRoomList(null, null, true));
        Assert.IsFalse(QuickPlayRules.CanUseRoomList(current, null, true));
        Assert.IsFalse(QuickPlayRules.CanUseRoomList(current, oldRunner, true));
        Assert.IsFalse(QuickPlayRules.CanUseRoomList(current, current, false));
        Assert.IsTrue(QuickPlayRules.CanUseRoomList(current, current, true));
    }

    private static QuickPlayRules.Room Room(string name, int players, bool browser = false, bool lobby = false, bool open = true, int max = 10)
    {
        return new QuickPlayRules.Room { Name = name, Players = players, MaxPlayers = max, Open = open, BrowserHost = browser, Lobby = lobby };
    }

    [Test]
    public void Order_PrefersWindowsHostsThenRunningMatchesThenFullest()
    {
        var rooms = new List<QuickPlayRules.Room>
        {
            Room("WEBB", 8, browser: true),
            Room("LOBY", 9, lobby: true),
            Room("FEWW", 2),
            Room("MANY", 6),
        };
        CollectionAssert.AreEqual(new[] { "MANY", "FEWW", "LOBY", "WEBB" }, QuickPlayRules.Order(rooms));
    }

    [Test]
    public void Order_LeavesOutFullAndClosedRooms()
    {
        var rooms = new List<QuickPlayRules.Room>
        {
            Room("FULL", 10),
            Room("SHUT", 3, open: false),
            Room("", 3),
            Room("OKAY", 3),
        };
        CollectionAssert.AreEqual(new[] { "OKAY" }, QuickPlayRules.Order(rooms));
        Assert.AreEqual(0, QuickPlayRules.Order(null).Count);
    }
}
