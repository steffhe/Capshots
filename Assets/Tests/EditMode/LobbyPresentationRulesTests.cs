using NUnit.Framework;
public class LobbyPresentationRulesTests
{
    [TestCase(300f, 400f, 480f, 550f)]
    [TestCase(590f, 700f, 590f, 700f)]
    [TestCase(1200f, 1200f, 680f, 860f)]
    public void CosmeticPanelAdaptsBeforeScaling(float width,float height,float expectedWidth,float expectedHeight)
    {
        Assert.AreEqual(expectedWidth,LobbyPresentationRules.CosmeticPanelWidth(width));
        Assert.AreEqual(expectedHeight,LobbyPresentationRules.CosmeticPanelHeight(height));
    }

    [TestCase(1f,1f,46f)]
    [TestCase(.8f,1f,55f)]
    [TestCase(.5f,1f,88f)]
    [TestCase(.2f,.8f,88f)]
    public void CosmeticActionsGrowAtSmallerDisplayScales(float display,float fit,float expected)
    {
        Assert.AreEqual(expected,LobbyPresentationRules.CosmeticActionHeight(display,fit),.01f);
    }

    [TestCase(.4f,.8f,.6f,.2f)]
    [TestCase(-.4f,-.8f,.6f,.2f)]
    [TestCase(0f,0f,.8f,.75f)]
    public void SweptRadiusContainsOffsetSilhouetteThroughoutRotation(float cx,float cz,float ex,float ez)
    {
        float radius=LobbyPresentationRules.SweptRadius(cx,cz,ex,ez);
        foreach (int x in new[]{-1,1})
        foreach (int z in new[]{-1,1})
        for (int angle=0;angle<360;angle+=15)
        {
            double radians=angle*System.Math.PI/180;
            double px=cx+x*ex,pz=cz+z*ez;
            double rx=px*System.Math.Cos(radians)+pz*System.Math.Sin(radians);
            double rz=-px*System.Math.Sin(radians)+pz*System.Math.Cos(radians);
            Assert.LessOrEqual(System.Math.Abs(rx),radius+.0001);
            Assert.LessOrEqual(System.Math.Abs(rz),radius+.0001);
        }
    }

    [TestCase(550f,46f,true)]
    [TestCase(550f,88f,true)]
    [TestCase(600f,88f,true)]
    [TestCase(680f,88f,false)]
    [TestCase(860f,46f,false)]
    public void FooterKeepsMinimumInventoryAndSelectsCompactLayout(float height,float actionHeight,bool expectedCompact)
    {
        bool compact=LobbyPresentationRules.CompactCosmeticFooter(height,actionHeight);
        Assert.AreEqual(expectedCompact,compact);
        float inventory=height-LobbyPresentationRules.CosmeticInventoryTop-
            LobbyPresentationRules.CosmeticFooterHeight(actionHeight,compact);
        Assert.GreaterOrEqual(inventory,LobbyPresentationRules.CosmeticMinimumInventory);
    }

    [TestCase(16, 2, 3, 2, 3, 11)]
    [TestCase(4, 3, 3, 3, 1, 0)]
    [TestCase(4, 4, 7, 4, 0, 0)]
    [TestCase(4, 0, 0, 0, 0, 4)]
    public void PopulationSegmentsSeparateHumansBotsAndOpenSlots(int capacity, int humans, int bots, int expectedHumans, int expectedBots, int expectedOpen)
    {
        int humanSlots=0, botSlots=0, openSlots=0;
        for (int i=0;i<capacity;i++)
        {
            int kind=LobbyPresentationRules.PopulationSlot(i, humans, bots, capacity);
            if (kind==2) humanSlots++; else if (kind==1) botSlots++; else if (kind==0) openSlots++;
        }
        Assert.AreEqual(expectedHumans,humanSlots);
        Assert.AreEqual(expectedBots,botSlots);
        Assert.AreEqual(expectedOpen,openSlots);
        Assert.AreEqual(-1,LobbyPresentationRules.PopulationSlot(capacity,humans,bots,capacity));
    }

    [TestCase(1f, 1f, 48f)]
    [TestCase(.8f, 1f, 55f)]
    [TestCase(1f, .8f, 55f)]
    [TestCase(.5f, .8f, 60f)]
    public void TouchHeightUsesCanvasAndPanelScale(float canvas, float fit, float expected)
        => Assert.AreEqual(expected, LobbyPresentationRules.TouchHeight(canvas, fit), .001f);

    [TestCase(680f, true)]
    [TestCase(700f, true)]
    [TestCase(720f, true)]
    [TestCase(800f, false)]
    public void HostFooterKeepsUtilityRowsAndDeploySeparated(float height, bool compact)
    {
        float footer = LobbyPresentationRules.FooterHeight(height, compact);
        float statusY = LobbyPresentationRules.HostStatusY(footer);
        const float maxTouchHeight = 60f;
        Assert.GreaterOrEqual(statusY, 18f + 2 * maxTouchHeight);
        Assert.LessOrEqual(statusY + maxTouchHeight, footer - 86f);
        Assert.LessOrEqual(footer - 76f + 64f, footer);
    }

    [TestCase(4, 0, 1)]
    [TestCase(4, 1, 2)]
    [TestCase(4, 2, 3)]
    [TestCase(4, 4, 4)]
    [TestCase(1, 1, 1)]
    [TestCase(0, 0, 0)]
    public void OccupiedSquadRetainsOneInvitationBay(int capacity, int occupied, int expected)
        => Assert.AreEqual(expected, LobbyPresentationRules.VisiblePads(capacity, occupied));

    [TestCase(4, 1, true, 1)]
    [TestCase(4, 2, true, 3)]
    [TestCase(4, 3, true, 4)]
    [TestCase(4, 4, true, 4)]
    [TestCase(4, 1, false, 2)]
    [TestCase(2, 2, true, 2)]
    public void HangarRetainsHeroAndBoundedInvitationBay(int capacity, int occupied, bool immersive, int expected)
        => Assert.AreEqual(expected, LobbyPresentationRules.HangarPads(capacity, occupied, immersive));

    [TestCase(660f, 1020f, true)]
    [TestCase(1024f, 1024f, true)]
    [TestCase(1280f, 960f, false)]
    [TestCase(1920f, 1080f, false)]
    public void NarrowHangarUsesTabsInsteadOfTinyControls(float width, float height, bool expected)
        => Assert.AreEqual(expected, LobbyPresentationRules.UseLobbyTabs(width, height));

    [TestCase(false, true, 1080, true)]
    [TestCase(false, false, 600, true)]
    [TestCase(false, false, 1080, false)]
    [TestCase(true, true, 600, false)]
    public void CompactLandscapeDoesNotReplaceTabbedLayout(bool tabs, bool phone, int height, bool expected)
        => Assert.AreEqual(expected, LobbyPresentationRules.UseCompactHangar(tabs, phone, height));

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
