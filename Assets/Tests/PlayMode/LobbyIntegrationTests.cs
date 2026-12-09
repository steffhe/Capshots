// Offline integration of the actual lobby's JSON transport and history code. No Photon
// credentials or live cloud room needed. Reflection follows NetworkSmokeTests' assembly boundary.
using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Assert = NUnit.Framework.Assert;
using UnityEngine;

public class LobbyIntegrationTests
{
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static readonly Type RoomType = Type.GetType("LobbyRoom, Assembly-CSharp", true);
    private static readonly Type RosterType = RoomType.GetNestedType("Roster", Any);
    private static readonly Type DeltaType = RoomType.GetNestedType("RosterDelta", Any);
    private GameObject owner;
    private Component room;

    [SetUp]
    public void CreateRoom()
    {
        owner = new GameObject("Offline lobby integration");
        owner.SetActive(false);
        room = owner.AddComponent(RoomType);
        // Avoid audio playback in this pure transport/history integration fixture.
        Set("nextCue", float.MaxValue);
    }

    [TearDown]
    public void Cleanup() { if (owner != null) UnityEngine.Object.DestroyImmediate(owner); }

    private void Set(string field, object value) => RoomType.GetField(field, Any).SetValue(room, value);
    private object Invoke(string method, params object[] args) => RoomType.GetMethod(method, Any).Invoke(room, args);
    private object Roster(string json) => JsonUtility.FromJson(json, RosterType);
    private object Delta(string json) => JsonUtility.FromJson(json, DeltaType);
    private static object Field(object value, string field) => value.GetType().GetField(field, Any).GetValue(value);

    [Test]
    public void ActualDeltaExpansionPreservesChatAndRejectsWrongConnection()
    {
        var baseline = Roster("{\"revision\":5,\"members\":[{\"actor\":7,\"connection\":19,\"registered\":true}],\"social\":[],\"chat\":[{\"id\":1,\"actor\":7,\"connection\":19,\"kind\":0,\"name\":\"A\",\"message\":\"hello\"}],\"removedHashes\":[]}");
        Set("baseline", baseline);
        Set("roster", baseline);
        var patch = Delta("{\"baselineRevision\":5,\"indexes\":[0],\"state\":{\"revision\":6,\"members\":[{\"actor\":7,\"connection\":19,\"registered\":true,\"ready\":true}]}}");
        object expanded = Invoke("ExpandDelta", patch);
        Assert.IsNotNull(expanded);
        Assert.AreEqual(1, ((Array)Field(expanded, "chat")).Length);
        Assert.IsTrue((bool)Field(((Array)Field(expanded, "members")).GetValue(0), "ready"));
        Assert.IsFalse((bool)Field(((Array)Field(baseline, "members")).GetValue(0), "ready"));
        Set("roster", expanded);
        Assert.IsNull(Invoke("ExpandDelta", Delta("{\"baselineRevision\":5,\"indexes\":[0],\"state\":{\"revision\":7,\"members\":[{\"actor\":7,\"connection\":20,\"registered\":true}]}}")));
        Assert.IsNull(Invoke("ExpandDelta", Delta("{\"baselineRevision\":4,\"indexes\":[],\"state\":{\"revision\":8,\"members\":[]}}")));
    }

    [Test]
    public void OverlappingSnapshotsKeepIndependentHistoryAndResetOnNewVisit()
    {
        for (int i = 1; i <= 60; i++)
        {
            int messageId = i * 2 - 1, activityId = i * 2;
            string json = "{\"revision\":" + i + ",\"members\":[],\"chat\":[{\"id\":" + messageId +
                ",\"actor\":7,\"connection\":19,\"kind\":0,\"name\":\"A\",\"message\":\"hello\"}],\"social\":[{\"id\":" + activityId +
                ",\"actor\":7,\"connection\":19,\"kind\":3,\"name\":\"A\",\"message\":\"READY\"}],\"removedHashes\":[]}";
            Set("roster", Roster(json));
            Invoke("ObserveSocial");
            Invoke("ObserveSocial"); // duplicate reconciliation heartbeat
        }
        Assert.AreEqual(48, ((IList)Invoke("History", true)).Count);
        Assert.AreEqual(24, ((IList)Invoke("History", false)).Count);
        Assert.AreEqual(59, RoomType.GetProperty("UnreadChat", Any).GetValue(room));
        Invoke("SetChatReading", true);
        Assert.AreEqual(0, RoomType.GetProperty("UnreadChat", Any).GetValue(room));
        Invoke("ResetSocialHistory");
        Assert.AreEqual(0, ((IList)Invoke("History", true)).Count);
        Assert.AreEqual(0, ((IList)Invoke("History", false)).Count);
    }
}
