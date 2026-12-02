using System.Collections.Generic;
using UnityEngine;

// Code-built scenery pieces for backdrops (MenuStation, OrbitalPlatform): primitives without colliders
// (unless solid), in the palette's lit material or the glow material, and lights that blink. Purely
// local presentation.
public class SetDressing : MonoBehaviour
{
    private struct Beacon
    {
        public Renderer renderer;
        public Color color;
        public float period, phase;
    }

    private readonly List<Beacon> beacons = new List<Beacon>();
    private MaterialPropertyBlock block;

    private MaterialPropertyBlock Block => block ?? (block = new MaterialPropertyBlock());

    // A primitive under this object, placed in world space
    public Transform Part(string name, PrimitiveType type, Vector3 position, Quaternion rotation, Vector3 scale, Color color,
        bool lit = false, bool solid = false)
    {
        GameObject part = GameObject.CreatePrimitive(type);
        part.name = name;
        part.transform.SetParent(transform, false);
        part.transform.SetPositionAndRotation(position, rotation);
        part.transform.localScale = scale;
        if (!solid) Destroy(part.GetComponent<Collider>());
        Renderer renderer = part.GetComponent<Renderer>();
        renderer.sharedMaterial = lit ? DroneBody.GlowMaterial : PlayerCap.SharedMaterial(renderer.sharedMaterial);
        if (lit) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Paint(renderer, color, lit ? 1.4f : 0f);
        return part.transform;
    }

    public void Paint(Renderer renderer, Color color, float glow)
    {
        renderer.GetPropertyBlock(Block);
        Block.SetColor("_BaseColor", color);
        Block.SetColor("_Color", color);
        if (glow > 0f) Block.SetColor("_EmissionColor", color * glow);
        renderer.SetPropertyBlock(Block);
    }

    // A lit part that flashes once every period seconds (held lit with reduced motion)
    public void Blink(Transform part, Color color, float period, float phase)
    {
        beacons.Add(new Beacon { renderer = part.GetComponent<Renderer>(), color = color, period = period, phase = phase });
    }

    private void Update()
    {
        if (beacons.Count == 0) return;
        float time = Time.time;
        bool still = GameSettings.ReducedMotion;
        foreach (Beacon b in beacons)
        {
            if (b.renderer == null) continue;
            float t = Mathf.Repeat(time / b.period + b.phase, 1f);
            float on = still ? 0.7f : Mathf.Clamp01(1f - t * 5f);
            b.renderer.GetPropertyBlock(Block);
            Block.SetColor("_EmissionColor", b.color * (0.25f + 2.5f * on));
            b.renderer.SetPropertyBlock(Block);
        }
    }
}
