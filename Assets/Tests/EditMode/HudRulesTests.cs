using NUnit.Framework;
using UnityEngine;

public class HudRulesTests
{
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
    [TestCase(0.51f, HudRules.HealthState.Healthy)]
    [TestCase(0.5f, HudRules.HealthState.Low)]
    [TestCase(0.26f, HudRules.HealthState.Low)]
    [TestCase(0.25f, HudRules.HealthState.Critical)]
    [TestCase(0f, HudRules.HealthState.Critical)]
    public void StateFor_UsesHalfAndQuarter(float ratio, HudRules.HealthState expected)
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
        Assert.AreEqual(GunGameRules.Ladder.Length, HudRules.GunGameForm(GunGameRules.KillsToWin + 5));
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

    [TestCase(0, 0f, true, 1)]
    [TestCase(1, 0f, true, 2)]
    [TestCase(2, 4f, true, 3)]
    [TestCase(2, 4.01f, true, 1)]
    [TestCase(2, 0.5f, false, 0)]
    public void NextCapshotChain_CountsConsecutiveEliminations(int previous, float gap, bool capshot, int expected)
    {
        Assert.AreEqual(expected, HudRules.NextCapshotChain(previous, gap, capshot));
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
