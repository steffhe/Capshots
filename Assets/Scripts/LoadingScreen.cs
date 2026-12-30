using System.Collections;
using Fusion;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// A full-screen overlay for the moments between scenes: starting the game (Launcher.OpenWhenWarm), finding
// or joining a match, loading the map, and going back to the menu. It lives across scene loads, fades in and out, and shows the
// map's thumbnail (when the map is known) behind the mode and map name bottom left, a spinner with
// the status line, a tip and an indeterminate bar in a lower information band. When joining or starting fails it
// stays up with the reason in red and "PRESS ANY KEY TO CONTINUE", until a key, click, tap or
// controller button (or 8 seconds), so the reason can't be missed.
// A quiet synthesized pad (GameSfx.LoadingLoop) plays under it at the music volume, fading with it.
public class LoadingScreen : MonoBehaviour
{
    private const float FadeInTime = 0.25f;
    private const float FadeOutTime = 0.5f;
    // Hides on its own after this long, in case nothing else does (e.g. a scene that never finishes)
    private const float Timeout = 45f;

    private static readonly string[] Tips =
    {
        "HEADSHOTS KNOCK THE CAP RIGHT OFF",
        "SHOOTING ENDS YOUR SPAWN PROTECTION EARLY",
        "YOUR PLASMA GRENADE RECHARGES A WHILE AFTER YOU THROW IT",
        "EVERY FORM OF YOUR GUN SHARES ONE ENERGY CELL",
        "STOP FIRING FOR A MOMENT AND YOUR ENERGY COMES BACK",
        "SPRINT, THEN CROUCH TO SLIDE",
        "DAMAGE FALLS OFF OVER DISTANCE",
        "YOUR HEALTH COMES BACK AFTER 5 SECONDS OUT OF FIRE",
        "AIMING STEADIES YOUR SHOTS, MOVING SPREADS THEM",
        "HOLD TAB TO SEE THE SCOREBOARD",
    };

    private static readonly string[] FacilityTips =
    {
        "ENGINEERING AND CREW QUARTERS OFFER TWO EARLY ROUTES INTO THE FACILITY.",
        "SPEND SCRAP BETWEEN WAVES. SHARE GATE COSTS WITH YOUR SQUAD.",
        "RESTORE REACTOR POWER TO ENABLE POWERED ROUTES AND EQUIPMENT.",
        "OPEN THE FACILITY MAP FROM THE PAUSE MENU TO PLAN YOUR NEXT MOVE.",
        "RECOVERED ARCHIVES CAN BE REREAD IN THE FIELD JOURNAL.",
        "KEEP YOUR SQUAD TOGETHER. REVIVE DOWNED DRONES BEFORE THEY BLEED OUT.",
    };
    private static readonly string[] OutbreakTips =
    {
        "USE PREPARATION TIME TO UPGRADE AND REGROUP.",
        "CAPSHOTS AND ELIMINATIONS EARN SCRAP FOR UPGRADES.",
        "REVIVE DOWNED SQUADMATES BEFORE THEY BLEED OUT.",
        "BOSS WAVES DEMAND COORDINATION. KEEP YOUR DISTANCE AND USE COVER.",
    };

    private static LoadingScreen instance;

    private CanvasGroup group;
    // A quiet pad (GameSfx.LoadingLoop) under the overlay, faded with it, at the music volume
    private AudioSource music;
    // About 5 dB under the menu loop (measured, Tools/AudioLevels/music_levels.py)
    private const float MusicLevel = 0.42f * 0.42f;
    private Image art;
    private AspectRatioFitter artFit;
    private Text title;
    private Text subtitle;
    private Text status;
    private Text tip;
    private Text missionBrief;
    private bool facilityLoading, outbreakLoading;
    private RectTransform spinner;
    private RectTransform sweep;
    private string statusText = "";
    // Showing a failure (Fail) until it's dismissed, and when it goes on its own
    private bool failed, networkHeld, restartRequired;
    private Button restartButton;
    private float failShownAt;
    private Text failHint;
    private const float FailTime = 8f;
    private Coroutine fade;
    private float shownAt;
    private float fadingTo;
    private int shownDots = -1;
    private string shownStatus;
    private static readonly string[] Dots = { "   ", ".  ", ".. ", "..." };

    // Showing or fading in (not fading out)
    public static bool Visible => instance != null && instance.gameObject.activeSelf && instance.group.blocksRaycasts && instance.fadingTo > 0f;

    // Visible ends at the start of a fade-out. Hangar controls wait until it has actually finished.
    internal static bool Covering => instance != null && instance.gameObject.activeSelf && instance.group.blocksRaycasts;

    // Fusion can replace the scene immediately. Cover the old view without a map thumbnail.
    internal static void ShowHangarReturn() => Cover("RETURNING TO SQUAD HANGAR");

    // At once, without the fade in
    internal static void Cover(string status)
    {
        Show(status);
        LoadingScreen screen = instance;
        if (screen.restartRequired) return;
        if (screen.fade != null) screen.StopCoroutine(screen.fade);
        screen.fade = null;
        screen.group.alpha = 1f;
    }

    // Fades the overlay in with a status line ("JOINING MATCH") and, if known, the map and mode
    public static void Show(string status, string map = null, string mode = null)
    {
        LoadingScreen screen = Instance;
        if (screen.restartRequired) return;
        screen.SetMatchText(map, mode);
        screen.statusText = status ?? "";
        screen.SetFailed(false);
        screen.networkHeld = false;
        screen.restartRequired = false;
        screen.group.interactable = false;
        if (screen.restartButton != null) screen.restartButton.gameObject.SetActive(false);
        screen.RefreshTip();
        screen.shownAt = Time.unscaledTime;
        if (!Visible) screen.FadeTo(1f, FadeInTime);
    }

    // Builds the overlay and its textures ahead of time, hidden, so the first Show doesn't stall
    // (the glow texture takes a moment to bake, which is noticeable in the browser)
    public static void Prepare()
    {
        _ = Instance;
        _ = GameSfx.LoadingLoop;
    }

    public static void HoldForNetwork(string status, bool restart = false)
    {
        LoadingScreen screen = Instance;
        if (screen.restartRequired && !restart) return;
        if (!Visible) Show(status);
        screen.networkHeld = true;
        screen.restartRequired = restart;
        screen.group.interactable = restart;
        screen.statusText = status;
        screen.SetFailed(false);
        if (screen.restartButton != null)
        {
            screen.restartButton.gameObject.SetActive(restart);
            if (restart)
            {
                MenuNavigation.PushModal(screen.transform);
                MenuNavigation.Focus(screen.restartButton);
            }
        }
        if (restart)
        {
            Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
            if (screen.status != null) screen.status.color = UITheme.DangerText;
            if (screen.spinner != null) screen.spinner.gameObject.SetActive(false);
            if (screen.sweep != null) screen.sweep.gameObject.SetActive(false);
        }
    }

    public static void SetStatus(string status)
    {
        if (instance != null && !instance.restartRequired) instance.statusText = status ?? "";
    }

    // Fills in the map and mode from the session's properties (set by whoever created the match)
    public static void SetMatch(NetworkRunner runner)
    {
        if (instance == null || runner == null) return;
        var properties = NetworkSession.MatchProperties(runner);
        if (properties == null) return;
        string map = NetworkSession.MapName(properties);
        string mode = properties.TryGetValue("mode", out SessionProperty md) ? ModeName((int)md) : null;
        if (properties.TryGetValue("coopdifficulty", out SessionProperty difficulty) && mode == "OUTBREAK")
        {
            mode += " / " + ((CoopDifficulty)(int)difficulty).ToString().ToUpperInvariant();
            if (properties.TryGetValue("coopendless", out SessionProperty endless) && (int)endless != 0)
                mode += " / ENDLESS";
        }
        instance.SetMatchText(map, mode);
        instance.RefreshTip();
    }

    public static void Hide(float delay = 0f)
    {
        if (instance == null || !instance.gameObject.activeSelf || instance.restartRequired) return;
        instance.networkHeld = false;
        instance.restartRequired = false;
        if (instance.restartButton != null) instance.restartButton.gameObject.SetActive(false);
        instance.FadeTo(0f, FadeOutTime, delay);
    }

    // Shows why something failed (a match that couldn't be joined) until it's dismissed: any key,
    // click, tap or controller button, or FailTime seconds. Then fades out to the menu.
    public static void Fail(string message)
    {
        if (instance == null || instance.restartRequired) return;
        instance.networkHeld = false;
        instance.restartRequired = false;
        if (instance.restartButton != null) instance.restartButton.gameObject.SetActive(false);
        instance.statusText = message;
        instance.failShownAt = Time.unscaledTime;
        instance.SetFailed(true);
        // Stay up (and keep blocking the menu) until dismissed
        instance.FadeTo(1f, FadeInTime);
    }

    private void SetFailed(bool value)
    {
        failed = value;
        if (status != null) status.color = value ? UITheme.DangerText : UITheme.TextColor;
        if (spinner != null) spinner.gameObject.SetActive(!value);
        if (sweep != null) sweep.gameObject.SetActive(!value);
        if (failHint != null) failHint.gameObject.SetActive(value);
    }

    private static bool AnyPress()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.anyKey.wasPressedThisFrame) return true;
        Mouse mouse = Mouse.current;
        if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame)) return true;
        Gamepad pad = Gamepad.current;
        if (pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame || pad.startButton.wasPressedThisFrame)) return true;
        Touchscreen touch = Touchscreen.current;
        return touch != null && touch.primaryTouch.press.wasPressedThisFrame;
    }

    private static readonly string[] ModeNames = { "FREE FOR ALL", "TEAM DEATHMATCH", "CAP GRAB", "GUN GAME", "TEAM CAP GRAB", "DOMINATION", "OUTBREAK", "GOLDEN CAP", "CAP HEIST" };
    public static string ModeName(int mode) => mode >= 0 && mode < ModeNames.Length ? ModeNames[mode] : ModeNames[0];

    private static LoadingScreen Instance
    {
        get
        {
            if (instance == null) instance = Build();
            return instance;
        }
    }

    private void SetMatchText(string map, string mode)
    {
        title.text = string.IsNullOrEmpty(map) ? "" : map.ToUpperInvariant();
        outbreakLoading = !string.IsNullOrEmpty(mode) && mode.StartsWith("OUTBREAK", System.StringComparison.OrdinalIgnoreCase);
        facilityLoading = outbreakLoading && string.Equals(map, "Containment 09", System.StringComparison.OrdinalIgnoreCase);
        subtitle.text = facilityLoading ? mode + "  /  QUARANTINE SECTOR" : mode ?? "";
        subtitle.color = facilityLoading ? UITheme.Warning : UITheme.AccentText;
        if (missionBrief != null)
        {
            missionBrief.gameObject.SetActive(facilityLoading);
            missionBrief.text = "OPERATION: PATIENT ZERO\nEMERGENCY RESPONSE / LANDING BAY";
        }
        Sprite sprite = MapArt(map);
        art.sprite = sprite;
        art.gameObject.SetActive(sprite != null);
        if (sprite != null) artFit.aspectRatio = sprite.rect.width / sprite.rect.height;
    }

    private void RefreshTip()
    {
        string[] pool = facilityLoading ? FacilityTips : outbreakLoading ? OutbreakTips : Tips;
        tip.text = (facilityLoading ? "FIELD BRIEF  /  " : "TIP: ") + pool[Random.Range(0, pool.Length)];
    }

    // The thumbnail of the map with this name (Launcher.Maps), or null for anything else (the range,
    // a practice line, an unknown map)
    private static Sprite MapArt(string map)
    {
        if (string.IsNullOrEmpty(map) || Launcher.Maps == null) return null;
        foreach (MapData data in Launcher.Maps)
        {
            if (data != null && string.Equals(data.name, map, System.StringComparison.OrdinalIgnoreCase)) return UITheme.MapThumbnail(data.scene);
        }
        return null;
    }

    private void FadeTo(float target, float duration, float delay = 0f)
    {
        gameObject.SetActive(true);
        fadingTo = target;
        if (fade != null) StopCoroutine(fade);
        fade = StartCoroutine(Fade(target, duration, delay));
    }

    private IEnumerator Fade(float target, float duration, float delay)
    {
        // Block clicks right away when showing, and only once fully gone when hiding
        if (target > 0f) group.blocksRaycasts = true;
        if (delay > 0f) yield return new WaitForSecondsRealtime(delay);

        float start = group.alpha;
        for (float t = 0f; t < duration; t += Time.unscaledDeltaTime)
        {
            group.alpha = Mathf.Lerp(start, target, Mathf.SmoothStep(0f, 1f, t / duration));
            yield return null;
        }
        group.alpha = target;
        if (target <= 0f)
        {
            group.blocksRaycasts = false;
            gameObject.SetActive(false);
        }
        fade = null;
    }

    private void Update()
    {
        float time = Time.unscaledTime;
        UpdateMusic();
        spinner.localRotation = Quaternion.Euler(0f, 0f, -time * 300f);

        // An indeterminate bar: a short accent strip sweeping across the bottom edge
        float x = Mathf.Repeat(time * 0.55f, 1.4f) - 0.2f;
        sweep.anchorMin = new Vector2(x, 0f);
        sweep.anchorMax = new Vector2(x + 0.2f, 1f);

        if (failed)
        {
            // The reason, still (no dots: nothing is happening any more), until dismissed
            status.text = statusText;
            shownDots = -1;
            bool dismissed = time - failShownAt > 0.4f && AnyPress();
            if (dismissed || time - failShownAt > FailTime)
            {
                failed = false;
                Hide();
            }
            return;
        }

        if (restartRequired) { status.text = statusText; return; }

        // Rebuilt only when the dots or the status change (no new strings every frame)
        int dots = (int)(time * 3f) % 4;
        if (dots != shownDots || !ReferenceEquals(statusText, shownStatus))
        {
            shownDots = dots;
            shownStatus = statusText;
            status.text = statusText.Length > 0 ? statusText + Dots[dots] : "";
        }

        if (!networkHeld && group.blocksRaycasts && fade == null && time - shownAt > Timeout) Hide();
    }

    private void UpdateMusic()
    {
        if (music == null) return;
        float level = MusicLevel * GameSettings.MusicOutput * group.alpha * (failed ? 0.5f : 1f);
        if (level <= 0.0001f)
        {
            if (music.isPlaying) music.Stop();
            return;
        }
        if (!music.isPlaying)
        {
            if (music.clip == null) music.clip = GameSfx.LoadingLoop;
            music.Play();
        }
        music.volume = level;
    }

    #region Building the overlay

    private static LoadingScreen Build()
    {
        GameObject root = new GameObject("Loading Screen", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
        DontDestroyOnLoad(root);

        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000; // Above every menu and match canvas

        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        UITheme.ScaleForPhone(scaler);
        scaler.matchWidthOrHeight = 1f;

        LoadingScreen screen = root.AddComponent<LoadingScreen>();
        screen.group = root.GetComponent<CanvasGroup>();
        screen.music = root.AddComponent<AudioSource>();
        screen.music.playOnAwake = false;
        screen.music.loop = true;
        screen.music.spatialBlend = 0f;
        screen.music.volume = 0f;
        screen.music.ignoreListenerVolume = true;
        screen.music.priority = 0;
        screen.group.alpha = 0f;
        screen.group.blocksRaycasts = false;
        screen.group.interactable = false;

        Transform t = root.transform;

        // Near-black, with a soft blue glow behind the middle. The glow is baked over the background
        // colour into one opaque, dithered texture: a faint glow drawn see-through over near-black
        // only has a few dozen shades to work with and shows rings (banding) across the screen.
        // It's the only background layer and covers the whole screen at any aspect ratio. A solid
        // background under a smaller glow showed as a darker box while fading, because the canvas
        // group fades each image on its own and the two overlapping layers add up.
        // The area is stretched 80 units past the top, so the glow's centre sits 40 above the middle.
        RectTransform glowArea = new GameObject("Glow Area", typeof(RectTransform)).GetComponent<RectTransform>();
        glowArea.SetParent(t, false);
        UITheme.Stretch(glowArea);
        glowArea.offsetMax = new Vector2(0f, 80f);
        Image glow = UITheme.NewImage("Glow", glowArea, Color.white, 0f);
        glow.sprite = Backdrop;
        glow.type = Image.Type.Simple;
        glow.raycastTarget = true; // Blocks clicks to the menu underneath
        AspectRatioFitter fitter = glow.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = 1600f / 900f;

        // The map being loaded, when it's known: its thumbnail covering the screen, faded into the
        // background towards the bottom left where the text sits
        Image art = UITheme.NewImage("Map Art", t, new Color(1f, 1f, 1f, 0.5f), 0f);
        art.type = Image.Type.Simple;
        AspectRatioFitter artFit = art.gameObject.AddComponent<AspectRatioFitter>();
        artFit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        artFit.aspectRatio = 16f / 9f;
        screen.art = art;
        screen.artFit = artFit;
        art.gameObject.SetActive(false);
        UITheme.NewGradient(t, Vector2.down, BackgroundColor, 560f);
        Color side = BackgroundColor;
        side.a = 0.8f;
        UITheme.NewGradient(t, Vector2.left, side, 1100f);

        Image band = UITheme.NewImage("Information Band", t, new Color(UITheme.Backdrop.r, UITheme.Backdrop.g, UITheme.Backdrop.b, 0.94f), 0f);
        band.rectTransform.anchorMin = Vector2.zero;
        band.rectTransform.anchorMax = new Vector2(1f, 0f);
        band.rectTransform.pivot = new Vector2(0.5f, 0f);
        band.rectTransform.sizeDelta = new Vector2(0f, 340f);
        band.rectTransform.anchoredPosition = Vector2.zero;

        // Everything else inside the screen's safe area
        RectTransform ui = UITheme.NewSafeArea(t);

        Sprite wordmark = Resources.Load<Sprite>("UI/CapshotsWordmark");
        if (wordmark != null)
        {
            Image logo = UITheme.NewImage("Wordmark", ui, Color.white, 0f);
            logo.sprite = wordmark;
            logo.type = Image.Type.Simple;
            logo.preserveAspect = true;
            float width = 260f;
            UITheme.Place(logo.rectTransform, new Vector2(0f, 1f), new Vector2(Margin, -56f), new Vector2(width, width * wordmark.rect.height / wordmark.rect.width));
        }

        screen.missionBrief = UITheme.NewText("Containment briefing", ui, 20, UITheme.TextColor, TextAnchor.UpperRight);
        UITheme.SetFont(screen.missionBrief, UITheme.FontRole.Data);
        UITheme.Place(screen.missionBrief.rectTransform, new Vector2(1f, 1f), new Vector2(-Margin, -36f), new Vector2(540f, 70f));
        screen.missionBrief.horizontalOverflow = HorizontalWrapMode.Wrap;
        screen.missionBrief.raycastTarget = false;
        screen.missionBrief.gameObject.SetActive(false);

        // Bottom left: the mode, the map, and the spinner with the status
        screen.subtitle = UITheme.NewText("Mode", ui, UITheme.MenuHeadingSize, UITheme.AccentText, TextAnchor.MiddleLeft);
        UITheme.SetFont(screen.subtitle, UITheme.FontRole.Display);
        BottomLine(screen.subtitle.rectTransform, Margin, 248f, 30f);

        screen.title = UITheme.NewText("Map", ui, 72, UITheme.TextColor, TextAnchor.MiddleLeft);
        UITheme.SetFont(screen.title, UITheme.FontRole.Display);
        BottomLine(screen.title.rectTransform, Margin, 166f, 80f);
        screen.title.resizeTextForBestFit = true;
        screen.title.resizeTextMinSize = 32;
        screen.title.resizeTextMaxSize = 72;
        screen.title.horizontalOverflow = HorizontalWrapMode.Wrap;
        screen.title.verticalOverflow = VerticalWrapMode.Truncate;
        UITheme.AddShadow(screen.title);

        screen.tip = UITheme.NewText("Tip", ui, UITheme.MenuLabelSize + 1, UITheme.MutedText, TextAnchor.MiddleLeft);
        UITheme.SetFont(screen.tip, UITheme.FontRole.Body);
        BottomLine(screen.tip.rectTransform, Margin, 120f, 36f);
        screen.tip.horizontalOverflow = HorizontalWrapMode.Wrap;

        Image ring = UITheme.NewImage("Spinner", ui, UITheme.AccentText, 0f);
        ring.sprite = Ring;
        ring.type = Image.Type.Simple;
        screen.spinner = ring.rectTransform;
        UITheme.Place(screen.spinner, Vector2.zero, Vector2.zero, new Vector2(30f, 30f));
        screen.spinner.pivot = new Vector2(0.5f, 0.5f);
        screen.spinner.anchoredPosition = new Vector2(Margin + 15f, 82f);

        screen.status = UITheme.NewText("Status", ui, UITheme.MenuBodySize + 2, UITheme.TextColor, TextAnchor.MiddleLeft);
        BottomLine(screen.status.rectTransform, Margin + 46f, 65f, 34f);
        // Under a failure's reason: how to go on
        screen.failHint = UITheme.NewText("Continue", ui, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft);
        BottomLine(screen.failHint.rectTransform, Margin, 32f, 24f);
        screen.failHint.text = "PRESS ANY KEY TO CONTINUE";
        screen.failHint.gameObject.SetActive(false);
        screen.restartButton = UITheme.NewButton(ui, Browser.IsBrowser ? "RELOAD GAME" : "QUIT / REOPEN GAME", UITheme.ButtonStyle.Primary, Browser.RestartAfterNetworkFailure, 24, 64);
        RectTransform restartRect = (RectTransform)screen.restartButton.transform;
        restartRect.anchorMin = restartRect.anchorMax = new Vector2(.5f, .5f);
        restartRect.pivot = new Vector2(.5f, .5f);
        restartRect.anchoredPosition = Vector2.zero;
        restartRect.sizeDelta = new Vector2(380, 64);
        screen.restartButton.gameObject.SetActive(false);

        Image track = UITheme.NewImage("Progress", ui, UITheme.Track, 3f);
        track.rectTransform.anchorMin = Vector2.zero;
        track.rectTransform.anchorMax = new Vector2(1f, 0f);
        track.rectTransform.pivot = new Vector2(0.5f, 0f);
        track.rectTransform.offsetMin = new Vector2(Margin, 12f);
        track.rectTransform.offsetMax = new Vector2(-Margin, 18f);
        RectMask2D mask = track.gameObject.AddComponent<RectMask2D>();
        mask.enabled = true;
        Image bar = UITheme.NewImage("Sweep", track.transform, UITheme.AccentText, 3f);
        screen.sweep = bar.rectTransform;
        UITheme.Stretch(screen.sweep);

        root.SetActive(false);
        return screen;
    }

    private static void BottomLine(RectTransform rect, float left, float bottom, float height)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(0f, 0f);
        rect.offsetMin = new Vector2(left, bottom);
        rect.offsetMax = new Vector2(-Margin, bottom + height);
    }

    private static readonly Color BackgroundColor = new Color(0.015f, 0.02f, 0.035f, 1f);
    private const float GlowStrength = 0.22f;
    // From the screen's sides to the text and progress bar
    private const float Margin = 80f;

    private static Sprite ring;
    private static Sprite backdrop;

    // A three-quarter ring that fades out along its length, for the spinner
    private static Sprite Ring
    {
        get
        {
            if (ring != null) return ring;
            const int size = 64;
            Texture2D tex = Texture("LoadingScreen Ring", size);
            Color32[] pixels = new Color32[size * size];
            float outer = size * 0.5f - 1f, inner = outer - 6f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f - size * 0.5f, y + 0.5f - size * 0.5f);
                    float d = p.magnitude;
                    float edge = Mathf.Clamp01(outer - d + 0.5f) * Mathf.Clamp01(d - inner + 0.5f);
                    float angle = Mathf.Repeat(Mathf.Atan2(p.y, p.x) / (2f * Mathf.PI), 1f);
                    float tail = Mathf.Clamp01((angle - 0.25f) / 0.75f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(edge * tail * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            ring = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            return ring;
        }
    }

    // The background colour with the accent glow blended over it, opaque and dithered. 1600 x 900,
    // about the size it's drawn at on a 1080p canvas: at half size the upscale smeared the dither
    // into a blurry, low-res look. It's stretched to cover the screen; its edge is exactly the
    // background colour, so the glow fades out evenly whatever the screen's shape.
    private static Sprite Backdrop
    {
        get
        {
            if (backdrop != null) return backdrop;
            const int width = 1600, height = 900;
            Texture2D tex = Texture("LoadingScreen Backdrop", width, height);
            Color32[] pixels = new Color32[width * height];

            // Blend in linear space, like the UI does in this project, then dither the sRGB result
            Color bg = BackgroundColor.linear;
            Color accent = UITheme.Accent.linear;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Vector2 p = new Vector2((x + 0.5f) / width - 0.5f, (y + 0.5f) / height - 0.5f) * 2f;
                    float a = 1f - Mathf.SmoothStep(0f, 1f, p.magnitude);
                    float alpha = a * a * GlowStrength;
                    Color c = Color.Lerp(bg, accent, alpha).gamma;
                    // Triangular noise of up to one shade either way breaks up the steps between shades
                    float noise = Hash(x, y) + Hash(x + 7919, y + 104729) - 1f;
                    pixels[y * width + x] = new Color32(Dither(c.r, noise), Dither(c.g, noise), Dither(c.b, noise), 255);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            backdrop = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 100f);
            return backdrop;
        }
    }

    private static byte Dither(float value, float noise)
    {
        return (byte)Mathf.Clamp(Mathf.FloorToInt(value * 255f + 0.5f + noise), 0, 255);
    }

    // A cheap repeatable 0..1 value per pixel
    private static float Hash(int x, int y)
    {
        uint h = (uint)x * 374761393u + (uint)y * 668265263u;
        h = (h ^ (h >> 13)) * 1274126177u;
        h ^= h >> 16;
        return (h & 0xFFFFFF) / 16777215f;
    }

    private static Texture2D Texture(string name, int size) => Texture(name, size, size);

    private static Texture2D Texture(string name, int width, int height)
    {
        return new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
    }

    #endregion
}
