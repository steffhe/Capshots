using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

// Shared world-space sign styling for Downtown's aerospace backdrop.
// The playable district is now authored in Resources/Maps/Downtown.txt.
public static class DowntownDistrict
{
    private static readonly Color Light = new Color(0.89f, 0.91f, 0.933f);

    internal static void WorldLabel(Transform parent, string label, Vector3 position, Quaternion rotation, float width, float height)
    {
        var go = new GameObject("District Sign " + label);
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(position, rotation);
        var text = go.AddComponent<TextMeshPro>();
        UITheme.SetWorldFont(text);
        text.text = label;
        text.fontStyle = FontStyles.Bold;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.rectTransform.sizeDelta = new Vector2(width, height);
        text.fontSizeMax = height * 10f;
        text.fontSizeMin = height * 0.5f;
        text.enableAutoSizing = true;
        text.overflowMode = TextOverflowModes.Truncate;
        text.color = Light;
        go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
    }
}
