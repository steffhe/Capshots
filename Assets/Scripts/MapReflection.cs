using UnityEngine;
using UnityEngine.Rendering;

// What shiny surfaces (guns, drones, metal caps, glass) mirror on a match map: a small, soft picture of
// its surroundings, painted on the processor when the map loads (MapLook), so there is nothing to
// download and it is the same at every quality level. Sky, horizon and ground colours, plus the Earth in
// space or rows of ceiling lamps indoors. Each smaller mip is painted blurrier, for rougher surfaces.
// Without it Unity mirrors a black cube. Local and cosmetic, on every peer.
public static class MapReflection
{
    public struct Surroundings
    {
        public Color sky, horizon, ground;
        // Indoors: how bright the ceiling lamps are (0: none), in their colour
        public Color lamp;
        public float lampStrength;
        // In space: the Earth, by direction and radius (radians, 0: none)
        public Vector3 planetDirection;
        public float planetSize;
        // How strongly everything mirrors it
        public float strength;
    }

    private const int Size = 64;
    private static readonly Color PlanetColor = new Color(0.42f, 0.62f, 0.90f);
    // The current map's; the last map's is destroyed with it
    private static Cubemap cube;

    public static void Apply(in Surroundings around)
    {
        if (cube != null) Object.Destroy(cube);
        cube = Paint(around);
        RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
        RenderSettings.customReflectionTexture = cube;
        RenderSettings.reflectionIntensity = around.strength;
    }

    private static Cubemap Paint(in Surroundings around)
    {
        var map = new Cubemap(Size, TextureFormat.RGBAHalf, true) { name = "Map Reflection", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        Color sky = around.sky.linear, horizon = around.horizon.linear, ground = around.ground.linear;
        Color lamp = around.lamp.linear * around.lampStrength, planet = PlanetColor.linear;
        Vector3 toPlanet = around.planetDirection.sqrMagnitude > 0f ? around.planetDirection.normalized : Vector3.up;
        for (int mip = 0; mip < map.mipmapCount; mip++)
        {
            int size = Mathf.Max(1, Size >> mip);
            float blur = Mathf.Pow(mip / (map.mipmapCount - 1f), 1.5f);
            var pixels = new Color[size * size];
            for (int face = 0; face < 6; face++)
            {
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        Vector3 d = Direction((CubemapFace)face, (x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                        Color c = Color.Lerp(horizon, sky, Mathf.Pow(Mathf.Clamp01(d.y), 0.6f));
                        float edge = 0.05f + 0.9f * blur;
                        c = Color.Lerp(c, ground, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(edge, -edge, d.y)));
                        if (around.lampStrength > 0f && d.y > 0.05f) c += lamp * Lamps(d, blur);
                        if (around.planetSize > 0f) c = Color.Lerp(c, planet, Disc(d, toPlanet, around.planetSize, blur));
                        c.a = 1f;
                        pixels[y * size + x] = c;
                    }
                }
                map.SetPixels(pixels, (CubemapFace)face, mip);
            }
        }
        map.Apply(false, true);
        return map;
    }

    // Lamp panels in rows across a ceiling, washing out to an even light with distance and blur
    private static float Lamps(Vector3 d, float blur)
    {
        const float average = 0.12f;
        float u = Mathf.Abs(Mathf.Repeat(d.x / d.y * 0.7f, 1f) - 0.5f), v = Mathf.Abs(Mathf.Repeat(d.z / d.y * 0.45f, 1f) - 0.5f);
        float panel = Mathf.InverseLerp(0.17f, 0.12f, u) * Mathf.InverseLerp(0.40f, 0.34f, v);
        float detail = Mathf.Clamp01(1f - blur * 4f) * Mathf.InverseLerp(0.12f, 0.35f, d.y);
        return Mathf.Lerp(average, panel, detail) * Mathf.InverseLerp(0.05f, 0.3f, d.y);
    }

    private static float Disc(Vector3 d, Vector3 toward, float radius, float blur)
    {
        float soft = 0.04f + 1.1f * blur;
        float angle = Mathf.Acos(Mathf.Clamp(Vector3.Dot(d, toward), -1f, 1f));
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(radius + soft, radius - soft, angle)) * radius / (radius + soft * 0.5f);
    }

    // Unity's cube faces, with rows from the top down
    private static Vector3 Direction(CubemapFace face, float u, float v)
    {
        switch (face)
        {
            case CubemapFace.PositiveX: return new Vector3(1f, -v, -u).normalized;
            case CubemapFace.NegativeX: return new Vector3(-1f, -v, u).normalized;
            case CubemapFace.PositiveY: return new Vector3(u, 1f, v).normalized;
            case CubemapFace.NegativeY: return new Vector3(u, -1f, -v).normalized;
            case CubemapFace.PositiveZ: return new Vector3(u, -v, 1f).normalized;
            default: return new Vector3(-u, -v, -1f).normalized;
        }
    }
}
