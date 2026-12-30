using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// What you see right after dying: a camera starts clear of the drone,
// pulls back and follows your head as it flies off (or your cap, when a headshot
// knocked it off) for a moment. Then it fades through black to your killer: over their shoulder,
// looking where they aim (level within SpectateMaxPitch), until you respawn (SPECTATING and their name
// at the bottom). Without a killer to watch (a fall, your own grenade, or they died too), it fades to
// the map view instead.
// When Outbreak's last survivor falls it stays on the body, further back, while the infected swarm it.
// Purely local presentation; nothing here is networked.
//
// Two things start it, in either order (which one arrives first depends on the network): the local
// player's body going away (Begin, from Player) and that player's ragdoll appearing (Follow, from
// Manager). Without a ragdoll soon after, it just ends, and the map view shows as before.
public class DeathCam : MonoBehaviour
{
    // How long the camera stays on your body before the map view
    public const float LingerTime = 2.5f;
    // Leave room for the replay within the normal respawn countdown.
    private const float BeforeReplayLingerTime = 1.1f;
    private const float FadeTime = 0.22f;
    // Waiting this long for the ragdoll before giving up
    private const float TargetWait = 0.6f;
    // Where the camera settles: this far back from the head and this far above it
    private const float Distance = 3.2f;
    private const float Height = 1.4f;

    public static bool Active => instance != null;
    // Where the death camera is looking from, while it runs (CapshotBurst keeps your own death's burst small)
    internal static Transform View => instance != null ? instance.transform : null;
    internal static Camera ViewCamera => instance != null ? instance.cam : null;
    internal static bool ReadyForReplay => instance == null || instance.spectating;

    private static DeathCam instance;
    // A ragdoll that turned up before the body went away
    private static Transform pendingTarget;
    private static float pendingAt = -10f;

    private Camera cam;
    private Transform target;
    private Vector3 back;
    private float age;
    private float targetWaited;
    private Canvas overlay;
    private Image fade;
    private bool fadingOut;
    private float fadeOutAge;

    // Spectating the killer: who (actor id and name), and how far the fade back in has got
    private const float SpectateDistance = 2.4f, SpectateHeight = 0.55f, SpectateSide = 0.45f;
    // The view follows the killer's aim up and down this far and no further: a steep aim (at a body on
    // the floor, or from a ledge) no longer fills the view with the ground or the sky, and the point
    // they aim at is still inside the frame
    private const float SpectateMaxPitch = 28f;
    private static int pendingKiller = -1;
    private static string pendingKillerName;
    private static float pendingKillerAt = -10f;
    private int killer = -1;
    private string killerName;
    private bool spectating;
    private float fadeInAge;
    private GameObject spectateCard;
    // For the death card, which sits above it on a narrow screen (FeedbackUI.PlaceDeathCard)
    internal static RectTransform SpectateCard => instance != null && instance.spectateCard != null ? (RectTransform)instance.spectateCard.transform : null;
    private Text spectateName;

    // The local player's body just went away. eyes: its camera, for where to start from.
    public static void Begin(Camera eyes)
    {
        End();
        if (eyes == null) return;

        GameObject go = new GameObject("Death Camera");
        go.transform.SetPositionAndRotation(eyes.transform.position, eyes.transform.rotation);
        instance = go.AddComponent<DeathCam>();
        instance.Build(eyes);

        if (pendingTarget != null && Time.time - pendingAt < 1f) instance.SetTarget(pendingTarget);
        else instance.PlaceOutsideBody(eyes.transform.position); // Follow may arrive after the first frame.
        pendingTarget = null;
        if (pendingKiller >= 0 && Time.time - pendingKillerAt < 2f)
        {
            instance.killer = pendingKiller;
            instance.killerName = pendingKillerName;
        }
        pendingKiller = -1;
    }

    // Who killed the local player (from the kill feed), to watch after the body. -1: nobody to watch.
    public static void SetKiller(int actor, string name)
    {
        if (instance != null)
        {
            instance.killer = actor;
            instance.killerName = name;
        }
        else
        {
            pendingKiller = actor;
            pendingKillerName = name;
            pendingKillerAt = Time.time;
        }
    }

    // The local player's ragdoll: focus is the head, or the cap if it came off
    public static void Follow(Transform focus)
    {
        if (focus == null) return;
        if (instance != null) instance.SetTarget(focus);
        else
        {
            pendingTarget = focus;
            pendingAt = Time.time;
        }
    }

    // Respawning: this camera stops drawing and lets go (a new death can start another), and its
    // overlay goes from black to clear over the new view
    private float respawnFadeAge = -1f;
    private const float RespawnFadeTime = 0.23f, ReducedRespawnFadeTime = 0.12f;

    private void StartRespawnFade()
    {
        if (instance == this) instance = null;
        respawnFadeAge = 0f;
        cam.enabled = false;
        AudioListener listener = GetComponent<AudioListener>();
        if (listener != null) Destroy(listener);
        if (spectateCard != null) spectateCard.SetActive(false);
        overlay.enabled = true;
        fade.color = Color.black;
    }

    private void UpdateRespawnFade()
    {
        respawnFadeAge += Time.unscaledDeltaTime;
        float time = GameSettings.ReducedMotion ? ReducedRespawnFadeTime : RespawnFadeTime;
        float k = Mathf.Clamp01(respawnFadeAge / time);
        fade.color = new Color(0f, 0f, 0f, 1f - Mathf.SmoothStep(0f, 1f, k));
        if (k >= 1f) Destroy(gameObject);
    }

    public static void End()
    {
        if (instance != null) Destroy(instance.gameObject);
        instance = null;
    }

    private void Build(Camera eyes)
    {
        cam = gameObject.AddComponent<Camera>();
        cam.CopyFrom(eyes);
        cam.nearClipPlane = Mathf.Min(cam.nearClipPlane, .05f);
        // Your own body is hidden from your own eyes (its layer), but the ragdoll isn't on that layer,
        // so the copied mask is fine as it is
        gameObject.AddComponent<AudioListener>();

        UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
        UniversalAdditionalCameraData eyeData = eyes.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = eyeData.renderPostProcessing;
        data.antialiasing = eyeData.antialiasing;
        data.antialiasingQuality = eyeData.antialiasingQuality;

        Vector3 forward = eyes.transform.forward;
        forward.y = 0f;
        back = forward.sqrMagnitude > 0.001f ? -forward.normalized : Vector3.back;

        // A black overlay for the fade to the map view
        GameObject canvasObject = new GameObject("Death Camera Fade", typeof(Canvas));
        canvasObject.transform.SetParent(transform, false);
        overlay = canvasObject.GetComponent<Canvas>();
        overlay.renderMode = RenderMode.ScreenSpaceOverlay;
        overlay.sortingOrder = 50;
        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        GameObject fadeObject = new GameObject("Fade", typeof(RectTransform), typeof(Image));
        fadeObject.transform.SetParent(canvasObject.transform, false);
        RectTransform rect = (RectTransform)fadeObject.transform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        fade = fadeObject.GetComponent<Image>();
        fade.color = new Color(0f, 0f, 0f, 0f);
        fade.raycastTarget = false;

        Image card = UITheme.NewAnnounceCard("Spectating", canvasObject.transform, UITheme.HudAccent);
        UITheme.StyleCombatPanel(card);
        UITheme.Place(card.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 100f), new Vector2(340f, 86f));
        spectateCard = card.gameObject;
        Text heading = UITheme.NewText("Heading", card.transform, UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleCenter);
        UITheme.SetFont(heading, UITheme.FontRole.Data);
        heading.text = "SPECTATING";
        UITheme.Place(heading.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -12f), new Vector2(300f, 20f));
        spectateName = UITheme.NewText("Killer", card.transform, 26, UITheme.HudText, TextAnchor.MiddleCenter);
        UITheme.SetFont(spectateName, UITheme.FontRole.Display);
        spectateName.supportRichText = false;
        spectateName.resizeTextForBestFit = true;
        spectateName.resizeTextMinSize = 14;
        spectateName.resizeTextMaxSize = 26;
        spectateName.horizontalOverflow = HorizontalWrapMode.Wrap;
        spectateName.verticalOverflow = VerticalWrapMode.Truncate;
        UITheme.Place(spectateName.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -36f), new Vector2(300f, 34f));
        spectateCard.SetActive(false);
        // Under the fade, so it goes black with the picture
        spectateCard.transform.SetAsFirstSibling();
    }

    // The killer's body, if they're still alive to watch
    private Player KillerBody()
    {
        if (killer < 0) return null;
        foreach (Player p in Player.All)
        {
            if (p != null && p.Object != null && p.Object.IsValid && !p.IsDead && p.ActorId == killer) return p;
        }
        return null;
    }

    private void SetTarget(Transform focus)
    {
        target = focus;
        if (!orbiting) PlaceOutsideBody(focus.position);
    }

    private void PlaceOutsideBody(Vector3 focus)
    {
        Vector3 pivot = focus + Vector3.up * PivotLift;
        chosenDirection = ChooseDirection(pivot, PreferredDirection(back), Distance);
        orbitDirection = chosenDirection;
        orbitDistance = Clearance(pivot, orbitDirection, 1.6f);
        Vector3 eye = pivot + orbitDirection * orbitDistance;
        Vector3 look = LookPoint(focus, orbitDistance, Distance) - eye;
        if (look.sqrMagnitude < 0.0001f) look = focus - eye;
        transform.SetPositionAndRotation(eye, Quaternion.LookRotation(look, Vector3.up));
        orbiting = target != null;
    }

    // Held in close by walls, a view of the head itself looks almost straight down at it. The nearer
    // the camera has to stay, the more it looks at the lifted pivot instead, level with its own height.
    private static Vector3 LookPoint(Vector3 focus, float distance, float wanted) =>
        focus + Vector3.up * (PivotLift * (1f - Mathf.Clamp01(distance / Mathf.Max(0.01f, wanted))));

    private void LateUpdate()
    {
        if (instance != this || respawnFadeAge >= 0f || Manager.Instance == null) return;
        bool covered = Manager.Instance.IsReplaying || Manager.Instance.FramingWinner;
        if (!covered && !cam.enabled && spectating && !Manager.Instance.MatchOver)
        {
            fadeInAge = 0f;
            fade.color = Color.black;
        }
        overlay.enabled = cam.enabled = !covered;
    }

    private void Update()
    {
        // The match presentation cuts away from this camera once its fade reaches black.
        if (respawnFadeAge >= 0f)
        {
            UpdateRespawnFade();
            return;
        }
        Manager manager = Manager.Instance;
        if (Player.Local != null || manager == null)
        {
            // Respawned: no hard cut to the new eyes, the black lifts off them instead
            if (manager != null && Player.Local != null) StartRespawnFade();
            else End();
            return;
        }

        // Keep tracking the killer under the replay. Set visibility after the manager's
        // Update so a skip and a camera handoff cannot leave a frame without a view.
        if (manager.MatchOver)
        {
            fade.color = Color.clear;
            spectateCard.SetActive(false);
            return;
        }

        float dt = Time.deltaTime;
        age += dt;

        if (spectating)
        {
            Spectate(dt);
            return;
        }

        if (target == null)
        {
            targetWaited += dt;
            if (targetWaited > TargetWait) End();
            return;
        }

        // Fade to black, then cut to the killer, or hand over to the map view (which shows once this
        // camera is gone)
        // Outbreak's last stand: stay on the body while the infected swarm it, until the run is lost
        float linger = manager.CoopOverrun ? float.PositiveInfinity : manager.HasPendingDeathReplay ? BeforeReplayLingerTime : LingerTime;
        if (!fadingOut && age >= linger) fadingOut = true;
        if (fadingOut)
        {
            fadeOutAge += dt;
            fade.color = new Color(0f, 0f, 0f, Mathf.Clamp01(fadeOutAge / FadeTime));
            if (fadeOutAge >= FadeTime)
            {
                Player body = KillerBody();
                if (body == null)
                {
                    End();
                    return;
                }
                StartSpectating(body);
                return;
            }
        }

        // Drift back and up from where the eyes were, keeping the head (or cap) in view. The camera
        // always sits on a line from the focus that was checked for walls this frame, so it never cuts
        // through the floor or a wall on its way. When the line straight back is blocked it swings
        // round to a clearer side instead of closing in.
        Vector3 pivot = target.position + Vector3.up * PivotLift;

        float wantedDistance = new Vector2(Distance, Height).magnitude * (manager.CoopOverrun ? 1.7f : 1f);
        chosenDirection = ChooseDirection(pivot, chosenDirection, wantedDistance);
        orbitDirection = Vector3.Slerp(orbitDirection, chosenDirection, 1f - Mathf.Exp(-3f * dt)).normalized;

        // Ease out to the wanted distance, but come in at once when something is in the way
        float clear = Clearance(pivot, orbitDirection, wantedDistance);
        orbitDistance = Mathf.Lerp(orbitDistance, wantedDistance, 1f - Mathf.Exp(-3.5f * dt));
        orbitDistance = Mathf.Min(orbitDistance, clear);
        transform.position = pivot + orbitDirection * orbitDistance;

        Vector3 look = LookPoint(target.position, orbitDistance, wantedDistance) - transform.position;
        if (look.sqrMagnitude > 0.0001f)
        {
            Quaternion lookRotation = Quaternion.LookRotation(look, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, lookRotation, 1f - Mathf.Exp(-6f * dt));
        }
    }

    // The camera's focus sits this far above the head or cap, so checks don't start in the floor
    private const float PivotLift = 0.35f;
    private const float CameraRadius = 0.25f;
    private bool orbiting;
    private Vector3 orbitDirection, chosenDirection;
    private float orbitDistance;
    private static readonly RaycastHit[] hits = new RaycastHit[16];
    private static readonly float[] turns = { 0f, 35f, -35f, 70f, -70f, 110f, -110f, 150f, -150f, 180f };
    // The steep last lift looks down from over the body: in a narrow corridor that is often the only clear side
    private static readonly float[] lifts = { 0f, 20f, 55f };

    // Back and up from the focus, as a direction
    private static Vector3 PreferredDirection(Vector3 back) => (back * Distance + Vector3.up * Height).normalized;

    // Keeps the current side while it's clear enough; otherwise the side, turned round the focus,
    // nearest the preferred one that is, or the clearest one if none is
    private Vector3 ChooseDirection(Vector3 pivot, Vector3 current, float wanted)
    {
        float enough = wanted * 0.8f;
        if (Clearance(pivot, current, wanted) >= enough) return current;

        Vector3 preferred = PreferredDirection(back);
        Vector3 best = current;
        float bestClear = -1f;
        foreach (float lift in lifts)
        {
            foreach (float turn in turns)
            {
                Vector3 side = Quaternion.AngleAxis(turn, Vector3.up) * preferred;
                if (lift > 0f) side = Vector3.RotateTowards(side, Vector3.up, lift * Mathf.Deg2Rad, 0f);
                float clear = Clearance(pivot, side, wanted);
                if (clear >= enough) return side;
                if (clear > bestClear)
                {
                    bestClear = clear;
                    best = side;
                }
            }
        }
        return best;
    }

    // How far the camera can go from the focus in this direction before touching the world. Bodies
    // moved by physics (ragdolls, caps, glass shards) don't count: they're what the camera watches.
    private static float Clearance(Vector3 pivot, Vector3 direction, float distance)
    {
        int mask = ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << 2));
        int count = Physics.SphereCastNonAlloc(pivot, CameraRadius, direction, hits, distance, mask, QueryTriggerInteraction.Ignore);
        float clear = distance;
        bool startsTouching = false;
        for (int i = 0; i < count; i++)
        {
            RaycastHit hit = hits[i];
            if (IsLoose(hit)) continue;
            // Already touching at the start (the focus is right against a wall or the floor): the
            // sphere can't tell how far is free, so a thin ray below checks this direction instead
            if (hit.distance <= 0f)
            {
                startsTouching = true;
                continue;
            }
            clear = Mathf.Min(clear, hit.distance - 0.05f);
        }
        if (startsTouching)
        {
            count = Physics.RaycastNonAlloc(pivot, direction, hits, distance, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (!IsLoose(hits[i])) clear = Mathf.Min(clear, hits[i].distance - CameraRadius);
            }
        }
        return Mathf.Max(0f, clear);
    }

    private static bool IsLoose(RaycastHit hit)
    {
        Rigidbody body = hit.rigidbody;
        return body != null && !body.isKinematic;
    }

    private void StartSpectating(Player body)
    {
        spectating = true;
        fadingOut = false;
        fadeOutAge = 0f;
        fadeInAge = 0f;
        spectateName.text = string.IsNullOrEmpty(killerName) ? "KILLER" : killerName.ToUpperInvariant();
        spectateCard.SetActive(true);
        // Straight to the spot behind them, under cover of the black
        Vector3 position, aimAt;
        SpectatePose(body, out position, out aimAt);
        Vector3 eye = body.transform.position + Vector3.up * SpectateHeight;
        transform.position = eye + ClipOffset(eye, position - eye, SpectateMask);
        transform.rotation = Quaternion.LookRotation(aimAt - transform.position, Vector3.up);
    }

    // Over the killer's shoulder, looking where they aim. When they die or leave: fade to the map view.
    private void Spectate(float dt)
    {
        Player body = KillerBody();
        if (body == null && !fadingOut) fadingOut = true;

        if (fadingOut)
        {
            fadeOutAge += dt;
            fade.color = new Color(0f, 0f, 0f, Mathf.Clamp01(fadeOutAge / FadeTime));
            if (fadeOutAge >= FadeTime) End();
            return;
        }

        fadeInAge += dt;
        float reveal = GameSettings.ReducedMotion ? .1f : FadeTime;
        fade.color = new Color(0f, 0f, 0f, Mathf.SmoothStep(1f, 0f, fadeInAge / reveal));

        SpectatePose(body, out Vector3 wanted, out Vector3 aimAt);
        float follow = 1f - Mathf.Exp(-10f * dt);
        // Clamp the actual interpolated position, including when rounding a corner.
        Vector3 eye = body.transform.position + Vector3.up * SpectateHeight;
        Vector3 offset = Vector3.Lerp(transform.position, wanted, follow) - eye;
        transform.position = eye + ClipOffset(eye, offset, SpectateMask);
        Vector3 look = aimAt - transform.position;
        if (look.sqrMagnitude > 0.0001f)
        {
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(look, Vector3.up), 1f - Mathf.Exp(-12f * dt));
        }
    }

    // Where the spectator camera wants to be, and the point it looks at, for this body
    private static void SpectatePose(Player body, out Vector3 position, out Vector3 aimAt)
    {
        Transform t = body.transform;
        // Their aim: the body's turn, and the pitch they look up (+) or down (-), within SpectateMaxPitch
        Quaternion aim = Quaternion.Euler(-Mathf.Clamp(body.Pitch, -SpectateMaxPitch, SpectateMaxPitch), t.eulerAngles.y, 0f);
        Vector3 eye = t.position + Vector3.up * SpectateHeight;
        aimAt = eye + aim * Vector3.forward * 25f;
        // Behind the shoulder along that aim (swinging up as they look down), so the killer keeps
        // its place in the frame instead of sliding out of it
        position = eye + aim * new Vector3(SpectateSide, 0.35f, -SpectateDistance);
    }

    private static int SpectateMask => Player.WorldMask & ~(1 << Layers.Glass);

    // A sweep can miss a surface already touching the starting sphere. Also check the
    // sight line, and never push the camera past a hit to satisfy a minimum distance.
    internal static Vector3 ClipOffset(Vector3 pivot, Vector3 offset, int mask, float radius = .2f)
    {
        float length = offset.magnitude;
        if (length < .0001f) return Vector3.zero;
        Vector3 direction = offset / length;
        if (Physics.SphereCast(pivot, radius, direction, out RaycastHit wall, length, mask, QueryTriggerInteraction.Ignore))
            length = Mathf.Max(0f, wall.distance - .05f);
        if (length > 0f && Physics.Raycast(pivot, direction, out RaycastHit hit, length, mask, QueryTriggerInteraction.Ignore))
            length = Mathf.Max(0f, hit.distance - radius);
        return direction * length;
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }
}
