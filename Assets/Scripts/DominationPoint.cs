using UnityEngine;

// A Domination capture point as every client draws it: a ring on the floor the size of the capture
// area, a column of light and the point's letter floating above it, in the owner's team colour (white
// while neutral). The ring pulses towards the colour of the side capturing it. Local visuals only,
// made by Manager.Domination.cs; nothing here is networked or has a collider.
public class DominationPoint : MonoBehaviour
{
    private LineRenderer ring;
    private LineRenderer beam;
    private TextMesh letter;
    private MaterialPropertyBlock block;
    private Light glow;
    private int shownOwner = int.MinValue;
    private int shownProgress = int.MinValue;
    private bool shownColourblind;
    private float pulse;

    private static Material material;

    public static DominationPoint Create(string label, Vector3 position, float radius)
    {
        GameObject root = new GameObject("Control Point " + label);
        root.transform.position = position;
        DominationPoint point = root.AddComponent<DominationPoint>();
        point.Build(label, radius);
        return point;
    }

    private void Build(string label, float radius)
    {
        block = new MaterialPropertyBlock();

        ring = Line("Ring", Texture2D.whiteTexture);
        ring.loop = true;
        ring.positionCount = 64;
        ring.alignment = LineAlignment.TransformZ;
        ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        ring.transform.localPosition = Vector3.up * 0.04f;
        for (int i = 0; i < ring.positionCount; i++)
        {
            float angle = i * (2f * Mathf.PI / ring.positionCount);
            ring.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius);
        }
        ring.startWidth = ring.endWidth = 0.12f;

        beam = Line("Beacon", HoverVisuals.GlowTexture());
        beam.positionCount = 2;
        beam.SetPosition(0, Vector3.zero);
        beam.SetPosition(1, Vector3.up * 7f);
        beam.startWidth = 0.9f;
        beam.endWidth = 0.15f;

        GameObject text = new GameObject("Letter");
        text.transform.SetParent(transform, false);
        text.transform.localPosition = Vector3.up * 4.2f;
        letter = text.AddComponent<TextMesh>();
        letter.text = label;
        letter.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        letter.GetComponent<MeshRenderer>().sharedMaterial = letter.font.material;
        letter.fontSize = 64;
        letter.characterSize = 0.08f;
        letter.anchor = TextAnchor.MiddleCenter;
        letter.alignment = TextAlignment.Center;
        letter.fontStyle = FontStyle.Bold;

        glow = gameObject.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.range = radius + 2f;
        glow.intensity = 1.2f;
        glow.shadows = LightShadows.None;
        glow.transform.localPosition = Vector3.up * 1f;

        Show(DominationRules.Neutral, 0, 0f);
    }

    private LineRenderer Line(string name, Texture texture)
    {
        GameObject part = new GameObject(name);
        part.transform.SetParent(transform, false);
        LineRenderer line = part.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        if (material == null && HoverVisuals.GlowMaterial() != null)
        {
            material = new Material(HoverVisuals.GlowMaterial()) { name = "Control point light" };
            material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            material.EnableKeyword("_EMISSION");
        }
        line.sharedMaterial = material;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        block.SetTexture("_BaseMap", texture);
        block.SetTexture("_MainTex", texture);
        line.SetPropertyBlock(block);
        return line;
    }

    // owner: 0, 1 or neutral; progress: -FullCapture (team 1) .. +FullCapture (team 0)
    public void Show(int owner, int progress, float deltaTime)
    {
        bool capturing = progress != shownProgress && shownProgress != int.MinValue && Mathf.Abs(progress) < DominationRules.FullCapture;
        if (capturing) pulse = 1f;
        pulse = Mathf.Max(0f, pulse - deltaTime * 0.6f);
        if (owner == shownOwner && progress == shownProgress && shownColourblind == GameSettings.Colourblind && pulse <= 0f) return;
        shownOwner = owner;
        shownProgress = progress;
        shownColourblind = GameSettings.Colourblind;

        Color ownerColor = owner >= 0 ? Manager.TeamColors[owner] : new Color(0.9f, 0.9f, 0.9f);
        Color leaning = progress >= 0 ? Manager.TeamColors[0] : Manager.TeamColors[1];
        float share = Mathf.Abs(progress) / (float)DominationRules.FullCapture;
        Color ringColor = owner >= 0 && share >= 1f ? ownerColor : Color.Lerp(ownerColor, leaning, share * (0.5f + 0.5f * pulse));

        Paint(ring, ringColor, 1.6f);
        Paint(beam, ownerColor, 1.2f);
        letter.color = ownerColor;
        glow.color = ownerColor;
    }

    private void Paint(LineRenderer line, Color color, float emission)
    {
        line.GetPropertyBlock(block);
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", color * emission);
        line.SetPropertyBlock(block);
    }

    private void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam == null || letter == null) return;
        Vector3 away = letter.transform.position - cam.transform.position;
        away.y = 0f;
        if (away.sqrMagnitude > 0.01f) letter.transform.rotation = Quaternion.LookRotation(away);
    }
}
