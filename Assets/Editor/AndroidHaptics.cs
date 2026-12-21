#if UNITY_ANDROID
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor.Android;

// The native vibrator service needs this normal install-time permission.
// Keep it independent of optional plugins and preserve custom manifest entries.
internal sealed class AndroidHaptics : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 0;

    public void OnPostGenerateGradleAndroidProject(string path)
    {
        string file = Path.Combine(path, "src", "main", "AndroidManifest.xml");
        var manifest = XDocument.Load(file);
        XNamespace android = "http://schemas.android.com/apk/res/android";
        const string permission = "android.permission.VIBRATE";
        if (manifest.Root.Elements("uses-permission").Any(e => (string)e.Attribute(android + "name") == permission)) return;
        manifest.Root.AddFirst(new XElement("uses-permission", new XAttribute(android + "name", permission)));
        manifest.Save(file);
    }
}
#endif
