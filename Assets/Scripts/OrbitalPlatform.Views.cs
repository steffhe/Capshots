using System.Collections.Generic;
using UnityEngine;

// Orbit's space views, built with the platform on every peer (cosmetic, far beyond the boundary):
// a sunlit Moon with dark maria on one side of the sky and a distant ring station turning slowly on
// the other, with blinking beacons. Both are placed from the sun, away from the sky's Earth (which
// hangs opposite the sun, see MapLook), so the three never overlap. A few merged renderers in all.
public partial class OrbitalPlatform
{
    private static readonly Color MoonGrey = new Color(0.64f, 0.64f, 0.62f);
    private static readonly Color MoonMare = new Color(0.38f, 0.39f, 0.40f);

    private void BuildSpaceViews()
    {
        Vector3 away = RenderSettings.sun != null ? RenderSettings.sun.transform.forward : new Vector3(0.6f, 0f, 0.8f);
        away.y = 0f;
        away = away.sqrMagnitude > 0.001f ? away.normalized : Vector3.forward;
        Vector3 centre = At(deck.center.x, 0f, deck.center.y);

        // The Moon: 650 m out, 110 degrees round from the Earth, a little above the horizon
        Vector3 moonDir = (Quaternion.Euler(0f, 110f, 0f) * away * 0.95f + Vector3.up * 0.3f).normalized;
        Vector3 moon = centre + moonDir * 650f;
        moonDirection = moonDir;
        const float moonRadius = 38f;
        var moonParts = new List<Matrix4x4> { Matrix4x4.TRS(moon, Quaternion.identity, Vector3.one * moonRadius * 2f) };
        var maria = new List<Matrix4x4>();
        Quaternion facing = Quaternion.LookRotation(-moonDir);
        var spots = new[] { new Vector3(-0.35f, 0.3f, 0.5f), new Vector3(0.2f, 0.42f, 0.42f), new Vector3(0.05f, -0.1f, 0.62f),
            new Vector3(-0.5f, -0.25f, 0.34f), new Vector3(0.45f, -0.05f, 0.42f), new Vector3(-0.15f, 0.62f, 0.26f) };
        for (int i = 0; i < spots.Length; i++)
        {
            Vector3 normal = (facing * spots[i]).normalized;
            float size = moonRadius * (0.42f + 0.09f * (i % 3));
            maria.Add(Matrix4x4.TRS(moon + normal * moonRadius * 0.975f, Quaternion.LookRotation(normal), new Vector3(size, size * 0.8f, moonRadius * 0.06f)));
        }
        Merged("Moon", PrimitiveType.Sphere, moonParts, MoonGrey, false).shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        Merged("Moon Maria", PrimitiveType.Sphere, maria, MoonMare, false).shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        // The ring station: 420 m out on the other side, tilted so the ring reads as an ellipse
        Vector3 stationDir = (Quaternion.Euler(0f, -75f, 0f) * away * 0.97f + Vector3.up * 0.2f).normalized;
        stationDirection = stationDir;
        var station = new GameObject("Distant Ring Station").AddComponent<SetDressing>();
        station.transform.SetParent(transform, false);
        station.transform.SetPositionAndRotation(centre + stationDir * 420f, Quaternion.LookRotation(stationDir) * Quaternion.Euler(62f, 0f, 18f));
        Matrix4x4 local = station.transform.localToWorldMatrix;
        Matrix4x4 L(Vector3 p, Quaternion q, Vector3 s) => local * Matrix4x4.TRS(p, q, s);

        const float ringRadius = 30f;
        const int segments = 36;
        var ring = new List<Matrix4x4>();
        var windows = new List<Matrix4x4>();
        float segLength = 2f * Mathf.PI * ringRadius / segments + 0.2f;
        for (int i = 0; i < segments; i++)
        {
            Quaternion q = Quaternion.Euler(0f, i * 360f / segments, 0f);
            ring.Add(L(q * new Vector3(0f, 0f, ringRadius), q, new Vector3(segLength, 2.4f, 3.2f)));
            if (i % 2 == 0) windows.Add(L(q * new Vector3(0f, 0f, ringRadius + 1.62f), q, new Vector3(segLength * 0.7f, 0.5f, 0.1f)));
        }
        var frame = new List<Matrix4x4>();
        for (int i = 0; i < 4; i++)
        {
            Quaternion q = Quaternion.Euler(0f, i * 90f + 45f, 0f);
            frame.Add(L(q * new Vector3(0f, 0f, ringRadius * 0.5f), q, new Vector3(0.9f, 0.9f, ringRadius)));
        }
        var hub = new List<Matrix4x4> { L(Vector3.zero, Quaternion.identity, new Vector3(9f, 7f, 9f)) };
        var wings = new List<Matrix4x4>();
        for (int side = -1; side <= 1; side += 2)
        {
            frame.Add(L(new Vector3(0f, side * 9f, 0f), Quaternion.identity, new Vector3(0.6f, 6f, 0.6f)));
            wings.Add(L(new Vector3(0f, side * 14f, 0f), Quaternion.identity, new Vector3(22f, 0.2f, 7f)));
        }
        station.Merged("Station Ring", PrimitiveType.Cube, ring, Hull, false);
        station.Merged("Station Frame", PrimitiveType.Cube, frame, Frame, false);
        station.Merged("Station Hub", PrimitiveType.Cylinder, hub, HullDark, false);
        station.Merged("Station Solar", PrimitiveType.Cube, wings, Solar, false);
        station.Merged("Station Windows", PrimitiveType.Cube, windows, WorkLight, true);
        foreach (Renderer r in station.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        for (int i = 0; i < 4; i++)
        {
            Vector3 at = station.transform.TransformPoint(Quaternion.Euler(0f, i * 90f, 0f) * new Vector3(0f, 1.6f, ringRadius));
            Color color = i % 2 == 0 ? Red : WorkLight;
            station.Blink(station.Part("Station Beacon", PrimitiveType.Sphere, at, Quaternion.identity, Vector3.one * 1.6f, color, lit: true), color, 2.2f, i * 0.25f);
        }
        station.gameObject.AddComponent<Spin>();
    }

    // Swings slowly from side to side about the world's up, as a dish tracking across the sky (still with reduced motion)
    private sealed class Sweep : MonoBehaviour
    {
        public float degrees = 24f, period = 70f;
        private Quaternion rest;
        private float phase;

        private void Start()
        {
            rest = transform.rotation;
            phase = 0f;
        }

        private void LateUpdate()
        {
            if (GameSettings.ReducedMotion) return;
            transform.rotation = Quaternion.AngleAxis(Mathf.Sin(Time.time * 6.283f / period + phase) * degrees, Vector3.up) * rest;
        }
    }

    // Turns the distant station and the command hologram about their own axis (still with reduced motion)
    private sealed class Spin : MonoBehaviour
    {
        public float speed = 1.2f;

        private void LateUpdate()
        {
            if (!GameSettings.ReducedMotion) transform.Rotate(0f, speed * Time.deltaTime, 0f, Space.Self);
        }
    }
}
