// Offline Fusion matches with real scene generation, collision and bot navigation.
using System;
using System.Collections;
using Fusion;
using NUnit.Framework;
using Assert = NUnit.Framework.Assert;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

// Exercise the same codec used at boot and cloud reload without writing real preferences.
public class BindingPersistenceTests
{
    private static InputActionMap FreshMap(bool browser = false)
    {
        var map = new InputActionMap("Gameplay");
        InputAction grenade = map.AddAction("Grenade", InputActionType.Button);
        grenade.AddBinding("<Keyboard>/g", groups: "KeyboardMouse");
        grenade.AddBinding("<Gamepad>/buttonNorth", groups: "Gamepad");
        InputAction ping = map.AddAction("Ping", InputActionType.Button);
        ping.AddBinding("<Keyboard>/q", groups: "KeyboardMouse");
        ping.AddBinding("<Mouse>/middleButton", groups: "KeyboardMouse");
        map.AddAction("Move").AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w", "KeyboardMouse")
            .With("Down", "<Keyboard>/s", "KeyboardMouse");
        InputAction crouch = map.AddAction("Crouch", InputActionType.Button);
        crouch.AddBinding(browser ? "<Keyboard>/c" : "<Keyboard>/leftCtrl", groups: "KeyboardMouse");
        crouch.AddBinding("<Gamepad>/buttonEast", groups: "Gamepad");
        crouch.AddBinding(browser ? "" : "<Keyboard>/c", groups: "KeyboardMouse");
        InputAction sprint = map.AddAction("Sprint", InputActionType.Button);
        sprint.AddBinding("<Keyboard>/leftShift", groups: "KeyboardMouse");
        sprint.AddBinding("<Keyboard>/rightShift", groups: "KeyboardMouse");
        return map;
    }

    private static object Codec(string method, params object[] args) =>
        Type.GetType("GameInput, Assembly-CSharp", true)
            .GetMethod(method, System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
            .Invoke(null, args);

    [Test]
    public void FreshMapRestoresDeviceSlotsMovementAndDisabledPing()
    {
        using var first = FreshMap();
        first["Grenade"].ApplyBindingOverride(0, "<Mouse>/middleButton");
        first["Grenade"].ApplyBindingOverride(1, "<Gamepad>/buttonWest");
        first["Ping"].ApplyBindingOverride(1, "");
        first["Move"].ApplyBindingOverride(2, "<Keyboard>/x");
        using var next = FreshMap();
        Codec("RestoreBindings", next, Codec("SerializeBindings", first));
        Assert.AreEqual("<Mouse>/middleButton", next["Grenade"].bindings[0].effectivePath);
        Assert.AreEqual("<Gamepad>/buttonWest", next["Grenade"].bindings[1].effectivePath);
        Assert.AreEqual("<Keyboard>/q", next["Ping"].bindings[0].effectivePath);
        Assert.AreEqual("", next["Ping"].bindings[1].overridePath);
        Assert.AreEqual("<Keyboard>/w", next["Move"].bindings[1].effectivePath);
        Assert.AreEqual("<Keyboard>/x", next["Move"].bindings[2].effectivePath);
    }

    [Test]
    public void LegacyJsonRecoversGrenadeWithoutGuessingMovementDirection()
    {
        using var first = FreshMap();
        first["Grenade"].ApplyBindingOverride(0, "<Mouse>/middleButton");
        first["Move"].ApplyBindingOverride(1, "<Keyboard>/x");
        using var next = FreshMap();
        Codec("RestoreBindings", next, first.SaveBindingOverridesAsJson());
        Assert.AreEqual("<Mouse>/middleButton", next["Grenade"].bindings[0].effectivePath);
        Assert.AreEqual("<Keyboard>/w", next["Move"].bindings[1].effectivePath);
        Assert.AreEqual("<Mouse>/middleButton", next["Ping"].bindings[1].effectivePath);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void CrouchConflictFollowsCInBothLayouts(bool fromBrowser)
    {
        using var source = FreshMap(fromBrowser);
        int c = fromBrowser ? 0 : 2;
        Codec("ApplyChoice", source["Grenade"], 0, "<Keyboard>/c",
            new[] { (source["Crouch"], c) }, "");
        using var destination = FreshMap(!fromBrowser);
        Codec("RestoreBindings", destination, Codec("SerializeBindings", source));
        Assert.AreEqual("<Keyboard>/c", destination["Grenade"].bindings[0].effectivePath);
        Assert.AreEqual("", destination["Crouch"].bindings[2 - c].overridePath);
        Assert.AreEqual(fromBrowser ? "<Keyboard>/leftCtrl" : "", destination["Crouch"].bindings[c].effectivePath);
        Assert.AreEqual("<Gamepad>/buttonEast", destination["Crouch"].bindings[1].effectivePath);
    }

    [TestCase(null, "<Keyboard>/leftShift")]
    [TestCase("", "")]
    [TestCase("<Keyboard>/g", "<Keyboard>/g")]
    public void ConflictOnlyChangesSelectedSlotAndResetRestoresDefaults(string displaced, string expected)
    {
        using var map = FreshMap();
        var conflicts = new[] { (map["Sprint"], 0) };
        Assert.AreEqual(false, Codec("ApplyChoice", map["Grenade"], 0, null, conflicts, displaced));
        Assert.AreEqual("<Keyboard>/g", map["Grenade"].bindings[0].effectivePath);
        Assert.AreEqual("<Keyboard>/leftShift", map["Sprint"].bindings[0].effectivePath);
        Codec("ApplyChoice", map["Grenade"], 0, "<Keyboard>/leftShift", conflicts, displaced);
        using var next = FreshMap();
        Codec("RestoreBindings", next, Codec("SerializeBindings", map));
        Assert.AreEqual(expected, next["Sprint"].bindings[0].effectivePath);
        Assert.AreEqual("<Keyboard>/rightShift", next["Sprint"].bindings[1].effectivePath);
        Assert.AreEqual("<Keyboard>/leftShift", next["Grenade"].bindings[0].effectivePath);
        next.RemoveAllBindingOverrides();
        Assert.AreEqual("<Keyboard>/leftShift", next["Sprint"].bindings[0].effectivePath);
        Assert.AreEqual("<Keyboard>/g", next["Grenade"].bindings[0].effectivePath);
    }
}

public partial class NetworkSmokeTests
{
    // Reaching results normally writes the current user's profile. Keep offline tests ephemeral.
#if UNITY_EDITOR
    private static readonly System.Reflection.PropertyInfo Suppression =
        Type.GetType("Data, Assembly-CSharp", true).GetProperty("SuppressTestProfileWrites", Any);
    private static readonly System.Reflection.FieldInfo Profile =
        Type.GetType("Launcher, Assembly-CSharp", true).GetField("myProfile", Any);
    private object originalProfile;

    [SetUp]
    public void UseTemporaryProfile()
    {
        originalProfile = Profile.GetValue(null);
        Profile.SetValue(null, Activator.CreateInstance(Profile.FieldType));
        Suppression.SetValue(null, true);
    }

    [TearDown]
    public void RestoreProfile()
    {
        Profile.SetValue(null, originalProfile);
        Suppression.SetValue(null, false);
    }
#endif

    private static readonly Type Navigation = Type.GetType("BotNavigation, Assembly-CSharp", true);
    private static readonly string[] Arenas = { "Map 2", "Downtown", "Prototype", "Office", "Test Site 07" };
    private static readonly int[] CompetitiveModes = { 0, 1, 2, 3, 4, 5, 7, 8 };

    [Test]
    public void GamepadStickClickTakesOverFromTouch()
    {
        Type controls = Type.GetType("TouchControls, Assembly-CSharp", true);
        Gamepad pad = InputSystem.AddDevice<Gamepad>();
        try
        {
            // Apply the simulated state synchronously. Pumping the global event queue
            // inside a headless test can defer delivery until a later player-loop update.
            InputSystem.EnableDevice(pad);
            pad.MakeCurrent();
            Assert.IsFalse(pad.leftStickButton.isPressed, "Virtual stick starts released");
            Assert.IsFalse((bool)controls.GetMethod("GamepadInUse", Any).Invoke(null, null), "Idle pad");
            InputState.Change(pad, new GamepadState().WithButton(GamepadButton.LeftStick), InputUpdateType.Dynamic);
            Assert.AreSame(pad, Gamepad.current);
            Assert.IsTrue(pad.leftStickButton.isPressed, "Virtual left stick pressed");
            Assert.IsTrue((bool)controls.GetMethod("GamepadInUse", Any).Invoke(null, null), "Sprint click");
            InputState.Change(pad, new GamepadState { rightStick = Vector2.right }, InputUpdateType.Dynamic);
            Type input = Type.GetType("GameInput, Assembly-CSharp", true);
            var look = (InputAction)input.GetField("LookStick", Any).GetValue(null);
            Assert.Greater(look.ReadValue<Vector2>().x, .9f, "Right stick drives look");
        }
        finally
        {
            InputSystem.RemoveDevice(pad);
        }
    }

    [Test]
    public void DroppedTouchReleasesMovementAndModeSwitchClearsAim()
    {
        Type type = Type.GetType("TouchControls, Assembly-CSharp", true);
        var root = new GameObject("Touch test", typeof(RectTransform), typeof(Canvas));
        try
        {
            Component controls = root.AddComponent(type);
            type.GetMethod("Build", Any).Invoke(controls, null);
            object aim = Field(controls, "aimButton");
            type.GetMethod("Press", Any).Invoke(controls, new[] { aim });
            Assert.IsTrue((bool)Field(aim, "held"));

            // Model a lost stick finger while another ignored ID remains on screen.
            Type fingerType = type.GetNestedType("Finger", System.Reflection.BindingFlags.NonPublic);
            object finger = Activator.CreateInstance(fingerType, true);
            SetField(finger, "owner", Enum.Parse(Field(finger, "owner").GetType(), "Stick"));
            ((IDictionary)Field(controls, "fingers")).Add(42, finger);
            ((System.Collections.Generic.HashSet<int>)Field(controls, "seen")).Add(43);
            SetField(controls, "stickFinger", 42);
            SetField(controls, "layoutSize", 1f);
            type.GetMethod("MoveStick", Any).Invoke(controls, new object[] { Vector2.up * 200f, 1f });
            Assert.IsTrue((bool)Field(controls, "sprinting"));
            type.GetMethod("ReleaseMissingFingers", Any).Invoke(controls, null);
            Assert.AreEqual(Vector2.zero, type.GetProperty("MoveValue", Any).GetValue(null));
            Assert.IsFalse((bool)Field(controls, "sprinting"));
            Assert.IsTrue((bool)Field(aim, "held"));
            type.GetMethod("ReleaseAll", Any).Invoke(controls, null);
            Assert.IsFalse((bool)Field(aim, "held"));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    private static IEnumerator WaitForNavigation()
    {
        yield return Wait(() => (bool)Navigation.GetProperty("Ready", Any).GetValue(null), 45f, "bot navigation");
        Physics.SyncTransforms();
    }

    private static Vector3 Walkable(Vector3 floor, string label, float reach = 1.5f)
    {
        object[] args = { floor, reach, 0.65f, Vector3.zero };
        Assert.IsTrue((bool)Navigation.GetMethod("SnapOnDeck", Any).Invoke(null, args),
            $"{label} has no walkable surface on its deck at {floor}");
        return (Vector3)args[3];
    }

    private static void Route(Vector3 start, Vector3 end, string label)
    {
        var args = new object[] { start, end, new NavMeshPath() };
        Assert.IsTrue((bool)Navigation.GetMethod("ConnectedOnMesh", Any).Invoke(null, args),
            $"{label} has no complete bot path from {start} to {end}");
    }

    // Sample potential bypasses separately from mandatory walking routes. Dash shortcuts
    // can be intentional, so log reproducible endpoints instead of banning all of them.
    private static void ProbeShortcuts(Vector3 floor, string label)
    {
        var prefab = Resources.Load<GameObject>("Player");
        var pilot = prefab.GetComponent(PlayerType);
        var body = prefab.GetComponent<CharacterController>();
        var tuning = new MovementRules.Tuning
        {
            airAccel = (float)Field(pilot, "airAcceleration"),
            airDrag = (float)Field(pilot, "airDrag"),
            airSoftCap = (float)Get(pilot, "SprintSpeed")
        };
        float walk = (float)Get(pilot, "WalkSpeed");
        float jump = (float)Field(pilot, "jumpForce") * MovementRules.LegacyStep;
        float dash = walk * (float)Field(pilot, "slideModifier");
        int mask = (int)PlayerType.GetField("WorldMask", Any).GetValue(null);
        Vector3 low = Vector3.up * body.radius, high = Vector3.up * (body.height - body.radius);
        float radius = body.radius - .01f;
        var arc = new Vector2[MovementRules.SimulationHz * 3];
        var path = new NavMeshPath();
        var snap = Navigation.GetMethod("SnapOnDeck", Any);
        var route = Navigation.GetMethod("ConnectedOnMesh", Any);
        Vector3 start = Walkable(floor, label, 2f);
        foreach (int dashTick in new[] { -1, 1 })
        {
            int last = MovementRules.SampleJump(arc, tuning, walk, tuning.airSoftCap, jump,
                Physics.gravity.y, dash, dashTick, -8f);
            Assert.Greater(last, 0, label + " invalid jump profile");
            for (int i = 0; i < 8; i++)
            {
                Vector3 direction = Quaternion.Euler(0f, 45f * i, 0f) * Vector3.forward;
                Vector3 previous = floor;
                for (int j = 1; j <= last; j++)
                {
                    Vector3 next = floor + direction * arc[j].x + Vector3.up * arc[j].y;
                    Vector3 step = next - previous;
                    if (!Physics.CapsuleCast(previous + low, previous + high, radius, step.normalized,
                        out RaycastHit hit, step.magnitude, mask, QueryTriggerInteraction.Ignore))
                    {
                        previous = next;
                        continue;
                    }
                    if (step.y >= 0f || hit.normal.y < .85f) break;
                    Vector3 landing = previous + step.normalized * hit.distance + Vector3.up * .02f;
                    if (Physics.CheckCapsule(landing + low, landing + high, radius, mask, QueryTriggerInteraction.Ignore)) break;
                    object[] args = { landing, .85f, CapObjectiveRules.DeckTolerance, Vector3.zero };
                    bool connected = (bool)snap.Invoke(null, args) &&
                        (bool)route.Invoke(null, new object[] { start, args[3], path });
                    float length = 0f;
                    if (connected)
                    {
                        Vector3[] corners = path.corners;
                        for (int k = 1; k < corners.Length; k++) length += Vector3.Distance(corners[k - 1], corners[k]);
                    }
                    if (!connected || length > 2f * Vector3.Distance(floor, landing))
                        Debug.Log($"{label} shortcut candidate {floor} to {landing}, dash tick {dashTick}, walkable {connected}, path {length:0.0} m");
                    break;
                }
            }
        }
    }

    private static Vector3 CheckSpawn(Transform spawn, string label)
    {
        Assert.IsTrue(spawn != null, label + " missing spawn");
        int mask = (int)ManagerType.GetProperty("PointFloorMask", Any).GetValue(null);
        Vector3 centre = spawn.position;
        Assert.IsTrue(Physics.Raycast(centre + Vector3.up * 0.2f, Vector3.down, out var hit, 3f,
            mask, QueryTriggerInteraction.Ignore), $"{label} missing floor under {centre}");
        Assert.Greater(hit.point.y, (float)Field(Manager, "killHeight") + 2f, label);
        Assert.Greater(hit.normal.y, 0.7f, label);
        Collider[] blockers = Physics.OverlapCapsule(hit.point + Vector3.up * 0.55f, hit.point + Vector3.up * 1.45f,
            0.4f, mask, QueryTriggerInteraction.Ignore);
        if (blockers.Length != 0)
        {
            string details = string.Join(", ", Array.ConvertAll(blockers, c =>
                $"{c.transform.root.name}/{c.name} ({c.GetType().Name}, layer {c.gameObject.layer}, {c.bounds})"));
            Assert.Fail($"{label} blocked spawn at {centre}, floor {hit.collider.name} at {hit.point}, blockers {details}");
        }
        return hit.point;
    }

    private static Transform[] SceneSpawns(string map)
    {
        Assert.IsTrue((GameObject)Field(Manager, "mapcam") != null, map + " missing map camera");
        Transform[] spawns = (Transform[])Field(Manager, "spawnPoints");
        Assert.IsNotNull(spawns, map);
        Assert.GreaterOrEqual(spawns.Length, 2, map);
        if (map == "Map 2")
        {
            // Manager.Orbit.cs adds team-side points to the scene's seven
            Assert.GreaterOrEqual(spawns.Length, 16, "Orbit placed too few extra spawn points");
            Type sideType = Type.GetType("SpawnSide, Assembly-CSharp", true);
            for (int team = 0; team < 2; team++)
            {
                int count = 0;
                foreach (Transform spawn in spawns)
                {
                    Component side = spawn.GetComponent(sideType);
                    if (side != null && (int)Field(side, "team") == team) count++;
                }
                Assert.GreaterOrEqual(count, 6, "Orbit team " + team + " spawns");
            }
        }
        return spawns;
    }

    [UnityTest]
    public IEnumerator ArenaSpawnsBasesAndPickupPaths([ValueSource(nameof(Arenas))] string map)
    {
        var options = FreeForAll(1);
        options["mode"] = 8;
        options["mapname"] = map;
        yield return StartPractice(options, map);
        yield return WaitForPlaying();
        yield return WaitForNavigation();
        yield return Wait(() => (bool)(NetworkBool)Get(Manager, "CapObjectivesReady"), 25f, map + " bases");
        Assert.IsFalse((bool)Field(Manager, "objectiveFallback"), map + " used emergency bases");
        var homes = (NetworkArray<Vector3>)Get(Manager, "ObjectiveHomes");
        Vector3 start = Walkable(homes[0] - Vector3.up * 0.4f, map);
        Assert.GreaterOrEqual(Vector3.Distance(homes[0], homes[1]), 6f, map);
        Route(start, Walkable(homes[1] - Vector3.up * 0.4f, map), map);
        if (map == "Map 2") CheckTransferRoutes(start);
        int index = 0;
        foreach (Transform spawn in SceneSpawns(map))
        {
            string label = $"{map} spawn {index++}";
            // Every arena keeps its bases off the spawns (Manager.SpawnObjectivePenalty avoids 5 m)
            for (int home = 0; home < 2; home++)
                Assert.GreaterOrEqual(Vector3.Distance(spawn.position, homes[home]), 5.5f, label + " is on base " + home);
            Vector3 floor = CheckSpawn(spawn, label);
            Vector3 spawnFloor = Walkable(floor, label);
            Route(start, spawnFloor, label);
            Route(spawnFloor, start, label + " exit");
            ProbeShortcuts(floor, label);
            foreach (Vector3 direction in new[] { Vector3.forward, Vector3.back, Vector3.left, Vector3.right })
            {
                // DropCap's origin is the dead drone's centre, a metre above its spawn floor
                var args = new object[] { floor + Vector3.up * 0.4f, direction, floor + Vector3.up };
                var cap = (Vector3)ManagerType.GetMethod("CapLanding", Any).Invoke(null, args);
                Route(start, Walkable(cap - Vector3.up * 0.4f, label + " pickup"), label);
            }
        }
    }

    // Exercise Orbit's optional shortcuts alongside the mandatory ground paths.
    private static void CheckTransferRoutes(Vector3 start)
    {
        var group = GameObject.Find("Map/Maintenance");
        Assert.IsNotNull(group, "Orbit maintenance routes missing");
        var prefab = Resources.Load<GameObject>("Player");
        var pilot = prefab.GetComponent(PlayerType);
        var body = prefab.GetComponent<CharacterController>();
        var forms = (Gun[])Field(prefab.GetComponent(Type.GetType("Weapon, Assembly-CSharp", true)), "loadout");
        Assert.IsNotEmpty(forms);
        int mask = (int)PlayerType.GetField("WorldMask", Any).GetValue(null);
        var arc = new Vector2[MovementRules.SimulationHz * 2];
        Vector3 low = Vector3.up * body.radius, high = Vector3.up * (body.height - body.radius);
        int decks = 0;
        foreach (BoxCollider deck in group.GetComponentsInChildren<BoxCollider>())
        {
            if (deck.name != "Transfer deck") continue;
            decks++;
            Bounds b = deck.bounds;
            Vector3 centre = new Vector3(b.center.x, b.max.y, b.center.z);
            Vector3 top = Walkable(centre, "Orbit deck");
            Route(start, top, "Orbit stair up");
            Route(top, start, "Orbit stair down");
            Route(start, Walkable(new Vector3(centre.x, 0f, centre.z), "Orbit underpass"), "Orbit lower route");
            Vector3 direction = centre.z < 24.5f ? Vector3.forward : Vector3.back;
            Vector3 line = centre + direction * (b.extents.z - .45f);
            foreach (Gun form in forms)
            {
                float scale = form.moveSpeedMultiplier;
                float walk = (float)Get(pilot, "WalkSpeed") * scale;
                var tuning = new MovementRules.Tuning
                {
                    airAccel = (float)Field(pilot, "airAcceleration"),
                    airDrag = (float)Field(pilot, "airDrag"),
                    airSoftCap = (float)Get(pilot, "SprintSpeed") * scale
                };
                string label = $"Orbit {form.name} from {line}";
                int last = MovementRules.SampleJump(arc, tuning, walk, tuning.airSoftCap,
                    (float)Field(pilot, "jumpForce") * MovementRules.LegacyStep, Physics.gravity.y,
                    walk * (float)Field(pilot, "slideModifier"), 1, 0f);
                Assert.Greater(last, 0, label);
                Vector3 previous = line;
                for (int i = 1; i <= last; i++)
                {
                    Vector3 next = line + direction * arc[i].x + Vector3.up * arc[i].y;
                    Vector3 step = next - previous;
                    Assert.IsFalse(Physics.CapsuleCast(previous + low, previous + high, body.radius - .01f,
                        step.normalized, step.magnitude, mask, QueryTriggerInteraction.Ignore), label);
                    previous = next;
                }
                Assert.IsTrue(Physics.Raycast(previous + Vector3.up * .1f, Vector3.down, out RaycastHit hit,
                    .12f, mask, QueryTriggerInteraction.Ignore), label);
                Assert.AreEqual("Transfer deck", hit.collider.name, label);
                Assert.AreNotSame(deck, hit.collider, label);
            }
        }
        Assert.AreEqual(4, decks);
    }

    [UnityTest]
    public IEnumerator GoldenCapRoutes([ValueSource(nameof(Arenas))] string map)
    {
        var options = FreeForAll(1);
        options["mode"] = 7;
        options["mapname"] = map;
        yield return StartPractice(options, map);
        yield return WaitForPlaying();
        yield return WaitForNavigation();
        yield return Wait(() => (bool)(NetworkBool)Get(Manager, "CapObjectivesReady"), 25f, map + " Golden Cap");
        Assert.IsFalse((bool)Field(Manager, "objectiveFallback"), map + " used emergency Golden Cap placement");
        var homes = (NetworkArray<Vector3>)Get(Manager, "ObjectiveHomes");
        Vector3 centre = Walkable(homes[0] - Vector3.up * .4f, map + " Golden Cap");
        foreach (Transform spawn in SceneSpawns(map))
            Route(Walkable(CheckSpawn(spawn, map), map), centre, map + " Golden Cap from " + spawn.name);
    }

    [UnityTest]
    public IEnumerator DominationRoutes([ValueSource(nameof(Arenas))] string map)
    {
        var options = FreeForAll(1);
        options["mode"] = 5;
        options["mapname"] = map;
        yield return StartPractice(options, map);
        yield return WaitForPlaying();
        yield return WaitForNavigation();
        Vector3 start = Walkable(CheckSpawn(SceneSpawns(map)[0], map), map);
        var points = (IList)Field(Manager, "points");
        Assert.AreEqual(3, points.Count, map);
        Transform[] spawns = SceneSpawns(map);
        foreach (object point in points)
        {
            var centre = (Vector3)Field(point, "position");
            float radius = (float)Field(point, "radius");
            Assert.Greater(radius, 0f);
            // Spawns inside radius + 2 m are penalised; none should sit at the ring's edge
            foreach (Transform spawn in spawns)
                Assert.GreaterOrEqual(Vector3.Distance(spawn.position, centre), radius + 1.5f, $"{map} spawn {spawn.name} on point {centre}");
            Route(start, Walkable(centre, map, 1.5f), map + " control point centre");
            object[] args = { start, centre, radius, Vector2.right * (radius * 0.6f), new NavMeshPath(), Vector3.zero };
            Assert.IsTrue((bool)Navigation.GetMethod("TryCaptureGoal", Any).Invoke(null, args),
                $"{map} has no reachable capture position inside the ring at {centre}");
            Vector3 destination = (Vector3)args[5];
            Route(start, destination, map + " control point");
            Assert.IsTrue((bool)ManagerType.GetMethod("OnPoint", Any).Invoke(Manager,
                new object[] { points.IndexOf(point), destination + Vector3.up }), map + " bot can score here");
        }
    }

    [UnityTest]
    public IEnumerator CompetitiveClockReachesResults([ValueSource(nameof(CompetitiveModes))] int mode)
    {
        var options = FreeForAll(1);
        options["mode"] = mode;
        options["matchlength"] = 5;
        options["killcount"] = 0;
        yield return StartPractice(options, "Test Site 07");
        yield return WaitForPlaying();
        Assert.AreEqual(mode, Convert.ToInt32(Field(Manager, "mode")));
        if (mode == 7)
        {
            yield return WaitForNavigation();
            yield return Wait(() => (bool)(NetworkBool)Get(Manager, "CapObjectivesReady"), 20f, "Golden Cap");
            var homes = (NetworkArray<Vector3>)Get(Manager, "ObjectiveHomes");
            Route(Walkable(CheckSpawn(SceneSpawns("Test Site 07")[0], "start"), "start"),
                Walkable(homes[0] - Vector3.up * 0.4f, "Golden Cap"), "Golden Cap");
        }
        yield return Wait(() => (bool)Get(Manager, "MatchOver"), 25f, $"mode {mode} completion");
        Assert.AreEqual("Ending", Get(Manager, "State").ToString());
        Assert.IsTrue(((TickTimer)Get(Manager, "ResultsDeadline")).IsRunning);
    }

    [UnityTest]
    public IEnumerator RangeSpawns()
    {
        var options = FreeForAll(1);
        options["mapname"] = "Shooting Range";
        yield return StartPractice(options, "Shooting Range");
        Physics.SyncTransforms();
        Assert.IsTrue((bool)Get(Manager, "InRange"));
        CheckSpawn((Transform)Field(Manager, "shooterSpawn"), "firing line");
        CheckSpawn((Transform)Field(Manager, "targetSpawn"), "target");
    }

    [UnityTest]
    public IEnumerator ContainmentSpawnsAndSurvivalEnd()
    {
        var options = Outbreak();
        options["mapname"] = "Containment 09";
        yield return StartPractice(options, "Containment 09");
        yield return WaitForPlaying();
        yield return WaitForNavigation();
        Transform[] survivors = SceneSpawns("Containment 09");
        Vector3 first = Walkable(CheckSpawn(survivors[0], "Containment 09"), "landing bay", 2f);
        foreach (var spawn in survivors)
        {
            Vector3 floor = CheckSpawn(spawn, "Containment 09");
            if (spawn != survivors[0]) Route(first, Walkable(floor, "survivor", 2f), "landing bay " + spawn.name);
            ProbeShortcuts(floor, "Containment 09 " + spawn.name);
        }
        var entries = (IList)Field(Manager, "coopInfectedSpawns");
        Assert.Greater(entries.Count, 0);
        foreach (object entry in entries)
        {
            var marker = (Transform)Field(entry, "point");
            Assert.IsTrue(marker != null);
            object[] args = { marker, Vector3.zero };
            Assert.IsTrue((bool)ManagerType.GetMethod("TrySpawnGround", Any).Invoke(Manager, args),
                $"infected spawn {marker.name} at {marker.position}");
        }
        var phase = ManagerType.GetProperty("OutbreakPhase", Any);
        phase.SetValue(Manager, Enum.Parse(phase.PropertyType, "Defeat"));
        yield return Wait(() => (bool)Get(Manager, "MatchOver"), 15f, "Outbreak defeat results");
        Assert.AreEqual("Ending", Get(Manager, "State").ToString());
    }
}
