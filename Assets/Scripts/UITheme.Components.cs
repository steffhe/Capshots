using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;

// The menus' reusable building blocks, all built in code from UITheme's tokens (no templates are
// copied, so no scene listeners come along): buttons, action and mode cards, tab bars, settings
// rows with sliders / switches / selectors, a scrolling column, the profile and XP widget, input
// hints, a full-screen gradient, the safe-area root, cached map thumbnails, and modal dialogs
// (MenuDialog). Used by the Launcher, CustomizeMenu, SettingsMenu, Pause, the lobby card and the
// loading screen. Local presentation only.
public static partial class UITheme
{
    #region Sprites and art

    private static Sprite outline;
    private static readonly Sprite[] gradients = new Sprite[4];
    private static readonly Dictionary<int, Sprite> mapThumbnails = new Dictionary<int, Sprite>();

    // White, opaque at one side ('from': left, right, bottom or top) and smoothly clear at the other
    public static Sprite Gradient(Vector2 from)
    {
        int index = from.x < 0f ? 0 : from.x > 0f ? 1 : from.y < 0f ? 2 : 3;
        if (gradients[index] != null) return gradients[index];
        const int length = 128;
        bool horizontal = index < 2;
        bool reversed = index == 1 || index == 3;
        Texture2D tex = NewTexture("UITheme Gradient " + index, horizontal ? length : 1, horizontal ? 1 : length);
        Color32[] pixels = new Color32[length];
        for (int i = 0; i < length; i++)
        {
            float t = Mathf.SmoothStep(0f, 1f, (i + 0.5f) / length);
            if (reversed) t = 1f - t;
            pixels[i] = new Color32(255, 255, 255, (byte)(255f * (1f - t)));
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = tex.name;
        return gradients[index] = sprite;
    }

    // A rounded rectangle's outline only, 9-sliced like Rounded: a selected card's frame
    public static Sprite Outline
    {
        get
        {
            if (outline != null) return outline;
            int size = SpriteRadius * 2 + 2;
            const float thickness = 5f;
            Texture2D tex = NewTexture("UITheme Outline", size, size);
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    Vector2 c = new Vector2(Mathf.Clamp(p.x, SpriteRadius, size - SpriteRadius), Mathf.Clamp(p.y, SpriteRadius, size - SpriteRadius));
                    // Distance in from the rounded edge
                    float edge = SpriteRadius - Vector2.Distance(p, c);
                    if (p.x > SpriteRadius && p.x < size - SpriteRadius) edge = Mathf.Min(p.y, size - p.y);
                    else if (p.y > SpriteRadius && p.y < size - SpriteRadius) edge = Mathf.Min(p.x, size - p.x);
                    float alpha = Mathf.Clamp01(edge + 0.5f) * Mathf.Clamp01(thickness - edge + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            float border = SpriteRadius + 0.5f;
            outline = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            outline.name = tex.name;
            return outline;
        }
    }

    // The gold four-point Capshot star, kept for rewards, unlocks and Capshots
    public static Sprite RewardStar => Sparkle;

    // A map's thumbnail (Resources/MapThumbnails/<build index>), loaded once; null if it has none
    public static Sprite MapThumbnail(int buildIndex)
    {
        if (mapThumbnails.TryGetValue(buildIndex, out Sprite sprite)) return sprite;
        sprite = Resources.Load<Sprite>($"MapThumbnails/{buildIndex}");
        mapThumbnails[buildIndex] = sprite;
        return sprite;
    }

    #endregion

    #region Layout

    public static RectTransform NewRect(string name, Transform parent)
    {
        RectTransform rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        return rect;
    }

    // A full-screen rect kept inside the screen's safe area (MenuSafeArea): screens build into this
    public static RectTransform NewSafeArea(Transform parent, string name = "Safe Area")
    {
        RectTransform rect = NewRect(name, parent);
        Stretch(rect);
        rect.gameObject.AddComponent<MenuSafeArea>();
        return rect;
    }

    // A darkening gradient over the 3D scene behind menu controls, solid at 'from' (a side of the
    // screen: left, right, bottom or top) and clear towards the other side. Never blocks clicks.
    public static Image NewGradient(Transform parent, Vector2 from, Color color, float size = 0f)
    {
        Image image = NewImage("Gradient", parent, color, 0f);
        bool horizontal = from.x != 0f;
        image.sprite = Gradient(from);
        image.type = Image.Type.Simple;
        RectTransform r = image.rectTransform;
        Stretch(r);
        if (size > 0f)
        {
            if (horizontal)
            {
                r.anchorMin = new Vector2(from.x < 0f ? 0f : 1f, 0f);
                r.anchorMax = new Vector2(from.x < 0f ? 0f : 1f, 1f);
                r.pivot = new Vector2(from.x < 0f ? 0f : 1f, 0.5f);
                r.sizeDelta = new Vector2(size, 0f);
                r.anchoredPosition = Vector2.zero;
            }
            else
            {
                r.anchorMin = new Vector2(0f, from.y < 0f ? 0f : 1f);
                r.anchorMax = new Vector2(1f, from.y < 0f ? 0f : 1f);
                r.pivot = new Vector2(0.5f, from.y < 0f ? 0f : 1f);
                r.sizeDelta = new Vector2(0f, size);
                r.anchoredPosition = Vector2.zero;
            }
        }
        LayoutElement ignore = image.gameObject.AddComponent<LayoutElement>();
        ignore.ignoreLayout = true;
        return image;
    }

    // A vertical stack that lays its children out top to bottom at their preferred heights
    public static VerticalLayoutGroup Stack(GameObject go, float spacing, RectOffset padding = null)
    {
        VerticalLayoutGroup stack = go.GetComponent<VerticalLayoutGroup>();
        if (stack == null) stack = go.AddComponent<VerticalLayoutGroup>();
        stack.spacing = spacing;
        stack.padding = padding ?? new RectOffset();
        stack.childAlignment = TextAnchor.UpperLeft;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true;
        stack.childForceExpandHeight = false;
        return stack;
    }

    // A horizontal row whose children share its width equally
    public static HorizontalLayoutGroup Columns(GameObject go, float spacing)
    {
        HorizontalLayoutGroup row = go.GetComponent<HorizontalLayoutGroup>();
        if (row == null) row = go.AddComponent<HorizontalLayoutGroup>();
        row.spacing = spacing;
        row.childAlignment = TextAnchor.MiddleLeft;
        row.childControlWidth = row.childControlHeight = true;
        row.childForceExpandWidth = row.childForceExpandHeight = true;
        return row;
    }

    // Fixes an object's height (and optionally width) in a layout group
    public static LayoutElement Size(Component c, float height, float width = -1f)
    {
        LayoutElement e = c.GetComponent<LayoutElement>();
        if (e == null) e = c.gameObject.AddComponent<LayoutElement>();
        e.minHeight = e.preferredHeight = height;
        if (width >= 0f) e.minWidth = e.preferredWidth = width;
        RectTransform r = c.transform as RectTransform;
        if (r != null) r.sizeDelta = new Vector2(width >= 0f ? width : r.sizeDelta.x, height);
        return e;
    }

    // A vertically scrolling area filling 'parent'; its content stacks children (Stack). Clipped
    // with a RectMask2D (no stencil). Controller selection scrolls it (MenuNavigation.ScrollIntoView).
    public static ScrollRect NewScroll(Transform parent, out RectTransform content, float spacing = Space3, bool showScrollbar = false)
    {
        RectTransform viewport = NewRect("Scroll", parent);
        Stretch(viewport);
        viewport.gameObject.AddComponent<RectMask2D>();
        // Something to drag and wheel over between the rows
        Image hit = viewport.gameObject.AddComponent<Image>();
        hit.color = Color.clear;
        ScrollRect scroll = viewport.gameObject.AddComponent<ScrollRect>();

        content = NewRect("Content", viewport);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.offsetMin = content.offsetMax = Vector2.zero;
        Stack(content.gameObject, spacing);
        ContentSizeFitter fit = content.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scroll.viewport = viewport;
        scroll.content = content;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 40f;
        scroll.inertia = true;
        scroll.decelerationRate = 0.08f;
        if (showScrollbar)
        {
            viewport.offsetMax = new Vector2(-14f, 0f);
            Image rail = NewImage("Scrollbar", parent, Track, 4f);
            RectTransform rr = rail.rectTransform;
            rr.anchorMin = new Vector2(1f, 0f);
            rr.anchorMax = Vector2.one;
            rr.offsetMin = new Vector2(-8f, 3f);
            rr.offsetMax = new Vector2(0f, -3f);
            rail.raycastTarget = true;
            RectTransform slide = NewRect("Slide", rr);
            Stretch(slide);
            Image handle = NewImage("Handle", slide, MutedText, 4f);
            Stretch(handle.rectTransform);
            handle.raycastTarget = true;
            Scrollbar bar = rail.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.handleRect = handle.rectTransform;
            bar.targetGraphic = handle;
            bar.size = 1f;
            bar.value = 1f;
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        }
        return scroll;
    }

    #endregion

    #region Text

    // A left-aligned, single-line text sized for a layout group
    public static Text NewLabel(Transform parent, string text, int size, Color color, TextAnchor alignment = TextAnchor.MiddleLeft, float height = -1f)
    {
        Text label = NewText("Label", parent, size, color, alignment);
        label.text = text;
        Size(label, height > 0f ? height : size + 10f);
        return label;
    }

    // Places a text in a band of its parent, from the top: inset left / right, at y down, h tall
    public static Text TextBand(Transform parent, string name, string value, int size, Color color, float left, float right, float top, float height, TextAnchor alignment = TextAnchor.MiddleLeft)
    {
        Text text = NewText(name, parent, size, color, alignment);
        text.text = value;
        RectTransform r = text.rectTransform;
        r.anchorMin = new Vector2(0f, 1f);
        r.anchorMax = new Vector2(1f, 1f);
        r.pivot = new Vector2(0.5f, 1f);
        r.offsetMin = new Vector2(left, -top - height);
        r.offsetMax = new Vector2(-right, -top);
        return text;
    }

    // A small rounded tag ("NEW", "EQUIPPED", "LVL 12"), anchored at a corner of its parent
    public static Image NewTag(Transform parent, string label, Color fill, Color ink, Vector2 corner, Vector2 offset)
    {
        Image tag = NewImage("Tag", parent, fill, ControlRadius);
        Text text = NewText("Text", tag.transform, MenuCaptionSize - 1, ink, TextAnchor.MiddleCenter);
        text.text = label;
        SetFont(text, FontRole.Data);
        Place(tag.rectTransform, corner, offset, new Vector2(text.preferredWidth + 14f, 20f));
        LayoutElement ignore = tag.gameObject.AddComponent<LayoutElement>();
        ignore.ignoreLayout = true;
        return tag;
    }

    public static void SetTag(Image tag, string label)
    {
        if (tag == null) return;
        Text text = tag.GetComponentInChildren<Text>(true);
        if (text == null) return;
        text.text = label;
        tag.rectTransform.sizeDelta = new Vector2(text.preferredWidth + 14f, tag.rectTransform.sizeDelta.y);
    }

    #endregion

    #region Buttons and cards

    // A button built from scratch: rounded plate, centred upper-case label, hover / focus rail,
    // menu sounds. onClick is its only listener (plus MenuSoundHook's).
    public static Button NewButton(Transform parent, string label, ButtonStyle style, UnityAction onClick, int fontSize = MenuBodySize, float height = 52f)
    {
        GameObject go = new GameObject(label, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Button button = go.GetComponent<Button>();
        button.targetGraphic = go.GetComponent<Image>();
        Text text = NewText("Text", go.transform, fontSize, TextColor, TextAnchor.MiddleCenter);
        text.text = label;
        Inset(text.rectTransform, Space3, Space3);
        StyleButton(button, style, fontSize);
        go.AddComponent<MenuSoundHook>();
        if (onClick != null) button.onClick.AddListener(onClick);
        Size(button, height);
        ((RectTransform)go.transform).sizeDelta = new Vector2(260f, height);
        return button;
    }

    public static void SetLabel(Button button, string label)
    {
        Text text = button != null ? button.transform.Find("Text")?.GetComponent<Text>() : null;
        if (text != null) text.text = label.Contains("<") ? label : label.ToUpperInvariant();
    }

    // A card: a title, a muted description under it and an optional chevron, on a secondary (or
    // primary) plate. With an icon or thumbnail on the left when given. Quick Play, Create / Join /
    // Range, the match setup's mode cards and the welcome's shooting range suggestion.
    public static Button NewCard(Transform parent, string title, string description, ButtonStyle style, UnityAction onClick,
        float height = 84f, Sprite art = null, bool chevron = true, int titleSize = MenuHeadingSize)
    {
        GameObject go = new GameObject(title, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        Button button = go.GetComponent<Button>();
        button.targetGraphic = go.GetComponent<Image>();
        StyleButtonBackground(button, style, ControlRadius);
        go.AddComponent<MenuSoundHook>();
        if (onClick != null) button.onClick.AddListener(onClick);
        Size(button, height);

        float left = Space5;
        if (art != null)
        {
            Image thumb = NewImage("Art", go.transform, Color.white, 4f);
            thumb.sprite = art;
            thumb.type = Image.Type.Simple;
            thumb.preserveAspect = true;
            float h = height - Space4;
            Place(thumb.rectTransform, new Vector2(0f, 0.5f), new Vector2(Space2, 0f), new Vector2(h * 1.6f, h));
            left = Space2 * 2f + h * 1.6f;
        }
        bool primary = style == ButtonStyle.Primary;
        Color ink = primary ? AccentInk : TextColor;
        Color muted = primary ? AccentInk : MutedText;
        float right = chevron ? 48f : Space4;
        bool twoLines = !string.IsNullOrEmpty(description);
        float titleHeight = titleSize + 8f;
        // On a phone a description is a size up (it's read at arm's length on a small screen), if the card has room
        int descriptionSize = IsPhone && height - titleHeight - MenuBodySize - 6f >= Space2 * 2f ? MenuBodySize - 1 : MenuLabelSize;
        float top = twoLines ? (height - titleHeight - descriptionSize - 6f) * 0.5f : (height - titleHeight) * 0.5f;
        SetInkWeight(TextBand(go.transform, "Title", title.ToUpperInvariant(), titleSize, ink, left, right, top, titleHeight), primary);
        if (twoLines)
        {
            Text line = SetFont(TextBand(go.transform, "Description", description, descriptionSize, muted, left, right, top + titleHeight, descriptionSize + 6f), FontRole.Body);
            SetInkWeight(line, primary);
        }
        if (chevron)
        {
            Text mark = NewText("Chevron", go.transform, 34, style == ButtonStyle.Primary ? AccentInk : MutedText, TextAnchor.MiddleCenter);
            mark.text = "\u203A";
            Place(mark.rectTransform, new Vector2(1f, 0.5f), new Vector2(-14f, 2f), new Vector2(28f, 40f));
        }
        return button;
    }

    // Procedural pictograms keep menu artwork consistent without external textures.
    public static void AddCardIcon(Button card, string kind, Color ink, bool compact = false)
    {
        RectTransform root = NewRect("Pictogram", card.transform);
        Place(root, new Vector2(0f, 0.5f), new Vector2(16f, 0f), new Vector2(32f, 32f));
        if (compact) root.localScale = Vector3.one * .62f;
        void Bar(float x, float y, float w, float h, float angle = 0f)
        {
            Image bar = NewImage("Stroke", root, ink, 1f);
            Place(bar.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(x, y), new Vector2(w, h));
            bar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, angle);
            bar.raycastTarget = false;
        }
        void Dot(float x, float y, float size)
        {
            Image dot = NewImage("Dot", root, ink, 0f);
            dot.sprite = Rounded;
            dot.type = Image.Type.Simple;
            Place(dot.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(x, y), Vector2.one * size);
            dot.raycastTarget = false;
        }
        void Cap(float x, float y)
        {
            Bar(x - 2f, y + 3f, 15f, 8f);
            Bar(x + 3f, y - 2f, 23f, 3f);
        }
        switch (kind)
        {
            case "copy": Bar(-4, 9, 14, 2); Bar(-10, 2, 2, 16); Bar(4, 4, 14, 2); Bar(4, -10, 14, 2); Bar(-3, -3, 2, 16); Bar(11, -3, 2, 16); break;
            case "qr": foreach (Vector2 p in new[] { new Vector2(-7,7), new Vector2(7,7), new Vector2(-7,-7) }) { Bar(p.x,p.y,10,10); } Bar(7,-7,5,5); Bar(12,-12,3,3); break;
            case "share": Bar(0,-8,20,2); Bar(-10,-4,2,10); Bar(10,-4,2,10); Bar(0,2,2,19); Bar(-4,7,12,2,45); Bar(4,7,12,2,-45); break;
            case "jump": Bar(0,-1,3,19); Bar(-5,6,14,3,45); Bar(5,6,14,3,-45); Bar(0,-12,18,2); break;
            case "crouch": Bar(0,1,3,19); Bar(-5,-6,14,3,-45); Bar(5,-6,14,3,45); Bar(0,12,18,2); break;
            case "fire": Bar(-2,0,19,6); Bar(-5,-5,4,9); Bar(12,0,5,2); Bar(11,6,6,2,35); Bar(11,-6,6,2,-35); break;
            case "cheer": Bar(0,0,3,25); Bar(0,0,25,3); Bar(0,0,17,2,45); Bar(0,0,17,2,-45); break;
            case "lock": Bar(0f, -4f, 18f, 13f); Bar(-6f, 6f, 3f, 9f); Bar(6f, 6f, 3f, 9f); Bar(0f, 10f, 15f, 3f); break;
            case "check": Bar(-6f, -2f, 11f, 3f, -45f); Bar(3f, 1f, 19f, 3f, 50f); break;
            case "crown": Bar(0,-7,24,3); Bar(-10,0,3,14,-18); Bar(10,0,3,14,18); Bar(-5,2,11,3,-45); Bar(5,2,11,3,45); Dot(0,8,4); break;
            case "play": Bar(0f, 5f, 19f, 3f, -32f); Bar(0f, -5f, 19f, 3f, 32f); Bar(-8f, 0f, 3f, 20f); break;
            case "create": Bar(0f, 0f, 23f, 3f); Bar(0f, 0f, 3f, 23f); break;
            case "join": Bar(-4f, 0f, 20f, 3f); Bar(3f, 5f, 13f, 3f, -45f); Bar(3f, -5f, 13f, 3f, 45f); Bar(12f, 0f, 3f, 25f); break;
            case "team": Dot(-8f, 5f, 9f); Dot(8f, 5f, 9f); Bar(-8f, -5f, 12f, 6f); Bar(8f, -5f, 12f, 6f); break;
            case "cap": Cap(0f, 0f); break;
            case "teamcap": Cap(-4f, 6f); Cap(3f, -6f); break;
            case "gold": Cap(0f, -4f); Bar(10f, 10f, 10f, 2f); Bar(10f, 10f, 2f, 10f); break;
            case "heist": Cap(-3f, 5f); Bar(0f, -8f, 23f, 2f); Bar(8f, -5f, 8f, 2f, -45f); Bar(8f, -11f, 8f, 2f, 45f); break;
            case "domination": Dot(0f, 9f, 8f); Dot(-9f, -7f, 8f); Dot(9f, -7f, 8f); break;
            case "gun": Bar(-3f, -8f, 12f, 3f); Bar(0f, 0f, 20f, 3f); Bar(3f, 8f, 26f, 3f); break;
            case "practice": Dot(0f, 0f, 11f); Bar(0f, -11f, 22f, 3f); Bar(-11f, -5f, 3f, 12f); Bar(11f, -5f, 3f, 12f); break;
            default: Dot(0f, 0f, 5f); Bar(0f, 11f, 2f, 8f); Bar(0f, -11f, 2f, 8f); Bar(11f, 0f, 8f, 2f); Bar(-11f, 0f, 8f, 2f); break;
        }
        foreach (string name in compact ? new[] { "Text" } : new[] { "Title", "Description" })
        {
            Transform child = card.transform.Find(name);
            if (child == null) continue;
            RectTransform rect = (RectTransform)child;
            rect.offsetMin = new Vector2(compact ? 28f : 58f, rect.offsetMin.y);
            if (compact) rect.offsetMax = new Vector2(-4f, rect.offsetMax.y);
            Text label = child.GetComponent<Text>();
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = Mathf.Max(11, label.fontSize - 3);
            label.resizeTextMaxSize = label.fontSize;
        }
    }

    public static void SetCardText(Button card, string title, string description = null)
    {
        if (card == null) return;
        Text t = card.transform.Find("Title")?.GetComponent<Text>();
        if (t != null && title != null) t.text = title.ToUpperInvariant();
        Text d = card.transform.Find("Description")?.GetComponent<Text>();
        if (d != null && description != null) d.text = description;
    }

    // A selected card (the chosen mode, the equipped hat): a cyan outline and a faint cyan wash
    public static void SetSelected(Selectable card, bool selected, Color? color = null)
    {
        if (card == null) return;
        Transform existing = card.transform.Find("Selected");
        Image frame = existing != null ? existing.GetComponent<Image>() : null;
        if (frame == null)
        {
            if (!selected) return;
            frame = NewImage("Selected", card.transform, Accent, 0f);
            frame.sprite = Outline;
            frame.type = Image.Type.Sliced;
            frame.pixelsPerUnitMultiplier = CornerMultiplier(frame, ControlRadius);
            Stretch(frame.rectTransform);
            LayoutElement ignore = frame.gameObject.AddComponent<LayoutElement>();
            ignore.ignoreLayout = true;
            Image wash = NewImage("Wash", frame.transform, AccentTint, ControlRadius);
            Stretch(wash.rectTransform);
        }
        Color c = color ?? Accent;
        frame.color = c;
        Image washImage = frame.transform.Find("Wash")?.GetComponent<Image>();
        if (washImage != null) washImage.color = new Color(c.r, c.g, c.b, 0.12f);
        frame.gameObject.SetActive(selected);
    }

    #endregion

    #region Tabs

    // A row (or column) of tabs: the active one in full text with a cyan underline (or a cyan bar
    // and wash in a vertical list), the others muted. Select changes it; LB / RB call Step.
    public class Tabs
    {
        public readonly List<Button> Buttons = new List<Button>();
        public RectTransform Root;
        public int Index { get; private set; } = -1;
        private readonly Action<int> changed;
        private readonly bool vertical;

        public Tabs(Action<int> changed, bool vertical)
        {
            this.changed = changed;
            this.vertical = vertical;
        }

        public void Select(int index, bool notify = true)
        {
            if (index < 0 || index >= Buttons.Count) return;
            Index = index;
            for (int i = 0; i < Buttons.Count; i++)
            {
                bool on = i == index;
                Button b = Buttons[i];
                Text label = b.transform.Find("Text")?.GetComponent<Text>();
                if (label != null) label.color = on ? (vertical ? AccentText : TextColor) : MutedText;
                Transform mark = b.transform.Find("Active");
                if (mark != null) mark.gameObject.SetActive(on);
            }
            if (notify) changed?.Invoke(index);
        }

        public void Step(int delta)
        {
            if (Buttons.Count == 0) return;
            Select(MenuRules.StepTab(Mathf.Max(0, Index), delta, Buttons.Count));
            Button now = Buttons[Index];
            if (MenuNavigation.UsingGamepad) MenuNavigation.Focus(now);
        }

        public Button Add(string label, int fontSize)
        {
            int index = Buttons.Count;
            Button b = NewButton(Root, label, ButtonStyle.Ghost, () => Select(index), fontSize, vertical ? 48f : 44f);
            ColorBlock colors = b.colors;
            colors.normalColor = colors.selectedColor = new Color(1f, 1f, 1f, 0f);
            colors.highlightedColor = new Color(1f, 1f, 1f, 0.06f);
            b.colors = colors;
            Text text = b.transform.Find("Text").GetComponent<Text>();
            if (vertical)
            {
                colors.normalColor = colors.selectedColor = Panel;
                colors.highlightedColor = SurfaceHover;
                colors.pressedColor = Surface;
                b.colors = colors;
                text.alignment = TextAnchor.MiddleLeft;
                Inset(text.rectTransform, Space4, Space2);
                Image wash = NewImage("Active", b.transform, AccentTint, ControlRadius);
                Stretch(wash.rectTransform);
                wash.transform.SetAsFirstSibling();
                Image bar = NewImage("Bar", wash.transform, Accent, 1.5f);
                Place(bar.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(3f, 26f));
            }
            else
            {
                Size(b, 44f, text.preferredWidth + Space5 * 2f);
                Image line = NewImage("Active", b.transform, Accent, 1.5f);
                RectTransform r = line.rectTransform;
                r.anchorMin = new Vector2(0f, 0f);
                r.anchorMax = new Vector2(1f, 0f);
                r.pivot = new Vector2(0.5f, 0f);
                r.offsetMin = new Vector2(Space4, 0f);
                r.offsetMax = new Vector2(-Space4, 3f);
            }
            // The rail would double up with the underline / bar
            MenuButtonFx fx = b.GetComponent<MenuButtonFx>();
            if (fx != null)
            {
                Transform rail = b.transform.Find("Rail");
                if (rail != null) UnityEngine.Object.Destroy(rail.gameObject);
                UnityEngine.Object.Destroy(fx);
            }
            Buttons.Add(b);
            return b;
        }
    }

    public static Tabs NewTabs(Transform parent, IList<string> labels, Action<int> changed, bool vertical = false, int fontSize = MenuLabelSize + 1)
    {
        Tabs tabs = new Tabs(changed, vertical);
        tabs.Root = NewRect("Tabs", parent);
        if (vertical) Stack(tabs.Root.gameObject, Space1);
        else
        {
            HorizontalLayoutGroup row = tabs.Root.gameObject.AddComponent<HorizontalLayoutGroup>();
            row.spacing = Space1;
            row.childAlignment = TextAnchor.MiddleLeft;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = row.childForceExpandHeight = false;
        }
        for (int i = 0; i < labels.Count; i++) tabs.Add(labels[i], fontSize);
        return tabs;
    }

    #endregion

    #region Settings rows

    public const float SettingRowHeight = 60f;

    // A settings row: its name (and an optional muted caption) on the left, a slot for its control on
    // the right (returned). Sized for a Stack.
    public static RectTransform NewSettingRow(Transform parent, string label, string caption = null, float height = SettingRowHeight, float controlWidth = 380f)
    {
        Image row = NewImage(label, parent, new Color(Surface.r, Surface.g, Surface.b, 0.22f), ControlRadius);
        Size(row, height);
        // Captions explain; on a phone the row keeps just its name, so the screen isn't full of small print
        bool two = !string.IsNullOrEmpty(caption) && !IsPhone;
        float top = two ? (height - 46f) * 0.5f : (height - 26f) * 0.5f;
        TextBand(row.transform, "Name", label.ToUpperInvariant(), MenuBodySize, TextColor, Space5, controlWidth + Space5, top, 26f);
        if (two)
        {
            Text detail = TextBand(row.transform, "Caption", caption, MenuCaptionSize + 2,
                Color.Lerp(MutedText, TextColor, .4f), Space5, controlWidth + Space5, top + 26f, 20f);
            SetFont(detail, FontRole.Body);
            detail.resizeTextMinSize = MenuCaptionSize;
            detail.resizeTextMaxSize = MenuCaptionSize + 2;
            detail.resizeTextForBestFit = true;
        }
        RectTransform slot = NewRect("Control", row.transform);
        slot.anchorMin = new Vector2(1f, 0f);
        slot.anchorMax = new Vector2(1f, 1f);
        slot.pivot = new Vector2(1f, 0.5f);
        slot.offsetMin = new Vector2(-controlWidth - Space4, Space2);
        slot.offsetMax = new Vector2(-Space4, -Space2);
        return slot;
    }

    // A slider built from scratch with a value readout on its right ("75%", "1.20x"). format turns
    // the value into the readout. typed makes the readout a box a number can be typed into.
    public static Slider NewSlider(Transform slot, float min, float max, bool whole, float value, Func<float, string> format, UnityAction<float> onChange, bool typed = false)
    {
        RectTransform root = NewRect("Slider", slot);
        Stretch(root);
        root.offsetMax = new Vector2(-84f, 0f);
        Slider slider = root.gameObject.AddComponent<Slider>();

        Image track = NewImage("Background", root, Track, 3f);
        RectTransform t = track.rectTransform;
        t.anchorMin = new Vector2(0f, 0.5f);
        t.anchorMax = new Vector2(1f, 0.5f);
        t.sizeDelta = new Vector2(0f, 6f);

        RectTransform fillArea = NewRect("Fill Area", root);
        fillArea.anchorMin = new Vector2(0f, 0.5f);
        fillArea.anchorMax = new Vector2(1f, 0.5f);
        fillArea.sizeDelta = new Vector2(0f, 6f);
        Image fill = NewImage("Fill", fillArea, Accent, 3f);
        fill.rectTransform.sizeDelta = Vector2.zero;

        RectTransform handleArea = NewRect("Handle Slide Area", root);
        Stretch(handleArea);
        handleArea.offsetMin = new Vector2(9f, 0f);
        handleArea.offsetMax = new Vector2(-9f, 0f);
        Image handle = NewImage("Handle", handleArea, Color.white, 9f);
        handle.raycastTarget = true;
        // Sized and placed by StyleSlider, below

        // The whole row's height takes clicks and drags, not just the thin track
        Image hit = root.gameObject.AddComponent<Image>();
        hit.color = Color.clear;

        slider.fillRect = fill.rectTransform;
        slider.handleRect = handle.rectTransform;
        slider.targetGraphic = handle;
        slider.direction = Slider.Direction.LeftToRight;
        slider.minValue = min;
        slider.maxValue = max;
        slider.wholeNumbers = whole;
        slider.SetValueWithoutNotify(value);
        StyleSlider(slider);

        Text readout = NewText("Value", slot, MenuBodySize, TextColor, TextAnchor.MiddleRight);
        SetFont(readout, FontRole.Data);
        readout.rectTransform.anchorMin = new Vector2(1f, 0f);
        readout.rectTransform.anchorMax = new Vector2(1f, 1f);
        readout.rectTransform.pivot = new Vector2(1f, 0.5f);
        readout.rectTransform.sizeDelta = new Vector2(76f, 0f);
        readout.rectTransform.anchoredPosition = Vector2.zero;
        readout.text = format(value);
        InputField field = null;
        if (typed)
        {
            Image box = NewImage("Value Box", slot, Track, 6f);
            // NewImage makes images ignore the pointer: the box has to take clicks to be typed in
            box.raycastTarget = true;
            RectTransform b = box.rectTransform;
            b.anchorMin = new Vector2(1f, 0.5f);
            b.anchorMax = new Vector2(1f, 0.5f);
            b.pivot = new Vector2(1f, 0.5f);
            b.sizeDelta = new Vector2(76f, 36f);
            b.anchoredPosition = Vector2.zero;
            readout.rectTransform.SetParent(b, false);
            Stretch(readout.rectTransform);
            readout.alignment = TextAnchor.MiddleCenter;
            readout.supportRichText = false;
            readout.horizontalOverflow = HorizontalWrapMode.Wrap;
            field = box.gameObject.AddComponent<InputField>();
            field.textComponent = readout;
            field.targetGraphic = box;
            field.lineType = InputField.LineType.SingleLine;
            field.contentType = whole ? InputField.ContentType.IntegerNumber : InputField.ContentType.DecimalNumber;
            field.characterLimit = 6;
            // A controller has the slider itself; stopping on the box would only be in its way
            field.navigation = new Navigation { mode = Navigation.Mode.None };
            field.SetTextWithoutNotify(format(value));
            InputField f = field;
            field.onEndEdit.AddListener(s =>
            {
                if (float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float typedValue))
                    slider.value = Mathf.Clamp(typedValue, min, max);
                f.SetTextWithoutNotify(format(slider.value));
            });
        }
        slider.onValueChanged.AddListener(v =>
        {
            if (field != null) field.SetTextWithoutNotify(format(v));
            else readout.text = format(v);
        });
        if (onChange != null) slider.onValueChanged.AddListener(onChange);
        return slider;
    }

    // Updates a slider made by NewSlider without calling its change handler (but with its readout)
    public static void SetSlider(Slider slider, float value, Func<float, string> format)
    {
        if (slider == null) return;
        slider.SetValueWithoutNotify(value);
        InputField field = slider.transform.parent.GetComponentInChildren<InputField>();
        if (field != null)
        {
            field.SetTextWithoutNotify(format(value));
            return;
        }
        Text readout = slider.transform.parent.Find("Value")?.GetComponent<Text>();
        if (readout != null) readout.text = format(value);
    }

    // An on / off switch filling its slot's right end: pressing it flips it
    public static Button NewSwitch(Transform slot, bool on, Action<bool> onChange)
    {
        Button button = NewButton(slot, "", ButtonStyle.Ghost, null, MenuBodySize, 40f);
        RectTransform r = (RectTransform)button.transform;
        r.anchorMin = r.anchorMax = new Vector2(1f, 0.5f);
        r.pivot = new Vector2(1f, 0.5f);
        r.anchoredPosition = Vector2.zero;
        r.sizeDelta = new Vector2(150f, 40f);
        Text state = button.transform.Find("Text").GetComponent<Text>();
        state.alignment = TextAnchor.MiddleLeft;
        state.fontSize = MenuLabelSize;
        AddSwitch(button);
        bool value = on;
        SetSwitchState(button, value);
        button.onClick.AddListener(() =>
        {
            value = !value;
            SetSwitchState(button, value);
            onChange?.Invoke(value);
        });
        return button;
    }

    // Shows a switch's state; the next press flips from this
    public static void SetSwitchState(Button button, bool on)
    {
        SetSwitch(button, on);
        Text state = button != null ? button.transform.Find("Text")?.GetComponent<Text>() : null;
        if (state != null)
        {
            state.text = on ? "ON" : "OFF";
            state.color = on ? AccentText : MutedText;
        }
    }

    // A selector filling its slot: the value and a chevron. Pressing it opens a list (OptionPicker)
    // or steps on, as onClick decides.
    public static Button NewSelector(Transform slot, string value, UnityAction onClick, bool cycle = false)
    {
        Button button = NewButton(slot, value, ButtonStyle.Secondary, onClick, MenuBodySize, 44f);
        Stretch((RectTransform)button.transform);
        if (cycle) StyleCycle(button, MenuBodySize);
        else StyleSelector(button, MenuBodySize);
        return button;
    }

    #endregion

    #region Profile

    // The player's name, level badge and XP bar (the main menu's top right, the welcome screen)
    public class Profile
    {
        public RectTransform Root;
        public Text Name, Level, Xp, Badge;
        public Image Fill;

        public void Refresh(ProfileData profile)
        {
            if (profile == null) return;
            if (Name != null) Name.text = TextRules.Escape(string.IsNullOrEmpty(profile.username) ? "PLAYER" : profile.username);
            if (Badge != null) Badge.text = profile.level.ToString();
            if (Level != null) Level.text = $"LEVEL {profile.level}";
            if (Xp != null) Xp.text = $"{profile.xp:N0} / {ProfileData.XpToNextLevel(profile.level):N0} XP";
            if (Fill != null) Fill.rectTransform.anchorMax = new Vector2(Mathf.Max(0.02f, MenuRules.XpProgress(profile.xp, profile.level)), 1f);
        }
    }

    public static Profile NewProfile(Transform parent, float width = 360f)
    {
        Profile p = new Profile();
        Image plate = NewImage("Profile", parent, Panel, PanelRadius);
        p.Root = plate.rectTransform;
        p.Root.sizeDelta = new Vector2(width, 76f);

        Image badge = NewImage("Badge", plate.transform, Accent, ControlRadius);
        Place(badge.rectTransform, new Vector2(0f, 0.5f), new Vector2(Space3, 0f), new Vector2(52f, 52f));
        p.Badge = NewText("Level", badge.transform, MenuHeadingSize + 2, AccentInk, TextAnchor.MiddleCenter);
        SetFont(p.Badge, FontRole.Data);

        const float left = Space3 + 52f + Space3;
        p.Name = TextBand(plate.transform, "Name", "", MenuBodySize, TextColor, left, Space4, 10f, 24f);
        p.Name.horizontalOverflow = HorizontalWrapMode.Wrap;
        p.Level = TextBand(plate.transform, "Level Text", "", MenuCaptionSize, AccentText, left, Space4, 36f, 16f);
        p.Xp = TextBand(plate.transform, "XP", "", MenuCaptionSize, MutedText, left, Space4, 36f, 16f, TextAnchor.MiddleRight);

        Image track = NewImage("XP Track", plate.transform, Track, 2f);
        RectTransform t = track.rectTransform;
        t.anchorMin = new Vector2(0f, 0f);
        t.anchorMax = new Vector2(1f, 0f);
        t.pivot = new Vector2(0.5f, 0f);
        t.offsetMin = new Vector2(left, 12f);
        t.offsetMax = new Vector2(-Space4, 16f);
        p.Fill = NewImage("XP Fill", track.transform, Accent, 2f);
        RectTransform f = p.Fill.rectTransform;
        f.anchorMin = Vector2.zero;
        f.anchorMax = new Vector2(0.02f, 1f);
        f.offsetMin = f.offsetMax = Vector2.zero;
        return p;
    }

    #endregion
}

// Keeps a full-screen rect inside Screen.safeArea (notches, rounded corners on phones), checking
// for a change once a frame: one of these per screen, not per control
[RequireComponent(typeof(RectTransform))]
public class MenuSafeArea : MonoBehaviour
{
    private Rect applied;
    private Vector2Int screen;

    private void OnEnable() => Apply();

    private void Update()
    {
        if (Screen.safeArea != applied || screen.x != Screen.width || screen.y != Screen.height) Apply();
    }

    private void Apply()
    {
        applied = Screen.safeArea;
        screen = new Vector2Int(Screen.width, Screen.height);
        MenuRules.SafeAnchors(applied.x, applied.y, applied.width, applied.height, Screen.width, Screen.height,
            out float minX, out float minY, out float maxX, out float maxY);
        RectTransform rect = (RectTransform)transform;
        rect.anchorMin = new Vector2(minX, minY);
        rect.anchorMax = new Vector2(maxX, maxY);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}

// Contextual input hints along a screen's bottom ("[ESC] BACK   [Q] [E] TABS"), shown for the
// keyboard or the controller, whichever is in use. Refreshes only when the device changes
// (MenuNavigation.DeviceChanged) or Set is called; no per-frame work. Hidden on touch-only devices.
public class MenuInputHints : MonoBehaviour
{
    public struct Hint
    {
        public string key, pad, label;
        public Hint(string key, string pad, string label) { this.key = key; this.pad = pad; this.label = label; }
    }

    private Text text;
    private Hint[] hints = new Hint[0];

    public static MenuInputHints Add(Transform parent, params Hint[] hints)
    {
        Text text = UITheme.NewText("Input Hints", parent, UITheme.MenuCaptionSize + 1, UITheme.MutedText, TextAnchor.MiddleRight);
        MenuInputHints h = text.gameObject.AddComponent<MenuInputHints>();
        h.text = text;
        h.Set(hints);
        return h;
    }

    // The hints of a tabbed panel (Settings, Customize) opened from the pause menu, where the pause
    // menu's own hints are hidden: at the screen's bottom like them, hidden until the panel opens.
    // Esc there resumes the match; B goes back to the pause menu.
    public static MenuInputHints AddPausePanel(Transform pauseAnchor)
    {
        MenuInputHints h = Add(pauseAnchor, new Hint("ENTER", "A", "SELECT"), new Hint("", "LB / RB", "TABS"),
            new Hint("ESC", "", "RESUME"), new Hint("", "B", "BACK"));
        UITheme.Place((RectTransform)h.transform, new Vector2(0.5f, 0f), new Vector2(0f, 32f), new Vector2(1000f, 28f));
        h.text.alignment = TextAnchor.MiddleCenter;
        h.gameObject.SetActive(false);
        return h;
    }

    public void Set(params Hint[] value)
    {
        hints = value ?? new Hint[0];
        Refresh();
    }

    private void OnEnable()
    {
        MenuNavigation.DeviceChanged += Refresh;
        Refresh();
    }

    private void OnDisable() => MenuNavigation.DeviceChanged -= Refresh;

    private void Refresh()
    {
        if (text == null) return;
        bool pad = MenuNavigation.UsingGamepad;
        // Phones (which can report a virtual keyboard) show them only for a controller
        bool touchOnly = (Touchscreen.current != null && Mouse.current == null && Keyboard.current == null) || (UITheme.IsPhone && !pad);
        System.Text.StringBuilder s = new System.Text.StringBuilder();
        string keyColor = UITheme.Hex(UITheme.TextColor);
        foreach (Hint h in hints)
        {
            string key = pad ? h.pad : h.key;
            if (touchOnly || string.IsNullOrEmpty(key)) continue;
            if (s.Length > 0) s.Append("      ");
            s.Append($"<color={keyColor}>[{key}]</color>  {h.label}");
        }
        text.text = s.ToString();
    }
}
