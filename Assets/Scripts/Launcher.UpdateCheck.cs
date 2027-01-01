using System.Collections;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

// The main menu's update check (desktop and Android builds, not the editor or the browser, which
// always serves the newest build): once per launch it asks GitHub for the latest release
// (repos/steffhe/capshots/releases/latest, pre-releases excluded) and compares its tag with
// Application.version (VersionRules). If this build is older, a banner on the home page names the new
// version, with a DOWNLOAD button that opens the release's file for this platform (the Windows zip or
// Android APK, else the release page) in the browser, and a close button. Players download and unzip
// it themselves. Managed Windows installs instead exit with a dedicated code; the external
// launcher waits for Unity to exit before checking/downloading/applying the update.
// Any failure (offline, rate limited, unexpected reply) just shows nothing.
public partial class Launcher
{
    // Contract with Launcher/Program.cs. Only the external launcher sets this argument.
    private const int ManagedUpdateExitCode = 42;
    private static bool ManagedWindowsInstall => Application.platform == RuntimePlatform.WindowsPlayer
        && System.Array.Exists(System.Environment.GetCommandLineArgs(), arg => arg == "--capshots-managed");

    private const string LatestReleaseUrl = "https://api.github.com/repos/steffhe/capshots/releases/latest";

    // Per launch, kept across menu visits: one request, and a closed banner stays closed
    private static bool updateChecked, updateDismissed;
    private static string updateVersion, updateUrl;

    private const float UpdateBottom = 72f;
    private RectTransform updateBanner;
    private Text updateText;
    private Button updateButton, updateClose;

    [System.Serializable]
    private class ReleaseAsset { public string name; public string browser_download_url; }
    [System.Serializable]
    private class Release { public string tag_name; public string html_url; public ReleaseAsset[] assets; }

    private static bool UpdateCheckSupported => !Application.isEditor && !Browser.IsBrowser
        && Application.platform != RuntimePlatform.WebGLPlayer;

    private void StartUpdateCheck()
    {
        if (!UpdateCheckSupported) return;
        if (updateChecked) RefreshUpdateBanner();
        else StartCoroutine(CheckForUpdate());
    }

    private IEnumerator CheckForUpdate()
    {
        updateChecked = true;
        using (UnityWebRequest request = UnityWebRequest.Get(LatestReleaseUrl))
        {
            request.SetRequestHeader("Accept", "application/vnd.github+json");
            request.timeout = 10;
            yield return request.SendWebRequest();
            if (request.result != UnityWebRequest.Result.Success) yield break;
            Release release;
            try { release = JsonUtility.FromJson<Release>(request.downloadHandler.text); }
            catch (System.Exception) { yield break; }
            if (release == null || !VersionRules.IsNewer(release.tag_name, Application.version)) yield break;
            // A public release may be visible before CI finishes publishing its updater feed.
            if (ManagedWindowsInstall && (release.assets == null ||
                !System.Array.Exists(release.assets, asset => asset != null && asset.name == "releases.win.json")))
                yield break;
            updateVersion = VersionRules.Display(release.tag_name);
            updateUrl = DownloadUrl(release);
        }
        RefreshUpdateBanner();
    }

    // This platform's file from the release, else the release page; only ever a github.com link
    private static string DownloadUrl(Release release)
    {
        string suffix = Application.platform == RuntimePlatform.Android ? "-Android.apk"
            : Application.platform == RuntimePlatform.WindowsPlayer ? "-Windows.zip" : null;
        if (suffix != null && release.assets != null)
        {
            foreach (ReleaseAsset asset in release.assets)
            {
                if (asset != null && asset.name != null && asset.name.EndsWith(suffix) && IsGitHubLink(asset.browser_download_url))
                    return asset.browser_download_url;
            }
        }
        return IsGitHubLink(release.html_url) ? release.html_url : "https://github.com/steffhe/capshots/releases/latest";
    }

    private static bool IsGitHubLink(string url) => !string.IsNullOrEmpty(url) && url.StartsWith("https://github.com/");

    // Bottom right of the home page, above the input hints and version
    private void BuildUpdateBanner(RectTransform chrome)
    {
        Image panel = UITheme.NewImage("Update Banner", chrome, UITheme.Panel, UITheme.ControlRadius);
        updateBanner = panel.rectTransform;
        UITheme.Place(updateBanner, new Vector2(1f, 0f), new Vector2(-32f, UpdateBottom), new Vector2(ProfileCardWidth, 60f));

        Image accent = UITheme.NewImage("Accent", updateBanner, UITheme.Reward, 0f);
        UITheme.Place(accent.rectTransform, new Vector2(0f, 0.5f), new Vector2(2f, 0f), new Vector2(4f, 44f));

        Text heading = UITheme.NewText("Heading", updateBanner, UITheme.MenuCaptionSize, UITheme.Reward, TextAnchor.UpperLeft);
        heading.text = "UPDATE AVAILABLE";
        UITheme.Place(heading.rectTransform, new Vector2(0f, 1f), new Vector2(20f, -10f), new Vector2(220f, 18f));
        updateText = UITheme.NewText("Version", updateBanner, UITheme.MenuLabelSize, UITheme.TextColor, TextAnchor.LowerLeft);
        UITheme.Place(updateText.rectTransform, new Vector2(0f, 0f), new Vector2(20f, 10f), new Vector2(220f, 24f));

        updateButton = UITheme.NewButton(updateBanner, ManagedWindowsInstall ? "UPDATE" : "DOWNLOAD", UITheme.ButtonStyle.Primary, () =>
        {
            if (ManagedWindowsInstall)
            {
                // The banner is only available on the home page, never in a match.
                Data.SaveProfile(myProfile);
                PlayerPrefs.Save();
                Application.Quit(ManagedUpdateExitCode);
            }
            else if (!string.IsNullOrEmpty(updateUrl)) Application.OpenURL(updateUrl);
        }, UITheme.MenuLabelSize, 40f);
        UITheme.Place((RectTransform)updateButton.transform, new Vector2(1f, 0.5f), new Vector2(-54f, 0f), new Vector2(136f, 40f));

        updateClose = UITheme.NewButton(updateBanner, "X", UITheme.ButtonStyle.Ghost, () =>
        {
            updateDismissed = true;
            RefreshUpdateBanner();
        }, UITheme.MenuLabelSize, 40f);
        UITheme.Place((RectTransform)updateClose.transform, new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(40f, 40f));

        updateBanner.gameObject.SetActive(false);
    }

    // Shown on the home page only, while there's a newer version and it hasn't been closed
    private void RefreshUpdateBanner()
    {
        if (updateBanner == null) return;
        bool show = shownScreen == 0 && !updateDismissed && !string.IsNullOrEmpty(updateVersion);
        if (show) updateText.text = $"{updateVersion}  ·  you have v{Application.version}";
        if (updateBanner.gameObject.activeSelf == show) return;
        updateBanner.gameObject.SetActive(show);
        WireProfileCardNavigation();
    }
}
