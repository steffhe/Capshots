using System;
using NUnit.Framework;

public class FriendRulesTests
{
    [Test]
    public void TagName_KeepsSafeCharactersAndJoinsWords()
    {
        Assert.AreEqual("Hover_Pilot", FriendRules.TagName("  Hover Pilot "));
        Assert.AreEqual("Zap-9", FriendRules.TagName("<Zap-9>"));
        Assert.AreEqual("Pilot", FriendRules.TagName("<<>>"));
        Assert.AreEqual("Pilot", FriendRules.TagName(null));
        Assert.AreEqual(FriendRules.MaxTagName, FriendRules.TagName(new string('a', 40)).Length);
    }

    [Test]
    public void NormalizeTag_RequiresNameAndNumber()
    {
        Assert.AreEqual("Zap#1234", FriendRules.NormalizeTag(" Zap#1234 "));
        Assert.IsNull(FriendRules.NormalizeTag("Zap"));
        Assert.IsNull(FriendRules.NormalizeTag("#1234"));
        Assert.IsNull(FriendRules.NormalizeTag("Zap#"));
        Assert.IsNull(FriendRules.NormalizeTag("Zap#12a4"));
        Assert.IsNull(FriendRules.NormalizeTag("Z ap#1234"));
    }

    [Test]
    public void DisplayName_DropsNumberAndUnderscores()
    {
        Assert.AreEqual("Hover Pilot", FriendRules.DisplayName("Hover_Pilot#0042"));
    }

    [Test]
    public void IsOnline_ExpiresStalePresence()
    {
        DateTime now = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        Assert.IsTrue(FriendRules.IsOnline(true, now.AddMinutes(-2), now));
        Assert.IsFalse(FriendRules.IsOnline(true, now.AddMinutes(-30), now));
        Assert.IsFalse(FriendRules.IsOnline(false, now, now));
    }

    [Test]
    public void CanJoin_NeedsOpenRoomOnSameBuild()
    {
        Assert.IsTrue(FriendRules.CanJoin(true, FriendRules.StatusMatch, "KXQT", "1.0", "1.0", true, 3, 8));
        Assert.IsTrue(FriendRules.CanJoin(true, FriendRules.StatusLobby, "KXQT", "1.0", "1.0", true, 3, 8));
        Assert.IsFalse(FriendRules.CanJoin(true, FriendRules.StatusMenu, "KXQT", "1.0", "1.0", true, 3, 8));
        Assert.IsFalse(FriendRules.CanJoin(true, FriendRules.StatusMatch, "KXQT", "1.1", "1.0", true, 3, 8));
        Assert.IsFalse(FriendRules.CanJoin(true, FriendRules.StatusMatch, "KXQT", "1.0", "1.0", false, 3, 8));
        Assert.IsFalse(FriendRules.CanJoin(true, FriendRules.StatusMatch, "KXQT", "1.0", "1.0", true, 8, 8));
        Assert.IsFalse(FriendRules.CanJoin(false, FriendRules.StatusMatch, "KXQT", "1.0", "1.0", true, 3, 8));
        Assert.IsFalse(FriendRules.CanJoin(true, FriendRules.StatusMatch, null, "1.0", "1.0", true, 3, 8));
    }

    [Test]
    public void StatusText_DescribesActivity()
    {
        DateTime now = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        Assert.AreEqual("CAP GRAB  /  OFFICE  /  3/8", FriendRules.StatusText(true, FriendRules.StatusMatch, "CAP GRAB", "Office", 3, 8, true, now, now));
        Assert.AreEqual("IN MENU", FriendRules.StatusText(true, FriendRules.StatusMenu, null, null, 0, 0, true, now, now));
        Assert.AreEqual("OFFLINE  /  2 H AGO", FriendRules.StatusText(false, FriendRules.StatusMenu, null, null, 0, 0, true, now.AddHours(-2), now));
        StringAssert.EndsWith("OTHER VERSION", FriendRules.StatusText(true, FriendRules.StatusLobby, null, null, 2, 8, false, now, now));
    }
}
