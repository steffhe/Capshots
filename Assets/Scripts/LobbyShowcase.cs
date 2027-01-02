using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using System.Collections.Generic;

// Local hangar studio. Nine reusable pads, one camera/texture, no Player/Weapon NetworkBehaviours,
// no physics, no per-player cameras. Real drone shell/face/hat and display gun assets are reused.
// Cosmetic actions and quantized remote aim arrive via the authoritative lobby roster.
// Split by topic: this file has the state, stage building and per-frame rendering (LateUpdate);
// LobbyShowcase.Framing (camera fit), .Avatars (roster, poses, Customize preview), .Input (local actions and aim).
// Each pad has a soft contact shadow under its drone, and a newly equipped cap drops onto the head with a squash.
[DefaultExecutionOrder(-50)] // Pose the parent and mount before DroneHands and GunSatellites sample them.
public sealed partial class LobbyShowcase : MonoBehaviour
{
    private const int Layer = Layers.IconRender;
    private const float Spacing = 1.78f;
    private const float RootHeight = 1.08f;
    // Each formation index's x in front-gap units (LobbyShowcaseRules.RowOffset / TeamBackOffset).
    private readonly float[] rowOffsets = new float[LobbyShowcaseRules.PageSize], formationCachedOffsets = new float[LobbyShowcaseRules.PageSize];
    private const float JumpSpeed = LobbyShowcaseRules.JumpSpeed, JumpGravity = LobbyShowcaseRules.JumpGravity;
    private const float JumpDuration = 2f * JumpSpeed / JumpGravity;
    private static readonly Vector3 Studio = new Vector3(0, 1200, 0);
    private readonly Slot[] slots = new Slot[LobbyShowcaseRules.PageSize];
    private readonly Slot[] remappedSlots = new Slot[LobbyShowcaseRules.PageSize];
    private readonly Button[] remappedPlates = new Button[LobbyShowcaseRules.PageSize];
    private readonly Text[] remappedCallsigns = new Text[LobbyShowcaseRules.PageSize];
    private readonly int[] teamKeys = new int[LobbyShowcaseRules.PageSize];
    private readonly Text[] teamHeadings = new Text[2];
    private readonly Image[] teamRules = new Image[2];
    private Rect headingAvoid;
    private bool rowsActive, rowLayout;
    private readonly bool[] remapUsed = new bool[LobbyShowcaseRules.PageSize];
    // Created on first use: Unity forbids MaterialPropertyBlock construction in a static initializer,
    // which runs inside AddComponent<LobbyShowcase>.
    private static MaterialPropertyBlock ink;

    private sealed class PreviewWeapon
    {
        public GameObject model;
        public DroneHands hands;
        public GunSatellites satellites;
        public void SetActive(bool active)
        {
            if (!active) satellites?.ResetDisplayShot();
            model.SetActive(active);
            hands.gameObject.SetActive(active);
            satellites.gameObject.SetActive(active);
        }
    }

    private sealed class Slot
    {
        public readonly Dictionary<Gun, PreviewWeapon> weaponCache = new Dictionary<Gun, PreviewWeapon>();
        public Transform pad, ring, avatar, body, head, gun;
        public Transform exhaust, exhaustCore;
        public LineRenderer shockwave;
        public TrailRenderer launchTrail;
        // The star blink the drone vanishes in at the top of its launch
        public SpriteRenderer star;
        public Renderer exhaustInk;
        public Renderer contactShadow;
        // A newly equipped cap drops onto the head with a squash (PoseCapEquip)
        public float capEquipAt = -100f;
        public Vector3 capBaseScale, capBasePosition;
        public ParticleSystem launchMotes;
        public bool launchLit;
        public bool borrowed, homeReady;
        public Vector3 displayHome;
        public bool previousDemoShots;
        public Renderer padInk, ringInk;
        public Image plateAccent, hostBadge, stateBadge;
        public Text stateText, plateDetail;
        public int team = -1, row;
        public DroneBody shell;
        public PlayerCap cap;
        public DroneHands hands;
        public bool teamMode;
        public GunSatellites satellites;
        public GameObject weaponModel;
        public Gun shownForm;
        public PlayerSounds sounds;
        public bool tracePending;
        public LineRenderer flash;
        public int actor = -1, hat = -1, face = -1, poseRevision;
        public int jumpRevision, fireRevision, cheerRevision, stanceRevision;
        // The gesture of the last cheer (-1: any), and the seed that makes it look the same to everyone
        public int emote = -1, emoteSeed;
        public bool ready, crouched, local, hatLocked, faceLocked, previewFiring;
        public float arrived, jumpAt = -100, shotAt = -100, cheerAt = -100, departingAt = -1, crouch;
        // Another player's held trigger, replayed at their gun's rate (LobbyShowcaseRules.HeldFireWindow).
        public float fireSeenAt = -100, autoFireUntil = -1;
        public Vector3 home, bodyPosition, bodyScale, headPosition, headScale, gunPosition;
        public Quaternion bodyRotation, headRotation, gunRotation;
        // Another player's aim arrives quantized and a few times a second; the gun follows a
        // smoothed copy so it glides between updates instead of stepping.
        public Vector2 shownAim, shownAimVelocity;
        public Color color;
        public Color lastPadColor, lastRingColor;
        public float appliedStance = -1f;
        public Vector2 aim;
        public Bounds fitBounds, bodyFitBounds, weaponFitBounds;
        public bool weaponFitValid;
        public readonly Bounds[] weaponAimClusters = new Bounds[9];
        public readonly bool[] weaponAimValid = new bool[9];
        public Bounds neutralWeaponBounds;
        public Vector3 leadFromHome;
        public float leadFromScale;
        public float targetScale = 1f, visualScale = 1f, jumpTravel = 1f, recoil;
        public Vector3 gunFitCenter;
        public float gunFitRadius, measuredScale = 1f, departureScale = 1f;
        public Vector3 departureOrigin;
        public bool pendingArrival;
        public bool bodyFitValid, spacingValid;
        public float leftClearance, rightClearance;
        public int formation;
        public bool fitValid;
        public int geometryRevision;
    }

    private LobbyRoom room;
    private Transform rig;
    private Camera view;
    private RawImage image;
    private RectTransform inputRect, aimRect, navigationRect;
    private float composition = 1f, compositionRight = 1f, dockedPreviewLeft = .42f;
    // On the full-screen stage (squad shots and docked Customize) the camera fits the drones' bodies
    // (hat included) plus a fixed margin, not the gun's whole aim envelope with its hands and floating
    // pieces: that envelope is several times the drone and left it small. The gun may cross the safe
    // region's edge at extreme aims. Squad shots (two drones or rows) use a fixed gap (RowGap) and a
    // narrower side margin: their width is what limits the zoom, so this frames every drone larger.
    private const float BodyMarginSide = .30f, SquadMarginSide = .18f, BodyMarginTop = .18f;
    // Camera distance for rows (3-9 drones) as a fraction of the fitted distance; lower is closer.
    private const float SquadZoom = .82f;
    // How far rows sit from centred (0) towards the bottom of the safe band (1).
    private const float SquadDrop = .65f;
    private bool BodyFraming => immersive && (!previewing || dockedPreview);
    // Docked Customize holds one framing while cosmetics change, so trying hats and guns doesn't hop.
    private bool previewFrameLocked;
    private Rect previewLockedRegion;
    private float previewLockedSize;
    private Vector2 previewLockedCenter;
    private Vector3 handoffPosition;
    private Quaternion handoffRotation;
    private float handoffAt = -1f;
    private LobbyPresentationRules.PerspectiveAxis fitX, fitY;
    private float fitTangent = .5f;
    private bool formationTransition;
    private bool cameraLeading;
    private float cameraLeadAt, leadStartSize, leadTargetSize;
    private Vector2 leadStartCenter, leadTargetCenter;
    private bool fitCached;
    private Rect cachedRegion;
    private float cachedAspect, cachedTangent, cachedNear;
    private bool cachedOrtho, cachedPreview, cachedReduced;
    private int cachedInspection;
    private struct FitSnapshot
    {
        public bool visible, valid, arriving, departing, pending;
        public int actor, geometryRevision;
        public Bounds bounds, bodyBounds, weaponBounds;
        public Vector3 home, from, gunCenter;
        public float gunRadius;
        public bool bodyValid;
        public bool Same(FitSnapshot other) => visible == other.visible && valid == other.valid && arriving == other.arriving &&
                                               departing == other.departing && pending == other.pending && actor == other.actor && geometryRevision == other.geometryRevision && bounds.Equals(other.bounds) && home.Equals(other.home) && from.Equals(other.from) &&
                                               bodyValid == other.bodyValid && bodyBounds.Equals(other.bodyBounds) && weaponBounds.Equals(other.weaponBounds) && gunCenter.Equals(other.gunCenter) && gunRadius == other.gunRadius;
    }
    private readonly FitSnapshot[] cachedSlots = new FitSnapshot[LobbyShowcaseRules.PageSize];
    private readonly float[] formationCenters = new float[LobbyShowcaseRules.PageSize];
    private readonly Slot[] formationOrder = new Slot[LobbyShowcaseRules.PageSize];
    private readonly FitSnapshot[] formationKeys = new FitSnapshot[LobbyShowcaseRules.PageSize];
    private int formationCachedCount = -1;
    private float formationCachedAspect, formationCachedFov;
    private readonly float[] projectedExpansion = new float[LobbyShowcaseRules.PageSize];
    private Rect formationCachedRegion;
    private bool formationCachedOrtho, formationCachedRows;
    private float formationCachedTilt;
    private readonly float[] formationLeft = new float[LobbyShowcaseRules.PageSize], formationRight = new float[LobbyShowcaseRules.PageSize];
    private bool handedOff;
    private const float RemoteAimSmoothing = .1f;
    private const float HandoffDuration = .65f, ArrivalDuration = .55f, DepartureDuration = .48f;
    // Metres across the star a launched drone vanishes in, seen from the hangar floor far below
    private const float LaunchStarSize = 3.2f;
    private bool immersive;
    private Vector2 desiredCenter, frameCenter, appliedCenter;
    private float minimumFrameSize;
    private readonly List<Renderer> fitRenderers = new List<Renderer>(48);
    private readonly List<UnityEngine.EventSystems.RaycastResult> pointerHits = new List<UnityEngine.EventSystems.RaycastResult>(16);
    private UnityEngine.EventSystems.PointerEventData pointerEvent;
    private UnityEngine.EventSystems.EventSystem pointerSystem;
    private Material lunarSky;
    private Vector2 localAim;
    private float nextLocalShot, predictedCrouchUntil;
    private int predictedActor = -1, predictedStanceRevision;
    private bool mouseFireCaptured;
    private int touchFirePointer = int.MinValue, touchFireEvent = int.MinValue, touchAimFinger = int.MinValue;
    private Vector2 touchAim, touchAimStart;
    private bool touchAimMoved;
    private readonly BeamFade[] stageBeams = new BeamFade[12];
    private readonly float[] stageBeamTimes = new float[12];
    private int nextStageBeam;
    private RawImage previewOutput;
    private int previewHat = -1, previewFace = -1, previewGun = -1, inspectionPart;
    private float previewYaw;
    private bool centeringVisor;
    internal Transform PreviewRoot
    {
        get
        {
            if (previewing && !stageReleased)
                foreach (Slot slot in slots)
                    if (slot != null && slot.local && slot.avatar != null) return slot.avatar;
            return null;
        }
    }
    private bool previewHatLocked, previewFaceLocked;
    private FaceMood previewMood;
    private bool previewing, dockedPreview;
    public bool CanDockCosmetics => sharedScene && immersive && Screen.width >= Screen.height * 1.3f && localVisible;
    private float normalAspect;
    private int launchCount = -1;
    private bool launchSoundPlayed, launchEnginePlayed, launchCovered;
    private int activeLaunchSerial = -1;
    private AudioSource engineAudio, blastAudio;
    private Image exhaustWash;
    private Color exhaustTint;
    private static Sprite plumeSprite;
    private static Sprite PlumeSprite
    {
        get
        {
            if (plumeSprite != null) return plumeSprite;
            const int width = 96;
            var texture = new Texture2D(width, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < width; x++)
            {
                float u = x / (width - 1f) * 2f - 1f;
                float strength = Mathf.Exp(-5f * u * u);
                texture.SetPixel(x, 0, new Color(1f, 1f, 1f, strength));
            }
            texture.Apply(false, true);
            return plumeSprite = Sprite.Create(texture, new Rect(0, 0, width, 1), Vector2.one * .5f, 100f, 0, SpriteMeshType.FullRect);
        }
    }
    private readonly List<AudioSource> engineVoices = new List<AudioSource>();

    private void StopEngines()
    {
        if (engineAudio != null) engineAudio.Stop();
        foreach (AudioSource source in engineVoices) if (source != null) source.Stop();
        if (exhaustWash != null) exhaustWash.enabled = false;
    }

    private void StartEngines(float age)
    {
        int voices = 0;
        Color tint = Color.black;
        foreach (Slot slot in slots)
        {
            if (slot == null || slot.actor < 0 || slot.pendingArrival || slot.departingAt >= 0f ||
                slot.avatar == null || !slot.avatar.gameObject.activeInHierarchy) continue;
            AudioSource source = engineAudio;
            if (voices > 0)
            {
                if (engineVoices.Count < voices)
                {
                    AudioSource extra = rig.gameObject.AddComponent<AudioSource>();
                    extra.playOnAwake = false;
                    extra.outputAudioMixerGroup = engineAudio.outputAudioMixerGroup;
                    extra.spatialBlend = 0f;
                    extra.clip = engineAudio.clip;
                    engineVoices.Add(extra);
                }
                source = engineVoices[voices - 1];
            }
            source.pitch = 1f + (voices % 2 == 0 ? 1 : -1) * ((voices + 1) / 2) * .022f;
            source.panStereo = Mathf.Clamp(slot.displayHome.x * .12f, -.6f, .6f);
            source.time = Mathf.Clamp(age * source.pitch, 0f, Mathf.Max(0f, source.clip.length - .05f));
            tint += slot.color;
            voices++;
        }
        exhaustTint = Color.Lerp(tint / Mathf.Max(1, voices), Color.white, .4f);
        for (int i = 0; i < voices; i++)
        {
            AudioSource source = i == 0 ? engineAudio : engineVoices[i - 1];
            source.volume = .035f / Mathf.Sqrt(voices);
            source.Play();
        }
    }
    private Transform distantCraft;
    private Transform dish;
    private Quaternion dishRest;
    private float lastDrift;
    private Text launchCaption;
    private bool reducedLast;
    private int qualityLast = -1;
    private Quaternion cameraAngle = Quaternion.Euler(9f, 0f, 0f);
    // Extra downward tilt for rows (LobbyShowcaseRules.RowTilt). The fit uses the target tilt at
    // once; the camera orbits the framed centre to it (displayTilt, eased in LateUpdate).
    private float rowTilt, displayTilt;
    // Back-row widening for perspective (BackRowSpread), cached with the formation.
    private float backSpread = 1f;
    private Quaternion CameraAngle => rowTilt == 0f ? cameraAngle : cameraAngle * Quaternion.Euler(rowTilt, 0f, 0f);
    private Quaternion avatarAngle = Quaternion.Euler(0, 180, 0), weaponAngle = Quaternion.identity;
    private Vector3 weaponOffset = new Vector3(-.031f, .556f, 0), weaponScale = Vector3.one;
    private bool sharedScene, direct;
    public bool SharedScene => sharedScene;
    internal bool LaunchCovered => launchCovered;
    private bool StageVisible => image != null && image.gameObject.activeInHierarchy && (direct || image.isActiveAndEnabled);
    private RenderTexture target;
    private Transform lowBody, lowHead;
    private Gun displayForm;
    private float aspect = 3f, nextRender, deploymentAt = -1;
    private int count, previousFirst = -1;
    private float desiredSize = 1.8f;
    private int textureBudget;
    private float frameSize = 1.8f;
    private bool framed;
    private Text[] callsigns;
    private Button[] nameplates;
    private Renderer gateLight;
    private bool outbreak;
    private bool localVisible, hasStage, wasObscured;
    private int avatarBuilds, avatarReuses, renderedFrames, skippedFrames;
    private float stageStarted, lastAnimation;
    private bool visualDirty = true;

    // The hangar is ready to be seen: your own drone is on its pad (or the stage has had long enough,
    // e.g. a guest still waiting for the host to register them). Until then the lobby keeps the
    // loading screen up, so its panels never appear over an empty or half-built hangar.
    private const float StageReadyTimeout = 5f;
    private bool firstFrameReady, buildingSquad;
    private int lastBuildFrame;

    private void FinishStageFrame(UnityEngine.Rendering.ScriptableRenderContext context, Camera rendered)
    {
        if (rendered != view || room == null || !hasStage || wasObscured || buildingSquad) return;
        foreach (Slot slot in slots)
        {
            if (slot == null || !slot.local || slot.actor != room.LocalActor || slot.pendingArrival ||
                slot.departingAt >= 0f || slot.avatar == null || !slot.avatar.gameObject.activeInHierarchy) continue;
            firstFrameReady = true;
            UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= FinishStageFrame;
            break;
        }
    }

    public bool StageReady
    {
        get
        {
            if (room == null) return false;
            if (Time.unscaledTime - stageStarted >= StageReadyTimeout || !hasStage) return true;
            return firstFrameReady;
        }
    }

    public void Build(LobbyRoom source, RawImage output, RectTransform input)
    {
        PoseUsed = false; // Each lobby shows the key hint until its first action.
        stageStarted = Time.unscaledTime;
        lastBuildFrame = Time.frameCount;
        UnityEngine.Rendering.RenderPipelineManager.endCameraRendering += FinishStageFrame;
        room = source;
        outbreak = source.Setup != null && source.Setup.coop;
        image = output;
        inputRect = aimRect = navigationRect = input;
        rig = new GameObject("Squad hangar studio").transform;
        rig.SetParent(transform, false);
        rig.position = Studio;
        if (MenuScenery.TryTakeLobbyStage(this, out Camera menuCamera, out Vector3 floor, out Quaternion orientation, out Quaternion authoredAngle,
                                          out Quaternion modelAngle, out Vector3 offset, out Quaternion gunAngle, out Vector3 gunScale))
        {
            sharedScene = true;
            view = menuCamera;
            rig.SetPositionAndRotation(floor, orientation);
            handoffPosition = view.transform.position;
            handoffRotation = view.transform.rotation;
            cameraAngle = authoredAngle * Quaternion.Euler(7f, 0f, 0f);
            avatarAngle = modelAngle;
            weaponOffset = offset;
            weaponAngle = gunAngle;
            weaponScale = gunScale;
            view.cullingMask |= 1 << Layer;
            var station = FindFirstObjectByType<MenuStation>();
            if (station != null) dish = station.transform.Find("Dish");
            if (dish != null) dishRest = dish.localRotation;
        }

        GameObject prefab = Resources.Load<GameObject>("Player");
        Player pose = prefab != null ? prefab.GetComponent<Player>() : null;
        if (pose != null && pose.crouchingCollider != null && pose.crouchingColliderHead != null)
        {
            lowBody = pose.crouchingCollider.transform;
            lowHead = pose.crouchingColliderHead.transform;
        }
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        if (weapon != null && weapon.loadout != null && weapon.loadout.Length > 0)
        {
            int selected = Mathf.Clamp(weapon.PreferredStartingSlot, 0, weapon.loadout.Length - 1);
            displayForm = weapon.loadout[selected];
        }

        if (!sharedScene)
        {
            var cameraGo = new GameObject("Hangar camera", typeof(Camera));
            cameraGo.transform.SetParent(rig, false);
            view = cameraGo.GetComponent<Camera>();
            view.enabled = false;
            view.orthographic = true;
            view.nearClipPlane = .05f;
            view.farClipPlane = 55f;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(.025f, .05f, .085f);
            view.cullingMask = 1 << Layer;
            view.useOcclusionCulling = false;
            view.allowHDR = false;
            view.allowMSAA = false;
            UniversalAdditionalCameraData data = view.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.renderShadows = false;

            LightFor("Key", new Color(1, .94f, .86f), 1.3f, new Vector3(33, 155, 0));
            LightFor("Rim", new Color(.45f, .72f, 1), .9f, new Vector3(25, -20, 0));

            // Same procedural Earth/star sky and actual habitat/mast kit as the main menu,
            // but camera-local and stripped of bots, terrain, physics and post processing.
            lunarSky = MapLook.CreateLobbyMoonSky(new Vector3(-.55f, .42f, -.7f), new Vector3(.35f, .12f, .94f).normalized);
            if (lunarSky != null)
            {
                view.gameObject.AddComponent<Skybox>().material = lunarSky;
                view.clearFlags = CameraClearFlags.Skybox;
            }
        }
        Color accent = outbreak ? new Color(.95f, .48f, .14f) : new Color(.12f, .91f, 1f);
        Color deck = new Color(.19f, .21f, .24f), seams = new Color(.30f, .33f, .37f);
        if (!sharedScene)
        {
            var station = MenuStation.CreateSquadBackdrop(rig, Layer);
            dish = station.Find("Dish");
            if (dish != null) dishRest = dish.localRotation;
            Part(PrimitiveType.Cube, "Lunar flight deck", rig, new Vector3(0, -.14f, 5f), new Vector3(36, .24f, 28), deck);
            for (int i = -4; i <= 4; i++)
                Part(PrimitiveType.Cube, "Deck seam", rig, new Vector3(i * 3f, -.012f, 5f), new Vector3(.035f, .018f, 28), seams);
            for (int i = 0; i < 5; i++)
                Part(PrimitiveType.Cube, "Cross seam", rig, new Vector3(0, -.01f, -4f + i * 4f), new Vector3(32, .018f, .035f), seams);
            Part(PrimitiveType.Cube, "Departure rail", rig, new Vector3(0, .035f, 4.3f), new Vector3(28, .06f, .13f), accent, true);
            gateLight = Part(PrimitiveType.Cube, "Launch status light", rig, new Vector3(0, .04f, 3.7f), new Vector3(2.4f, .06f, .18f), accent, true).GetComponent<Renderer>();
        }
        nameplates = new Button[slots.Length];
        callsigns = new Text[slots.Length];

        for (int i = 0; i < slots.Length; i++)
        {
            var slot = new Slot();
            slot.pad = new GameObject("Landing pad " + (i + 1)).transform;
            slot.pad.SetParent(rig, false);
            Part(PrimitiveType.Cylinder, "Platform", slot.pad, new Vector3(0, .035f, 0), new Vector3(1.83f, .035f, 1.65f), new Color(.19f, .21f, .24f));
            Transform baseInk = Part(PrimitiveType.Cylinder, "Platform light", slot.pad, new Vector3(0, .078f, 0), new Vector3(1.63f, .009f, 1.46f), UITheme.Border, true);
            slot.padInk = baseInk.GetComponent<Renderer>();
            Part(PrimitiveType.Cylinder, "Landing surface", slot.pad, new Vector3(0, .094f, 0), new Vector3(1.48f, .008f, 1.31f), new Color(.12f, .16f, .19f));
            slot.ring = Part(PrimitiveType.Cube, "Ready indicator", slot.pad, new Vector3(0, .13f, -.68f), new Vector3(.54f, .06f, .035f), UITheme.Border, true);
            slot.ringInk = slot.ring.GetComponent<Renderer>();
            slot.lastPadColor = slot.lastRingColor = UITheme.Border;
            for (int side = -1; side <= 1; side += 2)
                Part(PrimitiveType.Cube, "Pad guide", slot.pad, new Vector3(side * .72f, .115f, -.55f), new Vector3(.11f, .035f, .32f), accent, true);
            // A soft grounding shadow on the landing surface under the drone (HoverVisuals' contact shadow)
            if (HoverVisuals.ShadowMaterial() != null)
            {
                Transform pool = Primitive(PrimitiveType.Quad, "Drone shadow", slot.pad);
                pool.localPosition = new Vector3(0, .104f, 0);
                pool.localRotation = Quaternion.Euler(90f, 0f, 0f);
                slot.contactShadow = pool.GetComponent<Renderer>();
                slot.contactShadow.sharedMaterial = HoverVisuals.ShadowMaterial();
                slot.contactShadow.shadowCastingMode = ShadowCastingMode.Off;
                slot.contactShadow.receiveShadows = false;
                slot.contactShadow.enabled = false;
            }
            // Bounded, prebuilt propulsion visuals: two emissive meshes and one
            // ground ring per visible bay. No new cameras, lights or per-frame objects.
            slot.exhaust = Part(PrimitiveType.Sphere, "Launch exhaust", rig, Vector3.zero, Vector3.one, accent, true);
            slot.exhaustCore = Part(PrimitiveType.Sphere, "Launch core", rig, Vector3.zero, Vector3.one, Color.white, true);
            slot.exhaustInk = slot.exhaust.GetComponent<Renderer>();
            var trailObject = new GameObject("Exhaust trail", typeof(TrailRenderer));
            trailObject.layer = Layer;
            trailObject.transform.SetParent(rig, false);
            slot.launchTrail = trailObject.GetComponent<TrailRenderer>();
            slot.launchTrail.sharedMaterial = DroneBody.GlowMaterial;
            slot.launchTrail.time = .42f;
            slot.launchTrail.minVertexDistance = .08f;
            slot.launchTrail.startWidth = .28f;
            slot.launchTrail.endWidth = 0f;
            slot.launchTrail.shadowCastingMode = ShadowCastingMode.Off;
            slot.launchTrail.receiveShadows = false;
            slot.launchTrail.emitting = false;
            var moteObject = new GameObject("Launch energy motes", typeof(ParticleSystem));
            moteObject.layer = Layer;
            moteObject.transform.SetParent(rig, false);
            moteObject.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            slot.launchMotes = moteObject.GetComponent<ParticleSystem>();
            slot.launchMotes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = slot.launchMotes.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = 24;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = .24f;
            main.startSpeed = 2.8f;
            main.startSize = .035f;
            var shape = slot.launchMotes.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 14f;
            shape.radius = .09f;
            var emission = slot.launchMotes.emission;
            emission.rateOverTime = 42f;
            var particleRenderer = moteObject.GetComponent<ParticleSystemRenderer>();
            if (particleRenderer != null)
            {
                particleRenderer.sharedMaterial = DroneBody.GlowMaterial;
                particleRenderer.shadowCastingMode = ShadowCastingMode.Off;
                particleRenderer.receiveShadows = false;
            }
            var wave = new GameObject("Launch shockwave", typeof(LineRenderer));
            wave.layer = Layer;
            wave.transform.SetParent(slot.pad, false);
            slot.shockwave = wave.GetComponent<LineRenderer>();
            slot.shockwave.sharedMaterial = DroneBody.GlowMaterial;
            slot.shockwave.useWorldSpace = false;
            slot.shockwave.loop = true;
            slot.shockwave.positionCount = 32;
            slot.shockwave.widthMultiplier = .025f;
            slot.shockwave.shadowCastingMode = ShadowCastingMode.Off;
            slot.shockwave.receiveShadows = false;
            for (int p = 0; p < 32; p++)
            {
                float angle = p * Mathf.PI * 2f / 32;
                slot.shockwave.SetPosition(p, new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)));
            }
            wave.transform.localPosition = Vector3.up * .15f;
            slot.star = StarBlink.Create(rig, Layer);
            SetLaunchEffects(slot, 0f, 0f);
            slots[i] = slot;
            Button plate = UITheme.NewButton(inputRect, "", UITheme.ButtonStyle.Secondary, () => Inspect(System.Array.IndexOf(slots, slot)), UITheme.MenuBodySize, 44);
            nameplates[i] = plate;
            plate.gameObject.AddComponent<CanvasGroup>();
            plate.gameObject.AddComponent<RectMask2D>(); // Narrow plates clip their badges.
            slot.plateAccent = UITheme.NewImage("Callsign status", plate.transform, UITheme.Border, 2);
            slot.plateAccent.raycastTarget = false;
            var stripe = slot.plateAccent.rectTransform;
            stripe.anchorMin = new Vector2(0, .14f);
            stripe.anchorMax = new Vector2(0, .86f);
            stripe.pivot = new Vector2(0, .5f);
            stripe.anchoredPosition = new Vector2(3, 0);
            stripe.sizeDelta = new Vector2(3, 0);
            Text tag = plate.GetComponentInChildren<Text>();
            UITheme.SetFont(tag, UITheme.FontRole.Body);
            tag.supportRichText = false;
            tag.raycastTarget = false;
            tag.horizontalOverflow = HorizontalWrapMode.Wrap;
            tag.verticalOverflow = VerticalWrapMode.Truncate;
            tag.resizeTextForBestFit = true;
            tag.resizeTextMinSize = 12;
            tag.resizeTextMaxSize = 19;
            // Name on top, then a row of small badges: HOST, READY / WAITING and the level (or YOU).
            tag.rectTransform.anchorMin = new Vector2(0, .46f);
            tag.rectTransform.anchorMax = Vector2.one;
            tag.rectTransform.offsetMin = new Vector2(8, 0);
            tag.rectTransform.offsetMax = new Vector2(-6, -2);
            slot.hostBadge = PlateBadge(plate.transform, "HOST", UITheme.Reward, out _);
            slot.stateBadge = PlateBadge(plate.transform, "WAITING", UITheme.Border, out slot.stateText);
            slot.plateDetail = UITheme.NewText("Level", plate.transform, UITheme.MenuCaptionSize, UITheme.MutedText, TextAnchor.MiddleLeft);
            UITheme.SetFont(slot.plateDetail, UITheme.FontRole.Data);
            slot.plateDetail.fontSize = 13;
            slot.plateDetail.supportRichText = false;
            plate.gameObject.SetActive(false);
            callsigns[i] = tag;
        }
        engineAudio = GameSfx.NewLoop(rig.gameObject, GameSfx.ReactorStartup, 10f);
        engineAudio.spatialBlend = 0f;
        engineAudio.loop = false;
        engineAudio.volume = .035f;
        blastAudio = rig.gameObject.AddComponent<AudioSource>();
        blastAudio.playOnAwake = false;
        blastAudio.spatialBlend = 0f;
        blastAudio.clip = GameSfx.LobbyBlastOff;
        blastAudio.volume = .19f;
        if (sharedScene)
        {
            distantCraft = new GameObject("Distant station shuttle").transform;
            distantCraft.SetParent(rig, false);
            Part(PrimitiveType.Capsule, "Shuttle hull", distantCraft, Vector3.zero, new Vector3(.24f, .7f, .25f), new Color(.57f, .65f, .71f));
            Part(PrimitiveType.Cube, "Shuttle wings", distantCraft, Vector3.zero, new Vector3(.9f, .05f, .27f), new Color(.26f, .34f, .40f));
            Part(PrimitiveType.Cube, "Shuttle engine", distantCraft, new Vector3(0, -.55f, 0), new Vector3(.10f, .30f, .10f), accent, true);
            distantCraft.gameObject.SetActive(false);
        }
        for (int t = 0; t < teamHeadings.Length; t++)
        {
            teamHeadings[t] = UITheme.NewText("Team side", inputRect, 22, Color.white, TextAnchor.LowerCenter);
            UITheme.SetFont(teamHeadings[t], UITheme.FontRole.Display);
            teamHeadings[t].fontSize = 22;
            teamHeadings[t].supportRichText = false;
            UITheme.AddShadow(teamHeadings[t], .8f);
            teamRules[t] = UITheme.NewImage("Team rule", teamHeadings[t].transform, Color.white, 1f);
            teamRules[t].rectTransform.anchorMin = Vector2.zero;
            teamRules[t].rectTransform.anchorMax = new Vector2(1, 0);
            teamRules[t].rectTransform.pivot = new Vector2(.5f, 1f);
            teamRules[t].rectTransform.anchoredPosition = new Vector2(0, -2);
            teamRules[t].rectTransform.sizeDelta = new Vector2(0, 3);
            teamHeadings[t].gameObject.SetActive(false);
        }
        exhaustWash = UITheme.NewImage("Launch plume", inputRect, Color.clear, 0f);
        exhaustWash.raycastTarget = false;
        exhaustWash.sprite = PlumeSprite;
        exhaustWash.type = Image.Type.Simple;
        UITheme.Stretch(exhaustWash.rectTransform);
        exhaustWash.enabled = false;
        launchCaption = UITheme.NewText("Launch sequence", inputRect, 32, UITheme.AccentText, TextAnchor.MiddleCenter);
        UITheme.SetFont(launchCaption, UITheme.FontRole.Data);
        launchCaption.raycastTarget = false;
        launchCaption.gameObject.SetActive(false);
        if (!sharedScene) SetAspect(aspect);
        for (int i = 0; i < stageBeams.Length; i++)
        {
            var go = new GameObject("Lobby display tracer", typeof(LineRenderer), typeof(BeamFade));
            go.layer = Layer;
            go.transform.SetParent(rig, false);
            stageBeams[i] = go.GetComponent<BeamFade>();
            stageBeams[i].enabled = false;
            stageBeams[i].Line.enabled = false;
        }
        hasStage = true;
    }

    public void SetComposition(float fraction, RectTransform interaction, bool fullScene, float rightEdge = 1f)
    {
        compositionRight = Mathf.Clamp01(rightEdge);
        composition = Mathf.Clamp(fraction, .15f, compositionRight);
        navigationRect = interaction;
        aimRect = fullScene ? interaction : inputRect;
        if (immersive != fullScene)
        {
            immersive = fullScene;
            textureBudget = -1;
        }
        Frame();
        visualDirty = true;
    }

    public void SetAspect(float value)
    {
        if (previewing)
        {
            normalAspect = Mathf.Clamp(value, 1.1f, 4f);
            if (!dockedPreview) value = 2.9f;
        }
        value = Mathf.Clamp(value, 1.1f, 4f);
        if (view == null) return;
        bool wantDirect = sharedScene && immersive && (!previewing || dockedPreview);
        if (sharedScene)
            MenuScenery.ApplyLobbyCameraQuality(this, (Browser.IsBrowser || Application.isMobilePlatform) && GameSettings.Quality <= 0);
        if (wantDirect)
        {
            if (!handedOff)
            {
                handedOff = true;
                handoffAt = Time.unscaledTime;
            }
            direct = true;
            aspect = value;
            view.targetTexture = null;
            view.ResetAspect();
            view.enabled = true;
            image.texture = null;
            image.enabled = false;
            if (target != null)
            {
                target.Release();
                Destroy(target);
                target = null;
            }
            textureBudget = -1;
            Frame();
            visualDirty = true;
            return;
        }
        direct = false;
        image.enabled = true;
        int budget = immersive ? (Browser.IsBrowser ? (GameSettings.Quality <= 0 ? 720 : 1080) : (GameSettings.Quality <= 0 ? 960 : 1440)) : LobbyTrafficRules.PreviewWidth(Browser.IsBrowser, GameSettings.Quality);
        if (target != null && textureBudget == budget && Mathf.Abs(value - aspect) < .025f)
        {
            if (previewOutput != null) previewOutput.texture = target;
            return;
        }
        textureBudget = budget;
        aspect = value;
        // Fixed small render budget, independent of screen resolution or WebGL render scale.
        int height = Mathf.Clamp(Mathf.RoundToInt(budget / aspect), 128, immersive ? 720 : 480);
        int width = Mathf.Min(budget, Mathf.RoundToInt(height * aspect));
        var next = new RenderTexture(width, height, 16) {
            name = "Lobby squad preview", antiAliasing = 1, filterMode = FilterMode.Bilinear,
            useMipMap = false, autoGenerateMips = false
        };
        next.Create();
        view.targetTexture = next;
        view.aspect = (float)width / height;
        image.texture = next;
        if (previewOutput != null) previewOutput.texture = next;
        if (target != null)
        {
            target.Release();
            Destroy(target);
        }
        target = next;
        Frame();
        visualDirty = true;
    }

    // Fit the cached conservative renderer bounds in camera-plane coordinates, not fixed
    // pad spacing. Leave a dedicated lower band for controls and nameplates. Refit only on
    // roster/layout/cosmetic changes, never chase a live recoil or idle animation.
    // Docked Customize frames the local drone across all the screen right of the Customize panel,
    // as the main menu's Customize does, rather than only inside the roster column.
    private Rect DisplayRegion => dockedPreview ? Rect.MinMaxRect(Mathf.Clamp(dockedPreviewLeft + .02f, .30f, .60f), .14f, Mathf.Min(.975f, compositionRight - .025f), .94f)
                                  : previewing  ? Rect.MinMaxRect(.08f, .06f, .92f, .94f)
                                  : immersive   ? Rect.MinMaxRect(compositionRight - composition + .012f, count == 1 ? .14f : .16f, compositionRight - .012f, SquadTop)
                                                : Rect.MinMaxRect(.045f, .15f, .955f, .92f);

    // Four or more drones in rows stay below the corner chat (the back row's caps and plates would
    // otherwise sit under it); fewer keep the full height.
    private float SquadTop => rowsActive && count > 3 && headingAvoid.width > 0f && headingAvoid.xMin < compositionRight
                                  ? Mathf.Clamp(headingAvoid.yMin - .01f, .66f, .96f)
                                  : .96f;

    private void LateUpdate()
    {
        if (!hasStage || view == null) return;
        // Always re-read the current page and roster. A join or departure may have reordered it.
        if (buildingSquad && room != null && room.Active && lastBuildFrame != Time.frameCount)
            Refresh(room.StageState, previousFirst, room.Capacity);
        // Your drone follows the skin picked or previewed in Customize at once
        foreach (Slot slot in slots)
            if (slot.local && slot.shell != null)
            {
                slot.shell.SetSkin(CustomizeMenu.DisplaySkin);
                slot.shell.HandStyle = CustomizeMenu.DisplayHands;
            }
        float now = Time.unscaledTime;
        for (int i = 0; i < stageBeams.Length; i++)
            if (stageBeams[i] != null && stageBeams[i].Line.enabled && stageBeams[i].SampleAge(now - stageBeamTimes[i])) stageBeams[i].Line.enabled = false;
        // The loading cover suspends stage rendering, but the plume must finish fading.
        float launchAge = deploymentAt >= 0 ? now - deploymentAt : -1f;
        float plume = launchAge - LobbyPresentationRules.LaunchCoverAt;
        bool wash = !GameSettings.ReducedMotion && !previewing && plume > -.15f && plume < .25f;
        if (exhaustWash.enabled != wash) exhaustWash.enabled = wash;
        if (wash)
        {
            Color tint = exhaustTint;
            tint.a = .36f * Mathf.SmoothStep(0f, 1f, (plume + .15f) / .18f) * Mathf.SmoothStep(1f, 0f, plume / .25f);
            exhaustWash.color = tint;
            float spread = Mathf.SmoothStep(.1f, 1.3f, (plume + .15f) / .24f);
            exhaustWash.rectTransform.localScale = new Vector3(spread, 1.1f, 1f);
        }
        bool obscured = room == null || !room.isActiveAndEnabled || (MenuDialog.IsOpen && !previewing) || (StageReady && LoadingScreen.Visible) || (!StageVisible && !previewing);
        if (obscured)
        {
            ClearDisplayTracers();
            if (direct)
            {
                view.enabled = true;
                renderedFrames++;
                return;
            }
            view.enabled = false;
            if (!wasObscured && rig != null) rig.gameObject.SetActive(false);
            wasObscured = true;
            skippedFrames++;
            return;
        }
        if (wasObscured)
        {
            rig.gameObject.SetActive(true);
            visualDirty = true;
            wasObscured = false;
        }
        // Keep the same camera/texture and pooled avatars; just suppress nonlocal models in
        // the close-up. They are reactivated and remeasured when the dialog closes.
        if (previewing)
            foreach (Slot slot in slots)
                if (slot.avatar != null && !slot.local && slot.avatar.gameObject.activeSelf) slot.avatar.gameObject.SetActive(false);
        bool reduced = GameSettings.ReducedMotion;
        if (reduced != reducedLast)
        {
            reducedLast = reduced;
            Frame();
            visualDirty = true;
        }
        float tilt = previewing ? 0f : LobbyShowcaseRules.RowTilt(count, rowLayout);
        if (rowTilt != tilt)
        {
            // Fit once for the final angle, so a join's camera lead is planned from it.
            rowTilt = tilt;
            fitCached = false;
            Frame();
            visualDirty = true;
        }
        bool tilting = displayTilt != rowTilt;
        if (tilting) displayTilt = reduced ? rowTilt : Mathf.MoveTowards(displayTilt, rowTilt, 24f * Time.unscaledDeltaTime);
        int currentQuality = QualitySettings.GetQualityLevel();
        if (qualityLast != currentQuality)
        {
            qualityLast = currentQuality;
            if (lunarSky != null) lunarSky.SetFloat("_LobbyLite", Browser.IsBrowser && qualityLast <= 0 ? 1f : 0f);
            SetAspect(previewing ? normalAspect : aspect);
            visualDirty = true;
        }
        // The drones have gone: cover the empty hangar now, on every machine, rather than when this
        // machine's scene load starts (the host deploys at 3 s; a guest hears of it later)
        if (launchAge >= LobbyPresentationRules.LaunchCoverAt && !launchCovered)
        {
            launchCovered = true;
            LobbyMatchSetup setup = room != null ? room.Setup : null;
            LoadingScreen.Show("DEPLOYING SQUAD", setup?.MapName, setup == null ? null : setup.coop ? "OUTBREAK" : LoadingScreen.ModeName(setup.mode));
        }
        if (launchAge >= 0f && launchAge < LobbyPresentationRules.LaunchBoostAt && engineAudio != null && engineAudio.clip != null && !launchEnginePlayed && !launchSoundPlayed)
        {
            launchEnginePlayed = true;
            StartEngines(launchAge);
        }
        if (launchAge >= LobbyPresentationRules.LaunchBoostAt && !launchSoundPlayed)
        {
            launchSoundPlayed = true;
            float offset = launchAge - LobbyPresentationRules.LaunchBoostAt;
            if (blastAudio != null && blastAudio.clip != null && offset < blastAudio.clip.length)
            {
                blastAudio.time = offset;
                blastAudio.Play();
            }
        }
        if (distantCraft != null)
        {
            float flight = Mathf.Repeat(now - stageStarted, 38f);
            bool fly = !reduced && !previewing && currentQuality > 0 && flight < 18f;
            if (distantCraft.gameObject.activeSelf != fly) distantCraft.gameObject.SetActive(fly);
            if (fly)
            {
                distantCraft.localPosition = new Vector3(Mathf.Lerp(-17f, 17f, flight / 18f), 6.4f, 29f);
                distantCraft.localRotation = Quaternion.Euler(0, 0, -86f);
            }
        }
        // Replay another player's held trigger at the held form's rate between the bounded fire actions.
        foreach (Slot slot in slots)
        {
            if (slot == null || slot.local || slot.actor < 0 || slot.pendingArrival || slot.departingAt >= 0f || now >= slot.autoFireUntil || previewing || deploymentAt >= 0f ||
                slot.avatar == null || !slot.avatar.gameObject.activeInHierarchy) continue;
            Gun held = HeldForm(slot);
            if (held != null && now - slot.shotAt >= LobbyShowcaseRules.ShotInterval(held.fireRate)) PlayPose(slot, LobbyShowcaseRules.Fire);
        }
        if (previewing && centeringVisor && !CustomizeMenu.HoldingLook)
        {
            previewYaw = Mathf.LerpAngle(previewYaw, 0f, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));
            if (reduced || Mathf.Abs(Mathf.DeltaAngle(previewYaw, 0f)) < .1f)
            {
                previewYaw = 0f;
                centeringVisor = false;
            }
            visualDirty = true;
        }
        bool moving = tilting || cameraLeading || (!reduced && (localVisible || handoffAt >= 0f)) || deploymentAt >= 0 || Mathf.Abs(frameSize - desiredSize) > .005f || (frameCenter - desiredCenter).sqrMagnitude > .0001f;
        foreach (Slot slot in slots)
        {
            if (slot == null || !slot.pad.gameObject.activeSelf || (previewing && !slot.local)) continue;
            if ((slot.displayHome - slot.home).sqrMagnitude > .0001f) moving = true;
            if (slot.actor < 0) continue;
            bool previewFiring = previewing && slot.local && slot.satellites != null && slot.satellites.ExplicitPreviewActive;
            if (slot.previewFiring != previewFiring)
            {
                slot.previewFiring = previewFiring;
                visualDirty = true;
            }
            if (!reduced || previewFiring) moving = true;
            Vector2 aim = deploymentAt >= 0 ? Vector2.zero : slot.local ? localAim
                                                                        : slot.aim;
            if (!slot.local && (slot.shownAim - aim).sqrMagnitude > .00001f) moving = true;
            if (!slot.local) aim = slot.shownAim;
            Quaternion wanted = slot.gunRotation * MenuRules.PreviewAimRotation(aim);
            if (now - slot.arrived < ArrivalDuration + .05f || now - slot.jumpAt < JumpDuration + .1f || now - slot.shotAt < .4f || now - slot.cheerAt < 1.3f || slot.departingAt >= 0 ||
                Mathf.Abs(slot.visualScale - slot.targetScale) > .001f ||
                Mathf.Abs(slot.crouch - (slot.crouched ? 1 : 0)) > .001f || (slot.gun != null && Quaternion.Angle(slot.gun.localRotation, wanted) > .4f)) moving = true;
        }
        if (!moving && !visualDirty)
        {
            view.enabled = direct;
            if (direct)
                renderedFrames++;
            else
                skippedFrames++;
            return;
        }
        float interval = 1f / LobbyTrafficRules.PreviewHz(Browser.IsBrowser, currentQuality, moving);
        // Update poses at the same rate as the rendered view. The main canvas and network tick
        // are independent. A new snapshot makes the next scheduled frame dirty, not extra frames.
        // Customize's close-up is one small drone the player is turning and dressing: draw it every
        // frame (it still sleeps when nothing moves) so it never looks slower than the game.
        if (now < nextRender && !direct && !previewing)
        {
            view.enabled = false;
            skippedFrames++;
            return;
        }
        float dt = Mathf.Clamp(now - lastAnimation, 0f, .1f);
        lastAnimation = now;
        float leadProgress = cameraLeading ? LobbyPresentationRules.SquadTransitionProgress(now - cameraLeadAt) : 1f;
        if (cameraLeading)
        {
            frameSize = Mathf.Lerp(leadStartSize, leadTargetSize, leadProgress);
            frameCenter = Vector2.Lerp(leadStartCenter, leadTargetCenter, leadProgress);
        }
        else
        {
            frameSize = reduced ? desiredSize : Mathf.Lerp(frameSize, desiredSize, 1 - Mathf.Exp(-dt * 7f));
            frameCenter = reduced ? desiredCenter : Vector2.Lerp(frameCenter, desiredCenter, 1 - Mathf.Exp(-dt * 7f));
        }
        lastDrift = reduced ? 0 : Mathf.Sin(now * .16f) * .035f;
        if (dish != null) dish.localRotation = dishRest * Quaternion.Euler(0, reduced ? 0 : Mathf.Sin(now * .12f) * 18f, 0);
        // Pose first, then fit the displayed motion before drawing. Do not catch up with bursts after a hitch.
        nextRender = Mathf.Max(now, nextRender + interval);
        if (nextRender <= now) nextRender = now + interval;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            if (slot.contactShadow != null) slot.contactShadow.enabled = false;
            if (!slot.pad.gameObject.activeSelf || slot.pendingArrival) continue;
            if (slot.actor < 0 || slot.departingAt >= 0) company.Leave(i);
            if (slot.actor < 0)
            {
                slot.displayHome = cameraLeading ? Vector3.Lerp(slot.leadFromHome, slot.home, leadProgress) : reduced ? slot.home
                                                                                                                      : Vector3.Lerp(slot.displayHome, slot.home, 1 - Mathf.Exp(-dt * 9f));
                slot.pad.localPosition = new Vector3(slot.displayHome.x, 0, slot.displayHome.z);
                continue;
            }
            if (slot.avatar == null || !slot.avatar.gameObject.activeSelf) continue;
            if (slot.departingAt >= 0)
            {
                SetLaunchEffects(slot, 0f, 0f);
                slot.shell?.SetThrust(0f, 0f, reset: true);
                float leave = Mathf.Clamp01((now - slot.departingAt) / DepartureDuration);
                if (leave >= 1 || reduced)
                {
                    ClearAvatar(slot);
                    if (i >= count)
                        slot.pad.gameObject.SetActive(false);
                    else
                    {
                        slot.pad.localScale = Vector3.one * .70f;
                        slot.displayHome = slot.home;
                        slot.homeReady = true;
                    }
                    CompactFormation();
                    fitCached = false;
                    Frame();
                    continue;
                }
                float lift = LobbyPresentationRules.DepartureLift(leave);
                slot.avatar.localPosition = slot.departureOrigin + Vector3.up * (LobbyPresentationRules.DepartureHeight * lift) + Vector3.forward * (LobbyPresentationRules.DepartureDepth * lift);
                slot.avatar.localScale = Vector3.one * Mathf.Lerp(slot.departureScale, LobbyPresentationRules.DepartureFinalScale, lift);
                continue;
            }
            slot.displayHome = cameraLeading ? Vector3.Lerp(slot.leadFromHome, slot.home, leadProgress) : reduced ? slot.home
                                                                                                                  : Vector3.Lerp(slot.displayHome, slot.home, 1 - Mathf.Exp(-dt * 9f));
            slot.pad.localPosition = new Vector3(slot.displayHome.x, 0, slot.displayHome.z);
            float arrive = reduced || slot.borrowed ? 1 : Mathf.SmoothStep(0, 1, Mathf.Clamp01((now - slot.arrived) / ArrivalDuration));
            slot.visualScale = cameraLeading ? Mathf.Lerp(slot.leadFromScale, slot.targetScale, leadProgress) : Mathf.Lerp(slot.visualScale, slot.targetScale, reduced ? 1f : 1 - Mathf.Exp(-dt * 9f));
            slot.avatar.localScale = Vector3.one * slot.visualScale * Mathf.Lerp(.68f, 1f, arrive);
            float jumpAge = (now - slot.jumpAt) / JumpDuration;
            float jump = LobbyShowcaseRules.JumpHeight(now - slot.jumpAt) * slot.jumpTravel;
            float slide = 0f;
            Player.AdvanceStance(ref slot.crouch, ref slide, slot.crouched, false, dt);
            float blend = Mathf.SmoothStep(0, 1, slot.crouch);
            float bob = reduced ? 0 : Mathf.Sin(now * 2.15f + i * 1.7f) * .045f * (1f - Mathf.Clamp01(jump * 4f));
            float stagger = LobbyPresentationRules.LaunchStagger(slot.actor);
            float launch = launchAge >= 0 && !reduced ? LobbyPresentationRules.LaunchHeight(launchAge, stagger) : 0f;
            float thrust = launchAge >= 0 && !reduced ? LobbyPresentationRules.LaunchThrust(launchAge, stagger) : 0f;
            // Climbing away into the sky: smaller with distance, gone at the apex (behind its star blink)
            float shrink = launchAge >= 0 && !reduced ? LobbyPresentationRules.LaunchShrink(launchAge, stagger) : 1f;
            if (shrink < 1f) slot.avatar.localScale *= Mathf.Max(.02f, shrink);
            slot.avatar.localPosition = slot.displayHome + Vector3.up * ((launchAge < 0 ? jump + bob - LobbyShowcaseRules.CrouchDrop * blend : 0f) + launch + (1 - arrive) * .16f) + Vector3.forward * ((1 - arrive) * .10f + launch * .11f);
            float cheerAge = (now - slot.cheerAt) / 1.1f;
            float cheer = !reduced && cheerAge >= 0 && cheerAge <= 1 ? Mathf.Sin(cheerAge * Mathf.PI) * Mathf.Sin(cheerAge * Mathf.PI * 4) * 12f : 0f;
            float yaw = deploymentAt >= 0 ? 0 : Mathf.Clamp(slot.displayHome.x * 6f, -22, 22) + (reduced ? 0 : Mathf.Sin(now * .8f + i) * 3f);
            if (previewing && slot.local) yaw = inspectionPart == 2 ? previewYaw : yaw + previewYaw;
            yaw += company.BodyYaw(i);
            slot.avatar.localRotation = Quaternion.Euler(0, yaw, cheer) * avatarAngle;
            PoseContactShadow(slot);
            PoseCapEquip(slot, now);

            if (lowBody != null && lowHead != null && Mathf.Abs(slot.appliedStance - blend) > .001f)
            {
                Player.ApplyShellPose(slot.body, slot.head, slot.bodyRotation, slot.bodyPosition, slot.bodyScale,
                                      slot.headPosition, slot.headScale, lowBody, lowHead.localPosition, blend, 0f);
                slot.appliedStance = blend;
            }

            // Resolve the physical outlet after applying the current scale, stance and orientation.
            float jumpThrust = launchAge < 0 && jumpAge >= 0 && jumpAge <= 1
                                   ? DroneBody.LiftThrust(LobbyShowcaseRules.JumpVelocity(now - slot.jumpAt) * 2f, false)
                                   : 0f;
            slot.shell?.SetThrust(jumpThrust, 0f, detail: true, off: launchAge >= 0);
            if (launchAge >= 0) slot.shell?.SetDeploymentThrust(thrust);
            SetLaunchEffects(slot, thrust, launchAge - stagger, Mathf.Max(.02f, shrink));

            if (slot.gun != null) slot.gun.localPosition = slot.gunPosition + Vector3.down * (.25f * blend);
            UpdateGestures(slot, i, now, dt, reduced || deploymentAt >= 0f || (previewing && slot.local));
        }
        company.Tick(now);
        if (cameraLeading && leadProgress >= 1f)
        {
            FinishCameraLead();
            Frame();
        }
        ApplyFrame();
        foreach (Slot slot in slots)
        {
            if (slot == null || slot.actor < 0 || slot.pendingArrival || slot.departingAt >= 0f || slot.avatar == null || !slot.avatar.gameObject.activeInHierarchy) continue;
            // After the camera is placed, so the star faces it
            if (launchAge >= 0 && !reduced)
                StarBlink.Pose(slot.star, LobbyPresentationRules.LaunchBlink(launchAge, LobbyPresentationRules.LaunchStagger(slot.actor)),
                               LaunchStarSize, slot.avatar.position, view.transform.rotation);
            if (slot.gun != null)
            {
                Vector2 aim = deploymentAt >= 0 ? Vector2.zero : slot.local ? localAim
                                                                            : slot.aim;
                if (slot.local && !previewing && CanInteract) aim = ReadAim();
                if (!slot.local)
                {
                    slot.shownAim = reduced ? aim : Vector2.SmoothDamp(slot.shownAim, aim, ref slot.shownAimVelocity, RemoteAimSmoothing, Mathf.Infinity, Mathf.Max(dt, .0001f));
                    aim = slot.shownAim;
                }
                slot.recoil = LobbyShowcaseRules.AdvanceRecoil(slot.recoil, dt);
                Quaternion wanted = slot.gunRotation * MenuRules.PreviewAimRotation(aim) * Quaternion.Euler(-slot.recoil, 0, 0);
                bool pointerAim = slot.local && !previewing && CanInteract && !TouchControls.UsingTouch && !MenuNavigation.UsingGamepad && Mouse.current != null;
                slot.gun.localRotation = pointerAim ? wanted : Quaternion.Slerp(slot.gun.localRotation, wanted, 1 - Mathf.Exp(-dt * 12f));
                if (slot.tracePending)
                {
                    slot.tracePending = false;
                    if (!previewing && deploymentAt < 0f) FireDisplayTracers(slot);
                }
                if (slot.flash != null) slot.flash.enabled = now - slot.shotAt < .10f;
            }
        }
        if (formationTransition && !cameraLeading && deploymentAt < 0f)
        {
            bool stillMoving = false;
            foreach (Slot slot in slots)
            {
                if (slot == null || !slot.pad.gameObject.activeSelf || (previewing && !slot.local)) continue;
                if (!reduced && ((slot.displayHome - slot.home).sqrMagnitude > .0004f || Mathf.Abs(slot.visualScale - slot.targetScale) > .002f || slot.departingAt >= 0f ||
                                 (slot.actor >= 0 && !slot.borrowed && now - slot.arrived < ArrivalDuration)))
                {
                    stillMoving = true;
                    break;
                }
            }
            if (!stillMoving)
            {
                fitCached = false;
                Frame();
                visualDirty = true;
            }
        }
        PositionCallsigns();
        // Rendering is independent of networking and the main canvas. Squad preview refresh is capped
        // (LobbyTrafficRules.PreviewHz), Customize's close-up is not; reduced-motion still supports explicit interactions.
        view.enabled = direct || moving || visualDirty;
        visualDirty = false;
        if (view.enabled)
            renderedFrames++;
        else
            skippedFrames++;
    }

    // scale: the drone's launch shrink, so its exhaust and trail recede with it
    private static void SetLaunchEffects(Slot slot, float thrust, float age, float scale = 1f)
    {
        if (slot == null || slot.exhaust == null) return;
        if (slot.star != null && age <= 0f && slot.star.enabled) slot.star.enabled = false;
        bool active = thrust > .01f && slot.avatar != null && slot.avatar.gameObject.activeSelf;
        if (slot.exhaust.gameObject.activeSelf != active) slot.exhaust.gameObject.SetActive(active);
        if (slot.exhaustCore.gameObject.activeSelf != active) slot.exhaustCore.gameObject.SetActive(active);
        Vector3 nozzle = active && slot.shell != null
                             ? slot.exhaust.parent.InverseTransformPoint(slot.shell.LiftNozzle)
                         : slot.avatar != null ? slot.avatar.localPosition - Vector3.up * .82f
                                               : Vector3.zero;
        if (active)
        {
            float length = Mathf.Lerp(.24f, 2.8f, thrust * thrust) * scale;
            float width = (.24f + thrust * .14f) * scale;
            slot.exhaust.localPosition = nozzle - Vector3.up * length * .47f;
            slot.exhaust.localScale = new Vector3(width, length, width);
            slot.exhaustCore.localPosition = nozzle - Vector3.up * length * .24f;
            slot.exhaustCore.localScale = new Vector3(.12f * scale, length * .58f, .12f * scale);
            Paint(slot.exhaustInk, Color.Lerp(slot.color, Color.white, .28f) * 1.7f, true);
        }
        if (slot.launchTrail != null)
        {
            if (active)
            {
                slot.launchTrail.transform.localPosition = nozzle;
                slot.launchTrail.widthMultiplier = scale;
            }
            bool trail = active && age >= LobbyPresentationRules.LaunchBoostAt && QualitySettings.GetQualityLevel() > 0;
            if (!active && age <= 0f && slot.launchTrail.positionCount > 0) slot.launchTrail.Clear();
            if (slot.launchTrail.emitting != trail)
            {
                if (trail || age <= 0f) slot.launchTrail.Clear();
                slot.launchTrail.emitting = trail;
                if (trail)
                {
                    Paint(slot.launchTrail, slot.color, true);
                    slot.launchTrail.startColor = Color.Lerp(slot.color, Color.white, .3f);
                    slot.launchTrail.endColor = new Color(slot.color.r, slot.color.g, slot.color.b, 0);
                }
            }
        }
        if (slot.launchMotes != null)
        {
            bool motes = active && QualitySettings.GetQualityLevel() > 0;
            if (motes)
            {
                slot.launchMotes.transform.localPosition = nozzle;
                var main = slot.launchMotes.main;
                main.startColor = Color.Lerp(slot.color, Color.white, .4f);
                if (!slot.launchMotes.isPlaying) slot.launchMotes.Play();
            }
            else if (slot.launchMotes.isPlaying)
                slot.launchMotes.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if (active)
        {
            Paint(slot.ringInk, Color.Lerp(slot.lastRingColor, Color.white, thrust * .75f), true);
            slot.launchLit = true;
        }
        else if (slot.launchLit)
        {
            Paint(slot.ringInk, slot.lastRingColor, true);
            slot.launchLit = false;
        }
        bool ring = age >= LobbyPresentationRules.LaunchBoostAt && age <= LobbyPresentationRules.LaunchBoostAt + .7f && active;
        if (slot.shockwave != null)
        {
            slot.shockwave.enabled = ring;
            if (ring)
            {
                float t = Mathf.Clamp01((age - LobbyPresentationRules.LaunchBoostAt) / .7f);
                slot.shockwave.transform.localScale = Vector3.one * Mathf.Lerp(.24f, 1.65f, t);
                Color color = Color.Lerp(slot.color, Color.white, .3f);
                color.a = 1 - t;
                slot.shockwave.startColor = slot.shockwave.endColor = color;
                slot.shockwave.widthMultiplier = .04f * (1 - t);
            }
        }
    }

    private void LightFor(string name, Color color, float intensity, Vector3 rotation)
    {
        var go = new GameObject(name, typeof(Light));
        go.transform.SetParent(rig, false);
        go.transform.localRotation = Quaternion.Euler(rotation);
        var light = go.GetComponent<Light>();
        light.type = LightType.Directional;
        light.color = color;
        light.intensity = intensity;
        light.cullingMask = 1 << Layer;
        light.shadows = LightShadows.None;
    }

    private static Transform Primitive(PrimitiveType type, string name, Transform parent)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.layer = Layer;
        Collider collider = go.GetComponent<Collider>();
        if (collider != null)
        {
            collider.enabled = false;
            DestroyImmediate(collider);
        }
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    private static Transform Part(PrimitiveType type, string name, Transform parent, Vector3 position, Vector3 scale, Color color, bool glow = false)
    {
        Transform t = Primitive(type, name, parent);
        t.localPosition = position;
        t.localScale = scale;
        Renderer renderer = t.GetComponent<Renderer>();
        renderer.sharedMaterial = glow ? DroneBody.GlowMaterial : DroneBody.ShellMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        Paint(renderer, color, glow);
        return t;
    }

    // Over 0.38 s the cap falls from 0.22 m above its seat, lands with a squash and settles with a small bounce
    private static void PoseCapEquip(Slot slot, float now)
    {
        if (slot.cap == null || slot.capEquipAt < 0f) return;
        float t = (now - slot.capEquipAt) / .38f;
        Transform cap = slot.cap.transform;
        if (t >= 1f || GameSettings.ReducedMotion)
        {
            cap.localScale = slot.capBaseScale;
            cap.localPosition = slot.capBasePosition;
            slot.capEquipAt = -100f;
            return;
        }
        float fall = t < .45f ? 1f - (t / .45f) * (t / .45f) : 0f;
        float settle = t < .45f ? 0f : Mathf.Sin((t - .45f) / .55f * Mathf.PI) * (1f - t);
        float squash = settle * .55f;
        Vector3 up = cap.parent != null ? cap.parent.InverseTransformVector(slot.head.up * .22f) : Vector3.up * .22f;
        cap.localPosition = slot.capBasePosition + up * fall;
        cap.localScale = Vector3.Scale(slot.capBaseScale, new Vector3(1f + squash * .5f, 1f - squash, 1f + squash * .5f));
    }

    // Larger and fainter as the drone rises off its pad (jumps, launches), gone 1.6 m up
    private static void PoseContactShadow(Slot slot)
    {
        if (slot.contactShadow == null) return;
        float rise = Mathf.Clamp01((slot.avatar.localPosition.y - slot.displayHome.y) / 1.6f);
        float shade = (1f - rise) * (1f - rise) * Mathf.Min(1f, slot.avatar.localScale.x / Mathf.Max(.01f, slot.visualScale));
        slot.contactShadow.enabled = shade > .02f;
        if (!slot.contactShadow.enabled) return;
        slot.contactShadow.transform.localScale = Vector3.one * (.95f * slot.visualScale * (1f + .8f * rise));
        ink ??= new MaterialPropertyBlock();
        ink.Clear();
        ink.SetColor("_BaseColor", new Color(.03f, .04f, .09f, .5f * shade));
        slot.contactShadow.SetPropertyBlock(ink);
    }

    private static void Paint(Renderer renderer, Color color, bool glow)
    {
        if (renderer == null) return;
        ink ??= new MaterialPropertyBlock();
        ink.Clear();
        ink.SetColor("_BaseColor", color);
        ink.SetColor("_Color", color);
        if (glow) ink.SetColor("_EmissionColor", color * 1.4f);
        renderer.SetPropertyBlock(ink);
    }

    private static void UpdatePad(Slot slot, Color pad, Color ring)
    {
        if (slot.lastPadColor != pad)
        {
            Paint(slot.padInk, pad, true);
            slot.lastPadColor = pad;
        }
        if (slot.lastRingColor != ring)
        {
            Paint(slot.ringInk, ring, true);
            slot.lastRingColor = ring;
        }
    }

    private static void SetLayer(Transform root)
    {
        root.gameObject.layer = Layer;
        foreach (Transform child in root) SetLayer(child);
    }

    private bool stageReleased;

    internal void ReleaseStage()
    {
        UnityEngine.Rendering.RenderPipelineManager.endCameraRendering -= FinishStageFrame;
        if (stageReleased) return;
        stageReleased = true;
        ClearDisplayTracers();
        ResetPoseInput();
        StopEngines();
        if (blastAudio != null) blastAudio.Stop();
        foreach (var slot in slots) SetLaunchEffects(slot, 0f, 0f);
        // Suspension precedes replacement of the runner. Release only our own lease now,
        // not when deferred destruction might race a newly-created lobby.
        if (sharedScene)
        {
            foreach (var slot in slots)
                if (slot != null && slot.borrowed) ReturnBorrowedAvatar(slot);
            if (dish != null) dish.localRotation = dishRest;
            MenuScenery.ReleaseLobbyStage(this);
        }
        else if (view != null)
            view.enabled = false;
        hasStage = false;
    }

    private void OnDisable() => ReleaseStage();

    private void OnDestroy()
    {
        Debug.Log($"Lobby stage: {avatarBuilds} builds / {avatarReuses} rebinds / {renderedFrames} render frames / {skippedFrames} skipped / {Time.unscaledTime - stageStarted:F1}s");
        if (sharedScene)
        {
            foreach (var slot in slots)
                if (slot != null && slot.borrowed) ReturnBorrowedAvatar(slot);
            MenuScenery.ReleaseLobbyStage(this);
        }
        else if (view != null)
        {
            view.targetTexture = null;
            view.enabled = false;
        }
        if (image != null) image.texture = null;
        if (previewOutput != null) previewOutput.texture = null;
        if (target != null)
        {
            target.Release();
            Destroy(target);
        }
        if (lunarSky != null) Destroy(lunarSky);
        if (rig != null) Destroy(rig.gameObject);
    }

    // A small filled tag on a nameplate (HOST, READY): an anchored rect with centred dark text.
    private static Image PlateBadge(Transform plate, string label, Color color, out Text text)
    {
        Image badge = UITheme.NewImage("Badge " + label, plate, color, 3f);
        badge.raycastTarget = false;
        text = UITheme.NewText("Label", badge.transform, 12, UITheme.AccentInk, TextAnchor.MiddleCenter);
        UITheme.SetFont(text, UITheme.FontRole.Data);
        text.fontSize = 12;
        text.supportRichText = false;
        text.text = label;
        return badge;
    }
}
