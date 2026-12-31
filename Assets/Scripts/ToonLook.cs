using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// The game's cel shading (Settings > Video > CEL SHADING): one strength for the whole look, full by default, 0 for
// the plain look. It is passed to every shader that includes Shaders/Toon.hlsl, and the shared materials made in
// code (drones, caps, props, scenery) move from URP Lit or Simple Lit to Resources/ToonSurface.shader and
// back as it leaves or reaches 0; FollowScene does the same for what a map's saved scene brought, and FollowGlass for its windows
// (Resources/ToonGlass.shader). Above half
// strength the materials that want one also get their ink outline, an extra draw each
// (ToonInkPass); not on Low quality, which also skips the drones' and props' reflections (GameSettings.LowDetail). Ultra's ambient occlusion only runs in the plain look. Local and cosmetic; runs on every machine, changes live.
public static class ToonLook
{
    private static readonly int StrengthId = Shader.PropertyToID("_CapshotsToon");
    private static readonly int LowDetailId = Shader.PropertyToID("_CapshotsLowDetail");

    private class Entry
    {
        public Material material;
        public bool swaps, ink;
        public Shader original; // back to this at 0
        public bool glass;
    }

    // Not cleared between plays: the materials are cached in statics of their own
    private static readonly List<Entry> entries = new List<Entry>();
    private static Shader lit, simple, toon, toonGlass;
    // The first glass that came, as Lit draws it
    private static Material plainGlass;
    // The scenes' own materials and the copies drawn instead, so no asset changes its shader
    private static readonly Dictionary<Material, Material> sceneCopies = new Dictionary<Material, Material>();

    private static Shader Lit => lit != null ? lit : (lit = Shader.Find("Universal Render Pipeline/Lit"));
    private static Shader Simple => simple != null ? simple : (simple = Shader.Find("Universal Render Pipeline/Simple Lit"));
    private static Shader Toon => toon != null ? toon : (toon = Resources.Load<Shader>("ToonSurface"));
    private static Shader ToonGlass => toonGlass != null ? toonGlass : (toonGlass = Resources.Load<Shader>("ToonGlass"));

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Begin()
    {
        Apply();
        // The editor keeps global shader values after play mode
        Application.quitting -= End;
        Application.quitting += End;
        ToonInkPass.Begin();
    }

    private static void End()
    {
        Shader.SetGlobalFloat(StrengthId, 0f);
        Shader.SetGlobalFloat(LowDetailId, 0f);
        ShowOcclusion(true);
        ToonInkPass.End();
    }

    // Strong enough for ink and the outlines in the players' colours (DroneBody)
    public static bool Inked => GameSettings.ToonStrength > 0.5f;
    public static bool Outlined => Inked && (off & Part.Outlines) == 0;

    // Parts of the look that the Performance Lab's cost test leaves out for a while (FpsCounter, F7)
    [System.Flags]
    public enum Part { None = 0, Outlines = 1, Ink = 2, Materials = 4, Shading = 8, All = 15 }

    private static readonly int FigureId = Shader.PropertyToID("_ClearCoatMask");
    private static Part off;
    public static Part Off
    {
        set
        {
            if (off == value) return;
            off = value;
            Apply();
        }
    }

    public static bool IsToon(Shader shader) => shader != null && toon != null && shader == toon;

    // Has a shared opaque material follow the setting from now on. ink: outlined at full strength; leave it
    // off for scenery, flat decals and meshes with loose faces, where the outline would tear.
    // figure: part of a drone, cap or gun and lit as one (Resources/ToonSurface.shader), as anything with an outline is.
    public static Material Follow(Material material, bool ink, bool figure = false)
    {
        if (material == null || material.renderQueue >= 3000) return material;
        // Lit itself ignores the value without its clear coat keyword
        if ((ink || figure) && material.HasProperty(FigureId)) material.SetFloat(FigureId, 1f);
        Add(material, Plain(material.shader) || IsToon(material.shader), ink, IsToon(material.shader) ? Lit : material.shader);
        return material;
    }

    // A map's window or glass wall, or a copy of one
    public static void FollowGlass(Material material)
    {
        if (material == null) return;
        bool drawn = toonGlass != null && material.shader == toonGlass;
        if (plainGlass == null && Plain(material.shader))
            plainGlass = new Material(material) { name = "Plain glass", hideFlags = HideFlags.HideAndDontSave };
        if (drawn || Plain(material.shader)) Add(material, true, false, drawn ? Lit : material.shader, true);
    }

    // Lit draws glass see-through only with these, and a material can lose them while it wears the drawn
    // shader, which has none of them: the glass was then gone
    private static readonly string[] GlassStates = { "_Surface", "_Blend", "_SrcBlend", "_DstBlend", "_SrcBlendAlpha", "_DstBlendAlpha", "_ZWrite" };

    private static void ClearGlass(Material material)
    {
        if (plainGlass == null) return;
        foreach (string state in GlassStates)
            if (material.HasProperty(state) && plainGlass.HasProperty(state)) material.SetFloat(state, plainGlass.GetFloat(state));
        material.shaderKeywords = plainGlass.shaderKeywords;
        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = plainGlass.renderQueue;
    }

    private static bool Plain(Shader shader) => shader != null && (shader == Lit || shader == Simple);

    // The solid materials a scene still has from its assets, once its map is dressed. Glass, lamps, cut-out
    // and special materials keep their own.
    public static void FollowScene(Scene scene)
    {
        var gone = new List<Material>();
        foreach (var pair in sceneCopies)
        {
            if (pair.Key != null && pair.Value != null) continue;
            if (pair.Value != null) Object.Destroy(pair.Value);
            gone.Add(pair.Key);
        }
        foreach (Material source in gone) sceneCopies.Remove(source);

        var known = new HashSet<Material>();
        foreach (Entry entry in entries) if (entry.material != null) known.Add(entry.material);
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            // Office's outdated bake, on its way out (OfficeMap.Build)
            if (!renderer.gameObject.activeInHierarchy && renderer.GetComponentInParent<OfficeBake>(true) != null) continue;
            Material[] shared = renderer.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < shared.Length; i++)
            {
                Material source = shared[i];
                if (source == null || known.Contains(source) || !Plain(source.shader) || source.renderQueue >= 2450
                    || source.IsKeywordEnabled("_EMISSION") || source.IsKeywordEnabled("_ALPHATEST_ON")) continue;
                if (!sceneCopies.TryGetValue(source, out Material copy))
                {
                    // The name stays: bullet impacts go by it
                    sceneCopies[source] = copy = Follow(new Material(source) { name = source.name }, false);
                    known.Add(copy);
                }
                shared[i] = copy;
                changed = true;
            }
            if (changed) renderer.sharedMaterials = shared;
        }
    }

    // A copy of a material that may already follow the setting
    public static void FollowLike(Material copy, Material source)
    {
        foreach (Entry entry in entries)
        {
            if (entry.material != source) continue;
            Add(copy, entry.swaps, entry.ink, entry.original, entry.glass);
            return;
        }
    }

    // Any material with an ink pass of its own
    public static void FollowInk(Material material) => Add(material, false, true, null);

    private static void Add(Material material, bool swaps, bool ink, Shader original, bool glass = false)
    {
        entries.RemoveAll(e => e.material == null || e.material == material);
        var entry = new Entry { material = material, swaps = swaps, ink = ink, original = original, glass = glass };
        entries.Add(entry);
        Apply(entry, GameSettings.ToonStrength);
    }

    public static void Apply()
    {
        float strength = GameSettings.ToonStrength;
        float shading = (off & Part.Shading) == 0 ? strength : 0f;
        Shader.SetGlobalFloat(StrengthId, shading);
        Shader.SetGlobalFloat(LowDetailId, GameSettings.LowDetail ? 1f : 0f);
        ShowOcclusion(shading <= 0f);
        entries.RemoveAll(e => e.material == null);
        foreach (Entry entry in entries) Apply(entry, strength);
    }

    // The cel shading's light never reads Ultra's ambient occlusion, which still cost a second drawing of the
    // whole scene (depth and normals) and a full-size blur. The features are on the pipeline assets, so the
    // editor gets them back on quitting (End).
    private static void ShowOcclusion(bool shown)
    {
        for (int level = 0; level < QualitySettings.count; level++)
        {
            if (!(QualitySettings.GetRenderPipelineAssetAt(level) is UniversalRenderPipelineAsset pipeline)) continue;
            foreach (ScriptableRendererData data in pipeline.rendererDataList)
            {
                if (data == null) continue;
                foreach (ScriptableRendererFeature feature in data.rendererFeatures)
                    if (feature is ScreenSpaceAmbientOcclusion && feature.isActive != shown) feature.SetActive(shown);
            }
        }
    }

    private static void Apply(Entry entry, float strength)
    {
        if (entry.swaps)
        {
            Shader drawn = entry.glass ? ToonGlass : Toon;
            Shader wanted = strength > 0f && (off & Part.Materials) == 0 && drawn != null && drawn.isSupported ? drawn : entry.original;
            if (wanted != null && entry.material.shader != wanted)
            {
                entry.material.shader = wanted;
                if (entry.glass && wanted == entry.original) ClearGlass(entry.material);
            }
        }
        // Only the drones' coloured lines (FollowInk) have no shader to go back to
        Part part = entry.original == null ? Part.Outlines : Part.Ink;
        bool affordable = part == Part.Outlines || !GameSettings.LowDetail;
        entry.material.SetShaderPassEnabled(ToonInkPass.LightMode, entry.ink && strength > 0.5f && affordable && (off & part) == 0);
    }
}
