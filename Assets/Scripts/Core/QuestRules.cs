// Pure rules for the locations of Containment 09's operation, Operation: Patient Zero (Manager.CoopQuest.cs;
// the encounter chain itself is Core/OperationRules): the Reactor assault, the research logs, who
// counts as inside the Vault and gathered for extraction, and the map format ("o" lines). Shared by the
// host, every client's prompts and markers, and EditMode tests.
using System;
using UnityEngine;

// A quest location on the map ("o kind x y z"). Calibration is from older maps and is ignored.
// Conduits ring the Labs' device and trip during its stages.
public enum QuestPointKind : byte
{
    Log,
    Calibration,
    Device,
    Decoder,
    Extraction,
    Conduit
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

    // Three logs tell the story: two downloaded from terminals on the map, the third from the Warden
    public const int LogCount = 3;
    public const int MapLogPoints = 2;
    // How close to the device counts as defending it during a stage
    public const float ChargeRadius = 10f;
    public const float InteractReach = 2.5f;
    // The Vault: inside this far (horizontally) from the arena point and below the ledge
    public const float VaultRadius = 11.5f;
    public const float VaultHeadroom = 2.5f;
    // While part of the squad waits in the opened Vault, preparation doesn't run below this,
    // for at most the budget per preparation, so stragglers can join before the timer runs out
    public const float VaultGatherHoldSeconds = 10f;
    public const float VaultGatherBudgetSeconds = 30f;
    public static bool HoldsPreparation(int inside, int alive, float remainingSeconds, int budgetTicks) =>
        inside > 0 && inside < alive && budgetTicks > 0 && remainingSeconds < VaultGatherHoldSeconds;

    // Operation keeps its total hold time. Survival gets a shorter epilogue after the last wave.
    public const float SurvivalRelaySeconds = 12f;
    public const float SurvivalBoardSeconds = 4f;
    public const float OperationBoardSeconds = 8f;
    public const float RelayDistance = 26f;
    public const float MaxRelayPath = 65f;
    public const float ExtractionRadius = 7f;
    public const float ExtractionSeconds = OperationRules.ExtractionSeconds;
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

    // Charge is banked if everyone leaves to make a rescue.
    public static int NextRelayTicks(int ticks, bool standingInside, bool contested, int tick) =>
        !standingInside || (contested && (tick & 1) != 0) ? ticks : ticks + 1;

    // Boarding requires the whole squad in the zone; enemy pressure halves its pace (every other tick)
    public static int NextExtractionTicks(int ticks, int gathered, int squad, bool contested, bool humanUp, int tick)
    {
        if (squad <= 0 || gathered != squad) return 0;
        return NextRelayTicks(ticks, humanUp, contested, tick);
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
            case "conduit": kind = QuestPointKind.Conduit; return true;
            default: kind = QuestPointKind.Log; return false;
        }
    }
}
