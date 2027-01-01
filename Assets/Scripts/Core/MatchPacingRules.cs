// End-of-match pacing: stage lengths, the majority vote to skip the cinematics, closing the map vote
// early once every human has voted, and the shorter sequence after very short matches. The host
// applies these in Manager.Voting / Manager.Highlights; kept here so the EditMode tests can check them.
public static class MatchPacingRules
{
    // The results screen and map vote
    public const float ResultsSeconds = 16f;
    // Matches shorter than this (active play) skip the Play of the Game
    public const float ShortMatchSeconds = 90f;
    // A skip is only accepted while at least this much of the cinematics is left
    public const float SkipLeadSeconds = 2f;
    // From a passed skip vote to the results opening: the cut to black plus the results fade
    public const float SkipToResultsSeconds = 1.7f;
    // Once everyone has voted: the vote stays open this long (to see the winner), and the results
    // stay up at least MinResultsSeconds in total (XP and rewards)
    public const float VoteCloseSeconds = 3f;
    public const float MinResultsSeconds = 8f;
    // The countdown (the map's overview) on the next map of a private room: everyone is already in it,
    // so it only bridges the load. The deployment after it keeps its full length.
    public const int NextMapStartSeconds = 2;

    public static bool IsShortMatch(float activeSeconds) => activeSeconds < ShortMatchSeconds;

    // A strict majority of the humans still in the match (bots never vote)
    public static int SkipVotesNeeded(int humans) => humans <= 0 ? 0 : humans / 2 + 1;
    public static bool SkipPasses(int votes, int humans) => humans > 0 && votes >= SkipVotesNeeded(humans);

    public static bool EveryoneVoted(int votes, int humans) => humans > 0 && votes >= humans;

    // Seconds left on the vote after everyone has voted; never longer than what was left. sinceOpen is
    // negative while the results are still to come (a vote cast during the replays or awards).
    public static float EarlyVoteClose(float remaining, float sinceOpen)
        => System.Math.Min(remaining, System.Math.Max(VoteCloseSeconds, MinResultsSeconds - sinceOpen));
}
