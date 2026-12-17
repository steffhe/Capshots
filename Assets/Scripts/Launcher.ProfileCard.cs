using UnityEngine;
using UnityEngine.UI;

// The home page profile card's lower rows, under the badge, name and XP bar (Launcher.Home builds the
// card): the worn cap and face (a shortcut to Customize), the friend tag (click to copy) and friends
// online (opens Friends), reached with a controller down from the badge and pencil, then the main gun, win rate and K/D, the last five results and the cloud
// sync status. Also tints the level badge by tier (MenuRules.BadgeTier). Main menu only, local display;
// refreshed from Update when what it shows changes. The full career panel opens to the left of the live drone.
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
    private int shownHat = -1, shownFace = -1, shownOnline = -2, shownSync = -1, shownTier = -1;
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
    // right from the home column opens the card route. Rewired when the row's buttons change.
    private void WireProfileCardNavigation()
    {
        if (lookButton == null || careerButton == null || editNameButton == null) return;
        var row = new System.Collections.Generic.List<Selectable> { lookButton };
        if (tagButton.interactable) row.Add(tagButton);
        if (friendsOnlineButton.gameObject.activeSelf) row.Add(friendsOnlineButton);
        for (int i = 0; i < row.Count; i++)
            row[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = i == 0 ? careerButton : editNameButton,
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

        bool lookChanged = GameSettings.Hat != shownHat || GameSettings.Face != shownFace;
        if (lookChanged)
        {
            shownHat = GameSettings.Hat;
            shownFace = GameSettings.Face;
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
            tagText.text = !hasTag ? "CAP / " + Hats.Name(GameSettings.Hat).ToUpperInvariant()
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

        int sync = CloudProfile.Status == CloudProfile.State.Starting ? 0
            : !CloudProfile.SignedIn ? 1
            : CloudProfile.Busy || CloudProfile.Pending ? 2 : 3;
        if (sync != shownSync)
        {
            shownSync = sync;
            Color color = sync == 3 ? UITheme.Success : sync == 2 ? UITheme.Reward : UITheme.MutedText;
            syncDot.color = color;
            syncText.color = color;
            syncText.text = sync == 0 ? "CLOUD" : sync == 1 ? "LOCAL" : sync == 2 ? "SYNCING" : "SYNCED";
        }
    }

    private RectTransform careerPanel, careerXp;
    private Button careerBack;
    private Image careerBadge;
    private Text careerLevel, careerName, careerProgress;
    private readonly Text[] careerNumbers = new Text[14];
    private readonly Text[] careerResults = new Text[LifetimeStats.RecentCount];
    private readonly Text[] careerWeapons = new Text[4];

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

    private void BuildCareer()
    {
        Image panel = UITheme.NewImage("Player Profile", tabCreate.transform.parent, UITheme.Panel, UITheme.PanelRadius);
        careerPanel = panel.rectTransform;
        careerPanel.SetSiblingIndex(tabCreate.transform.GetSiblingIndex() + 1);
        careerPanel.sizeDelta = new Vector2(760f, 748f);
        MakeDockedPanel(careerPanel);
        UITheme.PanelChrome(panel, false);

        RectTransform Box(string title, float x, float y, float w, float h)
        {
            Image box = UITheme.NewImage(title, careerPanel, UITheme.Surface, UITheme.ControlRadius);
            UITheme.Place(box.rectTransform, Vector2.up, new Vector2(x, -y), new Vector2(w, h));
            return box.rectTransform;
        }

        Text Value(RectTransform parent, float top, float height, int size, TextAnchor alignment)
        {
            Text number = UITheme.TextBand(parent, "Value", "", size, UITheme.TextColor, 12f, 12f, top, height, alignment);
            UITheme.SetFont(number, UITheme.FontRole.Data);
            number.horizontalOverflow = HorizontalWrapMode.Wrap;
            number.resizeTextForBestFit = true;
            number.resizeTextMinSize = 16;
            number.resizeTextMaxSize = size;
            return number;
        }

        careerBadge = Box("Level", 24f, 24f, 86f, 86f).GetComponent<Image>();
        careerLevel = Value(careerBadge.rectTransform, 0f, 86f, 42, TextAnchor.MiddleCenter);
        careerLevel.color = UITheme.AccentInk;
        careerName = UITheme.TextBand(careerPanel, "Name", "", 36, UITheme.TextColor, 128f, 252f, 16f, 50f);
        careerName.supportRichText = false;
        careerName.horizontalOverflow = HorizontalWrapMode.Wrap;
        careerName.resizeTextForBestFit = true;
        careerName.resizeTextMinSize = 16;
        careerName.resizeTextMaxSize = 36;
        careerProgress = UITheme.TextBand(careerPanel, "Progress", "", 19, UITheme.AccentText, 128f, 252f, 64f, 26f);
        Image track = UITheme.NewImage("XP", careerPanel, UITheme.Track, 4f);
        UITheme.Place(track.rectTransform, Vector2.up, new Vector2(128f, -100f), new Vector2(380f, 9f));
        careerXp = UITheme.NewImage("Progress", track.transform, UITheme.Accent, 4f).rectTransform;
        UITheme.Stretch(careerXp);

        UITheme.TextBand(careerPanel, "Recent", "LAST 5 MATCHES", 17, UITheme.MutedText, 536f, 24f, 26f, 24f, TextAnchor.MiddleRight);
        for (int i = 0; i < careerResults.Length; i++)
        {
            RectTransform tile = Box("Result", 544f + 40f * i, 62f, 32f, 46f);
            careerResults[i] = UITheme.TextBand(tile, "Result", "", 21, UITheme.TextColor, 0f, 0f, 0f, 46f, TextAnchor.MiddleCenter);
        }

        string[] highlights = { "MATCHES", "WIN RATE", "K/D", "TIME PLAYED" };
        for (int i = 0; i < highlights.Length; i++)
        {
            RectTransform tile = Box(highlights[i], 24f + i * 180f, 134f, 172f, 94f);
            UITheme.TextBand(tile, "Label", highlights[i], 17, UITheme.AccentText, 4f, 4f, 10f, 24f, TextAnchor.MiddleCenter);
            careerNumbers[i] = Value(tile, 34f, 48f, 34, TextAnchor.MiddleCenter);
        }

        string[] totals = { "Eliminations", "Deaths", "Assists", "Capshots", "Best streak",
                            "Wins", "Caps grabbed", "Points captured", "Challenges completed", "Extractions" };
        for (int column = 0; column < 2; column++)
        {
            RectTransform group = Box(column == 0 ? "Combat" : "Objectives", 24f + 360f * column, 244f, 352f, 236f);
            UITheme.TextBand(group, "Header", column == 0 ? "COMBAT" : "OBJECTIVES & WINS", 18, UITheme.AccentText, 16f, 16f, 10f, 28f);
            for (int row = 0; row < 5; row++)
            {
                int index = column * 5 + row;
                float top = 44f + row * 36f;
                UITheme.TextBand(group, "Label", totals[index], 20, UITheme.MutedText, 16f, 110f, top, 34f);
                Text number = Value(group, top, 34f, 22, TextAnchor.MiddleRight);
                number.rectTransform.offsetMin = new Vector2(242f, number.rectTransform.offsetMin.y);
                careerNumbers[4 + index] = number;
            }
        }

        UITheme.TextBand(careerPanel, "Mastery", "WEAPON MASTERY", 19, UITheme.AccentText, 24f, 24f, 496f, 28f);
        for (int i = 0; i < careerWeapons.Length; i++)
        {
            string name = WeaponMastery.Name(i);
            RectTransform tile = Box(name, 24f + i * 180f, 534f, 172f, 112f);
            Image icon = UITheme.NewImage("Gun", tile, UITheme.AccentText, 0f);
            icon.sprite = FeedbackUI.WeaponIcon(name);
            icon.enabled = icon.sprite != null;
            icon.preserveAspect = true;
            UITheme.Place(icon.rectTransform, new Vector2(.5f, 1f), new Vector2(0f, -9f), new Vector2(88f, 34f));
            UITheme.TextBand(tile, "Form", name.ToUpperInvariant(), 17, UITheme.TextColor, 4f, 4f, 47f, 24f, TextAnchor.MiddleCenter);
            careerWeapons[i] = Value(tile, 73f, 28f, 17, TextAnchor.MiddleCenter);
        }

        careerBack = UITheme.NewButton(careerPanel, "BACK", UITheme.ButtonStyle.Secondary, TabOpenMain, 20);
        Button rewards = UITheme.NewButton(careerPanel, "LEVEL REWARDS", UITheme.ButtonStyle.Primary, OpenRewardTrack, 20);
        UITheme.Place((RectTransform)careerBack.transform, Vector2.zero, new Vector2(24f, 24f), new Vector2(220f, 56f));
        UITheme.Place((RectTransform)rewards.transform, Vector2.right, new Vector2(-24f, 24f), new Vector2(476f, 56f));
        Button up = topNav.Buttons[PlayTab];
        careerBack.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnRight = rewards };
        rewards.navigation = new Navigation { mode = Navigation.Mode.Explicit, selectOnUp = up, selectOnLeft = careerBack };
    }

    private void RefreshCareer()
    {
        LifetimeStats life = myProfile.stats ?? new LifetimeStats();
        int level = myProfile.level;
        careerName.text = myProfile.username;
        careerBadge.color = BadgeTierColors[MenuRules.BadgeTier(level)];
        careerLevel.text = level.ToString();
        careerProgress.text = $"LEVEL {level}    {myProfile.xp:N0} / {ProfileData.XpToNextLevel(level):N0} XP";
        careerXp.anchorMax = new Vector2(MenuRules.XpProgress(myProfile.xp, level), 1f);
        string recent = life.recent ?? "";
        for (int i = 0; i < careerResults.Length; i++)
        {
            int at = recent.Length - careerResults.Length + i;
            Text result = careerResults[i];
            result.text = at < 0 ? "–" : recent[at].ToString();
            result.color = at < 0 ? UITheme.MutedText : recent[at] == 'W' ? UITheme.Success : UITheme.Opponent;
        }
        careerNumbers[0].text = life.matches.ToString("N0");
        careerNumbers[1].text = life.matches > 0 ? life.WinRate : "–";
        careerNumbers[2].text = life.matches > 0 || life.kills > 0 || life.deaths > 0 ? life.KillDeathRatio : "–";
        careerNumbers[3].text = life.TimePlayed;
        var record = myProfile.outbreak;
        int extractions = record == null ? 0 : record.extractionCasual + record.extractionNormal + record.extractionHard + record.extractionNightmare;
        int[] totals = { life.kills, life.deaths, life.assists, life.capshots, life.bestStreak,
                         life.wins, life.capsGrabbed, life.pointsCaptured, life.challengesCompleted, extractions };
        for (int i = 0; i < totals.Length; i++) careerNumbers[4 + i].text = totals[i].ToString("N0");
        for (int i = 0; i < careerWeapons.Length; i++)
            careerWeapons[i].text = $"LV {myProfile.Mastery.Level(i)}  ·  {myProfile.Mastery.Kills(i):N0} KILLS";
    }
}
