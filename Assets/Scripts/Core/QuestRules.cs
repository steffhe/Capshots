// Pure rules for Containment 09's optional main quest, Operation: Patient Zero (Manager.CoopQuest.cs):
// the steps in order, research logs, corrupted cores dropped by special infected, calibration, charging
// the containment device, decoding the transmission, who counts as inside the Vault and gathered for
// extraction, and the Scrap each step pays the squad. Shared by the host (which validates and owns
// every step), every client's tracker and prompts, the map format ("o" lines) and EditMode tests.
// Steps are derived from networked state, never sent.
using System;
using UnityEngine;

public enum QuestStep : byte
{
    RestorePower,
    RecoverLogs,
    CollectCores,
    Calibrate,
    ChargeDevice,
    DecodeTransmission,
    OpenVault,
    DefeatPatientZero,
    Complete
}

// A quest location on the map ("o kind x y z")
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
    public const int CoreCount = 3;
    public const int CalibrationCount = 3;
    // Authored calibration order: Research Labs, Reactor, Biodome.
    public const int LabCalibrationKills = 5, BiodomeCalibrationPulses = 3;
    public const float ReactorCalibrationHold = 15f, CalibrationTimeout = 90f, BiodomePulseSeconds = 4f, CalibrationRadius = 9f;
    public static string CalibrationName(int index) => index == 0 ? "LAB SAMPLE ANALYSIS" : index == 1 ? "REACTOR STABILITY" : "BIODOME PURIFICATION";
    public static int CalibrationGoal(int index, int holdTicks) => index == 0 ? LabCalibrationKills : index == 1 ? holdTicks : BiodomeCalibrationPulses;
    public static bool CalibrationComplete(int index, int progress, int holdTicks) =>
        index >= 0 && index < CalibrationCount && progress >= CalibrationGoal(index, holdTicks);
    public static int CalibrationHoldProgress(int progress, bool present, bool contested) => present && !contested ? progress + 1 : progress;
    // Infected within this of the active terminal contest the Reactor hold and block Biodome pulses
    public const float CalibrationContestRadius = 4f;
    // Local reinforcements each calibration brings while a survivor is near its terminal
    public static int CalibrationReinforcements(int index) => index == 0 ? 7 : index == 1 ? 4 : 5;
    public static bool CanPulse(bool combat, int pulseWait, bool contested) => combat && pulseWait <= 0 && !contested;
    // Charge units from eliminations near the device; tougher targets contribute more.
    public const int ChargeRequired = 25;
    public const float ChargeRadius = 10f;
    public static int ChargeGain(InfectedKind kind)
    {
        if (kind == InfectedKind.EnergyNode) return 0;
        if (kind == InfectedKind.PatientZero) return 3;
        return IsSpecial(kind) ? 2 : 1;
    }
    public static int AddCharge(int charge, InfectedKind kind) =>
        Math.Min(ChargeRequired, Math.Max(0, charge) + ChargeGain(kind));
    public const float InteractReach = 2.5f;
    public const float CorePickupReach = 2f;
    public const float CoreLifetime = 40f;
    // Percent chance that a special infected killed after power is restored drops a core
    public const int CoreDropChance = 35;
    // Scrap to every player in the run, per step
    public const int LogScrap = 50;
    public const int CoreScrap = 50;
    public const int CalibrationScrap = 100;
    public const int DecodeScrap = 250;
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
    public const float EvacuationTravelSeconds = 90f;
    public static bool EvacuationArrived(int gathered, int living) => living > 0 && gathered == living;
    public const int CorePityKills = 3;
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

    public static bool AllCalibrated(int calibrated) => (calibrated & AllThree) == AllThree;

    public static bool CanCalibrate(bool powered, int logs, int cores) => powered && AllLogs(logs) && cores >= CoreCount;

    public static bool CanCharge(int calibrated, int charge) => AllCalibrated(calibrated) && charge < ChargeRequired;

    public static bool CanDecode(int charge, bool decoded) => charge >= ChargeRequired && !decoded;

    // The first step not done yet (logs can be found before power; the tracker still shows power first)
    public static QuestStep Step(bool powered, int logs, int cores, int calibrated, int charge, bool decoded,
        bool vaultOpen, bool complete)
    {
        if (complete) return QuestStep.Complete;
        if (!powered) return QuestStep.RestorePower;
        if (!AllLogs(logs)) return QuestStep.RecoverLogs;
        if (cores < CoreCount) return QuestStep.CollectCores;
        if (!AllCalibrated(calibrated)) return QuestStep.Calibrate;
        if (charge < ChargeRequired) return QuestStep.ChargeDevice;
        if (!decoded) return QuestStep.DecodeTransmission;
        if (!vaultOpen) return QuestStep.OpenVault;
        return QuestStep.DefeatPatientZero;
    }

    // Rushers, Brutes, Sentinels, Overloaders and Corruptors carry corrupted cores
    public static bool IsSpecial(InfectedKind kind) =>
        kind == InfectedKind.Rusher || kind == InfectedKind.Brute || kind == InfectedKind.Sentinel
        || kind == InfectedKind.Overloader || kind == InfectedKind.Corruptor;

    // roll: 0..99. One core lies on the floor at a time, and only while more are needed.
    public static bool DropsCore(InfectedKind kind, bool powered, int cores, bool coreOnFloor, int roll, int misses = 0) =>
        powered && IsSpecial(kind) && !coreOnFloor && cores < CoreCount && roll >= 0 && roll < 100 && (roll < CoreDropChance || misses >= CorePityKills - 1);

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
