using UnityEngine;
using UnityEngine.UI;

// The match score strip, top centre: one panel with the clock in the middle, your side on the left and
// the side you're up against on the right, and the goal on a line under it. Local presentation, rebuilt
// from the scoreboard (playerInfo) whenever it changes; it's built inside the clock's "Timer" object,
// which the Manager moves out of the HUD and shows or hides as one group (up while waiting to respawn,
// hidden during a kill cam, the results and the shooting range).
//  - Team modes: your team left, the other team right, in team colours; "YOU'RE BLUE · FIRST TO 50 KILLS".
//  - Free for all and Cap Grab: YOU against the LEADER, or the 2ND while you lead (HudRules.OpponentLabel),
//    named ("LEADER · RUNAR"); "YOU · 1ST" while you lead outright.
//  - Match point (Manager.Cues): the goal line turns gold and says who needs how many more, gently pulsing.
//  - Gun Game: the form each of you is on ("2/4"), and how many kills to the next form or the win.
//  - A progress bar under each score only when there is a target (a kill or cap limit, Gun Game's
//    ladder); a timed match without one shows "MOST KILLS WINS" and a short line in the side's colour.
// The sides show from the countdown on (warmup kills don't count); the clock and goal line throughout.
// A score that changes pops, and its bar eases to the new length (UpdateScoreStripMotion, every frame;
// both off with reduced motion or HUD animations off).
public partial class Manager
{
    private class ScoreSide
    {
        public RectTransform root;
        public Image line, track, fill;
        public Text label, value;
        // The bar's length drawn and wanted (0 to 1), and when the score last changed
        public float shownFill, fillTarget;
        public float poppedAt = -10f;
    }

    private ScoreSide leftSide, rightSide;
    private RectTransform scorePanel;
    private Text scoreGoal;
    private Image scoreGoalBackdrop;

    private const float ScoreBarWidth = 132f;

    private void CreateScoreStrip()
    {
        if (timer == null || leftSide != null) return;
        Transform parent = timer.transform.parent;
        scorePanel = parent.Find("Backdrop") as RectTransform;
        float x = (UITheme.TimerSize.x + UITheme.ScoreSideWidth) / 2f;
        leftSide = NewScoreSide("Score Left", parent, -x);
        rightSide = NewScoreSide("Score Right", parent, x);

        scoreGoal = UITheme.CreateHudLabel(parent, "Score Goal", "", UITheme.ScoreGoalSize, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.Place(scoreGoal.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -(UITheme.ScoreStripHeight + 6f)), new Vector2(520f, UITheme.ScoreGoalHeight));
        scoreGoal.supportRichText = true;
        UITheme.AddShadow(scoreGoal);

        RefreshScoreStrip();
    }

    private static ScoreSide NewScoreSide(string name, Transform parent, float x)
    {
        ScoreSide s = new ScoreSide();
        s.root = UITheme.NewRect(name, parent);
        UITheme.Place(s.root, new Vector2(0.5f, 1f), new Vector2(x, 0f), new Vector2(UITheme.ScoreSideWidth, UITheme.ScoreStripHeight));

        s.label = UITheme.CreateHudLabel(s.root, "Label", "", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleCenter);
        UITheme.Row(s.label.rectTransform, 6f, 16f);
        s.value = UITheme.CreateHudLabel(s.root, "Value", "", UITheme.HudScoreSize, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(s.value, UITheme.FontRole.Data);
        UITheme.Row(s.value.rectTransform, 20f, 36f);
        s.value.supportRichText = true;

        // Without a target: a short line in the side's colour. With one: a bar filling toward it.
        s.line = UITheme.NewImage("Line", s.root, UITheme.HudAccent, 1.5f);
        UITheme.Place(s.line.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(36f, 3f));
        s.track = UITheme.NewImage("Track", s.root, UITheme.HudTrack, 2f);
        UITheme.Place(s.track.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(ScoreBarWidth, 4f));
        s.fill = UITheme.NewImage("Fill", s.track.rectTransform, UITheme.HudAccent, 2f);
        RectTransform fill = s.fill.rectTransform;
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0f, 1f);
        fill.pivot = new Vector2(0f, 0.5f);
        fill.anchoredPosition = Vector2.zero;
        fill.sizeDelta = new Vector2(ScoreBarWidth, 0f);
        fill.localScale = new Vector3(0f, 1f, 1f);
        return s;
    }

    private void RefreshScoreStrip()
    {
        if (leftSide == null) return;
        if (IsCoop)
        {
            if (scorePanel != null)
                scorePanel.sizeDelta = new Vector2(UITheme.TimerSize.x + UITheme.ScoreSideWidth * 2f, UITheme.ScoreStripHeight);
            leftSide.root.gameObject.SetActive(true);
            rightSide.root.gameObject.SetActive(true);
            if (IsOperation) FillSide(leftSide, "OPERATION", $"{OutbreakWave}/{OperationRules.ObjectiveCount}", UITheme.HudAccent, OutbreakWave, OperationRules.ObjectiveCount);
            else if (!OutbreakHasFinalWave) FillSide(leftSide, "ENDLESS WAVE", OutbreakWave.ToString(), UITheme.HudAccent, 0, 0);
            else FillSide(leftSide, "OUTBREAK WAVE", $"{OutbreakWave}/{OutbreakFinalWave}", UITheme.HudAccent, OutbreakWave, OutbreakFinalWave);
            if (ExtractionStarted && OutbreakPhase == CoopPhase.WaveActive)
                FillSide(rightSide, ExtractionBoarding ? "BOARDING" : "RELAY", Mathf.FloorToInt(ExtractionFraction * 100f) + "%", UITheme.HudAccent, ExtractionTicks, ExtractionGoal);
            else if (shownAlarmSeconds > 0 && HasQuest && OutbreakPhase == CoopPhase.Preparing)
                FillSide(rightSide, "ALARM", shownAlarmSeconds + "s", shownAlarmSeconds <= 5 ? UITheme.Danger : UITheme.Warning,
                    shownAlarmSeconds, Mathf.CeilToInt(WaveRules.FacilityPreparationSeconds));
            else FillSide(rightSide, "INFECTED LEFT", (InfectedAlive + InfectedToSpawn + DirectorHordePending).ToString(), UITheme.HudMuted, 0, 0);
            scoreGoal.text = shownCoopLabel ?? "SURVIVE TOGETHER";
            bool showGoal = scoreGoal.text.Length > 0;
            if (scoreGoal.gameObject.activeSelf != showGoal) scoreGoal.gameObject.SetActive(showGoal);
            if (showGoal) scoreGoalBackdrop = UITheme.FitBackdrop(scoreGoalBackdrop, scoreGoal, 12f, UITheme.ScoreGoalHeight);
            if (scoreGoalBackdrop != null && scoreGoalBackdrop.gameObject.activeSelf != showGoal)
                scoreGoalBackdrop.gameObject.SetActive(showGoal);
            return;
        }

        bool showSides = state == GameState.Starting || state == GameState.Deploying || state == GameState.Playing || state == GameState.Ending;
        if (leftSide.root.gameObject.activeSelf != showSides)
        {
            leftSide.root.gameObject.SetActive(showSides);
            rightSide.root.gameObject.SetActive(showSides);
            if (scorePanel != null)
            {
                float width = UITheme.TimerSize.x + (showSides ? UITheme.ScoreSideWidth * 2f : 0f);
                scorePanel.sizeDelta = new Vector2(width, UITheme.ScoreStripHeight);
            }
        }

        string goal = HasKillLimit ? $"FIRST TO {killcount} {ScoreWord}" : $"MOST {ScoreWord} WINS";
        string goalLine;
        // Each side's share of the way to the target, or below 0 for no target
        int target = HasKillLimit ? killcount : 0;

        if (IsTeamMode)
        {
            int myTeam = Mathf.Max(0, GetTeam(LocalActor));
            int otherTeam = 1 - myTeam;
            int mine = TeamKills(myTeam), theirs = TeamKills(otherTeam);
            FillSide(leftSide, TeamNames[myTeam], mine.ToString(), TeamColors[myTeam], mine, target);
            FillSide(rightSide, TeamNames[otherTeam], theirs.ToString(), TeamColors[otherTeam], theirs, target);
            ScoreCues(mine, theirs, target);
            goalLine = MatchPointLine(mine, theirs, target, TeamNames[otherTeam]) ??
                $"<color={TeamHex(myTeam)}>YOU'RE {TeamNames[myTeam]}</color>   ·   {goal}";
        }
        else
        {
            int mine = (myind >= 0 && playerInfo.Count > myind) ? playerInfo[myind].kills : 0;
            int others = 0, rival = -1;
            for (int i = 0; i < playerInfo.Count; i++)
            {
                if (i != myind && (rival < 0 || playerInfo[i].kills > others))
                {
                    others = playerInfo[i].kills;
                    rival = i;
                }
            }
            string rivalName = rival >= 0 ? ShortScoreName(playerInfo[rival].profile.username) : null;
            string opponent = HudRules.OpponentLabel(mine, others) + (rivalName != null ? " · " + rivalName : "");
            string you = mine > others && mine > 0 ? "YOU · 1ST" : "YOU";

            if (IsGunGame)
            {
                string of = $"<size=18><color={UITheme.Hex(UITheme.HudMuted)}>/{GunGameRules.Steps}</color></size>";
                FillSide(leftSide, you, HudRules.GunGameForm(mine) + of, UITheme.HudAccent, mine, GunGameRules.KillsToWin);
                FillSide(rightSide, opponent, HudRules.GunGameForm(others) + of, UITheme.Opponent, others, GunGameRules.KillsToWin);
                int left = GunGameRules.KillsLeftOnStep(mine);
                bool lastForm = GunGameRules.StepFor(mine) == GunGameRules.Ladder.Length - 1;
                // Gun Game's last form and win have their own callouts: only the lead is cued
                ScoreCues(mine, others, 0);
                goalLine = GunGameRules.Unarmed(mine) ? "SNATCH OR SHOVE A KILL TO WIN"
                    : $"{left} {(left == 1 ? "KILL" : "KILLS")} TO {(lastForm ? "THE FINAL GRAB" : "NEXT FORM")}";
            }
            else
            {
                FillSide(leftSide, you, mine.ToString(), UITheme.HudAccent, mine, target);
                FillSide(rightSide, opponent, others.ToString(), UITheme.Opponent, others, target);
                ScoreCues(mine, others, target, rival >= 0 ? playerInfo[rival].actor : -1);
                goalLine = MatchPointLine(mine, others, target, rivalName) ?? goal;
            }
        }

        if (scoreGoal.text != goalLine)
        {
            scoreGoal.text = goalLine;
            scoreGoalBackdrop = UITheme.FitBackdrop(scoreGoalBackdrop, scoreGoal, 12f, UITheme.ScoreGoalHeight);
        }
    }

    // A name short enough for a score side's caption (escaped for rich text)
    private static string ShortScoreName(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        name = name.Trim().ToUpperInvariant();
        if (name.Length > 10) name = name.Substring(0, 10).TrimEnd();
        return ChatUI.Escape(name);
    }

    // The strip as one line for the pause menu's match summary ("YOU 7  ·  LEADER 9"), or null while
    // its sides are hidden (before the countdown)
    public string ScoreSummary => leftSide != null && leftSide.root.gameObject.activeSelf
        ? $"{leftSide.label.text} {leftSide.value.text}   ·   {rightSide.label.text} {rightSide.value.text}"
        : null;

    public string GoalSummary => scoreGoal != null ? scoreGoal.text : null;

    private const float ScorePopTime = 0.35f;

    private void UpdateScoreStripMotion()
    {
        if (leftSide == null) return;
        FitScoreStrip();
        bool motion = HudFeedback.DecorativeMotion && GameSettings.HudAnimations;
        AnimateSide(leftSide, motion);
        AnimateSide(rightSide, motion);
        // Match point: the gold goal line breathes
        if (scoreGoal != null)
        {
            float pulse = matchPointShown && motion ? 1.03f + 0.03f * Mathf.Sin(Time.unscaledTime * 5f) : 1f;
            scoreGoal.rectTransform.localScale = new Vector3(pulse, pulse, 1f);
            if (scoreGoalBackdrop != null) scoreGoalBackdrop.rectTransform.localScale = scoreGoal.rectTransform.localScale;
        }
    }

    internal Rect TouchScoreBounds => scorePanel != null ? Launcher.ScreenBounds(scorePanel) : default;

    private void FitScoreStrip()
    {
        if (scorePanel == null || !(scorePanel.parent is RectTransform strip) || !(strip.parent is RectTransform parent)) return;
        Canvas canvas = strip.GetComponentInParent<Canvas>();
        if (canvas == null) return;
        Camera camera = canvas.rootCanvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.rootCanvas.worldCamera;
        Rect safe = Screen.safeArea;
        float unit = parent.lossyScale.x;
        if (unit <= 0f) return;
        float scale = 1f;
        if (TouchControls.UsingTouch)
        {
            float available = safe.width / (520f * unit);
            float desired = Mathf.Min(.9f, available * .40f) * TouchControls.HudFactor;
            scale = Mathf.Clamp(Mathf.Min(available * .44f, desired), .35f, 1.05f);
        }
        strip.localScale = new Vector3(scale, scale, 1f);
        if (RectTransformUtility.ScreenPointToWorldPointInRectangle(parent,
            new Vector2(safe.center.x, safe.yMax - UITheme.ScoreStripTop * unit), camera, out Vector3 world))
            strip.position = world;
        if (scoreGoal != null)
        {
            scoreGoal.horizontalOverflow = HorizontalWrapMode.Wrap;
            scoreGoal.resizeTextForBestFit = true;
            scoreGoal.resizeTextMinSize = 10;
            scoreGoal.resizeTextMaxSize = UITheme.ScoreGoalSize;
            scoreGoal.rectTransform.sizeDelta = new Vector2(520f, UITheme.ScoreGoalHeight);
            if (scoreGoalBackdrop != null)
                scoreGoalBackdrop.rectTransform.sizeDelta = new Vector2(Mathf.Min(scoreGoal.rectTransform.sizeDelta.x + 24f, scoreGoal.preferredWidth + 24f), UITheme.ScoreGoalHeight);
        }
    }

    private static void AnimateSide(ScoreSide s, bool motion)
    {
        float dt = Time.unscaledDeltaTime;
        s.shownFill = motion ? Mathf.Lerp(s.shownFill, s.fillTarget, LookRules.Ease(8f, dt)) : s.fillTarget;
        if (Mathf.Abs(s.shownFill - s.fillTarget) < 0.001f) s.shownFill = s.fillTarget;
        s.fill.rectTransform.localScale = new Vector3(s.shownFill, 1f, 1f);

        float k = (Time.unscaledTime - s.poppedAt) / ScorePopTime;
        float pop = motion && k < 1f ? 0.3f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(k)) * (1f - k) : 0f;
        s.value.rectTransform.localScale = Vector3.one * (1f + pop);
    }

    private static void FillSide(ScoreSide s, string label, string value, Color color, int score, int target)
    {
        if (s.label.text != label) s.label.text = label;
        // The score itself in its side's colour: you (or your team) cyan, the opposition orange
        Color ink = color;
        ink.a = 1f;
        if (s.value.color != ink) s.value.color = ink;
        if (s.value.text != value)
        {
            if (s.value.text.Length > 0) s.poppedAt = Time.unscaledTime;
            s.value.text = value;
        }
        bool hasTarget = target > 0;
        if (s.track.gameObject.activeSelf != hasTarget) s.track.gameObject.SetActive(hasTarget);
        if (s.line.gameObject.activeSelf == hasTarget) s.line.gameObject.SetActive(!hasTarget);
        color.a = 0.9f;
        if (hasTarget)
        {
            if (s.fill.color != color) s.fill.color = color;
            s.fillTarget = Mathf.Clamp01(score / (float)target);
        }
        else if (s.line.color != color) s.line.color = color;
    }
}