using Fusion;
using UnityEngine;

// Buttons in PlayerInputData.Buttons
public enum InputButton
{
    Jump = 0,
    Sprint = 1,
    Crouch = 2,
    Slide = 3,
    Fire = 4,
    Aim = 5,
    Reload = 6,
    Grenade = 7,
    // WeaponSlot is the automatic starting form for a new body, not the player's own choice: the host
    // may take it instantly (GunTransform.Decide)
    StartingForm = 8,
    // Grab at an enemy in reach: their cap from behind, a shove from the front (SnatchRules)
    Snatch = 9,
    AirDash = 10,
}

// Everything a player sends the host each tick. The host runs the player's movement and weapon
// from it, and the player's own game predicts the same thing locally so it feels instant.
public struct PlayerInputData : INetworkInput
{
    public NetworkButtons Buttons;
    public Vector2 Move;
    // Where the player looks, in degrees: yaw turns the body, pitch tilts the camera and gun
    public float Yaw;
    public float Pitch;
    // The gun form the player wants, as loadout index + 1, sent with every input until they pick
    // another (so one lost input can't lose a change of form). 0 = no preference (bots between changes).
    public byte WeaponSlot;
}

// Collects input every rendered frame and hands it to Fusion once per tick. A key tapped between
// two ticks is remembered until the next one, so quick presses are never lost.
public class InputCollector
{
    private bool jump, dash, crouch, slide, fire, reload, grenade, snatch;
    // The gun form asked for, kept between inputs (GunFormRequest)
    private readonly GunFormRequest form = new GunFormRequest();
    // The body the request is for: a new one starts by asking for the starting form
    private Player inputBody;
    private Weapon bodyWeapon;
    private Look bodyLook;
    private int sampledFrame = -1;
    private double firstPressAt;
    private bool lastFire, slideJump;
    private Vector2 dashDirection;

    // A new body (just spawned) starts by asking for the last form chosen, or the one picked in the settings
    private void SyncBody(Player local)
    {
        if (ReferenceEquals(local, inputBody)) return;
        Clear();
        inputBody = local;
        lastFire = false;
        bodyWeapon = local != null ? local.GetComponent<Weapon>() : null;
        bodyLook = local != null ? local.GetComponent<Look>() : null;
        if (bodyWeapon != null) form.NewBody(bodyWeapon.PreferredStartingSlot);
        else form.Clear();
    }

    public void Update()
    {
        Player local = Player.Local;
        SyncBody(local);
        if (local != null) SampleButtons(local);
    }

    // The app went to the background: drop latched presses. The form asked for stays, as in Clear.
    internal void Suspend()
    {
        Clear();
        lastFire = false;
        sampledFrame = Time.frameCount;
    }

    // Poll whichever comes first. A second simulation tick in one rendered
    // frame must not consume a tap, mouse wheel notch or touch swap twice.
    private void SampleButtons(Player local)
    {
        if (sampledFrame == Time.frameCount || TouchControls.PendingFrame) return;
        sampledFrame = Time.frameCount;
        if (GameInput.Blocked)
        {
            Clear();
            _ = GameInput.SprintWanted;
            return;
        }

        if (TouchControls.SlideJump) slideJump = true;
        if (GameInput.Pressed(GameInput.Jump)) jump = true;
        // Keep the grounded Jump tick clear of the dash bit. A second tap on
        // the very next tick must still be a fresh edge for NetworkButtons.
        if (!local.IsGrounded && GameInput.AirDashPressed)
        {
            dash = true;
            dashDirection = TouchControls.DashSwipe;
        }
        // Keeps a toggled sprint up to date every frame, so its presses are never missed
        _ = GameInput.SprintWanted;
        // One button for both: the player slides if sprinting, else crouches (Player.Move picks)
        if (GameInput.Pressed(GameInput.Crouch)) crouch = slide = true;
        if (GameInput.Pressed(GameInput.Slide)) slide = true;
        if (GameInput.Pressed(GameInput.Fire)) fire = true;
        if (GameInput.Pressed(GameInput.Reload)) reload = true;
        if (GameInput.Pressed(GameInput.Grenade)) grenade = true;
        if (GameInput.Pressed(GameInput.Snatch)) snatch = true;

        if (firstPressAt == 0d && (jump || dash || crouch || slide || fire || reload || grenade || snatch) &&
            FpsCounter.BenchmarkRunning) firstPressAt = Time.realtimeSinceStartupAsDouble;

        if (bodyWeapon == null) return;
        // Gun Game's ladder decides the form: presses there aren't a choice to remember
        if (Manager.Instance != null && Manager.Instance.IsGunGame) return;
        int count = bodyWeapon.loadout.Length;
        // Next and previous wrap round, so the touch SWAP button (next only) reaches every form. They
        // step from the form asked for, so quick notches mid-transformation all count.
        form.Step(GameInput.WeaponSwitch, bodyWeapon.EquippedIndex, count);
        int slot = TouchControls.RequestedSlot;
        if (slot >= 0 && slot < count) form.Pick(slot);
        if (GameInput.Pressed(GameInput.Weapon1)) form.Pick(0);
        if (GameInput.Pressed(GameInput.Weapon2) && count >= 2) form.Pick(1);
        if (GameInput.Pressed(GameInput.Weapon3) && count >= 3) form.Pick(2);
        if (GameInput.Pressed(GameInput.Weapon4) && count >= 4) form.Pick(3);
    }

    public PlayerInputData Take()
    {
        PlayerInputData data = default;
        Player local = Player.Local;
        SyncBody(local);
        if (local == null) return data;
        SampleButtons(local);
        if (GameInput.Blocked) Clear();

        // A quick slide swipe can arrive between two ticks. Send slide before jump.
        bool deferJump = slideJump && slide;
        if (slideJump && !deferJump) jump = true;
        data.Move = dash && dashDirection.sqrMagnitude > 0f ? dashDirection : GameInput.MoveValue;
        data.Buttons.Set(InputButton.Jump, jump);
        data.Buttons.Set(InputButton.AirDash, dash);
        data.Buttons.Set(InputButton.Sprint, GameInput.SprintWanted);
        data.Buttons.Set(InputButton.Crouch, crouch);
        data.Buttons.Set(InputButton.Slide, slide);
        data.Buttons.Set(InputButton.Fire, fire || GameInput.Held(GameInput.Fire));
        data.Buttons.Set(InputButton.Aim, GameInput.Held(GameInput.Aim));
        data.Buttons.Set(InputButton.Reload, reload);
        data.Buttons.Set(InputButton.Grenade, grenade || GameInput.Held(GameInput.Grenade));
        data.Buttons.Set(InputButton.Snatch, snatch || GameInput.Held(GameInput.Snatch));
        data.WeaponSlot = form.Slot;
        data.Buttons.Set(InputButton.StartingForm, form.IsStartingPick);

        Look look = bodyLook;
        if (look != null)
        {
            // This frame's mouse movement, even if Look hasn't run its Update yet this frame
            look.SampleLook();
            data.Yaw = look.Yaw;
            data.Pitch = look.Pitch;
        }

        if (TouchControls.CombatActive && bodyWeapon != null && !local.IsDead && !local.IsDowned)
        {
            // Keep sight intent across cooldown and burst ticks. Only pulse the fire bit when ready.
            bool tracking = GameSettings.TouchAutoFire && look != null && bodyWeapon.TouchCanAim && look.TouchOnTarget &&
                bodyWeapon.TouchInRange(look.TouchDistance);
            bool trigger = tracking && bodyWeapon.TouchFireReady && bodyWeapon.TouchAccurate(look.TouchDistance) && (!lastFire || bodyWeapon.CurrentGun.burst == 1);
            if (trigger) data.Buttons.Set(InputButton.Fire, true);
            if (GameSettings.TouchAutoAim && (tracking || data.Buttons.IsSet(InputButton.Fire)))
                data.Buttons.Set(InputButton.Aim, true);
            if (GameSettings.TouchAutoReload && bodyWeapon.TouchNeedsCell)
                data.Buttons.Set(InputButton.Reload, true);
        }
        lastFire = data.Buttons.IsSet(InputButton.Fire);
        if (firstPressAt > 0d) FpsCounter.PressSubmitted(firstPressAt);
        Clear();
        slideJump = deferJump;
        return data;
    }

    private void Clear()
    {
        // The form asked for stays: it's sent with every input
        firstPressAt = 0d;
        slideJump = false;
        dashDirection = Vector2.zero;
        jump = dash = crouch = slide = fire = reload = grenade = snatch = false;
    }
}
