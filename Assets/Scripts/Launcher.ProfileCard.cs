using UnityEngine;
using UnityEngine.UI;

// The home page profile card's lower rows, under the badge, name and XP bar (Launcher.Home builds the
// card): the worn cap and face (a shortcut to Customize), the friend tag (click to copy; the worn drone
// skin and gun finish without one) and friends
// online (opens Friends), reached with a controller down from the badge and pencil, then the main gun, win rate and K/D, the last five results and the cloud
// sync status. Also tints the level badge by tier (MenuRules.BadgeTier). Main menu only, local display;
// refreshed from Update when what it shows changes. The full player profile (BuildCareer) opens to the left of the live drone.
public partial class Launcher
{
    private const float ProfileCardWidth = 448f, ProfileCardHeight = 188f;
    // Unlock chip and challenges card tops, under the taller card
    private const float UnlockChipTop = 24f + ProfileCardHeight + 8f, ChallengesTop = UnlockChipTop + 46f;
    private static readonly Color[] BadgeTierColors =
    {
        UITheme.Accent,
        new Color(0.85f, 0.58f, 0.38f),
        new Color(0.80f, 0.85f, 0.92f),
        new Color(1f, 0.76f, 0.30f),
        UITheme.Reward,
    };

    private Image badgeImage, badgeStar, lookHat, lookFace, mainGunIcon, syncDot;
    private Button lookButton, tagButton, friendsOnlineButton;
    private Text tagText, friendsOnlineText, statsLine, syncText;
    private readonly Image[] formDots = new Image[LifetimeStats.RecentCount];
    private int shownHat = -1, shownFace = -1, shownSkin = -1, shownFinish = -1, shownOnline = -2, shownSync = -1, shownTier = -1;
    private string shownTag, shownForm;
    private int shownMatches = -1, shownWins = -1, shownKills = -1, shownDeaths = -1;
    private float tagCopiedUntil;
    private bool tagCopiedShown;

    private void BuildProfileExtras(RectTransform card, Image badge)
    {
        badgeImage = badge;
        badgeStar = UITheme.NewImage("Golden Cap Star", badge.transform, UITheme.AccentInk, 0f);
        badgeStar.sprite = UITheme.RewardStar;
        badgeStar.preserveAspect = true;
        UITheme.Place(badgeStar.rectTransform, new Vector2(1f, 1f), new Vector2(-3f, -3f), new Vector2(14f, 14f));

        Image rule = UITheme.NewImage("Rule", card, UITheme.Border, 0f);
        UITheme.Row(rule.rectTransform, 100f, 1f);
        rule.rectTransform.offsetMin = new Vector2(16f, rule.rectTransform.offsetMin.y);
        rule.rectTransform.offsetMax = new Vector2(-16f, rule.rectTransform.offsetMax.y);

        // Row 1: look, friend tag, friends online
        RectTransform first = UITheme.NewRect("Social Row", card);
        UITheme.Row(first, 110f, 32f);
        first.offsetMin = new Vector2(16f, first.offsetMin.y);
        first.offsetMax = new Vector2(-16f, first.offsetMax.y);

        Image look = UITheme.NewImage("Look", first, UITheme.Surface, UITheme.ControlRadius);
        look.raycastTarget = true;
        UITheme.Place(look.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(72f, 32f));
        lookHat = UITheme.NewImage("Cap", look.transform, Color.white, 0f);
        lookHat.preserveAspect = true;
        UITheme.Place(lookHat.rectTransform, new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(30f, 30f));
        lookFace = UITheme.NewImage("Face", look.transform, Color.white, 0f);
        lookFace.preserveAspect = true;
        UITheme.Place(lookFace.rectTransform, new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(30f, 22f));
        lookButton = MiniButton(look, () => OnTopNav(CustomizeTab));
        lookButton.targetGraphic = look;

        tagText = UITheme.NewText("Tag", first, 16, UITheme.MutedText, TextAnchor.MiddleLeft);
        tagText.raycastTarget = true;
        tagText.supportRichText = true;
        tagText.rectTransform.offsetMin = new Vector2(82f, 0f);
        tagText.rectTransform.offsetMax = new Vector2(-122f, 0f);
        tagText.resizeTextForBestFit = true;
        tagText.resizeTextMinSize = 12;
        tagText.resizeTextMaxSize = 16;
        tagText.horizontalOverflow = HorizontalWrapMode.Wrap;
        tagButton = MiniButton(tagText, CopyFriendTag);
        tagButton.targetGraphic = tagText;

        Image online = UITheme.NewImage("Friends Online", first, UITheme.Surface, UITheme.ControlRadius);
        online.raycastTarget = true;
        UITheme.Place(online.rectTransform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(112f, 32f));
        friendsOnlineText = UITheme.NewText("Text", online.transform, 15, UITheme.MutedText, TextAnchor.MiddleCenter);
        UITheme.SetFont(friendsOnlineText, UITheme.FontRole.Data);
        friendsOnlineButton = MiniButton(online, OpenFriendsFromCard);
        friendsOnlineButton.targetGraphic = online;

        // Row 2: main gun and stats, recent form, sync
        RectTransform second = UITheme.NewRect("Stats Row", card);
        UITheme.Row(second, 150f, 26f);
        second.offsetMin = new Vector2(16f, second.offsetMin.y);
        second.offsetMax = new Vector2(-16f, second.offsetMax.y);

        mainGunIcon = UITheme.NewImage("Main Gun", second, UITheme.TextColor, 0f);
        mainGunIcon.preserveAspect = true;
        UITheme.Place(mainGunIcon.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(32f, 22f));
        statsLine = UITheme.NewText("Stats", second, 17, UITheme.TextColor, TextAnchor.MiddleLeft);
        statsLine.resizeTextForBestFit = true;
        statsLine.resizeTextMinSize = 13;
        statsLine.resizeTextMaxSize = 17;
        statsLine.horizontalOverflow = HorizontalWrapMode.Wrap;
        statsLine.rectTransform.offsetMin = new Vector2(34f, 0f);
        statsLine.rectTransform.offsetMax = new Vector2(-164f, 0f);

        for (int i = 0; i < formDots.Length; i++)
        {
            formDots[i] = UITheme.NewImage("Result " + i, second, UITheme.Track, 4f);
            UITheme.Place(formDots[i].rectTransform, new Vector2(1f, 0.5f), new Vector2(-96f - 13f * (formDots.Length - 1 - i), 0f), new Vector2(10f, 10f));
        }

        syncDot = UITheme.NewImage("Sync", second, UITheme.MutedText, 3f);
        UITheme.Place(syncDot.rectTransform, new Vector2(1f, 0.5f), new Vector2(-78f, 0f), new Vector2(6f, 6f));
        syncText = UITheme.NewText("Sync Text", second, 14, UITheme.MutedText, TextAnchor.MiddleRight);
        UITheme.SetFont(syncText, UITheme.FontRole.Data);
        UITheme.Place(syncText.rectTransform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(72f, 22f));
    }

    // Wired into the controller route by WireProfileCardNavigation
    private static Button MiniButton(Graphic graphic, UnityEngine.Events.UnityAction onClick)
    {
        Button button = graphic.gameObject.AddComponent<Button>();
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(onClick);
        button.gameObject.AddComponent<MenuSoundHook>();
        return button;
    }

    // Badge and pencil on top (left of the badge is the top bar); down to the row of look, tag (once
    // there is one) and friends online (when available), whose left end goes back to Quick Play, as
    // right from the home column opens the card route. Under the row, when they show: the next unlock
    // (the reward track), then the update banner. Rewired when any of these come or go.
    private void WireProfileCardNavigation()
    {
        if (lookButton == null || careerButton == null || editNameButton == null) return;
        var row = new System.Collections.Generic.List<Selectable> { lookButton };
        if (tagButton.interactable) row.Add(tagButton);
        if (friendsOnlineButton.gameObject.activeSelf) row.Add(friendsOnlineButton);
        Selectable unlock = unlockChip != null && unlockChip.gameObject.activeSelf ? unlockChip.GetComponent<Selectable>() : null;
        Selectable update = updateBanner != null && updateBanner.gameObject.activeSelf ? updateButton : null;
        Selectable aboveUpdate = unlock != null ? unlock : lookButton;
        if (unlock != null)
            unlock.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = lookButton, selectOnDown = update, selectOnLeft = quickPlayButton };
        if (update != null)
        {
            update.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = aboveUpdate, selectOnLeft = quickPlayButton, selectOnRight = updateClose };
            updateClose.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = aboveUpdate, selectOnLeft = update };
        }
        for (int i = 0; i < row.Count; i++)
            row[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = i == 0 ? careerButton : editNameButton,
                selectOnDown = unlock != null ? unlock : update,
                selectOnLeft = i > 0 ? row[i - 1] : quickPlayButton,
                selectOnRight = i < row.Count - 1 ? row[i + 1] : null,
            };
        foreach (Selectable end in homeRowEnds)
        {
            if (end == null) continue;
            Navigation across = end.navigation;
            across.selectOnRight = careerButton;
            end.navigation = across;
        }
        Navigation badge = careerButton.navigation;
        badge.selectOnDown = lookButton;
        careerButton.navigation = badge;
        Navigation pencil = editNameButton.navigation;
        pencil.selectOnDown = row[row.Count - 1];
        editNameButton.navigation = pencil;
    }

    private void OpenFriendsFromCard()
    {
        if (customizeMenu != null && customizeMenu.IsOpen) customizeMenu.Close();
        if (settingsMenu != null && settingsMenu.IsOpen) settingsMenu.Close();
        OpenFriends();
    }

    private void CopyFriendTag()
    {
        if (string.IsNullOrEmpty(Friends.MyTag)) return;
        Browser.CopyText(Friends.MyTag);
        tagCopiedUntil = Time.unscaledTime + 1.5f;
    }

    // Cheap when nothing changed: compares the few values each row shows
    private void RefreshProfileExtras()
    {
        if (profileCard == null || badgeImage == null || !profileCard.gameObject.activeInHierarchy) return;

        int tier = MenuRules.BadgeTier(myProfile.level);
        if (tier != shownTier)
        {
            shownTier = tier;
            badgeImage.color = BadgeTierColors[tier];
            badgeStar.enabled = tier == BadgeTierColors.Length - 1;
        }

        bool lookChanged = GameSettings.Hat != shownHat || GameSettings.Face != shownFace
            || GameSettings.DroneSkin != shownSkin || GameSettings.GunFinish != shownFinish;
        if (lookChanged)
        {
            shownHat = GameSettings.Hat;
            shownFace = GameSettings.Face;
            shownSkin = GameSettings.DroneSkin;
            shownFinish = GameSettings.GunFinish;
            lookHat.sprite = CosmeticIcons.Hat(shownHat);
            lookHat.enabled = lookHat.sprite != null;
            lookFace.sprite = CosmeticIcons.Face(shownFace);
            lookFace.enabled = lookFace.sprite != null;
        }

        string tag = Friends.MyTag;
        bool copied = Time.unscaledTime < tagCopiedUntil;
        if (!ReferenceEquals(tag, shownTag) || copied != tagCopiedShown || (lookChanged && string.IsNullOrEmpty(tag)))
        {
            shownTag = tag;
            tagCopiedShown = copied;
            bool hasTag = !string.IsNullOrEmpty(tag);
            if (tagButton.interactable != hasTag)
            {
                tagButton.interactable = hasTag;
                tagText.raycastTarget = hasTag;
                WireProfileCardNavigation();
            }
            tagText.text = !hasTag ? (DroneSkins.Name(shownSkin) + " SKIN  ·  " + GunFinishes.Name(shownFinish) + " GUN").ToUpperInvariant()
                : TextRules.Escape(tag) + "  <color=" + UITheme.Hex(copied ? UITheme.Success : UITheme.AccentText) + ">" + (copied ? "COPIED" : "COPY") + "</color>";
        }

        int online = Friends.Available ? Friends.OnlineCount : -1;
        if (online != shownOnline)
        {
            shownOnline = online;
            if (friendsOnlineButton.gameObject.activeSelf != online >= 0)
            {
                friendsOnlineButton.gameObject.SetActive(online >= 0);
                WireProfileCardNavigation();
            }
            friendsOnlineText.text = online > 0 ? online + " ONLINE" : "FRIENDS";
            friendsOnlineText.color = online > 0 ? UITheme.Success : UITheme.MutedText;
        }

        LifetimeStats life = myProfile.stats;
        // Compared as numbers: building the line every frame would allocate
        if (life != null && (life.matches != shownMatches || life.wins != shownWins || life.kills != shownKills || life.deaths != shownDeaths))
        {
            shownMatches = life.matches;
            shownWins = life.wins;
            shownKills = life.kills;
            shownDeaths = life.deaths;
            statsLine.text = life.matches == 0 ? "NO MATCHES YET" : life.WinRate + " WIN  ·  " + life.KillDeathRatio + " K/D";
            int gun = myProfile.Mastery.MainGun();
            mainGunIcon.sprite = gun >= 0 ? FeedbackUI.WeaponIcon(WeaponMastery.Name(gun)) : null;
            mainGunIcon.enabled = mainGunIcon.sprite != null;
            statsLine.rectTransform.offsetMin = new Vector2(mainGunIcon.enabled ? 34f : 0f, 0f);
        }

        string form = life?.recent ?? "";
        if (form != shownForm)
        {
            shownForm = form;
            // Newest on the right; empty slots stay as dim track dots
            for (int i = 0; i < formDots.Length; i++)
            {
                int at = form.Length - formDots.Length + i;
                formDots[i].color = at < 0 ? UITheme.Track : form[at] == 'W' ? UITheme.Success : UITheme.Opponent;
            }
        }

        // SYNCING only while an upload runs: changes wait up to 30 s for the next sync, saved on this
        // device meanwhile (SAVED), so a pending change doesn't read as a sync that never finishes
        int sync = CloudProfile.Status == CloudProfile.State.Starting ? 0
            : !CloudProfile.SignedIn ? 1
            : CloudProfile.Busy ? 2 : CloudProfile.Pending ? 4 : 3;
        if (sync != shownSync)
        {
            shownSync = sync;
            Color color = sync == 3 ? UITheme.Success : sync == 2 ? UITheme.Reward : UITheme.MutedText;
            syncDot.color = color;
            syncText.color = color;
            syncText.text = sync == 0 ? "CLOUD" : sync == 1 ? "LOCAL" : sync == 2 ? "SYNCING" : sync == 4 ? "SAVED" : "SYNCED";
        }
    }

    private RectTransform careerPanel, careerXp;
    private Button careerBack;
    private Image careerBadge, careerBadgeStar;
    private Text careerLevel, careerName, careerTier, careerXpText, careerRecord, careerRewardsLabel;
    private readonly Text[] careerNumbers = new Text[18];
    private readonly Text[] sniperGoals = new Text[3];
    private readonly Text[] careerDetails = new Text[4];
    private readonly Image[] careerResultTiles = new Image[LifetimeStats.RecentCount];
    private readonly Text[] careerResults = new Text[LifetimeStats.RecentCount];
    private readonly Image[] careerWeaponTiles = new Image[4];
    private readonly Image[] careerMainTags = new Image[4];
    private readonly Text[] careerWeaponLevels = new Text[4];
    private readonly Text[] careerWeaponProgress = new Text[4];
    private readonly RectTransform[] careerWeaponBars = new RectTransform[4];

    private void OpenCareer()
    {
        if (starting || MenuScreen() != 0) return;
        if (careerPanel == null) BuildCareer();
        TabCloseAll();
        careerPanel.gameObject.SetActive(true);
        RefreshCareer();
        DockCareer();
        ApplyMenuScreen(CareerScreen);
        MenuNavigation.Focus(careerBack);
    }

    private void DockCareer()
    {
        DockLeft(careerPanel);
        // Leave room for the full drone and weapon even in narrow windows.
        float width = ScreenBounds(careerPanel).width;
        float limit = Screen.safeArea.width * .54f;
        if (width > limit && limit > 0f)
        {
            float scale = careerPanel.localScale.x * limit / width;
            careerPanel.localScale = new Vector3(scale, scale, 1f);
        }
    }

    // The player profile, docked left of the live drone. Top to bottom: the tier badge, name, tier and
    // friend tag, XP bar and the last five results; four headline numbers with a detail line each; the
    // combat and objective totals; a tile per gun form with its mastery level and progress to the next
    // (the main gun tagged); BACK, CUSTOMIZE and LEVEL REWARDS (which names the next reward's level).
    private void BuildCareer()
    {
        const float Pad = 24f, Gap = 8f, Width = 760f;
        const float Tile = (Width - 2f * Pad - 3f * Gap) / 4f;
        Image panel = UITheme.NewImage("Player Profile", tabCreate.transform.parent, UITheme.Panel, UITheme.PanelRadius);
        careerPanel = panel.rectTransform;
        careerPanel.SetSiblingIndex(tabCreate.transform.GetSiblingIndex() + 1);
        careerPanel.sizeDelta = new Vector2(Width, 832f);
        MakeDockedPanel(careerPanel);
        UITheme.PanelChrome(panel, false);

        RectTransform Box(string title, RectTransform parent, float x, float y, float w, float h, Color color)
        {
            Image box = UITheme.NewImage(title, parent, color, UITheme.ControlRadius);
            UITheme.Place(box.rectTransform, Vector2.up, new Vector2(x, -y), new Vector2(w, h));
            return box.rectTransform;
        }

        Text Value(RectTransform parent, float left, float right, float top, float height, int size, TextAnchor alignment)
        {
            Text number = UITheme.TextBand(parent, "Value", "", size, UITheme.TextColor, left, right, top, height, alignment);
            UITheme.SetFont(number, UITheme.FontRole.Data);
            number.horizontalOverflow = HorizontalWrapMode.Wrap;
            number.resizeTextForBestFit = true;
            number.resizeTextMinSize = 12;
            number.resizeTextMaxSize = size;
            return number;
        }

        Text Caption(RectTransform parent, string text, float left, float right, float top, float height, Color color, TextAnchor alignment = TextAnchor.MiddleLeft)
        {
            Text caption = UITheme.TextBand(parent, "Caption", text, UITheme.MenuCaptionSize, color, left, right, top, height, alignment);
            UITheme.SetFont(caption, UITheme.FontRole.Data);
            return caption;
        }

        // Header: badge, name, tier and tag, XP; recent results on the right
        careerBadge = Box("Level", careerPanel, Pad, Pad, 92f, 92f, UITheme.Accent).GetComponent<Image>();
        careerLevel = Value(careerBadge.rectTransform, 4f, 4f, 0f, 92f, 44, TextAnchor.MiddleCenter);
        careerLevel.color = UITheme.AccentInk;
        careerBadgeStar = UITheme.NewImage("Golden Cap Star", careerBadge.transform, UITheme.AccentInk, 0f);
        careerBadgeStar.sprite = UITheme.RewardStar;
        careerBadgeStar.preserveAspect = true;
        UITheme.Place(careerBadgeStar.rectTransform, new Vector2(1f, 1f), new Vector2(-5f, -5f), new Vector2(18f, 18f));

        const float HeaderLeft = Pad + 92f + 18f, HeaderRight = Width - 536f + 18f;
        careerName = UITheme.TextBand(careerPanel, "Name", "", 36, UITheme.TextColor, HeaderLeft, HeaderRight, Pad - 4f, 46f);
        careerName.supportRichText = false;
        careerName.horizontalOverflow = HorizontalWrapMode.Wrap;
        careerName.resizeTextForBestFit = true;
        careerName.resizeTextMinSize = 16;
        careerName.resizeTextMaxSize = 36;
        careerTier = UITheme.TextBand(careerPanel, "Tier", "", UITheme.MenuCaptionSize + 1, UITheme.MutedText, HeaderLeft, HeaderRight, Pad + 42f, 22f);
        careerTier.supportRichText = true;
        careerTier.horizontalOverflow = HorizontalWrapMode.Wrap;
        careerTier.resizeTextForBestFit = true;
        careerTier.resizeTextMinSize = 11;
        careerTier.resizeTextMaxSize = UITheme.MenuCaptionSize + 1;
        Image track = UITheme.NewImage("XP", careerPanel, UITheme.Track, 4f);
        UITheme.Place(track.rectTransform, Vector2.up, new Vector2(HeaderLeft, -(Pad + 72f)), new Vector2(Width - HeaderLeft - HeaderRight, 8f));
        careerXp = UITheme.NewImage("Progress", track.transform, UITheme.Accent, 4f).rectTransform;
        UITheme.Stretch(careerXp);
        careerXpText = Caption(careerPanel, "", HeaderLeft, HeaderRight, Pad + 82f, 20f, UITheme.AccentText);

        Caption(careerPanel, "LAST 5", 536f, Pad, Pad - 2f, 20f, UITheme.MutedText, TextAnchor.MiddleRight);
        const float ResultSize = 36f;
        for (int i = 0; i < careerResults.Length; i++)
        {
            float x = Width - Pad - ResultSize - (careerResults.Length - 1 - i) * (ResultSize + 6f);
            careerResultTiles[i] = Box("Result", careerPanel, x, Pad + 22f, ResultSize, ResultSize, UITheme.Surface).GetComponent<Image>();
            careerResults[i] = UITheme.TextBand(careerResultTiles[i].transform, "Result", "", 20, UITheme.TextColor, 0f, 0f, 0f, ResultSize, TextAnchor.MiddleCenter);
            UITheme.SetFont(careerResults[i], UITheme.FontRole.Data);
        }
        careerRecord = Caption(careerPanel, "", 536f, Pad, Pad + 64f, 20f, UITheme.MutedText, TextAnchor.MiddleRight);

        // Headline numbers
        const float HighlightTop = 140f, HighlightHeight = 96f;
        string[] highlights = { "MATCHES", "WIN RATE", "K/D", "TIME PLAYED" };
        for (int i = 0; i < highlights.Length; i++)
        {
            RectTransform tile = Box(highlights[i], careerPanel, Pad + i * (Tile + Gap), HighlightTop, Tile, HighlightHeight, UITheme.Surface);
            Caption(tile, highlights[i], 8f, 8f, 10f, 18f, UITheme.AccentText, TextAnchor.MiddleCenter);
            careerNumbers[i] = Value(tile, 8f, 8f, 30f, 40f, 34, TextAnchor.MiddleCenter);
            careerDetails[i] = Caption(tile, "", 8f, 8f, 70f, 18f, UITheme.MutedText, TextAnchor.MiddleCenter);
        }

        // Totals, with hairlines between the rows
        const float TotalsTop = 252f, RowHeight = 27f;
        const float TotalsHeight = 42f + 7f * RowHeight + 8f;
        string[] totals = { "Eliminations", "Deaths", "Assists", "Capshots", "Best streak", "Collateral kills", "Best sniper shot",
                            "Wins", "Caps grabbed", "Points captured", "Challenges completed", "Extractions", "Double Capshots", "Triple Capshots" };
        float half = (Width - 2f * Pad - Gap) / 2f;
        for (int column = 0; column < 2; column++)
        {
            RectTransform group = Box(column == 0 ? "Combat" : "Objectives", careerPanel, Pad + (half + Gap) * column, TotalsTop, half, TotalsHeight, UITheme.Surface);
            Caption(group, column == 0 ? "COMBAT" : "OBJECTIVES & FEATS", 16f, 16f, 12f, 22f, UITheme.AccentText);
            for (int row = 0; row < 7; row++)
            {
                int index = column * 7 + row;
                float top = 42f + row * RowHeight;
                if (row > 0)
                {
                    Image line = UITheme.NewImage("Rule", group, UITheme.Hairline, 0f);
                    UITheme.Row(line.rectTransform, top, 1f);
                    line.rectTransform.offsetMin = new Vector2(16f, line.rectTransform.offsetMin.y);
                    line.rectTransform.offsetMax = new Vector2(-16f, line.rectTransform.offsetMax.y);
                }
                UITheme.TextBand(group, "Label", totals[index], 19, UITheme.MutedText, 16f, 110f, top, RowHeight);
                careerNumbers[4 + index] = Value(group, half - 120f, 16f, top, RowHeight, 21, TextAnchor.MiddleRight);
            }
        }

        // Permanent goals stay visible even between challenge rotations.
        string[] names = { "TWO BIRDS", "PERFECT ALIGNMENT", "THREAD THE NEEDLE" };
        string[] goals = { "2 kills · 1 sniper shot", "2 Capshots · 1 sniper shot", "3 kills · 1 sniper shot" };
        float third = (Width - 2f * Pad - 2f * Gap) / 3f;
        for (int i = 0; i < sniperGoals.Length; i++)
        {
            RectTransform goal = Box(names[i], careerPanel, Pad + i * (third + Gap), TotalsTop + TotalsHeight + Gap, third, 52f, UITheme.Surface);
            sniperGoals[i] = Caption(goal, names[i], 4f, 4f, 4f, 22f, UITheme.MutedText, TextAnchor.MiddleCenter);
            UITheme.TextBand(goal, "Goal", goals[i], 16, UITheme.TextColor, 4f, 4f, 26f, 21f, TextAnchor.MiddleCenter);
        }

        // Weapon mastery
        const float MasteryTop = TotalsTop + TotalsHeight + 76f;
        Caption(careerPanel, "WEAPON MASTERY", Pad, Pad, MasteryTop, 22f, UITheme.AccentText);
        const float MasteryTileTop = MasteryTop + 28f, MasteryTileHeight = 126f;
        for (int i = 0; i < careerWeaponTiles.Length; i++)
        {
            string name = WeaponMastery.Name(i);
            RectTransform tile = Box(name, careerPanel, Pad + i * (Tile + Gap), MasteryTileTop, Tile, MasteryTileHeight, UITheme.Surface);
            careerWeaponTiles[i] = tile.GetComponent<Image>();
            Image icon = UITheme.NewImage("Gun", tile, UITheme.TextColor, 0f);
            icon.sprite = FeedbackUI.WeaponIcon(name);
            icon.enabled = icon.sprite != null;
            icon.preserveAspect = true;
            UITheme.Place(icon.rectTransform, new Vector2(.5f, 1f), new Vector2(0f, -10f), new Vector2(70f, 28f));
            UITheme.TextBand(tile, "Form", name.ToUpperInvariant(), 16, UITheme.TextColor, 6f, 6f, 42f, 22f, TextAnchor.MiddleCenter);
            careerWeaponLevels[i] = Caption(tile, "", 12f, 12f, 64f, 20f, UITheme.AccentText, TextAnchor.MiddleCenter);
            Image bar = UITheme.NewImage("Mastery", tile, UITheme.Track, 3f);
            UITheme.Row(bar.rectTransform, 90f, 6f);
            bar.rectTransform.offsetMin = new Vector2(16f, bar.rectTransform.offsetMin.y);
            bar.rectTransform.offsetMax = new Vector2(-16f, bar.rectTransform.offsetMax.y);
            careerWeaponBars[i] = UITheme.NewImage("Fill", bar.transform, UITheme.Accent, 3f).rectTransform;
            UITheme.Stretch(careerWeaponBars[i]);
            careerWeaponProgress[i] = Caption(tile, "", 8f, 8f, 100f, 20f, UITheme.MutedText, TextAnchor.MiddleCenter);
            careerMainTags[i] = UITheme.NewTag(tile, "MAIN", UITheme.Reward, UITheme.AccentInk, new Vector2(0f, 1f), new Vector2(6f, -6f));
        }

        // Footer
        float footer = (Width - 2f * Pad - 2f * Gap);
        careerBack = UITheme.NewButton(careerPanel, "BACK", UITheme.ButtonStyle.Secondary, TabOpenMain, 20);
        Button customize = UITheme.NewButton(careerPanel, "CUSTOMIZE", UITheme.ButtonStyle.Secondary, () => OnTopNav(CustomizeTab), 20);
        Button rewards = UITheme.NewButton(careerPanel, "LEVEL REWARDS", UITheme.ButtonStyle.Primary, OpenRewardTrack, 20);
        careerRewardsLabel = rewards.GetComponentInChildren<Text>(true);
        careerRewardsLabel.supportRichText = true;
        careerRewardsLabel.resizeTextForBestFit = true;
        careerRewardsLabel.resizeTextMinSize = 12;
        careerRewardsLabel.resizeTextMaxSize = 20;
        UITheme.Place((RectTransform)careerBack.transform, Vector2.zero, new Vector2(Pad, Pad), new Vector2(footer * .26f, 56f));
        UITheme.Place((RectTransform)customize.transform, Vector2.zero, new Vector2(Pad + footer * .26f + Gap, Pad), new Vector2(footer * .3f, 56f));
        UITheme.Place((RectTransform)rewards.transform, Vector2.right, new Vector2(-Pad, Pad), new Vector2(footer * .44f, 56f));
        Button up = topNav.Buttons[PlayTab];
        careerBack.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnRight = customize };
        customize.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnLeft = careerBack, selectOnRight = rewards };
        rewards.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnLeft = customize };
    }

    private void RefreshCareer()
    {
        LifetimeStats life = myProfile.stats ?? new LifetimeStats();
        int level = myProfile.level;
        int tier = MenuRules.BadgeTier(level);
        careerName.text = myProfile.username;
        careerBadge.color = BadgeTierColors[tier];
        careerBadgeStar.enabled = tier == BadgeTierColors.Length - 1;
        careerLevel.text = level.ToString();
        string tag = Friends.MyTag;
        careerTier.text = "<color=" + UITheme.Hex(BadgeTierColors[tier]) + ">" + MenuRules.BadgeTierName(tier) + "</color>"
            + (string.IsNullOrEmpty(tag) ? "" : "   ·   " + TextRules.Escape(tag));
        int needed = ProfileData.XpToNextLevel(level);
        careerXp.anchorMax = new Vector2(MenuRules.XpProgress(myProfile.xp, level), 1f);
        careerXpText.text = needed > 0 ? $"LEVEL {level}   ·   {myProfile.xp:N0} / {needed:N0} XP TO LEVEL {level + 1}" : $"LEVEL {level}";

        string recent = life.recent ?? "";
        int wins = 0, losses = 0;
        for (int i = 0; i < careerResults.Length; i++)
        {
            int at = recent.Length - careerResults.Length + i;
            bool played = at >= 0;
            bool won = played && recent[at] == 'W';
            if (played) { if (won) wins++; else losses++; }
            careerResults[i].text = !played ? "–" : won ? "W" : "L";
            careerResults[i].color = !played ? UITheme.MutedText : UITheme.AccentInk;
            careerResultTiles[i].color = !played ? UITheme.Surface : won ? UITheme.Success : UITheme.Opponent;
        }
        careerRecord.text = wins + losses == 0 ? "NO RESULTS YET" : $"{wins} WON  ·  {losses} LOST";

        bool any = life.matches > 0;
        careerNumbers[0].text = life.matches.ToString("N0");
        careerDetails[0].text = any ? $"{life.wins:N0} WON  ·  {life.matches - life.wins:N0} LOST" : "PLAY A MATCH";
        careerNumbers[1].text = any ? life.WinRate : "–";
        careerDetails[1].text = any ? $"BEST STREAK {life.bestStreak:N0}" : "";
        careerNumbers[2].text = any || life.kills > 0 || life.deaths > 0 ? life.KillDeathRatio : "–";
        careerDetails[2].text = $"{life.kills:N0} K  ·  {life.deaths:N0} D";
        careerNumbers[3].text = life.TimePlayed;
        careerDetails[3].text = any ? $"~{Mathf.Max(1, Mathf.RoundToInt(life.secondsPlayed / 60f / life.matches))}M PER MATCH" : "";

        var record = myProfile.outbreak;
        int extractions = record == null ? 0 : record.extractionCasual + record.extractionNormal + record.extractionHard + record.extractionNightmare;
        int[] totals = { life.kills, life.deaths, life.assists, life.capshots, life.bestStreak, life.collateralEliminations, life.bestSniperShot,
                         life.wins, life.capsGrabbed, life.pointsCaptured, life.challengesCompleted, extractions, life.doubleCapshots, life.tripleCapshots };
        bool[] earned = { life.twoBirds, life.perfectAlignment, life.threadTheNeedle };
        for (int i = 0; i < earned.Length; i++)
        {
            sniperGoals[i].color = earned[i] ? UITheme.Capshot : UITheme.MutedText;
            sniperGoals[i].transform.parent.GetComponent<Image>().color = earned[i] ? UITheme.Track : UITheme.Surface;
        }
        for (int i = 0; i < totals.Length; i++)
        {
            careerNumbers[4 + i].text = totals[i].ToString("N0");
            careerNumbers[4 + i].color = totals[i] > 0 ? UITheme.TextColor : UITheme.MutedText;
        }

        int nextReward = NextRewardLevel(level);
        careerRewardsLabel.text = nextReward < 0 ? "LEVEL REWARDS  ·  ALL EARNED" : $"LEVEL REWARDS  ·  NEXT AT LV {nextReward}";

        WeaponMastery mastery = myProfile.Mastery;
        int main = mastery.MainGun();
        for (int i = 0; i < careerWeaponTiles.Length; i++)
        {
            int masteryLevel = mastery.Level(i);
            string progress = mastery.Progress(i);
            bool max = progress == "MAX";
            careerWeaponLevels[i].text = $"LV {masteryLevel}   ·   {mastery.Kills(i):N0} KILLS";
            careerWeaponBars[i].anchorMax = new Vector2(mastery.LevelProgress(i), 1f);
            careerWeaponBars[i].GetComponent<Image>().color = max ? UITheme.Reward : UITheme.Accent;
            careerWeaponProgress[i].text = max ? "MAX LEVEL" : progress.Replace("/", " / ") + $" TO LV {masteryLevel + 1}";
            careerWeaponTiles[i].color = i == main ? UITheme.SurfaceAlt : UITheme.Surface;
            careerMainTags[i].gameObject.SetActive(i == main);
        }
    }
}
