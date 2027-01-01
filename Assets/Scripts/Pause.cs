using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// The in-match menu (the Pause prefab in each map scene). Only an offline match (practice or solo
// Outbreak) stands still behind it (HoldOfflineMatch); any other carries on, dimmed: a button card on the left (RESUME, Settings and Customize
// (SettingsMenu adds them), PLAYERS online (mute, and the host's remove), LEAVE MATCH, the room code with an invite link, and in a lobby READY UP and
// the host's START MATCH NOW), a CURRENT MATCH summary card on the right and an input hint. Both
// cards fit together inside the safe area, including shorter windows and range options. Leaving
// asks first (MenuDialog). Styled by UITheme.StylePause; opened with Esc / Start by Player while alive
// and by this script while dead or on the end screens. Local only: Ready goes to the host by RPC
// (Manager.ToggleReady); Start is only shown to the host and runs there (Manager.ForceStart).
public class Pause : MonoBehaviour
{
    public static bool paused = false;
    private bool resumeAfterDialog;
    private bool disconnecting = false;
    private Manager manager;
    // Browser builds: whether the browser had the mouse locked last frame (see Update)
    private bool wasPointerLocked;
    // The frame it last opened or closed: Player and Update both listen for Esc, and in the frame
    // the player dies both might hear the same press
    private int toggledFrame = -1;

    private void Awake()
    {
        // "paused" is static, so it would otherwise still be true after quitting a match from the pause menu
        paused = false;
    }

    private void Start()
    {
        // Restyle before the settings panel is built, since it copies the pause menu's controls
        UITheme.StylePause(transform);
        // Adds the Settings button and panel to this pause menu
        SettingsMenu.Create(this);
        ShowRoomCode();
        AddLobbyButtons();
        BuildSummary();

        // The pause menu lives in the match scene, so this covers exactly the time spent in a match
        Browser.SetLeaveWarning(true);
    }

    // While the local player is alive, Player opens and closes this menu (and watches the browser's
    // mouse lock). While dead (the death camera, spectating, the map view) there's no Player, so
    // the menu listens here instead. It works on the end screens too (awards, results and the vote),
    // so anyone can leave there without waiting for them to finish.
    private void Update()
    {
        HoldOfflineMatch(paused && !resumeAfterDialog && CanHoldMatch);
        // Keep the closing press out of gameplay, including Escape on WebGL.
        if (resumeAfterDialog)
        {
            if (MenuDialog.IsOpen) return;
            resumeAfterDialog = false;
            toggledFrame = Time.frameCount;
            paused = false;
            wasPointerLocked = Browser.IsPointerLocked;
            ApplyCursor();
            return;
        }
        if (paused)
        {
            RefreshLobbyButtons();
            RefreshRangeButtons();
            RefreshSummary(false);
            RefreshPauseNote();
        }

        // A controller's B resumes, unless it's closing an option list or the Settings or Customize
        // panel (which take it themselves, whichever runs first this frame)
        if (paused && toggledFrame != Time.frameCount && !OptionPicker.Showing && !MenuDialog.IsOpen && !PanelOpen() && MenuNavigation.TakeBack())
        {
            TogglePause();
            return;
        }

        bool pointerLocked = Browser.IsPointerLocked;
        bool lockLost = wasPointerLocked && !pointerLocked;
        wasPointerLocked = pointerLocked;

        if (Player.Local != null || disconnecting) return;
        if (manager == null) manager = FindAnyObjectByType<Manager>();
        bool ended = MatchEnded;

        // On the end screens the mouse is free, so in a browser Escape reaches the game too
        bool pressed = ended
            ? !GameInput.IsRebinding && !ChatUI.IsTyping && ChatUI.ClosedFrame != Time.frameCount && !GamepadKeyboard.Showing && GameInput.PauseMenu.WasPressedThisFrame()
            : GameInput.PausePressed;
        if (pressed)
        {
            TogglePause();
            return;
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        // The browser let go of the mouse (Escape, or another tab): pause, as Player does while alive.
        // Not on the end screens, which free the mouse themselves.
        if (!ended && lockLost && !paused && !TouchControls.UsingTouch) TogglePause();
#endif
    }

    private bool PanelOpen()
    {
        foreach (MenuPanel panel in GetComponents<MenuPanel>())
        {
            if (panel.IsOpen) return true;
        }
        return false;
    }

    private bool MatchEnded => manager != null && (manager.Ending || manager.MatchOver);

    private void LateUpdate()
    {
        if (!paused || PanelOpen() || summaryCard == null) return;
        RectTransform anchor = (RectTransform)transform.GetChild(0);
        RectTransform buttons = anchor.Find("Buttons") as RectTransform;
        if (buttons == null) return;

        bool compact = UITheme.IsPhone || TouchControls.Enabled;
        float buttonWidth = compact ? 548f : 360f;
        float height = compact ? LayoutMobilePauseButtons(buttons, buttonWidth) : UnityEngine.UI.LayoutUtility.GetPreferredHeight(buttons);
        buttons.sizeDelta = new Vector2(buttonWidth, height);
        float tallest = Mathf.Max(height, summaryCard.rect.height);
        Canvas canvas = anchor.GetComponentInParent<Canvas>().rootCanvas;
        Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Rect safe = Screen.safeArea;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(anchor, safe.center, camera, out Vector2 centre)) return;
        float gap = compact ? 24f : 48f;
        float totalWidth = buttonWidth + gap + summaryCard.rect.width;
        float fit = Mathf.Clamp(Mathf.Min((safe.width - (compact ? 32f : 64f)) / (totalWidth * anchor.lossyScale.x),
            (safe.height - (compact ? 32f : 128f)) / (tallest * anchor.lossyScale.y)), 0.01f, 1f);
        buttons.localScale = summaryCard.localScale = new Vector3(fit, fit, 1f);
        buttons.anchoredPosition = centre + new Vector2(-(summaryCard.rect.width + gap) * 0.5f * fit, 0f);
        summaryCard.anchoredPosition = centre + new Vector2((buttonWidth + gap) * 0.5f * fit, 0f);
    }

    // Keep the actual scene button objects (settings and range code look them up by name).
    // Only layout changes on mobile; resume/leave and non-button rows span both columns.
    private static float LayoutMobilePauseButtons(RectTransform buttons, float width)
    {
        var layout = buttons.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
        if (layout != null) layout.enabled = false;
        const float pad = 16f, gap = 8f, rowHeight = 56f;
        float full = width - pad * 2f;
        float half = (full - gap) * 0.5f;
        float y = pad;
        int column = 0;
        foreach (RectTransform child in buttons)
        {
            if (!child.gameObject.activeSelf) continue;
            var button = child.GetComponent<UnityEngine.UI.Button>();
            bool wide = button == null || child.name == "Button (1)" || child.name == "Button" ||
                child.name == "Unlock Door" || child.name == "Invite";
            if (wide && column != 0) { y += rowHeight + gap; column = 0; }
            float h = button != null ? rowHeight : child.name == "Logo" ? 70f : 28f;
            UITheme.Place(child, new Vector2(0f, 1f),
                new Vector2(pad + (wide ? 0f : column * (half + gap)), -y),
                new Vector2(wide ? full : half, h));
            if (button != null)
            {
                var label = button.GetComponentInChildren<UnityEngine.UI.Text>(true);
                if (label != null)
                {
                    label.resizeTextForBestFit = true;
                    label.resizeTextMinSize = 14;
                    label.resizeTextMaxSize = 20;
                }
            }
            if (wide || column == 1) { y += h + gap; column = 0; }
            else column = 1;
        }
        if (column != 0) y += rowHeight + gap;
        return y + pad - gap;
    }

    private void OnDestroy()
    {
        Browser.SetLeaveWarning(false);
        HoldOfflineMatch(false);
    }

    // An offline match, solo Outbreak included, stands still while this menu is open during play. Everything
    // else goes on: online matches, warmup, the end screens and the range, whose menu buttons act on the game.
    // So does Outbreak's Workshop, opened from here or not: the host's ticks carry out what is bought there.
    private bool CanHoldMatch => manager != null && manager.Object != null && manager.Object.IsValid && !disconnecting
        && NetworkSession.IsPractice(manager.Runner) && !manager.InRange && !manager.WorkshopBusy && manager.InPlay;
    private bool holding;
    private Fusion.NetworkRunner heldRunner;

    private void HoldOfflineMatch(bool hold)
    {
        if (hold == holding) return;
        holding = hold;
        if (hold) heldRunner = manager.Runner;
        if (heldRunner != null && heldRunner.IsRunning) heldRunner.SinglePlayerPause(hold);
        if (!hold) heldRunner = null;
    }

    private void RefreshPauseNote()
    {
        if (pauseNote == null)
        {
            foreach (UnityEngine.UI.Text text in GetComponentsInChildren<UnityEngine.UI.Text>(true))
                if (text.name == "Pause Note") { pauseNote = text; break; }
            if (pauseNote == null) return;
        }
        bool offline = manager != null && NetworkSession.IsPractice(manager.Runner);
        pauseNote.text = CanHoldMatch ? "THE MATCH IS PAUSED" : offline ? "PLAYING OFFLINE" : "THE ONLINE MATCH CONTINUES";
    }
    private UnityEngine.UI.Text pauseNote;

    // The match's room code under the pause menu's title, so it can be read out to friends. It's a
    // row of the menu's button column (laid out by its layout group), so it sits between the title
    // and the buttons whatever the screen's shape, and hides with them when Settings or Customize opens.
    private void ShowRoomCode()
    {
        string code = NetworkSession.RoomCode;
        if (code == null || transform.childCount == 0) return;
        Transform panel = transform.GetChild(0);
        Transform buttons = panel.Find("Buttons");
        Transform logo = buttons != null ? buttons.Find("Logo") : null;
        UnityEngine.UI.Text text = UITheme.NewText("Room Code", buttons != null ? buttons : panel, UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.MiddleLeft);
        text.rectTransform.sizeDelta = new Vector2(312f, 28f);
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        if (logo != null) text.transform.SetSiblingIndex(logo.GetSiblingIndex() + 1);
        else UITheme.Place(text.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -48f), new Vector2(800f, 32f));
        text.supportRichText = true;
        text.text = $"<color={UITheme.Hex(UITheme.MutedText)}>ROOM CODE</color>   {code}";
        AddInviteButton(buttons, text.transform.GetSiblingIndex() + 1, code);
    }

    // Under the room code: copies a link that opens the browser version straight into this match
    private void AddInviteButton(Transform buttons, int index, string code)
    {
        UnityEngine.UI.Text label;
        UnityEngine.UI.Button button = CopyMenuButton(buttons, "Invite", index, out label);
        if (button == null) return;
        ((RectTransform)button.transform).sizeDelta = new Vector2(312f, 40f);
        label.text = "INVITE PLAYERS / QR";
        button.onClick.AddListener(() => RoomInviteDialog.Open(code));
    }

    // A secondary button in the menu's column, made from Resume (without Resume's own action)
    private UnityEngine.UI.Button CopyMenuButton(Transform buttons, string name, int index, out UnityEngine.UI.Text label)
    {
        label = null;
        Transform resume = buttons != null ? buttons.Find("Button (1)") : null;
        if (resume == null) return null;
        GameObject copy = Instantiate(resume.gameObject, buttons);
        copy.name = name;
        copy.transform.SetSiblingIndex(index);
        UnityEngine.UI.Button button = copy.GetComponent<UnityEngine.UI.Button>();
        label = copy.GetComponentInChildren<UnityEngine.UI.Text>(true);
        if (button == null || label == null) { Destroy(copy); return null; }
        for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            button.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
        UITheme.StyleButton(button, UITheme.ButtonStyle.Secondary, UITheme.MenuHeadingSize);
        return button;
    }

    // In a lobby (Manager.Lobby.cs), right under Resume: Ready for everyone, and for the host a
    // button that starts the match whoever is ready. Shown only while the lobby is on.
    private UnityEngine.UI.Text upgradeButtonLabel;
    private GameObject readyButton, startButton, upgradeButton, doorButton, facilityMapButton, fieldJournalButton, briefingButton, squadToolsButton, playersButton;
    private UnityEngine.UI.Text readyLabel, doorLabel;

    private void AddLobbyButtons()
    {
        if (transform.childCount == 0) return;
        Transform buttons = transform.GetChild(0).Find("Buttons");
        Transform resume = buttons != null ? buttons.Find("Button (1)") : null;
        if (resume == null) return;

        UnityEngine.UI.Text startLabel;
        UnityEngine.UI.Button start = CopyMenuButton(buttons, "Start Match", resume.GetSiblingIndex() + 1, out startLabel);
        if (start != null)
        {
            UITheme.StyleButton(start, UITheme.ButtonStyle.Primary, UITheme.MenuHeadingSize);
            startLabel.text = "START MATCH NOW";
            start.onClick.AddListener(() =>
            {
                if (Manager.Instance != null) Manager.Instance.ForceStart();
                if (paused) TogglePause();
            });
            startButton = start.gameObject;
        }

        // Outbreak: the upgrade picker during preparation (Manager.CoopUpgrades.cs)
        UnityEngine.UI.Text upgradeLabel;
        UnityEngine.UI.Button upgrade = CopyMenuButton(buttons, "Choose Upgrade", resume.GetSiblingIndex() + 1, out upgradeLabel);
        if (upgrade != null)
        {
            UITheme.StyleButton(upgrade, UITheme.ButtonStyle.Primary, UITheme.MenuHeadingSize);
            upgradeLabel.text = "CHOOSE UPGRADE";
            upgrade.onClick.AddListener(() =>
            {
                if (Manager.Instance != null) Manager.Instance.OpenUpgradePicker();
            });
            upgradeButton = upgrade.gameObject;
            upgradeButtonLabel = upgradeLabel;
        }

        // Outbreak on Containment 09: the nearby interaction (touch players have no Ready key)
        UnityEngine.UI.Button door = CopyMenuButton(buttons, "Unlock Door", resume.GetSiblingIndex() + 1, out doorLabel);
        if (door != null)
        {
            UITheme.StyleButton(door, UITheme.ButtonStyle.Primary, UITheme.MenuHeadingSize);
            door.onClick.AddListener(() =>
            {
                if (Manager.Instance != null) Manager.Instance.InteractWithOutbreakPrompt();
                if (paused) TogglePause();
            });
            doorButton = door.gameObject;
        }

        UnityEngine.UI.Button facility = CopyMenuButton(buttons, "Facility Map", resume.GetSiblingIndex() + 1, out var facilityLabel);
        if (facility != null)
        {
            facilityLabel.text = "FACILITY MAP";
            facility.onClick.AddListener(() => { if (Manager.Instance != null) Manager.Instance.OpenFacilityMap(); });
            facilityMapButton = facility.gameObject;
        }

        UnityEngine.UI.Button journal = CopyMenuButton(buttons, "Field Journal", resume.GetSiblingIndex() + 1, out var journalLabel);
        if (journal != null)
        {
            journalLabel.text = "FIELD JOURNAL";
            journal.onClick.AddListener(() => { if (Manager.Instance != null) Manager.Instance.OpenRunJournal(); });
            fieldJournalButton = journal.gameObject;
        }

        // Containment 09: the operation briefing (Manager.ModeTips.cs), which plays as tips at the start
        UnityEngine.UI.Button briefing = CopyMenuButton(buttons, "Briefing", resume.GetSiblingIndex() + 1, out var briefingLabel);
        if (briefing != null)
        {
            briefingLabel.text = "BRIEFING";
            briefing.onClick.AddListener(() => { if (Manager.Instance != null) Manager.Instance.OpenOperationBriefing(); });
            briefingButton = briefing.gameObject;
        }

        // Online: mute others' chat, and for the host remove a player (Manager.Moderation.cs)
        UnityEngine.UI.Button players = CopyMenuButton(buttons, "Players", resume.GetSiblingIndex() + 1, out var playersLabel);
        if (players != null)
        {
            playersLabel.text = "PLAYERS";
            players.onClick.AddListener(() => { if (Manager.Instance != null) Manager.Instance.OpenPlayers(); });
            playersButton = players.gameObject;
        }

        UnityEngine.UI.Button squad = CopyMenuButton(buttons, "Squad Command", resume.GetSiblingIndex() + 1, out var squadLabel);
        if (squad != null)
        {
            squadLabel.text = "SQUAD COMMAND";
            squad.onClick.AddListener(() => { if (Manager.Instance != null) Manager.Instance.OpenSquadTools(); });
            squadToolsButton = squad.gameObject;
        }

        UnityEngine.UI.Button ready = CopyMenuButton(buttons, "Ready", resume.GetSiblingIndex() + 1, out readyLabel);
        if (ready != null)
        {
            ready.onClick.AddListener(() =>
            {
                if (Manager.Instance != null)
                {
                    if (Manager.Instance.CanReadyForCoop)
                    {
                        Manager.Instance.ToggleCoopReady();
                        if (paused) TogglePause();
                    }
                    else Manager.Instance.ToggleReady();
                }
            });
            readyButton = ready.gameObject;
        }
        RefreshLobbyButtons();
    }

    private void RefreshLobbyButtons()
    {
        Manager m = Manager.Instance;
        bool inLobby = m != null && m.InLobby;
        if (squadToolsButton != null) squadToolsButton.SetActive(m != null && m.CanOpenSquadTools);
        if (playersButton != null)
        {
            bool showPlayers = m != null && m.CanOpenPlayers;
            if (playersButton.activeSelf != showPlayers) playersButton.SetActive(showPlayers);
        }
        if (facilityMapButton != null)
        {
            bool showMap = m != null && m.CanOpenFacilityMap;
            if (facilityMapButton.activeSelf != showMap) facilityMapButton.SetActive(showMap);
        }
        if (fieldJournalButton != null)
        {
            bool showJournal = m != null && m.CanOpenRunJournal;
            if (fieldJournalButton.activeSelf != showJournal) fieldJournalButton.SetActive(showJournal);
        }
        if (briefingButton != null)
        {
            bool showBriefing = m != null && m.CanOpenOperationBriefing;
            if (briefingButton.activeSelf != showBriefing) briefingButton.SetActive(showBriefing);
        }
        if (readyButton != null)
        {
            bool coopReady = m != null && m.CanReadyForCoop;
            if (readyButton.activeSelf != (inLobby || coopReady)) readyButton.SetActive(inLobby || coopReady);
            if (readyLabel != null)
            {
                if (coopReady) readyLabel.text = m.IsOperation ? (m.LocalCoopReady ? "CANCEL READY" : "READY FOR THE NEXT OBJECTIVE")
                    : m.LocalCoopReady ? "CANCEL WAVE READY" : "READY FOR NEXT WAVE";
                else if (inLobby) readyLabel.text = m.LocalReady ? "CANCEL READY" : "READY UP";
            }
        }
        bool canUpgrade = m != null && m.IsCoop && m.LocalUpgradeAvailable;
        if (upgradeButton != null && upgradeButton.activeSelf != canUpgrade) upgradeButton.SetActive(canUpgrade);
        if (canUpgrade && upgradeButtonLabel != null)
            upgradeButtonLabel.text = m.LocalFreePicks > 0 ? "CHOOSE FREE UPGRADE" : "CHOOSE UPGRADE";
        string doorText = m != null && m.IsCoop ? m.LocalOutbreakActionLabel : null;
        if (doorButton != null && doorButton.activeSelf != (doorText != null)) doorButton.SetActive(doorText != null);
        if (doorText != null && doorLabel != null && doorLabel.text != doorText) doorLabel.text = doorText;
        bool canStart = inLobby && m.CanForceStart;
        if (startButton != null && startButton.activeSelf != canStart) startButton.SetActive(canStart);
    }

    private int shownDistance;
    private UnityEngine.UI.Button rangeMatch, rangeMotion, rangeDistance, rangeReplay, rangeSkip, rangeDrills;
    private UnityEngine.UI.Text motionLabel, distanceLabel;

    private void RefreshRangeButtons()
    {
        Manager range = Manager.Instance;
        if (range == null || !range.InRange) return;
        if (rangeMatch == null)
        {
            Transform buttons = transform.GetChild(0).Find("Buttons");
            Transform resume = buttons != null ? buttons.Find("Button (1)") : null;
            if (resume == null) return;
            resume.GetComponentInChildren<UnityEngine.UI.Text>(true).text = "KEEP SHOOTING";
            int index = resume.GetSiblingIndex() + 1;
            rangeMatch = CopyMenuButton(buttons, "Try a match", index++, out var label);
            label.text = Launcher.myProfile != null && Launcher.myProfile.wonPractice ? "TRY A MATCH" : "TRY A MATCH  ·  FIRST TO 10 CAPS";
            rangeMatch.onClick.AddListener(range.StartRangeMatch);
            rangeSkip = CopyMenuButton(buttons, "Skip lesson", index++, out var skipLabel);
            skipLabel.text = "SKIP THIS LESSON";
            rangeSkip.onClick.AddListener(() =>
            {
                range.SkipRangeLesson();
                if (paused) TogglePause();
            });
            rangeDrills = CopyMenuButton(buttons, "Optional drills", index++, out var drillsLabel);
            drillsLabel.text = "OPTIONAL DRILLS";
            rangeDrills.onClick.AddListener(OpenRangeDrillPicker);
            rangeDistance = CopyMenuButton(buttons, "Distance", index++, out distanceLabel);
            rangeDistance.onClick.AddListener(range.CycleRangeDistance);
            rangeMotion = CopyMenuButton(buttons, "Motion", index++, out motionLabel);
            rangeMotion.onClick.AddListener(range.ToggleRangeMotion);
            rangeReplay = CopyMenuButton(buttons, "Replay tutorial", index, out var replayLabel);
            replayLabel.text = "REPLAY TUTORIAL";
            rangeReplay.onClick.AddListener(range.ReplayRangeTutorial);
        }
        rangeSkip.gameObject.SetActive(range.RangeLessonActive);
        rangeDrills.gameObject.SetActive(range.FreeRange);
        rangeReplay.gameObject.SetActive(range.FreeRange);
        rangeDistance.gameObject.SetActive(range.FreeRange);
        rangeMotion.gameObject.SetActive(range.FreeRange);
        if (shownDistance != range.TargetDistance)
        {
            shownDistance = range.TargetDistance;
            distanceLabel.text = $"TARGET DISTANCE  ·  {shownDistance} M";
        }
        motionLabel.text = range.MovingTarget ? "TARGET  ·  MOVING" : "TARGET  ·  STATIONARY";
    }

    private void OpenRangeDrillPicker()
    {
        Manager range = Manager.Instance;
        if (range == null || !range.FreeRange || MenuDialog.IsOpen) return;
        MenuDialog dialog = MenuDialog.Open("OPTIONAL DRILLS", "Choose a short lesson to practice. You can skip any step from the pause menu.",
            null, UITheme.ButtonStyle.Secondary, null, "BACK", null, 620f);
        range.AddRangeDrillButtons(dialog, () => StartCoroutine(ResumeRangeAfterDrillSelection()));
    }

    private IEnumerator ResumeRangeAfterDrillSelection()
    {
        yield return null;
        if (paused && !MenuDialog.IsOpen) TogglePause();
    }


    // A dialog opened over the match (Outbreak's Workshop, the range prompt) owns a separate canvas.
    // Borrow the input lock and free the mouse without opening the pause panel, until it closes.
    // When entered from Pause, restore it before focus returns.
    internal void HoldForDialog(MenuDialog dialog)
    {
        if (resumeAfterDialog) return;
        if (paused)
        {
            GameObject panel = transform.GetChild(0).gameObject;
            panel.SetActive(false);
            dialog.BeforeClose += () =>
            {
                if (this != null && panel != null && paused) panel.SetActive(true);
            };
            return;
        }
        if (TouchControls.UsingTouch) return;
        resumeAfterDialog = true;
        paused = true;
        ApplyCursor();
    }

    public void TogglePause()
    {
        // An open dialog (the leave confirmation) takes Esc / B itself
        if (resumeAfterDialog || disconnecting || toggledFrame == Time.frameCount || MenuDialog.IsOpen) return;
        toggledFrame = Time.frameCount;

        paused = !paused;
        if (manager == null) manager = FindAnyObjectByType<Manager>();
        if (paused)
        {
            RefreshPauseNote();
            RefreshLobbyButtons();
            RefreshRangeButtons();
            RefreshSummary(true);
        }

        transform.GetChild(0).gameObject.SetActive(paused);
        // Over everything else on the screen, the end screens included
        if (paused) transform.SetAsLastSibling();
        ApplyCursor();
    }

    private void ApplyCursor()
    {
        // Resuming while dead: nothing else locks the mouse again until the next spawn (Look does it
        // while alive), so lock it here, and in a browser the next click takes it back
        // On the end screens the mouse stays free, for the vote and its buttons.
        if (manager == null) manager = FindAnyObjectByType<Manager>();
        bool ended = MatchEnded && Player.Local == null;
        CursorLockMode resumed = ended ? CursorLockMode.None
            : Player.Local == null && !TouchControls.UsingTouch ? CursorLockMode.Locked : CursorLockMode.Confined;
        Cursor.lockState = (paused) ? CursorLockMode.None : resumed;
        Cursor.visible = paused || (ended && !TouchControls.UsingTouch);
    }

    // LEAVE MATCH: asks first, in a dialog (and warns the host on the results screen that leaving
    // ends the lobby for everyone)
    public void Quit()
    {
        if (disconnecting || MenuDialog.IsOpen) return;
        if (manager == null) manager = FindAnyObjectByType<Manager>();
        bool endsLobby = manager != null && manager.LeavingEndsResultsLobby;
        MenuDialog.Open(endsLobby ? "End lobby for everyone?" : "Leave match?",
            endsLobby ? "You're the host: leaving sends everyone back to the menu." : "You'll go back to the main menu.",
            endsLobby ? "END LOBBY" : "LEAVE", UITheme.ButtonStyle.Danger, Leave, "STAY");
    }

    private void Leave()
    {
        if (disconnecting) return;
        disconnecting = true;
        HoldOfflineMatch(false);
        // Shuts the runner down, which then loads the main menu
        NetworkSession.Leave();
    }

    #region Match summary

    // The CURRENT MATCH card on the right of the open menu (map art, mode, map, clock, score, goal,
    // players) and the input hint along the bottom. Read from Manager's presentation; refreshed a
    // few times a second while the menu is open, and hidden while Settings or Customize is.
    private GameObject summaryLayer;
    private RectTransform summaryCard;
    private UnityEngine.UI.Text summaryMode, summaryMap, summaryClock, summaryScore, summaryGoal, summaryPlayers;
    private GameObject clockRow, scoreRow, goalRow;
    private float summaryRefreshAt;

    private void BuildSummary()
    {
        if (transform.childCount == 0) return;
        Transform anchor = transform.GetChild(0);
        RectTransform layer = UITheme.NewRect("Match Summary", anchor);
        UITheme.Stretch(layer);
        summaryLayer = layer.gameObject;

        const float width = 440f, inset = 28f;
        float art = 150f;
        UnityEngine.UI.Image card = UITheme.NewImage("Card", layer, UITheme.Panel, UITheme.PanelRadius);
        UITheme.PanelChrome(card);
        summaryCard = card.rectTransform;
        UITheme.Place(summaryCard, new Vector2(0.5f, 0.5f), new Vector2(204f, 0f), new Vector2(width, art + 290f));

        Sprite thumbnail = UITheme.MapThumbnail(SceneManager.GetActiveScene().buildIndex);
        if (thumbnail != null)
        {
            UnityEngine.UI.Image artMask = UITheme.NewImage("Art", card.transform, Color.white, UITheme.ControlRadius);
            RectTransform frame = artMask.rectTransform;
            frame.anchorMin = new Vector2(0f, 1f);
            frame.anchorMax = new Vector2(1f, 1f);
            frame.pivot = new Vector2(0.5f, 1f);
            frame.offsetMin = new Vector2(8f, -8f - art);
            frame.offsetMax = new Vector2(-8f, -8f);
            frame.gameObject.AddComponent<UnityEngine.UI.Mask>().showMaskGraphic = false;
            UnityEngine.UI.Image image = UITheme.NewImage("Thumbnail", frame, Color.white, 0f);
            image.sprite = thumbnail;
            image.type = UnityEngine.UI.Image.Type.Simple;
            UnityEngine.UI.AspectRatioFitter fit = image.gameObject.AddComponent<UnityEngine.UI.AspectRatioFitter>();
            fit.aspectMode = UnityEngine.UI.AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = thumbnail.rect.width / thumbnail.rect.height;
        }
        else art = 0f;

        float y = art + 24f;
        UITheme.SectionHeader(UITheme.TextBand(card.transform, "Heading", "CURRENT MATCH", UITheme.MenuCaptionSize, UITheme.AccentText, inset, inset, y, 20f));
        summaryMode = UITheme.TextBand(card.transform, "Mode", "", UITheme.MenuTitleSize, UITheme.TextColor, inset, inset, y + 30f, 42f);
        UITheme.SetFont(summaryMode, UITheme.FontRole.Display);
        summaryMode.resizeTextForBestFit = true;
        summaryMode.resizeTextMinSize = 20;
        summaryMode.resizeTextMaxSize = UITheme.MenuTitleSize;
        summaryMap = UITheme.TextBand(card.transform, "Map", "", UITheme.MenuLabelSize, UITheme.MutedText, inset, inset, y + 76f, 24f);

        y += 118f;
        clockRow = SummaryRow(card.transform, "TIME", y, out summaryClock);
        scoreRow = SummaryRow(card.transform, "SCORE", y += 34f, out summaryScore);
        goalRow = SummaryRow(card.transform, "GOAL", y += 34f, out summaryGoal);
        SummaryRow(card.transform, "PLAYERS", y += 34f, out summaryPlayers);
        card.rectTransform.sizeDelta = new Vector2(width, y + 34f + 24f);

        UnityEngine.UI.Text hints = MenuInputHints.Add(layer, new MenuInputHints.Hint("ESC", "B", "RESUME")).GetComponent<UnityEngine.UI.Text>();
        UITheme.Place(hints.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 32f), new Vector2(600f, 28f));
    }

    private static GameObject SummaryRow(Transform card, string label, float y, out UnityEngine.UI.Text value)
    {
        UnityEngine.UI.Text name = UITheme.TextBand(card, label, label, UITheme.MenuCaptionSize, UITheme.MutedText, 28f, 28f, y, 26f);
        value = UITheme.TextBand(name.transform, "Value", "", UITheme.MenuLabelSize, UITheme.TextColor, 0f, 0f, 0f, 26f, TextAnchor.MiddleRight);
        value.rectTransform.offsetMin = new Vector2(90f, -26f);
        value.supportRichText = true;
        return name.gameObject;
    }

    private void RefreshSummary(bool force)
    {
        if (summaryLayer == null) return;
        bool show = !PanelOpen();
        if (summaryLayer.activeSelf != show) summaryLayer.SetActive(show);
        if (!show || (!force && Time.unscaledTime < summaryRefreshAt)) return;
        summaryRefreshAt = Time.unscaledTime + 0.25f;

        Manager m = Manager.Instance;
        if (m == null) return;
        bool range = m.InRange;
        summaryMode.text = range ? "SHOOTING RANGE" : (m.InLobby ? "LOBBY  ·  " : "") + LoadingScreen.ModeName((int)m.mode);
        summaryMap.text = m.MapDisplayName.ToUpperInvariant();
        SetRow(clockRow, !range, summaryClock, m.ClockLabel);
        string score = range ? null : m.ScoreSummary;
        SetRow(scoreRow, !string.IsNullOrEmpty(score), summaryScore, score);
        string goal = range ? null : m.GoalSummary;
        SetRow(goalRow, !string.IsNullOrEmpty(goal), summaryGoal, goal);
        summaryPlayers.text = $"{m.playerInfo.Count} / {m.RoomSize}";
    }

    private static void SetRow(GameObject row, bool show, UnityEngine.UI.Text value, string text)
    {
        if (row.activeSelf != show) row.SetActive(show);
        if (show) value.text = text;
    }

    #endregion


}
