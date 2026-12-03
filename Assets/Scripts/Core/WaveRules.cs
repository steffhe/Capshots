// Pure Outbreak pacing rules (standard and Endless runs), shared by the host's wave director and EditMode tests.
using System;

public static class WaveRules
{
    public const int FinalWave = 10;
    // Endless runs keep going; this only bounds the numbers
    public const int MaxWave = 999;
    public const int BossInterval = 5;
    public const int MaxSurvivors = 4;
    public const int MaxActive = 12;
    public const float PreparationSeconds = 25f;
    public const float SpawnInterval = 1.25f;

    public static int Budget(int wave, int survivors)
    {
        if (wave < 1 || wave > MaxWave) throw new ArgumentOutOfRangeException(nameof(wave));
        if (survivors < 1 || survivors > MaxSurvivors) throw new ArgumentOutOfRangeException(nameof(survivors));
        return (int)Math.Ceiling((8 + (wave - 1) * 4) * (1 + (survivors - 1) * 0.6));
    }

    // The standard run is won by clearing the final wave; an Endless run never is
    public static bool IsFinalWave(int wave, bool endless) => !endless && wave >= FinalWave;

    public static int SpawnCount(int remaining, int active)
    {
        return Math.Max(0, Math.Min(remaining, Math.Min(3, MaxActive - active)));
    }
}
