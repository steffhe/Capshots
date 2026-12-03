// Pure Outbreak pacing rules, shared by the host's wave director and EditMode tests.
using System;

public static class WaveRules
{
    public const int FinalWave = 10;
    public const int MaxSurvivors = 4;
    public const int MaxActive = 12;
    public const float PreparationSeconds = 25f;
    public const float SpawnInterval = 1.25f;

    public static int Budget(int wave, int survivors)
    {
        if (wave < 1 || wave > FinalWave) throw new ArgumentOutOfRangeException(nameof(wave));
        if (survivors < 1 || survivors > MaxSurvivors) throw new ArgumentOutOfRangeException(nameof(survivors));
        return (int)Math.Ceiling((8 + (wave - 1) * 4) * (1 + (survivors - 1) * 0.6));
    }

    public static int SpawnCount(int remaining, int active)
    {
        return Math.Max(0, Math.Min(remaining, Math.Min(3, MaxActive - active)));
    }
}
