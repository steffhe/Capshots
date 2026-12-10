using NUnit.Framework;

public class MenuRulesTests
{
    [TestCase(20f,.35f,-7f)]
    [TestCase(-20f,.35f,7f)]
    [TestCase(1f,30f,-30f)]
    [TestCase(-1f,30f,30f)]
    [TestCase(0f,110f,0f)]
    public void PreviewTurnMatchesScreenRelativeDirection(float input,float sensitivity,float expected)
    {
        Assert.AreEqual(expected,MenuRules.PreviewTurnDegrees(input,sensitivity),.001f);
    }

    [TestCase(1.2f)]
    [TestCase(3f)]
    [TestCase(8f)]
    public void PreviewRayTracksScreenRightAndUpEvenAtCloseCamera(float depth)
    {
        var origin=UnityEngine.Vector3.zero;
        var mount=new UnityEngine.Vector3(0f,0f,depth);
        var rest=UnityEngine.Quaternion.Euler(0f,180f,0f);
        var forward=UnityEngine.Vector3.forward;
        var center=MenuRules.PreviewAim(new UnityEngine.Ray(origin,forward),origin,forward,mount,rest);
        Assert.Less(center.sqrMagnitude,.0001f);
        var right=MenuRules.PreviewAim(new UnityEngine.Ray(origin,new UnityEngine.Vector3(.3f,0f,1f)),origin,forward,mount,rest);
        var up=MenuRules.PreviewAim(new UnityEngine.Ray(origin,new UnityEngine.Vector3(0f,.3f,1f)),origin,forward,mount,rest);
        Assert.Less(right.x,0f);
        Assert.Greater(up.y,0f);
        Assert.Greater((rest*MenuRules.PreviewAimRotation(right)*forward).x,0f);
    }

    [Test]
    public void PreviewMomentumContinuesAfterReleaseThenDecays()
    {
        float speed=MenuRules.PreviewSpinSpeed(0f,-9f,.02f,true,0f);
        Assert.Less(speed,0f);
        float released=MenuRules.PreviewSpinSpeed(speed,0f,.02f,false,0f);
        Assert.Less(released,0f);
        Assert.Greater(released,speed);
        for(int i=0;i<200;i++) released=MenuRules.PreviewSpinSpeed(released,0f,.02f,false,0f);
        Assert.Less(System.Math.Abs(released),.01f);
        Assert.AreEqual(-200f,MenuRules.PreviewSpinSpeed(0f,0f,.02f,false,1f));
    }

    [Test]
    public void SafeAnchors_MapTheSafeAreaToAnchors()
    {
        MenuRules.SafeAnchors(100f, 0f, 1720f, 1000f, 1920f, 1080f, out float minX, out float minY, out float maxX, out float maxY);
        Assert.AreEqual(100f / 1920f, minX, 1e-5f);
        Assert.AreEqual(0f, minY, 1e-5f);
        Assert.AreEqual(1820f / 1920f, maxX, 1e-5f);
        Assert.AreEqual(1000f / 1080f, maxY, 1e-5f);
    }

    [TestCase(0f, 0f, 0f, 0f, 1920f, 1080f)]
    [TestCase(0f, 0f, 1920f, 1080f, 0f, 0f)]
    public void SafeAnchors_FallBackToTheWholeScreen(float x, float y, float w, float h, float sw, float sh)
    {
        MenuRules.SafeAnchors(x, y, w, h, sw, sh, out float minX, out float minY, out float maxX, out float maxY);
        Assert.AreEqual(0f, minX);
        Assert.AreEqual(0f, minY);
        Assert.AreEqual(1f, maxX);
        Assert.AreEqual(1f, maxY);
    }

    [TestCase(1920f, 1080f, false)]
    [TestCase(3440f, 1440f, false)]
    [TestCase(1024f, 768f, true)]
    [TestCase(1280f, 600f, true)]
    [TestCase(2340f, 1080f, false)]
    public void IsCompact_ForNarrowOrShortWindows(float width, float height, bool expected)
    {
        Assert.AreEqual(expected, MenuRules.IsCompact(width, height));
    }

    [TestCase(1000f, 200f, 16f, 6, 4)]
    [TestCase(100f, 200f, 16f, 6, 1)]
    [TestCase(5000f, 200f, 16f, 6, 6)]
    public void Columns_FitAsManyCardsAsTheWidthAllows(float width, float card, float spacing, int max, int expected)
    {
        Assert.AreEqual(expected, MenuRules.Columns(width, card, spacing, max));
    }

    [TestCase(960f, 24f, 24f)]
    [TestCase(1280f, 24f, 24f)]
    [TestCase(1920f, 240f, 32f)]
    [TestCase(2560f, 252f, 32f)]
    public void HomeSideWidth_ReservesCentralDroneLane(float width, float left, float right)
    {
        float available = width - left - right;
        float side = MenuRules.HomeSideWidth(width, left, right);
        Assert.GreaterOrEqual(available - side * 2f, available * 0.35f);
        Assert.Greater(side, 0f);
    }

    [TestCase(440f, 480f, 600f, 554f, 1f)]
    [TestCase(440f, 620f, 600f, 554f, 554f / 620f)]
    [TestCase(1192f, 600f, 1000f, 554f, 1000f / 1192f)]
    [TestCase(1192f, 600f, 1500f, 480f, 0.8f)]
    [TestCase(440f, 480f, 600f, -10f, 0f)]
    public void FitScale_RespectsBothAvailableDimensions(float width, float height, float availableWidth, float availableHeight, float expected)
    {
        Assert.AreEqual(expected, MenuRules.FitScale(width, height, availableWidth, availableHeight), 1e-5f);
    }

    [Test]
    public void XpProgress_IsTheShareOfTheLevelEarned()
    {
        Assert.AreEqual(0f, MenuRules.XpProgress(0, 0), 1e-5f);
        Assert.AreEqual(0.5f, MenuRules.XpProgress(ProfileData.XpToNextLevel(3) / 2, 3), 1e-2f);
        Assert.AreEqual(1f, MenuRules.XpProgress(int.MaxValue, 3), 1e-5f);
    }

    [Test]
    public void NextCosmeticUnlockLevel_IsTheSoonestHatOrFace()
    {
        Assert.AreEqual(1, MenuRules.NextCosmeticUnlockLevel(0));
        Assert.AreEqual(Hats.UnlockLevel(Hats.GoldenCap), MenuRules.NextCosmeticUnlockLevel(Hats.UnlockLevel(Hats.GoldenCap) - 1));
        Assert.AreEqual(-1, MenuRules.NextCosmeticUnlockLevel(1000));
    }

    [Test]
    public void EveryLevelThroughGoldenCapHasACosmeticReward()
    {
        for (int level = 1; level <= Hats.UnlockLevel(Hats.GoldenCap); level++)
            Assert.AreEqual(level, MenuRules.NextCosmeticUnlockLevel(level - 1), $"Level {level}");
    }

    [Test]
    public void Rarity_RecognizesPrestigeAndExclusiveRewards()
    {
        Assert.AreEqual(MenuRules.CosmeticTier.Common, MenuRules.Rarity(0));
        Assert.AreEqual(MenuRules.CosmeticTier.Rare, MenuRules.Rarity(20));
        Assert.AreEqual(MenuRules.CosmeticTier.Legendary, MenuRules.Rarity(49));
        Assert.AreEqual(MenuRules.CosmeticTier.Prestige, MenuRules.Rarity(Hats.UnlockLevel(Hats.GoldenCap)));
        Assert.AreEqual(MenuRules.CosmeticTier.Exclusive, MenuRules.Rarity(Hats.Exclusive));
    }

    [Test]
    public void Cosmetic_LockedItemsAreNeverEquippedOrEquippable()
    {
        Assert.AreEqual(MenuRules.CardState.Locked, MenuRules.Cosmetic(false, true));
        Assert.AreEqual(MenuRules.CardState.Equipped, MenuRules.Cosmetic(true, true));
        Assert.AreEqual(MenuRules.CardState.Available, MenuRules.Cosmetic(true, false));
        Assert.IsFalse(MenuRules.CanEquip(false));
        Assert.IsTrue(MenuRules.CanEquip(true));
    }

    [Test]
    public void IsNew_OnlyForItemsUnlockedSinceLastSeen()
    {
        Assert.IsTrue(MenuRules.IsNew(5, 4, 6));
        Assert.IsFalse(MenuRules.IsNew(4, 4, 6));
        Assert.IsFalse(MenuRules.IsNew(7, 4, 6));
    }

    [TestCase(0, false, false, 1, true)]
    [TestCase(1, false, false, 1, false)]
    [TestCase(1, true, false, 1, true)]
    [TestCase(2, false, false, 1, true)]
    [TestCase(2, true, false, 1, false)]
    [TestCase(3, false, true, 20, false)]
    [TestCase(3, true, true, 20, true)]
    [TestCase(3, true, false, 20, false)]
    [TestCase(5, false, false, 20, true)]
    [TestCase(5, true, false, 1, false)]
    public void SharedCosmeticFilterMatchesOwnershipAndRarity(int filter, bool unlocked, bool isNew, int level, bool expected)
    {
        Assert.AreEqual(expected, MenuRules.CosmeticVisible(filter, unlocked, isNew, level));
    }

    [Test]
    public void ExclusiveFilterWorksForLockedAndOwnedSecrets()
    {
        Assert.IsTrue(MenuRules.CosmeticVisible(4,false,false,Hats.Exclusive));
        Assert.IsTrue(MenuRules.CosmeticVisible(4,true,true,Hats.Exclusive));
        Assert.IsFalse(MenuRules.CosmeticVisible(4,true,false,20));
    }

    [TestCase(0, -1, 4, 3)]
    [TestCase(3, 1, 4, 0)]
    [TestCase(1, 1, 4, 2)]
    public void StepTab_Wraps(int current, int delta, int count, int expected)
    {
        Assert.AreEqual(expected, MenuRules.StepTab(current, delta, count));
    }
}
