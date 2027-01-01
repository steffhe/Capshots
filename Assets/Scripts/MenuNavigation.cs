using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

// Controller support for every menu (the main menu and its tabs and panels, the pause menu, the
// option lists, the end-of-match vote and dialogs opened during play): the stick or d-pad moves between buttons, A presses,
// B goes back. One of these lives for the whole game.
//
//  - Each scene's EventSystem is switched from the old StandaloneInputModule, which reads the old
//    input manager and never saw a controller (least of all the browser's, see BrowserGamepad), to
//    the Input System's UI module, which reads <Gamepad> like the rest of the game.
//  - When the controller is used and nothing is selected, the menu's first button is (the one a
//    panel asked for with Focus, else the highest one on screen; a button that turns itself off,
//    like a picked tab, hands over to its neighbour), and corner brackets show which
//    button is selected. Using the mouse or a finger hides the frame again.
//  - The right stick scrolls the open list or page (ScrollWithStick), also one with nothing in it to select.
//  - A text field is typed in with GamepadKeyboard, which GamepadTextField opens.
//  - B ("back") is handed out once a frame through TakeBack, so the option list, a panel and the
//    pause menu don't all close on the same press.
//  - Outside menus (playing a match) nothing stays selected, so A (jump) can't press a button
//    left selected in a menu that closed.
[DefaultExecutionOrder(-500)]
public class MenuNavigation : MonoBehaviour
{
    private static MenuNavigation instance;

    // True while the controller is what's being used in the menus (since its last press, until
    // the mouse or a finger is used)
    public static bool UsingGamepad
    {
        get => usingGamepad;
        private set
        {
            if (usingGamepad == value) return;
            usingGamepad = value;
            DeviceChanged?.Invoke();
        }
    }
    private static bool usingGamepad;

    // Raised when UsingGamepad flips, so input hints (MenuInputHints) refresh without polling
    public static event System.Action DeviceChanged;

    // Open dialogs (MenuDialog) and option lists (OptionPicker), topmost last. While one is open only its own controls can be
    // selected by the controller: nothing underneath it can be reached.
    private static readonly System.Collections.Generic.List<Transform> modals = new System.Collections.Generic.List<Transform>();

    public static void PushModal(Transform root)
    {
        if (root == null) return;
        modals.Remove(root);
        modals.Add(root);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    public static void PopModal(Transform root)
    {
        modals.Remove(root);
        if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null
            && !Usable(EventSystem.current.currentSelectedGameObject))
            EventSystem.current.SetSelectedGameObject(null);
    }

    // The topmost open dialog, or null
    public static Transform Modal
    {
        get
        {
            for (int i = modals.Count - 1; i >= 0; i--)
            {
                if (modals[i] == null || !modals[i].gameObject.activeInHierarchy) { modals.RemoveAt(i); continue; }
                return modals[i];
            }
            return null;
        }
    }

    private static Selectable wanted;

    // The main menu's first choice (Quick Play): where a controller starts when nothing else is asked for
    public static Selectable Home { get; set; }
    private static int backTakenFrame = -1;

    private EventSystem upgraded;
    private RectTransform frame;
    private Canvas frameCanvas;
    private GameObject lastSelected, selectedBefore;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
        if (instance != null) return;
        GameObject go = new GameObject("Menu Navigation");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<MenuNavigation>();
    }

    // Asks for this to be selected when the controller is in use (now, or when it's next used)
    public static void Focus(Selectable selectable)
    {
        if (selectable == null) return;
        wanted = selectable;
        if (UsingGamepad && EventSystem.current != null && Usable(selectable.gameObject))
            EventSystem.current.SetSelectedGameObject(selectable.gameObject);
    }

    // What's selected now (a button, slider...), or null: for a panel to go back to when it closes
    public static Selectable Current
    {
        get
        {
            EventSystem events = EventSystem.current;
            GameObject selected = events != null ? events.currentSelectedGameObject : null;
            return selected != null ? selected.GetComponent<Selectable>() : null;
        }
    }

    // What was selected before the current selection: the button that moved it into a text field
    public static Selectable Previous => instance != null && instance.selectedBefore != null ? instance.selectedBefore.GetComponent<Selectable>() : null;

    // The controller's B button was pressed this frame in a menu, and nothing else has answered it
    // yet. The first to ask gets it: anyone after that in the same frame gets false.
    public static bool TakeBack()
    {
        if (backTakenFrame == Time.frameCount || !BackPressed()) return false;
        backTakenFrame = Time.frameCount;
        return true;
    }

    // Whether B was pressed this frame and not yet taken, without taking it
    public static bool BackWaiting => backTakenFrame != Time.frameCount && BackPressed();

    private static bool BackPressed()
    {
        if (!InMenu) return false;
        foreach (Gamepad pad in Gamepad.all)
        {
            if (pad.enabled && pad.buttonEast.wasPressedThisFrame) return true;
        }
        return false;
    }

    // Whether a menu is up: the main menu, the pause menu, the end-of-match screens, or a dialog
    // opened during play (the Containment briefing, the touch tools)
    public static bool InMenu
    {
        get
        {
            if (LoadingScreen.Visible) return false;
            if (Pause.paused || Modal != null) return true;
            Manager manager = Manager.Instance;
            if (manager != null) return manager.Ending || manager.MatchOver;
            return Launcher.Instance != null;
        }
    }

    private void Update()
    {
        EventSystem events = EventSystem.current;
        if (events != null && events != upgraded) Upgrade(events);

        if (GamepadUsed()) UsingGamepad = true;
        else if (PointerUsed() && UsingGamepad)
        {
            UsingGamepad = false;
            // Leave a text field being typed in alone; anything else selected loses its frame
            if (events != null && !IsTextField(events.currentSelectedGameObject)) events.SetSelectedGameObject(null);
        }

        if (events == null) { ShowFrame(null); return; }
        GameObject selected = events.currentSelectedGameObject;

        if (!InMenu)
        {
            if (selected != null && !IsTextField(selected)) events.SetSelectedGameObject(null);
            ShowFrame(null);
            return;
        }

        // (A text field being typed in stays selected, also one left out of controller navigation)
        if (UsingGamepad && (selected == null || (!Usable(selected) && !(IsTextField(selected) && selected.activeInHierarchy))))
        {
            // A button that just stopped being usable (a tab that disables itself once picked) hands
            // over to its neighbour, so the selection doesn't jump to the top of the screen
            Selectable pick = Neighbour(selected);
            if (pick == null)
                pick = wanted != null && Usable(wanted.gameObject) ? wanted
                    : Home != null && Usable(Home.gameObject) ? Home : FirstOnScreen();
            selected = pick != null ? pick.gameObject : null;
            events.SetSelectedGameObject(selected);
        }
        if (selected != lastSelected)
        {
            selectedBefore = lastSelected;
            lastSelected = selected;
            ScrollIntoView(selected);
        }
        if (UsingGamepad) ScrollWithStick(selected);
        ShowFrame(UsingGamepad ? selected : null);
    }

    // Swaps the scene's old UI input module for the Input System's, with its default actions
    // (stick and d-pad to move, A to press, B to cancel; mouse, touch and keyboard as before)
    private void Upgrade(EventSystem events)
    {
        upgraded = events;
        if (events.GetComponent<InputSystemUIInputModule>() != null) return;
        StandaloneInputModule old = events.GetComponent<StandaloneInputModule>();
        if (old != null) DestroyImmediate(old);
        InputSystemUIInputModule module = events.gameObject.AddComponent<InputSystemUIInputModule>();
        module.AssignDefaultActions();
        // Only the left stick and d-pad move between buttons: the right stick turns the drone in
        // Customize (see MenuScenery), and would otherwise also jump round the hat list
        // (The default actions bind it as its four directions, <Gamepad>/rightStick/up and so on, so
        // every binding starting with it is switched off.)
        InputAction navigate = module.move != null ? module.move.action : null;
        if (navigate != null)
        {
            for (int i = 0; i < navigate.bindings.Count; i++)
            {
                string path = navigate.bindings[i].path;
                if (path != null && path.StartsWith("<Gamepad>/rightStick", System.StringComparison.OrdinalIgnoreCase))
                {
                    navigate.ApplyBindingOverride(i, "");
                }
            }
        }
    }

    private static bool GamepadUsed()
    {
        foreach (Gamepad pad in Gamepad.all)
        {
            if (!pad.enabled) continue;
            // Buttons, and the sticks and d-pad pushed in a direction (each has up/down/left/right buttons)
            foreach (InputControl control in pad.allControls)
            {
                if (control is ButtonControl button && button.wasPressedThisFrame) return true;
            }
        }
        return false;
    }

    private static bool PointerUsed()
    {
        Mouse mouse = Mouse.current;
        if (mouse != null && mouse.enabled && (mouse.delta.ReadValue().sqrMagnitude > 4f || mouse.leftButton.wasPressedThisFrame)) return true;
        Touchscreen touch = Touchscreen.current;
        return touch != null && touch.primaryTouch.press.wasPressedThisFrame;
    }

    // The nearest usable control next to one that is still shown but can no longer be selected
    private static Selectable Neighbour(GameObject lost)
    {
        if (lost == null || !lost.activeInHierarchy) return null;
        Selectable from = lost.GetComponent<Selectable>();
        if (from == null) return null;
        Selectable[] around = { from.FindSelectableOnRight(), from.FindSelectableOnLeft(), from.FindSelectableOnDown(), from.FindSelectableOnUp() };
        foreach (Selectable s in around)
        {
            if (s != null && Usable(s.gameObject)) return s;
        }
        return null;
    }

    private static bool IsTextField(GameObject go) => go != null && go.GetComponent<InputField>() != null;

    // A control the controller may select: shown, interactable, navigable, and inside the open
    // dialog if there is one
    public static bool Usable(GameObject go)
    {
        if (go == null || !go.activeInHierarchy) return false;
        Transform modal = Modal;
        if (modal != null && !go.transform.IsChildOf(modal)) return false;
        Selectable selectable = go.GetComponent<Selectable>();
        return selectable != null && selectable.IsInteractable() && selectable.navigation.mode != Navigation.Mode.None;
    }

    // The button highest on the screen (then the leftmost) in the frontmost canvas: the first one
    // in a column or panel
    private static Selectable FirstOnScreen() => FirstOnScreen(null);

    // The same, leaving out anything under excluding (the main menu's top bar, to find the first
    // button of the panel under it)
    public static Selectable FirstOnScreen(Transform excluding)
    {
        Selectable best = null;
        int bestOrder = int.MinValue;
        Vector2 bestPoint = Vector2.zero;
        foreach (Selectable s in Selectable.allSelectablesArray)
        {
            if (s == null || !Usable(s.gameObject)) continue;
            if (excluding != null && s.transform.IsChildOf(excluding)) continue;
            Canvas canvas = s.GetComponentInParent<Canvas>();
            int order = canvas != null ? canvas.rootCanvas.sortingOrder : 0;
            Vector2 point = ScreenCentre((RectTransform)s.transform, canvas);
            bool better = best == null || order > bestOrder
                || (order == bestOrder && (point.y > bestPoint.y + 1f || (Mathf.Abs(point.y - bestPoint.y) <= 1f && point.x < bestPoint.x)));
            if (!better) continue;
            best = s;
            bestOrder = order;
            bestPoint = point;
        }
        return best;
    }

    private static Vector2 ScreenCentre(RectTransform rect, Canvas canvas)
    {
        Camera cam = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
        return RectTransformUtility.WorldToScreenPoint(cam, rect.TransformPoint(rect.rect.center));
    }

    // A selected row in a scrolling list (the room list) is scrolled to
    private static void ScrollIntoView(GameObject selected)
    {
        if (selected == null) return;
        ScrollRect scroll = selected.GetComponentInParent<ScrollRect>();
        if (scroll == null || scroll.content == null || scroll.viewport == null) return;
        RectTransform item = (RectTransform)selected.transform;
        Bounds itemBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, item);
        Rect view = scroll.viewport.rect;
        float shift = 0f;
        if (itemBounds.max.y > view.yMax) shift = itemBounds.max.y - view.yMax;
        else if (itemBounds.min.y < view.yMin) shift = itemBounds.min.y - view.yMin;
        // With a controller the first control also brings back what's above it (a heading, the crosshair's
        // preview), as far as the control itself stays in view
        if (UsingGamepad && IsFirst(selected, scroll.content))
        {
            float top = scroll.viewport.InverseTransformPoint(scroll.content.TransformPoint(new Vector3(0f, scroll.content.rect.yMax))).y - view.yMax;
            if (top > shift) shift = Mathf.Max(shift, Mathf.Min(top, itemBounds.min.y - view.yMin));
        }
        if (shift != 0f) scroll.content.anchoredPosition -= new Vector2(0f, shift);
    }

    private static bool IsFirst(GameObject selected, RectTransform content)
    {
        float y = content.InverseTransformPoint(selected.transform.position).y;
        foreach (Selectable s in content.GetComponentsInChildren<Selectable>())
            if (s.gameObject != selected && Usable(s.gameObject) && content.InverseTransformPoint(s.transform.position).y > y + 1f) return false;
        return true;
    }

    private const float StickScrollSpeed = 1100f, StickScrollDeadZone = 0.25f;

    // The right stick, up and down: the list the selection is in, else the largest one showing (in the
    // open dialog, if there is one). Left and right stay free for turning the drone.
    private static void ScrollWithStick(GameObject selected)
    {
        Gamepad pad = Gamepad.current;
        if (pad == null) return;
        Vector2 stick = pad.rightStick.ReadValue();
        if (Mathf.Abs(stick.y) < StickScrollDeadZone || Mathf.Abs(stick.y) < Mathf.Abs(stick.x)) return;
        ScrollRect scroll = selected != null ? selected.GetComponentInParent<ScrollRect>() : null;
        if (Overflow(scroll) <= 0f)
        {
            scroll = null;
            float largest = 0f;
            Transform modal = Modal;
            ScrollRect[] shown = modal != null ? modal.GetComponentsInChildren<ScrollRect>() : FindObjectsByType<ScrollRect>();
            foreach (ScrollRect s in shown)
            {
                if (!s.isActiveAndEnabled || Overflow(s) <= 0f) continue;
                float area = s.viewport.rect.width * s.viewport.rect.height;
                if (area <= largest) continue;
                largest = area;
                scroll = s;
            }
        }
        if (scroll == null) return;
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition + stick.y * StickScrollSpeed * Time.unscaledDeltaTime / Overflow(scroll));
    }

    private static float Overflow(ScrollRect scroll) =>
        scroll == null || !scroll.vertical || scroll.content == null || scroll.viewport == null ? 0f : scroll.content.rect.height - scroll.viewport.rect.height;

    #region Frame

    private const float FrameThickness = 3f, FramePadding = 4f;

    // A glowing outline round the selected button, over everything, in screen pixels
    private void ShowFrame(GameObject target)
    {
        if (target == null)
        {
            if (frameCanvas != null && frameCanvas.enabled) frameCanvas.enabled = false;
            return;
        }
        if (frame == null) BuildFrame();
        RectTransform rect = target.transform as RectTransform;
        if (rect == null) { frameCanvas.enabled = false; return; }

        Canvas canvas = target.GetComponentInParent<Canvas>();
        Camera cam = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.rootCanvas.worldCamera : null;
        Vector3[] corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        Vector2 min = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
        Vector2 max = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
        float pad = FramePadding * frameCanvas.scaleFactor;
        frame.anchoredPosition = (min + max) * 0.5f / frameCanvas.scaleFactor;
        frame.sizeDelta = (max - min + Vector2.one * (pad * 2f)) / frameCanvas.scaleFactor;
        frameCanvas.enabled = true;
    }

    private void BuildFrame()
    {
        frameCanvas = gameObject.AddComponent<Canvas>();
        frameCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        frameCanvas.sortingOrder = 1001;

        GameObject go = new GameObject("Selection Frame", typeof(RectTransform));
        frame = (RectTransform)go.transform;
        frame.SetParent(transform, false);
        frame.anchorMin = frame.anchorMax = Vector2.zero;
        frame.pivot = new Vector2(0.5f, 0.5f);

        // Corner brackets in the accent, like the menu panels' (UITheme.PanelChrome): they mark the
        // selection clearly without boxing it in
        Color glow = UITheme.AccentText;
        for (int i = 0; i < 4; i++)
        {
            Vector2 corner = new Vector2(i % 2, i / 2);
            Edge("Corner", corner, corner, new Vector2(FrameArm, FrameThickness), glow);
            Edge("Corner", corner, corner, new Vector2(FrameThickness, FrameArm), glow);
        }
    }

    private const float FrameArm = 16f;

    private void Edge(string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 size, Color color)
    {
        Image edge = UITheme.NewImage(name, frame, color, 0f);
        RectTransform rect = edge.rectTransform;
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.pivot = new Vector2(anchorMin.x == anchorMax.x ? anchorMin.x : 0.5f, anchorMin.y == anchorMax.y ? anchorMin.y : 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = size;
    }

    #endregion
}
