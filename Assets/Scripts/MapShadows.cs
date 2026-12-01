using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Cheaper sun shadows on maps built from many small props (Test Site 07): when the scene loads,
// scenery under its "Map" object smaller than SmallProp on every side stops casting shadows. Small
// shadows barely read at browser resolution but each is another draw in the shadow pass; buildings,
// walls and cover keep theirs. Local, cosmetic, on every peer.
public static class MapShadows
{
    // Largest side, in metres, of a part that no longer casts a shadow
    private const float SmallProp = 1.2f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Test Site 07") return;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name != "Map") continue;
            foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (renderer.shadowCastingMode != ShadowCastingMode.On) continue;
                Vector3 size = renderer.bounds.size;
                if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < SmallProp) renderer.shadowCastingMode = ShadowCastingMode.Off;
            }
        }
    }
}
