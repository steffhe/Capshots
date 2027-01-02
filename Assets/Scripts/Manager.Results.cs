using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Client-side results UI. Reads the final scoreboard, voting state and persisted profile.
public partial class Manager
{
    private RectTransform resultsRoot;
    private RectTransform countdownFill;
    private ResultCosmeticPreview cosmeticPreview;
    private Coroutine rewardRoutine;
    private Coroutine rewardReveal;
    private GameObject levelUpStar;
    private System.Action finishRewards;
    private RectTransform resultVotePage, resultReportPage, resultSessionPage;
    private Button resultVoteTab, resultReportTab, resultSessionTab;
    private enum ResultPage { Vote, Board, Session }
    private bool resultShowingVote;
    private bool? compactResultLayout;
    private RectTransform resultBoardViewport, resultBoardContent;
    private Button resultBoardUp, resultBoardDown;
    private int resultBoardRows;
    private ScrollRect resultBoardScroll;
    private Text resultBoardRange;
    private MenuDialog resultEndDialog;
    private Button partyReturnButton, partyContinueButton, partyRematchButton;

    private Text ShowResults(string title, Color color, string kicker, string subtitle)
    {
        foreach (Transform child in endgame) child.gameObject.SetActive(false);
        endgame.gameObject.SetActive(true);
        endgame.SetAsLastSibling();
        Color shade = UITheme.Backdrop;
        shade.a = 0.82f;
        Image dim = UITheme.NewImage("Results Dimming", endgame, shade, 0f);
        UITheme.Stretch(dim.rectTransform);
        dim.raycastTarget = true;

        RectTransform safe = UITheme.NewSafeArea(dim.transform, "Results Safe Area");
        resultsRoot = NewLayer("Results", new Vector2(0.5f, 0.5f), new Vector2(1440f, 864f), safe);
        compactResultLayout = null;
        resultVotePage = resultReportPage = resultSessionPage = null;
        resultVoteTab = resultReportTab = resultSessionTab = null;
        resultBoardViewport = resultBoardContent = null;
        resultBoardUp = resultBoardDown = null;
        resultBoardScroll = null;
        resultBoardRange = null;
        CloseResultEndDialog();
        partyReturnButton = partyContinueButton = partyRematchButton = null;
        voteButtons.Clear();
        voteInstruction = null;
        // Build all panels at their canonical sizes before the responsive pass. Calling
        // ResizeResults before the footer exists would cache a layout that never ran.
        Image frame = UITheme.NewImage("Results Frame", resultsRoot, UITheme.Backdrop, UITheme.PanelRadius);
        UITheme.Stretch(frame.rectTransform);
        frame.rectTransform.offsetMin = new Vector2(-16f, -16f);
        frame.rectTransform.offsetMax = new Vector2(16f, 16f);
        frame.transform.SetAsFirstSibling();

        bool voting = !IsCoop && VotingAvailable;
        RectTransform header = ResultsPanel("Outcome", 0f, 0f, 1440f, voting ? 120f : 150f);
        ResultText(header, "Context", IsCoop ? $"OUTBREAK DEBRIEF  ·  {CurrentMapName()}  ·  {OutbreakDifficulty.ToString().ToUpperInvariant()}" : $"MATCH COMPLETE  ·  {LoadingScreen.ModeName((int)mode)}  ·  {CurrentMapName()}  ·  {kicker}", 20, UITheme.MutedText, voting ? 6f : 14f, voting ? 24f : 32f, TextAnchor.MiddleCenter);
        List<PlayerInfo> sorted = SortPlayers(playerInfo);
        string winner = ResultWinner(sorted)?.ToUpperInvariant();
        Text outcome = ResultText(header, "Winner", winner ?? title, 48, winner != null ? UITheme.TextColor : color, voting ? 30f : 44f, voting ? 52f : 60f,
            TextAnchor.MiddleCenter, IsTeamMode ? 0.3f : 0f, IsTeamMode ? 0.7f : 1f);
        UITheme.SetFont(outcome, UITheme.FontRole.Display);
        outcome.resizeTextMinSize = 22;
        if (IsTeamMode)
        {
            for (int team = 0; team < 2; team++)
            {
                float left = team == 0 ? 0.12f : 0.7f;
                Text score = ResultText(header, TeamNames[team] + " Score", TeamKills(team).ToString(), 42, TeamColors[team],
                    voting ? 30f : 44f, voting ? 48f : 54f, TextAnchor.MiddleCenter, left, left + 0.18f);
                UITheme.SetFont(score, UITheme.FontRole.Data);
                ResultText(header, TeamNames[team] + " Label", TeamNames[team], 16, TeamColors[team],
                    voting ? 82f : 99f, 24f, TextAnchor.MiddleCenter, left, left + 0.18f);
            }
        }
        string localOutcome = IsTeamMode ? title : subtitle;
        ResultText(header, "Local Outcome", localOutcome, 22, color, voting ? 84f : 106f, voting ? 28f : 32f, TextAnchor.MiddleCenter, IsTeamMode ? .30f : 0f, IsTeamMode ? .70f : 1f);
        if (voting)
        {
            Image rail = UITheme.NewImage("Outcome Accent", header, color, 2f);
            UITheme.Place(rail.rectTransform, new Vector2(0f,.5f), new Vector2(8f,0f), new Vector2(4f,80f));
        }
        CanvasGroup outcomeReveal = outcome.gameObject.AddComponent<CanvasGroup>();
        outcomeReveal.alpha = 0f;
        StartCoroutine(RevealOutcome(outcomeReveal));

        CountSessionMatch();
        int me = LocalActor;
        PlayerInfo local = sorted.Find(p => p.actor == me);
        int place = local == null ? 0 : 1;
        if (local != null)
            foreach (PlayerInfo player in sorted)
                if (player.kills > local.kills) place++;
        RectTransform performance = ResultsPanel("Personal Performance", 0f, voting ? 200f : 166f, 1440f, voting ? 112f : 142f);
        if (IsCoop) BuildCoopDebrief(performance, sorted, local, me);
        else
        {
            AddResultMetric(performance, 0, IsTeamMode ? "TEAM OUTCOME" : "PLACEMENT", IsTeamMode ? title : place > 0 ? Ordinal(place) : "—",
                IsTeamMode && title == "VICTORY" ? UITheme.Success : IsTeamMode && title == "DEFEAT" ? UITheme.DangerText : UITheme.TextColor);
            int eliminations = !IsCapGrab && !IsGunGame && !IsObjectiveCapMode ? local?.kills ?? 0 : Summary.kills;
            string ratio = local != null ? MatchResults.KillDeathRatio(eliminations, local.deaths) : null;
            string score = ResultScoreLabel;
            if (IsDomination)
            {
                AddResultMetric(performance, 1, "CAPTURES", local != null ? local.captures.ToString() : "—");
                AddResultMetric(performance, 2, "ZONE TIME", local != null ? HudRules.ClockText(local.zoneSeconds) : "—");
                AddResultMetric(performance, 3, "KILLS", local != null ? eliminations.ToString() : "—", UITheme.TextColor);
            }
            else
            {
                if (score != null)
                {
                    AddResultMetric(performance, 1, score, local == null ? "—" : IsGunGame ? GunGameStep(local) : local.kills.ToString());
                    AddResultMetric(performance, 2, "KILLS", local != null ? eliminations.ToString() : "—");
                }
                else
                {
                    AddResultMetric(performance, 1, "KILLS", local != null ? eliminations.ToString() : "—");
                    AddResultMetric(performance, 2, "K/D", ratio ?? "—");
                }
                AddResultMetric(performance, 3, "CAPSHOTS", local != null ? local.capshots.ToString() : "—");
            }
            // Where the mode's own numbers take the K/D's place, it leads the line underneath
            string summary = SummaryText(IsDomination || score != null ? ratio : null, IsDomination && local != null ? local.capshots : -1);
            ResultText(performance, "Tracked Statistics", string.IsNullOrEmpty(summary) ? "YOUR MATCH PERFORMANCE" : summary, 18, UITheme.MutedText, 80f, 28f, TextAnchor.MiddleCenter);

            if (voting)
            {
                RectTransform tabs = ResultsPanel("Result navigation", 0f, 132f, 1440f, 56f);
                bool session = HasSessionPage;
                float split = session ? 1f / 3f : .5f;
                resultVoteTab = ResultTab(tabs, "NEXT MAP", 0f, split, () => ShowResultPage(ResultPage.Vote));
                resultReportTab = ResultTab(tabs, "MATCH SCOREBOARD", split, session ? split * 2f : 1f, () => ShowResultPage(ResultPage.Board));
                if (session) resultSessionTab = ResultTab(tabs, "SESSION", split * 2f, 1f, () => ShowResultPage(ResultPage.Session));
                // All pages occupy exactly the same space. Personal performance stays visible.
                resultVotePage = ResultsPanel("Map Voting", 0f, 324f, 1440f, 350f);
                resultReportPage = ResultsPanel("Scoreboard", 0f, 324f, 1440f, 350f);
                if (session) resultSessionPage = ResultsPanel("Session", 0f, 324f, 1440f, 350f);
                BuildResultsBoard(resultReportPage, sorted, me);
                if (session) BuildSessionPanel(resultSessionPage, me);
                BuildVotePanel(resultVotePage);
                ShowResultPage(ResultPage.Vote);
            }
            else BuildResultsBoard(ResultsPanel("Scoreboard",0f,324f,1440f,330f),sorted,me);
        }

        BuildXpPanel(ResultsPanel("XP", 0f, voting ? 686f : 670f, 800f, 114f), ResultsPanel("Rewards", 816f, voting ? 686f : 670f, 624f, 114f));
        RectTransform footer = ResultsPanel("Next Match", 0f, voting ? 812f : 800f, 1440f, 64f);
        Text countdown = ResultText(footer, "Countdown", "", 28, UITheme.TextColor, 4f, 42f, right:.49f);
        countdown.resizeTextMinSize = 14;
        UITheme.SetFont(countdown, UITheme.FontRole.Data);
        Image track = UITheme.NewImage("Countdown Track", footer, UITheme.Track, 3f);
        UITheme.Row(track.rectTransform, 50f, 6f, 0.018f, 0.49f);
        countdownFill = UITheme.NewImage("Remaining", track.transform, UITheme.AccentText, 3f).rectTransform;
        UITheme.Stretch(countdownFill);
        if (HasStateAuthority && !NetworkSession.IsPractice(Runner))
        {
            Button end = ResultsAction(footer, "END LOBBY", DedicatedParty ? 1184f : 1180f, DedicatedParty ? 232f : 236f, ConfirmEndLobby);
            UITheme.StyleButtonBackground(end, UITheme.ButtonStyle.Danger);
            end.GetComponentInChildren<Text>().color = UITheme.DangerText;
            if (DedicatedParty)
            {
                partyReturnButton = ResultsAction(footer, "RETURN TO LOBBY", 808f, 238f, () => PartyAction(false, false));
                partyContinueButton = ResultsAction(footer, IsCoop ? "PLAY AGAIN" : "NEXT MAP NOW", 1056f, 238f, () => PartyAction(true, IsCoop));
                if (!IsCoop)
                    partyRematchButton = ResultsAction(footer, "REMATCH", 0f, 180f, () => PartyAction(true, true));
                // The highlighted button is what happens anyway when the countdown runs out
                Button usual = PartyPlaysOn ? partyContinueButton : partyReturnButton;
                UITheme.StyleButtonBackground(usual, UITheme.ButtonStyle.Primary);
                usual.GetComponentInChildren<Text>().color = UITheme.AccentInk;
                UITheme.Row(countdown.rectTransform, 4f, 42f, 0f, .46f);
                countdown.rectTransform.offsetMin = new Vector2(20f, countdown.rectTransform.offsetMin.y);
                countdown.rectTransform.offsetMax = new Vector2(-20f, countdown.rectTransform.offsetMax.y);
                UITheme.Row(track.rectTransform, 50f, 6f, .018f, .46f);
                RefreshPartyResultActions();
            }
            MenuNavigation.Focus(voting ? resultVoteTab : end);
        }
        else
        {
            Button leave = ResultsAction(footer, "LEAVE MATCH", 1180f, 236f, NetworkSession.Leave);
            Button usual = leave;
            if (OfflineRun)
            {
                usual = ResultsAction(footer, "PLAY AGAIN", 932f, 236f, RestartRun);
                UITheme.StyleButtonBackground(usual, UITheme.ButtonStyle.Primary);
                usual.GetComponentInChildren<Text>().color = UITheme.AccentInk;
            }
            MenuNavigation.Focus(voting ? resultVoteTab : usual);
        }
        ResizeResults();
        CloseVoteControls();
        return countdown;
    }

    // Outbreak shares rewards and the footer, but does not rank squadmates competitively.
    private int DebriefClearedWaves => Mathf.Max(0, ContainmentClearedWave);

    private void BuildCoopDebrief(RectTransform performance, List<PlayerInfo> squad, PlayerInfo local, int me)
    {
        int kills = 0, revives = 0, scrap = 0;
        foreach (PlayerInfo member in squad)
        {
            kills += member.kills; revives += member.revives; scrap += member.scrapEarned;
        }
        AddResultMetric(performance, 0, IsOperation ? "OBJECTIVES" : "WAVES CLEARED", IsOperation ? $"{DebriefClearedWaves}/{OperationRules.ObjectiveCount}" : DebriefClearedWaves.ToString(), UITheme.AccentText);
        AddResultMetric(performance, 1, "SQUAD ELIMINATIONS", kills.ToString());
        AddResultMetric(performance, 2, "SQUAD REVIVES", revives.ToString());
        AddResultMetric(performance, 3, "SCRAP EARNED", scrap.ToString(), UITheme.Capshot);
        string personal = local != null
            ? $"YOUR RUN  ·  {local.damageDealt:N0} DAMAGE  ·  {local.scrapSpent:N0} SPENT  ·  {local.doorScrap:N0} GATE SCRAP  ·  {local.revives} REVIVES"
            : "YOUR RUN  ·  NO PLAYER STATISTICS AVAILABLE";
        ResultText(performance, "Personal", personal, 21, UITheme.TextColor, 102f, 32f, TextAnchor.MiddleCenter);

        RectTransform board = ResultsPanel("Squad contributions", 0f, 324f, 1010f, 330f);
        ResultText(board, "Heading", "SQUAD CONTRIBUTIONS", 25, UITheme.AccentText, 9f, 35f);
        squad.Sort((x, y) => x.actor.CompareTo(y.actor));
        string[] labels = { "KILLS", "CAPS", "REVIVES", "DOWNS", "SCRAP" };
        for (int i = 0; i < labels.Length; i++)
        {
            float left = 0.39f + i * 0.122f;
            Text heading = ResultText(board, labels[i], labels[i], 16, UITheme.MutedText, 48f, 23f, TextAnchor.MiddleCenter, left, left + 0.122f);
            heading.rectTransform.offsetMin += new Vector2(-12f, 0f);
            heading.rectTransform.offsetMax += new Vector2(12f, 0f);
        }
        for (int i = 0; i < squad.Count && i < WaveRules.MaxSurvivors; i++)
        {
            PlayerInfo member = squad[i];
            bool mine = member.actor == me;
            Image row = UITheme.NewImage("Squad row", board, mine ? UITheme.Track : UITheme.Surface, 6f);
            UITheme.Row(row.rectTransform, 76f + i * 61f, 56f, 0.015f, 0.985f);
            string name = TextRules.Escape(member.profile.username) + (mine ? "  /  YOU" : "");
            ResultText(row.transform, "Name", name, 21, mine ? UITheme.AccentText : UITheme.TextColor, 3f, 26f, right: 0.39f);
            var titles = new List<string>();
            if (awards != null)
                foreach (MatchAwards.Award award in awards)
                    if (award.actor == member.actor) titles.Add(award.title);
            ResultText(row.transform, "Awards", titles.Count > 0 ? string.Join(" · ", titles) : $"ELIMINATED {member.deaths} TIME(S)",
                14, titles.Count > 0 ? UITheme.Capshot : UITheme.MutedText, 29f, 23f, right: 0.39f);
            string[] values = { member.kills.ToString(), member.capshots.ToString(), member.revives.ToString(), member.downs.ToString(), member.scrapEarned.ToString() };
            for (int col = 0; col < values.Length; col++)
            {
                float left = 0.39f + col * 0.122f;
                Text value = ResultText(row.transform, labels[col], values[col], 24, col == 1 ? UITheme.Capshot : UITheme.TextColor,
                    5f, 46f, TextAnchor.MiddleCenter, left, left + 0.122f);
                value.rectTransform.offsetMin += new Vector2(-12f, 0f);
                value.rectTransform.offsetMax += new Vector2(12f, 0f);
                UITheme.SetFont(value, UITheme.FontRole.Data);
            }
        }

        RectTransform mission = ResultsPanel("Mission report", 1026f, 324f, 414f, 330f);
        string reportTitle = HasQuest ? "OPERATION REPORT" : "SURVIVAL REPORT";
        int complete = QuestRules.Count(FacilityContractsDone);
        int archives = QuestRules.Count(SecretArchives);
        int downs = 0;
        foreach (PlayerInfo member in squad) downs += member.downs;
        int contractPoints = Mathf.Clamp(Mathf.RoundToInt(15f * complete / Mathf.Max(1, facilityContracts.Count)), 0, 15);
        int archivePoints = Mathf.Clamp(Mathf.RoundToInt(10f * archives / Mathf.Max(1, SecretRules.ArchiveCount)), 0, 10);
        int cachePoints = SecretPuzzleComplete ? 5 : 0;
        int survivalPoints = Mathf.Clamp(10 - downs * 2, 0, 10);
        if (HasQuest && CoopExtracted)
        {
            // Transparent 100-point rubric; no reward or matchmaking consequences.
            int score = 60 + contractPoints + archivePoints + cachePoints + survivalPoints;
            string grade = score >= 95 ? "S" : score >= 85 ? "A" : score >= 70 ? "B" : "C";
            reportTitle = $"EXTRACTION / {grade} · {score}/100";
        }
        ResultText(mission, "Heading", reportTitle, 25, UITheme.AccentText, 9f, 35f);
        if (HasQuest)
        {
            DebriefLine(mission, 0, "REACTOR", PowerRestored ? "ONLINE" : "OFFLINE", PowerRestored);
            DebriefLine(mission, 1, "PATIENT ZERO", QuestComplete ? "CONTAINED" : "INCOMPLETE", QuestComplete);
            DebriefLine(mission, 2, "EXTRACTION", CoopExtracted ? "SUCCESS · 60 PTS" : "NOT EXTRACTED", CoopExtracted);
            DebriefLine(mission, 3, "CONTRACTS", $"{complete}/{facilityContracts.Count}" + (CoopExtracted ? $" · {contractPoints}/15 PTS" : ""), false);
            DebriefLine(mission, 4, "ARCHIVES", $"{archives}/{SecretRules.ArchiveCount}" + (CoopExtracted ? $" · {archivePoints}/10 PTS" : ""), false);
            DebriefLine(mission, 5, "CLASSIFIED CACHE", CoopExtracted ? $"{cachePoints}/5 PTS" : SecretPuzzleComplete ? "RECOVERED" : "NOT FOUND", SecretPuzzleComplete);
            DebriefLine(mission, 6, "RUN TIME / SURVIVAL", HudRules.ClockText(Mathf.CeilToInt(SecretRunTicks * Runner.DeltaTime)) + (CoopExtracted ? $" · {survivalPoints}/10 PTS" : ""), false);
        }
        else
        {
            DebriefLine(mission, 0, "WAVE REACHED", OutbreakWave.ToString(), false);
            DebriefLine(mission, 1, "MODE", OutbreakEndless ? "ENDLESS" : "SURVIVAL", false);
            DebriefLine(mission, 2, "OUTCOME", OutbreakPhase == CoopPhase.Victory ? "SURVIVED" : "OVERRUN", OutbreakPhase == CoopPhase.Victory);
            if (local != null) DebriefLine(mission, 3, "UNSPENT SCRAP", local.scrap.ToString(), false);
        }
        int best = FacilityBalanceEnabled ? Profile.outbreak.ContainmentBest(OutbreakDifficulty, OutbreakEndless)
            : Profile.outbreak.Best(OutbreakDifficulty, OutbreakEndless);
        DebriefLine(mission, 7, "PERSONAL BEST", IsOperation ? $"{best}/{OperationRules.ObjectiveCount} OBJECTIVES" : $"WAVE {best}", best > 0 && DebriefClearedWaves >= best);
    }

    private static void DebriefLine(RectTransform panel, int index, string label, string value, bool complete)
    {
        float top = 48f + index * 32f;
        ResultText(panel, label, label, 15, UITheme.MutedText, top, 29f, right: 0.55f);
        ResultText(panel, label + " Value", value, 17, complete ? UITheme.Success : UITheme.TextColor,
            top, 29f, TextAnchor.MiddleRight, 0.51f, 1f);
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

    // Everyone's own game, as the match ends: the winners' drones (the winning team, or the sole top
    // scorer) beam until they're removed. Nobody wins a draw or a co-op run.
    private void ShowWinnerFaces()
    {
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
            if (IsMatchWinner(p.ActorId)) p.Triumph();
        }
    }

    // Whether this player won the match: on the winning team, or its sole top scorer (as the results
    // banner says). Nobody wins a draw or a co-op run.
    private bool IsMatchWinner(int actor)
    {
        if (IsCoop) return false;
        if (IsTeamMode)
        {
            int team = WinningTeam();
            return team >= 0 && GetTeam(actor) == team;
        }
        List<PlayerInfo> sorted = SortPlayers(playerInfo);
        return ResultWinner(sorted) != null && sorted[0].actor == actor;
    }

    private string ResultWinner(List<PlayerInfo> sorted)
    {
        if (IsCoop) return null;
        if (IsTeamMode)
        {
            int winner = WinningTeam();
            return winner >= 0 ? $"{TeamNames[winner]} WINS" : null;
        }
        if (sorted.Count == 0 || sorted[0].kills <= 0 ||
            (sorted.Count > 1 && sorted[0].kills == sorted[1].kills)) return null;
        return TextRules.Escape(sorted[0].profile.username) + " WINS";
    }

    private Button ResultTab(RectTransform parent,string label,float left,float right,UnityEngine.Events.UnityAction action)
    {
        // NewImage intentionally disables raycasts. Use the shared real button, not a
        // decorative image, so pointer, touch and controller can all switch pages.
        Button button = UITheme.NewButton(parent, label, UITheme.ButtonStyle.Secondary, action, UITheme.MenuHeadingSize, 48f);
        RectTransform rect = (RectTransform)button.transform;
        UITheme.Row(rect, 4f, 48f, left, right);
        rect.offsetMin += new Vector2(4f, 0f);
        rect.offsetMax -= new Vector2(4f, 0f);
        button.targetGraphic.raycastTarget = true;
        Text caption = button.GetComponentInChildren<Text>();
        caption.resizeTextForBestFit = true;
        caption.resizeTextMinSize = 14;
        caption.resizeTextMaxSize = UITheme.MenuHeadingSize;
        caption.horizontalOverflow = HorizontalWrapMode.Wrap;
        caption.verticalOverflow = VerticalWrapMode.Truncate;
        return button;
    }

    private void ShowResultPage(ResultPage page)
    {
        if (resultVotePage == null || resultReportPage == null) return;
        bool vote = page == ResultPage.Vote;
        resultShowingVote = vote;
        resultVotePage.gameObject.SetActive(vote);
        resultReportPage.gameObject.SetActive(page == ResultPage.Board);
        if (resultSessionPage != null) resultSessionPage.gameObject.SetActive(page == ResultPage.Session);
        UITheme.StyleButton(resultVoteTab, vote ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, UITheme.MenuHeadingSize);
        UITheme.StyleButton(resultReportTab, page == ResultPage.Board ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, UITheme.MenuHeadingSize);
        if (resultSessionTab != null)
            UITheme.StyleButton(resultSessionTab, page == ResultPage.Session ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, UITheme.MenuHeadingSize);
        RefreshVotes();
        if (page == ResultPage.Board) RefreshResultBoardScroll();
        if (MenuNavigation.UsingGamepad)
            MenuNavigation.Focus(vote ? resultVoteTab : page == ResultPage.Board ? resultReportTab : resultSessionTab);
    }

    private void ResizeResults()
    {
        Rect view = ((RectTransform)resultsRoot.parent).rect;
        bool compact = view.width < view.height * 1.15f;
        float width = compact ? 960f : 1440f;
        float height = resultVotePage != null ? (compact ? 1210f : 876f) : compact ? (IsCoop ? 1324f : 986f) : 864f;
        if (compactResultLayout != compact)
        {
            compactResultLayout = compact;
            resultsRoot.sizeDelta = new Vector2(width,height);
            bool voting = resultVotePage != null;
            MovePanel("Outcome", 0f, 0f, width, voting ? 120f : 150f);
            if (voting)
            {
                MovePanel("Result navigation", 0f, 132f, width, 56f);
                MovePanel("Personal Performance", 0f, 200f, width, 112f);
                MovePanel("Map Voting", 0f, 324f, width, compact ? 558f : 350f);
                MovePanel("Scoreboard", 0f, 324f, width, compact ? 558f : 350f);
                MovePanel("Session", 0f, 324f, width, compact ? 558f : 350f);
                if (resultVoteTab != null) resultVoteTab.transform.parent.SetAsLastSibling();
            }
            else
            {
                MovePanel("Personal Performance", 0f, 166f, width, 142f);
                if (IsCoop)
                {
                    MovePanel("Squad contributions", 0f, 324f, compact ? width : 1010f, 330f);
                    MovePanel("Mission report", compact ? 0f : 1026f, compact ? 666f : 324f, compact ? width : 414f, 330f);
                }
                else MovePanel("Scoreboard", 0f, 324f, width, 330f);
            }
            float xpTop = voting ? (compact ? 894f : 686f) : compact && IsCoop ? 1008f : 670f;
            MovePanel("XP", 0f, xpTop, compact ? width : 800f, 114f);
            MovePanel("Rewards", compact ? 0f : 816f, compact ? xpTop + 126f : xpTop, compact ? width : 624f, 114f);
            MovePanel("Next Match", 0f, compact ? xpTop + 252f : voting ? 812f : 800f, width, 64f);
            if (resultsRoot.Find("Rewards") is RectTransform rewards)
            {
                float rewardWidth = compact ? width : 624f;
                MoveAction(rewards.Find("EQUIP"), rewardWidth - 229f);
                MoveAction(rewards.Find("NEXT"), rewardWidth - 117f);
            }
            if (resultsRoot.Find("Next Match") is RectTransform footer)
            {
                string[] actions = DedicatedParty && HasStateAuthority
                    ? (IsCoop ? new[] { "RETURN TO LOBBY", "PLAY AGAIN", "END LOBBY" }
                        : new[] { "RETURN TO LOBBY", "REMATCH", "NEXT MAP NOW", "END LOBBY" })
                    : OfflineRun ? new[] { "PLAY AGAIN", "LEAVE MATCH" }
                    : new[] { HasStateAuthority && !NetworkSession.IsPractice(Runner) ? "END LOBBY" : "LEAVE MATCH" };
                float buttonWidth = LobbyPresentationRules.FooterActionWidth(width, actions.Length, compact);
                float firstX = LobbyPresentationRules.FooterActionLeft(width, actions.Length, buttonWidth, 0);
                float textEnd = Mathf.Clamp01((firstX - 12f) / width);
                if (footer.Find("Countdown") is RectTransform label)
                {
                    UITheme.Row(label, 4f, 42f, 0f, textEnd);
                    label.offsetMin += new Vector2(20f, 0f);
                    label.offsetMax -= new Vector2(12f, 0f);
                }
                if (footer.Find("Countdown Track") is RectTransform track)
                    UITheme.Row(track, 50f, 6f, .018f, textEnd);
                for (int i = 0; i < actions.Length; i++)
                    ResizePartyAction(footer.Find(actions[i]), LobbyPresentationRules.FooterActionLeft(width, actions.Length, buttonWidth, i), buttonWidth);
            }
            if (voting) LayoutVoteCards(compact);
            if (resultBoardViewport != null)
            {
                float viewportHeight = (voting ? (compact ? 558f : 350f) : 330f) - 98f;
                float y = resultBoardContent.anchoredPosition.y;
                UITheme.Row(resultBoardViewport,82f,viewportHeight);
                UITheme.Row(resultBoardContent,0f,Mathf.Max(viewportHeight,resultBoardRows*ScoreboardRowHeight));
                float overflow = Mathf.Max(0f,resultBoardRows*ScoreboardRowHeight-viewportHeight);
                resultBoardContent.anchoredPosition = new Vector2(0f,Mathf.Clamp(y,0f,overflow));
                MoveAction(resultBoardUp.transform,width-118f);
                MoveAction(resultBoardDown.transform,width-62f);
                if (resultBoardScroll != null) resultBoardScroll.StopMovement();
                RefreshResultBoardScroll();
            }
        }
        float scale = Mathf.Max(0.01f, Mathf.Min((view.width - 32f) / (width+32f), (view.height - 32f) / (height+32f)));
        if (resultsRoot.localScale.x != scale) resultsRoot.localScale = Vector3.one * scale;

        void MovePanel(string name,float x,float y,float w,float h)
        {
            if (resultsRoot.Find(name) is RectTransform panel)
                UITheme.Place(panel,new Vector2(0f,1f),new Vector2(x,-y),new Vector2(w,h));
        }
        void ResizePartyAction(Transform action, float x, float w)
        {
            if (action is RectTransform rect)
            {
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, .5f);
                rect.anchoredPosition = new Vector2(x, 0f);
                rect.sizeDelta = new Vector2(w, 44f);
            }
        }
        void MoveAction(Transform action,float x)
        {
            if (action is RectTransform rect) rect.anchoredPosition = new Vector2(x,rect.anchoredPosition.y);
        }
    }

    private RectTransform ResultsPanel(string name, float x, float y, float width, float height)
    {
        Image panel = UITheme.NewImage(name, resultsRoot, UITheme.Panel, UITheme.PanelRadius);
        UITheme.Place(panel.rectTransform, new Vector2(0f, 1f), new Vector2(x, -y), new Vector2(width, height));
        UITheme.PanelChrome(panel, false);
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

    private static void AddResultMetric(RectTransform parent, int index, string label, string value, Color? valueColor = null)
    {
        float left = index * 0.25f;
        ResultText(parent, label, label, 16, UITheme.MutedText, 6f, 23f, TextAnchor.MiddleCenter, left, left + 0.25f);
        UITheme.SetFont(ResultText(parent, label + " Value", value, 36, valueColor ?? (index == 3 ? UITheme.Capshot : UITheme.TextColor),
            28f, 48f, TextAnchor.MiddleCenter, left, left + 0.25f), UITheme.FontRole.Data);
        if (index > 0)
        {
            Image divider = UITheme.NewImage("Metric Divider", parent, UITheme.Hairline, 0f);
            UITheme.Place(divider.rectTransform, new Vector2(left, 1f), new Vector2(0f, -12f), new Vector2(1f, 60f));
        }
    }

    private void BuildResultsBoard(RectTransform panel, List<PlayerInfo> sorted, int me)
    {
        BuildBoardHeader(panel, "FINAL SCOREBOARD");
        // The live scoreboard uses wider cell padding. Fit the same columns in narrower result layouts.
        foreach (Transform child in panel)
            if (child.name == "Cell" && child is RectTransform cell) InsetResultBoardCell(cell);
        if (panel.Find("Capshot Icon") is RectTransform capshotIcon)
            capshotIcon.gameObject.SetActive(false); // the column heading already identifies capshots
        resultBoardRange = ResultText(panel, "Visible Players", "", 16, UITheme.MutedText, 8f, 38f, TextAnchor.MiddleRight, .42f, .85f);
        float viewportHeight = Mathf.Max(100f,panel.rect.height - 98f);

        Image viewport = UITheme.NewImage("Rows", panel, Color.clear, 0f);
        viewport.raycastTarget = true;
        UITheme.Row(viewport.rectTransform, 82f, viewportHeight);
        viewport.gameObject.AddComponent<RectMask2D>();
        RectTransform content = NewLayer("Content", new Vector2(0f, 1f), Vector2.zero, viewport.transform);
        UITheme.Row(content, 0f, Mathf.Max(viewportHeight, sorted.Count * ScoreboardRowHeight));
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
            ScoreboardRow row = CreateBoardRow(content, index);
            FillBoardRow(row, player, index, mine);
            foreach (Text cell in row.Cells) InsetResultBoardCell(cell.rectTransform);
            // Competition ranks match the personal placement: tied scores share the rank.
            if (!IsTeamMode)
            {
                int rank = index + 1;
                while (rank > 1 && sorted[rank-2].kills == player.kills) rank--;
                row.Cells[0].text = rank.ToString();
            }
            CanvasGroup reveal = row.Plate.gameObject.AddComponent<CanvasGroup>();
            reveal.alpha = 0f;
            StartCoroutine(RevealResultRow(reveal, Mathf.Min(index, 8) * 0.035f));
        }
        float overflow = Mathf.Max(0f,sorted.Count * ScoreboardRowHeight - viewportHeight);
        int visible = Mathf.Max(1, Mathf.FloorToInt(viewportHeight / ScoreboardRowHeight));
        int firstRow = Mathf.Max(0, localRow - visible / 2);
        content.anchoredPosition = new Vector2(0f,Mathf.Min(firstRow*ScoreboardRowHeight,overflow));
        resultBoardRows = sorted.Count;
        resultBoardViewport = viewport.rectTransform;
        resultBoardContent = content;
        resultBoardUp = ResultsAction(panel,"▲",panel.rect.width-118f,50f,()=>ScrollResults(-1),27f);
        resultBoardDown = ResultsAction(panel,"▼",panel.rect.width-62f,50f,()=>ScrollResults(1),27f);
        resultBoardScroll = scroll;
        scroll.onValueChanged.AddListener(_ => RefreshResultBoardScroll());
        RefreshResultBoardScroll();

        void ScrollResults(int direction)
        {
            scroll.StopMovement();
            int rows = Mathf.Max(1, Mathf.FloorToInt(viewport.rectTransform.rect.height / ScoreboardRowHeight) - 1);
            float delta = direction * rows * ScoreboardRowHeight;
            float limit = Mathf.Max(0f,content.rect.height-viewport.rectTransform.rect.height);
            content.anchoredPosition = new Vector2(0f,Mathf.Clamp(content.anchoredPosition.y+delta,0f,limit));
            RefreshResultBoardScroll();
        }
    }

    private static void InsetResultBoardCell(RectTransform cell)
    {
        cell.offsetMin += new Vector2(-12f, 0f);
        cell.offsetMax += new Vector2(12f, 0f);
    }

    private void RefreshResultBoardScroll()
    {
        if (resultBoardViewport == null || resultBoardContent == null || resultBoardUp == null || resultBoardDown == null) return;
        float viewportHeight = resultBoardViewport.rect.height;
        float limit = Mathf.Max(0f, resultBoardContent.rect.height - viewportHeight);
        float y = Mathf.Clamp(resultBoardContent.anchoredPosition.y, 0f, limit);
        bool overflow = limit > .5f;
        resultBoardUp.gameObject.SetActive(overflow);
        resultBoardDown.gameObject.SetActive(overflow);
        resultBoardUp.interactable = overflow && y > .5f;
        resultBoardDown.interactable = overflow && y < limit - .5f;
        if (resultBoardRange == null) return;
        int first = Mathf.Clamp(Mathf.FloorToInt(y / ScoreboardRowHeight) + 1, 1, Mathf.Max(1, resultBoardRows));
        int last = Mathf.Min(resultBoardRows, Mathf.CeilToInt((y + viewportHeight) / ScoreboardRowHeight));
        resultBoardRange.text = resultBoardRows == 0 ? "NO PLAYER STATS"
            : overflow ? $"{first}–{Mathf.Max(first, last)} OF {resultBoardRows} PLAYERS" : $"{resultBoardRows} PLAYERS";
    }

    private static IEnumerator RevealResultRow(CanvasGroup group, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        yield return FadeGroup(group, 0.24f);
    }

    // What the player's own score counts on the results, in modes that don't score kills (null for those
    // that do). Domination has no personal score: it shows captures and zone time.
    private string ResultScoreLabel => IsGoldenCap ? "SECONDS HELD" : IsGunGame ? "STEP" : IsCapHeist || IsCapGrab ? ScoreWord : null;

    private static string SummaryText(string ratio, int capshots)
    {
        MatchSummary summary = Summary;
        List<string> stats = new List<string>();
        if (ratio != null) stats.Add($"K/D {ratio}");
        if (capshots >= 0) stats.Add($"CAPSHOTS {capshots}");
        if (summary.shots > 0) stats.Add($"ACCURACY {summary.AccuracyPercent}%");
        if (summary.kills > 0)
        {
            stats.Add($"CAPSHOT RATE {summary.CapshotPercent}%");
            stats.Add($"BEST STREAK {summary.bestStreak}");
        }
        if (summary.assists > 0) stats.Add($"ASSISTS {summary.assists}");
        if (summary.FavouriteGun != null) stats.Add($"TOP WEAPON {summary.FavouriteGun.ToUpperInvariant()}");
        return string.Join("     ·     ", stats);
    }

    private void BuildXpPanel(RectTransform panel, RectTransform rewards)
    {
        Text gained = ResultText(panel, "XP Earned", $"+{xpGained} XP", 32, UITheme.AccentText, 7f, 40f, right: 0.27f);
        UITheme.SetFont(gained, UITheme.FontRole.Data);
        UITheme.AddShadow(gained);
        Text level = ResultText(panel, "Level", "", 24, UITheme.TextColor, 7f, 40f, TextAnchor.MiddleRight, 0.27f, 1f);
        UITheme.SetFont(level, UITheme.FontRole.Data);
        if (UITheme.Sparkle != null)
        {
            Image star = UITheme.NewImage("Level Up Star", level.transform, UITheme.Capshot, 0f);
            star.sprite = UITheme.Sparkle;
            UITheme.Place(star.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0f), new Vector2(22f, 22f));
            levelUpStar = star.gameObject;
            levelUpStar.SetActive(false);
        }
        Text progress = ResultText(panel, "Remaining XP", "", 18, UITheme.MutedText, 68f, 42f, TextAnchor.MiddleRight, 0.36f, 1f);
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
        var unlocks = new List<(bool Hat, bool Finish, int Id, int Level, bool Skin, bool Hands)>();
        foreach (int hat in Hats.UnlockedBetween(xpStartLevel, finalLevel))
            unlocks.Add((true, false, hat, Hats.UnlockLevel(hat), false, false));
        foreach (int face in Faces.DisplayOrder())
            if (!Faces.IsExclusive(face) && Faces.UnlockLevel(face) > xpStartLevel && Faces.UnlockLevel(face) <= finalLevel)
                unlocks.Add((false, false, face, Faces.UnlockLevel(face), false, false));
        for (int id = 1; id < GunFinishes.Count; id++)
        {
            int threshold = GunFinishes.UnlockLevel(id);
            if (threshold > xpStartLevel && threshold <= finalLevel)
                unlocks.Add((false, true, id, threshold, false, false));
        }
        for (int id = 1; id < DroneSkins.Count; id++)
        {
            int threshold = DroneSkins.UnlockLevel(id);
            if (threshold > xpStartLevel && threshold <= finalLevel)
                unlocks.Add((false, false, id, threshold, true, false));
        }
        for (int id = 1; id < HandStyles.Count; id++)
        {
            int threshold = HandStyles.UnlockLevel(id);
            if (threshold > xpStartLevel && threshold <= finalLevel)
                unlocks.Add((false, false, id, threshold, false, true));
        }
        unlocks.Sort((a, b) => a.Level != b.Level ? a.Level.CompareTo(b.Level) : b.Hat.CompareTo(a.Hat));
        Text rewardTitle = ResultText(rewards, "Rewards Heading", "COSMETIC REWARDS", 23, UITheme.AccentText, 8f, 34f);
        UITheme.SetFont(rewardTitle, UITheme.FontRole.Display);
        Text rewardName = ResultText(rewards, "Reward", "", 22, UITheme.TextColor, 52f, 48f, left: 0.20f, right: 0.63f);
        RawImage image = new GameObject("Cosmetic Preview", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        image.transform.SetParent(rewards, false);
        UITheme.Place(image.rectTransform, new Vector2(0f, 1f), new Vector2(16f, -36f), new Vector2(112f, 70f));
        image.raycastTarget = false;
        image.enabled = false;

        int rewardIndex = 0, total = unlocks.Count;
        Button equip = null;
        Button next = ResultsAction(rewards, "NEXT", 507f, 101f, null, 64f);
        next.onClick.AddListener(() =>
        {
            rewardIndex = (rewardIndex + 1) % total;
            ShowReward();
        });
        next.gameObject.SetActive(false);
        Text empty = ResultText(rewards, "Reward Status", "", 22, UITheme.MutedText, 42f, 48f);
        if (total == 0) ShowNextUnlock();
        equip = ResultsAction(rewards, "EQUIP", 395f, 104f, () =>
        {
            var unlocked = unlocks[rewardIndex];
            if (unlocked.Hands) GameSettings.HandStyle = unlocked.Id;
            else if (unlocked.Skin) GameSettings.DroneSkin = unlocked.Id;
            else if (unlocked.Finish) GameSettings.GunFinish = unlocked.Id;
            else if (unlocked.Hat) GameSettings.Hat = unlocked.Id;
            else GameSettings.Face = unlocked.Id;
            UpdateEquipButton();
        }, 64f);
        UITheme.StyleButtonBackground(equip, UITheme.ButtonStyle.Primary);
        equip.GetComponentInChildren<Text>().color = UITheme.AccentInk;
        equip.gameObject.SetActive(false);

        // Nothing unlocked this match: what comes next, and how far away it is
        void ShowNextUnlock()
        {
            ProfileData profile = Launcher.myProfile;
            if (!MenuRules.NextCosmetic(profile.level, out bool isHat, out int id))
            {
                empty.text = "All level rewards earned";
                return;
            }
            int at = isHat ? Hats.UnlockLevel(id) : Faces.UnlockLevel(id);
            rewardTitle.text = "NEXT UNLOCK";
            rewardName.text = isHat ? Hats.Name(id) : Faces.Name(id);
            empty.text = $"Level {at}  ·  {MenuRules.XpUntilLevel(profile.level, profile.xp, at):N0} XP to go";
            UITheme.Row(rewardName.rectTransform, 40f, 30f);
            UITheme.Row(empty.rectTransform, 70f, 30f);
            foreach (Text line in new[] { rewardName, empty })
            {
                line.rectTransform.offsetMin += new Vector2(144f, 0f);
                line.rectTransform.offsetMax -= new Vector2(20f, 0f);
            }
            if (cosmeticPreview == null) cosmeticPreview = resultsRoot.gameObject.AddComponent<ResultCosmeticPreview>();
            image.texture = cosmeticPreview.Draw(isHat ? id : Hats.Cap, isHat ? GameSettings.Face : id);
            image.enabled = image.texture != null;
        }

        void UpdateEquipButton()
        {
            var unlocked = unlocks[rewardIndex];
            bool equipped = unlocked.Hands ? GameSettings.HandStyle == unlocked.Id : unlocked.Skin ? GameSettings.DroneSkin == unlocked.Id : unlocked.Finish ? GameSettings.GunFinish == unlocked.Id :
                unlocked.Hat ? GameSettings.Hat == unlocked.Id : GameSettings.Face == unlocked.Id;
            equip.interactable = !equipped;
            equip.GetComponentInChildren<Text>().text = equipped ? "EQUIPPED" : "EQUIP";
        }

        void ShowReward()
        {
            var unlocked = unlocks[rewardIndex];
            bool hat = unlocked.Hat;
            int index = unlocked.Id;
            int unlockLevel = unlocked.Level;
            rewardTitle.text = $"{MenuRules.RarityName(unlockLevel)}  ·  UNLOCKED  {rewardIndex + 1}/{total}";
            rewardTitle.color = UITheme.CosmeticRarityColor(unlockLevel);
            rewardTitle.resizeTextForBestFit = true;
            rewardTitle.resizeTextMinSize = 14;
            rewardTitle.resizeTextMaxSize = 23;
            if (unlocked.Hands)
            {
                // A swatch of the shell: the preview studio draws heads only
                rewardName.text = HandStyles.Name(index) + " hands";
                image.texture = Texture2D.whiteTexture;
                image.color = DroneBody.SkinColor(HandStyles.LookOf(index).ShellRgb);
            }
            else if (unlocked.Skin)
            {
                rewardName.text = DroneSkins.Name(index) + " drone skin";
                if (cosmeticPreview == null) cosmeticPreview = resultsRoot.gameObject.AddComponent<ResultCosmeticPreview>();
                image.color = Color.white;
                image.texture = cosmeticPreview.Draw(GameSettings.Hat, GameSettings.Face, index);
            }
            else if (unlocked.Finish)
            {
                rewardName.text = GunFinishes.Name(index) + " finish";
                image.texture = CosmeticIcons.WeaponFinish(index);
                image.color = Color.white;
            }
            else
            {
                rewardName.text = hat ? Hats.Name(index) : Faces.Name(index);
                if (cosmeticPreview == null) cosmeticPreview = resultsRoot.gameObject.AddComponent<ResultCosmeticPreview>();
                image.color = Color.white;
                image.texture = cosmeticPreview.Draw(hat ? index : Hats.Cap, hat ? GameSettings.Face : index);
            }
            image.enabled = image.texture != null;
            CanvasGroup reveal = image.GetComponent<CanvasGroup>();
            if (reveal == null) reveal = image.gameObject.AddComponent<CanvasGroup>();
            if (rewardReveal != null) StopCoroutine(rewardReveal);
            rewardReveal = StartCoroutine(FadeGroup(reveal, 0.38f));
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
        if (GameSettings.ReducedMotion || xpGained <= 0) finishRewards?.Invoke();
        else rewardRoutine = StartCoroutine(FillXp(level, fill, progress));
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
        button.gameObject.AddComponent<MenuSoundHook>();
        if (action != null) button.onClick.AddListener(action);
        return button;
    }

    private void RefreshPartyResultActions()
    {
        if (partyReturnButton != null) partyReturnButton.interactable = PartyActionsAvailable;
        if (partyContinueButton != null) partyContinueButton.interactable = PartyActionsAvailable;
        if (partyRematchButton != null) partyRematchButton.interactable = PartyActionsAvailable;
    }

    public bool LeavingEndsResultsLobby => Ending && HasStateAuthority && !NetworkSession.IsPractice(Runner);

    private void ConfirmEndLobby()
    {
        if (!HasStateAuthority || closingResults || resultEndDialog != null || MenuDialog.IsOpen) return;
        resultEndDialog = MenuDialog.Open("End lobby?", "This ends the lobby for everyone and returns all players to the main menu.",
            "END LOBBY", UITheme.ButtonStyle.Danger, () =>
            {
                resultEndDialog = null;
                if (Object != null && Object.IsValid && HasStateAuthority && !closingResults && !ResultsDeadline.ExpiredOrNotRunning(Runner))
                    EndResultsLobby();
            }, onCancel: () => resultEndDialog = null);
        // Prefer the safe action when a controller opens a destructive confirmation.
        MenuNavigation.Focus(resultEndDialog.Cancel);
    }

    private void CloseResultEndDialog()
    {
        if (resultEndDialog != null) resultEndDialog.Close();
        resultEndDialog = null;
    }

    private void DrawResultXp(Text levelText, RectTransform fill, Text progress, int level, float xp)
    {
        int needed = ProfileData.XpToNextLevel(level);
        bool levelledUp = level > xpStartLevel;
        levelText.text = levelledUp ? $"LEVEL UP   {xpStartLevel} TO {level}" : $"LEVEL {level}";
        levelText.color = levelledUp ? UITheme.Capshot : UITheme.TextColor;
        if (levelUpStar != null && levelUpStar.activeSelf != levelledUp) levelUpStar.SetActive(levelledUp);
        fill.anchorMax = new Vector2(Mathf.Clamp01(xp / needed), 1f);
        progress.text = $"{Mathf.CeilToInt(Mathf.Max(0, needed - xp))} XP TO NEXT LEVEL";
        if (PracticePvp)
        {
            progress.text = "50% PRACTICE XP  ·  " + progress.text;
            progress.resizeTextForBestFit = true;
            progress.resizeTextMinSize = 12;
            progress.resizeTextMaxSize = 20;
        }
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
