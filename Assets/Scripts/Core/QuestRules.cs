// Pure rules for Containment 09's optional main quest, Operation: Patient Zero (Manager.CoopQuest.cs):
// the five steps in order (power, research logs, charging the Labs' containment device, decoding the
// transmission that opens the Vault, Patient Zero), who counts as inside the Vault and gathered for
// extraction, and the Scrap each step pays the squad. Shared by the host (which validates and owns
// every step), every client's tracker and prompts, the map format ("o" lines) and EditMode tests.
// Steps are derived from networked state, never sent.
using System;
using UnityEngine;

public enum QuestStep : byte
{
    RestorePower,
    RecoverLogs,
    ChargeDevice,
    DecodeTransmission,
    DefeatPatientZero,
    Complete
}

// A quest location on the map ("o kind x y z"). Calibration is from older maps and is ignored.
public enum QuestPointKind : byte
{
    Log,
    Calibration,
    Device,
    Decoder,
    Extraction
}

public static class QuestRules
{
    // Standalone Reactor assault: two deterministic coolant failures and a bounded reinforcement budget.
    public const int ReactorDefenseDuration = 45;
    public const int ReactorFaultCount = 2;
    public const float ReactorAssaultRadius = 24f;
    public const float ReactorReinforcementSeconds = 6f;
    public static int ReactorReinforcementBudget(int squad) => 6 + 3 * Math.Max(1, Math.Min(4, squad));
    public static int ReactorFaultAt(int resolved, int progressTicks, int requiredTicks)
    {
        if (resolved < 0 || resolved >= ReactorFaultCount || requiredTicks <= 0) return -1;
        return progressTicks >= (long)requiredTicks * (resolved + 1) / 3 ? resolved : -1;
    }

    public const int LogCount = 3;
    // Charge units from eliminations near the Labs' containment device; tougher targets contribute more.
    public const int ChargeRequired = 20;
    public const float ChargeRadius = 10f;
    public static int ChargeGain(InfectedKind kind)
    {
        if (kind == InfectedKind.EnergyNode) return 0;
        if (kind == InfectedKind.PatientZero) return 3;
        return IsSpecial(kind) ? 2 : 1;
    }
    public static int AddCharge(int charge, InfectedKind kind) =>
        Math.Min(ChargeRequired, Math.Max(0, charge) + ChargeGain(kind));
    // Infected the device draws in while a survivor defends it, in total for the step
    public static int DeviceReinforcementBudget(int squad) => 6 + 2 * Math.Max(1, Math.Min(4, squad));
    public const float DeviceReinforcementSeconds = 3f;
    public const float InteractReach = 2.5f;
    // Scrap to every player in the run, per step
    public const int LogScrap = OutbreakEconomy.QuestLog;
    public const int ChargeScrap = OutbreakEconomy.QuestCharge;
    public const int DecodeScrap = OutbreakEconomy.QuestDecode;
    // Patient Zero won't wake before this wave: the Vault encounter starts in a preparation only when the
    // next wave is at least this one, so the operation (and extraction) can't cut a run short
    public const int VaultEncounterWave = 11;
    public static bool VaultEncounterReady(int clearedWave) => clearedWave + 1 >= VaultEncounterWave;
    // The Vault: inside this far (horizontally) from the arena point and below the ledge
    public const float VaultRadius = 11.5f;
    public const float VaultHeadroom = 2.5f;
    // While part of the squad waits in the opened Vault, preparation doesn't run below this,
    // for at most the budget per preparation, so stragglers can join before the timer runs out
    public const float VaultGatherHoldSeconds = 10f;
    public const float VaultGatherBudgetSeconds = 30f;
    public static bool HoldsPreparation(int inside, int alive, float remainingSeconds, int budgetTicks) =>
        inside > 0 && inside < alive && budgetTicks > 0 && remainingSeconds < VaultGatherHoldSeconds;
    // Extraction: the squad gathers this close to the shuttle for this long
    public const float ExtractionRadius = 7f;
    public const float ExtractionSeconds = 25f;
    public const float ExtractionContestRadius = 5f;

    private const int AllThree = (1 << 3) - 1;

    public static int Count(int mask)
    {
        int count = 0;
        for (int i = 0; i < 8; i++)
        {
            if ((mask & (1 << i)) != 0) count++;
        }
        return count;
    }

    public static bool AllLogs(int logs) => (logs & AllThree) == AllThree;

    // The device charges once power is back and the logs say what it is for
    public static bool CanCharge(bool powered, int logs, int charge) => powered && AllLogs(logs) && charge < ChargeRequired;

    public static bool CanDecode(int charge, bool decoded) => charge >= ChargeRequired && !decoded;

    // The first step not done yet (logs can be found before power; the tracker still shows power first).
    // Decoding the transmission opens the Vault, so there is no separate unlock step.
    public static QuestStep Step(bool powered, int logs, int charge, bool decoded, bool complete)
    {
        if (complete) return QuestStep.Complete;
        if (!powered) return QuestStep.RestorePower;
        if (!AllLogs(logs)) return QuestStep.RecoverLogs;
        if (charge < ChargeRequired) return QuestStep.ChargeDevice;
        if (!decoded) return QuestStep.DecodeTransmission;
        return QuestStep.DefeatPatientZero;
    }

    // How many steps the tracker shows (Complete is not one)
    public const int StepCount = (int)QuestStep.Complete;

    // Rushers, Brutes, Sentinels, Overloaders and Corruptors charge the device faster
    public static bool IsSpecial(InfectedKind kind) =>
        kind == InfectedKind.Rusher || kind == InfectedKind.Brute || kind == InfectedKind.Sentinel
        || kind == InfectedKind.Overloader || kind == InfectedKind.Corruptor;

    // Boarding requires the whole squad in the zone; enemy pressure halves its pace (every other tick)
    public static int NextExtractionTicks(int ticks, int gathered, int squad, bool contested, bool humanUp, int tick)
    {
        if (squad <= 0 || gathered != squad) return 0;
        if (!humanUp || (contested && (tick & 1) != 0)) return ticks;
        return ticks + 1;
    }

    public static bool InVault(Vector3 position, Vector3 arena)
    {
        float dx = position.x - arena.x, dz = position.z - arena.z;
        return dx * dx + dz * dz <= VaultRadius * VaultRadius && position.y < arena.y + VaultHeadroom;
    }

    public static bool AtExtraction(Vector3 position, Vector3 shuttle)
    {
        float dx = position.x - shuttle.x, dz = position.z - shuttle.z;
        return Math.Abs(position.y - shuttle.y) < 3f && dx * dx + dz * dz <= ExtractionRadius * ExtractionRadius;
    }

    public static bool TryParsePoint(string name, out QuestPointKind kind)
    {
        switch (name)
        {
            case "log": kind = QuestPointKind.Log; return true;
            case "calibrate": kind = QuestPointKind.Calibration; return true;
            case "device": kind = QuestPointKind.Device; return true;
            case "decode": kind = QuestPointKind.Decoder; return true;
            case "extract": kind = QuestPointKind.Extraction; return true;
            default: kind = QuestPointKind.Log; return false;
        }
    }
}
