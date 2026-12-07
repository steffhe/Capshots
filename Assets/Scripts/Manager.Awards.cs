using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

// End-of-match awards (MatchAwards): CAPSHOT KING, ON A ROLL, CHAIN REACTION, STICKY FINGERS, CAP THIEF,
// UNTOUCHABLE, PUNCHING BAG, FIRST BLOOD and AVENGER; in Outbreak SHARPSHOOTER, DRONE SLAYER, FIELD MEDIC,
// UNTOUCHABLE and MOST VALUABLE DRONE (revives, downs and scrap come from PlayerStats). The host counts cap shots, grenade kills, best streaks,
// multi-kills, first blood and paybacks while the match is played (kills, deaths and snatches are on the scoreboard already), picks the awards when it ends and sends them to
// everyone. They get a screen of their own before the results (AwardStage: each winner's drone over
// their card, with all their awards listed on it).
public partial class Manager
{
    // Host only: what each player did this match, beyond kills and deaths
    private struct AwardCount
    {
        public int capshots, grenadeKills, bestStreak, paybacks, bestMultiKill, eliminations;
        public bool firstBlood;
    }
    private readonly Dictionary<PlayerRef, AwardCount> awardCounts = new Dictionary<PlayerRef, AwardCount>();

    // Everyone: the awards the host sent, for the awards screen (AwardStage), and how many players won
    // something (set by the host with the end of the match, so it reaches everyone with it)
    private List<MatchAwards.Award> awards;
    [Networked] private byte AwardCards { get; set; }

    // Host only: a kill while the match is being played
    private void CountForAwards(PlayerRef killer, PlayerRef victim, string weaponName, bool headshot, int streak, int multiKill, bool payback, bool firstBlood)
    {
        if (!killer.IsRealPlayer || killer == victim) return;
        awardCounts.TryGetValue(killer, out AwardCount count);
        count.eliminations++;
        if (headshot) count.capshots++;
        if (payback) count.paybacks++;
        if (firstBlood) count.firstBlood = true;
        count.bestMultiKill = Mathf.Max(count.bestMultiKill, multiKill);
        if (weaponName == PlasmaWeaponName) count.grenadeKills++;
        count.bestStreak = Mathf.Max(count.bestStreak, streak);
        awardCounts[killer] = count;
    }

    // Host only: the match ended. Picks the awards and sends them to everyone.
    private void SendAwards()
    {
        List<MatchAwards.Tally> tallies = new List<MatchAwards.Tally>();
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            awardCounts.TryGetValue(entry.Key, out AwardCount count);
            tallies.Add(new MatchAwards.Tally
            {
                actor = entry.Key.PlayerId,
                name = entry.Value.Username.ToString(),
                kills = IsObjectiveCapMode ? count.eliminations : entry.Value.Kills,
                deaths = entry.Value.Deaths,
                capshots = IsCoop ? entry.Value.Capshots : count.capshots,
                grenadeKills = count.grenadeKills,
                bestStreak = count.bestStreak,
                paybacks = count.paybacks,
                snatches = entry.Value.Snatches,
                bestMultiKill = count.bestMultiKill,
                firstBlood = count.firstBlood,
                revives = entry.Value.Revives,
                downs = entry.Value.Downs,
                scrapEarned = entry.Value.ScrapEarned,
                upgradeTiers = IsCoop ? MatchAwards.UpgradeTiers(entry.Value.Upgrades, entry.Value.Mods) : 0,
            });
        }
        // The same order on every machine, so ties go the same way
        tallies.Sort((a, b) => a.actor.CompareTo(b.actor));
        List<MatchAwards.Award> chosen = IsCoop ? MatchAwards.ChooseCoop(tallies) : MatchAwards.Choose(tallies);
        // How many cards the awards screen has, so every machine gives it the same time, even one
        // the awards themselves reach late (it arrives with the end of the match: Manager.Presentation)
        AwardCards = (byte)Mathf.Min(MatchAwards.MaxShowcasedPlayers, MatchAwards.GroupByPlayer(chosen).Count);
        if (chosen.Count > 0) RPC_Awards(MatchAwards.Pack(chosen));
    }

    // Six awards with long UTF-8 names can exceed Fusion's ordinary 512-byte RPC budget.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.ReliableLargeData, TickAligned = false)]
    private void RPC_Awards(string packed)
    {
        awards = MatchAwards.Unpack(packed);
    }

    // For the awards screen: each player who won something, once, with all their awards, in the order
    // their first award comes
    private readonly Dictionary<int, Gun> finalAwardWeapons = new Dictionary<int, Gun>();

    private void CaptureAwardWeapons()
    {
        foreach (Player player in Player.All)
        {
            Weapon weapon = player.GetComponent<Weapon>();
            if (weapon != null && weapon.CurrentGun != null) finalAwardWeapons[player.ActorId] = weapon.CurrentGun;
        }
    }

    private List<AwardStage.Entry> AwardEntries()
    {
        List<AwardStage.Entry> entries = new List<AwardStage.Entry>();
        int me = LocalActor;
        foreach (List<MatchAwards.Award> group in MatchAwards.GroupByPlayer(awards))
        {
            if (entries.Count == MatchAwards.MaxShowcasedPlayers) break;
            MatchAwards.Award first = group[0];
            finalAwardWeapons.TryGetValue(first.actor, out Gun weapon);
            AwardStage.Entry entry = new AwardStage.Entry
            {
                name = first.name,
                color = PlayerCap.ColorFor(first.actor),
                hat = GetPlayerHat(first.actor),
                face = GetPlayerFace(first.actor),
                weapon = weapon,
                teamMode = IsTeamMode,
                mine = first.actor == me,
                won = IsMatchWinner(first.actor),
            };
            foreach (MatchAwards.Award award in group)
            {
                entry.titles.Add(award.title);
                entry.details.Add(award.detail);
            }
            entries.Add(entry);
        }
        return entries;
    }
}
