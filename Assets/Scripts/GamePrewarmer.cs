using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Unity.Profiling;
using UnityEngine;

// Local presentation only. The shared queue starts in the menu and finishes before joining a
// session. Scene-local effects are prepared separately; no Fusion objects are spawned here.
public sealed class GamePrewarmer : MonoBehaviour
{
    private static GamePrewarmer instance;
    private readonly TaskCompletionSource<bool> completed = new TaskCompletionSource<bool>();
    private static readonly ProfilerMarker StepMarker = new ProfilerMarker("Capshots.Warmup.Step");
    private string stage = "SHARED ASSETS";
    private bool waiting;

    public static bool Ready => instance != null && instance.completed.Task.IsCompleted;

    public static void Begin()
    {
        if (instance != null) return;
        GameObject root = new GameObject("Game Prewarmer");
        DontDestroyOnLoad(root);
        instance = root.AddComponent<GamePrewarmer>();
        instance.StartCoroutine(instance.Run());
    }

    public static async Task BeforeMatch()
    {
        Begin();
        GamePrewarmer warmup = instance;
        if (warmup.completed.Task.IsCompleted) return;
        warmup.waiting = true;
        if (LoadingScreen.Visible) LoadingScreen.SetStatus("PREPARING " + warmup.stage);
        await warmup.completed.Task;
        if (LoadingScreen.Visible) LoadingScreen.SetStatus("CONNECTING / LOADING MAP");
        warmup.waiting = false;
    }

    private void Stage(string name)
    {
        stage = name;
        if (waiting && LoadingScreen.Visible) LoadingScreen.SetStatus("PREPARING " + name);
    }

    private static void Step(Action work)
    {
        try { using (StepMarker.Auto()) work(); }
        catch (Exception e) { Debug.LogWarning("Capshots warmup step skipped: " + e.Message); }
    }

    private IEnumerator Run()
    {
        // Let the menu paint before any synthesis or mesh construction.
        yield return null;
        float started = Time.realtimeSinceStartup;
        Stage("WEAPONS");
        foreach (GunDesign.Shape shape in Enum.GetValues(typeof(GunDesign.Shape)))
        {
            Step(() => GunParts.MeshOf(shape));
            yield return null;
        }
        foreach (GunDesign.Finish finish in Enum.GetValues(typeof(GunDesign.Finish)))
        {
            Step(() => GunParts.MaterialOf(finish));
            yield return null;
        }
        Stage("COMBAT AUDIO");
        Step(PlayerSounds.Prewarm);
        yield return null;
        Step(CapshotBurst.Prewarm);
        yield return null;
        IEnumerator audio = GameSfx.Prewarm();
        while (Advance(audio)) yield return null;
        Stage("DRONE VISUALS");
        Player prefab = Resources.Load<GameObject>("Player")?.GetComponent<Player>();
        if (prefab != null)
        {
            // Use the actual standing and crouching dimensions; cache keys include the face size
            // and combined mesh transforms. Never instantiate the networked player prefab itself.
            yield return WarmPose(prefab.standingCollider, prefab.standingColliderHead);
            yield return WarmPose(prefab.crouchingCollider, prefab.crouchingColliderHead);
        }
        Stage("GRAPHICS");
        // Captured variants can be shipped in Resources/CapshotsWarmup. Only warm the curated
        // collection, not all shaders (large memory and load-time cost on phones/browser).
        ShaderVariantCollection variants = Resources.Load<ShaderVariantCollection>("CapshotsWarmup");
        if (variants != null)
        {
            while (!variants.isWarmedUp)
            {
                bool done = true;
                Step(() => done = variants.WarmUpProgressively(8));
                if (done) break;
                yield return null;
            }
        }
        Stage("MUSIC");
        // Music generation is already sliced. Do not keep the initial join waiting on long
        // non-combat tracks: start this optional work only if there is time in the menu.
        completed.TrySetResult(true);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        Debug.Log($"Capshots shared warmup completed in {Time.realtimeSinceStartup - started:F2}s");
#endif
    }

    private static bool Advance(IEnumerator routine)
    {
        try { using (StepMarker.Auto()) return routine.MoveNext(); }
        catch (Exception e) { Debug.LogWarning("Capshots warmup iterator skipped: " + e.Message); return false; }
    }

    private static GameObject CopyVisual(GameObject source, Transform parent)
    {
        GameObject go = new GameObject(source.name);
        go.transform.SetParent(parent, false);
        go.transform.position = parent.position + source.transform.position;
        go.transform.rotation = source.transform.rotation;
        go.transform.localScale = source.transform.lossyScale;
        MeshFilter filter = source.GetComponent<MeshFilter>();
        if (filter != null) go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
        Renderer renderer = source.GetComponent<Renderer>();
        if (renderer != null) go.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
        return go;
    }

    private IEnumerator WarmPose(GameObject bodySource, GameObject headSource)
    {
        if (bodySource == null || headSource == null) yield break;
        GameObject root = new GameObject("Warmup visual");
        root.transform.SetParent(transform, false);
        root.SetActive(false);
        GameObject body = CopyVisual(bodySource, root.transform);
        GameObject head = CopyVisual(headSource, root.transform);
        DroneBody drone = null;
        Step(() => drone = DroneBody.Dress(body.transform, head.transform, Color.white, face: GameSettings.Face));
        yield return null;
        if (drone != null)
        {
            for (int face = 0; face < Faces.BotFaceCount; face++)
            {
                int id = face;
                Step(() => drone.SetFace(id));
                yield return null;
            }
        }
        // Keep the default/bot hats and current cosmetic ready without building every rare
        // cosmetic on low-memory devices. All shared meshes remain in their existing caches.
        var hats = new HashSet<int> { GameSettings.Hat };
        for (int hat = 0; hat < Hats.BotHatCount; hat++) hats.Add(hat);
        foreach (int hat in hats)
        {
            Step(() =>
            {
                PlayerCap cap = PlayerCap.Attach(head.transform, Color.white, false, hat);
                if (cap != null) Destroy(cap.gameObject);
            });
            yield return null;
        }
        Destroy(root);
    }

    public static IEnumerator PrepareMapEffects()
    {
        GameObject mark = Resources.Load<GameObject>("Bullethole");
        yield return ShotEffects.Prewarm(mark);
    }

    private void OnDestroy()
    {
        completed.TrySetResult(false);
        if (instance == this) instance = null;
    }
}
