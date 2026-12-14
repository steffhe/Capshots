using NUnit.Framework;

public class CloudProfileRulesTests
{
    [Test]
    public void MergeKeepsTheFurtherProgressAndHigherTotals()
    {
        ProfileData local = new ProfileData { level = 4, xp = 100 };
        local.stats.kills = 50;
        local.stats.matches = 3;
        local.Mastery.kills[1] = 20;
        ProfileData cloud = new ProfileData { level = 6, xp = 10, completedRangeDrill = true };
        cloud.stats.kills = 30;
        cloud.stats.matches = 9;
        cloud.Mastery.kills[1] = 5;
        cloud.Mastery.capshots[2] = 7;

        ProfileMerge.Merge(local, cloud);

        Assert.AreEqual(6, local.level);
        Assert.AreEqual(10, local.xp);
        Assert.AreEqual(50, local.stats.kills);
        Assert.AreEqual(9, local.stats.matches);
        Assert.AreEqual(20, local.Mastery.kills[1]);
        Assert.AreEqual(7, local.Mastery.capshots[2]);
        Assert.IsTrue(local.completedRangeDrill);
    }

    [Test]
    public void MergeIsTheSameWhicheverSideIsLocal()
    {
        ProfileData a = new ProfileData { level = 3, xp = 900 };
        ProfileData b = new ProfileData { level = 3, xp = 400, wonPractice = true };
        ProfileData a2 = new ProfileData { level = 3, xp = 900 };
        ProfileData b2 = new ProfileData { level = 3, xp = 400, wonPractice = true };
        ProfileMerge.Merge(a, b);
        ProfileMerge.Merge(b2, a2);
        Assert.AreEqual(UnityEngine.JsonUtility.ToJson(a), UnityEngine.JsonUtility.ToJson(b2));
    }

    [Test]
    public void PicksFollowTheNewestChangeUnlessTheCloudIsPreferred()
    {
        ProfileData local = new ProfileData { username = "OLD", hat = 1, picksUtc = 10 };
        ProfileData cloud = new ProfileData { username = "NEW", hat = 2, picksUtc = 20 };
        ProfileMerge.Merge(local, cloud);
        Assert.AreEqual("NEW", local.username);
        Assert.AreEqual(2, local.hat);

        ProfileData device = new ProfileData { username = "DEVICE", face = 3, picksUtc = 99 };
        ProfileData account = new ProfileData { username = "ACCOUNT", face = 1, picksUtc = 5 };
        ProfileMerge.Merge(device, account);
        Assert.AreEqual("DEVICE", device.username);
        ProfileMerge.Merge(device, account, true);
        Assert.AreEqual("ACCOUNT", device.username);
        Assert.AreEqual(1, device.face);
    }

    [Test]
    public void OutbreakRecordsMergeMasksFastestTimesAndReceipts()
    {
        ProfileData local = new ProfileData();
        local.outbreak.containmentArchive = 0b000011;
        local.outbreak.fastestExtractionHard = 300;
        local.outbreak.Receipt(1).clearedWave = 4;
        ProfileData cloud = new ProfileData();
        cloud.outbreak.containmentArchive = 0b110000;
        cloud.outbreak.fastestExtractionHard = 250;
        cloud.outbreak.fastestExtractionCasual = 400;
        cloud.outbreak.Receipt(1).clearedWave = 6;
        cloud.outbreak.Receipt(2).bosses = 1;
        local.outbreak.containmentRecordsVersion = cloud.outbreak.containmentRecordsVersion = OutbreakRecords.ContainmentRecordsVersion;

        ProfileMerge.Merge(local, cloud);

        Assert.AreEqual(0b110011, local.outbreak.containmentArchive);
        Assert.AreEqual(250, local.outbreak.fastestExtractionHard);
        Assert.AreEqual(400, local.outbreak.fastestExtractionCasual);
        Assert.AreEqual(2, local.outbreak.containmentReceipts.Count);
        Assert.AreEqual(6, local.outbreak.Receipt(1).clearedWave);
    }

    [Test]
    public void LegacyContainmentBestsAreResetOnBothSidesOfAMerge()
    {
        ProfileData local = new ProfileData();
        local.outbreak.containmentBestNormal = 20;
        local.outbreak.extractionHard = 2;
        ProfileData cloud = new ProfileData();
        cloud.outbreak.containmentBestHard = 14;
        cloud.outbreak.fastestExtractionHard = 900;

        ProfileMerge.Merge(local, cloud);

        Assert.AreEqual(0, local.outbreak.containmentBestNormal);
        Assert.AreEqual(0, local.outbreak.containmentBestHard);
        Assert.AreEqual(0, local.outbreak.fastestExtractionHard);
        Assert.AreEqual(2, local.outbreak.extractionHard, "unlock counts are kept");
        Assert.AreEqual(OutbreakRecords.ContainmentRecordsVersion, local.outbreak.containmentRecordsVersion);
        local.outbreak.RecordContainmentWave(CoopDifficulty.Normal, false, 9);
        local.outbreak.ResetLegacyContainmentRecords();
        Assert.AreEqual(9, local.outbreak.containmentBestNormal, "a reset profile keeps new records");
    }

    [Test]
    public void ChallengesTakeTheNewerDayOrTheHigherProgress()
    {
        ProfileData local = new ProfileData();
        local.challenges.Refresh(100);
        local.challenges.dailyProgress[0] = 2;
        ProfileData cloud = new ProfileData();
        cloud.challenges.Refresh(100);
        cloud.challenges.dailyProgress[0] = 1;
        cloud.challenges.dailyProgress[1] = 3;
        ProfileMerge.Merge(local, cloud);
        Assert.AreEqual(2, local.challenges.dailyProgress[0]);
        Assert.AreEqual(3, local.challenges.dailyProgress[1]);

        ProfileData newer = new ProfileData();
        newer.challenges.Refresh(101);
        ProfileMerge.Merge(local, newer);
        Assert.AreEqual(101, local.challenges.day);
        Assert.AreEqual(0, local.challenges.dailyProgress[0]);
    }

    [Test]
    public void ANewDevicesFirstSessionFlowIsNotCopiedIntoAnAccount()
    {
        ProfileData guest = new ProfileData { newPlayerFlow = true };
        ProfileData account = new ProfileData();
        account.stats.matches = 40;
        ProfileMerge.Merge(guest, account, true);
        Assert.IsFalse(guest.newPlayerFlow);
    }

    [Test]
    public void AccountRulesMatchUnityAuthentication()
    {
        Assert.IsNull(AccountRules.Check("drone_pilot", "Capshot1!"));
        Assert.IsNotNull(AccountRules.Check("ab", "Capshot1!"));
        Assert.IsNotNull(AccountRules.Check("drone pilot", "Capshot1!"));
        Assert.IsNotNull(AccountRules.Check("drone_pilot", "capshot1!"));
        Assert.IsNotNull(AccountRules.Check("drone_pilot", "Capshot!!"));
        Assert.IsNotNull(AccountRules.Check("drone_pilot", "Cap1!"));
    }

    [Test]
    public void GoogleAccountsAreNamedByTheirEmail()
    {
        string payload = System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("{\"email\":\"pilot@example.com\",\"name\":\"Pilot\"}"))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        Assert.AreEqual("pilot@example.com", AccountRules.TokenName("header." + payload + ".signature"));
        Assert.AreEqual("Google account", AccountRules.TokenName("not a token"));
    }

    [Test]
    public void SettingsHashIsStable()
    {
        Assert.AreEqual(CloudSettingsRules.Hash("abc"), CloudSettingsRules.Hash("abc"));
        Assert.AreNotEqual(CloudSettingsRules.Hash("abc"), CloudSettingsRules.Hash("abd"));
    }
}
