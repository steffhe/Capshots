using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using Assert = NUnit.Framework.Assert;

// Core/MovementRules: how a player's speed changes each tick, and how high the prefab's jump goes
public class MovementRulesTests
{
    private const float Dt = 1f / 40f; // the 40 Hz tick (NetworkConfigTests)
    private const float Walk = 10f, Sprint = 15f;

    private static MovementRules.Tuning Tuning => new MovementRules.Tuning
    {
        accel = 140f, brake = 160f, overspeedBrake = 40f, sprintAccel = 20f,
        airAccel = 25f, airDrag = 8f, airSoftCap = Sprint,
    };

    private static int TicksUntil(System.Func<Vector2, Vector2> step, Vector2 start, System.Func<Vector2, bool> done)
    {
        Vector2 v = start;
        for (int i = 1; i <= 400; i++)
        {
            v = step(v);
            if (done(v)) return i;
        }
        return int.MaxValue;
    }

    [Test]
    public void StepApart_MovesItsShareOutOfAnOverlap()
    {
        Vector2 step = MovementRules.StepApart(new Vector3(0.4f, 0.5f, 0f), new Vector3(0.4f, 1.5f, 0f), 0.5f,
            Vector3.up * 0.5f, Vector3.up * 1.5f, 0.5f, 0.5f, true);
        Assert.AreEqual(0.3f, step.x, 1e-5f);
        Assert.AreEqual(0f, step.y, 1e-5f);
    }

    [Test]
    public void StepApart_LeavesSeparateOrStackedBodiesAlone()
    {
        Assert.AreEqual(Vector2.zero, MovementRules.StepApart(Vector3.right * 1.2f, new Vector3(1.2f, 1f, 0f), 0.5f,
            Vector3.zero, Vector3.up, 0.5f, 0.5f, true));
        Assert.AreEqual(Vector2.zero, MovementRules.StepApart(Vector3.up * 3f, Vector3.up * 4f, 0.5f,
            Vector3.zero, Vector3.up, 0.5f, 0.5f, true));
    }

    [Test]
    public void StepApart_BodiesInTheSameSpotPartOppositeWays()
    {
        Vector2 lower = MovementRules.StepApart(Vector3.zero, Vector3.up, 0.5f, Vector3.zero, Vector3.up, 0.5f, 0.5f, true);
        Vector2 higher = MovementRules.StepApart(Vector3.zero, Vector3.up, 0.5f, Vector3.zero, Vector3.up, 0.5f, 0.5f, false);
        Assert.AreEqual(0.5f, lower.x, 1e-5f);
        Assert.AreEqual(-0.5f, higher.x, 1e-5f);
    }

    [Test]
    public void Ground_ReachesWalkingSpeedInAFewTicks()
    {
        int ticks = TicksUntil(v => MovementRules.GroundStep(v, Vector2.up, Walk, Walk, Tuning, Dt), Vector2.zero, v => v.y >= Walk - 1e-4f);
        Assert.That(ticks, Is.InRange(2, 4));
    }

    [Test]
    public void Ground_SprintSpoolsUpMoreSlowlyThanWalking()
    {
        int ticks = TicksUntil(v => MovementRules.GroundStep(v, Vector2.up, Sprint, Walk, Tuning, Dt), new Vector2(0f, Walk), v => v.y >= Sprint - 1e-4f);
        Assert.That(ticks, Is.InRange(8, 12));
    }

    [Test]
    public void Ground_StopsQuicklyWithNoInput()
    {
        int ticks = TicksUntil(v => MovementRules.GroundStep(v, Vector2.zero, 0f, Walk, Tuning, Dt), new Vector2(Walk, 0f), v => v == Vector2.zero);
        Assert.That(ticks, Is.InRange(2, 4));
    }

    [Test]
    public void Ground_CounterStrafeStopsSoonerThanLettingGo()
    {
        Vector2 start = new Vector2(Walk, 0f);
        int released = TicksUntil(v => MovementRules.GroundStep(v, Vector2.zero, 0f, Walk, Tuning, Dt), start, v => v.x <= 0f);
        int countered = TicksUntil(v => MovementRules.GroundStep(v, Vector2.left, Walk, Walk, Tuning, Dt), start, v => v.x <= 0f);
        Assert.Less(countered, released);
    }

    [Test]
    public void Ground_NeverGoesFasterThanAsked()
    {
        Vector2 v = Vector2.zero;
        for (int i = 0; i < 100; i++)
        {
            Vector2 wish = i % 7 < 4 ? new Vector2(1f, 1f) : Vector2.left;
            v = MovementRules.GroundStep(v, wish, Sprint, Walk, Tuning, Dt);
            Assert.LessOrEqual(v.magnitude, Sprint + 1e-3f);
        }
    }

    [Test]
    public void Ground_SlowsGentlyToALowerSpeed()
    {
        Vector2 v = MovementRules.GroundStep(new Vector2(0f, Sprint), Vector2.up, Walk, Walk, Tuning, Dt);
        Assert.AreEqual(Sprint - 40f * Dt, v.y, 1e-4f);
    }

    [Test]
    public void PvPTakeoffUsesAirControlWithoutGroundBraking()
    {
        Assert.IsFalse(MovementRules.UseGroundStep(true, true, true));
        Assert.IsTrue(MovementRules.UseGroundStep(true, false, true));
        Assert.IsTrue(MovementRules.UseGroundStep(true, true, false));
        Assert.IsFalse(MovementRules.UseGroundStep(false, false, true));
        Vector2 takeoff = MovementRules.AirStep(Vector2.up * Sprint, Vector2.up, Walk, Tuning, Dt);
        Assert.AreEqual(Sprint, takeoff.magnitude, 0.001f);
    }

    [Test]
    public void Air_KeepsMomentumWithNoInput()
    {
        Vector2 v = MovementRules.AirStep(new Vector2(0f, Sprint), Vector2.zero, 0f, Tuning, Dt);
        Assert.AreEqual(Sprint, v.magnitude, 1e-4f);
    }

    [Test]
    public void Air_SteeringNeverAddsSpeed()
    {
        Vector2 v = new Vector2(0f, Sprint);
        for (int i = 0; i < 60; i++)
        {
            v = MovementRules.AirStep(v, new Vector2(1f, 0.3f), Walk, Tuning, Dt);
            Assert.LessOrEqual(v.magnitude, Sprint + 1e-3f);
        }
    }

    [Test]
    public void Air_ExtraSpeedAboveTheCapBleedsOff()
    {
        Vector2 v = MovementRules.AirStep(new Vector2(0f, 25f), Vector2.zero, 0f, Tuning, Dt);
        Assert.AreEqual(25f - 8f * Dt, v.magnitude, 1e-4f);
    }

    [Test]
    public void LimitToActual_OnlyEverSlowsDown()
    {
        Vector2 velocity = new Vector2(10f, 0f);
        Assert.AreEqual(new Vector2(2f, 0f), MovementRules.LimitToActual(velocity, new Vector2(2f * Dt, 0f), Dt));
        Assert.AreEqual(velocity, MovementRules.LimitToActual(velocity, new Vector2(20f * Dt, 0f), Dt));
    }

    [Test]
    public void LimitToActual_FollowsGlancingCollisionWithoutSpeedGain()
    {
        Vector2 velocity = new Vector2(10f, 0f);
        Vector2 actual = new Vector2(8f, 6f);
        Vector2 result = MovementRules.LimitToActual(velocity, actual * Dt, Dt);
        Assert.That(Vector2.Distance(actual, result), Is.LessThan(0.001f));
        result = MovementRules.LimitToActual(velocity, actual * (Dt * 2f), Dt);
        Assert.That(result.magnitude, Is.EqualTo(10f).Within(0.001f));
        Assert.That(Vector2.Dot(result.normalized, actual.normalized), Is.GreaterThan(0.999f));
        Assert.AreEqual(Vector2.zero, MovementRules.LimitToActual(velocity, Vector2.left * Dt, Dt));
        Assert.AreEqual(Vector2.zero, MovementRules.LimitToActual(Vector2.zero, Vector2.right * Dt, Dt));
    }

    [Test]
    public void Slide_SlowsToCrouchingSpeedButNoLower()
    {
        Vector2 v = MovementRules.SlideStep(Vector2.up, 18f, Vector2.up, 90f, 17f, 5f, Dt);
        Assert.AreEqual(18f - 17f * Dt, v.magnitude, 1e-4f);
        Vector2 slow = MovementRules.SlideStep(Vector2.up, 5.1f, Vector2.up, 90f, 17f, 5f, Dt);
        Assert.AreEqual(5f, slow.magnitude, 1e-4f);
    }

    [Test]
    public void Slide_TurnsTowardsTheInputAtMostItsSteering()
    {
        // Wanting to go right while sliding forward: one tick turns 90 degrees/s x 1/40 s
        Vector2 v = MovementRules.SlideStep(Vector2.up, 10f, Vector2.right, 90f, 0f, 0f, Dt);
        Assert.AreEqual(90f * Dt, Vector2.Angle(Vector2.up, v), 1e-3f);
        Assert.Greater(v.x, 0f);
        Assert.AreEqual(10f, v.magnitude, 1e-4f);
    }

    [Test]
    public void Slide_WithTheseRatesIsSlowerThanSprintingOnAverage()
    {
        // A slide from 18 m/s for 0.75 s (30 ticks) at 17 m/s per second, down to 5
        float distance = 0f, speed = 18f;
        for (int i = 0; i < 30; i++)
        {
            speed = MovementRules.SlideStep(Vector2.up, speed, Vector2.up, 90f, 17f, 5f, Dt).magnitude;
            distance += speed * Dt;
        }
        Assert.Less(distance / 0.75f, Sprint);
    }

    [Test]
    public void WithinTicks_CoversTheWindowAndNothingElse()
    {
        Assert.IsTrue(MovementRules.WithinTicks(100, 100, 4));
        Assert.IsTrue(MovementRules.WithinTicks(104, 100, 4));
        Assert.IsFalse(MovementRules.WithinTicks(105, 100, 4));
        Assert.IsFalse(MovementRules.WithinTicks(99, 100, 4));
        Assert.IsFalse(MovementRules.WithinTicks(100, 0, 4));
    }

    [Test]
    public void ProbeUsesDescendingCrossingAndRejectsUnreachableDecks()
    {
        var arc = new Vector2[100];
        int last = MovementRules.SampleJump(arc, Tuning, Walk, Sprint, 10.4f, -20f, 28f, -1, 2.5f);
        Assert.Greater(last, 1);
        Assert.AreEqual(2.5f, arc[last].y, .0001f);
        Assert.Greater(arc[last - 1].y, arc[last].y);
        Assert.AreEqual(0, MovementRules.SampleJump(arc, Tuning, Walk, Sprint, 10.4f, -20f, 28f, -1, 3f));
    }

    [Test]
    public void DashExtendsRangeOnceWithoutAddingLift()
    {
        var run = new Vector2[100];
        var burst = new Vector2[100];
        int last = MovementRules.SampleJump(run, Tuning, Walk, Sprint, 10.4f, -20f, 28f, 0, 0f);
        Assert.Greater(last, 3);
        Assert.AreEqual(last, MovementRules.SampleJump(burst, Tuning, Walk, Sprint, 10.4f, -20f, 28f, 1, 0f));
        Assert.AreEqual(Sprint * Dt, run[2].x - run[1].x, .0001f);
        Assert.AreEqual(run[1], burst[1]);
        // Full speed while it burns, then a hard fade to sprinting speed, then ordinary drag
        float Speed(int tick) => (burst[tick + 1].x - burst[tick].x) / Dt;
        for (int tick = 1; tick <= 1 + MovementRules.DashHoldTicks; tick++) Assert.AreEqual(28f, Speed(tick), .001f);
        Assert.Less(Speed(2 + MovementRules.DashHoldTicks), 28f);
        Assert.AreEqual(Tuning.airSoftCap, Speed(1 + MovementRules.DashTicks), .001f);
        // Well past the sprint jump, but not so far that it clears the maps' walls
        Assert.That(burst[last].x - run[last].x, Is.InRange(1.8f, 3f));
        for (int i = 0; i <= last; i++) Assert.AreEqual(run[i].y, burst[i].y);
        Assert.AreEqual(Vector2.up * 18f, MovementRules.DashVelocity(Vector2.right * 21f, Vector2.up, 18f));
        Assert.AreEqual(Vector2.right * 21f, MovementRules.DashVelocity(Vector2.right * 21f, Vector2.right, 18f));
    }

    // Flies a launch as Player.Move does (air drag, gravity, then the move) until it comes back down
    // to the landing's height
    private static Vector3 FlyLaunch(Vector3 feet, Vector3 velocity, float landingHeight, float softCap)
    {
        MovementRules.Tuning tuning = Tuning;
        tuning.airSoftCap = softCap;
        Vector2 horizontal = new Vector2(velocity.x, velocity.z);
        float vertical = velocity.y;
        for (int i = 0; i < 400; i++)
        {
            horizontal = MovementRules.AirStep(horizontal, Vector2.zero, 0f, tuning, Dt);
            vertical += -20f * Dt;
            feet += new Vector3(horizontal.x, vertical, horizontal.y) * Dt;
            // Back to where, within the tick, it crossed the landing's height
            if (vertical < 0f && feet.y <= landingHeight)
                return feet - new Vector3(horizontal.x, vertical, horizontal.y) * ((feet.y - landingHeight) / vertical);
        }
        return feet;
    }

    [Test]
    public void PadLaunch_AimsAtTheLandingFromAnywhereOnThePad()
    {
        var landing = new Vector3(13f, 5f, -7f);
        foreach (float along in new[] { -2f, 0f, 2f })
        foreach (float side in new[] { -1.5f, 1.5f })
        foreach (float cap in new[] { 10.5f, Sprint, 19f })
        {
            var feet = new Vector3(13f + side, 5f, -29f + along);
            Vector3 launch = MovementRules.PadLaunch(feet, landing, 11f, -20f, 8f, cap, Dt);
            Assert.AreEqual(11f, launch.y, 1e-5f, "the pad's upward speed is kept");
            Vector3 end = FlyLaunch(feet, launch, landing.y, cap);
            Assert.Less(Vector2.Distance(new Vector2(end.x, end.z), new Vector2(landing.x, landing.z)), 0.3f,
                $"from {along} along, {side} aside, air cap {cap}");
        }
        // Standing on the landing point, or an arc too low to come down there, launches straight up
        Assert.AreEqual(Vector3.up * 11f, MovementRules.PadLaunch(landing, landing, 11f, -20f, 8f, Sprint, Dt));
        Assert.AreEqual(Vector3.up * 11f, MovementRules.PadLaunch(Vector3.zero, new Vector3(5f, 20f, 0f), 11f, -20f, 8f, Sprint, Dt));
    }

    // The Player prefab's jump, with the project's gravity: high enough to get onto the Prototype map's
    // 2.5 m decks (DECK), not onto its 3 m crates, and well short of its 4.5 m lane walls (LANE_WALL).
    // The capsule also steps up 0.3 m (STEP) on top of the jump.
    [Test]
    public void PrefabJump_ReachesTheDecksButNotTheCrates()
    {
        string prefab = File.ReadAllText(Path.Combine(Application.dataPath, "Resources/Player.prefab"));
        float jumpForce = float.Parse(Regex.Match(prefab, @"\n  jumpForce: ([\d.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        string dynamics = File.ReadAllText(Path.Combine(Application.dataPath, "../ProjectSettings/DynamicsManager.asset"));
        float gravity = float.Parse(Regex.Match(dynamics, @"m_Gravity: \{x: [-\d.]+, y: ([-\d.]+)").Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);

        // MovementRules.LegacyStep turns the old jump force into m/s
        float apex = MovementRules.JumpApex(jumpForce * MovementRules.LegacyStep, gravity, Dt);
        const float step = 0.3f;
        Assert.GreaterOrEqual(apex + step, 2.5f, "can't jump onto the decks");
        Assert.Less(apex + step, 3f, "can jump onto the crates");
        Assert.Less(apex + step, 4.5f - 0.5f, "too close to clearing the lane walls");
    }
}
