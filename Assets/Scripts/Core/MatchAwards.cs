using System.Collections.Generic;

// The awards on the awards screen at the end of a match (competitive, or Outbreak's ChooseCoop): a few titles for whoever did something best (or worst) in the
// match. The host counts what each player did (Manager.Awards.cs) and picks them here when the
// match ends; everyone's results screen shows them. Kept apart from the match so the EditMode tests
// can check the rules.
public static class MatchAwards
{
    public const int MaxAwards = 6;
    public const int MaxShowcasedPlayers = 4;
    public const int UntouchableMinKills = 3;
    // A streak shorter than this, or fewer deaths than this, isn't worth an award
    public const int MinStreak = 3;
    public const int MinDeaths = 3;
    public const int MinPaybacks = 2;
    // Kills in quick succession (Manager.CountStreaks) for CHAIN REACTION
    public const int MinMultiKill = 2;

    // What one player (or bot) did this match
    public struct Tally
    {
        public int actor;
        public string name;
        public int kills, deaths, capshots, grenadeKills, bestStreak;
        // Kills of whoever had last killed them (KillStreaks.PaybackFlag)
        public int paybacks;
        // Caps snatched from behind, the most kills in quick succession, and the match's first kill
        public int snatches, bestMultiKill;
        public bool firstBlood;
        // Outbreak: teammates revived, times downed and scrap earned
        public int revives, downs, scrapEarned, upgradeTiers;
    }

    public struct Award
    {
        public string title;
        public string detail;
        public int actor;
        public string name;
    }

    // Up to MaxAwards, in this order, each to the player who did it most (on a tie, the one with
    // more kills, then actor order). An award nobody qualifies for is left out.
    public static List<Award> Choose(IList<Tally> players)
    {
        List<Award> awards = new List<Award>();
        if (players == null || players.Count < 2) return awards;

        AddBest(awards, players, "CAPSHOT KING", t => t.capshots, 1, n => n == 1 ? "1 CAPSHOT" : $"{n} CAPSHOTS");
        AddBest(awards, players, "ON A ROLL", t => t.bestStreak, MinStreak, n => $"{n} KILLS IN A ROW");
        AddBest(awards, players, "CHAIN REACTION", t => t.bestMultiKill, MinMultiKill, n => n == 2 ? "DOUBLE KILL" : n == 3 ? "TRIPLE KILL" : $"{n} KILLS AT ONCE");
        AddBest(awards, players, "STICKY FINGERS", t => t.grenadeKills, 1, n => n == 1 ? "1 GRENADE KILL" : $"{n} GRENADE KILLS");
        AddBest(awards, players, "CAP THIEF", t => t.snatches, 1, n => n == 1 ? "1 CAP SNATCHED" : $"{n} CAPS SNATCHED");
        AddUntouchable(awards, players);
        AddBest(awards, players, "PUNCHING BAG", t => t.deaths, MinDeaths, n => $"{n} DEATHS");
        // Last, so they never push one of the others off the screen
        AddBest(awards, players, "FIRST BLOOD", t => t.firstBlood ? 1 : 0, 1, n => "THE MATCH'S FIRST KILL");
        AddBest(awards, players, "AVENGER", t => t.paybacks, MinPaybacks, n => $"{n} PAYBACKS");

        if (awards.Count > MaxAwards) awards.RemoveRange(MaxAwards, awards.Count - MaxAwards);
        return awards;
    }

    public static int UpgradeTiers(long upgrades, int mods)
    {
        int total = 0;
        for (int i = 0; i < CoopRules.UpgradeCount; i++) total += CoopRules.Level(upgrades, (CoopUpgrade)i);
        for (int i = 0; i < StationRules.ModCount; i++) total += StationRules.Level(mods, (CoopMod)i);
        return total;
    }

    // Outbreak's awards: SHARPSHOOTER, DRONE SLAYER, FIELD MEDIC, UNTOUCHABLE (never downed or
    // eliminated) and MOST VALUABLE DRONE (most scrap earned). Squads only, like the competitive ones.
    public static List<Award> ChooseCoop(IList<Tally> players)
    {
        List<Award> awards = new List<Award>();
        if (players == null || players.Count < 2) return awards;
        AddBest(awards, players, "SHARPSHOOTER", t => t.capshots, 1, n => n == 1 ? "1 CAPSHOT" : $"{n} CAPSHOTS");
        AddBest(awards, players, "DRONE SLAYER", t => t.kills, 1, n => $"{n} INFECTED");
        AddBest(awards, players, "FIELD MEDIC", t => t.revives, 1, n => n == 1 ? "1 REVIVE" : $"{n} REVIVES");
        int best = -1;
        for (int i = 0; i < players.Count; i++)
        {
            Tally tally = players[i];
            if (tally.downs != 0 || tally.deaths != 0 || tally.kills < UntouchableMinKills) continue;
            if (best < 0 || WinsTie(tally, players[best])) best = i;
        }
        if (best >= 0) awards.Add(new Award { title = "UNTOUCHABLE", detail = "NEVER WENT DOWN", actor = players[best].actor, name = players[best].name });
        AddBest(awards, players, "MOST VALUABLE DRONE", t => t.scrapEarned, 1, n => $"{n} SCRAP EARNED");
        AddBest(awards, players, "ENGINEER", t => t.upgradeTiers, 1, n => $"{n} UPGRADE TIERS");
        if (awards.Count > MaxAwards) awards.RemoveRange(MaxAwards, awards.Count - MaxAwards);
        return awards;
    }

    private static void AddBest(List<Award> awards, IList<Tally> players, string title, System.Func<Tally, int> score, int minimum, System.Func<int, string> detail)
    {
        int best = -1;
        for (int i = 0; i < players.Count; i++)
        {
            int s = score(players[i]);
            if (s < minimum) continue;
            if (best < 0 || s > score(players[best]) || (s == score(players[best]) && WinsTie(players[i], players[best]))) best = i;
        }
        if (best < 0) return;
        awards.Add(new Award { title = title, detail = detail(score(players[best])), actor = players[best].actor, name = players[best].name });
    }

    private static bool WinsTie(Tally candidate, Tally current) =>
        candidate.kills > current.kills || (candidate.kills == current.kills && candidate.actor < current.actor);

    // Zero deaths and enough kills to demonstrate participation.
    private static void AddUntouchable(List<Award> awards, IList<Tally> players)
    {
        int best = -1;
        for (int i = 0; i < players.Count; i++)
        {
            Tally tally = players[i];
            if (tally.deaths != 0 || tally.kills < UntouchableMinKills) continue;
            if (best < 0 || WinsTie(tally, players[best])) best = i;
        }
        if (best < 0) return;
        awards.Add(new Award { title = "UNTOUCHABLE", detail = "0 DEATHS", actor = players[best].actor, name = players[best].name });
    }

    // Packed for the RPC that sends them to everyone: title, detail, actor and name, one award per line
    public static string Pack(List<Award> awards)
    {
        System.Text.StringBuilder s = new System.Text.StringBuilder();
        foreach (Award a in awards)
        {
            s.Append(Clean(a.title)).Append('|').Append(Clean(a.detail)).Append('|').Append(a.actor).Append('|').Append(Clean(a.name)).Append('\n');
        }
        return s.ToString();
    }

    public static List<Award> Unpack(string packed)
    {
        List<Award> awards = new List<Award>();
        if (string.IsNullOrEmpty(packed)) return awards;
        foreach (string line in packed.Split('\n'))
        {
            string[] parts = line.Split('|');
            if (parts.Length != 4 || !int.TryParse(parts[2], out int actor)) continue;
            awards.Add(new Award { title = parts[0], detail = parts[1], actor = actor, name = parts[3] });
            if (awards.Count == MaxAwards) break;
        }
        return awards;
    }

    // Names can hold anything a player typed: keep the separators out
    private static string Clean(string text) => string.IsNullOrEmpty(text) ? "" : text.Replace('|', '/').Replace('\n', ' ');

    // The awards by player, for the awards screen: one group per player who won something, in the
    // order their first award comes, each with their awards in order
    public static List<List<Award>> GroupByPlayer(IList<Award> awards)
    {
        List<List<Award>> groups = new List<List<Award>>();
        if (awards == null) return groups;
        Dictionary<int, List<Award>> byActor = new Dictionary<int, List<Award>>();
        foreach (Award award in awards)
        {
            if (!byActor.TryGetValue(award.actor, out List<Award> group))
            {
                group = new List<Award>();
                byActor[award.actor] = group;
                groups.Add(group);
            }
            group.Add(award);
        }
        return groups;
    }
}
