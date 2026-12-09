using System.Collections.Generic;

// The awards on the awards screen at the end of a match (competitive, or Outbreak's ChooseCoop): a few titles for whoever did something best (or worst) in the
// match. The host counts what each player did (Manager.Awards.cs) and picks them here when the
// match ends; everyone's results screen shows them. Kept apart from the match so the EditMode tests
// can check the rules.
public static class MatchAwards
{
    public const int MaxAwards = 6;
    public const int MaxShowcasedPlayers = 4;
    public const int MaxAwardsPerPlayer = 3;
    public enum Mode { Combat, TeamCombat, CapGrab, TeamCapGrab, Domination, GoldenCap, CapHeist }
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
        public int score, assists, denies, captures, zoneSeconds, damage, scrapSpent, doorScrap;
        public int shots, hits, longestKillDecimeters, shutdowns, carrierStops, returns, longestHold, sticks, weaponMask, grabs, comeback;
        public bool won;
    }

    public struct Award
    {
        public string title;
        public string detail;
        public int actor;
        public string name;
    }

    private struct Candidate
    {
        public Award award;
        public double merit;
        public int order;
    }

    public static List<Award> Choose(IList<Tally> players) => Choose(players, Mode.Combat);
    public static List<Award> Choose(IList<Tally> players, Mode mode)
    {
        var candidates = new List<Candidate>();
        if (players == null || players.Count < 2) return new List<Award>();
        void Best(string title, System.Func<Tally,int> metric, int minimum, System.Func<int,string> detail, double weight = 50)
            => AddBest(candidates, players, title, metric, minimum, detail, weight);
        if (mode == Mode.CapGrab || mode == Mode.TeamCapGrab)
            Best("CAP COLLECTOR", t => t.score, 3, n => $"{n} CAPS SCORED", 83);
        if (mode == Mode.TeamCapGrab)
            Best("CAP GUARDIAN", t => t.denies, 2, n => $"{n} FRIENDLY CAPS SAVED", 84);
        if (mode == Mode.Domination)
        {
            Best("CONQUEROR", t => t.captures, 2, n => $"{n} POINTS CAPTURED", 86);
            Best("ZONE WARDEN", t => t.zoneSeconds, 20, n => $"{n/60}:{n%60:00} ON CONTROL POINTS", 79);
        }
        if (mode == Mode.GoldenCap)
        {
            Best("CROWN KEEPER", t => t.score, 10, n => $"{n} SCORING SECONDS", 87);
            Best("ROYAL REIGN", t => t.longestHold, 10, n => $"{n}s UNINTERRUPTED HOLD", 83);
        }
        if (mode == Mode.CapHeist)
        {
            Best("MASTERMIND", t => t.score, 1, n => $"{n} ENEMY CAPS CAPTURED", 88);
            Best("CAP RESCUER", t => t.returns, 1, n => $"{n} FRIENDLY CAPS RETURNED", 82);
        }
        if (mode == Mode.TeamCombat || mode == Mode.TeamCapGrab || mode == Mode.Domination || mode == Mode.CapHeist)
            Best("WINGMAN", t => t.assists, 2, n => $"{n} ELIMINATION ASSISTS", 76);
        if (mode == Mode.CapHeist || mode == Mode.GoldenCap)
            Best("LAST LINE", t => t.carrierStops, 1, n => $"{n} CARRIERS STOPPED", 78);
        Best("CAPSHOT KING", t => t.capshots, 1, n => n == 1 ? "1 CAPSHOT" : $"{n} CAPSHOTS", 66);
        Best("ON A ROLL", t => t.bestStreak, MinStreak, n => $"{n} KILLS IN A ROW", 70);
        Best("CHAIN REACTION", t => t.bestMultiKill, MinMultiKill, n => n == 2 ? "DOUBLE KILL" : n == 3 ? "TRIPLE KILL" : $"{n} RAPID KILLS", 73);
        Best("DEMOLITION EXPERT", t => t.grenadeKills, 1, n => $"{n} GRENADE KILLS", 57);
        Best("STICKY FINGERS", t => t.sticks, 1, n => $"{n} GRENADE STICKS", 54);
        Best("CAP THIEF", t => t.snatches, 1, n => $"{n} CAPS SNATCHED", 60);
        Best("UNTOUCHABLE", t => t.deaths == 0 && t.kills >= UntouchableMinKills ? t.kills : 0,
            UntouchableMinKills, n => "0 DEATHS", 72);
        Best("DEADEYE", t => t.shots >= 30 ? (int)(100L*t.hits/t.shots) : 0, 35, n => $"{n}% SHOT ACCURACY", 63);
        Best("LONGSHOT", t => t.longestKillDecimeters, 200, n => $"{n/10}.{n%10}m ELIMINATION", 65);
        Best("SHUTDOWN", t => t.shutdowns, 1, n => $"{n} ENEMY STREAKS ENDED", 67);
        Best("ARSENAL MASTER", t => (t.weaponMask & 15) == 15 ? t.kills : 0, 4, n => "ALL FOUR GUN FORMS", 69);
        Best("COMEBACK KID", t => t.won ? t.comeback : 0, 3, n => $"{n} POINT DEFICIT OVERTURNED", 77);
        // Do not duplicate the same snatches as Cap Thief: require at least one shove.
        Best("CLOSE QUARTERS", t => t.grabs > t.snatches ? t.grabs : 0, 2, n => $"{n} MELEE ELIMINATIONS", 56);
        Best("AVENGER", t => t.paybacks, MinPaybacks, n => $"{n} PAYBACKS", 50);
        Best("FIRST BLOOD", t => t.firstBlood ? 1 : 0, 1, n => "THE MATCH'S FIRST KILL", 34);
        Best("PUNCHING BAG", t => t.deaths, MinDeaths, n => $"{n} DEATHS", 25);
        return Select(candidates);
    }

    public static int UpgradeTiers(long upgrades, int mods)
    {
        int total = 0;
        for (int i = 0; i < CoopRules.UpgradeCount; i++) total += CoopRules.Level(upgrades, (CoopUpgrade)i);
        for (int i = 0; i < StationRules.ModCount; i++) total += StationRules.Level(mods, (CoopMod)i);
        return total;
    }

    public static List<Award> ChooseCoop(IList<Tally> players)
    {
        var candidates = new List<Candidate>();
        if (players == null || players.Count < 2) return new List<Award>();
        void Best(string title, System.Func<Tally,int> metric, int minimum, System.Func<int,string> detail, double weight)
            => AddBest(candidates, players, title, metric, minimum, detail, weight);
        Best("SHARPSHOOTER", t => t.capshots, 1, n => $"{n} CAPSHOTS", 66);
        Best("DRONE SLAYER", t => t.kills, 1, n => $"{n} INFECTED", 65);
        Best("LIFELINE", t => t.revives, 1, n => $"{n} REVIVE" + (n == 1 ? "" : "S"), 87);
        Best("UNTOUCHABLE", t => t.downs == 0 && t.deaths == 0 && t.kills >= UntouchableMinKills ? t.kills : 0,
            UntouchableMinKills, n => "NEVER WENT DOWN", 72);
        Best("ENGINEER", t => t.upgradeTiers, 1, n => $"{n} UPGRADE TIERS", 62);
        Best("HEAVY HITTER", t => t.damage, 1000, n => $"{n:N0} DAMAGE", 64);
        Best("PATHFINDER", t => t.doorScrap, 1, n => $"{n:N0} SCRAP FOR DOORS", 82);
        Best("BIG SPENDER", t => t.scrapSpent, 1000, n => $"{n:N0} SCRAP SPENT", 46);
        int kills = 0, damage = 0, revives = 0, doors = 0;
        foreach (Tally t in players)
        {
            kills = System.Math.Max(kills,t.kills); damage = System.Math.Max(damage,t.damage);
            revives = System.Math.Max(revives,t.revives); doors = System.Math.Max(doors,t.doorScrap);
        }
        int Contribution(Tally t)
        {
            if (t.kills < 3 && t.revives == 0 && t.doorScrap == 0) return 0;
            // Normalize by category leaders; omit inactive categories rather than rewarding raw scrap income.
            double sum = 0, weight = 0;
            void Add(int value, int max, double w) { if (max <= 0) return; sum += w*value/max; weight += w; }
            Add(t.kills,kills,25); Add(t.damage,damage,25); Add(t.revives,revives,30); Add(t.doorScrap,doors,20);
            return weight > 0 ? (int)System.Math.Round(100*sum/weight) : 0;
        }
        Best("MOST VALUABLE DRONE", Contribution, 40, n => $"{n}% OF CATEGORY LEADERS", 90);
        return Select(candidates);
    }

    private static void AddBest(List<Candidate> candidates, IList<Tally> players, string title,
        System.Func<Tally,int> score, int minimum, System.Func<int,string> detail, double weight)
    {
        int best = -1;
        for (int i = 0; i < players.Count; i++)
        {
            int value = score(players[i]);
            if (value < minimum) continue;
            if (best < 0 || value > score(players[best]) || (value == score(players[best]) && WinsTie(players[i],players[best]))) best = i;
        }
        if (best < 0) return;
        Tally winner = players[best];
        int n = score(winner);
        candidates.Add(new Candidate {
            award = new Award { title = title, detail = detail(n), actor = winner.actor, name = winner.name },
            merit = weight + 10*System.Math.Min(2, System.Math.Log(n/(double)minimum,2)), order = candidates.Count
        });
    }

    private static bool WinsTie(Tally candidate, Tally current) =>
        candidate.kills > current.kills || (candidate.kills == current.kills && candidate.actor < current.actor);

    private static List<Award> Select(List<Candidate> candidates)
    {
        var awards = new List<Award>();
        var counts = new Dictionary<int,int>();
        while (awards.Count < MaxAwards)
        {
            int best = -1;
            double merit = double.NegativeInfinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                Candidate c = candidates[i];
                counts.TryGetValue(c.award.actor,out int count);
                if (count >= MaxAwardsPerPlayer || count == 0 && counts.Count >= MaxShowcasedPlayers) continue;
                double value = c.merit - count * 14 + (count == 0 ? 8 : 0);
                if (value > merit || value == merit && best >= 0 && c.order < candidates[best].order)
                { best = i; merit = value; }
            }
            if (best < 0) break;
            Award award = candidates[best].award;
            candidates.RemoveAt(best);
            counts.TryGetValue(award.actor,out int previous);
            counts[award.actor] = previous + 1;
            awards.Add(award);
        }
        return awards;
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
