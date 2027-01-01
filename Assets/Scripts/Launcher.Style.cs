using UnityEngine;
using UnityEngine.UI;

// Main menu look, in the menus' design system (UITheme.Menu, UITheme.Components): a dark gradient
// down the left behind the menu column, the profile card's level and XP (built in Launcher.Home.cs),
// a styled room list with room-code entry, the create tab's mode cards, arena card and grouped
// rules / bots (with mode-specific notes, BOT SKILL only while bots are on), BACK and QUIT as quiet
// ghost buttons, and each tab fading in as it opens. Applied at
// runtime on top of the menu scene's original layout, so the scene needn't change.
public partial class Launcher
{
    private const float ColumnWidth = 300f;
    private const float RowHeight = 52f;
    // The room list is as wide as the menu column, so every tab lines up on the same left edge
    // The join panel's content width (the room code, the list and its rows)
    private const float RoomListWidth = 640f;
    private const float RoomRowHeight = 58f;
    private const float RoomListMaxHeight = 340f;
    private const float CreateRowHeight = 56f;
    // Extra space above Back, so it's never hit by mistake at the end of a list
    private const float BackGap = 10f;
    // Each tab's column is raised this much from where the scene has it: the scene left about 290
    // units empty above the logo, and the create tab (which gained rows in code) reached to within
    // a few units of the bottom of the screen. Raised, its top is 210 from the top of the screen and
    // its bottom about 85 from the bottom: the main tab (shorter, more so in a browser, which has
    // no Quit) sits nearer the middle than it did at 150, where it looked pinned to the top.
    private const float ColumnRaise = 80f;

    private Text levelText;
    private Text xpText;
    private RectTransform xpFill;
    private Text roomsEmptyText;
    // The rooms tab's "Join with code" field
    private InputField joinCodeField;

    private void ApplyStyle()
    {
        Transform canvas = tabMain.transform.parent;
        UITheme.UseFontIn(canvas);

        AddSidebar(canvas);
        StyleColumn(tabMain, false);
        StyleColumn(tabRooms);
        StyleColumn(tabCreate);
        MenuColumnMargin.Attach(canvas, tabRooms, tabCreate);
        BuildProfileCard();
        BuildChallengesCard();
        BuildRoomList();
        BuildCreateTab();
        RefreshProfileCard();
    }

    // Dark panel down the left side that fades out towards the player model, so the menu
    // reads well over the bright sky and floor. Solid for its first 60% and fading over the rest:
    // reaching 120 past the middle, the fade starts after the column's right edge, not under it.
    private static void AddSidebar(Transform canvas)
    {
        if (canvas.Find("Sidebar") != null) return;
        GameObject sidebar = new GameObject("Sidebar", typeof(RectTransform), typeof(Image));
        RectTransform rect = (RectTransform)sidebar.transform;
        rect.SetParent(canvas, false);
        rect.SetAsFirstSibling();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = new Vector2(0.5f, 1f);
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = new Vector2(120f, 0f);

        Image image = sidebar.GetComponent<Image>();
        image.sprite = UITheme.FadeRight;
        image.color = UITheme.Backdrop;
        image.raycastTarget = false;
    }

    // Each tab's "Anchor" column: logo, then rows stacked top to bottom
    private static void StyleColumn(GameObject tab, bool animateScale = true)
    {
        Transform anchor = tab.transform.Find("Anchor");
        if (anchor == null) return;
        ((RectTransform)anchor).anchoredPosition += new Vector2(0f, ColumnRaise);

        VerticalLayoutGroup layout = anchor.GetComponent<VerticalLayoutGroup>();
        if (layout != null)
        {
            // The room list's layout is switched off in the scene; the restyled column relies on it
            layout.enabled = true;
            layout.spacing = 12f;
            layout.childAlignment = TextAnchor.UpperLeft;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = false;
        }

        Transform logo = anchor.Find("Logo");
        if (logo != null) ((RectTransform)logo).sizeDelta = new Vector2(ColumnWidth, 130f);

        foreach (Transform child in anchor)
        {
            Button button = child.GetComponent<Button>();
            if (button == null) continue;
            ((RectTransform)child).sizeDelta = new Vector2(ColumnWidth, RowHeight);
            // Going back or quitting is quiet: a ghost button, so the ways to play stand out
            Text label = button.GetComponentInChildren<Text>(true);
            string text = label != null ? label.text.Trim().ToUpperInvariant() : "";
            bool quiet = text == "BACK" || text == "QUIT";
            UITheme.StyleButton(button, quiet ? UITheme.ButtonStyle.Ghost : UITheme.ButtonStyle.Secondary);
        }

        // Each tab fades in and settles as it opens (the column is shown again after a panel too)
        UITheme.Reveal(anchor.gameObject, animateScale && !UITheme.IsPhone);
    }

    // Groups loose elements into a fixed-size block that sits in a tab's column
    private static RectTransform ColumnBlock(GameObject tab, string name, int index, float height)
    {
        Transform anchor = tab.transform.Find("Anchor");
        GameObject block = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)block.transform;
        rect.SetParent(anchor, false);
        rect.SetSiblingIndex(index);
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(ColumnWidth, height);
        return rect;
    }

    // A small heading in the accent colour with a hairline after it, over a group of rows
    // ("MATCH SETUP", "OPEN MATCHES")
    private static Text SectionCaption(GameObject tab, int index, string caption)
    {
        RectTransform block = ColumnBlock(tab, caption, index, 18f);
        Text text = UITheme.NewText("Text", block, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.LowerLeft);
        return UITheme.SectionHeader(text, caption);
    }

    // Space before a tab's Back button
    private static void GapBeforeBack(GameObject tab)
    {
        Transform anchor = tab.transform.Find("Anchor");
        Transform back = anchor != null ? anchor.Find("Back") : null;
        if (back == null) return;
        ColumnBlock(tab, "Back Gap", back.GetSiblingIndex(), BackGap);
    }

    private static Text Caption(Transform text, string caption)
    {
        Text label = text != null ? text.GetComponent<Text>() : null;
        if (label == null) return null;
        UITheme.StyleText(label, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        label.text = caption;
        return label;
    }

    #region Main tab

    private void RefreshProfileCard()
    {
        int needed = ProfileData.XpToNextLevel(myProfile.level);
        if (levelBadge != null) levelBadge.text = myProfile.level.ToString();
        if (levelText != null) levelText.text = "VIEW PROFILE  ›";
        if (xpText != null) xpText.text = $"{myProfile.xp:N0} / {needed:N0} XP";
        if (xpFill != null) xpFill.anchorMax = new Vector2(Mathf.Max(0.02f, MenuRules.XpProgress(myProfile.xp, myProfile.level)), 1f);
        if (unlockText != null)
        {
            int next = MenuRules.NextCosmeticUnlockLevel(myProfile.level);
            string name = "";
            if (next >= 0)
            {
                int hat = Hats.NextUnlock(myProfile.level);
                if (hat >= 0 && Hats.UnlockLevel(hat) == next) name = Hats.Name(hat);
                else for (int f = 0; f < Faces.Count; f++)
                    if (Faces.UnlockLevel(f) == next) { name = Faces.Name(f); break; }
            }
            unlockText.text = next < 0 ? "ALL LEVEL REWARDS EARNED" :
                $"<color={UITheme.Hex(UITheme.Reward)}>LVL {next}</color>  ·  {name.ToUpperInvariant()}";
            unlockText.resizeTextForBestFit = true;
            unlockText.resizeTextMinSize = 10;
            unlockText.resizeTextMaxSize = UITheme.MenuCaptionSize;
            if (unlockChip != null) unlockChip.gameObject.SetActive(OnHomeScreen);
            WireProfileCardNavigation();
        }
        RefreshChallengesCard();
    }

    #endregion

    #region Room list tab

    // Caption, the list and the back button stacked in the column, with wider styled rows
    private void BuildRoomList()
    {
        ScrollRect scroll = tabRooms.GetComponentInChildren<ScrollRect>(true);
        Transform anchor = tabRooms.transform.Find("Anchor");
        if (scroll == null || anchor == null) return;

        // The scene's own title goes, and the logo (it's in the top bar already): a JOIN MATCH title
        // like the create panel's takes their place
        Transform oldTitle = tabRooms.transform.Find("Title");
        if (oldTitle != null) oldTitle.gameObject.SetActive(false);
        Transform logo = anchor.Find("Logo");
        if (logo != null) logo.gameObject.SetActive(false);
        RectTransform title = UITheme.NewRect("Join Title", anchor);
        title.SetSiblingIndex(logo != null ? logo.GetSiblingIndex() + 1 : 0);
        title.anchorMin = title.anchorMax = new Vector2(0f, 1f);
        title.sizeDelta = new Vector2(RoomListWidth, 40f);
        Text titleText = UITheme.NewText("Text", title, UITheme.MenuTitleSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        UITheme.SetFont(titleText, UITheme.FontRole.Display);
        titleText.text = "JOIN MATCH";
        int next = title.GetSiblingIndex() + 1;
        BuildJoinCode(anchor, next);
        Text caption = SectionCaption(tabRooms, next + 1, "OPEN MATCHES");

        RectTransform view = (RectTransform)scroll.transform;
        view.SetParent(anchor, false);
        view.SetSiblingIndex(next + (caption != null ? 2 : 1));
        // The scene stretches the list with its scale; size it properly instead
        view.localScale = Vector3.one;
        view.anchorMin = view.anchorMax = new Vector2(0f, 1f);
        view.pivot = new Vector2(0.5f, 0.5f);
        view.sizeDelta = new Vector2(RoomListWidth, RoomListMaxHeight);
        roomListView = view;
        // A slightly lighter well in the join panel, so the list (and its empty message) reads as one
        Image viewImage = view.GetComponent<Image>();
        UITheme.Round(viewImage, UITheme.ControlRadius);
        if (viewImage != null) viewImage.color = UITheme.Surface;

        // Thin, quiet scrollbar
        const float scrollbarWidth = 6f;
        if (scroll.viewport != null)
        {
            scroll.viewport.offsetMin = new Vector2(6f, 6f);
            scroll.viewport.offsetMax = new Vector2(-(scrollbarWidth + 8f), -6f);
        }
        Scrollbar bar = scroll.verticalScrollbar;
        if (bar != null)
        {
            RectTransform barRect = (RectTransform)bar.transform;
            barRect.sizeDelta = new Vector2(scrollbarWidth, 0f);
            Image barImage = bar.GetComponent<Image>();
            if (barImage != null) barImage.color = Color.clear;
            Transform area = barRect.Find("Sliding Area");
            if (area != null) UITheme.Stretch((RectTransform)area);
            if (bar.handleRect != null)
            {
                bar.handleRect.offsetMin = bar.handleRect.offsetMax = Vector2.zero;
                Image handle = bar.handleRect.GetComponent<Image>();
                UITheme.Round(handle, 3f);
                if (handle != null) handle.color = new Color(1f, 1f, 1f, 0.3f);
                ColorBlock colors = bar.colors;
                colors.normalColor = colors.selectedColor = Color.white;
                colors.highlightedColor = colors.pressedColor = new Color(1f, 1f, 1f, 1.6f);
                colors.colorMultiplier = 1.6f;
                bar.colors = colors;
            }
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        }

        // Rows fill the list's width
        VerticalLayoutGroup rows = scroll.content.GetComponent<VerticalLayoutGroup>();
        if (rows != null)
        {
            rows.spacing = 8f;
            rows.padding = new RectOffset(0, 0, 0, 0);
            rows.childAlignment = TextAnchor.UpperLeft;
            rows.childControlWidth = true;
            rows.childForceExpandWidth = true;
            rows.childControlHeight = false;
            rows.childForceExpandHeight = false;
        }
        // The content grows downwards with the rows but always spans the list's full width
        ContentSizeFitter fitter = scroll.content.GetComponent<ContentSizeFitter>();
        if (fitter != null)
        {
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }
        scroll.content.anchorMin = new Vector2(0f, 1f);
        scroll.content.anchorMax = Vector2.one;
        scroll.content.pivot = new Vector2(0.5f, 1f);
        scroll.content.anchoredPosition = Vector2.zero;
        scroll.content.sizeDelta = new Vector2(0f, scroll.content.sizeDelta.y);

        roomsEmptyText = UITheme.NewText("Empty", view, UITheme.MenuLabelSize, UITheme.TextColor, TextAnchor.MiddleCenter);
        UITheme.Inset(roomsEmptyText.rectTransform, 14f, 14f);
        roomsEmptyText.lineSpacing = 1.3f;
        ShowRoomsEmptyState(true, "LOOKING FOR MATCHES...");

        // Don't let any room rows from the scene template show before the first update
        foreach (Transform row in scroll.content) row.gameObject.SetActive(false);

        GapBeforeBack(tabRooms);
        BuildJoinPanel(anchor);
    }

    // The column's contents in a panel like the create tab's, on the left (DockLeft), as tall as its
    // contents (the list grows with the rooms)
    private void BuildJoinPanel(Transform anchor)
    {
        var children = new System.Collections.Generic.List<Transform>();
        foreach (Transform child in anchor) if (child.gameObject.activeSelf) children.Add(child);
        Image panel = UITheme.NewImage("Join Panel", anchor, UITheme.Panel, UITheme.PanelRadius);
        joinPanel = panel.rectTransform;
        joinPanel.sizeDelta = new Vector2(RoomListWidth + CreatePadding * 2f, 400f);
        MakeDockedPanel(joinPanel);
        VerticalLayoutGroup stack = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = UITheme.Space2;
        stack.padding = new RectOffset((int)CreatePadding, (int)CreatePadding, (int)CreatePadding, (int)CreatePadding);
        stack.childAlignment = TextAnchor.UpperLeft;
        stack.childControlWidth = stack.childControlHeight = false;
        stack.childForceExpandWidth = stack.childForceExpandHeight = false;
        ContentSizeFitter fit = panel.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        foreach (Transform child in children) child.SetParent(joinPanel, false);
    }

    // Above the list: a field for a friend's room code, a JOIN button, and a line saying what's wrong
    // with a code that isn't one
    private void BuildJoinCode(Transform anchor, int index)
    {
        // Only where the browser can scan. The Android / iOS build has no scanner, and a camera app
        // would open the invite link in the browser build, so there the room code is typed in.
        bool canScan = Browser.CanScanQr;
        float rowHeight = UITheme.IsPhone ? 54f : 46f;
        RectTransform block = UITheme.NewRect("Join Code", anchor);
        block.SetSiblingIndex(index);
        block.anchorMin = block.anchorMax = new Vector2(0f, 1f);
        block.pivot = new Vector2(0.5f, 0.5f);
        block.sizeDelta = new Vector2(RoomListWidth, rowHeight + 46f);

        Text caption = UITheme.NewText("Caption", block, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.LowerLeft);
        UITheme.Row(caption.rectTransform, 0f, 18f);
        UITheme.SectionHeader(caption, "HAVE A ROOM CODE?");

        // A text field built from scratch (the menu's own fields carry the scene's listeners)
        GameObject fieldObject = new GameObject("Code", typeof(RectTransform), typeof(Image), typeof(InputField));
        fieldObject.transform.SetParent(block, false);
        UITheme.Row((RectTransform)fieldObject.transform, 24f, rowHeight, 0f, canScan ? 0.5f : 0.7f);
        ((RectTransform)fieldObject.transform).offsetMax = new Vector2(-6f, ((RectTransform)fieldObject.transform).offsetMax.y);
        Text text = UITheme.NewText("Text", fieldObject.transform, UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        Text hint = UITheme.NewText("Placeholder", fieldObject.transform, UITheme.MenuHeadingSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        hint.text = "KXQT";
        joinCodeField = fieldObject.GetComponent<InputField>();
        joinCodeField.targetGraphic = fieldObject.GetComponent<Image>();
        joinCodeField.textComponent = text;
        joinCodeField.placeholder = hint;
        joinCodeField.characterLimit = RoomCodes.Length + 2;
        // Letters only, shown in capitals as they're typed
        joinCodeField.onValidateInput += (string current, int at, char c) => char.IsLetter(c) ? char.ToUpperInvariant(c) : '\0';
        UITheme.StyleInput(joinCodeField, "ROOM CODE");
        // Enter in the field joins (leaving the field any other way doesn't)
        joinCodeField.onEndEdit.AddListener(_ =>
        {
            UnityEngine.InputSystem.Keyboard keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard != null && (keyboard.enterKey.isPressed || keyboard.numpadEnterKey.isPressed)) JoinWithCode();
        });

        joinCodeField.onValueChanged.AddListener(_ => ShowJoinCodeStatus(null));

        // With a controller JOIN opens the code picker, on the code already in the field (a wrong one can be put right)
        Button button = UITheme.NewButton(block, "JOIN", UITheme.ButtonStyle.Primary, () =>
        {
            if (MenuNavigation.UsingGamepad) OpenCodePicker();
            else JoinWithCode();
        }, 20, rowHeight);
        RectTransform buttonRect = (RectTransform)button.transform;
        UITheme.Row(buttonRect, 24f, rowHeight, canScan ? 0.5f : 0.7f, canScan ? 0.75f : 1f);
        buttonRect.offsetMin = new Vector2(6f, buttonRect.offsetMin.y);
        if (canScan)
        {
            buttonRect.offsetMax = new Vector2(-6f, buttonRect.offsetMax.y);
            Button scan = UITheme.NewButton(block, "SCAN", UITheme.ButtonStyle.Secondary, StartInviteScan, 20, rowHeight);
            RectTransform scanRect = (RectTransform)scan.transform;
            UITheme.Row(scanRect, 24f, rowHeight, 0.75f, 1f);
            scanRect.offsetMin = new Vector2(6f, scanRect.offsetMin.y);
        }

        joinCodeStatus = UITheme.NewText("Status", block, UITheme.MenuCaptionSize, UITheme.DangerText, TextAnchor.MiddleLeft);
        UITheme.Row(joinCodeStatus.rectTransform, 28f + rowHeight, 18f);
        joinCodeStatus.horizontalOverflow = HorizontalWrapMode.Overflow;
    }

    private Text joinCodeStatus;
    private Coroutine inviteScan;

    private void StartInviteScan()
    {
        if (starting || inviteScan != null || LobbyRoom.IsScene) return;
        if (!Browser.StartQrScan())
        {
            MenuDialog.Open("Scan invite", "The camera scanner couldn't start. Enter the room code instead.",
                "OK", UITheme.ButtonStyle.Primary, null, null);
            return;
        }
        inviteScan = StartCoroutine(WaitForInviteScan());
    }

    private System.Collections.IEnumerator WaitForInviteScan()
    {
        string result;
        do
        {
            yield return null;
            if (starting || tabRooms == null || !tabRooms.activeInHierarchy || LobbyRoom.IsScene || MenuDialog.IsOpen)
            {
                Browser.StopQrScan();
                inviteScan = null;
                yield break;
            }
            result = Browser.PollQrScan();
        } while (string.IsNullOrEmpty(result));
        inviteScan = null;
        if (result == "cancel") yield break;
        if (!result.StartsWith("ok:", System.StringComparison.Ordinal))
        {
            ShowJoinCodeStatus(result.StartsWith("error:", System.StringComparison.Ordinal) ? result.Substring(6) : "SCAN FAILED");
            yield break;
        }
        string value = result.Substring(3);
        string code = RoomCodes.FromUrl(value);
        if (code == null)
        {
            code = RoomCodes.Normalize(value);
            if (!RoomCodes.IsValid(code)) { ShowJoinCodeStatus("NOT A CAPSHOTS INVITE OR ROOM CODE"); yield break; }
        }
        string inviteRegion = RoomCodes.RegionFromUrl(value);
        if (inviteRegion != null)
        {
            NetworkSession.UseRegion(inviteRegion);
            scannedJoin = true;
        }
        joinCodeField.text = code;
        JoinWithCode();
    }

    // The controller's room code picker: a slot per letter; up / down changes the chosen slot's letter,
    // left / right moves between slots (d-pad or left stick, repeating while held), A joins, B cancels
    private MenuDialog codePicker;
    private int[] pickedLetters;
    private int pickedSlot;
    private Image[] codeSlots;
    private Text[] codeLetters;
    private float pickerRepeatAt;
    private Vector2Int pickerHeld;

    private void OpenCodePicker()
    {
        pickedLetters = new int[RoomCodes.Length];
        string typed = RoomCodes.Normalize(joinCodeField.text);
        for (int i = 0; i < pickedLetters.Length && i < typed.Length; i++)
            pickedLetters[i] = Mathf.Max(0, RoomCodes.Letters.IndexOf(typed[i]));
        pickedSlot = 0;
        codePicker = MenuDialog.Open("Enter room code", "Up / down picks a letter, left / right moves along", "JOIN", UITheme.ButtonStyle.Primary, () =>
        {
            codePicker = null;
            joinCodeField.text = PickedCode();
            JoinWithCode();
        }, null, () => codePicker = null, 520f, true);
        RectTransform row = UITheme.NewRect("Code Slots", codePicker.Content);
        UITheme.Columns(row.gameObject, UITheme.Space3);
        UITheme.Size(row, 88f);
        codeSlots = new Image[RoomCodes.Length];
        codeLetters = new Text[RoomCodes.Length];
        for (int i = 0; i < RoomCodes.Length; i++)
        {
            codeSlots[i] = UITheme.NewImage("Slot", row, UITheme.Field, 8f);
            codeLetters[i] = UITheme.NewText("Letter", codeSlots[i].transform, UITheme.MenuTitleSize + 10, UITheme.TextColor, TextAnchor.MiddleCenter);
            UITheme.SetFont(codeLetters[i], UITheme.FontRole.Display);
        }
        pickerHeld = Vector2Int.zero;
        RefreshCodePicker();
    }

    private string PickedCode()
    {
        char[] code = new char[pickedLetters.Length];
        for (int i = 0; i < code.Length; i++) code[i] = RoomCodes.Letters[pickedLetters[i]];
        return new string(code);
    }

    private void RefreshCodePicker()
    {
        for (int i = 0; i < codeSlots.Length; i++)
        {
            bool on = i == pickedSlot;
            codeSlots[i].color = on ? UITheme.Accent : UITheme.Field;
            codeLetters[i].color = on ? UITheme.AccentInk : UITheme.TextColor;
            codeLetters[i].text = RoomCodes.Letters[pickedLetters[i]].ToString();
        }
    }

    private void UpdateCodePicker()
    {
        if (codePicker == null) return;
        UnityEngine.InputSystem.Gamepad pad = UnityEngine.InputSystem.Gamepad.current;
        if (pad == null) return;
        Vector2 stick = pad.leftStick.ReadValue() + pad.dpad.ReadValue();
        Vector2Int held = Mathf.Abs(stick.x) > Mathf.Abs(stick.y)
            ? new Vector2Int(stick.x > 0.5f ? 1 : stick.x < -0.5f ? -1 : 0, 0)
            : new Vector2Int(0, stick.y > 0.5f ? 1 : stick.y < -0.5f ? -1 : 0);
        bool fresh = held != pickerHeld;
        pickerHeld = held;
        if (held == Vector2Int.zero) return;
        if (!fresh && Time.unscaledTime < pickerRepeatAt) return;
        pickerRepeatAt = Time.unscaledTime + (fresh ? 0.4f : 0.12f);
        if (held.x != 0) pickedSlot = Mathf.Clamp(pickedSlot + held.x, 0, pickedLetters.Length - 1);
        else pickedLetters[pickedSlot] = MenuRules.StepTab(pickedLetters[pickedSlot], -held.y, RoomCodes.Letters.Length);
        RefreshCodePicker();
    }

    private void ShowJoinCodeStatus(string message)
    {
        if (joinCodeStatus != null) joinCodeStatus.text = message ?? "";
    }

    private void ShowRoomsEmptyState(bool empty, string message = null)
    {
        if (roomsEmptyText == null) return;
        roomsEmptyText.gameObject.SetActive(empty);
        roomsEmptyText.text = message ?? $"NO OPEN MATCHES YET\n<size=13><color={UITheme.Hex(UITheme.MutedText)}>CREATE ONE AND YOUR FRIENDS CAN JOIN</color></size>";
        FitRoomList(empty);
    }

    // The list's card is as tall as its rows (up to a limit, then it scrolls), or just tall enough
    // for the empty message, so the room code and Back stay close under it
    private RectTransform roomListView;
    private void FitRoomList(bool empty)
    {
        if (roomListView == null) return;
        int rows = 0;
        foreach (Transform row in RoomListContent) if (row.gameObject.activeSelf) rows++;
        float height = empty || rows == 0 ? 96f : Mathf.Min(RoomListMaxHeight, rows * (RoomRowHeight + 8f) + 4f);
        roomListView.sizeDelta = new Vector2(RoomListWidth, height);
        // The join panel fits its contents; a child's size changing doesn't tell it on its own
        if (joinPanel != null) LayoutRebuilder.MarkLayoutForRebuild(joinPanel);
    }

    // Two lines: the match's name on top and its map, mode and goal under it, the player count on the right
    private static void StyleRoomRow(GameObject row)
    {
        RectTransform rect = (RectTransform)row.transform;
        rect.localScale = Vector3.one;
        rect.sizeDelta = new Vector2(RoomListWidth, RoomRowHeight);
        UITheme.StyleButtonBackground(row.GetComponent<Button>(), UITheme.ButtonStyle.Secondary);
        // The prefab shrinks its texts with their scale; size them with the font instead
        foreach (RectTransform child in row.GetComponentsInChildren<RectTransform>(true)) child.localScale = Vector3.one;

        Text name = row.transform.Find("Name")?.GetComponent<Text>();
        if (name != null)
        {
            UITheme.StyleText(name, UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.LowerLeft);
            name.horizontalOverflow = HorizontalWrapMode.Wrap;
            name.verticalOverflow = VerticalWrapMode.Truncate;
            // Rich text on: the room code after the title is greyed with a colour tag
            name.supportRichText = true;
            UITheme.Stretch(name.rectTransform);
            name.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            name.rectTransform.anchorMax = new Vector2(0.78f, 1f);
            name.rectTransform.offsetMin = new Vector2(14f, 1f);
            name.rectTransform.offsetMax = new Vector2(0f, -4f);
        }

        RectTransform map = row.transform.Find("Map") as RectTransform;
        if (map != null)
        {
            UITheme.Stretch(map);
            map.anchorMin = new Vector2(0f, 0f);
            map.anchorMax = new Vector2(0.78f, 0.5f);
            map.offsetMin = new Vector2(14f, 4f);
            map.offsetMax = new Vector2(0f, -1f);
            Image mapImage = map.GetComponent<Image>();
            if (mapImage != null) mapImage.color = Color.clear;
            Text mapName = map.Find("Name")?.GetComponent<Text>();
            if (mapName != null)
            {
                UITheme.StyleText(mapName, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.UpperLeft);
                UITheme.SetFont(mapName, UITheme.FontRole.Body);
                mapName.horizontalOverflow = HorizontalWrapMode.Wrap;
                mapName.verticalOverflow = VerticalWrapMode.Truncate;
                mapName.resizeTextForBestFit = true;
                mapName.resizeTextMinSize = 10;
                mapName.resizeTextMaxSize = 13;
                UITheme.Stretch(mapName.rectTransform);
            }
        }

        Text players = row.transform.Find("Players")?.GetComponent<Text>();
        if (players != null)
        {
            UITheme.StyleText(players, UITheme.MenuBodySize, UITheme.AccentText, TextAnchor.MiddleRight);
            UITheme.SetFont(players, UITheme.FontRole.Data);
            players.horizontalOverflow = HorizontalWrapMode.Overflow;
            UITheme.Stretch(players.rectTransform);
            players.rectTransform.anchorMin = new Vector2(0.78f, 0f);
            players.rectTransform.offsetMax = new Vector2(-14f, 0f);
        }
    }

    #endregion

    #region Create tab

    // A non-scrolling setup panel: mode cards above the arena/name, rules and bots columns, with
    // Back and Create always visible in the footer. The map and mode selector rows from
    // the scene are kept, hidden, as the pickers' labels (mapValue / modeValue).
    private const float CreateWidth = 940f;
    private const float ModeCardHeight = 64f;
    private const float MapCardHeight = 140f;
    private const float CreatePadding = 16f;
    private static readonly string[] modeBlurbs =
    {
        "Every drone for itself", "Two teams, most kills", "Shoot off caps, grab them", "Climb the gun ladder", "Teams race for caps",
        "Hold A, B and C to score", "", "Hold the cap to score", "Steal the opposing cap",
    };
    private Button mapCard;
    private Text createSummary;
    private Button privateLobbyButton, publicLobbyButton;
    private Text visibilityHint;

    private void SetCreateVisibility(bool unlisted)
    {
        createUnlisted = unlisted;
        RefreshCreateVisibility();
        SaveCreateSetup();
    }

    private void RefreshCreateVisibility()
    {
        if (privateLobbyButton != null) UITheme.SetSelected(privateLobbyButton, createUnlisted);
        if (publicLobbyButton != null) UITheme.SetSelected(publicLobbyButton, !createUnlisted);
        if (visibilityHint != null) visibilityHint.text = createUnlisted ? "Invite link, QR or room code only" : "Listed in Find Match and available to Quick Play";
    }
    private Button[] modeCards;
    private RectTransform createPanel, joinPanel;
    private readonly Vector3[] canvasCorners = new Vector3[4];
    // Where the create and join panels sit, like Customize: this far in from the screen's left edge
    // (canvas units), centred top to bottom, clear of the player model on the right
    private const float PanelLeftMargin = 80f, PanelTopClearance = 110f, PanelBottomClearance = 72f;

    // Out of its column's layout, as a panel on the left (see DockLeft)
    private static void MakeDockedPanel(RectTransform panel)
    {
        LayoutElement free = panel.gameObject.AddComponent<LayoutElement>();
        free.ignoreLayout = true;
        panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
        panel.pivot = new Vector2(0f, 0.5f);
    }

    // Every frame while shown: the panel's left edge PanelLeftMargin in from the screen's left, its
    // middle at the screen's middle, and scaled down (never up) to fit between the top bar and the
    // bottom and within the safe area. The menu's columns are placed from the middle of the screen,
    // so this follows the window as it's resized.
    private void DockLeft(RectTransform panel)
    {
        Canvas canvas = panel.GetComponentInParent<Canvas>();
        if (canvas == null || panel.parent == null) return;
        Canvas root = canvas.rootCanvas;
        RectTransform rootRect = (RectTransform)root.transform;
        float unit = rootRect.lossyScale.x;
        if (unit <= 0f) return;

        rootRect.GetWorldCorners(canvasCorners);
        Camera camera = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;
        if (UITheme.IsPhone)
        {
            Rect safe = Screen.safeArea;
            float margin = MenuRules.MobileSideMargin * unit;
            float bottom = safe.yMin + MenuRules.MobileBottomClearance * unit;
            float top = safe.yMax - MenuRules.MobileTopClearance * unit;
            float parentScale = panel.parent.lossyScale.y;
            if (parentScale <= 0f || panel.rect.height <= 0f) return;
            Vector2 mobileLeft = new Vector2(safe.xMin + margin, (bottom + top) * 0.5f);
            if (RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)panel.parent, mobileLeft, camera, out Vector3 mobileWorld))
                panel.position = mobileWorld;
            float mobileFit = MenuRules.FitScale(panel.rect.width, panel.rect.height,
                (safe.width - margin * 2f) / parentScale, (top - bottom) / parentScale);
            panel.localScale = new Vector3(Mathf.Max(0.01f, mobileFit), Mathf.Max(0.01f, mobileFit), 1f);
            return;
        }

        float safeLeft = RectTransformUtility.WorldToScreenPoint(camera, canvasCorners[0]).x;
        safeLeft = Mathf.Max(safeLeft, Screen.safeArea.xMin);
        Vector2 screenMiddle = RectTransformUtility.WorldToScreenPoint(camera, (canvasCorners[0] + canvasCorners[2]) * 0.5f);
        Vector2 leftMiddle = new Vector2(safeLeft + PanelLeftMargin * unit, screenMiddle.y);
        RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)panel.parent, leftMiddle, camera, out Vector3 world);
        panel.position = world;

        float width = Mathf.Max(0f, Screen.safeArea.xMax - leftMiddle.x - 24f * unit);
        float half = Mathf.Max(0f, Mathf.Min(Screen.safeArea.yMax - PanelTopClearance * unit - screenMiddle.y,
            screenMiddle.y - Screen.safeArea.yMin - PanelBottomClearance * unit));
        float scale = panel.parent.lossyScale.y;
        if (scale <= 0f) return;
        float fit = Mathf.Clamp(Mathf.Min(width / (panel.rect.width * scale), half * 2f / (panel.rect.height * scale)), 0.01f, 1f);
        panel.localScale = new Vector3(fit, fit, 1f);
    }

    private void BuildCreateTab()
    {
        Transform anchor = tabCreate.transform.Find("Anchor");
        if (anchor == null) return;
        VerticalLayoutGroup layout = anchor.GetComponent<VerticalLayoutGroup>();
        if (layout != null) layout.spacing = 8f;

        RectTransform hidden = UITheme.NewRect("Templates", tabCreate.transform);
        hidden.gameObject.SetActive(false);
        Transform logo = anchor.Find("Logo");
        if (logo != null) logo.SetParent(hidden, false);
        Transform mapRow = RowOf(mapValue), modeRow = RowOf(modeValue);
        if (mapRow != null) mapRow.SetParent(hidden, false);
        if (modeRow != null) modeRow.SetParent(hidden, false);

        foreach (Transform child in anchor)
        {
            Button button = child.GetComponent<Button>();
            Text label = button != null ? button.GetComponentInChildren<Text>() : null;
            if (label != null && (label == botsValue || label == botSkillValue || label == winByValue))
            {
                UITheme.StyleSelector(button);
            }
            else if (child.GetComponentInChildren<Slider>(true) != null)
            {
                StyleSliderRow((RectTransform)child, CreateRowHeight);
            }
        }

        int index = 0;
        RectTransform title = WideBlock(anchor, "Title", index++, 40f);
        Text titleText = UITheme.NewText("Text", title, UITheme.MenuTitleSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        UITheme.SetFont(titleText, UITheme.FontRole.Display);
        titleText.text = "CREATE LOBBY";
        Button resetSetup = UITheme.NewButton(title, "RESET DEFAULTS", UITheme.ButtonStyle.Ghost, ResetCreateSetup, UITheme.MenuLabelSize, 38f);
        UITheme.Place((RectTransform)resetSetup.transform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(190f, 38f));

        modeCards = new Button[modeNames.Length];
        WideCaption(anchor, index++, "CAP MODES");
        BuildModeGroup(anchor, index++, MatchMode.CapGrab, MatchMode.TeamCapGrab, MatchMode.GoldenCap, MatchMode.CapHeist);
        WideCaption(anchor, index++, "CLASSIC MODES");
        BuildModeGroup(anchor, index++, MatchMode.FreeForAll, MatchMode.TeamDeathmatch, MatchMode.Domination, MatchMode.GunGame);

        const float arenaWidth = 300f, gap = 20f;
        float groupWidth = CreateWidth - arenaWidth - gap;
        float half = (groupWidth - gap) / 2f;
        float groupHeight = 18f + 3f * (CreateRowHeight + 6f) + 4f + GroupNoteHeight;
        RectTransform setup = WideBlock(anchor, "Setup", index++, groupHeight);
        Text arenaHeading = UITheme.NewText("Arena Heading", setup, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.LowerLeft);
        UITheme.Place(arenaHeading.rectTransform, new Vector2(0f, 1f), Vector2.zero, new Vector2(arenaWidth, 18f));
        UITheme.SectionHeader(arenaHeading, "ARENA");
        mapCard = UITheme.NewCard(setup, maps[currentmap].name, "CHANGE", UITheme.ButtonStyle.Secondary, ChangeMap, MapCardHeight,
            null, false);
        UITheme.Place((RectTransform)mapCard.transform, new Vector2(0f, 1f), new Vector2(0f, -24f), new Vector2(arenaWidth, MapCardHeight));
        Image artFrame = UITheme.NewImage("Art", mapCard.transform, UITheme.Surface, UITheme.ControlRadius);
        UITheme.Stretch(artFrame.rectTransform);
        artFrame.rectTransform.offsetMin = new Vector2(6f, 6f);
        artFrame.rectTransform.offsetMax = new Vector2(-6f, -6f);
        artFrame.gameObject.AddComponent<Mask>().showMaskGraphic = true;
        artFrame.transform.SetAsFirstSibling();
        Image art = UITheme.NewImage("Thumbnail", artFrame.transform, Color.white, 0f);
        UITheme.Stretch(art.rectTransform);
        art.gameObject.AddComponent<AspectRatioFitter>().aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        Image shade = UITheme.NewImage("Caption Background", artFrame.transform, new Color(0.063f, 0.098f, 0.145f, 0.9f), 0f);
        UITheme.Row(shade.rectTransform, MapCardHeight - 52f, 46f);
        Text mapTitle = mapCard.transform.Find("Title").GetComponent<Text>();
        mapTitle.resizeTextForBestFit = true;
        mapTitle.resizeTextMinSize = 14;
        mapTitle.resizeTextMaxSize = UITheme.MenuHeadingSize;
        UITheme.Row(mapTitle.rectTransform, MapCardHeight - 48f, 38f, 0f, 0.7f);
        mapTitle.rectTransform.offsetMin = new Vector2(20f, mapTitle.rectTransform.offsetMin.y);
        Text mapChange = mapCard.transform.Find("Description").GetComponent<Text>();
        UITheme.Row(mapChange.rectTransform, MapCardHeight - 48f, 38f, 0.7f, 1f);
        mapChange.rectTransform.offsetMax = new Vector2(-22f, mapChange.rectTransform.offsetMax.y);
        mapChange.alignment = TextAnchor.MiddleRight;
        mapChange.color = UITheme.AccentText;

        // Rules and bots, side by side, each with a note on how the picked mode plays
        RectTransform groups = UITheme.NewRect("Groups", setup);
        UITheme.Place(groups, new Vector2(0f, 1f), new Vector2(arenaWidth + gap, 0f), new Vector2(groupWidth, groupHeight));
        Transform sliderRow = killsToWinSlider != null ? killsToWinSlider.transform.parent : null;
        Transform playersRow = maxPlayersSlider != null ? maxPlayersSlider.transform.parent : null;
        RectTransform rules = GroupColumn(groups, "RULES", 0f, half, RowOf(winByValue), sliderRow, playersRow);
        RectTransform bots = GroupColumn(groups, "BOTS", half + gap, half, RowOf(botsValue), RowOf(botSkillValue));
        rulesNote = GroupNote(rules, half);
        botsNote = GroupNote(bots, half);

        // The match's name
        if (roomnameField != null)
        {
            RectTransform card = UITheme.NewRect("Name Card", setup);
            UITheme.Place(card, new Vector2(0f, 1f), new Vector2(0f, -MapCardHeight - 40f), new Vector2(arenaWidth, 62f));
            Text caption = Caption(tabCreate.transform.Find("CreateTesxt"), "MATCH NAME");
            if (caption != null)
            {
                caption.transform.SetParent(card, false);
                UITheme.Row(caption.rectTransform, 0f, 18f);
            }
            roomnameField.transform.SetParent(card, false);
            UITheme.Row((RectTransform)roomnameField.transform, 22f, 40f);
            UITheme.StyleInput(roomnameField, "OPTIONAL");
            GamepadTextField.Attach(roomnameField, "Match name");
            roomnameField.navigation = new Navigation { mode = Navigation.Mode.Automatic };
            roomnameField.characterLimit = TextRules.MaxTitleLength;
            roomnameField.onValidateInput += (string current, int at, char c) => TextRules.AllowedInName(c) ? c : '\0';
        }

        RectTransform visibility = WideBlock(anchor, "Lobby visibility", index++, 62f);
        Text visibilityHeading = UITheme.NewText("Visibility heading", visibility, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.MiddleLeft);
        UITheme.SectionHeader(visibilityHeading, "LOBBY VISIBILITY");
        UITheme.Row(visibilityHeading.rectTransform, 0f, 22f, 0f, .31f);
        privateLobbyButton = UITheme.NewButton(visibility, "PRIVATE", UITheme.ButtonStyle.Secondary, () => SetCreateVisibility(true), UITheme.MenuHeadingSize, 42);
        publicLobbyButton = UITheme.NewButton(visibility, "PUBLIC", UITheme.ButtonStyle.Secondary, () => SetCreateVisibility(false), UITheme.MenuHeadingSize, 42);
        UITheme.Row((RectTransform)privateLobbyButton.transform, 24f, 38f, 0f, .20f);
        UITheme.Row((RectTransform)publicLobbyButton.transform, 24f, 38f, .21f, .41f);
        visibilityHint = UITheme.NewText("Visibility explanation", visibility, UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        UITheme.Row(visibilityHint.rectTransform, 24f, 38f, .43f, 1f);
        RefreshCreateVisibility();

        RectTransform actions = WideBlock(anchor, "Actions", index++, 80f);
        createSummary = UITheme.TextBand(actions, "Match Summary", "", UITheme.MenuLabelSize, UITheme.MutedText, 4f, 4f, 0f, 24f);
        createSummary.resizeTextForBestFit = true;
        createSummary.resizeTextMinSize = 11;
        createSummary.resizeTextMaxSize = UITheme.MenuLabelSize;
        Transform create = anchor.Find("Create");
        if (create != null)
        {
            create.SetParent(actions, false);
            UITheme.Row((RectTransform)create, 28f, 52f, 0.24f, 1f);
            UITheme.StyleButton(create.GetComponent<Button>(), UITheme.ButtonStyle.Primary, 22);
            Text label = create.GetComponentInChildren<Text>();
            if (label != null) label.text = "CREATE LOBBY";
        }
        Transform back = anchor.Find("Back");
        if (back != null)
        {
            back.SetParent(actions, false);
            UITheme.Row((RectTransform)back, 28f, 52f, 0f, 0.22f);
        }

        var children = new System.Collections.Generic.List<Transform>();
        foreach (Transform child in anchor) children.Add(child);
        Image panel = UITheme.NewImage("Match Setup", anchor, UITheme.Panel, UITheme.PanelRadius);
        createPanel = panel.rectTransform;
        UITheme.Size(panel, 774f, CreateWidth + CreatePadding * 2f);
        MakeDockedPanel(createPanel);
        VerticalLayoutGroup stack = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = UITheme.Space2;
        stack.padding = new RectOffset((int)CreatePadding, (int)CreatePadding, (int)CreatePadding, (int)CreatePadding);
        stack.childAlignment = TextAnchor.UpperLeft;
        stack.childControlWidth = stack.childControlHeight = false;
        stack.childForceExpandWidth = stack.childForceExpandHeight = false;
        foreach (Transform child in children) child.SetParent(createPanel, false);

        RefreshModeCards();
        RefreshMapCard();
        RefreshCreateGroups();
    }

    private void BuildModeGroup(Transform anchor, int index, params MatchMode[] modes)
    {
        RectTransform grid = WideBlock(anchor, "Modes", index, ModeCardHeight);
        GridLayoutGroup cells = grid.gameObject.AddComponent<GridLayoutGroup>();
        cells.cellSize = new Vector2((CreateWidth - 24f) / 4f, ModeCardHeight);
        cells.spacing = new Vector2(8f, 8f);
        cells.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        cells.constraintCount = 4;
        foreach (MatchMode matchMode in modes)
        {
            int mode = (int)matchMode;
            int picked = mode;
            modeCards[mode] = NewMatchModeCard(grid, matchMode, () => PickMode(picked), ModeCardHeight);
        }
    }

    // Shared with the live lobby's settings editor: one visual and semantic definition of a mode card.
    internal static Button NewMatchModeCard(Transform parent, MatchMode matchMode, UnityEngine.Events.UnityAction onClick, float height)
    {
        int mode = (int)matchMode;
        Button card = UITheme.NewCard(parent, modeNames[mode], modeBlurbs[mode], UITheme.ButtonStyle.Secondary, onClick, height, null, false, 18);
        string icon;
        switch ((MatchMode)mode)
        {
            case MatchMode.TeamDeathmatch: icon = "team"; break;
            case MatchMode.CapGrab: icon = "cap"; break;
            case MatchMode.TeamCapGrab: icon = "teamcap"; break;
            case MatchMode.GunGame: icon = "gun"; break;
            case MatchMode.Domination: icon = "domination"; break;
            case MatchMode.GoldenCap: icon = "gold"; break;
            case MatchMode.CapHeist: icon = "heist"; break;
            default: icon = "target"; break;
        }
        UITheme.AddCardIcon(card, icon, icon == "gold" ? UITheme.Reward : UITheme.AccentText);
        return card;
    }

    private const float GroupNoteHeight = 54f;
    private Text rulesNote, botsNote;

    private static Text GroupNote(RectTransform column, float width)
    {
        Text note = UITheme.NewText("Note", column, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.UpperLeft);
        note.horizontalOverflow = HorizontalWrapMode.Wrap;
        note.rectTransform.sizeDelta = new Vector2(width, GroupNoteHeight);
        return note;
    }

    // Only what matters for the picked mode and bot count: the mode's own rules under RULES, how bots
    // behave in it under BOTS, and BOT SKILL only while there are bots. (The score row's label and
    // Gun Game's hidden score slider are handled by RefreshWinBy.)
    private void RefreshCreateGroups()
    {
        bool teams = currentmode == (int)MatchMode.TeamDeathmatch || currentmode == (int)MatchMode.TeamCapGrab || currentmode == (int)MatchMode.Domination || currentmode == (int)MatchMode.CapHeist;
        bool caps = currentmode == (int)MatchMode.CapGrab || currentmode == (int)MatchMode.TeamCapGrab;
        if (rulesNote != null)
        {
            switch ((MatchMode)currentmode)
            {
                case MatchMode.TeamDeathmatch: rulesNote.text = "Two auto-balanced teams · no friendly fire"; break;
                case MatchMode.CapGrab: rulesNote.text = $"Only lethal capshots drop caps · caps vanish after {Manager.CapLifetime:0} s"; break;
                case MatchMode.GunGame: rulesNote.text = $"{GunGameRules.KillsPerStep} kills per gun form · then a snatch or shove kill wins · grenades don't count"; break;
                case MatchMode.TeamCapGrab: rulesNote.text = "Grab enemy caps to score · pick up a teammate's to deny"; break;
                case MatchMode.GoldenCap: rulesNote.text = "Hold the golden cap to score · eliminate or snatch its carrier"; break;
                case MatchMode.CapHeist: rulesNote.text = "Steal the enemy cap · your own cap must be home to score"; break;
                case MatchMode.Domination: rulesNote.text = $"Hold points A, B and C · each scores 1 a second · first to {DominationRules.ScoreToWin}"; break;
                default: rulesNote.text = "Every drone for itself · each kill scores"; break;
            }
        }
        if (botsNote != null)
        {
            botsNote.text = currentbots == 0 ? "Bots off: only players join"
                : teams ? "Bots fill both teams evenly and leave as players join"
                : caps ? "Bots chase nearby caps and leave as players join"
                : "Bots fill empty slots and leave as players join";
        }
        Transform skillRow = RowOf(botSkillValue);
        if (skillRow != null && botsNote != null) skillRow.gameObject.SetActive(currentbots > 0);
        RefreshCreateSummary();
    }

    // A block as wide as the create tab, at this place in its column
    private static RectTransform WideBlock(Transform anchor, string name, int index, float height)
    {
        RectTransform rect = UITheme.NewRect(name, anchor);
        rect.SetSiblingIndex(index);
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(CreateWidth, height);
        return rect;
    }

    private static void WideCaption(Transform anchor, int index, string caption)
    {
        RectTransform block = WideBlock(anchor, caption, index, 18f);
        Text text = UITheme.NewText("Text", block, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.LowerLeft);
        UITheme.SectionHeader(text, caption);
    }

    // A column of option rows under a heading, inside the create tab's groups block
    private static RectTransform GroupColumn(RectTransform parent, string caption, float x, float width, params Transform[] rows)
    {
        RectTransform column = UITheme.NewRect(caption, parent);
        column.anchorMin = new Vector2(0f, 0f);
        column.anchorMax = new Vector2(0f, 1f);
        column.pivot = new Vector2(0f, 1f);
        column.offsetMin = new Vector2(x, 0f);
        column.offsetMax = new Vector2(x + width, 0f);
        VerticalLayoutGroup stack = column.gameObject.AddComponent<VerticalLayoutGroup>();
        stack.spacing = 6f;
        stack.childAlignment = TextAnchor.UpperLeft;
        stack.childControlWidth = stack.childControlHeight = false;
        stack.childForceExpandWidth = stack.childForceExpandHeight = false;

        RectTransform head = UITheme.NewRect("Caption", column);
        head.sizeDelta = new Vector2(width, 18f);
        Text text = UITheme.NewText("Text", head, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.LowerLeft);
        UITheme.SectionHeader(text, caption);
        foreach (Transform row in rows)
        {
            if (row == null) continue;
            row.SetParent(column, false);
            ((RectTransform)row).sizeDelta = new Vector2(width, CreateRowHeight);
        }
        return column;
    }

    private void RefreshModeCards()
    {
        if (modeCards == null) return;
        for (int i = 0; i < modeCards.Length; i++) if (modeCards[i] != null) UITheme.SetSelected(modeCards[i], i == currentmode);
    }

    // The arena card: the map's name and thumbnail (Resources/MapThumbnails/<build index>)
    private void RefreshCreateSummary()
    {
        if (createSummary == null || maps == null || currentmap < 0 || currentmap >= maps.Length || maxPlayersSlider == null) return;
        string goal = currentWinBy == WinByTime ? matchMinutes + " MIN" : GunGamePicked ? "WEAPON LADDER" :
            (FixedObjectiveTarget > 0 ? FixedObjectiveTarget.ToString() : ScoreTargetText) + " " + (DominationPicked ? "POINTS" : ScoreWord);
        createSummary.text = $"{modeNames[currentmode]}  /  {maps[currentmap].name.ToUpperInvariant()}  /  {goal}  /  {Mathf.RoundToInt(maxPlayersSlider.value)} PLAYERS  /  {(currentbots == 0 ? "NO BOTS" : "UP TO " + currentbots + " BOTS")}";
    }

    private void RefreshMapCard()
    {
        RefreshCreateSummary();
        if (mapCard == null || maps == null || currentmap >= maps.Length) return;
        UITheme.SetCardText(mapCard, maps[currentmap].name);
        Image art = mapCard.transform.Find("Art/Thumbnail")?.GetComponent<Image>();
        if (art == null) return;
        Sprite thumb = UITheme.MapThumbnail(maps[currentmap].scene);
        art.sprite = thumb != null ? thumb : UITheme.Gradient(Vector2.left);
        art.color = thumb != null ? Color.white : UITheme.Surface;
        AspectRatioFitter fit = art.GetComponent<AspectRatioFitter>();
        fit.enabled = thumb != null;
        if (thumb != null) fit.aspectRatio = thumb.rect.width / thumb.rect.height;
        else UITheme.Stretch(art.rectTransform);
    }

    private static Transform RowOf(Text label) => label != null ? label.transform.parent : null;

    // A slider row in the create tab: label and readout above a full-width settings-style slider.
    private static void StyleSliderRow(RectTransform row, float height = RowHeight)
    {
        row.sizeDelta = new Vector2(ColumnWidth, height);
        Image background = row.GetComponent<Image>();
        UITheme.Round(background, UITheme.ControlRadius);
        if (background != null) background.color = UITheme.Surface;

        Text name = row.Find("Text")?.GetComponent<Text>();
        if (name != null)
        {
            UITheme.StyleText(name, UITheme.MenuLabelSize, UITheme.MutedText, TextAnchor.MiddleLeft);
            name.text = name.text.Trim();
            name.horizontalOverflow = HorizontalWrapMode.Overflow;
            UITheme.Row(name.rectTransform, 4f, 22f, 0f, 0.7f);
            name.rectTransform.offsetMin = new Vector2(16f, name.rectTransform.offsetMin.y);
        }

        Slider slider = row.GetComponentInChildren<Slider>(true);
        if (slider != null)
        {
            RectTransform control = (RectTransform)slider.transform;
            UITheme.Row(control, 28f, 20f);
            control.offsetMin = new Vector2(16f, control.offsetMin.y);
            control.offsetMax = new Vector2(-16f, control.offsetMax.y);
            UITheme.StyleSlider(slider);
        }

        Text value = row.Find("Value")?.GetComponent<Text>();
        if (value != null)
        {
            UITheme.StyleText(value, UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.MiddleRight);
            UITheme.SetFont(value, UITheme.FontRole.Data);
            UITheme.Row(value.rectTransform, 4f, 22f, 0.7f, 1f);
            value.rectTransform.offsetMax = new Vector2(-16f, value.rectTransform.offsetMax.y);
            value.horizontalOverflow = HorizontalWrapMode.Overflow;
        }
    }

    #endregion
}

// Keeps the main menu's columns clear of the left edge of the screen. They're placed from the middle
// of the screen, so on narrow screens (4:3 tablets and narrower) they slid to within a few units of
// the edge, the logo nearly touching it. Here they're nudged right just enough to keep a margin, and
// follow the window as it's resized.
public class MenuColumnMargin : MonoBehaviour
{
    // The leftmost thing in a column (the logo, wider than the column), from the middle of the screen
    private const float ColumnLeft = -706f;
    private const float MinMargin = 80f;

    private RectTransform canvas;
    private RectTransform[] tabs;
    private float[] homeX;
    private float shownShift = -1f;

    public static void Attach(Transform canvas, params GameObject[] tabs)
    {
        if (canvas == null || canvas.GetComponent<MenuColumnMargin>() != null) return;
        MenuColumnMargin margin = canvas.gameObject.AddComponent<MenuColumnMargin>();
        margin.canvas = (RectTransform)canvas;
        margin.tabs = new RectTransform[tabs.Length];
        margin.homeX = new float[tabs.Length];
        for (int i = 0; i < tabs.Length; i++)
        {
            if (tabs[i] == null) continue;
            margin.tabs[i] = (RectTransform)tabs[i].transform;
            margin.homeX[i] = margin.tabs[i].anchoredPosition.x;
        }
    }

    private void LateUpdate()
    {
        float shift = Mathf.Max(0f, MinMargin - (canvas.rect.width / 2f + ColumnLeft));
        if (Mathf.Approximately(shift, shownShift)) return;
        shownShift = shift;
        for (int i = 0; i < tabs.Length; i++)
        {
            if (tabs[i] == null) continue;
            tabs[i].anchoredPosition = new Vector2(homeX[i] + shift, tabs[i].anchoredPosition.y);
        }
    }
}
