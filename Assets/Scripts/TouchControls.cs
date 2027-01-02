using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using UnityEngine.UI;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;

// On-screen controls for phones and tablets. The left side of the screen is a floating joystick
// (push it far forward to sprint), dragging anywhere else turns the view, and buttons on the right
// shoot, aim, jump, crouch/slide, reload and switch weapons (and PING in Outbreak). Dragging on the fire button also turns
// the view, so you can shoot and aim at the same time with one thumb.
// GameInput reads this alongside the keyboard, mouse and gamepad, so gameplay code doesn't change.
// A keyboard always works too. Using a mouse or trackpad (on a tablet) or a controller hides the
// on-screen controls and plays like a computer or console; touching the screen brings them back.
// Built at runtime, so no scene or prefab changes are needed.
[DefaultExecutionOrder(-500)] // Before Player, Weapon and Look read the input each frame
public class TouchControls : MonoBehaviour
{
    // Whether this device should get touch controls: phones and tablets, in a browser or the Android
    // (or iOS) build. In the editor, only while touch is simulated (Input Debugger → Options →
    // Simulate Touch Input From Mouse). Desktop browsers, touchscreen laptops and the Windows build
    // keep mouse and keyboard.
    public static bool Enabled
    {
        get
        {
            if (Browser.IsTouchDevice) return true;
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            return true;
#elif UNITY_EDITOR
            // Only when touch is simulated on purpose, so a touchscreen laptop keeps mouse and keyboard
            return TouchSimulation.instance != null && TouchSimulation.instance.enabled;
#else
            return false;
#endif
        }
    }

    // True while the on-screen controls are in use; false when playing with a mouse or trackpad instead
    public static bool UsingTouch => instance != null && instance.usingTouch;

    // Movement in -1..1, and view movement this frame in the same units as GameInput.MouseLookValue
    public static Vector2 MoveValue { get; private set; }
    public static Vector2 LookDelta { get; private set; }

    // How much a drag turns the view, per 1080th of the screen height. With the default sensitivity,
    // a drag across half the screen height turns about 90 degrees.
    private const float LookScale = 0.07f;

    // Layout, in a 1080-pixel-tall screen; positions are from the given screen corner
    private const float ReferenceHeight = 1080f;
    private const float StickRadius = 120f;

    private static readonly Vector2 StickHome = new Vector2(260f, 280f);

    private class TouchButton
    {
        public string label;
        public InputAction[] actions;   // Pressing the button presses all of these
        public Vector2 anchor;          // Screen corner (0..1)
        public Vector2 offset;          // From that corner
        public float radius;
        public bool toggle;             // Tap to turn on, tap again to turn off
        public bool look;               // Dragging on it also turns the view
        public System.Action onPress;   // Instead of actions

        public bool held;
        public bool visible = true;
        public float brightUntil;
        public CanvasGroup fade;
        public int pressFrame = -1, releaseFrame = -1;
        public Image image;
        public Text text;
    }

    private enum Owner { Stick, Look, Button, Radar, WeaponName, Ammo, Board }

    private class Finger
    {
        public Owner owner;
        public TouchButton button;
        public Vector2 last, origin;
        public float started;
        public bool pendingDash, swiped;
    }

    private static TouchControls instance;
    private static int deviceFrame = -1;
    private static bool phone;
    internal static bool PhoneHud
    {
        get
        {
            if (deviceFrame != Time.frameCount)
            {
                deviceFrame = Time.frameCount;
                phone = UITheme.PhoneScale >= (UITheme.MaxPhoneScale + UITheme.TabletScale) * .5f;
            }
            return phone;
        }
    }
    internal static float HudFactor => !UsingTouch ? 1f : PhoneHud ? GameSettings.PhoneHud : GameSettings.TabletHud;
    private int processedFrame = -1;
    // Fusion may poll before Update. Leave the latch open for touch presses
    // until this component has processed the current frame's fingers.
    internal static bool PendingFrame => instance != null && instance.isActiveAndEnabled &&
        instance.processedFrame != Time.frameCount;
    private readonly List<TouchButton> buttons = new List<TouchButton>();
    private readonly Dictionary<int, Finger> fingers = new Dictionary<int, Finger>();
    private readonly HashSet<int> seen = new HashSet<int>();
    private readonly List<int> releasedIds = new List<int>(8);
    private int layoutRevision = -1;
    private Rect layoutScore;
    private float layoutHudUnit;

    private Font font;
    private Sprite circle;
    private Canvas canvas;
    private RectTransform root;
    private RectTransform stickBase, stickKnob;
    private Image stickKnobImage;
    private int stickFinger = -1;
    private Vector2 stickOrigin;
    private bool sprinting, lockArmed, locked;
    private Text runHint;
    private float nextObstacleCheck, lastRadarTap = -1f;
    private Vector2 radarTapPoint;
    private Player movementOwner;
    private int swipeFrame = -1, slideJumpFrame = -1;
    private Vector2 swipe;
    internal static Vector2 DashSwipe => UsingTouch && instance.swipeFrame == Time.frameCount ? instance.swipe : Vector2.zero;
    internal static bool SlideJump => UsingTouch && instance.slideJumpFrame == Time.frameCount;
    private TouchButton jumpButton, crouchButton, reloadButton, swapButton, grabButton, leftFire;
    private Image charge;
    private UnityEngine.InputSystem.Gyroscope ownedGyro;
    private float grabUntil;
    private Player grabOwner;
    private Text wheelHint;
    private Image wheelHighlight;
    private const float WheelHold = .25f;
    private RectTransform wheel;
    private readonly Text[] choices = new Text[4];
    private int selected = -1, requestFrame = -1, requested;
    internal static int RequestedSlot => UsingTouch && instance.requestFrame == Time.frameCount ? instance.requested : -1;
    internal static bool CombatActive => UsingTouch && instance.isActiveAndEnabled && !Pause.paused && !GameInput.Blocked && !GameInput.LookCaptured &&
        !instance.WheelOpen && !(instance.scoreButton?.held ?? false) && Manager.Instance != null && Manager.Instance.Object != null && Manager.Instance.Object.IsValid &&
        !Manager.Instance.Ending && !Manager.Instance.Deploying && !Manager.Instance.InLobby;
    private bool WheelOpen => wheel != null && wheel.gameObject.activeSelf;
    internal static Vector2 GyroLook { get; private set; }
    private TouchButton aimButton;
    // Shows whether there's a plasma grenade to throw, and its fuse while it's cooked (the HUD's
    // grenade dot is under the touch buttons, so it's hidden while they show)
    private TouchButton grenadeButton;
    // Outbreak and team modes: marks what you're looking at for the squad or team (Manager.CoopPings.cs, Manager.TeamPings.cs)
    private TouchButton pingButton, emoteButton, interactButton, readyButton, toolsButton, startButton, pauseButton, scoreButton;
    private CanvasGroup controlOpacity;
    private Rect layoutSafe;
    private float layoutUnit, layoutSize;
    private bool usingTouch;
    private int lastPointerType;

    private static readonly Color Idle = new Color(1f, 1f, 1f, 0.22f);
    private static readonly Color Down = new Color(1f, 1f, 1f, 0.5f);
    private static readonly Color On = new Color(1f, 0.8f, 0.2f, 0.55f);

    public static TouchControls Create(Font font)
    {
        if (!Enabled) return null;

        GameObject go = new GameObject("Touch Controls", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        Canvas canvas = go.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = -1; // Under the match UI, so the pause menu and scoreboard cover it

        // 1 canvas unit = 1/1080 of the screen height, the same units the layout uses
        CanvasScaler scaler = go.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, ReferenceHeight);
        scaler.matchWidthOrHeight = 1f;

        TouchControls controls = go.AddComponent<TouchControls>();
        controls.font = font;
        controls.Build();
        return controls;
    }

    private void Awake()
    {
        instance = this;
        EnhancedTouchSupport.Enable();
        lastPointerType = Browser.LastPointerType;
        SetUsingTouch(lastPointerType != Browser.PointerMouse);
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) MobileHaptics.Stop();
        if (!focused && stickBase != null) ReleaseAll();
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) MobileHaptics.Stop();
        if (paused && stickBase != null) ReleaseAll();
    }

    private void OnDestroy()
    {
        StopGyro();
        EnhancedTouchSupport.Disable();
        if (instance != this) return;
        MobileHaptics.Dispose();
        Shader.SetGlobalFloat("_CapshotsTouchRim", 0f);
        instance = null;
        MoveValue = LookDelta = Vector2.zero;
        EnableMouse(true);
    }

    // Switches between the on-screen controls and mouse/trackpad play
    private void SetUsingTouch(bool on)
    {
        if (!on) MobileHaptics.Stop();
        usingTouch = on;
        Shader.SetGlobalFloat("_CapshotsTouchRim", on ? 1f : 0f);
        EnableMouse(!on);
        if (on)
        {
            // Let go of the mouse lock from mouse play; touch play never locks it
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }
    }

    // Mobile browsers also report taps as mouse clicks, which would shoot or turn the view on every
    // tap, so the mouse is switched off while the on-screen controls are in use. Real mouse or
    // trackpad use is still noticed, through the browser (Browser.LastPointerType).
    // Not in the editor, where simulated touches are made from the mouse.
    private static void EnableMouse(bool enable)
    {
        if (!Browser.IsBrowser) return;
        Mouse mouse = Mouse.current;
        if (mouse == null || mouse.enabled == enable) return;
        if (enable) InputSystem.EnableDevice(mouse);
        else InputSystem.DisableDevice(mouse);
    }

    private void UpdateMode()
    {
        // The browser says which kind of pointer was used last: a mouse or trackpad, or a finger or pen
        int pointer = Browser.LastPointerType;
        if (pointer != lastPointerType)
        {
            lastPointerType = pointer;
            if (pointer == Browser.PointerMouse) SetUsingTouch(false);
            else if (pointer == Browser.PointerTouch) SetUsingTouch(true);
        }

        // A controller being used hides the on-screen controls; touching the screen brings them back
        if (usingTouch && GamepadInUse()) SetUsingTouch(false);

        if (!usingTouch)
        {
            foreach (Touch touch in Touch.activeTouches)
            {
                if (touch.phase == TouchPhase.Began) { SetUsingTouch(true); break; }
            }
        }

        // The mouse device can appear after the switch, on its first event
        if (usingTouch) EnableMouse(false);
    }

    // Whether the controller was pushed or pressed this frame (past its sticks' and triggers' drift)
    internal static bool GamepadInUse()
    {
        Gamepad pad = Gamepad.current;
        if (pad == null) return false;
        if (pad.leftStickButton.wasPressedThisFrame || pad.rightStickButton.wasPressedThisFrame) return true;
        if (!pad.wasUpdatedThisFrame) return false;
        if (pad.leftStick.ReadValue().sqrMagnitude > 0.25f || pad.rightStick.ReadValue().sqrMagnitude > 0.25f) return true;
        if (pad.leftTrigger.ReadValue() > 0.5f || pad.rightTrigger.ReadValue() > 0.5f) return true;
        return pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame ||
            pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame ||
            pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame ||
            pad.startButton.wasPressedThisFrame || pad.selectButton.wasPressedThisFrame ||
            pad.dpad.up.wasPressedThisFrame || pad.dpad.down.wasPressedThisFrame ||
            pad.dpad.left.wasPressedThisFrame || pad.dpad.right.wasPressedThisFrame;
    }

    #region Read by GameInput

    public static bool IsHeld(InputAction action)
    {
        // Sprint comes from pushing the joystick far forward rather than from a button
        if (instance != null && action == GameInput.Sprint && instance.sprinting) return true;
        return Find(action, b => b.held);
    }

    public static bool WasPressed(InputAction action) => Find(action, b => b.pressFrame == Time.frameCount);
    public static bool WasReleased(InputAction action) => Find(action, b => b.releaseFrame == Time.frameCount);

    private static bool Find(InputAction action, System.Func<TouchButton, bool> test)
    {
        if (instance == null) return false;
        foreach (TouchButton b in instance.buttons)
        {
            if (b.actions != null && System.Array.IndexOf(b.actions, action) >= 0 && test(b)) return true;
        }
        return false;
    }

    #endregion

    #region Building

    // Single source for the editable controls' homes, shared by gameplay and settings preview.
    internal static bool EditableHome(string id, out Vector2 anchor, out Vector2 home, out float radius)
    {
        anchor = new Vector2(1f, 0f);
        switch (id)
        {
            case "STICK": anchor = Vector2.zero; home = StickHome; radius = StickRadius; return true;
            case "FIRE": home = new Vector2(-250f, 340f); radius = 115f; return true;
            case "LEFT FIRE": anchor = Vector2.zero; home = new Vector2(170f, 620f); radius = 78f; return true;
            case "AIM": home = new Vector2(-460f, 290f); radius = 62f; return true;
            case "JUMP": home = new Vector2(-120f, 170f); radius = 70f; return true;
            case "CROUCH": home = new Vector2(-310f, 140f); radius = 60f; return true;
            case "RELOAD": home = new Vector2(-120f, 510f); radius = 55f; return true;
            case "SWAP": home = new Vector2(-440f, 480f); radius = 55f; return true;
            case "NADE": home = new Vector2(-280f, 560f); radius = 50f; return true;
            case "GRAB": home = new Vector2(-470f, 135f); radius = 50f; return true;
            case "PING": home = new Vector2(-120f, 680f); radius = 45f; return true;
            case "EMOTE": home = new Vector2(-275f, 695f); radius = 42f; return true;
            default: home = Vector2.zero; radius = 0f; return false;
        }
    }

    // Keep the unedited layout usable at small button sizes before applying saved offsets.
    private static float PanelClearance(Rect safe, float unit, float radius)
        => safe.height * HudFeedback.PanelTop / unit + radius * 1.08f + 1f;

    internal static Vector2 StickCenter(Rect safe, float unit, float scale, Vector2 delta)
    {
        Vector2 home = StickHome * scale;
        home.y = Mathf.Max(home.y, PanelClearance(safe, unit, StickRadius * scale));
        return HudRules.TouchCenter(safe, Vector2.zero, home + delta * scale, unit, StickRadius * scale);
    }

    // How high the chat (full screen, bottom-left lines) must start to clear the resting stick. 0 with
    // no touch controls, or when the player moved the stick away from the chat's corner.
    internal static float StickClearance(RectTransform chat)
    {
        if (!UsingTouch || Screen.height <= 0) return 0f;
        float unit = Screen.height / ReferenceHeight, scale = Mathf.Max(.7f, instance.layoutSize);
        Vector2 center = StickCenter(Screen.safeArea, unit, scale, GameSettings.TouchOffset("STICK") * instance.offsetFraction);
        float radius = StickRadius * scale * unit;
        if (center.x - radius > Screen.width * .35f || center.y > Screen.height * .5f) return 0f;
        return (center.y + radius) * chat.rect.height / Screen.height + UITheme.HudGap;
    }

    // Validate the actual safe-area centres, including the extra 8% used by Assign.
    // Reserve hidden actions too, so a reload or revive cannot cover another control.
    private static readonly Vector3[] layoutCircles = new Vector3[GameSettings.TouchLayoutControls.Length + 3];

    private static bool HitsPanel(Rect panel, Vector2 center, float radius)
    {
        float dx = center.x - Mathf.Clamp(center.x, panel.xMin, panel.xMax);
        float dy = center.y - Mathf.Clamp(center.y, panel.yMin, panel.yMax);
        return dx * dx + dy * dy < radius * radius;
    }

    internal static bool LayoutFits(float buttonSize, float fraction, string edit = null, Vector2 proposed = default)
    {
        Rect safe = Screen.safeArea;
        float unit = Screen.height / ReferenceHeight;
        if (unit <= 0f || safe.width <= 0 || safe.height <= 0) return true;
        float density = HudRules.TouchDensity(safe.width, safe.height);
        float size = density * buttonSize;
        float panelHeight = safe.height * HudFeedback.PanelTop;
        Rect health = new Rect(safe.xMin, safe.yMin, safe.width * HudFeedback.HealthRight, panelHeight);
        float half = safe.width * HudFeedback.AmmoHalfWidth;
        Rect ammo = new Rect(safe.center.x - half, safe.yMin, 2f * half, panelHeight);
        int count = 0;
        bool Reserve(Vector2 center, float radius)
        {
            float hit = radius * unit * 1.08f;
            if (HitsPanel(health, center, hit) || HitsPanel(ammo, center, hit)) return false;
            for (int i = 0; i < count; i++)
            {
                Vector3 other = layoutCircles[i];
                float gap = hit + other.z;
                if ((center - new Vector2(other.x, other.y)).sqrMagnitude < gap * gap) return false;
            }
            layoutCircles[count++] = new Vector3(center.x, center.y, hit);
            return true;
        }

        for (int side = -1; side <= 1; side++)
        {
            float radius = (side == 0 ? 58f : 52f) * size;
            Vector2 center = HudRules.TouchCenter(safe, new Vector2(.5f, 0f),
                new Vector2(side * 140f * density, Mathf.Max(260f * density, PanelClearance(safe, unit, radius))), unit, radius);
            if (!Reserve(center, radius)) return false;
        }
        foreach (string id in GameSettings.TouchLayoutControls)
        {
            if (!EditableHome(id, out Vector2 anchor, out Vector2 home, out float radius)) continue;
            bool stick = id == "STICK";
            float scale = stick ? Mathf.Max(.7f, size) : size;
            Vector2 delta = id == edit ? proposed : GameSettings.TouchOffset(id);
            Vector2 center = stick ? StickCenter(safe, unit, scale, delta * fraction)
                : HudRules.TouchCenter(safe, anchor, (home + delta * fraction) * density, unit, radius * scale);
            if (!Reserve(center, radius * scale)) return false;
        }
        return true;
    }

    // Resize and older saved layouts can introduce conflicts outside the editor.
    internal static float LayoutFraction(float buttonSize, string edit = null, Vector2 proposed = default)
    {
        for (int step = 10; step > 0; step--)
            if (LayoutFits(buttonSize, step * .1f, edit, proposed)) return step * .1f;
        return 0f;
    }

    private float offsetFraction = 1f;

    private TouchButton AddEditableButton(string id, InputAction[] actions)
    {
        EditableHome(id, out Vector2 anchor, out Vector2 home, out float radius);
        TouchButton button = AddButton(id, actions, anchor, home, radius);
        button.text.resizeTextForBestFit = true;
        button.text.resizeTextMinSize = 11;
        button.text.resizeTextMaxSize = button.text.fontSize;
        if (id == "FIRE" || id == "AIM" || id == "LEFT FIRE" || id == "JUMP" || id == "CROUCH")
            DrawGlyph(button, id);
        return button;
    }

    private static void DrawGlyph(TouchButton button, string id)
    {
        RectTransform parent = button.image.rectTransform;
        button.text.rectTransform.anchorMax = new Vector2(1f, .58f);
        void Stroke(float x, float y, float angle)
        {
            Image line = UITheme.NewImage("Mark", parent, new Color(1f, 1f, 1f, .92f), 0f);
            line.raycastTarget = false;
            RectTransform rect = line.rectTransform;
            Vector2 center = new Vector2(.5f + x, .62f + y);
            rect.anchorMin = center - new Vector2(.081f, .017f);
            rect.anchorMax = center + new Vector2(.081f, .017f);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.localRotation = Quaternion.Euler(0f, 0f, angle);
        }
        if (id == "JUMP" || id == "CROUCH")
        {
            float sign = id == "JUMP" ? 1f : -1f;
            Stroke(-.062f, 0f, sign * 35f);
            Stroke(.062f, 0f, -sign * 35f);
            return;
        }
        Stroke(-.127f, 0f, 0f);
        Stroke(.127f, 0f, 0f);
        Stroke(0f, .127f, 90f);
        Stroke(0f, -.127f, 90f);
    }

    private void Build()
    {
        root = (RectTransform)transform;
        canvas = GetComponent<Canvas>();
        circle = MakeCircle();
        controlOpacity = gameObject.AddComponent<CanvasGroup>();

        // Right thumb cluster
        AddEditableButton("FIRE", new[] { GameInput.Fire }).look = true;
        leftFire = AddEditableButton("LEFT FIRE", new[] { GameInput.Fire });
        leftFire.image.gameObject.SetActive(false);
        aimButton = AddEditableButton("AIM", new[] { GameInput.Aim });
        aimButton.toggle = true;
        jumpButton = AddEditableButton("JUMP", new[] { GameInput.Jump });
        // Crouches when standing, slides when sprinting (the player only does the one that fits)
        crouchButton = AddEditableButton("CROUCH", new[] { GameInput.Crouch });
        reloadButton = AddEditableButton("RELOAD", new[] { GameInput.Reload });
        swapButton = AddEditableButton("SWAP", new[] { GameInput.WeaponNext });
        grenadeButton = AddEditableButton("NADE", new[] { GameInput.Grenade });
        charge = NewCircle("Recharge", grenadeButton.image.transform, 48f, new Color(.35f, .8f, 1f, .4f)).GetComponent<Image>();
        UITheme.Stretch(charge.rectTransform);
        charge.transform.SetAsFirstSibling();
        charge.type = Image.Type.Filled;
        charge.fillMethod = Image.FillMethod.Radial360;
        charge.fillAmount = 0f;
        // Snatches a cap from behind, shoves from the front (SnatchRules)
        grabButton = AddEditableButton("GRAB", new[] { GameInput.Snatch });
        pingButton = AddEditableButton("PING", new[] { GameInput.Ping });
        pingButton.image.gameObject.SetActive(false);
        // Opens the wheel of hand gestures (EmoteWheel); gone in a fight
        emoteButton = AddEditableButton("EMOTE", new[] { GameInput.MatchEmote });

        // Top middle, either side of the score strip (HudRules.TopButtonOffset), clear of the kill feed
        // (top right) and the player card (top left)
        float topX = HudRules.TopButtonOffset(UITheme.TimerSize.x, UITheme.ScoreSideWidth, 45f, 16f);
        pauseButton = AddButton("II", null, new Vector2(0.5f, 1f), new Vector2(topX, -70f), 45f);
        pauseButton.onPress = OpenPauseMenu;
        scoreButton = AddButton("SCORE", new[] { GameInput.Scoreboard }, new Vector2(0.5f, 1f), new Vector2(-topX, -70f), 45f);
        scoreButton.toggle = true;
        interactButton = AddButton("USE", null, new Vector2(0.5f, 0f), new Vector2(0f, 260f), 58f);
        interactButton.onPress = () =>
        {
            Manager m = Manager.Instance;
            if (m == null || !m.IsCoop || MenuDialog.IsOpen) return;
            if (m.HideWorkshopAction) return;
            if (m.LocalOutbreakActionLabel != null) m.InteractWithOutbreakPrompt();
            else if (m.LocalUpgradeAvailable) m.OpenUpgradePicker();
        };
        readyButton = AddButton("READY", null, new Vector2(0.5f, 0f), new Vector2(-140f, 260f), 52f);
        readyButton.onPress = () =>
        {
            Manager m = Manager.Instance;
            if (m == null) return;
            if (m.InLobby) m.ToggleReady();
            else if (m.CanReadyForCoop) m.ToggleCoopReady();
        };
        toolsButton = AddButton("TOOLS", null, new Vector2(0.5f, 0f), new Vector2(140f, 260f), 52f);
        toolsButton.onPress = OpenTools;
        startButton = AddButton("START", null, new Vector2(0.5f, 0f), new Vector2(140f, 260f), 52f);
        startButton.onPress = () =>
        {
            Manager m = Manager.Instance;
            if (m != null && m.CanForceStart) m.ForceStart();
        };
        foreach (TouchButton button in new[] { interactButton, readyButton, toolsButton, startButton })
            button.image.gameObject.SetActive(false);

        // Joystick: rests in the lower left and follows the thumb to wherever it lands
        stickBase = NewCircle("Stick", root, StickRadius, new Color(1f, 1f, 1f, 0.12f));
        stickKnob = NewCircle("Knob", stickBase, StickRadius * 0.45f, Idle);
        stickKnobImage = stickKnob.GetComponent<Image>();
        runHint = UITheme.NewText("Sprint lock", stickBase, 22, UITheme.Reward, TextAnchor.MiddleCenter);
        runHint.raycastTarget = false;
        UITheme.Place(runHint.rectTransform, Vector2.one * .5f, Vector2.up * 151f, new Vector2(250f, 38f));
        runHint.text = "";
        ResetStick();
    }

    private TouchButton AddButton(string label, InputAction[] actions, Vector2 anchor, Vector2 offset, float radius)
    {
        TouchButton b = new TouchButton { label = label, actions = actions, anchor = anchor, offset = offset, radius = radius };

        RectTransform rect = NewCircle(label, root, radius, Idle);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.anchoredPosition = offset;
        b.image = rect.GetComponent<Image>();

        GameObject textObject = new GameObject("Label", typeof(RectTransform), typeof(Text));
        RectTransform textRect = (RectTransform)textObject.transform;
        textRect.SetParent(rect, false);
        textRect.anchorMin = Vector2.zero;
        textRect.anchorMax = Vector2.one;
        textRect.offsetMin = textRect.offsetMax = Vector2.zero;
        Text text = textObject.GetComponent<Text>();
        text.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.text = label;
        text.fontSize = Mathf.RoundToInt(Mathf.Clamp(radius * 0.4f, 18f, 30f));
        text.alignment = TextAnchor.MiddleCenter;
        text.color = new Color(1f, 1f, 1f, 0.85f);
        text.raycastTarget = false;
        b.text = text;

        buttons.Add(b);
        return b;
    }

    // NADE: faint with no grenade, normal with one, and while it's cooked, gold turning red and
    // flashing faster as the fuse runs down
    private static readonly Color Empty = new Color(1f, 1f, 1f, 0.08f);
    private static readonly Color Hot = new Color(1f, 0.3f, 0.2f, 0.7f);

    private void RefreshGrenadeButton()
    {
        if (grenadeButton == null) return;
        Player local = Player.Local;
        Weapon weapon = local != null ? local.GetComponent<Weapon>() : null;
        float cook = weapon != null ? weapon.CookProgress : -1f;
        bool has = weapon != null && weapon.GrenadeCount > 0;

        charge.fillAmount = !has && cook < 0f && weapon != null ? weapon.GrenadeRechargeProgress : 0f;
        if (cook >= 0f)
        {
            float frequency = Mathf.Lerp(3f, 14f, cook * cook);
            float flash = Mathf.Sin(Time.time * frequency * Mathf.PI * 2f) > 0f ? 1f : 0.6f;
            Color c = Color.Lerp(On, Hot, cook);
            c.a *= flash;
            grenadeButton.image.color = c;
        }
        else if (!grenadeButton.held) grenadeButton.image.color = has ? Idle : Empty;
        if (grenadeButton.text != null) grenadeButton.text.color = new Color(1f, 1f, 1f, has || cook >= 0f ? 0.85f : 0.3f);
    }

    private RectTransform NewCircle(string name, Transform parent, float radius, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        RectTransform rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = new Vector2(radius * 2f, radius * 2f);
        Image image = go.GetComponent<Image>();
        image.sprite = circle;
        image.color = color;
        // Touches are read directly, so the UI event system never needs to see these
        image.raycastTarget = false;
        return rect;
    }

    // A filled circle with a brighter rim
    private static Sprite MakeCircle()
    {
        const int size = 128;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        float r = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                float edge = Mathf.Clamp01(r - d);                     // Anti-aliased outer edge
                float rim = Mathf.Clamp01(1f - Mathf.Abs(d - (r - 4f)) / 3f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, edge * Mathf.Max(0.45f, rim)));
            }
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    #endregion

    #region Touch handling

    private void Update()
    {
        processedFrame = Time.frameCount;
        LookDelta = Vector2.zero;

        UpdateMode();
        bool modal = MenuDialog.IsOpen || OptionPicker.Showing || GameInput.LookCaptured;
        Manager session = Manager.Instance;
        bool cinematic = session != null && (session.Ending || session.HideTouchForIntro);
        canvas.enabled = usingTouch && !Pause.paused && !modal && !cinematic;
        if (!canvas.enabled || GameInput.Blocked) MobileHaptics.Stop();
        UpdateGyro(canvas.enabled && !GameInput.Blocked && GameSettings.TouchGyro);
        // Consume the touch here so a skip over the fire button cannot become a shot.
        if (cinematic && !session.Ending && usingTouch && !modal && !GameInput.Blocked)
        {
            foreach (Touch tap in Touch.activeTouches)
            {
                if (tap.phase != TouchPhase.Began) continue;
                session.SkipIntroFromTouch();
                break;
            }
        }
        if (!usingTouch || GameInput.Blocked || modal || cinematic)
        {
            ReleaseAll();
            return;
        }
        Player body = Player.Local;
        if (movementOwner != body || (locked && (body == null || body.IsDead || body.IsDowned || !GameSettings.TouchLock)))
        {
            ReleaseAll();
            movementOwner = body;
        }
        quietFacility = GameSettings.TouchContext && session != null && session.Object != null &&
            session.Object.IsValid && session.TouchFacilityHud && !session.InLobby;
        fighting = quietFacility && session.TouchFacilityCombat;
        RefreshContextButtons();
        RefreshCombatButtons();
        LayoutControls();
        RefreshGrenadeButton();
        bool ping = Manager.Instance != null && (Manager.Instance.IsCoop || Manager.Instance.IsTeamMode);
        if (!ping && pingButton.held) ReleaseAll();
        bool minimal = GameSettings.TouchContext && GameSettings.TouchProfile == 0;
        ShowContext(pingButton, pingButton.held || (ping && !(minimal && Manager.Instance.TouchRadarVisible)), "PING",
            QuietOpacity());
        // Out of the way while there's shooting to do
        float lastShot = body != null && body.OwnWeapon != null ? body.OwnWeapon.LastShotTime : -1f;
        ShowContext(emoteButton, emoteButton.held || (body != null && !body.IsDead && !body.IsDowned && !fighting && (lastShot < 0f || Time.time - lastShot > 3f)),
            "EMOTE", QuietOpacity());

        float unit = Screen.height / ReferenceHeight;  // Screen pixels per layout unit
        seen.Clear();
        // Decide before iterating touches. The SWAP finger can be processed first or last
        // on the frame the wheel opens or closes. Keep existing fingers with their owners.
        bool wheelCaptures = WheelOpen;
        if (!wheelCaptures && swapButton.held)
            foreach (Finger active in fingers.Values)
                if (active.button == swapButton && Time.unscaledTime - active.started >= WheelHold)
                {
                    wheelCaptures = true;
                    break;
                }

        bool boardCaptures = scoreButton.held;
        foreach (Touch touch in Touch.activeTouches)
        {
            int id = touch.touchId;
            Vector2 pos = touch.screenPosition;
            seen.Add(id);

            Finger finger;
            if (!fingers.TryGetValue(id, out finger))
            {
                // Only new touches are picked up, so the tap that closed the pause menu doesn't shoot
                if (touch.phase != TouchPhase.Began || wheelCaptures) continue;
                finger = boardCaptures || scoreButton.held
                    ? new Finger { owner = Owner.Board, origin = pos, last = pos }
                    : Assign(id, pos, unit);
                fingers[id] = finger;
            }

            if (MenuDialog.IsOpen || OptionPicker.Showing || Pause.paused || GameInput.LookCaptured) { ReleaseAll(); return; }
            Vector2 delta = pos - finger.last;
            finger.last = pos;

            if (finger.owner == Owner.Board && touch.phase == TouchPhase.Ended && scoreButton.held)
            {
                Vector2 drag = (pos - finger.origin) / unit;
                if (drag.sqrMagnitude < 45f * 45f) SetToggle(scoreButton, false);
                else if (Manager.Instance != null)
                {
                    float travel = Mathf.Abs(drag.x) > Mathf.Abs(drag.y) ? -drag.x : drag.y;
                    Manager.Instance.SwipeLiveBoard(travel > 0f ? 1 : -1);
                }
            }
            // A quick tap pins the live scores. A hold remains a momentary peek.
            if (finger.button == scoreButton && (touch.phase == TouchPhase.Canceled ||
                (touch.phase == TouchPhase.Ended && Time.unscaledTime - finger.started >= .3f)))
                SetToggle(scoreButton, false);
            else if (finger.button == scoreButton && touch.phase == TouchPhase.Ended && scoreButton.held && locked)
                ResetStick();
            if (!boardCaptures && !scoreButton.held && !wheelCaptures && touch.phase != TouchPhase.Canceled &&
                (finger.owner == Owner.Radar || finger.owner == Owner.WeaponName || finger.owner == Owner.Ammo))
                HudGesture(finger, pos, unit, touch.phase == TouchPhase.Ended);
            if (finger.button == swapButton && touch.phase != TouchPhase.Canceled)
                UpdateSwap(finger, pos, unit, touch.phase == TouchPhase.Ended);
            if (touch.phase != TouchPhase.Canceled && !wheelCaptures)
                MovementGesture(finger, pos, unit, touch.phase == TouchPhase.Ended);
            if (finger.owner == Owner.Stick)
            {
                MoveStick(pos, unit);
                if (touch.phase == TouchPhase.Ended && lockArmed && CombatActive && body != null && !body.IsDead && !body.IsDowned)
                {
                    stickFinger = -1;
                    locked = true;
                    MoveValue = Vector2.up;
                    stickKnob.anchoredPosition = Vector2.up * StickRadius;
                    runHint.text = "TAP TO STOP";
                }
            }
            else if (finger.owner == Owner.Look || (finger.button != null && finger.button.look))
            {
                LookDelta += delta / unit * LookScale;
            }

            if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled) Release(id);
        }

        ReleaseMissingFingers();
        if (CombatActive && sprinting && GameSettings.TouchHop && body != null && !body.IsSliding && !SlideJump &&
            !jumpButton.held && !crouchButton.held && !aimButton.held && Time.unscaledTime >= nextObstacleCheck)
        {
            nextObstacleCheck = Time.unscaledTime + .08f;
            if (body.TouchObstacleAhead(MoveValue))
            {
                jumpButton.pressFrame = Time.frameCount;
                nextObstacleCheck = Time.unscaledTime + .65f;
            }
        }

        // Aim is turned off when changing weapon, since the new weapon starts unscoped
        if (WheelOpen || boardCaptures || scoreButton.held || GameInput.Blocked) GyroLook = LookDelta = Vector2.zero;
        if (aimButton.held && aimButton.toggle && (WasPressed(GameInput.WeaponNext) || RequestedSlot >= 0)) SetToggle(aimButton, false);
    }

    private void StopGyro()
    {
        if (ownedGyro != null && ownedGyro.added && ownedGyro.enabled) InputSystem.DisableDevice(ownedGyro);
        ownedGyro = null;
        GyroLook = Vector2.zero;
    }

    private void UpdateGyro(bool active)
    {
        var sensor = UnityEngine.InputSystem.Gyroscope.current;
        if (ownedGyro != null && ownedGyro != sensor) StopGyro();
        if (!active || sensor == null) { StopGyro(); return; }
        if (!sensor.enabled)
        {
            InputSystem.EnableDevice(sensor);
            ownedGyro = sensor;
        }
        Vector3 rate = sensor.angularVelocity.ReadValue();
        Vector2 axes = new Vector2(-rate.y, rate.x);
        float fine = GameSettings.TouchAdaptive ? Mathf.Lerp(.72f, 1f, Mathf.InverseLerp(.02f, .35f, axes.magnitude)) : 1f;
        GyroLook = axes.sqrMagnitude < .0001f || WheelOpen ? Vector2.zero :
            axes * (Mathf.Rad2Deg * Mathf.Min(.05f, Time.unscaledDeltaTime) * GameSettings.TouchGyroScale * fine);
    }

    // Only secondary controls dim. Keep hit areas, user opacity and essential
    // actions (fire, reload, revive and objective interactions) independent.
    private bool quietFacility, fighting;

    private float QuietOpacity()
    {
        if (!GameSettings.TouchContext) return 1f;
        bool aiming = aimButton.held || (movementOwner != null && movementOwner.OwnWeapon != null && movementOwner.OwnWeapon.isAiming);
        if (quietFacility) return fighting || aiming ? .32f : MoveValue.sqrMagnitude > .25f ? .52f : .72f;
        return aiming ? .42f : MoveValue.sqrMagnitude > .25f ? .7f : 1f;
    }

    private void RefreshCombatButtons()
    {
        Player local = Player.Local;
        Manager m = Manager.Instance;
        bool valid = local != null && local.Object != null && local.Object.IsValid &&
            m != null && m.Object != null && m.Object.IsValid;
        bool context = valid && GameSettings.TouchContext;
        bool minimal = context && GameSettings.TouchProfile == 0 && !m.InRange && HudFeedback.TouchPanelAvailable && CombatActive;
        float quiet = QuietOpacity();
        Weapon w = valid ? local.OwnWeapon : null;
        if (aimButton.toggle == GameSettings.TouchHoldAim)
        {
            SetToggle(aimButton, false);
            aimButton.toggle = !GameSettings.TouchHoldAim;
        }
        if (valid && local.IsDead && aimButton.held) SetToggle(aimButton, false);
        ShowContext(leftFire, GameSettings.TouchLeftFire, "FIRE");
        if (quietFacility || scoreButton.fade != null)
        {
            ShowContext(scoreButton, true, "SCORE", quietFacility ? quiet : 1f);
            ShowContext(pauseButton, true, "II", quietFacility ? Mathf.Max(.5f, quiet) : 1f);
        }
        bool dash = context && !local.IsGrounded && local.DashEnabled && local.SharedDashReady;
        bool spent = context && !local.IsGrounded && local.AirDashTick != 0;
        float movement = quietFacility ? Mathf.Max(.65f, quiet) : 1f;
        ShowContext(jumpButton, true, dash ? "DASH" : "JUMP", spent ? .42f : dash ? 1f : movement);
        bool slide = context && sprinting && local.IsGrounded;
        ShowContext(crouchButton, true, slide ? "SLIDE" : "CROUCH", slide ? 1f : movement);
        ShowContext(swapButton, swapButton.held || !context || (!minimal && !m.IsGunGame && !local.IsDowned),
            "SWAP", swapButton.held ? 1f : quiet);
        ShowContext(grenadeButton, grenadeButton.held || !context || (!local.IsDowned && (w == null || !w.Unarmed)),
            "NADE", grenadeButton.held ? 1f : quiet);
        ShowContext(reloadButton, reloadButton.held || !context || w == null ||
            (!minimal && !local.IsDowned && !w.Unarmed && (w.TouchEmpty || w.EnergyFraction <= .33f || w.ReloadProgress >= 0f)), "RELOAD");
        bool revive = context && m.IsCoop && !local.IsDead && !local.IsDowned && local.HasDownedAllyInRange();
        bool able = context && !local.IsDead && !local.IsDowned;
        if (!able || grabOwner != local) grabUntil = 0f;
        grabOwner = local;
        if (able && !revive && CanReach(local, m)) grabUntil = Time.unscaledTime + .18f;
        bool nearby = !context || grabButton.held || revive || (w != null && w.Unarmed) ||
            (able && Time.unscaledTime < grabUntil);
        ShowContext(grabButton, nearby, revive ? "REVIVE" : context && m.IsCoop ? "SHOVE" : "GRAB");
    }

    private static bool CanReach(Player local, Manager m)
    {
        Vector3 origin = local.transform.position;
        float yaw = local.transform.eulerAngles.y;
        if (m.IsCoop)
        {
            foreach (InfectedDrone d in InfectedDrone.All)
            {
                if (d == null || d.IsDead || d.Runner != local.Runner) continue;
                if (d.Latched && d.LatchedTo == local.Owner) return true;
                Vector3 center = d.transform.position + Vector3.up;
                if (SnatchRules.InReach(origin, yaw, center) &&
                    !Physics.Linecast(local.EyePosition, center + Vector3.up * .5f, Player.WorldMask, QueryTriggerInteraction.Ignore))
                    return true;
            }
            return false;
        }
        foreach (Player p in Player.All)
            if (p != null && p != local && p.Object != null && p.Object.IsValid && p.Runner == local.Runner &&
                !p.IsDead && SnatchRules.InReach(origin, yaw, p.transform.position) && m.AreEnemies(local.ActorId, p.ActorId) &&
                !Physics.Linecast(local.EyePosition, p.EyePosition, Player.WorldMask, QueryTriggerInteraction.Ignore)) return true;
        return false;
    }

    private static readonly Vector2[] Directions = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };

    private void UpdateSwap(Finger finger, Vector2 pos, float unit, bool ended)
    {
        if (!WheelOpen && Time.unscaledTime - finger.started < WheelHold)
        {
            if (ended) swapButton.pressFrame = Time.frameCount;
            return;
        }
        Weapon weapon = Player.Local != null ? Player.Local.OwnWeapon : null;
        if (weapon == null || weapon.loadout == null || weapon.loadout.Length == 0) return;
        if (wheel == null)
        {
            wheel = NewCircle("Weapon wheel", root, 220f, new Color(.04f, .09f, .16f, .93f));
            wheel.anchorMin = wheel.anchorMax = Vector2.zero;
            wheelHighlight = UITheme.NewImage("Selection", wheel, UITheme.Reward, 18f);
            wheelHighlight.raycastTarget = false;
            UITheme.Place(wheelHighlight.rectTransform, Vector2.one * .5f, Vector2.zero, new Vector2(168f, 74f));
            wheelHint = UITheme.NewText("Gesture", wheel, 17, Color.white, TextAnchor.MiddleCenter);
            wheelHint.raycastTarget = false;
            UITheme.Place(wheelHint.rectTransform, Vector2.one * .5f, Vector2.zero, new Vector2(150f, 62f));
            for (int i = 0; i < choices.Length; i++)
            {
                Text text = UITheme.NewText("Form", wheel, 23, Color.white, TextAnchor.MiddleCenter);
                UITheme.Place(text.rectTransform, Vector2.one * .5f, Directions[i] * 131f, new Vector2(166f, 78f));
                text.resizeTextForBestFit = true;
                text.resizeTextMinSize = 14;
                text.resizeTextMaxSize = 23;
                text.raycastTarget = false;
                choices[i] = text;
            }
            wheel.gameObject.SetActive(false);
        }
        if (!WheelOpen)
        {
            wheel.gameObject.SetActive(true);
            selected = -2;
            Rect safe = Screen.safeArea;
            wheel.anchoredPosition = new Vector2(Mathf.Clamp(finger.origin.x / unit, safe.xMin / unit + 220f, safe.xMax / unit - 220f),
                Mathf.Clamp(finger.origin.y / unit, safe.yMin / unit + 220f, safe.yMax / unit - 220f));
            for (int i = 0; i < choices.Length; i++)
                choices[i].text = i < weapon.loadout.Length && weapon.loadout[i] != null ? weapon.loadout[i].gunName : "";
        }
        int next = HudRules.WheelSlot((pos - finger.origin) / unit);
        if (next >= weapon.loadout.Length || (next >= 0 && weapon.loadout[next] == null)) next = -1;
        if (next != selected)
        {
            selected = next;
            if (selected >= 0) MobileHaptics.Wheel();
            wheelHighlight.gameObject.SetActive(selected >= 0);
            if (selected >= 0) wheelHighlight.rectTransform.anchoredPosition = Directions[selected] * 131f;
            wheelHint.text = selected < 0 ? "SLIDE TO PICK" : "RELEASE TO EQUIP";
            for (int i = 0; i < choices.Length; i++)
                choices[i].color = i == selected ? UITheme.AccentInk : Color.white;
        }
        if (ended && selected >= 0 && selected < weapon.loadout.Length && weapon.loadout[selected] != null)
        {
            requested = selected;
            requestFrame = Time.frameCount;
        }
    }

    private void RefreshContextButtons()
    {
        Manager m = Manager.Instance;
        bool valid = m != null && m.Object != null && m.Object.IsValid;
        bool coop = valid && m.IsCoop;
        Player local = Player.Local;
        bool able = local != null && !local.IsDead && !local.IsDowned;
        // A hidden SHOP must also release its hit area, without falling back to UPGRADE.
        bool offer = coop && able && !m.HideWorkshopAction;
        bool interact = offer && m.LocalOutbreakActionLabel != null;
        bool upgrade = offer && !interact && m.LocalUpgradeAvailable;
        ShowContext(interactButton, interact || upgrade, upgrade ? "UPGRADE" : interact ? m.TouchAction : "USE");
        ShowContext(readyButton, valid && (m.InLobby || m.CanReadyForCoop),
            valid && (m.InLobby ? m.LocalReady : m.LocalCoopReady) ? "WAIT" : "READY");
        ShowContext(toolsButton, valid && (m.InRange || (coop && !m.InLobby && (m.CanOpenSquadTools || m.CanOpenFacilityMap || m.CanOpenRunJournal))), "TOOLS", quietFacility ? QuietOpacity() : 1f);
        ShowContext(startButton, valid && m.CanForceStart, "START");
    }

    private void ShowContext(TouchButton button, bool show, string label, float opacity = 1f)
    {
        // A fading control must stop intercepting look drags immediately.
        button.visible = show;
        GameObject go = button.image.gameObject;
        if (!show && !go.activeSelf) return;
        if (button.fade == null)
        {
            button.fade = go.AddComponent<CanvasGroup>();
            button.fade.alpha = go.activeSelf && show ? opacity : 0f;
        }
        if (show && !go.activeSelf) go.SetActive(true);
        if (show && button.text.text != label) button.text.text = label;
        bool bright = quietFacility && (button.held || Time.unscaledTime < button.brightUntil);
        float target = show ? (bright ? 1f : opacity) : 0f;
        if (button.fade.alpha != target)
            button.fade.alpha = Mathf.MoveTowards(button.fade.alpha, target, Time.unscaledDeltaTime * 9f);
        if (!show && button.fade.alpha <= 0f) go.SetActive(false);
    }

    private void OpenTools()
    {
        Manager m = Manager.Instance;
        if (m == null || MenuDialog.IsOpen) return;
        MenuDialog dialog = MenuDialog.Open(m.InRange ? "RANGE TOOLS" : "OUTBREAK TOOLS", "", null, UITheme.ButtonStyle.Primary, null, "CLOSE", null, 560f);
        void OpenNext(System.Action action)
        {
            dialog.Close();
            StartCoroutine(OpenToolNextFrame(action));
        }
        if (m.InRange)
        {
            UITheme.NewButton(dialog.Content, "TUNE TOUCH AIM", UITheme.ButtonStyle.Secondary, () => OpenNext(() => OpenTouchTuning(m)), 22, 60f);
            UITheme.NewButton(dialog.Content, $"TARGET DISTANCE · {m.TargetDistance} m", UITheme.ButtonStyle.Secondary, () => OpenNext(m.CycleRangeDistance), 22, 60f);
            UITheme.NewButton(dialog.Content, "TOGGLE TARGET MOTION", UITheme.ButtonStyle.Secondary, () => OpenNext(m.ToggleRangeMotion), 22, 60f);
            if (m.FreeRange) UITheme.NewButton(dialog.Content, "OPTIONAL DRILLS", UITheme.ButtonStyle.Secondary, () => OpenNext(m.OpenRangePrompt), 22, 60f);
            UITheme.NewButton(dialog.Content, "REPLAY TUTORIAL", UITheme.ButtonStyle.Secondary, () => OpenNext(m.ReplayRangeTutorial), 22, 60f);
            UITheme.NewButton(dialog.Content, "TRY A MATCH", UITheme.ButtonStyle.Primary, () => OpenNext(m.StartRangeMatch), 22, 60f);
            return;
        }
        if (m.CanOpenFacilityMap) UITheme.NewButton(dialog.Content, "FACILITY MAP", UITheme.ButtonStyle.Secondary, () => OpenNext(m.OpenFacilityMap), 22, 60f);
        if (m.CanOpenRunJournal) UITheme.NewButton(dialog.Content, "FIELD JOURNAL", UITheme.ButtonStyle.Secondary, () => OpenNext(m.OpenRunJournal), 22, 60f);
        if (m.CanOpenSquadTools) UITheme.NewButton(dialog.Content, "SQUAD COMMAND", UITheme.ButtonStyle.Secondary, () => OpenNext(m.OpenSquadTools), 22, 60f);
    }

    private void OpenTouchTuning(Manager m)
    {
        if (m == null || !m.InRange || MenuDialog.IsOpen) return;
        MenuDialog panel = MenuDialog.Open("TOUCH AIM", m.TouchAccuracy, null, UITheme.ButtonStyle.Primary, null, "DONE", null, 760f);
        Button assist = null;
        string Label() => "ASSIST   ·   " + GameSettings.TouchAssistNames[GameSettings.TouchAssist];
        assist = UITheme.NewButton(panel.Content, Label(), UITheme.ButtonStyle.Secondary, () =>
        {
            GameSettings.TouchAssist = (GameSettings.TouchAssist + 1) % GameSettings.TouchAssistNames.Length;
            UITheme.SetLabel(assist, Label());
        }, 22, 56f);
        string Percent(float v) => $"{v * 100f:0}%";
        UITheme.NewSlider(UITheme.NewSettingRow(panel.Content, "HIP", null), .4f, 2f, false,
            GameSettings.TouchHip, Percent, v => GameSettings.TouchHip = v, false);
        UITheme.NewSlider(UITheme.NewSettingRow(panel.Content, "ADS", null), .3f, 1.6f, false,
            GameSettings.TouchAds, Percent, v => GameSettings.TouchAds = v, false);
        UITheme.NewButton(panel.Content, "RESET STATS AND RESUME", UITheme.ButtonStyle.Secondary, () =>
        {
            if (m != null) m.ResetTouchShots();
            panel.Close();
        }, 22, 56f);
    }

    private System.Collections.IEnumerator OpenToolNextFrame(System.Action action)
    {
        yield return null;
        if (!MenuDialog.IsOpen && !Pause.paused) action();
    }

    // Three screen-space regions bound the live controls without adding every button
    // to the marker solver's Cartesian search. Rebuild once per rendered frame.
    private readonly Rect[] thumbZones = new Rect[3];
    private int zoneFrame = -1;

    internal static void ReserveControls(List<Rect> exclusions, RectTransform layer, Camera camera)
    {
        if (!UsingTouch || !instance.canvas.enabled) return;
        if (instance.zoneFrame != Time.frameCount) instance.MeasureControls();
        foreach (Rect zone in instance.thumbZones)
        {
            if (zone.width <= 0f) continue;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, zone.min, camera, out Vector2 lo) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(layer, zone.max, camera, out Vector2 hi)) continue;
            exclusions.Add(new Rect(lo - layer.rect.center, hi - lo));
        }
    }

    private void MeasureControls()
    {
        zoneFrame = Time.frameCount;
        System.Array.Clear(thumbZones, 0, thumbZones.Length);
        void Include(int group, RectTransform control)
        {
            Vector2 center = RectTransformUtility.WorldToScreenPoint(null, control.position);
            Vector2 half = control.rect.size * (.54f * control.lossyScale.x);
            Rect old = thumbZones[group];
            Vector2 lo = center - half, hi = center + half;
            if (old.width > 0f)
            {
                lo = Vector2.Min(lo, old.min);
                hi = Vector2.Max(hi, old.max);
            }
            thumbZones[group] = new Rect(lo, hi - lo);
        }
        Include(0, stickBase);
        foreach (TouchButton b in buttons)
        {
            if (!b.image.gameObject.activeSelf || b == scoreButton || b == pauseButton) continue;
            Include(b == leftFire ? 0 : b.anchor.x == 1f ? 1 : 2, b.image.rectTransform);
        }
    }

    private void LayoutControls()
    {
        float unit = Screen.height / ReferenceHeight;
        if (unit <= 0f) return;
        Rect safe = Screen.safeArea;
        float density = HudRules.TouchDensity(safe.width, safe.height);
        float size = density * GameSettings.TouchSize;
        float opacity = GameSettings.TouchOpacity;
        if (!Mathf.Approximately(controlOpacity.alpha, opacity)) controlOpacity.alpha = opacity;
        bool changed = safe != layoutSafe || !Mathf.Approximately(unit, layoutUnit) || !Mathf.Approximately(size, layoutSize);
        bool edited = layoutRevision != GameSettings.TouchLayoutRevision;
        if (changed || edited) offsetFraction = LayoutFraction(GameSettings.TouchSize);
        if (changed)
        {
            ReleaseAll();
            layoutSafe = safe; layoutUnit = unit; layoutSize = size;
            float stickScale = Mathf.Max(.7f, size);
            stickBase.localScale = new Vector3(stickScale, stickScale, 1f);
            ResetStick();
        }
        if (!changed && edited && stickFinger < 0) ResetStick();
        float hudUnit = unit;
        Rect score = default;
        Manager m = Manager.Instance;
        if (m != null && m.Hud != null)
        {
            Canvas hudCanvas = m.Hud.GetComponentInParent<Canvas>();
            if (hudCanvas != null) hudUnit = hudCanvas.rootCanvas.scaleFactor;
            score = m.TouchScoreBounds;
        }
        // The score strip can move independently of the touch editor or safe area.
        if (!changed && !edited && score == layoutScore && Mathf.Approximately(hudUnit, layoutHudUnit)) return;
        layoutRevision = GameSettings.TouchLayoutRevision;
        layoutScore = score;
        layoutHudUnit = hudUnit;
        foreach (TouchButton b in buttons)
        {
            bool besideScore = b == pauseButton || b == scoreButton;
            if (!changed && !edited && !besideScore) continue;
            float radius = b.radius * size;
            Vector2 offset = Vector2.zero;
            if (besideScore)
            {
                float side = b == pauseButton ? 1f : -1f;
                offset.x = side * (HudRules.TopButtonOffset(UITheme.TimerSize.x, UITheme.ScoreSideWidth, 0f, 12f) * hudUnit / unit + radius);
                offset.y = -Mathf.Max(70f, radius + 12f);
                if (score.width > 0f && score.height > 0f)
                {
                    offset.x = ((b == pauseButton ? score.xMax : score.xMin) - safe.center.x) / unit + side * (radius + 12f);
                    offset.y = (score.center.y - safe.yMax) / unit;
                }
            }
            else
            {
                offset = (b.offset + GameSettings.TouchOffset(b.label) * offsetFraction) * density;
                if (b == interactButton || b == readyButton || b == toolsButton || b == startButton)
                    offset.y = Mathf.Max(offset.y, PanelClearance(safe, unit, radius));
            }
            Vector2 center = HudRules.TouchCenter(safe, b.anchor, offset, unit, radius);
            RectTransform rect = b.image.rectTransform;
            rect.anchorMin = rect.anchorMax = Vector2.zero;
            rect.anchoredPosition = center / unit;
            rect.sizeDelta = Vector2.one * radius * 2f;
            b.text.fontSize = Mathf.RoundToInt(Mathf.Clamp(radius * 0.4f, 15f, 30f));
        }
    }

    private Finger Assign(int id, Vector2 pos, float unit)
    {
        Finger finger = new Finger { last = pos, owner = Owner.Look };

        foreach (TouchButton b in buttons)
        {
            if (!b.visible || !b.image.gameObject.activeSelf) continue;
            Vector2 center = RectTransformUtility.WorldToScreenPoint(null, b.image.rectTransform.position);
            // A little larger than drawn, so near misses still count
            if (Vector2.Distance(pos, center) <= b.image.rectTransform.rect.width * 0.5f * unit * 1.08f)
            {
                finger.owner = Owner.Button;
                if (b.held && !b.toggle) return finger;
                finger.button = b;
                finger.origin = pos;
                finger.started = Time.unscaledTime;
                Press(b);
                if (b == jumpButton && GameSettings.TouchSwipe && CombatActive && Player.Local != null &&
                    Player.Local.IsLocal && Player.Local.CanSwipeDash)
                {
                    // Give an airborne swipe a short window to choose its direction.
                    finger.pendingDash = true;
                    b.pressFrame = -1;
                }
                return finger;
            }
        }

        Manager manager = Manager.Instance;
        if (manager != null && manager.TouchRadarHit(pos))
        {
            finger.owner = Owner.Radar;
            finger.origin = pos;
            finger.started = Time.unscaledTime;
            return finger;
        }
        if (CombatActive && HudFeedback.TouchAmmoPanel(pos, out bool weaponName))
        {
            finger.owner = weaponName ? Owner.WeaponName : Owner.Ammo;
            finger.origin = pos;
            finger.started = Time.unscaledTime;
            return finger;
        }

        Rect safe = Screen.safeArea;
        if (stickFinger < 0 && safe.Contains(pos) && InStickZone(pos, safe, unit))
        {
            finger.owner = Owner.Stick;
            if (locked) ResetStick();
            stickFinger = id;
            float radius = StickRadius * Mathf.Max(.7f, layoutSize) * unit;
            stickOrigin = new Vector2(Mathf.Clamp(pos.x, safe.xMin + radius, safe.xMax - radius),
                Mathf.Clamp(pos.y, safe.yMin + radius, safe.yMax - radius));
            // Lift only the visual base. A low first touch must still produce zero movement.
            Vector2 visual = stickOrigin / unit;
            visual.y = Mathf.Max(visual.y, safe.yMin / unit + PanelClearance(safe, unit, radius / unit));
            stickBase.anchoredPosition = visual;
            MoveStick(pos, unit);
        }

        return finger;
    }

    private void HudGesture(Finger finger, Vector2 pos, float unit, bool ended)
    {
        if (finger.swiped) return;
        Manager m = Manager.Instance;
        float age = Time.unscaledTime - finger.started;
        if (m == null || (pos - finger.origin).sqrMagnitude > 40f * 40f * unit * unit)
        {
            finger.swiped = true;
            return;
        }
        if (finger.owner == Owner.Radar)
        {
            if (!m.TouchRadarHit(pos)) return;
            if (age >= .4f)
            {
                finger.swiped = true;
                lastRadarTap = -1f;
                m.PingTouchRadar(pos);
            }
            else if (ended)
            {
                if (Time.unscaledTime - lastRadarTap <= .32f && Vector2.Distance(pos, radarTapPoint) <= 84f * unit)
                {
                    lastRadarTap = -1f;
                    m.ToggleTouchRadar();
                }
                else
                {
                    radarTapPoint = pos;
                    lastRadarTap = Time.unscaledTime;
                }
            }
            return;
        }
        if (!ended || age > .35f || !CombatActive || !HudFeedback.TouchAmmoPanel(pos, out bool name) ||
            name != (finger.owner == Owner.WeaponName) || Player.Local == null || Player.Local.IsDead || Player.Local.IsDowned) return;
        if (name)
        {
            if (!m.IsGunGame) swapButton.pressFrame = Time.frameCount;
        }
        else reloadButton.pressFrame = Time.frameCount;
    }

    private bool InStickZone(Vector2 pos, Rect safe, float unit)
    {
        // Move the floating start area by the same distance as the resting stick.
        // Include the entire disc even when the safe area clips the floating zone.
        Vector2 center = stickBase.anchoredPosition * unit;
        float scale = Mathf.Max(.7f, layoutSize);
        float radius = StickRadius * scale * unit;
        if ((pos - center).sqrMagnitude <= radius * radius) return true;
        Vector2 home = StickCenter(safe, unit, scale, Vector2.zero);
        Vector2 relative = pos - (center - home) - safe.min;
        return relative.x >= 0f && relative.x < safe.width * .31f &&
            relative.y > safe.height * .14f && relative.y < safe.height * .46f;
    }

    private void MovementGesture(Finger finger, Vector2 pos, float unit, bool ended)
    {
        if (finger.swiped || (finger.button != crouchButton && !finger.pendingDash) ||
            !GameSettings.TouchSwipe || !CombatActive) return;
        Vector2 drag = (pos - finger.origin) / (unit * Mathf.Max(.7f, layoutSize));
        if (finger.button == crouchButton && drag.y > 65f && drag.y > Mathf.Abs(drag.x) &&
            (sprinting || (Player.Local != null && Player.Local.IsSliding)))
        {
            slideJumpFrame = Time.frameCount;
            finger.swiped = true;
        }
        if (!finger.pendingDash) return;
        if (drag.sqrMagnitude >= 48f * 48f)
        {
            swipe = drag.normalized;
            swipeFrame = Time.frameCount;
        }
        else if (!ended && Time.unscaledTime - finger.started < .13f) return;
        jumpButton.pressFrame = Time.frameCount;
        finger.pendingDash = false;
    }

    private void MoveStick(Vector2 pos, float unit)
    {
        Vector2 offset = (pos - stickOrigin) / (unit * Mathf.Max(.7f, layoutSize));   // In layout units
        Vector2 clamped = Vector2.ClampMagnitude(offset, StickRadius);
        stickKnob.anchoredPosition = clamped;

        Vector2 move = clamped / StickRadius;
        // A small dead zone, so resting the thumb doesn't creep. Speed follows how far the stick is
        // pushed (Player moves slower for a smaller push), reaching full speed at 70% of the way out.
        float push = Mathf.InverseLerp(0.12f, 0.7f, move.magnitude);
        MoveValue = push <= 0f ? Vector2.zero : move.normalized * push;

        // Pushing well past the rim, mostly forward, sprints
        float threshold = GameSettings.TouchRun ? GameSettings.TouchSprint : 1.5f;
        sprinting = offset.y >= StickRadius * threshold && Mathf.Abs(offset.x) < offset.y;
        lockArmed = GameSettings.TouchLock && sprinting && offset.y >= StickRadius * Mathf.Max(1.8f, threshold + .35f);
        runHint.text = lockArmed ? "RELEASE TO LOCK" : "";
        stickKnobImage.color = lockArmed ? UITheme.Reward : sprinting ? On : Down;
    }

    private void ResetStick()
    {
        stickFinger = -1;
        sprinting = lockArmed = locked = false;
        if (runHint != null) runHint.text = "";
        MoveValue = Vector2.zero;
        stickBase.anchorMin = stickBase.anchorMax = Vector2.zero;
        float unit = Screen.height / ReferenceHeight;
        if (unit > 0f) stickBase.anchoredPosition = StickCenter(Screen.safeArea, unit, Mathf.Max(.7f, layoutSize), GameSettings.TouchOffset("STICK") * offsetFraction) / unit;
        stickKnob.anchoredPosition = Vector2.zero;
        stickKnobImage.color = Idle;
    }

    private void Press(TouchButton b)
    {
        if (quietFacility)
        {
            b.brightUntil = Time.unscaledTime + .45f;
            if (b.fade != null) b.fade.alpha = 1f;
        }
        if (b.onPress != null)
        {
            b.onPress();
            return;
        }

        if (b.toggle)
        {
            SetToggle(b, !b.held);
            return;
        }

        b.held = true;
        if (b != swapButton) b.pressFrame = Time.frameCount;
        b.image.color = Down;
    }

    private void SetToggle(TouchButton b, bool on)
    {
        if (b == scoreButton && on)
        {
            // Retire pending swaps entirely so releasing after the board closes cannot equip.
            releasedIds.Clear();
            foreach (var pair in fingers)
            {
                if (pair.Value.button == swapButton) releasedIds.Add(pair.Key);
                if (pair.Value.owner == Owner.WeaponName || pair.Value.owner == Owner.Ammo)
                    pair.Value.swiped = true;
            }
            foreach (int id in releasedIds) Release(id);
            swapButton.pressFrame = requestFrame = -1;
        }
        b.held = on;
        if (on) b.pressFrame = Time.frameCount;
        else b.releaseFrame = Time.frameCount;
        b.image.color = on ? On : Idle;
    }

    private void Release(int id)
    {
        Finger finger;
        if (!fingers.TryGetValue(id, out finger)) return;
        fingers.Remove(id);

        if (finger.owner == Owner.Stick && stickFinger == id) ResetStick();

        TouchButton b = finger.button;
        if (b == swapButton && WheelOpen) wheel.gameObject.SetActive(false);
        if (b != null && !b.toggle && b.onPress == null)
        {
            b.held = false;
            b.releaseFrame = Time.frameCount;
            b.image.color = Idle;
        }
    }

    // A dropped end event and an unrelated ended or ignored finger can leave
    // equal counts but different IDs. Release by identity even in that case.
    private void ReleaseMissingFingers()
    {
        if (fingers.Count == 0) return;
        releasedIds.Clear();
        foreach (int id in fingers.Keys) if (!seen.Contains(id)) releasedIds.Add(id);
        foreach (int id in releasedIds)
        {
            if (fingers[id].button == scoreButton) SetToggle(scoreButton, false);
            Release(id);
        }
    }

    private void ReleaseAll()
    {
        GyroLook = LookDelta = Vector2.zero;
        requestFrame = -1;
        grabUntil = 0f;
        lastRadarTap = -1f;
        if (fingers.Count != 0)
        {
            releasedIds.Clear();
            foreach (int id in fingers.Keys) releasedIds.Add(id);
            foreach (int id in releasedIds) Release(id);
        }
        foreach (TouchButton b in buttons) if (b.toggle && b.held) SetToggle(b, false);
        swipeFrame = slideJumpFrame = -1;
        if (stickFinger >= 0 || locked) ResetStick();
    }

    private static void OpenPauseMenu()
    {
        Pause pause = FindAnyObjectByType<Pause>();
        if (pause != null && !Pause.paused) pause.TogglePause();
    }

    #endregion
}
