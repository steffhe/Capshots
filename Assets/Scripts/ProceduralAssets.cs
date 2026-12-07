using System;
using UnityEngine;

// Stable resource keys for build-generated deterministic meshes and audio. Missing assets are
// intentional in source checkouts; every consumer retains its original procedural fallback.
public static class ProceduralAssets
{
    public const string Root = "GeneratedProcedural/v1/";
    public static string AudioKey(string name) => Root + "Audio/" + name.Replace('/', '_').Replace('\\', '_');
    public static string MeshKey(string name) => Root + "Meshes/" + name;

    public static AudioClip Audio(string name)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying) return null;
#endif
        return Resources.Load<AudioClip>(AudioKey(name));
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
        yield return PlasmaSounds.Hum;
        yield return PlasmaSounds.Stick;
        yield return PlasmaSounds.Throw;
        yield return PlasmaSounds.Boom;
        foreach (string area in new[] { "hangar", "machinery", "quarters", "hub", "labs", "reactor", "biodome", "cargo", "observatory", "vault" })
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
        steps = MatchMusic.BuildFacility();
        while (steps.MoveNext()) { }
        yield return MatchMusic.FacilityQuietClip;
        yield return MatchMusic.FacilityCombatClip;
    }

    public static System.Collections.Generic.IEnumerable<(string key, Mesh mesh)> GenerateMeshes()
    {
        foreach (GunDesign.Shape shape in Enum.GetValues(typeof(GunDesign.Shape)))
            yield return ("Gun_" + shape, GunParts.MeshOf(shape));
        yield return ("CapshotStar", CapshotBurst.StarMesh());
        yield return ("BeaconCylinder", BeaconPillar.Cylinder());
    }
#endif
}
