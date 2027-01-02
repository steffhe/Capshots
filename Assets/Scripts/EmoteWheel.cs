using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The emote key and its wheel, in the lobby (LobbyShowcase), on the awards screen (AwardStage) and in a match (Manager.Emotes): a tap plays
// your favourite hand gesture (GameSettings.Emote), holding it opens a wheel with all of them and letting go
// plays the one pointed at. On touch a button opens the wheel and a tap picks. Local only: whoever listens sends
// the pick to the others. In a match the cursor is locked, so the mouse's movement points instead, and the view holds still.
public class EmoteWheel : MonoBehaviour, IPointerClickHandler
{
    // Between two emotes of your own
    public const float Cooldown = 1.2f;
    private const float HoldSeconds = 0.22f, Size = 540f, DeadZone = 70f, MouseScale = 0.012f;

    private static EmoteWheel open;
    private static float pressedAt = -1f, nextAt;

    public static bool IsOpen => open != null;

    private Action<int> play;
    private bool hold, stickUsed, match;
    private Vector2 aim;
    private int selected = -1, heardFrame;
    private RectTransform wheel;
    private Vector2 mouseStart;
    private readonly Image[] segments = new Image[HandVariants.Gestures];
    private readonly Text[] labels = new Text[HandVariants.Gestures];
    private Text centre;

    private static bool KeyPressed(bool match) => match
        ? GameInput.Pressed(GameInput.MatchEmote) || (GameInput.Pressed(GameInput.Emote) && !GameInput.FromGamepad(GameInput.Emote))
        : GameInput.Pressed(GameInput.Emote);

    private static bool KeyHeld(bool match) => GameInput.Held(GameInput.Emote) || (match && GameInput.Held(GameInput.MatchEmote));

    // Every frame from a screen that has emotes. allowed: your drone can play one now.
    public static void Listen(Component screen, Action<int> play, bool allowed, bool match = false)
    {
        if (!allowed)
        {
            pressedAt = -1f;
            Close();
            return;
        }
        if (open != null)
        {
            open.heardFrame = Time.frameCount;
            return;
        }
        // On a controller it's the right stick's press, which also aims: with the stick pushed over it's a slip
        if (KeyPressed(match) && (match || Stick().sqrMagnitude < 0.35f * 0.35f))
        {
            // A touch button: no key to hold, a tap opens the wheel
            if (match && TouchControls.UsingTouch)
            {
                Build(screen, play, false, true);
                return;
            }
            pressedAt = Time.unscaledTime;
        }
        if (pressedAt < 0f) return;
        if (!KeyHeld(match))
        {
            pressedAt = -1f;
            Play(play, GameSettings.Emote);
        }
        else if (Time.unscaledTime - pressedAt >= HoldSeconds)
        {
            pressedAt = -1f;
            Build(screen, play, true, match);
        }
    }

    public static void Open(Component screen, Action<int> play)
    {
        if (open == null) Build(screen, play, false, false);
    }

    private static void Play(Action<int> play, int gesture)
    {
        if (Time.unscaledTime < nextAt) return;
        nextAt = Time.unscaledTime + Cooldown;
        play(gesture);
    }

    private static void Close()
    {
        if (open == null) return;
        if (open.match) GameInput.LookCaptured = false;
        Destroy(open.gameObject);
        open = null;
    }

    private void OnDestroy()
    {
        if (open != this) return;
        if (match) GameInput.LookCaptured = false;
        open = null;
    }

    private static Vector2 Stick() =>
        Gamepad.current != null && (MenuNavigation.UsingGamepad || (open != null && open.match)) ? Gamepad.current.rightStick.ReadValue() : Vector2.zero;

    private static void Build(Component screen, Action<int> play, bool hold, bool match)
    {
        Canvas host = screen != null ? screen.GetComponentInParent<Canvas>(true) : null;
        if (host == null) return;
        // Covers the screen, so nothing behind it takes the click that picks
        Image backdrop = UITheme.NewImage("Emote Wheel", host.rootCanvas.transform, new Color(0f, 0f, 0f, match ? 0.08f : 0.35f), 0f);
        UITheme.Stretch(backdrop.rectTransform);
        backdrop.raycastTarget = true;
        Canvas canvas = backdrop.gameObject.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = host.rootCanvas.sortingOrder + 50;
        backdrop.gameObject.AddComponent<GraphicRaycaster>();
        open = backdrop.gameObject.AddComponent<EmoteWheel>();
        open.play = play;
        open.hold = hold;
        open.match = match;
        if (match) GameInput.LookCaptured = true;
        open.heardFrame = Time.frameCount;
        open.BuildWheel(backdrop.rectTransform);
    }

    private void BuildWheel(RectTransform root)
    {
        wheel = UITheme.NewRect("Wheel", root);
        Vector2 area = root.rect.size;
        float scale = Mathf.Min(1f, Mathf.Min(area.x, area.y) / (Size + 40f));
        // Round the cursor where there is one, as far as the screen has room
        Vector2 at = Vector2.zero;
        Mouse mouse = Mouse.current;
        if (hold && !match && mouse != null && !MenuNavigation.UsingGamepad)
        {
            mouseStart = mouse.position.ReadValue();
            if (ToLocal(root, mouseStart, out at))
            {
                Vector2 room = Vector2.Max(Vector2.zero, area * 0.5f - Vector2.one * (Size * 0.5f * scale + 10f));
                at = new Vector2(Mathf.Clamp(at.x, -room.x, room.x), Mathf.Clamp(at.y, -room.y, room.y));
            }
        }
        UITheme.Place(wheel, new Vector2(0.5f, 0.5f), at, new Vector2(Size, Size));
        wheel.localScale = Vector3.one * scale;

        int count = segments.Length;
        Sprite segment = UITheme.WheelSegment(count);
        for (int i = 0; i < count; i++)
        {
            // Clockwise from the top
            float angle = i * 360f / count;
            Image image = UITheme.NewImage(HandVariants.GestureName(i), wheel, Color.white, 0f);
            image.sprite = segment;
            image.raycastTarget = false;
            UITheme.Stretch(image.rectTransform);
            image.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -angle);
            segments[i] = image;
        }
        for (int i = 0; i < count; i++)
        {
            float radians = i * 2f * Mathf.PI / count;
            Text label = UITheme.CreateHudLabel(wheel, "Label", HandVariants.GestureName(i), UITheme.HudCaptionSize, UITheme.HudText, TextAnchor.MiddleCenter);
            UITheme.SetFont(label, UITheme.FontRole.Data);
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            UITheme.Place(label.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(Mathf.Sin(radians), Mathf.Cos(radians)) * (Size * 0.385f), new Vector2(104f, 66f));
            UITheme.AddCombatOutline(label);
            labels[i] = label;
        }
        centre = UITheme.CreateHudLabel(wheel, "Choice", "", UITheme.HudLabelSize, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(centre, UITheme.FontRole.Data);
        centre.horizontalOverflow = HorizontalWrapMode.Wrap;
        centre.raycastTarget = false;
        UITheme.Place(centre.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(210f, 90f));
        UITheme.AddCombatOutline(centre);
        Refresh();
    }

    private void Update()
    {
        // The screen that opened it has gone, or the player backed out
        if (Time.frameCount - heardFrame > 2 || !match && MenuNavigation.TakeBack())
        {
            Close();
            return;
        }
        int pointed = selected;
        Vector2 stick = Stick();
        Mouse mouse = Mouse.current;
        if (stick.sqrMagnitude > 0.25f)
        {
            // Kept once the stick springs back: it's let go of together with its press
            pointed = At(stick);
            stickUsed = true;
        }
        else if (match)
        {
            aim = Vector2.ClampMagnitude(aim + GameInput.Look.ReadValue<Vector2>() * MouseScale, 1f);
            if (!stickUsed && !TouchControls.UsingTouch) pointed = aim.magnitude > 0.35f ? At(aim) : -1;
        }
        else if (!stickUsed && !TouchControls.UsingTouch && !MenuNavigation.UsingGamepad && mouse != null)
        {
            Vector2 position = mouse.position.ReadValue();
            // Near a screen edge the cursor starts away from the middle: it points at nothing until it moves
            if ((position - mouseStart).sqrMagnitude > 100f) pointed = Under(position);
        }
        if (pointed != selected)
        {
            selected = pointed;
            Refresh();
        }
        if (hold && !KeyHeld(match)) Choose(selected);
    }

    // A click or a tap: the one under it, or nothing
    public void OnPointerClick(PointerEventData click) => Choose(Under(click.position));

    private void Choose(int gesture)
    {
        Action<int> chosen = play;
        // Closed first: the screens take no actions while it's open
        Close();
        if (gesture >= 0) Play(chosen, gesture);
    }

    private static bool ToLocal(RectTransform rect, Vector2 position, out Vector2 local)
    {
        Canvas canvas = rect.GetComponentInParent<Canvas>().rootCanvas;
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, position,
            canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera, out local);
    }

    private int Under(Vector2 position) =>
        ToLocal(wheel, position, out Vector2 local) && local.magnitude >= DeadZone && local.magnitude <= Size * 0.62f ? At(local) : -1;

    private static int At(Vector2 direction)
    {
        int count = HandVariants.Gestures;
        return Mathf.RoundToInt(Mathf.Repeat(Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg, 360f) * count / 360f) % count;
    }

    private void Refresh()
    {
        int favourite = GameSettings.Emote;
        for (int i = 0; i < segments.Length; i++)
        {
            bool on = i == selected;
            Color colour = on ? UITheme.HudAccent : UITheme.HudSurface;
            colour.a = on ? 0.85f : 0.7f;
            segments[i].color = colour;
            segments[i].rectTransform.localScale = Vector3.one * (on ? 1.04f : 1f);
            labels[i].color = on ? Color.white : i == favourite ? UITheme.HudAccent : UITheme.HudText;
        }
        centre.text = selected >= 0 ? HandVariants.GestureName(selected) : hold ? "POINT AND RELEASE" : "TAP AN EMOTE";
    }
}
