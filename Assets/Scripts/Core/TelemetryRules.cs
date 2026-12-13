using System;

// Pure helpers for the opt-in telemetry (Telemetry.cs): a fixed frame-time histogram, so a whole
// match can be summarised without keeping every frame, and the privacy-safe shape of an error
// report (exception type and top stack frame only, never the message, which can hold names).
public static class TelemetryRules
{
    // One-millisecond bins; the last bin collects every slower frame
    public const int FrameBins = 200;
    // Distinct errors reported per session at most
    public const int MaxErrorsPerSession = 5;
    // Consent: not asked yet, declined, granted (saved in PlayerPrefs)
    public const int ConsentUnasked = -1, ConsentDenied = 0, ConsentGranted = 1;

    public static int FrameBin(float ms) =>
        float.IsNaN(ms) || ms <= 0f ? 0 : Math.Min(FrameBins - 1, (int)ms);

    // Average FPS of the slowest 1% of frames (bin centres), or 0 with no frames
    public static float OnePercentLow(int[] bins, int total)
    {
        if (bins == null || total <= 0) return 0f;
        int tail = Math.Max(1, (int)Math.Ceiling(total * 0.01d));
        int taken = 0;
        double sum = 0d;
        for (int i = bins.Length - 1; i >= 0 && taken < tail; i--)
        {
            int use = Math.Min(bins[i], tail - taken);
            sum += use * (i + 0.5d);
            taken += use;
        }
        return taken > 0 ? (float)(1000d / (sum / taken)) : 0f;
    }

    public static float AverageFps(int frames, float seconds) => seconds > 0f ? frames / seconds : 0f;

    // "NullReferenceException: Object reference ..." -> "NullReferenceException"
    public static string ErrorType(string condition)
    {
        if (string.IsNullOrEmpty(condition)) return "Unknown";
        int colon = condition.IndexOf(':');
        string type = (colon > 0 ? condition.Substring(0, colon) : condition).Trim();
        return Clip(type.Contains(" ") ? "Unknown" : type, 80);
    }

    // The first line of a Unity stack trace: "Player.Fire () (at Assets/Scripts/Weapon.cs:120)" -> "Player.Fire ()"
    public static string TopFrame(string stackTrace)
    {
        if (string.IsNullOrEmpty(stackTrace)) return "";
        string line = stackTrace;
        int end = line.IndexOf('\n');
        if (end >= 0) line = line.Substring(0, end);
        int at = line.IndexOf(" (at ", StringComparison.Ordinal);
        if (at > 0) line = line.Substring(0, at);
        return Clip(line.Trim(), 120);
    }

    public static string Clip(string text, int max) =>
        string.IsNullOrEmpty(text) ? "" : text.Length <= max ? text : text.Substring(0, max);
}
