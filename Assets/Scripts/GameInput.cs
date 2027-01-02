using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// All gameplay input, on Unity's Input System. Actions are created in code with keyboard/mouse
// and gamepad bindings, so there's no input asset to set up. Bindings for both devices can be
// changed in the settings menu; the changes are saved in PlayerPrefs. On phones and tablets the
// on-screen TouchControls are read here too.
public static class GameInput
{
    public const string KeyboardMouseGroup = "KeyboardMouse";
    public const string GamepadGroup = "Gamepad";
    private const string OverridesKey = "input.bindings";

    // Mouse delta is in pixels. The old input axes scaled it by 0.1, so keep that to make
    // existing sensitivity values feel the same.
    public const float MouseScale = 0.1f;

    public static InputActionMap Map { get; private set; }

    public static InputAction Move, Look, LookStick, Fire, Aim, Jump, AirDash, Sprint, Crouch, Slide, Reload, Grenade, Snatch;
    public static InputAction Weapon1, Weapon2, Weapon3, Weapon4, WeaponNext, WeaponPrev, WeaponScroll;
    public static InputAction Scoreboard, Chat, PauseMenu, Ready, Ping, Emote, MatchEmote;

    // Actions shown in the settings menu for rebinding, with their display names
    public static readonly List<KeyValuePair<string, InputAction>> Rebindable = new List<KeyValuePair<string, InputAction>>();
    // The controller bindings the settings can change: the actions above that have one, and stepping
    // through the gun forms (Pause stays on Start, so a menu can always be reached)
    public static readonly List<KeyValuePair<string, InputAction>> GamepadRebindable = new List<KeyValuePair<string, InputAction>>();

    private static bool initialized;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void Initialize()
    {
        if (initialized) return;
        initialized = true;

        Map = new InputActionMap("Gameplay");

        Move = Map.AddAction("Move", InputActionType.Value);
        Move.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w", KeyboardMouseGroup)
            .With("Down", "<Keyboard>/s", KeyboardMouseGroup)
            .With("Left", "<Keyboard>/a", KeyboardMouseGroup)
            .With("Right", "<Keyboard>/d", KeyboardMouseGroup);
        Move.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/upArrow", KeyboardMouseGroup)
            .With("Down", "<Keyboard>/downArrow", KeyboardMouseGroup)
            .With("Left", "<Keyboard>/leftArrow", KeyboardMouseGroup)
            .With("Right", "<Keyboard>/rightArrow", KeyboardMouseGroup);
        Move.AddBinding("<Gamepad>/leftStick", groups: GamepadGroup);

        Look = Map.AddAction("Look", InputActionType.Value);
        Look.AddBinding("<Mouse>/delta", groups: KeyboardMouseGroup);
        LookStick = Map.AddAction("LookStick", InputActionType.Value);
        LookStick.AddBinding("<Gamepad>/rightStick", groups: GamepadGroup);

        Fire = Button("Fire", "<Mouse>/leftButton", "<Gamepad>/rightTrigger");
        Aim = Button("Aim", "<Mouse>/rightButton", "<Gamepad>/leftTrigger");
        Jump = Button("Jump", "<Keyboard>/space", "<Gamepad>/buttonSouth");
        AirDash = Button("AirDash", "<Keyboard>/space", "<Gamepad>/buttonSouth");
        Jump.performed += DashPress;
        AirDash.performed += DashPress;
        Sprint = Button("Sprint", "<Keyboard>/leftShift", "<Gamepad>/leftStickPress");
        Sprint.AddBinding("<Keyboard>/rightShift", groups: KeyboardMouseGroup);
        // Crouch also slides while sprinting (PlayerInputData). In a browser, Ctrl+W closes the tab and a
        // web page can't stop it, so crouch is on C there; elsewhere on Ctrl, with C as well.
        Crouch = Button("Crouch", Browser.IsBrowser ? "<Keyboard>/c" : "<Keyboard>/leftCtrl", "<Gamepad>/buttonEast");
        // Reserve the desktop Ctrl slot on WebGL without binding Ctrl+W by default.
        Crouch.AddBinding(Browser.IsBrowser ? "" : "<Keyboard>/c", groups: KeyboardMouseGroup);
        // An extra slide-only button on a controller
        // Reserve a dormant slot for migrated slide-only keys. Reset clears its override.
        Slide = Button("Slide", "", "<Gamepad>/dpad/right");
        Reload = Button("Reload", "<Keyboard>/r", "<Gamepad>/buttonWest");
        Grenade = Button("Grenade", "<Keyboard>/g", "<Gamepad>/buttonNorth");
        Snatch = Button("Snatch", "<Keyboard>/e", "<Gamepad>/rightStickPress");
        Weapon1 = Button("Weapon1", "<Keyboard>/1", null);
        Weapon2 = Button("Weapon2", "<Keyboard>/2", null);
        Weapon3 = Button("Weapon3", "<Keyboard>/3", null);
        Weapon4 = Button("Weapon4", "<Keyboard>/4", null);
        WeaponNext = Button("WeaponNext", null, "<Gamepad>/rightShoulder");
        WeaponPrev = Button("WeaponPrev", null, "<Gamepad>/leftShoulder");
        WeaponScroll = Map.AddAction("WeaponScroll", InputActionType.Value);
        WeaponScroll.AddBinding("<Mouse>/scroll/y", groups: KeyboardMouseGroup);
        Scoreboard = Button("Scoreboard", "<Keyboard>/tab", "<Gamepad>/select");
        Chat = Button("Chat", "<Keyboard>/t", null);
        Chat.AddBinding("<Keyboard>/enter", groups: KeyboardMouseGroup);
        PauseMenu = Button("Pause", "<Keyboard>/escape", "<Gamepad>/start");
        // In a created room's lobby: ready to start, or not after all (Manager.Lobby.cs)
        Ready = Button("Ready", "<Keyboard>/f", "<Gamepad>/dpad/up");
        // Outbreak and team modes: mark what you're looking at for the squad or team (Manager.CoopPings.cs, Manager.TeamPings.cs)
        Ping = Button("Ping", "<Keyboard>/q", "<Gamepad>/dpad/left");
        Ping.AddBinding("<Mouse>/middleButton", groups: KeyboardMouseGroup);
        // A hand gesture (EmoteWheel), looks only. On a controller the lobby and the awards screen use the
        // right stick press (Snatch in a match), as the d-pad moves between the lobby's buttons; a match has its own.
        Emote = Button("Emote", "<Keyboard>/b", "<Gamepad>/rightStickPress");
        MatchEmote = Button("MatchEmote", null, "<Gamepad>/dpad/down");

        Rebindable.Add(new KeyValuePair<string, InputAction>("FIRE", Fire));
        Rebindable.Add(new KeyValuePair<string, InputAction>("AIM", Aim));
        Rebindable.Add(new KeyValuePair<string, InputAction>("RELOAD", Reload));
        Rebindable.Add(new KeyValuePair<string, InputAction>("GRENADE", Grenade));
        Rebindable.Add(new KeyValuePair<string, InputAction>("SNATCH / SHOVE", Snatch));
        Rebindable.Add(new KeyValuePair<string, InputAction>("JUMP", Jump));
        Rebindable.Add(new KeyValuePair<string, InputAction>("AIR DASH", AirDash));
        Rebindable.Add(new KeyValuePair<string, InputAction>("SPRINT", Sprint));
        Rebindable.Add(new KeyValuePair<string, InputAction>("CROUCH / SLIDE", Crouch));
        Rebindable.Add(new KeyValuePair<string, InputAction>("WEAPON 1", Weapon1));
        Rebindable.Add(new KeyValuePair<string, InputAction>("WEAPON 2", Weapon2));
        Rebindable.Add(new KeyValuePair<string, InputAction>("WEAPON 3", Weapon3));
        Rebindable.Add(new KeyValuePair<string, InputAction>("WEAPON 4", Weapon4));
        Rebindable.Add(new KeyValuePair<string, InputAction>("SCOREBOARD", Scoreboard));
        Rebindable.Add(new KeyValuePair<string, InputAction>("CHAT", Chat));
        Rebindable.Add(new KeyValuePair<string, InputAction>("READY (LOBBY)", Ready));
        Rebindable.Add(new KeyValuePair<string, InputAction>("PING (OUTBREAK / TEAMS)", Ping));
        Rebindable.Add(new KeyValuePair<string, InputAction>("EMOTE", Emote));

        foreach (KeyValuePair<string, InputAction> entry in Rebindable)
        {
            if (GamepadBindingIndex(entry.Value) >= 0)
                GamepadRebindable.Add(entry.Value == Emote ? new KeyValuePair<string, InputAction>("EMOTE (LOBBY / AWARDS)", Emote) : entry);
        }
        GamepadRebindable.Add(new KeyValuePair<string, InputAction>("EMOTE (IN MATCHES)", MatchEmote));
        GamepadRebindable.Add(new KeyValuePair<string, InputAction>("NEXT FORM", WeaponNext));
        GamepadRebindable.Add(new KeyValuePair<string, InputAction>("PREVIOUS FORM", WeaponPrev));

        LoadBindings();
        Map.Enable();
    }

    private static InputAction Button(string name, string keyboardMouse, string gamepad)
    {
        InputAction action = Map.AddAction(name, InputActionType.Button);
        if (keyboardMouse != null) action.AddBinding(keyboardMouse, groups: KeyboardMouseGroup);
        if (gamepad != null) action.AddBinding(gamepad, groups: GamepadGroup);
        return action;
    }

    #region Reading input

    // Gameplay input is ignored while paused, typing in chat or changing a key binding, and on touch
    // or a controller while a dialog is up (its buttons take the taps and A / B presses)
    public static bool Blocked => NetworkSession.MobileInputSuspended || Pause.paused || ChatUI.IsTyping || IsRebinding
        || ((TouchControls.UsingTouch || MenuNavigation.UsingGamepad) && MenuDialog.IsOpen)
        || (TouchControls.UsingTouch && (OptionPicker.Showing || LookCaptured));
    internal static bool ConflictPending { get; set; }
    public static bool IsRebinding { get; set; }

    public static Vector2 MoveValue => Blocked ? Vector2.zero : Vector2.ClampMagnitude(Move.ReadValue<Vector2>() + TouchControls.MoveValue, 1f);

    // Mouse (or touch drag) look in the same units as the old "Mouse X"/"Mouse Y" axes
    // True while the Outbreak ping wheel is up: the mouse and the stick pick a callout instead of turning the view
    public static bool LookCaptured;
    public static Vector2 MouseLookValue => Blocked || LookCaptured ? Vector2.zero : Look.ReadValue<Vector2>() * MouseScale + TouchControls.LookDelta;
    public static Vector2 StickLookValue => Blocked || LookCaptured ? Vector2.zero : LookStick.ReadValue<Vector2>();

    // Follow Jump independently on each device until that device gets a dash override.
    // Inspect the control at press time so a quick tap released in the same frame still works.
    private static int dashFrame = -1;

    internal static bool DashFollowsJump(int index) =>
        index >= 0 && AirDash.bindings[index].overridePath == null;

    private static void DashPress(InputAction.CallbackContext context)
    {
        int index = context.control.device is Gamepad ? GamepadBindingIndex(AirDash) : KeyboardBindingIndex(AirDash);
        if (context.action == (DashFollowsJump(index) ? Jump : AirDash)) dashFrame = Time.frameCount;
    }

    internal static bool AirDashPressed => !Blocked && (dashFrame == Time.frameCount || TouchControls.WasPressed(Jump));

    public static bool Held(InputAction action) => !Blocked && (action.IsPressed() || TouchControls.IsHeld(action));
    public static bool Pressed(InputAction action) => !Blocked && (action.WasPressedThisFrame() || TouchControls.WasPressed(action));
    public static bool Released(InputAction action) => action.WasReleasedThisFrame() || TouchControls.WasReleased(action);

    // Whether the player wants to sprint: the sprint button held, or switched on by a press when sprint
    // is set to toggle (GameSettings.ToggleSprint). A controller's stick click always toggles, as
    // holding a stick in while steering with it is awkward. A toggled sprint switches off when the
    // player stops moving forwards, or with another press. Read every frame (InputCollector.Update),
    // so no press is missed.
    public static bool SprintWanted
    {
        get
        {
            UpdateSprintToggle();
            return sprintToggled || Held(Sprint);
        }
    }

    private static bool sprintToggled;
    private static int sprintToggleFrame = -1;

    private static void UpdateSprintToggle()
    {
        if (sprintToggleFrame == Time.frameCount) return;
        sprintToggleFrame = Time.frameCount;
        if (Pressed(Sprint) && (GameSettings.ToggleSprint || FromGamepad(Sprint))) sprintToggled = !sprintToggled;
        if (MoveValue.y <= 0.1f) sprintToggled = false;
    }

    // Pause works while paused (to unpause), but not while typing in chat: there Escape closes the chat
    public static bool PausePressed
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            // In a browser, Escape always releases the mouse, and the game pauses when that happens
            // (see Player.PauseWhenBrowserReleasesMouse). Here Escape only resumes, so the two can't fight.
            // While the mouse isn't locked (touch controls, or a browser that refused the lock) there's
            // nothing to release, so there Escape pauses too.
            // A controller's Start button isn't Escape, so it pauses as anywhere else.
            if (!Pause.paused && Browser.IsPointerLocked && !TouchControls.UsingTouch && !FromGamepad(PauseMenu)) return false;
#endif
            return !IsRebinding && !ChatUI.IsTyping && ChatUI.ClosedFrame != Time.frameCount && !GamepadKeyboard.Showing && PauseMenu.WasPressedThisFrame();
        }
    }

    // The action's last press came from a controller rather than the keyboard
    internal static bool FromGamepad(InputAction action)
    {
        InputControl control = action.activeControl;
        return control != null && control.device is Gamepad;
    }

    // +1 next weapon, -1 previous, 0 none
    public static int WeaponSwitch
    {
        get
        {
            if (Blocked) return 0;
            float scroll = WeaponScroll.ReadValue<float>();
            if (scroll > 0f || WeaponNext.WasPressedThisFrame() || TouchControls.WasPressed(WeaponNext)) return 1;
            if (scroll < 0f || WeaponPrev.WasPressedThisFrame()) return -1;
            return 0;
        }
    }

    #endregion

    #region Bindings

    // The binding shown in the settings menu: the first keyboard/mouse one
    public static int KeyboardBindingIndex(InputAction action)
    {
        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding b = action.bindings[i];
            if (!b.isComposite && !b.isPartOfComposite && b.groups != null && b.groups.Contains(KeyboardMouseGroup)) return i;
        }
        return -1;
    }

    // The controller binding shown in the settings menu: the first gamepad one, or -1
    public static int GamepadBindingIndex(InputAction action)
    {
        for (int i = 0; i < action.bindings.Count; i++)
        {
            InputBinding b = action.bindings[i];
            if (!b.isComposite && !b.isPartOfComposite && b.groups != null && b.groups.Contains(GamepadGroup)) return i;
        }
        return -1;
    }

    // Indices of the WASD composite parts of Move, in up/down/left/right order
    public static int[] MovePartIndices()
    {
        List<int> parts = new List<int>();
        for (int i = 0; i < Move.bindings.Count && parts.Count < 4; i++)
        {
            if (Move.bindings[i].isPartOfComposite) parts.Add(i);
        }
        return parts.ToArray();
    }

    public static string BindingText(InputAction action, int bindingIndex)
    {
        if (bindingIndex < 0) return "-";
        if (action == AirDash && DashFollowsJump(bindingIndex))
            return BindingText(Jump, bindingIndex == GamepadBindingIndex(AirDash) ? GamepadBindingIndex(Jump) : KeyboardBindingIndex(Jump));
        return action.GetBindingDisplayString(bindingIndex).ToUpper();
    }

    public static void SaveBindings()
    {
        PlayerPrefs.SetString(OverridesKey, SerializeBindings(Map));
        PlayerPrefs.Save();
    }

    // The map is built at startup. Unity's binding GUIDs survive neither a restart nor
    // cloud transfer. Number slots within a device group (including movement parts),
    // with fixed identities for C and Ctrl even when their display order changes.
    [System.Serializable]
    private class SavedOverride
    {
        public string action, group, path;
        public int slot;
    }

    [System.Serializable]
    private class SavedOverrides
    {
        public int version;
        public List<SavedOverride> bindings;
    }

    private static int Slot(InputAction action, int index)
    {
        InputBinding binding = action.bindings[index];
        if (action.name == "Crouch" && binding.groups == KeyboardMouseGroup)
            return binding.path == "<Keyboard>/c" ? 0 : 1;
        int slot = 0;
        for (int i = 0; i < index; i++)
            if (!action.bindings[i].isComposite && action.bindings[i].groups == action.bindings[index].groups) slot++;
        return slot;
    }

    private static string SerializeBindings(InputActionMap map)
    {
        var saved = new SavedOverrides { version = 3, bindings = new List<SavedOverride>() };
        foreach (InputAction action in map.actions)
        {
            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding b = action.bindings[i];
                if (b.isComposite || b.overridePath == null) continue;
                // Empty paths deliberately disable a secondary key.
                saved.bindings.Add(new SavedOverride
                {
                    action = action.name, group = b.groups, slot = Slot(action, i), path = b.overridePath
                });
            }
        }
        return JsonUtility.ToJson(saved);
    }

    private static void RestoreBindings(InputActionMap map, string json)
    {
        SavedOverrides saved = JsonUtility.FromJson<SavedOverrides>(json);
        if (saved == null || saved.bindings == null || (saved.version != 0 && saved.version != 2 && saved.version != 3)) return;
        // v2 used display order. Only the desktop layout had a second crouch key.
        bool desktopV2 = saved.version == 2 && saved.bindings.Exists(e =>
            e != null && e.action == "Crouch" && e.group == KeyboardMouseGroup && e.slot == 1);
        foreach (SavedOverride entry in saved.bindings)
        {
            if (entry == null || string.IsNullOrEmpty(entry.action) || entry.path == null) continue;
            string name = entry.action.Substring(entry.action.LastIndexOf('/') + 1);
            if (name.Length == 0) continue;
            InputAction action = map.FindAction(name);
            if (action == null) continue;
            if (saved.version == 0)
            {
                // Old Unity JSON identifies the action and new path but not which
                // direction was changed. Never guess a movement or disabled slot.
                if (name == "Move" || entry.path.Length == 0 || entry.path == "null") continue;
                bool keyboard = entry.path.StartsWith("<Keyboard>") || entry.path.StartsWith("<Mouse>");
                entry.group = keyboard ? KeyboardMouseGroup : GamepadGroup;
                entry.slot = 0;
            }
            if (desktopV2 && name == "Crouch" && entry.group == KeyboardMouseGroup)
                entry.slot = 1 - entry.slot;
            for (int i = 0; i < action.bindings.Count; i++)
            {
                InputBinding b = action.bindings[i];
                if (b.isComposite || b.groups != entry.group || Slot(action, i) != entry.slot) continue;
                action.ApplyBindingOverride(i, entry.path);
                // Preserve intentional sharing, including the legacy Ping mouse shortcut.
                if (saved.version == 0 && name == "Crouch" && entry.group == KeyboardMouseGroup)
                {
                    for (int j = 0; j < action.bindings.Count; j++)
                        if (j != i && action.bindings[j].groups == KeyboardMouseGroup)
                            action.ApplyBindingOverride(j, "");
                }
                break;
            }
        }
    }

    // Key bindings from another device were written to PlayerPrefs (CloudProfile)
    public static void ReloadBindings()
    {
        if (Map == null) return;
        Map.RemoveAllBindingOverrides();
        LoadBindings();
    }

    private static void LoadBindings()
    {
        string json = PlayerPrefs.GetString(OverridesKey, "");
        if (string.IsNullOrEmpty(json)) return;

        try
        {
            RestoreBindings(Map, json);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Could not load key bindings: " + e.Message);
        }
    }

    public static void ResetBindings()
    {
        Map.RemoveAllBindingOverrides();
        SaveBindings();
    }

    // Capture a candidate without changing gameplay until conflict resolution. Escape cancels.
    public static void StartRebind(InputAction action, int bindingIndex, System.Action<string> onDone)
    {
        IsRebinding = true;
        Map.Disable();

        string proposed = null;
        action.PerformInteractiveRebinding(bindingIndex)
            .OnApplyBinding((_, path) => proposed = path)
            .WithControlsHavingToMatchPath("<Keyboard>")
            .WithControlsHavingToMatchPath("<Mouse>")
            .WithControlsExcluding("<Mouse>/position")
            .WithControlsExcluding("<Mouse>/delta")
            .WithControlsExcluding("<Mouse>/scroll")
            .WithCancelingThrough("<Keyboard>/escape")
            .OnMatchWaitForAnother(0.1f)
            .OnComplete(operation => FinishRebind(operation, onDone, proposed))
            .OnCancel(operation => FinishRebind(operation, onDone))
            .Start();
    }

    // Only the slots selected by the player participate. A null candidate cancels,
    // a null displacement shares, and an empty displacement clears the conflicting slot.
    internal static bool ApplyChoice(InputAction action, int index, string candidate,
        (InputAction action, int index)[] conflicts, string displaced)
    {
        if (string.IsNullOrEmpty(candidate)) return false;
        if (displaced != null)
            foreach (var conflict in conflicts)
                conflict.action.ApplyBindingOverride(conflict.index, displaced);
        action.ApplyBindingOverride(index, candidate);
        return true;
    }

    // Waits for a controller button (not a stick direction, which steer and aim) and binds it.
    // Start cancels (so it can't be bound, and the menu can always be opened), and so does waiting
    // 8 seconds (there's only one cancel binding, and a keyboard player may have started it).
    public static void StartGamepadRebind(InputAction action, int bindingIndex, System.Action<string> onDone)
    {
        IsRebinding = true;
        Map.Disable();

        string proposed = null;
        action.PerformInteractiveRebinding(bindingIndex)
            .OnApplyBinding((_, path) => proposed = path)
            .WithControlsHavingToMatchPath("<Gamepad>")
            .WithExpectedControlType("Button")
            .WithControlsExcluding("<Gamepad>/leftStick/*")
            .WithControlsExcluding("<Gamepad>/rightStick/*")
            .WithCancelingThrough("<Gamepad>/start")
            .WithTimeout(8f)
            .OnMatchWaitForAnother(0.1f)
            .OnComplete(operation => FinishRebind(operation, onDone, proposed))
            .OnCancel(operation => FinishRebind(operation, onDone))
            .Start();
    }

    private static void FinishRebind(InputActionRebindingExtensions.RebindingOperation operation, System.Action<string> onDone, string path = null)
    {
        operation.Dispose();
        Map.Enable();
        IsRebinding = false;
        onDone?.Invoke(path);
    }

    #endregion
}
