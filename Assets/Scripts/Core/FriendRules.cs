using System;
using System.Text;

// Pure rules for friends and presence (Friends.cs, FriendsMenu.cs): the friend tag made from the
// player's name, what a typed tag must look like, what a friend's presence says and whether their
// match can be joined. No scene access; runs wherever Friends does (every client, outside the
// network simulation).
public static class FriendRules
{
    // What a friend is doing, as published in their presence activity (append-only: sent between builds)
    public const int StatusMenu = 0, StatusLobby = 1, StatusMatch = 2, StatusOffline = 3;

    // Unity player names: no spaces, at most 50 characters; Unity adds "#1234"
    public const int MaxTagName = 20;
    // Presence is republished at most this often, and at least this often as a heartbeat
    public const float PublishInterval = 10f, HeartbeatInterval = 240f;
    // An "online" friend not heard from for this long closed the game without saying so (a browser tab)
    public const double StaleMinutes = 10d;
    // Relationships are refetched this often with the friends list open, and otherwise, in case
    // live notifications are unavailable (they are experimental in the browser build)
    public const float RefreshOpen = 20f, RefreshClosed = 120f;

    // The name part of a friend tag from a player's name: letters, digits, _ and - only, spaces as _
    public static string TagName(string username)
    {
        StringBuilder s = new StringBuilder();
        if (!string.IsNullOrEmpty(username))
        {
            foreach (char c in username.Trim())
            {
                if (s.Length >= MaxTagName) break;
                if (char.IsLetterOrDigit(c) && c < 128 || c == '_' || c == '-') s.Append(c);
                else if (c == ' ' && s.Length > 0 && s[s.Length - 1] != '_') s.Append('_');
            }
        }
        string name = s.ToString().Trim('_');
        return name.Length > 0 ? name : "Pilot";
    }

    // A typed tag, trimmed of spaces around it; null if it isn't NAME#1234
    public static string NormalizeTag(string typed)
    {
        if (string.IsNullOrEmpty(typed)) return null;
        string tag = typed.Trim();
        int hash = tag.LastIndexOf('#');
        if (hash <= 0 || hash == tag.Length - 1 || tag.IndexOf(' ') >= 0) return null;
        for (int i = hash + 1; i < tag.Length; i++) if (!char.IsDigit(tag[i])) return null;
        return tag;
    }

    // The tag's name without its number, for lists
    public static string DisplayName(string tag)
    {
        if (string.IsNullOrEmpty(tag)) return "UNKNOWN PILOT";
        int hash = tag.LastIndexOf('#');
        return (hash > 0 ? tag.Substring(0, hash) : tag).Replace('_', ' ');
    }

    // Online: their presence says so and was set recently enough (a closed tab can't say goodbye)
    public static bool IsOnline(bool presenceOnline, DateTime lastSeenUtc, DateTime nowUtc) =>
        presenceOnline && (lastSeenUtc == default || (nowUtc - lastSeenUtc).TotalMinutes < StaleMinutes);

    // A friend's match can be joined: online, in a lobby or match with a room code, on this build,
    // open and not full
    public static bool CanJoin(bool online, int status, string code, string version, string myVersion, bool open, int players, int maxPlayers) =>
        online && (status == StatusLobby || status == StatusMatch) && !string.IsNullOrEmpty(code) &&
        string.Equals(version ?? "", myVersion ?? "", StringComparison.Ordinal) && open && (maxPlayers <= 0 || players < maxPlayers);

    // The status line under a friend's name
    public static string StatusText(bool online, int status, string mode, string map, int players, int maxPlayers,
        bool sameVersion, DateTime lastSeenUtc, DateTime nowUtc)
    {
        if (!online) return lastSeenUtc == default ? "OFFLINE" : "OFFLINE  /  " + Ago(nowUtc - lastSeenUtc);
        string text;
        switch (status)
        {
            case StatusLobby: text = "IN SQUAD LOBBY"; break;
            case StatusMatch: text = string.IsNullOrEmpty(mode) ? "IN A MATCH" : mode; break;
            case StatusOffline: text = "PLAYING OFFLINE"; break;
            default: text = "IN MENU"; break;
        }
        if (status == StatusMatch && !string.IsNullOrEmpty(map)) text += "  /  " + map.ToUpperInvariant();
        if ((status == StatusLobby || status == StatusMatch) && maxPlayers > 0) text += $"  /  {players}/{maxPlayers}";
        if (!sameVersion && (status == StatusLobby || status == StatusMatch)) text += "  /  OTHER VERSION";
        return text;
    }

    public static string Ago(TimeSpan span)
    {
        if (span.TotalMinutes < 1d) return "JUST NOW";
        if (span.TotalHours < 1d) return (int)span.TotalMinutes + " MIN AGO";
        if (span.TotalDays < 1d) return (int)span.TotalHours + " H AGO";
        return (int)span.TotalDays + " D AGO";
    }
}
