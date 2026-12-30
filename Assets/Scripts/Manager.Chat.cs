using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Fusion;

// Kill feed, text chat and ping. Chat goes to the host, which drops floods (ChatRules) and passes it
// on to everyone; a player muted in the pause menu is hidden locally (Manager.Moderation.cs).
public partial class Manager
{
    // Sent by the host when a player dies, so everyone can show it in the kill feed.
    // killer is -1 when nobody gets the kill. extras: KillStreaks.FirstBloodFlag and PaybackFlag.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_KillFeed(int killer, int victim, string weapon, NetworkBool headshot, byte multiKill, byte streak, byte endedStreak, NetworkBool counts, byte extras, int remainingHp, int dealt, int repeats, byte collateral)
    {
        int me = LocalActor;
        // The killer's drone looks happy for a moment
        if (killer >= 0 && killer != victim)
        {
            foreach (Player player in Player.All)
            {
                if (player != null && player.ActorId == killer) player.Celebrate(headshot);
            }
        }
        // A death nobody else caused (a fall, your own grenade) has no killer in the feed. Names are
        // team coloured in team modes; in free for all yours is in the accent, the rest white.
        bool byOther = killer >= 0 && killer != victim;
        string killerName = byOther ? GetPlayerName(killer) : null;
        if (counts && byOther) CountSessionDuel(killer, victim, me);
        string you = UITheme.Hex(UITheme.AccentText);
        string killerColor = IsTeamMode ? TeamHex(GetTeam(killer)) : killer == me ? you : null;
        string victimColor = IsTeamMode ? TeamHex(GetTeam(victim)) : victim == me ? you : null;
        FeedbackUI.AddKillFeed(killerName, GetPlayerName(victim), weapon, headshot, killer == me || victim == me, killerColor, victimColor);
        if (weapon == SnatchWeaponName && byOther) CapSnatched(killer, victim, counts);

        // Streaks: a milestone, or a long one ended, goes in everyone's kill feed
        string streakName = KillStreaks.StreakName(streak);
        if (streakName != null && killer >= 0 && killer != me)
        {
            FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(killer))} IS ON A <color={UITheme.Hex(UITheme.Warning)}>{streakName}</color>  ({streak})");
        }
        bool shutdown = endedStreak >= KillStreaks.ShutdownStreak && killer >= 0 && killer != victim;
        if (shutdown && killer != me && victim != me)
        {
            FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(killer))} ENDED {ChatUI.Escape(GetPlayerName(victim))}'S STREAK OF {endedStreak}");
        }
        bool firstBlood = counts && byOther && (extras & KillStreaks.FirstBloodFlag) != 0;
        bool payback = counts && byOther && (extras & KillStreaks.PaybackFlag) != 0;
        if (firstBlood && killer != me) FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(killer))} DREW <color={UITheme.Hex(UITheme.Warning)}>FIRST BLOOD</color>");
        if (payback && victim == me) FeedbackUI.AddKillFeedNote($"{ChatUI.Escape(GetPlayerName(killer))} GOT PAYBACK");

        if (killer == me && victim != me)
        {
            int killXp = 0;
            string calloutDetail = null;
            int calloutKills = 1;
            string callout = null;
            // Kills during warmup and the countdown don't count
            if (counts)
            {
                Summary.Kill(weapon, headshot);
                // The biggest thing that happened is called out in the middle of the screen
                string multiName = KillStreaks.MultiKillName(multiKill);
                callout = KillStreaks.Headline(streakName, multiName, firstBlood, shutdown, payback);
                if (callout != null)
                {
                    string victimName = ChatUI.Escape(GetPlayerName(victim));
                    calloutDetail = streakName != null ? $"{streak} KILL STREAK"
                        : multiName != null ? $"{multiKill} ELIMINATIONS"
                        : firstBlood ? "THE MATCH'S FIRST KILL"
                        : shutdown ? $"ENDED {victimName}'S STREAK OF {endedStreak}"
                        : $"GOT BACK AT {victimName}";
                    calloutKills = multiName != null ? multiKill : 1;
                }

                if (collateral != 0) callout = null;
                int bonus = KillStreaks.BonusXp(collateral == 0 ? multiKill : 1, streak) + KillStreaks.EventXp(firstBlood, shutdown, payback);
                killXp = ProfileData.CombatXp(xpPerKill + bonus + (headshot ? xpCapshotBonus : 0),
                    IsCapGrab || IsObjectiveCapMode || IsDomination);
                string reason = callout ?? "KILL";
                if (headshot) reason = callout == null ? "CAPSHOT" : "CAPSHOT + " + callout;
                killXp = AwardXp(killXp, reason, showAwardPopup: false);
                if (collateral != 0 && collateral != byte.MaxValue)
                {
                    calloutKills = collateral >> 2;
                    int caps = collateral & 3;
                    int tier = ShotRules.CollateralTier(calloutKills, caps);
                    callout = ShotRules.CollateralTitle(tier);
                    int award = AwardXp(ShotRules.CollateralXp(tier), callout, showAwardPopup: false);
                    calloutDetail = $"{calloutKills} ELIMINATIONS  ·  ONE SHOT" + (award > 0 ? $"  +{award} XP" : "");
                    TrackCollateral(calloutKills, caps);
                }
                TrackKill(weapon, headshot, multiKill, streak);
            }

            // The elimination line carries the XP. The hit confirmation already showed the cap stamp.
            FeedbackUI.KillAnnounced(GetPlayerName(victim), headshot, killXp, weapon == SnatchWeaponName);
            // After the stamp has started, so the callout can follow it (HudAttention.WaitsForCapshot)
            if (callout != null) FeedbackUI.KillCallout(callout, calloutDetail, calloutKills, collateral != 0);
        }

        if (victim == me)
        {
            if (counts)
            {
                Summary.Died();
                TrackDeath();
            }
            FeedbackUI.Died();
            // Killed by someone else: their name. A fall or your own grenade says so instead of
            // naming you as your own killer (byOther, above).
            bool fell = weapon == "Fell";
            string headline = byOther ? null : fell ? "YOU FELL" : killer == victim ? "SELF-ELIMINATED" : null;
            estimatedRespawnAt = Time.time + DeathRespawnDuration;
            string duel = remainingHp >= 0 ? $"{dealt} DMG DEALT   ·   {remainingHp} HP LEFT" : null;
            string tag = payback ? "REVENGE" : repeats >= 2 ? $"RIVAL ×{repeats}" : counts && byOther ? SessionDeathTag(killer) : null;
            FeedbackUI.ShowDeath(killerName, fell ? null : weapon, headshot,
                DeathRespawnDuration, headline, DeathReplayRespawnSeconds, byOther ? EliminationColor(killer) : (Color?)null, duel, tag);
            // Watch whoever it was until respawning (not after a fall or your own grenade)
            DeathCam.SetKiller(killer >= 0 && killer != me ? killer : -1, GetPlayerName(killer));
            if (endedStreak >= KillStreaks.ShutdownStreak) FeedbackUI.AddKillFeedNote($"YOUR STREAK OF {endedStreak} IS OVER");
        }
    }

    // The sender's own flood check (ChatRules), so it can say SLOW DOWN; the host checks again
    private static float chatSpent, chatLast;
    // Host only: each sender's flood check
    private readonly Dictionary<PlayerRef, Vector2> chatAllowance = new Dictionary<PlayerRef, Vector2>();

    public void SendChat_S(string message)
    {
        message = message.Trim();
        if (message.Length == 0) return;
        if (message.Length > ChatUI.MaxMessageLength) message = message.Substring(0, ChatUI.MaxMessageLength);
        if (!ChatRules.Allow(ref chatSpent, ref chatLast, Time.unscaledTime))
        {
            ShowMessage("SLOW DOWN  \u00B7  TOO MANY MESSAGES", PopupQueue.Kind.Info);
            return;
        }

        RPC_SendChat(message);
    }

    // Sent to the host, which checks it and passes it on to everyone with the sender's actor number
    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_SendChat(string message, RpcInfo info = default)
    {
        PlayerRef sender = info.Source.IsRealPlayer ? info.Source : Runner.LocalPlayer;
        if (string.IsNullOrEmpty(message) || !Stats.ContainsKey(sender)) return;
        chatAllowance.TryGetValue(sender, out Vector2 allowance);
        float spent = allowance.x, last = allowance.y;
        bool allowed = ChatRules.Allow(ref spent, ref last, Time.unscaledTime);
        chatAllowance[sender] = new Vector2(spent, last);
        if (!allowed) return;
        if (message.Length > ChatUI.MaxMessageLength) message = message.Substring(0, ChatUI.MaxMessageLength);
        RPC_Chat(sender.PlayerId, message);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Chat(int actor, string message)
    {
        if (string.IsNullOrEmpty(message)) return;
        if (message.Length > ChatUI.MaxMessageLength) message = message.Substring(0, ChatUI.MaxMessageLength);
        string name = GetPlayerName(actor);
        // Muted in the pause menu's PLAYERS list (Manager.Moderation.cs): hidden here only
        if (actor != LocalActor && IsChatMuted(actor, name)) return;

        int team = GetTeam(actor);
        string color = team >= 0 ? TeamHex(team) : (actor == LocalActor ? "#ffd84a" : "#dddddd");
        ChatUI.AddMessage(name, color, message, IsBotActor(actor));
        if (actor != LocalActor) GameSfx.Play2D(GameSfx.Chat, 0.025f);
    }

    // Host only, every second: measure everyone's round trip time for the scoreboard
    private void UpdatePings()
    {
        foreach (PlayerRef player in StatsKeys())
        {
            // Bots run on the host: no connection to measure
            if (IsBot(player)) continue;
            int ping = player == Runner.LocalPlayer ? 0 : Mathf.RoundToInt((float)Runner.GetPlayerRtt(player) * 1000f);
            PlayerStats stats = Stats[player];
            // Only send real changes, so the scoreboard isn't resent every second
            if (Mathf.Abs(stats.Ping - ping) < 5) continue;
            stats.Ping = (short)Mathf.Clamp(ping, 0, short.MaxValue);
            Stats.Set(player, stats);
        }
    }

    private string PingLabel(int actor)
    {
        int index = FindPlayerIndex(actor);
        if (index < 0) return "";
        // Bots' names already say BOT, and they have no connection to measure
        if (IsBotActor(actor)) return "";

        int ping = playerInfo[index].ping;
        // Our own round trip to the host is known here first hand
        if (actor == LocalActor && Runner != null && !HasStateAuthority) ping = Mathf.RoundToInt((float)Runner.GetPlayerRtt(Runner.LocalPlayer) * 1000f);
        if (ping < 0) return "";

        string color = ping < 80 ? "#7ddc6f" : ping < 150 ? "#e8c84a" : "#e8604a";
        return $"  <size=14><color={color}>{ping} ms</color></size>";
    }
}
