using System.Collections.Generic;
using Unity.Collections;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

// Editor only. The cel shading's lines on the maps made of saved meshes, Orbit and Test Site 07 (the
// generated maps get theirs from OfficeMap.InkEdges, code-built scenery from SetDressing.SceneryMesh). Runs
// when a scene is built or played, before Unity merges the static meshes, which can't be read after that.
// The scene being processed gets copies of its meshes with every triangle's distance to its sharp edges in
// uv3 (Toon.hlsl, ToonEdgeInk); mesh assets, colliders and the saved scenes don't change.
public sealed class MapInkProcessor : IProcessSceneWithReport
{
    // Faces that meet at less than about 37 degrees count as one surface
    private const float SameSurface = 0.8f;
    private const float NoEdge = 1000f;

    public int callbackOrder => -1;

    // Test Site 07 is drawn by its own scene step, once its routes are in (TestSite07.SurveyRouteProcessor)
    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (scene.name == "Map 2") Draw(scene);
    }

    public static void Draw(Scene scene)
    {
        var drawn = new Dictionary<(Mesh mesh, int plain, Vector3 up), Mesh>();
        foreach (GameObject root in scene.GetRootGameObjects())
        foreach (MeshRenderer renderer in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer.isPartOfStaticBatch || !renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) continue;
            // OrbitalPlatform crops Orbit's ground itself, and labels make their own meshes
            if (filter.sharedMesh.name.StartsWith("Ground") || renderer.GetComponent<TMPro.TMP_Text>() != null) continue;

            Material[] materials = renderer.sharedMaterials;
            int plain = 0, slots = Mathf.Min(filter.sharedMesh.subMeshCount, 31);
            for (int i = 0; i < slots; i++) if (i >= materials.Length || !Lined(materials[i])) plain |= 1 << i;
            if (plain == (1 << slots) - 1) continue;

            // Roads and pavements are laid in blocks: no lines on their tops, or every joint would show
            Vector3 up = Vector3.zero;
            if (renderer.bounds.size.y < 0.35f)
            {
                up = Quaternion.Inverse(renderer.transform.rotation) * Vector3.up;
                up = new Vector3(Round(up.x), Round(up.y), Round(up.z));
            }
            var key = (filter.sharedMesh, plain, up);
            if (!drawn.TryGetValue(key, out Mesh mesh)) drawn[key] = mesh = WithEdges(filter.sharedMesh, plain, up);
            filter.sharedMesh = mesh;
        }
    }

    private static float Round(float v) => Mathf.Round(v * 100f) / 100f;

    // Not see-through things, nor loose natural shapes, where every facet would get a line
    private static bool Lined(Material material)
    {
        if (material == null || material.renderQueue >= 2450) return false;
        foreach (string name in new[] { "Foliage", "Grass", "Mesa", "Sand" })
            if (material.name.StartsWith(name)) return false;
        return true;
    }

    // The mesh with three vertices of its own per triangle, and in uv3 how far each is from the triangle's
    // edges, plus 1. plain: a bit per sub-mesh that gets no lines; up: nor do faces this way (zero: all do).
    private static Mesh WithEdges(Mesh source, int plain, Vector3 up)
    {
        // Unlike Mesh.vertices, this also reads meshes imported without Read/Write
        using Mesh.MeshDataArray array = MeshUtility.AcquireReadOnlyMeshData(source);
        Mesh.MeshData data = array[0];
        int count = data.vertexCount;
        for (int s = 0; s < data.subMeshCount; s++) if (data.GetSubMesh(s).topology != MeshTopology.Triangles) return source;
        if (count == 0 || !data.HasVertexAttribute(VertexAttribute.Normal)) return source;

        using var points = new NativeArray<Vector3>(count, Allocator.Temp);
        using var normals = new NativeArray<Vector3>(count, Allocator.Temp);
        using var tangents = new NativeArray<Vector4>(count, Allocator.Temp);
        using var colors = new NativeArray<Color32>(count, Allocator.Temp);
        using var uv0 = new NativeArray<Vector2>(count, Allocator.Temp);
        using var uv1 = new NativeArray<Vector2>(count, Allocator.Temp);
        bool hasTangents = data.HasVertexAttribute(VertexAttribute.Tangent), hasColors = data.HasVertexAttribute(VertexAttribute.Color);
        bool hasUv0 = data.HasVertexAttribute(VertexAttribute.TexCoord0), hasUv1 = data.HasVertexAttribute(VertexAttribute.TexCoord1);
        data.GetVertices(points);
        data.GetNormals(normals);
        if (hasTangents) data.GetTangents(tangents);
        if (hasColors) data.GetColors(colors);
        if (hasUv0) data.GetUVs(0, uv0);
        if (hasUv1) data.GetUVs(1, uv1);

        // Vertices in the same place count as one, so faces that don't share vertices still meet
        float step = Mathf.Max(source.bounds.size.magnitude * 1e-5f, 1e-6f);
        var places = new Dictionary<Vector3Int, int>();
        var place = new int[count];
        for (int i = 0; i < count; i++)
        {
            var at = Vector3Int.RoundToInt(points[i] / step);
            if (!places.TryGetValue(at, out place[i])) places[at] = place[i] = places.Count;
        }

        var triangles = new List<int[]>();
        var faces = new Dictionary<(int, int), List<Vector3>>();
        for (int s = 0; s < data.subMeshCount; s++)
        {
            using var indices = new NativeArray<int>(data.GetSubMesh(s).indexCount, Allocator.Temp);
            data.GetIndices(indices, s);
            int[] corners = indices.ToArray();
            triangles.Add(corners);
            for (int t = 0; t + 2 < corners.Length; t += 3)
            {
                Vector3 facing = Facing(points[corners[t]], points[corners[t + 1]], points[corners[t + 2]]);
                for (int k = 0; k < 3; k++)
                {
                    var side = Side(place[corners[t + k]], place[corners[t + (k + 1) % 3]]);
                    if (!faces.TryGetValue(side, out List<Vector3> meeting)) faces[side] = meeting = new List<Vector3>();
                    meeting.Add(facing);
                }
            }
        }

        var order = new List<int>();
        var edges = new List<Vector4>();
        var result = new List<int[]>();
        for (int s = 0; s < triangles.Count; s++)
        {
            int[] corners = triangles[s];
            var made = new int[corners.Length];
            for (int t = 0; t + 2 < corners.Length; t += 3)
            {
                int a = corners[t], b = corners[t + 1], c = corners[t + 2];
                Vector3 pa = points[a], pb = points[b], pc = points[c];
                Vector3 facing = Facing(pa, pb, pc);
                float twiceArea = Vector3.Cross(pb - pa, pc - pa).magnitude;
                for (int k = 0; k < 3; k++)
                {
                    made[t + k] = order.Count;
                    order.Add(corners[t + k]);
                }
                bool none = (s < 31 && (plain & (1 << s)) != 0) || twiceArea < 1e-12f
                    || (up != Vector3.zero && Vector3.Dot(facing, up) > 0.7f);
                if (none)
                {
                    for (int k = 0; k < 3; k++) edges.Add(Vector4.zero);
                    continue;
                }
                // x: the edge across from a, y: from b, z: from c. The ones that aren't sharp are far away.
                Vector3 hide = new Vector3(
                    Sharp(faces[Side(place[b], place[c])], facing) ? 1f : NoEdge,
                    Sharp(faces[Side(place[c], place[a])], facing) ? 1f : NoEdge,
                    Sharp(faces[Side(place[a], place[b])], facing) ? 1f : NoEdge);
                edges.Add(new Vector4(hide.x + twiceArea / (pc - pb).magnitude, hide.y, hide.z, NoEdge));
                edges.Add(new Vector4(hide.x, hide.y + twiceArea / (pa - pc).magnitude, hide.z, NoEdge));
                edges.Add(new Vector4(hide.x, hide.y, hide.z + twiceArea / (pb - pa).magnitude, NoEdge));
            }
            result.Add(made);
        }

        T[] Spread<T>(NativeArray<T> values) where T : struct
        {
            var spread = new T[order.Count];
            for (int i = 0; i < spread.Length; i++) spread[i] = values[order[i]];
            return spread;
        }
        var mesh = new Mesh { name = source.name, indexFormat = order.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(Spread(points));
        mesh.SetNormals(Spread(normals));
        if (hasTangents) mesh.SetTangents(Spread(tangents));
        if (hasColors) mesh.SetColors(Spread(colors));
        if (hasUv0) mesh.SetUVs(0, Spread(uv0));
        if (hasUv1) mesh.SetUVs(1, Spread(uv1));
        mesh.SetUVs(3, edges);
        mesh.subMeshCount = result.Count;
        for (int s = 0; s < result.Count; s++) mesh.SetTriangles(result[s], s);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static (int, int) Side(int a, int b) => a < b ? (a, b) : (b, a);

    private static Vector3 Facing(Vector3 a, Vector3 b, Vector3 c) => Vector3.Cross(b - a, c - a).normalized;

    // No other face carries this one on past the edge (the list also holds the face itself)
    private static bool Sharp(List<Vector3> meeting, Vector3 facing)
    {
        int alike = 0;
        foreach (Vector3 other in meeting) if (Vector3.Dot(other, facing) > SameSurface) alike++;
        return alike < 2;
    }
}
