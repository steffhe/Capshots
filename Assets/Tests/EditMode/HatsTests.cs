using NUnit.Framework;

public class HatsTests
{
    [Test]
    public void Cap_IsUnlockedFromTheStart()
    {
        Assert.AreEqual(0, Hats.UnlockLevel(Hats.Cap));
        Assert.IsTrue(Hats.IsUnlocked(Hats.Cap, 0));
    }

    [Test]
    public void UnlockLevels_RiseThroughTheList()
    {
        int previous = -1;
        foreach (int i in Hats.DisplayOrder())
        {
            if (Hats.IsExclusive(i)) Assert.AreEqual(Hats.Exclusive, Hats.UnlockLevel(i));
            else
            {
                Assert.Greater(Hats.UnlockLevel(i), previous, Hats.Name(i));
                Assert.LessOrEqual(Hats.UnlockLevel(i), Hats.UnlockLevel(Hats.GoldenCap));
                previous = Hats.UnlockLevel(i);
            }
        }
    }

    [TestCase(Hats.TopHat, 2, false)]
    [TestCase(Hats.TopHat, 3, true)]
    [TestCase(Hats.TopHat, 40, true)]
    [TestCase(-1, 100, false)]
    [TestCase(99, 100, false)]
    public void IsUnlocked_OnceTheLevelIsReached(int hat, int level, bool expected)
    {
        Assert.AreEqual(expected, Hats.IsUnlocked(hat, level));
    }

    [TestCase(Hats.Beanie, 9, Hats.Beanie)]
    [TestCase(Hats.Beanie, 8, Hats.Cap)]
    [TestCase(99, 50, Hats.Cap)]
    public void Wearable_FallsBackToTheCap(int hat, int level, int expected)
    {
        Assert.AreEqual(expected, Hats.Wearable(hat, level));
    }

    [Test]
    public void UnlockedBetween_ListsOnlyTheNewHats()
    {
        CollectionAssert.AreEqual(new[] { Hats.MilitaryBeret, Hats.PirateHat, Hats.CowboyHat, Hats.Sombrero, Hats.GraduationCap, Hats.Beanie }, Hats.UnlockedBetween(3, 9));
        CollectionAssert.IsEmpty(Hats.UnlockedBetween(48, 49));
        CollectionAssert.IsEmpty(Hats.UnlockedBetween(5, 5));
        Assert.IsTrue(Hats.AnyUnlockedBetween(3, 9));
        Assert.IsFalse(Hats.AnyUnlockedBetween(48, 49));
    }

    [Test]
    public void NextUnlock_IsTheFirstLockedHat()
    {
        Assert.AreEqual(Hats.BackwardsCap, Hats.NextUnlock(0));
        Assert.AreEqual(Hats.ChefHat, Hats.NextUnlock(12));
        Assert.AreEqual(-1, Hats.NextUnlock(Hats.UnlockLevel(Hats.GoldenCap)));
    }

    [Test]
    public void PatientZeroCrown_IsEarnedNotLevelled()
    {
        Assert.IsTrue(Hats.IsExclusive(Hats.PatientZeroCrown));
        Assert.IsFalse(Hats.IsExclusive(Hats.GoldenCap));
        Assert.IsFalse(Hats.IsUnlocked(Hats.PatientZeroCrown, 1000));
        Assert.IsTrue(Hats.IsUnlocked(Hats.PatientZeroCrown, 0, true));
        Assert.AreEqual(Hats.Cap, Hats.Wearable(Hats.PatientZeroCrown, 1000));
        Assert.AreEqual(Hats.PatientZeroCrown, Hats.Wearable(Hats.PatientZeroCrown, 0, true));
        // Earning it doesn't unlock level hats early
        Assert.IsFalse(Hats.IsUnlocked(Hats.GoldenCap, 0, true));
        CollectionAssert.DoesNotContain(Hats.UnlockedBetween(0, 1000), Hats.PatientZeroCrown);
    }

    [Test]
    public void Names_AreThereForEveryHat()
    {
        for (int i = 0; i < Hats.Count; i++) Assert.IsFalse(string.IsNullOrEmpty(Hats.Name(i)));
    }
}
