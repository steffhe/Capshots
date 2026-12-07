using UnityEngine;

// Persistent local capture-zone visuals. A base remains visible even when its cap is stolen.
public sealed class HeistBaseView : MonoBehaviour
{
    private LineRenderer outer, inner;
    private BeaconPillar beacon;
    private Color shownColor;
    private bool shownHome, initialized;
    private static Material material;
    public static HeistBaseView Create(Transform parent, Vector3 floor, Color color)
    {
        var root = new GameObject("Cap Heist base");
        root.transform.SetParent(parent, true);
        root.transform.position = floor;
        var view = root.AddComponent<HeistBaseView>();
        view.outer = view.Ring("Capture boundary", CapObjectiveRules.CaptureRadius, .095f, .04f);
        view.inner = view.Ring("Base inner ring", CapObjectiveRules.CaptureRadius - .35f, .04f, .05f);
        view.beacon = BeaconPillar.Create(root.transform,Vector3.up*.04f,3.6f,.2f,color,.55f);
        view.Show(color,true);
        return view;
    }
    private LineRenderer Ring(string name,float radius,float width,float height)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(transform,false);
        var line = obj.AddComponent<LineRenderer>();
        if (material == null) material = new Material(HoverVisuals.GlowMaterial()) { name = "Heist base ring" };
        line.sharedMaterial = material;
        line.useWorldSpace = false;
        line.loop = true;
        line.positionCount = 64;
        line.startWidth = line.endWidth = width;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        for(int i=0;i<64;i++)
        {
            float a = i*Mathf.PI*2f/64f;
            line.SetPosition(i,new Vector3(Mathf.Cos(a)*radius,height,Mathf.Sin(a)*radius));
        }
        return line;
    }
    public void Show(Color color,bool home)
    {
        if (initialized && shownColor == color && shownHome == home) return;
        initialized = true; shownColor=color; shownHome=home;
        Tint(outer,color,home?1.5f:.55f);
        Tint(inner,color,home?.75f:.25f);
        beacon.SetColor(color,home?.55f:.18f);
    }
    private static void Tint(LineRenderer line,Color color,float strength)
    {
        line.startColor=line.endColor=color;
        var block=new MaterialPropertyBlock();
        block.SetColor("_BaseColor",color);
        block.SetColor("_Color",color);
        block.SetColor("_EmissionColor",color*strength);
        line.SetPropertyBlock(block);
    }
}
