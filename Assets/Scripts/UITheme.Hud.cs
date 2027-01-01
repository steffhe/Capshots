using UnityEngine;
using UnityEngine.UI;

// In-match screens: HUD, scoreboard, end of match and pause menu. The Manager styles the HUD,
// scoreboard and end screen when the map loads; the pause menu styles itself.
public static partial class UITheme
{
    #region HUD tokens

    // The combat HUD's design tokens. Colour carries meaning and nothing else:
    //  - white and muted white for information,
    //  - the accent blue for "you" and the interface (never a team: the blue team has its own blue),
    //  - Capshot gold only for cap shots,
    //  - Danger red only for "you're hurt / in danger", Warning amber for "running low",
    //  - Shield light blue for spawn protection.
    public static readonly Color HudText = new Color(0.922f, 0.953f, 1f, 1f);
    public static readonly Color HudMuted = new Color(0.922f, 0.953f, 1f, 0.6f);
    public static readonly Color HudFaint = new Color(0.922f, 0.953f, 1f, 0.22f);
    // The HUD's accent (#73C7FF): the interface and "you"
    public static readonly Color HudAccent = new Color(0.451f, 0.78f, 1f);
    // The combat panels' surface (#101B29), drawn at HudPanelOpacity so the world still shows
    public static readonly Color HudSurface = new Color(0.063f, 0.106f, 0.161f, 1f);
    public const float HudPanelOpacity = 0.78f;
    public const float HudPanelRadius = 12f;
    public const float HudMeterRadius = 4f;
    // Smaller plates inside or beside the panels (form slots, kill feed rows)
    public static readonly Color HudPlate = new Color(0.063f, 0.106f, 0.161f, 0.7f);
    public static readonly Color HudTrack = new Color(0f, 0f, 0f, 0.5f);
    public static readonly Color Capshot = new Color(1f, 0.8f, 0.302f);
    public static readonly Color Danger = new Color(1f, 0.302f, 0.259f);
    public static readonly Color Warning = new Color(1f, 0.78f, 0.302f);
    public static readonly Color Shield = new Color(0.55f, 0.85f, 1f);

    // Type sizes (1080p canvas units): the big readouts (health, shots), the clock, the score strip's
    // numbers, labels and small captions
    public const int HudValueSize = 56;
    public const int HudClockSize = 34;
    public const int HudScoreSize = 36;
    public const int HudLabelSize = 18;
    public const int HudCaptionSize = 14;

    // Spacing: the gap to the screen's edges, the size of the health and weapon panels and the padding
    // inside them, the gap between rows, and the bars' height
    public const float HudMargin = 32f;
    public const float HudClusterWidth = 360f;
    public const float HudClusterHeight = 112f;
    public const float HudPadding = 16f;
    public const float HudGap = 8f;
    public const float HudBarHeight = 12f;
    // The bottom of the large health and ammo numbers, clear of the captions above them
    public const float HudValueY = HudPadding + HudBarHeight - 3f;
    // The bars and meters inside a panel
    public const float HudInnerWidth = HudClusterWidth - HudPadding * 2f;

    public static readonly Color HealthFull = HudText;
    public static readonly Color HealthLow = Danger;

    // The health bar: mint while healthy, amber below 60%, red below 30%: three clear states instead of
    // a blend, so the colour alone says how worried to be (see HudRules.StateFor)
    public static readonly Color HealthMint = new Color(0.459f, 0.875f, 0.792f);
    public static Color HealthColor(float ratio)
    {
        switch (HudRules.StateFor(ratio))
        {
            case HudRules.HealthState.Critical: return Danger;
            case HudRules.HealthState.Low: return Warning;
            default: return HealthMint;
        }
    }

    // The health number: white while healthy (the bar carries the mint), amber and red as the bar
    public static Color HealthTextColor(float ratio) =>
        HudRules.StateFor(ratio) == HudRules.HealthState.Healthy ? HudText : HealthColor(ratio);

    // The clock's figures, larger than the other HUD values' captions so the time reads at a glance
    public const int HudTimerSize = 40;

    #endregion

    #region HUD

    // Every combat panel, so the HUD opacity setting can recolour them all at once
    private static readonly System.Collections.Generic.List<Image> combatPanels = new System.Collections.Generic.List<Image>();
    private static float hudPanelAlpha = HudPanelOpacity;

    // A flat dark HUD panel with rounded corners, at the HUD opacity setting
    public static Image StyleCombatPanel(Image image)
    {
        if (image == null) return null;
        Round(image, HudPanelRadius);
        image.color = new Color(HudSurface.r, HudSurface.g, HudSurface.b, hudPanelAlpha);
        image.raycastTarget = false;
        if (!combatPanels.Contains(image)) combatPanels.Add(image);
        return image;
    }

    // The panels' opacity (the HUD OPACITY setting). Only the panels change; text, bars and icons
    // keep their own colours.
    public static void SetHudPanelOpacity(float alpha)
    {
        hudPanelAlpha = Mathf.Clamp01(alpha);
        for (int i = combatPanels.Count - 1; i >= 0; i--)
        {
            Image panel = combatPanels[i];
            if (panel == null) { combatPanels.RemoveAt(i); continue; }
            panel.color = new Color(HudSurface.r, HudSurface.g, HudSurface.b, hudPanelAlpha);
        }
    }

    // A HUD text element: no raycasts, overflowing rather than wrapping, and placed by the caller
    public static Text CreateHudLabel(Transform parent, string name, string text, int size, Color color, TextAnchor alignment)
    {
        Text label = NewText(name, parent, size, color, alignment);
        label.text = text;
        return label;
    }

    public static void AddCombatOutline(Graphic graphic)
    {
        Outline outline = graphic.GetComponent<Outline>();
        if (outline == null) outline = graphic.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0.02f, 0.025f, 0.04f, 0.96f);
        outline.effectDistance = new Vector2(1.5f, -1.5f);
        outline.useGraphicAlpha = false;
    }

    public static void AddAimDotOutline(Graphic graphic)
    {
        AddCombatOutline(graphic);
        Outline edge = graphic.GetComponent<Outline>();
        edge.effectColor = Color.black;
        edge.effectDistance = new Vector2(2f, -2f);
    }

    // The combat HUD, laid out in four clusters round a clear centre:
    //  - bottom left: the health panel, HEALTH and "72 / 100 HP" over a slim bar marked in quarters,
    //    with the spawn shield's countdown above it;
    //  - bottom right: the weapon panel, the form's name, energy left, shots left over a segmented
    //    energy meter and what the gun's busy doing; the forms as a strip above it, and the plasma
    //    grenade above that;
    //  - top centre: the match score strip, the clock with the score and goal (Manager.ScoreStrip);
    //  - top right: the kill feed (FeedbackUI).
    // Panels are flat dark surfaces (StyleCombatPanel). Kills and deaths aren't on the HUD any more
    // (the score strip and scoreboard have them), nor is the player's own name. The prefab objects
    // stay where code looks them up (HudPaths); only their look changes.
    public static void StyleHud(Transform hud)
    {
        if (hud == null) return;
        UseFontIn(hud.root);
        ScaleConsistently(hud);
        Image healthTrack = null;
        Text healthValue = null;
        Text weaponLabel = null;
        RectTransform ammo = hud.Find("Ammo") as RectTransform;
        Text ammoText = null;

        // Health: a dark panel bottom left, HEALTH over "72 / 100 HP" over a slim bar marked in quarters
        // (the spawn shield's card sits above it, HudFeedback)
        RectTransform health = hud.Find("Health") as RectTransform;
        RectTransform bar = health != null ? health.Find("Bar") as RectTransform : null;
        if (bar != null)
        {
            Place(health, Vector2.zero, new Vector2(HudMargin, HudMargin), new Vector2(HudClusterWidth, HudClusterHeight));
            health.localScale = Vector3.one;
            Image panel = health.Find("Panel")?.GetComponent<Image>();
            if (panel == null)
            {
                panel = NewImage("Panel", health, HudSurface, HudPanelRadius);
                panel.transform.SetAsFirstSibling();
            }
            Stretch(panel.rectTransform);
            StyleCombatPanel(panel);

            Vector2 barPosition = new Vector2(HudPadding, HudPadding);
            Vector2 barSize = new Vector2(HudInnerWidth, HudBarHeight);
            // The prefab's own background (missing in some maps) becomes the track; otherwise add one
            Image track = health.Find("Background")?.GetComponent<Image>();
            if (track == null) track = health.Find("Track")?.GetComponent<Image>();
            if (track == null) track = NewImage("Track", health, Color.clear, 0f);
            Round(track, HudMeterRadius);
            track.color = HudTrack;
            track.raycastTarget = false;
            track.transform.localScale = Vector3.one;
            track.transform.SetSiblingIndex(bar.GetSiblingIndex());
            Place(track.rectTransform, Vector2.zero, barPosition, barSize);
            // HudFeedback scales the bar's width from its left edge, so the pivot stays bottom left
            Place(bar, Vector2.zero, barPosition, barSize);
            Image barImage = bar.GetComponent<Image>();
            if (barImage != null)
            {
                Round(barImage, HudMeterRadius);
                barImage.color = HealthFull;
            }
            healthTrack = track;

            // Quarter marks over the bar, so a glance tells "half" from "a third"
            if (health.Find("Quarters") == null)
            {
                RectTransform quarters = new GameObject("Quarters", typeof(RectTransform)).GetComponent<RectTransform>();
                quarters.SetParent(health, false);
                for (int i = 1; i < 4; i++) NewImage("Mark " + i, quarters, HudSurface, 0f);
            }
            RectTransform marks = (RectTransform)health.Find("Quarters");
            Place(marks, Vector2.zero, barPosition, barSize);
            for (int i = 0; i < marks.childCount; i++)
                Place((RectTransform)marks.GetChild(i), Vector2.zero, new Vector2(barSize.x * (i + 1) / 4f - 1f, 0f), new Vector2(2f, barSize.y));
            // Above the bar and the damage trail HudFeedback puts under it
            marks.SetAsLastSibling();

            Text label = health.Find("Label")?.GetComponent<Text>();
            if (label == null) label = CreateHudLabel(health, "Label", "HEALTH", HudCaptionSize, HudMuted, TextAnchor.UpperLeft);
            Place(label.rectTransform, new Vector2(0f, 1f), new Vector2(HudPadding, -12f), new Vector2(160f, 20f));

            // The number above the bar: "72 / 100 HP" (set by HudFeedback)
            healthValue = health.Find("Value")?.GetComponent<Text>();
            if (healthValue == null) healthValue = NewText("Value", health, HudValueSize, HealthFull, TextAnchor.LowerLeft);
            StyleText(healthValue, HudValueSize, HealthFull, TextAnchor.LowerLeft);
            SetFont(healthValue, FontRole.Data);
            healthValue.text = "";
            healthValue.horizontalOverflow = HorizontalWrapMode.Overflow;
            healthValue.verticalOverflow = VerticalWrapMode.Overflow;
            // Pivot on the bottom left, so the hit flash grows the number up and away from the bar
            Place(healthValue.rectTransform, Vector2.zero, new Vector2(HudPadding - 2f, HudValueY), new Vector2(HudInnerWidth, 60f));
            AddShadow(healthValue, 0.5f);
        }

        // The player's own name and level: kept (Player and Manager write to it) but not drawn, since
        // it tells you nothing in a fight. The scoreboard and the menu show it.
        Text username = hud.Find("Username/Text")?.GetComponent<Text>();
        if (username != null) username.enabled = false;

        // Weapon: a dark panel bottom right. The form's name top left (always), the energy left top
        // right, shots left big over the segmented energy meter, and what's stopping the gun firing
        // (swapping the cell, transforming, no energy) on its own line left of the count (HudFeedback
        // builds the meter, the status and the energy readout)
        if (ammo != null)
        {
            Place(ammo, new Vector2(1f, 0f), new Vector2(-HudMargin, HudMargin), new Vector2(HudClusterWidth, HudClusterHeight));
            ammo.localScale = Vector3.one;
            Image panel = ammo.Find("Panel")?.GetComponent<Image>();
            if (panel == null)
            {
                panel = NewImage("Panel", ammo, HudSurface, HudPanelRadius);
                panel.transform.SetAsFirstSibling();
            }
            Stretch(panel.rectTransform);
            StyleCombatPanel(panel);

            ammoText = ammo.Find("Text")?.GetComponent<Text>();
            if (ammoText != null)
            {
                StyleText(ammoText, HudValueSize, HudText, TextAnchor.LowerRight);
                SetFont(ammoText, FontRole.Data);
                ammoText.horizontalOverflow = HorizontalWrapMode.Overflow;
                ammoText.verticalOverflow = VerticalWrapMode.Overflow;
                Place(ammoText.rectTransform, new Vector2(1f, 0f), new Vector2(-HudPadding + 2f, HudValueY), new Vector2(220f, 60f));
                AddShadow(ammoText, 0.5f);
            }

            weaponLabel = ammo.Find("Weapon")?.GetComponent<Text>();
            if (weaponLabel == null) weaponLabel = NewText("Weapon", ammo, HudLabelSize, HudAccent, TextAnchor.UpperLeft);
            StyleText(weaponLabel, HudLabelSize, HudAccent, TextAnchor.UpperLeft);
            SetFont(weaponLabel, FontRole.Data);
            weaponLabel.text = "";
            weaponLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
            weaponLabel.verticalOverflow = VerticalWrapMode.Truncate;
            Place(weaponLabel.rectTransform, new Vector2(0f, 1f), new Vector2(HudPadding, -11f), new Vector2(144f, 24f));
            weaponLabel.resizeTextForBestFit = true;
            weaponLabel.resizeTextMinSize = 12;
            weaponLabel.resizeTextMaxSize = weaponLabel.fontSize;
        }

        // The gun forms: a strip of slots right above the weapon panel (HudFeedback fills it). The
        // prefab hangs it from the middle of the right edge as a tall column; it's now one short row.
        RectTransform arsenal = hud.Find("Arsenal") as RectTransform;
        if (arsenal != null)
        {
            Place(arsenal, new Vector2(1f, 0f), new Vector2(-HudMargin, HudMargin + FormStripY), new Vector2(HudClusterWidth, FormSlotHeight));
            arsenal.localScale = Vector3.one;
        }

        // Timer: the root of the match score strip, top centre. Its backdrop is the strip's one panel
        // (clock in the middle, the two sides either side, Manager.ScoreStrip), with a thin accent line
        // under the clock. The Manager turns the clock amber, then red, near the end, and moves the
        // whole strip out of the HUD so it stays up while you're dead.
        RectTransform timer = hud.Find("Timer") as RectTransform;
        if (timer != null)
        {
            Place(timer, new Vector2(0.5f, 1f), new Vector2(0f, -ScoreStripTop), Vector2.zero);
            Image backdrop = timer.Find("Backdrop")?.GetComponent<Image>();
            if (backdrop == null)
            {
                backdrop = NewImage("Backdrop", timer, HudSurface, HudPanelRadius);
                backdrop.transform.SetAsFirstSibling();
            }
            StyleCombatPanel(backdrop);
            Place(backdrop.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(TimerSize.x, ScoreStripHeight));
            Image accent = backdrop.transform.Find("Accent")?.GetComponent<Image>();
            if (accent == null) accent = NewImage("Accent", backdrop.transform, HudAccent, 1.5f);
            accent.color = HudAccent;
            Place(accent.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 6f), new Vector2(TimerSize.x - 72f, 3f));
            Text text = timer.Find("Text")?.GetComponent<Text>();
            if (text != null)
            {
                StyleText(text, HudTimerSize, TextColor, TextAnchor.MiddleCenter);
                SetFont(text, FontRole.Data);
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 18;
                text.resizeTextMaxSize = HudTimerSize;
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                text.verticalOverflow = VerticalWrapMode.Truncate;
                Place(text.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -11f), new Vector2(TimerSize.x - 8f, 46f));
            }
        }

        // Kills and deaths: kept (the Manager writes to them, and copies the Kills text for the XP
        // popup) but not drawn; the score strip shows your score against the leader instead
        RectTransform stats = hud.Find("Stats") as RectTransform;
        if (stats != null)
        {
            Place(stats, new Vector2(0f, 1f), new Vector2(HudMargin, -26f), Vector2.zero);
            StatLine(stats.Find("Kills"), 0f, TextColor);
            StatLine(stats.Find("Deaths"), -30f, MutedText);
            foreach (Text line in stats.GetComponentsInChildren<Text>(true)) line.enabled = false;
        }

        // Crosshair: a small white dot with a dark outline, visible on any background. HudFeedback adds
        // the spread ticks, the kill ring and the cap shot stamp round it.
        Transform dot = hud.Find("Crosshair/Dot");
        if (dot != null)
        {
            Image image = dot.GetComponent<Image>();
            image.sprite = Rounded;
            image.type = Image.Type.Simple;
            image.color = HudText;
            ((RectTransform)dot).sizeDelta = new Vector2(6f, 6f);
            AddAimDotOutline(image);
        }

        StyleLeaderboard(hud.Find("Leaderboard"));

        // The parts that change often get canvases of their own, so a change re-batches only them
        // and not the whole match canvas (HUD, scoreboard, menus): the crosshair moves every frame,
        // the shots left change with every shot, health with every hit, the clock every second
        IsolateCanvas(hud.Find("Crosshair"));
        IsolateCanvas(ammo);
        IsolateCanvas(health);
        IsolateCanvas(arsenal);
        IsolateCanvas(timer);

        HudFeedback.Attach(hud, health != null ? health.Find("Bar") as RectTransform : null, healthTrack, healthValue,
            weaponLabel, hud.Find("Crosshair"), ammo, ammoText, arsenal);
    }

    // The form strip's place above the weapon panel (from the panel's bottom) and its slots' height.
    // The plasma indicator shares the ammo panel header.
    public const float FormStripY = HudClusterHeight + HudGap;
    public const float FormSlotHeight = 52f;
    public const float GrenadeRowY = FormStripY + FormSlotHeight + HudGap;
    public static readonly Vector2 GrenadeSize = new Vector2(132f, 36f);

    // Gives a part of the UI a canvas of its own, nested in its canvas: drawn in the same place and
    // order, but rebuilt on its own when something in it changes. Only for parts nobody clicks (a
    // nested canvas needs its own GraphicRaycaster to take clicks).
    public static void IsolateCanvas(Transform part)
    {
        if (part == null || part.GetComponent<Canvas>() != null) return;
        Canvas parent = part.GetComponentInParent<Canvas>(true);
        Canvas canvas = part.gameObject.AddComponent<Canvas>();
        if (parent != null) canvas.referencePixelsPerUnit = parent.referencePixelsPerUnit;
    }

    public static readonly Vector2 TimerSize = new Vector2(168f, 46f);
    // The match score strip: one panel this tall, the clock's TimerSize.x in the middle and a side of
    // ScoreSideWidth either side while the scores show
    public const float ScoreStripHeight = 72f;
    // The strip's top, down from the top of the safe area
    public const float ScoreStripTop = 20f;
    public const float ScoreSideWidth = 176f;
    // The goal line under the strip and Cap Heist's cap states under that
    public const int ScoreGoalSize = 17;
    public const float ScoreGoalHeight = 24f;
    // Behind small text over the open view. Nearly solid at any HUD opacity: in linear colour a see-through
    // plate turns light grey over a bright sky or a white wall.
    public static readonly Color HudTextPlate = new Color(0.063f, 0.106f, 0.161f, 0.96f);
    public static readonly Color TimerBackdrop = new Color(0f, 0f, 0f, 0.6f);
    // The timer near the end of a timed match: amber for the last 30 seconds, red for the last 10
    public static readonly Color TimerWarning = Warning;
    public static readonly Color TimerCritical = Danger;

    // The map scenes' canvases scale with the screen's width, so on wide screens and phones (which
    // are wider than 16:9) the whole HUD grew taller than the screen allowed and crowded together.
    // Expand keeps the canvas at least 1920 x 1080: the HUD is the same size relative to the screen's
    // height on any wide screen, and nothing laid out for 1920 wide is ever cut off on narrower ones.
    private static void ScaleConsistently(Transform hud)
    {
        Canvas canvas = hud.GetComponentInParent<Canvas>();
        CanvasScaler scaler = canvas != null ? canvas.rootCanvas.GetComponent<CanvasScaler>() : null;
        if (scaler == null || scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize) return;
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
    }

    // A dark pill behind a line of text, sized to the text: for the score lines under the timer,
    // which sit over the bright sky. Call again after the text changes.
    public static Image FitBackdrop(Image backdrop, Text text, float padding = 14f, float height = 30f)
    {
        if (text == null) return backdrop;
        RectTransform rect = text.rectTransform;
        if (backdrop == null)
        {
            backdrop = NewImage(text.name + " Backdrop", rect.parent, HudTextPlate, height / 2f);
            backdrop.raycastTarget = false;
            backdrop.transform.SetSiblingIndex(rect.GetSiblingIndex());
        }
        bool show = text.gameObject.activeSelf && !string.IsNullOrEmpty(text.text);
        backdrop.gameObject.SetActive(show);
        if (!show) return backdrop;
        RectTransform b = backdrop.rectTransform;
        b.anchorMin = rect.anchorMin;
        b.anchorMax = rect.anchorMax;
        b.pivot = new Vector2(0.5f, 0.5f);
        // The text's middle, wherever its pivot is
        b.anchoredPosition = rect.anchoredPosition + new Vector2((0.5f - rect.pivot.x) * rect.sizeDelta.x, (0.5f - rect.pivot.y) * rect.sizeDelta.y);
        b.sizeDelta = new Vector2(text.preferredWidth + padding * 2f, height);
        return backdrop;
    }

    private static void StatLine(Transform line, float y, Color color)
    {
        Text text = line != null ? line.GetComponent<Text>() : null;
        if (text == null) return;
        StyleText(text, 22, color, TextAnchor.UpperLeft);
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        Place(text.rectTransform, new Vector2(0f, 1f), new Vector2(0f, y), new Vector2(240f, 30f));
        AddShadow(text);
    }

    #endregion

    #region Scoreboard and end screen

    // Dark header and rows. The Manager copies the row template (PlayerCard) for each player.
    public static void StyleLeaderboard(Transform leaderboard)
    {
        if (leaderboard == null) return;
        UseFontIn(leaderboard.root);

        Transform header = leaderboard.Find("Header");
        if (header != null)
        {
            Image image = header.GetComponent<Image>();
            // The menus' panel with its corner brackets
            PanelChrome(image, false);
            StyleText(header.Find("Mode")?.GetComponent<Text>(), 22, TextColor);
            StyleText(header.Find("Map")?.GetComponent<Text>(), 15, MutedText);
        }

        Transform card = leaderboard.Find("PlayerCard");
        if (card != null)
        {
            Image image = card.GetComponent<Image>();
            Round(image, ControlRadius);
            if (image != null) image.color = Surface;
            foreach (Text text in card.GetComponentsInChildren<Text>(true))
            {
                bool tag = text.name.EndsWith("Tag");
                StyleText(text, tag ? MenuCaptionSize : MenuLabelSize, tag ? MutedText : TextColor);
                if (text.name == "Level" || text.name.EndsWith("Value")) SetFont(text, FontRole.Data);
                if (text.name == "Level") text.color = AccentText;
            }
            Image icon = card.Find("Icon")?.GetComponent<Image>();
            Round(icon, 4f);
            if (icon != null) icon.color = Track;
        }
    }

    public static void StyleEndGame(Transform endGame)
    {
        if (endGame == null) return;
        UseFontIn(endGame.root);

        Image darken = endGame.Find("Design/Darken")?.GetComponent<Image>();
        if (darken != null) darken.color = Dim;

        Text message = endGame.Find("Design/Message")?.GetComponent<Text>();
        if (message != null)
        {
            StyleText(message, 56, TextColor, TextAnchor.MiddleCenter);
            SetFont(message, FontRole.Display);
            message.horizontalOverflow = HorizontalWrapMode.Overflow;
            Place(message.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 120f), new Vector2(800f, 80f));
            AddShadow(message);
        }

        StyleLeaderboard(endGame.Find("Leaderboard"));
    }

    #endregion

    #region Pause menu

    // A clean button card beside the match summary, fitted together to the safe area by Pause.
    // Settings and Customize keep using the original controls as templates.
    public static void StylePause(Transform pause)
    {
        if (pause == null || pause.childCount == 0) return;
        UseFontIn(pause.root);
        Transform anchor = pause.GetChild(0);
        Stretch((RectTransform)pause);
        Stretch((RectTransform)anchor);
        Reveal(anchor.gameObject);

        Image overlay = anchor.Find("Overlay")?.GetComponent<Image>();
        if (overlay != null)
        {
            Color wash = Backdrop;
            wash.a = 0.6f;
            overlay.color = wash;
            Stretch(overlay.rectTransform);
        }

        Transform buttons = anchor.Find("Buttons");
        if (buttons != null)
        {
            VerticalLayoutGroup layout = buttons.GetComponent<VerticalLayoutGroup>();
            if (layout != null)
            {
                layout.spacing = 8f;
                layout.padding = new RectOffset(24, 24, 24, 24);
                layout.childAlignment = TextAnchor.UpperLeft;
                layout.childControlWidth = layout.childControlHeight = false;
                layout.childForceExpandWidth = layout.childForceExpandHeight = false;
            }
            RectTransform holder = (RectTransform)buttons;
            Place(holder, new Vector2(0.5f, 0.5f), new Vector2(-244f, 0f), new Vector2(360f, 560f));
            Image plate = buttons.GetComponent<Image>();
            if (plate == null) plate = buttons.gameObject.AddComponent<Image>();
            PanelChrome(plate, false);

            Text title = buttons.Find("Logo")?.GetComponent<Text>();
            if (title != null)
            {
                StyleText(title, 48, TextColor, TextAnchor.UpperLeft);
                SetFont(title, FontRole.Display);
                title.text = "PAUSED";
                title.rectTransform.sizeDelta = new Vector2(312f, 90f);
                Text note = NewText("Pause Note", title.transform, MenuCaptionSize, MutedText, TextAnchor.LowerLeft);
                Place(note.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 8f), new Vector2(312f, 20f));
            }

            foreach (Transform child in buttons)
            {
                Button button = child.GetComponent<Button>();
                if (button == null) continue;
                ((RectTransform)child).sizeDelta = new Vector2(312f, 48f);
                // "Button (1)" is Resume, "Button" is Quit (leave the match)
                ButtonStyle style = child.name == "Button (1)" ? ButtonStyle.Primary : child.name == "Button" ? ButtonStyle.Danger : ButtonStyle.Secondary;
                StyleButton(button, style, 20);
                Text label = button.GetComponentInChildren<Text>(true);
                if (label != null && label.text == "QUIT") label.text = "LEAVE MATCH";
                if (label != null && label.text == "BACK TO MATCH") label.text = "RESUME";
            }
        }

        Transform sensitivity = anchor.Find("Sensitivity");
        if (sensitivity != null)
        {
            foreach (Slider slider in sensitivity.GetComponentsInChildren<Slider>(true)) StyleSlider(slider);
            foreach (Transform child in sensitivity)
            {
                Text label = child.GetComponent<Text>();
                if (label != null) StyleText(label, 16, TextColor);
            }
        }
    }

    #endregion
}
