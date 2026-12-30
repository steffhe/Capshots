using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Editor only: map images (Resources/MapThumbnails/<build index>.png), shown on the create tab's map
// card, the voting cards, the pause menu and the loading screen. "Capture map voting thumbnail" saves
// the map camera's current view of the map open in Play Mode; "Capture all map overviews"
// (CaptureMapOverviews) does every map with its best vantage point. Both render through Render, with
// the Video settings the game has at that moment.
internal static class CaptureMapThumbnail
{
    private const string MenuPath = "Capshots/Capture map voting thumbnail";
    // 4K, to stay sharp as the loading screen's background. Rendered this many times larger and scaled
    // down, for clean ink lines
    internal const int Width = 3840, Height = 2160;
    private const int Supersample = 2;
    // The browser and phones get a smaller one, for the download and their memory
    private const int SmallSize = 2048;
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
    internal static bool Render(Camera source, Vector3 position, Quaternion rotation, int buildIndex, float? fieldOfView = null, float? fogDensity = null)
    {
        RenderTexture large = RenderTexture.GetTemporary(Width * Supersample, Height * Supersample, 24, RenderTextureFormat.ARGB32);
        RenderTexture target = RenderTexture.GetTemporary(Width, Height, 0, RenderTextureFormat.ARGB32);
        large.filterMode = FilterMode.Bilinear;
        RenderTexture previous = RenderTexture.active;
        GameObject rig = new GameObject("Map Thumbnail Camera");
        Texture2D pixels = null;
        float fog = RenderSettings.fogDensity;
        List<Renderer> hidden = new List<Renderer>();
        List<Light> dark = new List<Light>();
        try
        {
            if (fogDensity.HasValue) RenderSettings.fogDensity = fogDensity.Value;
            // The layers below hide the drones' bodies, but not their glow, thrusters, lights and warp-in
            List<Component> actors = new List<Component>();
            actors.AddRange(Object.FindObjectsByType<Player>(FindObjectsSortMode.None));
            actors.AddRange(Object.FindObjectsByType<WarpFlash>(FindObjectsSortMode.None));
            foreach (Component actor in actors)
            {
                foreach (Renderer part in actor.GetComponentsInChildren<Renderer>())
                    if (part.enabled) { part.enabled = false; hidden.Add(part); }
                foreach (Light light in actor.GetComponentsInChildren<Light>())
                    if (light.enabled) { light.enabled = false; dark.Add(light); }
            }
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

            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = large };
            if (!RenderPipeline.SupportsRenderRequest(camera, request)) return false;
            RenderPipeline.SubmitRenderRequest(camera, request);
            Graphics.Blit(large, target);
            RenderTexture.active = target;
            pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);

            System.IO.Directory.CreateDirectory(Directory);
            string path = $"{Directory}/{buildIndex}.png";
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            // The whole image: a sprite sheet keeps the rectangle of the size it was made for
            importer.spriteImportMode = SpriteImportMode.Single;
            // Smaller copies for the cards, which show it at a fraction of its size
            importer.mipmapEnabled = true;
            importer.ignoreMipmapLimit = true;
            importer.filterMode = FilterMode.Trilinear;
            importer.maxTextureSize = 4096;
            foreach (string platform in new[] { "Standalone", "WebGL", "Android" })
            {
                TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
                settings.overridden = platform != "Standalone";
                settings.maxTextureSize = settings.overridden ? SmallSize : 4096;
                importer.SetPlatformTextureSettings(settings);
            }
            importer.SaveAndReimport();
            Debug.Log($"Saved map image at {path}");
            return true;
        }
        finally
        {
            RenderSettings.fogDensity = fog;
            foreach (Renderer part in hidden) part.enabled = true;
            foreach (Light light in dark) light.enabled = true;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            RenderTexture.ReleaseTemporary(large);
            if (pixels != null) Object.DestroyImmediate(pixels);
            Object.DestroyImmediate(rig);
        }
    }
}
