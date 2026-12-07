using NUnit.Framework;
using UnityEngine;

public class CapFlightTests
{
    private static readonly Vector3 From = new Vector3(0f, 1.5f, 0f);
    private static readonly Vector3 To = new Vector3(1.6f, 0.9f, 0f);
    private static readonly Vector3 Side = Vector3.forward;

    [Test]
    public void StartsAtTheHead_AndLandsOnTheSpot()
    {
        Assert.Less(Vector3.Distance(From, CapFlight.Position(From, To, Side, 2.6f, 0f)), 0.0001f);
        Assert.Less(Vector3.Distance(To, CapFlight.Position(From, To, Side, 2.6f, 1f)), 0.0001f);
    }

    [Test]
    public void FliesWellAboveBothEnds()
    {
        float highest = float.MinValue;
        for (int i = 0; i <= 100; i++) highest = Mathf.Max(highest, CapFlight.Position(From, To, Side, 2.6f, i / 100f).y);
        Assert.Greater(highest, From.y + 2f);
    }

    [Test]
    public void PeaksBeforeHalfway()
    {
        float best = float.MinValue, at = 0f;
        for (int i = 0; i <= 100; i++)
        {
            float y = CapFlight.Position(From, To, Side, 2.6f, i / 100f).y;
            if (y > best) { best = y; at = i / 100f; }
        }
        Assert.Less(at, 0.5f);
    }

    [Test]
    public void CompletesTwoFlips_BeforeItSettles()
    {
        Assert.AreEqual(0f, CapFlight.Tumble(0f));
        Assert.AreEqual(720f, CapFlight.Tumble(1f), 0.001f);
        Assert.AreEqual(720f, CapFlight.Tumble(CapFlight.TumbleShare), 0.001f);
    }

    [Test]
    public void CapAssistsOnlyRewardAnotherEligibleShooter()
    {
        Assert.IsTrue(CapFlight.AssistEligible(1, 2, 3, true));
        Assert.IsFalse(CapFlight.AssistEligible(1, 1, 3, true));
        Assert.IsFalse(CapFlight.AssistEligible(3, 2, 3, true));
        Assert.IsFalse(CapFlight.AssistEligible(1, 2, 3, false));
        Assert.IsFalse(CapFlight.AssistEligible(-1, 2, 3, true));
    }

    [Test]
    public void CapRunsExpireAndNearestCollectorWins()
    {
        Assert.AreEqual(1, CapFlight.NextRun(0, 0));
        Assert.AreEqual(3, CapFlight.NextRun(2, 8));
        Assert.AreEqual(1, CapFlight.NextRun(2, 8.01f));
        Assert.IsTrue(CapFlight.PreferCollector(0.4f, 5, 0.5f, 1));
        Assert.IsFalse(CapFlight.PreferCollector(0.6f, 1, 0.5f, 5));
        Assert.IsTrue(CapFlight.PreferCollector(0.5f, 1, 0.5f, 5));
    }

    private static float Y(float s) => CapFlight.Position(From, To, Side, 2.6f, s).y;

    [Test]
    public void ArrivesWithoutSpeed()
    {
        const float ds = 0.001f;
        float speed = Mathf.Abs(Y(1f) - Y(1f - ds)) / ds;
        Assert.Less(speed, 0.1f, "per unit of flight");
        Vector3 end = CapFlight.Position(From, To, Side, 2.6f, 1f);
        Vector3 before = CapFlight.Position(From, To, Side, 2.6f, 1f - ds);
        Assert.Less(Vector3.Distance(end, before) / ds, 0.1f);
    }

    [Test]
    public void LeavesTheHeadWithAFiniteKick()
    {
        const float ds = 0.001f;
        float first = (Y(ds) - Y(0f)) / ds;
        float next = (Y(2f * ds) - Y(ds)) / ds;
        Assert.Greater(first, 0f);
        Assert.Less(first, 20f);
        Assert.AreEqual(first, next, first * 0.05f, "no jump in the first frames");
    }

    [Test]
    public void DipsAndSettlesOntoTheSpot()
    {
        float lowest = float.MaxValue;
        for (int i = 80; i <= 100; i++) lowest = Mathf.Min(lowest, Y(i / 100f));
        Assert.Less(lowest, To.y - 0.03f);
        Assert.Greater(lowest, To.y - CapFlight.SettleDip - 0.001f);
    }

    [Test]
    public void FallsSmoothly_NoJumps()
    {
        const int steps = 400;
        float largest = 0f;
        for (int i = 1; i <= steps; i++) largest = Mathf.Max(largest, Mathf.Abs(Y(i / (float)steps) - Y((i - 1) / (float)steps)));
        Assert.Less(largest, 0.05f);
    }
}
