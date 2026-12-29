// Outbreak's co-op HUD, built in code on every client from the combat HUD's panels and announcement cards:
// a column under the score strip with Patient Zero's boss panel (its armour plates or exposed core, or the
// quest boss's phase) and the facility PA card, which callouts and popups hang below (CoopTopClearance); the
// main quest's tracker (Manager.CoopQuest.cs) and the teammates panel on the left with each squadmate's
// health, DOWNED countdown or OUT until the next wave; HUD markers on the golden cap's marker card
// (Manager.CapObjectives.cs) for latched, biled and downed squadmates (a red cross with their name, distance and bleed-out
// running down, pulsing as it runs low), the main objective and the optional contract, held at the screen's
// edge with an arrow when out of view (placed by Manager.CoopPings.cs's PlaceMarker), short-range markers
// for the doors, Workshops, stations, consoles and energy refill nearby, and the revive hum, rising in pitch, at a drone being revived. It sits beside the clock, not in the Hud, so it
// stays up while the local drone is down, eliminated or spectating, and goes away for kill cams and
// the end of the match. Reads replicated state and cosmetic bile notifications.
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.UI;

public partial class Manager
{
    private const int MaxTeammateRows = WaveRules.MaxSurvivors - 1;
    private const float TeammateRowWidth = UITheme.HudClusterWidth;
    private const float TeammateRowHeight = 46f;
    private const float BossBarWidth = 560f;

    private class TeammateRow
    {
        public RectTransform root;
        public Text name;
        public Text status;
        public RectTransform fill;
        public Image fillImage;
    }

    private RectTransform coopHudLayer;
    // The world markers and pings: same rect as coopHudLayer, on a nested canvas of their own, so moving
    // them every frame doesn't re-batch the panels
    private RectTransform coopMarkerLayer;
    private RectTransform bossBar;
    private RectTransform bossFill;
    private Image bossFillImage;
    private RectTransform bossIntro;
    private CanvasGroup bossIntroGroup;
    private Text bossIntroTitle, bossIntroSubtitle, bossIntroKicker;
    private float bossIntroAt = -100f;
    private float encounterIntroDuration;
    private int encounterIntroPriority;
    private Image encounterIntroAccent;
    private RectTransform encounterStatus, encounterStatusFill;
    private Image encounterStatusAccent, encounterStatusFillImage;
    private Text encounterStatusTitle, encounterStatusDetail;
    private const float EncounterStatusHeight = 78f;
    private bool encounterPresentationSeen, presentedExtraction, presentedBoarding, presentedQuest;
    private CoopPhase presentedPhase;
    private int presentedOperationProgress;
    private int presentedWave, lastCountdownSecond = -1;
    private bool presentedReactor;
    private const float BossIntroHeight = 108f;
    private Text bossLabel, bossPercent, bossStatus;
    private TeammateRow[] teammateRows;
    private readonly Dictionary<PlayerRef, (string text, float until)> squadDoorNotes =
        new Dictionary<PlayerRef, (string text, float until)>();
    private readonly List<PlayerRef> teammates = new List<PlayerRef>();

    // The column under the score strip: the boss panel, then the facility PA card. The callouts and
    // popups (FeedbackUI) hang below whatever of it is showing (CoopTopClearance), so nothing overlaps.
    // The column starts where the callouts do (FeedbackUI.CalloutTop), clear of the strip and its goal line
    private const float CoopColumnTop = FeedbackUI.CalloutTop, BossPanelHeight = 84f, PaHeight = 112f;
    private float coopColumnBottom;
    internal float CoopTopClearance => coopHudLayer != null && coopHudLayer.gameObject.activeInHierarchy && coopColumnBottom > 0f
        ? Mathf.Max(0f, coopColumnBottom + UITheme.AnnounceRowGap - FeedbackUI.CalloutTop) : 0f;

    // The facility PA card (Containment 09): typed out, held, then faded
    private const float PaTypeRate = 30f, PaHoldSeconds = 7f, PaFadeSeconds = 1.2f, PaWidth = 960f;
    private RectTransform paBanner;
    private CanvasGroup paGroup;
    private Text paKicker, paMessage;
    private Image paLight;
    private string paText;
    private float paStarted = -1f;
    private float paJitter;
    private bool paRoutine;
    private int paRoutineWave;
    private int paShownCharacters = -1;
    private string paShownCursor;

    // Everyone, from ContainmentAtmosphere: the PA speaks (the same message again while it shows is ignored)
    public void ShowFacilityPa(string message, bool routine = false)
    {
        if (string.IsNullOrEmpty(message) || matchEnded || CoopMigrationPaused) return;
        if (coopHudLayer == null && !BuildCoopHud()) return;
        if (routine && (xpPopupRoutine != null || promptWorkshop || MenuDialog.IsOpen || OutbreakPhase != CoopPhase.Preparing || ExtractionStarted
            || DedicatedReactor || CoopQuestWave || (CoopDeadline.RemainingTime(Runner) ?? 0f) <= 5f)) return;
        // Routine advice must never replace an urgent facility message.
        if (paStarted >= 0f && (paText == message || (routine && !paRoutine))) return;
        paRoutine = routine;
        paRoutineWave = OutbreakWave;
        paText = message;
        paShownCharacters = -1;
        paShownCursor = null;
        paStarted = Time.unscaledTime;
        paBanner.gameObject.SetActive(true);
        if (routine) GameSfx.Play2D(GameSfx.PaChime, 0.036f);
        UpdatePaBanner();
    }

    private void ClearFacilityPa()
    {
        paStarted = -1f;
        paJitter = 0f;
        if (paBanner != null) paBanner.gameObject.SetActive(false);
    }

    // An announcement card with the warning accent: a blinking speaker light and FACILITY PA over the
    // message, in the same type and surfaces as the rest of the combat announcements
    private void BuildPaBanner()
    {
        paBanner = UITheme.NewAnnounceCard("Facility PA", coopHudLayer, UITheme.Warning).rectTransform;
        UITheme.Place(paBanner, new Vector2(0.5f, 1f), new Vector2(0f, -CoopColumnTop), new Vector2(PaWidth, PaHeight));
        paBanner.pivot = new Vector2(0.5f, 1f);
        paGroup = paBanner.gameObject.AddComponent<CanvasGroup>();
        paGroup.blocksRaycasts = false;
        paGroup.interactable = false;
        paKicker = UITheme.CreateHudLabel(paBanner, "Kicker", "FACILITY PA  ·  ALL SECTIONS", UITheme.HudCaptionSize, UITheme.Warning, TextAnchor.MiddleCenter);
        UITheme.SetFont(paKicker, UITheme.FontRole.Data);
        UITheme.Place(paKicker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(PaWidth - 80f, 20f));
        paLight = UITheme.NewImage("Light", paBanner, UITheme.Warning, 5f);
        UITheme.Place(paLight.rectTransform, new Vector2(0.5f, 1f), new Vector2(-138f, -15f), new Vector2(10f, 10f));
        Image divider = UITheme.NewImage("Divider", paBanner, UITheme.AnnounceDivider, 0f);
        UITheme.Place(divider.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -38f), new Vector2(PaWidth - 80f, 1f));
        paMessage = UITheme.CreateHudLabel(paBanner, "Message", "", UITheme.HudClockSize, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(paMessage, UITheme.FontRole.Display);
        paMessage.horizontalOverflow = HorizontalWrapMode.Wrap;
        paMessage.verticalOverflow = VerticalWrapMode.Truncate;
        paMessage.resizeTextForBestFit = true;
        paMessage.resizeTextMinSize = 18;
        paMessage.resizeTextMaxSize = UITheme.HudClockSize;
        UITheme.Place(paMessage.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(PaWidth - 64f, 62f));
        paBanner.gameObject.SetActive(false);
    }

    // Types the message out with a cursor, holds it, fades it; the speaker light blinks and the card
    // flickers now and then like a failing PA (steady with Reduced Motion)
    private void UpdatePaBanner()
    {
        if (paBanner == null || paStarted < 0f) return;
        if (CoopMigrationPaused || (paRoutine && (OutbreakPhase != CoopPhase.Preparing
            || paRoutineWave != OutbreakWave || ExtractionStarted || DedicatedReactor || CoopQuestWave
            || (CoopDeadline.RemainingTime(Runner) ?? 0f) <= 5f)))
        {
            ClearFacilityPa();
            return;
        }
        // Drop routine advice when an unlock or purchase takes priority.
        if (paRoutine && (xpPopupRoutine != null || promptWorkshop || MenuDialog.IsOpen))
        {
            ClearFacilityPa();
            return;
        }
        if ((bossIntro != null && bossIntro.gameObject.activeSelf) ||
            (xpPopupRoutine != null && popups.Current.kind == PopupQueue.Kind.Urgent))
        {
            paStarted = Time.unscaledTime;
            paGroup.alpha = 0f;
            return;
        }
        float t = Time.unscaledTime - paStarted;
        bool motion = HudFeedback.DecorativeMotion && GameSettings.HudAnimations;
        float total = (motion ? paText.Length / PaTypeRate : 0f) + PaHoldSeconds;
        if (t > total + PaFadeSeconds)
        {
            ClearFacilityPa();
            return;
        }
        int shown = motion ? Mathf.Clamp(Mathf.FloorToInt((t - 0.3f) * PaTypeRate), 0, paText.Length) : paText.Length;
        string cursor = motion && t < total && (shown < paText.Length || Mathf.Repeat(t, 0.9f) < 0.45f) ? "_" : "";
        if (shown != paShownCharacters || cursor != paShownCursor)
        {
            paShownCharacters = shown;
            paShownCursor = cursor;
            paMessage.text = paText.Substring(0, shown) + cursor;
        }
        paGroup.alpha = motion ? Mathf.Clamp01(t / 0.25f) * Mathf.Clamp01((total + PaFadeSeconds - t) / PaFadeSeconds) : 1f;
        paLight.color = UITheme.Warning;
        paJitter = 0f;
    }

    // A single-line label that shrinks (down to min) rather than spilling out of its panel
    private static void FitHudText(Text text, int min)
    {
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = min;
        text.resizeTextMaxSize = text.fontSize;
    }

    // Stacks the boss panel and the PA card under the score strip, below its goal line as actually drawn
    private readonly Vector3[] goalCorners = new Vector3[4];
    private float placedCoopClearance;

    private RectTransform effectsPanel;
    private Text effectsDetail;
    private readonly System.Text.StringBuilder effectsText = new System.Text.StringBuilder(256);

    private void UpdateActiveEffects()
    {
        Player body = Player.Local != null ? Player.Local : Player.FindPlayer(spectating);
        effectsText.Clear();
        void Add(string text)
        {
            if (effectsText.Length > 0) effectsText.Append('\n');
            effectsText.Append(text);
        }
        if (body != null && !body.IsDead && body.Object != null && body.Object.IsValid)
        {
            if (CoopRules.Level(body.Upgrades, CoopUpgrade.EmergencyRepair) > 0)
                Add(body.CoopRepairUsed ? "EMERGENCY REPAIR / USED" : "EMERGENCY REPAIR / READY");
            if (CoopRules.Level(body.Upgrades, CoopUpgrade.LastStand) > 0)
            {
                bool active = false;
                foreach (Player ally in Player.All)
                    if (ally != null && ally != body && ally.IsDowned) { active = true; break; }
                if (active) Add("LAST STAND / +35% DAMAGE");
            }
            int charge = StationRules.OverchargeTier(body.Mods);
            if (charge > 0) Add($"WEAPON OVERCHARGE / TIER {charge}");
            // Nearby consoles show their own state on their markers (UpdateNearbyMarkers)
        }
        // Phones keep the left side for the mission card and squad; these are a nice-to-know
        bool show = effectsText.Length > 0 && !TouchControls.UsingTouch;
        if (effectsPanel == null && show)
        {
            Image panel = UITheme.StyleCombatPanel(UITheme.NewImage("Active effects", coopHudLayer, UITheme.HudSurface, UITheme.HudPanelRadius));
            effectsPanel = panel.rectTransform;
            Text heading = UITheme.CreateHudLabel(effectsPanel, "Heading", "ACTIVE SYSTEMS", UITheme.HudCaptionSize, UITheme.AccentText, TextAnchor.MiddleLeft);
            UITheme.Place(heading.rectTransform, new Vector2(0,1), new Vector2(12,-6), new Vector2(TeammateRowWidth - 24,18));
            effectsDetail = UITheme.CreateHudLabel(effectsPanel, "Effects", "", 15, UITheme.HudText, TextAnchor.UpperLeft);
            effectsDetail.horizontalOverflow = HorizontalWrapMode.Wrap;
            effectsDetail.verticalOverflow = VerticalWrapMode.Truncate;
        }
        if (effectsPanel == null) return;
        if (effectsPanel.gameObject.activeSelf != show) effectsPanel.gameObject.SetActive(show);
        if (!show) return;
        string detail = effectsText.ToString();
        if (effectsDetail.text != detail) effectsDetail.text = detail;
        int lines = 1;
        for (int i = 0; i < detail.Length; i++) if (detail[i] == '\n') lines++;
        float height = 30f + Mathf.Min(lines, 6) * 19f;
        UITheme.Place(effectsPanel, new Vector2(0f,.5f), new Vector2(UITheme.HudMargin, -34f - height * .5f), new Vector2(TeammateRowWidth,height));
        UITheme.Place(effectsDetail.rectTransform, new Vector2(0,1), new Vector2(12,-26), new Vector2(TeammateRowWidth-24,height-30));
    }

    // The radar, persistent objective and squad/effects rows share a single left-side stack.
    // On touch, the bottom half belongs to the movement thumb and health readout.
    private bool compactSquad;

    private void LayoutMobileCoopSidebar()
    {
        if (coopHudLayer == null) return;
        RectTransform tracker = questTracker != null ? questTracker.transform.parent as RectTransform : null;
        if (compactSquad != TouchFacilityHud)
        {
            compactSquad = TouchFacilityHud;
            float rowWidth = compactSquad ? 300f : TeammateRowWidth;
            float top = compactSquad ? -3f : -8f;
            foreach (TeammateRow row in teammateRows)
            {
                row.root.sizeDelta = new Vector2(rowWidth, compactSquad ? 34f : TeammateRowHeight);
                Vector2 half = new Vector2(rowWidth * .5f - 12f, 20f);
                UITheme.Place(row.name.rectTransform, Vector2.up, new Vector2(12f, top), half);
                UITheme.Place(row.status.rectTransform, Vector2.one, new Vector2(-12f, top), half);
                UITheme.Place((RectTransform)row.fill.parent, new Vector2(.5f, 0f),
                    new Vector2(0f, compactSquad ? 6f : 10f), new Vector2(rowWidth - 24f, compactSquad ? 4f : 6f));
            }
            nextCoopSummaryRefresh = 0f;
        }
        if (!TouchControls.UsingTouch)
        {
            if (tracker != null)
            {
                tracker.localScale = Vector3.one;
                UITheme.Place(tracker, new Vector2(0f, 0.5f),
                    new Vector2(UITheme.HudMargin, 120f + TeammateRowHeight / 2f + UITheme.HudGap + QuestTrackerHeight / 2f), new Vector2(360f, QuestTrackerHeight));
            }
            for (int i = 0; i < teammateRows.Length; i++)
            {
                RectTransform row = teammateRows[i].root;
                row.localScale = Vector3.one;
                UITheme.Place(row, new Vector2(0f, 0.5f), new Vector2(UITheme.HudMargin, 120f - i * (TeammateRowHeight + UITheme.HudGap)), new Vector2(TeammateRowWidth, TeammateRowHeight));
            }
            if (effectsPanel != null) effectsPanel.localScale = Vector3.one;
            return;
        }

        float width = coopHudLayer.rect.width, height = coopHudLayer.rect.height;
        float y = UITheme.HudMargin, x = UITheme.HudMargin;
        if (minimap != null && minimap.gameObject.activeInHierarchy)
        {
            Vector3 corner = coopHudLayer.InverseTransformPoint(minimap.TransformPoint(minimap.rect.min));
            y = Mathf.Max(y, coopHudLayer.rect.yMax - corner.y + 8f);
            x = Mathf.Max(x, corner.x - coopHudLayer.rect.xMin);
        }
        float total = 0f;
        void Measure(RectTransform card)
        {
            if (card != null && card.gameObject.activeInHierarchy) total += card.rect.height + 8f;
        }
        Measure(tracker);
        foreach (TeammateRow row in teammateRows) Measure(row.root);
        Measure(effectsPanel);
        float fit = Mathf.Min(HudRules.TouchSideHudScale(width, height), Mathf.Clamp01((height * 0.54f - y) / Mathf.Max(1f, total)));
        fit = Mathf.Max(0.25f, fit);
        void PlaceCard(RectTransform card)
        {
            if (card == null || !card.gameObject.activeInHierarchy) return;
            UITheme.Place(card, new Vector2(0f, 1f), new Vector2(x, -y), card.sizeDelta);
            card.localScale = new Vector3(fit, fit, 1f);
            y += (card.rect.height + 8f) * fit;
        }
        PlaceCard(tracker);
        foreach (TeammateRow row in teammateRows) PlaceCard(row.root);
        PlaceCard(effectsPanel);
    }

    private float CoopCardFit(RectTransform card)
    {
        float available = coopHudLayer.rect.width - 2f * UITheme.HudMargin;
        if (TouchControls.UsingTouch) available *= 0.48f;
        return Mathf.Clamp01(available / Mathf.Max(1f, card.sizeDelta.x));
    }

    private void LayoutCoopColumn()
    {
        float y = CoopColumnTop;
        RectTransform goal = scoreGoalBackdrop != null && scoreGoalBackdrop.gameObject.activeInHierarchy ? scoreGoalBackdrop.rectTransform
            : scoreGoal != null && scoreGoal.gameObject.activeInHierarchy ? scoreGoal.rectTransform : null;
        if (goal != null)
        {
            goal.GetWorldCorners(goalCorners);
            float bottom = coopHudLayer.rect.yMax - coopHudLayer.InverseTransformPoint(goalCorners[0]).y;
            y = Mathf.Max(y, bottom + UITheme.AnnounceRowGap);
        }
        bool any = false;
        bool introShowing = bossIntro != null && bossIntro.gameObject.activeSelf;
        // Cards shrink to fit narrow screens (bossIntro's own scale is set by UpdateBossIntro)
        float Fit(RectTransform card) => CoopCardFit(card);
        void StackCard(RectTransform card, float height, float x)
        {
            float fit = Fit(card);
            if (card != bossIntro && !Mathf.Approximately(card.localScale.x, fit)) card.localScale = new Vector3(fit, fit, 1f);
            card.anchoredPosition = new Vector2(x, -y);
            y += height * fit + UITheme.AnnounceRowGap;
            any = true;
        }
        if (introShowing) StackCard(bossIntro, BossIntroHeight, 0f);
        if (encounterStatus != null && encounterStatus.gameObject.activeSelf) StackCard(encounterStatus, encounterStatus.sizeDelta.y, 0f);
        if (bossBar.gameObject.activeSelf) StackCard(bossBar, BossPanelHeight, 0f);
        // The PA waits behind an encounter card rather than stacking a fourth card under it
        if (paBanner.gameObject.activeSelf && !introShowing) StackCard(paBanner, PaHeight, paJitter);
        coopColumnBottom = any ? y - UITheme.AnnounceRowGap : 0f;
        // A popup already showing moves down with the column (new ones are placed under it anyway)
        float clearance = CoopTopClearance;
        if (!Mathf.Approximately(clearance, placedCoopClearance))
        {
            placedCoopClearance = clearance;
            if (xpPopup != null && xpPopup.gameObject.activeSelf)
            {
                Vector2 position = new Vector2(0f, -FeedbackUI.CalloutBottom - FeedbackUI.TopInset);
                xpPopup.rectTransform.anchoredPosition = new Vector2(xpPopup.rectTransform.anchoredPosition.x, position.y - 10f);
                xpPlate.anchoredPosition = position;
            }
        }
    }

    // Numeric summaries do not need the render frame rate. World-space markers, input,
    // countdown audio and encounter transitions remain on their existing per-frame path.
    private float nextCoopSummaryRefresh;
    private void UpdateCoopHudPanels()
    {
        if (!IsCoop || Object == null || !Object.IsValid) return;
        if (coopHudLayer == null && !BuildCoopHud()) return;
        bool show = !matchEnded && replayView == null && State == GameState.Playing;
        if (coopHudLayer.gameObject.activeSelf != show) coopHudLayer.gameObject.SetActive(show);
        if (!show)
        {
            ClearFacilityPa();
            if (runJournal != null) runJournal.Close();
            ClosePingWheel();
            if (facilityDialog != null) facilityDialog.Close();
            if (reviveHum != null && reviveHum.isPlaying) reviveHum.Stop();
            if (bossIntro != null) bossIntro.gameObject.SetActive(false);
            if (encounterStatus != null) encounterStatus.gameObject.SetActive(false);
            encounterPresentationSeen = false;
            lastCountdownSecond = -1;
            nextCoopSummaryRefresh = 0f;
            return;
        }
        if (Time.unscaledTime >= nextCoopSummaryRefresh)
        {
            nextCoopSummaryRefresh = Time.unscaledTime + 0.1f;
            UpdateBossBar();
            UpdateInfectedFocus();
            latchedAllies.Clear();
            foreach (InfectedDrone enemy in InfectedDrone.All)
                if (enemy != null && enemy.Object != null && enemy.Object.IsValid && enemy.Latched && !enemy.IsDead)
                    latchedAllies.Add(enemy.LatchedTo);
            UpdateTeammates();
            UpdateActiveEffects();
        }
        UpdateEncounterPresentation();
        UpdateBossIntro();
        UpdateEncounterStatus();
        LayoutMobileCoopSidebar();
        UpdateReviveHum();
        UpdatePaBanner();
        LayoutCoopColumn();
    }

    // The HUD's weapon and health readouts, found once: markers keep off them
    private RectTransform hudAmmoRect, hudHealthRect;

    // Every frame from LateUpdate, after the camera's final pose (as the golden cap's markers), so the
    // markers stay put on what they mark instead of trailing a frame behind the view. Placement order
    // is marker priority: downed squadmates, pings, marked stragglers, the objective, the contract.
    private void UpdateCoopMarkers()
    {
        if (!IsCoop || coopHudLayer == null || !coopHudLayer.gameObject.activeInHierarchy || Object == null || !Object.IsValid) return;
        ClearMarkers(coopHudLayer);
        // The camera centre can differ from the safe-area centre on devices with a notch.
        RectTransformUtility.ScreenPointToLocalPointInRectangle(coopHudLayer,
            new Vector2(Screen.width * .5f, Screen.height * .5f), HudCanvasCamera(coopHudLayer), out Vector2 centre);
        centre -= coopHudLayer.rect.center;
        bool meter = focusTrack != null && focusTrack.gameObject.activeSelf;
        if (meter) focusTrack.rectTransform.anchoredPosition = centre + Vector2.up * 52f;
        aimExclusion[0] = new Rect(centre.x - 42f, centre.y - 32f, 84f, meter ? 90f : 64f);
        markerExclusions.Add(aimExclusion[0]);
        ExcludeFromMarkers(coopHudLayer, bossBar);
        ExcludeFromMarkers(coopHudLayer, encounterStatus);
        ExcludeFromMarkers(coopHudLayer, paBanner);
        ExcludeFromMarkers(coopHudLayer, questTracker != null ? questTracker.transform.parent as RectTransform : null);
        ExcludeFromMarkers(coopHudLayer, effectsPanel);
        ExcludeFromMarkers(coopHudLayer, coopPromptPanel);
        ExcludeFromMarkers(coopHudLayer, minimap);
        ExcludeFromMarkers(coopHudLayer, FeedbackUI.DownedPanel);
        if (Hud != null)
        {
            if (hudAmmoRect == null) hudAmmoRect = Hud.transform.Find("Ammo") as RectTransform;
            if (hudHealthRect == null) hudHealthRect = Hud.transform.Find("Health") as RectTransform;
            ExcludeFromMarkers(coopHudLayer, hudAmmoRect);
            ExcludeFromMarkers(coopHudLayer, hudHealthRect);
        }
        if (teammateRows != null)
            foreach (TeammateRow row in teammateRows) ExcludeFromMarkers(coopHudLayer, row.root);
        UpdateDownedMarkers();
        UpdateCoopPings();
        UpdateStragglerMarkers();
        UpdateFacilityNavigation();
        UpdateNearbyMarkers();
    }

    #region Facility map and optional objective guidance

    private readonly List<OfficeMapData.Zone> facilityZones = new List<OfficeMapData.Zone>();
    private readonly List<Image> facilityDoorMarks = new List<Image>();
    private readonly List<Text> facilityDoorLabels = new List<Text>();
    private readonly List<Image> facilityZoneMarks = new List<Image>();
    private readonly List<string> facilityRegionSectors = new List<string>();
    private readonly List<int> facilityRegionGates = new List<int>();
    private readonly List<HudRules.FacilityDeck> facilityRegionDecks = new List<HudRules.FacilityDeck>();
    private readonly List<FacilityMapMarker> facilityStaticMarks = new List<FacilityMapMarker>();
    private readonly Button[] facilityDeckButtons = new Button[3];
    private HudRules.FacilityDeck facilityDeck;
    private Text facilityDeckStatus;
    private class FacilityMapMarker
    {
        public Image image;
        public Vector3 position;
        public string sector;
    }
    private readonly List<Text> facilityZoneLabels = new List<Text>();
    private readonly List<Image> facilityEntranceMarks = new List<Image>();
    private readonly List<Image> facilityUtilityMarks = new List<Image>();
    private readonly List<Image> facilityContractMarks = new List<Image>();
    private readonly List<Image> facilityScanMarks = new List<Image>();
    private Image facilityContractTarget;
    private ObjectiveHudMarker facilityContractWaypoint;
    private readonly Image[] facilitySquadMarks = new Image[WaveRules.MaxSurvivors];
    private MenuDialog facilityDialog;
    private RectTransform facilityMapRect;
    private Bounds facilityBounds;
    private Text facilityMapStatus;
    private Image facilityObjectiveDot;
    private ObjectiveHudMarker facilityWaypoint;
    private int facilityWaypointKey = -1;
    private string facilityWaypointLabel;
    private float facilityNextRefresh;

    public bool CanOpenFacilityMap => IsCoop && Object != null && Object.IsValid && State == GameState.Playing
        && HasReactorPowerSystem && facilityZones.Count > 0;

    internal void SetFacilityZones(List<OfficeMapData.Zone> zones)
    {
        facilityZones.Clear();
        facilityZones.AddRange(zones);
        if (facilityZones.Count == 0) return;
        facilityBounds = facilityZones[0].bounds;
        foreach (var zone in facilityZones) facilityBounds.Encapsulate(zone.bounds);
    }

    private Vector2 FacilityPoint(Vector3 world)
    {
        Vector3 min = facilityBounds.min, size = facilityBounds.size;
        Vector2 area = facilityMapRect.sizeDelta;
        return new Vector2((Mathf.Clamp01((world.x - min.x) / Mathf.Max(1f, size.x)) - 0.5f) * area.x,
            (Mathf.Clamp01((world.z - min.z) / Mathf.Max(1f, size.z)) - 0.5f) * area.y);
    }

    private Image FacilityDot(string name, Color color, float size)
    {
        Image dot = UITheme.NewImage(name, facilityMapRect, color, size * 0.5f);
        UITheme.Place(dot.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.one * size);
        dot.raycastTarget = false;
        return dot;
    }

    private bool OnFacilityDeck(Vector3 position) => HudRules.DeckAt(position.y) == facilityDeck;

    private static string FacilitySectorName(string sector)
    {
        switch (sector)
        {
            case "landing": return "LANDING BAY";
            case "workshop": return "ENGINEERING";
            case "crew": return "CREW QUARTERS";
            case "hub": return "CENTRAL HUB";
            case "labs": return "RESEARCH LABS";
            case "cargo": return "CARGO YARD";
            default: return sector.ToUpperInvariant();
        }
    }

    private string FacilitySectorAt(Vector3 position)
    {
        foreach (var zone in facilityZones)
            if (zone.name == "tunnels" && position.y < -1.5f && zone.bounds.Contains(position)) return zone.name;
        foreach (var zone in facilityZones)
            if (zone.name != "tunnels" && zone.bounds.Contains(position)) return zone.name;
        return "";
    }

    private void AddFacilityRegion(RectTransform drawing, string sector, string title, Vector3 center,
        Vector3 dimensions, HudRules.FacilityDeck deck, int gate = 0)
    {
        Image region = UITheme.NewImage(title, drawing, UITheme.HudTrack, 3f);
        Vector2 size = new Vector2(Mathf.Max(8f, dimensions.x / Mathf.Max(1f, facilityBounds.size.x) * drawing.sizeDelta.x - 2f),
            Mathf.Max(8f, dimensions.z / Mathf.Max(1f, facilityBounds.size.z) * drawing.sizeDelta.y - 2f));
        UITheme.Place(region.rectTransform, new Vector2(0.5f, 0.5f), FacilityPoint(center), size);
        region.raycastTarget = false;
        Text name = UITheme.CreateHudLabel(region.rectTransform, "Area", title, 12, UITheme.HudText, TextAnchor.MiddleCenter);
        name.resizeTextForBestFit = true; name.resizeTextMinSize = 8; name.resizeTextMaxSize = 12;
        UITheme.Stretch(name.rectTransform); name.raycastTarget = false;
        facilityZoneMarks.Add(region); facilityZoneLabels.Add(name);
        facilityRegionSectors.Add(sector); facilityRegionDecks.Add(deck); facilityRegionGates.Add(gate);
    }

    private void AddFacilityStaticMark(string title, string glyph, Color color, Vector3 position)
    {
        Image dot = FacilityDot(title, color, 15f);
        dot.rectTransform.anchoredPosition = FacilityPoint(position);
        AddFacilityGlyph(dot, glyph);
        facilityStaticMarks.Add(new FacilityMapMarker { image = dot, position = position, sector = FacilitySectorAt(position) });
    }

    // A letter on a map dot, so its meaning doesn't rest on colour alone
    private static void AddFacilityGlyph(Image dot, string glyph)
    {
        Text label = UITheme.CreateHudLabel(dot.rectTransform, "Symbol", glyph, 9, Color.black, TextAnchor.MiddleCenter);
        UITheme.Stretch(label.rectTransform); label.raycastTarget = false;
    }

    private void SelectFacilityDeck(HudRules.FacilityDeck deck)
    {
        facilityDeck = deck;
        RefreshFacilityMap();
    }

    public void OpenFacilityMap()
    {
        if (!CanOpenFacilityMap || facilityDialog != null || MenuDialog.IsOpen) return;
        facilityDialog = MenuDialog.Open("CONTAINMENT 09", "TACTICAL NETWORK  /  OBJECTIVE TRACKING ACTIVE  /  SELECT ELEVATION", "CLOSE",
            UITheme.ButtonStyle.Primary, () => { }, null, null, 850f);
        facilityDeck = Player.Local != null ? HudRules.DeckAt(Player.Local.transform.position.y) : HudRules.FacilityDeck.Ground;
        RectTransform deckTabs = UITheme.NewRect("Elevation selector", facilityDialog.Content);
        UITheme.Columns(deckTabs.gameObject, UITheme.Space3);
        UITheme.Size(deckTabs, 42f);
        for (int i = 0; i < facilityDeckButtons.Length; i++)
        {
            var deck = (HudRules.FacilityDeck)i;
            facilityDeckButtons[i] = UITheme.NewButton(deckTabs, HudRules.DeckName(deck), UITheme.ButtonStyle.Secondary,
                () => SelectFacilityDeck(deck), UITheme.MenuBodySize, 42f);
        }
        facilityDeckStatus = UITheme.NewLabel(facilityDialog.Content, "", 15, UITheme.MutedText, TextAnchor.MiddleCenter, 22f);
        facilityMapRect = UITheme.NewImage("Facility map", facilityDialog.Content, UITheme.HudSurface, 6f).rectTransform;
        UITheme.Size(facilityMapRect, 320f);
        // A centered drawing surface of known aspect and dimensions, independent of layout rebuild timing.
        RectTransform drawing = UITheme.NewRect("Facility drawing", facilityMapRect);
        float ratio = facilityBounds.size.x / Mathf.Max(1f, facilityBounds.size.z);
        float height = Mathf.Min(300f, 730f / Mathf.Max(0.1f, ratio));
        UITheme.Place(drawing, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(height * ratio, height));
        facilityMapRect = drawing;
        facilityZoneMarks.Clear(); facilityZoneLabels.Clear(); facilityDoorMarks.Clear(); facilityDoorLabels.Clear(); facilityEntranceMarks.Clear();
        facilityRegionSectors.Clear(); facilityRegionDecks.Clear(); facilityRegionGates.Clear(); facilityStaticMarks.Clear();
        // Ground plan uses authored atmosphere bounds; upper/lower walkable footprints are from facility.py.
        foreach (var zone in facilityZones)
        {
            Vector3 size = zone.bounds.size;
            if (zone.name == "tunnels")
            {
                int gate = zone.bounds.center.x < 0f ? 10 : 11;
                AddFacilityRegion(drawing, "tunnels", "", zone.bounds.center, size, HudRules.FacilityDeck.Lower, gate);
                continue;
            }
            string title = size.x >= 12f && size.z >= 12f ? FacilitySectorName(zone.name) : "";
            if (zone.name == "vault" && title != "") title = "VAULT / RIM";
            AddFacilityRegion(drawing, zone.name, title, zone.bounds.center, size, HudRules.FacilityDeck.Ground);
        }
        AddFacilityRegion(drawing, "reactor", "COOLANT PIT", new Vector3(44f, -4f, -2f), new Vector3(17f, 0f, 17f), HudRules.FacilityDeck.Lower);
        AddFacilityRegion(drawing, "vault", "VAULT ARENA", new Vector3(0f, -4f, 45f), new Vector3(24f, 0f, 24f), HudRules.FacilityDeck.Lower);
        AddFacilityRegion(drawing, "hub", "SOUTH BALCONY", new Vector3(0f, 5f, -29f), new Vector3(35f, 0f, 5f), HudRules.FacilityDeck.Upper);
        AddFacilityRegion(drawing, "hub", "NORTH BALCONY", new Vector3(0f, 5f, -7f), new Vector3(35f, 0f, 5f), HudRules.FacilityDeck.Upper);
        AddFacilityRegion(drawing, "biodome", "WALKWAY", new Vector3(-51.5f, 2.5f, 44.25f), new Vector3(11f, 0f, 4.5f), HudRules.FacilityDeck.Upper);
        foreach (var door in coopDoors)
        {
            Image dot = FacilityDot("Door", UITheme.Warning, 9f);
            dot.rectTransform.anchoredPosition = FacilityPoint(door.bounds.center);
            facilityDoorMarks.Add(dot);
            Text cost = UITheme.CreateHudLabel(drawing, "Door cost", "", 10, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.Place(cost.rectTransform, new Vector2(0.5f, 0.5f), dot.rectTransform.anchoredPosition + Vector2.up * 10f, new Vector2(48f, 16f));
            cost.raycastTarget = false; facilityDoorLabels.Add(cost);
        }
        string[] modGlyphs = { "SH", "QC", "RE", "OD", "CA", "AF", "OC" };
        foreach (var station in coopStations)
        {
            if (!StationRules.IsValid((int)station.kind)) continue;
            AddFacilityStaticMark(StationRules.Definition(station.kind).Name, modGlyphs[(int)station.kind],
                UpgradeColor, station.position);
        }
        foreach (Vector3 workshop in coopWorkshops)
            AddFacilityStaticMark("Workshop", "W", UpgradeColor, workshop);
        if (coopAmmoStation.HasValue) AddFacilityStaticMark("Energy refill", "E", new Color(0.55f, 0.9f, 1f), coopAmmoStation.Value);
        if (coopPowerConsole.HasValue) AddFacilityStaticMark("Reactor console", "P", UITheme.Warning, coopPowerConsole.Value);
        foreach (Vector3 cooling in coopCoolingTerminals) AddFacilityStaticMark("Coolant terminal", "C", UITheme.Warning, cooling);
        for (int i = 0; i < coopInfectedSpawns.Count && i < CoopRules.MaxBreachEntrances; i++)
        {
            Image dot = FacilityDot("Entrance", UITheme.Danger, 5f);
            dot.rectTransform.anchoredPosition = FacilityPoint(coopInfectedSpawns[i].point.position);
            facilityEntranceMarks.Add(dot);
        }
        facilityUtilityMarks.Clear(); facilityContractMarks.Clear(); facilityScanMarks.Clear();
        foreach (var utility in facilityUtilities)
        {
            Image dot = FacilityDot("Facility utility", OptionalColor, 12f);
            AddFacilityGlyph(dot, "U");
            dot.rectTransform.anchoredPosition = FacilityPoint(utility.position); facilityUtilityMarks.Add(dot);
        }
        foreach (var contract in facilityContracts)
        {
            Image dot = FacilityDot("Optional contract", UITheme.Warning, 9f);
            dot.rectTransform.anchoredPosition = FacilityPoint(contract.position); facilityContractMarks.Add(dot);
        }
        for (int i = 0; i < 20; i++) facilityScanMarks.Add(FacilityDot("Detected infected", UITheme.Danger, 5f));
        facilityContractTarget = FacilityDot("Active contract", OptionalColor, 13f);
        AddFacilityGlyph(facilityContractTarget, "+");
        for (int i = 0; i < facilitySquadMarks.Length; i++) facilitySquadMarks[i] = FacilityDot("Squad", UITheme.HudAccent, 10f);
        facilityObjectiveDot = FacilityDot("Objective", UITheme.Warning, 14f);
        facilityMapStatus = UITheme.NewLabel(facilityDialog.Content, "", UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.MiddleCenter, 46f);
        facilityMapStatus.horizontalOverflow = HorizontalWrapMode.Wrap;
        UITheme.NewLabel(facilityDialog.Content, "TEAL: OPEN  ·  AMBER: LOCK / QUEST  ·  VIOLET: UPGRADES  ·  WHITE: YOU  ·  RED: SEALED / DANGER", 13, UITheme.MutedText, TextAnchor.MiddleCenter, 20f);
        UITheme.NewLabel(facilityDialog.Content, "W WORKSHOP: UPGRADES + MODIFICATIONS  ·  OC OVERCHARGER  ·  E ENERGY  ·  P POWER  ·  C COOLANT  ·  U UTILITY", 13, UITheme.MutedText, TextAnchor.MiddleCenter, 20f);
        RefreshFacilityMap();
    }

    // Always-on primary mission guidance, derived locally from replicated quest state.
    // Sector graph follows the authored Containment doors; prefer already-open routes.
    private static readonly string[] GuidanceSectors = HudRules.FacilitySectors;
    private static readonly int[,] GuidanceEdges = HudRules.FacilityRoutes;
    private readonly int[] guidanceCosts = new int[10], guidancePrevious = new int[10], guidanceGate = new int[10];
    private readonly bool[] guidanceVisited = new bool[10];

    private bool TryFacilityGuidance(Vector3 from, out Vector3 target, out string label, out bool passage)
    {
        passage = false;
        if (!TryFacilityObjective(from, out target, out label)) return false;
        int start = System.Array.IndexOf(GuidanceSectors, FacilitySectorAt(from));
        int end = System.Array.IndexOf(GuidanceSectors, FacilitySectorAt(target));
        if (start < 0 || end < 0 || start == end) return true;
        for (int i = 0; i < GuidanceSectors.Length; i++)
        { guidanceCosts[i] = int.MaxValue; guidancePrevious[i] = -1; guidanceVisited[i] = false; }
        guidanceCosts[start] = 0;
        for (int iteration = 0; iteration < GuidanceSectors.Length; iteration++)
        {
            int current = -1;
            for (int i = 0; i < GuidanceSectors.Length; i++)
                if (!guidanceVisited[i] && guidanceCosts[i] != int.MaxValue && (current < 0 || guidanceCosts[i] < guidanceCosts[current])) current = i;
            if (current < 0 || current == end) break;
            guidanceVisited[current] = true;
            for (int i = 0; i < GuidanceEdges.GetLength(0); i++)
            {
                int a = GuidanceEdges[i,0], b = GuidanceEdges[i,1], gate = GuidanceEdges[i,2];
                int next = a == current ? b : b == current ? a : -1;
                if (next < 0 || guidanceVisited[next]) continue;
                bool open = CoopRules.IsDoorOpen(OpenDoors, gate);
                if (!open && ((!PowerRestored && (gate == 6 || gate == 7 || gate == 10 || gate == 11 || gate == 12)) || (gate == 9 && !VaultUnsealed))) continue;
                int cost = guidanceCosts[current] + (open ? 1 : 20);
                if (cost >= guidanceCosts[next]) continue;
                guidanceCosts[next] = cost; guidancePrevious[next] = current; guidanceGate[next] = gate;
            }
        }
        if (guidancePrevious[end] < 0) return true;
        // Follow open thresholds as well as locked gates. Advance past the threshold
        // before the sector changes, so the marker never sits under the player's feet.
        int nextSector = end;
        while (guidancePrevious[nextSector] != start) nextSector = guidancePrevious[nextSector];
        int gateId = guidanceGate[nextSector];
        bool opened = CoopRules.IsDoorOpen(OpenDoors, gateId);
        CoopMapDoor nearest = null;
        float distance = float.MaxValue;
        foreach (var door in coopDoors)
        {
            if (door.id != gateId || !door.ForSale) continue;
            // The two Hub entrances share an unlock, but lead to different branches.
            if (gateId == 3 && start == 3 && (door.bounds.center.x < 0f) != (nextSector == 1)) continue;
            float d = door.bounds.SqrDistance(from);
            if (d >= distance) continue;
            distance = d; nearest = door;
        }
        if (nearest != null && (!opened || distance > 9f))
        {
            target = new Vector3(nearest.bounds.center.x, nearest.bounds.min.y, nearest.bounds.center.z);
            passage = opened;
            label = opened ? FacilitySectorName(GuidanceSectors[nextSector])
                : $"OPEN {nearest.name} / {Mathf.Max(0, nearest.cost - DoorContribution(nearest))} SCRAP";
        }
        return true;
    }

    // Squad pings share the actual destination. Only personal guidance substitutes route gates.
    private bool TryFacilityObjective(Vector3 from, out Vector3 target, out string label)
    {
        if (ExtractionStarted && OutbreakPhase == CoopPhase.WaveActive)
        {
            target = ExtractionTarget;
            label = ExtractionLabel;
            return true;
        }
        target = default; label = "";
        if (!HasQuest) return false;
        int progress = OperationProgress;
        OperationEncounter encounter = OutbreakPhase == CoopPhase.WaveActive ? ActiveEncounter : OperationEncounter.None;
        if (OperationRules.IsDeviceStage(encounter) && TryTrippedConduit(out target)) { label = $"RESTART CONDUIT {(char)('A' + ConduitTripped - 1)}"; return true; }
        if (!OperationRules.Done(progress, OperationEncounter.Reactor))
        {
            if (ReactorFault > 0 && ReactorFault <= coopCoolingTerminals.Count)
            { target = coopCoolingTerminals[ReactorFault - 1]; label = "RESTART COOLANT"; return true; }
            for (int i = 0; i < coopCoolingTerminals.Count; i++)
                if ((CoolingTerminalsActivated & (1 << i)) == 0) { target = coopCoolingTerminals[i]; label = "COOLANT TERMINAL"; return true; }
            if (coopPowerConsole.HasValue) { target = coopPowerConsole.Value; label = "REACTOR CONSOLE"; return true; }
            return false;
        }
        if (!OperationRules.Done(progress, OperationEncounter.CrewLog) || !OperationRules.Done(progress, OperationEncounter.TunnelLog))
        {
            if (encounter == OperationEncounter.CrewLog || encounter == OperationEncounter.TunnelLog)
            { OperationObjective(encounter, out target); label = "RESEARCH LOG"; return true; }
            int logs = (OperationRules.Done(progress, OperationEncounter.CrewLog) ? 1 : 0) | (OperationRules.Done(progress, OperationEncounter.TunnelLog) ? 2 : 0);
            return NearestFacilityQuestPoint(questLogPoints, logs, from, "RESEARCH LOG", out target, out label);
        }
        if (!OperationRules.Done(progress, OperationEncounter.Warden)) return false;
        if (!OperationRules.DeviceDone(progress)) { target = questPoints[questDevicePoint].position; label = "CONTAINMENT DEVICE"; return true; }
        if (!OperationRules.Done(progress, OperationEncounter.Overseer)) return false;
        if (!QuestDecoded) { target = questPoints[questDecoderPoint].position; label = "OBSERVATORY RECEIVER"; return true; }
        if (!QuestComplete) { target = coopArena.Value; label = "CONTAINMENT VAULT"; return true; }
        target = questPoints[questExtractionPoint].position; label = "EXTRACTION SHUTTLE"; return true;
    }

    private bool NearestFacilityQuestPoint(List<int> points, int mask, Vector3 from, string name, out Vector3 target, out string label)
    {
        target = default; label = name;
        float best = float.MaxValue;
        for (int i = 0; i < points.Count; i++)
        {
            if ((mask & (1 << i)) != 0) continue;
            Vector3 position = questPoints[points[i]].position;
            float distance = (position - from).sqrMagnitude;
            if (distance >= best) continue;
            best = distance; target = position;
        }
        return best < float.MaxValue;
    }

    private void RefreshFacilityMap()
    {
        if (facilityDialog == null || facilityMapRect == null) return;
        for (int i = 0; i < facilityDeckButtons.Length; i++)
            facilityDeckButtons[i].interactable = i != (int)facilityDeck;
        for (int i = 0; i < facilityZoneMarks.Count; i++)
        {
            bool visible = facilityRegionDecks[i] == facilityDeck;
            facilityZoneMarks[i].gameObject.SetActive(visible);
            if (!visible) continue;
            bool open = facilityRegionGates[i] != 0 ? CoopRules.IsDoorOpen(OpenDoors, facilityRegionGates[i])
                : HudRules.FacilitySectorUnlocked(facilityRegionSectors[i], OpenDoors);
            facilityZoneMarks[i].color = open ? new Color(0.13f, 0.32f, 0.34f, 0.95f) : new Color(0.15f, 0.17f, 0.22f, 0.9f);
            facilityZoneLabels[i].color = open ? UITheme.HudText : UITheme.HudMuted;
        }
        foreach (var mark in facilityStaticMarks)
        {
            mark.image.gameObject.SetActive(OnFacilityDeck(mark.position));
            Color c = mark.image.color;
            c.a = HudRules.FacilitySectorUnlocked(mark.sector, OpenDoors) ? 1f : 0.45f;
            mark.image.color = c;
        }
        for (int i = 0; i < facilityDoorMarks.Count; i++)
        {
            var door = coopDoors[i];
            bool visible = OnFacilityDeck(new Vector3(door.bounds.center.x, door.bounds.min.y, door.bounds.center.z));
            facilityDoorMarks[i].gameObject.SetActive(visible);
            facilityDoorLabels[i].gameObject.SetActive(visible);
            bool open = CoopRules.IsDoorOpen(OpenDoors, door.id);
            bool sealedGate = !open && (door.effect == CoopMapDoor.PoweredEffect && !PowerRestored || door.effect == CoopMapDoor.VaultEffect && !VaultUnsealed);
            facilityDoorMarks[i].color = open ? UITheme.HudAccent : sealedGate ? UITheme.Danger : UITheme.Warning;
            facilityDoorLabels[i].text = open || !door.ForSale ? "" : sealedGate ? (door.effect == CoopMapDoor.VaultEffect ? "SEALED" : "PWR") : Mathf.Max(0, door.cost - DoorContribution(door)).ToString();
        }
        for (int i = 0; i < facilityEntranceMarks.Count; i++)
        {
            var entry = coopInfectedSpawns[i];
            facilityEntranceMarks[i].gameObject.SetActive(OnFacilityDeck(entry.point.position - Vector3.up * 1.2f) && CoopRules.IsDoorOpen(OpenDoors, entry.door));
            facilityEntranceMarks[i].color = BarricadeIntegrity[i] > 0 ? UITheme.HudAccent : UITheme.Danger;
        }
        for (int i = 0; i < facilityUtilityMarks.Count; i++)
        {
            facilityUtilityMarks[i].gameObject.SetActive(OnFacilityDeck(facilityUtilities[i].position) && FacilityAccessible(facilityUtilities[i].door));
            facilityUtilityMarks[i].color = FacilityActive[i] > 0 ? Color.white : OptionalColor;
        }
        for (int i = 0; i < facilityContractMarks.Count; i++)
            facilityContractMarks[i].gameObject.SetActive(OnFacilityDeck(facilityContracts[i].position) && (FacilityContractsDone & (1 << i)) == 0 && FacilityAccessible(facilityContracts[i].door));
        int detected = 0;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (detected >= facilityScanMarks.Count || enemy == null || enemy.IsDead || !OnFacilityDeck(enemy.transform.position) || !FacilityScannerDetects(enemy.transform.position)) continue;
            Image mark = facilityScanMarks[detected++]; mark.gameObject.SetActive(true); mark.rectTransform.anchoredPosition = FacilityPoint(enemy.transform.position);
        }
        for (int i = detected; i < facilityScanMarks.Count; i++) facilityScanMarks[i].gameObject.SetActive(false);
        bool contractTarget = TryFacilityContractObjective(out Vector3 contractPosition);
        facilityContractTarget.gameObject.SetActive(contractTarget && OnFacilityDeck(contractPosition));
        if (contractTarget) facilityContractTarget.rectTransform.anchoredPosition = FacilityPoint(contractPosition);
        int used = 0;
        foreach (Player player in Player.All)
        {
            if (used >= facilitySquadMarks.Length || player == null || player.IsDead || !OnFacilityDeck(player.transform.position)) continue;
            Image dot = facilitySquadMarks[used++];
            dot.gameObject.SetActive(true);
            dot.color = player.IsDowned ? UITheme.Danger : player == Player.Local ? Color.white : UITheme.HudAccent;
            dot.rectTransform.anchoredPosition = FacilityPoint(player.transform.position);
        }
        for (int i = used; i < facilitySquadMarks.Length; i++) facilitySquadMarks[i].gameObject.SetActive(false);
        Vector3 from = Player.Local != null ? Player.Local.transform.position : facilityBounds.center;
        bool objective = TryFacilityGuidance(from, out Vector3 target, out string label, out _);
        facilityObjectiveDot.gameObject.SetActive(objective && OnFacilityDeck(target));
        if (objective) facilityObjectiveDot.rectTransform.anchoredPosition = FacilityPoint(target);
        string sector = FacilitySectorAt(from);
        facilityDeckStatus.text = HudRules.DeckName(facilityDeck) + " DECK  /  YOU: " + HudRules.DeckName(HudRules.DeckAt(from.y))
            + (sector == "" ? "" : "  ·  " + FacilitySectorName(sector));
        string destination = string.IsNullOrEmpty(label) ? "FOLLOW MISSION TRACKER" : label + (objective ? " / " + HudRules.DeckName(HudRules.DeckAt(target.y)) : "");
        facilityMapStatus.text = (PowerRestored ? "POWER ONLINE" : "EMERGENCY POWER")
            + (IsOperation ? $"  ·  OBJECTIVES {OutbreakWave}/{OperationRules.ObjectiveCount}" : "  ·  WAVE " + OutbreakWave)
            + $"  ·  FUND {FacilityFund}  ·  SCRAP {LocalScrap}\n" + destination;
    }

    private Renderer extractionZone;

    private void UpdateExtractionZone()
    {
        if (!ExtractionStarted || !CoopCombatActive || CoopMigrationPaused)
        {
            if (extractionZone != null) extractionZone.enabled = false;
            return;
        }
        if (extractionZone == null) extractionZone = InfectedFx.CreateMarking(transform, "Extraction zone");
        if (extractionZone == null) return;
        Color color = ExtractionBoarding ? UITheme.HudAccent : UITheme.Warning;
        InfectedFx.Place(extractionZone, ExtractionTarget + Vector3.up * 0.06f, QuestRules.ExtractionRadius,
            color * 1.6f, InfectedFx.Target, ExtractionFraction, 0.8f);
    }

    // Downed, the objective is out of reach: its markers make way for the bleed-out countdown
    private static bool LocalDowned => Player.Local != null && Player.Local.IsDowned;

    // Until Touchdown is cleared there is nowhere to go: no waypoint to a door nobody can pay for yet
    private bool BeforeTouchdown => IsOperation && !OperationRules.Done(OperationProgress, OperationEncounter.Touchdown);

    private void UpdateFacilityNavigation()
    {
        if (facilityDialog != null && Time.unscaledTime >= facilityNextRefresh)
        {
            facilityNextRefresh = Time.unscaledTime + 0.25f;
            RefreshFacilityMap();
        }
        Camera cam = CoopViewCamera();
        Vector3 target = default; string label = "";
        bool passage = false;
        bool show = !LocalDowned && !BeforeTouchdown && (HasQuest || ExtractionStarted) && State == GameState.Playing && cam != null && TryFacilityGuidance(cam.transform.position, out target, out label, out passage);
        facilityWaypointShown = show;
        facilityWaypointTarget = target;
        if (!show)
        {
            HideMarker(facilityWaypoint);
            UpdateFacilityContractWaypoint(cam);
            return;
        }
        if (facilityWaypoint == null)
        {
            facilityWaypoint = NewObjectiveHudMarker("Objective waypoint", coopMarkerLayer);
            facilityWaypoint.Icon.sprite = UITheme.OutbreakMarkerIcon(UITheme.MarkerIcon.Waypoint);
            facilityWaypoint.Accent.color = facilityWaypoint.Icon.color = facilityWaypoint.Arrow.color = UITheme.Warning;
            facilityWaypoint.Fill.transform.parent.gameObject.SetActive(false);
        }
        if (!facilityWaypoint.Root.gameObject.activeSelf) facilityWaypoint.Root.gameObject.SetActive(true);
        Vector3 at = target + Vector3.up;
        float distance = Vector3.Distance(cam.transform.position, target);
        if (ExtractionStarted && facilityWaypointLabel != label) facilityWaypoint.Positioned = false;
        Color routeColor = passage ? UITheme.HudAccent : UITheme.Warning;
        if (facilityWaypoint.Icon.color != routeColor)
            facilityWaypoint.Accent.color = facilityWaypoint.Icon.color = facilityWaypoint.Arrow.color = routeColor;
        PrepareMarker(facilityWaypoint, cam, at, distance, passage ? 36f : 0f);
        int metres = Mathf.Min(9999, Mathf.RoundToInt(distance));
        int deck = CapObjectiveRules.DeckDirection(target.y - cam.transform.position.y + .6f);
        int key = (metres * 4 + deck + 1) * 2 + (facilityWaypoint.Compact ? 1 : 0);
        key = key * 2 + (passage ? 1 : 0);
        if (key != facilityWaypointKey || label != facilityWaypointLabel)
        {
            facilityWaypointKey = key;
            facilityWaypointLabel = label;
            string distanceText = (deck > 0 ? "\u2191 " : deck < 0 ? "\u2193 " : "") + metres + "m";
            SetMarkerText(facilityWaypoint, string.IsNullOrEmpty(label) ? "OBJECTIVE" : label, facilityWaypoint.Compact ? distanceText : (passage ? "GO THROUGH · " : "OBJECTIVE · ") + distanceText);
        }
        PlaceMarker(coopHudLayer, facilityWaypoint, cam, at);
        // The optional contract is placed after the main objective, so it is the one that steps aside
        UpdateFacilityContractWaypoint(cam);
    }

    private static readonly Color OptionalColor = UITheme.Success;
    private int contractShownKey = -1;
    private float nextContractStatusRefresh;

    private void UpdateFacilityContractWaypoint(Camera cam)
    {
        bool active = TryFacilityContractObjective(out Vector3 target) && cam != null && !LocalDowned;
        if (!active) { contractShownKey = -1; HideMarker(facilityContractWaypoint); return; }
        if (facilityContractWaypoint == null)
        {
            facilityContractWaypoint = NewObjectiveHudMarker("Optional contract waypoint", coopMarkerLayer);
            facilityContractWaypoint.Icon.sprite = UITheme.OutbreakMarkerIcon(UITheme.MarkerIcon.Contract);
            facilityContractWaypoint.Accent.color = facilityContractWaypoint.Icon.color = facilityContractWaypoint.Arrow.color = OptionalColor;
            facilityContractWaypoint.Fill.transform.parent.gameObject.SetActive(false);
            contractShownKey = -1;
        }
        if (!facilityContractWaypoint.Root.gameObject.activeSelf) facilityContractWaypoint.Root.gameObject.SetActive(true);
        Vector3 at = target + Vector3.up;
        float distance = Vector3.Distance(cam.transform.position, target);
        // A live contract needs both lines even at the edge. Use a short progress line
        // instead of the generic distance-only compact layout.
        int metres = Mathf.Min(9999, Mathf.RoundToInt(distance));
        int key = FacilityContractActive * 10000 + metres;
        if (key != contractShownKey || Time.unscaledTime >= nextContractStatusRefresh)
        {
            contractShownKey = key;
            nextContractStatusRefresh = Time.unscaledTime + 0.25f;
            int seconds = ContractSecondsLeft;
            SetMarkerText(facilityContractWaypoint, ContractProgressLabel(true), $"{seconds}s LEFT  ·  {metres}m");
            facilityContractWaypoint.Detail.color = seconds <= 5 ? UITheme.Danger : UITheme.HudMuted;
        }
        PlaceMarker(coopHudLayer, facilityContractWaypoint, cam, at);
    }

    #endregion

    #region Nearby markers

    // Short-range markers for what a survivor can use around them: scrap doors still for sale, Workshop
    // terminals, modification stations, the facility's tactical consoles and the energy refill, each with
    // its price or state. Only the nearest few within NearbyRange on the survivor's own deck, and only
    // while on screen (no edge arrows, so they never pile up round the edges); a full card only up close.
    // Hand off to each interaction prompt at the same range it uses.
    private const int NearbyMarkerCount = 3;
    private const float NearbyRange = 20f, NearbyFullDistance = 9f, NearbyDeckHeight = 4f;
    private enum NearbyKind : byte { None, Door, Workshop, Station, Console, Energy, Contract }
    private struct NearbyTarget
    {
        public NearbyKind kind;
        public int index;
        public Vector3 position;
        public float distance;
    }
    private sealed class NearbyMarker
    {
        public ObjectiveHudMarker card;
        public NearbyKind kind;
        public int index = -1;
        public string title, status;
        public int shownKey = int.MinValue;
    }
    private NearbyMarker[] nearbyMarkers;
    private readonly NearbyTarget[] nearbyTargets = new NearbyTarget[NearbyMarkerCount];
    private int nearbyTargetCount;
    private float nextNearbyRefresh;
    private Vector3 facilityWaypointTarget;
    private bool facilityWaypointShown;

    private void UpdateNearbyMarkers()
    {
        Player me = Player.Local;
        Camera cam = CoopViewCamera();
        bool able = cam != null && me != null && !me.IsDead && !me.IsDowned && State == GameState.Playing && !CoopMigrationPaused;
        if (nearbyMarkers == null)
        {
            if (!able) return;
            nearbyMarkers = new NearbyMarker[NearbyMarkerCount];
            for (int i = 0; i < nearbyMarkers.Length; i++)
            {
                nearbyMarkers[i] = new NearbyMarker { card = NewObjectiveHudMarker("Nearby marker " + i, coopMarkerLayer) };
                nearbyMarkers[i].card.Fill.transform.parent.gameObject.SetActive(false);
                nearbyMarkers[i].card.Root.gameObject.SetActive(false);
            }
        }
        if (!able || TouchFacilityCombat || (HasQuest && (coopPromptText != null || MenuDialog.IsOpen || Pause.paused)))
        {
            nearbyTargetCount = 0;
            nextNearbyRefresh = 0f;
        }
        else if (Time.unscaledTime >= nextNearbyRefresh)
        {
            // Which ones, and their prices and states, only need a few refreshes a second
            nextNearbyRefresh = Time.unscaledTime + 0.2f;
            ChooseNearbyTargets(me.transform.position, cam);
            for (int i = 0; i < nearbyTargetCount; i++) DescribeNearby(nearbyMarkers[i], nearbyTargets[i]);
        }
        for (int i = 0; i < nearbyMarkers.Length; i++)
        {
            NearbyMarker marker = nearbyMarkers[i];
            if (i >= nearbyTargetCount) { HideMarker(marker.card); continue; }
            ObjectiveHudMarker card = marker.card;
            Vector3 at = nearbyTargets[i].position + Vector3.up * 1.2f;
            float distance = Vector3.Distance(me.transform.position, nearbyTargets[i].position);
            if (HasQuest)
            {
                Vector3 view = cam.WorldToViewportPoint(at);
                if (view.z <= 0f || Mathf.Abs(view.x - .5f) > .28f || Mathf.Abs(view.y - .5f) > .32f)
                {
                    HideMarker(card);
                    continue;
                }
                // Keep the label above the machine and out of the sightline.
                at += cam.transform.up * Mathf.Max(.45f, view.z * .12f);
            }
            PrepareMarker(card, cam, at, distance, HasQuest ? 6f : NearbyFullDistance);
            int metres = Mathf.Min(9999, Mathf.RoundToInt(distance));
            int key = (marker.status.GetHashCode() * 31 + metres) * 2 + (card.Compact ? 1 : 0);
            if (key != marker.shownKey)
            {
                marker.shownKey = key;
                SetMarkerText(card, marker.title, card.Compact ? metres + "m" : marker.status + " \u00B7 " + metres + "m");
            }
            PlaceMarker(coopHudLayer, card, cam, at, false);
        }
    }

    private bool WithinInteractionReach(NearbyKind kind, int index, Vector3 from, Vector3 position)
    {
        switch (kind)
        {
            case NearbyKind.Door: return NearDoor(coopDoors[index], from, TouchReachBonus);
            case NearbyKind.Workshop: return NearObjective(from, position, CoopRules.WorkshopReach + TouchReachBonus);
            case NearbyKind.Station: return NearObjective(from, position, StationRules.StationReach);
            case NearbyKind.Console:
            case NearbyKind.Contract: return NearObjective(from, position, FacilityRules.Reach);
            case NearbyKind.Energy: return NearObjective(from, position, CoolingTerminalReach + TouchReachBonus);
            default: return false;
        }
    }

    private void ChooseNearbyTargets(Vector3 from, Camera cam)
    {
        nearbyTargetCount = 0;
        // In Containment only identify what the player is looking at. The objective,
        // active contract and rescue markers are independent of this optional hint.
        int limit = HasQuest ? 1 : TouchControls.UsingTouch ? 2 : NearbyMarkerCount;
        float bestFocus = float.MaxValue;
        void Consider(NearbyKind kind, int index, Vector3 position)
        {
            if (Mathf.Abs(position.y - from.y) > NearbyDeckHeight) return;
            float distance = Vector3.Distance(from, position);
            if (distance > NearbyRange || WithinInteractionReach(kind, index, from, position)) return;
            if (facilityWaypointShown && (position - facilityWaypointTarget).sqrMagnitude < 4f) return;
            if (HasQuest)
            {
                if (distance > 10f) return;
                Vector3 view = cam.WorldToViewportPoint(position + Vector3.up * 1.2f);
                if (view.z <= 0f || Mathf.Abs(view.x - .5f) > .22f || Mathf.Abs(view.y - .5f) > .26f) return;
                float score = new Vector2((view.x - .5f) * cam.aspect, view.y - .5f).sqrMagnitude + distance * .004f;
                if (nearbyMarkers[0].kind == kind && nearbyMarkers[0].index == index) score -= .012f;
                if (score >= bestFocus) return;
                Vector3 eye = cam.transform.position;
                Vector3 target = position + Vector3.up * 1.2f;
                // Stop short of the door or cabinet's own surface.
                if (Physics.Linecast(eye, Vector3.MoveTowards(target, eye, .65f), Player.WorldMask, QueryTriggerInteraction.Ignore)) return;
                bestFocus = score;
            }
            // Insertion into the nearest few, nearest first
            int at = nearbyTargetCount;
            if (HasQuest) at = 0;
            else while (at > 0 && nearbyTargets[at - 1].distance > distance) at--;
            if (at >= limit) return;
            for (int i = Mathf.Min(nearbyTargetCount, limit - 1); i > at; i--) nearbyTargets[i] = nearbyTargets[i - 1];
            nearbyTargets[at] = new NearbyTarget { kind = kind, index = index, position = position, distance = distance };
            nearbyTargetCount = Mathf.Min(nearbyTargetCount + 1, limit);
        }
        for (int i = 0; i < coopDoors.Count; i++)
        {
            CoopMapDoor door = coopDoors[i];
            if (door.ForSale && door.effect != CoopMapDoor.VaultEffect && !CoopRules.IsDoorOpen(OpenDoors, door.id))
                Consider(NearbyKind.Door, i, door.bounds.center - Vector3.up * (door.bounds.extents.y - 1f));
        }
        for (int i = 0; i < coopWorkshops.Count; i++) Consider(NearbyKind.Workshop, i, coopWorkshops[i]);
        for (int i = 0; i < coopStations.Count; i++)
            if (StationRules.IsValid((int)coopStations[i].kind)) Consider(NearbyKind.Station, i, coopStations[i].position);
        if (HasQuest)
        {
            for (int i = 0; i < facilityUtilities.Count; i++)
                if (FacilityAccessible(facilityUtilities[i].door)) Consider(NearbyKind.Console, i, facilityUtilities[i].position);
            for (int i = 0; i < facilityContracts.Count; i++)
                if (FacilityAccessible(facilityContracts[i].door) && (FacilityContractsDone & (1 << i)) == 0 && FacilityContractActive != i + 1)
                    Consider(NearbyKind.Contract, i, facilityContracts[i].position);
        }
        if (coopAmmoStation.HasValue) Consider(NearbyKind.Energy, 0, coopAmmoStation.Value);
    }

    // A nearby marker's name, price or state, icon and colour
    private void DescribeNearby(NearbyMarker marker, NearbyTarget target)
    {
        ObjectiveHudMarker card = marker.card;
        bool changed = marker.kind != target.kind || marker.index != target.index;
        marker.kind = target.kind;
        marker.index = target.index;
        if (changed)
        {
            card.Positioned = false;
            marker.shownKey = int.MinValue;
        }
        Color color;
        Sprite icon;
        switch (target.kind)
        {
            case NearbyKind.Door:
            {
                CoopMapDoor door = coopDoors[target.index];
                marker.title = (door.name ?? "SCRAP DOOR").ToUpperInvariant();
                marker.status = door.effect == CoopMapDoor.PoweredEffect && !PowerRestored ? "NEEDS POWER"
                    : Mathf.Max(0, door.cost - DoorContribution(door)) + " SCRAP";
                color = UITheme.Warning; icon = UITheme.OutbreakMarkerIcon(UITheme.MarkerIcon.Door);
                break;
            }
            case NearbyKind.Workshop:
                marker.title = "WORKSHOP";
                // From a distance: a pick is waiting at a Workshop (LocalUpgradeAvailable needs the player at one)
                marker.status = LocalUpgradeReady(false) ? "UPGRADE READY" : "MODIFICATIONS";
                color = UpgradeColor; icon = UITheme.UpgradeIcon;
                break;
            case NearbyKind.Station:
            {
                CoopMod kind = coopStations[target.index].kind;
                ModDefinition definition = StationRules.Definition(kind);
                int mods = Stats.TryGet(Runner.LocalPlayer, out PlayerStats stats) ? stats.Mods : 0;
                marker.title = definition.Name.ToUpperInvariant();
                marker.status = StationRules.Level(mods, kind) >= definition.MaxLevel ? "MAXED"
                    : definition.NeedsPower && !PowerRestored ? "NEEDS POWER" : StationRules.Cost(mods, kind) + " SCRAP";
                color = UpgradeColor; icon = UITheme.EquipmentIcon((int)kind, true);
                break;
            }
            case NearbyKind.Contract:
                marker.title = FacilityRules.ContractName(target.index);
                marker.status = PowerRestored ? "OPTIONAL CONTRACT" : "NEEDS POWER";
                color = OptionalColor; icon = UITheme.OutbreakMarkerIcon(UITheme.MarkerIcon.Contract);
                break;
            case NearbyKind.Console:
            {
                int i = target.index;
                FacilityUtility kind = (FacilityUtility)i;
                marker.title = FacilityRules.Name(kind).ToUpperInvariant();
                marker.status = !PowerRestored ? "NEEDS POWER"
                    : FacilityActive[i] > 0 ? "ACTIVE " + Mathf.CeilToInt(FacilityActive[i] * Runner.DeltaTime) + "s"
                    : FacilityCooldown[i] > 0 ? "RECHARGING " + Mathf.CeilToInt(FacilityCooldown[i] * Runner.DeltaTime) + "s"
                    : FacilityRules.Cost(kind) + " SCRAP";
                color = UITheme.HudAccent; icon = UITheme.OutbreakMarkerIcon(UITheme.MarkerIcon.Console);
                break;
            }
            default:
                marker.title = "ENERGY REFILL";
                marker.status = "WEAPON ENERGY";
                color = new Color(0.55f, 0.9f, 1f); icon = UITheme.OutbreakMarkerIcon(UITheme.MarkerIcon.Energy);
                break;
        }
        card.Icon.sprite = icon;
        card.Accent.color = card.Icon.color = card.Arrow.color = color;
    }

    #endregion

    #region Squad rescues

    private readonly HashSet<PlayerRef> latchedAllies = new HashSet<PlayerRef>();

    private float BileTimeLeft(PlayerRef owner) =>
        OutbreakPhase == CoopPhase.WaveActive && biledShownUntil.TryGetValue(owner, out float until)
            ? Mathf.Max(0f, until - Time.time) : 0f;

    private const float DownedMarkerHeight = 1.2f;

    private class DownedMarker
    {
        public ObjectiveHudMarker card;
        public int shownKey = -1;
        public PlayerRef owner;
    }

    private DownedMarker[] downedMarkers;
    private AudioSource reviveHum;
    private const float ReviveHumVolume = 0.05f;

    // One card per ally. Reviving takes priority over removing a Latcher, then covering bile.
    private void UpdateDownedMarkers()
    {
        if (downedMarkers == null) BuildDownedMarkers();
        Player me = Player.Local;
        Camera cam = CoopViewCamera();
        float pulse = HudFeedback.DecorativeMotion && GameSettings.HudAnimations ? 0.5f + 0.5f * Mathf.Sin(Time.time * 6f) : 0f;
        int used = 0;
        // PlaceMarker reserves screen space. Give the most urgent allies first choice.
        for (int priority = 0; cam != null && priority < 3 && used < downedMarkers.Length; priority++)
        {
            foreach (Player body in Player.All)
            {
                if (used >= downedMarkers.Length) break;
                if (body == null || body == me || body.Object == null || !body.Object.IsValid || body.IsDead) continue;
                bool latched = latchedAllies.Contains(body.Owner);
                float bile = BileTimeLeft(body.Owner);
                bool down = body.IsDowned;
                int state = down ? 0 : latched ? 1 : 2;
                if (state != priority || (state == 2 && bile <= 0f)) continue;
                DownedMarker marker = downedMarkers[used++];
                ObjectiveHudMarker card = marker.card;
                if (marker.owner != body.Owner) card.Positioned = false;
                if (!card.Root.gameObject.activeSelf) card.Root.gameObject.SetActive(true);
                Vector3 at = body.transform.position + Vector3.up * DownedMarkerHeight;
                float distance = Vector3.Distance(cam.transform.position, body.transform.position);
                PrepareMarker(card, cam, at, distance);

                float revive = down ? body.ReviveFraction : 0f;
                float left = down ? body.DownedTimeLeft : latched ? 0f : bile;
                float urgent = revive > 0f ? 0f : left < 6f ? pulse : pulse * 0.4f;
                Color color = revive > 0f ? UITheme.HudAccent : !down && !latched ? UITheme.Warning : UITheme.Danger;
                card.Accent.color = card.Arrow.color = card.Fill.color = color;
                card.Icon.color = Color.Lerp(color, Color.white, urgent * 0.5f);
                card.Fill.fillAmount = revive > 0f ? revive : down ? Mathf.Clamp01(left / Mathf.Max(1f, body.BleedOutSecondsNow))
                    : latched ? 1f : Mathf.Clamp01(bile / InfectedRules.BileSeconds);
                int metres = Mathf.Min(9999, Mathf.RoundToInt(distance));
                int percent = Mathf.RoundToInt(revive * 100f);
                int seconds = Mathf.CeilToInt(left);
                int key = revive > 0f ? -2 - (percent * 2 + (card.Compact ? 1 : 0))
                    : ((metres * 1024 + seconds) * 3 + state) * 2 + (card.Compact ? 1 : 0);
                if (marker.owner != body.Owner || marker.shownKey != key)
                {
                    marker.owner = body.Owner;
                    marker.shownKey = key;
                    card.Icon.sprite = UITheme.OutbreakMarkerIcon(down ? UITheme.MarkerIcon.Revive
                        : latched ? UITheme.MarkerIcon.Enemy : UITheme.MarkerIcon.Regroup);
                    string detail = revive > 0f ? (card.Compact ? percent + "%" : "REVIVING " + percent + "%")
                        : card.Compact ? metres + "m" : down ? $"DOWNED · {seconds}s · {metres}m"
                        : latched ? $"SHOOT LATCHER · {metres}m" : $"COVER · {seconds}s · {metres}m";
                    SetMarkerText(card, CoopName(body.Owner), detail);
                }
                PlaceMarker(coopHudLayer, card, cam, at);
                card.Root.localScale = Vector3.one * (1f + 0.06f * urgent);
            }
        }
        for (int i = used; i < downedMarkers.Length; i++) HideMarker(downedMarkers[i].card);
    }

    // The wave's last few infected, once they've been all that's left for a while (Manager.StragglersMarked)
    private ObjectiveHudMarker[] stragglerMarkers;
    private readonly int[] stragglerKeys = new int[WaveRules.StragglerCount];

    private void UpdateStragglerMarkers()
    {
        if (stragglerMarkers == null)
        {
            stragglerMarkers = new ObjectiveHudMarker[WaveRules.StragglerCount];
            for (int i = 0; i < stragglerMarkers.Length; i++)
            {
                ObjectiveHudMarker card = NewObjectiveHudMarker("Straggler Marker " + i, coopMarkerLayer);
                card.Icon.sprite = UITheme.OutbreakMarkerIcon(UITheme.MarkerIcon.Enemy);
                card.Accent.color = card.Icon.color = card.Arrow.color = card.Fill.color = UITheme.Danger;
                card.Fill.fillAmount = 1f;
                card.Root.gameObject.SetActive(false);
                stragglerMarkers[i] = card;
                stragglerKeys[i] = -1;
            }
        }
        Camera cam = CoopViewCamera();
        int used = 0;
        if (cam != null && StragglersMarked)
        {
            foreach (InfectedDrone enemy in InfectedDrone.All)
            {
                if (used >= stragglerMarkers.Length) break;
                if (enemy == null || enemy.IsDead) continue;
                // Recovery markers are for finding distant stragglers, never for close combat.
                Vector3 contact = enemy.transform.position + Vector3.up * 1.1f;
                Vector3 screen = cam.WorldToViewportPoint(contact);
                if ((contact - cam.transform.position).sqrMagnitude < 100f && screen.z > 0f &&
                    screen.x > .05f && screen.x < .95f && screen.y > .05f && screen.y < .95f &&
                    !Physics.Linecast(cam.transform.position, contact,
                        Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
                ObjectiveHudMarker card = stragglerMarkers[used];
                Vector3 at = enemy.CombatTransform.position + Vector3.up * 1.2f;
                float distance = Vector3.Distance(cam.transform.position, at);
                PrepareMarker(card, cam, at, distance);
                int metres = Mathf.Min(9999, Mathf.RoundToInt(distance));
                int key = (metres * 2 + (card.Compact ? 1 : 0)) * 8 + (int)enemy.Elite;
                if (stragglerKeys[used] != key)
                {
                    stragglerKeys[used] = key;
                    string title = enemy.Elite != EliteAffix.None ? "ELITE " + InfectedRules.EliteName(enemy.Elite) : "CONTACT";
                    SetMarkerText(card, title, card.Compact ? metres + "m" : $"STRAGGLER \u00B7 {metres}m");
                }
                PlaceMarker(coopHudLayer, card, cam, at);
                used++;
            }
        }
        for (int i = used; i < stragglerMarkers.Length; i++)
        {
            stragglerKeys[i] = -1;
            HideMarker(stragglerMarkers[i]);
        }
    }

    private void BuildDownedMarkers()
    {
        downedMarkers = new DownedMarker[MaxTeammateRows];
        for (int i = 0; i < downedMarkers.Length; i++)
        {
            DownedMarker marker = new DownedMarker();
            marker.card = NewObjectiveHudMarker("Downed Marker " + i, coopMarkerLayer);
            marker.card.Icon.sprite = UITheme.OutbreakMarkerIcon(UITheme.MarkerIcon.Revive);
            marker.card.Root.gameObject.SetActive(false);
            downedMarkers[i] = marker;
        }
    }

    // A soft hum at the drone being revived furthest along, rising in pitch as the revive fills
    private void UpdateReviveHum()
    {
        Player reviving = null;
        foreach (Player body in Player.All)
        {
            if (body != null && body.IsDowned && body.ReviveFraction > 0f
                && (reviving == null || body.ReviveFraction > reviving.ReviveFraction)) reviving = body;
        }
        if (reviving == null)
        {
            if (reviveHum != null && reviveHum.isPlaying) reviveHum.Stop();
            return;
        }
        if (reviveHum == null)
        {
            GameObject holder = new GameObject("Revive Hum");
            holder.transform.SetParent(transform, false);
            reviveHum = GameSfx.NewLoop(holder, GameSfx.ReviveLoop, 25f);
        }
        reviveHum.transform.position = reviving.transform.position;
        reviveHum.volume = ReviveHumVolume;
        reviveHum.pitch = Mathf.Lerp(0.8f, 1.4f, reviving.ReviveFraction);
        if (!reviveHum.isPlaying) reviveHum.Play();
    }

    #endregion

    private bool BuildCoopHud()
    {
        Transform parent = clock != null && clock.transform.parent != null ? clock.transform.parent
            : Hud != null ? Hud.transform.parent : null;
        if (parent == null) return false;
        coopHudLayer = UITheme.NewRect("Outbreak HUD", parent);
        UITheme.Stretch(coopHudLayer);
        // Panels and edge markers keep clear of notches and rounded corners
        coopHudLayer.gameObject.AddComponent<MenuSafeArea>();
        UITheme.IsolateCanvas(coopHudLayer);

        // Boss panel: a combat panel like the health panel, PATIENT ZERO and its health over a slim
        // danger-red bar, its armour or phase under it
        Image bossBack = UITheme.StyleCombatPanel(UITheme.NewImage("Boss Panel", coopHudLayer, UITheme.HudSurface, UITheme.HudPanelRadius));
        bossBar = bossBack.rectTransform;
        UITheme.Place(bossBar, new Vector2(0.5f, 1f), new Vector2(0f, -CoopColumnTop), new Vector2(BossBarWidth, BossPanelHeight));
        float inner = BossBarWidth - UITheme.HudPadding * 2f;
        bossLabel = UITheme.CreateHudLabel(bossBar, "Label", "PATIENT ZERO", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleLeft);
        UITheme.SetFont(bossLabel, UITheme.FontRole.Data);
        UITheme.Place(bossLabel.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -UITheme.HudPadding + 2f), new Vector2(inner, 22f));
        bossPercent = UITheme.CreateHudLabel(bossBar, "Percent", "", UITheme.HudLabelSize, UITheme.HudText, TextAnchor.MiddleRight);
        UITheme.SetFont(bossPercent, UITheme.FontRole.Data);
        UITheme.Place(bossPercent.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -UITheme.HudPadding + 2f), new Vector2(inner, 22f));
        Image track = UITheme.NewImage("Track", bossBar, UITheme.HudTrack, UITheme.HudMeterRadius);
        UITheme.Place(track.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -(UITheme.HudPadding + 26f)), new Vector2(inner, UITheme.HudBarHeight));
        Image fill = UITheme.NewImage("Fill", track.rectTransform, UITheme.Danger, UITheme.HudMeterRadius);
        bossFill = fill.rectTransform;
        bossFillImage = fill;
        bossFill.anchorMin = Vector2.zero;
        bossFill.anchorMax = Vector2.one;
        bossFill.offsetMin = bossFill.offsetMax = Vector2.zero;
        bossStatus = UITheme.CreateHudLabel(bossBar, "Status", "", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleLeft);
        UITheme.SetFont(bossStatus, UITheme.FontRole.Data);
        UITheme.Place(bossStatus.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(inner, 20f));
        FitHudText(bossStatus, 10);
        bossBar.gameObject.SetActive(false);

        // Teammates: one row each, down the left edge
        teammateRows = new TeammateRow[MaxTeammateRows];
        for (int i = 0; i < MaxTeammateRows; i++)
        {
            TeammateRow row = new TeammateRow();
            row.root = UITheme.NewRect("Teammate " + i, coopHudLayer);
            UITheme.Place(row.root, new Vector2(0f, 0.5f), new Vector2(UITheme.HudMargin, 120f - i * (TeammateRowHeight + UITheme.HudGap)),
                new Vector2(TeammateRowWidth, TeammateRowHeight));
            Image back = UITheme.StyleCombatPanel(UITheme.NewImage("Back", row.root, UITheme.HudSurface, UITheme.HudPanelRadius));
            UITheme.Stretch(back.rectTransform);
            row.name = UITheme.CreateHudLabel(row.root, "Name", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.MiddleLeft);
            UITheme.SetFont(row.name, UITheme.FontRole.Data);
            UITheme.Place(row.name.rectTransform, new Vector2(0f, 1f), new Vector2(12f, -8f), new Vector2(TeammateRowWidth * 0.5f - 12f, 20f));
            FitHudText(row.name, 10);
            row.status = UITheme.CreateHudLabel(row.root, "Status", "", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleRight);
            UITheme.SetFont(row.status, UITheme.FontRole.Data);
            UITheme.Place(row.status.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, -8f), new Vector2(TeammateRowWidth * 0.5f - 12f, 20f));
            FitHudText(row.status, 10);
            Image barTrack = UITheme.NewImage("Track", row.root, UITheme.HudTrack, UITheme.HudMeterRadius);
            UITheme.Place(barTrack.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(TeammateRowWidth - 24f, 6f));
            row.fillImage = UITheme.NewImage("Fill", barTrack.rectTransform, UITheme.HudAccent, UITheme.HudMeterRadius);
            row.fill = row.fillImage.rectTransform;
            row.fill.anchorMin = Vector2.zero;
            row.fill.anchorMax = Vector2.one;
            row.fill.offsetMin = row.fill.offsetMax = Vector2.zero;
            row.root.gameObject.SetActive(false);
            teammateRows[i] = row;
        }
        BuildPaBanner();
        coopMarkerLayer = UITheme.NewRect("Outbreak Markers", coopHudLayer);
        UITheme.Stretch(coopMarkerLayer);
        UITheme.IsolateCanvas(coopMarkerLayer);
        return true;
    }

    // Shared encounter card. Only one is visible; critical encounters supersede routine wave cues.
    // These are local presentation events, not gameplay timers or input locks.
    private void ShowEncounterIntro(string kicker, string title, string subtitle, Color accent,
        float duration, int priority, AudioClip sound = null)
    {
        if (coopHudLayer == null || !coopHudLayer.gameObject.activeInHierarchy) return;
        if (bossIntro != null && bossIntro.gameObject.activeSelf
            && Time.unscaledTime - bossIntroAt < encounterIntroDuration && priority < encounterIntroPriority) return;
        if (bossIntro == null)
        {
            bossIntro = UITheme.NewAnnounceCard("Encounter introduction", coopHudLayer, UITheme.Warning).rectTransform;
            encounterIntroAccent = bossIntro.Find("Accent").GetComponent<Image>();
            UITheme.Place(bossIntro, new Vector2(0.5f, 1f), new Vector2(0f, -CoopColumnTop), new Vector2(760f, BossIntroHeight));
            bossIntro.pivot = new Vector2(0.5f, 1f);
            bossIntroGroup = bossIntro.gameObject.AddComponent<CanvasGroup>();
            bossIntroGroup.blocksRaycasts = false; bossIntroGroup.interactable = false;
            bossIntroKicker = UITheme.CreateHudLabel(bossIntro, "Kicker", "", UITheme.HudCaptionSize, UITheme.Warning, TextAnchor.MiddleCenter);
            UITheme.SetFont(bossIntroKicker, UITheme.FontRole.Data);
            UITheme.Place(bossIntroKicker.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -9f), new Vector2(710f, 19f));
            bossIntroTitle = UITheme.CreateHudLabel(bossIntro, "Name", "", UITheme.HudClockSize, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.SetFont(bossIntroTitle, UITheme.FontRole.Display);
            UITheme.Place(bossIntroTitle.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(710f, 41f));
            FitHudText(bossIntroTitle, 18);
            bossIntroSubtitle = UITheme.CreateHudLabel(bossIntro, "Tactic", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.Place(bossIntroSubtitle.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 9f), new Vector2(710f, 23f));
            FitHudText(bossIntroSubtitle, 10);
        }
        encounterIntroAccent.color = accent;
        bossIntroTitle.color = accent;
        bossIntroKicker.color = accent;
        bossIntroKicker.text = kicker;
        bossIntroTitle.text = title;
        bossIntroSubtitle.text = subtitle;
        encounterIntroDuration = duration;
        encounterIntroPriority = priority;
        bossIntroAt = Time.unscaledTime;
        bossIntroGroup.alpha = HudFeedback.DecorativeMotion && GameSettings.HudAnimations ? 0f : 1f;
        bossIntro.gameObject.SetActive(true);
        // FIGHT!'s chord and the capture chime at their measured match volumes (Tools/AudioLevels); the boss alarm as made
        if (sound != null) GameSfx.Play2D(sound, sound == GameSfx.Go ? 0.092f : sound == GameSfx.TeamCapture ? 0.05f : 0.186f);
    }

    private void UpdateBossIntro()
    {
        if (bossIntro == null || !bossIntro.gameObject.activeSelf) return;
        float elapsed = Time.unscaledTime - bossIntroAt;
        if (elapsed >= encounterIntroDuration || CoopMigrationPaused
            || (OutbreakPhase != CoopPhase.WaveActive && OutbreakPhase != CoopPhase.Preparing))
        {
            bossIntro.gameObject.SetActive(false);
            return;
        }
        float enter = Mathf.Clamp01(elapsed / 0.22f);
        bool motion = HudFeedback.DecorativeMotion && GameSettings.HudAnimations;
        bossIntroGroup.alpha = motion
            ? enter * Mathf.Clamp01((encounterIntroDuration - elapsed) / 0.5f) : 1f;
        float fit = CoopCardFit(bossIntro);
        bossIntro.localScale = Vector3.one * (fit * (motion ? Mathf.Lerp(0.97f, 1f, enter) : 1f));
    }

    // Read edges of replicated state. A newly joined or migrated client starts from the current
    // snapshot rather than replaying previous wave/milestone sounds or obsolete announcements.
    private void UpdateEncounterPresentation()
    {
        bool quest = HasQuest;
        int progress = quest ? OperationProgress : 0;
        bool extraction = ExtractionStarted;
        CoopPhase phase = OutbreakPhase;
        int wave = OutbreakWave;
        bool initial = !encounterPresentationSeen;
        bool paused = CoopMigrationPaused;
        if (!initial && !paused)
        {
            bool phaseChanged = presentedPhase != phase || presentedWave != wave;
            if (phaseChanged)
            {
                // Old cards must not survive the transition into a new wave or preparation.
                if (bossIntro != null) bossIntro.gameObject.SetActive(false);
                lastCountdownSecond = -1;
                if (IsOperation && !extraction)
                {
                    OperationEncounter encounter = ActiveEncounter;
                    if (phase == CoopPhase.WaveActive && encounter == OperationEncounter.Alarm)
                        ShowEncounterIntro("OPERATION: PATIENT ZERO / FACILITY ALARM", "THEY'RE COMING TO YOU",
                            AlarmStreak > 1 ? $"ALARM {AlarmStreak} IN A ROW  /  EACH ONE HITS HARDER AND PAYS LESS SCRAP" : "START THE NEXT OBJECTIVE DURING PREPARATION TO STOP THE ALARMS",
                            UITheme.Danger, 3.6f, 2, GameSfx.BossAlarm);
                    else if (phase == CoopPhase.WaveActive && OperationRules.IsBoss(encounter))
                    {
                        BossVariant variant = encounter == OperationEncounter.Warden ? BossVariant.Warden
                            : encounter == OperationEncounter.Overseer ? BossVariant.Overseer : BossVariant.PatientZero;
                        ShowEncounterIntro($"OPERATION: PATIENT ZERO / ACT {OperationRules.Act(encounter)}", InfectedRules.BossName(variant),
                            AtmosphereRules.BossTactic(variant), AtmosphereRules.BossAccent(variant), 4f, 3, GameSfx.BossAlarm);
                    }
                    else if (phase == CoopPhase.WaveActive && encounter != OperationEncounter.None)
                        ShowEncounterIntro($"OPERATION: PATIENT ZERO / ACT {OperationRules.Act(encounter)}", OperationRules.Name(encounter),
                            OperationBlurb(encounter), UITheme.Warning, 3.6f, 2, GameSfx.Go);
                    else if (phase == CoopPhase.Preparing && wave == 0 && progress == 0)
                        ShowEncounterIntro("OUTBREAK / DEPLOYMENT", "PREPARE YOUR DRONES",
                            "REARM  /  EXPLORE  /  THE SHUTTLE TOUCHES DOWN WHEN PREPARATION ENDS", UITheme.HudAccent, 3f, 1);
                }
                else if (phase == CoopPhase.Preparing && !extraction)
                {
                    if (presentedReactor)
                        ShowEncounterIntro("REACTOR / RECOVERY", PowerRestored ? "REACTOR ONLINE" : "ASSAULT ENDED",
                            PowerRestored ? "POWERED ROUTES AND EQUIPMENT AVAILABLE" : "REGROUP AND RETRY THE REACTOR CONSOLE",
                            PowerRestored ? UITheme.HudAccent : UITheme.Warning, 3f, 2);
                    else if (wave > 0)
                    {
                        bool milestone = (OutbreakEndless || QuestComplete) && wave >= 30 && wave % 10 == 0 && ContainmentClearedWave >= wave;
                        ShowEncounterIntro(milestone ? "OUTBREAK / ENDLESS MILESTONE" : "OUTBREAK / RECOVERY", $"WAVE {wave} CLEAR",
                            milestone ? "SQUAD SURVIVAL MILESTONE  /  KEEP THE STREAK ALIVE" : "REGROUP  /  SPEND SCRAP  /  PREPARE THE NEXT DEFENSE",
                            milestone ? UITheme.Capshot : UITheme.HudAccent, milestone ? 4f : 3f, milestone ? 2 : 1, GameSfx.TeamCapture);
                    }
                    else
                        ShowEncounterIntro("OUTBREAK / DEPLOYMENT", "PREPARE YOUR DRONES",
                            "REARM  /  EXPLORE  /  READY UP", UITheme.HudAccent, 3f, 1);
                }
                else if (phase == CoopPhase.WaveActive && !extraction)
                {
                    if (DedicatedReactor)
                        ShowEncounterIntro("REACTOR / CRITICAL EVENT", "REACTOR ASSAULT",
                            "DEFEND THE CONSOLE  /  KEEP THE COOLANT ONLINE", UITheme.Danger, 3.8f, 3, GameSfx.BossAlarm);
                    else if (CoopQuestWave || InfectedRules.IsBossWave(wave))
                    {
                        BossVariant variant = CoopQuestWave ? BossVariant.PatientZero : OutbreakBossVariant;
                        ShowEncounterIntro(CoopQuestWave ? "OPERATION: PATIENT ZERO / FINAL ENCOUNTER" : $"CONTAINMENT ALERT / WAVE {wave}",
                            InfectedRules.BossName(variant), AtmosphereRules.BossTactic(variant),
                            AtmosphereRules.BossAccent(variant), 4f, 3, GameSfx.BossAlarm);
                    }
                    else if (OutbreakEncounter != WaveEncounter.None)
                        ShowEncounterIntro($"OUTBREAK / WAVE {wave}", InfectedRules.EncounterName(OutbreakEncounter),
                            InfectedRules.EncounterBlurb(OutbreakEncounter), UITheme.Warning, 3.8f, 2, GameSfx.Go);
                    else if (OutbreakModifier != WaveModifier.None)
                        ShowEncounterIntro($"OUTBREAK / WAVE {wave}", InfectedRules.ModifierName(OutbreakModifier),
                            InfectedRules.ModifierBlurb(OutbreakModifier), UITheme.Warning, 3.8f, 2, GameSfx.Go);
                    else
                        ShowEncounterIntro("OUTBREAK / " + OutbreakDifficulty.ToString().ToUpperInvariant(), $"WAVE {wave}",
                            "INFECTED INBOUND  /  HOLD THE LINE", UITheme.HudText, 2.6f, 1, GameSfx.Go);
                }
            }

            if (extraction && phase == CoopPhase.WaveActive && ExtractionBoarding && !presentedBoarding)
                ShowEncounterIntro("RELAY ONLINE", ExtractionExit == ExtractionRelay ? "REGROUP HERE" : IsOperation ? "RUN TO THE SHUTTLE" : "RUN TO EVAC",
                    "EVERY SURVIVOR INSIDE THE RING  /  KEEP IT CLEAR", UITheme.HudAccent, 2.6f, 3, GameSfx.Go);
            else if (extraction && phase == CoopPhase.WaveActive && !ExtractionBoarding && (phaseChanged || !presentedExtraction))
                ShowEncounterIntro("EXTRACTION / FINAL DEFENSE", "CHARGE THE RELAY",
                    "KEEP ONE SURVIVOR IN THE RING  /  COVER YOUR SQUAD", UITheme.Warning, 3.4f, 3, GameSfx.Alert);
            else if (extraction && phase == CoopPhase.Preparing && !presentedExtraction)
                ShowEncounterIntro("OPERATION: PATIENT ZERO / EXTRACTION", "EXTRACTION REQUESTED",
                    "CHARGE THE RELAY THEN RETURN TO THE SHUTTLE", UITheme.Warning, 3.8f, 3);
            else if (quest && presentedQuest && progress != presentedOperationProgress)
                PresentMissionMilestone(presentedOperationProgress, progress);
        }
        else if (initial && !paused && phase == CoopPhase.Preparing && wave == 0 && !extraction)
            ShowEncounterIntro("OUTBREAK / DEPLOYMENT", "PREPARE YOUR DRONES",
                IsOperation ? "REARM  /  EXPLORE  /  THE SHUTTLE TOUCHES DOWN WHEN PREPARATION ENDS" : "REARM  /  EXPLORE  /  READY UP", UITheme.HudAccent, 3f, 1);

        encounterPresentationSeen = true;
        presentedPhase = phase; presentedWave = wave;
        presentedQuest = quest; presentedOperationProgress = progress;
        presentedExtraction = extraction;
        presentedBoarding = ExtractionBoarding;
        presentedReactor = DedicatedReactor;
        if (paused) lastCountdownSecond = -1;
    }

    // The operation's turning points, as their objective is cleared (the rest only get a message)
    private void PresentMissionMilestone(int before, int after)
    {
        const string kicker = "OPERATION: PATIENT ZERO / MISSION UPDATE";
        bool Cleared(OperationEncounter encounter) => !OperationRules.Done(before, encounter) && OperationRules.Done(after, encounter);
        string title, detail;
        if (Cleared(OperationEncounter.Reactor)) { title = "POWER RESTORED"; detail = "DOWNLOAD THE RESEARCH LOGS IN THE CREW QUARTERS AND TUNNEL 10"; }
        else if (Cleared(OperationEncounter.Warden)) { title = "RESEARCH RECOVERED"; detail = "STABILIZE THE CONTAINMENT DEVICE IN THE LABS: THREE STAGES"; }
        else if (Cleared(OperationEncounter.DeviceStage3)) { title = "DEVICE STABLE"; detail = "THE SECURITY OVERSEER IS COMING FOR THE CIPHER"; }
        else if (Cleared(OperationEncounter.Decode)) { title = "VAULT OPEN"; detail = "ENTER TOGETHER DURING A PREPARATION AND DEFEAT PATIENT ZERO"; }
        else if (Cleared(OperationEncounter.PatientZero)) { title = "CONTAINMENT RESTORED"; detail = "CALL EXTRACTION AT THE LANDING BAY SHUTTLE"; }
        else return;
        ShowEncounterIntro(kicker, title, detail, UITheme.HudAccent, 3.6f, 2);
    }

    private void BuildEncounterStatus()
    {
        encounterStatus = UITheme.NewAnnounceCard("Encounter status", coopHudLayer, UITheme.Warning).rectTransform;
        UITheme.Place(encounterStatus, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(600f, EncounterStatusHeight));
        encounterStatus.pivot = new Vector2(0.5f, 1f);
        encounterStatusAccent = encounterStatus.Find("Accent").GetComponent<Image>();
        var group = encounterStatus.gameObject.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false; group.interactable = false;
        encounterStatusTitle = UITheme.CreateHudLabel(encounterStatus, "Title", "", 23, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(encounterStatusTitle, UITheme.FontRole.Display);
        UITheme.Place(encounterStatusTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -7f), new Vector2(560f, 29f));
        FitHudText(encounterStatusTitle, 15);
        encounterStatusDetail = UITheme.CreateHudLabel(encounterStatus, "Detail", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(encounterStatusDetail, UITheme.FontRole.Data);
        UITheme.Place(encounterStatusDetail.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -38f), new Vector2(570f, 20f));
        FitHudText(encounterStatusDetail, 10);
        Image track = UITheme.NewImage("Track", encounterStatus, UITheme.HudTrack, UITheme.HudMeterRadius);
        UITheme.Place(track.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 8f), new Vector2(560f, 5f));
        encounterStatusFillImage = UITheme.NewImage("Fill", track.rectTransform, UITheme.Warning, 0f);
        encounterStatusFill = encounterStatusFillImage.rectTransform;
        UITheme.Stretch(encounterStatusFill);
    }

    // The preparation's countdown (what is coming and when) and the live extraction objective. The displayed values come
    // from authoritative TickTimers and extraction ticks; this code never advances the encounter.
    private void UpdateEncounterStatus()
    {
        bool preparing = OutbreakPhase == CoopPhase.Preparing;
        bool extraction = ExtractionStarted && (preparing || OutbreakPhase == CoopPhase.WaveActive);
        float remaining = preparing ? Mathf.Max(0f, CoopDeadline.RemainingTime(Runner) ?? 0f) : 0f;
        int seconds = Mathf.CeilToInt(remaining);
        bool countdown = preparing && CoopDeadline.IsRunning && seconds > 0;
        bool show = !CoopMigrationPaused && (extraction || countdown);
        if (!show)
        {
            if (encounterStatus != null) encounterStatus.gameObject.SetActive(false);
            if (!countdown) lastCountdownSecond = -1;
            return;
        }
        if (countdown && !extraction)
        {
            if (seconds <= 5 && lastCountdownSecond != seconds && (lastCountdownSecond < 0 || seconds < lastCountdownSecond))
                GameSfx.Play2D(seconds <= 3 ? GameSfx.TickFinal : GameSfx.Tick, 0.08f);
            lastCountdownSecond = seconds;
            if (FacilityAlarmSeconds > 0)
            {
                if (encounterStatus != null) encounterStatus.gameObject.SetActive(false);
                if (seconds <= 5 && bossIntro != null && encounterIntroPriority < 3) bossIntro.gameObject.SetActive(false);
                return;
            }
        }
        if (encounterStatus == null) BuildEncounterStatus();
        encounterStatus.gameObject.SetActive(true);
        bool canReady = !extraction && CanReadyForCoop;
        bool compact = IsOperation && TouchControls.UsingTouch && !extraction && !canReady;
        string title, detail;
        float progress;
        Color accent = UITheme.Warning;
        if (extraction)
        {
            detail = ExtractionStatus();
            if (preparing)
            {
                title = "EXTRACTION / INCOMING BREACH";
                progress = 0f;
            }
            else
            {
                title = ExtractionLabel;
                progress = ExtractionFraction;
                accent = ExtractionContested(ExtractionTarget) ? UITheme.Danger : UITheme.HudAccent;
                if (IsOperation && ExtractionBoarding)
                {
                    // Follow replicated progress so a contest stretches the beats and a reset rearms them.
                    int left = Mathf.CeilToInt(Mathf.Max(0, ExtractionGoal - ExtractionTicks) * Runner.DeltaTime);
                    if (left > 0 && left <= 3 && left < lastCountdownSecond)
                        GameSfx.Play2D(GameSfx.TickFinal, .07f, 1.2f - .15f * left);
                    lastCountdownSecond = left;
                }
            }
        }
        else
        {
            OperationEncounter upcoming = IsOperation ? (PendingEncounter != OperationEncounter.None ? PendingEncounter : OperationRules.NextAuto(OperationProgress)) : OperationEncounter.None;
            title = CoopQuestWave ? $"PATIENT ZERO AWAKENS IN {seconds}" : DedicatedReactor ? $"REACTOR ASSAULT IN {seconds}"
                : IsOperation ? (upcoming != OperationEncounter.None ? $"{OperationRules.Name(upcoming)} IN {seconds}" : $"FACILITY ALARM IN {seconds}")
                : $"WAVE {OutbreakWave + 1} IN {seconds}";
            // One short line: what the squad should be doing, then (while there's time) what's ready
            bool last = seconds <= 5 || DedicatedReactor || CoopQuestWave;
            if (canReady)
            {
                int ready = CoopReadyCount(out int humans);
                detail = humans > 1 ? $"SQUAD READY {ready}/{humans}" : ready > 0 ? "READY" : "PREPARE";
            }
            else if (IsOperation && upcoming == OperationEncounter.None) detail = "START AN OBJECTIVE TO STOP THE ALARM";
            else detail = last ? "FINAL PREPARATIONS" : "PREPARE";
            progress = remaining / Mathf.Max(1f, HasReactorPowerSystem ? WaveRules.FacilityPreparationSeconds : WaveRules.PreparationSeconds);
            if (!last && !compact)
            {
                int next = OutbreakWave + 1;
                if (!IsOperation && InfectedRules.IsBossWave(next)) detail = InfectedRules.BossName(InfectedRules.BossVariantFor(next, FacilityBalanceEnabled, false)) + " INCOMING  /  " + detail;
                if (LocalUpgradeReady(false)) detail += LocalUpgradeAvailable ? "  /  UPGRADE READY" : "  /  UPGRADE AT A WORKSHOP";
                Weapon weapon = Player.Local != null ? Player.Local.OwnWeapon : null;
                if (weapon != null && weapon.Object != null && weapon.Object.IsValid && weapon.EnergyFraction < 0.995f)
                    detail += $"  /  ENERGY {Mathf.RoundToInt(weapon.EnergyFraction * 100f)}%";
            }
            if (seconds <= 3) accent = UITheme.Danger;
        }
        // Avoid stacking a routine intro above a critical countdown/evacuation status.
        if ((extraction || seconds <= 5) && bossIntro != null && bossIntro.gameObject.activeSelf && encounterIntroPriority < 3)
            bossIntro.gameObject.SetActive(false);
        if (compact && seconds > 5 && !promptWorkshop && !CoopQuestWave && !DedicatedReactor && LocalUpgradeReady(false))
            title += LocalFreePicks > 0 ? "  ·  FREE UPGRADE" : "  ·  UPGRADE AT WORKSHOP";
        if (encounterStatusDetail.gameObject.activeSelf == compact)
        {
            encounterStatusDetail.gameObject.SetActive(!compact);
            float width = compact ? 440f : 600f;
            encounterStatus.sizeDelta = new Vector2(width, compact ? 48f : EncounterStatusHeight);
            encounterStatusTitle.rectTransform.sizeDelta = new Vector2(width - 40f, 29f);
            ((RectTransform)encounterStatusFill.parent).sizeDelta = new Vector2(width - 40f, 5f);
        }
        if (encounterStatusTitle.text != title) encounterStatusTitle.text = title;
        if (!compact && encounterStatusDetail.text != detail) encounterStatusDetail.text = detail;
        encounterStatusTitle.color = encounterStatusAccent.color = encounterStatusFillImage.color = accent;
        encounterStatusFill.anchorMax = new Vector2(Mathf.Clamp01(progress), 1f);
    }

    private Image focusTrack, focusHealth;

    // One small meter for a wounded drone under the sights. No world-space nameplates.
    private void UpdateInfectedFocus()
    {
        Camera cam = CoopViewCamera();
        InfectedDrone focus = null;
        float depth = 36f;
        if (cam != null && Player.Local != null && !Player.Local.IsDead && !Player.Local.IsDowned &&
            CoopCombatActive && HudFeedback.RecentCombat && !Pause.paused && !MenuDialog.IsOpen)
        {
            Vector3 eye = cam.transform.position, forward = cam.transform.forward;
            foreach (InfectedDrone enemy in InfectedDrone.All)
            {
                if (enemy == null || enemy.IsDead) continue;
                Vector3 delta = enemy.transform.position + Vector3.up * 1.1f - eye;
                float z = Vector3.Dot(delta, forward);
                if (z <= .2f || z >= depth || (delta - forward * z).sqrMagnitude > .44f) continue;
                focus = enemy;
                depth = z;
            }
            if (focus != null && (focus.Kind == InfectedKind.PatientZero || focus.Health >= focus.CombatMaxHealth ||
                Physics.Linecast(eye, focus.transform.position + Vector3.up * 1.1f, Player.WorldMask, QueryTriggerInteraction.Ignore)))
                focus = null;
        }
        if (focus == null)
        {
            if (focusTrack != null) focusTrack.gameObject.SetActive(false);
            return;
        }
        if (focusTrack == null)
        {
            focusTrack = UITheme.NewImage("Target health", coopHudLayer, UITheme.HudTrack, 2f);
            UITheme.Place(focusTrack.rectTransform, new Vector2(.5f, .5f), Vector2.up * 52f, new Vector2(54f, 4f));
            focusHealth = UITheme.NewImage("Remaining", focusTrack.rectTransform, UITheme.Danger, 2f);
            UITheme.Stretch(focusHealth.rectTransform);
            focusTrack.raycastTarget = focusHealth.raycastTarget = false;
        }
        focusTrack.gameObject.SetActive(true);
        focusHealth.rectTransform.anchorMax = new Vector2(Mathf.Clamp01((float)focus.Health / Mathf.Max(1, focus.CombatMaxHealth)), 1f);
    }

    private void UpdateBossBar()
    {
        InfectedDrone boss = null;
        int nodes = 0;
        foreach (InfectedDrone enemy in InfectedDrone.All)
        {
            if (enemy == null || enemy.IsDead) continue;
            if (enemy.Kind == InfectedKind.PatientZero) boss = enemy;
            else if (enemy.Kind == InfectedKind.EnergyNode) nodes++;
        }
        bool show = boss != null && OutbreakPhase == CoopPhase.WaveActive;
        if (bossBar.gameObject.activeSelf != show) bossBar.gameObject.SetActive(show);
        if (!show) return;
        float fraction = Mathf.Clamp01((float)boss.Health / Mathf.Max(1, boss.CombatMaxHealth));
        if (!Mathf.Approximately(bossFill.anchorMax.x, fraction)) bossFill.anchorMax = new Vector2(fraction, 1f);
        Color accent = AtmosphereRules.BossAccent(boss.Variant);
        if (bossFillImage != null) bossFillImage.color = accent;
        bossLabel.color = accent;
        string name = boss.BossDisplayName;
        if (bossLabel.text != name) bossLabel.text = name;
        int plates = boss.ArmorPlates;
        string text;
        if (boss.QuestBoss)
        {
            string phase = boss.BossPhase switch
            {
                2 => $"OVERLOAD  ·  DESTROY THE ENERGY NODES ({nodes} LEFT)",
                3 => "EXPOSED  ·  AIM FOR THE CAP",
                4 => "FINAL BREACH  ·  FINISH IT WITH A CAPSHOT",
                _ => $"ARMORED  ·  ARMOR {plates}/{InfectedRules.BossArmorPlates}",
            };
            text = phase;
        }
        else
        {
            string armor = plates > 0 ? $"ARMOR {plates}/{InfectedRules.BossArmorPlates}" : "CORE EXPOSED  ·  CAPSHOTS DEAL EXTRA";
            string phase = fraction <= InfectedRules.BossPhaseTwo ? "  ·  ENRAGED" : "";
            string mechanic = boss.Variant == BossVariant.Warden ? "  ·  WIDE SHOCKWAVE"
                : boss.Variant == BossVariant.Overseer ? "  ·  ENERGY STRIKES"
                : boss.Variant == BossVariant.HiveMind ? "  ·  SUMMONS INFECTED" : "";
            text = armor + phase + mechanic;
        }
        if (bossStatus.text != text) bossStatus.text = text;
        string percent = $"{Mathf.CeilToInt(fraction * 100f)}%";
        if (bossPercent.text != percent) bossPercent.text = percent;
    }

    private void UpdateTeammates()
    {
        teammates.Clear();
        // This is read-only, so there is no need for StatsKeys' defensive allocation.
        foreach (var entry in Stats)
        {
            if (entry.Key != Runner.LocalPlayer) teammates.Add(entry.Key);
        }
        teammates.Sort((a, b) => a.PlayerId.CompareTo(b.PlayerId));
        for (int i = 0; i < teammateRows.Length; i++)
        {
            TeammateRow row = teammateRows[i];
            bool show = i < teammates.Count;
            if (row.root.gameObject.activeSelf != show) row.root.gameObject.SetActive(show);
            if (!show) continue;
            PlayerRef player = teammates[i];
            Player body = Player.FindPlayer(player);
            string name = Stats.TryGet(player, out PlayerStats stats) ? stats.Username.ToString() : "PLAYER";
            if (row.name.text != name) row.name.text = name;

            float fraction;
            string status;
            Color color;
            if (body == null || body.IsDead)
            {
                fraction = 0f;
                status = TouchFacilityHud ? "OUT" : IsOperation ? "OUT  ·  NEXT PREPARATION" : "OUT  ·  NEXT WAVE";
                color = UITheme.HudMuted;
            }
            else if (body.IsDowned)
            {
                fraction = 0f;
                status = $"DOWNED  ·  {Mathf.CeilToInt(body.DownedTimeLeft)}s";
                color = UITheme.Danger;
            }
            else
            {
                fraction = Mathf.Clamp01((float)body.currentHealth / Mathf.Max(1, body.MaxHealthNow));
                if (latchedAllies.Contains(player))
                {
                    status = "SHOOT LATCHER";
                    color = UITheme.Danger;
                }
                else if (BileTimeLeft(player) > 0f)
                {
                    status = $"COVER · BILED {Mathf.CeilToInt(BileTimeLeft(player))}s";
                    color = UITheme.Warning;
                }
                else if (fraction >= .5f && squadDoorNotes.TryGetValue(player, out var note) && Time.unscaledTime < note.until)
                {
                    status = note.text;
                    color = UITheme.Warning;
                }
                else if (TouchFacilityHud)
                {
                    status = $"{body.currentHealth} HP";
                    color = fraction < .35f ? UITheme.Warning : UITheme.HudAccent;
                }
                else
                {
                    Weapon weapon = body.OwnWeapon;
                    string form = weapon != null && weapon.CurrentGun != null ? weapon.CurrentGun.gunName : "";
                    string shortForm = form == "Machine Gun" ? "MG" : form == "Sniper Rifle" ? "SR" : form == "Shotgun" ? "SG" : form == "Pistol" ? "PI" : "";
                    status = $"{body.currentHealth} HP  ·  {stats.Scrap} S" + (shortForm.Length > 0 ? " · " + shortForm : "");
                    color = fraction < 0.35f ? UITheme.Warning : UITheme.HudAccent;
                }
            }
            if (!Mathf.Approximately(row.fill.anchorMax.x, fraction)) row.fill.anchorMax = new Vector2(fraction, 1f);
            if (row.fillImage.color != color) row.fillImage.color = color;
            if (row.status.text != status) row.status.text = status;
            if (row.status.color != color) row.status.color = color;
        }
    }
}
