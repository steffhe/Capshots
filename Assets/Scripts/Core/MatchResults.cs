using System.Collections.Generic;

// Rules shared by the end-of-match presentation and the host's map vote.
public static class MatchResults
{
    public static string KillDeathRatio(int kills, int deaths)
    {
        if (deaths == 0) return kills > 0 ? "∞" : "—";
        return ((double)kills / deaths).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
    }

    // Absent vote options have a negative count. A no-vote match ties all available options.
    public static List<int> VoteLeaders(IList<int> counts)
    {
        var leaders = new List<int>();
        int most = 0;
        for (int i = 0; i < counts.Count; i++)
        {
            int count = counts[i];
            if (count < most) continue;
            if (count > most)
            {
                most = count;
                leaders.Clear();
            }
            leaders.Add(i);
        }
        return leaders;
    }
}
