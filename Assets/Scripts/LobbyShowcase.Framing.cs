using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using System.Collections.Generic;

// Camera framing for the lobby hangar stage: measuring drones, fitting the formation and the
// Customize close-up into the visible region, and placing callsigns. Local presentation only.
public sealed partial class LobbyShowcase
{
    private void Measure(Slot slot)
    {
        slot.geometryRevision++;
        slot.fitValid = slot.bodyFitValid = slot.spacingValid = slot.weaponFitValid = false;
        slot.gunFitRadius = 0f;
        slot.gunFitCenter = Vector3.zero;
        System.Array.Clear(slot.weaponAimValid, 0, slot.weaponAimValid.Length);
        if (slot.avatar == null) return;
        slot.measuredScale = Mathf.Max(.01f, slot.targetScale);
        // Temporarily evaluate the standing pose, then restore the live pose before rendering.
        // Bounds are relative to the avatar origin and include the current cosmetic/formation scale.
        Quaternion rotation = slot.avatar.localRotation, bodyRot = slot.body.localRotation;
        Vector3 originalScale = slot.avatar.localScale;
        Vector3 bodyPos = slot.body.localPosition, bodyScale = slot.body.localScale;
        Vector3 headPos = slot.head.localPosition, headScale = slot.head.localScale;
        Quaternion headRot = slot.head.localRotation;
        Vector3 gunPos = slot.gun != null ? slot.gun.localPosition : Vector3.zero;
        Quaternion gunRot = slot.gun != null ? slot.gun.localRotation : Quaternion.identity;
        try
        {
            slot.avatar.localScale = Vector3.one * slot.measuredScale;
            slot.avatar.localRotation = avatarAngle;
            slot.body.localPosition = slot.bodyPosition;
            slot.body.localScale = slot.bodyScale;
            slot.body.localRotation = slot.bodyRotation;
            slot.head.localPosition = slot.headPosition;
            slot.head.localScale = slot.headScale;
            slot.head.localRotation = slot.headRotation;
            if (slot.gun != null)
            {
                slot.gun.localPosition = slot.gunPosition;
                slot.gun.localRotation = slot.gunRotation;
            }
            Bounds mountBounds = default;
            bool hasMountBounds = false;
            Vector3 gunPivot = slot.gun != null ? rig.InverseTransformPoint(slot.gun.position) - slot.avatar.localPosition : Vector3.zero;
            fitRenderers.Clear();
            slot.avatar.GetComponentsInChildren<Renderer>(true, fitRenderers);
            foreach (Renderer r in fitRenderers)
            {
                if (r == null || r.forceRenderingOff || !(r is MeshRenderer || r is SkinnedMeshRenderer) || (slot.shell != null && slot.shell.IsJetEffect(r))) continue;
                bool gunPart = slot.gun != null && r.transform.IsChildOf(slot.gun);
                if (!r.enabled && !gunPart) continue;
                bool visible = true;
                for (Transform t = r.transform; t != null && t != slot.avatar; t = t.parent)
                    if (!t.gameObject.activeSelf)
                    {
                        visible = false;
                        break;
                    }
                if (!visible) continue;
                // Companion pieces sample the animated mount in LateUpdate. Their old pose
                // must not influence a newly measured static framing volume.
                if ((slot.hands != null && r.transform.IsChildOf(slot.hands.transform)) ||
                    (slot.satellites != null && r.transform.IsChildOf(slot.satellites.transform))) continue;
                string n = r.name.ToLowerInvariant();
                if (n.Contains("flame") || n.Contains("spark") || n.Contains("glow") || n.Contains("flash")) continue;
                Bounds mesh = r.localBounds;
                Matrix4x4 matrix = rig.worldToLocalMatrix * r.localToWorldMatrix;
                Vector3 center = matrix.MultiplyPoint3x4(mesh.center) - slot.avatar.localPosition;
                Vector3 e = mesh.extents;
                Vector3 x = matrix.MultiplyVector(new Vector3(e.x, 0, 0)), y = matrix.MultiplyVector(new Vector3(0, e.y, 0)), z = matrix.MultiplyVector(new Vector3(0, 0, e.z));
                Vector3 ext = new Vector3(Mathf.Abs(x.x) + Mathf.Abs(y.x) + Mathf.Abs(z.x), Mathf.Abs(x.y) + Mathf.Abs(y.y) + Mathf.Abs(z.y), Mathf.Abs(x.z) + Mathf.Abs(y.z) + Mathf.Abs(z.z));
                Bounds b = new Bounds(center, ext * 2f);
                if (gunPart)
                {
                    // Bound the entire weapon about its mount: aim, recoil, and the hidden
                    // sniper barrel replaced by satellites all retain space. Add clearance
                    // for the floating hands and satellites independently of their live pose.
                    for (int corner = 0; corner < 8; corner++)
                    {
                        Vector3 local = mesh.center + Vector3.Scale(mesh.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                        Vector3 localPoint = slot.gun.InverseTransformPoint(r.transform.TransformPoint(local));
                        if (hasMountBounds)
                            mountBounds.Encapsulate(localPoint);
                        else
                        {
                            mountBounds = new Bounds(localPoint, Vector3.zero);
                            hasMountBounds = true;
                        }
                    }
                    continue;
                }
                if (slot.fitValid)
                    slot.fitBounds.Encapsulate(b);
                else
                {
                    slot.fitBounds = b;
                    slot.fitValid = true;
                }
            }
            slot.bodyFitValid = slot.fitValid;
            slot.bodyFitBounds = slot.fitBounds;
            if (slot.gun != null && hasMountBounds)
            {
                if (slot.hands != null && slot.hands.TryDisplayBounds(slot.gun, out Bounds hands)) mountBounds.Encapsulate(hands);
                if (slot.satellites != null && slot.satellites.TryDisplayBounds(slot.gun, out Bounds satellites)) mountBounds.Encapsulate(satellites);
                // Fit the limited aim arc instead of a full sphere around a long barrel.
                Matrix4x4 neutral = rig.worldToLocalMatrix * slot.gun.localToWorldMatrix;
                Vector3 mountScale = slot.gun.localScale;
                Quaternion mountRotation = slot.gun.localRotation;
                Matrix4x4 parentMatrix = rig.worldToLocalMatrix * slot.gun.parent.localToWorldMatrix;
                float reach = 0f;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 p = mountBounds.center + Vector3.Scale(mountBounds.extents, new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                    Vector3 neutralPoint = neutral.MultiplyPoint3x4(p) - slot.avatar.localPosition;
                    reach = Mathf.Max(reach, (neutralPoint - gunPivot).magnitude);
                    if (corner == 0)
                        slot.neutralWeaponBounds = new Bounds(neutralPoint, Vector3.zero);
                    else
                        slot.neutralWeaponBounds.Encapsulate(neutralPoint);
                    // Keep separate directional clusters. A single union box invents a
                    // far corner which no gun orientation can actually occupy.
                    for (int yaw = -55; yaw <= 55; yaw += 10)
                        for (int pitch = -45; pitch <= 35; pitch += 10)
                        {
                            Vector3 point = parentMatrix.MultiplyPoint3x4(slot.gun.localPosition + mountRotation * Quaternion.Euler(pitch, yaw, 0) * Vector3.Scale(mountScale, p)) - slot.avatar.localPosition;
                            int cluster = Mathf.Clamp((yaw + 55) / 40, 0, 2) * 3 + Mathf.Clamp((pitch + 45) / 30, 0, 2);
                            if (slot.weaponAimValid[cluster])
                                slot.weaponAimClusters[cluster].Encapsulate(point);
                            else
                            {
                                slot.weaponAimClusters[cluster] = new Bounds(point, Vector3.zero);
                                slot.weaponAimValid[cluster] = true;
                            }
                        }
                }
                for (int i = 0; i < slot.weaponAimClusters.Length; i++)
                {
                    if (!slot.weaponAimValid[i]) continue;
                    Bounds cluster = slot.weaponAimClusters[i];
                    cluster.Expand(2f * (reach * .18f + .015f));
                    slot.weaponAimClusters[i] = cluster;
                    if (slot.weaponFitValid)
                        slot.weaponFitBounds.Encapsulate(cluster);
                    else
                    {
                        slot.weaponFitBounds = cluster;
                        slot.weaponFitValid = true;
                    }
                }
                slot.gunFitRadius = reach;
                slot.gunFitCenter = gunPivot;
                if (slot.fitValid)
                    slot.fitBounds.Encapsulate(slot.weaponFitBounds);
                else
                {
                    slot.fitBounds = slot.weaponFitBounds;
                    slot.fitValid = true;
                }
            }
        }
        finally
        {
            slot.avatar.localScale = originalScale;
            slot.avatar.localRotation = rotation;
            slot.body.localPosition = bodyPos;
            slot.body.localScale = bodyScale;
            slot.body.localRotation = bodyRot;
            slot.head.localPosition = headPos;
            slot.head.localScale = headScale;
            slot.head.localRotation = headRot;
            if (slot.gun != null)
            {
                slot.gun.localPosition = gunPos;
                slot.gun.localRotation = gunRot;
            }
        }
    }

    // The squad only yaws a few degrees around its formation heading. Reserve a full
    // rotation envelope exclusively for the interactive customization preview.
    private Bounds MotionEnvelope(Slot slot, Bounds b, bool fullTurn, bool spacing = false)
    {
        if (fullTurn)
        {
            float radius = LobbyPresentationRules.SweptRadius(b.center.x, b.center.z, b.extents.x, b.extents.z);
            float fullRoll = .21f * Mathf.Max(Mathf.Abs(b.min.y), Mathf.Abs(b.max.y)) + .023f * radius;
            float fullRollY = .21f * radius + .023f * Mathf.Max(Mathf.Abs(b.min.y), Mathf.Abs(b.max.y));
            return new Bounds(new Vector3(0, b.center.y, 0), new Vector3(2 * (radius + fullRoll), b.size.y + 2 * fullRollY, 2 * (radius + fullRoll)));
        }
        float yaw = Mathf.Clamp(slot.home.x * 6f, -22f, 22f);
        float previousYaw = Mathf.Clamp(slot.displayHome.x * 6f, -22f, 22f);
        float lo = spacing ? -26f : Mathf.Min(0f, Mathf.Min(yaw, previousYaw)) - 4f;
        float hi = spacing ? 26f : Mathf.Max(0f, Mathf.Max(yaw, previousYaw)) + 4f;
        float minX = float.PositiveInfinity, maxX = float.NegativeInfinity, minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
        for (int i = 0; i < 4; i++)
        {
            float x = (i & 1) == 0 ? b.min.x : b.max.x, z = (i & 2) == 0 ? b.min.z : b.max.z;
            LobbyPresentationRules.YawRange(x, z, lo, hi, out float left, out float right);
            LobbyPresentationRules.YawRange(z, -x, lo, hi, out float near, out float far);
            minX = Mathf.Min(minX, left);
            maxX = Mathf.Max(maxX, right);
            minZ = Mathf.Min(minZ, near);
            maxZ = Mathf.Max(maxZ, far);
        }
        // The celebration rolls by up to twelve degrees; bound the displacement
        // from that roll rather than fitting the animated pose.
        float maxY = Mathf.Max(Mathf.Abs(b.min.y), Mathf.Abs(b.max.y));
        float maxXAbs = Mathf.Max(Mathf.Abs(minX), Mathf.Abs(maxX));
        float roll = .21f * maxY + .023f * maxXAbs;
        float rollY = .21f * maxXAbs + .023f * maxY;
        Bounds result = new Bounds();
        result.SetMinMax(new Vector3(minX - roll, b.min.y - rollY, minZ - roll), new Vector3(maxX + roll, b.max.y + rollY, maxZ + roll));
        return result;
    }

    private void CompactFormation()
    {
        if (view == null || !immersive || count <= 1)
        {
            formationCachedCount = -1;
            return;
        }
        Rect region = DisplayRegion;
        bool changed = formationCachedCount != count || formationCachedRows != rowsActive || formationCachedTilt != rowTilt || formationCachedAspect != view.aspect || formationCachedFov != view.fieldOfView || !formationCachedRegion.Equals(region) || formationCachedOrtho != view.orthographic;
        for (int k = 0; k < rowOffsets.Length; k++)
        {
            if (formationCachedOffsets[k] != rowOffsets[k]) changed = true;
            formationCachedOffsets[k] = rowOffsets[k];
        }
        for (int i = 0; i < count; i++)
        {
            Slot slot = slots[i];
            formationOrder[slot.formation] = slot;
            if (slot.actor < 0 && !rowsActive) slot.home.z = 1.10f;
            var key = new FitSnapshot { actor = slot.actor, geometryRevision = slot.geometryRevision, valid = slot.fitValid, departing = slot.departingAt >= 0f, bodyValid = slot.bodyFitValid, bodyBounds = slot.bodyFitBounds, weaponBounds = slot.weaponFitBounds, gunCenter = slot.gunFitCenter, gunRadius = slot.gunFitRadius, home = new Vector3(0, slot.home.y, slot.home.z) };
            if (!key.Same(formationKeys[slot.formation])) changed = true;
            formationKeys[slot.formation] = key;
            if (slot.actor >= 0 && slot.fitValid)
            {
                if (!slot.spacingValid)
                {
                    float left = .72f, right = .72f;
                    if (slot.bodyFitValid)
                    {
                        Bounds body = MotionEnvelope(slot, slot.bodyFitBounds, false, true);
                        left = Mathf.Max(left, -body.min.x);
                        right = Mathf.Max(right, body.max.x);
                    }
                    if (slot.gunFitRadius > 0f)
                    {
                        Bounds weapon = MotionEnvelope(slot, slot.neutralWeaponBounds, false, true);
                        left = Mathf.Max(left, -weapon.min.x);
                        right = Mathf.Max(right, weapon.max.x);
                    }
                    slot.leftClearance = left;
                    slot.rightClearance = right;
                    slot.spacingValid = true;
                }
                formationLeft[slot.formation] = slot.leftClearance;
                formationRight[slot.formation] = slot.rightClearance;
            }
            else
                formationLeft[slot.formation] = formationRight[slot.formation] = .64f;
        }
        // The stage sits right of the screen centre, so rows further back would drift towards the
        // screen centre (left) in perspective. Shift each row right by its depth so the rows stack
        // as seen in the stage region.
        float skew = 0f;
        if (rowsActive && !view.orthographic)
            skew = (2f * region.center.x - 1f) * Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f) * view.aspect * (CameraAngle * Vector3.forward).z;
        if (changed && !previewing)
        {
            formationCachedCount = count;
            formationCachedAspect = view.aspect;
            formationCachedFov = view.fieldOfView;
            formationCachedRegion = region;
            formationCachedOrtho = view.orthographic;
            formationCachedRows = rowsActive;
            formationCachedTilt = rowTilt;
            PackFormation();
            // Squads keep a fixed gap: widening it for the guns' swing left the squad so wide that the
            // camera had to pull back, framing every drone small with empty floor around it.
            if (!FixedGaps) RefineProjectedFormation(region);
            backSpread = BackRowSpread(region, skew);
        }
        else if (formationCachedCount != count || formationCachedRows != rowsActive)
        {
            formationCachedCount = -1;
            PackFormation();
        }
        if (previewing) formationCachedCount = -1;
        PlaceHomes(rowsActive ? backSpread : 1f, skew);
        for (int i = 0; i < count; i++)
        {
            Slot slot = slots[i];
            if (!slot.homeReady)
            {
                slot.displayHome = slot.home;
                slot.homeReady = true;
            }
            if (slot.actor < 0) slot.pad.localPosition = new Vector3(slot.displayHome.x, 0, slot.displayHome.z);
        }
    }

    // Formation x per slot: back-row offsets widened by 'spread', every row shifted by its depth ('skew').
    private void PlaceHomes(float spread, float skew)
    {
        for (int i = 0; i < count; i++)
        {
            Slot slot = slots[i];
            float x = formationCenters[slot.formation] - RowMiddle(slot.formation);
            slot.home.x = (RowOf(slot.formation) > 0 ? x * spread : x) + skew * slot.home.z;
            if (slot.actor < 0 && !rowsActive) slot.home.z = 1.10f;
        }
    }

    // The back row stands further from the camera, so perspective draws its gaps narrower than the
    // front row's and pulls its drones in behind the front ones. Widen it by the ratio of the two
    // rows' depths at the fitted camera distance so each back drone shows in its front gap on screen.
    // A few passes, since the fitted distance depends on the spread; cached with the formation.
    private float BackRowSpread(Rect region, float skew)
    {
        if (!rowsActive || view.orthographic || count <= LobbyShowcaseRules.FrontRowCount(count)) return 1f;
        var oldX = fitX;
        var oldY = fitY;
        float oldTangent = fitTangent;
        Vector3 up = CameraAngle * Vector3.up, forward = CameraAngle * Vector3.forward;
        fitTangent = Mathf.Max(.1f, Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f));
        float rowDepth = LobbyShowcaseRules.BackRowDepth(count) * forward.z, spread = 1.3f;
        for (int pass = 0; pass < 3; pass++)
        {
            PlaceHomes(spread, skew);
            fitX = new LobbyPresentationRules.PerspectiveAxis(region.xMin, region.xMax, fitTangent * view.aspect);
            fitY = new LobbyPresentationRules.PerspectiveAxis(region.yMin, region.yMax, fitTangent);
            float near = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                Slot slot = slots[i];
                if (slot.actor >= 0 && slot.fitValid && slot.departingAt < 0f)
                    AddAvatarFit(slot, slot.home, up, forward, ref near);
                else if (slot.actor < 0)
                    AddFitBox(new Bounds(new Vector3(0, -RootHeight + .10f, 0), new Vector3(1.28f, .20f, 1.18f)), slot.home, up, forward, ref near);
            }
            if (float.IsInfinity(near)) break;
            // As Frame: the squad fit, never closer than the hero's preferred distance, brought in by SquadZoom.
            float distance = Mathf.Max(.65f / fitTangent, Mathf.Max(fitX.MinimumDistance, fitY.MinimumDistance)) * 1.025f;
            Slot hero = LocalSlot();
            if (hero != null && hero.bodyFitValid)
            {
                Bounds b = hero.bodyFitBounds;
                float projectedHeight = 2f * (Mathf.Abs(up.y) * b.extents.y + Mathf.Abs(up.z) * b.extents.z);
                distance = Mathf.Max(distance, LobbyPresentationRules.PreferredHeroDistance(projectedHeight, Vector3.Dot(hero.home + b.center, forward), fitTangent, region.height, count));
            }
            distance *= SquadZoom;
            float front = distance + Vector3.Dot(new Vector3(0f, RootHeight + .6f, 0f), forward);
            spread = Mathf.Clamp((front + rowDepth) / Mathf.Max(.5f, front), 1f, 1.8f);
        }
        fitX = oldX;
        fitY = oldY;
        fitTangent = oldTangent;
        return spread;
    }

    private void SetFormationTargets()
    {
        for (int i = 0; i < count; i++) formationOrder[i].home.x = formationCenters[i] - RowMiddle(i);
    }

    // Packs the formation left to right; in rows (3-9 drones) only the front row is packed and the
    // back row is placed from it, both sharing one frame (RowMiddle).
    private void PackFormation()
    {
        // Rows space the front row at a fixed gap (RowGap) so the drones behind show in it, then place
        // the back row from the front row (rowOffsets): in its gaps or just outside them, or by team
        // side. A pair uses the same gap (FixedGaps); other single rows are spaced by each drone's clearance.
        for (int i = 0; i < FrontCount; i++)
            formationCenters[i] = i == 0 ? 0f : formationCenters[i - 1] + (FixedGaps ? LobbyShowcaseRules.RowGap
                                                                                      : Mathf.Max(Spacing - .38f, formationRight[i - 1] + formationLeft[i] + .10f));
        PlaceBackRow();
    }

    private void PlaceBackRow()
    {
        for (int f = FrontCount; f < count; f++)
        {
            float offset = f < rowOffsets.Length ? rowOffsets[f] : 0f;
            int left = Mathf.Clamp(Mathf.FloorToInt(offset), 0, FrontCount - 1);
            int right = Mathf.Clamp(left + 1, 0, FrontCount - 1);
            // Outside the front row, extend the nearest front gap.
            float gap = right > left ? formationCenters[right] - formationCenters[left]
                      : left > 0 ? formationCenters[left] - formationCenters[left - 1]
                      : FrontCount > 1 ? formationCenters[1] - formationCenters[0] : LobbyShowcaseRules.RowGap;
            formationCenters[f] = formationCenters[left] + (offset - left) * gap;
        }
    }

    // Squad shots (two drones or rows) space the front row at RowGap; other layouts by each drone's clearance.
    private bool FixedGaps => rowsActive || (immersive && count > 1);
    private int FrontCount => rowsActive ? LobbyShowcaseRules.FrontRowCount(count) : count;
    private int RowOf(int formation) => rowsActive ? LobbyShowcaseRules.FormationRow(formation, count) : 0;
    private int RowEnd(int formation) => RowOf(formation) == 0 ? FrontCount : count;

    // A single row is centred on its own; rows share one frame, centred on the whole formation.
    private float RowMiddle(int formation)
    {
        if (!rowsActive) return (formationCenters[0] + formationCenters[count - 1]) * .5f;
        float min = float.PositiveInfinity, max = float.NegativeInfinity;
        for (int i = 0; i < count; i++)
        {
            min = Mathf.Min(min, formationCenters[i]);
            max = Mathf.Max(max, formationCenters[i]);
        }
        return (min + max) * .5f;
    }

    private void ProjectAvatarInterval(Slot slot, Vector3 forward, float distance, float cameraX, float tangent, out float left, out float right)
    {
        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        void Project(Bounds b, float radius)
        {
            for (int i = 0; i < 8; i++)
            {
                Vector3 p = slot.home + b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                float x = p.x - cameraX, z = distance + Vector3.Dot(p, forward);
                float a, bx;
                if (view.orthographic)
                {
                    a = .5f + (x - radius) / (2f * distance * tangent);
                    bx = .5f + (x + radius) / (2f * distance * tangent);
                }
                else if (radius > 0f)
                    LobbyPresentationRules.ProjectSphere(x, z, radius, tangent, out a, out bx);
                else
                    a = bx = .5f + x / (2f * Mathf.Max(.01f, z) * tangent);
                low = Mathf.Min(low, a);
                high = Mathf.Max(high, bx);
            }
        }
        if (slot.bodyFitValid) Project(MotionEnvelope(slot, slot.bodyFitBounds, false), 0f);
        if (slot.weaponFitValid) Project(MotionEnvelope(slot, slot.neutralWeaponBounds, false), 0f);
        left = low;
        right = high;
    }

    private void RefineProjectedFormation(Rect region)
    {
        // A bounded, cached refinement on changes to geometry/viewport only. Fit the
        // candidate squad, then expand only the gaps whose projected silhouettes overlap.
        var oldX = fitX;
        var oldY = fitY;
        float oldTangent = fitTangent;
        Vector3 up = CameraAngle * Vector3.up, forward = CameraAngle * Vector3.forward;
        fitTangent = Mathf.Max(.1f, Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f));
        float tangent = fitTangent * view.aspect;
        System.Array.Clear(projectedExpansion, 0, projectedExpansion.Length);
        for (int pass = 0; pass < 5; pass++)
        {
            SetFormationTargets();
            fitX = new LobbyPresentationRules.PerspectiveAxis(region.xMin, region.xMax, tangent);
            fitY = new LobbyPresentationRules.PerspectiveAxis(region.yMin, region.yMax, fitTangent);
            float near = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                Slot slot = formationOrder[i];
                if (slot.actor >= 0 && slot.fitValid && slot.departingAt < 0f)
                    AddAvatarFit(slot, slot.home, up, forward, ref near);
                if (slot.actor < 0 || !immersive) AddFitBox(new Bounds(new Vector3(0, -RootHeight + .08f, 0), slot.actor < 0 ? new Vector3(1.28f, .20f, 1.18f) : new Vector3(1.83f, .18f, 1.65f)), slot.home, up, forward, ref near);
            }
            float distance = Mathf.Max(.85f / fitTangent, Mathf.Max(fitX.MinimumDistance, fitY.MinimumDistance));
            if (!view.orthographic) distance = Mathf.Max(distance, view.nearClipPlane - near + .12f);
            distance *= 1.035f;
            float cameraX = fitX.Center(distance), lastRight = float.NegativeInfinity;
            int last = -1;
            bool adjusted = false;
            // Read all intervals from the current candidate before mutating centers.
            for (int i = 0; i < count; i++)
            {
                Slot slot = formationOrder[i];
                // Only the front row is refined; the back row follows it (PlaceBackRow).
                if (RowOf(i) != 0) continue;
                if (slot.actor < 0 || !slot.fitValid || slot.departingAt >= 0f) continue;
                ProjectAvatarInterval(slot, forward, distance, cameraX, tangent, out float left, out float right);
                if (last >= 0)
                {
                    float depth = view.orthographic ? distance : distance + Mathf.Max(Vector3.Dot(slot.home, forward), Vector3.Dot(formationOrder[last].home, forward));
                    float correction = LobbyPresentationRules.ProjectedGapAdjustment(lastRight, left, .008f, depth, tangent);
                    // Avoid an ever-wider composition on narrow screens or unusually
                    // oversized cosmetics. Fit remains safe even if a slight overlap is unavoidable.
                    correction = Mathf.Min(correction, Mathf.Max(0f, 1.10f - projectedExpansion[i]));
                    if (correction > .01f)
                    {
                        projectedExpansion[i] += correction;
                        for (int j = i; j < RowEnd(i); j++) formationCenters[j] += correction;
                        if (rowsActive) PlaceBackRow();
                        adjusted = true;
                    }
                }
                last = i;
                lastRight = right;
            }
            if (!adjusted) break;
        }
        fitX = oldX;
        fitY = oldY;
        fitTangent = oldTangent;
    }

    private void AddFitBox(Bounds b, Vector3 home, Vector3 up, Vector3 forward, ref float nearDepth)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = home + b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
            float depth = Vector3.Dot(p, forward);
            nearDepth = Mathf.Min(nearDepth, depth);
            float z = view.orthographic ? 0f : depth;
            fitX.Add(p.x, z);
            fitY.Add(Vector3.Dot(p, up), z);
        }
    }

    private Bounds WithBodyMargin(Bounds b)
    {
        float side = previewing ? BodyMarginSide : SquadMarginSide;
        b.SetMinMax(b.min - new Vector3(side, 0f, side), b.max + new Vector3(side, BodyMarginTop, side));
        return b;
    }

    private void AddAvatarFit(Slot slot, Vector3 home, Vector3 up, Vector3 forward, ref float nearDepth, float scale = 1f)
    {
        bool fullTurn = previewing && slot.local;
        if (slot.bodyFitValid)
        {
            Bounds body = MotionEnvelope(slot, BodyFraming ? WithBodyMargin(slot.bodyFitBounds) : slot.bodyFitBounds, fullTurn, slot.departingAt >= 0f);
            body = new Bounds(body.center * scale, body.size * scale);
            body.SetMinMax(body.min - new Vector3(.025f, .10f, .025f), body.max + new Vector3(.025f, .065f, .025f));
            AddFitBox(body, home, up, forward, ref nearDepth);
        }
        if (slot.weaponFitValid && !BodyFraming)
        {
            for (int i = 0; i < slot.weaponAimClusters.Length; i++)
            {
                if (!slot.weaponAimValid[i]) continue;
                Bounds weapon = MotionEnvelope(slot, slot.weaponAimClusters[i], fullTurn, slot.departingAt >= 0f);
                weapon = new Bounds(weapon.center * scale, weapon.size * scale);
                weapon.SetMinMax(weapon.min - new Vector3(.015f, .18f, .015f), weapon.max + new Vector3(.015f, .07f, .015f));
                AddFitBox(weapon, home, up, forward, ref nearDepth);
            }
        }
    }

    private bool FitChanged(Rect region, float tangent, bool reduced)
    {
        bool changed = !fitCached || !framed || !cachedRegion.Equals(region) || cachedAspect != view.aspect || cachedTangent != tangent ||
                       cachedNear != view.nearClipPlane || cachedOrtho != view.orthographic || cachedPreview != previewing || cachedInspection != inspectionPart || cachedReduced != reduced;
        cachedRegion = region;
        cachedAspect = view.aspect;
        cachedTangent = tangent;
        cachedNear = view.nearClipPlane;
        cachedOrtho = view.orthographic;
        cachedPreview = previewing;
        cachedInspection = inspectionPart;
        cachedReduced = reduced;
        for (int i = 0; i < slots.Length; i++)
        {
            Slot slot = slots[i];
            FitSnapshot next = default;
            if (slot != null && slot.pad.gameObject.activeSelf && (!previewing || slot.local))
            {
                next.visible = true;
                next.valid = slot.fitValid;
                next.actor = slot.actor;
                next.geometryRevision = slot.geometryRevision;
                next.bounds = slot.fitBounds;
                next.home = slot.home;
                next.bodyValid = slot.bodyFitValid;
                next.bodyBounds = slot.bodyFitBounds;
                next.weaponBounds = slot.weaponFitBounds;
                next.gunCenter = slot.gunFitCenter;
                next.gunRadius = slot.gunFitRadius;
                next.from = !reduced && (slot.displayHome - slot.home).sqrMagnitude > .0004f ? slot.displayHome : slot.home;
                next.arriving = !reduced && slot.actor >= 0 && !slot.borrowed && Time.unscaledTime - slot.arrived < ArrivalDuration;
                next.departing = !reduced && slot.departingAt >= 0f;
                next.pending = slot.pendingArrival;
            }
            if (!next.Same(cachedSlots[i])) changed = true;
            cachedSlots[i] = next;
        }
        fitCached = true;
        return changed;
    }

    private void AddFormationFit(bool currentOnly, Vector3 up, Vector3 forward, ref float nearDepth)
    {
        bool reduced = GameSettings.ReducedMotion;
        foreach (Slot slot in slots)
        {
            if (slot == null || !slot.pad.gameObject.activeSelf || (previewing && !slot.local) || (currentOnly && slot.pendingArrival)) continue;
            bool empty = slot.actor < 0;
            if (!empty && !slot.fitValid) continue;
            Bounds emptyBounds = new Bounds(new Vector3(0, -RootHeight + .10f, 0), new Vector3(1.28f, .20f, 1.18f));
            Bounds padBounds = new Bounds(new Vector3(0, -RootHeight + .08f, 0), new Vector3(1.83f, .18f, 1.65f));
            if (!empty && !reduced && slot.departingAt >= 0f)
            {
                // Translation and shrinking are both affine in lift: the endpoints
                // enclose every point along the exit, without fitting a full-size high drone.
                float initial = slot.departureScale / slot.measuredScale;
                AddAvatarFit(slot, slot.departureOrigin, up, forward, ref nearDepth, initial);
                AddAvatarFit(slot, slot.departureOrigin + new Vector3(0, LobbyPresentationRules.DepartureHeight, LobbyPresentationRules.DepartureDepth), up, forward, ref nearDepth, LobbyPresentationRules.DepartureFinalScale / slot.measuredScale);
                if (!previewing) AddFitBox(padBounds, slot.displayHome, up, forward, ref nearDepth);
                if (!currentOnly) formationTransition = true;
                continue;
            }
            Vector3 home = currentOnly ? slot.displayHome : slot.home;
            if (empty)
                AddFitBox(emptyBounds, home, up, forward, ref nearDepth);
            else
                AddAvatarFit(slot, home, up, forward, ref nearDepth, currentOnly ? Mathf.Max(.001f, slot.avatar.localScale.x / slot.measuredScale) : 1f);
            if (!empty && !previewing && !immersive) AddFitBox(padBounds, home, up, forward, ref nearDepth);
            if (!currentOnly && !reduced && ((slot.displayHome - slot.home).sqrMagnitude > .0004f || (!empty && Mathf.Abs(slot.visualScale - slot.targetScale) > .002f)))
            {
                formationTransition = true;
                if (empty)
                    AddFitBox(emptyBounds, slot.displayHome, up, forward, ref nearDepth);
                else
                    AddAvatarFit(slot, slot.displayHome, up, forward, ref nearDepth, Mathf.Max(1f, slot.avatar.localScale.x / slot.measuredScale));
                if (!empty && !previewing && !immersive) AddFitBox(padBounds, slot.displayHome, up, forward, ref nearDepth);
            }
            if (!empty && !reduced && !slot.borrowed && (slot.pendingArrival || Time.unscaledTime - slot.arrived < ArrivalDuration))
            {
                if (!currentOnly) formationTransition = true;
                AddAvatarFit(slot, home + new Vector3(0, .16f, .10f), up, forward, ref nearDepth);
                if (!currentOnly) AddAvatarFit(slot, slot.displayHome + new Vector3(0, .16f, .10f), up, forward, ref nearDepth);
            }
        }
        if (float.IsInfinity(nearDepth))
            AddFitBox(new Bounds(new Vector3(0, 1.2f, 0), new Vector3(2.6f, 2.5f, 1.4f)), Vector3.zero, up, forward, ref nearDepth);
    }

    private void SetPendingArrival(Slot slot, bool pending, bool reveal = true)
    {
        if (slot.pendingArrival == pending) return;
        slot.pendingArrival = pending;
        foreach (Renderer renderer in slot.pad.GetComponentsInChildren<Renderer>(true)) renderer.forceRenderingOff = pending;
        if (slot.avatar != null && (pending || reveal)) slot.avatar.gameObject.SetActive(!pending);
        if (!pending && reveal)
        {
            slot.arrived = Time.unscaledTime;
            if (slot.avatar != null && !slot.borrowed)
            {
                slot.displayHome = slot.home;
                slot.pad.localPosition = new Vector3(slot.home.x, 0f, slot.home.z);
                bool motion = !GameSettings.ReducedMotion;
                slot.avatar.localPosition = slot.home + (motion ? new Vector3(0, .16f, .10f) : Vector3.zero);
                slot.avatar.localScale = Vector3.one * slot.visualScale * (motion ? .68f : 1f);
            }
        }
        visualDirty = true;
    }

    private void FinishCameraLead()
    {
        cameraLeading = false;
        foreach (Slot slot in slots)
            if (slot != null && slot.pendingArrival) SetPendingArrival(slot, false);
        fitCached = false;
    }

    private void BeginDeparture(Slot slot)
    {
        if (slot.departingAt >= 0f) return;
        slot.departureOrigin = slot.avatar.localPosition;
        slot.departureScale = slot.avatar.localScale.x;
        slot.departingAt = Time.unscaledTime;
    }

    private void Frame()
    {
        if (view == null) return;
        Rect region = DisplayRegion;
        bool reduced = GameSettings.ReducedMotion;
        if ((reduced || previewing || deploymentAt >= 0f) && cameraLeading) FinishCameraLead();
        if (!previewing && deploymentAt < 0f) CompactFormation();
        float tangent = Mathf.Max(.1f, Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f));
        if (!FitChanged(region, tangent, reduced)) return;
        Vector3 up = CameraAngle * Vector3.up, forward = CameraAngle * Vector3.forward;
        fitTangent = tangent;
        fitX = new LobbyPresentationRules.PerspectiveAxis(region.xMin, region.xMax, fitTangent * view.aspect);
        fitY = new LobbyPresentationRules.PerspectiveAxis(region.yMin, region.yMax, fitTangent);
        float nearDepth = float.PositiveInfinity;
        formationTransition = false;
        AddFormationFit(false, up, forward, ref nearDepth);
        float distance = Mathf.Max(fitX.MinimumDistance, fitY.MinimumDistance);
        float nearBound = view.orthographic ? 0f : view.nearClipPlane - nearDepth + .12f;
        distance = Mathf.Max(distance, nearBound);
        // A small breathing margin; the frustum fit already includes the safe viewport.
        minimumFrameSize = Mathf.Max(.65f / fitTangent, distance) * fitTangent;
        distance = Mathf.Max(.65f / fitTangent, distance) * 1.025f;
        // Rows fit conservative motion envelopes (celebration roll, yaw, margins) that leave the squad
        // well inside the safe band; bring the camera in by SquadZoom.
        float squadZoom = immersive && !previewing && rowsActive ? SquadZoom : 1f;
        minimumFrameSize = Mathf.Max(minimumFrameSize * squadZoom, nearBound * fitTangent);
        if (immersive && !previewing)
        {
            Slot hero = LocalSlot();
            if (hero == null)
                foreach (Slot slot in slots)
                    if (slot.actor >= 0 && slot.fitValid && !slot.pendingArrival)
                    {
                        hero = slot;
                        break;
                    }
            if (hero != null && hero.bodyFitValid)
            {
                Bounds b = hero.bodyFitBounds;
                float projectedHeight = 2f * (Mathf.Abs(up.y) * b.extents.y + Mathf.Abs(up.z) * b.extents.z);
                float preferred = LobbyPresentationRules.PreferredHeroDistance(projectedHeight, view.orthographic ? 0f : Vector3.Dot(hero.home + b.center, forward), fitTangent, region.height, count);
                distance = Mathf.Max(distance, preferred);
            }
        }
        distance = Mathf.Max(distance * squadZoom, nearBound);
        desiredSize = distance * fitTangent;
        desiredCenter = new Vector2(fitX.Center(distance), fitY.Center(distance));
        // Rows sit low in the safe band (SquadDrop of the way from centred to its bottom edge), as if
        // standing nearer the camera, rather than leaving the floor in front of them empty.
        if (squadZoom < 1f) desiredCenter.y = Mathf.Lerp(desiredCenter.y, fitY.ClampCenter(float.PositiveInfinity, distance), SquadDrop);
        if (dockedPreview && inspectionPart == 0)
        {
            // Hold the framing while it still fits; a taller hat (or a larger fit) widens it once.
            Slot local = LocalSlot();
            bool measured = local != null && local.bodyFitValid && local.departingAt < 0f && Time.unscaledTime - local.arrived >= ArrivalDuration;
            if (previewFrameLocked && previewLockedRegion.Equals(region) && desiredSize <= previewLockedSize + .001f)
            {
                desiredSize = previewLockedSize;
                desiredCenter = previewLockedCenter;
                minimumFrameSize = Mathf.Min(minimumFrameSize, desiredSize);
            }
            else if (measured)
            {
                previewFrameLocked = true;
                previewLockedRegion = region;
                previewLockedSize = desiredSize;
                previewLockedCenter = desiredCenter;
            }
        }
        if (previewing && inspectionPart > 0)
        {
            desiredSize *= .72f;
            float closeDistance = desiredSize / fitTangent;
            desiredCenter = new Vector2(fitX.Center(closeDistance), fitY.Center(closeDistance) + (inspectionPart == 3 ? -.18f : .40f));
        }
        bool pending = false;
        foreach (Slot slot in slots)
            if (slot != null && slot.pendingArrival)
            {
                pending = true;
                break;
            }
        if (!framed)
        {
            frameSize = desiredSize;
            frameCenter = desiredCenter;
            framed = true;
        }
        if (pending && !reduced && !previewing && deploymentAt < 0f)
        {
            // Rebase only when the destination materially changes. A single eased
            // timeline drives the current camera, existing avatars, and arrival reveal.
            if (!cameraLeading || Mathf.Abs(leadTargetSize - desiredSize) > .035f || (leadTargetCenter - desiredCenter).sqrMagnitude > .0025f)
            {
                leadStartSize = frameSize;
                leadStartCenter = appliedCenter;
                leadTargetSize = desiredSize;
                leadTargetCenter = desiredCenter;
                cameraLeadAt = Time.unscaledTime;
                foreach (Slot slot in slots)
                {
                    slot.leadFromHome = slot.displayHome;
                    slot.leadFromScale = slot.visualScale;
                }
            }
            cameraLeading = true;
        }
        else
        {
            if (pending || cameraLeading) FinishCameraLead();
            if (reduced || !framed || previewing && inspectionPart == 0) frameSize = Mathf.Max(frameSize, desiredSize);
        }
        ApplyFrame();
    }

    private void ApplyFrame()
    {
        if (previewing && CustomizeMenu.HoldingLook && framed) return;
        Vector3 up = CameraAngle * Vector3.up, forward = CameraAngle * Vector3.forward;
        // During joins, departures and jumps, protect the current displayed pose,
        // rather than snapping to the worst future pose. No renderer remeasurement.
        var horizontal = fitX;
        var vertical = fitY;
        if (!previewing && deploymentAt < 0f && (cameraLeading || formationTransition || HasActiveJump()))
        {
            Rect region = DisplayRegion;
            // The top of the stage is available for a brief interactive jump.
            if (HasActiveJump()) region.yMax = .985f;
            var targetX = fitX;
            var targetY = fitY;
            fitX = new LobbyPresentationRules.PerspectiveAxis(region.xMin, region.xMax, fitTangent * view.aspect);
            fitY = new LobbyPresentationRules.PerspectiveAxis(region.yMin, region.yMax, fitTangent);
            float near = float.PositiveInfinity;
            AddCurrentMotionFit(up, forward, ref near);
            horizontal = fitX;
            vertical = fitY;
            fitX = targetX;
            fitY = targetY;
            float safe = Mathf.Max(horizontal.MinimumDistance, vertical.MinimumDistance);
            if (immersive && rowsActive) safe *= SquadZoom;
            if (!view.orthographic && !float.IsInfinity(near)) safe = Mathf.Max(safe, view.nearClipPlane - near + .08f);
            frameSize = Mathf.Max(frameSize, safe * fitTangent);
        }
        else if (!previewing || inspectionPart == 0)
            frameSize = Mathf.Max(frameSize, minimumFrameSize);
        if (view.orthographic) view.orthographicSize = frameSize;
        float fitDistance = frameSize / fitTangent;
        // The launch's camera move (LaunchDolly): in while the engines light, back as the drones boost
        float launchDolly = deploymentAt >= 0f && !GameSettings.ReducedMotion && !previewing
            ? LobbyPresentationRules.LaunchDolly(Time.unscaledTime - deploymentAt) : 1f;
        float distance = view.orthographic ? 10f : fitDistance * launchDolly;
        float x = frameCenter.x, y = frameCenter.y;
        if (!GameSettings.ReducedMotion && !previewing && !cameraLeading && launchCount < 0) x += lastDrift;
        if ((!previewing || inspectionPart == 0) && !(dockedPreview && previewFrameLocked))
        {
            // Easing the center cannot clip a corner during a roster/layout transition.
            x = horizontal.ClampCenter(x, fitDistance);
            y = vertical.ClampCenter(y, fitDistance);
        }
        appliedCenter = new Vector2(x, y);
        // Orbit the framed centre while the row tilt eases (the fit already uses the final tilt).
        Quaternion angle = cameraAngle * Quaternion.Euler(displayTilt, 0f, 0f);
        Vector3 position = rig.TransformPoint(Vector3.right * x + up * y - angle * Vector3.forward * distance);
        Quaternion rotation = rig.rotation * angle;
        if (deploymentAt >= 0f && !GameSettings.ReducedMotion && !previewing)
        {
            // Pan up after the squad as it climbs out of the hangar into the sky (LaunchPan), keeping
            // the countdown and loading cover unchanged.
            float elapsed = Time.unscaledTime - deploymentAt;
            float impulse = elapsed - LobbyPresentationRules.LaunchBoostAt;
            if (GameSettings.ScreenShake && impulse > 0f && impulse < .22f)
            {
                float t = impulse / .22f;
                position -= rig.up * (.048f * Mathf.Sin(t * Mathf.PI * 2f) * (1f - t));
            }
            float height = 0f;
            Vector3 squad = Vector3.zero;
            int airborne = 0;
            foreach (Slot slot in slots)
            {
                if (slot == null || slot.actor < 0 || slot.pendingArrival || slot.departingAt >= 0f ||
                    slot.avatar == null || !slot.avatar.gameObject.activeInHierarchy) continue;
                height += LobbyPresentationRules.LaunchHeight(elapsed, LobbyPresentationRules.LaunchStagger(slot.actor));
                squad += slot.avatar.position;
                airborne++;
            }
            if (airborne > 0)
            {
                // Pitch only: the squad keeps its place across the screen, beside the panels
                Vector3 toSquad = Quaternion.Inverse(rotation) * (squad / airborne - position);
                float pan = LobbyPresentationRules.LaunchPan(height / airborne);
                if (pan > 0f && toSquad.z > .01f)
                    rotation *= Quaternion.Euler(-Mathf.Max(0f, Mathf.Atan2(toSquad.y, toSquad.z)) * Mathf.Rad2Deg * pan, 0f, 0f);
            }
        }
        if (count > 1) handoffAt = -1f;
        if (direct && handoffAt >= 0f && !GameSettings.ReducedMotion && !previewing)
        {
            float t = Mathf.Clamp01((Time.unscaledTime - handoffAt) / HandoffDuration);
            float eased = Mathf.SmoothStep(0f, 1f, t);
            position = Vector3.Lerp(handoffPosition, position, eased);
            rotation = Quaternion.Slerp(handoffRotation, rotation, eased);
            if (t >= 1f) handoffAt = -1f;
        }
        else if (GameSettings.ReducedMotion)
            handoffAt = -1f;
        view.transform.SetPositionAndRotation(position, rotation);
    }

    private bool HasActiveJump()
    {
        float now = Time.unscaledTime;
        foreach (Slot slot in slots)
            if (slot != null && slot.actor >= 0 && !slot.pendingArrival && slot.avatar != null && slot.avatar.gameObject.activeInHierarchy && now - slot.jumpAt < JumpDuration)
                return true;
        return false;
    }

    private void AddCurrentMotionFit(Vector3 up, Vector3 forward, ref float near)
    {
        foreach (Slot slot in slots)
        {
            if (slot == null || !slot.pad.gameObject.activeSelf || slot.pendingArrival) continue;
            if (slot.actor < 0)
            {
                AddFitBox(new Bounds(new Vector3(0, -RootHeight + .1f, 0), new Vector3(1.28f, .20f, 1.18f)), slot.displayHome, up, forward, ref near);
                continue;
            }
            if (!slot.fitValid || slot.avatar == null || !slot.avatar.gameObject.activeInHierarchy) continue;
            float scale = slot.avatar.localScale.x / Mathf.Max(.01f, slot.measuredScale);
            Quaternion turn = slot.avatar.localRotation * Quaternion.Inverse(avatarAngle);
            Vector3 origin = slot.avatar.localPosition;
            if (slot.bodyFitValid)
            {
                Bounds body = BodyFraming ? WithBodyMargin(slot.bodyFitBounds) : slot.bodyFitBounds;
                body.SetMinMax(body.min - new Vector3(.025f, .10f, .025f), body.max + new Vector3(.025f, .065f, .025f));
                AddLiveBox(body, origin, turn, scale, up, forward, ref near);
            }
            if (!BodyFraming)
                for (int i = 0; i < slot.weaponAimClusters.Length; i++)
                    if (slot.weaponAimValid[i])
                    {
                        Bounds b = slot.weaponAimClusters[i];
                        b.SetMinMax(b.min - new Vector3(.015f, .28f, .015f), b.max + new Vector3(.015f, .035f, .015f));
                        AddLiveBox(b, origin, turn, scale, up, forward, ref near);
                    }
            if (!immersive) AddFitBox(new Bounds(new Vector3(0, -RootHeight + .08f, 0), new Vector3(1.83f, .18f, 1.65f)), slot.displayHome, up, forward, ref near);
        }
    }

    private void AddLiveBox(Bounds b, Vector3 origin, Quaternion turn, float scale, Vector3 up, Vector3 forward, ref float near)
    {
        for (int i = 0; i < 8; i++)
        {
            Vector3 p = origin + turn * (scale * (b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            float depth = Vector3.Dot(p, forward);
            near = Mathf.Min(near, depth);
            float z = view.orthographic ? 0f : depth;
            fitX.Add(p.x, z);
            fitY.Add(Vector3.Dot(p, up), z);
        }
    }

    // Each row's plates share one height (the row's average), so a row's callsigns read as a line
    // instead of stepping up and down with perspective and the back row's staggered drones
    private readonly float[] plateRowSum = new float[8];
    private readonly int[] plateRowCount = new int[8];

    private float PlateRowY(int row) => plateRowCount[row] > 0 ? plateRowSum[row] / plateRowCount[row] : 0f;

    private void PositionCallsigns()
    {
        if (callsigns == null) return;
        Rect region = DisplayRegion;
        System.Array.Clear(plateRowSum, 0, plateRowSum.Length);
        System.Array.Clear(plateRowCount, 0, plateRowCount.Length);
        for (int i = 0; i < callsigns.Length; i++)
        {
            if (!nameplates[i].gameObject.activeSelf || slots[i].pendingArrival || slots[i].departingAt >= 0f) continue;
            int row = Mathf.Clamp(slots[i].row, 0, plateRowSum.Length - 1);
            plateRowSum[row] += row >= 1 && immersive ? BackPlateY(slots[i])
                : view.WorldToViewportPoint(slots[i].pad.position + rig.TransformVector(new Vector3(0, .14f, -.85f))).y - .03f;
            plateRowCount[row]++;
        }
        for (int i = 0; i < callsigns.Length; i++)
        {
            Button plate = nameplates[i];
            if (!plate.gameObject.activeSelf) continue;
            var group = plate.GetComponent<CanvasGroup>();
            if (group != null)
            {
                float alpha = previewing || slots[i].pendingArrival ? 0f : deploymentAt >= 0f ? Mathf.Clamp01(1f - (Time.unscaledTime - deploymentAt) * 4f)
                                                                                              : 1f;
                if (GameSettings.ReducedMotion && deploymentAt >= 0f) alpha = 0f;
                group.alpha = alpha;
                group.blocksRaycasts = group.interactable = !previewing && !slots[i].pendingArrival && deploymentAt < 0f;
            }
            Vector3 viewport = view.WorldToViewportPoint(slots[i].pad.position + rig.TransformVector(new Vector3(0, .14f, -.85f)));
            // Non-overlapping horizontal lanes per row, ordered by actual formation position.
            int rank = 0, inRow = 0;
            for (int j = 0; j < slots.Length; j++)
            {
                if (!nameplates[j].gameObject.activeSelf || slots[j].row != slots[i].row) continue;
                inRow++;
                if (j != i && slots[j].home.x < slots[i].home.x) rank++;
            }
            // Back plates sit in the front gaps, so they stay narrower than a gap and clear of the front caps.
            float width = Mathf.Max(40, Mathf.Min(inputRect.rect.width * region.width / Mathf.Max(1, inRow) - 8f, !immersive ? 170f : slots[i].row >= 1 ? 180f : 230f));
            RectTransform rect = (RectTransform)plate.transform;
            float pixels = Mathf.Max(1, inputRect.rect.width);
            float normalizedWidth = LobbyPresentationRules.NameplateWidth(region.width, inRow, width / pixels, .008f);
            width = normalizedWidth * pixels;
            float x = LobbyPresentationRules.NameplateCenter(region.xMin, region.width, inRow, rank, normalizedWidth, viewport.x);
            float y = Mathf.Clamp(PlateRowY(Mathf.Clamp(slots[i].row, 0, plateRowSum.Length - 1)), immersive ? .125f : .06f, immersive ? .68f : .22f);
            // Plates of the rows behind sit above their drones (immersive) or one plate line per row
            // above the front row's band (portrait strip), clear of the rows ahead. Near the top,
            // each row keeps a plate line below the row behind it.
            float h = Mathf.Max(1f, inputRect.rect.height);
            int row = slots[i].row;
            if (row >= 1)
            {
                float below = 60f * (LobbyShowcaseRules.RowCount(count) - 1 - row) / h;
                float cap = region.yMax - 62f / h - below;
                y = immersive ? Mathf.Clamp(PlateRowY(Mathf.Min(row, plateRowSum.Length - 1)), .125f, Mathf.Max(.125f, cap)) : y + 48f * row / h;
                // Keep clickable back plates out from under the corner chat.
                float halfWidth = width * .5f / pixels, halfHeight = 28f / h;
                if (headingAvoid.width > 0f && x + halfWidth > headingAvoid.xMin && x - halfWidth < headingAvoid.xMax && y + halfHeight > headingAvoid.yMin)
                    y = Mathf.Max(.125f, headingAvoid.yMin - halfHeight - .01f - below);
            }
            rect.anchorMin = rect.anchorMax = new Vector2(x, y);
            rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, immersive ? 56f : 44f);
        }
        PositionTeamHeadings(region);
        if (launchCaption != null)
        {
            var r = launchCaption.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(region.center.x, .94f);
            r.pivot = new Vector2(.5f, .5f);
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2(inputRect.rect.width * region.width, 48f);
        }
    }
    private float BackPlateY(Slot slot) => view.WorldToViewportPoint(slot.pad.position + rig.up * 2.45f).y + .035f;

    // The corner chat's area in the stage's normalized coordinates (zero width: nothing to avoid).
    internal void SetHeadingAvoid(Rect normalized) => headingAvoid = normalized;

    // BLUE / RED over each side's drones in team modes, spanning that side's nameplates.
    private void PositionTeamHeadings(Rect region)
    {
        for (int t = 0; t < teamHeadings.Length; t++)
        {
            float xMin = 2f, xMax = -1f, top = 0f;
            for (int i = 0; i < count && i < slots.Length; i++)
            {
                if (slots[i].team != t || !nameplates[i].gameObject.activeSelf) continue;
                RectTransform plate = (RectTransform)nameplates[i].transform;
                float half = plate.sizeDelta.x * .5f / Mathf.Max(1f, inputRect.rect.width);
                // Width follows the front row only; back plates are staggered between the columns.
                if (slots[i].row == 0)
                {
                    xMin = Mathf.Min(xMin, plate.anchorMin.x - half);
                    xMax = Mathf.Max(xMax, plate.anchorMin.x + half);
                }
                top = Mathf.Max(top, slots[i].row >= 1 ? BackPlateY(slots[i]) + 34f / Mathf.Max(1f, inputRect.rect.height)
                                                       : view.WorldToViewportPoint(slots[i].pad.position + rig.up * 2.55f).y);
            }
            bool show = xMax > xMin && immersive && !previewing && deploymentAt < 0f;
            Text heading = teamHeadings[t];
            if (heading.gameObject.activeSelf != show) heading.gameObject.SetActive(show);
            if (!show) continue;
            heading.text = Manager.TeamNames[t];
            heading.color = teamRules[t].color = Manager.TeamColors[t];
            float height = 30f / Mathf.Max(1f, inputRect.rect.height);
            float y = Mathf.Clamp(top, .3f, Mathf.Max(.3f, region.yMax - height));
            // Drop a heading under the corner chat rather than draw over it.
            if (headingAvoid.width > 0f && xMax > headingAvoid.xMin && xMin < headingAvoid.xMax && y + height > headingAvoid.yMin)
                y = Mathf.Max(.3f, headingAvoid.yMin - height - .01f);
            RectTransform r = heading.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2((xMin + xMax) * .5f, y);
            r.pivot = new Vector2(.5f, 0f);
            r.anchoredPosition = Vector2.zero;
            r.sizeDelta = new Vector2((xMax - xMin) * inputRect.rect.width, 30f);
        }
    }
}
