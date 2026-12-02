using System;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// The Android app's launcher icon: the cap on its light-blue background (the game icon, GameIcon),
// as Android's own icon kinds, set on every Android build and when the editor loads with Android
// as the build target (as CI does):
//  - Adaptive (Android 8+, which crops icons to the launcher's shape): a plain light-blue background
//    layer and the cap alone, sized to sit inside the shape's safe zone (AppIcon/AndroidIcon*).
//  - Round: the cap on a light-blue disc.
//  - Legacy: GameIcon itself (the cap on its rounded square).
// The kinds are found by name through the generic PlatformIcon API, so this compiles without the
// Android module (for the tests and the WebGL and Windows builds). The layers are made from
// GameIcon.png by a script (see the PR that added them); remake them if the game icon changes.
[InitializeOnLoad]
public class AndroidAppIcons : IPreprocessBuildWithReport
{
    private const string Folder = "Assets/Textures/UI/AppIcon/";
    private const string Legacy = "Assets/Textures/UI/GameIcon.png";

    public int callbackOrder => 0;

    static AndroidAppIcons()
    {
        if (EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android) EditorApplication.delayCall += Apply;
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform == BuildTarget.Android) Apply();
    }

    [MenuItem("Capshots/Apply Android app icons")]
    public static void Apply()
    {
        Texture2D background = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "AndroidIconBackground.png");
        Texture2D foreground = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "AndroidIconForeground.png");
        Texture2D round = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "AndroidIconRound.png");
        Texture2D legacy = AssetDatabase.LoadAssetAtPath<Texture2D>(Legacy);
        if (background == null || foreground == null || round == null || legacy == null)
        {
            Debug.LogWarning("AndroidAppIcons: icon textures not found; the Android build keeps the default icon");
            return;
        }

        NamedBuildTarget android = NamedBuildTarget.Android;
        PlatformIconKind[] kinds = PlayerSettings.GetSupportedIconKindsForPlatform(BuildTargetGroup.Android);
        if (kinds == null || kinds.Length == 0) return; // no Android module
        foreach (PlatformIconKind kind in kinds)
        {
            string name = kind.ToString();
            PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(android, kind);
            foreach (PlatformIcon icon in icons)
            {
                if (name.IndexOf("Adaptive", StringComparison.OrdinalIgnoreCase) >= 0) icon.SetTextures(background, foreground);
                else if (name.IndexOf("Round", StringComparison.OrdinalIgnoreCase) >= 0) icon.SetTextures(round);
                else icon.SetTextures(legacy);
            }
            PlayerSettings.SetPlatformIcons(android, kind, icons);
        }
        Debug.Log("AndroidAppIcons: set the Android adaptive, round and legacy icons");
    }
}
