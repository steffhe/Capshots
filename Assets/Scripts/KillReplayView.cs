using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.SceneManagement;

// Cosmetic drivers share the clip clock, including the slowed last second.
// All effect instances register once for their lifetime. Inactive pool entries are ignored.
internal static class ReplayEffectRegistry
{
    private static readonly HashSet<Component> effects = new HashSet<Component>();
    internal static HashSet<Component> Effects => effects;
    internal static void Register(Component effect) => effects.Add(effect);
    internal static void Unregister(Component effect) => effects.Remove(effect);
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => effects.Clear();
}

internal sealed class ReplayGunClock
{
    public float Time, Delta;
    // Whose gun it is and the match tick the clip starts on, which pick the hands' variations (HandVariants)
    public int Actor = -1;
    public float FirstTick;
    public float LastShot = -1f;
    public bool Aiming;
    public float Cook = -1f, Throw = -1f;
    public float Reload = -1f, Energy = 1f, CellSwapTime = 1.5f;
}

// Reconstructs a kill with a first-person camera and a cosmetic victim. Live simulation keeps running.
// Live effects are hidden from the replay camera while it draws; live audio is ducked under the replay's own,
// and the replay camera listens itself when no live camera does. A cap snatch plays on until the cap's flip.
internal sealed class KillReplayView : MonoBehaviour
{
    private KillReplayClip clip;
    // The sight mount, world camera and scope lens have separate response times in live play.
    private struct AimState
    {
        public float Pose, Sight, Fov, Lens, Scope;
    }

    private readonly AimState[] aimAtTick = new AimState[KillReplayClip.HighlightWindowTicks + 1];
    private float aimingSwayMultiplier;
    private float startOffset;
    private bool firstDraw = true;
    private bool contextOnly;
    private Transform worldRoot;
    private Transform WorldRoot
    {
        get
        {
            if (worldRoot == null)
            {
                worldRoot = new GameObject("Replay World").transform;
                worldRoot.SetParent(transform, false);
                worldRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            }
            return worldRoot;
        }
    }
    private Transform victim, body, head;
    private DroneBody victimShell;
    private Player playerTemplate;
    private float stanceProgress, slideProgress;
    private Camera gunCamera;
    private HeldGun attacker, defender;
    private Vector3 victimMountPosition;

    private sealed class HeldGun
    {
        public Transform Mount, Model, Anchor, Hip, Ads;
        public GunSatellites Parts;
        private int finish;
        public int Finish
        {
            get => finish;
            set
            {
                finish = value;
                if (Parts != null) Parts.DisplayFinish = value;
            }
        }
        public LineRenderer BeamTemplate;
        public Gun Form;
        public GunMorph Morph;
        public float RecoveryTime, SwayRecovery;
        public Vector3 Stroke;
        // How far the gun is pulled back from a wall (Player.PoseGunAgainstWalls)
        public float Tuck;
        public Vector3 Muzzle => BeamTemplate != null ? BeamTemplate.transform.position : Mount.position;
        public readonly GunFlash Flash = new GunFlash();
        public int Layer;
        public Color Color;
        // The hands' look: the drone's skin, and whether it's in its team's colour
        public int Skin, HandStyle;
        public bool Teams;
        public readonly ReplayGunClock Clock = new ReplayGunClock();
        public DroneHands Hands;
        // Gun Game's unarmed step: only the hands show, like Weapon.ShowUnarmed
        public bool Unarmed;
        // The model's own Anchor pose (a change of form moves the new model's anchor to the old one's)
        public Vector3 AnchorHome;
        public Quaternion AnchorTurn;
    }
    private Color victimColor;
    private bool teamMode;
    private int victimHat;
    private PlayerCap victimReplayHat;
    private Scene deathScene;
    private PhysicsScene deathPhysics;
    private DeadPlayer ragdoll;
    private KillSpark discharge;
    private CapPickup replayCap;
    private bool replayCapTracked;
    private sealed class PickupView
    {
        public CapPickup Pickup;
        public PlayerCap Carried;
        public bool Finished;
    }
    private PickupView[] pickupViews;
    private sealed class FxGrenadeTrack
    {
        public int Actor, Id, EndKind;
        public float End = float.PositiveInfinity;
        public Vector3 EndPosition;
        public readonly List<Vector4> Samples = new List<Vector4>();
        public readonly List<Vector2> States = new List<Vector2>();
        public PlasmaGrenade Grenade;
        public PlasmaBlast Blast;
        public bool Finished, Primary;
    }
    private readonly Dictionary<int, FxGrenadeTrack> fxGrenades = new Dictionary<int, FxGrenadeTrack>();
    private readonly List<(WarpFlash Warp, float Start)> replayWarps = new List<(WarpFlash, float)>();
    private readonly Dictionary<int, Renderer> replayGlass = new Dictionary<int, Renderer>();
    private readonly HeistBaseView[] replayBases = new HeistBaseView[2];
    private readonly bool[] replayBaseHome = new bool[2];
    private readonly int[] replayBaseScores = new int[2];
    private int nextFx;
    private bool fxInitialized;
    private ExtraDrone worldAttacker;
    private float deathSimulated;
    private static int nextDeathScene;
    private Camera replayCamera;
    internal Camera View => replayCamera;
    private Gun[] forms;
    private PlayerSounds gunSounds, returnFire;
    private AudioListener liveListener, ownListener;
    private bool createdReplayListener, originalListenerEnabled;
    private readonly List<AudioListener> suspendedListeners = new List<AudioListener>();
    private float nextListenerScan;
    private AudioSource blastSound, hitSound;
    private bool attackerReloading;
    // Live effects (shots, grenades, caps, sparks) made after the kill hidden from the replay camera
    // while it draws, so only the replay's own copies show (BeginCamera, EndCamera)

    private readonly Collider[] replayCollisionBuffer = new Collider[256];
    private readonly HashSet<Scene> replayPhysicsScenes = new HashSet<Scene>();

    private readonly List<Renderer> hiddenLive = new List<Renderer>();
    private readonly List<Light> hiddenLights = new List<Light>();
    private readonly List<Light> lightBuffer = new List<Light>();
    private readonly List<Renderer> rendererBuffer = new List<Renderer>();
    private readonly List<ReplayBeam> beams = new List<ReplayBeam>();
    private int nextShot;
    private readonly KillReplayClip.FirePose?[] triggers = new KillReplayClip.FirePose?[KillReplayClip.HighlightMaxShots];
    private readonly Vector4[] fieldHits = new Vector4[BoundaryField.MaxRipples];
    private readonly Vector4[] shaderHits = new Vector4[BoundaryField.MaxRipples];
    private int nextFieldHit;
    private GameObject markPrefab;

    private struct ReplayBeam
    {
        public BeamFade Fade;
        public float Started;
    }
    private Vector3 chaseHeading;
    private float chaseSide;
    private float respawnFadeEnd = -1f;
    private float respawnBridge;

    // Only bridge a short gap. A recent attacker spawn can leave several seconds of
    // spectator time. Sample once so a stalled host clock cannot extend the hold.
    private static float RespawnBridge(float playback, float remaining)
    {
        float gap = remaining - playback;
        return remaining > 0f && gap <= .85f ? Mathf.Max(0f, gap + .18f) : 0f;
    }
    private PlasmaGrenade projectile;
    private PlasmaBlast blast;
    private RectTransform overlay;
    private Image entryFade;
    internal bool ExitRequested { get; private set; }
    private void SkipDeathReplay() => ExitRequested = true;
    private Text respawnLabel, replayTimeLabel;
    private int shownReplayTenths = -1, shownReplayPhase = -1;
    private RectTransform replaySafe, killerCard, skipRect;
    private Text perspective;
    private Vector2 overlaySize = new Vector2(-1f, -1f);
    private Image impactMarker;
    private float killerCardHeight;
    internal const float VoteWidth = 300f, VoteMargin = 20f;
    private const float FooterHeight = 78f;
    private RectTransform progress, playhead, respawnFill;
    private ShotEffects replayImpacts;
    private float previousDrawTime;
    private System.Func<float> respawnSeconds;
    private float respawnDuration;
    private int lastRespawnSeconds = -1;

    private const float LiveVolumeScale = 0.28f;
    private const float AudioScanInterval = 0.15f;
    private readonly List<DuckedSource> duckedSources = new List<DuckedSource>();
    private readonly HashSet<AudioSource> knownSources = new HashSet<AudioSource>();
    private float nextAudioScan;

    private struct DuckedSource
    {
        public AudioSource Source;
        public float BaseVolume;
        public float AppliedVolume;
    }
    private float startedAt;
    private bool final, bestPlay, impactPlayed, grabPlayed, grabImpactPlayed;
    private const float GrabLead = DroneHands.SnatchReach;

    private static KillReplayView current;
    // A kill cam is on screen: its overlay has the killer card, so the death card (FeedbackUI) hides
    public static bool Showing => current != null && current.gameObject.activeInHierarchy;

    public static KillReplayView Create(Transform parent, Transform canvas, Camera template, KillReplayClip clip,
        bool final, string killerName, Color killerColor, Color victimColor, bool teamMode, int hat, int face, string playerPrefab,
        System.Func<float> respawnSeconds, float respawnDuration, string highlightLabel = null)
    {
        var view = new GameObject("Kill Replay").AddComponent<KillReplayView>();
        view.transform.SetParent(parent, false);
        current = view;
        view.clip = clip;
        view.final = final;
        view.bestPlay = final && highlightLabel != null;
        for (int i = clip.BaseLength; i + 2 < clip.TriggerEnd; i += 3)
        {
            Vector3 angles = clip.Frames[i + 2];
            int key = (int)angles.z;
            if ((uint)key < (uint)view.triggers.Length)
                view.triggers[key] = new KillReplayClip.FirePose { Eye = clip.Frames[i], Muzzle = clip.Frames[i + 1], Angles = angles };
        }
        for (int i = 0; i < view.fieldHits.Length; i++) view.fieldHits[i].w = -10000f;
        RenderPipelineManager.beginCameraRendering += view.BeginCamera;
        RenderPipelineManager.endCameraRendering += view.EndCamera;
        view.respawnSeconds = respawnSeconds;
        view.respawnDuration = respawnDuration;
        view.startedAt = Time.unscaledTime;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        CombatFrameCapture.Replay();
#endif
        view.BuildCamera(template);
        view.BuildVictim(victimColor, teamMode, hat, face);
        view.BuildGun(playerPrefab, killerColor);
        view.BuildPickups();
        view.BuildFx();
        view.BuildOverlay(canvas, killerName, killerColor, highlightLabel);
        view.BuildAimTrack();
        view.startOffset = clip.StartTime;
        if (!final && respawnSeconds != null)
            view.respawnBridge = RespawnBridge(clip.ClipDuration - view.startOffset, respawnSeconds());
        view.previousDrawTime = clip.StartTime;
        while (view.nextShot < clip.Shots.Length && KillReplayClip.ShotTick(clip.Shots[view.nextShot]) < clip.KillerStart)
            view.nextShot++;
        view.Draw(clip.StartTime);
        view.UpdateReplayAudio();
        return view;
    }

    // Objective highlights share the combat replay actor/effect renderer but keep their
    // existing scoring-event camera and overlay. The manager advances this context explicitly.
    internal static KillReplayView CreateContext(Transform parent, Camera camera, KillReplayClip context, string playerPrefab)
    {
        var view = new GameObject("Objective Replay Context").AddComponent<KillReplayView>();
        view.transform.SetParent(parent, false);
        view.contextOnly = true;
        view.clip = context;
        view.replayCamera = camera;
        view.attacker = CreateMount(view.transform, 0, Color.white, 0, 0, false);
        view.defender = CreateMount(view.transform, 0, Color.white, 0, 0, false);
        GameObject prefab = Resources.Load<GameObject>(playerPrefab);
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        view.playerTemplate = prefab != null ? prefab.GetComponent<Player>() : null;
        view.markPrefab = weapon != null ? weapon.bulletholePrefab : null;
        view.forms = weapon != null ? weapon.loadout : null;
        if (weapon != null)
        {
            view.defender.Clock.CellSwapTime = weapon.CellSwapTime;
            if (weapon.weaponParent != null) view.victimMountPosition = prefab.transform.InverseTransformPoint(weapon.weaponParent.position);
        }
        for (int i = 0; i < view.fieldHits.Length; i++) view.fieldHits[i].w = -10000f;
        RenderPipelineManager.beginCameraRendering += view.BeginCamera;
        RenderPipelineManager.endCameraRendering += view.EndCamera;
        view.previousDrawTime = context.StartTime;
        while (view.BuildNextExtra()) { }
        view.BuildPickups();
        view.BuildFx();
        return view;
    }

    internal void DrawContext(float tickTime, float elapsed)
    {
        attacker.Clock.Delta = Mathf.Max(0f, elapsed - previousDrawTime);
        attacker.Clock.Time = elapsed;
        previousDrawTime = elapsed;
        DrawExtras(tickTime, elapsed);
        DrawPickups(elapsed);
        DrawFx(elapsed);
        PlayShots(elapsed, 0f);
        EnsureListener();
        UpdateReplayAudio();
    }

    private void BeginCamera(ScriptableRenderContext context, Camera camera)
    {
        if (!isActiveAndEnabled || camera != replayCamera) return;
        BoundaryField.DrawReplayRipples(fieldHits, shaderHits, previousDrawTime);
        foreach (Player actor in Player.All)
            if (actor != null) HideLights(actor.transform);
        foreach (Component live in ReplayEffectRegistry.Effects)
        {
            if (live == null || !live.gameObject.activeInHierarchy) continue;
            if (!ReplayOwned(live)) HideLive(live);
            else if (live is CapPickup pickup && gunCamera != null && gunCamera.enabled)
                pickup.HideNearEye(camera.transform.position, hiddenLive);
        }
    }

    private bool ReplayOwned(Component live) => live.transform.IsChildOf(transform) ||
        replayPhysicsScenes.Contains(live.gameObject.scene) || live == replayImpacts || live == projectile || live == blast;

    private void HideLive(Component live)
    {
        Transform t = live.transform;
        HideLights(t);
        t.GetComponentsInChildren(false, rendererBuffer);
        foreach (Renderer r in rendererBuffer)
        {
            if (r.forceRenderingOff) continue;
            r.forceRenderingOff = true;
            hiddenLive.Add(r);
        }
        rendererBuffer.Clear();
    }

    private void HideLights(Transform root)
    {
        root.GetComponentsInChildren(false, lightBuffer);
        foreach (Light light in lightBuffer)
        {
            if (!light.enabled) continue;
            hiddenLights.Add(light);
            light.enabled = false;
        }
    }

    private void ShowLive()
    {
        foreach (Renderer r in hiddenLive) if (r != null) r.forceRenderingOff = false;
        hiddenLive.Clear();
        foreach (Light light in hiddenLights) if (light != null) light.enabled = true;
        hiddenLights.Clear();
    }

    private void EndCamera(ScriptableRenderContext context, Camera camera)
    {
        if (camera == replayCamera && isActiveAndEnabled) BoundaryField.RestoreLiveRipples();
        if (camera == replayCamera) ShowLive();
    }

    private void BuildCamera(Camera template)
    {
        Transform rig = new GameObject("Replay Camera").transform;
        rig.SetParent(transform, false);
        replayCamera = rig.gameObject.AddComponent<Camera>();
        if (template != null)
        {
            replayCamera.CopyFrom(template);
            var source = template.GetUniversalAdditionalCameraData();
            var data = replayCamera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = source.renderPostProcessing;
            data.antialiasing = source.antialiasing;
        }

        rig.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        // Draw over the existing camera, which still owns the audio listener.
        replayCamera.depth += 20f;
        replayCamera.clearFlags = CameraClearFlags.Skybox;
        replayCamera.nearClipPlane = 0.025f;
        replayCamera.fieldOfView = GameSettings.Fov;
        replayCamera.cullingMask &= ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) |
            (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Ragdoll) | (1 << Layers.ReplayGun));
        replayCamera.cullingMask |= 1; // Replay models use the default layer.
        replayCamera.enabled = true;
    }

    private void BuildVictim(Color color, bool teamMode, int hat, int face)
    {
        victim = BuildDrone("Replay Victim", color, teamMode, hat, face, out body, out head);
        victimShell = body.GetComponent<DroneBody>();
        if (victimShell != null) victimShell.SetSkin(SkinOf(clip.Victim));
        victimColor = color;
        this.teamMode = teamMode;
        victimHat = hat;
        victimReplayHat = head.GetComponentInChildren<PlayerCap>(true);
    }

    private void BuildGun(string playerPrefab, Color killerColor)
    {
        GameObject prefab = Resources.Load<GameObject>(playerPrefab);
        Weapon weapon = prefab != null ? prefab.GetComponent<Weapon>() : null;
        markPrefab = weapon != null ? weapon.bulletholePrefab : null;
        forms = weapon != null ? weapon.loadout : null;
        if (weapon != null) aimingSwayMultiplier = weapon.aimingSwayMultiplier;
        playerTemplate = prefab != null ? prefab.GetComponent<Player>() : null;
        attacker = CreateMount(transform, Layers.ReplayGun, killerColor, SkinOf(clip.Killer), HandsOf(clip.Killer), teamMode);
        defender = CreateMount(victim, 0, victimColor, SkinOf(clip.Victim), HandsOf(clip.Victim), teamMode);
        attacker.Finish = clip.FinishAt(0, false);
        defender.Finish = clip.FinishAt(0, true);
        attacker.Unarmed = clip.Unarmed;
        defender.Unarmed = Manager.Instance != null && Manager.Instance.GunGameUnarmed(clip.Victim);
        attacker.Clock.Actor = clip.Killer;
        defender.Clock.Actor = clip.Victim;
        if (weapon != null) attacker.Clock.CellSwapTime = defender.Clock.CellSwapTime = weapon.CellSwapTime;
        if (playerTemplate != null && weapon != null && weapon.weaponParent != null)
        {
            Transform mount = weapon.weaponParent;
            attacker.Mount.localPosition = playerTemplate.normalCam.transform.InverseTransformPoint(mount.position);
            victimMountPosition = prefab.transform.InverseTransformPoint(mount.position);
            gunCamera = Player.CreateViewmodelCamera(replayCamera, Layers.ReplayGun, playerTemplate.viewmodelFov);
        }
        // The killer's gun sounds (shots, cell swaps, form locks through GunModel) and the hit sounds
        gunSounds = gameObject.AddComponent<PlayerSounds>();
        gunSounds.EnableReplaySources();
        hitSound = gameObject.AddComponent<AudioSource>();
        hitSound.playOnAwake = false;
        hitSound.spatialBlend = 0f;
        bool victimDashes = false;
        for (int i = 0; i < clip.Effects.Length; i += KillReplayClip.FxStride)
            if ((int)clip.Effects[i].x == KillReplayClip.FxDash && (int)clip.Effects[i].z == clip.Victim)
            {
                victimDashes = true;
                break;
            }
        if (clip.Shots.Length > 0 || victimDashes)
        {
            var emitter = new GameObject("Replay Return Fire");
            emitter.transform.SetParent(transform, false);
            returnFire = emitter.AddComponent<PlayerSounds>();
            returnFire.SpatializeReplayShots();
        }
        if (clip.Grenade)
        {
            blastSound = gameObject.AddComponent<AudioSource>();
            blastSound.spatialBlend = 0f;
        }
    }

    // Replays show the skin the player wears now (clips don't record it)
    private static int HandsOf(int actor) => Manager.Instance != null ? Manager.Instance.GetHandStyle(actor) : 0;
    private static int SkinOf(int actor) => Manager.Instance != null ? Manager.Instance.GetDroneSkin(actor) : 0;

    private Transform BuildDrone(string name, Color color, bool teamMode, int hat, int face, out Transform droneBody, out Transform droneHead)
    {
        return BuildHighlightDrone(WorldRoot, name, color, teamMode, hat, face, out droneBody, out droneHead);
    }

    internal static Transform BuildHighlightDrone(Transform parent, string name, Color color, bool teamMode, int hat, int face, out Transform droneBody, out Transform droneHead)
    {
        Transform root = new GameObject(name).transform;
        root.SetParent(parent, false);
        DressedDrone(root, "Body", color, teamMode, hat, face, out droneBody, out droneHead);
        return root;
    }

    // A dressed capsule and head under root (from the shelf when one is there), in the player
    // model's proportions, with the cap on. Also used by the award stages (AwardStage.BuildDrone).
    internal static DroneBody DressedDrone(Transform root, string bodyName, Color color, bool teamMode, int hat, int face, out Transform droneBody, out Transform droneHead)
    {
        droneBody = TakeShelvedDrone(root, out DroneBody reused);
        if (droneBody == null)
        {
            droneBody = Primitive(PrimitiveType.Capsule, bodyName, root);
            droneHead = Primitive(PrimitiveType.Sphere, "Head", droneBody);
        }
        else
        {
            droneHead = droneBody.Find("Head");
            droneBody.name = bodyName;
        }
        droneBody.SetLocalPositionAndRotation(new Vector3(0f, -0.34f, 0f), Quaternion.identity);
        droneBody.localScale = new Vector3(1f, 0.61387f, 1f);
        droneHead.SetLocalPositionAndRotation(new Vector3(0f, 1.4498f, 0f), Quaternion.identity);
        droneHead.localScale = new Vector3(0.70853f, 1.1542f, 0.70853f);
        DroneBody dressed = DroneBody.Dress(droneBody, droneHead, color, teamMode, false, face);
        dressed.showSparks = false;
        if (reused != null)
        {
            // Dress keeps a dressed drone's face unless one is given; a new drone starts on the default
            reused.SetFace(face);
            reused.SetThrust(0f, 0f, reset: true);
            foreach (PlayerCap old in droneHead.GetComponentsInChildren<PlayerCap>(true)) Destroy(old.gameObject);
        }
        PlayerCap.Attach(droneHead, color, false, hat);
        return dressed;
    }

    // Replay drones are kept when a replay closes (Close) and dressed again for the next one, instead
    // of being built from scratch as the replay starts: a drone is dozens of parts, and a replay with
    // every player in it built them all in its first frame. Only the dressed capsule and head are kept
    // (trails, guns and caps are the replay's own). Award stages take drones from the shelf too, but
    // never put them back (their drones keep award moods and damage). Scene-local: a new map starts with an empty shelf.
    private const int MaxShelvedDrones = 16;
    private static readonly Stack<Transform> shelvedDrones = new Stack<Transform>();
    private static Transform droneShelf;

    private static Transform TakeShelvedDrone(Transform root, out DroneBody shell)
    {
        shell = null;
        while (droneShelf != null && shelvedDrones.Count > 0)
        {
            Transform body = shelvedDrones.Pop();
            if (body == null || body.Find("Head") == null) continue;
            shell = body.GetComponent<DroneBody>();
            if (shell == null) { Destroy(body.gameObject); continue; }
            body.SetParent(root, false);
            body.gameObject.SetActive(true);
            return body;
        }
        if (droneShelf == null) shelvedDrones.Clear();
        return null;
    }

    private static Transform Shelf()
    {
        if (droneShelf == null)
        {
            var shelf = new GameObject("Replay drone shelf");
            shelf.SetActive(false);
            droneShelf = shelf.transform;
            shelvedDrones.Clear();
            shelvedGuns.Clear();
        }
        return droneShelf;
    }

    // The first replay's drones (the victim and the bystanders), one a frame while the map warms up.
    // Without them that replay builds every one in its opening frame.
    internal static System.Collections.IEnumerator PrewarmShelf()
    {
        int target = Application.isMobilePlatform ? 3 : 1 + KillReplayClip.MaxExtras;
        if (droneShelf != null && shelvedDrones.Count >= target) yield break;
        var root = new GameObject("Replay drone warmup");
        root.SetActive(false);
        var built = new List<Transform>(target);
        try
        {
            for (int i = 0; i < target && root != null; i++)
            {
                DressedDrone(root.transform, "Body", Color.white, false, Hats.Cap, 0, out Transform drone, out _);
                built.Add(drone);
                yield return null;
            }
        }
        finally
        {
            foreach (Transform drone in built) if (drone != null) ShelveDrone(drone);
            if (root != null) Destroy(root);
        }
    }

    // A drone dressed outside a replay (GamePrewarmer's stage warmup), kept for the first one
    internal static void ShelveSpareDrone(Transform body) => ShelveDrone(body);

    private static void ShelveDrone(Transform body)
    {
        if (body == null || body.GetComponent<DroneBody>() == null) return;
        if (shelvedDrones.Count >= MaxShelvedDrones) return;
        body.SetParent(Shelf(), false);
        shelvedDrones.Push(body);
    }

    // Gun models go on the same shelf when a replay closes or a gun is swapped without a morph: a new
    // form model with its hands and parts was most of the rest of a replay's first frame. Kept per form
    // and layer; colour, clocks and pose are set again when taken. Unarmed (hidden) models are not kept.
    private sealed class ShelvedGun
    {
        public GameObject Model;
        public Gun Form;
        public int Layer;
        public LineRenderer Beam;
        public float SwayRecovery;
        public Vector3 AnchorHome;
        public Quaternion AnchorTurn;
        public DroneHands Hands;
        public GunSatellites Parts;
    }
    private const int MaxShelvedGuns = 12;
    private static readonly List<ShelvedGun> shelvedGuns = new List<ShelvedGun>();

    private static ShelvedGun TakeShelvedGun(Gun form, int layer)
    {
        if (droneShelf == null) { shelvedGuns.Clear(); return null; }
        for (int i = shelvedGuns.Count - 1; i >= 0; i--)
        {
            ShelvedGun gun = shelvedGuns[i];
            if (gun.Model == null || gun.Hands == null || gun.Parts == null)
            {
                if (gun.Model != null) Destroy(gun.Model);
                shelvedGuns.RemoveAt(i);
                continue;
            }
            if (gun.Form != form || gun.Layer != layer) continue;
            shelvedGuns.RemoveAt(i);
            return gun;
        }
        return null;
    }

    private static void ShelveGun(HeldGun held)
    {
        if (held == null || held.Model == null) return;
        GameObject model = held.Model.gameObject;
        held.Model = null;
        if (held.Unarmed || held.Form == null || held.Hands == null || held.Parts == null || shelvedGuns.Count >= MaxShelvedGuns)
        {
            model.SetActive(false);
            Destroy(model);
            return;
        }
        GunMorph morphing = model.GetComponent<GunMorph>();
        if (morphing != null) morphing.Complete();
        held.Hands.ReplayClock = null;
        held.Parts.ReplayClock = null;
        held.Parts.ReplayViewer = null;
        model.SetActive(false);
        model.transform.SetParent(Shelf(), false);
        shelvedGuns.Add(new ShelvedGun
        {
            Model = model, Form = held.Form, Layer = held.Layer, Beam = held.BeamTemplate, SwayRecovery = held.SwayRecovery,
            AnchorHome = held.AnchorHome, AnchorTurn = held.AnchorTurn, Hands = held.Hands, Parts = held.Parts,
        });
    }

    private void ShelveDrones()
    {
        ShelveGun(attacker);
        ShelveGun(defender);
        foreach (ExtraDrone extra in extras) ShelveGun(extra.Gun);
        if (body != null) ShelveDrone(body);
        body = null;
        foreach (ExtraDrone extra in extras)
        {
            if (extra.Body != null) ShelveDrone(extra.Body);
            extra.Body = null;
        }
    }

    // Other participants use the same shell poses, weapon effects and isolated ragdolls as the main victim.
    private sealed class ExtraDrone
    {
        public Transform Root, Body, Head;
        public DroneBody Shell;
        public HeldGun Gun;
        public Color CapColor;
        public bool Gone, Teams, PrimaryAttacker;
        public TrailRenderer[] Trails;
        public int Hat, NextShot;
        public PlayerCap WornHat;
        public float Stance, Slide;
        public DeadPlayer Ragdoll;
        public KillSpark Discharge;
        public Scene Scene;
        public float Simulated;
        public PlayerSounds Sounds;
    }
    private readonly List<ExtraDrone> extras = new List<ExtraDrone>();

    // The next bystander in the clip's order (extras[e] is always the clip's extra e). A kill replay
    // adds one a frame behind its opening fade (Update), so they don't all land in its first frame.
    private bool BuildNextExtra()
    {
        int e = extras.Count;
        if (e >= clip.ExtraCount) return false;
        Manager manager = Manager.Instance;
        int actor = clip.ExtraActor(e);
        Color color = PlayerCap.ColorFor(actor);
        bool teams = false;
        int hat = Hats.Cap, face = 0;
        if (manager != null) manager.ReplayLook(actor, out color, out teams, out hat, out face);
        if (clip.ExtraGoldenCap(e)) hat = Hats.GoldenCap;
        else if (manager != null && manager.IsGoldenCap && hat == Hats.GoldenCap) hat = Hats.Cap;
        var extra = new ExtraDrone { CapColor = PlayerCap.ColorFor(actor), Teams = teams, Hat = hat,
            Gone = clip.ExtraDeathTick(e) >= 0 && clip.ExtraDeathTick(e) < clip.KillerStart };
        extra.Root = BuildDrone("Replay Drone", color, teams, hat, face, out extra.Body, out extra.Head);
        extra.Shell = extra.Body.GetComponent<DroneBody>();
        if (extra.Shell != null) extra.Shell.SetSkin(SkinOf(actor));
        extra.WornHat = extra.Head.GetComponentInChildren<PlayerCap>(true);
        // A plasma thrower that died before the blast stays the attacker rig until its death tick
        extra.PrimaryAttacker = !contextOnly && actor == clip.Killer &&
            (clip.ExtraDeathTick(e) < 0 || clip.Grenade && clip.ExtraDeathTick(e) >= clip.KillerStart);
        if (extra.PrimaryAttacker) worldAttacker = extra;
        extra.Trails = new[] { HoverVisuals.ReplayMovementTrail(extra.Root, extra.CapColor, -1), HoverVisuals.ReplayMovementTrail(extra.Root, extra.CapColor, 1) };
        var emitter = new GameObject("Replay Bystander Audio");
        emitter.transform.SetParent(transform, false);
        extra.Sounds = emitter.AddComponent<PlayerSounds>();
        extra.Sounds.SpatializeReplayShots();
        while (extra.NextShot < clip.ExtraShotCount(e) &&
            KillReplayClip.ShotTick(clip.ExtraShot(e, extra.NextShot)) < clip.KillerStart) extra.NextShot++;
        extra.Gun = CreateMount(extra.Root, 0, color, SkinOf(actor), HandsOf(actor), teams);
        extra.Gun.Finish = clip.ExtraFinish(e, 0);
        extra.Gun.Mount.localPosition = victimMountPosition;
        extra.Gun.Unarmed = manager != null && manager.GunGameUnarmed(actor);
        extra.Gun.Clock.Actor = clip.ExtraActor(e);
        if (forms != null) extra.Gun.Clock.CellSwapTime = defender.Clock.CellSwapTime;
        Equip(extra.Gun, clip.ExtraGunForm(e));
        extra.Root.gameObject.SetActive(false);
        extras.Add(extra);
        return true;
    }

    private readonly Dictionary<int, (float Start, Vector3 Direction)> replayDashes = new();

    private void DrawExtras(float tickTime, float elapsed)
    {
        // Stage this frame's bursts before sampling bodies. DrawFx consumes the same events for audio.
        for (int i = nextFx; i < clip.Effects.Length && clip.Effects[i].y <= elapsed * 40f; i += KillReplayClip.FxStride)
        {
            Vector3 header = clip.Effects[i];
            if ((int)header.x == KillReplayClip.FxDash)
                replayDashes[(int)header.z] = (header.y / 40f, clip.Effects[i + 2]);
        }
        int tick = Mathf.FloorToInt(tickTime);
        float frame = tickTime / KillReplayClip.SampleTicks;
        int first = Mathf.Min(Mathf.FloorToInt(frame), clip.Samples - 2);
        float blend = Mathf.Clamp01(frame - first);
        for (int e = 0; e < extras.Count; e++)
        {
            ExtraDrone extra = extras[e];
            extra.Gun.Clock.Time = attacker.Clock.Time;
            extra.Gun.Clock.Delta = attacker.Clock.Delta;
            if (extra.Gone)
            {
                StepExtraDeath(extra, elapsed - clip.ExtraDeathTick(e) / 40f);
                continue;
            }
            Vector3 position = Vector3.Lerp(clip.ExtraPosition(e, first), clip.ExtraPosition(e, first + 1), blend);
            float yaw = Mathf.LerpAngle(clip.ExtraYaw(e, first), clip.ExtraYaw(e, first + 1), blend);
            extra.Root.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            int death = clip.ExtraDeathTick(e);
            if (death >= 0 && tick >= death)
            {
                PlayExtraShots(extra, e, death, elapsed);
                extra.Gone = true;
                extra.Root.gameObject.SetActive(false);
                Vector3 push = clip.ExtraPush(e);
                float deathSample = death / (float)KillReplayClip.SampleTicks;
                int deathFrame = Mathf.Min(clip.Samples - 2, Mathf.FloorToInt(deathSample));
                position = Vector3.Lerp(clip.ExtraPosition(e, deathFrame), clip.ExtraPosition(e, deathFrame + 1), deathSample - deathFrame);
                yaw = Mathf.LerpAngle(clip.ExtraYaw(e, deathFrame), clip.ExtraYaw(e, deathFrame + 1), deathSample - deathFrame);
                Vector3 velocity = deathFrame > 0 ? (clip.ExtraPosition(e, deathFrame) - clip.ExtraPosition(e, deathFrame - 1))
                    * (40f / KillReplayClip.SampleTicks) : Vector3.zero;
                StartExtraDeath(extra, position, yaw, velocity, push, clip.ExtraHeadshot(e), clip.ExtraActor(e), death);
                StepExtraDeath(extra, elapsed - death / 40f);
                nextAudioScan = 0f;
                continue;
            }
            bool visible = tick >= clip.ExtraStart(e);
            bool worldVisible = visible && !extra.PrimaryAttacker;
            if (extra.Root.gameObject.activeSelf != worldVisible) extra.Root.gameObject.SetActive(worldVisible);
            if (!visible) continue;
            SampleWornHat(clip.ExtraActor(e), extra.Head, extra.Gun.Color, extra.Hat, tickTime, ref extra.WornHat);
            int sample = blend >= 1f ? first + 1 : first;
            bool crouched = clip.ExtraCrouched(e, sample), sliding = clip.ExtraSliding(e, sample);
            Player.AdvanceStance(ref extra.Stance, ref extra.Slide, crouched, sliding, extra.Gun.Clock.Delta);
            float crouch = Mathf.SmoothStep(0f, 1f, extra.Stance);
            if (playerTemplate != null)
            {
                Transform standing = playerTemplate.standingCollider.transform;
                Transform standingHead = playerTemplate.standingColliderHead.transform;
                Player.ApplyShellPose(extra.Body, extra.Head, standing.localRotation, standing.localPosition, standing.localScale,
                    standingHead.localPosition, standingHead.localScale, playerTemplate.crouchingCollider.transform,
                    playerTemplate.crouchingColliderHead.transform.localPosition, crouch, Mathf.SmoothStep(0f, 1f, extra.Slide));
                extra.Gun.Mount.localPosition = victimMountPosition + Vector3.down *
                    Mathf.Lerp(playerTemplate.crouchAmount * crouch, playerTemplate.slideAmount, extra.Slide);
            }
            Player.PoseGunAgainstWalls(extra.Gun.Mount, playerTemplate != null ? extra.Gun.Mount.localPosition : victimMountPosition,
                Mathf.LerpAngle(clip.ExtraPitch(e, first), clip.ExtraPitch(e, first + 1), blend),
                extra.Gun.BeamTemplate != null ? extra.Gun.BeamTemplate.transform : null, ref extra.Gun.Tuck, extra.Gun.Clock.Delta);
            int anim = clip.ExtraAnimation(e, sample), action = clip.ExtraActions(e, sample);
            extra.Gun.Clock.Energy = (anim & 127) / 127f;
            extra.Gun.Clock.Reload = KillReplayClip.Phase(anim, 7);
            extra.Gun.Clock.Aiming = (action & 256) != 0;
            extra.Gun.Clock.Cook = HandPhase(action & 255, action & 255, 1, 0f);
            extra.Gun.Clock.Throw = HandPhase(action & 255, action & 255, 128, 0f);
            float morph = KillReplayClip.Phase(anim, 14);
            extra.Gun.Finish = clip.ExtraFinish(e, sample);
            Equip(extra.Gun, clip.ExtraFormAt(e, sample), morph);
            if (extra.Gun.Morph != null)
            {
                extra.Gun.Morph.SampleReplay(morph);
                if (morph < 0f || morph >= 1f) extra.Gun.Morph = null;
            }
            if (!extra.PrimaryAttacker) PlayExtraShots(extra, e, tick, elapsed);
            RecoverKick(extra.Gun, elapsed);
            SampleMovementTrail(extra, e, tickTime, elapsed, sliding);
            extra.Gun.Flash.Sample(elapsed, extra.Gun.Model, extra.Gun.Muzzle);
        }
    }

    private void SampleMovementTrail(ExtraDrone extra, int e, float tick, float elapsed, bool sliding)
    {
        Vector3 PositionAt(float at, out float yaw)
        {
            float frame = Mathf.Clamp(at / KillReplayClip.SampleTicks, 0f, clip.Samples-1);
            int first = Mathf.Min(Mathf.FloorToInt(frame), clip.Samples-2);
            float blend = frame-first;
            yaw = Mathf.LerpAngle(clip.ExtraYaw(e,first),clip.ExtraYaw(e,first+1),blend);
            return Vector3.Lerp(clip.ExtraPosition(e,first),clip.ExtraPosition(e,first+1),blend);
        }
        float begin = Mathf.Max(clip.ExtraStart(e), tick - (sliding ? 7.2f : 6f));
        Vector3 from = PositionAt(begin, out _), to = PositionAt(tick, out _);
        bool aftermath = elapsed > clip.LeadSeconds;
        bool valid = TryReplayMotion(from, to, tick - begin, out Vector3 motion)
            && (to - from).sqrMagnitude <= 25f;
        // Check the original sample segments as well: a short interpolated subsegment
        // could otherwise hide a teleport or a jump back across the ribbon window.
        int segmentStart = Mathf.Clamp(Mathf.FloorToInt(begin / KillReplayClip.SampleTicks), 0, clip.Samples - 2);
        int segmentEnd = Mathf.Clamp(Mathf.CeilToInt(tick / KillReplayClip.SampleTicks) - 1, segmentStart, clip.Samples - 2);
        for (int segment = segmentStart; valid && segment <= segmentEnd && tick > begin; segment++)
        {
            float start = Mathf.Max(segment * KillReplayClip.SampleTicks, clip.ExtraStart(e));
            float span = (segment + 1) * KillReplayClip.SampleTicks - start;
            valid = TryReplayMotion(clip.ExtraPosition(e, segment), clip.ExtraPosition(e, segment + 1), span, out _);
        }
        float thrust = ReplayThrust(clip.ExtraActor(e), extra.Shell, extra.Root, valid && !aftermath ? motion : Vector3.zero,
            valid && !aftermath && sliding, extra.Gun, elapsed, reset: !valid);
        bool show = valid && !aftermath && !extra.PrimaryAttacker && HudFeedback.DecorativeMotion && tick > begin && thrust > .3f;
        for (int side = 0; side < extra.Trails.Length; side++)
        {
            TrailRenderer trail = extra.Trails[side];
            trail.emitting = false;
            trail.Clear();
            if (!show) continue;
            trail.widthMultiplier = sliding ? .15f : .12f;
            trail.time = sliding ? .18f : .15f;
            Vector3 nozzle = extra.Shell != null
                ? extra.Root.InverseTransformPoint(extra.Shell.RearNozzle(side == 0 ? -1 : 1))
                : new Vector3(side == 0 ? -.115f : .115f, -.59f, -.35f);
            for (int i = 0; i <= 6; i++)
            {
                float at = Mathf.Lerp(begin,tick,i/6f);
                Vector3 pos = PositionAt(at,out float yaw);
                trail.AddPosition(pos + Quaternion.Euler(0f,yaw,0f) * nozzle);
            }
        }
    }

    // Derive cosmetic thrust from the recorded positions; reject discontinuities and do not
    // add network fields. Replay samples are sparse, so vertical take-off is an approximation.
    private static bool TryReplayMotion(Vector3 from, Vector3 to, float ticks, out Vector3 motion)
    {
        motion = Vector3.zero;
        if (ticks <= .001f) return (to - from).sqrMagnitude < .0001f;
        Vector3 measured = (to - from) * (40f / ticks);
        if (measured.sqrMagnitude > 45f * 45f) return false;
        motion = measured;
        return true;
    }

    private float ReplayThrust(int actor, DroneBody shell, Transform root, Vector3 motion, bool sliding, HeldGun gun, float clock,
        bool reset = false)
    {
        float scale = gun != null && gun.Form != null
            ? gun.Form.moveSpeedMultiplier * (gun.Clock.Aiming ? gun.Form.aimMoveSpeedMultiplier : 1f) : 1f;
        float walk = (playerTemplate != null ? playerTemplate.WalkSpeed : 10f) * scale;
        float sprint = (playerTemplate != null ? playerTemplate.SprintSpeed : 15f) * scale;
        // No ground flag in a recorded segment. Ignore flat travel and small steps.
        float lift = DroneBody.LiftThrust(motion.y, Mathf.Abs(motion.y) <= 1.5f);
        motion.y = 0f;
        float push = DroneBody.RearThrust(motion.magnitude, walk, sprint, sliding ? 1f : 0f), boost = 0f;
        if (!reset && !sliding && motion.sqrMagnitude > 1f && replayDashes.TryGetValue(actor, out var dash))
        {
            boost = HoverVisuals.DashBoost(clock - dash.Start);
            push = Mathf.Max(push, boost);
            motion = Vector3.Lerp(motion, dash.Direction * sprint, boost);
        }
        Vector3 local = root.InverseTransformDirection(motion);
        return shell != null ? shell.SampleReplayThrust(lift, push,
            Vector2.ClampMagnitude(new Vector2(local.x, local.z) / Mathf.Max(1f, sprint), 1f), clock, sliding, reset, boost) : push;
    }

    private void PlayExtraShots(ExtraDrone extra, int e, int tick, float elapsed)
    {
        while (extra.NextShot < clip.ExtraShotCount(e))
        {
            int index = extra.NextShot;
            Vector4 shot = clip.ExtraShot(e, index);
            int shotTick = KillReplayClip.ShotTick(shot);
            if (shotTick > tick) break;
            extra.NextShot++;
            HeldGun held = extra.Gun;
            Equip(held, KillReplayClip.ShotForm(shot));
            float shotTime = shotTick / 40f;
            Vector3 muzzle = clip.ExtraHasMuzzle(e, index) ? clip.ExtraMuzzle(e, index) : held.Muzzle;
            DrawBeam(held, muzzle, new Vector3(shot.x, shot.y, shot.z), shotTime, elapsed);
            ShowContact(held, shot, shotTime);
            if (KillReplayClip.ExtraPellet(shot) || held.Form == null || held.Model == null) continue;
            RecoverKick(held, shotTime);
            held.Clock.LastShot = shotTime;
            held.Stroke = Weapon.KickModel(held.Model, held.Form);
            held.Flash.Fire(held.Mount, held.Form, Weapon.TracerColor(held.Color), held.Layer, false, shotTime);
            extra.Sounds.transform.position = muzzle;
            extra.Sounds.PlayShot(held.Form);
        }
    }

    private void StartExtraDeath(ExtraDrone extra, Vector3 position, float yaw, Vector3 velocity, Vector3 push, bool headshot, int actor, int tick)
    {
        GameObject prefab = Resources.Load<GameObject>("Dead Player");
        if (prefab == null || prefab.GetComponent<DeadPlayer>() == null) return;
        extra.Scene = SceneManager.CreateScene("Replay Ragdoll " + ++nextDeathScene, new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        replayPhysicsScenes.Add(extra.Scene);
        CopyNearbySurfaces(position, extra.Scene, 9f);
        int hat = HasActorDrop(actor, tick) ? DeadPlayer.NoHat : extra.WornHat != null ? extra.WornHat.Hat : extra.Hat;
        extra.Ragdoll = DeadPlayer.AcquireReplay(gameObject.scene, extra.Scene, position, Quaternion.Euler(0f,yaw,0f),
            extra.CapColor,extra.Teams,hat,headshot,SkinOf(actor));
        if (extra.Ragdoll == null) { ReleaseExtraDeath(extra); return; }
        extra.Ragdoll.Launch(velocity, push.normalized, Vector3.up * (headshot ? Player.HeadHeight : 0.3f),
            push.magnitude, headshot, extra.CapColor, hat, unchecked(actor * 397 + tick) & 0xffff, WorldRoot);
        extra.Ragdoll.ShowInReplay();
        if (headshot) return;
        extra.Discharge = KillSpark.ReplayDestruction(position + Vector3.up * 0.3f, push.normalized, extra.CapColor, WorldRoot);
        EnsureReplayImpacts();
        replayImpacts.EmitKill(position + Vector3.up * 0.3f, extra.CapColor, 1f);
    }

    private void StepExtraDeath(ExtraDrone extra, float age)
    {
        if (extra.Discharge != null) extra.Discharge.SampleReplay(age);
        if (extra.Ragdoll == null || !extra.Scene.IsValid()) return;
        if (age >= extra.Ragdoll.lifetime)
        {
            ReleaseExtraDeath(extra);
            return;
        }
        const float step = 0.02f;
        PhysicsScene physics = extra.Scene.GetPhysicsScene();
        int steps = 0;
        while (extra.Simulated + step <= age && steps++ < 8)
        {
            extra.Ragdoll.StepReplayPhysics(extra.Simulated);
            physics.Simulate(step);
            extra.Simulated += step;
        }
    }

    private void ReleaseExtraDeath(ExtraDrone extra)
    {
        if (!extra.Scene.IsValid() || !extra.Scene.isLoaded) return;
        if (extra.Ragdoll != null) extra.Ragdoll.ReleaseReplay();
        foreach (GameObject root in extra.Scene.GetRootGameObjects()) root.SetActive(false);
        replayPhysicsScenes.Remove(extra.Scene);
        SceneManager.UnloadSceneAsync(extra.Scene);
        extra.Scene = default;
        extra.Ragdoll = null;
    }

    private void BuildFx()
    {
        for (int i = 0; i < clip.Effects.Length; i += KillReplayClip.FxStride)
        {
            Vector3 h = clip.Effects[i], p = clip.Effects[i + 1], data = clip.Effects[i + 2];
            int kind = (int)h.x;
            if (kind == KillReplayClip.FxGlass && OfficeGlass.Instance != null && !replayGlass.ContainsKey((int)data.x))
            {
                Renderer proxy = OfficeGlass.Instance.ReplayPane((int)data.x, WorldRoot);
                if (proxy != null)
                {
                    replayGlass.Add((int)data.x, proxy);
                    OfficeGlass.Instance.SampleReplayPane(proxy, Mathf.Max(0, (int)data.y - 1));
                }
            }
            if (kind == KillReplayClip.FxHeistBase && h.z >= 0 && h.z < 2 && replayBases[(int)h.z] == null)
            {
                int team = (int)h.z;
                replayBases[team] = HeistBaseView.Create(WorldRoot, p, Manager.TeamColors[team]);
                replayBaseHome[team] = data.x > 0f;
                replayBaseScores[team] = (int)data.y;
            }
            if (kind != KillReplayClip.FxGrenade && kind != KillReplayClip.FxBlast && kind != KillReplayClip.FxGrenadeGone) continue;
            int id = (int)data.x;
            if (!fxGrenades.TryGetValue(id, out FxGrenadeTrack track))
            {
                track = new FxGrenadeTrack { Actor = (int)h.z, Id = id };
                fxGrenades.Add(id, track);
            }
            if (kind == KillReplayClip.FxGrenade)
            {
                track.Samples.Add(new Vector4(p.x,p.y,p.z,h.y));
                track.States.Add(new Vector2(data.y,data.z));
            }
            else
            {
                track.End = h.y;
                track.EndKind = kind;
                track.EndPosition = p;
                // The main lethal projectile already has its full-resolution path and effect.
                track.Primary = !contextOnly && clip.Grenade && (int)h.z == clip.Killer &&
                    Mathf.Abs(h.y - clip.Ticks) <= 2f && (p - clip.Impact).sqrMagnitude < .25f;
            }
        }
    }

    private void DrawFx(float elapsed)
    {
        float tick = elapsed * 40f;
        bool initial = !fxInitialized;
        fxInitialized = true;
        foreach (FxGrenadeTrack track in fxGrenades.Values)
        {
            if (track.Primary || track.Finished) continue;
            if (tick >= track.End)
            {
                if (track.Grenade != null) { Destroy(track.Grenade.gameObject); track.Grenade = null; }
                float age = (tick - track.End) / 40f;
                if (track.EndKind != KillReplayClip.FxBlast || age > 1.5f)
                {
                    if (track.Blast != null) Destroy(track.Blast.gameObject);
                    track.Finished = true;
                    continue;
                }
                if (track.Blast == null)
                {
                    track.Blast = PlasmaBlast.SpawnReplay(track.EndPosition, Color.Lerp(PlayerCap.ColorFor(track.Actor), Color.white, .25f));
                    track.Blast.transform.SetParent(WorldRoot, true);
                    EnsureReplayImpacts();
                    replayImpacts.EmitBlast(track.EndPosition, Color.Lerp(PlayerCap.ColorFor(track.Actor), Color.white, .25f));
                    if (!initial) GameSfx.PlayAt(PlasmaSounds.Boom, track.EndPosition, .5f, 110f);
                    track.Blast.StepVisual(Mathf.Min(age, .15f));
                }
                else track.Blast.StepVisual(attacker.Clock.Delta);
                continue;
            }
            if (track.Samples.Count == 0 || tick < track.Samples[0].w) continue;
            int sample = 0;
            while (sample + 1 < track.Samples.Count && track.Samples[sample + 1].w <= tick) sample++;
            Vector4 a = track.Samples[sample];
            Vector4 b = sample + 1 < track.Samples.Count ? track.Samples[sample + 1] :
                track.End < float.PositiveInfinity ? new Vector4(track.EndPosition.x,track.EndPosition.y,track.EndPosition.z,track.End) : a;
            float blend = Mathf.InverseLerp(a.w,b.w,tick);
            Vector3 from = new Vector3(a.x,a.y,a.z), to = new Vector3(b.x,b.y,b.z);
            Vector3 at = Vector3.Lerp(from,to,blend);
            if (track.Grenade == null)
            {
                track.Grenade = PlasmaGrenade.CreateReplay(at, Color.Lerp(PlayerCap.ColorFor(track.Actor), Color.white, .25f));
                track.Grenade.transform.SetParent(WorldRoot, true);
            }
            Vector2 state = track.States[sample];
            float remaining = Mathf.Max(0f, state.x - (tick-a.w)/40f);
            track.Grenade.SampleReplay(at, (to-from) * (40f / Mathf.Max(1f,b.w-a.w)),
                remaining, attacker.Clock.Delta, state.y > 0f ? (tick-a.w)/40f : -1f, Mathf.Max(.05f,state.x));
        }
        while (nextFx < clip.Effects.Length && clip.Effects[nextFx].y <= tick)
        {
            Vector3 h = clip.Effects[nextFx], p = clip.Effects[nextFx+1], data = clip.Effects[nextFx+2];
            nextFx += KillReplayClip.FxStride;
            int kind = (int)h.x, actor = (int)h.z;
            float age = (tick - h.y)/40f;
            if (kind == KillReplayClip.FxHeistBase && actor >= 0 && actor < 2)
            {
                replayBaseHome[actor] = data.x > 0f;
                replayBaseScores[actor] = (int)data.y;
                if (replayBases[actor] != null)
                    replayBases[actor].SampleReplay(elapsed, replayCamera, Manager.TeamColors[actor],
                        replayBaseHome[actor], replayBaseScores[actor], initial);
            }
            if (kind == KillReplayClip.FxGlass && OfficeGlass.Instance != null &&
                replayGlass.TryGetValue((int)data.x, out Renderer proxy))
                OfficeGlass.Instance.SampleReplayPane(proxy, (int)data.y);
            if (age > .5f) continue;
            if (kind == KillReplayClip.FxPierce)
            {
                EnsureReplayImpacts();
                replayImpacts.Emit(p, data, Weapon.TracerColor(PlayerCap.ColorFor(actor)), 4, ShotEffects.Surface.Default);
                continue;
            }
            if (kind == KillReplayClip.FxDash)
            {
                if (age >= .18f || (initial && age > .05f)) continue;
                bool ownView = !contextOnly && actor == clip.Killer;
                EnsureReplayImpacts();
                replayImpacts.EmitRocket(p, data, PlayerCap.ColorFor(actor), ownView);
                if (!contextOnly && actor == clip.Killer && h.y >= clip.KillerStart) gunSounds.PlayReplayDash();
                else if (!contextOnly && actor == clip.Victim && h.y >= clip.VictimStart) returnFire.PlayReplayDash();
                else
                {
                    for (int e = 0; e < extras.Count; e++)
                    {
                        if (actor != clip.ExtraActor(e) || !extras[e].Root.gameObject.activeSelf) continue;
                        extras[e].Sounds.transform.position = p;
                        extras[e].Sounds.PlayReplayDash();
                        break;
                    }
                }
            }
            else if (kind == KillReplayClip.FxSpawn)
            {
                WarpFlash warp = WarpFlash.SpawnReplay(p, PlayerCap.ColorFor(actor));
                warp.transform.SetParent(WorldRoot, true);
                replayWarps.Add((warp,h.y/40f));
            }
            else if (kind == KillReplayClip.FxGrab && !(actor == clip.Killer && !contextOnly && clip.Grabbed && h.y >= clip.Ticks-2))
            {
                HeldGun held = actor == clip.Killer && !contextOnly ? attacker : actor == clip.Victim && !contextOnly ? defender : null;
                PlayerSounds sounds = held == attacker ? gunSounds : held == defender ? returnFire : null;
                foreach (ExtraDrone extra in extras)
                    if (held == null && extra.Root.gameObject.activeSelf && clip.ExtraActor(extras.IndexOf(extra)) == actor)
                    { held = extra.Gun; sounds = extra.Sounds; break; }
                var grab = (DroneHands.GrabKind)(int)data.x;
                Color color = data.y >= 0f ? PlayerCap.ColorFor((int)data.y) : Color.white;
                if (held != null && held.Hands != null) held.Hands.Grab(grab, true, (int)data.z, color, clip.StartTick + (int)h.y);
                if (!initial && sounds != null) { sounds.PlaySwipe(); sounds.PlayGrabImpact((int)grab); }
                if (grab != DroneHands.GrabKind.Miss)
                {
                    EnsureReplayImpacts();
                    replayImpacts.Emit(p, Vector3.up, color, grab == DroneHands.GrabKind.Snatch ? 12 : 8, ShotEffects.Surface.Default);
                }
            }
            else if (kind == KillReplayClip.FxGlass || kind == KillReplayClip.FxShield)
            {
                EnsureReplayImpacts();
                replayImpacts.Emit(p, kind == KillReplayClip.FxShield ? -data.normalized : Vector3.up,
                    kind == KillReplayClip.FxShield ? UITheme.Accent : new Color(.65f,.85f,1f),
                    kind == KillReplayClip.FxGlass && data.y == OfficeGlass.Broken ? 18 : 6,
                    kind == KillReplayClip.FxGlass ? ShotEffects.Surface.Glass : ShotEffects.Surface.Default);
            }
        }
        for (int team = 0; team < 2; team++)
            if (replayBases[team] != null)
                replayBases[team].SampleReplay(elapsed, replayCamera, Manager.TeamColors[team], replayBaseHome[team], replayBaseScores[team], false);
        for (int i = replayWarps.Count - 1; i >= 0; i--)
        {
            var entry = replayWarps[i];
            if (!entry.Warp.SampleReplay(elapsed-entry.Start)) continue;
            Destroy(entry.Warp.gameObject);
            replayWarps.RemoveAt(i);
        }
    }

    private void EnsureReplayImpacts()
    {
        if (replayImpacts != null) return;
        replayImpacts = new GameObject("Replay impacts").AddComponent<ShotEffects>();
        replayImpacts.enabled = false;
        replayImpacts.transform.SetParent(WorldRoot, false);
    }

    private void BuildPickups()
    {
        pickupViews = new PickupView[clip.Pickups.Length / KillReplayClip.PickupStride];
        for (int i = 0; i < pickupViews.Length; i++) pickupViews[i] = new PickupView();
    }

    // Called after DrawContext, so the director sees the actual flight and collection pose.
    internal Vector3 ReplayPickupPosition(int index, Vector3 fallback)
    {
        if (pickupViews == null || (uint)index >= (uint)pickupViews.Length) return fallback;
        CapPickup pickup = pickupViews[index].Pickup;
        return pickup != null && pickup.gameObject.activeInHierarchy && pickup.Pivot != null
            ? pickup.Pivot.position : fallback;
    }

    // Historical panes are visual proxies without colliders. Never rewind the live map.
    internal bool ReplayPaneBetween(Vector3 from, Vector3 to)
    {
        if (replayGlass.Count == 0) return false;
        Vector3 delta = to - from;
        float distance = delta.magnitude;
        if (distance < .001f) return false;
        Ray ray = new Ray(from, delta / distance);
        foreach (var entry in replayGlass)
        {
            Renderer pane = entry.Value;
            if (pane == null || !pane.enabled) continue;
            Bounds bounds = pane.bounds;
            if (bounds.Contains(from) || (bounds.IntersectRay(ray, out float hit) && hit < distance)) return true;
        }
        return false;
    }

    private int PickupOffset(int index) => index * KillReplayClip.PickupStride;

    private Color PickupColor(int id, int owner, int hat)
        => id >= 0 ? PlayerCap.ColorFor(owner) :
            hat == Hats.GoldenCap ? new Color(1f, .76f, .24f) : Manager.TeamColors[Mathf.Clamp(-100 - id, 0, 1)];

    private bool FriendlyPickup(int owner)
    {
        if (owner < 0) return false;
        Manager manager = Manager.Instance;
        return manager != null && manager.IsFriendlyReplayPickup(owner);
    }

    private Transform ReplayActorRoot(int actor)
    {
        if (!contextOnly && actor == clip.Victim && victim != null && victim.gameObject.activeSelf) return victim;
        for (int e = 0; e < extras.Count; e++)
            if (clip.ExtraActor(e) == actor && extras[e].Root.gameObject.activeSelf) return extras[e].Root;
        return null;
    }

    private CapPickup FindDroppedPickup(int actor, int tick, Vector3? landing = null)
    {
        if (pickupViews == null) return null;
        for (int i = 0; i < pickupViews.Length; i++)
        {
            int offset = PickupOffset(i);
            Vector3 info = clip.Pickups[offset + 2], timing = clip.Pickups[offset + 3], style = clip.Pickups[offset + 4];
            if (((int)timing.z & (KillReplayClip.PickupStationary | KillReplayClip.PickupCarried)) != 0 ||
                Mathf.Abs(timing.x - tick) > 2f) continue;
            if ((int)info.y != actor && ((int)info.x >= 0 || (int)style.y != actor)) continue;
            if (landing.HasValue && (clip.Pickups[offset] - landing.Value).sqrMagnitude > 0.01f) continue;
            return pickupViews[i].Pickup;
        }
        return null;
    }

    private bool HasActorDrop(int actor, int tick)
    {
        for (int i = 0; i < clip.Pickups.Length; i += KillReplayClip.PickupStride)
        {
            Vector3 info = clip.Pickups[i + 2], timing = clip.Pickups[i + 3], style = clip.Pickups[i + 4];
            if (((int)timing.z & (KillReplayClip.PickupStationary | KillReplayClip.PickupCarried)) == 0 &&
                Mathf.Abs(timing.x - tick) <= 2f &&
                ((int)info.y == actor || (int)info.x < 0 && (int)info.z == Hats.GoldenCap && (int)style.y == actor)) return true;
        }
        return false;
    }

    private bool GoldenWornAt(int actor, float tick, bool fallback)
    {
        bool recorded = false;
        for (int i = 0; i < clip.Pickups.Length; i += KillReplayClip.PickupStride)
        {
            Vector3 info = clip.Pickups[i + 2], timing = clip.Pickups[i + 3], style = clip.Pickups[i + 4];
            if ((int)info.x != -100 || (int)info.z != Hats.GoldenCap) continue;
            recorded = true;
            if (((int)timing.z & KillReplayClip.PickupCarried) != 0 && (int)style.z == actor &&
                tick >= timing.x && tick < timing.y) return true;
        }
        return !recorded && fallback;
    }

    private void SampleWornHat(int actor, Transform anchor, Color tint, int fallback, float tick, ref PlayerCap worn)
    {
        Manager manager = Manager.Instance;
        if (manager == null || !manager.IsGoldenCap) return;
        int hat;
        if (GoldenWornAt(actor, tick, fallback == Hats.GoldenCap)) hat = Hats.GoldenCap;
        else
        {
            manager.ReplayLook(actor, out _, out _, out hat, out _);
            if (hat == Hats.GoldenCap) hat = Hats.Cap;
        }
        if (worn == null || worn.Hat != hat)
        {
            if (worn != null)
            {
                worn.gameObject.SetActive(false);
                Destroy(worn.gameObject);
            }
            worn = PlayerCap.Attach(anchor, tint, false, hat);
        }
        if (worn != null) worn.SampleReplaySparkles(tick / 40f);
    }

    private void DrawPickups(float elapsed)
    {
        if (pickupViews == null) return;
        float tick = elapsed * 40f;
        for (int i = 0; i < pickupViews.Length; i++)
        {
            PickupView view = pickupViews[i];
            int offset = PickupOffset(i);
            Vector3 info = clip.Pickups[offset + 2], timing = clip.Pickups[offset + 3], style = clip.Pickups[offset + 4];
            int id = (int)info.x, owner = (int)info.y, hat = (int)info.z, flags = (int)timing.z;
            bool collected = (flags & KillReplayClip.PickupCollected) != 0;
            bool carried = (flags & KillReplayClip.PickupCarried) != 0;
            if (view.Finished || tick < timing.x) continue;
            if (carried)
            {
                DrawCarriedPickup(view, info, timing, style, tick);
                continue;
            }
            float age = (tick - timing.x) / 40f;
            float endAge = (timing.y - timing.x) / 40f;
            bool aerial = (flags & KillReplayClip.PickupAerial) != 0;
            // Separation can precede the host pickup clock by a tick. Keep the flight
            // airborne until the recorded catch, preserving the collection tail.
            if (aerial && endAge >= CapPickup.FlightTime)
            {
                float corrected = CapPickup.FlightTime - 1f / 40f;
                age = age < endAge ? age * corrected / endAge : corrected + (age - endAge);
                endAge = corrected;
            }
            // The mirror case: a ground pickup recorded a tick before the flight ends still lands first
            else if ((flags & KillReplayClip.PickupGround) != 0 && (flags & KillReplayClip.PickupStationary) == 0 &&
                endAge > 0f && endAge < CapPickup.FlightTime)
            {
                float corrected = CapPickup.FlightTime;
                age = age < endAge ? age * corrected / endAge : corrected + (age - endAge);
                endAge = corrected;
            }
            bool atEnd = tick >= timing.y;
            bool expired = (flags & KillReplayClip.PickupExpired) != 0;
            if (atEnd && !collected)
            {
                if (view.Pickup != null)
                {
                    if (expired) view.Pickup.ReplaySample(endAge, true);
                    view.Pickup.gameObject.SetActive(false);
                }
                view.Finished = true;
                continue;
            }
            if (atEnd && tick >= timing.y + 12f)
            {
                if (view.Pickup != null) view.Pickup.gameObject.SetActive(false);
                view.Finished = true;
                continue;
            }
            bool fresh = view.Pickup == null;
            if (fresh)
            {
                Color tint = PickupColor(id, owner, hat);
                Color flightTint = style.y >= 0f ? PlayerCap.ColorFor((int)style.y) : tint;
                view.Pickup = CapPickup.Create(id, clip.Pickups[offset], owner, hat, tint,
                    style.x < 0f ? float.PositiveInfinity : style.x, FriendlyPickup(owner),
                    clip.Pickups[offset + 1], stationary: (flags & KillReplayClip.PickupStationary) != 0, flightTint: flightTint);
                view.Pickup.transform.SetParent(WorldRoot, true);
                view.Pickup.enabled = false;
                nextAudioScan = 0f;
            }
            if (atEnd)
                view.Pickup.ReplayCollect(endAge, (flags & KillReplayClip.PickupDenied) != 0, !fresh || tick - timing.y <= 2f,
                    aerial ? true : (flags & KillReplayClip.PickupGround) != 0 ? false : (bool?)null);
            view.Pickup.ReplaySample(age, !fresh);
            if (!view.Pickup.gameObject.activeSelf) view.Finished = true;
        }
    }

    private void DrawCarriedPickups(float elapsed)
    {
        if (pickupViews == null) return;
        float tick = elapsed * 40f;
        for (int i = 0; i < pickupViews.Length; i++)
        {
            int offset = PickupOffset(i);
            Vector3 info = clip.Pickups[offset + 2], timing = clip.Pickups[offset + 3], style = clip.Pickups[offset + 4];
            if (((int)timing.z & KillReplayClip.PickupCarried) != 0 && tick >= timing.x && !pickupViews[i].Finished)
                DrawCarriedPickup(pickupViews[i], info, timing, style, tick);
        }
    }

    private void DrawCarriedPickup(PickupView view, Vector3 info, Vector3 timing, Vector3 style, float tick)
    {
        int id = (int)info.x, owner = (int)info.y, hat = (int)info.z;
        if (hat == Hats.GoldenCap) return;
        Transform carrier = tick < timing.y ? ReplayActorRoot((int)style.z) : null;
        if (carrier == null)
        {
            if (view.Carried != null) view.Carried.gameObject.SetActive(false);
            if (tick >= timing.y) view.Finished = true;
            return;
        }
        if (view.Carried == null)
        {
            Transform anchor = new GameObject("Replay carried team cap").transform;
            anchor.SetParent(WorldRoot, false);
            view.Carried = PlayerCap.Attach(anchor, PickupColor(id, owner, hat), false, hat);
        }
        view.Carried.gameObject.SetActive(true);
        view.Carried.transform.SetPositionAndRotation(carrier.position + Vector3.up * 2f, carrier.rotation);
    }

    private Gun Form(int index) => forms != null && index >= 0 && index < forms.Length ? forms[index] : null;

    private static HeldGun CreateMount(Transform parent, int layer, Color color, int skin, int handStyle, bool teams)
    {
        Transform mount = new GameObject("Replay Weapon Mount").transform;
        mount.SetParent(parent, false);
        return new HeldGun { Mount = mount, Layer = layer, Color = color, Skin = skin, HandStyle = handStyle, Teams = teams };
    }

    private readonly List<Transform> modelTransforms = new List<Transform>();
    private readonly List<Collider> modelColliders = new List<Collider>();
    private readonly List<Sway> modelSways = new List<Sway>();

    private void Equip(HeldGun held, int index, float morph = -1f)
    {
        Gun form = Form(index);
        if (held.Form == form) return;
        Transform old = held.Model;
        held.Morph = null;
        if (old != null)
        {
            // A change of form morphs from the old model, so that one goes at the frame's end
            if (morph >= 0f)
            {
                old.gameObject.SetActive(false);
                Destroy(old.gameObject);
            }
            else ShelveGun(held);
        }
        held.Form = form;
        held.BeamTemplate = null;
        held.Model = held.Anchor = held.Hip = held.Ads = null;
        held.Clock.LastShot = -1f;
        held.Stroke = Vector3.zero;
        if (form == null || form.prefab == null) return;

        ShelvedGun reused = TakeShelvedGun(form, held.Layer);
        GameObject model;
        LineRenderer line;
        if (reused != null)
        {
            model = reused.Model;
            model.transform.SetParent(held.Mount, false);
            model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            line = reused.Beam;
            held.SwayRecovery = reused.SwayRecovery;
        }
        else
        {
            model = Instantiate(form.prefab, held.Mount, false);
            model.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            GunModel.Build(model, form);
            model.GetComponentsInChildren(true, modelTransforms);
            foreach (Transform part in modelTransforms) part.gameObject.layer = held.Layer;
            modelTransforms.Clear();
            model.GetComponentsInChildren(true, modelColliders);
            foreach (Collider collider in modelColliders) collider.enabled = false;
            modelColliders.Clear();
            model.GetComponentsInChildren(true, modelSways);
            foreach (Sway sway in modelSways) sway.enabled = false;
            modelSways.Clear();
            line = model.GetComponentInChildren<LineRenderer>(true);
            if (line != null) line.enabled = false;
            Sway swaySettings = model.GetComponent<Sway>();
            held.SwayRecovery = swaySettings != null ? swaySettings.smooth : 10f;
        }
        Transform anchor = model.transform.Find("Anchor");
        if (reused != null)
        {
            held.AnchorHome = reused.AnchorHome;
            held.AnchorTurn = reused.AnchorTurn;
            if (anchor != null) anchor.SetLocalPositionAndRotation(held.AnchorHome, held.AnchorTurn);
        }
        else if (anchor != null)
        {
            held.AnchorHome = anchor.localPosition;
            held.AnchorTurn = anchor.localRotation;
        }
        if (old != null && morph >= 0f)
        {
            held.Morph = GunMorph.Begin(model, old.gameObject, 1f);
        }
        held.Model = model.transform;
        held.BeamTemplate = line;
        held.Anchor = anchor;
        held.Hip = held.Model.Find("States/Hip");
        held.Ads = held.Model.Find("States/ADS");
        GunSatellites parts;
        if (reused != null)
        {
            held.Hands = reused.Hands;
            held.Hands.SetColor(held.Color, held.Teams);
            parts = reused.Parts;
            parts.SetColor(held.Color);
            model.SetActive(true);
        }
        else
        {
            held.Hands = DroneHands.AttachToDisplay(held.Model, model, held.Color);
            parts = GunSatellites.AttachToDisplay(held.Model, model, form, held.Color);
        }
        held.Hands.Wear(held.Skin, held.HandStyle, held.Teams);
        held.Clock.FirstTick = clip.StartTick;
        held.Hands.ReplayClock = held.Clock;
        parts.demoShots = false;
        parts.ReplayClock = held.Clock;
        parts.ReplayViewer = replayCamera != null ? replayCamera.transform : null;
        held.Parts = parts;
        parts.DisplayFinish = held.Finish;
        // Gun Game's unarmed step (the killer's snatch, or a victim or bystander with no gun): only the hands show
        if (held.Unarmed)
        {
            // (DroneHands hides the model every frame, sparing the hands, which are inside it)
            held.Hands.ReplayUnarmed = true;
            parts.GetComponentsInChildren(true, rendererBuffer);
            foreach (Renderer r in rendererBuffer) r.forceRenderingOff = true;
            rendererBuffer.Clear();
        }
    }

    private void BuildAimTrack()
    {
        int start = clip.KillerStart;
        bool aimed = start == 0 && (clip.ActionsAt(start, false) & 256) != 0;
        Gun initial = Form(clip.FormAt(start, false));
        float blend = aimed ? 1f : 0f;
        aimAtTick[start] = new AimState
        {
            Pose = blend, Sight = blend,
            Fov = AimFov(initial, aimed),
            Lens = initial != null ? initial.scopeViewmodelFov : 0f,
            Scope = initial != null && initial.scopeViewmodelFov > 0f ? blend : 0f
        };
        for (int i = start; i < clip.Ticks; i++)
        {
            AimState next = SampleSight(i, clip.LeadSeconds / clip.Ticks);
            if (clip.FormAt(i + 1, false) != clip.FormAt(i, false)) next.Pose = 0f;
            aimAtTick[i + 1] = next;
        }
    }

    private static float AimFov(Gun form, bool aiming) => !aiming ? GameSettings.Fov :
        form != null && form.scopeFov > 0f ? GameSettings.ScopeFov : GameSettings.Fov * Player.AimFovMultiplier;

    private AimState SampleSight(int tick, float dt)
    {
        AimState state = aimAtTick[tick];
        Gun form = Form(clip.FormAt(tick, false));
        bool aiming = (clip.ActionsAt(tick, false) & 256) != 0;
        float target = aiming ? 1f : 0f;
        state.Pose = Mathf.Lerp(state.Pose, target, LookRules.Ease(form != null ? form.aimSpeed : 15f, dt));
        float rate = LookRules.SightRate(state.Fov, GameSettings.Fov * Player.AimFovMultiplier,
            aiming && form != null && form.scopeFov > 0f);
        float ease = LookRules.Ease(rate, dt);
        state.Sight = Mathf.Lerp(state.Sight, target, ease);
        state.Fov = Mathf.Lerp(state.Fov, AimFov(form, aiming), ease);
        bool hasLens = form != null && form.scopeViewmodelFov > 0f;
        if (hasLens) state.Lens = form.scopeViewmodelFov;
        state.Scope = LookRules.ScopeBlend(state.Scope, aiming && hasLens, dt);
        return state;
    }

    private void PoseAttacker(float blend)
    {
        if (attacker.Anchor != null && attacker.Hip != null && attacker.Ads != null)
        {
            Vector3 offset = attacker.Model != null
                ? attacker.Model.TransformVector(GunSatelliteLayout.HipOffset(GunSatelliteLayout.FormOf(attacker.Form))) : Vector3.zero;
            attacker.Anchor.position = Vector3.Lerp(attacker.Hip.position + offset, attacker.Ads.position, LookRules.SightPose(blend));
        }
    }

    private void SampleWeapon(HeldGun held, bool victimGun, int tick, int next, float blend)
    {
        held.Finish = clip.FinishAt(tick, victimGun);
        int a = clip.AnimationAt(tick, victimGun), b = clip.AnimationAt(next, victimGun);
        held.Clock.Energy = Mathf.Lerp(a & 127, b & 127, blend) / 127f;
        held.Clock.Reload = SamplePhase(a, b, 7, blend);
        int action = clip.ActionsAt(tick, victimGun);
        int hand = action & 255, nextHand = clip.ActionsAt(next, victimGun) & 255;
        held.Clock.Aiming = (action & 256) != 0;
        held.Clock.Cook = HandPhase(hand, nextHand, 1, blend);
        held.Clock.Throw = HandPhase(hand, nextHand, 128, blend);
        float morph = SamplePhase(a, b, 14, blend);
        int form = clip.FormAt(tick, victimGun);
        if (held.Model == null && morph >= 0f) Equip(held, ((a >> 21) & 7) - 1);
        Equip(held, form, morph);
        if (held.Morph != null)
        {
            held.Morph.SampleReplay(morph);
            if (morph < 0f || morph >= 1f) held.Morph = null;
        }
    }

    private static float HandPhase(int current, int next, int first, float blend)
    {
        int phase = current - first, following = next - first;
        if (phase < 0 || phase > 126) return -1f;
        if (following < phase || following > 126) return phase / 126f;
        return Mathf.Lerp(phase, following, blend) / 126f;
    }

    private static float SamplePhase(int a, int b, int shift, float t)
    {
        float from = KillReplayClip.Phase(a, shift), to = KillReplayClip.Phase(b, shift);
        return from < 0f || to < from ? from : Mathf.Lerp(from, to, t);
    }

    private static void RecoverKick(HeldGun held, float now, float steady = 0f)
    {
        float dt = Mathf.Max(0f, now - held.RecoveryTime);
        held.RecoveryTime = now;
        if (held.Model == null) return;
        if (held.Stroke != Vector3.zero && held.Clock.LastShot >= 0f)
            Weapon.RecoverModel(held.Model, held.Form, ref held.Stroke, now - held.Clock.LastShot);
        held.Model.localRotation = Quaternion.Slerp(held.Model.localRotation, Quaternion.identity, LookRules.Ease(LookRules.SwayRate(held.SwayRecovery, steady), dt));
    }

    private void PlayShots(float elapsed, float aimBlend)
    {
        for (int i = 0; i < beams.Count; i++)
        {
            ReplayBeam beam = beams[i];
            if (beam.Fade.Line.enabled && beam.Fade.SampleAge(elapsed - beam.Started)) beam.Fade.Line.enabled = false;
        }

        float impactTime = elapsed - attacker.Clock.Delta;
        float clipTick = elapsed * (clip.Ticks / clip.LeadSeconds);
        while (nextShot < clip.Shots.Length && KillReplayClip.ShotTick(clip.Shots[nextShot]) <= clipTick)
        {
            Vector4 shot = clip.Shots[nextShot++];
            bool fromVictim = KillReplayClip.VictimShot(shot);
            HeldGun held = fromVictim ? defender : attacker;
            Equip(held, KillReplayClip.ShotForm(shot));
            if (!fromVictim) PoseAttacker(aimBlend);
            float shotTime = KillReplayClip.ShotTick(shot) * (clip.LeadSeconds / clip.Ticks);
            int key = KillReplayClip.ShotTick(shot) * 2 + (fromVictim ? 1 : 0);
            var trigger = triggers[key];
            Vector3 muzzle = trigger.HasValue ? trigger.Value.Muzzle :
                held.BeamTemplate != null ? held.BeamTemplate.transform.position : held.Mount.position;
            DrawBeam(held, muzzle, new Vector3(shot.x, shot.y, shot.z), shotTime, elapsed);
            if (replayImpacts != null) replayImpacts.StepSparks(Mathf.Max(0f, shotTime - impactTime));
            impactTime = Mathf.Max(impactTime, shotTime);
            ShowContact(held, shot, shotTime);
            if (!KillReplayClip.ExtraPellet(shot) && held.Form != null && held.Model != null)
            {
                int shotTick = Mathf.Clamp(KillReplayClip.ShotTick(shot), clip.KillerStart, clip.Ticks);
                float sight = fromVictim ? 0f : aimAtTick[shotTick].Sight;
                RecoverKick(held, shotTime, Weapon.AimSteadiness(held.Form, sight, aimingSwayMultiplier));
                held.Clock.LastShot = shotTime;
                bool aimedShot = !fromVictim && (clip.ActionsAt(shotTick, false) & 256) != 0;
                held.Stroke = Weapon.KickModel(held.Model, held.Form, sight);
                held.Flash.Fire(held.Mount, held.Form, Weapon.TracerColor(held.Color), held.Layer,
                    aimedShot && held.Form.scopeViewmodelFov > 0f, shotTime, sight: sight);
                PlayerSounds sounds = fromVictim ? returnFire : gunSounds;
                if (sounds != null) sounds.PlayShot(held.Form);
            }
        }
        if (replayImpacts != null) replayImpacts.StepSparks(Mathf.Max(0f, elapsed - impactTime));
    }

    private void ShowContact(HeldGun held, Vector4 shot, float shotTime)
    {
        var kind = KillReplayClip.Kind(shot);
        if (kind == KillReplayClip.ContactKind.Miss || held.Form == null) return;
        // The killer's hits tick like live ones; the killing shot gets the kill sound at the impact instead
        if (kind == KillReplayClip.ContactKind.Drone && held == attacker && !KillReplayClip.ExtraPellet(shot)
            && KillReplayClip.ShotTick(shot) < clip.Ticks)
            FeedbackUI.PlayReplayHit(hitSound, false, false);
        Vector3 end = new Vector3(shot.x, shot.y, shot.z);
        if (kind == KillReplayClip.ContactKind.Field)
        {
            fieldHits[nextFieldHit] = new Vector4(end.x, end.y, end.z, shotTime);
            nextFieldHit = (nextFieldHit + 1) % fieldHits.Length;
            return;
        }
        EnsureReplayImpacts();
        Vector3 normal = KillReplayClip.ShotNormal(shot);
        int count = held.Form.impactSparks;
        if (kind == KillReplayClip.ContactKind.Scenery) replayImpacts.PlaceMark(markPrefab, end, normal, shotTime);
        else if (held != attacker || clip.CollateralTier == 0 || shotTime < clip.LeadSeconds - .01f) count = Mathf.Max(1, count / 2);
        replayImpacts.Emit(end, normal, Weapon.TracerColor(held.Color), count, KillReplayClip.ShotSurface(shot),
            scenery: kind == KillReplayClip.ContactKind.Scenery);
    }

    private void DrawBeam(HeldGun held, Vector3 muzzle, Vector3 end, float shotTime, float elapsed)
    {
        if (held.BeamTemplate == null || held.Form == null) return;
        float age = elapsed - shotTime;
        if (age >= Mathf.Max(0.01f, held.Form.beamTime)) return;

        int index = -1;
        for (int i = 0; i < beams.Count; i++)
            if (!beams[i].Fade.Line.enabled) { index = i; break; }
        if (index < 0)
        {
            var tracer = new GameObject("Replay Tracer", typeof(LineRenderer), typeof(BeamFade));
            tracer.transform.SetParent(WorldRoot, false);
            index = beams.Count;
            beams.Add(new ReplayBeam { Fade = tracer.GetComponent<BeamFade>() });
        }

        ReplayBeam beam = beams[index];
        Weapon.StartTracer(beam.Fade, held.BeamTemplate, held.Form, end, Weapon.TracerColor(held.Color), muzzle);
        beam.Fade.enabled = false; // The replay samples its age explicitly.
        beam.Fade.SampleAge(age);
        beam.Started = shotTime;
        beams[index] = beam;
    }

    private Image capshotStar;
    private float starStart;

    private void BuildOverlay(Transform canvas, string killerName, Color killerColor, string highlightLabel)
    {
        overlay = Bar("Kill Replay", canvas, Color.clear);
        replaySafe = UITheme.NewSafeArea(overlay, "Replay safe area");
        Color bandColor = new Color(0.025f, 0.045f, 0.075f, 0.92f);
        RectTransform top = Bar("Replay header", replaySafe, bandColor);
        Place(top, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -42f), Vector2.zero);
        Color accent = bestPlay ? UITheme.Reward : final || clip.Headshot ? UITheme.Capshot : UITheme.Danger;
        Text title = UITheme.NewText("Replay title", top, 24, UITheme.TextColor, TextAnchor.MiddleLeft);
        UITheme.SetFont(title, UITheme.FontRole.Display);
        title.text = final ? highlightLabel ?? (clip.Headshot ? "FINAL CAPSHOT" : "FINAL KILL") : "KILLCAM";
        title.rectTransform.anchorMax = new Vector2(0.60f, 1f);
        title.rectTransform.offsetMin = new Vector2(44f, 0f);
        title.rectTransform.offsetMax = new Vector2(-8f, 0f);
        title.resizeTextForBestFit = true;
        title.resizeTextMinSize = 12;
        title.resizeTextMaxSize = 24;
        title.horizontalOverflow = HorizontalWrapMode.Wrap;
        title.verticalOverflow = VerticalWrapMode.Truncate;
        Image dot = UITheme.NewImage("Replay indicator", top, accent, 5f);
        Place(dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
            new Vector2(22f, -5f), new Vector2(32f, 5f));
        Text replay = UITheme.NewText("Replay label", top, 15, UITheme.MutedText, TextAnchor.MiddleRight);
        UITheme.SetFont(replay, UITheme.FontRole.Body);
        replay.text = "REPLAY";
        replay.rectTransform.offsetMax = new Vector2(-24f, 0f);
        replay.rectTransform.anchorMin = new Vector2(0.60f, 0f);
        replay.rectTransform.offsetMin = new Vector2(4f, 0f);
        replay.resizeTextForBestFit = true;
        replay.resizeTextMinSize = 10;
        replay.resizeTextMaxSize = 18;
        replayTimeLabel = replay;
        UITheme.SetFont(replayTimeLabel, UITheme.FontRole.Data);

        RectTransform footer = Bar("Replay footer", replaySafe, bandColor);
        Place(footer, Vector2.zero, Vector2.right, Vector2.zero, new Vector2(0f, FooterHeight));
        perspective = UITheme.NewText("Killer perspective", footer, 17, UITheme.MutedText, TextAnchor.MiddleLeft);
        UITheme.SetFont(perspective, UITheme.FontRole.Body);
        perspective.text = bestPlay ? "BEST PLAY  /  FULL SEQUENCE" : final ? "DECISIVE ELIMINATION" : "KILLER’S PERSPECTIVE";
        perspective.resizeTextForBestFit = true;
        perspective.resizeTextMinSize = 10;
        perspective.resizeTextMaxSize = 17;
        perspective.horizontalOverflow = HorizontalWrapMode.Wrap;
        perspective.verticalOverflow = VerticalWrapMode.Truncate;

        RectTransform track = Bar("Replay timeline", footer, new Color(0.73f, 0.81f, 0.92f, 0.32f));
        Place(track, Vector2.zero, Vector2.right, new Vector2(24f, 63f), new Vector2(-24f, 68f));
        progress = Bar("Elapsed", track, final ? accent : UITheme.HudAccent);
        float hit = Mathf.InverseLerp(clip.StartTime, clip.ClipDuration, clip.LeadSeconds);
        RectTransform marker = Bar("Lethal hit", track, UITheme.Capshot);
        impactMarker = marker.GetComponent<Image>();
        Place(marker, new Vector2(hit, 0f), new Vector2(hit, 1f), new Vector2(-2f, -5f), new Vector2(2f, 5f));
        int eliminations = 1;
        if (bestPlay)
        {
            for (int i = 0; i < clip.ExtraCount; i++)
            {
                int death = clip.ExtraDeathTick(i);
                if (death < clip.KillerStart || death >= clip.Ticks || clip.ExtraActor(i) == clip.Killer) continue;
                float position = Mathf.InverseLerp(clip.StartTime, clip.ClipDuration, death / 40f);
                RectTransform killMarker = Bar("Earlier elimination", track, clip.ExtraHeadshot(i) ? UITheme.Capshot : UITheme.HudAccent);
                Place(killMarker, new Vector2(position, 0f), new Vector2(position, 1f), new Vector2(-1.5f, -3f), new Vector2(1.5f, 3f));
                eliminations++;
            }
            perspective.text = eliminations > 1 ? $"HIGHLIGHT  /  {eliminations} ELIMINATIONS SHOWN" : "HIGHLIGHT  /  FULL SEQUENCE";
        }
        RectTransform accentRule = Bar("Replay accent", top, accent);
        Place(accentRule, Vector2.zero, Vector2.right, Vector2.zero, new Vector2(0f, 2f));
        Image knob = UITheme.NewImage("Playhead", track, UITheme.TextColor, 6f);
        playhead = knob.rectTransform;

        // The same killer, weapon, Capshot and respawn rows as the death card.
        bool capshot = clip.Headshot;
        Gun lethalForm = clip.Grenade || clip.Grabbed ? null : Form(clip.GunForm);
        string weaponName = clip.Grenade ? Manager.PlasmaWeaponName
            : clip.Snatched ? Manager.SnatchWeaponName : clip.Shoved ? Manager.ShoveWeaponName
            : lethalForm != null && !string.IsNullOrEmpty(lethalForm.gunName) ? lethalForm.gunName : "UNKNOWN WEAPON";
        Sprite weaponIcon = clip.Grenade ? UITheme.Ring : clip.Snatched ? UITheme.SnatchIcon : clip.Shoved ? UITheme.ShoveIcon
            : lethalForm != null ? HudFeedback.IconFor(lethalForm.image) : null;
        string duel = final ? null : FeedbackUI.DeathDuel;
        bool showDuel = !string.IsNullOrEmpty(duel);
        killerCardHeight = (showDuel ? 28f : 0f) + 108f + 28f + (capshot ? 28f : 0f) + (final ? 12f : 40f);
        killerCard = UITheme.NewAnnounceCard("Killer card", replaySafe, accent).rectTransform;
        RectTransform card = killerCard;
        card.sizeDelta = new Vector2(FeedbackUI.DeathCardWidth, killerCardHeight);
        Text label = FeedbackUI.CardText("Killer label", card, 15, accent, 16f, 20f, true);
        label.text = final ? (highlightLabel != null ? "PLAY BY" : "FINAL KILL BY") : string.IsNullOrEmpty(FeedbackUI.DeathTitle) ? "ELIMINATED BY" : FeedbackUI.DeathTitle;
        Text name = FeedbackUI.CardText("Killer name", card, 34, FeedbackUI.KillerNameTint(killerColor), 38f, 52f, true);
        UITheme.SetFont(name, UITheme.FontRole.Display);
        name.text = string.IsNullOrEmpty(killerName) ? "KILLER" : killerName.ToUpperInvariant();
        name.supportRichText = false;
        name.resizeTextForBestFit = true;
        name.resizeTextMinSize = 20;
        name.resizeTextMaxSize = 34;
        name.horizontalOverflow = HorizontalWrapMode.Wrap;
        name.verticalOverflow = VerticalWrapMode.Truncate;
        Image divider = UITheme.NewImage("Divider", card, UITheme.AnnounceDivider, 0f);
        UITheme.Place(divider.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -98f),
            new Vector2(FeedbackUI.DeathCardWidth - 80f, 1f));
        RectTransform weaponRow = FeedbackUI.IconRow("Weapon", card, out Image icon, out Text weapon, UITheme.HudText, false);
        weapon.text = weaponName.ToUpperInvariant();
        FeedbackUI.LayoutIconRow(weaponRow, icon, weapon, weaponIcon, 108f);
        if (showDuel)
            FeedbackUI.CardText("Duel", card, 17, UITheme.HudText, capshot ? 164f : 136f, 26f, true).text = duel;
        if (capshot)
        {
            RectTransform capshotRow = FeedbackUI.IconRow("Capshot", card, out Image star, out Text tag, UITheme.Capshot, true);
            capshotStar = star;
            starStart = Time.unscaledTime;
            star.color = UITheme.Capshot;
            tag.text = "CAPSHOT";
            FeedbackUI.LayoutIconRow(capshotRow, star, tag, UITheme.Sparkle, 136f);
        }

        entryFade = Bar("Replay transition", overlay, new Color(0f, 0f, 0f, final ? .72f : 1f)).GetComponent<Image>();
        if (final) return;
        respawnLabel = UITheme.NewText("Respawn countdown", card, 16, UITheme.HudText, TextAnchor.MiddleCenter);
        FeedbackUI.StyleRespawnLabel(respawnLabel);
        UITheme.Place(respawnLabel.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 12f),
            new Vector2(FeedbackUI.DeathCardWidth - 32f, 22f));
        respawnFill = FeedbackUI.NewRespawnBar(card);
        RefreshRespawnLabel();

        Image skip = UITheme.NewImage("Skip replay", footer, new Color(0.17f, 0.24f, 0.36f, 0.75f), 5f);
        skip.raycastTarget = true;
        skipRect = skip.rectTransform;
        Button button = skip.gameObject.AddComponent<Button>();
        button.targetGraphic = skip;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(SkipDeathReplay);
        skip.gameObject.AddComponent<MenuSoundHook>();
        Text hint = UITheme.NewText("Skip hint", skip.transform, 17, UITheme.TextColor, TextAnchor.MiddleCenter);
        hint.text = TouchControls.UsingTouch ? "SKIP" : "SKIP  /  JUMP";
        LayoutReplay();
        entryFade.transform.SetAsLastSibling();
    }

    private void LayoutReplay()
    {
        Vector2 size = replaySafe.rect.size;
        if (overlaySize == size) return;
        overlaySize = size;
        // A narrow phone gives its footer to the skip action. The timeline always has its own row.
        perspective.gameObject.SetActive(size.x >= (final ? VoteWidth + VoteMargin + 210f : 350f));
        bool dock = size.x >= 1.5f * size.y && size.x >= 760f;
        // The bars span the screen; what's read or pressed keeps to the HUD's centred area on ultrawide
        float side = HudRules.SafeInset(size.x, size.y);
        Place(perspective.rectTransform, Vector2.zero, Vector2.right, new Vector2(24f + side, 8f),
            new Vector2((final ? -VoteWidth - VoteMargin - 16f : -178f) - side, 54f));
        Place(skipRect, Vector2.right, Vector2.right, new Vector2(-164f - side, 8f), new Vector2(-20f - side, 54f));
        Vector2 anchor = dock ? Vector2.zero : new Vector2(.5f, 0f);
        killerCard.anchorMin = killerCard.anchorMax = killerCard.pivot = anchor;
        killerCard.sizeDelta = new Vector2(FeedbackUI.DeathCardWidth, killerCardHeight);
        killerCard.anchoredPosition = new Vector2(dock ? 24f + side : 0f, FooterHeight + 12f);
        float room = Mathf.Max(1f, size.y * .5f - FooterHeight - 32f);
        float fit = Mathf.Min(Mathf.Max(1f, size.x - 48f) / FeedbackUI.DeathCardWidth, room / killerCardHeight);
        killerCard.localScale = Vector3.one * Mathf.Min(dock ? .82f : .92f, fit);
    }

    private static void Place(RectTransform rect, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        rect.anchorMin = anchorMin;
        rect.anchorMax = anchorMax;
        rect.offsetMin = offsetMin;
        rect.offsetMax = offsetMax;
    }

    private static RectTransform Bar(string name, Transform parent, Color color)
    {
        Image image = UITheme.NewImage(name, parent, color, 0f);
        image.raycastTarget = false;
        RectTransform r = image.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
        return r;
    }

    private static Transform Primitive(PrimitiveType type, string name, Transform parent)
    {
        GameObject obj = GameObject.CreatePrimitive(type);
        obj.name = name;
        obj.GetComponent<Collider>().enabled = false;
        obj.transform.SetParent(parent, false);
        return obj.transform;
    }

    private void Update()
    {
        if (capshotStar != null) FeedbackUI.AnimateDeathStar(capshotStar, Time.unscaledTime - starStart);
        if (contextOnly) return;
        BuildNextExtra();
        LayoutReplay();
        float elapsed = Time.unscaledTime - startedAt;
        float left = clip.ClipDuration - startOffset - elapsed;
        float untilExit = left + respawnBridge;
        if (entryFade != null)
        {
            float duration = GameSettings.ReducedMotion ? .08f : .16f;
            float alpha = Mathf.SmoothStep(final ? .72f : 1f, 0f, elapsed / duration);
            if (!final)
            {
                // Fade toward the host deadline, or the bounded spectator fallback.
                float remaining = respawnSeconds != null ? respawnSeconds() : 0f;
                if (remaining > 0f && remaining <= duration && respawnFadeEnd < 0f)
                    respawnFadeEnd = elapsed + remaining;
                // Bound the blackout if network delivery of the new body is late.
                if (respawnFadeEnd >= 0f)
                    alpha = Mathf.Max(alpha, Mathf.SmoothStep(1f, 0f, Mathf.Max(respawnFadeEnd - elapsed, elapsed - respawnFadeEnd - .08f) / duration));
                alpha = Mathf.Max(alpha, Mathf.SmoothStep(1f, 0f, untilExit / duration));
            }
            if (entryFade.gameObject.activeSelf != (alpha > 0f)) entryFade.gameObject.SetActive(alpha > 0f);
            if (alpha > 0f) entryFade.color = new Color(0f, 0f, 0f, alpha);
        }
        if (!final && (untilExit <= 0f ||
            (elapsed > .2f && !GameInput.Blocked && !MenuDialog.IsOpen && GameInput.Pressed(GameInput.Jump))))
        {
            ExitRequested = true;
            return;
        }
        if (!final)
        {
            RefreshRespawnLabel();
            // Keep the final pose without sampling past the clip or replaying effects.
            if (left <= 0f)
            {
                if (previousDrawTime < clip.ClipDuration) Draw(clip.ClipDuration);
                return;
            }
        }
        Draw(final ? clip.EndReplayTime(bestPlay, elapsed) : startOffset + elapsed);
    }

    private void LateUpdate()
    {
        if (contextOnly) return;
        EnsureListener();
        UpdateReplayAudio();
    }

    // Nothing is heard without an enabled AudioListener: the final kill cam can play with no live
    // camera listening (the map camera stays off when the match ended), so the replay camera listens then
    private void EnsureListener()
    {
        if (replayCamera == null) return;
        if (ownListener == null)
        {
            ownListener = replayCamera.GetComponent<AudioListener>();
            createdReplayListener = ownListener == null;
            if (createdReplayListener) ownListener = replayCamera.gameObject.AddComponent<AudioListener>();
            originalListenerEnabled = !createdReplayListener && ownListener.enabled;
            nextListenerScan = 0f;
        }
        if (Time.unscaledTime >= nextListenerScan)
        {
            nextListenerScan = Time.unscaledTime + .25f;
            foreach (AudioListener listener in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
            {
                if (listener == ownListener || !listener.isActiveAndEnabled) continue;
                if (!suspendedListeners.Contains(listener)) suspendedListeners.Add(listener);
                listener.enabled = false;
            }
        }
        ownListener.enabled = true;
        liveListener = ownListener;
    }

    private void RestoreListeners()
    {
        if (ownListener != null)
        {
            ownListener.enabled = originalListenerEnabled;
            if (createdReplayListener) Destroy(ownListener);
        }
        ownListener = liveListener = null;
        foreach (AudioListener listener in suspendedListeners)
            if (listener != null) listener.enabled = true;
        suspendedListeners.Clear();
    }

    private void PositionReturnFire()
    {
        if (returnFire == null) return;
        if (liveListener == null || !liveListener.isActiveAndEnabled)
        {
            foreach (var listener in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
                if (listener.isActiveAndEnabled) { liveListener = listener; break; }
        }
        if (liveListener == null || !liveListener.isActiveAndEnabled) return;
        // The listener can still be on the death or map camera. Preserve the
        // direction and distance of the victim as heard from the replay camera.
        Vector3 relative = replayCamera.transform.InverseTransformPoint(defender.Muzzle);
        returnFire.transform.position = liveListener.transform.position + liveListener.transform.rotation * relative;
    }

    private void UpdateReplayAudio()
    {
        if (Time.unscaledTime >= nextAudioScan)
        {
            nextAudioScan = Time.unscaledTime + AudioScanInterval;
            foreach (AudioSource source in FindObjectsByType<AudioSource>(FindObjectsSortMode.None))
            {
                if (!knownSources.Add(source)) continue;
                if (returnFire != null && source.transform == returnFire.transform) continue;
                bool extraAudio = false;
                foreach (var extra in extras)
                {
                    if (extra.Sounds == null || extra.Sounds.transform != source.transform) continue;
                    extraAudio = true;
                    break;
                }
                if (extraAudio) continue;
                if (source.transform.IsChildOf(transform) || replayPhysicsScenes.Contains(source.gameObject.scene))
                    continue;

                duckedSources.Add(new DuckedSource
                {
                    Source = source,
                    BaseVolume = source.volume,
                    AppliedVolume = source.volume
                });
            }
        }

        for (int i = 0; i < duckedSources.Count; i++)
        {
            DuckedSource entry = duckedSources[i];
            if (entry.Source == null) continue;
            float volume = entry.Source.volume;
            // Hover loops and music fades can update their own levels while the clip is playing.
            if (!Mathf.Approximately(volume, entry.AppliedVolume)) entry.BaseVolume = volume;
            entry.AppliedVolume = entry.BaseVolume * LiveVolumeScale;
            if (volume != entry.AppliedVolume) entry.Source.volume = entry.AppliedVolume;
            duckedSources[i] = entry;
        }
    }

    private void OnDisable()
    {
        ShowLive();
        RestoreListeners();
        BoundaryField.RestoreLiveRipples();
        foreach (DuckedSource entry in duckedSources)
        {
            if (entry.Source != null && Mathf.Approximately(entry.Source.volume, entry.AppliedVolume))
                entry.Source.volume = entry.BaseVolume;
        }
        duckedSources.Clear();
        knownSources.Clear();
        nextAudioScan = 0f;
    }

    private void RefreshRespawnLabel()
    {
        if (respawnLabel == null || respawnSeconds == null) return;
        float remaining = Mathf.Max(0f, respawnSeconds());
        respawnFill.localScale = new Vector3(Mathf.Clamp01(1f - remaining / Mathf.Max(0.01f, respawnDuration)), 1f, 1f);
        int seconds = Mathf.CeilToInt(remaining);
        if (seconds == lastRespawnSeconds) return;
        lastRespawnSeconds = seconds;
        respawnLabel.text = FeedbackUI.RespawnCaption(seconds);
    }

    private float PitchAt(int tick)
    {
        var trigger = triggers[tick * 2 + 1];
        return trigger.HasValue ? trigger.Value.Angles.x : clip.VictimPitchAt(tick);
    }

    // Bracket playback with the nearest camera samples or intervening trigger poses.
    private void SampleAim(int frame, float time, bool victimGun, out Vector3 eye, out Vector2 angles)
    {
        int left = frame * KillReplayClip.SampleTicks, right = left + KillReplayClip.SampleTicks;
        int offset = frame * 3;
        Vector3 a = clip.Frames[offset + 2], b = clip.Frames[offset + 5];
        Vector3 eyeA = clip.Frames[offset], eyeB = clip.Frames[offset + 3];
        Vector2 aimA = new Vector2(a.x, victimGun ? a.z : a.y);
        Vector2 aimB = new Vector2(b.x, victimGun ? b.z : b.y);
        left = Mathf.Clamp(victimGun ? clip.VictimStart : clip.KillerStart, left, right);
        if (left == right) { eyeA = eyeB; aimA = aimB; }
        int end = right;
        for (int i = left; i <= end; i++)
        {
            var sample = triggers[i * 2 + (victimGun ? 1 : 0)];
            if (!sample.HasValue) continue;
            var pose = sample.Value;
            Vector2 rotation = new Vector2(pose.Angles.x, pose.Angles.y);
            if (i <= time)
            {
                left = i;
                aimA = rotation;
                eyeA = pose.Eye;
            }
            else
            {
                right = i;
                aimB = rotation;
                eyeB = pose.Eye;
                break;
            }
        }
        float blend = Mathf.InverseLerp(left, right, time);
        eye = Vector3.Lerp(eyeA, eyeB, blend);
        angles = new Vector2(Mathf.LerpAngle(aimA.x, aimB.x, blend), Mathf.LerpAngle(aimA.y, aimB.y, blend));
    }

    private void Draw(float elapsed)
    {
        attacker.Clock.Delta = defender.Clock.Delta = Mathf.Max(0f, elapsed - previousDrawTime);
        attacker.Clock.Time = defender.Clock.Time = elapsed;
        previousDrawTime = elapsed;
        float played = Mathf.InverseLerp(clip.StartTime, clip.ClipDuration, elapsed);
        progress.anchorMax = new Vector2(played, 1f);
        if (replayTimeLabel != null)
        {
            bool slow = final && elapsed >= (bestPlay ? clip.BestPlaySlowStart : KillReplayClip.SlowMotionStart);
            bool hit = elapsed >= clip.LeadSeconds;
            bool held = bestPlay && elapsed >= clip.ClipDuration;
            int phase = held ? 3 : hit ? 2 : slow ? 1 : 0;
            int tenths = Mathf.FloorToInt(Mathf.Max(0f, elapsed - clip.StartTime) * 10f);
            if (tenths != shownReplayTenths || phase != shownReplayPhase)
            {
                shownReplayTenths = tenths;
                shownReplayPhase = phase;
                impactMarker.color = hit ? UITheme.HudText : UITheme.Capshot;
                replayTimeLabel.color = slow || hit ? UITheme.Capshot : UITheme.MutedText;
                string caption = held ? "HIGHLIGHT" : bestPlay ? (hit ? "FINISH" : "SEQUENCE")
                    : slow ? "SLOW MOTION" : "REPLAY";
                replayTimeLabel.text = caption + "  /  " +
                    (tenths / 10f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s";
            }
        }
        Place(playhead, new Vector2(played, 0.5f), new Vector2(played, 0.5f),
            new Vector2(-3.5f, -3.5f), new Vector2(3.5f, 3.5f));
        float frame = Mathf.Clamp01(elapsed / clip.LeadSeconds) * (clip.Samples - 1);
        int first = Mathf.Min(Mathf.FloorToInt(frame), clip.Samples - 2);
        int offset = first * 3;

        float tickTime = Mathf.Clamp(elapsed * (clip.Ticks / clip.LeadSeconds), 0f, clip.Ticks);
        int tick = Mathf.FloorToInt(tickTime);
        SampleAim(first, tickTime, false, out Vector3 eye, out Vector2 viewAngles);
        transform.SetPositionAndRotation(eye, Quaternion.Euler(-viewAngles.x, viewAngles.y, 0f));
        // The camera rig moves; recorded world objects must not inherit that motion.
        WorldRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        int nextTick = Mathf.Min(tick + 1, clip.Ticks);
        float victimPitch = Mathf.LerpAngle(PitchAt(tick), PitchAt(nextTick), tickTime - tick);
        AimState sight = SampleSight(tick, Mathf.Max(0f, elapsed - tick * (clip.LeadSeconds / clip.Ticks)));
        float aimBlend = sight.Pose;
        SampleAim(first, tickTime, true, out _, out Vector2 targetAngles);
        float victimYaw = targetAngles.y;
        bool crouched = clip.VictimCrouchedAt(tick);
        bool sliding = clip.VictimSlidingAt(tick);
        bool victimVisible = tick >= clip.VictimStart;
        if (!impactPlayed && victim.gameObject.activeSelf != victimVisible) victim.gameObject.SetActive(victimVisible);
        if (!impactPlayed && victimVisible) SampleWornHat(clip.Victim, head, victimColor, victimHat, tickTime, ref victimReplayHat);
        if (firstDraw || tick == clip.VictimStart)
        {
            stanceProgress = crouched ? 1f : 0f;
            slideProgress = sliding ? 1f : 0f;
        }
        Player.AdvanceStance(ref stanceProgress, ref slideProgress, crouched, sliding, defender.Clock.Delta);
        float crouch = Mathf.SmoothStep(0f, 1f, stanceProgress);
        float deathTime = Mathf.Clamp(elapsed - clip.LeadSeconds, 0f, clip.AftermathLength);
        firstDraw = false;
        int frameEnd = (first + 1) * KillReplayClip.SampleTicks;
        int frameStart = Mathf.Max(first * KillReplayClip.SampleTicks, clip.VictimStart);
        float blend = frameStart >= frameEnd ? 1f : Mathf.InverseLerp(frameStart, frameEnd, tickTime);
        Vector3 victimPosition = Vector3.Lerp(clip.Frames[offset + 1], clip.Frames[offset + 4], blend);
        victim.SetPositionAndRotation(victimPosition, Quaternion.Euler(0f, victimYaw, 0f));
        if (playerTemplate != null)
        {
            Transform standing = playerTemplate.standingCollider.transform;
            Transform standingHead = playerTemplate.standingColliderHead.transform;
            Player.ApplyShellPose(body, head, standing.localRotation, standing.localPosition, standing.localScale,
                standingHead.localPosition, standingHead.localScale, playerTemplate.crouchingCollider.transform,
                playerTemplate.crouchingColliderHead.transform.localPosition, crouch, Mathf.SmoothStep(0f, 1f, slideProgress));
            defender.Mount.localPosition = victimMountPosition + Vector3.down * Mathf.Lerp(playerTemplate.crouchAmount * crouch, playerTemplate.slideAmount, slideProgress);
        }
        Player.PoseGunAgainstWalls(defender.Mount, playerTemplate != null ? defender.Mount.localPosition : victimMountPosition, victimPitch,
            defender.BeamTemplate != null ? defender.BeamTemplate.transform : null, ref defender.Tuck, attacker.Clock.Delta);
        replayCamera.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        bool chasing = clip.Grenade && DrawGrenade(tickTime, elapsed, viewAngles.y);
        PositionReturnFire();
        DrawExtras(tickTime, elapsed);
        DrawPickups(elapsed);
        DrawFx(elapsed);
        PlayShots(elapsed, aimBlend);
        SampleWeapon(attacker, false, tick, nextTick, tickTime - tick);
        // The cell swap's sounds, as the live gun plays them (Weapon.PlayReloadSound)
        bool reloading = attacker.Clock.Reload >= 0f;
        if (reloading && !attackerReloading && attacker.Clock.Reload < 0.2f && gunSounds != null)
            gunSounds.PlayReload(attacker.Clock.CellSwapTime);
        attackerReloading = reloading;
        SampleWeapon(defender, true, tick, nextTick, tickTime - tick);
        if (!impactPlayed && victimVisible)
        {
            bool valid = TryReplayMotion(clip.Frames[offset + 1], clip.Frames[offset + 4], frameEnd - frameStart, out Vector3 motion);
            ReplayThrust(clip.Victim, victimShell, victim, motion, valid && sliding, defender, elapsed, reset: !valid);
        }
        PoseAttacker(aimBlend);
        replayCamera.fieldOfView = chasing ? GameSettings.Fov : sight.Fov;
        if (gunCamera != null)
        {
            gunCamera.enabled = !chasing;
            float fov = playerTemplate.viewmodelFov;
            if (attacker.Form != null && attacker.Form.scopeViewmodelFov <= 0f)
                fov = LookRules.IronSightLens(fov, sight.Sight);
            gunCamera.fieldOfView = LookRules.ScopeLens(fov, sight.Lens, sight.Scope);
        }

        // A grab kill: the free hand reaches out just before the kill lands
        if (clip.Grabbed && !grabPlayed && elapsed >= clip.LeadSeconds - GrabLead && attacker.Hands != null)
        {
            grabPlayed = true;
            attacker.Hands.Grab(clip.Snatched ? DroneHands.GrabKind.Snatch : DroneHands.GrabKind.Shove, true, clip.GoldenVictim ? Hats.GoldenCap : victimHat, PlayerCap.ColorFor(clip.Victim), clip.StartTick + clip.Ticks);
            if (gunSounds != null) gunSounds.PlaySwipe();
        }
        if (clip.Grabbed && !grabImpactPlayed && elapsed >= clip.LeadSeconds && gunSounds != null)
        {
            grabImpactPlayed = true;
            gunSounds.PlayGrabImpact((int)(clip.Snatched ? DroneHands.GrabKind.Snatch : DroneHands.GrabKind.Shove));
        }
        if (elapsed >= clip.LeadSeconds && !impactPlayed)
        {
            impactPlayed = true;
            StartRagdoll(clip.LaunchPosition, clip.LaunchYaw);
            FeedbackUI.PlayReplayHit(hitSound, true, clip.Headshot);
            if (clip.Grenade)
            {
                if (projectile != null) Destroy(projectile.gameObject);
                blast = PlasmaBlast.SpawnReplay(clip.Impact, Color.Lerp(attacker.Color, Color.white, 0.25f));
                EnsureReplayImpacts();
                replayImpacts.EmitBlast(clip.Impact, Color.Lerp(attacker.Color, Color.white, 0.25f));
                blastSound.PlayOneShot(PlasmaSounds.Boom, 0.5f);
                blastSound.PlayOneShot(KillSpark.ZapClip(), 0.25f);
            }
        }

        if (ragdoll != null)
        {
            if (discharge != null) discharge.SampleReplay(deathTime);
            // Step in replay time only. The live physics world keeps its own clock.
            const float step = 0.01f;
            if (replayCap != null && !replayCapTracked) replayCap.ReplayFlight(deathTime);
            int steps = 0;
            while (deathSimulated + step <= deathTime && steps++ < 16)
            {
                ragdoll.StepReplayPhysics(deathSimulated);
                deathPhysics.Simulate(step);
                deathSimulated += step;
            }

            if (final && !bestPlay && !chasing && !clip.Grabbed)
            {
                // Let the decisive moment leave the weapon's first-person view. Keep the camera
                // separate from the reconstructed attacker rig so effects and muzzle stay correct.
                Vector3 focus = replayCap != null && replayCap.gameObject.activeSelf ? replayCap.Pivot.position : ragdoll.FocusPoint.position;
                float blendToImpact = HudFeedback.DecorativeMotion
                    ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(deathTime / 0.42f)) : 0f;
                Quaternion aim = Quaternion.Euler(-viewAngles.x, viewAngles.y, 0f);
                Vector3 cameraOffset = aim * new Vector3(2.1f, 0.85f, -2.25f) * blendToImpact;
                cameraOffset = DeathCam.ClipOffset(eye, cameraOffset, Player.WorldMask, .16f);
                Vector3 position = eye + cameraOffset;
                Vector3 direction = focus - position;
                if (direction.sqrMagnitude > 0.01f)
                {
                    Quaternion rotation = Quaternion.Slerp(aim, Quaternion.LookRotation(direction), blendToImpact);
                    replayCamera.transform.SetPositionAndRotation(position, rotation);
                    replayCamera.fieldOfView = Mathf.Lerp(replayCamera.fieldOfView, 68f, blendToImpact);
                    // Keep the reconstructed shooter hidden until the camera clears the cap and gun.
                    bool thirdPerson = worldAttacker != null && cameraOffset.sqrMagnitude > 4f &&
                        (position - worldAttacker.Root.position).sqrMagnitude > 4f;
                    if (gunCamera != null && (thirdPerson || cameraOffset.sqrMagnitude > 0.36f || worldAttacker == null && blendToImpact > .35f)) gunCamera.enabled = false;
                    if (thirdPerson && !worldAttacker.Gone) worldAttacker.Root.gameObject.SetActive(true);
                }
            }
        }

        if (chasing && worldAttacker != null && !worldAttacker.Gone &&
            Vector3.Distance(replayCamera.transform.position, worldAttacker.Root.position) > .8f)
            worldAttacker.Root.gameObject.SetActive(true);
        if (worldAttacker != null && worldAttacker.Root.gameObject.activeSelf) DrawCarriedPickups(elapsed);
        if (blast != null) blast.StepVisual(Mathf.Min(attacker.Clock.Delta, Mathf.Max(0f, elapsed - clip.LeadSeconds)));
        RecoverKick(attacker, elapsed, Weapon.AimSteadiness(attacker.Form, sight.Sight, aimingSwayMultiplier));
        RecoverKick(defender, elapsed);
        attacker.Flash.Sample(elapsed, attacker.Model, attacker.Muzzle);
        defender.Flash.Sample(elapsed, defender.Model, defender.Muzzle);
    }

    private bool DrawGrenade(float tick, float elapsed, float yaw)
    {
        Vector3[] path = clip.GrenadePath;
        int count = path.Length;
        float sample = tick - (clip.Ticks + 1 - count);
        if (count == 0 || sample < 0f) return false;
        int first = Mathf.Min(Mathf.FloorToInt(sample), count - 1);
        int next = Mathf.Min(first + 1, count - 1);
        Vector3 point = Vector3.Lerp(path[first], path[next], sample - first);
        Vector3 travel = Vector3.ProjectOnPlane(path[next] - path[first], Vector3.up);
        if (chaseHeading == Vector3.zero)
            chaseHeading = travel.sqrMagnitude > 0.0001f ? travel.normalized : Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
        else if (travel.sqrMagnitude > 0.0001f)
            chaseHeading = Vector3.RotateTowards(chaseHeading, travel.normalized, 5f * attacker.Clock.Delta, 0f);

        // Keep the grenade framed through bounces, sticks and the blast, clear of nearby walls.
        Vector3 focus = elapsed >= clip.LeadSeconds ? clip.Impact : point;
        Vector3 offset = Vector3.up * 0.8f - chaseHeading * 2.4f;
        Vector3 chase = DeathCam.ClipOffset(focus, offset, Player.WorldMask, .12f);
        // Hold a side through a bounce until the trailing shot has room again.
        if (chase.sqrMagnitude < (chaseSide == 0f ? .36f : 1.44f))
        {
            Vector3 side = Vector3.Cross(Vector3.up, chaseHeading) * 2f;
            Vector3 right = DeathCam.ClipOffset(focus, Vector3.up * .8f + side, Player.WorldMask, .12f);
            Vector3 left = DeathCam.ClipOffset(focus, Vector3.up * .8f - side, Player.WorldMask, .12f);
            if (chaseSide == 0f || (chaseSide > 0f ? right : left).sqrMagnitude < .36f)
                chaseSide = right.sqrMagnitude > left.sqrMagnitude ? 1f : -1f;
            Vector3 alternate = chaseSide > 0f ? right : left;
            if (alternate.sqrMagnitude > .36f) chase = alternate;
            else chaseSide = 0f;
        }
        else chaseSide = 0f;
        Quaternion rotation = Quaternion.LookRotation(chase.sqrMagnitude > .0001f ? -chase : -offset);
        replayCamera.transform.SetPositionAndRotation(focus + chase, rotation);
        if (elapsed >= clip.LeadSeconds) return true;

        if (projectile == null)
            projectile = PlasmaGrenade.CreateReplay(point, Color.Lerp(attacker.Color, Color.white, 0.25f));
        Vector3 velocity = (path[next] - path[first]) * (clip.Ticks / clip.LeadSeconds);
        Vector3 stick = clip.StickInterval;
        float attachedAge = tick >= stick.x && tick < stick.y ? (tick - stick.x) * (clip.LeadSeconds / clip.Ticks) : -1f;
        projectile.SampleReplay(point, velocity, clip.LeadSeconds - elapsed, attacker.Clock.Delta, attachedAge, stick.z);
        return true;
    }

    private void StartRagdoll(Vector3 position, float yaw)
    {
        GameObject prefab = Resources.Load<GameObject>("Dead Player");
        if (prefab == null || prefab.GetComponent<DeadPlayer>() == null) return;

        deathScene = SceneManager.CreateScene("Replay Ragdoll " + ++nextDeathScene,
            new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        replayPhysicsScenes.Add(deathScene);
        deathPhysics = deathScene.GetPhysicsScene();
        CopyNearbySurfaces(position, deathScene, 12f);

        Vector3 impulse = clip.DeathImpulse;
        Color capColor = PlayerCap.ColorFor(clip.Victim);
        int hat = clip.CapDrops || clip.Snatched || clip.GoldenVictim ? DeadPlayer.NoHat : victimHat;
        ragdoll = DeadPlayer.AcquireReplay(gameObject.scene,deathScene,position,Quaternion.Euler(0f,yaw,0f),
            capColor,teamMode,hat,clip.Headshot,SkinOf(clip.Victim));
        if (ragdoll == null) { ReleaseDeathScene(); return; }
        ragdoll.Launch(clip.DeathVelocity, impulse.normalized, clip.DeathHitOffset, impulse.magnitude,
            clip.Headshot, capColor, hat, clip.LaunchSeed, WorldRoot);
        if (clip.CapDrops)
        {
            replayCap = FindDroppedPickup(clip.Victim, clip.Ticks, clip.CapLanding);
            replayCapTracked = replayCap != null;
        }
        if (clip.CapDrops && !replayCapTracked)
        {
            replayCap = CapPickup.Create(clip.GoldenVictim ? -100 : 0, clip.CapLanding, clip.Victim, victimHat,
                clip.GoldenVictim ? new Color(1f, .76f, .24f) : capColor, clip.GoldenVictim ? float.PositiveInfinity : Manager.CapLifetime,
                !clip.GoldenVictim && FriendlyPickup(clip.Victim), position + Vector3.up * Player.HeadHeight, flightTint: capColor);
            SceneManager.MoveGameObjectToScene(replayCap.gameObject, deathScene);
            replayCap.enabled = false;
            replayCap.ReplayFlight(0f);
        }
        ragdoll.ShowInReplay();
        if (!clip.Headshot)
        {
            discharge = KillSpark.ReplayDestruction(position + clip.DeathHitOffset, impulse.normalized, capColor, WorldRoot);
            EnsureReplayImpacts();
            replayImpacts.EmitKill(position + clip.DeathHitOffset, capColor, 1f);
        }
        victim.gameObject.SetActive(false);
        nextAudioScan = 0f;
    }

    // The replay ragdoll can bounce off nearby scenery without touching the live players or props.
    private void CopyNearbySurfaces(Vector3 position, Scene scene, float radius)
    {
        int count = Physics.OverlapSphereNonAlloc(position, radius, replayCollisionBuffer,
            Player.WorldMask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            Collider surface = replayCollisionBuffer[i];
            if (surface != null) CopySurface(surface, scene);
            replayCollisionBuffer[i] = null;
        }
    }

    private void CopySurface(Collider source, Scene scene)
    {
        if (source.attachedRigidbody != null) return;
        if (!(source is BoxCollider || source is MeshCollider || source is CapsuleCollider || source is SphereCollider)) return;

        GameObject proxy = new GameObject("Replay Collision");
        SceneManager.MoveGameObjectToScene(proxy, scene);
        Transform pose = source.transform;
        proxy.transform.SetPositionAndRotation(pose.position, pose.rotation);
        proxy.transform.localScale = pose.lossyScale;

        Collider copy;
        switch (source)
        {
            case BoxCollider box:
                BoxCollider boxCopy = proxy.AddComponent<BoxCollider>();
                boxCopy.center = box.center;
                boxCopy.size = box.size;
                copy = boxCopy;
                break;
            case MeshCollider mesh:
                MeshCollider meshCopy = proxy.AddComponent<MeshCollider>();
                meshCopy.cookingOptions = mesh.cookingOptions;
                meshCopy.convex = mesh.convex;
                meshCopy.sharedMesh = mesh.sharedMesh;
                copy = meshCopy;
                break;
            case CapsuleCollider capsule:
                CapsuleCollider capsuleCopy = proxy.AddComponent<CapsuleCollider>();
                capsuleCopy.center = capsule.center;
                capsuleCopy.radius = capsule.radius;
                capsuleCopy.height = capsule.height;
                capsuleCopy.direction = capsule.direction;
                copy = capsuleCopy;
                break;
            default:
                SphereCollider sphere = (SphereCollider)source;
                SphereCollider sphereCopy = proxy.AddComponent<SphereCollider>();
                sphereCopy.center = sphere.center;
                sphereCopy.radius = sphere.radius;
                copy = sphereCopy;
                break;
        }
        copy.sharedMaterial = source.sharedMaterial;
    }

    private void ReleaseDeathScene()
    {
        foreach (ExtraDrone extra in extras) ReleaseExtraDeath(extra);
        if (!deathScene.IsValid() || !deathScene.isLoaded) return;
        if (ragdoll != null) { ragdoll.ReleaseReplay(); ragdoll = null; }
        foreach (GameObject root in deathScene.GetRootGameObjects()) root.SetActive(false);
        replayPhysicsScenes.Remove(deathScene);
        SceneManager.UnloadSceneAsync(deathScene);
        deathScene = default;
    }

    public void Close()
    {
        ReleaseDeathScene();
        ShelveDrones();
        if (overlay != null) overlay.gameObject.SetActive(false);
        if (!contextOnly && replayCamera != null) replayCamera.enabled = false;
        if (gunCamera != null) gunCamera.enabled = false;
        gameObject.SetActive(false);
        Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (current == this) current = null;
        RenderPipelineManager.beginCameraRendering -= BeginCamera;
        RenderPipelineManager.endCameraRendering -= EndCamera;
        ReleaseDeathScene();
        ShowLive();
        if (gunSounds != null) gunSounds.StopReload();
        if (projectile != null) Destroy(projectile.gameObject);
        if (blast != null) Destroy(blast.gameObject);
        if (replayImpacts != null) Destroy(replayImpacts.gameObject);
        if (overlay != null) Destroy(overlay.gameObject);
    }
}
