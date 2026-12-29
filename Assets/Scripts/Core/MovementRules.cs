using UnityEngine;

// The rules for how a player's horizontal speed changes each tick: thrust towards what the input
// asks for, braking, and the weaker control in the air. Pure maths, kept apart from Player so it can
// be tested. Player.Move runs it once per simulated tick (host and the predicting owner alike), so it
// must stay deterministic: no time, no randomness, only its arguments.
//
// Velocities are horizontal, as (x, z) in a Vector2.
public static class MovementRules
{
    public const float LegacyStep = .02f;
    public const int SimulationHz = 40;

    // An air dash is a rocket burst: full speed for DashHoldTicks after the one it fires on, then a hard
    // fade to 'softCap' (sprinting speed) that's over by DashTicks. Ordinary air drag before and after.
    public const int DashHoldTicks = 4, DashTicks = 10;
    private const float DashFade = 160f;

    // The air drag of the tick 'age' ticks after a dash
    public static float DashDrag(float speed, float softCap, int age, float airDrag, float dt)
    {
        if (age <= 0 || age > DashTicks) return airDrag;
        if (age <= DashHoldTicks) return 0f;
        return speed > softCap ? Mathf.Max(airDrag, Mathf.Min(DashFade, (speed - softCap) / dt)) : airDrag;
    }

    public static Vector2 DashVelocity(Vector2 velocity, Vector2 direction, float speed)
        => direction * Mathf.Max(speed, Vector2.Dot(velocity, direction));

    // Straight, full-input PvP probes. Tick zero is takeoff. A shared jump press
    // cannot also dash on that tick. Collision sweeps belong to the scene validator.
    public static int SampleJump(Vector2[] samples, Tuning tuning, float walk, float entrySpeed,
        float jumpSpeed, float gravity, float dashSpeed, int dashTick, float rise)
    {
        if (samples == null || samples.Length < 2 || jumpSpeed <= 0f || gravity >= 0f) return 0;
        const float dt = 1f / SimulationHz;
        Vector2 velocity = Vector2.right * entrySpeed;
        float vertical = jumpSpeed;
        samples[0] = Vector2.zero;
        for (int tick = 0; tick < samples.Length - 1; tick++)
        {
            Tuning step = tuning;
            if (dashTick > 0) step.airDrag = DashDrag(velocity.magnitude, tuning.airSoftCap, tick - dashTick, tuning.airDrag, dt);
            velocity = AirStep(velocity, Vector2.right, walk, step, dt);
            if (tick > 0 && tick == dashTick)
                velocity = DashVelocity(velocity, Vector2.right, dashSpeed);
            vertical += gravity * dt;
            Vector2 previous = samples[tick];
            Vector2 next = previous + new Vector2(velocity.x, vertical) * dt;
            samples[tick + 1] = next;
            if (vertical >= 0f || next.y > rise) continue;
            if (previous.y < rise) return 0;
            samples[tick + 1] = Vector2.Lerp(previous, next, (rise - previous.y) / (vertical * dt));
            return tick + 1;
        }
        return 0;
    }

    // How fast speed changes, in m/s per second. Filled in from Player's Inspector fields.
    public struct Tuning
    {
        // Thrust up to normal (walking) speed
        public float accel;
        // Slowing to a stop with no input
        public float brake;
        // Slowing to a lower speed while still moving (letting go of sprint, crouching, aiming, the
        // end of a slide)
        public float overspeedBrake;
        // Thrust above normal speed, up to sprint speed
        public float sprintAccel;
        // Thrust in the air
        public float airAccel;
        // In the air, speed above airSoftCap bleeds off this fast
        public float airDrag;
        public float airSoftCap;
    }

    // A PvP takeoff is the first airborne tick: don't apply ground overspeed braking to a jump.
    public static bool UseGroundStep(bool grounded, bool jumping, bool pvp) => grounded && !(pvp && jumping);

    // One tick on the ground. wish: the direction the input asks for (length 0 to 1 is ignored, only
    // its direction counts); wishSpeed: how fast, in m/s; normalSpeed: the speed above which the
    // gentler sprintAccel takes over.
    public static Vector2 GroundStep(Vector2 velocity, Vector2 wish, float wishSpeed, float normalSpeed, Tuning t, float dt)
    {
        if (wishSpeed <= 0.0001f || wish.sqrMagnitude < 0.000001f)
        {
            return Vector2.MoveTowards(velocity, Vector2.zero, t.brake * dt);
        }

        Vector2 dir = wish.normalized;
        float along = Vector2.Dot(velocity, dir);
        Vector2 side = velocity - dir * along;

        // Drift the input no longer asks for (turning, a new strafe) is braked and thrusted against
        float counter = (t.brake + t.accel) * dt;
        side = Vector2.MoveTowards(side, Vector2.zero, counter);

        if (along < 0f)
        {
            // Pushing the opposite way: braking and thrust together, so a counter-strafe stops quicker
            // than letting go
            along = Mathf.Min(along + counter, wishSpeed);
        }
        else if (along > wishSpeed)
        {
            along = Mathf.Max(wishSpeed, along - t.overspeedBrake * dt);
        }
        else
        {
            float normal = Mathf.Min(wishSpeed, normalSpeed);
            if (along < normal) along = Mathf.Min(normal, along + t.accel * dt);
            else along = Mathf.Min(wishSpeed, along + t.sprintAccel * dt);
        }

        return dir * along + side;
    }

    // One tick in the air: momentum is kept, input steers towards the wished direction but can't make
    // the body go faster than wishSpeed or than it already goes, and speed over airSoftCap bleeds off
    public static Vector2 AirStep(Vector2 velocity, Vector2 wish, float wishSpeed, Tuning t, float dt)
    {
        if (wishSpeed > 0.0001f && wish.sqrMagnitude >= 0.000001f)
        {
            float cap = Mathf.Max(wishSpeed, velocity.magnitude);
            velocity = Vector2.MoveTowards(velocity, wish.normalized * cap, t.airAccel * dt);
        }

        float speed = velocity.magnitude;
        if (speed > t.airSoftCap && speed > 0f)
        {
            velocity *= Mathf.Max(t.airSoftCap, speed - t.airDrag * dt) / speed;
        }
        return velocity;
    }

    // A light stick correction should not redirect a fast jump at full thrust.
    // Preserve acceleration from rest and fade to proportional steering over 2 m/s.
    public static float AirSteeringScale(Vector2 velocity, Vector2 wish, float wishSpeed, float cruise, float push)
    {
        float speed = velocity.magnitude;
        float alignment = Vector2.Dot(velocity.normalized, wish);
        float lateral = Mathf.Clamp01(1f - Mathf.Abs(alignment)) * Mathf.Clamp01(speed / Mathf.Max(1f, cruise));
        float steering = Mathf.Lerp(1f, push, Mathf.InverseLerp(wishSpeed, wishSpeed + 2f, speed));
        return steering * (1f + .18f * lateral * push);
    }

    // Reward committed turns at speed. In the air, a tiny stick deflection
    // should not recover as much lost speed as a full steering command.
    public static float TurnRetention(float speed, float cruise, float push, bool airborne)
    {
        float pace = Mathf.InverseLerp(.55f * cruise, cruise, speed);
        float authority = Mathf.Clamp01(push);
        return airborne ? (.55f + .13f * pace) * authority : .4f + .12f * pace * authority;
    }

    // Re-vector some of the speed lost during a turn. Full reversals still brake,
    // and a smaller stick request or a lower speed limit cannot bank excess speed.
    public static Vector2 Redirect(Vector2 before, Vector2 after, Vector2 wish, float requested, float retention)
    {
        float allowed = Mathf.Min(before.magnitude, requested);
        float result = after.magnitude;
        if (result < .001f || result >= allowed || wish.sqrMagnitude < .0001f) return after;
        float alignment = Vector2.Dot(before.normalized, wish.normalized);
        float turn = Mathf.Clamp01(1f - alignment * alignment) * Mathf.InverseLerp(-.5f, 0f, alignment);
        return after * (1f + (allowed / result - 1f) * turn * Mathf.Clamp01(retention));
    }

    // Full deflection gains control as the slide slows. Pulling straight back brakes
    // instead of picking an arbitrary side at the 180-degree boundary.
    public static Vector2 SteerSlide(Vector2 direction, float speed, Vector2 input, float steering,
        float friction, float minimum, float cruise, float dt)
    {
        float push = Mathf.Clamp01(input.magnitude);
        float reverse = Mathf.InverseLerp(.65f, .98f, -Vector2.Dot(direction.normalized, input.normalized));
        // Ease steering in as the entry burst wears off, then give the
        // player more control over the exit without increasing slide speed.
        float exit = Mathf.InverseLerp(cruise, minimum, speed);
        float control = Mathf.SmoothStep(1f, 1.55f, exit);
        return SlideStep(direction, speed, input, steering * control * push * (1f - reverse),
            friction * (1f + reverse * push), minimum, dt);
    }

    // One tick of a slide: speed falls by friction (never below minSpeed) and the direction turns
    // towards wish by at most steering degrees a second. Returns the new velocity.
    public static Vector2 SlideStep(Vector2 direction, float speed, Vector2 wish, float steering, float friction, float minSpeed, float dt)
    {
        Vector2 dir = direction.sqrMagnitude > 0.000001f ? direction.normalized : Vector2.zero;
        if (dir != Vector2.zero && wish.sqrMagnitude > 0.000001f && steering > 0f)
        {
            float angle = Vector2.SignedAngle(dir, wish.normalized);
            float turn = Mathf.Clamp(angle, -steering * dt, steering * dt) * Mathf.Deg2Rad;
            float cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
            dir = new Vector2(dir.x * cos - dir.y * sin, dir.x * sin + dir.y * cos);
        }
        float newSpeed = Mathf.Max(minSpeed, speed - friction * dt);
        return dir * newSpeed;
    }

    // Whether markTick (0 = none) was at most window ticks before tick: coyote time and the jump buffer
    public static bool WithinTicks(int tick, int markTick, int window)
    {
        return markTick != 0 && tick >= markTick && tick - markTick <= window;
    }

    // After the body has moved: if it moved less than its velocity said (a wall), the velocity
    // becomes what it actually did, so pushing into a wall doesn't store speed. Never increases it.
    public static Vector2 LimitToActual(Vector2 velocity, Vector2 moved, float dt)
    {
        if (dt <= 0f) return velocity;
        Vector2 actual = moved / dt;
        float speed = velocity.magnitude;
        // Do not turn an external separation push or a depenetration into backwards momentum.
        if (speed <= 0.0001f || Vector2.Dot(actual, velocity) <= 0f) return Vector2.zero;
        // Keep the actual tangent of the collision, including when the controller redirected
        // a full-speed movement along a wall. Never gain speed from a collision.
        return Vector2.ClampMagnitude(actual, speed);
    }

    // A launch pad's launch from where the body stands (feet) to the pad's landing point: the pad's
    // upward speed, and the horizontal speed whose flight, tick by tick as Player simulates it (air drag
    // above airSoftCap, then gravity, then the move), comes down to the landing's height there. So
    // anywhere on the pad's trigger carries the body to the same spot.
    public static Vector3 PadLaunch(Vector3 feet, Vector3 landing, float up, float gravity, float airDrag, float airSoftCap, float dt)
    {
        Vector2 offset = new Vector2(landing.x - feet.x, landing.z - feet.z);
        float distance = offset.magnitude;
        float drop = landing.y - feet.y;
        if (distance < .01f || up <= 0f || gravity >= 0f || dt <= 0f || PadFlight(0f, up, drop, gravity, airDrag, airSoftCap, dt) < 0f)
            return Vector3.up * Mathf.Max(0f, up);
        float low = 0f, high = 200f;
        for (int i = 0; i < 32; i++)
        {
            float mid = (low + high) * .5f;
            if (PadFlight(mid, up, drop, gravity, airDrag, airSoftCap, dt) < distance) low = mid;
            else high = mid;
        }
        Vector2 speed = offset / distance * high;
        return new Vector3(speed.x, up, speed.y);
    }

    // How far a launch at horizontal speed goes before it comes down to drop (relative to the take-off),
    // or -1 if its arc never rises that high. The crossing is interpolated within its tick, so rounding
    // can't add or drop a whole tick of travel.
    private static float PadFlight(float speed, float up, float drop, float gravity, float airDrag, float airSoftCap, float dt)
    {
        float vertical = up, height = 0f, distance = 0f, peak = 0f;
        for (int i = 0; i < 2000; i++)
        {
            if (speed > airSoftCap) speed = Mathf.Max(airSoftCap, speed - airDrag * dt);
            vertical += gravity * dt;
            height += vertical * dt;
            distance += speed * dt;
            peak = Mathf.Max(peak, height);
            if (vertical < 0f && peak < drop) return -1f;
            if (vertical < 0f && height <= drop) return distance - speed * (height - drop) / vertical;
        }
        return -1f;
    }

    // How high a jump rises, as Player simulates it: gravity (negative) is added to the vertical speed
    // before each tick's move
    public static float JumpApex(float jumpSpeed, float gravity, float dt)
    {
        float height = 0f, best = 0f;
        float v = jumpSpeed;
        for (int i = 0; i < 10000; i++)
        {
            v += gravity * dt;
            if (v <= 0f) break;
            height += v * dt;
            best = height;
        }
        return best;
    }

    // Bodies don't collide with each other (Player.LetPlayersPassThrough) but don't stay inside one
    // another either: how far (flat, x and z) a body steps out of an overlap with another, as its share
    // (0 to 1) of the overlap. Capsules are given by their end sphere centres and radius; ones that don't
    // overlap in height are left alone. Two in the very same spot part along x, the lower id to +x.
    public static Vector2 StepApart(Vector3 bottom, Vector3 top, float radius,
        Vector3 otherBottom, Vector3 otherTop, float otherRadius, float share, bool lowerId)
    {
        if (bottom.y - radius >= otherTop.y + otherRadius || otherBottom.y - otherRadius >= top.y + radius)
            return Vector2.zero;
        Vector2 away = new Vector2(bottom.x - otherBottom.x, bottom.z - otherBottom.z);
        float spacing = radius + otherRadius;
        float distance = away.magnitude;
        if (distance >= spacing) return Vector2.zero;
        Vector2 direction = distance < 0.001f ? new Vector2(lowerId ? 1f : -1f, 0f) : away / distance;
        return direction * ((spacing - distance) * Mathf.Clamp01(share));
    }
}
