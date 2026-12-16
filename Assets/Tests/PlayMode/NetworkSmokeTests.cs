// Network smoke tests: real Fusion sessions in single-player mode (no Photon connection), so they run
// offline in the Editor and in CI's PlayMode job. They start bot and Outbreak matches, let the host
// simulate them, then rebuild the match the way a new host does after a host migration: every player's
// MigrationCarry is saved (Manager.SaveForHostMigration), the runner shuts down for HostMigration and a
// new session on the same map resumes from the carry. Gameplay types live in Assembly-CSharp, which a
// test assembly can't reference, so they are reached by reflection.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Fusion;
using NUnit.Framework;
using Assert = NUnit.Framework.Assert;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

public partial class NetworkSmokeTests
{
    private const float StartTimeout = 90f;
    private const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    private static readonly Type ManagerType = Type.GetType("Manager, Assembly-CSharp", true);
    private static readonly Type SessionType = Type.GetType("NetworkSession, Assembly-CSharp", true);
    private static readonly Type PlayerType = Type.GetType("Player, Assembly-CSharp", true);
    private static readonly Type InfectedType = Type.GetType("InfectedDrone, Assembly-CSharp", true);

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        NetworkRunner runner = Runner;
        if (runner != null)
        {
            // As for a host migration, so NetworkSession doesn't load the menu (whose lobby would try to
            // reach Photon); the carry it keeps is cleared below
            Task shutdown = runner.Shutdown(true, ShutdownReason.HostMigration);
            yield return Wait(() => shutdown.IsCompleted, 20f, "runner shutdown");
        }
        ManagerType.GetMethod("ClearHostMigration", Any).Invoke(null, null);
        yield return null;
    }

    [UnityTest]
    public IEnumerator BotMatch_StartsAndKeepsEveryoneSpawned()
    {
        yield return StartPractice(FreeForAll(3), "Test Site 07");
        yield return WaitForPlaying();
        // A few seconds of host simulation with bots fighting
        yield return new WaitForSeconds(5f);
        object manager = Manager;
        Assert.AreEqual(4, StatsEntries(manager).Count, "the player and three bots are in the match");
        Assert.GreaterOrEqual(AllPlayers().Count, 1, "bodies are spawned");
        Assert.AreEqual("Playing", Get(manager, "State").ToString());
    }

    [UnityTest]
    public IEnumerator CapHeist_OfficeBasesAreOnPlayableDeck()
    {
        var properties=FreeForAll(1);
        properties["mode"]=8;
        properties["killcount"]=3;
        properties["mapname"]="Office";
        yield return StartPractice(properties,"Office");
        yield return WaitForPlaying();
        yield return Wait(() => (bool)(NetworkBool)Get(Manager,"CapObjectivesReady"),20f,"Office cap objectives");
        var homes=(NetworkArray<Vector3>)Get(Manager,"ObjectiveHomes");
        Assert.Less(Mathf.Abs(homes[0].y-.4f),.8f,"base A stays on Office playable floor");
        Assert.Less(Mathf.Abs(homes[1].y-.4f),.8f,"base B stays on Office playable floor");
        Assert.Greater(Vector3.Distance(homes[0],homes[1]),6f);
        var path=new UnityEngine.AI.NavMeshPath();
        var nav=Type.GetType("BotNavigation, Assembly-CSharp",true);
        Assert.IsTrue((bool)nav.GetMethod("ConnectedOnMesh",Any).Invoke(null,new object[]{homes[0]-Vector3.up*.4f,homes[1]-Vector3.up*.4f,path}),"complete path between Office bases");
    }

    [UnityTest]
    public IEnumerator HostMigration_RebuildsScoresBotsAndClock()
    {
        Dictionary<string, object> properties = FreeForAll(2);
        yield return StartPractice(properties, "Test Site 07");
        yield return WaitForPlaying();
        yield return new WaitForSeconds(2f);

        object manager = Manager;
        // Give every bot a recognisable score before the host "leaves"
        var before = new Dictionary<string, short>();
        short kills = 3;
        foreach (KeyValuePair<PlayerRef, object> entry in StatsEntries(manager))
        {
            object stats = entry.Value;
            SetField(stats, "Kills", kills);
            SetStats(manager, entry.Key, stats);
            before[Field(stats, "Username").ToString()] = kills;
            kills++;
        }
        yield return null;
        int clock = (int)Get(manager, "MatchTime");

        yield return MigrateAndResume(properties, "Test Site 07");

        manager = Manager;
        Assert.AreEqual("Playing", Get(manager, "State").ToString(), "a match being played carries on");
        Assert.GreaterOrEqual((int)Get(manager, "MatchTime"), clock, "the clock carries on");
        List<KeyValuePair<PlayerRef, object>> after = StatsEntries(manager);
        Assert.AreEqual(before.Count, after.Count, "the player and the bots are back");
        foreach (KeyValuePair<PlayerRef, object> entry in after)
        {
            string name = Field(entry.Value, "Username").ToString();
            Assert.IsTrue(before.ContainsKey(name), $"{name} was in the match before");
            Assert.AreEqual(before[name], (short)Field(entry.Value, "Kills"), $"{name} keeps their kills");
        }
    }

    [UnityTest]
    public IEnumerator Outbreak_RunsAWave_AndMigrationKeepsTheRunAndProgression()
    {
        Dictionary<string, object> properties = Outbreak();
        yield return StartPractice(properties, "Test Site 07");
        yield return WaitForPlaying();
        object manager = Manager;
        Assert.AreEqual("Preparing", Get(manager, "OutbreakPhase").ToString());

        // Scrap and an upgrade, as if earned and picked
        PlayerRef local = Runner.LocalPlayer;
        object stats = StatsOf(manager, local);
        long upgrades = CoopRules.AddLevel(CoopRules.AddLevel(0, CoopUpgrade.ReinforcedShell), CoopUpgrade.FieldMedic);
        SetField(stats, "Scrap", 345);
        SetField(stats, "Upgrades", upgrades);
        SetStats(manager, local, stats);

        // Preparation runs out and the first wave spawns infected
        yield return Wait(() => Get(Manager, "OutbreakPhase").ToString() == "WaveActive", WaveRules.PreparationSeconds + 20f, "wave 1");
        yield return Wait(() => InfectedCount() > 0, 20f, "infected spawning");
        Assert.AreEqual(1, (int)Get(Manager, "OutbreakWave"));

        object player = FindPlayer(local);
        Assert.IsNotNull(player, "the survivor is spawned");
        Assert.AreEqual(CoopRules.MaxHealth((int)Field(player, "maxHealth"), upgrades), (int)Get(player, "MaxHealthNow"),
            "Reinforced Shell raises maximum health");

        yield return MigrateAndResume(properties, "Test Site 07");

        manager = Manager;
        Assert.AreEqual("Playing", Get(manager, "State").ToString());
        Assert.AreEqual(1, (int)Get(manager, "OutbreakWave"), "the wave carries on");
        Assert.AreEqual("WaveActive", Get(manager, "OutbreakPhase").ToString());
        object restored = StatsOf(manager, Runner.LocalPlayer);
        Assert.AreEqual(345, (int)Field(restored, "Scrap"), "scrap carries over");
        Assert.AreEqual(upgrades, (long)Field(restored, "Upgrades"), "upgrades carry over");
        // The enemies come back once the new host has rebuilt the map
        yield return Wait(() => InfectedCount() > 0, 20f, "infected restored");
    }

    // Accelerate combat boundaries on the offline host. Real map markers, director, migration
    // carry, hold failure, and bot targets are exercised.
    [UnityTest]
    public IEnumerator Containment_RecoveryAndMigration()
    {
        const string map = "Containment 09";
        var options = Outbreak();
        options["mapname"] = map;
        options["bots"] = 1;
        yield return StartPractice(options, map);
        yield return WaitForPlaying();
        yield return Wait(() => (bool)Get(Manager, "IsOperation") && AllPlayers().Count >= 2, 30f, "operation and squad");
        Assert.AreEqual("Preparing", Get(Manager, "OutbreakPhase").ToString());
        CallDirector("StartOperationEncounter");
        Assert.AreEqual(OperationEncounter.Touchdown, Get(Manager, "ActiveEncounter"));
        CallDirector("FinishOperationEncounter", true);
        SetDirector("CoolingTerminalsActivated", (byte)3);
        Assert.IsTrue((bool)CallDirector("RequestOperationEncounter", OperationEncounter.CoolantRun));
        CallDirector("StartOperationEncounter");
        object[] target = { Vector3.zero, 0f };
        Assert.IsTrue((bool)CallDirector("TryOperationBotObjective", target));
        Assert.AreEqual(((IList)Field(Manager, "coopCoolingTerminals"))[2], target[0]);
        CallDirector("TickCoolantRun");
        SetDirector("HoldStallTicks", 100000);
        CallDirector("TickCoolantRun");
        Assert.IsTrue((bool)Get(Manager, "OperationHoldFailed"));
        Assert.IsFalse((bool)Get(Manager, "CoolantRunOpen"));
        Assert.IsFalse((bool)CallDirector("TryOperationBotObjective", target));
        CallDirector("TickOperationWave");
        Assert.AreEqual(1, Get(Manager, "OutbreakWave"));
        Assert.IsTrue((bool)CallDirector("RequestOperationEncounter", OperationEncounter.CoolantRun));
        CallDirector("StartOperationEncounter");
        Assert.IsTrue((bool)Get(Manager, "CoolantRunOpen"));
        SetDirector("CoolingTerminalsActivated", (byte)7);
        CallDirector("TickOperationWave");
        Assert.AreEqual(2, Get(Manager, "OutbreakWave"));

        Assert.IsTrue((bool)CallDirector("RequestOperationEncounter", OperationEncounter.CrewLog));
        CallDirector("StartOperationEncounter");
        SetDirector("HoldTicks", 120);
        yield return MigrateAndResume(options, map);
        Assert.AreEqual(OperationEncounter.CrewLog, Get(Manager, "ActiveEncounter"));
        Assert.AreEqual(2, Get(Manager, "OutbreakWave"));
        Assert.GreaterOrEqual((int)Get(Manager, "HoldTicks"), 120);
        Assert.AreEqual(7, (byte)Get(Manager, "CoolingTerminalsActivated"));
    }

    [UnityTest]
    public IEnumerator Containment_AllDirectorTransitionsRequireBossAndShuttle()
    {
        const string map = "Containment 09";
        var options = Outbreak();
        options["mapname"] = map;
        yield return StartPractice(options, map);
        yield return WaitForPlaying();
        yield return Wait(() => (bool)Get(Manager, "IsOperation") && FindPlayer(Runner.LocalPlayer) != null,
            30f, "Containment objectives and survivor");
        for (int i = 1; i <= 13; i++)
        {
            var encounter = (OperationEncounter)i;
            if (OperationRules.NextAuto((int)Get(Manager, "OperationProgress")) == OperationEncounter.None)
                Assert.IsTrue((bool)CallDirector("RequestOperationEncounter", encounter), encounter.ToString());
            CallDirector("StartOperationEncounter");
            Assert.AreEqual(encounter, Get(Manager, "ActiveEncounter"));
            if (encounter != OperationEncounter.Touchdown && encounter != OperationEncounter.Warden && encounter != OperationEncounter.Overseer)
            {
                object[] location = { encounter, Vector3.zero };
                Assert.IsTrue((bool)CallDirector("OperationObjective", location), encounter.ToString());
                if (encounter == OperationEncounter.Extraction)
                {
                    Transform survivor = ((Component)FindPlayer(Runner.LocalPlayer)).transform;
                    Assert.IsTrue((bool)(NetworkBool)Get(Manager, "ExtractionStarted"));
                    Assert.IsFalse((bool)(NetworkBool)Get(Manager, "ExtractionBoarding"));
                    Assert.AreEqual(Get(Manager, "ExtractionRelay"), location[1]);
                    survivor.position = (Vector3)location[1];
                    float relaySeconds = QuestRules.ExtractionSeconds - QuestRules.OperationBoardSeconds;
                    SetDirector("ExtractionTicks", Mathf.CeilToInt(relaySeconds / Runner.DeltaTime) - 1);
                    CallDirector("TickExtraction");
                    Assert.AreEqual("WaveActive", Get(Manager, "OutbreakPhase").ToString());
                    Assert.AreEqual(12, Get(Manager, "OutbreakWave"));
                    Assert.IsTrue((bool)(NetworkBool)Get(Manager, "ExtractionBoarding"));
                    Assert.AreEqual(0, Get(Manager, "ExtractionTicks"));

                    Assert.IsTrue((bool)CallDirector("OperationObjective", location));
                    Assert.AreEqual(Get(Manager, "ExtractionExit"), location[1]);
                    Vector3 shuttle = (Vector3)location[1];
                    int boardingTicks = Mathf.CeilToInt(QuestRules.OperationBoardSeconds / Runner.DeltaTime);
                    survivor.position = shuttle + Vector3.right * (QuestRules.ExtractionRadius + 1f);
                    SetDirector("ExtractionTicks", boardingTicks - 1);
                    CallDirector("TickExtraction");
                    Assert.AreEqual(0, Get(Manager, "ExtractionTicks"));
                    Assert.AreEqual("WaveActive", Get(Manager, "OutbreakPhase").ToString());

                    survivor.position = shuttle;
                    SetDirector("ExtractionTicks", boardingTicks - 1);
                    CallDirector("TickExtraction");
                    Assert.AreEqual("Victory", Get(Manager, "OutbreakPhase").ToString());
                    Assert.AreEqual(13, Get(Manager, "OutbreakWave"));
                    yield break;
                }
            }
            if (encounter == OperationEncounter.PatientZero)
            {
                SetDirector("InfectedToSpawn", 0);
                CallDirector("TickOperationWave");
                Assert.AreEqual(11, Get(Manager, "OutbreakWave"), "empty wave without boss defeat");
                Assert.IsTrue((bool)CallDirector("RequestOperationEncounter", encounter));
                CallDirector("StartOperationEncounter");
                CallDirector("QuestBossDefeated");
                CallDirector("TickOperationWave");
            }
            else CallDirector("FinishOperationEncounter", true);
            Assert.AreEqual(i, Get(Manager, "OutbreakWave"), encounter.ToString());
        }
        Assert.Fail("Extraction was never reached");
    }

    private static object CallDirector(string name, params object[] args) =>
        ManagerType.GetMethod(name, Any).Invoke(Manager, args);

    private static void SetDirector(string name, object value) =>
        ManagerType.GetProperty(name, Any).SetValue(Manager, value);

    #region Sessions

    private static Dictionary<string, object> FreeForAll(int bots) => new Dictionary<string, object>
    {
        ["mode"] = 0,
        ["coop"] = 0,
        ["map"] = 0,
        ["mapname"] = "Test Site 07",
        ["title"] = "SMOKE TEST",
        ["bots"] = bots,
        ["botskill"] = 1,
        ["killcount"] = 50,
        ["matchlength"] = 0,
        ["lobby"] = 0,
    };

    private static Dictionary<string, object> Outbreak() => new Dictionary<string, object>
    {
        ["mode"] = 6,
        ["coop"] = 1,
        ["map"] = 0,
        ["mapname"] = "Test Site 07",
        ["title"] = "OUTBREAK SMOKE TEST",
        ["bots"] = 0,
        ["killcount"] = 0,
        ["matchlength"] = 0,
        ["coopdifficulty"] = 0,
        ["coopendless"] = 0,
        ["lobby"] = 0,
    };

    private static NetworkRunner Runner => (NetworkRunner)SessionType.GetProperty("Runner", Any).GetValue(null);

    private static object Manager => ManagerType.GetProperty("Instance", Any).GetValue(null);

    private static IEnumerator StartPractice(Dictionary<string, object> properties, string map)
    {
        int scene = SceneUtility.GetBuildIndexByScenePath($"Assets/Scenes/{map}.unity");
        Assert.GreaterOrEqual(scene, 0, $"{map} is in Build Settings");
        MethodInfo practice = SessionType.GetMethod("Practice", Any);
        var start = (Task<StartGameResult>)practice.Invoke(null, new[] { SessionProperties(practice.GetParameters()[0].ParameterType, properties), (object)scene });
        yield return Wait(() => start.IsCompleted, StartTimeout, "the practice session to start");
        Assert.IsTrue(start.Result.Ok, $"session started: {start.Result.ShutdownReason}");
        yield return Wait(() => IsSpawned(Manager), StartTimeout, "the match manager to spawn");
    }

    // Fusion's SessionProperty lives in Fusion.Realtime, which this assembly doesn't reference (it would
    // drag in Photon.Realtime): the room properties are built through its implicit conversions instead
    private static object SessionProperties(Type dictionaryType, Dictionary<string, object> properties)
    {
        Type propertyType = dictionaryType.GetGenericArguments()[1];
        var dictionary = (System.Collections.IDictionary)Activator.CreateInstance(dictionaryType);
        foreach (KeyValuePair<string, object> entry in properties)
        {
            MethodInfo convert = propertyType.GetMethod("op_Implicit", BindingFlags.Public | BindingFlags.Static, null, new[] { entry.Value.GetType() }, null);
            Assert.IsNotNull(convert, $"SessionProperty converts from {entry.Value.GetType().Name}");
            dictionary[entry.Key] = convert.Invoke(null, new[] { entry.Value });
        }
        return dictionary;
    }

    private static IEnumerator WaitForPlaying()
    {
        yield return Wait(() => IsSpawned(Manager) && Get(Manager, "State").ToString() == "Playing", StartTimeout, "the match to start");
    }

    // What a new host goes through: everyone saved the match, the old session ended for a host
    // migration (which keeps the carry), and a new session on the same map resumes from it
    private static IEnumerator MigrateAndResume(Dictionary<string, object> properties, string map)
    {
        ManagerType.GetMethod("SaveForHostMigration", Any).Invoke(Manager, null);
        Task shutdown = Runner.Shutdown(true, ShutdownReason.HostMigration);
        yield return Wait(() => shutdown.IsCompleted, 20f, "the old session to shut down");
        yield return Wait(() => Runner == null, 10f, "the old runner to go");
        yield return StartPractice(properties, map);
        yield return WaitForPlaying();
        // The local player registers with the new host and gets their stats back
        yield return new WaitForSeconds(1f);
    }

    #endregion

    #region Reflection helpers

    private static IEnumerator Wait(Func<bool> condition, float timeout, string what)
    {
        float until = Time.realtimeSinceStartup + timeout;
        while (!condition())
        {
            if (Time.realtimeSinceStartup > until) Assert.Fail($"Timed out waiting for {what}");
            yield return null;
        }
    }

    private static bool IsSpawned(object behaviour)
    {
        if (behaviour == null || (behaviour is UnityEngine.Object unity && unity == null)) return false;
        NetworkObject networkObject = ((Component)behaviour).GetComponent<NetworkObject>();
        return networkObject != null && networkObject.IsValid;
    }

    private static object Get(object target, string name)
    {
        PropertyInfo property = target.GetType().GetProperty(name, Any);
        Assert.IsNotNull(property, $"{target.GetType().Name}.{name} exists");
        return property.GetValue(target);
    }

    private static object Field(object target, string name)
    {
        FieldInfo field = target.GetType().GetField(name, Any);
        Assert.IsNotNull(field, $"{target.GetType().Name}.{name} exists");
        return field.GetValue(target);
    }

    // Works on a boxed PlayerStats: the box is changed and then written back with SetStats
    private static void SetField(object boxed, string name, object value)
    {
        FieldInfo field = boxed.GetType().GetField(name, Any);
        Assert.IsNotNull(field, $"{boxed.GetType().Name}.{name} exists");
        field.SetValue(boxed, value);
    }

    // Manager.Stats is a NetworkDictionary<PlayerRef, PlayerStats>: a view of the networked memory,
    // so a boxed copy still reads and writes the real thing
    private static object StatsDictionary(object manager) => Get(manager, "Stats");

    private static List<KeyValuePair<PlayerRef, object>> StatsEntries(object manager)
    {
        var entries = new List<KeyValuePair<PlayerRef, object>>();
        foreach (object entry in (IEnumerable)StatsDictionary(manager))
        {
            Type type = entry.GetType();
            entries.Add(new KeyValuePair<PlayerRef, object>((PlayerRef)type.GetProperty("Key").GetValue(entry), type.GetProperty("Value").GetValue(entry)));
        }
        return entries;
    }

    private static object StatsOf(object manager, PlayerRef player)
    {
        foreach (KeyValuePair<PlayerRef, object> entry in StatsEntries(manager))
        {
            if (entry.Key == player) return entry.Value;
        }
        Assert.Fail($"{player} has no stats");
        return null;
    }

    private static void SetStats(object manager, PlayerRef player, object stats)
    {
        object dictionary = StatsDictionary(manager);
        MethodInfo set = dictionary.GetType().GetMethod("Set");
        Assert.IsNotNull(set, "NetworkDictionary.Set exists");
        set.Invoke(dictionary, new[] { (object)player, stats });
    }

    private static IList AllPlayers() => (IList)PlayerType.GetField("All", Any).GetValue(null);

    private static int InfectedCount() => ((IList)InfectedType.GetField("All", Any).GetValue(null)).Count;

    private static object FindPlayer(PlayerRef player) => PlayerType.GetMethod("FindPlayer", Any).Invoke(null, new object[] { player });

    #endregion
}
