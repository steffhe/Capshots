using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The painted light round lamps, shared by Office (MapArtPass.OfficeLight.cs), Containment 09
// (MapArtPass.ContainmentLight.cs) and the Shooting Range (Manager.Range.cs). Runs on every peer at load; cosmetic, no colliders, no real lights.
public sealed partial class MapArtPass
{
    // Soft rectangles of light merged into one additive mesh (Resources/LightPool.shader), one draw call
    internal sealed class LampPools
    {
        private readonly List<Vector3> vertices = new();
        private readonly List<Color> colors = new();
        private readonly List<Vector2> uvs = new();
        private readonly List<int> triangles = new();
        private Mesh mesh;
        private Material material;

        // A rectangle facing up x right, its light centred on middle and fading over radius
        public void Add(Vector3 middle, Vector3 right, Vector3 up, float left, float rightSide, float down, float top, Vector2 radius, Color light)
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

        public MeshRenderer Build(Transform parent, string name, Shader shader)
        {
            if (vertices.Count == 0) return null;
            mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetColors(colors);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.UploadMeshData(true);
            material = new Material(shader) { name = name };
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return renderer;
        }

        public void Release()
        {
            if (mesh != null) Destroy(mesh);
            if (material != null) Destroy(material);
        }
    }
}
