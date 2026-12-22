using NUnit.Framework;
using UnityEngine;

public class HudRulesTests
{
    [TestCase(.42f)]
    [TestCase(-.42f)]
    public void OrbitRadar_ConnectsServiceStairsToTransferDeck(float stride)
    {
        var tread = new Vector3(3.4f, .2f, .42f);
        Assert.IsTrue(HudRules.AdjacentTread(new Vector3(0f, .2f, stride), tread, tread));
        Assert.IsFalse(HudRules.AdjacentTread(new Vector3(0f, .2f, 2f * stride), tread, tread));
        Assert.IsFalse(HudRules.AdjacentTread(new Vector3(0f, 0f, stride), tread, tread));
        float area = 0f;
        float deck = HudRules.DeckHeight(1, 3f, 3.4f * 5.4f, ref area, 0f);
        Assert.AreEqual(3f, deck);
        Assert.AreEqual(3f, HudRules.DeckHeight(1, 2.4f, 5f, ref area, deck));
        area = 0f;
        Assert.AreEqual(7.38f, HudRules.DeckHeight(2, 7.38f, 80f, ref area, 6f));
    }

    [TestCase(-4f, HudRules.FacilityDeck.Lower)]
    [TestCase(-1.6f, HudRules.FacilityDeck.Lower)]
    [TestCase(-1.5f, HudRules.FacilityDeck.Ground)]
    [TestCase(0f, HudRules.FacilityDeck.Ground)]
    [TestCase(0.75f, HudRules.FacilityDeck.Ground)]
    [TestCase(2.5f, HudRules.FacilityDeck.Upper)]
    [TestCase(5f, HudRules.FacilityDeck.Upper)]
    public void FacilityDeck_UsesElevationBands(float y, HudRules.FacilityDeck expected)
    {
        Assert.AreEqual(expected, HudRules.DeckAt(y));
    }

    [TestCase("landing", 0, true)]
    [TestCase("workshop", 0, false)]
    [TestCase("workshop", 1, true)]
    [TestCase("labs", 4, true)]
    [TestCase("labs", 10, true)]
    [TestCase("reactor", 11, true)]
    [TestCase("observatory", 8, true)]
    [TestCase("observatory", 12, true)]
    [TestCase("observatory", 13, true)]
    [TestCase("vault", 8, false)]
    [TestCase("vault", 9, true)]
    public void FacilitySector_UsesActualGateState(string sector, int gate, bool expected)
    {
        ushort mask = gate == 0 ? (ushort)0 : (ushort)(1 << gate);
        Assert.AreEqual(expected, HudRules.FacilitySectorUnlocked(sector, mask));
    }

    [Test]
    public void FacilityRooms_OpenWhenTheSquadCanWalkInAnotherWay()
    {
        ushort Doors(params int[] ids)
        {
            ushort mask = 0;
            foreach (int id in ids) mask = CoopRules.OpenDoor(mask, id);
            return mask;
        }
        // Crew Quarters and the Hub gates open: Engineering is reachable through the Hub without its own door
        Assert.IsTrue(HudRules.FacilityRoomOpen(1, Doors(2, 3)));
        Assert.IsTrue(HudRules.FacilitySectorUnlocked("workshop", Doors(2, 3)));
        Assert.IsFalse(HudRules.FacilityRoomOpen(1, Doors(2)));
        Assert.IsFalse(HudRules.FacilitySectorUnlocked("workshop", Doors(2)));
        // The Observatory through the Hub Transit, then the Biodome through its side gate
        Assert.IsTrue(HudRules.FacilityRoomOpen(6, Doors(1, 3, 12, 8)));
        Assert.IsFalse(HudRules.FacilityRoomOpen(6, Doors(1, 3, 12)));
        // A room's own door still counts, and a tunnel door only opens its tunnel
        Assert.IsTrue(HudRules.FacilityRoomOpen(4, Doors(4)));
        Assert.IsTrue(HudRules.FacilityRoomOpen(4, Doors(1, 10)));
        Assert.IsFalse(HudRules.FacilityRoomOpen(10, Doors(1, 3, 4)));
        Assert.IsTrue(HudRules.FacilityRoomOpen(0, 0));
        Assert.AreEqual(1, HudRules.FacilityReachable(0));
    }

    [TestCase(1920f, 1080f, 0f)]      // 16:9 uses the full width
    [TestCase(1728f, 1080f, 0f)]      // 16:10
    [TestCase(2520f, 1080f, 180f)]    // 21:9: 2160 wide, centred
    [TestCase(3840f, 1080f, 840f)]    // 32:9
    public void SafeInset_OnlyNarrowsVeryWideScreens(float width, float height, float expected)
    {
        Assert.AreEqual(expected, HudRules.SafeInset(width, height), 0.01f);
    }

    [Test]
    public void SafeInset_IgnoresEmptyCanvas()
    {
        Assert.AreEqual(0f, HudRules.SafeInset(0f, 0f));
        Assert.AreEqual(0f, HudRules.SafeInset(1920f, 0f));
    }

    [Test]
    public void EdgeInsets_FullSafeAreaOnlyKeepsTheUltrawideInset()
    {
        HudRules.EdgeInsets(2520f, 1080f, 2520f, 1080f, new Rect(0f, 0f, 2520f, 1080f), out float l, out float r, out float b, out float t);
        Assert.AreEqual(180f, l, 0.01f);
        Assert.AreEqual(180f, r, 0.01f);
        Assert.AreEqual(0f, b, 0.01f);
        Assert.AreEqual(0f, t, 0.01f);
    }

    [Test]
    public void EdgeInsets_ANotchPushesInInCanvasUnits()
    {
        // A 1170x540 screen behind a 2340x1080 canvas (2 units a pixel) with a 60 px notch on the left
        // and a 20 px home bar at the bottom
        HudRules.EdgeInsets(2340f, 1080f, 1170f, 540f, new Rect(60f, 20f, 1110f, 520f), out float l, out float r, out float b, out float t);
        Assert.AreEqual(120f, l, 0.01f);
        Assert.AreEqual(90f, r, 0.01f);   // the ultrawide inset (2340 is wider than 2:1) beats no cut-out
        Assert.AreEqual(40f, b, 0.01f);
        Assert.AreEqual(0f, t, 0.01f);
    }

    [Test]
    public void TouchLayout_ShrinksClustersAndClearsTheScoreStrip()
    {
        Assert.AreEqual(1f, HudRules.ClusterScale(1f, false), 0.001f);
        Assert.AreEqual(HudRules.TouchClusterScale, HudRules.ClusterScale(1f, true), 0.001f);
        // A 168 clock between two 176 sides: the buttons' inner edges sit 16 past the strip's ends
        float offset = HudRules.TopButtonOffset(168f, 176f, 45f, 16f);
        Assert.AreEqual(168f * 0.5f + 176f + 16f, offset - 45f, 0.001f);
    }

    [TestCase(1440f, 1080f)]
    [TestCase(1728f, 1080f)]
    [TestCase(1920f, 1080f)]
    [TestCase(2400f, 1080f)]
    [TestCase(2520f, 1080f)]
    [TestCase(3840f, 1080f)]
    public void TouchCenter_KeepsButtonInsideAsymmetricSafeArea(float width, float height)
    {
        Rect safe = new Rect(72f, 24f, width - 96f, height - 48f);
        float density = HudRules.TouchDensity(safe.width, safe.height);
        float radius = 105f * density;
        Vector2 at = HudRules.TouchCenter(safe, new Vector2(1f, 0f), new Vector2(-10f, 10f), 1f, radius);
        Assert.GreaterOrEqual(at.x - radius, safe.xMin - 0.01f);
        Assert.LessOrEqual(at.x + radius, safe.xMax + 0.01f);
        Assert.GreaterOrEqual(at.y - radius, safe.yMin - 0.01f);
        Assert.LessOrEqual(at.y + radius, safe.yMax + 0.01f);
    }

    [TestCase(960f, 720f)]
    [TestCase(1280f, 720f)]
    [TestCase(1440f, 900f)]
    [TestCase(1920f, 1080f)]
    public void TouchSideHudScale_ReservesSpaceForCombat(float width, float height)
    {
        float scale = HudRules.TouchSideHudScale(width, height);
        Assert.LessOrEqual(scale * 360f, width * 0.25f + 0.01f);
        Assert.LessOrEqual(scale, 0.85f);
    }

    [Test]
    public void RadarPoint_TurnsWithYouAndPinsFarThingsToTheEdge()
    {
        // Facing north (yaw 0), something 10 m north on a 40 m radar 80 units across each way: straight up, 20
        Vector2 p = HudRules.RadarPoint(new Vector2(0f, 10f), 0f, 40f, 80f, out bool edge);
        Assert.AreEqual(0f, p.x, 0.01f);
        Assert.AreEqual(20f, p.y, 0.01f);
        Assert.IsFalse(edge);
        // Facing east (yaw 90), something east is ahead (up), something north is to the left
        p = HudRules.RadarPoint(new Vector2(10f, 0f), 90f, 40f, 80f, out edge);
        Assert.AreEqual(0f, p.x, 0.01f);
        Assert.AreEqual(20f, p.y, 0.01f);
        p = HudRules.RadarPoint(new Vector2(0f, 10f), 90f, 40f, 80f, out edge);
        Assert.AreEqual(-20f, p.x, 0.01f);
        Assert.AreEqual(0f, p.y, 0.01f);
        // 80 m north-east-ish: pulled in along the same line to the edge
        p = HudRules.RadarPoint(new Vector2(40f, 80f), 0f, 40f, 80f, out edge);
        Assert.IsTrue(edge);
        Assert.AreEqual(40f, p.x, 0.01f);
        Assert.AreEqual(80f, p.y, 0.01f);
    }

    [TestCase(100f, 20f, 5)]       // five shots: five segments
    [TestCase(100f, 100f / 3f, 3)] // rounding still gives three
    [TestCase(100f, 3.4f, 0)]      // 29 shots: a smooth bar
    [TestCase(100f, 0f, 0)]        // free shots: a smooth bar
    public void EnergySegments_OnePerShotUpToTheLimit(float max, float cost, int expected)
    {
        Assert.AreEqual(expected, HudRules.EnergySegments(max, cost));
    }

    [Test]
    public void SegmentFill_ShowsTheNextShotRefilling()
    {
        // 50 energy at 20 a shot: two full segments and half of the third
        Assert.AreEqual(1f, HudRules.SegmentFill(50f, 20f, 0), 0.001f);
        Assert.AreEqual(1f, HudRules.SegmentFill(50f, 20f, 1), 0.001f);
        Assert.AreEqual(0.5f, HudRules.SegmentFill(50f, 20f, 2), 0.001f);
        Assert.AreEqual(0f, HudRules.SegmentFill(50f, 20f, 3), 0.001f);
    }

    [TestCase(1f, HudRules.HealthState.Healthy)]
    [TestCase(0.6f, HudRules.HealthState.Healthy)]
    [TestCase(0.59f, HudRules.HealthState.Low)]
    [TestCase(0.3f, HudRules.HealthState.Low)]
    [TestCase(0.29f, HudRules.HealthState.Critical)]
    [TestCase(0f, HudRules.HealthState.Critical)]
    public void StateFor_UsesSixtyAndThirtyPercent(float ratio, HudRules.HealthState expected)
    {
        Assert.AreEqual(expected, HudRules.StateFor(ratio));
    }

    [Test]
    public void OpponentLabel_OnlyClaimsALeadYouHave()
    {
        Assert.AreEqual("2ND", HudRules.OpponentLabel(5, 3));
        Assert.AreEqual("LEADER", HudRules.OpponentLabel(3, 3));
        Assert.AreEqual("LEADER", HudRules.OpponentLabel(1, 4));
        Assert.AreEqual("LEADER", HudRules.OpponentLabel(0, 0));
    }

    [Test]
    public void GunGameForm_CountsFromOneAndStopsAtTheTop()
    {
        Assert.AreEqual(1, HudRules.GunGameForm(0));
        Assert.AreEqual(1, HudRules.GunGameForm(GunGameRules.KillsPerStep - 1));
        Assert.AreEqual(2, HudRules.GunGameForm(GunGameRules.KillsPerStep));
        Assert.AreEqual(GunGameRules.Ladder.Length, HudRules.GunGameForm(GunGameRules.GunKills - 1));
        Assert.AreEqual(GunGameRules.Steps, HudRules.GunGameForm(GunGameRules.GunKills));
        Assert.AreEqual(GunGameRules.Steps, HudRules.GunGameForm(GunGameRules.KillsToWin + 5));
    }

    [TestCase(4.2f, 5)]
    [TestCase(0.01f, 1)]
    [TestCase(0f, 0)]
    [TestCase(-1f, 0)]
    public void CountdownSeconds_RoundsUp(float remaining, int expected)
    {
        Assert.AreEqual(expected, HudRules.CountdownSeconds(remaining));
    }

    [Test]
    public void TierFor_TheStrongestThingThatHappenedWins()
    {
        Assert.AreEqual(HudRules.HitTier.Shield, HudRules.TierFor(false, false, false, false));
        Assert.AreEqual(HudRules.HitTier.Hit, HudRules.TierFor(true, false, false, false));
        Assert.AreEqual(HudRules.HitTier.Head, HudRules.TierFor(true, true, false, false));
        // A shotgun blast that kills one player and grazes another's head: the kill wins
        Assert.AreEqual(HudRules.HitTier.Kill, HudRules.TierFor(true, true, true, false));
        Assert.AreEqual(HudRules.HitTier.CapshotKill, HudRules.TierFor(true, true, true, true));
    }

    [Test]
    public void ObjectiveMarker_AvoidsOverlappingPanelsAndPriorMarkers()
    {
        Rect[] panels = { new Rect(100f, -300f, 300f, 250f), new Rect(200f, -160f, 200f, 200f),
            new Rect(50f, -70f, 120f, 100f) };
        Vector2 half = new Vector2(45f, 25f);
        Vector2 at = HudRules.ObjectiveMarkerPosition(new Vector2(250f, -130f), half, new Vector2(800f, 600f), panels);
        Rect marker = new Rect(at - half, half * 2f);
        foreach (Rect panel in panels) Assert.IsFalse(marker.Overlaps(panel));
        Assert.LessOrEqual(Mathf.Abs(at.x) + half.x, 400f);
        Assert.LessOrEqual(Mathf.Abs(at.y) + half.y, 300f);
    }

    [Test]
    public void ObjectiveMarker_LeavesClearPositionUnchanged()
    {
        Vector2 desired = new Vector2(-50f, 60f);
        Assert.AreEqual(desired, HudRules.ObjectiveMarkerPosition(desired, Vector2.one * 20f,
            new Vector2(800f, 600f), new[] { new Rect(100f, 100f, 100f, 100f) }));
    }

    [TestCase(0f, 0f, 0f)]
    [TestCase(0.79f, -0.79f, 0f)]
    [TestCase(0.9f, 0f, 0.5f)]
    [TestCase(0f, -0.9f, 0.5f)]
    [TestCase(-1f, 0f, 1f)]
    [TestCase(1f, 1f, 1f)]
    public void DamageEdgeOpacity_TintsOnlyTheOuterBand(float x, float y, float expected)
    {
        Assert.AreEqual(expected, HudRules.DamageEdgeOpacity(new Vector2(x, y)), 0.0001f);
    }

    [TestCase(10f, 30f, true)]
    [TestCase(10f, 50f, false)]
    [TestCase(170f, -170f, true)]   // either side of straight behind
    [TestCase(-90f, 90f, false)]
    public void SameDirection_WrapsRoundBehind(float a, float b, bool expected)
    {
        Assert.AreEqual(expected, HudRules.SameDirection(a, b, 35f));
    }

    [TestCase(0f, 0f, 0f, 0f)]      // ahead: the arc alone
    [TestCase(90f, 0f, 1f, 0f)]
    [TestCase(-90f, 1f, 0f, 0f)]
    [TestCase(180f, 0f, 0f, 1f)]
    [TestCase(-135f, 0.7071f, 0f, 0.7071f)]
    public void DamageSides_LightTheEdgesTowardsTheHit(float bearing, float left, float right, float behind)
    {
        Vector3 sides = HudRules.DamageSides(bearing);
        Assert.AreEqual(left, sides.x, 0.001f);
        Assert.AreEqual(right, sides.y, 0.001f);
        Assert.AreEqual(behind, sides.z, 0.001f);
    }

    [Test]
    public void KillSoundFallback_OnlyWhenTheConfirmationCouldNotArrive()
    {
        // Body still there: the hit confirmation plays the sound
        Assert.IsFalse(HudRules.KillSoundFallback(false, 10f));
        // Body gone, no kill sound for a while: the kill feed plays it
        Assert.IsTrue(HudRules.KillSoundFallback(true, 10f));
        // Body gone but the confirmation's sound just played: not twice
        Assert.IsFalse(HudRules.KillSoundFallback(true, 0.05f));
    }
}
