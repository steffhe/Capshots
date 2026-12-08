// Scoring favors a short, exceptional sequence rather than a long ordinary streak.
// Stable ties keep the earlier clip, which avoids always selecting the final kill.
public static class HighlightRules
{
    public static int Score(int multiKill, int endedStreak, bool capshot, bool snatch, bool objectiveDefense = false)
        => 10 + System.Math.Max(0, System.Math.Min(multiKill, 4) - 1) * 24
            + System.Math.Min(System.Math.Max(0, endedStreak), 10) * 3 + (capshot ? 12 : 0) + (snatch ? 16 : 0) + (objectiveDefense ? 22 : 0);
    public static int Reason(int multiKill, int endedStreak, bool capshot, bool snatch, bool objectiveDefense = false)
        => multiKill >= 2 ? 1 : objectiveDefense ? 5 : snatch ? 2 : endedStreak >= 3 ? 3 : capshot ? 4 : 0;
    public static bool Qualifies(int multiKill, int endedStreak, bool snatch, bool objectiveDefense)
        => multiKill >= 2 || endedStreak >= 3 || snatch || objectiveDefense;

    // The two clips may show the same action even if their lethal/scoring ticks differ.
    public static bool Overlaps(int actor, int tick, int otherActor, int otherTick, int windowTicks)
        => actor >= 0 && actor == otherActor && System.Math.Abs((long)tick - otherTick) <= windowTicks;

    public static float FinishSeconds(float intro, float objective, float final, float best, float banner)
        => intro + objective + final + best + banner;

    public static bool Prefer(int candidate, int current) => candidate > current;
}
