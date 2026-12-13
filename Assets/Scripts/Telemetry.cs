using System;
using System.Collections.Generic;
using Unity.Services.Analytics;
using Unity.Services.Core;
using UnityEngine;
using UnityEngine.UnityConsent;

// Opt-in telemetry with Unity Gaming Services Analytics. Runs on every client, outside the network
// simulation (it only observes). Nothing is sent until the player agrees, in the one-time menu prompt
// or Settings > ACCOUNT; the consent is saved in PlayerPrefs and handed to Unity's consent API at
// startup and on every change. Events carry no names, chat or room codes, only the anonymous Unity
// player id that UGS adds. UnityServices itself is initialised by CloudProfile; events recorded
// before that (or offline) are dropped. Custom events must exist in the Unity dashboard's Event
// Manager with these parameters (docs/gameplay/ui-audio-visuals.md#telemetry):
// quickplay_result, connect_failed, host_migration, match_perf, menu_perf, range_step, match_end,
// sign_in, client_error, friend_action and outbreak_economy.
public class Telemetry : MonoBehaviour
{
    private const string ConsentKey = "telemetry.consent";
    private const float MenuSampleSeconds = 20f, CustomizeSampleSeconds = 10f, PromptDelay = 4f, PingInterval = 5f, MigrationGrace = 30f;

    private static Telemetry instance;
    private static readonly HashSet<string> reportedErrors = new HashSet<string>();

    public static bool Asked => PlayerPrefs.GetInt(ConsentKey, TelemetryRules.ConsentUnasked) != TelemetryRules.ConsentUnasked;

    public static bool Enabled
    {
        get => PlayerPrefs.GetInt(ConsentKey, TelemetryRules.ConsentUnasked) == TelemetryRules.ConsentGranted;
        set
        {
            PlayerPrefs.SetInt(ConsentKey, value ? TelemetryRules.ConsentGranted : TelemetryRules.ConsentDenied);
            PlayerPrefs.Save();
            ApplyConsent();
        }
    }

    private static bool Ready => Enabled && UnityServices.State == ServicesInitializationState.Initialized;

    // Frame-time histograms: the current match, the main menu and Customize
    private class FrameSample
    {
        public readonly int[] Bins = new int[TelemetryRules.FrameBins];
        public int Frames;
        public float Seconds;
        public bool Sent;

        public void Add(float ms)
        {
            Bins[TelemetryRules.FrameBin(ms)]++;
            Frames++;
            Seconds += ms / 1000f;
        }

        public void Clear()
        {
            Array.Clear(Bins, 0, Bins.Length);
            Frames = 0;
            Seconds = 0f;
            Sent = false;
        }
    }

    private readonly FrameSample matchFrames = new FrameSample(), menuFrames = new FrameSample(), customizeFrames = new FrameSample();

    // The match being followed (survives a host migration, which replaces the Manager)
    private Manager trackedManager;
    private bool tracking, matchReported;
    private string matchMode, matchMap;
    private bool matchPractice;
    private float matchStarted, nextPing, menuSince, lostAt = -1f;
    private string matchSession = "";
    private double pingSum;
    private int pingCount;
    private bool promptShown;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Telemetry");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<Telemetry>();
        ApplyConsent();
        Application.logMessageReceived += OnLog;
    }

    // Unity's consent API: granted only after the player opted in; anything else is an explicit denial
    private static void ApplyConsent()
    {
        try
        {
            EndUserConsent.SetConsentState(new ConsentState
            {
                AnalyticsIntent = Enabled ? ConsentStatus.Granted : ConsentStatus.Denied,
                AdsIntent = ConsentStatus.Denied,
            });
        }
        catch (Exception e)
        {
            Debug.LogWarning("Telemetry consent unavailable: " + e.Message);
        }
    }

    #region Consent prompt

    // Once, on the main menu's home screen when nothing else is open
    private void UpdatePrompt()
    {
        Launcher launcher = Launcher.Instance;
        if (promptShown || Asked || launcher == null || !launcher.OnHomeScreen || MenuDialog.IsOpen)
        {
            menuSince = Time.unscaledTime;
            return;
        }
        // New players go through the welcome and their first Quick Play before being asked
        if (Launcher.myProfile == null || (Launcher.myProfile.newPlayerFlow && !Launcher.myProfile.offeredQuickPlay)) return;
        if (Time.unscaledTime - menuSince < PromptDelay) return;
        promptShown = true;
        MenuDialog.Open("Help improve Capshots",
            "Share anonymous reports about errors, connection problems and frame rate? No names, chat or room codes are sent. You can change this any time in Settings > Account.",
            "SHARE", UITheme.ButtonStyle.Primary, () => Enabled = true, "NO THANKS", () => Enabled = false);
    }

    #endregion

    private void Update()
    {
        UpdatePrompt();
        if (!Enabled) return;
        float ms = Time.unscaledDeltaTime * 1000f;
        UpdateMatch(ms);
        UpdateMenu(ms);
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) Flush();
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) Flush();
    }

    #region Matches

    private void UpdateMatch(float ms)
    {
        Manager manager = Manager.Instance;
        bool lost = tracking && !matchReported && trackedManager == null;
        if (lost)
        {
            // The Manager went away before the match ended. A host migration brings a new one for the
            // same match; otherwise (or if none comes) the player left early.
            if (NetworkSession.Migrating) lostAt = Time.unscaledTime;
            else if (lostAt < 0f || Time.unscaledTime - lostAt > MigrationGrace) EndLostMatch("left");
        }
        if (manager != null && !ReferenceEquals(manager, trackedManager) && manager.Runner != null
            && !manager.IsLobby && !manager.InRange && manager.CountsForSummary)
        {
            // A Manager from another room is a new match, even while a migration is carried
            string session = manager.Runner.SessionInfo.IsValid ? manager.Runner.SessionInfo.Name : "";
            if (!lost || !tracking || session != matchSession)
            {
                tracking = true;
                matchReported = false;
                matchStarted = Time.unscaledTime;
                matchFrames.Clear();
                pingSum = 0d;
                pingCount = 0;
            }
            lostAt = -1f;
            matchSession = session;
            matchMode = manager.mode.ToString();
            matchMap = manager.MapDisplayName;
            matchPractice = NetworkSession.IsPractice(manager.Runner);
            trackedManager = manager;
        }
        if (!tracking || matchReported || trackedManager == null) return;
        matchFrames.Add(ms);
        Fusion.NetworkRunner runner = trackedManager.Runner;
        if (runner != null && runner.IsRunning && !runner.IsServer && Time.unscaledTime >= nextPing)
        {
            nextPing = Time.unscaledTime + PingInterval;
            pingSum += runner.GetPlayerRtt(runner.LocalPlayer) * 1000d;
            pingCount++;
        }
    }

    // Manager.EndGame, on every machine
    public static void MatchEnded(bool won, int humans, int bots)
    {
        if (instance == null || !Enabled || !instance.tracking || instance.matchReported) return;
        instance.SendMatchEnd("finished", won, humans, bots);
        Flush();
    }

    private void EndLostMatch(string reason)
    {
        if (tracking && !matchReported) SendMatchEnd(reason, false, -1, -1);
        tracking = false;
        lostAt = -1f;
    }

    // reason: finished, left (the player left early) or host_left (a host migration failed or went back to the lobby)
    private void SendMatchEnd(string reason, bool won, int humans, int bots)
    {
        matchReported = true;
        float seconds = Time.unscaledTime - matchStarted;
        Send(new CustomEvent("match_end")
        {
            { "mode", matchMode ?? "" },
            { "map", matchMap ?? "" },
            { "finished", reason == "finished" },
            { "end_reason", reason },
            { "won", won },
            { "seconds", Mathf.RoundToInt(seconds) },
            { "humans", humans },
            { "bots", bots },
            { "practice", matchPractice },
        });
        if (matchFrames.Frames < 60) return;
        Send(new CustomEvent("match_perf")
        {
            { "mode", matchMode ?? "" },
            { "map", matchMap ?? "" },
            { "avg_fps", Round(TelemetryRules.AverageFps(matchFrames.Frames, matchFrames.Seconds)) },
            { "low_fps", Round(TelemetryRules.OnePercentLow(matchFrames.Bins, matchFrames.Frames)) },
            { "ping_ms", pingCount > 0 ? Mathf.RoundToInt((float)(pingSum / pingCount)) : -1 },
            { "quality", GameSettings.Quality },
            { "platform_name", Application.platform.ToString() },
            { "browser", Browser.IsBrowser },
        });
    }

    #endregion

    #region Menu frame rate

    // Once a session each: the main menu and Customize, while they're on screen
    private void UpdateMenu(float ms)
    {
        Launcher launcher = Launcher.Instance;
        if (launcher == null || LoadingScreen.Visible) return;
        bool customize = launcher.InCustomize;
        if (!customize && !launcher.OnHomeScreen) return;
        FrameSample sample = customize ? customizeFrames : menuFrames;
        if (sample.Sent) return;
        sample.Add(ms);
        if (sample.Seconds < (customize ? CustomizeSampleSeconds : MenuSampleSeconds)) return;
        sample.Sent = true;
        Send(new CustomEvent("menu_perf")
        {
            { "screen", customize ? "customize" : "menu" },
            { "avg_fps", Round(TelemetryRules.AverageFps(sample.Frames, sample.Seconds)) },
            { "low_fps", Round(TelemetryRules.OnePercentLow(sample.Bins, sample.Frames)) },
            { "quality", GameSettings.Quality },
            { "platform_name", Application.platform.ToString() },
            { "browser", Browser.IsBrowser },
        });
    }

    #endregion

    #region Connections, range, sign-in

    // outcome: joined, hosted, bots (fell back to an offline match), cancelled or error
    public static void QuickPlay(string outcome, float seconds, Fusion.ShutdownReason reason)
    {
        Send(new CustomEvent("quickplay_result")
        {
            { "outcome", outcome },
            { "seconds", Round(seconds) },
            { "reason", outcome == "bots" || outcome == "error" ? reason.ToString() : "" },
        });
    }

    // kind: list, code, rejoin, host, practice or outbreak
    public static void ConnectFailed(string kind, Fusion.ShutdownReason reason)
    {
        Send(new CustomEvent("connect_failed")
        {
            { "kind", kind },
            { "reason", reason.ToString() },
        });
    }

    // continuesMatch: the same match carries on with the new host (not a return to the lobby)
    public static void HostMigration(bool ok, bool hosting, float seconds, string reason, bool continuesMatch)
    {
        if (instance != null)
        {
            if (ok && continuesMatch) instance.lostAt = Time.unscaledTime;
            else instance.EndLostMatch("host_left");
        }
        Send(new CustomEvent("host_migration")
        {
            { "ok", ok },
            { "hosting", hosting },
            { "seconds", Round(seconds) },
            { "reason", reason ?? "" },
        });
    }

    public static void RangeStep(int index, string name)
    {
        Send(new CustomEvent("range_step")
        {
            { "step_index", index },
            { "step_name", name },
        });
    }

    // A friends action (Friends): request, accept, decline, cancel, remove or join
    // Host, from Manager.ReportScrapLedger: one Outbreak preparation and wave's Scrap, earned by source
    // and spent by sink (outcome is empty for a cleared wave, else how the run ended)
    public static void OutbreakScrap(string map, string difficulty, bool endless, int wave, string outcome, bool partial,
        int humans, int bots, bool powered, float waveSeconds, ScrapLedger ledger, int held, int fund)
    {
        var e = new CustomEvent("outbreak_economy")
        {
            { "map", map ?? "" },
            { "difficulty", difficulty ?? "" },
            { "endless", endless },
            { "wave", wave },
            { "outcome", string.IsNullOrEmpty(outcome) ? "cleared" : outcome },
            { "partial", partial },
            { "humans", humans },
            { "bots", bots },
            { "powered", powered },
            { "seconds", waveSeconds >= 0f ? Mathf.RoundToInt(waveSeconds) : -1 },
            { "earned", ledger.TotalEarned },
            { "spent", ledger.TotalSpent },
            { "bot_earned", ledger.BotEarned },
            { "bot_spent", ledger.BotSpent },
            { "held", held },
            { "fund", fund },
        };
        for (int i = 0; i < ScrapLedger.SourceCount; i++) e.Add(ScrapLedger.Key((ScrapSource)i), ledger.Earned((ScrapSource)i));
        for (int i = 0; i < ScrapLedger.SinkCount; i++) e.Add(ScrapLedger.Key((ScrapSink)i), ledger.Spent((ScrapSink)i));
        Send(e);
    }

    public static void Friend(string action, bool ok)
    {
        Send(new CustomEvent("friend_action")
        {
            { "action", action },
            { "ok", ok },
        });
    }

    // method: guest, create, username or google
    public static void SignIn(string method, bool ok)
    {
        Send(new CustomEvent("sign_in")
        {
            { "method", method },
            { "ok", ok },
        });
    }

    #endregion

    #region Errors

    // The first time each distinct exception shows up in a session, a few per session at most
    private static void OnLog(string condition, string stackTrace, LogType type)
    {
        if (type != LogType.Exception || !Ready || reportedErrors.Count >= TelemetryRules.MaxErrorsPerSession) return;
        string errorType = TelemetryRules.ErrorType(condition);
        string frame = TelemetryRules.TopFrame(stackTrace);
        if (!reportedErrors.Add(errorType + "|" + frame)) return;
        Send(new CustomEvent("client_error")
        {
            { "error_type", errorType },
            { "frame", frame },
        });
    }

    #endregion

    private static float Round(float value) => Mathf.Round(value * 10f) / 10f;

    private static void Send(CustomEvent e)
    {
        if (!Ready) return;
        try
        {
            AnalyticsService.Instance.RecordEvent(e);
        }
        catch (Exception error)
        {
            Debug.LogWarning("Telemetry event dropped: " + error.Message);
        }
    }

    private static void Flush()
    {
        if (!Ready) return;
        try
        {
            AnalyticsService.Instance.Flush();
        }
        catch (Exception error)
        {
            Debug.LogWarning("Telemetry flush failed: " + error.Message);
        }
    }
}
