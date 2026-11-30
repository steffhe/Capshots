using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Client-side results UI. Reads the final scoreboard, voting state and persisted profile.
public partial class Manager
{
    private static readonly Color LocalResultRow = new Color(0.035f, 0.15f, 0.28f, 0.98f);
    private RectTransform resultsRoot;
    private RectTransform countdownFill;
    private ResultCosmeticPreview cosmeticPreview;
    private Coroutine rewardRoutine;
    private Coroutine rewardReveal;
    private GameObject levelUpStar;
    private System.Action finishRewards;

    private Text ShowResults(string title, Color color, string kicker, string subtitle)
    {
        foreach (Transform child in endgame) child.gameObject.SetActive(false);
        endgame.gameObject.SetActive(true);
        endgame.SetAsLastSibling();
        Image dim = UITheme.NewImage("Results Dimming", endgame, new Color(0.012f, 0.025f, 0.05f, 0.82f), 0f);
        UITheme.Stretch(dim.rectTransform);
        dim.raycastTarget = true;

        resultsRoot = NewLayer("Results", new Vector2(0.5f, 0.5f), new Vector2(1440f, 864f), dim.transform);
        ResizeResults();

        RectTransform header = ResultsPanel("Outcome", 0f, 0f, 1440f, 150f);
        ResultText(header, "Context", $"MATCH COMPLETE  ·  {LoadingScreen.ModeName((int)mode)}  ·  {CurrentMapName()}  ·  {kicker}", 24, UITheme.AccentText, 14f, 32f, TextAnchor.MiddleCenter);
        List<PlayerInfo> sorted = SortPlayers(playerInfo);
        string winner = ResultWinner(sorted);
        Text outcome = ResultText(header, "Winner", winner ?? title, 48, winner != null ? UITheme.Capshot : color, 44f, 60f, TextAnchor.MiddleCenter);
        string localOutcome = IsTeamMode && winner != null ? $"{title}  ·  {subtitle}" : subtitle;
        ResultText(header, "Local Outcome", localOutcome, 24, UITheme.TextColor, 106f, 32f, TextAnchor.MiddleCenter);
        CanvasGroup outcomeReveal = outcome.gameObject.AddComponent<CanvasGroup>();
        outcomeReveal.alpha = 0f;
        StartCoroutine(RevealOutcome(outcomeReveal));

        int me = LocalActor;
        PlayerInfo local = sorted.Find(p => p.actor == me);
        int place = local == null ? 0 : 1;
        if (local != null)
            foreach (PlayerInfo player in sorted)
                if (player.kills > local.kills) place++;
        RectTransform performance = ResultsPanel("Personal Performance", 0f, 166f, 1440f, 142f);
        AddResultMetric(performance, 0, IsTeamMode ? "TEAM OUTCOME" : "PLACEMENT", IsTeamMode ? title : place > 0 ? Ordinal(place) : "—");
        int eliminations = !IsCapGrab && !IsGunGame ? local?.kills ?? 0 : Summary.kills;
        AddResultMetric(performance, 1, "KILLS", local != null ? eliminations.ToString() : "—");
        AddResultMetric(performance, 2, "K/D", local != null ? MatchResults.KillDeathRatio(eliminations, local.deaths) : "—");
        AddResultMetric(performance, 3, "CAPSHOTS", local != null ? local.capshots.ToString() : "—");
        ResultText(performance, "Tracked Statistics", SummaryText(), 21, UITheme.TextColor, 102f, 32f, TextAnchor.MiddleCenter);

        bool voting = VotingAvailable;
        BuildResultsBoard(ResultsPanel("Scoreboard", 0f, 324f, voting ? 896f : 1440f, 330f), sorted, me);
        if (voting) BuildVotePanel(ResultsPanel("Map Voting", 912f, 324f, 528f, 330f));

        BuildXpPanel(ResultsPanel("XP", 0f, 670f, 800f, 114f), ResultsPanel("Rewards", 816f, 670f, 624f, 114f));
        RectTransform footer = ResultsPanel("Next Match", 0f, 800f, 1440f, 64f);
        Text countdown = ResultText(footer, "Countdown", "", 28, UITheme.TextColor, 4f, 42f);
        Image track = UITheme.NewImage("Countdown Track", footer, UITheme.Track, 3f);
        UITheme.Row(track.rectTransform, 50f, 6f, 0.018f, 0.49f);
        countdownFill = UITheme.NewImage("Remaining", track.transform, UITheme.AccentText, 3f).rectTransform;
        UITheme.Stretch(countdownFill);
        if (HasStateAuthority && !NetworkSession.IsPractice(Runner))
        {
            Button end = ResultsAction(footer, "END LOBBY", 1180f, 236f, () => ConfirmEndLobby(footer));
            UITheme.StyleButtonBackground(end, UITheme.ButtonStyle.Danger);
            MenuNavigation.Focus(end);
        }
        else
        {
            Button leave = ResultsAction(footer, "LEAVE MATCH", 1180f, 236f, NetworkSession.Leave);
            MenuNavigation.Focus(leave);
        }
        CloseVoteControls();
        return countdown;
    }

    private static IEnumerator RevealOutcome(CanvasGroup group)
    {
        const float duration = 0.35f;
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / duration)
        {
            float progress = Mathf.SmoothStep(0f, 1f, t);
            group.alpha = progress;
            if (GameSettings.ScreenShake) group.transform.localScale = Vector3.one * Mathf.Lerp(0.97f, 1f, progress);
            yield return null;
        }
        group.alpha = 1f;
        group.transform.localScale = Vector3.one;
    }

    private string ResultWinner(List<PlayerInfo> sorted)
    {
        if (IsTeamMode)
        {
            int winner = WinningTeam();
            return winner >= 0 ? $"{TeamNames[winner]} WINS" : null;
        }
        if (sorted.Count == 0 || sorted[0].kills <= 0 ||
            (sorted.Count > 1 && sorted[0].kills == sorted[1].kills)) return null;
        return TextRules.Escape(sorted[0].profile.username) + " WINS";
    }

    private void ResizeResults()
    {
        Rect view = ((RectTransform)resultsRoot.parent).rect;
        float scale = Mathf.Max(0.01f, Mathf.Min((view.width - 32f) / 1440f, (view.height - 32f) / 864f));
        if (resultsRoot.localScale.x != scale) resultsRoot.localScale = Vector3.one * scale;
    }

    private RectTransform ResultsPanel(string name, float x, float y, float width, float height)
    {
        Image panel = UITheme.NewImage(name, resultsRoot, UITheme.Panel, UITheme.PanelRadius);
        UITheme.Place(panel.rectTransform, new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(width, height));
        UITheme.PanelChrome(panel);
        return panel.rectTransform;
    }

    private static Text ResultText(Transform parent, string name, string value, int size, Color color,
        float top, float height, TextAnchor alignment = TextAnchor.MiddleLeft, float left = 0f, float right = 1f)
    {
        Text text = UITheme.NewText(name, parent, size, color, alignment);
        UITheme.Row(text.rectTransform, top, height, left, right);
        text.rectTransform.offsetMin += new Vector2(20f, 0f);
        text.rectTransform.offsetMax -= new Vector2(20f, 0f);
        text.supportRichText = true;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = Mathf.Max(13, size - 8);
        text.resizeTextMaxSize = size;
        text.text = value;
        return text;
    }

    private static void AddResultMetric(RectTransform parent, int index, string label, string value)
    {
        float left = index * 0.25f;
        ResultText(parent, label, label, 18, UITheme.MutedText, 12f, 25f, TextAnchor.MiddleCenter, left, left + 0.25f);
        ResultText(parent, label + " Value", value, 41, index == 3 ? UITheme.Capshot : UITheme.TextColor,
            40f, 55f, TextAnchor.MiddleCenter, left, left + 0.25f);
    }

    private void BuildResultsBoard(RectTransform panel, List<PlayerInfo> sorted, int me)
    {
        ResultText(panel, "Heading", "FINAL SCOREBOARD", 24, UITheme.AccentText, 10f, 38f);
        AddResultsCells(panel, 49f, 30f, UITheme.MutedText, "#", "PLAYER", "CAPSHOTS", ScoreWord, "DEATHS", IsCapGrab || IsGunGame ? "" : "K/D");
        Sprite capshot = FeedbackUI.CapshotIcon;
        if (capshot != null)
        {
            Image icon = UITheme.NewImage("Capshot Icon", panel, UITheme.Capshot, 0f);
            icon.sprite = capshot;
            icon.type = Image.Type.Simple;
            UITheme.Place(icon.rectTransform, new Vector2(0.57f, 1f), new Vector2(-65f, -55f), new Vector2(18f, 18f));
        }

        const float viewportHeight = 232f, rowHeight = 44f;
        Image viewport = UITheme.NewImage("Rows", panel, Color.clear, 0f);
        viewport.raycastTarget = true;
        UITheme.Row(viewport.rectTransform, 82f, viewportHeight);
        viewport.gameObject.AddComponent<RectMask2D>();
        RectTransform content = NewLayer("Content", new Vector2(0f, 1f), Vector2.zero, viewport.transform);
        UITheme.Row(content, 0f, Mathf.Max(viewportHeight, sorted.Count * rowHeight));
        ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = viewport.rectTransform;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 38f;
        int localRow = -1;
        for (int index = 0; index < sorted.Count; index++)
        {
            PlayerInfo player = sorted[index];
            bool mine = player.actor == me;
            if (mine) localRow = index;
            Color surface = mine ? LocalResultRow : index % 2 == 0 ? UITheme.Surface : UITheme.SurfaceAlt;
            Image row = UITheme.NewImage("Player", content, surface, 0f);
            UITheme.Row(row.rectTransform, index * rowHeight, rowHeight - 2f);
            if (mine)
            {
                Image rail = UITheme.NewImage("Local Player", row.transform, UITheme.AccentText, 0f);
                UITheme.Place(rail.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(4f, rowHeight - 2f));
            }
            string team = IsTeamMode ? $"<color={TeamHex(player.team)}>{TeamNames[player.team]}</color>  " : "";
            string you = mine ? $"<color={UITheme.Hex(UITheme.AccentText)}>YOU</color>  " : "";
            string name = $"{you}{team}{TextRules.Escape(player.profile.username)}  <size=17><color={UITheme.Hex(UITheme.MutedText)}>LVL {player.profile.level}</color></size>";
            AddResultsCells(row.rectTransform, 0f, rowHeight - 2f, UITheme.TextColor, (index + 1).ToString(),
                name, $"<color={UITheme.Hex(UITheme.Capshot)}>{player.capshots}</color>", player.kills.ToString(),
                player.deaths.ToString(), IsCapGrab || IsGunGame ? "" : MatchResults.KillDeathRatio(player.kills, player.deaths));
            CanvasGroup reveal = row.gameObject.AddComponent<CanvasGroup>();
            reveal.alpha = 0f;
            StartCoroutine(RevealResultRow(reveal, Mathf.Min(index, 8) * 0.035f));
        }
        float overflow = sorted.Count * rowHeight - viewportHeight;
        if (overflow > 0f)
        {
            int firstRow = Mathf.Max(0, localRow - 4);
            content.anchoredPosition = new Vector2(0f, Mathf.Min(firstRow * rowHeight, overflow));
            ResultsAction(panel, "▲", panel.rect.width - 118f, 50f, () => ScrollResults(-rowHeight * 4f), 27f);
            ResultsAction(panel, "▼", panel.rect.width - 62f, 50f, () => ScrollResults(rowHeight * 4f), 27f);
        }

        void ScrollResults(float delta)
        {
            scroll.StopMovement();
            content.anchoredPosition = new Vector2(0f, Mathf.Clamp(content.anchoredPosition.y + delta, 0f, overflow));
        }
    }

    private static IEnumerator RevealResultRow(CanvasGroup group, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        yield return FadeGroup(group, 0.24f);
    }

    private static readonly float[] ResultColumn = { 0f, 0.085f, 0.49f, 0.65f, 0.76f, 0.88f, 1f };
    private static void AddResultsCells(RectTransform parent, float top, float height, Color color, params string[] values)
    {
        for (int i = 0; i < values.Length; i++)
            ResultText(parent, "Cell", values[i], 20, color, top, height, i == 1 ? TextAnchor.MiddleLeft : TextAnchor.MiddleCenter,
                ResultColumn[i], ResultColumn[i + 1]);
    }

    private static string SummaryText()
    {
        MatchSummary summary = Summary;
        List<string> stats = new List<string>();
        if (summary.shots > 0) stats.Add($"ACCURACY {summary.AccuracyPercent}%");
        if (summary.kills > 0)
        {
            stats.Add($"CAPSHOT RATE {summary.CapshotPercent}%");
            stats.Add($"BEST STREAK {summary.bestStreak}");
        }
        if (summary.FavouriteGun != null) stats.Add($"TOP WEAPON {summary.FavouriteGun.ToUpperInvariant()}");
        return string.Join("     ·     ", stats);
    }

    private void BuildXpPanel(RectTransform panel, RectTransform rewards)
    {
        Text gained = ResultText(panel, "XP Earned", $"+{xpGained} XP", 32, UITheme.AccentText, 7f, 40f, right: 0.27f);
        UITheme.AddShadow(gained);
        Text level = ResultText(panel, "Level", "", 24, UITheme.TextColor, 7f, 40f, TextAnchor.MiddleRight, 0.27f, 1f);
        if (FeedbackUI.CapshotIcon != null)
        {
            Image star = UITheme.NewImage("Level Up Star", level.transform, UITheme.Capshot, 0f);
            star.sprite = FeedbackUI.CapshotIcon;
            UITheme.Place(star.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(22f, 22f));
            levelUpStar = star.gameObject;
            levelUpStar.SetActive(false);
        }
        Text progress = ResultText(panel, "Remaining XP", "", 20, UITheme.MutedText, 56f, 24f, TextAnchor.MiddleRight, 0.4f, 1f);
        Image track = UITheme.NewImage("XP Track", panel, UITheme.Track, 4f);
        UITheme.Row(track.rectTransform, 49f, 8f, 0.025f, 0.975f);
        RectTransform fill = UITheme.NewImage("XP Fill", track.transform, UITheme.AccentText, 4f).rectTransform;
        UITheme.Stretch(fill);

        Button skip = ResultsAction(panel, "SKIP ANIMATION", 19f, 222f, () =>
        {
            if (rewardRoutine != null) StopCoroutine(rewardRoutine);
            finishRewards?.Invoke();
        }, 87f);
        int finalLevel = Launcher.myProfile.level;
        List<int> hats = Hats.UnlockedBetween(xpStartLevel, finalLevel);
        List<int> faces = new List<int>();
        for (int face = 0; face < Faces.Count; face++)
            if (Faces.UnlockLevel(face) > xpStartLevel && Faces.UnlockLevel(face) <= finalLevel) faces.Add(face);
        Text rewardTitle = ResultText(rewards, "Rewards Heading", "COSMETIC REWARDS", 23, UITheme.AccentText, 8f, 34f);
        Text rewardName = ResultText(rewards, "Reward", "", 22, UITheme.TextColor, 47f, 32f, left: 0.20f, right: 0.67f);
        RawImage image = new GameObject("Cosmetic Preview", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        image.transform.SetParent(rewards, false);
        UITheme.Place(image.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -36f), new Vector2(112f, 70f));
        image.raycastTarget = false;
        image.enabled = false;

        int rewardIndex = 0, total = hats.Count + faces.Count;
        Button equip = null;
        Button next = ResultsAction(rewards, "NEXT", 507f, 101f, null, 72f);
        next.onClick.AddListener(() =>
        {
            rewardIndex = (rewardIndex + 1) % total;
            ShowReward();
        });
        next.gameObject.SetActive(false);
        Text empty = ResultText(rewards, "Reward Status", total == 0 ? "No cosmetics unlocked this match" : "",
            22, UITheme.MutedText, 42f, 48f);
        equip = ResultsAction(rewards, "EQUIP", 395f, 104f, () =>
        {
            if (rewardIndex < hats.Count) GameSettings.Hat = hats[rewardIndex];
            else GameSettings.Face = faces[rewardIndex - hats.Count];
            UpdateEquipButton();
        }, 72f);
        equip.gameObject.SetActive(false);

        void UpdateEquipButton()
        {
            bool equipped = rewardIndex < hats.Count ? GameSettings.Hat == hats[rewardIndex]
                : GameSettings.Face == faces[rewardIndex - hats.Count];
            equip.interactable = !equipped;
            equip.GetComponentInChildren<Text>().text = equipped ? "EQUIPPED" : "EQUIP";
        }

        void ShowReward()
        {
            bool hat = rewardIndex < hats.Count;
            int index = hat ? hats[rewardIndex] : faces[rewardIndex - hats.Count];
            rewardTitle.text = $"✦  UNLOCKED  {rewardIndex + 1} / {total}";
            rewardTitle.color = UITheme.Capshot;
            rewardName.text = hat ? Hats.Name(index) : Faces.Name(index);
            if (cosmeticPreview == null) cosmeticPreview = resultsRoot.gameObject.AddComponent<ResultCosmeticPreview>();
            image.texture = cosmeticPreview.Draw(hat ? index : Hats.Cap, hat ? GameSettings.Face : index);
            image.enabled = image.texture != null;
            CanvasGroup reveal = image.GetComponent<CanvasGroup>();
            if (reveal == null) reveal = image.gameObject.AddComponent<CanvasGroup>();
            if (rewardReveal != null) StopCoroutine(rewardReveal);
            rewardReveal = StartCoroutine(FadeGroup(reveal, 0.24f));
            equip.gameObject.SetActive(true);
            next.gameObject.SetActive(total > 1);
            UpdateEquipButton();
        }

        ProfileData final = Launcher.myProfile;
        finishRewards = () =>
        {
            DrawResultXp(level, fill, progress, final.level, final.xp);
            empty.enabled = total == 0;
            if (total > 0) ShowReward();
            skip.interactable = false;
            rewardRoutine = null;
            finishRewards = null;
        };
        rewardRoutine = StartCoroutine(FillXp(level, fill, progress));
    }

    private static Button ResultsAction(RectTransform parent, string label, float x, float width, UnityEngine.Events.UnityAction action, float top = -1f)
    {
        Image face = UITheme.NewImage(label, parent, UITheme.Surface, UITheme.ControlRadius);
        UITheme.Place(face.rectTransform, new Vector2(0f, 0.5f), new Vector2(x, 0f), new Vector2(width, 42f));
        if (top >= 0f)
            UITheme.Place(face.rectTransform, new Vector2(0f, 1f), new Vector2(x, 21f - top), new Vector2(width, 42f));
        face.raycastTarget = true;
        Button button = face.gameObject.AddComponent<Button>();
        button.targetGraphic = face;
        UITheme.StyleButtonBackground(button, UITheme.ButtonStyle.Secondary);
        Text caption = ResultText(face.transform, "Label", label, 19, UITheme.TextColor, 0f, 42f, TextAnchor.MiddleCenter);
        caption.rectTransform.offsetMin = new Vector2(4f, caption.rectTransform.offsetMin.y);
        caption.rectTransform.offsetMax = new Vector2(-4f, caption.rectTransform.offsetMax.y);
        if (action != null) button.onClick.AddListener(action);
        return button;
    }

    public bool LeavingEndsResultsLobby => Ending && HasStateAuthority && !NetworkSession.IsPractice(Runner);

    private void ConfirmEndLobby(RectTransform footer)
    {
        if (!HasStateAuthority || footer.Find("Confirm End Lobby") != null) return;
        Transform previous = footer.Find("END LOBBY");
        previous.gameObject.SetActive(false);
        RectTransform confirm = NewLayer("Confirm End Lobby", new Vector2(0f, 0.5f), Vector2.zero, footer);
        UITheme.Stretch(confirm);
        Button cancel = ResultsAction(confirm, "CANCEL", 848f, 190f, () =>
        {
            Destroy(confirm.gameObject);
            previous.gameObject.SetActive(true);
            MenuNavigation.Focus(previous.GetComponent<Button>());
        });
        Button end = ResultsAction(confirm, "END LOBBY FOR EVERYONE", 1054f, 362f, EndResultsLobby);
        UITheme.StyleButtonBackground(end, UITheme.ButtonStyle.Danger);
        MenuNavigation.Focus(cancel);
    }

    private void DrawResultXp(Text levelText, RectTransform fill, Text progress, int level, float xp)
    {
        int needed = ProfileData.XpToNextLevel(level);
        bool levelledUp = level > xpStartLevel;
        levelText.text = levelledUp ? $"LEVEL UP   {xpStartLevel} → {level}" : $"LEVEL {level}";
        levelText.color = levelledUp ? UITheme.Capshot : UITheme.TextColor;
        if (levelUpStar != null && levelUpStar.activeSelf != levelledUp) levelUpStar.SetActive(levelledUp);
        fill.anchorMax = new Vector2(Mathf.Clamp01(xp / needed), 1f);
        progress.text = $"{Mathf.CeilToInt(Mathf.Max(0, needed - xp))} XP TO NEXT LEVEL";
    }

    private IEnumerator FillXp(Text levelText, RectTransform fill, Text progress)
    {
        int level = xpStartLevel;
        float xp = xpStartXp;
        ProfileData final = Launcher.myProfile;

        DrawResultXp(levelText, fill, progress, level, xp);
        yield return new WaitForSecondsRealtime(0.9f);

        // About 1.5 seconds for the whole gain, however big, rolling over into new levels
        float rate = Mathf.Max(60f, xpGained / 1.5f);
        float given = 0f;
        while (given < xpGained)
        {
            float step = Mathf.Min(rate * Time.unscaledDeltaTime, xpGained - given);
            given += step;
            xp += step;
            bool levelledUp = false;
            while (level < final.level && xp >= ProfileData.XpToNextLevel(level))
            {
                xp -= ProfileData.XpToNextLevel(level);
                level++;
                levelledUp = true;
            }
            if (levelledUp) FeedbackUI.LevelUp();
            DrawResultXp(levelText, fill, progress, level, xp);
            yield return null;
        }

        finishRewards?.Invoke();
    }

}
