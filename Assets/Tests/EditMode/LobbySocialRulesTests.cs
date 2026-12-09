using NUnit.Framework;
public class LobbySocialRulesTests
{
    [Test]
    public void ChatIsBoundedAndSingleLine()
    {
        Assert.AreEqual("hello world", LobbySocialRules.Clean("  hello\n\tworld  "));
        Assert.AreEqual("abc", LobbySocialRules.Clean("a\u0000b\u202ec"));
        Assert.AreEqual(120, LobbySocialRules.Clean(new string('a', 300)).Length);
        Assert.AreEqual("", LobbySocialRules.Clean(" \n "));
        Assert.AreEqual("<hello>", LobbySocialRules.Clean("<hello>")); // rendered with rich text disabled
    }

    [Test]
    public void SocialKindsAndEmoteAreBounded()
    {
        Assert.IsTrue(LobbySocialRules.ValidKind(LobbySocialRules.Message));
        Assert.IsFalse(LobbySocialRules.ValidKind(-1));
        Assert.IsFalse(LobbySocialRules.ValidKind(255));
        Assert.IsTrue(LobbyShowcaseRules.ValidAction(LobbyShowcaseRules.Cheer));
        Assert.IsTrue(LobbyShowcaseRules.NextCrouch(true, LobbyShowcaseRules.Cheer));
    }

    [Test]
    public void PlayerIdentityDoesNotDependOnNameOrRecycledActor()
    {
        Assert.IsTrue(LobbySocialRules.SameConnection(7, 19, 7, 19));
        Assert.IsFalse(LobbySocialRules.SameConnection(7, 20, 7, 19));
        Assert.IsFalse(LobbySocialRules.SameConnection(8, 19, 7, 19));
        Assert.IsFalse(LobbySocialRules.SameConnection(7, 0, 7, 0));
    }

    [Test]
    public void ChatAndActivityHaveIndependentBoundedBudgets()
    {
        Assert.IsTrue(LobbySocialRules.IsChat(LobbySocialRules.Message));
        Assert.IsFalse(LobbySocialRules.IsChat(LobbySocialRules.ReadyOn));
        Assert.IsFalse(LobbySocialRules.IsChat(LobbySocialRules.Arrival));
        Assert.Greater(LobbySocialRules.LocalChatLimit, LobbySocialRules.WireChatLimit);
        Assert.Greater(LobbySocialRules.LocalActivityLimit, LobbySocialRules.HistoryLimit);
        Assert.IsTrue(LobbySocialRules.NewEntry(4, 5));
        Assert.IsFalse(LobbySocialRules.NewEntry(4, 4));
        Assert.IsFalse(LobbySocialRules.NewEntry(4, 3));
        Assert.IsFalse(LobbySocialRules.NewEntry(0, 0));
    }
}
