// A created room's lobby: the match waits in warmup until every person in it is ready, or the host
// starts it anyway. Bots never hold it up. The match (Manager.Lobby.cs) counts the players; the
// rules are here so the EditMode tests can check them.
public static class LobbyRules
{
    // Keep the existing ready-up bit (1); add a persistent discovery policy without
    // consuming another Photon custom property (Outbreak already uses all ten).
    public const int ReadyUp = 1;
    public const int Unlisted = 2;
    public const int FriendsLobby = ReadyUp | Unlisted;
    // The room uses the standalone ready-up scene. Remains set during matches and map rotation.
    public const int DedicatedRoom = 4;
    public static bool IsDedicated(int flags) => (flags & DedicatedRoom) != 0;
    public static int EnterDedicated(int flags) => flags | ReadyUp | DedicatedRoom;
    // The low three bits retain their existing meanings. Each return to the social room
    // increments the generation so delayed packets from the previous lobby cannot ready up
    // or alter a player in a new one on the same Fusion runner.
    private const int GenerationShift = 3;
    private const int GenerationMask = 0x0FFFFFFF;
    public static int Generation(int flags) => (flags >> GenerationShift) & GenerationMask;
    public static int NextLobby(int flags) =>
        ((flags & 7) | ReadyUp | DedicatedRoom) | (((Generation(flags) + 1) & GenerationMask) << GenerationShift);
    public static bool ReturnsToLobby(int flags, bool practice) => !practice && IsDedicated(flags);
    public static int ReturnMap(int current, int voted, bool rematch) => rematch || voted < 0 ? current : voted;
    public static bool CanDeploy(int people, int registered, int ready, bool forced) =>
        people > 0 && registered == people && (forced || ready == people);
    public static bool NeedsReadyUp(int flags) => (flags & ReadyUp) != 0;
    public static bool IsUnlisted(int flags) => (flags & Unlisted) != 0;
    public static int AfterVote(int flags) => flags & ~ReadyUp;
    public static int WithUnlisted(int flags, bool unlisted) => unlisted ? flags | Unlisted : flags & ~Unlisted;

    // Whether the countdown to the match may run: the host started it, or there's someone in the
    // room and all of them are ready
    public static bool CanStart(int people, int ready, bool forced)
    {
        if (forced) return true;
        return people > 0 && ready >= people;
    }

    // The line under the lobby's player list. counting: the countdown to the match is running,
    // which with someone not ready means the host started it.
    public static string Status(int people, int ready, bool counting)
    {
        int waiting = people - ready;
        if (counting) return waiting > 0 ? "THE HOST STARTED THE MATCH" : "EVERYONE'S READY";
        if (people <= 0) return "WAITING FOR PLAYERS";
        if (waiting <= 0) return "EVERYONE'S READY";
        return waiting == 1 ? "WAITING FOR 1 PLAYER TO READY UP" : $"WAITING FOR {waiting} PLAYERS TO READY UP";
    }
}
