using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.EventSystems;

// The awards screen at the end of a match, between the result banner and the results (scoreboard,
// XP and map vote): MATCH AWARDS along the top, and for each award a card with who won it and why,
// with that player's drone hovering over it in their colour and cap, holding the gun form that fits
// the award. A player who won several gets one card: the first award as its headline row, the others
// as compact lines under it, on cards of one shared height. The cards come up one after another, each
// drone popping in over its card.
//
// The drones stand on lit podiums (with more than one winner the first one's, the match winner's when
// they won an award outside team modes, is raised) on a little stage of their own, in front of a dark backdrop with a soft
// column of light behind each winner, lit by a spotlight each, with cyan, white and gold confetti
// drifting down, built far above the map and filmed by a camera of its own (which eases in as the
// screen opens) drawn over the map view, so nothing in the map gets in the way. Purely local
// presentation: Manager builds it from the awards the host sent (Manager.Awards.cs). The match winner swoops;
// other winners celebrate in their award's own way (a nod, a full spin or a double hop, AwardStyle).
public class AwardStage : MonoBehaviour
{
    // One player and every award they won (a player who won several is shown once, with all of them
    // listed on their card)
    public class Entry
    {
        public string name;
        public int actor = -1;
        public Gun weapon;
        public Color color;
        public int hat;
        public int face;
        public int gunFinish;
        // Drone skin (see DroneSkins)
        public int droneSkin;
        // Hands (see HandStyles)
        public int handStyle;
        public bool teamMode, mine;
        // Won the match itself: beams (FaceMood.Win) rather than just looking pleased
        public bool won;
        public bool unarmed;
        public readonly List<string> titles = new List<string>();
        public readonly List<string> details = new List<string>();
    }

    // Timing: a moment for the title, then each player's card, then a long hold on all of them
    private const float IntroTime = 0.65f, PerAward = 0.65f, HoldTime = 3.6f;
    public static float Duration(int count) => IntroTime + count * PerAward + HoldTime;

    // Far above any map, so the map's own geometry is never in the shot (the camera's far plane is short)
    private static readonly Vector3 StageOrigin = new Vector3(0f, 3000f, 0f);
    private const float CameraDistance = 7.5f, FieldOfView = 30f;
    // The player prefab's proportions (as in MenuBattle)
    private const float FeetToRoot = 0.97f, RootToGun = 0.556f, HoverHeight = 0.12f;
    // Cards: size and gap in canvas units, and where their tops sit (fraction of the screen's height)
    // A card's height: the name, the first award as a full row (title over detail), then a compact line
    // for each further award. Every card is as tall as the one with the most, so the row stays even.
    private const float CardWidth = 360f, CardGap = 110f, CardTop = 0.31f;
    private const float CardNameHeight = 60f, CardAwardHeight = 66f, CardExtraHeight = 34f, CardPadding = 10f;
    // Podiums: how tall the others' and the first (centre) one are, and their widest diameter (metres)
    private const float PodiumHeight = 0.24f, FirstPodiumHeight = 0.46f, PodiumWidth = 1.45f;
    // The camera's entrance: how long, and how far back and up it starts
    private const float EntranceTime = 0.85f;
    private static readonly Vector3 EntranceOffset = new Vector3(0f, 0.35f, -1.6f);
    private const float PopTime = 0.4f;

    // 0 nod, 1 spin, 2 double hop, the same for an award every time
    private static int AwardStyle(string award) => AwardSum(award) % 3;

    private static int AwardSum(string award)
    {
        int sum = 0;
        if (award != null) foreach (char c in award) sum += c;
        return sum;
    }

    private class Drone
    {
        public Transform root;
        public Vector3 home;
        public float yaw, phase, scale;
        public float jumpTravel = 1f;
        // Feet to the top of its hat at scale 1, measured once it's dressed
        public float top = DroneTop;
        public float shownAt = -1f;
        public bool winner;
        public string award;
        public Transform weapon, head, prop, body, pedestal, spot, backGlow;
        // Gestures once it has landed and every few seconds after; your own drone's stop for good at your first move, except the ones you pick
        public DroneHands hands;
        public bool thumbDone;
        // The gesture playing (gestureAt: when it began, or -1), and when the next one of its own comes
        public int actor = -1, gesture, gestureSeed, gestureTurn;
        public float gestureAt = -1f, nextGesture = -1f, emoteAt = -1f;
        public float podiumHeight;
        public Vector3 spotOffset;
        public Gun form;
        public DroneBody shell;
        public LineRenderer muzzle;
        public Color color;
        public GunSatellites satellites;
        public PlayerSounds sounds;
        public Vector3 bodyPosition, bodyScale, headPosition, headScale, gunPosition;
        public Quaternion bodyRotation;
        public PlasmaGrenade grenade;
        public Quaternion headRest, weaponRest;
    }

    // What the players' drones were last told to play, by player, kept by the Manager (it may hear of one before
    // this stage exists), and how your own pick gets there. Null on the Play of the Game stage.
    public struct Emote
    {
        public int gesture, seed;
        public float at;
    }
    internal Dictionary<int, Emote> Emotes;
    internal System.Action<int> SendEmote;

    private readonly List<Drone> drones = new List<Drone>();
    private readonly DroneCompany company = new DroneCompany(MatchAwards.MaxShowcasedPlayers);
    private readonly List<CanvasGroup> cards = new List<CanvasGroup>();
    private readonly List<RectTransform> cardRects = new List<RectTransform>();
    private Camera cam;
    internal Camera View => cam;
    private Vector3 camHome;
    private Quaternion camHomeRotation;
    private float entranceStart = -1f;
    // Your own drone's gun holder, if you won an award: it follows the cursor
    private Transform myGun;
    private Quaternion myGunRest;
    private bool myGunRestSet;
    private RectTransform screen;
    private CanvasGroup titleGroup;
    private bool fogWas, fogTaken;

    // Your own drone, if you won an award: it jumps and crouches with the game's Jump and Crouch
    // (crouch toggles, as in a match; jumping stands it up)
    private Drone myDrone;
    private float myHeight, myRise, myCrouch,myJumpAge=-1f;
    private Transform lowBody, lowHead;
    private float nextStageShot, recoil, touchYaw, touchPitch;
    private bool touchJump, touchCrouch, touchFire, touchFireHeld;
    private RectTransform touchStageControls, desktopStageControls;
    private int aimFinger = int.MinValue;
    private int fireFinger = int.MinValue;
    private RectTransform stageControls;
    private int stageWidth, stageHeight;
    private Vector2 stageSize, controlsSize, stageOrigin;
    private Transform stageFloor;
    private readonly Vector3[] stageCorners = new Vector3[4];
    private bool localAwards;
    private const float VoteSpace = 344f;
    private const float FooterSpace = 82f;
    internal static bool StackControls(float width) => width < VoteSpace + 540f;
    private readonly BeamFade[] stageBeams = new BeamFade[12];
    private readonly float[] beamStarted = new float[12];
    private int nextBeam;
    internal bool Interactive => myDrone != null && myDrone.root.gameObject.activeInHierarchy;
    private bool myCrouched;
    private const float JumpSpeed=LobbyShowcaseRules.JumpSpeed, JumpGravity=LobbyShowcaseRules.JumpGravity, CrouchDrop=LobbyShowcaseRules.CrouchDrop;
    private Gun[] forms;
    private Gun startingGun;

    // Builds the stage (nothing shows until Play). template: the camera whose look (post-processing,
    // anti-aliasing) to copy, e.g. the map camera.
    public static AwardStage Create(List<Entry> entries, Camera template, Transform canvas)
    {
        AwardStage stage = new GameObject("Award Stage").AddComponent<AwardStage>();
        stage.transform.position = StageOrigin;
        // The match winner, if they won an award, takes the raised first podium. Not in team modes,
        // where every member of the winning team counts as a winner
        int winner = entries.FindIndex(e => e.won && !e.teamMode);
        if (winner > 0)
        {
            Entry first = entries[winner];
            entries.RemoveAt(winner);
            entries.Insert(0, first);
        }
        stage.Build(entries, template, canvas);
        // The entrance starts as the stage fades in, not after it's already showing
        stage.entranceStart = Time.unscaledTime;
        return stage;
    }

    // Single-player cinematic, using the exact same character builder as the award lineup.
    // Local featured player can pose and fire using the same stage controls as award winners.
    public static AwardStage CreateHighlight(Entry entry, Camera template, Transform canvas, string reason)
    {
        AwardStage stage = PrepareHighlight(entry, template, canvas, reason, out IEnumerator steps);
        stage.RevealHighlight(steps);
        return stage;
    }

    // The same stage built ahead, hidden (stage and screen inactive, so its camera, lights and fog
    // change wait too): the caller runs steps a step a frame (Manager, during the final replay) and
    // RevealHighlight shows it, finishing any steps left. Building it all in the frame of the cut
    // into the Play of the Game froze that cut on phones and tablets.
    public static AwardStage PrepareHighlight(Entry entry, Camera template, Transform canvas, string reason, out IEnumerator steps)
    {
        AwardStage stage = new GameObject("Play of the Game Stage").AddComponent<AwardStage>();
        stage.gameObject.SetActive(false);
        stage.transform.position = StageOrigin;
        steps = stage.HighlightSteps(entry, template, canvas, reason);
        return stage;
    }

    public void RevealHighlight(IEnumerator steps)
    {
        if (steps != null) while (steps.MoveNext()) { }
        // The maps' fog is for their distances; on this little stage it would only grey the drones
        fogWas = RenderSettings.fog;
        fogTaken = true;
        RenderSettings.fog = false;
        gameObject.SetActive(true);
        if (screen != null)
        {
            screen.gameObject.SetActive(true);
            screen.SetAsLastSibling();
        }
        // Renderers report their bounds only once active
        highlightDrone.root.rotation = Quaternion.Euler(0f, 180f, 0f);
        highlightDrone.top = MeasureTop(highlightDrone.root);
        // Fit the actual dressed silhouette, not a spherical envelope plus permanent jump room.
        // Measure the full range of the hero's short turn once, not during gameplay frames.
        highlightBodyBounds = MeasureHighlightBounds(highlightDrone.root, highlightDrone.root);
        highlightHeadBounds = MeasureHighlightBounds(highlightDrone.root, highlightDrone.head);
        highlightDrone.root.rotation = Quaternion.Euler(0f, 180f, 0f);
        highlightDrone.shownAt = Time.unscaledTime;
        LayoutHighlight();
        FrameHighlight(GameSettings.ReducedMotion ? 1f : 0f, 0f);
    }

    private bool highlightStage;
    private Drone highlightDrone;
    private RectTransform highlightText;
    private CanvasGroup highlightTextGroup;
    private Bounds highlightBodyBounds, highlightHeadBounds;

    private bool highlightWide;
    private float highlightBottom;
    private readonly List<CanvasGroup> highlightRows = new List<CanvasGroup>();
    private readonly List<Transform> highlightAccents = new List<Transform>();
    private Image highlightFade;
    private Transform highlightWeapon;

    // Built while the stage is inactive; RevealHighlight measures and frames it once it's shown
    private IEnumerator HighlightSteps(Entry entry, Camera template, Transform canvas, string reason)
    {
        highlightStage = true;
        LoadForms();
        BuildCamera(template);
        BuildLights();
        yield return null;
        highlightDrone = BuildDrone(entry, 0);
        highlightDrone.root.gameObject.SetActive(true);
        highlightDrone.scale = 1f;
        highlightDrone.home = transform.position;
        highlightDrone.root.SetPositionAndRotation(highlightDrone.home, Quaternion.Euler(0f, 180f, 0f));
        yield return null;
        float floorY = highlightDrone.home.y - FeetToRoot - HoverHeight;
        Vector3 feet = new Vector3(highlightDrone.home.x, floorY, highlightDrone.home.z);
        Pedestal(feet, entry.color);
        Spotlight(feet, entry.color);
        Floor(floorY);
        drones.Add(highlightDrone);
        BuildHighlightBackdrop(entry, floorY);
        highlightWeapon = highlightDrone.root.Find("Weapon");
        yield return null;

        screen = new GameObject("Highlight Introduction", typeof(RectTransform)).GetComponent<RectTransform>();
        screen.gameObject.SetActive(false);
        screen.SetParent(canvas, false);
        UITheme.Stretch(screen);
        highlightText = new GameObject("Featured Player", typeof(RectTransform)).GetComponent<RectTransform>();
        RectTransform safe = UITheme.NewSafeArea(screen, "Highlight safe area");
        highlightText.SetParent(safe, false);
        highlightTextGroup = highlightText.gameObject.AddComponent<CanvasGroup>();
        highlightTextGroup.interactable = highlightTextGroup.blocksRaycasts = false;
        highlightTextGroup.alpha = 0f;
        Image panel = UITheme.NewImage("Identity Plate", highlightText, new Color(0.055f, 0.085f, 0.125f, 0.88f), UITheme.PanelRadius);
        UITheme.Stretch(panel.rectTransform);
        panel.raycastTarget = false;
        Image stripe = UITheme.NewImage("Gold Accent", highlightText, UITheme.Reward, 0f);
        SetHighlightRect(stripe.rectTransform, .045f, .89f, .28f, .92f);
        HighlightText("Heading", "PLAY OF THE GAME", UITheme.Reward, 38, .045f, .63f, .955f, .86f, UITheme.FontRole.Display);
        HighlightText("Player Name", TextRules.Escape(entry.name), UITheme.TextColor, 76, .045f, .24f, .955f, .63f, UITheme.FontRole.Display);
        HighlightText("Play Category", reason, entry.color, 25, .045f, .06f, .955f, .24f, UITheme.FontRole.Data);
        highlightFade = UITheme.NewImage("Cinematic Cut", screen, Color.black, 0f);
        UITheme.Stretch(highlightFade.rectTransform);
        highlightFade.raycastTarget = false;
        if (entry.mine)
        {
            BuildStageControls(safe);
            highlightFade.transform.SetAsLastSibling();
        }
    }

    private void BuildHighlightBackdrop(Entry entry, float floorY)
    {
        Backdrop(floorY);
        // Wide diagonal accents and a large translucent brand sparkle distinguish the hero
        // reveal from the multi-player awards stage without new materials or textures.
        for (int i = 0; i < 5; i++)
        {
            Transform strip = Primitive(PrimitiveType.Cube, "Cinematic slash", transform);
            strip.position = new Vector3(-6f + i * 3f, floorY + 2.6f, transform.position.z + BackdropDistance - .09f);
            strip.rotation = Quaternion.Euler(0f,0f,-24f);
            strip.localScale = new Vector3(i == 2 ? .11f : .04f, 13f, .025f);
            Paint(strip, DroneBody.GlowMaterial, entry.color * .35f, entry.color * .25f);
            highlightAccents.Add(strip);
        }
        if (UITheme.Sparkle != null)
        {
            var icon = new GameObject("Highlight emblem", typeof(SpriteRenderer));
            icon.transform.SetParent(transform, false);
            icon.transform.position = new Vector3(transform.position.x, floorY + 2.3f, transform.position.z + BackdropDistance - .16f);
            icon.transform.localScale = Vector3.one * 4f / Mathf.Max(.01f, UITheme.Sparkle.bounds.size.x);
            SpriteRenderer renderer = icon.GetComponent<SpriteRenderer>();
            renderer.sprite = UITheme.Sparkle;
            renderer.color = new Color(entry.color.r,entry.color.g,entry.color.b,.1f);
        }
    }

    private static void SetHighlightRect(RectTransform rect, float x0, float y0, float x1, float y1)
    {
        rect.anchorMin = new Vector2(x0, y0);
        rect.anchorMax = new Vector2(x1, y1);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private void HighlightText(string label, string value, Color color, int size,
        float x0, float y0, float x1, float y1, UITheme.FontRole role)
    {
        Text text = UITheme.NewText(label, highlightText, size, color, TextAnchor.MiddleLeft);
        UITheme.SetFont(text, role);
        SetHighlightRect(text.rectTransform, x0, y0, x1, y1);
        text.text = value;
        text.resizeTextForBestFit = true;
        text.resizeTextMinSize = 10;
        text.resizeTextMaxSize = size;
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
        text.raycastTarget = false;
        CanvasGroup row = text.gameObject.AddComponent<CanvasGroup>();
        row.alpha = 0f;
        highlightRows.Add(row);
    }

    private void LayoutHighlight()
    {
        highlightWide = Screen.width >= Screen.height * 1.35f;
        // Give the hero more screen width on landscape, and more height above the identity
        // panel on narrow displays. The touch/keyboard controls keep their own bottom band.
        Vector2 size = ((RectTransform)highlightText.parent).rect.size;
        float footer = FooterSpace + (myDrone != null && StackControls(size.x) ? 56f : 0f);
        float bottom = Mathf.Clamp(footer / Mathf.Max(1f, size.y), .055f, .35f);
        if (highlightWide) SetHighlightRect(highlightText, .045f, Mathf.Max(bottom, .27f), .405f, .65f);
        else SetHighlightRect(highlightText, .075f, bottom, .925f, bottom + .20f);
        highlightBottom = highlightWide ? bottom : bottom + .225f;
    }

    private static Bounds MeasureHighlightBounds(Transform root, Transform subject)
    {
        Renderer[] renderers = subject.GetComponentsInChildren<Renderer>();
        DroneBody shell = subject.GetComponentInChildren<DroneBody>();
        Quaternion rest = root.rotation;
        Bounds bounds = new Bounds(subject.position, Vector3.zero);
        bool found = false;
        // Include the reveal's turn, final pose and a small idle sway. Bounds are relative to
        // the stage origin to keep projection arithmetic precise far above the actual map.
        for (int yaw = 144; yaw <= 200; yaw += 8)
        {
            root.rotation = Quaternion.Euler(0f, yaw, 0f);
            foreach (Renderer renderer in renderers)
            {
                if (!renderer.enabled || renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer
                    || (shell != null && shell.IsJetEffect(renderer))) continue;
                Bounds sample = renderer.bounds;
                sample.center -= root.position;
                if (found) bounds.Encapsulate(sample);
                else { bounds = sample; found = true; }
            }
        }
        root.rotation = rest;
        if (!found) bounds = new Bounds(subject.position - root.position, Vector3.one);
        bounds.Expand(.12f);
        return bounds;
    }

    // Solve perspective containment for all eight corners, with the composition offset
    // already included. Unlike adding the horizontal radius to the camera distance, this
    // accounts for actual depth and permits a much tighter shot on wide screens.
    private Vector3 FitHighlight(Bounds bounds, Rect area)
    {
        float tan = Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad * .5f);
        float horizontalTan = tan * Mathf.Max(.2f, cam.aspect);
        Vector3 center = bounds.center;
        Vector2 offset = new Vector2((area.center.x - .5f) * 2f * horizontalTan,
            (area.center.y - .5f) * 2f * tan);
        float left = (area.xMin - .5f) * 2f * horizontalTan;
        float right = (area.xMax - .5f) * 2f * horizontalTan;
        float bottom = (area.yMin - .5f) * 2f * tan;
        float top = (area.yMax - .5f) * 2f * tan;
        float distance = cam.nearClipPlane + bounds.extents.z + .08f;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = Vector3.Scale(bounds.extents, new Vector3(
                (i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
            distance = Mathf.Max(distance, (left * corner.z - corner.x) / (offset.x - left));
            distance = Mathf.Max(distance, (corner.x - right * corner.z) / (right - offset.x));
            distance = Mathf.Max(distance, (bottom * corner.z - corner.y) / (offset.y - bottom));
            distance = Mathf.Max(distance, (corner.y - top * corner.z) / (top - offset.y));
        }
        return highlightDrone.home + center - new Vector3(offset.x * distance, offset.y * distance, distance);
    }

    private void FrameHighlight(float reveal, float jump)
    {
        Rect bodyArea = highlightWide ? Rect.MinMaxRect(.425f, Mathf.Max(.10f, highlightBottom), .985f, .96f)
            : Rect.MinMaxRect(.035f, highlightBottom, .965f, .975f);
        Rect headArea = highlightWide ? Rect.MinMaxRect(.425f, Mathf.Max(.16f, highlightBottom), .985f, .95f)
            : Rect.MinMaxRect(.035f, highlightBottom + .035f, .965f, .975f);
        Vector3 body = FitHighlight(highlightBodyBounds, bodyArea);
        Vector3 head = FitHighlight(highlightHeadBounds, headArea);
        bool reduced = GameSettings.ReducedMotion;
        // In reduced motion the shot is fixed. Fit jump travel to actual remaining headroom
        // instead of shrinking the drone. Otherwise track vertical jump travel without zooming.
        if (highlightDrone == myDrone)
        {
            float tan = Mathf.Tan(cam.fieldOfView * Mathf.Deg2Rad * .5f);
            float nearDepth = Mathf.Max(cam.nearClipPlane, highlightDrone.home.z + highlightBodyBounds.min.z - body.z);
            float visibleTop = body.y + .96f * nearDepth * tan;
            float headroom = Mathf.Max(0f, visibleTop - (highlightDrone.home.y + highlightBodyBounds.max.y));
            float apex = JumpSpeed * JumpSpeed / (2f * JumpGravity);
            highlightDrone.jumpTravel = reduced ? Mathf.Clamp01(headroom / apex) : 1f;
        }
        Vector3 position = Vector3.Lerp(head, body, reduced ? 1f : reveal);
        if (!reduced) position.y += Mathf.Max(0f, jump);
        cam.transform.SetPositionAndRotation(position, Quaternion.identity);
        cam.farClipPlane = Mathf.Max(40f, highlightDrone.home.z - position.z + 16f);
    }

    public void HideHighlight()
    {
        if (cam != null) cam.enabled = false;
        if (screen != null) screen.gameObject.SetActive(false);
        if (fogTaken) RenderSettings.fog = fogWas;
        fogTaken = false;
        gameObject.SetActive(false);
    }

    public IEnumerator PlayHighlight(float until, float fallbackUntil = 0f, System.Func<bool> clipReady = null)
    {
        float start = Time.unscaledTime;
        float duration = Mathf.Max(.01f, until - start);
        float plannedEnd = until;
        if (clipReady != null) until = Mathf.Max(until, fallbackUntil);
        GameSfx.Play2D(GameSfx.HighlightReveal, .14f);
        while (Time.unscaledTime < until && !Skip)
        {
            // Keep posing if the replay never arrives. Allow a short network grace period,
            // leaving time for the fade without pushing the shared finish deadline.
            if (clipReady != null && Time.unscaledTime <= plannedEnd + .3f && clipReady())
            {
                until = Mathf.Min(until, Mathf.Max(plannedEnd, Time.unscaledTime + .2f));
                clipReady = null;
            }
            float age = Time.unscaledTime - start;
            float reveal = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / .65f));
            bool reduced = GameSettings.ReducedMotion;
            LayoutHighlight();
            highlightTextGroup.alpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(age / .22f));
            for (int i = 0; i < highlightRows.Count; i++)
                highlightRows[i].alpha = Mathf.SmoothStep(0f,1f,Mathf.Clamp01((age - (reduced ? 0f : i * .13f))/.25f));
            if (highlightFade != null)
            {
                float edge = Mathf.Min(age, until - Time.unscaledTime);
                float alpha = Mathf.SmoothStep(1f, 0f, edge / (reduced ? .08f : .2f));
                highlightFade.color = new Color(0f, 0f, 0f, alpha);
            }
            if (highlightWeapon != null && !reduced && highlightDrone != myDrone)
                highlightWeapon.localRotation = Quaternion.Euler(Mathf.Lerp(-18f,0f,reveal), 0f, Mathf.Sin(reveal*Mathf.PI)*-7f);
            if (!reduced)
                for (int i = 0; i < highlightAccents.Count; i++)
                    highlightAccents[i].localPosition = new Vector3(-6f+i*3f+age*.18f, highlightAccents[i].localPosition.y, highlightAccents[i].localPosition.z);
            float jump = highlightDrone == myDrone ? MoveMine(Time.unscaledDeltaTime) : 0f;
            highlightDrone.root.position = highlightDrone.home + Vector3.up * (jump + (reduced ? 0f : Mathf.Sin(age * 2.8f) * .045f));
            highlightDrone.root.rotation = Quaternion.Euler(0f, reduced ? 195f : Mathf.Lerp(148f, 195f, reveal) + Mathf.Sin(age * 1.5f) * 4f, 0f);
            // Start close on the face/hat, ease back during the first part, then hold a
            // stable full-body hero composition for posing before the actual replay.
            float pullbackTime = Mathf.Min(1.35f, duration * .55f);
            float cameraReveal = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((age - .12f) / Mathf.Max(.1f, pullbackTime)));
            FrameHighlight(reduced ? 1f : cameraReveal, jump);
            yield return null;
        }
    }

    // Reveals the awards one by one, then holds; ends after Duration
    // until: when to end (unscaled time); by default after Duration
    // Set by the Manager when the vote to skip the cinematics passes: Play and PlayHighlight end early
    public bool Skip;

    public IEnumerator Play(float until = -1f)
    {
        float start = Time.unscaledTime;
        StartCoroutine(Fade(titleGroup, 0.4f));
        float end = until >= 0f ? until : start + Duration(drones.Count);
        // If replay delivery consumed some of the slot, still reveal every award
        // and reserve the final portion for reading the assembled lineup.
        float available = Mathf.Max(0f, end - start);
        float pacing = Mathf.Clamp01(available / Mathf.Max(.01f, IntroTime + drones.Count * PerAward + 1.2f));
        float next = start + IntroTime * pacing;
        while (!Skip && Time.unscaledTime < next && Time.unscaledTime < end) yield return null;
        for (int i = 0; i < drones.Count; i++)
        {
            if (Skip || Time.unscaledTime >= end) yield break;
            drones[i].shownAt = Time.unscaledTime;
            drones[i].root.gameObject.SetActive(true);
            StartCoroutine(Fade(cards[i], 0.3f));
            FeedbackUI.AwardShown();
            next += PerAward * pacing;
            while (!Skip && Time.unscaledTime < next && Time.unscaledTime < end) yield return null;
        }
        while (Time.unscaledTime < end && !Skip) yield return null;
    }

    private void OnDestroy()
    {
        if (fogTaken) RenderSettings.fog = fogWas;
        foreach (ConfettiBatch batch in confetti)
            if (batch.mesh != null) Destroy(batch.mesh);
        if (screen != null) Destroy(screen.gameObject);
    }

    #region Building

    private void Build(List<Entry> entries, Camera template, Transform canvas)
    {
        // The maps' fog is for their distances; on this little stage it would only grey the drones
        fogWas = RenderSettings.fog;
        fogTaken = true;
        RenderSettings.fog = false;

        LoadForms();
        BuildCamera(template);
        BuildUi(entries, canvas);
        BuildLights();
        // The cards are laid out now: put each drone over its card
        Canvas.ForceUpdateCanvases();
        Vector3 floor = Vector3.zero;
        for (int i = 0; i < entries.Count; i++)
        {
            Drone drone = BuildDrone(entries[i], i);
            drone.podiumHeight = i == 0 && entries.Count > 1 ? FirstPodiumHeight : PodiumHeight;
            Vector3 stand = FeetOver(cardRects[i]);
            Vector3 feet = stand + Vector3.up * drone.podiumHeight;
            floor = stand;
            FrameAwardDrone(drone, feet, i, entries.Count);
            drone.root.position = drone.home;
            drone.root.rotation = Quaternion.Euler(0f, drone.yaw, 0f);
            drone.pedestal = Podium(stand, drone.podiumHeight, entries[i].color);
            drone.backGlow = BackGlow(stand, entries[i].color);
            drone.spot = Spotlight(feet, entries[i].color);
            drone.spotOffset = drone.spot.position - feet;
            drones.Add(drone);
        }
        SizePodiums();
        Floor(floor.y);
        Backdrop(floor.y);
        Confetti(floor.y);
        if (myDrone != null) BuildStageControls(screen);
        stageWidth = Screen.width; stageHeight = Screen.height;
    }

    // How far behind the drones the backdrop stands
    private const float BackdropDistance = 4.5f;
    private static readonly Color BackdropColor = new Color(0.055f, 0.085f, 0.125f);

    // Keep the silhouette clear as the camera moves past the podiums.
    private void Backdrop(float floorY)
    {
        float wallZ = transform.position.z + BackdropDistance;
        Transform wall = Primitive(PrimitiveType.Cube, "Backdrop", transform);
        wall.position = new Vector3(transform.position.x, floorY + 6f, wallZ + 0.1f);
        wall.localScale = new Vector3(40f, 14f, 0.2f);
        Paint(wall, DroneBody.ShellMaterial, BackdropColor, Color.black);
    }

    // A spotlight from above and in front, making a pool of light round each drone
    private Transform Spotlight(Vector3 feet, Color color)
    {
        Light spot = NewLight("Spot", LightType.Spot, Color.Lerp(Color.white, color, 0.25f), 7f);
        spot.transform.position = feet + new Vector3(0f, 5f, -2.5f);
        spot.transform.rotation = Quaternion.LookRotation(feet + Vector3.up * 0.6f - spot.transform.position);
        spot.range = 12f;
        spot.spotAngle = 32f;
        spot.innerSpotAngle = 18f;
        return spot.transform;
    }

    private static void Paint(Transform part, Material material, Color color, Color emission)
    {
        Renderer r = part.GetComponent<Renderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", emission);
        r.SetPropertyBlock(block);
    }

    // Confetti drifting down over the stage, spinning as it falls and starting again at the top
    private sealed class Piece
    {
        public Vector3[] shape;
        public Vector3 position, spin;
        public Quaternion rotation;
        public float fall, sway, phase;
    }

    // One dynamic mesh per tint. Each piece is a double-sided triangle fan with a shared
    // local shape. Only positions and normals change while the awards are playing.
    private sealed class ConfettiBatch
    {
        public readonly List<Piece> pieces = new List<Piece>();
        public readonly Mesh mesh = new Mesh { name = "Award Confetti" };
        public Vector3[] vertices, normals;

        public void Build()
        {
            int count = 0;
            foreach (Piece p in pieces) count += p.shape.Length;
            vertices = new Vector3[count];
            normals = new Vector3[count];
            int[] triangles = new int[(count - pieces.Count) * 6];
            int start = 0, index = 0;
            foreach (Piece p in pieces)
            {
                int sides = p.shape.Length - 1;
                for (int i = 0; i < sides; i++)
                {
                    int a = start + i + 1, b = start + (i + 1) % sides + 1;
                    triangles[index++] = start;
                    triangles[index++] = a;
                    triangles[index++] = b;
                    triangles[index++] = start;
                    triangles[index++] = b;
                    triangles[index++] = a;
                }
                start += p.shape.Length;
            }
            mesh.MarkDynamic();
            mesh.vertices = vertices;
            mesh.triangles = triangles;
        }
    }

    private readonly List<ConfettiBatch> confetti = new List<ConfettiBatch>(3);
    private float confettiTop, confettiBottom;
    private const int ConfettiCount = 48;

    private void Confetti(float floorY)
    {
        float localFloor = floorY - transform.position.y;
        confettiBottom = localFloor - 0.2f;
        confettiTop = localFloor + 5.5f;
        Vector3[] starShape = new Vector3[9];
        for (int i = 0; i < 8; i++)
        {
            float angle = i * Mathf.PI / 4f;
            float radius = i % 2 == 0 ? 0.18f : 0.18f * 0.28f;
            starShape[i + 1] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;
        }
        Vector3[] strip = {
            Vector3.zero, new Vector3(-0.035f, 0, -0.055f), new Vector3(0.035f, 0, -0.055f),
            new Vector3(0.035f, 0, 0.055f), new Vector3(-0.035f, 0, 0.055f)
        };
        foreach (Color tint in new[] { UITheme.Capshot, Color.white, UITheme.AccentText })
        {
            var batch = new ConfettiBatch();
            confetti.Add(batch);
            var go = new GameObject("Confetti", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = batch.mesh;
            Paint(go.transform, DroneBody.GlowMaterial, tint, tint * 0.5f);
        }
        for (int i = 0; i < ConfettiCount; i++)
        {
            bool star = i % 3 == 0;
            int tint = star && i % 2 == 0 ? 0 : i % 4 == 3 ? 1 : 2;
            confetti[tint].pieces.Add(new Piece
            {
                shape = star ? starShape : strip,
                position = new Vector3(Random.Range(-6f, 6f), Random.Range(confettiBottom, confettiTop), Random.Range(-2f, 4f)),
                rotation = Random.rotation,
                spin = Random.onUnitSphere * Random.Range(120f, 360f),
                fall = Random.Range(0.5f, 1.1f),
                sway = Random.Range(0.15f, 0.4f),
                phase = Random.value * 10f,
            });
        }
        foreach (ConfettiBatch batch in confetti) batch.Build();
        FallConfetti(0f, 0f);
    }

    private void FallConfetti(float dt, float time)
    {
        foreach (ConfettiBatch batch in confetti)
        {
            int index = 0;
            foreach (Piece p in batch.pieces)
            {
                p.position.y -= p.fall * dt;
                p.position.x += Mathf.Sin(time * 1.3f + p.phase) * p.sway * dt;
                if (p.position.y < confettiBottom) p.position.y = confettiTop;
                p.rotation *= Quaternion.Euler(p.spin * dt);
                Vector3 normal = p.rotation * Vector3.up;
                foreach (Vector3 vertex in p.shape)
                {
                    batch.vertices[index] = p.position + p.rotation * vertex;
                    batch.normals[index++] = normal;
                }
            }
            batch.mesh.vertices = batch.vertices;
            batch.mesh.normals = batch.normals;
            batch.mesh.RecalculateBounds();
        }
    }

    private void LoadForms()
    {
        GameObject prefab = Resources.Load<GameObject>("Player");
        Player pose = prefab != null ? prefab.GetComponent<Player>() : null;
        if (pose != null && pose.crouchingCollider != null && pose.crouchingColliderHead != null)
        {
            lowBody = pose.crouchingCollider.transform;
            lowHead = pose.crouchingColliderHead.transform;
        }
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        if (weapon == null || weapon.loadout == null) return;
        if (weapon.loadout.Length > 0) startingGun = weapon.loadout[weapon.PreferredStartingSlot];
        List<Gun> usable = new List<Gun>();
        foreach (Gun g in weapon.loadout) if (g != null && g.prefab != null) usable.Add(g);
        forms = usable.ToArray();
    }

    // The gun form that fits the award: the sniper rifle for cap shots, and so on
    private Gun FormFor(string title)
    {
        if (forms == null || forms.Length == 0) return null;
        string wanted = title switch
        {
            "CAPSHOT KING" or "DEADEYE" or "LONGSHOT" or "SHARPSHOOTER" => "Sniper Rifle",
            "UNTOUCHABLE" => "Shotgun",
            "STICKY FINGERS" or "DEMOLITION EXPERT" or "CAP THIEF" => "Pistol",
            "PUNCHING BAG" => "Pistol",
            _ => "Machine Gun",
        };
        foreach (Gun g in forms) if (g.gunName == wanted) return g;
        return forms[0];
    }

    private void BuildCamera(Camera template)
    {
        GameObject go = new GameObject("Award Camera");
        go.transform.SetParent(transform, false);
        // Looking along +z at the drones, from a little above their middles
        go.transform.localPosition = new Vector3(0f, 1.25f, -CameraDistance);
        go.transform.localRotation = Quaternion.Euler(3f, 0f, 0f);
        camHome = go.transform.localPosition;
        camHomeRotation = go.transform.localRotation;
        cam = go.AddComponent<Camera>();
        cam.fieldOfView = FieldOfView;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 40f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = BackdropColor;
        cam.useOcclusionCulling = false;
        // Drawn after (over) the map camera, whose camera Manager turns off meanwhile (its audio listener keeps running)
        cam.depth = (template != null ? template.depth : 0f) + 10f;

        UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        if (template != null)
        {
            UniversalAdditionalCameraData from = template.GetUniversalAdditionalCameraData();
            data.antialiasing = from.antialiasing;
            data.antialiasingQuality = from.antialiasingQuality;
        }
    }

    private void BuildLights()
    {
        // A soft key light from above the camera, and a cool rim from behind
        Light key = NewLight("Key", LightType.Directional, new Color(1f, 0.96f, 0.9f), 1.1f);
        key.transform.rotation = Quaternion.Euler(38f, 18f, 0f);
        Light rim = NewLight("Rim", LightType.Directional, new Color(0.55f, 0.7f, 1f), 0.8f);
        rim.transform.rotation = Quaternion.Euler(25f, 200f, 0f);
    }

    private Light NewLight(string name, LightType type, Color color, float intensity)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(transform, false);
        Light light = go.AddComponent<Light>();
        light.type = type;
        light.color = color;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
        return light;
    }

    private Drone BuildDrone(Entry entry, int index)
    {
        Drone drone = new Drone { phase = index * 1.7f, winner = entry.won, award = entry.titles.Count > 0 ? entry.titles[0] : "" };
        drone.color = entry.color;
        drone.actor = entry.actor;
        if (entry.mine) myDrone = drone;
        drone.root = new GameObject("Award Drone " + (index + 1)).transform;
        drone.root.SetParent(transform, false);

        // Off the kill replays' shelf when it has one: a drone built from scratch is most of a stage's cost
        DroneBody dressed = KillReplayView.DressedDrone(drone.root, "Standing", entry.color, entry.teamMode, entry.hat, entry.face,
            out Transform body, out Transform head);
        dressed.showSparks = true;
        dressed.SetSkin(entry.droneSkin);
        dressed.HandStyle = entry.handStyle;
        drone.shell = dressed;
        // The punching bag has taken a beating: its lights flicker and its collar sparks
        if (dressed != null && entry.titles.Contains("PUNCHING BAG")) dressed.SetHealth(0.2f);
        // The match's winners beam; everyone else is pleased with their award
        else if (dressed != null && entry.won) dressed.Triumph(float.PositiveInfinity);
        else if (dressed != null) dressed.Celebrate(float.PositiveInfinity);
        drone.head = head;
        drone.body = body;
        drone.bodyPosition = body.localPosition; drone.bodyScale = body.localScale; drone.bodyRotation = body.localRotation;
        drone.headPosition = head.localPosition; drone.headScale = head.localScale;
        drone.headRest = head.localRotation;

        Gun form = entry.weapon;
        if ((!entry.unarmed || entry.mine) && (form == null || form.prefab == null))
            form = entry.mine && startingGun != null && startingGun.prefab != null ? startingGun : FormFor(entry.titles[0]);
        if ((!entry.unarmed || entry.mine) && form != null)
        {
            Transform holder = new GameObject("Weapon").transform;
            // Your own drone aims its gun at the cursor, like the main menu's (see AimMyGun)
            if (entry.mine) myGun = holder;
            holder.SetParent(drone.root, false);
            holder.localPosition = highlightStage ? new Vector3(-.031f, RootToGun, 0f)
                : new Vector3(-.20f, RootToGun - .10f, 0f); // out past the head, so a turned drone's gun doesn't cross its face or cap
            drone.weapon = holder;
            drone.gunPosition = holder.localPosition;
            drone.weaponRest = holder.localRotation;
            drone.form = form;
            GameObject gun = Instantiate(form.prefab, holder, false);
            gun.name = form.prefab.name;
            GunModel.Build(gun, form);
            foreach (Sway sway in gun.GetComponentsInChildren<Sway>(true)) sway.enabled = false;
            foreach (Collider c in gun.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (LineRenderer line in gun.GetComponentsInChildren<LineRenderer>(true))
            {
                if (drone.muzzle == null) drone.muzzle = line;
                line.enabled = false;
            }
            drone.hands = DroneHands.AttachToDisplay(drone.root, gun, entry.color);
            GunSatellites satellites = GunSatellites.AttachToDisplay(drone.root, gun, form, entry.color);
            if (satellites != null)
            {
                satellites.DisplayFinish = entry.gunFinish;
                satellites.demoShots = false;
            }
            drone.satellites = satellites;
            if (entry.mine)
            {
                drone.sounds = drone.root.gameObject.AddComponent<PlayerSounds>();
                // Small, stage-owned pool: never share live gameplay effects or leave a tracer behind.
                for (int i = 0; i < stageBeams.Length; i++)
                {
                    var beam = new GameObject("Stage tracer",typeof(LineRenderer),typeof(BeamFade));
                    beam.transform.SetParent(transform,false);
                    stageBeams[i] = beam.GetComponent<BeamFade>();
                    stageBeams[i].enabled = false;
                    stageBeams[i].Line.enabled = false;
                }
            }
        }

        BuildAwardProp(drone, entry);
        drone.top = MeasureTop(drone.root);
        drone.root.gameObject.SetActive(false);
        return drone;
    }

    private void BuildAwardProp(Drone drone, Entry entry)
    {
        // A single small display prop per drone. These are stage-only, never live pickups.
        if (entry.titles.Contains("DEMOLITION EXPERT") || entry.titles.Contains("STICKY FINGERS"))
        {
            drone.grenade = PlasmaGrenade.CreateReplay(drone.root.position, Color.Lerp(entry.color,Color.white,.25f));
            drone.prop = drone.grenade.transform;
            drone.prop.SetParent(drone.root,false);
            drone.prop.localPosition = new Vector3(.60f,.45f,-.12f);
            drone.prop.localScale = Vector3.one * .65f;
        }
        // Cap-related awards already have their own card icons and the drone's equipped hat.
        // Do not attach a second wearable hat as a floating prop.

    }

    private static Color AwardTint(string title)
    {
        switch (title)
        {
            case "CAPSHOT KING": case "SHARPSHOOTER": case "ROYAL REIGN": case "CROWN KEEPER":
            case "MOST VALUABLE DRONE": case "UNTOUCHABLE": case "COMEBACK KID": return UITheme.Reward;
            case "WINGMAN": case "LIFELINE": case "CAP GUARDIAN": case "CAP RESCUER": case "PATHFINDER":
            case "ENGINEER": case "LAST LINE": return UITheme.Success;
            case "DEMOLITION EXPERT": case "STICKY FINGERS": case "CHAIN REACTION": case "HEAVY HITTER":
            case "SHUTDOWN": case "CLOSE QUARTERS": return UITheme.Opponent;
            case "PUNCHING BAG": return UITheme.MutedText;
            default: return UITheme.AccentText;
        }
    }

    private static Sprite AwardIcon(string title)
    {
        switch (title)
        {
            case "CAPSHOT KING": case "SHARPSHOOTER": return UITheme.SparkleTrio != null ? UITheme.SparkleTrio : UITheme.Sparkle;
            case "CAP COLLECTOR": case "CAP GUARDIAN": case "CAP RESCUER": return UITheme.ObjectiveCapIcon;
            case "ROYAL REIGN": case "CROWN KEEPER": return UITheme.AwardSymbol(4);
            case "CAP THIEF": return UITheme.SnatchIcon;
            case "CLOSE QUARTERS": return UITheme.ShoveIcon;
            case "MASTERMIND": case "CONQUEROR": case "ZONE WARDEN": case "PATHFINDER": return UITheme.ObjectiveBaseIcon;
            case "WINGMAN": case "LAST LINE": case "UNTOUCHABLE": return UITheme.ShieldIcon;
            case "LIFELINE": return UITheme.AwardSymbol(2);
            case "ENGINEER": case "BIG SPENDER": return UITheme.UpgradeIcon;
            case "DEADEYE": case "LONGSHOT": return UITheme.AwardSymbol(0);
            case "DEMOLITION EXPERT": case "STICKY FINGERS": return UITheme.AwardSymbol(1);
            case "CHAIN REACTION": case "ON A ROLL": case "SHUTDOWN": case "FIRST BLOOD": return UITheme.AwardSymbol(3);
            case "MOST VALUABLE DRONE": case "COMEBACK KID": case "ARSENAL MASTER": case "HEAVY HITTER": return UITheme.AwardSymbol(5);
            default: return UITheme.Sparkle;
        }
    }

    private static Transform Primitive(PrimitiveType type, string name, Transform parent)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        // Only for show: nothing to bump into
        DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    // A dark, slightly shiny floor for the drones to hover over
    private void Floor(float y)
    {
        Transform floor = Primitive(PrimitiveType.Cylinder, "Floor", transform);
        stageFloor = floor;
        floor.position = new Vector3(transform.position.x, y - 0.01f, transform.position.z + 1f);
        // Out to the backdrop at the back, and past the edges of the shot at the sides
        floor.localScale = new Vector3(40f, 0.01f, 12f);
        Renderer r = floor.GetComponent<Renderer>();
        // The drone's shell material, which builds always include (a primitive's default material
        // can be left out of a build, and then draws pink)
        r.sharedMaterial = DroneBody.ShellMaterial;
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        block.SetColor("_BaseColor", new Color(0.075f, 0.11f, 0.16f));
        block.SetColor("_Color", new Color(0.075f, 0.11f, 0.16f));
        r.SetPropertyBlock(block);
    }

    // A glowing ring on the floor under each drone, in its colour, with a little light of the same
    private Transform Pedestal(Vector3 feet, Color color)
    {
        Transform ring = Primitive(PrimitiveType.Cylinder, "Ring", transform);
        ring.position = feet + Vector3.up * 0.005f;
        ring.localScale = new Vector3(1.15f, 0.004f, 1.15f);
        Renderer r = ring.GetComponent<Renderer>();
        r.sharedMaterial = DroneBody.GlowMaterial;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", color * 1.6f);
        r.SetPropertyBlock(block);

        Light glow = NewLight("Glow", LightType.Point, color, 1.6f);
        glow.transform.position = feet + new Vector3(0f, 0.35f, -0.5f);
        glow.range = 2.5f;
        glow.transform.SetParent(ring,true);
        return ring;
    }

    // A physical podium standing on the floor at stand, height tall: a dark drum with a lit stage top,
    // a glowing band round its top edge and a fainter one at its foot, in the winner's colour, and a
    // little light of the same over it. Built one unit wide; SizePodiums scales it to the room it has.
    private Transform Podium(Vector3 stand, float height, Color color)
    {
        Transform root = new GameObject("Podium").transform;
        root.SetParent(transform, false);
        root.position = stand;
        Color body = new Color(0.12f, 0.16f, 0.22f);
        Transform drum = Primitive(PrimitiveType.Cylinder, "Drum", root);
        drum.localPosition = new Vector3(0f, height * 0.5f, 0f);
        drum.localScale = new Vector3(1f, height * 0.5f, 1f);
        Paint(drum, DroneBody.ShellMaterial, body, Color.black);
        Transform top = Primitive(PrimitiveType.Cylinder, "Top", root);
        top.localPosition = new Vector3(0f, height + 0.004f, 0f);
        top.localScale = new Vector3(0.9f, 0.004f, 0.9f);
        Paint(top, DroneBody.ShellMaterial, Color.Lerp(body, color, 0.22f), Color.black);
        Transform band = Primitive(PrimitiveType.Cylinder, "Top Light", root);
        band.localPosition = new Vector3(0f, height - 0.025f, 0f);
        band.localScale = new Vector3(1.03f, 0.016f, 1.03f);
        Paint(band, DroneBody.GlowMaterial, color, color * 1.5f);
        Transform foot = Primitive(PrimitiveType.Cylinder, "Foot Light", root);
        foot.localPosition = new Vector3(0f, 0.03f, 0f);
        foot.localScale = new Vector3(1.05f, 0.012f, 1.05f);
        Paint(foot, DroneBody.GlowMaterial, Color.Lerp(body, color, 0.6f), color * 0.5f);

        Light glow = NewLight("Glow", LightType.Point, color, 1f);
        glow.transform.SetParent(root, false);
        glow.transform.localPosition = new Vector3(0f, height + 0.35f, -0.4f);
        glow.range = 2.5f;
        return root;
    }

    // A soft column of light in the winner's colour rising behind their podium, standing well back so
    // it glows round the drone without washing over it
    private Transform BackGlow(Vector3 stand, Color color)
    {
        color.a = 0.28f;
        BeaconPillar pillar = BeaconPillar.Create(transform, Vector3.zero, 3.4f, 0.26f, color, 0.5f);
        pillar.transform.position = stand + Vector3.forward * 1.5f;
        return pillar.transform;
    }

    // Fit one diameter to the entire row. The outer lights are wider than the drum
    // and perspective brings the near rim closer to the edge than the card beneath.
    private void SizePodiums()
    {
        screen.GetWorldCorners(stageCorners);
        float inset = (stageCorners[2].x - stageCorners[0].x) * .025f;
        Plane Edge(float x, float sign)
        {
            Ray ray = cam.ScreenPointToRay(new Vector3(x, cam.pixelRect.center.y, 0f));
            return new Plane(Vector3.Cross(cam.transform.up, ray.direction).normalized * sign, ray.origin);
        }
        Plane left = Edge(stageCorners[0].x + inset, 1f);
        Plane right = Edge(stageCorners[2].x - inset, -1f);
        float diameter = PodiumWidth * 1.05f;
        for (int i = 0; i < drones.Count; i++)
        {
            Vector3 basePoint = drones[i].pedestal.position;
            Vector3 top = basePoint + Vector3.up * drones[i].podiumHeight;
            float room = Mathf.Min(left.GetDistanceToPoint(basePoint), right.GetDistanceToPoint(basePoint));
            room = Mathf.Min(room, Mathf.Min(left.GetDistanceToPoint(top), right.GetDistanceToPoint(top)));
            diameter = Mathf.Min(diameter, 2f * room);
            for (int j = 0; j < i; j++)
                diameter = Mathf.Min(diameter, Mathf.Abs(drones[j].home.x - drones[i].home.x) * .82f);
        }
        float width = Mathf.Max(.01f, diameter / 1.05f);
        foreach (Drone drone in drones) drone.pedestal.localScale = new Vector3(width, 1f, width);
    }

    // How high a drone stands from its feet to the top of its tallest hat, at scale 1 (metres): the
    // fallback when a drone can't be measured
    private const float DroneTop = 2.9f;

    // Feet to the top of this drone's own body, hat and gun at scale 1, so a short hat doesn't leave
    // it smaller than it need be
    private static float MeasureTop(Transform root)
    {
        float highest = float.NegativeInfinity;
        DroneBody shell = root.GetComponentInChildren<DroneBody>();
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer
                || (shell != null && shell.IsJetEffect(r))) continue;
            highest = Mathf.Max(highest, r.bounds.max.y);
        }
        if (float.IsInfinity(highest)) return DroneTop;
        return Mathf.Clamp(highest - root.position.y + FeetToRoot, 1.6f, DroneTop);
    }

    // Use the same standing framing for every winner, including the interactive local drone.
    // The jump is presentation-only: fit its travel to the remaining viewport height, not the model
    // to a hypothetical jump. This keeps the camera, neighbouring drones and their cards stationary.
    private void FrameAwardDrone(Drone drone, Vector3 feet, int index, int count)
    {
        float wanted = count == 1 ? 1.12f : count == 3 ? (index == 0 ? 1.04f : .9f) : count >= 4 ? .9f : 1f;
        float room = CeilingY(feet) - feet.y - HoverHeight - .1f;
        drone.scale = Mathf.Clamp(room / drone.top, .42f, wanted);
        drone.home = feet + Vector3.up * (FeetToRoot * drone.scale + HoverHeight);
        float side = feet.x - transform.position.x;
        // +z is the way a drone faces, and the camera looks along +z.
        // Only a slight turn, so a gun doesn't point into a neighbour's space
        drone.yaw = 180f + Mathf.Clamp(side * 7f, -18f, 18f) + (Mathf.Abs(side) < .3f ? 12f : 0f);

        drone.jumpTravel = 1f;
        if (drone != myDrone) return;
        // Allow a brief rise into the title's space, but keep the hat inside the actual viewport.
        // Account for the measured top at standing scale and a little perspective/bob margin.
        float standingTop = feet.y + HoverHeight + drone.top * drone.scale;
        float visibleTop = HeightOnStage(feet, cam.pixelRect.yMax - cam.pixelRect.height * .025f);
        float travel = Mathf.Max(0f, visibleTop - standingTop - .12f);
        float apex = JumpSpeed * JumpSpeed / (2f * JumpGravity);
        drone.jumpTravel = Mathf.Clamp01(travel / apex);
    }

    // Height on the plane the drones stand in at the supplied screen-space y.
    private float HeightOnStage(Vector3 feet, float screenY)
    {
        Vector3 point = cam.WorldToScreenPoint(feet);
        Ray ray = cam.ScreenPointToRay(new Vector3(point.x, screenY, 0f));
        Plane plane = new Plane(Vector3.back, transform.position);
        return plane.Raycast(ray, out float distance) ? ray.GetPoint(distance).y : feet.y + 10f;
    }

    private float CeilingY(Vector3 feet)
    {
        if (titleGroup == null) return feet.y + 10f;
        Vector3[] corners = new Vector3[4];
        ((RectTransform)titleGroup.transform).GetWorldCorners(corners);
        return HeightOnStage(feet, corners[0].y - Screen.height * .02f);
    }

    // Where a drone's podium stands, just over this card: the card's top middle on screen, on the
    // plane the drones stand in
    private Vector3 FeetOver(RectTransform card)
    {
        Vector3[] corners = new Vector3[4];
        card.GetWorldCorners(corners);
        // An overlay canvas: world corners are in screen pixels
        Vector2 topMiddle = (corners[1] + corners[2]) / 2f;
        Vector3 screenPoint = new Vector3(topMiddle.x, topMiddle.y + Screen.height * 0.015f, 0f);
        Ray ray = cam.ScreenPointToRay(screenPoint);
        Plane plane = new Plane(Vector3.back, transform.position);
        return plane.Raycast(ray, out float distance) ? ray.GetPoint(distance) : transform.position;
    }

    #endregion

    #region UI

    private void BuildUi(List<Entry> entries, Transform canvas)
    {
        screen = UITheme.NewSafeArea(canvas, "Awards Screen");
        localAwards = entries.Exists(entry => entry.mine);

        // A compact title band, leaving the stage open beneath it.
        RectTransform title = new GameObject("Title", typeof(RectTransform)).GetComponent<RectTransform>();
        title.SetParent(screen, false);
        title.pivot = new Vector2(0.5f, 1f);
        title.anchorMin = title.anchorMax = new Vector2(.5f, 1f);
        title.anchoredPosition = new Vector2(0f, -12f);
        titleGroup = title.gameObject.AddComponent<CanvasGroup>();
        titleGroup.alpha = 0f;

        Image titlePlate = UITheme.NewImage("Title Plate", title, UITheme.Panel, UITheme.PanelRadius);
        UITheme.Stretch(titlePlate.rectTransform);
        Text kicker = UITheme.NewText("Kicker", title, 15, UITheme.MutedText, TextAnchor.MiddleCenter);
        UITheme.SetFont(kicker, UITheme.FontRole.Data);
        UITheme.Row(kicker.rectTransform, 5f, 22f);
        int total = 0;
        foreach (Entry entry in entries) total += entry.titles.Count;
        kicker.text = (total == 1 ? "1 AWARD" : $"{total} AWARDS") + "  /  " +
            (entries.Count == 1 ? "1 PLAYER" : $"{entries.Count} PLAYERS");
        Text heading = UITheme.NewText("Heading", title, 48, UITheme.TextColor, TextAnchor.MiddleCenter);
        UITheme.SetFont(heading, UITheme.FontRole.Display);
        UITheme.Row(heading.rectTransform, 27f, 58f);
        heading.resizeTextForBestFit = true;
        heading.resizeTextMinSize = 28;
        heading.resizeTextMaxSize = 48;
        heading.horizontalOverflow = HorizontalWrapMode.Wrap;
        heading.text = "MATCH AWARDS";
        UITheme.AddShadow(heading, 0.8f);
        for (int side = -1; side <= 1; side += 2)
        {
            Image line = UITheme.NewImage("Title Accent", title, UITheme.Accent, 1f);
            UITheme.Row(line.rectTransform, 55f, 2f, side < 0 ? .04f : .88f, side < 0 ? .12f : .96f);
        }

        int extras = 0;
        foreach (Entry entry in entries) extras = Mathf.Max(extras, entry.titles.Count - 1);
        for (int i = 0; i < entries.Count; i++)
        {
            Entry entry = entries[i];
            Image card = UITheme.NewImage("Award", screen, UITheme.Panel, UITheme.PanelRadius);
            card.color = entry.mine ? new Color(0.03f, 0.2f, 0.34f, 0.94f) : UITheme.Panel;
            RectTransform rect = card.rectTransform;
            rect.pivot = new Vector2(0.5f, 1f);
            rect.sizeDelta = new Vector2(CardWidth, CardNameHeight + CardAwardHeight + extras * CardExtraHeight + CardPadding);
            if (entry.mine)
            {
                Image outline = UITheme.NewImage("Local Outline", rect, UITheme.Accent, 0f);
                outline.sprite = UITheme.Outline;
                outline.type = Image.Type.Sliced;
                UITheme.Stretch(outline.rectTransform);
            }
            Image accent = UITheme.NewImage("Accent", rect, entry.mine ? UITheme.Accent : entry.color, 0f);
            UITheme.Row(accent.rectTransform, 0f, 3f);

            Text name = UITheme.NewText("Name", rect, 34, Color.white, TextAnchor.MiddleCenter);
            UITheme.SetFont(name, UITheme.FontRole.Display);
            UITheme.Row(name.rectTransform, 6f, 48f, .035f, entry.mine ? .79f : .965f);
            name.text = entry.name;
            name.supportRichText = false;
            if (entry.mine)
            {
                Image badge = UITheme.NewImage("Local player", rect, UITheme.Accent, 6f);
                UITheme.Place(badge.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, -17f), new Vector2(58f, 26f));
                Text you = UITheme.NewText("You", badge.transform, 16, UITheme.AccentInk, TextAnchor.MiddleCenter);
                UITheme.Stretch(you.rectTransform);
                you.text = "YOU";
            }
            name.horizontalOverflow = HorizontalWrapMode.Wrap;
            name.verticalOverflow = VerticalWrapMode.Truncate;
            name.resizeTextForBestFit = true;
            name.resizeTextMinSize = 18;
            name.resizeTextMaxSize = 36;

            // The first award is the headline row: icon, title and reason. Further awards follow as
            // compact lines (small icon, title, reason on the right), so a player with several
            // doesn't tower over the others.
            for (int a = 0; a < entry.titles.Count; a++)
            {
                bool main = a == 0;
                float top = main ? CardNameHeight : CardNameHeight + CardAwardHeight + (a - 1) * CardExtraHeight;
                float height = (main ? CardAwardHeight : CardExtraHeight) - 5f;
                string label = entry.titles[a];
                Color tint = AwardTint(label);
                Image row = UITheme.NewImage("Award Row", rect, main ? UITheme.Surface : new Color(UITheme.Surface.r, UITheme.Surface.g, UITheme.Surface.b, 0.5f), UITheme.ControlRadius);
                UITheme.Place(row.rectTransform, new Vector2(0f, 1f), new Vector2(8f, -top), new Vector2(CardWidth - 16f, height));
                float textLeft = main ? 62f : 36f;
                Text awardTitle = UITheme.NewText("Title", row.transform, main ? 24 : 17, tint, TextAnchor.MiddleLeft);
                UITheme.SetFont(awardTitle, UITheme.FontRole.Display);
                if (main) UITheme.Row(awardTitle.rectTransform, 4f, 28f);
                else UITheme.Row(awardTitle.rectTransform, 2f, height - 4f, 0f, 0.5f);
                awardTitle.rectTransform.offsetMin = new Vector2(textLeft, awardTitle.rectTransform.offsetMin.y);
                awardTitle.rectTransform.offsetMax = new Vector2(main ? -8f : -4f, awardTitle.rectTransform.offsetMax.y);
                awardTitle.resizeTextForBestFit = true;
                awardTitle.resizeTextMinSize = main ? 14 : 11;
                awardTitle.resizeTextMaxSize = main ? 24 : 17;
                awardTitle.horizontalOverflow = HorizontalWrapMode.Wrap;
                awardTitle.verticalOverflow = VerticalWrapMode.Truncate;
                awardTitle.text = label;
                Image accentMark = UITheme.NewImage("Category Stripe", row.transform, tint, 1f);
                UITheme.Place(accentMark.rectTransform, new Vector2(0f,.5f), new Vector2(0f,0f), new Vector2(3f, height - 8f));
                Sprite icon = AwardIcon(label);
                if (icon != null)
                {
                    Image star = UITheme.NewImage("Award Icon", row.transform, tint, 0f);
                    if (main)
                    {
                        Image iconPlate = UITheme.NewImage("Icon Plate", row.transform, new Color(tint.r,tint.g,tint.b,.12f), 7f);
                        UITheme.Place(iconPlate.rectTransform, new Vector2(0f,.5f), new Vector2(8f,0f), new Vector2(46f,46f));
                        star.transform.SetAsLastSibling();
                    }
                    star.sprite = icon;
                    star.preserveAspect = true;
                    UITheme.Place(star.rectTransform, new Vector2(0f, 0.5f), new Vector2(main ? 13f : 11f, 0f), Vector2.one * (main ? 36f : 18f));
                }
                Text detail = UITheme.NewText("Detail", row.transform, main ? 18 : 14, main ? UITheme.TextColor : UITheme.MutedText,
                    main ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);
                UITheme.SetFont(detail, UITheme.FontRole.Body);
                if (main) UITheme.Row(detail.rectTransform, 33f, 24f);
                else UITheme.Row(detail.rectTransform, 2f, height - 4f, 0.5f, 1f);
                detail.rectTransform.offsetMin = new Vector2(main ? textLeft : 4f, detail.rectTransform.offsetMin.y);
                detail.rectTransform.offsetMax = new Vector2(-8f, detail.rectTransform.offsetMax.y);
                detail.resizeTextForBestFit = true;
                detail.resizeTextMinSize = main ? 12 : 10;
                detail.resizeTextMaxSize = main ? 18 : 14;
                detail.horizontalOverflow = HorizontalWrapMode.Wrap;
                detail.verticalOverflow = VerticalWrapMode.Truncate;
                detail.text = entry.details[a];
            }

            CanvasGroup group = card.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            cards.Add(group);
            cardRects.Add(rect);
        }
        ReflowCards();
    }

    private static IEnumerator Fade(CanvasGroup group, float duration)
    {
        for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / duration)
        {
            if (group == null) yield break;
            group.alpha = Mathf.SmoothStep(0f, 1f, t);
            yield return null;
        }
        if (group != null) group.alpha = 1f;
    }

    #endregion

    // Hovering and bobbing, turning a little back and forth; a new one pops in with a bounce
    private void Update()
    {
        if (highlightDrone != null) return;
        if (stageWidth != Screen.width || stageHeight != Screen.height || stageSize != screen.rect.size ||
            stageOrigin != (Vector2)screen.position)
        {
            stageWidth = Screen.width; stageHeight = Screen.height;
            ReflowCards();
            Canvas.ForceUpdateCanvases();
            // Measured from where the camera ends up, not where its entrance has got to
            cam.transform.localPosition = camHome;
            cam.transform.localRotation = camHomeRotation;
            for (int i = 0; i < drones.Count; i++)
            {
                Drone d = drones[i];
                Vector3 stand = FeetOver(cardRects[i]);
                Vector3 feet = stand + Vector3.up * d.podiumHeight;
                FrameAwardDrone(d, feet, i, drones.Count);
                d.pedestal.position = stand;
                if (i == 0 && stageFloor != null)
                {
                    stageFloor.position = new Vector3(stageFloor.position.x, stand.y - .01f, stageFloor.position.z);
                    confettiBottom = stand.y - transform.position.y - .2f;
                    confettiTop = stand.y - transform.position.y + 5.5f;
                }
                d.backGlow.position = stand + Vector3.forward * 1.5f;
                d.spot.position = feet + d.spotOffset;
            }
            SizePodiums();
        }
        Entrance();
        float time = Time.unscaledTime;
        if (SendEmote != null && myDrone != null)
            EmoteWheel.Listen(screen, SendEmote, !Skip && myDrone.shownAt >= 0f && time - myDrone.shownAt >= PopTime && !MenuDialog.IsOpen && !GameInput.Blocked);
        if (!GameSettings.ReducedMotion) FallConfetti(Time.unscaledDeltaTime, time);
        foreach (Drone drone in drones)
        {
            if (drone.shownAt < 0f) continue;
            float age = time - drone.shownAt;
            float pop = !GameSettings.ReducedMotion && age < PopTime ? BackOut(age / PopTime) : 1f;
            drone.root.localScale = Vector3.one * (drone.scale * Mathf.Max(0.001f, pop));
            float bob = Mathf.Sin((time + drone.phase) * 2.1f) * 0.05f;
            // Drops in from a little above
            float drop = age < PopTime ? (1f - age / PopTime) * 0.4f : 0f;
            float jump = 0f;
            if (drone == myDrone && age >= PopTime)
            {
                jump = MoveMine(Time.unscaledDeltaTime);
                bob *= 1f - Mathf.Clamp01(myHeight * 4f);
            }
            drone.root.position = drone.home + Vector3.up * (bob + drop + jump);
            float turn = Mathf.Sin((time + drone.phase) * 0.7f) * 8f;
            float bank = Mathf.Sin((time + drone.phase) * 1.3f) * 2f;
            if (drone.winner && drone != myDrone && !GameSettings.ReducedMotion)
            {
                float celebration = Mathf.Clamp01((age - PopTime) / 0.95f);
                float flourish = Mathf.Sin(celebration * Mathf.PI);
                drone.root.position += Vector3.up * (0.22f * flourish);
                float side = Mathf.Sin(drone.phase + 0.7f) >= 0f ? 1f : -1f;
                turn += side * 22f * flourish;
                bank -= side * 7f * flourish;
            }
            else if (drone != myDrone && !GameSettings.ReducedMotion)
            {
                // Each award has its own little celebration: a proud nod (below), a full spin or a double hop
                float celebration = Mathf.Clamp01((age - PopTime) / 1.1f);
                int style = AwardStyle(drone.award);
                if (style == 1) turn += 360f * Mathf.SmoothStep(0f, 1f, celebration);
                else if (style == 2) drone.root.position += Vector3.up * (0.16f * Mathf.Abs(Mathf.Sin(celebration * Mathf.PI * 2f)));
            }
            if (GameSettings.ReducedMotion) { bob = drop = turn = bank = 0f; drone.root.position = drone.home + Vector3.up * jump; }
            float awardFlourish = GameSettings.ReducedMotion ? 0f : Mathf.Sin(Mathf.Clamp01((age-PopTime)/1.15f)*Mathf.PI);
            if (drone.weapon != null && drone != myDrone)
                drone.weapon.localRotation = drone.weaponRest * Quaternion.Euler(5f - 8f * awardFlourish, 0f, 7f * awardFlourish);
            if (drone.head != null && drone != myDrone)
                drone.head.localRotation = drone.headRest * Quaternion.Euler(-7f*awardFlourish,0f,0f);
            turn += LookRound(drone, time, age >= PopTime);
            if (drone.prop != null)
            {
                drone.prop.localPosition = new Vector3(.62f,.40f+.24f*awardFlourish,-.15f);
                drone.prop.localRotation = Quaternion.Euler(0f,GameSettings.ReducedMotion ? 20f : age*65f,10f*awardFlourish);
                if (drone.grenade != null)
                    drone.grenade.SampleReplay(drone.prop.position,Vector3.zero,3f,0f,-1f,1f);
            }
            drone.root.rotation = Quaternion.Euler(0f, drone.yaw + turn, bank);
            if (drone.hands != null) PlayGestures(drone, time);
        }
        company.Tick(time);
    }

    // Opens with the player's favourite, then whatever they pick. In between, one of the drone's own every few
    // seconds, different each time, in an order of its award's own.
    private void PlayGestures(Drone drone, float time)
    {
        float landed = drone.shownAt + PopTime;
        if (time >= landed)
        {
            if (drone.nextGesture < 0f)
            {
                bool person = SendEmote != null && drone.actor >= 0 && !Manager.IsBotActor(drone.actor);
                // A person's favourite is on its way: don't start something else just before it
                drone.nextGesture = landed + (person ? 1.2f : 0f);
                if (person && drone == myDrone) SendEmote(GameSettings.Emote);
            }
            if (Emotes != null && Emotes.TryGetValue(drone.actor, out Emote emote) && emote.at != drone.emoteAt)
            {
                drone.emoteAt = emote.at;
                if (time - emote.at < 8f) StartGesture(drone, emote.gesture, emote.seed, time, true);
            }
            else if (company.TakeReply(drones.IndexOf(drone), time, out HandVariants.Gesture answer, out int answerSeed))
            {
                if (!drone.thumbDone) StartGesture(drone, (int)answer, answerSeed, time, false);
            }
            else if (!drone.thumbDone && time >= drone.nextGesture)
            {
                int order = AwardSum(drone.award) + drones.IndexOf(drone) * 31;
                StartGesture(drone, (int)HandVariants.GestureAt(order, drone.gestureTurn), order + drone.gestureTurn, time, drone.gestureTurn > 0);
                drone.gestureTurn++;
            }
        }
        float p = drone.gestureAt < 0f ? 1f : (time - drone.gestureAt) / HandMoves.CelebrateTime;
        drone.hands.Gesture = (HandVariants.Gesture)drone.gesture;
        drone.hands.GestureSeed = drone.gestureSeed;
        drone.hands.GestureHead = drone.head;
        drone.hands.CelebrateProgress = !GameSettings.ReducedMotion && p < 1f ? p : -1f;
    }

    // The others turn to whoever plays something (DroneCompany); your own head keeps to your aim. Returns how far the body turns.
    private float LookRound(Drone drone, float time, bool landed)
    {
        int index = drones.IndexOf(drone);
        if (drone.head == null || index >= MatchAwards.MaxShowcasedPlayers) return 0f;
        company.Stand(index, drone.head, drone.shell, drone.home.x, !landed || (drone.gestureAt >= 0f && time - drone.gestureAt < HandMoves.CelebrateTime));
        if (drone == myDrone) return 0f;
        Quaternion nod = drone.head.localRotation;
        drone.head.localRotation = company.Turn(index, nod, GameSettings.ReducedMotion || !landed, time, Time.unscaledDeltaTime);
        return company.BodyYaw(index);
    }

    private void StartGesture(Drone drone, int gesture, int seed, float time, bool answered)
    {
        company.Played(drones.IndexOf(drone), (HandVariants.Gesture)gesture, seed, answered, time);
        drone.gesture = gesture;
        drone.gestureSeed = seed;
        drone.gestureAt = time;
        drone.nextGesture = time + 6.5f + Mathf.Repeat(drone.phase, 2f);
    }

    // The camera eases in from a little further back and higher up as the screen opens
    private void Entrance()
    {
        float t = entranceStart < 0f || GameSettings.ReducedMotion ? 1f : Mathf.Clamp01((Time.unscaledTime - entranceStart) / EntranceTime);
        float ease = 1f - Mathf.Pow(1f - t, 3f);
        cam.transform.localPosition = camHome + EntranceOffset * (1f - ease);
        cam.transform.localRotation = camHomeRotation * Quaternion.Euler(2.5f * (1f - ease), 0f, 0f);
    }

    private void ReflowCards()
    {
        int count = cardRects.Count;
        if (count == 0) return;
        stageSize = screen.rect.size;
        stageOrigin = screen.position;
        RectTransform title = (RectTransform)titleGroup.transform;
        title.sizeDelta = new Vector2(Mathf.Clamp(stageSize.x - 32f, 1f, 640f), 96f);
        title.localScale = Vector3.one * Mathf.Clamp(Mathf.Min(stageSize.y / 800f, title.sizeDelta.x / 560f), .55f, 1f);
        // Spend less width on internal gaps in a full lineup so the outer cards
        // can move inward without shrinking their text.
        float gap = count >= 4 ? 72f : CardGap;
        float width = count * CardWidth + (count - 1) * gap;
        float tallest = 0f;
        foreach (RectTransform card in cardRects) tallest = Mathf.Max(tallest,card.sizeDelta.y);
        float gutter = Mathf.Max(20f, stageSize.x * .055f);
        float widthScale = Mathf.Clamp01((stageSize.x - 2f * gutter) / Mathf.Max(1f, width));
        // Reserve the shared skip action even when the local player has no podium.
        float footer = FooterSpace + (localAwards && StackControls(stageSize.x) ? 56f : 0f);
        float height = Mathf.Max(1f, stageSize.y);
        float cardTop = Mathf.Clamp((footer + tallest * widthScale) / height, CardTop, .50f);
        float scale = Mathf.Max(.01f, Mathf.Min(widthScale, (height * cardTop - footer) / Mathf.Max(1f, tallest)));
        for (int i = 0; i < count; i++)
        {
            RectTransform card = cardRects[i];
            int column = count == 3 && i < 2 ? 1-i : count == 4 ? (i == 0 ? 1 : i == 1 ? 2 : i == 2 ? 0 : 3) : i;
            card.anchorMin = card.anchorMax = new Vector2(.5f,cardTop);
            card.localScale = Vector3.one*scale;
            card.anchoredPosition = new Vector2((-width*.5f+CardWidth*.5f+column*(CardWidth+gap))*scale,0f);
        }
    }

    // Your own drone's jump and crouch this frame; returns how far it's moved up (down when crouched)
    private float MoveMine(float dt)
    {
        bool ready = !GameInput.Blocked && !EmoteWheel.IsOpen;
        bool jump = ready && (touchJump || GameInput.Pressed(GameInput.Jump));
        bool crouch = ready && (touchCrouch || GameInput.Pressed(GameInput.Crouch));
        touchJump = touchCrouch = false;
        if (jump || crouch) myDrone.thumbDone = true;
        if (jump && myHeight <= 0f && myRise <= 0f)
        {
            myRise = JumpSpeed;myJumpAge=0f;
            myCrouched = false;
        }
        if (crouch && myHeight <= 0f && myRise <= 0f) myCrouched = !myCrouched;

        if(myJumpAge>=0f)
        {
            myJumpAge+=dt;
            myHeight=LobbyShowcaseRules.JumpHeight(myJumpAge);
            myRise=LobbyShowcaseRules.JumpVelocity(myJumpAge);
            if(myJumpAge>=LobbyShowcaseRules.JumpDuration) myJumpAge=-1f;
        }
        float slide = 0f;
        Player.AdvanceStance(ref myCrouch, ref slide, myCrouched, false, dt);
        float blend = Mathf.SmoothStep(0f,1f,myCrouch);
        if (lowBody != null && lowHead != null)
        {
            Player.ApplyShellPose(myDrone.body,myDrone.head,myDrone.bodyRotation,myDrone.bodyPosition,myDrone.bodyScale,
                myDrone.headPosition,myDrone.headScale,lowBody,lowHead.localPosition,blend,0f);
            if (myGun != null) myGun.localPosition = myDrone.gunPosition + Vector3.down * (.25f * blend);
        }
        if (myDrone.shell != null)
            myDrone.shell.SetThrust(DroneBody.LiftThrust(myRise * 2f, myHeight <= 0f), 0f, detail: true);
        return myHeight * myDrone.jumpTravel - CrouchDrop * blend;
    }

    // After Update has turned the drones: your own drone's gun points where the cursor is (a point
    // on a plane a little in front of the gun, towards the camera), like the main menu's. With a
    // controller, the right stick swings it about instead. Neither: it rests pointing ahead.
    private void LateUpdate()
    {
        for (int i = 0; i < stageBeams.Length; i++)
        {
            BeamFade beam = stageBeams[i];
            if (beam != null && beam.Line.enabled && beam.SampleAge(Time.unscaledTime-beamStarted[i])) beam.Line.enabled = false;
        }
        if (stageControls != null)
        {
            LayoutStageControls();
            bool visible = Interactive && !GameInput.Blocked;
            stageControls.gameObject.SetActive(visible);
            bool touch = TouchControls.UsingTouch;
            touchStageControls.gameObject.SetActive(touch);
            desktopStageControls.gameObject.SetActive(!touch);
            if (!visible || !touch) ResetTouch();
        }
        if (myGun == null || cam == null || !myGun.gameObject.activeInHierarchy) return;
        if (!myGunRestSet)
        {
            myGunRest = myGun.localRotation;
            myGunRestSet = true;
        }
        if (GameInput.Blocked || EmoteWheel.IsOpen) { ResetTouch(); return; }
        Quaternion rest = myGun.parent.rotation * myGunRest;
        Quaternion target = rest;

        UnityEngine.InputSystem.Gamepad pad = UnityEngine.InputSystem.Gamepad.current;
        Vector2 stick = pad != null ? pad.rightStick.ReadValue() : Vector2.zero;
        UnityEngine.InputSystem.Mouse mouse = UnityEngine.InputSystem.Mouse.current;
        if (TouchControls.UsingTouch)
        {
            target = rest * Quaternion.Euler(touchPitch,touchYaw,0f);
        }
        else if (stick.sqrMagnitude > 0.04f)
        {
            target = rest * Quaternion.Euler(-stick.y * 35f, stick.x * 45f, 0f);
        }
        else if (mouse != null && !MenuNavigation.UsingGamepad)
        {
            Ray ray=cam.ScreenPointToRay(mouse.position.ReadValue());
            target=rest*MenuRules.PreviewAimRotation(MenuRules.PreviewAim(ray,cam.transform.position,cam.transform.forward,myGun.position,rest));
        }
        if (!GameInput.Blocked && (TouchControls.UsingTouch ? touchFire || touchFireHeld : GameInput.Pressed(GameInput.Fire) || GameInput.Held(GameInput.Fire)) && Time.unscaledTime >= nextStageShot && myDrone.form != null)
        {
            nextStageShot = Time.unscaledTime + LobbyShowcaseRules.ShotInterval(myDrone.form.fireRate);
            myDrone.thumbDone = true;
            myDrone.gestureAt = -1f;
            myDrone.satellites?.FireDisplayShot();
            FireStageTracers();
            myDrone.sounds?.PlayShot(myDrone.form);
            recoil=LobbyShowcaseRules.RecoilDegrees;
        }
        touchFire = false;
        recoil=LobbyShowcaseRules.AdvanceRecoil(recoil,Time.unscaledDeltaTime);
        myGun.rotation = Quaternion.Slerp(myGun.rotation, target * Quaternion.Euler(-recoil,0f,0f), 1f - Mathf.Exp(-Time.unscaledDeltaTime * 12f));
    }

    private void FireStageTracers()
    {
        if (myDrone.muzzle == null) return;
        Vector3 start = myDrone.muzzle.transform.position;
        int pellets = Mathf.Clamp(myDrone.form.pellets,1,stageBeams.Length);
        for (int i = 0; i < pellets; i++)
        {
            int slot = nextBeam++ % stageBeams.Length;
            BeamFade beam = stageBeams[slot];
            if (beam == null) continue;
            float angle = i*2.39996f;
            float spread = pellets > 1 ? .055f*Mathf.Sqrt(i/(float)pellets) : 0f;
            Vector3 direction = (myGun.forward + myGun.right*(Mathf.Cos(angle)*spread) + myGun.up*(Mathf.Sin(angle)*spread)).normalized;
            Weapon.StartTracer(beam,myDrone.muzzle,myDrone.form,start+direction*5f,Weapon.TracerColor(myDrone.color),start);
            beam.enabled = false; // sampled with unscaled stage time, not the shared gameplay pool
            beamStarted[slot] = Time.unscaledTime;
        }
    }

    // Compact local controls; keyboard/controller retain their configured gameplay bindings.
    private void LayoutStageControls()
    {
        Vector2 size = ((RectTransform)stageControls.parent).rect.size;
        if (controlsSize == size) return;
        controlsSize = size;
        bool stack = StackControls(size.x);
        float available = size.x - 32f - (stack ? 0f : VoteSpace);
        stageControls.anchorMin = stageControls.anchorMax = new Vector2(.5f, 0f);
        stageControls.pivot = new Vector2(.5f, 0f);
        stageControls.sizeDelta = new Vector2(Mathf.Clamp(available, 1f, 820f), 48f);
        stageControls.anchoredPosition = new Vector2(stack ? 0f : -VoteSpace * .5f, stack ? 80f : 12f);
    }

    private void BuildStageControls(RectTransform parent)
    {
        stageControls = new GameObject("Stage controls",typeof(RectTransform)).GetComponent<RectTransform>();
        stageControls.SetParent(parent,false);
        LayoutStageControls();
        desktopStageControls = new GameObject("Binding hints",typeof(RectTransform)).GetComponent<RectTransform>();
        desktopStageControls.SetParent(stageControls,false);
        UITheme.Stretch(desktopStageControls);
        Text hint = UITheme.NewText("Controls",desktopStageControls,20,UITheme.MutedText,TextAnchor.MiddleCenter);
        UITheme.Stretch(hint.rectTransform);
        hint.text = "AIM  ·  JUMP  ·  CROUCH  ·  FIRE" + (highlightStage ? "" : "  ·  " + Manager.KeyFor(GameInput.Emote) + " EMOTE (HOLD FOR ALL)");
        hint.raycastTarget = false;

        touchStageControls = new GameObject("Touch pose controls",typeof(RectTransform)).GetComponent<RectTransform>();
        touchStageControls.SetParent(stageControls,false);
        UITheme.Stretch(touchStageControls);
        // The Play of the Game stage has no emotes: its four buttons share the row
        float w = highlightStage ? 1f : .8f;
        AddControl("DRAG TO AIM",0f,.31f*w, null, true);
        AddControl("JUMP",.33f*w,.54f*w,()=>touchJump=true);
        AddControl("CROUCH",.56f*w,.77f*w,()=>touchCrouch=true);
        AddControl("FIRE",.79f*w,w,null,false,true);
        if (!highlightStage) AddControl("EMOTE",.82f,1f,()=> { if (SendEmote != null) EmoteWheel.Open(screen, SendEmote); });
        touchStageControls.gameObject.SetActive(TouchControls.UsingTouch);
        desktopStageControls.gameObject.SetActive(!TouchControls.UsingTouch);

        void AddControl(string name,float left,float right,UnityEngine.Events.UnityAction action,bool aim=false,bool fire=false)
        {
            Image bg = UITheme.NewImage(name,touchStageControls,UITheme.Surface,UITheme.ControlRadius);
            SetHighlightRect(bg.rectTransform,left,0f,right,1f);
            Button button = bg.gameObject.AddComponent<Button>();
            button.targetGraphic = bg;
            UITheme.StyleButtonBackground(button,UITheme.ButtonStyle.Secondary);
            bg.raycastTarget = true;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            if (action != null) button.onClick.AddListener(action);
            if (aim || fire)
            {
                EventTrigger trigger = bg.gameObject.AddComponent<EventTrigger>();
                AddTrigger(EventTriggerType.PointerDown,e =>
                {
                    if (aim && aimFinger == int.MinValue) aimFinger = e.pointerId;
                    if (fire && fireFinger == int.MinValue)
                    { fireFinger = e.pointerId; touchFireHeld = touchFire = true; }
                });
                AddTrigger(EventTriggerType.Drag,e =>
                {
                    if (aim && e.pointerId == aimFinger)
                    {
                        float units = 180f / Mathf.Max(1f,Screen.height);
                        touchYaw = Mathf.Clamp(touchYaw+e.delta.x*units,-55f,55f);
                        touchPitch = Mathf.Clamp(touchPitch-e.delta.y*units,-35f,35f);
                    }
                });
                AddTrigger(EventTriggerType.PointerUp,e =>
                {
                    if (e.pointerId == aimFinger) aimFinger = int.MinValue;
                    if (e.pointerId == fireFinger) { fireFinger = int.MinValue; touchFireHeld = false; }
                });
                void AddTrigger(EventTriggerType kind,System.Action<PointerEventData> handle)
                {
                    var entry = new EventTrigger.Entry { eventID = kind };
                    entry.callback.AddListener(data => { if (data is PointerEventData pointer) handle(pointer); });
                    trigger.triggers.Add(entry);
                }
            }
            Text label = UITheme.NewText("Label",bg.transform,24,UITheme.TextColor,TextAnchor.MiddleCenter);
            UITheme.Stretch(label.rectTransform);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 10;
            label.resizeTextMaxSize = 24;
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.text = name; label.raycastTarget = false;
        }
    }

    private void ResetTouch()
    {
        aimFinger = fireFinger = int.MinValue;
        touchFireHeld = touchFire = touchJump = touchCrouch = false;
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) ResetTouch();
    }

    // Overshoots a little before settling at 1
    private static float BackOut(float t)
    {
        const float s = 1.7f;
        t -= 1f;
        return t * t * ((s + 1f) * t + s) + 1f;
    }
}
