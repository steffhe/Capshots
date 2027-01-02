using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

public class HandMovesTests
{
    private static readonly Vector3 CapEdge = new Vector3(0f, 0.14f, 0.4f);

    private static HandPose Ready => HandMoves.Ready(GunSatelliteLayout.Form.Orbit, true, new Vector3(0.419f, 0.1f, 1.58f));

    private static IEnumerable<TestCaseData> Actions()
    {
        HandPose ready = Ready;
        // The throw starts with the grenade just let go, not on the gun
        yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Reload(p, ready)), true).SetName("Reload");
        yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Snatch(p, ready, Edge(p))), true).SetName("Snatch");
        yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Shove(p, ready)), true).SetName("Shove");
        yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Miss(p, ready)), true).SetName("Miss");
        yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.ThumbsUp(p, ready)), true).SetName("ThumbsUp");
        yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Throw(p, ready)), false).SetName("Throw");
        foreach (HandVariants.Reload v in Enum.GetValues(typeof(HandVariants.Reload)))
            yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Reload(p, ready, v)), true).SetName("Reload " + v);
        foreach (HandVariants.Snatch v in Enum.GetValues(typeof(HandVariants.Snatch)))
            yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Snatch(p, ready, Edge(p, v), v)), true).SetName("Snatch " + v);
        foreach (HandVariants.Shove v in Enum.GetValues(typeof(HandVariants.Shove)))
            yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Shove(p, ready, v)), true).SetName("Shove " + v);
        yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Miss(p, ready, HandVariants.Miss.Frustrated)), true).SetName("Miss Frustrated");
        foreach (HandVariants.Switch v in Enum.GetValues(typeof(HandVariants.Switch)))
            yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Switch(p, ready, v)), true).SetName("Switch " + v);
        foreach (HandVariants.Idle v in Enum.GetValues(typeof(HandVariants.Idle)))
            yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Idle(v, p, ready)), true).SetName("Idle " + v);
        foreach (HandVariants.Gesture v in Enum.GetValues(typeof(HandVariants.Gesture)))
            yield return new TestCaseData(new Func<float, HandPose>(p => HandMoves.Gesture(v, true, p, ready, 2)), true).SetName("Gesture " + v);
    }

    private static Vector3 Edge(float p, HandVariants.Snatch v) => Quaternion.Euler(0f, HandMoves.CapYaw(p, v), 0f) * CapEdge;
    private static Vector3 Edge(float p) => Quaternion.Euler(0f, HandMoves.CapYaw(p), 0f) * CapEdge;

    private static float Difference(HandPose a, HandPose b) => Mathf.Abs(a.knuckle - b.knuckle) + Mathf.Abs(a.tip - b.tip) +
        Mathf.Abs(a.first - b.first) + Mathf.Abs(a.outer - b.outer) + Mathf.Abs(a.spread - b.spread) + Mathf.Abs(a.oppose - b.oppose) +
        Mathf.Abs(a.thumb - b.thumb) + Mathf.Abs(a.back - b.back) + Quaternion.Angle(a.turn, b.turn) / 90f + Vector3.Distance(a.offset, b.offset) * 5f;

    [TestCaseSource(nameof(Actions))]
    public void ActionsStartAndEndOnTheGunWithoutJumping(Func<float, HandPose> action, bool startsAtRest)
    {
        if (startsAtRest) Assert.Less(Difference(action(0f), Ready), 0.01f);
        Assert.Less(Difference(action(1f), Ready), 0.01f);
        const int steps = 8000;
        HandPose last = action(0f);
        for (int i = 1; i <= steps; i++)
        {
            HandPose next = action((float)i / steps);
            Assert.Less(Difference(last, next), 0.1f, "at " + (float)i / steps);
            last = next;
        }
    }

    [Test]
    public void ThumbsAreOnOppositeSides()
    {
        HandRig.Place(HandRig.ThumbTip, HandMoves.Open, false, out Vector3 right, out _);
        HandRig.Place(HandRig.ThumbTip, HandMoves.Open, true, out Vector3 left, out _);
        Assert.Less(right.x, -0.05f);
        Assert.Greater(left.x, 0.05f);
        for (int bone = 0; bone < HandRig.Bones; bone++)
        {
            HandRig.Place(bone, HandMoves.Pinched, false, out Vector3 a, out _);
            HandRig.Place(bone, HandMoves.Pinched, true, out Vector3 b, out _);
            Assert.Less(Vector3.Distance(HandRig.Mirror(a, true), b), 1e-5f);
        }
    }

    [Test]
    public void TheClosedFistStaysCompact()
    {
        foreach (HandShape.Part part in Enum.GetValues(typeof(HandShape.Part)))
        {
            HandShape.Data data = HandShape.Build(part, false, false);
            for (int i = 0; i < data.vertices.Count; i++)
            {
                HandRig.Place(data.bones[i], HandMoves.Fist, false, out Vector3 at, out Quaternion turn);
                Assert.Less((at + turn * data.vertices[i]).magnitude, HandRig.Size * HandRig.Scale * 0.5f * 1.3f, part + " bone " + data.bones[i]);
            }
        }
    }

    [Test]
    public void ThePinchStaysOnTheCapUntilTheFlip()
    {
        for (float p = HandMoves.SnatchOut; p < HandMoves.FlipStart; p += 0.01f)
        {
            HandPose pose = HandMoves.Snatch(p, Ready, Edge(p));
            Assert.Less(Vector3.Distance(HandRig.Pinch(pose, true), Edge(p) * HandMoves.CapSettled(p)), 1e-4f);
            float gap = Vector3.Distance(HandRig.Pad(HandRig.ThumbTip, pose, true), (HandRig.Pad(HandRig.Tip(0), pose, true) + HandRig.Pad(HandRig.Tip(1), pose, true)) * 0.5f);
            Assert.Less(gap, 0.035f);
        }
    }

    [Test]
    public void TheCapIsThrownUpAndLandsBackInTheHand()
    {
        Vector3 rest = new Vector3(0f, 0.07f, 0f), edge = new Vector3(0f, 0.07f, 0.4f);
        float high = 0f;
        Vector3 last = HandMoves.CapAt(HandMoves.SnatchHold, rest, edge, 1f, 0.4f, 1f) + Vector3.up * HandMoves.SnatchLift(HandMoves.SnatchHold);
        for (float p = HandMoves.SnatchHold; p < 1f; p += 0.0004f)
        {
            Vector3 cap = HandMoves.CapAt(p, rest, edge, 1f, 0.4f, 1f) + Vector3.up * HandMoves.SnatchLift(p);
            Assert.Less(Vector3.Distance(cap, last), 0.01f, "at " + p);
            last = cap;
            high = Mathf.Max(high, cap.y);
        }
        Assert.Greater(high, 0.4f);
        Assert.Less(Vector3.Distance(HandMoves.CapAt(HandMoves.FlipEnd, rest, edge, 1f, 0.4f, 1f), rest), 1e-3f);
        Assert.AreEqual(-360f, HandMoves.CapPitch(HandMoves.FlipEnd), 1e-3f);
    }

    [Test]
    public void FingersAreRoundTheCellWheneverItIsCarried()
    {
        foreach (float p in new[] { HandMoves.PulledOut, HandMoves.Flick - 0.01f, HandMoves.Fetched + 0.03f })
            Assert.Greater(HandMoves.Reload(p, Ready).knuckle, 0.5f);
        Assert.Less(HandMoves.Reload(HandMoves.Flick + 0.02f, Ready).knuckle, 0.05f);
    }

    [Test]
    public void EveryFingertipTouchesWhatTheHandHolds()
    {
        // The cell stands on the palm (DroneHands.UpdateCell); the grenade is drawn at 1.6 times its radius across
        Vector3 cell = new Vector3(0f, HandRig.Size * 0.5f + 0.03f, 0f);
        float half = (GunDesign.CoreLength - GunDesign.CoreDiameter) * 0.5f;
        foreach (float p in new[] { HandMoves.Flick - 0.051f, HandMoves.Fetched + 0.0255f })
            foreach (int tip in Tips)
            {
                // The outer finger is only laid along it
                if (tip == HandRig.Tip(2)) continue;
                Vector3 to = HandRig.Pad(tip, HandMoves.Reload(p, Ready), true) - cell;
                to.y -= Mathf.Clamp(to.y, -half, half);
                Assert.AreEqual(GunDesign.CoreDiameter * 0.5f, to.magnitude, 0.015f, "cell, bone " + tip);
            }
        foreach (int tip in Tips)
            Assert.AreEqual(PlasmaGrenadeRules.Radius * 0.8f, Vector3.Distance(HandRig.Pad(tip, HandMoves.Cook(0.08f, Ready), true), HandMoves.GrenadeAt), 0.015f, "grenade, bone " + tip);
    }

    private static readonly int[] Tips = { HandRig.Tip(0), HandRig.Tip(1), HandRig.Tip(2), HandRig.ThumbTip };

    [Test]
    public void EveryFormPutsBothHandsOnItsOwnHold()
    {
        foreach (GunSatelliteLayout.Form form in GunDesign.Forms)
        {
            GunDesign.Part grip = GunDesign.Find(form, "Grip");
            // Wherever the tracked point is, the palm ends up in the same place
            Vector3 palm = HandMoves.Ready(form, false, Vector3.zero).offset;
            Assert.Less(Vector3.Distance(palm, HandMoves.Ready(form, false, Vector3.one).offset + Vector3.one), 1e-5f);
            Assert.Less(Vector3.Distance(palm, grip.position), 0.13f);
            Assert.Greater(Vector3.Distance(palm, HandMoves.Ready(form, true, Vector3.zero).offset), 0.1f);
        }
    }

    [Test]
    public void MeshesFaceOutOnBothHands([Values(false, true)] bool left, [Values(false, true)] bool simple)
    {
        foreach (HandShape.Part part in Enum.GetValues(typeof(HandShape.Part)))
        {
            HandShape.Data data = HandShape.Build(part, left, simple);
            Assert.AreEqual(data.vertices.Count, data.normals.Count);
            Assert.AreEqual(data.vertices.Count, data.uvs.Count);
            Assert.AreEqual(data.vertices.Count, data.bones.Count);
            foreach (Vector3 normal in data.normals) Assert.AreEqual(1f, normal.magnitude, 1e-3f);
            for (int i = 0; i < data.triangles.Count; i += 3)
            {
                int a = data.triangles[i], b = data.triangles[i + 1], c = data.triangles[i + 2];
                Vector3 face = (Vector3.Cross(data.vertices[b] - data.vertices[a], data.vertices[c] - data.vertices[a]) * 1e6f).normalized;
                Assert.Greater(Vector3.Dot(face, (data.normals[a] + data.normals[b] + data.normals[c]).normalized), 0f);
                // Plates and joints are round their own bone; the palm's shell is round the palm
                if (part == HandShape.Part.Strip || (part == HandShape.Part.Dark && data.bones[a] == HandRig.Palm)) continue;
                Vector3 inside = data.bones[a] == HandRig.Palm ? new Vector3(0f, 0.01f, -0.005f) : new Vector3(0f, 0f, part == HandShape.Part.Dark ? 0f : 0.02f);
                Assert.Greater(Vector3.Dot(face, data.vertices[a] - inside), -0.002f, part + " bone " + data.bones[a]);
            }
        }
    }

    [Test]
    public void EverySnatchKeepsTheCapMovingSmoothlyAndLeavesItWithTheHand([Values] HandVariants.Snatch variant)
    {
        Vector3 rest = new Vector3(0f, 0.07f, 0f), edge = new Vector3(0f, 0.07f, 0.4f);
        Vector3 last = default;
        Quaternion turned = default;
        for (float p = HandMoves.SnatchHold; p < 1f; p += 0.0004f)
        {
            Vector3 cap = HandMoves.CapAt(p, rest, edge, 1f, 0.55f, 1f, variant, 0.28f) + Vector3.up * HandMoves.SnatchLift(p, variant);
            Quaternion turn = HandMoves.CapTurn(p, variant, 90f);
            if (p > HandMoves.SnatchHold)
            {
                Assert.Less(Vector3.Distance(cap, last), 0.012f, "at " + p);
                Assert.Less(Quaternion.Angle(turn, turned), 6f, "at " + p);
            }
            last = cap;
            turned = turn;
        }
        Assert.Less(last.magnitude, 0.75f);
        // Shown before the kill replay ends
        Assert.LessOrEqual(HandMoves.Landed(variant), HandMoves.FlipEnd);
        Assert.AreEqual(1f, HandMoves.CapGone(1f, variant), 1e-3f);
    }

    [Test]
    public void EveryReloadSeatsTheCellAtTheSameMoment([Values] HandVariants.Reload variant)
    {
        Assert.AreEqual(HandMoves.ReachSlot, HandMoves.SwapTime(HandMoves.ReachSlot, variant), 1e-4f);
        float last = 0f;
        for (float p = 0f; p <= 1f; p += 0.001f)
        {
            float at = HandMoves.SwapTime(p, variant);
            Assert.GreaterOrEqual(at, last - 1e-5f);
            last = at;
            if (p >= HandMoves.Inserted - 0.045f) Assert.AreEqual(p, at, 1e-4f);
        }
        Assert.AreEqual(HandMoves.Flick, HandMoves.SwapTime(HandMoves.SwapMoment(HandMoves.Flick, variant), variant), 1e-4f);
        // One unbroken path, on the slot for both ends of the swap
        Vector3 rest = new Vector3(0.42f, 0.1f, 1.58f), slot = new Vector3(0.44f, 0.01f, 1.3f), top = new Vector3(0.44f, 0.48f, 1.2f), side = new Vector3(0.35f, 0.2f, 1.3f);
        Vector3 Path(float p) => HandMoves.ReloadPath(p, variant, rest, slot, top, side);
        for (float p = 0f; p < 1f; p += 0.0005f) Assert.Less(Vector3.Distance(Path(p), Path(p + 0.0005f)), 0.006f, "at " + p);
        Assert.Less(Vector3.Distance(Path(0f), rest), 1e-3f);
        Assert.Less(Vector3.Distance(Path(HandMoves.ReachSlot), slot), 1e-3f);
        Assert.Less(Vector3.Distance(Path(HandMoves.Inserted), slot), 1e-3f);
        Assert.Less(Vector3.Distance(Path(1f), rest), 1e-3f);
        HandMoves.CellTrick(HandMoves.Inserted - 0.045f, variant, out Vector3 offset, out Quaternion turn);
        Assert.Less(offset.magnitude, 1e-4f);
        Assert.Less(Quaternion.Angle(turn, Quaternion.identity), 0.1f);
        HandMoves.CellTrick(HandMoves.TrickTo - 1e-5f, variant, out offset, out turn);
        Assert.Less(offset.magnitude, 1e-2f);
        Assert.Less(Quaternion.Angle(turn, Quaternion.identity), 1f);
    }

    [Test]
    public void VariantsNeverRepeatAndReplaysFindThem()
    {
        HandVariants.Clear();
        var seen = new Dictionary<int, int>();
        foreach (HandVariants.Kind kind in Enum.GetValues(typeof(HandVariants.Kind)))
        {
            int last = -1;
            var drawn = new HashSet<int>();
            for (int i = 0; i < 300; i++)
            {
                int tick = 1000 + i * 61, variant = HandVariants.For(kind, GunSatelliteLayout.Form.Orbit, 3, tick, true);
                Assert.AreNotEqual(last, variant);
                // The same swing again (a resimulation or the host's verdict), and a replay's rounded tick
                Assert.AreEqual(variant, HandVariants.For(kind, GunSatelliteLayout.Form.Orbit, 3, tick, true));
                last = variant;
                drawn.Add(variant);
                seen[(int)kind * 1000 + i] = variant;
            }
            Assert.AreEqual(HandVariants.Weights(kind, GunSatelliteLayout.Form.Orbit).Length, drawn.Count, kind.ToString());
        }
        foreach (HandVariants.Kind kind in Enum.GetValues(typeof(HandVariants.Kind)))
            for (int i = 0; i < 300; i++)
                Assert.AreEqual(seen[(int)kind * 1000 + i], HandVariants.For(kind, GunSatelliteLayout.Form.Orbit, 3, 1000 + i * 61 + i % 7 - 3, false));
        HandVariants.Clear();
    }

    [Test]
    public void GesturesGoRoundBeforeAnyRepeats()
    {
        for (int seed = 0; seed < 50; seed++)
        {
            var drawn = new HashSet<HandVariants.Gesture>();
            for (int i = 0; i < HandVariants.Gestures; i++) drawn.Add(HandVariants.GestureAt(seed, i));
            Assert.AreEqual(HandVariants.Gestures, drawn.Count);
        }
    }
}
