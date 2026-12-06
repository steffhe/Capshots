// Outbreak pacing record, host only: when each wave starts and is cleared and when each Containment 09
// quest milestone happens (power, logs, the device, decoding, the Vault, extraction), as times from the
// start of the run. When the run ends the record goes to the log, and on desktop builds it is also
// appended to outbreak-pacing.txt in the persistent data folder, to tune quest and wave timings from
// real sessions. Not networked: after a host migration the new host's record starts from there.
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

public partial class Manager
{
    private const string PacingFile = "outbreak-pacing.txt";
    private readonly List<string> pacingLines = new List<string>();
    private float pacingStartedAt = -1f, pacingWaveStartedAt = -1f;

    private void PacingMark(string what)
    {
        if (!HasStateAuthority || Runner == null || !IsCoop) return;
        float now = Runner.SimulationTime;
        if (pacingStartedAt < 0f) pacingStartedAt = now;
        int seconds = Mathf.RoundToInt(now - pacingStartedAt);
        pacingLines.Add($"{seconds / 60:00}:{seconds % 60:00}  {what}");
    }

    private void PacingWaveStarted()
    {
        if (!HasStateAuthority || Runner == null) return;
        pacingWaveStartedAt = Runner.SimulationTime;
        PacingMark($"wave {OutbreakWave} started ({CoopSquadSize} survivors{(CoopQuestWave ? ", Vault encounter" : "")})");
    }

    private void PacingWaveCleared()
    {
        if (!HasStateAuthority || Runner == null) return;
        string took = pacingWaveStartedAt >= 0f ? $" in {Mathf.RoundToInt(Runner.SimulationTime - pacingWaveStartedAt)} s" : "";
        PacingMark($"wave {OutbreakWave} cleared{took}");
        pacingWaveStartedAt = -1f;
    }

    private void PacingQuestEvent(QuestEvent questEvent)
    {
        switch (questEvent)
        {
            case QuestEvent.Log: PacingMark($"research log {QuestRules.Count(QuestLogs)}/{QuestRules.LogCount}"); break;
            case QuestEvent.Charged: PacingMark("device charged"); break;
            case QuestEvent.Decoded: PacingMark("transmission decoded, Vault open"); break;
            case QuestEvent.EncounterStarting: PacingMark("Patient Zero encounter starting"); break;
            case QuestEvent.ExtractionCalled: PacingMark("extraction called"); break;
        }
    }

    // Host, as the run ends
    private void FinishPacingRecord()
    {
        if (!HasStateAuthority || !IsCoop || pacingLines.Count == 0) return;
        string outcome = CoopExtracted ? "extracted" : OutbreakPhase == CoopPhase.Victory ? "victory" : "defeat";
        PacingMark($"run over: {outcome}");
        var text = new StringBuilder();
        text.AppendLine($"Outbreak pacing  ·  {CurrentMapName()}  ·  {OutbreakDifficulty}{(OutbreakEndless ? " endless" : "")}  ·  {System.DateTime.Now:yyyy-MM-dd HH:mm}");
        foreach (string line in pacingLines) text.AppendLine("  " + line);
        Debug.Log(text.ToString());
#if !UNITY_WEBGL || UNITY_EDITOR
        try { File.AppendAllText(Path.Combine(Application.persistentDataPath, PacingFile), text.ToString() + "\n"); }
        catch (System.Exception e) { Debug.LogWarning("Couldn't save the pacing record: " + e.Message); }
#endif
        pacingLines.Clear();
    }
}
