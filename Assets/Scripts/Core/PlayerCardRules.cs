using System;
using System.Globalization;
using System.Text;

// The profile facts a player shares with their lobby for the player card (LobbyRoom.Member.card):
// lifetime totals, main gun, XP towards the next level, Outbreak record and friend tag, packed into one
// short comma-separated string. The player encodes their own (FromProfile), the host cleans what a client
// sent (Clean) and everyone reads it (Decode). Pure rules; display only, never used by gameplay.
public sealed class PlayerCard
{
    public readonly LifetimeStats Stats = new LifetimeStats();
    public int MainGun = -1, MainGunKills, Xp, Extractions, Hardest = -1;
    public string Tag = "";
}

public static class PlayerCardRules
{
    public const int MaxLength = 120, MaxTagLength = 40;
    private const string Version = "1";
    private const int Fields = 14;
    private const int MaxValue = 100000000;
    // Outbreak difficulties, easiest first (Hardest counts in this order, not CoopDifficulty's)
    public static readonly string[] DifficultyNames = { "CASUAL", "NORMAL", "HARD", "NIGHTMARE" };

    public static string FromProfile(ProfileData profile, string tag)
    {
        if (profile == null) return "";
        var card = new PlayerCard();
        LifetimeStats life = profile.stats ?? new LifetimeStats();
        card.Stats.matches = life.matches;
        card.Stats.wins = life.wins;
        card.Stats.kills = life.kills;
        card.Stats.deaths = life.deaths;
        card.Stats.capshots = life.capshots;
        card.Stats.bestStreak = life.bestStreak;
        card.Stats.secondsPlayed = life.secondsPlayed;
        card.MainGun = profile.Mastery.MainGun();
        card.MainGunKills = profile.Mastery.Kills(card.MainGun);
        card.Xp = profile.xp;
        OutbreakRecords outbreak = profile.outbreak;
        if (outbreak != null)
        {
            card.Extractions = outbreak.extractionCasual + outbreak.extractionNormal + outbreak.extractionHard + outbreak.extractionNightmare;
            card.Hardest = outbreak.extractionNightmare > 0 ? 3 : outbreak.extractionHard > 0 ? 2 : outbreak.extractionNormal > 0 ? 1 : outbreak.extractionCasual > 0 ? 0 : -1;
        }
        card.Tag = tag ?? "";
        return Encode(card);
    }

    public static string Encode(PlayerCard card)
    {
        if (card == null) return "";
        LifetimeStats s = card.Stats;
        var b = new StringBuilder(MaxLength);
        b.Append(Version);
        foreach (int value in new[] { s.matches, s.wins, s.kills, s.deaths, s.capshots, s.bestStreak, s.secondsPlayed,
                     card.MainGun, card.MainGunKills, card.Xp, card.Extractions, card.Hardest })
            b.Append(',').Append(value.ToString(CultureInfo.InvariantCulture));
        b.Append(',').Append(CleanTag(card.Tag));
        return b.Length <= MaxLength ? b.ToString() : "";
    }

    // Null for an empty or unreadable card (a fill bot, an older build). Every number is clamped and the
    // tag must look like a friend tag, so a client can't send anything odd.
    public static PlayerCard Decode(string text)
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxLength) return null;
        // The tag is the last field: it keeps any comma of its own
        string[] parts = text.Split(new[] { ',' }, Fields);
        if (parts.Length != Fields || parts[0] != Version) return null;
        int[] v = new int[Fields - 2];
        for (int i = 0; i < v.Length; i++)
        {
            if (!int.TryParse(parts[i + 1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v[i])) return null;
            v[i] = Math.Max(-1, Math.Min(MaxValue, v[i]));
        }
        var card = new PlayerCard();
        LifetimeStats s = card.Stats;
        s.matches = Math.Max(0, v[0]);
        s.wins = Math.Max(0, Math.Min(v[1], s.matches));
        s.kills = Math.Max(0, v[2]);
        s.deaths = Math.Max(0, v[3]);
        s.capshots = Math.Max(0, v[4]);
        s.bestStreak = Math.Max(0, v[5]);
        s.secondsPlayed = Math.Max(0, v[6]);
        card.MainGun = v[7] >= 0 && v[7] < 4 ? v[7] : -1;
        card.MainGunKills = card.MainGun >= 0 ? Math.Max(0, v[8]) : 0;
        card.Xp = Math.Max(0, v[9]);
        card.Extractions = Math.Max(0, v[10]);
        card.Hardest = v[11] >= 0 && v[11] < DifficultyNames.Length ? v[11] : -1;
        card.Tag = CleanTag(parts[Fields - 1]);
        return card;
    }

    // What the host keeps of a client's card: re-encoded from its clamped values, or empty
    public static string Clean(string text) => Encode(Decode(text));

    private static string CleanTag(string tag)
    {
        string normalized = FriendRules.NormalizeTag(tag);
        return normalized != null && normalized.Length <= MaxTagLength ? normalized : "";
    }
}
