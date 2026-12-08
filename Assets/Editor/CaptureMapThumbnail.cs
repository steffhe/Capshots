using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Editor only: map images (Resources/MapThumbnails/<build index>.png), shown on the create tab's map
// card, the voting cards, the pause menu and the loading screen. "Capture map voting thumbnail" saves
// the map camera's current view of the map open in Play Mode; "Capture all map overviews"
// (CaptureMapOverviews) does every map with its best vantage point. Both render through Render.
internal static class CaptureMapThumbnail
{
    private const string MenuPath = "Capshots/Capture map voting thumbnail";
    // Sharp enough to cover the loading screen
    internal const int Width = 1280, Height = 720;
    internal const string Directory = "Assets/Resources/MapThumbnails";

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
        Render(source, source.transform.position, source.transform.rotation, manager.gameObject.scene.buildIndex);
    }

    // Renders the map from this position with the source camera's settings (no players, guns, ragdolls
    // or overlay UI) and saves it as the map's image. False if the render pipeline can't do it.
    internal static bool Render(Camera source, Vector3 position, Quaternion rotation, int buildIndex, float? fieldOfView = null)
    {
        RenderTexture target = RenderTexture.GetTemporary(Width, Height, 24, RenderTextureFormat.ARGB32);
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
            camera.aspect = (float)Width / Height;
            if (fieldOfView.HasValue) camera.fieldOfView = fieldOfView.Value;
            camera.cullingMask &= ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Hitbox) |
                (1 << Layers.LocalGun) | (1 << Layers.Gun) | (1 << Layers.Ragdoll) | (1 << Layers.ReplayGun));
            camera.transform.SetPositionAndRotation(position, rotation);
            camera.GetUniversalAdditionalCameraData().renderPostProcessing =
                source.GetUniversalAdditionalCameraData().renderPostProcessing;

            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            if (!RenderPipeline.SupportsRenderRequest(camera, request)) return false;
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active = target;
            pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);

            System.IO.Directory.CreateDirectory(Directory);
            string path = $"{Directory}/{buildIndex}.png";
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.mipmapEnabled = false;
            importer.maxTextureSize = 2048;
            importer.SaveAndReimport();
            Debug.Log($"Saved map image at {path}");
            return true;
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
