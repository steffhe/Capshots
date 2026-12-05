using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// How a match opens and closes for the local player:
// - Intro: the loading screen fades away and a cinematic band brings in the mode, the map's name and
//   the rules (stepping aside early if a fight starts).
// - Ending: clear the combat notifications, announce match completion on a cinematic band, replay the final elimination when available, then fade
//   through the outcome banner and awards. Results and voting follow the host's tick deadlines.
public partial class Manager
{
    // How long everyone stays frozen on the result banner before the cut to the results
    private const float FinalPlayTime = 1.5f;
    private const float ExtractionFinalPlayTime = 5f;
    private float FinalPlayDuration => IsCoop && CoopExtracted && HasQuest ? ExtractionFinalPlayTime : FinalPlayTime;
    private const float BannerTime = 1.6f;
    private const float BannerRevealTime = 0.65f;
    private const float CutFadeTime = 0.5f;
    private const float AwardsFadeIn = 0.4f;
    private const float ResultsFadeIn = 0.5f;
    // The host removes the bodies just after everyone has cut away from the frozen match
    private const float DespawnDelay = FinalPlayTime + BannerTime + CutFadeTime + 0.3f;
    private const float ResultsTime = 22f;

    // XP earned this match and the reason for the last award (the result), for the results screen
    private int xpGained;
    private int xpStartLevel;
    private int xpStartXp;

    private Volume endVolume;
    private AwardStage activeAwardsStage;
    private bool showingFinishView;
    private bool showingFinalPlay;
    internal bool EndScreenHasCursor => matchEnded && !showingFinishView;

    // Where the level bar starts on the results screen: the profile as the match began
    private void RememberStartingXp()
    {
        xpStartLevel = Launcher.myProfile.level;
        xpStartXp = Launcher.myProfile.xp;
        xpGained = 0;
    }

    #region Intro

    private Coroutine introRoutine;

    private void PlayIntro()
    {
        LoadingScreen.Hide(0.3f);
        if (state == GameState.Ending) return;
        // Carrying on after the host left: no need to introduce the map again
        if (resumed)
        {
            ShowMessage(HasStateAuthority ? "YOU'RE THE HOST NOW" : "NEW HOST: THE MATCH GOES ON", PopupQueue.Kind.Urgent);
            GameSfx.Play2D(GameSfx.Alert, 0.024f);
            return;
        }
        introRoutine = StartCoroutine(IntroBanner());
    }

    // A cinematic band across the screen: the mode as a blue heading, the map's name large, the goal
    // and the rules under a divider. Holds about 3.5 s and fades, sooner once the local player hits or
    // is hit, so it never sits over a fight.
    private IEnumerator IntroBanner()
    {
        yield return new WaitForSecondsRealtime(0.8f);

        string goal;
        if (IsCoop) goal = OutbreakEndless ? "ENDLESS: SURVIVE AS LONG AS YOU CAN" : $"SURVIVE {OutbreakFinalWave} WAVES TOGETHER";
        else if (IsGunGame) goal = $"{GunGameRules.KillsPerStep} KILLS WITH EACH GUN FORM, THEN SNATCH OR SHOVE A KILL TO WIN";
        else if (HasKillLimit) goal = IsTeamMode ? $"FIRST TEAM TO {killcount} {ScoreWord}" : $"FIRST TO {killcount} {ScoreWord}";
        else goal = $"MOST {ScoreWord} IN {Mathf.Max(1, matchlength / 60)} MIN";
        string dot = $"<color={UITheme.Hex(UITheme.HudMuted)}>   ·   </color>";
        string rules = "";
        if (IsCoop) rules = $"NO FRIENDLY FIRE  /  UPGRADE BETWEEN WAVES  /  BOSS EVERY {WaveRules.BossInterval} WAVES";
        if (HasKillLimit && HasTimeLimit) rules = $"{Mathf.Max(1, matchlength / 60)} MIN TIME LIMIT";
        if (IsTeamMode) rules += (rules.Length > 0 ? dot : "") + $"<color={TeamHex(0)}>{TeamNames[0]}</color>  VS  <color={TeamHex(1)}>{TeamNames[1]}</color>";
        if (IsDomination) rules += dot + "HOLD POINTS TO SCORE";

        RectTransform root = BuildMapIntro(LoadingScreen.ModeName((int)mode), CurrentMapName(), goal, rules, out CanvasGroup group, out RectTransform content, out Image line);
        group.alpha = 0f;

        // Fade in with the text rising and the accent line growing, hold, fade out
        int combat = FeedbackUI.CombatEvents;
        bool motion = HudFeedback.DecorativeMotion;
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.5f)
        {
            float e = Mathf.SmoothStep(0f, 1f, t);
            group.alpha = e;
            content.anchoredPosition = new Vector2(0f, motion ? -20f * (1f - e) : 0f);
            line.rectTransform.sizeDelta = new Vector2(UITheme.AnnounceAccentSize.x * e, UITheme.AnnounceAccentSize.y);
            yield return null;
        }
        group.alpha = 1f;
        content.anchoredPosition = Vector2.zero;
        line.rectTransform.sizeDelta = UITheme.AnnounceAccentSize;

        for (float t = 0f; t < 3.5f && FeedbackUI.CombatEvents == combat; t += Time.unscaledDeltaTime) yield return null;
        float fade = FeedbackUI.CombatEvents == combat ? 0.6f : 0.25f;
        for (float t = 0f; t < 1f && state != GameState.Ending; t += Time.unscaledDeltaTime / fade)
        {
            group.alpha = 1f - t;
            yield return null;
        }
        Destroy(root.gameObject);
        introRoutine = null;
    }

    // The map intro's band (also used by the UI capture tool): the mode as a blue heading, the map's
    // name large, then the goal and the rules under a divider
    public static RectTransform BuildMapIntro(string modeName, string mapName, string goal, string rules,
        out CanvasGroup group, out RectTransform content, out Image line, Transform parent = null)
    {
        RectTransform root = NewLayer("Map Intro", new Vector2(0.5f, 0.66f), new Vector2(0f, 260f), parent);
        root.anchorMin = new Vector2(0f, 0.66f);
        root.anchorMax = new Vector2(1f, 0.66f);
        root.sizeDelta = new Vector2(0f, 260f);
        group = root.gameObject.AddComponent<CanvasGroup>();
        group.interactable = group.blocksRaycasts = false;

        UITheme.NewCinemaBand(root, 0f, 260f, 0.82f);
        content = UITheme.NewRect("Content", root);
        UITheme.Place(content, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1200f, 260f));

        line = UITheme.NewImage("Line", content, UITheme.HudAccent, 1.5f);
        UITheme.Place(line.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 96f), UITheme.AnnounceAccentSize);
        Text heading = UITheme.NewAnnounceText("Mode", content, 20, UITheme.HudAccent, 72f, 1100f, true);
        heading.text = modeName.ToUpperInvariant();
        Text map = UITheme.NewAnnounceText("Map", content, 80, UITheme.HudText, 18f, 1180f, true);
        map.text = mapName.ToUpperInvariant();
        map.horizontalOverflow = HorizontalWrapMode.Wrap;
        map.resizeTextForBestFit = true;
        map.resizeTextMinSize = 40;
        map.resizeTextMaxSize = 80;
        Image divider = UITheme.NewImage("Divider", content, UITheme.AnnounceDivider, 0f);
        UITheme.Place(divider.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -32f), new Vector2(320f, 1f));
        Text objective = UITheme.NewAnnounceText("Goal", content, 22, UITheme.HudText, -58f, 1100f, true);
        objective.text = goal;
        Text info = UITheme.NewAnnounceText("Rules", content, 15, UITheme.HudMuted, -90f, 1100f);
        info.text = rules;
        return root;
    }

    // The match complete band (also used by the UI capture tool): why the match ended over MATCH COMPLETE
    public static RectTransform BuildMatchComplete(string reason, Transform parent = null)
    {
        RectTransform announcement = NewLayer("Match Complete", new Vector2(0.5f, 0.66f), new Vector2(0f, 170f), parent);
        announcement.anchorMin = new Vector2(0f, 0.66f);
        announcement.anchorMax = new Vector2(1f, 0.66f);
        announcement.sizeDelta = new Vector2(0f, 170f);
        UITheme.NewCinemaBand(announcement, 0f, 170f, 0.82f);
        Image line = UITheme.NewImage("Line", announcement, UITheme.HudAccent, 1.5f);
        UITheme.Place(line.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 52f), UITheme.AnnounceAccentSize);
        Text kicker = UITheme.NewAnnounceText("Reason", announcement, 18, UITheme.HudAccent, 30f, 1100f, true);
        kicker.text = reason;
        Text complete = UITheme.NewAnnounceText("Title", announcement, 56, UITheme.HudText, -18f, 1100f, true);
        complete.text = "MATCH COMPLETE";
        return announcement;
    }

    private void ClearWarmupView()
    {
        pendingDeathReplay = null;
        StopReplay();
        DeathCam.End();
    }

    private IEnumerator RevealDeployment()
    {
        Image black = UITheme.NewImage("Deployment Fade", MatchCanvas, Color.black, 0f);
        UITheme.Stretch(black.rectTransform);
        yield return null;
        while (state == GameState.Deploying && Player.Local == null) yield return null;
        yield return FadeImage(black, 1f, 0f, CutFadeTime);
        Destroy(black.gameObject);
    }

    #endregion

    #region Ending

    // Whether the match is over, from the networked state: players and guns stop taking input
    public bool Ending => Object != null && Object.IsValid && State == GameState.Ending;

    // Host: removes everyone's body once they've all cut away to the results
    private void DespawnPlayers()
    {
        // A copy, since despawning takes a player out of Player.All
        foreach (Player p in Player.All.ToArray())
        {
            if (p.Object != null && p.Object.IsValid) Runner.Despawn(p.Object);
        }
    }

    // Cosmetic rescue shuttle, separate from the crashed map prop. Reuses the existing final-play slot.
    private IEnumerator PlayEvacuationShot(float duration)
    {
        if (mapcam == null) { yield return new WaitForSecondsRealtime(duration); yield break; }
        Camera camera = mapcam.GetComponentInChildren<Camera>(true);
        if (camera == null) { yield return new WaitForSecondsRealtime(duration); yield break; }
        MapCamera director = camera.GetComponent<MapCamera>();
        if (director == null) director = mapcam.GetComponent<MapCamera>();
        bool wasDirected = director != null && director.enabled;
        if (director != null) director.enabled = false;
        Vector3 oldPosition = camera.transform.position;
        Quaternion oldRotation = camera.transform.rotation;
        float oldFov = camera.fieldOfView;
        DeathCam.End();
        if (Player.Local != null && Player.Local.cameraParent != null) Player.Local.cameraParent.SetActive(false);
        mapcam.SetActive(true);
        Vector3 pad = questPoints[questExtractionPoint].position;
        Vector3 start = pad + Vector3.up * 9f - Vector3.forward * 7f;
        Vector3 finish = start + new Vector3(0f, 24f, 32f);
        var rescue = new GameObject("Rescue shuttle cinematic");
        rescue.transform.SetParent(transform, true);
        rescue.transform.position = start;
        Material hull = GunParts.MaterialOf(GunDesign.Finish.Graphite);
        void Part(string name, Vector3 position, Vector3 scale, Material material)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(rescue.transform, false);
            part.transform.localPosition = position;
            part.transform.localScale = scale;
            part.GetComponent<Collider>().enabled = false;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
        }
        Part("Hull", Vector3.zero, new Vector3(1.5f, 0.8f, 3.3f), hull);
        Part("Cockpit", new Vector3(0f, 0.5f, 0.9f), new Vector3(0.9f, 0.42f, 1.1f), DroneBody.GlowMaterial);
        for (int side = -1; side <= 1; side += 2)
        {
            Part("Wing", new Vector3(side * 1.3f, 0f, -0.35f), new Vector3(1.4f, 0.16f, 1.35f), hull);
            Part("Engine", new Vector3(side * 0.78f, -0.1f, -1.55f), new Vector3(0.5f, 0.45f, 0.75f), DroneBody.GlowMaterial);
        }
        // Wide reveal, brief hover, then a tracked departure. Timing is shared with the host's result deadline.
        Part("Rescue stripe", new Vector3(0f, 0.43f, -0.3f), new Vector3(0.3f, 0.07f, 2.4f), DroneBody.GlowMaterial);
        for (int side = -1; side <= 1; side += 2)
        {
            Part("Landing skid", new Vector3(side * 0.52f, -0.6f, 0f), new Vector3(0.15f, 0.16f, 2.7f), hull);
            Part("Nacelle", new Vector3(side * 1.26f, 0f, -0.75f), new Vector3(0.62f, 0.52f, 1.75f), hull);
            Part("Engine nozzle", new Vector3(side * 1.26f, 0f, -1.66f), new Vector3(0.42f, 0.34f, 0.28f), DroneBody.GlowMaterial);
        }
        GameSfx.Play2D(GameSfx.ReactorStartup, 0.42f);
        bool launched = false;
        camera.fieldOfView = 58f;
        for (float t = 0f; t < duration; t += Time.unscaledDeltaTime)
        {
            float normalized = Mathf.Clamp01(t / Mathf.Max(0.1f, duration));
            float lift = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((normalized - 0.30f) / 0.70f));
            rescue.transform.position = Vector3.Lerp(start, finish, lift);
            rescue.transform.rotation = Quaternion.Euler(-16f * lift, 0f, 0f);
            if (!launched && normalized >= 0.30f)
            { launched = true; GameSfx.PlayAt(GameSfx.Breach(FacilityEntrance.Fabricator), rescue.transform.position, 0.6f, 65f, 0.7f); }
            Vector3 wide = start + new Vector3(16f, 8f, -19f);
            Vector3 tracking = rescue.transform.position + new Vector3(12f, 5f, -21f);
            camera.transform.position = Vector3.Lerp(wide, tracking, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(normalized * 1.2f)));
            camera.transform.rotation = Quaternion.LookRotation(rescue.transform.position - camera.transform.position);
            yield return null;
        }
        Destroy(rescue);
        camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
        camera.fieldOfView = oldFov;
        if (director != null) { director.Follow = null; director.enabled = wasDirected; }
    }

    private IEnumerator EndSequence(bool timeUp)
    {
        // The popup and anything waiting for it go: the results show the XP instead
        if (xpPopupRoutine != null) StopCoroutine(xpPopupRoutine);
        xpPopupRoutine = null;
        popups.Clear();
        HideXpPopup();
        leaderboard.gameObject.SetActive(false);
        if (introRoutine != null) StopCoroutine(introRoutine);
        introRoutine = null;
        GameObject intro = GameObject.Find(HudPaths.MapIntro);
        if (intro != null) Destroy(intro);
        // The final stretch's music stops; the end music is made while everyone is frozen on the
        // banner, ready for the awards
        MatchMusic.Stop();
        MatchMusic.Prepare();

        // Keep the final score visible, then give everyone the same replay slot.
        StopReplay();
        FeedbackUI.ClearCombat();
        // A cinematic band: why it ended over MATCH COMPLETE, before the final replay and results
        RectTransform announcement = BuildMatchComplete(IsCoop ? (CoopExtracted ? "SHUTTLE DEPARTING" : "OUTBREAK COMPLETE") : timeUp ? "TIME LIMIT REACHED" : IsCapGrab ? "CAP LIMIT REACHED" : IsDomination ? "SCORE LIMIT REACHED" : "KILL LIMIT REACHED");
        CanvasGroup introduction = announcement.gameObject.AddComponent<CanvasGroup>();
        introduction.interactable = introduction.blocksRaycasts = false;
        introduction.alpha = 0f;
        StartCoroutine(FadeGroup(introduction, 0.25f));
        pendingDeathReplay = null;
        showingFinishView = showingFinalPlay = true;
        KillReplayClip clip = HasFinalReplay && FinalReplayFrameCount >= KillReplayClip.DataLength ? ReadFinalReplay() : null;
        float replayLength = clip != null ? clip.FinalLength - clip.FinalStart : 0f;
        float remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        float hold = Mathf.Clamp(remaining - replayLength - BannerTime, 0f, FinalPlayDuration);
        if (IsCoop && CoopExtracted && hold > 0.3f && HasQuest)
            yield return PlayEvacuationShot(hold);
        else if (hold > 0f) yield return new WaitForSecondsRealtime(hold);
        Destroy(announcement.gameObject);

        remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        float replaySlot = Mathf.Min(replayLength, remaining - BannerTime);
        if (clip != null && replaySlot > 0.25f)
        {
            StartReplay(clip, true);
            yield return new WaitForSecondsRealtime(replaySlot);
            StopReplay();
        }
        showingFinalPlay = false;

        string kicker, title, subtitle;
        Color titleColor;
        DescribeResult(timeUp, out kicker, out title, out titleColor, out subtitle);
        MenuAudio.MatchFinished(localOutcome);

        // 1. Frozen in place: drain the colour and show the result over the match
        endVolume = CreateEndVolume();
        RectTransform banner = BuildBanner(kicker, title, titleColor, subtitle, out CanvasGroup bannerGroup, out RectTransform band, out Text titleText);
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / BannerRevealTime)
        {
            float e = Mathf.SmoothStep(0f, 1f, t);
            bannerGroup.alpha = e;
            band.localScale = new Vector3(1f, Mathf.Lerp(0.9f, 1f, e), 1f);
            titleText.rectTransform.localScale = Vector3.one * Mathf.Lerp(0.96f, 1f, e);
            endVolume.weight = e;
            yield return null;
        }
        bannerGroup.alpha = 1f;
        band.localScale = titleText.rectTransform.localScale = Vector3.one;
        endVolume.weight = 1f;

        remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        if (remaining > 0f) yield return new WaitForSecondsRealtime(remaining);

        // 2. Fade to black and cut to the map camera
        Image black = UITheme.NewImage("End Fade", MatchCanvas, Color.clear, 0f);
        UITheme.Stretch(black.rectTransform);
        black.raycastTarget = true;
        yield return FadeImage(black, 0f, 1f, CutFadeTime);

        showingFinishView = false;
        Destroy(banner.gameObject);
        endVolume.weight = 0f;
        DeathCam.End();
        if (Player.Local != null && Player.Local.cameraParent != null) Player.Local.cameraParent.SetActive(false);
        mapcam.SetActive(true);

        // The mouse is free from here on, for the pause menu (to leave early) and then the vote
        if (!TouchControls.UsingTouch)
        {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        // 3. The awards, one after another, each with its winner's drone over the card. Every machine
        // gives them the same time (from the host's count of cards), so the results and the vote
        // still start and end together, even where the awards themselves arrive late.
        int cards = Object != null && Object.IsValid ? AwardCards : 0;
        if (cards == 0 && awards != null) cards = Mathf.Min(MatchAwards.MaxShowcasedPlayers, MatchAwards.GroupByPlayer(awards).Count);
        if (cards > 0)
        {
            float untilResults = (ResultsOpen.RemainingTime(Runner) ?? 0f) - ResultsFadeIn;
            float slotEnd = Time.unscaledTime + Mathf.Max(0f, untilResults);
            while ((awards == null || awards.Count == 0) && Time.unscaledTime < slotEnd - CutFadeTime - 1f) yield return null;
            if (awards != null && awards.Count > 0 && Time.unscaledTime < slotEnd - CutFadeTime - AwardsFadeIn)
            {
                activeAwardsStage = AwardStage.Create(AwardEntries(), mapcam.GetComponentInChildren<Camera>(), MatchCanvas);
                black.transform.SetAsLastSibling();
                // The victory loop for winners; the mellower menu loop for everyone else
                if (localOutcome > 0) MatchMusic.PlayVictory();
                else MatchMusic.PlayMenu();
                yield return FadeImage(black, 1f, 0f, AwardsFadeIn);
                yield return activeAwardsStage.Play(slotEnd - CutFadeTime);
                yield return FadeImage(black, 0f, 1f, CutFadeTime);
                Destroy(activeAwardsStage.gameObject);
                activeAwardsStage = null;
            }
            while (Time.unscaledTime < slotEnd) yield return null;
        }

        // 4. Results (and the vote for the next map, when there is one)
        bool voting = VotingAvailable;
        float resultsTime = ResultsTime;
        Text countdown = ShowResults(title, titleColor, kicker, subtitle);
        if (cards == 0 || awards == null || awards.Count == 0) MatchMusic.PlayMenu();
        black.transform.SetAsLastSibling();
        yield return FadeImage(black, 1f, 0f, ResultsFadeIn);
        Destroy(black.gameObject);

        int lastSecond = -1;
        bool votesOpen = false;
        while (Object != null && Object.IsValid)
        {
            if (closingResults) yield break;
            ResizeResults();
            bool acceptingVotes = VoteIsOpen;
            if (acceptingVotes != votesOpen)
            {
                foreach (VoteButton vote in voteButtons) vote.button.interactable = acceptingVotes;
                if (acceptingVotes && voteButtons.Count > 0) MenuNavigation.Focus(voteButtons[0].button);
                votesOpen = acceptingVotes;
            }
            remaining = ResultsDeadline.RemainingTime(Runner) ?? 0f;
            countdownFill.anchorMax = new Vector2(Mathf.Clamp01(remaining / resultsTime), 1f);
            int seconds = Mathf.CeilToInt(remaining);
            if (seconds != lastSecond)
            {
                countdown.text = voting ? $"NEXT MAP IN {seconds}" : $"BACK TO MENU IN {seconds}";
                lastSecond = seconds;
            }
            if (remaining <= 0f) break;
            yield return null;
        }
        if (Object == null || !Object.IsValid) yield break;
        CloseVoteControls();

        // 5. The next map, loaded by the host for everyone (this coroutine ends with this scene)...
        if (voting)
        {
            if (HasStateAuthority)
            {
                StartNextMap();
                yield break;
            }
            if (countdown != null) countdown.text = "LOADING NEXT MAP";
            // ...unless the host never does
            yield return new WaitForSecondsRealtime(12f);
        }

        // ...or out to the menu (the loading screen fades in over the results)
        if (!voting && HasStateAuthority && !NetworkSession.IsPractice(Runner))
            yield return new WaitForSecondsRealtime(1f);
        NetworkSession.Leave();
    }

    // How the match went for the local player (DescribeResult): 1 won or tied for the top, -1 lost,
    // 0 neither (a draw, nobody scored). Picks the result sting and the awards' music.
    private int localOutcome;

    // The banner's words for the local player
    private void DescribeResult(bool timeUp, out string kicker, out string title, out Color color, out string subtitle)
    {
        DescribeResultText(timeUp, out kicker, out title, out color, out subtitle);
        localOutcome = title == "EXTRACTED" || title == "VICTORY" || title == "TIED FOR 1ST" ? 1 : title == "DRAW" || title == "MATCH OVER" ? 0 : -1;
    }

    private void DescribeResultText(bool timeUp, out string kicker, out string title, out Color color, out string subtitle)
    {
        kicker = timeUp ? "TIME'S UP" : IsCapGrab ? "CAP LIMIT REACHED" : IsDomination ? "SCORE LIMIT REACHED" : "KILL LIMIT REACHED";
        Color win = UITheme.AccentText;
        Color lose = new Color(1f, 0.42f, 0.38f);

        if (IsCoop)
        {
            bool won = OutbreakPhase == CoopPhase.Victory;
            kicker = "OUTBREAK";
            title = won ? "VICTORY" : "DEFEAT";
            color = won ? win : lose;
            if (CoopExtracted)
            {
                title = "EXTRACTED";
                subtitle = $"OPERATION: PATIENT ZERO COMPLETE  ·  WAVE {OutbreakWave}";
                return;
            }
            if (OutbreakEndless)
            {
                title = "ENDLESS";
                color = win;
                subtitle = $"SURVIVED {DebriefClearedWaves} WAVES  ·  BEST {Profile.outbreak.bestEndlessWave}";
                return;
            }
            subtitle = won ? $"SURVIVAL COMPLETE  ·  {DebriefClearedWaves} WAVES CLEARED"
                : $"SQUAD ELIMINATED ON WAVE {OutbreakWave}  ·  {DebriefClearedWaves} WAVES CLEARED";
            return;
        }

        if (IsTeamMode)
        {
            int myTeam = GetTeam(LocalActor);
            int winner = WinningTeam();
            string score = $"<color={TeamHex(0)}>{TeamNames[0]} {TeamKills(0)}</color>   -   <color={TeamHex(1)}>{TeamKills(1)} {TeamNames[1]}</color>";
            if (winner < 0) { title = "DRAW"; color = UITheme.TextColor; }
            else if (winner == myTeam) { title = "VICTORY"; color = win; }
            else { title = "DEFEAT"; color = lose; }
            subtitle = score;
            return;
        }

        List<PlayerInfo> sorted = SortPlayers(playerInfo);
        PlayerInfo top = sorted.Count > 0 ? sorted[0] : null;
        int myKills = (myind >= 0 && playerInfo.Count > myind) ? playerInfo[myind].kills : 0;
        int place = 1;
        for (int i = 0; i < sorted.Count; i++)
        {
            if (sorted[i].kills > myKills) place++;
        }

        // How many share the top score: a tie isn't claimed as anyone's win
        int leaders = 0;
        if (top != null) foreach (PlayerInfo p in sorted) if (p.kills == top.kills) leaders++;

        if (top == null || top.kills <= 0)
        {
            title = "MATCH OVER"; color = UITheme.TextColor;
            subtitle = "NOBODY SCORED";
        }
        else if (myKills == top.kills && leaders > 1)
        {
            title = "TIED FOR 1ST"; color = win;
            subtitle = $"SHARING THE TOP WITH {myKills} {ScoreWord}";
        }
        else if (myKills == top.kills)
        {
            title = "VICTORY"; color = win;
            subtitle = $"TOP OF THE BOARD WITH {myKills} {ScoreWord}";
        }
        else if (leaders > 1)
        {
            title = "TIE AT THE TOP"; color = UITheme.TextColor;
            subtitle = $"YOU PLACED {Ordinal(place)} WITH {myKills} {ScoreWord}";
        }
        else
        {
            title = TextRules.Escape(top.profile.username.ToUpperInvariant()) + " WINS"; color = UITheme.TextColor;
            subtitle = $"YOU PLACED {Ordinal(place)} WITH {myKills} {ScoreWord}";
        }
    }

    private static string Ordinal(int n)
    {
        int mod100 = n % 100;
        string suffix = mod100 >= 11 && mod100 <= 13 ? "TH" : (n % 10) switch { 1 => "ST", 2 => "ND", 3 => "RD", _ => "TH" };
        return n + suffix;
    }

    // A dark band across the middle of the screen with the result on it
    private RectTransform BuildBanner(string kicker, string title, Color color, string subtitle, out CanvasGroup group, out RectTransform band, out Text titleText)
    {
        RectTransform root = NewLayer("Match Result", new Vector2(0.5f, 0.55f), new Vector2(0f, 240f));
        root.anchorMin = new Vector2(0f, 0.55f);
        root.anchorMax = new Vector2(1f, 0.55f);
        root.sizeDelta = new Vector2(0f, 240f);
        group = root.gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0f;

        Image backdrop = UITheme.NewImage("Band", root, new Color(0.01f, 0.015f, 0.03f, 0.72f), 0f);
        band = backdrop.rectTransform;
        UITheme.Stretch(band);
        Image accent = UITheme.NewImage("Accent", band, new Color(color.r, color.g, color.b, 0.8f), 0f);
        UITheme.Row(accent.rectTransform, 0f, 2f);
        Image accentBottom = UITheme.NewImage("Accent", band, new Color(color.r, color.g, color.b, 0.8f), 0f);
        UITheme.Row(accentBottom.rectTransform, 238f, 2f);

        Text kick = UITheme.NewText("Kicker", root, 22, UITheme.MutedText, TextAnchor.MiddleCenter);
        UITheme.SetFont(kick, UITheme.FontRole.Body);
        UITheme.Row(kick.rectTransform, 28f, 28f);
        kick.text = kicker;

        titleText = UITheme.NewText("Title", root, 104, color, TextAnchor.MiddleCenter);
        UITheme.SetFont(titleText, UITheme.FontRole.Display);
        UITheme.Row(titleText.rectTransform, 58f, 120f);
        titleText.text = title;
        UITheme.AddShadow(titleText, 0.8f);

        Text sub = UITheme.NewText("Subtitle", root, 24, UITheme.TextColor, TextAnchor.MiddleCenter);
        UITheme.SetFont(sub, UITheme.FontRole.Body);
        UITheme.Row(sub.rectTransform, 178f, 32f);
        sub.text = subtitle;
        return root;
    }

    // Grey and a little darker, for the frozen moment at the end
    private Volume CreateEndVolume()
    {
        GameObject go = new GameObject("End Of Match Look");
        Volume volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 100f;
        volume.weight = 0f;
        VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
        ColorAdjustments color = profile.Add<ColorAdjustments>(true);
        color.saturation.Override(-75f);
        color.postExposure.Override(-0.35f);
        Vignette vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.45f);
        vignette.smoothness.Override(0.5f);
        volume.sharedProfile = profile;
        return volume;
    }

    private void DestroyEndVolume()
    {
        if (endVolume == null) return;
        if (endVolume.sharedProfile != null) Destroy(endVolume.sharedProfile);
        Destroy(endVolume.gameObject);
    }

    #endregion

    #region Helpers

    // An empty, centred UI rect on the match canvas (or 'parent')
    private static RectTransform NewLayer(string name, Vector2 anchor, Vector2 size, Transform parent = null)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent != null ? parent : MatchCanvas, false);
        UITheme.Place(rect, anchor, Vector2.zero, size);
        rect.SetAsLastSibling();
        return rect;
    }

    private static IEnumerator FadeImage(Image image, float from, float to, float duration)
    {
        Color c = Color.black;
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / duration)
        {
            c.a = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t));
            image.color = c;
            yield return null;
        }
        c.a = to;
        image.color = c;
    }

    private static IEnumerator FadeGroup(CanvasGroup group, float duration)
    {
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / duration)
        {
            if (group == null) yield break;
            group.alpha = Mathf.SmoothStep(0f, 1f, t);
            yield return null;
        }
        if (group != null) group.alpha = 1f;
    }

    #endregion
}
