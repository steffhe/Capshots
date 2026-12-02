using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Editor only: "Capshots/Capture all map overviews". Opens every map in the build (not the menu or
// the Shooting Range) in Play Mode in turn, waits for it to build itself and for the map camera to
// scout its vantage points (MapCamera.BestOverview: the view that shows the most of the map), renders
// that view (CaptureMapThumbnail.Render) and moves on. The queue lives in SessionState, so it survives
// the domain reloads of entering and leaving Play Mode. The scene that was open comes back at the end.
[InitializeOnLoad]
internal static class CaptureMapOverviews
{
    private const string MenuPath = "Capshots/Capture all map overviews";
    private const string QueueKey = "Capshots.MapOverviews.Queue";
    private const string ReturnKey = "Capshots.MapOverviews.Return";
    // Time for the map to settle (runtime-built geometry, lighting, scouting), and the most to wait
    private const double SettleSeconds = 4.0, GiveUpSeconds = 40.0;

    private static double enteredAt = -1;
    private static bool captured;

    static CaptureMapOverviews()
    {
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
        EditorApplication.update += Tick;
    }

    private static List<int> Queue
    {
        get
        {
            List<int> queue = new List<int>();
            foreach (string part in SessionState.GetString(QueueKey, "").Split(','))
                if (int.TryParse(part, out int index)) queue.Add(index);
            return queue;
        }
        set => SessionState.SetString(QueueKey, string.Join(",", value));
    }

    [MenuItem(MenuPath, true)]
    private static bool CanStart() => !EditorApplication.isPlayingOrWillChangePlaymode && Queue.Count == 0;

    [MenuItem(MenuPath)]
    private static void Start()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        List<int> maps = new List<int>();
        for (int i = 1; i < SceneManager.sceneCountInBuildSettings; i++)
        {
            string path = SceneUtility.GetScenePathByBuildIndex(i);
            if (path == Manager.RangeScenePath) continue;
            maps.Add(i);
        }
        if (maps.Count == 0) return;
        SessionState.SetString(ReturnKey, SceneManager.GetActiveScene().path);
        Queue = maps;
        OpenNext();
    }

    private static void OpenNext()
    {
        List<int> queue = Queue;
        if (queue.Count == 0)
        {
            string back = SessionState.GetString(ReturnKey, "");
            SessionState.EraseString(ReturnKey);
            if (!string.IsNullOrEmpty(back)) EditorSceneManager.OpenScene(back);
            Debug.Log($"Map overviews done: {CaptureMapThumbnail.Directory}");
            return;
        }
        EditorSceneManager.OpenScene(SceneUtility.GetScenePathByBuildIndex(queue[0]));
        EditorApplication.EnterPlaymode();
    }

    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (Queue.Count == 0) return;
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            enteredAt = EditorApplication.timeSinceStartup;
            captured = false;
        }
        else if (change == PlayModeStateChange.EnteredEditMode)
        {
            List<int> queue = Queue;
            queue.RemoveAt(0);
            Queue = queue;
            // Not from inside the callback: opening a scene while the mode change finishes can fail
            EditorApplication.delayCall += OpenNext;
        }
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying || captured || enteredAt < 0 || Queue.Count == 0) return;
        double waited = EditorApplication.timeSinceStartup - enteredAt;
        if (waited < SettleSeconds) return;

        int index = Queue[0];
        Manager manager = Manager.Instance;
        MapCamera director = manager != null && manager.mapcam != null ? manager.mapcam.GetComponent<MapCamera>() : null;
        Camera source = manager != null && manager.mapcam != null ? manager.mapcam.GetComponentInChildren<Camera>(true) : null;
        bool ready = director != null && source != null && director.BestOverview(out _, out _);
        if (!ready && waited < GiveUpSeconds) return;

        captured = true;
        if (ready && director.BestOverview(out Vector3 position, out Quaternion rotation))
        {
            if (!CaptureMapThumbnail.Render(source, position, rotation, index))
                Debug.LogWarning($"Map overview {index}: the render pipeline couldn't render it");
        }
        else Debug.LogWarning($"Map overview {index}: no map camera was ready after {GiveUpSeconds} s; skipped");
        EditorApplication.ExitPlaymode();
    }
}
