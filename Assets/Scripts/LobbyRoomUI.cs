using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Responsive social-room UI. All controls are local presentation of the authoritative roster.
// Cosmetics are small cached face portraits; the full animated 3D stage can replace the roster
// cards without changing the room protocol. One canvas, one QR texture, pooled roster labels.
public sealed class LobbyRoomUI : MonoBehaviour
{
    private LobbyRoom room;
    private RectTransform safe, shell, header, rosterPanel, invitePanel, footer;
    private RectTransform rowsRoot, inviteQrFrame, mapArt, stageFrame;
    private LobbyShowcase stage;
    private Text pageLabel, stageHint;
    private Button prevPage, nextPage, jumpButton, crouchButton, fireButton, cheerButton, chatButton, playersButton;
    private Text socialPreview;
    private int page;
    private bool choseInitialPage;
    private Image mapImage, progressFill;
    private Text title, subtitle, population, status, readyLabel, startLabel, codeLabel, privacy, mapLabel, settingsLabel, scanHint;
    private Button readyButton, startButton, inviteButton, leaveButton, setupButton, customizeButton, teamButton;
    private Text setupButtonText, teamButtonText;
    private Texture2D qr;
    private bool portrait;
    private float lastWidth, lastHeight;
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
        // A camera clears the frame behind the overlay without loading a gameplay scene or geometry.
        var cameraGo = new GameObject("Lobby Camera", typeof(Camera));
        cameraGo.transform.SetParent(transform, false);
        var camera = cameraGo.GetComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(.025f, .045f, .075f);
        camera.cullingMask = 0;
        camera.tag = "MainCamera";
        if (EventSystem.current == null)
        {
            var events = new GameObject("Lobby EventSystem", typeof(EventSystem));
            events.transform.SetParent(transform, false);
        }
        var root = new GameObject("Lobby Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        root.transform.SetParent(transform, false);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(MenuRules.ReferenceWidth, MenuRules.ReferenceHeight);
        scaler.matchWidthOrHeight = 1f;
        UITheme.ScaleForPhone(scaler);

        Image backdrop = UITheme.NewImage("Backdrop", root.transform, new Color(.035f, .060f, .095f, 1f), 0);
        UITheme.Stretch(backdrop.rectTransform);
        backdrop.raycastTarget = false;
        safe = UITheme.NewSafeArea(root.transform);
        shell = UITheme.NewRect("Lobby layout", safe);
        shell.anchorMin = shell.anchorMax = shell.pivot = new Vector2(.5f, .5f);

        header = UITheme.NewRect("Heading", shell);
        title = Label(header, "ASSEMBLE YOUR SQUAD", 42, UITheme.TextColor, UITheme.FontRole.Display);
        subtitle = Label(header, "CAPSHOTS  /  MULTIPLAYER LOBBY", 19, UITheme.AccentText, UITheme.FontRole.Data);
        population = Label(header, "CONNECTING", 20, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleRight);

        rosterPanel = Panel("Squad", shell);
        var rosterHeading = Label(rosterPanel, "SQUAD HANGAR", 27, UITheme.TextColor, UITheme.FontRole.Display);
        Top(rosterHeading.rectTransform, 18, 16, 18, 38);
        stageFrame = UITheme.NewRect("Drone showcase", rosterPanel);
        var raw = new GameObject("Live squad stage", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        raw.transform.SetParent(stageFrame, false);
        UITheme.Stretch(raw.rectTransform);
        raw.raycastTarget = false;
        stage = gameObject.AddComponent<LobbyShowcase>();
        stage.Build(room, raw, stageFrame);
        stageHint = Label(rosterPanel, "LOCAL DRONE / AIM WITH MOUSE OR RIGHT STICK", 15, UITheme.MutedText, UITheme.FontRole.Data);
        prevPage = UITheme.NewButton(rosterPanel, "<", UITheme.ButtonStyle.Secondary, () => ChangePage(-1), 21, 34);
        nextPage = UITheme.NewButton(rosterPanel, ">", UITheme.ButtonStyle.Secondary, () => ChangePage(1), 21, 34);
        pageLabel = Label(rosterPanel, "", 17, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        jumpButton = UITheme.NewButton(rosterPanel, "JUMP", UITheme.ButtonStyle.Secondary, () => room.RequestPose(LobbyShowcaseRules.Jump), 18, 40);
        crouchButton = UITheme.NewButton(rosterPanel, "CROUCH", UITheme.ButtonStyle.Secondary, () => room.RequestPose(LobbyShowcaseRules.Crouch), 18, 40);
        fireButton = UITheme.NewButton(rosterPanel, "FIRE", UITheme.ButtonStyle.Secondary, () => room.RequestPose(LobbyShowcaseRules.Fire), 18, 40);
        cheerButton = UITheme.NewButton(rosterPanel, "CHEER", UITheme.ButtonStyle.Secondary, () => room.RequestPose(LobbyShowcaseRules.Cheer), 18, 40);
        rowsRoot = UITheme.NewRect("Roster rows", rosterPanel);
        for (int i = 0; i < rows.Length; i++) rows[i] = MakeRow();

        invitePanel = Panel("Match and invitations", shell);
        mapArt = UITheme.NewRect("Map preview", invitePanel);
        mapImage = UITheme.NewImage("Map", mapArt, Color.white, 0);
        UITheme.Stretch(mapImage.rectTransform);
        mapImage.preserveAspect = true;
        mapImage.raycastTarget = false;
        mapLabel = Label(invitePanel, "", 28, UITheme.TextColor, UITheme.FontRole.Display);
        settingsLabel = Label(invitePanel, "", 17, UITheme.MutedText, UITheme.FontRole.Body);
        codeLabel = Label(invitePanel, NetworkSession.RoomCode ?? "----", 38, UITheme.AccentText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        privacy = Label(invitePanel, "", 16, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        inviteQrFrame = UITheme.NewRect("QR frame", invitePanel);
        scanHint = Label(invitePanel, "SCAN TO JOIN", 15, UITheme.MutedText, UITheme.FontRole.Data, TextAnchor.MiddleCenter);
        string code = NetworkSession.RoomCode;
        if (code != null)
        {
            qr = RoomInviteDialog.CreateTexture(Browser.InviteLink(code));
            if (qr != null)
            {
                var image = new GameObject("Scan to join", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
                image.transform.SetParent(inviteQrFrame, false);
                UITheme.Stretch(image.rectTransform);
                image.texture = qr;
                image.raycastTarget = false;
            }
        }
        scanHint.text = qr != null ? "SCAN TO JOIN" : "SHARE THE ROOM CODE";
        inviteButton = UITheme.NewButton(invitePanel, "INVITE PLAYERS / QR", UITheme.ButtonStyle.Secondary, () =>
        {
            if (room.Active && !room.State.deploying) RoomInviteDialog.Open(NetworkSession.RoomCode);
        }, 20, 54);

        setupButton = UITheme.NewButton(invitePanel, "MATCH SETTINGS", UITheme.ButtonStyle.Secondary, () => LobbySetupDialog.Open(room), 18, 42);
        setupButtonText = setupButton.GetComponentInChildren<Text>();
        customizeButton = UITheme.NewButton(rosterPanel, "CUSTOMIZE", UITheme.ButtonStyle.Secondary, () => LobbyCosmeticsDialog.Open(room), 18, 42);
        teamButton = UITheme.NewButton(rosterPanel, "TEAM: AUTO", UITheme.ButtonStyle.Secondary, () => LobbySetupDialog.OpenTeams(room), 18, 42);
        teamButtonText = teamButton.GetComponentInChildren<Text>();

        footer = Panel("Readiness", shell);
        status = Label(footer, "WAITING FOR CONNECTION", 21, UITheme.TextColor, UITheme.FontRole.Data);
        Image progress = UITheme.NewImage("Progress", footer, UITheme.Track, 3);
        progressFill = UITheme.NewImage("Ready progress", progress.transform, UITheme.Success, 3);
        UITheme.Stretch(progressFill.rectTransform);
        Top(progress.rectTransform, 18, 50, 18, 5);
        readyButton = UITheme.NewButton(footer, "READY UP", UITheme.ButtonStyle.Secondary, room.ToggleReady, 22, 58);
        readyLabel = readyButton.GetComponentInChildren<Text>();
        startButton = UITheme.NewButton(footer, "DEPLOY", UITheme.ButtonStyle.Primary, () =>
        {
            if (room.State.countdown >= 0) room.CancelCountdown();
            else room.RequestStart();
        }, 22, 58);
        startLabel = startButton.GetComponentInChildren<Text>();
        leaveButton = UITheme.NewButton(footer, "LEAVE", UITheme.ButtonStyle.Secondary, () =>
        {
            if (!MenuDialog.IsOpen)
                MenuDialog.Open(room.IsHost ? "Leave as host?" : "Leave lobby?", room.IsHost ? "The remaining squad will attempt to migrate to a new host." : "You will return to the main menu.", "LEAVE", UITheme.ButtonStyle.Danger, NetworkSession.Leave, "STAY");
        }, 20, 58);

        socialPreview = Label(footer, "SQUAD COMMS / SAY HELLO", 18, UITheme.MutedText, UITheme.FontRole.Body);
        chatButton = UITheme.NewButton(footer, "CHAT", UITheme.ButtonStyle.Secondary, () => LobbySocialDialog.OpenChat(room), 18, 40);
        playersButton = UITheme.NewButton(footer, "PLAYERS", UITheme.ButtonStyle.Secondary, () => LobbySocialDialog.OpenPlayers(room), 18, 40);
        FillMap();
        Layout(true);
        Refresh();
        MenuNavigation.Home = readyButton;
        MenuNavigation.Focus(inviteButton);
    }

    private RectTransform Panel(string name, Transform parent)
    {
        Image plate = UITheme.NewImage(name, parent, UITheme.Panel, UITheme.PanelRadius);
        UITheme.PanelChrome(plate, false);
        return plate.rectTransform;
    }

    private static Text Label(Transform parent, string value, int size, Color color, UITheme.FontRole role, TextAnchor anchor = TextAnchor.MiddleLeft)
    {
        Text text = UITheme.NewText("Label", parent, size, color, anchor);
        UITheme.SetFont(text, role);
        text.text = value;
        text.supportRichText = false;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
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
        row.name = Label(row.root, "", 21, UITheme.TextColor, UITheme.FontRole.Body);
        row.details = Label(row.root, "", 15, UITheme.MutedText, UITheme.FontRole.Data);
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
        title.text = setup.coop ? "ASSEMBLE YOUR SURVIVORS" : "ASSEMBLE YOUR SQUAD";
        int scene = setup.SceneIndex;
        if (scene != shownMapScene)
        {
            shownMapScene = scene;
            mapImage.sprite = scene >= 0 ? UITheme.MapThumbnail(scene) : null;
        }
        mapImage.enabled = mapImage.sprite != null;
        settingsLabel.text = setup.Summary;
    }

    private void LateUpdate()
    {
        if (safe == null) return;
        if (Mathf.Abs(lastWidth - safe.rect.width) > 1 || Mathf.Abs(lastHeight - safe.rect.height) > 1) Layout(false);
    }

    private void Layout(bool first)
    {
        lastWidth = safe.rect.width;
        lastHeight = safe.rect.height;
        portrait = lastWidth < lastHeight * .95f;
        float w = portrait ? 660 : 1240;
        float h = portrait ? 1210 : 850;
        shell.sizeDelta = new Vector2(w, h);
        float fit = Mathf.Max(.01f, MenuRules.FitScale(w, h, Mathf.Max(1, lastWidth - 28), Mathf.Max(1, lastHeight - 28)));
        shell.localScale = new Vector3(fit, fit, 1);
        Box(header, 0, 0, w, 90);
        Box(subtitle.rectTransform, 4, 0, w - 242, 26);
        Box(title.rectTransform, 4, 27, w - (portrait ? 8 : 260), 57);
        Box(population.rectTransform, w - 235, 0, 230, 26);
        if (portrait)
        {
            Box(rosterPanel, 0, 98, w, 518);
            Box(invitePanel, 0, 628, w, 330);
            Box(footer, 0, 970, w, 226);
            Box(mapArt, 18, 18, 250, 130);
            Box(mapLabel.rectTransform, 18, 151, 300, 40);
            Box(settingsLabel.rectTransform, 18, 192, 300, 64);
            Box(inviteQrFrame, 432, 12, 172, 172);
            Box(scanHint.rectTransform, 350, 185, 294, 20);
            Box(codeLabel.rectTransform, 350, 204, 294, 42);
            Box(privacy.rectTransform, 350, 246, 294, 27);
            Box(inviteButton.GetComponent<RectTransform>(), 18, 274, (w - 46) / 2, 45);
            Box(setupButton.GetComponent<RectTransform>(), 28 + (w - 46) / 2, 274, (w - 46) / 2, 45);
            LayoutStage(w - 32);
        }
        else
        {
            Box(rosterPanel, 0, 98, 808, 530);
            Box(invitePanel, 824, 98, 416, 530);
            Box(footer, 0, 642, w, 198);
            Box(mapArt, 18, 14, 380, 142);
            Box(mapLabel.rectTransform, 18, 160, 380, 36);
            Box(settingsLabel.rectTransform, 18, 198, 380, 38);
            Box(inviteQrFrame, 123, 236, 170, 170);
            Box(scanHint.rectTransform, 18, 406, 380, 20);
            Box(codeLabel.rectTransform, 18, 425, 380, 39);
            Box(privacy.rectTransform, 18, 464, 380, 20);
            Box(inviteButton.GetComponent<RectTransform>(), 18, 484, 185, 38);
            Box(setupButton.GetComponent<RectTransform>(), 213, 484, 185, 38);
            LayoutStage(776);
        }
        Top(status.rectTransform, 18, 12, 18, 34);
        float buttonW = room.IsHost ? (w - 56) / 3f : (w - 46) / 2f;
        Box(readyButton.GetComponent<RectTransform>(), 18, 70, buttonW, 62);
        Box(startButton.GetComponent<RectTransform>(), 28 + buttonW, 70, buttonW, 62);
        Box(leaveButton.GetComponent<RectTransform>(), room.IsHost ? 38 + buttonW * 2 : 28 + buttonW, 70, buttonW, 62);
        float socialW = portrait ? 126 : 158;
        Box(socialPreview.rectTransform, 18, 144, w - 56 - socialW * 2, 42);
        Box(chatButton.GetComponent<RectTransform>(), w - 28 - 2 * socialW, 144, socialW, 42);
        Box(playersButton.GetComponent<RectTransform>(), w - 18 - socialW, 144, socialW, 42);
        float rowW = ((portrait ? w - 32 : 776) - 8) * .5f;
        for (int i = 0; i < rows.Length; i++)
        {
            Row row = rows[i];
            float rowH = 52;
            Box(row.root, (i % 2) * (rowW + 8), (i / 2) * 55, rowW, rowH);
            Box(row.stripe.rectTransform, 0, 5, 4, 42);
            Box(row.face.rectTransform, 6, 5, 52, 42);
            Box(row.name.rectTransform, 63, 3, rowW - 143, 26);
            Box(row.details.rectTransform, 63, 28, rowW - 143, 20);
            Box(row.state.rectTransform, rowW - 77, 2, 70, 48);
        }
        if (!first) Refresh();
    }

    private void LayoutStage(float width)
    {
        Box(stageFrame, 16, 60, width, 218);
        Box(stageHint.rectTransform, 16, 281, width, 22);
        Box(prevPage.GetComponent<RectTransform>(), width - 113, 15, 38, 36);
        Box(pageLabel.rectTransform, width - 72, 15, 60, 36);
        Box(nextPage.GetComponent<RectTransform>(), width - 9, 15, 38, 36);
        float quarter = (width - 18) / 4;
        Box(jumpButton.GetComponent<RectTransform>(), 16, 306, quarter, 38);
        Box(crouchButton.GetComponent<RectTransform>(), 22 + quarter, 306, quarter, 38);
        Box(fireButton.GetComponent<RectTransform>(), 28 + 2 * quarter, 306, quarter, 38);
        Box(cheerButton.GetComponent<RectTransform>(), 34 + 3 * quarter, 306, quarter, 38);
        float half = (width - 8) / 2;
        Box(customizeButton.GetComponent<RectTransform>(), 16, 350, half, 38);
        Box(teamButton.GetComponent<RectTransform>(), 24 + half, 350, half, 38);
        Box(rowsRoot, 16, 397, width, 114);
        if (stage != null) stage.SetAspect(width / 218f);
    }

    private void ChangePage(int delta)
    {
        page = LobbyShowcaseRules.WrapPage(page + delta, room.Capacity);
        choseInitialPage = true;
        Refresh();
    }

    public void Refresh()
    {
        if (room == null || title == null) return;
        var state = room.State;
        FillMap();
        bool teams = room.Setup != null && LobbySetupRules.IsTeamMode(room.Setup.mode);
        setupButtonText.text = room.IsHost ? "EDIT SETTINGS" : "MATCH RULES";
        setupButton.interactable = room.Active && !state.deploying && state.countdown < 0 && !state.settingsPending;
        customizeButton.interactable = room.CanEditPersonal;
        teamButton.gameObject.SetActive(teams);
        teamButton.interactable = room.CanEditPersonal && teams;
        float controlsWidth = (portrait ? 660 : 808) - 32;
        Box(customizeButton.GetComponent<RectTransform>(), 16, 350, teams ? (controlsWidth - 8) / 2 : controlsWidth, 38);
        int preference = room.LocalTeamPreference;
        teamButtonText.text = "TEAM: " + (preference < 0 || preference > 1 ? "AUTO" : Manager.TeamNames[preference]);
        int registered = 0, ready = 0;
        int count = state.members.Length;
        if (!choseInitialPage)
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
        int pages = LobbyShowcaseRules.PageCount(room.Capacity);
        pageLabel.text = (page + 1) + " / " + pages;
        prevPage.interactable = nextPage.interactable = pages > 1;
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
        var crouchText = crouchButton.GetComponentInChildren<Text>();
        if (crouchText != null) crouchText.text = localCrouched ? "STAND UP" : "CROUCH";
        stageHint.text = localVisible ? "YOUR DRONE / AIM WITH MOUSE OR RIGHT STICK" : "VIEWING SQUAD / SWITCH PAGE TO PLAY";
        for (int i = 0; i < rows.Length; i++)
        {
            Row row = rows[i];
            int index = first + i;
            bool occupied = index < count;
            bool visible = i < LobbyShowcaseRules.PageSize && (occupied || index < room.Capacity);
            row.root.gameObject.SetActive(visible);
            if (!visible) continue;
            var member = occupied ? state.members[index] : null;
            bool me = occupied && member.actor == room.LocalActor;
            row.plate.color = me ? UITheme.AccentTint : occupied ? UITheme.Surface : UITheme.Field;
            row.stripe.gameObject.SetActive(occupied);
            row.stripe.color = member != null && member.team >= 0 && member.team <= 1 ? Manager.TeamColors[member.team] :
                member != null && member.host ? UITheme.Reward : me ? UITheme.Accent : UITheme.Border;
            row.name.text = occupied ? member.name + (me ? " (YOU)" : "") : "OPEN SLOT";
            row.name.color = occupied ? UITheme.TextColor : UITheme.MutedText;
            row.details.text = occupied && member.registered ? (member.host ? "HOST / " : "") + "LV " + member.level +
                (member.team >= 0 && member.team <= 1 ? " / " + Manager.TeamNames[member.team] : " / " + Hats.Name(member.hat)) : occupied ? "JOINING ROOM" : "INVITE A FRIEND";
            row.state.text = occupied ? member.ready ? "READY" : member.registered ? "WAITING" : "JOINING" : "";
            row.state.color = occupied && member.ready ? UITheme.Success : UITheme.MutedText;
            row.face.enabled = occupied && member.registered;
            if (occupied && member.registered && row.lastFace != member.face)
            {
                row.lastFace = member.face;
                row.face.sprite = CosmeticIcons.Face(member.face);
            }

        }
        population.text = count + " / " + room.Capacity + " PLAYERS";
        socialPreview.text = room.LatestSocial();
        chatButton.interactable = room.Active && room.LocalRegistered && !state.deploying && state.countdown < 0;
        playersButton.interactable = room.Active && count > 1 && !state.deploying && state.countdown < 0;
        privacy.text = state.unlisted ? "UNLISTED / JOIN BY CODE" : "PUBLIC / DISCOVERABLE";
        status.text = state.deploying ? "DEPLOYING SQUAD" : state.settingsPending ? "SYNCHRONIZING MATCH SETTINGS" : state.countdown >= 0 ? "DEPLOYING IN " + state.countdown :
            count == 0 ? "CONNECTING TO THE LOBBY" : registered < count ? "WAITING FOR PLAYERS TO CONNECT" :
            ready == count ? "EVERYONE IS READY / HOST CAN DEPLOY" : ready + " / " + count + " READY";
        if (!state.deploying && !state.settingsPending && state.countdown < 0 && !string.IsNullOrEmpty(state.settingsNotice))
            status.text = state.settingsNotice;
        status.color = count > 0 && ready == count && string.IsNullOrEmpty(state.settingsNotice) ? UITheme.Success : UITheme.TextColor;
        progressFill.rectTransform.anchorMax = new Vector2(count > 0 ? (float)ready / count : 0, 1);
        progressFill.rectTransform.offsetMin = progressFill.rectTransform.offsetMax = Vector2.zero;
        bool localRegistered = false;
        foreach (var member in state.members) if (member.actor == room.LocalActor) localRegistered = member.registered;
        readyButton.interactable = room.Active && localRegistered && !state.deploying && !state.settingsPending;
        readyLabel.text = room.LocalReady ? "CANCEL READY" : "READY UP";
        startButton.gameObject.SetActive(room.IsHost);
        startButton.interactable = room.Active && !state.deploying && (state.countdown >= 0 || room.CanDeploy(true));
        startLabel.text = state.countdown >= 0 ? "CANCEL START" : "DEPLOY";
        inviteButton.interactable = room.Active && !state.deploying && NetworkSession.RoomCode != null;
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
        if (MenuNavigation.Home == readyButton) MenuNavigation.Home = null;
        if (qr != null) Destroy(qr);
    }
}
