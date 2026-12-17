using UnityEngine;
using UnityEngine.UI;

// Gameplay announcements' shared look, built in code for FeedbackUI, HudFeedback, KillReplayView and
// the Manager's intro, popup and match end. Local presentation only.
//  - Dark navy surfaces (#101B29) with a short accent bar: blue for the interface and you, gold for
//    cap shots and achievements, red for death and danger. The countdown's bar sits at the bottom.
//  - The logo's curved four-point sparkle, a shield symbol,
//    soft radial shadows (contrast without a box) and cinematic bands that fade out at both ends.
// Each kind of announcement has its own screen region, so they never pile up on each other (the
// combat hierarchy: hit marker on the crosshair, Capshot just above, your kill as one line below,
// objectives by your score, streaks top centre, everyone else's kills top right):
//  - top centre: the score strip, then streak / multi-kill callouts and the countdown
//    (FeedbackUI.CalloutTop), then the XP / level popup (Manager.Xp, from FeedbackUI.CalloutBottom);
//  - beside the score strip's left (your) side: objective feedback such as a cap collected
//    (FeedbackUI.PlaceObjectiveCard; under the crosshair's second row on touch screens);
//  - top right: the kill feed;
//  - just above the crosshair: the Capshot stamp (HudFeedback);
//  - just below the crosshair: one elimination line, "ELIMINATED name +XP", plain or the Capshot's
//    gold one (AnnounceBelowCrosshair, AnnounceLineHeight), then a second row (AnnounceSecondRow):
//    Domination's capture status or the cap carrier status;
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
    // The one-line elimination plate under the crosshair (FeedbackUI, and the Capshot stamp's details)
    public const float AnnounceLineHeight = 34f;
    // The top of the second row under the crosshair: clear of the elimination line, and a gap
    public const float AnnounceSecondRow = AnnounceBelowCrosshair + AnnounceLineHeight + AnnounceRowGap;
    public const float AnnounceRowGap = 10f;

    #endregion

    #region Sprites

    private static Sprite sparkle, sparkleTrio, shieldIcon, radialShade, cinemaBand, snatchIcon, shoveIcon, upgradeIcon;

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
    private static Sprite objectiveCapIcon, objectiveBaseIcon;
    public static Sprite ObjectiveCapIcon => objectiveCapIcon != null ? objectiveCapIcon : (objectiveCapIcon = RasterShapes("Objective Cap", 96,
        HalfEllipse(new Vector2(-.10f,-.08f),.34f,.39f,18), Box(-.44f,-.14f,.47f,-.06f), Box(-.20f,-.20f,.42f,-.14f)));
    public static Sprite ObjectiveBaseIcon => objectiveBaseIcon != null ? objectiveBaseIcon : (objectiveBaseIcon = RasterShapes("Objective Base", 96,
        new[] { new Vector2(-.46f,-.05f),new Vector2(0,.42f),new Vector2(.46f,-.05f),new Vector2(.30f,-.05f),new Vector2(0,.25f),new Vector2(-.30f,-.05f) },
        Box(-.28f,-.38f,-.10f,-.05f),Box(.10f,-.38f,.28f,-.05f),Box(-.28f,-.38f,.28f,-.27f)));
    public static Sprite ShoveIcon => shoveIcon != null ? shoveIcon : (shoveIcon = RasterShapes("UITheme Shove", 96,
        Circle(new Vector2(-0.04f, 0f), 0.2f, 20),
        Box(-0.48f, 0.1f, -0.28f, 0.15f), Box(-0.48f, -0.025f, -0.3f, 0.025f), Box(-0.48f, -0.15f, -0.28f, -0.1f),
        Arc(new Vector2(-0.04f, 0f), 0.27f, 0.32f, -50f, 50f, 12),
        Arc(new Vector2(-0.04f, 0f), 0.38f, 0.43f, -40f, 40f, 12)));

    // Outbreak's Workshops and upgrade machines: a double chevron pointing up
    public static Sprite UpgradeIcon => upgradeIcon != null ? upgradeIcon : (upgradeIcon = RasterShapes("UITheme Upgrade", 96,
        new[] { new Vector2(-.42f,-.40f), new Vector2(0,-.02f), new Vector2(.42f,-.40f), new Vector2(.42f,-.18f), new Vector2(0,.20f), new Vector2(-.42f,-.18f) },
        new[] { new Vector2(-.42f,.02f), new Vector2(0,.40f), new Vector2(.42f,.02f), new Vector2(.42f,.24f), new Vector2(0,.46f), new Vector2(-.42f,.24f) }));

    // Outbreak's HUD marker icons, shown on the golden cap's marker card (Manager.CapObjectives.cs)
    public enum MarkerIcon { Waypoint, Contract, Revive, Enemy, Energy, Door, Regroup, Position, Console }
    private static readonly Sprite[] markerIcons = new Sprite[9];
    public static Sprite OutbreakMarkerIcon(MarkerIcon icon)
    {
        int i = (int)icon;
        if (markerIcons[i] != null) return markerIcons[i];
        Vector2[][] shapes;
        switch (icon)
        {
            case MarkerIcon.Waypoint: shapes = new[] { new[] { new Vector2(0,.44f), new Vector2(.38f,0), new Vector2(0,-.44f), new Vector2(-.38f,0) } }; break;
            // A plus in a square, so it doesn't rely on colour to differ from the main objective's diamond
            case MarkerIcon.Contract: shapes = new[] { Box(-.42f,-.42f,.42f,-.32f), Box(-.42f,.32f,.42f,.42f), Box(-.42f,-.42f,-.32f,.42f),
                Box(.32f,-.42f,.42f,.42f), Box(-.06f,-.22f,.06f,.22f), Box(-.22f,-.06f,.22f,.06f) }; break;
            case MarkerIcon.Revive: shapes = new[] { Box(-.13f,-.42f,.13f,.42f), Box(-.42f,-.13f,.42f,.13f) }; break;
            case MarkerIcon.Enemy: shapes = new[] { Box(-.09f,-.1f,.09f,.44f), Box(-.09f,-.44f,.09f,-.26f) }; break;
            case MarkerIcon.Energy: shapes = new[] { new[] { new Vector2(-.08f,.45f), new Vector2(.30f,.45f), new Vector2(.06f,.06f),
                new Vector2(.37f,.06f), new Vector2(-.20f,-.45f), new Vector2(-.03f,-.06f), new Vector2(-.32f,-.06f) } }; break;
            case MarkerIcon.Door: shapes = new[] { Box(-.34f,-.44f,-.24f,.44f), Box(.24f,-.44f,.34f,.44f), Box(-.34f,.34f,.34f,.44f),
                Box(-.16f,-.44f,.16f,.24f) }; break;
            // A console: a screen on a stand
            case MarkerIcon.Console: shapes = new[] { Box(-.42f,-.02f,.42f,.08f), Box(-.42f,.36f,.42f,.44f), Box(-.42f,-.02f,-.32f,.44f),
                Box(.32f,-.02f,.42f,.44f), Box(-.06f,-.34f,.06f,-.02f), Box(-.30f,-.44f,.30f,-.34f), Box(-.2f,.14f,.12f,.24f) }; break;
            case MarkerIcon.Regroup: shapes = new[] { Arc(Vector2.zero,.30f,.42f,0f,360f,28), Circle(Vector2.zero,.14f,16) }; break;
            default: shapes = new[] { Circle(new Vector2(0,.12f),.30f,20), new[] { new Vector2(-.24f,0f), new Vector2(0,-.46f), new Vector2(.24f,0f) } }; break;
        }
        return markerIcons[i] = RasterShapes("Marker Icon " + icon, 96, shapes);
    }

    private static readonly Sprite[] workshopIcons = new Sprite[19], stationIcons = new Sprite[7];
    private static readonly Sprite[] awardIcons = new Sprite[6];
    internal static Sprite AwardSymbol(int kind)
    {
        if (kind < 0 || kind >= awardIcons.Length) return Sparkle;
        if (awardIcons[kind] != null) return awardIcons[kind];
        Vector2[] diamond = { new Vector2(0,.43f),new Vector2(.38f,0),new Vector2(0,-.43f),new Vector2(-.38f,0) };
        Vector2[] bolt = { new Vector2(-.10f,.43f),new Vector2(.28f,.43f),new Vector2(.08f,.05f),
            new Vector2(.36f,.05f),new Vector2(-.20f,-.43f),new Vector2(-.02f,-.06f),new Vector2(-.32f,-.06f) };
        Vector2[][] shapes;
        switch (kind)
        {
            case 0: shapes = new[] { Arc(Vector2.zero,.25f,.32f,0f,360f,32),
                Box(-.045f,.20f,.045f,.46f),Box(-.045f,-.46f,.045f,-.20f),
                Box(-.46f,-.045f,-.20f,.045f),Box(.20f,-.045f,.46f,.045f) }; break;
            case 1: shapes = new[] { Arc(Vector2.zero,.18f,.35f,0f,360f,32),
                Box(-.10f,.30f,.13f,.43f),Box(.10f,.35f,.30f,.43f), diamond }; break;
            case 2: shapes = new[] { Box(-.10f,-.38f,.10f,.38f),Box(-.38f,-.10f,.38f,.10f) }; break;
            case 3: shapes = new[] { bolt }; break;
            case 4: shapes = new[] { new[] {new Vector2(-.43f,.26f),new Vector2(-.20f,.05f),
                new Vector2(0,.39f),new Vector2(.20f,.05f),new Vector2(.43f,.26f),
                new Vector2(.30f,-.28f),new Vector2(-.30f,-.28f)},Box(-.30f,-.40f,.30f,-.32f) }; break;
            default: shapes = new[] { Box(-.42f,-.32f,.42f,-.19f),Box(-.32f,-.13f,-.14f,.28f),
                Box(-.09f,-.13f,.09f,.42f),Box(.14f,-.13f,.32f,.15f) }; break;
        }
        return awardIcons[kind] = RasterShapes("Award Symbol " + kind,96,shapes);
    }

    public static Sprite EquipmentIcon(int kind, bool station)
    {
        Sprite[] cache = station ? stationIcons : workshopIcons;
        if (kind < 0 || kind >= cache.Length) return ShieldIcon;
        if (cache[kind] != null) return cache[kind];
        // Each equipment family has a distinct silhouette; use existing cached white sprite rasterizer.
        Vector2[] bolt = { new Vector2(-.08f,.45f), new Vector2(.30f,.45f), new Vector2(.06f,.06f),
            new Vector2(.37f,.06f), new Vector2(-.20f,-.45f), new Vector2(-.03f,-.06f), new Vector2(-.32f,-.06f) };
        Vector2[] chevron = { new Vector2(-.42f,-.16f), new Vector2(0,.24f), new Vector2(.42f,-.16f),
            new Vector2(.42f,.02f), new Vector2(0,.42f), new Vector2(-.42f,.02f) };
        Vector2[] diamond = { new Vector2(0,.44f), new Vector2(.38f,0), new Vector2(0,-.44f), new Vector2(-.38f,0) };
        Vector2[][] shapes;
        if (station)
        {
            switch ((CoopMod)kind)
            {
                case CoopMod.ShieldPlus: shapes = new[] { ShieldOutline() }; break;
                case CoopMod.QuickCharge: shapes = new[] { bolt }; break;
                case CoopMod.Reboot: shapes = new[] { Arc(Vector2.zero,.30f,.43f,30f,330f,22), Box(-.07f,-.23f,.07f,.23f), Box(-.23f,-.07f,.23f,.07f) }; break;
                case CoopMod.Overdrive: shapes = new[] { chevron, Box(-.32f,-.37f,.32f,-.25f) }; break;
                case CoopMod.CapAmplifier: return cache[kind] = Sparkle;
                case CoopMod.AmmoForge: shapes = new[] { Box(-.36f,-.32f,-.14f,.32f), Box(-.11f,-.32f,.11f,.42f), Box(.14f,-.32f,.36f,.32f) }; break;
                default: shapes = new[] { bolt, Arc(Vector2.zero,.39f,.47f,0f,360f,32) }; break;
            }
        }
        else
        {
            switch ((CoopUpgrade)kind)
            {
                case CoopUpgrade.ReinforcedShell: return cache[kind] = ShieldIcon;
                case CoopUpgrade.Supercapacitor: shapes = new[] { Box(-.35f,-.28f,.35f,.28f), Box(.35f,-.12f,.44f,.12f) }; break;
                case CoopUpgrade.TurboThrusters: shapes = new[] { chevron }; break;
                case CoopUpgrade.SlideBoost: shapes = new[] { chevron, Box(-.42f,-.36f,.42f,-.26f) }; break;
                case CoopUpgrade.FieldMedic: shapes = new[] { Box(-.13f,-.43f,.13f,.43f), Box(-.43f,-.13f,.43f,.13f) }; break;
                case CoopUpgrade.PlasmaSpecialist: shapes = new[] { Circle(Vector2.zero,.34f,24), Box(.05f,.25f,.27f,.44f) }; break;
                case CoopUpgrade.ChainReaction: shapes = new[] { diamond, Circle(new Vector2(-.34f,.32f),.10f,12), Circle(new Vector2(.34f,-.32f),.10f,12) }; break;
                case CoopUpgrade.AdaptiveCore: shapes = new[] { diamond, Arc(Vector2.zero,.41f,.48f,0f,360f,32) }; break;
                case CoopUpgrade.EmergencyRepair: shapes = new[] { ShieldOutline(), Box(-.08f,-.44f,.08f,.44f) }; break;
                case CoopUpgrade.LastStand: shapes = new[] { bolt, Box(-.42f,-.43f,.42f,-.33f) }; break;
                case CoopUpgrade.HeavyPellets: shapes = new[] { Circle(new Vector2(-.25f,0),.16f,16), Circle(new Vector2(.25f,0),.16f,16), Circle(new Vector2(0,.28f),.16f,16), Circle(new Vector2(0,-.28f),.16f,16) }; break;
                case CoopUpgrade.SustainedFire: shapes = new[] { Box(-.40f,-.28f,-.19f,.28f), Box(-.105f,-.28f,.105f,.28f), Box(.19f,-.28f,.40f,.28f) }; break;
                case CoopUpgrade.PiercingFocus: shapes = new[] { Arc(Vector2.zero,.30f,.42f,0f,360f,32), Box(-.06f,-.48f,.06f,.48f), Box(-.48f,-.06f,.48f,.06f) }; break;
                case CoopUpgrade.QuickDraw: shapes = new[] { bolt, Box(-.44f,-.25f,-.24f,-.16f) }; break;
                case CoopUpgrade.ArcCapshot: shapes = new[] { bolt, Circle(new Vector2(-.36f,.36f),.09f,12), Circle(new Vector2(.36f,-.36f),.09f,12) }; break;
                case CoopUpgrade.RevivePulse: shapes = new[] { Box(-.09f,-.30f,.09f,.30f), Box(-.30f,-.09f,.30f,.09f), Arc(Vector2.zero,.38f,.46f,0f,360f,32) }; break;
                case CoopUpgrade.SiphonCore: shapes = new[] { diamond, Box(-.06f,-.48f,.06f,-.30f), Box(-.06f,.30f,.06f,.48f) }; break;
                case CoopUpgrade.ReactivePlating: shapes = new[] { ShieldOutline(), Arc(Vector2.zero,.40f,.47f,200f,340f,16) }; break;
                case CoopUpgrade.Calibration: shapes = new[] { Box(-.40f,-.40f,-.22f,-.05f), Box(-.09f,-.40f,.09f,.15f), Box(.22f,-.40f,.40f,.40f) }; break;
                case CoopUpgrade.Headhunter: shapes = new[] { Arc(Vector2.zero,.32f,.42f,0f,360f,32), Circle(Vector2.zero,.12f,16) }; break;
                case CoopUpgrade.Executioner: shapes = new[] { diamond, Box(-.44f,-.06f,.44f,.06f) }; break;
                case CoopUpgrade.PointBlank: shapes = new[] { Circle(Vector2.zero,.18f,16), Arc(Vector2.zero,.32f,.40f,300f,420f,16), Arc(Vector2.zero,.32f,.40f,120f,240f,16) }; break;
                case CoopUpgrade.HollowPoint: shapes = new[] { Arc(Vector2.zero,.22f,.40f,0f,360f,32) }; break;
                case CoopUpgrade.Momentum: shapes = new[] { chevron, Box(-.42f,-.40f,-.22f,-.30f), Box(-.10f,-.40f,.10f,-.30f), Box(.22f,-.40f,.42f,-.30f) }; break;
                case CoopUpgrade.Deadeye: shapes = new[] { Arc(Vector2.zero,.36f,.44f,0f,360f,32), Box(-.04f,-.30f,.04f,.30f), Box(-.30f,-.04f,.30f,.04f) }; break;
                case CoopUpgrade.Overkill: shapes = new[] { bolt, Arc(Vector2.zero,.40f,.47f,20f,160f,16) }; break;
                case CoopUpgrade.Berserker: shapes = new[] { ShieldOutline(), bolt }; break;
                default: shapes = new[] { diamond, Box(-.42f,-.40f,.42f,-.30f) }; break;
            }
        }
        return cache[kind] = RasterShapes("Equipment " + station + " " + kind, 64, shapes);
    }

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
