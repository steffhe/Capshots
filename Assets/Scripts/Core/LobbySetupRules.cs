// Stable MatchMode integer values, kept in Core for EditMode tests without Fusion dependencies.
public static class LobbySetupRules
{
    public static bool IsTeamMode(int mode) => mode == 1 || mode == 4 || mode == 5 || mode == 8;
    // Actor identity and live match mode, never a retained lobby preference, determine hostility.
    public static bool AreEnemies(int mode, int actorA, int actorB, int teamA, int teamB)
    {
        if (actorA == actorB || mode == 6) return false;
        if (!IsTeamMode(mode)) return true;
        return teamA < 0 || teamB < 0 || teamA != teamB;
    }
    public static bool ValidPvP(int mode) => mode >= 0 && mode <= 8 && mode != 6;
    public static bool ValidTeam(int team) => team >= -1 && team <= 1;
    public static int BotLimit(bool coop, int capacity) => System.Math.Max(0, System.Math.Min(coop ? 3 : 7, capacity - 1));
    public static int TargetLimit(bool timed) => timed ? 20 : 50;
    public const int DefaultScoreLimit = 20;
    // A score limit of 0 is AUTO where the mode allows it (CapObjectiveRules.AutoCapTarget); elsewhere
    // AUTO falls back to the default score limit
    public static int ClampLimit(int value, bool timed, bool autoAllowed = false) =>
        !timed && value <= 0 ? (autoAllowed ? 0 : DefaultScoreLimit) : System.Math.Max(1, System.Math.Min(TargetLimit(timed), value));

    // Independent score/time values survive toggles and fixed-objective mode changes.
    public static int DraftLimit(bool timed, int score, int minutes, int fixedTarget, bool autoAllowed = false)
        => timed ? ClampLimit(minutes, true) : fixedTarget > 0 ? fixedTarget : ClampLimit(score, false, autoAllowed);

    // The room's "killcount" for a score limit (AUTO as CapObjectiveRules.AutoTarget), and back
    public static int RoomTarget(int limit) => limit <= 0 ? CapObjectiveRules.AutoTarget : limit;
    public static int LimitFromRoom(int killcount, bool autoAllowed) =>
        killcount == CapObjectiveRules.AutoTarget ? (autoAllowed ? 0 : DefaultScoreLimit) : System.Math.Max(1, killcount);

    public static int ModeColumns(bool phone, float width) => phone || width < 780f ? 2 : 4;

    // Give explicit preferences priority, with deterministic tie-breaking (input sorted by actor).
    // Both teams differ by at most one human. Auto/overflow picks fill remaining capacity.
    public static int[] AssignTeams(int[] preferences)
    {
        if (preferences == null) return new int[0];
        int n = preferences.Length;
        var teams = new int[n];
        for (int i = 0; i < n; i++) teams[i] = -1;
        int blue = 0, red = 0, max = (n + 1) / 2;
        for (int i = 0; i < n; i++)
        {
            if (preferences[i] == 0 && blue < max && (blue < n / 2 || red <= n / 2)) { teams[i] = 0; blue++; }
            else if (preferences[i] == 1 && red < max && (red < n / 2 || blue <= n / 2)) { teams[i] = 1; red++; }
        }
        for (int i = 0; i < n; i++)
        {
            if (teams[i] >= 0) continue;
            if (blue <= red) { teams[i] = 0; blue++; }
            else { teams[i] = 1; red++; }
        }
        return teams;
    }
}
