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

    [TestCase(1.8f,2.5f,1.78f,.60f,.60f)]
    [TestCase(9f,2.9f,1.78f,.62f,.60f)]
    [TestCase(9f,3.2f,2.4f,.70f,.60f)]
    [TestCase(8f,3.2f,1.45f,.90f,.77f)]
    public void CameraFitContainsMeasuredBounds(float width,float height,float aspect,float regionWidth,float regionHeight)
    {
        float size=LobbyPresentationRules.FitSize(width,height,aspect,regionWidth,regionHeight);
        Assert.GreaterOrEqual(size*2f*aspect*regionWidth,width-.001f);
        Assert.GreaterOrEqual(size*2f*regionHeight,height-.001f);
    }

    [TestCase(-2f,-8)]
    [TestCase(0f,0)]
    [TestCase(.5f,4)]
    [TestCase(2f,8)]
    public void AimQuantizationIsBounded(float value,int expected)
        => Assert.AreEqual(expected,LobbyShowcaseRules.QuantizeAim(value));

    [Test]
    public void FormationFavorsLocalDroneWithoutEnlargingAllModels()
    {
        Assert.AreEqual(1f,LobbyShowcaseRules.FormationScale(true,1));
        Assert.Greater(LobbyShowcaseRules.FormationScale(true,4),LobbyShowcaseRules.FormationScale(false,4));
        Assert.IsFalse(LobbyShowcaseRules.ValidAim(9));
        Assert.IsFalse(LobbyShowcaseRules.ValidAim(-9));
    }

    [Test]
    public void FormationAlwaysUsesEachPadAndCentersLocalPlayer()
    {
        for (int count=1;count<=4;count++)
            for (int local=0;local<count;local++)
            {
                var used=new System.Collections.Generic.HashSet<int>();
                for (int i=0;i<count;i++) Assert.IsTrue(used.Add(LobbyShowcaseRules.FormationIndex(i,count,local)));
                Assert.AreEqual((count-1)/2,LobbyShowcaseRules.FormationIndex(local,count,local));
                foreach (int pad in used) Assert.That(pad,Is.InRange(0,count-1));
            }
    }

    [TestCase(.42f,4)]
    [TestCase(.61f,4)]
    [TestCase(.91f,3)]
    [TestCase(.91f,1)]
    public void NameplateLanesCannotOverlap(float regionWidth,int count)
    {
        const float start=.05f;
        float width=LobbyPresentationRules.NameplateWidth(regionWidth,count,.30f,.008f);
        float previousEnd=start;
        for(int i=0;i<count;i++)
        {
            float x=LobbyPresentationRules.NameplateCenter(start,regionWidth,count,i,width,i%2==0?1f:0f);
            Assert.GreaterOrEqual(x-width*.5f,previousEnd-.0001f);
            Assert.LessOrEqual(x+width*.5f,start+regionWidth+.0001f);
            previousEnd=x+width*.5f;
        }
    }

    [TestCase(-1f,0f)]
    [TestCase(.7f,0f)]
    [TestCase(1.85f,.5f)]
    [TestCase(3f,1f)]
    [TestCase(10f,1f)]
    public void LaunchLiftNeverExtendsCountdown(float elapsed,float expected)
        => Assert.AreEqual(expected,LobbyPresentationRules.LaunchProgress(elapsed),.0001f);
}
