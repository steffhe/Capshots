using System.Collections.Generic;
using UnityEngine;

// The shapes of a floating hand, as plain vertex lists: a low rounded palm with a dark dish in it, chunky bevelled
// fingers with dark round joints, a glowing strip over the knuckles and a glowing ring on the heel.
// Each vertex is in the space of the one bone that moves it (HandRig), so a skinned mesh needs no bind poses. DroneHand turns them into shared meshes.
public static class HandShape
{
    public enum Part { Shell, Dark, Strip }

    public sealed class Data
    {
        public readonly List<Vector3> vertices = new List<Vector3>();
        public readonly List<Vector3> normals = new List<Vector3>();
        public readonly List<Vector2> uvs = new List<Vector2>();
        public readonly List<int> triangles = new List<int>();
        public readonly List<int> bones = new List<int>();
    }

    public const float DigitWidth = 0.0188f, DigitHeight = 0.0182f;
    // The back of the hand, measured from its middle: a low rounded shell rather than a ball
    private static readonly Vector3 back = new Vector3(0.06f, 0.036f, 0.049f);
    private const float BackRound = 2.5f;
    // Where the back of the hand ends at the front, and the palm's plane: y = PalmSlope * z - PalmDrop
    private const float Front = 0.04f, PalmDrop = 0.016f, PalmSlope = 0.36f;
    private static readonly Vector3 middle = new Vector3(0f, 0.006f, -0.006f);
    private static readonly Vector3 palmOut = new Vector3(0f, -1f, PalmSlope).normalized;
    // The pose whose ball the drone skins' patterns are laid on, like the old orb's
    public static readonly HandPose Fist = new HandPose(1f, 1f, 0f, 1.3f, 0.99f, 0f, 0f, 0.585f);

    // simple: fewer points, for a distant hand
    public static Data Build(Part part, bool left, bool simple)
    {
        Data data = new Data();
        if (part == Part.Shell)
        {
            AddPalm(data, simple, false);
            for (int finger = 0; finger < HandRig.Fingers; finger++)
            {
                float width = finger == HandRig.Fingers - 1 ? 0.94f : 1f;
                // The plates overlap at the joint, only a slim dark seam shows between them
                AddDigit(data, HandRig.Knuckle(finger), -0.008f, HandRig.KnuckleLength(finger) + 0.003f, width, width, simple);
                AddDigit(data, HandRig.Tip(finger), -0.004f, HandRig.TipLength(finger), 0.95f * width, 0.9f * width, simple);
            }
            AddDigit(data, HandRig.ThumbBase, -0.008f, HandRig.ThumbBaseLength + 0.003f, 1.04f, 1.04f, simple);
            AddDigit(data, HandRig.ThumbTip, -0.004f, HandRig.ThumbTipLength, 0.97f, 0.94f, simple);
        }
        else if (part == Part.Dark)
        {
            AddPalm(data, simple, true);
            for (int bone = 1; bone < HandRig.Bones; bone++) AddJoint(data, bone, simple);
        }
        else
        {
            AddStrip(data);
            AddHeelRing(data);
        }

        for (int i = 0; i < data.vertices.Count; i++)
        {
            data.vertices[i] *= HandRig.Scale;
            // Where the vertex is in the fist, as a direction: the skins' patterns run round it
            HandRig.Place(data.bones[i], Fist, false, out Vector3 at, out Quaternion turn);
            Vector3 p = at + turn * data.vertices[i];
            float u = data.uvs[i].x != 0f ? data.uvs[i].x : Mathf.Atan2(p.x, p.z) / (2f * Mathf.PI);
            float v = PatternStart + 0.25f + Mathf.Asin(Mathf.Clamp(p.y / Mathf.Max(0.001f, p.magnitude), -1f, 1f)) / (2f * Mathf.PI);
            data.uvs[i] = new Vector2(u, v);
        }
        if (left) Flip(data);
        return data;
    }

    // One still hand in this pose, in the palm's space
    public static Data Frozen(Part part, bool left, in HandPose pose)
    {
        Data data = Build(part, left, true);
        HandPose still = pose.At(Quaternion.identity, Vector3.zero);
        for (int i = 0; i < data.vertices.Count; i++)
        {
            HandRig.Place(data.bones[i], still, left, out Vector3 at, out Quaternion turn);
            data.vertices[i] = at + turn * data.vertices[i];
            data.normals[i] = turn * data.normals[i];
        }
        return data;
    }

    // Matches DroneBody's head, whose pattern the old orbs wore
    private const float PatternStart = 0.3f;

    // A left hand: mirrored points, wound the other way round so the outside still faces out
    private static void Flip(Data data)
    {
        for (int i = 0; i < data.vertices.Count; i++)
        {
            data.vertices[i] = HandRig.Mirror(data.vertices[i], true);
            data.normals[i] = HandRig.Mirror(data.normals[i], true);
        }
        for (int i = 0; i < data.triangles.Count; i += 3)
        {
            int swap = data.triangles[i + 1];
            data.triangles[i + 1] = data.triangles[i + 2];
            data.triangles[i + 2] = swap;
        }
    }

    // How far the palm's surface is from its middle this way: the low shell, cut off for the fingers in front and
    // along the palm underneath, with the edges rounded
    private static float PalmReach(Vector3 way)
    {
        float shell = Mathf.Pow(Mathf.Pow(Mathf.Abs(way.x) / back.x, BackRound) + Mathf.Pow(Mathf.Abs(way.y) / back.y, BackRound) +
            Mathf.Pow(Mathf.Abs(way.z) / back.z, BackRound), 1f / BackRound);
        float sum = Mathf.Pow(shell, 16f);
        Vector3 ahead = new Vector3(0f, -0.25f, 1f).normalized;
        float facing = Vector3.Dot(way, ahead);
        if (facing > 0.01f) sum += Mathf.Pow(facing / (Front - Vector3.Dot(middle, ahead)), 16f);
        float down = Vector3.Dot(way, palmOut);
        if (down > 0.01f) sum += Mathf.Pow(down / (PalmDepth - Vector3.Dot(middle, palmOut)), 16f);
        return Mathf.Pow(sum, -1f / 16f);
    }

    private static float PalmDepth => PalmDrop / Mathf.Sqrt(1f + PalmSlope * PalmSlope);

    private static void AddPalm(Data data, bool simple, bool dish)
    {
        int around = simple ? 14 : 28, rings = dish ? (simple ? 3 : 6) : (simple ? 7 : 14);
        // Round the palm's own axis, so the dish's rim is one clean ring
        Quaternion frame = Quaternion.LookRotation(palmOut, Vector3.up);
        float depth = PalmDepth - Vector3.Dot(middle, palmOut);
        int start = data.vertices.Count;
        for (int j = 0; j <= rings; j++)
        for (int i = 0; i <= around; i++)
        {
            float a = -Mathf.PI * (2f * i / around + 0.5f);
            Vector3 side = frame * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
            // The rim: a little inside where the flat palm meets the shell
            float reach = PalmReach((side + palmOut * 0.55f).normalized);
            float rim = Mathf.Atan2(reach * 0.72f, depth);
            float t = (float)j / rings;
            float polar = dish ? rim * t : Mathf.Lerp(rim, Mathf.PI, t);
            Vector3 way = palmOut * Mathf.Cos(polar) + side * Mathf.Sin(polar);
            Vector3 p = middle + way * PalmReach(way);
            if (dish) p -= palmOut * (0.0075f * Mathf.SmoothStep(0f, 1f, (1f - t) * 2.5f));
            data.vertices.Add(p);
            // The pattern's seam is at the back, where the ring starts and ends; elsewhere u comes from the direction
            data.uvs.Add(new Vector2(i == 0 ? -0.5f : i == around ? 0.5f : 0f, 0f));
            data.bones.Add(HandRig.Palm);
        }
        Stitch(data, start, around, rings, true);
    }

    // A chunky plate along +z: a rounded box whose ends are rounded too
    private static void AddDigit(Data data, int bone, float from, float to, float startWidth, float endWidth, bool simple)
    {
        int around = simple ? 8 : 16, rings = simple ? 5 : 9;
        int start = data.vertices.Count;
        for (int j = 0; j <= rings; j++)
        for (int i = 0; i <= around; i++)
        {
            // Rings bunched at the ends, where it rounds off
            float turn = Mathf.Lerp(-Mathf.PI * 0.5f, Mathf.PI * 0.5f, (float)j / rings);
            float z = Soft(Mathf.Sin(turn), 0.55f), size = Soft(Mathf.Max(0f, Mathf.Cos(turn)), 0.55f);
            float a = Mathf.PI * 2f * i / around, along = z * 0.5f + 0.5f;
            float width = Mathf.Lerp(startWidth, endWidth, along) * size;
            data.vertices.Add(new Vector3(Soft(Mathf.Cos(a), 0.82f) * DigitWidth * width, Soft(Mathf.Sin(a), 0.82f) * DigitHeight * width, Mathf.Lerp(from, to, along)));
            data.uvs.Add(Vector2.zero);
            data.bones.Add(bone);
        }
        Stitch(data, start, around, rings, true);
    }

    private static float Soft(float x, float power) => Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), power);

    private static void AddJoint(Data data, int bone, bool simple)
    {
        int around = simple ? 6 : 12, rings = simple ? 4 : 7;
        float radius = DigitHeight * 0.84f;
        int start = data.vertices.Count;
        for (int j = 0; j <= rings; j++)
        for (int i = 0; i <= around; i++)
        {
            float turn = Mathf.Lerp(-Mathf.PI * 0.5f, Mathf.PI * 0.5f, (float)j / rings), a = -Mathf.PI * 2f * i / around;
            data.vertices.Add(new Vector3(Mathf.Sin(turn), Mathf.Cos(turn) * Mathf.Cos(a), -Mathf.Cos(turn) * Mathf.Sin(a)) * radius);
            data.uvs.Add(Vector2.zero);
            data.bones.Add(bone);
        }
        Stitch(data, start, around, rings, true);
    }

    // The old orb's glowing band, now one narrow strip over the back of the knuckles
    private static void AddStrip(Data data)
    {
        const int steps = 16;
        const float middleZ = 0.014f, half = 0.0042f, raise = 0.0016f;
        int start = data.vertices.Count;
        for (int j = 0; j <= steps; j++)
        {
            float a = Mathf.Lerp(-64f, 64f, (float)j / steps) * Mathf.Deg2Rad;
            for (int i = 0; i <= 4; i++)
            {
                // Across: down into the shell on both sides, so its edges never float
                float z = middleZ + (i < 2 ? -half : i > 2 ? half : 0f);
                Vector3 outward = new Vector3(Mathf.Sin(a), Mathf.Cos(a), 0f);
                // Out to the shell at this z
                float room = 1f - Mathf.Pow(Mathf.Abs(z - middle.z) / back.z, BackRound);
                float ring = Mathf.Pow(room / (Mathf.Pow(Mathf.Abs(outward.x) / back.x, BackRound) + Mathf.Pow(outward.y / back.y, BackRound)), 1f / BackRound);
                data.vertices.Add(outward * (ring + (i == 0 || i == 4 ? -0.003f : raise)) + new Vector3(0f, middle.y, z));
                data.uvs.Add(Vector2.zero);
                data.bones.Add(HandRig.Palm);
            }
        }
        Stitch(data, start, 4, steps, false);
    }

    // A glowing ring on the heel of the hand, the side its own player sees
    private static void AddHeelRing(Data data)
    {
        const int around = 24;
        const float polar = 0.42f, half = 0.075f, raise = 0.0014f;
        Quaternion frame = Quaternion.LookRotation(new Vector3(0f, 0.42f, -1f), Vector3.up);
        int start = data.vertices.Count;
        for (int j = 0; j <= 4; j++)
        for (int i = 0; i <= around; i++)
        {
            float a = -Mathf.PI * 2f * i / around, tilt = polar + (j < 2 ? -half : j > 2 ? half : 0f);
            Vector3 way = frame * new Vector3(Mathf.Cos(a) * Mathf.Sin(tilt), Mathf.Sin(a) * Mathf.Sin(tilt), Mathf.Cos(tilt));
            data.vertices.Add(middle + way * (PalmReach(way) + (j == 0 || j == 4 ? -0.003f : raise)));
            data.uvs.Add(Vector2.zero);
            data.bones.Add(HandRig.Palm);
        }
        Stitch(data, start, around, 4, true);
    }

    // Joins a grid of (around + 1) points a ring into triangles facing out, and smooths its normals. closed: the
    // last point of a ring is the first one again, and both get the same normal.
    private static void Stitch(Data data, int start, int around, int rings, bool closed)
    {
        int stride = around + 1;
        var sum = new Vector3[(rings + 1) * stride];
        void Face(int a, int b, int c)
        {
            Vector3 n = Vector3.Cross(data.vertices[start + b] - data.vertices[start + a], data.vertices[start + c] - data.vertices[start + a]);
            if (n.sqrMagnitude < 1e-16f) return;
            // These triangles are so small that Unity would normalize their sums to zero
            n *= 1e6f;
            data.triangles.Add(start + a);
            data.triangles.Add(start + b);
            data.triangles.Add(start + c);
            sum[a] += n;
            sum[b] += n;
            sum[c] += n;
        }
        for (int j = 0; j < rings; j++)
        for (int i = 0; i < around; i++)
        {
            int a = j * stride + i, b = a + stride;
            Face(a, a + 1, b);
            Face(a + 1, b + 1, b);
        }
        for (int j = 0; j <= rings; j++)
        {
            if (!closed) continue;
            int first = j * stride;
            Vector3 whole = sum[first] + sum[first + around];
            // A pole is one point
            bool pole = (data.vertices[start + first] - data.vertices[start + first + around / 2]).sqrMagnitude < 1e-12f;
            if (pole) { whole = Vector3.zero; for (int i = 0; i <= around; i++) whole += sum[first + i]; }
            for (int i = 0; i <= around; i++) if (pole || i == 0 || i == around) sum[first + i] = whole;
        }
        foreach (Vector3 n in sum) data.normals.Add(n.normalized);
    }
}
