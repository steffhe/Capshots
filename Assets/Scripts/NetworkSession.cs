using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;
using Fusion.Photon.Realtime;
using Fusion.Sockets;
using UnityEngine;
using UnityEngine.SceneManagement;

// Owns the Fusion NetworkRunner: the session lobby, hosting and joining matches, sending the
// local player's input and leaving. Lives across scene loads; there is at most one runner at a time.
// Quick play prefers matches hosted on Windows (QuickPlayRules), and a match lost to a dropped
// connection, a page refresh or a restart can be rejoined from the menu for a few minutes
// (PendingRejoin). Every connection after the first uses the region the first one picked (or a friend's
// room's, joined from the friends list), so matches, the room list and room codes agree.
public partial class NetworkSession : MonoBehaviour, INetworkRunnerCallbacks
{
    public const int MenuScene = 0;
    private NetworkRunner menuSceneReadyRunner;
    private NetworkRunner expectedMenuPartyRunner, lobbyEntryRunner;
    private float lobbyEntrySince;
    private bool recoveringMenu, shutdownBlocked;
    private NetworkRunner loadingRunner, shutdownNotifiedRunner;
    private float sceneLoadSince, sceneLoadCompletedAt;
    private NetworkRunner sceneLoadedRunner;
    private int menuRequestGeneration, discoveryAttempt;
    private readonly System.Threading.SemaphoreSlim runnerGate = new System.Threading.SemaphoreSlim(1, 1);
    private static float LobbyEntryTimeout => LobbyRules.ConnectionTimeout(LobbyRules.ConnectionPhase.Presentation);
    internal static bool HasHostPartyReturn(NetworkRunner source) => source != null && source.IsServer && source == returnRunner && returnSetup != null;
    internal static bool ExpectsMenuParty(NetworkRunner source) => instance != null && source != null && instance.expectedMenuPartyRunner == source;
    internal static bool MenuSceneReady(NetworkRunner source)=>instance!=null && source!=null && instance.menuSceneReadyRunner==source;

    private static NetworkSession instance;
    private NetworkRunner runner, startingRunner;
    private static NetworkRunner lobbyTeamRunner;
    private static Dictionary<int, byte> lobbyTeams;
    private static int lobbyBotSeed;
    private static NetworkRunner preferenceRunner;
    private static int partyPreference = -1;
    private static NetworkRunner returnRunner;
    private static LobbyMatchSetup returnSetup;
    private static int returnGeneration = -1;
    private static bool endingParty;

    // Only acknowledged local preferences survive a map transition. No account data, score or
    // readiness is carried; a new room clears this state. During migration the local choice is
    // rebound to the new runner and re-registered under its new PlayerRef.
    public static int LobbyPreference(NetworkRunner source) => source != null && source == preferenceRunner ? partyPreference : -1;
    public static void RememberLobbyPreference(NetworkRunner source, int value)
    {
        if (source == null || source != Runner || !LobbySetupRules.ValidTeam(value)) return;
        preferenceRunner = source;
        partyPreference = value;
    }

    public static void RememberPartyReturn(NetworkRunner source, LobbyMatchSetup setup, int generation)
    {
        if (source == null || source != Runner || setup == null) return;
        returnRunner = source;
        returnSetup = setup.Copy();
        returnGeneration = generation;
    }

    public static bool TryPartyReturn(NetworkRunner source, out LobbyMatchSetup setup, out int generation)
    {
        setup = source != null && source == returnRunner ? returnSetup?.Copy() : null;
        generation = setup == null ? -1 : returnGeneration;
        return setup != null;
    }

    public static void ClearPartyReturn() { returnRunner = null; returnSetup = null; returnGeneration = -1; }
    public static bool EndingParty => endingParty;
    public static void EndParty() { endingParty = true; Leave(); }
    public static bool LeavingOrMigrating => instance != null && (instance.leaving || instance.migrating);
    public static bool Migrating => instance != null && instance.migrating;
    private static void ClearPartyLocal()
    {
        preferenceRunner = null;
        partyPreference = -1;
        endingParty = false;
        ClearPartyReturn();
        partyBotRunner = null;
        partyBotSeed = 0;
    }

    // In-memory, host-only handoff for the immediately following gameplay scene. PlayerRefs
    // survive a scene load but not a new runner. Never put per-player data in Photon properties.
    public static void StageLobbyTeams(NetworkRunner source, Dictionary<int, byte> teams)
    {
        if (source == null || !source.IsServer || source != Runner) return;
        lobbyTeamRunner = source;
        lobbyTeams = new Dictionary<int, byte>(teams);
    }

    public static bool TakeLobbyTeam(NetworkRunner source, PlayerRef player, out byte team)
    {
        team = 0;
        if (source != lobbyTeamRunner || source == null || !source.IsServer || lobbyTeams == null || !lobbyTeams.TryGetValue(player.PlayerId, out team)) return false;
        lobbyTeams.Remove(player.PlayerId);
        return team <= 1;
    }

    // The lobby's fill-bot seed (BotLogic.LobbyBotLook), so the match adds the bots the hangar showed.
    public static void StageLobbyBots(NetworkRunner source, int seed)
    {
        if (source == null || !source.IsServer || source != Runner) return;
        lobbyTeamRunner = source;
        lobbyBotSeed = seed;
        partyBotRunner = source;
        partyBotSeed = seed;
    }

    public static int TakeLobbyBotSeed(NetworkRunner source)
    {
        if (source == null || source != lobbyTeamRunner || !source.IsServer) return 0;
        int seed = lobbyBotSeed;
        lobbyBotSeed = 0;
        return seed;
    }

    public static void ClearLobbyTeams() { lobbyTeamRunner = null; lobbyTeams = null; lobbyBotSeed = 0; }

    // The fill-bot seed the squad last deployed with, kept for the return to the hangar so the
    // hangar shows the same bots (names and looks) the match had rather than drawing new ones.
    // Peers remember the host's cosmetic seed from accepted rosters. Only the elected host
    // consumes it. Never reuse the old runner's teams or PlayerRefs.
    internal static void RememberBotSeed(NetworkRunner source, int seed)
    {
        if (source == null || source != Runner || seed == 0) return;
        partyBotRunner = source;
        partyBotSeed = seed;
    }
    private static NetworkRunner partyBotRunner;
    private static int partyBotSeed;
    public static int PartyBotSeed(NetworkRunner source) => source != null && source == partyBotRunner && source.IsServer ? partyBotSeed : 0;
    private readonly InputCollector input = new InputCollector();
    private bool leaving;
    // The host left and this player is reconnecting to the new one (see OnHostMigration)
    private bool migrating;
    // The lobby runner is still connecting (an invite link waits for it before joining)
    private bool lobbyJoining;
    public static bool LobbyJoining => instance != null && instance.lobbyJoining;

    // The Photon region of the first connection that got one. Room codes only reach matches in the
    // same region, and with no fixed region every new runner picks its own best one, so a match
    // hosted on a fresh runner (quick play) could land in another region than the room list's.
    private static string region;
    private static void RememberRegion(string r)
    {
        if (region == null && !string.IsNullOrEmpty(r)) region = r;
    }

    // An invitation selects the host's region before the initial discovery connection.
    // Never switch an already-connected runner or interfere with a rejoin.
    public static void PreferInviteRegion(string value)
    {
        string target = RoomCodes.NormalizeRegion(value);
        if (target != null && Runner == null) region = target;
    }

    // Joining a friend's room (Friends): the next connection goes to its region, and a discovery
    // runner in another region is replaced. Kept if the join succeeds (later connections follow it
    // like the first region picked); EndFriendJoin(false) goes back to the region before.
    private static string regionBeforeFriend;
    private static bool friendRegion;
    public static void UseRegion(string value)
    {
        string target = RoomCodes.NormalizeRegion(value);
        if (target == null) return;
        if (!friendRegion) regionBeforeFriend = region;
        friendRegion = true;
        region = target;
    }

    public static void EndFriendJoin(bool joined)
    {
        if (!friendRegion) return;
        friendRegion = false;
        if (!joined) region = regionBeforeFriend;
    }

    public static string RoomRegion => InSession ? Runner.SessionInfo.Region : null;
    public static NetworkRunner Runner => instance != null ? instance.runner : null;
    public static bool InSession => Runner != null && Runner.IsRunning && Runner.SessionInfo.IsValid;

    // The sessions listed in the lobby, newest first as Photon sends them
    public static event Action<List<SessionInfo>> SessionListUpdated;
    // Joining the session lobby failed (no connection, or Photon unreachable): the menu says so and retries
    public static event Action LobbyFailed;

    // The lobby's latest session list, for quick play to choose from
    private static List<SessionInfo> lastSessions = new List<SessionInfo>();
    // The runner whose lobby delivered lastSessions (the list arrives after the lobby join completes)
    private static NetworkRunner sessionsRunner;

    // The room code of the match being played (set by Manager when it spawns), and a match whose
    // connection dropped, which the menu offers to rejoin until RejoinWindow has passed
    private static string currentRoom;
    private static string rejoinRoom;
    private static bool autoRejoinPending;
    private static bool autoRejoinFromMobilePause;
    private static float autoRejoinAt;
    private static float rejoinUntil;
    public const float RejoinWindow = 300f;
    public static string PendingRejoin
    {
        get
        {
            RestoreRejoin();
            return rejoinRoom != null && Time.realtimeSinceStartup < rejoinUntil ? rejoinRoom : null;
        }
    }
    public static void ClearRejoin()
    {
        rejoinRoom = rejoinRegion = null;
        autoRejoinPending = autoRejoinFromMobilePause = false;
        ForgetSavedRoom();
    }

    // The room is also saved while playing with others, renewed every minute, so a refreshed page or a
    // restarted game can offer it too. Leaving on purpose or being removed forgets it. The region goes
    // with it, as the new launch may pick another one.
    private const string SavedRoomKey = "rejoin.room";
    private const float SaveRoomEvery = 60f, SaveRoomRetry = 5f;
    private static bool savedRoomRead;
    private static float saveRoomAt;
    private static string rejoinRegion;
    public static string RejoinRegion => rejoinRegion;
    public static bool RejoinAfterRestart { get; private set; }

    // Once per launch: the room this player was in when the last one ended
    private static void RestoreRejoin()
    {
        if (savedRoomRead) return;
        savedRoomRead = true;
        if (rejoinRoom != null || currentRoom != null) return;
        string room = RoomCodes.ReadRejoin(PlayerPrefs.GetString(SavedRoomKey, ""), DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            (int)RejoinWindow, out string savedRegion, out int secondsLeft);
        if (room == null) return;
        rejoinRoom = room;
        rejoinRegion = savedRegion;
        rejoinUntil = Time.realtimeSinceStartup + secondsLeft;
        RejoinAfterRestart = true;
    }

    private void SaveRoom()
    {
        if (currentRoom == null || Time.realtimeSinceStartup < saveRoomAt) return;
        int people = 0;
        foreach (PlayerRef player in runner.ActivePlayers) if (player.IsRealPlayer) people++;
        // A room with nobody else in it closes as this player goes
        if (people < 2)
        {
            saveRoomAt = Time.realtimeSinceStartup + SaveRoomRetry;
            ForgetSavedRoom();
            return;
        }
        saveRoomAt = Time.realtimeSinceStartup + SaveRoomEvery;
        savedRoomRead = true;
        PlayerPrefs.SetString(SavedRoomKey, RoomCodes.PackRejoin(currentRoom, runner.SessionInfo.Region, DateTimeOffset.UtcNow.ToUnixTimeSeconds()));
        PlayerPrefs.Save();
    }

    private static void ForgetSavedRoom()
    {
        if (!PlayerPrefs.HasKey(SavedRoomKey)) return;
        PlayerPrefs.DeleteKey(SavedRoomKey);
        PlayerPrefs.Save();
    }

    // One automatic retry for Outbreak, or after a phone was away for at most MobileRejoinPause.
    // Never auto-create a room or retry forever. A phone waits until it is back in the foreground.
    private const float MobileRejoinPause = 30f;
    public static string TakeAutoRejoin()
    {
        if (!autoRejoinPending || LobbyJoining || MobileInputSuspended || Time.realtimeSinceStartup < autoRejoinAt) return null;
        autoRejoinPending = false;
        if (autoRejoinFromMobilePause)
        {
            autoRejoinFromMobilePause = false;
            return null; // The suspended session was destroyed before it resumed.
        }
        return PendingRejoin;
    }
    public static void RememberRoom(NetworkRunner r)
    {
        string room = r != null && r.IsRunning && !r.IsSinglePlayer && r.SessionInfo.IsValid && RoomCodes.IsValid(r.SessionInfo.Name) ? r.SessionInfo.Name : null;
        if (room != currentRoom && instance != null)
        {
            instance.mobileBackgroundAt = instance.mobileSuspended ? Time.realtimeSinceStartup : -1000f;
            instance.mobileResumedAt = -1000f;
        }
        if (room != currentRoom) saveRoomAt = 0f;
        currentRoom = room;
    }

    private bool mobilePaused, mobileUnfocused, mobileSuspended;
    private float mobileBackgroundAt = -1000f, mobileResumedAt = -1000f;
    internal static bool MobileInputSuspended => instance != null && instance.mobileSuspended;

    private void OnApplicationFocus(bool focused)
    {
        if (!Application.isMobilePlatform && !(Browser.IsBrowser && Browser.IsTouchDevice)) return;
        mobileUnfocused = !focused;
        UpdateMobileSuspension();
    }

    private void OnApplicationPause(bool paused)
    {
        if (!Application.isMobilePlatform && !(Browser.IsBrowser && Browser.IsTouchDevice)) return;
        mobilePaused = paused;
        UpdateMobileSuspension();
    }

    private void UpdateMobileSuspension()
    {
        bool suspended = mobilePaused || mobileUnfocused;
        if (suspended == mobileSuspended) return;
        mobileSuspended = suspended;
        if (suspended)
        {
            if (currentRoom != null) mobileBackgroundAt = Time.realtimeSinceStartup;
            input.Suspend();
        }
        else if (currentRoom != null || autoRejoinFromMobilePause)
        {
            mobileResumedAt = Time.realtimeSinceStartup;
            // Resolve the original interruption once. A second focus change in the
            // menu must not extend it or cancel a retry that already qualified.
            if (autoRejoinFromMobilePause)
            {
                if (mobileResumedAt - mobileBackgroundAt > MobileRejoinPause) autoRejoinPending = false;
                autoRejoinFromMobilePause = false;
            }
        }
    }

    // A session property every host sets: 1 when it runs in a browser, whose players always go through
    // Photon's relay, so quick play tries Windows hosts first
    public const string BrowserHostProperty = "web";
    public static int BrowserHostValue => Application.platform == RuntimePlatform.WebGLPlayer ? 1 : 0;

    private static NetworkSession Instance
    {
        get
        {
            if (instance == null)
            {
                GameObject go = new GameObject("Network Session");
                DontDestroyOnLoad(go);
                instance = go.AddComponent<NetworkSession>();
            }
            return instance;
        }
    }

    // Photon only matches players with the same app version, so builds with different network
    // code never end up in the same session. Release builds set it from the version tag.
    private static FusionAppSettings AppSettings()
    {
        FusionAppSettings settings = PhotonAppSettings.Global.AppSettings.GetCopy();
        settings.AppVersion = Application.version;
        if (region != null && string.IsNullOrEmpty(settings.FixedRegion)) settings.FixedRegion = region;
        return settings;
    }

    private bool CanAcceptConnection(NetworkRunner source, bool phaseReady) =>
        LobbyRules.CanAcceptConnection(source != null && source == runner, source == shutdownNotifiedRunner, leaving, phaseReady);

    private void CheckMenuRequest(int generation)
    {
        if (!LobbyRules.RequestCurrent(generation, menuRequestGeneration, recoveringMenu, shutdownBlocked))
            throw new OperationCanceledException("Menu connection cancelled.");
    }

    // All intentional runner replacement and menu recovery share this gate. Detach
    // callbacks before shutdown, but never start a second runner until it completes.
    private async Task RetireRunner(ShutdownReason? reason = null)
    {
        NetworkRunner previous = runner;
        runner = null;
        if (startingRunner == previous) startingRunner = null;
        if (previous == null) return;
        try
        {
            // An unsolicited shutdown (or failed StartGame) can already have run
            // its callback. Give SDK destruction a frame, then avoid a redundant
            // Shutdown call only when the SDK reports its terminal state.
            if (previous == shutdownNotifiedRunner)
            {
                await Task.Yield();
                if (previous == null || previous.IsShutdown) return;
            }
            Task shutdown = reason.HasValue ? previous.Shutdown(shutdownReason: reason.Value) : previous.Shutdown();
            float began = Time.realtimeSinceStartup;
            while (!shutdown.IsCompleted && !LobbyRules.PhaseExpired(LobbyRules.ConnectionPhase.Shutdown, began, Time.realtimeSinceStartup))
                await Task.Yield();
            if (!LobbyRules.MayReplacePeer(shutdown.IsCompleted, shutdown.Status == TaskStatus.RanToCompletion))
            {
                ObserveAbandonedShutdown(shutdown);
                throw new TimeoutException("Fusion shutdown did not settle successfully.");
            }
            await shutdown;
        }
        catch
        {
            shutdownBlocked = true;
            if (previous != null) runner = previous;
            LoadingScreen.HoldForNetwork("NETWORK SHUTDOWN FAILED / RESTART GAME", true);
            throw;
        }
    }

    private static async void ObserveAbandonedShutdown(Task pending)
    {
        try { await pending; }
        catch (Exception error) { Debug.LogWarning("Retired shutdown completed with: " + error.Message); }
    }

    private async Task<NetworkRunner> CreateRunner(int generation)
    {
        await runnerGate.WaitAsync();
        try
        {
            CheckMenuRequest(generation);
            await RetireRunner();
            CheckMenuRequest(generation);
            menuSceneReadyRunner = null;
            loadingRunner = sceneLoadedRunner = shutdownNotifiedRunner = null;
            expectedMenuPartyRunner = lobbyEntryRunner = null;
            CancelPartyTransition();
            ClearLobbyTeams();
            ClearPartyLocal();
            Manager.ResetLobbyRemoved();
            Manager.ResetActorMutes();
            GameObject go = new GameObject("Network Runner");
            DontDestroyOnLoad(go);
            runner = go.AddComponent<NetworkRunner>();
            runner.ProvideInput = true;
            go.AddComponent<NetworkSceneManagerDefault>().IsSceneTakeOverEnabled = false;
            go.AddComponent<NetworkObjectTimer>();
            runner.AddCallbacks(this);
            leaving = false;
            return runner;
        }
        finally { runnerGate.Release(); }
    }

    // The menu's display drone is an instance of the Player prefab with its gameplay scripts removed,
    // but it still carries the prefab's NetworkObject, NetworkTransform, HitboxRoot and Hitboxes. A
    // runner that adopts the menu scene (a dedicated lobby, or a peer joining one) would register it
    // as a scene object, and its never-initialised hitbox root then breaks the lag-compensation
    // buffer for the whole session: Fusion throws every tick and no shot hits any drone. Strip the
    // networking from every unspawned menu object carrying a HitboxRoot (the display drones; any other
    // scene NetworkObject is left for the runner to adopt) before a runner can see it: as soon as
    // Menu loads (including a party's return to the hangar on a running runner, before Fusion collects
    // the scene's objects), and again before a connection starts from it.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void WatchMenuLoads()
    {
        SceneManager.sceneLoaded -= ReleaseMenuNetworkObjects;
        SceneManager.sceneLoaded += ReleaseMenuNetworkObjects;
    }

    private static void ReleaseMenuNetworkObjects(Scene scene, LoadSceneMode mode) => ReleaseMenuNetworkObjects(scene);

    private static void ReleaseMenuNetworkObjects() => ReleaseMenuNetworkObjects(SceneManager.GetActiveScene());

    private static void ReleaseMenuNetworkObjects(Scene menu)
    {
        if (!menu.IsValid() || menu.buildIndex != MenuScene) return;
        foreach (NetworkObject obj in FindObjectsByType<NetworkObject>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (obj == null || obj.gameObject.scene != menu || obj.IsValid || obj.GetComponentInChildren<HitboxRoot>(true) == null) continue;
            foreach (Hitbox hitbox in obj.GetComponentsInChildren<Hitbox>(true)) DestroyImmediate(hitbox);
            foreach (SimulationBehaviour behaviour in obj.GetComponentsInChildren<SimulationBehaviour>(true)) DestroyImmediate(behaviour);
            DestroyImmediate(obj);
        }
    }

    private static async void ObserveAbandonedConnection(Task<StartGameResult> pending)
    {
        try { await pending; }
        catch (Exception error) { Debug.LogWarning("Retired connection completed with: " + error.Message); }
    }

    // Joins discovery independently of a manual create/join. Stale completions may
    // never change the region, room list, or retry state of a newer connection.
    public static async void JoinLobby()
    {
        NetworkSession session = Instance;
        if (session.recoveringMenu || session.shutdownBlocked || session.migrating || session.lobbyJoining || session.runner != null && !session.leaving) return;
        int generation = session.menuRequestGeneration;
        int attempt = ++session.discoveryAttempt;
        session.lobbyJoining = true;
        NetworkRunner lobbyRunner = null;
        try
        {
            lobbyRunner = await session.CreateRunner(generation);
            if (attempt != session.discoveryAttempt) return;
            Task<StartGameResult> pending = lobbyRunner.JoinSessionLobby(SessionLobby.ClientServer, customAppSettings: AppSettings());
            float deadline = Time.realtimeSinceStartup + LobbyRules.ConnectionTimeout(LobbyRules.ConnectionPhase.Discovery);
            while (!pending.IsCompleted && generation == session.menuRequestGeneration && attempt == session.discoveryAttempt && Time.realtimeSinceStartup < deadline)
                await Task.Yield();
            if (generation != session.menuRequestGeneration || attempt != session.discoveryAttempt)
            {
                ObserveAbandonedConnection(pending);
                return;
            }
            if (!pending.IsCompleted)
            {
                ObserveAbandonedConnection(pending);
                await session.runnerGate.WaitAsync();
                try { if (generation == session.menuRequestGeneration && attempt == session.discoveryAttempt && session.runner == lobbyRunner) await session.RetireRunner(); }
                finally { session.runnerGate.Release(); }
                if (generation == session.menuRequestGeneration && attempt == session.discoveryAttempt) LobbyFailed?.Invoke();
                return;
            }
            StartGameResult result = await pending;
            if (generation != session.menuRequestGeneration || attempt != session.discoveryAttempt) return;
            if (result.Ok && session.CanAcceptConnection(lobbyRunner, lobbyRunner != null && lobbyRunner.LobbyInfo.IsValid))
                RememberRegion(lobbyRunner.LobbyInfo.Region);
            else
            {
                Debug.LogWarning($"Couldn't join the session lobby: {result.ShutdownReason} {result.ErrorMessage}");
                await session.runnerGate.WaitAsync();
                try { if (generation == session.menuRequestGeneration && attempt == session.discoveryAttempt && session.runner == lobbyRunner) await session.RetireRunner(); }
                finally { session.runnerGate.Release(); }
                if (generation == session.menuRequestGeneration && attempt == session.discoveryAttempt) LobbyFailed?.Invoke();
            }
        }
        catch (Exception error)
        {
            if (!(error is OperationCanceledException)) Debug.LogException(error);
            if (!session.shutdownBlocked && generation == session.menuRequestGeneration && attempt == session.discoveryAttempt)
            {
                await session.runnerGate.WaitAsync();
                try
                {
                    if (generation == session.menuRequestGeneration && attempt == session.discoveryAttempt && session.runner == lobbyRunner)
                        await session.RetireRunner();
                }
                catch (Exception shutdownError) { Debug.LogException(shutdownError); session.RecoverMenu("DISCOVERY FAILED / RETURNING TO MENU"); }
                finally { session.runnerGate.Release(); }
                if (generation == session.menuRequestGeneration && attempt == session.discoveryAttempt) LobbyFailed?.Invoke();
            }
        }
        finally
        {
            if (attempt == session.discoveryAttempt) session.lobbyJoining = false;
        }
    }

    // Starts a new match as its host. Its session name is a new room code (RoomCodes), which friends
    // can type to join; what the room list shows is its "title" property.
    public static async Task<StartGameResult> Host(int maxPlayers, Dictionary<string, SessionProperty> properties, int sceneIndex)
    {
        StartGameResult result = null;
        properties = properties != null ? new Dictionary<string, SessionProperty>(properties) : new Dictionary<string, SessionProperty>();
        properties[BrowserHostProperty] = BrowserHostValue;
        bool coop = properties.TryGetValue("mode", out SessionProperty mode) && (int)mode == (int)MatchMode.Outbreak;
        properties["coop"] = coop ? 1 : 0;
        if (coop) maxPlayers = WaveRules.MaxSurvivors;
        if (properties.TryGetValue("lobby", out SessionProperty flags) && LobbyRules.NeedsReadyUp((int)flags))
        {
            int lobbyScene = SceneUtility.GetBuildIndexByScenePath(LobbyRoom.ScenePath);
            if (lobbyScene >= 0)
            {
                properties["lobby"] = LobbyRules.EnterDedicated((int)flags);
                sceneIndex = lobbyScene;
            }
            else Debug.LogError("Dedicated lobby scene is missing from Build Settings; using map warmup.");
        }
        // A code someone else's match already has: try another
        for (int attempt = 0; attempt < 3; attempt++)
        {
            result = await Start(GameMode.Host, null, maxPlayers, properties, sceneIndex);
            if (result.Ok || result.ShutdownReason != ShutdownReason.GameIdAlreadyExists) break;
        }
        return result;
    }

    private bool CanReuseDiscovery() =>
        runner != null && !leaving && !lobbyJoining && !recoveringMenu && !shutdownBlocked && !migrating &&
        runner != shutdownNotifiedRunner && runner.LobbyInfo.IsValid && !runner.SessionInfo.IsValid &&
        (region == null || string.IsNullOrEmpty(runner.LobbyInfo.Region) ||
            string.Equals(runner.LobbyInfo.Region, region, StringComparison.OrdinalIgnoreCase));

    // Quick play: joins any open match, whatever its settings, or hosts a new one with these if
    // there is none. (Joining with the settings would make them a filter: only matches with exactly
    // the same map, mode, bots and limits would be found.)
    public static async Task<StartGameResult> JoinRandomOrHost(int maxPlayers, Dictionary<string, SessionProperty> properties, int sceneIndex)
    {
        // Let a room list that is still arriving finish first, so the choice below sees it: the lobby
        // join, then (a moment later, in its own callback) the first session list
        NetworkSession session = Instance;
        float began = Time.realtimeSinceStartup;
        float discoveryDeadline = began + 15f;
        while (session.lobbyJoining && Time.realtimeSinceStartup < discoveryDeadline) await Task.Yield();
        float listDeadline = Mathf.Min(discoveryDeadline, Time.realtimeSinceStartup + 3f);
        while (session.CanReuseDiscovery() && sessionsRunner != session.runner && Time.realtimeSinceStartup < listDeadline)
            await Task.Yield();
        bool listKnown = QuickPlayRules.CanUseRoomList(session.runner, sessionsRunner, session.CanReuseDiscovery());
        // The best matches the room list knows of first (Windows hosts, then the fullest), at most two tries
        List<string> best = listKnown ? QuickPlayRules.Order(QuickPlayRooms()) : new List<string>();
        Debug.Log($"Quick play: {best.Count} open match(es) listed (room list {(listKnown ? "ready" : "unavailable")}, {Time.realtimeSinceStartup - began:0.0}s)");
        for (int i = 0; i < best.Count && i < 2; i++)
        {
            float attemptAt = Time.realtimeSinceStartup;
            StartGameResult picked = await Start(GameMode.Client, best[i], 0, null, -1, false);
            if (picked.Ok) return picked;
            Debug.Log($"Quick play: joining {best[i]} failed ({picked.ShutdownReason}) after {Time.realtimeSinceStartup - attemptAt:0.0}s");
        }
        // Photon's random join still runs: it also finds rooms made since the list last updated
        float randomAt = Time.realtimeSinceStartup;
        StartGameResult joined = await Start(GameMode.Client, null, 0, new Dictionary<string, SessionProperty> { ["coop"] = 0 }, -1, false);
        if (joined.Ok) return joined;
        Debug.Log($"Quick play: random join failed ({joined.ShutdownReason}) after {Time.realtimeSinceStartup - randomAt:0.0}s");
        Debug.Log($"Quick play: hosting a match ({Time.realtimeSinceStartup - began:0.0}s spent looking)");
        return await Host(maxPlayers, properties, sceneIndex);
    }

    private static List<QuickPlayRules.Room> QuickPlayRooms()
    {
        List<QuickPlayRules.Room> rooms = new List<QuickPlayRules.Room>();
        foreach (SessionInfo s in lastSessions)
        {
            if (s == null || !s.IsValid) continue;
            var properties = s.Properties;
            if (properties != null && properties.TryGetValue("mode", out SessionProperty mode) && (int)mode == (int)MatchMode.Outbreak) continue;
            rooms.Add(new QuickPlayRules.Room
            {
                Name = s.Name,
                Players = s.PlayerCount,
                MaxPlayers = s.MaxPlayers,
                Open = s.IsOpen && s.IsVisible,
                BrowserHost = properties != null && properties.TryGetValue(BrowserHostProperty, out SessionProperty web) && (int)web != 0,
                Lobby = properties != null && properties.TryGetValue("lobby", out SessionProperty lobby) && LobbyRules.NeedsReadyUp((int)lobby),
            });
        }
        return rooms;
    }

    // Joins the match with this room code
    public static Task<StartGameResult> JoinByCode(string code, bool rejoinLobby = true)
    {
        return Start(GameMode.Client, code, 0, null, -1, rejoinLobby);
    }

    // The room code of the match being played (its session name), or null in practice or out of a match
    public static string RoomCode
    {
        get
        {
            NetworkRunner r = Runner;
            if (r == null || !r.IsRunning || r.IsSinglePlayer || !r.SessionInfo.IsValid) return null;
            string name = r.SessionInfo.Name;
            return RoomCodes.IsValid(name) ? name : null;
        }
    }

    private static string NewRoomCode() => RoomCodes.New(n => UnityEngine.Random.Range(0, n));

    // Joins the named match
    public static Task<StartGameResult> Join(string sessionName)
    {
        return Start(GameMode.Client, sessionName, 0, null, -1);
    }

    // A practice match against bots, offline: Fusion's single-player mode, with no connection to
    // Photon at all, so it works with nobody else online (or no internet)
    public static Task<StartGameResult> Practice(Dictionary<string, SessionProperty> properties, int sceneIndex)
    {
        practiceProperties = new Dictionary<string, SessionProperty>(properties);
        return Start(GameMode.Single, "Practice", PracticeRoomSize, properties, sceneIndex);
    }

    // Room for the player and up to 7 bots (bots fill up to the room size)
    public const int PracticeRoomSize = 8;

    // A practice match's settings. A single-player session isn't in Photon's cloud, so its
    // properties are kept here instead of trusting SessionInfo to have them.
    private static Dictionary<string, SessionProperty> practiceProperties;

    public static bool IsPractice(NetworkRunner r) => r != null && r.IsRunning && r.IsSinglePlayer;

    // The match's settings (map, mode, bots and how it's won): the session's properties, or a practice
    // match's. Null if there are none.
    public static IReadOnlyDictionary<string, SessionProperty> MatchProperties(NetworkRunner r)
    {
        if (r == null) return null;
        if (r.IsSinglePlayer) return practiceProperties;
        return r.SessionInfo.IsValid ? r.SessionInfo.Properties : null;
    }

    // The match's map name: "mapname" where the room has one (a map off the menu's list: Outbreak's
    // own maps, the range), otherwise the name of map number "map" on the list. Rooms on listed maps
    // leave "mapname" out, to stay within Fusion's 10 custom session properties.
    public static string MapName(IReadOnlyDictionary<string, SessionProperty> properties)
    {
        if (properties == null) return null;
        if (properties.TryGetValue("mapname", out SessionProperty name)) return (string)name;
        MapData[] maps = Launcher.Maps;
        if (maps != null && properties.TryGetValue("map", out SessionProperty map) && (int)map >= 0 && (int)map < maps.Length) return maps[(int)map].name;
        return null;
    }

    // Changes the match's settings (the next map after a vote)
    public static void UpdateMatchProperties(NetworkRunner r, Dictionary<string, SessionProperty> properties)
    {
        if (r == null) return;
        if (r.IsSinglePlayer) practiceProperties = new Dictionary<string, SessionProperty>(properties);
        else r.SessionInfo.UpdateCustomProperties(properties);
    }

    public static int LobbyFlags(NetworkRunner r)
    {
        var properties = MatchProperties(r);
        return properties != null && properties.TryGetValue("lobby", out SessionProperty flags) ? (int)flags : 0;
    }

    // Discovery and admission are separate: an unlisted room is still open to its code/link.
    public static void SetOpen(NetworkRunner r, bool open)
    {
        if (r == null || r.IsSinglePlayer || !r.IsServer || !r.SessionInfo.IsValid) return;
        if (open && IsPartyTransitionPending(r)) return; // destination initialization cannot reopen early
        r.SessionInfo.IsOpen = open;
        r.SessionInfo.IsVisible = open && !LobbyRules.IsUnlisted(LobbyFlags(r));
    }

    public static bool CanManageLobby
    {
        get
        {
            NetworkRunner r = Runner;
            if (r == null || !r.IsRunning || r.IsSinglePlayer || !r.IsServer || !r.SessionInfo.IsValid) return false;
            if (LobbyRoom.Current != null && LobbyRoom.Current.Owns(r))
                return LobbyRoom.Current.CanManage;
            Manager manager = Manager.Instance;
            return manager != null && manager.IsHost && manager.InLobby;
        }
    }

    // Host-only, while the ready-up lobby is active. The policy travels in room metadata so
    // voting and host migration can restore visibility without local-only state.
    public static bool SetLobbyUnlisted(bool unlisted)
    {
        NetworkRunner r = Runner;
        if (!CanManageLobby) return false;
        var current = MatchProperties(r);
        if (current == null) return false;
        var properties = new Dictionary<string, SessionProperty>();
        foreach (var entry in current) properties[entry.Key] = entry.Value;
        properties["lobby"] = LobbyRules.WithUnlisted(LobbyFlags(r), unlisted);
        UpdateMatchProperties(r, properties);
        r.SessionInfo.IsVisible = r.SessionInfo.IsOpen && !unlisted;
        return true;
    }

    // rejoinLobby: after a failed start in the menu, join the lobby again so the room list fills in
    // (not when another start follows straight away, as in quick play)
    private static async Task<StartGameResult> Start(GameMode mode, string sessionName, int maxPlayers, Dictionary<string, SessionProperty> properties, int sceneIndex, bool rejoinLobby = true)
    {
        // Finish local shared assets before connecting, not while an authoritative match is running.
        NetworkSession session = Instance;
        int generation = session.menuRequestGeneration;
        await GamePrewarmer.BeforeMatch();
        session.CheckMenuRequest(generation);
        if (LoadingScreen.Visible) LoadingScreen.HoldForNetwork("CONNECTING / LOADING MAP");
        // A new menu starts discovery immediately. Do not start on a runner still joining discovery.
        float discoveryDeadline = Time.realtimeSinceStartup + 15f;
        while (mode != GameMode.Single && session.lobbyJoining && Time.realtimeSinceStartup < discoveryDeadline)
        {
            session.CheckMenuRequest(generation);
            await Task.Yield();
        }
        session.CheckMenuRequest(generation);
        // The runner that joined the lobby starts the match too; make a new one only if there is none
        // or the old one is on its way out. A practice match never touches the lobby: always a new one.
        if (mode != GameMode.Single) practiceProperties = null;
        bool reuseDiscovery = mode != GameMode.Single && session.CanReuseDiscovery();
        NetworkRunner startRunner;
        if (reuseDiscovery) startRunner = session.runner;
        else
        {
            ++session.discoveryAttempt;
            session.lobbyJoining = false;
            startRunner = await session.CreateRunner(generation);
        }
        session.CheckMenuRequest(generation);

        ReleaseMenuNetworkObjects();
        // Only an initial connection from the non-networked menu can adopt its loaded
        // scene. A subsequent same-map rematch/migration must always load fresh objects.
        startRunner.GetComponent<NetworkSceneManagerDefault>().IsSceneTakeOverEnabled =
            LobbyRules.MayAdoptMenuScene(SceneManager.GetActiveScene().buildIndex==MenuScene,mode!=GameMode.Single,LobbyRoom.Current!=null);
        StartGameArgs args = new StartGameArgs
        {
            GameMode = mode,
            SessionName = sessionName,
            SessionProperties = properties,
            SceneManager = startRunner.GetComponent<NetworkSceneManagerDefault>(),
            ObjectProvider = startRunner.GetComponent<NetworkObjectTimer>(),
            CustomPhotonAppSettings = AppSettings(),
            // A match created without a name gets a room code as its name
            SessionNameGenerator = NewRoomCode,
        };
        if (mode == GameMode.Host && properties != null && properties.TryGetValue("lobby", out SessionProperty flags))
            args.IsVisible = !LobbyRules.IsUnlisted((int)flags);
        if (maxPlayers > 0) args.PlayerCount = maxPlayers;
        // Single-player mode makes no connection, so it needs no app settings or session name
        if (mode == GameMode.Single) args.CustomPhotonAppSettings = null;
        // Only the host loads the map; clients follow the host's scene
        if (sceneIndex >= 0)
        {
            NetworkSceneInfo scene = new NetworkSceneInfo();
            scene.AddSceneRef(SceneRef.FromIndex(sceneIndex), LoadSceneMode.Single);
            args.Scene = scene;
        }

        if (mode == GameMode.Host && sceneIndex == MenuScene) session.expectedMenuPartyRunner = startRunner;
        session.startingRunner = startRunner;
        Task<StartGameResult> pending = null;
        StartGameResult result;
        try
        {
            pending = startRunner.StartGame(args);
            float connectSince = Time.realtimeSinceStartup;
            while (!pending.IsCompleted)
            {
                session.CheckMenuRequest(generation);
                bool loading = session.loadingRunner == startRunner;
                if (mode != GameMode.Single && LobbyRules.PhaseExpired(loading ? LobbyRules.ConnectionPhase.LoadingScene : LobbyRules.ConnectionPhase.Connecting,
                    loading ? session.sceneLoadSince : session.sceneLoadedRunner == startRunner ? session.sceneLoadCompletedAt : connectSince, Time.realtimeSinceStartup))
                {
                    CancelPendingMenuConnection("CONNECTION TIMED OUT");
                    throw new OperationCanceledException("Session start timed out.");
                }
                await Task.Yield();
            }
            result = await pending;
            session.CheckMenuRequest(generation);
        }
        catch (OperationCanceledException)
        {
            if (pending != null) ObserveAbandonedConnection(pending);
            if (generation == session.menuRequestGeneration && !session.recoveringMenu)
                session.RecoverMenu("CONNECTION CANCELLED");
            throw;
        }
        finally
        {
            if (session.startingRunner == startRunner) session.startingRunner = null;
        }
        // An obsolete continuation cannot tear down a replacement or clear its rejoin details.
        if (!ReferenceEquals(session.runner, startRunner))
            throw new OperationCanceledException("Session runner replaced.");
        if (result.Ok && !session.CanAcceptConnection(startRunner, startRunner != null && startRunner.IsRunning))
        {
            session.RecoverMenu("CONNECTION LOST / RETURNING TO MENU", true);
            throw new OperationCanceledException("Session stopped during startup.");
        }
        if (result.Ok && mode != GameMode.Single && startRunner.SessionInfo.IsValid)
        {
            RememberRegion(startRunner.SessionInfo.Region);
            ClearRejoin();
        }
        if (!result.Ok)
        {
            Debug.LogWarning($"Couldn't start the session: {result.ShutdownReason} {result.ErrorMessage}");
            // By reference: Fusion has destroyed the failed runner, and Unity's == calls a destroyed object
            // equal to null, so an empty menuSceneReadyRunner would match and cancel the caller's next step
            // (quick play's hosting, a wrong code's message).
            if (ReferenceEquals(session.menuSceneReadyRunner, startRunner) || (LobbyRoom.Current != null && LobbyRoom.Current.Owns(startRunner)))
            {
                session.RecoverMenu("CONNECTION FAILED / RETURNING TO MENU");
                throw new OperationCanceledException("Failed after adopting menu scene.");
            }
            // A failed start shuts the runner down, so get the room list back
            if (session.runner == startRunner)
            {
                await session.runnerGate.WaitAsync();
                try { if (session.runner == startRunner) await session.RetireRunner(); }
                finally { session.runnerGate.Release(); }
            }
            session.CheckMenuRequest(generation);
            if (rejoinLobby && SceneManager.GetActiveScene().buildIndex == MenuScene) JoinLobby();
        }
        return result;
    }

    // Entry may adopt the menu scene. Explicit exit and cancellation instead
    // release the presentation, await the runner, then initialize a fresh Home.
    public static void LeaveLobby()
    {
        var session = instance;
        if (session == null || session.migrating) { Leave(); return; }
        session.RecoverMenu("RETURNING TO MENU");
    }

    internal static void CancelPendingMenuConnection(string reason)
    {
        Instance.RecoverMenu(reason);
    }

    private async void RecoverMenu(string reason, bool preserveRejoin = false, float delay = 0f)
    {
        if (recoveringMenu || shutdownBlocked) return;
        if (migrating)
        {
            // The migration coroutine already owns the old peer's shutdown.
            ++menuRequestGeneration;
            ++discoveryAttempt;
            lobbyJoining = false;
            leaving = true;
            ClearRejoin();
            LoadingScreen.HoldForNetwork(reason);
            return;
        }
        recoveringMenu = true;
        leaving = true;
        ++menuRequestGeneration;
        ++discoveryAttempt;
        lobbyJoining = false;
        if (!preserveRejoin) ClearRejoin();
        if (delay > 0f) await WaitRealtime(delay);
        LoadingScreen.HoldForNetwork(reason);
        CancelPartyTransition();
        await runnerGate.WaitAsync();
        try
        {
            if (LobbyRoom.Current != null && LobbyRoom.Current.Owns(runner))
            {
                try { LobbyRoom.Current.Suspend(); }
                catch (Exception error) { Debug.LogException(error); }
            }
            await RetireRunner();
            menuSceneReadyRunner = null;
            loadingRunner = sceneLoadedRunner = shutdownNotifiedRunner = null;
            expectedMenuPartyRunner = lobbyEntryRunner = null;
            ClearLobbyTeams();
            ClearPartyLocal();
            Manager.ResetActorMutes();
            Manager.ClearHostMigration();
            currentRoom = null;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            // Never create another peer if the old one could not be retired.
            shutdownBlocked = true;
            LoadingScreen.HoldForNetwork("NETWORK SHUTDOWN FAILED / RESTART GAME", true);
            return;
        }
        finally { runnerGate.Release(); }
        await Task.Yield();
        leaving = false;
        recoveringMenu = false;
        SceneManager.LoadScene(MenuScene);
    }

    // Voluntary departures and party failures share the shutdown barrier.
    public static void Leave()
    {
        if (instance == null) { SceneManager.LoadScene(MenuScene); return; }
        instance.RecoverMenu(Manager.RemovedByHost ? "REMOVED BY THE HOST" : "RETURNING TO MENU");
    }

    private static async Task WaitRealtime(float seconds)
    {
        float until = Time.realtimeSinceStartup + seconds;
        while (Time.realtimeSinceStartup < until) await Task.Yield();
    }

    private void Update()
    {
        // InputCollector clears the previous body and all latched gameplay input when no player
        // exists, including throughout the standalone lobby.
        input.Update();
        if (recoveringMenu || shutdownBlocked) return;
        TickPartyTransition();
        if (recoveringMenu || shutdownBlocked) return;
        if (loadingRunner != null && loadingRunner == runner && !migrating && LobbyRules.PhaseExpired(LobbyRules.ConnectionPhase.LoadingScene, sceneLoadSince, Time.realtimeSinceStartup))
        { RecoverMenu("SCENE LOAD TIMED OUT"); return; }
        if (leaving || migrating || runner == null || loadingRunner == runner || !runner.IsRunning || !runner.SessionInfo.IsValid)
        { lobbyEntryRunner = null; return; }
        SaveRoom();
        bool owns = LobbyRoom.Current != null && LobbyRoom.Current.Owns(runner);
        bool waiting = SceneManager.GetActiveScene().buildIndex == MenuScene &&
            (LobbyRoom.IsScene || ExpectsMenuParty(runner));
        if (!waiting || owns)
        {
            lobbyEntryRunner = null;
            if (owns && SceneManager.GetActiveScene().buildIndex == MenuScene) expectedMenuPartyRunner = null;
            return;
        }
        if (lobbyEntryRunner != runner)
        { lobbyEntryRunner = runner; lobbyEntrySince = Time.realtimeSinceStartup; }
        if (LobbyRoom.IsScene) LobbyRoom.Enter(runner);
        if (LobbyRoom.Current != null && LobbyRoom.Current.Owns(runner))
        { expectedMenuPartyRunner = lobbyEntryRunner = null; return; }
        if (LobbyRules.LobbyEntryExpired(waiting, false, lobbyEntrySince, Time.realtimeSinceStartup, LobbyEntryTimeout))
            RecoverMenu("LOBBY PRESENTATION COULD NOT INITIALIZE");
    }

    #region INetworkRunnerCallbacks

    public void OnInput(NetworkRunner runner, NetworkInput networkInput)
    {
        if (runner != this.runner || recoveringMenu || shutdownBlocked) return;
        networkInput.Set(input.Take());
    }

    public void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList)
    {
        if (recoveringMenu || shutdownBlocked || migrating || runner == shutdownNotifiedRunner || runner != this.runner) return;
        lastSessions = sessionList != null ? new List<SessionInfo>(sessionList) : new List<SessionInfo>();
        sessionsRunner = runner;
        SessionListUpdated?.Invoke(sessionList);
    }

    public void OnShutdown(NetworkRunner shutdownRunner, ShutdownReason reason)
    {
        // A replaced discovery runner must not send a newer room back to the menu.
        if (shutdownRunner != runner || recoveringMenu || shutdownBlocked) return;
        shutdownNotifiedRunner = shutdownRunner;
        // Migration owns recovery, but its replacement may shut down before StartGame resumes.
        if (migrating) return;
        // JoinSessionLobby/StartGame own their initial failure cleanup until the task
        // has settled. A callback is not a completed shutdown barrier.
        if (!leaving && (lobbyJoining || (startingRunner == shutdownRunner &&
            SceneManager.GetActiveScene().buildIndex == MenuScene &&
            (LobbyRoom.Current == null || !LobbyRoom.Current.Owns(shutdownRunner))))) return;
        lobbyJoining = false;
        bool lobbyConnection = SceneManager.GetActiveScene().buildIndex == MenuScene &&
            ((LobbyRoom.Current != null && LobbyRoom.Current.Owns(shutdownRunner)) || LobbyRoom.IsScene || (ExpectsMenuParty(shutdownRunner) && menuSceneReadyRunner == shutdownRunner) || lobbyEntryRunner == shutdownRunner);
        CancelPartyTransition();
        menuSceneReadyRunner=null;
        expectedMenuPartyRunner = lobbyEntryRunner = null;
        // Retain ownership until recovery has crossed the shutdown barrier.
        ClearLobbyTeams();

        // HostMigration is a retirement boundary, not an ordinary disconnect. The
        // migration owner (including offline migration smoke tests) resumes from the
        // saved carry; do not reload Menu, invalidate requests or clear that carry.
        // Keep the retired runner reference until SDK destruction or RetireRunner
        // confirms its terminal state, so a subsequent start still crosses the barrier.
        if (reason == ShutdownReason.HostMigration)
        {
            loadingRunner = sceneLoadedRunner = null;
            return;
        }
        ClearPartyLocal();
        Manager.ResetActorMutes();

        // Shutting down only the lobby runner (to start a match) needs nothing else
        if (SceneManager.GetActiveScene().buildIndex == MenuScene && !lobbyConnection)
        {
            RecoverMenu("CONNECTION LOST / RETURNING TO MENU", true, .01f);
            return;
        }
        Manager.ClearHostMigration();

        // The connection dropped mid-match: the menu offers to go straight back in
        // (not after being removed for being away or by the host: Manager.Idle.cs, Manager.Moderation.cs)
        if (!leaving && currentRoom != null && Manager.IsConnectionLoss(reason) &&
            ((lobbyConnection && !Manager.RemovedByHost) || (Manager.Instance != null && !Manager.Instance.MatchOver && !Manager.KickedForIdle && !Manager.RemovedByHost)))
        {
            rejoinRoom = currentRoom;
            rejoinRegion = null;
            RejoinAfterRestart = false;
            rejoinUntil = Time.realtimeSinceStartup + RejoinWindow;
            bool outbreakRetry = !lobbyConnection && Manager.Instance != null && Manager.Instance.IsCoop;
            // Dropped while the phone was away, or just after it came back from a short absence
            bool mobileRetry = mobileSuspended || (Time.realtimeSinceStartup - mobileResumedAt <= 15f &&
                mobileResumedAt - mobileBackgroundAt <= MobileRejoinPause);
            autoRejoinPending = outbreakRetry || mobileRetry;
            autoRejoinFromMobilePause = mobileSuspended && !outbreakRetry;
            autoRejoinAt = Time.realtimeSinceStartup + 4f;
        }
        else if (Manager.KickedForIdle || Manager.RemovedByHost) ClearRejoin();
        currentRoom = null;

        bool showDisconnect = !leaving && Manager.Instance != null && Manager.Instance.ShowDisconnected(reason);
        RecoverMenu("RETURNING TO MENU", true, showDisconnect ? 3f : .01f);
    }

    public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason)
    {
        Debug.Log($"Disconnected from the host: {reason}");
    }

    public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason)
    {
        Debug.LogWarning($"Couldn't connect to the host: {reason}");
    }

    public void OnPlayerJoined(NetworkRunner source, PlayerRef player)
    {
        if (source == runner && LobbyRoom.Current != null && LobbyRoom.Current.Owns(source))
            LobbyRoom.Current.MembershipChanged();
    }
    public void OnPlayerLeft(NetworkRunner source, PlayerRef player)
    {
        Manager.ForgetActorMute(source, player.PlayerId);
        if (source == lobbyTeamRunner && lobbyTeams != null) lobbyTeams.Remove(player.PlayerId);
        if (source == runner && LobbyRoom.Current != null && LobbyRoom.Current.Owns(source))
            LobbyRoom.Current.MembershipChanged();
    }
    public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input) { }
    public void OnConnectedToServer(NetworkRunner runner) { }
    public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { }
    public void OnUserSimulationMessage(NetworkRunner runner, SimulationMessagePtr message) { }
    public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data) { }
    public void OnReliableDataReceived(NetworkRunner source, PlayerRef player, ReliableKey key, ReadOnlySpan<byte> data)
    {
        if (source == runner && LobbyRoom.Current != null && LobbyRoom.Current.Owns(source))
            LobbyRoom.Current.Receive(player, key, data);
    }
    public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress) { }
    public void OnSceneLoadDone(NetworkRunner source)
    {
        if (source != runner || recoveringMenu || shutdownBlocked) return;
        if (loadingRunner == source)
        {
            loadingRunner = null;
            sceneLoadedRunner = source;
            sceneLoadCompletedAt = Time.realtimeSinceStartup;
        }
        menuSceneReadyRunner=SceneManager.GetActiveScene().buildIndex==MenuScene?source:null;
        if (menuSceneReadyRunner == null) expectedMenuPartyRunner = lobbyEntryRunner = null;
        else if (!source.IsSinglePlayer) expectedMenuPartyRunner = source;
        // Adoption is a one-time operation, not a license to reuse a despawned gameplay map.
        var sceneManager=source.GetComponent<NetworkSceneManagerDefault>();
        if(sceneManager!=null) sceneManager.IsSceneTakeOverEnabled=false;
        if(leaving || migrating) return;
        ObservePartySceneDone(source);
        if (LobbyRoom.IsScene && source.IsRunning && source.SessionInfo.IsValid)
            LobbyRoom.Enter(source);
    }
    // Once a match is joined, the loading screen can say which map is loading
    public void OnSceneLoadStart(NetworkRunner runner)
    {
        if (runner != this.runner || recoveringMenu || shutdownBlocked) return;
        menuSceneReadyRunner=null;
        loadingRunner = runner;
        sceneLoadedRunner = null;
        sceneLoadSince = Time.realtimeSinceStartup;
        Launcher.ExtendPartyConnectionForScene();
        if(migrating) { LoadingScreen.HoldForNetwork("RECONNECTING / LOADING SCENE"); return; }
        ObservePartySceneStart(runner);
        // Team handoffs are staged for either lobby deployment or immediate rotation and
        // consumed by Manager.AddPlayer. Do not clear them before the destination spawns.
        if (LobbyRoom.Current != null && LobbyRoom.Current.Owns(runner))
        {
            // Hand the borrowed menu drone back while the menu is still loaded. Done later, from the
            // unload's OnDisable/OnDestroy, its rebuilt gun and hands would survive into the map.
            LobbyRoom.Current.Suspend();
            LoadingScreen.Show("DEPLOYING SQUAD");
            LoadingScreen.HoldForNetwork("DEPLOYING SQUAD");
            LoadingScreen.SetMatch(runner);
            return;
        }
        if (SceneManager.GetActiveScene().buildIndex != MenuScene) return;
        bool waiting=ExpectsMenuParty(runner) || (LobbyRules.IsDedicated(LobbyFlags(runner))&&LobbyRules.NeedsReadyUp(LobbyFlags(runner)));
        if (!waiting)
        {
            if(!Launcher.PreparePartyMapLoading(runner) && LoadingScreen.Visible)
            {LoadingScreen.SetMatch(runner);LoadingScreen.SetStatus("LOADING MAP");}
            LoadingScreen.HoldForNetwork("LOADING MAP");
        }
        else if (LoadingScreen.Visible) LoadingScreen.HoldForNetwork("JOINING LOBBY");
    }
    public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
    public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }

    #endregion

    #region Host migration

    // The host left mid-match and Photon has picked a new one: this player, or someone else. The old
    // session shuts down, a new runner starts with the token, the map reloads and Manager rebuilds
    // the match from what everyone remembers of it (Manager.HostMigration.cs).
    public async void OnHostMigration(NetworkRunner oldRunner, HostMigrationToken token)
    {
        if (oldRunner != runner || migrating || recoveringMenu || shutdownBlocked) return;
        // MigrateHost sets these once it knows the role; an exception before that reports this migration, not the last
        migrationBegan = Time.realtimeSinceStartup;
        migrationHosting = false;
        try { await MigrateHost(oldRunner, token); }
        catch (Exception error)
        {
            Debug.LogException(error);
            migrating = false;
            Telemetry.HostMigration(false, migrationHosting, Time.realtimeSinceStartup - migrationBegan, "Exception", false);
            Manager.ClearHostMigration();
            if (!shutdownBlocked) RecoverMenu("HOST MIGRATION FAILED");
        }
    }

    // For the host_migration report if the migration throws
    private float migrationBegan;
    private bool migrationHosting;

    private async Task MigrateHost(NetworkRunner oldRunner, HostMigrationToken token)
    {
        Manager manager = Manager.Instance;
        // A standalone lobby has no gameplay Manager or scene objects to restore. Rebuild its
        // roster from the returning connections; deliberately cancel any pending deployment.
        bool inStandaloneLobby = LobbyRoom.IsScene && manager == null;
        int migrationFlags = LobbyFlags(oldRunner);
        int previousBotSeed = partyBotRunner == oldRunner ? partyBotSeed : 0;
        bool recoverParty = !oldRunner.IsSinglePlayer && LobbyRules.RecoverToLobby(migrationFlags,
            IsPartyTransitionPending(oldRunner), inStandaloneLobby, manager != null && manager.MatchOver);
        int lobbyScene = SceneUtility.GetBuildIndexByScenePath(LobbyRoom.ScenePath);
        if (leaving || endingParty || (!inStandaloneLobby && !recoverParty && (manager == null || manager.MatchOver)) || (recoverParty && lobbyScene < 0))
        {
            Telemetry.HostMigration(false, false, 0f, "Skipped", false);
            RecoverMenu("THE HOST LEFT THE MATCH");
            return;
        }

        migrating = true;
        // A late completion from the old runner must not resume a join during migration.
        ++menuRequestGeneration;
        CancelPartyTransition();
        bool hosting = token.GameMode == GameMode.Host;
        migrationHosting = hosting;
        migrationBegan = Time.realtimeSinceStartup;
        bool continuesMatch = !recoverParty && !inStandaloneLobby;
        int previousPreference = LobbyPreference(oldRunner);
        LobbyMatchSetup previousSetup = LobbyMatchSetup.Read(MatchProperties(oldRunner));
        int previousFlags = LobbyFlags(oldRunner);
        int previousGeneration = LobbyRules.Generation(previousFlags);
        if (recoverParty && TryPartyReturn(oldRunner, out LobbyMatchSetup pendingSetup, out int pendingGeneration))
        {
            previousSetup = pendingSetup;
            if (LobbyRules.IsNewerGeneration(pendingGeneration, previousGeneration)) previousGeneration = pendingGeneration;
        }
        // Every recovery gets a fresh runner; advance the room epoch only if returning from
        // gameplay rather than already waiting in the hangar. Never roll back an advertised epoch.
        else if (recoverParty && !LobbyRules.NeedsReadyUp(previousFlags)) previousGeneration = LobbyRules.Generation(LobbyRules.NextLobby(previousFlags));
        if (!inStandaloneLobby && !recoverParty) manager.SaveForHostMigration();
        else
        {
            Manager.ClearHostMigration();
            if (manager != null) manager.PreparePartyMigration();
            if (LobbyRoom.Current != null) LobbyRoom.Current.Suspend();
        }
        LoadingScreen.HoldForNetwork(hosting ? "THE HOST LEFT: YOU'RE HOSTING NOW" : "THE HOST LEFT: MOVING TO THE NEW HOST");
        if (oldRunner.SessionInfo.IsValid) LoadingScreen.SetMatch(oldRunner);
        int scene = recoverParty ? lobbyScene : SceneManager.GetActiveScene().buildIndex;

        await runnerGate.WaitAsync();
        try { await RetireRunner(ShutdownReason.HostMigration); }
        finally { runnerGate.Release(); }

        if (leaving)
        {
            migrating = false;
            Telemetry.HostMigration(false, hosting, Time.realtimeSinceStartup - migrationBegan, "Left", false);
            Manager.ClearHostMigration();
            RecoverMenu("RETURNING TO MENU");
            return;
        }

        NetworkRunner newRunner = await CreateRunner(menuRequestGeneration);
        RememberLobbyPreference(newRunner, previousPreference);
        RememberBotSeed(newRunner, previousBotSeed);
        if (hosting && previousBotSeed != 0)
        {
            lobbyTeamRunner = newRunner;
            lobbyBotSeed = previousBotSeed;
        }
        ReleaseMenuNetworkObjects();
        // A fresh runner cannot receive old-runner messages. Only the elected host carries
        // a local return intent; peers accept the new host's metadata/snapshot epoch.
        if (recoverParty || inStandaloneLobby) expectedMenuPartyRunner = newRunner;
        if (recoverParty && hosting)
            RememberPartyReturn(newRunner, previousSetup, previousGeneration);
        StartGameArgs args = new StartGameArgs
        {
            // The game mode and session come with the token
            HostMigrationToken = token,
            HostMigrationResume = ResumeAfterHostMigration,
            SceneManager = newRunner.GetComponent<NetworkSceneManagerDefault>(),
            ObjectProvider = newRunner.GetComponent<NetworkObjectTimer>(),
            CustomPhotonAppSettings = AppSettings(),
        };
        // The new host reloads the map; everyone else follows its scene
        if (hosting)
        {
            NetworkSceneInfo sceneInfo = new NetworkSceneInfo();
            sceneInfo.AddSceneRef(SceneRef.FromIndex(scene), LoadSceneMode.Single);
            args.Scene = sceneInfo;
        }

        Task<StartGameResult> pending = newRunner.StartGame(args);
        float began = Time.realtimeSinceStartup;
        while (!pending.IsCompleted)
        {
            bool loading = loadingRunner == newRunner;
            bool stopped = newRunner == null || newRunner == shutdownNotifiedRunner;
            if (leaving || stopped || LobbyRules.PhaseExpired(loading ? LobbyRules.ConnectionPhase.LoadingScene : LobbyRules.ConnectionPhase.Connecting,
                loading ? sceneLoadSince : sceneLoadedRunner == newRunner ? sceneLoadCompletedAt : began, Time.realtimeSinceStartup))
            {
                ObserveAbandonedConnection(pending);
                migrating = false;
                Telemetry.HostMigration(false, hosting, Time.realtimeSinceStartup - migrationBegan,
                    leaving ? "Left" : stopped ? "Disconnected" : "Timeout", false);
                Manager.ClearHostMigration();
                RecoverMenu(leaving ? "RETURNING TO MENU" : stopped ? "HOST MIGRATION FAILED" : "HOST MIGRATION TIMED OUT");
                return;
            }
            await Task.Yield();
        }
        StartGameResult result = await pending;
        migrating = false;
        bool resumed = result.Ok && CanAcceptConnection(newRunner, newRunner != null && newRunner.IsRunning);
        string failure = leaving ? "Left" : result.Ok ? "Disconnected" : result.ShutdownReason.ToString();
        Telemetry.HostMigration(resumed, hosting, Time.realtimeSinceStartup - migrationBegan,
            resumed ? "" : failure, resumed && continuesMatch);

        if (!resumed)
        {
            if (!leaving) Debug.LogWarning($"Couldn't carry on after the host left: {failure} {result.ErrorMessage}");
            Manager.ClearHostMigration();
            RecoverMenu(leaving ? "RETURNING TO MENU" : "THE HOST LEFT THE MATCH");
            return;
        }

        if ((inStandaloneLobby || recoverParty) && LobbyRoom.IsScene)
            LobbyRoom.Enter(newRunner);
    }

    // Called on the new host to restore the old host's objects. Nothing is restored from Fusion's
    // snapshot: players reconnect with new PlayerRefs, so Manager rebuilds the match itself and
    // everyone respawns.
    private void ResumeAfterHostMigration(NetworkRunner resumedRunner)
    {
        Debug.Log("Hosting the match after the host left");
    }

    #endregion
}
