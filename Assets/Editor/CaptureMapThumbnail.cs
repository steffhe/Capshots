using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

internal static class CaptureMapThumbnail
{
    private const string MenuPath = "Capshots/Capture map voting thumbnail";

    [MenuItem(MenuPath, true)]
    private static bool CanCapture() => Application.isPlaying && Manager.Instance != null &&
        Manager.Instance.mapcam != null && Manager.Instance.gameObject.scene.buildIndex > 0;

    // Uses the game's map camera framing, excluding players and overlay UI.
    [MenuItem(MenuPath)]
    private static void Capture()
    {
        Manager manager = Manager.Instance;
        Camera source = manager.mapcam.GetComponentInChildren<Camera>(true);
        if (source == null) return;

        RenderTexture target = RenderTexture.GetTemporary(384, 216, 24, RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;
        GameObject rig = new GameObject("Map Thumbnail Camera");
        Texture2D pixels = null;
        try
        {
            Camera camera = rig.AddComponent<Camera>();
            camera.enabled = false;
            camera.CopyFrom(source);
            camera.enabled = false;
            camera.targetTexture = null;
            camera.aspect = 384f / 216f;
            camera.cullingMask &= ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) |
                (1 << Layers.LocalGun) | (1 << Layers.Gun) | (1 << Layers.Ragdoll) | (1 << Layers.ReplayGun));
            camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing =
                source.GetUniversalAdditionalCameraData().renderPostProcessing;

            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            if (!RenderPipeline.SupportsRenderRequest(camera, request)) return;
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active = target;
            pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);

            const string directory = "Assets/Resources/MapThumbnails";
            Directory.CreateDirectory(directory);
            string path = $"{directory}/{manager.gameObject.scene.buildIndex}.png";
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.mipmapEnabled = false;
            importer.SaveAndReimport();
            Debug.Log($"Saved map voting thumbnail at {path}");
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            if (pixels != null) Object.DestroyImmediate(pixels);
            Object.DestroyImmediate(rig);
        }
    }
}
