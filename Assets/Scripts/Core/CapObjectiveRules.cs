// Objective constants and scoring rules shared by the host and EditMode tests.
public static class CapObjectiveRules
{
    public const int GoldenScoreToWin = 60;
    public const int HeistScoreToWin = 3;
    // The AUTO target of Cap Grab, Team Cap Grab and Team Deathmatch. A room sends it as "killcount" (a positive value is a target the host
    // picked); the host settles the real target from the players and bots in the match until play starts.
    public const int AutoTarget = -1;
    // Shown and used until the host's first settled target arrives
    public const int DefaultCapTarget = 10, DefaultTeamKillTarget = 40;
    public static bool AllowsAutoTarget(int mode) => mode == 1 || mode == 2 || mode == 4;
    public static int AutoTargetFor(int mode, int participants) =>
        mode == 1 ? AutoTeamKillTarget(participants) : AutoCapTarget(participants);
    public static int DefaultAutoTarget(int mode) => mode == 1 ? DefaultTeamKillTarget : DefaultCapTarget;
    // Kills come faster the more drones there are: about 12 a minute for the leading team with eight
    public static int AutoTeamKillTarget(int participants) =>
        participants <= 2 ? 10 : participants <= 4 ? 20 : participants <= 6 ? 30 : participants <= 8 ? 40 : 50;
    public static int AutoCapTarget(int participants) =>
        participants <= 3 ? 5 : participants <= 6 ? 10 : participants <= 8 ? 15 : 20;
    public const float ReturnSeconds = 15f;
    public const float PickupRadius = 1.6f;
    public const float CaptureRadius = 2.5f;
    public const float DeckTolerance = 0.65f;
    public static bool SameDeck(float a, float b) => System.Math.Abs(a - b) <= DeckTolerance;
    public static bool SafeHeistSpawn(float ownDistance,float enemyDistance) => enemyDistance >= 8f && ownDistance <= enemyDistance + 8f;
    public static float HeistSpawnBias(float ownDistance,float enemyDistance) => System.Math.Max(-20f,System.Math.Min(20f,(enemyDistance-ownDistance)*.4f));
    public static int DeckDirection(float deltaY) => deltaY > 2.5f ? 1 : deltaY < -2.5f ? -1 : 0;
    // Encoded actor zero means not carried; home and dropped are separate states.
    public static bool CanTake(int objectiveTeam, int playerTeam, bool golden, bool atHome)
        => golden || (playerTeam >= 0 && playerTeam <= 1 && playerTeam != objectiveTeam);
    public static bool CanReturn(int objectiveTeam, int playerTeam, bool atHome)
        => !atHome && objectiveTeam == playerTeam;
    public static bool CanCapture(int playerTeam, int carriedTeam, bool ownHome, bool inBase)
        => playerTeam >= 0 && playerTeam <= 1 && carriedTeam == 1 - playerTeam && ownHome && inBase;
}
