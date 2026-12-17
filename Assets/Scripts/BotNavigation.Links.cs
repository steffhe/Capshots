using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.AI;

// Jump links for the bots (host only, like the rest of BotNavigation). The runtime mesh only joins
// floors a drone can walk between, so a bot never used a ledge it could drop off, a step up it could
// jump or a short gap it could clear. Once the mesh is built, its outer edges are scanned a little
// at a time (a budget per tick, from Tick) and an off-mesh link is added where a standing body has
// room to:
// - drop down a ledge (up to MaxDrop), one way; both ways when the ledge is low enough to jump back
//   up (MaxJumpUp, well under the jump's 2.7 m apex)
// - jump a gap to floor at the same height (up to MaxGap), both ways.
// Links use the built-in Jump area. Only BotBrain's own paths may use them (FindPath with jumps);
// objective, spawn and Outbreak placement, and the infected, still ask for walking routes only.
// BotBrain jumps when it reaches a link start whose end is higher or across a gap (LinkNeedsJump).
// Launch pads marked BotLink (Test Site 07's and Downtown's tower pads, Orbit's centre pads) also get a link up and one back down.
// The link up is in its own area (3, unnamed), so a Golden Cap carrier, whom pads don't launch, plans without it.
public static partial class BotNavigation
{
    // Built-in navigation area 2 ("Jump")
    private const int JumpArea = 2;
    // Unnamed area 3: launch pads' links up
    private const int PadArea = 3;
    internal const int WalkMask = NavMesh.AllAreas & ~(1 << JumpArea) & ~(1 << PadArea);
    internal const int NoPadMask = NavMesh.AllAreas & ~(1 << PadArea);
    private const float MaxJumpUp = 1.8f;
    private const float MaxDrop = 8f;
    private const float MinDrop = 0.6f;
    private const float MaxGap = 4f;
    private const float EdgeSpacing = 1f;
    private const int MaxLinks = 400;
    private const double BudgetMs = 0.5;
    private static readonly float[] ProbeDistances = { 1f, 1.6f, 2.4f, 3.2f, MaxGap };

    private struct Link
    {
        public Vector3 start, end;
        public bool both, gap, pad;
    }

    private static readonly List<Link> links = new List<Link>();
    private static readonly List<NavMeshLinkInstance> linkHandles = new List<NavMeshLinkInstance>();
    private static NavMeshTriangulation triangulation;
    private static Dictionary<long, int> edgeUse;
    private static List<(int a, int b, int c)> outerEdges;
    private static int[] weld;
    private static int linkStage, linkCursor;
    private static readonly Stopwatch linkClock = new Stopwatch();

    public static int LinkCount => links.Count;

    private static void ClearLinks()
    {
        foreach (NavMeshLinkInstance handle in linkHandles) if (NavMesh.IsLinkValid(handle)) NavMesh.RemoveLink(handle);
        linkHandles.Clear();
        links.Clear();
        triangulation = default;
        edgeUse = null;
        outerEdges = null;
        weld = null;
        linkStage = linkCursor = 0;
    }

    // One budgeted slice of the scan. Stages: 0 triangulate and weld, 1 count edge uses, 2 keep the
    // outer edges, 3 probe them, 4 done.
    private static void GenerateLinksStep()
    {
        if (linkStage >= 4 || !Ready || data == null) return;
        linkClock.Restart();
        if (linkStage == 0)
        {
            AddPadLinks();
            triangulation = NavMesh.CalculateTriangulation();
            Vector3[] vertices = triangulation.vertices;
            // Tiles repeat their border vertices: merge copies so tile seams aren't taken for edges
            weld = new int[vertices.Length];
            var byPosition = new Dictionary<Vector3Int, int>(vertices.Length);
            for (int i = 0; i < vertices.Length; i++)
            {
                Vector3Int key = Vector3Int.RoundToInt(vertices[i] * 20f);
                if (!byPosition.TryGetValue(key, out int first)) byPosition[key] = first = i;
                weld[i] = first;
            }
            edgeUse = new Dictionary<long, int>(triangulation.indices.Length);
            linkStage = 1;
            linkCursor = 0;
            return;
        }
        int[] indices = triangulation.indices;
        if (linkStage == 1)
        {
            for (; linkCursor < indices.Length && !OverBudget(); linkCursor += 3)
                for (int e = 0; e < 3; e++)
                {
                    long key = EdgeKey(weld[indices[linkCursor + e]], weld[indices[linkCursor + (e + 1) % 3]]);
                    edgeUse[key] = edgeUse.TryGetValue(key, out int n) ? n + 1 : 1;
                }
            if (linkCursor >= indices.Length) { linkStage = 2; linkCursor = 0; outerEdges = new List<(int, int, int)>(); }
            return;
        }
        if (linkStage == 2)
        {
            for (; linkCursor < indices.Length && !OverBudget(); linkCursor += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = weld[indices[linkCursor + e]], b = weld[indices[linkCursor + (e + 1) % 3]];
                    if (edgeUse[EdgeKey(a, b)] == 1) outerEdges.Add((a, b, weld[indices[linkCursor + (e + 2) % 3]]));
                }
            if (linkCursor >= indices.Length) { linkStage = 3; linkCursor = 0; edgeUse = null; }
            return;
        }
        Vector3[] vertex = triangulation.vertices;
        for (; linkCursor < outerEdges.Count && links.Count < MaxLinks && !OverBudget(); linkCursor++)
        {
            (int a, int b, int c) = outerEdges[linkCursor];
            Vector3 from = vertex[a], to = vertex[b];
            Vector3 along = to - from;
            along.y = 0f;
            float length = along.magnitude;
            if (length < 0.4f) continue;
            Vector3 outward = new Vector3(along.z, 0f, -along.x) / length;
            Vector3 inside = vertex[c] - from;
            if (outward.x * inside.x + outward.z * inside.z > 0f) outward = -outward;
            int samples = Mathf.Max(1, Mathf.FloorToInt(length / EdgeSpacing));
            for (int s = 0; s < samples; s++)
                TryLinkFrom(Vector3.Lerp(from, to, (s + 0.5f) / samples), outward);
        }
        if (linkCursor >= outerEdges.Count || links.Count >= MaxLinks)
        {
            linkStage = 4;
            outerEdges = null;
            weld = null;
            triangulation = default;
        }
    }

    private static bool OverBudget() => linkClock.Elapsed.TotalMilliseconds > BudgetMs;

    private static long EdgeKey(int a, int b) => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

    // From a point on the mesh's outer edge, look outwards for the first floor beyond it
    private static void TryLinkFrom(Vector3 edge, Vector3 outward)
    {
        var filter = new NavMeshQueryFilter { agentTypeID = agentTypeId, areaMask = NavMesh.AllAreas };
        // The same floor carries on just past the edge: a seam inside the mesh, not a ledge
        if (NavMesh.SamplePosition(edge + outward * 0.5f, out NavMeshHit same, 0.25f, filter) &&
            Mathf.Abs(same.position.y - edge.y) < 0.3f) return;
        bool clearBelow = true;
        foreach (float distance in ProbeDistances)
        {
            Vector3 probe = edge + outward * distance;
            if (!Physics.Raycast(new Vector3(probe.x, edge.y + 1.2f, probe.z), Vector3.down, out RaycastHit hit,
                    MaxDrop + 1.7f, Player.WorldMask, QueryTriggerInteraction.Ignore))
                continue;
            float rise = hit.point.y - edge.y;
            // Something solid at about the edge's height or above (a wall, a crate): not a way off
            if (rise > -MinDrop && hit.normal.y < 0.7f) return;
            if (hit.normal.y < 0.7f) { clearBelow = false; continue; }
            if (!NavMesh.SamplePosition(hit.point, out NavMeshHit floor, 0.5f, filter) ||
                Mathf.Abs(floor.position.y - hit.point.y) > 0.4f)
            {
                if (rise > -MinDrop) return;
                if (rise > -3f) clearBelow = false;
                continue;
            }
            Vector3 end = floor.position;
            if (rise <= -MinDrop) AddDrop(edge, end);
            else if (rise < MinDrop && distance > 1.2f && clearBelow) AddGap(edge, end);
            return;
        }
    }

    private static void AddDrop(Vector3 top, Vector3 bottom)
    {
        float height = top.y - bottom.y;
        // Off the ledge at its own height, then straight down
        if (!ClearBodyTravel(top, new Vector3(bottom.x, top.y, bottom.z)) || !ClearFall(bottom, height)) return;
        // Back up: room to rise beside the ledge, then to move over it
        bool both = height <= MaxJumpUp && ClearFall(bottom, height + 0.6f) &&
                    ClearBodyTravel(new Vector3(bottom.x, top.y + 0.4f, bottom.z), top + Vector3.up * 0.4f);
        AddLink(new Link { start = top, end = bottom, both = both, gap = false }, both ? 2f : 1.2f);
    }

    private static void AddGap(Vector3 start, Vector3 end)
    {
        Vector3 lift = Vector3.up * 0.8f;
        if (!ClearBodyTravel(start + lift, end + lift) || !ClearBodyTravel(end + lift, start + lift)) return;
        AddLink(new Link { start = start, end = end, both = true, gap = true }, 2f);
    }

    // A standing body can move straight up from the floor by height
    private static bool ClearFall(Vector3 floor, float height)
    {
        const float radius = .49f;
        return !Physics.CapsuleCast(floor + Vector3.up * (AgentClimb + radius), floor + Vector3.up * (AgentHeight - radius),
            radius, Vector3.up, height, Player.WorldMask, QueryTriggerInteraction.Ignore);
    }

    // Launch pads marked for bots: a link from the pad to its landing (walked onto, the pad does the
    // rest) and one from just inside the landing's edge back down to the floor in front of it
    private static void AddPadLinks()
    {
        foreach (OutbreakLaunchPad pad in Object.FindObjectsByType<OutbreakLaunchPad>(FindObjectsSortMode.None))
        {
            if (!pad.BotLink) continue;
            Vector3 start = pad.transform.position, end = pad.Landing;
            Vector3 back = new Vector3(start.x - end.x, 0f, start.z - end.z);
            if (back.sqrMagnitude < .01f) continue;
            back.Normalize();
            AddLink(new Link { start = start, end = end, both = false, gap = false, pad = true }, 1.5f, PadArea);
            Vector3 edge = end + back * .3f, below = end + back * 2f;
            // Down onto whatever is under the edge (another deck, a stair landing level with this one, or
            // the pad's floor); cast from just above the landing so a ledge level with it isn't missed
            below.y = Physics.Raycast(new Vector3(below.x, end.y + .2f, below.z), Vector3.down, out RaycastHit floor, 40f, ~0, QueryTriggerInteraction.Ignore)
                ? floor.point.y : start.y;
            // Jumped, to clear a deck rail (Test Site 07's tower)
            AddLink(new Link { start = edge, end = below, both = false, gap = true }, 1.2f);
        }
    }

    private static void AddLink(Link link, float cost, int area = JumpArea)
    {
        foreach (Link other in links)
            if ((other.start - link.start).sqrMagnitude < 2.25f && (other.end - link.end).sqrMagnitude < 2.25f) return;
        var linkData = new NavMeshLinkData
        {
            startPosition = link.start,
            endPosition = link.end,
            width = 0f,
            costModifier = cost,
            bidirectional = link.both,
            area = area,
            agentTypeID = agentTypeId,
        };
        NavMeshLinkInstance handle = NavMesh.AddLink(linkData);
        if (!NavMesh.IsLinkValid(handle)) return;
        linkHandles.Add(handle);
        links.Add(link);
    }

    // A path going from one corner to the next along a link that needs a jump: up a ledge or over a gap
    public static bool LinkNeedsJump(Vector3 from, Vector3 to)
    {
        foreach (Link link in links)
        {
            bool forward = (link.start - from).sqrMagnitude < 0.36f && (link.end - to).sqrMagnitude < 0.36f;
            bool back = link.both && (link.end - from).sqrMagnitude < 0.36f && (link.start - to).sqrMagnitude < 0.36f;
            // A pad launches the bot by itself: walk onto it, don't jump
            if (forward || back) return !link.pad && (link.gap || to.y > from.y + AgentClimb);
        }
        return false;
    }
}
