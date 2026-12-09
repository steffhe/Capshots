// Pure transport and rendering budgets shared by the runtime and regression tests.
public static class LobbyTrafficRules
{
    public const float FullInterval = 4f;
    public static bool CanApplyDelta(int baseline, int required, int current, int incoming) =>
        baseline > 0 && baseline == required && incoming > current && incoming > baseline;

    // Validate the complete patch before applying any entry to a clone of the baseline.
    public static bool ValidIndexes(int[] indexes, int count, int changed)
    {
        if (indexes == null || indexes.Length != changed || changed > count) return false;
        int last = -1;
        foreach (int index in indexes)
        {
            if (index <= last || index >= count) return false;
            last = index;
        }
        return true;
    }

    public static int PreviewWidth(bool browser, int quality) =>
        browser ? (quality <= 0 ? 512 : 720) : (quality <= 0 ? 720 : 960);

    public static int PreviewHz(bool browser, int quality, bool occupied) =>
        !occupied ? 8 : browser ? (quality <= 0 ? 20 : 30) : (quality <= 0 ? 30 : 45);
}
