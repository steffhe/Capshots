using NUnit.Framework;

public class ProfileDataTests
{
    [Test]
    public void XpToNextLevel_GrowsEachLevel()
    {
        Assert.AreEqual(2000, ProfileData.XpToNextLevel(0));
        Assert.AreEqual(2200, ProfileData.XpToNextLevel(1));
        Assert.AreEqual(2400, ProfileData.XpToNextLevel(2));
    }

    [Test]
    public void AddXp_BelowThreshold_DoesNotLevelUp()
    {
        ProfileData profile = new ProfileData();

        Assert.AreEqual(0, profile.AddXp(1999));
        Assert.AreEqual(0, profile.level);
        Assert.AreEqual(1999, profile.xp);
    }

    [Test]
    public void AddXp_ReachingThreshold_LevelsUpAndCarriesOverTheRest()
    {
        ProfileData profile = new ProfileData();

        Assert.AreEqual(1, profile.AddXp(2100));
        Assert.AreEqual(1, profile.level);
        Assert.AreEqual(100, profile.xp);
    }

    [Test]
    public void AddXp_CanGainSeveralLevelsAtOnce()
    {
        ProfileData profile = new ProfileData();

        // 2000 for level 1, then 2200 for level 2
        Assert.AreEqual(2, profile.AddXp(4200));
        Assert.AreEqual(2, profile.level);
        Assert.AreEqual(0, profile.xp);
    }

    [Test]
    public void WeaponMasteryIsIndependentAndCapshotsCountDouble()
    {
        var profile = new ProfileData();
        profile.mastery = null;
        for (int i = 0; i < 4; i++) Assert.IsFalse(profile.Mastery.Record("Pistol", true));
        Assert.IsTrue(profile.Mastery.Record("Pistol", true));
        Assert.AreEqual(2, profile.Mastery.Level(WeaponMastery.Slot("Pistol")));
        Assert.AreEqual(1, profile.Mastery.Level(WeaponMastery.Slot("Shotgun")));
        Assert.IsFalse(profile.Mastery.Record("SNATCH", true));
        Assert.AreEqual(10, profile.Mastery.Points(WeaponMastery.Slot("Pistol")));
    }

    [Test]
    public void AssistRequiresMeaningfulRecentDamage()
    {
        Assert.IsTrue(AssistRules.Qualifies(200, 1000, 8));
        Assert.IsFalse(AssistRules.Qualifies(199, 1000, 2));
        Assert.IsFalse(AssistRules.Qualifies(200, 1000, 8.01f));
        Assert.IsFalse(AssistRules.Qualifies(200, 1000, -1));
    }

    [Test]
    public void NewProfile_HasDefaultSensitivity()
    {
        ProfileData profile = new ProfileData();

        Assert.AreEqual(60f, profile.xsens);
        Assert.AreEqual(60f, profile.ysens);
    }
}
