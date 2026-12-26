using System;
using System.Collections.Generic;

// Session stats: what a group has done together in one lobby, carried from map to map until the
// room changes. Each machine keeps its own copy (Manager.SessionStats.cs feeds it): everyone's match
// totals from the final scoreboard, and the local player's head-to-head record against each opponent
// from the kill feed. Players are matched by name, since actors change between maps and on a rejoin
// or host migration. Nothing here is networked or saved; leaving the room starts a new session.
public static class SessionStats
{
    public sealed class Entry
    {
        public string name;
        public int matches, wins, points, capshots, deaths;
        // The local player's record against this player: kills on them, and deaths to them
        public int beaten, lostTo;
    }

    private static string sessionKey;
    private static readonly List<Entry> entries = new List<Entry>();

    // Matches recorded this session (the current one counts once its results are shown)
    public static int Matches { get; private set; }

    public static IReadOnlyList<Entry> Entries => entries;

    // Starts a new session when the room changes; the same room (a rejoin) keeps its record
    public static void Use(string key)
    {
        key = key ?? "";
        if (key == sessionKey) return;
        sessionKey = key;
        entries.Clear();
        Matches = 0;
    }

    public static Entry Find(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (Entry entry in entries)
            if (entry.name == name) return entry;
        return null;
    }

    private static Entry Get(string name)
    {
        Entry entry = Find(name);
        if (entry != null) return entry;
        entry = new Entry { name = name };
        entries.Add(entry);
        return entry;
    }

    // A counted kill involving the local player: they beat the opponent, or lost to them
    public static void CountDuel(string opponent, bool won)
    {
        if (string.IsNullOrEmpty(opponent)) return;
        Entry entry = Get(opponent);
        if (won) entry.beaten++;
        else entry.lostTo++;
    }

    public struct MatchLine
    {
        public string name;
        public bool won;
        public int points, capshots, deaths;
    }

    // One finished match's final scoreboard
    public static void CountMatch(IList<MatchLine> lines)
    {
        Matches++;
        foreach (MatchLine line in lines)
        {
            if (string.IsNullOrEmpty(line.name)) continue;
            Entry entry = Get(line.name);
            entry.matches++;
            if (line.won) entry.wins++;
            entry.points += line.points;
            entry.capshots += line.capshots;
            entry.deaths += line.deaths;
        }
    }

    // Session standings: most wins, then points, then capshots, then fewer deaths, then name.
    // Only players who finished a match this session are ranked.
    public static List<Entry> Standings()
    {
        var ranked = entries.FindAll(e => e.matches > 0);
        ranked.Sort(Compare);
        return ranked;
    }

    private static int Compare(Entry x, Entry y)
    {
        int byStats = CompareStats(x, y);
        return byStats != 0 ? byStats : string.CompareOrdinal(x.name, y.name);
    }

    private static int CompareStats(Entry x, Entry y)
    {
        if (x.wins != y.wins) return y.wins.CompareTo(x.wins);
        if (x.points != y.points) return y.points.CompareTo(x.points);
        if (x.capshots != y.capshots) return y.capshots.CompareTo(x.capshots);
        return x.deaths.CompareTo(y.deaths);
    }

    // The session MVP: the top of the standings, once two matches are in and nobody ties them
    public static Entry Mvp()
    {
        if (Matches < 2) return null;
        List<Entry> ranked = Standings();
        if (ranked.Count == 0 || ranked[0].wins + ranked[0].points == 0) return null;
        if (ranked.Count > 1 && CompareStats(ranked[0], ranked[1]) == 0) return null;
        return ranked[0];
    }

    // The opponent who has beaten the local player most more often than not (at least two up), or null
    public static Entry Nemesis(string localName) => MostLopsided(localName, false);

    // The opponent the local player has beaten most more often than not (at least two up), or null
    public static Entry Prey(string localName) => MostLopsided(localName, true);

    private static Entry MostLopsided(string localName, bool mine)
    {
        Entry best = null;
        int bestLead = 1;
        foreach (Entry entry in entries)
        {
            if (entry.name == localName) continue;
            int lead = mine ? entry.beaten - entry.lostTo : entry.lostTo - entry.beaten;
            if (lead > bestLead || (lead == bestLead && best != null && (mine ? entry.beaten > best.beaten : entry.lostTo > best.lostTo)))
            {
                best = entry;
                bestLead = lead;
            }
        }
        return best;
    }

    // "3–5": the local player's kills on the opponent, then the opponent's on them
    public static string Record(Entry entry) => entry == null ? "0–0" : $"{entry.beaten}–{entry.lostTo}";
}
