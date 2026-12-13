// Containment 09's machines as pure rules: the drone modification stations and the Weapon
// Overcharger (levels packed four bits each into PlayerStats.Mods), their prices and power needs,
// what each level does, and the Scrap-activated arc traps' timing (prices live in OutbreakEconomy).
// Shared by the host (which validates every purchase and applies the Overcharger's effects), Player
// and Weapon prediction (which read the levels from networked Stats) and EditMode tests. CoopMod
// values are sent and written in map files ("u" lines): append only, never renumber.
using System;

public enum CoopMod : byte
{
    ShieldPlus = 0,
    QuickCharge = 1,
    Reboot = 2,
    Overdrive = 3,
    CapAmplifier = 4,
    AmmoForge = 5,
    Overcharger = 6
}

public struct ModDefinition
{
    public string Name;
    public string Description;
    public int MaxLevel;
    // The first level's price; each further level costs this much more
    public int BaseCost;
    public bool NeedsPower;

    public ModDefinition(string name, string description, int maxLevel, int baseCost, bool needsPower)
    {
        Name = name;
        Description = description;
        MaxLevel = maxLevel;
        BaseCost = baseCost;
        NeedsPower = needsPower;
    }
}

public static class StationRules
{
    // How close a survivor must stand to use a station (the host allows CoopRules.ReachSlack more)
    public const float StationReach = 2.5f;
    // Mods are packed four bits each into an int
    public const int MaxModKinds = 8;
    public const int MaxOverchargeTier = 3;

    private static readonly ModDefinition[] mods =
    {
        new ModDefinition("SHIELD+", "+20% maximum health, regeneration starts 25% sooner.", 2, OutbreakEconomy.ShieldPlus, false),
        new ModDefinition("QUICKCHARGE", "Cell swaps and weapon transformations 20% faster.", 2, OutbreakEconomy.QuickCharge, false),
        new ModDefinition("REBOOT", "Revive 25% faster; bleed out 50% slower; revived with more health.", 2, OutbreakEconomy.Reboot, false),
        new ModDefinition("OVERDRIVE", "+6% movement speed; slides 20% longer and faster.", 2, OutbreakEconomy.Overdrive, false),
        new ModDefinition("CAP AMPLIFIER", "+20% capshot damage; longer Capshot Chains and wider bursts.", 2, OutbreakEconomy.CapAmplifier, true),
        new ModDefinition("AMMO FORGE", "+25% weapon energy capacity.", 2, OutbreakEconomy.AmmoForge, false),
        new ModDefinition("WEAPON OVERCHARGER", "Electrifies every form; tier 3 makes capshots burst.", MaxOverchargeTier, OutbreakEconomy.Overcharger, true),
    };

    public static int ModCount => mods.Length;

    public static bool IsValid(int mod) => mod >= 0 && mod < mods.Length;

    public static ModDefinition Definition(CoopMod mod)
    {
        int index = (int)mod;
        if (index < 0 || index >= mods.Length) throw new ArgumentOutOfRangeException(nameof(mod));
        return mods[index];
    }

    public static int Level(int packed, CoopMod mod) => (packed >> ((int)mod * 4)) & 0xF;

    public static int AddLevel(int packed, CoopMod mod)
    {
        int level = Level(packed, mod);
        if (level >= Definition(mod).MaxLevel) return packed;
        int shift = (int)mod * 4;
        return (packed & ~(0xF << shift)) | ((level + 1) << shift);
    }

    // The price of the next level (0 once it's fully installed)
    public static int Cost(int packed, CoopMod mod)
    {
        int level = Level(packed, mod);
        ModDefinition definition = Definition(mod);
        return level >= definition.MaxLevel ? 0 : definition.BaseCost * (level + 1);
    }

    public static bool CanBuy(int packed, CoopMod mod, int scrap, bool powered)
    {
        ModDefinition definition = Definition(mod);
        return Level(packed, mod) < definition.MaxLevel && (powered || !definition.NeedsPower) && scrap >= Cost(packed, mod);
    }

    // ---- Station effects (applied on top of the Workshop upgrades)

    public static int MaxHealth(int health, int packed) =>
        (int)Math.Round(health * (1f + 0.2f * Level(packed, CoopMod.ShieldPlus)));

    public static float RegenDelayScale(int packed) => 1f - 0.25f * Level(packed, CoopMod.ShieldPlus);

    // Cell swaps and gun transformations
    public static float ChargeTimeScale(int packed) => 1f - 0.2f * Level(packed, CoopMod.QuickCharge);

    // The reviver's time, the downed drone's bleed-out and the health it gets back
    public static float ReviveTimeScale(int packed) => 1f - 0.25f * Level(packed, CoopMod.Reboot);

    public static float BleedOutScale(int packed) => 1f + 0.5f * Level(packed, CoopMod.Reboot);

    public static float RevivedHealthShare(int packed) => 0.5f + 0.15f * Level(packed, CoopMod.Reboot);

    public static float SpeedScale(int packed) => 1f + 0.06f * Level(packed, CoopMod.Overdrive);

    public static float SlideLengthScale(int packed) => 1f + 0.2f * Level(packed, CoopMod.Overdrive);

    public static float SlideSpeedScale(int packed) => 1f + 0.08f * Level(packed, CoopMod.Overdrive);

    public static float CapshotDamageScale(int packed) => 1f + 0.2f * Level(packed, CoopMod.CapAmplifier);

    // Seconds added to CoopRules.ChainWindow, and metres to Chain Reaction's and the capshot burst's radius
    public static float ChainWindowBonus(int packed) => Level(packed, CoopMod.CapAmplifier);

    public static float BurstRadiusBonus(int packed) => 0.75f * Level(packed, CoopMod.CapAmplifier);

    public static float EnergyScale(int packed) => 1f + 0.25f * Level(packed, CoopMod.AmmoForge);

    // ---- Weapon Overcharger: each gun form's effect grows with the tier

    public static int OverchargeTier(int packed) => Level(packed, CoopMod.Overcharger);

    // Pistol: the shot ricochets on to the nearest other infected in range
    public static float RicochetRange(int tier) => 6f + 2f * tier;

    public static int RicochetBounces(int tier) => tier >= 3 ? 2 : tier > 0 ? 1 : 0;

    public static int RicochetDamage(int damage, int tier) => Math.Max(1, (int)Math.Round(damage * (0.3f + 0.15f * tier)));

    // Machine gun: hits landing within the window of each other build up electrical damage
    public const float SustainedFireWindow = 0.35f;
    public const int SustainedFireMaxStreak = 12;

    public static float SustainedFireScale(int streak, int tier) =>
        tier <= 0 ? 1f : 1f + 0.015f * tier * Math.Min(Math.Max(0, streak), SustainedFireMaxStreak);

    // Shotgun: a hit within ShockwaveRange of the shooter knocks out a shockwave around the target
    public const float ShockwaveRange = 7f;

    public static float ShockwaveRadius(int tier) => 2f + 0.75f * tier;

    public static int ShockwaveDamage(int tier) => 35 * tier;

    public static float ShockwavePush(int tier) => 5f + 2f * tier;

    // Sniper rifle: the round carries on through infected lined up behind the target
    public const float PierceLength = 25f;
    public const float PierceWidth = 1.1f;

    public static int PierceTargets(int tier) => Math.Max(0, tier);

    public static int PierceDamage(int damage, int tier) => Math.Max(1, (int)Math.Round(damage * (0.4f + 0.15f * tier)));

    // Every form at tier 3: a capshot hit bursts on the infected around the target
    public const float CapshotBurstRadius = 3f;

    public static bool CapshotBurst(int tier) => tier >= MaxOverchargeTier;

    public static int CapshotBurstDamage(int damage) => Math.Max(1, (int)Math.Round(damage * 0.5f));

    // ---- Scrap-activated arc traps: bought by one survivor while power is on and a wave is running,
    // they discharge every BoostPeriodTicks for BoostSeconds, then cool down
    public const int TrapCost = OutbreakEconomy.ArcTrap;
    public const float TrapReach = 3f;
    public const float TrapBoostSeconds = 20f;
    public const float TrapCooldownSeconds = 40f;
    public const int TrapBoostPeriodTicks = 40;
    public const int TrapBoostInfectedDamage = 200;

    public static bool CanActivateTrap(int scrap, bool powered, bool waveActive, int boostTicks, int cooldownTicks) =>
        powered && waveActive && boostTicks <= 0 && cooldownTicks <= 0 && scrap >= TrapCost;
}
