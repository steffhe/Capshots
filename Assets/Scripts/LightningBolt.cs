// A jagged lightning bolt between two points that flickers into new shapes and fades out in a
// fraction of a second (Chain Reaction, Arc Capshot and Overkill in Outbreak). Local and cosmetic
// only, spawned on every machine by the host's RPC_LightningFx; a small pool of LineRenderers.
using System.Collections.Generic;
using UnityEngine;

public class LightningBolt : MonoBehaviour
{
    private const int Points = 12, PoolSize = 16;
    private const float Life = 0.32f, Reshape = 0.045f;
    private static readonly List<LightningBolt> pool = new List<LightningBolt>();
    private static Transform poolRoot;

    private LineRenderer line;
    private Vector3 from, to;
    private Color color;
    private float age, nextShape;

    public static void Spawn(Vector3 from, Vector3 to, Color color)
    {
        LightningBolt bolt = Take();
        bolt.from = from;
        bolt.to = to;
        bolt.color = color;
        bolt.age = 0f;
        bolt.nextShape = 0f;
        bolt.gameObject.SetActive(true);
        bolt.Shape();
        bolt.Fade();
    }

    private static LightningBolt Take()
    {
        LightningBolt oldest = null;
        for (int i = pool.Count - 1; i >= 0; i--)
        {
            LightningBolt bolt = pool[i];
            if (bolt == null) { pool.RemoveAt(i); continue; }
            if (!bolt.gameObject.activeSelf) return bolt;
            if (oldest == null || bolt.age > oldest.age) oldest = bolt;
        }
        if (pool.Count >= PoolSize && oldest != null) return oldest;
        if (poolRoot == null) poolRoot = new GameObject("Lightning Bolts").transform;
        GameObject go = new GameObject("Lightning Bolt");
        go.transform.SetParent(poolRoot, false);
        LightningBolt made = go.AddComponent<LightningBolt>();
        made.line = go.AddComponent<LineRenderer>();
        made.line.useWorldSpace = true;
        made.line.positionCount = Points;
        made.line.sharedMaterial = HoverVisuals.RibbonMaterial();
        made.line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        made.line.receiveShadows = false;
        made.line.numCapVertices = 2;
        pool.Add(made);
        return made;
    }

    // A new zigzag: points along the line pushed sideways at random, most in the middle
    private void Shape()
    {
        Vector3 along = to - from;
        Vector3 side = Vector3.Cross(along, Vector3.up);
        if (side.sqrMagnitude < 0.0001f) side = Vector3.right;
        side.Normalize();
        Vector3 up = Vector3.Cross(side, along).normalized;
        float jag = Mathf.Clamp(along.magnitude * 0.08f, 0.08f, 0.45f);
        for (int i = 0; i < Points; i++)
        {
            float t = i / (Points - 1f);
            float bulge = Mathf.Sin(t * Mathf.PI) * jag;
            Vector3 offset = i == 0 || i == Points - 1 ? Vector3.zero : (side * Random.Range(-1f, 1f) + up * Random.Range(-1f, 1f)) * bulge;
            line.SetPosition(i, from + along * t + offset);
        }
    }

    private void Fade()
    {
        float k = 1f - age / Life;
        float flicker = Random.Range(0.65f, 1f);
        line.widthMultiplier = 0.09f * k * flicker + 0.015f;
        Color bright = Color.Lerp(color, Color.white, 0.45f);
        line.startColor = new Color(bright.r, bright.g, bright.b, k);
        line.endColor = new Color(color.r, color.g, color.b, k * 0.8f);
    }

    private void Update()
    {
        age += Time.deltaTime;
        if (age >= Life)
        {
            gameObject.SetActive(false);
            return;
        }
        nextShape -= Time.deltaTime;
        if (nextShape <= 0f)
        {
            nextShape = Reshape;
            Shape();
        }
        Fade();
    }
}
