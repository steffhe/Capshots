using NUnit.Framework;
using UnityEngine;
using Layout = GunSatelliteLayout;

public class GunSatelliteLayoutTests
{
    [TestCase(Layout.Form.Tight,2)]
    [TestCase(Layout.Form.Orbit,12)]
    [TestCase(Layout.Form.Fan,1)]
    [TestCase(Layout.Form.Rail,1)]
    public void PreviewBurstMatchesGunForm(Layout.Form form,int expected)
    {
        Assert.AreEqual(expected,Layout.PreviewBurstSize(form));
    }

    [Test]
    public void ExplicitMachineGunBurstSurvivesLongerThanSingleShotRenderWindow()
    {
        var burst = new Layout.PreviewBurst();
        Assert.IsFalse(burst.IsActive(10f));
        burst.Start(Layout.Form.Orbit, .125f, 10f);
        for (int shot=0; shot<12; shot++)
        {
            float now=10f+shot*.125f;
            Assert.IsTrue(burst.IsActive(now));
            Assert.IsTrue(burst.TryFire(now));
            Assert.IsFalse(burst.TryFire(now));
            Assert.AreEqual(11-shot,burst.Remaining);
        }
        Assert.IsTrue(burst.IsActive(12f));
        Assert.IsFalse(burst.TryFire(12f));
        Assert.IsFalse(burst.IsActive(14f));
    }

    [Test]
    public void ExplicitBurstDoesNotCatchUpAfterFrameHitchAndRemainsRenderable()
    {
        var burst = new Layout.PreviewBurst();
        burst.Start(Layout.Form.Orbit, .125f, 10f);
        Assert.IsTrue(burst.TryFire(10f));
        Assert.IsTrue(burst.IsActive(20f));
        Assert.IsTrue(burst.TryFire(20f));
        Assert.AreEqual(10,burst.Remaining);
        Assert.IsFalse(burst.TryFire(20f));
        Assert.IsTrue(burst.TryFire(20.125f));
        Assert.AreEqual(9,burst.Remaining);
    }

    [Test]
    public void DisablingOrRestartingPreviewCancelsPriorShots()
    {
        var burst = new Layout.PreviewBurst();
        burst.Start(Layout.Form.Orbit, .125f, 10f);
        Assert.IsTrue(burst.TryFire(10f));
        burst.Reset();
        Assert.IsFalse(burst.IsActive(10f));
        Assert.IsFalse(burst.TryFire(100f));
        burst.Start(Layout.Form.Tight, .125f, 101f);
        Assert.IsTrue(burst.TryFire(101f));
        Assert.IsFalse(burst.TryFire(101.0625f));
        Assert.IsTrue(burst.TryFire(101.125f));
        Assert.AreEqual(0,burst.Remaining);
        Assert.IsFalse(burst.TryFire(102f));
        burst.Reset();
        Assert.IsFalse(burst.IsActive(102f));
    }

    // The game's gun models' parts (Assets/Resources), in their own space
    private static Layout.Shape Pistol => new Layout.Shape
    {
        body = new Bounds(new Vector3(0.444f, 0.288f, 1.333f), new Vector3(0.14f, 0.218f, 0.62f)),
    };
    private static Layout.Shape MachineGun => new Layout.Shape
    {
        body = new Bounds(new Vector3(0.444f, 0.288f, 1.395f), new Vector3(0.14f, 0.218f, 0.75f)),
    };
    private static Layout.Shape Shotgun => new Layout.Shape
    {
        body = new Bounds(new Vector3(0.444f, 0.288f, 1.45f), new Vector3(0.2f, 0.26f, 1.15f)),
        hasUnder = true,
        under = new Bounds(new Vector3(0.444f, 0.12f, 1.68f), new Vector3(0.17f, 0.1f, 0.42f)),
    };
    private static Layout.Shape Sniper => new Layout.Shape
    {
        body = new Bounds(new Vector3(0.444f, 0.288f, 1.564f), new Vector3(0.14f, 0.218f, 1.125f)),
        hasBarrel = true,
        barrel = new Bounds(new Vector3(0.444f, 0.34f, 2.66f), new Vector3(0.109f, 0.075f, 1.496f)),
    };

    [TestCase(Layout.Form.Tight)]
    [TestCase(Layout.Form.Orbit)]
    [TestCase(Layout.Form.Fan)]
    [TestCase(Layout.Form.Rail)]
    public void DisplayReachContainsAnimatedPlateAndStripCorners(Layout.Form form)
    {
        Layout.Shape shape=form==Layout.Form.Tight?Pistol:form==Layout.Form.Orbit?MachineGun:form==Layout.Form.Fan?Shotgun:Sniper;
        Vector3 pivot=Vector3.zero;
        float reach=Layout.DisplayReach(form,shape,pivot),largest=0f;
        foreach(float shot in new[]{0f,.035f,.063f,.091f,.119f,.147f,.175f,.203f,.231f,.27f,.46f,100f})
        foreach(float aim in new[]{0f,.5f,1f})
        for(int phase=0;phase<16;phase++)
        for(int i=0;i<Layout.Count;i++)
        {
            Layout.Pose pose=Layout.Arrange(form,i,shape,At(shot,phase*.47f,phase*Mathf.PI/8f,aim));
            for(int corner=0;corner<8;corner++)
            {
                // Also enclose the illuminated strip protruding beyond the plate.
                Vector3 d=Vector3.Scale(pose.size*.5f,new Vector3((corner&1)==0?-1f:1f,(corner&2)==0?-1.32f:1.32f,(corner&4)==0?-1f:1f));
                float distance=(pose.position+pose.rotation*d-pivot).magnitude;
                largest=Mathf.Max(largest,distance);
            }
        }
        Assert.LessOrEqual(largest,reach+.0001f);
    }

    private static Layout.Motion At(float shotAge, float time = 0f, float spin = 0f, float aim = 0f)
    {
        return new Layout.Motion { time = time, spin = spin, shotAge = shotAge, aim = aim };
    }

    private static readonly Layout.Motion Rest = At(100f);
    // A moment into a shot, at its strongest
    private static readonly Layout.Motion Firing = At(0.035f);

    private static Gun MakeGun(int burst, int pellets = 1, float scopeFov = 0f)
    {
        Gun gun = ScriptableObject.CreateInstance<Gun>();
        gun.burst = burst;
        gun.pellets = pellets;
        gun.scopeFov = scopeFov;
        return gun;
    }

    [Test]
    public void FormOf_ClassifiesEachGun()
    {
        Assert.AreEqual(Layout.Form.Fan, Layout.FormOf(MakeGun(0, 8)));
        Assert.AreEqual(Layout.Form.Orbit, Layout.FormOf(MakeGun(1)));
        Assert.AreEqual(Layout.Form.Tight, Layout.FormOf(MakeGun(0)));
        Assert.AreEqual(Layout.Form.Rail, Layout.FormOf(MakeGun(0, 1, 20f)));
        Assert.AreEqual(Layout.Form.Tight, Layout.FormOf(null));
    }

    [Test]
    public void Kick_RisesFastAndDiesAway()
    {
        Assert.AreEqual(0f, Layout.Kick(-0.1f));
        Assert.AreEqual(0f, Layout.Kick(0f));
        Assert.AreEqual(1f, Layout.Kick(0.035f), 1e-4f);
        Assert.Less(Layout.Kick(0.3f), 0.05f);
        Assert.Less(Layout.Kick(100f), 1e-4f);
    }

    [Test]
    public void Pump_RacksAfterTheShotAndComesBack()
    {
        Assert.AreEqual(0f, Layout.Pump(0f));
        Assert.Greater(Layout.Pump(0.27f), 0.9f);
        Assert.AreEqual(0f, Layout.Pump(0.5f), "Pump must settle before the next rebalanced shotgun shot");
        Assert.AreEqual(0f, Layout.Pump(1f));
    }

    [Test]
    public void TheSniperBarrelIsTheSegments()
    {
        Assert.AreEqual("Barrel", Layout.ReplacedPart(Layout.Form.Rail));
        Assert.IsNull(Layout.ReplacedPart(Layout.Form.Tight));

        Bounds barrel = Sniper.barrel;
        float lastZ = float.MinValue;
        for (int i = 0; i < Layout.Count; i++)
        {
            Layout.Pose pose = Layout.Arrange(Layout.Form.Rail, i, Sniper, Rest);
            Assert.Greater(pose.position.z, lastZ, "in order, back to front");
            Assert.That(pose.position.z, Is.InRange(barrel.min.z, barrel.max.z), "piece " + i);
            Assert.AreEqual(barrel.center.y, pose.position.y, 1e-4f);
            Assert.Greater(pose.size.x, barrel.size.x * 0.9f, "as thick as the barrel");
            lastZ = pose.position.z;
        }
    }

    [Test]
    public void AShotRunsAWaveDownTheSniperBarrel()
    {
        // Just after the shot the back segment has moved further than the front one
        Layout.Motion early = At(0.02f);
        float back = Layout.Arrange(Layout.Form.Rail, 0, Sniper, early).position.z - Layout.Arrange(Layout.Form.Rail, 0, Sniper, Rest).position.z;
        float front = Layout.Arrange(Layout.Form.Rail, Layout.Count - 1, Sniper, early).position.z - Layout.Arrange(Layout.Form.Rail, Layout.Count - 1, Sniper, Rest).position.z;
        Assert.Greater(back, front);
        Assert.Greater(back, 0f);
    }

    [Test]
    public void TheRotaryBarrelSpinsOffTheFrontOfTheBody()
    {
        Layout.Shape gun = MachineGun;
        Assert.Greater(gun.body.size.z, Pistol.body.size.z);
        Assert.Less(gun.body.size.z, Pistol.body.size.z * 1.3f);
        Vector3 muzzle = gun.Muzzle;
        for (int i = 0; i < Layout.Count; i++)
        {
            Layout.Pose pose = Layout.Arrange(Layout.Form.Orbit, i, gun, Rest);
            Assert.Greater(pose.position.z - pose.size.z * 0.5f, gun.body.max.z, "in front of the body");
            Assert.Less(pose.position.z + pose.size.z * 0.5f, 2.15f, "compact rotary tip");
            float fromAxis = new Vector2(pose.position.x - muzzle.x, pose.position.y - muzzle.y).magnitude;
            Assert.AreEqual(Layout.RotaryRadius(gun), fromAxis, 1e-4f);
        }
        Vector3 still = Layout.Arrange(Layout.Form.Orbit, 0, gun, At(100f, 0f, 0f)).position;
        Vector3 turned = Layout.Arrange(Layout.Form.Orbit, 0, gun, At(100f, 0f, 1f)).position;
        Assert.Greater(Vector3.Distance(still, turned), 0.03f);
    }

    [Test]
    public void TheShotgunClawBloomsOnEachShot()
    {
        Layout.Shape gun = Shotgun;
        Vector3 muzzle = gun.Muzzle;
        for (int i = 0; i < Layout.ClawPetals; i++)
        {
            Vector3 rest = Layout.Arrange(Layout.Form.Fan, i, gun, Rest).position;
            Vector3 blast = Layout.Arrange(Layout.Form.Fan, i, gun, Firing).position;
            float restOut = new Vector2(rest.x - muzzle.x, rest.y - muzzle.y).magnitude;
            float blastOut = new Vector2(blast.x - muzzle.x, blast.y - muzzle.y).magnitude;
            Assert.Greater(blastOut, restOut + 0.02f, "petal " + i);
        }
    }

    [Test]
    public void TheShotgunPumpRacksBack()
    {
        for (int i = Layout.ClawPetals; i < Layout.Count; i++)
        {
            float rest = Layout.Arrange(Layout.Form.Fan, i, Shotgun, Rest).position.z;
            float racked = Layout.Arrange(Layout.Form.Fan, i, Shotgun, At(0.35f)).position.z;
            Assert.Less(racked, rest - 0.1f, "plate " + i);
        }
    }

    [Test]
    public void ThePistolsSidePanelsRecoilAndTheRestTuckAway()
    {
        for (int i = 0; i < Layout.Count; i++)
        {
            Layout.Pose rest = Layout.Arrange(Layout.Form.Tight, i, Pistol, Rest);
            if (i >= 4) { Assert.AreEqual(Vector3.zero, rest.size, "piece " + i); continue; }
            Assert.Greater(rest.size.sqrMagnitude, 0f, "piece " + i);
        }
        for (int i = 0; i < 2; i++)
        {
            float rest = Layout.Arrange(Layout.Form.Tight, i, Pistol, Rest).position.z;
            float shot = Layout.Arrange(Layout.Form.Tight, i, Pistol, Firing).position.z;
            Assert.Less(shot, rest - 0.05f, "panel " + i);
        }
    }

    // Aimed down the sights, nothing may rise into the line of sight above the body
    [TestCase(Layout.Form.Tight)]
    [TestCase(Layout.Form.Orbit)]
    public void NothingRisesAboveTheBody(Layout.Form form)
    {
        Layout.Shape gun = form == Layout.Form.Tight ? Pistol : MachineGun;
        foreach (Layout.Motion motion in new[] { Rest, Firing, At(100f, 3f, 2f, 1f) })
        {
            for (int i = 0; i < Layout.Count; i++)
            {
                Assert.LessOrEqual(Layout.Top(Layout.Arrange(form, i, gun, motion)), gun.body.max.y, "piece " + i);
            }
        }
    }

    [Test]
    public void TheSniperBarrelStaysUnderTheScope()
    {
        const float scopeBottom = 0.422f - 0.005f; // the Scope Bottom part, less its thickness
        foreach (Layout.Motion motion in new[] { Rest, Firing, At(0.05f, 7f) })
        {
            for (int i = 0; i < Layout.Count; i++)
            {
                Assert.Less(Layout.Top(Layout.Arrange(Layout.Form.Rail, i, Sniper, motion)), scopeBottom, "piece " + i);
            }
        }
    }

    [Test]
    public void TheShotgunClawLeavesTheBeadClear()
    {
        // Whatever rises above the body stays well off to the side of the bead
        Layout.Shape gun = Shotgun;
        foreach (Layout.Motion motion in new[] { Rest, Firing })
        {
            for (int i = 0; i < Layout.Count; i++)
            {
                Layout.Pose pose = Layout.Arrange(Layout.Form.Fan, i, gun, motion);
                if (Layout.Top(pose) <= gun.body.max.y) continue;
                Assert.Greater(Mathf.Abs(pose.position.x - gun.body.center.x), gun.body.size.x * 0.5f, "piece " + i);
            }
        }
    }
    [Test]
    public void TracerProfilesStartAtTheRecordedRayAndStayBounded()
    {
        foreach (Layout.Form form in System.Enum.GetValues(typeof(Layout.Form)))
        {
            Assert.AreEqual(0f, Layout.TracerRetraction(form, 0f));
            Assert.AreEqual(1f, Layout.TracerWidth(form, 0f), 0.0001f);
            float previous = 0f;
            for (int i = 1; i <= 20; i++)
            {
                float t = i / 20f;
                float tail = Layout.TracerRetraction(form, t);
                Assert.That(tail, Is.InRange(previous, 1f));
                Assert.That(Layout.TracerWidth(form, t), Is.InRange(0f, 1.2f));
                previous = tail;
            }
        }
        Assert.AreEqual(0f, Layout.TracerRetraction(Layout.Form.Rail, 1f));
        Assert.Greater(Layout.RotorTarget(0.02f, 0.075f), Layout.RotorTarget(0.5f, 0.075f));
        Assert.AreEqual(1f, Layout.RotorTarget(2f, 0.075f), 0.0001f);
        Assert.Less(Layout.RotorTarget(0.02f, 0.075f, 0.18f), Layout.RotorTarget(0.02f, 0.075f, 1f));
    }
}
