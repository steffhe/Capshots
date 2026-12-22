using System.Collections.Generic;
using Fusion;
using UnityEngine;

// Daily and weekly challenges and lifetime statistics (Core/Challenges.cs): the local player's own
// kills, deaths, caps, captured points, finished matches and wins are counted into their saved
// profile, and a completed challenge pays its XP at once. A finished match also adds its result to the
// profile's recent form and counts it as played with each other human (Data.RecordPlayedWith). Local only (every player counts their own),
// nothing networked; the shooting range doesn't count.
public partial class Manager
{
    // Realtime the local player started playing the current match (-1 when not playing)
    private float playingSince = -1f;
    private float previousMatchSeconds;
    private float ActiveMatchSeconds => previousMatchSeconds +
        (playingSince < 0f ? 0f : Mathf.Max(0f, Time.realtimeSinceStartup - playingSince));

    private static ProfileData Profile
    {
        get
        {
            ProfileData profile = Launcher.myProfile;
            profile.PrepareChallenges(System.DateTime.UtcNow);
            return profile;
        }
    }

    // Permanent sniper challenges. TrackKill saves the updated profile immediately afterwards.
    private void TrackCollateral(int kills, int caps)
    {
        if (InRange || IsCoop) return;
        LifetimeStats life = Profile.stats;
        life.collateralEliminations += kills;
        life.bestSniperShot = Mathf.Max(life.bestSniperShot, kills);
        if (caps == 3) life.tripleCapshots++;
        else if (caps == 2) life.doubleCapshots++;
        if (!ProfileData.CountsForChallenges(PracticePvp)) return;

        void Complete(ref bool earned, string title)
        {
            if (earned) return;
            earned = true;
            life.challengesCompleted++;
            FeedbackUI.AddKillFeedNote("CHALLENGE COMPLETE  ·  " + title);
        }
        Complete(ref life.twoBirds, "TWO BIRDS");
        if (caps >= 2) Complete(ref life.perfectAlignment, "PERFECT ALIGNMENT");
        if (kills >= 3) Complete(ref life.threadTheNeedle, "THREAD THE NEEDLE");
    }

    private void TrackKill(string weapon, bool headshot, int multiKill, int streak)
    {
        if (InRange) return;
        ProfileData profile = Profile;
        if (!IsCoop && profile.Mastery.Record(weapon, headshot))
            ShowMessage($"{weapon.ToUpperInvariant()}  ·  MASTERY {profile.Mastery.Level(WeaponMastery.Slot(weapon))}", PopupQueue.Kind.Minor);
        LifetimeStats life = profile.stats;
        if (WeaponMastery.Slot(weapon) == 3) life.bestSniperShot = Mathf.Max(1, life.bestSniperShot);
        life.bestStreak = Mathf.Max(life.bestStreak, streak);
        TrackChallenge(ChallengeStat.Kills, 1, false);
        if (headshot) TrackChallenge(ChallengeStat.Capshots, 1, false);
        if (weapon == PlasmaWeaponName) TrackChallenge(ChallengeStat.GrenadeKills, 1, false);
        // Counted once, as the second kill makes it a multi kill
        if (multiKill == 2) TrackChallenge(ChallengeStat.MultiKills, 1, false);
        Data.SaveProfile(Launcher.myProfile);
    }

    private void TrackDeath()
    {
        if (InRange) return;
        Profile.stats.deaths++;
        Data.SaveProfile(Launcher.myProfile);
    }

    private void TrackMatchFinished(bool won)
    {
        if (InRange) return;
        SavePlayTime(false);
        TrackChallenge(ChallengeStat.MatchesPlayed, 1, false);
        if (won) TrackChallenge(ChallengeStat.Wins, 1, false);
        Profile.stats.RecordResult(won, System.DateTime.UtcNow.Ticks);
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
            if (!IsBot(entry.Key) && entry.Key.PlayerId != LocalActor) Data.RecordPlayedWith(entry.Value.Username.ToString());
        PlayerPrefs.Save();
        Data.SaveProfile(Launcher.myProfile);
    }

    // Counts an event towards the lifetime totals and the current challenges, paying the XP of any
    // challenge it completes
    private void TrackChallenge(ChallengeStat stat, int amount = 1, bool save = true)
    {
        if (InRange || amount <= 0) return;
        ProfileData profile = Profile;
        LifetimeStats life = profile.stats;
        switch (stat)
        {
            case ChallengeStat.Kills: life.kills += amount; break;
            case ChallengeStat.Capshots: life.capshots += amount; break;
            case ChallengeStat.CapsGrabbed: life.capsGrabbed += amount; break;
            case ChallengeStat.PointsCaptured: life.pointsCaptured += amount; break;
            case ChallengeStat.MatchesPlayed: life.matches += amount; break;
            case ChallengeStat.Wins: life.wins += amount; break;
        }

        // Practice events may still count in personal statistics, but cannot complete challenges.
        if (!ProfileData.CountsForChallenges(PracticePvp))
        {
            if (save) Data.SaveProfile(profile);
            return;
        }
        List<ChallengeDefinition> completed = profile.challenges.Add(stat, amount);
        foreach (ChallengeDefinition done in completed)
        {
            life.challengesCompleted++;
            // Saves the profile too
            AwardXp(done.Xp, "CHALLENGE COMPLETE", showAwardPopup: false);
            if (!matchEnded) FeedbackUI.Callout("CHALLENGE COMPLETE", $"{done.Title}  ·  +{done.Xp} XP", priority: HudAttention.Priority.Low);
        }
        if (save && completed.Count == 0) Data.SaveProfile(profile);
    }

    private void StartPlayTime()
    {
        if (playingSince < 0f && !InRange) playingSince = Time.realtimeSinceStartup;
    }

    // Adds the time played since StartPlayTime to the lifetime total (leaving mid-match counts too)
    private void SavePlayTime(bool save = true)
    {
        if (playingSince < 0f) return;
        Profile.stats.secondsPlayed += Mathf.RoundToInt(Time.realtimeSinceStartup - playingSince);
        playingSince = -1f;
        if (save) Data.SaveProfile(Launcher.myProfile);
    }
}
