using NUnit.Framework;

// Core/DeploymentRules: the squad's arrival in a map (the braked descent from the sky and its timing)
public class DeploymentRulesTests
{
    [Test]
    public void DescentBrakesToASoftTouchdown()
    {
        Assert.AreEqual(DeploymentRules.MaxDescent, DeploymentRules.DescentSpeed(DeploymentRules.DropHeight));
        Assert.AreEqual(DeploymentRules.TouchdownSpeed, DeploymentRules.DescentSpeed(0f));
        Assert.AreEqual(DeploymentRules.TouchdownSpeed, DeploymentRules.DescentSpeed(-1f));
        float last = 0f;
        for (float height = 0f; height <= DeploymentRules.DropHeight; height += 0.5f)
        {
            float speed = DeploymentRules.DescentSpeed(height);
            Assert.GreaterOrEqual(speed, last);
            last = speed;
        }
    }

    [Test]
    public void DropLandsWithinTheArrivalAtTheTickRate()
    {
        // Stepped as Player.Move does, 40 times a second
        const float dt = 1f / 40f;
        float height = DeploymentRules.DropHeight, seconds = 0f;
        while (height > 0f && seconds < 10f)
        {
            height -= DeploymentRules.DescentSpeed(height) * dt;
            seconds += dt;
        }
        Assert.Less(seconds, DeploymentRules.ArrivalSeconds - 0.5f, "Landed before the view moves into the drone's eyes");
        Assert.AreEqual(DeploymentRules.DescentSeconds(DeploymentRules.DropHeight), seconds, 0.1f);
        Assert.AreEqual(0f, DeploymentRules.DescentSeconds(0f));
    }

    [Test]
    public void OnlyTheOpeningWaveDropsIn()
    {
        Assert.IsTrue(DeploymentRules.CanDropIn(DeploymentRules.Seconds));
        Assert.IsFalse(DeploymentRules.CanDropIn(DeploymentRules.Seconds - 1));
        Assert.IsFalse(DeploymentRules.CanDropIn(DeploymentRules.CountdownSeconds));
    }

    [Test]
    public void StarBlinkFlaresOpenAndCloses()
    {
        Assert.AreEqual(0f, DeploymentRules.BlinkFlare(0f));
        Assert.AreEqual(1f, DeploymentRules.BlinkFlare(DeploymentRules.BlinkPeak), 0.001f);
        Assert.AreEqual(0f, DeploymentRules.BlinkFlare(1f));
        // Open faster than it closes
        Assert.Greater(DeploymentRules.BlinkFlare(0.15f), DeploymentRules.BlinkFlare(0.85f));
        Assert.Greater(DeploymentRules.BlinkFlare(0.5f), DeploymentRules.BlinkFlare(0.9f));
    }
}
