using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Combat feedback for the local player: damage flash, damage direction, hit confirmation, kill
// confirmation, kill feed, death screen ("ELIMINATED BY", how, and a respawn countdown) and short
// feedback sounds. Everything is built at runtime, so no scene or prefab changes are needed. The
// Manager creates it when a map loads. Local presentation only, driven by the host's RPCs:
//  - Hits: the host confirms each target a shot or blast hurt (Weapon.RPC_HitConfirm/RPC_ShieldHit).
//    Several can land in one frame (a shotgun or grenade catching two players), so they're merged and
//    shown once a frame (LateUpdate): one marker for the strongest (HudFeedback.HitMarker) and one sound.
//  - Kills: the kill sound, ring and cap shot stamp come with the host's hit confirmation (the tick of
//    the kill), the "ELIMINATED name" line with the kill feed message (the next tick). If the
//    confirmation can't arrive (the shooter's body was already gone: a trade, or a grenade thrown
//    before dying) the kill feed plays the kill sound instead, once.
//  - Damage: outlined chevrons point towards incoming hits, and a short red flash hugs the screen edges.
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

    private Image damageFlash;
    private float flashAlpha;

    // A red glow round the screen's edges while badly hurt, beating like a pulse that quickens as
    // health drops. Fed every frame by the local player; gone when it isn't (dead, or no body).
    private const float LowHealthThreshold = 0.35f;
    private Image lowHealthEdge;
    private float lowHealthAmount, lowHealthShown;
    private int lowHealthFrame = -1;
    private float pulsePhase;

    // One chevron per incoming direction (see Damaged)
    private class DamageIndicator
    {
        public RectTransform pivot;
        public CanvasGroup group;
        public Vector3 source;
        public float timeLeft, strength;
    }
    private readonly List<DamageIndicator> damageIndicators = new List<DamageIndicator>();
    private Transform viewer;
    private const int MaxDamageIndicators = 4;
    // Nearby directions share one chevron.
    private const float DamageIndicatorMerge = 35f;

    // This frame's confirmed hits, merged and shown once in LateUpdate
    private bool pendingHit, pendingHead, pendingKill, pendingCapshotKill, pendingShield;
    private float pendingStrength;
    // When the last kill sound played (unscaled), so the kill feed's fallback never doubles it
    private float lastKillSoundAt = -10f;

    // "ELIMINATED VOLT · SPARK" under the crosshair, for the local player's kills
    private Text eliminatedText;
    private CanvasGroup eliminatedGroup;
    private string eliminatedNames = "";
    private int eliminatedCount, eliminatedXp;
    private float eliminatedTime = -1f;
    private const float EliminatedHold = 1.15f, EliminatedFade = 0.25f;

    private Text deathText;
    // Under the weapon line: "RESPAWN IN 3"
    private Text respawnText;
    // The death screen's second line: the weapon, and on a cap shot the cap logo and CAPSHOT
    private Text deathWeapon;
    private Image deathIcon;
    private Coroutine deathRoutine;

    private RectTransform killFeed;

    private AudioSource audioSource;
    private AudioClip hitClip, headshotClip, killClip, capshotKillClip, hurtClip, pickupClip, deathClip, shieldClip, calloutClip, levelUpClip;

    // Multi-kill and streak callouts, above the XP popup
    private RectTransform callout;
    private CanvasGroup calloutGroup;
    private Text calloutTitle, calloutDetail;
    private Coroutine calloutRoutine;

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

        // A red flash at the screen's edges when taking damage, leaving the middle (where you aim) clear
        damageFlash = NewImage("Damage Flash", root, new Color(0.85f, 0.02f, 0f, 0f));
        damageFlash.sprite = EdgeSprite();
        Stretch(damageFlash.rectTransform);

        // "Killed by" text in the middle of the screen while waiting to respawn
        deathText = NewText("Death Text", root, 32, TextAnchor.MiddleCenter);
        Center(deathText.rectTransform, new Vector2(900f, 44f));
        deathText.rectTransform.anchoredPosition = new Vector2(0f, 76f);
        // The weapon line under it, with room for the cap logo on its left
        deathWeapon = NewText("Weapon", deathText.transform, 22, TextAnchor.MiddleCenter);
        Center(deathWeapon.rectTransform, new Vector2(900f, 30f));
        deathWeapon.rectTransform.anchoredPosition = new Vector2(0f, -36f);
        deathIcon = NewImage("Capshot Icon", deathText.transform, Color.white);
        deathIcon.preserveAspect = true;
        Center(deathIcon.rectTransform, new Vector2(DeathIconSize, DeathIconSize));
        deathIcon.gameObject.SetActive(false);
        respawnText = NewText("Respawn", deathText.transform, 18, TextAnchor.MiddleCenter);
        Center(respawnText.rectTransform, new Vector2(900f, 26f));
        respawnText.rectTransform.anchoredPosition = new Vector2(0f, -70f);
        respawnText.color = UITheme.HudMuted;
        deathText.gameObject.SetActive(false);

        // "ELIMINATED VOLT" under the crosshair when the local player gets a kill
        GameObject eliminated = new GameObject("Eliminated", typeof(RectTransform), typeof(CanvasGroup));
        RectTransform eliminatedRect = (RectTransform)eliminated.transform;
        eliminatedRect.SetParent(root, false);
        Center(eliminatedRect, new Vector2(900f, 28f));
        eliminatedRect.anchoredPosition = new Vector2(0f, -82f);
        eliminatedGroup = eliminated.GetComponent<CanvasGroup>();
        eliminatedGroup.interactable = eliminatedGroup.blocksRaycasts = false;
        eliminatedText = NewText("Text", eliminatedRect, 18, TextAnchor.MiddleCenter);
        Stretch(eliminatedText.rectTransform);
        eliminated.SetActive(false);

        // Kill feed in the top right corner
        GameObject feed = new GameObject("Kill Feed", typeof(RectTransform));
        killFeed = (RectTransform)feed.transform;
        killFeed.SetParent(root, false);
        killFeed.anchorMin = killFeed.anchorMax = killFeed.pivot = new Vector2(1f, 1f);
        killFeed.anchoredPosition = new Vector2(-20f, -20f);
        killFeed.sizeDelta = new Vector2(600f, 300f);
        GameSettings.HudChanged -= ApplyHudSettings;
        GameSettings.HudChanged += ApplyHudSettings;
        ApplyHudSettings();

        // Multi-kill and streak callouts: a big gold word high in the middle, a smaller line under it.
        // Hung from the top, under the timer, with the XP popup (Manager.Xp) a fixed gap below, so the
        // two never meet whatever the screen's shape (the HUD is shorter on wide screens and phones)
        GameObject calloutObject = new GameObject("Callout", typeof(RectTransform), typeof(CanvasGroup));
        callout = (RectTransform)calloutObject.transform;
        callout.SetParent(root, false);
        callout.anchorMin = callout.anchorMax = callout.pivot = new Vector2(0.5f, 1f);
        callout.anchoredPosition = new Vector2(0f, -CalloutTop);
        callout.sizeDelta = new Vector2(900f, CalloutHeight);
        calloutGroup = calloutObject.GetComponent<CanvasGroup>();
        calloutGroup.interactable = calloutGroup.blocksRaycasts = false;
        calloutTitle = NewText("Title", callout, 34, TextAnchor.MiddleCenter);
        Center(calloutTitle.rectTransform, new Vector2(900f, 56f));
        calloutTitle.rectTransform.anchoredPosition = new Vector2(0f, 14f);
        calloutTitle.color = new Color(1f, 0.8f, 0.3f);
        calloutDetail = NewText("Detail", callout, 17, TextAnchor.MiddleCenter);
        Center(calloutDetail.rectTransform, new Vector2(900f, 28f));
        calloutDetail.rectTransform.anchoredPosition = new Vector2(0f, -28f);
        calloutObject.SetActive(false);

        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;

        hitClip = MakeClip("Hit", 0.05f, t => Tone(t, 1900f) * Decay(t, 60f));
        headshotClip = MakeClip("Headshot", 0.18f, t => (Tone(t, 1500f) * Decay(t, 40f) + Tone(t, 2250f) * Decay(Mathf.Max(0f, t - 0.05f), 25f) * (t > 0.05f ? 1f : 0f)) * 0.6f);
        killClip = MakeClip("Kill", 0.35f, t => (Tone(t, 880f) + Tone(t, t > 0.09f ? 1320f : 0f)) * 0.5f * Decay(t, 9f));
        pickupClip = MakeClip("Pickup", 0.2f, t => (Tone(t, t < 0.07f ? 660f : 990f) * 0.5f + Tone(t, t < 0.07f ? 1320f : 1980f) * 0.15f) * Decay(t, 12f));
        // A cap shot kill: the kill sound's two notes plus a third higher up, and a shimmer on top
        capshotKillClip = MakeClip("Capshot Kill", 0.6f, t =>
            (Tone(t, 880f) + Tone(t, t > 0.07f ? 1320f : 0f) + Tone(t, t > 0.14f ? 1760f : 0f) * 0.9f) * 0.4f * Decay(t, 5.5f) +
            Tone(t, 3520f + 220f * Mathf.Sin(2f * Mathf.PI * 18f * t)) * 0.12f * Decay(Mathf.Max(0f, t - 0.14f), 6f) * (t > 0.14f ? 1f : 0f));
        deathClip = MakeDeathClip();
        // A dull knock: a shot that hit a spawn shield and did nothing
        shieldClip = MakeClip("Shield", 0.09f, t => (Tone(t, 420f) * 0.7f + Tone(t, 630f) * 0.3f) * Decay(t, 45f));
        // A callout: three quick rising notes, then a held chord
        calloutClip = MakeClip("Callout", 0.7f, t =>
            (Tone(t, 660f) * (t < 0.08f ? 1f : 0f) + Tone(t, 880f) * (t >= 0.08f && t < 0.16f ? 1f : 0f) +
             (Tone(t, 1100f) + Tone(t, 1320f) * 0.6f + Tone(t, 1650f) * 0.35f) * (t >= 0.16f ? Decay(t - 0.16f, 4.5f) : 0f)) * 0.45f);
        levelUpClip = MakeLevelUpClip();
        hurtClip = MakeClip("Hurt", 0.18f, t => (Tone(t, Mathf.Lerp(140f, 55f, t / 0.18f)) * 0.8f + Random.Range(-0.25f, 0.25f)) * Decay(t, 18f));
    }

    #endregion

    #region Public API (safe to call when no FeedbackUI exists)

    // Local player was hit: flash the screen and point towards the attacker
    public static void Damaged(float fraction, Vector3? fromPosition, Transform viewerTransform)
    {
        if (Instance == null) return;
        FeedbackUI ui = Instance;

        ui.flashAlpha = Mathf.Max(ui.flashAlpha, Mathf.Lerp(0.15f, 1f, Mathf.Clamp01(fraction * 2f)) * ui.maxFlashAlpha);

        if (fromPosition.HasValue && viewerTransform != null)
        {
            ui.viewer = viewerTransform;
            ui.AddDamageIndicator(fromPosition.Value, Mathf.Clamp01(fraction * 2f));
        }

        ui.Play(ui.hurtClip, 0.43f);
    }

    // The local player's health, 0 to 1, every frame while they're alive
    public static void LowHealth(float fraction)
    {
        if (Instance == null) return;
        Instance.lowHealthAmount = fraction > 0f && fraction < LowHealthThreshold ? 1f - fraction / LowHealthThreshold : 0f;
        Instance.lowHealthFrame = Time.frameCount;
    }

    // The host confirmed the local player hurt someone (Weapon.RPC_HitConfirm): headshot means a cap
    // shot (ShotRules.IsCapshot), strength is the hit's share of the target's health, 0 to 1. Shown
    // in LateUpdate, merged with any other hit confirmed this frame.
    public static void ConfirmHit(bool headshot, bool killed, float strength)
    {
        if (Instance == null) return;
        FeedbackUI ui = Instance;
        ui.pendingHit = true;
        ui.pendingHead |= headshot;
        ui.pendingKill |= killed;
        ui.pendingCapshotKill |= killed && headshot;
        ui.pendingStrength = Mathf.Max(ui.pendingStrength, Mathf.Clamp01(strength));
    }

    // Local player's shot hit someone under spawn protection: it did nothing (merged like hits)
    public static void ShieldHit()
    {
        if (Instance == null) return;
        Instance.pendingShield = true;
    }

    private void LateUpdate()
    {
        if (!pendingHit && !pendingShield) return;

        // One marker and one sound for everything confirmed this frame, the strongest winning
        HudRules.HitTier tier = HudRules.TierFor(pendingHit, pendingHead, pendingKill, pendingCapshotKill);
        HudFeedback.HitMarker(tier, pendingStrength);
        if (pendingKill) HudFeedback.Confirmed(pendingCapshotKill, true);

        if (pendingKill) PlayKillSound(pendingCapshotKill);
        else if (pendingHit)
        {
            // Louder the harder it landed, so a stream of machine gun hits ticks softly and a shotgun
            // blast or sniper round lands with weight
            float level = Mathf.Lerp(0.8f, 1.2f, pendingStrength);
            Play(pendingHead ? headshotClip : hitClip, (pendingHead ? 0.142f : 0.136f) * level);
        }
        else Play(shieldClip, 0.14f);

        pendingHit = pendingHead = pendingKill = pendingCapshotKill = pendingShield = false;
        pendingStrength = 0f;
    }

    private void PlayKillSound(bool capshot)
    {
        lastKillSoundAt = Time.unscaledTime;
        if (capshot) Play(capshotKillClip, 0.42f);
        else Play(killClip, 0.32f);
    }

    // The host's kill feed says the local player got a kill: "ELIMINATED name" under the crosshair
    // (nearby kills list their names and total XP together). The kill sound came with the
    // hit confirmation; it plays here only if that couldn't arrive because the local player's body is
    // gone (died in the same moment, or a grenade thrown before dying), and not twice in a row.
    public static void KillAnnounced(string victimName, bool capshot, int xp)
    {
        if (Instance == null) return;
        FeedbackUI ui = Instance;
        if (HudRules.KillSoundFallback(Player.Local == null, Time.unscaledTime - ui.lastKillSoundAt)) ui.PlayKillSound(capshot);
        if (capshot) HudFeedback.CapshotNamed(victimName, xp);
        if (ui.deathRoutine != null) return;

        string name = ChatUI.Escape(string.IsNullOrEmpty(victimName) ? "PLAYER" : victimName);
        string coloured = capshot ? $"<color={CapshotColor}>{name}</color>" : name;
        bool stacking = ui.eliminatedTime >= 0f && ui.eliminatedTime < EliminatedHold && ui.eliminatedCount < 3;
        ui.eliminatedNames = stacking ? ui.eliminatedNames + $"<color={UITheme.Hex(UITheme.HudMuted)}>  ·  </color>" + coloured : coloured;
        ui.eliminatedCount = stacking ? ui.eliminatedCount + 1 : 1;
        ui.eliminatedXp = stacking ? ui.eliminatedXp + xp : xp;
        string muted = UITheme.Hex(UITheme.HudMuted);
        string reward = ui.eliminatedXp > 0 ? $"   <color={muted}>+{ui.eliminatedXp} XP</color>" : "";
        ui.eliminatedText.text = $"<color={muted}>ELIMINATED</color>   " + ui.eliminatedNames + reward;
        ui.eliminatedTime = 0f;
        ui.eliminatedGroup.transform.localScale = Vector3.one * (HudFeedback.DecorativeMotion ? 1.12f : 1f);
        ui.eliminatedGroup.gameObject.SetActive(true);
    }

    // A multi-kill or streak for the local player: "DOUBLE KILL" in gold, with an optional detail
    // line under it. Pops in, holds and fades; a new one replaces the last.
    public static void Callout(string title, string detail = null)
    {
        if (Instance == null) return;
        FeedbackUI ui = Instance;
        ui.calloutTitle.text = title;
        ui.calloutDetail.text = detail ?? "";
        ui.callout.gameObject.SetActive(true);
        if (ui.calloutRoutine != null) ui.StopCoroutine(ui.calloutRoutine);
        ui.calloutRoutine = ui.StartCoroutine(ui.ShowCallout());
        ui.Play(ui.calloutClip, 0.3f);
    }

    // The local player reached a new level: a fanfare, a moment later so it doesn't land on top of
    // the kill (or results) sound that earned it
    public static void LevelUp()
    {
        if (Instance == null) return;
        Instance.StartCoroutine(Instance.PlayLater(Instance.levelUpClip, 0.5f, 0.25f));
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
        Instance.Play(Instance.killClip, 0.22f);
    }

    // Local player picked up ammo
    public static void Pickup()
    {
        if (Instance == null) return;
        Instance.Play(Instance.pickupClip, 0.154f);
    }

    // Local player got a kill: louder, and grander for a cap shot (headshot). Normally played by the
    // hit confirmation (ConfirmHit); kept for anything that confirms a kill another way.
    public static void Kill(bool headshot = false)
    {
        if (Instance == null) return;
        Instance.PlayKillSound(headshot);
    }

    // The local player died: the drone powering down
    public static void Died()
    {
        if (Instance == null) return;
        Instance.Play(Instance.deathClip, 0.3f);
    }

    // The death screen until respawning. killerName is null when nobody else got the kill; then
    // 'headline' says what happened instead (a fall, your own grenade), or ELIMINATED. duration is the
    // time to the respawn, counted down under it.
    public static void ShowDeath(string killerName, string weaponName, bool headshot, float duration, string headline = null)
    {
        if (Instance == null) return;
        FeedbackUI ui = Instance;

        string text = !string.IsNullOrEmpty(killerName)
            ? $"ELIMINATED BY <color={UITheme.Hex(UITheme.Danger)}>{ChatUI.Escape(killerName)}</color>"
            : string.IsNullOrEmpty(headline) ? "ELIMINATED" : headline;
        string weapon = string.IsNullOrEmpty(weaponName) ? "" : weaponName.ToUpper();
        // A cap shot: "(cap logo) SNIPER · CAPSHOT", the CAPSHOT in the logo's gold
        if (headshot) weapon = (weapon.Length > 0 ? weapon + "  ·  " : "") + $"<color={CapshotColor}>CAPSHOT</color>";
        ui.deathWeapon.text = weapon;

        Sprite icon = headshot ? CapshotIcon : null;
        ui.deathIcon.gameObject.SetActive(icon != null);
        ui.deathWeapon.rectTransform.anchoredPosition = new Vector2(0f, -36f);
        if (icon != null)
        {
            // Logo and text centred together as one group
            ui.deathIcon.sprite = icon;
            float width = ui.deathWeapon.preferredWidth;
            float group = DeathIconSize + IconGap + width;
            ui.deathIcon.rectTransform.anchoredPosition = new Vector2(-group / 2f + DeathIconSize / 2f, -36f);
            ui.deathWeapon.rectTransform.anchoredPosition = new Vector2(group / 2f - width / 2f, -36f);
        }

        ui.eliminatedTime = -1f;
        ui.eliminatedGroup.gameObject.SetActive(false);
        foreach (DamageIndicator indicator in ui.damageIndicators)
        {
            indicator.timeLeft = 0f;
            indicator.pivot.gameObject.SetActive(false);
        }

        if (ui.deathRoutine != null) ui.StopCoroutine(ui.deathRoutine);
        ui.deathRoutine = ui.StartCoroutine(ui.DeathText(text, duration));
    }

    // The cap logo used in the kill feed, death screen and crosshair stamp.
    private static Sprite capshotIcon;
    public static Sprite CapshotIcon => capshotIcon != null ? capshotIcon : (capshotIcon = Resources.Load<Sprite>("UI/CapshotIcon"));
    // The callout's place, from the top of the screen: below the timer (and the touch SCORE and II
    // buttons beside it). CalloutBottom is where the XP popup's space starts.
    private const float CalloutTop = 128f;
    private const float CalloutHeight = 90f;
    public const float CalloutBottom = CalloutTop + CalloutHeight;

    private const float CapshotIconSize = 26f;
    private const float DeathIconSize = 30f;
    private const float IconGap = 6f;
    // The gold of the logo's sparkle
    public const string CapshotColor = "#ffcc4d";

    // killerColor and victimColor colour the names (team colours in team modes; the accent for you
    // in free for all; white otherwise). Right to left: the victim, the cap logo for a cap shot (its own
    // indicator), the weapon's icon (the gun form's image, a ring for the plasma grenade), the killer.
    // A weapon without an icon (a fall) is a [FELL] tag instead. killer is null for a death nobody else
    // caused: then the row is just "[FELL]  VICTIM". Names are cut to FeedNameLength and escaped, so a
    // name can't carry rich text tags into everyone's feed. Your own kills and deaths get a raised
    // plate with an accent stripe.
    public static void AddKillFeed(string killer, string victim, string weapon, bool headshot, bool involvesMe, string killerColor = null, string victimColor = null)
    {
        if (Instance == null) return;
        FeedbackUI ui = Instance;
        FeedRow row = ui.TakeFeedRow(involvesMe, 20, Color.white);

        if (killerColor == null) killerColor = "#ffffff";
        if (victimColor == null) victimColor = "#ffffff";
        string killerPart = killer != null ? $"<color={killerColor}>{TextRules.Escape(TextRules.Truncate(killer, FeedNameLength))}</color>" : "";
        string victimPart = $"<color={victimColor}>{TextRules.Escape(TextRules.Truncate(victim, FeedNameLength))}</color>";

        FeedInset(row.text.rectTransform, 0f);
        row.text.text = victimPart;
        float x = row.text.preferredWidth + IconGap;

        if (headshot && CapshotIcon != null)
        {
            row.icon.sprite = CapshotIcon;
            row.icon.enabled = true;
            row.icon.rectTransform.anchoredPosition = new Vector2(-(FeedPadding + x), 0f);
            x += CapshotIconSize + IconGap;
        }

        string left = killerPart;
        Sprite weaponIcon = WeaponIcon(weapon);
        if (weaponIcon != null)
        {
            float width = Mathf.Min(FeedWeaponMaxWidth, FeedWeaponHeight * weaponIcon.rect.width / Mathf.Max(1f, weaponIcon.rect.height));
            row.weapon.sprite = weaponIcon;
            row.weapon.color = headshot ? UITheme.Capshot : UITheme.HudText;
            row.weapon.enabled = true;
            row.weapon.rectTransform.sizeDelta = new Vector2(width, FeedWeaponHeight);
            row.weapon.rectTransform.anchoredPosition = new Vector2(-(FeedPadding + x), 0f);
            x += width + IconGap;
        }
        else
        {
            string weaponName = string.IsNullOrEmpty(weapon) ? "?" : weapon.ToUpperInvariant();
            string tag = $"<color={(headshot ? CapshotColor : UITheme.Hex(UITheme.HudMuted))}>[{weaponName}]</color>";
            left = left.Length > 0 ? left + "  " + tag : tag;
        }

        row.killer.enabled = true;
        FeedInset(row.killer.rectTransform, x);
        row.killer.text = left;
        FitKillFeedEntry(row, x + row.killer.preferredWidth);

        ui.ShowFeedRow(row);
    }

    // The kill feed's weapon icons, by the name the host sends: the gun forms' images, a ring for the
    // plasma grenade, none for anything else (a fall). Looked up once and cached.
    private static Dictionary<string, Sprite> weaponIcons;

    private static Sprite WeaponIcon(string weapon)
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
        }
        return weaponIcons.TryGetValue(weapon, out Sprite icon) ? icon : null;
    }

    // A line of its own in the kill feed, like "VOLT IS ON A KILLING SPREE", in light grey. The text is
    // the caller's (names in it must already be escaped).
    public static void AddKillFeedNote(string text)
    {
        if (Instance == null) return;
        FeedbackUI ui = Instance;
        FeedRow row = ui.TakeFeedRow(false, 18, new Color(0.85f, 0.85f, 0.85f));
        FeedInset(row.text.rectTransform, 0f);
        row.text.text = text;
        FitKillFeedEntry(row, row.text.preferredWidth);
        ui.ShowFeedRow(row);
    }

    // Kill feed rows: each on its own dark, see-through plate sized to its text, so the names stay
    // readable over a bright sky. Your own kills and deaths get a raised plate and an accent stripe.
    // Rows are made once and reused (feedPool): a busy match adds one every second or so.
    private const float FeedRowHeight = 30f;
    private const float FeedRowGap = 5f;
    private const float FeedPadding = 12f;
    private const float FeedSlideTime = 0.15f;
    private const float FeedFadeTime = 0.5f;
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
        row.rect.sizeDelta = new Vector2(600f, FeedRowHeight);
        // Faded with a CanvasGroup (slides in, fades out), so coloured names fade too
        row.group = entry.AddComponent<CanvasGroup>();
        row.group.interactable = row.group.blocksRaycasts = false;

        Image plate = UITheme.NewImage("Plate", row.rect, FeedPlate, 6f);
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

        row.icon = NewImage("Capshot Icon", row.rect, Color.white);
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
        rect.offsetMax = new Vector2(-(FeedPadding + right), 0f);
    }

    private static void FitKillFeedEntry(FeedRow row, float contentWidth)
    {
        row.plate.sizeDelta = new Vector2(contentWidth + FeedPadding * 2f, FeedRowHeight);
    }

    private void ShowFeedRow(FeedRow row)
    {
        row.rect.gameObject.SetActive(true);
        feedRows.Insert(0, row);
        while (feedRows.Count > maxKillFeedEntries) ReleaseFeedRow(feedRows[feedRows.Count - 1]);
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
            if (row.age > killFeedTime)
            {
                float fade = (row.age - killFeedTime) / FeedFadeTime;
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
        // The kill feed keeps to the HUD's centred area and the safe area (HudRules.EdgeInsets)
        RectTransform canvasRect = root.parent as RectTransform;
        if (canvasRect != null)
        {
            HudRules.EdgeInsets(canvasRect.rect.width, canvasRect.rect.height, Screen.width, Screen.height, Screen.safeArea,
                out float _, out float right, out float _, out float top);
            Vector2 inset = new Vector2(right, top);
            if (inset != killFeedInset)
            {
                killFeedInset = inset;
                killFeed.anchoredPosition = new Vector2(-20f - right, -20f - top);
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

        // Low health: a pulse from about 70 to 140 beats a minute as health drops
        float lowTarget = lowHealthFrame >= Time.frameCount - 1 ? lowHealthAmount : 0f;
        lowHealthShown = Mathf.MoveTowards(lowHealthShown, lowTarget, Time.deltaTime * 2f);
        if (lowHealthShown > 0f)
        {
            pulsePhase += Time.deltaTime * Mathf.Lerp(1.2f, 2.3f, lowHealthShown);
            float beat = Mathf.Pow(Mathf.Abs(Mathf.Sin(pulsePhase * Mathf.PI)), 4f);
            Color edge = lowHealthEdge.color;
            edge.a = lowHealthShown * (0.15f + 0.22f * beat);
            lowHealthEdge.color = edge;
        }
        else if (lowHealthEdge.color.a > 0f)
        {
            Color edge = lowHealthEdge.color;
            edge.a = 0f;
            lowHealthEdge.color = edge;
        }

        UpdateDamageIndicators();
        UpdateEliminated();
        UpdateKillFeed();
    }

    // Where a source is, in degrees clockwise from where the local player faces (seen from above)
    private float AngleTo(Vector3 source)
    {
        if (viewer == null) return 0f;
        Vector3 forward = Vector3.ProjectOnPlane(viewer.forward, Vector3.up);
        Vector3 toSource = Vector3.ProjectOnPlane(source - viewer.position, Vector3.up);
        return Vector3.SignedAngle(forward, toSource, Vector3.up);
    }

    // Refresh a nearby chevron, or reuse the one closest to fading when all are in use.
    private void AddDamageIndicator(Vector3 source, float strength)
    {
        // Damage from right on top of you (a grenade stuck to you) has no direction to show
        if (viewer == null || Vector3.ProjectOnPlane(source - viewer.position, Vector3.up).sqrMagnitude < 0.75f * 0.75f) return;
        float angle = AngleTo(source);
        DamageIndicator pick = null;
        foreach (DamageIndicator a in damageIndicators)
        {
            if (a.timeLeft > 0f && HudRules.SameDirection(AngleTo(a.source), angle, DamageIndicatorMerge)) { pick = a; break; }
        }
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

        pick.strength = pick.timeLeft > 0f ? Mathf.Max(pick.strength, strength) : strength;
        pick.source = source;
        pick.timeLeft = indicatorTime;
        pick.pivot.localEulerAngles = new Vector3(0f, 0f, -angle);
        pick.group.alpha = Mathf.Lerp(0.8f, 1f, pick.strength);
        pick.pivot.gameObject.SetActive(true);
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

        Color coral = new Color(1f, 0.34f, 0.27f);
        for (int side = -1; side <= 1; side += 2)
        {
            Image arm = UITheme.NewImage("Chevron Arm", indicator.pivot, coral, 0f);
            UITheme.Place(arm.rectTransform, new Vector2(0.5f, 0.5f),
                new Vector2(side * 6f, indicatorRadius), new Vector2(16f, 4f));
            arm.rectTransform.localEulerAngles = new Vector3(0f, 0f, -side * 40f);
            UITheme.AddCombatOutline(arm);
        }

        damageIndicators.Add(indicator);
        return indicator;
    }

    // Keep pointing at the source as the player turns, then fade over the second half.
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
            indicator.pivot.localEulerAngles = new Vector3(0f, 0f, -AngleTo(indicator.source));
            indicator.group.alpha = Mathf.Clamp01(indicator.timeLeft / (indicatorTime * 0.5f))
                * Mathf.Lerp(0.8f, 1f, indicator.strength);
        }
    }

    // The "ELIMINATED" line: settles from a touch larger, holds, fades
    private void UpdateEliminated()
    {
        if (eliminatedTime < 0f) return;
        eliminatedTime += Time.unscaledDeltaTime;
        Transform t = eliminatedGroup.transform;
        t.localScale = Vector3.one * Mathf.Lerp(1.12f, 1f, Mathf.Clamp01(eliminatedTime / 0.12f));
        eliminatedGroup.alpha = eliminatedTime < EliminatedHold ? 1f : 1f - (eliminatedTime - EliminatedHold) / EliminatedFade;
        if (eliminatedTime >= EliminatedHold + EliminatedFade)
        {
            eliminatedTime = -1f;
            eliminatedGroup.gameObject.SetActive(false);
        }
    }

    private IEnumerator ShowCallout()
    {
        const float pop = 0.14f, hold = 1.1f, fade = 0.25f;
        for (float t = 0f; t < pop + hold + fade; t += Time.deltaTime)
        {
            float scale = t < pop ? Mathf.Lerp(1.18f, 1f, 1f - Mathf.Pow(1f - t / pop, 3f)) : 1f;
            callout.localScale = Vector3.one * scale;
            calloutGroup.alpha = t < pop ? t / pop : t < pop + hold ? 1f : 1f - (t - pop - hold) / fade;
            yield return null;
        }
        callout.gameObject.SetActive(false);
        calloutRoutine = null;
    }

    // The death screen, with the respawn counting down under it. The host respawns the player
    // respawnTime after the death, so counted from here (when the kill feed arrived) it's a close
    // estimate; at zero it says RESPAWNING until the body appears.
    private IEnumerator DeathText(string text, float duration)
    {
        deathText.text = text;
        deathText.gameObject.SetActive(true);
        int shown = -1;
        for (float left = duration; left > 0f; left -= Time.deltaTime)
        {
            // Back early (the respawn came sooner than counted): the screen goes with the new body
            if (left < duration - 1f && Player.Local != null) break;
            int seconds = HudRules.CountdownSeconds(left);
            if (seconds != shown)
            {
                shown = seconds;
                respawnText.text = "RESPAWN IN " + seconds;
            }
            yield return null;
        }
        if (Player.Local == null) respawnText.text = "RESPAWNING";
        // Gone once the body is back (or after a moment, if something holds the respawn up)
        for (float wait = 0f; wait < 3f && Player.Local == null; wait += Time.deltaTime) yield return null;
        deathText.gameObject.SetActive(false);
        deathRoutine = null;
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
        const int rate = 44100;
        int samples = Mathf.CeilToInt(length * rate);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            // Tiny fade in and out to avoid clicks
            float edge = Mathf.Clamp01(i / 64f) * Mathf.Clamp01((samples - i) / 256f);
            data[i] = Mathf.Clamp(wave(t), -1f, 1f) * edge;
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

            // The hit: a low thump with a little noise, over in a tenth of a second
            float thump = (Mathf.Sin(2f * Mathf.PI * Mathf.Lerp(110f, 50f, Mathf.Clamp01(t / 0.12f)) * t) + Random.Range(-0.4f, 0.4f)) * Decay(t, 30f);

            // Static as the power goes, strongest in the middle
            float crackle = Random.value < 0.02f ? Random.Range(-0.5f, 0.5f) * Mathf.Sin(Mathf.PI * k) : 0f;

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

    private static float Tone(float t, float frequency) => frequency <= 0f ? 0f : Mathf.Sin(2f * Mathf.PI * frequency * t);
    private static float Decay(float t, float speed) => Mathf.Exp(-t * speed);

    #endregion
}
