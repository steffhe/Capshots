using UnityEngine;
using UnityEngine.UI;

// The home page profile card's lower rows, under the badge, name and XP bar (Launcher.Home builds the
// card): the worn cap and face (a shortcut to Customize), the friend tag (click to copy) and friends
// online (opens Friends), reached with a controller down from the badge and pencil, then the main gun, win rate and K/D, the last five results and the cloud
// sync status. Also tints the level badge by tier (MenuRules.BadgeTier). Main menu only, local display;
// refreshed from Update when what it shows changes.
public partial class Launcher
{
    private const float ProfileCardHeight = 156f;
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
        UITheme.Row(rule.rectTransform, 92f, 1f);
        rule.rectTransform.offsetMin = new Vector2(16f, rule.rectTransform.offsetMin.y);
        rule.rectTransform.offsetMax = new Vector2(-16f, rule.rectTransform.offsetMax.y);

        // Row 1: look, friend tag, friends online
        RectTransform first = UITheme.NewRect("Social Row", card);
        UITheme.Row(first, 100f, 26f);
        first.offsetMin = new Vector2(16f, first.offsetMin.y);
        first.offsetMax = new Vector2(-16f, first.offsetMax.y);

        Image look = UITheme.NewImage("Look", first, UITheme.Surface, UITheme.ControlRadius);
        look.raycastTarget = true;
        UITheme.Place(look.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(62f, 26f));
        lookHat = UITheme.NewImage("Cap", look.transform, Color.white, 0f);
        lookHat.preserveAspect = true;
        UITheme.Place(lookHat.rectTransform, new Vector2(0f, 0.5f), new Vector2(4f, 0f), new Vector2(24f, 24f));
        lookFace = UITheme.NewImage("Face", look.transform, Color.white, 0f);
        lookFace.preserveAspect = true;
        UITheme.Place(lookFace.rectTransform, new Vector2(1f, 0.5f), new Vector2(-4f, 0f), new Vector2(26f, 18f));
        lookButton = MiniButton(look, () => OnTopNav(CustomizeTab));
        lookButton.targetGraphic = look;

        tagText = UITheme.NewText("Tag", first, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        tagText.raycastTarget = true;
        tagText.supportRichText = true;
        tagText.rectTransform.offsetMin = new Vector2(72f, 0f);
        tagText.rectTransform.offsetMax = new Vector2(-112f, 0f);
        tagText.horizontalOverflow = HorizontalWrapMode.Wrap;
        tagButton = MiniButton(tagText, CopyFriendTag);
        tagButton.targetGraphic = tagText;

        Image online = UITheme.NewImage("Friends Online", first, UITheme.Surface, UITheme.ControlRadius);
        online.raycastTarget = true;
        UITheme.Place(online.rectTransform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(104f, 26f));
        friendsOnlineText = UITheme.NewText("Text", online.transform, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleCenter);
        UITheme.SetFont(friendsOnlineText, UITheme.FontRole.Data);
        friendsOnlineButton = MiniButton(online, OpenFriendsFromCard);
        friendsOnlineButton.targetGraphic = online;

        // Row 2: main gun and stats, recent form, sync
        RectTransform second = UITheme.NewRect("Stats Row", card);
        UITheme.Row(second, 130f, 18f);
        second.offsetMin = new Vector2(16f, second.offsetMin.y);
        second.offsetMax = new Vector2(-16f, second.offsetMax.y);

        mainGunIcon = UITheme.NewImage("Main Gun", second, UITheme.TextColor, 0f);
        mainGunIcon.preserveAspect = true;
        UITheme.Place(mainGunIcon.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(28f, 18f));
        statsLine = UITheme.NewText("Stats", second, UITheme.MenuCaptionSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        statsLine.supportRichText = true;
        statsLine.rectTransform.offsetMin = new Vector2(34f, 0f);
        statsLine.rectTransform.offsetMax = new Vector2(-150f, 0f);

        for (int i = 0; i < formDots.Length; i++)
        {
            formDots[i] = UITheme.NewImage("Result " + i, second, UITheme.Track, 4f);
            UITheme.Place(formDots[i].rectTransform, new Vector2(1f, 0.5f), new Vector2(-90f - 12f * (formDots.Length - 1 - i), 0f), new Vector2(8f, 8f));
        }

        syncDot = UITheme.NewImage("Sync", second, UITheme.MutedText, 3f);
        UITheme.Place(syncDot.rectTransform, new Vector2(1f, 0.5f), new Vector2(-72f, 0f), new Vector2(6f, 6f));
        syncText = UITheme.NewText("Sync Text", second, UITheme.MenuCaptionSize - 1, UITheme.MutedText, TextAnchor.MiddleRight);
        UITheme.SetFont(syncText, UITheme.FontRole.Data);
        UITheme.Place(syncText.rectTransform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(64f, 18f));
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
    // right from the home column comes here. Rewired when the row's buttons change.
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
            across.selectOnRight = lookButton;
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
}
