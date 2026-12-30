using System.Collections.Generic;
using UnityEngine;

// Directs the map camera (shown while you wait to respawn and over the match results). Instead of one
// fixed view it works like a sports broadcast: it scouts the map once for good vantage points, holds
// each shot for a few seconds while drifting slowly (a push in, a pan or a crane move), keeps the
// living players in frame and cuts to whichever angle shows the most of the action.
//
// Vantage points come from the map itself, so every map gets them without hand placement:
//  - Interest points: the spawn points, plus floor points between nearby ones, which is where
//    players run around.
//  - From each interest point the scout rises until it reaches a ceiling or a height that suits
//    the map's size, then moves outward until it nears a wall. Outdoors that gives high three-quarter
//    views over the map; indoors (Office) it gives high corner views just under the ceiling.
//  - Each vantage point is scored by how many interest points it sees inside one frame, and the
//    best ones that aren't too close together are kept. The camera's position in the scene is kept
//    too, as a hand-picked shot.
// Outbreak's eliminated survivors follow a living squadmate instead (Follow, set by Manager.CoopSpectate):
// a chase view over the shoulder, pulled in short of walls.
// The squad's deployment borrows it for the arrival shot (ShowArrival, from Manager.Deployment): it circles
// this machine's drone as it comes down from the sky or warps in, and ends in the drone's eyes.
// Purely local presentation; nothing here is networked.
public class MapCamera : MonoBehaviour
{
    public const float OverviewFov = 55f;
    private const float OpeningPanDegrees = 5f, OpeningZoomDegrees = 3f;
    // The opening view is tilted up a little from the thumbnail's framing, so the arena sits under the
    // intro's title band rather than behind it, and pushes in a share of the way towards what it sees
    private const float OpeningTiltDegrees = 3f, OpeningPushShare = 0.1f, OpeningPushMax = 9f;
    // A high, distant view looks through far more of a map's haze than a player ever does, which
    // washes it out: the haze is thinned to this share while the opening view shows
    private const float OpeningFogShare = 0.45f;
    private Quaternion openingRotation;
    private Vector3 openingPosition, openingPush;
    private float openingDuration;
    private float openingViewUntil;
    private float fogBefore, fogThinned;

    // Start near the thumbnail framing, then pan, push in and zoom during the join-to-spawn wait.
    public void ShowOpeningView(float duration)
    {
        if (!TryGetOverview(out Vector3 position, out Quaternion rotation)) return;
        rotation *= Quaternion.Euler(-OpeningTiltDegrees, 0f, 0f);
        transform.SetPositionAndRotation(position, rotation);
        if (cam != null) cam.fieldOfView = OverviewFov;
        openingRotation = rotation;
        openingPosition = position;
        Vector3 forward = rotation * Vector3.forward;
        float reach = Physics.SphereCast(position, Clearance, forward, out RaycastHit hit, 400f, solidMask, QueryTriggerInteraction.Ignore) ? hit.distance : 0f;
        openingPush = forward * Mathf.Min(OpeningPushMax, reach * OpeningPushShare);
        openingDuration = duration;
        openingViewUntil = Time.unscaledTime + duration;
    }

    // Only while this camera is drawing the opening view (LateUpdate), so OnDisable always puts it back.
    // Containment 09 drives its own fog per area (ContainmentAtmosphere).
    private void ThinOpeningFog()
    {
        if (fogThinned > 0f || !RenderSettings.fog || RenderSettings.fogDensity <= 0f) return;
        float thin = OverviewFog;
        if (Mathf.Approximately(thin, RenderSettings.fogDensity)) return;
        fogBefore = RenderSettings.fogDensity;
        fogThinned = RenderSettings.fogDensity = thin;
    }

    // The fog the map is seen through from above: thinner than at ground level
    public float OverviewFog => gameObject.scene.name == "Containment 09" ? RenderSettings.fogDensity : RenderSettings.fogDensity * OpeningFogShare;

    private void EndOpeningView()
    {
        openingViewUntil = 0f;
        if (fogThinned <= 0f) return;
        // Unless something else has set the fog meanwhile
        if (Mathf.Approximately(RenderSettings.fogDensity, fogThinned)) RenderSettings.fogDensity = fogBefore;
        fogThinned = 0f;
    }

    private void OnDisable()
    {
        EndOpeningView();
    }

    // The body to follow, or null for the directed shots
    public Transform Follow
    {
        get => follow;
        set
        {
            if (follow == value) return;
            follow = value;
            followPlaced = false;
            // Back to the directed view: start on a fresh shot
            if (value == null) current = null;
        }
    }
    private Transform follow;
    private bool followPlaced;
    private Vector3 followVelocity;
    // Behind and above the followed body, and where the view looks (metres)
    private const float FollowBack = 3.2f, FollowUp = 1.6f, FollowPivot = 1.2f, FollowLookAhead = 6f, FollowFov = 60f;

    // How long a shot lasts before cutting to another, in seconds
    private const float ShotMin = 7f, ShotMax = 10f;
    // A shot showing nobody gives way this soon to one that shows someone
    private const float EmptyShotMin = 2.5f;
    // How many vantage points to keep
    private const int MaxShots = 14;
    // How many interest points to scout from (it's a few linecasts each, squared)
    private const int MaxInterest = 40;
    // Half the view cone counted as "in frame" when scoring a shot, in degrees
    private const float FrameAngle = 28f;
    // Field of view range: tighter when players are bunched up, wider when spread out
    private const float FovMin = 34f, FovMax = 60f, FovIdle = 52f;
    // Seconds for the aim and the field of view to follow the action
    private const float AimSmooth = 1.1f, FovSmooth = 1.6f;
    // Players are looked at this high above their feet
    private const float BodyHeight = 1f;
    // How far the camera keeps from walls and ceilings
    private const float Clearance = 0.5f;

    private class Shot
    {
        public Vector3 position;
        // Where the shot looks when nobody is in sight
        public Vector3 look;
        // How much of the map it shows, 0 to 1
        public float quality;
        public bool authored;
        public float lastUsed = -100f;
    }

    private readonly List<Shot> shots = new List<Shot>();
    private readonly List<Vector3> interest = new List<Vector3>();
    private readonly List<Vector3> seenPlayers = new List<Vector3>();
    private Transform[] spawnPoints;
    private Camera cam;
    private bool planned;
    // The view placed in the scene (or by the Office map), before this camera moved it
    private bool hasAuthored;
    private Vector3 authoredPosition;
    private Quaternion authoredRotation;

    // Terrain and walls the camera can't go through (glass included), and what blocks its view
    // (glass left out: you can see through it). Players never block anything.
    private int solidMask, sightMask;
    private Vector3 mapCenter;
    private float mapRadius = 20f;

    // The shot playing now
    private Shot current;
    private Vector3 moveFrom, moveTo;
    private float shotAge, shotLength;
    private Vector3 aim, aimVelocity;
    private float fovVelocity;
    private float nextCheck;

    // Called by the Manager once the map is in place (the Office builds itself in Awake)
    public void Init(Transform[] spawns)
    {
        Setup();
        if (!hasAuthored)
        {
            hasAuthored = true;
            authoredPosition = transform.position;
            authoredRotation = transform.rotation;
        }
        spawnPoints = spawns;
        current = null;
        // Scouting takes a moment, so it's done now behind the loading screen
        Plan();
    }

    private void Awake()
    {
        Setup();
    }

    // Also from Init: a component added to an inactive object doesn't get Awake until it's shown
    private void Setup()
    {
        cam = GetComponent<Camera>();
        int players = (1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Hitbox)
                    | (1 << Layers.Gun) | (1 << Layers.LocalGun);
        solidMask = ~players;
        sightMask = ~(players | (1 << Layers.Glass));
    }

    private void OnEnable()
    {
        // Each time the map view comes back, start on a fresh shot
        current = null;
    }

    private void LateUpdate()
    {
        if (arrivalBody != null)
        {
            ArrivalShot();
            return;
        }
        if (follow != null)
        {
            EndOpeningView();
            FollowShot();
            return;
        }
        if (Time.unscaledTime < openingViewUntil)
        {
            ThinOpeningFog();
            float progress = 1f - (openingViewUntil - Time.unscaledTime) / openingDuration;
            float ease = HudFeedback.DecorativeMotion ? Mathf.SmoothStep(0f, 1f, progress) : 0f;
            transform.SetPositionAndRotation(openingPosition + openingPush * ease,
                Quaternion.AngleAxis(OpeningPanDegrees * ease, Vector3.up) * openingRotation);
            if (cam != null) cam.fieldOfView = OverviewFov - OpeningZoomDegrees * ease;
            return;
        }
        if (fogThinned > 0f) EndOpeningView();
        // Until the Manager hands over the spawn points, the scene's view stays as it is
        if (!planned || shots.Count == 0) return;

        // The results screen can run with time frozen, so the camera keeps its own time
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        if (current == null) Cut(true);

        shotAge += dt;
        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + 0.5f;
            if (shotAge >= shotLength || ShouldCutEarly()) Cut(false);
        }

        // The slow move: eased from start to end over the whole shot
        float t = Mathf.Clamp01(shotAge / shotLength);
        transform.position = Vector3.Lerp(moveFrom, moveTo, t * t * (3f - 2f * t));

        // Aim at the players in sight, held a little towards the shot's own subject so the
        // framing doesn't swing around wildly
        VisiblePlayers(transform.position, seenPlayers);
        Vector3 target = current.look;
        float fovTarget = FovIdle;
        if (seenPlayers.Count > 0)
        {
            Vector3 centroid = Centroid(seenPlayers);
            target = Vector3.Lerp(current.look, centroid, 0.8f);
            fovTarget = FitFov(transform.position, target, seenPlayers);
        }
        aim = Vector3.SmoothDamp(aim, target, ref aimVelocity, AimSmooth, Mathf.Infinity, dt);
        Vector3 forward = aim - transform.position;
        if (forward.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(forward, Vector3.up);
        if (cam != null) cam.fieldOfView = Mathf.SmoothDamp(cam.fieldOfView, fovTarget, ref fovVelocity, FovSmooth, Mathf.Infinity, dt);
    }

    // Over the followed body's shoulder, facing the way it faces, never through a wall
    private void FollowShot()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        Vector3 pivot = follow.position + Vector3.up * FollowPivot;
        Vector3 forward = Vector3.ProjectOnPlane(follow.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();
        Vector3 wanted = follow.position + Vector3.up * FollowUp - forward * FollowBack;
        Vector3 smooth = followPlaced ? Vector3.SmoothDamp(transform.position, wanted, ref followVelocity, 0.15f, Mathf.Infinity, dt) : wanted;
        Vector3 offset = DeathCam.ClipOffset(pivot, smooth - pivot, solidMask, .25f);
        if (offset.sqrMagnitude + .001f < (smooth - pivot).sqrMagnitude) followVelocity = Vector3.zero;
        transform.position = pivot + offset;
        followPlaced = true;
        Vector3 look = pivot + forward * FollowLookAhead - transform.position;
        if (look.sqrMagnitude > 0.01f)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(look, Vector3.up), 1f - Mathf.Exp(-dt * 10f));
        if (cam != null) cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, FollowFov, 1f - Mathf.Exp(-dt * 4f));
    }

    #region Arrival

    // The arrival shot: from low in front of where the drone will stand, looking up at it, the camera
    // swings round behind it and rises as it comes down, then moves into its eyes, ending on the
    // first-person camera's own view (so the hand-over needs no cut). Pulled in short of walls.
    private Transform arrivalBody;
    private Camera arrivalEye, arrivalLens;
    private float arrivalBegan, arrivalLength, arrivalSide;
    private Vector3 arrivalGround, arrivalForward;
    private int arrivalMask;
    // Seconds of the final move into the eyes, and the share of it after which the drone's own body
    // (which the first-person camera never draws) is hidden
    private const float ArrivalPush = 0.7f, ArrivalHideBody = 0.8f;
    // Degrees round from behind the drone at the start; metres out and up (from the ground) at the
    // start and behind the drone; the height the camera turns about; how far ahead it ends up looking
    private const float ArrivalStartAngle = 140f, ArrivalFar = 6.5f, ArrivalNear = 3f, ArrivalLow = 0.5f, ArrivalHigh = 2f;
    private const float ArrivalPivot = 1.4f, ArrivalLookAhead = 8f, ArrivalFov = 58f;
    private const int OwnBodyLayers = (1 << Layers.LocalPlayer) | (1 << Layers.LocalGun);

    public bool ShowingArrival => arrivalBody != null;

    // body: the local drone; eye: its first-person camera, where the shot ends after 'seconds'
    public bool ShowArrival(Transform body, Camera eye, float seconds)
    {
        if (body == null || eye == null || seconds <= ArrivalPush) return false;
        Setup();
        EndArrival();
        arrivalLens = cam != null ? cam : GetComponentInChildren<Camera>(true);
        if (arrivalLens == null) return false;
        EndOpeningView();
        arrivalBody = body;
        arrivalEye = eye;
        arrivalBegan = Time.unscaledTime;
        arrivalLength = seconds;
        arrivalForward = Vector3.ProjectOnPlane(body.forward, Vector3.up);
        if (arrivalForward.sqrMagnitude < 0.001f) arrivalForward = Vector3.forward;
        arrivalForward.Normalize();
        // Where it will stand: the ground straight below it
        arrivalGround = Physics.Raycast(body.position, Vector3.down, out RaycastHit hit, 80f, solidMask, QueryTriggerInteraction.Ignore)
            ? hit.point : body.position + Vector3.down;
        // Start on the side with more room
        arrivalSide = 1f;
        float right = ArrivalOffset(0f).magnitude;
        arrivalSide = -1f;
        if (right >= ArrivalOffset(0f).magnitude) arrivalSide = 1f;
        arrivalMask = arrivalLens.cullingMask;
        arrivalLens.cullingMask = arrivalMask | OwnBodyLayers;
        ArrivalShot();
        return true;
    }

    public void EndArrival()
    {
        if (arrivalLens != null) arrivalLens.cullingMask = arrivalMask;
        arrivalBody = null;
        arrivalEye = null;
        arrivalLens = null;
        // Back to the directed view: start on a fresh shot
        current = null;
    }

    // From the turning point to the camera, 'orbit' of the way round (0 front quarter, 1 behind)
    private Vector3 ArrivalOffset(float orbit)
    {
        Vector3 pivot = arrivalGround + Vector3.up * ArrivalPivot;
        Vector3 outward = Quaternion.AngleAxis(Mathf.Lerp(ArrivalStartAngle, 0f, orbit) * arrivalSide, Vector3.up) * -arrivalForward;
        Vector3 wanted = outward * Mathf.Lerp(ArrivalFar, ArrivalNear, orbit) + Vector3.up * (Mathf.Lerp(ArrivalLow, ArrivalHigh, orbit) - ArrivalPivot);
        return DeathCam.ClipOffset(pivot, wanted, solidMask, .25f);
    }

    private void ArrivalShot()
    {
        if (arrivalEye == null || arrivalLens == null)
        {
            EndArrival();
            return;
        }
        float elapsed = Time.unscaledTime - arrivalBegan;
        float orbit = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / (arrivalLength - ArrivalPush)));
        float push = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((elapsed - (arrivalLength - ArrivalPush)) / ArrivalPush));

        Vector3 pivot = arrivalGround + Vector3.up * ArrivalPivot;
        Vector3 position = pivot + ArrivalOffset(orbit);
        // On the drone while it is in the air; past its shoulder once the camera is behind it
        Vector3 drone = arrivalBody.position + Vector3.up * 0.3f;
        Vector3 ahead = drone + arrivalForward * ArrivalLookAhead;
        Vector3 look = Vector3.Lerp(drone, ahead, orbit * orbit) - position;
        Quaternion rotation = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look, Vector3.up) : transform.rotation;

        Transform eye = arrivalEye.transform;
        transform.SetPositionAndRotation(Vector3.Lerp(position, eye.position, push), Quaternion.Slerp(rotation, eye.rotation, push));
        arrivalLens.fieldOfView = Mathf.Lerp(ArrivalFov, arrivalEye.fieldOfView, push);
        arrivalLens.cullingMask = push >= ArrivalHideBody ? arrivalMask & ~OwnBodyLayers : arrivalMask | OwnBodyLayers;
        if (elapsed >= arrivalLength) EndArrival();
    }

    #endregion

    #region Directing

    // Moves on to the shot showing the most right now. first: the map view just appeared.
    private void Cut(bool first)
    {
        Shot best = null;
        float bestScore = float.MinValue;
        foreach (Shot shot in shots)
        {
            if (shot == current) continue;
            float score = Score(shot);
            // Don't keep going back to the same few angles
            float since = Time.unscaledTime - shot.lastUsed;
            if (since < 30f) score -= 2.5f * (1f - since / 30f);
            // The hand-picked view opens the show when nothing better is going on
            if (first && shot.authored) score += 1.5f;
            if (score > bestScore)
            {
                bestScore = score;
                best = shot;
            }
        }
        if (best == null) best = current ?? shots[0];
        Begin(best);
    }

    // How good a shot is right now: players it would show, then how much of the map it shows
    private float Score(Shot shot)
    {
        VisiblePlayers(shot.position, seenPlayers);
        int inFrame = 0;
        if (seenPlayers.Count > 0)
        {
            Vector3 dir = Centroid(seenPlayers) - shot.position;
            foreach (Vector3 p in seenPlayers)
            {
                if (Vector3.Angle(dir, p - shot.position) <= FrameAngle) inFrame++;
            }
        }
        // The first player seen counts most, more players add less each
        float players = inFrame == 0 ? 0f : 3f + Mathf.Sqrt(inFrame - 1) * 2f;
        return players + shot.quality * 2f + Random.Range(0f, 0.6f);
    }

    // Cuts early when the shot shows nobody but another one would
    private bool ShouldCutEarly()
    {
        if (shotAge < EmptyShotMin) return false;
        VisiblePlayers(transform.position, seenPlayers);
        if (seenPlayers.Count > 0) return false;
        foreach (Shot shot in shots)
        {
            if (shot == current) continue;
            VisiblePlayers(shot.position, seenPlayers);
            if (seenPlayers.Count > 0) return true;
        }
        return false;
    }

    private void Begin(Shot shot)
    {
        current = shot;
        shot.lastUsed = Time.unscaledTime;
        shotAge = 0f;
        shotLength = Random.Range(ShotMin, ShotMax);

        // Pick a slow move suited to the distance: truck sideways, push in or crane up
        Vector3 toLook = shot.look - shot.position;
        float distance = toLook.magnitude;
        Vector3 flat = Vector3.ProjectOnPlane(toLook, Vector3.up).normalized;
        if (flat.sqrMagnitude < 0.01f) flat = Vector3.forward;
        Vector3 side = Vector3.Cross(Vector3.up, flat);
        Vector3 move;
        switch (Random.Range(0, 3))
        {
            case 0: move = side * (Random.value < 0.5f ? 1f : -1f); break;
            case 1: move = toLook.normalized; break;
            default: move = (Vector3.up * 0.6f - flat * 0.4f).normalized; break;
        }
        float length = Mathf.Clamp(distance * 0.12f, 0.8f, 7f);

        // Half the move either side of the vantage point, kept clear of walls
        moveFrom = Reach(shot.position, -move, length * 0.5f);
        moveTo = Reach(shot.position, move, length * 0.5f);
        transform.position = moveFrom;

        // Snap the aim straight onto the action: this is a cut, not a pan
        VisiblePlayers(moveFrom, seenPlayers);
        aim = seenPlayers.Count > 0 ? Vector3.Lerp(shot.look, Centroid(seenPlayers), 0.8f) : shot.look;
        aimVelocity = Vector3.zero;
        fovVelocity = 0f;
        if ((aim - moveFrom).sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(aim - moveFrom, Vector3.up);
        if (cam != null) cam.fieldOfView = seenPlayers.Count > 0 ? FitFov(moveFrom, aim, seenPlayers) : FovIdle;
    }

    // A field of view that fits the given points around the aim, with some room to spare
    private float FitFov(Vector3 from, Vector3 target, List<Vector3> points)
    {
        Vector3 dir = target - from;
        float widest = 0f;
        foreach (Vector3 p in points) widest = Mathf.Max(widest, Vector3.Angle(dir, p - from));
        // The frame is wider than tall: the angle off to the side needs less vertical view
        float aspect = cam != null ? Mathf.Max(cam.aspect, 1f) : 1.6f;
        return Mathf.Clamp((widest + 6f) * 2f / Mathf.Sqrt(aspect), FovMin, FovMax);
    }

    // Living players the given point can see (as their middles)
    private void VisiblePlayers(Vector3 from, List<Vector3> result)
    {
        result.Clear();
        float range = mapRadius * 2.5f;
        foreach (Player p in Player.All)
        {
            if (p == null || p.Object == null || !p.Object.IsValid || p.IsDead) continue;
            Vector3 body = p.transform.position + Vector3.up * BodyHeight;
            if ((body - from).sqrMagnitude > range * range) continue;
            if (Physics.Linecast(from, body, sightMask, QueryTriggerInteraction.Ignore)) continue;
            result.Add(body);
        }
    }

    #endregion

    #region Scouting

    private void Plan()
    {
        planned = true;
        shots.Clear();
        interest.Clear();
        Physics.SyncTransforms();

        // The hand-picked view from the scene
        Vector3 authoredForward = authoredRotation * Vector3.forward;
        Shot authored = new Shot { position = authoredPosition, authored = true };
        authored.look = authored.position + authoredForward * 25f;

        FindInterestPoints();
        if (interest.Count == 0)
        {
            shots.Add(authored);
            return;
        }

        // The authored view looks where it looks; score it by what it sees that way
        authored.quality = Quality(authored.position, out _);
        authored.look = AimAlong(authored.position, authoredForward, authored.look);

        List<Shot> candidates = new List<Shot>();
        float rise = Mathf.Clamp(mapRadius * 0.45f, 6f, 32f);
        float reach = Mathf.Clamp(mapRadius * 0.5f, 4f, 40f);
        foreach (Vector3 point in interest)
        {
            for (int i = 0; i < 8; i++)
            {
                float yaw = i * 45f + 22.5f;
                Vector3 outward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                if (Scout(point, outward, rise, reach, out Vector3 position))
                {
                    float quality = Quality(position, out Vector3 look);
                    if (quality > 0f) candidates.Add(new Shot { position = position, look = look, quality = quality });
                }
            }
        }

        // Keep the best ones, spread around the map
        candidates.Sort((a, b) => b.quality.CompareTo(a.quality));
        float spacing = Mathf.Max(4f, mapRadius * 0.3f);
        foreach (Shot candidate in candidates)
        {
            if (shots.Count >= MaxShots) break;
            bool crowded = false;
            foreach (Shot kept in shots)
            {
                if ((kept.position - candidate.position).sqrMagnitude < spacing * spacing)
                {
                    crowded = true;
                    break;
                }
            }
            if (!crowded) shots.Add(candidate);
        }

        // Scores relative to the best, so maps of any size weigh the same
        float top = authored.quality;
        foreach (Shot shot in shots) top = Mathf.Max(top, shot.quality);
        if (top > 0f)
        {
            foreach (Shot shot in shots) shot.quality /= top;
            authored.quality /= top;
        }
        shots.Add(authored);
    }

    public bool TryGetOverview(out Vector3 position, out Quaternion rotation)
    {
        // The facility's layout supplies its own overview.
        string scene = gameObject.scene.name;
        bool useLayout = scene == "Containment 09";
        if (!BestOverview(out position, out rotation, useLayout)) return false;

        Vector3 target;
        switch (scene)
        {
            case "Map 2": // Look across the deck with the solar wings extending left and right.
                position = new Vector3(-14f, 48f, -64f);
                target = new Vector3(5f, 2f, 22f);
                break;
            case "Downtown": // Across the two cross streets towards the eastern launch complex.
                position = new Vector3(-76f, 56f, 8f);
                target = new Vector3(-1f, 3f, 30f);
                break;
            case "Test Site 07": // Across the diner and courtyard tower towards the utility yards.
                position = new Vector3(-30f, 56f, 15f);
                target = new Vector3(60f, 2f, 45f);
                break;
            case "Prototype": // From behind the red base, over the near wall, towards the habitat.
                position = new Vector3(0f, 46f, -61f);
                target = new Vector3(0f, 0f, 6f);
                break;
            case "Office": // Down the length of the courtyard from above its south doors.
                position = new Vector3(23.5f, 8.5f, -20f);
                target = new Vector3(20.5f, 0.5f, 0f);
                break;
            default:
                return true;
        }
        rotation = Quaternion.LookRotation(target - position, Vector3.up);
        return true;
    }

    // The vantage point that shows the most of the map (the hand-picked scene view included, if it
    // scores best), for the map's overview image (Editor: CaptureMapOverviews). False until scouted.
    public bool BestOverview(out Vector3 position, out Quaternion rotation, bool useAuthoredView = false)
    {
        position = transform.position;
        rotation = transform.rotation;
        if (!planned || shots.Count == 0) return false;
        if (useAuthoredView)
        {
            position = authoredPosition;
            rotation = authoredRotation;
            return true;
        }
        Shot best = shots[0];
        foreach (Shot shot in shots) if (shot.quality > best.quality) best = shot;
        Vector3 forward = best.look - best.position;
        if (forward.sqrMagnitude < 0.001f) forward = best.authored ? authoredRotation * Vector3.forward : transform.forward;
        position = best.position;
        rotation = best.authored ? authoredRotation : Quaternion.LookRotation(forward.normalized, Vector3.up);
        return true;
    }

    // Spawn points, and floor points halfway between spawn points near each other
    private void FindInterestPoints()
    {
        List<Vector3> spawns = new List<Vector3>();
        if (spawnPoints != null)
        {
            foreach (Transform point in spawnPoints)
            {
                if (point != null) spawns.Add(point.position + Vector3.up * BodyHeight);
            }
        }
        if (spawns.Count == 0) return;
        interest.AddRange(spawns);

        mapCenter = Centroid(spawns);
        mapRadius = 10f;
        foreach (Vector3 p in spawns) mapRadius = Mathf.Max(mapRadius, Vector3.ProjectOnPlane(p - mapCenter, Vector3.up).magnitude);

        float near = mapRadius * 0.8f;
        for (int i = 0; i < spawns.Count && interest.Count < MaxInterest; i++)
        {
            for (int j = i + 1; j < spawns.Count && interest.Count < MaxInterest; j++)
            {
                if ((spawns[i] - spawns[j]).sqrMagnitude > near * near) continue;
                Vector3 middle = (spawns[i] + spawns[j]) * 0.5f + Vector3.up * 2f;
                // Somewhere open with a floor not far below it
                if (Physics.CheckSphere(middle, 0.4f, solidMask, QueryTriggerInteraction.Ignore)) continue;
                if (!Physics.Raycast(middle, Vector3.down, out RaycastHit floor, 6f, solidMask, QueryTriggerInteraction.Ignore)) continue;
                interest.Add(floor.point + Vector3.up * BodyHeight);
            }
        }
    }

    // From a point, rise up to the ceiling (or the given height) and then head outward to near a
    // wall (or the given distance). False if that ends up somewhere cramped.
    private bool Scout(Vector3 from, Vector3 outward, float rise, float reach, out Vector3 position)
    {
        position = from;
        if (Physics.CheckSphere(from, 0.3f, solidMask, QueryTriggerInteraction.Ignore)) return false;
        Vector3 top = Reach(from, Vector3.up, rise);
        // Too low to look over anything
        if (top.y - from.y < 1.2f) return false;
        position = Reach(top, outward, reach);
        // Stepping back from the action is the point; a camera stuck at its start shows little
        return (position - top).sqrMagnitude > 2f * 2f;
    }

    // As far as the camera can go from a point in a direction, up to a distance, keeping clear of walls
    private Vector3 Reach(Vector3 from, Vector3 direction, float distance)
    {
        if (distance <= 0f || direction.sqrMagnitude < 0.0001f) return from;
        direction.Normalize();
        if (Physics.SphereCast(from, Clearance * 0.8f, direction, out RaycastHit hit, distance, solidMask, QueryTriggerInteraction.Ignore))
        {
            return from + direction * Mathf.Max(0f, hit.distance - Clearance);
        }
        return from + direction * distance;
    }

    // How much of the map a position shows in one frame, and where that frame looks
    private float Quality(Vector3 from, out Vector3 look)
    {
        // The interest points it can see, at a useful distance (not right under the lens)
        List<Vector3> seen = new List<Vector3>();
        foreach (Vector3 point in interest)
        {
            float distance = Vector3.Distance(from, point);
            if (distance < 3f || distance > mapRadius * 2.5f) continue;
            if (Physics.Linecast(from, point, sightMask, QueryTriggerInteraction.Ignore)) continue;
            seen.Add(point);
        }
        look = mapCenter;
        if (seen.Count == 0) return 0f;

        // Settle on the direction that fits the most of them in frame
        Vector3 dir = Centroid(seen) - from;
        List<Vector3> framed = new List<Vector3>();
        for (int pass = 0; pass < 3; pass++)
        {
            framed.Clear();
            foreach (Vector3 p in seen)
            {
                if (Vector3.Angle(dir, p - from) <= FrameAngle) framed.Add(p);
            }
            if (framed.Count == 0) framed.Add(seen[0]);
            dir = Centroid(framed) - from;
        }
        look = from + dir;

        // A view from above reads the map best; straight down or level are both poor
        float pitch = Mathf.Asin(Mathf.Clamp(-dir.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
        float angleBonus = Mathf.Clamp01(1f - Mathf.Abs(pitch - 30f) / 40f) * 0.5f + 0.5f;
        return framed.Count * angleBonus;
    }

    // The frame a fixed view looks at: the interest points near its line of sight
    private Vector3 AimAlong(Vector3 from, Vector3 forward, Vector3 fallback)
    {
        List<Vector3> framed = new List<Vector3>();
        foreach (Vector3 point in interest)
        {
            if (Vector3.Angle(forward, point - from) > FrameAngle) continue;
            if (Physics.Linecast(from, point, sightMask, QueryTriggerInteraction.Ignore)) continue;
            framed.Add(point);
        }
        if (framed.Count == 0) return fallback;
        // Keep the authored direction, at the distance of what it shows
        float distance = Vector3.Distance(from, Centroid(framed));
        return from + forward.normalized * distance;
    }

    #endregion

    private static Vector3 Centroid(List<Vector3> points)
    {
        Vector3 sum = Vector3.zero;
        foreach (Vector3 p in points) sum += p;
        return points.Count > 0 ? sum / points.Count : sum;
    }
}
