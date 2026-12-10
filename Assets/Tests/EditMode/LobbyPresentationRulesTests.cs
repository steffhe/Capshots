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

    [TestCase(0f,0f)]
    [TestCase(.5f,.25f)]
    [TestCase(1f,1f)]
    [TestCase(2f,1f)]
    public void DepartureLiftIsBoundedAndAccelerates(float progress,float expected)
        => Assert.AreEqual(expected,LobbyPresentationRules.DepartureLift(progress),.0001f);

    [Test]
    public void DepartureEndpointsEncloseEveryScaledIntermediateCorner()
    {
        const float tangent=.65f;
        var y=new LobbyPresentationRules.PerspectiveAxis(.22f,.95f,tangent);
        foreach(float lift in new[]{0f,1f})
        foreach(float cornerY in new[]{-.9f,1.4f})
        foreach(float cornerZ in new[]{-.8f,.8f})
        {
            float scale=1.16f+(LobbyPresentationRules.DepartureFinalScale-1.16f)*lift;
            y.Add(1.08f+cornerY*scale+LobbyPresentationRules.DepartureHeight*lift,
                -.68f+cornerZ*scale+LobbyPresentationRules.DepartureDepth*lift);
        }
        float d=y.MinimumDistance+.1f,cy=y.Center(d);
        for(int i=0;i<=100;i++)
        foreach(float cornerY in new[]{-.9f,1.4f})
        foreach(float cornerZ in new[]{-.8f,.8f})
        {
            float lift=LobbyPresentationRules.DepartureLift(i/100f);
            float scale=1.16f+(LobbyPresentationRules.DepartureFinalScale-1.16f)*lift;
            float p=1.08f+cornerY*scale+LobbyPresentationRules.DepartureHeight*lift;
            float z=-.68f+cornerZ*scale+LobbyPresentationRules.DepartureDepth*lift;
            Assert.That(.5f+(p-cy)/(2*tangent*(d+z)),Is.InRange(.2199f,.9501f));
        }
    }

    [TestCase(1f,2f,.10f,false,false)]
    [TestCase(1.98f,2f,.10f,false,true)]
    [TestCase(1f,2f,.43f,false,true)]
    [TestCase(1f,2f,0f,true,true)]
    public void ArrivalRevealWaitsForCameraOrBoundedDeadline(float current,float target,float elapsed,bool immediate,bool expected)
        => Assert.AreEqual(expected,LobbyPresentationRules.ArrivalCameraReady(current,target,elapsed,immediate));

    [Test]
    public void PerspectiveSphereIntervalContainsRotatedSurface()
    {
        LobbyPresentationRules.ProjectSphere(.8f,3.1f,.7f,.9f,out float left,out float right);
        for(int i=0;i<360;i++)
        {
            double t=i*System.Math.PI/180;
            float x=.8f+.7f*(float)System.Math.Cos(t),z=3.1f+.7f*(float)System.Math.Sin(t);
            Assert.That(.5f+x/(2f*.9f*z),Is.InRange(left-.0001f,right+.0001f));
        }
    }

    [TestCase(.40f,.48f,0f)]
    [TestCase(.50f,.49f,.144f)]
    [TestCase(.70f,.30f,.65f)]
    public void ProjectedGapCorrectionOnlyWidensOverlappingNeighbors(float leftRight,float rightLeft,float expected)
        => Assert.AreEqual(expected,LobbyPresentationRules.ProjectedGapAdjustment(leftRight,rightLeft,.008f,5f,.8f),.0001f);

    [Test]
    public void SquadTimelineIsContinuousAndRetargetableWithoutEndpointSnap()
    {
        float duration=LobbyPresentationRules.SquadTransitionSeconds;
        Assert.AreEqual(0f,LobbyPresentationRules.SquadTransitionProgress(0f));
        Assert.AreEqual(.5f,LobbyPresentationRules.SquadTransitionProgress(duration*.5f),.0001f);
        Assert.AreEqual(1f,LobbyPresentationRules.SquadTransitionProgress(duration));
        Assert.AreEqual(1f,LobbyPresentationRules.SquadTransitionProgress(duration*2f));
        float previous=0f;
        for(int i=1;i<=120;i++)
        {
            float progress=LobbyPresentationRules.SquadTransitionProgress(i*duration/120f);
            Assert.GreaterOrEqual(progress,previous);
            Assert.Less(progress-previous,.013f);
            previous=progress;
        }
    }

    [Test]
    public void HeroOccupancyTargetsDoNotForceTheSoloCameraToSquadDistance()
    {
        float previous=0f;
        for(int count=1;count<=4;count++)
        {
            float preferred=LobbyPresentationRules.PreferredHeroDistance(2f,.2f,.6f,.8f,count);
            Assert.Greater(preferred,previous);
            previous=preferred;
        }
    }

    [TestCase(.42f,.97f,.22f,.95f,1.78f,1)]
    [TestCase(.42f,.97f,.22f,.95f,1.78f,2)]
    [TestCase(.42f,.97f,.22f,.95f,1.78f,3)]
    [TestCase(.42f,.97f,.22f,.95f,1.78f,4)]
    [TestCase(.045f,.955f,.15f,.92f,1.9f,4)]
    [TestCase(.42f,.97f,.22f,.95f,2.4f,4)]
    public void ExactPerspectiveFitKeepsAllCornersInsideOffCenterViewport(float left,float right,float bottom,float top,float aspect,int players)
    {
        const float tangent=.5773503f;
        var points=new System.Collections.Generic.List<UnityEngine.Vector3>();
        var x=new LobbyPresentationRules.PerspectiveAxis(left,right,tangent*aspect);
        var y=new LobbyPresentationRules.PerspectiveAxis(bottom,top,tangent);
        for(int i=0;i<players;i++)
        {
            float home=(i-(players-1)*.5f)*1.98f;
            float depth=i==(players-1)/2?-.68f:.8f;
            // Include the start and destination of a formation move, a tall cap and a jump.
            foreach(float offset in new[]{-.38f,0f})
            foreach(float dx in new[]{-.85f,.85f})
            foreach(float dy in new[]{.08f,2.75f})
            foreach(float dz in new[]{-.65f,.65f})
            {
                var p=new UnityEngine.Vector3(home+offset+dx,dy,depth+dz);
                points.Add(p);x.Add(p.x,p.z);y.Add(p.y,p.z);
            }
        }
        float distance=System.Math.Max(x.MinimumDistance,y.MinimumDistance)+.04f;
        foreach(float extra in new[]{0f,1f,3f})
        {
            float d=distance+extra;
            // Even a center inherited from a much earlier camera must be clamped.
            float cx=x.ClampCenter(-100f,d),cy=y.ClampCenter(100f,d);
            foreach(var p in points)
            {
                float z=d+p.z;
                Assert.Greater(z,0f);
                Assert.That(.5f+(p.x-cx)/(2*tangent*aspect*z),Is.InRange(left-.0001f,right+.0001f));
                Assert.That(.5f+(p.y-cy)/(2*tangent*z),Is.InRange(bottom-.0001f,top+.0001f));
            }
        }
    }

    [Test]
    public void SphereFitContainsWeaponSurfaceAndIsTighterThanBoundingCube()
    {
        const float tangent=.75f,left=.43f,right=.96f;
        var sphere=new LobbyPresentationRules.PerspectiveAxis(left,right,tangent);
        var cube=new LobbyPresentationRules.PerspectiveAxis(left,right,tangent);
        sphere.AddSphere(.3f,-.2f,.8f);
        foreach(float x in new[]{-.5f,1.1f})
        foreach(float z in new[]{-1f,.6f}) cube.Add(x,z);
        Assert.Less(sphere.MinimumDistance,cube.MinimumDistance);
        float d=sphere.MinimumDistance+.05f,c=sphere.Center(d);
        for(int i=0;i<360;i++)
        {
            double angle=i*System.Math.PI/180;
            float x=.3f+.8f*(float)System.Math.Cos(angle),z=-.2f+.8f*(float)System.Math.Sin(angle);
            Assert.That(.5f+(x-c)/(2*tangent*(d+z)),Is.InRange(left-.0001f,right+.0001f));
        }
    }

    [TestCase(1f,.8f,-26f,26f)]
    [TestCase(-.4f,-.9f,-4f,22f)]
    [TestCase(.8f,0f,-3f,3f)]
    public void LimitedYawEnvelopeContainsEveryIntermediateAngle(float x,float z,float start,float end)
    {
        LobbyPresentationRules.YawRange(x,z,start,end,out float min,out float max);
        for(float angle=start;angle<=end;angle+=.1f)
        {
            double radians=angle*System.Math.PI/180;
            double p=x*System.Math.Cos(radians)+z*System.Math.Sin(radians);
            Assert.That(p,Is.InRange((double)min-.0001,(double)max+.0001));
        }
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
    [TestCase(4, 2, true, 2)]
    [TestCase(4, 3, true, 3)]
    [TestCase(4, 4, true, 4)]
    [TestCase(4, 1, false, 2)]
    [TestCase(2, 2, true, 2)]
    public void HangarFramesOccupiedBaysInImmersiveView(int capacity, int occupied, bool immersive, int expected)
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
