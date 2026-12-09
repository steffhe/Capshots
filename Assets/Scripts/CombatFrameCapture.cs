// Development-only 30-second capture at the first active gameplay on each map, plus F8 for a manual run.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class CombatFrameCapture : MonoBehaviour
{
    private struct Events { public int Shots, Bursts; public bool Replay; }
    private struct Samples
    {
        public int Count;
        public double Milliseconds;
        public float Worst;
        public long MaxBytes;

        public void Add(float ms, long bytes)
        {
            Count++;
            Milliseconds += ms;
            Worst = Mathf.Max(Worst, ms);
            MaxBytes = System.Math.Max(MaxBytes, bytes);
        }
    }
    private static CombatFrameCapture instance;
    private readonly Events[] eventsByFrame = new Events[2];
    private readonly Samples[] groups = new Samples[5];
    private static readonly string[] labels = { "Other", "Gunfire", "Capshot", "Multiple capshots", "Replay start" };
    private ProfilerRecorder allocations;
    private bool capturing;
    private int firstFrame;
    private float started;
    private string map;
    private Manager capturedManager;
    private Manager lastAutomaticManager;
    private int matchNumber;
    private readonly float[] frameTimes = new float[8192];
    private int frameCount;
    private int spikes33, spikes50;
    private bool automatic;
    private int peakPickups, grenadeHitsAtStart, grenadeMissesAtStart, pickupHitsAtStart, pickupMissesAtStart, warmingFrames;

    public static void Shot() { if (instance != null && instance.capturing) instance.eventsByFrame[Time.frameCount & 1].Shots++; }
    public static void Burst() { if (instance != null && instance.capturing) instance.eventsByFrame[Time.frameCount & 1].Bursts++; }
    public static void Replay() { if (instance != null && instance.capturing) instance.eventsByFrame[Time.frameCount & 1].Replay = true; }

    private void Awake() => instance = this;

    private void Update()
    {
        if (!capturing)
        {
            Manager manager = Manager.Instance;
            if (manager == null) return;
            bool manual = Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame;
            bool newMap = manager != lastAutomaticManager && manager.CountsForSummary;
            if (!manual && !newMap) return;
            automatic = newMap;
            if (automatic)
            {
                lastAutomaticManager = manager;
                matchNumber++;
            }
            capturedManager = manager;
            map = manager.gameObject.scene.name;
            frameCount = spikes33 = spikes50 = peakPickups = warmingFrames = 0;
            grenadeHitsAtStart = PlasmaGrenade.PoolHits;
            grenadeMissesAtStart = PlasmaGrenade.PoolMisses;
            pickupHitsAtStart = CapPickup.PoolHits;
            pickupMissesAtStart = CapPickup.PoolMisses;
            System.Array.Clear(groups, 0, groups.Length);
            System.Array.Clear(eventsByFrame, 0, eventsByFrame.Length);
            allocations = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            firstFrame = Time.frameCount;
            started = Time.realtimeSinceStartup;
            capturing = true;
            Debug.Log("Capshots frame capture started: " + map);
            return;
        }
        if (Time.frameCount == firstFrame) return;
        // Delta time describes the previous frame, including events after this component's Update.
        int previous = (Time.frameCount - 1) & 1;
        Events events = eventsByFrame[previous];
        eventsByFrame[previous] = default;
        int group = events.Replay ? 4 : events.Bursts > 1 ? 3 : events.Bursts == 1 ? 2 : events.Shots > 0 ? 1 : 0;
        float ms = Time.unscaledDeltaTime * 1000f;
        groups[group].Add(ms, allocations.Valid ? allocations.LastValue : 0L);
        if (ms > 0f && float.IsFinite(ms) && frameCount < frameTimes.Length) frameTimes[frameCount++] = ms;
        peakPickups = Mathf.Max(peakPickups,CapPickup.ActiveCount);
        if (GamePrewarmer.MapWarmupPending) warmingFrames++;
        if (ms > 33.33f) spikes33++;
        if (ms > 50f) spikes50++;
        if (Time.realtimeSinceStartup - started < 30f && capturedManager != null && Manager.Instance == capturedManager) return;
        var result = new System.Text.StringBuilder("Capshots frame capture: ").Append(map);
        result.Append(automatic ? " / automatic match " : " / manual match ").Append(matchNumber);
        result.AppendFormat(" / {0:F1}s / spikes >33ms: {1}, >50ms: {2}", Time.realtimeSinceStartup - started, spikes33, spikes50);
        if (frameCount > 0)
        {
            FrameTimeStats.Summarize(frameTimes, frameCount, out float lowFps, out float p99);
            result.AppendFormat(" / 1% low {0:F1} FPS / p99 {1:F2} ms", lowFps, p99);
        }
        result.AppendFormat("\nWarmup: shared {0:F2}s / map {1:F2}s / {2} steps / {3} overlapping frames / {4} skipped steps", GamePrewarmer.SharedWarmupSeconds,GamePrewarmer.MapWarmupSeconds,GamePrewarmer.MapWarmupSteps,warmingFrames,GamePrewarmer.WarmupFailures);
        result.AppendFormat("\nEffects: peak pickups {0} / grenade pool hits {1} / misses {2}",peakPickups,PlasmaGrenade.PoolHits-grenadeHitsAtStart,PlasmaGrenade.PoolMisses-grenadeMissesAtStart);
        result.AppendFormat("\nPickup pool: hits {0} / misses {1}",CapPickup.PoolHits-pickupHitsAtStart,CapPickup.PoolMisses-pickupMissesAtStart);
        for (int i = 0; i < groups.Length; i++)
        {
            Samples s = groups[i];
            result.Append("\n").Append(labels[i]).Append(": ").Append(s.Count).Append(" frames");
            if (s.Count == 0) continue;
            result.AppendFormat(", mean {0:F2} ms, max {1:F2} ms", s.Milliseconds / s.Count, s.Worst);
            if (allocations.Valid && allocations.Count > 0) result.Append(", peak GC bytes ").Append(s.MaxBytes);
            else result.Append(", GC counter unavailable");
        }
        capturing = false;
        allocations.Dispose();
        Debug.Log(result.ToString());
    }

    private void OnDestroy()
    {
        if (capturing) allocations.Dispose();
        if (instance == this) instance = null;
    }
}
#endif
