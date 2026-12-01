using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// Static batching at load for maps built from many small prefabs (Test Site 07: about 1,000
// renderers and 2,300 material slots). Unity's build-time static batching is off for WebGL in the
// player settings, so without this every slot is its own draw call, again in the shadow pass.
// StaticBatchingUtility combines the scenery under the scene's "Map" object into shared buffers
// (sorted by material), so neighbouring objects with the same material draw together. Only readable
// meshes, and nothing under a BoundaryField (its force fields are its own). Combined objects can't
// move afterwards; nothing in these maps does. Local, cosmetic, on every peer.
public static class MapBatching
{
    // Scenes whose "Map" object is static scenery made of separate prefabs
    private static readonly HashSet<string> Scenes = new HashSet<string> { "Test Site 07" };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!Scenes.Contains(scene.name)) return;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            if (root.name == "Map") Combine(root);
        }
    }

    private static void Combine(GameObject root)
    {
        List<GameObject> parts = new List<GameObject>();
        foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>())
        {
            Mesh mesh = filter.sharedMesh;
            if (mesh == null || !mesh.isReadable) continue;
            if (!filter.TryGetComponent(out MeshRenderer renderer) || !renderer.enabled) continue;
            if (filter.GetComponentInParent<BoundaryField>() != null) continue;
            parts.Add(filter.gameObject);
        }
        if (parts.Count > 1) StaticBatchingUtility.Combine(parts.ToArray(), root);
    }
}
