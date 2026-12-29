using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Fusion;
using TMPro;
using UnityEngine.Rendering.Universal;

// Player movement: walking with acceleration, sprint, jump, crouch and slide, run by the host and
// predicted by the owner in FixedUpdateNetwork (Core/MovementRules). See docs/gameplay/player.md.
public partial class Player
{
    // Zero means recharged. Replicate the activation tick for rollback and rendered feedback.
    [Networked] private int DashTick { get; set; }
    internal int AirDashTick => Object != null && Object.IsValid ? DashTick : 0;
    internal bool DashEnabled => manager != null && (!manager.InRange || manager.FreeRange || manager.RangeAllowsDash)
        && !manager.Deploying && !manager.Ending && !IsDowned && !IsDead;

    // Presentation only. Never consult this prediction when consuming input.
    internal bool SharedDashReady { get; private set; }

    // Local input suggestion only. Normal jump buffering, clearance and collision still apply.
    internal bool TouchObstacleAhead(Vector2 move)
    {
        if (!IsLocal || !IsGrounded || IsSliding || IsDowned || IsDead || controller == null ||
            !controller.enabled || move.y < .75f || Mathf.Abs(move.x) > .45f) return false;
        Vector3 direction = transform.TransformDirection(new Vector3(move.x, 0f, move.y).normalized);
        Vector3 foot = transform.TransformPoint(controller.center) - Vector3.up * (controller.height * .5f);
        float step = controller.stepOffset + .06f;
        float reach = controller.radius + Mathf.Clamp(SprintSpeed * .14f, .45f, 1.2f);
        if (step >= .85f || !Physics.Raycast(foot + Vector3.up * step, direction, out RaycastHit face,
            reach, WorldMask, QueryTriggerInteraction.Ignore) || IsWalkableSupport(face.normal)) return false;

        // Require a walkable top, room above the head and a clear capsule over the lip.
        Vector3 above = foot + direction * (face.distance + controller.radius) + Vector3.up * .95f;
        if (!Physics.Raycast(above, Vector3.down, out RaycastHit top, .95f - step, WorldMask,
            QueryTriggerInteraction.Ignore) || !IsWalkableSupport(top.normal)) return false;
        float radius = controller.radius * .95f;
        Vector3 head = foot + Vector3.up * (controller.height - controller.radius);
        if (Physics.SphereCast(head, radius, Vector3.up, out _, 1f, WorldMask, QueryTriggerInteraction.Ignore)) return false;
        return !Physics.CheckCapsule(top.point + Vector3.up * (controller.radius + .05f),
            top.point + Vector3.up * (controller.height - controller.radius + .05f),
            radius, WorldMask, QueryTriggerInteraction.Ignore);
    }

    internal bool CanSwipeDash => DashEnabled && !IsGrounded && AirDashTick == 0 && !IsSliding &&
        !MovementRules.WithinTicks(Runner.Tick.Raw, LastGroundedTick, SecondsToTicks(coyoteTime)) &&
        !LandingWithinBuffer(new Vector2(Velocity.x, Velocity.z), Velocity.y, Runner.DeltaTime);

    private void Move(PlayerInputData input, NetworkButtons pressed)
    {
        float dt = Runner.DeltaTime;
        int tick = Runner.Tick.Raw;

        float hmove = input.Move.x;
        float vmove = input.Move.y;
        // A launch pad's flight is ballistic on the way up: steering or dashing into the structure it
        // throws you onto would end the flight under its deck. Control comes back at the top of the arc.
        if (LaunchPadRising)
        {
            if (Velocity.y > 0f) hmove = vmove = 0f;
            else LaunchPadRising = false;
        }

        bool sprint = input.Buttons.IsSet(InputButton.Sprint);
        bool crouch = pressed.IsSet(InputButton.Crouch);
        bool slide = pressed.IsSet(InputButton.Slide);

        //States
        // Ignore a nearby floor while ascending from a jump or launch pad.
        bool isgrounded = Velocity.y <= 0f && OnGround();
        if (isgrounded)
        {
            LastGroundedTick = tick;
            if (DashTick != 0) DashTick = 0;
        }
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
            horizontal = MovementRules.SteerSlide(slideDirection, horizontal.magnitude, wish * push,
                slideSteering, slideFriction, crouchSpeed, SprintSpeed * gunMultiplier, dt);
            if (horizontal.sqrMagnitude > 0.0001f) SlideDirection = new Vector3(horizontal.x, 0f, horizontal.y).normalized;
        }
        else
        {
            float wishSpeed = adjustedSpeed * LegacyStep * push;
            MovementRules.Tuning tuning = MoveTuning(gunMultiplier);
            if (DashTick != 0) tuning.airDrag = MovementRules.DashDrag(horizontal.magnitude, tuning.airSoftCap, tick - DashTick, tuning.airDrag, dt);
            Vector2 beforeThrust = horizontal;
            bool carryTakeoff = manager != null && !manager.IsCoop;
            bool groundStep = MovementRules.UseGroundStep(isgrounded, isJumping, carryTakeoff);
            float retention = MovementRules.TurnRetention(beforeThrust.magnitude, tuning.airSoftCap, push, !groundStep);
            if (groundStep)
            {
                // Above walking speed (sprinting) the thrust is gentler
                float normalSpeed = speed * LegacyStep * gunMultiplier * push;
                horizontal = MovementRules.GroundStep(horizontal, wish, wishSpeed, normalSpeed, tuning, dt);
                horizontal = MovementRules.Redirect(beforeThrust, horizontal, wish, wishSpeed, retention);
            }
            else
            {
                tuning.airAccel *= MovementRules.AirSteeringScale(beforeThrust, wish, wishSpeed, tuning.airSoftCap, push);
                horizontal = MovementRules.AirStep(horizontal, wish, wishSpeed, tuning, dt);
                // Keep a slide jump's carry during steering, without restoring air drag.
                float carry = Mathf.Max(wishSpeed, beforeThrust.magnitude - tuning.airDrag * dt);
                horizontal = MovementRules.Redirect(beforeThrust, horizontal, wish, carry, retention);

                // A shared Jump press belongs to takeoff, coyote time or a buffered
                // landing first. Only consume its buffer if the dash actually happens.
                if (pressed.IsSet(InputButton.AirDash) && !isJumping && !isgrounded &&
                    DashTick == 0 && push >= .35f && !reviving && DashEnabled &&
                    !(jumpWanted && LandingWithinBuffer(horizontal, velocity.y, dt)))
                {
                    // Along even faster travel it keeps the forward component. A sideways or reverse
                    // dash redirects at the burst's speed.
                    float dashSpeed = speed * dashModifier * LegacyStep * gunMultiplier;
                    horizontal = MovementRules.DashVelocity(horizontal, wish, dashSpeed);
                    DashTick = tick;
                    if (HasStateAuthority && Runner.IsForward)
                        manager.RecordReplayFx(KillReplayClip.FxDash, ActorId, transform.position, direction, tick);
                    JumpPressTick = 0;
                }
            }
        }
        velocity.x = horizontal.x;
        velocity.z = horizontal.y;

        // Gravity, with a small push down while standing so the controller stays on slopes and steps.
        // Deploying (held in place, some coming in from the sky), the thrusters brake the descent to a
        // soft landing instead of letting the body fall.
        if (isgrounded && velocity.y < 0f) velocity.y = -2f;
        else if (manager != null && manager.Deploying) velocity.y = -DeploymentRules.DescentSpeed(HeightAboveGround());
        else velocity.y += Physics.gravity.y * dt;

        Vector3 before = transform.position;
        controller.Move(velocity * dt + StepApart());
        CollisionFlags flags = controller.collisionFlags;
        Vector3 moved = transform.position - before;

        // Was on the ground and still heading down (stairs, a ramp, a small step): stay on it instead
        // of flying off for a tick or two, which dropped sprint and doubled the gun's spread
        if (isgrounded && !isJumping && velocity.y <= 0f && !controller.isGrounded) SnapToGround();

        // Where the body ended up this tick, so the gun's spread and the HUD follow this tick's landing
        // or take-off rather than the last one. A support probe can also hold us on a shallow descent.
        Grounded = !isJumping && velocity.y <= 0f && OnGround();
        if (Grounded && velocity.y < 0f) velocity.y = -2f;
        // Hitting a ceiling stops the jump
        if ((flags & CollisionFlags.Above) != 0 && velocity.y > 0f) velocity.y = 0f;
        // Pushing into a wall doesn't store speed: only what the body actually managed counts
        if ((flags & CollisionFlags.Sides) != 0)
        {
            horizontal = MovementRules.LimitToActual(horizontal, new Vector2(moved.x, moved.z), dt);
            velocity.x = horizontal.x;
            velocity.z = horizontal.y;
            // A glancing collision redirects a slide along the wall rather than pushing into
            // it again on the next tick. A dead stop still ends the slide normally.
            if (Sliding && horizontal.sqrMagnitude > 0.0001f)
                SlideDirection = new Vector3(horizontal.x, 0f, horizontal.y).normalized;
        }

        OutbreakLaunchPad launchPad = FindLaunchPad();
        if (launchPad == null)
        {
            LaunchPadLatched = false;
        }
        else if (controller.isGrounded && !LaunchPadLatched)
        {
            // Aimed from where the body stands on the pad, so the whole trigger lands on the same spot
            MovementRules.Tuning air = MoveTuning(gunMultiplier);
            velocity = MovementRules.PadLaunch(transform.position + Vector3.up * bodyBottom, launchPad.Landing,
                launchPad.LaunchVelocity.y, Physics.gravity.y, air.airDrag, air.airSoftCap, dt);
            DashTick = JumpPressTick = 0;
            Sliding = false;
            LastGroundedTick = 0;
            Grounded = false;
            LaunchPadLatched = true;
            LaunchPadRising = true;
            if (Runner.IsForward)
            {
                if (HasInputAuthority) launchPad.Pulse();
                if (HasStateAuthority) RPC_LaunchPadFx(launchPad.transform.position);
            }
        }

        Velocity = velocity;
        if (HasInputAuthority && Runner.IsForward)
            SharedDashReady = !Grounded && !Sliding && DashTick == 0 && push >= .35f && !reviving &&
                !MovementRules.WithinTicks(tick, LastGroundedTick, SecondsToTicks(coyoteTime)) &&
                !LandingWithinBuffer(new Vector2(velocity.x, velocity.z), velocity.y, dt);
    }

    // Queried on dash input or for the local airborne prompt. Check the footprint and the projected landing
    // point so a jump queued over a platform edge is not spent on a dash.
    private bool LandingWithinBuffer(Vector2 horizontal, float vertical, float dt)
    {
        int ticks = SecondsToTicks(jumpBufferTime);
        if (vertical > 0f || ticks <= 0) return false;
        float time = ticks * dt;
        float drop = -vertical * time - .5f * Physics.gravity.y * time * (time + dt);
        float radius = controller.radius * .9f;
        Vector3 center = transform.TransformPoint(controller.center);
        Vector3 foot = center - Vector3.up * Mathf.Max(0f, controller.height * .5f - controller.radius);
        float reach = drop + controller.radius - radius + controller.skinWidth + .15f;
        if (SupportBelow(foot, radius, reach)) return true;
        return SupportBelow(foot + new Vector3(horizontal.x, 0f, horizontal.y) * time, radius, reach);
    }

    private bool SupportBelow(Vector3 foot, float radius, float reach) =>
        Physics.SphereCast(foot, radius, Vector3.down, out RaycastHit hit, reach, WorldMask, QueryTriggerInteraction.Ignore)
            && IsWalkableSupport(hit.normal);

    // The owner already saw the predicted launch. Observers also see bot launches.
    [Rpc(RpcSources.StateAuthority, RpcTargets.All, Channel = RpcChannel.Unreliable)]
    private void RPC_LaunchPadFx(Vector3 padPosition)
    {
        if (!HasInputAuthority) OutbreakLaunchPad.PulseAt(padPosition);
    }

    private OutbreakLaunchPad FindLaunchPad()
    {
        if (OutbreakLaunchPad.Count == 0 || (manager != null && !manager.LaunchPadsPowered)) return null;
        // The Golden Cap stays on the ground: its carrier can't take a pad up
        if (manager != null && manager.IsGoldenCarrier(ActorId)) return null;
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
        return controller.isGrounded || (Physics.Raycast(groundDetector.position, Vector3.down, out RaycastHit hit, 0.15f, ground | WorldMask, QueryTriggerInteraction.Ignore)
            && IsWalkableSupport(hit.normal));
    }

    // Metres of clear air under the feet, up to a little more than the deployment's drop
    internal float HeightAboveGround()
    {
        Vector3 from = transform.position + Vector3.up * (bodyBottom + 0.3f);
        return Physics.Raycast(from, Vector3.down, out RaycastHit hit, DeploymentRules.DropHeight + 5f, ground | WorldMask, QueryTriggerInteraction.Ignore)
            ? Mathf.Max(0f, hit.distance - 0.3f) : DeploymentRules.DropHeight;
    }

    private bool IsWalkableSupport(Vector3 normal)
    {
        return normal.y >= Mathf.Cos(controller.slopeLimit * Mathf.Deg2Rad) - 0.001f;
    }

    // Offline range only: puts the local body on this mark, standing still and facing its way, on the next tick
    private Transform returnMark;

    internal void ReturnTo(Transform mark)
    {
        if (!HasStateAuthority || !IsLocal || mark == null) return;
        returnMark = mark;
        look.Initialize(mark.eulerAngles.y);
    }

    private void TakeReturn()
    {
        if (returnMark == null || !Runner.IsForward) return;
        // The CharacterController would put the body back where it was
        controller.enabled = false;
        GetComponent<NetworkTransform>().Teleport(returnMark.position, transform.rotation);
        controller.enabled = true;
        returnMark = null;
        Velocity = Vector3.zero;
        Sliding = false;
        SlideTimer = TickTimer.None;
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
        // Do not snap towards a steep side face or the edge of a wall.
        if (!IsWalkableSupport(hit.normal)) return;
        // The controller stops when it touches the ground, so moving the full distance is safe.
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
            if (part == null) continue;
            // A head can be nested below the body; don't register/activate it twice.
            foreach (Hitbox hitbox in part.GetComponentsInChildren<Hitbox>(true))
                if (hitbox != null && !found.Contains(hitbox)) found.Add(hitbox);
        }
        return found.ToArray();
    }
}
