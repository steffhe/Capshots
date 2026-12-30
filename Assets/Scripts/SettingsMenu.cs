using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// Settings panel, in the pause menu and the main menu: a list of categories down its left (LB / RB
// step through them) and the open category's settings in a scrolling list of rows on its right:
//  - GAME: mouse sensitivity (one value for both axes, typed or dragged), stick sensitivity, aim sensitivity, field of view; sprint mode, invert Y
//    and camera effects (screen shake and speed FOV).
//  - AUDIO & VIDEO: master, effects and music volume; graphics quality, frame rate (phones) and the FPS counter; colours
//    and reduced motion.
//  - HUD: the crosshair's size, colour, centre dot, spread ticks (dynamic or fixed, gap, thickness)
//    and outline, with a preview; the HUD's size, panel opacity, animations, kill feed and minimap.
//  - CONTROLS: every keyboard and mouse binding, and the controller's buttons, each changed by
//    pressing its row and then the new key or button. A changed row has its own RESET, and the footer
//    names each binding as it is saved or reset.
//  - ACCOUNT: cloud save (CloudProfile): guest or signed in, the last sync, Sign in with Google (where
//    GoogleSignIn supports it), creating a username and password account, signing in to one or signing out.
// Each category but ACCOUNT resets to its defaults (after a confirmation dialog). Everything saves as it changes
// (GameSettings / GameInput). The panel is built in code from UITheme's shared rows, sliders,
// switches and selectors, and fits the screen's width. In a match it also adds the pause menu's
// Settings and Customize buttons (copies of its Resume button) and the Customize panel
// (CustomizeMenu), so the Pause prefab doesn't need editing. The main menu has the same panel
// (CreateForMainMenu), opened by its Settings tab and button.
public class SettingsMenu : MenuPanel
{
    private Transform anchor;
    private MenuInputHints pauseHints;
    private GameObject mainButtons;
    private GameObject sensitivity;
    private GameObject panel;
    private RectTransform panelRect;

    private Slider sensSlider, stickSlider, fovSlider, scopeSlider, adsSlider, volumeSlider, effectsSlider, musicSlider, crosshairSizeSlider;
    private Slider crosshairGapSlider, crosshairThicknessSlider, hudScaleSlider, hudOpacitySlider, toonSlider, touchSizeSlider, touchOpacitySlider;
    private Text sensCaption, stickCaption;
    private Button touchControlSelector;
    private Slider touchHorizontal, touchVertical;
    private int touchControlIndex;
    private Button sprintButton, qualityButton, frameRateButton, coloursButton, crosshairColourButton;
    private Button mobilePresetButton, mobileSustainedButton;
    private Button vsyncButton, browserScaleButton, browserAdaptiveButton, browserTargetButton;
    private Button browserParticlesButton, browserPostButton, browserLimitButton, browserShadowButton, browserFxaaButton, browserCanvasButton, browserMsaaButton;
    private Text browserActualLabel, benchmarkSummary, benchmarkGraphLabel;
    private Button benchmarkDurationButton;
    private int benchmarkDurationIndex;
    private static readonly int[] BenchmarkDurations = { 30, 60, 120 };
    private readonly Image[] benchmarkBars = new Image[30];
    private float nextPerformanceRefresh;
    private Button telemetryButton;
    private Button fpsButton, invertButton, shakeButton, vibrationButton, reducedMotionButton, crosshairDotButton, crosshairTicksButton;
    private Button crosshairDynamicButton, crosshairOutlineButton, hudAnimationsButton, killFeedButton, minimapButton;
    private Image crosshairSwatch;
    private Image previewDot;
    private RectTransform hudSample;
    private Image hudSampleHealth, hudSampleWeapon;
    private RectTransform touchPreview;
    private readonly List<Image> touchPreviewControls = new List<Image>();
    private readonly Image[] previewTicks = new Image[4];

    private class BindingRow
    {
        public string name;
        public InputAction action;
        public int bindingIndex;
        public Text key;
        // A controller binding (rebound with a controller button) rather than a key
        public bool gamepad;
        // The row's own controls: rebind, and back to the default (shown only while changed)
        public Button button, reset;
    }
    private readonly List<BindingRow> bindingRows = new List<BindingRow>();

    // The panel's size in canvas units: as wide as the screen allows up to PanelMaxWidth, and 860
    // tall (shrunk by FitToScreen if a screen is ever too short)
    private const float PanelMaxWidth = 1180f, PanelMinWidth = 900f;
    private const float PanelHeight = 860f;
    private const float SideWidth = 260f;

    private static readonly Func<float, string> Whole = v => Mathf.RoundToInt(v).ToString();
    private static readonly Func<float, string> Percent = v => Mathf.RoundToInt(v * 100f) + "%";
    private static readonly Func<float, string> Times = v => (Mathf.Round(v * 20f) / 20f).ToString("0.00") + "x";

    // In the main menu rather than the pause menu
    private bool inMainMenu;

    public override bool IsOpen => panel != null && panel.activeSelf;
    // What was selected when the panel opened (its button), to go back to with a controller
    private Selectable returnTo;
    private MenuDialog resetDialog;

    // The footer's note: "CHANGES SAVED" for a moment after a change
    private Text savedNote;
    private Button resetButton;
    // The ACCOUNT tab
    private Text accountStatus, accountSync, accountMessage;
    private InputField accountName, accountPassword;
    private GameObject accountForm;
    private Button signOutButton;
    private float savedUntil;
    private const string SavedIdle = "CHANGES SAVE AUTOMATICALLY";

    public static SettingsMenu Create(Pause pause)
    {
        return pause.gameObject.AddComponent<SettingsMenu>();
    }

    // For the main menu: the panel goes on canvas, hideWhileOpen (the menu column) is hidden while
    // it's open. The templates are kept for MenuPanel; the panel itself is built from UITheme. Open
    // it with Open().
    public static SettingsMenu CreateForMainMenu(Transform canvas, GameObject hideWhileOpen, GameObject buttonTemplate, Slider sliderTemplate, Text labelTemplate)
    {
        GameObject holder = new GameObject("Settings Menu", typeof(RectTransform));
        RectTransform rect = (RectTransform)holder.transform;
        rect.SetParent(canvas, false);
        rect.SetAsLastSibling();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;

        SettingsMenu menu = holder.AddComponent<SettingsMenu>();
        menu.inMainMenu = true;
        menu.anchor = rect;
        menu.mainButtons = hideWhileOpen;
        menu.buttonTemplate = buttonTemplate;
        menu.sliderTemplate = sliderTemplate;
        menu.labelTemplate = labelTemplate;
        return menu;
    }

    public void Open()
    {
        if (panel == null) Build();
        if (panel != null) OpenSettings();
    }

    private void Build()
    {
        if (panel != null || anchor == null) return;
        BuildPanel();
        panel.SetActive(false);
    }

    private void Start()
    {
        if (inMainMenu)
        {
            Build();
            return;
        }

        anchor = transform.GetChild(0);
        Transform buttons = anchor.Find("Buttons");
        Transform sens = anchor.Find("Sensitivity");
        Transform resume = buttons != null ? buttons.Find("Button (1)") : null;
        Transform quit = buttons != null ? buttons.Find("Button") : null;
        Transform xSens = sens != null ? sens.Find("XSens") : null;
        Transform label = sens != null ? sens.Find("Text") : null;

        if (resume == null || quit == null || xSens == null || label == null)
        {
            Debug.LogWarning("SettingsMenu: pause menu layout not found, settings button not added");
            enabled = false;
            return;
        }

        mainButtons = buttons.gameObject;
        sensitivity = sens.gameObject;
        // Sensitivity is now in the settings panel. The old sliders stay hidden in the prefab only
        // as style templates.
        sensitivity.SetActive(false);
        buttonTemplate = resume.gameObject;
        sliderTemplate = xSens.GetComponent<Slider>();
        labelTemplate = label.GetComponent<Text>();

        // "Settings" and "Customize" go where Quit was, and Quit moves down below them
        RectTransform quitRect = (RectTransform)quit;
        GameObject settingsButton = NewButton(buttons, "SETTINGS", OpenSettings);
        settingsButton.transform.SetSiblingIndex(quit.GetSiblingIndex());
        ((RectTransform)settingsButton.transform).anchoredPosition = quitRect.anchoredPosition;
        quitRect.anchoredPosition -= new Vector2(0f, 60f);

        CustomizeMenu customize = CustomizeMenu.CreateForPause(gameObject, anchor, mainButtons, buttonTemplate, labelTemplate);
        GameObject customizeButton = NewButton(buttons, "CUSTOMIZE", customize.Open);
        customizeButton.transform.SetSiblingIndex(quit.GetSiblingIndex());
        ((RectTransform)customizeButton.transform).anchoredPosition = quitRect.anchoredPosition;
        quitRect.anchoredPosition -= new Vector2(0f, 60f);

        BuildPanel();
        panel.SetActive(false);
    }

    private void Update()
    {
        if (IsOpen && currentTab == 2 && Time.unscaledTime >= nextPerformanceRefresh)
        {
            nextPerformanceRefresh = Time.unscaledTime + 0.5f;
            RefreshPerformance();
        }
        if (panel == null || !panel.activeSelf) return;
        FitToScreen();
        // Unpausing hides the whole pause menu: go back to the main pause buttons for next time
        if (!anchor.gameObject.activeSelf)
        {
            CloseSettings();
            return;
        }
        if (savedUntil > 0f && Time.unscaledTime > savedUntil)
        {
            savedUntil = 0f;
            savedNote.text = SavedIdle;
            savedNote.color = UITheme.MutedText;
        }
        // A dialog over the panel, a rebind or an open list takes the controller's and Esc's presses
        if (MenuDialog.IsOpen || GameInput.IsRebinding || OptionPicker.Showing) return;
        // The controller's B closes the panel, in the main menu and the pause menu
        if (MenuNavigation.TakeBack())
        {
            CloseSettings();
            return;
        }
        // LB / RB step through the categories
        Gamepad pad = Gamepad.current;
        if (pad != null)
        {
            int step = pad.leftShoulder.wasPressedThisFrame ? -1 : pad.rightShoulder.wasPressedThisFrame ? 1 : 0;
            if (step != 0)
            {
                ShowTab(MenuRules.StepTab(currentTab, step, tabPages.Count));
                MenuNavigation.Focus(FirstOnTab());
            }
        }
        // In the main menu, Esc closes the panel (in a match it unpauses, closing it as above)
        Keyboard keyboard = Keyboard.current;
        if (inMainMenu && keyboard != null && keyboard.escapeKey.wasPressedThisFrame) CloseSettings();
    }

    #region Panel

    // Fits the panel to the screen: as wide as there's room for (between PanelMinWidth and
    // PanelMaxWidth), and scaled down if the screen is too short or narrow even for that
    private void FitToScreen()
    {
        Canvas canvas = panel.GetComponentInParent<Canvas>();
        if (canvas == null || canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay) return;
        Transform parent = panel.transform.parent;
        float parentScale = parent != null ? parent.lossyScale.y : 1f;
        if (parentScale <= 0f) return;
        Rect safe = Screen.safeArea;
        if (inMainMenu && UITheme.IsPhone)
        {
            float margin = MenuRules.MobileSideMargin * parentScale;
            float bottom = safe.yMin + MenuRules.MobileBottomClearance * parentScale;
            float top = safe.yMax - MenuRules.MobileTopClearance * parentScale;
            float availableWidth = (safe.width - margin * 2f) / parentScale;
            float mobileWidth = Mathf.Clamp(availableWidth, PanelMinWidth, PanelMaxWidth);
            panelRect.sizeDelta = new Vector2(mobileWidth, PanelHeight);
            float mobileFit = Mathf.Max(0.01f, MenuRules.FitScale(mobileWidth, PanelHeight, availableWidth, (top - bottom) / parentScale));
            panelRect.localScale = new Vector3(mobileFit, mobileFit, 1f);
            if (RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)anchor,
                new Vector2(safe.center.x, (top + bottom) * 0.5f), null, out Vector3 world))
                panelRect.position = world;
            return;
        }
        float room = safe.width * 0.96f / parentScale;
        float width = Mathf.Clamp(room, PanelMinWidth, PanelMaxWidth);
        if (!Mathf.Approximately(panelRect.sizeDelta.x, width)) panelRect.sizeDelta = new Vector2(width, PanelHeight);
        float fit = Mathf.Min(1f, safe.height * 0.98f / (PanelHeight * parentScale), room / width);
        if (!Mathf.Approximately(panel.transform.localScale.x, fit)) panel.transform.localScale = new Vector3(fit, fit, 1f);
        if (RectTransformUtility.ScreenPointToWorldPointInRectangle((RectTransform)parent, safe.center, null, out Vector3 safeCentre)) panelRect.position = safeCentre;
    }

    #region Tabs

    private static readonly string[] TabNames = { "GAME", "AUDIO", "VIDEO", "CROSSHAIR", "HUD", "CONTROLS", "TOUCH", "ACCOUNT" };
    private const int AccountTab = 7;
    private readonly List<GameObject> tabPages = new List<GameObject>();
    private UITheme.Tabs tabs;
    private Text pageTitle;
    private int currentTab;

    private void ShowTab(int index)
    {
        if (tabPages.Count == 0) return;
        currentTab = (index % tabPages.Count + tabPages.Count) % tabPages.Count;
        for (int i = 0; i < tabPages.Count; i++) tabPages[i].SetActive(i == currentTab);
        tabs.Select(currentTab, false);
        pageTitle.text = TabNames[currentTab];
        if (resetButton != null) resetButton.gameObject.SetActive(currentTab != AccountTab);
        if (currentTab == AccountTab) RefreshAccount();
    }

    // The first control on the open category, for a controller
    private Selectable FirstOnTab()
    {
        if (tabPages.Count == 0) return null;
        return tabPages[currentTab].GetComponentInChildren<Selectable>();
    }

    #endregion

    #region Panel layout

    private void BuildPanel()
    {
        panel = new GameObject("Settings", typeof(RectTransform), typeof(Image));
        panelRect = (RectTransform)panel.transform;
        panelRect.SetParent(anchor, false);
        panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = new Vector2(0.5f, 0.5f);
        panelRect.anchoredPosition = Vector2.zero;
        panelRect.sizeDelta = new Vector2(PanelMaxWidth, PanelHeight);
        Image background = panel.GetComponent<Image>();
        background.raycastTarget = true;
        UITheme.PanelChrome(background);
        Color opaque = UITheme.Panel;
        opaque.a = 1f;
        background.color = opaque;
        // Fades in each time it opens
        UITheme.Reveal(panel);
        if (!inMainMenu) pauseHints = MenuInputHints.AddPausePanel(anchor);

        Text title = UITheme.TextBand(panelRect, "Title", "SETTINGS", UITheme.MenuTitleSize, UITheme.TextColor, UITheme.Space5, UITheme.Space5, 24f, 48f);
        UITheme.SetFont(title, UITheme.FontRole.Display);
        UITheme.TextBand(panelRect, "Save Hint", "CHANGES SAVE AUTOMATICALLY", UITheme.MenuCaptionSize, UITheme.MutedText, 260f, UITheme.Space5, 24f, 48f, TextAnchor.MiddleRight);

        // Categories are cards under the shared header, alongside the scrolling page.
        RectTransform s = UITheme.NewRect("Sidebar", panelRect);
        s.anchorMin = new Vector2(0f, 0f);
        s.anchorMax = new Vector2(0f, 1f);
        s.pivot = new Vector2(0f, 0.5f);
        s.offsetMin = new Vector2(UITheme.Space3, 104f);
        s.offsetMax = new Vector2(SideWidth, -96f);
        tabs = UITheme.NewTabs(s, TabNames, ShowTab, true);
        RectTransform t = tabs.Root;
        t.anchorMin = new Vector2(0f, 1f);
        t.anchorMax = new Vector2(1f, 1f);
        t.pivot = new Vector2(0.5f, 1f);
        float tabsHeight = TabNames.Length * 48f + (TabNames.Length - 1) * UITheme.Space1;
        t.offsetMin = new Vector2(UITheme.Space3, -tabsHeight);
        t.offsetMax = new Vector2(-UITheme.Space3, 0f);

        // The open category: its name, then its rows scrolling under it
        RectTransform body = UITheme.NewRect("Body", panelRect);
        UITheme.Stretch(body);
        body.offsetMin = new Vector2(SideWidth + 40f, 104f);
        body.offsetMax = new Vector2(-40f, -96f);
        pageTitle = UITheme.TextBand(body, "Category", "", UITheme.MenuHeadingSize, UITheme.TextColor, 0f, 0f, 4f, 48f);
        UITheme.SetFont(pageTitle, UITheme.FontRole.Display);
        RectTransform pages = UITheme.NewRect("Pages", body);
        UITheme.Stretch(pages);
        pages.offsetMax = new Vector2(0f, -64f);

        BuildGameTab(NewTabPage(pages, "Game"));
        BuildAudioTab(NewTabPage(pages, "Audio"));
        BuildVideoTab(NewTabPage(pages, "Video"));
        BuildCrosshairTab(NewTabPage(pages, "Crosshair"));
        BuildHudTab(NewTabPage(pages, "Hud"));
        BuildControlsTab(NewTabPage(pages, "Controls"));
        BuildTouchTab(NewTabPage(pages, "Touch"));
        BuildAccountTab(NewTabPage(pages, "Account"));

        BuildFooter();
        CloudProfile.Changed += OnCloudChanged;

        ShowTab(0);
        Resync();
        RefreshBindings();
    }

    private RectTransform NewTabPage(RectTransform pages, string name)
    {
        RectTransform page = UITheme.NewRect("Tab " + name, pages);
        UITheme.Stretch(page);
        tabPages.Add(page.gameObject);
        UITheme.NewScroll(page, out RectTransform content, UITheme.Space2, true);
        // Room on the right for the selection frame
        content.GetComponent<VerticalLayoutGroup>().padding = new RectOffset(2, 8, 2, 16);
        return content;
    }

    // Reset (left), the saved note, Done (right): under the category's rows
    private void BuildFooter()
    {
        RectTransform footer = UITheme.NewRect("Footer", panelRect);
        footer.anchorMin = new Vector2(0f, 0f);
        footer.anchorMax = new Vector2(1f, 0f);
        footer.pivot = new Vector2(0.5f, 0f);
        footer.offsetMin = new Vector2(SideWidth + 40f, 32f);
        footer.offsetMax = new Vector2(-40f, 88f);
        Image rule = UITheme.NewImage("Rule", footer, UITheme.Hairline, 0f);
        UITheme.Place(rule.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, 12f), Vector2.zero);
        rule.rectTransform.anchorMin = new Vector2(0f, 1f);
        rule.rectTransform.anchorMax = new Vector2(1f, 1f);
        rule.rectTransform.sizeDelta = new Vector2(0f, 1f);

        Button reset = resetButton = UITheme.NewButton(footer, "RESET TAB TO DEFAULTS", UITheme.ButtonStyle.Ghost, ConfirmReset, UITheme.MenuLabelSize, 48f);
        UITheme.Place((RectTransform)reset.transform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(280f, 48f));

        savedNote = UITheme.NewText("Saved", footer, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleCenter);
        UITheme.Stretch(savedNote.rectTransform);
        savedNote.rectTransform.offsetMin = new Vector2(296f, 0f);
        savedNote.rectTransform.offsetMax = new Vector2(-236f, 0f);
        savedNote.text = SavedIdle;

        Button done = UITheme.NewButton(footer, "DONE", UITheme.ButtonStyle.Primary, CloseSettings, UITheme.MenuBodySize, 52f);
        UITheme.Place((RectTransform)done.transform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(220f, 52f));
    }

    private static void Section(RectTransform content, string name)
    {
        Text header = UITheme.NewLabel(content, name, UITheme.MenuCaptionSize, UITheme.AccentText, TextAnchor.LowerLeft, 36f);
        UITheme.SectionHeader(header);
    }

    private Slider SliderSetting(RectTransform content, string name, string caption, float min, float max, bool whole, float value, Func<float, string> format, Action<float> set, bool typed = false)
    {
        RectTransform slot = UITheme.NewSettingRow(content, name, caption);
        return UITheme.NewSlider(slot, min, max, whole, value, format, v =>
        {
            set(v);
            Changed();
        }, typed);
    }

    private Button SwitchSetting(RectTransform content, string name, string caption, bool on, Action<bool> set)
    {
        RectTransform slot = UITheme.NewSettingRow(content, name, caption);
        return UITheme.NewSwitch(slot, on, v =>
        {
            set(v);
            Changed();
        });
    }

    private Button SelectorSetting(RectTransform content, string name, string caption, UnityAction onClick, bool cycle)
    {
        RectTransform slot = UITheme.NewSettingRow(content, name, caption, UITheme.SettingRowHeight, 300f);
        return UITheme.NewSelector(slot, "", onClick, cycle);
    }

    private static Text Caption(Selectable control)
    {
        Transform row = control.transform;
        while (row != null && row.Find("Control") == null) row = row.parent;
        return row != null ? row.Find("Caption")?.GetComponent<Text>() : null;
    }

    // Look and movement: the sensitivities and field of view; sprint, invert Y and camera effects
    private void BuildGameTab(RectTransform page)
    {
        Section(page, "LOOK");
        // The caption: the mouse travel for a full turn at a common 800 DPI, so the number means something
        // One value for both axes; the readout is a box the number can be typed into
        sensSlider = SliderSetting(page, "MOUSE SENSITIVITY", " ", GameSettings.MinSensitivity, GameSettings.MaxSensitivity, true, GameSettings.Sensitivity, Whole, v => GameSettings.Sensitivity = v, true);
        sensCaption = Caption(sensSlider);
        adsSlider = SliderSetting(page, "AIM SENSITIVITY", "Look speed while aiming down sights", 0.1f, 2f, false, GameSettings.AdsSensitivity, Times, v => GameSettings.AdsSensitivity = Mathf.Round(v * 20f) / 20f);
        // Gamepad look, separate from the mouse: the caption gives degrees a second at a full push
        stickSlider = SliderSetting(page, "STICK SENSITIVITY", " ", GameSettings.MinStickSensitivity, GameSettings.MaxStickSensitivity, false, GameSettings.StickSensitivity, Times, v => GameSettings.StickSensitivity = Mathf.Round(v * 20f) / 20f);
        stickCaption = Caption(stickSlider);
        scopeSlider = SliderSetting(page, "SNIPER FIELD OF VIEW", "Higher values show more of the arena at lower magnification", GameSettings.DefaultScopeFov, GameSettings.MaxScopeFov, true, GameSettings.ScopeFov, Whole, v => GameSettings.ScopeFov = v);
        fovSlider = SliderSetting(page, "FIELD OF VIEW", null, GameSettings.MinFov, GameSettings.MaxFov, true, GameSettings.Fov, Whole, v => GameSettings.Fov = v);

        Section(page, "MOVEMENT & VIEW");
        sprintButton = SelectorSetting(page, "SPRINT", "Hold the key, or press it once", () =>
        {
            GameSettings.ToggleSprint = !GameSettings.ToggleSprint;
            Changed();
        }, true);
        invertButton = SwitchSetting(page, "INVERT Y", null, GameSettings.InvertY, v => GameSettings.InvertY = v);
        shakeButton = SwitchSetting(page, "CAMERA EFFECTS", "Screen shake and the view widening with speed", GameSettings.ScreenShake, v => GameSettings.ScreenShake = v);
        vibrationButton = SwitchSetting(page, "CONTROLLER VIBRATION", "Shots, kills, hits and blasts", GameSettings.ControllerVibration, v => GameSettings.ControllerVibration = v);

        Section(page, "TIPS");
        // The first-match tips, facility tips and controls card come back the next time they apply
        Button tips = null;
        tips = UITheme.NewButton(page, "SHOW TIPS AGAIN", UITheme.ButtonStyle.Secondary, () =>
        {
            Manager.ResetTips();
            UITheme.SetLabel(tips, "TIPS WILL SHOW AGAIN");
        }, UITheme.MenuBodySize, 48f);
    }

    // The three volumes; graphics quality, frame rate (phones) and the FPS counter; colours and reduced motion
    private void BuildAudioTab(RectTransform page)
    {
        Section(page, "AUDIO");
        volumeSlider = SliderSetting(page, "MASTER VOLUME", null, 0f, 1f, false, GameSettings.Volume, Percent, v => GameSettings.Volume = v);
        effectsSlider = SliderSetting(page, "SOUND EFFECTS", null, 0f, 1f, false, GameSettings.EffectsVolume, Percent, v => GameSettings.EffectsVolume = v);
        // The menu's music and the end of a match's
        musicSlider = SliderSetting(page, "MUSIC", "Menu, match and Outbreak music", 0f, 1f, false, GameSettings.MusicVolume, Percent, v => GameSettings.MusicVolume = v);

    }

    private static string BrowserReadout()
    {
        string world = GameSettings.BrowserAdaptive
            ? $"WORLD {BrowserGraphics.RenderScale:P0} (ADAPTIVE, MAX {GameSettings.BrowserScale}%)"
            : $"WORLD {BrowserGraphics.RenderScale:P0} (FIXED)";
        return $"{world}  /  CANVAS {Screen.width}×{Screen.height}  /  GOAL {BrowserGraphics.EffectiveGoal} FPS";
    }

    private void BuildVideoTab(RectTransform page)
    {
        Section(page, "VIDEO");
        if (GameSettings.HasMobileVideo)
        {
            mobilePresetButton = SelectorSetting(page, "MOBILE PRESET", "Apply a starting point; individual settings remain adjustable.", () =>
            {
                OptionPicker.Open(mobilePresetButton, GameSettings.MobilePresetNames, 1, i =>
                {
                    GameSettings.ApplyMobilePreset(i);
                    Resync();
                    Changed();
                });
            }, false);
            UITheme.SetLabel(mobilePresetButton, "APPLY");
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        mobileSustainedButton = SwitchSetting(page, "ANDROID SUSTAINED PERFORMANCE",
            "Requests sustained mode when supported; device behavior varies.", GameSettings.MobileSustained, v => GameSettings.MobileSustained = v);
#endif
        qualityButton = SelectorSetting(page, Browser.IsBrowser ? "GRAPHICS PRESET" : "GRAPHICS QUALITY",
            Browser.IsBrowser ? "Sets shadows, graphics quality and world resolution" : null, () =>
        {
            if (Browser.IsBrowser)
            {
                OptionPicker.Open(qualityButton, GameSettings.BrowserPresetNames, GameSettings.MatchingBrowserPreset < 0 ? GameSettings.Quality : GameSettings.MatchingBrowserPreset, i =>
                {
                    GameSettings.ApplyBrowserPreset(i);
                    Resync();
                    Changed();
                });
                return;
            }
            string[] names = QualitySettings.names;
            if (names.Length == 0) return;
            string[] options = new string[names.Length];
            for (int i = 0; i < names.Length; i++) options[i] = names[i].ToUpperInvariant();
            OptionPicker.Open(qualityButton, options, GameSettings.Quality, i =>
            {
                GameSettings.Quality = i;
                Changed();
            });
        }, false);
        if (GameSettings.HasFrameRate)
        {
            frameRateButton = SelectorSetting(page, "FRAME RATE", "Targets depend on display refresh; higher uses more battery and heat", () =>
            {
                int[] rates = GameSettings.FrameRates;
                string[] options = new string[rates.Length];
                for (int i = 0; i < rates.Length; i++) options[i] = rates[i] + " FPS";
                OptionPicker.Open(frameRateButton, options, Array.IndexOf(rates, GameSettings.FrameRate), i =>
                {
                    GameSettings.FrameRate = rates[i];
                    Changed();
                });
            }, false);
        }
        if (GameSettings.HasVSync)
            vsyncButton = SwitchSetting(page, "VSYNC", "Off: less input lag, but the picture may tear", GameSettings.VSync, v => GameSettings.VSync = v);
        if (GameSettings.HasAdaptiveVideo)
        {
            Section(page, Browser.IsBrowser ? "BROWSER PERFORMANCE" : "MOBILE PERFORMANCE");
            browserScaleButton = SelectorSetting(page, "WORLD RESOLUTION", "3D render scale (the maximum when adaptive); HUD stays sharp", () =>
            {
                int[] values = GameSettings.BrowserScales;
                string[] options = new string[values.Length];
                for (int i = 0; i < values.Length; i++) options[i] = values[i] + "%";
                OptionPicker.Open(browserScaleButton, options, Array.IndexOf(values, GameSettings.BrowserScale), i =>
                {
                    GameSettings.BrowserScale = values[i];
                    Changed();
                });
            }, false);
            browserAdaptiveButton = SwitchSetting(page, "ADAPTIVE RESOLUTION", "Lowers world resolution under load, raises it again when FPS allows", GameSettings.BrowserAdaptive, v => GameSettings.BrowserAdaptive = v);
            if (Browser.IsBrowser) browserTargetButton = SelectorSetting(page, "ADAPTIVE FPS GOAL", "FPS adaptive resolution aims for; Auto matches the display, up to 120", () =>
            {
                int[] values = GameSettings.BrowserTargets;
                string[] options = new string[values.Length];
                for (int i = 0; i < values.Length; i++) options[i] = values[i] == 0 ? "AUTO" : values[i] + " FPS";
                OptionPicker.Open(browserTargetButton, options, Array.IndexOf(values, GameSettings.BrowserTarget), i =>
                {
                    GameSettings.BrowserTarget = values[i];
                    Changed();
                });
            }, false);
            if (Browser.IsBrowser) browserLimitButton = SelectorSetting(page, "FRAME RATE LIMIT", "Best effort; browser pacing and display refresh may lower the result", () =>
            {
                int[] values = GameSettings.BrowserFrameLimits;
                string[] options = new string[values.Length];
                for (int i = 0; i < values.Length; i++) options[i] = values[i] < 0 ? "BROWSER NATIVE" : values[i] + " FPS";
                OptionPicker.Open(browserLimitButton, options, Array.IndexOf(values, GameSettings.BrowserFrameLimit), i =>
                {
                    GameSettings.BrowserFrameLimit = values[i];
                    Changed();
                });
            }, false);

            Section(page, "VISUAL EFFECTS");
            browserParticlesButton = SelectorSetting(page, "PARTICLE QUALITY", "Secondary sparks, confetti and glass debris", () =>
            {
                OptionPicker.Open(browserParticlesButton, GameSettings.BrowserParticleNames, GameSettings.BrowserParticles, i =>
                {
                    GameSettings.BrowserParticles = i;
                    Changed();
                });
            }, false);
            browserShadowButton = SelectorSetting(page, "SHADOW QUALITY", "Distance and shadow map resolution", () =>
            {
                OptionPicker.Open(browserShadowButton, GameSettings.BrowserShadowNames, GameSettings.BrowserShadows, i => { GameSettings.BrowserShadows = i; Changed(); });
            }, false);
            browserPostButton = SelectorSetting(page, "POSTPROCESSING", "Reduced keeps colour grading but removes bloom", () =>
            {
                OptionPicker.Open(browserPostButton, GameSettings.BrowserPostNames, GameSettings.BrowserPostMode, i => { GameSettings.BrowserPostMode = i; Changed(); });
            }, false);
            browserFxaaButton = SwitchSetting(page, "ANTI-ALIASING (FXAA)", "Smooth edges at a small GPU cost", GameSettings.BrowserFxaa, v => GameSettings.BrowserFxaa = v);
            browserMsaaButton = SelectorSetting(page, "MULTISAMPLING (MSAA)", "Off recommended for responsiveness; higher samples cost GPU bandwidth", () =>
            {
                int[] values = GameSettings.BrowserMsaaSamples;
                string[] options = new string[values.Length];
                for (int i = 0; i < values.Length; i++)
                {
                    int requested = values[i];
                    int supported = BrowserGraphics.SupportedMsaa(requested);
                    options[i] = GameSettings.MsaaName(requested);
                    if (BrowserGraphics.MsaaChecked && supported != requested)
                        options[i] += " (USES " + GameSettings.MsaaName(supported) + ")";
                }
                OptionPicker.Open(browserMsaaButton, options, Array.IndexOf(values, GameSettings.BrowserMsaa), i =>
                {
                    GameSettings.BrowserMsaa = values[i];
                    Changed();
                });
            }, false);
            if (Browser.IsBrowser) browserCanvasButton = SelectorSetting(page, "CANVAS RESOLUTION", "Pixel budget at page load; reload to apply", () =>
            {
                OptionPicker.Open(browserCanvasButton, GameSettings.BrowserCanvasNames, GameSettings.BrowserCanvasMode, i => { GameSettings.BrowserCanvasMode = i; Changed(); });
            }, false);
            browserActualLabel = UITheme.NewLabel(page, "", UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft, 36f);
        }
        toonSlider = SliderSetting(page, "CEL SHADING", "100% is the full look with ink lines, 50% has soft light bands, 0% turns it off", 0f, 1f, false,
            GameSettings.ToonStrength, Percent, v => GameSettings.ToonStrength = v);
        // The frame rate readout (FpsCounter)
        fpsButton = SwitchSetting(page, "FPS COUNTER", null, GameSettings.ShowFps, v => GameSettings.ShowFps = v);

        Section(page, "PERFORMANCE LAB");
        benchmarkSummary = UITheme.NewLabel(page, "", UITheme.MenuCaptionSize, UITheme.TextColor, TextAnchor.MiddleLeft, 110f);
        benchmarkSummary.horizontalOverflow = HorizontalWrapMode.Wrap;
        benchmarkSummary.verticalOverflow = VerticalWrapMode.Truncate;
        Image graph = UITheme.NewImage("Frame time graph", page, UITheme.Surface, UITheme.ControlRadius);
        UITheme.Size(graph, 90f);
        for (int i = 0; i < benchmarkBars.Length; i++)
        {
            Image bar = UITheme.NewImage("Second " + (i + 1), graph.transform, UITheme.Accent, 0f);
            bar.raycastTarget = false;
            bar.rectTransform.anchorMin = new Vector2(i / 30f, 0f);
            bar.rectTransform.anchorMax = new Vector2((i + 1) / 30f, 0f);
            bar.rectTransform.offsetMin = new Vector2(1f, 3f);
            bar.rectTransform.offsetMax = new Vector2(-1f, 3f);
            benchmarkBars[i] = bar;
        }
        benchmarkGraphLabel = UITheme.NewLabel(page, "", UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft, 32f);
        benchmarkDurationButton = SelectorSetting(page, "BENCHMARK LENGTH", "Longer samples expose rare hitches", () =>
        {
            OptionPicker.Open(benchmarkDurationButton, new[] { "30 SEC", "60 SEC", "120 SEC" }, benchmarkDurationIndex, i =>
            {
                benchmarkDurationIndex = i;
                RefreshPerformance();
            });
        }, false);
        UITheme.SetLabel(benchmarkDurationButton, "30 SEC");
        UITheme.NewButton(page, "START BENCHMARK", UITheme.ButtonStyle.Ghost, () =>
        {
            CloseSettings();
            if (!inMainMenu && Pause.paused && TryGetComponent(out Pause pause)) pause.TogglePause();
            FpsCounter.StartBenchmark(BenchmarkDurations[benchmarkDurationIndex]);
        }, UITheme.MenuLabelSize, 48f);
        UITheme.NewButton(page, "CANCEL BENCHMARK", UITheme.ButtonStyle.Ghost, () =>
        {
            FpsCounter.CancelBenchmark();
            RefreshPerformance();
        }, UITheme.MenuLabelSize, 48f);
        UITheme.NewButton(page, "COPY PERFORMANCE REPORT", UITheme.ButtonStyle.Ghost, () =>
        {
            Browser.CopyText(FpsCounter.PerformanceReport);
            if (savedNote != null) { savedNote.text = "REPORT COPY REQUESTED"; savedNote.color = UITheme.AccentText; savedUntil = Time.unscaledTime + 2f; }
        }, UITheme.MenuLabelSize, 48f);

        UITheme.NewButton(page, "COPY WEAPON BALANCE REPORT", UITheme.ButtonStyle.Ghost, () =>
        {
            string report = Manager.RecentBalanceReports;
            if (report.Length > 0) Browser.CopyText(report);
            if (savedNote == null) return;
            savedNote.text = report.Length > 0 ? "REPORT COPY REQUESTED" : "FINISH A PVP MATCH AS HOST FIRST";
            savedNote.color = report.Length > 0 ? UITheme.AccentText : UITheme.Warning;
            savedUntil = Time.unscaledTime + 3f;
        }, UITheme.MenuLabelSize, 48f);

        Section(page, "ACCESSIBILITY");
        // Standard colours, or ones that stay apart with red-green colour blindness
        coloursButton = SelectorSetting(page, "COLOURS", "Team colours that stay apart with red-green colour blindness", () =>
        {
            GameSettings.Colourblind = !GameSettings.Colourblind;
            Changed();
        }, true);
        reducedMotionButton = SwitchSetting(page, "REDUCED MOTION", "Shorter menu transitions and a still menu camera", GameSettings.ReducedMotion, v => GameSettings.ReducedMotion = v);
    }

    // The crosshair: a preview of it, then its size, colour, the dot and the spread ticks
    private void BuildCrosshairTab(RectTransform page)
    {
        Section(page, "CROSSHAIR PREVIEW");
        // Drawn at its real size across a light and a dark wall, since its colour has to read on both
        Image plate = UITheme.NewImage("Crosshair Preview", page, new Color(0.70f, 0.74f, 0.78f, 1f), UITheme.ControlRadius);
        UITheme.Size(plate, 180f);
        Image dark = UITheme.NewImage("Dark", plate.transform, new Color(0.11f, 0.15f, 0.20f, 1f), UITheme.ControlRadius);
        RectTransform d = dark.rectTransform;
        d.anchorMin = new Vector2(0.5f, 0f);
        d.anchorMax = Vector2.one;
        d.offsetMin = d.offsetMax = Vector2.zero;
        Text light = UITheme.TextBand(plate.transform, "Light Label", "LIGHT WALL", UITheme.MenuCaptionSize - 2, new Color(0.11f, 0.15f, 0.20f, 0.7f), UITheme.Space3, UITheme.Space3, 150f, 22f);
        light.alignment = TextAnchor.MiddleLeft;
        Text darkLabel = UITheme.TextBand(plate.transform, "Dark Label", "DARK WALL", UITheme.MenuCaptionSize - 2, new Color(1f, 1f, 1f, 0.55f), UITheme.Space3, UITheme.Space3, 150f, 22f);
        darkLabel.alignment = TextAnchor.MiddleRight;
        previewDot = UITheme.NewImage("Dot", plate.transform, Color.white, 0f);
        previewDot.sprite = UITheme.Rounded;
        previewDot.type = Image.Type.Simple;
        UITheme.AddAimDotOutline(previewDot);
        UITheme.Place(previewDot.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(5f, 5f));
        for (int i = 0; i < previewTicks.Length; i++)
        {
            previewTicks[i] = UITheme.NewImage("Tick", plate.transform, Color.white, 0f);
            UITheme.AddCombatOutline(previewTicks[i]);
        }

        Section(page, "CROSSHAIR");
        crosshairSizeSlider = SliderSetting(page, "SIZE", null, GameSettings.MinCrosshairSize, GameSettings.MaxCrosshairSize, false, GameSettings.CrosshairSize, Percent, v => GameSettings.CrosshairSize = Mathf.Round(v * 20f) / 20f);
        crosshairColourButton = SelectorSetting(page, "COLOUR", null, () =>
        {
            GameSettings.CrosshairColourIndex = (GameSettings.CrosshairColourIndex + 1) % GameSettings.CrosshairColours.Length;
            Changed();
        }, true);
        crosshairSwatch = UITheme.NewImage("Swatch", crosshairColourButton.transform, Color.white, 4f);
        UITheme.Place(crosshairSwatch.rectTransform, new Vector2(1f, 0.5f), new Vector2(-48f, 0f), new Vector2(18f, 18f));
        crosshairDotButton = SwitchSetting(page, "CENTRE DOT", null, GameSettings.CrosshairDot, v => GameSettings.CrosshairDot = v);
        crosshairTicksButton = SwitchSetting(page, "SPREAD TICKS", "Marks round the dot", GameSettings.CrosshairTicks, v => GameSettings.CrosshairTicks = v);
        crosshairDynamicButton = SwitchSetting(page, "DYNAMIC SPREAD", "The marks open up as your shots spread", GameSettings.CrosshairDynamic, v => GameSettings.CrosshairDynamic = v);
        crosshairGapSlider = SliderSetting(page, "GAP", null, 0f, GameSettings.MaxCrosshairGap, true, GameSettings.CrosshairGap, Whole, v => GameSettings.CrosshairGap = v);
        crosshairThicknessSlider = SliderSetting(page, "THICKNESS", null, GameSettings.MinCrosshairThickness, GameSettings.MaxCrosshairThickness, true, GameSettings.CrosshairThickness, Whole, v => GameSettings.CrosshairThickness = Mathf.RoundToInt(v));
        crosshairOutlineButton = SwitchSetting(page, "OUTLINE", "A dark edge so it reads on bright walls", GameSettings.CrosshairOutline, v => GameSettings.CrosshairOutline = v);

    }

    private void BuildHudTab(RectTransform page)
    {
        Section(page, "HUD PREVIEW");
        Image hudPlate = UITheme.NewImage("HUD Preview", page, UITheme.Surface, UITheme.ControlRadius);
        UITheme.Size(hudPlate, 150f);
        hudSample = UITheme.NewRect("Sample", hudPlate.transform);
        UITheme.Place(hudSample, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(390f, 82f));
        hudSampleHealth = UITheme.NewImage("Health", hudSample, UITheme.Panel, UITheme.ControlRadius);
        UITheme.Place(hudSampleHealth.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(184f, 72f));
        UITheme.TextBand(hudSampleHealth.transform, "Health Label", "HEALTH   72 / 100", UITheme.MenuLabelSize, UITheme.TextColor, 12f, 12f, 8f, 26f);
        Image health = UITheme.NewImage("Health Bar", hudSampleHealth.transform, UITheme.Track, 3f);
        UITheme.Row(health.rectTransform, 44f, 8f);
        health.rectTransform.offsetMin = new Vector2(12f, health.rectTransform.offsetMin.y);
        health.rectTransform.offsetMax = new Vector2(-12f, health.rectTransform.offsetMax.y);
        Image hp = UITheme.NewImage("HP", health.transform, UITheme.Success, 3f);
        UITheme.Stretch(hp.rectTransform);
        hp.rectTransform.anchorMax = new Vector2(0.72f, 1f);
        hudSampleWeapon = UITheme.NewImage("Weapon", hudSample, UITheme.Panel, UITheme.ControlRadius);
        UITheme.Place(hudSampleWeapon.rectTransform, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(184f, 72f));
        UITheme.TextBand(hudSampleWeapon.transform, "Weapon Label", "PISTOL", UITheme.MenuLabelSize, UITheme.TextColor, 12f, 12f, 8f, 26f);
        UITheme.TextBand(hudSampleWeapon.transform, "Energy", "ENERGY  80%", UITheme.MenuHeadingSize, UITheme.AccentText, 12f, 12f, 32f, 32f);
        hudScaleSlider = SliderSetting(page, "HUD SIZE", "The health and weapon panels", GameSettings.MinHudScale, GameSettings.MaxHudScale, false, GameSettings.HudScale, Percent, v => GameSettings.HudScale = Mathf.Round(v * 20f) / 20f);
        hudOpacitySlider = SliderSetting(page, "PANEL OPACITY", null, GameSettings.MinHudOpacity, GameSettings.MaxHudOpacity, false, GameSettings.HudOpacity, Percent, v => GameSettings.HudOpacity = Mathf.Round(v * 20f) / 20f);
        hudAnimationsButton = SwitchSetting(page, "HUD ANIMATIONS", "Pops and pulses on the readouts and the cap shot stamp", GameSettings.HudAnimations, v => GameSettings.HudAnimations = v);
        killFeedButton = SwitchSetting(page, "KILL FEED", null, GameSettings.ShowKillFeed, v => GameSettings.ShowKillFeed = v);
        minimapButton = SwitchSetting(page, "MINIMAP", "You, teammates, dropped caps and enemies who just fired", GameSettings.ShowMinimap, v => GameSettings.ShowMinimap = v);
    }

    // Cloud save: the status, then the account form (a guest) or Sign out (an account)
    private void BuildAccountTab(RectTransform page)
    {
        Section(page, "CLOUD SAVE");
        accountStatus = UITheme.NewLabel(page, "", UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.UpperLeft, 84f);
        accountStatus.horizontalOverflow = HorizontalWrapMode.Wrap;
        accountSync = UITheme.NewLabel(page, "", UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft, 24f);

        RectTransform form = UITheme.NewRect("Account Form", page);
        accountForm = form.gameObject;
        UITheme.Stack(accountForm, UITheme.Space2);
        Section(form, "ACCOUNT");
        if (GoogleSignIn.Supported)
        {
            UITheme.NewButton(form, "SIGN IN WITH GOOGLE", UITheme.ButtonStyle.Primary, GoogleAction, UITheme.MenuBodySize, 52f);
            UITheme.NewLabel(form, "OR USE A USERNAME AND PASSWORD", UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft, 28f);
        }
        accountName = AccountField(form, "USERNAME", false);
        accountPassword = AccountField(form, "PASSWORD", true);
        Text rules = UITheme.NewLabel(form, $"Usernames: {AccountRules.MinName} to {AccountRules.MaxName} letters, numbers or . - @ _. Passwords: {AccountRules.MinPassword} to {AccountRules.MaxPassword} characters with an upper and lower case letter, a number and a symbol.",
            UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.UpperLeft, 44f);
        rules.horizontalOverflow = HorizontalWrapMode.Wrap;
        UITheme.NewButton(form, "CREATE ACCOUNT", GoogleSignIn.Supported ? UITheme.ButtonStyle.Secondary : UITheme.ButtonStyle.Primary, () => AccountAction(true), UITheme.MenuBodySize, 52f);
        UITheme.NewButton(form, "SIGN IN", UITheme.ButtonStyle.Secondary, () => AccountAction(false), UITheme.MenuBodySize, 52f);

        signOutButton = UITheme.NewButton(page, "SIGN OUT", UITheme.ButtonStyle.Ghost, ConfirmSignOut, UITheme.MenuBodySize, 52f);
        accountMessage = UITheme.NewLabel(page, "", UITheme.MenuLabelSize, UITheme.DangerText, TextAnchor.UpperLeft, 48f);
        accountMessage.horizontalOverflow = HorizontalWrapMode.Wrap;

        Section(page, "PRIVACY");
        telemetryButton = SwitchSetting(page, "SHARE USAGE DATA", "Anonymous error, connection and frame rate reports", Telemetry.Enabled, v => Telemetry.Enabled = v);
        RefreshAccount();
    }

    private static InputField AccountField(RectTransform parent, string placeholder, bool password)
    {
        Image field = UITheme.NewImage(placeholder, parent, UITheme.Field, 8f);
        field.raycastTarget = true;
        UITheme.Size(field, 52f);
        InputField input = field.gameObject.AddComponent<InputField>();
        input.targetGraphic = field;
        input.textComponent = UITheme.NewText("Text", field.transform, UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        input.placeholder = UITheme.NewText("Placeholder", field.transform, UITheme.MenuHeadingSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        input.lineType = InputField.LineType.SingleLine;
        if (password)
        {
            input.contentType = InputField.ContentType.Password;
            input.characterLimit = AccountRules.MaxPassword;
        }
        else
        {
            input.characterLimit = AccountRules.MaxName;
            input.onValidateInput += (current, at, c) => AccountRules.AllowedInName(c) ? c : '\0';
        }
        UITheme.StyleInput(input, placeholder);
        return input;
    }

    private void AccountAction(bool create)
    {
        if (CloudProfile.Busy) return;
        accountMessage.color = UITheme.MutedText;
        accountMessage.text = create ? "Creating your account..." : "Signing in...";
        void Done(string problem)
        {
            if (accountMessage == null) return;
            accountMessage.color = problem == null ? UITheme.Success : UITheme.DangerText;
            accountMessage.text = problem ?? (create ? "Account created. Sign in with it on your other devices." : "Signed in. Your progress is syncing.");
            if (problem == null) accountPassword.text = "";
            RefreshAccount();
        }
        if (create) CloudProfile.CreateAccount(accountName.text, accountPassword.text, Done);
        else CloudProfile.SignIn(accountName.text, accountPassword.text, Done);
    }

    private void GoogleAction()
    {
        // Pressed again while the browser is still open (Windows): give up on that sign-in
        if (GoogleSignIn.Waiting && GoogleSignIn.InBrowser)
        {
            GoogleSignIn.Cancel();
            return;
        }
        if (CloudProfile.Busy) return;
        accountMessage.color = UITheme.MutedText;
        accountMessage.text = GoogleSignIn.InBrowser
            ? "Finish signing in in your browser. Press SIGN IN WITH GOOGLE again to cancel."
            : "Finish signing in with Google...";
        CloudProfile.SignInWithGoogle(problem =>
        {
            if (accountMessage == null) return;
            accountMessage.color = problem == null ? UITheme.Success : UITheme.DangerText;
            accountMessage.text = problem ?? "Signed in with Google. Your progress is syncing.";
            RefreshAccount();
        });
    }

    private void ConfirmSignOut()
    {
        if (MenuDialog.IsOpen || CloudProfile.Busy) return;
        resetDialog = MenuDialog.Open("SIGN OUT?", "Your progress stays in your account. This device starts a new guest profile.", "SIGN OUT", UITheme.ButtonStyle.Danger, () =>
        {
            resetDialog = null;
            accountMessage.color = UITheme.MutedText;
            accountMessage.text = "Saving and signing out...";
            CloudProfile.SignOut(problem =>
            {
                if (accountMessage == null) return;
                accountMessage.color = problem == null ? UITheme.Success : UITheme.DangerText;
                accountMessage.text = problem ?? "Signed out.";
                RefreshAccount();
            });
        }, "CANCEL", () => resetDialog = null);
    }

    private void OnCloudChanged()
    {
        if (panel == null) return;
        RefreshAccount();
        // Settings from another device: the controls show them
        if (panel.activeSelf)
        {
            Resync();
            RefreshBindings();
        }
    }

    private void RefreshAccount()
    {
        if (accountStatus == null) return;
        CloudProfile.State state = CloudProfile.Status;
        accountStatus.text = state == CloudProfile.State.Account
            ? $"Signed in as {CloudProfile.AccountName}. Your level, caps, stats and settings sync across your devices."
            : state == CloudProfile.State.Guest
            ? "Playing as a guest. Progress is saved for this device only until you create an account. Already have one? Sign in to bring this device's progress into it."
            : state == CloudProfile.State.Starting ? "Connecting to cloud save..."
            : "Cloud save isn't available right now. Progress is saved on this device and syncs when you're back online.";
        accountSync.text = CloudProfile.SignedIn ? CloudProfile.SyncNote : "";
        accountForm.SetActive(state == CloudProfile.State.Guest);
        signOutButton.gameObject.SetActive(state == CloudProfile.State.Account);
    }

    private void OnDestroy()
    {
        CloudProfile.Changed -= OnCloudChanged;
    }

    // Opens the panel on the ACCOUNT tab (the main menu's nudge for guests)
    public void OpenAccount()
    {
        Open();
        if (panel == null) return;
        ShowTab(AccountTab);
        MenuNavigation.Focus(FirstOnTab());
    }

    private Button touchAssist, touchHoldAim, touchAutoAim, touchAutoFire, touchAutoReload, touchLeftFire, touchGyro, touchContext;
    private Slider touchHip, touchAds, touchSprint, touchGyroScale, touchHaptics;
    private static readonly Func<float, string> HapticLevel = v => v <= 0f ? "OFF" : Percent(Mathf.Max(.01f, v));
    private Button touchProfileButton, touchRun, touchLock, touchHop, touchSwipe, touchAdaptive, touchRecoil;
    private Slider touchScope, phoneHud, tabletHud;
    private int draggingTouch = -1;
    private Vector2 dragOffset;
    private bool touchLimited;

    private Vector2 LimitOffset(string id, Vector2 from, Vector2 to)
    {
        // Offsets stay in saved layout units. Screen fitting is a display transform only.
        float fraction = TouchControls.LayoutFraction(GameSettings.TouchSize);
        touchLimited = !TouchControls.LayoutFits(GameSettings.TouchSize, fraction, id, to);
        if (!touchLimited) return to;
        // Approach contact from the last valid point for both dragging and slider edits.
        for (int i = 0; i < 7; i++)
        {
            Vector2 mid = (from + to) * .5f;
            if (TouchControls.LayoutFits(GameSettings.TouchSize, fraction, id, mid)) from = mid;
            else to = mid;
        }
        return from;
    }

    private void MoveTouchControl(float value, bool horizontal)
    {
        string id = GameSettings.TouchLayoutControls[touchControlIndex];
        Vector2 current = GameSettings.TouchOffset(id);
        Vector2 next = horizontal ? new Vector2(value, current.y) : new Vector2(current.x, value);
        GameSettings.SetTouchOffset(id, LimitOffset(id, current, next));
        RefreshTouchEditor();
    }

    private void EnableTouchDrag(Image control, int index)
    {
        control.raycastTarget = true;
        EventTrigger trigger = control.gameObject.AddComponent<EventTrigger>();
        void Bind(EventTriggerType type, UnityAction<BaseEventData> callback)
        {
            var entry = new EventTrigger.Entry { eventID = type };
            entry.callback.AddListener(callback);
            trigger.triggers.Add(entry);
        }
        Bind(EventTriggerType.PointerClick, _ =>
        {
            touchControlIndex = index;
            RefreshTouchEditor();
        });
        Bind(EventTriggerType.BeginDrag, _ =>
        {
            draggingTouch = touchControlIndex = index;
            dragOffset = GameSettings.TouchOffset(GameSettings.TouchLayoutControls[index]);
        });
        Bind(EventTriggerType.Drag, data =>
        {
            if (draggingTouch != index) return;
            Rect rect = touchPreview.rect;
            float density = HudRules.TouchDensity(rect.width, rect.height);
            if (GameSettings.TouchLayoutControls[index] == "STICK") density = Mathf.Max(.7f, density * GameSettings.TouchSize);
            string id = GameSettings.TouchLayoutControls[index];
            float fit = TouchControls.LayoutFraction(GameSettings.TouchSize, id, dragOffset);
            float pixels = touchPreview.lossyScale.x * rect.height / 1080f * density * Mathf.Max(.1f, fit);
            Vector2 next = dragOffset + ((PointerEventData)data).delta / Mathf.Max(.001f, pixels);
            next = Vector2.Min(Vector2.one * 100f, Vector2.Max(Vector2.one * -100f, next));
            dragOffset = LimitOffset(id, dragOffset, next);
            RefreshTouchPreview();
        });
        Bind(EventTriggerType.EndDrag, _ =>
        {
            if (draggingTouch != index) return;
            draggingTouch = -1;
            GameSettings.SetTouchOffset(GameSettings.TouchLayoutControls[index], dragOffset);
            RefreshTouchEditor();
            Changed();
        });
    }

    private void BuildTouchTab(RectTransform page)
    {
        Text hint = UITheme.NewLabel(page, "Drag controls to position them. Tap the weapon name to cycle or ammo to reload.", UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleLeft, 40f);
        hint.horizontalOverflow = HorizontalWrapMode.Wrap;
        touchProfileButton = SelectorSetting(page, "APPLY PROFILE", "Casual enables auto-fire. Profiles keep custom positions.", () =>
        {
            OptionPicker.Open(touchProfileButton, GameSettings.TouchProfiles, GameSettings.TouchProfile, index =>
            {
                draggingTouch = -1;
                GameSettings.ApplyTouchProfile(index);
                Resync();
                Changed();
            });
        }, false);
        UITheme.NewButton(page, "RESET TO TWO THUMBS", UITheme.ButtonStyle.Secondary, () =>
        {
            draggingTouch = -1;
            GameSettings.ApplyTwoThumbPreset();
            Resync();
            Changed();
        }, UITheme.MenuBodySize, 48f);
        Text mapHint = UITheme.NewLabel(page, "Double-tap the minimap to resize it. Hold a location to ping in team modes or Outbreak.",
            UITheme.MenuBodySize, UITheme.MutedText, TextAnchor.MiddleLeft, 64f);
        mapHint.horizontalOverflow = HorizontalWrapMode.Wrap;
        Section(page, "TOUCH LAYOUT PREVIEW");
        Image preview = UITheme.NewImage("Touch Layout", page, UITheme.Backdrop, UITheme.ControlRadius);
        UITheme.Size(preview, 244f);
        touchPreview = UITheme.NewRect("Screen", preview.transform);
        UITheme.Place(touchPreview, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(384f, 216f));
        Image screen = UITheme.NewImage("Screen Surface", touchPreview, UITheme.Surface, UITheme.ControlRadius);
        UITheme.Stretch(screen.rectTransform);
        foreach (string id in GameSettings.TouchLayoutControls)
        {
            Image control = UITheme.NewImage(id, touchPreview, UITheme.Accent, 20f);
            Text label = UITheme.NewText("Label", control.transform, 9, UITheme.AccentInk, TextAnchor.MiddleCenter);
            label.text = id;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 6;
            label.resizeTextMaxSize = 9;
            label.raycastTarget = false;
            EnableTouchDrag(control, touchPreviewControls.Count);
            touchPreviewControls.Add(control);
        }
        Section(page, "TOUCH AIM");
        touchAssist = SelectorSetting(page, "AIM ASSIST", "Light slows aim. Standard and Strong also follow motion.", () =>
        {
            OptionPicker.Open(touchAssist, GameSettings.TouchAssistNames, GameSettings.TouchAssist, i =>
            {
                GameSettings.TouchAssist = i;
                UITheme.SetLabel(touchAssist, GameSettings.TouchAssistNames[i]);
                Changed();
            });
        }, false);
        touchHip = SliderSetting(page, "HIP SENSITIVITY", null, 0.4f, 2f, false, GameSettings.TouchHip, Percent, v => GameSettings.TouchHip = v);
        touchAds = SliderSetting(page, "ADS SENSITIVITY", null, 0.3f, 1.6f, false, GameSettings.TouchAds, Percent, v => GameSettings.TouchAds = v);
        touchSprint = SliderSetting(page, "SPRINT THRESHOLD", null, 0.75f, 1.6f, false, GameSettings.TouchSprint, Percent, v => GameSettings.TouchSprint = v);
        touchGyroScale = SliderSetting(page, "GYRO SENSITIVITY", null, 0.1f, 2f, false, GameSettings.TouchGyroScale, Percent, v => GameSettings.TouchGyroScale = v);
        touchScope = SliderSetting(page, "SCOPE PRECISION", "Multiplier on top of ADS sensitivity", .3f, 1.5f, false, GameSettings.TouchScope, Percent, v => GameSettings.TouchScope = v);
        touchAdaptive = SwitchSetting(page, "ADAPTIVE TURNING", "Fine control on slow drags and faster turns on flicks.", GameSettings.TouchAdaptive, v => GameSettings.TouchAdaptive = v);
        touchRecoil = SwitchSetting(page, "RECOIL ASSIST", "Lightly soften weapon kick on touch.", GameSettings.TouchRecoil, v => GameSettings.TouchRecoil = v);
        Section(page, "TOUCH MOVEMENT");
        touchRun = SwitchSetting(page, "AUTO-SPRINT", "Run on a strong forward push. Otherwise push past the rim.", GameSettings.TouchRun, v => GameSettings.TouchRun = v);
        touchLock = SwitchSetting(page, "SPRINT LOCK", "Drag well beyond the rim and release. Touch the stick to stop.", GameSettings.TouchLock, v => GameSettings.TouchLock = v);
        touchHop = SwitchSetting(page, "LOW OBSTACLE JUMP", "Jump over low cover while sprinting forward.", GameSettings.TouchHop, v => GameSettings.TouchHop = v);
        touchSwipe = SwitchSetting(page, "MOVEMENT SWIPES", "Swipe up on SLIDE to jump. Swipe midair on JUMP to dash.", GameSettings.TouchSwipe, v => GameSettings.TouchSwipe = v);
        Section(page, "TOUCH ACTIONS");
        touchHoldAim = SwitchSetting(page, "HOLD TO AIM", null, GameSettings.TouchHoldAim, v => GameSettings.TouchHoldAim = v);
        touchAutoAim = SwitchSetting(page, "AIM WHILE FIRING", null, GameSettings.TouchAutoAim, v => GameSettings.TouchAutoAim = v);
        touchAutoFire = SwitchSetting(page, "FIRE ON TARGET", "Shoot when aligned with a visible enemy body", GameSettings.TouchAutoFire, v => GameSettings.TouchAutoFire = v);
        touchAutoReload = SwitchSetting(page, "RELOAD WHEN EMPTY", null, GameSettings.TouchAutoReload, v => GameSettings.TouchAutoReload = v);
        touchLeftFire = SwitchSetting(page, "LEFT FIRE BUTTON", null, GameSettings.TouchLeftFire, v => GameSettings.TouchLeftFire = v);
        touchGyro = SwitchSetting(page, "GYRO AIM", "Requires a supported motion sensor", GameSettings.TouchGyro, v => GameSettings.TouchGyro = v);
        touchContext = SwitchSetting(page, "CONTEXT BUTTONS", "Show reload when low and grab within reach", GameSettings.TouchContext, v => GameSettings.TouchContext = v);
        touchHaptics = SliderSetting(page, "HAPTIC STRENGTH", "On supported devices and browsers. Slide left to turn off.",
            0f, 1f, false, GameSettings.TouchHaptics, HapticLevel, v => GameSettings.TouchHaptics = v);
        Section(page, "TOUCH HUD");
        phoneHud = SliderSetting(page, "PHONE HUD", "Scales readouts and markers independently of buttons", .8f, 1.2f, false, GameSettings.PhoneHud, Percent, v => GameSettings.PhoneHud = v);
        tabletHud = SliderSetting(page, "TABLET HUD", "Scales readouts and markers independently of buttons", .8f, 1.2f, false, GameSettings.TabletHud, Percent, v => GameSettings.TabletHud = v);
        Section(page, "TOUCH CONTROLS");
        touchSizeSlider = SliderSetting(page, "BUTTON SIZE", null, GameSettings.MinTouchSize, GameSettings.MaxTouchSize, false, GameSettings.TouchSize, Percent, v =>
            {
                touchLimited = !TouchControls.LayoutFits(v, TouchControls.LayoutFraction(GameSettings.TouchSize));
                if (!touchLimited) GameSettings.TouchSize = v;
                else UITheme.SetSlider(touchSizeSlider, GameSettings.TouchSize, Percent);
            });
            touchOpacitySlider = SliderSetting(page, "CONTROL OPACITY", null, 0.4f, 1f, false, GameSettings.TouchOpacity, Percent, v => GameSettings.TouchOpacity = v);
            touchControlSelector = SelectorSetting(page, "ADJUST CONTROL", null, () =>
            {
                OptionPicker.Open(touchControlSelector, GameSettings.TouchLayoutControls, touchControlIndex, index =>
                {
                    touchControlIndex = index;
                    RefreshTouchEditor();
                });
            }, false);
            touchHorizontal = SliderSetting(page, "HORIZONTAL OFFSET", null, -100f, 100f, true, 0f, Whole, v => MoveTouchControl(v, true));
            touchVertical = SliderSetting(page, "VERTICAL OFFSET", null, -100f, 100f, true, 0f, Whole, v => MoveTouchControl(v, false));
            UITheme.NewButton(page, "RESET CONTROL POSITIONS", UITheme.ButtonStyle.Secondary, () =>
            {
                foreach (string control in GameSettings.TouchLayoutControls) GameSettings.SetTouchOffset(control, Vector2.zero);
                RefreshTouchEditor();
            }, UITheme.MenuBodySize, 48f);
            RefreshTouchEditor();
    }

    // Every binding: keyboard and mouse, then the controller
    private void BuildControlsTab(RectTransform page)
    {
        Text hint = UITheme.NewLabel(page, "SELECT A ROW, THEN PRESS THE NEW KEY OR BUTTON", UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft, 28f);
        UITheme.SetFont(hint, UITheme.FontRole.Data);
        UITheme.NewLabel(page, "SHARED marks duplicate bindings; some actions intentionally share a control.", UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft, 30f);

        Section(page, "KEYBOARD & MOUSE");
        int[] moveParts = GameInput.MovePartIndices();
        string[] moveNames = { "MOVE FORWARD", "MOVE BACK", "MOVE LEFT", "MOVE RIGHT" };
        for (int i = 0; i < moveParts.Length && i < moveNames.Length; i++) AddBindingRow(page, moveNames[i], GameInput.Move, moveParts[i], false);
        foreach (KeyValuePair<string, InputAction> entry in GameInput.Rebindable)
            AddBindingRow(page, entry.Key, entry.Value, GameInput.KeyboardBindingIndex(entry.Value), false);

        AddBindingRow(page, "SPRINT (SECONDARY)", GameInput.Sprint, GameInput.Sprint.bindings.Count - 1, false);
        int crouchExtra = GameInput.Crouch.bindings.Count - 1;
        AddBindingRow(page, Browser.IsBrowser ? "CROUCH (DESKTOP CTRL)" : "CROUCH / SLIDE (SECONDARY)", GameInput.Crouch, crouchExtra, false);
        AddBindingRow(page, "PING (SECONDARY)", GameInput.Ping, GameInput.Ping.bindings.Count - 1, false);

        Section(page, "CONTROLLER");
        foreach (KeyValuePair<string, InputAction> entry in GameInput.GamepadRebindable)
            AddBindingRow(page, entry.Key, entry.Value, GameInput.GamepadBindingIndex(entry.Value), true);
    }

    #endregion

    // A row for one binding: its name, and the key or button on a button that rebinds it. None if the
    // action has no binding of that kind.
    private void AddBindingRow(RectTransform parent, string name, InputAction action, int bindingIndex, bool gamepad)
    {
        if (bindingIndex < 0) return;

        BindingRow row = new BindingRow { name = name, action = action, bindingIndex = bindingIndex, gamepad = gamepad };
        RectTransform slot = UITheme.NewSettingRow(parent, name, null, 52f, 348f);
        Button button = UITheme.NewButton(slot, "", UITheme.ButtonStyle.Secondary, () => Rebind(row), UITheme.MenuLabelSize, 40f);
        RectTransform rebind = (RectTransform)button.transform;
        UITheme.Stretch(rebind);
        rebind.offsetMax = new Vector2(-BindingResetWidth - UITheme.Space2, 0f);
        row.button = button;
        row.key = button.transform.Find("Text").GetComponent<Text>();
        UITheme.SetFont(row.key, UITheme.FontRole.Data);
        row.reset = UITheme.NewButton(slot, "RESET", UITheme.ButtonStyle.Ghost, () => ResetBinding(row), UITheme.MenuCaptionSize, 40f);
        RectTransform reset = (RectTransform)row.reset.transform;
        reset.anchorMin = new Vector2(1f, 0f);
        reset.anchorMax = Vector2.one;
        reset.pivot = new Vector2(1f, 0.5f);
        reset.offsetMin = new Vector2(-BindingResetWidth, 0f);
        reset.offsetMax = Vector2.zero;
        bindingRows.Add(row);
    }

    private const float BindingResetWidth = 70f;

    // One binding back to its default; the others keep their changes (RESET TAB TO DEFAULTS does all)
    private void ResetBinding(BindingRow row)
    {
        if (GameInput.IsRebinding || MenuDialog.IsOpen) return;
        row.action.RemoveBindingOverride(row.bindingIndex);
        GameInput.SaveBindings();
        RefreshBindings();
        // Its reset button has just gone
        MenuNavigation.Focus(row.button);
        NoteSaved("RESET  /  " + row.name);
    }

    // The footer's note, in the saved colour, for a moment
    private void NoteSaved(string text)
    {
        if (savedNote == null) return;
        savedNote.text = text;
        savedNote.color = UITheme.Success;
        savedUntil = Time.unscaledTime + 2.5f;
    }

    private void Rebind(BindingRow row)
    {
        if (GameInput.IsRebinding) return;

        if (row.gamepad)
        {
            // Waits for the button that pressed the row (A) to be let go, so it isn't taken as the new one
            StartCoroutine(RebindGamepad(row));
            return;
        }
        // A keyboard binding pressed with a controller's A would wait for a key with no way to cancel
        // from the controller
        if (MenuNavigation.UsingGamepad) return;

        row.key.text = "PRESS A KEY  (ESC CANCELS)";
        row.key.color = UITheme.TextColor;
        GameInput.StartRebind(row.action, row.bindingIndex, path => ChooseBinding(row, path));
    }

    private System.Collections.IEnumerator RebindGamepad(BindingRow row)
    {
        GameInput.IsRebinding = true;
        row.key.text = "PRESS A BUTTON  (START CANCELS)";
        row.key.color = UITheme.TextColor;
        for (float wait = 0f; wait < 2f; wait += Time.unscaledDeltaTime)
        {
            Gamepad pad = Gamepad.current;
            if (pad == null || !pad.buttonSouth.isPressed) break;
            yield return null;
        }
        GameInput.StartGamepadRebind(row.action, row.bindingIndex, path => ChooseBinding(row, path));
    }

    private void ChooseBinding(BindingRow row, string path)
    {
        if (this == null) return;
        RefreshBindings();
        if (string.IsNullOrEmpty(path)) return;
        string previous = BindingPath(row);
        var conflicts = new List<BindingRow>();
        foreach (BindingRow other in bindingRows)
        {
            if (other == row || other.gamepad != row.gamepad) continue;
            if (other.action == GameInput.AirDash && GameInput.DashFollowsJump(other.bindingIndex)) continue;
            if (row.action == GameInput.AirDash && other.action == GameInput.Jump ||
                row.action == GameInput.Jump && other.action == GameInput.AirDash) continue;
            string otherPath = BindingPath(other);
            // The empty WebGL slot still represents desktop Ctrl when synced.
            if (Browser.IsBrowser && other.action == GameInput.Crouch && !other.gamepad &&
                other.bindingIndex != GameInput.KeyboardBindingIndex(other.action) &&
                other.action.bindings[other.bindingIndex].overridePath == null)
                otherPath = "<Keyboard>/leftCtrl";
            if (string.Equals(path, otherPath, StringComparison.OrdinalIgnoreCase)) conflicts.Add(other);
        }

        // Include aliases outside the primary rows (Enter, arrows,
        // the slide shortcut). A swap only changes the specific conflicting slot.
        foreach (InputAction action in GameInput.Map.actions)
        {
            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding binding = action.bindings[i];
                if (action == GameInput.PauseMenu || binding.isComposite || !string.Equals(binding.effectivePath, path, StringComparison.OrdinalIgnoreCase)) continue;
                if (bindingRows.Exists(r => r.action == action && r.bindingIndex == i)) continue;
                conflicts.Add(new BindingRow { action = action, bindingIndex = i, name = action.name.ToUpperInvariant() + " (EXTRA)" });
            }
        }

        void Commit(string displaced)
        {
            var slots = conflicts.ConvertAll(other => (other.action, other.bindingIndex)).ToArray();
            bool saved = GameInput.ApplyChoice(row.action, row.bindingIndex, path, slots, displaced);
            if (saved) GameInput.SaveBindings();
            if (this == null) return;
            RefreshBindings();
            if (saved) NoteSaved("BINDING SAVED  /  " + row.name);
        }

        if (conflicts.Count == 0)
        {
            Commit(null);
            return;
        }

        string names = string.Join(", ", conflicts.ConvertAll(c => c.name));
        string control = InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
        GameInput.ConflictPending = true;
        MenuDialog dialog = MenuDialog.Open("CONTROL IN USE",
            $"{control} is assigned to {names}. Use it for {row.name}?", "KEEP BOTH",
            UITheme.ButtonStyle.Secondary, () => Commit(null));
        dialog.BeforeClose = () => GameInput.ConflictPending = false;
        if (!string.IsNullOrEmpty(previous) && !string.Equals(previous, path, StringComparison.OrdinalIgnoreCase))
            UITheme.NewButton(dialog.Content, "SWAP", UITheme.ButtonStyle.Secondary, () =>
            {
                dialog.Close();
                Commit(previous);
            }, UITheme.MenuBodySize, 52f);
        UITheme.NewButton(dialog.Content, "REPLACE", UITheme.ButtonStyle.Secondary, () =>
        {
            dialog.Close();
            Commit("");
        }, UITheme.MenuBodySize, 52f);
        MenuNavigation.Focus(dialog.Cancel);
    }

    private static string BindingPath(BindingRow row)
    {
        if (row.action != GameInput.AirDash || !GameInput.DashFollowsJump(row.bindingIndex))
            return row.action.bindings[row.bindingIndex].effectivePath;
        int jump = row.gamepad ? GameInput.GamepadBindingIndex(GameInput.Jump) : GameInput.KeyboardBindingIndex(GameInput.Jump);
        return jump < 0 ? null : GameInput.Jump.bindings[jump].effectivePath;
    }

    private void RefreshBindings()
    {
        foreach (BindingRow row in bindingRows)
        {
            string path = BindingPath(row);
            bool conflict = false;
            if (!string.IsNullOrEmpty(path))
                foreach (BindingRow other in bindingRows)
                {
                    if (other == row || other.gamepad != row.gamepad) continue;
                    // Jump and air dash intentionally share one control in disjoint states.
                    if ((row.action == GameInput.Jump && other.action == GameInput.AirDash) ||
                        (row.action == GameInput.AirDash && other.action == GameInput.Jump)) continue;
                    if (string.Equals(path, BindingPath(other), StringComparison.OrdinalIgnoreCase))
                    { conflict = true; break; }
                }
            bool linked = row.action == GameInput.AirDash && GameInput.DashFollowsJump(row.bindingIndex);
            row.key.text = string.IsNullOrEmpty(path) ? "UNBOUND" : GameInput.BindingText(row.action, row.bindingIndex) +
                (conflict ? "  /  SHARED" : linked ? "  /  JUMP" : "");
            row.key.color = conflict ? UITheme.Warning : UITheme.AccentText;
            bool changed = row.action.bindings[row.bindingIndex].overridePath != null;
            if (row.reset != null && row.reset.gameObject.activeSelf != changed) row.reset.gameObject.SetActive(changed);
        }
    }

    #region Values

    // After any change: the captions and selectors, and the footer's note
    private void Changed()
    {
        RefreshLabels();
        if (savedNote == null) return;
        savedNote.text = touchLimited ? "KEEP CONTROLS APART" : "CHANGES SAVED";
        touchLimited = false;
        savedNote.color = UITheme.Success;
        savedUntil = Time.unscaledTime + 2f;
    }

    // Every control back in line with the saved settings (opening, resetting)
    private void Resync()
    {
        UITheme.SetSlider(sensSlider, GameSettings.Sensitivity, Whole);
        UITheme.SetSlider(stickSlider, GameSettings.StickSensitivity, Times);
        UITheme.SetSlider(adsSlider, GameSettings.AdsSensitivity, Times);
        UITheme.SetSlider(scopeSlider, GameSettings.ScopeFov, Whole);
        UITheme.SetSlider(fovSlider, GameSettings.Fov, Whole);
        UITheme.SetSlider(volumeSlider, GameSettings.Volume, Percent);
        UITheme.SetSlider(effectsSlider, GameSettings.EffectsVolume, Percent);
        UITheme.SetSlider(musicSlider, GameSettings.MusicVolume, Percent);
        UITheme.SetSlider(crosshairSizeSlider, GameSettings.CrosshairSize, Percent);
        UITheme.SetSwitchState(invertButton, GameSettings.InvertY);
        UITheme.SetSwitchState(shakeButton, GameSettings.ScreenShake);
        UITheme.SetSwitchState(vibrationButton, GameSettings.ControllerVibration);
        if (telemetryButton != null) UITheme.SetSwitchState(telemetryButton, Telemetry.Enabled);
        UITheme.SetSwitchState(fpsButton, GameSettings.ShowFps);
        UITheme.SetSlider(toonSlider, GameSettings.ToonStrength, Percent);
        if (browserAdaptiveButton != null) UITheme.SetSwitchState(browserAdaptiveButton, GameSettings.BrowserAdaptive);
#if UNITY_ANDROID && !UNITY_EDITOR
        if (mobileSustainedButton != null) UITheme.SetSwitchState(mobileSustainedButton, GameSettings.MobileSustained);
#endif
        if (browserFxaaButton != null) UITheme.SetSwitchState(browserFxaaButton, GameSettings.BrowserFxaa);
        if (vsyncButton != null) UITheme.SetSwitchState(vsyncButton, GameSettings.VSync);
        UITheme.SetSwitchState(reducedMotionButton, GameSettings.ReducedMotion);
        UITheme.SetSwitchState(crosshairDotButton, GameSettings.CrosshairDot);
        UITheme.SetSwitchState(crosshairTicksButton, GameSettings.CrosshairTicks);
        UITheme.SetSwitchState(crosshairDynamicButton, GameSettings.CrosshairDynamic);
        UITheme.SetSwitchState(crosshairOutlineButton, GameSettings.CrosshairOutline);
        UITheme.SetSwitchState(hudAnimationsButton, GameSettings.HudAnimations);
        UITheme.SetSwitchState(killFeedButton, GameSettings.ShowKillFeed);
        UITheme.SetSwitchState(minimapButton, GameSettings.ShowMinimap);
        UITheme.SetSlider(crosshairGapSlider, GameSettings.CrosshairGap, Whole);
        UITheme.SetSlider(crosshairThicknessSlider, GameSettings.CrosshairThickness, Whole);
        UITheme.SetSlider(hudScaleSlider, GameSettings.HudScale, Percent);
        UITheme.SetSlider(hudOpacitySlider, GameSettings.HudOpacity, Percent);
        if (touchAssist != null)
        {
            UITheme.SetLabel(touchAssist, GameSettings.TouchAssistNames[GameSettings.TouchAssist]);
            UITheme.SetSlider(touchHip, GameSettings.TouchHip, Percent);
            UITheme.SetSlider(touchAds, GameSettings.TouchAds, Percent);
            UITheme.SetSlider(touchHaptics, GameSettings.TouchHaptics, HapticLevel);
            UITheme.SetSlider(touchSprint, GameSettings.TouchSprint, Percent);
            UITheme.SetSlider(touchGyroScale, GameSettings.TouchGyroScale, Percent);
            UITheme.SetSwitchState(touchHoldAim, GameSettings.TouchHoldAim);
            UITheme.SetSwitchState(touchAutoAim, GameSettings.TouchAutoAim);
            UITheme.SetSwitchState(touchAutoFire, GameSettings.TouchAutoFire);
            UITheme.SetSwitchState(touchAutoReload, GameSettings.TouchAutoReload);
            UITheme.SetSwitchState(touchLeftFire, GameSettings.TouchLeftFire);
            UITheme.SetSwitchState(touchGyro, GameSettings.TouchGyro);
            UITheme.SetSwitchState(touchContext, GameSettings.TouchContext);
            UITheme.SetLabel(touchProfileButton, GameSettings.TouchProfiles[GameSettings.TouchProfile]);
            UITheme.SetSlider(phoneHud, GameSettings.PhoneHud, Percent);
            UITheme.SetSlider(tabletHud, GameSettings.TabletHud, Percent);
            UITheme.SetSlider(touchScope, GameSettings.TouchScope, Percent);
            UITheme.SetSwitchState(touchRun, GameSettings.TouchRun);
            UITheme.SetSwitchState(touchLock, GameSettings.TouchLock);
            UITheme.SetSwitchState(touchHop, GameSettings.TouchHop);
            UITheme.SetSwitchState(touchSwipe, GameSettings.TouchSwipe);
            UITheme.SetSwitchState(touchAdaptive, GameSettings.TouchAdaptive);
            UITheme.SetSwitchState(touchRecoil, GameSettings.TouchRecoil);
        }
        if (touchSizeSlider != null) UITheme.SetSlider(touchSizeSlider, GameSettings.TouchSize, Percent);
        if (touchOpacitySlider != null) UITheme.SetSlider(touchOpacitySlider, GameSettings.TouchOpacity, Percent);
        RefreshTouchEditor();
        RefreshLabels();
    }

    private void RefreshTouchEditor()
    {
        if (touchControlSelector == null) return;
        string control = GameSettings.TouchLayoutControls[touchControlIndex];
        Vector2 offset = GameSettings.TouchOffset(control);
        UITheme.SetLabel(touchControlSelector, control);
        UITheme.SetSlider(touchHorizontal, offset.x, Whole);
        UITheme.SetSlider(touchVertical, offset.y, Whole);
        RefreshTouchPreview();
    }

    private void RefreshPerformance()
    {
        if (benchmarkSummary != null)
        {
            string summary = FpsCounter.BenchmarkRunning ? "BENCHMARK RUNNING — resume gameplay to measure" : FpsCounter.BenchmarkSummary;
            if (benchmarkSummary.text != summary) benchmarkSummary.text = summary;
        }
        if (benchmarkDurationButton != null) UITheme.SetLabel(benchmarkDurationButton, BenchmarkDurations[benchmarkDurationIndex] + " SEC");
        if (benchmarkGraphLabel != null) benchmarkGraphLabel.text = $"{FpsCounter.LastBenchmarkSeconds}s / worst frame per {FpsCounter.LastBenchmarkSeconds / 30}s / normalized to sample peak";
        float peak = 1f;
        for (int i = 0; i < benchmarkBars.Length; i++) peak = Mathf.Max(peak, FpsCounter.GraphValue(i));
        for (int i = 0; i < benchmarkBars.Length; i++)
        {
            Image bar = benchmarkBars[i];
            if (bar == null) continue;
            float value = FpsCounter.GraphValue(i);
            bar.enabled = value > 0f;
            Vector2 max = new Vector2(-1f, 3f + 82f * value / peak);
            if (bar.rectTransform.offsetMax != max) bar.rectTransform.offsetMax = max;
            bar.color = value > 33.33f ? UITheme.Warning : UITheme.Accent;
        }
        if (browserMsaaButton != null)
        {
            int requested = GameSettings.BrowserMsaa;
            int applied = BrowserGraphics.AppliedMsaa;
            string label = GameSettings.MsaaName(requested);
            if (BrowserGraphics.MsaaChecked && applied != requested)
                label += " → " + GameSettings.MsaaName(applied);
            Text caption = browserMsaaButton.GetComponentInChildren<Text>();
            if (caption != null && caption.text != label) UITheme.SetLabel(browserMsaaButton, label);
        }
        if (browserActualLabel != null)
        {
            string value = BrowserReadout();
            if (browserActualLabel.text != value) browserActualLabel.text = value;
        }
    }

    private void RefreshLabels()
    {
        RefreshPerformance();
        float cmPerTurn = LookRules.CentimetresPer360(Look.DegreesPerCount(GameSettings.Sensitivity), 800f);
        if (sensCaption != null) sensCaption.text = $"{cmPerTurn:0.#} cm per full turn at 800 DPI";
        if (stickCaption != null) stickCaption.text = $"Turns {Mathf.RoundToInt(Look.StickYawSpeed * GameSettings.StickSensitivity)}\u00B0 a second at a full push";
        UITheme.SetLabel(sprintButton, GameSettings.ToggleSprint ? "TOGGLE" : "HOLD");
        UITheme.SetLabel(qualityButton, Browser.IsBrowser
            ? (GameSettings.MatchingBrowserPreset < 0 ? "CUSTOM" : GameSettings.BrowserPresetNames[GameSettings.MatchingBrowserPreset])
            : GameSettings.QualityName.ToUpperInvariant());
        if (browserScaleButton != null) UITheme.SetLabel(browserScaleButton, GameSettings.BrowserScale + "%");
        if (browserTargetButton != null) UITheme.SetLabel(browserTargetButton, GameSettings.BrowserTarget == 0 ? "AUTO" : GameSettings.BrowserTarget + " FPS");
        if (browserPostButton != null) UITheme.SetLabel(browserPostButton, GameSettings.BrowserPostNames[GameSettings.BrowserPostMode]);
        if (browserShadowButton != null) UITheme.SetLabel(browserShadowButton, GameSettings.BrowserShadowNames[GameSettings.BrowserShadows]);
        if (browserCanvasButton != null) UITheme.SetLabel(browserCanvasButton, GameSettings.BrowserCanvasNames[GameSettings.BrowserCanvasMode] + (GameSettings.BrowserCanvasMode != Browser.AppliedCanvasPreference ? " *" : ""));
        if (browserActualLabel != null) browserActualLabel.text = BrowserReadout();
        if (browserParticlesButton != null) UITheme.SetLabel(browserParticlesButton, GameSettings.BrowserParticleNames[GameSettings.BrowserParticles]);
        if (browserLimitButton != null) UITheme.SetLabel(browserLimitButton, GameSettings.BrowserFrameLimit < 0 ? "BROWSER NATIVE" : GameSettings.BrowserFrameLimit + " FPS");
        if (frameRateButton != null) UITheme.SetLabel(frameRateButton, GameSettings.FrameRate + " FPS");
        UITheme.SetLabel(coloursButton, GameSettings.Colourblind ? "COLOUR BLIND" : "STANDARD");
        UITheme.SetLabel(crosshairColourButton, GameSettings.CrosshairColourNames[GameSettings.CrosshairColourIndex]);
        if (crosshairSwatch != null) crosshairSwatch.color = GameSettings.CrosshairColour;
        RefreshPreview();
    }

    // The crosshair preview, drawn as HudFeedback draws the real one (ticks at a resting spread)
    private void RefreshTouchPreview()
    {
        if (touchPreview == null) return;
        Rect safe = Screen.safeArea;
        float aspect = safe.height > 0f ? Mathf.Clamp(safe.width / safe.height, 1.25f, 2.4f) : 16f / 9f;
        float height = Mathf.Min(216f, 420f / aspect);
        float width = height * aspect;
        touchPreview.sizeDelta = new Vector2(width, height);
        float unit = height / 1080f;
        float density = HudRules.TouchDensity(width, height);
        float size = density * GameSettings.TouchSize;
        string editing = draggingTouch >= 0 ? GameSettings.TouchLayoutControls[draggingTouch] : null;
        float fraction = TouchControls.LayoutFraction(GameSettings.TouchSize, editing, dragOffset);
        Rect area = new Rect(0f, 0f, width, height);
        for (int i = 0; i < touchPreviewControls.Count; i++)
        {
            string id = GameSettings.TouchLayoutControls[i];
            if (!TouchControls.EditableHome(id, out Vector2 anchor, out Vector2 home, out float radius)) continue;
            float scale = id == "STICK" ? Mathf.Max(0.7f, size) : size;
            Vector2 delta = (draggingTouch == i ? dragOffset : GameSettings.TouchOffset(id)) * fraction;
            Vector2 center = id == "STICK"
                ? TouchControls.StickCenter(area, unit, scale, delta)
                : HudRules.TouchCenter(area, anchor, (home + delta) * density, unit, radius * scale);
            Image control = touchPreviewControls[i];
            UITheme.Place(control.rectTransform, Vector2.zero, center, Vector2.one * radius * scale * unit * 2f);
            control.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            control.rectTransform.anchoredPosition = center;
            Color ink = i == touchControlIndex ? UITheme.Reward : UITheme.Accent;
            ink.a = id == "LEFT FIRE" && !GameSettings.TouchLeftFire ? .25f : GameSettings.TouchOpacity;
            control.color = ink;
        }
    }

    private void RefreshPreview()
    {
        RefreshTouchPreview();
        if (hudSample != null)
        {
            hudSample.localScale = Vector3.one * GameSettings.HudScale;
            Color panelColor = UITheme.Panel;
            panelColor.a = GameSettings.HudOpacity;
            hudSampleHealth.color = panelColor;
            hudSampleWeapon.color = panelColor;
        }
        if (previewDot == null) return;
        Color colour = GameSettings.CrosshairColour;
        float size = GameSettings.CrosshairSize;
        previewDot.enabled = GameSettings.CrosshairDot;
        previewDot.color = colour;
        previewDot.rectTransform.sizeDelta = Vector2.one * Mathf.Round(6f * size);
        float length = Mathf.Round(8f * size), width = Mathf.Max(1f, Mathf.Round(GameSettings.CrosshairThickness * size));
        float distance = 11f + GameSettings.CrosshairGap + length / 2f;
        bool outline = GameSettings.CrosshairOutline;
        Outline dotOutline = previewDot.GetComponent<Outline>();
        if (dotOutline != null) dotOutline.enabled = outline;
        for (int i = 0; i < previewTicks.Length; i++)
        {
            Image tick = previewTicks[i];
            tick.enabled = GameSettings.CrosshairTicks;
            tick.color = colour;
            Outline tickOutline = tick.GetComponent<Outline>();
            if (tickOutline != null) tickOutline.enabled = outline;
            Vector2 direction = i == 0 ? Vector2.up : i == 1 ? Vector2.right : i == 2 ? Vector2.down : Vector2.left;
            UITheme.Place(tick.rectTransform, new Vector2(0.5f, 0.5f), direction * distance, i % 2 == 0 ? new Vector2(width, length) : new Vector2(length, width));
        }
    }

    // RESET TAB TO DEFAULTS: asks first, then puts the open category back to GameSettings' (or
    // GameInput's) defaults
    private void ConfirmReset()
    {
        if (GameInput.IsRebinding || MenuDialog.IsOpen || currentTab == AccountTab) return;
        int tab = currentTab;
        resetDialog = MenuDialog.Open($"RESET {TabNames[tab]}?", "Every setting in this category goes back to its default.", "RESET", UITheme.ButtonStyle.Danger, () =>
        {
            resetDialog = null;
            switch (tab)
            {
                case 0: GameSettings.ResetGameTab(); break;
                case 1: GameSettings.ResetAudioTab(); break;
                case 2: GameSettings.ResetVideoTab(); break;
                case 3: GameSettings.ResetCrosshairTab(); break;
                case 4: GameSettings.ResetHudDisplayTab(); break;
                case 5: GameInput.ResetBindings(); break;
                case 6: GameSettings.ResetTouchTab(); break;
            }
            Resync();
            RefreshBindings();
            Changed();
        }, "CANCEL", () => resetDialog = null);
    }

    #endregion

    private void OpenSettings()
    {
        if (panel == null) return;
        returnTo = MenuNavigation.Current;
        mainButtons.SetActive(false);
        panel.SetActive(true);
        if (pauseHints != null) pauseHints.gameObject.SetActive(true);
        FitToScreen();
        Resync();
        RefreshBindings();
        // Opens on the category it was left on
        ShowTab(currentTab);
        MenuNavigation.Focus(FirstOnTab());
    }

    public override void Close()
    {
        if (IsOpen) CloseSettings();
    }

    private void CloseSettings()
    {
        if (resetDialog != null)
        {
            resetDialog.Close();
            resetDialog = null;
        }
        panel.SetActive(false);
        if (pauseHints != null) pauseHints.gameObject.SetActive(false);
        mainButtons.SetActive(true);
        MenuNavigation.Focus(returnTo);
    }

    #endregion
}
