using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Fusion;

// A player's gun: one sidearm that transforms between forms, with small pieces floating round it
// that rearrange for each form (GunSatellites) (shotgun, machine gun, pistol, sniper
// rifle: shortest range first, so "next" always reaches further), each with its own stats (the Gun
// assets in loadout). Everyone spawns holding the form they last chose this session, else the one picked
// in the settings (GameSettings.StartingGun), else defaultStartingGun. All forms draw on one shared pool of energy,
// which refills by itself shortly after the last shot; each shot costs its form's energyPerShot.
// Trying to fire without enough energy swaps the energy cell (a full refill, which the reload key
// also does), unless the refill is about to cover the shot anyway. Changing form takes a moment, during which the gun can't fire or aim (GunMorph
// animates it).
// Firing, energy and switching run in FixedUpdateNetwork from the player's input: the host decides
// what is hit (with lag compensation, so shots are checked against where targets were on the
// shooter's screen) and the shooter's own game predicts the rest, so shooting feels instant. Laser
// beams, sounds and the gun model are local presentation. Host-confirmed shots reveal the shooter
// on opponents' minimaps for three seconds through replicated state, not the cosmetic shot RPC.
// The free hand grabs too (Snatch): an enemy's cap from behind, a shove from the front.
// Outbreak: a downed drone fires the pistol form only, slower, wider and weaker (CoopRules.Downed*);
// a survivor holding Snatch over a downed teammate keeps the gun down until they let go.
public class Weapon : NetworkBehaviour
{
    #region Variables
    public Gun[] loadout;
    // The form a player spawns holding unless they picked another in the settings (bots always do)
    public Gun defaultStartingGun;
    public Transform weaponParent;
    public GameObject bulletholePrefab;
    public GameObject hitmark;
    public LayerMask canBeShot;
    public LineRenderer lineRend;

    // No longer used: the HUD's form strip is built by HudFeedback. Kept so the prefab's reference stays valid.
    public GameObject weaponImagePrefab;

    [Header("Game feel")]
    // Camera kick per shot, as a fraction of each gun's recoil value
    public float cameraRecoilScale = 0.15f;
    public float aimingRecoilMultiplier = 0.5f;
    // How much of the gun's sway is left with iron sights fully up (a scope keeps none: it's magnified)
    public float aimingSwayMultiplier = 0.1f;
    // The gun model's kick while aiming, as a fraction of the hip kick, for forms without their own
    // (Gun.aimRecoil, Gun.aimKickback)
    internal const float AimingModelKickScale = 0.35f;

    [Header("Accuracy")]
    // Shared spread multiplier while jumping or falling, scaled by each gun form.
    public float airborneBloomMultiplier = 2f;

    [Header("Energy")]
    // The shared pool every form fires from
    public float maxEnergy = 100f;
    // Refilling starts this long after the last shot...
    public float regenDelay = 0.9f;
    // ...at this many points a second
    public float regenRate = 40f;
    // Swapping the energy cell (a full refill) takes this long. Waiting for the refill is quicker
    // above about 64% energy, so both are worth doing.
    public float cellSwapTime = 1.8f;
    // Firing a sliver short of a shot's energy waits up to this long for the refill to cover it
    // instead of swapping the cell (see GunEnergy.ShouldSwapCell)
    public float autoSwapPatience = 0.25f;

    [Header("Transforming")]
    // How long the gun takes to change form; it can't fire or aim meanwhile
    public float morphTime = 0.35f;

    private const int MaxGuns = 4;
    // How faint the crosshair is while the gun changes form
    private const float LockedCrosshairAlpha = 0.3f;
    // How long after spawning the starting form can still be picked up instantly (room for the
    // first input to arrive on a slow connection)
    private const float StartingFormSeconds = 1f;

    private GameObject currentWeapon;
    // Each form's model, made the first time it's shown and then kept (hidden) for the next change of
    // form, so changing form doesn't build and destroy a whole gun on every machine
    private sealed class FormModel
    {
        public GameObject model;
        public global::GunModel parts;
        public LineRenderer line;
        public Transform anchor, ads, hip;
        public Sway sway;
        public Vector3 anchorPosition;
        public Quaternion anchorRotation;
    }
    private FormModel[] formModels;
    // The gun model being shown, for the drone's hand-orbs
    internal int PreviousForm { get; private set; } = -1;
    public GameObject GunModel => currentWeapon;
    private int shownIndex = -1;
    // The form whose model is showing, and when (Time.time) the last shot's effects played: for the
    // pieces floating round the gun (GunSatellites)
    public Gun ShownGun => loadout != null && shownIndex >= 0 && shownIndex < loadout.Length ? loadout[shownIndex] : null;
    public float LastShotTime { get; private set; } = -1f;

    // Looked up once instead of every shot or frame
    private Player player;
    private Look look;
    private HitboxRoot hitboxRoot;
    // Spread opacity also drives the dot, with a visibility floor for iron sights.
    private Graphic crosshairDot;
    private float crosshairAlpha = 1f, dotAlpha = 1f;
    private Transform weaponAnchor, stateAds, stateHip;

    public int EquippedIndex => Object != null && Object.IsValid ? Equipped : 0;
    public Gun CurrentGun => loadout != null && EquippedIndex >= 0 && EquippedIndex < loadout.Length ? loadout[EquippedIndex] : null;
    // Not while swapping the energy cell (the gun is tipped over) or changing form
    public bool isAiming => Object != null && Object.IsValid && Aiming && !ReloadTimer.IsRunning && !MorphTimer.IsRunning;
    // Swapping the energy cell, with Outbreak's QuickCharge station
    public float CellSwapTime => cellSwapTime * StationRules.ChargeTimeScale(CoopMods);
    public bool RevealedOnMinimap => Object != null && Object.IsValid && !MinimapReveal.ExpiredOrNotRunning(Runner);

    // The ticks the action under way ends on (0: none), the same in every client's game. They pick the hands' variations.
    internal int ReloadEndTick => EndTick(ReloadTimer);
    internal int CookEndTick => EndTick(CookTimer);
    internal int MorphEndTick => EndTick(MorphTimer);
    private int EndTick(TickTimer timer) => Object != null && Object.IsValid && timer.TargetTick.HasValue ? timer.TargetTick.Value : 0;

    // How far through a reload this player is (0 to 1), or -1 when not reloading. For the reload animation.
    public float ReloadProgress
    {
        get
        {
            if (Object == null || !Object.IsValid || !ReloadTimer.IsRunning) return -1f;
            float? remaining = ReloadTimer.RemainingTime(Runner);
            float swap = CellSwapTime;
            if (swap <= 0f || remaining == null) return -1f;
            return Mathf.Clamp01(1f - remaining.Value / swap);
        }
    }
    #endregion

    #region Networked state

    [Networked, OnChangedRender(nameof(OnEquippedChanged))] private int Equipped { get; set; }
    // The shared energy pool, 0 to maxEnergy
    [Networked] private float Energy { get; set; }
    // The energy pool in Outbreak: a smaller start (CoopRules.EnergyStartScale) built back by Supercapacitor
    // (CoopRules) and Ammo Forge (StationRules); maxEnergy everywhere else
    private float MaxEnergyNow => maxEnergy * (Manager.Instance != null && Manager.Instance.IsCoop ? CoopRules.EnergyStartScale : 1f)
        * CoopRules.EnergyScale(CoopUpgrades) * StationRules.EnergyScale(CoopMods)
        * (CoopRules.Level(CoopUpgrades, CoopUpgrade.Supercapacitor) > 0 && StationRules.Level(CoopMods, CoopMod.AmmoForge) > 0 ? 1.05f : 1f);

    internal bool CanRefillOutbreakEnergy => Energy < MaxEnergyNow;

    internal void RefillOutbreakEnergy()
    {
        if (!HasStateAuthority) return;
        Energy = MaxEnergyNow;
        ReloadTimer = TickTimer.None;
        ReloadQueued = false;
    }
    private long CoopUpgrades => player != null ? player.Upgrades : 0;
    private int CoopMods => player != null ? player.Mods : 0;
    // Changing form, with Outbreak's QuickCharge station
    private float MorphSeconds => morphTime * StationRules.ChargeTimeScale(CoopMods);
    [Networked] private TickTimer RegenDelay { get; set; }
    // Running while the gun changes form
    [Networked] private TickTimer MorphTimer { get; set; }
    [Networked] private TickTimer FireCooldown { get; set; }
    // A semi-automatic click that came a moment before the gun was ready: it fires as soon as it is
    // (see ShotRules.FireBufferSeconds), instead of being lost
    [Networked] private TickTimer FireQueue { get; set; }
    // The cell swap key pressed while the gun was changing form: the swap starts once it's done
    [Networked] private NetworkBool ReloadQueued { get; set; }
    [Networked] private TickTimer ReloadTimer { get; set; }
    [Networked] private TickTimer BurstTimer { get; set; }
    [Networked] private int BurstLeft { get; set; }
    [Networked] private NetworkBool Aiming { get; set; }
    // The tick the sights went up, or 0 while they're down (also while swapping the cell or changing
    // form). The spread tightens over the gun's adsTime from then. Set once per aim, not every tick.
    [Networked] private int AimStartTick { get; set; }
    [Networked] private NetworkButtons PreviousButtons { get; set; }
    // Counts every shot, so each one gets its own (but on every machine the same) random spread
    [Networked] private int ShotCount { get; set; }
    [Networked] private TickTimer MinimapReveal { get; set; }
    // Running for a moment after spawning. A first change of form in that time, before any shot, that
    // the player's game marks as the starting form picked in the settings (InputButton.StartingForm)
    // happens instantly; a change the player picks always transforms.
    [Networked] private TickTimer StartingFormWindow { get; set; }
    [Networked] private NetworkBool HasChangedForm { get; set; }
    // Plasma grenades carried (see PlasmaGrenadeRules.MaxCarried), how many this body has thrown (each
    // throw's number, to tell them apart), and the moment after a throw when the gun can't fire
    [Networked] private int Grenades { get; set; }
    // A thrown grenade recharging (see PlasmaGrenadeRules.RechargeTime)
    [Networked] private TickTimer GrenadeRecharge { get; set; }
    [Networked] private int GrenadesThrown { get; set; }
    [Networked] private TickTimer ThrowTimer { get; set; }
    // Running while a grenade is held with the button down ("cooking"): its fuse is already burning
    [Networked] private TickTimer CookTimer { get; set; }
    // Time until the next cap snatch or shove (SnatchRules.Cooldown)
    [Networked] private TickTimer SnatchCooldown { get; set; }

    #endregion

    #region Fusion Callbacks

    void Awake()
    {
        player = GetComponent<Player>();
        look = GetComponent<Look>();
        hitboxRoot = GetComponent<HitboxRoot>();
        if (loadout.Length > MaxGuns) Debug.LogError($"Weapon supports at most {MaxGuns} guns");
        // Grenades bounce off whatever bullets hit
        PlasmaGrenade.SetWorldMask(canBeShot.value);
    }

    // Host-only balance window per body. Another trigger refreshes the window, never stacks it.
    private Gun combatForm;
    private int combatTick;

    public override void Spawned()
    {
        combatForm = null;
        if (HasStateAuthority)
        {
            Energy = MaxEnergyNow;
            Equipped = DefaultSlot;
            // Gun Game: the form for this player's place on the ladder
            Manager m = Manager.Instance;
            if (m != null && m.IsGunGame) Equipped = m.GunGameSlot(player.ActorId, loadout, DefaultSlot);
            Grenades = PlasmaGrenadeRules.MaxCarried;
            float deployment = m != null && m.Deploying ? Manager.DeploymentSeconds : 0f;
            StartingFormWindow = TickTimer.CreateFromSeconds(Runner, StartingFormSeconds + deployment);
        }

        if (HasInputAuthority)
        {
            // The HUD is hidden while the local player has no body, and GameObject.Find can't see hidden objects
            if (Manager.Instance != null && Manager.Instance.Hud != null) Manager.Instance.Hud.SetActive(true);

            hitmark = GameObject.Find(HudPaths.Hitmark);
            HideHitmark();
            GameObject dot = GameObject.Find(HudPaths.CrosshairDot);
            crosshairDot = dot != null ? dot.GetComponent<Graphic>() : null;
            SetCrosshairAlpha(1f);
            BuildGrenadeIndicator();
        }

        ShowGun(Equipped);
    }

    // The slot of defaultStartingGun (the first form if it isn't in the loadout)
    public int DefaultSlot => defaultStartingGun != null ? GunForms.IndexOf(loadout, defaultStartingGun.gunName, 0) : 0;

    // The form picked in the settings, which the player's first input after spawning asks for
    // unless they have chosen another this session (see InputCollector and GunFormRequest)
    public int PreferredStartingSlot => GunForms.IndexOf(loadout, GameSettings.StartingGun, DefaultSlot);

    public override void Despawned(NetworkRunner runner, bool hasState)
    {
        // Killed (or gone) with a grenade in the hand: it drops where they were, still counting down
        if (hasState && HasStateAuthority && CookTimer.IsRunning && Manager.Instance != null && !Manager.Instance.Ending)
        {
            float left = CookTimer.RemainingTime(runner) ?? 0f;
            Manager.Instance.ThrowGrenade(cookOwner, cookActor, cookBody, GrenadesThrown, transform.position + Vector3.up * 0.3f, Vector3.zero, left, player);
        }

        StopAllCoroutines();
        HideHitmark();
    }

    public override void FixedUpdateNetwork()
    {
        SimulateWeapon();
        Manager session = Manager.Instance;
        if (HasStateAuthority && Runner.IsForward && Object != null && Object.IsValid && player != null &&
            session != null && session.RecordsWeaponBalance && !player.IsDead && !Unarmed && CurrentGun != null)
        {
            int age = Runner.Tick.Raw - combatTick;
            if (combatForm != CurrentGun || age < 0 || age * Runner.DeltaTime >= 2f) combatForm = null;
            session.RecordFormTime(CurrentGun.gunName, player.IsBot, GunReady, combatForm != null);
        }
        else if (HasStateAuthority && Runner.IsForward) combatForm = null;
        if (HasStateAuthority && Runner.IsForward && player != null && Object != null && Object.IsValid
            && (Manager.Instance == null || !Manager.Instance.IsCoop))
            player.ReplayHistory.RecordActions(Runner.Tick.Raw, isAiming, CookProgress, ThrowProgress);
    }

    private void SimulateWeapon()
    {
        // Killed earlier in this same tick, the gun still fires its shot: a trade (Player.TakeDamage)
        if (player.IsDead && !player.DiedThisTick) return;
        // Outbreak's downed drone fights on from the floor: the pistol form only, no sights, grenades,
        // grabs or cell swaps (SimulateDowned)
        bool downed = player.IsDowned;
        if (downed)
        {
            Aiming = false;
            AimStartTick = 0;
            BurstLeft = 0;
            ReloadQueued = false;
            CookTimer = TickTimer.None;
            ThrowTimer = TickTimer.None;
        }
        if (!player.ReadInput(out PlayerInputData input)) return;

        // Guns stay quiet during deployment and after the match.
        Manager manager = Manager.Instance;
        if (manager != null && (manager.Deploying || manager.Ending || manager.CoopMigrationPaused))
        {
            Aiming = false;
            AimStartTick = 0;
            BurstLeft = 0;
            return;
        }

        NetworkButtons pressed = input.Buttons.GetPressed(PreviousButtons);
        PreviousButtons = input.Buttons;

        // Reviving a teammate (holding Snatch over them): the gun stays down
        bool reviving = !downed && player.IsReviving(input);
        Aiming = input.Buttons.IsSet(InputButton.Aim) && !downed && !reviving;

        // Changing form (GunTransform.Decide): the input carries the form wanted, every tick. It cancels
        // a cell swap, burst or remembered click in progress and takes morphTime, during which the gun
        // can't fire or aim; the fire cooldown keeps running, so changing form never skips it. Only the
        // automatic starting pick, straight after spawning, is taken instantly.
        int slot = input.WeaponSlot - 1;
        bool startingRequest = input.Buttons.IsSet(InputButton.StartingForm);
        // Gun Game: the ladder decides the form, not the player
        Manager gunGame = Manager.Instance;
        if (gunGame != null && gunGame.IsGunGame)
        {
            slot = gunGame.GunGameSlot(player.ActorId, loadout, Equipped);
            startingRequest = false;
        }
        // Downed: the gun turns into the pistol; once revived, the form the player wants comes back
        if (downed)
        {
            slot = GunForms.IndexOf(loadout, CoopRules.DownedForm, Equipped);
            startingRequest = false;
        }
        bool windowOpen = StartingFormWindow.IsRunning && !StartingFormWindow.Expired(Runner);
        GunTransform.Change change = GunTransform.Decide(slot, Equipped, loadout.Length, startingRequest, HasChangedForm, ShotCount, windowOpen);
        if (change != GunTransform.Change.None)
        {
            HasChangedForm = true;
            PreviousForm = Equipped;
            Equipped = slot;
            ReloadTimer = TickTimer.None;
            ReloadQueued = false;
            BurstLeft = 0;
            FireQueue = TickTimer.None;
            MorphTimer = change == GunTransform.Change.Instant ? TickTimer.None : TickTimer.CreateFromSeconds(Runner, MorphSeconds);
            if (HasStateAuthority && change != GunTransform.Change.Instant && manager != null && CurrentGun != null)
                manager.RecordFormSwitch(CurrentGun.gunName, player.IsBot);
            // Outbreak's Adaptive Core: a form change (not the automatic starting pick) restores energy
            float adaptive = change == GunTransform.Change.Instant ? 0f : CoopRules.AdaptiveEnergy(CoopUpgrades);
            if (adaptive > 0f) Energy = Mathf.Min(MaxEnergyNow, Energy + MaxEnergyNow * adaptive);
        }
        if (MorphTimer.Expired(Runner)) MorphTimer = TickTimer.None;
        if (ThrowTimer.Expired(Runner)) ThrowTimer = TickTimer.None;

        Gun gun = loadout[Equipped];

        if (ReloadTimer.Expired(Runner))
        {
            ReloadTimer = TickTimer.None;
            Energy = MaxEnergyNow;
            if (HasInputAuthority && Runner.IsForward) MobileHaptics.Reload();
        }

        // The gun steadies while the sights are up; swapping the cell or changing form lowers them
        bool sightsUp = Aiming && !ReloadTimer.IsRunning && !MorphTimer.IsRunning;
        if (!sightsUp) AimStartTick = 0;
        else if (AimStartTick == 0) AimStartTick = Runner.Tick.Raw;

        // The energy refills by itself a little after the last shot
        if (!ReloadTimer.IsRunning && Energy < MaxEnergyNow && RegenDelay.ExpiredOrNotRunning(Runner))
        {
            Energy = GunEnergy.Regenerate(Energy, MaxEnergyNow, regenRate, Runner.DeltaTime);
        }

        // A thrown grenade comes back once it has recharged
        if (GrenadeRecharge.Expired(Runner))
        {
            GrenadeRecharge = TickTimer.None;
            if (Grenades < PlasmaGrenadeRules.MaxCarried) Grenades++;
            if (Grenades < PlasmaGrenadeRules.MaxCarried) GrenadeRecharge = TickTimer.CreateFromSeconds(Runner, GrenadeRechargeTime);
        }

        if (downed)
        {
            SimulateDowned(gun, input, pressed);
            return;
        }
        if (reviving)
        {
            BurstLeft = 0;
            FireQueue = TickTimer.None;
            if (CookTimer.IsRunning)
            {
                // A grenade already cooking is thrown as the hands go to the teammate
                float fuse = CookTimer.RemainingTime(Runner) ?? PlasmaGrenadeRules.FreeFuse;
                CookTimer = TickTimer.None;
                ThrowGrenade(input, fuse);
            }
            return;
        }

        // A grenade in the hand: thrown when the button is let go, or it goes off in the hand if held
        // for the whole fuse
        if (CookTimer.IsRunning)
        {
            if (CookTimer.Expired(Runner))
            {
                CookTimer = TickTimer.None;
                GrenadeGoesOffInHand(input);
            }
            else if (!input.Buttons.IsSet(InputButton.Grenade))
            {
                float left = CookTimer.RemainingTime(Runner) ?? PlasmaGrenadeRules.FreeFuse;
                CookTimer = TickTimer.None;
                ThrowGrenade(input, left);
            }
            return;
        }

        // A grab with the free hand, whatever the gun is doing (Snatch)
        if (pressed.IsSet(InputButton.Snatch) && SnatchCooldown.ExpiredOrNotRunning(Runner)
            && !(manager != null && manager.IsCoop && player.HasDownedAllyInRange()))
        {
            SnatchCooldown = TickTimer.CreateFromSeconds(Runner, SnatchRules.Cooldown);
            Snatch(input);
        }

        // Gun Game's last step: no gun, only the free hand (the gun is hidden in Update)
        if (Unarmed)
        {
            Aiming = false;
            AimStartTick = 0;
            BurstLeft = 0;
            FireQueue = TickTimer.None;
            ReloadQueued = false;
            return;
        }

        if (BurstLeft > 0)
        {
            // The rest of a burst fires on its own, one shot every fireRate seconds
            if (BurstTimer.ExpiredOrNotRunning(Runner))
            {
                if (GunEnergy.CanFire(Energy, gun.energyPerShot)) FireBurstShot(gun, input);
                else BurstLeft = 0;
            }
        }
        else if (GunReady)
        {
            if (pressed.IsSet(InputButton.Grenade) && Grenades > 0)
            {
                StartCooking();
                return;
            }

            // The cell swap key was pressed while the gun was changing form: swap now
            if (ReloadQueued)
            {
                ReloadQueued = false;
                StartReload();
                if (ReloadTimer.IsRunning) return;
            }

            bool fireInput;
            if (gun.burst == 1) fireInput = input.Buttons.IsSet(InputButton.Fire);
            else
            {
                // A click while the gun is still cooling down is remembered for a moment, so clicking
                // a touch early (as everyone does at speed) still fires on the first tick it can
                bool click = pressed.IsSet(InputButton.Fire);
                if (click && !FireCooldown.ExpiredOrNotRunning(Runner)) FireQueue = TickTimer.CreateFromSeconds(Runner, ShotRules.FireBufferSeconds);
                fireInput = click || (FireQueue.IsRunning && !FireQueue.Expired(Runner));
            }

            if (fireInput && FireCooldown.ExpiredOrNotRunning(Runner))
            {
                FireQueue = TickTimer.None;
                if (!GunEnergy.CanFire(Energy, gun.energyPerShot))
                {
                    // Swap the cell, unless the refill is about to cover the shot: then a click waits
                    // for it (held fire just keeps trying)
                    if (ShouldSwapForShot(gun)) StartReload();
                    else if (gun.burst != 1) FireQueue = TickTimer.CreateFromSeconds(Runner, autoSwapPatience + Runner.DeltaTime);
                    // A click on an empty gun waiting for its refill: an empty click for the shooter
                    if (pressed.IsSet(InputButton.Fire) && HasInputAuthority && Runner.IsForward)
                    {
                        GameSfx.Play2D(GameSfx.DryFire, 0.08f);
                        // and a small twitch of the gun (Sway and the position elasticity bring it back)
                        if (currentWeapon != null)
                        {
                            currentWeapon.transform.Rotate(1.2f, 0f, 0.8f);
                            currentWeapon.transform.position += currentWeapon.transform.forward * 0.01f;
                        }
                    }
                }
                else if (gun.burst == 2)
                {
                    BurstLeft = Mathf.Max(1, gun.burstCount);
                    FireBurstShot(gun, input);
                }
                else
                {
                    Fire(input);
                }
            }

            if (pressed.IsSet(InputButton.Reload))
            {
                StartReload();
            }
        }
        else
        {
            // The gun is held up (changing form, swapping the cell or throwing). A semi-automatic click
            // near the end is remembered and fires the moment it's free, as with the cooldown (a held
            // automatic trigger just fires then anyway). The cell swap key during a change of form
            // swaps once it's done.
            if (gun.burst != 1 && pressed.IsSet(InputButton.Fire) && !ThrowTimer.IsRunning)
                FireQueue = TickTimer.CreateFromSeconds(Runner, ShotRules.FireBufferSeconds);
            if (pressed.IsSet(InputButton.Reload) && MorphTimer.IsRunning) ReloadQueued = true;
        }
    }

    // Downed (Outbreak): single pistol shots from the floor, at half the fire rate; an empty gun waits
    // for its refill (no cell swap). Spread and damage are scaled in CurrentBloom and Fire.
    private void SimulateDowned(Gun gun, PlayerInputData input, NetworkButtons pressed)
    {
        bool click = pressed.IsSet(InputButton.Fire);
        if (click && !FireCooldown.ExpiredOrNotRunning(Runner)) FireQueue = TickTimer.CreateFromSeconds(Runner, ShotRules.FireBufferSeconds);
        bool fireInput = click || (FireQueue.IsRunning && !FireQueue.Expired(Runner)) || (gun.burst == 1 && input.Buttons.IsSet(InputButton.Fire));
        if (!GunReady || !fireInput || !FireCooldown.ExpiredOrNotRunning(Runner) || !GunEnergy.CanFire(Energy, gun.energyPerShot)) return;
        FireQueue = TickTimer.None;
        Fire(input);
        FireCooldown = TickTimer.CreateFromSeconds(Runner, gun.fireRate * CoopRules.DownedFireRateScale);
    }

    // Nothing holds the gun this tick: not changing form, swapping the cell, throwing or cooking a
    // grenade (expired timers are cleared earlier in the tick). Every shot checks it (GunTransform.CanFire).
    bool GunReady => GunTransform.CanFire(MorphTimer.IsRunning, ReloadTimer.IsRunning, ThrowTimer.IsRunning, CookTimer.IsRunning, Equipped, loadout.Length);

    // Presentation only: gun model position and aiming
    void Update()
    {
        UpdateMuzzleFlash();
        if (Object == null || !Object.IsValid || currentWeapon == null) return;

        // Reloading is animated by DroneHands: the gun stays out and its energy cell is swapped

        bool unarmed = Unarmed;
        ShowUnarmed(unarmed);
        if (HasInputAuthority && !Pause.paused) Aim(isAiming);
        // The sights stay on where shots go: the sway fades out as they come up
        if (currentSway != null)
            currentSway.Steadiness = HasInputAuthority && player != null ? AimSteadiness(CurrentGun, player.SightBlend, aimingSwayMultiplier) : 0f;
        if (HasInputAuthority)
        {
            bool locked = MorphProgress >= 0f || unarmed;
            float crosshairTarget = locked ? LockedCrosshairAlpha :
                1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.12f, .82f, sightPose));
            Gun shown = ShownGun;
            bool ironSights = !locked && shown != null && shown.scopeViewmodelFov <= 0f;
            float step = Time.deltaTime * 6f;
            float dotTarget = ironSights ? Mathf.Max(.85f, crosshairTarget) : crosshairTarget;
            SetCrosshairAlpha(Mathf.MoveTowards(crosshairAlpha, crosshairTarget, step),
                Mathf.MoveTowards(dotAlpha, dotTarget, step));
            // The spread ticks round the dot follow the gun's current spread
            HudFeedback.SetSpread(CurrentBloom(), crosshairAlpha);
        }

        if (modelStroke != Vector3.zero && LastShotTime >= 0f)
            RecoverModel(currentWeapon.transform, loadout[shownIndex], ref modelStroke, Time.time - LastShotTime);
    }
    // Unarmed (Gun Game's last step): the gun and its floating pieces stop drawing; the hand orbs stay,
    // free to grab (DroneHands raises them empty). Applied every frame while unarmed, so parts made later
    // (the scope reticle's glow, a rebuilt gun model) are hidden too.
    private bool shownUnarmed;
    private readonly List<Renderer> unarmedRenderers = new List<Renderer>();
    void ShowUnarmed(bool unarmed)
    {
        if (!unarmed && !shownUnarmed) return;
        shownUnarmed = unarmed;
        currentWeapon.GetComponentsInChildren(true, unarmedRenderers);
        foreach (Renderer r in unarmedRenderers) r.forceRenderingOff = unarmed;
        GunSatellites pieces = GetComponentInChildren<GunSatellites>(true);
        if (pieces != null)
        {
            pieces.GetComponentsInChildren(true, unarmedRenderers);
            foreach (Renderer r in unarmedRenderers) r.forceRenderingOff = unarmed;
        }
        unarmedRenderers.Clear();
    }
    #endregion

    #region Public Methods

    // How steady aiming down the sights has made the gun, 0 (not aiming, or just raised) to 1 (as
    // accurate as aiming gets). The tick the sights go up counts as 0, so aiming and firing together
    // fires with the hip spread. Bots wait for 1 before a scoped shot.
    public float AimProgress
    {
        get
        {
            if (Object == null || !Object.IsValid || AimStartTick == 0) return 0f;
            Gun gun = CurrentGun;
            if (gun == null) return 0f;
            int ticks = Mathf.Max(0, Runner.Tick.Raw - AimStartTick);
            return ShotRules.AimProgress(ticks * Runner.DeltaTime, gun.adsTime);
        }
    }

    // How far through a change of form this gun is, 0 to 1, or -1 when it isn't changing form. The
    // crosshair fades while it is: the gun can't fire.
    public float MorphProgress
    {
        get
        {
            if (Object == null || !Object.IsValid || !MorphTimer.IsRunning || MorphTimer.Expired(Runner)) return -1f;
            return GunTransform.Progress(MorphTimer.RemainingTime(Runner), MorphSeconds);
        }
    }

    // How full the energy is, 0 to 1 (bots use it to decide when to swap the cell)
    public float EnergyFraction => Object != null && Object.IsValid && MaxEnergyNow > 0f ? Energy / MaxEnergyNow : 1f;

    // The shooting range hands a thrown grenade back quickly, so its grenade drill keeps moving
    private float GrenadeRechargeTime => PlasmaGrenadeRules.RechargeTime * CoopRules.GrenadeRechargeScale(CoopUpgrades)
        * (Manager.Instance != null && Manager.Instance.InRange ? 0.1f : 1f);
    // Plasma grenades carried
    public int GrenadeCount => Object != null && Object.IsValid ? Grenades : 0;
    // Gun Game: past the last form, the player has no gun and can only snatch (GunGameRules.Unarmed)
    public bool Unarmed => player != null && Manager.Instance != null && Manager.Instance.GunGameUnarmed(player.ActorId);

    // A snatch or shove can be tried now (bots)
    internal bool TouchEmpty => Object != null && Object.IsValid && CurrentGun != null &&
        !GunEnergy.CanFire(Energy, CurrentGun.energyPerShot);
    internal bool TouchCanAim => Object != null && Object.IsValid && CurrentGun != null && GunReady && !Unarmed;
    internal bool TouchFireReady => TouchCanAim && !TouchEmpty && BurstLeft == 0 && FireCooldown.ExpiredOrNotRunning(Runner);
    internal bool TouchNeedsCell => TouchCanAim && BurstLeft == 0 && TouchEmpty && ShouldSwapForShot(CurrentGun);

    // Touch auto-fire waits for a useful spread. Manual fire never goes through this gate.
    internal bool TouchInRange(float distance)
    {
        Gun gun = CurrentGun;
        if (gun == null || distance <= 0f) return false;
        if (gun.pellets > 1) return distance <= Mathf.Clamp(gun.falloffEnd, 8f, 16f);
        return gun.scopeFov > 0f || gun.minDamageMultiplier >= 1f || distance <= Mathf.Max(12f, gun.falloffEnd);
    }

    internal bool TouchAccurate(float distance)
    {
        Gun gun = CurrentGun;
        if (gun.scopeFov > 0f && distance > 7f && AimProgress < .9f) return false;
        // PelletDirection adds bloom to a forward vector of length 1000.
        float radius = distance * CurrentBloom() / 1000f;
        return radius <= (gun.pellets > 1 ? 1.6f : gun.burst == 1 ? .65f : .45f);
    }

    private bool ShouldSwapForShot(Gun gun)
    {
        float untilRegen = RegenDelay.ExpiredOrNotRunning(Runner) ? 0f : RegenDelay.RemainingTime(Runner) ?? 0f;
        return GunEnergy.ShouldSwapCell(Energy, gun.energyPerShot, regenRate, untilRegen, autoSwapPatience);
    }

    public bool SnatchReady => Object != null && Object.IsValid && SnatchCooldown.ExpiredOrNotRunning(Runner);

    // How far the next grenade has recharged, 0 to 1 (1 when there's nothing recharging)
    public float GrenadeRechargeProgress => Object != null && Object.IsValid && GrenadeRecharge.IsRunning
        ? PlasmaGrenadeRules.RechargeProgress((GrenadeRecharge.RemainingTime(Runner) ?? 0f) * PlasmaGrenadeRules.RechargeTime / GrenadeRechargeTime) : 1f;

    // Seconds until the next grenade is back (0 when there's nothing recharging)
    public float GrenadeRechargeSeconds => Object != null && Object.IsValid && GrenadeRecharge.IsRunning
        ? GrenadeRecharge.RemainingTime(Runner) ?? 0f : 0f;

    // Host only: a grenade this player threw hurt someone. Hit marker and sound, like a shot.
    public void ConfirmHit(bool killed)
    {
        if (Object == null || !Object.IsValid) return;
        // A grenade blast lands hard
        RPC_HitConfirm(false, killed, 200, false);
    }

    // Every frame for the local player: the shots left, the energy meter and what the gun is busy with
    // (HudFeedback draws them), and the grenade
    public void RefreshAmmo(Text text)
    {
        if (Object == null || !Object.IsValid) return;
        Gun gun = CurrentGun;
        if (gun == null) return;
        // The form strip: in Gun Game the ladder picks the form, so the others show as unavailable
        Manager match = Manager.Instance;
        HudFeedback.SyncWeapon(loadout, match == null || !match.IsGunGame, EquippedIndex);
        HudFeedback.SetGunState(text, Energy, MaxEnergyNow, gun.energyPerShot, ReloadProgress, MorphProgress);
        RefreshGrenadeIndicator();
    }

    // How fast the player can move with the current gun, relative to normal
    public float MoveSpeedMultiplier()
    {
        if (loadout == null || loadout.Length == 0) return 1f;
        Gun gun = loadout[Equipped];
        return gun.moveSpeedMultiplier * (Aiming ? gun.aimMoveSpeedMultiplier : 1f);
    }
    #endregion

    #region Simulation

    // Swaps the energy cell for a full one (it refills when the swap is done)
    void StartReload()
    {
        if (ReloadTimer.IsRunning || MorphTimer.IsRunning || Energy >= MaxEnergyNow) return;

        ReloadTimer = TickTimer.CreateFromSeconds(Runner, CellSwapTime);

        // Everyone nearby hears the swap: the player straight away, others through the host
        if (Runner.IsForward)
        {
            if (HasInputAuthority) PlayReloadSound(CellSwapTime);
            if (HasStateAuthority) RPC_ReloadSound(CellSwapTime);
        }
    }

    void FireBurstShot(Gun gun, PlayerInputData input)
    {
        Fire(input);
        // (Fire stops the burst itself if the gun was held up)
        BurstLeft = Mathf.Max(0, BurstLeft - 1);
        BurstTimer = BurstLeft > 0 ? TickTimer.CreateFromSeconds(Runner, gun.fireRate) : TickTimer.None;
    }

    // Who's cooking the grenade in the hand, kept on the host for when the body is despawned mid-cook
    // (its networked identity may already be gone by then)
    PlayerRef cookOwner;
    int cookActor, cookBody;

    // The grenade button went down: a grenade comes out and its fuse starts burning. It's thrown when
    // the button is let go, so holding it "cooks" it.
    void StartCooking()
    {
        Grenades--;
        GrenadesThrown++;
        if (!GrenadeRecharge.IsRunning) GrenadeRecharge = TickTimer.CreateFromSeconds(Runner, GrenadeRechargeTime);
        BurstLeft = 0;
        CookTimer = TickTimer.CreateFromSeconds(Runner, PlasmaGrenadeRules.FreeFuse);
        // Pulling a grenade gives up spawn protection, like shooting
        player.EndSpawnProtection();

        if (HasStateAuthority)
        {
            cookOwner = player.Owner;
            cookActor = player.ActorId;
            cookBody = (int)Object.Id.Raw;
        }
    }

    // Throws the plasma grenade in the hand, in an arc along the view, with 'fuse' seconds left. The
    // host flies it and decides what it sticks to (Manager.Grenades); the thrower's own game shows it
    // straight away.
    void ThrowGrenade(PlayerInputData input, float fuse)
    {
        ThrowTimer = TickTimer.CreateFromSeconds(Runner, PlasmaGrenadeRules.ThrowTime);

        if (!Runner.IsForward || Manager.Instance == null) return;

        Quaternion view = Quaternion.Euler(-input.Pitch, input.Yaw, 0f);
        Vector3 hand = HandPosition(view);
        Vector3 velocity = PlasmaGrenadeRules.ThrowVelocity(view * Vector3.forward, player.CurrentVelocity);
        int body = (int)Object.Id.Raw;

        if (HasStateAuthority) Manager.Instance.ThrowGrenade(player.Owner, player.ActorId, body, GrenadesThrown, hand, velocity, fuse, player);
        else if (HasInputAuthority) Manager.Instance.PredictGrenade(body, GrenadesThrown, player.ActorId, hand, velocity, fuse);
    }

    // Held for the whole fuse: it goes off in the hand. Host only.
    void GrenadeGoesOffInHand(PlayerInputData input)
    {
        if (!Runner.IsForward || !HasStateAuthority || Manager.Instance == null) return;
        Vector3 hand = HandPosition(Quaternion.Euler(-input.Pitch, input.Yaw, 0f));
        Manager.Instance.GrenadeOffInHand(player, (int)Object.Id.Raw, GrenadesThrown, hand);
    }

    // Where a grenade leaves the left hand: a little below and in front of the eyes, or the eyes
    // themselves if that's inside a wall
    Vector3 HandPosition(Quaternion view)
    {
        Vector3 eye = player.EyePosition;
        Vector3 hand = eye + view * new Vector3(-0.25f, -0.2f, 0.45f);
        if (Physics.Linecast(eye, hand, PlasmaGrenade.WorldMask, QueryTriggerInteraction.Ignore)) hand = eye;
        return hand;
    }

    // How far the grenade in the hand has cooked, 0 (just pulled) to 1 (going off), or -1 when no
    // grenade is held. For the hand-orb holding it (DroneHands) and the HUD.
    public float CookProgress
    {
        get
        {
            if (Object == null || !Object.IsValid || !CookTimer.IsRunning) return -1f;
            float? remaining = CookTimer.RemainingTime(Runner);
            if (remaining == null) return -1f;
            return PlasmaGrenadeRules.FuseProgress(remaining.Value);
        }
    }

    // How far through a grenade throw this player is (0 to 1), or -1 when not throwing. For the
    // hand-orb's throwing swing (DroneHands).
    public float ThrowProgress
    {
        get
        {
            if (Object == null || !Object.IsValid || !ThrowTimer.IsRunning) return -1f;
            float? remaining = ThrowTimer.RemainingTime(Runner);
            if (remaining == null) return -1f;
            return Mathf.Clamp01(1f - remaining.Value / PlasmaGrenadeRules.ThrowTime);
        }
    }

    float CurrentBloom()
    {
        Gun gun = loadout[Equipped];
        // Aiming tightens the spread over the gun's adsTime, not instantly
        float bloom = ShotRules.AimedBloom(gun.bloom, gun.aimBloomDivisor, AimProgress);
        if (player != null && player.IsDowned) bloom *= CoopRules.DownedBloomScale;

        // Less accurate while moving, and much less while in the air
        if (player != null)
        {
            bloom *= Mathf.Lerp(1f, gun.movingBloomMultiplier, player.MoveSpeedRatio);
            if (!player.IsGrounded) bloom *= gun.AirborneBloom(airborneBloomMultiplier);
        }
        return bloom;
    }

    // Balance only. Approximate intent from the current host pose, never from a pellet or a rewind.
    // Test one sight line at most. An obscured best candidate leaves the sample unclassified.
    private Player BalanceTarget(Manager manager, Vector3 origin, Vector3 forward, out float metres)
    {
        Player best = null;
        Vector3 point = default;
        metres = 0f;
        float bestError = float.PositiveInfinity;
        foreach (Player other in Player.All)
        {
            if (other == null || other == player || other.Object == null || !other.Object.IsValid ||
                other.Runner != Runner || other.IsDead || other.IsProtected ||
                !manager.AreEnemies(player.ActorId, other.ActorId)) continue;
            Vector3 centre = other.EyePosition - Vector3.up * .45f;
            Vector3 delta = centre - origin;
            float depth = Vector3.Dot(delta, forward);
            if (depth <= 0f) continue;
            float lateralSq = (delta - depth * forward).sqrMagnitude;
            float allowance = .45f + .07f * depth; // body radius plus roughly four degrees
            if (lateralSq > allowance * allowance) continue;
            float error = lateralSq / (depth * depth);
            if (error > bestError || (error == bestError && delta.sqrMagnitude >= metres * metres)) continue;
            best = other;
            bestError = error;
            point = centre;
            metres = delta.magnitude;
        }
        if (best == null || Physics.Linecast(origin, point, Player.WorldMask & ~(1 << Layers.Glass),
            QueryTriggerInteraction.Ignore)) return null;
        return best;
    }

    // One shot. Runs on the host (which decides hits and damage) and is predicted on the shooter's
    // own game (ammo, cooldown, tracer and sound without waiting for the host).
    // A shotgun fires several pellets; the ones that hit the same player add up into one hit, which is
    // a cap shot when at least half of its damage came from pellets that hit the head.
    void Fire(PlayerInputData input)
    {
        // Never while the gun is held up, whichever way the shot was asked for (a burst included)
        if (!GunReady)
        {
            BurstLeft = 0;
            return;
        }
        Gun gun = loadout[Equipped];

        Energy = Mathf.Max(0f, Energy - gun.energyPerShot);
        RegenDelay = TickTimer.CreateFromSeconds(Runner, regenDelay);
        FireCooldown = TickTimer.CreateFromSeconds(Runner, gun.fireRate);
        ShotCount++;
        if (HasStateAuthority && Runner.IsForward)
            MinimapReveal = TickTimer.CreateFromSeconds(Runner, 3f);

        // Shooting gives up spawn protection
        player.EndSpawnProtection();

        // Re-running a tick to correct a prediction: the shot's state (cooldown, energy, count) is
        // set above, and its hits, damage and effects only ever happen the first time, so the
        // raycasts below would be wasted. The host never re-runs ticks.
        if (!Runner.IsForward) return;

        Vector3 origin = player.EyePosition;
        Quaternion view = Quaternion.Euler(-input.Pitch, input.Yaw, 0f);
        float spread = CurrentBloom();
        int pellets = Mathf.Max(1, gun.pellets);
        bool dealDamage = HasStateAuthority && Runner.IsForward;
        Manager shotManager = Manager.Instance;
        bool traceCombat = dealDamage && !player.IsBot && shotManager != null && shotManager.TryTraceLobbyCombat(player.ActorId, false);
        int contactCount = 0, worldCount = 0, friendlyCount = 0, unresolvedCount = 0;
        int selfFallbacks = 0;
        long fallbackTicks = 0;
        bool recordReplay = dealDamage && Manager.Instance != null && !Manager.Instance.IsCoop && !Manager.Instance.InRange;
        if (recordReplay)
            player.ReplayHistory.RecordTrigger(Runner.Tick.Raw, origin, lineRend != null ? player.UntuckedGunPoint(lineRend.transform.position) : origin,
                input.Pitch, input.Yaw, isAiming);

        // Scenery is hit with normal physics; players with their hitboxes, rewound to where they were
        // on the shooter's screen. Player bodies' own colliders are left out.
        int mask = (canBeShot.value & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer))) | (1 << Layers.Hitbox);
        HitOptions options = HitOptions.IncludePhysX | HitOptions.SubtickAccuracy;

        pelletHits.Clear();
        // The shooter's own count for the results screen (once per shot, not on resimulation)
        if (Runner.IsForward && HasInputAuthority && Manager.Instance != null && Manager.Instance.CountsForSummary) Manager.Summary.Shot();
        // The same random spread on every machine, from the shot and pellet number. A shotgun's ring of
        // pellets is turned differently every blast.
        bool sniper = pellets == 1 && WeaponMastery.Slot(gun.gunName) == 3;
        int shotSeed = ShotCount * 7919 + (int)Object.Id.Raw * 104729;
        for (int p = 0; p < pellets; p++)
        {
            Vector3 bloom = PelletDirection(view, spread, shotSeed, p, pellets);
            if (sniper)
            {
                contactCount = TraceSniper(gun, origin, bloom, mask, options, shotManager, dealDamage,
                    recordReplay, ref friendlyCount, ref worldCount);
                continue;
            }

            Vector3 endPoint = origin + bloom * 1000f;
            Vector3 hitNormal = Vector3.zero;
            ShotEffects.Surface surface = ShotEffects.Surface.Default;
            bool hitWorld = false;
            float hitDistance = 1000f;

            LagCompensatedHit hit;
            bool shield = false;
            bool hitSomething = player.IsBot
                ? BotRaycast(origin, bloom, mask, out hit)
                : HumanRaycast(origin, bloom, mask, options, traceCombat, out hit, ref selfFallbacks, ref fallbackTicks);
            if (hitSomething)
            {
                endPoint = hit.Point;
                hitNormal = hit.Normal;
                hitDistance = hit.Distance;

                // One lookup per contact. The lag-compensated root identifies the actual body.
                var hitRoot = hit.Hitbox != null ? hit.Hitbox.Root : null;
                IDamageTarget target = hitRoot != null ? hitRoot.GetComponent<IDamageTarget>() : null;
                Player survivor = target as Player;
                shield = survivor != null && survivor.IsProtected;
                if (target != null)
                {
                    // No friendly fire: teammates are hit like scenery, minus the bullet hole
                    bool friendly = survivor != null && (survivor == player ||
                        (shotManager != null && !shotManager.AreEnemies(player.ActorId, survivor.ActorId)));
                    contactCount++;
                    if (friendly)
                    {
                        friendlyCount++;
                        if (dealDamage && !player.IsBot && shotManager != null &&
                            shotManager.TryTraceLobbyCombat(player.ActorId, true))
                            Debug.LogWarning($"FFA combat: rejected contact shooter={player.ActorId}/{player.Owner.RawEncoded} target={survivor.ActorId}/{survivor.Owner.RawEncoded} sameBody={survivor == player} mode={shotManager.mode}");
                    }
                    if (!friendly && dealDamage)
                    {
                        bool headshot = IsHead(hit.Hitbox.transform, hit.Hitbox.Root.transform);
                        KillReplayClip.Pose? replayVictim = player.IsBot || survivor == null ? null : survivor.ReplayPoseAtHit(hit);
                        int damage = gun.DamageAt(hit.Distance, headshot);
                        if (player.IsDowned) damage = Mathf.Max(1, Mathf.RoundToInt(damage * CoopRules.DownedDamageScale));
                        AddPelletHit(target, damage, headshot, bloom, hit.Point, replayVictim);
                    }
                }
                else
                {
                    hitWorld = true;
                    worldCount++;
                    if (hit.Hitbox != null) unresolvedCount++;
                    surface = ShotEffects.SurfaceAt(hit.Collider, endPoint);
                }
            }

            if (recordReplay)
            {
                var kind = !hitSomething ? KillReplayClip.ContactKind.Miss : !hitWorld ? KillReplayClip.ContactKind.Drone :
                    BoundaryField.ContainsPoint(endPoint) ? KillReplayClip.ContactKind.Field : KillReplayClip.ContactKind.Scenery;
                player.ReplayHistory.RecordShot(Runner.Tick.Raw, Equipped, endPoint, surface, hitNormal, kind, p > 0);
            }

            // Shots go through glass (it isn't in canBeShot), but crack or shatter the panes on the way
            if (dealDamage) OfficeGlass.Shoot(origin, bloom, hitDistance);

            // Sound, muzzle flash and gun kick once per shot; a tracer for every pellet. The shooter's
            // own game draws its prediction, the host its real result; everyone else gets RPC_Shot.
            if (HasInputAuthority || HasStateAuthority) PlayShotEffects(endPoint, shield ? -bloom : hitNormal, hitWorld, p == 0, gun, surface, shield);
        }
        if (HasStateAuthority && !sniper) RPC_Shot((byte)Equipped, shotSeed, input.Pitch, input.Yaw, spread);

        // Optional PvP balance telemetry: one trigger, including misses, counted on the host only.
        Manager balanceManager = dealDamage ? Manager.Instance : null;
        bool trackBalance = balanceManager != null && balanceManager.RecordsWeaponBalance;
        float estimatedRange = 0f;
        Player candidate = trackBalance ? BalanceTarget(balanceManager, origin, view * Vector3.forward, out estimatedRange) : null;
        bool candidateHit = false;
        int balanceDamage = 0, balanceKills = 0, balanceContacts = 0;
        float balanceDistance = 0f;
        int sniperKills = 0, sniperCaps = 0;
        bool sniperHit = false, sniperHead = false, sniperShield = false;
        byte sniperWeight = 0;
        foreach (PelletHit h in pelletHits)
        {
            if (h.target == null || h.target.IsDead) continue;
            bool wasProtected = h.target.IsProtected;
            if (wasProtected && recordReplay)
                Manager.Instance.RecordReplayFx(KillReplayClip.FxShield, player.ActorId, h.point, h.direction, Runner.Tick.Raw);
            // A cap shot when the head took at least half of this shot's damage (see ShotRules.IsCapshot)
            bool capshot = ShotRules.IsCapshot(h.headDamage, h.damage);
            Vector3 offset = h.point - h.target.CombatTransform.position;
            // Read before the hit: a killed infected is despawned inside TakeDamage
            int targetMaxHealth = h.target.CombatMaxHealth;
            Player victim = h.target as Player;
            Gun defendingForm = trackBalance && victim != null && victim.OwnWeapon != null && !victim.OwnWeapon.Unarmed
                ? victim.OwnWeapon.CurrentGun : null;
            int healthBefore = victim != null ? victim.Health : 0;
            int applied = 0;
            string rejection = null;
            bool killed;
            if (victim != null)
            {
                killed = victim.TakeDamageReported(h.damage, player.Owner, gun.gunName, capshot, h.direction, offset,
                    null, new Vector3(input.Pitch, input.Yaw, 0f), origin, h.replayVictim, out applied, out rejection);
                if (traceCombat || (!player.IsBot && applied == 0 && !wasProtected && shotManager != null &&
                    shotManager.TryTraceLobbyCombat(player.ActorId, true)))
                    Debug.Log($"FFA combat: shooter={player.ActorId}/{player.Owner.RawEncoded} target={victim.ActorId}/{victim.Owner.RawEncoded} mode={shotManager.mode} hp={healthBefore}->{victim.Health} applied={applied} reason={rejection ?? "accepted"} killed={killed}");
            }
            else killed = h.target.TakeDamage(h.damage, player.Owner, gun.gunName, capshot, h.direction, offset);
            if (trackBalance && victim != null && !wasProtected)
            {
                if (applied > 0)
                {
                    if (victim == candidate) candidateHit = true;
                    balanceDamage += applied;
                    balanceKills += killed ? 1 : 0;
                    balanceContacts++;
                    float metres = Vector3.Distance(origin, h.point);
                    balanceDistance += metres;
                    balanceManager.RecordFormContact(gun.gunName, player.IsBot, metres, applied, killed, capshot, victim.CleanKillSeconds,
                        healthBefore == targetMaxHealth, defendingForm != null ? defendingForm.gunName : null, victim.IsBot);
                }
            }
            if (sniper)
            {
                if (killed)
                {
                    if (victim != null && sniperKills < sniperDeaths.Length) sniperDeaths[sniperKills] = victim;
                    sniperKills++;
                    if (capshot) sniperCaps++;
                }
                if (wasProtected) sniperShield = true;
                else if (victim == null || applied > 0 || rejection == "range body drill")
                {
                    sniperHit = true;
                    sniperHead |= capshot;
                    byte weight = ShotRules.HitWeightByte(applied > 0 ? applied : h.damage, targetMaxHealth);
                    if (weight > sniperWeight) sniperWeight = weight;
                }
                continue;
            }
            // Bots have no screen. A spawn-protected player gets a shield marker: the shot landed but
            // did nothing, so it doesn't look like a miss.
            if (player.IsBot) continue;
            if (wasProtected) RPC_ShieldHit();
            // How hard the hit landed (its share of the target's health), for the marker and sound
            else if (victim == null || applied > 0 || rejection == "range body drill")
                RPC_HitConfirm(capshot, killed, ShotRules.HitWeightByte(victim != null && applied > 0 ? applied : h.damage, targetMaxHealth), false);
        }
        if (sniper && dealDamage)
        {
            // One accuracy event and one reward group per trigger, even for overlapping deaths.
            Player.CollateralShot group = sniperKills >= 2 && shotManager != null && shotManager.CanGroupCollateral &&
                !shotManager.IsCoop && !shotManager.InRange ? new Player.CollateralShot(sniperKills, sniperCaps) : null;
            for (int i = 0; i < sniperDeaths.Length; i++)
            {
                if (sniperDeaths[i] != null && group != null) sniperDeaths[i].MarkCollateral(group);
                sniperDeaths[i] = null;
            }
            if (!player.IsBot)
            {
                if (sniperHit) RPC_HitConfirm(sniperKills > 0 ? sniperCaps > 0 : sniperHead, sniperKills > 0, sniperWeight, false);
                else if (sniperShield) RPC_ShieldHit();
            }
        }
        if (traceCombat || (dealDamage && !player.IsBot && shotManager != null &&
            (unresolvedCount > 0 ? shotManager.TryTraceLobbyCombat(player.ActorId, true) :
                contactCount == 0 && shotManager.TryTraceLobbyMiss(player.ActorId))))
            Debug.Log($"FFA combat: shooter={player.ActorId}/{player.Owner.RawEncoded} mode={shotManager.mode} tick={Runner.Tick.Raw} pellets={pellets} contacts={contactCount} scenery={worldCount} friendly={friendlyCount} unresolved={unresolvedCount} targets={pelletHits.Count} selfFallbacks={selfFallbacks} sampledFallbackMs={(double)fallbackTicks*1000/System.Diagnostics.Stopwatch.Frequency:F3}");
        if (dealDamage && Runner.IsForward && player.IsLocal && shotManager != null && shotManager.InRange && TouchControls.UsingTouch)
            shotManager.RecordTouchShot(pelletHits.Count > 0);
        pelletHits.Clear();
        if (trackBalance)
        {
            combatForm = gun;
            combatTick = Runner.Tick.Raw;
            balanceManager.RecordWeaponBalance(gun.gunName, player.IsBot, balanceDamage, balanceKills, balanceContacts, balanceDistance,
                isAiming, AimProgress >= 1f, candidate, estimatedRange, candidateHit);
            balanceManager.RecordAwardShot(player.Owner, Equipped, balanceContacts > 0, balanceKills > 0);
        }

        // The shooter's own view: recoil, shake and punch
        if (Runner.IsForward && HasInputAuthority && look != null) KickView(gun);
    }

    // A grab at the nearest enemy within reach in front (SnatchRules), decided by the host with the
    // targets rewound to where the grabber saw them, like shots. From behind it takes their cap, which
    // kills them (Manager.SnatchWeaponName: scores directly in Cap Grab); from anywhere else it's a
    // shove: a little damage and a push away. In the range the target is the drill's (Manager.RangeGrab).
    // The grabber's own game swings at once; RPC_Grab shows everyone the swing and what it found.
    void Snatch(PlayerInputData input)
    {
        // Grabbing gives up spawn protection, like shooting
        player.EndSpawnProtection();
        if (!Runner.IsForward) return;
        if (HasInputAuthority) PlayGrab(DroneHands.GrabKind.Miss, true, Hats.Cap, Color.white, Runner.Tick.Raw);
        Manager manager = Manager.Instance;
        if (!HasStateAuthority || manager == null) return;

        Vector3 eye = player.EyePosition;
        snatchHits.Clear();
        int mask = 1 << Layers.Hitbox;
        // Bots live on the host and need no rewinding; their own hitboxes are skipped below
        if (player.IsBot) Runner.LagCompensation.OverlapSphere(eye, SnatchRules.Reach + 1f, PlayerRef.None, snatchHits, mask, HitOptions.None, true, QueryTriggerInteraction.Ignore);
        else Runner.LagCompensation.OverlapSphere(eye, SnatchRules.Reach + 1f, Object.InputAuthority, snatchHits, mask, HitOptions.None, true, QueryTriggerInteraction.Ignore);

        HitboxRoot own = hitboxRoot;
        if (manager.IsCoop)
        {
            SnatchInfected(input, eye);
            snatchHits.Clear();
            return;
        }
        Player best = null;
        KillReplayClip.Pose bestPose = default;
        float bestDistance = float.MaxValue;
        foreach (LagCompensatedHit hit in snatchHits)
        {
            if (hit.Hitbox == null || hit.Hitbox.Root == own) continue;
            Player target = hit.Hitbox.Root.GetComponent<Player>();
            if (target == null || target == player || target == best || target.IsDead || !manager.AreEnemies(player.ActorId, target.ActorId)) continue;
            KillReplayClip.Pose pose = target.ReplayPoseAtHit(hit);
            if (!SnatchRules.InReach(transform.position, input.Yaw, pose.Position)) continue;
            // Not through a wall or a window frame
            Vector3 targetEye = pose.Position + (target.EyePosition - target.transform.position);
            if (Physics.Linecast(eye, targetEye, Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
            Vector3 flat = pose.Position - transform.position;
            flat.y = 0f;
            if (flat.sqrMagnitude >= bestDistance) continue;
            bestDistance = flat.sqrMagnitude;
            best = target;
            bestPose = pose;
        }
        snatchHits.Clear();
        if (best == null)
        {
            manager.RecordReplayFx(KillReplayClip.FxGrab, player.ActorId, eye, new Vector3((int)DroneHands.GrabKind.Miss, -1, 0), Runner.Tick.Raw);
            RPC_Grab((byte)DroneHands.GrabKind.Miss, -1, 0, eye);
            return;
        }

        Vector3 direction = bestPose.Position - transform.position;
        direction.y = 0f;
        direction = direction.sqrMagnitude > 0.0001f ? direction.normalized : transform.forward;
        bool behind = SnatchRules.FromBehind(transform.position, bestPose.Position, bestPose.Yaw);
        int victim = best.ActorId;
        // A golden cap's carrier loses that one, and the hand celebrates it
        int hat = manager.IsGoldenCarrier(victim) ? Hats.GoldenCap : manager.GetPlayerHat(victim);
        Vector3 contact = bestPose.Position + (best.EyePosition - best.transform.position) + (behind ? Vector3.up * 0.25f : -direction * 0.3f);
        manager.RecordReplayFx(KillReplayClip.FxGrab, player.ActorId, contact,
            new Vector3((int)(behind ? DroneHands.GrabKind.Snatch : DroneHands.GrabKind.Shove), victim, hat), Runner.Tick.Raw);
        RPC_Grab((byte)(behind ? DroneHands.GrabKind.Snatch : DroneHands.GrabKind.Shove), victim, (byte)hat, contact);

        // The range's drill target: a shove only pushes it; a snatch takes its cap like anywhere else
        bool drill = manager.IsRangeTarget(victim);
        if (drill) manager.RangeGrab(behind);
        bool wasProtected = best.IsProtected;
        int damage = behind ? best.maxHealth : drill ? 0 : SnatchRules.ShoveDamage;
        int applied = 0;
        bool killed = damage > 0 && best.TakeDamageReported(damage, player.Owner,
            behind ? Manager.SnatchWeaponName : Manager.ShoveWeaponName, false,
            direction, Vector3.up * (behind ? 0.75f : 0.3f), null, null, null, null, out applied, out _);
        bool pushed = !behind && !killed && !wasProtected && (applied > 0 || drill);
        if (pushed) best.Push(SnatchRules.ShoveVelocity(transform.position, best.transform.position));

        if (player.IsBot) return;
        if (wasProtected) RPC_ShieldHit();
        else if (applied > 0 || pushed)
            RPC_HitConfirm(false, killed, ShotRules.HitWeightByte(Mathf.Max(applied, SnatchRules.ShoveDamage), best.maxHealth), behind && killed);
    }

    // A grab's looks and sound, on every client: the swing (restarted unless this is the grabber's own,
    // already swinging), the snatched cap in the hand, and on the one grabbed a spark and a jolt of the view
    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_Grab(byte kind, int victimActor, byte hat, Vector3 contact, RpcInfo info = default)
    {
        DroneHands.GrabKind grab = (DroneHands.GrabKind)kind;
        Color capColor = victimActor >= 0 ? PlayerCap.ColorFor(victimActor) : Color.white;
        PlayGrab(grab, !HasInputAuthority, hat, capColor, info.Tick.Raw);
        if (grab == DroneHands.GrabKind.Miss) return;

        Vector3 push = contact - player.EyePosition;
        push.y = 0f;
        if (grab == DroneHands.GrabKind.Snatch) CapshotBurst.Spawn(contact, push.normalized * 2f, capColor);
        else KillSpark.SpawnSmall(contact, push.normalized * 3f, capColor, 8);

        Player local = Player.Local;
        if (local != null && local.ActorId == victimActor)
        {
            Look victimLook = local.GetComponent<Look>();
            if (victimLook != null) victimLook.FireKick(grab == DroneHands.GrabKind.Shove ? 3f : 5f, grab == DroneHands.GrabKind.Shove ? 4f : 6f);
        }
    }

    void PlayGrab(DroneHands.GrabKind kind, bool swing, int hat, Color capColor, int tick)
    {
        DroneHands hands = player != null ? player.Hands : null;
        if (hands != null) hands.Grab(kind, swing, hat, capColor, tick);
        PlayerSounds sounds = Sounds;
        if (sounds == null) return;
        if (swing) sounds.PlaySwipe();
        sounds.PlayGrabImpact((int)kind);
    }
    static readonly List<LagCompensatedHit> snatchHits = new List<LagCompensatedHit>();

    private void SnatchInfected(PlayerInputData input, Vector3 eye)
    {
        InfectedDrone best = null;
        Vector3 position = default;
        float yaw = 0f, distance = float.MaxValue;
        bool shakingOff = false;
        foreach (LagCompensatedHit hit in snatchHits)
        {
            if (hit.Hitbox == null) continue;
            InfectedDrone enemy = hit.Hitbox.Root.GetComponent<InfectedDrone>();
            if (enemy == null || enemy.IsDead) continue;
            Quaternion rewind = hit.HitboxColliderRotation * Quaternion.Inverse(hit.Hitbox.transform.rotation);
            Vector3 at = hit.HitboxColliderPosition + rewind * (enemy.transform.position - hit.Hitbox.Position);
            // Infected roots are at their feet; player roots are at the middle of the body.
            Vector3 center = at + Vector3.up;
            // A Latcher on this survivor's own back: always within reach of the shove that shakes it off,
            // whichever way they face (it rides behind them), and taken before anything in front
            bool onBack = enemy.Latched && enemy.LatchedTo == player.Owner;
            if (shakingOff && !onBack) continue;
            if (!onBack)
            {
                if (!SnatchRules.InReach(transform.position, input.Yaw, center)) continue;
                if (Physics.Linecast(eye, at + Vector3.up * 1.5f, Player.WorldMask, QueryTriggerInteraction.Ignore)) continue;
            }
            float next = (center - transform.position).sqrMagnitude;
            if (onBack && !shakingOff) distance = float.MaxValue;
            shakingOff |= onBack;
            if (next >= distance) continue;
            best = enemy;
            position = at;
            yaw = (rewind * enemy.transform.rotation).eulerAngles.y;
            distance = next;
        }
        if (best == null)
        {
            RPC_Grab((byte)DroneHands.GrabKind.Miss, -1, 0, eye);
            return;
        }
        // Shaking a Latcher off is always a shove (it's on the back, but can't be snatched there)
        bool behind = !shakingOff && SnatchRules.FromBehind(transform.position, position, yaw);
        Vector3 direction = (position - transform.position).normalized;
        RPC_Grab((byte)(behind ? DroneHands.GrabKind.Snatch : DroneHands.GrabKind.Shove),
            -1, (byte)Hats.Cap, position + Vector3.up * 1.65f);
        int bestMaxHealth = best.CombatMaxHealth;
        int damage = behind ? bestMaxHealth : SnatchRules.ShoveDamage;
        bool killed = best.TakeDamage(damage, player.Owner, behind ? Manager.SnatchWeaponName : Manager.ShoveWeaponName,
            false, direction, Vector3.up * 1.65f);
        if (!behind && !killed) best.Push(SnatchRules.ShoveVelocity(transform.position, position));
        RPC_HitConfirm(false, killed, ShotRules.HitWeightByte(damage, bestMaxHealth), behind && killed);
    }

    // Shots fired close together, for the machine gun's recoil pattern (the shooter's own game only)
    private int recoilStreak;
    private float lastKickTime = -10f;

    // Kicks the view up and sideways (this moves where the player aims, so later shots follow it; Look
    // settles it back at the form's own pace), and shakes and punches the camera (looks only). Each form
    // feels different: see the Feel settings on the Gun assets.
    void KickView(Gun gun)
    {
        bool aimed = isAiming;
        float scale = Mathf.Lerp(1f, aimingRecoilMultiplier, aimed ? AimProgress : 0f);
        float up = (gun.kickUp >= 0f ? gun.kickUp : gun.recoil * cameraRecoilScale) * scale;
        float side = gun.kickSide >= 0f ? gun.kickSide * scale : up * 0.35f;

        // Shots within about two fire intervals of each other are one burst
        float now = Time.time;
        recoilStreak = now - lastKickTime <= gun.fireRate * 2f + 0.1f ? recoilStreak + 1 : 0;
        lastKickTime = now;
        float sideways = gun.patternedRecoil ? ShotRules.RecoilPattern(recoilStreak) * side : Random.Range(-side, side);
        if (TouchControls.UsingTouch && GameSettings.TouchRecoil)
        {
            up *= .88f;
            sideways *= .92f;
        }
        look.AddRecoil(up, sideways, gun.kickRecovery);

        // Through a scope the view is zoomed in, so the same shake would look several times bigger
        float zoom = aimed && gun.scopeFov > 0f && GameSettings.Fov > 0f ? Mathf.Clamp01(GameSettings.ScopeFov / GameSettings.Fov) : 1f;
        if (!GameSettings.ReducedMotion)
        {
            // Let the model carry sustained fire. The first automatic shot still
            // lands firmly, then the camera settles so the target stays readable.
            var form = GunSatelliteLayout.FormOf(gun);
            float shake = 1f, punch = 1f;
            switch (form)
            {
                case GunSatelliteLayout.Form.Orbit:
                    float burst = Mathf.Clamp01(recoilStreak / 4f);
                    shake = Mathf.Lerp(1f, .62f, burst);
                    punch = Mathf.Lerp(1f, .55f, burst);
                    break;
                case GunSatelliteLayout.Form.Fan:
                    shake = 1.12f;
                    punch = 1.3f;
                    break;
                case GunSatelliteLayout.Form.Rail:
                    shake = .9f;
                    punch = 1.15f;
                    break;
            }
            look.FireKick(gun.shake * zoom * shake, gun.fovPunch * zoom * punch);
        }
        MobileHaptics.Shot(gun);
        Rumble.Shot(gun);
    }

    // RaycastAll can return several hitboxes on one body, in arbitrary order.
    // Only the host queues damage. The local shooter uses the same path for prediction.
    private readonly HitboxRoot[] piercedRoots = new HitboxRoot[5];
    private readonly Vector3[] piercingPoints = new Vector3[5];
    private readonly Player[] sniperDeaths = new Player[3];

    private static int CompareDistance(LagCompensatedHit a, LagCompensatedHit b)
    {
        int distance = a.Distance.CompareTo(b.Distance);
        if (distance != 0) return distance;
        // A coincident solid surface takes precedence over a body.
        return (a.Hitbox != null).CompareTo(b.Hitbox != null);
    }

    private int TraceSniper(Gun gun, Vector3 origin, Vector3 direction, int mask, HitOptions options,
        Manager manager, bool dealDamage, bool recordReplay, ref int skippedFriends, ref int worldCount)
    {
        bool coop = manager != null && manager.IsCoop;
        int limit = coop ? 5 : 3;
        System.Array.Clear(piercingPoints, 0, piercingPoints.Length);
        botHits.Clear();
        Runner.LagCompensation.RaycastAll(origin, direction, 1000f, player.IsBot ? PlayerRef.None : Object.InputAuthority,
            botHits, mask, true, player.IsBot ? HitOptions.IncludePhysX : options, QueryTriggerInteraction.Ignore);
        botHits.Sort(CompareDistance);
        Vector3 end = origin + direction * 1000f, normal = Vector3.zero;
        bool world = false, shield = false, stopped = false;
        ShotEffects.Surface surface = ShotEffects.Surface.Default;
        float distance = 1000f;
        int count = 0;
        foreach (LagCompensatedHit hit in botHits)
        {
            HitboxRoot root = hit.Hitbox != null ? hit.Hitbox.Root : null;
            if (root != null && root == hitboxRoot) continue;
            IDamageTarget target = root != null ? root.GetComponent<IDamageTarget>() : null;
            if (target == null)
            {
                if (hit.Collider != null && OfficeGlass.Instance != null && OfficeGlass.Instance.IsPane(hit.Collider)) continue;
                world = true;
                worldCount++;
                distance = hit.Distance;
                end = hit.Point;
                normal = hit.Normal;
                surface = ShotEffects.SurfaceAt(hit.Collider, end);
                break;
            }
            if (target.IsDead) continue;
            Player victim = target as Player;
            if (victim != null && (victim == player || coop || (manager != null && !manager.AreEnemies(player.ActorId, victim.ActorId))))
            {
                skippedFriends++;
                continue;
            }
            bool duplicate = false;
            for (int i = 0; i < count; i++) if (piercedRoots[i] == root) { duplicate = true; break; }
            if (duplicate) continue;
            piercedRoots[count] = root;
            piercingPoints[count] = hit.Point;
            shield = target.IsProtected;
            if (dealDamage)
            {
                bool cap = IsHead(hit.Hitbox.transform, root.transform);
                int damage = ShotRules.SniperDamage(gun.DamageAt(hit.Distance, cap), count, cap && victim != null, target.CombatMaxHealth);
                if (player.IsDowned) damage = Mathf.Max(1, Mathf.RoundToInt(damage * CoopRules.DownedDamageScale));
                KillReplayClip.Pose? pose = player.IsBot || victim == null ? null : victim.ReplayPoseAtHit(hit);
                if (recordReplay && victim != null)
                    player.ReplayHistory.RecordSniperContact(Runner.Tick.Raw, victim.ActorId, hit.Point, pose ?? victim.ReplayPose);
                AddPelletHit(target, damage, cap, direction, hit.Point, pose);
            }
            count++;
            if (shield || count == limit)
            {
                stopped = true;
                end = hit.Point;
                normal = shield ? -direction : hit.Normal;
                distance = hit.Distance;
                break;
            }
        }
        botHits.Clear();
        int through = stopped ? count - 1 : count;
        for (int i = 0; i < count; i++) piercedRoots[i] = null;
        if (recordReplay)
        {
            for (int i = 0; i < through; i++)
                manager.RecordReplayFx(KillReplayClip.FxPierce, player.ActorId, piercingPoints[i], -direction, Runner.Tick.Raw);
            var kind = stopped ? KillReplayClip.ContactKind.Drone : !world ? KillReplayClip.ContactKind.Miss :
                BoundaryField.ContainsPoint(end) ? KillReplayClip.ContactKind.Field : KillReplayClip.ContactKind.Scenery;
            player.ReplayHistory.RecordShot(Runner.Tick.Raw, Equipped, end, surface, normal, kind);
        }
        if (dealDamage) OfficeGlass.Shoot(origin, direction, distance);
        DrawSniper(gun, end, normal, world, shield, surface, through, -direction);
        // At most four intermediate contacts. Never use these cosmetic points for scoring.
        if (dealDamage)
            RPC_SniperTrace((byte)Equipped, end, normal, world, shield, (byte)surface, (byte)through, -direction,
                piercingPoints[0], piercingPoints[1], piercingPoints[2], piercingPoints[3]);
        return count;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.Unreliable)]
    private void RPC_SniperTrace(byte form, Vector3 end, Vector3 normal, NetworkBool world, NetworkBool shield,
        byte surface, byte through, Vector3 back, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        if (HasInputAuthority || HasStateAuthority || player == null || loadout == null || form >= loadout.Length) return;
        piercingPoints[0] = a; piercingPoints[1] = b; piercingPoints[2] = c; piercingPoints[3] = d;
        DrawSniper(loadout[form], end, normal, world, shield, (ShotEffects.Surface)surface, through, back);
    }

    private void DrawSniper(Gun gun, Vector3 end, Vector3 normal, bool world, bool shield,
        ShotEffects.Surface surface, int through, Vector3 back)
    {
        PlayShotEffects(end, normal, world, true, gun, surface, shield);
        for (int i = 0; i < through; i++)
            ShotEffects.Sparks(piercingPoints[i], back, ShotColor(), Mathf.Max(2, gun.impactSparks / 3));
        if (through > 0 && !world && !shield && normal != Vector3.zero)
            ShotEffects.Sparks(end, normal, ShotColor(), Mathf.Max(2, gun.impactSparks / 2));
    }

    // Rewind to the human shooter's view as before, but exclude the actual firing body rather
    // than relying on the lag-compensation input-authority filter. A stale ownership association
    // after a scene transition must not make another body invisible to this ray.
    // Usually the closest result is not our own hitbox; only then is the full query needed.
    private bool HumanRaycast(Vector3 origin, Vector3 direction, int mask, HitOptions options, bool sampleTime,
        out LagCompensatedHit nearest, ref int selfFallbacks, ref long fallbackTicks)
    {
        if (!Runner.LagCompensation.Raycast(origin, direction, 1000f, Object.InputAuthority,
            out nearest, mask, options, QueryTriggerInteraction.Ignore)) return false;
        if (nearest.Hitbox == null || nearest.Hitbox.Root != hitboxRoot) return true;
        selfFallbacks++;
        long started=sampleTime?System.Diagnostics.Stopwatch.GetTimestamp():0;
        botHits.Clear();
        Runner.LagCompensation.RaycastAll(origin, direction, 1000f, Object.InputAuthority, botHits, mask, true,
            options, QueryTriggerInteraction.Ignore);
        bool found = false;
        foreach (LagCompensatedHit hit in botHits)
        {
            if (hit.Hitbox != null && hit.Hitbox.Root == hitboxRoot) continue;
            if (found && hit.Distance >= nearest.Distance) continue;
            nearest = hit;
            found = true;
        }
        botHits.Clear();
        if (sampleTime) fallbackTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-started;
        return found;
    }

    // A bot's shot, on the host. Bots have no input authority, so the usual "skip the shooter's own
    // hitboxes" option can't tell their body apart from other bots'. Instead this takes every hit
    // along the ray and keeps the nearest one that isn't the bot itself. No rewinding is needed:
    // bots run on the host, and see everyone where the host has them.
    bool BotRaycast(Vector3 origin, Vector3 direction, int mask, out LagCompensatedHit nearest)
    {
        nearest = default;
        botHits.Clear();
        Runner.LagCompensation.RaycastAll(origin, direction, 1000f, PlayerRef.None, botHits, mask, true, HitOptions.IncludePhysX, QueryTriggerInteraction.Ignore);

        HitboxRoot own = hitboxRoot;
        bool found = false;
        foreach (LagCompensatedHit h in botHits)
        {
            if (h.Hitbox != null && h.Hitbox.Root == own) continue;
            if (found && h.Distance >= nearest.Distance) continue;
            nearest = h;
            found = true;
        }
        botHits.Clear();
        return found;
    }
    static readonly List<LagCompensatedHit> botHits = new List<LagCompensatedHit>();

    // Damage from this shot's pellets, per player hit: in all, and from the pellets that hit the head
    struct PelletHit
    {
        public IDamageTarget target;
        public int damage;
        public int headDamage;
        public Vector3 direction;
        public Vector3 point;
        public KillReplayClip.Pose? replayVictim;
    }
    static readonly List<PelletHit> pelletHits = new List<PelletHit>();

    static void AddPelletHit(IDamageTarget target, int damage, bool headshot, Vector3 direction, Vector3 point, KillReplayClip.Pose? replayVictim)
    {
        for (int i = 0; i < pelletHits.Count; i++)
        {
            if (pelletHits[i].target != target) continue;
            PelletHit h = pelletHits[i];
            h.damage += damage;
            if (headshot) h.headDamage += damage;
            pelletHits[i] = h;
            return;
        }
        pelletHits.Add(new PelletHit { target = target, damage = damage, headDamage = headshot ? damage : 0, direction = direction, point = point, replayVictim = replayVictim });
    }

    // The direction of a pellet: the same on every machine for the same shot (ShotRules.PelletDirection)
    static Vector3 PelletDirection(Quaternion view, float spread, int shotSeed, int pellet, int pellets)
        => ShotRules.PelletDirection(view, spread, shotSeed, pellet, pellets);

    // The head hitbox sits on (or under) the object tagged Head, below the body's HitboxRoot
    static bool IsHead(Transform hitbox, Transform root)
    {
        for (Transform t = hitbox; t != null; t = t.parent)
        {
            if (t.CompareTag("Head")) return true;
            if (t == root) break;
        }
        return false;
    }

    #endregion

    #region RPCs

    // Everyone else's game draws a shot from this one small message: the form that fired, the shot's
    // seed, aim and spread. It works out the same pellets (PelletDirection) and traces them through its
    // own view of the world, where it sees the players, so a shotgun blast is one message instead of
    // eight, and the sound, beams and flash are always the form that fired, even if it has changed
    // since. Looks only (the host has already decided every hit), so unreliable: a lost one loses a
    // beam. The shooter's own game and the host draw their own (Fire).
    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.Unreliable)]
    private void RPC_Shot(byte form, int shotSeed, float pitch, float yaw, float spread)
    {
        if (HasInputAuthority || HasStateAuthority) return;
        if (loadout == null || form >= loadout.Length || player == null) return;

        Gun gun = loadout[form];
        Vector3 origin = player.EyePosition;
        Quaternion view = Quaternion.Euler(-pitch, yaw, 0f);
        int pellets = Mathf.Max(1, gun.pellets);
        // The world and players' bodies (this machine's own player's too, who may be the one shot)
        int mask = canBeShot.value | (1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer);
        for (int p = 0; p < pellets; p++)
        {
            Vector3 direction = PelletDirection(view, spread, shotSeed, p, pellets);
            Vector3 endPoint = origin + direction * 1000f;
            Vector3 normal = Vector3.zero;
            ShotEffects.Surface surface = ShotEffects.Surface.Default;
            bool hitWorld = false;
            bool shield = false;
            if (NearestEffectHit(origin, direction, mask, out RaycastHit hit))
            {
                endPoint = hit.point;
                normal = hit.normal;
                int layer = hit.collider.gameObject.layer;
                hitWorld = layer != Layers.LocalPlayer && layer != Layers.RemotePlayer;
                if (hitWorld) surface = ShotEffects.SurfaceAt(hit.collider, endPoint);
                else if (hit.collider.GetComponentInParent<Player>() is Player struck) shield = struck.IsProtected;
            }
            PlayShotEffects(endPoint, shield ? -direction : normal, hitWorld, p == 0, gun, surface, shield);
        }
    }

    static readonly RaycastHit[] effectHits = new RaycastHit[16];

    // The nearest thing along a shot drawn from RPC_Shot, other than the shooter's own body (which this
    // machine shows a moment behind, so the shot can start just behind it)
    bool NearestEffectHit(Vector3 origin, Vector3 direction, int mask, out RaycastHit nearest)
    {
        nearest = default;
        bool found = false;
        int count = Physics.RaycastNonAlloc(origin, direction, effectHits, 1000f, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < count; i++)
        {
            RaycastHit h = effectHits[i];
            if (h.collider == null || h.collider.transform.IsChildOf(transform)) continue;
            if (found && h.distance >= nearest.distance) continue;
            nearest = h;
            found = true;
        }
        return found;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ReloadSound(float reloadTime)
    {
        if (HasInputAuthority) return;
        PlayReloadSound(reloadTime);
    }

    // The host confirms a hit to the shooter, once per target a shot or blast hurt (sent only from the
    // host's forward ticks, so never repeated). The marker and sound are FeedbackUI's, which merges
    // hits confirmed in the same frame into one.
    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority)]
    private void RPC_HitConfirm(NetworkBool headshot, NetworkBool killed, byte weight, NetworkBool snatch)
    {
        float strength = weight / 255f;
        FeedbackUI.ConfirmHit(headshot, killed, strength, snatch);
        if (Manager.Instance != null && Manager.Instance.CountsForSummary) Manager.Summary.Hit();
        // A kill shakes the view a little, a cap shot more; once a frame, however many it was
        if (killed && look != null && punchFrame != Time.frameCount)
        {
            punchFrame = Time.frameCount;
            look.Punch(headshot || snatch ? 2.2f : 1.3f);
            Rumble.Pulse(headshot || snatch ? 0.7f : 0.5f, 0.6f, 0.18f);
        }
    }
    private int punchFrame = -1;

    // The host tells the shooter they hit a spawn-protected player: a small blue marker and a dull
    // knock instead of the hit sound
    [Rpc(RpcSources.StateAuthority, RpcTargets.InputAuthority)]
    private void RPC_ShieldHit()
    {
        FeedbackUI.ShieldHit();
    }

    #endregion

    #region Presentation

    // This player's sounds, looked up once (Player adds them at runtime, so not yet in Awake)
    PlayerSounds soundsCache;
    PlayerSounds Sounds => soundsCache != null ? soundsCache : (soundsCache = GetComponent<PlayerSounds>());

    void PlayReloadSound(float reloadTime)
    {
        PlayerSounds sounds = Sounds;
        if (sounds != null) sounds.PlayReload(reloadTime);
    }

    // The scene's own hit marker image is kept hidden: the HUD draws its own (HudFeedback.HitMarker)
    void HideHitmark()
    {
        if (hitmark == null) return;
        hitmark.transform.localScale = Vector3.one;
        hitmark.SetActive(false);
    }

    // A laser beam from the muzzle to where the shot landed, in the shooter's colour, that thins
    // out and fades. Each shot gets its own copy of the gun's line, so quick shots don't cut each
    // other short. Not parented to the gun, so it stays where it was fired. Beams are reused (ShotEffects).
    static MaterialPropertyBlock beamBlock;

    void ShotLine(Vector3 hitPos, Gun gun)
    {
        if (lineRend == null) return;

        // The main camera draws the Gun layer, so walls in front of the beam still hide it
        BeamFade fade = ShotEffects.Beam(lineRend, Layers.Gun);
        StartTracer(fade, lineRend, gun, hitPos, ShotColor());
    }

    internal static void StartTracer(BeamFade fade, LineRenderer template, Gun gun, Vector3 hitPos, Color color, Vector3? recordedMuzzle = null)
    {
        LineRenderer beam = fade.Line;
        // The shared ribbon shader supplies the soft edge/core without a second renderer.
        beam.sharedMaterial = HoverVisuals.RibbonMaterial();
        beam.startColor = beam.endColor = Color.white;
        beam.textureMode = LineTextureMode.Stretch;
        beam.alignment = LineAlignment.View;
        beam.numCornerVertices = beam.numCapVertices = 0;
        beam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        beam.receiveShadows = false;
        beam.useWorldSpace = true;
        beam.positionCount = 2;
        beam.SetPosition(0, recordedMuzzle ?? template.transform.position);
        beam.SetPosition(1, hitPos);
        // Each form's own weight of beam (the shotgun's pellets thin and quick, so a blast doesn't fill
        // the screen; the sniper rifle's thick and lingering)
        float width = Mathf.Min(template.widthMultiplier * gun.beamWidth, 0.09f);
        beam.widthMultiplier = width;
        beam.enabled = true;

        if (beamBlock == null) beamBlock = new MaterialPropertyBlock();
        MaterialPropertyBlock block = beamBlock;
        block.Clear();
        block.SetColor("_BaseColor", new Color(color.r, color.g, color.b, 0.92f)); // URP
        block.SetColor("_Color", new Color(color.r, color.g, color.b, 0.92f));     // built-in shaders
        beam.SetPropertyBlock(block);

        fade.Begin(beam, width, gun.beamTime, GunSatelliteLayout.FormOf(gun), softRibbon: true);
    }

    // The colour this player's shots glow in: the team colour in Team Deathmatch, otherwise the player's
    // own colour (the same as their cap), lightened so it reads as light. Outbreak's Weapon Overcharger
    // pulls it towards its electric cyan, further with each tier.
    Color ShotColor()
    {
        Color c = TracerColor(PlayerCap.ColorFor(player != null ? player.ActorId : 0));
        int tier = StationRules.OverchargeTier(CoopMods);
        return tier > 0 ? Color.Lerp(c, Manager.StationColor(CoopMod.Overcharger), 0.3f + 0.2f * tier) : c;
    }

    internal static Color TracerColor(Color playerColor) => Color.Lerp(playerColor, Color.white, 0.35f);

    void OnEquippedChanged()
    {
        // Picking up the starting form doesn't run the morph timer, and isn't animated either. Your own
        // gun's animation is timed to end exactly as it can fire again; others' play whole.
        bool morphing = MorphTimer.IsRunning && !MorphTimer.Expired(Runner);
        float? remaining = morphing ? MorphTimer.RemainingTime(Runner) : null;
        float seconds = GunTransform.AnimationSeconds(remaining, MorphSeconds, HasInputAuthority);
        ShowGun(Equipped, morphing && seconds > 0f, seconds);
    }

    // Shows the equipped form. A change of form transforms the old model into the new one
    // (GunMorph) when animate is set, and otherwise just swaps it. The old model is hidden, not
    // destroyed, and shown again the next time its form is picked (FormModelFor).
    void ShowGun(int ind, bool animate = false, float seconds = -1f)
    {
        if (ind == shownIndex && currentWeapon != null) return;

        GameObject oldWeapon = currentWeapon;
        if (oldWeapon != null)
        {
            // Also stops the cell swap sound everyone else hears. A hit marker still showing stays:
            // changing form right after a (cap shot) kill shouldn't hide it.
            PlayerSounds sounds = Sounds;
            if (sounds != null) { sounds.StopReload(); sounds.StopCycle(); }
        }
        // A rapid swap must not inherit the last form's burst pattern.
        lastKickTime = -10f;
        recoilStreak = 0;
        modelStroke = Vector3.zero;
        sightPose = 0f;
        LastShotTime = -1f;
        shownIndex = ind;
        FormModel form = FormModelFor(ind);
        GameObject newWeapon = form.model;
        // Back as a freshly made one: at rest in the hand, held at the hip, no kick or sway left over
        newWeapon.transform.localPosition = Vector3.zero;
        newWeapon.transform.localRotation = Quaternion.identity;
        if (form.anchor != null) form.anchor.SetLocalPositionAndRotation(form.anchorPosition, form.anchorRotation);
        if (form.parts != null) form.parts.Rest();
        newWeapon.SetActive(true);

        currentWeapon = newWeapon;
        if (oldWeapon != null && oldWeapon != newWeapon)
        {
            if (animate) GunMorph.Begin(newWeapon, oldWeapon, seconds > 0f ? seconds : MorphSeconds);
            HideGun(oldWeapon);
        }
        // The gun's own line is only a template for the laser beams (see ShotLine)
        lineRend = form.line;
        weaponAnchor = form.anchor;
        stateAds = form.ads;
        stateHip = form.hip;
        currentSway = form.sway;
        // GunMorph may have carried the previous anchor across. Ease that offset out in model space.
        if (HasInputAuthority && weaponAnchor != null && stateHip != null)
            hipResidual = newWeapon.transform.InverseTransformVector(weaponAnchor.position - stateHip.position)
                - GunSatelliteLayout.HipOffset(GunSatelliteLayout.FormOf(loadout[ind]));

        // The HUD's form strip and form name follow the equipped form (RefreshAmmo, every frame)
    }

    // The model of form ind, made the first time it's asked for
    FormModel FormModelFor(int ind)
    {
        if (formModels == null || formModels.Length != loadout.Length) formModels = new FormModel[loadout.Length];
        FormModel form = formModels[ind];
        if (form != null && form.model != null) return form;

        GameObject model = Instantiate(loadout[ind].prefab, weaponParent.position, weaponParent.rotation, weaponParent) as GameObject;
        model.transform.localPosition = Vector3.zero;
        model.transform.localEulerAngles = Vector3.zero;
        Sway sway = model.GetComponent<Sway>();
        sway.isMine = HasInputAuthority;
        // Bullets never hit guns, and a collider here would block the player's own character controller
        foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        // The machined body every form is built from (before the morph, which moves its parts)
        global::GunModel parts = global::GunModel.Build(model, loadout[ind]);
        SetGunLayers(model);

        form = new FormModel
        {
            model = model,
            parts = parts,
            line = model.GetComponentInChildren<LineRenderer>(),
            anchor = model.transform.Find("Anchor"),
            ads = model.transform.Find("States/ADS"),
            hip = model.transform.Find("States/Hip"),
            sway = sway,
        };
        if (form.line != null) form.line.enabled = false;
        if (form.anchor != null) form.anchor.GetLocalPositionAndRotation(out form.anchorPosition, out form.anchorRotation);
        formModels[ind] = form;
        return form;
    }

    // Puts a form's model away until it's picked again: its own change of form (if one was still
    // running) is finished so it's whole next time, and Gun Game's unarmed step stops hiding it
    void HideGun(GameObject gun)
    {
        GunMorph morph = gun.GetComponent<GunMorph>();
        if (morph != null) morph.Complete();
        if (shownUnarmed)
        {
            gun.GetComponentsInChildren(true, unarmedRenderers);
            foreach (Renderer r in unarmedRenderers) r.forceRenderingOff = false;
            unarmedRenderers.Clear();
        }
        gun.SetActive(false);
    }

    // The local player's gun goes on the LocalGun layer, which only the viewmodel camera draws, so it
    // never clips into walls. Other players' guns keep the Gun layer.
    void SetGunLayers(GameObject gunObject)
    {
        if (!HasInputAuthority) return;

        foreach (Transform t in gunObject.GetComponentsInChildren<Transform>(true))
        {
            t.gameObject.layer = Layers.LocalGun;
        }
    }

    // A new beam that looks like the gun's shot line template (also used by MenuBattle)
    public static LineRenderer CopyLine(LineRenderer original, GameObject target)
    {
        LineRenderer line = target.AddComponent<LineRenderer>();
        CopyLineSettings(original, line);
        return line;
    }

    // Makes line look like original
    public static void CopyLineSettings(LineRenderer original, LineRenderer line)
    {
        line.sharedMaterials = original.sharedMaterials;
        line.widthCurve = original.widthCurve;
        line.widthMultiplier = original.widthMultiplier;
        line.colorGradient = original.colorGradient;
        line.numCapVertices = original.numCapVertices;
        line.numCornerVertices = original.numCornerVertices;
        line.alignment = original.alignment;
        line.textureMode = original.textureMode;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
    }

    // The plasma grenade, the right end of the weapon header: a ring (filling as the next grenade
    // recharges) round a dot in the player's colour while one is carried, and PLASMA with a countdown
    // while recharging or cooking. The HUD outlives the body, so it's made once and reused.
    Image grenadeDot;
    Image grenadeRing;
    Text grenadeLabel;
    int grenadeLabelSeconds = -1;

    void BuildGrenadeIndicator()
    {
        GameObject ammo = GameObject.Find(HudPaths.AmmoRoot);
        if (ammo == null) return;

        Transform existing = ammo.transform.Find("Grenade");
        RectTransform holder;
        if (existing != null) holder = (RectTransform)existing;
        else
        {
            holder = UITheme.NewRect("Grenade", ammo.transform);

            Image ring = UITheme.NewImage("Ring", holder, UITheme.HudFaint, 0f);
            ring.sprite = UITheme.Ring;
            ring.type = Image.Type.Filled;
            ring.fillMethod = Image.FillMethod.Radial360;
            ring.fillOrigin = (int)Image.Origin360.Top;
            UITheme.Place(ring.rectTransform, new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(22f, 22f));

            Image dot = UITheme.NewImage("Dot", holder, Color.white, 0f);
            dot.sprite = UITheme.Rounded;
            dot.type = Image.Type.Simple;
            UITheme.Place(dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(15f, 0f), new Vector2(12f, 12f));

            Text label = UITheme.CreateHudLabel(holder, "Label", "PLASMA", UITheme.HudCaptionSize, UITheme.HudMuted, TextAnchor.MiddleLeft);
            UITheme.SetFont(label, UITheme.FontRole.Data);
            label.rectTransform.offsetMin = new Vector2(42f, 0f);
            label.rectTransform.offsetMax = new Vector2(-10f, 0f);
        }
        // Keep the live fuse in the weapon header, independent of the idle form strip.
        UITheme.Place(holder, Vector2.one, new Vector2(-6f, -8f), new Vector2(132f, 30f));
        Text caption = holder.Find("Label")?.GetComponent<Text>();
        if (caption != null)
        {
            caption.resizeTextForBestFit = true;
            caption.resizeTextMinSize = 11;
            caption.resizeTextMaxSize = UITheme.HudCaptionSize;
        }
        grenadeDot = holder.Find("Dot")?.GetComponent<Image>();
        grenadeRing = holder.Find("Ring")?.GetComponent<Image>();
        grenadeLabel = holder.Find("Label")?.GetComponent<Text>();
        RefreshGrenadeIndicator();
    }

    void RefreshGrenadeIndicator()
    {
        // The touch controls cover the bottom right of the screen: there the NADE button shows the
        // grenade instead (TouchControls), and the form strip steps aside too (HudFeedback)
        bool touch = TouchControls.UsingTouch;
        if (grenadeDot == null) return;
        GameObject holder = grenadeDot.transform.parent.gameObject;
        if (holder.activeSelf == touch) holder.SetActive(!touch);
        if (touch) return;
        Color c = ShotColor();
        float cook = CookProgress;
        if (cook >= 0f)
        {
            // Cooking: the dot flashes faster and whiter as the fuse runs down, the ring runs down with
            // the fuse, and the label counts it
            float frequency = Mathf.Lerp(3f, 14f, cook * cook);
            float flash = Mathf.Sin(Time.time * frequency * Mathf.PI * 2f) > 0f ? 1f : 0.35f;
            Color hot = Color.Lerp(c, Color.white, cook * 0.7f);
            grenadeDot.color = new Color(hot.r * flash, hot.g * flash, hot.b * flash, 1f);
            if (grenadeRing != null)
            {
                grenadeRing.color = UITheme.Danger;
                grenadeRing.fillAmount = 1f - cook;
            }
            if (grenadeLabel != null)
            {
                grenadeLabel.color = Color.Lerp(UITheme.HudText, UITheme.Danger, cook);
                // The fuse in tenths, rewritten only when the tenth shown changes. Stored negative, so
                // the "PLASMA n" label below (whole seconds, 0 and up) is rewritten after the throw.
                int tenths = Mathf.RoundToInt((1f - cook) * PlasmaGrenadeRules.FreeFuse * 10f);
                if (-1 - tenths != grenadeLabelSeconds)
                {
                    grenadeLabelSeconds = -1 - tenths;
                    grenadeLabel.text = "FUSE  " + (tenths / 10f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);
                }
            }
            return;
        }

        bool has = GrenadeCount > 0;
        // Ready: a steady dot in the player's colour in a full ring (an idle readout doesn't move).
        // Recharging: no dot, the ring filling in tenths and the label counting down the seconds;
        // everything is only rewritten when it changes.
        float charge = has ? 1f : Mathf.Round(GrenadeRechargeProgress * 10f) / 10f;
        Color dotColor = has ? new Color(c.r, c.g, c.b, 1f) : Color.clear;
        if (grenadeDot.color != dotColor) grenadeDot.color = dotColor;
        if (grenadeRing != null)
        {
            Color ringColor = has ? UITheme.HudMuted : UITheme.HudFaint;
            if (grenadeRing.color != ringColor) grenadeRing.color = ringColor;
            if (grenadeRing.fillAmount != charge) grenadeRing.fillAmount = charge;
        }
        if (grenadeLabel != null)
        {
            Color labelColor = has ? UITheme.HudText : UITheme.HudMuted;
            if (grenadeLabel.color != labelColor) grenadeLabel.color = labelColor;
            int seconds = HudRules.CountdownSeconds(GrenadeRechargeSeconds);
            if (has) seconds = 0;
            if (seconds != grenadeLabelSeconds || grenadeLabel.text.Length == 0)
            {
                grenadeLabelSeconds = seconds;
                grenadeLabel.text = has ? "PLASMA" : "PLASMA  " + seconds;
            }
        }
    }

    void SetCrosshairAlpha(float alpha, float centreAlpha = 1f)
    {
        crosshairAlpha = alpha;
        dotAlpha = centreAlpha;
        if (crosshairDot != null) crosshairDot.canvasRenderer.SetAlpha(dotAlpha);
    }

    // Brings the dot back if this body goes away mid-aim (death, leaving the match)
    private void OnDestroy()
    {
        if (crosshairDot != null) crosshairDot.canvasRenderer.SetAlpha(1f);
        HideHitmark();
    }

    private Sway currentSway;
    private Vector3 modelStroke;
    private int modelShotTick;
    private float sightPose;
    private Vector3 hipResidual;

    // How much sway is left with the sights fully up: none through a scope (it's magnified)
    internal static float AimSteadiness(Gun gun, float blend, float swayMultiplier) =>
        LookRules.SightPose(blend) * (gun != null && gun.scopeViewmodelFov > 0f ? 1f : 1f - swayMultiplier);

    void Aim(bool aiming)
    {
        if (weaponAnchor == null || stateAds == null || stateHip == null) return;

        Gun shown = loadout[shownIndex];
        float ease = LookRules.Ease(shown.aimSpeed, Time.deltaTime);
        sightPose = Mathf.Lerp(sightPose, aiming ? 1f : 0f, ease);
        hipResidual = Vector3.Lerp(hipResidual, Vector3.zero, ease);
        Vector3 hip = GunSatelliteLayout.HipOffset(GunSatelliteLayout.FormOf(shown)) + hipResidual;
        weaponAnchor.position = Vector3.Lerp(stateHip.position + currentWeapon.transform.TransformVector(hip),
            stateAds.position, LookRules.SightPose(sightPose));
    }

    // Sound, laser beam, scorch mark and gun kick for a shot. first is false for a shotgun's extra
    // pellets, which only add a beam and a mark.
    // 'gun' is the form that fired the shot, which may no longer be the one held
    void PlayShotEffects(Vector3 endPoint, Vector3 hitNormal, bool hitWorld, bool first, Gun gun, ShotEffects.Surface surface, bool shield = false)
    {
        ShotLine(endPoint, gun);
        if (first) FpsCounter.MarkEvent(FpsCounter.GunfireEvent);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        if (first) CombatFrameCapture.Shot();
#endif

        // A force field ripples where it's hit instead of getting a scorch mark
        if (hitWorld && !BoundaryField.Ripple(endPoint))
        {
            ShotEffects.Mark(bulletholePrefab, endPoint, hitNormal);
            GameSfx.Impact(endPoint, surface);
            // Each form's own spray (a few per shotgun pellet, so a blast isn't a fountain)
            ShotEffects.Sparks(endPoint, hitNormal, ShotColor(), gun.impactSparks, surface, scenery: true);
        }
        // A shot that ended on a player (a hit has a surface normal; a miss doesn't): a few sparks off
        // the drone where the beam ends. Only a look: the host's hit marker says whether it counted.
        else if (!hitWorld && hitNormal != Vector3.zero)
        {
            ShotEffects.Sparks(endPoint, hitNormal, shield ? UITheme.Shield : ShotColor(),
                shield && HudFeedback.DecorativeMotion ? Mathf.Clamp(gun.impactSparks, 3, 6) : Mathf.Max(1, gun.impactSparks / 2));
        }

        if (!first) return;

        // Someone else's shot passing close by: a whiz
        if (!HasInputAuthority && lineRend != null) GameSfx.NearMiss(lineRend.transform.position, endPoint);

        PlayerSounds sounds = Sounds;
        if (sounds != null) sounds.PlayShot(gun);
        if (HasInputAuthority) HudFeedback.Fired(gun.crosshairKick);
        // Late proxy shots still get their tracer, impact and sound, but never animate a different form.
        if (currentWeapon == null || shownIndex < 0 || loadout[shownIndex] != gun) return;
        MuzzleFlash(gun);

        // Sample the preceding stroke at the trigger, even when several ticks share a render frame.
        // Proxies only have the arrival time of the cosmetic RPC.
        int tick = Runner.Tick.Raw;
        if (modelStroke != Vector3.zero && LastShotTime >= 0f)
        {
            float age = HasInputAuthority || HasStateAuthority
                ? Mathf.Max(0, tick - modelShotTick) * Runner.DeltaTime : Time.time - LastShotTime;
            RecoverModel(currentWeapon.transform, gun, ref modelStroke, age);
        }
        modelShotTick = tick;
        LastShotTime = Time.time;
        modelStroke = KickModel(currentWeapon.transform, gun, HasInputAuthority && player != null ? player.SightBlend : 0f);
    }

    private readonly GunFlash flash = new GunFlash();
    private int flashFrame = -1;
    private float flashAt;

    private Vector3 MuzzlePosition => lineRend != null ? lineRend.transform.position :
        currentWeapon.transform.position + currentWeapon.transform.forward * 0.5f;

    void MuzzleFlash(Gun gun)
    {
        if (currentWeapon == null) return;
        flashAt = Time.time;
        flashFrame = Time.frameCount;
        // Your own flash always lights the scene; everyone else's share a budget (GunFlash)
        flash.Budgeted = !HasInputAuthority;
        flash.Fire(transform, gun, ShotColor(), currentWeapon.layer, HasInputAuthority && isAiming && gun.scopeViewmodelFov > 0f, flashAt,
            sight: HasInputAuthority && player != null ? player.SightBlend : 0f);
        UpdateMuzzleFlash();
    }

    void UpdateMuzzleFlash()
    {
        Transform model = currentWeapon != null ? currentWeapon.transform : null;
        flash.Sample(Time.frameCount == flashFrame ? flashAt : Time.time, model, model != null ? MuzzlePosition : Vector3.zero);
    }

    // aim is how far the sights are up (0 hip to 1): aiming kicks with the form's own aimed recoil. Kicks
    // in quick succession are capped (at twice one kick back) so the gun never piles into the camera.
    // Sway returns the rotation. Store the capped displacement for time-based recovery.
    internal static Vector3 KickModel(Transform model, Gun gun, float aim = 0f)
    {
        aim = Mathf.Clamp01(aim);
        Transform mount = model.parent;
        // Never pulled back towards rest by the caps: a smaller aimed kick mustn't snap a hip kick still recovering
        float before = mount != null ? mount.TransformVector(model.localPosition).magnitude : 0f;
        float tiltBefore = Mathf.DeltaAngle(0f, model.localEulerAngles.x);
        float tip = Mathf.Lerp(gun.recoil, gun.aimRecoil >= 0f ? gun.aimRecoil : gun.recoil * AimingModelKickScale, aim);
        float back = Mathf.Lerp(gun.kickback, gun.aimKickback >= 0f ? gun.aimKickback : gun.kickback * AimingModelKickScale, aim);
        if (GameSettings.ReducedMotion)
        {
            tip *= .4f;
            back *= .4f;
        }
        else
        {
            // Distinguish the hip strokes without moving the sight picture at full ADS.
            // Shared by live, preview and replay models, before the existing safety caps.
            float hip = 1f - aim;
            switch (GunSatelliteLayout.FormOf(gun))
            {
                case GunSatelliteLayout.Form.Orbit:
                    tip *= 1f - .2f * hip;
                    back *= 1f + .08f * hip;
                    break;
                case GunSatelliteLayout.Form.Fan:
                    tip *= 1f + .12f * hip;
                    back *= 1f + .18f * hip;
                    break;
                case GunSatelliteLayout.Form.Rail:
                    tip *= 1f - .1f * hip;
                    back *= 1f + .16f * hip;
                    break;
                case GunSatelliteLayout.Form.Tight:
                    tip *= 1f + .1f * hip;
                    break;
            }
        }
        model.Rotate(-tip, 0f, 0f);
        model.position -= model.forward * back;
        // Only the upward tilt is capped (the cap leaves room for the sway of a fast turn), so the sideways
        // sway Sway is easing isn't snapped back by a shot
        Vector3 euler = model.localEulerAngles;
        euler.x = Mathf.Max(Mathf.DeltaAngle(0f, euler.x), Mathf.Min(-Mathf.Max(tip * 2f, 12f), tiltBefore));
        model.localEulerAngles = euler;
        if (mount != null)
            model.localPosition = mount.InverseTransformVector(Vector3.ClampMagnitude(mount.TransformVector(model.localPosition), Mathf.Max(back * 2f, before)));
        return model.localPosition;
    }

    internal static void RecoverModel(Transform model, Gun gun, ref Vector3 stroke, float age)
    {
        float amount = LookRules.GunReturn(GunSatelliteLayout.FormOf(gun), age, GameSettings.ReducedMotion);
        model.localPosition = stroke * amount;
        if (age >= .4f) stroke = Vector3.zero;
    }
    #endregion
}

// The muzzle flash: a short point light, a glowing core and a soft flare at the muzzle (Weapon, and the kill replay's
// guns). Budgeted flashes (everyone's but your own) share MaxLitFlashes lights, given once a frame to the
// ones nearest the camera; the rest show only their glowing core. A light on every gun in a big firefight
// went past URP's per-object light limit, so far ones were dropped anyway, while every pixel near one paid.
internal sealed class GunFlash
{
    private const int MaxLitFlashes = 3;
    private static readonly List<GunFlash> budgeted = new List<GunFlash>();
    private static readonly GunFlash[] lit = new GunFlash[MaxLitFlashes];
    private static readonly float[] litDistance = new float[MaxLitFlashes];
    private static int litFrame = -1;
    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    // Set before Fire: whether this flash's light counts against the budget
    public bool Budgeted;
    bool active, visualOnly;
    Light flashLight;
    Transform flashCore;
    Renderer flashCoreRenderer;
    LineRenderer flashRing;
    MeshRenderer flashFlare;
    float flareRoll, flareScale;
    // The machine gun's flashes alternate big and small, turned a petal apart each shot
    int flashCount;
    static Mesh flareMesh;
    static readonly int TintId = Shader.PropertyToID("_Tint");
    GunSatelliteLayout.Form flashForm;
    MaterialPropertyBlock flashBlock;
    float flashStart = -1f, flashDuration, flashPeak, flashCoreSize;
    Color flashColor;

    private bool IsLit()
    {
        if (litFrame != Time.frameCount) SelectLit();
        for (int i = 0; i < MaxLitFlashes; i++) if (lit[i] == this) return true;
        return false;
    }

    // The MaxLitFlashes burning flashes closest to the camera (insertion into a short sorted list)
    private static void SelectLit()
    {
        litFrame = Time.frameCount;
        for (int i = 0; i < MaxLitFlashes; i++) { lit[i] = null; litDistance[i] = float.MaxValue; }
        int budget = GameSettings.LowDetail ? 0 : GameSettings.CosmeticCount(MaxLitFlashes);
        Camera cam = Manager.ViewCamera;
        Vector3 eye = cam != null ? cam.transform.position : Player.Local != null ? Player.Local.transform.position : Vector3.zero;
        for (int f = budgeted.Count - 1; f >= 0; f--)
        {
            GunFlash flash = budgeted[f];
            // Its body is gone
            if (flash.flashLight == null) { budgeted.RemoveAt(f); continue; }
            if (budget == 0) continue;
            float distance = (flash.flashLight.transform.position - eye).sqrMagnitude;
            if (distance >= litDistance[budget - 1]) continue;
            int at = budget - 1;
            while (at > 0 && litDistance[at - 1] > distance)
            {
                lit[at] = lit[at - 1];
                litDistance[at] = litDistance[at - 1];
                at--;
            }
            lit[at] = flash;
            litDistance[at] = distance;
        }
    }

    // One unit long, +Z out of the barrel: a tongue of two crossed soft quads, a star of petals leaning
    // forward and a faint round glow. Additive (alpha 0), coloured by the renderer's _Tint.
    internal static Mesh FlareMesh()
    {
        if (flareMesh != null) return flareMesh;
        const int petals = 5;
        var vertices = new List<Vector3>();
        var uvs = new List<Vector3>();
        var colors = new List<Color>();
        var triangles = new List<int>();
        void Quad(Vector3 centre, Vector3 along, Vector3 across, float light)
        {
            int first = vertices.Count;
            for (int i = 0; i < 4; i++)
            {
                float x = i == 0 || i == 3 ? -1f : 1f, y = i < 2 ? -1f : 1f;
                vertices.Add(centre + along * x + across * y);
                uvs.Add(new Vector3(x, y, 0f));
                colors.Add(new Color(light, light, light, 0f));
            }
            triangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
        }
        Quad(Vector3.forward * 0.42f, Vector3.forward * 0.58f, Vector3.right * 0.17f, 1f);
        Quad(Vector3.forward * 0.42f, Vector3.forward * 0.58f, Vector3.up * 0.17f, 1f);
        Quad(Vector3.forward * 0.04f, Vector3.right * 0.5f, Vector3.up * 0.5f, 0.45f);
        for (int i = 0; i < petals; i++)
        {
            Quaternion turn = Quaternion.AngleAxis(i * 360f / petals, Vector3.forward);
            Vector3 along = turn * new Vector3(1f, 0f, 0.35f).normalized;
            Quad(along * 0.3f, along * (i % 2 == 0 ? 0.34f : 0.24f), turn * Vector3.up * 0.07f, 0.9f);
        }
        flareMesh = new Mesh { name = "Muzzle flare" };
        flareMesh.SetVertices(vertices);
        flareMesh.SetUVs(0, uvs);
        flareMesh.SetColors(colors);
        flareMesh.SetTriangles(triangles, 0);
        flareMesh.UploadMeshData(true);
        return flareMesh;
    }

    // sight: how far your own sights are up (0 to 1); the flare shrinks so it never covers the target
    public void Fire(Transform owner, Gun gun, Color color, int layer, bool scoped, float now, bool visualOnly = false, float sight = 0f)
    {
        if (flashLight == null)
        {
            // Under this body, so it goes with it
            GameObject flash = new GameObject("Muzzle Flash");
            flash.transform.SetParent(owner, false);
            flashLight = flash.AddComponent<Light>();
            flashLight.type = LightType.Point;
            flashLight.shadows = LightShadows.None;

            GameObject core = SetDressing.Primitive("Muzzle Flash Core", PrimitiveType.Sphere);
            core.transform.SetParent(owner, false);
            flashCoreRenderer = core.GetComponent<Renderer>();
            flashCoreRenderer.sharedMaterial = DroneBody.GlowMaterial;
            flashCoreRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            flashCoreRenderer.receiveShadows = false;
            flashCore = core.transform;
            Material soft = SoftSprites.SharedMaterial();
            if (soft != null)
            {
                var flare = new GameObject("Muzzle flare");
                flare.transform.SetParent(owner, false);
                flare.AddComponent<MeshFilter>().sharedMesh = FlareMesh();
                flashFlare = flare.AddComponent<MeshRenderer>();
                flashFlare.sharedMaterial = soft;
                flashFlare.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                flashFlare.receiveShadows = false;
            }
            flashBlock = new MaterialPropertyBlock();
        }

        this.visualOnly = visualOnly;
        flashForm = GunSatelliteLayout.FormOf(gun);
        flashColor = color;
        flashPeak = gun.flashIntensity * Random.Range(0.85f, 1.15f);
        flashDuration = Mathf.Max(0.01f, gun.flashTime);
        flashStart = now;
        flashLight.color = flashColor;
        flashLight.range = gun.flashRange;
        flashLight.enabled = !visualOnly && !Budgeted;
        active = true;
        if (Budgeted && !visualOnly)
        {
            if (!budgeted.Contains(this)) budgeted.Add(this);
            // Chosen again with this one in the running
            litFrame = -1;
        }
        else budgeted.Remove(this);

        // No core through the sniper scope: the gun model is enlarged to bring the scope to the eye, so
        // the core would sit right in front of it
        flashCoreSize = scoped ? 0f : gun.flashSize;
        bool showCore = flashCoreSize > 0f;
        flashCore.gameObject.SetActive(showCore);
        // Drawn with the gun: the viewmodel camera's layer for your own, so walls never cut it off
        if (showCore) flashCore.gameObject.layer = layer;
        flareRoll = Random.Range(0f, 360f);
        flareScale = Random.Range(0.85f, 1.15f) * (GameSettings.ReducedMotion ? 0.5f : 1f) * Mathf.Lerp(1f, 0.4f, sight);
        if (flashForm == GunSatelliteLayout.Form.Orbit)
        {
            flashCount++;
            bool big = (flashCount & 1) == 0;
            flareScale *= big ? 1.18f : 0.74f;
            flareRoll = flashCount * 36f + Random.Range(-6f, 6f);
        }
        if (flashFlare != null)
        {
            flashFlare.gameObject.layer = layer;
            flashFlare.enabled = showCore;
        }
        bool ring = showCore && !GameSettings.ReducedMotion &&
            (flashForm == GunSatelliteLayout.Form.Fan || flashForm == GunSatelliteLayout.Form.Rail);
        if (ring && flashRing == null)
        {
            var go = new GameObject("Discharge ring", typeof(LineRenderer));
            go.transform.SetParent(owner, false);
            flashRing = go.GetComponent<LineRenderer>();
            flashRing.sharedMaterial = HoverVisuals.GlowMaterial();
            flashRing.useWorldSpace = false;
            flashRing.loop = true;
            flashRing.positionCount = 24;
            flashRing.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            flashRing.receiveShadows = false;
            flashRing.widthCurve = AnimationCurve.Constant(0f, 1f, 1f);
            for (int i = 0; i < flashRing.positionCount; i++)
            {
                float a = Mathf.PI * 2f * i / flashRing.positionCount;
                flashRing.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f));
            }
        }
        if (flashRing != null)
        {
            flashRing.gameObject.layer = layer;
            flashRing.enabled = ring;
        }
    }

    // Fades the muzzle flash, following the muzzle. Always shown for at least the frame it fired in.
    public void Sample(float now, Transform model, Vector3 muzzle)
    {
        if (flashLight == null || !active) return;
        float t = (now - flashStart) / flashDuration;
        if (model == null || t >= 1f)
        {
            active = false;
            if (Budgeted) budgeted.Remove(this);
            flashLight.enabled = false;
            flashCore.gameObject.SetActive(false);
            if (flashFlare != null) flashFlare.enabled = false;
            if (flashRing != null) flashRing.enabled = false;
            return;
        }

        float left = 1f - Mathf.Clamp01(t);
        left *= left;
        flashLight.enabled = !visualOnly && (!Budgeted || IsLit());
        flashLight.transform.position = muzzle;
        flashLight.intensity = flashPeak * left;

        if (flashCoreSize > 0f)
        {
            // A bolt of plasma along the barrel, swelling a little as it burns out
            Vector3 forward = model.forward;
            float size = flashCoreSize * (1f + 0.5f * (1f - left)) * (flashFlare != null ? 0.45f : 1f);
            flashCore.SetPositionAndRotation(muzzle + forward * size * 0.4f, Quaternion.LookRotation(forward));
            float radial = flashForm == GunSatelliteLayout.Form.Fan ? 1.65f : flashForm == GunSatelliteLayout.Form.Rail ? 0.72f : 1f;
            float length = flashForm == GunSatelliteLayout.Form.Fan ? 0.78f : flashForm == GunSatelliteLayout.Form.Rail ? 3.1f :
                flashForm == GunSatelliteLayout.Form.Orbit ? 1.4f : 1.95f;
            flashCore.localScale = new Vector3(size * radial, size * radial, size * length) / Mathf.Max(0.0001f, flashCore.parent.lossyScale.x);
            if (flashRing != null && flashRing.enabled)
            {
                float k = Mathf.Clamp01(t);
                bool fan = flashForm == GunSatelliteLayout.Form.Fan;
                float radius = flashCoreSize * Mathf.Lerp(0.44f, fan ? 2.5f : 1.15f, k);
                Transform ringTransform = flashRing.transform;
                ringTransform.SetPositionAndRotation(muzzle + forward * flashCoreSize * Mathf.Lerp(0.2f, fan ? 1.9f : 3.2f, k), Quaternion.LookRotation(forward));
                ringTransform.localScale = Vector3.one * (radius / Mathf.Max(0.0001f, ringTransform.parent.lossyScale.x));
                flashRing.widthMultiplier = Mathf.Max(0.002f, flashCoreSize * 0.10f * left);
                Color ringColor = Color.Lerp(flashColor, Color.white, 0.28f);
                ringColor.a = left * 0.72f;
                flashRing.startColor = flashRing.endColor = ringColor;
                flashBlock.Clear();
                flashBlock.SetColor(BaseColorId, ringColor);
                flashBlock.SetColor(ColorId, ringColor);
                flashBlock.SetColor(EmissionColorId, flashColor * (2f * left));
                flashRing.SetPropertyBlock(flashBlock);
            }
            if (flashFlare != null)
            {
                // The small guns' flares need a floor to be seen at all
                float across = (0.18f + flashCoreSize * 1.6f) * flareScale * (flashForm == GunSatelliteLayout.Form.Fan ? 1.3f : 1f);
                float reach = (0.2f + flashCoreSize * 2.4f) * flareScale * (flashForm == GunSatelliteLayout.Form.Rail ? 1.5f : 1f) * (0.75f + 0.25f * left);
                Transform flare = flashFlare.transform;
                flare.SetPositionAndRotation(muzzle, Quaternion.LookRotation(forward) * Quaternion.Euler(0f, 0f, flareRoll));
                flare.localScale = new Vector3(across, across, reach) / Mathf.Max(0.0001f, flare.parent.lossyScale.x);
                Color tint = Color.Lerp(flashColor, Color.white, 0.25f).linear * (1.6f * left);
                flashBlock.Clear();
                flashBlock.SetVector(TintId, new Vector4(tint.r, tint.g, tint.b, 1f));
                flashFlare.SetPropertyBlock(flashBlock);
            }
            Color glow = flashColor * (3f + flashPeak * 0.4f) * left;
            flashCoreRenderer.GetPropertyBlock(flashBlock);
            flashBlock.SetColor(BaseColorId, new Color(flashColor.r, flashColor.g, flashColor.b, 1f));
            flashBlock.SetColor(ColorId, new Color(flashColor.r, flashColor.g, flashColor.b, 1f));
            flashBlock.SetColor(EmissionColorId, glow);
            flashCoreRenderer.SetPropertyBlock(flashBlock);
        }
    }
}
