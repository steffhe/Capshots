// Bounded, local-only match and Outbreak combat history. Detailed counters run only during Performance Lab.
using Unity.Profiling;
using UnityEngine;

public partial class FpsCounter
{
    private struct Intervals
    {
        public int frames, spikes, stalls;
        public double ms;
        public float worst, worstAt;
        public bool worstGc;

        // Records when the worst frame came (seconds into the window) and whether a garbage
        // collection ran in it, to tell first-use hitches from collections
        public void Add(float duration, bool gc = false)
        {
            if (duration > worst) { worst = duration; worstAt = (float)(ms / 1000d); worstGc = gc; }
            frames++;
            ms += duration;
            if (duration > 1000f / 30f) spikes++;
            if (duration > 50f) stalls++;
        }

        public override string ToString() => frames == 0 || ms <= 0d ? "no samples" :
            $"{ms / 1000d:0.0}s, {1000d * frames / ms:0.0} FPS, {worst:0.0} ms max at {worstAt:0.0}s{(worstGc ? " (GC)" : "")}, {spikes} over 33 ms, {stalls} over 50 ms";
    }

    private struct CombatSample
    {
        public int wave, peakInfected;
        public Intervals timing;

        public override string ToString() =>
            $"wave/objective {wave}, peak {peakInfected} infected, {timing}";
    }

    private struct MatchSample
    {
        public string scene, role;
        public int number, players, quality, width, height, warmFrames;
        public long managed, allocated;
        public float initialScale;
        public Intervals opening, following, replay, finish, awards;
        public CombatSample latest, busiest;
        public bool inCombat;

        public void RecordCombat(int wave, float duration, bool gc)
        {
            if (!inCombat || wave != latest.wave)
                latest = new CombatSample { wave = wave };
            inCombat = true;
            latest.peakInfected = Mathf.Max(latest.peakInfected, InfectedDrone.All.Count);
            latest.timing.Add(duration, gc);
            if (latest.peakInfected >= busiest.peakInfected) busiest = latest;
        }

        public override string ToString() =>
            $"\n#{number} {scene} {role} | {players} players | {width}x{height} Q{quality} {initialScale:P0} | start managed {managed / 1048576d:0.0} MiB, Unity allocated {allocated / 1048576d:0.0} MiB" +
            $"\nOpening: {opening} ({warmFrames} during warmup) | following: {following}\nDeath replay: {replay}\nMatch finish and highlights: {finish}\nAwards and highlight intro: {awards}" +
            (latest.timing.frames == 0 ? "" : $"\nOutbreak latest: {latest}\nOutbreak busiest: {busiest}");
    }

    private readonly MatchSample[] matches = new MatchSample[3];
    private int matchesStarted;
    private Manager observed;
    private int lastObservedFrame = -1;
    private double observedAt;
    private int observedGcCount;
    private Intervals lookDelay, pressDelay, touchFrames, controllerFrames;
    private int touchSwitches;
    private bool previousTouch;

    // Only sampled by Performance Lab. Controller activity can overlap touch UI.
    private void SampleControls(float ms)
    {
        bool touch = TouchControls.UsingTouch;
        if (previousTouch != touch) touchSwitches++;
        previousTouch = touch;
        if (touch) touchFrames.Add(ms);
        if (TouchControls.GamepadInUse()) controllerFrames.Add(ms);
    }
    private Counter draws, passes, mainThread, gcBytes, materials;
    private bool workloadChanged;
    private string role;
    private int botCount;

    private static string Role(Manager manager)
    {
        if (manager == null)
        {
            var room = LobbyRoom.Current;
            if (room != null && room.Active) return room.IsHost ? "lobby host" : "lobby client";
            return MenuScenery.Turnable ? "customize" : "menu";
        }
        var runner = NetworkSession.Runner;
        if (runner == null || !runner.IsRunning) return "loading";
        return runner.IsSinglePlayer ? "practice" : runner.IsServer ? "host" : "client";
    }

    private static int Participants(Manager manager, out int bots)
    {
        bots = 0;
        if (manager != null)
        {
            foreach (var player in manager.playerInfo)
                if (Manager.IsBotActor(player.actor)) bots++;
            return manager.playerInfo.Count;
        }
        var room = LobbyRoom.Current;
        if (room == null || !room.Active) return 0;
        var members = room.StageState.members;
        foreach (var member in members)
            if (LobbyRoom.IsBot(member)) bots++;
        return members.Length;
    }

    private void TrackMatch()
    {
        var manager = Manager.Instance;
        if (manager == null) { observed = null; return; }
        if (!Application.isFocused || NetworkSession.MobileInputSuspended || !Browser.IsVisible || Pause.paused || manager.InRange) { lastObservedFrame = -1; return; }
        double now = Time.realtimeSinceStartupAsDouble;
        if (manager != observed)
        {
            if (!manager.CountsForSummary) return;
            observed = manager;
            matchesStarted++;
            matches[(matchesStarted - 1) % matches.Length] = new MatchSample
            {
                number = matchesStarted, scene = manager.gameObject.scene.name + " / " + manager.mode,
                role = Role(manager), players = manager.playerInfo.Count,
                width = Screen.width, height = Screen.height, quality = QualitySettings.GetQualityLevel(),
                initialScale = BrowserGraphics.RenderScale, managed = System.GC.GetTotalMemory(false),
                allocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()
            };
            lastObservedFrame = -1;
        }
        float ms = (float)((now - observedAt) * 1000d);
        bool consecutive = lastObservedFrame == Time.frameCount - 1;
        observedAt = now;
        lastObservedFrame = Time.frameCount;
        int gcCount = System.GC.CollectionCount(0);
        bool gc = gcCount != observedGcCount;
        observedGcCount = gcCount;
        if (!consecutive || ms <= 0f || !float.IsFinite(ms)) return;
        ref MatchSample sample = ref matches[(matchesStarted - 1) % matches.Length];
        if (manager.ShowingAwards) sample.awards.Add(ms, gc);
        else if (manager.MatchOver && manager.ShowingReplay) sample.finish.Add(ms, gc);
        else if (manager.IsReplaying) sample.replay.Add(ms, gc);
        if (!manager.CountsForSummary) return;
        if (manager.Object != null && manager.Object.IsValid && manager.CoopCombatActive && !manager.IsReplaying)
            sample.RecordCombat(manager.OutbreakWave, ms, gc);
        else if (!manager.IsReplaying) sample.inCombat = false;
        if (sample.opening.ms < 15000d)
        {
            sample.opening.Add(ms, gc);
            if (GamePrewarmer.MapWarmupPending) sample.warmFrames++;
        }
        else if (sample.following.ms < 15000d) sample.following.Add(ms, gc);
    }

    private string MatchHistory()
    {
        if (matchesStarted == 0) return "";
        var report = new System.Text.StringBuilder("\nRecent matches (up to 15 active seconds per opening/following window)");
        for (int i = Mathf.Max(0, matchesStarted - matches.Length); i < matchesStarted; i++)
            report.Append(matches[i % matches.Length].ToString());
        return report.ToString();
    }

    // Sample to local camera pose, excluding device polling and presentation.
    internal static void ViewApplied(double started)
    {
        if (instance == null || !instance.sampling || started <= 0d) return;
        instance.lookDelay.Add((float)((Time.realtimeSinceStartupAsDouble - started) * 1000d));
    }

    // First latched action in each input packet, not the hardware event timestamp.
    internal static void PressSubmitted(double started)
    {
        if (instance == null || !instance.sampling || started < instance.benchmarkStart) return;
        instance.pressDelay.Add((float)((Time.realtimeSinceStartupAsDouble - started) * 1000d));
    }

    private struct Counter
    {
        private ProfilerRecorder recorder;
        private double sum;
        private long peak;
        private int count;

        public void Begin(ProfilerCategory category, string name)
        {
            this = default;
            try { recorder = ProfilerRecorder.StartNew(category, name, 1); }
            catch (System.ArgumentException) { /* Counter unavailable on this player. */ }
        }

        public void Read()
        {
            if (!recorder.Valid || recorder.Count == 0) return;
            long value = recorder.LastValue;
            sum += value;
            peak = System.Math.Max(peak, value);
            count++;
        }

        public string Result(double divisor = 1d) => count == 0 || peak == 0 ? "n/a" :
            $"{sum / count / divisor:0.00}/{peak / divisor:0.00}";

        public void Stop()
        {
            if (recorder.Valid) recorder.Dispose();
            recorder = default;
        }
    }

    private void BeginCounters()
    {
        lookDelay = pressDelay = touchFrames = controllerFrames = default;
        previousTouch = TouchControls.UsingTouch;
        touchSwitches = 0;
        draws.Begin(ProfilerCategory.Render, "Draw Calls Count");
        passes.Begin(ProfilerCategory.Render, "SetPass Calls Count");
        mainThread.Begin(ProfilerCategory.Internal, "Main Thread");
        materials.Begin(ProfilerCategory.Memory, "Material Count");
        gcBytes.Begin(ProfilerCategory.Memory, "GC Allocated In Frame");
    }

    private void StopCounters()
    {
        draws.Stop();
        passes.Stop();
        mainThread.Stop();
        materials.Stop();
        gcBytes.Stop();
    }

    private string CounterReport() =>
        $"\nMean/peak where available | draws {draws.Result()} | SetPass {passes.Result()} | materials {materials.Result()} | main thread ms {mainThread.Result(1e6)} | GC allocation KiB {gcBytes.Result(1024)}" +
        $"\nTouch mode: {touchFrames.frames} frames, {touchSwitches} switches | controller activity: {controllerFrames.frames} frames" +
        $"\nTouch settings at report time: {GameSettings.TouchAssistNames[GameSettings.TouchAssist]} assist, auto-fire {GameSettings.TouchAutoFire}, gyro {GameSettings.TouchGyro}" +
            $"\nTouch mode frame timing: {touchFrames}\nController-active frame timing: {controllerFrames}" +
        (lookDelay.frames == 0 ? "" : $"\nLook sample to camera pose: {lookDelay.ms / lookDelay.frames:0.00} ms mean, {lookDelay.worst:0.00} ms max (excludes device and display)") +
        (pressDelay.frames == 0 ? "" : $"\nAction latch to Fusion input ({pressDelay.frames} packets): {pressDelay.ms / pressDelay.frames:0.00} ms mean, {pressDelay.worst:0.00} ms max (excludes device, network and display)") +
        $"\nShared warmup {GamePrewarmer.SharedWarmupSeconds:0.00}s | skipped steps this session {GamePrewarmer.WarmupFailures}" +
        (benchmarkManager == null ? "" : $" | map {GamePrewarmer.MapWarmupSeconds:0.00}s, {GamePrewarmer.MapWarmupBatches} batches, {GamePrewarmer.LiveMapSlices} live slices, peak slice {GamePrewarmer.PeakMapSliceMs:0.00} ms") +
        (workloadChanged ? "\nRole, participants or touch mode changed. Excluded from comparison history." : "");
}
