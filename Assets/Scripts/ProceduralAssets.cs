using System;
using UnityEngine;

// Stable resource keys for build-generated deterministic meshes and audio. Missing assets are
// intentional in source checkouts; every consumer retains its original procedural fallback.
// A sound file placed in Assets/Resources/Audio/ under a clip's name (e.g. "Sniper Shot 0.wav")
// replaces that synthesized clip at runtime; the generated folder is rebuilt on every build.
public static class ProceduralAssets
{
    public const string Root = "GeneratedProcedural/v1/";
    public const string AudioOverrideRoot = "Audio/";
    public static string AudioKey(string name) => Root + "Audio/" + SafeName(name);
    private static string SafeName(string name) => name.Replace('/', '_').Replace('\\', '_');
    public static string MeshKey(string name) => Root + "Meshes/" + name;

    public static AudioClip Audio(string name)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) return null;
#endif
        AudioClip replacement = Resources.Load<AudioClip>(AudioOverrideRoot + SafeName(name));
        return replacement != null ? replacement : Resources.Load<AudioClip>(AudioKey(name));
    }

    [Serializable]
    public sealed class PrintOffset
    {
        public Vector3 offset;
    }

    public static bool TryPrintOffset(string key, out Vector3 offset)
    {
        offset = Vector3.zero;
        TextAsset asset = Resources.Load<TextAsset>(Root + "PrintOffsets/" + key);
        if (asset == null) return false;
        PrintOffset data;
        try { data = JsonUtility.FromJson<PrintOffset>(asset.text); }
        catch (ArgumentException) { return false; }
        if (data == null) return false;
        offset = data.offset;
        return true;
    }

    public static Texture2D Texture(string name)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) return null;
#endif
        return Resources.Load<Texture2D>(Root + "Textures/" + name);
    }

    public static Mesh Mesh(string name)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) return null;
#endif
        return Resources.Load<Mesh>(MeshKey(name));
    }

#if UNITY_EDITOR
    // Invoked by the editor baker in edit mode, never by gameplay. Keep the generators as the
    // source of truth so sounds are automatically regenerated when the project is built.
    public static System.Collections.Generic.IEnumerable<AudioClip> GenerateAudio()
    {
        foreach (AudioClip clip in PlayerSounds.AllClips()) yield return clip;
        foreach (AudioClip clip in GameSfx.Clips()) yield return clip;
        foreach (AudioClip clip in MenuAudio.UiClips()) yield return clip;
        yield return CapshotBurst.PopClip();
        yield return KillSpark.ZapClip();
        yield return OfficeGlass.CrackClip();
        yield return OfficeGlass.ShatterClip();
        yield return PlasmaSounds.Hum;
        yield return PlasmaSounds.Stick;
        yield return PlasmaSounds.Throw;
        yield return PlasmaSounds.Boom;
        foreach (string area in new[] { "hangar", "machinery", "quarters", "hub", "labs", "reactor", "biodome", "cargo", "observatory", "vault",
            "orbit", "downtown", "lunar", "office", "testsite" })
            yield return GameSfx.Ambience(area);
        var menu = new MenuMusic();
        var steps = menu.Build();
        while (steps.MoveNext()) { }
        yield return menu.Clip;
        var victory = new VictoryMusic();
        steps = victory.Build();
        while (steps.MoveNext()) { }
        yield return victory.Clip;
        var tension = new TensionMusic();
        steps = tension.Build();
        while (steps.MoveNext()) { }
        yield return tension.Clip;
        var tensionPeak = new TensionMusic(true);
        steps = tensionPeak.Build();
        while (steps.MoveNext()) { }
        yield return tensionPeak.Clip;
        steps = MatchMusic.BuildFacility();
        while (steps.MoveNext()) { }
        yield return MatchMusic.FacilityQuietClip;
        yield return MatchMusic.FacilityCombatClip;
        yield return MatchMusic.FacilityCriticalClip;
    }

    public static System.Collections.Generic.IEnumerable<(string key, Mesh mesh)> GenerateMeshes()
    {
        foreach (GunDesign.Shape shape in Enum.GetValues(typeof(GunDesign.Shape)))
            yield return ("Gun_" + shape, GunParts.MeshOf(shape));
        yield return ("CapshotStar", CapshotBurst.StarMesh());
        yield return ("BeaconCylinder", BeaconPillar.Cylinder());
        yield return (TownOutskirts.ReflectorKey, TownOutskirts.MakeDowntownReflector());
        yield return ("GlassShard", OfficeGlass.GenerateShardMesh());
        foreach (var item in PlayerCap.GenerateBakedMeshes()) yield return item;
        yield return (MoonSurface.MeshKey(Vector2.zero), MoonSurface.GetMesh(Vector2.zero, false));
        yield return (MoonSurface.MeshKey(new Vector2(70f, 60f)), MoonSurface.GetMesh(new Vector2(70f, 60f), false));
    }

    public static Texture2D GenerateGlassCrackTexture() => OfficeGlass.GenerateCrackTexture(true);

    public static System.Collections.Generic.IEnumerable<(string key, Vector3 offset)> GeneratePrintOffsets()
        => PlayerCap.BakedPrintOffsets();
#endif
}
