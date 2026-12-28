// Pure Outbreak run progression: scrap rewards, Capshot Chains, multi-kill bonuses, the run upgrades
// (packed two bits each into PlayerStats.Upgrades), seeded three-card offers with paid rerolls, sectioned maps' doors,
// restored power and Workshop reach, and saved records.
// Reward and price values live in OutbreakEconomy. Shared by the host (which validates every pick and pays every reward), clients' upgrade menu and
// prediction, and EditMode tests. Upgrade values are sent and saved: append only, never renumber.
using System;
using System.Collections.Generic;

public enum CoopUpgrade : byte
{
    ReinforcedShell = 0,
    Supercapacitor = 1,
    TurboThrusters = 2,
    SlideBoost = 3,
    FieldMedic = 4,
    PlasmaSpecialist = 5,
    ChainReaction = 6,
    AdaptiveCore = 7,
    EmergencyRepair = 8,
    LastStand = 9,
    HeavyPellets = 10,
    SustainedFire = 11,
    PiercingFocus = 12,
    QuickDraw = 13,
    Scavenger = 14,
    // Epic cards that change how a run plays (host effects in Manager.CoopUpgrades.cs)
    ArcCapshot = 15,
    RevivePulse = 16,
    SiphonCore = 17,
    ReactivePlating = 18,
    // Gun power progression (Outbreak guns start weak: CoopRules.GunStartScale)
    Calibration = 19,
    Headhunter = 20,
    Executioner = 21,
    PointBlank = 22,
    HollowPoint = 23,
    Momentum = 24,
    Deadeye = 25,
    Overkill = 26,
    Berserker = 27
}

public enum UpgradeRarity : byte
{
    Common,
    Rare,
    Epic
}

public struct UpgradeDefinition
{
    public string Name;
    public string Description;
    public UpgradeRarity Rarity;
    public int MaxLevel;

    public UpgradeDefinition(string name, string description, UpgradeRarity rarity, int maxLevel)
    {
        Name = name;
        Description = description;
        Rarity = rarity;
        MaxLevel = maxLevel;
    }
}

public enum FacilityUtility : byte { Turret, Repair, Decoy, Decontamination, Discharge, Cleanse, Crusher, Scanner }
public enum FacilityContract : byte { Recovery, Communications, Lockdown }

// Containment-specific economy and pacing. Authored gate geometry and other maps stay unchanged.
public static class SquadCombatRules
{
    public const float ReviveVerticalLimit = 1.8f;
    public static bool ReviveReachable(float squaredDistance, float vertical, float reach, bool visible) =>
        visible && Math.Abs(vertical) <= ReviveVerticalLimit && squaredDistance <= reach * reach;
    public static float TargetWeight(InfectedKind kind, bool shielded, bool telegraphing, float distance)
    {
        if (kind == InfectedKind.EnergyNode) return 0.42f;
        if (kind == InfectedKind.Overloader && distance < 7f) return telegraphing ? 0.38f : 0.65f;
        if (kind == InfectedKind.Corruptor || kind == InfectedKind.Spitter) return 0.55f;
        // Pop a Bloater from range; up close, back off rather than burst it on the squad
        if (kind == InfectedKind.Bloater) return distance > 6f ? 0.6f : 1.6f;
        // Do not keep wasting shots on an invulnerable overload boss while a node is visible.
        if (kind == InfectedKind.PatientZero && shielded) return 4f;
        return shielded ? 1.2f : 1f;
    }
    public static bool BossWantsSpace(BossVariant variant, float distance) =>
        (variant == BossVariant.Overseer && distance < 9f) || (variant == BossVariant.HiveMind && distance < 5f);
    public static float DecisionSeconds(InfectedKind kind, int stableId) =>
        (kind == InfectedKind.Rusher || kind == InfectedKind.Overloader ? 0.34f :
         kind == InfectedKind.PatientZero ? 0.40f : 0.48f) + (stableId & 7) * 0.025f;
    public static bool ShouldRepath(float displacementSquared, bool hasCompletePath, bool targetChanged) =>
        targetChanged || !hasCompletePath || displacementSquared >= 2.25f;
    public static float PursuitScore(float squaredDistance, float vertical, int assigned, bool current, bool spreading)
    {
        float score = squaredDistance + vertical * vertical * 3f;
        if (spreading) score *= 1f + Math.Min(assigned, 4) * 0.16f;
        return current ? score * 0.78f : score;
    }
}

public static class BreachStageRules
{
    public const float WarningSeconds = 0.9f, OpeningSeconds = 0.4f, ReadySeconds = 12f;
    // Positive: warning countdown; negative: ready window; zero: inactive.
    public static int Advance(int stage, int readyTicks) => stage > 1 ? stage - 1 : stage == 1 ? -Math.Max(1, readyTicks) : stage < 0 ? stage + 1 : 0;
    public static bool Ready(int stage) => stage < 0;
    public static bool Open(int stage, int openingTicks) => stage < 0 || (stage > 0 && stage <= openingTicks);
    public static int Priority(int stage) => stage < 0 ? 1000 : stage > 0 ? 500 : 0;
}

public static class EncounterReliability
{
    public const int SpawnFallbackAttempts = 4;
    public const float ReactorStallSeconds = 90f;
    public const float ExtractionReinforcementSeconds = 2f;
    public static float TimerRemaining(bool running, float seconds, float grace) => running ? Math.Max(0f, seconds - Math.Max(0f, grace)) : -1f;
    public static int SpawnSlots(int limit, int active, int requested) => Math.Max(0, Math.Min(requested, limit - active));
    public static bool RecoverySeparated(float horizontalSquared, float vertical) => Math.Abs(vertical) > 2.5f || horizontalSquared >= 6.25f;
    public static bool AllowFallback(int failures, int livingEnemies) => failures >= SpawnFallbackAttempts && livingEnemies == 0;
    public static bool CanEndWave(int pending, int active, bool extraction, bool reactorHolding) =>
        pending <= 0 && active <= 0 && !extraction && !reactorHolding;
    public static int NextStall(int ticks, bool progress, bool combat, bool holding) => progress || !holding ? 0 : combat ? ticks + 1 : ticks;
}

public static class FacilityBalance
{
    public const int StartingFund = OutbreakEconomy.StartingFund, MaximumFund = OutbreakEconomy.MaximumFund;
    public static int DoorCost(int id, int authoredCost) =>
        authoredCost <= 0 || id <= 0 || id >= OutbreakEconomy.DoorPrices.Length ? authoredCost : OutbreakEconomy.DoorPrices[id];
    public static int WaveFund(int wave) => wave <= 0 ? 0
        : OutbreakEconomy.WaveFundBase + OutbreakEconomy.WaveFundPerWave * Math.Min(wave, OutbreakEconomy.WaveFundGrowthWaves);
    // Casual generates fewer enemies and therefore less personal Scrap. Compensate in the
    // route-only fund without inflating weapon/mod purchasing power or rewarding farming.
    public static int WaveFund(int wave, CoopDifficulty difficulty)
    {
        int baseline = WaveFund(wave);
        return difficulty == CoopDifficulty.Casual ? baseline + (baseline + 3) / 4 : baseline;
    }

    public static int AddFund(int balance, int award) => Math.Min(MaximumFund, Math.Max(0, balance) + Math.Max(0, award));
    public static int Contribution(int available, int remaining) => Math.Max(0, Math.Min(available, remaining));
    // Two AI allies count roughly as one human when setting a wave's threat budget.
    public static int EffectiveSquad(int humans, int bots) => Math.Max(1, Math.Min(WaveRules.MaxSurvivors, Math.Max(0, humans) + (Math.Max(0, bots) + 1) / 2));
    public static int ActiveLimit(int difficultyLimit, int squad)
    {
        int count = Math.Max(1, Math.Min(WaveRules.MaxSurvivors, squad));
        // Preserve Normal's 6/8/10/12 curve, but scale the harder modes proportionally.
        return Math.Min(difficultyLimit, Math.Max(6, (int)Math.Ceiling(difficultyLimit * (count + 2) / 6.0)));
    }

    public static float ExtractionInterval(int squad, CoopDifficulty difficulty)
    {
        int count = Math.Max(1, Math.Min(WaveRules.MaxSurvivors, squad));
        float smallSquadGrace = (4 - count) * 0.5f;
        float difficultyGrace = difficulty == CoopDifficulty.Casual ? 1f
            : difficulty == CoopDifficulty.Hard ? -0.5f : difficulty == CoopDifficulty.Nightmare ? -1f : 0f;
        return Math.Max(2f, EncounterReliability.ExtractionReinforcementSeconds + smallSquadGrace + difficultyGrace);
    }

    public static int ExtractionBurst(int squad) => squad <= 2 ? 1 : 2;
    public static int BotReserve(bool powered, bool hasLockedRoutes) => hasLockedRoutes ? (powered ? 150 : 250) : 0;
}

public static class SecretRules
{
    public const int ArchiveCount = 6, RelayCount = 3, ArchiveMask = 63;
    public const int PuzzleReward = OutbreakEconomy.SecretCache;
    // A wrong relay locks the network this long, so the sequence is worth reading in the archives
    public const float RelayLockoutSeconds = 10f;
    public static string RelayName(int index) => index == 0 ? "ALPHA" : index == 1 ? "BETA" : "GAMMA";
    public static readonly string[] ArchiveNames = { "ARRIVAL MANIFEST", "QUARANTINE ORDER", "SIGNAL ANALYSIS", "COOLANT FAILURE", "SAMPLE TRANSFER", "LAST TRANSMISSION" };
    public static readonly string[] ArchiveText = {
        "The shuttle arrived with one more drone than the manifest recorded.",
        "Crew were ordered to seal Engineering after the first unexpected cap signal.",
        "The signal repeats in three parts. It is not a distress beacon.",
        "The coolant faults were deliberately triggered from inside the network.",
        "A sample was transferred to the Biodome. The plants began to answer.",
        "The Observatory logged a final response from the sealed Vault. No operator was present."
    };
    public static int Count(int mask) { int n = 0; for (; mask != 0; mask &= mask - 1) n++; return n; }
    // Six permutations; stable for this run, including after migration.
    public static int RelayAt(int seed, int step)
    {
        if (step < 0 || step >= RelayCount) return -1;
        int order = (seed & int.MaxValue) % 6;
        int first = order / 2;
        int second = (first + 1 + order % 2) % 3;
        return step == 0 ? first : step == 1 ? second : 3 - first - second;
    }
    public static int NextRelay(int seed, int progress, int relay)
    {
        if (progress < 0 || progress >= RelayCount || relay < 0 || relay >= RelayCount) return progress;
        return RelayAt(seed, progress) == relay ? progress + 1 : RelayAt(seed, 0) == relay ? 1 : 0;
    }
}

public static class FacilityRules
{
    public const int UtilityCount = 8, ContractCount = 3;
    public const float Reach = 3.2f, ContractRadius = 9f, ContractSeconds = 25f, ContractTimeout = 75f;
    public const int ContractReward = OutbreakEconomy.Contract, LockdownKills = 8;
    public const float RecoveryTimeout = 150f, RecoveryReach = 3f;
    public static bool ContractSucceeded(FacilityContract kind, int progress, int holdTicks, int kills) =>
        kind == FacilityContract.Recovery ? progress >= 2 : progress >= holdTicks && (kind != FacilityContract.Lockdown || kills >= LockdownKills);
    public static int Cost(FacilityUtility k) => k == FacilityUtility.Repair || k == FacilityUtility.Scanner ? OutbreakEconomy.CheapConsole : OutbreakEconomy.TacticalConsole;
    public static int Duration(FacilityUtility k) => k == FacilityUtility.Repair ? 1 : k == FacilityUtility.Scanner || k == FacilityUtility.Turret ? 20 : k == FacilityUtility.Discharge ? 5 : k == FacilityUtility.Crusher ? 8 : 12;
    public static int Cooldown(FacilityUtility k) => k == FacilityUtility.Scanner ? 35 : 45;
    public static float Radius(FacilityUtility k) => k == FacilityUtility.Scanner ? 32f : k == FacilityUtility.Decoy ? 13f : k == FacilityUtility.Turret ? 14f : 7f;
    public static int Damage(FacilityUtility k) => k == FacilityUtility.Turret ? 90 : k == FacilityUtility.Discharge ? 140 : k == FacilityUtility.Crusher ? 120 : 0;
    public static int PulseTargets(FacilityUtility k) => k == FacilityUtility.Turret ? 1 : k == FacilityUtility.Discharge || k == FacilityUtility.Crusher ? 3 : 0;
    public const float TeamRepairFraction = 0.40f;
    public static int RepairedHealth(int health, int maxHealth) => (int)Math.Min(maxHealth, (long)health + ((long)maxHealth * 2 + 4) / 5);
    public static bool IsUtilityWeapon(string name) => Array.IndexOf(Names, name) >= 0;
    private static readonly string[] Names = { "DEFENSE TURRET", "EMERGENCY REPAIR", "HOLOGRAPHIC DECOY", "DECONTAMINATION FIELD", "REACTOR DISCHARGE", "CLEANSING FIELD", "CARGO CRUSHER", "INFECTED SCANNER" };
    private static readonly string[] Contracts = { "RECOVER RESEARCH EQUIPMENT", "RESTORE COMMUNICATIONS", "SECURITY LOCKDOWN" };
    public static string Name(FacilityUtility k) => Names[(int)k];
    public static string ContractName(int i) => Contracts[i];
    public static bool CanActivate(int scrap, FacilityUtility k, bool powered, bool combat, int active, int cooldown) =>
        (int)k < UtilityCount && powered && (combat || k == FacilityUtility.Repair) && active <= 0 && cooldown <= 0 && scrap >= Cost(k);
    public static bool ContractAvailable(int done, int active, int i) => i >= 0 && i < ContractCount && active == 0 && (done & (1 << i)) == 0;
    public static int ContractProgress(int ticks, bool defended, bool contested, bool combat) => combat && defended && !contested ? ticks + 1 : ticks;
}

public static class CoopRules
{
    // Scrap per elimination (values in OutbreakEconomy)
    public const int RegularScrap = OutbreakEconomy.RegularKill;
    public const int CapshotScrap = OutbreakEconomy.CapshotKill;
    public const int SnatchScrap = OutbreakEconomy.SnatchKill;
    public const int EliteScrap = OutbreakEconomy.EliteKill;
    public const int BossScrap = OutbreakEconomy.BossKill;
    // Containment 09's door economy also pays for damage (one Scrap per this much health taken off an
    // infected) and for objectives (to every player in the run)
    public const int DamageScrapHealth = OutbreakEconomy.DamageScrapHealth;
    public const int CoolingTerminalScrap = OutbreakEconomy.CoolingTerminal;
    public const int PowerRestoredScrap = OutbreakEconomy.PowerRestored;
    public const int MultiKillBonus = OutbreakEconomy.MultiKillBonus;
    public const int MaxMultiKillBonus = OutbreakEconomy.MaxMultiKillBonus;
    public const float MultiKillWindow = 1.5f;
    // Successive capshot eliminations inside this window grow the chain; the scrap multiplier caps at 3x
    public const float ChainWindow = 3f;
    public const int MaxChainMultiplier = 3;
    public const int OfferSize = 3;
    // Upgrades are packed two bits each (levels 0-3) into a 64-bit value
    public const int MaxUpgradeKinds = 32;
    private const int UpgradeBits = 2, UpgradeMask = 0x3;
    // Arc Capshot: a capshot elimination arcs to this many infected within this range
    public const int ArcTargets = 2;
    public const float ArcRange = 10f;
    public const int ArcDamage = 260;
    // Revive Pulse: finishing a revive blasts infected round the pair
    public const float RevivePulseRadius = 6f;
    public const int RevivePulseDamage = 300;
    // Siphon Core: each elimination restores this share of maximum health
    public const float SiphonHeal = 0.06f;
    // Reactive Plating: a close-range hit throws out a shockwave (once per cooldown)
    public const float PlatingRadius = 4.5f, PlatingCooldown = 6f;
    public const int PlatingDamage = 150;
    // Paid rerolls of the upgrade cards, per preparation
    public const int MaxRerolls = 3;
    // Chain Reaction: lightning leaps from a capshot elimination to the nearest infected within this
    // range of the last one struck, up to this many times
    public const float ChainReactionRadius = 5f;
    public const int ChainReactionJumps = 4;
    public const int ChainReactionDamage = 320;
    public const float EmergencyRepairHealth = 0.35f;
    // Sectioned maps (Containment 09): how close a survivor must be to buy a door or use a Workshop
    // terminal (the host allows a little more, for latency), and upgrade prices once power is restored
    public const float DoorReach = 3.5f;
    public const float WorkshopReach = 4f;
    public const float ReachSlack = 1.5f;
    public const float PoweredCostScale = OutbreakEconomy.PoweredCardScale;
    // Door ids are bits of a ushort (Manager.OpenDoors)
    public const int MaxDoorId = 13;
    // Infected entrances: never closer to a survivor than this; best from IdealNear to IdealFar away,
    // and out of every survivor's sight (worth more than any distance)
    public const float InfectedSpawnMinDistance = 4f;
    public const float InfectedSpawnIdealNear = 12f;
    public const float InfectedSpawnIdealFar = 30f;
    public const float InfectedSpawnHiddenBonus = 40f;
    public const int MaxBreachEntrances = 32;
    public const int BarricadeMaxIntegrity = 3;
    public const int BarricadeRepairCost = OutbreakEconomy.BarricadeRepair;
    public const float BarricadeReach = 3f;
    public static int DamageBarricade(int integrity) => Math.Max(0, Math.Min(BarricadeMaxIntegrity, integrity) - 1);
    public static bool CanRepairBarricade(int integrity, int scrap, bool preparing) =>
        preparing && integrity < BarricadeMaxIntegrity && scrap >= BarricadeRepairCost;

    private static readonly UpgradeDefinition[] upgrades =
    {
        new UpgradeDefinition("REINFORCED SHELL", "+25% maximum health.", UpgradeRarity.Common, 2),
        new UpgradeDefinition("SUPERCAPACITOR", "+30% weapon energy capacity.", UpgradeRarity.Common, 2),
        new UpgradeDefinition("TURBO THRUSTERS", "+10% movement speed.", UpgradeRarity.Common, 2),
        new UpgradeDefinition("SLIDE BOOST", "Faster slides that last 40% longer.", UpgradeRarity.Common, 1),
        new UpgradeDefinition("FIELD MEDIC", "Revive teammates twice as fast.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("PLASMA SPECIALIST", "+35% grenade damage, 35% faster recharge.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("CHAIN REACTION", "Capshot eliminations fire lightning that leaps through up to 4 infected.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("ADAPTIVE CORE", "Changing weapon form restores 20% energy.", UpgradeRarity.Epic, 1),
        new UpgradeDefinition("EMERGENCY REPAIR", "Survive a lethal hit once per fight.", UpgradeRarity.Epic, 1),
        new UpgradeDefinition("LAST STAND", "+35% damage while a teammate is downed.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("HEAVY PELLETS", "+20% shotgun damage.", UpgradeRarity.Common, 3),
        new UpgradeDefinition("SUSTAINED FIRE", "+20% machine gun damage.", UpgradeRarity.Common, 3),
        new UpgradeDefinition("PIERCING FOCUS", "+20% sniper rifle damage.", UpgradeRarity.Common, 3),
        new UpgradeDefinition("QUICK DRAW", "+20% pistol damage.", UpgradeRarity.Common, 3),
        new UpgradeDefinition("SCAVENGER", "+25% scrap from eliminations.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("ARC CAPSHOT", "Capshot eliminations arc to the two nearest infected.", UpgradeRarity.Epic, 1),
        new UpgradeDefinition("REVIVE PULSE", "Finishing a revive blasts infected away from you both.", UpgradeRarity.Epic, 1),
        new UpgradeDefinition("SIPHON CORE", "Your weapon and grenade eliminations restore 6% of your health.", UpgradeRarity.Epic, 1),
        new UpgradeDefinition("REACTIVE PLATING", "Close-range hits throw out a damaging shockwave (every 6 s).", UpgradeRarity.Epic, 1),
        new UpgradeDefinition("CALIBRATION", "+12% damage with every weapon form.", UpgradeRarity.Common, 3),
        new UpgradeDefinition("HEADHUNTER", "+30% weapon damage on headshots.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("EXECUTIONER", "+25% damage to elites, specials and bosses.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("POINT BLANK", "+40% shotgun damage within 6 m.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("HOLLOW POINT", "+50% pistol damage to infected below half health.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("MOMENTUM", "Each machine gun hit in a row adds 3% damage, up to +30%.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("DEADEYE", "+50% sniper rifle damage to unhurt infected.", UpgradeRarity.Rare, 1),
        new UpgradeDefinition("OVERKILL", "Damage past a weapon elimination jumps to the nearest infected.", UpgradeRarity.Epic, 1),
        new UpgradeDefinition("BERSERKER", "+40% damage while below 35% health.", UpgradeRarity.Epic, 1),
    };

    // Cards that repeat a Workshop modification (Shield+, Ammo Forge, Overdrive, Reboot) and aren't
    // offered on maps that sell those, so offers there lean on damage and build cards. Their effects stay.
    public static bool DuplicatesMod(CoopUpgrade upgrade) =>
        upgrade == CoopUpgrade.ReinforcedShell || upgrade == CoopUpgrade.Supercapacitor || upgrade == CoopUpgrade.TurboThrusters
        || upgrade == CoopUpgrade.SlideBoost || upgrade == CoopUpgrade.FieldMedic;

    // Cards that only do something with a squadmate to be downed or revived: not offered to a survivor
    // who is alone in the run (no other players, no bots)
    public static bool NeedsSquad(CoopUpgrade upgrade) =>
        upgrade == CoopUpgrade.LastStand || upgrade == CoopUpgrade.RevivePulse || upgrade == CoopUpgrade.FieldMedic;

    public static int UpgradeCount => upgrades.Length;

    public static UpgradeDefinition Definition(CoopUpgrade upgrade)
    {
        int index = (int)upgrade;
        if (index < 0 || index >= upgrades.Length) throw new ArgumentOutOfRangeException(nameof(upgrade));
        return upgrades[index];
    }

    public static bool IsValid(int upgrade) => upgrade >= 0 && upgrade < upgrades.Length;

    public static int Cost(UpgradeRarity rarity)
    {
        switch (rarity)
        {
            case UpgradeRarity.Rare: return OutbreakEconomy.RareCard;
            case UpgradeRarity.Epic: return OutbreakEconomy.EpicCard;
            default: return OutbreakEconomy.CommonCard;
        }
    }

    public static int Cost(CoopUpgrade upgrade) => Cost(Definition(upgrade).Rarity);

    public static int Cost(CoopUpgrade upgrade, bool powered) =>
        powered ? (int)Math.Round(Cost(upgrade) * PoweredCostScale) : Cost(upgrade);

    // Cards cost more as the run goes on (OutbreakEconomy.CardWaveStep a wave, up to CardWaveSteps waves),
    // rounded to 5, then restored power's discount
    public static int Cost(CoopUpgrade upgrade, bool powered, int wave)
    {
        float scale = 1f + OutbreakEconomy.CardWaveStep * Math.Max(0, Math.Min(OutbreakEconomy.CardWaveSteps, wave));
        int price = (int)Math.Round(Cost(upgrade) * scale / 5f) * 5;
        return powered ? (int)Math.Round(price * PoweredCostScale) : price;
    }

    // How good a spawn point is for the next infected, from the distance to the nearest survivor,
    // whether any survivor can see it and a little seeded jitter (0-31) so ties vary. Higher is
    // better. Seen points still score, so a wave never stalls when every entrance is in sight.
    public static float InfectedSpawnScore(float nearestDistance, bool seen, int jitter)
    {
        float d = nearestDistance;
        float score;
        if (d < InfectedSpawnIdealNear) score = 2f * d - InfectedSpawnIdealNear;
        else if (d <= InfectedSpawnIdealFar) score = InfectedSpawnIdealNear + (d - InfectedSpawnIdealNear) * 0.25f;
        else score = InfectedSpawnIdealNear + (InfectedSpawnIdealFar - InfectedSpawnIdealNear) * 0.25f - (d - InfectedSpawnIdealFar) * 0.5f;
        return score + (seen ? 0f : InfectedSpawnHiddenBonus) + (jitter & 31) * 0.25f;
    }

    public static bool IsDoorOpen(ushort open, int door) => door <= 0 || (door <= MaxDoorId && (open & (1 << door)) != 0);

    public static ushort OpenDoor(ushort open, int door) => door < 1 || door > MaxDoorId ? open : (ushort)(open | (1 << door));

    // A scrap door can be bought by a survivor who has the scrap, once
    public static bool CanBuyDoor(int scrap, int cost, ushort open, int door) =>
        cost > 0 && door >= 1 && door <= MaxDoorId && !IsDoorOpen(open, door) && scrap >= cost;

    public static int Level(long packed, CoopUpgrade upgrade)
    {
        return (int)((packed >> ((int)upgrade * UpgradeBits)) & UpgradeMask);
    }

    public static long AddLevel(long packed, CoopUpgrade upgrade)
    {
        int level = Level(packed, upgrade);
        if (level >= Definition(upgrade).MaxLevel) return packed;
        int shift = (int)upgrade * UpgradeBits;
        return (packed & ~((long)UpgradeMask << shift)) | ((long)(level + 1) << shift);
    }

    public static bool CanTake(long packed, CoopUpgrade upgrade) => Level(packed, upgrade) < Definition(upgrade).MaxLevel;

    public static int TotalLevels(long packed)
    {
        int total = 0;
        for (int i = 0; i < upgrades.Length; i++) total += Level(packed, (CoopUpgrade)i);
        return total;
    }

    // How far a build has come, 0 to 3, from its card levels: the gold rings round a drone (UpgradeLook)
    public static int BuildTier(long packed)
    {
        int total = TotalLevels(packed);
        return total >= 12 ? 3 : total >= 7 ? 2 : total >= 3 ? 1 : 0;
    }

    // Stable across machines and runs (string.GetHashCode isn't)
    public static int NameSeed(string name)
    {
        unchecked
        {
            int hash = (int)2166136261;
            if (name != null)
            {
                foreach (char c in name) hash = (hash ^ c) * 16777619;
            }
            return hash;
        }
    }

    // Up to three different upgrades the player can still take, weighted towards common ones. The same
    // inputs give the same cards on every machine, so the host can check a pick against the offer.
    // modsSold: the map's Workshop sells the drone modifications, so cards that repeat them stay out.
    // alone: nobody else is in the run, so the squad cards (NeedsSquad) stay out.
    public static List<CoopUpgrade> Offer(int wave, long packed, int nameSeed, int runSeed = 0, bool modsSold = false, bool alone = false)
    {
        List<CoopUpgrade> pool = new List<CoopUpgrade>();
        for (int i = 0; i < upgrades.Length; i++)
        {
            CoopUpgrade upgrade = (CoopUpgrade)i;
            if (CanTake(packed, upgrade) && !(modsSold && DuplicatesMod(upgrade)) && !(alone && NeedsSquad(upgrade))) pool.Add(upgrade);
        }
        List<CoopUpgrade> offer = new List<CoopUpgrade>();
        Random random = new Random(unchecked(wave * 7919 + TotalLevels(packed) * 104729 + nameSeed + runSeed));
        while (offer.Count < OfferSize && pool.Count > 0)
        {
            int total = 0;
            foreach (CoopUpgrade upgrade in pool) total += Weight(Definition(upgrade).Rarity);
            int roll = random.Next(total);
            for (int i = 0; i < pool.Count; i++)
            {
                roll -= Weight(Definition(pool[i]).Rarity);
                if (roll >= 0) continue;
                offer.Add(pool[i]);
                pool.RemoveAt(i);
                break;
            }
        }
        return offer;
    }

    // Rerolls are kept as (wave + 1) * 16 + count in PlayerStats.Rerolls: the count only holds for the
    // preparation it was made in. Each reroll draws a different seeded offer and costs more.
    public static int RerollsThisWave(short packed, int wave) => packed / 16 == wave + 1 ? packed % 16 : 0;
    public static short AddReroll(short packed, int wave) => (short)((wave + 1) * 16 + Math.Min(15, RerollsThisWave(packed, wave) + 1));
    public static int RerollCost(int rerolls) => OutbreakEconomy.RerollBase + OutbreakEconomy.RerollStep * Math.Max(0, rerolls);
    public static int RerollSeed(int nameSeed, int rerolls) => unchecked(nameSeed + rerolls * 7349);

    private static int Weight(UpgradeRarity rarity) => rarity == UpgradeRarity.Epic ? 1 : rarity == UpgradeRarity.Rare ? 3 : 6;

    // A capshot elimination inside the window (ChainWindow, plus the Cap Amplifier's bonus) extends the
    // chain; any other elimination breaks it
    public static int NextChain(int chain, float secondsSinceLastKill, bool capshot, float window = ChainWindow)
    {
        if (!capshot) return 0;
        return chain > 0 && secondsSinceLastKill <= window ? chain + 1 : 1;
    }

    public static int ChainMultiplier(int chain) => Math.Max(1, Math.Min(MaxChainMultiplier, chain));

    public static int NextMultiKill(int count, float secondsSinceLastKill)
    {
        return count > 0 && secondsSinceLastKill <= MultiKillWindow ? count + 1 : 1;
    }

    // Scrap for a hit: the health steps it crosses, so an enemy pays the same in total however it's hit
    public static int DamageScrap(int healthBefore, int healthAfter)
    {
        return Math.Max(0, Math.Max(0, healthBefore) / DamageScrapHealth - Math.Max(0, healthAfter) / DamageScrapHealth);
    }

    public static bool IsElite(InfectedKind kind) => kind == InfectedKind.Brute || kind == InfectedKind.Sentinel || kind == InfectedKind.Corruptor
        || kind == InfectedKind.Spitter;

    // Scrap for one elimination: the base for how it was done (elite and boss kills pay their own),
    // the Capshot Chain multiplier on capshots, the multi-kill bonus, then Scavenger
    public static int KillScrap(InfectedKind kind, bool capshot, bool snatched, int chain, int multiKill, long packed)
    {
        int scrap;
        if (kind == InfectedKind.PatientZero) scrap = BossScrap;
        else if (IsElite(kind)) scrap = EliteScrap;
        else if (snatched) scrap = SnatchScrap;
        else if (capshot) scrap = CapshotScrap;
        else scrap = RegularScrap;
        if (capshot) scrap *= ChainMultiplier(chain);
        scrap += Math.Min(MaxMultiKillBonus, Math.Max(0, multiKill - 1) * MultiKillBonus);
        if (Level(packed, CoopUpgrade.Scavenger) > 0) scrap = (int)Math.Ceiling(scrap * 1.25f);
        return scrap;
    }

    public static int MaxHealth(int baseHealth, long packed) =>
        (int)Math.Round(baseHealth * (1f + 0.25f * Level(packed, CoopUpgrade.ReinforcedShell)));

    public static float EnergyScale(long packed) => 1f + 0.3f * Level(packed, CoopUpgrade.Supercapacitor);

    public static float SpeedScale(long packed) => 1f + 0.1f * Level(packed, CoopUpgrade.TurboThrusters);

    public static float SlideSpeedScale(long packed) => Level(packed, CoopUpgrade.SlideBoost) > 0 ? 1.2f : 1f;

    public static float SlideLengthScale(long packed) => Level(packed, CoopUpgrade.SlideBoost) > 0 ? 1.4f : 1f;

    public static float ReviveSeconds(float baseSeconds, long packed) =>
        Level(packed, CoopUpgrade.FieldMedic) > 0 ? baseSeconds * 0.5f : baseSeconds;

    // Downed: the drone fights on from the floor with the pistol form only, slower, wilder and weaker.
    // The fire rate scale is a whole number, so the downed cooldown stays a whole number of ticks.
    public const string DownedForm = "Pistol";
    public const int DownedFireRateScale = 2;
    public const float DownedBloomScale = 2.5f;
    public const float DownedDamageScale = 0.6f;

    // A survivor holding Snatch over a downed teammate moves at this share of their speed, can't sprint,
    // and can't fire, aim or throw a grenade
    public const float ReviverSpeedScale = 0.45f;

    public static float GrenadeRechargeScale(long packed) => Level(packed, CoopUpgrade.PlasmaSpecialist) > 0 ? 0.65f : 1f;

    public static float AdaptiveEnergy(long packed) => Level(packed, CoopUpgrade.AdaptiveCore) > 0 ? 0.2f : 0f;

    // Outbreak guns start at this share of their damage against infected; the damage cards build it back up
    public const float GunStartScale = 0.7f;
    // ...and their energy pool at this share (Weapon.MaxEnergyNow); Ammo Forge or Supercapacitor restores it
    public const float EnergyStartScale = 0.85f;
    public const float FormCardStep = 0.2f, CalibrationStep = 0.12f;
    public const float HeadhunterBonus = 0.3f, ExecutionerBonus = 0.25f, PointBlankBonus = 0.4f, PointBlankRange = 6f;
    public const float HollowPointBonus = 0.5f, DeadeyeBonus = 0.5f, BerserkerBonus = 0.4f, BerserkerHealth = 0.35f;
    public const float MomentumStep = 0.03f, MomentumWindow = 0.4f;
    public const int MomentumMaxHits = 10;
    // Overkill: leftover damage jumps to the nearest infected in this range
    public const float OverkillRange = 8f;

    // What the host knows about one hit on an infected, for the conditional cards
    public struct HitContext
    {
        public bool Headshot;
        public bool ToughTarget;     // elite, special or boss (Executioner)
        public bool TargetUnhurt;    // at full health (Deadeye)
        public bool TargetWeakened;  // below half health (Hollow Point)
        public float Distance;       // attacker to target, metres (Point Blank)
        public bool LowHealth;       // the attacker is below BerserkerHealth (Berserker)
        public int MomentumHits;     // machine gun hits in a row before this one (Momentum)
    }

    // Outgoing damage against infected. formUpgrade is the gun form's own upgrade, if the weapon is a gun.
    public static int Damage(int damage, long packed, CoopUpgrade? formUpgrade, bool plasma, bool teammateDowned, HitContext hit = default)
    {
        float scale = 1f;
        bool gun = formUpgrade.HasValue;
        if (gun)
        {
            CoopUpgrade form = formUpgrade.Value;
            scale += FormCardStep * Level(packed, form) + CalibrationStep * Level(packed, CoopUpgrade.Calibration);
            if (hit.Headshot && Level(packed, CoopUpgrade.Headhunter) > 0) scale += HeadhunterBonus;
            if (form == CoopUpgrade.HeavyPellets && hit.Distance <= PointBlankRange && Level(packed, CoopUpgrade.PointBlank) > 0) scale += PointBlankBonus;
            if (form == CoopUpgrade.QuickDraw && hit.TargetWeakened && Level(packed, CoopUpgrade.HollowPoint) > 0) scale += HollowPointBonus;
            if (form == CoopUpgrade.PiercingFocus && hit.TargetUnhurt && Level(packed, CoopUpgrade.Deadeye) > 0) scale += DeadeyeBonus;
            if (form == CoopUpgrade.SustainedFire && Level(packed, CoopUpgrade.Momentum) > 0)
                scale += MomentumStep * Math.Max(0, Math.Min(MomentumMaxHits, hit.MomentumHits));
        }
        if (plasma && Level(packed, CoopUpgrade.PlasmaSpecialist) > 0) scale += 0.35f;
        if (teammateDowned && Level(packed, CoopUpgrade.LastStand) > 0) scale += 0.35f;
        if (hit.ToughTarget && Level(packed, CoopUpgrade.Executioner) > 0) scale += ExecutionerBonus;
        if (hit.LowHealth && Level(packed, CoopUpgrade.Berserker) > 0) scale += BerserkerBonus;
        if (gun) scale *= GunStartScale;
        return Math.Max(1, (int)Math.Round(damage * scale));
    }
}

// Personal Outbreak records, saved with the profile (ProfileData.outbreak)
[Serializable]
public class ContainmentRunReceipt
{
    public long runId;
    public int clearedWave, bosses, contracts;
    public bool puzzle, operation, extraction, finished;
    // Optional journal metadata; old receipts keep their known progress without invented difficulty or outcome.
    public bool journalMetadata, journalEndless, journalVictory;
    public CoopDifficulty journalDifficulty;
    public int journalSeconds;
    public int TakeContracts(int mask)
    {
        int fresh = (mask & 7) & ~contracts;
        contracts |= mask & 7;
        return SecretRules.Count(fresh);
    }
    public int TakeWaves(int wave)
    {
        int delta = Math.Max(0, wave - clearedWave);
        clearedWave = Math.Max(clearedWave, wave); return delta;
    }
    public int TakeBosses(int count)
    {
        int delta = Math.Max(0, count - bosses);
        bosses = Math.Max(bosses, count); return delta;
    }
}

[Serializable]
public class OutbreakRecords
{
    public List<ContainmentRunReceipt> containmentReceipts = new List<ContainmentRunReceipt>();
    public ContainmentRunReceipt Receipt(long id)
    {
        containmentReceipts ??= new List<ContainmentRunReceipt>();
        foreach (var receipt in containmentReceipts) if (receipt != null && receipt.runId == id) return receipt;
        var fresh = new ContainmentRunReceipt { runId = id };
        containmentReceipts.Add(fresh);
        if (containmentReceipts.Count > 64) containmentReceipts.RemoveAt(0);
        return fresh;
    }
    // Has played Outbreak: started a Containment 09 run, or cleared a wave on any map
    public bool Tried => wavesCleared > 0 || victories > 0 || (containmentReceipts != null && containmentReceipts.Count > 0);
    public int containmentArchive;
    public int containmentContracts;
    public int containmentPuzzleCompletions;
    public int containmentExtractions;
    public int extractionCasual, extractionNormal, extractionHard, extractionNightmare;
    public int fastestExtractionCasual, fastestExtractionNormal, fastestExtractionHard, fastestExtractionNightmare;
    public int containmentBestCasual, containmentBestNormal, containmentBestHard, containmentBestNightmare;
    public int containmentBestEndless;
    // Containment's records were reset when the run became Operation: Patient Zero's objective chain
    // (bests now count objectives, not waves). Unlocks and extraction counts are kept.
    public const int ContainmentRecordsVersion = 1;
    public int containmentRecordsVersion;

    public void ResetLegacyContainmentRecords()
    {
        if (containmentRecordsVersion >= ContainmentRecordsVersion) return;
        containmentRecordsVersion = ContainmentRecordsVersion;
        containmentBestCasual = containmentBestNormal = containmentBestHard = containmentBestNightmare = containmentBestEndless = 0;
        fastestExtractionCasual = fastestExtractionNormal = fastestExtractionHard = fastestExtractionNightmare = 0;
    }

    public bool ArchiveCapEarned => (containmentArchive & 63) == 63 && containmentPuzzleCompletions > 0;
    public bool EvacuationCapEarned => extractionHard > 0 || extractionNightmare > 0;
    public bool NightmareCapEarned => extractionNightmare > 0;
    public int ArchiveCount => SecretRules.Count(containmentArchive & 63);

    public bool CollectArchive(int index)
    {
        if (index < 0 || index >= SecretRules.ArchiveCount) return false;
        int bit = 1 << index;
        if ((containmentArchive & bit) != 0) return false;
        containmentArchive |= bit; return true;
    }
    public int ContainmentBest(CoopDifficulty difficulty, bool endless)
    {
        if (endless) return containmentBestEndless;
        switch (difficulty)
        {
            case CoopDifficulty.Casual: return containmentBestCasual;
            case CoopDifficulty.Hard: return containmentBestHard;
            case CoopDifficulty.Nightmare: return containmentBestNightmare;
            default: return containmentBestNormal;
        }
    }

    public void RecordContainmentWave(CoopDifficulty difficulty, bool endless, int wave)
    {
        if (endless) containmentBestEndless = Math.Max(containmentBestEndless, wave);
        else if (difficulty == CoopDifficulty.Casual) containmentBestCasual = Math.Max(containmentBestCasual, wave);
        else if (difficulty == CoopDifficulty.Hard) containmentBestHard = Math.Max(containmentBestHard, wave);
        else if (difficulty == CoopDifficulty.Nightmare) containmentBestNightmare = Math.Max(containmentBestNightmare, wave);
        else containmentBestNormal = Math.Max(containmentBestNormal, wave);
    }
    private static int Faster(int old, int seconds) => seconds <= 0 ? old : old <= 0 ? seconds : Math.Min(old, seconds);
    public void RecordExtraction(CoopDifficulty difficulty, int seconds)
    {
        containmentExtractions++;
        switch (difficulty)
        {
            case CoopDifficulty.Casual: extractionCasual++; fastestExtractionCasual = Faster(fastestExtractionCasual, seconds); break;
            case CoopDifficulty.Hard: extractionHard++; fastestExtractionHard = Faster(fastestExtractionHard, seconds); break;
            case CoopDifficulty.Nightmare: extractionNightmare++; fastestExtractionNightmare = Faster(fastestExtractionNightmare, seconds); break;
            default: extractionNormal++; fastestExtractionNormal = Faster(fastestExtractionNormal, seconds); break;
        }
    }

    public int bestWaveNormal;
    public int bestWaveHard;
    public int bestWaveCasual;
    public int bestWaveNightmare;
    public int bestEndlessWave;
    public int victories;
    // Any victory earns the Infected face (Faces.Infected)
    public bool InfectedFaceEarned => victories > 0;
    public int bossesDefeated;
    public int wavesCleared;
    public int mostScrap;
    // Containment 09's main quest completions (Operation: Patient Zero); any earns the Patient Zero Crown
    public int patientZeroOperations;

    public bool PatientZeroCrownEarned => patientZeroOperations > 0;

    public int Best(CoopDifficulty difficulty, bool endless)
    {
        if (endless) return bestEndlessWave;
        switch (difficulty)
        {
            case CoopDifficulty.Hard: return bestWaveHard;
            case CoopDifficulty.Casual: return bestWaveCasual;
            case CoopDifficulty.Nightmare: return bestWaveNightmare;
            default: return bestWaveNormal;
        }
    }

    // A cleared wave; returns whether it beat the record for this kind of run
    public bool ClearWave(CoopDifficulty difficulty, bool endless, int wave)
    {
        wavesCleared++;
        if (wave <= Best(difficulty, endless)) return false;
        if (endless) bestEndlessWave = wave;
        else if (difficulty == CoopDifficulty.Hard) bestWaveHard = wave;
        else if (difficulty == CoopDifficulty.Casual) bestWaveCasual = wave;
        else if (difficulty == CoopDifficulty.Nightmare) bestWaveNightmare = wave;
        else bestWaveNormal = wave;
        return true;
    }

    public void FinishRun(bool victory, int scrap)
    {
        if (victory) victories++;
        mostScrap = Math.Max(mostScrap, scrap);
    }
}

// Containment 09's first-operation field guide: the next thing a new squad should do, from the run's
// state, shown at each preparation (Manager.ModeTips.cs) until the player has finished an operation
public static class FieldGuide
{
    public enum Step : byte { None, Scrap, Doors, Workshop, Reactor, Logs, Device, Vault, Extract }

    public static Step Next(int wave, int openDoors, bool workshopReached, bool powered, int logs, int logsNeeded,
        bool decoded, bool questComplete, bool extracting)
    {
        if (questComplete) return extracting ? Step.None : Step.Extract;
        if (wave <= 0) return Step.Scrap;
        if (openDoors == 0) return Step.Doors;
        if (!workshopReached) return Step.Workshop;
        if (!powered) return Step.Reactor;
        if (logs < logsNeeded) return Step.Logs;
        if (!decoded) return Step.Device;
        return Step.Vault;
    }

    public static string Text(Step step)
    {
        switch (step)
        {
            case Step.Scrap: return "ELIMINATIONS EARN SCRAP / CAPSHOTS PAY DOUBLE / START OBJECTIVES DURING PREPARATION, OR THE ALARM SOUNDS";
            case Step.Doors: return "OPEN A DOOR: STAND AT IT AND PRESS READY / THE FACILITY FUND PAYS FIRST, THEN YOUR SCRAP";
            case Step.Workshop: return "REACH A WORKSHOP: ONE UPGRADE CARD PER CLEARED OBJECTIVE, DRONE MODS ANY TIME";
            case Step.Reactor: return "RESTORE REACTOR POWER: IT OPENS POWERED ROUTES, TRAPS AND CHEAPER UPGRADES";
            case Step.Logs: return "DOWNLOAD THE RESEARCH LOGS: START A TERMINAL DURING PREPARATION AND STAY AT IT";
            case Step.Device: return "STABILIZE THE LAB DEVICE IN THREE STAGES: KEEP INFECTED OFF IT AND RESTART TRIPPED CONDUITS";
            case Step.Vault: return "GATHER THE WHOLE SQUAD IN THE VAULT DURING A PREPARATION TO FACE PATIENT ZERO";
            case Step.Extract: return "PATIENT ZERO IS DOWN: GET TO THE SHUTTLE AND EXTRACT";
            default: return "";
        }
    }
}

