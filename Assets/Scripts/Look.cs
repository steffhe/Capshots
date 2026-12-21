using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Mouse and stick look for the local player. Keeps the view as a yaw and pitch angle, which are
// sent to the host with the player's input (see InputCollector) and also applied here every frame,
// so turning never waits for the network. The mouse is read once per frame (SampleLook), by whichever
// comes first, this script or the input sent for a tick, so shots always go where the crosshair is
// drawn that frame. No smoothing or acceleration is applied. Camera effects (firing shake, kill punch)
// only roll the view, which keeps the crosshair on the real aim; their up and sideways kick goes to
// the gun model instead.
public class Look : MonoBehaviour
{

    #region Variables
    public static bool cursorLocked = true;

    public Transform player;
    public Transform cam;
    public Transform weapon;

    public float xSensitivity;
    public float ySensitivity;
    public float maxAngle;

    private Quaternion camCenter;

    // Mouse input is already a per-frame movement, so it must not be scaled by Time.deltaTime.
    // This fixed scale keeps existing sensitivity values feeling the same as they did at 60 FPS.
    private const float SensitivityScale = 1f / 60f;

    [Header("Recoil")]
    // How fast the view snaps to a new kick, and how fast it settles back afterwards
    public float recoilSnappiness = 25f;
    public float recoilRecovery = 7f;

    private Vector2 recoilTarget;   // x = pitch up, y = yaw right, in degrees
    private Vector2 recoilCurrent;
    // How fast the view settles back after the last kick: the gun form's own (Gun.kickRecovery), or
    // recoilRecovery for kicks that don't say
    private float currentRecovery = -1f;

    [Header("Firing shake")]
    // Each shot's shake of the view (Gun.shake) and widening of the field of view (Gun.fovPunch): short
    // and separate from the kill punch, so firing never cuts a kill's shake short. The view rolls and
    // the gun kicks (ApplyView); where you aim (Yaw, Pitch) and the crosshair don't move.
    public float fireShakeTime = 0.16f;
    public float fovKickRecovery = 14f;
    private float fireShakeStrength;
    private float fireShakeAge = 1f;
    private float fireShakeSeed;
    // Degrees added to the field of view right now (Player adds it), dying away after each shot
    public float FovKick { get; private set; }

    [Header("Kill punch")]
    // A short shake on a kill: the view rolls and the gun kicks (ApplyView); where you aim (Yaw, Pitch)
    // and the crosshair don't move.
    public float punchTime = 0.35f;
    private float punchStrength;
    private float punchAge = 1f;
    private float punchSeed;

    // Where the player looks, in degrees. Yaw turns the body; pitch (positive = up) tilts the camera.
    public float Yaw { get; private set; }
    public float Pitch { get; private set; }

    private Player owner;
    private Weapon weaponComponent;
    private bool initialized;
    // The frame the mouse was last read in (SampleLook)
    private int sampledFrame = -1;

    // Degrees turned per count of mouse movement at a sensitivity setting
    public static float DegreesPerCount(float sensitivity) => sensitivity * GameInput.MouseScale * SensitivityScale;

    #endregion

    #region MonoBehaviour Callbacks

    void Awake()
    {
        camCenter = cam.localRotation;
        weaponComponent = GetComponent<Weapon>();
        owner = GetComponent<Player>();
    }

    // Called by Player when the local player spawns, facing the spawn point's direction
    public void Initialize(float yaw)
    {
        Yaw = yaw;
        Pitch = 0f;
        recoilTarget = recoilCurrent = Vector2.zero;
        currentRecovery = -1f;
        fireShakeAge = fireShakeTime;
        FovKick = 0f;
        tracked = null;
        aligned = false;
        initialized = true;
    }

    // Update is called once per frame
    void Update()
    {
        if (!initialized || owner == null || !owner.IsLocal) return;

        // The firing punch dies away even while paused, so it never sticks
        FovKick = Mathf.Lerp(FovKick, 0f, 1f - Mathf.Exp(-Time.deltaTime * fovKickRecovery));

        if (Pause.paused) return;

        SampleLook();
        UpdateCursorLock();
    }

    // Turns the view by this frame's mouse and stick movement and recoil, once per frame. Called from
    // Update and from InputCollector before it sends Yaw and Pitch, whichever runs first: Fusion may
    // gather a tick's input before this script's Update, and the shot would then use last frame's aim.
    private double sampleStarted;

    public void SampleLook()
    {
        if (!initialized || owner == null || !owner.IsLocal || Pause.paused) return;
        // Fusion can poll before EnhancedTouch. Do not consume yesterday's drag twice.
        if (TouchControls.UsingTouch && TouchControls.PendingFrame) return;
        if (sampledFrame == Time.frameCount) return;
        sampledFrame = Time.frameCount;
        sampleStarted = FpsCounter.BenchmarkRunning ? Time.realtimeSinceStartupAsDouble : 0d;

        // Sensitivity is changed in the settings menu and saved in the profile
        xSensitivity = GameSettings.XSensitivity;
        ySensitivity = GameSettings.YSensitivity;

        ApplyRecoil();

        Vector2 look = LookInput();
        if (GameSettings.InvertY) look.y = -look.y;
        look = AssistTouch(look);
        Yaw = Mathf.Repeat(Yaw + look.x, 360f);
        Pitch = Mathf.Clamp(Pitch + look.y, -maxAngle, maxAngle);
    }

    // After Fusion has placed the body for this frame, turn it and the camera to the newest view,
    // so looking around stays as responsive as it was before networking was added
    void LateUpdate()
    {
        if (!initialized || owner == null || !owner.IsLocal) return;
        ApplyView();
        if (sampleStarted > 0d && sampledFrame == Time.frameCount) FpsCounter.ViewApplied(sampleStarted);
    }

    #endregion

    #region Private Methods

    // Gamepad stick: degrees a second at a full push, times the STICK SENSITIVITY setting, and the
    // response curve's exponent (LookRules.StickResponse). Independent of the mouse sensitivity.
    public const float StickYawSpeed = 180f;
    public const float StickPitchSpeed = 120f;
    private const float StickCurve = 2f;

    // This frame's turn in degrees (x yaw, y pitch up) from the mouse, a touch drag and a gamepad stick,
    // slowed while aiming
    Vector2 LookInput()
    {
        Vector2 curved = LookRules.StickResponse(GameInput.StickLookValue, StickCurve);
        Vector2 stick = new Vector2(curved.x * StickYawSpeed, curved.y * StickPitchSpeed) * GameSettings.StickSensitivity * Time.deltaTime;
        Vector2 pointer = GameInput.MouseLookValue;
        if (stick.sqrMagnitude > 0f) stick *= AimSlowdown();
        if (TouchControls.UsingTouch && GameSettings.TouchAdaptive)
            pointer *= AimAssist.DragGain(pointer.magnitude * GameSettings.DefaultSensitivity * SensitivityScale /
                Mathf.Max(.001f, Time.unscaledDeltaTime));
        Vector2 look = TouchControls.UsingTouch
            ? pointer * (GameSettings.DefaultSensitivity * SensitivityScale * GameSettings.TouchHip) + TouchControls.GyroLook
            : new Vector2(pointer.x * xSensitivity, pointer.y * ySensitivity) * SensitivityScale + stick;

        // Aiming zooms in, so turning slows by as much as the view narrows (the same mouse movement
        // sweeps the same distance on screen), then the player's own aim multiplier on top
        unzoomedTurn = look.magnitude;
        if (weaponComponent != null) look *= AimZoomSensitivity();

        return look;
    }

    // How much slower turning is while aiming the current gun: its scope's view, or the plain aim zoom
    float AimZoomSensitivity()
    {
        float baseFov = GameSettings.Fov;
        // Follow the rendered lens both into and out of ADS. Exclude sprint widening
        // and shot punch so neither changes the player's ordinary turn speed.
        float view = owner != null ? owner.SightFov : 0f;
        if (view <= 0f || view >= baseFov) return 1f;
        float zoom = LookRules.ZoomSensitivity(view, baseFov);
        float sensitivity = TouchControls.UsingTouch ? GameSettings.TouchAds : GameSettings.AdsSensitivity;
        if (TouchControls.UsingTouch && weaponComponent.CurrentGun != null && weaponComponent.CurrentGun.scopeFov > 0f)
            sensitivity *= GameSettings.TouchScope;
        return zoom * Mathf.Lerp(1f, sensitivity, owner.SightBlend);
    }

    private Component tracked;
    private Vector2 bearing;
    private bool aligned;
    private double alignmentTime;
    private float unzoomedTurn;

    private bool Eligible(Player p, Manager m) =>
        p != null && p != owner && p.Object != null && p.Object.IsValid && p.Runner == owner.Runner &&
        !p.IsDead && !p.IsDowned && !p.IsProtected && m.AreEnemies(owner.ActorId, p.ActorId);

    private bool Eligible(InfectedDrone d, Manager m) =>
        m.IsCoop && d != null && !d.IsDead && d.Runner == owner.Runner && !d.Latched;

    private static Vector3 AimPoint(Player p) => p.EyePosition - Vector3.up * .45f;
    private static Vector3 AimPoint(InfectedDrone d) => d.transform.position + Vector3.up * 1.1f;

    private static bool OnRay(Vector3 ray, Vector3 delta, out float depth)
    {
        depth = Vector3.Dot(ray, delta);
        return depth > 0f && delta.sqrMagnitude <= AimAssist.Range * AimAssist.Range &&
            (delta - ray * depth).sqrMagnitude < .0784f;
    }

    // An early poll can reuse the last view, but the target and cover may have moved.
    internal float TouchDistance { get; private set; }
    internal bool TouchOnTarget
    {
        get
        {
            if (!aligned || tracked == null || owner == null || !owner.IsLocal || owner.IsProtected ||
                owner.IsDead || owner.IsDowned || !TouchControls.CombatActive) return false;
            if (sampledFrame != Time.frameCount && (!TouchControls.PendingFrame ||
                sampledFrame != Time.frameCount - 1 || Time.realtimeSinceStartupAsDouble - alignmentTime > .08)) return false;

            Manager m = Manager.Instance;
            Vector3 point;
            if (tracked is Player p && Eligible(p, m)) point = AimPoint(p);
            else if (tracked is InfectedDrone d && Eligible(d, m)) point = AimPoint(d);
            else return false;

            Vector3 eye = owner.EyePosition;
            Vector3 ray = Quaternion.Euler(-Pitch, Yaw, 0f) * Vector3.forward;
            TouchDistance = Vector3.Distance(eye, point);
            return OnRay(ray, point - eye, out float depth) &&
                !Physics.Linecast(eye, point, Player.WorldMask, QueryTriggerInteraction.Ignore) &&
                !Physics.Linecast(eye, eye + ray * depth, Player.WorldMask, QueryTriggerInteraction.Ignore);
        }
    }

    Vector2 AssistTouch(Vector2 input)
    {
        aligned = false;
        Component previous = tracked;
        tracked = null;
        if (!TouchControls.CombatActive || owner.IsDead || owner.IsDowned) return input;
        int preset = GameSettings.TouchAssist;
        bool auto = GameSettings.TouchAutoFire && !owner.IsProtected;
        bool steering = input.sqrMagnitude > .000001f || TouchControls.MoveValue.sqrMagnitude > .01f;
        if (!auto && (!steering || preset == 0)) return input;

        Manager m = Manager.Instance;
        Vector3 eye = owner.EyePosition;
        Vector3 forward = Quaternion.Euler(-Pitch, Yaw, 0f) * Vector3.forward;
        Gun gun = weaponComponent != null ? weaponComponent.CurrentGun : null;
        bool scope = gun != null && gun.scopeFov > 0f && owner.SightBlend > .1f;
        float dt = Time.unscaledDeltaTime;
        float speed = unzoomedTurn / Mathf.Max(.001f, dt);
        float best = 0f, weight = 0f;
        Vector3 target = default;

        void Consider(Component candidate, Vector3 point)
        {
            Vector3 delta = point - eye;
            float depth = Vector3.Dot(forward, delta);
            if (depth <= .01f || depth > AimAssist.Range) return;
            float lateral = (delta - forward * depth).sqrMagnitude;
            if (lateral > .09f + depth * depth * .1f) return;
            float distance = delta.magnitude;
            if (distance > AimAssist.Range) return;
            float w = AimAssist.TouchWeight(preset, Vector3.Angle(forward, delta), distance, speed, scope);
            // Prefer the current visible body during a crossing, but never retain beyond the cone.
            float rank = w;
            if (candidate == previous && w > .05f && speed < 85f) rank += .22f;
            if (auto && lateral < .09f) rank += 2f - lateral;
            if (rank <= best || Physics.Linecast(eye, point, Player.WorldMask, QueryTriggerInteraction.Ignore)) return;
            best = rank;
            weight = w;
            tracked = candidate;
            target = delta;
        }

        foreach (Player p in Player.All)
            if (Eligible(p, m)) Consider(p, AimPoint(p));
        if (m.IsCoop)
            foreach (InfectedDrone d in InfectedDrone.All)
                if (Eligible(d, m)) Consider(d, AimPoint(d));
        if (tracked == null) return input;

        // Follow a fraction of relative motion only. Never steer towards an absolute aim point.
        Vector2 next = new Vector2(Mathf.Atan2(target.x, target.z), Mathf.Asin(Mathf.Clamp(target.normalized.y, -1f, 1f))) * Mathf.Rad2Deg;
        Vector2 motion = new Vector2(Mathf.DeltaAngle(bearing.x, next.x), next.y - bearing.y);
        bearing = next;
        if (steering && weight > 0f)
        {
            float strength = preset == 3 ? .67f : preset == 2 ? .55f : .32f;
            if (gun != null && gun.pellets > 1) strength *= .85f;
            float close = AimAssist.CloseTracking(target.magnitude);
            bool assistInfected = tracked is InfectedDrone && !scope && preset >= 2;
            if (assistInfected) strength += .05f * close;
            input *= 1f - strength * weight;
            if (previous == tracked && Vector2.Dot(input, motion) >= 0f)
            {
                Vector2 follow = AimAssist.FollowMotion(motion, weight, preset, scope, dt, close);
                input += assistInfected ? follow * (1f + .12f * close) : follow;
            }
        }
        if (auto && speed < 85f)
        {
            Vector3 ray = Quaternion.Euler(-Mathf.Clamp(Pitch + input.y, -maxAngle, maxAngle), Yaw + input.x, 0f) * Vector3.forward;
            alignmentTime = Time.realtimeSinceStartupAsDouble;
            aligned = OnRay(ray, target, out _);
        }
        return input;
    }

    // AimAssist's slowdown for the enemy nearest the crosshair that can be seen, or 1 for none
    float AimSlowdown()
    {
        Manager manager = Manager.Instance;
        if (owner == null || manager == null) return 1f;
        Vector3 eye = cam.position;
        Vector3 forward = cam.forward;
        float best = 1f;
        Player bestTarget = null;
        Vector3 bestPoint = Vector3.zero;
        foreach (Player p in Player.All)
        {
            if (p == null || p == owner || p.IsDead || !manager.AreEnemies(owner.ActorId, p.ActorId)) continue;
            // The middle of the body
            Vector3 point = p.transform.position + Vector3.up * 0.2f;
            Vector3 to = point - eye;
            float distance = to.magnitude;
            if (distance > AimAssist.Range) continue;
            float slowdown = AimAssist.Slowdown(Vector3.Angle(forward, to), distance);
            if (slowdown < best)
            {
                best = slowdown;
                bestTarget = p;
                bestPoint = point;
            }
        }
        if (bestTarget == null) return 1f;
        // Not through walls: only the world counts, not players, guns or hitboxes
        int world = Physics.DefaultRaycastLayers & ~((1 << Layers.LocalPlayer) | (1 << Layers.RemotePlayer) | (1 << Layers.Gun) | (1 << Layers.LocalGun) | (1 << Layers.Hitbox) | (1 << Layers.Glass));
        if (Physics.Linecast(eye, bestPoint, world, QueryTriggerInteraction.Ignore)) return 1f;
        return best;
    }

    void ApplyView()
    {
        player.rotation = Quaternion.Euler(0f, Yaw, 0f);
        // Shakes as (up, sideways, roll) degrees. The view only rolls, which turns the picture round the
        // crosshair without moving it off where shots go; the gun takes the up and sideways kick, except
        // with the sights up, where they stay on where shots go.
        Vector3 shake = KillPunch() + FireShake();
        cam.localRotation = camCenter * Quaternion.AngleAxis(Pitch, -Vector3.right) * Quaternion.Euler(0f, 0f, shake.z + owner.FlightRoll);
        float gunShake = 1f - owner.SightBlend;
        weapon.rotation = cam.rotation * Quaternion.Euler(-shake.x * gunShake, shake.y * gunShake, 0f);
    }

    // Shakes the view for a moment: strength is the first swing, in degrees
    public void Punch(float strength)
    {
        // Off in the settings for players who get motion sick
        if (!GameSettings.ScreenShake) return;
        punchStrength = strength;
        punchAge = 0f;
        punchSeed = Random.Range(0f, 100f);
    }

    // A shot's shake of the view (degrees for the first swing) and widening of the field of view
    // (degrees). Off in the settings for players who get motion sick, like the kill punch.
    public void FireKick(float shake, float fovPunch)
    {
        if (!GameSettings.ScreenShake) return;
        if (shake > 0f)
        {
            // A new shot restarts the shake, never weaker than what's still ringing from the last one
            float left = fireShakeAge < fireShakeTime ? fireShakeStrength * (1f - fireShakeAge / fireShakeTime) : 0f;
            fireShakeStrength = Mathf.Max(shake, left);
            fireShakeAge = 0f;
            fireShakeSeed = Random.Range(0f, 100f);
        }
        if (fovPunch > 0f) FovKick = Mathf.Max(FovKick, fovPunch);
    }

    // This frame's firing shake as (up, sideways, roll) degrees: a fast, tight shudder (quicker than the
    // kill punch) that's gone in fireShakeTime
    Vector3 FireShake()
    {
        if (fireShakeAge >= fireShakeTime) return Vector3.zero;
        fireShakeAge += Time.deltaTime;
        float t = fireShakeAge;
        float fade = Mathf.Exp(-t * 18f) * Mathf.Clamp01(1f - t / fireShakeTime);
        float up = Mathf.Sin(t * 90f + fireShakeSeed) * fireShakeStrength * fade;
        float side = Mathf.Sin(t * 70f + fireShakeSeed * 1.3f) * fireShakeStrength * 0.5f * fade;
        float roll = Mathf.Sin(t * 60f + fireShakeSeed * 0.7f) * fireShakeStrength * 0.9f * fade;
        return new Vector3(up, side, roll);
    }

    // This frame's kill shake as (up, sideways, roll) degrees: a quick wobble that dies away over punchTime
    Vector3 KillPunch()
    {
        if (punchAge >= punchTime) return Vector3.zero;
        punchAge += Time.deltaTime;
        float t = punchAge;
        float fade = Mathf.Exp(-t * 9f) * Mathf.Clamp01(1f - t / punchTime);
        float up = Mathf.Sin(t * 55f + punchSeed) * punchStrength * fade;
        float side = Mathf.Sin(t * 41f + punchSeed * 1.7f) * punchStrength * 0.6f * fade;
        float roll = Mathf.Sin(t * 33f + punchSeed * 0.5f) * punchStrength * 0.8f * fade;
        return new Vector3(up, side, roll);
    }

    void UpdateCursorLock()
    {
        // Touch controls have no mouse to lock, and the pause menu has its own on-screen button
        if (TouchControls.UsingTouch || (Manager.Instance != null && Manager.Instance.EndScreenHasCursor)) return;

        if (cursorLocked)
        {
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;

            if (GameInput.PausePressed)
            {
                cursorLocked = false;
            }
        }
        else {
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (GameInput.PausePressed)
            {
                cursorLocked = true;
            }
        }

    }

    // Kicks the view by the given degrees. The kick is smoothed in and then recovers back on its own.
    public void AddRecoil(float pitch, float yaw)
    {
        recoilTarget += new Vector2(pitch, yaw);
        currentRecovery = -1f;
    }

    // The same, settling back at 'recovery' a second (a gun form's own pace) instead of recoilRecovery
    public void AddRecoil(float pitch, float yaw, float recovery)
    {
        recoilTarget += new Vector2(pitch, yaw);
        currentRecovery = recovery;
    }

    void ApplyRecoil()
    {
        Vector2 previous = recoilCurrent;
        float recovery = currentRecovery > 0f ? currentRecovery : recoilRecovery;
        // Integrate the coupled follow and decay together. Two independent Lerps
        // over-apply a full target on a long frame. Preserve the 60 Hz response.
        if (recoilCurrent.sqrMagnitude + recoilTarget.sqrMagnitude < 1e-12f)
        {
            recoilCurrent = recoilTarget = Vector2.zero;
            return;
        }
        float frames = Time.deltaTime * 60f;
        if (frames <= 0f) return;
        float follow = Mathf.Clamp01(recoilSnappiness / 60f);
        float a = Mathf.Max(.001f, 1f - follow);
        float b = Mathf.Max(.001f, 1f - Mathf.Clamp01(recovery / 60f));
        float decay = Mathf.Pow(a, frames), remaining = Mathf.Pow(b, frames);
        float gain = Mathf.Abs(a - b) < .0001f ? frames * decay / a : (decay - remaining) / (a - b);
        recoilCurrent = previous * decay + recoilTarget * ((1f - a) * gain);
        recoilTarget *= remaining;

        Vector2 delta = recoilCurrent - previous;
        Pitch = Mathf.Clamp(Pitch + delta.x, -maxAngle, maxAngle);
        Yaw = Mathf.Repeat(Yaw + delta.y, 360f);
    }

    #endregion
}
