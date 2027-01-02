using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// How a match opens and closes for the local player:
// - Intro: the loading screen fades away and a cinematic band brings in the mode, the map's name and
//   the rules over the map camera's opening pan (graded for contrast, UpdateIntroLook), with the HUD held back (stepping aside early if a fight
//   starts, and when the squad deploys). When the countdown ends the view cuts through black to the
//   squad's arrival (Manager.Deployment.cs), the 3-2-1 follows with everyone held in place and FIGHT!
//   pops on the countdown card.
// - Ending: clear the combat notifications, announce match completion on a cinematic band, replay the final elimination when available, then fade
//   through the outcome banner and awards. Results and voting follow the host's tick deadlines.
//   A majority of the humans can vote (Ready or the skip button) to cut straight to the results.
public partial class Manager
{
    // How long everyone stays frozen on the result banner before the cut to the results
    private const float FinalPlayTime = 1.2f;
    private const float ExtractionFinalPlayTime = 5f;
    private float FinalPlayDuration => IsCoop && CoopExtracted && HasQuest ? ExtractionFinalPlayTime : FinalPlayTime;
    private const float BannerTime = 1.6f;
    private const float BannerRevealTime = 0.65f;
    private const float CutFadeTime = 0.5f;
    private const float AwardsFadeIn = 0.4f;
    private const float ResultsFadeIn = 0.5f;
    // The host removes the bodies just after everyone has cut away from the frozen match
    private const float PostFinishDespawnDelay = CutFadeTime + 0.3f;
    private const float ResultsTime = MatchPacingRules.ResultsSeconds;

    // XP earned this match and the reason for the last award (the result), for the results screen
    private int xpGained;
    private int xpStartLevel;
    private int xpStartXp;

    private Volume endVolume;
    private AwardStage activeAwardsStage;
    private bool showingFinishView;
    private bool showingFinalPlay;
    internal bool EndScreenHasCursor => matchEnded && (!showingFinishView || activeAwardsStage != null);

    // Where the level bar starts on the results screen: the profile as the match began
    private void RememberStartingXp()
    {
        xpStartLevel = Launcher.myProfile.level;
        xpStartXp = Launcher.myProfile.xp;
        xpGained = 0;
    }

    #region Intro

    private Coroutine introRoutine;
    // While the intro band is up the HUD and score strip fade out (Update applies it)
    private bool introHoldsHud;
    private bool introTapped;

    internal void SkipIntroFromTouch()
    {
        if (HideTouchForIntro) introTapped = true;
    }
    private float introHudAlpha = 1f;
    private CanvasGroup hudIntroGroup, clockIntroGroup;
    // Co-op shows the intro band without holding the opening camera. Restore input for 3-2-1.
    internal bool HideTouchForIntro => introRoutine != null && !IntroMakesWay &&
        (state == GameState.Starting || state == GameState.Deploying || state == GameState.Waiting);

    private bool IntroCinematic => introHoldsHud && introRoutine != null && state != GameState.Ending && state != GameState.Playing;
    private bool introCinematicShown;
    // How long the map camera's opening pan runs when the intro holds the view
    private const float IntroPanTime = 4.5f;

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
        // The opening pan: while waiting to spawn, and before the match is played the whole intro long
        // (through the countdown, when nobody comes in until the squad deploys)
        bool cinematic = !IsCoop && state != GameState.Playing;
        if (mapcam != null && (Player.Local == null || cinematic))
            mapcam.GetComponent<MapCamera>()?.ShowOpeningView(state != GameState.Playing ? Mathf.Max(joinSpawnTime, IntroPanTime, OverviewTime) : joinSpawnTime);
        introTapped = false;
        introRoutine = StartCoroutine(IntroBanner());
    }

    // The countdown and the deployment after it (a legacy lobby's own countdown is in its panel)
    private bool MatchCountdown => !matchEnded && (state == GameState.Deploying || (!IsLobby && state == GameState.Starting));
    // Whether the 3-2-1 card is due: the deployment's last seconds (the shooting range, which has no
    // deployment, counts down to its start instead)
    private bool CountdownCardDue => MatchCountdown && currentMatchTime <= CountdownCardSeconds &&
        (state == GameState.Deploying || !DeploysSquad);
    // The intro band makes way for the card, and for the squad's arrival
    private bool IntroMakesWay => CountdownCardDue || state == GameState.Deploying;
    // The opening pan lasts through a countdown that starts right away (a match from the squad lobby)
    private float OverviewTime => StartSeconds + 1f;

    // A cinematic band across the screen: the mode as a blue heading, the map's name large, the goal
    // and the rules under a divider. Holds about 3 s and fades, sooner once the local player hits or
    // is hit, so it never sits over a fight, or once the squad deploys (or the 3-2-1 is due).
    private IEnumerator IntroBanner()
    {
        int initialCombat = FeedbackUI.CombatEvents;
        yield return new WaitForSecondsRealtime(0.4f);
        if (IntroMakesWay || introTapped)
        {
            introRoutine = null;
            yield break;
        }
        if (state == GameState.Ending || FeedbackUI.CombatEvents != initialCombat)
        {
            introRoutine = null;
            yield break;
        }

        bool facility = IsCoop && HasQuest;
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
        if (IsGoldenCap) rules += dot + "HOLD THE GOLDEN CAP";
        if (IsCapHeist) rules += dot + "STEAL AND RETURN THE ENEMY CAP";

        string heading = LoadingScreen.ModeName((int)mode);
        if (IsCoop)
        {
            heading = "OUTBREAK  /  " + OutbreakDifficulty.ToString().ToUpperInvariant() + (OutbreakEndless ? "  /  ENDLESS" : "");
            if (facility)
            {
                heading = "OPERATION: PATIENT ZERO  /  " + OutbreakDifficulty.ToString().ToUpperInvariant() + (OutbreakEndless ? "  /  ENDLESS" : "");
                goal = IsOperation ? $"{OperationRules.ObjectiveCount} OBJECTIVES  /  {OperationRules.NextStep(OperationProgress)}"
                    : PowerRestored ? "REGROUP WITH THE SQUAD" : "LANDING BAY  /  RESTORE FACILITY POWER";
                rules = IsOperation ? "NO WAVES  ·  START OBJECTIVES DURING PREPARATION  ·  IDLE TOO LONG AND THE ALARM SOUNDS"
                    : "SECURE ROUTES  ·  UPGRADE YOUR DRONE  ·  SURVIVE TOGETHER";
            }
        }
        string mapName = CurrentMapName();
        RectTransform root = BuildMapIntro(heading, mapName, goal, rules, out CanvasGroup group, out RectTransform content, out Image line,
            location: IsCoop ? null : MapLocation(mapName));
        if (facility)
        {
            line.color = UITheme.Warning;
            content.Find("Mode").GetComponent<Text>().color = UITheme.Warning;
            GameSfx.Play2D(GameSfx.PaChime, 0.041f);
        }
        group.alpha = 0f;
        // Only before the match is played: a player joining a match in progress needs their HUD
        introHoldsHud = !IsCoop && state != GameState.Playing;

        // Fade in with the text rising and the accent line growing, hold, fade out
        int combat = FeedbackUI.CombatEvents;
        bool motion = HudFeedback.DecorativeMotion;
        for (float t = 0f; t < 1f && FeedbackUI.CombatEvents == combat && state != GameState.Ending && !IntroMakesWay && !IntroSkipped; t += Time.unscaledDeltaTime / 0.5f)
        {
            float e = Mathf.SmoothStep(0f, 1f, t);
            group.alpha = e;
            content.anchoredPosition = new Vector2(0f, motion ? -20f * (1f - e) : 0f);
            line.rectTransform.sizeDelta = new Vector2(UITheme.AnnounceAccentSize.x * (motion ? e : 1f), UITheme.AnnounceAccentSize.y);
            yield return null;
        }
        if (FeedbackUI.CombatEvents != combat || state == GameState.Ending)
        {
            Destroy(root.gameObject);
            introHoldsHud = false;
            introRoutine = null;
            yield break;
        }
        if (!IntroSkipped && !IntroMakesWay)
        {
            group.alpha = 1f;
            content.anchoredPosition = Vector2.zero;
            line.rectTransform.sizeDelta = UITheme.AnnounceAccentSize;
        }

        for (float t = 0f; t < 3f && FeedbackUI.CombatEvents == combat && state != GameState.Ending && !IntroMakesWay && !IntroSkipped; t += Time.unscaledDeltaTime) yield return null;
        bool early = FeedbackUI.CombatEvents != combat || IntroMakesWay || IntroSkipped;
        introHoldsHud = false;
        float initialAlpha = group.alpha;
        float fade = early ? 0.25f : 0.6f;
        for (float t = 0f; t < 1f && state != GameState.Ending && !IntroMakesWay; t += Time.unscaledDeltaTime / fade)
        {
            group.alpha = initialAlpha * (1f - t);
            yield return null;
        }
        group.alpha = 0f;
        Destroy(root.gameObject);
        introRoutine = null;
    }

    // Moving, jumping or firing while the intro holds the view hands it straight back
    private bool IntroSkipped => introTapped || (introHoldsHud && Player.Local != null &&
        (GameInput.MoveValue.sqrMagnitude > 0.04f || GameInput.Held(GameInput.Fire) || GameInput.Held(GameInput.Jump)));

    // Where each map is, for the intro's heading (null: none)
    private static string MapLocation(string map)
    {
        switch (map)
        {
            case "Orbit": return "EARTH ORBIT  ·  SECTOR 01";
            case "Downtown": return "CITY CENTRE  ·  SECTOR 02";
            case "Lunar Outpost": return "LUNAR SURFACE  ·  SECTOR 03";
            case "Office": return "CORPORATE TOWER  ·  SECTOR 04";
            case "Test Site 07": return "PROVING GROUNDS  ·  SECTOR 07";
            default: return null;
        }
    }

    // The HUD and score strip fade out while the intro band holds them back and in after. Called from
    // Update; only dims them (their own visibility rules still decide whether they show). When the
    // intro has been holding the view on the map camera, the hand-back to the drone dips through black.
    private void UpdateIntroHud()
    {
        UpdateIntroLook();
        bool cinematic = IntroCinematic && Player.Local != null;
        if (introCinematicShown && !cinematic && Player.Local != null && state != GameState.Ending) StartCoroutine(IntroHandBack());
        introCinematicShown = cinematic;
        bool held = introHoldsHud && introRoutine != null && state != GameState.Ending && state != GameState.Playing;
        if (!held) introHoldsHud = false;
        // The arrival shot holds the HUD back too: it fades in as the view reaches the drone's eyes
        held |= arrivalShot;
        float target = held ? 0f : 1f;
        if (Mathf.Approximately(introHudAlpha, target) && (hudIntroGroup == null || Mathf.Approximately(hudIntroGroup.alpha, target))) return;
        introHudAlpha = Mathf.MoveTowards(introHudAlpha, target, Time.unscaledDeltaTime / (held ? 0.2f : 0.35f));
        if (hudIntroGroup == null && Hud != null) hudIntroGroup = IntroGroup(Hud);
        if (clockIntroGroup == null && clock != null) clockIntroGroup = IntroGroup(clock);
        if (hudIntroGroup != null) hudIntroGroup.alpha = introHudAlpha;
        if (clockIntroGroup != null) clockIntroGroup.alpha = introHudAlpha;
    }

    // The opening pan's grade over the map's neutral look: a high, wide view of a sunlit map reads
    // flat, so it gets more contrast and colour and darker corners while the intro holds the view.
    // Eases in with the band and out under the hand-back's dip through black.
    private Volume introVolume;

    private void UpdateIntroLook()
    {
        bool wanted = IntroCinematic;
        if (introVolume == null)
        {
            if (!wanted) return;
            GameObject go = new GameObject("Intro Look");
            introVolume = go.AddComponent<Volume>();
            introVolume.isGlobal = true;
            introVolume.priority = 50f;
            introVolume.weight = 0f;
            VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
            ColorAdjustments color = profile.Add<ColorAdjustments>(true);
            // Not the exposure: an override here would replace the map's own (MapLook), not add to it
            color.contrast.Override(18f);
            color.saturation.Override(10f);
            Vignette vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.3f);
            vignette.smoothness.Override(0.45f);
            introVolume.sharedProfile = profile;
        }
        introVolume.weight = Mathf.MoveTowards(introVolume.weight, wanted ? 1f : 0f, Time.unscaledDeltaTime / 0.3f);
        if (!wanted && introVolume.weight <= 0f) DestroyIntroVolume();
    }

    private void DestroyIntroVolume()
    {
        if (introVolume == null) return;
        if (introVolume.sharedProfile != null) Destroy(introVolume.sharedProfile);
        Destroy(introVolume.gameObject);
        introVolume = null;
    }

    private IEnumerator IntroHandBack()
    {
        if (MatchCanvas == null) yield break;
        Image black = UITheme.NewImage("Intro Cut", MatchCanvas, Color.black, 0f);
        UITheme.Stretch(black.rectTransform);
        black.raycastTarget = false;
        yield return FadeImage(black, 1f, 0f, 0.3f);
        Destroy(black.gameObject);
    }

    private static CanvasGroup IntroGroup(GameObject target)
    {
        CanvasGroup group = target.GetComponent<CanvasGroup>();
        if (group == null)
        {
            group = target.AddComponent<CanvasGroup>();
            group.interactable = true;
            group.blocksRaycasts = true;
        }
        return group;
    }

    // The countdown ended and the host replaced every warmup body: black until this machine's new body
    // is in (instead of a frame of the map camera between the two), then fade in on the fresh spawn
    private int warmupBodyId;

    private IEnumerator RevealMatchStart(int previousId)
    {
        if (MatchCanvas == null) yield break;
        // The HUD comes back in after the cut, with the gun raised into view (Player's spawn raise)
        introHudAlpha = 0f;
        Image black = UITheme.NewImage("Match Start Cut", MatchCanvas, Color.black, 0f);
        UITheme.Stretch(black.rectTransform);
        black.raycastTarget = false;
        float until = Time.unscaledTime + 2f;
        while (state == GameState.Playing && Time.unscaledTime < until && (Player.Local == null || Player.Local.Object == null ||
               !Player.Local.Object.IsValid || (previousId != 0 && (int)Player.Local.Object.Id.Raw == previousId))) yield return null;
        yield return FadeImage(black, 1f, 0f, 0.35f);
        Destroy(black.gameObject);
    }

    // The map intro's band (also used by the UI capture tool): the mode as a blue heading, the map's
    // name large, then the goal and the rules under a divider
    public static RectTransform BuildMapIntro(string modeName, string mapName, string goal, string rules,
        out CanvasGroup group, out RectTransform content, out Image line, Transform parent = null, string location = null)
    {
        RectTransform root = NewLayer("Map Intro", new Vector2(0.5f, 0.66f), new Vector2(0f, 260f), parent);
        root.anchorMin = new Vector2(0f, 0.66f);
        root.anchorMax = new Vector2(1f, 0.66f);
        root.sizeDelta = new Vector2(0f, 260f);
        group = root.gameObject.AddComponent<CanvasGroup>();
        group.interactable = group.blocksRaycasts = false;

        UITheme.NewCinemaBand(root, 0f, 260f, 0.9f);
        content = UITheme.NewRect("Content", root);
        UITheme.Place(content, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1200f, 260f));

        line = UITheme.NewImage("Line", content, UITheme.HudAccent, 1.5f);
        UITheme.Place(line.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 96f), UITheme.AnnounceAccentSize);
        Text heading = UITheme.NewAnnounceText("Mode", content, 20, UITheme.HudAccent, 72f, 1100f, true);
        heading.text = modeName.ToUpperInvariant();
        if (!string.IsNullOrEmpty(location))
        {
            heading.supportRichText = true;
            heading.text += $"<color={UITheme.Hex(UITheme.HudMuted)}>   /   {location}</color>";
        }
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
    public static RectTransform BuildMatchComplete(string reason, Transform parent = null, string title = "MATCH COMPLETE", Color? tint = null, bool lower = false)
    {
        RectTransform announcement = NewLayer("Match Complete", new Vector2(0.5f, 0.66f), new Vector2(0f, 170f), parent);
        float vertical = lower ? 0.19f : 0.66f;
        announcement.anchorMin = new Vector2(0f, vertical);
        announcement.anchorMax = new Vector2(1f, vertical);
        announcement.sizeDelta = new Vector2(0f, 170f);
        UITheme.NewCinemaBand(announcement, 0f, 170f, 0.82f);
        Color accent = tint ?? UITheme.HudAccent;
        Image line = UITheme.NewImage("Line", announcement, accent, 1.5f);
        UITheme.Place(line.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 52f), UITheme.AnnounceAccentSize);
        Text kicker = UITheme.NewAnnounceText("Reason", announcement, 18, accent, 30f, 1100f, true);
        kicker.text = reason;
        Text complete = UITheme.NewAnnounceText("Title", announcement, 56, UITheme.HudText, -18f, 1100f, true);
        complete.text = title;
        return announcement;
    }

    // The Play of the Game stage, built ahead while the match's end plays (PrepareBestPlayIntro) and
    // shown by PlayBestPlayerIntro if the best play is still the one it was built for
    private AwardStage preparedHighlight;
    private string preparedHighlightKey;
    private IEnumerator preparedHighlightSteps;

    private IEnumerator PrepareBestPlayIntro()
    {
        DiscardPreparedHighlight();
        Camera template = mapcam != null ? mapcam.GetComponentInChildren<Camera>(true) : null;
        if (template == null) yield break;
        AwardStage.Entry entry = BestPlayEntry(out string reason, out string key);
        AwardStage stage = AwardStage.PrepareHighlight(entry, template, MatchCanvas, reason, out IEnumerator steps);
        preparedHighlight = stage;
        preparedHighlightKey = key;
        preparedHighlightSteps = steps;
        // A step a frame, so the build never adds up to one long frame
        while (preparedHighlight == stage && preparedHighlightSteps == steps)
        {
            yield return null;
            if (preparedHighlight != stage || preparedHighlightSteps != steps) yield break;
            if (!steps.MoveNext()) break;
        }
        if (preparedHighlight == stage) preparedHighlightSteps = null;
    }

    private void DiscardPreparedHighlight()
    {
        if (preparedHighlight != null) Destroy(preparedHighlight.gameObject);
        preparedHighlight = null;
        preparedHighlightKey = null;
        preparedHighlightSteps = null;
    }

    private AwardStage.Entry BestPlayEntry(out string reason, out string key)
    {
        GameObject prefab = Resources.Load<GameObject>(playerPrefab);
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        Gun form = weapon != null && weapon.loadout != null && BestPlayForm >= 0 && BestPlayForm < weapon.loadout.Length
            ? weapon.loadout[BestPlayForm] : null;
        string name = BestPlayName.ToString();
        var entry = new AwardStage.Entry
        {
            name = string.IsNullOrEmpty(name) ? GetPlayerName(BestPlayActor) : name,
            color = BestPlayTeam >= 0 && BestPlayTeam < TeamColors.Length ? TeamColors[BestPlayTeam] : PlayerCap.ColorFor(BestPlayActor),
            teamMode = BestPlayTeam >= 0, hat = BestPlayHat, face = BestPlayFace,
            gunFinish = BestPlayFinish,
            droneSkin = GetDroneSkin(BestPlayActor),
            handStyle = GetHandStyle(BestPlayActor),
            weapon = form, unarmed = BestPlayForm == -2, won = true, mine = BestPlayActor == LocalActor
        };
        string label = BestPlayLabel(FinalBestPlayReason);
        int separator = label.IndexOf("  /  ", System.StringComparison.Ordinal);
        reason = separator >= 0 ? label.Substring(separator + 5) : "MATCH HIGHLIGHT";
        entry.titles.Add(reason);
        entry.details.Add("");
        key = $"{BestPlayActor}|{entry.name}|{BestPlayTeam}|{entry.hat}|{entry.face}|{entry.gunFinish}|{entry.droneSkin}|{entry.handStyle}|{BestPlayForm}|{entry.mine}|{reason}";
        return entry;
    }

    private IEnumerator PlayBestPlayerIntro(float duration)
    {
        float until = Time.unscaledTime + duration;
        Camera template = mapcam != null ? mapcam.GetComponentInChildren<Camera>(true) : null;
        if (template == null) { DiscardPreparedHighlight(); yield break; }
        AwardStage.Entry entry = BestPlayEntry(out string reason, out string key);
        EndWinnerShot();
        GameObject localCamera = Player.Local != null ? Player.Local.cameraParent : null;
        bool wasLocal = localCamera != null && localCamera.activeSelf;
        if (localCamera != null) localCamera.SetActive(false);
        DeathCam.End();
        bool mapWasActive = mapcam.activeSelf;
        mapcam.SetActive(true);
        template.enabled = false;
        AudioListener stageListener = null;
        try
        {
            if (preparedHighlight != null && preparedHighlightKey == key)
            {
                activeAwardsStage = preparedHighlight;
                activeAwardsStage.RevealHighlight(preparedHighlightSteps);
                preparedHighlight = null;
                preparedHighlightKey = null;
                preparedHighlightSteps = null;
            }
            else
            {
                DiscardPreparedHighlight();
                activeAwardsStage = AwardStage.CreateHighlight(entry, template, MatchCanvas, reason);
            }
            // The local camera (and its listener) is off: the stage must still be heard, with music under it
            stageListener = MenuAudio.EnsureListener(activeAwardsStage.gameObject);
            MatchMusic.PlayHighlight();
            if (!TouchControls.UsingTouch) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
            if (BestObjectiveKind == 0 && localBestPlay == null)
            {
                float finish = Time.unscaledTime + (FinishViewDeadline.RemainingTime(Runner) ?? 0f);
                yield return activeAwardsStage.PlayHighlight(until, finish, () => localBestPlay != null);
            }
            else yield return activeAwardsStage.PlayHighlight(until);
        }
        finally
        {
            if (activeAwardsStage != null)
            {
                activeAwardsStage.HideHighlight();
                Destroy(activeAwardsStage.gameObject);
                activeAwardsStage = null;
            }
            if (stageListener != null) stageListener.enabled = false;
            if (localCamera != null) localCamera.SetActive(wasLocal);
            if (mapcam != null) mapcam.SetActive(mapWasActive);
            if (template != null) template.enabled = true;
        }
    }

    private void ClearWarmupView()
    {
        pendingDeathReplay = null;
        StopReplay();
        DeathCam.End();
    }

    // The cut from the map's overview to the squad's arrival: black until this machine's drone is in,
    // then the arrival shot (Manager.Deployment.cs), or its own view when that isn't due, fades in
    private IEnumerator RevealDeployment()
    {
        Image black = UITheme.NewImage("Deployment Fade", MatchCanvas, Color.black, 0f);
        UITheme.Stretch(black.rectTransform);
        black.raycastTarget = false;
        yield return null;
        while (state == GameState.Deploying && Player.Local == null) yield return null;
        BeginArrivalShot();
        yield return FadeImage(black, 1f, 0f, arrivalShot ? ArrivalFadeTime : CutFadeTime);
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

    // Render on the map camera in the host's existing finish slot. No camera takeover during combat.
    private IEnumerator PlayEvacuationShot(float duration, CanvasGroup title, Image cut)
    {
        Camera camera = mapcam != null ? mapcam.GetComponentInChildren<Camera>(true) : null;
        if (camera == null)
        {
            title.alpha = 1f;
            yield return WaitCinematic(duration);
            if (cut != null) yield return FadeImage(cut, 0f, 1f, CutFadeTime);
            yield break;
        }
        MapCamera director = mapcam.GetComponent<MapCamera>();
        bool directed = director != null && director.enabled;
        GameObject local = Player.Local != null ? Player.Local.cameraParent : null;
        bool localOn = local != null && local.activeSelf;
        Vector3 oldPosition = camera.transform.position;
        Quaternion oldRotation = camera.transform.rotation;
        float oldFov = camera.fieldOfView;
        AudioListener listener = null;
        GameObject rescue = null;
        // Manager.Update otherwise disables the map camera every frame for living players.
        objectiveReplayActive = true;
        try
        {
            if (director != null) director.enabled = false;
            DeathCam.End();
            if (local != null) local.SetActive(false);
            mapcam.SetActive(true);
            listener = MenuAudio.EnsureListener(mapcam);
            // Above the Landing Bay breach in facility.py. Its roof is at 7 m.
            Vector3 start = new Vector3(0f, 9.5f, -51f);
            bool motion = HudFeedback.DecorativeMotion;
            var skids = new Transform[2];
            var trails = new TrailRenderer[2];
            rescue = BuildRescueShuttle(start, skids, trails);
            AudioSource engine = rescue.AddComponent<AudioSource>();
            engine.playOnAwake = false;
            engine.clip = GameSfx.ShuttleEngine;
            engine.loop = true;
            engine.spatialBlend = 0f;
            engine.volume = 0f;
            engine.Play();
            // Keep one-shots off the shared UI source so a skip can silence only this shot.
            AudioSource cues = rescue.AddComponent<AudioSource>();
            cues.playOnAwake = false;
            cues.spatialBlend = 0f;
            // A delayed client joins the same beat instead of speeding through the opening.
            float slot = ExtractionFinalPlayTime + BannerTime;
            float end = Time.unscaledTime + duration;
            bool ignition = false, clear = false;
            while (Time.unscaledTime < end && !SkipRequested)
            {
                float t = Mathf.Clamp01(1f - (end - Time.unscaledTime) / slot);
                float lift = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.1f, .55f, t));
                float flight = Mathf.InverseLerp(.32f, 1f, t);
                float thrust = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.23f, .42f, t));
                float bank = Mathf.Sin(flight * Mathf.PI);
                Vector3 position = start + Vector3.up * (lift * 4f)
                    + new Vector3(9f * flight, 17f, -45f) * (flight * flight);
                rescue.transform.SetPositionAndRotation(position,
                    Quaternion.Euler(-20f * thrust, 180f - 17f * flight, motion ? -16f * bank : 0f));
                for (int i = 0; i < 2; i++)
                {
                    skids[i].localPosition = new Vector3(i == 0 ? -.8f : .8f, -.78f + .52f * lift, 0f);
                    if (trails[i] != null) trails[i].emitting = flight > .04f;
                }
                engine.pitch = .65f + .45f * lift + .36f * thrust - .5f * flight;
                engine.volume = (.085f + .18f * thrust) * (1f - Mathf.SmoothStep(0f, 1f, flight));
                if (!ignition && t >= .32f)
                {
                    ignition = true;
                    if (t < .41f) cues.PlayOneShot(GameSfx.ShuttleIgnition, .24f);
                }
                if (!clear && t >= .68f)
                {
                    clear = true;
                    if (t < .8f)
                    {
                        cues.pitch = .85f;
                        cues.PlayOneShot(GameSfx.TeamCapture, .09f);
                    }
                }
                title.alpha = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.65f, .74f, t));
                FrameEvacuation(camera, start, position, t, motion);
                yield return null;
            }
            engine.Stop();
            cues.Stop();
            // Keep the last frame through the cut so the frozen first-person view never flashes back.
            if (cut != null) yield return FadeImage(cut, 0f, 1f, CutFadeTime);
        }
        finally
        {
            if (rescue != null) Destroy(rescue);
            if (camera != null)
            {
                camera.transform.SetPositionAndRotation(oldPosition, oldRotation);
                camera.fieldOfView = oldFov;
            }
            if (director != null) { director.Follow = null; director.enabled = directed; }
            if (listener != null) listener.enabled = false;
            if (local != null && cut == null) local.SetActive(localOn);
            objectiveReplayActive = false;
        }
    }

    private static void FrameEvacuation(Camera camera, Vector3 start, Vector3 craft, float t, bool motion)
    {
        Vector3 eye, aim = craft;
        float fov;
        if (!motion)
        {
            eye = start + new Vector3(39f, 24f, 32f);
            aim = start + new Vector3(4f, 8f, -17f);
            fov = 55f;
        }
        else if (t < .32f)
        {
            // Front quarter, rising just over the rim of the breach.
            float u = t / .32f;
            eye = start + Vector3.Lerp(new Vector3(6f, -.8f, -7f), new Vector3(7f, 2f, -3f), u);
            fov = 49f;
        }
        else if (t < .65f)
        {
            // Track the banking turn from beside the engines.
            float u = (t - .32f) / .33f;
            eye = craft + Vector3.Lerp(new Vector3(7f, 2.4f, 4f), new Vector3(5f, 1f, 9f), u);
            aim += Vector3.forward * -.8f;
            fov = 47f + u * 7f;
        }
        else
        {
            // Leave the camera over the roof and let the shuttle accelerate away.
            eye = start + new Vector3(10f, 6f, 5f);
            aim -= Vector3.up * Mathf.Lerp(1f, 6f, (t - .65f) / .35f);
            fov = 42f;
        }
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(aim - eye));
        camera.fieldOfView = fov;
    }

    // A local-only low-poly rescue craft using the game's existing shared materials. Parts are
    // decorative and have no collision or network identity.
    private GameObject BuildRescueShuttle(Vector3 position, Transform[] skids, TrailRenderer[] trails)
    {
        var shuttle = new GameObject("Rescue shuttle cinematic");
        shuttle.transform.SetParent(transform, true);
        shuttle.transform.position = position;
        Material hull = GunParts.MaterialOf(GunDesign.Finish.Graphite);
        Material armor = GunParts.MaterialOf(GunDesign.Finish.Gunmetal);
        Material light = DroneBody.GlowMaterial;
        Transform Part(string name, Vector3 offset, Vector3 scale, Material material, Vector3 rotation = default)
        {
            var part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(shuttle.transform, false);
            part.transform.localPosition = offset;
            part.transform.localScale = scale;
            part.transform.localRotation = Quaternion.Euler(rotation);
            part.GetComponent<Collider>().enabled = false;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
            return part.transform;
        }
        Part("Main hull", Vector3.zero, new Vector3(2.2f, 0.95f, 4.8f), hull);
        Part("Lower keel", new Vector3(0f, -0.52f, -0.2f), new Vector3(1.55f, 0.28f, 3.5f), armor);
        Part("Nose armor", new Vector3(0f, 0.02f, 2.5f), new Vector3(1.65f, 0.65f, 0.85f), armor, new Vector3(-8f, 0f, 0f));
        Part("Cockpit housing", new Vector3(0f, 0.67f, 1.05f), new Vector3(1.6f, 0.66f, 1.9f), armor, new Vector3(-12f, 0f, 0f));
        Part("Cockpit visor", new Vector3(0f, 0.86f, 1.68f), new Vector3(1.34f, 0.24f, 0.72f), light, new Vector3(-20f, 0f, 0f));
        Part("Cargo roof", new Vector3(0f, 0.61f, -0.8f), new Vector3(1.7f, 0.24f, 2f), armor);
        Part("Rescue spine", new Vector3(0f, 0.76f, -0.8f), new Vector3(0.18f, 0.05f, 1.8f), light);
        Part("Rear ramp", new Vector3(0f, -0.05f, -2.44f), new Vector3(1.45f, 0.68f, 0.16f), armor);
        for (int side = -1; side <= 1; side += 2)
        {
            Part("Shoulder armor", new Vector3(side * 1.08f, 0.25f, 0.1f), new Vector3(0.25f, 0.58f, 3.4f), armor);
            Part("Swept wing", new Vector3(side * 1.65f, -0.04f, -0.45f), new Vector3(1.75f, 0.2f, 1.35f), armor, new Vector3(0f, side * 20f, 0f));
            Part("Engine nacelle", new Vector3(side * 1.55f, 0.03f, -1.1f), new Vector3(0.72f, 0.78f, 2.4f), hull);
            Part("Nacelle cowl", new Vector3(side * 1.55f, 0.46f, -1.05f), new Vector3(0.65f, 0.16f, 1.55f), armor);
            Part("Engine nozzle", new Vector3(side * 1.55f, 0.03f, -2.35f), new Vector3(0.53f, 0.53f, 0.2f), light);
            Part("Intake", new Vector3(side * 1.55f, 0.03f, 0.12f), new Vector3(0.48f, 0.5f, 0.12f), armor);
            Part("Tail fin", new Vector3(side * 1.55f, 0.74f, -1.95f), new Vector3(0.18f, 0.76f, 0.85f), armor, new Vector3(0f, 0f, side * -16f));
            int index = side < 0 ? 0 : 1;
            if (HudFeedback.DecorativeMotion)
            {
                TrailRenderer trail = HoverVisuals.ReplayMovementTrail(shuttle.transform, new Color(.26f, .85f, 1f), side);
                trail.transform.localPosition = new Vector3(side * 1.55f, .03f, -2.46f);
                trail.time = .46f;
                trail.widthMultiplier = .44f;
                trails[index] = trail;
            }
            skids[index] = Part("Landing skid", new Vector3(side * 0.8f, -0.78f, 0f), new Vector3(0.19f, 0.16f, 2.95f), armor);
            Part("Wing navigation strip", new Vector3(side * 2.26f, 0.09f, -0.45f), new Vector3(0.23f, 0.045f, 0.8f), light);
            for (int i = 0; i < 3; i++)
                Part("Cooling vent", new Vector3(side * 1.92f, 0.18f, -0.75f - i * 0.34f), new Vector3(0.05f, 0.22f, 0.14f), armor);
        }
        return shuttle;
    }

    // Let the existing camera keep its listener. The result view shows the actual
    // winning drone (including its victory face) until the next camera is ready.
    private Camera winnerCamera;
    private Transform winnerSubject;
    private Vector3 winnerDirection;
    private float winnerStarted;
    internal bool FramingWinner => winnerCamera != null;
    private static readonly float[] WinnerAngles = { -24f, 24f, 0f, -58f, 58f, -90f, 90f };

    private bool BeginWinnerShot(List<PlayerInfo> standings)
    {
        Camera template = mapcam != null ? mapcam.GetComponentInChildren<Camera>(true) : null;
        if (template == null) return false;
        int team = IsTeamMode ? WinningTeam() : -1;
        foreach (PlayerInfo entry in standings)
        {
            if (IsTeamMode && GetTeam(entry.actor) != team) continue;
            Player subject = null;
            foreach (Player p in Player.All)
            {
                if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead || p.ActorId != entry.actor) continue;
                subject = p;
                break;
            }
            if (subject != null && TryWinnerAngle(subject.transform, out winnerDirection))
            {
                winnerSubject = subject.transform;
                break;
            }
            if (!IsTeamMode) break;
        }
        if (winnerSubject == null) return false;

        winnerCamera = new GameObject("Match winner").AddComponent<Camera>();
        winnerCamera.transform.SetParent(transform, true);
        winnerCamera.CopyFrom(template);
        winnerCamera.enabled = true;
        winnerCamera.depth = template.depth + 10f;
        winnerCamera.nearClipPlane = .05f;
        winnerCamera.fieldOfView = 48f;
        winnerCamera.cullingMask = (template.cullingMask | (1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer))
            & ~((1 << Layers.LocalGun) | (1 << Layers.Ragdoll) | (1 << Layers.ReplayGun));
        winnerCamera.GetUniversalAdditionalCameraData().renderPostProcessing = template.GetUniversalAdditionalCameraData().renderPostProcessing;
        winnerStarted = Time.unscaledTime;
        UpdateWinnerShot();
        return FramingWinner;
    }

    private static bool TryWinnerAngle(Transform subject, out Vector3 direction)
    {
        Vector3 focus = subject.position + Vector3.up * .25f;
        direction = Vector3.zero;
        float best = 0f;
        foreach (float angle in WinnerAngles)
        {
            Vector3 candidate = Quaternion.Euler(0f, subject.eulerAngles.y + angle, 0f) * new Vector3(0f, .25f, 4.8f);
            Vector3 clear = DeathCam.ClipOffset(focus, candidate, Player.WorldMask);
            if (clear.sqrMagnitude <= best || Physics.CheckSphere(focus + clear, .15f, Player.WorldMask, QueryTriggerInteraction.Ignore)
                || DroneInWinnerShot(subject, focus + clear, focus)) continue;
            best = clear.sqrMagnitude;
            direction = candidate.normalized;
            if (best >= 4.4f * 4.4f) break;
        }
        return best >= 3.4f * 3.4f;
    }

    // Another drone near the camera or in front of the winner: the camera would sit inside its body
    // (drawn from inside, so only its gun shows, floating) or have it block the winner
    private static bool DroneInWinnerShot(Transform subject, Vector3 cameraAt, Vector3 focus)
    {
        Vector3 line = focus - cameraAt;
        float length = line.magnitude;
        if (length < .01f) return false;
        foreach (Player p in Player.All)
        {
            if (p == null || p.transform == subject || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
            Vector3 centre = p.transform.position + Vector3.up * .25f;
            float along = Mathf.Clamp(Vector3.Dot(centre - cameraAt, line) / (length * length), 0f, 1f);
            // Close to the winner along the line means beside them, which is fine
            if (along * length > length - 1.2f) continue;
            if ((cameraAt + line * along - centre).sqrMagnitude < 1.1f * 1.1f) return true;
        }
        return false;
    }

    private void UpdateWinnerShot()
    {
        if (winnerCamera == null) return;
        if (winnerSubject == null) { EndWinnerShot(); return; }
        float progress = HudFeedback.DecorativeMotion ? Mathf.Clamp01((Time.unscaledTime - winnerStarted) / 2f) : 0f;
        Vector3 focus = winnerSubject.position + Vector3.up * .25f;
        Vector3 offset = DeathCam.ClipOffset(focus, winnerDirection * Mathf.SmoothStep(4.8f, 4.35f, progress), Player.WorldMask);
        if (offset.sqrMagnitude < 3f * 3f) { EndWinnerShot(); return; }
        // Aim slightly below centre so the face clears the lower result band.
        winnerCamera.transform.SetPositionAndRotation(focus + offset, Quaternion.LookRotation(-offset) * Quaternion.Euler(8f, 0f, 0f));
    }

    // No spectator camera survived to reveal the next view. Cover a last-moment
    // skip or late camera activation, but never wait indefinitely for the network.
    private IEnumerator RevealAfterDeathReplay(float remaining)
    {
        Image cover = CreateEndFade();
        cover.color = Color.black;
        float deadline = Time.unscaledTime + (remaining <= .25f ? remaining + .12f : 0f);
        float duration = GameSettings.ReducedMotion ? .08f : .16f;
        float age = 0f;
        while (cover != null && ready && !Ending && !MatchOver && !IsReplaying && age < duration)
        {
            Camera eyes = Player.Local != null ? Player.Local.normalCam : null;
            if ((eyes != null && eyes.isActiveAndEnabled) || Time.unscaledTime >= deadline)
            {
                cover.color = new Color(0f, 0f, 0f, Mathf.SmoothStep(1f, 0f, age / duration));
                age += Time.unscaledDeltaTime;
            }
            yield return null;
        }
        if (cover != null) Destroy(cover.gameObject);
    }

    private void EndWinnerShot()
    {
        if (winnerCamera != null)
        {
            winnerCamera.enabled = false;
            Destroy(winnerCamera.gameObject);
        }
        winnerCamera = null;
        winnerSubject = null;
    }

    private IEnumerator EndSequence(bool timeUp)
    {
        // The popup and anything waiting for it go: the results show the XP instead
        if (xpPopupRoutine != null) StopCoroutine(xpPopupRoutine);
        xpPopupRoutine = null;
        popups.Clear();
        heldPopups.Clear();
        HideXpPopup();
        leaderboard.gameObject.SetActive(false);
        if (introRoutine != null) StopCoroutine(introRoutine);
        introRoutine = null;
        introHoldsHud = false;
        GameObject intro = GameObject.Find(HudPaths.MapIntro);
        if (intro != null) Destroy(intro);
        // The final stretch's music stops; the end music is made while everyone is frozen on the
        // banner, ready for the awards
        MatchMusic.Stop();
        MatchMusic.Prepare();

        // Keep the final score visible, then give everyone the same replay slot.
        StopReplay();
        FeedbackUI.ClearCombat();
        // The extraction shot brings up its own result band as the shuttle clears the facility.
        DescribeResult(timeUp, out string kicker, out string title, out Color titleColor, out string subtitle);
        MenuAudio.MatchFinished(localOutcome);
        List<PlayerInfo> standings = SortPlayers(playerInfo);
        string winningTitle = ResultWinner(standings)?.ToUpperInvariant();
        bool announceWinner = winningTitle != null && title != "VICTORY" && title != "TIED FOR 1ST";
        string openingTitle = announceWinner ? winningTitle : title;
        string openingSubtitle = !announceWinner && winningTitle != null ? winningTitle + "  ·  " + subtitle : subtitle;
        bool coopVictory = IsCoop && OutbreakPhase == CoopPhase.Victory;
        RectTransform announcement;
        CanvasGroup introduction;
        if (IsCoop)
        {
            announcement = BuildMatchComplete(CoopExtracted ? IsOperation ? "EXTRACTION CONFIRMED  /  OPERATION COMPLETE" : "EXTRACTION CONFIRMED  /  SURVIVAL COMPLETE" : coopVictory ? "SURVIVAL OBJECTIVE COMPLETE"
                : IsOperation ? $"LAST SIGNAL  /  OBJECTIVE {OutbreakWave}/{OperationRules.ObjectiveCount}" : $"LAST SIGNAL  /  WAVE {OutbreakWave}",
                title: CoopExtracted ? IsOperation ? "SHUTTLE DEPARTING" : "SQUAD EXTRACTED" : coopVictory ? "SQUAD SURVIVED" : "SQUAD OVERRUN",
                tint: coopVictory ? UITheme.HudAccent : UITheme.Danger, lower: CoopExtracted);
            introduction = announcement.gameObject.AddComponent<CanvasGroup>();
        }
        else
        {
            announcement = BuildBanner(kicker, openingTitle, announceWinner ? UITheme.Reward : titleColor,
                openingSubtitle, out introduction, out _, out _);
            endVolume = CreateEndVolume();
            endVolume.weight = .65f;
        }
        introduction.interactable = introduction.blocksRaycasts = false;
        introduction.alpha = 0f;

        pendingDeathReplay = null;
        showingFinishView = showingFinalPlay = true;
        KillReplayClip clip = HasFinalReplay && FinalReplayFrameCount >= KillReplayClip.DataLength ? ReadFinalReplay() : null;
        float replayLength = clip != null ? clip.EndReplayLength(false) : 0f;
        float bestLength = BestPlaySeconds;
        float bestIntro = BestPlayIntroDuration;
        if (bestIntro > 0f && BestPlayActor >= 0 && !SkipRequested) StartCoroutine(PrepareBestPlayIntro());
        float remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        float hold = Mathf.Clamp(remaining - HighlightDuration - replayLength - bestIntro - bestLength, 0f, FinalPlayDuration + BannerTime);
        Image black = null;
        if (IsCoop && CoopExtracted && hold > 0.3f && HasQuest && !SkipRequested)
        {
            if (HighlightDuration + replayLength + bestIntro + bestLength <= 0f)
            {
                black = CreateEndFade();
            }
            yield return PlayEvacuationShot(hold, introduction, black);
        }
        else if (hold > 0f)
        {
            if (!SkipRequested && winningTitle != null && BeginWinnerShot(standings))
            {
                announcement.anchorMin = new Vector2(0f, .23f);
                announcement.anchorMax = new Vector2(1f, .23f);
            }
            StartCoroutine(FadeGroup(introduction, Mathf.Min(.3f, BannerRevealTime)));
            yield return WaitCinematic(hold, introduction);
        }
        showingFinalPlay = false;
        Destroy(announcement.gameObject);
        if (endVolume != null) endVolume.weight = 0f;

        remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        float objectiveSlot = Mathf.Min(HighlightDuration, remaining - replayLength - bestIntro - bestLength);
        if (!SkipRequested && objectiveSlot > 0.25f)
        {
            if (replayLength + bestIntro + bestLength <= 0f) black = CreateEndFade();
            yield return PlayObjectiveHighlight(objectiveSlot, endFade: black);
        }
        remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        float replaySlot = Mathf.Min(replayLength, remaining - bestIntro - bestLength);
        if (!SkipRequested && clip != null && replaySlot > 0.25f)
        {
            StartReplay(clip, true);
            yield return WaitCinematic(replaySlot);
            if (!SkipRequested && (bestLength > 0f || bestIntro > 0f)) StopReplay();
        }
        remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        float introSlot = Mathf.Min(bestIntro, remaining - bestLength);
        if (!SkipRequested && introSlot > 0.25f && BestPlayActor >= 0)
        {
            yield return PlayBestPlayerIntro(introSlot);
            // If the intro used the entire slot, keep its fade through the camera handoff.
            if (SkipRequested || (FinishViewDeadline.RemainingTime(Runner) ?? 0f) <= .25f)
            {
                black = UITheme.NewImage("Highlight cut", MatchCanvas, Color.black, 0f);
                UITheme.Stretch(black.rectTransform);
            }
        }
        remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        float bestSlot = Mathf.Min(bestLength, remaining);
        if (black == null && !SkipRequested && bestSlot > 0.25f)
        {
            if (BestObjectiveKind != 0)
            {
                black = CreateEndFade();
                yield return PlayObjectiveHighlight(bestSlot, true, black);
            }
            else
            {
                float end = Time.unscaledTime + bestSlot;
                // Large replay data may arrive a few frames after the state snapshot.
                float dataDeadline = Mathf.Min(end - 0.6f, Time.unscaledTime + 0.5f);
                while (localBestPlay == null && !SkipRequested && Time.unscaledTime < dataDeadline &&
                    (FinishViewDeadline.RemainingTime(Runner) ?? 0f) > 0.6f)
                    yield return null;
                if (!SkipRequested && localBestPlay != null && end - Time.unscaledTime > 0.25f)
                {
                    StartReplay(localBestPlay, true, BestPlayLabel(FinalBestPlayReason));
                    yield return WaitCinematic(Mathf.Max(0f, end - Time.unscaledTime));
                }
            }
        }

        DiscardPreparedHighlight();
        // The outcome has already been shown. Preserve the common tick deadline rather
        // than showing a second result banner after the Play of the Game.
        remaining = FinishViewDeadline.RemainingTime(Runner) ?? 0f;
        if (remaining > 0f) yield return WaitCinematic(remaining);

        // 2. Fade to black and cut to the map camera
        if (black == null) black = CreateEndFade();
        // A skip during the wait for objective data may bypass its camera entirely.
        if (black.color.a < 1f) yield return FadeImage(black, 0f, 1f, CutFadeTime);
        black.raycastTarget = true;

        EndWinnerShot();
        // Keep the last replay camera alive until the world is covered.
        StopReplay();
        showingFinishView = false;
        if (endVolume != null) endVolume.weight = 0f;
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
            while ((awards == null || awards.Count == 0) && !SkipRequested && Time.unscaledTime < slotEnd - CutFadeTime - 1f) yield return null;
            if (awards != null && awards.Count > 0 && !SkipRequested && Time.unscaledTime < slotEnd - CutFadeTime - AwardsFadeIn)
            {
                activeAwardsStage = AwardStage.Create(AwardEntries(), mapcam.GetComponentInChildren<Camera>(), MatchCanvas);
                activeAwardsStage.Emotes = awardEmotes;
                activeAwardsStage.SendEmote = SendAwardEmote;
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
            // A passed skip vote brings the results forward
            while (Time.unscaledTime < slotEnd && (ResultsOpen.RemainingTime(Runner) ?? 0f) > ResultsFadeIn)
                yield return null;
        }

        // 4. Results (and the vote for the next map, when there is one)
        bool voting = VotingAvailable;
        float resultsTime = ResultsTime;
        Text countdown = ShowResults(title, titleColor, kicker, subtitle);
        if (cards == 0 || awards == null || awards.Count == 0)
        {
            if (IsCoop && localOutcome > 0) MatchMusic.PlayVictory();
            else MatchMusic.PlayMenu();
        }
        black.transform.SetAsLastSibling();
        black.raycastTarget = false; // fading overlay must not swallow result navigation
        yield return FadeImage(black, 1f, 0f, ResultsFadeIn);
        Destroy(black.gameObject);

        int lastSecond = -1;
        bool votesOpen = false;
        while (Object != null && Object.IsValid)
        {
            if (closingResults)
            {
                CloseResultEndDialog();
                // The scene should unload this coroutine. A client that never follows the
                // host's transition must not sit under a permanent loading overlay.
                if (DedicatedParty && transitioningParty && !HasStateAuthority)
                {
                    yield return new WaitForSecondsRealtime(30f);
                    if (Object != null && Object.IsValid && !NetworkSession.LeavingOrMigrating)
                        NetworkSession.Leave();
                }
                yield break;
            }
            ResizeResults();
            RefreshPartyResultActions();
            bool acceptingVotes = VoteIsOpen;
            if (acceptingVotes != votesOpen)
            {
                SetVoteControls(acceptingVotes, !acceptingVotes && ResultsDeadline.ExpiredOrNotRunning(Runner));
                // Do not steal focus from the scoreboard or rewards when the vote opens.
                if (acceptingVotes && resultShowingVote && voteButtons.Count > 0 && MenuNavigation.Current == null)
                    MenuNavigation.Focus(resultVoteTab);
                votesOpen = acceptingVotes;
            }
            remaining = ResultsDeadline.RemainingTime(Runner) ?? 0f;
            countdownFill.anchorMax = new Vector2(Mathf.Clamp01(remaining / resultsTime), 1f);
            int seconds = Mathf.CeilToInt(remaining);
            if (seconds != lastSecond)
            {
                countdown.text = DedicatedParty && !PartyPlaysOn ? $"LOBBY IN {seconds}" : voting ? $"NEXT MAP IN {seconds}" : $"BACK TO MENU IN {seconds}";
                lastSecond = seconds;
            }
            if (remaining <= 0f) break;
            yield return null;
        }
        CloseResultEndDialog();
        if (Object == null || !Object.IsValid) yield break;
        CloseVoteControls();

        // 5. Dedicated parties go on together: to the next map, or back to the lobby after Outbreak.
        if (DedicatedParty)
        {
            if (HasStateAuthority)
            {
                // Scene authority may briefly be busy when the results timer expires.
                // Retry until it is ready, rather than abandoning the whole party in results.
                float returnUntil = Time.realtimeSinceStartup + 10f;
                while (!closingResults && Object != null && Object.IsValid && !NetworkSession.LeavingOrMigrating &&
                    Time.realtimeSinceStartup < returnUntil)
                {
                    BeginPartyTransition(PartyPlaysOn, false);
                    if (!closingResults) yield return null;
                }
                if (!closingResults && Object != null && Object.IsValid && !NetworkSession.LeavingOrMigrating)
                    EndResultsLobby();
                yield break;
            }
            if (countdown != null) countdown.text = PartyPlaysOn ? "LOADING NEXT MAP" : "RETURNING TO LOBBY";
            // Clients never independently load a map; the same Fusion runner follows the host.
            yield return new WaitForSecondsRealtime(16f);
            if (NetworkSession.LeavingOrMigrating) yield break;
            if (transitioningParty)
            {
                yield return new WaitForSecondsRealtime(20f);
                if (Object == null || !Object.IsValid || NetworkSession.LeavingOrMigrating) yield break;
            }
            if (!closingResults || transitioningParty) NetworkSession.Leave();
            yield break;
        }

        // Legacy / Quick Play: the next map, loaded by the host for everyone...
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
        localOutcome = IsCoop ? (OutbreakPhase == CoopPhase.Victory ? 1 : OutbreakEndless ? 0 : -1)
            : title == "EXTRACTED" || title == "VICTORY" || title == "TIED FOR 1ST" ? 1 : title == "DRAW" || title == "MATCH OVER" ? 0 : -1;
    }

    private void DescribeResultText(bool timeUp, out string kicker, out string title, out Color color, out string subtitle)
    {
        kicker = timeUp ? "TIME'S UP" : IsCapGrab ? "CAP LIMIT REACHED" : IsDomination || IsObjectiveCapMode ? "SCORE LIMIT REACHED"
            : IsGunGame ? "GUN LADDER FINISHED" : "KILL LIMIT REACHED";
        Color win = UITheme.AccentText;
        Color lose = new Color(1f, 0.42f, 0.38f);

        if (IsCoop)
        {
            bool won = OutbreakPhase == CoopPhase.Victory;
            kicker = HasQuest ? "CONTAINMENT 09 / OPERATION REPORT" : "OUTBREAK / SURVIVAL REPORT";
            title = won ? "VICTORY" : "DEFEAT";
            color = won ? win : lose;
            if (CoopExtracted)
            {
                title = "EXTRACTED";
                subtitle = IsOperation ? $"OPERATION: PATIENT ZERO COMPLETE  ·  {DebriefClearedWaves}/{OperationRules.ObjectiveCount} OBJECTIVES"
                    : $"SQUAD EXTRACTED  ·  {DebriefClearedWaves} WAVES CLEARED";
                return;
            }
            if (OutbreakEndless)
            {
                title = "RUN COMPLETE";
                color = win;
                int best = FacilityBalanceEnabled ? Profile.outbreak.ContainmentBest(OutbreakDifficulty, true) : Profile.outbreak.bestEndlessWave;
                subtitle = $"SURVIVED {DebriefClearedWaves} WAVES  ·  BEST {best}";
                return;
            }
            if (IsOperation)
            {
                subtitle = $"SQUAD ELIMINATED IN ACT {OperationRules.CurrentAct(OperationProgress)}  ·  {DebriefClearedWaves}/{OperationRules.ObjectiveCount} OBJECTIVES CLEARED";
                return;
            }
            if (!won && ExtractionStarted)
            {
                subtitle = $"SQUAD OVERRUN DURING EXTRACTION  ·  {DebriefClearedWaves} WAVES CLEARED";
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
            subtitle = $"SHARING THE TOP {ResultScore(myKills)}";
        }
        else if (myKills == top.kills)
        {
            title = "VICTORY"; color = win;
            subtitle = $"TOP OF THE BOARD {ResultScore(myKills)}";
        }
        else if (leaders > 1)
        {
            title = "TIE AT THE TOP"; color = UITheme.TextColor;
            subtitle = $"YOU PLACED {Ordinal(place)} {ResultScore(myKills)}";
        }
        else
        {
            title = TextRules.Escape(top.profile.username.ToUpperInvariant()) + " WINS"; color = UITheme.TextColor;
            subtitle = $"YOU PLACED {Ordinal(place)} {ResultScore(myKills)}";
        }
    }

    // The score in the banner's line. Gun Game's is a place on the ladder: grenade kills and shoves don't
    // move it, so it isn't the player's kill count.
    private string ResultScore(int score) => IsGunGame
        ? $"ON STEP {HudRules.GunGameForm(score)} OF {GunGameRules.Steps}"
        : $"WITH {score} {(score == 1 ? ScoreWord.TrimEnd('S') : ScoreWord)}";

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
        group.blocksRaycasts = group.interactable = false;

        Image backdrop = UITheme.NewImage("Band", root, new Color(0.01f, 0.015f, 0.03f, 0.72f), 0f);
        band = backdrop.rectTransform;
        UITheme.Stretch(band);
        Image accent = UITheme.NewImage("Accent", band, new Color(color.r, color.g, color.b, 0.8f), 0f);
        UITheme.Row(accent.rectTransform, 0f, 2f);
        Image accentBottom = UITheme.NewImage("Accent", band, new Color(color.r, color.g, color.b, 0.8f), 0f);
        UITheme.Row(accentBottom.rectTransform, 238f, 2f);

        Text kick = UITheme.NewText("Kicker", root, 22, UITheme.MutedText, TextAnchor.MiddleCenter);
        UITheme.SetFont(kick, UITheme.FontRole.Body);
        UITheme.Row(kick.rectTransform, 28f, 28f, 0.02f, 0.98f);
        kick.text = kicker;

        titleText = UITheme.NewText("Title", root, 104, color, TextAnchor.MiddleCenter);
        UITheme.SetFont(titleText, UITheme.FontRole.Display);
        UITheme.Row(titleText.rectTransform, 58f, 120f, 0.02f, 0.98f);
        titleText.text = title;
        UITheme.AddShadow(titleText, 0.8f);

        Text sub = UITheme.NewText("Subtitle", root, 24, UITheme.TextColor, TextAnchor.MiddleCenter);
        UITheme.SetFont(sub, UITheme.FontRole.Body);
        UITheme.Row(sub.rectTransform, 178f, 32f, 0.02f, 0.98f);
        sub.text = subtitle;
        foreach (Text line in new[] { kick, titleText, sub })
        {
            line.horizontalOverflow = HorizontalWrapMode.Wrap;
            line.verticalOverflow = VerticalWrapMode.Truncate;
            line.resizeTextForBestFit = true;
            line.resizeTextMaxSize = line.fontSize;
            line.resizeTextMinSize = line == titleText ? 22 : 12;
        }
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
        bool success = IsCoop && OutbreakPhase == CoopPhase.Victory;
        color.saturation.Override(success ? -12f : -75f);
        color.postExposure.Override(success ? -0.08f : -0.35f);
        Vignette vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(success ? 0.22f : 0.45f);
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

    private Image CreateEndFade()
    {
        Image fade = UITheme.NewImage("End Fade", MatchCanvas, Color.clear, 0f);
        UITheme.Stretch(fade.rectTransform);
        fade.raycastTarget = false;
        return fade;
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

    #region Skipping the cinematics

    private RectTransform skipArea;
    private Button skipButton;
    private int skipLabelState = -1;

    // Waits through a cinematic beat, ending at once if the vote to skip passes
    private IEnumerator WaitCinematic(float seconds, CanvasGroup resultBand = null)
    {
        float end = Time.unscaledTime + seconds;
        // Use the tail of the existing slot. Short late-join slots may still be revealing.
        float release = GameSettings.ReducedMotion ? .08f : .2f;
        while (Time.unscaledTime < end && !SkipRequested)
        {
            float left = end - Time.unscaledTime;
            if (resultBand != null && seconds > .55f && left < release)
                resultBand.alpha = Mathf.SmoothStep(0f, 1f, left / release);
            yield return null;
        }
    }

    // Everyone, each frame while the match is ending: the skip button (bottom right) with the
    // host's count, and Ready (or a click / tap) to vote
    private void UpdateSkipVote()
    {
        bool cinematic = matchEnded && (showingFinishView || activeAwardsStage != null);
        bool show = cinematic && SkipVoteOpen && MatchCanvas != null;
        if (activeAwardsStage != null && SkipRequested) activeAwardsStage.Skip = true;
        UpdateEarlyVote(show);
        if (!show)
        {
            if (skipButton != null) skipButton.gameObject.SetActive(false);
            return;
        }
        if (skipButton == null)
        {
            skipArea = UITheme.NewSafeArea(MatchCanvas, "Cinematic controls");
            skipButton = UITheme.NewButton(skipArea, "SKIP", UITheme.ButtonStyle.Secondary, SkipVote, 20, 46f);
            skipButton.name = "Skip Cinematics";
            RectTransform vote = (RectTransform)skipButton.transform;
            vote.anchorMin = vote.anchorMax = vote.pivot = Vector2.right;
            skipLabelState = -1;
        }
        RectTransform buttonRect = (RectTransform)skipButton.transform;
        float width = Mathf.Clamp(skipArea.rect.width - 2f * KillReplayView.VoteMargin, 1f, KillReplayView.VoteWidth);
        Vector2 size = new Vector2(width, 46f);
        if (buttonRect.sizeDelta != size) buttonRect.sizeDelta = size;
        // In from the edge on ultrawide, like the HUD
        Vector2 place = new Vector2(-KillReplayView.VoteMargin - HudRules.SafeInset(skipArea.rect.width, skipArea.rect.height), 8f);
        if (buttonRect.anchoredPosition != place) buttonRect.anchoredPosition = place;
        if (!skipButton.gameObject.activeSelf) skipButton.gameObject.SetActive(true);
        // Replays and the awards stage add their own UI to the canvas: stay on top of them
        if (skipArea.GetSiblingIndex() != skipArea.parent.childCount - 1)
            skipArea.SetAsLastSibling();
        // Relabel only when something shown changes (no per-frame strings on WebGL)
        int labelState = (mySkipVote ? 1 : 0) | (TouchControls.UsingTouch ? 2 : 0) | (MenuNavigation.UsingGamepad ? 4 : 0) | (SkipVotes << 3) | (SkipNeeded << 11);
        if (labelState != skipLabelState)
        {
            skipLabelState = labelState;
            string key = TouchControls.UsingTouch ? "" : $"[{KeyFor(GameInput.Ready)}]  ";
            UITheme.SetLabel(skipButton, mySkipVote ? $"SKIP VOTED  ·  {SkipVotes}/{SkipNeeded}" : $"{key}VOTE SKIP  ·  {SkipVotes}/{SkipNeeded}");
        }
        skipButton.interactable = !mySkipVote;
        if (!mySkipVote && !GameInput.Blocked && !MenuDialog.IsOpen && GameInput.Pressed(GameInput.Ready)) SkipVote();
        if (earlyVotePanel == null) BuildEarlyVote();
    }

    // The map choices above the skip button, so the vote can be settled before the results open: the
    // gun form keys, a click or a tap. A controller, whose buttons are all taken here (the d-pad skips,
    // the rest pose the drone), votes on the results.
    private RectTransform earlyVotePanel;
    private readonly List<Button> earlyVoteButtons = new List<Button>();
    private readonly List<int> earlyVoteOptions = new List<int>();
    private int earlyVoteLabelState = -1;
    private const float EarlyVoteRow = 38f, EarlyVoteGap = 4f, EarlyVoteHeading = 26f;

    private void BuildEarlyVote()
    {
        MapData[] maps = Launcher.Maps;
        if (!VotingAvailable || skipArea == null) return;
        earlyVoteButtons.Clear();
        earlyVoteOptions.Clear();
        earlyVoteLabelState = -1;
        earlyVotePanel = UITheme.NewRect("Early map vote", skipArea);
        earlyVotePanel.anchorMin = earlyVotePanel.anchorMax = earlyVotePanel.pivot = Vector2.right;
        Image backing = UITheme.NewImage("Heading", earlyVotePanel, UITheme.Backdrop, 0f);
        UITheme.Row(backing.rectTransform, 0f, EarlyVoteHeading, 0f, 1f);
        backing.raycastTarget = false;
        Text heading = UITheme.NewText("Text", backing.transform, 18, UITheme.TextColor, TextAnchor.MiddleCenter);
        UITheme.Stretch(heading.rectTransform);
        heading.text = "NEXT MAP";
        heading.raycastTarget = false;
        for (int option = 0; option < VoteOptions; option++)
        {
            int map = VoteMaps[option] - 1;
            if (map < 0 || map >= maps.Length) continue;
            int index = option;
            Button button = UITheme.NewButton(earlyVotePanel, "MAP", UITheme.ButtonStyle.Secondary, () => Vote(index), 18, EarlyVoteRow);
            button.name = "Map " + (option + 1);
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            UITheme.Row((RectTransform)button.transform, EarlyVoteHeading + earlyVoteButtons.Count * (EarlyVoteRow + EarlyVoteGap), EarlyVoteRow, 0f, 1f);
            earlyVoteButtons.Add(button);
            earlyVoteOptions.Add(option);
        }
    }

    private void UpdateEarlyVote(bool show)
    {
        if (earlyVotePanel == null) return;
        show = show && VoteIsOpen && !MenuNavigation.UsingGamepad;
        if (earlyVotePanel.gameObject.activeSelf != show) earlyVotePanel.gameObject.SetActive(show);
        if (!show) return;

        float width = ((RectTransform)skipButton.transform).sizeDelta.x;
        float height = EarlyVoteHeading + earlyVoteButtons.Count * (EarlyVoteRow + EarlyVoteGap);
        // Above the replay's timeline, or on a narrow screen above the showcase's own controls
        UITheme.Place(earlyVotePanel, Vector2.right, new Vector2(((RectTransform)skipButton.transform).anchoredPosition.x,
            AwardStage.StackControls(skipArea.rect.width) ? 138f : 66f), new Vector2(width, height));

        int labelState = (myVote + 1) | (TouchControls.UsingTouch ? 8 : 0);
        for (int i = 0; i < earlyVoteOptions.Count; i++) labelState = labelState * 31 + VoteCounts[earlyVoteOptions[i]];
        if (labelState != earlyVoteLabelState)
        {
            earlyVoteLabelState = labelState;
            for (int i = 0; i < earlyVoteButtons.Count; i++)
            {
                int option = earlyVoteOptions[i];
                string key = TouchControls.UsingTouch ? "" : $"[{KeyFor(EarlyVoteKey(i))}]  ";
                string name = TextRules.Escape(Launcher.Maps[VoteMaps[option] - 1].name ?? "");
                UITheme.SetLabel(earlyVoteButtons[i], $"{key}{name}  ·  {VoteCounts[option]}");
                UITheme.SetSelected(earlyVoteButtons[i], option == myVote);
            }
        }
        if (GameInput.Blocked || MenuDialog.IsOpen) return;
        for (int i = 0; i < earlyVoteButtons.Count; i++)
            if (GameInput.Pressed(EarlyVoteKey(i))) Vote(earlyVoteOptions[i]);
    }

    private static UnityEngine.InputSystem.InputAction EarlyVoteKey(int row) =>
        row == 0 ? GameInput.Weapon1 : row == 1 ? GameInput.Weapon2 : GameInput.Weapon3;

    #endregion
}
