// Pure Outbreak pacing rules (standard and Endless runs, each map's run length, the intensity curve
// inside a wave: build-up, a lull, then a final surge, and when the last few infected are marked for
// the squad), shared by the host's wave director, the HUD, the menu and EditMode tests.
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
    // Containment 09 runs as an operation (OperationRules), which has no Endless
    public static bool HasEndless(string map) => map != FacilityMap;
    // The run length shown in menus and listings
    public static string RunLength(string map, bool endless) =>
        map == FacilityMap ? OperationRules.ObjectiveCount + " OBJECTIVES" : endless ? "ENDLESS" : FinalWaveFor(map) + " WAVES";

    // The standard run is won by clearing the final wave; an Endless run never is
    public static bool IsFinalWave(int wave, bool endless, int finalWave = FinalWave) => !endless && wave >= finalWave;

    public static int SpawnCount(int remaining, int active)
    {
        return Math.Max(0, Math.Min(remaining, Math.Min(3, MaxActive - active)));
    }

    // Stragglers: once a wave has spawned everyone and only this few are left for this long, they're
    // marked on every survivor's HUD and hunt the squad
    public const int StragglerCount = 3;
    public const float StragglerSeconds = 20f;

    public static bool IsStragglerPhase(int toSpawn, int alive) => toSpawn == 0 && alive > 0 && alive <= StragglerCount;

    // The intensity curve of an ordinary wave from wave 3 with at least PacedWaveMinimum infected: it
    // builds up, pauses spawning once half have come in (the lull, until the squad has thinned the field
    // to its own size, LullMinSeconds to LullMaxSeconds), then the last quarter comes in as a surge:
    // quicker spawns and one more per burst
    public const int PacedWaveMinimum = 12;
    public const int PacedFirstWave = 3;
    public const float LullAt = 0.5f, SurgeAt = 0.75f;
    public const float LullMinSeconds = 4f, LullMaxSeconds = 10f;
    public const float SurgeIntervalScale = 0.6f;
    public const int SurgeExtraBurst = 1;

    // Networked stage of the wave's curve (Manager.WaveStage): append only
    public const byte StageBuildUp = 0, StageLull = 1, StageAfterLull = 2, StageSurge = 3;

    public static bool IsPaced(int wave, int total, bool bossOrQuest) => !bossOrQuest && wave >= PacedFirstWave && total >= PacedWaveMinimum;
    public static int LullIndex(int total) => (int)Math.Ceiling(total * LullAt);
    public static int SurgeIndex(int total) => (int)Math.Ceiling(total * SurgeAt);
    public static bool LullOver(float seconds, int alive, int squad) =>
        seconds >= LullMaxSeconds || (seconds >= LullMinSeconds && alive <= Math.Max(1, squad));

    // The stage after this spawn index (the lull itself ends by LullOver)
    public static byte NextStage(byte stage, bool paced, int spawnIndex, int total)
    {
        if (!paced) return stage;
        if (stage == StageBuildUp && spawnIndex >= LullIndex(total)) return StageLull;
        if (stage == StageAfterLull && spawnIndex >= SurgeIndex(total)) return StageSurge;
        return stage;
    }
}
