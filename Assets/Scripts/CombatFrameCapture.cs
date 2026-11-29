// Development-only 30-second capture for the browser build. F8 starts a run in a match.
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

    public static void Shot() { if (instance != null && instance.capturing) instance.eventsByFrame[Time.frameCount & 1].Shots++; }
    public static void Burst() { if (instance != null && instance.capturing) instance.eventsByFrame[Time.frameCount & 1].Bursts++; }
    public static void Replay() { if (instance != null && instance.capturing) instance.eventsByFrame[Time.frameCount & 1].Replay = true; }

    private void Awake() => instance = this;

    private void Update()
    {
        if (!capturing)
        {
            if (Keyboard.current == null || !Keyboard.current.f8Key.wasPressedThisFrame || Manager.Instance == null) return;
            map = Manager.Instance.gameObject.scene.name;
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
        groups[group].Add(Time.unscaledDeltaTime * 1000f, allocations.Valid ? allocations.LastValue : 0L);
        if (Time.realtimeSinceStartup - started < 30f && Manager.Instance != null && Manager.Instance.gameObject.scene.name == map) return;
        var result = new System.Text.StringBuilder("Capshots frame capture: ").Append(map);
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
