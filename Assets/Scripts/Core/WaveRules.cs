// Pure Outbreak pacing rules (standard and Endless runs, and each map's run length), shared by the host's
// wave director, the menu and EditMode tests.
using System;

public static class WaveRules
{
    public const int FinalWave = 10;
    // Containment 09, the dedicated facility, runs twice as long (its door, power and boss progression)
    public const string FacilityMap = "Containment 09";
    public const int FacilityFinalWave = 20;
    // Endless runs keep going; this only bounds the numbers
    public const int MaxWave = 999;
    public const int BossInterval = 5;
    public const int MaxSurvivors = 4;
    public const int MaxActive = 12;
    public const float PreparationSeconds = 25f;
    public const float FacilityPreparationSeconds = 45f;
    public const float SpawnInterval = 1.25f;

    public static int Budget(int wave, int survivors)
    {
        if (wave < 1 || wave > MaxWave) throw new ArgumentOutOfRangeException(nameof(wave));
        if (survivors < 1 || survivors > MaxSurvivors) throw new ArgumentOutOfRangeException(nameof(survivors));
        return (int)Math.Ceiling((8 + (wave - 1) * 4) * (1 + (survivors - 1) * 0.6));
    }

    // The standard run's length on a map (by name)
    public static int FinalWaveFor(string map) => map == FacilityMap ? FacilityFinalWave : FinalWave;

    // The standard run is won by clearing the final wave; an Endless run never is
    public static bool IsFinalWave(int wave, bool endless, int finalWave = FinalWave) => !endless && wave >= finalWave;

    public static int SpawnCount(int remaining, int active)
    {
        return Math.Max(0, Math.Min(remaining, Math.Min(3, MaxActive - active)));
    }
}
