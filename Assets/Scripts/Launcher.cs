using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Fusion;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

    [System.Serializable]
    public class MapData
    {
        public string name;
        public int scene;
        // Unticked maps are hidden from the create-room picker (e.g. while still in progress).
        public bool enabled = true;
    }

// The main menu (Menu.unity, build index 0): the player's profile, quick play, practice, the room
// list and join by code, and the create tab's match settings, which become the session's properties
// (see docs/gameplay/match-and-modes.md). Starting or joining goes through NetworkSession; failures
// show on the loading screen (a Quick play that fails falls back to an offline match vs bots). The look and layout are applied in code (Launcher.Style.cs, the front
// page in Launcher.Home.cs). Runs only in the menu; nothing here is networked.
public partial class Launcher : MonoBehaviour
{
    public InputField usernameField;
    public InputField roomnameField;
    public Text mapValue;
    public Slider maxPlayersSlider;
    public Text maxPlayersValue;

    // The kills to win, or the match length in minutes when the match is won on time (see Win By below)
    public Slider killsToWinSlider;
    public Text killsToWinValue;

    public static ProfileData myProfile = new ProfileData();

    public GameObject tabMain;
    public GameObject tabRooms;
    public GameObject tabCreate;

    public GameObject buttontRooms;

    private List<SessionInfo> roomList;
    // True while a match is being started or joined, so repeated clicks don't start a second one
    private bool starting;

    // Keep the actual menu scene visible while Fusion connects. A transparent input
    // shield prevents another menu action while the request is outstanding.
    private RectTransform partyConnection;
    private Text partyConnectionStatus;
    private Button cancelPartyConnection;
    private bool partyConnectionCancelling;
    private float partyConnectionDeadline;
    private const float PartyConnectionTimeout = 65f;
    private void ShowPartyConnection(string message)
    {
        if (partyConnection == null)
        {
            Canvas canvas = tabMain.GetComponentInParent<Canvas>(true);
            if (canvas == null) { LoadingScreen.Show(message); return; }
            var shield = UITheme.NewImage("Party connection input shield", canvas.transform, new Color(0,0,0,.06f), 0);
            shield.raycastTarget=true;
            partyConnection = shield.rectTransform;
            UITheme.Stretch(partyConnection);
            var band = UITheme.NewImage("Connection status", partyConnection, UITheme.Panel, UITheme.PanelRadius);
            band.rectTransform.anchorMin = new Vector2(.08f,.06f);
            band.rectTransform.anchorMax = new Vector2(.92f,.06f);
            band.rectTransform.pivot = new Vector2(.5f,0);
            band.rectTransform.sizeDelta = new Vector2(0,68);
            band.rectTransform.anchoredPosition = Vector2.zero;
            partyConnectionStatus = UITheme.NewText("Network status", band.transform, UITheme.MenuHeadingSize, UITheme.AccentText, TextAnchor.MiddleCenter);
            UITheme.Stretch(partyConnectionStatus.rectTransform);
            partyConnectionStatus.raycastTarget = false;
            partyConnectionStatus.rectTransform.offsetMin = new Vector2(12, 0);
            partyConnectionStatus.rectTransform.offsetMax = new Vector2(-156, 0);
            partyConnectionStatus.resizeTextForBestFit = true;
            partyConnectionStatus.resizeTextMinSize = 14;
            partyConnectionStatus.resizeTextMaxSize = 20;
            cancelPartyConnection = UITheme.NewButton(band.transform, "CANCEL", UITheme.ButtonStyle.Secondary, () => CancelConnection("CANCELLING CONNECTION"), UITheme.MenuHeadingSize, 50);
            RectTransform cancelRect = (RectTransform)cancelPartyConnection.transform;
            cancelRect.anchorMin = cancelRect.anchorMax = new Vector2(1, .5f);
            cancelRect.pivot = new Vector2(1, .5f);
            cancelRect.anchoredPosition = new Vector2(-9, 0);
            cancelRect.sizeDelta = new Vector2(138, 50);
        }
        if (partyConnectionCancelling) return;
        if (partyConnectionDeadline <= 0f)
        {
            partyConnectionDeadline = Time.realtimeSinceStartup + PartyConnectionTimeout;
            StartCoroutine(WatchPartyConnection());
        }
        cancelPartyConnection.interactable = true;
        partyConnection.SetAsLastSibling();
        partyConnection.gameObject.SetActive(true);
        partyConnectionStatus.text = message + "  /  CONNECTING…";
        MenuNavigation.PopModal(partyConnection);
        MenuNavigation.PushModal(partyConnection);
        if (MenuNavigation.UsingGamepad) MenuNavigation.Focus(cancelPartyConnection);
    }

    private IEnumerator WatchPartyConnection()
    {
        while (partyConnectionDeadline > 0f && !partyConnectionCancelling)
        {
            if (Time.realtimeSinceStartup >= partyConnectionDeadline)
            {
                CancelConnection("CONNECTION TIMED OUT");
                yield break;
            }
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if ((keyboard != null && keyboard.escapeKey.wasPressedThisFrame) || MenuNavigation.TakeBack())
            {
                CancelConnection("CANCELLING CONNECTION");
                yield break;
            }
            yield return null;
        }
    }

    private void CancelConnection(string reason)
    {
        if (partyConnectionCancelling) return;
        partyConnectionCancelling = true;
        partyConnectionDeadline = 0f;
        if (cancelPartyConnection != null) cancelPartyConnection.interactable = false;
        if (partyConnectionStatus != null) partyConnectionStatus.text = reason;
        NetworkSession.CancelPendingMenuConnection(reason);
    }

    private void HidePartyConnection()
    {
        partyConnectionDeadline = 0f;
        if (partyConnection == null) return;
        MenuNavigation.PopModal(partyConnection);
        partyConnection.gameObject.SetActive(false);
    }

    private void PartyConnectionFailed(string message)
    {
        HidePartyConnection();
        LoadingScreen.Hide();
        MenuDialog.Open("Connection unsuccessful", message, "CLOSE", UITheme.ButtonStyle.Primary, null, null);
    }

    internal static void ExtendPartyConnectionForScene()
    {
        var menu = Instance;
        if (menu != null && menu.partyConnectionDeadline > 0f && !menu.partyConnectionCancelling)
        {
            menu.partyConnectionDeadline = Time.realtimeSinceStartup + LobbyRules.ConnectionTimeout(LobbyRules.ConnectionPhase.LoadingScene);
            if (menu.partyConnectionStatus != null) menu.partyConnectionStatus.text = "LOADING LOBBY / PLEASE WAIT";
        }
    }

    internal static bool PreparePartyMapLoading(NetworkRunner runner)
    {
        if(Instance==null || Instance.partyConnection==null || !Instance.partyConnection.gameObject.activeInHierarchy) return false;
        Instance.HidePartyConnection();
        LoadingScreen.Show("LOADING MAP");
        LoadingScreen.SetMatch(runner);
        return true;
    }


    public MapData[] maps;
    // The same list for the map scenes (the next-map vote), which have no Launcher
    public static MapData[] Maps;
    private int currentmap = 0;

    // In MatchMode's order
    private static readonly string[] modeNames = { "FREE FOR ALL", "TEAM DEATHMATCH", "CAP GRAB", "GUN GAME", "TEAM CAP GRAB", "DOMINATION", "OUTBREAK", "GOLDEN CAP", "CAP HEIST" };
    // The order the mode list shows them in (ModeOrder: Team Cap Grab right under Cap Grab)
    private static int[] modeOrder => ModeOrder.Menu;
    private static readonly string[] modeShortNames = { "FFA", "TDM", "CAP", "GUN", "TEAM CAP", "DOM", "OUTBREAK", "GOLD", "HEIST" };
    // Cap Grab unless another mode was saved: the mode the range tutorial and first Practice teach
    private int currentmode = (int)MatchMode.CapGrab;
    private Text modeValue;

    // Bots to fill the room with (they make way as people join). 0 = none.
    private const int MaxBots = 7;
    private int currentbots = DefaultBots;
    // What a new room starts with, so two friends aren't alone on a big map. Quick play (when it finds no
    // open match and hosts one) and practice use it even if bots were turned off in the create tab.
    private const int DefaultBots = 5;
    private Text botsValue;
    // How well the bots play (BotLogic.Easy to Hard)
    private int currentBotSkill = BotLogic.Normal;
    private Text botSkillValue;

    // How the match is won: the first to a number of kills, or the most kills when the time runs out.
    // The kills slider row sets whichever it is, and each keeps its own value.
    private const int WinByKills = 0, WinByTime = 1;
    // Unless a value was saved: Cap Grab modes start at 10 caps (as Practice does), Free For All at 15
    // kills, Team Deathmatch at 20 team kills
    // Cap Grab's and Team Deathmatch's default is AUTO (0): the target follows the number of players (CapObjectiveRules.AutoTargetFor)
    private const int MaxKillsToWin = 50, DefaultKillsToWin = 20, DefaultAutoToWin = 0, DefaultFreeForAllKills = 15;
    private const int MaxMatchMinutes = 20, DefaultMatchMinutes = 5;
    private int currentWinBy = WinByKills;
    private int killsToWin = DefaultAutoToWin;
    private int matchMinutes = DefaultMatchMinutes;
    private Text winByValue;
    private const string SetupPrefs = "menu.create.";
    private bool createUnlisted = true;
    private bool createSetupOpen;

    public void Awake()
    {
        Instance = this;
        Maps = maps;
        Manager.NextMapName = null;
        myProfile = Data.LoadProfile();
        usernameField.text = myProfile.username;
        CreateModeButton();
        CreateBotsButton();
        CreateBotSkillButton();
        CreateWinByButton();
        // Each goes in just above Quit, so they read in this order: Practice, Customize, Settings, Quit
        CreateColumnButton("PRACTICE", Practice);
        CreateColumnButton("CUSTOMIZE", () => { if (customizeMenu != null) customizeMenu.Open(); });
        GameObject settingsButton = CreateColumnButton("SETTINGS", () => { if (settingsMenu != null) settingsMenu.Open(); });
        // The player model in the menu wears your hat too, in the logo's colour...
        DressMenuModel();
        GameSettings.HatChanged += DressMenuModel;
        // ...and is the same little drone as in a match
        DroneBody.DressSceneModels(PlayerCap.LogoColor, GameSettings.Face);
        // ...showing your face, and changing face when you pick another in Customize
        GameSettings.FaceChanged += DressMenuFace;
        // ...in your drone skin
        DressMenuSkin();
        GameSettings.DroneSkinChanged += DressMenuSkin;
        GameSettings.HandStyleChanged += DressMenuSkin;
        ShowWordmark();
        ApplyStyle();
        BuildHome();
        // The settings panel, built from the styled menu's own button, slider and label
        if (settingsButton != null)
        {
            settingsMenu = SettingsMenu.CreateForMainMenu(tabMain.transform.parent, tabMain, settingsButton, maxPlayersSlider, maxPlayersValue);
            customizeMenu = CustomizeMenu.CreateForMainMenu(tabMain.transform.parent, tabMain, settingsButton, maxPlayersValue);
        }
        BuildMenuChrome();
        MenuScenery.Create();
        MenuAudio.Create();
        if (!inviteUsed && Browser.IsBrowser)
            NetworkSession.PreferInviteRegion(RoomCodes.RegionFromUrl(Application.absoluteURL));
        Connect();
        // Taken at once, so a menu that never reaches Start's fallback (a party's return) can't leave it set
        fallbackPending = quickPlayFallback;
        quickPlayFallback = false;
        // A returning party must keep the overlay until the shared lobby is initialized.
        if (!fallbackPending && !LobbyRoom.IsScene && !NetworkSession.ExpectsMenuParty(NetworkSession.Runner) && !NetworkSession.IsPartyTransitionPending(NetworkSession.Runner)) LoadingScreen.Hide(0.15f);
        // Build it now (after the font is set up by ApplyStyle) rather than on the first Play click
        LoadingScreen.Prepare();
        GamePrewarmer.Begin();
    }

    // Opened from an invite link (the browser version's address with ?code=KXQT): straight into
    // that match. Once only: the code is taken out of the address, so the menu stays put when the
    // player comes back to it.
    private static bool inviteUsed;

    private void Start()
    {
#if DEVELOPMENT_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
        if (SessionProbe.Enabled) return;
#endif
        if (LobbyRoom.IsScene || NetworkSession.ExpectsMenuParty(NetworkSession.Runner) || NetworkSession.IsPartyTransitionPending(NetworkSession.Runner)) return;
        StartUpdateCheck();
        if (fallbackPending)
        {
            fallbackPending = false;
            StartCoroutine(QuickPlayFallback());
            return;
        }
        if (GamePrewarmer.Ready) Open();
        else
        {
            LoadingScreen.Cover("PREPARING");
            StartCoroutine(OpenWhenWarm());
        }
    }

    // The first time the menu opens: behind the loading screen until the shared assets are ready, as making
    // them stutters. A slow device gets the menu after LongestWarmup and does the rest there.
    private const float LongestWarmup = 20f;

    private IEnumerator OpenWhenWarm()
    {
        yield return GamePrewarmer.BeforeMenu(LongestWarmup);
        LoadingScreen.Hide();
        Open();
    }

    private void Open()
    {
        string inviteCode = !inviteUsed && Browser.IsBrowser ? RoomCodes.FromUrl(Application.absoluteURL) : null;
        bool needsName = string.Equals(myProfile.username, ProfileData.DefaultUsername, System.StringComparison.OrdinalIgnoreCase);
        bool offerRange = inviteCode == null && !myProfile.completedRangeDrill &&
            PlayerPrefs.GetInt(RangeWelcomeSeenKey) == 0;
        if ((needsName || offerRange) && ShowWelcome(needsName, offerRange, inviteCode)) return;
        if (inviteCode != null) StartCoroutine(JoinInvite(inviteCode));
        else StartCoroutine(OfferQuickPlay());
    }

    private IEnumerator JoinInvite(string code)
    {
        inviteUsed = true;
        Browser.ClearUrlQuery();
        // A moment for the menu to get going, then wait for the lobby connection: it picks the region
        // the join goes to, and starting the join on its runner while it still connects fails
        yield return new WaitForSecondsRealtime(0.5f);
        float giveUp = Time.realtimeSinceStartup + 15f;
        while (NetworkSession.LobbyJoining && Time.realtimeSinceStartup < giveUp) yield return null;
        if (joinCodeField != null) joinCodeField.text = code;
        JoinWithCode();
    }

    private void OnEnable()
    {
        NetworkSession.SessionListUpdated += OnRoomListUpdate;
        NetworkSession.LobbyFailed += OnLobbyFailed;
    }

    private void OnDisable()
    {
        if (inviteScan != null)
        {
            StopCoroutine(inviteScan);
            inviteScan = null;
            Browser.StopQrScan();
        }
        NetworkSession.SessionListUpdated -= OnRoomListUpdate;
        NetworkSession.LobbyFailed -= OnLobbyFailed;
    }

    // The room list couldn't connect: say so in the list (quick play and practice still work, practice
    // even offline) and try again in a few seconds
    private const float LobbyRetrySeconds = 5f;

    private void OnLobbyFailed()
    {
        if (this == null) return;
        ShowRoomsEmptyState(true, $"<color={UITheme.Hex(UITheme.DangerText)}>COULDN'T REACH THE MATCH SERVER</color>\n<size={UITheme.MenuCaptionSize}><color={UITheme.Hex(UITheme.MutedText)}>RETRYING  ·  PRACTICE WORKS OFFLINE</color></size>");
        CancelInvoke(nameof(Connect));
        Invoke(nameof(Connect), LobbyRetrySeconds);
    }

    internal static void HideForParty()
    {
        Launcher menu=Instance;
        if(menu==null) return;
        menu.HidePartyConnection();
        menu.CancelInvoke();
        menu.StopAllCoroutines();
        GameSettings.HatChanged-=menu.DressMenuModel;
        GameSettings.FaceChanged-=menu.DressMenuFace;
        GameSettings.DroneSkinChanged-=menu.DressMenuSkin;
        GameSettings.HandStyleChanged-=menu.DressMenuSkin;
        Canvas canvas=menu.tabMain!=null?menu.tabMain.GetComponentInParent<Canvas>():null;
        menu.enabled=false;
        if(canvas!=null) canvas.gameObject.SetActive(false);
    }

    internal static bool CanRestoreAfterParty =>
        Instance!=null && Instance.tabMain!=null && MenuScenery.LobbyStageReady &&
        Instance.tabMain.GetComponentInParent<Canvas>(true)!=null;

    internal static bool RestoreAfterParty()
    {
        var menu=Instance;
        if(!CanRestoreAfterParty) return false;
        var canvas=menu.tabMain.GetComponentInParent<Canvas>(true);
        menu.starting=false;
        menu.HidePartyConnection();
        canvas.gameObject.SetActive(true);
        menu.enabled=true;
        GameSettings.HatChanged-=menu.DressMenuModel;
        GameSettings.HatChanged+=menu.DressMenuModel;
        GameSettings.FaceChanged-=menu.DressMenuFace;
        GameSettings.FaceChanged+=menu.DressMenuFace;
        GameSettings.DroneSkinChanged-=menu.DressMenuSkin;
        GameSettings.HandStyleChanged-=menu.DressMenuSkin;
        GameSettings.DroneSkinChanged+=menu.DressMenuSkin;
        GameSettings.HandStyleChanged+=menu.DressMenuSkin;
        menu.DressMenuSkin();
        menu.TabOpenMain();
        LoadingScreen.Hide();
        return true;
    }

    private void OnDestroy()
    {
        HidePartyConnection();
        if (Instance == this) Instance = null;
        if (MenuNavigation.Home == quickPlayButton) MenuNavigation.Home = null;
        GameSettings.HatChanged -= DressMenuModel;
        GameSettings.FaceChanged -= DressMenuFace;
        GameSettings.DroneSkinChanged -= DressMenuSkin;
        GameSettings.HandStyleChanged -= DressMenuSkin;
    }

    // Puts the hat picked in Customize on the menu's player model
    private void DressMenuModel()
    {
        PlayerCap.AttachToSceneHeads(PlayerCap.LogoColor, GameSettings.Hat);
    }

    // Shows the face picked in Customize on the menu's player model (see PreviewFace)
    private void DressMenuFace() => PreviewFace(GameSettings.Face);

    // Shows a face on the menu's player model: the one picked, or one being looked at in Customize
    // (locked: a locked face, drawn as a dim grey hologram). The model is the drone with a Head-tagged
    // sphere for a head (the background bots' heads, built by MenuBattle, aren't tagged).
    public static void PreviewFace(int face, bool locked = false)
    {
        foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!t.CompareTag("Head") || t.GetComponent<MeshFilter>() == null || t.parent == null) continue;
            DroneBody drone = t.parent.GetComponent<DroneBody>();
            if (drone != null) drone.SetFace(face, locked);
        }
    }

    private void DressMenuSkin() => PreviewSkin(GameSettings.DroneSkin, GameSettings.HandStyle);

    // Puts a drone skin and hands on the menu's player model: the one worn, or one being looked at in Customize
    public static void PreviewSkin(int skin, int handStyle)
    {
        foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!t.CompareTag("Head") || t.GetComponent<MeshFilter>() == null || t.parent == null) continue;
            DroneBody drone = t.parent.GetComponent<DroneBody>();
            if (drone == null) continue;
            drone.SetSkin(skin);
            drone.HandStyle = handStyle;
        }
    }

    // Holds a reaction on the menu's player model's face (Customize's reaction preview; Normal: none)
    public static void PreviewReaction(FaceMood mood)
    {
        foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!t.CompareTag("Head") || t.GetComponent<MeshFilter>() == null || t.parent == null) continue;
            DroneBody drone = t.parent.GetComponent<DroneBody>();
            if (drone != null) drone.PreviewReaction(mood);
        }
    }

    // Joins the session lobby so the room list fills in. The app version (set from the release
    // tag by GitHub Actions) keeps players on different builds apart.
    public void Connect ()
    {
        if (starting) return;
        NetworkSession.JoinLobby();
    }

    // Quick play: join any open match, or host one with the create tab's current settings (and
    // bots, so the match starts at once)
    public async void Join ()
    {
        if (starting) return;
        starting = true;
        // Someone who found Quick Play on their own needn't be offered it after the first session
        if (myProfile != null && myProfile.newPlayerFlow && !myProfile.offeredQuickPlay)
        {
            myProfile.offeredQuickPlay = true;
            Data.SaveProfile(myProfile);
        }
        PrepareProfile();
        // Quick play from the main tab never opened the create tab, so make sure the map is a playable one
        if (!maps[currentmap].enabled) currentmap = NextEnabledMap(0);
        LoadingScreen.Show("FINDING A MATCH");
        Dictionary<string, SessionProperty> properties = RoomProperties();
        if (currentbots == 0) properties["bots"] = DefaultBots;
        StartGameResult result;
        // Whatever fails (no connection, a timeout, no room to host), Quick play still ends in a match:
        // an offline one against bots. A timeout or failure that already returns to the menu starts it
        // once the menu is back (Start). Set before the attempt, so a menu that reloads before this
        // method resumes still sees it, and cleared only where nothing reloaded the menu.
        quickPlayFallback = true;
        float began = Time.realtimeSinceStartup;
        try { result = await NetworkSession.JoinRandomOrHost((int)maxPlayersSlider.value, properties, maps[currentmap].scene); }
        catch (System.OperationCanceledException) { Telemetry.QuickPlay("cancelled", Time.realtimeSinceStartup - began, ShutdownReason.Ok); return; }
        catch (System.Exception error)
        {
            Debug.LogException(error);
            Telemetry.QuickPlay("error", Time.realtimeSinceStartup - began, ShutdownReason.Error);
            NetworkSession.CancelPendingMenuConnection("CONNECTION FAILED");
            return;
        }
        starting = false;
        if (result.Ok)
        {
            quickPlayFallback = false;
            NetworkRunner joined = NetworkSession.Runner;
            Telemetry.QuickPlay(joined != null && joined.IsServer ? "hosted" : "joined", Time.realtimeSinceStartup - began, result.ShutdownReason);
        }
        else
        {
            Telemetry.QuickPlay("bots", Time.realtimeSinceStartup - began, result.ShutdownReason);
            Debug.LogWarning("Quick play failed: " + result.ShutdownReason + " " + result.ErrorMessage + "; starting a match vs bots");
            if (this != null)
            {
                quickPlayFallback = false;
                StartPractice(false, QuickPlayFallbackStatus);
            }
        }
    }

    // Quick play couldn't reach or host an online match: the menu that comes back starts one vs bots
    private static bool quickPlayFallback;
    private bool fallbackPending;
    private const string QuickPlayFallbackStatus = "NO ONLINE MATCH / STARTING A MATCH VS BOTS";

    private IEnumerator QuickPlayFallback()
    {
        // Let the menu finish building first (the loading screen stays up meanwhile: Awake)
        yield return null;
        yield return null;
        if (this != null && !starting) StartPractice(false, QuickPlayFallbackStatus);
    }

    // Why joining someone's match failed, in the words the menu shows
    internal static string JoinFailure(ShutdownReason reason) =>
        reason == ShutdownReason.GameIsFull ? "THAT MATCH IS FULL" :
        reason == ShutdownReason.GameClosed ? "ROOM TEMPORARILY CLOSED / TRY AGAIN" :
        "COULDN'T JOIN THE MATCH / " + ConnectionFailure(reason);

    // A short reason for a failed start, so a player (or a bug report) can tell the cases apart
    internal static string ConnectionFailure(ShutdownReason reason)
    {
        switch (reason)
        {
            case ShutdownReason.GameIsFull: return "THE MATCH IS FULL";
            case ShutdownReason.GameClosed: return "THE MATCH IS CLOSED";
            case ShutdownReason.GameNotFound: return "NO MATCH FOUND";
            case ShutdownReason.ConnectionTimeout:
            case ShutdownReason.PhotonCloudTimeout:
            case ShutdownReason.OperationTimeout: return "CONNECTION TIMED OUT";
            case ShutdownReason.ConnectionRefused: return "CONNECTION REFUSED";
            case ShutdownReason.InvalidAuthentication:
            case ShutdownReason.CustomAuthenticationFailed: return "SIGN-IN FAILED";
            case ShutdownReason.MaxCcuReached: return "SERVERS ARE FULL / TRY AGAIN LATER";
            case ShutdownReason.InvalidRegion: return "REGION UNAVAILABLE";
            case ShutdownReason.InvalidArguments: return "INVALID MATCH SETTINGS";
            default: return "ERROR " + reason.ToString().ToUpperInvariant();
        }
    }

    // Practice: an offline match against bots on the create tab's map, with its bots (5 unless a number
    // was picked there). Until the player has won a Practice match it is Easy Cap Grab, first to 10 caps
    // with no clock; after that it uses the create tab's mode, bot skill and win condition. Nothing to
    // connect to, so it starts at once and works with nobody online.
    public void Practice() => StartPractice(false);

    private async void StartPractice(bool range, string status = null)
    {
        if (starting) return;
        starting = true;
        PrepareProfile();
        if (!maps[currentmap].enabled) currentmap = NextEnabledMap(0);
        Dictionary<string, SessionProperty> properties = RoomProperties();
        if (currentbots == 0) properties["bots"] = DefaultBots;
        if (!myProfile.wonPractice)
        {
            properties["mode"] = (int)MatchMode.CapGrab;
            properties["botskill"] = BotLogic.Easy;
            properties.Remove("matchlength");
            properties["killcount"] = 10;
        }
        int practiceMode = (int)properties["mode"];
        int sceneIndex = maps[currentmap].scene;
        if (range)
        {
            // The range itself is a free-for-all with one bot, no clock and the old kill limit. The match
            // it starts (Manager.ReloadRangeMap) restores the Practice settings kept under these keys.
            properties["practicebots"] = currentbots == 0 ? DefaultBots : currentbots;
            properties["practicemode"] = practiceMode;
            if (properties.TryGetValue("matchlength", out var length) && (int)length > 0) properties["practicelength"] = length;
            else properties["practicekills"] = properties["killcount"];
            properties.Remove("matchlength");
            properties["killcount"] = 10;
            properties["bots"] = 1;
            properties["mode"] = (int)MatchMode.FreeForAll;
            properties["mapname"] = Manager.RangeMapName;
            LoadingScreen.Show("LOADING MAP", Manager.RangeMapName, "");
            sceneIndex = SceneUtility.GetBuildIndexByScenePath(Manager.RangeScenePath);
            if (sceneIndex < 0)
            {
                starting = false;
                LoadingScreen.Fail("SHOOTING RANGE SCENE IS MISSING");
                return;
            }
        }
        else LoadingScreen.Show(status ?? "STARTING PRACTICE", maps[currentmap].name, LoadingScreen.ModeName(practiceMode));
        StartGameResult result;
        try { result = await NetworkSession.Practice(properties, sceneIndex); }
        catch (System.OperationCanceledException) { return; }
        catch (System.Exception error) { Debug.LogException(error); NetworkSession.CancelPendingMenuConnection("PRACTICE FAILED"); return; }
        starting = false;
        if (!result.Ok)
        {
            Debug.LogWarning("Couldn't start practice: " + result.ShutdownReason);
            Telemetry.ConnectFailed("practice", result.ShutdownReason);
            LoadingScreen.Fail("COULDN'T START PRACTICE / " + ConnectionFailure(result.ShutdownReason));
        }
    }

    public async void Create()
    {
        if (starting) return;
        SaveCreateSetup();
        starting = true;
        PrepareProfile();
        ShowPartyConnection("CREATING LOBBY");
        Dictionary<string, SessionProperty> properties = RoomProperties();
        // The room list shows the name typed in the create tab (the room code is the session's name)
        string typedTitle = TextRules.CleanName(roomnameField.text, TextRules.MaxTitleLength);
        if (typedTitle.Length > 0) properties["title"] = typedTitle;
        // A created room waits in a lobby until everyone is ready or the host starts it (Manager.Lobby.cs).
        // Quick play and practice start by themselves.
        properties["lobby"] = LobbyRules.WithUnlisted(LobbyRules.ReadyUp, createUnlisted);
        StartGameResult result;
        try { result = await NetworkSession.Host((int)maxPlayersSlider.value, properties, maps[currentmap].scene); }
        catch (System.OperationCanceledException) { return; }
        catch (System.Exception error) { Debug.LogException(error); if (this != null && !partyConnectionCancelling) CancelConnection("CONNECTION FAILED"); return; }
        if (this == null || partyConnectionCancelling) return;
        starting = false;
        if (!result.Ok)
        {
            Debug.LogWarning("Couldn't create the room: " + result.ShutdownReason);
            Telemetry.ConnectFailed("host", result.ShutdownReason);
            PartyConnectionFailed("COULDN'T CREATE THE MATCH / " + ConnectionFailure(result.ShutdownReason));
        }
    }

    // The match settings, shared with everyone through the session (and shown in the room list)
    private Dictionary<string, SessionProperty> RoomProperties()
    {
        Dictionary<string, SessionProperty> properties = new Dictionary<string, SessionProperty>();
        properties.Add("map", currentmap);
        // Both limits, the one the match isn't won on as 0: Fusion only updates properties a room was
        // created with, so a lobby that later switches between kills and time (LobbyMatchSetup) needs
        // both keys. Leaving the map name to "map" (NetworkSession.MapName) keeps a hosted lobby within
        // Fusion's 10 custom session properties (exactly 10, with "lobby", "coop" and "web").
        bool timed = currentWinBy == WinByTime;
        properties.Add("matchlength", timed ? matchMinutes * 60 : 0);
        properties.Add("killcount", timed ? 0 : FixedObjectiveTarget > 0 ? FixedObjectiveTarget : LobbySetupRules.RoomTarget(ScoreTarget));
        properties.Add("mode", currentmode);
        properties.Add("coop", 0);
        properties.Add("bots", currentbots);
        properties.Add("botskill", currentBotSkill);
        // What the room list calls it, unless a name was typed in the create tab
        string owner = myProfile != null ? TextRules.CleanName(myProfile.username) : "";
        properties.Add("title", ((owner.Length > 0 ? owner : "PLAYER") + "'S MATCH").ToUpperInvariant());
        return properties;
    }

    // The Map button (and the Mode and Bots buttons made from it) opens a list of the choices
    public void ChangeMap()
    {
        System.Collections.Generic.List<int> enabled = new System.Collections.Generic.List<int>();
        for (int i = 0; i < maps.Length; i++) if (maps[i].enabled) enabled.Add(i);
        if (enabled.Count == 0) return;
        string[] options = new string[enabled.Count];
        Sprite[] artwork = new Sprite[enabled.Count];
        for (int i = 0; i < options.Length; i++)
        {
            options[i] = maps[enabled[i]].name.ToUpperInvariant();
            artwork[i] = UITheme.MapThumbnail(maps[enabled[i]].scene);
        }
        OptionPicker.Open(mapCard != null ? mapCard : ButtonOf(mapValue), options, enabled.IndexOf(currentmap), i =>
        {
            currentmap = enabled[i];
            mapValue.text = UITheme.Option("MAP", maps[currentmap].name.ToUpper());
            RefreshMapCard();
        }, artwork: artwork);
    }

    private static Button ButtonOf(Text label) => label != null ? label.GetComponentInParent<Button>() : null;

    // First enabled map at or after 'start' (wrapping around). Falls back to 0 if none are enabled.
    private int NextEnabledMap(int start)
    {
        for (int i = 0; i < maps.Length; i++)
        {
            int index = (start + i) % maps.Length;
            if (maps[index].enabled) return index;
        }
        return 0;
    }

    public void ChangeMode()
    {
        string[] names = new string[modeOrder.Length];
        int selected = 0;
        for (int i = 0; i < modeOrder.Length; i++)
        {
            names[i] = modeNames[modeOrder[i]];
            if (modeOrder[i] == currentmode) selected = i;
        }
        OptionPicker.Open(ButtonOf(modeValue), names, selected, i =>
        {
            currentmode = modeOrder[i];
            RefreshModeText();
            // What the match is won by depends on the mode (caps, kills or the gun ladder)
            RefreshWinBy();
        });
    }

    private void RefreshModeText()
    {
        if (modeValue != null) modeValue.text = UITheme.Option("MODE", modeNames[currentmode]);
        RefreshModeCards();
        RefreshCreateGroups();
    }

    // A mode card in the create tab picked
    private void PickMode(int mode)
    {
        currentmode = mode;
        RefreshModeText();
        RefreshWinBy();
    }

    public void ChangeBots()
    {
        string[] options = new string[MaxBots + 1];
        for (int i = 0; i <= MaxBots; i++) options[i] = i == 0 ? "OFF" : i.ToString();
        OptionPicker.Open(ButtonOf(botsValue), options, currentbots, i =>
        {
            currentbots = i;
            RefreshBotsText();
        });
    }

    private void RefreshBotsText()
    {
        if (botsValue != null) botsValue.text = UITheme.Option("BOTS", currentbots == 0 ? "OFF" : currentbots.ToString());
        RefreshCreateGroups();
    }

    public void ChangeBotSkill()
    {
        OptionPicker.Open(ButtonOf(botSkillValue), BotLogic.SkillNames, currentBotSkill, i =>
        {
            currentBotSkill = i;
            RefreshBotSkillText();
        });
    }

    private void RefreshBotSkillText()
    {
        if (botSkillValue != null) botSkillValue.text = UITheme.Option("BOT SKILL", BotLogic.SkillNames[currentBotSkill]);
    }

    public void ChangeWinBy()
    {
        string[] names = { GunGamePicked ? "LADDER" : FixedObjectiveTarget > 0 ? "SCORE" : ScoreWord, "TIME" };
        OptionPicker.Open(ButtonOf(winByValue), names, currentWinBy, i =>
        {
            currentWinBy = i;
            RefreshWinBy();
        });
    }

    // What a score counts in the mode picked: caps in Cap Grab, kills otherwise
    private string ScoreWord => currentmode == (int)MatchMode.GoldenCap ? "SECONDS" : currentmode == (int)MatchMode.CapHeist ? "CAPTURES" : currentmode == (int)MatchMode.CapGrab || currentmode == (int)MatchMode.TeamCapGrab ? "CAPS" : "KILLS";
    private bool GunGamePicked => currentmode == (int)MatchMode.GunGame;
    // Domination is won at a fixed team score (DominationRules.ScoreToWin), so there's no number to pick either
    private bool DominationPicked => currentmode == (int)MatchMode.Domination;
    private bool refreshingWinBy;
    private bool AutoTargetPicked => CapObjectiveRules.AllowsAutoTarget(currentmode);
    // The score to win as picked: 0 is AUTO in Cap Grab and Team Deathmatch; other modes never get AUTO
    private int ScoreTarget => killsToWin > 0 || AutoTargetPicked ? killsToWin
        : currentmode == (int)MatchMode.FreeForAll ? DefaultFreeForAllKills : DefaultKillsToWin;
    private string ScoreTargetText => ScoreTarget <= 0 ? "AUTO" : ScoreTarget.ToString();
    private int FixedObjectiveTarget => DominationPicked ? DominationRules.ScoreToWin : currentmode == (int)MatchMode.GoldenCap ? CapObjectiveRules.GoldenScoreToWin : currentmode == (int)MatchMode.CapHeist ? CapObjectiveRules.HeistScoreToWin : 0;

    // The Win By button, and the slider row under it showing the kills (or caps) to win or the
    // match length. Gun Game is always won at the top of its ladder, so there's no number to pick.
    private void RefreshWinBy()
    {
        string winBy = currentWinBy == WinByTime ? "TIME" : GunGamePicked ? "LADDER" : FixedObjectiveTarget > 0 ? $"SCORE ({FixedObjectiveTarget} {(DominationPicked ? "POINTS" : ScoreWord)})" : ScoreWord;
        if (winByValue != null) winByValue.text = UITheme.Option("WIN BY", winBy);
        if (killsToWinSlider == null) return;

        bool time = currentWinBy == WinByTime;
        Transform sliderRow = killsToWinSlider.transform.parent;
        if (sliderRow != null) sliderRow.gameObject.SetActive(time || (!GunGamePicked && FixedObjectiveTarget == 0));
        Text label = sliderRow != null ? sliderRow.Find("Text")?.GetComponent<Text>() : null;
        if (label != null) label.text = time ? "MATCH LENGTH" : ScoreWord + " TO WIN";
        // Without calling ChangeKillsToWinSlider, which would save the value under the other setting: a new
        // range clamps the old value and fires the slider's change event, so it's ignored meanwhile
        int shown = time ? matchMinutes : ScoreTarget;
        refreshingWinBy = true;
        killsToWinSlider.minValue = !time && AutoTargetPicked ? 0 : 1;
        killsToWinSlider.maxValue = time ? MaxMatchMinutes : MaxKillsToWin;
        killsToWinSlider.SetValueWithoutNotify(shown);
        refreshingWinBy = false;
        RefreshKillsToWinText();
    }

    private void RefreshKillsToWinText()
    {
        if (killsToWinValue == null) return;
        killsToWinValue.text = currentWinBy == WinByTime ? matchMinutes + " MIN" : ScoreTargetText;
        RefreshCreateSummary();
    }

    // Replaces the "Capshots" title text on each menu tab with the wordmark logo
    // (Assets/Resources/UI/CapshotsWordmark.png). Done here so the scene needn't change.
    private void ShowWordmark()
    {
        Sprite wordmark = Resources.Load<Sprite>("UI/CapshotsWordmark");
        if (wordmark == null) return; // keep the text title

        foreach (Text title in tabMain.transform.parent.GetComponentsInChildren<Text>(true))
        {
            if (title.name != "Logo" || title.text != "Capshots") continue;

            // The Text and Image can't share a GameObject, so the logo goes on a child centred on the title
            GameObject logo = new GameObject("Wordmark", typeof(RectTransform), typeof(Image));
            RectTransform rect = (RectTransform)logo.transform;
            rect.SetParent(title.transform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            // A little wider than the old text title; the height follows the logo's shape
            float width = 380f;
            rect.sizeDelta = new Vector2(width, width * wordmark.rect.height / wordmark.rect.width);

            Image image = logo.GetComponent<Image>();
            image.sprite = wordmark;
            image.preserveAspect = true;
            image.raycastTarget = false;

            title.enabled = false;
        }
    }

    private SettingsMenu settingsMenu;
    private CustomizeMenu customizeMenu;

    // Adds a button (Customize, then Settings) to the main tab's column, above Quit (or at the end),
    // by copying one of its buttons. Returns it, or null if the column isn't there.
    private GameObject CreateColumnButton(string text, UnityEngine.Events.UnityAction onClick)
    {
        Transform anchor = tabMain != null ? tabMain.transform.Find("Anchor") : null;
        if (anchor == null) return null;

        Button template = null;
        Transform quit = null;
        foreach (Transform child in anchor)
        {
            Button candidate = child.GetComponent<Button>();
            Text label = candidate != null ? candidate.GetComponentInChildren<Text>(true) : null;
            if (label == null) continue;
            if (template == null) template = candidate;
            if (label.text.ToUpperInvariant().Contains("QUIT")) quit = child;
        }
        if (template == null) return null;

        GameObject copy = Instantiate(template.gameObject, anchor);
        copy.name = text.Substring(0, 1) + text.Substring(1).ToLowerInvariant();
        copy.transform.SetSiblingIndex(quit != null ? quit.GetSiblingIndex() : anchor.childCount - 1);
        Button button = copy.GetComponent<Button>();
        // The copy still opens whatever the original did: switch that off, keep anything else (like a click sound)
        for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
        {
            if (button.onClick.GetPersistentTarget(i) is Launcher)
            {
                button.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
            }
        }
        button.onClick.AddListener(onClick);
        copy.GetComponentInChildren<Text>(true).text = text;
        return copy;
    }

    // Adds a "Mode" button under the "Map" button in the create-room tab by copying it,
    // and moves the rows below it down, so the menu scene doesn't need editing
    private void CreateModeButton()
    {
        modeValue = CopyMapRow(mapValue, "Mode", ChangeMode);
        RefreshModeText();
    }

    // And a "Bots" button under that
    private void CreateBotsButton()
    {
        botsValue = CopyMapRow(modeValue != null ? modeValue : mapValue, "Bots", ChangeBots);
        RefreshBotsText();
    }

    // And a "Bot Skill" button under that
    private void CreateBotSkillButton()
    {
        botSkillValue = CopyMapRow(botsValue != null ? botsValue : mapValue, "Bot Skill", ChangeBotSkill);
        RefreshBotSkillText();
    }

    // And a "Win By" button under that
    private void CreateWinByButton()
    {
        Text above = botSkillValue != null ? botSkillValue : botsValue;
        winByValue = CopyMapRow(above != null ? above : mapValue, "Win By", ChangeWinBy);
        RefreshWinBy();
    }

    // A copy of the "Map" button placed under the row holding 'above', calling onClick instead of
    // ChangeMap. Returns its label.
    private Text CopyMapRow(Text above, string rowName, UnityEngine.Events.UnityAction onClick)
    {
        if (mapValue == null || above == null) return null;

        RectTransform mapRow = mapValue.transform.parent as RectTransform;
        RectTransform aboveRow = above.transform.parent as RectTransform;
        if (mapRow == null || aboveRow == null || aboveRow.parent == null) return null;

        const float rowSpacing = 60f;
        float aboveY = aboveRow.anchoredPosition.y;

        foreach (Transform sibling in aboveRow.parent)
        {
            RectTransform row = sibling as RectTransform;
            if (row != null && row != aboveRow && row.anchoredPosition.y < aboveY - 1f)
            {
                row.anchoredPosition -= new Vector2(0f, rowSpacing);
            }
        }

        GameObject newRow = Instantiate(mapRow.gameObject, aboveRow.parent);
        newRow.name = rowName;
        newRow.transform.SetSiblingIndex(aboveRow.GetSiblingIndex() + 1);
        ((RectTransform)newRow.transform).anchoredPosition = aboveRow.anchoredPosition - new Vector2(0f, rowSpacing);

        Button button = newRow.GetComponent<Button>();
        if (button != null)
        {
            // The copy still calls ChangeMap from the Inspector: switch that off, keep anything else (like a click sound)
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            {
                if (button.onClick.GetPersistentMethodName(i) == nameof(ChangeMap))
                {
                    button.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
                }
            }
            button.onClick.AddListener(onClick);
        }

        return newRow.GetComponentInChildren<Text>();
    }

    public void ChangeMaxPlayersSlider (float value)
    {
        maxPlayersValue.text = Mathf.RoundToInt(value).ToString();
        RefreshCreateSummary();
    }

    // The kills slider row: the kills to win, or the match length in minutes
    public void ChangeKillsToWinSlider(float value)
    {
        if (refreshingWinBy) return;
        if (currentWinBy == WinByTime) matchMinutes = Mathf.RoundToInt(value);
        else killsToWin = Mathf.RoundToInt(value);
        RefreshKillsToWinText();
    }

    // The name typed in the menu is used for the match and saved. The host's StartGame loads the
    // map, and Fusion takes everyone who joins to the same scene.
    private void PrepareProfile()
    {
        VerifyUsername();
        Data.SaveProfile(myProfile);
    }

    public void TabCloseAll()
    {
        if (createSetupOpen) SaveCreateSetup();
        createSetupOpen = false;
        tabMain.SetActive(false);
        tabRooms.SetActive(false);
        tabCreate.SetActive(false);
        if (tabCoop != null) tabCoop.SetActive(false);
        if (tabFriends != null) tabFriends.SetActive(false);
        if (careerPanel != null) careerPanel.gameObject.SetActive(false);
    }

    public void TabOpenMain()
    {
        TabCloseAll();
        tabMain.SetActive(true);
        MenuNavigation.Focus(quickPlayButton);
    }
    public void TabOpenRooms()
    {
        browsingCoop = false;
        TabCloseAll();
        tabRooms.SetActive(true);
        if (roomList != null) OnRoomListUpdate(roomList);
    }
    public void TabOpenCreate()
    {
        TabCloseAll();
        tabCreate.SetActive(true);

        LoadCreateSetup(false);
        createSetupOpen = true;
    }

    // Save local preferences only; use build indices and mode IDs, never display order.
    private void SaveCreateSetup()
    {
        if (maps == null || currentmap < 0 || currentmap >= maps.Length) return;
        PlayerPrefs.SetInt(SetupPrefs + "unlisted", createUnlisted ? 1 : 0);
        PlayerPrefs.SetInt(SetupPrefs + "map", maps[currentmap].scene);
        PlayerPrefs.SetInt(SetupPrefs + "mode", currentmode);
        PlayerPrefs.SetInt(SetupPrefs + "players", Mathf.RoundToInt(maxPlayersSlider.value));
        PlayerPrefs.SetInt(SetupPrefs + "bots", currentbots);
        PlayerPrefs.SetInt(SetupPrefs + "autobots", 1);
        PlayerPrefs.SetInt(SetupPrefs + "skill", currentBotSkill);
        PlayerPrefs.SetInt(SetupPrefs + "win", currentWinBy);
        PlayerPrefs.SetInt(SetupPrefs + "kills", killsToWin);
        PlayerPrefs.SetInt(SetupPrefs + "autocaps", 1);
        PlayerPrefs.SetInt(SetupPrefs + "autokills", 1);
        PlayerPrefs.SetInt(SetupPrefs + "minutes", matchMinutes);
        PlayerPrefs.SetString(SetupPrefs + "title", TextRules.CleanName(roomnameField.text, TextRules.MaxTitleLength));
        PlayerPrefs.Save();
    }

    private void LoadCreateSetup(bool defaults)
    {
        int Read(string key, int fallback) => defaults ? fallback : PlayerPrefs.GetInt(SetupPrefs + key, fallback);
        createUnlisted = Read("unlisted", 1) != 0;
        RefreshCreateVisibility();
        currentmap = NextEnabledMap(0);
        int savedMap = Read("map", -1);
        for (int i = 0; i < maps.Length; i++)
            if (maps[i].enabled && maps[i].scene == savedMap) { currentmap = i; break; }
        int savedMode = Read("mode", (int)MatchMode.CapGrab);
        currentmode = System.Array.IndexOf(modeOrder, savedMode) >= 0 ? savedMode : (int)MatchMode.CapGrab;
        currentbots = Mathf.Clamp(Read("bots", DefaultBots), 0, MaxBots);
        // OFF saved while it was the default was hardly ever a choice: move it to the new default once
        if (currentbots == 0 && PlayerPrefs.GetInt(SetupPrefs + "autobots", 0) == 0) currentbots = DefaultBots;
        currentBotSkill = Mathf.Clamp(Read("skill", BotLogic.Normal), 0, BotLogic.SkillNames.Length - 1);
        currentWinBy = Mathf.Clamp(Read("win", WinByKills), WinByKills, WinByTime);
        bool caps = currentmode == (int)MatchMode.CapGrab || currentmode == (int)MatchMode.TeamCapGrab;
        bool auto = AutoTargetPicked;
        int defaultTarget = auto ? DefaultAutoToWin : currentmode == (int)MatchMode.FreeForAll ? DefaultFreeForAllKills : DefaultKillsToWin;
        int savedTarget = Read("kills", defaultTarget);
        // Cap targets saved before AUTO existed were nearly always the old default of 10: move them to AUTO once
        if (caps && savedTarget == 10 && !defaults && PlayerPrefs.GetInt(SetupPrefs + "autocaps", 0) == 0) savedTarget = DefaultAutoToWin;
        // Likewise Team Deathmatch's old default of 20
        if (currentmode == (int)MatchMode.TeamDeathmatch && savedTarget == DefaultKillsToWin && !defaults && PlayerPrefs.GetInt(SetupPrefs + "autokills", 0) == 0) savedTarget = DefaultAutoToWin;
        killsToWin = savedTarget <= 0 && !auto ? defaultTarget : Mathf.Clamp(savedTarget, auto ? 0 : 1, MaxKillsToWin);
        matchMinutes = Mathf.Clamp(Read("minutes", DefaultMatchMinutes), 1, MaxMatchMinutes);
        roomnameField.text = defaults ? "" : TextRules.CleanName(PlayerPrefs.GetString(SetupPrefs + "title", ""), TextRules.MaxTitleLength);
        maxPlayersSlider.SetValueWithoutNotify(Mathf.Clamp(Read("players", Mathf.RoundToInt(maxPlayersSlider.maxValue)), maxPlayersSlider.minValue, maxPlayersSlider.maxValue));
        ChangeMaxPlayersSlider(maxPlayersSlider.value);
        mapValue.text = UITheme.Option("MAP", maps[currentmap].name.ToUpperInvariant());
        RefreshModeText();
        RefreshMapCard();
        RefreshBotsText();
        RefreshBotSkillText();
        RefreshWinBy();
        RefreshCreateSummary();
    }

    private void ResetCreateSetup()
    {
        LoadCreateSetup(true);
        SaveCreateSetup();
    }

    // The room list's rows, made once and reused: the list is refilled every time the lobby updates,
    // every few seconds while the menu is open. roomRowsUsed of them show the current list.
    private readonly List<GameObject> roomRows = new List<GameObject>();
    private int roomRowsUsed;
    // Each row's current Join action, taken off when the row is reused (its other listeners, like the
    // menu's click sound, MenuSoundHook, stay)
    private readonly Dictionary<GameObject, UnityEngine.Events.UnityAction> roomJoins = new Dictionary<GameObject, UnityEngine.Events.UnityAction>();

    private void ClearRoomList()
    {
        // Our rows are hidden for reuse; anything else (the scene's template rows) goes. Hidden at once,
        // so the list's height counts only the rows shown next.
        foreach (Transform a in RoomListContent)
        {
            a.gameObject.SetActive(false);
            if (!roomRows.Contains(a.gameObject)) Destroy(a.gameObject);
        }
        roomRowsUsed = 0;
    }

    // The room list's scroll content (found by component, since the menu layout is rearranged at
    // runtime), looked up once
    private Transform roomListContent;
    private Transform RoomListContent => roomListContent != null ? roomListContent : (roomListContent = tabRooms.GetComponentInChildren<ScrollRect>(true).content);
    private void VerifyUsername()
    {

        // No tag brackets, tidy spaces, at most TextRules.MaxNameLength (the host cleans it again)
        string name = TextRules.CleanName(usernameField.text);
        myProfile.username = name.Length == 0 ? "USER_" + Random.Range(100, 1000) : name;
    }
    private void OnRoomListUpdate(List<SessionInfo> list)
    {
        if (tabRooms == null) return;

        roomList = list;
        ClearRoomList();

        int shown = 0;
        foreach (SessionInfo a in roomList)
        {
            if (!a.IsVisible || !a.IsOpen || a.PlayerCount >= a.MaxPlayers) continue;
            bool coop = a.Properties != null && a.Properties.TryGetValue("mode", out SessionProperty listedMode)
                && (int)listedMode == (int)MatchMode.Outbreak;
            if (coop != browsingCoop) continue;

            string roomMap = "-----";
            SessionProperty mode;
            string listedMap = NetworkSession.MapName(a.Properties);
            if (listedMap != null)
            {
                roomMap = listedMap;
                if (a.Properties.TryGetValue("mode", out mode) && (int)mode >= 0 && (int)mode < modeShortNames.Length) roomMap += "  ·  " + modeShortNames[(int)mode];
                string goal = MatchGoal(a);
                if (goal != null) roomMap += "  ·  " + goal;
            }

            // Its title (or its name, for a match from an older build), and its room code
            string title = a.Name;
            if (a.Properties != null && a.Properties.TryGetValue("title", out SessionProperty t) && !string.IsNullOrWhiteSpace((string)t)) title = (string)t;
            // Typed on another machine: shown exactly as written, never as rich text
            title = TextRules.Escape(title);
            if (RoomCodes.IsValid(a.Name) && title != a.Name) title += $"  <color={UITheme.Hex(UITheme.MutedText)}>{a.Name}</color>";
            string sessionName = a.Name;
            string rowTitle = title;
            int flags = a.Properties != null && a.Properties.TryGetValue("lobby", out SessionProperty lobby) ? (int)lobby : 0;
            string state = LobbyRules.NeedsReadyUp(flags) ? "LOBBY" : "IN MATCH";
            int bots = a.Properties != null && a.Properties.TryGetValue("bots", out SessionProperty fill) ? Mathf.Max(0, (int)fill) : 0;
            string population = a.PlayerCount + " / " + a.MaxPlayers;
            roomMap = state + "  ·  " + roomMap + (bots > 0 ? "  ·  BOT FILL " + bots : "");
            CreateRoomRow(title, population, roomMap, () => JoinSession(sessionName, rowTitle));
            shown++;
        }
        ShowRoomsEmptyState(shown == 0);
    }

    // How a listed match is won, short: "20 KILLS" or "5 MIN"
    private static string MatchGoal(SessionInfo session)
    {
        var properties = session.Properties;
        int listedMode = properties.TryGetValue("mode", out SessionProperty mode) ? (int)mode : 0;
        if (listedMode == (int)MatchMode.Outbreak)
            return WaveRules.RunLength(NetworkSession.MapName(properties), properties.TryGetValue("coopendless", out SessionProperty endless) && (int)endless != 0);
        bool caps = listedMode == (int)MatchMode.CapGrab || listedMode == (int)MatchMode.TeamCapGrab;
        if (listedMode == (int)MatchMode.GunGame) return "LADDER";
        bool timed = properties.TryGetValue("matchlength", out SessionProperty timedLength) && (int)timedLength > 0;
        if (listedMode == (int)MatchMode.Domination && !timed) return DominationRules.ScoreToWin + " POINTS";
        if (listedMode == (int)MatchMode.GoldenCap && !timed) return CapObjectiveRules.GoldenScoreToWin + " SEC";
        if (listedMode == (int)MatchMode.CapHeist && !timed) return CapObjectiveRules.HeistScoreToWin + " CAPTURES";
        if (properties.TryGetValue("killcount", out SessionProperty kills))
        {
            if ((int)kills > 0) return (int)kills + (caps ? " CAPS" : " KILLS");
            if ((int)kills == CapObjectiveRules.AutoTarget && CapObjectiveRules.AllowsAutoTarget(listedMode)) return caps ? "AUTO CAPS" : "AUTO KILLS";
        }
        if (properties.TryGetValue("matchlength", out SessionProperty length) && (int)length > 0) return Mathf.Max(1, (int)length / 60) + " MIN";
        return null;
    }

    // One row of the room list: its title (with its room code), players and map
    private GameObject CreateRoomRow(string roomName, string players, string map, UnityEngine.Events.UnityAction onJoin)
    {
        // A row from before, or a new one (styled once, when it's made)
        bool reused = roomRowsUsed < roomRows.Count;
        GameObject row = reused ? roomRows[roomRowsUsed] : Instantiate(buttontRooms, RoomListContent);
        if (!reused) roomRows.Add(row);
        roomRowsUsed++;
        row.SetActive(true);
        row.transform.SetAsLastSibling();
        // Its old room's Join goes, this room's comes
        Button button = row.GetComponent<Button>();
        if (roomJoins.TryGetValue(row, out UnityEngine.Events.UnityAction oldJoin)) button.onClick.RemoveListener(oldJoin);
        button.onClick.AddListener(onJoin);
        roomJoins[row] = onJoin;
        Text nameText = row.transform.Find("Name").GetComponent<Text>();
        nameText.supportRichText = true;
        nameText.text = roomName;
        row.transform.Find("Players").GetComponent<Text>().text = players;
        row.transform.Find("Map/Name").GetComponent<Text>().text = map;
        if (!reused) StyleRoomRow(row);
        return row;
    }

    // Joins a match from the room list: by its session name, showing its title
    private async void JoinSession(string sessionName, string title)
    {
        if (starting) return;
        starting = true;
        PrepareProfile();
        ShowPartyConnection("JOINING " + StripTags(title).ToUpperInvariant());
        StartGameResult result;
        try { result = await NetworkSession.Join(sessionName); }
        catch (System.OperationCanceledException) { return; }
        catch (System.Exception error) { Debug.LogException(error); if (this != null && !partyConnectionCancelling) CancelConnection("CONNECTION FAILED"); return; }
        if (this == null || partyConnectionCancelling) return;
        starting = false;
        if (!result.Ok)
        {
            Debug.LogWarning($"Couldn't join {sessionName}: {result.ShutdownReason}");
            Telemetry.ConnectFailed("list", result.ShutdownReason);
            PartyConnectionFailed(JoinFailure(result.ShutdownReason));
        }
    }

    // A friend join is in progress: its region is kept only if it succeeds
    private bool friendJoin;
    private bool scannedJoin;

    // Joins a friend's lobby or match from the friends list: its region first, then the code path
    public bool JoinFriend(string code, string region)
    {
        if (starting || joinCodeField == null || !RoomCodes.IsValid(code) || LobbyRoom.IsScene) return false;
        NetworkSession.UseRegion(region);
        friendJoin = true;
        joinCodeField.text = code;
        JoinWithCode();
        return true;
    }

    // Joins the match whose room code was typed in the rooms tab
    public async void JoinWithCode()
    {
        bool joined = false;
        try { joined = await JoinCode(); }
        finally
        {
            if (friendJoin || scannedJoin)
            {
                bool wasFriendJoin = friendJoin;
                friendJoin = false;
                scannedJoin = false;
                NetworkSession.EndFriendJoin(joined);
                if (wasFriendJoin) Telemetry.Friend("join", joined);
            }
        }
    }

    private async System.Threading.Tasks.Task<bool> JoinCode()
    {
        if (starting || joinCodeField == null) return false;
        string code = RoomCodes.Normalize(joinCodeField.text);
        if (!RoomCodes.IsValid(code))
        {
            ShowJoinCodeStatus($"NOT A ROOM CODE  ·  CODES ARE {RoomCodes.Length} LETTERS, LIKE KXQT");
            return false;
        }
        starting = true;
        ShowJoinCodeStatus(null);
        PrepareProfile();
        ShowPartyConnection("JOINING " + code);
        // A dedicated party temporarily closes admissions during deployment/return. Keep
        // the exact code and region, do not reconnect the discovery lobby between attempts,
        // and never create a new room. Permanent failures stop immediately.
        float began = Time.realtimeSinceStartup;
        float waitLobbyUntil = began + 15f;
        while (this != null && !partyConnectionCancelling && NetworkSession.LobbyJoining && Time.realtimeSinceStartup < waitLobbyUntil)
            await System.Threading.Tasks.Task.Yield();
        if (this == null || partyConnectionCancelling) return false;
        if (NetworkSession.LobbyJoining)
        {
            starting = false;
            PartyConnectionFailed("MATCH SERVER STILL CONNECTING / TRY AGAIN");
            return false;
        }
        began = Time.realtimeSinceStartup;
        int attempt = 0;
        StartGameResult result;
        do
        {
            attempt++;
            try { result = await NetworkSession.JoinByCode(code, false); }
            catch (System.OperationCanceledException) { return false; }
            catch (System.Exception error) { Debug.LogException(error); if (this != null && !partyConnectionCancelling) CancelConnection("CONNECTION FAILED"); return false; }
            if (this == null || partyConnectionCancelling) return false;
            if (result.Ok) { starting = false; return true; }
            float delay = LobbyInviteRetry.Delay(result.ShutdownReason == ShutdownReason.GameClosed,
                result.ShutdownReason == ShutdownReason.GameNotFound, attempt, Time.realtimeSinceStartup - began);
            if (delay <= 0) break;
            ShowPartyConnection("SQUAD MAY BE DEPLOYING / RETRYING " + code + " (" + (attempt + 1) + "/" + LobbyInviteRetry.MaxAttempts + ")");
            float until = Time.realtimeSinceStartup + delay;
            while (this != null && !partyConnectionCancelling && Time.realtimeSinceStartup < until) await System.Threading.Tasks.Task.Yield();
            if (this == null || partyConnectionCancelling) return false;
        } while (Time.realtimeSinceStartup - began < LobbyInviteRetry.Window);
        starting = false;
        // A failed friend join goes back to this player's own region before the lobby reconnects
        if (friendJoin || scannedJoin) NetworkSession.EndFriendJoin(false);
        NetworkSession.JoinLobby();
        Debug.LogWarning($"Couldn't join {code}: {result.ShutdownReason}");
        Telemetry.ConnectFailed("code", result.ShutdownReason);
        PartyConnectionFailed(result.ShutdownReason == ShutdownReason.GameNotFound ? NoMatchWithCode(code) : JoinFailure(result.ShutdownReason));
        return false;
    }

    // Photon keeps versions apart, so a friend's room on another version looks exactly like a wrong code
    private static string NoMatchWithCode(string code) => $"NO MATCH WITH CODE {code}\n" +
        $"Check the code with your friend, and that you are both on the same version. You have {VersionRules.Display(Application.version)}.\n" +
        (!string.IsNullOrEmpty(updateVersion) ? $"{updateVersion} is out: update to play with others who have it."
            : Browser.IsBrowser ? "Reload the page to get the newest version." : "The newest version is on the release page.");

    private static string StripTags(string text) => System.Text.RegularExpressions.Regex.Replace(text ?? "", "<.*?>", "");

}
