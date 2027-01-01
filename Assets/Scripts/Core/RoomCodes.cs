// Room codes: every match someone hosts gets a short code like KXQT, which is also its Photon session
// name, so friends can join it by typing the code (Launcher, Join with code). Kept here so the
// EditMode tests can check the rules.
public static class RoomCodes
{
    public const int Length = 4;
    // No I, O or similar-looking pairs, so a code read out loud or off a phone is easy to type
    public const string Letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";

    // A new random code. next: a random number from 0 (inclusive) to the given maximum (exclusive).
    public static string New(System.Func<int, int> next)
    {
        char[] code = new char[Length];
        for (int i = 0; i < Length; i++) code[i] = Letters[next(Letters.Length)];
        return new string(code);
    }

    // What a player typed, as a code: upper case, without spaces or dashes
    public static string Normalize(string typed)
    {
        if (string.IsNullOrEmpty(typed)) return "";
        System.Text.StringBuilder s = new System.Text.StringBuilder();
        foreach (char c in typed.ToUpperInvariant())
        {
            if (c == ' ' || c == '-' || c == '_') continue;
            s.Append(c);
        }
        return s.ToString();
    }

    public static bool IsValid(string code)
    {
        if (code == null || code.Length != Length) return false;
        foreach (char c in code) if (Letters.IndexOf(c) < 0) return false;
        return true;
    }

    // The room code in an invite link's query (?code=KXQT, any case), or null if it has none or an
    // invalid one
    public static string FromUrl(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        int query = url.IndexOf('?');
        if (query < 0) return null;
        int end = url.IndexOf('#', query);
        string q = end < 0 ? url.Substring(query + 1) : url.Substring(query + 1, end - query - 1);
        foreach (string pair in q.Split('&'))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0) continue;
            if (pair.Substring(0, eq).ToLowerInvariant() != "code") continue;
            string code = Normalize(System.Uri.UnescapeDataString(pair.Substring(eq + 1)));
            return IsValid(code) ? code : null;
        }
        return null;
    }

    // Region is optional for legacy invitations. Accept only a short Photon region identifier.
    public static string NormalizeRegion(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length < 2 || value.Length > 12) return null;
        value = value.ToLowerInvariant();
        foreach (char c in value)
            if (!(c >= 'a' && c <= 'z') && !(c >= '0' && c <= '9') && c != '-') return null;
        return value;
    }

    public static string RegionFromUrl(string url)
    {
        if (FromUrl(url) == null) return null;
        int query = url.IndexOf('?');
        int end = url.IndexOf('#', query);
        string q = end < 0 ? url.Substring(query + 1) : url.Substring(query + 1, end - query - 1);
        foreach (string pair in q.Split('&'))
        {
            int eq = pair.IndexOf('=');
            if (eq <= 0 || !string.Equals(pair.Substring(0, eq), "region", System.StringComparison.OrdinalIgnoreCase)) continue;
            return NormalizeRegion(System.Uri.UnescapeDataString(pair.Substring(eq + 1)));
        }
        return null;
    }

    // The room a player is in, as saved for a rejoin after a refresh or restart: code|region|when (UTC seconds)
    public static string PackRejoin(string code, string region, long utc) => code + "|" + NormalizeRegion(region) + "|" + utc;

    // The saved room's code, or null if it can't be read or is older than window seconds
    public static string ReadRejoin(string saved, long utc, int window, out string region, out int secondsLeft)
    {
        region = null;
        secondsLeft = 0;
        string[] parts = (saved ?? "").Split('|');
        if (parts.Length != 3 || !IsValid(parts[0]) || !long.TryParse(parts[2], out long at)) return null;
        long age = utc - at;
        if (age < 0 || age >= window) return null;
        region = NormalizeRegion(parts[1]);
        secondsLeft = (int)(window - age);
        return parts[0];
    }

    // Strip the old query and fragment. Old callers can still generate code-only links.
    public static string InviteLink(string pageUrl, string code, string region = null)
    {
        string page = pageUrl ?? "";
        int cut = page.IndexOfAny(new[] { '?', '#' });
        if (cut >= 0) page = page.Substring(0, cut);
        string normalized = NormalizeRegion(region);
        return page + "?code=" + code + (normalized == null ? "" : "&region=" + normalized);
    }
}
