using UnityEngine;

// The clouds of the maps set by day (Downtown, Test Site 07, Office): one small tileable texture painted
// once, in the menu's warmup, so there is nothing to download. Resources/DaySky.hlsl turns it into lit,
// drifting clouds for the sky (Sky.shader) and for the windows that mirror it (MapWindow.shader).
// Set from MapLook. Local and cosmetic, on every peer.
public static class DayClouds
{
    private const int Size = 256;
    private static Texture2D texture;

    public static void Apply(Color top, Color horizon, Vector3 towardSun)
    {
        Shader.SetGlobalTexture("_DayCloudTex", Texture());
        // As numbers: a global colour isn't converted to linear the way a material's is
        Shader.SetGlobalVector("_DayTop", top.linear);
        Shader.SetGlobalVector("_DayHorizon", horizon.linear);
        Shader.SetGlobalVector("_DaySun", towardSun.normalized);
    }

    // r: the clouds' shape, g: the wisps along their edges, both spread evenly round 0.5
    internal static Texture2D Texture()
    {
        if (texture != null) return texture;
        float[] broad = MapSurface.Noise(41, 4, 4), wisps = MapSurface.Noise(43, 8, 4);
        float[] large = Puffs(47, 7), small = Puffs(53, 15);
        var pixels = new Color32[Size * Size];
        for (int i = 0; i < pixels.Length; i++)
        {
            float puff = large[i] * 0.65f + small[i] * 0.35f;
            float shape = 0.5f + (broad[i] - 0.5f) * 1.5f + (puff - 0.6f) * 0.55f;
            float fine = 0.5f + (wisps[i] - 0.5f) * 1.2f + (small[i] - 0.6f) * 0.5f;
            pixels[i] = new Color32((byte)(Mathf.Clamp01(shape) * 255f), (byte)(Mathf.Clamp01(fine) * 255f), 0, 255);
        }
        texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true, true) { name = "Day clouds" };
        texture.wrapMode = TextureWrapMode.Repeat;
        texture.filterMode = FilterMode.Trilinear;
        texture.anisoLevel = 4;
        texture.SetPixels32(pixels);
        texture.Apply(true, true);
        return texture;
    }

    // Round puffs from 0 to 1 that repeat at the edges: how near each pixel is to the closest of one
    // random point per cell
    private static float[] Puffs(int seed, int cells)
    {
        var random = new System.Random(seed);
        var points = new Vector2[cells * cells];
        for (int i = 0; i < points.Length; i++) points[i] = new Vector2((float)random.NextDouble(), (float)random.NextDouble());
        float[] near = new float[Size * Size];
        for (int y = 0; y < Size; y++)
        {
            float fy = y * cells / (float)Size;
            int cy = (int)fy;
            for (int x = 0; x < Size; x++)
            {
                float fx = x * cells / (float)Size;
                int cx = (int)fx;
                float best = 2f;
                for (int v = -1; v <= 1; v++)
                {
                    int row = (cy + v + cells) % cells * cells;
                    for (int u = -1; u <= 1; u++)
                    {
                        Vector2 p = points[row + (cx + u + cells) % cells];
                        float dx = cx + u + p.x - fx, dy = cy + v + p.y - fy, d = dx * dx + dy * dy;
                        if (d < best) best = d;
                    }
                }
                near[y * Size + x] = 1f - Mathf.Min(1f, Mathf.Sqrt(best));
            }
        }
        return near;
    }
}
