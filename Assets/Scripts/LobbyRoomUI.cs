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
    private bool matchPage, readyStyled, readyStyledOn, launching, pageBeforeLaunch;
    private int pageBeforeCustomize = -1, squadPageBeforeLaunch;
    private CanvasGroup footerGroup;
    // While the squad launches, a compact card takes the readiness footer's place: where the squad is
    // going, the countdown as a bar (the stage itself counts 03 / 02 / 01) and one cancel action
    private const float LaunchCardHeight = 134f;
    private RectTransform launchCard, launchFill;
    private CanvasGroup launchGroup;
    private Text launchKicker, launchMap, launchMode, launchCancelLabel;
    private Button launchCancel;
    private int launchSerial = -1;
    private float launchStartedAt = -1f;
    private bool launchCanCancel;
    private CanvasGroup[] secondaryGroups;
    private Text guestVisibility, inviteCaption;
    private Button shareButton;
    private float resetCopyAt;
    private LobbyShowcase stage;
    private Text pageLabel, stageHint;
    private Button prevPage, nextPage, jumpButton, crouchButton, fireButton, cheerButton, chatButton, populationButton, ownDroneButton;
    private Text socialPreview;
    private RectTransform inlineChat;
    private InputField chatEntry;
    private Text chatFeedback;
    private readonly Text[] chatLines = new Text[4];
    private bool chatExpanded;
    private CanvasGroup entrance, customizeHide;
    private bool customizeOpen;
    private float entranceAt;
    private bool revealRequested, revealed;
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
        public int actor, connection, level, hat, face, gunFinish, droneSkin, handStyle, team, preference, pose;
        public string name;
        public bool ready, registered, host, crouched;
        public MemberView(LobbyRoom.Member m)
        {
            actor = m.actor;
            connection = m.connection;
            level = m.level;
            hat = m.hat;
            face = m.face;
            gunFinish = m.gunFinish;
            droneSkin = m.droneSkin;
            handStyle = m.handStyle;
            team = m.team;
            preference = m.teamPreference;
            pose = m.poseRevision;
            name = m.name;
            ready = m.ready;
            registered = m.registered;
            host = m.host;
            crouched = m.crouched;
        }
        public bool Matches(LobbyRoom.Member m) => actor == m.actor && connection == m.connection && level == m.level && hat == m.hat && face == m.face && gunFinish == m.gunFinish && droneSkin == m.droneSkin && handStyle == m.handStyle && team == m.team && preference == m.teamPreference && name == m.name && ready == m.ready && registered == m.registered && host == m.host;
    }
    private Image mapImage, progressFill;
    private Text title, population, botPopulation, status, readyLabel, startLabel, codeLabel, modeLabel, mapLabel, settingsLabel, scanHint, youHeading;
    private const int MaxSlots = 16;
    private int MatchCapacity => room == null ? MaxSlots : Mathf.Clamp(room.Setup != null && room.Setup.coop ? Mathf.Min(room.Capacity, WaveRules.MaxSurvivors) : room.Capacity, 1, MaxSlots);
    // Landscape: one left card (match, invite, you, ready) over a dark left gradient for legibility.
    private RectTransform leftCard, readyCheck;
    private Image leftShade, cardDivider, chatBand, visibilitySwitch, visibilityKnob;
    private string inviteIcon;
    private float chatLineHeight = 28f;
    private bool keyHintShown;
    private const float YouY = 36f;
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
    private int visibleChatLines = 4;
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
        leftShade = UITheme.NewGradient(safe, Vector2.left, new Color(UITheme.Backdrop.r, UITheme.Backdrop.g, UITheme.Backdrop.b, .82f), 900f);
        leftShade.raycastTarget = false;
        shell = UITheme.NewRect("Lobby layout", safe);
        shell.anchorMin = shell.anchorMax = shell.pivot = new Vector2(.5f, .5f);
        // Landscape moves the nameplates out of the shell into canvasRoot.
        entrance = canvasRoot.gameObject.AddComponent<CanvasGroup>();
        entranceAt = Time.unscaledTime;
        // Hidden until the hangar is ready (LateUpdate), with or without the fade
        entrance.alpha = 0f;
        entrance.interactable = entrance.blocksRaycasts = false;

        header = UITheme.NewRect("Heading", shell);
        title = Label(header, "LOBBY", UITheme.MenuTitleSize, UITheme.TextColor, UITheme.FontRole.Display);
        // The player count opens Players (the player list, mute and remove).
        populationButton = UITheme.NewButton(header, "—  PLAYERS", UITheme.ButtonStyle.Ghost, OpenPlayers, UITheme.MenuBodySize, 44);
        population = populationButton.GetComponentInChildren<Text>();
        UITheme.SetFont(population, UITheme.FontRole.Data);
        population.color = UITheme.AccentText;
        UITheme.AddCardIcon(populationButton, "team", UITheme.AccentText, true);
        population.resizeTextForBestFit = true;
        population.resizeTextMinSize = 12;
        population.resizeTextMaxSize = 18;
        botPopulation = Label(header, "— BOTS", UITheme.MenuBodySize, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleCenter, fit: true);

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
        stageHint = Label(rosterPanel, "LOCAL DRONE / AIM WITH MOUSE OR RIGHT STICK", UITheme.MenuLabelSize, UITheme.MutedText, UITheme.FontRole.Data, fit: true);
        ownDroneButton = UITheme.NewButton(rosterPanel, "RETURN TO YOUR DRONE", UITheme.ButtonStyle.Secondary, ReturnToOwnDrone, UITheme.MenuLabelSize, 32);
        ownDroneButton.gameObject.SetActive(false);
        prevPage = UITheme.NewButton(rosterPanel, "<", UITheme.ButtonStyle.Secondary, () => ChangePage(-1), UITheme.MenuHeadingSize, 34);
        nextPage = UITheme.NewButton(rosterPanel, ">", UITheme.ButtonStyle.Secondary, () => ChangePage(1), UITheme.MenuHeadingSize, 34);
        pageLabel = Label(rosterPanel, "", UITheme.MenuBodySize, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        jumpButton = UITheme.NewButton(rosterPanel, "JUMP", UITheme.ButtonStyle.Secondary, () => stage.RequestLocalPose(LobbyShowcaseRules.Jump), UITheme.MenuBodySize, 40);
        crouchButton = UITheme.NewButton(rosterPanel, "CROUCH", UITheme.ButtonStyle.Secondary, () => stage.RequestLocalPose(LobbyShowcaseRules.Crouch), UITheme.MenuBodySize, 40);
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
        cheerButton = UITheme.NewButton(rosterPanel, "EMOTE", UITheme.ButtonStyle.Secondary, () => stage.OpenEmoteWheel(), UITheme.MenuBodySize, 40);
        rowsRoot = UITheme.NewRect("Roster rows", rosterPanel);
        for (int i = 0; i < rows.Length; i++) rows[i] = MakeRow();

        leftCard = Panel("Lobby card", shell);
        invitePanel = Panel("Match and invitations", shell);
        inviteHeading = Label(invitePanel, "NEXT MATCH", UITheme.MenuLabelSize, UITheme.AccentText, UITheme.FontRole.Data);
        mapArt = UITheme.NewRect("Map preview", invitePanel);
        mapImage = UITheme.NewImage("Map", mapArt, Color.white, 0);
        UITheme.Stretch(mapImage.rectTransform);
        mapImage.preserveAspect = true;
        mapImage.raycastTarget = false;
        modeLabel = Label(invitePanel, "", UITheme.MenuTitleSize, UITheme.TextColor, UITheme.FontRole.Display, fit: true);
        mapLabel = Label(invitePanel, "", 22, UITheme.AccentText, UITheme.FontRole.Data, fit: true);
        settingsLabel = Label(invitePanel, "", UITheme.MenuBodySize, UITheme.MutedText, UITheme.FontRole.Body, fit: true);
        codeLabel = Label(invitePanel, NetworkSession.RoomCode ?? "----", 38, UITheme.AccentText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        visibilityButton = UITheme.NewButton(header, "PRIVATE", UITheme.ButtonStyle.Ghost, () =>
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
        // A lock, PRIVATE and an on/off switch: the button reads as a setting, not a label.
        UITheme.AddCardIcon(visibilityButton, "lock", UITheme.AccentText, true);
        visibilityText.resizeTextMinSize = 12;
        visibilityText.alignment = TextAnchor.MiddleLeft;
        visibilityText.rectTransform.offsetMin = new Vector2(34, visibilityText.rectTransform.offsetMin.y);
        visibilityText.rectTransform.offsetMax = new Vector2(-50, visibilityText.rectTransform.offsetMax.y);
        visibilitySwitch = UITheme.NewImage("Switch", visibilityButton.transform, UITheme.Track, 10f);
        visibilitySwitch.rectTransform.anchorMin = visibilitySwitch.rectTransform.anchorMax = visibilitySwitch.rectTransform.pivot = new Vector2(1f, .5f);
        visibilitySwitch.rectTransform.anchoredPosition = new Vector2(-8f, 0f);
        visibilitySwitch.rectTransform.sizeDelta = new Vector2(38f, 20f);
        visibilityKnob = UITheme.NewImage("Knob", visibilitySwitch.transform, UITheme.TextColor, 8f);
        visibilityKnob.rectTransform.sizeDelta = new Vector2(14f, 14f);
        guestVisibility = Label(header, "PRIVATE", UITheme.MenuBodySize, UITheme.AccentText, UITheme.FontRole.Data);
        inviteCaption = Label(invitePanel, "ROOM CODE", UITheme.MenuLabelSize, UITheme.MutedText, UITheme.FontRole.Data);
        inviteQrFrame = UITheme.NewRect("QR frame", invitePanel);
        scanHint = Label(invitePanel, "SCAN TO JOIN", UITheme.MenuLabelSize, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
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
        setupButton = UITheme.NewButton(invitePanel, "MATCH SETTINGS", UITheme.ButtonStyle.Secondary, () => LobbySetupDialog.Open(room), UITheme.MenuBodySize, 42);
        setupButtonText = setupButton.GetComponentInChildren<Text>();
        customizeButton = UITheme.NewButton(rosterPanel, "CUSTOMIZE", UITheme.ButtonStyle.Secondary, OpenCustomize, UITheme.MenuBodySize, 42);
        teamButton = UITheme.NewButton(rosterPanel, "TEAM: AUTO", UITheme.ButtonStyle.Secondary, () => LobbySetupDialog.OpenTeams(room), UITheme.MenuBodySize, 42);
        teamButtonText = teamButton.GetComponentInChildren<Text>();

        tabs = UITheme.NewRect("Mobile lobby tabs", shell);
        squadTab = UITheme.NewButton(tabs, "01  SQUAD", UITheme.ButtonStyle.Primary, () => SelectPage(false), 23, 52);
        matchTab = UITheme.NewButton(tabs, "02  MATCH / INVITE", UITheme.ButtonStyle.Secondary, () => SelectPage(true), 23, 52);
        footer = Panel("Readiness", shell);
        footerGroup = footer.gameObject.AddComponent<CanvasGroup>();
        cardDivider = UITheme.NewImage("Divider", footer, UITheme.Hairline, 0f);
        youHeading = Label(footer, "YOUR DRONE", UITheme.MenuLabelSize, UITheme.AccentText, UITheme.FontRole.Data);
        status = Label(footer, "WAITING FOR CONNECTION", UITheme.MenuBodySize, UITheme.TextColor, UITheme.FontRole.Data, fit: true);
        Image progress = UITheme.NewImage("Progress", footer, UITheme.Track, 3);
        progressTrack = progress.rectTransform;
        progressFill = UITheme.NewImage("Ready progress", progress.transform, UITheme.Success, 3);
        UITheme.Stretch(progressFill.rectTransform);
        Top(progress.rectTransform, 18, 50, 18, 5);
        readyButton = UITheme.NewButton(footer, "READY UP", UITheme.ButtonStyle.Secondary, room.ToggleReady, 22, 58);
        readyLabel = readyButton.GetComponentInChildren<Text>();
        // A check mark beside READY when on; the label stays centred.
        UITheme.AddCardIcon(readyButton, "check", UITheme.AccentInk, true);
        readyCheck = readyButton.transform.Find("Pictogram") as RectTransform;
        UITheme.Stretch(readyLabel.rectTransform);
        if (readyCheck != null)
        {
            readyCheck.anchorMin = readyCheck.anchorMax = new Vector2(.5f, .5f);
            readyCheck.anchoredPosition = new Vector2(-62f, 0f);
            readyCheck.gameObject.SetActive(false);
        }
        startButton = UITheme.NewButton(footer, "DEPLOY", UITheme.ButtonStyle.Primary, () =>
                                                                                       {
                                                                                           if (room.State.countdown >= 0)
                                                                                               room.CancelCountdown();
                                                                                           else
                                                                                               room.RequestStart();
                                                                                       },
                                        22, 58);
        startLabel = startButton.GetComponentInChildren<Text>();
        leaveButton = UITheme.NewButton(header, "BACK", UITheme.ButtonStyle.Ghost, RequestLeave, UITheme.MenuHeadingSize, 58);

        socialPreview = Label(footer, "SQUAD COMMS / SAY HELLO", UITheme.MenuBodySize, UITheme.MutedText, UITheme.FontRole.Body, fit: true);
        socialPreview.supportRichText = false;
        chatButton = UITheme.NewButton(footer, "CHAT", UITheme.ButtonStyle.Secondary, OpenChatLog, UITheme.MenuBodySize, 40);
        BuildLaunchCard();
        UITheme.AddCardIcon(copyCode, "copy", UITheme.AccentText, true);
        UITheme.AddCardIcon(copyLink, "copy", UITheme.AccentText, true);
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
                                                        customizeButton, teamButton, chatButton, socialPreview, inlineChat, leftShade, leftCard, youHeading, cardDivider })
            secondary.Add(control.gameObject.AddComponent<CanvasGroup>());
        secondaryGroups = secondary.ToArray();
        FillMap();
        Layout(true);
        Refresh();
        if (MenuNavigation.Home != null) MenuNavigation.Focus(MenuNavigation.Home);
    }

    private void BuildLaunchCard()
    {
        launchCard = Panel("Launch", shell);
        launchGroup = launchCard.gameObject.AddComponent<CanvasGroup>();
        launchGroup.alpha = 0f;
        launchKicker = Label(launchCard, "DEPLOYING SQUAD", UITheme.MenuLabelSize, UITheme.AccentText, UITheme.FontRole.Data);
        Top(launchKicker.rectTransform, 18, 14, 150, 20);
        launchMap = Label(launchCard, "", 30, UITheme.TextColor, UITheme.FontRole.Display, fit: true);
        Top(launchMap.rectTransform, 18, 36, 150, 40);
        launchMode = Label(launchCard, "", UITheme.MenuBodySize, UITheme.MutedText, UITheme.FontRole.Data, fit: true);
        Top(launchMode.rectTransform, 18, 78, 150, 24);
        Image track = UITheme.NewImage("Launch progress", launchCard, UITheme.Track, 3);
        Top(track.rectTransform, 18, 112, 18, 5);
        launchFill = UITheme.NewImage("Fill", track.transform, UITheme.Accent, 3).rectTransform;
        UITheme.Stretch(launchFill);
        launchCancel = UITheme.NewButton(launchCard, "CANCEL", UITheme.ButtonStyle.Secondary, () =>
        {
            if (room == null || !room.Active || room.State.deploying) return;
            if (room.IsHost) room.CancelCountdown();
            else if (launchCanCancel) room.ToggleReady();
        }, UITheme.MenuBodySize, 44);
        launchCancelLabel = launchCancel.GetComponentInChildren<Text>();
        RectTransform cancel = (RectTransform)launchCancel.transform;
        cancel.anchorMin = cancel.anchorMax = cancel.pivot = new Vector2(1f, 1f);
        cancel.anchoredPosition = new Vector2(-18f, -40f);
        cancel.sizeDelta = new Vector2(120f, 44f);
        launchCard.gameObject.SetActive(false);
    }

    // The launch card sits over the bottom of the readiness footer, at the footer's width
    private void UpdateLaunchCard()
    {
        if (launchCard == null || room == null) return;
        LobbyRoom.Roster state = room.State;
        float target = launching ? 1f : 0f;
        launchGroup.alpha = GameSettings.ReducedMotion ? target : Mathf.MoveTowards(launchGroup.alpha, target, Time.unscaledDeltaTime * 6f);
        bool visible = launching || launchGroup.alpha > 0f;
        if (launchCard.gameObject.activeSelf != visible) launchCard.gameObject.SetActive(visible);
        if (!visible) return;
        launchGroup.interactable = launchGroup.blocksRaycasts = launching && room.Active && !state.deploying && (room.IsHost || launchCanCancel);
        Box(launchCard, footer.anchoredPosition.x, -footer.anchoredPosition.y + footer.sizeDelta.y - LaunchCardHeight, footer.sizeDelta.x, LaunchCardHeight);
        if (launchCard.GetSiblingIndex() != launchCard.parent.childCount - 1) launchCard.SetAsLastSibling();
        if (state.countdown >= 0)
        {
            float started = Time.unscaledTime - LobbyPresentationRules.CountdownElapsed(state.countdown, state.countdownRemainingMs);
            if (launchSerial != state.countdownSerial || launchStartedAt < 0f) { launchSerial = state.countdownSerial; launchStartedAt = started; }
            else launchStartedAt = Mathf.Min(launchStartedAt, started);
        }
        float progress = state.deploying ? 1f : launchStartedAt >= 0f ? Mathf.Clamp01((Time.unscaledTime - launchStartedAt) / 3f) : 0f;
        launchFill.anchorMax = new Vector2(progress, 1f);
        launchKicker.text = state.deploying ? "LOADING ARENA" : "DEPLOYING SQUAD";
        launchMap.text = mapLabel.text;
        launchMode.text = modeLabel.text;
        bool cancelable = launchGroup.interactable;
        if (launchCancel.gameObject.activeSelf != cancelable || (cancelable && MenuNavigation.Home != launchCancel))
        {
            launchCancel.gameObject.SetActive(cancelable);
            // The footer's buttons are hidden now: the cancel action is the controller's home (the
            // network refresh also points it here, but only once the card is up)
            if (cancelable)
            {
                MenuNavigation.Home = launchCancel;
                if (MenuNavigation.UsingGamepad) MenuNavigation.Focus(launchCancel);
            }
            else if (MenuNavigation.Home == launchCancel) MenuNavigation.Home = null;
        }
        launchCancelLabel.text = room.IsHost ? "CANCEL" : "UNREADY";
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
        row.name = Label(row.root, "", UITheme.MenuHeadingSize, UITheme.TextColor, UITheme.FontRole.Body, fit: true);
        row.details = Label(row.root, "", UITheme.MenuLabelSize, UITheme.MutedText, UITheme.FontRole.Data, fit: true);
        row.state = Label(row.root, "", UITheme.MenuBodySize, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleRight, fit: true);
        return row;
    }

    private int shownMapScene = -2;
    private LobbyMatchSetup shownSetup;
    private void FillMap()
    {
        LobbyMatchSetup setup = room != null ? room.Setup : null;
        if (setup == null || (shownSetup != null && setup.Same(shownSetup))) return;
        shownSetup = setup.Copy();
        modeLabel.text = LoadingScreen.ModeName(setup.mode);
        mapLabel.text = setup.MapName.ToUpperInvariant();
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
        settingsLabel.text = setup.Rules;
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
        // A soft dark band behind the shown lines keeps them readable over the bright scene.
        chatBand = UITheme.NewImage("Chat band", chatLog, new Color(0f, 0f, 0f, .38f), UITheme.ControlRadius);
        for (int i = 0; i < chatLines.Length; i++)
        {
            chatLines[i] = Label(chatLog, "", UITheme.MenuBodySize, UITheme.TextColor, UITheme.FontRole.Body);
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
        var entryText = Label(field.rectTransform, "", UITheme.MenuBodySize, UITheme.TextColor, UITheme.FontRole.Body);
        var hint = Label(field.rectTransform, "Say something… (Enter to send)", UITheme.MenuBodySize, UITheme.MutedText, UITheme.FontRole.Body);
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
        GamepadTextField.Attach(chatEntry, "Squad chat", "SEND", SendInlineChat);
        chatSend = UITheme.NewButton(inlineChat, "SEND", UITheme.ButtonStyle.Primary, SendInlineChat, UITheme.MenuBodySize, 40);
        chatFeedback = Label(inlineChat, "", UITheme.MenuLabelSize, UITheme.MutedText, UITheme.FontRole.Body);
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
        float lineHeight = chatLineHeight = logHeight / visibleChatLines;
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
        Box(chatBand.rectTransform, -4, -2, chatLog.rect.width + 8, Mathf.Max(1, shown) * chatLineHeight + 6);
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
        // Dialogs (Customize, the full log, settings) get the screen to themselves, but not a controller's
        // keyboard typing in this chat.
        bool show = chatExpanded && (!MenuDialog.IsOpen || GamepadKeyboard.IsEditing(chatEntry));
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
        if (room == null || !room.Active || MenuDialog.IsOpen || OptionPicker.Showing || Typing || entrance == null || !entrance.interactable || LoadingScreen.Covering) return;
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
        // Lift the loading screen once the hangar shows your drone, then fade the panels in over it
        if (!revealRequested && (stage == null || stage.StageReady))
        {
            revealRequested = true;
            if (!room.State.deploying && (stage == null || !stage.LaunchCovered) && LoadingScreen.Visible)
                LoadingScreen.Hide();
        }
        if (revealRequested && !revealed && !LoadingScreen.Covering)
        {
            revealed = true;
            entranceAt = Time.unscaledTime;
        }
        if (revealed && entrance != null && entrance.alpha < 1f) entrance.alpha = GameSettings.ReducedMotion ? 1f : Mathf.SmoothStep(0, 1, Mathf.Clamp01((Time.unscaledTime - entranceAt) / .24f));
        if (revealed && entrance != null && !entrance.interactable && entrance.alpha >= .99f)
        {
            entrance.interactable = entrance.blocksRaycasts = true;
            if (MenuNavigation.UsingGamepad && MenuNavigation.Home != null) MenuNavigation.Focus(MenuNavigation.Home);
        }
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
        if (keyHintShown && LobbyShowcase.PoseUsed && stageHint.gameObject.activeSelf) stageHint.gameObject.SetActive(false);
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
        // Landscape draws the match and readiness sections on one shared card.
        leftCard.gameObject.SetActive(!portrait);
        leftShade.gameObject.SetActive(!portrait);
        cardDivider.gameObject.SetActive(!portrait);
        youHeading.gameObject.SetActive(!portrait);
        SetSectionPlates();
        SetInviteIcon(portrait ? "qr" : "share");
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
            Box(modeLabel.rectTransform, 18, 208, w - 36, 40);
            Box(mapLabel.rectTransform, 18, 248, w - 36, 26);
            Box(settingsLabel.rectTransform, 18, 274, w - 36, 24);
            Box(setupButton.GetComponent<RectTransform>(), 18, 300, w - 36, 44);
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
            LayoutStage(w - 32, 270);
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
            // Rows under the mode: map, rules and the setup button; the invite row needs room below it.
            float setupY = compact ? 122f : 140f;
            float matchHeight = Mathf.Max(compact ? LobbyPresentationRules.CompactMatchHeight(h) : 308f, setupY + 2f * touchHeight + 40f);
            float matchY = compact ? 100f : 112f;
            Box(invitePanel, 0, matchY, left, matchHeight);
            Box(inviteHeading.rectTransform, 18, 8, left - 36, 26);
            // Thumbnail and title are a single readable match summary, not a tiny
            // letterboxed image centered inside an excessively wide empty region.
            float artW = Mathf.Min(compact ? 220f : 236f, left * .40f);
            float artH = artW * 9f / 16f;
            Box(mapArt, 18, 38, artW, artH);
            float detailX = artW + 30;
            float detailW = left - detailX - 18;
            // Mode first and big, then the map and a short rules line.
            Box(modeLabel.rectTransform, detailX, 34, detailW, compact ? 36 : 44);
            Box(mapLabel.rectTransform, detailX, compact ? 70 : 78, detailW, compact ? 24 : 28);
            Box(settingsLabel.rectTransform, detailX, compact ? 94 : 106, detailW, compact ? 24 : 30);
            Box(setupButton.GetComponent<RectTransform>(), detailX, setupY, detailW, touchHeight);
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
            // The card ends under the ready action instead of stretching to the bottom edge.
            float footerY = matchY + matchHeight;
            float footerHeight = YouY + touchHeight + 16f + (compact ? 34f : 0f) + 130f;
            Box(footer, 0, footerY, left, footerHeight);
            Box(leftCard, 0, matchY, left, matchHeight + footerHeight);
            Box(cardDivider.rectTransform, 18, 0, left - 36, 1);
            // Shade the scene behind the card, through to just past its right edge.
            float shellLeft = safe.rect.width * .5f - w * fit * .5f;
            leftShade.rectTransform.sizeDelta = new Vector2(Mathf.Max(1f, shellLeft + (left + 220f) * fit), 0f);
            Box(rosterPanel, left + 24, 0, w - left - 24, h);
            float right = w - left - 24;
            // Corner chat at the very top right: CHAT LOG, entry and SEND on one line, lines below.
            // Narrower screens keep room for the pager left of the chat line.
            float dockWidth = chatDockWidth = compact ? 0f : Mathf.Clamp(right - 280f, 300f, 560f), dockHeight = Mathf.Min(180f, h * .34f);
            LayoutSquadHeader(right, LobbyShowcaseRules.PageCount(Mathf.Max(1, room.StageState.members.Length)) > 1);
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
            // Team headings keep clear of the corner chat (CHAT LOG button through the chat lines).
            Rect avoid = Rect.zero;
            if (!compact)
            {
                Rect dock = Launcher.ScreenBounds(inlineChat);
                Rect log = Launcher.ScreenBounds(chatButton.GetComponent<RectTransform>());
                float screenHeight = Mathf.Max(1, Screen.height);
                avoid = Rect.MinMaxRect(Mathf.Min(dock.xMin, log.xMin) / screenWidth, Mathf.Min(dock.yMin, log.yMin) / screenHeight,
                                        Mathf.Max(dock.xMax, log.xMax) / screenWidth, Mathf.Max(dock.yMax, log.yMax) / screenHeight);
            }
            stage.SetHeadingAvoid(avoid);
            stage.SetAspect(Screen.width / Mathf.Max(1f, Screen.height));
        }
        float footerW = portrait ? w : columnWidth;
        if (portrait)
        {
            socialPreview.gameObject.SetActive(true);
            Box(socialPreview.rectTransform, 18, 10, footerW - 36, 42);
            Box(chatButton.GetComponent<RectTransform>(), w - 144, 2, 140, 46);
        }
        else
        {
            float bw = (footerW - 44) * .5f;
            Box(youHeading.rectTransform, 18, 8, footerW - 36, 24);
            UITheme.SectionHeader(youHeading);
            Box(customizeButton.GetComponent<RectTransform>(), 18, YouY, bw, touchHeight);
            Box(teamButton.GetComponent<RectTransform>(), 26 + bw, YouY, bw, touchHeight);
            // Compact layouts have no corner chat, so the latest line shows here instead.
            socialPreview.gameObject.SetActive(compact);
            Box(socialPreview.rectTransform, 18, YouY + touchHeight + 10, footerW - 36, 30);
        }
        LayoutPrimaryActions();
        // Portrait roster rows: two across and five lines, so a full page of nine fits.
        float rowW = (stageControlsWidth - 8) * .5f;
        for (int i = 0; i < rows.Length; i++)
        {
            Row row = rows[i];
            Box(row.root, (i % 2) * (rowW + 8), (i / 2) * 34, rowW, 32);
            Box(row.stripe.rectTransform, 0, 4, 4, 24);
            Box(row.face.rectTransform, 6, 2, 28, 28);
            Box(row.name.rectTransform, 39, 0, rowW - 102, 17);
            Box(row.details.rectTransform, 39, 16, rowW - 102, 15);
            Box(row.state.rectTransform, rowW - 60, 0, 56, 32);
        }
        if (!first) Refresh();
    }

    private void LayoutHeader(float width)
    {
        float infoY = portrait ? 60 : compactLayout ? 50
                                                    : 56;
        Box(header, 0, 0, width, portrait ? 108 : compactLayout ? 96
                                                                : 104);
        Box(leaveButton.GetComponent<RectTransform>(), 0, 2, 108, 46);
        Box(title.rectTransform, 120, 0, width - (portrait ? 270 : 124), 48);
        // One line: the privacy switch, the player count (opens Players) and bots.
        // Readiness is counted once, beside the ready action.
        float visibilityWidth = Mathf.Clamp(width * .34f, 150f, 196f);
        Box(visibilityButton.GetComponent<RectTransform>(), 4, infoY, visibilityWidth, 44);
        Box(guestVisibility.rectTransform, 4, infoY, visibilityWidth, 44);
        float left = visibilityWidth + 12f, available = Mathf.Max(1f, width - left - 4f), players = available * .58f;
        Box(populationButton.GetComponent<RectTransform>(), left, infoY, players, 44);
        Box(botPopulation.rectTransform, left + players + 8f, infoY, Mathf.Max(1f, available - players - 8f), 44);
    }

    // Portrait sections have their own panels. In landscape they share the left card, except that the
    // footer gets its own panel back while the card fades out for a launch.
    private void SetSectionPlates()
    {
        foreach (RectTransform section in new[] { invitePanel, footer })
        {
            bool plate = portrait;
            section.GetComponent<Image>().enabled = plate;
            Transform chrome = section.Find("Chrome");
            if (chrome != null) chrome.gameObject.SetActive(plate);
        }
    }

    private void SetInviteIcon(string kind)
    {
        if (inviteIcon == kind) return;
        inviteIcon = kind;
        Transform old = inviteButton.transform.Find("Pictogram");
        if (old != null)
        {
            old.SetParent(null, false);
            Destroy(old.gameObject);
        }
        UITheme.AddCardIcon(inviteButton, kind, UITheme.AccentText, true);
    }

    private void OpenPlayers()
    {
        if (room == null || !room.Active || launching || MenuDialog.IsOpen || room.State.members.Length < 2) return;
        LobbySocialDialog.OpenPlayers(room);
    }

    private void LayoutPrimaryActions()
    {
        // The ready count and its bar sit right above the one main action: READY UP for a
        // guest, DEPLOY for the host (deploying readies the host).
        float width = footer.rect.width - 36;
        float y = portrait ? 128f : footer.rect.height - 82f;
        const float height = 64f;
        Box(status.rectTransform, 18, y - 48f, width, 34);
        Top(progressTrack, 18, y - 12f, 18, 5);
        Box(readyButton.GetComponent<RectTransform>(), 18, y, width, height);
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
        // The launch card (UpdateLaunchCard) takes the footer's place, cancel action included
        float footerAlpha = launching ? 0f : 1f;
        footerGroup.alpha = GameSettings.ReducedMotion ? footerAlpha : Mathf.MoveTowards(footerGroup.alpha, footerAlpha, Time.unscaledDeltaTime * 5f);
        footerGroup.interactable = footerGroup.blocksRaycasts = !launching;
        if (launchStartedAt >= 0f && !launching) launchStartedAt = -1f;
        UpdateLaunchCard();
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
        SetSectionPlates();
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
        Box(rowsRoot, 16, controls + 86, width, 168);
        if (stage != null) stage.SetAspect(width / height);
    }

    // Jump, crouch, fire and emote have game keys and controller buttons, so only touch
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
        page = LobbyShowcaseRules.WrapPage(page + delta, Mathf.Max(1, room.StageState.members.Length));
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
        launchCanCancel = state.countdown >= 0 && !room.IsHost && !state.forced && room.LocalReady && !state.deploying;
        bool cancelled = launching && state.countdown < 0 && !state.deploying;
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
            Box(customizeButton.GetComponent<RectTransform>(), 18, YouY, teams ? (footer.rect.width - 44) * .5f : footer.rect.width - 36, touchHeight);
        int preference = room.LocalTeamPreference;
        teamButtonText.text = "TEAM: " + (preference < 0 || preference > 1 ? "AUTO" : Manager.TeamNames[preference]);
        int registered = 0, ready = 0;
        int count = state.members.Length;
        // The hangar and its pages also show the fill bots (LobbyRoom.StageState); the counts are people only.
        var squad = room.StageState;
        int shown = squad.members.Length;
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
        int pages = LobbyShowcaseRules.PageCount(Mathf.Max(1, shown));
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
        if (stage != null) stage.Refresh(squad, first, room.Capacity);
        bool localVisible = false, localCrouched = false;
        for (int i = 0; i < count; i++)
        {
            if (state.members[i].registered) registered++;
            // The host has no ready toggle: deploying is its ready.
            if (state.members[i].ready || state.members[i].host) ready++;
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
        // A controller jumps on Y and crouches on X here (A and B are the menus' submit and back).
        var pad = UnityEngine.InputSystem.Gamepad.current;
        bool padHint = MenuNavigation.UsingGamepad && pad != null;
        stageHint.text = !localVisible ? "CONNECTING TO SQUAD" : touch ? "YOUR DRONE  /  DRAG TO AIM"
                                                                       : (padHint ? pad.buttonNorth.displayName.ToUpperInvariant() : Manager.KeyFor(GameInput.Jump)) + " JUMP  /  " +
                                                                         (padHint ? pad.buttonWest.displayName.ToUpperInvariant() : Manager.KeyFor(GameInput.Crouch)) + " CROUCH  /  " +
                                                                         Manager.KeyFor(GameInput.Fire) + " FIRE  /  " + Manager.KeyFor(GameInput.Emote) + " EMOTE (HOLD FOR ALL)";
        bool returnToDrone = !localVisible && room.LocalRegistered && count > 0;
        // Without the touch buttons the hint names the keys until the player has used one; on touch in
        // landscape the nameplate under the drone already marks it, so only the status copy shows.
        keyHintShown = localVisible && !touch;
        stageHint.gameObject.SetActive(!returnToDrone && (portrait || !localVisible || !touch) && !(keyHintShown && LobbyShowcase.PoseUsed));
        ownDroneButton.gameObject.SetActive(returnToDrone);
        ownDroneButton.interactable = !launching && returnToDrone;
        // Nameplates are the desktop roster. Avoid generating face thumbnails for hidden rows.
        if (portrait)
            for (int i = 0; i < rows.Length; i++)
            {
                Row row = rows[i];
                int index = first + i;
                bool occupied = index < shown;
                bool visible = i < LobbyPresentationRules.VisiblePads(LobbyShowcaseRules.SlotsOnPage(first, room.Capacity), Mathf.Max(0, shown - first));
                row.root.gameObject.SetActive(visible);
                if (!visible) continue;
                var member = occupied ? squad.members[index] : null;
                bool me = occupied && member.actor == room.LocalActor;
                row.plate.color = me ? UITheme.AccentTint : occupied ? UITheme.Surface
                                                                     : UITheme.Field;
                row.stripe.gameObject.SetActive(occupied);
                row.stripe.color = member != null && member.team >= 0 && member.team <= 1 ? Manager.TeamColors[member.team] : member != null && member.host ? UITheme.Reward
                                                                                                                          : me                              ? UITheme.Accent
                                                                                                                                                            : UITheme.Border;
                row.name.text = occupied ? member.name + (me ? " (YOU)" : "") : "OPEN SLOT";
                row.name.color = occupied ? UITheme.TextColor : UITheme.MutedText;
                row.details.text = occupied && member.registered ? (member.host ? "HOST · " : "") + "LV " + member.level +
                                                                       (member.team >= 0 && member.team <= 1 ? " · " + Manager.TeamNames[member.team] : " · " + Hats.Name(member.hat))
                                   : occupied ? "CONNECTING"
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
        population.text = count + "/" + botCapacity + "  PLAYERS";
        botPopulation.text = setup == null ? "—" : expectedBots == 0 ? "NO BOTS" : expectedBots + (expectedBots == 1 ? " BOT" : " BOTS");
        socialPreview.text = rulesChangedUntil > 0f ? (room.IsHost ? "MATCH RULES UPDATED" : "MATCH RULES UPDATED / READY UP AGAIN") : room.LatestSocial();
        chatButton.GetComponentInChildren<Text>().text = ChatButtonLabel();
        RefreshInlineChat();
        socialPreview.color = rulesChangedUntil > 0f || room.UnreadChat > 0 ? UITheme.AccentText : UITheme.MutedText;
        chatButton.interactable = room.Active && room.LocalRegistered && !state.deploying && state.countdown < 0;
        populationButton.interactable = room.Active && count > 1 && !state.deploying && state.countdown < 0;
        // Chat stays anchored at the top right in both layouts; roster refreshes never move it.
        string policy = state.unlisted ? "PRIVATE" : "PUBLIC";
        visibilityText.text = "PRIVATE";
        visibilitySwitch.color = state.unlisted ? UITheme.Accent : UITheme.Track;
        RectTransform knob = visibilityKnob.rectTransform;
        knob.anchorMin = knob.anchorMax = knob.pivot = new Vector2(state.unlisted ? 1f : 0f, .5f);
        knob.anchoredPosition = new Vector2(state.unlisted ? -3f : 3f, 0f);
        visibilityKnob.color = state.unlisted ? UITheme.AccentInk : UITheme.MutedText;
        guestVisibility.text = policy + " LOBBY";
        visibilityButton.gameObject.SetActive(room.IsHost);
        guestVisibility.gameObject.SetActive(!room.IsHost);
        visibilityButton.interactable = room.Active && room.CanManage;
        // The host by themself: the next step is inviting someone, not readying up
        bool alone = room.IsHost && count == 1 && registered == count && !launching && !state.deploying && !state.settingsPending
            && state.countdown < 0 && NetworkSession.RoomCode != null;
        UITheme.SetSelected(inviteButton, alone && !portrait);
        UITheme.SetSelected(shareButton, alone && portrait);
        status.text = state.deploying ? "DEPLOYING SQUAD" : state.settingsPending ? "SYNCHRONIZING MATCH SETTINGS"
                                                        : state.countdown >= 0    ? "DEPLOYING IN " + state.countdown
                                                        : count == 0              ? "CONNECTING TO THE LOBBY"
                                                        : registered < count      ? "WAITING FOR PLAYERS TO CONNECT"
                                                        : alone                   ? "SHARE THE CODE TO INVITE FRIENDS"
                                                        : ready == count          ? "ALL PLAYERS READY"
                                                                                  : ready + " / " + count + " READY";
        if (!state.deploying && !state.settingsPending && state.countdown < 0)
        {
            if (!string.IsNullOrEmpty(state.settingsNotice))
                status.text = state.settingsNotice;
            else if (rulesChangedUntil > 0f && !socialPreview.gameObject.activeSelf)
                status.text = room.IsHost ? "RULES UPDATED / SQUAD READIES AGAIN" : "RULES UPDATED / READY AGAIN";
        }
        status.color = launching ? UITheme.AccentText : !alone && count > 0 && ready == count && string.IsNullOrEmpty(state.settingsNotice) ? UITheme.Success
                                                                                                                                  : UITheme.TextColor;
        progressFill.rectTransform.anchorMax = new Vector2(count > 0 && !alone ? (float)ready / count : 0, 1);
        progressFill.rectTransform.offsetMin = progressFill.rectTransform.offsetMax = Vector2.zero;
        bool localRegistered = false;
        foreach (var member in state.members)
            if (member.actor == room.LocalActor) localRegistered = member.registered;
        // Guests get one on/off ready toggle (accent READY UP, green READY with a check); the host
        // gets DEPLOY instead, which readies it as it starts the countdown.
        bool guestCanUnready = launchCanCancel;
        readyButton.gameObject.SetActive(!room.IsHost && (!launching || guestCanUnready));
        readyButton.interactable = room.Active && localRegistered && (!launching || guestCanUnready) && !state.settingsPending;
        bool readyOn = room.LocalReady && !guestCanUnready;
        readyLabel.text = guestCanUnready ? "UNREADY / CANCEL" : readyOn ? "READY" : "READY UP";
        readyLabel.resizeTextForBestFit = true;
        readyLabel.resizeTextMinSize = 14;
        readyLabel.resizeTextMaxSize = 22;
        if (!readyStyled || readyStyledOn != readyOn)
        {
            UITheme.StyleButtonBackground(readyButton, UITheme.ButtonStyle.Primary);
            if (readyOn)
            {
                ColorBlock colors = readyButton.colors;
                colors.normalColor = UITheme.Success;
                colors.selectedColor = UITheme.Success;
                colors.highlightedColor = Color.Lerp(UITheme.Success, Color.white, .18f);
                colors.pressedColor = Color.Lerp(UITheme.Success, Color.black, .18f);
                readyButton.colors = colors;
            }
            readyLabel.color = UITheme.AccentInk;
            if (readyCheck != null) readyCheck.gameObject.SetActive(readyOn);
            readyStyled = true;
            readyStyledOn = readyOn;
        }
        startButton.gameObject.SetActive(room.IsHost);
        LayoutPrimaryActions();
        startButton.interactable = room.Active && !state.deploying && (state.countdown >= 0 || room.CanDeploy(true));
        startLabel.text = state.countdown >= 0 ? "CANCEL START" : "START MATCH";
        MenuNavigation.Home = room.IsHost ? startButton : readyButton.gameObject.activeSelf ? readyButton
                                                                                            : null;
        if (cancelled && MenuNavigation.UsingGamepad && MenuNavigation.Home != null)
            MenuNavigation.Focus(MenuNavigation.Home);
        if (launching && launchCancel != null && launchCancel.gameObject.activeInHierarchy)
        {
            MenuNavigation.Home = launchCancel;
            if (MenuNavigation.UsingGamepad) MenuNavigation.Focus(launchCancel);
        }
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
        if (MenuNavigation.Home == readyButton || MenuNavigation.Home == startButton || (launchCancel != null && MenuNavigation.Home == launchCancel)) MenuNavigation.Home = null;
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
