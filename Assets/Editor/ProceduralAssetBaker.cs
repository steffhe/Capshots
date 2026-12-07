using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Generate reproducible assets before player builds, including GameCI builds. PCM preserves
// the original sound and exact sample count (within 16-bit quantization). No binary assets are
// checked in; the procedural source remains authoritative.
public sealed class ProceduralAssetBaker : IPreprocessBuildWithReport
{
    public int callbackOrder => -100;
    public void OnPreprocessBuild(BuildReport report)
    {
        BakeAll(false);
    }

    [MenuItem("Capshots/Performance/Bake procedural assets")]
    public static void Bake() => BakeAll(true);

    private static void BakeAll(bool strict)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Bake procedural assets in edit mode.");
        var errors = new List<Exception>();
        // Headless agents may not support PCM readback. Keep mesh baking independent so
        // audio trouble never discards successful geometry and print assets.
        try { BakeAudio(); }
        catch (Exception e)
        {
            AssetDatabase.DeleteAsset("Assets/Resources/" + ProceduralAssets.Root + "Audio");
            errors.Add(e);
            Debug.LogWarning("Capshots audio baking unavailable; using runtime synthesis: " + e);
        }
        try { BakeMeshes(); }
        catch (Exception e)
        {
            AssetDatabase.DeleteAsset("Assets/Resources/" + ProceduralAssets.Root + "Meshes");
            AssetDatabase.DeleteAsset("Assets/Resources/" + ProceduralAssets.Root + "PrintOffsets");
            errors.Add(e);
            Debug.LogWarning("Capshots mesh baking unavailable; using runtime geometry: " + e);
        }
        try { BakeTextures(); }
        catch (Exception e)
        {
            AssetDatabase.DeleteAsset("Assets/Resources/" + ProceduralAssets.Root + "Textures");
            errors.Add(e);
            Debug.LogWarning("Capshots texture baking unavailable; using runtime generation: " + e);
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        if (strict && errors.Count > 0) throw new AggregateException(errors);
    }

    private static void BakeAudio()
    {
        var seen = new HashSet<string>();
        int count = 0;
        foreach (AudioClip clip in ProceduralAssets.GenerateAudio())
        {
            if (clip == null) throw new InvalidOperationException("A procedural audio generator returned null.");
            string path = "Assets/Resources/" + ProceduralAssets.AudioKey(clip.name) + ".wav";
            if (!seen.Add(path)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            WriteWave(clip, path);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            AudioImporter importer = AssetImporter.GetAtPath(path) as AudioImporter;
            if (importer == null) throw new InvalidOperationException("Audio import failed: " + path);
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.DecompressOnLoad;
            settings.compressionFormat = AudioCompressionFormat.PCM;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            importer.defaultSampleSettings = settings;
            importer.forceToMono = false;
            importer.loadInBackground = false;
            importer.SaveAndReimport();
            count++;
        }
        Debug.Log("Capshots baked " + count + " audio clips.");
    }

    private static void BakeMeshes()
    {
        int count = 0;
        // Remove obsolete keys when designs change, so old geometry does not enter the build.
        AssetDatabase.DeleteAsset("Assets/Resources/" + ProceduralAssets.Root + "Meshes");
        AssetDatabase.DeleteAsset("Assets/Resources/" + ProceduralAssets.Root + "PrintOffsets");
        Directory.CreateDirectory("Assets/Resources/" + ProceduralAssets.Root + "Meshes");
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (var item in ProceduralAssets.GenerateMeshes())
        {
            string path = "Assets/Resources/" + ProceduralAssets.MeshKey(item.key) + ".asset";
            Mesh copy = UnityEngine.Object.Instantiate(item.mesh);
            copy.name = item.mesh.name;
            copy.hideFlags = HideFlags.None;
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null) AssetDatabase.CreateAsset(copy, path);
            else
            {
                EditorUtility.CopySerialized(copy, existing);
                UnityEngine.Object.DestroyImmediate(copy);
                EditorUtility.SetDirty(existing);
            }
            count++;
        }
        foreach (var entry in ProceduralAssets.GeneratePrintOffsets())
        {
            string path = "Assets/Resources/" + ProceduralAssets.Root + "PrintOffsets/" + entry.key + ".json";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(new ProceduralAssets.PrintOffset { offset = entry.offset }));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        Debug.Log("Capshots baked " + count + " meshes plus cosmetic print offsets.");
    }

    private static void BakeTextures()
    {
        string folder = "Assets/Resources/" + ProceduralAssets.Root + "Textures";
        Directory.CreateDirectory(folder);
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        string path = folder + "/GlassCracks.asset";
        Texture2D generated = ProceduralAssets.GenerateGlassCrackTexture();
        generated.hideFlags = HideFlags.None;
        Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (existing == null) AssetDatabase.CreateAsset(generated, path);
        else
        {
            EditorUtility.CopySerialized(generated, existing);
            UnityEngine.Object.DestroyImmediate(generated);
            EditorUtility.SetDirty(existing);
        }
        Debug.Log("Capshots baked glass crack texture.");
    }

    private static void WriteWave(AudioClip clip, string path)
    {
        int count = checked(clip.samples * clip.channels);
        float[] samples = new float[count];
        if (!clip.GetData(samples, 0)) throw new InvalidOperationException("Could not read " + clip.name);
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(new[] { 'R', 'I', 'F', 'F' });
            writer.Write(36 + count * 2);
            writer.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)clip.channels);
            writer.Write(clip.frequency);
            writer.Write(clip.frequency * clip.channels * 2);
            writer.Write((short)(clip.channels * 2));
            writer.Write((short)16);
            writer.Write(new[] { 'd', 'a', 't', 'a' });
            writer.Write(count * 2);
            for (int i = 0; i < samples.Length; i++)
                writer.Write((short)Mathf.RoundToInt(Mathf.Clamp(samples[i], -1f, 1f) * 32767f));
        }
    }
}
