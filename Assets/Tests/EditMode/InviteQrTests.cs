using NUnit.Framework;

public class InviteQrTests
{
    [Test]
    public void EncodesReferenceMatrix()
    {
        // Independent QR Model 2 version 5-L / byte mode / mask 0 reference.
        bool[,] matrix = InviteQr.Encode("https://steffhe.github.io/Capshots/?code=KXQT&region=eu");
        Assert.NotNull(matrix);
        Assert.AreEqual(37, matrix.GetLength(0));
        Assert.AreEqual(37, matrix.GetLength(1));
        uint hash = 2166136261u;
        for (int y = 0; y < 37; y++)
        for (int x = 0; x < 37; x++)
            hash = unchecked((hash ^ (matrix[y, x] ? 1u : 0u)) * 16777619u);
        Assert.AreEqual(0x0E92592Du, hash);
    }

    [Test]
    public void HandlesCapacityAndFallback()
    {
        Assert.NotNull(InviteQr.Encode(new string('a', InviteQr.MaxBytes)));
        Assert.IsNull(InviteQr.Encode(new string('a', InviteQr.MaxBytes + 1)));
        Assert.IsNull(InviteQr.Encode(null));
        Assert.IsNull(InviteQr.Encode("é"));
    }
}
