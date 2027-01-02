using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Makes the main menu's 3D backdrop feel alive: a lunar station round the player model (MenuStation:
// the Moon's black sky, the Earth and a low sun, replacing the scene's town), an earthlight rim on
// the player, a soft-focus background, a camera that drifts slowly and leans with the
// mouse (not towards taps on a touch screen), and a player model that breathes and glances towards the cursor (held still with
// GameSettings.ReducedMotion). Built at runtime by
// the Launcher, on top of the menu scene. The model holds the gun form picked as the starting gun
// in Customize, with its hand-orbs and floating pieces, as in a match, shifted right to clear the
// menu cards, and kept inside the screen space the menus leave free (eased, from a framing volume
// that ignores aiming, the hover glow and jet flames).
// Behind it, three bots fight
// (MenuBattle). On phones and Low quality the bots and the soft focus are left out to save battery.
[DefaultExecutionOrder(-100)] // LateUpdate fits after layout Update, before RotateTowards and DroneHands.
public class MenuScenery : MonoBehaviour
{
    // Camera drift: a slow figure-of-eight, plus a lean towards the mouse
    private const float DriftAmount = 0.12f;
    private const float DriftSpeed = 0.18f;
    private const float ParallaxMove = 0.11f;
    private const float ParallaxTurn = 0.75f;
    private const float FullDroneClosestFactor = 0.40f;
    private const float DetailClosestFactor = 0.20f;

    private Transform cam;
    private Camera menuCamera;
    private readonly List<Renderer> previewRenderers = new List<Renderer>();
    private Vector3 camPosition;
    private Quaternion camRotation;
    private float authoredOrthoSize;
    // Eased camera correction that keeps the drone inside the free screen region (LateUpdate)
    private Vector3 fitOffset;
    private bool fitReady;
    private float fittedOrthoSize;
    private float resumeOrthoSize;
    // 0 = full drone, 1 = cap, 2 = visor, 3 = weapon. Local inspection only.
    internal static int InspectionPart { get; set; }
    private Vector2 lean;

    private Transform model;
    // The menu model's gun, what holds it (aimed at the cursor by the scene), and the model
    private GameObject heldGun;
    private Gun heldForm;
    private sealed class PreviewModel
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
    private readonly System.Collections.Generic.Dictionary<Gun, PreviewModel> previewModels = new();
    private Transform gunHolder, gunOwner;
    private RotateTowards menuAim;
    // Eases the camera between its drifting and still (inspecting) poses, so switching tabs doesn't jump
    private float inspectBlend;
    internal static bool CosmeticTabSelected { get; set; }
    private Quaternion modelRotation;
    private Vector3 modelPosition;
    private float modelYaw;

    // In Customize, the model can be turned round to see the hat from every side: dragged with the
    // mouse or a finger (anywhere off the menu), or with a controller's right stick. It keeps
    // spinning a little after a flick, and turns back to face the camera when Customize closes.
    public static bool Turnable { get; set; }
    private const float DragTurn = 0.45f;     // degrees per pixel dragged
    private float turnYaw, turnSpeed;
    private bool dragging;
    private bool facingForward;
    private int previousPart;
    private int fitPart = -1;
    private float turnDistance;
    private Rect turnRegion;
    private PlayerCap inspectedCap;
    private readonly List<Renderer> capRenderers = new List<Renderer>();
    private float lastDragX;

    private float fadeIn;
    private Volume volume;
    private bool lobbyStageReady;
    private static MenuScenery activeScenery;
    internal static Transform PreviewRoot => Turnable && activeScenery != null && activeScenery.stageOwner == null
        ? activeScenery.model : null;
    // The menu scene is being unloaded (a map is loading over it). Anything built now, from OnDisable or
    // OnDestroy, would outlive the menu and turn up in the map, so restoring the display drone is skipped.
    internal static bool MenuTearingDown => activeScenery == null || !activeScenery.gameObject.scene.isLoaded ||
        activeScenery.gameObject.scene != UnityEngine.SceneManagement.SceneManager.GetActiveScene();
    private bool TearingDown => !gameObject.scene.isLoaded || gameObject.scene != UnityEngine.SceneManagement.SceneManager.GetActiveScene();
    private LobbyShowcase stageOwner;
    private Vector3 savedCameraPosition;
    private Quaternion savedCameraRotation;
    private int savedCullingMask;
    private float savedAspect, savedOrthoSize;
    private bool savedCameraEnabled, savedPostProcessing, savedShadows;
    private RenderTexture savedTarget;
    private MenuBattle savedBattle, battle;
    private bool battleDeferred;

    private static bool EnteringHangar => LobbyRoom.IsScene ||
        NetworkSession.ExpectsMenuParty(NetworkSession.Runner) ||
        NetworkSession.IsPartyTransitionPending(NetworkSession.Runner);
    private DepthOfField menuDof;
    private int liteQuality = int.MinValue;
    private bool savedBattleActive, savedModelActive;
    private RotateTowards savedGunAim;
    private bool savedGunAimEnabled;
    private MenuStation savedStation;
    private Transform borrowedParent;
    private Vector3 borrowedPosition, borrowedScale;
    private Quaternion borrowedRotation;
    private int borrowedSibling;
    private bool borrowed;
    private float menuResumeAt=-1f;
    private Vector3 resumeCameraPosition,resumeModelPosition;
    private Quaternion resumeCameraRotation,resumeModelRotation;
    private bool resumeModelValid;
    private readonly Dictionary<Transform,int> borrowedLayers = new Dictionary<Transform,int>();

    // Borrow the existing dressed menu character, not a clone. The lobby owns its
    // presentation only until paging, suspension or scene teardown returns the lease.
    internal static bool TryBorrowLobbyDrone(LobbyShowcase owner, Transform holder,
        out Transform body, out Transform head, out Transform gun, out DroneBody shell,
        out DroneHands hands, out GunSatellites satellites)
    {
        body=head=gun=null;shell=null;hands=null;satellites=null;
        var scenery=activeScenery;
        if(scenery==null || scenery.stageOwner!=owner || scenery.borrowed || scenery.model==null) return false;
        foreach(var child in scenery.model.GetComponentsInChildren<Transform>(true))
        {
            if(!child.CompareTag("Head") || child.parent==null || child.GetComponent<MeshFilter>()==null) continue;
            var dressed=child.parent.GetComponent<DroneBody>();
            if(dressed==null) continue;
            body=child.parent;head=child;shell=dressed;break;
        }
        if(shell==null) return false;
        var model=scenery.model;
        scenery.borrowedParent=model.parent;scenery.borrowedSibling=model.GetSiblingIndex();
        scenery.borrowedPosition=model.localPosition;scenery.borrowedRotation=model.localRotation;scenery.borrowedScale=model.localScale;
        scenery.borrowedLayers.Clear();
        foreach(var child in model.GetComponentsInChildren<Transform>(true)) scenery.borrowedLayers[child]=child.gameObject.layer;
        holder.position=model.position;
        holder.rotation=model.rotation;
        model.SetParent(holder,true);
        model.localPosition=Vector3.zero;model.localRotation=Quaternion.identity;
        model.gameObject.SetActive(true);
        scenery.borrowed=true;
        gun=scenery.gunHolder;
        if(gun!=null && !gun.IsChildOf(model)) gun=null;
        if(scenery.heldForm!=null && scenery.previewModels.TryGetValue(scenery.heldForm,out PreviewModel preview))
        { hands=preview.hands;satellites=preview.satellites; }
        return true;
    }

    // The borrowed drone keeps the main menu's existing cached weapon models. Only its owner
    // may swap the form, and the showcase refreshes its hands/satellites references afterwards.
    internal static bool PreviewLobbyWeapon(LobbyShowcase owner, int slot, out DroneHands hands, out GunSatellites satellites)
    {
        hands = null; satellites = null;
        var scenery = activeScenery;
        if (scenery == null || scenery.stageOwner != owner || !scenery.borrowed) return false;
        scenery.ShowWeapon(slot);
        if (scenery.heldForm == null || !scenery.previewModels.TryGetValue(scenery.heldForm, out PreviewModel preview)) return false;
        hands = preview.hands; satellites = preview.satellites;
        return true;
    }

    internal static void ReturnLobbyDrone(LobbyShowcase owner)
    {
        var scenery=activeScenery;
        if(scenery==null || scenery.stageOwner!=owner || !scenery.borrowed) return;
        scenery.borrowed=false;
        var model=scenery.model;
        if(model!=null)
        {
            scenery.resumeModelValid=model.gameObject.activeSelf && Vector3.Distance(model.position,scenery.modelPosition)<4f;
            scenery.resumeModelPosition=model.position;scenery.resumeModelRotation=model.rotation;
            model.SetParent(scenery.borrowedParent,false);
            if (model.parent != scenery.borrowedParent)
            {
                // Keep the lease marked broken; the shutdown path will reload the menu.
                scenery.borrowed = true;
                return;
            }
            model.SetSiblingIndex(scenery.borrowedSibling);
            model.localPosition=scenery.borrowedPosition;model.localRotation=scenery.borrowedRotation;model.localScale=scenery.borrowedScale;
            RestoreBorrowedLayers(model,model.gameObject.layer,scenery.borrowedLayers);
            model.gameObject.SetActive(false);
        }
        scenery.borrowedLayers.Clear();
    }

    private static void RestoreBorrowedLayers(Transform root,int inherited,Dictionary<Transform,int> layers)
    {
        int layer=layers.TryGetValue(root,out int previous)?previous:inherited;
        root.gameObject.layer=layer;
        foreach(Transform child in root) RestoreBorrowedLayers(child,layer,layers);
    }
    private Light rimLight, fillLight;
    private Vector3 rimRest, rimTravel;
    private bool holdFrame;
    private float savedRimRange, savedFillRange;
    internal static bool LobbyStageReady => activeScenery != null && activeScenery.lobbyStageReady &&
        activeScenery.model != null && activeScenery.menuCamera != null &&
        activeScenery.gameObject.scene == UnityEngine.SceneManagement.SceneManager.GetActiveScene();

    // A warm return is safe only after the menu owns a live model and camera again.
    internal static bool MenuStageRestored => LobbyStageReady && activeScenery.stageOwner == null &&
        !activeScenery.borrowed && activeScenery.enabled && activeScenery.model.gameObject.activeInHierarchy &&
        activeScenery.menuCamera.enabled;

    private void Awake() => activeScenery = this;

    // Keep the actual authored camera, terrain, lighting and volume. Only hand ownership
    // of camera motion and the player lineup to the lobby; no cloned station or sky.
    internal static bool TryTakeLobbyStage(LobbyShowcase owner, out Camera camera,out Vector3 floor,out Quaternion orientation,out Quaternion authoredAngle,
        out Quaternion modelAngle,out Vector3 weaponOffset,out Quaternion weaponAngle,out Vector3 weaponScale)
    {
        camera=null;floor=Vector3.zero;orientation=Quaternion.identity;authoredAngle=Quaternion.identity;
        modelAngle=Quaternion.Euler(0,180,0);weaponOffset=new Vector3(-.031f,.556f,0);weaponAngle=Quaternion.identity;weaponScale=Vector3.one;
        var scenery = activeScenery;
        if (!LobbyStageReady || owner == null || scenery.stageOwner != null || scenery.menuCamera == null || scenery.model == null) return false;
        camera = scenery.menuCamera;
        scenery.stageOwner = owner;
        scenery.menuResumeAt=-1f;scenery.resumeModelValid=false;
        scenery.savedCameraPosition = camera.transform.position;
        scenery.savedCameraRotation = camera.transform.rotation;
        scenery.savedCullingMask = camera.cullingMask;
        scenery.savedAspect = camera.aspect;
        scenery.savedOrthoSize = camera.orthographicSize;
        scenery.savedCameraEnabled = camera.enabled;
        scenery.savedTarget = camera.targetTexture;
        var data = camera.GetUniversalAdditionalCameraData();
        scenery.savedPostProcessing = data.renderPostProcessing;
        scenery.savedShadows = data.renderShadows;
        scenery.savedModelActive = scenery.model.gameObject.activeSelf;
        Vector3 forward=scenery.camRotation*Vector3.forward;forward.y=0;
        orientation=Quaternion.LookRotation(forward.sqrMagnitude>.001f?forward.normalized:Vector3.forward,Vector3.up);
        authoredAngle=Quaternion.Inverse(orientation)*scenery.camRotation;
        floor=scenery.modelPosition-Vector3.up*.97f;
        scenery.savedStation=FindFirstObjectByType<MenuStation>();
        if(scenery.savedStation!=null)
        {
            floor.y=scenery.savedStation.transform.position.y;
            scenery.savedStation.SetLobbyFraming(true);
        }
        // The original scene's RotateTowards lives on the weapon mount, not MenuScenery.
        // Suspend it before measuring or borrowing the model, and derive the squad mount
        // from its authored neutral pose rather than the pointer's last world-space aim.
        scenery.savedGunAim=scenery.gunHolder!=null?scenery.gunHolder.GetComponent<RotateTowards>():null;
        if(scenery.savedGunAim!=null) scenery.savedGunAimEnabled=scenery.savedGunAim.SuspendForLobby();
        modelAngle=Quaternion.Inverse(orientation)*scenery.modelRotation;
        if(scenery.heldGun!=null)
        {
            Transform gun=scenery.heldGun.transform;
            weaponOffset=scenery.model.InverseTransformPoint(gun.position);
            weaponAngle=Quaternion.Inverse(scenery.model.rotation)*gun.rotation;
            Vector3 scale=scenery.model.lossyScale;
            Vector3 g=gun.lossyScale;
            weaponScale=new Vector3(g.x/Mathf.Max(.001f,scale.x),g.y/Mathf.Max(.001f,scale.y),g.z/Mathf.Max(.001f,scale.z));
        }
        GameSettings.StartingGunChanged-=scenery.HoldStartingGun;
        scenery.enabled=false;
        scenery.model.gameObject.SetActive(false);
        scenery.savedBattle = FindFirstObjectByType<MenuBattle>(FindObjectsInactive.Include);
        if (scenery.savedBattle != null)
        {
            scenery.savedBattleActive = scenery.savedBattle.gameObject.activeSelf;
            scenery.savedBattle.gameObject.SetActive(false);
        }
        // The authored point lights originally covered a single hero. Widen their falloff
        // for the outer bays without adding shadow-casting lights or another render pass.
        if (scenery.rimLight != null)
        { scenery.rimLight.transform.position = scenery.rimRest; scenery.savedRimRange = scenery.rimLight.range; scenery.rimLight.range = 10f; }
        if (scenery.fillLight != null)
        { scenery.savedFillRange = scenery.fillLight.range; scenery.fillLight.range = 10f; }
        Turnable=false;CosmeticTabSelected=false;InspectionPart=0;
        return true;
    }

    internal static void ApplyLobbyCameraQuality(LobbyShowcase owner, bool economical)
    {
        var scenery = activeScenery;
        if (scenery == null || scenery.stageOwner != owner || scenery.menuCamera == null) return;
        var data = scenery.menuCamera.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = scenery.savedPostProcessing && !economical;
        data.renderShadows = scenery.savedShadows && !economical;
    }

    internal static void ReleaseLobbyStage(LobbyShowcase owner)
    {
        var scenery = activeScenery;
        if (scenery == null || scenery.stageOwner != owner) return;
        ReturnLobbyDrone(owner);
        scenery.stageOwner = null;
        Camera camera = scenery.menuCamera;
        if (camera != null)
        {
            if(camera.targetTexture==null && scenery.savedTarget==null && !GameSettings.ReducedMotion)
            {
                scenery.resumeCameraPosition=camera.transform.position;
                scenery.resumeOrthoSize = camera.orthographicSize;
                scenery.resumeCameraRotation=camera.transform.rotation;
                scenery.menuResumeAt=Time.unscaledTime;
            }
            else scenery.menuResumeAt=-1f;
            camera.targetTexture = scenery.savedTarget;
            if (scenery.savedTarget == null) camera.ResetAspect();
            else camera.aspect = scenery.savedAspect;
            camera.cullingMask = scenery.savedCullingMask;
            camera.orthographicSize = scenery.savedOrthoSize;
            camera.transform.SetPositionAndRotation(scenery.savedCameraPosition, scenery.savedCameraRotation);
            camera.enabled = scenery.savedCameraEnabled;
            var data = camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = scenery.savedPostProcessing;
            data.renderShadows = scenery.savedShadows;
        }
        if (scenery.rimLight != null) scenery.rimLight.range = scenery.savedRimRange;
        if (scenery.fillLight != null) scenery.fillLight.range = scenery.savedFillRange;
        if (scenery.model != null) scenery.model.gameObject.SetActive(scenery.savedModelActive);
        if (scenery.savedBattle != null) scenery.savedBattle.gameObject.SetActive(scenery.savedBattleActive);
        scenery.savedBattle = null;
        scenery.savedTarget = null;
        if(scenery.savedStation!=null) scenery.savedStation.SetLobbyFraming(false);
        scenery.savedStation=null;
        if(scenery.savedGunAim!=null) scenery.savedGunAim.ResumeFromLobby(scenery.savedGunAimEnabled);
        scenery.savedGunAim=null;
        scenery.enabled = true;
        GameSettings.StartingGunChanged -= scenery.HoldStartingGun;
        GameSettings.StartingGunChanged += scenery.HoldStartingGun;
    }

    public static void Create()
    {
        if (FindAnyObjectByType<MenuScenery>() != null) return;
        new GameObject("Menu Scenery").AddComponent<MenuScenery>();
    }

    private void Start()
    {
        Camera main = Camera.main;
        if (main != null)
        {
            menuCamera = main;
            cam = main.transform;
            camPosition = cam.position;
            camRotation = cam.rotation;
            authoredOrthoSize = main.orthographicSize;
        }

        Player player = FindAnyObjectByType<Player>(FindObjectsInactive.Include);
        if (player != null)
        {
            model = player.transform;
            modelRotation = model.rotation;
            modelPosition = model.position;
        }

        // The model holds the starting gun. Picking another in Customize swaps it at once.
        FindHeldGun();
        // The menu scene's model has no Player script: it's the one holding the gun. It breathes and
        // glances towards the cursor (see Update).
        if (model == null && gunOwner != null)
        {
            model = gunOwner;
            modelRotation = model.rotation;
            modelPosition = model.position;
        }
        if (model != null && cam != null)
        {
            modelPosition += cam.right * 0.65f;
            model.position = modelPosition;
        }
        HoldStartingGun();
        GameSettings.StartingGunChanged += HoldStartingGun;

        // The lunar station backdrop; the old dusk fog only if it couldn't be built
        if (!MenuStation.Create(main, model)) SetMood();
        AddRimLight();
        volume = CreateVolume(main);

        // A few bots fighting in the background, behind the model
        // The hangar disables the background battle. Avoid building a second squad on return.
        battleDeferred = EnteringHangar;
        if (!battleDeferred) battle = MenuBattle.Create(main, model);
        ApplyLite();
        lobbyStageReady=true;
    }

    // The menu scene's model holds a pistol placed in the scene. Swap it for the starting gun (the
    // same model a match would show) and give it hand-orbs and floating pieces, in the logo's colour.
    // The menu scene's model is a copy of the player with its scripts removed, holding a pistol
    // placed in the scene: the one object there with a gun's Sway on it
    private void FindHeldGun()
    {
        foreach (Sway sway in FindObjectsByType<Sway>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (sway.transform.parent == null) continue;
            heldGun = sway.gameObject;
            gunHolder = sway.transform.parent;
            menuAim = gunHolder.GetComponent<RotateTowards>();
            gunOwner = gunHolder.root;
            return;
        }
    }

    // Swaps the held gun for the starting gun (the same model a match would show), held still, with
    // hand-orbs and floating pieces in the logo's colour
    private void HoldStartingGun() => ShowWeapon(-1);

    // Pointer hover and controller focus are previews, not profile writes.
    internal static void PreviewWeapon(int slot)
    {
        MenuScenery scenery = FindFirstObjectByType<MenuScenery>();
        if (scenery != null) scenery.ShowWeapon(slot);
    }

    internal static void StopWeaponPreview()
    {
        MenuScenery scenery = FindFirstObjectByType<MenuScenery>();
        if (scenery != null && scenery.heldForm != null && scenery.previewModels.TryGetValue(scenery.heldForm, out PreviewModel preview))
            preview.satellites.ResetDisplayShot();
    }

    internal static void AnimateWeaponPreview()
    {
        MenuScenery scenery = FindFirstObjectByType<MenuScenery>();
        if (scenery != null && scenery.heldForm != null && scenery.previewModels.TryGetValue(scenery.heldForm, out PreviewModel preview))
            preview.satellites.PlayPreviewBurst();
    }

    // Customize: the menu drone shows the gesture just picked
    internal static void PreviewGesture(int gesture)
    {
        MenuScenery scenery = activeScenery;
        if (scenery == null || scenery.heldForm == null || !scenery.previewModels.TryGetValue(scenery.heldForm, out PreviewModel preview) || preview.hands == null) return;
        Transform head = null;
        foreach (Transform child in scenery.model.GetComponentsInChildren<Transform>())
            if (child.CompareTag("Head") && child.GetComponent<MeshFilter>() != null) { head = child; break; }
        preview.hands.Perform((HandVariants.Gesture)gesture, Random.Range(0, 1000), head);
    }

    private void ShowWeapon(int previewSlot)
    {
        if (gunHolder == null || TearingDown) return;
        GameObject prefab = Resources.Load<GameObject>("Player");
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        if (weapon == null || weapon.loadout == null || weapon.loadout.Length == 0) return;
        int slot = previewSlot >= 0 && previewSlot < weapon.loadout.Length ? previewSlot : weapon.PreferredStartingSlot;
        Gun gun = weapon.loadout[slot];
        if (gun == null || gun.prefab == null || (heldGun != null && heldForm == gun)) return;
        if (heldForm != null && previewModels.TryGetValue(heldForm, out PreviewModel previous))
            previous.SetActive(false);

        if (!previewModels.TryGetValue(gun, out PreviewModel preview))
        {
            GameObject model;
            if (heldForm == null && heldGun != null && heldGun.name == gun.prefab.name)
            {
                model = heldGun;
                GunModel.Build(model, gun);
            }
            else
            {
                model = Instantiate(gun.prefab, gunHolder, false);
                model.name = gun.prefab.name;
                GunModel.Build(model, gun);
                if (heldGun != null)
                {
                    model.transform.localPosition = heldGun.transform.localPosition;
                    model.transform.localRotation = heldGun.transform.localRotation;
                    model.transform.localScale = heldGun.transform.localScale;
                    if (heldForm == null) { heldGun.SetActive(false); Destroy(heldGun); }
                }
            }
            foreach (Sway sway in model.GetComponentsInChildren<Sway>(true)) sway.enabled = false;
            foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (LineRenderer line in model.GetComponentsInChildren<LineRenderer>(true)) line.enabled = false;
            preview = new PreviewModel
            {
                model = model,
                hands = DroneHands.AttachToDisplay(gunOwner, model, PlayerCap.LogoColor),
                satellites = GunSatellites.AttachToDisplay(gunOwner, model, gun, PlayerCap.LogoColor)
            };
            preview.satellites.FollowProfile = true;
            previewModels.Add(gun, preview);
        }
        heldForm = gun;
        heldGun = preview.model;
        preview.SetActive(true);
    }

    // Fallback mood without the station: fog the colour of a sunset horizon, so the floor melts into it
    private static void SetMood()
    {
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.60f, 0.50f, 0.52f);
        RenderSettings.fogDensity = 0.011f;
    }

    // A cool earthlight from behind and to the side, so the player stands out from the dark sky
    private void AddRimLight()
    {
        if (model == null || cam == null) return;
        Vector3 toCamera = camPosition - modelPosition;
        toCamera.y = 0f;
        Vector3 back = -toCamera.normalized;
        Vector3 side = Vector3.Cross(Vector3.up, back);

        Light rim = rimLight = new GameObject("Rim Light").AddComponent<Light>();
        rim.transform.SetParent(transform, false);
        rim.type = LightType.Point;
        rim.color = new Color(0.62f, 0.78f, 1f);
        rim.intensity = 6f;
        rim.range = 6f;
        rim.shadows = LightShadows.None;
        rimRest = rim.transform.position = modelPosition + back * 1.6f + side * 1.2f + Vector3.up * 1.4f;
        rimTravel = side * .85f;

        // A cool fill from the camera side, so the front isn't flat
        Light fill = fillLight = new GameObject("Fill Light").AddComponent<Light>();
        fill.transform.SetParent(transform, false);
        fill.type = LightType.Point;
        fill.color = new Color(0.55f, 0.75f, 1f);
        fill.intensity = 1.5f;
        fill.range = 6f;
        fill.shadows = LightShadows.None;
        fill.transform.position = modelPosition - back * 2.5f - side * 1.5f + Vector3.up * 1.8f;
    }

    // Soft focus beyond the player and a stronger vignette, on the menu only
    private Volume CreateVolume(Camera main)
    {
        Volume volume = new GameObject("Menu Look").AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = 50f;
        volume.weight = 1f;

        VolumeProfile profile = ScriptableObject.CreateInstance<VolumeProfile>();
        DepthOfField dof = profile.Add<DepthOfField>(true);
        dof.mode.Override(DepthOfFieldMode.Gaussian);
        // Gentle and far off, so the station softens but the Earth and the stars stay crisp-ish
        dof.gaussianStart.Override(16f);
        dof.gaussianEnd.Override(120f);
        dof.gaussianMaxRadius.Override(0.7f);
        dof.highQualitySampling.Override(false);
        menuDof = dof;

        Vignette vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.32f);
        vignette.smoothness.Override(0.45f);

        volume.sharedProfile = profile;
        if (main != null) main.GetUniversalAdditionalCameraData().renderPostProcessing = true;
        return volume;
    }

    // Phones and Low quality skip the background battle and the depth of field: decoration that
    // costs battery and frame time on the devices least able to spare it
    private void ApplyLite()
    {
        liteQuality = QualitySettings.GetQualityLevel();
        bool lite = UITheme.IsPhone || liteQuality <= 0;
        if (menuDof != null) menuDof.active = !lite;
        if (battle != null && battle.gameObject.activeSelf == lite) battle.gameObject.SetActive(!lite);
    }

    private void Update()
    {
        // The stage disables this component while it owns the camera. A warm exit restores it.
        if (battleDeferred && stageOwner == null && !EnteringHangar && !LoadingScreen.Covering)
        {
            battleDeferred = false;
            battle = MenuBattle.Create(menuCamera, model);
            ApplyLite();
        }
        else if (QualitySettings.GetQualityLevel() != liteQuality) ApplyLite();
        float time = Time.unscaledTime;
        if (rimLight != null)
            rimLight.transform.position = rimRest + rimTravel * (Turnable && !GameSettings.ReducedMotion ? Mathf.Sin(time * .88f) : 0f);
        // Update runs before the wardrobe. Keep the same decision for LateUpdate.
        holdFrame = Turnable && CustomizeMenu.HoldingLook && fitReady;
        if (holdFrame) return;
        float dt = Time.unscaledDeltaTime;

        // Mouse position from the screen centre, -1 to 1 (centred when there's no mouse)
        Vector2 mouse = Vector2.zero;
        Mouse device = Mouse.current;
        // Not on a touch screen: a tap on a menu button isn't somewhere to look
        bool touch = Browser.LastPointerType == Browser.PointerTouch || (Touchscreen.current != null && Touchscreen.current.press.isPressed);
        if (device != null && !touch && Screen.width > 0 && Screen.height > 0)
        {
            Vector2 pointer = device.position.ReadValue();
            mouse = new Vector2(pointer.x / Screen.width * 2f - 1f, pointer.y / Screen.height * 2f - 1f);
            mouse = Vector2.ClampMagnitude(mouse, 1.4f);
        }
        lean = Vector2.Lerp(lean, mouse, 1f - Mathf.Exp(-dt * 2.5f));
        // Reduced motion: a still camera (no drift, lean or settle); the model still turns in Customize
        inspectBlend = Mathf.MoveTowards(inspectBlend, Turnable && (CosmeticTabSelected || InspectionPart != 0) ? 1f : 0f, dt * 2.5f);
        float motion = GameSettings.ReducedMotion ? 0f : 1f - Mathf.SmoothStep(0f, 1f, inspectBlend);

        // Ease in from a little further back as the menu opens
        fadeIn = Mathf.MoveTowards(fadeIn, 1f, dt * 0.6f);
        float settle = (1f - Mathf.SmoothStep(0f, 1f, fadeIn)) * motion;

        if (cam != null)
        {
            Vector3 drift = new Vector3(Mathf.Sin(time * DriftSpeed), Mathf.Sin(time * DriftSpeed * 2f) * 0.5f, 0f) * DriftAmount * motion;
            Vector2 tilt = lean * motion;
            Vector3 offset = camRotation * (drift + new Vector3(tilt.x * ParallaxMove, tilt.y * ParallaxMove * 0.5f, -settle * 0.8f));
            if (menuCamera != null && menuCamera.orthographic) menuCamera.orthographicSize = authoredOrthoSize;
            cam.position = camPosition + offset;
            cam.rotation = camRotation * Quaternion.Euler(-tilt.y * ParallaxTurn * 0.6f, tilt.x * ParallaxTurn, Mathf.Sin(time * DriftSpeed * 0.7f) * 0.4f * motion);
        }

        if (model != null)
        {
            // Glance towards the cursor, and breathe
            modelYaw = Mathf.Lerp(modelYaw, Turnable ? 0f : -lean.x * 14f * motion, 1f - Mathf.Exp(-dt * 3f));
            Turn(dt);
            model.rotation = Quaternion.Euler(0f, modelYaw + turnYaw, 0f) * modelRotation;
            model.position = modelPosition + Vector3.up * (Mathf.Sin(time * 1.6f) * 0.012f * motion);
        }
    }

    // After menu layout and the model's animations, fit the drone (body, cap and gun) into the free
    // region. The volume measured is stable: the body in the model's own space, the weapon in its authored
    // resting pose (so aiming at the cursor doesn't change it), and the hover glow and jet flames left out.
    // Fit the current turn in Customize and hold the widest fit during a spin. Only the weapon close-up needs the full sweep
    // around the mount. The correction eases from the animated camera pose every frame.
    private void LateUpdate()
    {
        if (holdFrame || menuCamera == null || cam == null) return;
        Vector3 start = cam.position;
        Vector3 wanted = FitCorrection(out bool fitted);
        // A loading overlay can temporarily hide both columns. Hold the last fit until
        // layout returns instead of zooming out and back in during the handoff.
        if (!fitted && fitReady)
        {
            wanted = fitOffset;
            if (menuCamera.orthographic) menuCamera.orthographicSize = fittedOrthoSize;
        }
        float blend = GameSettings.ReducedMotion || menuResumeAt >= 0f ? 1f : 1f - Mathf.Exp(-Time.unscaledDeltaTime * 8f);
        fitOffset = fitReady ? Vector3.Lerp(fitOffset, wanted, blend) : wanted;
        if (menuCamera.orthographic)
        {
            float desired = menuCamera.orthographicSize;
            fittedOrthoSize = fitReady ? Mathf.Lerp(fittedOrthoSize, desired, blend) : desired;
            menuCamera.orthographicSize = fittedOrthoSize;
        }
        fitReady |= fitted;
        cam.position = start + fitOffset;
        if(menuResumeAt>=0f)
        {
            float t=GameSettings.ReducedMotion?1f:Mathf.Clamp01((Time.unscaledTime-menuResumeAt)/.5f);
            float eased=Mathf.SmoothStep(0,1,t);
            // Fit the destination first. Blending the model before the fit makes
            // the returning camera chase an already interpolated position.
            if (resumeModelValid && model != null)
            {
                model.position = Vector3.Lerp(resumeModelPosition, model.position, eased);
                model.rotation = Quaternion.Slerp(resumeModelRotation, model.rotation, eased);
            }
            cam.position = Vector3.Lerp(resumeCameraPosition, cam.position, eased);
            if (menuCamera.orthographic)
                menuCamera.orthographicSize = Mathf.Lerp(resumeOrthoSize, menuCamera.orthographicSize, eased);
            cam.rotation=Quaternion.Slerp(resumeCameraRotation,cam.rotation,eased);
            if(t>=1f){menuResumeAt=-1f;resumeModelValid=false;}
        }

        // A panel can move faster than the camera blend. Refit at the actual
        // interpolated pose when even the resting weapon would cross its edge.
        if (fitted && menuAim != null && menuAim.RestOutside(menuCamera))
        {
            Vector3 correction = FitCorrection(out bool valid);
            if (valid)
            {
                cam.position += correction;
                if (menuResumeAt < 0f)
                {
                    fitOffset = cam.position - start;
                    if (menuCamera.orthographic) fittedOrthoSize = menuCamera.orthographicSize;
                }
            }
        }
    }

    private Vector3 FitCorrection(out bool fitted)
    {
        fitted = false;
        Launcher launcher = Launcher.Instance;
        if (model == null || launcher == null || !launcher.TryGetDroneDisplayRect(out Rect region)) return Vector3.zero;
        float inset = Mathf.Min(region.width, region.height) * .03f;
        region = Rect.MinMaxRect(region.xMin + inset, region.yMin + inset, region.xMax - inset, region.yMax - inset);
        if (region.width <= 0f || region.height <= 0f) return Vector3.zero;
        // A preview swap destroys the previous PlayerCap. Only traverse the new
        // cap once, but measure its moving pieces in their live poses.
        bool capView = Turnable && InspectionPart == 1;
        if (capView && (inspectedCap == null || !inspectedCap.gameObject.activeInHierarchy ||
            !inspectedCap.transform.IsChildOf(model)))
        {
            inspectedCap = model.GetComponentInChildren<PlayerCap>();
            capRenderers.Clear();
            if (inspectedCap != null) inspectedCap.GetComponentsInChildren<Renderer>(true, capRenderers);
        }
        if (!capView)
            model.GetComponentsInChildren<Renderer>(false, previewRenderers);
        Bounds local = default;
        float gunRadius = 0f;
        bool inspect = Turnable && InspectionPart != 0 &&
            MeasureModel(out local, out gunRadius, InspectionPart == 3, InspectionPart);
        bool weaponView = inspect && InspectionPart == 3;
        bool resting = !inspect && menuAim != null && menuAim.isActiveAndEnabled;
        if (resting)
        {
            menuAim.BeginFit(region);
            // Keep projection roundoff inside the inclusive/exclusive screen edges.
            if (region.width > 4f && region.height > 4f)
                region = Rect.MinMaxRect(region.xMin + 1f, region.yMin + 1f, region.xMax - 1f, region.yMax - 1f);
        }
        if (!inspect)
        {
            if (capView)
                model.GetComponentsInChildren<Renderer>(false, previewRenderers);
            if (!MeasureModel(out local, out gunRadius, false, resting: resting)) return Vector3.zero;
        }
        if (weaponView) local = SweptAroundAxis(local);

        // Measure each side of the free rectangle at unit depth. For a perspective
        // camera the edges grow linearly with depth, including on off-centre panels.
        bool ortho = menuCamera.orthographic;
        Vector3 ScreenCorner(float x, float y) => cam.InverseTransformPoint(
            menuCamera.ScreenToWorldPoint(new Vector3(x, y, 1f)));
        Vector3 low = ScreenCorner(region.xMin, region.yMin);
        Vector3 high = ScreenCorner(region.xMax, region.yMax);
        if (high.x <= low.x || high.y <= low.y) return Vector3.zero;
        Vector3 center = model.TransformPoint(local.center);
        float depth = Vector3.Dot(center - cam.position, cam.forward);
        if (depth <= menuCamera.nearClipPlane) return Vector3.zero;

        float left = float.PositiveInfinity, right = float.NegativeInfinity;
        float bottom = float.PositiveInfinity, top = float.NegativeInfinity;
        float nearest = float.PositiveInfinity;
        void Include(Vector3 world, float radius)
        {
            Vector3 p = cam.InverseTransformDirection(world - center);
            float z = ortho ? 0f : p.z;
            float Reach(float slope) => (ortho || radius == 0f) ? radius : radius * Mathf.Sqrt(1f + slope * slope);
            left = Mathf.Min(left, p.x - low.x * z - Reach(low.x));
            right = Mathf.Max(right, p.x - high.x * z + Reach(high.x));
            bottom = Mathf.Min(bottom, p.y - low.y * z - Reach(low.y));
            top = Mathf.Max(top, p.y - high.y * z + Reach(high.y));
            nearest = Mathf.Min(nearest, p.z - radius);
        }

        Quaternion unturn = weaponView ? Quaternion.Euler(0f, -turnYaw, 0f) : Quaternion.identity;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = local.center + Vector3.Scale(local.extents,
                new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
            Include(model.TransformPoint(unturn * corner), 0f);
        }
        // Fit the gun separately. A combined box invents wide corners at the
        // front of the drone and pulls the camera back as the pointer moves.
        if (!inspect && gunRadius > 0f)
            Include(gunHolder.position, gunRadius);

        float requiredSize = Mathf.Max((right - left) / (high.x - low.x), (top - bottom) / (high.y - low.y));
        float initial = ortho ? 1f : depth;
        float closest = weaponView ? .68f : inspect ? DetailClosestFactor : FullDroneClosestFactor;
        // Wide panels can leave less than a third of the screen for the hero.
        // The decorative zoom limit must not push the muzzle behind a panel.
        float scale = Mathf.Max(requiredSize, initial * closest);
        if (weaponView) scale = Mathf.Min(scale, initial * 1.5f);
        if (!ortho) scale = Mathf.Max(scale, menuCamera.nearClipPlane + .05f - nearest);

        // Hold the widest fit reached in one gesture, including the flick after release.
        // Measure from the rotation axis, since the asymmetric bounds orbit it. Use
        // absolute ortho units so an extra edge correction cannot compound the zoom.
        int part = inspect ? InspectionPart : 0;
        float offset = ortho ? 0f : Vector3.Dot(center - model.position, cam.forward);
        float distance = ortho ? menuCamera.orthographicSize * scale : scale - offset;
        if (Turnable && !weaponView && fitPart == part && turnRegion == region &&
            (dragging || Mathf.Abs(turnSpeed) > 2f || facingForward))
        {
            distance = Mathf.Max(distance, turnDistance);
            scale = ortho ? distance / menuCamera.orthographicSize : distance + offset;
        }
        fitPart = Turnable ? part : -1;
        turnRegion = region;
        turnDistance = distance;
        if (ortho) menuCamera.orthographicSize *= scale;
        else depth = scale;
        // Split spare room equally on both sides, even when the weapon is asymmetric.
        float xOffset = (left + right - (low.x + high.x) * scale) * .5f;
        float yOffset = (bottom + top - (low.y + high.y) * scale) * .5f;
        // In narrow side panels lift the drone into the spare space above it.
        // Limit the shift by the measured clearance above the tallest hat.
        if (!inspect && region.width < region.height)
        {
            float spare = Mathf.Max(0f, (high.y - low.y) * scale - (top - bottom));
            yOffset -= Mathf.Min(spare * .2f, (high.y - low.y) * scale * .065f);
        }
        fitted = true;
        return center - cam.position + cam.rotation * new Vector3(xOffset, yOffset, -depth);
    }

    // The drone's framing volume in the model's own space
    private bool MeasureModel(out Bounds local, out float gunRadius, bool includeGun, int part = 0, bool resting = false)
    {
        local = default;
        bool found = false;
        gunRadius = 0f;
        Matrix4x4 worldToModel = model.worldToLocalMatrix;
        Vector3 gunPivot = gunHolder != null ? gunHolder.position : Vector3.zero;
        Matrix4x4 toMount = resting ? gunHolder.worldToLocalMatrix : Matrix4x4.identity;
        Matrix4x4 rest = resting ? worldToModel * menuAim.RestingMatrix : Matrix4x4.identity;
        foreach (Renderer renderer in (part == 1 ? capRenderers : previewRenderers))
        {
            if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                (menuCamera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                !(renderer is MeshRenderer || renderer is SkinnedMeshRenderer) || Ignored(renderer.transform))
                continue;
            if (part == 1 && !renderer.gameObject.activeInHierarchy) continue;
            if (part == 2 && renderer.transform.name != "Face") continue;
            Bounds b = part == 2 ? DroneBody.ScreenBounds(renderer.transform) : renderer.localBounds;
            Matrix4x4 world = renderer.localToWorldMatrix;
            Matrix4x4 toModel = worldToModel * world;
            bool gun = gunHolder != null && renderer.transform.IsChildOf(gunHolder);
            if (gun && resting)
            {
                Matrix4x4 mounted = toMount * world;
                menuAim.IncludeWeapon(b, mounted);
                continue;
            }
            if (part == 3 && !gun) continue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents,
                    new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                if (gun && !resting)
                {
                    gunRadius = Mathf.Max(gunRadius, Vector3.Distance(world.MultiplyPoint3x4(corner), gunPivot));
                    continue;
                }
                Vector3 p = toModel.MultiplyPoint3x4(corner);
                if (!found) { local = new Bounds(p, Vector3.zero); found = true; }
                else local.Encapsulate(p);
            }
        }
        if (resting) menuAim.IncludeRestBounds(rest, ref local, ref found);
        if (includeGun && gunRadius > 0f)
        {
            Vector3 pivot = model.InverseTransformPoint(gunHolder.position);
            Bounds sphere = new Bounds(pivot, Vector3.one * (2f * gunRadius / Mathf.Max(0.0001f, model.lossyScale.x)));
            if (!found) { local = sphere; found = true; }
            else local.Encapsulate(sphere);
        }
        if (found && part != 0) local.Expand(local.size * 0.14f);
        return found;
    }

    // The ground glow and the jet flames pulse and flicker: not part of the drone's silhouette
    private bool Ignored(Transform t)
    {
        for (; t != null && t != model; t = t.parent)
        {
            string label = t.name;
            // These animated siblings follow the weapon. Their current world poses
            // would otherwise move the body bounds on every aim or demo shot.
            if (label == "Drone Hands" || label == "Gun Satellites") return true;
            if (label == "Hover Glow" || label == "Lift Flame" || label == "Push Flames") return true;
        }
        return false;
    }

    // The box round everything the volume covers at any turn about the model's upright axis (the model
    // stands upright, so turning it is a turn about its own up axis through its origin)
    private static Bounds SweptAroundAxis(Bounds local)
    {
        float radius = 0f;
        for (int i = 0; i < 4; i++)
        {
            Vector2 corner = new Vector2((i & 1) == 0 ? local.min.x : local.max.x, (i & 2) == 0 ? local.min.z : local.max.z);
            radius = Mathf.Max(radius, corner.magnitude);
        }
        return new Bounds(new Vector3(0f, local.center.y, 0f), new Vector3(2f * radius, local.size.y, 2f * radius));
    }

    // Turns the model round while Customize is open (see Turnable), or back to face the camera
    private void Turn(float dt)
    {
        if (dt <= 0f) return;
        int part = Turnable ? InspectionPart : 0;
        if (part != previousPart)
        {
            previousPart = part;
            facingForward = part == 2;
            if (facingForward)
            {
                dragging = false;
                turnSpeed = 0f;
            }
        }
        if (!Turnable)
        {
            dragging = false;
            turnSpeed = 0f;
            turnYaw = Mathf.LerpAngle(turnYaw, 0f, 1f - Mathf.Exp(-dt * 5f));
            if (Mathf.Abs(Mathf.DeltaAngle(turnYaw, 0f)) < 0.05f) turnYaw = 0f;
            return;
        }

        // Dragging: started off the menu, so dragging a slider or scrolling the hat list doesn't turn it.
        // Dragging right turns the model's front to the right.
        Pointer pointer = Pointer.current;
        bool held = pointer != null && pointer.press.isPressed;
        if (held && pointer.press.wasPressedThisFrame)
        {
            UnityEngine.EventSystems.EventSystem events = UnityEngine.EventSystems.EventSystem.current;
            dragging = events == null || !events.IsPointerOverGameObject();
            lastDragX = pointer.position.ReadValue().x;
        }
        if (!held) dragging = false;
        Gamepad pad = Gamepad.current;
        float stick = pad != null ? pad.rightStick.ReadValue().x : 0f;
        if (dragging || Mathf.Abs(stick) > .15f) facingForward = false;
        if (facingForward)
        {
            turnYaw = Mathf.LerpAngle(turnYaw, 0f, 1f - Mathf.Exp(-dt * 12f));
            if (GameSettings.ReducedMotion || Mathf.Abs(Mathf.DeltaAngle(turnYaw, 0f)) < .1f)
            {
                turnYaw = 0f;
                facingForward = false;
            }
            return;
        }
        if (dragging)
        {
            float x = pointer.position.ReadValue().x;
            float step = MenuRules.PreviewTurnDegrees(x - lastDragX, DragTurn);
            lastDragX = x;
            turnYaw += step;
            // Its speed, for the spin it keeps after letting go
            turnSpeed = MenuRules.PreviewSpinSpeed(turnSpeed,step,dt,true,0f);
            return;
        }

        turnSpeed = MenuRules.PreviewSpinSpeed(turnSpeed,0f,dt,false,stick);
        turnYaw = Mathf.Repeat(turnYaw + turnSpeed * dt + 180f, 360f) - 180f;
    }

    private void OnDestroy()
    {
        if (activeScenery == this) activeScenery = null;
        Turnable = false;
        CosmeticTabSelected = false;
        InspectionPart = 0;
        GameSettings.StartingGunChanged -= HoldStartingGun;
        if (volume != null)
        {
            if (volume.sharedProfile != null) Destroy(volume.sharedProfile);
            Destroy(volume.gameObject);
        }
    }
}
