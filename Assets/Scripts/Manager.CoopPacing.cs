// Outbreak pacing record, host only: when each wave starts and is cleared and when each Containment 09
// quest milestone happens (power, logs, the device, decoding, the Vault, extraction), as times from the
// start of the run. When the run ends the record goes to the log, and on desktop builds it is also
// appended to outbreak-pacing.txt in the persistent data folder, to tune quest and wave timings from
// real sessions. The host also keeps a Scrap ledger (Core/OutbreakEconomy's ScrapLedger) of what each
// preparation and wave earned and spent, by source and sink; it goes to the record and to the opt-in
// outbreak_economy telemetry event when a wave is cleared and when the run ends. Not networked: after a
// host migration the new host's record and ledger start from there (that wave is reported as partial).
using System.Collections.Generic;
using System.IO;
using System.Text;
using Fusion;
using UnityEngine;

public partial class Manager
{
    private const string PacingFile = "outbreak-pacing.txt";
    private readonly List<string> pacingLines = new List<string>();
    private float pacingStartedAt = -1f, pacingWaveStartedAt = -1f, pacingWaveSeconds = -1f;
    private readonly ScrapLedger scrapLedger = new ScrapLedger();
    // Whether this host has seen the ledger's whole preparation and wave (false after a migration)
    private bool scrapLedgerWhole;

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
        PacingMark(IsOperation ? $"{OperationRules.Name(ActiveEncounter).ToLowerInvariant()} started (threat {ThreatLevel}, {CoopSquadSize} survivors)"
            : $"wave {OutbreakWave} started ({CoopSquadSize} survivors{(CoopQuestWave ? ", Vault encounter" : "")})");
    }

    private void PacingWaveCleared()
    {
        if (!HasStateAuthority || Runner == null) return;
        string took = pacingWaveStartedAt >= 0f ? $" in {Mathf.RoundToInt(Runner.SimulationTime - pacingWaveStartedAt)} s" : "";
        PacingMark(IsOperation ? $"{OperationRules.Name(ActiveEncounter).ToLowerInvariant()} over{took}, objectives {OperationRules.ObjectivesDone(OperationProgress)}/{OperationRules.ObjectiveCount}"
            : $"wave {OutbreakWave} cleared{took}");
        pacingWaveSeconds = pacingWaveStartedAt >= 0f ? Runner.SimulationTime - pacingWaveStartedAt : -1f;
        pacingWaveStartedAt = -1f;
        // The final wave is reported with the run's end
        if (IsOperation || !WaveRules.IsFinalWave(OutbreakWave, OutbreakEndless || QuestComplete, OutbreakFinalWave)) ReportScrapLedger("");
    }

    // Host, as a run starts on this host: the ledger covers everything from here
    private void ScrapLedgerRunStarted()
    {
        scrapLedger.Clear();
        scrapLedgerWhole = true;
    }

    // Host: Scrap paid to a player (a bot or a person) from a source
    private void LedgerEarn(PlayerRef player, ScrapSource source, int amount) =>
        scrapLedger.Earn(source, amount, IsBotActor(player.PlayerId));

    private void LedgerSpend(PlayerRef player, ScrapSink sink, int amount) =>
        scrapLedger.Spend(sink, amount, IsBotActor(player.PlayerId));

    // outcome: empty for a cleared wave, else how the run ended
    private void ReportScrapLedger(string outcome)
    {
        if (!HasStateAuthority || !IsCoop) return;
        if (pacingWaveSeconds < 0f && pacingWaveStartedAt >= 0f) pacingWaveSeconds = Runner.SimulationTime - pacingWaveStartedAt;
        int humans = 0, bots = 0, bank = 0;
        foreach (KeyValuePair<PlayerRef, PlayerStats> entry in Stats)
        {
            if (IsBotActor(entry.Key.PlayerId)) bots++; else humans++;
            bank += entry.Value.Scrap;
        }
        var line = new StringBuilder($"scrap wave {OutbreakWave}{(scrapLedgerWhole ? "" : " (partial)")}: earned {scrapLedger.TotalEarned} (");
        for (int i = 0; i < ScrapLedger.SourceCount; i++)
            line.Append(i > 0 ? ", " : "").Append(((ScrapSource)i).ToString().ToLowerInvariant()).Append(' ').Append(scrapLedger.Earned((ScrapSource)i));
        line.Append($"), spent {scrapLedger.TotalSpent} (");
        for (int i = 0; i < ScrapLedger.SinkCount; i++)
            line.Append(i > 0 ? ", " : "").Append(((ScrapSink)i).ToString().ToLowerInvariant()).Append(' ').Append(scrapLedger.Spent((ScrapSink)i));
        line.Append($"), bots {scrapLedger.BotEarned}/{scrapLedger.BotSpent}, held {bank}, fund {FacilityFund}");
        PacingMark(line.ToString());
        Telemetry.OutbreakScrap(CurrentMapName(), OutbreakDifficulty.ToString(), OutbreakEndless, OutbreakWave, outcome,
            !scrapLedgerWhole, humans, bots, PowerRestored, pacingWaveSeconds, scrapLedger, bank, FacilityFund);
        scrapLedger.Clear();
        scrapLedgerWhole = true;
        pacingWaveSeconds = -1f;
    }

    private void PacingQuestEvent(QuestEvent questEvent)
    {
        switch (questEvent)
        {
            case QuestEvent.EncounterStarting: PacingMark("Patient Zero encounter starting"); break;
            case QuestEvent.ExtractionCalled: PacingMark("extraction called"); break;
        }
    }

    // Host, as the run ends
    private void FinishPacingRecord()
    {
        if (!HasStateAuthority || !IsCoop || pacingLines.Count == 0) return;
        string outcome = CoopExtracted ? "extracted" : OutbreakPhase == CoopPhase.Victory ? "victory" : "defeat";
        ReportScrapLedger(outcome);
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
