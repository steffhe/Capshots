using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

public class DowntownTraversalTests
{
    // Isolated geometry from the real layout, far from other test scenes.
    private static readonly Vector3 Offset = new Vector3(1000f,0f,1000f);
    private static OfficeMapData Layout => OfficeMapData.Parse(Resources.Load<TextAsset>("Maps/Downtown").text);
    private static readonly Bounds RouteBounds = new Bounds(new Vector3(-19.5f,4f,7f),new Vector3(27f,18f,38f));

    private static readonly Bounds East = new Bounds(new Vector3(17.5f, 4f, 42f), new Vector3(25f, 18f, 46f));

    private static IEnumerable<OfficeMapData.Box> RouteBoxes(OfficeMapData map, Bounds zone)
    {
        foreach(var box in map.boxes)
            if(box.collider && !box.glass && zone.Intersects(box.Bounds)) yield return box;
    }

    [UnityTest]
    public IEnumerator MarketStairsAllowActualCharacterControllerClimb()
    {
        var root=new GameObject("Downtown traversal test");
        root.transform.position=Offset;
        var pawn=new GameObject("Test player capsule");
        try
        {
            foreach(var box in RouteBoxes(Layout, RouteBounds))
            {
                var obj=new GameObject("Layout collider");
                obj.transform.SetParent(root.transform,false);
                obj.transform.localPosition=box.center;
                obj.transform.localRotation=box.Rotation;
                obj.AddComponent<BoxCollider>().size=box.size;
            }
            // The actual scene supplies the ground plane; the generated layout supplies sidewalks.
            var ground=new GameObject("Test ground");
            ground.transform.SetParent(root.transform,false);
            ground.transform.localPosition=new Vector3(-19.5f,-.25f,7f);
            ground.AddComponent<BoxCollider>().size=new Vector3(27f,.5f,38f);
            pawn.transform.position=Offset+new Vector3(-27.7f,1.14f,-7.8f);
            var cc=pawn.AddComponent<CharacterController>();
            var player=Resources.Load<GameObject>("Player").GetComponent<CharacterController>();
            cc.height=player.height; cc.radius=player.radius; cc.center=player.center;
            cc.stepOffset=player.stepOffset; cc.skinWidth=player.skinWidth;
            cc.slopeLimit=player.slopeLimit; cc.minMoveDistance=player.minMoveDistance;
            Physics.SyncTransforms();
            yield return null;
            for(int i=0;i<150;i++)
            {
                cc.Move(Vector3.forward*.09f+Vector3.down*.025f);
                if(i%20==0) yield return null;
            }
            Assert.Greater(pawn.transform.position.y,4.4f,"player reaches upper landing with production capsule settings");
            Assert.Greater(pawn.transform.position.z,Offset.z+4.5f,"player climbs the length of the staircase");
            // Reverse from the landing and descend at a faster pace without jumping.
            for(int i=0;i<120;i++)
            {
                cc.Move(Vector3.back*.12f+Vector3.down*.06f);
                if(i%20==0) yield return null;
            }
            Assert.Less(pawn.transform.position.z,Offset.z-7f,"player exits the lower approach");
            Assert.Less(pawn.transform.position.y,1.6f,"player reaches ground level again");
        }
        finally { Object.Destroy(pawn); Object.Destroy(root); }
    }

    // Build the actual east district in isolation, including the sloped collision
    // surfaces. Casts use the same world offset as the controller and NavMesh.
    [UnityTest]
    public IEnumerator MoonlinkStairsStreetAndTransfers()
    {
        var root = new GameObject("Moonlink traversal test");
        root.transform.position = Offset;
        var prefab = Resources.Load<GameObject>("Player");
        var body = prefab.GetComponent<CharacterController>();
        try
        {
            foreach (var box in RouteBoxes(Layout, East))
            {
                var part = new GameObject("District box");
                part.transform.SetParent(root.transform, false);
                part.transform.localPosition = box.center;
                part.transform.localRotation = box.Rotation;
                part.AddComponent<BoxCollider>().size = box.size;
            }
            var street = root.AddComponent<BoxCollider>();
            street.center = new Vector3(East.center.x, -.25f, East.center.z);
            street.size = new Vector3(East.size.x, .5f, East.size.z);
            Physics.SyncTransforms();
            yield return null;

            Vector3 spawn = Offset + new Vector3(21f, 1.25f, 47f);
            Assert.IsFalse(Physics.CheckCapsule(spawn - Vector3.up * .5f, spawn + Vector3.up * .5f, body.radius));
            foreach (float x in new[] { 12f, 17.5f, 20.3f, 23f })
                Assert.IsTrue(Physics.Linecast(Offset + new Vector3(x, 5.27f, 39.3f), spawn),
                    $"Street spawn exposed from gallery x={x}");

            Vector3 door = Offset + new Vector3(7f, .21f, 33.5f);
            Assert.IsFalse(Physics.CapsuleCast(door + Vector3.up * body.radius,
                door + Vector3.up * (body.height - body.radius), body.radius, Vector3.right, 21f),
                "Cross-lab lane blocked below stairs");
            CheckFlights(prefab, body);

            foreach (int direction in new[] { 1, -1 })
            {
                bool west = direction == 1;
                float start = west ? 23.8f : 42.8f;
                float turn = west ? 35.8f : 30.8f;
                var pawn = new GameObject("Lab capsule");
                pawn.transform.SetParent(root.transform, false);
                pawn.transform.localPosition = new Vector3(west ? 9.4f : 25.6f, 1.14f, start);
                var cc = pawn.AddComponent<CharacterController>();
                cc.height = body.height;
                cc.radius = body.radius;
                cc.center = body.center;
                cc.stepOffset = body.stepOffset;
                cc.skinWidth = body.skinWidth;
                cc.slopeLimit = body.slopeLimit;
                cc.minMoveDistance = body.minMoveDistance;
                Physics.SyncTransforms();
                Vector3 along = Vector3.forward * direction;
                for (int i = 0; i < 220 && direction * (turn - pawn.transform.localPosition.z) > 0f; i++)
                    cc.Move(along * .09f + Vector3.down * .025f);
                Assert.That(pawn.transform.localPosition.z, Is.EqualTo(turn).Within(.15f));
                Assert.Greater(pawn.transform.localPosition.y, 4.5f);
                for (int i = 0; i < 36; i++)
                    cc.Move(Vector3.right * (direction * .09f) + Vector3.down * .025f);
                Assert.That(pawn.transform.localPosition.x, Is.EqualTo(west ? 12.64f : 22.36f).Within(.2f));
                for (int i = 0; i < 36; i++)
                    cc.Move(Vector3.left * (direction * .09f) + Vector3.down * .025f);
                for (int i = 0; i < 150 && direction * (pawn.transform.localPosition.z - start) > 0f; i++)
                    cc.Move(-along * .12f + Vector3.down * .06f);
                Assert.That(pawn.transform.localPosition.z, Is.EqualTo(start).Within(.2f));
                Assert.Less(pawn.transform.localPosition.y, 1.4f);
                pawn.SetActive(false);
            }
        }
        finally { Object.Destroy(root); }
    }

    private static void CheckFlights(GameObject prefab, CharacterController body)
    {
        var player = prefab.GetComponent(System.Type.GetType("Player, Assembly-CSharp", true));
        var weapon = prefab.GetComponent(System.Type.GetType("Weapon, Assembly-CSharp", true));
        float Setting(string key) => (float)player.GetType().GetField(key).GetValue(player);
        var forms = (Gun[])weapon.GetType().GetField("loadout").GetValue(weapon);
        Assert.IsNotEmpty(forms);
        var samples = new Vector2[MovementRules.SimulationHz * 2];
        Vector3 low = Vector3.up * body.radius, high = Vector3.up * (body.height - body.radius);
        foreach (Gun form in forms)
        foreach (int sign in new[] { 1, -1 })
        {
            float walk = Setting("speed") * MovementRules.LegacyStep * form.moveSpeedMultiplier;
            var tuning = new MovementRules.Tuning
            {
                airAccel = Setting("airAcceleration"), airDrag = Setting("airDrag"),
                airSoftCap = walk * Setting("sprintModifier")
            };
            Vector3 start = Offset + new Vector3(17.5f + sign * 3.192f, 3.72f, 45f - sign * 5.7f);
            Vector3 direction = new Vector3(-.56f, 0f, 1f).normalized * sign;
            int Flight(float speed, int tick) => MovementRules.SampleJump(samples, tuning, walk, speed,
                Setting("jumpForce") * MovementRules.LegacyStep, Physics.gravity.y,
                walk * Setting("slideModifier"), tick, 0f);
            Assert.Less(samples[Flight(walk, -1)].x * Mathf.Abs(direction.z), 10.7f,
                "Walking takeoff should require the dash");
            foreach (float entry in new[] { walk, tuning.airSoftCap })
            {
                string label = $"{form.name} from {start} at {entry} m/s";
                int last = Flight(entry, 4);
                Assert.Greater(last, 0, label);
                Vector3 previous = start;
                for (int i = 1; i <= last; i++)
                {
                    Vector3 next = start + direction * samples[i].x + Vector3.up * samples[i].y;
                    Vector3 step = next - previous;
                    Assert.IsFalse(Physics.CapsuleCast(previous + low, previous + high, body.radius - .01f,
                        step.normalized, step.magnitude), label);
                    previous = next;
                }
                Assert.IsTrue(Physics.Raycast(previous + Vector3.up * .08f, Vector3.down,
                    out RaycastHit landing, .1f), label);
                Assert.That(landing.collider.bounds.center.z - Offset.z,
                    Is.EqualTo(sign > 0 ? 54f : 33.5f).Within(.01f), label);
                Assert.IsFalse(Physics.CheckCapsule(previous + low, previous + high, body.radius - .01f), label);
            }
        }
    }

    [UnityTest]
    public IEnumerator MarketAndTowerHaveCompleteBotNavigationPath()
        => CheckNavigation(RouteBounds);

    [UnityTest]
    public IEnumerator MoonlinkHasTwoWayBotAccess()
        => CheckNavigation(East);

    private static IEnumerator CheckNavigation(Bounds zone)
    {
        var sources=new List<NavMeshBuildSource>();
        foreach(var box in RouteBoxes(Layout, zone))
            sources.Add(new NavMeshBuildSource { shape=NavMeshBuildSourceShape.Box, size=box.size, area=0,
                transform=Matrix4x4.TRS(box.center+Offset,box.Rotation,Vector3.one) });
        sources.Add(new NavMeshBuildSource{shape=NavMeshBuildSourceShape.Box,size=new Vector3(zone.size.x,.5f,zone.size.z),area=0,
            transform=Matrix4x4.Translate(new Vector3(zone.center.x,-.25f,zone.center.z)+Offset)});
        var settings=NavMesh.GetSettingsByID(0);
        settings.agentRadius=.39f; settings.agentHeight=2f; settings.agentClimb=.3f; settings.agentSlope=45f;
        settings.overrideVoxelSize=true; settings.voxelSize=.2f;
        var bounds=new Bounds(zone.center+Offset,zone.size);
        NavMeshData data=NavMeshBuilder.BuildNavMeshData(settings,sources,bounds,Vector3.zero,Quaternion.identity);
        Assert.IsNotNull(data);
        var instance=NavMesh.AddNavMeshData(data);
        try
        {
            yield return null;
            var filter=new NavMeshQueryFilter{agentTypeID=settings.agentTypeID,areaMask=NavMesh.AllAreas};
            if (zone == East)
            {
                Vector3 Snap(float x, float y, float z)
                {
                    Vector3 point = Offset + new Vector3(x, y, z);
                    Assert.IsTrue(NavMesh.SamplePosition(point, out NavMeshHit hit, .6f, filter), point.ToString());
                    return hit.position;
                }
                void Connect(Vector3 from, Vector3 to)
                {
                    var walk = new NavMeshPath();
                    Assert.IsTrue(NavMesh.CalculatePath(from, to, filter, walk));
                    Assert.AreEqual(NavMeshPathStatus.PathComplete, walk.status, $"{from} to {to}");
                }
                Vector3 gallery = Snap(17.5f, 3.72f, 37f);
                foreach (int sign in new[] { 1, -1 })
                {
                    float x = sign > 0 ? 9.4f : 25.6f;
                    Vector3 foot = Snap(x, .12f, sign > 0 ? 23.8f : 42.8f);
                    Vector3 turn = Snap(x, 3.72f, sign > 0 ? 35.8f : 30.8f);
                    Assert.IsFalse(NavMesh.Raycast(foot, turn, out _, filter), "Stair path interrupted");
                    Connect(foot, gallery);
                    Connect(gallery, foot);
                }
                Connect(Snap(7f, .12f, 33.5f), Snap(28f, .12f, 33.5f));
                yield break;
            }
            Assert.IsTrue(NavMesh.SamplePosition(Offset+new Vector3(-19.5f,3.72f,5.5f),out NavMeshHit a,.6f,filter));
            Assert.IsTrue(NavMesh.SamplePosition(Offset+new Vector3(-19.5f,3.12f,14.5f),out NavMeshHit b,.6f,filter));
            var path=new NavMeshPath();
            Assert.IsTrue(NavMesh.CalculatePath(a.position,b.position,filter,path));
            Assert.AreEqual(NavMeshPathStatus.PathComplete,path.status,"market and tower are connected, not isolated decks");
            Assert.Less(Vector3.Distance(path.corners[path.corners.Length-1],b.position),.6f);
        }
        finally { instance.Remove(); Object.Destroy(data); }
    }
}
