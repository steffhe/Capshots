using System.Collections.Generic;
using Fusion;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Editor only: "Capshots/Capture all map overviews". Enters Play Mode in the menu and, like a player
// starting practice, starts an offline match (no bots) on every map in the build in turn (not the menu
// or the Shooting Range): a map opened on its own has no session (Manager sends it back to the menu)
// and runtime-built maps only build in a match. Once ready, it renders the map's overview pose
// (or the map camera's best scouted view for a new map)
// (CaptureMapThumbnail.Render), leaves to the menu and starts the next. The queue lives in SessionState,
// so it survives the domain reload of entering Play Mode; the scene that was open comes back at the end.
[InitializeOnLoad]
internal static class CaptureMapOverviews
{
    private const string MenuPath = "Capshots/Capture all map overviews";
    private const string QueueKey = "Capshots.MapOverviews.Queue";
    // Only kept in the build for its index: the lobby is in the menu scene
    private const string OldLobbyScenePath = "Assets/Scenes/Match Lobby.unity";
    private const string ReturnKey = "Capshots.MapOverviews.Return";
    // Time for the menu or the map to settle (runtime-built geometry, lighting, scouting), and the most to wait
    private const double MenuSettleSeconds = 2.0, SettleSeconds = 4.0, GiveUpSeconds = 40.0;

    private enum Step { Menu, Starting, Capturing, Leaving }
    private static Step step;
    private static double stepAt = -1;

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
            if (path == Manager.RangeScenePath || path == LobbyRoom.ScenePath || path == OldLobbyScenePath) continue;
            maps.Add(i);
        }
        if (maps.Count == 0) return;
        SessionState.SetString(ReturnKey, SceneManager.GetActiveScene().path);
        Queue = maps;
        EditorSceneManager.OpenScene(SceneUtility.GetScenePathByBuildIndex(NetworkSession.MenuScene));
        EditorApplication.EnterPlaymode();
    }

    private static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.EnteredPlayMode)
        {
            Enter(Step.Menu);
            return;
        }
        if (change != PlayModeStateChange.EnteredEditMode) return;
        // Stopped by hand (or done): give up what's left and reopen the scene that was open
        Queue = new List<int>();
        string back = SessionState.GetString(ReturnKey, "");
        SessionState.EraseString(ReturnKey);
        if (!string.IsNullOrEmpty(back))
            EditorApplication.delayCall += () => EditorSceneManager.OpenScene(back);
    }

    private static void Enter(Step next)
    {
        step = next;
        stepAt = EditorApplication.timeSinceStartup;
    }

    private static void Tick()
    {
        if (!EditorApplication.isPlaying || stepAt < 0) return;
        List<int> queue = Queue;
        if (queue.Count == 0) return;
        double waited = EditorApplication.timeSinceStartup - stepAt;
        int index = queue[0];
        bool inMenu = SceneManager.GetActiveScene().buildIndex == NetworkSession.MenuScene;

        switch (step)
        {
            case Step.Menu:
                // The menu's lobby runner can stay up: a practice match starts its own
                if (!inMenu || NetworkSession.InSession || NetworkSession.LobbyJoining || waited < MenuSettleSeconds) return;
                Debug.Log($"Map overview {index}: starting a practice match");
                StartMatch(index);
                Enter(Step.Starting);
                return;

            case Step.Starting:
                if (Manager.Instance != null && SceneManager.GetActiveScene().buildIndex == index)
                {
                    Enter(Step.Capturing);
                    return;
                }
                if (waited < GiveUpSeconds) return;
                Debug.LogWarning($"Map overview {index}: the practice match didn't start; skipped");
                Next(queue);
                return;

            case Step.Capturing:
                if (waited < SettleSeconds) return;
                Manager manager = Manager.Instance;
                MapCamera director = manager != null && manager.mapcam != null ? manager.mapcam.GetComponent<MapCamera>() : null;
                Camera source = manager != null && manager.mapcam != null ? manager.mapcam.GetComponentInChildren<Camera>(true) : null;
                if (director != null && source != null &&
                    director.TryGetOverview(out Vector3 position, out Quaternion rotation))
                {
                    if (!CaptureMapThumbnail.Render(source, position, rotation, index, MapCamera.OverviewFov, director.OverviewFog))
                        Debug.LogWarning($"Map overview {index}: the render pipeline couldn't render it");
                }
                else if (waited < GiveUpSeconds) return;
                else Debug.LogWarning($"Map overview {index}: no map camera was ready after {GiveUpSeconds} s; skipped");
                Next(queue);
                return;

            case Step.Leaving:
                if (inMenu && !NetworkSession.InSession) Enter(Step.Menu);
                else if (waited > GiveUpSeconds) Enter(Step.Menu);
                return;
        }
    }

    // An offline match with no bots and nothing to win, named after its scene (NetworkSession.MapName)
    private static async void StartMatch(int index)
    {
        var properties = new Dictionary<string, SessionProperty>
        {
            ["mapname"] = System.IO.Path.GetFileNameWithoutExtension(SceneUtility.GetScenePathByBuildIndex(index)),
            ["mode"] = (int)MatchMode.FreeForAll,
            ["coop"] = 0,
            ["bots"] = 0,
            ["killcount"] = 0,
        };
        StartGameResult result = await NetworkSession.Practice(properties, index);
        if (!result.Ok) Debug.LogWarning($"Map overview {index}: couldn't start a practice match ({result.ShutdownReason})");
    }

    private static void Next(List<int> queue)
    {
        queue.RemoveAt(0);
        Queue = queue;
        if (queue.Count == 0)
        {
            Debug.Log($"Map overviews done: {CaptureMapThumbnail.Directory}");
            EditorApplication.ExitPlaymode();
            return;
        }
        NetworkSession.Leave();
        Enter(Step.Leaving);
    }
}
