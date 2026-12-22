using NUnit.Framework;

public class HudAttentionTests
{
    private const HudAttention.Focus Calm = HudAttention.Focus.Calm;
    private const HudAttention.Focus Pressure = HudAttention.Focus.Pressure;
    private const HudAttention.Focus Critical = HudAttention.Focus.Critical;

    [Test]
    public void Focus_FromThePlayersSituation()
    {
        Assert.AreEqual(Calm, HudAttention.FocusFor(false, 1f, 10f, false));
        Assert.AreEqual(Pressure, HudAttention.FocusFor(false, 1f, 0.5f, false), "just hurt");
        Assert.AreEqual(Pressure, HudAttention.FocusFor(false, 0.2f, 10f, false), "low health");
        Assert.AreEqual(Pressure, HudAttention.FocusFor(false, 1f, 10f, true), "Capshot stamp");
        Assert.AreEqual(Critical, HudAttention.FocusFor(true, 0.2f, 0f, false), "downed");
        Assert.AreEqual(Calm, HudAttention.FocusFor(false, 0f, 10f, false), "no health reading");
    }

    [Test]
    public void LowWaitsOutAFight_NormalOnlyWhileDowned_HighAlways()
    {
        Assert.IsTrue(HudAttention.CanShow(HudAttention.Priority.Low, Calm));
        Assert.IsFalse(HudAttention.CanShow(HudAttention.Priority.Low, Pressure));
        Assert.IsTrue(HudAttention.CanShow(HudAttention.Priority.Normal, Pressure));
        Assert.IsFalse(HudAttention.CanShow(HudAttention.Priority.Normal, Critical));
        Assert.IsTrue(HudAttention.CanShow(HudAttention.Priority.High, Critical));
        Assert.IsTrue(HudAttention.CanShow(HudAttention.Priority.Urgent, Critical));
    }

    [Test]
    public void Waiting_DropsWhenOutOfDate_ExceptKept()
    {
        Assert.IsFalse(HudAttention.Stale(HudAttention.Priority.Low, 5f, false));
        Assert.IsTrue(HudAttention.Stale(HudAttention.Priority.Low, 7f, false));
        Assert.IsTrue(HudAttention.Stale(HudAttention.Priority.Normal, 5f, false));
        Assert.IsFalse(HudAttention.Stale(HudAttention.Priority.Low, 60f, true));
        Assert.IsFalse(HudAttention.Stale(HudAttention.Priority.High, 60f, false));
    }

    [Test]
    public void Callouts_ReplaceSameOrLower_WaitBehindHigher()
    {
        Assert.IsTrue(HudAttention.Replaces(HudAttention.Priority.Normal, HudAttention.Priority.Normal));
        Assert.IsTrue(HudAttention.Replaces(HudAttention.Priority.High, HudAttention.Priority.Low));
        Assert.IsFalse(HudAttention.Replaces(HudAttention.Priority.Low, HudAttention.Priority.High));
    }

    [Test]
    public void KillCallout_FollowsTheCapshotStamp_ButNotForever()
    {
        Assert.IsTrue(HudAttention.WaitsForCapshot(true, 0.2f));
        Assert.IsFalse(HudAttention.WaitsForCapshot(false, 0.2f), "no stamp to wait for");
        Assert.IsFalse(HudAttention.WaitsForCapshot(true, HudAttention.CapshotLeadSeconds), "a Capshot chain holds the stamp up");
        Assert.Less(HudAttention.CapshotLeadSeconds, HudAttention.NormalWaitSeconds, "shows before it would be dropped");
    }

    [Test]
    public void PopupKinds_MapOntoTheScale()
    {
        Assert.AreEqual(HudAttention.Priority.Low, HudAttention.Of(PopupQueue.Kind.Xp));
        Assert.AreEqual(HudAttention.Priority.Low, HudAttention.Of(PopupQueue.Kind.Tip));
        Assert.AreEqual(HudAttention.Priority.Low, HudAttention.Of(PopupQueue.Kind.Minor));
        Assert.AreEqual(HudAttention.Priority.Normal, HudAttention.Of(PopupQueue.Kind.Info));
        Assert.AreEqual(HudAttention.Priority.Urgent, HudAttention.Of(PopupQueue.Kind.Urgent));
    }

    [Test]
    public void Minor_QueuesLikeInfo()
    {
        PopupQueue q = new PopupQueue();
        q.Push(new PopupQueue.Popup { text = "+100 XP", kind = PopupQueue.Kind.Xp });
        q.Push(new PopupQueue.Popup { text = "WEAPON ENERGY REFILLED", kind = PopupQueue.Kind.Minor });
        Assert.AreEqual(1, q.Waiting, "the XP waits behind it");
        Assert.AreEqual("WEAPON ENERGY REFILLED", q.Current.text);
        Assert.IsTrue(q.Next(out PopupQueue.Popup next));
        Assert.AreEqual("+100 XP", next.text);
    }
}
