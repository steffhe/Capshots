using System.Collections.Generic;
using System.Collections;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

// The main menu's front page, rearranged at runtime on top of the scene's column:
//  - A top bar (the "Menu Chrome", kept inside the safe area): the wordmark and PLAY / CO-OP /
//    CUSTOMIZE / SETTINGS / FRIENDS tabs (FRIENDS is a docked panel like CO-OP, Launcher.Friends, tagged with
//    waiting requests or friends online), an amber IN DEVELOPMENT tag under CO-OP, and a gold NEW tag on Customize while there are hats unlocked since it was last
//    opened; the player's profile (tier-coloured level badge, editable name, XP bar, and below them
//    Launcher.ProfileCard's look, friend tag, friends online, stats, recent form and sync) and the next cosmetic unlock
//    on the right; input hints and the build's version along the bottom, and above them the update
//    banner when a newer release is out (Launcher.UpdateCheck).
//  - QUICK PLAY first, the only primary (cyan) card; for a new player (MenuRules.FirstSession) the
//    primary card is the Range Tutorial, then Play vs Bots, with Quick Play as an ordinary card, and
//    once they're past that a one-time dialog offers Quick Play. Under it Create Match and Join Match with
//    short descriptions, then the offline Shooting Range and Practice vs Bots, then Quit (hidden in
//    a browser by MainMenu). Co-op / Outbreak isn't on this page: it has its own CO-OP tab in the top
//    bar (tagged IN DEVELOPMENT), so the front page stays about PvP for new players.
//  - A controller starts on Quick Play (MenuNavigation), B goes back from the other tabs, and LT / RT
//    switch between PLAY, CO-OP, CUSTOMIZE, SETTINGS and FRIENDS.
// The scene's own column buttons (Room List, Create, the copies made by CreateColumnButton) are
// kept, inactive, under "Templates": the Settings and Customize panels are built from copies of them.
public partial class Launcher
{
    public static Launcher Instance { get; private set; }

    private const float HomeWidth = 440f;
    private const float QuickPlayHeight = 104f;
    private const float HomeCardHeight = 76f;

    private Button quickPlayButton;
    private Button rangeButton;
    private Button editNameButton, careerButton;
    private RectTransform menuChrome, mobileHomeAnchor, mobileWordmark;
    // The loading screen carries its own wordmark: the top bar's stays hidden under it, through its
    // fade-out too, and comes in once it has gone, so a return to the menu never shows two logos
    private CanvasGroup brandGroup;
    private UITheme.Tabs topNav;
    private Image newCosmeticsTag, friendsTag;
    private int friendsTagState = -1;
    private RectTransform profileCard;
    private Text levelBadge;
    private Image unlockChip;
    private Text unlockText;
    private MenuInputHints menuHints;
    // Which screen the chrome was last set up for (see MenuScreen), so Update only changes it on a change
    private int shownScreen = -2;
    // The first-visit welcome dialog, while it's open
    private MenuDialog welcome;
    private const string RangeWelcomeSeenKey = "range.welcomeSeen";

    private void BuildHome()
    {
        Transform anchor = tabMain != null ? tabMain.transform.Find("Anchor") : null;
        if (anchor == null) return;

        // Every scene button but Quit goes to an inactive holder: new cards take their place
        RectTransform templates = UITheme.NewRect("Templates", tabMain.transform);
        templates.gameObject.SetActive(false);
        Button quit = null;
        var children = new List<Transform>();
        foreach (Transform child in anchor) children.Add(child);
        foreach (Transform child in children)
        {
            Button button = child.GetComponent<Button>();
            if (button == null) continue;
            Text label = button.GetComponentInChildren<Text>(true);
            if (label != null && label.text.ToUpperInvariant().Contains("QUIT")) quit = button;
            else child.SetParent(templates, false);
        }

        Transform logo = anchor.Find("Logo");
        if (logo != null) logo.gameObject.SetActive(false);
        mobileHomeAnchor = (RectTransform)anchor;
        if (UITheme.IsPhone)
        {
            var layout = anchor.GetComponent<VerticalLayoutGroup>();
            if (layout != null) layout.spacing = 8f;
        }
        int index = 0;
        float headingHeight = UITheme.IsPhone ? 56f : 76f;
        RectTransform heading = ColumnBlock(tabMain, "Play Heading", index++, headingHeight);
        heading.sizeDelta = new Vector2(HomeWidth, headingHeight);
        if (!UITheme.IsPhone) UITheme.TextBand(heading, "Caption", "MULTIPLAYER ARENA", UITheme.MenuCaptionSize, UITheme.AccentText, 0f, 0f, 0f, 20f);
        Text playTitle = UITheme.TextBand(heading, "Title", "PLAY", UITheme.MenuDisplaySize, UITheme.TextColor, 0f, 0f, UITheme.IsPhone ? 0f : 20f, 56f);
        UITheme.SetFont(playTitle, UITheme.FontRole.Display);

        AddRejoinCard(anchor, ref index);
        // A new player's primary card leads them in: the tutorial, then an easy match vs bots, then Quick Play
        LifetimeStats lifetime = myProfile.stats ?? new LifetimeStats();
        bool drilled = myProfile.completedRangeDrill;
        if (!myProfile.newPlayerFlow && lifetime.matches == 0)
        {
            myProfile.newPlayerFlow = true;
            Data.SaveProfile(myProfile);
        }
        MenuRules.FirstSession stage = MenuRules.FirstSessionStage(myProfile.newPlayerFlow, drilled, lifetime.matches, lifetime.wins, lifetime.secondsPlayed);
        if (stage == MenuRules.FirstSession.Tutorial)
            quickPlayButton = rangeButton = HomeCard(anchor, ref index, "Range Tutorial", "Start here: shoot, move and grab caps",
                UITheme.ButtonStyle.Primary, () => StartPractice(true), QuickPlayHeight, 30);
        else if (stage == MenuRules.FirstSession.Bots)
            quickPlayButton = HomeCard(anchor, ref index, "Play vs Bots", "An easy warm-up match, offline",
                UITheme.ButtonStyle.Primary, Practice, QuickPlayHeight, 30);
        else
            quickPlayButton = HomeCard(anchor, ref index, "Quick Play", "Jump into a match, or start one with bots",
                UITheme.ButtonStyle.Primary, Join, QuickPlayHeight, 30);
        if (stage != MenuRules.FirstSession.Ready)
            HomeCard(anchor, ref index, "Quick Play", "Jump into a match with other players", UITheme.ButtonStyle.Secondary, Join, HomeCardHeight);

        HomeCard(anchor, ref index, "Create Match", "Host a lobby with your own rules", UITheme.ButtonStyle.Secondary, TabOpenCreate, HomeCardHeight);
        HomeCard(anchor, ref index, "Join Match", "Browse open matches or enter a room code", UITheme.ButtonStyle.Secondary, TabOpenRooms, HomeCardHeight);

        if (stage != MenuRules.FirstSession.Tutorial)
            rangeButton = HomeCard(anchor, ref index, drilled ? "Shooting Range" : "Range Tutorial",
                drilled ? "Warm up offline" : "Learn to shoot, move and grab caps", UITheme.ButtonStyle.Secondary, () => StartPractice(true), HomeCardHeight);
        if (stage != MenuRules.FirstSession.Bots)
            HomeCard(anchor, ref index, "Practice", "Offline match vs bots", UITheme.ButtonStyle.Secondary, Practice, HomeCardHeight);

        if (quit != null)
        {
            quit.transform.SetAsLastSibling();
            ((RectTransform)quit.transform).sizeDelta = new Vector2(HomeWidth, 48f);
        }

        // Left out of controller navigation: JOIN next to it opens the code picker
        if (joinCodeField != null) joinCodeField.navigation = new Navigation { mode = Navigation.Mode.None };
        WireHomeNavigation(anchor);
        MenuNavigation.Home = quickPlayButton;
        MenuNavigation.Focus(quickPlayButton);
    }

    private Button HomeCard(Transform anchor, ref int index, string title, string description, UITheme.ButtonStyle style, UnityAction onClick, float height, int titleSize = UITheme.MenuHeadingSize, bool essential = false)
    {
        // On a phone the cards keep just their titles (they say what they do), unless the line matters (rejoin)
        if (UITheme.IsPhone && !essential)
        {
            description = null;
            height = style == UITheme.ButtonStyle.Primary ? 82f : 60f;
        }
        Button card = UITheme.NewCard(anchor, title, description, style, onClick, height, null, true, titleSize);
        string kind = style == UITheme.ButtonStyle.Primary || title == "Quick Play" ? "play" :
            title == "Create Match" ? "create" : title == "Join Match" || title == "Rejoin Match" ? "join" :
            title == "Practice" ? "practice" : "target";
        UITheme.AddCardIcon(card, kind, style == UITheme.ButtonStyle.Primary ? UITheme.AccentInk : UITheme.AccentText);
        card.transform.SetSiblingIndex(index++);
        ((RectTransform)card.transform).sizeDelta = new Vector2(HomeWidth, height);
        return card;
    }

    // The last button of each home row: right from there goes over to the profile card
    private readonly List<Selectable> homeRowEnds = new List<Selectable>();

    // Rebuilt when a home card appears or goes (the rejoin offer), so no move points at a hidden one
    private void RewireHomeNavigation()
    {
        if (quickPlayButton != null) WireHomeNavigation(quickPlayButton.transform.parent);
        WireProfileCardNavigation();
    }

    // A controller's way round the front page, set out by hand: the column goes row by row, left
    // and right move along a row, up from the first row reaches the top bar's tabs, and right from
    // the end of a row goes over to the profile card (WireProfileCardNavigation)
    private void WireHomeNavigation(Transform anchor)
    {
        if (anchor == null) return;
        homeRowEnds.Clear();
        var rows = new List<List<Selectable>>();
        foreach (Transform child in anchor)
        {
            if (!child.gameObject.activeSelf) continue;
            var row = new List<Selectable>();
            Selectable own = child.GetComponent<Selectable>();
            if (own != null) row.Add(own);
            else
            {
                foreach (Transform inner in child)
                {
                    Selectable s = inner.GetComponent<Selectable>();
                    if (s != null && inner.gameObject.activeSelf) row.Add(s);
                }
            }
            row.RemoveAll(s => s.navigation.mode == Navigation.Mode.None);
            if (row.Count > 0) rows.Add(row);
        }
        if (rows.Count == 0) return;

        Selectable top = topNav != null && topNav.Buttons.Count > 0 ? topNav.Buttons[0] : editNameButton;
        for (int i = 0; i < rows.Count; i++)
        {
            for (int j = 0; j < rows[i].Count; j++)
            {
                Navigation nav = new Navigation { mode = Navigation.Mode.Explicit, wrapAround = false };
                nav.selectOnUp = i > 0 ? rows[i - 1][Mathf.Min(j, rows[i - 1].Count - 1)] : top;
                if (i < rows.Count - 1) nav.selectOnDown = rows[i + 1][Mathf.Min(j, rows[i + 1].Count - 1)];
                if (j > 0) nav.selectOnLeft = rows[i][j - 1];
                if (j < rows[i].Count - 1) nav.selectOnRight = rows[i][j + 1];
                rows[i][j].navigation = nav;
            }
            homeRowEnds.Add(rows[i][rows[i].Count - 1]);
        }
    }

    #region Top bar

    // The chrome over every main menu screen: built empty early (the profile card goes in it), and
    // filled and raised above the Settings and Customize panels once those exist
    private RectTransform MenuChrome()
    {
        if (menuChrome == null) menuChrome = UITheme.NewSafeArea(tabMain.transform.parent, "Menu Chrome");
        return menuChrome;
    }

    private void BuildMenuChrome()
    {
        Transform canvas = tabMain.transform.parent;
        RectTransform chrome = MenuChrome();
        chrome.SetAsLastSibling();

        // A dark band behind the top bar, over the bright sky, behind everything else
        Image shade = UITheme.NewGradient(canvas, Vector2.up, new Color(UITheme.Backdrop.r, UITheme.Backdrop.g, UITheme.Backdrop.b, 0.85f), 170f);
        Transform sidebar = canvas.Find("Sidebar");
        shade.transform.SetSiblingIndex(sidebar != null ? sidebar.GetSiblingIndex() + 1 : 0);

        Sprite wordmark = Resources.Load<Sprite>("UI/CapshotsWordmark");
        if (wordmark != null)
        {
            Image brand = UITheme.NewImage("Wordmark", chrome, Color.white, 0f);
            brand.sprite = wordmark;
            brand.preserveAspect = true;
            UITheme.Place(brand.rectTransform, new Vector2(0f, 1f), new Vector2(48f, -28f), new Vector2(210f, 44f));
        }
        else
        {
            Text brand = UITheme.NewText("Wordmark", chrome, UITheme.MenuTitleSize, UITheme.TextColor, TextAnchor.MiddleLeft);
            UITheme.SetFont(brand, UITheme.FontRole.Display);
            brand.text = "CAPSHOTS";
            UITheme.Place(brand.rectTransform, new Vector2(0f, 1f), new Vector2(48f, -28f), new Vector2(210f, 44f));
        }
        mobileWordmark = chrome.Find("Wordmark") as RectTransform;
        brandGroup = mobileWordmark.gameObject.AddComponent<CanvasGroup>();
        brandGroup.interactable = brandGroup.blocksRaycasts = false;
        brandGroup.alpha = LoadingScreen.Covering ? 0f : 1f;
        topNav = UITheme.NewTabs(chrome, new[] { "PLAY", "CO-OP", "CUSTOMIZE", "SETTINGS", "FRIENDS" }, OnTopNav, false, UITheme.MenuBodySize);
        UITheme.Place(topNav.Root, new Vector2(0f, 1f), new Vector2(292f, -28f), new Vector2(760f, 44f));
        topNav.Select(0, false);
        for (int i = 0; i < topNav.Buttons.Count; i++)
        {
            topNav.Buttons[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnLeft = i > 0 ? topNav.Buttons[i - 1] : null,
                selectOnRight = i < topNav.Buttons.Count - 1 ? (Selectable)topNav.Buttons[i + 1] : (Selectable)careerButton ?? editNameButton,
            };
        }
        // Under the CO-OP tab, centred (in its corner it would cover the short label)
        UITheme.NewTag(topNav.Buttons[CoopTab].transform, "IN DEVELOPMENT", UITheme.Warning, UITheme.AccentInk, new Vector2(0.5f, 0f), new Vector2(0f, -22f));
        newCosmeticsTag = UITheme.NewTag(topNav.Buttons[CustomizeTab].transform, "NEW", UITheme.Reward, UITheme.AccentInk, new Vector2(1f, 1f), new Vector2(6f, 2f));
        newCosmeticsTag.gameObject.SetActive(false);
        // Friend requests waiting (cyan), or friends online (mint)
        friendsTag = UITheme.NewTag(topNav.Buttons[FriendsTab].transform, "", UITheme.Accent, UITheme.AccentInk, new Vector2(1f, 1f), new Vector2(6f, 2f));
        friendsTag.gameObject.SetActive(false);
        if (editNameButton != null)
        {
            editNameButton.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = (Selectable)careerButton ?? topNav.Buttons[topNav.Buttons.Count - 1], selectOnDown = quickPlayButton };
        if (careerButton != null)
            careerButton.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnLeft = topNav.Buttons[topNav.Buttons.Count - 1], selectOnRight = editNameButton, selectOnDown = quickPlayButton };
        }
        WireHomeNavigation(tabMain.transform.Find("Anchor"));
        WireProfileCardNavigation();

        menuHints = MenuInputHints.Add(chrome);
        UITheme.Place(menuHints.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(-28f, 40f), new Vector2(1000f, 24f));

        Text version = UITheme.NewText("Version", chrome, UITheme.MenuCaptionSize, new Color(1f, 1f, 1f, 0.35f), TextAnchor.LowerRight);
        UITheme.Place(version.rectTransform, new Vector2(1f, 0f), new Vector2(-28f, 14f), new Vector2(300f, 20f));
        string number = Application.version;
        version.text = string.IsNullOrEmpty(number) ? "" : char.IsDigit(number[0]) ? "v" + number : number;

        BuildUpdateBanner(chrome);

        RefreshProfileCard();
        shownScreen = -2;
    }

    private void RefreshFriendsTag()
    {
        if (friendsTag == null) return;
        int requests = Friends.Incoming.Count, online = Friends.OnlineCount;
        int state = requests > 0 ? 1000 + requests : online;
        if (state == friendsTagState) return;
        friendsTagState = state;
        friendsTag.gameObject.SetActive(state > 0);
        if (state == 0) return;
        friendsTag.color = requests > 0 ? UITheme.Accent : UITheme.Success;
        UITheme.SetTag(friendsTag, requests > 0 ? requests + " NEW" : online + " ON");
    }

    // CloudProfile merged in progress from another device, or started a fresh guest profile
    internal void CloudProfileChanged()
    {
        if (usernameField != null) usernameField.SetTextWithoutNotify(myProfile.username);
        RefreshProfileCard();
        if (careerPanel != null && careerPanel.gameObject.activeSelf) RefreshCareer();
    }

    // CloudProfile's one-time nudge for a guest with a few levels to lose
    internal void OfferAccount()
    {
        MenuDialog.Open("Keep your progress safe", "You're playing as a guest, so your level, caps and stats are saved on this device only. Create an account to keep them and play on your other devices.",
            "CREATE ACCOUNT", UITheme.ButtonStyle.Primary, () => { if (settingsMenu != null) settingsMenu.OpenAccount(); }, "LATER");
    }

    // Menu screens: -1 none (welcome, loading), 0 home, 1 Customize, 2 Settings, 3 the room list or
    // create tab (under PLAY), 4 the co-op tab, 5 the friends tab
    private const int CoopScreen = 4, FriendsScreen = 5, CareerScreen = 6;
    // The top bar's tabs, in order
    private const int PlayTab = 0, CoopTab = 1, CustomizeTab = 2, SettingsTab = 3, FriendsTab = 4;

    // For Telemetry: the home screen (its one-time consent prompt) and Customize (its frame rate sample)
    internal bool OnHomeScreen => MenuScreen() == 0;
    internal bool InCustomize => MenuScreen() == 1;

    private int MenuScreen()
    {
        if (welcome != null || LoadingScreen.Visible) return -1;
        if (customizeMenu != null && customizeMenu.IsOpen) return 1;
        if (settingsMenu != null && settingsMenu.IsOpen) return 2;
        if (careerPanel != null && careerPanel.gameObject.activeSelf) return CareerScreen;
        if (tabMain != null && tabMain.activeSelf) return 0;
        if (tabCoop != null && tabCoop.activeSelf) return CoopScreen;
        if (tabFriends != null && tabFriends.activeSelf) return FriendsScreen;
        if ((tabRooms != null && tabRooms.activeSelf) || (tabCreate != null && tabCreate.activeSelf)) return 3;
        return -1;
    }

    // The top bar tab that's lit on a screen (the room list and create tab count as PLAY)
    private static int TabForScreen(int screen) =>
        screen == CoopScreen ? CoopTab : screen == FriendsScreen ? FriendsTab : screen == 1 ? CustomizeTab : screen == 2 ? SettingsTab : PlayTab;

    private void OnTopNav(int tab)
    {
        int screen = MenuScreen();
        if (tab == TabForScreen(screen) && screen != 3 && screen != CareerScreen) return;
        if (customizeMenu != null && customizeMenu.IsOpen) customizeMenu.Close();
        if (settingsMenu != null && settingsMenu.IsOpen) settingsMenu.Close();
        if (tab == CoopTab)
        {
            OpenCoop();
            return;
        }
        if (tab == FriendsTab)
        {
            OpenFriends();
            return;
        }
        if (tab == PlayTab || !tabMain.activeSelf) TabOpenMain();
        if (tab == CustomizeTab && customizeMenu != null) customizeMenu.Open();
        if (tab == SettingsTab && settingsMenu != null) settingsMenu.Open();
    }

    // Shows what belongs to this screen: the profile and next unlock on the home page only, the
    // tab that's open, and the hints for it
    private void ApplyMenuScreen(int screen)
    {
        shownScreen = screen;
        if (menuChrome == null) return;
        menuChrome.gameObject.SetActive(screen >= 0);
        if (screen < 0) return;
        bool home = screen == 0;
        if (topNav != null) topNav.Select(TabForScreen(screen), false);
        if (profileCard != null) profileCard.gameObject.SetActive(home);
        RefreshUpdateBanner();
        if (unlockChip != null) unlockChip.gameObject.SetActive(home && unlockText != null && unlockText.text.Length > 0);
        if (challengesCard != null)
        {
            challengesCard.gameObject.SetActive(home);
            if (home) RefreshChallengesCard();
            else challengesNew = false;
        }
        if (topNav != null)
        {
            // Down from the top bar goes into the open screen: Quick Play, or the first button of the
            // panel (Create, Join or Co-op: its map), which a controller starts on if nothing in it is asked for
            Selectable entry = home ? quickPlayButton
                : screen == CareerScreen ? careerBack
                : tabCoop != null && tabCoop.activeSelf && coopMapButton != null ? coopMapButton
                : screen == FriendsScreen && friendsMenu != null ? friendsMenu.Entry : MenuNavigation.FirstOnScreen(menuChrome);
            foreach (Button b in topNav.Buttons)
            {
                Navigation nav = b.navigation;
                nav.selectOnDown = entry;
                b.navigation = nav;
            }
            if (editNameButton != null)
            {
                Navigation nav = editNameButton.navigation;
                nav.selectOnDown = entry;
                editNameButton.navigation = nav;
            }
            // On the home page the pencil leads down into the profile card's lower row instead
            if (home) RewireHomeNavigation();
            Selectable current = MenuNavigation.Current;
            if (screen >= 3 && entry != null && (current == null || !MenuNavigation.Usable(current.gameObject) || current.transform.IsChildOf(menuChrome))) MenuNavigation.Focus(entry);
        }
        if (menuHints == null) return;
        var select = new MenuInputHints.Hint("ENTER", "A", "SELECT");
        var back = new MenuInputHints.Hint("ESC", "B", "BACK");
        var pages = new MenuInputHints.Hint("", "LT / RT", "MENU");
        if (home) menuHints.Set(select, pages);
        else if (screen == 1 || screen == 2) menuHints.Set(select, new MenuInputHints.Hint("", "LB / RB", "TABS"), pages, back);
        else menuHints.Set(select, pages, back);
    }

    #endregion

    // Once, after a new player's warm-up vs bots (MenuRules.FirstSession): suggest playing people
    private IEnumerator OfferQuickPlay()
    {
        if (myProfile.offeredQuickPlay || !myProfile.newPlayerFlow) yield break;
        LifetimeStats lifetime = myProfile.stats ?? new LifetimeStats();
        if (lifetime.matches == 0 || MenuRules.FirstSessionStage(true, myProfile.completedRangeDrill, lifetime.matches, lifetime.wins, lifetime.secondsPlayed) != MenuRules.FirstSession.Ready) yield break;
        yield return new WaitForSecondsRealtime(0.8f);
        while (this != null && tabMain != null && (MenuDialog.IsOpen || LoadingScreen.Visible || starting || !tabMain.activeInHierarchy)) yield return null;
        if (this == null || tabMain == null || myProfile.offeredQuickPlay) yield break;
        myProfile.offeredQuickPlay = true;
        Data.SaveProfile(myProfile);
        MenuDialog.Open(lifetime.wins > 0 ? "Nice win!" : "Warmed up?",
            "You've got the basics. Quick Play puts you in a match with other players, with bots filling any empty places.",
            "QUICK PLAY", UITheme.ButtonStyle.Primary, Join, "LATER");
    }

    // First visit: a welcome dialog to choose a username and/or a recommendation to try the shooting
    // range first. A MenuDialog with its own buttons (it closes only once the name is valid); the
    // menu underneath can't be used until it's done.
    private bool ShowWelcome(bool needsName, bool offerRange, string inviteCode)
    {
        if (tabMain == null || quickPlayButton == null || (needsName && usernameField == null)) return false;

        string message = needsName
            ? $"Choose the name other players will see (up to {TextRules.MaxNameLength} characters). You can change it later from your profile."
            : "Learn aiming, gun forms, movement, grenades and cap pickups in the offline tutorial before your first match.";
        welcome = MenuDialog.Open(needsName ? "Welcome to Capshots" : "Try the shooting range", message,
            null, UITheme.ButtonStyle.Primary, null, null, null, 620f, false);
        Transform content = welcome.Content;

        InputField nameInput = null;
        Text error = null;
        Button randomName = null;
        if (needsName)
        {
            Image field = UITheme.NewImage("Username", content, UITheme.Field, 8f);
            field.raycastTarget = true;
            UITheme.Size(field, 52f);
            nameInput = field.gameObject.AddComponent<InputField>();
            nameInput.targetGraphic = field;
            nameInput.textComponent = UITheme.NewText("Text", field.transform, UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleLeft);
            nameInput.placeholder = UITheme.NewText("Placeholder", field.transform, UITheme.MenuHeadingSize, UITheme.MutedText, TextAnchor.MiddleLeft);
            nameInput.characterLimit = TextRules.MaxNameLength;
            nameInput.onValidateInput += (current, at, c) => TextRules.AllowedInName(c) ? c : '\0';
            UITheme.StyleInput(nameInput, "YOUR USERNAME");
            GamepadTextField.Attach(nameInput, "Your username");

            error = UITheme.NewLabel(content, "", UITheme.MenuLabelSize, UITheme.DangerText, TextAnchor.MiddleLeft, 22f);
            nameInput.onValueChanged.AddListener(_ => error.text = "");
            // A made-up name, so the dialog can be finished with only a controller
            InputField input = nameInput;
            randomName = UITheme.NewButton(content, "RANDOM NAME", UITheme.ButtonStyle.Ghost, () => input.text = RandomUsername(), UITheme.MenuLabelSize, 40f);
        }

        void Complete(bool startRange)
        {
            if (nameInput != null)
            {
                string name = TextRules.CleanName(nameInput.text);
                if (name.Length == 0 || string.Equals(name, ProfileData.DefaultUsername, System.StringComparison.OrdinalIgnoreCase))
                {
                    error.text = "Choose a username to continue.";
                    nameInput.Select();
                    nameInput.ActivateInputField();
                    return;
                }
                myProfile.username = name;
                usernameField.SetTextWithoutNotify(name);
                Data.SaveProfile(myProfile);
                RefreshProfileCard();
            }
            if (offerRange)
            {
                PlayerPrefs.SetInt(RangeWelcomeSeenKey, 1);
                PlayerPrefs.Save();
            }

            MenuDialog dialog = welcome;
            welcome = null;
            if (dialog != null) dialog.Close();
            TabOpenMain();
            if (startRange) StartPractice(true);
            else if (inviteCode != null) StartCoroutine(JoinInvite(inviteCode));
        }

        // The recommendation: a card that starts the range tutorial, tagged in mint
        Button range = null;
        if (offerRange)
        {
            Text heading = UITheme.NewLabel(content, "", UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.MiddleLeft, 24f);
            UITheme.SectionHeader(heading, "NEW HERE?");
            range = UITheme.NewCard(content, "Shooting Range", "Offline tutorial: aiming, capshots and caps", UITheme.ButtonStyle.Secondary,
                () => Complete(true), 84f, null, true, UITheme.MenuHeadingSize);
            UITheme.NewTag(range.transform, "RECOMMENDED", UITheme.Success, UITheme.AccentInk, new Vector2(1f, 1f), new Vector2(-48f, -10f));
        }

        Button play = UITheme.NewButton(content, inviteCode != null ? "JOIN MATCH" : "LET'S PLAY",
            offerRange ? UITheme.ButtonStyle.Secondary : UITheme.ButtonStyle.Primary, () => Complete(false), UITheme.MenuBodySize, 56f);
        if (nameInput != null) nameInput.onSubmit.AddListener(_ => { if (!offerRange) Complete(false); });

        // Navigation stays inside the dialog (MenuNavigation's modal scope); top to bottom
        Selectable first = nameInput != null ? nameInput : (Selectable)range;
        Selectable belowName = randomName != null ? randomName : range != null ? range : (Selectable)play;
        if (nameInput != null)
            nameInput.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnDown = belowName };
        if (randomName != null)
            randomName.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = nameInput, selectOnDown = range != null ? range : play };
        if (range != null)
            range.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = randomName != null ? randomName : (Selectable)nameInput, selectOnDown = play };
        play.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = range != null ? range : randomName != null ? randomName : (Selectable)nameInput };

        TabCloseAll();
        MenuNavigation.Focus(range != null ? range : first != null ? first : play);
        return true;
    }
    #region Profile card

    // The level badge, the name (with a pencil button to edit it), level and an XP bar, top right, then
    // the lower rows (Launcher.ProfileCard); under it the level the next hat or face unlocks at
    private void BuildProfileCard()
    {
        Transform profile = tabMain.transform.Find("Profile");
        if (profile == null || usernameField == null) return;
        RectTransform chrome = MenuChrome();

        Image cardImage = UITheme.NewImage("Profile Card", chrome, UITheme.Panel, UITheme.PanelRadius);
        UITheme.PanelChrome(cardImage, false);
        profileCard = cardImage.rectTransform;
        UITheme.Place(profileCard, new Vector2(1f, 1f), new Vector2(-32f, -24f), new Vector2(ProfileCardWidth, ProfileCardHeight));

        Image badge = UITheme.NewImage("Badge", profileCard, UITheme.Accent, UITheme.ControlRadius);
        UITheme.Place(badge.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -16f), new Vector2(70f, 70f));
        levelBadge = UITheme.NewText("Level", badge.transform, 30, UITheme.AccentInk, TextAnchor.MiddleCenter);
        UITheme.SetFont(levelBadge, UITheme.FontRole.Data);
        cardImage.raycastTarget = true;
        careerButton = MiniButton(cardImage, OpenCareer);
        careerButton.targetGraphic = cardImage;

        RectTransform content = UITheme.NewRect("Content", profileCard);
        UITheme.Stretch(content);
        content.anchorMin = new Vector2(0f, 1f);
        content.offsetMin = new Vector2(102f, -88f);
        content.offsetMax = new Vector2(-16f, -10f);

        // The name reads as a name, not a form field: no box until pointed at or typed in
        RectTransform field = (RectTransform)usernameField.transform;
        field.SetParent(content, false);
        UITheme.Row(field, 0f, 34f);
        field.offsetMin = new Vector2(-8f, field.offsetMin.y);
        field.offsetMax = new Vector2(-40f, field.offsetMax.y);
        UITheme.StyleInput(usernameField, "ENTER YOUR NAME", 26);
        GamepadTextField.Attach(usernameField, "Your name");
        ColorBlock colors = usernameField.colors;
        colors.normalColor = new Color(1f, 1f, 1f, 0f);
        colors.highlightedColor = UITheme.Field;
        usernameField.colors = colors;
        // Left out of controller navigation: the pencil button next to it edits it
        usernameField.navigation = new Navigation { mode = Navigation.Mode.None };
        // As long as everyone else will see it, and no tag brackets (TextRules)
        usernameField.characterLimit = TextRules.MaxNameLength;
        usernameField.onValidateInput += (string current, int at, char c) => TextRules.AllowedInName(c) ? c : '\0';
        // A click on the name opens the profile. The pencil enables direct editing.
        CanvasGroup editHit = field.gameObject.AddComponent<CanvasGroup>();
        editHit.blocksRaycasts = false;
        usernameField.onEndEdit.AddListener(_ =>
        {
            editHit.blocksRaycasts = false;
            VerifyUsername();
            usernameField.text = myProfile.username;
            Data.SaveProfile(myProfile);
        });

        Button pencil = PencilButton(content);
        editNameButton = pencil;
        pencil.onClick.AddListener(() =>
        {
            editHit.blocksRaycasts = true;
            usernameField.Select();
            usernameField.ActivateInputField();
        });

        // The scene's own caption isn't needed: the name speaks for itself
        Transform caption = profile.Find("ProfileText");
        if (caption != null) caption.gameObject.SetActive(false);

        levelText = profile.Find("Level")?.GetComponent<Text>();
        if (levelText != null)
        {
            levelText.transform.SetParent(content, false);
            UITheme.StyleText(levelText, 15, UITheme.AccentText, TextAnchor.MiddleLeft);
            UITheme.Row(levelText.rectTransform, 40f, 22f, 0f, 0.5f);
        }

        xpText = profile.Find("XP")?.GetComponent<Text>();
        if (xpText != null)
        {
            xpText.transform.SetParent(content, false);
            UITheme.StyleText(xpText, 15, UITheme.MutedText, TextAnchor.MiddleRight);
            UITheme.Row(xpText.rectTransform, 40f, 22f, 0.5f, 1f);
        }

        Image track = UITheme.NewImage("XP Bar", content, UITheme.Track, 3f);
        UITheme.Row(track.rectTransform, 68f, 8f);
        Image fill = UITheme.NewImage("Fill", track.transform, UITheme.Accent, 3f);
        xpFill = fill.rectTransform;
        UITheme.Stretch(xpFill);
        BuildProfileExtras(profileCard, badge);

        // The next unlock: a gold star (unlocks are gold) and the level
        unlockChip = UITheme.NewImage("Next Unlock", chrome, UITheme.Panel, UITheme.ControlRadius);
        UITheme.Place(unlockChip.rectTransform, new Vector2(1f, 1f), new Vector2(-32f, -UnlockChipTop), new Vector2(ProfileCardWidth, 34f));
        Image star = UITheme.NewImage("Star", unlockChip.transform, UITheme.Reward, 0f);
        star.sprite = UITheme.RewardStar;
        star.preserveAspect = true;
        UITheme.Place(star.rectTransform, new Vector2(0f, 0.5f), new Vector2(14f, 0f), new Vector2(18f, 18f));
        unlockText = UITheme.NewText("Text", unlockChip.transform, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        Button rewards = unlockChip.gameObject.AddComponent<Button>();
        rewards.targetGraphic = unlockChip;
        rewards.navigation = new Navigation { mode = Navigation.Mode.None };
        unlockChip.raycastTarget = true;
        rewards.onClick.AddListener(OpenRewardTrack);
        rewards.gameObject.AddComponent<MenuSoundHook>();
        UITheme.Inset(unlockText.rectTransform, 42f, 14f);
    }

    // Every reward that unlocks at a level, as (kind, name): caps, faces, gun finishes, drone skins and hands
    private static List<(string kind, string name)> RewardsAt(int level)
    {
        var rewards = new List<(string, string)>();
        foreach (int hat in Hats.DisplayOrder())
            if (Hats.UnlockLevel(hat) == level) rewards.Add(("CAP", Hats.Name(hat)));
        for (int face = 0; face < Faces.Count; face++)
            if (Faces.UnlockLevel(face) == level) rewards.Add(("FACE", Faces.Name(face)));
        for (int finish = 1; finish < GunFinishes.Count; finish++)
            if (GunFinishes.UnlockLevel(finish) == level) rewards.Add(("FINISH", GunFinishes.Name(finish)));
        for (int skin = 1; skin < DroneSkins.Count; skin++)
            if (DroneSkins.UnlockLevel(skin) == level) rewards.Add(("SKIN", DroneSkins.Name(skin)));
        for (int style = 1; style < HandStyles.Count; style++)
            if (HandStyles.UnlockLevel(style) == level) rewards.Add(("HANDS", HandStyles.Name(style)));
        return rewards;
    }

    // The next level above this one with any reward, or -1 once they're all earned
    private static int NextRewardLevel(int level)
    {
        int finalLevel = Hats.UnlockLevel(Hats.GoldenCap);
        for (int at = level + 1; at <= finalLevel; at++)
            if (RewardsAt(at).Count > 0) return at;
        return -1;
    }

    // The reward track: the current level and XP, then a row per level with rewards (caps, faces, gun
    // finishes, drone skins, each named with its kind), earned rows in mint, the next one highlighted in
    // gold, scrolled so the next reward is in view, and the Golden Cap at the end
    private void OpenRewardTrack()
    {
        int current = myProfile.level, tier = MenuRules.BadgeTier(current);
        int finalLevel = Hats.UnlockLevel(Hats.GoldenCap);
        int nextReward = NextRewardLevel(current);
        MenuDialog dialog = MenuDialog.Open("LEVEL REWARDS", MenuNavigation.UsingGamepad ? "Scroll with the right stick" : "", "CLOSE", UITheme.ButtonStyle.Primary, null, null, width: 740f);

        RectTransform summary = UITheme.NewRect("Summary", dialog.Content);
        UITheme.Size(summary, 58f);
        Text levelLine = UITheme.TextBand(summary, "Level", $"LEVEL {current}   <color={UITheme.Hex(BadgeTierColors[tier])}>{MenuRules.BadgeTierName(tier)}</color>",
            UITheme.MenuHeadingSize, UITheme.TextColor, 0f, 260f, 0f, 30f);
        levelLine.supportRichText = true;
        int needed = ProfileData.XpToNextLevel(current);
        Text xpLine = UITheme.TextBand(summary, "XP", needed > 0 ? $"{myProfile.xp:N0} / {needed:N0} XP" : "", UITheme.MenuCaptionSize, UITheme.MutedText, 0f, 0f, 6f, 24f, TextAnchor.MiddleRight);
        UITheme.SetFont(xpLine, UITheme.FontRole.Data);
        Image track = UITheme.NewImage("XP Bar", summary, UITheme.Track, 3f);
        UITheme.Row(track.rectTransform, 38f, 8f);
        RectTransform fill = UITheme.NewImage("Fill", track.transform, UITheme.Accent, 3f).rectTransform;
        UITheme.Stretch(fill);
        fill.anchorMax = new Vector2(Mathf.Max(.02f, MenuRules.XpProgress(myProfile.xp, current)), 1f);

        RectTransform rewards = UITheme.NewRect("Reward Track", dialog.Content);
        UITheme.Size(rewards, 400f);
        ScrollRect scroll = UITheme.NewScroll(rewards, out RectTransform rows, UITheme.Space1, true);
        string muted = UITheme.Hex(UITheme.MutedText);
        const float RowHeight = 48f;
        int focusRow = 0, rowIndex = 0, earnedLevels = 0, rewardLevels = 0;
        for (int level = 0; level <= finalLevel; level++)
        {
            var items = RewardsAt(level);
            if (items.Count == 0) continue;
            bool earned = level <= current;
            bool next = level == nextReward;
            bool golden = level == finalLevel;
            rewardLevels++;
            if (earned) earnedLevels++;
            if (next || (earned && nextReward < 0)) focusRow = rowIndex;
            rowIndex++;

            Image row = UITheme.NewImage("Level " + level, rows, next ? UITheme.SurfaceAlt : UITheme.Surface, UITheme.ControlRadius);
            UITheme.Size(row, RowHeight);
            if (next || golden)
            {
                Image stripe = UITheme.NewImage("Stripe", row.transform, UITheme.Reward, 2f);
                UITheme.Place(stripe.rectTransform, new Vector2(0f, .5f), new Vector2(0f, 0f), new Vector2(4f, RowHeight - 12f));
            }
            Color pillColor = golden ? UITheme.Reward : earned ? UITheme.Success : next ? UITheme.Reward : UITheme.Track;
            Image pill = UITheme.NewImage("Level", row.transform, pillColor, UITheme.ControlRadius);
            UITheme.Place(pill.rectTransform, new Vector2(0f, .5f), new Vector2(14f, 0f), new Vector2(64f, 28f));
            Text pillText = UITheme.TextBand(pill.transform, "Text", "LV " + level, UITheme.MenuCaptionSize, earned || next || golden ? UITheme.AccentInk : UITheme.TextColor, 0f, 0f, 0f, 28f, TextAnchor.MiddleCenter);
            UITheme.SetFont(pillText, UITheme.FontRole.Data);

            var parts = new List<string>();
            foreach (var (kind, name) in items)
                parts.Add($"<color={muted}><size={UITheme.MenuCaptionSize - 1}>{kind}</size></color> {name.ToUpperInvariant()}");
            Text names = UITheme.TextBand(row.transform, "Rewards", string.Join("     ", parts), UITheme.MenuLabelSize,
                golden ? UITheme.Reward : earned ? UITheme.TextColor : next ? UITheme.TextColor : UITheme.MutedText, 92f, 96f, 0f, RowHeight);
            names.supportRichText = true;
            names.raycastTarget = false;
            names.resizeTextForBestFit = true;
            names.resizeTextMinSize = 10;
            names.resizeTextMaxSize = UITheme.MenuLabelSize;
            Text status = UITheme.TextBand(row.transform, "Status", earned ? "EARNED" : next ? "NEXT" : "LOCKED", UITheme.MenuCaptionSize,
                earned ? UITheme.Success : next ? UITheme.Reward : UITheme.MutedText, 0f, 14f, 0f, RowHeight, TextAnchor.MiddleRight);
            UITheme.SetFont(status, UITheme.FontRole.Data);
        }
        Canvas.ForceUpdateCanvases();
        float overflow = rows.rect.height - scroll.viewport.rect.height;
        if (overflow > 0f) scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01((focusRow - 2) * (RowHeight + UITheme.Space1) / overflow);
        UITheme.NewLabel(dialog.Content, $"{earnedLevels} OF {rewardLevels} REWARD LEVELS REACHED   ·   GOLDEN CAP AT LEVEL {finalLevel}", UITheme.MenuCaptionSize, UITheme.Reward);
    }

    private static Button PencilButton(RectTransform parent)
    {
        Image background = UITheme.NewImage("Edit Name", parent, Color.white, 8f);
        background.raycastTarget = true;
        UITheme.Place(background.rectTransform, new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(32f, 32f));
        Button button = background.gameObject.AddComponent<Button>();
        UITheme.StyleButtonBackground(button, UITheme.ButtonStyle.Secondary);

        // The pencil: a body, a pointed tip and an eraser end, at 45 degrees
        RectTransform pencil = UITheme.NewRect("Pencil", background.transform);
        pencil.anchorMin = pencil.anchorMax = pencil.pivot = new Vector2(0.5f, 0.5f);
        pencil.sizeDelta = new Vector2(6f, 20f);
        pencil.localEulerAngles = new Vector3(0f, 0f, -45f);
        Image body = UITheme.NewImage("Body", pencil, UITheme.TextColor, 1f);
        UITheme.Place(body.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 2f), new Vector2(6f, 13f));
        Image eraser = UITheme.NewImage("Eraser", pencil, UITheme.AccentText, 1f);
        UITheme.Place(eraser.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(6f, 3f));
        // The tip: a small square turned 45 degrees, half of it hidden under the body
        Image tip = UITheme.NewImage("Tip", pencil, UITheme.TextColor, 0f);
        UITheme.Place(tip.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -5.5f), new Vector2(4.2f, 4.2f));
        tip.rectTransform.localEulerAngles = new Vector3(0f, 0f, 45f);
        return button;
    }

    #endregion

    private void Update()
    {
        if (brandGroup != null)
            brandGroup.alpha = LoadingScreen.Covering ? 0f : Mathf.MoveTowards(brandGroup.alpha, 1f, Time.unscaledDeltaTime / 0.2f);
        int screen = MenuScreen();
        if (screen != shownScreen) ApplyMenuScreen(screen);
        if (screen == 0 && !starting && !MenuDialog.IsOpen && !OptionPicker.Showing)
        {
            string reconnect = NetworkSession.TakeAutoRejoin();
            if (reconnect != null) { Rejoin(reconnect, automatic: true); return; }
        }

        if (screen >= 0) FitResponsiveHomeAndChrome(screen == 0);
        if (createPanel != null && tabCreate.activeInHierarchy) DockLeft(createPanel);
        if (joinPanel != null && tabRooms.activeInHierarchy) DockLeft(joinPanel);
        if (coopPanel != null && tabCoop.activeInHierarchy) DockLeft(coopPanel);
        if (friendsPanel != null && tabFriends.activeInHierarchy) DockLeft(friendsPanel);
        if (screen == CareerScreen) DockCareer();

        // The rejoin offer runs out while the menu is open
        if (rejoinButton != null && rejoinButton.gameObject.activeSelf && NetworkSession.PendingRejoin == null)
        {
            rejoinButton.gameObject.SetActive(false);
            RewireHomeNavigation();
        }

        if (newCosmeticsTag != null)
        {
            bool fresh = GameSettings.HasNewHats;
            if (newCosmeticsTag.gameObject.activeSelf != fresh) newCosmeticsTag.gameObject.SetActive(fresh);
        }
        RefreshFriendsTag();
        RefreshProfileExtras();

        UpdateCodePicker();

        // LT / RT step through the top bar's PLAY / CO-OP / CUSTOMIZE / SETTINGS / FRIENDS (the room list and
        // create tab count as PLAY), unless a dialog or option list is open
        if (screen >= 0 && topNav != null && !OptionPicker.Showing && !MenuDialog.IsOpen && MenuNavigation.Modal == null)
        {
            UnityEngine.InputSystem.Gamepad pad = UnityEngine.InputSystem.Gamepad.current;
            int step = pad == null ? 0 : pad.leftTrigger.wasPressedThisFrame ? -1 : pad.rightTrigger.wasPressedThisFrame ? 1 : 0;
            if (step != 0) OnTopNav(MenuRules.StepTab(TabForScreen(screen), step, FriendsTab + 1));
        }

        // Back to the front page from the room list, the create tab, co-op or friends: Esc, or a controller's B
        if (screen >= 3 && !starting && !OptionPicker.Showing && !MenuDialog.IsOpen && MenuNavigation.Modal==null)
        {
            UnityEngine.InputSystem.Keyboard keyboard = UnityEngine.InputSystem.Keyboard.current;
            bool escape = keyboard != null && keyboard.escapeKey.wasPressedThisFrame && !AnyFieldFocused();
            if (escape || MenuNavigation.TakeBack()) TabOpenMain();
        }
    }

    // The phone canvas is deliberately enlarged for readability. Keep the header and the
    // home content in separate safe-area regions rather than letting fixed desktop offsets overlap.
    private void FitResponsiveHomeAndChrome(bool home)
    {
        if (menuChrome == null || topNav == null) return;
        Rect area = menuChrome.rect;
        float width = area.width, height = area.height;
        if (width <= 0f || height <= 0f) return;
        const float margin = MenuRules.MobileSideMargin;
        bool compact = UITheme.IsPhone || width < 1540f;
        float brandWidth = compact ? Mathf.Min(180f, width * 0.19f) : 210f;
        if (mobileWordmark != null)
            UITheme.Place(mobileWordmark, new Vector2(0f, 1f), new Vector2(compact ? margin : 48f, compact ? -20f : -28f), new Vector2(brandWidth, 44f));
        float navLeft = compact ? margin + brandWidth + 16f : 292f;
        UITheme.Place(topNav.Root, new Vector2(0f, 1f), new Vector2(navLeft, compact ? -20f : -28f),
            new Vector2(Mathf.Max(1f, Mathf.Min(760f, width - navLeft - margin)), 44f));
        if (!home || mobileHomeAnchor == null) return;

        float bodyHeight = Mathf.Max(1f, height - MenuRules.MobileTopClearance - MenuRules.MobileBottomClearance);
        float leftInset = compact ? margin : Mathf.Clamp((width - 1440f) * 0.5f, 80f, 252f);
        // Reserve a real centre lane for the live model, including on 4:3 tablets.
        float columnWidth = Mathf.Max(1f, MenuRules.HomeSideWidth(width, leftInset, margin));
        var layout = mobileHomeAnchor.GetComponent<VerticalLayoutGroup>();
        float contentHeight = layout != null ? layout.padding.vertical : 0f;
        int visible = 0;
        foreach (RectTransform child in mobileHomeAnchor)
        {
            if (!child.gameObject.activeSelf) continue;
            if (visible++ > 0 && layout != null) contentHeight += layout.spacing;
            contentHeight += child.rect.height;
        }
        if (contentHeight <= 0f) return;
        mobileHomeAnchor.anchorMin = mobileHomeAnchor.anchorMax = mobileHomeAnchor.pivot = new Vector2(0f, 1f);
        mobileHomeAnchor.sizeDelta = new Vector2(HomeWidth, contentHeight);
        float fit = Mathf.Max(0.01f, MenuRules.FitScale(HomeWidth, contentHeight, columnWidth, bodyHeight));
        mobileHomeAnchor.localScale = new Vector3(fit, fit, 1f);
        float verticalInset = compact ? 0f : Mathf.Max(0f, (bodyHeight - contentHeight * fit) * 0.5f);
        mobileHomeAnchor.position = menuChrome.TransformPoint(new Vector3(area.xMin + leftInset,
            area.yMax - MenuRules.MobileTopClearance - verticalInset, 0f));

        // All right-hand cards share the same edges and scale, including the optional bottom banner.
        float top = compact ? MenuRules.MobileTopClearance : 24f;
        float right = compact ? margin : 32f;
        bool hasUpdate = updateBanner != null && updateBanner.gameObject.activeSelf;
        float rightHeight = height - top - (hasUpdate ? UpdateBottom : MenuRules.MobileBottomClearance);
        float stackHeight = ChallengesTop - 24f + (challengesCard != null ? challengesCard.rect.height : 0f);
        if (hasUpdate) stackHeight += updateBanner.rect.height + 12f;
        float rightFit = Mathf.Max(0.01f, MenuRules.FitScale(ProfileCardWidth, stackHeight, columnWidth, rightHeight));
        PlaceHomeCard(profileCard, right, -top, rightFit);
        PlaceHomeCard(unlockChip != null ? unlockChip.rectTransform : null, right, -top - (UnlockChipTop - 24f) * rightFit, rightFit);
        PlaceHomeCard(challengesCard, right, -top - (ChallengesTop - 24f) * rightFit, rightFit);
        if (hasUpdate) PlaceHomeCard(updateBanner, right, UpdateBottom, rightFit);
    }

    private static void PlaceHomeCard(RectTransform card, float right, float y, float fit)
    {
        if (card == null) return;
        card.anchoredPosition = new Vector2(-right, y);
        card.localScale = new Vector3(fit, fit, 1f);
    }

    // Screen-space bounds, not a guessed aspect-ratio offset. Used by the menu camera.
    internal static Rect ScreenBounds(RectTransform rect)
    {
        Canvas canvas = rect.GetComponentInParent<Canvas>();
        Camera camera = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? canvas.rootCanvas.worldCamera : null;
        Vector2 a = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.min));
        Vector2 b = RectTransformUtility.WorldToScreenPoint(camera, rect.TransformPoint(rect.rect.max));
        return Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));
    }

    internal bool TryGetDroneDisplayRect(out Rect region)
    {
        region = default;
        if (menuChrome == null || !menuChrome.gameObject.activeInHierarchy) return false;
        int screen = MenuScreen();
        if (screen == 1 && customizeMenu != null) return customizeMenu.TryGetDroneRegion(out region);
        if (screen != 0 && screen != 3 && screen != CoopScreen && screen != FriendsScreen && screen != CareerScreen) return false;
        Rect safe = ScreenBounds(menuChrome);
        float unit = menuChrome.rect.height > 0f ? safe.height / menuChrome.rect.height : 0f;
        if (unit <= 0f) return false;
        float gap = 20f * unit;
        float left = safe.xMin + gap, right = safe.xMax - gap;
        float bottom = safe.yMin + MenuRules.MobileBottomClearance * unit;
        float top = safe.yMax - MenuRules.MobileTopClearance * unit;
        if (screen == 0)
        {
            if (mobileHomeAnchor == null) return false;
            left = ScreenBounds(mobileHomeAnchor).xMax + gap;
            // Measured on every camera fit. Avoid allocating a card array each frame.
            void ReserveCard(RectTransform card)
            {
                if (card != null && card.gameObject.activeInHierarchy)
                    right = Mathf.Min(right, ScreenBounds(card).xMin - gap);
            }
            ReserveCard(profileCard);
            if (unlockChip != null) ReserveCard(unlockChip.rectTransform);
            ReserveCard(challengesCard);
            if (updateBanner != null && updateBanner.gameObject.activeInHierarchy)
            {
                Rect banner = ScreenBounds(updateBanner);
                if (banner.xMin < right && banner.xMax > left) bottom = Mathf.Max(bottom, banner.yMax + gap);
            }
        }
        else
        {
            RectTransform panel = screen == CareerScreen ? careerPanel : screen == CoopScreen ? coopPanel : screen == FriendsScreen ? friendsPanel : tabCreate.activeInHierarchy ? createPanel : joinPanel;
            if (panel == null) return false;
            left = ScreenBounds(panel).xMax + gap;
        }
        region = Rect.MinMaxRect(left, bottom, right, top);
        // Setup panels take priority if there is no meaningful space left over.
        return region.width >= safe.width * 0.15f && region.height >= safe.height * 0.25f;
    }

    // A made-up username for the welcome dialog's RANDOM NAME: a word and a number
    private static readonly string[] nameWords = { "Hover", "Volt", "Rotor", "Pixel", "Comet", "Nova", "Orbit", "Bolt", "Cosmo", "Turbo", "Echo", "Zap" };
    private static string RandomUsername() => nameWords[Random.Range(0, nameWords.Length)] + Random.Range(10, 1000);

    private bool AnyFieldFocused()
    {
        return (roomnameField != null && roomnameField.isFocused) || (joinCodeField != null && joinCodeField.isFocused)
            || (friendsMenu != null && friendsMenu.Typing);
    }
}
