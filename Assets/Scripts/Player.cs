using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Fusion;
using TMPro;
using UnityEngine.Rendering.Universal;

// A player's body. The host runs movement, health and death from the player's input
// (FixedUpdateNetwork); the player's own game predicts the same movement so it feels instant.
// Everything else here (camera, gun drift, HUD, team colours) is local presentation.
[RequireComponent(typeof(CharacterController))]
public class Player : NetworkBehaviour, IDamageTarget
{
    #region Variables
    public float speed;
    public float sprintModifier;
    public float crouchModifier;
    public float jumpForce;
    public int maxHealth;
    public int CombatMaxHealth => MaxHealthNow;
    // Maximum health with Outbreak's Reinforced Shell (CoopRules) and Shield+ station (StationRules);
    // maxHealth everywhere else
    public int MaxHealthNow => manager != null && manager.IsCoop
        ? StationRules.MaxHealth(CoopRules.MaxHealth(maxHealth, Upgrades), Mods)
        : maxHealth;
    // This drone's Outbreak run upgrades (0 outside Outbreak): networked in Manager.Stats, so the
    // owner's prediction and the host agree
    public long Upgrades => manager != null && Object != null && Object.IsValid ? manager.CoopUpgradesOf(Owner) : 0;
    // This drone's Outbreak station modifications (StationRules; 0 outside Outbreak), networked the same way
    public int Mods => manager != null && Object != null && Object.IsValid ? manager.CoopModsOf(Owner) : 0;
    public Transform CombatTransform => transform;
    public Camera normalCam;
    public GameObject cameraParent;
    public Transform weaponParent;
    public Transform groundDetector;
    public LayerMask ground;
    public float lengthOfSlide;
    public float slideModifier;
    public float crouchAmount;
    public float slideAmount;
    public GameObject standingCollider;
    public GameObject standingColliderHead;
    public GameObject crouchingCollider;
    public GameObject crouchingColliderHead;
    public GameObject deadPrefab;

    [Header("Character controller")]
    // Set by Capshots > Set Up Fusion from the old body colliders: the capsule's bottom (relative
    // to the player's position) and its height standing and crouching
    public float bodyBottom = -1f;
    public float standingHeight = 2f;
    public float crouchingHeight = 1.5f;

    [Header("Movement feel")]
    // How fast speed changes, in m/s per second (see Core/MovementRules). Thrust up to walking speed:
    // about 3 ticks from standing to a walk.
    public float groundAcceleration = 140f;
    // Slowing to a stop with no input: about 2.5 ticks from a walk. Pushing the opposite way brakes
    // with this and groundAcceleration together, so a counter-strafe stops a tick sooner.
    public float groundBraking = 160f;
    // Slowing to a lower speed while still moving (letting go of sprint, crouching, aiming, a slide ending)
    public float slowDownRate = 40f;
    // Thrust from walking up to sprinting speed: about a quarter of a second
    public float sprintAcceleration = 20f;
    // Steering in the air. Momentum is kept; this can turn it but never make it faster.
    public float airAcceleration = 25f;
    // In the air, speed above sprinting speed (a slide jump) bleeds off this fast
    public float airDrag = 8f;
    // Running down stairs and ramps keeps the body on the ground if the ground is at most this far below
    public float groundSnapDistance = 0.5f;
    // Seconds after running off an edge that jump still works, and before landing that a jump press is kept
    public float coyoteTime = 0.1f;
    public float jumpBufferTime = 0.1f;

    [Header("Slide")]
    // A slide starts at slideModifier x walking speed (with the gun's multiplier), or faster if already
    // going faster, slows by this much (m/s per second) down to crouching speed, and turns towards the
    // input at up to slideSteering degrees a second. Then slideCooldown seconds before the next one.
    public float slideFriction = 17f;
    public float slideSteering = 90f;
    public float slideCooldown = 0.6f;

    public ProfileData playerProfile;
    public TextMeshPro playerUsername;

    // Speeds and the jump force were tuned for the old Rigidbody movement, which multiplied them by
    // the 0.02 s physics step (and a mass of 1). This turns them into metres per second.
    private const float LegacyStep = 0.02f;

    private Transform uiHealthBar;
    private Text uiAmmo;
    private Text uiUsername;

    private CharacterController controller;
    private HitboxRoot hitboxRoot;
    private Hitbox[] standingHitboxes = new Hitbox[0];
    private Hitbox[] crouchingHitboxes = new Hitbox[0];
    private readonly Collider[] launchPadOverlaps = new Collider[16];
    private float baseFOV;
    // Degrees added to the field of view at full sprinting speed, and while sliding (CAMERA EFFECTS
    // setting). Added rather than multiplied, so a wide field of view setting doesn't balloon.
    private const float SprintFovBoost = 5f;
    private const float SlideFovBoost = 8f;
    // The widest the view ever gets: the widest setting plus a little for speed
    private const float MaxCameraFov = GameSettings.MaxFov + 10f;
    // Field of view while aiming a gun without a scope, as a share of the normal one (Look slows
    // turning to match)
    public const float AimFovMultiplier = 0.6f;

    private Vector3 weaponParentCurrentPosition;
    private Vector3 weaponParentorigin;

    // The gun's hover drift: time along its slow loop, and how far it trails behind the movement
    private float hoverCounter;
    private Vector2 weaponTrail;
    // When this body spawned (the local gun is raised into view), how far into its sprint pose the
    // gun is (0 to 1), and the colour a warp in or out is drawn in
    private float spawnedAt = -10f, sprintPose;
    private Color warpColor = Color.white;
    private Manager manager;
    private Weapon weapon;
    internal Weapon OwnWeapon => weapon;
    private Look look;
    private Pause pauseMenu;
    private Camera viewmodelCam;
    private bool wasCursorLocked;

    private PlayerCap[] caps = new PlayerCap[0];
    // The hat the caps are (see Hats)
    private int wornHat = -1;
    private int wornFace = -1;
    private DroneBody[] drones = new DroneBody[0];
    private DroneHands hands;
    // The hand orbs, for the grab animation (Weapon.Snatch)
    internal DroneHands Hands => hands;
    private GunSatellites satellites;
    private HoverVisuals hoverVisuals;
    private float stanceProgress, slidePoseProgress;
    internal float RenderedSlideAmount => Mathf.SmoothStep(0f, 1f, slidePoseProgress);
    private Quaternion standingRotation;
    private Vector3 standingPosition, standingScale, standingHeadPosition, standingHeadScale;
    private string shownName;

    private Vector3 origin;

    [Header("Spawn protection")]
    // Seconds a freshly spawned player can't be damaged. Firing ends it early.
    public float spawnProtectionTime = 3f;
    // How see-through other players look while protected (0 invisible, 1 solid)
    [Range(0f, 1f)] public float protectionAlpha = 0.35f;

    // While protected: each body part drawn see-through, with what to put back afterwards
    private class GhostedRenderer
    {
        public Material[] materials;
        public UnityEngine.Rendering.ShadowCastingMode shadows;
    }
    private Dictionary<Renderer, GhostedRenderer> ghosted;
    private GameObject ghostedGun;
    private MaterialPropertyBlock ghostBlock;
    private static Material ghostMaterial;
    private Transform protectionOutline;

    [Header("Health regeneration")]
    // Seconds without taking damage before health starts coming back
    public float regenDelay = 5f;
    public float regenPerSecond = 150f;

    [Header("Team colours")]
    // How strongly other players' bodies are tinted with their team colour in team mode
    [Range(0f, 1f)] public float teamTintStrength = 0.6f;
    private int teamVisualsVersion = -1;
    private int ownHandsVersion = -1;

    [Header("Viewmodel")]
    // Field of view the player's own gun is drawn with. It stays the same when the
    // field of view setting changes or the player aims, so the gun never stretches.
    public float viewmodelFov = 70f;

    // The player this client controls, or null while dead
    public static Player Local { get; private set; }
    // The middle of the head, this far above the player's position (the prefab's proportions)
    public const float HeadHeight = 0.55f;

    // Every body in the match (people and bots), alive or not yet despawned
    public static readonly List<Player> All = new List<Player>();

    // Thinks for this body if it's a bot (host only)
    private BotBrain brain;

    #endregion

    #region Networked state

    [Networked] public int Health { get; set; }
    [Networked] private NetworkBool Crouched { get; set; }
    [Networked] private NetworkBool Sliding { get; set; }
    [Networked] private TickTimer SlideTimer { get; set; }
    [Networked] private Vector3 SlideDirection { get; set; }
    [Networked] private Vector3 Velocity { get; set; }
    [Networked] private NetworkBool Grounded { get; set; }
    [Networked] private NetworkBool LaunchPadLatched { get; set; }
    // The last tick the body stood on something, and the last tick jump was pressed (0 = none, or used
    // up by a jump): coyote time and the jump buffer
    [Networked] private int LastGroundedTick { get; set; }
    [Networked] private int JumpPressTick { get; set; }
    // Where this player looks up or down, in degrees (positive = up). Other players see the gun tilt with it.
    [Networked] public float Pitch { get; set; }
    [Networked] private TickTimer ProtectionTimer { get; set; }
    [Networked] private TickTimer RegenDelayTimer { get; set; }
    [Networked] private float RegenBuffer { get; set; }
    [Networked] private NetworkButtons PreviousButtons { get; set; }
    [Networked] private NetworkBool Dead { get; set; }
    [Networked] private NetworkBool Downed { get; set; }
    // Outbreak's Emergency Repair has saved this drone this wave (reset with the squad's recovery)
    [Networked] private NetworkBool RepairUsed { get; set; }
    [Networked] private TickTimer DownedTimer { get; set; }
    [Networked] private float ReviveProgress { get; set; }
    [Networked] private int ReviveTargetActor { get; set; }
    // The tick this body was killed in. It's removed (and the kill counted) on the next tick, so a
    // player killed in the same tick as they fire still gets their shot: trades both count, whichever
    // player the host happens to simulate first.
    [Networked] private int DeathTick { get; set; }
    // Set when this body is a bot: the bot's own id, standing in for the player that would control
    // it. Bots have no input authority (nobody's game sends their input); the host runs them.
    [Networked] public PlayerRef BotId { get; set; }

    #endregion

    #region Public state

    public bool IsLocal => Object != null && Object.IsValid && HasInputAuthority;
    public bool IsBot => Object != null && Object.IsValid && BotId.IsRealPlayer;
    // Who this body belongs to on the scoreboard: the player controlling it, or the bot's id
    public PlayerRef Owner => Object != null && Object.IsValid ? (BotId.IsRealPlayer ? BotId : Object.InputAuthority) : PlayerRef.None;
    // Owner's PlayerRef.PlayerId
    public int ActorId => Object != null && Object.IsValid ? Owner.PlayerId : -1;
    public int currentHealth => Object != null && Object.IsValid ? Health : MaxHealthNow;
    public bool IsCrouched => Object != null && Object.IsValid && Crouched;
    public bool IsSliding => Object != null && Object.IsValid && Sliding;
    public bool IsProtected => Object != null && Object.IsValid && ProtectionTimer.IsRunning;
    public bool IsDead => Object != null && Object.IsValid && Dead;
    public bool IsDowned => Object != null && Object.IsValid && Downed;
    public float DownedTimeLeft => IsDowned && Runner != null ? Mathf.Max(0f, (DownedTimer.RemainingTime(Runner) ?? 0f) - (manager != null ? manager.CoopMigrationGraceLeft : 0f)) : 0f;
    // Killed during the tick being simulated: its gun still fires this tick (a trade), nothing after
    public bool DiedThisTick => IsDead && Runner != null && DeathTick == Runner.Tick.Raw;

    // Updated every tick, used by Weapon for accuracy
    public bool IsGrounded => Object == null || !Object.IsValid || Grounded;
    // Horizontal speed compared to normal walking speed (0 = standing still, 1 = walking or faster)
    public float MoveSpeedRatio
    {
        get
        {
            if (Object == null || !Object.IsValid) return 0f;
            Vector3 horizontal = Velocity;
            horizontal.y = 0f;
            float walkSpeed = speed * LegacyStep;
            return walkSpeed > 0f ? Mathf.Clamp01(horizontal.magnitude / walkSpeed) : 0f;
        }
    }

    // Horizontal speed in m/s, from the simulated velocity (steadier than measuring how far the
    // body moved since the last frame, which jumps around with frame and network timing)
    public float HorizontalSpeed
    {
        get
        {
            if (Object == null || !Object.IsValid) return 0f;
            Vector3 v = Velocity;
            v.y = 0f;
            return v.magnitude;
        }
    }

    // Where shots come from: the camera position this tick, following crouching and sliding
    public Vector3 EyePosition
    {
        get
        {
            float drop = 0f;
            if (Sliding) drop = slideAmount;
            else if (Crouched) drop = crouchAmount;
            // Downed: shots come from the sunk view (Outbreak's downed pistol)
            if (IsDowned) drop = DownedCameraDrop;
            Vector3 local = origin + Vector3.down * drop;
            return cameraParent.transform.TransformPoint(local);
        }
    }

    internal readonly KillReplayClip.History ReplayHistory = new KillReplayClip.History();
    internal int ReplayGunForm => weapon != null ? weapon.EquippedIndex : -1;
    internal KillReplayClip.Pose ReplayPose => new KillReplayClip.Pose
    {
        Eye = EyePosition,
        Position = transform.position,
        Pitch = Pitch,
        GunForm = ReplayGunForm,
        Animation = weapon == null ? 0 : KillReplayClip.PackAnimation(weapon.EnergyFraction, weapon.ReloadProgress,
            weapon.MorphProgress, weapon.PreviousForm),
        Sliding = Sliding,
        Yaw = transform.eulerAngles.y,
        Crouched = Crouched || Sliding
    };

    internal KillReplayClip.Pose ReplayPoseAtHit(LagCompensatedHit hit)
    {
        Hitbox box = hit.Hitbox;
        Quaternion rewind = hit.HitboxColliderRotation * Quaternion.Inverse(box.transform.rotation);
        KillReplayClip.Pose pose = ReplayPose;
        pose.Position = hit.HitboxColliderPosition + rewind * (transform.position - box.Position);
        pose.Yaw = (rewind * transform.rotation).eulerAngles.y;
        pose.Crouched = System.Array.IndexOf(crouchingHitboxes, box) >= 0;
        return pose;
    }

    // Normal walking and sprinting speed in m/s, before the gun's own multiplier
    public float WalkSpeed => speed * LegacyStep;
    public float SprintSpeed => speed * sprintModifier * LegacyStep;

    // How fast the body is moving (a thrown grenade carries some of it)
    public Vector3 CurrentVelocity => Object != null && Object.IsValid ? Velocity : Vector3.zero;

    // The body's capsule in world space (its character controller), for plasma grenades sticking to it
    public void BodyCapsule(out Vector3 bottom, out Vector3 top, out float radius)
    {
        if (controller == null)
        {
            radius = 0.5f;
            bottom = transform.position + Vector3.up * (bodyBottom + radius);
            top = transform.position + Vector3.up * (bodyBottom + standingHeight - radius);
            return;
        }
        radius = controller.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z);
        float half = Mathf.Max(0f, controller.height * 0.5f * transform.lossyScale.y - radius);
        Vector3 center = transform.TransformPoint(controller.center);
        bottom = center - transform.up * half;
        top = center + transform.up * half;
    }

    #endregion

    #region Fusion Callbacks

    private void Awake()
    {
        controller = GetComponent<CharacterController>();
        hitboxRoot = GetComponent<HitboxRoot>();
        weapon = GetComponent<Weapon>();
        look = GetComponent<Look>();
        origin = normalCam.transform.localPosition;
        weaponParentorigin = weaponParent.localPosition;
        weaponParentCurrentPosition = weaponParentorigin;
        LetPlayersPassThrough();

        standingHitboxes = HitboxesUnder(standingCollider, standingColliderHead);
        crouchingHitboxes = HitboxesUnder(crouchingCollider, crouchingColliderHead);

        // The hitboxes sit under the body parts in the prefab, but the crouching parts start switched
        // off, and a switched-off hitbox is never initialised. Move them to the player itself (same
        // place in the world) so they're always active; the host turns each set on or off instead.
        foreach (Hitbox h in standingHitboxes) h.transform.SetParent(transform, true);
        foreach (Hitbox h in crouchingHitboxes) h.transform.SetParent(transform, true);
        // Moving them changes their order, so the root has to list them again
        if (hitboxRoot != null) hitboxRoot.InitHitboxes();
    }

    public override void Spawned()
    {
        manager = Manager.Instance != null ? Manager.Instance : FindAnyObjectByType<Manager>();
        if (GetComponent<PlayerSounds>() == null) gameObject.AddComponent<PlayerSounds>();
        if (!All.Contains(this)) All.Add(this);
        UITheme.SetWorldFont(playerUsername);

        if (HasStateAuthority)
        {
            Health = MaxHealthNow;
            RepairUsed = false;
            Downed = false;
            DownedTimer = TickTimer.None;
            ReviveProgress = 0f;
            ReviveTargetActor = -1;
            float deployment = manager != null && manager.Deploying ? Manager.DeploymentSeconds : 0f;
            ProtectionTimer = spawnProtectionTime > 0f ? TickTimer.CreateFromSeconds(Runner, spawnProtectionTime + deployment) : TickTimer.None;
            // Bots aren't Fusion players, so they have no player object
            if (!IsBot) Runner.SetPlayerObject(Object.InputAuthority, Object);
            SetHitboxes(false);

            if (IsBot && manager != null && manager.InRange) ProtectionTimer = TickTimer.None;
            else if (IsBot)
            {
                brain = GetComponent<BotBrain>();
                if (brain == null) brain = gameObject.AddComponent<BotBrain>();
                brain.Initialize(this);
            }
            if (manager != null) manager.ApplyPendingCoopPlayerState(Owner, this);
        }

        // The HUD is hidden while the local player has no body, and GameObject.Find can't see hidden objects
        if (HasInputAuthority && manager != null && manager.Hud != null) manager.Hud.SetActive(true);

        SetControllerShape(false);
        SetUpRenderReaders();

        cameraParent.SetActive(IsLocal);

        if (!IsLocal)
        {
            gameObject.layer = Layers.RemotePlayer;
            standingCollider.layer = Layers.RemotePlayer;
            standingColliderHead.layer = Layers.RemotePlayer;
            crouchingCollider.layer = Layers.RemotePlayer;
            crouchingColliderHead.layer = Layers.RemotePlayer;
        }
        else
        {
            Local = this;
            if (manager != null) manager.LocalReplayBodySpawned((int)Object.Id.Raw);
            look.Initialize(transform.eulerAngles.y);
            // The first time ever: what the controls are (bots never get here: they aren't local players)
            if (!IsBot) ControlsHint.ShowOnce();

            int playerLayer = Layers.LocalPlayer;
            normalCam.cullingMask &= ~(1 << playerLayer);
            CreateViewmodelCamera();

            uiHealthBar = GameObject.Find(HudPaths.HealthBar).transform;
            uiAmmo = GameObject.Find(HudPaths.AmmoText).GetComponent<Text>();
            uiUsername = GameObject.Find(HudPaths.UsernameText).GetComponent<Text>();
            HudFeedback.NewLife();
            RefreshHealthBar();

            uiUsername.text = Manager.UsernameWithLevel(Launcher.myProfile);
        }

        baseFOV = GameSettings.Fov;
        standingRotation = standingCollider.transform.localRotation;
        standingPosition = standingCollider.transform.localPosition;
        standingScale = standingCollider.transform.localScale;
        standingHeadPosition = standingColliderHead.transform.localPosition;
        standingHeadScale = standingColliderHead.transform.localScale;

        // The player's colour (their team's in Team Deathmatch), for the body, hands, gun pieces and hat
        Color capColor = PlayerCap.ColorFor(ActorId);
        // The body is a little round drone (standing and crouching), on the same layers as the capsule and head
        bool teamMode = manager != null && manager.IsTeamMode;
        drones = new DroneBody[]
        {
            DroneBody.Dress(standingCollider != null ? standingCollider.transform : null, standingColliderHead != null ? standingColliderHead.transform : null, capColor, teamMode, false, WornFace()),
            DroneBody.Dress(crouchingCollider != null ? crouchingCollider.transform : null, crouchingColliderHead != null ? crouchingColliderHead.transform : null, capColor, teamMode, false, WornFace()),
        };
        // You don't see your own body, so its damage sparks would only show in front of your eyes
        foreach (DroneBody drone in drones) if (drone != null) drone.showSparks = !IsLocal;
        // Its cap was grabbed while it was down: it comes back crestfallen
        if (manager != null && manager.TakeCapLost(ActorId)) LoseCap();
        // Floating hand-orbs that hold the gun
        if (hands == null) hands = DroneHands.Attach(this, capColor);
        // Pieces floating round the gun, arranged for its form
        if (satellites == null) satellites = GunSatellites.Attach(this, capColor);
        if (HasStateAuthority && (manager == null || !manager.IsCoop)) ReplayHistory.Record(Runner.Tick.Raw, ReplayPose);
        // A hat, after the layers above are set so it's drawn like the head
        PutOnHat(WornHat());
        ApplyCrouchVisuals(true);

        // The players float: the body hovers and leans, with a glow underneath. On the body's layer, so
        // the glow is hidden from your own camera like the rest of your body.
        hoverVisuals = GetComponent<HoverVisuals>();
        if (hoverVisuals == null)
        {
            Transform design = standingCollider != null ? standingCollider.transform.parent : null;
            hoverVisuals = HoverVisuals.Attach(this, design, bodyBottom, standingCollider != null ? standingCollider.layer : gameObject.layer);
        }

        // Warping in (a respawn, or everyone at the start of the match); not the bodies already there
        // when this machine joins
        warpColor = capColor;
        spawnedAt = Time.time;
        if (IsProtected && Time.timeSinceLevelLoad > 2f) WarpFlash.Spawn(transform.position + Vector3.up * bodyBottom, warpColor, true);
    }

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        // Gone without dying (left the match, a bot making way, the start-of-match respawn), while the
        // match goes on: warping out. Not when the session closes (no state) or the match is over.
        if (hasState && !Dead && manager != null && !manager.Ending && !manager.MatchOver)
            WarpFlash.Spawn(transform.position + Vector3.up * bodyBottom, warpColor, false);
        if (Local == this)
        {
            Local = null;
            // Died: linger on the body a moment before the map view (not when the match is over,
            // which removes everyone's body)
            if (manager != null && !manager.IsCoop && !manager.Deploying && !manager.Ending && !manager.MatchOver) DeathCam.Begin(normalCam);
        }
        All.Remove(this);
    }

    // This tick's input: from the controlling player's game, or for a bot from its brain on the host
    public bool ReadInput(out PlayerInputData input)
    {
        if (BotId.IsRealPlayer)
        {
            if (manager != null && manager.InRange)
            {
                input = manager.RangeTargetInput(transform.position);
                return true;
            }
            if (brain != null && HasStateAuthority)
            {
                input = brain.InputForTick(Runner.Tick, Runner.DeltaTime);
                return true;
            }
            input = default;
            return false;
        }
        if (!GetInput(out input)) return false;
        // A player's input is checked before anything simulates it (InputRules): the host's copy of the
        // body and every shot use these numbers
        InputRules.Sanitize(ref input.Move, ref input.Yaw, ref input.Pitch, look != null ? look.maxAngle : 90f);
        if (HasStateAuthority)
        {
            // Playing, not away from the keyboard (Manager.Idle.cs): compared with this body's last
            // input, so a new body's first input isn't taken for a turn of the view
            if (manager != null && lastInputTick >= 0 && IdleRules.IsActivity(input.Move.x, input.Move.y,
                    Mathf.DeltaAngle(lastInput.Yaw, input.Yaw), input.Pitch - lastInput.Pitch, AnyPlayerButton(input.Buttons)))
                manager.MarkActive(Owner);
            lastInput = input;
            lastInputTick = Runner.Tick.Raw;
        }
        return true;
    }

    // Any button the player pressed themselves (not StartingForm, which their game sets on its own)
    private static readonly InputButton[] PlayerButtons =
    {
        InputButton.Jump, InputButton.Sprint, InputButton.Crouch, InputButton.Slide, InputButton.Fire,
        InputButton.Aim, InputButton.Reload, InputButton.Grenade, InputButton.Snatch,
    };

    private static bool AnyPlayerButton(NetworkButtons buttons)
    {
        foreach (InputButton b in PlayerButtons) if (buttons.IsSet(b)) return true;
        return false;
    }

    // Host only: a player's last input and the tick it was for, to bridge a tick whose input is missing
    private PlayerInputData lastInput;
    private int lastInputTick = -1;
    // How many ticks in a row a missing input is bridged (100 ms), before the body brakes to a stop
    private const int MissingInputTicks = 4;

    // The input to move with this tick. Like ReadInput, but when the host has no input from a player
    // for this tick (a late or lost packet), it carries on with their last one for a few ticks: their
    // own game kept moving them, so stopping here would snap them back when the correction arrives.
    // Only continuous things carry on (movement, where they look, sprint, aim, the grab held to revive
    // a teammate), never presses (jump, crouch, slide) or firing; Weapon reads the plain ReadInput, so a
    // missing tick never fires or grabs.
    private bool ReadMovementInput(out PlayerInputData input, out bool bridged)
    {
        bridged = false;
        if (ReadInput(out input)) return true;
        if (!HasStateAuthority || BotId.IsRealPlayer || lastInputTick < 0) return false;
        if (Runner.Tick.Raw - lastInputTick > MissingInputTicks) return false;

        input = lastInput;
        NetworkButtons held = default;
        held.Set(InputButton.Sprint, lastInput.Buttons.IsSet(InputButton.Sprint));
        held.Set(InputButton.Aim, lastInput.Buttons.IsSet(InputButton.Aim));
        held.Set(InputButton.Snatch, lastInput.Buttons.IsSet(InputButton.Snatch));
        input.Buttons = held;
        bridged = true;
        return true;
    }

    public override void FixedUpdateNetwork()
    {
        if (Dead)
        {
            // Killed last tick: now the body goes and the kill counts (see TakeDamage)
            if (HasStateAuthority && Runner.Tick.Raw > DeathTick) FinishDeath();
            return;
        }

        bool hasInput = ReadMovementInput(out PlayerInputData input, out bool bridged);
        if (!hasInput)
        {
            // No input arrived for this tick: keep facing the same way and stand still
            input = default;
            input.Yaw = transform.eulerAngles.y;
            input.Pitch = Pitch;
        }

        NetworkButtons pressed = hasInput ? input.Buttons.GetPressed(PreviousButtons) : default;
        // A bridged tick has no presses, and leaves the buttons to compare the next real input with alone
        if (hasInput && !bridged) PreviousButtons = input.Buttons;

        // Stand still during deployment and after the match. Gravity and looking still apply.
        if (manager != null && (manager.Deploying || manager.Ending))
        {
            input.Move = Vector2.zero;
            input.Buttons = default;
            pressed = default;
        }

        transform.rotation = Quaternion.Euler(0f, input.Yaw, 0f);
        Pitch = input.Pitch;

        if (Downed)
        {
            if (HasStateAuthority) ReviveTargetActor = -1;
            if (Runner.IsResimulation) SetControllerShape(Crouched);
            SyncPhysicsBeforeFirstTick();
            SimulateDowned(input.Buttons.IsSet(InputButton.Snatch));
            return;
        }

        // When this machine re-runs ticks to correct a prediction, the crouch state is rolled back
        // too; the capsule has to match it
        if (Runner.IsResimulation) SetControllerShape(Crouched);

        SyncPhysicsBeforeFirstTick();
        Move(input, pressed);

        if (HasStateAuthority)
        {
            if (manager != null && manager.CoopCombatActive)
                UpdateReviveTarget(input.Buttons.IsSet(InputButton.Snatch));
            else ReviveTargetActor = -1;
            if (ProtectionTimer.Expired(Runner)) ProtectionTimer = TickTimer.None;
            if (manager == null || !manager.CoopMigrationPaused) RegenerateHealth();
            if (Runner.IsForward && manager != null && !manager.IsCoop && !manager.InRange && !manager.Ending)
                ReplayHistory.Record(Runner.Tick.Raw, ReplayPose);
            CheckFellOut();
        }
    }

    // How far the local player's view sinks while downed
    private const float DownedCameraDrop = 0.55f;
    private const float ReviveRange = 3f;
    private const float ReviveDuration = 3f;
    private const float ReviveDrain = 0.6f;
    private const float BleedOutDuration = 20f;
    // The Reboot station lengthens it
    private float BleedOutSecondsNow => BleedOutDuration * StationRules.BleedOutScale(Mods);

    internal bool HasDownedAllyInRange()
    {
        return FindDownedAllyInRange() != null;
    }

    // Holding Snatch over a downed teammate during a wave (predicted from the input and synced state):
    // slowed, no sprinting (Move), and the gun stays down (Weapon)
    internal bool IsReviving(PlayerInputData input) =>
        manager != null && manager.CoopCombatActive && !IsDowned && input.Buttons.IsSet(InputButton.Snatch) && FindDownedAllyInRange() != null;

    // How far a revive of this downed drone has got (0 to 1), for the reviver's HUD prompt
    public float ReviveFraction => IsDowned ? Mathf.Clamp01(ReviveProgress) : 0f;

    // The teammate holding Snatch over this downed drone, or null (from the reviver's networked target)
    public Player Reviver
    {
        get
        {
            if (!IsDowned) return null;
            foreach (Player player in All)
            {
                if (player != null && player != this && player.Object != null && player.Object.IsValid && !player.IsDead
                    && !player.IsDowned && player.ReviveTargetActor == ActorId) return player;
            }
            return null;
        }
    }

    // The nearest downed teammate within reach of a revive, or null
    internal Player FindDownedAllyInRange()
    {
        if (manager == null || !manager.IsCoop) return null;
        Player nearest = null;
        float nearestDistance = ReviveRange * ReviveRange;
        foreach (Player candidate in All)
        {
            if (candidate == null || candidate == this || !candidate.IsDowned || candidate.IsDead
                || candidate.Object == null || !candidate.Object.IsValid) continue;
            float distance = (candidate.transform.position - transform.position).sqrMagnitude;
            if (distance > nearestDistance || !CanReachRevive(candidate)) continue;
            nearest = candidate;
            nearestDistance = distance;
        }
        return nearest;
    }

    internal bool CanReachRevive(Player ally)
    {
        if (ally == null) return false;
        Vector3 offset = ally.transform.position - transform.position;
        return SquadCombatRules.ReviveReachable(offset.sqrMagnitude, offset.y, ReviveRange,
            !Physics.Linecast(transform.position, ally.transform.position, WorldMask, QueryTriggerInteraction.Ignore));
    }

    private void UpdateReviveTarget(bool holdingSnatch)
    {
        Player target = holdingSnatch ? FindDownedAllyInRange() : null;
        ReviveTargetActor = target != null ? target.ActorId : -1;
    }

    private void SimulateDowned(bool holdingSnatch)
    {
        float dt = Runner.DeltaTime;
        Vector3 velocity = Velocity;
        Vector2 horizontal = Vector2.MoveTowards(new Vector2(velocity.x, velocity.z), Vector2.zero, groundBraking * dt);
        velocity.x = horizontal.x;
        velocity.z = horizontal.y;
        if (OnGround()) velocity.y = -2f;
        else velocity.y += Physics.gravity.y * dt;
        controller.Move(velocity * dt);
        Velocity = velocity;
        Grounded = OnGround();

        if (!HasStateAuthority || !Runner.IsForward) return;

        if (manager != null && manager.CoopMigrationPaused) return;

        // The fastest reviver counts (Field Medic halves the time); solo, the one self-revive of the run
        float reviveSeconds = 0f;
        PlayerRef reviver = PlayerRef.None;
        foreach (Player player in All)
        {
            if (player == null || player.IsDead || player.IsDowned
                || player.Object == null || !player.Object.IsValid || player.ReviveTargetActor != ActorId) continue;
            if (player.CanReachRevive(this))
            {
                float seconds = CoopRules.ReviveSeconds(ReviveDuration, player.Upgrades) * StationRules.ReviveTimeScale(player.Mods);
                if (CoopRules.Level(player.Upgrades, CoopUpgrade.FieldMedic) > 0 && StationRules.Level(player.Mods, CoopMod.Reboot) > 0) seconds *= 0.95f;
                if (reviveSeconds > 0f && seconds >= reviveSeconds) continue;
                reviveSeconds = seconds;
                reviver = player.Owner;
            }
        }
        bool selfRevive = reviveSeconds <= 0f && holdingSnatch && manager != null && manager.CanSelfRevive;
        if (selfRevive) reviveSeconds = ReviveDuration;

        if (reviveSeconds > 0f)
        {
            ReviveProgress = Mathf.Min(1f, ReviveProgress + dt / reviveSeconds);
            if (ReviveProgress >= 1f)
            {
                if (selfRevive) manager.UseSoloRevive();
                ReviveFromTeammate(reviver);
                return;
            }
        }
        // Nobody reviving: the progress drains away quickly rather than at once, so a reviver's input
        // missing for a moment (a lost packet) doesn't throw away their whole hold
        else ReviveProgress = Mathf.Max(0f, ReviveProgress - dt / ReviveDrain);

        if (DownedTimer.Expired(Runner) || transform.position.y <= (manager != null ? manager.killHeight : float.MinValue))
            BleedOut();
        // Nobody left who could revive it (the last teammate went down or was eliminated): no point waiting.
        // Not while a new host is still gathering everyone after a migration.
        else if (manager != null && !manager.CoopMigrationPaused && !CanBeRevived())
            BleedOut();
    }

    // Host: whether this downed (or about to be) drone could still be revived: another survivor is up
    // (not downed, not eliminated), or it's a solo run with its self-revive unused
    private bool CanBeRevived()
    {
        if (manager == null) return false;
        if (manager.CanSelfRevive) return true;
        foreach (Player player in All)
        {
            if (player == null || player == this || player.Object == null || !player.Object.IsValid) continue;
            if (!player.IsDead && !player.IsDowned) return true;
        }
        return false;
    }

    private void ReviveFromTeammate(PlayerRef reviver)
    {
        Downed = false;
        DownedTimer = TickTimer.None;
        ReviveProgress = 0f;
        Health = Mathf.Max(1, Mathf.RoundToInt(MaxHealthNow * StationRules.RevivedHealthShare(Mods)));
        if (manager != null) manager.PlayerRevived(Owner, reviver);
    }

    private bool bleedingOut;

    private void BleedOut()
    {
        Downed = false;
        DownedTimer = TickTimer.None;
        ReviveProgress = 0f;
        Health = 1;
        bleedingOut = true;
        TakeDamage(1, Owner, "Bleed Out", false);
        bleedingOut = false;
    }

    internal bool CoopRepairUsed => RepairUsed;

    internal void RestoreHealthForMigration(int health, bool repairUsed)
    {
        if (!HasStateAuthority) return;
        Health = Mathf.Clamp(health, 1, MaxHealthNow);
        RepairUsed = repairUsed;
    }

    internal void RestoreDownedForMigration(float bleedOutLeft)
    {
        if (!HasStateAuthority) return;
        Downed = true;
        Health = 0;
        DownedTimer = TickTimer.CreateFromSeconds(Runner, Mathf.Max(0.1f, bleedOutLeft) + (manager != null ? manager.CoopMigrationGraceLeft : 0f));
        ReviveProgress = 0f;
        ReviveTargetActor = -1;
        Velocity = Vector3.zero;
    }

    #endregion

    #region Movement

    private void Move(PlayerInputData input, NetworkButtons pressed)
    {
        float dt = Runner.DeltaTime;
        int tick = Runner.Tick.Raw;

        float hmove = input.Move.x;
        float vmove = input.Move.y;

        bool sprint = input.Buttons.IsSet(InputButton.Sprint);
        bool crouch = pressed.IsSet(InputButton.Crouch);
        bool slide = pressed.IsSet(InputButton.Slide);

        //States
        bool isgrounded = OnGround();
        if (isgrounded) LastGroundedTick = tick;
        // A jump pressed a moment before landing still happens (the buffer), and one pressed a moment
        // after running off an edge too (coyote time)
        if (pressed.IsSet(InputButton.Jump)) JumpPressTick = tick;
        bool jumpWanted = MovementRules.WithinTicks(tick, JumpPressTick, SecondsToTicks(jumpBufferTime));
        bool canJump = isgrounded || MovementRules.WithinTicks(tick, LastGroundedTick, SecondsToTicks(coyoteTime));
        bool isJumping = jumpWanted && canJump;
        bool reviving = IsReviving(input);
        bool isSprinting = sprint && vmove > 0 && !isJumping && isgrounded && !reviving;
        bool isCrouching = crouch && !isJumping && !isSprinting && isgrounded && !Sliding;

        Vector3 velocity = Velocity;
        // Heavier guns, and aiming, slow you down
        long upgrades = Upgrades;
        int mods = Mods;
        float gunMultiplier = weapon.MoveSpeedMultiplier() * CoopRules.SpeedScale(upgrades) * StationRules.SpeedScale(mods)
            * (reviving ? CoopRules.ReviverSpeedScale : 1f);

        //Crouching (standing up only where there's room)
        if (isCrouching)
        {
            if (Crouched) TryStand();
            else SetCrouch(true);
        }

        //Jumping
        if (isJumping)
        {
            TryStand();
            velocity.y = jumpForce * LegacyStep;
            // Used up: no second jump from the same press or the same ground
            JumpPressTick = 0;
            LastGroundedTick = 0;
        }

        // Where the input points, flat, and how hard it pushes (0 to 1: a stick pushed halfway moves at half speed)
        Vector3 direction = new Vector3(hmove, 0, vmove);
        float push = Mathf.Clamp01(direction.magnitude);
        direction.Normalize();
        direction = transform.TransformDirection(direction);

        //Sliding: ends when its time is up, on leaving the ground or jumping, or when it has slowed to a
        //crouch (a wall stops it). Then SlideTimer runs the cooldown before the next one.
        float crouchSpeed = speed * crouchModifier * LegacyStep * gunMultiplier;
        if (Sliding)
        {
            float slideSpeedNow = new Vector2(velocity.x, velocity.z).magnitude;
            if (SlideTimer.Expired(Runner) || !isgrounded || isJumping || slideSpeedNow <= crouchSpeed + 0.01f)
            {
                Sliding = false;
                SlideTimer = slideCooldown > 0f ? TickTimer.CreateFromSeconds(Runner, slideCooldown) : TickTimer.None;
                TryStand();
            }
        }

        bool isSliding = isSprinting && slide && !Sliding && SlideTimer.ExpiredOrNotRunning(Runner);
        float adjustedSpeed = speed;
        if (!Sliding && !isSliding)
        {
            if (isSprinting && Crouched) TryStand();
            // Sprinting needs room to stand up; under a desk it stays a crouch
            if (isSprinting && !Crouched) adjustedSpeed *= sprintModifier;
            else if (Crouched) adjustedSpeed *= crouchModifier;
            adjustedSpeed *= gunMultiplier;
        }

        Vector2 horizontal = new Vector2(velocity.x, velocity.z);
        Vector2 wish = new Vector2(direction.x, direction.z);
        if (isSliding)
        {
            Sliding = true;
            // Carry the sprint's actual travel direction into the slide, even during a turn.
            Vector2 entryDirection = horizontal.magnitude > crouchSpeed ? horizontal.normalized : wish;
            SlideDirection = new Vector3(entryDirection.x, 0f, entryDirection.y);
            SlideTimer = TickTimer.CreateFromSeconds(Runner, lengthOfSlide * CoopRules.SlideLengthScale(upgrades) * StationRules.SlideLengthScale(mods));
            if (!Crouched) SetCrouch(true);
            // A burst: at least the slide's own speed (with this gun), or faster if already going faster
            float slideStart = speed * slideModifier * LegacyStep * gunMultiplier * CoopRules.SlideSpeedScale(upgrades) * StationRules.SlideSpeedScale(mods);
            horizontal = entryDirection * Mathf.Max(horizontal.magnitude, slideStart);
        }

        if (Sliding)
        {
            // Slows down, and turns a little towards where the input points
            Vector2 slideDirection = new Vector2(SlideDirection.x, SlideDirection.z);
            horizontal = MovementRules.SlideStep(slideDirection, horizontal.magnitude, wish, slideSteering, slideFriction, crouchSpeed, dt);
            if (horizontal.sqrMagnitude > 0.0001f) SlideDirection = new Vector3(horizontal.x, 0f, horizontal.y).normalized;
        }
        else
        {
            float wishSpeed = adjustedSpeed * LegacyStep * push;
            MovementRules.Tuning tuning = MoveTuning(gunMultiplier);
            bool pvpMomentum = manager != null && !manager.IsCoop && !manager.InRange;
            if (MovementRules.UseGroundStep(isgrounded, isJumping, pvpMomentum))
            {
                // Above walking speed (sprinting) the thrust is gentler
                float normalSpeed = speed * LegacyStep * gunMultiplier * push;
                horizontal = MovementRules.GroundStep(horizontal, wish, wishSpeed, normalSpeed, tuning, dt);
            }
            else
            {
                horizontal = MovementRules.AirStep(horizontal, wish, wishSpeed, tuning, dt);
            }
        }
        velocity.x = horizontal.x;
        velocity.z = horizontal.y;

        // Gravity, with a small push down while standing so the controller stays on slopes and steps
        if (isgrounded && velocity.y < 0f) velocity.y = -2f;
        else velocity.y += Physics.gravity.y * dt;

        Vector3 before = transform.position;
        controller.Move(velocity * dt + StepApart());
        CollisionFlags flags = controller.collisionFlags;
        Vector3 moved = transform.position - before;

        // Was on the ground and still heading down (stairs, a ramp, a small step): stay on it instead
        // of flying off for a tick or two, which dropped sprint and doubled the gun's spread
        if (isgrounded && !isJumping && velocity.y <= 0f && !controller.isGrounded) SnapToGround();

        if (controller.isGrounded && velocity.y < 0f) velocity.y = -2f;
        // Where the body ended up this tick, so the gun's spread and the HUD follow this tick's landing
        // or take-off rather than the last one
        Grounded = OnGround();
        // Hitting a ceiling stops the jump
        if ((flags & CollisionFlags.Above) != 0 && velocity.y > 0f) velocity.y = 0f;
        // Pushing into a wall doesn't store speed: only what the body actually managed counts
        if ((flags & CollisionFlags.Sides) != 0)
        {
            horizontal = MovementRules.LimitToActual(horizontal, new Vector2(moved.x, moved.z), dt);
            velocity.x = horizontal.x;
            velocity.z = horizontal.y;
        }

        OutbreakLaunchPad launchPad = FindLaunchPad();
        if (launchPad == null)
        {
            LaunchPadLatched = false;
        }
        else if (controller.isGrounded && !LaunchPadLatched)
        {
            velocity = launchPad.LaunchVelocity;
            Sliding = false;
            LastGroundedTick = 0;
            Grounded = false;
            LaunchPadLatched = true;
        }

        Velocity = velocity;
    }

    private OutbreakLaunchPad FindLaunchPad()
    {
        if (OutbreakLaunchPad.Count == 0 || (manager != null && !manager.LaunchPadsPowered)) return null;
        Vector3 feet = transform.position + Vector3.up * bodyBottom;
        int count = Physics.OverlapSphereNonAlloc(feet + Vector3.up * 0.3f, 0.8f, launchPadOverlaps,
            WorldMask, QueryTriggerInteraction.Collide);
        for (int i = 0; i < count; i++)
        {
            OutbreakLaunchPad launchPad = launchPadOverlaps[i].GetComponent<OutbreakLaunchPad>();
            if (launchPad != null) return launchPad;
        }
        return null;
    }

    // Standing on something: the controller touched ground on its last move, or there's ground just
    // below the feet (any scenery, not only the Ground layer, so every floor counts the same)
    private bool OnGround()
    {
        return controller.isGrounded || Physics.Raycast(groundDetector.position, Vector3.down, 0.15f, ground | WorldMask, QueryTriggerInteraction.Ignore);
    }

    // The tick batch the physics scene was last brought up to date in
    private static int syncedFrame = -1, syncedTick = -1;

    // Fusion's NetworkTransform puts the body back where the simulation had it before each batch of
    // ticks (after drawing it at an in-between position, or to re-run ticks from a correction), but
    // with Physics.autoSyncTransforms off the CharacterController doesn't see that and would move from
    // its stale position. Fusion's own NetworkCharacterController handles this the same way, by
    // telling physics before the first tick. Once per batch for all bodies; nearly free after the first.
    private void SyncPhysicsBeforeFirstTick()
    {
        if (!Runner.IsFirstTick) return;
        if (syncedFrame == Time.frameCount && syncedTick == Runner.Tick.Raw) return;
        syncedFrame = Time.frameCount;
        syncedTick = Runner.Tick.Raw;
        Physics.SyncTransforms();
    }

    // This body's movement tuning, from the Inspector fields
    private MovementRules.Tuning MoveTuning(float gunMultiplier)
    {
        return new MovementRules.Tuning
        {
            accel = groundAcceleration,
            brake = groundBraking,
            overspeedBrake = slowDownRate,
            sprintAccel = sprintAcceleration,
            airAccel = airAcceleration,
            airDrag = airDrag,
            // Sprinting speed with this gun: a sprint jump keeps its speed, a slide jump bleeds the extra off
            airSoftCap = speed * sprintModifier * LegacyStep * gunMultiplier,
        };
    }

    // What the body can stand on: everything but players, guns and hitboxes. Also used by HoverVisuals
    // and PlayerSounds, so the look and sound of landing match the simulation.
    public static readonly int WorldMask = Physics.DefaultRaycastLayers & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Ragdoll));

    // Moves the body down onto the ground if there is ground within groundSnapDistance below it.
    // Same scenery and maths on every machine, so the predicted and the host's body agree.
    private void SnapToGround()
    {
        if (groundSnapDistance <= 0f) return;
        // The bottom sphere of the capsule, a little narrower so it doesn't start inside a wall
        float radius = controller.radius * 0.9f;
        Vector3 center = transform.TransformPoint(controller.center);
        Vector3 bottom = center + Vector3.down * Mathf.Max(0f, controller.height * 0.5f - controller.radius);
        float reach = groundSnapDistance + controller.skinWidth;
        if (!Physics.SphereCast(bottom, radius, Vector3.down, out RaycastHit hit, reach, WorldMask, QueryTriggerInteraction.Ignore)) return;
        // The controller stops when it touches the ground, so moving the full distance is safe
        controller.Move(Vector3.down * (hit.distance + controller.skinWidth));
    }

    // Players fly through each other instead of blocking: no blocking doorways, and no disagreement
    // between a client (which sees the others slightly in the past) and the host about who bumped whom.
    // They still don't stay inside each other: see StepApart. Shots still hit, as they use hitboxes.
    // Only player bodies (and infected, on RemotePlayer) are on these layers.
    private static void LetPlayersPassThrough()
    {
        Physics.IgnoreLayerCollision(Layers.LocalPlayer, Layers.LocalPlayer, true);
        Physics.IgnoreLayerCollision(Layers.LocalPlayer, Layers.RemotePlayer, true);
        Physics.IgnoreLayerCollision(Layers.RemotePlayer, Layers.RemotePlayer, true);
        // Dead bodies are local to each machine (DeadPlayer), so they don't block anyone either
        Physics.IgnoreLayerCollision(Layers.Ragdoll, Layers.LocalPlayer, true);
        Physics.IgnoreLayerCollision(Layers.Ragdoll, Layers.RemotePlayer, true);
    }

    // Seconds as a whole number of ticks
    private int SecondsToTicks(float seconds) => Mathf.Max(0, Mathf.RoundToInt(seconds * Runner.TickRate));

    // This tick's step out of other live drones and infected it overlaps (MovementRules.StepApart): half
    // of each overlap, as the other steps out of the other half; all of it from an infected that holds
    // its ground (Patient Zero, energy nodes). Only from positions, never stored in Velocity, so it's the
    // same on a resimulated tick. A client sees the others slightly in the past, so its prediction can be
    // off by a little; overlaps are small, so the host's correction is too. Downed drones are left alone.
    private Vector3 StepApart()
    {
        BodyCapsule(out Vector3 bottom, out Vector3 top, out float radius);
        uint id = Object.Id.Raw;
        Vector2 push = Vector2.zero;
        foreach (Player other in All)
        {
            if (other == null || other == this || other.Object == null || !other.Object.IsValid || other.IsDead || other.IsDowned) continue;
            other.BodyCapsule(out Vector3 otherBottom, out Vector3 otherTop, out float otherRadius);
            push += MovementRules.StepApart(bottom, top, radius, otherBottom, otherTop, otherRadius, 0.5f, id < other.Object.Id.Raw);
        }
        foreach (InfectedDrone infected in InfectedDrone.All)
        {
            if (infected == null || infected.IsDead) continue;
            infected.BodyCapsule(out Vector3 otherBottom, out Vector3 otherTop, out float otherRadius);
            push += MovementRules.StepApart(bottom, top, radius, otherBottom, otherTop, otherRadius,
                infected.HoldsGround ? 1f : 0.5f, id < infected.Object.Id.Raw);
        }
        return new Vector3(push.x, 0f, push.y);
    }

    // Stands up if there's room above the crouched body; returns whether it's standing. The check is
    // against scenery only (the same on every machine), so predicting it is safe.
    private bool TryStand()
    {
        if (!Crouched) return true;
        if (!HasHeadroom()) return false;
        SetCrouch(false);
        return true;
    }

    // Room for the standing capsule's top part (the part the crouched one doesn't have)
    private bool HasHeadroom()
    {
        float radius = controller.radius;
        Vector3 low = transform.position + Vector3.up * (bodyBottom + crouchingHeight - radius);
        Vector3 high = transform.position + Vector3.up * (bodyBottom + standingHeight - radius);
        return !Physics.CheckCapsule(low, high, radius * 0.95f, WorldMask, QueryTriggerInteraction.Ignore);
    }

    void SetCrouch(bool state)
    {
        if (Crouched == state) return;
        Crouched = state;
        SetControllerShape(state);
        SetHitboxes(state);
    }

    // Only the standing or the crouching body can be hit. Hitbox state is networked, so the host sets it.
    private void SetHitboxes(bool crouched)
    {
        if (hitboxRoot == null || !HasStateAuthority) return;
        foreach (Hitbox h in standingHitboxes) hitboxRoot.SetHitboxActive(h, !crouched);
        foreach (Hitbox h in crouchingHitboxes) hitboxRoot.SetHitboxActive(h, crouched);
    }

    // The character controller's capsule shrinks while crouching, so crouching fits under low ceilings
    private void SetControllerShape(bool crouched)
    {
        float height = crouched ? crouchingHeight : standingHeight;
        controller.height = height;
        controller.center = new Vector3(0f, bodyBottom + height / 2f, 0f);
    }

    private static Hitbox[] HitboxesUnder(params GameObject[] parts)
    {
        List<Hitbox> found = new List<Hitbox>();
        foreach (GameObject part in parts)
        {
            if (part != null) found.AddRange(part.GetComponentsInChildren<Hitbox>(true));
        }
        return found.ToArray();
    }

    #endregion

    #region Presentation

    private void Update()
    {
        if (Object == null || !Object.IsValid) return;

        ApplyCrouchVisuals(false);
        RefreshNameTag();
        RefreshHat();
        RefreshFace();
        RefreshDamageVisuals();

        if (!IsLocal)
        {
            RefreshMultiplayerState();
            UpdateProtectionGhost();
            RefreshTeamVisuals();
            bool showEnemyRim = Local != null && manager != null && !Dead && !IsProtected
                && manager.AreEnemies(Local.ActorId, ActorId);
            foreach (DroneBody drone in drones) if (drone != null) drone.ShowEnemyRim(showEnemyRim);
            return;
        }

        RefreshOwnHandsColor();
        // While protected your own gun and hand-orbs are see-through too, so you can tell (after
        // the colour refresh above, which would otherwise make them solid again)
        UpdateProtectionGhost();

        float protectionLeft = ProtectionTimer.RemainingTime(Runner) ?? 0f;
        HudFeedback.SetProtection(protectionLeft);

        //Axis'
        Vector2 moveInput = GameInput.MoveValue;
        float hmove = moveInput.x;
        float vmove = moveInput.y;

        //Controls
        bool sprint = GameInput.SprintWanted;
        bool pause = GameInput.PausePressed;

        //States
        bool isgrounded = Grounded;
        bool isSprinting = sprint && vmove > 0 && isgrounded;

        //Pause
        if (pause)
        {
            if (pauseMenu == null) pauseMenu = FindAnyObjectByType<Pause>();
            if (pauseMenu != null) pauseMenu.TogglePause();
        }
        PauseWhenBrowserReleasesMouse();
        if (Pause.paused || (manager != null && manager.Deploying))
        {
            hmove = 0f;
            vmove = 0f;
            isSprinting = false;
        }

        // The gun sits lower while crouching, and lower still while sliding
        weaponParentCurrentPosition = weaponParentorigin;
        if (Sliding) weaponParentCurrentPosition += Vector3.down * slideAmount;
        else if (Crouched) weaponParentCurrentPosition += Vector3.down * crouchAmount;

        UpdateWeaponHover(hmove, vmove, isSprinting);

        UpdateCamera(isSprinting);

        //UI Refreshes
        RefreshDownedOverlay();
        RefreshHealthBar();
        weapon.RefreshAmmo(uiAmmo);
    }

    // The field of view being eased towards its target, before a shot's punch is added
    private float smoothedFov;

    // Field of view and camera height: wider at sprinting speed and while sliding, lower while crouching
    private void UpdateCamera(bool isSprinting)
    {
        // Picks up changes made in the settings menu
        baseFOV = GameSettings.Fov;
        float t = Time.deltaTime;

        // One target field of view per frame. (Easing towards the normal one and then towards the
        // aiming one every frame made the two fight: the zoom stopped partway, at a point that
        // depended on the frame rate.)
        float targetFov = baseFOV;
        float fovSpeed = 8f;
        Gun aimedGun = weapon.isAiming ? weapon.CurrentGun : null;
        if (weapon.isAiming && aimedGun != null && aimedGun.scopeFov > 0f)
        {
            // Scoped guns zoom to their own field of view
            targetFov = aimedGun.scopeFov;
            fovSpeed = 15f;
        }
        else if (weapon.isAiming) targetFov = baseFOV * AimFovMultiplier;
        else if (GameSettings.ScreenShake)
        {
            // A sense of speed, from how fast the body really moves (so it grows as sprinting spools up
            // and never flickers on a stair), and a little more while sliding. Off with CAMERA EFFECTS.
            if (Sliding) targetFov = baseFOV + SlideFovBoost;
            else targetFov = baseFOV + SprintFovBoost * Mathf.InverseLerp(WalkSpeed, SprintSpeed, HorizontalSpeed);
        }
        targetFov = Mathf.Min(targetFov, MaxCameraFov);
        // Eased on its own, so a shot's brief widening (Look.FovKick, on top) doesn't feed back into it.
        // The same at any frame rate (as it felt at 60 frames a second).
        if (smoothedFov <= 0f) smoothedFov = normalCam.fieldOfView;
        smoothedFov = Mathf.Lerp(smoothedFov, targetFov, LookRules.Ease(fovSpeed, t));
        normalCam.fieldOfView = smoothedFov + (look != null ? look.FovKick : 0f);

        // Shots start from the crouched height straight away (EyePosition), so the view follows quickly
        // rather than drifting down for half a second with the crosshair above where shots come from
        Vector3 camTarget = origin;
        if (Sliding) camTarget += Vector3.down * slideAmount;
        else if (Crouched) camTarget += Vector3.down * crouchAmount;
        // Downed: the view sinks towards the floor with the slumped body (HoverVisuals), more slowly
        bool downed = IsDowned;
        if (downed) camTarget += Vector3.down * DownedCameraDrop;
        normalCam.transform.localPosition = Vector3.Lerp(normalCam.transform.localPosition, camTarget, 1f - Mathf.Exp(-t / (downed ? 0.25f : 0.05f)));

        // Scoped guns also zoom the gun model, so the scope comes up to the eye while aiming
        if (viewmodelCam != null)
        {
            Gun currentGun = weapon.CurrentGun;
            bool scoped = weapon.isAiming && currentGun != null && currentGun.scopeViewmodelFov > 0f;
            float targetViewmodelFov = scoped ? currentGun.scopeViewmodelFov : viewmodelFov;
            viewmodelCam.fieldOfView = Mathf.Lerp(viewmodelCam.fieldOfView, targetViewmodelFov, LookRules.Ease(15f, t));
        }
    }

    // Other players' guns tilt up and down with where they look
    private void RefreshMultiplayerState()
    {
        // Already smooth (interpolated like the body), so no extra easing that would trail behind it
        weaponParent.localRotation = Quaternion.AngleAxis(-RenderedPitch(), Vector3.right);
    }

    // Reads Crouched and Pitch from the two snapshots the body is being drawn between (Fusion moves the
    // body itself through them with NetworkTransform). The newest values are ahead of the drawn body:
    // for another player by the interpolation delay, about 100 ms, so they'd crouch visibly before
    // getting there, and before the hitboxes the shooter's shots are checked against do.
    private PropertyReader<NetworkBool> crouchedReader, slidingReader;
    private PropertyReader<float> pitchReader;
    private bool readersReady;

    private void SetUpRenderReaders()
    {
        crouchedReader = GetPropertyReader<NetworkBool>(nameof(Crouched));
        slidingReader = GetPropertyReader<NetworkBool>(nameof(Sliding));
        pitchReader = GetPropertyReader<float>(nameof(Pitch));
        readersReady = true;
    }

    // Crouched as drawn: your own body's newest (predicted) value, another body's at the drawn moment
    private void RenderedStance(out bool crouched, out bool sliding)
    {
        if (IsLocal || !readersReady || !TryGetSnapshotsBuffers(out NetworkBehaviourBuffer from, out NetworkBehaviourBuffer to, out float alpha)) {
            crouched = Crouched;
            sliding = Sliding;
            return;
        }
        (NetworkBool before, NetworkBool after) = crouchedReader.Read(from, to);
        crouched = alpha < 0.5f ? before : after;
        (NetworkBool slideBefore, NetworkBool slideAfter) = slidingReader.Read(from, to);
        sliding = alpha < 0.5f ? slideBefore : slideAfter;
    }

    // Where another body's gun points up or down at the drawn moment
    private float RenderedPitch()
    {
        if (IsLocal || !readersReady || !TryGetSnapshotsBuffers(out NetworkBehaviourBuffer from, out NetworkBehaviourBuffer to, out float alpha)) return Pitch;
        (float before, float after) = pitchReader.Read(from, to);
        return Mathf.Lerp(before, after, alpha);
    }

    // Shows the standing or crouching body to match the networked crouch, at the moment the body is drawn
    private void ApplyCrouchVisuals(bool force)
    {
        RenderedStance(out bool crouched, out bool sliding);
        float slideTarget = sliding ? 1f : 0f;
        float target = crouched ? 1f : 0f;
        if (force)
        {
            standingCollider.SetActive(true);
            standingColliderHead.SetActive(true);
            crouchingCollider.SetActive(false);
            crouchingColliderHead.SetActive(false);
        }
        else if (stanceProgress == target && slidePoseProgress == slideTarget) return;

        if (force)
        {
            stanceProgress = target;
            slidePoseProgress = slideTarget;
        }
        else AdvanceStance(ref stanceProgress, ref slidePoseProgress, crouched, sliding, Time.deltaTime);
        float blend = Mathf.SmoothStep(0f, 1f, stanceProgress);
        Transform body = standingCollider.transform;
        Transform head = standingColliderHead.transform;
        Transform lowBody = crouchingCollider.transform;
        ApplyShellPose(body, head, standingRotation, standingPosition, standingScale, standingHeadPosition,
            standingHeadScale, lowBody, crouchingColliderHead.transform.localPosition, blend, RenderedSlideAmount);

        if (!HasStateAuthority && !IsLocal) SetControllerShape(crouched);
    }

    internal static void AdvanceStance(ref float stance, ref float slide, bool crouched, bool sliding, float dt)
    {
        stance = Mathf.MoveTowards(stance, crouched ? 1f : 0f, dt / (sliding ? 0.10f : crouched ? 0.14f : 0.18f));
        slide = Mathf.MoveTowards(slide, sliding ? 1f : 0f, dt / (sliding ? 0.10f : 0.18f));
    }

    internal static void ApplyShellPose(Transform body, Transform head, Quaternion standingRotation, Vector3 standingPosition,
        Vector3 standingScale, Vector3 standingHeadPosition, Vector3 standingHeadScale, Transform lowBody,
        Vector3 lowHeadPosition, float blend, float slide)
    {
        body.localPosition = Vector3.Lerp(standingPosition, lowBody.localPosition, blend);
        body.localScale = Vector3.Lerp(standingScale, lowBody.localScale, blend);

        // The head is parented to the compressing shell. Cancel its vertical scaling
        // so the face and attached hat keep their proportions throughout the move.
        Vector3 headPosition = Vector3.Lerp(standingHeadPosition, lowHeadPosition, blend);
        headPosition.y = Mathf.Lerp(standingHeadPosition.y * standingScale.y,
            lowHeadPosition.y * lowBody.localScale.y, blend) / body.localScale.y;
        // Bank the shell back around the head so the cap stays over its hitbox.
        float slideLean = -10f * slide;
        body.localRotation = standingRotation * Quaternion.Euler(slideLean, 0f, 0f);
        Vector3 pivot = Vector3.Scale(body.localScale, headPosition);
        body.localPosition += standingRotation * pivot - body.localRotation * pivot;
        head.localPosition = headPosition;
        Vector3 headScale = standingHeadScale;
        headScale.y *= standingScale.y / body.localScale.y;
        head.localScale = headScale;
    }

    // The name above the player's head comes from the host's scoreboard
    private void RefreshNameTag()
    {
        if (playerUsername == null || manager == null) return;
        string name = manager.GetPlayerName(ActorId);
        if (name == shownName) return;
        shownName = name;
        // The host has cleaned the name; plain text anyway, so nothing in it is read as a tag
        playerUsername.richText = false;
        playerUsername.text = name;
        playerProfile = new ProfileData(name, manager.GetPlayerLevel(ActorId), 0, 150f, 150f);
    }

    private const float SpawnRaiseTime = 0.4f;

    // The gun floats in front of you instead of bobbing with footsteps: a slow drift in a figure of eight,
    // trailing a little behind your movement and tilting as you strafe. Much smaller while aiming. It's
    // raised into view on spawning and carried lower, canted across the body, while sprinting.

    private void UpdateWeaponHover(float hmove, float vmove, bool isSprinting)
    {
        float dt = Time.deltaTime;
        float aimAdjust = weapon.isAiming ? 0.1f : 1f;

        hoverCounter += dt;
        Vector3 drift = new Vector3(Mathf.Sin(hoverCounter * 0.9f) * 0.012f, Mathf.Sin(hoverCounter * 1.8f) * 0.01f, 0f);

        float trailAmount = Sliding ? 0.06f : isSprinting ? 0.045f : Crouched ? 0.015f : 0.03f;
        weaponTrail = Vector2.Lerp(weaponTrail, new Vector2(hmove, vmove) * trailAmount, LookRules.Ease(4f, dt));
        // Moving forward pulls the gun back and slightly down; strafing slides it the other way
        Vector3 trail = new Vector3(-weaponTrail.x, -Mathf.Abs(weaponTrail.y) * 0.4f, -weaponTrail.y);

        // The gun rides the drone's hover cushion: it dips on landing and settles (the camera doesn't
        // move, so aiming is unaffected)
        float cushion = hoverVisuals != null ? hoverVisuals.Suspension * 0.6f : 0f;

        // Sprinting carries the gun lower and canted across the body, out of the way
        bool sprintPosed = isSprinting && !weapon.isAiming && !Sliding;
        sprintPose = Mathf.MoveTowards(sprintPose, sprintPosed ? 1f : 0f, dt / (sprintPosed ? 0.18f : 0.12f));
        float sprint = Mathf.SmoothStep(0f, 1f, sprintPose);

        // A new life: the gun comes up into view from below (not with reduced motion)
        float raise = GameSettings.ReducedMotion ? 0f : 1f - Mathf.SmoothStep(0f, 1f, (Time.time - spawnedAt) / SpawnRaiseTime);

        Vector3 target = weaponParentCurrentPosition + (drift + trail) * aimAdjust + Vector3.up * cushion
            + new Vector3(-0.02f, -0.04f, -0.02f) * sprint + new Vector3(0f, -0.28f, -0.12f) * raise;
        Quaternion pose = Quaternion.Euler(8f * sprint + 30f * raise, -14f * sprint, -hmove * 3f * aimAdjust + 10f * sprint);
        if (raise > 0f)
        {
            // Straight to the raise's own curve, rather than easing after it
            weaponParent.localPosition = target;
            weaponParent.localRotation = pose;
            return;
        }
        weaponParent.localPosition = Vector3.Lerp(weaponParent.localPosition, target, LookRules.Ease(8f, dt));
        weaponParent.localRotation = Quaternion.Slerp(weaponParent.localRotation, pose, LookRules.Ease(6f, dt));
    }

    // Everyone sees a drone get hit (its shell flashes white and sparks fly) and, when it's badly
    // hurt, flicker and spark. Runs on every machine from the health the host syncs.
    private int shownHealth = -1;

    private void RefreshDamageVisuals()
    {
        int health = Health;
        if (shownHealth >= 0 && health < shownHealth && !Dead)
        {
            foreach (DroneBody drone in drones) if (drone != null) drone.Hit();
            if (!IsLocal)
            {
                // The body rocks with the hit (the shell only: hitboxes barely move with the lean)
                if (hoverVisuals != null) hoverVisuals.Jolt(Random.insideUnitCircle.normalized, Mathf.Clamp01((shownHealth - health) / 40f));
                Vector3 at = transform.position + Vector3.up * Random.Range(0f, 0.6f) + Random.insideUnitSphere * 0.2f;
                KillSpark.SpawnSmall(at, Random.onUnitSphere, Color.white, 4);
            }
        }
        shownHealth = health;

        float fraction = MaxHealthNow > 0 ? (float)health / MaxHealthNow : 1f;
        foreach (DroneBody drone in drones) if (drone != null) drone.SetHealth(fraction);
        if (IsLocal && !IsDowned) FeedbackUI.LowHealth(fraction);
    }

    // The local player's downed overlay (FeedbackUI.Downed): bleed-out countdown, revive progress and
    // what can still save it: the self-revive key (Snatch), or a squadmate
    private void RefreshDownedOverlay()
    {
        if (!IsDowned) return;
        string prompt;
        Player reviver = ReviveProgress > 0f ? Reviver : null;
        if (reviver != null && manager != null) prompt = $"{manager.CoopName(reviver.Owner)} IS REVIVING YOU";
        else if (ReviveProgress > 0f) prompt = "REVIVING...";
        else if (manager != null && manager.CanSelfRevive) prompt = $"HOLD {Manager.SnatchKey()} TO SELF-REVIVE  ·  ONCE PER RUN";
        else prompt = "KEEP SHOOTING  ·  A SQUADMATE CAN REVIVE YOU";
        FeedbackUI.Downed(DownedTimeLeft, BleedOutSecondsNow, ReviveProgress, prompt);
    }

    void RefreshHealthBar()
    {
        if (uiHealthBar == null) return;
        // Called every frame; HudFeedback draws the bar and number, and only touches them on a change
        HudFeedback.SetHealth(Health, MaxHealthNow);
    }

    #endregion

    #region Damage

    internal void RecoverForCoop()
    {
        if (!HasStateAuthority || !Runner.IsForward || manager == null || !manager.IsCoop || Dead) return;
        Downed = false;
        DownedTimer = TickTimer.None;
        ReviveProgress = 0f;
        ReviveTargetActor = -1;
        RepairUsed = false;
        Health = MaxHealthNow;
    }

    // Host: a new maximum health (an upgrade picked during preparation) is filled at once
    internal void FillHealth()
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid || Dead || Downed) return;
        Health = MaxHealthNow;
    }

    // Host only. Falling off the map (or through a gap in it) kills, even during spawn protection.
    private void CheckFellOut()
    {
        if (Dead || manager == null || transform.position.y > manager.killHeight) return;
        ProtectionTimer = TickTimer.None;
        TakeDamage(maxHealth * 10, Owner, "Fell", false);
    }

    // Host only. Applies a hit and reports whether it killed. bulletDirection and hitOffset (where
    // the bullet hit, relative to this player's position) throw the ragdoll on a kill. Leave them out
    // for damage that isn't a bullet: the ragdoll is then knocked away from the attacker.
    // damageSource is where the damage came from, for the victim's damage direction marker, when that
    // isn't the attacker (a grenade's blast); left out, it's the attacker, and none for your own.
    public bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot, Vector3 bulletDirection = default, Vector3 hitOffset = default, Vector3? damageSource = null)
    {
        return TakeDamage(damage, attacker, weaponName, headshot, bulletDirection, hitOffset, damageSource, null, null, null);
    }

    internal bool TakeDamage(int damage, PlayerRef attacker, string weaponName, bool headshot, Vector3 bulletDirection,
        Vector3 hitOffset, Vector3? damageSource, Vector3? shotAngles, Vector3? shotOrigin, KillReplayClip.Pose? shotVictim, Manager.LiveGrenade grenade = null)
    {
        if (!HasStateAuthority || !Runner.IsForward || Dead || IsProtected || damage <= 0) return false;
        if (manager != null && manager.IsCoop && attacker != Owner && attacker.IsRealPlayer) return false;
        if (Downed)
        {
            DownedTimer = TickTimer.CreateFromSeconds(Runner, Runner.DeltaTime);
            return false;
        }

        // The range target takes capshots only; a snatch takes its cap like anywhere else
        if (IsBot && manager != null && manager.InRange && attacker == Runner.LocalPlayer && weaponName != Manager.SnatchWeaponName)
        {
            if (!headshot)
            {
                manager.RangeBodyHit();
                return false;
            }
            damage = maxHealth;
        }
        RegenDelayTimer = TickTimer.CreateFromSeconds(Runner, regenDelay * StationRules.RegenDelayScale(Mods));
        RegenBuffer = 0f;
        int appliedDamage = Mathf.Min(Health, damage);
        Health = Mathf.Max(0, Health - damage);
        manager?.RecordPvPDamage(Owner, attacker, appliedDamage);

        Player attackerPlayer = FindPlayer(attacker);
        // Bots have no screen to flash; they turn to face whoever hit them instead
        if (IsBot) { if (brain != null) brain.OnDamaged(attackerPlayer); }
        else
        {
            bool fromOther = attackerPlayer != null && attackerPlayer != this;
            bool pvp = manager != null && !manager.IsCoop && !manager.InRange;
            Vector3 from = damageSource ?? (pvp && fromOther && shotOrigin.HasValue ? shotOrigin.Value :
                fromOther ? attackerPlayer.transform.position : transform.position);
            RPC_Damaged((float)(pvp ? appliedDamage : damage) / MaxHealthNow, from, damageSource.HasValue || fromOther);
        }

        if (Health > 0) return false;

        // Emergency Repair: once per wave, a lethal hit leaves the drone standing
        if (manager != null && manager.CoopCombatActive && !bleedingOut && !RepairUsed
            && CoopRules.Level(Upgrades, CoopUpgrade.EmergencyRepair) > 0)
        {
            RepairUsed = true;
            Health = Mathf.Max(1, Mathf.RoundToInt(MaxHealthNow * CoopRules.EmergencyRepairHealth));
            manager.EmergencyRepaired(Owner);
            return false;
        }

        // Downed only if someone could bring it back: a teammate still up, or the solo self-revive.
        // Otherwise it's simply eliminated.
        if (manager != null && manager.CoopCombatActive && !bleedingOut && CanBeRevived())
        {
            Downed = true;
            DownedTimer = TickTimer.CreateFromSeconds(Runner, BleedOutSecondsNow);
            ReviveProgress = 0f;
            ReviveTargetActor = -1;
            Sliding = false;
            SlideTimer = TickTimer.None;
            Crouched = false;
            SetControllerShape(false);
            SetHitboxes(false);
            Velocity = new Vector3(0f, Velocity.y, 0f);
            manager.PlayerDowned(Owner);
            return false;
        }

        // Dead from now (no more damage, no more moving), but the body is only removed, and the kill
        // counted, on the next tick (FinishDeath), so a shot this player fires in this same tick still
        // happens: a trade, whichever of the two the host simulated first
        Dead = true;
        DeathTick = Runner.Tick.Raw;

        // Thrown along the killing bullet's path, from the spot it hit. Without a bullet: away from the
        // killer, or backwards for a fall or a suicide.
        Vector3 hitDirection = bulletDirection;
        if (hitDirection == Vector3.zero)
        {
            hitDirection = -transform.forward;
            if (attackerPlayer != null && attackerPlayer != this)
            {
                hitDirection = transform.position - attackerPlayer.transform.position;
                hitDirection.y = 0f;
            }
        }
        if (hitOffset == Vector3.zero) hitOffset = Vector3.up * (headshot ? 0.75f : 0.3f);
        // Harder hits throw the body further: about 3 m/s for a machine gun bullet, 6 m/s for a sniper round
        float knockback = 2f + 4f * Mathf.Clamp01(damage / 800f);

        death = new PendingDeath
        {
            attacker = attacker, weaponName = weaponName, headshot = headshot,
            direction = hitDirection, offset = hitOffset, knockback = knockback,
        };
        var history = grenade?.shooterHistory ?? attackerPlayer?.ReplayHistory;
        int shooterActor = grenade != null ? grenade.ownerActor : attackerPlayer != null ? attackerPlayer.ActorId : -1;
        death.killerActor = shooterActor;
        // Grabs have no shot: the replay plays the grab (KillReplayClip.Grabbed)
        bool snatched = weaponName == Manager.SnatchWeaponName, shoved = weaponName == Manager.ShoveWeaponName;
        if (Runner.IsForward && manager != null && !manager.IsCoop && !manager.InRange && !manager.Ending && history != null && shooterActor != ActorId)
        {
            Vector3 impact = damageSource ?? (transform.position + hitOffset);
            death.attackerHistory = history;
            bool sameBody = attackerPlayer != null && (grenade == null || (int)attackerPlayer.Object.Id.Raw == grenade.body);
            var shooterPose = sameBody ? attackerPlayer.ReplayPose : history.At(DeathTick, grenade.releasePose);
            death.replay = KillReplayClip.Capture(shooterActor, history, shooterPose, this, DeathTick, impact, shotAngles, shotOrigin, damageSource.HasValue, headshot, shotVictim);
            if (grenade != null)
            {
                death.replay.GrenadePath = grenade.Flight();
                grenade.CopyStickInterval(death.replay, DeathTick);
            }
            death.replay.SetDeathLaunch(Velocity, hitDirection, hitOffset, knockback);
            // Ownership changes in FinishDeath; capture the worn objective at the lethal tick.
            if (manager.IsGoldenCarrier(ActorId)) death.replay.DeathFlags |= KillReplayClip.GoldenVictimFlag;
            if (snatched) death.replay.DeathFlags |= KillReplayClip.SnatchFlag;
            if (shoved) death.replay.DeathFlags |= KillReplayClip.ShoveFlag;
            if ((snatched || shoved) && manager.GunGameUnarmed(shooterActor)) death.replay.DeathFlags |= KillReplayClip.UnarmedFlag;
        }
        return true;
    }

    // How a body was killed, kept on the host for the tick between the kill and its removal
    private struct PendingDeath
    {
        public PlayerRef attacker;
        public string weaponName;
        public bool headshot;
        public Vector3 direction, offset;
        public float knockback;
        public KillReplayClip replay;
        public KillReplayClip.History attackerHistory;
        public int killerActor;
    }

    // Host only, while dead and not yet removed: for other kill replays showing this body (Manager.AddReplayExtras)
    internal int ReplayDeathTick => DeathTick;
    internal int ReplayKillerActor => death.killerActor;
    internal bool ReplayDeathHeadshot => death.headshot;
    internal Vector3 ReplayDeathPush => death.direction.normalized * death.knockback;
    private PendingDeath death;
    private bool deathFinished;

    // Host only, the tick after the kill: the ragdoll, the dropped cap, the kill feed and score, and the
    // body removed. The body hasn't moved since (a dead body isn't simulated).
    private void FinishDeath()
    {
        if (deathFinished) return;
        deathFinished = true;

        if (manager != null)
        {
            Vector3 ground = GroundPosition();
            bool goldenVictim = manager.IsGoldenCarrier(ActorId);
            int hatAtDeath = WornHat();
            manager.ObjectiveCarrierKilled(Owner, death.attacker, death.weaponName, ground);
            // In Cap Grab the cap leaves the body: knocked flying on a cap shot, gone otherwise
            bool lessonCap = manager.NeedsTutorialPickup && IsBot && death.headshot && death.attacker == Runner.LocalPlayer;
            bool capDrops = manager.CapDrops(ground, death.headshot, lessonCap);
            int launchSeed = unchecked(DeathTick * 397 ^ ActorId) & 0xffff;
            death.replay?.SetLaunchPose(transform.position, transform.eulerAngles.y, launchSeed);
            // A snatched cap goes to the snatcher's hand: it leaves the body as the hand reaches it
            bool snatched = death.weaponName == Manager.SnatchWeaponName;
            manager.SpawnRagdoll(transform.position, transform.rotation, Velocity, death.direction.normalized, death.offset, death.knockback, death.headshot, ActorId, launchSeed, capDrops || (goldenVictim && !snatched), snatched && !capDrops, hatAtDeath);
            int droppedCap = 0;
            if (capDrops)
            {
                Vector3 landing = manager.DropCap(ground, ActorId, transform.position + Vector3.up * HeadHeight, death.direction, lessonCap, death.attacker, out droppedCap);
                death.replay?.SetCapLanding(landing);
            }
            if (goldenVictim && manager.TryGoldenReplayDrop(out Vector3 goldenLanding)) death.replay?.SetCapLanding(goldenLanding);
            // Capture after the killing tick so a trade includes the victim’s return shot.
            death.replay?.CaptureShots(death.attackerHistory, ReplayHistory, DeathTick);
            // Other drones the killer hit or killed just before, then this one for later replays
            if (death.replay != null) manager.AddReplayExtras(death.replay, death.attackerHistory, DeathTick);
            manager.RememberReplayDeath(ActorId, death.killerActor, DeathTick, ReplayHistory, ReplayPose, death.headshot, ReplayDeathPush, goldenVictim);
            manager.RememberCapReplay(droppedCap, death.replay);
            manager.PlayerKilled(Owner, death.attacker, death.weaponName, death.headshot, death.replay);
        }

        Runner.Despawn(Object);
    }

    // On the victim's own game: screen flash, direction to the attacker and a small flinch
    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority)]
    private void RPC_Damaged(float fraction, Vector3 attackerPosition, NetworkBool hasAttacker)
    {
        FeedbackUI.Damaged(fraction, hasAttacker ? attackerPosition : (Vector3?)null, transform,
            manager != null && !manager.IsCoop && !manager.InRange);
        if (look != null) look.AddRecoil(Random.Range(0.5f, 1.5f), Random.Range(-1f, 1f));
    }

    private void RegenerateHealth()
    {
        if (Health >= MaxHealthNow || !RegenDelayTimer.ExpiredOrNotRunning(Runner)) return;

        float buffer = RegenBuffer + regenPerSecond * Runner.DeltaTime;
        int amount = (int)buffer;
        RegenBuffer = buffer - amount;
        if (amount > 0)
        {
            Health = Mathf.Min(MaxHealthNow, Health + amount);
            if (Health >= MaxHealthNow && HasStateAuthority && Runner.IsForward) manager?.ClearPvPDamage(Owner);
        }
    }

    // Host only: a shove (SnatchRules) knocks the body away; its owner's prediction is corrected to it
    public void Push(Vector3 velocity)
    {
        if (!HasStateAuthority || Object == null || !Object.IsValid || Dead) return;
        Velocity += velocity;
    }

    public void EndSpawnProtection()
    {
        if (Object == null || !Object.IsValid || !ProtectionTimer.IsRunning) return;
        ProtectionTimer = TickTimer.None;
    }

    #endregion

    #region Helpers

    // Colours this player's name tag and body by team. Runs again whenever the team list changes.
    private void RefreshTeamVisuals()
    {
        if (teamVisualsVersion == Manager.TeamsVersion) return;
        teamVisualsVersion = Manager.TeamsVersion;

        Manager m = Manager.Instance;
        int team = m != null ? m.GetTeam(ActorId) : -1;
        if (team < 0)
        {
            // No teams: the player's own colour (which the colour blind setting can change mid-match)
            Color own = PlayerCap.ColorFor(ActorId);
            foreach (PlayerCap cap in caps) if (cap != null) cap.SetColor(own);
            foreach (DroneBody drone in drones) if (drone != null) drone.SetColor(own, false);
            if (hands != null) hands.SetColor(own);
            if (satellites != null) satellites.SetColor(own);
            return;
        }

        Color teamColor = Manager.TeamColors[team % 2];
        if (playerUsername != null) playerUsername.color = teamColor;

        Color tint = Color.Lerp(Color.white, teamColor, teamTintStrength);
        MaterialPropertyBlock block = new MaterialPropertyBlock();
        foreach (Renderer body in GetComponentsInChildren<Renderer>(true))
        {
            // Body meshes only: not the name tag, the gun, effects or the cap (coloured below)
            if (!(body is MeshRenderer || body is SkinnedMeshRenderer)) continue;
            if (body.GetComponentInParent<PlayerCap>() != null) continue;
            if (body.GetComponentInParent<DroneBody>() != null || body.GetComponentInParent<DroneHands>() != null || body.GetComponentInParent<GunSatellites>() != null) continue; // coloured below
            if (hoverVisuals != null && hoverVisuals.IsGlow(body)) continue;
            if (body.GetComponent<TextMeshPro>() != null) continue;
            if (weaponParent != null && body.transform.IsChildOf(weaponParent)) continue;

            body.GetPropertyBlock(block);
            block.SetColor("_BaseColor", tint); // URP
            block.SetColor("_Color", tint);     // built-in shaders
            body.SetPropertyBlock(block);
        }

        foreach (PlayerCap cap in caps) if (cap != null) cap.SetColor(teamColor);
        foreach (DroneBody drone in drones) if (drone != null) drone.SetColor(teamColor, true);
        if (hands != null) hands.SetColor(teamColor);
        if (satellites != null) satellites.SetColor(teamColor);
    }

    // The hat this player wears: your own pick, or the one the host has for everyone else (bots included)
    private int WornHat()
    {
        if (manager != null && manager.IsGoldenCarrier(ActorId)) return Hats.GoldenCap;
        int hat = IsLocal && !IsBot ? GameSettings.Hat : manager != null ? manager.GetPlayerHat(ActorId) : Hats.Cap;
        return manager != null && manager.IsGoldenCap && hat == Hats.GoldenCap ? Hats.Cap : hat;
    }

    // Swaps the hat when it changes: a new pick in the pause menu, or the host's list arriving after
    // this player spawned
    private void RefreshHat()
    {
        int hat = WornHat();
        if (hat != wornHat) PutOnHat(hat);
    }

    // The face this player shows: your own pick, or the one the host has for everyone else (bots included)
    private int WornFace()
    {
        if (IsLocal && !IsBot) return GameSettings.Face;
        return manager != null ? manager.GetPlayerFace(ActorId) : Faces.Classic;
    }

    // A happy face for a moment, after a kill (seen by everyone)
    public void Celebrate()
    {
        foreach (DroneBody drone in drones) if (drone != null) drone.Celebrate();
    }

    public void CapAcquired(bool major)
    {
        foreach (DroneBody drone in drones) if (drone != null) drone.CapAcquired(major);
    }

    // A triumphant face from the end of a match on, for its winners (seen by everyone)
    public void Triumph()
    {
        foreach (DroneBody drone in drones) if (drone != null) drone.Triumph(float.PositiveInfinity);
    }

    // A crestfallen face for a moment: someone grabbed this player's dropped cap (seen by everyone)
    public void LoseCap()
    {
        foreach (DroneBody drone in drones) if (drone != null) drone.LoseCap();
    }

    // Changes the face when it changes: a new pick in the pause menu, or the host's list arriving
    // after this player spawned
    private void RefreshFace()
    {
        int face = IsDowned ? Faces.Dizzy : WornFace();
        if (face == wornFace) return;
        wornFace = face;
        foreach (DroneBody drone in drones) if (drone != null) drone.SetFace(face);
        // See-through while spawn protected: look again for parts to ghost, so the new face is too
        ghostedGun = null;
    }

    // A hat on both heads (standing and crouching), drawn like the head: hidden from your own camera,
    // visible to everyone else
    private void PutOnHat(int hat)
    {
        wornHat = hat;
        foreach (PlayerCap cap in caps) if (cap != null) Destroy(cap.gameObject);
        Color color = PlayerCap.ColorFor(ActorId);
        caps = new PlayerCap[]
        {
            PlayerCap.Attach(standingColliderHead != null ? standingColliderHead.transform : null, color, false, hat),
            PlayerCap.Attach(crouchingColliderHead != null ? crouchingColliderHead.transform : null, color, false, hat),
        };
        // See-through while spawn protected: look again for parts to ghost, so the new hat is too
        ghostedGun = null;
    }

    // Your own hands (the only part of your body you see) take your team's colour in team mode, like
    // everyone else sees them. The rest of the team colouring is for other players only (above).
    private void RefreshOwnHandsColor()
    {
        if (hands == null || ownHandsVersion == Manager.TeamsVersion) return;
        ownHandsVersion = Manager.TeamsVersion;

        Manager m = Manager.Instance;
        int team = m != null ? m.GetTeam(ActorId) : -1;
        Color own = team >= 0 ? Manager.TeamColors[team % 2] : PlayerCap.ColorFor(ActorId);
        hands.SetColor(own);
        if (satellites != null) satellites.SetColor(own);
    }

    private void OnDestroy()
    {
        if (Local == this) Local = null;
        All.Remove(this);
    }

    // Draws the player's own gun with a second camera on top of the world (a URP overlay camera),
    // so the gun never clips into walls. The main camera skips the gun's layer.
    private void CreateViewmodelCamera()
    {
        viewmodelCam = CreateViewmodelCamera(normalCam, Layers.LocalGun, viewmodelFov);
    }

    internal static Camera CreateViewmodelCamera(Camera normalCam, int layer, float fov)
    {
        normalCam.cullingMask &= ~(1 << layer);

        GameObject go = new GameObject("Viewmodel Camera");
        go.transform.SetParent(normalCam.transform, false);

        Camera viewmodelCam = go.AddComponent<Camera>();
        viewmodelCam.cullingMask = 1 << layer;
        viewmodelCam.fieldOfView = fov;
        viewmodelCam.nearClipPlane = 0.01f;
        viewmodelCam.farClipPlane = 10f;

        UniversalAdditionalCameraData viewmodelData = viewmodelCam.GetUniversalAdditionalCameraData();
        viewmodelData.renderType = CameraRenderType.Overlay;
        // Overlay cameras clear depth by default (clearDepth is read-only in code), so the gun
        // is always drawn in front of walls
        viewmodelData.renderShadows = false;
        // Match the main camera so the gun gets the same colour grading, bloom and anti-aliasing
        // as the world it's drawn on top of
        UniversalAdditionalCameraData mainData = normalCam.GetUniversalAdditionalCameraData();
        viewmodelData.renderPostProcessing = mainData.renderPostProcessing;
        viewmodelData.antialiasing = mainData.antialiasing;
        viewmodelData.antialiasingQuality = mainData.antialiasingQuality;

        normalCam.GetUniversalAdditionalCameraData().cameraStack.Add(viewmodelCam);
        return viewmodelCam;
    }

    // Browser builds only: the browser releases the mouse when the player presses Escape (or switches
    // tabs), and the game never sees that Escape. So open the pause menu when the mouse lock is lost.
    // Only the change from locked to unlocked counts: after resuming, the browser waits for a click
    // before locking the mouse again, and that wait must not pause the game again.
    // The lock is read from the browser itself: Cursor.lockState only holds what the game last asked
    // for, and Look sets it to Locked every frame, so it never shows the browser letting go.
    private void PauseWhenBrowserReleasesMouse()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        // Touch controls never lock the mouse, and switching to them lets go of it on purpose
        if (TouchControls.UsingTouch || (manager != null && manager.EndScreenHasCursor))
        {
            wasCursorLocked = false;
            return;
        }
        bool locked = Browser.IsPointerLocked;
        if (wasCursorLocked && !locked && !Pause.paused)
        {
            if (pauseMenu == null) pauseMenu = FindAnyObjectByType<Pause>();
            if (pauseMenu != null) pauseMenu.TogglePause();
        }
        wasCursorLocked = locked;
#endif
    }

    // Where something dropped by this player (a Cap Grab cap) should rest
    private Vector3 GroundPosition()
    {
        RaycastHit hit;
        Vector3 from = transform.position + Vector3.up * 0.5f;
        // Then any scenery: floors built at runtime (the range's deck) aren't on the ground layers
        if (Physics.Raycast(from, Vector3.down, out hit, 50f, ground, QueryTriggerInteraction.Ignore)
            || Physics.Raycast(from, Vector3.down, out hit, 50f, WorldMask, QueryTriggerInteraction.Ignore))
        {
            return hit.point + Vector3.up * 0.4f;
        }
        return transform.position;
    }

    // A protected player is drawn see-through: by everyone else, and in their own view (their gun
    // and hand-orbs). Each body part's material is swapped for a
    // transparent one (Resources/ProtectionGhost, an asset so builds keep its shader variant) and
    // given the part's own colour and glow at protectionAlpha. Parts drawn with another shader
    // (effects that manage themselves) and text are left alone.
    private void UpdateProtectionGhost()
    {
        UpdateProtectionOutline(IsProtected && !HasInputAuthority && !IsDead);
        if (!IsProtected)
        {
            if (ghosted != null) EndGhost();
            return;
        }

        if (ghostMaterial == null) ghostMaterial = Resources.Load<Material>("ProtectionGhost");
        if (ghostMaterial == null) return;
        if (ghostBlock == null) ghostBlock = new MaterialPropertyBlock();

        // The first frame, and again whenever the gun model changes (a new form brings new parts)
        GameObject gun = weapon != null ? weapon.GunModel : null;
        if (ghosted == null || gun != ghostedGun)
        {
            if (ghosted == null) ghosted = new Dictionary<Renderer, GhostedRenderer>();
            ghostedGun = gun;
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (ghosted.ContainsKey(r) || !CanGhost(r)) continue;
                ghosted[r] = new GhostedRenderer { materials = r.sharedMaterials, shadows = r.shadowCastingMode };
                Material[] ghosts = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < ghosts.Length; i++) ghosts[i] = ghostMaterial;
                r.sharedMaterials = ghosts;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        // Every frame, as other code may repaint a part (team colours, the gun's glow) meanwhile
        List<Renderer> gone = null;
        foreach (KeyValuePair<Renderer, GhostedRenderer> entry in ghosted)
        {
            if (entry.Key == null) { if (gone == null) gone = new List<Renderer>(); gone.Add(entry.Key); continue; }
            SetGhostAlpha(entry.Key, entry.Value.materials[0], protectionAlpha);
        }
        if (gone != null) foreach (Renderer r in gone) ghosted.Remove(r);
    }

    // Remote-only shield outline, with no colliders or additional lights.
    private void UpdateProtectionOutline(bool visible)
    {
        if (!visible)
        {
            if (protectionOutline != null) protectionOutline.gameObject.SetActive(false);
            return;
        }
        if (protectionOutline == null)
        {
            protectionOutline = new GameObject("Protection Hex Outline").transform;
            protectionOutline.SetParent(transform, false);
            for (int i = 0; i < 3; i++)
            {
                var go = new GameObject("Shield Ring");
                go.transform.SetParent(protectionOutline, false);
                go.transform.localRotation = Quaternion.Euler(i == 0 ? 90f : 0f, i * 60f, 0f);
                var line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = HoverVisuals.GlowMaterial();
                line.useWorldSpace = false;
                line.loop = true;
                line.positionCount = 6;
                line.startWidth = line.endWidth = 0.018f;
                line.startColor = line.endColor = new Color(0.45f, 0.82f, 1f, 0.55f);
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                for (int j = 0; j < 6; j++)
                {
                    float angle = Mathf.PI * 2f * j / 6f;
                    line.SetPosition(j, new Vector3(Mathf.Cos(angle) * 0.62f, Mathf.Sin(angle) * (i == 0 ? 0.62f : 0.9f), 0f));
                }
            }
        }
        if (!protectionOutline.gameObject.activeSelf) protectionOutline.gameObject.SetActive(true);
        protectionOutline.localPosition = Vector3.up * (bodyBottom + 0.9f);
        protectionOutline.localScale = new Vector3(1f, Mathf.Lerp(1f, 0.70f, RenderedSlideAmount), 1f);
        protectionOutline.localRotation = Quaternion.Euler(0f, GameSettings.ReducedMotion ? 0f : Time.time * 22f, 0f);
    }

    private static bool CanGhost(Renderer r)
    {
        if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) return false;
        if (r.GetComponent<TextMeshPro>() != null) return false;
        // The gun's floating pieces see to their own (GunSatellites), and so do its machined parts (GunModel)
        if (r.GetComponentInParent<GunSatellites>() != null) return false;
        if (r.transform.parent != null && r.transform.parent.name == GunModel.GroupName && r.GetComponentInParent<GunModel>() != null) return false;
        // The scope's reticle keeps glowing: it's only seen through the scope, by its owner, and a
        // see-through copy would lose its glow
        if (r.name == DroneHands.ReticleGlowName) return false;
        Material[] materials = r.sharedMaterials;
        if (materials.Length == 0) return false;
        foreach (Material m in materials)
        {
            if (m == null || m.shader != ghostMaterial.shader || m.renderQueue >= 3000) return false;
        }
        return true;
    }

    // The part's own colour and glow (from its property block, else its material) at this alpha
    private void SetGhostAlpha(Renderer r, Material original, float alpha)
    {
        r.GetPropertyBlock(ghostBlock);
        Color color = ghostBlock.HasColor("_BaseColor") ? ghostBlock.GetColor("_BaseColor")
            : original != null && original.HasProperty("_BaseColor") ? original.GetColor("_BaseColor") : Color.white;
        color.a = alpha;
        ghostBlock.SetColor("_BaseColor", color);
        ghostBlock.SetColor("_Color", color);
        if (!ghostBlock.HasColor("_EmissionColor"))
        {
            bool glows = original != null && original.IsKeywordEnabled("_EMISSION") && original.HasProperty("_EmissionColor");
            ghostBlock.SetColor("_EmissionColor", glows ? original.GetColor("_EmissionColor") : Color.black);
        }
        r.SetPropertyBlock(ghostBlock);
    }

    private void EndGhost()
    {
        foreach (KeyValuePair<Renderer, GhostedRenderer> entry in ghosted)
        {
            Renderer r = entry.Key;
            if (r == null) continue;
            r.sharedMaterials = entry.Value.materials;
            r.shadowCastingMode = entry.Value.shadows;
            SetGhostAlpha(r, entry.Value.materials[0], 1f);
        }
        ghosted = null;
        ghostedGun = null;
    }

    // The body of the given player or bot, or null if they're dead or gone
    public static Player FindPlayer(PlayerRef player)
    {
        if (player == PlayerRef.None) return null;
        foreach (Player p in All)
        {
            if (p.Object != null && p.Object.IsValid && p.Owner == player) return p;
        }
        return null;
    }

    #endregion
}
