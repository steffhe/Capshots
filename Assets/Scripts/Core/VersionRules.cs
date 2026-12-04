using System.Text.RegularExpressions;

// Release version comparison for the menu's update check (Launcher.UpdateCheck): a GitHub release tag
// (v0.3, v0.3.0, v0.3.0-beta.1, the CI's tag rule) against the running build's Application.version.
// Development builds (0.0.0-dev.<sha>) and anything that doesn't parse are never told to update.
public static class VersionRules
{
    private static readonly Regex Pattern = new Regex(@"^v?(\d+)\.(\d+)(?:\.(\d+))?(?:-(alpha|beta|rc)\.(\d+))?$");

    private struct Version
    {
        public int major, minor, patch;
        // 0 alpha, 1 beta, 2 rc, 3 a stable release (ranks above its own pre-releases)
        public int stage, stageNumber;
    }

    // True if the latest release tag is a newer version than the running one
    public static bool IsNewer(string latestTag, string current)
    {
        if (!TryParse(latestTag, out Version latest) || !TryParse(current, out Version mine)) return false;
        if (latest.major != mine.major) return latest.major > mine.major;
        if (latest.minor != mine.minor) return latest.minor > mine.minor;
        if (latest.patch != mine.patch) return latest.patch > mine.patch;
        if (latest.stage != mine.stage) return latest.stage > mine.stage;
        return latest.stageNumber > mine.stageNumber;
    }

    // The tag as shown to players: "v0.4.0"
    public static string Display(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return "";
        tag = tag.Trim();
        return tag.StartsWith("v") ? tag : "v" + tag;
    }

    private static bool TryParse(string text, out Version version)
    {
        version = default;
        if (string.IsNullOrEmpty(text)) return false;
        Match match = Pattern.Match(text.Trim());
        if (!match.Success) return false;
        version.major = int.Parse(match.Groups[1].Value);
        version.minor = int.Parse(match.Groups[2].Value);
        version.patch = match.Groups[3].Success ? int.Parse(match.Groups[3].Value) : 0;
        switch (match.Groups[4].Value)
        {
            case "alpha": version.stage = 0; break;
            case "beta": version.stage = 1; break;
            case "rc": version.stage = 2; break;
            default: version.stage = 3; break;
        }
        version.stageNumber = match.Groups[5].Success ? int.Parse(match.Groups[5].Value) : 0;
        return true;
    }
}
