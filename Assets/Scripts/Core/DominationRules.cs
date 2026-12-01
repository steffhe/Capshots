using System;
using System.Collections.Generic;
using UnityEngine;

// Domination's rules: how a capture point's progress moves, who owns it, the score each point earns
// and where the points go on a map that hasn't placed any. Manager.Domination.cs runs them on the
// host once a second; they are here so the EditMode tests can check them.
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

    // Progress after one second with these many living drones of each team on the point. A point
    // with both teams on it (contested) or nobody on it keeps its progress.
    public static int Step(int progress, int blueOnPoint, int redOnPoint)
    {
        if ((blueOnPoint > 0) == (redOnPoint > 0)) return progress;
        int count = Math.Min(Math.Max(blueOnPoint, redOnPoint), MaxCapturers);
        int rate = CaptureRate + (count - 1) * CaptureRate / 2;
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

    // Three points for a map that places none, picked from its spawn points: A and C as far apart
    // as possible, B the one nearest the middle of the two. Returns indices into spawns (fewer when
    // there are fewer spawns).
    public static int[] PickFromSpawns(IReadOnlyList<Vector3> spawns)
    {
        if (spawns == null || spawns.Count == 0) return new int[0];
        if (spawns.Count == 1) return new[] { 0 };
        int a = 0, c = 1;
        float far = -1f;
        for (int i = 0; i < spawns.Count; i++)
        {
            for (int j = i + 1; j < spawns.Count; j++)
            {
                float d = (spawns[i] - spawns[j]).sqrMagnitude;
                if (d > far) { far = d; a = i; c = j; }
            }
        }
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
