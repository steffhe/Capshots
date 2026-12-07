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
        try { Bake(); }
        catch (Exception e)
        {
            // Some headless build agents cannot create/read AudioClips. Do not make a release
            // depend on the optimization: remove incomplete generated assets and use the
            // original runtime generators. The explicit editor menu command still fails loudly.
            AssetDatabase.DeleteAsset("Assets/Resources/GeneratedProcedural");
            Debug.LogWarning("Capshots procedural baking unavailable; using runtime warmup: " + e);
        }
    }

    [MenuItem("Capshots/Performance/Bake procedural assets")]
    public static void Bake()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Bake procedural assets in edit mode.");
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
        foreach (var item in ProceduralAssets.GenerateMeshes())
        {
            string path = "Assets/Resources/" + ProceduralAssets.MeshKey(item.key) + ".asset";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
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
        Debug.Log("Capshots baked " + count + " procedural assets.");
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
