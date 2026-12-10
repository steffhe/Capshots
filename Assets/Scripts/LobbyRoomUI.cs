using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Responsive social-room UI. All controls are local presentation of the authoritative roster.
// Cosmetics are small cached face portraits; the full animated 3D stage can replace the roster
// cards without changing the room protocol. One canvas, one QR texture, pooled roster labels.
public sealed class LobbyRoomUI : MonoBehaviour
{
    private LobbyRoom room;
    private RectTransform safe, shell, header, rosterPanel, invitePanel, footer, canvasRoot;
    private Image backdrop;
    private RectTransform rowsRoot, inviteQrFrame, mapArt, stageFrame, tabs, rosterPlate;
    private RectTransform progressTrack;
    private float stageControlsWidth, stageControlsY;
    private Button squadTab, matchTab, copyCode, copyLink;
    private Text rosterHeadingText, inviteHeading;
    private bool matchPage, readyStyled, readyStyledHost, launching, pageBeforeLaunch;
    private int pageBeforeCustomize = -1, squadPageBeforeLaunch;
    private CanvasGroup footerGroup;
    private CanvasGroup[] secondaryGroups;
    private Text guestVisibility, inviteCaption;
    private Button shareButton;
    private float resetCopyAt;
    private LobbyShowcase stage;
    private Text pageLabel, stageHint;
    private Button prevPage, nextPage, jumpButton, crouchButton, fireButton, cheerButton, chatButton, playersButton, ownDroneButton;
    private Text socialPreview;
    private RectTransform inlineChat;
    private InputField chatEntry;
    private Text chatFeedback;
    private readonly Text[] chatLines = new Text[5];
    private bool chatExpanded;
    private CanvasGroup entrance, customizeHide;
    private bool customizeOpen;
    private float entranceAt;
    public static bool Typing
    {
        get {
            var events = EventSystem.current;
            var selected = events != null ? events.currentSelectedGameObject : null;
            var input = selected != null ? selected.GetComponent<InputField>() : null;
            return input != null && input.isFocused;
        }
    }
    private int page;
    private bool choseInitialPage;
    private static Fusion.NetworkRunner pageRunner;
    private static int savedPage = -1;
    private LobbyRoom.Roster displayed;
    private readonly MemberView[] shownMembers = new MemberView[16];
    private int displayedUnread, displayedCapacity;
    private bool displayedActive, displayedCanDeploy, displayedHost;
    private int fullUiRefreshes, aimRefreshes, poseRefreshes;
    private RawImage qrImage;
    private string qrUrl;

    // Snapshot values, never retain mutable host Member references. Aim-only updates bypass
    // layout, text, thumbnail generation and button navigation entirely.
    private struct MemberView
    {
        public int actor, connection, level, hat, face, team, preference, pose;
        public string name;
        public bool ready, registered, host, crouched;
        public MemberView(LobbyRoom.Member m)
        {
            actor = m.actor;
            connection = m.connection;
            level = m.level;
            hat = m.hat;
            face = m.face;
            team = m.team;
            preference = m.teamPreference;
            pose = m.poseRevision;
            name = m.name;
            ready = m.ready;
            registered = m.registered;
            host = m.host;
            crouched = m.crouched;
        }
        public bool Matches(LobbyRoom.Member m) => actor == m.actor && connection == m.connection && level == m.level && hat == m.hat && face == m.face && team == m.team && preference == m.teamPreference && name == m.name && ready == m.ready && registered == m.registered && host == m.host;
    }
    private Image mapImage, progressFill;
    private Text title, subtitle, population, botPopulation, readyPopulation, status, readyLabel, startLabel, codeLabel, mapLabel, settingsLabel, scanHint;
    private readonly Image[] populationSlots = new Image[16];
    private RectTransform occupancyBar;
    private float occupancyWidth = -1;
    private int occupancyCapacity = -1;
    private int MatchCapacity => room == null ? populationSlots.Length : Mathf.Clamp(room.Setup != null && room.Setup.coop ? Mathf.Min(room.Capacity, WaveRules.MaxSurvivors) : room.Capacity, 1, populationSlots.Length);
    private Button readyButton, startButton, inviteButton, leaveButton, setupButton, customizeButton, teamButton;
    private Text setupButtonText, teamButtonText;
    private Button visibilityButton;
    private Text visibilityText;

    internal void ReleaseStage()
    {
        OptionPicker.Close();
        MenuDialog.CloseForLobbyTransition();
        if (stage != null) stage.ReleaseStage();
    }
    private Texture2D qr;
    private bool portrait, compactLayout;
    private float columnWidth = 540f, touchHeight = 48f;
    private int visibleChatLines = 5;
    private Button chatSend;
    private RectTransform chatField, chatLog;
    private CanvasGroup chatLogGroup;
    private int shownChatId;
    private float chatActivityAt;
    private const float ChatLineSeconds = 30f;
    private float rulesChangedUntil;
    private int actionsTouch = -1;
    private const float MaxShellScale = 1.4f;
    // Corner chat: its width (CHAT LOG button included) and the CHAT LOG button's width
    private float chatDockWidth;
    private const float ChatLogButtonWidth = 132f;
    private bool refocusChat;
    private readonly LobbyRoom.SocialLine[] recentChat = new LobbyRoom.SocialLine[5];
    private bool hintGamepad;
    private float lastWidth, lastHeight;
    private Rect lastSafeArea;
    private int lastScreenWidth, lastScreenHeight;
    private readonly Row[] rows = new Row[16];

    private sealed class Row
    {
        public RectTransform root;
        public Image plate, stripe, face;
        public Text name, details, state;
        public int lastFace = -1;
    }

    public void Build(LobbyRoom source)
    {
        room = source;
        if (pageRunner != NetworkSession.Runner)
        {
            pageRunner = NetworkSession.Runner;
            savedPage = -1;
        }
        if (savedPage >= 0)
        {
            page = savedPage;
            choseInitialPage = true;
        }
        // The existing main-menu camera now renders the squad directly.
        if (EventSystem.current == null)
        {
            var events = new GameObject("Lobby EventSystem", typeof(EventSystem));
            events.transform.SetParent(transform, false);
        }
        var root = new GameObject("Lobby Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        canvasRoot = (RectTransform)root.transform;
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(MenuRules.ReferenceWidth, MenuRules.ReferenceHeight);
        scaler.matchWidthOrHeight = 1f;
        UITheme.ScaleForPhone(scaler);

        backdrop = UITheme.NewImage("Backdrop", root.transform, new Color(.035f, .060f, .095f, 1f), 0);
        UITheme.Stretch(backdrop.rectTransform);
        backdrop.raycastTarget = false;
        safe = UITheme.NewSafeArea(root.transform);
        // Hides the lobby panels while Customize is open, so the drone and its menu stand alone.
        customizeHide = safe.gameObject.AddComponent<CanvasGroup>();
        shell = UITheme.NewRect("Lobby layout", safe);
        shell.anchorMin = shell.anchorMax = shell.pivot = new Vector2(.5f, .5f);
        entrance = shell.gameObject.AddComponent<CanvasGroup>();
        entranceAt = Time.unscaledTime;
        entrance.alpha = GameSettings.ReducedMotion ? 1f : 0f;

        header = UITheme.NewRect("Heading", shell);
        title = Label(header, "LOBBY", 34, UITheme.TextColor, UITheme.FontRole.Display);
        subtitle = Label(header, "CAPSHOTS  /  MULTIPLAYER", 17, UITheme.AccentText, UITheme.FontRole.Data);
        population = Label(header, "—\nPLAYERS", 18, UITheme.AccentText, UITheme.FontRole.Data, TextAnchor.MiddleCenter, fit: true);
        botPopulation = Label(header, "—\nBOTS", 18, UITheme.TextColor, UITheme.FontRole.Data, TextAnchor.MiddleCenter, fit: true);
        readyPopulation = Label(header, "—\nREADY", 18, UITheme.Success, UITheme.FontRole.Data, TextAnchor.MiddleCenter, fit: true);
        occupancyBar = UITheme.NewRect("Match occupancy", header);
        for (int i = 0; i < populationSlots.Length; i++)
        {
            populationSlots[i] = UITheme.NewImage("Slot " + (i + 1), occupancyBar, UITheme.Track, 2f);
            populationSlots[i].raycastTarget = false;
        }

        rosterPanel = UITheme.NewRect("Squad controls", shell);
        rosterPlate = Panel("Squad panel", rosterPanel);
        UITheme.Stretch(rosterPlate);
        rosterHeadingText = Label(rosterPanel, "SQUAD HANGAR", 26, UITheme.TextColor, UITheme.FontRole.Display);
        Top(rosterHeadingText.rectTransform, 18, 16, 150, 38);
        stageFrame = UITheme.NewRect("Drone showcase", rosterPanel);
        var raw = new GameObject("Live squad stage", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        raw.transform.SetParent(stageFrame, false);
        UITheme.Stretch(raw.rectTransform);
        raw.raycastTarget = false;
        stage = gameObject.AddComponent<LobbyShowcase>();
        stage.Build(room, raw, stageFrame);
        stageHint = Label(rosterPanel, "LOCAL DRONE / AIM WITH MOUSE OR RIGHT STICK", 15, UITheme.MutedText, UITheme.FontRole.Data, fit: true);
        ownDroneButton = UITheme.NewButton(rosterPanel, "RETURN TO YOUR DRONE", UITheme.ButtonStyle.Secondary, ReturnToOwnDrone, 16, 32);
        ownDroneButton.gameObject.SetActive(false);
        prevPage = UITheme.NewButton(rosterPanel, "<", UITheme.ButtonStyle.Secondary, () => ChangePage(-1), 21, 34);
        nextPage = UITheme.NewButton(rosterPanel, ">", UITheme.ButtonStyle.Secondary, () => ChangePage(1), 21, 34);
        pageLabel = Label(rosterPanel, "", 17, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        jumpButton = UITheme.NewButton(rosterPanel, "JUMP", UITheme.ButtonStyle.Secondary, () => stage.RequestLocalPose(LobbyShowcaseRules.Jump), 18, 40);
        crouchButton = UITheme.NewButton(rosterPanel, "CROUCH", UITheme.ButtonStyle.Secondary, () => stage.RequestLocalPose(LobbyShowcaseRules.Crouch), 18, 40);
        fireButton = UITheme.NewButton(rosterPanel, "FIRE", UITheme.ButtonStyle.Secondary, () =>
                                                                                           {if(!TouchControls.UsingTouch) stage.RequestLocalPose(LobbyShowcaseRules.Fire); },
                                       18, 40);
        var fireTrigger = fireButton.gameObject.AddComponent<EventTrigger>();
        void FireEvent(EventTriggerType type, System.Action<PointerEventData> callback)
        {
            var entry = new EventTrigger.Entry { eventID = type };
            entry.callback.AddListener(e => callback((PointerEventData)e));
            fireTrigger.triggers.Add(entry);
        }
        FireEvent(EventTriggerType.PointerDown, e =>
                                                {if(TouchControls.UsingTouch&&fireButton.IsInteractable())stage.SetTouchFire(e.pointerId,e.position,true); });
        FireEvent(EventTriggerType.PointerUp, e => stage.SetTouchFire(e.pointerId, e.position, false));
        // Pointer cancellation is also checked against live touches by the stage.
        cheerButton = UITheme.NewButton(rosterPanel, "CHEER", UITheme.ButtonStyle.Secondary, () => stage.RequestLocalPose(LobbyShowcaseRules.Cheer), 18, 40);
        rowsRoot = UITheme.NewRect("Roster rows", rosterPanel);
        for (int i = 0; i < rows.Length; i++) rows[i] = MakeRow();

        invitePanel = Panel("Match and invitations", shell);
        inviteHeading = Label(invitePanel, "NEXT MATCH", 19, UITheme.AccentText, UITheme.FontRole.Data);
        mapArt = UITheme.NewRect("Map preview", invitePanel);
        mapImage = UITheme.NewImage("Map", mapArt, Color.white, 0);
        UITheme.Stretch(mapImage.rectTransform);
        mapImage.preserveAspect = true;
        mapImage.raycastTarget = false;
        mapLabel = Label(invitePanel, "", 28, UITheme.TextColor, UITheme.FontRole.Display, fit: true);
        settingsLabel = Label(invitePanel, "", 19, UITheme.MutedText, UITheme.FontRole.Body, fit: true);
        codeLabel = Label(invitePanel, NetworkSession.RoomCode ?? "----", 38, UITheme.AccentText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        visibilityButton = UITheme.NewButton(header, "PRIVATE", UITheme.ButtonStyle.Secondary, () =>
                                                                                               {
                                                                                                   if (!room.CanManage || MenuDialog.IsOpen) return;
                                                                                                   bool makePrivate = !LobbyRules.IsUnlisted(NetworkSession.LobbyFlags(NetworkSession.Runner));
                                                                                                   MenuDialog.Open(makePrivate ? "Make lobby private?" : "Make lobby public?",
                                                                                                                   makePrivate ? "Players can still join using the room code or invite link." : "Other players can discover this lobby in Find Match and Quick Play.",
                                                                                                                   makePrivate ? "MAKE PRIVATE" : "MAKE PUBLIC", UITheme.ButtonStyle.Primary,
                                                                                                                   () => NetworkSession.SetLobbyUnlisted(makePrivate), "CANCEL");
                                                                                               },
                                             18, 42);
        visibilityText = visibilityButton.GetComponentInChildren<Text>();
        visibilityText.resizeTextForBestFit = true;
        visibilityText.resizeTextMinSize = 12;
        visibilityText.resizeTextMaxSize = 18;
        guestVisibility = Label(header, "PRIVATE", 18, UITheme.AccentText, UITheme.FontRole.Data);
        inviteCaption = Label(invitePanel, "ROOM CODE", 16, UITheme.MutedText, UITheme.FontRole.Data);
        inviteQrFrame = UITheme.NewRect("QR frame", invitePanel);
        scanHint = Label(invitePanel, "SCAN TO JOIN", 15, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        qrImage = new GameObject("Scan to join", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        qrImage.transform.SetParent(inviteQrFrame, false);
        UITheme.Stretch(qrImage.rectTransform);
        qrImage.raycastTarget = false;
        scanHint.text = "SCAN TO JOIN";
        inviteButton = UITheme.NewButton(invitePanel, "QR", UITheme.ButtonStyle.Secondary, () =>
                                                                                           {
                                                                                               if (room.Active && !room.State.deploying)
                                                                                               {
                                                                                                   EnsureQr();
                                                                                                   RoomInviteDialog.Open(NetworkSession.RoomCode, qr);
                                                                                               }
                                                                                           },
                                         20, 54);

        copyCode = UITheme.NewButton(invitePanel, "COPY", UITheme.ButtonStyle.Secondary, () =>
                                                                                         {
                                                                                             if (NetworkSession.RoomCode != null)
                                                                                             {
                                                                                                 Browser.CopyText(NetworkSession.RoomCode);
                                                                                                 copyCode.GetComponentInChildren<Text>().text = "COPIED";
                                                                                                 resetCopyAt = Time.unscaledTime + 1.8f;
                                                                                             }
                                                                                         },
                                     18, 40);
        copyLink = UITheme.NewButton(invitePanel, "COPY LINK", UITheme.ButtonStyle.Secondary, () =>
                                                                                              {
                                                                                                  if (NetworkSession.RoomCode != null)
                                                                                                  {
                                                                                                      Browser.CopyText(Browser.InviteLink(NetworkSession.RoomCode));
                                                                                                      copyLink.GetComponentInChildren<Text>().text = "COPIED";
                                                                                                      resetCopyAt = Time.unscaledTime + 1.8f;
                                                                                                  }
                                                                                              },
                                     18, 40);
        shareButton = UITheme.NewButton(invitePanel, "SHARE", UITheme.ButtonStyle.Secondary, () =>
                                                                                             {
                                                                                                 if (room.Active && NetworkSession.RoomCode != null) Browser.ShareInvite(Browser.InviteLink(NetworkSession.RoomCode));
                                                                                             },
                                        18, 40);
        setupButton = UITheme.NewButton(invitePanel, "MATCH SETTINGS", UITheme.ButtonStyle.Secondary, () => LobbySetupDialog.Open(room), 18, 42);
        setupButtonText = setupButton.GetComponentInChildren<Text>();
        customizeButton = UITheme.NewButton(rosterPanel, "CUSTOMIZE", UITheme.ButtonStyle.Secondary, OpenCustomize, 18, 42);
        teamButton = UITheme.NewButton(rosterPanel, "TEAM: AUTO", UITheme.ButtonStyle.Secondary, () => LobbySetupDialog.OpenTeams(room), 18, 42);
        teamButtonText = teamButton.GetComponentInChildren<Text>();

        tabs = UITheme.NewRect("Mobile lobby tabs", shell);
        squadTab = UITheme.NewButton(tabs, "01  SQUAD", UITheme.ButtonStyle.Primary, () => SelectPage(false), 23, 52);
        matchTab = UITheme.NewButton(tabs, "02  MATCH / INVITE", UITheme.ButtonStyle.Secondary, () => SelectPage(true), 23, 52);
        footer = Panel("Readiness", shell);
        footerGroup = footer.gameObject.AddComponent<CanvasGroup>();
        status = Label(footer, "WAITING FOR CONNECTION", 21, UITheme.TextColor, UITheme.FontRole.Data, fit: true);
        Image progress = UITheme.NewImage("Progress", footer, UITheme.Track, 3);
        progressTrack = progress.rectTransform;
        progressFill = UITheme.NewImage("Ready progress", progress.transform, UITheme.Success, 3);
        UITheme.Stretch(progressFill.rectTransform);
        Top(progress.rectTransform, 18, 50, 18, 5);
        readyButton = UITheme.NewButton(footer, "READY UP", UITheme.ButtonStyle.Secondary, room.ToggleReady, 22, 58);
        readyLabel = readyButton.GetComponentInChildren<Text>();
        startButton = UITheme.NewButton(footer, "DEPLOY", UITheme.ButtonStyle.Primary, () =>
                                                                                       {
                                                                                           if (room.State.countdown >= 0)
                                                                                               room.CancelCountdown();
                                                                                           else
                                                                                               room.RequestStart();
                                                                                       },
                                        22, 58);
        startLabel = startButton.GetComponentInChildren<Text>();
        leaveButton = UITheme.NewButton(header, "\u2039 BACK", UITheme.ButtonStyle.Ghost, RequestLeave, 20, 58);

        socialPreview = Label(footer, "SQUAD COMMS / SAY HELLO", 18, UITheme.MutedText, UITheme.FontRole.Body, fit: true);
        socialPreview.supportRichText = false;
        chatButton = UITheme.NewButton(footer, "CHAT", UITheme.ButtonStyle.Secondary, OpenChatLog, 18, 40);
        playersButton = UITheme.NewButton(footer, "PLAYERS", UITheme.ButtonStyle.Secondary, () => LobbySocialDialog.OpenPlayers(room), 18, 40);
        UITheme.AddCardIcon(copyCode, "copy", UITheme.AccentText, true);
        UITheme.AddCardIcon(copyLink, "copy", UITheme.AccentText, true);
        UITheme.AddCardIcon(inviteButton, "qr", UITheme.AccentText, true);
        UITheme.AddCardIcon(shareButton, "share", UITheme.AccentText, true);
        UITheme.AddCardIcon(jumpButton, "jump", UITheme.AccentText, true);
        UITheme.AddCardIcon(crouchButton, "crouch", UITheme.AccentText, true);
        UITheme.AddCardIcon(fireButton, "fire", UITheme.AccentText, true);
        UITheme.AddCardIcon(cheerButton, "cheer", UITheme.AccentText, true);
        Text chatLabel = chatButton.GetComponentInChildren<Text>();
        chatLabel.resizeTextForBestFit = true;
        chatLabel.resizeTextMinSize = 13;
        chatLabel.resizeTextMaxSize = 18;
        BuildInlineChat();
        var secondary = new System.Collections.Generic.List<CanvasGroup>();
        foreach (Component control in new Component[] { header, invitePanel, tabs, rosterHeadingText, prevPage,
                                                        nextPage, pageLabel, stageHint, ownDroneButton, jumpButton, crouchButton, fireButton, cheerButton, rowsRoot,
                                                        customizeButton, teamButton, chatButton, playersButton, socialPreview, inlineChat })
            secondary.Add(control.gameObject.AddComponent<CanvasGroup>());
        secondaryGroups = secondary.ToArray();
        FillMap();
        Layout(true);
        Refresh();
        if (MenuNavigation.Home != null) MenuNavigation.Focus(MenuNavigation.Home);
    }

    private RectTransform Panel(string name, Transform parent)
    {
        Image plate = UITheme.NewImage(name, parent, UITheme.Panel, UITheme.PanelRadius);
        UITheme.PanelChrome(plate, false);
        return plate.rectTransform;
    }

    private static Text Label(Transform parent, string value, int size, Color color, UITheme.FontRole role, TextAnchor anchor = TextAnchor.MiddleLeft, bool fit = false)
    {
        Text text = UITheme.NewText("Label", parent, size, color, anchor);
        UITheme.SetFont(text, role);
        text.text = value;
        text.supportRichText = false;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        // Fixed headings have explicit line-height budgets. Fit only dynamic content.
        text.resizeTextForBestFit = fit;
        text.resizeTextMinSize = Mathf.Max(12, size - 5);
        text.resizeTextMaxSize = size;
        return text;
    }

    private Row MakeRow()
    {
        var row = new Row();
        row.plate = UITheme.NewImage("Member", rowsRoot, UITheme.Surface, UITheme.ControlRadius);
        row.root = row.plate.rectTransform;
        row.stripe = UITheme.NewImage("Accent", row.root, UITheme.Accent, 2);
        Box(row.stripe.rectTransform, 0, 8, 4, 44);
        row.face = UITheme.NewImage("Face", row.root, Color.white, 0);
        row.face.preserveAspect = true;
        Box(row.face.rectTransform, 9, 6, 65, 48);
        row.name = Label(row.root, "", 21, UITheme.TextColor, UITheme.FontRole.Body, fit: true);
        row.details = Label(row.root, "", 15, UITheme.MutedText, UITheme.FontRole.Data, fit: true);
        row.state = Label(row.root, "", 17, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleRight);
        return row;
    }

    private int shownMapScene = -2;
    private LobbyMatchSetup shownSetup;
    private void FillMap()
    {
        LobbyMatchSetup setup = room != null ? room.Setup : null;
        if (setup == null || (shownSetup != null && setup.Same(shownSetup))) return;
        shownSetup = setup.Copy();
        string name = setup.MapName;
        mapLabel.text = name.ToUpperInvariant();
        subtitle.text = setup.coop ? "CAPSHOTS  /  OUTBREAK LOBBY" : "CAPSHOTS  /  MULTIPLAYER LOBBY";
        title.text = setup.coop ? "OUTBREAK" : "LOBBY";
        rosterHeadingText.color = setup.coop ? UITheme.Warning : UITheme.TextColor;
        inviteHeading.color = setup.coop ? UITheme.Warning : UITheme.AccentText;
        int scene = setup.SceneIndex;
        if (scene != shownMapScene)
        {
            shownMapScene = scene;
            mapImage.sprite = scene >= 0 ? UITheme.MapThumbnail(scene) : null;
        }
        mapImage.enabled = mapImage.sprite != null;
        settingsLabel.text = setup.Summary;
    }

    private void EnsureQr()
    {
        string code = NetworkSession.RoomCode;
        if (string.IsNullOrEmpty(code)) return;
        string url = Browser.InviteLink(code);
        if (qrUrl == url) return;
        // A currently open invite dialog may be borrowing the previous texture.
        if (qr != null && MenuDialog.IsOpen) return;
        if (qr != null) Destroy(qr);
        qrUrl = url;
        qr = RoomInviteDialog.CreateTexture(url);
        qrImage.texture = qr;
        scanHint.text = qr != null ? "SCAN TO JOIN" : "SHARE THE ROOM CODE";
    }

    private void OpenCustomize()
    {
        if (!room.CanEditPersonal || MenuDialog.IsOpen) return;
        pageBeforeCustomize = page;
        for (int i = 0; i < room.State.members.Length; i++)
            if (room.State.members[i].actor == room.LocalActor)
            {
                page = i / LobbyShowcaseRules.PageSize;
                choseInitialPage = true;
                break;
            }
        Refresh();
        customizeOpen = CustomizeMenu.OpenForLobby(room);
        if (!customizeOpen) RestoreCosmeticPage();
    }

    internal void RestoreCosmeticPage()
    {
        if (pageBeforeCustomize < 0) return;
        int restorePage = pageBeforeCustomize;
        pageBeforeCustomize = -1;
        if (launching)
        {
            squadPageBeforeLaunch = restorePage;
            return;
        }
        page = restorePage;
        if (room != null && room.Active) Refresh();
    }

    // Landscape chat, like the in-match chat: at the very top right, the entry field (with CHAT LOG,
    // for the full history in LobbySocialDialog, to its left) and the latest lines below it, oldest
    // first, without a panel. Old lines fade (all return while typing); after Enter sends, the entry
    // keeps focus for the next message.
    private void BuildInlineChat()
    {
        inlineChat = UITheme.NewRect("Squad chat corner", shell);
        chatLog = UITheme.NewRect("Recent chat", inlineChat);
        chatLogGroup = chatLog.gameObject.AddComponent<CanvasGroup>();
        chatLogGroup.interactable = chatLogGroup.blocksRaycasts = false;
        for (int i = 0; i < chatLines.Length; i++)
        {
            chatLines[i] = Label(chatLog, "", 19, UITheme.TextColor, UITheme.FontRole.Body);
            chatLines[i].supportRichText = false;
            chatLines[i].horizontalOverflow = HorizontalWrapMode.Wrap;
            chatLines[i].verticalOverflow = VerticalWrapMode.Truncate;
            chatLines[i].alignment = TextAnchor.UpperLeft;
            UITheme.AddShadow(chatLines[i], .8f);
        }
        var field = UITheme.NewImage("Chat entry", inlineChat, new Color(0f, 0f, 0f, .55f), UITheme.ControlRadius);
        chatField = field.rectTransform;
        field.raycastTarget = true;
        chatEntry = field.gameObject.AddComponent<InputField>();
        chatEntry.targetGraphic = field;
        var entryText = Label(field.rectTransform, "", 18, UITheme.TextColor, UITheme.FontRole.Body);
        var hint = Label(field.rectTransform, "Say something… (Enter to send)", 18, UITheme.MutedText, UITheme.FontRole.Body);
        foreach (var label in new[] { entryText, hint })
        {
            UITheme.Stretch(label.rectTransform);
            label.rectTransform.offsetMin = new Vector2(10, 2);
            label.rectTransform.offsetMax = new Vector2(-10, -2);
            label.supportRichText = false;
            label.raycastTarget = false;
        }
        chatEntry.textComponent = entryText;
        chatEntry.placeholder = hint;
        chatEntry.characterLimit = LobbySocialRules.MaxLength;
        chatEntry.lineType = InputField.LineType.SingleLine;
        chatEntry.onEndEdit.AddListener(value =>
                                        {
                                            var keyboard = UnityEngine.InputSystem.Keyboard.current;
                                            // Enter with a message keeps the entry for the next one; Enter on an empty entry leaves it.
                                            if (keyboard != null && (keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame))
                                            {
                                                bool hadText = !string.IsNullOrWhiteSpace(chatEntry.text);
                                                TrySendInlineChat();
                                                refocusChat = hadText;
                                            }
                                        });
        chatSend = UITheme.NewButton(inlineChat, "SEND", UITheme.ButtonStyle.Primary, SendInlineChat, 18, 40);
        chatFeedback = Label(inlineChat, "", 15, UITheme.MutedText, UITheme.FontRole.Body);
        UITheme.AddShadow(chatFeedback, .8f);
        LayoutInlineChat(400, 250);
        inlineChat.gameObject.SetActive(false);
    }

    private void LayoutInlineChat(float width, float height)
    {
        const float entryHeight = 42f, feedbackHeight = 22f;
        Box(chatField, 0, 0, width - 98, entryHeight);
        Box(chatSend.GetComponent<RectTransform>(), width - 90, 0, 90, entryHeight);
        Box(chatFeedback.rectTransform, 4, entryHeight + 2, width - 8, feedbackHeight);
        float logTop = entryHeight + feedbackHeight + 4;
        float logHeight = Mathf.Max(40f, height - logTop);
        Box(chatLog, 0, logTop, width, logHeight);
        visibleChatLines = Mathf.Clamp(Mathf.FloorToInt(logHeight / 28f), 2, chatLines.Length);
        float lineHeight = logHeight / visibleChatLines;
        for (int i = 0; i < chatLines.Length; i++)
        {
            bool visible = i < visibleChatLines;
            chatLines[i].gameObject.SetActive(visible);
            if (visible) Box(chatLines[i].rectTransform, 4, i * lineHeight, width - 8, lineHeight);
        }
    }

    // The header's chat button always opens the full history; the corner holds the recent lines.
    private void OpenChatLog()
    {
        if (!room.Active || !room.LocalRegistered || room.State.countdown >= 0 || MenuDialog.IsOpen) return;
        if (chatEntry != null) chatEntry.DeactivateInputField();
        LobbySocialDialog.OpenChat(room, compactLayout);
    }

    // The corner chat shows on roomy landscape layouts whenever chatting is possible.
    private void UpdateChatDock()
    {
        if (room == null) return;
        var state = room.State;
        SetInlineChat(!portrait && !compactLayout && room.Active && room.LocalRegistered && state.countdown < 0 && !state.deploying);
    }

    private void SetInlineChat(bool value)
    {
        if (inlineChat == null || chatExpanded == value) return;
        chatExpanded = value;
        if (!value && chatEntry != null) chatEntry.DeactivateInputField();
        if (!value && chatFeedback != null) chatFeedback.text = "";
        inlineChat.gameObject.SetActive(value);
        // While the corner is shown its lines are being read, so nothing counts as unread.
        if (room != null && (value || !LobbySocialDialog.ChatOpen)) room.SetChatReading(value);
        if (chatButton != null) chatButton.GetComponentInChildren<Text>().text = ChatButtonLabel();
        if (value)
        {
            inlineChat.SetAsLastSibling();
            chatActivityAt = Time.unscaledTime;
            RefreshInlineChat();
        }
    }

    private string ChatButtonLabel() => chatExpanded ? "CHAT LOG" : room.UnreadChat > 0? "CHAT (" + room.UnreadChat + ")" : "SQUAD CHAT";

    private void SendInlineChat() => TrySendInlineChat();

    private bool TrySendInlineChat()
    {
        if (!chatExpanded || room == null || !room.Active || room.State.countdown >= 0 || string.IsNullOrWhiteSpace(chatEntry.text)) return false;
        bool sent = room.SendChat(chatEntry.text, out string reason);
        if (sent) chatEntry.text = "";
        chatFeedback.text = reason;
        return sent;
    }

    private void RefreshInlineChat()
    {
        if (!chatExpanded) return;
        var messages = room.History(true);
        var activity = room.History(false);
        int m = messages.Count - 1, a = activity.Count - 1, newest = 0, shown = 0;
        // Newest first into the buffer, then written oldest first from the top, under the entry.
        for (; shown < visibleChatLines; shown++)
        {
            while (m >= 0 && !room.VisibleSocial(messages[m])) m--;
            LobbyRoom.SocialLine line = null;
            if (m >= 0 && (a < 0 || messages[m].id > activity[a].id))
                line = messages[m--];
            else if (a >= 0)
                line = activity[a--];
            if (line == null) break;
            if (shown == 0) newest = line.id;
            recentChat[shown] = line;
        }
        for (int i = 0; i < chatLines.Length; i++)
        {
            var line = i < shown ? recentChat[shown - 1 - i] : null;
            chatLines[i].text = line == null ? "" : LobbyRoom.FormatSocial(line);
            chatLines[i].color = line == null || line.kind == LobbySocialRules.Message ? UITheme.TextColor : UITheme.MutedText;
        }
        if (shown == 0) chatLines[0].text = "Say hello to your squad!";
        if (newest != shownChatId)
        {
            shownChatId = newest;
            chatActivityAt = Time.unscaledTime;
        }
    }

    // As in a match: the recent lines fade after a while without new ones, and return while typing.
    private void FadeChatLog()
    {
        if (inlineChat == null || chatLogGroup == null) return;
        // Dialogs (Customize, the full log, settings) get the screen to themselves.
        bool show = chatExpanded && !MenuDialog.IsOpen;
        if (inlineChat.gameObject.activeSelf != show)
        {
            if (!show) chatEntry.DeactivateInputField();
            inlineChat.gameObject.SetActive(show);
            // Lines that arrive under another dialog count as unread; the full log owns read
            // state while it is open and clears it when it closes.
            if (room != null && (show || !LobbySocialDialog.ChatOpen)) room.SetChatReading(show);
        }
        if (!show) return;
        bool typing = chatEntry != null && chatEntry.isFocused;
        float alpha = typing ? 1f : Mathf.Clamp01(1f - (Time.unscaledTime - chatActivityAt - ChatLineSeconds) / 1f);
        if (!Mathf.Approximately(chatLogGroup.alpha, alpha)) chatLogGroup.alpha = alpha;
    }

    private void RequestLeave()
    {
        if (room == null || !room.Active || launching || MenuDialog.IsOpen) return;
        MenuDialog.Open(room.IsHost ? "Leave as host?" : "Leave lobby?", room.IsHost ? "The remaining squad will attempt to migrate to a new host." : "You will return to the main menu.", "LEAVE", UITheme.ButtonStyle.Danger, NetworkSession.LeaveLobby, "STAY");
    }

    private void Update()
    {
        if (room == null || !room.Active || MenuDialog.IsOpen || OptionPicker.Showing || Typing || LoadingScreen.Visible) return;
        var keyboard = UnityEngine.InputSystem.Keyboard.current;
        bool back = keyboard != null && keyboard.escapeKey.wasPressedThisFrame;
        if (!back && !MenuNavigation.TakeBack()) return;
        if (launching)
        {
            if (room.IsHost && !room.State.deploying) room.CancelCountdown();
            return;
        }
        if (portrait && matchPage)
            SelectPage(false);
        else
            RequestLeave();
    }

    private void LateUpdate()
    {
        if (safe == null) return;
        if (entrance != null && entrance.alpha < 1f) entrance.alpha = GameSettings.ReducedMotion ? 1f : Mathf.SmoothStep(0, 1, Mathf.Clamp01((Time.unscaledTime - entranceAt) / .24f));
        // Customize (opened from here) and the large lobby windows (LobbyHideBehind) hide the lobby
        // behind them until they close; small confirmations keep it visible under their dim.
        if (customizeOpen && !MenuDialog.IsOpen) customizeOpen = false;
        bool hidden = customizeOpen || LobbyHideBehind.Open > 0;
        float shown = hidden ? 0f : 1f;
        if (customizeHide.alpha != shown)
            customizeHide.alpha = GameSettings.ReducedMotion ? shown : Mathf.MoveTowards(customizeHide.alpha, shown, Time.unscaledDeltaTime * 8f);
        if (customizeHide.interactable == hidden) customizeHide.interactable = customizeHide.blocksRaycasts = !hidden;
        if (resetCopyAt > 0 && Time.unscaledTime >= resetCopyAt)
        {
            resetCopyAt = 0;
            copyCode.GetComponentInChildren<Text>().text = "COPY";
            copyLink.GetComponentInChildren<Text>().text = "COPY LINK";
        }
        UpdateLaunchUI();
        FadeChatLog();
        if (refocusChat)
        {
            refocusChat = false;
            if (chatExpanded && inlineChat.gameObject.activeInHierarchy)
            {
                MenuNavigation.Focus(chatEntry);
                chatEntry.ActivateInputField();
            }
        }
        // Touch shows the action buttons; keyboard / controller changes the keys in the hint.
        if (actionsTouch >= 0 && (actionsTouch != (TouchControls.UsingTouch ? 1 : 0) || hintGamepad != MenuNavigation.UsingGamepad))
        {
            hintGamepad = MenuNavigation.UsingGamepad;
            Layout(false);
        }
        if (rulesChangedUntil > 0f && Time.unscaledTime >= rulesChangedUntil)
        {
            rulesChangedUntil = 0f;
            Refresh();
        }
        if (portrait && matchPage && !MenuDialog.IsOpen) EnsureQr();
        if (Mathf.Abs(lastWidth - safe.rect.width) > 1 || Mathf.Abs(lastHeight - safe.rect.height) > 1 ||
            lastSafeArea != Screen.safeArea || lastScreenWidth != Screen.width || lastScreenHeight != Screen.height) Layout(false);
    }

    private void Layout(bool first)
    {
        lastSafeArea = Screen.safeArea;
        lastScreenWidth = Screen.width;
        lastScreenHeight = Screen.height;
        lastWidth = safe.rect.width;
        lastHeight = safe.rect.height;
        portrait = LobbyPresentationRules.UseLobbyTabs(lastWidth, lastHeight);
        compactLayout = LobbyPresentationRules.UseCompactHangar(portrait, UITheme.IsPhone, Screen.height) || (!portrait && lastHeight < 790f);
        bool compact = compactLayout;
        // Adapt the logical design budget to the actual safe rect before applying any fit.
        float h = portrait ? 1020 : compact ? Mathf.Clamp(lastHeight - 28, 680, 720)
                                            : 800;
        columnWidth = compact ? 620f : 550f;
        float w = portrait ? 660 : Mathf.Clamp(h * lastWidth / Mathf.Max(1, lastHeight), 780, 2600);
        shell.sizeDelta = new Vector2(w, h);
        // Landscape grows past the design size (up to MaxShellScale) so the lobby uses the whole
        // screen rather than a centred 800-unit block; portrait only ever shrinks to fit.
        float available = Mathf.Min(Mathf.Max(1, lastWidth - 28) / w, Mathf.Max(1, lastHeight - 28) / h);
        float fit = portrait ? Mathf.Max(.01f, MenuRules.FitScale(w, h, Mathf.Max(1, lastWidth - 28), Mathf.Max(1, lastHeight - 28)))
                             : Mathf.Clamp(available, .01f, MaxShellScale);
        shell.localScale = new Vector3(fit, fit, 1);
        float canvasScale = canvasRoot.GetComponent<Canvas>().scaleFactor;
        touchHeight = LobbyPresentationRules.TouchHeight(canvasScale * Browser.DisplayUnitsPerPixel, fit);
        if (!portrait) columnWidth = Mathf.Min(columnWidth, w * .48f);
        LayoutHeader(portrait ? w : columnWidth);
        tabs.gameObject.SetActive(portrait);
        Box(tabs, 0, 112, w, 48);
        Box(squadTab.GetComponent<RectTransform>(), 0, 0, (w - 8) / 2, 52);
        Box(matchTab.GetComponent<RectTransform>(), (w + 8) / 2, 0, (w - 8) / 2, 52);
        rosterPanel.gameObject.SetActive(!portrait || !matchPage);
        invitePanel.gameObject.SetActive(!portrait || matchPage);
        rosterPlate.gameObject.SetActive(portrait);
        backdrop.enabled = portrait || !stage.SharedScene;
        rowsRoot.gameObject.SetActive(portrait);
        inviteQrFrame.gameObject.SetActive(portrait);
        scanHint.gameObject.SetActive(portrait);
        copyLink.gameObject.SetActive(portrait);
        chatButton.transform.SetParent(portrait ? header : rosterPanel, false);
        customizeButton.transform.SetParent(portrait ? rosterPanel : footer, false);
        teamButton.transform.SetParent(portrait ? rosterPanel : footer, false);
        if (portrait)
        {
            stageFrame.SetParent(rosterPanel, false);
            stageFrame.SetSiblingIndex(1);
            stage.SetComposition(1f, rosterPanel, false);
            Box(rosterPanel, 0, 168, w, 620);
            Box(invitePanel, 0, 168, w, 620);
            Box(footer, 0, 800, w, 206);
            Box(inviteHeading.rectTransform, 18, 12, w - 36, 28);
            Box(mapArt, 18, 45, w - 36, 160);
            Box(mapLabel.rectTransform, 18, 210, w - 36, 40);
            Box(settingsLabel.rectTransform, 18, 250, w - 36, 38);
            Box(setupButton.GetComponent<RectTransform>(), 18, 293, w - 36, 48);
            Box(inviteCaption.rectTransform, 18, 350, w - 36, 24);
            Box(inviteQrFrame, 24, 380, 220, 220);
            Box(scanHint.rectTransform, 270, 380, w - 288, 24);
            Box(codeLabel.rectTransform, 270, 406, w - 288, 50);
            Box(copyCode.GetComponent<RectTransform>(), 270, 464, (w - 298) / 2, 48);
            Box(copyLink.GetComponent<RectTransform>(), 280 + (w - 298) / 2, 464, (w - 298) / 2, 48);
            Box(inviteButton.GetComponent<RectTransform>(), 270, 520, (w - 298) / 2, 48);
            Box(shareButton.GetComponent<RectTransform>(), 280 + (w - 298) / 2, 520, (w - 298) / 2, 48);
            copyCode.gameObject.SetActive(true);
            shareButton.gameObject.SetActive(true);
            chatDockWidth = 0f;
            inviteButton.GetComponentInChildren<Text>().text = "QR";
            LayoutStage(w - 32, 314);
        }
        else
        {
            // A full-bleed scene sits behind the interface, exactly like the main menu.
            // The left column stays a predictable width; extra screen area belongs to the squad.
            float left = columnWidth;
            stageFrame.SetParent(canvasRoot, false);
            stageFrame.SetSiblingIndex(1);
            UITheme.Stretch(stageFrame);
            stageFrame.gameObject.SetActive(true);
            float matchHeight = compact ? LobbyPresentationRules.CompactMatchHeight(h) : 308f;
            float matchY = compact ? 100f : 126f;
            Box(invitePanel, 0, matchY, left, matchHeight);
            Box(inviteHeading.rectTransform, 18, 5, left - 36, 32);
            // Thumbnail and title are a single readable match summary, not a tiny
            // letterboxed image centered inside an excessively wide empty region.
            float artW = Mathf.Min(compact ? 220f : 236f, left * .40f);
            float artH = artW * 9f / 16f;
            Box(mapArt, 18, 38, artW, artH);
            float detailX = artW + 30;
            float detailW = left - detailX - 18;
            Box(mapLabel.rectTransform, detailX, 34, detailW, 44);
            Box(settingsLabel.rectTransform, detailX, 78, detailW, 38);
            Box(setupButton.GetComponent<RectTransform>(), detailX, 116, detailW, touchHeight);
            float inviteY = matchHeight - touchHeight - 32;
            float codeW = Mathf.Min(152, (left - 36) * .29f);
            Box(inviteCaption.rectTransform, 18, inviteY, codeW, 24);
            Box(codeLabel.rectTransform, 18, inviteY + 24, codeW, touchHeight);
            // One INVITE button beside the code: its dialog holds the QR, copy and share actions.
            float inviteW = left - codeW - 44f;
            float inviteX = codeW + 26;
            copyCode.gameObject.SetActive(false);
            shareButton.gameObject.SetActive(false);
            inviteButton.GetComponentInChildren<Text>().text = "INVITE";
            foreach (Button inviteAction in new[] { copyCode, inviteButton, shareButton })
            {
                Text label = inviteAction.GetComponentInChildren<Text>();
                label.resizeTextForBestFit = true;
                label.resizeTextMinSize = 13;
                label.resizeTextMaxSize = 18;
            }
            Box(inviteButton.GetComponent<RectTransform>(), inviteX, inviteY + 24, inviteW, touchHeight);
            float footerY = matchY + matchHeight + 10;
            Box(footer, 0, footerY, left, LobbyPresentationRules.FooterHeight(h, compact));
            Box(rosterPanel, left + 24, 0, w - left - 24, h);
            float right = w - left - 24;
            // Corner chat at the very top right: CHAT LOG, entry and SEND on one line, lines below.
            // Narrower screens keep room for the pager left of the chat line.
            float dockWidth = chatDockWidth = compact ? 0f : Mathf.Clamp(right - 280f, 300f, 560f), dockHeight = Mathf.Min(260f, h * .34f);
            LayoutSquadHeader(right, LobbyShowcaseRules.PageCount(Mathf.Max(1, room.State.members.Length)) > 1);
            if (!compact)
            {
                Box(inlineChat, w - dockWidth + ChatLogButtonWidth, 4, dockWidth - ChatLogButtonWidth - 8, dockHeight);
                LayoutInlineChat(dockWidth - ChatLogButtonWidth - 8, dockHeight);
            }
            float controls = Mathf.Min(compact ? 520 : 420, right - 32);
            float x = (right - controls) * .5f;
            Box(stageHint.rectTransform, x, h - touchHeight - 56, controls, 32);
            Box(ownDroneButton.GetComponent<RectTransform>(), x, h - touchHeight - 56, controls, 32);
            LayoutStageActions(x, h - touchHeight - 14, controls, touchHeight);
            stageControlsWidth = controls;
            stageControlsY = 65;
            // Match the stage to the real safe-area roster, including ultrawide margins.
            Canvas.ForceUpdateCanvases();
            Rect screenBounds = Launcher.ScreenBounds(rosterPanel);
            float screenWidth = Mathf.Max(1, Screen.width);
            float leftEdge = Mathf.Clamp01(screenBounds.xMin / screenWidth);
            float rightEdge = Mathf.Clamp01(screenBounds.xMax / screenWidth);
            stage.SetComposition(Mathf.Max(.15f, rightEdge - leftEdge), rosterPanel, true, rightEdge);
            stage.SetAspect(Screen.width / Mathf.Max(1f, Screen.height));
        }
        float footerW = portrait ? w : columnWidth;
        if (portrait)
        {
            socialPreview.gameObject.SetActive(true);
            Box(socialPreview.rectTransform, 18, 10, footerW - 162, 42);
            Box(chatButton.GetComponent<RectTransform>(), w - 144, 2, 140, 46);
            Box(playersButton.GetComponent<RectTransform>(), footerW - 144, 10, 126, 48);
            Top(status.rectTransform, 18, 65, 18, 32);
            Top(progressTrack, 18, 102, 18, 5);
        }
        else
        {
            float bw = (footerW - 44) * .5f;
            Box(customizeButton.GetComponent<RectTransform>(), 18, 10, bw, touchHeight);
            Box(teamButton.GetComponent<RectTransform>(), 26 + bw, 10, bw, touchHeight);
            Box(playersButton.GetComponent<RectTransform>(), 18, 18 + touchHeight, footerW - 36, touchHeight);
            // Hide nonessential activity copy when the safe-area budget is tight, and when
            // the corner chat already shows the latest lines.
            float previewY = 24 + 2 * touchHeight;
            float statusY = LobbyPresentationRules.HostStatusY(footer.rect.height);
            socialPreview.gameObject.SetActive(compact && statusY - previewY >= 34);
            Box(socialPreview.rectTransform, 18, previewY, footerW - 36, 32);
        }
        LayoutPrimaryActions();
        float rowW = (stageControlsWidth - 8) * .5f;
        for (int i = 0; i < rows.Length; i++)
        {
            Row row = rows[i];
            Box(row.root, (i % 2) * (rowW + 8), (i / 2) * 55, rowW, 52);
            Box(row.stripe.rectTransform, 0, 5, 4, 42);
            Box(row.face.rectTransform, 6, 5, 42, 42);
            Box(row.name.rectTransform, 53, 3, rowW - 120, 26);
            Box(row.details.rectTransform, 53, 28, rowW - 120, 20);
            Box(row.state.rectTransform, rowW - 67, 2, 62, 48);
        }
        if (!first) Refresh();
    }

    private void LayoutHeader(float width)
    {
        float infoY = portrait ? 60 : compactLayout ? 50
                                                    : 74;
        Box(header, 0, 0, width, portrait ? 108 : compactLayout ? 96
                                                                : 120);
        Box(leaveButton.GetComponent<RectTransform>(), 0, 2, 108, 46);
        Box(title.rectTransform, 120, 0, width - (portrait ? 270 : 124), 48);
        // Role and population share a concise line; no competing overline on small displays.
        subtitle.gameObject.SetActive(!compactLayout && !portrait);
        Box(subtitle.rectTransform, 120, 46, width - 124, 28);
        float visibilityWidth = Mathf.Clamp(width * .30f, 104f, 172f);
        Box(visibilityButton.GetComponent<RectTransform>(), 4, infoY, visibilityWidth, 46);
        Box(guestVisibility.rectTransform, 4, infoY, visibilityWidth, 46);
        float left = visibilityWidth + 12f, available = Mathf.Max(1f, width - left - 4f), cell = available / 3f;
        Box(population.rectTransform, left, infoY, cell, 37);
        Box(botPopulation.rectTransform, left + cell, infoY, cell, 37);
        Box(readyPopulation.rectTransform, left + 2 * cell, infoY, cell, 37);
        Box(occupancyBar, left, infoY + 39, available, 5);
        LayoutPopulationSlots(available);
    }

    private void LayoutPopulationSlots(float width)
    {
        int capacity = MatchCapacity;
        if (capacity == occupancyCapacity && Mathf.Abs(width - occupancyWidth) < .5f) return;
        occupancyCapacity = capacity;
        occupancyWidth = width;
        float gap = Mathf.Min(width < 220f ? 2f : 3f, width / Mathf.Max(1, capacity * 2));
        float cell = Mathf.Max(1f, (width - (capacity - 1) * gap) / capacity);
        for (int i = 0; i < populationSlots.Length; i++)
        {
            populationSlots[i].gameObject.SetActive(i < capacity);
            if (i < capacity) Box(populationSlots[i].rectTransform, i * (cell + gap), 0, cell, 5);
        }
    }

    private void LayoutPrimaryActions()
    {
        float width = footer.rect.width - 36;
        float y = portrait ? 128f : footer.rect.height - 76f;
        const float height = 64f;
        bool hostToggle = room.IsHost && !launching;
        float readyWidth = Mathf.Min(190f, width * .42f);
        float statusY = y - 70f;
        Box(status.rectTransform, 18, statusY, hostToggle ? width - readyWidth - 10 : width, 40);
        Top(progressTrack, 18, y - 8, 18, 5);
        Box(readyButton.GetComponent<RectTransform>(), hostToggle ? 18 + width - readyWidth : 18,
            hostToggle ? statusY : y, hostToggle ? readyWidth : width, hostToggle ? Mathf.Min(touchHeight, 60f) : height);
        Box(startButton.GetComponent<RectTransform>(), 18, y, width, height);
    }

    private void UpdateLaunchUI()
    {
        if (secondaryGroups == null) return;
        float alpha = GameSettings.ReducedMotion ? (launching ? 0f : 1f) : Mathf.MoveTowards(secondaryGroups[0].alpha, launching ? 0f : 1f, Time.unscaledDeltaTime * 5f);
        foreach (CanvasGroup group in secondaryGroups)
        {
            if (group.alpha != alpha) group.alpha = alpha;
            if (group.interactable == launching) group.interactable = !launching;
            if (group.blocksRaycasts == launching) group.blocksRaycasts = !launching;
        }
        // Keep the host cancel action readable until deployment is committed, then fade it too.
        float footerAlpha = !launching ? 1f : room.State.deploying    ? 0f
                                          : room.State.countdown == 1 ? .8f
                                                                      : 1f;
        footerGroup.alpha = GameSettings.ReducedMotion ? footerAlpha : Mathf.MoveTowards(footerGroup.alpha, footerAlpha, Time.unscaledDeltaTime * 5f);
        footerGroup.interactable = footerGroup.blocksRaycasts = !room.State.deploying;
    }

    private void SetLaunching(bool value)
    {
        if (launching == value) return;
        launching = value;
        if (value)
        {
            pageBeforeLaunch = matchPage;
            squadPageBeforeLaunch = pageBeforeCustomize >= 0 ? pageBeforeCustomize : page;
            for (int i = 0; i < room.State.members.Length; i++)
                if (room.State.members[i].actor == room.LocalActor)
                {
                    page = i / LobbyShowcaseRules.PageSize;
                    break;
                }
            OptionPicker.Close();
            MenuDialog.CloseForLobbyTransition();
            if (matchPage) SelectPage(false, false);
        }
        else
        {
            page = squadPageBeforeLaunch;
            if (pageBeforeLaunch) SelectPage(true, false);
        }
        LayoutPrimaryActions();
        UpdateLaunchUI();
    }

    private void SelectPage(bool match) => SelectPage(match, true);

    private void SelectPage(bool match, bool refresh)
    {
        matchPage = match;
        UITheme.StyleButton(squadTab, match ? UITheme.ButtonStyle.Secondary : UITheme.ButtonStyle.Primary, 23);
        UITheme.StyleButton(matchTab, match ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, 23);
        if (portrait)
        {
            rosterPanel.gameObject.SetActive(!match);
            invitePanel.gameObject.SetActive(match);
        }
        if (refresh) Refresh();
        if (refresh && MenuNavigation.UsingGamepad) MenuNavigation.Focus(match ? matchTab : squadTab);
    }

    private void LayoutStage(float width, float height)
    {
        rosterHeadingText.gameObject.SetActive(true);
        Box(rosterHeadingText.rectTransform, 16, 8, Mathf.Max(1, width - 160), 44);
        Box(stageFrame, 16, 56, width, height);
        Box(stageHint.rectTransform, 16, 59 + height, width, 22);
        Box(ownDroneButton.GetComponent<RectTransform>(), 16, 57 + height, width, 26);
        Box(prevPage.GetComponent<RectTransform>(), width - 113, 15, 38, 36);
        Box(pageLabel.rectTransform, width - 72, 15, 60, 36);
        Box(nextPage.GetComponent<RectTransform>(), width - 9, 15, 38, 36);
        float controls = 84 + height;
        LayoutStageActions(16, controls, width, 38);
        // Without the touch action row, the buttons below move up into its place.
        if (!TouchControls.UsingTouch) controls -= 43;
        float half = (width - 8) / 2;
        stageControlsWidth = width;
        stageControlsY = controls + 43;
        Box(customizeButton.GetComponent<RectTransform>(), 16, stageControlsY, half, 38);
        Box(teamButton.GetComponent<RectTransform>(), 24 + half, controls + 43, half, 38);
        Box(rowsRoot, 16, controls + 86, width, 114);
        if (stage != null) stage.SetAspect(width / height);
    }

    // Jump, crouch, fire and cheer (Emote) have game keys and controller buttons, so only touch
    // shows them on screen. Relaid when the input device changes.
    private void LayoutStageActions(float x, float y, float width, float height)
    {
        hintGamepad = MenuNavigation.UsingGamepad;
        bool touch = TouchControls.UsingTouch;
        actionsTouch = touch ? 1 : 0;
        foreach (Button action in new[] { jumpButton, crouchButton, fireButton, cheerButton }) action.gameObject.SetActive(touch);
        if (touch)
        {
            float quarter = (width - 18) / 4;
            Box(jumpButton.GetComponent<RectTransform>(), x, y, quarter, height);
            Box(crouchButton.GetComponent<RectTransform>(), x + quarter + 6, y, quarter, height);
            Box(fireButton.GetComponent<RectTransform>(), x + 2 * (quarter + 6), y, quarter, height);
            Box(cheerButton.GetComponent<RectTransform>(), x + 3 * (quarter + 6), y, quarter, height);
        }
    }

    private void LayoutSquadHeader(float width, bool paged)
    {
        float end;
        if (chatDockWidth > 0f && chatExpanded)
        {
            // CHAT LOG sits on the corner chat's entry line, to the left of the field.
            Box(chatButton.GetComponent<RectTransform>(), width - chatDockWidth, 4, ChatLogButtonWidth - 8, 42);
            end = width - chatDockWidth - 10;
        }
        else
        {
            float chatWidth = Mathf.Min(160f, Mathf.Max(104f, width * .30f));
            Box(chatButton.GetComponent<RectTransform>(), width - chatWidth - 8, 8, chatWidth, 44);
            end = width - chatWidth - 18;
        }
        float pagerWidth = paged ? Mathf.Min(140f, Mathf.Max(90f, end - 16f)) : 0f;
        float arrow = Mathf.Min(38f, pagerWidth * .28f);
        // Landscape: the scene speaks for itself; the lobby header already names the room.
        rosterHeadingText.gameObject.SetActive(false);
        Box(prevPage.GetComponent<RectTransform>(), end - pagerWidth, 12, arrow, 36);
        Box(pageLabel.rectTransform, end - pagerWidth + arrow, 12, Mathf.Max(1, pagerWidth - 2 * arrow), 36);
        Box(nextPage.GetComponent<RectTransform>(), end - arrow, 12, arrow, 36);
    }

    internal void SetCrouchLabel(bool crouched)
    {
        if (crouchButton == null) return;
        Text label = crouchButton.GetComponentInChildren<Text>();
        string value = crouched ? "STAND UP" : "CROUCH";
        if (label != null && label.text != value) label.text = value;
    }

    private void ReturnToOwnDrone()
    {
        if (room == null || !room.Active) return;
        for (int i = 0; i < room.State.members.Length; i++)
        {
            if (room.State.members[i].actor != room.LocalActor) continue;
            page = LobbyShowcaseRules.PageForActor(i);
            choseInitialPage = true;
            savedPage = page;
            Refresh();
            return;
        }
    }

    private void ChangePage(int delta)
    {
        page = LobbyShowcaseRules.WrapPage(page + delta, Mathf.Max(1, room.State.members.Length));
        choseInitialPage = true;
        savedPage = page;
        Refresh();
    }

    private static int LastId(LobbyRoom.SocialLine[] lines) => lines == null || lines.Length == 0 ? 0 : lines[lines.Length - 1].id;

    public void RefreshNetwork()
    {
        if (room == null || displayed == null)
        {
            Refresh();
            return;
        }
        var state = room.State;
        bool structural = state.members.Length != displayed.members.Length || state.countdown != displayed.countdown || state.countdownSerial != displayed.countdownSerial ||
                          state.deploying != displayed.deploying || state.unlisted != displayed.unlisted || state.settingsRevision != displayed.settingsRevision ||
                          state.settingsPending != displayed.settingsPending || state.settingsNotice != displayed.settingsNotice ||
                          LastId(state.social) != LastId(displayed.social) || LastId(state.chat) != LastId(displayed.chat) ||
                          displayedUnread != room.UnreadChat || displayedCapacity != room.Capacity || displayedActive != room.Active || displayedHost != room.IsHost ||
                          displayedCanDeploy != room.CanDeploy(true);
        bool pose = false;
        if (!structural)
            for (int i = 0; i < state.members.Length; i++)
            {
                if (!shownMembers[i].Matches(state.members[i]))
                {
                    structural = true;
                    break;
                }
                if (shownMembers[i].pose != state.members[i].poseRevision || shownMembers[i].crouched != state.members[i].crouched) pose = true;
            }
        if (structural)
        {
            Refresh();
            return;
        }
        if (stage != null)
        {
            if (pose)
            {
                poseRefreshes++;
                stage.RefreshPose(state);
            }
            else
            {
                aimRefreshes++;
                stage.RefreshAim(state);
            }
        }
        if (pose)
            for (int i = 0; i < state.members.Length; i++)
            {
                shownMembers[i].pose = state.members[i].poseRevision;
                shownMembers[i].crouched = state.members[i].crouched;
            }
    }

    public void Refresh()
    {
        if (room == null || title == null) return;
        var state = room.State;
        SetLaunching(state.countdown >= 0 || state.deploying);
        UpdateChatDock();
        fullUiRefreshes++;
        if (displayed != null && displayed.settingsRevision != state.settingsRevision &&
            shownSetup != null && state.settings != null && !shownSetup.Same(state.settings))
            rulesChangedUntil = Time.unscaledTime + 4f;
        displayed = state.CopyHeader();
        displayedUnread = room.UnreadChat;
        displayedCapacity = room.Capacity;
        displayedActive = room.Active;
        displayedHost = room.IsHost;
        displayedCanDeploy = room.CanDeploy(true);
        for (int i = 0; i < state.members.Length; i++) shownMembers[i] = new MemberView(state.members[i]);
        codeLabel.text = NetworkSession.RoomCode ?? "----";
        FillMap();
        bool teams = room.Setup != null && LobbySetupRules.IsTeamMode(room.Setup.mode);
        setupButtonText.text = room.IsHost ? "EDIT SETTINGS" : "MATCH RULES";
        setupButton.interactable = room.Active && !state.deploying && state.countdown < 0 && !state.settingsPending;
        customizeButton.interactable = room.CanEditPersonal;
        teamButton.gameObject.SetActive(teams);
        teamButton.interactable = room.CanEditPersonal && teams;
        if (portrait)
            Box(customizeButton.GetComponent<RectTransform>(), 16, stageControlsY, teams ? (stageControlsWidth - 8) * .5f : stageControlsWidth, 40);
        else
            Box(customizeButton.GetComponent<RectTransform>(), 18, 10, teams ? (footer.rect.width - 44) * .5f : footer.rect.width - 36, touchHeight);
        int preference = room.LocalTeamPreference;
        teamButtonText.text = "TEAM: " + (preference < 0 || preference > 1 ? "AUTO" : Manager.TeamNames[preference]);
        int registered = 0, ready = 0;
        int count = state.members.Length;
        if (!choseInitialPage || pageBeforeCustomize >= 0)
        {
            for (int i = 0; i < count; i++)
                if (state.members[i].actor == room.LocalActor && state.members[i].registered)
                {
                    page = i / LobbyShowcaseRules.PageSize;
                    choseInitialPage = true;
                    break;
                }
        }
        page = LobbyShowcaseRules.WrapPage(page, room.Capacity);
        int first = page * LobbyShowcaseRules.PageSize;
        int pages = LobbyShowcaseRules.PageCount(Mathf.Max(1, count));
        if (page >= pages)
        {
            page = pages - 1;
            first = page * LobbyShowcaseRules.PageSize;
        }
        if (choseInitialPage) savedPage = page;
        pageLabel.text = (page + 1) + " / " + pages;
        prevPage.interactable = nextPage.interactable = pages > 1;
        prevPage.gameObject.SetActive(pages > 1);
        nextPage.gameObject.SetActive(pages > 1);
        pageLabel.gameObject.SetActive(pages > 1);
        if (!portrait) LayoutSquadHeader(rosterPanel.rect.width, pages > 1);
        if (stage != null) stage.Refresh(state, first, room.Capacity);
        bool localVisible = false, localCrouched = false;
        for (int i = 0; i < count; i++)
        {
            if (state.members[i].registered) registered++;
            if (state.members[i].ready) ready++;
            if (i >= first && i < first + LobbyShowcaseRules.PageSize && state.members[i].actor == room.LocalActor)
            {
                localVisible = true;
                localCrouched = state.members[i].crouched;
            }
        }
        bool canPlay = room.Active && room.LocalRegistered && localVisible && state.countdown < 0 && !state.deploying;
        jumpButton.interactable = crouchButton.interactable = fireButton.interactable = cheerButton.interactable = canPlay;
        SetCrouchLabel(localVisible && stage != null ? stage.LocalCrouched : localCrouched);
        stageHint.alignment = portrait ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter;
        bool touch = TouchControls.UsingTouch;
        stageHint.text = !localVisible ? "CONNECTING TO SQUAD" : touch ? "YOUR DRONE  /  DRAG TO AIM"
                                                                       : Manager.KeyFor(GameInput.Jump) + " JUMP  /  " + Manager.KeyFor(GameInput.Crouch) + " CROUCH  /  " + Manager.KeyFor(GameInput.Fire) + " FIRE  /  " + Manager.KeyFor(GameInput.Emote) + " CHEER";
        bool returnToDrone = !localVisible && room.LocalRegistered && count > 0;
        // Without the touch buttons the hint names the keys; on touch in landscape the YOU nameplate
        // under the drone already marks it, so only the status copy shows.
        stageHint.gameObject.SetActive(!returnToDrone && (portrait || !localVisible || !touch));
        ownDroneButton.gameObject.SetActive(returnToDrone);
        ownDroneButton.interactable = !launching && returnToDrone;
        // Nameplates are the desktop roster. Avoid generating face thumbnails for hidden rows.
        if (portrait)
            for (int i = 0; i < rows.Length; i++)
            {
                Row row = rows[i];
                int index = first + i;
                bool occupied = index < count;
                bool visible = i < LobbyPresentationRules.VisiblePads(LobbyShowcaseRules.SlotsOnPage(first, room.Capacity), Mathf.Max(0, count - first));
                row.root.gameObject.SetActive(visible);
                if (!visible) continue;
                var member = occupied ? state.members[index] : null;
                bool me = occupied && member.actor == room.LocalActor;
                row.plate.color = me ? UITheme.AccentTint : occupied ? UITheme.Surface
                                                                     : UITheme.Field;
                row.stripe.gameObject.SetActive(occupied);
                row.stripe.color = member != null && member.team >= 0 && member.team <= 1 ? Manager.TeamColors[member.team] : member != null && member.host ? UITheme.Reward
                                                                                                                          : me                              ? UITheme.Accent
                                                                                                                                                            : UITheme.Border;
                row.name.text = occupied ? member.name + (me ? " (YOU)" : "") : "OPEN SLOT";
                row.name.color = occupied ? UITheme.TextColor : UITheme.MutedText;
                row.details.text = occupied && member.registered ? (member.host ? "HOST / " : "") + "LV " + member.level +
                                                                       (member.team >= 0 && member.team <= 1 ? " / " + Manager.TeamNames[member.team] : " / " + Hats.Name(member.hat))
                                   : occupied ? "JOINING ROOM"
                                              : "INVITE A FRIEND";
                row.state.text = occupied ? member.ready ? "READY" : member.registered ? "WAITING"
                                                                                       : "JOINING"
                                          : "";
                row.state.color = occupied && member.ready ? UITheme.Success : UITheme.MutedText;
                row.face.enabled = occupied && member.registered;
                if (occupied && member.registered && row.lastFace != member.face)
                {
                    row.lastFace = member.face;
                    row.face.sprite = CosmeticIcons.Face(member.face);
                }
            }
        var setup = room.Setup;
        int botCapacity = MatchCapacity;
        int expectedBots = setup == null ? 0 : BotLogic.DesiredBotCount(setup.bots, count, botCapacity);
        population.text = count + "/" + botCapacity + "\nPLAYERS";
        botPopulation.text = (setup == null ? "—" : expectedBots.ToString()) + "\nBOTS";
        readyPopulation.text = ready + "/" + count + "\nREADY";
        readyPopulation.color = count > 0 && ready == count ? UITheme.Success : UITheme.MutedText;
        LayoutPopulationSlots(occupancyBar.rect.width);
        for (int i = 0; i < populationSlots.Length; i++)
        {
            int kind = LobbyPresentationRules.PopulationSlot(i, count, expectedBots, botCapacity);
            populationSlots[i].color = kind == 2 ? UITheme.Accent : kind == 1 ? UITheme.MutedText
                                                                              : UITheme.Track;
        }
        socialPreview.text = rulesChangedUntil > 0f ? "MATCH RULES UPDATED / READY UP AGAIN" : room.LatestSocial();
        chatButton.GetComponentInChildren<Text>().text = ChatButtonLabel();
        RefreshInlineChat();
        socialPreview.color = rulesChangedUntil > 0f || room.UnreadChat > 0 ? UITheme.AccentText : UITheme.MutedText;
        chatButton.interactable = room.Active && room.LocalRegistered && !state.deploying && state.countdown < 0;
        playersButton.gameObject.SetActive(count > 1);
        playersButton.interactable = room.Active && count > 1 && !state.deploying && state.countdown < 0;
        // Chat stays anchored at the top right in both layouts; roster refreshes never move it.
        string policy = state.unlisted ? "PRIVATE" : "PUBLIC";
        visibilityText.text = policy + "  /  EDIT";
        guestVisibility.text = policy;
        visibilityButton.gameObject.SetActive(room.IsHost);
        guestVisibility.gameObject.SetActive(!room.IsHost);
        visibilityButton.interactable = room.Active && room.CanManage;
        subtitle.text = "CAPSHOTS  /  " + (room.IsHost ? "SQUAD LEADER" : "SQUAD MEMBER");
        status.text = state.deploying ? "DEPLOYING SQUAD" : state.settingsPending ? "SYNCHRONIZING MATCH SETTINGS"
                                                        : state.countdown >= 0    ? "DEPLOYING IN " + state.countdown
                                                        : count == 0              ? "CONNECTING TO THE LOBBY"
                                                        : registered < count      ? "WAITING FOR PLAYERS TO CONNECT"
                                                        : ready == count          ? "ALL PLAYERS READY"
                                                                                  : ready + " / " + count + " READY";
        if (!state.deploying && !state.settingsPending && state.countdown < 0)
        {
            if (!string.IsNullOrEmpty(state.settingsNotice))
                status.text = state.settingsNotice;
            else if (rulesChangedUntil > 0f && !socialPreview.gameObject.activeSelf)
                status.text = "RULES UPDATED / READY AGAIN";
        }
        status.color = launching ? UITheme.AccentText : count > 0 && ready == count && string.IsNullOrEmpty(state.settingsNotice) ? UITheme.Success
                                                                                                                                  : UITheme.TextColor;
        progressFill.rectTransform.anchorMax = new Vector2(count > 0 ? (float)ready / count : 0, 1);
        progressFill.rectTransform.offsetMin = progressFill.rectTransform.offsetMax = Vector2.zero;
        bool localRegistered = false;
        foreach (var member in state.members)
            if (member.actor == room.LocalActor) localRegistered = member.registered;
        bool guestCanUnready = launching && !room.IsHost && !state.forced && room.LocalReady && !state.deploying;
        readyButton.gameObject.SetActive(!launching || guestCanUnready);
        readyButton.interactable = room.Active && localRegistered && (!launching || guestCanUnready) && !state.settingsPending;
        readyLabel.text = guestCanUnready ? "UNREADY / CANCEL" : room.IsHost   ? (room.LocalReady ? "READY / EDIT" : "READY UP")
                                                             : room.LocalReady ? "UNREADY"
                                                                               : "READY UP";
        readyLabel.resizeTextForBestFit = true;
        readyLabel.resizeTextMinSize = 14;
        readyLabel.resizeTextMaxSize = 22;
        if (!readyStyled || readyStyledHost != room.IsHost)
        {
            UITheme.StyleButtonBackground(readyButton, room.IsHost ? UITheme.ButtonStyle.Secondary : UITheme.ButtonStyle.Primary);
            readyLabel.color = room.IsHost ? UITheme.TextColor : UITheme.AccentInk;
            readyStyled = true;
            readyStyledHost = room.IsHost;
        }
        if (room.IsHost)
        {
            UITheme.SetSelected(readyButton, room.LocalReady, UITheme.Success);
            readyLabel.color = room.LocalReady ? UITheme.Success : UITheme.MutedText;
        }
        else
            UITheme.SetSelected(readyButton, false);
        startButton.gameObject.SetActive(room.IsHost);
        LayoutPrimaryActions();
        startButton.interactable = room.Active && !state.deploying && (state.countdown >= 0 || room.CanDeploy(true));
        startLabel.text = state.countdown >= 0 ? "CANCEL START" : "DEPLOY SQUAD";
        MenuNavigation.Home = room.IsHost ? startButton : readyButton.gameObject.activeSelf ? readyButton
                                                                                            : null;
        if (launching && room.IsHost && startButton.interactable && MenuNavigation.UsingGamepad) MenuNavigation.Focus(startButton);
        inviteButton.interactable = copyCode.interactable = copyLink.interactable = shareButton.interactable = room.Active && !launching && NetworkSession.RoomCode != null;
    }

    private static void Box(RectTransform rect, float x, float y, float w, float h)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(Mathf.Max(1, w), Mathf.Max(1, h));
    }

    private static void Top(RectTransform rect, float left, float y, float right, float h)
    {
        UITheme.Row(rect, y, h);
        rect.offsetMin = new Vector2(left, rect.offsetMin.y);
        rect.offsetMax = new Vector2(-right, rect.offsetMax.y);
    }

    private void OnDestroy()
    {
        Debug.Log($"Lobby UI: {fullUiRefreshes} structural / {poseRefreshes} pose / {aimRefreshes} lightweight refreshes");
        if (MenuNavigation.Home == readyButton || MenuNavigation.Home == startButton) MenuNavigation.Home = null;
        if (chatExpanded && room != null) room.SetChatReading(false);
        if (qr != null) Destroy(qr);
    }
}

// Put on a large lobby dialog (match settings, chat log, squad management) to hide the lobby
// panels behind it while it is open (LobbyRoomUI.LateUpdate).
internal sealed class LobbyHideBehind : MonoBehaviour
{
    internal static int Open { get; private set; }
    private void OnEnable() => Open++;
    private void OnDisable() => Open = Mathf.Max(0, Open - 1);
}
