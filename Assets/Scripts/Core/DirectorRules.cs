// Pure rules of Outbreak's AI Director (host: Manager.CoopDirector.cs), shared with EditMode tests. Each
// survivor carries a stress level (0-1) that rises with damage taken, going down and infected close by,
// and drains once they're out of the fight. A paced wave builds up (spawns come quicker while the squad
// is calm), peaks, then relaxes: once the most stressed survivor has held at the peak for a moment,
// spawning stops until the squad has calmed down and thinned the field (at most MaxRelaxes a wave),
// with the existing final surge for the last quarter. From SpecialFirstWave the Director also sends
// special infected (Spitter, Bloater, Latcher) on its own timer, outside the wave's composition, and a
// Bloater's bile calls a horde onto whoever it hit.
using System;

public static class DirectorRules
{
    // Stress from a hit: this much per whole health bar lost
    public const float DamageStress = 1.5f;
    public const float DownedStress = 0.5f;
    // Per infected within NearbyRadius (up to NearbyCap of them), a second
    public const float NearbyRadius = 6f;
    public const int NearbyCap = 4;
    public const float NearbyStressPerSecond = 0.05f;
    // Drains this fast once nothing has hurt them for DecayDelay and nothing is close by
    public const float DecayDelay = 2.5f;
    public const float DecayPerSecond = 0.1f;

    // The peak: the most stressed survivor at PeakAt or more for PeakHoldSeconds starts a relax (not before
    // RelaxEarliest of the wave has come in)
    public const float PeakAt = 0.85f;
    public const float PeakHoldSeconds = 3f;
    public const float RelaxEarliest = 0.2f;
    public const int MaxRelaxes = 2;
    // The relax ends after RelaxMaxSeconds, or from RelaxMinSeconds once everyone is below RelaxBelow and
    // the squad has cut the field to its own size
    public const float RelaxBelow = 0.35f;
    public const float RelaxMinSeconds = 5f;
    public const float RelaxMaxSeconds = 14f;
    // Build-up spawn interval: quicker while the squad is calm, slower near the peak
    public const float CalmIntervalScale = 0.8f;
    public const float TenseIntervalScale = 1.2f;

    // Specials: from this (scaling) wave, every SpecialSeconds (by difficulty), the first SpecialOpening
    // into a fight, while the fight is open (still coming in, or a hold running; never the quest boss's),
    // it isn't relaxing, nobody is at the peak and fewer than MaxSpecials are alive
    public const int SpecialFirstWave = 4;
    public const float SpecialSeconds = 28f;
    public const float SpecialOpening = 12f;
    // Bile hordes: HordeSize infected drawn onto the biled survivor, in bursts every HordeBurstSeconds;
    // a new horde waits HordeCooldown after the last one was called
    public const float HordeBurstSeconds = 0.6f;
    public const float HordeCooldown = 20f;

    public static float AddDamage(float stress, int damage, int maxHealth) =>
        Clamp(stress + Math.Max(0, damage) / (float)Math.Max(1, maxHealth) * DamageStress);

    // One step of dt seconds: close infected push it up; with none close and no hit for DecayDelay it drains
    public static float Step(float stress, int nearby, float sinceHurt, float dt)
    {
        int close = Math.Min(NearbyCap, Math.Max(0, nearby));
        if (close > 0) return Clamp(stress + close * NearbyStressPerSecond * dt);
        return sinceHurt >= DecayDelay ? Clamp(stress - DecayPerSecond * dt) : stress;
    }

    // Temporary pressure only. Recharging removes the energy penalty without waiting for stress decay.
    public static float ResourcePressure(float health, float energy, int grenades) =>
        0.12f * Clamp(1f - health * 2f) + 0.15f * Clamp(1f - energy * 4f) + (grenades <= 0 ? 0.05f : 0f);

    public static float SpawnIntervalScale(float squadStress) =>
        CalmIntervalScale + (TenseIntervalScale - CalmIntervalScale) * Clamp(squadStress);

    public static bool ShouldRelax(float peakSeconds, int relaxes, int spawnIndex, int total) =>
        peakSeconds >= PeakHoldSeconds && relaxes < MaxRelaxes && spawnIndex >= (int)Math.Ceiling(total * RelaxEarliest)
        && spawnIndex < WaveRules.SurgeIndex(total);

    public static bool RelaxOver(float seconds, float squadStress, int alive, int squad) =>
        seconds >= RelaxMaxSeconds || (seconds >= RelaxMinSeconds && squadStress <= RelaxBelow && alive <= Math.Max(1, squad));

    // The stage of a paced wave's curve after this spawn index: the surge from its index on (never out of
    // a relax), otherwise unchanged (the relax starts by ShouldRelax and ends by RelaxOver)
    public static byte NextStage(byte stage, bool paced, int spawnIndex, int total)
    {
        if (!paced || stage == WaveRules.StageSurge || stage == WaveRules.StageLull) return stage;
        return spawnIndex >= WaveRules.SurgeIndex(total) ? WaveRules.StageSurge : stage;
    }

    public static float SpecialInterval(CoopDifficulty difficulty) =>
        SpecialSeconds * InfectedRules.DifficultyFor(difficulty).spawnInterval;

    public static int MaxSpecials(int squad) => 1 + Math.Max(1, squad) / 2;

    public static bool CanSendSpecial(int wave, bool fightOpen, bool relaxing, float squadStress, int specialsAlive, int squad) =>
        wave >= SpecialFirstWave && fightOpen && !relaxing && squadStress < PeakAt && specialsAlive < MaxSpecials(squad);

    public static bool IsSpecial(InfectedKind kind) =>
        kind == InfectedKind.Spitter || kind == InfectedKind.Bloater || kind == InfectedKind.Latcher;

    // Whether a living special counts against MaxSpecials: a Latcher only when the Director sent it
    // (one rolled into a wave's composition leaves the slots to the Director)
    public static bool TakesSpecialSlot(InfectedKind kind, bool directorSent) =>
        IsSpecial(kind) && (kind != InfectedKind.Latcher || directorSent);

    // Which special to send (seeded by the run, the wave and how many came before): one of the kinds open
    // at this wave, preferring one that isn't alive already (aliveMask: bit per InfectedKind)
    public static InfectedKind PickSpecial(int seed, int wave, int index, int aliveMask)
    {
        InfectedKind[] pool = wave >= InfectedRules.Definition(InfectedKind.Latcher).UnlockWave
            ? new[] { InfectedKind.Spitter, InfectedKind.Bloater, InfectedKind.Latcher }
            : new[] { InfectedKind.Spitter, InfectedKind.Bloater };
        int start = Roll(seed, wave, index) % pool.Length;
        for (int i = 0; i < pool.Length; i++)
        {
            InfectedKind kind = pool[(start + i) % pool.Length];
            if ((aliveMask & (1 << (int)kind)) == 0) return kind;
        }
        return pool[start];
    }

    public static int HordeSize(int squad, CoopDifficulty difficulty) =>
        Math.Max(1, (int)Math.Ceiling((4 + 2 * Math.Max(1, squad)) * InfectedRules.DifficultyFor(difficulty).budget));

    // The horde: mostly Standards, every third a Rusher once they're about
    public static InfectedKind HordeKind(int index, int wave) =>
        index % 3 == 2 && wave >= InfectedRules.Definition(InfectedKind.Rusher).UnlockWave ? InfectedKind.Rusher : InfectedKind.Standard;

    private static int Roll(int seed, int wave, int index)
    {
        unchecked
        {
            uint hash = (uint)seed ^ ((uint)wave * 0x9E3779B9u) ^ ((uint)(index + 1) * 0x85EBCA6Bu);
            hash ^= hash >> 16;
            hash *= 0x7FEB352Du;
            hash ^= hash >> 15;
            return (int)(hash % 1000u);
        }
    }

    private static float Clamp(float value) => value < 0f ? 0f : value > 1f ? 1f : value;
}
