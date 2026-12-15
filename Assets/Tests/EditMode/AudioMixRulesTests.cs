using NUnit.Framework;

// Core/AudioMixRules: the movement-sound priority order in a busy match and the audibility cut-off
public class AudioMixRulesTests
{
    private static int Dash(AudioMixRules.Tier tier) => AudioMixRules.Priority(tier, AudioMixRules.Voice.Dash);

    [Test]
    public void Tiers_FollowTheIntendedOrder()
    {
        // Lower Unity priority is more important
        Assert.Less(Dash(AudioMixRules.Tier.NearEnemy), Dash(AudioMixRules.Tier.Own));
        Assert.Less(Dash(AudioMixRules.Tier.Own), Dash(AudioMixRules.Tier.NearTeammate));
        Assert.Less(Dash(AudioMixRules.Tier.NearTeammate), Dash(AudioMixRules.Tier.DistantEnemy));
        Assert.Less(Dash(AudioMixRules.Tier.DistantEnemy), Dash(AudioMixRules.Tier.DistantTeammate));
        foreach (AudioMixRules.Tier tier in System.Enum.GetValues(typeof(AudioMixRules.Tier)))
        {
            Assert.Less(Dash(tier), AudioMixRules.Priority(tier, AudioMixRules.Voice.Movement));
            Assert.Less(AudioMixRules.Priority(tier, AudioMixRules.Voice.Movement), AudioMixRules.Priority(tier, AudioMixRules.Voice.Hover));
            Assert.LessOrEqual(AudioMixRules.Priority(tier, AudioMixRules.Voice.Hover), 256);
        }
    }

    [Test]
    public void Classify_UsesSideDistanceAndCover()
    {
        Assert.AreEqual(AudioMixRules.Tier.Own, AudioMixRules.Classify(true, false, 0f, false));
        Assert.AreEqual(AudioMixRules.Tier.NearEnemy, AudioMixRules.Classify(false, true, 10f, false));
        Assert.AreEqual(AudioMixRules.Tier.DistantEnemy, AudioMixRules.Classify(false, true, 30f, false));
        // Behind cover an enemy at 15 m counts as 22.5 m away
        Assert.AreEqual(AudioMixRules.Tier.DistantEnemy, AudioMixRules.Classify(false, true, 15f, true));
        Assert.AreEqual(AudioMixRules.Tier.NearTeammate, AudioMixRules.Classify(false, false, 10f, false));
        Assert.AreEqual(AudioMixRules.Tier.DistantTeammate, AudioMixRules.Classify(false, false, 40f, false));
    }

    [Test]
    public void Audible_SkipsEffectivelySilentSounds()
    {
        Assert.IsTrue(AudioMixRules.Audible(.05f, 1f));
        Assert.IsFalse(AudioMixRules.Audible(.05f, 0f));
        Assert.IsFalse(AudioMixRules.Audible(.05f, .01f));
    }
}
