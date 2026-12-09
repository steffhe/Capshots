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
    // Everyone: host-selected awards and synchronized number of stage cards.
    private List<MatchAwards.Award> awards;
    [Networked] private byte AwardCards { get; set; }

    private bool CountAwardStats => HasStateAuthority && Runner != null && Runner.IsForward &&
        !InRange && !IsCoop && State == GameState.Playing;

    private enum AwardEvent { Stick, CarrierStop, Return, Hold, Range }
    private void RecordAwardEvent(PlayerRef player, AwardEvent kind, int value = 1)
    {
        if (!CountAwardStats || !Stats.TryGet(player,out PlayerStats stats)) return;
        AwardTelemetry a = stats.AwardTelemetry;
        switch (kind)
        {
            case AwardEvent.Stick: a.Sticks++; break;
            case AwardEvent.CarrierStop: a.CarrierStops++; break;
            case AwardEvent.Return: a.Returns++; break;
            case AwardEvent.Hold: a.LongestHold = Mathf.Max(a.LongestHold,value); break;
            case AwardEvent.Range: a.LongestKillDecimeters = Mathf.Max(a.LongestKillDecimeters,value); break;
        }
        stats.AwardTelemetry = a;
        Stats.Set(player,stats);
    }

    internal void RecordAwardRange(PlayerRef player, float distance)
    {
        if (float.IsFinite(distance) && distance >= 0f)
            RecordAwardEvent(player,AwardEvent.Range,Mathf.RoundToInt(Mathf.Min(distance,1000f)*10f));
    }

    private readonly Dictionary<PlayerRef, AwardTelemetry> pendingAwardShots = new Dictionary<PlayerRef, AwardTelemetry>();

    private void FlushAwardShots(PlayerRef player)
    {
        if (!pendingAwardShots.TryGetValue(player,out AwardTelemetry pending)) return;
        pendingAwardShots.Remove(player);
        if (!Stats.TryGet(player,out PlayerStats s)) return;
        AwardTelemetry a = s.AwardTelemetry;
        a.Shots += pending.Shots;
        a.Hits += pending.Hits;
        a.WeaponMask |= pending.WeaponMask;
        s.AwardTelemetry = a;
        Stats.Set(player,s);
    }

    private void FlushAwardShots()
    {
        if (pendingAwardShots.Count == 0) return;
        foreach (PlayerRef player in new List<PlayerRef>(pendingAwardShots.Keys)) FlushAwardShots(player);
    }

    internal void RecordAwardShot(PlayerRef player, int form, bool hit, bool killed)
    {
        if (!CountAwardStats || !Stats.ContainsKey(player)) return;
        pendingAwardShots.TryGetValue(player,out AwardTelemetry a);
        a.Shots++;
        if (hit) a.Hits++;
        if (killed && form >= 0 && form < 4) a.WeaponMask |= 1 << form;
        pendingAwardShots[player] = a;
        if (killed) FlushAwardShots(player);
    }

    private void CountForAwards(PlayerRef killer, PlayerRef victim, string weaponName, int streak,
        int multiKill, int endedStreak, bool payback, bool firstBlood)
    {
        if (!CountAwardStats || killer == victim || !Stats.TryGet(killer,out PlayerStats stats)) return;
        AwardTelemetry a = stats.AwardTelemetry;
        a.Eliminations++;
        if (weaponName == PlasmaWeaponName) a.GrenadeKills++;
        if (weaponName == SnatchWeaponName || weaponName == ShoveWeaponName) a.Grabs++;
        if (endedStreak >= MatchAwards.MinStreak) a.Shutdowns++;
        if (payback) a.Paybacks++;
        if (firstBlood) a.FirstBlood = 1;
        a.BestStreak = Mathf.Max(a.BestStreak,streak);
        a.BestMultiKill = Mathf.Max(a.BestMultiKill,multiKill);
        stats.AwardTelemetry = a;
        Stats.Set(killer,stats);
    }

    // Track the largest deficit from which the player/team could actually recover.
    // A team winner must also have contributed after that deficit, not merely been present.
    private int AwardContribution(PlayerStats s) =>
        s.Kills + s.Assists + s.Captures * 2 + s.ZoneSeconds / 10 +
        (IsCapHeist || IsGoldenCap ? s.AwardTelemetry.CarrierStops + s.AwardTelemetry.Returns : 0);

    private void TrackAwardDeficits()
    {
        if (!CountAwardStats) return;
        int leader = 0, blue = 0, red = 0;
        if (IsTeamMode) { blue = HostTeamKills(0); red = HostTeamKills(1); }
        else foreach (var e in Stats) leader = Mathf.Max(leader,e.Value.Kills);
        foreach (PlayerRef player in StatsKeys())
        {
            PlayerStats s = Stats[player];
            AwardTelemetry a = s.AwardTelemetry;
            int team = IsTeamMode ? s.Team + 1 : 0;
            bool changed = team != a.DeficitTeam;
            if (changed)
            {
                a.DeficitTeam = team; a.Deficit = 0; a.DeficitContribution = AwardContribution(s);
            }
            int gap = IsTeamMode ? (s.Team == 0 ? red-blue : blue-red) : leader-s.Kills;
            if (gap > a.Deficit)
            {
                a.Deficit = gap; a.DeficitContribution = AwardContribution(s); changed = true;
            }
            if (changed) { s.AwardTelemetry = a; Stats.Set(player,s); }
        }
    }

    private MatchAwards.Mode CurrentAwardMode => IsCapHeist ? MatchAwards.Mode.CapHeist :
        IsGoldenCap ? MatchAwards.Mode.GoldenCap : IsDomination ? MatchAwards.Mode.Domination :
        IsCapGrab ? (IsTeamMode ? MatchAwards.Mode.TeamCapGrab : MatchAwards.Mode.CapGrab) :
        IsTeamMode ? MatchAwards.Mode.TeamCombat : MatchAwards.Mode.Combat;

    // Host only: freeze winners from the authoritative stats, never the local scoreboard cache.
    private void SendAwards()
    {
        FlushAwardShots();
        List<MatchAwards.Tally> tallies = new List<MatchAwards.Tally>();
        int teamWinner = -1, lead = 0, leaders = 0;
        if (IsTeamMode)
        {
            int blue = HostTeamKills(0), red = HostTeamKills(1);
            if (blue != red) teamWinner = blue > red ? 0 : 1;
        }
        else foreach (var e in Stats)
        {
            if (e.Value.Kills > lead) { lead = e.Value.Kills; leaders = 1; }
            else if (e.Value.Kills == lead) leaders++;
        }
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            PlayerStats s = entry.Value;
            AwardTelemetry a = s.AwardTelemetry;
            bool won = !IsCoop && (IsTeamMode ? teamWinner >= 0 && s.Team == teamWinner :
                lead > 0 && leaders == 1 && s.Kills == lead);
            tallies.Add(new MatchAwards.Tally
            {
                actor = entry.Key.PlayerId, name = s.Username.ToString(),
                kills = IsCoop ? s.Kills : a.Eliminations, deaths = s.Deaths,
                capshots = s.Capshots, grenadeKills = a.GrenadeKills,
                bestStreak = a.BestStreak, paybacks = a.Paybacks,
                snatches = s.Snatches, bestMultiKill = a.BestMultiKill, firstBlood = a.FirstBlood != 0,
                score = s.Kills, assists = s.Assists, denies = s.Denies, captures = s.Captures, zoneSeconds = s.ZoneSeconds,
                revives = s.Revives, downs = s.Downs, scrapEarned = s.ScrapEarned,
                damage = s.DamageDealt, scrapSpent = s.ScrapSpent, doorScrap = s.DoorScrap,
                upgradeTiers = IsCoop ? MatchAwards.UpgradeTiers(s.Upgrades,s.Mods) : 0,
                shots = a.Shots, hits = a.Hits, longestKillDecimeters = a.LongestKillDecimeters,
                shutdowns = a.Shutdowns, carrierStops = a.CarrierStops, returns = a.Returns,
                longestHold = a.LongestHold, sticks = a.Sticks, weaponMask = a.WeaponMask, grabs = a.Grabs,
                won = won, comeback = (!IsTeamMode || a.DeficitTeam == s.Team + 1) &&
                    AwardContribution(s) - a.DeficitContribution >= 2 ? a.Deficit : 0
            });
        }
        tallies.Sort((a,b) => a.actor.CompareTo(b.actor));
        List<MatchAwards.Award> chosen = IsCoop ? MatchAwards.ChooseCoop(tallies) : MatchAwards.Choose(tallies,CurrentAwardMode);
        AwardCards = (byte)MatchAwards.GroupByPlayer(chosen).Count;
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
                hat = IsGoldenCap && group.Exists(a => a.title == "ROYAL REIGN" || a.title == "CROWN KEEPER") ? Hats.GoldenCap : GetPlayerHat(first.actor),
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
