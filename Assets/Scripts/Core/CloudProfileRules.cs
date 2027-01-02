using System;
using System.Collections.Generic;
using System.Reflection;

// Pure rules for cross-device profiles (CloudProfile): merging two copies of a profile, the
// settings that follow the player between devices, the account name and password rules, and the
// name shown for a Google account (from its ID token).
// No scene access; runs wherever CloudProfile does (every client, outside the network simulation).
public static class ProfileMerge
{
    // The choices a player makes rather than earns: the newest change wins (ProfileData.picksUtc)
    public static string Picks(ProfileData p) =>
        p == null ? "" : $"{p.username}|{p.hat}|{p.face}|{p.gunFinish}|{p.droneSkin}|{p.handStyle}|{p.emote}|{p.xsens.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}|{p.ysens.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}";

    // Merges `from` into `into`. Progress only ever goes up, so nothing is lost and nothing is counted
    // twice: the further level and XP, the higher of every total, record and mastery count, any flag
    // or archive bit set on either side, and the newer day's or week's challenges. The picks (name,
    // cap, face, sensitivity) come from the newer copy, or from `from` with preferFromPicks (signing
    // in to an account on a new device).
    public static void Merge(ProfileData into, ProfileData from, bool preferFromPicks = false)
    {
        if (into == null || from == null) return;
        if (preferFromPicks || from.picksUtc > into.picksUtc)
        {
            if (!string.IsNullOrEmpty(from.username)) into.username = from.username;
            into.hat = from.hat;
            into.face = from.face;
            into.gunFinish = GunFinishes.Valid(from.gunFinish);
            into.droneSkin = DroneSkins.Valid(from.droneSkin);
            into.handStyle = HandStyles.Valid(from.handStyle);
            into.emote = HandVariants.ValidGesture(from.emote);
            into.xsens = from.xsens;
            into.ysens = from.ysens;
        }
        into.picksUtc = Math.Max(into.picksUtc, from.picksUtc);
        if (from.level > into.level || (from.level == into.level && from.xp > into.xp))
        {
            into.level = from.level;
            into.xp = from.xp;
        }
        // Only the flags at the top level: its numbers are the picks and level above. The first-session
        // flow is the exception: a new device's guest is in it, an older account isn't and mustn't be put back.
        bool newPlayerFlow = into.newPlayerFlow && from.newPlayerFlow;
        MergeFields(into, from, false);
        into.newPlayerFlow = newPlayerFlow;
        if (from.stats != null)
        {
            // Before the numbers: recentUtc would otherwise already be the higher of the two
            into.stats ??= new LifetimeStats();
            if (from.stats.recentUtc > into.stats.recentUtc) into.stats.recent = from.stats.recent;
            MergeFields(into.stats, from.stats, true);
        }
        if (from.mastery != null) MergeFields(into.Mastery, from.mastery, true);
        if (from.outbreak != null) MergeOutbreak(into.outbreak ??= new OutbreakRecords(), from.outbreak);
        if (from.challenges != null) MergeChallenges(into.challenges ??= new ChallengeProgress(), from.challenges);
    }

    // Bit masks: either side's bits count
    private static readonly HashSet<string> MaskFields = new HashSet<string> { "containmentArchive", "contracts" };

    // Bools: either. With numbers: ints and longs take the higher (fastest* times the lower one
    // that was set, masks both), int arrays the higher of each entry. Anything else is left alone.
    private static void MergeFields(object into, object from, bool numbers)
    {
        foreach (FieldInfo f in into.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            Type t = f.FieldType;
            if (t == typeof(bool))
            {
                if ((bool)f.GetValue(from)) f.SetValue(into, true);
            }
            else if (!numbers) continue;
            else if (t == typeof(int))
            {
                int a = (int)f.GetValue(into), b = (int)f.GetValue(from);
                int merged = MaskFields.Contains(f.Name) ? a | b
                    : f.Name.StartsWith("fastest", StringComparison.Ordinal) ? (a <= 0 ? b : b <= 0 ? a : Math.Min(a, b))
                    : Math.Max(a, b);
                f.SetValue(into, merged);
            }
            else if (t == typeof(long))
            {
                f.SetValue(into, Math.Max((long)f.GetValue(into), (long)f.GetValue(from)));
            }
            else if (t == typeof(int[]))
            {
                int[] a = (int[])f.GetValue(into), b = (int[])f.GetValue(from);
                if (b == null) continue;
                int[] merged = new int[Math.Max(a?.Length ?? 0, b.Length)];
                for (int i = 0; i < merged.Length; i++)
                    merged[i] = Math.Max(a != null && i < a.Length ? a[i] : 0, i < b.Length ? b[i] : 0);
                f.SetValue(into, merged);
            }
        }
    }

    private static void MergeOutbreak(OutbreakRecords into, OutbreakRecords from)
    {
        // Either side may predate the Containment records reset; reset both so old bests don't return
        into.ResetLegacyContainmentRecords();
        from.ResetLegacyContainmentRecords();
        MergeFields(into, from, true);
        if (from.containmentReceipts == null) return;
        into.containmentReceipts ??= new List<ContainmentRunReceipt>();
        foreach (ContainmentRunReceipt r in from.containmentReceipts)
        {
            if (r == null) continue;
            ContainmentRunReceipt mine = into.containmentReceipts.Find(x => x != null && x.runId == r.runId);
            if (mine != null) MergeFields(mine, r, true);
            else into.containmentReceipts.Add(r);
        }
        while (into.containmentReceipts.Count > 64) into.containmentReceipts.RemoveAt(0);
    }

    private static void MergeChallenges(ChallengeProgress into, ChallengeProgress from)
    {
        if (from.daily != null && from.dailyProgress != null && from.daily.Length == from.dailyProgress.Length)
        {
            if (from.day > into.day || into.daily == null || into.dailyProgress == null)
            {
                into.day = from.day;
                into.daily = (int[])from.daily.Clone();
                into.dailyProgress = (int[])from.dailyProgress.Clone();
            }
            else if (from.day == into.day && SameArray(into.daily, from.daily) && into.dailyProgress.Length == from.dailyProgress.Length)
            {
                for (int i = 0; i < into.dailyProgress.Length; i++)
                    into.dailyProgress[i] = Math.Max(into.dailyProgress[i], from.dailyProgress[i]);
            }
        }
        if (from.week > into.week)
        {
            into.week = from.week;
            into.weekly = from.weekly;
            into.weeklyProgress = from.weeklyProgress;
        }
        else if (from.week == into.week && from.weekly == into.weekly)
        {
            into.weeklyProgress = Math.Max(into.weeklyProgress, from.weeklyProgress);
        }
    }

    private static bool SameArray(int[] a, int[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
        return true;
    }
}

// The settings that follow the player to other devices (the rest, such as graphics quality, frame
// rate and browser options, belong to the device). "f:", "i:" and "s:" give the PlayerPrefs type.
public static class CloudSettingsRules
{
    public static readonly string[] Keys =
    {
        "f:settings.fov", "f:settings.volume", "f:settings.musicVolume", "f:settings.effectsVolume",
        "f:settings.adsSensitivity", "f:settings.stickSensitivity", "f:settings.crosshairSize", "f:settings.crosshairGap",
        "f:settings.hudScale", "f:settings.hudOpacity",
        "i:settings.invertY", "i:settings.toggleSprint", "i:settings.screenShake", "i:settings.vibration",
        "i:settings.colourblind", "i:settings.crosshairColour", "i:settings.crosshairDot", "i:settings.crosshairTicks",
        "i:settings.crosshairDynamic", "i:settings.crosshairThickness", "i:settings.crosshairOutline",
        "i:settings.hudAnimations", "i:settings.showKillFeed", "i:settings.showMinimap", "i:settings.reducedMotion",
        "s:settings.startingGun", "s:input.bindings",
    };

    // A stable hash (FNV-1a) of the saved settings, to notice a change since the last sync
    public static string Hash(string text)
    {
        uint h = 2166136261;
        foreach (char c in text ?? "") { h ^= c; h *= 16777619; }
        return h.ToString("x8");
    }
}

[Serializable]
public class CloudSettings
{
    // When these settings were last changed (UTC ticks): the newer copy wins as a whole
    public long utc;
    public List<CloudSetting> values = new List<CloudSetting>();
}

[Serializable]
public class CloudSetting
{
    public string key;
    public string value;
}

// Unity Authentication's rules for a username and password account
public static class AccountRules
{
    public const int MinName = 3, MaxName = 20, MinPassword = 8, MaxPassword = 30;

    public static bool AllowedInName(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '@' || c == '_';

    // Null when both are fine, otherwise what to fix
    public static string Check(string name, string password)
    {
        name ??= "";
        password ??= "";
        if (name.Length < MinName || name.Length > MaxName) return $"Usernames are {MinName} to {MaxName} characters.";
        foreach (char c in name) if (!AllowedInName(c)) return "Usernames use letters, numbers and . - @ _ only.";
        if (password.Length < MinPassword || password.Length > MaxPassword) return $"Passwords are {MinPassword} to {MaxPassword} characters.";
        bool upper = false, lower = false, digit = false, symbol = false;
        foreach (char c in password)
        {
            if (char.IsUpper(c)) upper = true;
            else if (char.IsLower(c)) lower = true;
            else if (char.IsDigit(c)) digit = true;
            else if (!char.IsWhiteSpace(c)) symbol = true;
        }
        if (!(upper && lower && digit && symbol)) return "Passwords need an upper and lower case letter, a number and a symbol.";
        return null;
    }

    [Serializable]
    private class TokenClaims { public string email; public string name; }

    // What to call a Google account: the email (else the name) in its ID token's payload
    public static string TokenName(string idToken)
    {
        try
        {
            string[] parts = (idToken ?? "").Split('.');
            if (parts.Length < 2) return "Google account";
            string payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            TokenClaims claims = UnityEngine.JsonUtility.FromJson<TokenClaims>(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(payload)));
            if (!string.IsNullOrEmpty(claims?.email)) return claims.email;
            if (!string.IsNullOrEmpty(claims?.name)) return claims.name;
        }
        catch (Exception)
        {
        }
        return "Google account";
    }
}
