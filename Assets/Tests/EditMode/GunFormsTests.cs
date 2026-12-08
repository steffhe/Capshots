using NUnit.Framework;
using UnityEngine;

public class GunFormsTests
{
    [TestCase(0, 1, 4, 1)]
    [TestCase(2, 1, 4, 3)]
    [TestCase(3, 1, 4, 0)]   // next from the last form wraps to the first (the touch SWAP button)
    [TestCase(0, -1, 4, 3)]  // previous from the first wraps to the last
    [TestCase(2, -1, 4, 1)]
    [TestCase(0, 1, 1, 0)]
    [TestCase(0, 1, 0, 0)]
    public void Step_WrapsRoundBothEnds(int current, int by, int count, int expected)
    {
        Assert.AreEqual(expected, GunForms.Step(current, by, count));
    }

    [Test]
    public void Step_NextReachesEveryFormAndComesBack()
    {
        int slot = 0;
        bool[] seen = new bool[4];
        for (int i = 0; i < 4; i++) { seen[slot] = true; slot = GunForms.Step(slot, 1, 4); }
        Assert.AreEqual(0, slot);
        CollectionAssert.DoesNotContain(seen, false);
    }

    private static Gun Named(string name)
    {
        Gun gun = ScriptableObject.CreateInstance<Gun>();
        gun.gunName = name;
        return gun;
    }

    [Test]
    public void IndexOf_FindsTheFormByName()
    {
        Gun[] loadout = { Named("Shotgun"), Named("Machine Gun"), Named("Pistol"), Named("Sniper Rifle") };
        Assert.AreEqual(2, GunForms.IndexOf(loadout, "Pistol", 1));
        Assert.AreEqual(0, GunForms.IndexOf(loadout, "Shotgun", 1));
    }

    [Test]
    public void IndexOf_FallsBackWhenThereIsNoSuchForm()
    {
        Gun[] loadout = { Named("Shotgun"), Named("Machine Gun") };
        Assert.AreEqual(1, GunForms.IndexOf(loadout, "", 1));
        Assert.AreEqual(1, GunForms.IndexOf(loadout, null, 1));
        Assert.AreEqual(1, GunForms.IndexOf(loadout, "Rocket Launcher", 1));
        Assert.AreEqual(1, GunForms.IndexOf(new Gun[] { null }, "Shotgun", 1));
        Assert.AreEqual(1, GunForms.IndexOf(null, "Shotgun", 1));
    }

    [TestCase("Pistol", 0.055f)]
    [TestCase("Machine Gun", 0.055f)]
    public void Ads_RearSightHasClearHorizontalOpening(string gunName, float minimumOpening)
    {
        GameObject prefab = Resources.Load<GameObject>(gunName);
        Assert.IsNotNull(prefab);
        Transform sights = prefab.transform.Find("Anchor/Design/Sights");
        Assert.IsNotNull(sights);
        Transform left = sights.Find(gunName == "Pistol" ? "Rear Left" : "Ring Left");
        Transform right = sights.Find(gunName == "Pistol" ? "Rear Right" : "Ring Right");
        Assert.IsNotNull(left);
        Assert.IsNotNull(right);
        float opening = right.localPosition.x - right.localScale.x * .5f
            - left.localPosition.x - left.localScale.x * .5f;
        Assert.GreaterOrEqual(opening, minimumOpening);
    }

    [Test]
    public void Sniper_ReticleFitsInsideScopeOpening()
    {
        GameObject prefab = Resources.Load<GameObject>("Sniper Rifle");
        Assert.IsNotNull(prefab);
        Transform design = prefab.transform.Find("Anchor/Design");
        Transform bottom = design.Find("Scope Bottom"), top = design.Find("Scope Top");
        Transform left = design.Find("Scope Left"), right = design.Find("Scope Right");
        Transform reticle = design.Find("Reticle");
        float minY = bottom.localPosition.y + bottom.localScale.x * .5f;
        float maxY = top.localPosition.y - top.localScale.x * .5f;
        float minX = left.localPosition.x + left.localScale.x * .5f;
        float maxX = right.localPosition.x - right.localScale.x * .5f;
        foreach (Transform mark in reticle)
        {
            Vector3 center = reticle.localPosition + mark.localPosition;
            Vector3 half = mark.localScale * .5f;
            Assert.Greater(center.x - half.x, minX, mark.name);
            Assert.Less(center.x + half.x, maxX, mark.name);
            Assert.Greater(center.y - half.y, minY, mark.name);
            Assert.Less(center.y + half.y, maxY, mark.name);
        }
    }

}
