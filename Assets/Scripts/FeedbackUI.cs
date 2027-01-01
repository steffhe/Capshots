using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Combat feedback for the local player: damage flash, damage direction, hit confirmation, kill
// confirmation, kill feed, the death card, streak callouts, the start countdown, objective feedback
// and short feedback sounds. Everything is built at runtime in the announcement style (UITheme.Announce),
// so no scene or prefab changes are needed. The Manager creates it when a map loads. Local
// presentation only, driven by the host's RPCs:
//  - Hits: the host confirms each target a shot or blast hurt (Weapon.RPC_HitConfirm/RPC_ShieldHit).
//    Several can land in one frame (a shotgun or grenade catching two players), so they're merged and
//    shown once a frame (LateUpdate): one marker for the strongest (HudFeedback.HitMarker) and one sound.
//  - Kills: the kill sound, ring and Capshot stamp come with the host's hit confirmation (the tick of
//    the kill), the elimination line under the crosshair ("ELIMINATED name +100 XP" on one slim plate)
//    with the kill feed message (the next tick).
//    A Capshot's victim and XP go in the Capshot stamp instead (HudFeedback), and the stamp takes
//    priority: other kills while it shows join it rather than showing a card. If the confirmation
//    can't arrive (the shooter's body was already gone: a trade, or a grenade thrown before dying) the
//    kill feed plays the kill sound instead, once.
//  - Death: a dark card with ELIMINATED BY, the killer, the weapon, CAPSHOT for a cap shot and the
//    respawn countdown with a progress bar. Hidden while the kill cam plays (its overlay has the same
//    card) and gone once the new body is back.
//  - Damage: dark-rimmed arcs round the crosshair point towards incoming hits (flashing on each hit), and a short red flash hugs
//    the screen edges, heavier on the left, right or bottom edge for a hit from that side or from behind.
//  - Respawn: a soft shield-blue glow at the edges as the new body arrives (Respawned).
//  - Downed (Outbreak): the world drains to black and white behind a dark red vignette that pulses
//    with a heartbeat sound, quickening as the bleed-out runs down; under the crosshair the seconds
//    left, a draining bar, the self-revive key prompt and the revive progress (Downed).
//  - Match end: ClearCombat takes every combat notification away before the final replay.
//  - Attention (Core/HudAttention): Focus says how pressed the local player is (hurt, low health, the
//    Capshot stamp, downed); a callout below the focus's level, or below the callout showing, waits
//    (CalloutsHeld) and drops once out of date. The Manager holds its message popup the same way.
//    A kill's callout (streak, multi-kill, payback) lets the Capshot stamp land first and shows as it fades.
public class FeedbackUI : MonoBehaviour
{
    public static FeedbackUI Instance { get; private set; }

    [Header("Damage")]
    public float maxFlashAlpha = 0.42f;
    public float flashFadeTime = 0.32f;
    public float indicatorTime = 0.95f;
    public float indicatorRadius = 150f;

    [Header("Kill feed")]
    public int maxKillFeedEntries = 5;
    public float killFeedTime = 5f;

    [Header("Sounds")]
    // Master level for the UI sounds. Each sound's own level is set so they sit 8-10 dB under a sniper
    // shot (measured, A-weighted): clear over the action without being louder than the guns.
    [Range(0f, 1f)] public float volume = 0.6f;

    private Font font;
    private RectTransform root;
    private bool combatSuppressed;
    // Combat sounds are off (the match is ending: final replay, banner and results)
    public static bool CombatQuiet => Instance != null && Instance.combatSuppressed;

    private Image damageFlash;
    private float flashAlpha;
    // The flash leans towards where the hit came from: glows on the left, right and bottom (behind)
    // edges, weighted by HudRules.DamageSides
    private readonly Image[] damageSides = new Image[3];
    private Vector3 sideAlpha;
    // A soft shield-blue glow at the edges as the local player's new body arrives (Respawned)
    private Image spawnEdge;
    private float spawnGlow;
    private const float SpawnGlowTime = 0.7f;

    // A red glow round the screen's edges while badly hurt, beating like a pulse that quickens as
    // health drops. Fed every frame by the local player; gone when it isn't (dead, or no body).
    private const float LowHealthThreshold = 0.35f;
    private Image lowHealthEdge;
    private float lowHealthAmount, lowHealthShown;
    private int lowHealthFrame = -1;
    private float pulsePhase;

    // Downed (Outbreak): fed every frame by the local player while downed (Downed), gone when it isn't
    private RectTransform downedPanel;
    // The bleed-out countdown and revive prompt, for HUD markers to keep off
    public static RectTransform DownedPanel => Instance != null ? Instance.downedPanel : null;
    private CanvasGroup downedGroup;
    private Image downedEdge, downedTimeFill, downedReviveTrack, downedReviveFill;
    private Text downedCount, downedPrompt;
    private Volume downedVolume;
    private VolumeProfile downedProfile;
    private float downedLeft, downedTotal = 1f, downedRevive, downedShown, downedPhase;
    private int downedFrame = -1;

    // One arc per incoming direction (see Damaged)
    private class DamageIndicator
    {
        public RectTransform pivot, arc;
        public CanvasGroup group;
        public Image fill;
        public Vector3 source;
        public float timeLeft, strength, duration, pop;
        public Vector3 size = Vector3.one;
    }
    private readonly List<DamageIndicator> damageIndicators = new List<DamageIndicator>();
    private Transform viewer;
    private const int MaxDamageIndicators = 4;
    // Nearby directions share one arc.
    private const float DamageIndicatorMerge = 35f;
    // Each hit flashes its arc hot and a touch bigger, settling over this long
    private const float DamageIndicatorPop = 0.16f;
    private static readonly Color DamageArcColor = new Color(1f, 0.3f, 0.24f);
    private static readonly Color DamageArcHot = new Color(1f, 0.86f, 0.8f);

    // This frame's confirmed hits, merged and shown once in LateUpdate
    private bool pendingHit, pendingHead, pendingKill, pendingCapshotKill, pendingShield, pendingSnatch;
    private float pendingStrength;
    // When the last kill sound played (unscaled), so the kill feed's fallback never doubles it
    private float lastKillSoundAt = -10f;

    // The elimination line under the crosshair for the local player's kills: ELIMINATED, the victims
    // (nearby kills stack, up to three names) and the XP
    private RectTransform eliminatedCard;
    private CanvasGroup eliminatedGroup;
    private Image eliminatedAccent;
    private Text eliminatedText, eliminatedReward;
    private string latestEliminated;
    private bool latestGold, clearEliminationLane;
    private float eliminationWidth = 640f;
    private string eliminatedNames = "", firstEliminated = "";
    private int eliminatedCount, eliminatedXp;
    private bool eliminatedGold;
    private float eliminatedTime = -1f;
    private const float EliminatedHold = 1.15f, EliminatedFade = 0.25f;
    private const int EliminatedNameLength = 16;

    // The death card: ELIMINATED BY, the killer, the weapon row, the CAPSHOT row and the respawn
    private RectTransform deathCard;
    private CanvasGroup deathGroup;
    private float deathFit = 1f;
    private Text deathHeading, deathName, deathWeapon, deathCapshot, respawnText;
    private Image deathWeaponIcon, deathCapshotIcon, deathDivider;
    private RectTransform deathWeaponRow, deathCapshotRow, respawnFill;
    private float deathAge;
    private Text duelText;
    internal static string DeathDuel => Instance != null ? Instance.duelText.text : null;
    internal static string DeathTitle => Instance != null ? Instance.deathHeading.text : "ELIMINATED BY";

    internal static void AnimateDeathStar(Image star, float age)
    {
        float t = HudFeedback.DecorativeMotion && GameSettings.HudAnimations && !GameSettings.ReducedMotion
            ? Mathf.Clamp01(age / .48f) : 1f;
        star.rectTransform.localScale = Vector3.one * (1f + .55f * Mathf.Sin(Mathf.PI * t));
        star.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -90f * (1f - t) * (1f - t));
    }
    private Coroutine deathRoutine;
    internal const float DeathCardWidth = 440f;

    // The start countdown ("GET READY 3", its last three seconds) in the callout's place, then FIGHT!
    private RectTransform countdownCard;
    private CanvasGroup countdownGroup;
    private Text countdownCaption, countdownValue;
    private int countdownShown = -1;
    private float countdownPop = -1f;
    // Time since FIGHT! went up on the countdown card, or below 0 when it isn't showing
    private float fightAge = -1f;
    private const float FightHold = 0.7f, FightFade = 0.3f;

    // Objective feedback ("CAP COLLECTED +1") beside your score
    private RectTransform objectiveCard;
    internal static bool ObjectiveBelowSight => Instance != null && Instance.objectiveCard != null &&
        Instance.objectiveCard.gameObject.activeInHierarchy && Instance.objectiveCard.anchorMax.y == .5f;
    private CanvasGroup objectiveGroup;
    private Image objectiveAccent, objectiveIcon;
    private Text objectiveTitle, objectiveValue, objectiveDetail;
    private float objectiveTime = -1f;
    private const float ObjectiveHold = 1.6f;

    private RectTransform killFeed;

    private AudioSource audioSource;
    private AudioClip assistClip, doubleClip, tripleClip, chainClip, collateralClip, pendingAward;
    private bool pendingAssist;
    private AudioClip capClip, catchClip, denyClip, streakClip, stealClip, airDenyClip, longChainClip, pendingCap;
    private int pendingCapRank;
    private int pickupPoints, pickupXp, pickupHighlight;
    // The Capshot confirmation rings one of a few voicings of the motif (never a detuned copy, so it stays
    // in tune with the burst's pop and the music); a second Capshot within CapshotStreakWindow rings the
    // brighter streak variant
    private AudioClip[] capshotVariants;
    private int lastCapshotVariant;
    private AudioClip capshotStreakClip;
    private float lastCapshotAt = -100f;
    private const float CapshotStreakWindow = 10f;
    private AudioClip hitClip, headshotClip, killClip, capshotKillClip, hurtClip, pickupClip, deathClip, shieldClip, calloutClip, levelUpClip;

    // Multi-kill and streak callouts, above the XP popup: a dark card with gold sparkles
    private RectTransform callout, calloutCard;
    private CanvasGroup calloutGroup;
    private Image calloutAccent;
    private Image[] calloutStars;
    private Text calloutTitle, calloutDetail;
    private Coroutine calloutRoutine;
    private const int MaxCalloutStars = 5;
    private HudAttention.Priority calloutPriority;

    // Callouts waiting their turn (HudAttention): behind a more important one, or until the fight eases
    private struct HeldCallout
    {
        public string title, detail;
        public int stars;
        public bool gold, sound;
        public Sprite icon;
        // A kill callout's own award sound, played when the card shows
        public AudioClip award;
        public HudAttention.Priority priority;
        public float since;
        // A kill's own callout: follows the Capshot stamp rather than landing on it
        public bool kill;
    }
    private readonly List<HeldCallout> heldCallouts = new List<HeldCallout>();

    // How pressed the local player is, for HudAttention (fed by Damaged, LowHealth and Downed)
    private float lastHurtAt = -10f, healthFraction = 1f;
    public static HudAttention.Focus Focus
    {
        get
        {
            FeedbackUI ui = Instance;
            if (ui == null) return HudAttention.Focus.Calm;
            int frame = Time.frameCount - 1;
            return HudAttention.FocusFor(ui.downedFrame >= frame, ui.lowHealthFrame >= frame ? ui.healthFraction : 1f,
                Time.unscaledTime - ui.lastHurtAt, HudFeedback.CapshotShowing);
        }
    }

    // The screen's top safe-area inset (and wide-screen margin), so callouts and the XP popup stay
    // under a phone's notch
    public static float TopInset { get; private set; }
    // The safe area's left inset, in canvas units (for the objective card beside the score strip)
    private static float leftInset;

    // Counts the local player's hits and damage taken, so announcements (the map intro) can step
    // aside once a fight starts
    public static int CombatEvents { get; private set; }

    #region Setup

    public static FeedbackUI Create(Transform canvas, Font font)
    {
        GameObject go = new GameObject("Feedback UI", typeof(RectTransform));
        go.transform.SetParent(canvas, false);
        // First child: drawn over the world but under the HUD, scoreboard and pause menu
        go.transform.SetAsFirstSibling();

        // Its own canvas: the flashes, arcs, markers and kill feed animate often, and with one of their
        // own only they are re-batched, not the whole match canvas. Nothing in it takes clicks.
        UITheme.IsolateCanvas(go.transform);

        FeedbackUI ui = go.AddComponent<FeedbackUI>();
        ui.font = font;
        ui.Build();
        return ui;
    }

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        GameSettings.HudChanged -= ApplyHudSettings;
        if (downedProfile != null) Destroy(downedProfile);
    }

    // SHOW KILL FEED off hides the feed; its rows still age and go as usual
    private void ApplyHudSettings()
    {
        if (killFeed != null && killFeed.gameObject.activeSelf != GameSettings.ShowKillFeed) killFeed.gameObject.SetActive(GameSettings.ShowKillFeed);
    }

    private void Build()
    {
        root = (RectTransform)transform;
        Stretch(root);

        // Red edges while badly hurt, under the damage flash
        lowHealthEdge = NewImage("Low Health", root, new Color(0.75f, 0f, 0f, 0f));
        lowHealthEdge.sprite = EdgeSprite();
        Stretch(lowHealthEdge.rectTransform);
        // Full-screen and see-through nearly all the time: skip drawing it while its alpha is 0
        lowHealthEdge.canvasRenderer.cullTransparentMesh = true;

        // Downed: a dark red vignette, and the world drained to black and white (a global volume)
        downedEdge = NewImage("Downed Edge", root, new Color(0.45f, 0f, 0f, 0f));
        downedEdge.sprite = EdgeSprite();
        Stretch(downedEdge.rectTransform);
        downedEdge.canvasRenderer.cullTransparentMesh = true;
        BuildDowned();

        // A red flash at the screen's edges when taking damage, leaving the middle (where you aim) clear
        damageFlash = NewImage("Damage Flash", root, new Color(0.85f, 0.02f, 0f, 0f));
        damageFlash.sprite = EdgeSprite();
        Stretch(damageFlash.rectTransform);
        damageFlash.canvasRenderer.cullTransparentMesh = true;
        Vector2[] sides = { Vector2.left, Vector2.right, Vector2.down };
        for (int i = 0; i < damageSides.Length; i++)
        {
            Image side = UITheme.NewGradient(root, sides[i], new Color(0.85f, 0.02f, 0f, 0f));
            side.name = "Damage Side";
            // The outer fifth of the screen on that side
            RectTransform rect = side.rectTransform;
            rect.anchorMin = new Vector2(i == 1 ? 0.8f : 0f, 0f);
            rect.anchorMax = new Vector2(i == 0 ? 0.2f : 1f, i == 2 ? 0.2f : 1f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            side.canvasRenderer.cullTransparentMesh = true;
            damageSides[i] = side;
        }

        spawnEdge = NewImage("Spawn Glow", root, new Color(UITheme.Shield.r, UITheme.Shield.g, UITheme.Shield.b, 0f));
        spawnEdge.sprite = EdgeSprite();
        Stretch(spawnEdge.rectTransform);
        spawnEdge.canvasRenderer.cullTransparentMesh = true;

        // The death card while waiting to respawn, clear of the killer in the middle (PlaceDeathCard)
        Image deathPanel = UITheme.NewAnnounceCard("Death Card", root, UITheme.Danger);
        deathCard = deathPanel.rectTransform;
        UITheme.Place(deathCard, new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(DeathCardWidth, 200f));
        deathGroup = deathCard.gameObject.AddComponent<CanvasGroup>();
        deathGroup.interactable = deathGroup.blocksRaycasts = false;
        deathHeading = CardText("Heading", deathCard, 15, UITheme.Danger, 16f, 20f, true);
        deathName = CardText("Killer", deathCard, 42, UITheme.HudText, 38f, 52f, true);
        UITheme.SetFont(deathName, UITheme.FontRole.Display);
        deathName.supportRichText = false;
        deathName.resizeTextForBestFit = true;
        deathName.resizeTextMinSize = 20;
        deathName.resizeTextMaxSize = 42;
        deathName.horizontalOverflow = HorizontalWrapMode.Wrap;
        deathName.verticalOverflow = VerticalWrapMode.Truncate;
        deathDivider = UITheme.NewImage("Divider", deathCard, UITheme.AnnounceDivider, 0f);
        UITheme.Place(deathDivider.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -98f), new Vector2(DeathCardWidth - 80f, 1f));
        deathWeaponRow = IconRow("Weapon", deathCard, out deathWeaponIcon, out deathWeapon, UITheme.HudText, false);
        deathCapshotRow = IconRow("Capshot", deathCard, out deathCapshotIcon, out deathCapshot, UITheme.Capshot, true);
        deathCapshotIcon.sprite = UITheme.Sparkle;
        deathCapshotIcon.color = UITheme.Capshot;
        deathCapshot.text = "CAPSHOT";
        duelText = CardText("Duel", deathCard, 17, UITheme.HudText, 108f, 26f, true);
        respawnText = UITheme.NewText("Respawn", deathCard, 16, UITheme.HudText, TextAnchor.MiddleCenter);
        StyleRespawnLabel(respawnText);
        UITheme.Place(respawnText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(DeathCardWidth - 32f, 22f));
        respawnFill = NewRespawnBar(deathCard);
        deathCard.gameObject.SetActive(false);

        // The elimination line under the crosshair when the local player gets a kill: one slim plate,
        // "ELIMINATED name  +100 XP", so the target stays visible over it
        Image eliminatedPanel = UITheme.NewAnnounceCard("Eliminated", root, UITheme.HudAccent);
        eliminatedCard = eliminatedPanel.rectTransform;
        UITheme.Place(eliminatedCard, new Vector2(0.5f, 0.5f), new Vector2(0f, -UITheme.AnnounceBelowCrosshair), new Vector2(240f, UITheme.AnnounceLineHeight));
        eliminatedCard.pivot = new Vector2(0.5f, 1f);
        eliminatedAccent = eliminatedCard.Find("Accent").GetComponent<Image>();
        eliminatedGroup = eliminatedCard.gameObject.AddComponent<CanvasGroup>();
        eliminatedGroup.interactable = eliminatedGroup.blocksRaycasts = false;
        eliminatedText = CardText("Line", eliminatedCard, 19, UITheme.HudText, 3f, UITheme.AnnounceLineHeight - 3f, true);
        eliminatedText.supportRichText = true;
        eliminatedReward = CardText("XP", eliminatedCard, 22, UITheme.HudAccent, 3f, UITheme.AnnounceLineHeight - 3f, true);
        eliminatedReward.alignment = TextAnchor.MiddleRight;
        eliminatedCard.gameObject.SetActive(false);

        // Objective feedback beside your score: "CAP COLLECTED", "+1", "TEAM SCORE" (PlaceObjectiveCard)
        Image objectivePanel = UITheme.NewAnnounceCard("Objective", root, UITheme.HudAccent);
        objectiveCard = objectivePanel.rectTransform;
        UITheme.Place(objectiveCard, new Vector2(0.5f, 0.5f), new Vector2(0f, -UITheme.AnnounceSecondRow), new Vector2(220f, 86f));
        PlaceObjectiveCard();
        objectiveAccent = objectiveCard.Find("Accent").GetComponent<Image>();
        objectiveIcon = UITheme.NewImage("Objective icon", objectiveCard, UITheme.HudAccent, 0f);
        objectiveIcon.preserveAspect = true;
        objectiveIcon.gameObject.SetActive(false);
        objectiveGroup = objectiveCard.gameObject.AddComponent<CanvasGroup>();
        objectiveGroup.interactable = objectiveGroup.blocksRaycasts = false;
        objectiveTitle = CardText("Title", objectiveCard, 14, UITheme.HudAccent, 10f, 20f, true);
        objectiveValue = CardText("Value", objectiveCard, 30, UITheme.HudText, 28f, 34f, true);
        objectiveDetail = CardText("Detail", objectiveCard, 12, UITheme.HudMuted, 62f, 18f, false);
        UITheme.SetFont(objectiveDetail, UITheme.FontRole.Body);
        objectiveCard.gameObject.SetActive(false);

        // Kill feed in the top right corner
        GameObject feed = new GameObject("Kill Feed", typeof(RectTransform), typeof(RectMask2D));
        killFeed = (RectTransform)feed.transform;
        killFeed.SetParent(root, false);
        killFeed.anchorMin = killFeed.anchorMax = killFeed.pivot = new Vector2(1f, 1f);
        killFeed.anchoredPosition = new Vector2(-20f, -20f);
        killFeed.sizeDelta = new Vector2(FeedMaxWidth, 300f);
        GameSettings.HudChanged -= ApplyHudSettings;
        GameSettings.HudChanged += ApplyHudSettings;
        ApplyHudSettings();

        // Multi-kill and streak callouts: a dark card high in the middle with gold sparkles, the title
        // and a smaller line under it. Hung from the top, under the score strip, with the XP popup
        // (Manager.Xp) a fixed gap below, so the two never meet whatever the screen's shape (the HUD is
        // shorter on wide screens and phones)
        GameObject calloutObject = new GameObject("Callout", typeof(RectTransform), typeof(CanvasGroup));
        callout = (RectTransform)calloutObject.transform;
        callout.SetParent(root, false);
        callout.anchorMin = callout.anchorMax = callout.pivot = new Vector2(0.5f, 1f);
        callout.anchoredPosition = new Vector2(0f, -CalloutTop);
        callout.sizeDelta = new Vector2(900f, CalloutHeight);
        calloutGroup = calloutObject.GetComponent<CanvasGroup>();
        calloutGroup.interactable = calloutGroup.blocksRaycasts = false;
        Image calloutPanel = UITheme.NewAnnounceCard("Card", callout, UITheme.Capshot);
        calloutCard = calloutPanel.rectTransform;
        UITheme.Place(calloutCard, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(320f, CalloutHeight - 6f));
        calloutAccent = calloutCard.Find("Accent").GetComponent<Image>();
        calloutStars = new Image[MaxCalloutStars];
        for (int i = 0; i < MaxCalloutStars; i++) calloutStars[i] = UITheme.NewSparkle("Sparkle", calloutCard, UITheme.Capshot, 15f, Vector2.zero);
        calloutTitle = UITheme.NewAnnounceText("Title", calloutCard, 28, UITheme.Capshot, 0f, 900f, true);
        calloutDetail = UITheme.NewAnnounceText("Detail", calloutCard, 13, UITheme.HudMuted, 0f, 900f);
        calloutObject.SetActive(false);

        // The start countdown in the same place (no callouts before the match counts)
        Image countdownPanel = UITheme.NewAnnounceCard("Countdown", root, UITheme.HudAccent);
        countdownCard = countdownPanel.rectTransform;
        UITheme.Place(countdownCard, new Vector2(0.5f, 1f), new Vector2(0f, -CalloutTop), new Vector2(260f, 120f));
        UITheme.Place(countdownCard.Find("Accent") as RectTransform, new Vector2(0.5f, 0f), Vector2.zero, UITheme.AnnounceAccentSize);
        countdownGroup = countdownCard.gameObject.AddComponent<CanvasGroup>();
        countdownGroup.interactable = countdownGroup.blocksRaycasts = false;
        countdownCaption = CardText("Caption", countdownCard, 15, UITheme.HudAccent, 12f, 20f, true);
        countdownValue = CardText("Value", countdownCard, 64, UITheme.HudText, 32f, 78f, true);
        countdownValue.horizontalOverflow = HorizontalWrapMode.Overflow;
        countdownCard.gameObject.SetActive(false);

        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;

        // Each note starts at its own zero crossing. Keep repeated hits short and
        // reserve the upper octave for a confirmed Capshot. Every pitched cue uses equal-tempered notes
        // of A minor / C major (the music's key), so cues that overlap each other or the music agree.
        hitClip = MakeClip("Hit", .08f, t => Chime(t, 0f, 1760f, 65f) * .58f +
            Chime(t, 0f, 329.63f, 46f) * .37f + Chime(t, .008f, 659.25f, 80f) * .18f);
        headshotClip = MakeClip("Headshot", .18f, t =>
            Chime(t, 0f, 1760f, 40f) * .65f + Chime(t, .035f, 2637.02f, 27f) * .48f);
        killClip = MakeClip("Kill", .35f, t => Resolve(t));
        // The kill, then the Capshot motif rung on bells (the same figure as the burst's pop). The variants
        // only change the strum and add chord tones (C, E, G), so any two of them, the pop and the A minor
        // music all agree.
        capshotKillClip = MakeClip("Capshot Kill", .7f, t => Resolve(t) + CapshotMotif(t, .1f, .045f));
        capshotVariants = new[]
        {
            capshotKillClip,
            MakeClip("Capshot Kill 2", .7f, t => Resolve(t) + CapshotMotif(t, .095f, .038f) +
                CapshotBurst.Bell(t - .19f, CapshotBurst.MotifNotes[2] * .5f, 8f) * .12f),
            MakeClip("Capshot Kill 3", .75f, t => Resolve(t) + CapshotMotif(t, .1f, .052f) +
                CapshotBurst.Bell(t - .23f, 3135.96f, 9f) * .07f)
        };
        // The streak variant: the same motif, quicker, climbing on to a high E with a sparkle over it
        capshotStreakClip = MakeClip("Capshot Streak", .8f, t => Resolve(t) + CapshotMotif(t, .09f, .035f, 14f) * .92f +
            CapshotBurst.Bell(t - .195f, 2637.02f, 5f) * .26f +
            Tone(t, 5274.04f) * Mathf.Clamp01((t - .2f) * 40f) * Decay(Mathf.Max(0f, t - .2f), 7f) * (.6f + .4f * Tone(t, 13f)) * .05f);
        // Short harmonies leave the initial confirmation audible even on simultaneous kills.
        assistClip = MakeClip("Assist", .18f, t => Chime(t, 0f, 659.25f, 32f) * .5f + Chime(t, .045f, 880f, 25f) * .4f);
        doubleClip = MakeClip("Double Kill", .32f, t => ChainChord(t, 1046.5f));
        tripleClip = MakeClip("Triple Kill", .32f, t => ChainChord(t, 1318.51f));
        chainClip = MakeClip("Multi Kill", .32f, t => ChainChord(t, 1760f));
        collateralClip = MakeClip("Collateral", .48f, t =>
            Chime(t, 0f, 987.77f, 23f) * .44f + Chime(t, .004f, 2924f, 48f) * .23f +
            Chime(t, .07f, 1479.98f, 16f) * .42f + Chime(t, .14f, 1975.53f, 13f) * .38f);
        pickupClip = MakeClip("Pickup", .2f, t => Chime(t, 0f, 659.25f, 20f) * .55f + Chime(t, .06f, 987.77f, 22f) * .39f);
        // Each cap pickup has its own character, all rung on bells so they read as "cap" sounds:
        // a coin-like ka-ching for a grab, rising runs up C major for a chain (towards the Capshot's C), a whoosh up for a catch in the air,
        // a sly zip for a steal and a muffled thud going down for a denial
        capClip = MakeClip("Cap Grab", .3f, t => Hiss(t, 0f, 260f) * .25f +
            CapshotBurst.Bell(t, 987.77f, 24f) * .34f + CapshotBurst.Bell(t - .055f, 1318.51f, 15f) * .38f);
        streakClip = MakeClip("Cap Chain", .34f, t => CapshotBurst.Bell(t, 1046.5f, 20f) * .32f +
            CapshotBurst.Bell(t - .055f, 1318.51f, 18f) * .3f + CapshotBurst.Bell(t - .11f, 1567.98f, 13f) * .3f);
        longChainClip = MakeClip("Cap Chain Four", .5f, t => CapshotBurst.Bell(t, 1046.5f, 22f) * .3f +
            CapshotBurst.Bell(t - .05f, 1318.51f, 20f) * .28f + CapshotBurst.Bell(t - .1f, 1567.98f, 18f) * .28f +
            CapshotBurst.Bell(t - .15f, 2093f, 8f) * .3f + Tone(t, 4186.01f) * Mathf.Clamp01((t - .15f) * 30f) * Decay(Mathf.Max(0f, t - .15f), 9f) * (.5f + .5f * Tone(t, 14f)) * .08f);
        catchClip = MakeClip("Air Catch", .4f, t => Hiss(t, 0f, 0f) * Mathf.Clamp01(t / .08f) * Decay(Mathf.Max(0f, t - .08f), 30f) * .22f +
            Tone(t, 659.25f + 2600f * Mathf.Min(t, .12f)) * Mathf.Min(1f, t / .01f) * Decay(t, 18f) * .2f +
            CapshotBurst.Bell(t - .1f, 1318.51f, 12f) * .32f + CapshotBurst.Bell(t - .14f, 1975.53f, 12f) * .22f);
        stealClip = MakeClip("Cap Steal", .34f, t => Tone(t, 2400f - 9000f * Mathf.Min(t, .14f)) * Mathf.Min(1f, t / .004f) * Mathf.Clamp01((.12f - t) / .02f) * .18f +
            CapshotBurst.Bell(t - .12f, 880f, 22f) * .34f + CapshotBurst.Bell(t - .165f, 1760f, 14f) * .28f);
        denyClip = MakeClip("Cap Deny", .32f, t => Tone(t, 110f + 60f * Decay(t, 40f)) * Mathf.Min(1f, t / .003f) * Decay(t, 22f) * .5f + Hiss(t, 0f, 120f) * .2f +
            CapshotBurst.Bell(t - .02f, 659.25f, 22f) * .3f + CapshotBurst.Bell(t - .075f, 440f, 15f) * .36f);
        airDenyClip = MakeClip("Air Denial", .38f, t => Hiss(t, 0f, 0f) * Mathf.Clamp01(t / .05f) * Decay(Mathf.Max(0f, t - .05f), 40f) * .2f +
            Tone(t, 110f) * Mathf.Clamp01((t - .06f) * 300f) * Decay(Mathf.Max(0f, t - .06f), 24f) * .4f +
            CapshotBurst.Bell(t - .06f, 1318.51f, 24f) * .26f + CapshotBurst.Bell(t - .11f, 880f, 20f) * .3f + CapshotBurst.Bell(t - .16f, 659.25f, 14f) * .34f);
        deathClip = MakeDeathClip();
        // A dull knock: a shot that hit a spawn shield and did nothing (A4 and E5)
        shieldClip = MakeClip("Shield", 0.09f, t => (Tone(t, 440f) * 0.7f + Tone(t, 659.25f) * 0.3f) * Decay(t, 45f));
        // A callout: two quick rising notes (E5, G5), then a held C major chord. Each note fades in and out
        // over a few milliseconds, so the steps don't click
        calloutClip = MakeClip("Callout", 0.7f, t =>
            (Tone(t, 659.25f) * Gate(t, 0f, 0.08f) + Tone(t, 783.99f) * Gate(t, 0.08f, 0.16f) +
             (Tone(t, 1046.5f) + Tone(t, 1318.51f) * 0.6f + Tone(t, 1567.98f) * 0.35f) *
             Gate(t, 0.16f, 1f) * Decay(Mathf.Max(0f, t - 0.16f), 4.5f)) * 0.45f);
        levelUpClip = MakeLevelUpClip();
        System.Func<float> hurtNoise = LowNoise(3, .08f);
        hurtClip = MakeClip("Hurt", 0.18f, t => (Tone(t, Mathf.Lerp(140f, 55f, t / 0.18f)) * 0.8f + hurtNoise() * 0.25f) * Decay(t, 18f));
    }

    #endregion

    #region Public API (safe to call when no FeedbackUI exists)

    // Local player was hit: flash the screen and point towards the attacker
    public static void Damaged(float fraction, Vector3? fromPosition, Transform viewerTransform, bool pvp = false)
    {
        CombatEvents++;
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        ui.lastHurtAt = Time.unscaledTime;
        if (fraction > 0f) HudFeedback.NoteCombat();

        float peak = Mathf.Min(ui.maxFlashAlpha, GameSettings.ReducedMotion ? .12f : .23f);
        if (TouchControls.UsingTouch) peak *= .72f;
        float level = Mathf.Lerp(.15f, 1f, Mathf.Clamp01(fraction * 2f)) * peak;
        Vector3 sides = Vector3.zero;
        if (fromPosition.HasValue && viewerTransform != null)
        {
            ui.viewer = viewerTransform;
            ui.AddDamageIndicator(fromPosition.Value, Mathf.Clamp01(pvp ? fraction : fraction * 2f), pvp);
            if (ui.HasDirection(fromPosition.Value)) sides = HudRules.DamageSides(ui.AngleTo(fromPosition.Value));
        }
        // A hit from the side or behind moves part of the flash to that edge, so the two together
        // stay within the same opacity as a hit without a direction
        float lean = Mathf.Max(sides.x, Mathf.Max(sides.y, sides.z));
        ui.flashAlpha = Mathf.Max(ui.flashAlpha, level * (1f - .4f * lean));
        ui.sideAlpha = Vector3.Max(ui.sideAlpha, sides * (level * .75f));

        if (fraction > 0f) MobileHaptics.Damage();
        ui.Play(ui.hurtClip, 0.656f);
        Rumble.Pulse(0.3f + 0.6f * Mathf.Clamp01(fraction * 2f), 0.2f, 0.2f);
    }

    // The local player's new body arrived (a respawn, or the match start): a soft glow in the spawn
    // shield's blue at the screen's edges, instead of a column of light over the whole view
    public static void Respawned()
    {
        if (Instance == null || Instance.combatSuppressed) return;
        Instance.spawnGlow = 1f;
    }

    // The local player's health, 0 to 1, every frame while they're alive
    public static void LowHealth(float fraction)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        Instance.lowHealthAmount = fraction > 0f && fraction < LowHealthThreshold ? 1f - fraction / LowHealthThreshold : 0f;
        Instance.healthFraction = fraction;
        Instance.lowHealthFrame = Time.frameCount;
    }

    // The local player is downed (Outbreak), every frame: seconds left of the bleed-out out of total,
    // revive progress 0 to 1, and the line under the countdown (the self-revive key prompt)
    public static void Downed(float timeLeft, float total, float revive, string prompt)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        ui.downedLeft = Mathf.Max(0f, timeLeft);
        ui.downedTotal = Mathf.Max(0.01f, total);
        ui.downedRevive = Mathf.Clamp01(revive);
        ui.downedFrame = Time.frameCount;
        if (ui.downedPrompt.text != prompt) ui.downedPrompt.text = prompt;
    }

    private void BuildDowned()
    {
        GameObject volumeObject = new GameObject("Downed Look");
        volumeObject.transform.SetParent(transform, false);
        downedVolume = volumeObject.AddComponent<Volume>();
        downedVolume.isGlobal = true;
        downedVolume.priority = 90f;
        downedVolume.weight = 0f;
        downedProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        ColorAdjustments color = downedProfile.Add<ColorAdjustments>(true);
        color.saturation.Override(-100f);
        color.postExposure.Override(-0.4f);
        color.contrast.Override(15f);
        Vignette vignette = downedProfile.Add<Vignette>(true);
        vignette.intensity.Override(0.5f);
        vignette.smoothness.Override(0.6f);
        vignette.color.Override(new Color(0.25f, 0f, 0f));
        downedVolume.sharedProfile = downedProfile;
        volumeObject.SetActive(false);

        GameObject panel = new GameObject("Downed", typeof(RectTransform), typeof(CanvasGroup));
        downedPanel = (RectTransform)panel.transform;
        downedPanel.SetParent(root, false);
        UITheme.Place(downedPanel, new Vector2(0.5f, 0.5f), new Vector2(0f, -70f), new Vector2(320f, 160f));
        downedPanel.pivot = new Vector2(0.5f, 1f);
        downedGroup = panel.GetComponent<CanvasGroup>();
        downedGroup.interactable = downedGroup.blocksRaycasts = false;

        downedCount = UITheme.NewText("Seconds", downedPanel, 52, UITheme.Danger, TextAnchor.MiddleCenter);
        UITheme.SetFont(downedCount, UITheme.FontRole.Display);
        UITheme.Place(downedCount.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(160f, 72f));
        downedCount.rectTransform.pivot = new Vector2(0.5f, 0.5f);

        Text heading = UITheme.NewText("Heading", downedPanel, 15, UITheme.Danger, TextAnchor.MiddleCenter);
        UITheme.SetFont(heading, UITheme.FontRole.Data);
        heading.text = "DOWNED  ·  BLEEDING OUT";
        UITheme.Place(heading.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -78f), new Vector2(320f, 20f));

        Image timeTrack = NewImage("Bleed Track", downedPanel, new Color(UITheme.Danger.r, UITheme.Danger.g, UITheme.Danger.b, 0.2f));
        UITheme.Place(timeTrack.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -104f), new Vector2(220f, 4f));
        downedTimeFill = NewImage("Bleed Fill", timeTrack.rectTransform, UITheme.Danger);
        Stretch(downedTimeFill.rectTransform);

        downedPrompt = UITheme.NewText("Prompt", downedPanel, 17, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(downedPrompt, UITheme.FontRole.Data);
        UITheme.Place(downedPrompt.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -114f), new Vector2(320f, 24f));

        downedReviveTrack = NewImage("Revive Track", downedPanel, new Color(UITheme.HudAccent.r, UITheme.HudAccent.g, UITheme.HudAccent.b, 0.2f));
        UITheme.Place(downedReviveTrack.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -144f), new Vector2(220f, 6f));
        downedReviveFill = NewImage("Revive Fill", downedReviveTrack.rectTransform, UITheme.HudAccent);
        Stretch(downedReviveFill.rectTransform);
        panel.SetActive(false);
    }

    // Downed: the heartbeat quickens from about 70 to 170 a minute as the bleed-out runs down
    private void UpdateDowned()
    {
        bool live = downedFrame >= Time.frameCount - 1 && !combatSuppressed;
        downedShown = Mathf.MoveTowards(downedShown, live ? 1f : 0f, Time.deltaTime * (live ? 2.5f : 4f));
        bool showing = downedShown > 0f;
        if (downedPanel.gameObject.activeSelf != showing) downedPanel.gameObject.SetActive(showing);
        if (downedVolume.gameObject.activeSelf != showing) downedVolume.gameObject.SetActive(showing);
        if (!showing)
        {
            if (downedEdge.color.a > 0f) downedEdge.color = new Color(downedEdge.color.r, downedEdge.color.g, downedEdge.color.b, 0f);
            return;
        }

        float left01 = Mathf.Clamp01(downedLeft / downedTotal);
        float urgency = 1f - left01;
        // A revive under way calms everything a little
        float calm = downedRevive * 0.5f;
        float before = downedPhase;
        downedPhase += Time.deltaTime * Mathf.Lerp(1.15f, 2.85f, urgency) * (1f - calm * 0.5f);
        // Lub-dub: a strong beat then a weaker one, the sound just ahead of the first
        if (live && Mathf.Floor(before - 0.04f) != Mathf.Floor(downedPhase - 0.04f))
            Play(GameSfx.Heartbeat, 0.35f + 0.45f * urgency);
        float f = downedPhase - Mathf.Floor(downedPhase);
        float beat = Mathf.Max(Mathf.Exp(-Mathf.Pow((f - 0.08f) / 0.05f, 2f)), 0.6f * Mathf.Exp(-Mathf.Pow((f - 0.28f) / 0.05f, 2f)));

        downedGroup.alpha = downedShown;
        downedVolume.weight = downedShown * Mathf.Lerp(0.6f, 1f, urgency) * (1f - calm);
        Color edge = downedEdge.color;
        edge.a = downedShown * (Mathf.Lerp(0.35f, 0.7f, urgency) + 0.25f * beat) * (1f - calm);
        downedEdge.color = edge;

        downedCount.rectTransform.localScale = Vector3.one * (1f + 0.06f * beat);
        string seconds = Mathf.CeilToInt(downedLeft).ToString();
        if (downedCount.text != seconds) downedCount.text = seconds;
        downedTimeFill.rectTransform.anchorMax = new Vector2(left01, 1f);

        bool reviving = downedRevive > 0f;
        if (downedReviveTrack.gameObject.activeSelf != reviving) downedReviveTrack.gameObject.SetActive(reviving);
        if (reviving) downedReviveFill.rectTransform.anchorMax = new Vector2(downedRevive, 1f);
    }

    // The host confirmed the local player hurt someone (Weapon.RPC_HitConfirm): headshot means a cap
    // shot (ShotRules.IsCapshot), strength is the hit's share of the target's health, 0 to 1. Shown
    // in LateUpdate, merged with any other hit confirmed this frame.
    // snatch: the hit was a cap snatched from behind (Weapon.Snatch), a kill shown like a cap shot kill
    // with its own stamp title
    public static void ConfirmHit(bool headshot, bool killed, float strength, bool snatch = false)
    {
        headshot |= snatch;
        CombatEvents++;
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        ui.pendingHit = true;
        ui.pendingHead |= headshot;
        ui.pendingKill |= killed;
        ui.pendingCapshotKill |= killed && headshot;
        ui.pendingSnatch |= killed && snatch;
        ui.pendingStrength = Mathf.Max(ui.pendingStrength, Mathf.Clamp01(strength));
    }

    // Local player's shot hit someone under spawn protection: it did nothing (merged like hits)
    public static void ShieldHit()
    {
        if (Instance == null || Instance.combatSuppressed) return;
        Instance.pendingShield = true;
    }

    private void LateUpdate()
    {
        if (pendingCap != null) Play(pendingCap, .154f);
        if (pendingAward != null) Play(pendingAward, .115f);
        else if (pendingCap == null && pendingAssist && !pendingHit && !pendingShield) Play(assistClip, .105f);
        pendingCap = pendingAward = null;
        pendingCapRank = 0;
        pendingAssist = false;
        if (!pendingHit && !pendingShield) return;

        // One marker and one sound for everything confirmed this frame, the strongest winning
        HudRules.HitTier tier = HudRules.TierFor(pendingHit, pendingHead, pendingKill, pendingCapshotKill);
        HudFeedback.HitMarker(tier, pendingStrength);
        if (pendingKill) HudFeedback.Confirmed(pendingCapshotKill, true, pendingSnatch);

        if (pendingCapshotKill) MobileHaptics.Capshot();
        if (pendingKill) PlayKillSound(pendingCapshotKill);
        else if (pendingHit)
        {
            // Louder the harder it landed, so a stream of machine gun hits ticks softly and a shotgun
            // blast or sniper round lands with weight
            float level = Mathf.Lerp(0.8f, 1.2f, pendingStrength);
            Play(pendingHead ? headshotClip : hitClip, (pendingHead ? 0.156f : 0.234f) * level);
        }
        else Play(shieldClip, 0.211f);

        pendingHit = pendingHead = pendingKill = pendingCapshotKill = pendingShield = pendingSnatch = false;
        pendingStrength = 0f;
    }

    // The kill cam's hit and kill sounds (KillReplayView), on its own source: live sounds are ducked
    // under the replay, and these must not touch the live hit markers
    internal static void PlayReplayHit(AudioSource source, bool killed, bool capshot)
    {
        if (Instance == null || source == null) return;
        FeedbackUI ui = Instance;
        AudioClip clip = killed ? (capshot ? ui.capshotKillClip : ui.killClip) : ui.hitClip;
        float level = killed ? (capshot ? 0.218f : 0.179f) : 0.234f;
        if (clip != null) source.PlayOneShot(clip, level * ui.volume);
    }

    private void PlayKillSound(bool capshot)
    {
        lastKillSoundAt = Time.unscaledTime;
        if (capshot)
        {
            bool streak = Time.unscaledTime - lastCapshotAt < CapshotStreakWindow;
            lastCapshotAt = Time.unscaledTime;
            if (!streak) lastCapshotVariant = (lastCapshotVariant + Random.Range(1, capshotVariants.Length)) % capshotVariants.Length;
            Play(streak ? capshotStreakClip : capshotVariants[lastCapshotVariant], 0.218f * Random.Range(0.92f, 1f));
        }
        else Play(killClip, 0.179f);
    }

    // The host's kill feed says the local player got a kill. A Capshot names the victim and XP in the
    // Capshot stamp; an ordinary kill joins a stamp still showing, or gets the elimination line under
    // the crosshair (nearby kills list their names and total XP together). The kill sound came with the
    // hit confirmation; it plays here only if that couldn't arrive because the local player's body is
    // gone (died in the same moment, or a grenade thrown before dying), and not twice in a row.
    public static void KillAnnounced(string victimName, bool capshot, int xp, bool snatch = false)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        // A snatched cap gets the Capshot treatment (stamp, gold, sound) under its own title
        capshot |= snatch;
        if (!ui.pendingKill && HudRules.KillSoundFallback(Player.Local == null, Time.unscaledTime - ui.lastKillSoundAt)) ui.PlayKillSound(capshot);
        // A standard Outbreak kill has no victim label. Keep sound and Capshot stamps.
        if (victimName == null)
        {
            if (capshot && HudFeedback.CapshotNamed(null, xp, snatch)) ui.HideEliminated();
            return;
        }
        if (capshot ? HudFeedback.CapshotNamed(victimName, xp, snatch) : HudFeedback.JoinCapshot(victimName, xp))
        {
            ui.HideEliminated();
            return;
        }
        if (ui.deathRoutine != null) return;

        string name = TextRules.Escape(TextRules.Truncate(string.IsNullOrEmpty(victimName) ? "PLAYER" : victimName, EliminatedNameLength));
        string coloured = capshot ? $"<color={CapshotColor}>{name}</color>" : name;
        bool stacking = ui.eliminatedTime >= 0f && ui.eliminatedTime < EliminatedHold;
        if (!stacking) ui.eliminatedNames = ui.firstEliminated = coloured;
        else if (ui.eliminatedCount < 3)
            ui.eliminatedNames += $"<color={UITheme.Hex(UITheme.HudMuted)}>  ·  </color>" + coloured;
        ui.eliminatedCount = stacking ? ui.eliminatedCount + 1 : 1;
        ui.eliminatedXp = stacking ? ui.eliminatedXp + xp : xp;
        ui.eliminatedGold = stacking ? ui.eliminatedGold || capshot : capshot;
        ui.latestEliminated = string.IsNullOrEmpty(victimName) ? "PLAYER" : victimName;
        ui.latestGold = capshot;
        ui.clearEliminationLane = (stacking && ui.clearEliminationLane) || HudFeedback.SpreadReaches(UITheme.AnnounceBelowCrosshair);
        ui.LayoutElimination();
        ui.eliminatedTime = 0f;
        ui.eliminatedCard.localScale = Vector3.one * (HudFeedback.DecorativeMotion && GameSettings.HudAnimations ? 1.08f : 1f);
        if (!stacking)
            ui.eliminatedGroup.alpha = HudFeedback.CapshotShowing ? 0f :
                HudFeedback.DecorativeMotion && GameSettings.HudAnimations ? .55f : 1f;
        ui.eliminatedCard.gameObject.SetActive(true);
    }

    // Keep the reward readable independently of the names. Compact only the displayed
    // line so a Capshot can still inherit the complete list and XP.
    private void LayoutElimination()
    {
        Color accent = eliminatedGold ? UITheme.Capshot : UITheme.HudAccent;
        eliminatedAccent.color = accent;
        eliminatedReward.color = accent;
        eliminatedReward.text = eliminatedXp > 0 ? $"+{eliminatedXp} XP" : "";
        float rewardWidth = eliminatedXp > 0 ? eliminatedReward.preferredWidth + 16f : 0f;
        // Anchor the inner edge so the entrance pop expands away from the ticks.
        // On narrow canvases keep the full width and use the space above the reticle.
        bool side = clearEliminationLane && eliminationWidth >= 424f;
        float limit = side ? eliminationWidth * .5f - 12f : eliminationWidth;
        eliminatedCard.pivot = side ? Vector2.one : new Vector2(.5f, clearEliminationLane ? 0f : 1f);
        eliminatedCard.anchoredPosition = clearEliminationLane && !side
            ? new Vector2(0f, 152f)
            : new Vector2(side ? -12f : 0f, -UITheme.AnnounceBelowCrosshair);
        float room = Mathf.Max(1f, limit - rewardWidth - 40f);
        eliminatedText.fontSize = 19;
        string heading = eliminatedCount == 1
            ? $"<color={UITheme.Hex(UITheme.HudMuted)}>ELIMINATED</color>"
            : $"<color={UITheme.Hex(accent)}>ELIMINATED ×{eliminatedCount}</color>";
        eliminatedText.text = $"{heading}   {eliminatedNames}";
        if (eliminatedCount > 3 || eliminatedText.preferredWidth > room)
        {
            string latest = EliminationName(EliminatedNameLength);
            eliminatedText.text = $"{heading}   {latest}";
            if (eliminatedText.preferredWidth > room)
            {
                string count = eliminatedCount > 1 ? $"  +{eliminatedCount - 1}" : "";
                eliminatedText.text = latest + count;
                if (eliminatedText.preferredWidth > room)
                {
                    eliminatedText.fontSize = 13;
                    for (int length = Mathf.Min(EliminatedNameLength, latestEliminated.Length) - 1;
                         length >= 3 && eliminatedText.preferredWidth > room; length--)
                        eliminatedText.text = EliminationName(length) + count;
                }
            }
        }

        float labelWidth = Mathf.Max(1f, eliminatedText.preferredWidth);
        float width = Mathf.Min(limit, Mathf.Max(200f, labelWidth + rewardWidth + 40f));
        eliminatedCard.sizeDelta = new Vector2(width, UITheme.AnnounceLineHeight);
        RectTransform label = eliminatedText.rectTransform;
        label.offsetMax = new Vector2(-16f - rewardWidth, label.offsetMax.y);
    }

    // Cut the plain name first so rich-text tags are never split or left unclosed.
    private string EliminationName(int length)
    {
        if (length < latestEliminated.Length && length > 3 && char.IsHighSurrogate(latestEliminated[length - 4]))
            length--;
        string name = TextRules.Escape(TextRules.Truncate(latestEliminated, length));
        return latestGold ? $"<color={CapshotColor}>{name}</color>" : name;
    }

    // The stamp can open from either the confirmation or the feed. Transfer the card only once.
    internal static void TakeEliminations(out string names, out string first, out int count, out int xp)
    {
        names = first = "";
        count = xp = 0;
        FeedbackUI ui = Instance;
        if (ui == null || ui.eliminatedTime < 0f) return;
        if (ui.eliminatedTime >= EliminatedHold)
        {
            ui.HideEliminated();
            return;
        }
        names = ui.eliminatedNames;
        first = ui.firstEliminated;
        count = ui.eliminatedCount;
        xp = ui.eliminatedXp;
        ui.HideEliminated();
    }

    internal static void Assist(string label, int xp)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        string reward = xp > 0 ? $"  +{xp} XP" : "";
        AddKillFeedNote($"<color={UITheme.Hex(UITheme.HudAccent)}>{label}</color>{reward}");
        Instance.pendingAssist = true;
    }

    internal static void KillCallout(string title, string detail, int multi, bool collateral = false)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        ui.QueueCallout(new HeldCallout { title = title, detail = detail, stars = Mathf.Max(1, multi), gold = true,
            award = collateral ? ui.collateralClip : multi >= 4 ? ui.chainClip : multi == 3 ? ui.tripleClip : multi == 2 ? ui.doubleClip : ui.calloutClip,
            priority = collateral ? HudAttention.Priority.High : HudAttention.Priority.Normal, since = Time.unscaledTime, kill = true });
    }

    private void HideEliminated()
    {
        eliminatedTime = -1f;
        eliminatedCard.gameObject.SetActive(false);
    }

    // A multi-kill or streak for the local player: a dark card with 'stars' gold sparkles (0 for none)
    // over the title and an optional detail line. gold false is the interface's blue, for progress
    // (Gun Game's next form) rather than an achievement. Pops in, holds and fades; a new one replaces
    // the last of the same or lower priority, and waits behind a higher one or while the local player
    // is too pressed for it (HudAttention). sound false: the caller plays its own cue (GameSfx).
    public static void Callout(string title, string detail = null, int stars = 1, bool gold = true, bool sound = true, Sprite icon = null,
        HudAttention.Priority priority = HudAttention.Priority.Normal)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        Instance.QueueCallout(new HeldCallout { title = title, detail = detail, stars = stars, gold = gold, sound = sound, icon = icon,
            priority = priority, since = Time.unscaledTime });
    }

    // The score strip carries the message. A missed sting should never play on respawn.
    internal static bool CanPlayMatchPoint => Instance != null && !Instance.combatSuppressed &&
        Instance.deathRoutine == null && Player.Local != null && !KillReplayView.Showing &&
        (Manager.Instance == null || !Manager.Instance.ShowingReplay);

    private void QueueCallout(HeldCallout held)
    {
        if (CalloutMustWait(held))
        {
            HoldCallout(held);
            return;
        }
        pendingAward = null;
        ShowCallout(held);
    }

    private bool CalloutMustWait(HeldCallout held) =>
        !HudAttention.CanShow(held.priority, Focus) || (calloutRoutine != null && !HudAttention.Replaces(held.priority, calloutPriority))
        || BehindCapshot(held);

    private static bool BehindCapshot(HeldCallout held) =>
        held.kill && HudAttention.WaitsForCapshot(HudFeedback.CapshotHolding, Time.unscaledTime - held.since);

    private void HoldCallout(HeldCallout held)
    {
        foreach (HeldCallout h in heldCallouts) if (h.title == held.title && h.detail == held.detail) return;
        heldCallouts.Add(held);
        if (heldCallouts.Count > HudAttention.MaxHeld)
        {
            // The least important (the oldest of those) goes
            int drop = 0;
            for (int i = 1; i < heldCallouts.Count; i++) if (heldCallouts[i].priority < heldCallouts[drop].priority) drop = i;
            heldCallouts.RemoveAt(drop);
        }
    }

    // The most important callout waiting, once nothing more important is showing and the focus allows
    private void UpdateHeldCallouts()
    {
        if (heldCallouts.Count == 0) return;
        float now = Time.unscaledTime;
        for (int i = heldCallouts.Count - 1; i >= 0; i--)
            if (HudAttention.Stale(heldCallouts[i].priority, now - heldCallouts[i].since, false)) heldCallouts.RemoveAt(i);
        HudAttention.Focus focus = Focus;
        int best = -1;
        // A waiting callout lets the one showing finish unless it is more important, so released
        // callouts of the same priority take turns rather than replacing each other every frame
        for (int i = 0; i < heldCallouts.Count; i++)
            if (HudAttention.CanShow(heldCallouts[i].priority, focus) && (calloutRoutine == null || heldCallouts[i].priority > calloutPriority)
                && !BehindCapshot(heldCallouts[i]) && (best < 0 || heldCallouts[i].priority > heldCallouts[best].priority)) best = i;
        if (best < 0) return;
        HeldCallout next = heldCallouts[best];
        heldCallouts.RemoveAt(best);
        ShowCallout(next);
    }

    private void ShowCallout(HeldCallout held)
    {
        FeedbackUI ui = this;
        string title = held.title, detail = held.detail;
        int stars = held.stars;
        bool gold = held.gold;
        Sprite icon = held.icon;
        // Small screens: a low-priority callout keeps just its title
        if (held.priority == HudAttention.Priority.Low && UITheme.IsPhone) detail = null;
        ui.calloutPriority = held.priority;
        Color accent = gold ? UITheme.Capshot : UITheme.HudAccent;
        ui.calloutAccent.color = accent;
        ui.calloutTitle.color = gold ? UITheme.Capshot : UITheme.HudText;
        ui.calloutTitle.text = title;
        ui.calloutDetail.text = detail ?? "";
        stars = Mathf.Clamp(stars, 0, MaxCalloutStars);
        bool hasDetail = !string.IsNullOrEmpty(detail);
        // Top to bottom: the sparkles, the title, the detail, centred in the card together
        float height = CalloutHeight - 6f;
        float block = (stars > 0 ? 20f : 0f) + 34f + (hasDetail ? 20f : 0f);
        float y = block / 2f;
        if (stars > 0)
        {
            for (int i = 0; i < MaxCalloutStars; i++)
            {
                bool on = i < stars;
                ui.calloutStars[i].gameObject.SetActive(on);
                ui.calloutStars[i].rectTransform.localScale = Vector3.one;
                ui.calloutStars[i].rectTransform.localRotation = Quaternion.identity;
                ui.calloutStars[i].color = accent;
                ui.calloutStars[i].sprite = icon != null ? icon : UITheme.Sparkle;
                if (on) ui.calloutStars[i].rectTransform.anchoredPosition = new Vector2((i - (stars - 1) / 2f) * 18f, y - 8f);
            }
            y -= 20f;
        }
        else foreach (Image star in ui.calloutStars) star.gameObject.SetActive(false);
        ui.calloutTitle.rectTransform.anchoredPosition = new Vector2(0f, y - 17f);
        y -= 34f;
        ui.calloutDetail.rectTransform.anchoredPosition = new Vector2(0f, y - 10f);
        float width = Mathf.Max(ui.calloutTitle.preferredWidth, ui.calloutDetail.preferredWidth) + 64f;
        ui.calloutCard.sizeDelta = new Vector2(Mathf.Max(260f, width), height);
        ui.callout.gameObject.SetActive(true);
        if (ui.calloutRoutine != null) ui.StopCoroutine(ui.calloutRoutine);
        ui.calloutRoutine = ui.StartCoroutine(ui.AnimateCallout(held.award != null && held.award == ui.collateralClip));
        if (held.award != null) ui.pendingAward = held.award;
        else if (held.sound) ui.Play(ui.calloutClip, 0.121f);
    }

    // The start countdown: "GET READY" over the seconds left, popping on each new second. seconds 0 or
    // less hides it.
    public static void Countdown(string caption, int seconds)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        bool show = seconds > 0;
        if (!show)
        {
            ui.countdownShown = -1;
            // FIGHT! hides itself
            if (ui.fightAge < 0f) ui.countdownCard.gameObject.SetActive(false);
            return;
        }
        ui.fightAge = -1f;
        ui.countdownValue.color = UITheme.HudText;
        ui.countdownCaption.text = caption;
        if (seconds == ui.countdownShown && ui.countdownCard.gameObject.activeSelf) return;
        ui.countdownShown = seconds;
        ui.countdownValue.text = seconds.ToString();
        // A tick each second, sharper for the last three
        ui.Play(seconds <= 3 ? GameSfx.TickFinal : GameSfx.Tick, seconds <= 3 ? 0.076f : 0.098f);
        ui.countdownPop = 0f;
        ui.countdownCard.gameObject.SetActive(true);
    }

    // The countdown's end: FIGHT! pops on the countdown card, holds briefly and fades
    public static void Fight()
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        ui.countdownShown = -1;
        ui.countdownCaption.text = "";
        ui.countdownValue.text = "FIGHT!";
        ui.countdownValue.color = UITheme.HudAccent;
        ui.countdownPop = 0f;
        ui.fightAge = 0f;
        ui.countdownGroup.alpha = 1f;
        ui.countdownCard.gameObject.SetActive(true);
    }

    // Objective feedback beside your score (PlaceObjectiveCard), such as "CAP COLLECTED" over "+1" over
    // "TEAM SCORE". 'color' is the title and accent: blue for scoring, muted for a denial.
    public static void Objective(string title, string value, string detail, Color color, Sprite icon = null)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        ui.pickupPoints = ui.pickupXp = ui.pickupHighlight = 0;
        ui.objectiveTitle.text = title;
        ui.objectiveTitle.color = color;
        ui.objectiveAccent.color = color;
        ui.objectiveValue.text = value ?? "";
        ui.objectiveDetail.text = detail ?? "";
        float width = Mathf.Max(ui.objectiveTitle.preferredWidth, ui.objectiveValue.preferredWidth, ui.objectiveDetail.preferredWidth) + 48f;
        bool hasIcon = icon != null;
        bool hasValue = !string.IsNullOrEmpty(value);
        ui.objectiveIcon.rectTransform.localScale = Vector3.one;
        ui.objectiveIcon.sprite = icon;
        ui.objectiveIcon.color = color;
        ui.objectiveIcon.gameObject.SetActive(hasIcon);
        UITheme.Place(ui.objectiveIcon.rectTransform, new Vector2(0f,.5f), new Vector2(14f,0f), new Vector2(32f,32f));
        ui.objectiveValue.gameObject.SetActive(hasValue);
        // Icon callouts use the same typography/accent and a compact two-row layout if there is no score.
        UITheme.Row(ui.objectiveTitle.rectTransform, hasValue ? 10f : 8f, 20f);
        UITheme.Row(ui.objectiveDetail.rectTransform, hasValue ? 62f : 31f, 18f);
        foreach (Text label in new[] { ui.objectiveTitle, ui.objectiveValue, ui.objectiveDetail })
        {
            RectTransform rect = label.rectTransform;
            rect.offsetMin = new Vector2(hasIcon ? 56f : 16f, rect.offsetMin.y);
            rect.offsetMax = new Vector2(-16f, rect.offsetMax.y);
        }
        ui.objectiveCard.sizeDelta = new Vector2(Mathf.Max(200f, width + (hasIcon ? 40f : 0f)), hasValue ? 86f : 58f);
        ui.objectiveTime = 0f;
        ui.PlaceObjectiveCard();
        ui.objectiveGroup.alpha = 0f;
        ui.objectiveCard.gameObject.SetActive(true);
    }

    // The match is ending: every combat notification goes, so the final replay and results start clean
    public static void ClearCombat()
    {
        HudFeedback.ClearCombat();
        if (Instance == null) return;
        FeedbackUI ui = Instance;
        ui.combatSuppressed = true;
        ui.HideEliminated();
        ui.objectiveTime = -1f;
        ui.objectiveCard.gameObject.SetActive(false);
        ui.countdownShown = -1;
        ui.countdownPop = -1f;
        ui.fightAge = -1f;
        ui.countdownGroup.alpha = 1f;
        ui.countdownCard.gameObject.SetActive(false);
        if (ui.calloutRoutine != null) ui.StopCoroutine(ui.calloutRoutine);
        ui.calloutRoutine = null;
        ui.callout.gameObject.SetActive(false);
        ui.heldCallouts.Clear();
        if (ui.deathRoutine != null) ui.StopCoroutine(ui.deathRoutine);
        ui.deathRoutine = null;
        ui.deathCard.gameObject.SetActive(false);
        while (ui.feedRows.Count > 0) ui.ReleaseFeedRow(ui.feedRows[ui.feedRows.Count - 1]);
        ui.pendingHit = ui.pendingHead = ui.pendingKill = ui.pendingCapshotKill = ui.pendingShield = false;
        ui.pendingStrength = 0f;
        ui.pendingSnatch = ui.pendingAssist = false;
        ui.pendingCap = null;
        ui.pendingCapRank = 0;
        ui.pendingAward = null;
        ui.flashAlpha = ui.spawnGlow = 0f;
        ui.sideAlpha = Vector3.zero;
        ui.ShowEdgeGlows();
        ui.lowHealthAmount = ui.lowHealthShown = 0f;
        ui.lowHealthFrame = -1;
        ui.downedFrame = -1;
        ui.downedShown = 0f;
        ui.UpdateDowned();
        Color flash = ui.damageFlash.color;
        flash.a = 0f;
        ui.damageFlash.color = flash;
        Color edge = ui.lowHealthEdge.color;
        edge.a = 0f;
        ui.lowHealthEdge.color = edge;
        foreach (DamageIndicator indicator in ui.damageIndicators)
        {
            indicator.timeLeft = 0f;
            indicator.pivot.gameObject.SetActive(false);
        }
    }

    // The local player reached a new level: a fanfare, a moment later so it doesn't land on top of
    // the kill (or results) sound that earned it
    public static void LevelUp()
    {
        if (Instance == null) return;
        Instance.StartCoroutine(Instance.PlayLater(Instance.levelUpClip, 0.211f, 0.25f));
    }

    private IEnumerator PlayLater(AudioClip clip, float clipVolume, float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        Play(clip, clipVolume);
    }

    // An award comes up on the awards screen at the end of a match
    public static void AwardShown()
    {
        if (Instance == null) return;
        Instance.Play(GameSfx.Award, 0.099f);
    }

    // Only consecutive scoring pickups share a card. Any other objective breaks the group.
    internal static void CapScore(bool team, bool aerial, bool steal, int run, int xp)
    {
        FeedbackUI ui = Instance;
        if (ui == null || ui.combatSuppressed) return;
        bool group = run > 1 && ui.pickupPoints > 0 && ui.objectiveTime >= 0f && ui.objectiveTime < .45f;
        int points = group ? ui.pickupPoints + 1 : 1;
        int total = group ? ui.pickupXp + xp : xp;
        // Keep a catch ahead of a ground steal and a steal ahead of a normal collection.
        // Rank the actual events so a ground steal plus an air catch cannot invent an air steal.
        int highlight = (aerial ? 2 : 0) + (steal ? 1 : 0);
        if (group) highlight = Mathf.Max(highlight, ui.pickupHighlight);
        string title = highlight == 3 ? "AIR STEAL" : highlight == 2 ? "AIR CATCH" :
            highlight == 1 ? "CAP STOLEN" : "CAP COLLECTED";
        string detail = (team ? "TEAM SCORE" : "SCORE") + (total > 0 ? $"  ·  +{total} XP" : "");
        if (run >= 2) detail += $"  ·  {run} CAP STREAK";
        Color tint = highlight >= 2 || run >= 2 ? UITheme.Capshot : UITheme.HudAccent;
        Objective(title, $"+{points}", detail, tint, highlight >= 2 ? UITheme.Sparkle : UITheme.ObjectiveCapIcon);
        ui.pickupHighlight = highlight;
        ui.pickupPoints = points;
        ui.pickupXp = total;
        if (group) ui.objectiveGroup.alpha = 1f;
    }

    internal static void CapPickupSound(bool denied, bool aerial, int run, bool steal = false)
    {
        FeedbackUI ui = Instance;
        if (ui == null || ui.combatSuppressed) return;
        // Several pickups can arrive on one tick. Keep one melodic cue above the world pops.
        int rank = aerial ? 6 : steal ? 5 : denied ? 4 : run >= 4 ? 3 : run >= 2 ? 2 : 1;
        if (rank < ui.pendingCapRank) return;
        ui.pendingCapRank = rank;
        ui.pendingCap = denied ? (aerial ? ui.airDenyClip : ui.denyClip) : aerial ? ui.catchClip :
            steal ? ui.stealClip : run >= 4 ? ui.longChainClip : run >= 2 ? ui.streakClip : ui.capClip;
    }

    // Local player picked up ammo
    public static void Pickup()
    {
        if (Instance == null || Instance.combatSuppressed) return;
        Instance.Play(Instance.pickupClip, 0.154f);
    }

    // Local player got a kill: louder, and grander for a cap shot (headshot). Normally played by the
    // hit confirmation (ConfirmHit); kept for anything that confirms a kill another way.
    public static void Kill(bool headshot = false)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        Instance.PlayKillSound(headshot);
    }

    // The local player died: the drone powering down
    public static void Died()
    {
        if (Instance == null || Instance.combatSuppressed) return;
        Instance.Play(Instance.deathClip, 0.266f);
        Rumble.Pulse(0.9f, 0.3f, 0.7f);
    }

    internal static Color KillerNameTint(Color color) => Color.Lerp(color, Color.white, .6f);

    // The death screen until respawning. killerName is null when nobody else got the kill; then
    // 'headline' says what happened instead (a fall, your own grenade), or ELIMINATED. duration is the
    // time to the respawn, counted down under it.
    public static void ShowDeath(string killerName, string weaponName, bool headshot, float duration, string headline = null, System.Func<float> remaining = null, Color? killerColor = null, string duel = null, string tag = null)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;

        // Killed by someone: ELIMINATED BY over their name. Otherwise what happened (a fall, your own
        // grenade) is the big line, or just ELIMINATED.
        bool byOther = !string.IsNullOrEmpty(killerName);
        ui.deathHeading.text = byOther ? "ELIMINATED BY" + (tag == null ? "" : "   ·   " + tag) : "";
        ui.deathHeading.color = headshot ? UITheme.Capshot : UITheme.Danger;
        ui.deathDivider.color = headshot ? UITheme.Capshot : UITheme.AnnounceDivider;
        ui.deathName.color = byOther && killerColor.HasValue ? KillerNameTint(killerColor.Value) : UITheme.HudText;
        ui.deathName.text = byOther ? TextRules.Truncate(killerName, TextRules.MaxNameLength).ToUpperInvariant()
            : string.IsNullOrEmpty(headline) ? "ELIMINATED" : headline;
        ui.deathName.rectTransform.anchoredPosition = new Vector2(0f, byOther ? -38f : -24f);

        // The weapon row (its icon and name), then CAPSHOT with the sparkle, each only when there is one
        float y = 108f;
        Sprite weaponIcon = WeaponIcon(weaponName);
        bool hasWeapon = !string.IsNullOrEmpty(weaponName);
        ui.deathWeaponRow.gameObject.SetActive(hasWeapon);
        if (hasWeapon)
        {
            ui.deathWeapon.text = weaponName.ToUpperInvariant();
            LayoutIconRow(ui.deathWeaponRow, ui.deathWeaponIcon, ui.deathWeapon, weaponIcon, y);
            y += 28f;
        }
        ui.deathCapshotRow.gameObject.SetActive(headshot);
        if (headshot)
        {
            LayoutIconRow(ui.deathCapshotRow, ui.deathCapshotIcon, ui.deathCapshot, UITheme.Sparkle, y);
            y += 28f;
        }
        ui.duelText.text = byOther ? duel ?? "" : "";
        bool showDuel = !string.IsNullOrEmpty(ui.duelText.text);
        ui.duelText.gameObject.SetActive(showDuel);
        if (showDuel)
        {
            ui.duelText.rectTransform.anchoredPosition = new Vector2(0f, -y);
            y += 28f;
        }
        bool rows = hasWeapon || headshot || showDuel;
        ui.deathDivider.gameObject.SetActive(rows);
        float height = (rows ? y : 96f) + 40f;
        ui.deathCard.sizeDelta = new Vector2(DeathCardWidth, height);

        ui.HideEliminated();
        ui.objectiveTime = -1f;
        ui.objectiveCard.gameObject.SetActive(false);
        foreach (DamageIndicator indicator in ui.damageIndicators)
        {
            indicator.timeLeft = 0f;
            indicator.pivot.gameObject.SetActive(false);
        }

        if (ui.deathRoutine != null) ui.StopCoroutine(ui.deathRoutine);
        ui.deathRoutine = ui.StartCoroutine(ui.DeathText(duration, remaining));
    }

    // Kept for callers of the old icon API; small Capshot indicators use the shared sparkle.
    public static Sprite CapshotIcon => UITheme.Sparkle;
    // The callout's place, from the top of the screen: below the timer (and the touch SCORE and II
    // buttons beside it). CalloutBottom is where the XP popup's space starts.
    internal const float CalloutTop = 128f;
    private const float CalloutHeight = 90f;
    // Where the XP popup's space starts, below any mode HUD under the score strip (TopClearance)
    public static float CalloutBottom => CalloutTop + TopClearance + CalloutHeight;
    // A callout or the countdown is using the space above that
    internal static bool TopCardShowing => Instance != null && (Instance.calloutRoutine != null
        || (Instance.countdownCard != null && Instance.countdownCard.gameObject.activeSelf));

    // Room taken under the score strip by the mode's own HUD (Domination's A/B/C chips): the callouts,
    // countdown and XP popup move down by it (Manager.TopHudClearance, followed in Update)
    public static float TopClearance => Manager.TopHudClearance;
    private float placedClearance = -1f;

    private void PlaceTopCards()
    {
        placedClearance = TopClearance;
        if (callout != null) callout.anchoredPosition = new Vector2(0f, -CalloutTop - placedClearance - TopInset);
        if (countdownCard != null) countdownCard.anchoredPosition = new Vector2(0f, -CalloutTop - placedClearance - TopInset);
    }

    // Below the crosshair, the objective card's top on touch screens: the second row, or under the
    // capture status while that shows (Manager.CaptureStatusHeight)
    private static float ObjectiveTop => UITheme.AnnounceSecondRow
        + (Manager.CaptureStatusHeight > 0f ? Manager.CaptureStatusHeight + UITheme.AnnounceRowGap : 0f);
    // The gap between the objective card and the score strip's left (your) side
    private const float ObjectiveScoreGap = 12f;

    // Objective feedback sits beside your score, the left of the score strip, tops aligned, so a cap
    // collected reads as the score going up and stays clear of the crosshair. On touch screens the
    // strip shrinks and has the SCORE and pause buttons beside it, so the card stays under the crosshair.
    private void PlaceObjectiveCard()
    {
        if (objectiveCard == null) return;
        float x = UITheme.TimerSize.x * 0.5f + UITheme.ScoreSideWidth + ObjectiveScoreGap;
        // A narrow window without room beside the strip also keeps it under the crosshair
        RectTransform canvasRect = root.parent as RectTransform;
        bool fits = canvasRect == null || x + objectiveCard.sizeDelta.x <= canvasRect.rect.width * 0.5f - leftInset - 20f;
        if (TouchControls.UsingTouch || !fits)
        {
            objectiveCard.anchorMin = objectiveCard.anchorMax = new Vector2(0.5f, 0.5f);
            objectiveCard.pivot = new Vector2(0.5f, 1f);
            objectiveCard.anchoredPosition = new Vector2(0f, -ObjectiveTop);
            return;
        }
        objectiveCard.anchorMin = objectiveCard.anchorMax = new Vector2(0.5f, 1f);
        objectiveCard.pivot = new Vector2(1f, 1f);
        objectiveCard.anchoredPosition = new Vector2(-x, -UITheme.ScoreStripTop - TopInset);
    }

    private const float CapshotIconSize = 16f;
    private const float IconGap = 6f;
    // The gold of the logo's sparkle
    public const string CapshotColor = "#ffcc4d";

    // Right to left: victim, Capshot sparkle, weapon, killer. Unknown weapons use a text tag.
    public static void AddKillFeed(string killer, string victim, string weapon, bool headshot, bool involvesMe, string killerColor = null, string victimColor = null)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        FeedRow row = ui.TakeFeedRow(involvesMe, 22, Color.white);
        row.isNote = false;
        row.killerName = killer;
        row.victimName = string.IsNullOrEmpty(victim) ? "PLAYER" : victim;
        row.weaponName = weapon;
        row.killerColor = killerColor ?? "#ffffff";
        row.victimColor = victimColor ?? "#ffffff";
        row.headshot = headshot;
        ui.LayoutFeedEntry(row);
        ui.ShowFeedRow(row);
    }

    // The kill feed's weapon icons, by the name the host sends: the gun forms' images, a ring for the
    // plasma grenade, a hand holding up a cap for a snatch, a punching hand for a shove, none for
    // anything else (a fall). Looked up once and cached. The menus' player cards use it for the main gun.
    private static Dictionary<string, Sprite> weaponIcons;

    internal static Sprite WeaponIcon(string weapon)
    {
        if (string.IsNullOrEmpty(weapon)) return null;
        if (weaponIcons == null)
        {
            weaponIcons = new Dictionary<string, Sprite>(System.StringComparer.OrdinalIgnoreCase);
            GameObject prefab = Resources.Load<GameObject>("Player");
            Weapon template = prefab != null ? prefab.GetComponent<Weapon>() : null;
            if (template != null && template.loadout != null)
            {
                foreach (Gun gun in template.loadout)
                {
                    Sprite sprite = gun != null ? HudFeedback.IconFor(gun.image) : null;
                    if (sprite != null && !string.IsNullOrEmpty(gun.gunName)) weaponIcons[gun.gunName] = sprite;
                }
            }
            weaponIcons[Manager.PlasmaWeaponName] = UITheme.Ring;
            weaponIcons[Manager.SnatchWeaponName] = UITheme.SnatchIcon;
            weaponIcons[Manager.ShoveWeaponName] = UITheme.ShoveIcon;
        }
        return weaponIcons.TryGetValue(weapon, out Sprite icon) ? icon : null;
    }

    // A line of its own in the kill feed, like "VOLT IS ON A KILLING SPREE", in light grey. The text is
    // the caller's (names in it must already be escaped).
    public static void AddKillFeedNote(string text)
    {
        if (Instance == null || Instance.combatSuppressed) return;
        FeedbackUI ui = Instance;
        FeedRow row = ui.TakeFeedRow(false, 20, new Color(0.88f, 0.88f, 0.88f));
        row.isNote = true;
        row.note = text ?? "";
        ui.LayoutFeedEntry(row);
        ui.ShowFeedRow(row);
    }

    // Kill feed rows: each on its own dark, see-through plate sized to its text, so the names stay
    // readable over a bright sky. Your own kills and deaths get a raised plate and an accent stripe.
    // Rows are made once and reused (feedPool): a busy match adds one every second or so.
    internal static Rect FeedBounds(float right, float top)
    {
        float width = Mathf.Min(340f, right * .6f);
        float height = TouchControls.UsingTouch ? 230f : 150f;
        return new Rect(right - width, top - height, width, height);
    }

    private static int MobileFeedRows => TouchControls.PhoneHud ? 2 : 3;
    private const float FeedRowHeight = 33f;
    private const float FeedRowGap = 5f;
    private const float FeedPadding = 12f;
    private const float FeedSlideTime = 0.15f;
    private const float FeedFadeTime = 0.5f;
    private const float FeedMaxWidth = 600f;
    private const int MaxFeedRows = 5;
    private const int FeedNameLength = 14;
    private const float FeedWeaponHeight = 20f, FeedWeaponMaxWidth = 44f;
    private static readonly Color FeedPlate = new Color(UITheme.HudSurface.r, UITheme.HudSurface.g, UITheme.HudSurface.b, 0.6f);
    private static readonly Color FeedPlateMine = new Color(0.149f, 0.216f, 0.29f, 0.88f);
    // Your own rows: the accent, which means "you" across the HUD (gold is kept for cap shots)
    private static readonly Color FeedStripe = UITheme.HudAccent;

    private class FeedRow
    {
        public RectTransform rect, plate;
        public CanvasGroup group;
        public Image plateImage, stripe, icon, weapon;
        public Text text, killer;
        public string killerName, victimName, weaponName, killerColor, victimColor, note;
        public bool isNote, headshot;
        // Seconds shown (scaled, for how long it stays) and since it appeared (unscaled, for the slide in)
        public float age, slide;
    }

    // Showing, newest first; and put away for reuse
    private readonly List<FeedRow> feedRows = new List<FeedRow>();
    private readonly Stack<FeedRow> feedPool = new Stack<FeedRow>();

    private FeedRow BuildFeedRow()
    {
        FeedRow row = new FeedRow();
        GameObject entry = new GameObject("Kill Feed Row", typeof(RectTransform));
        row.rect = (RectTransform)entry.transform;
        row.rect.SetParent(killFeed, false);
        row.rect.anchorMin = row.rect.anchorMax = row.rect.pivot = new Vector2(1f, 1f);
        row.rect.sizeDelta = new Vector2(killFeed.sizeDelta.x, FeedRowHeight);
        // Faded with a CanvasGroup (slides in, fades out), so coloured names fade too
        row.group = entry.AddComponent<CanvasGroup>();
        row.group.interactable = row.group.blocksRaycasts = false;

        Image plate = UITheme.NewImage("Plate", row.rect, FeedPlate, UITheme.ControlRadius);
        row.plateImage = plate;
        row.plate = plate.rectTransform;
        row.plate.anchorMin = row.plate.anchorMax = row.plate.pivot = new Vector2(1f, 0.5f);
        row.plate.anchoredPosition = Vector2.zero;
        row.plate.sizeDelta = new Vector2(0f, FeedRowHeight);

        row.stripe = UITheme.NewImage("Stripe", row.plate, FeedStripe, 1.5f);
        RectTransform stripeRect = row.stripe.rectTransform;
        stripeRect.anchorMin = new Vector2(0f, 0f);
        stripeRect.anchorMax = new Vector2(0f, 1f);
        stripeRect.pivot = new Vector2(0f, 0.5f);
        stripeRect.offsetMin = new Vector2(0f, 3f);
        stripeRect.offsetMax = new Vector2(4f, -3f);

        row.text = NewText("Text", row.rect, 20, TextAnchor.MiddleRight);

        row.icon = NewImage("Capshot Icon", row.rect, UITheme.Capshot);
        row.icon.sprite = UITheme.Sparkle;
        row.icon.preserveAspect = true;
        RectTransform iconRect = row.icon.rectTransform;
        iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(1f, 0.5f);
        iconRect.sizeDelta = new Vector2(CapshotIconSize, CapshotIconSize);

        row.weapon = NewImage("Weapon Icon", row.rect, Color.white);
        row.weapon.preserveAspect = true;
        RectTransform weaponRect = row.weapon.rectTransform;
        weaponRect.anchorMin = weaponRect.anchorMax = weaponRect.pivot = new Vector2(1f, 0.5f);

        row.killer = NewText("Killer", row.rect, 20, TextAnchor.MiddleRight);
        return row;
    }

    // A row ready to fill in: from the pool or new, with only its main text showing
    private FeedRow TakeFeedRow(bool involvesMe, int fontSize, Color textColor)
    {
        FeedRow row = feedPool.Count > 0 ? feedPool.Pop() : BuildFeedRow();
        row.rect.SetAsLastSibling();
        row.stripe.enabled = involvesMe;
        row.plateImage.color = involvesMe ? FeedPlateMine : FeedPlate;
        row.text.fontSize = fontSize;
        row.text.color = textColor;
        row.icon.enabled = false;
        row.weapon.enabled = false;
        row.killer.enabled = false;
        row.killer.text = "";
        row.age = row.slide = 0f;
        row.group.alpha = 0f;
        return row;
    }

    // The row's text: the full row, minus the padding and 'right' more on the right
    private static void FeedInset(RectTransform rect, float right)
    {
        Stretch(rect);
        rect.offsetMin = new Vector2(FeedPadding, 0f);
        rect.offsetMax = new Vector2(-(FeedPadding + right), 0f);
    }

    private static void FitKillFeedEntry(FeedRow row, float contentWidth)
    {
        row.plate.sizeDelta = new Vector2(Mathf.Min(row.rect.rect.width, contentWidth + FeedPadding * 2f), FeedRowHeight);
    }

    private static string FeedName(string name, int length, string color)
    {
        if (string.IsNullOrEmpty(name)) return "";
        return $"<color={color}>{TextRules.Escape(TextRules.Truncate(name, length))}</color>";
    }

    // Measure both names with the actual font and shorten them until the row fits its safe area.
    private void LayoutFeedEntry(FeedRow row)
    {
        row.rect.sizeDelta = new Vector2(killFeed.sizeDelta.x, FeedRowHeight);
        FeedInset(row.text.rectTransform, 0f);
        row.icon.enabled = row.weapon.enabled = row.killer.enabled = false;
        if (row.isNote)
        {
            row.text.text = row.note;
            row.text.horizontalOverflow = HorizontalWrapMode.Wrap;
            row.text.verticalOverflow = VerticalWrapMode.Truncate;
            row.text.resizeTextForBestFit = true;
            row.text.resizeTextMinSize = 12;
            row.text.resizeTextMaxSize = row.text.fontSize;
            FitKillFeedEntry(row, row.text.preferredWidth);
            return;
        }

        row.text.horizontalOverflow = HorizontalWrapMode.Overflow;
        row.text.verticalOverflow = VerticalWrapMode.Overflow;
        row.text.resizeTextForBestFit = false;
        int length = TouchControls.UsingTouch ? (TouchControls.PhoneHud ? 8 : 10) : FeedNameLength;
        string killer = TextRules.Truncate(row.killerName, length);
        string victim = TextRules.Truncate(row.victimName, length);
        Sprite weaponIcon = WeaponIcon(row.weaponName);
        string weapon = TextRules.Truncate(string.IsNullOrEmpty(row.weaponName) ? "?" : row.weaponName.ToUpperInvariant(), FeedNameLength);
        float weaponWidth = weaponIcon != null
            ? Mathf.Min(FeedWeaponMaxWidth, FeedWeaponHeight * weaponIcon.rect.width / Mathf.Max(1f, weaponIcon.rect.height))
            : 0f;
        float iconWidth = (row.headshot ? CapshotIconSize + IconGap : 0f) + (weaponIcon != null ? weaponWidth + IconGap : 0f);
        float available = Mathf.Max(0f, row.rect.rect.width - FeedPadding * 2f);
        int killerLength = killer.Length, victimLength = victim.Length, weaponLength = weapon.Length;
        float x;
        while (true)
        {
            row.text.text = FeedName(victim, victimLength, row.victimColor);
            string left = FeedName(killer, killerLength, row.killerColor);
            if (weaponIcon == null)
            {
                string tag = $"<color={UITheme.Hex(UITheme.HudMuted)}>[{TextRules.Escape(TextRules.Truncate(weapon, weaponLength))}]</color>";
                left = left.Length > 0 ? left + "  " + tag : tag;
            }
            row.killer.text = left;
            x = row.text.preferredWidth + IconGap + iconWidth;
            if (x + row.killer.preferredWidth <= available) break;
            if (killerLength > 4 && (victimLength <= 4 || row.killer.preferredWidth >= row.text.preferredWidth)) killerLength--;
            else if (victimLength > 4) victimLength--;
            else if (weaponIcon == null && weaponLength > 4) weaponLength--;
            else break;
        }

        float position = row.text.preferredWidth + IconGap;
        if (row.headshot)
        {
            row.icon.enabled = true;
            row.icon.rectTransform.anchoredPosition = new Vector2(-(FeedPadding + position), 0f);
            position += CapshotIconSize + IconGap;
        }
        if (weaponIcon != null)
        {
            row.weapon.sprite = weaponIcon;
            row.weapon.color = UITheme.HudText;
            row.weapon.enabled = true;
            row.weapon.rectTransform.sizeDelta = new Vector2(weaponWidth, FeedWeaponHeight);
            row.weapon.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            row.weapon.rectTransform.localScale = new Vector3(-1f, 1f, 1f);
            row.weapon.rectTransform.anchoredPosition = new Vector2(-(FeedPadding + position + weaponWidth * 0.5f), 0f);
        }
        row.killer.enabled = true;
        FeedInset(row.killer.rectTransform, x);
        FitKillFeedEntry(row, x + row.killer.preferredWidth);
    }

    private void ShowFeedRow(FeedRow row)
    {
        row.rect.gameObject.SetActive(true);
        feedRows.Insert(0, row);
        int limit = Mathf.Clamp(maxKillFeedEntries, 0, TouchControls.UsingTouch ? MobileFeedRows : MaxFeedRows);
        while (feedRows.Count > limit) ReleaseFeedRow(feedRows[feedRows.Count - 1]);
        LayoutKillFeed();
    }

    private void ReleaseFeedRow(FeedRow row)
    {
        feedRows.Remove(row);
        row.rect.gameObject.SetActive(false);
        feedPool.Push(row);
    }

    // Each row slides in a little from the right and fades up, so a new kill catches the eye, stays
    // killFeedTime seconds, then fades out. Only the row's x moves here; LayoutKillFeed owns its y.
    private void UpdateKillFeed()
    {
        bool removed = false;
        float hold = TouchControls.UsingTouch ? Mathf.Min(killFeedTime, 2.6f) : killFeedTime;
        for (int i = feedRows.Count - 1; i >= 0; i--)
        {
            FeedRow row = feedRows[i];
            row.age += Time.deltaTime;
            float alpha = 1f;
            if (row.slide < FeedSlideTime)
            {
                row.slide += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(row.slide / FeedSlideTime);
                k = 1f - (1f - k) * (1f - k);
                alpha = k;
                row.rect.anchoredPosition = new Vector2(24f * (1f - k), row.rect.anchoredPosition.y);
            }
            if (row.age > hold)
            {
                float fade = (row.age - hold) / FeedFadeTime;
                if (fade >= 1f)
                {
                    ReleaseFeedRow(row);
                    removed = true;
                    continue;
                }
                alpha = Mathf.Min(alpha, 1f - fade);
            }
            if (row.group.alpha != alpha) row.group.alpha = alpha;
        }
        if (removed) LayoutKillFeed();
    }

    #endregion

    #region Update

    private Vector2 killFeedInset = new Vector2(-1f, -1f);

    private void Update()
    {
        UpdateHeldCallouts();
        // The kill feed keeps to the HUD's centred area and the safe area (HudRules.EdgeInsets)
        RectTransform canvasRect = root.parent as RectTransform;
        if (canvasRect != null)
        {
            HudRules.EdgeInsets(canvasRect.rect.width, canvasRect.rect.height, Screen.width, Screen.height, Screen.safeArea,
                out float left, out float right, out float bottom, out float top);
            leftInset = left;
            bool touch = TouchControls.UsingTouch;
            float safeWidth = canvasRect.rect.width - left - right;
            // The elimination plate stays on the camera axis even with a one-sided notch.
            float centered = canvasRect.rect.width - 2f * Mathf.Max(left, right);
            float limit = Mathf.Clamp((centered - 24f) / 1.08f, 144f, 640f);
            if (!Mathf.Approximately(limit, eliminationWidth))
            {
                eliminationWidth = limit;
                if (eliminatedTime >= 0f) LayoutElimination();
            }
            if (deathCard.gameObject.activeSelf)
            {
                PlaceDeathCard(canvasRect, safeWidth, canvasRect.rect.height - top - bottom, left, right, bottom);
            }
            float feedScale = touch ? Mathf.Min(.84f * TouchControls.HudFactor, safeWidth * .25f / 245f) : 1f;
            feedScale = Mathf.Max(.25f, feedScale);
            killFeed.localScale = new Vector3(feedScale, feedScale, 1f);
            float width = Mathf.Min(FeedMaxWidth, Mathf.Max(0f, touch ? Mathf.Min(310f, safeWidth * .25f / feedScale) : safeWidth - 40f));
            if (touch)
                while (feedRows.Count > MobileFeedRows) ReleaseFeedRow(feedRows[feedRows.Count - 1]);
            if (!Mathf.Approximately(width, killFeed.sizeDelta.x))
            {
                killFeed.sizeDelta = new Vector2(width, killFeed.sizeDelta.y);
                foreach (FeedRow row in feedRows) LayoutFeedEntry(row);
            }
            if (touch) killFeed.anchoredPosition = new Vector2(-20f - right, -112f - top);
            else killFeed.anchoredPosition = new Vector2(-20f - right, -20f - top);
            Vector2 inset = new Vector2(right, top);
            if (inset != killFeedInset || !Mathf.Approximately(placedClearance, TopClearance))
            {
                killFeedInset = inset;
                TopInset = top;
                PlaceTopCards();
            }
        }

        // Damage flash
        if (flashAlpha > 0f)
        {
            flashAlpha = Mathf.Max(0f, flashAlpha - Time.deltaTime * (maxFlashAlpha / flashFadeTime));
        }
        Color flash = damageFlash.color;
        flash.a = flashAlpha;
        damageFlash.color = flash;
        // The side that was hit lingers a little longer than the flash all round
        sideAlpha = Vector3.MoveTowards(sideAlpha, Vector3.zero, Time.deltaTime * (maxFlashAlpha / flashFadeTime) * .6f);
        spawnGlow = Mathf.Max(0f, spawnGlow - Time.deltaTime / SpawnGlowTime);
        ShowEdgeGlows();
        // What a fresh hit covers where the flash and its heaviest side overlap
        float hitCover = 1f - (1f - flashAlpha) * (1f - Mathf.Max(sideAlpha.x, Mathf.Max(sideAlpha.y, sideAlpha.z)));

        // Low health: a pulse from about 70 to 140 beats a minute as health drops
        float lowTarget = lowHealthFrame >= Time.frameCount - 1 ? lowHealthAmount : 0f;
        lowHealthShown = Mathf.MoveTowards(lowHealthShown, lowTarget, Time.deltaTime * 2f);
        if (lowHealthShown > 0f)
        {
            float before = pulsePhase;
            pulsePhase += Time.deltaTime * Mathf.Lerp(1.2f, 2.3f, lowHealthShown);
            // A heartbeat just ahead of each pulse's peak (at every half phase), louder as health drops
            if (Mathf.Floor(before - 0.4f) != Mathf.Floor(pulsePhase - 0.4f) && !combatSuppressed)
                Play(GameSfx.Heartbeat, 0.25f + 0.48f * lowHealthShown);
            float beat = Mathf.Pow(Mathf.Abs(Mathf.Sin(pulsePhase * Mathf.PI)), 4f);
            Color edge = lowHealthEdge.color;
            // Both overlays use the same edge mask. Let a fresh hit take priority without
            // stacking two full red layers when a low-health heartbeat peaks.
            bool reduced = GameSettings.ReducedMotion;
            float pulse = lowHealthShown * (reduced ? .11f : .08f + .11f * beat);
            float edgeLimit = reduced ? .17f : TouchControls.UsingTouch ? .22f : .30f;
            edge.a = Mathf.Min(pulse, Mathf.Max(0f, edgeLimit - hitCover) / (1f - hitCover));
            lowHealthEdge.color = edge;
        }
        else if (lowHealthEdge.color.a > 0f)
        {
            Color edge = lowHealthEdge.color;
            edge.a = 0f;
            lowHealthEdge.color = edge;
        }

        UpdateDowned();
        UpdateDamageIndicators();
        UpdateEliminated();
        UpdateAnnouncements();
        UpdateKillFeed();
        // The replay owns the screen. Keep aging the live feed but don't draw it over replay chrome.
        bool showLiveFeed = GameSettings.ShowKillFeed && !KillReplayView.Showing;
        if (killFeed.gameObject.activeSelf != showLiveFeed) killFeed.gameObject.SetActive(showLiveFeed);
    }

    private void ShowEdgeGlows()
    {
        for (int i = 0; i < damageSides.Length; i++)
        {
            Color side = damageSides[i].color;
            side.a = sideAlpha[i];
            damageSides[i].color = side;
        }
        Color glow = spawnEdge.color;
        glow.a = (GameSettings.ReducedMotion ? .1f : .2f) * Mathf.SmoothStep(0f, 1f, spawnGlow);
        spawnEdge.color = glow;
    }

    // Damage from right on top of you (a grenade stuck to you) has no direction to show
    private bool HasDirection(Vector3 source) =>
        viewer != null && Vector3.ProjectOnPlane(source - viewer.position, Vector3.up).sqrMagnitude >= 0.75f * 0.75f;

    // Where a source is, in degrees clockwise from where the local player faces (seen from above)
    private float AngleTo(Vector3 source)
    {
        if (viewer == null) return 0f;
        Vector3 forward = Vector3.ProjectOnPlane(viewer.forward, Vector3.up);
        Vector3 toSource = Vector3.ProjectOnPlane(source - viewer.position, Vector3.up);
        return Vector3.SignedAngle(forward, toSource, Vector3.up);
    }

    // Refresh a nearby arc, or reuse the one closest to fading when all are in use.
    private void AddDamageIndicator(Vector3 source, float strength, bool pvp)
    {
        if (!HasDirection(source)) return;
        float angle = AngleTo(source);
        DamageIndicator pick = null;
        float closest = float.PositiveInfinity;
        foreach (DamageIndicator a in damageIndicators)
        {
            if (a.timeLeft <= 0f) continue;
            float bearing = AngleTo(a.source);
            if (!HudRules.SameDirection(bearing, angle, DamageIndicatorMerge)) continue;
            float separation = Mathf.Abs(Mathf.DeltaAngle(bearing, angle));
            if (separation >= closest) continue;
            closest = separation;
            pick = a;
        }
        bool refreshed = pick != null;
        if (pick == null)
        {
            foreach (DamageIndicator a in damageIndicators)
            {
                if (a.timeLeft <= 0f) { pick = a; break; }
            }
        }
        if (pick == null && damageIndicators.Count < MaxDamageIndicators) pick = NewDamageIndicator();
        if (pick == null)
        {
            pick = damageIndicators[0];
            foreach (DamageIndicator a in damageIndicators) if (a.timeLeft < pick.timeLeft) pick = a;
        }

        // Only the same bearing carries strength forward. Let old hits decay with their arc
        // so a stream of light hits cannot keep a heavy hit at full emphasis indefinitely.
        float remaining = refreshed ? Mathf.Clamp01(pick.timeLeft / Mathf.Max(.001f, pick.duration)) : 0f;
        pick.strength = Mathf.Max(strength, pick.strength * remaining);
        pick.source = source;
        pick.duration = pvp ? indicatorTime * Mathf.Lerp(0.75f, 1.15f, pick.strength) : indicatorTime;
        if (TouchControls.UsingTouch) pick.duration *= 1.15f;
        pick.timeLeft = pick.duration;
        pick.pop = DamageIndicatorPop;
        // Harder hits get a wider, thicker arc
        pick.size = pvp ? new Vector3(Mathf.Lerp(0.85f, 1.35f, pick.strength), Mathf.Lerp(0.85f, 1.2f, pick.strength), 1f) : Vector3.one;
        pick.arc.anchoredPosition = new Vector2(0f, indicatorRadius);
        pick.arc.sizeDelta = new Vector2(UITheme.DamageArcWidth, UITheme.DamageArcHeight) * (indicatorRadius / UITheme.DamageArcRadius);
        pick.pivot.localEulerAngles = new Vector3(0f, 0f, -angle);
        pick.pivot.gameObject.SetActive(true);
        ShowDamageIndicator(pick);
    }

    private DamageIndicator NewDamageIndicator()
    {
        GameObject pivot = new GameObject("Damage Direction", typeof(RectTransform), typeof(CanvasGroup));
        DamageIndicator indicator = new DamageIndicator
        {
            pivot = (RectTransform)pivot.transform,
            group = pivot.GetComponent<CanvasGroup>()
        };
        indicator.pivot.SetParent(root, false);
        Center(indicator.pivot, Vector2.zero);
        indicator.pivot.SetSiblingIndex(damageFlash.transform.GetSiblingIndex() + 1);

        // The arc's pivot is the band's middle, so it sits on the radius and scales in place
        Image shadow = UITheme.NewImage("Arc Shadow", indicator.pivot, new Color(0.02f, 0.025f, 0.04f, 0.7f), 0f);
        shadow.sprite = UITheme.DamageArc(true);
        indicator.arc = shadow.rectTransform;
        UITheme.Place(indicator.arc, new Vector2(0.5f, 0.5f), new Vector2(0f, indicatorRadius),
            new Vector2(UITheme.DamageArcWidth, UITheme.DamageArcHeight) * (indicatorRadius / UITheme.DamageArcRadius));
        indicator.arc.pivot = UITheme.DamageArcPivot;
        indicator.arc.anchoredPosition = new Vector2(0f, indicatorRadius);
        indicator.fill = UITheme.NewImage("Arc", indicator.arc, DamageArcColor, 0f);
        indicator.fill.sprite = UITheme.DamageArc(false);
        UITheme.Stretch(indicator.fill.rectTransform);

        damageIndicators.Add(indicator);
        return indicator;
    }

    // Keep pointing at the source as the player turns, settle the hit's flash, then fade over the second half.
    private void UpdateDamageIndicators()
    {
        foreach (DamageIndicator indicator in damageIndicators)
        {
            if (indicator.timeLeft <= 0f) continue;
            indicator.timeLeft -= Time.deltaTime;
            if (indicator.timeLeft <= 0f || viewer == null)
            {
                indicator.timeLeft = 0f;
                indicator.pivot.gameObject.SetActive(false);
                continue;
            }
            indicator.pop = Mathf.Max(0f, indicator.pop - Time.deltaTime);
            indicator.pivot.localEulerAngles = new Vector3(0f, 0f, -AngleTo(indicator.source));
            ShowDamageIndicator(indicator);
        }
    }

    private static void ShowDamageIndicator(DamageIndicator indicator)
    {
        bool animate = HudFeedback.DecorativeMotion && GameSettings.HudAnimations;
        float hot = animate ? indicator.pop / DamageIndicatorPop : 0f;
        hot *= hot;
        indicator.fill.color = Color.Lerp(DamageArcColor, DamageArcHot, hot);
        float pop = 1f + 0.18f * hot;
        Vector3 size = indicator.size;
        if (TouchControls.UsingTouch)
        {
            size.x *= 1.12f;
            size.y *= 1.32f;
            pop = Mathf.Min(pop, 1.08f);
        }
        indicator.arc.localScale = size * pop;
        indicator.group.alpha = Mathf.Clamp01(indicator.timeLeft / (indicator.duration * 0.5f))
            * Mathf.Lerp(0.85f, 1f, indicator.strength);
    }

    // The elimination line: fades in settling from a touch larger, holds, fades
    private void UpdateEliminated()
    {
        if (eliminatedTime < 0f) return;
        // Kills after the stacking deadline wait at age zero through the stamp's fade.
        // A new stamp can still take the pending names and XP before this line opens.
        if (HudFeedback.CapshotShowing)
        {
            if (eliminatedTime >= EliminatedHold) HideEliminated();
            else eliminatedGroup.alpha = 0f;
            return;
        }
        // Latch through recoil recovery and chained kills to avoid layout oscillation.
        if (!clearEliminationLane && HudFeedback.SpreadReaches(UITheme.AnnounceBelowCrosshair))
        {
            clearEliminationLane = true;
            LayoutElimination();
        }
        eliminatedTime += Time.unscaledDeltaTime;
        float k = Mathf.Clamp01(eliminatedTime / 0.12f);
        float settle = (1f - k) * (1f - k);
        eliminatedCard.localScale = Vector3.one * (HudFeedback.DecorativeMotion && GameSettings.HudAnimations ? 1f + .08f * settle : 1f);
        eliminatedGroup.alpha = eliminatedTime < EliminatedHold ? Mathf.Max(eliminatedGroup.alpha, k) : 1f - (eliminatedTime - EliminatedHold) / EliminatedFade;
        if (eliminatedTime >= EliminatedHold + EliminatedFade) HideEliminated();
    }

    // The countdown's pop on each second and the objective card's fade in, hold and fade out
    private void UpdateAnnouncements()
    {
        bool motion = HudFeedback.DecorativeMotion && GameSettings.HudAnimations;
        if (countdownPop >= 0f)
        {
            countdownPop += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(countdownPop / 0.18f);
            countdownValue.rectTransform.localScale = Vector3.one * (motion ? Mathf.Lerp(1.45f, 1f, 1f - (1f - k) * (1f - k)) : 1f);
            if (fightAge < 0f) countdownGroup.alpha = 1f;
            if (k >= 1f) countdownPop = -1f;
        }
        if (fightAge >= 0f)
        {
            fightAge += Time.unscaledDeltaTime;
            countdownGroup.alpha = 1f - Mathf.Clamp01((fightAge - FightHold) / FightFade);
            if (fightAge >= FightHold + FightFade)
            {
                fightAge = -1f;
                countdownGroup.alpha = 1f;
                countdownCard.gameObject.SetActive(false);
            }
        }
        if (objectiveTime >= 0f)
        {
            objectiveTime += Time.unscaledDeltaTime;
            // Follows the safe area, touch controls and the capture status while it's up
            PlaceObjectiveCard();
            float k = Mathf.Clamp01(objectiveTime / 0.15f);
            objectiveCard.localScale = Vector3.one * (motion ? Mathf.Lerp(1.08f, 1f, k) : 1f);
            float pop = motion && pickupPoints > 0 ? Mathf.Sin(Mathf.PI * Mathf.Clamp01(objectiveTime / .23f)) : 0f;
            objectiveIcon.rectTransform.localScale = Vector3.one * (1f + .24f * pop);
            objectiveGroup.alpha = objectiveTime < ObjectiveHold ? Mathf.Max(objectiveGroup.alpha, k) : 1f - (objectiveTime - ObjectiveHold) / 0.3f;
            if (objectiveTime >= ObjectiveHold + 0.3f)
            {
                objectiveTime = -1f;
                objectiveCard.gameObject.SetActive(false);
            }
        }
    }

    private IEnumerator AnimateCallout(bool collateral)
    {
        const float pop = 0.14f, hold = 1.3f, fade = 0.25f;
        bool motion = HudFeedback.DecorativeMotion && GameSettings.HudAnimations;
        for (float t = 0f; t < pop + hold + fade; t += Time.deltaTime)
        {
            if (KillReplayView.Showing) break;
            float scale = t < pop && motion ? Mathf.Lerp(1.12f, 1f, 1f - Mathf.Pow(1f - t / pop, 3f)) : 1f;
            callout.localScale = Vector3.one * scale;
            if (collateral && motion && t < .8f)
            {
                for (int i = 0; i < calloutStars.Length; i++)
                {
                    if (!calloutStars[i].gameObject.activeSelf) continue;
                    float phase = Mathf.Clamp01((t - i * .065f) / .24f);
                    RectTransform star = calloutStars[i].rectTransform;
                    star.localScale = Vector3.one * (phase + .8f * Mathf.Sin(phase * Mathf.PI));
                    star.localRotation = Quaternion.Euler(0f, 0f, 65f * (phase - 1f));
                }
            }
            calloutGroup.alpha = t < pop ? t / pop : t < pop + hold ? 1f : 1f - (t - pop - hold) / fade;
            yield return null;
        }
        callout.gameObject.SetActive(false);
        calloutRoutine = null;
    }

    // Keep reading the same clock as the killcam, even if the player skips it.
    private IEnumerator DeathText(float duration, System.Func<float> remaining)
    {
        deathAge = 0f;
        deathGroup.alpha = 0f;
        deathCard.gameObject.SetActive(true);
        int shown = -1;
        float elapsed = 0f, wait = 0f;
        Player previousBody = Player.Local;
        do
        {
            float left = remaining != null ? remaining() : Mathf.Max(0f, duration - elapsed);
            int seconds = HudRules.CountdownSeconds(left);
            if (seconds != shown)
            {
                shown = seconds;
                respawnText.text = RespawnCaption(seconds);
            }
            AnimateDeathCard(1f - left / Mathf.Max(.01f, duration));
            yield return null;
            elapsed += Time.deltaTime;
            // Allow the dead body to despawn before treating a local body as a respawn.
            if (Player.Local != null && (Player.Local != previousBody || elapsed >= 1f || left <= 0f)) break;
            wait = left > 0f ? 0f : wait + Time.deltaTime;
        } while (wait < 3f);
        deathCard.gameObject.SetActive(false);
        deathRoutine = null;
    }

    // In the lower half, so the death camera's view of the killer stays clear: at the lower left, where the
    // kill cam shows the same card (KillReplayView.LayoutReplay), or on a narrow screen centred above the
    // SPECTATING card (DeathCam)
    private void PlaceDeathCard(RectTransform canvasRect, float safeWidth, float safeHeight, float left, float right, float bottom)
    {
        bool dock = safeWidth >= 760f && (safeWidth >= 1.5f * safeHeight || (safeWidth >= 1000f && safeWidth >= 1.2f * safeHeight));
        float above = dock ? 90f : 198f;
        RectTransform spectating = DeathCam.SpectateCard;
        if (!dock && spectating != null) // its canvas scales differently from this one
        {
            Vector3 top = spectating.TransformPoint(new Vector3(0f, spectating.rect.yMax, 0f));
            above = canvasRect.InverseTransformPoint(top).y - canvasRect.rect.yMin - bottom + UITheme.HudGap;
        }
        float room = Mathf.Max(1f, safeHeight * .5f - above - 20f);
        deathFit = Mathf.Min(dock ? .82f : .92f, Mathf.Min(Mathf.Max(1f, safeWidth - 48f) / (DeathCardWidth * 1.05f),
            room / (deathCard.sizeDelta.y * 1.05f)));
        deathCard.anchorMin = deathCard.anchorMax = deathCard.pivot = new Vector2(dock ? 0f : .5f, 0f);
        deathCard.anchoredPosition = new Vector2(dock ? left + 24f : (left - right) * .5f, bottom + above);
    }

    // The height the chat keeps clear of while the death card is up; 0 without one
    internal static float DeathCardClearance(RectTransform chat)
    {
        if (Instance == null || Instance.deathCard == null || !Instance.deathCard.gameObject.activeInHierarchy) return 0f;
        RectTransform card = Instance.deathCard;
        Vector3 top = card.TransformPoint(new Vector3(0f, card.rect.yMax, 0f));
        return chat.InverseTransformPoint(top).y - chat.rect.yMin + UITheme.HudGap;
    }

    // Fades and settles in; hidden while the kill cam's overlay shows the same card
    private void AnimateDeathCard(float progress)
    {
        deathAge = KillReplayView.Showing ? 0f : deathAge + Time.unscaledDeltaTime;
        float k = Mathf.Clamp01(deathAge / 0.2f);
        if (deathGroup.alpha != k) deathGroup.alpha = k;
        bool animate = HudFeedback.DecorativeMotion && GameSettings.HudAnimations;
        if (deathCapshotRow.gameObject.activeSelf) AnimateDeathStar(deathCapshotIcon, deathAge);
        deathCard.localScale = Vector3.one * deathFit * (animate ? 1f + .05f * (1f - k) * (1f - k) : 1f);
        respawnFill.localScale = new Vector3(Mathf.Clamp01(progress), 1f, 1f);
    }

    private void LayoutKillFeed()
    {
        for (int i = 0; i < feedRows.Count; i++)
        {
            RectTransform rect = feedRows[i].rect;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, -i * (FeedRowHeight + FeedRowGap));
        }
    }

    #endregion

    #region Helpers

    private void Play(AudioClip clip, float clipVolume)
    {
        if (clip != null) audioSource.PlayOneShot(clip, clipVolume * volume);
    }

    // Clear in the middle, solid towards the edges and corners: tinted by the image's colour
    private static Sprite edgeSprite;

    private static Sprite EdgeSprite()
    {
        if (edgeSprite != null) return edgeSprite;
        const int size = 128;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        texture.name = "Damage Edge";
        texture.wrapMode = TextureWrapMode.Clamp;
        Color[] pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x / (size - 1f) * 2f - 1f, y / (size - 1f) * 2f - 1f);
                float a = HudRules.DamageEdgeOpacity(p);
                pixels[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }
        texture.SetPixels(pixels);
        texture.Apply();
        edgeSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        return edgeSprite;
    }

    // A line of text across an announcement card, 'top' units down from its top edge
    internal static Text CardText(string name, RectTransform card, int size, Color color, float top, float height, bool bold)
    {
        Text text = UITheme.NewText(name, card, size, color, TextAnchor.MiddleCenter);
        UITheme.Row(text.rectTransform, top, height);
        text.rectTransform.offsetMin = new Vector2(16f, text.rectTransform.offsetMin.y);
        text.rectTransform.offsetMax = new Vector2(-16f, text.rectTransform.offsetMax.y);
        if (bold) UITheme.SetFont(text, UITheme.FontRole.Data);
        return text;
    }

    // An icon and a label centred together on a row of a card (see LayoutIconRow)
    internal static RectTransform IconRow(string name, RectTransform card, out Image icon, out Text label, Color color, bool bold)
    {
        RectTransform row = UITheme.NewRect(name, card);
        icon = UITheme.NewImage("Icon", row, UITheme.HudText, 0f);
        icon.preserveAspect = true;
        label = UITheme.NewText("Label", row, 16, color, TextAnchor.MiddleLeft);
        if (bold) UITheme.SetFont(label, UITheme.FontRole.Data);
        return row;
    }

    internal static void LayoutIconRow(RectTransform row, Image icon, Text label, Sprite sprite, float top)
    {
        UITheme.Place(row, new Vector2(0.5f, 1f), new Vector2(0f, -top), new Vector2(DeathCardWidth - 32f, 24f));
        float iconHeight = sprite == UITheme.Sparkle ? 16f : 18f;
        float iconWidth = sprite == null ? 0f : Mathf.Min(48f, iconHeight * sprite.rect.width / Mathf.Max(1f, sprite.rect.height));
        icon.sprite = sprite;
        icon.enabled = sprite != null;
        float gap = sprite != null ? 10f : 0f;
        float textWidth = label.preferredWidth;
        float total = iconWidth + gap + textWidth;
        UITheme.Place(icon.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-total / 2f + iconWidth / 2f, 0f), new Vector2(iconWidth, iconHeight));
        UITheme.Place(label.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(total / 2f - textWidth / 2f, 0f), new Vector2(textWidth + 2f, 24f));
    }

    internal static void StyleRespawnLabel(Text label)
    {
        UITheme.SetFont(label, UITheme.FontRole.Data);
        label.supportRichText = true;
    }

    internal static string RespawnCaption(int seconds) => seconds > 0
        ? $"<color={UITheme.Hex(UITheme.HudMuted)}>RESPAWN IN</color>  <size=19>{seconds}</size>"
        : "RESPAWNING";

    internal static RectTransform NewRespawnBar(RectTransform card)
    {
        Image track = UITheme.NewImage("Respawn Track", card, new Color(UITheme.Danger.r, UITheme.Danger.g, UITheme.Danger.b, 0.18f), 0f);
        RectTransform rect = track.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.offsetMin = new Vector2(UITheme.AnnounceRadius, 0f);
        rect.offsetMax = new Vector2(-UITheme.AnnounceRadius, 3f);
        RectTransform fill = UITheme.NewImage("Respawn Fill", rect, UITheme.Danger, 0f).rectTransform;
        UITheme.Stretch(fill);
        fill.pivot = new Vector2(0f, 0.5f);
        return fill;
    }

    private Image NewImage(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private Text NewText(string name, Transform parent, int size, TextAnchor alignment)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text), typeof(Shadow));
        go.transform.SetParent(parent, false);
        Text text = go.GetComponent<Text>();
        text.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = size;
        text.alignment = alignment;
        text.color = Color.white;
        text.supportRichText = true;
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        go.GetComponent<Shadow>().effectDistance = new Vector2(2f, -2f);
        return text;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static void Center(RectTransform rect, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;
    }

    // Short synthesized sounds, so no audio files need to be imported
    private static AudioClip MakeClip(string name, float length, System.Func<float, float> wave)
    {
        AudioClip replacement = ProceduralAssets.Audio(name);
        if (replacement != null) return replacement;
        const int rate = 44100;
        int samples = Mathf.CeilToInt(length * rate);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            // Tiny fade in and out to avoid clicks
            float edge = Mathf.Clamp01(i / 64f) * Mathf.Clamp01((samples - i) / 256f);
            data[i] = GameSfx.SoftLimit(wave(t)) * edge;
        }
        AudioClip clip = AudioClip.Create(name, samples, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // A heavy hit, then the drone powering down: a buzzy tone sliding from 520 Hz to 45 Hz and fading
    // out, with a crackle of static as the lights go. About as loud as the kill sound.
    private static AudioClip MakeDeathClip()
    {
        const float length = 1.1f;
        float phase = 0f;
        float lastT = 0f;
        System.Func<float> thumpNoise = LowNoise(7, .08f);
        System.Random sparks = new System.Random(11);
        float[] crackleLow = new float[2];
        return MakeClip("Death", length, t =>
        {
            float dt = t - lastT;
            lastT = t;
            float k = t / length;
            // The pitch falls fast at first, then slowly: like a motor spinning down
            float frequency = Mathf.Lerp(45f, 520f, Mathf.Pow(1f - k, 2.2f));
            phase += 2f * Mathf.PI * frequency * dt;
            float buzz = Mathf.Sin(phase) * 0.6f + Mathf.Sin(phase * 2f) * 0.25f + Mathf.Sign(Mathf.Sin(phase * 3f)) * 0.08f;
            float downEnvelope = Mathf.Clamp01(t / 0.02f) * Mathf.Pow(1f - k, 1.4f);

            // The hit: a low thump with a little rumble, over in a tenth of a second
            float thump = (Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(110f, 50f, Mathf.Clamp01(t / 0.12f)) * t) + thumpNoise() * 0.4f) * Decay(t, 30f);

            // Static as the power goes, strongest in the middle: sparse clicks, softened so they pop, not hiss
            float spark = sparks.NextDouble() < 0.02 ? ((float)sparks.NextDouble() - 0.5f) * Mathf.Sin(Mathf.PI * k) * 2.5f : 0f;
            crackleLow[0] += (spark - crackleLow[0]) * 0.3f;
            crackleLow[1] += (crackleLow[0] - crackleLow[1]) * 0.3f;
            float crackle = crackleLow[1];

            return buzz * downEnvelope * 0.55f + thump * 0.9f + crackle;
        });
    }

    // Levelling up: a quick run up a major arpeggio (C E G C), then a big bright chord that swells and
    // rings out with a little vibrato, and a sparkle of high notes twinkling over it. Grander and
    // longer than a streak callout, about 1.6 seconds.
    private static AudioClip MakeLevelUpClip()
    {
        const float length = 1.6f;
        const float step = 0.085f;
        float[] run = { 523.25f, 659.25f, 783.99f, 1046.5f };
        float chordAt = step * run.Length;
        float[] chord = { 523.25f, 659.25f, 783.99f, 1046.5f, 1318.5f };
        float[] sparkle = { 2093f, 2637f, 3136f, 2637f, 3520f, 4186f };
        return MakeClip("Level Up", length, t =>
        {
            float v = 0f;
            // The run: each note bright (a little square-ish) and short
            int note = Mathf.FloorToInt(t / step);
            if (note < run.Length)
            {
                float nt = t - note * step;
                float f = run[note];
                v += (Tone(t, f) + Tone(t, f * 2f) * 0.3f + Tone(t, f * 3f) * 0.12f) * Decay(nt, 14f) * 0.55f;
            }
            // The chord: swells in over a few hundredths of a second, then rings out
            if (t >= chordAt)
            {
                float ct = t - chordAt;
                float vibrato = 1f + 0.006f * Mathf.Sin(2f * Mathf.PI * 5.5f * ct) * Mathf.Clamp01(ct / 0.3f);
                float swell = Mathf.Clamp01(ct / 0.04f) * Decay(ct, 2.2f);
                float c = 0f;
                for (int i = 0; i < chord.Length; i++)
                {
                    float f = chord[i] * vibrato;
                    c += (Tone(ct, f) + Tone(ct, f * 2f) * 0.2f) * (i == 0 ? 1f : 0.7f);
                }
                v += c / chord.Length * swell * 0.9f;
                // Sparkle: high pings, one after another
                int ping = Mathf.FloorToInt(ct / 0.07f);
                if (ping < sparkle.Length)
                {
                    float pt = ct - ping * 0.07f;
                    v += Tone(pt, sparkle[ping]) * Decay(pt, 22f) * 0.18f;
                }
            }
            return v * 0.8f;
        });
    }

    private static float ChainChord(float t, float peak) =>
        Chime(t, .045f, 880f, 21f) * .46f + Chime(t, .105f, peak, 16f) * .52f;

    // A3, A4, A5 and E6, at exact equal-tempered pitch so the E doesn't beat against the Capshot motif's E6
    private static float Resolve(float t) => Chime(t, 0f, 220f, 30f) * .22f + Chime(t, 0f, 440f, 24f) * .26f +
        Chime(t, 0f, 880f, 12f) * .46f + Chime(t, .06f, CapshotBurst.MotifNotes[0], 11f) * .32f;

    // The Capshot motif (E6-G6-C7) from 'start', a note every 'gap' seconds, the last one left ringing
    private static float CapshotMotif(float t, float start, float gap, float lastDecay = 6f) =>
        CapshotBurst.Bell(t - start, CapshotBurst.MotifNotes[0], 16f) * .22f +
        CapshotBurst.Bell(t - start - gap, CapshotBurst.MotifNotes[1], 16f) * .24f +
        CapshotBurst.Bell(t - start - gap * 2f, CapshotBurst.MotifNotes[2], lastDecay) * .3f;

    // A note held from 'from' to 'to', faded in and out over 4 ms so it starts and stops without a click
    private static float Gate(float t, float from, float to) => Mathf.Clamp01((t - from) * 250f) * Mathf.Clamp01((to - t) * 250f);

    // Seeded noise through four one-pole low-passes (24 dB an octave, k 0.08 = about 600 Hz): a rumble with
    // no hiss, scaled back to roughly the loudness of full-band noise. One sample per call, for MakeClip.
    private static System.Func<float> LowNoise(int seed, float k)
    {
        var rng = new System.Random(seed);
        var lows = new float[4];
        return () =>
        {
            float x = (float)rng.NextDouble() * 2f - 1f;
            for (int i = 0; i < 4; i++) x = lows[i] += (x - lows[i]) * k;
            return x * 8f;
        };
    }

    // Stateless white noise from 'delay' (decay 0: held), for clicks and whooshes in the chime clips
    private static float Hiss(float t, float delay, float decay)
    {
        float age = t - delay;
        if (age < 0f) return 0f;
        uint h = (uint)Mathf.RoundToInt(t * 44100f) * 2654435761u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        return ((h & 0xFFFF) / 32767.5f - 1f) * (decay > 0f ? Decay(age, decay) : 1f);
    }

    private static float Chime(float t, float delay, float hz, float decay)
    {
        float age = t - delay;
        return age <= 0f ? 0f : Mathf.Min(1f, age * 500f) * Tone(age, hz) * Decay(age, decay);
    }

    private static float Tone(float t, float frequency) => frequency <= 0f ? 0f : Mathf.Sin(2f * Mathf.PI * frequency * t);
    private static float Decay(float t, float speed) => Mathf.Exp(-t * speed);

    #endregion
}
