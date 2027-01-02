using UnityEngine;

// Where a hit came from, level round the drone in the world's directions, in the one byte a Player sends (0: nowhere in
// particular). For looks only (HoverVisuals.Jolt).
public static class HitDirection
{
    private const int Steps = 255;

    public static byte Pack(Vector3 from)
    {
        if (from.x * from.x + from.z * from.z < 0.0001f) return 0;
        float turn = Mathf.Repeat(Mathf.Atan2(from.x, from.z) / (2f * Mathf.PI), 1f);
        return (byte)(1 + Mathf.RoundToInt(turn * Steps) % Steps);
    }

    public static bool Unpack(byte packed, out Vector3 from)
    {
        float angle = (packed - 1) * 2f * Mathf.PI / Steps;
        from = packed == 0 ? Vector3.zero : new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
        return packed != 0;
    }
}
