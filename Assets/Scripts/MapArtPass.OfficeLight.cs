using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Light round Office's ceiling lamps (runs on every peer at load, cosmetic, no colliders and no real
// lights): the lamp panels glow but light nothing, so each gets a soft pool on the floor under it, a
// halo on the ceiling round it and a wash on the walls close by. They stop at solid walls and shine
// through glass ones. All of them are one additive mesh (Resources/LightPool.shader), one draw call.
public sealed partial class MapArtPass
{
    private const float LampReach = 2.1f, LampHalo = .8f, LampWallReach = 1.9f, LampStep = .1f;
    private const float LampFloorLight = .32f, LampCeilingLight = .20f, LampWallLight = .20f;
    // Above the floor's shading and markings (OfShadeLift, OfMarkLift), and over the walls' trim but behind their pictures
    private const float LampFloorLift = .036f, LampWallLift = .013f;

    private Mesh lampMesh;
    private Material lampMaterial;

    private void OfficeLampLight(OfficeMapData data)
    {
        Shader shader = Resources.Load<Shader>("LightPool");
        if (shader == null) return;
        var vertices = new List<Vector3>();
        var colors = new List<Color>();
        var uvs = new List<Vector2>();
        var triangles = new List<int>();

        // A rectangle facing up x right, its light centred on middle and fading over radius
        void Pool(Vector3 middle, Vector3 right, Vector3 up, float left, float rightSide, float down, float top, Vector2 radius, Color light)
        {
            int first = vertices.Count;
            for (int i = 0; i < 4; i++)
            {
                float x = i == 0 || i == 3 ? -left : rightSide, y = i < 2 ? -down : top;
                vertices.Add(middle + right * x + up * y);
                uvs.Add(new Vector2(x / radius.x, y / radius.y));
                colors.Add(light);
            }
            triangles.AddRange(new[] { first, first + 2, first + 1, first, first + 3, first + 2 });
        }

        foreach (var b in data.boxes)
        {
            if (b.material < 0 || b.far || b.pitch != 0f || b.yaw != 0f || data.materials[b.material].name != "light") continue;
            Bounds lamp = b.Bounds;
            int floor = FloorAt(lamp.center.x, lamp.center.z);
            if (floor < 0 || lamp.min.y < 2f || lamp.min.y > 4f || lamp.size.y > .3f || lamp.size.x * lamp.size.z < .3f) continue; // panels, not the rings' links
            Color glow = data.materials[b.material].color.linear;
            float ground = ofFloors[floor].bounds.max.y;
            Vector3 half = lamp.extents;

            // How far the light gets each way before a solid wall
            float east = LampClear(lamp.center, Vector3.right, half.x + LampReach, out bool eastWall);
            float west = LampClear(lamp.center, Vector3.left, half.x + LampReach, out bool westWall);
            float north = LampClear(lamp.center, Vector3.forward, half.z + LampReach, out bool northWall);
            float south = LampClear(lamp.center, Vector3.back, half.z + LampReach, out bool southWall);
            var radius = new Vector2(half.x + LampReach, half.z + LampReach);
            Pool(new Vector3(lamp.center.x, ground + LampFloorLift, lamp.center.z), Vector3.right, Vector3.forward,
                west, east, south, north, radius, ofFloors[floor].color.linear * glow * LampFloorLight);

            var halo = new Vector2(half.x + LampHalo, half.z + LampHalo);
            Pool(new Vector3(lamp.center.x, lamp.min.y - .004f, lamp.center.z), Vector3.left, Vector3.forward,
                Mathf.Min(east, halo.x), Mathf.Min(west, halo.x), Mathf.Min(south, halo.y), Mathf.Min(north, halo.y), halo, glow * LampCeilingLight);

            if (eastWall) Wash(Vector3.right, east, half.x, half.z);
            if (westWall) Wash(Vector3.left, west, half.x, half.z);
            if (northWall) Wash(Vector3.forward, north, half.z, half.x);
            if (southWall) Wash(Vector3.back, south, half.z, half.x);

            void Wash(Vector3 toward, float distance, float depth, float width)
            {
                float near = 1f - (distance - depth) / LampWallReach;
                if (near <= .05f) return;
                Vector3 along = Vector3.Cross(Vector3.up, toward);
                Vector3 face = lamp.center + toward * distance;
                float reach = width + 1.1f, right = WallRun(face, toward, along, reach), left = WallRun(face, toward, -along, reach);
                if (left + right < .3f) return;
                float middle = 2.1f, bottom = ground + .1f, top = lamp.min.y - .02f;
                face -= toward * LampWallLift;
                face.y = middle;
                Pool(face, along, Vector3.up, left, right, middle - bottom, top - middle, new Vector2(reach, 2f), glow * (LampWallLight * Mathf.Clamp01(near)));
            }
        }
        if (vertices.Count == 0) return;

        lampMesh = new Mesh { name = "Office lamp light" };
        lampMesh.SetVertices(vertices);
        lampMesh.SetColors(colors);
        lampMesh.SetUVs(0, uvs);
        lampMesh.SetTriangles(triangles, 0);
        lampMesh.UploadMeshData(true);
        lampMaterial = new Material(shader) { name = "Office lamp light" };
        var go = new GameObject("Office lamp light");
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = lampMesh;
        MeshRenderer renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = lampMaterial;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
    }

    // How far from a lamp, over the furniture, before a solid wall or the end of the floor
    private float LampClear(Vector3 from, Vector3 toward, float reach, out bool wall)
    {
        wall = false;
        for (float d = LampStep; d < reach; d += LampStep)
        {
            Vector3 p = from + toward * d;
            p.y = 2.2f;
            if (FloorAt(p.x, p.z) < 0 && !Covered(p)) return d - LampStep;
            if (!Covered(p)) continue;
            // Back to the wall's face
            for (int i = 0; i < 10 && Covered(p); i++) { p -= toward * (LampStep * .1f); d -= LampStep * .1f; }
            wall = true;
            return d;
        }
        return reach;
    }

    // How far a wall runs on, unbroken by doors and windows, to one side of a point on its face
    private float WallRun(Vector3 face, Vector3 into, Vector3 along, float reach)
    {
        for (float d = 0f; d < reach; d += LampStep)
        {
            Vector3 p = face + along * d + into * .04f, front = face + along * d - into * .06f;
            for (int i = 0; i < 3; i++)
            {
                p.y = front.y = .6f + i;
                if (!Covered(p) || (i == 2 && Covered(front))) return Mathf.Max(0f, d - LampStep);
            }
        }
        return reach;
    }

    private void ReleaseOfficeLight()
    {
        if (lampMesh != null) Destroy(lampMesh);
        if (lampMaterial != null) Destroy(lampMaterial);
    }
}
