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

    private static IEnumerable<OfficeMapData.Box> RouteBoxes(OfficeMapData map)
    {
        foreach(var box in map.boxes)
            if(box.collider && !box.glass && RouteBounds.Intersects(box.Bounds)) yield return box;
    }

    [UnityTest]
    public IEnumerator MarketStairsAllowActualCharacterControllerClimb()
    {
        var root=new GameObject("Downtown traversal test");
        root.transform.position=Offset;
        var pawn=new GameObject("Test player capsule");
        try
        {
            foreach(var box in RouteBoxes(Layout))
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

    [UnityTest]
    public IEnumerator MarketAndTowerHaveCompleteBotNavigationPath()
    {
        var sources=new List<NavMeshBuildSource>();
        foreach(var box in RouteBoxes(Layout))
            sources.Add(new NavMeshBuildSource { shape=NavMeshBuildSourceShape.Box, size=box.size, area=0,
                transform=Matrix4x4.TRS(box.center+Offset,box.Rotation,Vector3.one) });
        sources.Add(new NavMeshBuildSource{shape=NavMeshBuildSourceShape.Box,size=new Vector3(27f,.5f,38f),area=0,
            transform=Matrix4x4.Translate(new Vector3(-19.5f,-.25f,7f)+Offset)});
        var settings=NavMesh.GetSettingsByID(0);
        settings.agentRadius=.39f; settings.agentHeight=2f; settings.agentClimb=.3f; settings.agentSlope=45f;
        settings.overrideVoxelSize=true; settings.voxelSize=.2f;
        var bounds=new Bounds(RouteBounds.center+Offset,RouteBounds.size);
        NavMeshData data=NavMeshBuilder.BuildNavMeshData(settings,sources,bounds,Vector3.zero,Quaternion.identity);
        Assert.IsNotNull(data);
        var instance=NavMesh.AddNavMeshData(data);
        try
        {
            yield return null;
            var filter=new NavMeshQueryFilter{agentTypeID=settings.agentTypeID,areaMask=NavMesh.AllAreas};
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
