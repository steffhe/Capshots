// Pure Outbreak enemy definitions, difficulty scaling, deterministic wave composition, the boss
// (Patient Zero, every fifth wave, with breakable armour), the main quest's four-phase Patient Zero and
// its energy nodes, the Overloader and Corruptor, tougher waves after Containment 09's containment
// failure (Reactor power restored), and Endless scaling past the standard final wave.
using System;
using System.Collections.Generic;

public enum CoopDifficulty : byte
{
    Normal,
    Hard
}

public enum InfectedKind : byte
{
    Standard,
    Rusher,
    Brute,
    Sentinel,
    // Boss: every fifth wave (InfectedRules.IsBossWave). Sent over the network: append only.
    PatientZero,
    // Charges in and explodes, hurting survivors and other infected; killed, it still blows up
    Overloader,
    // Support: shields nearby infected and keeps its distance
    Corruptor,
    // A stationary pylon shielding the quest's Patient Zero in its Overload phase; never in a wave roll
    EnergyNode
}

public enum InfectedAttack : byte
{
    Melee,
    Lunge,
    Shockwave,
    Ranged,
    Explode,
    Support
}

// An infected's glitch dash (InfectedRules.TryDash), networked for its cosmetics: append only
public enum InfectedMove : byte
{
    None,
    // Standing, shaking, about to go
    Tell,
    // The burst itself, in a straight line
    Dash
}

public struct DashDefinition
{
    public float Tell;
    public float Duration;
    public float Speed;
    public float MinRange;
    public float MaxRange;
    public float Cooldown;
    public int UnlockWave;
    // Away from the target (the Sentinel's evasion) rather than at it
    public bool Away;
    // Stops this far short of the target
    public float StopShort;
}

public struct InfectedDefinition
{
    public int Health;
    public int Damage;
    public int ThreatCost;
    public int UnlockWave;
    public float Speed;
    public float AttackRange;
    public float MinimumRange;
    public float TelegraphSeconds;
    public float RecoverySeconds;
    public float LungeSpeed;
    public float BlastRadius;
    public InfectedAttack Attack;
}

public static class InfectedRules
{
    private static readonly InfectedDefinition[] definitions =
    {
        new InfectedDefinition
        {
            Health = 600, Damage = 180, ThreatCost = 1, UnlockWave = 1,
            Speed = 4.2f, AttackRange = 2.2f, TelegraphSeconds = 0.65f,
            RecoverySeconds = 0.9f, Attack = InfectedAttack.Melee,
        },
        new InfectedDefinition
        {
            Health = 460, Damage = 240, ThreatCost = 2, UnlockWave = 3,
            Speed = 6.8f, AttackRange = 7.5f, TelegraphSeconds = 0.75f,
            RecoverySeconds = 1.15f, LungeSpeed = 10f, Attack = InfectedAttack.Lunge,
        },
        new InfectedDefinition
        {
            Health = 1800, Damage = 260, ThreatCost = 4, UnlockWave = 4,
            Speed = 2.8f, AttackRange = 4.8f, TelegraphSeconds = 1.15f,
            RecoverySeconds = 1.6f, Attack = InfectedAttack.Shockwave,
        },
        new InfectedDefinition
        {
            Health = 520, Damage = 160, ThreatCost = 3, UnlockWave = 7,
            Speed = 2.7f, AttackRange = 18f, MinimumRange = 7f,
            TelegraphSeconds = 1.25f, RecoverySeconds = 1.65f,
            BlastRadius = 1.35f, Attack = InfectedAttack.Ranged,
        },
        // Patient Zero: shockwaves up close; below half health it also fires bolts from range
        new InfectedDefinition
        {
            Health = 6000, Damage = 300, ThreatCost = 0, UnlockWave = WaveRules.BossInterval,
            Speed = 3.1f, AttackRange = 6.5f, TelegraphSeconds = 1.2f,
            RecoverySeconds = 1.4f, BlastRadius = 2.6f, Attack = InfectedAttack.Shockwave,
        },
        // Overloader: rushes in, flashes and explodes (also when killed: Manager.InfectedKilled)
        new InfectedDefinition
        {
            Health = 380, Damage = 320, ThreatCost = 2, UnlockWave = 6,
            Speed = 6.2f, AttackRange = 2.6f, TelegraphSeconds = 0.8f,
            RecoverySeconds = 0f, BlastRadius = 3.6f, Attack = InfectedAttack.Explode,
        },
        // Corruptor: no attack of its own; shields infected within BlastRadius while it lives
        new InfectedDefinition
        {
            Health = 900, Damage = 0, ThreatCost = 4, UnlockWave = 9,
            Speed = 3.2f, AttackRange = 0f, MinimumRange = 9f,
            TelegraphSeconds = 0f, RecoverySeconds = 0f, BlastRadius = 8f, Attack = InfectedAttack.Support,
        },
        // Energy node: doesn't move or attack (health from EnergyNodeHealth)
        new InfectedDefinition
        {
            Health = 1400, Damage = 0, ThreatCost = 0, UnlockWave = int.MaxValue,
            Speed = 0f, Attack = InfectedAttack.Support,
        },
    };

    public const float BossBoltRange = 26f;
    public const float BossPhaseTwo = 0.5f;
    // A cap snatch takes this share of the boss's health instead of killing it outright
    public const float BossSnatchShare = 0.1f;

    // Overloader blasts: damage to other infected in BlastRadius (survivors take its Damage)
    public const int OverloaderInfectedDamage = 600;
    // Infected inside a living Corruptor's BlastRadius take this share of damage and move faster
    public const float ShieldedDamageScale = 0.5f;
    public const float ShieldedSpeedScale = 1.15f;
    // Patient Zero's armour: plates soak half the hull damage until all are broken, then its exposed
    // core takes extra from capshots
    public const int BossArmorPlates = 4;
    public const float BossPlateShare = 0.08f;
    public const float ArmoredHullScale = 0.5f;
    public const float ExposedCoreScale = 1.5f;

    public static int BossPlateHealth(int bossHealth) => Math.Max(1, (int)Math.Ceiling(bossHealth * BossPlateShare));

    // The damage the boss's hull takes from one hit
    public static int BossHullDamage(int damage, int platesLeft, bool capshot)
    {
        if (damage <= 0) return 0;
        if (platesLeft > 0) return Math.Max(1, (int)Math.Ceiling(damage * ArmoredHullScale));
        return capshot ? (int)Math.Ceiling(damage * ExposedCoreScale) : damage;
    }

    public static int ShieldedDamage(int damage) => Math.Max(1, (int)Math.Ceiling(damage * ShieldedDamageScale));

    public static bool IsBossWave(int wave) => wave > 0 && wave % WaveRules.BossInterval == 0;

    // The boss's health for the squad: more players, later boss waves and Hard make it tougher
    public static int BossHealth(int wave, int survivors, CoopDifficulty difficulty)
    {
        int encounter = Math.Max(1, wave / WaveRules.BossInterval);
        float squad = 1f + (Math.Max(1, survivors) - 1) * 0.6f;
        float scale = squad * (1f + (encounter - 1) * 0.5f) * (difficulty == CoopDifficulty.Hard ? 1.15f : 1f);
        return Math.Max(1, (int)Math.Ceiling(Definition(InfectedKind.PatientZero).Health * scale));
    }

    // Which attack the boss starts at this distance: a shockwave when close, and from phase two a
    // bolt when further away. False: keep chasing.
    public static bool BossAttack(float healthFraction, float distance, out InfectedAttack attack)
    {
        InfectedDefinition boss = Definition(InfectedKind.PatientZero);
        attack = InfectedAttack.Shockwave;
        if (distance <= boss.AttackRange) return true;
        attack = InfectedAttack.Ranged;
        return healthFraction <= BossPhaseTwo && distance <= BossBoltRange;
    }

    // The quest's Patient Zero (Containment 09's Vault encounter): four phases. 1 Armored: plates, summons
    // and bolts. 2 Overload (from 70% health): stands still, shielded until its energy nodes are
    // destroyed, firing overload strikes. 3 Exposed: plates gone, capshots deal far more and body shots
    // less. 4 Final breach (from 30%): faster, more summons, and only a capshot (or a snatch) finishes it.
    public const float QuestBossHealthScale = 1.25f;
    public const float QuestOverloadAt = 0.7f;
    public const float QuestFinalBreachAt = 0.3f;
    public const int EnergyNodes = 4;
    public const float EnergyNodeRadius = 8f;

    public static int QuestBossHealth(int wave, int survivors, CoopDifficulty difficulty) =>
        Math.Max(1, (int)Math.Ceiling(BossHealth(wave, survivors, difficulty) * QuestBossHealthScale));

    public static int EnergyNodeHealth(int survivors, CoopDifficulty difficulty)
    {
        float squad = 1f + (Math.Max(1, survivors) - 1) * 0.5f;
        float scale = difficulty == CoopDifficulty.Hard ? 1.15f : 1f;
        return Math.Max(1, (int)Math.Ceiling(Definition(InfectedKind.EnergyNode).Health * squad * scale));
    }

    // Rounded first so a float share (0.3f is 0.30000001) doesn't push an exact threshold up by one
    public static int QuestPhaseThreshold(int maxHealth, float share) => Math.Max(1, (int)Math.Ceiling(Math.Round(maxHealth * (double)share, 3)));

    // The phase after this tick's state (nodesAlive only matters in phase 2)
    public static byte NextQuestBossPhase(byte phase, int health, int maxHealth, int nodesAlive)
    {
        if (phase <= 1) return health <= QuestPhaseThreshold(maxHealth, QuestOverloadAt) ? (byte)2 : (byte)1;
        if (phase == 2) return nodesAlive <= 0 ? (byte)3 : (byte)2;
        if (phase == 3) return health <= QuestPhaseThreshold(maxHealth, QuestFinalBreachAt) ? (byte)4 : (byte)3;
        return 4;
    }

    // The damage the quest boss's hull takes from one hit in a phase
    public static int QuestBossDamage(int damage, byte phase, int platesLeft, bool capshot)
    {
        if (damage <= 0) return 0;
        switch (phase)
        {
            case 2: return 0;
            case 3: return Math.Max(1, (int)Math.Ceiling(damage * (capshot ? 2.5f : 0.5f)));
            case 4: return Math.Max(1, (int)Math.Ceiling(damage * (capshot ? 2f : 0.75f)));
            default: return BossHullDamage(damage, platesLeft, capshot);
        }
    }

    // Health after a hit: a phase can't be skipped past its threshold in one hit, and in the final
    // breach only a capshot (or snatch: capFinish) brings it down
    public static int QuestBossHealthAfter(int health, int damage, int maxHealth, byte phase, bool capFinish)
    {
        if (damage <= 0 || health <= 0) return health;
        int next = health - damage;
        switch (phase)
        {
            case 2: return health;
            case 3: return Math.Max(next, Math.Min(health, QuestPhaseThreshold(maxHealth, QuestFinalBreachAt)));
            case 4: return next <= 0 && !capFinish ? Math.Min(health, 1) : Math.Max(0, next);
            default: return Math.Max(next, Math.Min(health, QuestPhaseThreshold(maxHealth, QuestOverloadAt)));
        }
    }

    // Which attack the quest boss starts at this distance: shockwave up close and bolts from range in
    // every phase but Overload, which only fires overload strikes. False: keep chasing.
    public static bool QuestBossAttack(byte phase, float distance, out InfectedAttack attack)
    {
        attack = InfectedAttack.Ranged;
        if (phase == 2) return distance <= BossBoltRange;
        if (distance <= Definition(InfectedKind.PatientZero).AttackRange)
        {
            attack = InfectedAttack.Shockwave;
            return true;
        }
        return distance <= BossBoltRange;
    }

    public static float QuestBossSpeedScale(byte phase) => phase == 2 ? 0f : phase == 4 ? 1.35f : 1f;

    // Scales its telegraph and recovery times: quicker strikes in Overload, quicker everything at the end
    public static float QuestBossTempo(byte phase) => phase == 4 ? 0.7f : phase == 2 ? 0.8f : 1f;

    // Seconds between summons (0: none in this phase) and how many each time
    public static float QuestBossSummonSeconds(byte phase) => phase <= 1 ? 14f : phase == 4 ? 9f : 0f;

    public static int QuestBossSummonCount(byte phase, int survivors) =>
        phase == 4 ? 2 + Math.Max(1, survivors) / 2 : 2;

    // The Vault encounter: the quest's Patient Zero and half the wave's usual escort
    public static List<InfectedKind> BuildQuestEncounter(int wave, int survivors, CoopDifficulty difficulty, bool powered)
    {
        List<InfectedKind> escort = BuildWave(wave, survivors, difficulty, powered);
        escort.RemoveAll(kind => kind == InfectedKind.PatientZero);
        List<InfectedKind> composition = new List<InfectedKind> { InfectedKind.PatientZero };
        composition.AddRange(escort.GetRange(0, (escort.Count + 1) / 2));
        return composition;
    }

    // Past the standard run (Endless), enemies keep getting tougher every wave
    private static float EndlessScale(int wave, float perWave) =>
        Math.Max(0, wave - WaveRules.FinalWave) * perWave;

    // Glitch dashes: the Standard blinks forward, the Rusher closes the gap before its lunge, the Brute
    // charges, the Sentinel blinks away from anyone too close. False: this kind doesn't dash.
    public static bool TryDash(InfectedKind kind, out DashDefinition dash)
    {
        switch (kind)
        {
            case InfectedKind.Standard:
                dash = new DashDefinition { Tell = 0.35f, Duration = 0.22f, Speed = 18f, MinRange = 4.5f, MaxRange = 10f, Cooldown = 8f, UnlockWave = 3, StopShort = 1.8f };
                return true;
            case InfectedKind.Rusher:
                dash = new DashDefinition { Tell = 0.3f, Duration = 0.18f, Speed = 20f, MinRange = 8f, MaxRange = 14f, Cooldown = 5f, UnlockWave = 3, StopShort = 4f };
                return true;
            case InfectedKind.Brute:
                dash = new DashDefinition { Tell = 0.7f, Duration = 0.75f, Speed = 11f, MinRange = 6f, MaxRange = 14f, Cooldown = 9f, UnlockWave = 1, StopShort = 2.5f };
                return true;
            case InfectedKind.Sentinel:
                dash = new DashDefinition { Tell = 0.25f, Duration = 0.25f, Speed = 16f, MinRange = 0f, MaxRange = 6.5f, Cooldown = 6f, UnlockWave = 1, Away = true };
                return true;
            default:
                dash = default;
                return false;
        }
    }

    // How long a dash at a target this far away lasts: never past StopShort from it
    public static float DashSeconds(DashDefinition dash, float distance)
    {
        if (dash.Away) return dash.Duration;
        return Math.Max(0f, Math.Min(dash.Duration, (distance - dash.StopShort) / Math.Max(0.01f, dash.Speed)));
    }

    public static float DashCooldown(DashDefinition dash, CoopDifficulty difficulty) =>
        difficulty == CoopDifficulty.Hard ? dash.Cooldown * 0.8f : dash.Cooldown;

    public static float DashTell(DashDefinition dash, CoopDifficulty difficulty) =>
        difficulty == CoopDifficulty.Hard ? dash.Tell * 0.85f : dash.Tell;

    // Weaving while closing in: how far off its path it swings (as a share of its speed) and how often
    public static float WeaveAmount(InfectedKind kind) =>
        kind == InfectedKind.Standard ? 0.35f : kind == InfectedKind.Rusher ? 0.55f : kind == InfectedKind.Overloader ? 0.25f : 0f;

    public static float WeaveFrequency(InfectedKind kind) =>
        kind == InfectedKind.Rusher ? 1.1f : kind == InfectedKind.Overloader ? 0.8f : 0.55f;

    // The sideways share at a moment (seconds of simulation) and the drone's own phase (0-1)
    public static float Weave(InfectedKind kind, float seconds, float phase) =>
        WeaveAmount(kind) * (float)Math.Sin(2.0 * Math.PI * (WeaveFrequency(kind) * seconds + phase));

    // Stutter-steps: every so often it freezes like a dropped frame, then lurches on faster
    public const float StutterSeconds = 0.3f;
    public const float StutterBurstSeconds = 0.45f;
    public const float StutterBurstScale = 1.4f;

    public static float StutterInterval(InfectedKind kind) =>
        kind == InfectedKind.Standard ? 4.5f : kind == InfectedKind.Rusher ? 3.2f : kind == InfectedKind.Corruptor ? 6f : 0f;

    public static InfectedDefinition Definition(InfectedKind kind)
    {
        int index = (int)kind;
        if (index < 0 || index >= definitions.Length) throw new ArgumentOutOfRangeException(nameof(kind));
        return definitions[index];
    }

    public static int Health(InfectedKind kind, int wave, CoopDifficulty difficulty)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = 1f + Math.Min(0.25f, Math.Max(0, wave - 1) * 0.025f) + EndlessScale(wave, 0.06f);
        float difficultyScale = difficulty == CoopDifficulty.Hard ? 1.12f : 1f;
        return Math.Max(1, (int)Math.Ceiling(definition.Health * waveScale * difficultyScale));
    }

    public static int Damage(InfectedKind kind, int wave, CoopDifficulty difficulty)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = 1f + Math.Min(0.35f, Math.Max(0, wave - 1) * 0.035f) + EndlessScale(wave, 0.04f);
        float difficultyScale = difficulty == CoopDifficulty.Hard ? 1.25f : 1f;
        return Math.Max(1, (int)Math.Ceiling(definition.Damage * waveScale * difficultyScale));
    }

    public static float Speed(InfectedKind kind, int wave, CoopDifficulty difficulty)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = 1f + Math.Min(0.2f, Math.Max(0, wave - 1) * 0.015f);
        float difficultyScale = difficulty == CoopDifficulty.Hard ? 1.08f : 1f;
        return definition.Speed * waveScale * difficultyScale;
    }

    public static float LungeSpeed(InfectedKind kind, int wave, CoopDifficulty difficulty)
    {
        InfectedDefinition definition = Definition(kind);
        float speed = definition.LungeSpeed;
        if (speed <= 0f) return 0f;
        return speed * Speed(kind, wave, difficulty) / definition.Speed;
    }

    public static float TelegraphSeconds(InfectedKind kind, int wave, CoopDifficulty difficulty)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = Math.Max(0.45f, definition.TelegraphSeconds - Math.Max(0, wave - 1) * 0.01f);
        return difficulty == CoopDifficulty.Hard ? waveScale * 0.85f : waveScale;
    }

    public static float RecoverySeconds(InfectedKind kind, int wave, CoopDifficulty difficulty)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = Math.Max(0.55f, definition.RecoverySeconds - Math.Max(0, wave - 1) * 0.015f);
        return difficulty == CoopDifficulty.Hard ? waveScale * 0.82f : waveScale;
    }

    public static float SpawnInterval(int wave, CoopDifficulty difficulty)
    {
        float interval = Math.Max(0.9f, WaveRules.SpawnInterval - Math.Max(0, wave - 1) * 0.025f);
        return difficulty == CoopDifficulty.Hard ? interval * 0.82f : interval;
    }

    public static int MaxActive(CoopDifficulty difficulty) =>
        difficulty == CoopDifficulty.Hard ? 16 : WaveRules.MaxActive;

    public static int SpawnCount(int remaining, int active, CoopDifficulty difficulty)
    {
        int burst = difficulty == CoopDifficulty.Hard ? 4 : 3;
        return Math.Max(0, Math.Min(remaining, Math.Min(burst, MaxActive(difficulty) - active)));
    }

    // Containment failure (waves that start with Reactor power restored): kinds arrive this many waves
    // early and the roll leans this far towards the dangerous ones
    public const int PoweredUnlockWaves = 3;
    public const int PoweredRollBoost = 10;

    public static List<InfectedKind> BuildWave(int wave, int survivors, CoopDifficulty difficulty, bool powered = false)
    {
        int remaining = WaveRules.Budget(wave, survivors);
        if (difficulty == CoopDifficulty.Hard) remaining = (int)Math.Ceiling(remaining * 1.25f);

        int tier = powered ? wave + PoweredUnlockWaves : wave;
        List<InfectedKind> composition = new List<InfectedKind>();
        // A boss wave opens with Patient Zero and brings half the usual escort
        if (IsBossWave(wave))
        {
            composition.Add(InfectedKind.PatientZero);
            remaining = (remaining + 1) / 2;
        }
        while (remaining > 0)
        {
            int spawnIndex = composition.Count;
            int roll = (wave * 31 + survivors * 13 + spawnIndex * 37) % 100;
            if (powered) roll = Math.Min(99, roll + PoweredRollBoost);
            InfectedKind kind = InfectedKind.Standard;
            // New kinds take rolls that fall back to what earlier waves already had
            if (roll >= 95 && tier >= Definition(InfectedKind.Corruptor).UnlockWave) kind = InfectedKind.Corruptor;
            else if (roll >= 90 && tier >= Definition(InfectedKind.Sentinel).UnlockWave) kind = InfectedKind.Sentinel;
            else if (roll >= 82 && tier >= Definition(InfectedKind.Overloader).UnlockWave) kind = InfectedKind.Overloader;
            else if (roll >= 75 && tier >= Definition(InfectedKind.Brute).UnlockWave) kind = InfectedKind.Brute;
            else if (roll >= 50 && tier >= Definition(InfectedKind.Rusher).UnlockWave) kind = InfectedKind.Rusher;

            int cost = Definition(kind).ThreatCost;
            if (cost > remaining)
            {
                kind = InfectedKind.Standard;
                cost = Definition(kind).ThreatCost;
            }
            composition.Add(kind);
            remaining -= cost;
        }
        return composition;
    }
}
