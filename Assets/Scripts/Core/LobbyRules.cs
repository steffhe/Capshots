// A created room's lobby: the match waits in warmup until every person in it is ready, or the host
// starts it anyway. Bots never hold it up. The match (Manager.Lobby.cs) counts the players; the
// rules are here so the EditMode tests can check them.
public static class LobbyRules
{
    // Menu requests and peer ownership are separate: old completions cannot revive
    // a cancelled request, and only a settled shutdown permits replacement.
    public enum ConnectionPhase { Discovery, Connecting, LoadingScene, Presentation, Shutdown }
    public static float ConnectionTimeout(ConnectionPhase phase)
    {
        switch (phase)
        {
            case ConnectionPhase.Discovery: return 20f;
            case ConnectionPhase.Connecting: return 45f;
            case ConnectionPhase.LoadingScene: return 90f;
            case ConnectionPhase.Presentation: return 30f;
            default: return 12f;
        }
    }
    public static bool PhaseExpired(ConnectionPhase phase, float since, float now) =>
        now >= since && now - since >= ConnectionTimeout(phase);
    public static bool RequestCurrent(int generation, int current, bool recovering, bool shutdownBlocked) =>
        generation == current && !recovering && !shutdownBlocked;
    public static bool MayReplacePeer(bool shutdownSettled, bool shutdownSucceeded) => shutdownSettled && shutdownSucceeded;

    // Discovery has a valid lobby but no running simulation. Game and migration starts need both
    // ownership and a running simulation, even if the SDK task already reported success.
    public static bool CanAcceptConnection(bool ownsRunner, bool shutdownNotified, bool leaving, bool phaseReady) =>
        ownsRunner && !shutdownNotified && !leaving && phaseReady;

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
    private const int GenerationMask = 0x07FFFFFF;
    // One reserved high bit marks an in-flight party transition in existing room metadata.
    // A migrated host must recover into the hangar, not resume a partially loaded match.
    private const int TransitionBit = 1 << 30;
    public static bool IsTransitioning(int flags) => (flags & TransitionBit) != 0;
    public static int WithTransition(int flags, bool value) => value ? flags | TransitionBit : flags & ~TransitionBit;
    public static bool IsNewerGeneration(int candidate, int current)
    {
        if (candidate < 0 || candidate > GenerationMask || current < 0 || current > GenerationMask) return false;
        int distance = (candidate - current) & GenerationMask;
        return distance > 0 && distance <= GenerationMask / 2;
    }
    public static int Generation(int flags) => (flags >> GenerationShift) & GenerationMask;
    public static int NextLobby(int flags) =>
        ((flags & 7) | ReadyUp | DedicatedRoom) | (((Generation(flags) + 1) & GenerationMask) << GenerationShift);
    public static bool RecoverToLobby(int flags, bool localTransition, bool inLobby, bool matchFinished) =>
        IsDedicated(flags) && (IsTransitioning(flags) || localTransition || inLobby || matchFinished);
    public static bool ReturnsToLobby(int flags, bool practice) => !practice && IsDedicated(flags);
    public static int ReturnMap(int current, int voted, bool rematch) => rematch || voted < 0 ? current : voted;
    // Whether the teams carry over to the next map. People who left can have made them lopsided, and a
    // room that keeps playing has no lobby to even them out in: then everyone is placed anew.
    public static bool KeepsTeams(int blue, int red) => System.Math.Abs(blue - red) <= 1;
    // A real host-local actor is authoritative even before Fusion's committed list catches up.
    public static bool IsParticipant(bool real, bool hostLocal, bool committed) => real && (hostLocal || committed);
    public static bool RegistrationExpired(float since, float now, float timeout) => now >= since && now - since >= timeout;
    public static bool CanDeploy(int people, int registered, int ready, bool forced) =>
        people > 0 && registered == people && (forced || ready == people);
    // The home scene is also the dedicated party scene, but only a connected dedicated
    // ready-up party (or its still-present, deploying lobby) owns the social UI.
    public static bool IsMenuParty(bool menuScene, bool connected, int flags, bool ownsCurrentLobby, bool hostReturnPending = false) =>
        menuScene && (ownsCurrentLobby || (connected && (hostReturnPending || (IsDedicated(flags) && NeedsReadyUp(flags)))));
    public static bool LobbyEntryExpired(bool waiting, bool ownsLobby, float since, float now, float timeout) =>
        waiting && !ownsLobby && RegistrationExpired(since, now, timeout);
    public static bool MayAdoptMenuScene(bool menuScene,bool online,bool ownsCurrentLobby) =>
        menuScene && online && !ownsCurrentLobby;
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
