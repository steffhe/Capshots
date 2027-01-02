using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Small pictures of the weapons, hats and faces for the Customize menu's cards, made by the game itself so
// they always match what's worn and need no image files:
//  - a face is drawn from its flat shapes (FaceDesigns, the normal mood): the glowing marks, cut-outs
//    and blush on the dark visor, seen from the front;
//  - a hat is rendered once off-screen (on its own layer, Layers.IconRender, far below the scene) on an
//    unseen head, from three-quarters in front and a little above, framed tight, on a clear background.
// Each is made the first time it's asked for and kept for the session. Local presentation only.
public static class CosmeticIcons
{
    private const int FaceWidth = 128, FaceHeight = 64, HatSize = 128;
    // The face screen's ellipse (FaceDesigns), a touch of margin round it
    private const float FaceMargin = 1.06f;
    private static readonly Color Visor = new Color(0.04f, 0.05f, 0.08f, 1f);
    private static readonly Color Blush = new Color(1f, 0.45f, 0.6f, 1f);
    // Out of the way of every map, below the floor
    private static readonly Vector3 StudioPosition = new Vector3(0f, -5000f, 0f);

    private static readonly Dictionary<int, Sprite> faces = new Dictionary<int, Sprite>();
    private static readonly Dictionary<int, Sprite> hats = new Dictionary<int, Sprite>();

    // One small GPU texture per form/finish used this session. No readback or camera left running.
    private static readonly Dictionary<(GunSatelliteLayout.Form, int), RenderTexture> weapons = new();

    public static Texture WeaponFinish(int id)
    {
        GameObject player = Resources.Load<GameObject>("Player");
        Weapon weapon = player != null ? player.GetComponent<Weapon>() : null;
        if (weapon == null || weapon.loadout == null || weapon.loadout.Length == 0) return null;
        int slot = Mathf.Clamp(weapon.PreferredStartingSlot, 0, weapon.loadout.Length - 1);
        Gun gun = weapon.loadout[slot];
        if (gun == null) return null;
        if (gun.prefab == null) return gun.image;
        try
        {
            Texture rendered = RenderFinish(gun, id);
            return rendered != null ? rendered : gun.image;
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("Weapon thumbnail unavailable: " + ex.Message);
            return gun.image;
        }
    }

    private static RenderTexture RenderFinish(Gun gun, int id)
    {
        var key = (GunSatelliteLayout.FormOf(gun), GunFinishes.Valid(id));
        if (weapons.TryGetValue(key, out RenderTexture cached) && cached != null && cached.IsCreated()) return cached;
        if (cached != null) Object.Destroy(cached);
        weapons.Remove(key);
        GameObject studio = new GameObject("Weapon finish studio");
        studio.transform.position = StudioPosition;
        Random.State random = Random.state;
        RenderTexture previous = RenderTexture.active;
        RenderTexture target = null;
        try
        {
            Random.InitState(47);
            GameObject model = Object.Instantiate(gun.prefab, studio.transform, false);
            model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            model.SetActive(true);
            foreach (Collider collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (LineRenderer line in model.GetComponentsInChildren<LineRenderer>(true)) line.enabled = false;
            if (GunModel.Build(model, gun) == null) return null;
            GunSatellites parts = GunSatellites.AttachToDisplay(studio.transform, model, gun, PlayerCap.LogoColor);
            parts.PoseForThumbnail(id);

            Camera camera = new GameObject("Weapon Icon Camera").AddComponent<Camera>();
            camera.transform.SetParent(studio.transform, false);
            camera.enabled = false;
            camera.cullingMask = 1 << Layers.IconRender;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.orthographic = true;
            camera.aspect = 1.6f;
            camera.useOcclusionCulling = false;
            camera.transform.rotation = Quaternion.LookRotation(new Vector3(-1f, -.23f, -.34f));
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;

            bool any = false;
            Bounds bounds = default;
            foreach (MeshRenderer renderer in studio.GetComponentsInChildren<MeshRenderer>())
            {
                if (!renderer.enabled || renderer.bounds.size.sqrMagnitude < .000001f) continue;
                renderer.gameObject.layer = Layers.IconRender;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                if (!any) bounds = renderer.bounds;
                else bounds.Encapsulate(renderer.bounds);
                any = true;
            }
            if (!any) return null;
            Vector3 ext = bounds.extents;
            float Extent(Vector3 axis) => Mathf.Abs(axis.x) * ext.x + Mathf.Abs(axis.y) * ext.y + Mathf.Abs(axis.z) * ext.z;
            camera.orthographicSize = 1.08f * Mathf.Max(Extent(camera.transform.up), Extent(camera.transform.right) / camera.aspect);
            float distance = ext.magnitude + 1f;
            camera.transform.position = bounds.center - camera.transform.forward * distance;
            camera.nearClipPlane = .01f;
            camera.farClipPlane = 2f * distance;
            target = new RenderTexture(224, 140, 16, RenderTextureFormat.ARGB32)
            {
                name = "Gun " + GunFinishes.Name(id), wrapMode = TextureWrapMode.Clamp
            };
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            if (!RenderPipeline.SupportsRenderRequest(camera, request) || !target.Create()) return null;
            RenderPipeline.SubmitRenderRequest(camera, request);
            weapons[key] = target;
            return target;
        }
        finally
        {
            Random.state = random;
            RenderTexture.active = previous;
            if (target != null && !weapons.ContainsKey(key)) Object.Destroy(target);
            Object.DestroyImmediate(studio);
        }
    }

    public static Sprite Face(int face)
    {
        if (faces.TryGetValue(face, out Sprite sprite) && sprite != null) return sprite;
        sprite = DrawFace(face);
        faces[face] = sprite;
        return sprite;
    }

    public static Sprite Hat(int hat)
    {
        if (hats.TryGetValue(hat, out Sprite sprite) && sprite != null) return sprite;
        sprite = RenderHat(hat);
        if (sprite != null) hats[hat] = sprite;
        return sprite;
    }

    #region Faces

    private struct Flat
    {
        public Vector2[] outline;
        public Rect bounds;
        public Color color;
        public int layer;
    }

    // The face's shapes, in the menu model's colours, rasterised over the visor with 2x2 samples a pixel
    private static Sprite DrawFace(int face)
    {
        Color glow = Color.Lerp(PlayerCap.LogoColor, Color.white, 0.65f);
        List<Flat> shapes = new List<Flat>();
        foreach (FaceShape s in FaceDesigns.Design(face, FaceMood.Normal, false))
        {
            if (s.outline == null || s.outline.Count < 3) continue;
            Vector2[] points = s.outline.ToArray();
            Rect bounds = Rect.MinMaxRect(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
            foreach (Vector2 p in points)
            {
                bounds.xMin = Mathf.Min(bounds.xMin, p.x); bounds.yMin = Mathf.Min(bounds.yMin, p.y);
                bounds.xMax = Mathf.Max(bounds.xMax, p.x); bounds.yMax = Mathf.Max(bounds.yMax, p.y);
            }
            Color color = s.ink == FaceInk.Dark ? Visor : s.ink == FaceInk.Blush ? Blush : glow;
            shapes.Add(new Flat { outline = points, bounds = bounds, color = color, layer = s.layer });
        }
        // Lower layers first, so a dark cut-out (a pupil) lands on the glow it cuts
        shapes.Sort((a, b) => a.layer.CompareTo(b.layer));

        Vector2 centre = FaceDesigns.ScreenCentre;
        Vector2 radii = new Vector2(FaceDesigns.ScreenRadii.x, FaceDesigns.ScreenRadii.y) * FaceMargin;
        Color32[] pixels = new Color32[FaceWidth * FaceHeight];
        for (int y = 0; y < FaceHeight; y++)
        {
            for (int x = 0; x < FaceWidth; x++)
            {
                Color sum = Color.clear;
                for (int sy = 0; sy < 2; sy++)
                {
                    for (int sx = 0; sx < 2; sx++)
                    {
                        float u = (x + 0.25f + sx * 0.5f) / FaceWidth * 2f - 1f, v = (y + 0.25f + sy * 0.5f) / FaceHeight * 2f - 1f;
                        // Seen from the front: the screen's x (towards the drone's left) is the picture's right
                        Vector2 p = centre + new Vector2(u * radii.x, v * radii.y);
                        float edge = Mathf.Pow(Mathf.Abs(u), 2.3f) + Mathf.Pow(Mathf.Abs(v), 2.3f);
                        if (edge > 1f) continue;
                        Color c = Visor;
                        foreach (Flat shape in shapes)
                            if (shape.bounds.Contains(p) && Inside(shape.outline, p)) c = shape.color;
                        sum += c;
                    }
                }
                pixels[y * FaceWidth + x] = sum * 0.25f;
            }
        }
        Texture2D texture = new Texture2D(FaceWidth, FaceHeight, TextureFormat.RGBA32, false)
        {
            name = "Face Icon " + face,
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
        };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0, 0, FaceWidth, FaceHeight), new Vector2(0.5f, 0.5f), 100f);
    }

    private static bool Inside(Vector2[] outline, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
        {
            Vector2 a = outline[i], b = outline[j];
            if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }

    #endregion

    #region Hats

    // The hat on a bare head (only the hat is drawn), lit from the front and above, photographed from
    // three-quarters in front, framed to its bounds
    private static Sprite RenderHat(int hat)
    {
        GameObject studio = new GameObject("Hat Icon Studio");
        studio.transform.position = StudioPosition;
        RenderTexture target = RenderTexture.GetTemporary(HatSize, HatSize, 24, RenderTextureFormat.ARGB32);
        RenderTexture previous = RenderTexture.active;
        try
        {
            Transform head = new GameObject("Head").transform;
            head.SetParent(studio.transform, false);
            head.localScale = Vector3.one * 0.7f;
            head.gameObject.layer = Layers.IconRender;
            PlayerCap cap = PlayerCap.Attach(head, PlayerCap.LogoColor, false, hat);
            if (cap == null) return null;
            Renderer[] parts = cap.GetComponentsInChildren<Renderer>(true);
            if (parts.Length == 0) return null;
            Bounds bounds = parts[0].bounds;
            foreach (Renderer r in parts)
            {
                r.gameObject.layer = Layers.IconRender;
                r.shadowCastingMode = ShadowCastingMode.Off;
                bounds.Encapsulate(r.bounds);
            }

            Light key = new GameObject("Key").AddComponent<Light>();
            key.transform.SetParent(studio.transform, false);
            key.type = LightType.Directional;
            key.transform.rotation = Quaternion.LookRotation(new Vector3(-0.4f, -0.6f, -1f));
            key.intensity = 1.3f;
            key.cullingMask = 1 << Layers.IconRender;
            key.shadows = LightShadows.None;

            Camera camera = new GameObject("Icon Camera").AddComponent<Camera>();
            camera.transform.SetParent(studio.transform, false);
            camera.enabled = false;
            camera.cullingMask = 1 << Layers.IconRender;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.clear;
            camera.fieldOfView = 24f;
            camera.aspect = 1f;
            float radius = Mathf.Max(0.05f, bounds.extents.magnitude);
            float distance = radius / Mathf.Sin(camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.02f;
            Vector3 view = new Vector3(0.55f, 0.42f, 1f).normalized;
            camera.transform.position = bounds.center + view * distance;
            camera.transform.LookAt(bounds.center);
            camera.nearClipPlane = Mathf.Max(0.01f, distance - radius * 2f);
            camera.farClipPlane = distance + radius * 2f;
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;

            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            if (!RenderPipeline.SupportsRenderRequest(camera, request)) return null;
            RenderPipeline.SubmitRenderRequest(camera, request);
            RenderTexture.active = target;
            Texture2D texture = new Texture2D(HatSize, HatSize, TextureFormat.RGBA32, false)
            {
                name = "Hat Icon " + hat,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            texture.ReadPixels(new Rect(0, 0, HatSize, HatSize), 0, 0);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, HatSize, HatSize), new Vector2(0.5f, 0.5f), 100f);
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(studio);
        }
    }

    #endregion
}
