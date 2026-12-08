using NUnit.Framework;

public class FacesTests
{
    [Test]
    public void Classic_IsUnlockedFromTheStart()
    {
        Assert.AreEqual(0, Faces.UnlockLevel(Faces.Classic));
        Assert.IsTrue(Faces.IsUnlocked(Faces.Classic, 0));
    }

    [Test]
    public void Blushing_IsTheFirstUnlock()
    {
        Assert.AreEqual(1, Faces.UnlockLevel(Faces.Blushing));
        Assert.IsTrue(Faces.HasCheeks(Faces.Blushing));
        Assert.IsFalse(Faces.HasCheeks(Faces.Classic));
    }

    [Test]
    public void UnlockLevels_RiseThroughTheList()
    {
        int previousLevel = -1;
        for (int i = 0; i < Faces.Count; i++)
        {
            if (Faces.IsExclusive(i)) continue;
            Assert.Greater(Faces.UnlockLevel(i), previousLevel, Faces.Name(i));
            previousLevel = Faces.UnlockLevel(i);
        }
    }

    [TestCase(Faces.Hearts, 13, Faces.Classic)]
    [TestCase(Faces.Hearts, 14, Faces.Hearts)]
    [TestCase(-1, 100, Faces.Classic)]
    [TestCase(99, 100, Faces.Classic)]
    public void Wearable_IsTheClassicFaceUntilUnlocked(int face, int level, int expected)
    {
        Assert.AreEqual(expected, Faces.Wearable(face, level));
    }

    [Test]
    public void BotFaces_AreAllUnlockedByLevelNine()
    {
        for (int i = 0; i < Faces.BotFaceCount; i++) Assert.IsTrue(Faces.IsUnlocked(i, 9), Faces.Name(i));
    }

    [Test]
    public void InfectedFace_IsEarnedByAnOutbreakVictory_NotByLevel()
    {
        Assert.IsTrue(Faces.IsExclusive(Faces.Infected));
        Assert.IsFalse(Faces.IsUnlocked(Faces.Infected, 1000));
        Assert.AreEqual(Faces.Classic, Faces.Wearable(Faces.Infected, 1000));
        Assert.IsFalse(Faces.Earned(Faces.Infected, new OutbreakRecords()));
        Assert.IsTrue(Faces.Earned(Faces.Infected, new OutbreakRecords { victories = 1 }));
        Assert.AreEqual(Faces.Infected, Faces.Wearable(Faces.Infected, 0, true));
        Assert.IsFalse(Faces.AnyUnlockedBetween(Faces.UnlockLevel(Faces.Skull), int.MaxValue - 1));
    }
}
