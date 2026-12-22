using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// Runtime scripts are in Assembly-CSharp, so use reflection as in the layout tests.
public class ReplayCodecTests
{
    [TestCase(3.45f, 3.68f, .41f)] // Normal five-second respawn after death camera.
    [TestCase(3.45f, 3.45f, .18f)]
    [TestCase(3.45f, 3.35f, .08f)] // Spawn slightly late relative to the clip.
    [TestCase(3.45f, 2f, 0f)]
    [TestCase(1f, 3.68f, 0f)] // Short attacker track leaves real spectator time.
    [TestCase(3.45f, 0f, 0f)]
    public void DeathReplayBridgesOnlyNearbyRespawns(float playback, float remaining, float expected)
    {
        var view = Type.GetType("KillReplayView, Assembly-CSharp", true);
        float hold = (float)view.GetMethod("RespawnBridge", Flags).Invoke(null, new object[] { playback, remaining });
        Assert.That(hold, Is.EqualTo(expected).Within(.0001f));
    }

    private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic |
        BindingFlags.Instance | BindingFlags.Static;
    private static Type Clip => Type.GetType("KillReplayClip, Assembly-CSharp", true);
    private static object Call(object target, string name, params object[] args)
        => target.GetType().GetMethod(name, Flags).Invoke(target, args);
    private static object Static(string name, params object[] args)
        => Clip.GetMethod(name, Flags).Invoke(null, args);
    private static T Get<T>(object target, string name)
        => (T)target.GetType().GetProperty(name, Flags).GetValue(target);
    private static T Field<T>(object target, string name)
        => (T)target.GetType().GetField(name, Flags).GetValue(target);
    private static void Set(object target, string name, object value)
        => target.GetType().GetField(name, Flags).SetValue(target, value);
    private static int Constant(string name) => (int)Clip.GetField(name, Flags).GetRawConstantValue();

    private static object History() => Activator.CreateInstance(Clip.GetNestedType("History", Flags), true);

    private static object Pose(int position, int gun)
    {
        object pose = Activator.CreateInstance(Clip.GetNestedType("Pose", Flags));
        Set(pose, "Position", new Vector3(position, 0f, 0f));
        Set(pose, "Eye", new Vector3(position, 1f, 0f));
        Set(pose, "Yaw", 45f);
        Set(pose, "GunForm", gun);
        return pose;
    }

    private static void Shot(object history, int tick, int form, int kind, bool pellet)
    {
        var method = history.GetType().GetMethod("RecordShot", Flags);
        var parameters = method.GetParameters();
        method.Invoke(history, new object[] { tick, form, new Vector3(tick, 0f, 0f),
            Enum.ToObject(parameters[3].ParameterType, 0), Vector3.up,
            Enum.ToObject(parameters[5].ParameterType, kind), pellet });
    }

    [Test]
    public void HistoryRetainsNineSecondsAndSamplesAcrossRingWrap()
    {
        object history = History();
        for (int i = 0; i <= 500; i++) Call(history, "Record", i, Pose(i, 1));
        Assert.AreEqual(140, Call(history, "FirstTick", 500));
        Assert.AreEqual(140f, Field<Vector3>(Call(history, "At", 139, Pose(-1, 0)), "Position").x);
        Assert.AreEqual(401f, Field<Vector3>(Call(history, "At", 401, Pose(-1, 0)), "Position").x);
        Call(history, "Clear");
        Assert.AreEqual(501, Call(history, "FirstTick", 501));
    }

    [Test]
    public void NineSecondClipShortensWithoutCorruptingShotsWeaponsOrExtraDrones()
    {
        object longClip = Activator.CreateInstance(Clip, true);
        Set(longClip, "Extended", true);
        Set(longClip, "GunForm", 3);
        Set(longClip, "VictimGunForm", 2);
        Set(longClip, "DeathFlags", 1);
        Set(longClip, "GrenadePath", new Vector3[Constant("HighlightWindowTicks") + 1]);
        int length = Constant("HighlightDataLength");
        var frames = new Vector3[length];
        for (int i = 0; i < Constant("HighlightFrameCount"); i++) frames[i * 3] = new Vector3(i, 0f, 0f);
        frames[length - 2] = new Vector3(0f, 280f, 0f);
        Set(longClip, "Frames", frames);
        Call(longClip, "SetLaunchPose", new Vector3(4f, 5f, 6f), 35f, 22);
        Call(longClip, "SetStickInterval", 260, 360, 0.6f);
        Call(longClip, "SetWeaponSample", 300, 3, 2, 10f, true, false);
        object killer = History(), victim = History();
        Shot(killer, 700, 0, 0, false);
        Shot(killer, 940, 3, 2, false);
        Shot(killer, 940, 3, 2, true);
        Shot(victim, 1000, 2, 1, false);
        Call(killer, "RecordTrigger", 940, Vector3.one, Vector3.forward, 2f, 5f, true);
        Call(longClip, "CaptureShots", killer, victim, 1000);
        var fullShots = Field<Vector4[]>(longClip, "Shots");
        Assert.AreEqual(4, fullShots.Length);
        Assert.AreEqual(300, Static("ShotTick", fullShots[1]));
        Assert.AreEqual(3, Static("ShotForm", fullShots[1]));
        Assert.AreEqual(360, Static("ShotTick", fullShots[3]));
        Assert.AreEqual(true, Static("VictimShot", fullShots[3]));

        object extraHistory = History();
        Call(extraHistory, "Record", 640, Pose(1, 3));
        Call(extraHistory, "Record", 920, Pose(2, 3));
        Shot(extraHistory, 890, 2, 2, false);
        Call(extraHistory, "RecordTrigger", 890, Vector3.one, Vector3.right, 2f, 5f, false);
        Assert.AreEqual(true, Call(longClip, "AddExtra", 7, extraHistory, Pose(2, 3), 1000, 920, true, Vector3.up, true, true, null));
        Assert.AreEqual(true, Call(longClip, "AddExtra", 8, extraHistory, Pose(2, 3), 1000, 700, false, Vector3.up, false, true, null));
        Assert.AreEqual(3, Call(longClip, "ExtraGunForm", 0));

        int collected = Constant("PickupCollected"), stationary = Constant("PickupStationary"), aerial = Constant("PickupAerial");
        int stillPresent = Constant("PickupStillPresent");
        Set(longClip, "Pickups", new Vector3[] {
            Vector3.one, Vector3.zero, new Vector3(12, 7, 1), new Vector3(100, 300, collected | aerial), new Vector3(15, 7, -1),
            Vector3.right, Vector3.right, new Vector3(-100, -1, 1), new Vector3(200, stillPresent, stationary), new Vector3(-1, -1, -1),
            Vector3.forward, Vector3.zero, new Vector3(13, 8, 1), new Vector3(10, 200, collected), new Vector3(15, 8, -1)
        });
        int grenadeFx = Constant("FxGrenade"), blastFx = Constant("FxBlast"), baseFx = Constant("FxHeistBase"), dashFx = Constant("FxDash");
        Set(longClip, "Effects", new Vector3[] {
            new Vector3(grenadeFx, 120, 7), Vector3.one, new Vector3(1, 1, 0),
            new Vector3(baseFx, 200, 0), Vector3.zero, Vector3.one,
            new Vector3(grenadeFx, 236, 7), Vector3.right, new Vector3(2, 1, 0),
            new Vector3(dashFx, 300, 7), Vector3.up, new Vector3(3, 0, -4),
            new Vector3(blastFx, 320, 7), Vector3.forward, new Vector3(2, 0, 0)
        });
        object shortClip = Call(longClip, "Shortened");
        var fxData = Field<Vector3[]>(shortClip, "Effects");
        Assert.AreEqual(12, fxData.Length);
        Assert.AreEqual(new Vector3(baseFx, -40, 0), fxData[0]);
        Assert.AreEqual(new Vector3(grenadeFx, -4, 7), fxData[3]);
        // A recorded air dash keeps its rebased tick and direction for the replayed jet burst
        Assert.AreEqual(new Vector3(dashFx, 60, 7), fxData[6]);
        Assert.AreEqual(new Vector3(3, 0, -4), fxData[8]);
        Assert.AreEqual(new Vector3(blastFx, 80, 7), fxData[9]);
        Assert.AreEqual(true, Static("ValidFxData", fxData, false));
        var pickupData = Field<Vector3[]>(shortClip, "Pickups");
        Assert.AreEqual(10, pickupData.Length);
        // The host's air-catch classification survives trimming
        Assert.AreEqual(new Vector3(-140, 60, collected | aerial), pickupData[3]);
        Assert.AreEqual(new Vector3(-40, stillPresent, stationary), pickupData[8]);
        Assert.AreEqual(true, Static("ValidPickupData", pickupData, false));
        Assert.IsFalse(Field<bool>(shortClip, "Extended"));
        Assert.AreEqual(3f, Get<float>(shortClip, "LeadSeconds"));
        Assert.AreEqual(20f, Field<Vector3[]>(shortClip, "Frames")[0].x);
        Assert.AreEqual(40, Get<int>(shortClip, "VictimStart"));
        Assert.AreEqual(new Vector3(4f, 5f, 6f), Get<Vector3>(shortClip, "LaunchPosition"));
        Assert.AreEqual(new Vector3(20f, 120f, 0.6f), Get<Vector3>(shortClip, "StickInterval"));
        Assert.AreEqual(121, Field<Vector3[]>(shortClip, "GrenadePath").Length);
        Assert.AreEqual(3, Call(shortClip, "FormAt", 60, false));
        Assert.AreEqual(true, Call(shortClip, "VictimCrouchedAt", 60));
        Assert.AreEqual(1, Get<int>(shortClip, "ExtraCount"));
        Assert.AreEqual(40, Call(shortClip, "ExtraDeathTick", 0));
        Assert.AreEqual(3, Call(shortClip, "ExtraGunForm", 0));
        Assert.AreEqual(true, Call(shortClip, "ExtraGoldenCap", 0));
        Assert.AreEqual(1, Call(shortClip, "ExtraShotCount", 0));
        Vector4 extraShot = (Vector4)Call(shortClip, "ExtraShot", 0, 0);
        Assert.AreEqual(10, Static("ShotTick", extraShot));
        Assert.AreEqual(2, Static("ShotForm", extraShot));
        Assert.AreEqual(Vector3.right, Call(shortClip, "ExtraMuzzle", 0, 0));
        Assert.AreEqual(true, Call(shortClip, "ExtraHasMuzzle", 0, 0));
        var shortShots = Field<Vector4[]>(shortClip, "Shots");
        Assert.AreEqual(3, shortShots.Length);
        Assert.AreEqual(60, Static("ShotTick", shortShots[0]));
        Assert.AreEqual(3, Static("ShotForm", shortShots[0]));
        Assert.AreEqual(120, Static("ShotTick", shortShots[2]));
        Assert.AreEqual(true, Static("VictimShot", shortShots[2]));
        Assert.AreEqual(1, Array.FindAll(shortShots, shot => (bool)Static("ExtraPellet", shot)).Length);
        Assert.AreEqual(3, Get<int>(shortClip, "TriggerEnd") - Constant("DataLength"));
    }

    [Test]
    public void BestPlayUsesRealTimeContextAndFinalReplayStaysShort()
    {
        object clip = Activator.CreateInstance(Clip, true);
        Set(clip, "Extended", true);
        Set(clip, "Frames", new Vector3[Constant("HighlightDataLength")]);
        Set(clip, "Shots", Array.Empty<Vector4>());
        Assert.AreEqual(9f, Get<float>(clip, "LeadSeconds"));
        Assert.AreEqual(6f, (float)Call(clip, "EndReplayTime", true, 6f), 1e-4f);
        float duration = (float)Call(clip, "EndReplayLength", true);
        Assert.That(duration, Is.InRange(10f, 11f));
        Assert.AreEqual(Get<float>(clip, "ClipDuration"), (float)Call(clip, "EndReplayTime", true, duration), 1e-4f);
        object shortClip = Call(clip, "Shortened");
        float final = (float)Call(shortClip, "EndReplayLength", false);
        Assert.That(final, Is.InRange(4f, 7f));
        Assert.AreEqual(Get<float>(shortClip, "ClipDuration"), (float)Call(shortClip, "EndReplayTime", false, final), 1e-4f);
    }
}

// Geometry and framing checks for the decisive cap camera, independent of a network runner.
public class CapCinematicTests
{
    private static readonly MethodInfo ScoreMethod = Type.GetType("Manager+CapCinematic, Assembly-CSharp", true)
        .GetMethod("Score", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly Vector3 Focus = new Vector3(500f, 400f, 500f);

    private static float Score(Vector3 offset, float aspect = 1.6f)
    {
        return (float)ScoreMethod.Invoke(null, new object[] { Focus, offset, Focus - Vector3.right,
            Focus + Vector3.right, true, .55f, aspect, null });
    }

    [TestCase(-.5f)]
    [TestCase(.5f)]
    public void PostAcrossEitherSubjectCostsMoreThanMovingCloser(float x)
    {
        var post = new GameObject("Replay window post");
        try
        {
            post.transform.position = Focus + new Vector3(x, 0f, -2f);
            var collider = post.AddComponent<BoxCollider>();
            collider.size = new Vector3(.1f, 2f, .1f);
            Physics.SyncTransforms();
            Vector3 preferred = Vector3.back * 4f;
            Assert.IsFalse(Physics.Linecast(Focus, Focus + preferred));
            float alternate = Score(Vector3.forward * 3f);
            Assert.Greater(alternate, Score(preferred));
            collider.enabled = false;
            Assert.Greater(Score(preferred), alternate);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(post);
        }
    }

    [Test]
    public void PortraitFramePenalizesCroppedSubjects()
    {
        Vector3 view = Vector3.back * 3f;
        Assert.Greater(Score(view), Score(view, .56f));
    }

    [Test]
    public void SideViewSeparatesScorerAndPickup()
    {
        Assert.Greater(Score(Vector3.back * 4f), Score(Vector3.right * 4f));
    }
}
