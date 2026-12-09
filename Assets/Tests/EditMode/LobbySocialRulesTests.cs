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
}
