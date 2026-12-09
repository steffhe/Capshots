using System.Text;

// Bounded lobby messages and system notices. User input cannot manufacture system events.
public static class LobbySocialRules
{
    public const int Message = 0, Arrival = 1, Departure = 2, ReadyOn = 3, ReadyOff = 4, System = 5;
    public const int MaxLength = 120, HistoryLimit = 8, WireChatLimit = 12, LocalChatLimit = 48, LocalActivityLimit = 24, MaxRemovedHashes = 128;
    public static bool IsChat(int kind) => kind == Message;
    public static bool NewEntry(int lastId, int incoming) => incoming > 0 && incoming > lastId;
    public static bool SameConnection(int actor, int stamp, int expectedActor, int expectedStamp) =>
        actor == expectedActor && stamp > 0 && stamp == expectedStamp;
    public static bool ValidKind(int kind) => kind >= Message && kind <= System;

    public static string Clean(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        // Preserve ordinary punctuation and unicode, strip control codes and bidi overrides.
        var result = new StringBuilder(global::System.Math.Min(text.Length, MaxLength));
        bool space = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c)) { space = result.Length > 0; continue; }
            if (char.IsControl(c) || c == '\u061c' || c == '\u200e' || c == '\u200f' ||
                (c >= '\u202a' && c <= '\u202e') || (c >= '\u2066' && c <= '\u2069')) continue;
            if (space && result.Length + 1 < MaxLength) result.Append(' ');
            space = false;
            if (result.Length >= MaxLength) break;
            result.Append(c);
        }
        if (result.Length > 0 && char.IsHighSurrogate(result[result.Length - 1])) result.Length--;
        return result.ToString().Trim();
    }
}
