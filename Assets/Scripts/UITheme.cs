using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// One look for the menus and HUD: colours, the Barlow font family, rounded shapes and styling helpers.
// The scenes and prefabs keep their original layout and are restyled at runtime with these
// (see Launcher.Style.cs and UITheme.Hud.cs), so no scene or prefab needs editing.
public static partial class UITheme
{
    #region Phone scale

    // Phones (the Android or iOS build, or a phone's browser) draw the menus and HUD larger: every
    // screen-scaled canvas gets a smaller reference resolution. By the screen's physical height:
    // MaxPhoneScale (1.5) on a phone (3.2 inches tall or less in landscape), easing down to 1.15 on a
    // 5-inch-tall tablet. Without a known dpi, a phone-shaped screen (wider than 1.9:1) counts as a
    // phone. The panels that could get too big for the canvas (Settings, Customize, the pause menu,
    // the create and join panels) already shrink themselves to fit. The touch controls keep their
    // own layout.
    public const float MaxPhoneScale = 1.5f, TabletScale = 1.15f;

    public static bool IsPhone
    {
        get
        {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
            return true;
#else
            return Browser.IsTouchDevice;
#endif
        }
    }

    public static float PhoneScale
    {
        get
        {
            if (!IsPhone || Screen.height <= 0) return 1f;
            float shortSide = Mathf.Min(Screen.width, Screen.height), longSide = Mathf.Max(Screen.width, Screen.height);
            if (Screen.dpi > 0f)
                return Mathf.Lerp(MaxPhoneScale, TabletScale, Mathf.InverseLerp(3.2f, 5f, shortSide / Screen.dpi));
            return longSide / shortSide > 1.9f ? MaxPhoneScale : TabletScale;
        }
    }

    // Enlarges one canvas for a phone (call once per canvas)
    public static void ScaleForPhone(CanvasScaler scaler)
    {
        if (scaler == null || scaler.uiScaleMode != CanvasScaler.ScaleMode.ScaleWithScreenSize) return;
        if (scaler.GetComponent<TouchControls>() != null) return;
        float scale = PhoneScale;
        if (scale > 1f) scaler.referenceResolution /= scale;
    }

    // The scenes' own canvases, as each scene loads
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void ScalePhoneScenes()
    {
        SceneManager.sceneLoaded += (scene, mode) =>
        {
            if (!IsPhone) return;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (CanvasScaler scaler in root.GetComponentsInChildren<CanvasScaler>(true)) ScaleForPhone(scaler);
            }
        };
    }

    #endregion

    #region Palette

    // Primary cyan (#70CBFF) for main actions and selected controls, with lighter / darker shades for
    // hover and press. Text on a cyan fill is AccentInk, a navy darker than the background.
    public static readonly Color Accent = new Color(0.439f, 0.796f, 1f);
    public static readonly Color AccentHover = new Color(0.58f, 0.85f, 1f);
    public static readonly Color AccentPressed = new Color(0.30f, 0.64f, 0.85f);
    public static readonly Color AccentText = new Color(0.439f, 0.796f, 1f);
    public static readonly Color AccentInk = new Color(0.02f, 0.035f, 0.06f);
    // Cyan at low opacity: a selected card's or tab's tint
    public static readonly Color AccentTint = new Color(0.439f, 0.796f, 1f, 0.14f);

    public static readonly Color TextColor = new Color(0.957f, 0.973f, 0.988f);
    public static readonly Color MutedText = new Color(0.631f, 0.698f, 0.773f);

    // Mint for success / ready, orange for opponents, gold reserved for rewards and Capshots
    public static readonly Color Success = new Color(0.459f, 0.875f, 0.792f);
    public static readonly Color Opponent = new Color(1f, 0.651f, 0.424f);
    public static readonly Color Reward = new Color(1f, 0.863f, 0.502f);

    // Navy surfaces (#101925 / #182536 / #26374A, #425367 borders), see-through so the 3D scene still shows
    public static readonly Color Backdrop = new Color(0.063f, 0.098f, 0.145f, 0.9f);
    public static readonly Color Panel = new Color(0.094f, 0.145f, 0.212f, 0.95f);
    public static readonly Color Surface = new Color(0.149f, 0.216f, 0.290f, 0.94f);
    public static readonly Color SurfaceAlt = new Color(0.19f, 0.26f, 0.34f, 0.94f);
    public static readonly Color Border = new Color(0.259f, 0.325f, 0.404f);
    public static readonly Color Field = new Color(0.063f, 0.098f, 0.145f, 0.85f);
    public static readonly Color Track = new Color(0.259f, 0.325f, 0.404f, 0.9f);
    public static readonly Color Dim = new Color(0.035f, 0.055f, 0.085f, 0.82f);

    public static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGBA(c);

    // "LABEL   value" with the label muted, for one-line option buttons like the map picker
    public static string Option(string label, string value) => $"<color={Hex(MutedText)}>{label}</color>   {value}";

    #endregion

    #region Font

    public enum FontRole { Interface, Body, Data, Display }

    private static Font mediumFont, regularFont, semiboldFont, displayFont;
    private static TMP_FontAsset worldFont;
    private static bool worldFontAttempted;
    private static readonly System.Collections.Generic.Dictionary<Material, Material> frontSignMaterials =
        new System.Collections.Generic.Dictionary<Material, Material>();

    public static Font Font => LoadFont(ref mediumFont, "Barlow-Medium");

    private static Font LoadFont(ref Font cached, string name)
    {
        if (cached != null) return cached;
        cached = Resources.Load<Font>("Fonts/" + name);
        if (cached == null)
        {
            Debug.LogError("UITheme: missing bundled font " + name);
            cached = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
        return cached;
    }

    public static Text SetFont(Text text, FontRole role)
    {
        if (text == null) return null;
        switch (role)
        {
            case FontRole.Body:
                text.font = LoadFont(ref regularFont, "Barlow-Regular");
                break;
            case FontRole.Data:
                text.font = LoadFont(ref semiboldFont, "Barlow-SemiBold");
                break;
            case FontRole.Display:
                text.font = LoadFont(ref displayFont, "BarlowCondensed-Bold");
                break;
            default:
                text.font = Font;
                break;
        }
        text.fontStyle = FontStyle.Normal;
        return text;
    }

    public static void UseFontIn(Transform root)
    {
        if (root == null) return;
        foreach (Text t in root.GetComponentsInChildren<Text>(true))
        {
            if (t.font == null || !t.font.name.StartsWith("Barlow", System.StringComparison.Ordinal))
                t.font = Font;
        }
    }

    // TextMesh Pro is used for world signs and player names. Share one dynamic atlas and keep the
    // original default font as a fallback for glyphs Barlow does not contain.
    public static void SetWorldFont(TMP_Text text)
    {
        if (text == null) return;
        if (!worldFontAttempted)
        {
            worldFontAttempted = true;
            worldFont = TMP_FontAsset.CreateFontAsset(Font);
            if (worldFont == null) Debug.LogError("UITheme: could not create the Barlow world font");
            else if (TMP_Settings.defaultFontAsset != null)
                worldFont.fallbackFontAssetTable = new System.Collections.Generic.List<TMP_FontAsset> { TMP_Settings.defaultFontAsset };
        }
        if (worldFont != null) text.font = worldFont;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RegisterWorldFont()
    {
        worldFontAttempted = worldFont != null;
        SceneManager.sceneLoaded -= StyleWorldText;
        SceneManager.sceneLoaded += StyleWorldText;
    }

    // A world sign has a physical front (-Z in its local coordinates). Use a separate
    // shared material so the font's normal double-sided UI and nameplates are unaffected.
    public static void MakeWorldSignSingleSided(TextMeshPro text)
    {
        if (text == null || !Application.isPlaying) return;
        Material source = text.fontSharedMaterial;
        if (source == null || !source.HasProperty("_CullMode")) return;
        const float back = (float)UnityEngine.Rendering.CullMode.Back;
        if (source.GetFloat("_CullMode") == back) return;
        if (!frontSignMaterials.TryGetValue(source, out Material material) || material == null)
        {
            material = new Material(source) { name = source.name + " (Front-facing signs)" };
            material.SetFloat("_CullMode", back);
            frontSignMaterials[source] = material;
        }
        text.fontSharedMaterial = material;
    }

    // Fit world signs to their authored physical bounds, including after the Barlow font swap.
    public static void FitWorldSign(TextMeshPro text)
    {
        float authoredSize = text.enableAutoSizing ? text.fontSizeMax : text.fontSize;
        text.alignment = TextAlignmentOptions.Center;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.characterSpacing = 0f;
        Vector2 size = text.rectTransform.rect.size;
        float horizontal = Mathf.Max(0f, size.x * 0.06f);
        float vertical = Mathf.Max(0f, size.y * 0.06f);
        text.margin = new Vector4(horizontal, vertical, horizontal, vertical);
        text.fontSizeMin = Mathf.Max(0.1f, authoredSize * 0.12f);
        text.fontSizeMax = authoredSize;
        text.enableAutoSizing = true;
        text.overflowMode = TextOverflowModes.Truncate;
        MakeWorldSignSingleSided(text);
    }

    private static void StyleWorldText(Scene scene, LoadSceneMode mode)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (TextMeshPro text in root.GetComponentsInChildren<TextMeshPro>(true))
            {
                SetWorldFont(text);
                if (scene.name == "Test Site 07" && root.name == "Map" && text.name.StartsWith("Text "))
                    FitWorldSign(text);
            }
    }

    #endregion

    #region Sprites

    private const int SpriteRadius = 16;
    private static Sprite rounded;
    private static Sprite fade;

    // White rounded rectangle, 9-sliced. Image.pixelsPerUnitMultiplier sets the corner radius.
    public static Sprite Rounded
    {
        get
        {
            if (rounded != null) return rounded;
            int size = SpriteRadius * 2 + 2;
            Texture2D tex = NewTexture("UITheme Rounded", size, size);
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    Vector2 c = new Vector2(Mathf.Clamp(p.x, SpriteRadius, size - SpriteRadius), Mathf.Clamp(p.y, SpriteRadius, size - SpriteRadius));
                    float alpha = Mathf.Clamp01(SpriteRadius - Vector2.Distance(p, c) + 0.5f);
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            float border = SpriteRadius + 0.5f;
            rounded = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(border, border, border, border));
            rounded.name = tex.name;
            return rounded;
        }
    }

    // White, solid on the left and fading out to the right. Used for the menu sidebar.
    public static Sprite FadeRight
    {
        get
        {
            if (fade != null) return fade;
            const int width = 256;
            Texture2D tex = NewTexture("UITheme Fade", width, 1);
            Color32[] pixels = new Color32[width];
            for (int x = 0; x < width; x++)
            {
                float t = Mathf.InverseLerp(0.6f, 1f, (x + 0.5f) / width);
                pixels[x] = new Color32(255, 255, 255, (byte)(255f * (1f - Mathf.SmoothStep(0f, 1f, t))));
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            fade = Sprite.Create(tex, new Rect(0, 0, width, 1), new Vector2(0.5f, 0.5f), 100f);
            fade.name = tex.name;
            return fade;
        }
    }

    private static Sprite ring;

    // A white ring (a circle's outline, a tenth of its width thick), smooth-edged. The HUD's kill
    // confirmation expands one round the crosshair.
    public static Sprite Ring => ring != null ? ring : (ring = MakeRing("UITheme Ring", 64, 0.1f));

    private static Sprite thinRing;
    // A thin white ring (about 3 pixels on a 256 texture), for the ping wheel's track
    public static Sprite ThinRing => thinRing != null ? thinRing : (thinRing = MakeRing("UITheme Thin Ring", 256, 0.012f));

    private static readonly System.Collections.Generic.Dictionary<int, Sprite> wheelSegments = new System.Collections.Generic.Dictionary<int, Sprite>();

    // One of count wedges of a ring (inner edge at 52% of the radius), centred on straight up, with a
    // small gap each side; turn it about z for the others (the ping wheel)
    public static Sprite WheelSegment(int count)
    {
        if (wheelSegments.TryGetValue(count, out Sprite cached) && cached != null) return cached;
        const int size = 256;
        float outer = size / 2f - 1f, inner = outer * 0.52f;
        float halfSpread = 180f / count - 1.6f;
        Texture2D tex = NewTexture("UITheme Wheel Segment", size, size);
        Color32[] pixels = new Color32[size * size];
        Vector2 centre = new Vector2(size / 2f, size / 2f);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 offset = new Vector2(x + 0.5f, y + 0.5f) - centre;
                float d = offset.magnitude;
                float radial = Mathf.Clamp01(outer - d + 0.5f) * Mathf.Clamp01(d - inner + 0.5f);
                // Soft edge along the sides, about a pixel wide at the outer edge
                float off = Mathf.Abs(Mathf.Atan2(offset.x, offset.y) * Mathf.Rad2Deg);
                float side = Mathf.Clamp01((halfSpread - off) * Mathf.Deg2Rad * Mathf.Max(d, 1f) + 0.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(radial * side * 255f));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = "UITheme Wheel Segment " + count;
        wheelSegments[count] = sprite;
        return sprite;
    }

    // The damage direction arc (FeedbackUI): a thick band of a ring, centred on straight up and fading
    // towards its ends, with a pointed tip on its outer edge. Drawn in texture pixels round a centre
    // below the texture, the band's middle DamageArcRadius from it; the shadow is the same shape a few
    // pixels bigger all round, for a dark rim behind the colour.
    public const float DamageArcRadius = 160f;
    public const int DamageArcWidth = 176, DamageArcHeight = 60;
    // The band's middle on the centre line, as a pivot inside the sprite
    public static Vector2 DamageArcPivot => new Vector2(0.5f, (DamageArcRadius - DamageArcBottom) / DamageArcHeight);
    private const float DamageArcBottom = 132f;
    private static Sprite damageArc, damageArcShadow;
    public static Sprite DamageArc(bool shadow)
    {
        Sprite cached = shadow ? damageArcShadow : damageArc;
        if (cached != null) return cached;
        const int samples = 3;
        const float halfBand = 6f, halfSpread = 26f, tipLength = 18f, tipHalfWidth = 15f;
        float grow = shadow ? 3f : 0f;
        Texture2D tex = NewTexture(shadow ? "UITheme Damage Arc Shadow" : "UITheme Damage Arc", DamageArcWidth, DamageArcHeight);
        Color32[] pixels = new Color32[DamageArcWidth * DamageArcHeight];
        for (int y = 0; y < DamageArcHeight; y++)
        {
            for (int x = 0; x < DamageArcWidth; x++)
            {
                float coverage = 0f;
                for (int sy = 0; sy < samples; sy++)
                {
                    for (int sx = 0; sx < samples; sx++)
                    {
                        Vector2 p = new Vector2(x + (sx + 0.5f) / samples - DamageArcWidth / 2f, y + (sy + 0.5f) / samples + DamageArcBottom);
                        float d = p.magnitude;
                        float angle = Mathf.Abs(Mathf.Atan2(p.x, p.y) * Mathf.Rad2Deg);
                        // Full strength over the middle, easing out to nothing at the ends
                        float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(halfSpread * 0.3f, halfSpread, angle));
                        float band = Mathf.Abs(d - DamageArcRadius) <= halfBand + grow ? fade : 0f;
                        // The tip: a triangle standing on the band's outer edge, pointing away from the centre
                        float rise = p.y - (DamageArcRadius + halfBand - 1f);
                        float tip = rise >= -grow && rise <= tipLength + grow
                            && Mathf.Abs(p.x) <= tipHalfWidth * (1f - rise / tipLength) + grow * 1.4f ? 1f : 0f;
                        coverage += Mathf.Max(band, tip);
                    }
                }
                pixels[y * DamageArcWidth + x] = new Color32(255, 255, 255, (byte)(255f * coverage / (samples * samples)));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, DamageArcWidth, DamageArcHeight), DamageArcPivot, 100f);
        sprite.name = tex.name;
        if (shadow) damageArcShadow = sprite;
        else damageArc = sprite;
        return sprite;
    }

    private static Sprite MakeRing(string name, int size, float thicknessFraction)
    {
        float outer = size / 2f - 1f;
        float thickness = size * thicknessFraction;
        Texture2D tex = NewTexture(name, size, size);
        Color32[] pixels = new Color32[size * size];
        Vector2 centre = new Vector2(size / 2f, size / 2f);
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), centre);
                // Inside the band between outer - thickness and outer, with a pixel of soft edge
                float alpha = Mathf.Clamp01(outer - d + 0.5f) * Mathf.Clamp01(d - (outer - thickness) + 0.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = name;
        return sprite;
    }

    private static Texture2D NewTexture(string name, int width, int height)
    {
        return new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave,
        };
    }

    // Gives an image the rounded sprite with the given corner radius (in canvas units). A radius of
    // 0 gives a plain, sharp-cornered rectangle (no sprite): the small rounded sprite stretched
    // unsliced over a big area turns into a blurry blob with see-through corners.
    public static void Round(Image image, float radius)
    {
        if (image == null) return;
        image.fillCenter = true;
        if (radius <= 0f)
        {
            image.sprite = null;
            image.type = Image.Type.Simple;
            image.pixelsPerUnitMultiplier = 1f;
            return;
        }
        image.sprite = Rounded;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = CornerMultiplier(image, radius);
    }

    private static float CornerMultiplier(Image image, float radius)
    {
        // Legacy scene canvases use 10 reference pixels per unit; new canvases use 100.
        Canvas canvas = image.GetComponentInParent<Canvas>(true);
        float reference = canvas != null ? canvas.referencePixelsPerUnit : 100f;
        return (SpriteRadius + 0.5f) / radius * reference / image.sprite.pixelsPerUnit;
    }

    #endregion

    #region Building blocks

    public static Text StyleText(Text text, int size, Color color, TextAnchor? alignment = null)
    {
        if (text == null) return null;
        SetFont(text, FontRole.Interface);
        text.fontSize = size;
        text.resizeTextForBestFit = false;
        text.color = color;
        text.supportRichText = true;
        if (alignment.HasValue) text.alignment = alignment.Value;
        return text;
    }

    // A soft drop shadow, so text stays readable over a bright 3D scene
    public static void AddShadow(Graphic graphic, float alpha = 0.6f)
    {
        if (graphic == null) return;
        Shadow shadow = graphic.GetComponent<Shadow>();
        if (shadow == null) shadow = graphic.gameObject.AddComponent<Shadow>();
        shadow.effectColor = new Color(0f, 0f, 0f, alpha);
        shadow.effectDistance = new Vector2(1.5f, -1.5f);
    }

    // Primary: the one main action on a screen, in the accent. Secondary: everything else, on a dark
    // surface. Ghost: quiet actions like BACK, text on a see-through plate. Danger: leaving or quitting.
    // Every style gets the accent rail on hover and controller focus (MenuButtonFx).
    public enum ButtonStyle { Primary, Secondary, Ghost, Danger }

    // Rounded background and hover / press colours. Leaves the button's text alone.
    public static void StyleButtonBackground(Selectable selectable, ButtonStyle style, float radius = ControlRadius)
    {
        if (selectable == null) return;
        Image image = selectable.targetGraphic as Image;
        if (image == null) image = selectable.GetComponent<Image>();
        if (image != null)
        {
            Round(image, radius);
            image.color = Color.white;
            selectable.targetGraphic = image;
        }

        ColorBlock colors = selectable.colors;
        switch (style)
        {
            case ButtonStyle.Primary:
                colors.normalColor = Accent;
                colors.highlightedColor = AccentHover;
                colors.pressedColor = AccentPressed;
                break;
            case ButtonStyle.Ghost:
                colors.normalColor = new Color(1f, 1f, 1f, 0.04f);
                colors.highlightedColor = new Color(1f, 1f, 1f, 0.1f);
                colors.pressedColor = new Color(1f, 1f, 1f, 0.16f);
                break;
            case ButtonStyle.Danger:
                colors.normalColor = Surface;
                colors.highlightedColor = DangerSurface;
                colors.pressedColor = new Color(0.45f, 0.1f, 0.1f, 0.95f);
                break;
            default:
                colors.normalColor = Surface;
                colors.highlightedColor = SurfaceHover;
                colors.pressedColor = Border;
                break;
        }
        // After a click the button stays selected: keep it looking normal rather than highlighted
        colors.selectedColor = colors.normalColor;
        colors.disabledColor = new Color(0.3f, 0.3f, 0.3f, 0.5f);
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        selectable.colors = colors;
        selectable.transition = Selectable.Transition.ColorTint;

        MenuButtonFx fx = selectable.GetComponent<MenuButtonFx>();
        if (fx == null) fx = selectable.gameObject.AddComponent<MenuButtonFx>();
        fx.SetColor(style == ButtonStyle.Primary ? AccentInk : style == ButtonStyle.Danger ? DangerText : AccentText);
    }

    // Label colour for a button style: navy ink on the cyan primary, muted for Ghost, red for Danger
    public static Color ButtonTextColor(ButtonStyle style)
    {
        switch (style)
        {
            case ButtonStyle.Primary: return AccentInk;
            case ButtonStyle.Ghost: return new Color(TextColor.r, TextColor.g, TextColor.b, 0.8f);
            case ButtonStyle.Danger: return DangerText;
            default: return TextColor;
        }
    }

    // Dark letters on a light fill look thinner than light ones on a dark fill: they get a heavier font and InkWeight
    public static void SetInkWeight(Text label, bool on)
    {
        InkWeight weight = label.GetComponent<InkWeight>();
        if (on) SetFont(label, FontRole.Data);
        if (on && weight == null) weight = label.gameObject.AddComponent<InkWeight>();
        if (weight != null) weight.enabled = on;
    }

    // Background plus a centred, upper-case label (muted for Ghost, red for Danger)
    public static void StyleButton(Button button, ButtonStyle style, int fontSize = 22)
    {
        if (button == null) return;
        StyleButtonBackground(button, style);
        Text label = button.GetComponentInChildren<Text>(true);
        if (label == null) return;
        Color color = ButtonTextColor(style);
        StyleText(label, fontSize, color, TextAnchor.MiddleCenter);
        SetInkWeight(label, style == ButtonStyle.Primary);
        // Leave rich text alone: upper-casing would break its tags
        if (!label.text.Contains("<")) label.text = label.text.ToUpperInvariant();
    }

    // A button that opens a list of options (OptionPicker): label on the left, a chevron pointing down on the right
    public static void StyleSelector(Button button, int fontSize = 20)
    {
        if (button == null) return;
        StyleButtonBackground(button, ButtonStyle.Secondary);
        Text label = button.GetComponentInChildren<Text>(true);
        if (label == null) return;
        StyleText(label, fontSize, TextColor, TextAnchor.MiddleLeft);
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        Inset(label.rectTransform, 18f, 40f);

        if (button.transform.Find("Chevron") != null) return;
        Text chevron = NewText("Chevron", button.transform, 30, MutedText, TextAnchor.MiddleCenter);
        chevron.text = "\u203A";
        // Turned to point down, like a dropdown's
        RectTransform chevronRect = chevron.rectTransform;
        chevronRect.anchorMin = chevronRect.anchorMax = new Vector2(1f, 0.5f);
        chevronRect.pivot = new Vector2(0.5f, 0.5f);
        chevronRect.anchoredPosition = new Vector2(-24f, 0f);
        chevronRect.sizeDelta = new Vector2(24f, 24f);
        chevronRect.localEulerAngles = new Vector3(0f, 0f, -90f);
    }

    public static void StyleInput(InputField input, string placeholder, int fontSize = 20)
    {
        if (input == null) return;
        Image image = input.targetGraphic as Image;
        if (image == null) image = input.GetComponent<Image>();
        Round(image, ControlRadius);
        if (image != null) image.color = Color.white;

        ColorBlock colors = input.colors;
        colors.normalColor = Field;
        colors.highlightedColor = Surface;
        colors.pressedColor = colors.selectedColor = SurfaceAlt;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        input.colors = colors;

        if (input.textComponent != null)
        {
            StyleText(input.textComponent, fontSize, TextColor, TextAnchor.MiddleLeft);
            input.textComponent.supportRichText = false;
            Inset(input.textComponent.rectTransform, 14f, 14f);
        }
        Text hint = input.placeholder as Text;
        if (hint != null)
        {
            StyleText(hint, fontSize, new Color(1f, 1f, 1f, 0.35f), TextAnchor.MiddleLeft);
            hint.text = placeholder;
            Inset(hint.rectTransform, 14f, 14f);
        }

        input.customCaretColor = true;
        input.caretColor = TextColor;
        input.caretWidth = 2;
        input.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.6f);
    }

    // The slider handle's diameter, and how far its centre stops short of the track's ends
    private const float SliderHandle = 20f, SliderInset = SliderHandle * 0.5f;

    // Thin track, accent fill and a round white handle
    public static void StyleSlider(Slider slider)
    {
        if (slider == null) return;

        Transform background = slider.transform.Find("Background");
        if (background != null)
        {
            Image track = background.GetComponent<Image>();
            Round(track, 3f);
            if (track != null) track.color = Track;
            ThinTrack((RectTransform)background);
        }
        if (slider.fillRect != null)
        {
            Image fill = slider.fillRect.GetComponent<Image>();
            Round(fill, 3f);
            if (fill != null) fill.color = AccentText;
            slider.fillRect.anchorMin = new Vector2(slider.fillRect.anchorMin.x, 0f);
            slider.fillRect.anchorMax = new Vector2(slider.fillRect.anchorMax.x, 1f);
            // The fill area is inset like the handle's, so the fill ends under the handle's centre;
            // the fill reaches back over the inset so it starts where the track does
            slider.fillRect.offsetMin = new Vector2(-SliderInset, 0f);
            slider.fillRect.offsetMax = Vector2.zero;
            if (slider.fillRect.parent is RectTransform fillArea)
            {
                ThinTrack(fillArea);
                fillArea.offsetMin = new Vector2(SliderInset, -3f);
                fillArea.offsetMax = new Vector2(-SliderInset, 3f);
            }
        }
        if (slider.handleRect != null)
        {
            Image handle = slider.handleRect.GetComponent<Image>();
            if (handle != null)
            {
                Round(handle, SliderHandle * 0.5f);
                handle.color = Color.white;
                slider.targetGraphic = handle;
            }
            // Slider stretches the handle over its slide area's whole height (it drives the anchors
            // to 0..1 across the bar), so the area is a line through the middle with no height: the
            // handle is then exactly its own size, a round dot, however tall the row is
            if (slider.handleRect.parent is RectTransform handleArea)
            {
                handleArea.anchorMin = new Vector2(0f, 0.5f);
                handleArea.anchorMax = new Vector2(1f, 0.5f);
                handleArea.pivot = new Vector2(0.5f, 0.5f);
                handleArea.offsetMin = new Vector2(SliderInset, 0f);
                handleArea.offsetMax = new Vector2(-SliderInset, 0f);
            }
            slider.handleRect.anchorMin = new Vector2(slider.normalizedValue, 0f);
            slider.handleRect.anchorMax = new Vector2(slider.normalizedValue, 1f);
            slider.handleRect.pivot = new Vector2(0.5f, 0.5f);
            slider.handleRect.anchoredPosition = Vector2.zero;
            slider.handleRect.sizeDelta = new Vector2(SliderHandle, SliderHandle);
        }

        ColorBlock colors = slider.colors;
        colors.normalColor = colors.selectedColor = TextColor;
        colors.highlightedColor = Color.white;
        colors.pressedColor = AccentText;
        colors.colorMultiplier = 1f;
        colors.fadeDuration = 0.08f;
        slider.colors = colors;
    }

    private static void ThinTrack(RectTransform rect)
    {
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(0f, 6f);
    }

    public static Image NewImage(string name, Transform parent, Color color, float radius)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        Round(image, radius);
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    public static Text NewText(string name, Transform parent, int size, Color color, TextAnchor alignment)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        Text text = go.GetComponent<Text>();
        StyleText(text, size, color, alignment);
        text.raycastTarget = false;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        Stretch(text.rectTransform);
        return text;
    }

    #endregion

    #region Rect helpers

    // Fills the parent
    public static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    // Fills the parent, minus left and right margins
    public static void Inset(RectTransform rect, float left, float right)
    {
        Stretch(rect);
        rect.offsetMin = new Vector2(left, 0f);
        rect.offsetMax = new Vector2(-right, 0f);
    }

    // A full-width strip hanging from the parent's top edge: 'top' units down, 'height' tall.
    // xMin/xMax pick a part of the width (0 to 1).
    public static void Row(RectTransform rect, float top, float height, float xMin = 0f, float xMax = 1f)
    {
        rect.anchorMin = new Vector2(xMin, 1f);
        rect.anchorMax = new Vector2(xMax, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -top);
        rect.sizeDelta = new Vector2(0f, height);
    }

    // Fixed-size rect at an anchor point; the pivot matches the anchor
    public static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = anchor;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    #endregion
}
