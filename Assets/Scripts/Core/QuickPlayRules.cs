using System.Collections.Generic;

// Which open match quick play joins first. Browser hosts always go through Photon's relay, so a
// match hosted on Windows (a direct connection) is preferred, then the one with the most players
// that still has room. Rooms waiting in a ready-up lobby come after matches already running.
// NetworkSession picks from the lobby's session list with this; Fusion's random join is the fallback.
public static class QuickPlayRules
{
    // A previous discovery peer can leave valid-looking rooms behind after a region change.
    public static bool CanUseRoomList(object currentRunner, object listOwner, bool discoveryReady)
        => discoveryReady && currentRunner != null && ReferenceEquals(currentRunner, listOwner);

    public struct Room
    {
        public string Name;
        public int Players;
        public int MaxPlayers;
        public bool Open;
        public bool BrowserHost;
        public bool Lobby;
    }

    // The rooms worth trying, best first (full, closed and nameless ones left out)
    public static List<string> Order(IReadOnlyList<Room> rooms)
    {
        List<Room> candidates = new List<Room>();
        if (rooms != null)
        {
            foreach (Room room in rooms)
            {
                if (!room.Open || string.IsNullOrEmpty(room.Name)) continue;
                if (room.MaxPlayers > 0 && room.Players >= room.MaxPlayers) continue;
                candidates.Add(room);
            }
        }
        candidates.Sort((x, y) =>
        {
            if (x.BrowserHost != y.BrowserHost) return x.BrowserHost ? 1 : -1;
            if (x.Lobby != y.Lobby) return x.Lobby ? 1 : -1;
            if (x.Players != y.Players) return y.Players.CompareTo(x.Players);
            return string.CompareOrdinal(x.Name, y.Name);
        });
        List<string> names = new List<string>(candidates.Count);
        foreach (Room room in candidates) names.Add(room.Name);
        return names;
    }
}
