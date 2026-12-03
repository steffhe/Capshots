// Editor/build-time creation and Fusion registration of Outbreak's standalone enemy prefab.
// The committed prefab is complete (Fusion bakes and registers it on import); this rebuilds it
// only if it ever loses its NetworkObject, on editor load, before Play and before builds. No scene edits or Inspector wiring are required.
using Fusion;
using Fusion.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

[InitializeOnLoad]
public class OutbreakSetup : IPreprocessBuildWithReport
{
    private const string PrefabPath = "Assets/Resources/Infected Drone.prefab";
    public int callbackOrder => -100;

    static OutbreakSetup()
    {
        EditorApplication.delayCall += EnsurePrefab;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.ExitingEditMode) EnsurePrefab();
        };
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        EnsurePrefab();
        if (AssetDatabase.LoadAssetAtPath<NetworkObject>(PrefabPath) == null)
            throw new BuildFailedException("Outbreak enemy prefab could not be generated.");
    }

    [MenuItem("Capshots/Set Up Outbreak")]
    public static void EnsurePrefab()
    {
        if (EditorApplication.isPlaying || AssetDatabase.LoadAssetAtPath<NetworkObject>(PrefabPath) != null) return;
        GameObject root = new GameObject("Infected Drone");
        try
        {
            root.layer = Layers.RemotePlayer;
            root.AddComponent<NetworkObject>();
            root.AddComponent<NetworkTransform>();
            root.AddComponent<InfectedDrone>();
            CharacterController controller = root.AddComponent<CharacterController>();
            controller.height = 2f;
            controller.radius = 0.39f;
            controller.center = Vector3.up;
            controller.skinWidth = 0.05f;
            controller.stepOffset = 0.3f;
            controller.minMoveDistance = 0f;
            MakePart(root.transform, "Body", PrimitiveType.Capsule, new Vector3(0f, 0.9f, 0f), new Vector3(0.6f, 0.55f, 0.6f), false);
            MakePart(root.transform, "Head", PrimitiveType.Sphere, new Vector3(0f, 1.65f, 0f), Vector3.one * 0.7f, true);
            HitboxRoot hitboxes = root.AddComponent<HitboxRoot>();
            hitboxes.InitHitboxes();
            hitboxes.Offset = Vector3.up;
            hitboxes.BroadRadius = 1.2f;
            new NetworkObjectBakerEditTime().Bake(root);
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
        AssetDatabase.ImportAsset(PrefabPath, ImportAssetOptions.ForceSynchronousImport);
        NetworkProjectConfigUtilities.RebuildPrefabTable();
        AssetDatabase.SaveAssets();
        Debug.Log("Capshots: Outbreak enemy prefab generated and registered.");
    }

    private static void MakePart(Transform root, string name, PrimitiveType shape, Vector3 position, Vector3 scale, bool head)
    {
        GameObject part = GameObject.CreatePrimitive(shape);
        part.name = name;
        part.layer = Layers.RemotePlayer;
        part.transform.SetParent(root, false);
        part.transform.localPosition = position;
        part.transform.localScale = scale;
        Object.DestroyImmediate(part.GetComponent<Collider>());
        GameObject box = new GameObject("Hitbox");
        box.layer = Layers.Hitbox;
        if (head) box.tag = "Head";
        box.transform.SetParent(root, false);
        box.transform.localPosition = position;
        Hitbox hitbox = box.AddComponent<Hitbox>();
        hitbox.Type = head ? HitboxTypes.Sphere : HitboxTypes.Box;
        hitbox.SphereRadius = 0.35f;
        hitbox.BoxExtents = new Vector3(0.3f, 0.55f, 0.3f);
    }
}
