using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using System.Collections.Generic;

// Local hangar studio. Four reusable pads, one camera/texture, no Player/Weapon NetworkBehaviours,
// no physics, no per-player cameras. Real drone shell/face/hat and display gun assets are reused.
// Cosmetic actions and quantized remote aim arrive via the authoritative lobby roster.
[DefaultExecutionOrder(-50)] // Pose the parent and mount before DroneHands and GunSatellites sample them.
public sealed class LobbyShowcase : MonoBehaviour
{
    private const int Layer = Layers.IconRender;
    private const float Spacing = 1.78f;
    private const float RootHeight = 1.08f;
    private const float JumpSpeed=LobbyShowcaseRules.JumpSpeed, JumpGravity=LobbyShowcaseRules.JumpGravity;
    private const float JumpDuration=2f*JumpSpeed/JumpGravity;
    private static readonly Vector3 Studio = new Vector3(0, 1200, 0);
    private readonly Slot[] slots = new Slot[LobbyShowcaseRules.PageSize];
    private readonly Slot[] remappedSlots=new Slot[LobbyShowcaseRules.PageSize];
    private readonly Button[] remappedPlates=new Button[LobbyShowcaseRules.PageSize];
    private readonly Text[] remappedCallsigns=new Text[LobbyShowcaseRules.PageSize];
    private readonly bool[] remapUsed=new bool[LobbyShowcaseRules.PageSize];
    private static readonly MaterialPropertyBlock ink = new MaterialPropertyBlock();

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
        public Renderer exhaustInk;
        public ParticleSystem launchMotes;
        public bool launchLit;
        public bool borrowed, homeReady;
        public Vector3 displayHome;
        public bool previousDemoShots;
        public Renderer padInk, ringInk;
        public Image plateAccent;
        public RectTransform hostCrown;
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
        public int jumpRevision,fireRevision,cheerRevision,stanceRevision;
        public bool ready, crouched, local, hatLocked, faceLocked, previewFiring;
        public float arrived, jumpAt = -100, shotAt = -100, cheerAt = -100, departingAt = -1, crouch;
        public Vector3 home, bodyPosition, bodyScale, headPosition, headScale, gunPosition;
        public Quaternion bodyRotation, gunRotation;
        // Another player's aim arrives quantized and a few times a second; the gun follows a
        // smoothed copy so it glides between updates instead of stepping.
        public Vector2 shownAim, shownAimVelocity;
        public Color color;
        public Color lastPadColor, lastRingColor;
        public float appliedStance = -1f;
        public Vector2 aim;
        public Bounds fitBounds, bodyFitBounds, weaponFitBounds;
        public bool weaponFitValid;
        public readonly Bounds[] weaponAimClusters=new Bounds[9];
        public readonly bool[] weaponAimValid=new bool[9];
        public Bounds neutralWeaponBounds;
        public Vector3 leadFromHome;
        public float leadFromScale;
        public float targetScale=1f,visualScale=1f,jumpTravel=1f,recoil;
        public Vector3 gunFitCenter;
        public float gunFitRadius, measuredScale=1f, departureScale=1f;
        public Vector3 departureOrigin;
        public bool pendingArrival;
        public bool bodyFitValid, spacingValid;
        public float leftClearance,rightClearance;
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
    // region's edge at extreme aims. Squad spacing still uses the full gun.
    private const float BodyMarginSide = .30f, BodyMarginTop = .18f;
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
    private float fitTangent=.5f;
    private bool formationTransition;
    private bool cameraLeading;
    private float cameraLeadAt, leadStartSize, leadTargetSize;
    private Vector2 leadStartCenter,leadTargetCenter;
    private bool fitCached;
    private Rect cachedRegion;
    private float cachedAspect,cachedTangent,cachedNear;
    private bool cachedOrtho,cachedPreview,cachedReduced;
    private int cachedInspection;
    private struct FitSnapshot
    {
        public bool visible, valid, arriving, departing, pending;
        public int actor,geometryRevision;
        public Bounds bounds, bodyBounds, weaponBounds;
        public Vector3 home, from, gunCenter;
        public float gunRadius;
        public bool bodyValid;
        public bool Same(FitSnapshot other) => visible==other.visible && valid==other.valid && arriving==other.arriving &&
            departing==other.departing && pending==other.pending && actor==other.actor && geometryRevision==other.geometryRevision && bounds.Equals(other.bounds) && home.Equals(other.home) && from.Equals(other.from) &&
            bodyValid==other.bodyValid && bodyBounds.Equals(other.bodyBounds) && weaponBounds.Equals(other.weaponBounds) && gunCenter.Equals(other.gunCenter) && gunRadius==other.gunRadius;
    }
    private readonly FitSnapshot[] cachedSlots=new FitSnapshot[LobbyShowcaseRules.PageSize];
    private readonly float[] formationCenters=new float[LobbyShowcaseRules.PageSize];
    private readonly Slot[] formationOrder=new Slot[LobbyShowcaseRules.PageSize];
    private readonly FitSnapshot[] formationKeys=new FitSnapshot[LobbyShowcaseRules.PageSize];
    private int formationCachedCount=-1;
    private float formationCachedAspect,formationCachedFov;
    private readonly float[] projectedExpansion=new float[LobbyShowcaseRules.PageSize];
    private Rect formationCachedRegion;
    private bool formationCachedOrtho;
    private readonly float[] formationLeft=new float[LobbyShowcaseRules.PageSize], formationRight=new float[LobbyShowcaseRules.PageSize];
    private bool handedOff;
    private const float RemoteAimSmoothing = .16f;
    private const float HandoffDuration = .65f, ArrivalDuration = .55f, DepartureDuration = .48f;
    private bool immersive;
    private Vector2 desiredCenter, frameCenter,appliedCenter;
    private float minimumFrameSize;
    private readonly List<Renderer> fitRenderers = new List<Renderer>(48);
    private readonly List<UnityEngine.EventSystems.RaycastResult> pointerHits=new List<UnityEngine.EventSystems.RaycastResult>(16);
    private UnityEngine.EventSystems.PointerEventData pointerEvent;
    private UnityEngine.EventSystems.EventSystem pointerSystem;
    private Material lunarSky;
    private Vector2 localAim;
    private float nextLocalShot, predictedCrouchUntil;
    private int predictedActor=-1,predictedStanceRevision;
    private bool mouseFireCaptured;
    private int touchFirePointer=int.MinValue,touchFireEvent=int.MinValue,touchAimFinger=int.MinValue;
    private Vector2 touchAim,touchAimStart;
    private bool touchAimMoved;
    private readonly BeamFade[] stageBeams=new BeamFade[12];
    private readonly float[] stageBeamTimes=new float[12];
    private int nextStageBeam;
    private RawImage previewOutput;
    private int previewHat=-1, previewFace=-1, previewGun=-1, inspectionPart;
    private float previewYaw;
    private bool previewHatLocked, previewFaceLocked;
    private FaceMood previewMood;
    private bool previewing, dockedPreview;
    public bool CanDockCosmetics=>sharedScene && immersive && Screen.width>=Screen.height*1.3f && localVisible;
    private float normalAspect;
    private int launchCount=-1;
    private bool launchSoundPlayed, launchEnginePlayed;
    private int activeLaunchSerial=-1;
    private AudioSource engineAudio;
    private Transform distantCraft;
    private Transform dish;
    private Quaternion dishRest;
    private float lastDrift;
    private Text launchCaption;
    private bool reducedLast;
    private int qualityLast=-1;
    private Quaternion cameraAngle = Quaternion.Euler(9f, 0f, 0f);
    private Quaternion avatarAngle=Quaternion.Euler(0,180,0), weaponAngle=Quaternion.identity;
    private Vector3 weaponOffset=new Vector3(-.031f,.556f,0), weaponScale=Vector3.one;
    private bool sharedScene,direct;
    public bool SharedScene=>sharedScene;
    private bool StageVisible=>image!=null && image.gameObject.activeInHierarchy && (direct || image.isActiveAndEnabled);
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

    public void Build(LobbyRoom source, RawImage output, RectTransform input)
    {
        stageStarted = Time.unscaledTime;
        room = source;
        outbreak = source.Setup != null && source.Setup.coop;
        image = output;
        inputRect = aimRect = navigationRect = input;
        rig = new GameObject("Squad hangar studio").transform;
        rig.SetParent(transform, false);
        rig.position = Studio;
        if(MenuScenery.TryTakeLobbyStage(this, out Camera menuCamera,out Vector3 floor,out Quaternion orientation,out Quaternion authoredAngle,
            out Quaternion modelAngle,out Vector3 offset,out Quaternion gunAngle,out Vector3 gunScale))
        {
            sharedScene=true;view=menuCamera;rig.SetPositionAndRotation(floor,orientation);
            handoffPosition = view.transform.position; handoffRotation = view.transform.rotation;
            cameraAngle=authoredAngle*Quaternion.Euler(7f,0f,0f);avatarAngle=modelAngle;weaponOffset=offset;weaponAngle=gunAngle;weaponScale=gunScale;
            view.cullingMask|=1<<Layer;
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

        if(!sharedScene)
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
            lunarSky = MapLook.CreateLobbyMoonSky(new Vector3(-.55f,.42f,-.7f), new Vector3(.35f,.12f,.94f).normalized);
            if (lunarSky != null)
            {
                view.gameObject.AddComponent<Skybox>().material = lunarSky;
                view.clearFlags = CameraClearFlags.Skybox;
            }
        }
        Color accent = outbreak ? new Color(.95f,.48f,.14f) : new Color(.12f,.91f,1f);
        Color deck = new Color(.19f,.21f,.24f), seams = new Color(.30f,.33f,.37f);
        if(!sharedScene)
        {
            var station=MenuStation.CreateSquadBackdrop(rig,Layer);
            dish=station.Find("Dish");
            if (dish!=null) dishRest=dish.localRotation;
            Part(PrimitiveType.Cube, "Lunar flight deck", rig, new Vector3(0,-.14f,5f), new Vector3(36,.24f,28), deck);
            for (int i=-4; i<=4; i++)
                Part(PrimitiveType.Cube, "Deck seam", rig, new Vector3(i*3f,-.012f,5f), new Vector3(.035f,.018f,28), seams);
            for (int i=0; i<5; i++)
                Part(PrimitiveType.Cube, "Cross seam", rig, new Vector3(0,-.01f,-4f+i*4f), new Vector3(32,.018f,.035f), seams);
            Part(PrimitiveType.Cube, "Departure rail", rig, new Vector3(0,.035f,4.3f), new Vector3(28,.06f,.13f), accent,true);
            gateLight = Part(PrimitiveType.Cube, "Launch status light", rig, new Vector3(0,.04f,3.7f), new Vector3(2.4f,.06f,.18f), accent,true).GetComponent<Renderer>();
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
            // Bounded, prebuilt propulsion visuals: two emissive meshes and one
            // ground ring per visible bay. No new cameras, lights or per-frame objects.
            slot.exhaust=Part(PrimitiveType.Sphere,"Launch exhaust",rig,Vector3.zero,Vector3.one,accent,true);
            slot.exhaustCore=Part(PrimitiveType.Sphere,"Launch core",rig,Vector3.zero,Vector3.one,Color.white,true);
            slot.exhaustInk=slot.exhaust.GetComponent<Renderer>();
            var trailObject=new GameObject("Exhaust trail",typeof(TrailRenderer));
            trailObject.layer=Layer;trailObject.transform.SetParent(slot.exhaustCore,false);
            slot.launchTrail=trailObject.GetComponent<TrailRenderer>();
            slot.launchTrail.sharedMaterial=DroneBody.GlowMaterial;
            slot.launchTrail.time=.22f;slot.launchTrail.minVertexDistance=.08f;
            slot.launchTrail.startWidth=.28f;slot.launchTrail.endWidth=0f;
            slot.launchTrail.shadowCastingMode=ShadowCastingMode.Off;slot.launchTrail.receiveShadows=false;
            slot.launchTrail.emitting=false;
            var moteObject=new GameObject("Launch energy motes",typeof(ParticleSystem));
            moteObject.layer=Layer;moteObject.transform.SetParent(rig,false);
            moteObject.transform.localRotation=Quaternion.Euler(90f,0f,0f);
            slot.launchMotes=moteObject.GetComponent<ParticleSystem>();
            slot.launchMotes.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=slot.launchMotes.main;
            main.playOnAwake=false;main.loop=true;main.maxParticles=24;
            main.simulationSpace=ParticleSystemSimulationSpace.World;
            main.startLifetime=.24f;main.startSpeed=2.8f;main.startSize=.035f;
            var shape=slot.launchMotes.shape;shape.shapeType=ParticleSystemShapeType.Cone;shape.angle=14f;shape.radius=.09f;
            var emission=slot.launchMotes.emission;emission.rateOverTime=42f;
            var particleRenderer=moteObject.GetComponent<ParticleSystemRenderer>();
            if(particleRenderer!=null)
            {particleRenderer.sharedMaterial=DroneBody.GlowMaterial;particleRenderer.shadowCastingMode=ShadowCastingMode.Off;particleRenderer.receiveShadows=false;}
            var wave=new GameObject("Launch shockwave",typeof(LineRenderer));
            wave.layer=Layer;wave.transform.SetParent(slot.pad,false);
            slot.shockwave=wave.GetComponent<LineRenderer>();
            slot.shockwave.sharedMaterial=DroneBody.GlowMaterial;slot.shockwave.useWorldSpace=false;
            slot.shockwave.loop=true;slot.shockwave.positionCount=32;slot.shockwave.widthMultiplier=.025f;
            slot.shockwave.shadowCastingMode=ShadowCastingMode.Off;slot.shockwave.receiveShadows=false;
            for(int p=0;p<32;p++)
            {
                float angle=p*Mathf.PI*2f/32;
                slot.shockwave.SetPosition(p,new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle)));
            }
            wave.transform.localPosition=Vector3.up*.15f;
            SetLaunchEffects(slot,0f,0f);
            slots[i] = slot;
            Button plate = UITheme.NewButton(inputRect, "", UITheme.ButtonStyle.Secondary, () => Inspect(System.Array.IndexOf(slots,slot)), 18, 44);
            nameplates[i] = plate;
            plate.gameObject.AddComponent<CanvasGroup>();
            slot.plateAccent = UITheme.NewImage("Callsign status", plate.transform, UITheme.Border, 2);
            slot.plateAccent.raycastTarget = false;
            var stripe = slot.plateAccent.rectTransform;
            stripe.anchorMin = new Vector2(0, .14f); stripe.anchorMax = new Vector2(0, .86f);
            stripe.pivot = new Vector2(0, .5f); stripe.anchoredPosition = new Vector2(3,0); stripe.sizeDelta = new Vector2(3,0);
            Text tag = plate.GetComponentInChildren<Text>();
            UITheme.SetFont(tag, UITheme.FontRole.Data);
            tag.supportRichText = false;
            tag.raycastTarget = false;
            tag.horizontalOverflow = HorizontalWrapMode.Wrap;
            tag.verticalOverflow = VerticalWrapMode.Truncate;
            tag.resizeTextForBestFit = true;
            tag.resizeTextMinSize = 11;
            tag.resizeTextMaxSize = 18;
            UITheme.AddCardIcon(plate, "crown", UITheme.Reward, true);
            slot.hostCrown = plate.transform.Find("Pictogram") as RectTransform;
            if (slot.hostCrown != null) slot.hostCrown.gameObject.SetActive(false);
            plate.gameObject.SetActive(false);
            callsigns[i] = tag;
        }
        engineAudio=GameSfx.NewLoop(rig.gameObject,GameSfx.ReactorStartup,10f);
        engineAudio.spatialBlend=0f;engineAudio.loop=false;engineAudio.volume=.035f;
        if(sharedScene)
        {
            distantCraft=new GameObject("Distant station shuttle").transform;
            distantCraft.SetParent(rig,false);
            Part(PrimitiveType.Capsule,"Shuttle hull",distantCraft,Vector3.zero,new Vector3(.24f,.7f,.25f),new Color(.57f,.65f,.71f));
            Part(PrimitiveType.Cube,"Shuttle wings",distantCraft,Vector3.zero,new Vector3(.9f,.05f,.27f),new Color(.26f,.34f,.40f));
            Part(PrimitiveType.Cube,"Shuttle engine",distantCraft,new Vector3(0,-.55f,0),new Vector3(.10f,.30f,.10f),accent,true);
            distantCraft.gameObject.SetActive(false);
        }
        launchCaption=UITheme.NewText("Launch sequence",inputRect,32,UITheme.AccentText,TextAnchor.MiddleCenter);
        UITheme.SetFont(launchCaption,UITheme.FontRole.Data);
        launchCaption.raycastTarget=false;
        launchCaption.gameObject.SetActive(false);
        if(!sharedScene) SetAspect(aspect);
        for(int i=0;i<stageBeams.Length;i++)
        {
            var go=new GameObject("Lobby display tracer",typeof(LineRenderer),typeof(BeamFade));
            go.layer=Layer;go.transform.SetParent(rig,false);
            stageBeams[i]=go.GetComponent<BeamFade>();stageBeams[i].enabled=false;stageBeams[i].Line.enabled=false;
        }
        hasStage = true;
    }

    public void SetComposition(float fraction, RectTransform interaction, bool fullScene, float rightEdge = 1f)
    {
        compositionRight = Mathf.Clamp01(rightEdge);
        composition = Mathf.Clamp(fraction, .15f, compositionRight);
        navigationRect = interaction;
        aimRect = fullScene ? interaction : inputRect;
        if (immersive != fullScene) { immersive = fullScene; textureBudget = -1; }
        Frame();
        visualDirty = true;
    }

    public void SetAspect(float value)
    {
        if (previewing) { normalAspect=Mathf.Clamp(value,1.1f,4f); if(!dockedPreview)value=2.9f; }
        value = Mathf.Clamp(value, 1.1f, 4f);
        if (view == null) return;
        bool wantDirect=sharedScene && immersive && (!previewing || dockedPreview);
        if (sharedScene)
            MenuScenery.ApplyLobbyCameraQuality(this, (Browser.IsBrowser || Application.isMobilePlatform) && GameSettings.Quality <= 0);
        if(wantDirect)
        {
            if (!handedOff)
            {
                handedOff = true;
                handoffAt = Time.unscaledTime;
            }
            direct=true;aspect=value;view.targetTexture=null;view.ResetAspect();view.enabled=true;
            image.texture=null;image.enabled=false;
            if(target!=null) {target.Release();Destroy(target);target=null;}
            textureBudget=-1;Frame();visualDirty=true;return;
        }
        direct=false;image.enabled=true;
        int budget = immersive ? (Browser.IsBrowser ? (GameSettings.Quality <= 0 ? 720 : 1080) : (GameSettings.Quality <= 0 ? 960 : 1440)) : LobbyTrafficRules.PreviewWidth(Browser.IsBrowser, GameSettings.Quality);
        if (target != null && textureBudget == budget && Mathf.Abs(value - aspect) < .025f)
        {if(previewOutput!=null) previewOutput.texture=target;return;}
        textureBudget = budget;
        aspect = value;
        // Fixed small render budget, independent of screen resolution or WebGL render scale.
        int height = Mathf.Clamp(Mathf.RoundToInt(budget / aspect), 128, immersive ? 720 : 480);
        int width = Mathf.Min(budget, Mathf.RoundToInt(height * aspect));
        var next = new RenderTexture(width, height, 16)
        {
            name = "Lobby squad preview", antiAliasing = 1, filterMode = FilterMode.Bilinear,
            useMipMap = false, autoGenerateMips = false
        };
        next.Create();
        view.targetTexture = next;
        view.aspect = (float)width / height;
        image.texture = next;
        if (previewOutput!=null) previewOutput.texture=next;
        if (target != null) { target.Release(); Destroy(target); }
        target = next;
        Frame();
        visualDirty = true;
    }

    // Fit the cached conservative renderer bounds in camera-plane coordinates, not fixed
    // pad spacing. Leave a dedicated lower band for controls and nameplates. Refit only on
    // roster/layout/cosmetic changes, never chase a live recoil or idle animation.
    // Docked Customize frames the local drone across all the screen right of the Customize panel,
    // as the main menu's Customize does, rather than only inside the roster column.
    private Rect DisplayRegion => dockedPreview ? Rect.MinMaxRect(Mathf.Clamp(dockedPreviewLeft+.02f,.30f,.60f),.14f,Mathf.Min(.975f,compositionRight-.025f),.94f)
        : previewing ? Rect.MinMaxRect(.08f,.06f,.92f,.94f) : immersive ? Rect.MinMaxRect(compositionRight-composition+.012f,count==1?.14f:.16f,compositionRight-.012f,.96f)
        : Rect.MinMaxRect(.045f,.15f,.955f,.92f);

    private void Measure(Slot slot)
    {
        slot.geometryRevision++;
        slot.fitValid = slot.bodyFitValid = slot.spacingValid = slot.weaponFitValid = false;
        slot.gunFitRadius=0f;slot.gunFitCenter=Vector3.zero;
        System.Array.Clear(slot.weaponAimValid,0,slot.weaponAimValid.Length);
        if (slot.avatar == null) return;
        slot.measuredScale=Mathf.Max(.01f,slot.targetScale);
        // Temporarily evaluate the standing pose, then restore the live pose before rendering.
        // Bounds are relative to the avatar origin and include the current cosmetic/formation scale.
        Quaternion rotation=slot.avatar.localRotation, bodyRot=slot.body.localRotation;
        Vector3 originalScale=slot.avatar.localScale;
        Vector3 bodyPos=slot.body.localPosition, bodyScale=slot.body.localScale;
        Vector3 headPos=slot.head.localPosition, headScale=slot.head.localScale;
        Vector3 gunPos=slot.gun!=null?slot.gun.localPosition:Vector3.zero;
        Quaternion gunRot=slot.gun!=null?slot.gun.localRotation:Quaternion.identity;
        try
        {
            slot.avatar.localScale=Vector3.one*slot.measuredScale;
            slot.avatar.localRotation=avatarAngle;
            slot.body.localPosition=slot.bodyPosition; slot.body.localScale=slot.bodyScale; slot.body.localRotation=slot.bodyRotation;
            slot.head.localPosition=slot.headPosition; slot.head.localScale=slot.headScale;
            if (slot.gun!=null) { slot.gun.localPosition=slot.gunPosition; slot.gun.localRotation=slot.gunRotation; }
            Bounds mountBounds=default;bool hasMountBounds=false;
            Vector3 gunPivot=slot.gun!=null?rig.InverseTransformPoint(slot.gun.position)-slot.avatar.localPosition:Vector3.zero;
            fitRenderers.Clear();
            slot.avatar.GetComponentsInChildren<Renderer>(true,fitRenderers);
            foreach (Renderer r in fitRenderers)
            {
                if (r == null || r.forceRenderingOff || !(r is MeshRenderer || r is SkinnedMeshRenderer)
                    || (slot.shell != null && slot.shell.IsJetEffect(r))) continue;
                bool gunPart=slot.gun!=null && r.transform.IsChildOf(slot.gun);
                if (!r.enabled && !gunPart) continue;
                bool visible=true;
                for (Transform t=r.transform;t!=null&&t!=slot.avatar;t=t.parent)
                    if (!t.gameObject.activeSelf) { visible=false; break; }
                if (!visible) continue;
                // Companion pieces sample the animated mount in LateUpdate. Their old pose
                // must not influence a newly measured static framing volume.
                if ((slot.hands!=null && r.transform.IsChildOf(slot.hands.transform)) ||
                    (slot.satellites!=null && r.transform.IsChildOf(slot.satellites.transform))) continue;
                string n = r.name.ToLowerInvariant();
                if (n.Contains("flame") || n.Contains("spark") || n.Contains("glow") || n.Contains("flash")) continue;
                Bounds mesh=r.localBounds;
                Matrix4x4 matrix=rig.worldToLocalMatrix*r.localToWorldMatrix;
                Vector3 center=matrix.MultiplyPoint3x4(mesh.center)-slot.avatar.localPosition;
                Vector3 e=mesh.extents;
                Vector3 x=matrix.MultiplyVector(new Vector3(e.x,0,0)),y=matrix.MultiplyVector(new Vector3(0,e.y,0)),z=matrix.MultiplyVector(new Vector3(0,0,e.z));
                Vector3 ext=new Vector3(Mathf.Abs(x.x)+Mathf.Abs(y.x)+Mathf.Abs(z.x),Mathf.Abs(x.y)+Mathf.Abs(y.y)+Mathf.Abs(z.y),Mathf.Abs(x.z)+Mathf.Abs(y.z)+Mathf.Abs(z.z));
                Bounds b=new Bounds(center,ext*2f);
                if (gunPart)
                {
                    // Bound the entire weapon about its mount: aim, recoil, and the hidden
                    // sniper barrel replaced by satellites all retain space. Add clearance
                    // for the floating hands and satellites independently of their live pose.
                    for(int corner=0;corner<8;corner++)
                    {
                        Vector3 local=mesh.center+Vector3.Scale(mesh.extents,new Vector3((corner&1)==0?-1:1,(corner&2)==0?-1:1,(corner&4)==0?-1:1));
                        Vector3 localPoint=slot.gun.InverseTransformPoint(r.transform.TransformPoint(local));
                        if(hasMountBounds) mountBounds.Encapsulate(localPoint);else {mountBounds=new Bounds(localPoint,Vector3.zero);hasMountBounds=true;}
                    }
                    continue;
                }
                if (slot.fitValid) slot.fitBounds.Encapsulate(b);
                else { slot.fitBounds = b; slot.fitValid = true; }
            }
            slot.bodyFitValid=slot.fitValid;slot.bodyFitBounds=slot.fitBounds;
            if(slot.gun!=null&&hasMountBounds)
            {
                if(slot.hands!=null&&slot.hands.TryDisplayBounds(slot.gun,out Bounds hands)) mountBounds.Encapsulate(hands);
                if(slot.satellites!=null&&slot.satellites.TryDisplayBounds(slot.gun,out Bounds satellites)) mountBounds.Encapsulate(satellites);
                // Fit the limited aim arc instead of a full sphere around a long barrel.
                Matrix4x4 neutral=rig.worldToLocalMatrix*slot.gun.localToWorldMatrix;
                Vector3 mountScale=slot.gun.localScale;
                Quaternion mountRotation=slot.gun.localRotation;
                Matrix4x4 parentMatrix=rig.worldToLocalMatrix*slot.gun.parent.localToWorldMatrix;
                float reach=0f;
                for(int corner=0;corner<8;corner++)
                {
                    Vector3 p=mountBounds.center+Vector3.Scale(mountBounds.extents,new Vector3((corner&1)==0?-1:1,(corner&2)==0?-1:1,(corner&4)==0?-1:1));
                    Vector3 neutralPoint=neutral.MultiplyPoint3x4(p)-slot.avatar.localPosition;
                    reach=Mathf.Max(reach,(neutralPoint-gunPivot).magnitude);
                    if(corner==0) slot.neutralWeaponBounds=new Bounds(neutralPoint,Vector3.zero);
                    else slot.neutralWeaponBounds.Encapsulate(neutralPoint);
                    // Keep separate directional clusters. A single union box invents a
                    // far corner which no gun orientation can actually occupy.
                    for(int yaw=-55;yaw<=55;yaw+=10)
                    for(int pitch=-45;pitch<=35;pitch+=10)
                    {
                        Vector3 point=parentMatrix.MultiplyPoint3x4(slot.gun.localPosition+mountRotation*Quaternion.Euler(pitch,yaw,0)*Vector3.Scale(mountScale,p))-slot.avatar.localPosition;
                        int cluster=Mathf.Clamp((yaw+55)/40,0,2)*3+Mathf.Clamp((pitch+45)/30,0,2);
                        if(slot.weaponAimValid[cluster]) slot.weaponAimClusters[cluster].Encapsulate(point);
                        else {slot.weaponAimClusters[cluster]=new Bounds(point,Vector3.zero);slot.weaponAimValid[cluster]=true;}
                    }
                }
                for(int i=0;i<slot.weaponAimClusters.Length;i++)
                {
                    if(!slot.weaponAimValid[i]) continue;
                    Bounds cluster=slot.weaponAimClusters[i];
                    cluster.Expand(2f*(reach*.18f+.015f));
                    slot.weaponAimClusters[i]=cluster;
                    if(slot.weaponFitValid) slot.weaponFitBounds.Encapsulate(cluster);
                    else {slot.weaponFitBounds=cluster;slot.weaponFitValid=true;}
                }
                slot.gunFitRadius=reach;slot.gunFitCenter=gunPivot;
                if(slot.fitValid) slot.fitBounds.Encapsulate(slot.weaponFitBounds);
                else {slot.fitBounds=slot.weaponFitBounds;slot.fitValid=true;}
            }
        }
        finally
        {
            slot.avatar.localScale=originalScale;
            slot.avatar.localRotation=rotation;
            slot.body.localPosition=bodyPos; slot.body.localScale=bodyScale; slot.body.localRotation=bodyRot;
            slot.head.localPosition=headPos; slot.head.localScale=headScale;
            if (slot.gun!=null) { slot.gun.localPosition=gunPos; slot.gun.localRotation=gunRot; }
        }
    }

    // The squad only yaws a few degrees around its formation heading. Reserve a full
    // rotation envelope exclusively for the interactive customization preview.
    private Bounds MotionEnvelope(Slot slot, Bounds b, bool fullTurn, bool spacing=false)
    {
        if(fullTurn)
        {
            float radius=LobbyPresentationRules.SweptRadius(b.center.x,b.center.z,b.extents.x,b.extents.z);
            float fullRoll=.21f*Mathf.Max(Mathf.Abs(b.min.y),Mathf.Abs(b.max.y))+.023f*radius;
            float fullRollY=.21f*radius+.023f*Mathf.Max(Mathf.Abs(b.min.y),Mathf.Abs(b.max.y));
            return new Bounds(new Vector3(0,b.center.y,0),new Vector3(2*(radius+fullRoll),b.size.y+2*fullRollY,2*(radius+fullRoll)));
        }
        float yaw=Mathf.Clamp(slot.home.x*6f,-22f,22f);
        float previousYaw=Mathf.Clamp(slot.displayHome.x*6f,-22f,22f);
        float lo=spacing?-26f:Mathf.Min(0f,Mathf.Min(yaw,previousYaw))-4f;
        float hi=spacing?26f:Mathf.Max(0f,Mathf.Max(yaw,previousYaw))+4f;
        float minX=float.PositiveInfinity,maxX=float.NegativeInfinity,minZ=float.PositiveInfinity,maxZ=float.NegativeInfinity;
        for(int i=0;i<4;i++)
        {
            float x=(i&1)==0?b.min.x:b.max.x,z=(i&2)==0?b.min.z:b.max.z;
            LobbyPresentationRules.YawRange(x,z,lo,hi,out float left,out float right);
            LobbyPresentationRules.YawRange(z,-x,lo,hi,out float near,out float far);
            minX=Mathf.Min(minX,left);maxX=Mathf.Max(maxX,right);
            minZ=Mathf.Min(minZ,near);maxZ=Mathf.Max(maxZ,far);
        }
        // The celebration rolls by up to twelve degrees; bound the displacement
        // from that roll rather than fitting the animated pose.
        float maxY=Mathf.Max(Mathf.Abs(b.min.y),Mathf.Abs(b.max.y));
        float maxXAbs=Mathf.Max(Mathf.Abs(minX),Mathf.Abs(maxX));
        float roll=.21f*maxY+.023f*maxXAbs;
        float rollY=.21f*maxXAbs+.023f*maxY;
        Bounds result=new Bounds();
        result.SetMinMax(new Vector3(minX-roll,b.min.y-rollY,minZ-roll),new Vector3(maxX+roll,b.max.y+rollY,maxZ+roll));
        return result;
    }

    private void CompactFormation()
    {
        if (view==null || !immersive || count<=1) {formationCachedCount=-1;return;}
        Rect region=DisplayRegion;
        bool changed=formationCachedCount!=count||formationCachedAspect!=view.aspect||formationCachedFov!=view.fieldOfView||!formationCachedRegion.Equals(region)||formationCachedOrtho!=view.orthographic;
        for(int i=0;i<count;i++)
        {
            Slot slot=slots[i];
            formationOrder[slot.formation]=slot;
            if(slot.actor<0) slot.home.z=1.10f;
            var key=new FitSnapshot{actor=slot.actor,geometryRevision=slot.geometryRevision,valid=slot.fitValid,departing=slot.departingAt>=0f,bodyValid=slot.bodyFitValid,bodyBounds=slot.bodyFitBounds,weaponBounds=slot.weaponFitBounds,gunCenter=slot.gunFitCenter,gunRadius=slot.gunFitRadius,home=new Vector3(0,slot.home.y,slot.home.z)};
            if(!key.Same(formationKeys[slot.formation])) changed=true;
            formationKeys[slot.formation]=key;
            if(slot.actor>=0 && slot.fitValid)
            {
                if(!slot.spacingValid)
                {
                    float left=.72f,right=.72f;
                    if(slot.bodyFitValid)
                    {
                        Bounds body=MotionEnvelope(slot,slot.bodyFitBounds,false,true);
                        left=Mathf.Max(left,-body.min.x);right=Mathf.Max(right,body.max.x);
                    }
                    if(slot.gunFitRadius>0f)
                    {
                        Bounds weapon=MotionEnvelope(slot,slot.neutralWeaponBounds,false,true);
                        left=Mathf.Max(left,-weapon.min.x);right=Mathf.Max(right,weapon.max.x);
                    }
                    slot.leftClearance=left;slot.rightClearance=right;slot.spacingValid=true;
                }
                formationLeft[slot.formation]=slot.leftClearance;
                formationRight[slot.formation]=slot.rightClearance;
            }
            else formationLeft[slot.formation]=formationRight[slot.formation]=.64f;
        }
        if(changed && !previewing)
        {
            formationCachedCount=count;formationCachedAspect=view.aspect;formationCachedFov=view.fieldOfView;formationCachedRegion=region;formationCachedOrtho=view.orthographic;
            formationCenters[0]=0;
            for(int i=1;i<count;i++)
                formationCenters[i]=formationCenters[i-1]+Mathf.Max(Spacing-.38f,formationRight[i-1]+formationLeft[i]+.10f);
            RefineProjectedFormation(region);
        }
        else if(formationCachedCount!=count)
        {
            formationCachedCount=-1;
            formationCenters[0]=0;
            for(int i=1;i<count;i++) formationCenters[i]=formationCenters[i-1]+Mathf.Max(Spacing-.38f,formationRight[i-1]+formationLeft[i]+.10f);
        }
        if(previewing) formationCachedCount=-1;
        float middle=(formationCenters[0]+formationCenters[count-1])*.5f;
        for(int i=0;i<count;i++)
        {
            Slot slot=slots[i];
            slot.home.x=formationCenters[slot.formation]-middle;
            if(slot.actor<0) slot.home.z=1.10f;
            if(!slot.homeReady) {slot.displayHome=slot.home;slot.homeReady=true;}
            if(slot.actor<0) slot.pad.localPosition=new Vector3(slot.displayHome.x,0,slot.displayHome.z);
        }
    }

    private void SetFormationTargets()
    {
        float middle=(formationCenters[0]+formationCenters[count-1])*.5f;
        for(int i=0;i<count;i++) formationOrder[i].home.x=formationCenters[i]-middle;
    }

    private void ProjectAvatarInterval(Slot slot,Vector3 forward,float distance,float cameraX,float tangent,out float left,out float right)
    {
        float low=float.PositiveInfinity,high=float.NegativeInfinity;
        void Project(Bounds b,float radius)
        {
            for(int i=0;i<8;i++)
            {
                Vector3 p=slot.home+b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
                float x=p.x-cameraX,z=distance+Vector3.Dot(p,forward);
                float a,bx;
                if(view.orthographic) {a=.5f+(x-radius)/(2f*distance*tangent);bx=.5f+(x+radius)/(2f*distance*tangent);}
                else if(radius>0f) LobbyPresentationRules.ProjectSphere(x,z,radius,tangent,out a,out bx);
                else a=bx=.5f+x/(2f*Mathf.Max(.01f,z)*tangent);
                low=Mathf.Min(low,a);high=Mathf.Max(high,bx);
            }
        }
        if(slot.bodyFitValid) Project(MotionEnvelope(slot,slot.bodyFitBounds,false),0f);
        if(slot.weaponFitValid) Project(MotionEnvelope(slot,slot.neutralWeaponBounds,false),0f);
        left=low;right=high;
    }

    private void RefineProjectedFormation(Rect region)
    {
        // A bounded, cached refinement on changes to geometry/viewport only. Fit the
        // candidate squad, then expand only the gaps whose projected silhouettes overlap.
        var oldX=fitX;var oldY=fitY;float oldTangent=fitTangent;
        Vector3 up=cameraAngle*Vector3.up,forward=cameraAngle*Vector3.forward;
        fitTangent=Mathf.Max(.1f,Mathf.Tan(view.fieldOfView*Mathf.Deg2Rad*.5f));
        float tangent=fitTangent*view.aspect;
        System.Array.Clear(projectedExpansion,0,projectedExpansion.Length);
        for(int pass=0;pass<5;pass++)
        {
            SetFormationTargets();
            fitX=new LobbyPresentationRules.PerspectiveAxis(region.xMin,region.xMax,tangent);
            fitY=new LobbyPresentationRules.PerspectiveAxis(region.yMin,region.yMax,fitTangent);
            float near=float.PositiveInfinity;
            for(int i=0;i<count;i++)
            {
                Slot slot=formationOrder[i];
                if(slot.actor>=0&&slot.fitValid&&slot.departingAt<0f)
                    AddAvatarFit(slot,slot.home,up,forward,ref near);
                if(slot.actor<0||!immersive) AddFitBox(new Bounds(new Vector3(0,-RootHeight+.08f,0),slot.actor<0?new Vector3(1.28f,.20f,1.18f):new Vector3(1.83f,.18f,1.65f)),slot.home,up,forward,ref near);
            }
            float distance=Mathf.Max(.85f/fitTangent,Mathf.Max(fitX.MinimumDistance,fitY.MinimumDistance));
            if(!view.orthographic) distance=Mathf.Max(distance,view.nearClipPlane-near+.12f);
            distance*=1.035f;
            float cameraX=fitX.Center(distance),lastRight=float.NegativeInfinity;
            int last=-1;bool adjusted=false;
            // Read all intervals from the current candidate before mutating centers.
            for(int i=0;i<count;i++)
            {
                Slot slot=formationOrder[i];
                if(slot.actor<0||!slot.fitValid||slot.departingAt>=0f) continue;
                ProjectAvatarInterval(slot,forward,distance,cameraX,tangent,out float left,out float right);
                if(last>=0)
                {
                    float depth=view.orthographic?distance:distance+Mathf.Max(Vector3.Dot(slot.home,forward),Vector3.Dot(formationOrder[last].home,forward));
                    float correction=LobbyPresentationRules.ProjectedGapAdjustment(lastRight,left,.008f,depth,tangent);
                    // Avoid an ever-wider composition on narrow screens or unusually
                    // oversized cosmetics. Fit remains safe even if a slight overlap is unavoidable.
                    correction=Mathf.Min(correction,Mathf.Max(0f,1.10f-projectedExpansion[i]));
                    if(correction>.01f)
                    {
                        projectedExpansion[i]+=correction;
                        for(int j=i;j<count;j++) formationCenters[j]+=correction;
                        adjusted=true;
                    }
                }
                last=i;lastRight=right;
            }
            if(!adjusted) break;
        }
        fitX=oldX;fitY=oldY;fitTangent=oldTangent;
    }

    private void AddFitBox(Bounds b,Vector3 home,Vector3 up,Vector3 forward,ref float nearDepth)
    {
        for(int i=0;i<8;i++)
        {
            Vector3 p=home+b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
            float depth=Vector3.Dot(p,forward);
            nearDepth=Mathf.Min(nearDepth,depth);
            float z=view.orthographic?0f:depth;
            fitX.Add(p.x,z);fitY.Add(Vector3.Dot(p,up),z);
        }
    }

    private static Bounds WithBodyMargin(Bounds b)
    {
        b.SetMinMax(b.min-new Vector3(BodyMarginSide,0f,BodyMarginSide),b.max+new Vector3(BodyMarginSide,BodyMarginTop,BodyMarginSide));
        return b;
    }

    private void AddAvatarFit(Slot slot,Vector3 home,Vector3 up,Vector3 forward,ref float nearDepth,float scale=1f)
    {
        bool fullTurn=previewing&&slot.local;
        if(slot.bodyFitValid)
        {
            Bounds body=MotionEnvelope(slot,BodyFraming?WithBodyMargin(slot.bodyFitBounds):slot.bodyFitBounds,fullTurn,slot.departingAt>=0f);
            body=new Bounds(body.center*scale,body.size*scale);
            body.SetMinMax(body.min-new Vector3(.025f,.10f,.025f),body.max+new Vector3(.025f,.065f,.025f));
            AddFitBox(body,home,up,forward,ref nearDepth);
        }
        if(slot.weaponFitValid&&!BodyFraming)
        {
            for(int i=0;i<slot.weaponAimClusters.Length;i++)
            {
                if(!slot.weaponAimValid[i]) continue;
                Bounds weapon=MotionEnvelope(slot,slot.weaponAimClusters[i],fullTurn,slot.departingAt>=0f);
                weapon=new Bounds(weapon.center*scale,weapon.size*scale);
                weapon.SetMinMax(weapon.min-new Vector3(.015f,.18f,.015f),weapon.max+new Vector3(.015f,.07f,.015f));
                AddFitBox(weapon,home,up,forward,ref nearDepth);
            }
        }
    }

    private bool FitChanged(Rect region,float tangent,bool reduced)
    {
        bool changed=!fitCached||!framed||!cachedRegion.Equals(region)||cachedAspect!=view.aspect||cachedTangent!=tangent||
            cachedNear!=view.nearClipPlane||cachedOrtho!=view.orthographic||cachedPreview!=previewing||cachedInspection!=inspectionPart||cachedReduced!=reduced;
        cachedRegion=region;cachedAspect=view.aspect;cachedTangent=tangent;cachedNear=view.nearClipPlane;cachedOrtho=view.orthographic;
        cachedPreview=previewing;cachedInspection=inspectionPart;cachedReduced=reduced;
        for(int i=0;i<slots.Length;i++)
        {
            Slot slot=slots[i];
            FitSnapshot next=default;
            if(slot!=null && slot.pad.gameObject.activeSelf && (!previewing||slot.local))
            {
                next.visible=true;next.valid=slot.fitValid;next.actor=slot.actor;next.geometryRevision=slot.geometryRevision;next.bounds=slot.fitBounds;next.home=slot.home;
                next.bodyValid=slot.bodyFitValid;next.bodyBounds=slot.bodyFitBounds;next.weaponBounds=slot.weaponFitBounds;next.gunCenter=slot.gunFitCenter;next.gunRadius=slot.gunFitRadius;
                next.from=!reduced&&(slot.displayHome-slot.home).sqrMagnitude>.0004f?slot.displayHome:slot.home;
                next.arriving=!reduced&&slot.actor>=0&&!slot.borrowed&&Time.unscaledTime-slot.arrived<ArrivalDuration;
                next.departing=!reduced&&slot.departingAt>=0f;next.pending=slot.pendingArrival;
            }
            if(!next.Same(cachedSlots[i])) changed=true;
            cachedSlots[i]=next;
        }
        fitCached=true;
        return changed;
    }

    private void AddFormationFit(bool currentOnly,Vector3 up,Vector3 forward,ref float nearDepth)
    {
        bool reduced=GameSettings.ReducedMotion;
        foreach(Slot slot in slots)
        {
            if(slot==null || !slot.pad.gameObject.activeSelf || (previewing&&!slot.local) || (currentOnly&&slot.pendingArrival)) continue;
            bool empty=slot.actor<0;
            if(!empty&&!slot.fitValid) continue;
            Bounds emptyBounds=new Bounds(new Vector3(0,-RootHeight+.10f,0),new Vector3(1.28f,.20f,1.18f));
            Bounds padBounds=new Bounds(new Vector3(0,-RootHeight+.08f,0),new Vector3(1.83f,.18f,1.65f));
            if(!empty&&!reduced&&slot.departingAt>=0f)
            {
                // Translation and shrinking are both affine in lift: the endpoints
                // enclose every point along the exit, without fitting a full-size high drone.
                float initial=slot.departureScale/slot.measuredScale;
                AddAvatarFit(slot,slot.departureOrigin,up,forward,ref nearDepth,initial);
                AddAvatarFit(slot,slot.departureOrigin+new Vector3(0,LobbyPresentationRules.DepartureHeight,LobbyPresentationRules.DepartureDepth),up,forward,ref nearDepth,LobbyPresentationRules.DepartureFinalScale/slot.measuredScale);
                if(!previewing) AddFitBox(padBounds,slot.displayHome,up,forward,ref nearDepth);
                if(!currentOnly) formationTransition=true;
                continue;
            }
            Vector3 home=currentOnly?slot.displayHome:slot.home;
            if(empty) AddFitBox(emptyBounds,home,up,forward,ref nearDepth);
            else AddAvatarFit(slot,home,up,forward,ref nearDepth,currentOnly?Mathf.Max(.001f,slot.avatar.localScale.x/slot.measuredScale):1f);
            if(!empty&&!previewing&&!immersive) AddFitBox(padBounds,home,up,forward,ref nearDepth);
            if(!currentOnly&&!reduced&&((slot.displayHome-slot.home).sqrMagnitude>.0004f||(!empty&&Mathf.Abs(slot.visualScale-slot.targetScale)>.002f)))
            {
                formationTransition=true;
                if(empty) AddFitBox(emptyBounds,slot.displayHome,up,forward,ref nearDepth);
                else AddAvatarFit(slot,slot.displayHome,up,forward,ref nearDepth,Mathf.Max(1f,slot.avatar.localScale.x/slot.measuredScale));
                if(!empty&&!previewing&&!immersive) AddFitBox(padBounds,slot.displayHome,up,forward,ref nearDepth);
            }
            if(!empty&&!reduced&&!slot.borrowed&&(slot.pendingArrival||Time.unscaledTime-slot.arrived<ArrivalDuration))
            {
                if(!currentOnly) formationTransition=true;
                AddAvatarFit(slot,home+new Vector3(0,.16f,.10f),up,forward,ref nearDepth);
                if(!currentOnly) AddAvatarFit(slot,slot.displayHome+new Vector3(0,.16f,.10f),up,forward,ref nearDepth);
            }
        }
        if(float.IsInfinity(nearDepth))
            AddFitBox(new Bounds(new Vector3(0,1.2f,0),new Vector3(2.6f,2.5f,1.4f)),Vector3.zero,up,forward,ref nearDepth);
    }

    private void SetPendingArrival(Slot slot,bool pending,bool reveal=true)
    {
        if(slot.pendingArrival==pending) return;
        slot.pendingArrival=pending;
        foreach(Renderer renderer in slot.pad.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff=pending;
        if(slot.avatar!=null && (pending||reveal)) slot.avatar.gameObject.SetActive(!pending);
        if(!pending&&reveal)
        {
            slot.arrived=Time.unscaledTime;
            if(slot.avatar!=null&&!slot.borrowed)
            {
                slot.displayHome=slot.home;
                slot.pad.localPosition=new Vector3(slot.home.x,0f,slot.home.z);
                bool motion=!GameSettings.ReducedMotion;
                slot.avatar.localPosition=slot.home+(motion?new Vector3(0,.16f,.10f):Vector3.zero);
                slot.avatar.localScale=Vector3.one*slot.visualScale*(motion?.68f:1f);
            }
        }
        visualDirty=true;
    }

    private void FinishCameraLead()
    {
        cameraLeading=false;
        foreach(Slot slot in slots) if(slot!=null&&slot.pendingArrival) SetPendingArrival(slot,false);
        fitCached=false;
    }

    private void BeginDeparture(Slot slot)
    {
        if(slot.departingAt>=0f) return;
        slot.departureOrigin=slot.avatar.localPosition;
        slot.departureScale=slot.avatar.localScale.x;
        slot.departingAt=Time.unscaledTime;
    }

    private void Frame()
    {
        if (view==null) return;
        Rect region=DisplayRegion;
        bool reduced=GameSettings.ReducedMotion;
        if((reduced||previewing||deploymentAt>=0f)&&cameraLeading) FinishCameraLead();
        if(!previewing&&deploymentAt<0f) CompactFormation();
        float tangent=Mathf.Max(.1f,Mathf.Tan(view.fieldOfView*Mathf.Deg2Rad*.5f));
        if(!FitChanged(region,tangent,reduced)) return;
        Vector3 up=cameraAngle*Vector3.up,forward=cameraAngle*Vector3.forward;
        fitTangent=tangent;
        fitX=new LobbyPresentationRules.PerspectiveAxis(region.xMin,region.xMax,fitTangent*view.aspect);
        fitY=new LobbyPresentationRules.PerspectiveAxis(region.yMin,region.yMax,fitTangent);
        float nearDepth=float.PositiveInfinity;
        formationTransition=false;
        AddFormationFit(false,up,forward,ref nearDepth);
        float distance=Mathf.Max(fitX.MinimumDistance,fitY.MinimumDistance);
        if(!view.orthographic) distance=Mathf.Max(distance,view.nearClipPlane-nearDepth+.12f);
        // A small breathing margin; the frustum fit already includes the safe viewport.
        minimumFrameSize=Mathf.Max(.65f/fitTangent,distance)*fitTangent;
        distance=Mathf.Max(.65f/fitTangent,distance)*1.025f;
        if(immersive&&!previewing)
        {
            Slot hero=LocalSlot();
            if(hero==null) foreach(Slot slot in slots) if(slot.actor>=0&&slot.fitValid&&!slot.pendingArrival){hero=slot;break;}
            if(hero!=null&&hero.bodyFitValid)
            {
                Bounds b=hero.bodyFitBounds;
                float projectedHeight=2f*(Mathf.Abs(up.y)*b.extents.y+Mathf.Abs(up.z)*b.extents.z);
                float preferred=LobbyPresentationRules.PreferredHeroDistance(projectedHeight,view.orthographic?0f:Vector3.Dot(hero.home+b.center,forward),fitTangent,region.height,count);
                distance=Mathf.Max(distance,preferred);
            }
        }
        desiredSize=distance*fitTangent;
        desiredCenter=new Vector2(fitX.Center(distance),fitY.Center(distance));
        if(dockedPreview&&inspectionPart==0)
        {
            // Hold the framing while it still fits; a taller hat (or a larger fit) widens it once.
            Slot local=LocalSlot();
            bool measured=local!=null&&local.bodyFitValid&&local.departingAt<0f&&Time.unscaledTime-local.arrived>=ArrivalDuration;
            if(previewFrameLocked&&previewLockedRegion.Equals(region)&&desiredSize<=previewLockedSize+.001f) {desiredSize=previewLockedSize;desiredCenter=previewLockedCenter;minimumFrameSize=Mathf.Min(minimumFrameSize,desiredSize);}
            else if(measured) {previewFrameLocked=true;previewLockedRegion=region;previewLockedSize=desiredSize;previewLockedCenter=desiredCenter;}
        }
        if(previewing&&inspectionPart>0)
        {
            desiredSize*=.72f;
            float closeDistance=desiredSize/fitTangent;
            desiredCenter=new Vector2(fitX.Center(closeDistance),fitY.Center(closeDistance)+(inspectionPart==3?-.18f:.40f));
        }
        bool pending=false;
        foreach(Slot slot in slots) if(slot!=null&&slot.pendingArrival) {pending=true;break;}
        if(!framed){frameSize=desiredSize;frameCenter=desiredCenter;framed=true;}
        if(pending&&!reduced&&!previewing&&deploymentAt<0f)
        {
            // Rebase only when the destination materially changes. A single eased
            // timeline drives the current camera, existing avatars, and arrival reveal.
            if(!cameraLeading||Mathf.Abs(leadTargetSize-desiredSize)>.035f||(leadTargetCenter-desiredCenter).sqrMagnitude>.0025f)
            {
                leadStartSize=frameSize;leadStartCenter=appliedCenter;
                leadTargetSize=desiredSize;leadTargetCenter=desiredCenter;
                cameraLeadAt=Time.unscaledTime;
                foreach(Slot slot in slots)
                {
                    slot.leadFromHome=slot.displayHome;
                    slot.leadFromScale=slot.visualScale;
                }
            }
            cameraLeading=true;
        }
        else
        {
            if(pending||cameraLeading) FinishCameraLead();
            if(reduced||!framed||previewing&&inspectionPart==0) frameSize=Mathf.Max(frameSize,desiredSize);
        }
        ApplyFrame();
    }

    private void ApplyFrame()
    {
        Vector3 up=cameraAngle*Vector3.up,forward=cameraAngle*Vector3.forward;
        // During joins, departures and jumps, protect the current displayed pose,
        // rather than snapping to the worst future pose. No renderer remeasurement.
        var horizontal=fitX;var vertical=fitY;
        if(!previewing&&deploymentAt<0f&&(cameraLeading||formationTransition||HasActiveJump()))
        {
            Rect region=DisplayRegion;
            // The top of the stage is available for a brief interactive jump.
            if(HasActiveJump()) region.yMax=.985f;
            var targetX=fitX;var targetY=fitY;
            fitX=new LobbyPresentationRules.PerspectiveAxis(region.xMin,region.xMax,fitTangent*view.aspect);
            fitY=new LobbyPresentationRules.PerspectiveAxis(region.yMin,region.yMax,fitTangent);
            float near=float.PositiveInfinity;
            AddCurrentMotionFit(up,forward,ref near);
            horizontal=fitX;vertical=fitY;fitX=targetX;fitY=targetY;
            float safe=Mathf.Max(horizontal.MinimumDistance,vertical.MinimumDistance);
            if(!view.orthographic&&!float.IsInfinity(near)) safe=Mathf.Max(safe,view.nearClipPlane-near+.08f);
            frameSize=Mathf.Max(frameSize,safe*fitTangent);
        }
        else if(!previewing||inspectionPart==0)
            frameSize=Mathf.Max(frameSize,minimumFrameSize);
        if(view.orthographic) view.orthographicSize=frameSize;
        float fitDistance=frameSize/fitTangent;
        float distance=view.orthographic?10f:fitDistance;
        float x=frameCenter.x,y=frameCenter.y;
        if(!GameSettings.ReducedMotion&&!previewing&&!cameraLeading&&launchCount<0) x+=lastDrift;
        if((!previewing||inspectionPart==0)&&!(dockedPreview&&previewFrameLocked))
        {
            // Easing the center cannot clip a corner during a roster/layout transition.
            x=horizontal.ClampCenter(x,fitDistance);y=vertical.ClampCenter(y,fitDistance);
        }
        appliedCenter=new Vector2(x,y);
        Vector3 position=rig.TransformPoint(Vector3.right*x+up*y-forward*distance);
         Quaternion rotation = rig.rotation*cameraAngle;
        if(count>1) handoffAt=-1f;
        if (direct && handoffAt >= 0f && !GameSettings.ReducedMotion && !previewing)
        {
            float t = Mathf.Clamp01((Time.unscaledTime-handoffAt)/HandoffDuration);
            float eased = Mathf.SmoothStep(0f,1f,t);
            position = Vector3.Lerp(handoffPosition,position,eased);
            rotation = Quaternion.Slerp(handoffRotation,rotation,eased);
            if (t >= 1f) handoffAt = -1f;
        }
        else if (GameSettings.ReducedMotion) handoffAt = -1f;
        view.transform.SetPositionAndRotation(position,rotation);
    }

    private bool HasActiveJump()
    {
        float now=Time.unscaledTime;
        foreach(Slot slot in slots)
            if(slot!=null&&slot.actor>=0&&!slot.pendingArrival&&slot.avatar!=null&&slot.avatar.gameObject.activeInHierarchy&&now-slot.jumpAt<JumpDuration)
                return true;
        return false;
    }

    private void AddCurrentMotionFit(Vector3 up,Vector3 forward,ref float near)
    {
        foreach(Slot slot in slots)
        {
            if(slot==null||!slot.pad.gameObject.activeSelf||slot.pendingArrival) continue;
            if(slot.actor<0)
            {
                AddFitBox(new Bounds(new Vector3(0,-RootHeight+.1f,0),new Vector3(1.28f,.20f,1.18f)),slot.displayHome,up,forward,ref near);
                continue;
            }
            if(!slot.fitValid||slot.avatar==null||!slot.avatar.gameObject.activeInHierarchy) continue;
            float scale=slot.avatar.localScale.x/Mathf.Max(.01f,slot.measuredScale);
            Quaternion turn=slot.avatar.localRotation*Quaternion.Inverse(avatarAngle);
            Vector3 origin=slot.avatar.localPosition;
            if(slot.bodyFitValid)
            {
                Bounds body=BodyFraming?WithBodyMargin(slot.bodyFitBounds):slot.bodyFitBounds;
                body.SetMinMax(body.min-new Vector3(.025f,.10f,.025f),body.max+new Vector3(.025f,.065f,.025f));
                AddLiveBox(body,origin,turn,scale,up,forward,ref near);
            }
            if(!BodyFraming) for(int i=0;i<slot.weaponAimClusters.Length;i++)
                if(slot.weaponAimValid[i])
                {
                    Bounds b=slot.weaponAimClusters[i];
                    b.SetMinMax(b.min-new Vector3(.015f,.28f,.015f),b.max+new Vector3(.015f,.035f,.015f));
                    AddLiveBox(b,origin,turn,scale,up,forward,ref near);
                }
            if(!immersive) AddFitBox(new Bounds(new Vector3(0,-RootHeight+.08f,0),new Vector3(1.83f,.18f,1.65f)),slot.displayHome,up,forward,ref near);
        }
    }

    private void AddLiveBox(Bounds b,Vector3 origin,Quaternion turn,float scale,Vector3 up,Vector3 forward,ref float near)
    {
        for(int i=0;i<8;i++)
        {
            Vector3 p=origin+turn*(scale*(b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1))));
            float depth=Vector3.Dot(p,forward);
            near=Mathf.Min(near,depth);
            float z=view.orthographic?0f:depth;
            fitX.Add(p.x,z);fitY.Add(Vector3.Dot(p,up),z);
        }
    }

    private void PositionCallsigns()
    {
        if (callsigns == null) return;
        Rect region=DisplayRegion;
        for (int i=0;i<callsigns.Length;i++)
        {
            Button plate=nameplates[i];
            if (!plate.gameObject.activeSelf) continue;
            var group=plate.GetComponent<CanvasGroup>();
            if (group != null)
            {
                float alpha = previewing || slots[i].pendingArrival ? 0f : deploymentAt >= 0f ? Mathf.Clamp01(1f - (Time.unscaledTime - deploymentAt) * 4f) : 1f;
                if (GameSettings.ReducedMotion && deploymentAt >= 0f) alpha = 0f;
                group.alpha = alpha;
                group.blocksRaycasts = group.interactable = !previewing && !slots[i].pendingArrival && deploymentAt < 0f;
            }
            Vector3 viewport=view.WorldToViewportPoint(slots[i].pad.position+rig.TransformVector(new Vector3(0,.14f,-.85f)));
            float width=Mathf.Max(40,Mathf.Min(inputRect.rect.width*region.width/Mathf.Max(1,count)-8f,immersive?230f:170f));
            RectTransform rect=(RectTransform)plate.transform;
            // Non-overlapping horizontal lanes, ordered by actual formation position.
            int rank=0;
            for(int j=0;j<slots.Length;j++) if(j!=i && nameplates[j].gameObject.activeSelf && slots[j].home.x<slots[i].home.x) rank++;
            float pixels=Mathf.Max(1,inputRect.rect.width);
            float normalizedWidth=LobbyPresentationRules.NameplateWidth(region.width,count,width/pixels,.008f);
            width=normalizedWidth*pixels;
            float x=LobbyPresentationRules.NameplateCenter(region.xMin,region.width,count,rank,normalizedWidth,viewport.x);
            float y=Mathf.Clamp(viewport.y-.03f,immersive?.125f:.06f,immersive?.68f:.22f);
            rect.anchorMin=rect.anchorMax=new Vector2(x,y);
            rect.pivot=new Vector2(.5f,.5f);
            rect.anchoredPosition=Vector2.zero;
            rect.sizeDelta=new Vector2(width,immersive?44f:36f);
        }
        if(launchCaption!=null)
        {
            var r=launchCaption.rectTransform;
            r.anchorMin=r.anchorMax=new Vector2(region.center.x,.94f);r.pivot=new Vector2(.5f,.5f);
            r.anchoredPosition=Vector2.zero;r.sizeDelta=new Vector2(inputRect.rect.width*region.width,48f);
        }
    }

    private void Inspect(int index)
    {
        if(index<0||index>=slots.Length) return;
        if (room == null || !room.Active || MenuDialog.IsOpen || room.State.countdown >= 0 || stageReleased) return;
        int actor=slots[index].actor;
        if (actor < 0 && NetworkSession.RoomCode != null) { RoomInviteDialog.Open(NetworkSession.RoomCode); return; }
        foreach (LobbyRoom.Member member in room.State.members)
        {
            if (member.actor != actor || !member.registered) continue;
            var modal=MenuDialog.Open(TextRules.Escape(member.name), (member.host?"HOST / ":"")+"LEVEL "+member.level+" / "+(member.ready?"READY":"WAITING"),"CLOSE",UITheme.ButtonStyle.Primary,null,null,null,520f);
            UITheme.NewLabel(modal.Content,"HAT / "+Hats.Name(member.hat),20,UITheme.TextColor,TextAnchor.MiddleCenter,36f);
            UITheme.NewLabel(modal.Content,"FACE / "+Faces.Name(member.face),20,UITheme.TextColor,TextAnchor.MiddleCenter,36f);
            if (member.actor != room.LocalActor)
            {
                UITheme.NewButton(modal.Content,room.IsMuted(member)?"UNMUTE CHAT":"MUTE CHAT",UITheme.ButtonStyle.Secondary,()=>{room.ToggleMute(member);modal.Close();},18,44f);
                if (room.CanManage)
                    UITheme.NewButton(modal.Content, "REMOVE PLAYER", UITheme.ButtonStyle.Danger, () => LobbySocialDialog.ConfirmRemoveMember(room, member, modal), 18, 44f);
            }
            break;
        }
    }

    private void RemapVisibleActors(LobbyRoom.Roster state,int first,int visible)
    {
        // Keep a surviving actor's existing model, pad, callsign and transform when
        // earlier members leave. Reordering roster indices must not respawn the squad.
        System.Array.Clear(remapUsed,0,remapUsed.Length);
        System.Array.Clear(remappedSlots,0,remappedSlots.Length);
        void Assign(int destination,int source)
        {
            remapUsed[source]=true;
            remappedSlots[destination]=slots[source];
            remappedPlates[destination]=nameplates[source];
            remappedCallsigns[destination]=callsigns[source];
        }
        for(int i=0;i<visible&&first+i<state.members.Length;i++)
        {
            int actor=state.members[first+i].actor;
            for(int j=0;j<slots.Length;j++)
                if(!remapUsed[j]&&slots[j].actor==actor){Assign(i,j);break;}
        }
        for(int i=0;i<slots.Length;i++)
        {
            if(remappedSlots[i]!=null) continue;
            for(int j=0;j<slots.Length;j++) if(!remapUsed[j]){Assign(i,j);break;}
        }
        System.Array.Copy(remappedSlots,slots,slots.Length);
        System.Array.Copy(remappedPlates,nameplates,slots.Length);
        System.Array.Copy(remappedCallsigns,callsigns,slots.Length);
    }

    public void Refresh(LobbyRoom.Roster state, int first, int capacity)
    {
        if (!hasStage || state == null) return;
        bool samePage = previousFirst == first;
        if(!samePage){if(cameraLeading) FinishCameraLead();ResetPoseInput();ClearDisplayTracers();}
        previousFirst = first;
        int occupied = Mathf.Max(0, state.members.Length - first);
        int newCount = LobbyPresentationRules.HangarPads(LobbyShowcaseRules.SlotsOnPage(first, capacity), occupied, immersive);
        count = newCount; // Fit after all visible slots have been updated.
        if(samePage) RemapVisibleActors(state,first,count);
        int localSlot = -1;
        if (immersive)
            for (int i=0;i<count && first+i<state.members.Length;i++)
                if (state.members[first+i].actor==room.LocalActor) { localSlot=i;break; }
        // Release any previous physical slot first; otherwise moving the local player
        // to an earlier index could build a clone while the original is still leased.
        for(int i=0;i<slots.Length;i++)
            if(slots[i].borrowed && (i>=count || first+i>=state.members.Length || state.members[first+i].actor!=room.LocalActor))
                ClearAvatar(slots[i]);
        localVisible = false;
        bool localRebound = false;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            bool visible = i < count;
            slot.pad.gameObject.SetActive(visible);
            nameplates[i].gameObject.SetActive(visible);
            if (!visible)
            {
                bool gone = samePage && !slot.pendingArrival && slot.actor >= 0 && slot.avatar != null &&
                    System.Array.FindIndex(state.members, entry => entry.actor == slot.actor) < 0;
                if (gone && !GameSettings.ReducedMotion)
                {
                    BeginDeparture(slot);
                    slot.local = false;
                    slot.pad.gameObject.SetActive(true);
                }
                else ClearAvatar(slot);
                continue;
            }
            int index = first + i;
            LobbyRoom.Member member = index < state.members.Length ? state.members[index] : null;
            bool front = member != null && member.actor == room.LocalActor && immersive && count > 1;
            int formation=LobbyShowcaseRules.FormationIndex(i,count,localSlot);
            slot.formation=formation;
            slot.home = new Vector3(LobbyShowcaseRules.SlotX(formation,count,Spacing),RootHeight,immersive ? LobbyShowcaseRules.FormationDepth(formation, count, front) : 0f);
            if(!slot.homeReady) {slot.displayHome=slot.home;slot.homeReady=true;}
            slot.pad.localPosition = new Vector3(slot.displayHome.x,0,slot.displayHome.z);
            slot.pad.localScale = member == null ? Vector3.one * .70f : Vector3.one;
            if (member == null || !member.registered)
            {
                // Animate a vacant pad only when the old actor actually left this roster,
                // not when paging or reordering. Never allocate an extra preview model.
                bool gone = samePage && !slot.pendingArrival && slot.actor >= 0 && slot.avatar != null &&
                    System.Array.FindIndex(state.members, entry => entry.actor == slot.actor) < 0;
                if (gone && !GameSettings.ReducedMotion)
                {
                    BeginDeparture(slot);
                    slot.local = false;
                }
                else if(slot.actor>=0) ClearAvatar(slot);
                nameplates[i].interactable = member == null && state.countdown < 0 && !state.deploying;
                if (slot.hostCrown != null) slot.hostCrown.gameObject.SetActive(false);
                callsigns[i].rectTransform.offsetMin = new Vector2(6, callsigns[i].rectTransform.offsetMin.y);
                callsigns[i].text = member == null ? "OPEN BAY\nINVITE" : "CONNECTING";
                callsigns[i].color = UITheme.MutedText;
                slot.plateAccent.color = UITheme.Border;
                UpdatePad(slot, UITheme.Border, UITheme.Border);
                continue;
            }
            if (slot.departingAt >= 0) ClearAvatar(slot);
            bool local = member.actor == room.LocalActor;
            if (local) localVisible = true;
            nameplates[i].interactable = state.countdown < 0 && !state.deploying;
            if (slot.hostCrown != null) slot.hostCrown.gameObject.SetActive(member.host);
            callsigns[i].rectTransform.offsetMin = new Vector2(member.host ? 28 : 6, callsigns[i].rectTransform.offsetMin.y);
            callsigns[i].text = (local ? "YOU" : TextRules.Truncate(member.name,18)) + (member.host ? " / HOST" : "") + "\nLV " + member.level + "  /  " + (member.ready ? "READY" : "WAITING");
            callsigns[i].color = member.ready ? UITheme.Success : local ? UITheme.AccentText : UITheme.TextColor;
            slot.plateAccent.color = member.ready ? UITheme.Success : local ? UITheme.Accent : UITheme.Border;
            Color desiredColor = member.team >= 0 && member.team < Manager.TeamColors.Length ? Manager.TeamColors[member.team] : local && sharedScene ? PlayerCap.LogoColor : PlayerCap.ColorFor(member.actor);
            int hat=local? (previewing&&previewHat>=0?previewHat:GameSettings.Hat):member.hat;
            int face=local? (previewing&&previewFace>=0?previewFace:GameSettings.Face):member.face;
            bool lockedHat = previewing && local && previewHatLocked;
            bool lockedFace = previewing && local && previewFaceLocked;
            bool remeasure = slot.actor != member.actor || slot.avatar == null || slot.hat != hat || slot.face != face ||
                slot.hatLocked != lockedHat || slot.faceLocked != lockedFace;
            bool newArrival=slot.actor!=member.actor || slot.avatar==null;
            if (newArrival)
            {
                if(slot.pendingArrival) SetPendingArrival(slot,false,false);
                BindAvatar(slot, member, local, desiredColor);
                if (local) localRebound = true;
            }
            else if (slot.color != desiredColor || slot.teamMode != (member.team >= 0))
                Recolor(slot, desiredColor, member.team >= 0);
            if (slot.hat != hat || slot.hatLocked != lockedHat)
            {
                if (slot.cap != null) { slot.cap.gameObject.SetActive(false); Destroy(slot.cap.gameObject); }
                slot.cap = PlayerCap.Attach(slot.head, slot.color, false, hat);
                slot.hat = hat; slot.hatLocked = lockedHat;
                if (slot.cap != null) { if (lockedHat) slot.cap.ShowLocked(); SetLayer(slot.cap.transform); }
            }
            if (slot.face != face || slot.faceLocked != lockedFace)
            {
                slot.shell.SetFace(face, lockedFace);
                slot.face = face; slot.faceLocked = lockedFace;
                SetLayer(slot.body);
            }
            if (member.ready != slot.ready)
            {
                if (member.ready) slot.shell.Celebrate(.9f);
                slot.ready = member.ready;
            }
            ApplyMemberPose(slot,member);
            float scale = immersive ? LobbyShowcaseRules.FormationScale(local,count) : 1f;
            if(newArrival) {slot.visualScale=scale;slot.avatar.localScale=Vector3.one*scale;}
            if (Mathf.Abs(slot.targetScale-scale)>.001f) {slot.targetScale=scale;remeasure=true;}
            slot.aim=new Vector2(member.aimX/8f,member.aimY/8f);
            if(newArrival) {slot.shownAim=slot.aim;slot.shownAimVelocity=Vector2.zero;}
            if (remeasure || !slot.fitValid) Measure(slot);
            if(newArrival&&samePage&&framed&&!local&&!previewing&&!GameSettings.ReducedMotion&&state.countdown<0&&!state.deploying)
                SetPendingArrival(slot,true);
            UpdatePad(slot, (slot.ready ? UITheme.Success : UITheme.Accent) * .75f, slot.ready ? UITheme.Success : UITheme.Accent);
        }
        CompactFormation();
        if (previewing && localRebound)
        {
            PreviewWeaponForm(previewGun);
            PreviewFaceReaction(previewMood);
        }
        SyncLaunchClock(state);
        if (launchCaption!=null)
        {
            launchCaption.gameObject.SetActive(launchCount>=0);
            launchCaption.text=launchCount>=3?"03  /  ENGINE IGNITION":launchCount==2?"02  /  LIFT-OFF":"01  /  FULL THRUST";
        }
        Frame();
        if (gateLight != null) Paint(gateLight, state.countdown >= 0 ? UITheme.Success : outbreak ? UITheme.Warning : UITheme.Accent, true);
        visualDirty = true;
    }

    private void SyncLaunchClock(LobbyRoom.Roster state)
    {
        launchCount=state.countdown;
        if(activeLaunchSerial!=state.countdownSerial || (state.countdown<0 && deploymentAt>=0f))
        {
            activeLaunchSerial=state.countdownSerial;
            deploymentAt=-1;launchSoundPlayed=false;launchEnginePlayed=false;
            if(engineAudio!=null)engineAudio.Stop();
            foreach(var slot in slots)SetLaunchEffects(slot,0f,0f);
            visualDirty=true;
        }
        if(state.countdown>=0)
        {
            float elapsed=LobbyPresentationRules.CountdownElapsed(state.countdown,state.countdownRemainingMs);
            float start=Time.unscaledTime-elapsed;
            deploymentAt=deploymentAt<0?start:Mathf.Min(deploymentAt,start);
        }

    }

    private static void SeedPose(Slot slot,LobbyRoom.Member member)
    {
        slot.poseRevision=member.poseRevision;
        slot.jumpRevision=member.jumpRevision;slot.fireRevision=member.fireRevision;
        slot.cheerRevision=member.cheerRevision;slot.stanceRevision=member.stanceRevision;
    }

    private void ApplyMemberPose(Slot slot,LobbyRoom.Member member)
    {
        int changes=LobbyShowcaseRules.PoseChanges(slot.jumpRevision,slot.fireRevision,slot.cheerRevision,
            member.jumpRevision,member.fireRevision,member.cheerRevision);
        bool pending=slot.local&&predictedActor==slot.actor&&Time.unscaledTime<predictedCrouchUntil&&
            member.stanceRevision<predictedStanceRevision;
        if(!pending)
        {
            if(slot.crouched!=member.crouched)
            {
                visualDirty=true;
                if(slot.local) GetComponent<LobbyRoomUI>()?.SetCrouchLabel(member.crouched);
            }
            slot.crouched=member.crouched;
            if(slot.local) predictedCrouchUntil=0f;
        }
        SeedPose(slot,member);
        if(slot.local||slot.pendingArrival||slot.departingAt>=0f||slot.avatar==null||!slot.avatar.gameObject.activeInHierarchy) return;
        if((changes&1)!=0) PlayPose(slot,LobbyShowcaseRules.Jump);
        if((changes&2)!=0) PlayPose(slot,LobbyShowcaseRules.Fire);
        if((changes&4)!=0) PlayPose(slot,LobbyShowcaseRules.Cheer);
    }

    public void RefreshPose(LobbyRoom.Roster state)
    {
        RefreshAim(state);
        foreach(Slot slot in slots)
        {
            if(slot==null||slot.actor<0) continue;
            foreach(var member in state.members)
                if(member.actor==slot.actor) {ApplyMemberPose(slot,member);break;}
        }
    }

    public void RefreshAim(LobbyRoom.Roster state)
    {
        SyncLaunchClock(state);
        foreach (Slot slot in slots)
        {
            if(slot==null || slot.actor<0) continue;
            foreach(var member in state.members) if(member.actor==slot.actor)
            {
                Vector2 next=new Vector2(member.aimX/8f,member.aimY/8f);
                if(slot.aim!=next) {slot.aim=next;visualDirty=true;}
                break;
            }
        }
    }

    public void BeginCosmeticPreview(RawImage output, bool docked=false)
    {
        if(previewing || (output==null && !docked)) return;
        if (stageReleased || room == null || !room.Active) return;
        previewing=true;dockedPreview=docked;previewOutput=output;normalAspect=aspect;previewFrameLocked=false;
        // Only the local drone is visible in the close-up. Existing avatars are retained.
        previewHat=previewFace=previewGun=-1; previewHatLocked=previewFaceLocked=false;
        previewMood=FaceMood.Normal; previewYaw=0; inspectionPart=0;
        if(!dockedPreview)framed=false;
        SetAspect(normalAspect);Refresh(room.State,Mathf.Max(0,previousFirst),room.Capacity);
        PreviewWeaponForm(-1);
    }

    public void PreviewCosmetic(bool hat, int id, bool locked = false)
    {
        if (!previewing || room == null || stageReleased) return;
        int nextHat = hat && id >= 0 ? id : GameSettings.Hat, nextFace = !hat && id >= 0 ? id : GameSettings.Face;
        bool nextHatLocked = hat && locked, nextFaceLocked = !hat && locked;
        if (nextHat == previewHat && nextFace == previewFace && nextHatLocked == previewHatLocked && nextFaceLocked == previewFaceLocked) return;
        previewHat=nextHat; previewFace=nextFace;
        previewHatLocked=nextHatLocked; previewFaceLocked=nextFaceLocked;
        Refresh(room.State, Mathf.Max(0,previousFirst), room.Capacity);
        foreach (Slot slot in slots) if (slot.local && slot.avatar != null)
        {
            slot.shell?.PreviewReaction(previewMood);
        }
        visualDirty = true;
    }

    internal void PreviewWeaponForm(int index)
    {
        if (!previewing || stageReleased) return;
        previewGun = index;
        var weapon=Resources.Load<GameObject>("Player")?.GetComponent<Weapon>();
        if (weapon == null || weapon.loadout == null || weapon.loadout.Length == 0) return;
        int pick = index >= 0 && index < weapon.loadout.Length ? index : weapon.PreferredStartingSlot;
        if (pick < 0 || pick >= weapon.loadout.Length) return;
        Gun form = weapon.loadout[pick];
        if (form == null || form.prefab == null) return;
        foreach (Slot slot in slots)
        {
            if (!slot.local || slot.avatar == null || slot.gun == null || (slot.shownForm == form && slot.satellites != null)) continue;
            if (slot.borrowed)
            {
                if (slot.satellites != null) { slot.satellites.ResetDisplayShot(); slot.satellites.demoShots = slot.previousDemoShots; }
                if (MenuScenery.PreviewLobbyWeapon(this, index, out DroneHands hands, out GunSatellites satellites))
                {
                    slot.hands=hands; slot.satellites=satellites; slot.shownForm=satellites!=null?satellites.DisplayForm:form;
                    slot.recoil=0f;slot.tracePending=false;nextLocalShot=0f;
                    if (satellites != null) { slot.previousDemoShots=satellites.demoShots; satellites.demoShots=false; satellites.SetColor(slot.color); }
                    hands?.SetColor(slot.color);
                    SetLayer(slot.avatar); Measure(slot);
                }
                else if (slot.satellites != null) slot.satellites.demoShots=false;
            }
            else
            {
                SetFallbackWeapon(slot, form);
                SetLayer(slot.avatar); Measure(slot);
            }
        }
        Frame(); visualDirty=true;
    }

    private void SetFallbackWeapon(Slot slot, Gun form)
    {
        if (slot.borrowed || slot.gun == null || form == null || form.prefab == null) return;
        if (slot.shownForm != form || slot.weaponModel == null)
        {
            if (slot.shownForm != null && slot.weaponCache.TryGetValue(slot.shownForm, out var previous))
                previous.SetActive(false);
            if (!slot.weaponCache.TryGetValue(form, out var preview))
            {
                GameObject model = Instantiate(form.prefab, slot.gun, false);
                if (sharedScene) { model.transform.localPosition=Vector3.zero; model.transform.localRotation=Quaternion.identity; model.transform.localScale=Vector3.one; }
                GunModel.Build(model, form);
                foreach (Sway sway in model.GetComponentsInChildren<Sway>(true)) sway.enabled=false;
                foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) c.enabled=false;
                foreach (LineRenderer line in model.GetComponentsInChildren<LineRenderer>(true)) line.enabled=false;
                preview = new PreviewWeapon { model=model, hands=DroneHands.AttachToDisplay(slot.avatar, model, slot.color),
                    satellites=GunSatellites.AttachToDisplay(slot.avatar, model, form, slot.color) };
                preview.satellites.demoShots=false;
                slot.weaponCache.Add(form, preview);
            }
            slot.weaponModel=preview.model; slot.hands=preview.hands; slot.satellites=preview.satellites; slot.shownForm=form;
            preview.SetActive(true);
            slot.fitValid=false;
        }
        slot.hands?.SetColor(slot.color);
        if (slot.satellites != null) { slot.satellites.demoShots=false; slot.satellites.SetColor(slot.color); }
    }

    internal void PreviewFaceReaction(FaceMood mood)
    {
        if (!previewing) return;
        previewMood=mood;
        foreach (Slot slot in slots) if (slot.local && slot.shell != null) slot.shell.PreviewReaction(mood);
        visualDirty=true;
    }

    internal void PreviewFire()
    {
        if (!previewing) return;
        foreach (Slot slot in slots) if (slot.local && slot.satellites != null)
        { slot.satellites.PlayPreviewBurst(); slot.shotAt=Time.unscaledTime;slot.recoil=LobbyShowcaseRules.RecoilDegrees; }
        visualDirty=true;
    }

    internal void StopPreviewFire()
    {
        if (!previewing) return;
        foreach (Slot slot in slots) if (slot.local)
        {
            slot.satellites?.ResetDisplayShot();
            slot.shotAt=-100f;
            if (slot.flash!=null) slot.flash.enabled=false;
        }
        visualDirty=true;
    }

    internal void InspectCosmetic(int part)
    {
        if (!previewing || inspectionPart == part) return;
        inspectionPart=part; Frame(); visualDirty=true;
    }

    internal void TurnCosmetic(float degrees)
    {
        if (!previewing || Mathf.Abs(degrees)<.001f) return;
        previewYaw = Mathf.Repeat(previewYaw + degrees, 360f);
        visualDirty=true;
    }

    // The docked Customize panel's right edge, as a share of the screen width.
    internal void SetDockedPreviewLeft(float edge)
    {
        if (Mathf.Abs(edge - dockedPreviewLeft) < .005f) return;
        dockedPreviewLeft = edge;
        if (!dockedPreview) return;
        Frame(); visualDirty = true;
    }

    internal void SetCosmeticPreviewLayout(RawImage output, bool docked)
    {
        if (!previewing || stageReleased || dockedPreview == docked) return;
        if (previewOutput != null) previewOutput.texture=null;
        dockedPreview=docked;
        previewOutput=docked?null:output;
        framed=false;previewFrameLocked=false;
        SetAspect(normalAspect);
        Frame(); visualDirty=true;
    }

    public void EndCosmeticPreview()
    {
        if(!previewing) return;
        if(previewOutput!=null) previewOutput.texture=null;
        if (stageReleased) { previewOutput = null; previewing = dockedPreview = false; return; }
        if (room != null && room.Active)
        {
            PreviewCosmetic(true, -1);
            PreviewWeaponForm(-1);
            PreviewFaceReaction(FaceMood.Normal);
        }
        foreach (Slot slot in slots) if (slot.local)
        {
            slot.satellites?.ResetDisplayShot();
            slot.shotAt=slot.jumpAt=slot.cheerAt=-100f;slot.recoil=0f;slot.tracePending=false;
            if (slot.flash!=null) slot.flash.enabled=false;
        }
        previewOutput=null;previewing=false;dockedPreview=false;previewFrameLocked=false;previewHat=previewFace=previewGun=-1;
        previewHatLocked=previewFaceLocked=false; previewYaw=0; inspectionPart=0;
        framed=false;
        foreach(Slot slot in slots) if(slot.avatar!=null && slot.actor>=0 && slot.pad.gameObject.activeSelf)
        {slot.avatar.gameObject.SetActive(true);slot.fitValid=false;}
        SetAspect(normalAspect);
        if(room!=null && room.Active) Refresh(room.State,Mathf.Max(0,previousFirst),room.Capacity);
    }

    private void BindAvatar(Slot slot, LobbyRoom.Member member, bool local, Color color)
    {
        if(slot.borrowed || (local && sharedScene && slot.avatar!=null))
        {
            if(slot.borrowed) ReturnBorrowedAvatar(slot);
            else {slot.avatar.gameObject.SetActive(false);Destroy(slot.avatar.gameObject);slot.avatar=null;
                slot.weaponCache.Clear();slot.shownForm=null;slot.weaponModel=null;slot.hatLocked=slot.faceLocked=false;}
        }
        if (slot.avatar == null)
        {
            BuildAvatar(slot, member, local, color);
            avatarBuilds++;
            return;
        }
        avatarReuses++;
        slot.actor = member.actor;
        slot.local = local;
        slot.arrived = Time.unscaledTime;
        slot.departingAt = -1;
        slot.ready = member.ready;
        slot.crouched = member.crouched;
        slot.crouch = member.crouched ? 1 : 0;
        slot.appliedStance = -1;
        SeedPose(slot,member);
        slot.jumpAt = slot.shotAt = slot.cheerAt = -100;slot.recoil=0f;
        slot.avatar.localScale = Vector3.one;
        slot.avatar.localPosition = slot.home;
        slot.avatar.localRotation = avatarAngle;
        slot.body.localPosition = slot.bodyPosition;
        slot.body.localScale = slot.bodyScale;
        slot.body.localRotation = slot.bodyRotation;
        slot.head.localPosition = slot.headPosition;
        slot.head.localScale = slot.headScale;
        if (slot.gun != null) { slot.gun.localPosition = slot.gunPosition; slot.gun.localRotation = slot.gunRotation; }
        if (slot.flash != null) slot.flash.enabled = false;
        slot.satellites?.ResetDisplayShot();
        slot.shell.ResetDisplayReaction();
        Recolor(slot, color, member.team >= 0);
        SetFallbackWeapon(slot, displayForm);
        slot.avatar.gameObject.SetActive(true);
    }

    private static void Recolor(Slot slot, Color color, bool teamMode)
    {
        if (slot.color == color && slot.teamMode == teamMode) return;
        slot.color = color;
        slot.teamMode = teamMode;
        slot.shell.SetColor(color, teamMode);
        if (slot.cap != null) slot.cap.SetColor(color);
        if (slot.hands != null) slot.hands.SetColor(color);
        if (slot.satellites != null) slot.satellites.SetColor(color);
        if (slot.flash != null) slot.flash.startColor = slot.flash.endColor = color;
    }

    private void BuildAvatar(Slot slot, LobbyRoom.Member member, bool local, Color color)
    {
        slot.actor = member.actor;
        slot.departingAt = -1;
        slot.local = local;
        slot.color = color;
        slot.teamMode = member.team >= 0;
        slot.arrived = Time.unscaledTime;
        slot.ready = false;
        slot.crouched = member.crouched;
        slot.crouch = member.crouched ? 1 : 0;
        slot.appliedStance = -1f;
        SeedPose(slot,member); // don't replay old actions when changing pages
        slot.jumpAt = slot.shotAt = slot.cheerAt = -100;slot.recoil=0f;
        slot.avatar = new GameObject("Display drone " + member.actor).transform;
        slot.avatar.SetParent(rig, false);
        slot.avatar.localPosition = slot.home;
        slot.avatar.localRotation = avatarAngle;
        if(local && sharedScene && MenuScenery.TryBorrowLobbyDrone(this,slot.avatar,out slot.body,out slot.head,
            out slot.gun,out slot.shell,out slot.hands,out slot.satellites))
        {
            slot.borrowed=true;
            slot.displayHome=slot.avatar.localPosition;
            slot.homeReady=true;
            slot.arrived=Time.unscaledTime-ArrivalDuration;
            slot.cap=slot.head.GetComponentInChildren<PlayerCap>();
            slot.hat=slot.cap!=null?slot.cap.Hat:-1;
            slot.face=-1; // Apply the authoritative face through the regular refresh path.
            slot.bodyPosition=slot.body.localPosition;slot.bodyScale=slot.body.localScale;slot.bodyRotation=slot.body.localRotation;
            slot.headPosition=slot.head.localPosition;slot.headScale=slot.head.localScale;
            if(slot.gun!=null) {slot.gunPosition=slot.gun.localPosition;slot.gunRotation=slot.gun.localRotation;}
            if(slot.satellites!=null) {slot.previousDemoShots=slot.satellites.demoShots;slot.satellites.demoShots=false;}
            slot.shell.SetColor(color,slot.teamMode);if(slot.cap!=null)slot.cap.SetColor(color);
            if(slot.hands!=null)slot.hands.SetColor(color);
            if(slot.satellites!=null)slot.satellites.SetColor(color);
            slot.flash=null;
            slot.shownForm=slot.satellites!=null?slot.satellites.DisplayForm:displayForm;
            SetLayer(slot.avatar);
            return;
        }
        slot.body = Primitive(PrimitiveType.Capsule, "Standing shell", slot.avatar);
        slot.body.localPosition = new Vector3(0, -.34f, 0);
        slot.body.localScale = new Vector3(1, .61387f, 1);
        slot.head = Primitive(PrimitiveType.Sphere, "Head", slot.body);
        slot.head.localPosition = new Vector3(0, 1.4498f, 0);
        slot.head.localScale = new Vector3(.70853f, 1.1542f, .70853f);
        slot.shell = DroneBody.Dress(slot.body, slot.head, slot.color, member.team >= 0, false, member.face);
        slot.shell.showSparks = false;
        slot.face = member.face;
        slot.cap = PlayerCap.Attach(slot.head, slot.color, false, member.hat);
        slot.hat = member.hat;
        slot.bodyPosition = slot.body.localPosition;
        slot.bodyScale = slot.body.localScale;
        slot.bodyRotation = slot.body.localRotation;
        slot.headPosition = slot.head.localPosition;
        slot.headScale = slot.head.localScale;

        if (displayForm != null && displayForm.prefab != null)
        {
            slot.gun = new GameObject("Display weapon").transform;
            slot.gun.SetParent(slot.avatar, false);
            slot.gun.localPosition = weaponOffset;
            slot.gun.localRotation=weaponAngle;
            slot.gun.localScale=weaponScale;
            slot.gunPosition = slot.gun.localPosition;
            slot.gunRotation = slot.gun.localRotation;
            SetFallbackWeapon(slot, displayForm);

            // A short, strictly local decorative beam; no Weapon, projectile, collision or damage.
            var fx = new GameObject("Display pulse", typeof(LineRenderer));
            fx.transform.SetParent(slot.gun, false);
            slot.flash = fx.GetComponent<LineRenderer>();
            slot.flash.sharedMaterial = DroneBody.GlowMaterial;
            slot.flash.useWorldSpace = false;
            slot.flash.positionCount = 2;
            slot.flash.SetPosition(0, new Vector3(0, 0, .75f));
            slot.flash.SetPosition(1, new Vector3(0, 0, 1.65f));
            slot.flash.startWidth = .045f;
            slot.flash.endWidth = .008f;
            slot.flash.startColor = slot.flash.endColor = slot.color;
            slot.flash.shadowCastingMode = ShadowCastingMode.Off;
            slot.flash.enabled = false;
        }
        SetLayer(slot.avatar);
    }

    private void ReturnBorrowedAvatar(Slot slot)
    {
        if(!slot.borrowed) return;
        slot.borrowed=false;
        // Loading a map over the menu destroys the borrowed drone with it. Rebuilding its cap or gun
        // from here would leave them behind in the map, so only drop the references.
        if(MenuScenery.MenuTearingDown)
        {
            slot.avatar=slot.body=slot.head=slot.gun=null;slot.shell=null;slot.cap=null;slot.hands=null;slot.satellites=null;slot.flash=null;
            slot.hat=slot.face=-1; slot.hatLocked=slot.faceLocked=false; slot.weaponModel=null; slot.shownForm=null; slot.weaponCache.Clear();
            return;
        }
        if(slot.body!=null)
        {
            slot.body.localPosition=slot.bodyPosition;slot.body.localRotation=slot.bodyRotation;slot.body.localScale=slot.bodyScale;
        }
        if(slot.head!=null)
        {
            slot.head.localPosition=slot.headPosition;slot.head.localScale=slot.headScale;
            if(slot.cap==null || slot.cap.Hat!=GameSettings.Hat || slot.hatLocked)
            {
                if(slot.cap!=null) {slot.cap.gameObject.SetActive(false);Destroy(slot.cap.gameObject);}
                slot.cap=PlayerCap.Attach(slot.head,PlayerCap.LogoColor,false,GameSettings.Hat);
            }
            if(slot.cap!=null)slot.cap.SetColor(PlayerCap.LogoColor);
        }
        if(slot.shell!=null) {slot.shell.SetThrust(0f,0f,reset:true);slot.shell.SetColor(PlayerCap.LogoColor,false);slot.shell.SetFace(GameSettings.Face);slot.shell.ResetDisplayReaction();}
        if(slot.gun!=null) {slot.gun.localPosition=slot.gunPosition;slot.gun.localRotation=slot.gunRotation;}
        if(slot.hands!=null)slot.hands.SetColor(PlayerCap.LogoColor);
        if(slot.satellites!=null) {slot.satellites.ResetDisplayShot();slot.satellites.SetColor(PlayerCap.LogoColor);slot.satellites.demoShots=slot.previousDemoShots;}
        // Restore the chosen form even when the stage is torn down before a modal's OnDestroy.
        if (MenuScenery.PreviewLobbyWeapon(this, -1, out DroneHands restoredHands, out GunSatellites restoredSatellites))
        {
            restoredHands?.SetColor(PlayerCap.LogoColor);
            if (restoredSatellites != null) restoredSatellites.SetColor(PlayerCap.LogoColor);
        }
        MenuScenery.ReturnLobbyDrone(this);
        if(slot.avatar!=null) {slot.avatar.gameObject.SetActive(false);Destroy(slot.avatar.gameObject);}
        slot.avatar=slot.body=slot.head=slot.gun=null;slot.shell=null;slot.cap=null;slot.hands=null;slot.satellites=null;slot.flash=null;
        slot.hat=slot.face=-1; slot.hatLocked=slot.faceLocked=false; slot.weaponModel=null; slot.shownForm=null; slot.weaponCache.Clear();
    }

    private void ClearAvatar(Slot slot)
    {
        SetLaunchEffects(slot,0f,0f);
        slot.shell?.SetThrust(0f,0f,reset:true);
        if(slot.local) {ResetPoseInput();ClearDisplayTracers();predictedCrouchUntil=0f;nextLocalShot=0f;}
        slot.tracePending=false;
        if(slot.borrowed) ReturnBorrowedAvatar(slot);
        // At most four constructed models, owned by their physical pad. Hide instead of
        // destroying when paging or leaving. Rebind and recolor the exact same shell and gun.
        if (slot.avatar != null)
        {
            if (slot.flash != null) slot.flash.enabled = false;
            slot.satellites?.ResetDisplayShot();
            if(slot.avatar.gameObject.activeSelf) slot.avatar.gameObject.SetActive(false);
        }
        SetPendingArrival(slot,false,false);
        slot.actor = -1;
        slot.homeReady=false;
        slot.fitValid = false;
        slot.departingAt = -1;
        slot.local = slot.ready = slot.crouched = false;
    }

    private bool CanInteract => room != null && room.Active && room.LocalRegistered && localVisible &&
        room.State.countdown < 0 && !room.State.deploying && image != null && StageVisible && !MenuDialog.IsOpen && !LobbyRoomUI.Typing && !GameInput.Blocked;

    internal bool LocalCrouched=>LocalSlot()?.crouched??false;

    private Slot LocalSlot()
    {
        foreach(Slot slot in slots) if(slot!=null&&slot.local&&slot.actor>=0&&slot.avatar!=null&&!slot.pendingArrival) return slot;
        return null;
    }

    private float JumpTravel(Slot slot)
    {
        if(view==null||!slot.fitValid) return 1f;
        if(!GameSettings.ReducedMotion) return 1f; // live pose projection keeps jumps safely in frame
        // Fit the actual remaining headroom instead of reserving a full jump for every drone.
        Vector3 vertical=view.transform.InverseTransformDirection(rig.up);
        float topSlope=view.orthographic?0f:.98f*Mathf.Tan(view.fieldOfView*Mathf.Deg2Rad*.5f);
        float room=float.PositiveInfinity;
        Bounds b=MotionEnvelope(slot,slot.fitBounds,false);
        for(int i=0;i<8;i++)
        {
            Vector3 p=slot.displayHome+b.center+Vector3.Scale(b.extents,new Vector3((i&1)==0?-1:1,(i&2)==0?-1:1,(i&4)==0?-1:1));
            Vector3 v=view.transform.InverseTransformPoint(rig.TransformPoint(p));
            float ceiling=view.orthographic?view.orthographicSize*.98f:v.z*topSlope;
            float perUnit=vertical.y-vertical.z*topSlope;
            if(perUnit>.001f) room=Mathf.Min(room,(ceiling-v.y-.03f)/perUnit);
        }
        return LobbyShowcaseRules.JumpTravel(room);
    }

    private void PlayPose(Slot slot,int action)
    {
        if(slot==null||slot.avatar==null) return;
        float now=Time.unscaledTime;
        if(action==LobbyShowcaseRules.Jump)
        {
            slot.jumpTravel=JumpTravel(slot);
            slot.jumpAt=now;
        }
        else if(action==LobbyShowcaseRules.Cheer)
        {slot.cheerAt=now;slot.shell?.Celebrate(1.2f);}
        else if(action==LobbyShowcaseRules.Fire)
        {
            slot.shotAt=now;slot.recoil=LobbyShowcaseRules.RecoilDegrees;
            slot.satellites?.FireDisplayShot();slot.shell?.Celebrate(.35f);
            // Every drone's display shot draws its tracers; only your own plays the sound.
            slot.tracePending=true;
            if(slot.local)
            {
                if(slot.sounds==null) slot.sounds=slot.avatar.GetComponent<PlayerSounds>()??slot.avatar.gameObject.AddComponent<PlayerSounds>();
                Gun gun=HeldForm(slot);
                if(gun!=null) slot.sounds.PlayShot(gun);
            }
        }
        visualDirty=true;
    }

    private Gun HeldForm(Slot slot)
        => (slot.satellites!=null?slot.satellites.DisplayForm:null)??slot.shownForm??displayForm;

    private void FireDisplayTracers(Slot slot)
    {
        Gun form=HeldForm(slot);
        LineRenderer muzzle=slot.satellites!=null?slot.satellites.DisplayMuzzle:null;
        if(form==null||muzzle==null||slot.gun==null) return;
        Vector3 start=muzzle.transform.position;
        int pellets=Mathf.Clamp(form.pellets,1,stageBeams.Length);
        for(int i=0;i<pellets;i++)
        {
            int index=nextStageBeam++%stageBeams.Length;
            BeamFade beam=stageBeams[index];
            if(beam==null) continue;
            float angle=i*2.39996f,spread=pellets>1?.055f*Mathf.Sqrt(i/(float)pellets):0f;
            Vector3 direction=(slot.gun.forward+slot.gun.right*(Mathf.Cos(angle)*spread)+slot.gun.up*(Mathf.Sin(angle)*spread)).normalized;
            Weapon.StartTracer(beam,muzzle,form,start+direction*5f,Weapon.TracerColor(slot.color),start);
            beam.enabled=false;stageBeamTimes[index]=Time.unscaledTime;
        }
    }

    private void ClearDisplayTracers()
    {
        foreach(BeamFade beam in stageBeams) if(beam!=null) beam.Line.enabled=false;
    }

    internal void RequestLocalPose(int action)
    {
        if(!CanInteract) return;
        Slot slot=LocalSlot();
        if(slot==null) return;
        float now=Time.unscaledTime;
        bool inAir=now-slot.jumpAt<JumpDuration;
        if((action==LobbyShowcaseRules.Jump||action==LobbyShowcaseRules.Crouch)&&inAir) return;
        if(action==LobbyShowcaseRules.Fire)
        {
            if(now<nextLocalShot) return;
            Gun gun=HeldForm(slot);
            if(gun==null) return;
            nextLocalShot=now+LobbyShowcaseRules.ShotInterval(gun.fireRate);
            PlayPose(slot,action);
            room.RequestPose(action);
            return;
        }
        bool stance=action==LobbyShowcaseRules.Jump||action==LobbyShowcaseRules.Crouch;
        bool nextStance=LobbyShowcaseRules.NextCrouch(slot.crouched,action);
        int expected=predictedActor==slot.actor&&now<predictedCrouchUntil
            ?Mathf.Max(predictedStanceRevision,slot.stanceRevision)+1:slot.stanceRevision+1;
        if(!room.RequestPose(action)) return;
        if(stance)
        {
            predictedActor=slot.actor;predictedStanceRevision=expected;
            predictedCrouchUntil=now+.9f;slot.crouched=nextStance;
            GetComponent<LobbyRoomUI>()?.SetCrouchLabel(nextStance);
        }
        PlayPose(slot,action);
    }

    private void Update()
    {
        if(!hasStage) return;
        if(!CanInteract) ResetPoseInput();
        if(TryInspectPointer()) {mouseFireCaptured=false;touchAimFinger=int.MinValue;localAim=Vector2.zero;if(room!=null)room.RequestAim(0,0);return;}
        if(CanInteract) UpdateTouchAim();
        Vector2 nextAim=CanInteract?ReadAim():Vector2.zero;
        if(nextAim!=localAim) visualDirty=true;
        localAim=nextAim;
        if(room!=null&&room.Active) room.RequestAim(localAim.x,localAim.y);
        if(!CanInteract) return;
        Slot slot=LocalSlot();
        if(slot!=null&&predictedActor==slot.actor&&predictedCrouchUntil>0f&&Time.unscaledTime>=predictedCrouchUntil)
        {
            predictedCrouchUntil=0f;
            foreach(var member in room.State.members) if(member.actor==slot.actor)
            {slot.crouched=member.crouched;GetComponent<LobbyRoomUI>()?.SetCrouchLabel(slot.crouched);visualDirty=true;break;}
        }
        // Keyboard actions are independent of pointer position; fire must originate on the stage.
        if(TouchControls.UsingTouch)
        {
            mouseFireCaptured=false;
            // An up/cancel can be lost if the UI closes; verify a live touch remains.
            if(touchFirePointer!=int.MinValue)
            {
                bool held=false;
                if(Touchscreen.current!=null) foreach(var finger in Touchscreen.current.touches)
                    if(finger.press.isPressed&&finger.touchId.ReadValue()==touchFirePointer){held=true;break;}
                if(held) RequestLocalPose(LobbyShowcaseRules.Fire);else touchFirePointer=touchFireEvent=int.MinValue;
            }
        }
        else
        {
            if(GameInput.Pressed(GameInput.Jump)) RequestLocalPose(LobbyShowcaseRules.Jump);
            if(GameInput.Pressed(GameInput.Crouch)) RequestLocalPose(LobbyShowcaseRules.Crouch);
            if(GameInput.Pressed(GameInput.Emote)) RequestLocalPose(LobbyShowcaseRules.Cheer);
            var mouse=Mouse.current;
            if(MenuNavigation.UsingGamepad)
            {
                mouseFireCaptured=false;
                if(GameInput.Pressed(GameInput.Fire)||GameInput.Held(GameInput.Fire)) RequestLocalPose(LobbyShowcaseRules.Fire);
            }
            else
            {
                if(GameInput.Pressed(GameInput.Fire))
                    mouseFireCaptured=mouse!=null&&RectTransformUtility.RectangleContainsScreenPoint(aimRect,mouse.position.ReadValue())&&!PointerHitsUi(mouse.position.ReadValue());
                if(!GameInput.Held(GameInput.Fire)&&!GameInput.Pressed(GameInput.Fire)) mouseFireCaptured=false;
                if(mouseFireCaptured&&mouse!=null&&!PointerHitsUi(mouse.position.ReadValue()))
                    RequestLocalPose(LobbyShowcaseRules.Fire);
            }
        }
    }

    internal void SetTouchFire(int pointer,Vector2 screenPoint,bool held)
    {
        if(!held) {if(touchFireEvent==pointer){touchFireEvent=touchFirePointer=int.MinValue;}return;}
        if(!CanInteract||touchFirePointer!=int.MinValue) return;
        touchFireEvent=pointer;
        // EventSystem pointer ids are not guaranteed to equal InputSystem touch ids.
        if(Touchscreen.current!=null)
        {
            float best=float.PositiveInfinity;
            foreach(var finger in Touchscreen.current.touches)
            {
                if(!finger.press.isPressed) continue;
                float distance=(finger.position.ReadValue()-screenPoint).sqrMagnitude;
                if(distance<best){best=distance;touchFirePointer=finger.touchId.ReadValue();}
            }
        }
        RequestLocalPose(LobbyShowcaseRules.Fire);
    }

    private void ResetPoseInput()
    {
        mouseFireCaptured=false;touchFirePointer=touchFireEvent=touchAimFinger=int.MinValue;touchAim=Vector2.zero;touchAimMoved=false;
    }

    private void UpdateTouchAim()
    {
        if(!TouchControls.UsingTouch||Touchscreen.current==null){touchAimFinger=int.MinValue;touchAim=Vector2.zero;return;}
        bool found=false;
        foreach(var finger in Touchscreen.current.touches)
        {
            if(!finger.press.isPressed) continue;
            Vector2 point=finger.position.ReadValue();
            if(touchAimFinger==int.MinValue&&finger.press.wasPressedThisFrame&&
                RectTransformUtility.RectangleContainsScreenPoint(aimRect,point)&&!PointerHitsUi(point))
                {touchAimFinger=finger.touchId.ReadValue();touchAimStart=point;touchAimMoved=false;}
            if(finger.touchId.ReadValue()!=touchAimFinger) continue;
            if((point-touchAimStart).sqrMagnitude>64f) touchAimMoved=true;
            Vector2 delta=finger.delta.ReadValue();
            float units=180f/Mathf.Max(240f,Screen.height);
            touchAim.x=Mathf.Clamp(touchAim.x-delta.x*units/55f,-1f,1f);
            touchAim.y=Mathf.Clamp(touchAim.y+delta.y*units/35f,-1f,1f);
            found=true;break;
        }
        if(!found) touchAimFinger=int.MinValue;
    }

    // Raycast at the actual mouse/touch position. InputSystem's cached generic pointer can
    // refer to the mouse or previous frame when a finger first touches the screen.
    private bool PointerHitsUi(Vector2 position)
    {
        var events=UnityEngine.EventSystems.EventSystem.current;
        if(events==null) return false;
        if(pointerEvent==null||pointerSystem!=events) {pointerSystem=events;pointerEvent=new UnityEngine.EventSystems.PointerEventData(events);}
        pointerEvent.Reset();pointerEvent.position=position;
        pointerHits.Clear();events.RaycastAll(pointerEvent,pointerHits);
        foreach(var hit in pointerHits) if(hit.module is GraphicRaycaster) return true;
        return false;
    }

    private bool TryInspectPointer()
    {
        if (room==null || !room.Active || MenuDialog.IsOpen || LoadingScreen.Visible || room.State.countdown>=0 ||
            !StageVisible || MenuNavigation.UsingGamepad) return false;
        Vector2 position;
        var touch=Touchscreen.current;
        if(TouchControls.UsingTouch&&touch!=null)
        {
            if(touchAimFinger==int.MinValue||touchAimMoved) return false;
            bool released=false;position=Vector2.zero;
            foreach(var finger in touch.touches)
                if(finger.touchId.ReadValue()==touchAimFinger&&finger.press.wasReleasedThisFrame)
                {position=finger.position.ReadValue();released=true;break;}
            if(!released||(position-touchAimStart).sqrMagnitude>64f) return false;
        }
        else if (!TouchControls.UsingTouch && Mouse.current!=null && Mouse.current.leftButton.wasPressedThisFrame)
            position=Mouse.current.position.ReadValue();
        else return false;
        if (PointerHitsUi(position)) return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(inputRect,position,null,out Vector2 local)) return false;
        Rect rect=inputRect.rect;
        var uv=new Vector2((local.x-rect.xMin)/Mathf.Max(1,rect.width),(local.y-rect.yMin)/Mathf.Max(1,rect.height));
        if (!DisplayRegion.Contains(uv)) return false;
        Ray ray=view.ViewportPointToRay(new Vector3(uv.x,uv.y,0));
        int nearest=-1;float best=float.PositiveInfinity;
        for(int i=0;i<slots.Length;i++)
        {
            Slot slot=slots[i];
            if(slot.actor<0||slot.pendingArrival||slot.departingAt>=0f||slot.avatar==null||!slot.avatar.gameObject.activeInHierarchy) continue;
            fitRenderers.Clear();slot.avatar.GetComponentsInChildren<Renderer>(false,fitRenderers);
            foreach(Renderer renderer in fitRenderers)
            {
                if(renderer==null||!renderer.enabled||renderer.forceRenderingOff||!(renderer is MeshRenderer||renderer is SkinnedMeshRenderer)
                    || (slot.shell != null && slot.shell.IsJetEffect(renderer))) continue;
                string name=renderer.name;
                if(name.IndexOf("flash",System.StringComparison.OrdinalIgnoreCase)>=0 ||
                    name.IndexOf("spark",System.StringComparison.OrdinalIgnoreCase)>=0 ||
                    name.IndexOf("flame",System.StringComparison.OrdinalIgnoreCase)>=0) continue;
                if(!renderer.bounds.IntersectRay(ray)) continue;
                // Test local bounds of the actually displayed parts rather than the much
                // larger animated envelope. Select the frontmost hit, even if it is local.
                Transform t=renderer.transform;
                Ray localRay=new Ray(t.InverseTransformPoint(ray.origin),t.InverseTransformVector(ray.direction));
                if(!renderer.localBounds.IntersectRay(localRay,out float enter)) continue;
                float distance=Vector3.Dot(t.TransformPoint(localRay.GetPoint(enter))-ray.origin,ray.direction);
                if(distance>=0f&&distance<best){best=distance;nearest=i;}
            }
        }
        if(nearest<0||slots[nearest].local) return false;
        Inspect(nearest);
        return true;
    }

    private Vector2 ReadAim()
    {
        if(TouchControls.UsingTouch) return touchAim;
        if(MenuNavigation.UsingGamepad)
        {
            var stick=Gamepad.current!=null?Gamepad.current.rightStick.ReadValue():Vector2.zero;
            return new Vector2(-stick.x,stick.y);
        }
        var mouse=Mouse.current;Slot slot=LocalSlot();
        if(mouse==null||TouchControls.UsingTouch||slot==null||slot.gun==null||view==null) return Vector2.zero;
        Ray ray;
        Vector2 point=mouse.position.ReadValue();
        if(direct) ray=view.ScreenPointToRay(point);
        else
        {
            if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(inputRect,point,null,out Vector2 local)) return Vector2.zero;
            Rect rect=inputRect.rect;
            ray=view.ViewportPointToRay(new Vector3((local.x-rect.xMin)/Mathf.Max(1f,rect.width),(local.y-rect.yMin)/Mathf.Max(1f,rect.height),0));
        }
        Quaternion rest=slot.gun.parent.rotation*slot.gunRotation;
        return MenuRules.PreviewAim(ray,view.transform.position,view.transform.forward,slot.gun.position,rest);
    }

    private void LateUpdate()
    {
        if (!hasStage || view == null) return;
        float now = Time.unscaledTime;
        for(int i=0;i<stageBeams.Length;i++)
            if(stageBeams[i]!=null&&stageBeams[i].Line.enabled&&stageBeams[i].SampleAge(now-stageBeamTimes[i])) stageBeams[i].Line.enabled=false;
        bool obscured = room == null || !room.isActiveAndEnabled || (MenuDialog.IsOpen && !previewing) || LoadingScreen.Visible || (!StageVisible && !previewing);
        if (obscured)
        {
            ClearDisplayTracers();
            if(direct) {view.enabled=true;renderedFrames++;return;}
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
        if(previewing) foreach(Slot slot in slots)
            if(slot.avatar!=null && !slot.local && slot.avatar.gameObject.activeSelf) slot.avatar.gameObject.SetActive(false);
        bool reduced = GameSettings.ReducedMotion;
        if(reduced!=reducedLast) {reducedLast=reduced;Frame();visualDirty=true;}
        if(qualityLast!=GameSettings.Quality)
        {
            qualityLast=GameSettings.Quality;
            if(lunarSky!=null) lunarSky.SetFloat("_LobbyLite",Browser.IsBrowser&&qualityLast<=0?1f:0f);
            SetAspect(previewing?normalAspect:aspect);visualDirty=true;
        }
        float launchAge=deploymentAt>=0?now-deploymentAt:-1f;
        if(launchAge>=0f && launchAge<1.95f && engineAudio!=null && engineAudio.clip!=null && !launchEnginePlayed && !launchSoundPlayed)
        {
            launchEnginePlayed=true;
            engineAudio.time=Mathf.Min(launchAge,Mathf.Max(0,engineAudio.clip.length-.05f));
            engineAudio.Play();
        }
        if(launchAge>=1.95f && !launchSoundPlayed)
        {
            launchSoundPlayed=true;
            if(engineAudio!=null)engineAudio.PlayOneShot(GameSfx.Go,.9f);
        }
        if(distantCraft!=null)
        {
            float flight=Mathf.Repeat(now-stageStarted,38f);
            bool fly=!reduced && !previewing && GameSettings.Quality>0 && flight<18f;
            if(distantCraft.gameObject.activeSelf!=fly)distantCraft.gameObject.SetActive(fly);
            if(fly)
            {
                distantCraft.localPosition=new Vector3(Mathf.Lerp(-17f,17f,flight/18f),6.4f,29f);
                distantCraft.localRotation=Quaternion.Euler(0,0,-86f);
            }
        }
        bool moving = cameraLeading || (!reduced && (localVisible || handoffAt >= 0f)) || deploymentAt >= 0 || Mathf.Abs(frameSize - desiredSize) > .005f || (frameCenter-desiredCenter).sqrMagnitude>.0001f;
        foreach(Slot slot in slots)
        {
            if(slot==null || !slot.pad.gameObject.activeSelf || (previewing&&!slot.local)) continue;
            if((slot.displayHome-slot.home).sqrMagnitude>.0001f) moving=true;
            if(slot.actor<0) continue;
            bool previewFiring=previewing && slot.local && slot.satellites != null && slot.satellites.ExplicitPreviewActive;
            if (slot.previewFiring!=previewFiring) { slot.previewFiring=previewFiring; visualDirty=true; }
            if(!reduced || previewFiring) moving=true;
            Vector2 aim=deploymentAt>=0?Vector2.zero:slot.local?localAim:slot.aim;
            if(!slot.local&&(slot.shownAim-aim).sqrMagnitude>.00001f) moving=true;
            if(!slot.local) aim=slot.shownAim;
            Quaternion wanted=slot.gunRotation*MenuRules.PreviewAimRotation(aim);
            if(now-slot.arrived<ArrivalDuration+.05f || now-slot.jumpAt<JumpDuration+.1f || now-slot.shotAt<.4f || now-slot.cheerAt<1.3f || slot.departingAt>=0 ||
               Mathf.Abs(slot.visualScale-slot.targetScale)>.001f ||
               Mathf.Abs(slot.crouch-(slot.crouched?1:0))>.001f || (slot.gun!=null && Quaternion.Angle(slot.gun.localRotation,wanted)>.4f)) moving=true;
        }
        if(!moving && !visualDirty) {view.enabled=direct;if(direct) renderedFrames++;else skippedFrames++;return;}
        float interval = 1f / LobbyTrafficRules.PreviewHz(Browser.IsBrowser, GameSettings.Quality, moving);
        // Update poses at the same rate as the rendered view. The main canvas and network tick
        // are independent. A new snapshot makes the next scheduled frame dirty, not extra frames.
        if (now < nextRender && !direct) { view.enabled = false; skippedFrames++; return; }
        float dt = Mathf.Clamp(now - lastAnimation, 0f, .1f);
        lastAnimation = now;
        float leadProgress=cameraLeading?LobbyPresentationRules.SquadTransitionProgress(now-cameraLeadAt):1f;
        if(cameraLeading)
        {
            frameSize=Mathf.Lerp(leadStartSize,leadTargetSize,leadProgress);
            frameCenter=Vector2.Lerp(leadStartCenter,leadTargetCenter,leadProgress);
        }
        else
        {
            frameSize=reduced?desiredSize:Mathf.Lerp(frameSize,desiredSize,1-Mathf.Exp(-dt*7f));
            frameCenter=reduced?desiredCenter:Vector2.Lerp(frameCenter,desiredCenter,1-Mathf.Exp(-dt*7f));
        }
        lastDrift=reduced?0:Mathf.Sin(now*.16f)*.035f;
        if(dish!=null) dish.localRotation=dishRest*Quaternion.Euler(0,reduced?0:Mathf.Sin(now*.12f)*18f,0);
        // Pose first, then fit the displayed motion before drawing. Do not catch up with bursts after a hitch.
        nextRender = Mathf.Max(now, nextRender + interval);
        if (nextRender <= now) nextRender = now + interval;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            if(!slot.pad.gameObject.activeSelf||slot.pendingArrival) continue;
            if(slot.actor<0)
            {
                slot.displayHome=cameraLeading?Vector3.Lerp(slot.leadFromHome,slot.home,leadProgress):reduced?slot.home:Vector3.Lerp(slot.displayHome,slot.home,1-Mathf.Exp(-dt*9f));
                slot.pad.localPosition=new Vector3(slot.displayHome.x,0,slot.displayHome.z);
                continue;
            }
            if(slot.avatar == null || !slot.avatar.gameObject.activeSelf) continue;
            if (slot.departingAt >= 0)
            {
                SetLaunchEffects(slot,0f,0f);
                slot.shell?.SetThrust(0f,0f,reset:true);
                float leave = Mathf.Clamp01((now - slot.departingAt) / DepartureDuration);
                if (leave >= 1 || reduced)
                {
                    ClearAvatar(slot);
                    if(i>=count) slot.pad.gameObject.SetActive(false);
                    else {slot.pad.localScale=Vector3.one*.70f;slot.displayHome=slot.home;slot.homeReady=true;}
                    CompactFormation();fitCached=false;Frame();
                    continue;
                }
                float lift=LobbyPresentationRules.DepartureLift(leave);
                slot.avatar.localPosition=slot.departureOrigin+Vector3.up*(LobbyPresentationRules.DepartureHeight*lift)+Vector3.forward*(LobbyPresentationRules.DepartureDepth*lift);
                slot.avatar.localScale=Vector3.one*Mathf.Lerp(slot.departureScale,LobbyPresentationRules.DepartureFinalScale,lift);
                continue;
            }
            slot.displayHome=cameraLeading?Vector3.Lerp(slot.leadFromHome,slot.home,leadProgress):reduced?slot.home:Vector3.Lerp(slot.displayHome,slot.home,1-Mathf.Exp(-dt*9f));
            slot.pad.localPosition=new Vector3(slot.displayHome.x,0,slot.displayHome.z);
            float arrive = reduced || slot.borrowed ? 1 : Mathf.SmoothStep(0, 1, Mathf.Clamp01((now - slot.arrived) / ArrivalDuration));
            slot.visualScale=cameraLeading?Mathf.Lerp(slot.leadFromScale,slot.targetScale,leadProgress):Mathf.Lerp(slot.visualScale,slot.targetScale,reduced?1f:1-Mathf.Exp(-dt*9f));
            slot.avatar.localScale=Vector3.one*slot.visualScale*Mathf.Lerp(.68f,1f,arrive);
            float jumpAge = (now - slot.jumpAt) / JumpDuration;
            float jump=LobbyShowcaseRules.JumpHeight(now-slot.jumpAt)*slot.jumpTravel;
            float slide=0f;Player.AdvanceStance(ref slot.crouch,ref slide,slot.crouched,false,dt);
            float blend = Mathf.SmoothStep(0, 1, slot.crouch);
            float bob = reduced ? 0 : Mathf.Sin(now * 2.15f + i * 1.7f) * .045f*(1f-Mathf.Clamp01(jump*4f));
            float stagger=LobbyPresentationRules.LaunchStagger(slot.actor);
            float launch=launchAge>=0&&!reduced?LobbyPresentationRules.LaunchHeight(launchAge,stagger):0f;
            float thrust=launchAge>=0&&!reduced?LobbyPresentationRules.LaunchThrust(launchAge,stagger):0f;
            slot.avatar.localPosition=slot.displayHome+Vector3.up*((launchAge<0?jump+bob-LobbyShowcaseRules.CrouchDrop*blend:0f)+launch+(1-arrive)*.16f)
                +Vector3.forward*((1-arrive)*.10f+launch*.11f);
            float cheerAge = (now - slot.cheerAt) / 1.1f;
            float cheer = !reduced && cheerAge >= 0 && cheerAge <= 1 ? Mathf.Sin(cheerAge * Mathf.PI) * Mathf.Sin(cheerAge * Mathf.PI * 4) * 12f : 0f;
            float yaw=deploymentAt>=0?0:Mathf.Clamp(slot.displayHome.x*6f,-22,22)+(reduced?0:Mathf.Sin(now*.8f+i)*3f);
            if (previewing && slot.local) yaw += previewYaw;
            slot.avatar.localRotation=Quaternion.Euler(0,yaw,cheer)*avatarAngle;

            if (lowBody != null && lowHead != null && Mathf.Abs(slot.appliedStance - blend) > .001f)
            {
                Player.ApplyShellPose(slot.body, slot.head, slot.bodyRotation, slot.bodyPosition, slot.bodyScale,
                    slot.headPosition, slot.headScale, lowBody, lowHead.localPosition, blend, 0f);
                slot.appliedStance = blend;
            }

            // Resolve the physical outlet after applying the current scale, stance and orientation.
            float jumpThrust = launchAge < 0 && jumpAge >= 0 && jumpAge <= 1
                ? DroneBody.LiftThrust(LobbyShowcaseRules.JumpVelocity(now-slot.jumpAt)*2f, false) : 0f;
            slot.shell?.SetThrust(jumpThrust, 0f, detail:true, off:launchAge >= 0);
            if (launchAge >= 0) slot.shell?.SetDeploymentThrust(thrust);
            SetLaunchEffects(slot,thrust,launchAge-stagger);

            if(slot.gun!=null) slot.gun.localPosition=slot.gunPosition+Vector3.down*(.25f*blend);
        }
        if(cameraLeading&&leadProgress>=1f)
        {
            FinishCameraLead();Frame();
        }
        ApplyFrame();
        foreach(Slot slot in slots)
        {
            if(slot==null||slot.actor<0||slot.pendingArrival||slot.departingAt>=0f||slot.avatar==null||!slot.avatar.gameObject.activeInHierarchy) continue;
            if (slot.gun != null)
            {
                Vector2 aim = deploymentAt>=0 ? Vector2.zero : slot.local ? localAim : slot.aim;
                if(slot.local&&!previewing&&CanInteract) aim=ReadAim();
                if(!slot.local)
                {
                    slot.shownAim=reduced?aim:Vector2.SmoothDamp(slot.shownAim,aim,ref slot.shownAimVelocity,RemoteAimSmoothing,Mathf.Infinity,Mathf.Max(dt,.0001f));
                    aim=slot.shownAim;
                }
                slot.recoil=LobbyShowcaseRules.AdvanceRecoil(slot.recoil,dt);
                Quaternion wanted=slot.gunRotation*MenuRules.PreviewAimRotation(aim)*Quaternion.Euler(-slot.recoil,0,0);
                bool pointerAim=slot.local&&!previewing&&CanInteract&&!TouchControls.UsingTouch&&!MenuNavigation.UsingGamepad&&Mouse.current!=null;
                slot.gun.localRotation=pointerAim?wanted:Quaternion.Slerp(slot.gun.localRotation,wanted,1-Mathf.Exp(-dt*12f));
                if(slot.tracePending){slot.tracePending=false;if(!previewing&&deploymentAt<0f) FireDisplayTracers(slot);}
                if (slot.flash != null) slot.flash.enabled = now - slot.shotAt < .10f;
            }
        }
        if(formationTransition && !cameraLeading && deploymentAt<0f)
        {
            bool stillMoving=false;
            foreach(Slot slot in slots)
            {
                if(slot==null||!slot.pad.gameObject.activeSelf||(previewing&&!slot.local)) continue;
                if(!reduced && ((slot.displayHome-slot.home).sqrMagnitude>.0004f || Mathf.Abs(slot.visualScale-slot.targetScale)>.002f || slot.departingAt>=0f ||
                    (slot.actor>=0&&!slot.borrowed&&now-slot.arrived<ArrivalDuration))) {stillMoving=true;break;}
            }
            if(!stillMoving) {fitCached=false;Frame();visualDirty=true;}
        }
        PositionCallsigns();
        // Rendering is independent of networking and the main canvas. Cap preview refresh to
        // 30 Hz on WebGL and 45 Hz native; reduced-motion still supports explicit interactions.
        view.enabled = direct || moving || visualDirty;
        visualDirty = false;
        if (view.enabled) renderedFrames++; else skippedFrames++;
    }

    private static void SetLaunchEffects(Slot slot,float thrust,float age)
    {
        if(slot==null || slot.exhaust==null) return;
        bool active=thrust>.01f && slot.avatar!=null && slot.avatar.gameObject.activeSelf;
        if(!active && slot.launchTrail!=null && slot.launchTrail.emitting) {slot.launchTrail.emitting=false;slot.launchTrail.Clear();}
        if(slot.exhaust.gameObject.activeSelf!=active)slot.exhaust.gameObject.SetActive(active);
        if(slot.exhaustCore.gameObject.activeSelf!=active)slot.exhaustCore.gameObject.SetActive(active);
        Vector3 nozzle = active && slot.shell != null
            ? slot.exhaust.parent.InverseTransformPoint(slot.shell.LiftNozzle)
            : slot.avatar != null ? slot.avatar.localPosition - Vector3.up * .82f : Vector3.zero;
        if(active)
        {
            float length=Mathf.Lerp(.24f,2.8f,thrust*thrust);
            slot.exhaust.localPosition=nozzle-Vector3.up*length*.47f;
            slot.exhaust.localScale=new Vector3(.24f+thrust*.14f,length,.24f+thrust*.14f);
            slot.exhaustCore.localPosition=nozzle-Vector3.up*length*.24f;
            slot.exhaustCore.localScale=new Vector3(.12f,length*.58f,.12f);
            Paint(slot.exhaustInk,Color.Lerp(slot.color,Color.white,.28f)*1.7f,true);
        }
        if(slot.launchTrail!=null)
        {
            bool trail=active && age>=1.95f && GameSettings.Quality>0;
            if(slot.launchTrail.emitting!=trail)
            {
                slot.launchTrail.Clear();slot.launchTrail.emitting=trail;
                if(trail) {slot.launchTrail.startColor=Color.Lerp(slot.color,Color.white,.3f);slot.launchTrail.endColor=new Color(slot.color.r,slot.color.g,slot.color.b,0);}
            }
        }
        if(slot.launchMotes!=null)
        {
            bool motes=active && GameSettings.Quality>0;
            if(motes)
            {
                slot.launchMotes.transform.localPosition=nozzle;
                var main=slot.launchMotes.main;main.startColor=Color.Lerp(slot.color,Color.white,.4f);
                if(!slot.launchMotes.isPlaying)slot.launchMotes.Play();
            }
            else if(slot.launchMotes.isPlaying)slot.launchMotes.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
        }
        if(active)
        {
            Paint(slot.ringInk,Color.Lerp(slot.lastRingColor,Color.white,thrust*.75f),true);
            slot.launchLit=true;
        }
        else if(slot.launchLit)
        {
            Paint(slot.ringInk,slot.lastRingColor,true);slot.launchLit=false;
        }
        bool ring=age>=1.95f && age<=2.65f && active;
        if(slot.shockwave!=null)
        {
            slot.shockwave.enabled=ring;
            if(ring)
            {
                float t=Mathf.Clamp01((age-1.95f)/.7f);
                slot.shockwave.transform.localScale=Vector3.one*Mathf.Lerp(.24f,1.65f,t);
                Color color=Color.Lerp(slot.color,Color.white,.3f);color.a=1-t;
                slot.shockwave.startColor=slot.shockwave.endColor=color;
                slot.shockwave.widthMultiplier=.04f*(1-t);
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
        if (collider != null) { collider.enabled = false; DestroyImmediate(collider); }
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

    private static void Paint(Renderer renderer, Color color, bool glow)
    {
        if (renderer == null) return;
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
        if (stageReleased) return;
        stageReleased = true;
        ClearDisplayTracers();ResetPoseInput();
        if(engineAudio!=null)engineAudio.Stop();
        foreach(var slot in slots)SetLaunchEffects(slot,0f,0f);
        // Suspension precedes replacement of the runner. Release only our own lease now,
        // not when deferred destruction might race a newly-created lobby.
        if (sharedScene)
        {
            foreach(var slot in slots) if(slot!=null && slot.borrowed) ReturnBorrowedAvatar(slot);
            if (dish != null) dish.localRotation = dishRest;
            MenuScenery.ReleaseLobbyStage(this);
        }
        else if (view != null) view.enabled = false;
        hasStage = false;
    }

    private void OnDisable() => ReleaseStage();

    private void OnDestroy()
    {
        Debug.Log($"Lobby stage: {avatarBuilds} builds / {avatarReuses} rebinds / {renderedFrames} render frames / {skippedFrames} skipped / {Time.unscaledTime - stageStarted:F1}s");
        if (sharedScene) {foreach(var slot in slots) if(slot!=null && slot.borrowed) ReturnBorrowedAvatar(slot);MenuScenery.ReleaseLobbyStage(this);}
        else if (view != null) { view.targetTexture = null; view.enabled=false; }
        if (image != null) image.texture = null;
        if (previewOutput!=null) previewOutput.texture=null;
        if (target != null) { target.Release(); Destroy(target); }
        if (lunarSky != null) Destroy(lunarSky);
        if (rig != null) Destroy(rig.gameObject);
    }
}
