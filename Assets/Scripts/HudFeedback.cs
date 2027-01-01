using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// The live combat HUD for the local player, on top of the layout in UITheme.StyleHud (which adds this
// to the HUD when the map loads). Local presentation only: it reads what Player and Weapon hand it
// and never changes game state.
//  - Health: the bar and "72 / 100 HP" (white, amber from half, red from a quarter), a pale trail on
//    the bar showing the damage just taken that drains away after a moment, a short flash on every
//    hit and a small pulse as health regenerates. Player only hands over health and maximum health;
//    the trail and flash reset on a new life. Spawn protection counts down in the panel's corner,
//    with a shield symbol.
//  - Weapon: shots left, coloured as they run low, over a meter with one segment per shot (a smooth
//    bar for the machine gun's many), the segment being refilled showing how close the next shot is.
//    The form's name is always shown; what's stopping the gun firing (swapping the cell,
//    transforming into the next form, out of energy) has its own line, and the energy left its own
//    corner. The forms sit in a strip above with their keys: the active one raised and underlined, a
//    change of form filling in under the one it's becoming, and in Gun Game the forms you can't pick
//    dimmed.
//  - Crosshair: four small ticks round the dot that sit where the gun's spread currently reaches
//    (wider while moving or in the air, tight while aiming) and kick out a little with each shot.
//  - Hit marker: four diagonal ticks that snap in round the crosshair, in five tiers that each look
//    different even at a glance (see HitTier): a hit (white X), a head hit (amber diamond), a kill (heavier, drifting
//    out, with a ring), a cap shot kill (gold, heaviest, with the gold ring) and a spawn shield (small,
//    light blue). FeedbackUI decides what to show, once a frame, from the host's confirmations.
//  - Capshot confirmation frames the aim point with a gold sparkle above and title and XP below.
//    The feed adds victim names and earned XP in either arrival order. The stamp holds to 1.05 s
//    and fades by 1.25 s. Extra kills share that space until the hold ends.
//  - The crosshair's colour, size, dot and spread ticks follow the settings (GameSettings.Crosshair*),
//    live while the settings are open.
//  - Ultrawide screens and phones: the HUD keeps to a centred area and inside the safe area
//    (HudRules.EdgeInsets), so health and the gun stay near the crosshair and clear of notches. With
//    the touch controls in use the clusters shrink and the weapon cluster sits at the bottom centre.
// Everything is safe to call when there's no HUD (static methods do nothing).
public class HudFeedback : MonoBehaviour
{
    public static HudFeedback Instance { get; private set; }

    private RectTransform hudRect;
    private RectTransform canvasRect, crosshairRect;
    private Vector2 appliedCanvas = new Vector2(-1f, -1f);
    private Rect appliedSafe;
    private bool appliedTouch;

    #region Health fields

    private RectTransform bar;
    private Image barImage;
    private RectTransform chip;
    private Image chipImage;
    private Image track;
    private Color trackColor;
    private Text value;
    private int shownHealth = -1, shownMax = -1;
    private float barRatio = 1f, chipRatio = 1f;
    private float chipHoldUntil;
    private float hitFlash, healPulse;
    // Spawn protection tints the bar cyan (the shield's colour) while it lasts
    private bool protectedTint;

    // The spawn shield's countdown, in the health panel's top right corner
    private RectTransform shield;

    // Chat is a sibling of the scaled HUD. Measure the active panel in chat coordinates.
    internal float ChatClearance(RectTransform chat)
    {
        if (bar == null || !bar.gameObject.activeInHierarchy) return 0f;
        RectTransform panel = shield != null && shield.gameObject.activeInHierarchy
            ? shield : bar.parent as RectTransform;
        if (panel == null) return 0f;
        Vector3 top = panel.TransformPoint(new Vector3(0f, panel.rect.yMax, 0f));
        return chat.InverseTransformPoint(top).y - chat.rect.yMin + UITheme.HudGap;
    }
    private Text shieldText;
    private RectTransform shieldFill;
    private int shieldTenths = -1;

    // Pale, so it can't be taken for health left when the bar itself is red
    private static readonly Color ChipColor = new Color(1f, 0.90f, 0.86f, 0.9f);
    private static readonly Color TrackHit = new Color(0.55f, 0.05f, 0.05f, 0.8f);
    private const float ChipHold = 0.45f;     // Seconds the trail waits before draining
    private const float ChipDrain = 0.9f;     // Bar widths a second
    private const float FlashTime = 0.3f;

    #endregion

    #region Weapon fields

    private Text weaponName;
    private float weaponPop;
    // The form's name (always shown), and what's stopping the gun firing on a line of its own
    private string formName = "";
    private Text statusText;
    private int shownStatus;
    private string shownStatusForm;
    private const int StatusNone = 0, StatusSwapping = 1, StatusTransforming = 2, StatusEmpty = 3, StatusLow = 4;
    // The energy left, as a percentage, in the panel's top right corner
    private Text energyText;
    private int shownEnergy = -1;

    private Text ammoText;
    private int shownShots = -1, shownFull = -1;
    private Color shownCountColor;

    // The energy meter: one segment per shot, or a single smooth one (HudRules.EnergySegments)
    private RectTransform meter;
    private readonly List<RectTransform> segmentFills = new List<RectTransform>();
    private readonly List<Image> segmentImages = new List<Image>();
    private readonly List<Image> segmentTracks = new List<Image>();
    private int segmentCount = -1;
    private RectTransform swapFill;
    private Image swapImage;
    private const float SegmentGap = 3f;

    // The form strip
    private RectTransform strip;
    private class Slot
    {
        public RectTransform root;
        public Image plate, icon, underline, progress;
        public Text key;
    }
    private readonly List<Slot> slots = new List<Slot>();
    private int activeSlot = -1;
    private bool canSwitchForms = true;
    // The form strip steps back while nothing is happening with it: full strength for a moment after a
    // change of form (or while one is under way), then dimmed so it doesn't compete with the fight
    private CanvasGroup stripGroup;
    private float stripActiveUntil;
    private const float StripActiveTime = 2.5f, StripIdleAlpha = 0.8f;
    private Gun[] shownLoadout;
    private string rawFormName;
    private float morphShown = -2f;
    // One sprite per gun icon texture for the whole game, instead of new ones every spawn
    private static readonly Dictionary<Texture2D, Sprite> iconSprites = new Dictionary<Texture2D, Sprite>();
    // The selected slot's raised surface (#26374A)
    private static readonly Color SlotSelected = new Color(0.149f, 0.216f, 0.29f, 0.92f);

    #endregion

    #region Crosshair fields

    private RectTransform[] ticks;
    private Graphic[] tickGraphics;
    // The centre dot (styled in UITheme.StyleHud; Weapon fades it while aiming), and the settings' look
    private Image dot;
    private Color crosshairColour = Color.white;
    private float crosshairSize = 1f;
    private bool showTicks = true;
    private bool dynamicTicks = true;
    private float extraGap;
    private float gap, kick, tickAlpha;
    private int crosshairFrame = -1;
    private const float MinGap = 7f, MaxGap = 90f;
    private float targetGap = MinGap;

    // The hit marker: four diagonal ticks (Weapon's scene Hitmark image is no longer shown)
    private RectTransform[] marks;
    private Image[] markImages;
    private float markTime = -1f;
    private HudRules.HitTier markTier;
    private float markStrength;
    // Damage can arrive during a stronger marker's hold. Give each confirmed
    // frame its own impulse without replacing the higher tier or extending it.
    private const float ImpactDuration = .125f;
    private float impactAge = ImpactDuration, impactStrength;

    // Kill confirmation: a ring out from the crosshair, and the Capshot stamp round it
    private Image killRing;
    private float killRingTime = -1f;
    private RectTransform stamp;
    private CanvasGroup stampGroup;
    private float stampTime = -1f;
    // The logo sits above the reticle. The title and reward stay above the objective row.
    private CanvasGroup stampHead;
    private RectTransform stampStar, stampTitle;
    // CAPSHOT!, or CAP SNATCHED! for a cap snatched from behind (Weapon.Snatch), which gets the same stamp
    private Text stampTitleText;
    private RectTransform[] stampSmallStars;
    private CanvasGroup stampDetails;
    private Text stampVictim, stampReward;
    private float stampTitleScale = 1f;
    private RectTransform sparkleGroup;
    private bool splitStamp;
    private float stampRewardScale = 1f;
    private string compactStampName = "";
    private float detailsTime = -1f;
    private float chainAge = -1f;
    // The kills the stamp names: up to three names, and the XP added up
    private string stampNames = "";
    private int stampKills, stampXpTotal, stampCapshots;

    // Keep the title readable through a short burst, then clear the sight.
    private const float StampEnter = .14f, StampHoldUntil = 1.05f, StampFade = .2f;
    private const int StampNameLength = 16;
    private const float StampStarY = 86f, StampTitleY = -82f;
    private const float StampNamesY = 144f, StampRewardY = -134f;
    private const float KillRingTime = 0.4f;
    private const float StampTrioWidth = 118f, StampTrioSourceWidth = 3072f, StampTrioSourceHeight = 1480f;
    // Padded bounds of each sparkle in the supplied trio image, in bottom-left-origin pixels.
    private static readonly Rect[] StampSparkleBounds =
    {
        new Rect(68f, 538f, 581f, 581f),
        new Rect(840f, 40f, 1392f, 1391f),
        new Rect(2479f, 412f, 488f, 489f)
    };
    private static Sprite[] stampSparkleSprites;

    #endregion

    #region Setup

    public static void Attach(Transform hud, RectTransform healthBar, Image healthTrack, Text healthValue, Text weaponLabel, Transform crosshair,
        RectTransform ammo = null, Text ammoCount = null, RectTransform formStrip = null)
    {
        if (hud == null) return;
        HudFeedback feedback = hud.GetComponent<HudFeedback>();
        if (feedback == null) feedback = hud.gameObject.AddComponent<HudFeedback>();
        feedback.Setup(healthBar, healthTrack, healthValue, weaponLabel, crosshair, ammo, ammoCount, formStrip);
    }

    private void Awake() => Instance = this;

    // The HUD shows again (a new spawn): nothing left over from the last life's hits
    private void OnEnable()
    {
        ClearCombatMarks();
        ResetHealthState();
    }

    // No hit marker, kill ring or Capshot stamp left showing
    private void ClearCombatMarks()
    {
        markTime = killRingTime = -1f;
        impactAge = ImpactDuration;
        if (markImages != null) foreach (Image mark in markImages) mark.enabled = false;
        if (killRing != null) killRing.enabled = false;
        HideStamp();
    }

    private void HideStamp()
    {
        stampTime = detailsTime = chainAge = -1f;
        stampNames = compactStampName = "";
        stampKills = stampXpTotal = stampCapshots = 0;
        if (stamp != null) stamp.gameObject.SetActive(false);
    }

    // A new life: the next health reading is a fresh one (no damage trail, flash or pulse)
    private void ResetHealthState()
    {
        shownHealth = shownMax = -1;
        hitFlash = healPulse = 0f;
        chipRatio = barRatio;
        if (chipImage != null) chipImage.enabled = false;
        if (track != null) track.color = trackColor;
        if (value != null) value.rectTransform.localScale = Vector3.one;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        GameSettings.CrosshairChanged -= ApplyCrosshairSettings;
        GameSettings.HudChanged -= ApplyHudSettings;
    }

    private void Setup(RectTransform healthBar, Image healthTrack, Text healthValue, Text weaponLabel, Transform crosshair,
        RectTransform ammo, Text ammoCount, RectTransform formStrip)
    {
        Instance = this;
        hudRect = transform as RectTransform;
        Canvas canvas = GetComponentInParent<Canvas>();
        if (canvas != null) canvasRect = canvas.rootCanvas.transform as RectTransform;

        bar = healthBar;
        barImage = bar != null ? bar.GetComponent<Image>() : null;
        track = healthTrack;
        if (track != null) trackColor = track.color;
        value = healthValue;
        weaponName = weaponLabel;
        ammoText = ammoCount;
        strip = formStrip;

        // The damage trail: a copy of the bar's shape, drawn just under it
        if (bar != null && chip == null)
        {
            chipImage = UITheme.NewImage("Damage Trail", bar.parent, ChipColor, UITheme.HudMeterRadius);
            chip = chipImage.rectTransform;
            UITheme.Place(chip, Vector2.zero, bar.anchoredPosition, bar.sizeDelta);
            chip.SetSiblingIndex(bar.GetSiblingIndex());
            chip.localScale = new Vector3(1f, 1f, 1f);
        }
        if (bar != null && shield == null) BuildShield(bar.parent);
        if (bar != null && dashPanel == null) BuildDash(bar.parent);

        if (ammo != null && meter == null) BuildMeter(ammo);
        crosshairRect = crosshair as RectTransform;
        if (crosshair != null && ticks == null) BuildTicks(crosshair);
        if (crosshair != null && killRing == null) BuildKillConfirm(crosshair);
        if (crosshair != null && marks == null) BuildHitMarker(crosshair);
        if (crosshair != null) dot = crosshair.Find("Dot")?.GetComponent<Image>();
        GameSettings.CrosshairChanged -= ApplyCrosshairSettings;
        GameSettings.CrosshairChanged += ApplyCrosshairSettings;
        ApplyCrosshairSettings();
        healthRoot = bar != null ? bar.parent as RectTransform : null;
        ammoRoot = ammo;
        GameSettings.HudChanged -= ApplyHudSettings;
        GameSettings.HudChanged += ApplyHudSettings;
        ApplyHudSettings();
    }

    private RectTransform healthRoot, ammoRoot;

    internal static bool TouchPanelAvailable => Instance != null && Instance.ammoRoot != null &&
        Instance.ammoRoot.gameObject.activeInHierarchy;

    // The name and count share a panel with overlapping text rectangles.
    internal static bool TouchAmmoPanel(Vector2 screen, out bool weapon)
    {
        weapon = false;
        RectTransform panel = Instance != null ? Instance.ammoRoot : null;
        if (panel == null || !panel.gameObject.activeInHierarchy ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(panel, screen, null, out Vector2 point) ||
            !panel.rect.Contains(point)) return false;
        weapon = point.x < panel.rect.center.x;
        return true;
    }

    private Image dashPanel, dashCharge;
    private Text dashLabel;
    private int dashState;

    private void BuildDash(Transform health)
    {
        dashPanel = UITheme.StyleCombatPanel(UITheme.NewAnnounceCard("Air Dash", health, UITheme.HudAccent));
        dashPanel.raycastTarget = false;
        UITheme.Place(dashPanel.rectTransform, new Vector2(0f, 1f),
            new Vector2(160f + UITheme.HudGap, UITheme.HudGap), new Vector2(132f, 34f));
        dashPanel.rectTransform.pivot = Vector2.zero;
        dashLabel = UITheme.CreateHudLabel(dashPanel.transform, "State", "", 16, UITheme.HudAccent, TextAnchor.MiddleCenter);
        UITheme.SetFont(dashLabel, UITheme.FontRole.Data);
        UITheme.Stretch(dashLabel.rectTransform);
        dashLabel.raycastTarget = false;
        dashCharge = UITheme.NewImage("Dash charge", dashPanel.transform, UITheme.HudAccent, 1f);
        UITheme.Place(dashCharge.rectTransform, new Vector2(.5f, 0f), new Vector2(0f, 4f), new Vector2(106f, 3f));
        dashCharge.raycastTarget = false;
        dashPanel.gameObject.SetActive(false);
        dashState = 0;
    }

    private void UpdateDash()
    {
        if (dashPanel == null) return;
        Player local = Player.Local;
        int next = local == null || local.IsGrounded || !local.DashEnabled ? 0 : local.AirDashTick != 0 ? 2 : local.SharedDashReady ? 1 : 3;
        if (next == dashState) return;
        dashState = next;
        dashPanel.gameObject.SetActive(next != 0);
        if (next == 0) return;
        dashLabel.text = next == 1 ? "DASH READY" : next == 3 ? "CHARGED" : "DASH USED";
        dashLabel.color = next == 1 ? UITheme.HudAccent : UITheme.HudMuted;
        dashCharge.color = next != 2 ? UITheme.HudAccent : UITheme.HudTrack;
        dashCharge.rectTransform.sizeDelta = new Vector2(next != 2 ? 106f : 22f, 3f);
    }

    // Spawn protection: a compact shield card above the health panel
    private void BuildShield(Transform health)
    {
        Image panel = UITheme.StyleCombatPanel(UITheme.NewAnnounceCard("Shield", health, UITheme.Shield));
        shield = panel.rectTransform;
        UITheme.Place(shield, new Vector2(0f, 1f), new Vector2(0f, UITheme.HudGap), new Vector2(160f, 76f));
        shield.pivot = Vector2.zero;
        Image shieldIcon = UITheme.NewImage("Icon", shield, UITheme.Shield, 0f);
        shieldIcon.sprite = UITheme.ShieldIcon;
        shieldIcon.preserveAspect = true;
        UITheme.Place(shieldIcon.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(20f, 20f));
        Text caption = UITheme.CreateHudLabel(shield, "Caption", "SPAWN PROTECTION", UITheme.HudCaptionSize, UITheme.Shield, TextAnchor.MiddleCenter);
        UITheme.SetFont(caption, UITheme.FontRole.Data);
        UITheme.Row(caption.rectTransform, 30f, 18f);
        shieldText = UITheme.CreateHudLabel(shield, "Text", "", 20, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(shieldText, UITheme.FontRole.Data);
        UITheme.Row(shieldText.rectTransform, 48f, 22f);
        Image track = UITheme.NewImage("Time Remaining", shield, UITheme.HudTrack, 0f);
        UITheme.Place(track.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 3f), new Vector2(136f, 2f));
        shieldFill = UITheme.NewImage("Fill", track.transform, UITheme.Shield, 0f).rectTransform;
        UITheme.Place(shieldFill, new Vector2(0f, 0.5f), Vector2.zero, track.rectTransform.sizeDelta);
        shield.gameObject.SetActive(false);
    }

    private void BuildMeter(RectTransform ammo)
    {
        meter = new GameObject("Energy", typeof(RectTransform)).GetComponent<RectTransform>();
        meter.SetParent(ammo, false);
        UITheme.Place(meter, new Vector2(1f, 0f), new Vector2(-UITheme.HudPadding, UITheme.HudPadding), new Vector2(UITheme.HudInnerWidth, UITheme.HudBarHeight));

        // Swapping the cell: an accent bar sweeping across the whole meter, over the segments
        swapImage = UITheme.NewImage("Cell Swap", meter, UITheme.HudAccent, 0f);
        swapFill = swapImage.rectTransform;
        UITheme.Place(swapFill, Vector2.zero, Vector2.zero, meter.sizeDelta);
        swapFill.localScale = new Vector3(0f, 1f, 1f);
        swapImage.enabled = false;

        // What's stopping the gun, left of the shots left; the energy left in the top right corner
        statusText = UITheme.CreateHudLabel(ammo, "Status", "", UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.LowerLeft);
        UITheme.SetFont(statusText, UITheme.FontRole.Data);
        UITheme.Place(statusText.rectTransform, Vector2.zero, new Vector2(UITheme.HudPadding, UITheme.HudValueY + 8f), new Vector2(200f, 20f));
        energyText = UITheme.CreateHudLabel(ammo, "Energy Left", "", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.UpperRight);
        UITheme.SetFont(energyText, UITheme.FontRole.Data);
        UITheme.Place(energyText.rectTransform, new Vector2(1f, 1f), new Vector2(-138f, -13f), new Vector2(58f, 20f));
    }

    // Builds the meter's segments for a form: one per shot, or one smooth bar
    private void LayoutSegments(int count)
    {
        if (count == segmentCount || meter == null) return;
        segmentCount = count;
        int needed = Mathf.Max(1, count);
        float width = (UITheme.HudInnerWidth - SegmentGap * (needed - 1)) / needed;

        while (segmentTracks.Count < needed)
        {
            Image back = UITheme.NewImage("Segment", meter, UITheme.HudTrack, UITheme.HudMeterRadius);
            Image fill = UITheme.NewImage("Fill", back.transform, UITheme.HudText, UITheme.HudMeterRadius);
            segmentTracks.Add(back);
            segmentImages.Add(fill);
            segmentFills.Add(fill.rectTransform);
        }
        for (int i = 0; i < segmentTracks.Count; i++)
        {
            bool used = i < needed;
            segmentTracks[i].gameObject.SetActive(used);
            if (!used) continue;
            UITheme.Place(segmentTracks[i].rectTransform, Vector2.zero, new Vector2(i * (width + SegmentGap), 0f), new Vector2(width, UITheme.HudBarHeight));
            UITheme.Place(segmentFills[i], Vector2.zero, Vector2.zero, new Vector2(width, UITheme.HudBarHeight));
        }
        // The swap sweep stays on top
        swapFill.SetAsLastSibling();
    }

    private void BuildTicks(Transform crosshair)
    {
        ticks = new RectTransform[4];
        tickGraphics = new Graphic[4];
        for (int i = 0; i < 4; i++)
        {
            Image tick = UITheme.NewImage("Spread Tick " + i, crosshair, new Color(1f, 1f, 1f, 0.8f), 0f);
            UITheme.AddCombatOutline(tick);
            RectTransform rect = tick.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            // Up, right, down, left; the long side points away from the dot
            rect.sizeDelta = i % 2 == 0 ? new Vector2(2f, 8f) : new Vector2(8f, 2f);
            tick.canvasRenderer.SetAlpha(0f);
            ticks[i] = rect;
            tickGraphics[i] = tick;
        }
        // Under the hit marker
        foreach (RectTransform rect in ticks) rect.SetAsFirstSibling();
        gap = MinGap;
    }

    private void BuildHitMarker(Transform crosshair)
    {
        marks = new RectTransform[4];
        markImages = new Image[4];
        for (int i = 0; i < 4; i++)
        {
            Image mark = UITheme.NewImage("Hit Mark " + i, crosshair, Color.white, 0f);
            UITheme.AddCombatOutline(mark);
            RectTransform rect = mark.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            mark.enabled = false;
            marks[i] = rect;
            markImages[i] = mark;
        }
    }

    private void BuildKillConfirm(Transform crosshair)
    {
        killRing = UITheme.NewImage("Kill Ring", crosshair, Color.white, 0f);
        killRing.sprite = UITheme.Ring;
        killRing.type = Image.Type.Simple;
        UITheme.AddCombatOutline(killRing);
        RectTransform ringRect = killRing.rectTransform;
        ringRect.anchorMin = ringRect.anchorMax = ringRect.pivot = new Vector2(0.5f, 0.5f);
        ringRect.anchoredPosition = Vector2.zero;
        killRing.enabled = false;
        // Under the hit marker, over the spread ticks
        killRing.transform.SetSiblingIndex(4);

        // Two soft shadows keep the centre of the sight unobstructed.
        GameObject stampObject = new GameObject("Capshot Stamp", typeof(RectTransform), typeof(CanvasGroup));
        stamp = (RectTransform)stampObject.transform;
        stamp.SetParent(crosshair, false);
        UITheme.Place(stamp, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600f, 360f));
        stamp.SetAsFirstSibling();
        stampGroup = stampObject.GetComponent<CanvasGroup>();
        stampGroup.interactable = stampGroup.blocksRaycasts = false;
        UITheme.NewRadialShadow(stamp, new Vector2(0f, 109f), new Vector2(460f, 142f), .57f);
        UITheme.NewRadialShadow(stamp, new Vector2(0f, -104f), new Vector2(470f, 150f), .74f);

        // The three pieces retain the proportions of the original logo.
        GameObject head = new GameObject("Head", typeof(RectTransform), typeof(CanvasGroup));
        RectTransform headRect = (RectTransform)head.transform;
        headRect.SetParent(stamp, false);
        UITheme.Place(headRect, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600f, 360f));
        stampHead = head.GetComponent<CanvasGroup>();
        sparkleGroup = new GameObject("Sparkles", typeof(RectTransform)).GetComponent<RectTransform>();
        sparkleGroup.SetParent(headRect, false);
        UITheme.Place(sparkleGroup, new Vector2(.5f, .5f), new Vector2(0f, StampStarY), Vector2.zero);
        Sprite[] sprites = StampSparkleSprites();
        stampSmallStars = new RectTransform[2];
        float unit = StampTrioWidth / StampTrioSourceWidth;
        for (int i = 0; i < StampSparkleBounds.Length; i++)
        {
            Rect bounds = StampSparkleBounds[i];
            string name = i == 0 ? "Sparkle Left" : i == 1 ? "Sparkle" : "Sparkle Right";
            Image sparkle = UITheme.NewImage(name, sparkleGroup, Color.white, 0f);
            sparkle.sprite = sprites[i];
            sparkle.type = Image.Type.Simple;
            sparkle.preserveAspect = true;
            Vector2 position = new Vector2((bounds.center.x - StampTrioSourceWidth * 0.5f) * unit,
                (bounds.center.y - StampTrioSourceHeight * 0.5f) * unit);
            UITheme.Place(sparkle.rectTransform, new Vector2(0.5f, 0.5f), position, bounds.size * unit);
            if (i == 1) stampStar = sparkle.rectTransform;
            else stampSmallStars[i == 0 ? 0 : 1] = sparkle.rectTransform;
        }
        Text title = UITheme.NewAnnounceText("Title", headRect, 46, UITheme.Capshot, StampTitleY, 420f, true);
        title.text = "CAPSHOT!";
        UITheme.AddShadow(title, 0.8f);
        stampTitle = title.rectTransform;
        stampTitleText = title;

        // The reward has its own line so long names never shrink or displace it.
        GameObject details = new GameObject("Details", typeof(RectTransform), typeof(CanvasGroup));
        RectTransform detailsRect = (RectTransform)details.transform;
        detailsRect.SetParent(stamp, false);
        UITheme.Place(detailsRect, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(600f, 360f));
        stampDetails = details.GetComponent<CanvasGroup>();
        stampVictim = UITheme.NewAnnounceText("Victims", detailsRect, 22, UITheme.HudText, StampNamesY, 440f, true);
        stampVictim.supportRichText = true;
        stampVictim.horizontalOverflow = HorizontalWrapMode.Overflow;
        UITheme.AddShadow(stampVictim, .8f);
        stampReward = UITheme.NewAnnounceText("XP", detailsRect, 31, UITheme.HudText, StampRewardY, 260f, true);
        UITheme.AddShadow(stampReward, .8f);

        stampObject.SetActive(false);
    }

    private static Sprite[] StampSparkleSprites()
    {
        if (stampSparkleSprites != null) return stampSparkleSprites;
        Sprite trio = UITheme.SparkleTrio;
        if (trio == null)
        {
            Debug.LogError("Capshot sparkle trio is missing; using the single sparkle instead.");
            Sprite fallback = UITheme.Sparkle;
            return stampSparkleSprites = new[] { fallback, fallback, fallback };
        }

        stampSparkleSprites = new Sprite[StampSparkleBounds.Length];
        Rect textureRect = trio.textureRect;
        float scaleX = textureRect.width / StampTrioSourceWidth;
        float scaleY = textureRect.height / StampTrioSourceHeight;
        for (int i = 0; i < StampSparkleBounds.Length; i++)
        {
            Rect bounds = StampSparkleBounds[i];
            Rect slice = Rect.MinMaxRect(
                Mathf.Floor(textureRect.xMin + bounds.xMin * scaleX),
                Mathf.Floor(textureRect.yMin + bounds.yMin * scaleY),
                Mathf.Ceil(textureRect.xMin + bounds.xMax * scaleX),
                Mathf.Ceil(textureRect.yMin + bounds.yMax * scaleY));
            stampSparkleSprites[i] = Sprite.Create(trio.texture, slice, new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            stampSparkleSprites[i].name = "Capshot Sparkle " + i;
        }
        return stampSparkleSprites;
    }

    #endregion

    #region Static API

    // Every frame from the local player: health and maximum health. Draws the bar, the number, the
    // damage trail and the flash.
    public static void SetHealth(int health, int maxHealth)
    {
        if (Instance == null || maxHealth <= 0) return;
        Instance.OnHealth(Mathf.Max(0, health), maxHealth);
    }

    // The local player's body spawned: a fresh life, no trail or flash from the last one
    public static void NewLife()
    {
        if (Instance != null) Instance.ResetHealthState();
    }

    // Every frame from the local player: the spawn shield's seconds left (0 or less hides it)
    public static void SetProtection(float secondsLeft, float duration = 3f)
    {
        if (Instance == null || Instance.shield == null) return;
        HudFeedback hud = Instance;
        bool show = secondsLeft > 0f;
        if (hud.shield.gameObject.activeSelf != show) hud.shield.gameObject.SetActive(show);
        if (hud.protectedTint != show)
        {
            hud.protectedTint = show;
            SetColor(hud.barImage, hud.BarColor());
        }
        if (!show) { hud.shieldTenths = -1; return; }
        hud.shieldFill.localScale = new Vector3(Mathf.Clamp01(secondsLeft / Mathf.Max(duration, 0.01f)), 1f, 1f);
        // Round up so an active shield always shows time remaining.
        int tenths = Mathf.CeilToInt(secondsLeft * 10f);
        if (tenths == hud.shieldTenths) return;
        hud.shieldTenths = tenths;
        hud.shieldText.text = (tenths / 10f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s";
    }

    // The local player's gun changed form
    public static void SetWeapon(string name)
    {
        if (Instance == null || Instance.weaponName == null) return;
        string upper = string.IsNullOrEmpty(name) ? "" : name.ToUpperInvariant();
        if (Instance.formName == upper) return;
        Instance.formName = upper;
        Instance.weaponName.text = upper;
        Instance.weaponPop = 1f;
    }

    // Every frame from the local player's weapon: its forms (one slot each in the strip), which one is
    // equipped, and whether the player picks the form (not in Gun Game, where the ladder does). Acts
    // only on changes. Called every frame rather than once on spawning because the body can spawn
    // before the match has built the HUD (a client joining).
    public static void SyncWeapon(Gun[] loadout, bool canSwitch, int active)
    {
        if (Instance == null || loadout == null || loadout.Length == 0) return;
        HudFeedback hud = Instance;
        if (!ReferenceEquals(loadout, hud.shownLoadout) || canSwitch != hud.canSwitchForms)
        {
            hud.shownLoadout = loadout;
            hud.canSwitchForms = canSwitch;
            if (hud.strip != null) hud.BuildSlots(loadout, canSwitch);
        }
        active = Mathf.Clamp(active, 0, loadout.Length - 1);
        if (active != hud.activeSlot)
        {
            hud.activeSlot = active;
            hud.RefreshSlots();
            hud.stripActiveUntil = Time.unscaledTime + StripActiveTime;
        }
        string name = loadout[active] != null ? loadout[active].gunName : "";
        if (!ReferenceEquals(name, hud.rawFormName))
        {
            hud.rawFormName = name;
            SetWeapon(name);
        }
    }

    // Every frame from the local player's weapon: the energy and what the gun is busy with.
    // reloadProgress and morphProgress are 0 to 1, or below 0 when not swapping the cell or transforming.
    public static void SetGunState(Text count, float energy, float maxEnergy, float costPerShot, float reloadProgress, float morphProgress)
    {
        if (Instance == null) return;
        Instance.OnGunState(count, energy, maxEnergy, costPerShot, reloadProgress, morphProgress);
    }

    // Every frame from the local player's weapon: the spread as the gun uses it (see Weapon.CurrentBloom)
    // and how visible the crosshair is (the ticks fade out while aiming down the sights)
    public static void SetSpread(float bloom, float alpha)
    {
        if (Instance == null || Instance.ticks == null) return;
        Instance.crosshairFrame = Time.frameCount;
        Instance.targetGap = Instance.SpreadToPixels(bloom);
        Instance.tickAlpha = alpha;
    }

    // Keep secondary touch hints quiet for a short time after the last exchange.
    private float combatUntil;
    internal static bool RecentCombat => Instance != null && Time.unscaledTime < Instance.combatUntil;
    internal static void NoteCombat()
    {
        if (Instance != null) Instance.combatUntil = Time.unscaledTime + 2.25f;
    }

    public static void Fired() => Fired(5f);

    // ...with the ticks jumping out 'amount' pixels (each gun form's Gun.crosshairKick)
    public static void Fired(float amount)
    {
        if (Instance == null) return;
        NoteCombat();
        Instance.kick = Mathf.Min(Instance.kick + amount, Mathf.Max(14f, amount));
    }

    // Shows the hit marker for this frame's strongest confirmed hit (FeedbackUI merges them).
    // strength is the hit's share of the target's health, 0 to 1: a bigger hit makes a bigger marker
    // that holds a little longer, so machine gun hits tick and a sniper round lands.
    public static void HitMarker(HudRules.HitTier tier, float strength)
    {
        // Not while the HUD is hidden (dead): it would freeze and play on the next spawn
        if (Instance == null || Instance.marks == null || !Instance.isActiveAndEnabled) return;
        NoteCombat();
        HudFeedback hud = Instance;
        if (tier != HudRules.HitTier.Shield)
        {
            hud.impactAge = 0f;
            hud.impactStrength = Mathf.Clamp01(strength);
        }
        if (hud.markTime >= 0f && tier < hud.markTier)
        {
            MarkStyle active = hud.StyleFor(hud.markTier, hud.markStrength);
            if (hud.markTime < active.pop + active.hold) return;
        }
        hud.markTier = tier;
        hud.markStrength = Mathf.Clamp01(strength);
        hud.markTime = 0f;
    }

    // A kill adds the ring, a cap shot kill the Capshot stamp as well (from
    // FeedbackUI, with the marker). A stamp already showing isn't restarted: it holds on, keeping the
    // details it has (the kill feed can name the victim before the confirmation's frame).
    public static void Confirmed(bool headshot, bool killed, bool snatch = false)
    {
        if (Instance == null || !killed || !Instance.isActiveAndEnabled) return;
        HudFeedback hud = Instance;
        if (hud.killRing != null && (headshot || hud.stampTime < 0f || hud.killRingTime < 0f))
        {
            hud.killRing.color = headshot ? UITheme.Capshot : UITheme.HudAccent;
            hud.killRing.enabled = true;
            hud.killRing.canvasRenderer.SetAlpha(1f);
            hud.killRingTime = 0f;
        }
        if (headshot && hud.stamp != null) hud.ShowStamp(snatch);
    }

    // The feed supplies the names and actual reward. It can arrive before confirmation
    // or be the only notification after a trade.
    public static bool CapshotNamed(string victimName, int xp, bool snatch = false)
    {
        if (Instance == null || !Instance.isActiveAndEnabled || Instance.stamp == null) return false;
        Instance.ShowStamp(snatch);
        // Count named results only. Confirmations can precede or follow the feed.
        if (!snatch)
        {
            Instance.stampCapshots++;
            if (Instance.stampCapshots > 1) Instance.chainAge = 0f;
            if (Instance.stampTitleText != null)
                Instance.stampTitleText.text = Instance.stampCapshots == 1 ? "CAPSHOT!" : $"CAPSHOT!  x{Instance.stampCapshots}";
        }
        if (victimName != null) Instance.AddStampKill(victimName, xp, signature: true);
        return true;
    }

    internal static void ResetOutbreakChain()
    {
        if (!CapshotShowing || Instance.stampCapshots == 0) return;
        Instance.stampCapshots = 0;
        Instance.chainAge = -1f;
        if (Instance.stampTitleText != null) Instance.stampTitleText.text = "CAPSHOT!";
        Instance.RefreshStampDetails();
    }

    // Outbreak's host counts chains across a longer window than the local stamp.
    internal static bool ShowChainReward(int chain, int scrap, float window)
    {
        if (!CapshotShowing || Instance.stampTitleText == null) return false;
        Instance.stampCapshots = chain;
        Instance.chainAge = 0f;
        Instance.stampTitleText.text = $"CAPSHOT!  x{chain}";
        Instance.stampReward.text = $"+{scrap} SCRAP  ·  {window:0}s";
        Instance.detailsTime = 0f;
        Instance.LayoutStamp();
        return true;
    }

    // An ordinary kill while the Capshot stamp is up joins its details (the stamp takes priority over
    // the elimination line). False when no stamp is showing.
    public static bool JoinCapshot(string victimName, int xp)
    {
        if (Instance == null || !Instance.isActiveAndEnabled || !Instance.StampShowing) return false;
        Instance.ShowStamp();
        Instance.AddStampKill(victimName, xp);
        return true;
    }

    // The match is ending: no combat feedback left over the final replay and results
    public static void ClearCombat()
    {
        if (Instance != null) Instance.ClearCombatMarks();
    }

    private bool StampShowing => stampTime >= 0f && stampTime < StampHoldUntil;
    // The Capshot stamp is on screen: it takes priority over the elimination line (FeedbackUI)
    public static bool CapshotShowing => Instance != null && Instance.isActiveAndEnabled && Instance.stampTime >= 0f;
    // Still holding (not yet fading): a kill's callout waits for this to end (HudAttention.WaitsForCapshot)
    internal static bool CapshotHolding => Instance != null && Instance.isActiveAndEnabled && Instance.StampShowing;

    // Starts the stamp, or keeps one already showing up for the full hold (without popping it in again)
    private void ShowStamp(bool snatch = false)
    {
        // A snatch titles the stamp it starts or joins; a capshot only one it starts
        if (stampTitleText != null && (snatch || !StampShowing))
        {
            stampTitleText.text = snatch ? "CAP SNATCHED!" : "CAPSHOT!";
            if (StampShowing) LayoutStamp();
        }
        if (StampShowing)
        {
            stampTime = Mathf.Min(stampTime, StampEnter);
            return;
        }
        FeedbackUI.TakeEliminations(out stampNames, out compactStampName, out stampKills, out stampXpTotal);
        stampCapshots = 0;
        splitStamp = NeedsSplitStamp();
        detailsTime = chainAge = -1f;
        stampDetails.alpha = 0f;
        stampTime = 0f;
        stampGroup.alpha = 1f;
        stampHead.alpha = 0f;
        stamp.gameObject.SetActive(true);
        if (stampKills > 0) RefreshStampDetails();
        else LayoutStamp();
    }

    private void AddStampKill(string victimName, int xp, bool signature = false)
    {
        stampKills++;
        string name = TextRules.Escape(TextRules.Truncate(string.IsNullOrEmpty(victimName) ? "PLAYER" : victimName, StampNameLength));
        string muted = UITheme.Hex(UITheme.HudMuted);
        if (signature || stampKills == 1) compactStampName = name;
        if (stampKills == 1) stampNames = name;
        else if (stampKills <= 3) stampNames += $"<color={muted}>  ·  </color>" + name;
        stampXpTotal += Mathf.Max(0, xp);
        RefreshStampDetails();
    }

    private void RefreshStampDetails()
    {
        stampReward.text = stampXpTotal > 0 ? $"+{stampXpTotal} XP" : "";
        LayoutStamp();
        detailsTime = 0f;
    }

    // Include the target radius before the visible spread finishes easing out.
    internal static bool SpreadReaches(float distance) =>
        Instance != null && Instance.isActiveAndEnabled && Instance.TicksReach(distance);

    private bool NeedsSplitStamp() => Manager.CaptureStatusHeight > 0f || FeedbackUI.ObjectiveBelowSight ||
        TicksReach(-StampTitleY - stampTitle.sizeDelta.y * .55f);

    private bool TicksReach(float distance)
    {
        if (!showTicks || tickAlpha <= 0f || crosshairFrame < Time.frameCount - 1) return false;
        float radius = dynamicTicks ? Mathf.Max(gap, targetGap) + kick : MinGap;
        float edge = radius + 4f + extraGap + 4f * crosshairSize;
        return edge + 3f >= distance;
    }

    // Reserve the widest animation frame and leave a clear lane for the vertical ticks.
    private float FitStampLabel(Text label, float available, float peak, float normalY, float splitY, float side)
    {
        float width = Mathf.Max(1f, label.preferredWidth * peak);
        float scale = Mathf.Min(1f, available / width);
        label.rectTransform.anchoredPosition = splitStamp
            ? new Vector2(side * (12f + width * scale * .5f), splitY)
            : new Vector2(0f, normalY);
        return scale;
    }

    private void LayoutStamp()
    {
        // Safe areas can be asymmetric. Keep both sides within the shorter distance to an edge.
        float width = canvasRect != null ? canvasRect.rect.width : 640f;
        if (hudRect != null && crosshairRect != null && hudRect.rect.width > 0f)
            width = Mathf.Min(width, hudRect.rect.width - 2f * Mathf.Abs(crosshairRect.anchoredPosition.x));
        width = Mathf.Clamp(width - 32f, 160f, 440f);
        float available = splitStamp ? width * .5f - 12f : width;
        stampVictim.rectTransform.sizeDelta = new Vector2(available, 32f);
        stampVictim.text = stampNames;
        if (stampKills > 3 || (stampKills > 1 && stampVictim.preferredWidth > available))
            stampVictim.text = $"{compactStampName}  +{stampKills - 1}";

        float logoScale = splitStamp ? Mathf.Min(.85f, available / (StampTrioWidth * 1.2f)) : 1f;
        sparkleGroup.localScale = Vector3.one * logoScale;
        sparkleGroup.anchoredPosition = splitStamp
            ? new Vector2(-12f - StampTrioWidth * logoScale * .5f, 80f)
            : new Vector2(0f, StampStarY);
        // A long callsign can shrink below 13 units in a split column. Give it a full
        // row beyond the spread ticks without moving the sparkle or the XP.
        float nameScale = FitStampLabel(stampVictim, available, 1f, StampNamesY, 80f, 1f);
        if (splitStamp && nameScale * stampVictim.fontSize < 13f)
        {
            stampVictim.rectTransform.anchoredPosition = new Vector2(0f, 152f);
            nameScale = Mathf.Min(1f, width / Mathf.Max(1f, stampVictim.preferredWidth));
        }
        stampVictim.rectTransform.localScale = Vector3.one * nameScale;
        stampTitleScale = FitStampLabel(stampTitleText, available, 1.1f, StampTitleY, -70f, -1f);
        stampRewardScale = FitStampLabel(stampReward, available, 1.12f, StampRewardY, -70f, 1f);
    }

    // Whether decorative motion (pops, pulses, sparkles) plays: off with reduced motion
    public static bool DecorativeMotion => !GameSettings.ReducedMotion;

    #endregion

    #region Health

    private void OnHealth(int health, int maxHealth)
    {
        if (health == shownHealth && maxHealth == shownMax) return;
        float ratio = Mathf.Clamp01((float)health / maxHealth);
        // The first reading of a life (or a new maximum) is fresh: no trail, flash or pulse
        bool fresh = shownHealth < 0 || maxHealth != shownMax;

        if (!fresh && health < shownHealth)
        {
            // Hurt: the trail stays where the bar was, then drains
            chipRatio = Mathf.Max(chipRatio, barRatio);
            chipHoldUntil = Time.time + ChipHold;
            hitFlash = 1f;
        }
        else
        {
            // Regenerating gives the number a small pulse
            if (!fresh && health > shownHealth) healPulse = 1f;
            chipRatio = ratio;
        }

        shownHealth = health;
        shownMax = maxHealth;
        barRatio = ratio;
        SetScaleX(bar, ratio);
        SetColor(barImage, BarColor());
        if (value != null)
        {
            value.text = health + $"<size={Mathf.RoundToInt(value.fontSize * 0.43f)}><color={UITheme.Hex(UITheme.HudMuted)}> / {maxHealth} HP</color></size>";
        }
    }

    private void UpdateHealth(float dt)
    {
        if (chip != null)
        {
            if (Time.time >= chipHoldUntil) chipRatio = Mathf.MoveTowards(chipRatio, barRatio, ChipDrain * dt);
            chipRatio = Mathf.Max(chipRatio, barRatio);
            SetScaleX(chip, chipRatio);
            chipImage.enabled = chipRatio > barRatio + 0.001f;
        }
        if (value == null) return;
        Color healthColor = UITheme.HealthTextColor(barRatio);
        if (hitFlash > 0f || healPulse > 0f || value.rectTransform.localScale.x != 1f)
        {
            hitFlash = Mathf.Max(0f, hitFlash - dt / FlashTime);
            healPulse = Mathf.Max(0f, healPulse - dt / 0.4f);
            float f = hitFlash * hitFlash;
            float h = healPulse * healPulse;
            // Regenerating: the bar glows a lighter mint on each step back up
            SetColor(barImage, Color.Lerp(BarColor(), Color.white, .35f * h));
            if (track != null) track.color = Color.Lerp(trackColor, TrackHit, f);
            value.color = Color.Lerp(healthColor, UITheme.Danger, f);
            value.rectTransform.localScale = DecorativeMotion ? Vector3.one * (1f + 0.08f * f + 0.04f * h) : Vector3.one;
        }
        else
        {
            value.color = healthColor;
        }
    }

    #endregion

    private Color BarColor() => protectedTint ? UITheme.Shield : UITheme.HealthColor(barRatio);

    #region Weapon

    private void OnGunState(Text count, float energy, float maxEnergy, float cost, float reload, float morph)
    {
        if (count == null) count = ammoText;
        int shots = GunEnergy.ShotsLeft(energy, cost);
        int full = GunEnergy.ShotsLeft(maxEnergy, cost);
        bool canAfford = GunEnergy.CanFire(energy, cost);

        // Shots left large; shots in a full cell smaller and muted. Amber at a quarter of the cell or
        // less, red when there isn't a shot left. Rebuilt only when it changes.
        Color countColor = !canAfford ? UITheme.Danger : shots * 4 <= full ? UITheme.Warning : UITheme.HudText;
        if (count != null && (shots != shownShots || full != shownFull || countColor != shownCountColor))
        {
            shownShots = shots;
            shownFull = full;
            shownCountColor = countColor;
            count.supportRichText = true;
            count.color = countColor;
            count.text = shots.ToString("d2") + $"<size={Mathf.RoundToInt(count.fontSize * 0.38f)}><color={UITheme.Hex(UITheme.HudMuted)}> / " + full.ToString("d2") + "</color></size>";
        }

        // The meter
        LayoutSegments(HudRules.EnergySegments(maxEnergy, cost));
        if (meter != null)
        {
            bool swapping = reload >= 0f;
            swapImage.enabled = swapping;
            if (swapping) SetScaleX(swapFill, reload);
            // Full segments in the count's colour: white, amber when low, red when empty
            Color lit = countColor;
            if (segmentCount <= 0)
            {
                float fill = swapping ? 0f : maxEnergy > 0f ? Mathf.Clamp01(energy / maxEnergy) : 1f;
                SetScaleX(segmentFills[0], fill);
                SetColor(segmentImages[0], lit);
            }
            else
            {
                for (int i = 0; i < segmentCount; i++)
                {
                    float fill = swapping ? 0f : HudRules.SegmentFill(energy, cost, i);
                    SetScaleX(segmentFills[i], fill);
                    // A segment still refilling is drawn faint: that shot isn't ready yet
                    SetColor(segmentImages[i], fill >= 1f ? lit : UITheme.HudFaint);
                }
            }
        }

        // What's stopping the gun, on its own line (the form's name stays up): rewritten only when it
        // changes, so transforming doesn't build a string every frame
        int status = reload >= 0f ? StatusSwapping : morph >= 0f ? StatusTransforming : !canAfford ? StatusEmpty :
            TouchControls.UsingTouch && shots * 4 <= full ? StatusLow : StatusNone;
        if (statusText != null && (status != shownStatus || (status == StatusTransforming && !ReferenceEquals(formName, shownStatusForm))))
        {
            shownStatus = status;
            shownStatusForm = formName;
            switch (status)
            {
                case StatusSwapping: statusText.text = "SWAPPING CELL"; statusText.color = UITheme.HudText; break;
                // While transforming the equipped form is already the one it's becoming
                case StatusTransforming: statusText.text = "TRANSFORMING  \u203A  " + formName; statusText.color = UITheme.HudAccent; break;
                case StatusLow: statusText.text = "LOW ENERGY"; statusText.color = UITheme.Warning; break;
                case StatusEmpty: statusText.text = "NO ENERGY"; statusText.color = UITheme.Danger; break;
                default: statusText.text = ""; break;
            }
        }
        if (energyText != null)
        {
            int percent = maxEnergy > 0f ? Mathf.RoundToInt(Mathf.Clamp01(energy / maxEnergy) * 100f) : 100;
            if (percent != shownEnergy)
            {
                shownEnergy = percent;
                energyText.text = percent + "%";
            }
        }

        // The change of form fills in under the slot it's becoming
        if (!Mathf.Approximately(morph, morphShown))
        {
            morphShown = morph;
            RefreshSlots();
            stripActiveUntil = Time.unscaledTime + StripActiveTime;
        }
    }

    private void UpdateWeapon(float dt)
    {
        if (weaponName == null) return;
        // The form's name pops white when it changes
        weaponPop = Mathf.Max(0f, weaponPop - dt / 0.35f);
        float p = weaponPop * weaponPop;
        // Written only when they change: an idle label leaves the canvas alone
        Vector3 scale = DecorativeMotion ? Vector3.one * (1f + 0.12f * p) : Vector3.one;
        if (weaponName.rectTransform.localScale != scale) weaponName.rectTransform.localScale = scale;
        SetColor(weaponName, Color.Lerp(UITheme.HudAccent, Color.white, p));

        // The touch controls cover the bottom right: there the SWAP button takes the strip's place
        if (strip != null)
        {
            bool show = slots.Count > 0 && !TouchControls.UsingTouch;
            if (strip.gameObject.activeSelf != show) strip.gameObject.SetActive(show);
            if (stripGroup == null)
            {
                stripGroup = strip.GetComponent<CanvasGroup>();
                if (stripGroup == null) stripGroup = strip.gameObject.AddComponent<CanvasGroup>();
                stripGroup.interactable = stripGroup.blocksRaycasts = false;
            }
            float target = Time.unscaledTime < stripActiveUntil ? 1f : StripIdleAlpha;
            if (stripGroup.alpha != target)
                stripGroup.alpha = DecorativeMotion ? Mathf.MoveTowards(stripGroup.alpha, target, dt * 3f) : target;
        }
    }

    private void BuildSlots(Gun[] loadout, bool canSwitch)
    {
        canSwitchForms = canSwitch;
        if (slots.Count != loadout.Length)
        {
            // The prefab's own children (and the old icon column) give way to the strip
            for (int i = strip.childCount - 1; i >= 0; i--) Destroy(strip.GetChild(i).gameObject);
            slots.Clear();
            float width = (UITheme.HudClusterWidth - UITheme.HudGap * (loadout.Length - 1)) / Mathf.Max(1, loadout.Length);
            for (int i = 0; i < loadout.Length; i++) slots.Add(NewSlot(i, width));
        }
        for (int i = 0; i < loadout.Length; i++)
        {
            Gun gun = loadout[i];
            slots[i].icon.sprite = gun != null ? IconFor(gun.image) : null;
            slots[i].icon.enabled = slots[i].icon.sprite != null;
            slots[i].root.name = "Slot " + (i + 1) + (gun != null ? " " + gun.gunName : "");
        }
        RefreshSlots();
    }

    private Slot NewSlot(int index, float width)
    {
        Slot slot = new Slot();
        slot.plate = UITheme.NewImage("Slot " + (index + 1), strip, UITheme.HudPlate, UITheme.HudPanelRadius);
        slot.root = slot.plate.rectTransform;
        UITheme.Place(slot.root, Vector2.zero, new Vector2(index * (width + UITheme.HudGap), 0f), new Vector2(width, UITheme.FormSlotHeight));

        slot.icon = UITheme.NewImage("Icon", slot.root, Color.white, 0f);
        slot.icon.preserveAspect = true;
        RectTransform iconRect = slot.icon.rectTransform;
        iconRect.anchorMin = Vector2.zero;
        iconRect.anchorMax = Vector2.one;
        iconRect.offsetMin = new Vector2(18f, 7f);
        iconRect.offsetMax = new Vector2(-6f, -5f);
        // A dark edge so the icons still read over sky and bright walls
        Outline edge = slot.icon.gameObject.AddComponent<Outline>();
        edge.effectColor = new Color(0f, 0f, 0f, 0.5f);
        edge.effectDistance = new Vector2(1f, -1f);

        // The key in the top left corner (the number keys; a controller's bumpers step through them)
        slot.key = UITheme.NewText("Key", slot.root, UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.UpperLeft);
        slot.key.rectTransform.offsetMin = new Vector2(6f, 0f);
        slot.key.rectTransform.offsetMax = new Vector2(0f, -3f);
        slot.key.text = (index + 1).ToString();

        slot.underline = UITheme.NewImage("Active", slot.root, UITheme.HudAccent, 1f);
        UITheme.Place(slot.underline.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 2f), new Vector2(width - 16f, 3f));

        slot.progress = UITheme.NewImage("Transform", slot.root, UITheme.HudAccent, 0f);
        UITheme.Place(slot.progress.rectTransform, Vector2.zero, new Vector2(8f, 2f), new Vector2(width - 16f, 3f));
        slot.progress.enabled = false;
        return slot;
    }

    // Active: lit and underlined (while transforming, the underline fills in instead). Available:
    // dimmed. Unavailable (Gun Game: the ladder picks): faint, without its key.
    private void RefreshSlots()
    {
        bool morphing = morphShown >= 0f;
        for (int i = 0; i < slots.Count; i++)
        {
            Slot slot = slots[i];
            bool active = i == activeSlot;
            bool available = canSwitchForms || active;
            SetColor(slot.plate, active ? SlotSelected : UITheme.HudPlate);
            SetColor(slot.icon, new Color(1f, 1f, 1f, active ? 0.95f : available ? 0.6f : 0.15f));
            if (slot.key.enabled != available) slot.key.enabled = available;
            SetColor(slot.key, active ? UITheme.HudText : UITheme.HudMuted);
            bool underline = active && !morphing;
            if (slot.underline.enabled != underline) slot.underline.enabled = underline;
            bool progress = active && morphing;
            if (slot.progress.enabled != progress) slot.progress.enabled = progress;
            if (progress) SetScaleX(slot.progress.rectTransform, morphShown);
        }
    }

    public static Sprite IconFor(Texture2D texture)
    {
        if (texture == null) return null;
        if (iconSprites.TryGetValue(texture, out Sprite sprite) && sprite != null) return sprite;
        sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100);
        iconSprites[texture] = sprite;
        return sprite;
    }

    #endregion

    #region Crosshair

    // The crosshair as the settings have it: colour, size, the dot, the spread ticks (following the
    // spread or not, their gap and thickness) and the outline
    private void ApplyCrosshairSettings()
    {
        crosshairColour = GameSettings.CrosshairColour;
        crosshairSize = GameSettings.CrosshairSize;
        showTicks = GameSettings.CrosshairTicks;
        dynamicTicks = GameSettings.CrosshairDynamic;
        extraGap = GameSettings.CrosshairGap;
        bool outline = GameSettings.CrosshairOutline;
        if (dot != null)
        {
            dot.enabled = GameSettings.CrosshairDot;
            dot.color = crosshairColour;
            dot.rectTransform.sizeDelta = Vector2.one * Mathf.Round(6f * crosshairSize);
            SetOutline(dot, outline);
        }
        if (ticks != null)
        {
            float length = Mathf.Round(8f * crosshairSize);
            float width = Mathf.Max(1f, Mathf.Round(GameSettings.CrosshairThickness * crosshairSize));
            for (int i = 0; i < ticks.Length; i++)
            {
                ticks[i].sizeDelta = i % 2 == 0 ? new Vector2(width, length) : new Vector2(length, width);
                tickGraphics[i].color = crosshairColour;
                SetOutline(tickGraphics[i], outline);
            }
        }
    }

    private static void SetOutline(Graphic graphic, bool on)
    {
        Outline outline = graphic.GetComponent<Outline>();
        if (outline != null) outline.enabled = on;
    }

    // Reserve the maximum footprint including margins, even while editing outside a match.
    internal const float HealthRight = .31f, AmmoHalfWidth = .14f, PanelTop = .17f;

    // The HUD as the settings have it: the clusters scaled round their own corners (never the canvas,
    // so the crosshair and its spread stay true), the form strip moved up to stay above the scaled
    // weapon panel, and the panels' opacity. With the touch controls in use the clusters shrink and
    // the weapon cluster moves to the bottom centre, clear of the buttons (HudRules.ClusterScale).
    private void ApplyHudSettings()
    {
        appliedTouch = TouchControls.UsingTouch;
        float s = HudRules.ClusterScale(GameSettings.HudScale, appliedTouch);
        if (appliedTouch && hudRect != null)
        {
            Vector2 area = hudRect.rect.size;
            float width = Mathf.Min(area.x * (2f * AmmoHalfWidth), area.x * HealthRight - 16f);
            float height = Mathf.Min(area.y * .15f, area.y * PanelTop - 8f);
            float fit = Mathf.Max(0f, Mathf.Min(width / UITheme.HudClusterWidth, height / UITheme.HudClusterHeight));
            s = Mathf.Min(fit, Mathf.Min(s, HudRules.TouchSideHudScale(area.x, area.y)) * TouchControls.HudFactor);
        }
        Vector3 scale = new Vector3(s, s, 1f);
        if (healthRoot != null)
        {
            healthRoot.localScale = scale;
            healthRoot.anchoredPosition = appliedTouch ? new Vector2(16f, 8f) : Vector2.one * UITheme.HudMargin;
        }
        if (ammoRoot != null)
        {
            ammoRoot.localScale = scale;
            if (appliedTouch) UITheme.Place(ammoRoot, new Vector2(0.5f, 0f), new Vector2(0f, 8f), ammoRoot.sizeDelta);
            else UITheme.Place(ammoRoot, new Vector2(1f, 0f), new Vector2(-UITheme.HudMargin, UITheme.HudMargin), ammoRoot.sizeDelta);
        }
        if (strip != null)
        {
            strip.localScale = scale;
            strip.anchoredPosition = new Vector2(strip.anchoredPosition.x, UITheme.HudMargin + UITheme.FormStripY * s);
        }
        UITheme.SetHudPanelOpacity(GameSettings.HudOpacity);
    }

    // The spread's reach on screen, in canvas units. The shot's direction is forward * 1000 plus up
    // to 'bloom' sideways (Weapon.Fire), so tan(angle) = bloom / 1000.
    private float SpreadToPixels(float bloom)
    {
        Camera cam = Manager.ViewCamera;
        float fov = cam != null ? cam.fieldOfView : 70f;
        float halfHeight = canvasRect != null ? canvasRect.rect.height * 0.5f : 540f;
        float pixels = bloom / 1000f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * halfHeight;
        return Mathf.Clamp(MinGap + pixels, MinGap, MaxGap);
    }

    private float ImpactPulse() =>
        impactAge < ImpactDuration && DecorativeMotion && GameSettings.HudAnimations
            ? (1f - impactAge / ImpactDuration) * Mathf.Lerp(.24f, .5f, impactStrength) : 0f;

    private void UpdateCrosshair(float dt)
    {
        // Spread ticks: hidden when no gun has fed them this frame (dead, no body)
        if (ticks != null)
        {
            bool live = crosshairFrame >= Time.frameCount - 1;
            kick = Mathf.MoveTowards(kick, 0f, dt * 40f);
            gap = Mathf.Lerp(gap, targetGap, 1f - Mathf.Exp(-dt * 14f));
            float distance = (dynamicTicks ? gap + kick : MinGap) + 4f + extraGap;
            float alpha = live && showTicks ? tickAlpha : 0f;
            // Thicken the reticle briefly without moving its aim point or changing spread.
            float pulse = ImpactPulse();
            Vector3 dotScale = Vector3.one * (1f + pulse * .5f);
            if (dot != null && dot.rectTransform.localScale != dotScale) dot.rectTransform.localScale = dotScale;
            for (int i = 0; i < ticks.Length; i++)
            {
                Vector2 direction = i == 0 ? Vector2.up : i == 1 ? Vector2.right : i == 2 ? Vector2.down : Vector2.left;
                Vector2 position = direction * distance;
                if (ticks[i].anchoredPosition != position) ticks[i].anchoredPosition = position;
                Vector3 scale = i % 2 == 0 ? new Vector3(1f + pulse, 1f, 1f) : new Vector3(1f, 1f + pulse, 1f);
                if (ticks[i].localScale != scale) ticks[i].localScale = scale;
                tickGraphics[i].canvasRenderer.SetAlpha(alpha);
            }
        }

        UpdateHitMarker(dt);
        if (impactAge < ImpactDuration) impactAge += dt;

        // The kill ring grows out and fades
        if (killRingTime >= 0f && killRing != null)
        {
            killRingTime += dt;
            float k = Mathf.Clamp01(killRingTime / KillRingTime);
            float ease = 1f - (1f - k) * (1f - k);
            float size = DecorativeMotion && GameSettings.HudAnimations ? Mathf.Lerp(24f, markTier == HudRules.HitTier.CapshotKill ? 84f : 68f, ease) : 48f;
            killRing.rectTransform.sizeDelta = new Vector2(size, size);
            killRing.canvasRenderer.SetAlpha(1f - k);
            if (k >= 1f)
            {
                killRing.enabled = false;
                killRingTime = -1f;
            }
        }

        UpdateStamp(dt);
    }

    // The Capshot sequence: the head popping in, the details fading in when named,
    // the hold and the fade. With reduced motion or HUD animations off, everything fades instead of scaling.
    private void UpdateStamp(float dt)
    {
        bool motion = DecorativeMotion && GameSettings.HudAnimations;
        if (stampTime < 0f || stamp == null) return;
        // Stay split for this stamp so the layout never oscillates with recoil.
        if (!splitStamp && NeedsSplitStamp())
        {
            splitStamp = true;
            LayoutStamp();
        }
        stampTime += dt;
        float t = stampTime;

        float enter = Mathf.Clamp01(t / StampEnter);
        float ease = 1f - Mathf.Pow(1f - enter, 3f);
        stampHead.alpha = ease;
        // The big sparkle overshoots and turns into place; CAPSHOT! settles from 110%
        float pop = enter < 0.6f ? Mathf.Lerp(0.2f, 1.15f, enter / 0.6f) : Mathf.Lerp(1.15f, 1f, (enter - 0.6f) / 0.4f);
        // Pulse only on a new named Capshot, never on its companion hit RPC.
        float chain = 0f;
        if (chainAge >= 0f)
        {
            chainAge += dt;
            if (chainAge >= .22f) chainAge = -1f;
            else if (motion) chain = Mathf.Sin(Mathf.PI * chainAge / .22f);
        }
        stampStar.localScale = Vector3.one * (motion ? Mathf.Min(1.25f, pop + .25f * chain * enter) : 1f);
        stampStar.localEulerAngles = new Vector3(0f, 0f, motion ? Mathf.Lerp(-45f, 0f, ease) : 0f);
        float titlePop = Mathf.Max(1f - ease, chain);
        stampTitle.localScale = Vector3.one * stampTitleScale * (motion ? 1f + .1f * titlePop : 1f);
        for (int i = 0; i < stampSmallStars.Length; i++)
        {
            float twinkle = motion ? ease * (1f + 0.18f * Mathf.Sin(t * 11f + i * 2.1f)) : 1f;
            stampSmallStars[i].localScale = Vector3.one * twinkle;
        }

        if (detailsTime >= 0f)
        {
            detailsTime += dt;
            stampDetails.alpha = stampKills > 1 ? 1f : Mathf.Clamp01(detailsTime / .1f);
            float pulse = motion ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(detailsTime / .2f)) : 0f;
            stampReward.rectTransform.localScale = Vector3.one * stampRewardScale * (1f + pulse * .12f);
        }

        stampGroup.alpha = t < StampHoldUntil ? 1f : 1f - (t - StampHoldUntil) / StampFade;
        if (t >= StampHoldUntil + StampFade) HideStamp();
    }

    // How each tier looks: tick length and width, how far out from the centre, how far it drifts out
    // over its life (kills spread), and how long it pops in, holds and fades
    private struct MarkStyle
    {
        public Color color;
        public float length, width, distance, drift, pop, hold, fade;
    }

    private MarkStyle StyleFor(HudRules.HitTier tier, float strength)
    {
        switch (tier)
        {
            case HudRules.HitTier.Shield:
                return new MarkStyle { color = UITheme.Shield, length = 6f, width = 2f, distance = 8f, drift = 0f, pop = 0.04f, hold = 0.1f, fade = 0.2f };
            case HudRules.HitTier.Head:
                return new MarkStyle { color = new Color(1f, 0.72f, 0.3f), length = 18f, width = 3f, distance = 11f, drift = 0f, pop = 0.06f, hold = Mathf.Lerp(0.15f, 0.26f, strength), fade = 0.15f };
            case HudRules.HitTier.Kill:
                return new MarkStyle { color = UITheme.HudAccent, length = 14f, width = 3.5f, distance = 10f, drift = 7f, pop = 0.07f, hold = 0.3f, fade = 0.25f };
            case HudRules.HitTier.CapshotKill:
                return new MarkStyle { color = UITheme.Capshot, length = 21f, width = 4f, distance = 12f, drift = 11f, pop = 0.06f, hold = 0.45f, fade = 0.3f };
            default:
                return new MarkStyle { color = Color.white, length = Mathf.Lerp(8f, 13f, strength), width = Mathf.Lerp(2f, 3f, strength), distance = 9f, drift = 0f, pop = 0.05f, hold = Mathf.Lerp(0.05f, 0.16f, strength), fade = 0.12f };
        }
    }

    private void UpdateHitMarker(float dt)
    {
        if (markTime < 0f || marks == null) return;
        markTime += dt;
        MarkStyle style = StyleFor(markTier, markStrength);
        float life = style.pop + style.hold + style.fade;
        if (markTime >= life)
        {
            markTime = -1f;
            for (int i = 0; i < marks.Length; i++) markImages[i].enabled = false;
            return;
        }

        // Snaps in from a little further out, then (for kills) drifts slowly outwards
        float pop = Mathf.Clamp01(markTime / style.pop);
        float snap = 1f - (1f - pop) * (1f - pop) * (1f - pop);
        bool animate = DecorativeMotion && GameSettings.HudAnimations;
        float distance = style.distance;
        if (animate) distance += Mathf.Lerp(4f, 9f, markStrength) * (1f - snap) + style.drift * Mathf.Clamp01(markTime / life);
        float width = style.width * (1f + ImpactPulse());
        bool diamond = markTier == HudRules.HitTier.Head;
        float alpha = markTime < style.pop + style.hold ? 1f : 1f - (markTime - style.pop - style.hold) / style.fade;
        for (int i = 0; i < marks.Length; i++)
        {
            float angle = (45f - 90f * i) * Mathf.Deg2Rad;
            Vector2 direction = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            marks[i].sizeDelta = new Vector2(width, style.length);
            // Head hits turn the ticks across the diagonals to form a diamond. Other tiers radiate out.
            float rotation = -45f - 90f * i + (diamond ? 90f : 0f);
            marks[i].localEulerAngles = new Vector3(0f, 0f, rotation);
            marks[i].anchoredPosition = direction * (diamond ? distance : distance + style.length / 2f);
            markImages[i].color = style.color;
            markImages[i].enabled = true;
            markImages[i].canvasRenderer.SetAlpha(alpha);
        }
    }

    #endregion

    #region Update

    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        KeepToSafeArea();
        if (TouchControls.UsingTouch != appliedTouch) ApplyHudSettings();
        UpdateHealth(dt);
        UpdateDash();
        UpdateWeapon(dt);
        UpdateCrosshair(dt);
    }

    // The HUD keeps to a centred area on a very wide screen and inside a phone's safe area
    // (HudRules.EdgeInsets). Only for the HUD's usual full-screen stretch; set only when the screen's
    // shape or safe area changes.
    private void KeepToSafeArea()
    {
        if (hudRect == null || canvasRect == null) return;
        if (hudRect.anchorMin.x != 0f || hudRect.anchorMax.x != 1f) return;
        Rect canvas = canvasRect.rect;
        Rect safe = Screen.safeArea;
        if (canvas.size == appliedCanvas && safe == appliedSafe) return;
        appliedCanvas = canvas.size;
        appliedSafe = safe;
        HudRules.EdgeInsets(canvas.width, canvas.height, Screen.width, Screen.height, safe,
            out float left, out float right, out float bottom, out float top);
        hudRect.offsetMin = new Vector2(left, bottom);
        hudRect.offsetMax = new Vector2(-right, -top);
        // Safe-area insets may be asymmetric; the crosshair must remain at the true camera centre.
        if (crosshairRect != null) crosshairRect.anchoredPosition = new Vector2((right - left) * 0.5f, (top - bottom) * 0.5f);
        if (stampTime >= 0f) LayoutStamp();
        ApplyHudSettings();
    }

    // Setting a value only when it changes, so steady readouts don't make the canvas redraw them
    private static void SetScaleX(RectTransform rect, float x)
    {
        if (rect != null && rect.localScale.x != x) rect.localScale = new Vector3(x, 1f, 1f);
    }

    private static void SetColor(Graphic graphic, Color color)
    {
        if (graphic != null && graphic.color != color) graphic.color = color;
    }

    #endregion
}
