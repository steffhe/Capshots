using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// A dropdown list for menu options with several choices (map, mode, bots, graphics, starting gun):
// clicking the option's button drops a list of every choice under it (above it if there's no room
// below), the current one highlighted. Picking one closes it; so does clicking anywhere else, Esc,
// a controller's B, or the button going away. With a controller, up and down move through the list
// (and only the list) and A picks. Built at runtime in the menu's style (UITheme).
public class OptionPicker : MonoBehaviour
{
    private const float Gap = 4f, Padding = 4f, MinRowHeight = 34f, MaxRowHeight = 44f;

    private static OptionPicker open;
    private static int closedFrame = -1;

    // Open, or closed this frame: Esc closing a list shouldn't also close the menu behind it
    public static bool Showing => open != null || closedFrame == Time.frameCount;

    private Button owner;
    private Action<int> onPick;
    private Action<int> onPreview;

    // Opens the list for owner (the option's button). onPick gets the index of the choice picked.
    public static void Open(Button owner, string[] options, int selected, Action<int> onPick, Action<int> onPreview = null, Sprite[] artwork = null, string[] details = null)
    {
        if (options == null || options.Length == 0) { Close(); return; }
        OptionPicker picker = Begin(owner, out Canvas canvas, out RectTransform coverRect);
        if (picker == null) return;
        picker.onPick = onPick;
        picker.onPreview = onPreview;
        GameObject cover = picker.gameObject;

        // Where the button is, in the cover's space
        RectTransform ownerRect = (RectTransform)owner.transform;
        Vector3[] corners = new Vector3[4];
        ownerRect.GetWorldCorners(corners);
        Vector2 min = coverRect.InverseTransformPoint(corners[0]);
        Vector2 max = coverRect.InverseTransformPoint(corners[2]);
        Rect screen = SafeRect(canvas, coverRect);
        float width = Mathf.Min(screen.width, Mathf.Max(max.x - min.x, details != null ? 480f : artwork != null ? 420f : 220f));
        float rowHeight = details != null ? 92f : artwork != null ? 78f : Mathf.Clamp((max.y - min.y) * 0.85f, MinRowHeight, MaxRowHeight);
        float height = Mathf.Min(options.Length * rowHeight + Padding * 2f, Mathf.Max(1f, screen.height - 12f));

        // Under the button, or over it if it would run off the bottom; kept on screen either way
        float top = min.y - Gap;
        if (top - height < screen.yMin && max.y + Gap + height <= screen.yMax) top = max.y + Gap + height;
        top = Mathf.Clamp(top, screen.yMin + height, screen.yMax);

        Image panel = UITheme.NewImage("List", cover.transform, UITheme.Panel, UITheme.PanelRadius);
        panel.raycastTarget = true; // clicks on the list's edges don't fall through to the cover
        UITheme.AddShadow(panel, 0.5f);
        UITheme.PanelChrome(panel, false);
        RectTransform panelRect = panel.rectTransform;
        panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0.5f);
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.anchoredPosition = new Vector2(Mathf.Clamp(min.x, screen.xMin, screen.xMax - width), top);
        panelRect.sizeDelta = new Vector2(width, height);

        ScrollRect scroll = UITheme.NewScroll(panelRect, out RectTransform content, 2f);
        scroll.viewport.offsetMin = new Vector2(Padding, Padding);
        scroll.viewport.offsetMax = new Vector2(-Padding, -Padding);
        Button[] rows = new Button[options.Length];
        for (int i = 0; i < options.Length; i++)
        {
            int index = i;
            GameObject row = new GameObject(options[i], typeof(RectTransform), typeof(Image), typeof(Button));
            RectTransform rowRect = (RectTransform)row.transform;
            rowRect.SetParent(content, false);
            UITheme.Size(rowRect, rowHeight - 2f);
            rowRect.anchorMin = new Vector2(0f, 1f);
            rowRect.anchorMax = new Vector2(1f, 1f);
            rowRect.pivot = new Vector2(0.5f, 1f);
            rowRect.anchoredPosition = new Vector2(0f, -Padding - i * rowHeight);
            rowRect.sizeDelta = new Vector2(-Padding * 2f, rowHeight - 2f);

            Button button = row.GetComponent<Button>();
            UITheme.StyleButtonBackground(button, i == selected ? UITheme.ButtonStyle.Primary : UITheme.ButtonStyle.Secondary, UITheme.ControlRadius);
            button.onClick.AddListener(() => picker.Pick(index));
            if (onPreview != null)
                PointerHover.Add(row, () => picker.Preview(index), () => picker.Preview(-1));
            rows[i] = button;

            Text label = UITheme.NewText("Label", row.transform, UITheme.MenuBodySize, UITheme.TextColor, TextAnchor.MiddleLeft);
            UITheme.Inset(label.rectTransform, 14f, 14f);
            label.text = options[i];
            label.color = i == selected ? UITheme.AccentInk : UITheme.TextColor;
            if (i == selected) UITheme.SetInkWeight(label, true);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 12;
            label.resizeTextMaxSize = 18;
            if (details != null && i < details.Length && !string.IsNullOrEmpty(details[i]))
            {
                label.rectTransform.anchorMin = new Vector2(0f, .62f);
                Text summary = UITheme.NewText("Summary", row.transform, 15, label.color, TextAnchor.MiddleLeft);
                UITheme.Inset(summary.rectTransform, 14f, 14f);
                summary.rectTransform.anchorMax = new Vector2(1f, .62f);
                if (i == selected) UITheme.SetInkWeight(summary, true);
                summary.supportRichText = false;
                summary.resizeTextForBestFit = true;
                summary.resizeTextMinSize = 11;
                summary.resizeTextMaxSize = 15;
                summary.horizontalOverflow = HorizontalWrapMode.Wrap;
                summary.text = details[i];
            }
            row.AddComponent<MenuSoundHook>();
            if (artwork != null && i < artwork.Length && artwork[i] != null && width >= 240f)
            {
                Image thumbnail = UITheme.NewImage("Arena Art", row.transform, Color.white, 0f);
                thumbnail.sprite = artwork[i];
                thumbnail.type = Image.Type.Simple;
                thumbnail.preserveAspect = true;
                UITheme.Place(thumbnail.rectTransform, new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(108f, 62f));
                UITheme.Inset(label.rectTransform, 126f, 12f);
            }
        }

        // A controller moves up and down the list, and can't wander off it to the buttons behind
        for (int i = 0; i < rows.Length; i++)
        {
            rows[i].navigation = new Navigation
            {
                mode = Navigation.Mode.Explicit,
                selectOnUp = rows[(i + rows.Length - 1) % rows.Length],
                selectOnDown = rows[(i + 1) % rows.Length],
            };
        }
        Canvas.ForceUpdateCanvases();
        int initial = Mathf.Clamp(selected, 0, rows.Length - 1);
        float overflow = content.rect.height - scroll.viewport.rect.height;
        if (overflow > 0f) scroll.verticalNormalizedPosition = 1f - Mathf.Clamp01((initial * rowHeight - height * 0.35f) / overflow);
        MenuNavigation.Focus(rows[initial]);
    }

    private static OptionPicker Begin(Button owner, out Canvas canvas, out RectTransform coverRect)
    {
        canvas = null;
        coverRect = null;
        Close();
        if (owner == null) return null;
        canvas = owner.GetComponentInParent<Canvas>();
        if (canvas == null) return null;
        canvas = canvas.rootCanvas;

        // A see-through cover over the whole screen: clicking it (anywhere but the list) closes the list
        GameObject cover = new GameObject("Option Picker", typeof(RectTransform), typeof(Image), typeof(Button));
        coverRect = (RectTransform)cover.transform;
        coverRect.SetParent(canvas.transform, false);
        coverRect.SetAsLastSibling();
        UITheme.Stretch(coverRect);
        Image coverImage = cover.GetComponent<Image>();
        coverImage.color = new Color(0f, 0f, 0f, 0f);
        Button coverButton = cover.GetComponent<Button>();
        coverButton.transition = Selectable.Transition.None;
        coverButton.navigation = new Navigation { mode = Navigation.Mode.None };
        OptionPicker picker = cover.AddComponent<OptionPicker>();
        coverButton.onClick.AddListener(picker.Dismiss);
        picker.owner = owner;
        open = picker;
        // A controller stays in the list, whatever it had selected before
        MenuNavigation.PushModal(coverRect);

        return picker;
    }

    private static Rect SafeRect(Canvas canvas, RectTransform coverRect)
    {
        Rect screen = coverRect.rect;
        Camera camera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        Rect safe = Screen.safeArea;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(coverRect, safe.min, camera, out Vector2 safeMin) &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(coverRect, safe.max, camera, out Vector2 safeMax))
        {
            Rect bounded = Rect.MinMaxRect(Mathf.Max(screen.xMin, safeMin.x), Mathf.Max(screen.yMin, safeMin.y),
                Mathf.Min(screen.xMax, safeMax.x), Mathf.Min(screen.yMax, safeMax.y));
            if (bounded.width > 12f && bounded.height > 12f) screen = bounded;
        }
        return screen;
    }

    // Share dismissal, focus restoration and input capture with dropdowns.
    private RectTransform customPanel;
    private Canvas panelCanvas;
    private Action panelBack, panelResize;
    private Rect lastSafeArea;

    internal static RectTransform OpenPanel(Button owner, string title, Vector2 size, Action back, Action resized)
    {
        OptionPicker picker = Begin(owner, out Canvas canvas, out RectTransform cover);
        if (picker == null) return null;
        cover.GetComponent<Image>().color = UITheme.Dim;
        Image panel = UITheme.NewImage(title, cover, UITheme.Panel, UITheme.PanelRadius);
        panel.raycastTarget = true;
        // Consume taps in the gaps between controls instead of closing the picker.
        panel.gameObject.AddComponent<UnityEngine.EventSystems.EventTrigger>();
        UITheme.AddShadow(panel, .5f);
        UITheme.PanelChrome(panel, false);
        picker.customPanel = panel.rectTransform;
        picker.panelCanvas = canvas;
        picker.panelBack = back;
        picker.panelResize = resized;
        picker.lastSafeArea = Screen.safeArea;
        picker.customPanel.sizeDelta = size;
        picker.FitPanel();
        return picker.customPanel;
    }

    private void FitPanel()
    {
        Rect safe = SafeRect(panelCanvas, (RectTransform)transform);
        Vector2 size = customPanel.sizeDelta;
        float scale = Mathf.Min(1f, Mathf.Min((safe.width - 24f) / size.x, (safe.height - 24f) / size.y));
        customPanel.localScale = Vector3.one * Mathf.Max(.01f, scale);
        customPanel.anchoredPosition = safe.center;
    }

    private void Dismiss()
    {
        if (open != this) return;
        if (panelBack != null) panelBack();
        else Close();
    }

    private void Preview(int index)
    {
        if (open == this) onPreview?.Invoke(index);
    }

    public static void Close()
    {
        if (open == null) return;
        closedFrame = Time.frameCount;
        Button owner = open.owner;
        // Gone at once (not at the end of the frame), so a controller's selection can't stay on it
        OptionPicker closing = open;
        open = null;
        closing.onPreview?.Invoke(-1);
        closing.gameObject.SetActive(false);
        MenuNavigation.PopModal(closing.transform);
        Destroy(closing.gameObject);
        // A controller goes back to the option's button
        MenuNavigation.Focus(owner);
    }

    private void Pick(int index)
    {
        Action<int> pick = onPick;
        Close();
        pick?.Invoke(index);
    }

    private void Update()
    {
        // The button went away (its tab or menu closed): so does the list
        if (owner == null || !owner.isActiveAndEnabled) { Close(); return; }
        if (customPanel != null)
        {
            if (lastSafeArea != Screen.safeArea)
            {
                lastSafeArea = Screen.safeArea;
                panelResize?.Invoke();
                if (open != this) return;
            }
            FitPanel();
        }
        Keyboard keyboard = Keyboard.current;
        if ((keyboard != null && keyboard.escapeKey.wasPressedThisFrame) || MenuNavigation.TakeBack())
        {
            MenuAudio.Pressed();
            Dismiss();
        }
    }

    private void OnDestroy()
    {
        if (open == this) open = null;
        MenuNavigation.PopModal(transform);
    }
}
