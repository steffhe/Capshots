using UnityEngine;

// The arithmetic behind the combat HUD (HudFeedback, FeedbackUI, Manager.ScoreStrip), kept apart from
// the UI so the EditMode tests can check it: the safe width on very wide screens and the safe area on
// phones, the touch layout's clusters and top buttons, the minimap's radar, the energy meter's
// segments, health states, who the score strip compares you with, and how combat feedback is merged
// (which hit marker a frame's hits make, which damage chevrons share a direction, when the kill sound's
// fallback plays).
public static class HudRules
{
    // Resolve high landings such as Orbit's 7.38 m command deck within the usual 3 m band.
    public static float DeckHeight(int deck, float candidate, float area, ref float bestArea, float current)
    {
        if (Mathf.RoundToInt(candidate / 3f) != deck || area <= bestArea) return current;
        bestArea = area;
        return candidate;
    }

    public static bool AdjacentTread(Vector3 delta, Vector3 size, Vector3 next)
    {
        return size.x >= 1.2f && size.z >= .15f && size.z <= .8f &&
            Mathf.Abs(size.x - next.x) < .08f && Mathf.Abs(size.z - next.z) < .08f &&
            Mathf.Abs(delta.x) < .08f && Mathf.Abs(Mathf.Abs(delta.z) - size.z) < .09f &&
            delta.y >= .07f && delta.y <= .36f;
    }

    #region Facility tactical map

    public enum FacilityDeck { Lower, Ground, Upper }

    // Schematic elevation bands: tunnels at -4 m, ground, raised walkway at 2.5 m, Hub at 5 m.
    public static FacilityDeck DeckAt(float y) => y < -1.5f ? FacilityDeck.Lower
        : y >= 2.0f ? FacilityDeck.Upper : FacilityDeck.Ground;

    public static string DeckName(FacilityDeck deck) => deck == FacilityDeck.Lower ? "LOWER"
        : deck == FacilityDeck.Upper ? "UPPER" : "GROUND";

    // Containment 09's sectors and the doors between them (sector a, sector b, door id): the routes the
    // facility map's guidance follows and what a squad can walk to
    public static readonly string[] FacilitySectors = { "landing", "workshop", "crew", "hub", "labs", "reactor", "biodome", "cargo", "observatory", "vault" };
    public static readonly int[,] FacilityRoutes =
    {
        { 0, 1, 1 }, { 0, 2, 2 }, { 1, 3, 3 }, { 2, 3, 3 }, { 3, 4, 4 }, { 3, 5, 5 }, { 4, 6, 6 }, { 5, 7, 7 },
        { 6, 8, 8 }, { 7, 8, 13 }, { 3, 8, 12 }, { 1, 4, 10 }, { 2, 5, 11 }, { 8, 9, 9 }
    };
    // The sector each door leads into (0: a tunnel door, which is its own way in)
    private static readonly int[] doorSectors = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 0, 0, 8, 8 };

    // Sectors the squad can walk to from the Landing Bay through open doors, one bit per FacilitySectors index
    public static int FacilityReachable(ushort doors)
    {
        int reached = 1;
        for (bool grew = true; grew;)
        {
            grew = false;
            for (int i = 0; i < FacilityRoutes.GetLength(0); i++)
            {
                int a = 1 << FacilityRoutes[i, 0], b = 1 << FacilityRoutes[i, 1];
                if (!CoopRules.IsDoorOpen(doors, FacilityRoutes[i, 2]) || ((reached & a) != 0) == ((reached & b) != 0)) continue;
                reached |= a | b;
                grew = true;
            }
        }
        return reached;
    }

    // What lies behind a door can be used once that door is open, or once the squad can walk into its
    // sector another way (Engineering through the Hub, the Observatory through a side gate)
    public static bool FacilityRoomOpen(int door, ushort doors)
    {
        if (CoopRules.IsDoorOpen(doors, door)) return true;
        int sector = door > 0 && door < doorSectors.Length ? doorSectors[door] : 0;
        return sector > 0 && (FacilityReachable(doors) & (1 << sector)) != 0;
    }

    public static bool FacilitySectorUnlocked(string sector, ushort doors)
    {
        int index = System.Array.IndexOf(FacilitySectors, sector);
        if (index > 0 && (FacilityReachable(doors) & (1 << index)) != 0) return true;
        switch (sector)
        {
            case "landing": return true;
            case "workshop": return CoopRules.IsDoorOpen(doors, 1);
            case "crew": return CoopRules.IsDoorOpen(doors, 2);
            case "hub": return CoopRules.IsDoorOpen(doors, 3);
            case "labs": return CoopRules.IsDoorOpen(doors, 4) || CoopRules.IsDoorOpen(doors, 10);
            case "reactor": return CoopRules.IsDoorOpen(doors, 5) || CoopRules.IsDoorOpen(doors, 11);
            case "biodome": return CoopRules.IsDoorOpen(doors, 6);
            case "cargo": return CoopRules.IsDoorOpen(doors, 7);
            case "observatory": return CoopRules.IsDoorOpen(doors, 8) || CoopRules.IsDoorOpen(doors, 12) || CoopRules.IsDoorOpen(doors, 13);
            case "vault": return CoopRules.IsDoorOpen(doors, 9);
            default: return false;
        }
    }

    #endregion

    #region Safe width

    // The HUD keeps to a centred area no wider than this (width / height), so on an ultrawide screen
    // the health and weapon readouts stay near the crosshair instead of in the far corners. 2.0 lets
    // 16:9 and 16:10 use the full width and brings 21:9 in by about 7% on each side.
    public const float MaxHudAspect = 2f;

    // How far in from each side the HUD sits, in canvas units, for a canvas this size: 0 unless the
    // canvas is wider than maxAspect allows
    public static float SafeInset(float width, float height, float maxAspect = MaxHudAspect)
    {
        if (width <= 0f || height <= 0f || maxAspect <= 0f) return 0f;
        float allowed = height * maxAspect;
        return width > allowed ? (width - allowed) * 0.5f : 0f;
    }

    // How far in from each edge the HUD sits, in canvas units: the ultrawide inset at the sides, and
    // wherever the screen's safe area (a phone's notch or rounded corners, in pixels) cuts in further
    public static void EdgeInsets(float canvasWidth, float canvasHeight, float screenWidth, float screenHeight, Rect safe,
        out float left, out float right, out float bottom, out float top)
    {
        float side = SafeInset(canvasWidth, canvasHeight);
        left = right = side;
        bottom = top = 0f;
        if (screenWidth <= 0f || screenHeight <= 0f) return;
        float sx = canvasWidth / screenWidth, sy = canvasHeight / screenHeight;
        left = Mathf.Max(side, safe.xMin * sx);
        right = Mathf.Max(side, (screenWidth - safe.xMax) * sx);
        bottom = Mathf.Max(0f, safe.yMin * sy);
        top = Mathf.Max(0f, (screenHeight - safe.yMax) * sy);
    }

    #endregion

    #region Touch layout

    // Touch positions and hit testing share the same screen-pixel safe rectangle.
    public static Vector2 TouchCenter(Rect safe, Vector2 anchor, Vector2 offset, float unit, float radius)
    {
        Vector2 point = safe.min + Vector2.Scale(safe.size, anchor) + offset * unit;
        float x = Mathf.Min(radius * unit, safe.width * 0.5f);
        float y = Mathf.Min(radius * unit, safe.height * 0.5f);
        return new Vector2(Mathf.Clamp(point.x, safe.xMin + x, safe.xMax - x),
            Mathf.Clamp(point.y, safe.yMin + y, safe.yMax - y));
    }

    public static float TouchDensity(float safeWidth, float safeHeight)
        => safeHeight <= 0f ? 1f : Mathf.Clamp(safeWidth / safeHeight / 1.6f, 0.7f, 1f);

    public static float TouchSideHudScale(float width, float height)
        => Mathf.Clamp(Mathf.Min(width * 0.25f / 360f, height / 900f), 0.35f, 0.85f);

    // With the on-screen controls the HUD's clusters shrink a little, and the weapon cluster moves to
    // the bottom centre, clear of the fire, jump and crouch buttons in the bottom-right corner
    public const float TouchClusterScale = 0.85f;

    public static float ClusterScale(float setting, bool touch)
    {
        return touch ? setting * TouchClusterScale : setting;
    }

    // Half the score strip's widest span plus a touch button's radius and a gap: how far either side of
    // the top centre the touch pause and scoreboard buttons sit so they never cover the strip
    public static float TopButtonOffset(float clockWidth, float sideWidth, float buttonRadius, float gap)
    {
        return clockWidth * 0.5f + sideWidth + buttonRadius + gap;
    }

    #endregion

    #region Energy meter

    // At most this many segments are drawn; a form with more shots to a cell gets a smooth bar
    public const int MaxEnergySegments = 12;

    // How many segments the meter shows for a form: one per shot in a full cell, or 0 for a smooth
    // bar when that would be more than maxSegments (the machine gun's 29) or there's no cost
    public static int EnergySegments(float maxEnergy, float costPerShot, int maxSegments = MaxEnergySegments)
    {
        int shots = GunEnergy.ShotsLeft(maxEnergy, costPerShot);
        if (costPerShot <= 0f || shots <= 0 || shots > maxSegments) return 0;
        return shots;
    }

    // How full segment 'index' (0 = leftmost) is, 0 to 1. A segment is one shot's worth of energy,
    // so the segment being refilled shows how close the next shot is.
    public static float SegmentFill(float energy, float costPerShot, int index)
    {
        if (costPerShot <= 0f) return 1f;
        return Mathf.Clamp01(energy / costPerShot - index);
    }

    #endregion

    #region Health

    public enum HealthState { Healthy, Low, Critical }

    // Thresholds as a share of full health: amber below 60%, red below 30%
    public const float LowHealth = 0.6f;
    public const float CriticalHealth = 0.3f;

    public static HealthState StateFor(float ratio)
    {
        if (ratio < CriticalHealth) return HealthState.Critical;
        if (ratio < LowHealth) return HealthState.Low;
        return HealthState.Healthy;
    }

    #endregion

    #region Score strip

    // Free for all: who the strip compares you with. While you lead outright it's the runner-up
    // ("2ND"), otherwise the leader (a tie at the top counts as someone else leading, so the strip
    // never claims a lead you don't have)
    public static string OpponentLabel(int mine, int bestOfOthers)
    {
        return mine > bestOfOthers ? "2ND" : "LEADER";
    }

    // Seconds as M:SS (scoreboard time on Domination points); negative counts as 0
    public static string ClockText(int seconds)
    {
        if (seconds < 0) seconds = 0;
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    // Gun Game: the step a player is on, counted from 1, for "2/5" (the last step is the unarmed snatch)
    public static int GunGameForm(int kills)
    {
        return GunGameRules.Unarmed(kills) ? GunGameRules.Steps : GunGameRules.StepFor(kills) + 1;
    }

    // Seconds to show on a countdown: rounded up, so it reads 1 until it's over, never below 0
    public static int CountdownSeconds(float remaining)
    {
        return remaining <= 0f ? 0 : Mathf.CeilToInt(remaining);
    }

    #endregion

    #region Minimap

    // Where something 'offset' away (world x, z) sits on a square radar 'half' units from its centre to
    // each edge, showing 'range' metres each way, turned so the way you face ('yaw', degrees) is up.
    // Further than the edge, it's pulled in along the same line to sit on the edge.
    public static Vector2 RadarPoint(Vector2 offset, float yaw, float range, float half, out bool atEdge)
    {
        float r = yaw * Mathf.Deg2Rad, cos = Mathf.Cos(r), sin = Mathf.Sin(r);
        Vector2 p = new Vector2(offset.x * cos - offset.y * sin, offset.x * sin + offset.y * cos);
        p *= range > 0f ? half / range : 0f;
        float reach = Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y));
        atEdge = reach > half;
        return atEdge ? p * (half / reach) : p;
    }

    #endregion

    // Find the nearest free marker center in the screen rectangle. Testing the Cartesian
    // product of obstacle edges also handles overlapping HUD panels and screen corners.
    // No allocations; the caller reuses its exclusions list and reserves prior markers.
    public static Vector2 ObjectiveMarkerPosition(Vector2 desired, Vector2 half, Vector2 screen,
        System.Collections.Generic.IReadOnlyList<Rect> exclusions)
    {
        Vector2 bound = Vector2.Max(Vector2.zero, screen * .5f - half - Vector2.one * 8f);
        Vector2 clamped = new Vector2(Mathf.Clamp(desired.x, -bound.x, bound.x), Mathf.Clamp(desired.y, -bound.y, bound.y));
        bool Free(Vector2 p)
        {
            for (int i = 0; i < exclusions.Count; i++)
            {
                Rect r = exclusions[i];
                if (p.x + half.x > r.xMin && p.x - half.x < r.xMax &&
                    p.y + half.y > r.yMin && p.y - half.y < r.yMax) return false;
            }
            return true;
        }
        if (Free(clamped)) return clamped;
        float Coordinate(int i, bool x)
        {
            float limit = x ? bound.x : bound.y;
            if (i == 0) return x ? clamped.x : clamped.y;
            if (i == 1) return -limit;
            if (i == 2) return limit;
            Rect r = exclusions[(i - 3) / 2];
            bool lower = (i - 3) % 2 == 0;
            float v = x ? (lower ? r.xMin - half.x - 1f : r.xMax + half.x + 1f)
                : (lower ? r.yMin - half.y - 1f : r.yMax + half.y + 1f);
            return Mathf.Clamp(v, -limit, limit);
        }
        Vector2 best = clamped;
        float cost = float.PositiveInfinity;
        int count = 3 + 2 * exclusions.Count;
        for (int x = 0; x < count; x++)
            for (int y = 0; y < count; y++)
            {
                Vector2 p = new Vector2(Coordinate(x, true), Coordinate(y, false));
                float d = (p - clamped).sqrMagnitude;
                if (d >= cost || !Free(p)) continue;
                best = p; cost = d;
            }
        // If the entire screen is reserved (e.g. unusually large touch UI), retain the marker.
        return best;
    }

    #region Combat feedback

    // The hit marker's tiers, weakest first: a spawn shield (the hit did nothing), a hit, a head hit,
    // a kill, a cap shot kill
    public enum HitTier { Shield, Hit, Head, Kill, CapshotKill }

    // The one marker for everything the host confirmed in a frame: the strongest thing that happened
    public static HitTier TierFor(bool hit, bool head, bool kill, bool capshotKill)
    {
        if (capshotKill) return HitTier.CapshotKill;
        if (kill) return HitTier.Kill;
        if (head) return HitTier.Head;
        return hit ? HitTier.Hit : HitTier.Shield;
    }

    // In normalised screen coordinates [-1, 1], only the outer 10% on each side can tint.
    public static float DamageEdgeOpacity(Vector2 position)
    {
        float edge = Mathf.Max(Mathf.Abs(position.x), Mathf.Abs(position.y));
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.8f, 1f, edge));
    }

    // Whether two damage directions (degrees) are close enough to share one chevron
    public static bool SameDirection(float angleA, float angleB, float within)
    {
        return Mathf.Abs(Mathf.DeltaAngle(angleA, angleB)) < within;
    }

    // How strongly a hit from 'bearing' (degrees clockwise from where the player faces) lights the
    // screen's left (x), right (y) and bottom (z, behind) edges, 0 to 1 each. A hit from straight
    // ahead lights none: its arc and the attacker are already in view.
    public static Vector3 DamageSides(float bearing)
    {
        float radians = bearing * Mathf.Deg2Rad;
        float side = Mathf.Sin(radians);
        return new Vector3(Mathf.Max(0f, -side), Mathf.Max(0f, side), Mathf.Max(0f, -Mathf.Cos(radians)));
    }

    // The kill sound normally comes with the host's hit confirmation. The kill feed plays it instead
    // only when that confirmation can't have arrived (the shooter's body is gone) and no kill sound
    // has just played, so a kill is never silent and never heard twice.
    public const float KillSoundGap = 0.3f;

    public static bool KillSoundFallback(bool shooterBodyGone, float secondsSinceKillSound)
    {
        return shooterBodyGone && secondsSinceKillSound > KillSoundGap;
    }

    #endregion

    // Touch form picker, clockwise from the top. Release near the origin to cancel.
    public static int WheelSlot(Vector2 delta)
    {
        if (delta.sqrMagnitude < 48f * 48f) return -1;
        if (Mathf.Abs(delta.x) > Mathf.Abs(delta.y)) return delta.x > 0f ? 1 : 3;
        return delta.y > 0f ? 0 : 2;
    }
}
