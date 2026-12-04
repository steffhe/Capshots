using UnityEngine;
using UnityEngine.UI;

// Gameplay announcements' shared look, built in code for FeedbackUI, HudFeedback, KillReplayView and
// the Manager's intro, popup and match end. Local presentation only.
//  - Dark navy surfaces (#101B29) with a short accent bar: blue for the interface and you, gold for
//    cap shots and achievements, red for death and danger. The countdown's bar sits at the bottom.
//  - The logo's curved four-point sparkle, a shield symbol,
//    soft radial shadows (contrast without a box) and cinematic bands that fade out at both ends.
// Each kind of announcement has its own screen region, so they never pile up on each other:
//  - top centre: the score strip, then streak / multi-kill callouts and the countdown
//    (FeedbackUI.CalloutTop), then the XP / level popup (Manager.Xp, from FeedbackUI.CalloutBottom);
//  - just above the crosshair: the Capshot stamp (HudFeedback);
//  - just below the crosshair: the elimination card or the Capshot details (AnnounceBelowCrosshair),
//    then a second row (AnnounceSecondRow): Domination's capture status, with objective feedback such
//    as a cap collected under it while that shows (FeedbackUI.ObjectiveTop), in its place otherwise;
//  - mode HUD under the score strip (Domination's A/B/C chips) pushes the top column down by its
//    height (FeedbackUI.TopClearance), as does Outbreak's column (boss panel, facility PA card).
// The map intro, death card, kill cam and match end are separate presentation states, not regions.
public static partial class UITheme
{
    #region Announcement tokens

    public static readonly Color AnnounceSurface = new Color(0.063f, 0.106f, 0.161f, 0.86f);
    // The radial shadow and cinematic band: the surface's navy, darker
    public static readonly Color AnnounceShade = new Color(0.024f, 0.043f, 0.071f, 1f);
    public static readonly Color AnnounceDivider = new Color(0.922f, 0.953f, 1f, 0.14f);
    public const float AnnounceRadius = 12f;
    public static readonly Vector2 AnnounceAccentSize = new Vector2(56f, 3f);
    // From the crosshair (the screen's centre), in canvas units
    public const float AnnounceBelowCrosshair = 64f;
    // The top of the second row under the crosshair: clear of the elimination card's 92 units, and a gap
    public const float AnnounceSecondRow = 168f;
    public const float AnnounceRowGap = 10f;

    #endregion

    #region Sprites

    private static Sprite sparkle, sparkleTrio, shieldIcon, radialShade, cinemaBand, snatchIcon, shoveIcon;

    // The Capshot logo's four-point sparkle
    public static Sprite Sparkle => sparkle != null ? sparkle : (sparkle =
        Resources.Load<Sprite>("UI/CapshotIcon") ?? RasterShape("UITheme Sparkle", 128, CapshotBurst.StarOutline(16)));
    public static Sprite SparkleTrio => sparkleTrio != null ? sparkleTrio : (sparkleTrio = Resources.Load<Sprite>("UI/CapshotSparkleTrio"));

    // A shield: flat top, straight sides curving to a point
    public static Sprite ShieldIcon => shieldIcon != null ? shieldIcon : (shieldIcon = RasterShape("UITheme Shield", 64, ShieldOutline()));

    // Kill feed icons for the grabs (Weapon.Snatch): a drone's hand orb lifting a cap away, and a hand orb
    // punching forward with speed lines behind it and impact waves in front
    public static Sprite SnatchIcon => snatchIcon != null ? snatchIcon : (snatchIcon = RasterShapes("UITheme Snatch", 96,
        HalfEllipse(new Vector2(-0.06f, 0.16f), 0.26f, 0.24f, 14),
        Box(-0.32f, 0.1f, 0.42f, 0.16f),
        Circle(new Vector2(-0.06f, -0.1f), 0.15f, 20),
        Box(-0.26f, -0.47f, -0.21f, -0.3f), Box(-0.085f, -0.48f, -0.035f, -0.3f), Box(0.09f, -0.47f, 0.14f, -0.3f)));
    public static Sprite ShoveIcon => shoveIcon != null ? shoveIcon : (shoveIcon = RasterShapes("UITheme Shove", 96,
        Circle(new Vector2(-0.04f, 0f), 0.2f, 20),
        Box(-0.48f, 0.1f, -0.28f, 0.15f), Box(-0.48f, -0.025f, -0.3f, 0.025f), Box(-0.48f, -0.15f, -0.28f, -0.1f),
        Arc(new Vector2(-0.04f, 0f), 0.27f, 0.32f, -50f, 50f, 12),
        Arc(new Vector2(-0.04f, 0f), 0.38f, 0.43f, -40f, 40f, 12)));

    private static Vector2[] Circle(Vector2 centre, float radius, int points)
    {
        Vector2[] outline = new Vector2[points];
        for (int i = 0; i < points; i++)
        {
            float a = i * Mathf.PI * 2f / points;
            outline[i] = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
        }
        return outline;
    }

    // The top half of an ellipse, flat side down
    private static Vector2[] HalfEllipse(Vector2 centre, float width, float height, int points)
    {
        Vector2[] outline = new Vector2[points + 1];
        for (int i = 0; i <= points; i++)
        {
            float a = i * Mathf.PI / points;
            outline[i] = centre + new Vector2(Mathf.Cos(a) * width, Mathf.Sin(a) * height);
        }
        return outline;
    }

    private static Vector2[] Box(float x0, float y0, float x1, float y1) =>
        new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) };

    // A curved band between two radii, from one angle to another (degrees, 0 = right)
    private static Vector2[] Arc(Vector2 centre, float inner, float outer, float from, float to, int points)
    {
        Vector2[] outline = new Vector2[(points + 1) * 2];
        for (int i = 0; i <= points; i++)
        {
            float a = Mathf.Lerp(from, to, (float)i / points) * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            outline[i] = centre + dir * outer;
            outline[outline.Length - 1 - i] = centre + dir * inner;
        }
        return outline;
    }

    // White in the middle, fading smoothly to clear at the edge of the circle: a soft radial shadow
    // when tinted dark
    public static Sprite RadialShade
    {
        get
        {
            if (radialShade != null) return radialShade;
            const int size = 64;
            Texture2D tex = NewTexture("UITheme Radial", size, size);
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size / 2f, size / 2f)) / (size / 2f);
                    float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(d));
                    pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255f * a * a));
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            radialShade = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            radialShade.name = tex.name;
            return radialShade;
        }
    }

    // Solid across the middle, fading out to clear at both ends: a cinematic band
    public static Sprite CinemaBand
    {
        get
        {
            if (cinemaBand != null) return cinemaBand;
            const int width = 256;
            Texture2D tex = NewTexture("UITheme Band", width, 1);
            Color32[] pixels = new Color32[width];
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                float a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u / 0.28f)) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - u) / 0.28f));
                pixels[x] = new Color32(255, 255, 255, (byte)(255f * a));
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            cinemaBand = Sprite.Create(tex, new Rect(0, 0, width, 1), new Vector2(0.5f, 0.5f), 100f);
            cinemaBand.name = tex.name;
            return cinemaBand;
        }
    }

    private static Vector2[] ShieldOutline()
    {
        const int curve = 10;
        Vector2[] points = new Vector2[4 + curve * 2];
        int n = 0;
        points[n++] = new Vector2(0f, 0.47f);
        // Right side: the shoulder, straight down, then a curve in to the point at the bottom
        points[n++] = new Vector2(0.4f, 0.36f);
        for (int i = 0; i < curve; i++)
        {
            float t = (float)i / curve;
            Vector2 a = new Vector2(0.4f, 0.08f), c = new Vector2(0.38f, -0.3f), b = new Vector2(0f, -0.48f);
            points[n++] = (1f - t) * (1f - t) * a + 2f * (1f - t) * t * c + t * t * b;
        }
        points[n++] = new Vector2(0f, -0.48f);
        for (int i = curve - 1; i >= 0; i--)
        {
            Vector2 p = points[2 + i];
            points[n++] = new Vector2(-p.x, p.y);
        }
        points[n++] = new Vector2(-0.4f, 0.36f);
        return points;
    }

    // A filled outline (in -0.5 to 0.5 units) drawn into a white sprite, smoothed by supersampling
    private static Sprite RasterShape(string name, int size, Vector2[] outline) => RasterShapes(name, size, outline);

    // Several filled outlines drawn together: a point is inside if it's inside any of them
    private static Sprite RasterShapes(string name, int size, params Vector2[][] outlines)
    {
        const int samples = 3;
        Texture2D tex = NewTexture(name, size, size);
        Color32[] pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int inside = 0;
                for (int sy = 0; sy < samples; sy++)
                {
                    for (int sx = 0; sx < samples; sx++)
                    {
                        Vector2 p = new Vector2((x + (sx + 0.5f) / samples) / size - 0.5f, (y + (sy + 0.5f) / samples) / size - 0.5f);
                        foreach (Vector2[] outline in outlines)
                        {
                            if (!InsideShape(outline, p)) continue;
                            inside++;
                            break;
                        }
                    }
                }
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(255 * inside / (samples * samples)));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        Sprite sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        sprite.name = name;
        return sprite;
    }

    private static bool InsideShape(Vector2[] outline, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = outline.Length - 1; i < outline.Length; j = i++)
        {
            Vector2 a = outline[i], b = outline[j];
            if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }

    #endregion

    #region Building blocks

    // A dark announcement card with a short accent bar centred on its top edge. Size and place it
    // with Place; the accent bar is the child named "Accent".
    public static Image NewAnnounceCard(string name, Transform parent, Color accent)
    {
        Image card = NewImage(name, parent, AnnounceSurface, AnnounceRadius);
        Image bar = NewImage("Accent", card.transform, accent, 1.5f);
        Place(bar.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, AnnounceAccentSize);
        return card;
    }

    // A sparkle image, centred on 'position'
    public static Image NewSparkle(string name, Transform parent, Color color, float size, Vector2 position)
    {
        Image image = NewImage(name, parent, color, 0f);
        image.sprite = Sparkle;
        image.preserveAspect = true;
        Place(image.rectTransform, new Vector2(0.5f, 0.5f), position, new Vector2(size, size));
        return image;
    }

    // A soft dark radial shadow, centred on 'position': contrast for floating text without a box
    public static Image NewRadialShadow(Transform parent, Vector2 position, Vector2 size, float alpha)
    {
        Image image = NewImage("Shadow", parent, new Color(AnnounceShade.r, AnnounceShade.g, AnnounceShade.b, alpha), 0f);
        image.sprite = RadialShade;
        Place(image.rectTransform, new Vector2(0.5f, 0.5f), position, size);
        return image;
    }

    // A full-width cinematic band, 'height' tall, centred at 'y' (from the parent's centre)
    public static Image NewCinemaBand(Transform parent, float y, float height, float alpha)
    {
        Image image = NewImage("Band", parent, new Color(AnnounceShade.r, AnnounceShade.g, AnnounceShade.b, alpha), 0f);
        image.sprite = CinemaBand;
        RectTransform rect = image.rectTransform;
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(1f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(0f, y);
        rect.sizeDelta = new Vector2(0f, height);
        return image;
    }

    // A centred text line inside an announcement, 'size' tall, centred at 'y' from the parent's centre
    public static Text NewAnnounceText(string name, Transform parent, int size, Color color, float y, float width = 900f, bool bold = false)
    {
        Text text = NewText(name, parent, size, color, TextAnchor.MiddleCenter);
        Place(text.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, y), new Vector2(width, size * 1.4f));
        SetFont(text, bold ? FontRole.Display : FontRole.Body);
        AddShadow(text, 0.55f);
        return text;
    }

    #endregion
}
