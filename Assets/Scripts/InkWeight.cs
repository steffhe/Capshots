using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Draws a label's letters twice in place, which fills in their soft edges (local UI only, added by
// UITheme). The game blends in linear colour, where dark letters on a light fill come out thin and grey.
public class InkWeight : BaseMeshEffect
{
    private static readonly List<UIVertex> vertices = new List<UIVertex>();

    public override void ModifyMesh(VertexHelper helper)
    {
        if (!IsActive() || helper.currentVertCount == 0) return;
        vertices.Clear();
        helper.GetUIVertexStream(vertices);
        int count = vertices.Count;
        for (int i = 0; i < count; i++) vertices.Add(vertices[i]);
        helper.Clear();
        helper.AddUIVertexTriangleStream(vertices);
    }
}
