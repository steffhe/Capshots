// Objective constants and scoring rules shared by the host and EditMode tests.
public static class CapObjectiveRules
{
    public const int GoldenScoreToWin = 60;
    public const int HeistScoreToWin = 3;
    public const float ReturnSeconds = 15f;
    public const float PickupRadius = 1.6f;
    public const float CaptureRadius = 2.5f;
    public const float DeckTolerance = 0.65f;
    public static bool SameDeck(float a, float b) => System.Math.Abs(a - b) <= DeckTolerance;
    // Encoded actor zero means not carried; home and dropped are separate states.
    public static bool CanTake(int objectiveTeam, int playerTeam, bool golden, bool atHome)
        => golden || (playerTeam >= 0 && playerTeam <= 1 && playerTeam != objectiveTeam);
    public static bool CanReturn(int objectiveTeam, int playerTeam, bool atHome)
        => !atHome && objectiveTeam == playerTeam;
    public static bool CanCapture(int playerTeam, int carriedTeam, bool ownHome, bool inBase)
        => playerTeam >= 0 && playerTeam <= 1 && carriedTeam == 1 - playerTeam && ownHome && inBase;
}
