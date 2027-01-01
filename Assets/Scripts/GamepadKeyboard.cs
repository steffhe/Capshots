using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// An on-screen keyboard for typing with a controller: a dialog of keys over whichever menu the text field
// is in. It opens by itself when a field with a GamepadTextField starts being edited while a controller is
// in use, since a field being edited takes the stick and A for itself and would hold the controller there.
// X deletes, Y is a space, LB shift, RB symbols, Start is done and B cancels. A real keyboard types into
// it too. Local presentation only; the field checks what's typed as it does for a real keyboard.
// (Runs after the EventSystem, so Enter reaches the selected key before it closes this.)
[DefaultExecutionOrder(100)]
public class GamepadKeyboard : MonoBehaviour
{
    private const int KeySize = 24, ShownCharacters = 60;
    private const float KeyHeight = 50f, RepeatDelay = 0.4f, RepeatRate = 0.07f;
    private static readonly string[] LetterRows = { "1234567890", "qwertyuiop", "asdfghjkl-", "zxcvbnm._@" };
    private static readonly string[] SymbolRows = { "1234567890", "!?#$%&*+=/", ":;,'\"()<>~", "\u00e6\u00f8\u00e5\u00e4\u00f6\u00fc\u00e9\u00e8\u00f1\\" };

    private static InputField editing;
    private static bool open;
    private static int closedFrame = -1;

    // Open, or closed this frame: its Start and Esc shouldn't also reach the pause menu
    public static bool Showing => open || closedFrame == Time.frameCount;

    // Whether field is being typed in here (or was until this frame): the menu it's in keeps showing it
    public static bool IsEditing(InputField field) => field != null && field == editing && Showing;

    private InputField field;
    private MenuDialog dialog;
    private Action onDone;
    private string text;
    private bool shift, symbols, closed;
    private float deleteAt;
    private Text shown;
    private Button shiftKey, symbolsKey;
    private readonly Button[][] keys = new Button[LetterRows.Length][];
    private Keyboard keyboard;

    // onDone: what the field's own button does (send, add); without one the field just keeps the text
    internal static void Open(InputField field, string title, string done, Action onDone)
    {
        if (open || field == null || EventSystem.current == null) return;
        string text = field.text;
        // Back to the field afterwards, or to the button that opened it if a controller can't stop on the
        // field itself (the name and its pencil)
        Selectable from = field;
        if (!MenuNavigation.Usable(field.gameObject) && MenuNavigation.Previous != null && MenuNavigation.Usable(MenuNavigation.Previous.gameObject))
            from = MenuNavigation.Previous;
        field.DeactivateInputField();
        EventSystem.current.SetSelectedGameObject(from.gameObject);

        GamepadKeyboard board = null;
        MenuDialog dialog = MenuDialog.Open(title, null, done, UITheme.ButtonStyle.Primary, () => board.Finish(), "CANCEL", null, 860f);
        board = dialog.gameObject.AddComponent<GamepadKeyboard>();
        board.field = field;
        board.dialog = dialog;
        board.onDone = onDone;
        board.text = text;
        editing = field;
        open = true;
        dialog.BeforeClose = board.Closed;
        board.Build();
    }

    private void Build()
    {
        Image box = UITheme.NewImage("Typed", dialog.Content, UITheme.Field, UITheme.ControlRadius);
        UITheme.Size(box, 56f);
        shown = UITheme.NewText("Text", box.transform, UITheme.MenuHeadingSize, UITheme.TextColor, TextAnchor.MiddleLeft);
        shown.supportRichText = false;
        UITheme.Inset(shown.rectTransform, 14f, 14f);

        for (int r = 0; r < keys.Length; r++)
        {
            RectTransform row = Row();
            keys[r] = new Button[LetterRows[r].Length];
            for (int c = 0; c < keys[r].Length; c++)
            {
                int y = r, x = c;
                keys[r][c] = Key(row, "", KeySize, () => Type(KeyAt(y, x)));
            }
        }
        RectTransform last = Row();
        shiftKey = Key(last, "SHIFT", UITheme.MenuLabelSize, ToggleShift);
        symbolsKey = Key(last, "SYMBOLS", UITheme.MenuLabelSize, ToggleSymbols);
        Button space = Key(last, "SPACE", UITheme.MenuLabelSize, () => Type(' '));
        Button delete = Key(last, "DELETE", UITheme.MenuLabelSize, Delete);

        MenuInputHints hints = MenuInputHints.Add(dialog.Content, new MenuInputHints.Hint("", "X", "DELETE"), new MenuInputHints.Hint("", "Y", "SPACE"),
            new MenuInputHints.Hint("", "LB", "SHIFT"), new MenuInputHints.Hint("", "RB", "SYMBOLS"), new MenuInputHints.Hint("", "START", "DONE"));
        hints.GetComponent<Text>().alignment = TextAnchor.MiddleCenter;
        UITheme.Size(hints, 24f);

        Link(keys[0], keys[1], keys[2], keys[3], new[] { shiftKey, symbolsKey, space, delete }, new[] { dialog.Cancel, dialog.Confirm });
        keyboard = Keyboard.current;
        if (keyboard != null) keyboard.onTextInput += TypeCharacter;
        ShowKeys();
        ShowText();
        MenuNavigation.Focus(keys[2][4]);
    }

    private RectTransform Row()
    {
        RectTransform row = UITheme.NewRect("Keys", dialog.Content);
        UITheme.Columns(row.gameObject, UITheme.Space2);
        UITheme.Size(row, KeyHeight);
        return row;
    }

    private static Button Key(Transform row, string label, int size, Action press)
    {
        return UITheme.NewButton(row, label, UITheme.ButtonStyle.Secondary, () =>
        {
            // Enter on a real keyboard means done (Update), not the key that happens to be selected
            if (!EnterPressed()) press();
        }, size, KeyHeight);
    }

    // Left and right along a row, up and down to the key nearest in the next one; every edge wraps round
    private static void Link(params Button[][] rows)
    {
        for (int r = 0; r < rows.Length; r++)
        {
            Button[] row = rows[r], above = rows[(r + rows.Length - 1) % rows.Length], below = rows[(r + 1) % rows.Length];
            for (int c = 0; c < row.Length; c++)
                row[c].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = row[(c + row.Length - 1) % row.Length],
                    selectOnRight = row[(c + 1) % row.Length],
                    selectOnUp = above[(2 * c + 1) * above.Length / (2 * row.Length)],
                    selectOnDown = below[(2 * c + 1) * below.Length / (2 * row.Length)],
                };
        }
    }

    private static bool EnterPressed()
    {
        Keyboard k = Keyboard.current;
        return k != null && (k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame);
    }

    private char KeyAt(int row, int column)
    {
        char c = (symbols ? SymbolRows : LetterRows)[row][column];
        return shift ? char.ToUpperInvariant(c) : c;
    }

    private void Type(char c)
    {
        if (closed || field == null || (field.characterLimit > 0 && text.Length >= field.characterLimit)) return;
        if (field.onValidateInput != null) c = field.onValidateInput(text, text.Length, c);
        if (c == '\0') return;
        text += c;
        ShowText();
        // Shift is for one letter, as on a phone
        if (shift && char.IsLetter(c)) ToggleShift();
    }

    private void TypeCharacter(char c)
    {
        if (!char.IsControl(c)) Type(c);
    }

    private void Delete()
    {
        if (closed || text.Length == 0) return;
        text = text.Substring(0, text.Length - 1);
        ShowText();
    }

    private void ToggleShift()
    {
        shift = !shift;
        ShowKeys();
    }

    private void ToggleSymbols()
    {
        symbols = !symbols;
        ShowKeys();
    }

    private void ShowKeys()
    {
        for (int r = 0; r < keys.Length; r++)
            for (int c = 0; c < keys[r].Length; c++)
                keys[r][c].GetComponentInChildren<Text>().text = KeyAt(r, c).ToString();
        UITheme.SetSelected(shiftKey, shift);
        UITheme.SetLabel(symbolsKey, symbols ? "LETTERS" : "SYMBOLS");
    }

    private void ShowText()
    {
        string line = field.contentType == InputField.ContentType.Password ? new string('*', text.Length) : text;
        // The end of a long message: that's where the next letter goes
        if (line.Length > ShownCharacters) line = "..." + line.Substring(line.Length - ShownCharacters);
        shown.text = line + "|";
    }

    private void Update()
    {
        if (closed) return;
        if (field == null) { dialog.Close(); return; }
        Gamepad pad = Gamepad.current;
        if (EnterPressed() || (pad != null && pad.startButton.wasPressedThisFrame))
        {
            dialog.Close();
            Finish();
            return;
        }
        if (pad != null)
        {
            if (pad.buttonNorth.wasPressedThisFrame) Type(' ');
            if (pad.leftShoulder.wasPressedThisFrame) ToggleShift();
            if (pad.rightShoulder.wasPressedThisFrame) ToggleSymbols();
        }
        bool deleting = (pad != null && pad.buttonWest.isPressed) || (keyboard != null && keyboard.backspaceKey.isPressed);
        if (!deleting) deleteAt = 0f;
        else if (deleteAt <= 0f || Time.unscaledTime >= deleteAt)
        {
            Delete();
            deleteAt = Time.unscaledTime + (deleteAt <= 0f ? RepeatDelay : RepeatRate);
        }
    }

    private void Closed()
    {
        closed = true;
        open = false;
        closedFrame = Time.frameCount;
        if (keyboard != null) keyboard.onTextInput -= TypeCharacter;
    }

    // After the dialog has closed, as its DONE does
    private void Finish()
    {
        if (field == null) return;
        field.text = text;
        if (onDone == null) field.onEndEdit.Invoke(field.text);
        else if (!string.IsNullOrWhiteSpace(text)) onDone();
    }
}

// On a menu's text field: lets a controller type in it. Moving onto the field only selects it, and A opens
// GamepadKeyboard (with a keyboard's arrows, Enter starts typing in the field itself). A click or a tap
// types in it as usual.
[DefaultExecutionOrder(100)]
public class GamepadTextField : MonoBehaviour
{
    private InputField field;
    private string title, done;
    private Action onDone;

    public static void Attach(InputField field, string title, string done = "DONE", Action onDone = null)
    {
        GamepadTextField typing = field.gameObject.AddComponent<GamepadTextField>();
        typing.field = field;
        typing.title = title;
        typing.done = done;
        typing.onDone = onDone;
        typing.Refresh();
    }

    private void OnEnable()
    {
        MenuNavigation.DeviceChanged += Refresh;
        Refresh();
    }

    private void OnDisable() => MenuNavigation.DeviceChanged -= Refresh;

    private void Refresh()
    {
        // (On a touch screen the field keeps opening the phone's keyboard as soon as it's touched)
        if (field != null) field.shouldActivateOnSelect = !MenuNavigation.UsingGamepad && Touchscreen.current != null;
    }

    // After the field's own LateUpdate, which is where it starts being edited
    private void LateUpdate()
    {
        if (field == null || !field.isFocused || !MenuNavigation.UsingGamepad || !MenuNavigation.InMenu) return;
        GamepadKeyboard.Open(field, title, done, onDone);
    }
}
