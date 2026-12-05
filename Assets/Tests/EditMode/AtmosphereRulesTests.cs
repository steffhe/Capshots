// Containment 09's visual identity (Core/AtmosphereRules): infection stages, area moods, machinery
// motion, the zone round the camera and the facility PA; run by Unity EditMode tests.
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class AtmosphereRulesTests
{
    [Test]
    public void InfectionStage_RisesEveryFiveWaves_UpToThree()
    {
        Assert.AreEqual(0, AtmosphereRules.InfectionStage(0));
        Assert.AreEqual(0, AtmosphereRules.InfectionStage(4));
        Assert.AreEqual(1, AtmosphereRules.InfectionStage(5));
        Assert.AreEqual(2, AtmosphereRules.InfectionStage(10));
        Assert.AreEqual(3, AtmosphereRules.InfectionStage(15));
        Assert.AreEqual(3, AtmosphereRules.InfectionStage(40));
    }

    [Test]
    public void ZoneLook_DarkAreasDimUntilPowered_AndInfectionThickensTheFog()
    {
        Color ambient = new Color(0.6f, 0.6f, 0.6f), fog = new Color(0.5f, 0.5f, 0.5f);
        AtmosphereRules.ZoneLook(ambient, fog, 0.01f, true, false, 0, out Color darkAmbient, out _, out float darkDensity);
        AtmosphereRules.ZoneLook(ambient, fog, 0.01f, true, true, 0, out Color litAmbient, out _, out float litDensity);
        Assert.Less(darkAmbient.grayscale, litAmbient.grayscale);
        Assert.Greater(darkAmbient.r, darkAmbient.b, "emergency lighting is red");
        Assert.Greater(darkDensity, litDensity);
        Assert.AreEqual(ambient, litAmbient);
        AtmosphereRules.ZoneLook(ambient, fog, 0.01f, false, false, 0, out Color brightAmbient, out _, out _);
        Assert.AreEqual(ambient, brightAmbient, "bright areas don't need power");
        AtmosphereRules.ZoneLook(ambient, fog, 0.01f, false, true, 3, out _, out Color infectedFog, out float infectedDensity);
        Assert.Greater(infectedDensity, 0.01f);
        Assert.Greater(infectedFog.r, infectedFog.g, "corruption tints the fog magenta");
    }

    [Test]
    public void RunTime_PoweredMachinesWaitThenSpinUp_FaultyOnesTwitch()
    {
        Assert.AreEqual(12f, AtmosphereRules.RunTime(KineticPower.Always, false, 0f, 12f));
        Assert.AreEqual(0f, AtmosphereRules.RunTime(KineticPower.Powered, false, 0f, 12f));
        float early = AtmosphereRules.RunTime(KineticPower.Powered, true, 1f, 12f);
        Assert.Greater(early, 0f);
        Assert.Less(early, 1f, "spinning up from rest");
        Assert.AreEqual(10f - AtmosphereRules.SpinUpSeconds / 2f, AtmosphereRules.RunTime(KineticPower.Powered, true, 10f, 12f), 1e-4f);
        // Faulty: still between bursts, then smooth once powered
        Assert.AreEqual(AtmosphereRules.RunTime(KineticPower.Faulty, false, 0f, 1.0f),
            AtmosphereRules.RunTime(KineticPower.Faulty, false, 0f, 2.0f));
        Assert.Greater(AtmosphereRules.RunTime(KineticPower.Faulty, false, 0f, 2.5f),
            AtmosphereRules.RunTime(KineticPower.Faulty, false, 0f, 2.0f));
        Assert.AreEqual(5f, AtmosphereRules.RunTime(KineticPower.Faulty, true, 1f, 5f));
    }

    [Test]
    public void Motion_SpinsSwingsAndBobs()
    {
        Assert.AreEqual(90f, AtmosphereRules.Angle(KineticMotion.Spin, 1f, 0.25f, 0f, 0f), 1e-3f);
        Assert.AreEqual(30f, AtmosphereRules.Angle(KineticMotion.Swing, 1f, 0.25f, 30f, 0f), 1e-3f);
        Assert.AreEqual(0f, AtmosphereRules.Angle(KineticMotion.Bob, 1f, 0.25f, 30f, 0f));
        Assert.AreEqual(2f, AtmosphereRules.Offset(KineticMotion.Bob, 1f, 0.25f, 2f, 0f), 1e-3f);
        Assert.AreEqual(0f, AtmosphereRules.Offset(KineticMotion.Spin, 1f, 0.25f, 2f, 0f));
        Assert.IsTrue(AtmosphereRules.TryParse("swing", "faulty", out KineticMotion m, out KineticPower p));
        Assert.AreEqual(KineticMotion.Swing, m);
        Assert.AreEqual(KineticPower.Faulty, p);
        Assert.IsFalse(AtmosphereRules.TryParse("wobble", "always", out _, out _));
    }

    [Test]
    public void ZoneAt_PicksTheSmallestZoneRoundThePoint()
    {
        var zones = new List<Bounds>
        {
            new Bounds(Vector3.zero, new Vector3(40, 20, 40)),
            new Bounds(new Vector3(5, 0, 0), new Vector3(4, 4, 4)),
        };
        Assert.AreEqual(1, AtmosphereRules.ZoneAt(zones, new Vector3(5, 0, 0)));
        Assert.AreEqual(0, AtmosphereRules.ZoneAt(zones, new Vector3(-10, 0, 0)));
        Assert.AreEqual(-1, AtmosphereRules.ZoneAt(zones, new Vector3(100, 0, 0)));
    }

    [Test]
    public void PaMessage_WarnsOfBossesAndTheFinalWave_TheSameEverywhere()
    {
        Assert.AreEqual(AtmosphereRules.BossMessage, AtmosphereRules.PaMessage(5, false, 0, 20, 5));
        Assert.AreEqual(AtmosphereRules.FinalMessage, AtmosphereRules.PaMessage(20, true, 3, 20, 5));
        Assert.AreEqual(AtmosphereRules.BossMessage, AtmosphereRules.PaMessage(20, true, 3, 0, 5), "endless has no final wave");
        Assert.AreEqual(AtmosphereRules.PaMessage(3, false, 0, 20, 5), AtmosphereRules.PaMessage(3, false, 0, 20, 5));
        Assert.AreNotEqual(AtmosphereRules.PaMessage(2, false, 0, 20, 5), AtmosphereRules.PaMessage(2, true, 0, 20, 5));
        Assert.IsFalse(string.IsNullOrEmpty(AtmosphereRules.PaMessage(0, false, 0, 20, 5)));
    }
    [Test]
    public void FacilityPresentationMoodPrioritizesEvacuationAndCriticalCombat()
    {
        Assert.AreEqual(FacilityMood.Quiet, AtmosphereRules.Mood(false, true, false, false, false));
        Assert.AreEqual(FacilityMood.Combat, AtmosphereRules.Mood(true, false, false, false, false));
        Assert.AreEqual(FacilityMood.Critical, AtmosphereRules.Mood(true, true, false, false, false));
        Assert.AreEqual(FacilityMood.Critical, AtmosphereRules.Mood(true, false, true, false, false));
        Assert.AreEqual(FacilityMood.Critical, AtmosphereRules.Mood(true, false, false, false, true));
        Assert.AreEqual(FacilityMood.Evacuation, AtmosphereRules.Mood(false, false, false, true, false));
    }

    [Test]
    public void FacilityEntranceStylesAndStartupEnvelopeAreStable()
    {
        Assert.AreEqual(FacilityEntrance.Vent, AtmosphereRules.Entrance(1));
        Assert.AreEqual(FacilityEntrance.Pod, AtmosphereRules.Entrance(4));
        Assert.AreEqual(FacilityEntrance.Fabricator, AtmosphereRules.Entrance(5));
        Assert.AreEqual(FacilityEntrance.Hatch, AtmosphereRules.Entrance(0));
        Assert.AreEqual(0f, AtmosphereRules.StartupGlow(0f));
        Assert.Greater(AtmosphereRules.StartupGlow(0.6f), 0.9f);
        Assert.AreEqual(0f, AtmosphereRules.StartupGlow(4f));
        StringAssert.Contains("WARDEN", AtmosphereRules.BossWarning(BossVariant.Warden));
        StringAssert.Contains("CAPSHOT", AtmosphereRules.BossTactic(BossVariant.PatientZero));
    }
}
