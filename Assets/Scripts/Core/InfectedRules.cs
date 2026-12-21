// Pure Outbreak enemy definitions, difficulty scaling, deterministic wave composition, the boss
// (Patient Zero, every fifth wave, with breakable armour), the main quest's four-phase Patient Zero and
// its energy nodes, the Overloader and Corruptor, tougher waves after Containment 09's containment
// failure (Reactor power restored), Endless scaling past the standard final wave, the four difficulties
// (one table, DifficultyFor), wave modifiers (WaveModifierFor: worked out from the wave number and the
// run's seed on every machine, so they need no state of their own and survive host migration), late-wave elites
// (ApplyElites: seeded affixes that replace some of a wave's Standards) and the AI Director's specials'
// acid and bile (DirectorRules sends them).
using System;
using System.Collections.Generic;

// Sent as the "coopdifficulty" room property and saved in records: append only. The menu lists them
// mildest first (InfectedRules.DifficultyOrder).
public enum CoopDifficulty : byte
{
    Normal,
    Hard,
    Casual,
    Nightmare
}

// A twist on an ordinary wave (never the first two, a boss wave or the Vault encounter). Not sent over
// the network (each machine works it out from the wave), but kept append-only like the other enums.
public enum WaveModifier : byte
{
    None,
    Swift,      // faster infected, a little frailer
    Armoured,   // tougher infected, fewer of them
    Swarm,      // many more infected, much frailer
    ScrapSurge  // ordinary infected, half as much scrap again for every elimination
}

// How hard a difficulty is, as scales on the Normal values (and Normal's own spawn limits)
public struct DifficultyProfile
{
    public float health, damage, speed, telegraph, recovery, spawnInterval, budget, boss, dashCooldown, dashTell;
    public int maxActive, burst;
}

// A late-wave elite's affix (InfectedRules.ApplyElites). Networked on InfectedDrone: append only.
public enum EliteAffix : byte
{
    None,
    Volatile,      // bursts when destroyed, hurting survivors close by and other infected
    Splitter,      // splits into two frail Standards when destroyed
    Regenerating,  // heals when it hasn't been hit for a while
    Phasing        // blinks aside when hit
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
    EnergyNode,
    // Leaps onto a survivor's back and drains them until a squadmate hits it off (or they shove it off)
    Latcher,
    // Director specials (DirectorRules), never in a wave roll: lobs acid that pools on the floor
    Spitter,
    // Bursts in a bile splash (also when killed) that marks survivors for the horde
    Bloater
}

// Containment minibosses use the same network prefab as Patient Zero; the role is derived from the wave.
public enum WaveEncounter : byte { None, Breach, Blackout, HuntingParty, HeavyAssault, ChainReaction, CorruptionSurge }

public enum BossVariant : byte { PatientZero, Warden, Overseer, HiveMind }

public enum InfectedAttack : byte
{
    Melee,
    Lunge,
    Shockwave,
    Ranged,
    Explode,
    Support,
    Latch,
    // The Spitter's lob: an acid pool where it lands (Manager.CoopDirector.cs)
    Spit,
    // The Bloater's burst: bile on survivors close by
    Bile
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
        // Latcher: Damage is per drain pulse (LatchPulseSeconds) while it clings on
        new InfectedDefinition
        {
            Health = 420, Damage = 50, ThreatCost = 2, UnlockWave = 8,
            Speed = 5.6f, AttackRange = 2.4f, TelegraphSeconds = 0.6f,
            RecoverySeconds = 1f, Attack = InfectedAttack.Latch,
        },
        // Spitter: Damage is per acid pulse (AcidPulseSeconds) on survivors in its pool (BlastRadius)
        new InfectedDefinition
        {
            Health = 480, Damage = 28, ThreatCost = 3, UnlockWave = DirectorRules.SpecialFirstWave,
            Speed = 3.4f, AttackRange = 20f, MinimumRange = 9f,
            TelegraphSeconds = 1.1f, RecoverySeconds = 4f,
            BlastRadius = 2.6f, Attack = InfectedAttack.Spit,
        },
        // Bloater: waddles in and bursts; killed, it still bursts. Damage and bile reach BlastRadius.
        new InfectedDefinition
        {
            Health = 320, Damage = 60, ThreatCost = 2, UnlockWave = DirectorRules.SpecialFirstWave,
            Speed = 2.7f, AttackRange = 2.6f, TelegraphSeconds = 0.9f,
            RecoverySeconds = 0f, BlastRadius = 4f, Attack = InfectedAttack.Bile,
        },
    };

    // A Spitter's acid pool burns survivors standing in it every AcidPulseSeconds for AcidSeconds; a
    // Spitter leaves a smaller, shorter one where it dies
    public const float AcidSeconds = 4.5f;
    public const float AcidPulseSeconds = 0.5f;
    public const float AcidDeathRadius = 1.6f;
    public const float AcidDeathSeconds = 3f;
    // Bile marks a survivor for BileSeconds: every infected goes for them first
    public const float BileSeconds = 7f;
    // ...and is that much nearer to every infected choosing whom to chase
    public const float BilePursuitScale = 0.15f;

    // Attacks that keep their distance and land on a marked spot
    public static bool IsRangedAttack(InfectedAttack attack) => attack == InfectedAttack.Ranged || attack == InfectedAttack.Spit;

    // Attacks that end the attacker: it bursts where it stands
    public static bool IsBurstAttack(InfectedAttack attack) => attack == InfectedAttack.Explode || attack == InfectedAttack.Bile;

    // A clinging Latcher drains its victim every LatchPulseSeconds. The victim's own shots can't reach it:
    // a squadmate's hit knocks it off, or the victim shoves it off LatchShakes times. Knocked off, it
    // reels for LatchStunSeconds.
    public const float LatchPulseSeconds = 0.5f;
    public const int LatchShakes = 3;
    public const float LatchStunSeconds = 2.5f;

    public const float BossBoltRange = 26f;
    public const float BossPhaseTwo = 0.5f;
    // A cap snatch takes this share of the boss's health instead of killing it outright, and then the
    // boss shrugs off further snatches for BossSnatchLockoutSeconds
    public const int BossSnatchShareDenominator = 10;
    public const float BossSnatchLockoutSeconds = 6f;

    // The health a snatch takes off a boss from its hull damage: capped at its share, and nothing while
    // the boss is locked out, except the snatch that finishes the quest boss's final breach
    public static int BossSnatchDamage(int damage, int health, int maxHealth, bool lockedOut, bool finalBreach)
    {
        if (damage <= 0) return 0;
        int share = Math.Min(damage, maxHealth / BossSnatchShareDenominator +
            (maxHealth % BossSnatchShareDenominator > 0 ? 1 : 0));
        return !lockedOut || (finalBreach && share >= health) ? share : 0;
    }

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

    public static BossVariant BossVariantFor(int wave, bool containment, bool questBoss)
    {
        if (!containment || questBoss || !IsBossWave(wave)) return BossVariant.PatientZero;
        return (BossVariant)(1 + (wave / WaveRules.BossInterval - 1) % 3);
    }

    public static string BossName(BossVariant variant)
    {
        switch (variant)
        {
            case BossVariant.Warden: return "CONTAINMENT WARDEN";
            case BossVariant.Overseer: return "SECURITY OVERSEER";
            case BossVariant.HiveMind: return "HIVE MIND";
            default: return "PATIENT ZERO";
        }
    }

    public static float BossVariantHealthScale(BossVariant variant) => variant == BossVariant.Warden ? 1.15f : variant == BossVariant.Overseer ? 0.85f : 1f;
    public static float BossVariantPlateScale(BossVariant variant) => variant == BossVariant.Warden ? 1.3f : variant == BossVariant.Overseer ? 0.7f : 1f;
    public static float BossVariantSpeed(BossVariant variant) => variant == BossVariant.Warden ? 1.15f : variant == BossVariant.Overseer ? 0.85f : 1f;
    public static float BossVariantTempo(BossVariant variant) => variant == BossVariant.Overseer ? 0.8f : 1f;
    public static float BossVariantShockwave(BossVariant variant) => variant == BossVariant.Warden ? 1.2f : 1f;
    public static float BossVariantSummonSeconds(BossVariant variant) => variant == BossVariant.HiveMind ? 12f : 0f;

    public static bool VariantBossAttack(BossVariant variant, float healthFraction, float distance, out InfectedAttack attack)
    {
        if (variant == BossVariant.PatientZero) return BossAttack(healthFraction, distance, out attack);
        attack = InfectedAttack.Shockwave;
        if (distance <= Definition(InfectedKind.PatientZero).AttackRange * BossVariantShockwave(variant)) return true;
        if (variant == BossVariant.Warden) return false;
        attack = InfectedAttack.Ranged;
        return distance <= BossBoltRange && (variant == BossVariant.Overseer || healthFraction <= BossPhaseTwo);
    }

    #region Difficulty and wave modifiers

    public static readonly CoopDifficulty[] DifficultyOrder =
        { CoopDifficulty.Casual, CoopDifficulty.Normal, CoopDifficulty.Hard, CoopDifficulty.Nightmare };

    public static DifficultyProfile DifficultyFor(CoopDifficulty difficulty)
    {
        switch (difficulty)
        {
            case CoopDifficulty.Casual:
                return new DifficultyProfile { health = 0.8f, damage = 0.65f, speed = 0.92f, telegraph = 1.2f, recovery = 1.2f,
                    spawnInterval = 1.2f, budget = 0.75f, boss = 0.8f, dashCooldown = 1.25f, dashTell = 1.2f, maxActive = 10, burst = 2 };
            case CoopDifficulty.Hard:
                return new DifficultyProfile { health = 1.12f, damage = 1.25f, speed = 1.08f, telegraph = 0.85f, recovery = 0.82f,
                    spawnInterval = 0.82f, budget = 1.25f, boss = 1.15f, dashCooldown = 0.8f, dashTell = 0.85f, maxActive = 16, burst = 4 };
            case CoopDifficulty.Nightmare:
                return new DifficultyProfile { health = 1.3f, damage = 1.5f, speed = 1.15f, telegraph = 0.72f, recovery = 0.7f,
                    spawnInterval = 0.7f, budget = 1.5f, boss = 1.35f, dashCooldown = 0.65f, dashTell = 0.72f, maxActive = 20, burst = 5 };
            default:
                return new DifficultyProfile { health = 1f, damage = 1f, speed = 1f, telegraph = 1f, recovery = 1f,
                    spawnInterval = 1f, budget = 1f, boss = 1f, dashCooldown = 1f, dashTell = 1f, maxActive = WaveRules.MaxActive, burst = 3 };
        }
    }

    // What a difficulty changes, for the Outbreak menu (Launcher.Coop.cs), from the same table
    public static string DifficultySummary(CoopDifficulty difficulty)
    {
        DifficultyProfile p = DifficultyFor(difficulty);
        string Percent(float scale) => (int)Math.Round(scale * 100f) + "%";
        string extra = difficulty == CoopDifficulty.Casual ? "  ·  LARGER ROUTE FUND"
            : difficulty == CoopDifficulty.Hard || difficulty == CoopDifficulty.Nightmare ? "  ·  SHARPER BOT SQUADMATES" : "";
        return $"INFECTED HEALTH {Percent(p.health)}  ·  DAMAGE {Percent(p.damage)}  ·  SPEED {Percent(p.speed)}"
            + $"  ·  UP TO {p.maxActive} AT ONCE{extra}";
    }

    // Waves from this one on may get a modifier; about half of the ordinary ones do
    public const int FirstModifiedWave = 3;

    // The same on every machine: from the wave number and the run's seed. questWave: the Vault encounter, never modified.
    public static WaveModifier WaveModifierFor(int wave, bool questWave = false, int runSeed = 0)
    {
        if (wave < FirstModifiedWave || IsBossWave(wave) || questWave) return WaveModifier.None;
        int roll = SeededRoll((wave * 37 + 11) % 100, runSeed, wave, 0);
        if (roll >= 55) return WaveModifier.None;
        return (WaveModifier)(1 + roll % 4);
    }

    // Zero preserves legacy fixtures. A live run uses its own nonzero seed.
    private static int SeededRoll(int legacy, int seed, int wave, int index)
    {
        if (seed == 0) return legacy;
        unchecked
        {
            uint hash = (uint)seed ^ ((uint)wave * 0x9E3779B9u) ^ ((uint)index * 0x85EBCA6Bu);
            hash ^= hash >> 16;
            hash *= 0x7FEB352Du;
            hash ^= hash >> 15;
            hash *= 0x846CA68Bu;
            hash ^= hash >> 16;
            return (int)(hash % 100u);
        }
    }

    // Independent of the stat modifiers; composition and visuals are reconstructed from the run seed.
    public static WaveEncounter EncounterFor(int wave, int seed, bool containment, bool powered, bool questWave = false)
    {
        if (!containment || seed == 0 || wave < 3 || IsBossWave(wave) || questWave) return WaveEncounter.None;
        int roll = SeededRoll(0, seed, wave, 731);
        if (roll >= 55) return WaveEncounter.None;
        int tier = wave + (powered ? PoweredUnlockWaves : 0);
        // This is also read by enemy simulation and presentation; avoid allocating a list per query.
        int mask = (1 << (int)WaveEncounter.Breach) | (1 << (int)WaveEncounter.HuntingParty);
        if (powered) mask |= 1 << (int)WaveEncounter.Blackout;
        if (tier >= Definition(InfectedKind.Brute).UnlockWave) mask |= 1 << (int)WaveEncounter.HeavyAssault;
        if (tier >= Definition(InfectedKind.Overloader).UnlockWave) mask |= 1 << (int)WaveEncounter.ChainReaction;
        if (tier >= Definition(InfectedKind.Corruptor).UnlockWave) mask |= 1 << (int)WaveEncounter.CorruptionSurge;
        int count = 0;
        for (int i = 1; i <= (int)WaveEncounter.CorruptionSurge; i++) if ((mask & (1 << i)) != 0) count++;
        int pick = SeededRoll(0, seed, wave, 732) % count;
        for (int i = 1; i <= (int)WaveEncounter.CorruptionSurge; i++)
            if ((mask & (1 << i)) != 0 && pick-- == 0) return (WaveEncounter)i;
        return WaveEncounter.None;
    }

    public static string EncounterName(WaveEncounter encounter)
    {
        switch (encounter)
        {
            case WaveEncounter.Breach: return "CONTAINMENT BREACH";
            case WaveEncounter.Blackout: return "BLACKOUT";
            case WaveEncounter.HuntingParty: return "HUNTING PARTY";
            case WaveEncounter.HeavyAssault: return "HEAVY ASSAULT";
            case WaveEncounter.ChainReaction: return "CHAIN REACTION";
            case WaveEncounter.CorruptionSurge: return "CORRUPTION SURGE";
            default: return "";
        }
    }

    public static string EncounterBlurb(WaveEncounter encounter)
    {
        switch (encounter)
        {
            case WaveEncounter.Breach: return "RAPID INFECTED REINFORCEMENTS";
            case WaveEncounter.Blackout: return "EMERGENCY LIGHTING / SYSTEMS STILL ONLINE";
            case WaveEncounter.HuntingParty: return "RUSHER PACKS";
            case WaveEncounter.HeavyAssault: return "ARMOURED UNITS AND SENTINELS";
            case WaveEncounter.ChainReaction: return "OVERLOADER SWARMS";
            case WaveEncounter.CorruptionSurge: return "CORRUPTOR SUPPORT UNITS";
            default: return "";
        }
    }

    public static InfectedKind EncounterKind(WaveEncounter encounter, int roll, int tier, InfectedKind fallback)
    {
        if (roll >= 55) return fallback;
        InfectedKind preferred;
        switch (encounter)
        {
            case WaveEncounter.HuntingParty: preferred = InfectedKind.Rusher; break;
            case WaveEncounter.HeavyAssault: preferred = roll < 35 ? InfectedKind.Brute : InfectedKind.Sentinel; break;
            case WaveEncounter.ChainReaction: preferred = InfectedKind.Overloader; break;
            case WaveEncounter.CorruptionSurge: preferred = roll < 25 ? InfectedKind.Corruptor : InfectedKind.Standard; break;
            default: return fallback;
        }
        return tier >= Definition(preferred).UnlockWave ? preferred : fallback;
    }

    public static string ModifierName(WaveModifier modifier)
    {
        switch (modifier)
        {
            case WaveModifier.Swift: return "SWIFT";
            case WaveModifier.Armoured: return "ARMOURED";
            case WaveModifier.Swarm: return "SWARM";
            case WaveModifier.ScrapSurge: return "SCRAP SURGE";
            default: return "";
        }
    }

    public static string ModifierBlurb(WaveModifier modifier)
    {
        switch (modifier)
        {
            case WaveModifier.Swift: return "FASTER INFECTED";
            case WaveModifier.Armoured: return "FEWER, TOUGHER INFECTED";
            case WaveModifier.Swarm: return "MANY MORE, FRAILER INFECTED";
            case WaveModifier.ScrapSurge: return "+50% SCRAP FOR ELIMINATIONS";
            default: return "";
        }
    }

    public static float ModifierHealth(WaveModifier modifier) =>
        modifier == WaveModifier.Swift ? 0.9f : modifier == WaveModifier.Armoured ? 1.45f : modifier == WaveModifier.Swarm ? 0.65f : 1f;

    public static float ModifierSpeed(WaveModifier modifier) => modifier == WaveModifier.Swift ? 1.25f : 1f;

    public static float ModifierBudget(WaveModifier modifier) =>
        modifier == WaveModifier.Armoured ? 0.75f : modifier == WaveModifier.Swarm ? 1.5f : 1f;

    public static float ModifierScrap(WaveModifier modifier) => modifier == WaveModifier.ScrapSurge ? 1.5f : 1f;

    #endregion

    // The boss's health for the squad: more players, later boss waves and Hard make it tougher
    public static int BossHealth(int wave, int survivors, CoopDifficulty difficulty)
    {
        int encounter = Math.Max(1, wave / WaveRules.BossInterval);
        float squad = 1f + (Math.Max(1, survivors) - 1) * 0.6f;
        float scale = squad * (1f + (encounter - 1) * 0.5f) * DifficultyFor(difficulty).boss;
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
        float scale = DifficultyFor(difficulty).boss;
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
    public static List<InfectedKind> BuildQuestEncounter(int wave, int survivors, CoopDifficulty difficulty, bool powered, int runSeed = 0)
    {
        List<InfectedKind> escort = BuildWave(wave, survivors, difficulty, powered, WaveModifier.None, runSeed);
        escort.RemoveAll(kind => kind == InfectedKind.PatientZero);
        List<InfectedKind> composition = new List<InfectedKind> { InfectedKind.PatientZero };
        composition.AddRange(escort.GetRange(0, (escort.Count + 1) / 2));
        return composition;
    }

    // Past the standard run (Endless), enemies keep getting tougher every wave
    private static float EndlessScale(int wave, float perWave, int finalWave) =>
        Math.Max(0, wave - finalWave) * perWave;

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
        dash.Cooldown * DifficultyFor(difficulty).dashCooldown;

    public static float DashTell(DashDefinition dash, CoopDifficulty difficulty) =>
        dash.Tell * DifficultyFor(difficulty).dashTell;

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

    // Infected health grows this share a wave up to the cap, so survivors must upgrade to keep up
    public const float WaveHealthStep = 0.06f, WaveHealthCap = 0.6f;

    public static int Health(InfectedKind kind, int wave, CoopDifficulty difficulty, WaveModifier modifier = WaveModifier.None, int finalWave = WaveRules.FinalWave)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = 1f + Math.Min(WaveHealthCap, Math.Max(0, wave - 1) * WaveHealthStep) + EndlessScale(wave, 0.06f, finalWave);
        float difficultyScale = DifficultyFor(difficulty).health * ModifierHealth(modifier);
        return Math.Max(1, (int)Math.Ceiling(definition.Health * waveScale * difficultyScale));
    }

    public static int Damage(InfectedKind kind, int wave, CoopDifficulty difficulty, int finalWave = WaveRules.FinalWave)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = 1f + Math.Min(0.35f, Math.Max(0, wave - 1) * 0.035f) + EndlessScale(wave, 0.04f, finalWave);
        float difficultyScale = DifficultyFor(difficulty).damage;
        return Math.Max(1, (int)Math.Ceiling(definition.Damage * waveScale * difficultyScale));
    }

    public static float Speed(InfectedKind kind, int wave, CoopDifficulty difficulty, WaveModifier modifier = WaveModifier.None)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = 1f + Math.Min(0.2f, Math.Max(0, wave - 1) * 0.015f);
        float difficultyScale = DifficultyFor(difficulty).speed * ModifierSpeed(modifier);
        return definition.Speed * waveScale * difficultyScale;
    }

    public static float LungeSpeed(InfectedKind kind, int wave, CoopDifficulty difficulty, WaveModifier modifier = WaveModifier.None)
    {
        InfectedDefinition definition = Definition(kind);
        float speed = definition.LungeSpeed;
        if (speed <= 0f) return 0f;
        return speed * Speed(kind, wave, difficulty, modifier) / definition.Speed;
    }

    public static float TelegraphSeconds(InfectedKind kind, int wave, CoopDifficulty difficulty)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = Math.Max(0.45f, definition.TelegraphSeconds - Math.Max(0, wave - 1) * 0.01f);
        return waveScale * DifficultyFor(difficulty).telegraph;
    }

    public static float RecoverySeconds(InfectedKind kind, int wave, CoopDifficulty difficulty)
    {
        InfectedDefinition definition = Definition(kind);
        float waveScale = Math.Max(0.55f, definition.RecoverySeconds - Math.Max(0, wave - 1) * 0.015f);
        return waveScale * DifficultyFor(difficulty).recovery;
    }

    public static float SpawnInterval(int wave, CoopDifficulty difficulty)
    {
        float interval = Math.Max(0.9f, WaveRules.SpawnInterval - Math.Max(0, wave - 1) * 0.025f);
        return interval * DifficultyFor(difficulty).spawnInterval;
    }

    public static int MaxActive(CoopDifficulty difficulty) => DifficultyFor(difficulty).maxActive;

    public static int SpawnCount(int remaining, int active, CoopDifficulty difficulty, WaveEncounter encounter = WaveEncounter.None, int activeLimit = -1)
    {
        int burst = DifficultyFor(difficulty).burst + (encounter == WaveEncounter.Breach ? 2 : 0);
        int limit = activeLimit > 0 ? Math.Min(activeLimit, MaxActive(difficulty)) : MaxActive(difficulty);
        return Math.Max(0, Math.Min(remaining, Math.Min(burst, limit - active)));
    }

    // Containment failure (waves that start with Reactor power restored): kinds arrive this many waves
    // early and the roll leans this far towards the dangerous ones
    public const int PoweredUnlockWaves = 3;
    public const int PoweredRollBoost = 10;
    // Rolls from here up are the dangerous kinds (Brute, Overloader, Sentinel, Corruptor)
    private const int DangerousRoll = 75;

    // A powered wave's roll (0-99): Standards give up PoweredRollBoost rolls, which the dangerous kinds
    // share in proportion (each about 1.4 times as likely) instead of all of them landing on the last kind
    public static int PoweredRoll(int roll)
    {
        int shifted = roll + PoweredRollBoost;
        if (shifted < DangerousRoll) return shifted;
        int from = DangerousRoll - PoweredRollBoost;
        return DangerousRoll + (roll - from) * (100 - DangerousRoll) / (100 - from);
    }

    public static List<InfectedKind> BuildWave(int wave, int survivors, CoopDifficulty difficulty, bool powered = false,
        WaveModifier modifier = WaveModifier.None, int runSeed = 0, WaveEncounter encounter = WaveEncounter.None)
    {
        // Endless continues beyond the validated budget curve; keep the true wave for boss cadence and seed.
        int remaining = WaveRules.Budget(Math.Min(wave, WaveRules.MaxWave), survivors);
        float budget = DifficultyFor(difficulty).budget * ModifierBudget(modifier);
        if (budget != 1f) remaining = Math.Max(1, (int)Math.Ceiling(remaining * budget));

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
            int roll = SeededRoll((wave * 31 + survivors * 13 + spawnIndex * 37) % 100, runSeed, wave, spawnIndex + survivors * 10000);
            if (powered) roll = PoweredRoll(roll);
            InfectedKind kind = InfectedKind.Standard;
            // New kinds take rolls that fall back to what earlier waves already had
            if (roll >= 95 && tier >= Definition(InfectedKind.Corruptor).UnlockWave) kind = InfectedKind.Corruptor;
            else if (roll >= 90 && tier >= Definition(InfectedKind.Sentinel).UnlockWave) kind = InfectedKind.Sentinel;
            else if (roll >= 82 && tier >= Definition(InfectedKind.Overloader).UnlockWave) kind = InfectedKind.Overloader;
            else if (roll >= DangerousRoll && tier >= Definition(InfectedKind.Brute).UnlockWave) kind = InfectedKind.Brute;
            else if (roll >= 50 && tier >= Definition(InfectedKind.Rusher).UnlockWave) kind = InfectedKind.Rusher;
            // Rolls that were always Standards before the Latcher's wave
            else if (roll >= 42 && tier >= Definition(InfectedKind.Latcher).UnlockWave) kind = InfectedKind.Latcher;

            if (!IsBossWave(wave)) kind = EncounterKind(encounter, roll, tier, kind);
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

    // Elites: from EliteStartWave (wave 10 on Containment 09's 20-wave run, wave 7 on 10-wave runs) an
    // ordinary wave's eligible infected may roll an affix (EliteChance, rising per wave). Each elite takes
    // the place of one Standard at the end of the wave, so late waves get tougher rather than longer.
    // Never boss or Vault waves. Seeded from the run, so every host works out the same wave after migration.
    public const float EliteHealthScale = 1.35f;
    public const int EliteBonusScrap = OutbreakEconomy.EliteAffixBonus;
    public const float VolatileRadius = 3f, VolatileSurvivorDamage = 0.5f;
    public const int VolatileInfectedDamage = 300;
    public const int SplitterCount = 2;
    public const float SplitterHealth = 0.5f;
    public const float RegenerateDelay = 3f, RegeneratePerSecond = 0.05f;
    public const float PhaseCooldown = 2.5f, PhaseDistance = 4f;

    public static int EliteStartWave(int finalWave) => finalWave >= WaveRules.FacilityFinalWave ? 10 : 7;

    // Percent of eligible infected that roll an affix
    public static int EliteChance(int wave, int finalWave)
    {
        int start = EliteStartWave(finalWave);
        return wave < start ? 0 : Math.Min(30, 8 + (wave - start) * 2);
    }

    public static bool CanBeElite(InfectedKind kind) =>
        kind == InfectedKind.Standard || kind == InfectedKind.Rusher || kind == InfectedKind.Brute
        || kind == InfectedKind.Sentinel || kind == InfectedKind.Overloader;

    // Marks a wave's elites (the returned affixes line up with composition) and drops one trailing
    // non-elite Standard per elite. Leaves boss and quest waves alone.
    public static EliteAffix[] ApplyElites(List<InfectedKind> composition, int wave, int runSeed, int finalWave, bool questWave = false)
    {
        int chance = questWave || IsBossWave(wave) ? 0 : EliteChance(wave, finalWave);
        var affixes = new List<EliteAffix>(composition.Count);
        int elites = 0;
        for (int i = 0; i < composition.Count; i++)
        {
            EliteAffix affix = EliteAffix.None;
            if (chance > 0 && CanBeElite(composition[i]))
            {
                int roll = SeededRoll((wave * 17 + i * 29) % 100, runSeed, wave + 7919, i);
                if (roll < chance)
                {
                    int pick = SeededRoll((wave * 13 + i * 41) % 100, runSeed, wave + 104729, i);
                    affix = (EliteAffix)(1 + pick % 4);
                    // An Overloader already blows up: it gets another affix
                    if (composition[i] == InfectedKind.Overloader && affix == EliteAffix.Volatile) affix = EliteAffix.Regenerating;
                    elites++;
                }
            }
            affixes.Add(affix);
        }
        for (int i = composition.Count - 1; i >= 0 && elites > 0; i--)
        {
            if (composition[i] != InfectedKind.Standard || affixes[i] != EliteAffix.None) continue;
            composition.RemoveAt(i);
            affixes.RemoveAt(i);
            elites--;
        }
        return affixes.ToArray();
    }

    public static string EliteName(EliteAffix affix)
    {
        switch (affix)
        {
            case EliteAffix.Volatile: return "VOLATILE";
            case EliteAffix.Splitter: return "SPLITTER";
            case EliteAffix.Regenerating: return "REGENERATING";
            case EliteAffix.Phasing: return "PHASING";
            default: return "";
        }
    }

    public static string EliteBlurb(EliteAffix affix)
    {
        switch (affix)
        {
            case EliteAffix.Volatile: return "BURSTS WHEN DESTROYED: FINISH IT FROM RANGE";
            case EliteAffix.Splitter: return "SPLITS INTO TWO WHEN DESTROYED";
            case EliteAffix.Regenerating: return "HEALS WHEN LEFT ALONE: KEEP THE PRESSURE ON";
            case EliteAffix.Phasing: return "BLINKS ASIDE WHEN HIT: LEAD YOUR SHOTS";
            default: return "";
        }
    }
}
