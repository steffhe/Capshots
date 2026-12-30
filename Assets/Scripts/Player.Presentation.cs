using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Fusion;
using TMPro;
using UnityEngine.Rendering.Universal;

// Player presentation, local only: camera, rendered stance and pose, gun drift and hover,
// other players' guns pulling back from walls, damage and downed overlays. Runs in Update on every machine.
public partial class Player
{
    private void Update()
    {
        if (Object == null || !Object.IsValid) return;

        UpdateSkyArrival();
        ApplyCrouchVisuals(false);
        RefreshNameTag();
        RefreshHat();
        RefreshFace();
        RefreshSkin();
        RefreshDamageVisuals();

        if (!IsLocal)
        {
            RefreshMultiplayerState();
            UpdateProtectionGhost();
            UpdateDistantShadows();
            UpdateDistantInk();
            RefreshTeamVisuals();
            bool showEnemyRim = Local != null && manager != null && !Dead && !IsProtected
                && manager.AreEnemies(Local.ActorId, ActorId);
            foreach (DroneBody drone in drones) if (drone != null) drone.ShowEnemyRim(showEnemyRim, !Dead && !IsProtected);
            return;
        }

        RefreshOwnHandsColor();
        // While protected your own gun and hand-orbs are see-through too, so you can tell (after
        // the colour refresh above, which would otherwise make them solid again)
        UpdateProtectionGhost();

        float protectionLeft = ProtectionTimer.RemainingTime(Runner) ?? 0f;
        HudFeedback.SetProtection(protectionLeft, spawnProtectionTime);

        // Use the same speed reference as the jets. Input indicates sprint intent,
        // but the gun follows actual travel through turns, wall stops and takeoff.
        float speedScale = ThrusterSpeedScale;
        Vector3 localTravel = transform.InverseTransformDirection(Velocity) / speedScale;
        Vector2 travel = new Vector2(localTravel.x, localTravel.z);
        float pace = Mathf.InverseLerp(WalkSpeed, SprintSpeed, travel.magnitude);
        float sprintTarget = GameInput.SprintWanted && Grounded && !Crouched && travel.y > 0f ? pace : 0f;
        bool pause = GameInput.PausePressed;

        if (pause)
        {
            if (pauseMenu == null) pauseMenu = FindAnyObjectByType<Pause>();
            if (pauseMenu != null) pauseMenu.TogglePause();
        }
        PauseWhenBrowserReleasesMouse();
        if (Pause.paused || IsDowned || Dead || (manager != null && manager.Deploying))
        {
            travel = Vector2.zero;
            sprintTarget = 0f;
            pace = 0f;
        }

        // The gun sits lower while crouching, and lower still while sliding
        weaponParentCurrentPosition = weaponParentorigin;
        if (Sliding) weaponParentCurrentPosition += Vector3.down * slideAmount;
        else if (Crouched) weaponParentCurrentPosition += Vector3.down * crouchAmount;

        UpdateWeaponHover(Vector2.ClampMagnitude(travel / Mathf.Max(1f, WalkSpeed), 1f), sprintTarget);
        UpdateCamera(travel, pace);

        //UI Refreshes
        RefreshDownedOverlay();
        RefreshHealthBar();
        weapon.RefreshAmmo(uiAmmo);
    }

    // On phones and tablets below High shadows, other drones beyond ShadowDropRange of the view cast
    // no shadows (their ground glow still grounds them): every part of a drone, its gun and cap is a
    // shadow-caster draw of its own. Back within ShadowKeepRange they cast again. Left alone while
    // spawn protection's ghost holds the parts' own shadow settings (EndGhost restores those).
    private const float ShadowDropRange = 14f, ShadowKeepRange = 12f, ShadowPartsRecheck = 1f;
    private readonly List<Renderer> shadowParts = new List<Renderer>();
    private static readonly List<Renderer> shadowScan = new List<Renderer>();
    private bool distantShadowsOff;
    private float shadowPartsCheckedAt;

    private void UpdateDistantShadows()
    {
        if (ghosted != null) return;
        bool budget = GameSettings.HasMobileVideo && BrowserGraphics.EffectiveShadows < 2;
        Camera view = budget ? Manager.ViewCamera : null;
        bool off = distantShadowsOff;
        if (view == null) off = false;
        else
        {
            float range = distantShadowsOff ? ShadowKeepRange : ShadowDropRange;
            off = (transform.position - view.transform.position).sqrMagnitude > range * range;
        }
        if (off == distantShadowsOff && (!off || Time.unscaledTime - shadowPartsCheckedAt < ShadowPartsRecheck)) return;
        if (off)
        {
            // Also catches parts made since the last look (a gun form shown for the first time, a new cap)
            shadowPartsCheckedAt = Time.unscaledTime;
            GetComponentsInChildren(true, shadowScan);
            foreach (Renderer r in shadowScan)
            {
                if (r.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.On) continue;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                shadowParts.Add(r);
            }
            shadowScan.Clear();
        }
        else
        {
            foreach (Renderer r in shadowParts)
                if (r != null) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            shadowParts.Clear();
        }
        distantShadowsOff = off;
    }

    // On phones and tablets below High quality, other drones beyond InkDropRange of the view lose the cel
    // shading's dark ink outline (ToonInkPass draws ink only for ToonInkPass.NearInk), an extra draw for every
    // part of a drone, its gun and cap, a pixel or two wide that far out. Their coloured enemy lines stay.
    // Back within InkKeepRange the ink returns. Rendering layers light nothing here (light layers are off).
    private const float InkDropRange = 20f, InkKeepRange = 18f;
    private readonly List<(Renderer Part, uint Mask)> inkParts = new List<(Renderer, uint)>();
    private bool distantInkOff;
    private float inkPartsCheckedAt;

    private void UpdateDistantInk()
    {
        bool budget = ToonLook.Inked && GameSettings.HasMobileVideo && QualitySettings.GetQualityLevel() < 2;
        Camera view = budget ? Manager.ViewCamera : null;
        bool off = false;
        if (view != null)
        {
            float range = distantInkOff ? InkKeepRange : InkDropRange;
            off = (transform.position - view.transform.position).sqrMagnitude > range * range;
        }
        if (off == distantInkOff && (!off || Time.unscaledTime - inkPartsCheckedAt < ShadowPartsRecheck)) return;
        if (off)
        {
            // Also catches parts made since the last look (a gun form shown for the first time, a new cap)
            inkPartsCheckedAt = Time.unscaledTime;
            GetComponentsInChildren(true, shadowScan);
            foreach (Renderer r in shadowScan)
            {
                if ((r.renderingLayerMask & ToonInkPass.NearInk) == 0) continue;
                inkParts.Add((r, r.renderingLayerMask));
                r.renderingLayerMask = (r.renderingLayerMask & ~ToonInkPass.NearInk) | ToonInkPass.FarInk;
            }
            shadowScan.Clear();
        }
        else
        {
            foreach ((Renderer part, uint mask) in inkParts)
                if (part != null) part.renderingLayerMask = mask;
            inkParts.Clear();
        }
        distantInkOff = off;
    }

    // Deployed from the sky: a star blink where the drone appears (the one it vanished in at the lobby
    // launch), a streak in its colour behind it on the way down and sparks where it touches down.
    // Under a roof it warps in through a column that lasts this many times longer than a respawn's.
    private const float DeploymentWarpStretch = 2.2f, ArrivalStarSize = 5f;
    private TrailRenderer arrivalStreak;

    private void BeginSkyArrival()
    {
        StarBlink.Spawn(transform.position, ArrivalStarSize);
        if (arrivalStreak == null)
            arrivalStreak = HoverVisuals.CreateArrivalStreak(transform, Vector3.up * (bodyBottom + 0.9f), warpColor);
    }

    private void UpdateSkyArrival()
    {
        if (arrivalStreak == null) return;
        bool landed = IsGrounded;
        if (!landed && manager != null && manager.Deploying) return;
        // Left behind to fade where the drone came down
        arrivalStreak.emitting = false;
        arrivalStreak.transform.SetParent(null, true);
        Destroy(arrivalStreak.gameObject, arrivalStreak.time);
        arrivalStreak = null;
        if (landed) KillSpark.SpawnSmall(transform.position + Vector3.up * (bodyBottom + 0.1f), Vector3.up, warpColor, GameSettings.ReducedMotion ? 3 : 9);
    }

    // The field of view being eased towards its target, before a shot's punch is added
    private float smoothedFov;
    // How far the gun model is zoomed to the eye (0 hip to 1 scoped), and the last scoped form's zoom
    private float scopeModelBlend, scopeViewmodelFov;
    internal float SightFov => SightBlend > .001f ? smoothedFov : 0f;
    internal float SightBlend { get; private set; }

    // Cosmetic speed reference for propulsion, accounting for weapon weight and co-op speed upgrades.
    // Reading existing state only; no change to movement simulation or network schema.
    internal float ThrusterSpeedScale => Mathf.Max(0.1f,
        (weapon != null && weapon.Object != null && weapon.Object.IsValid ? weapon.MoveSpeedMultiplier() : 1f)
        * CoopRules.SpeedScale(Upgrades) * StationRules.SpeedScale(Mods));

    internal float FlightRoll { get; private set; }

    // The local pilot's own air dash firing: a short jolt and a quick widening of the view
    internal void DashKick()
    {
        if (look != null && !weapon.isAiming && !GameSettings.ReducedMotion) look.FireKick(.7f, 4f);
    }

    // Field of view and camera height: wider at sprinting speed and while sliding, lower while crouching
    private void UpdateCamera(Vector2 travel, float pace)
    {
        // Picks up changes made in the settings menu
        baseFOV = GameSettings.Fov;
        float t = Time.deltaTime;

        // One target field of view per frame. (Easing towards the normal one and then towards the
        // aiming one every frame made the two fight: the zoom stopped partway, at a point that
        // depended on the frame rate.)
        bool flightEffects = !weapon.isAiming && GameSettings.ScreenShake && !GameSettings.ReducedMotion &&
            !IsDowned && !Dead && !Pause.paused;
        if (flightEffects)
        {
            float lateral = travel.x / Mathf.Max(1f, SprintSpeed);
            float roll = -Mathf.Clamp(lateral, -1f, 1f) * (Sliding ? 1.5f : 1.05f);
            FlightRoll = Mathf.Lerp(FlightRoll, roll, 1f - Mathf.Exp(-12f * t));
        }
        else FlightRoll = 0f;
        float targetFov = baseFOV;
        // Release the magnified view at the same rate as the scope model,
        // including a cancelled aim or form swap.
        Gun aimedGun = weapon.isAiming ? weapon.CurrentGun : null;
        bool scopedAim = aimedGun != null && aimedGun.scopeFov > 0f;
        float fovSpeed = LookRules.SightRate(smoothedFov, baseFOV * AimFovMultiplier, scopedAim);
        if (scopedAim) targetFov = GameSettings.ScopeFov;
        else if (weapon.isAiming) targetFov = baseFOV * AimFovMultiplier;
        else if (flightEffects)
        {
            // A sense of speed, from how fast the body really moves (so it grows as sprinting spools up
            // and never flickers on a stair), and a little more while sliding. Off with CAMERA EFFECTS.
            // Retain the sense of speed on a slide jump until excess speed bleeds off.
            float speedNow = travel.magnitude;
            float slide = RenderedSlideAmount * Mathf.InverseLerp(WalkSpeed * crouchModifier, SprintSpeed, speedNow);
            float carry = Grounded ? 0f : Mathf.InverseLerp(SprintSpeed, SprintSpeed * 1.25f, speedNow);
            targetFov += Mathf.Max(SlideFovBoost * slide, SprintFovBoost * pace + (SlideFovBoost - SprintFovBoost) * carry);
            // An air dash's burst widens it further while it lasts
            if (AirDashTick != 0) targetFov += DashFovBoost * Mathf.InverseLerp(SprintSpeed * 1.2f, SprintSpeed * 1.7f, speedNow);
        }
        if (flightEffects && hoverVisuals != null) targetFov -= 1.6f * hoverVisuals.LandingPulse;
        targetFov = Mathf.Min(targetFov, MaxCameraFov);
        // Eased on its own, so a shot's brief widening (Look.FovKick, on top) doesn't feed back into it.
        // The same at any frame rate (as it felt at 60 frames a second).
        if (smoothedFov <= 0f) smoothedFov = normalCam.fieldOfView;
        smoothedFov = Mathf.Lerp(smoothedFov, targetFov, LookRules.Ease(fovSpeed, t));
        SightBlend = Mathf.Lerp(SightBlend, weapon.isAiming ? 1f : 0f, LookRules.Ease(fovSpeed, t));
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

        // Scoped guns also zoom the gun model, so the scope comes up to the eye while aiming. Blended by
        // magnification (the tangent of half the angle) rather than by angle, with an eased curve, so the
        // scope grows and shrinks evenly instead of jumping most of the way in the first frames.
        if (viewmodelCam != null)
        {
            Gun currentGun = weapon.CurrentGun;
            bool scoped = weapon.isAiming && currentGun != null && currentGun.scopeViewmodelFov > 0f;
            if (currentGun != null && currentGun.scopeViewmodelFov > 0f) scopeViewmodelFov = currentGun.scopeViewmodelFov;
            scopeModelBlend = LookRules.ScopeBlend(scopeModelBlend, scoped, t);
            float lens = currentGun != null && currentGun.scopeViewmodelFov <= 0f
                ? LookRules.IronSightLens(viewmodelFov, SightBlend) : viewmodelFov;
            viewmodelCam.fieldOfView = LookRules.ScopeLens(lens, scopeViewmodelFov, scopeModelBlend);
        }
    }

    // How far a third-person gun can be pulled back from a wall, and how much it tips up when fully back
    private const float GunTuckMax = 0.6f, GunTuckTilt = 25f, GunTuckRadius = 0.05f;
    private float gunTuck;
    private Quaternion gunAim = Quaternion.identity;

    // Other players' guns tilt up and down with where they look, and pull back from walls (PoseGunAgainstWalls)
    private void RefreshMultiplayerState()
    {
        // Already smooth (interpolated like the body), so no extra easing that would trail behind it
        float pitch = RenderedPitch();
        gunAim = Quaternion.AngleAxis(-pitch, Vector3.right);
        PoseGunAgainstWalls(weaponParent, weaponParentorigin, pitch,
            !Dead && weapon != null && weapon.lineRend != null ? weapon.lineRend.transform : null, ref gunTuck, Time.deltaTime);
    }

    // Aims a third-person gun mount (another player's, or a drone's in a kill replay) and pulls it back,
    // tipping up, when the barrel would poke through a wall: a sphere cast from the drone's middle to
    // where the muzzle would be. Local only, so it needs no network traffic and doesn't touch hit detection.
    internal static void PoseGunAgainstWalls(Transform gunMount, Vector3 rest, float pitch, Transform muzzle, ref float tuck, float dt)
    {
        Quaternion aim = Quaternion.AngleAxis(-pitch, Vector3.right);
        float want = 0f;
        Transform body = gunMount.parent;
        if (body != null && muzzle != null)
        {
            Vector3 from = body.TransformPoint(new Vector3(0f, rest.y, 0f));
            Vector3 to = body.TransformPoint(rest + aim * gunMount.InverseTransformPoint(muzzle.position));
            Vector3 path = to - from;
            float reach = path.magnitude;
            if (reach > 0.01f && Physics.SphereCast(from, GunTuckRadius, path / reach, out RaycastHit hit, reach,
                WorldMask, QueryTriggerInteraction.Ignore))
                want = Mathf.Min(reach - hit.distance, GunTuckMax);
        }
        tuck = Mathf.Lerp(tuck, want, LookRules.Ease(want > tuck ? 20f : 8f, dt));

        gunMount.localRotation = Quaternion.AngleAxis(-pitch - GunTuckTilt * tuck / GunTuckMax, Vector3.right);
        gunMount.localPosition = rest - aim * Vector3.forward * tuck;
    }

    // Where a point on this player's gun would be without the wall pull-back, so the kill replay
    // (which draws the gun without it) starts the beam at its drawn muzzle
    internal Vector3 UntuckedGunPoint(Vector3 point)
    {
        if (IsLocal || gunTuck <= 0f || weaponParent.parent == null) return point;
        return weaponParent.parent.TransformPoint(weaponParentorigin + gunAim * weaponParent.InverseTransformPoint(point));
    }

    // Reads Crouched and Pitch from the two snapshots the body is being drawn between (Fusion moves the
    // body itself through them with NetworkTransform). The newest values are ahead of the drawn body:
    // for another player by the interpolation delay, about 100 ms, so they'd crouch visibly before
    // getting there, and before the hitboxes the shooter's shots are checked against do.
    private PropertyReader<NetworkBool> crouchedReader, slidingReader, groundedReader;
    private PropertyReader<Vector3> velocityReader;
    private PropertyReader<float> pitchReader;
    private bool readersReady;

    private void SetUpRenderReaders()
    {
        crouchedReader = GetPropertyReader<NetworkBool>(nameof(Crouched));
        slidingReader = GetPropertyReader<NetworkBool>(nameof(Sliding));
        groundedReader = GetPropertyReader<NetworkBool>(nameof(Grounded));
        velocityReader = GetPropertyReader<Vector3>(nameof(Velocity));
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

    // Use the same snapshot pair as the drawn stance; local prediction uses the current state.
    internal void RenderedPropulsion(out Vector3 velocity, out bool grounded, out bool sliding)
    {
        velocity = Velocity;
        grounded = Grounded;
        sliding = Sliding;
        if (IsLocal || !readersReady || !TryGetSnapshotsBuffers(out NetworkBehaviourBuffer from, out NetworkBehaviourBuffer to, out float alpha)) return;
        (Vector3 before, Vector3 after) = velocityReader.Read(from, to);
        velocity = Vector3.Lerp(before, after, alpha);
        (NetworkBool groundBefore, NetworkBool groundAfter) = groundedReader.Read(from, to);
        (NetworkBool slideBefore, NetworkBool slideAfter) = slidingReader.Read(from, to);
        grounded = alpha < .5f ? groundBefore : groundAfter;
        sliding = alpha < .5f ? slideBefore : slideAfter;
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

    // The player's profile name comes from the host's scoreboard (no name is drawn over the drone)
    private void RefreshNameTag()
    {
        if (manager == null) return;
        string name = manager.GetPlayerName(ActorId);
        if (name == shownName) return;
        shownName = name;
        playerProfile = new ProfileData(name, manager.GetPlayerLevel(ActorId), 0, 150f, 150f);
    }

    private const float SpawnRaiseTime = 0.4f;

    // The gun floats in front of you instead of bobbing with footsteps: a slow drift in a figure of eight,
    // trailing a little behind your movement and tilting as you strafe, with inertia on landing, sliding,
    // starting and stopping. Much smaller while aiming. It's raised into view on spawning and carried
    // lower, canted across the body, while sprinting.

    private void UpdateWeaponHover(Vector2 travel, float sprintTarget)
    {
        float dt = Time.deltaTime;
        // None at all through a scope: the gun is enlarged to the eye, so any drift is magnified
        Gun held = weapon.CurrentGun;
        float seated = LookRules.SightPose(SightBlend);
        float movement = GameSettings.ReducedMotion ? .3f : 1f;
        float aimAdjust = Mathf.Lerp(1f, held != null && held.scopeViewmodelFov > 0f ? 0f : .06f, seated) * movement;

        hoverCounter += dt;
        Vector3 drift = new Vector3(Mathf.Sin(hoverCounter * 0.9f) * 0.012f, Mathf.Sin(hoverCounter * 1.8f) * 0.01f, 0f);

        float trailAmount = Sliding ? .06f : Crouched ? .015f : Mathf.Lerp(.03f, .045f, sprintTarget);
        weaponTrail = Vector2.Lerp(weaponTrail, travel * trailAmount, LookRules.Ease(7f, dt));
        // Moving forward pulls the gun back and slightly down; strafing slides it the other way
        Vector3 trail = new Vector3(-weaponTrail.x, -Mathf.Abs(weaponTrail.y) * 0.4f, -weaponTrail.y);

        // The gun rides the drone's hover cushion: it dips on landing and settles (the camera doesn't
        // move, so aiming is unaffected)
        float cushion = hoverVisuals != null ? hoverVisuals.Suspension * 0.6f : 0f;

        // Sprinting carries the gun lower and canted across the body, out of the way
        if (weapon.isAiming || Sliding) sprintTarget = 0f;
        sprintPose = Mathf.MoveTowards(sprintPose, sprintTarget, dt / (sprintTarget > sprintPose ? .13f : .1f));
        float sprint = Mathf.SmoothStep(0f, 1f, sprintPose) * (1f - seated) * movement;

        // A new life: the gun comes up into view from below (not with reduced motion)
        float raise = GameSettings.ReducedMotion ? 0f : 1f - Mathf.SmoothStep(0f, 1f, (Time.time - spawnedAt) / SpawnRaiseTime);

        // Inertia: the gun lags a change of the drone's velocity and springs back with a little
        // overshoot, so it dips and nods on landing, swings on into a sudden stop, is shoved back
        // by the burst into a slide and settles after it. Canted across the body while sliding.
        Vector3 inertia = UpdateGunInertia(dt) * aimAdjust;
        slideCant = Mathf.MoveTowards(slideCant, Sliding && !weapon.isAiming ? 1f : 0f, dt / (Sliding ? 0.12f : 0.2f));
        float cant = Mathf.SmoothStep(0f, 1f, slideCant) * (1f - seated) * movement;

        Vector3 target = weaponParentCurrentPosition + (drift + trail) * aimAdjust + Vector3.up * (cushion * aimAdjust)
            + new Vector3(-0.02f, -0.04f, -0.02f) * sprint + new Vector3(0f, -0.28f, -0.12f) * raise
            + inertia + new Vector3(-0.012f, 0f, 0f) * cant;
        Quaternion pose = Quaternion.Euler(8f * sprint + 30f * raise - inertia.y * 160f + inertia.z * 60f, inertia.x * 90f - 14f * sprint,
            -travel.x * 3f * aimAdjust + 10f * sprint - inertia.x * 140f + 9f * cant);
        if (raise > 0f)
        {
            // Straight to the raise's own curve, rather than easing after it
            weaponParent.localPosition = target;
            weaponParent.localRotation = pose;
            return;
        }
        weaponParent.localPosition = Vector3.Lerp(weaponParent.localPosition, target, LookRules.Ease(Mathf.Lerp(8f, 26f, seated), dt));
        weaponParent.localRotation = Quaternion.Slerp(weaponParent.localRotation, pose, LookRules.Ease(Mathf.Lerp(6f, 26f, seated), dt));
    }

    // The gun's inertia offset, along the body's axes: the eased velocity minus the current one
    // (positive along a direction the drone just stopped moving in), sprung towards with overshoot.
    // From the predicted velocity the local player already has: cosmetic only, nothing networked.
    private Vector3 UpdateGunInertia(float dt)
    {
        // Eased in world space, so turning while moving doesn't swing the gun; only the lag is
        // turned into the body's axes
        Vector3 velocity = Velocity;
        easedVelocity = Vector3.Lerp(easedVelocity, velocity, LookRules.Ease(9f, dt));
        Vector3 lag = transform.InverseTransformDirection(easedVelocity - velocity);
        float motion = GameSettings.ReducedMotion ? 0.4f : 1f;
        Vector3 want = Vector3.ClampMagnitude(new Vector3(lag.x * 0.003f, lag.y * 0.0028f, lag.z * 0.0035f), 0.045f) * motion;
        // A stiff spring, a touch under critical damping; capped steps keep it stable through a hitch
        float remaining = Mathf.Min(dt, .1f);
        while (remaining > 0f)
        {
            float step = Mathf.Min(remaining, 1f / 120f);
            gunInertiaSpeed += ((want - gunInertia) * 260f - gunInertiaSpeed * 20f) * step;
            gunInertia += gunInertiaSpeed * step;
            remaining -= step;
        }
        return gunInertia;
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
}
