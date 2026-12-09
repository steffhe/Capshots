using NUnit.Framework;
public class LobbyPresentationRulesTests
{
    [TestCase(4, 0, 1)]
    [TestCase(4, 1, 2)]
    [TestCase(4, 2, 3)]
    [TestCase(4, 4, 4)]
    [TestCase(1, 1, 1)]
    [TestCase(0, 0, 0)]
    public void OccupiedSquadRetainsOneInvitationBay(int capacity, int occupied, int expected)
        => Assert.AreEqual(expected, LobbyPresentationRules.VisiblePads(capacity, occupied));

    [TestCase(960f, 4, true)]
    [TestCase(1440f, 4, false)]
    [TestCase(960f, 3, true)]
    [TestCase(1440f, 3, false)]
    [TestCase(960f, 1, true)]
    [TestCase(1440f, 1, false)]
    public void FooterActionsFitAndDoNotOverlap(float width, int count, bool compact)
    {
        float w = LobbyPresentationRules.FooterActionWidth(width, count, compact);
        float previousEnd = 0f;
        for (int i = 0; i < count; i++)
        {
            float x = LobbyPresentationRules.FooterActionLeft(width, count, w, i);
            Assert.GreaterOrEqual(x, previousEnd);
            Assert.LessOrEqual(x + w, width - 17f);
            previousEnd = x + w;
        }
    }

    [Test]
    public void PortraitCameraAllowsFourPadsWithoutHorizontalClipping()
    {
        float size = LobbyPresentationRules.StageSize(4, 1.9f, 2.25f);
        Assert.GreaterOrEqual(size * 2f * 1.9f, 3f * 2.25f + 2.65f - .001f);
        Assert.Less(LobbyPresentationRules.StageSize(1, 1.9f, 2.25f), size);
    }
}
