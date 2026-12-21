// Outbreak's Scrap economy in one place: every reward and every price, so a balance pass edits only
// this file (CoopRules, StationRules, FacilityBalance, FacilityRules, QuestRules and SecretRules read
// their numbers from here), and the host's per-wave ledger of where Scrap came from and went
// (Manager.CoopPacing.cs, reported by Telemetry and the pacing record). Prices are read by the host's
// validation and by every client's menus and prediction, so they must stay plain constants: a
// remote-config value could differ between machines.
using System;

public static class OutbreakEconomy
{
    // ---- Rewards (personal unless noted)

    // Per elimination: regular, capshot, cap snatch, elite (Brute, Sentinel, Corruptor), Patient Zero
    public const int RegularKill = 10, CapshotKill = 20, SnatchKill = 30, EliteKill = 50, BossKill = 150;
    // On top of the kill: a late-wave elite with an affix (InfectedRules.ApplyElites)
    public const int EliteAffixBonus = 25;
    // Upgrade card rerolls: the first costs RerollBase, each further one RerollStep more
    public const int RerollBase = 30, RerollStep = 20;
    // Multi-kill: this much per extra kill inside the window, up to the cap
    public const int MultiKillBonus = 10, MaxMultiKillBonus = 30;
    // Maps that sell doors pay one Scrap per this much health a survivor's hits take off an infected
    public const int DamageScrapHealth = 100;
    // Objectives pay every player in the run
    public const int CoolingTerminal = 100, PowerRestored = 300;
    // Containment operation: every player in the run, per cleared objective encounter
    public const int OperationObjective = 100;
    public const int Contract = 180, SecretCache = 250;
    // Containment 09's team-only Facility Fund (doors only): starting balance, cap and each cleared wave's grant
    public const int StartingFund = 200, MaximumFund = 1800;
    public const int WaveFundBase = 100, WaveFundPerWave = 25, WaveFundGrowthWaves = 8;

    // ---- Prices

    // Workshop cards by rarity, and the share they cost once power is restored
    public const int CommonCard = 60, RareCard = 110, EpicCard = 170;
    public const float PoweredCardScale = 0.8f;
    // Card prices rise this share each wave (Containment: each objective), for at most this many waves
    public const float CardWaveStep = 0.12f;
    public const int CardWaveSteps = 15;
    // Drone modifications and the Weapon Overcharger: the first level's price; level n costs n times it
    public const int ShieldPlus = 500, QuickCharge = 400, Reboot = 400, Overdrive = 400, CapAmplifier = 750, AmmoForge = 400;
    public const int Overcharger = 800;
    // Arc trap activation, facility consoles (repair and scanner / the rest), barricade repair, a gift to a squadmate
    public const int ArcTrap = 500;
    public const int CheapConsole = 100, TacticalConsole = 150;
    public const int BarricadeRepair = 60;
    public const int Donation = 100;
    // Containment 09's doors by door id (0 unused; which door is which: docs/gameplay/match-and-modes.md,
    // Scrap doors). Other maps keep their authored prices.
    // The Observatory's two side gates (8, 13) are loops off the Biodome and Cargo Yard, priced below the
    // rooms they lead from: the Hub Transit (12) is the direct way in.
    public static readonly int[] DoorPrices = { 0, 400, 400, 600, 800, 800, 1000, 1000, 600, 1500, 300, 300, 400, 600 };
}

// Where Scrap comes from and goes. Reported by name (Telemetry): append only, keep the names.
public enum ScrapSource : byte { Kill, Damage, Objective, Quest, Contract, Secret, Fund }
public enum ScrapSink : byte { Door, DoorFund, Card, Mod, Overcharger, Trap, Console, Barricade }

// The host's running total for one preparation and wave, split between people and bots. Fund is the
// team Facility Fund: its grants are a source and its door payments the DoorFund sink.
public class ScrapLedger
{
    public static readonly int SourceCount = Enum.GetValues(typeof(ScrapSource)).Length;
    public static readonly int SinkCount = Enum.GetValues(typeof(ScrapSink)).Length;

    private readonly int[] earned = new int[SourceCount], spent = new int[SinkCount];

    public int BotEarned { get; private set; }
    public int BotSpent { get; private set; }

    public void Earn(ScrapSource source, int amount, bool bot)
    {
        if (amount <= 0) return;
        earned[(int)source] += amount;
        if (bot) BotEarned += amount;
    }

    public void Spend(ScrapSink sink, int amount, bool bot)
    {
        if (amount <= 0) return;
        spent[(int)sink] += amount;
        if (bot) BotSpent += amount;
    }

    public int Earned(ScrapSource source) => earned[(int)source];
    public int Spent(ScrapSink sink) => spent[(int)sink];

    public int TotalEarned
    {
        get { int total = 0; foreach (int n in earned) total += n; return total; }
    }

    public int TotalSpent
    {
        get { int total = 0; foreach (int n in spent) total += n; return total; }
    }

    public bool Empty => TotalEarned == 0 && TotalSpent == 0;

    public void Clear()
    {
        Array.Clear(earned, 0, earned.Length);
        Array.Clear(spent, 0, spent.Length);
        BotEarned = BotSpent = 0;
    }

    // "earn_kill", "spend_door_fund"
    public static string Key(ScrapSource source) => "earn_" + Snake(source.ToString());
    public static string Key(ScrapSink sink) => "spend_" + Snake(sink.ToString());

    private static string Snake(string name)
    {
        var text = new System.Text.StringBuilder(name.Length + 4);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsUpper(c) && i > 0) text.Append('_');
            text.Append(char.ToLowerInvariant(c));
        }
        return text.ToString();
    }
}
