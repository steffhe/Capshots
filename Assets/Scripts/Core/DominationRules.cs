using System;
using System.Collections.Generic;
using UnityEngine;

// Domination's rules: how a capture point's progress moves, who owns it, the score each point earns
// and where to look for the points on a map that hasn't placed any. Manager.Domination.cs runs them on the
// host (the capture ten times a second, the score once a second); they are here so the EditMode tests can check them.
public static class DominationRules
{
    public const int MaxPoints = 3;
    // Progress runs from -FullCapture (team 1 owns it) to +FullCapture (team 0 owns it)
    public const int FullCapture = 100;
    // Per second for one drone on the point: 5 s from neutral, 10 s to flip an owned point
    public const int CaptureRate = 20;
    // Each extra drone (up to this many in all) adds half the rate again
    public const int MaxCapturers = 3;
    // The team score a match is won at, when it is won on score
    public const int ScoreToWin = 200;
    // Capture radius for points a map doesn't place itself (ObjectiveMarker has its own)
    public const float DefaultRadius = 4f;
    public const int Neutral = -1;

    // How often a second the host moves the capture (every 4 ticks at 40 Hz): CaptureRate and its
    // half-steps divide into it exactly, so the progress stays whole
    public const int CaptureStepsPerSecond = 10;

    // Progress after one step (1 / stepsPerSecond of a second) with these many living drones of each
    // team on the point. A point with both teams on it (contested) or nobody on it keeps its progress.
    public static int Step(int progress, int blueOnPoint, int redOnPoint, int stepsPerSecond = 1)
    {
        if ((blueOnPoint > 0) == (redOnPoint > 0)) return progress;
        int count = Math.Min(Math.Max(blueOnPoint, redOnPoint), MaxCapturers);
        int rate = (CaptureRate + (count - 1) * CaptureRate / 2) / Math.Max(1, stepsPerSecond);
        int next = progress + (blueOnPoint > 0 ? rate : -rate);
        return Math.Max(-FullCapture, Math.Min(FullCapture, next));
    }

    // The owner (0, 1 or Neutral) after progress moved: full progress takes it, and an owned point
    // turns neutral once the other team has pushed it back to the middle
    public static int Owner(int previousOwner, int progress)
    {
        if (progress >= FullCapture) return 0;
        if (progress <= -FullCapture) return 1;
        if (previousOwner == 0 && progress <= 0) return Neutral;
        if (previousOwner == 1 && progress >= 0) return Neutral;
        return previousOwner;
    }

    // Score one second earns a team: a point for each point it owns
    public static int ScorePerSecond(IReadOnlyList<int> owners, int team)
    {
        int score = 0;
        for (int i = 0; i < owners.Count; i++) if (owners[i] == team) score++;
        return score;
    }

    // Which team, if any, is on a point: 0, 1, Neutral (nobody) or 2 (contested)
    public static int Presence(int blueOnPoint, int redOnPoint)
    {
        if (blueOnPoint > 0 && redOnPoint > 0) return 2;
        if (blueOnPoint > 0) return 0;
        if (redOnPoint > 0) return 1;
        return Neutral;
    }

    public static string Letter(int point) => ((char)('A' + point)).ToString();

    // A map that places no points lays them along the line between its two spawns farthest apart:
    // A, B and C this far along it (so they sit in the open between the sides, not on the spawns)
    public static readonly float[] LineStops = { 0.2f, 0.5f, 0.8f };

    // The two spawns farthest apart (false with fewer than two)
    public static bool FarthestPair(IReadOnlyList<Vector3> spawns, out int a, out int c)
    {
        a = 0;
        c = 0;
        if (spawns == null || spawns.Count < 2) return false;
        c = 1;
        float far = -1f;
        for (int i = 0; i < spawns.Count; i++)
        {
            for (int j = i + 1; j < spawns.Count; j++)
            {
                float d = (spawns[i] - spawns[j]).sqrMagnitude;
                if (d > far) { far = d; a = i; c = j; }
            }
        }
        return true;
    }

    // Where to try round a spot, nearest first: the spot itself, then rings of eight, step apart
    public static List<Vector3> SearchOffsets(float step, int rings)
    {
        List<Vector3> offsets = new List<Vector3> { Vector3.zero };
        for (int ring = 1; ring <= rings; ring++)
        {
            for (int k = 0; k < 8; k++)
            {
                float angle = (k + (ring % 2) * 0.5f) * Mathf.PI / 4f;
                offsets.Add(new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (ring * step));
            }
        }
        return offsets;
    }

    // Three spawn points, the fallback for a stop with no clear floor near it: A and C as far apart
    // as possible, B the one nearest the middle of the two. Returns indices into spawns (fewer when
    // there are fewer spawns).
    public static int[] PickFromSpawns(IReadOnlyList<Vector3> spawns)
    {
        if (spawns == null || spawns.Count == 0) return new int[0];
        if (spawns.Count == 1) return new[] { 0 };
        FarthestPair(spawns, out int a, out int c);
        if (spawns.Count == 2) return new[] { a, c };
        Vector3 middle = (spawns[a] + spawns[c]) * 0.5f;
        int b = -1;
        float near = float.MaxValue;
        for (int i = 0; i < spawns.Count; i++)
        {
            if (i == a || i == c) continue;
            float d = (spawns[i] - middle).sqrMagnitude;
            if (d < near) { near = d; b = i; }
        }
        return new[] { a, b, c };
    }
}
