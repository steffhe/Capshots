using System.Collections.Generic;
using UnityEngine;

// Light round Containment 09's room lamps (runs on every peer when the generated map is built, cosmetic,
// no colliders and no real lights): a pool on the floor under each area's ceiling strips, a glow on the
// ceiling round them, a halo on the wall behind each pillar lamp and the reactor core's light in its pit, with a hint of the area's lamp colour. One mesh
// per area, which ContainmentAtmosphere brings up with that area's lamps: off on emergency power and in
// a Blackout, so the dark start stays as dark as without it.
public sealed partial class MapArtPass
{
    private const float ClFloorLight = .34f, ClCeilingLight = .24f, ClWallLight = .5f;
    // Over the floor's shading (CdInner) and paint
    private const float ClFloorLift = .046f, ClWallLift = .014f, ClSegment = 2f, ClHalo = 1.3f;

    private readonly Dictionary<string, LampPools> clAreas = new();

    // Each area's light and the area it belongs to, for the power wave
    private List<(MeshRenderer light, string area)> ContainmentLampLight()
    {
        var lights = new List<(MeshRenderer, string)>();
        Shader shader = Resources.Load<Shader>("LightPool");
        if (shader == null) return lights;
        foreach (var b in cdData.boxes)
        {
            if (b.material < 0 || b.far || b.pitch != 0f || b.yaw != 0f) continue;
            string name = cdData.materials[b.material].name;
            if (!name.EndsWith("_glow")) continue;
            string area = name.Substring(0, name.Length - "_glow".Length);
            if (!cdData.zones.Exists(z => z.name == area)) continue;
            // The lamps burn nearly white: only a hint of the area's colour
            Color glow = cdData.materials[b.material].color.linear;
            glow = Color.Lerp(glow, Color.white * glow.grayscale, .6f);
            float width = Mathf.Min(b.size.x, b.size.z), length = Mathf.Max(b.size.x, b.size.z);
            bool strip = b.size.y <= .121f && width >= .1f && length >= 2f;
            bool pillar = b.size.y > .6f && b.size.y < .8f && width < .03f && length > .1f && length < .2f;
            if (!strip && !pillar) continue;
            if (!clAreas.TryGetValue(area, out LampPools pools)) clAreas[area] = pools = new LampPools();
            if (strip) StripLight(pools, b.Bounds, glow);
            else PillarLight(pools, b.Bounds, glow);
        }
        CoreLight();
        foreach (var entry in clAreas)
        {
            MeshRenderer light = entry.Value.Build(transform, "Containment lamp light " + entry.Key, shader);
            if (light != null) lights.Add((light, entry.Key));
        }
        return lights;
    }

    // The reactor core's warm light on the pit floor round it
    private void CoreLight()
    {
        int index = cdData.materials.FindIndex(m => m.name == "reactor_core"), box = cdData.boxes.FindIndex(b => b.material == index);
        if (index < 0 || box < 0 || !clAreas.TryGetValue("reactor", out LampPools pools)) return;
        Vector3 middle = cdData.boxes[box].center;
        middle.y -= cdData.boxes[box].size.y * .5f;
        int slab = ClFloorBelow(middle + Vector3.up);
        if (slab < 0) return;
        float ground = cdSlabs[slab].bounds.max.y;
        const float reach = 8f;
        Color light = Color.Lerp(cdData.materials[cdSlabs[slab].material].color.linear, Color.gray.linear, .3f) * new Color(1f, .46f, .16f) * 1.9f;
        middle.y = ground + ClFloorLift;
        // Measured from outside the core
        float edge = Mathf.Max(cdData.boxes[box].size.x, cdData.boxes[box].size.z) * .5f + .5f;
        float Room(Vector3 toward) => edge + ClClear(middle + toward * edge, toward, reach - edge, ground);
        pools.Add(middle, Vector3.right, Vector3.forward, Room(Vector3.left), Room(Vector3.right), Room(Vector3.back), Room(Vector3.forward), Vector2.one * reach, light);
    }

    private void ReleaseContainmentLight()
    {
        foreach (LampPools pools in clAreas.Values) pools.Release();
        clAreas.Clear();
    }

    // Along the strip in short pieces, each as wide as the floor and walls there allow, rounded at the ends
    private void StripLight(LampPools pools, Bounds lamp, Color glow)
    {
        bool alongX = lamp.size.x >= lamp.size.z;
        Vector3 along = alongX ? Vector3.right : Vector3.forward, across = alongX ? Vector3.back : Vector3.right;
        float length = alongX ? lamp.size.x : lamp.size.z, half = (alongX ? lamp.size.z : lamp.size.x) * .5f;
        int pieces = Mathf.Max(1, Mathf.RoundToInt(length / ClSegment));
        float step = length / pieces;
        for (int i = 0; i < pieces; i++)
        {
            Vector3 middle = lamp.center + along * (step * (i + .5f) - length * .5f);
            CeilingGlow(pools, middle, lamp, along, across, step, half, glow, i == 0, i == pieces - 1);
            int slab = ClFloorBelow(middle);
            if (slab < 0) continue;
            float ground = cdSlabs[slab].bounds.max.y, height = lamp.min.y - ground;
            if (height < 2.2f) continue;
            float reach = half + 1.4f + height * .35f;
            float right = ClClear(middle, across, reach, ground), left = ClClear(middle, -across, reach, ground);
            // These floors are so dark that their own colour alone would swallow the light
            Color floor = Color.Lerp(cdData.materials[cdSlabs[slab].material].color.linear, Color.gray.linear, .3f);
            Color light = floor * glow * (ClFloorLight * Mathf.Clamp(4.5f / height, .5f, 1f));
            middle.y = ground + ClFloorLift;
            // Even along the strip: only the ends fade lengthways
            var even = new Vector2(reach, 10000f);
            pools.Add(middle, across, along, left, right, step * .5f, step * .5f, even, light);
            var round = new Vector2(reach, reach);
            if (i == 0)
            {
                Vector3 end = middle - along * (step * .5f);
                pools.Add(end, across, along, left, right, ClClear(end, -along, reach, ground), 0f, round, light);
            }
            if (i == pieces - 1)
            {
                Vector3 end = middle + along * (step * .5f);
                pools.Add(end, across, along, left, right, 0f, ClClear(end, along, reach, ground), round, light);
            }
        }
    }

    private void CeilingGlow(LampPools pools, Vector3 middle, Bounds lamp, Vector3 along, Vector3 across, float step, float half, Color glow, bool first, bool last)
    {
        if (!occupied.TryGetValue(Key(middle), out var boxes)) return;
        foreach (var b in boxes)
        {
            if (b.material < 0 || b.yaw != 0f || cdData.materials[b.material].name != "ceiling") continue;
            Bounds c = b.Bounds;
            if (c.min.y < lamp.max.y - .06f || c.min.y > lamp.max.y + .5f) continue;
            if (middle.x < c.min.x - .02f || middle.x > c.max.x + .02f || middle.z < c.min.z - .02f || middle.z > c.max.z + .02f) continue;
            float reach = half + ClHalo;
            float Room(Vector3 toward) => Mathf.Max(0f, Vector3.Dot(toward.x + toward.z > 0f ? c.max - middle : c.min - middle, toward));
            Vector3 p = new Vector3(middle.x, c.min.y - .006f, middle.z);
            // Facing down: across turned round
            float right = Mathf.Min(reach, Room(-across)), left = Mathf.Min(reach, Room(across));
            Color light = cdData.materials[b.material].color.linear * glow * ClCeilingLight;
            pools.Add(p, -across, along, left, right, step * .5f, step * .5f, new Vector2(reach, 10000f), light);
            var round = new Vector2(reach, reach);
            if (first) pools.Add(p - along * (step * .5f), -across, along, left, right, Mathf.Clamp(Room(-along) - step * .5f, 0f, reach), 0f, round, light);
            if (last) pools.Add(p + along * (step * .5f), -across, along, left, right, 0f, Mathf.Clamp(Room(along) - step * .5f, 0f, reach), round, light);
            return;
        }
    }

    private void PillarLight(LampPools pools, Bounds lamp, Color glow)
    {
        Vector3 normal = lamp.size.x > lamp.size.z ? Vector3.forward : Vector3.right;
        for (int side = 0; side < 2; side++, normal = -normal)
        {
            // The wall's face, up to 40 cm behind the lamp
            float d = 0f;
            while (d < .4f && !ClWall(lamp.center - normal * d)) d += .01f;
            if (d >= .4f) continue;
            Vector3 along = Vector3.Cross(Vector3.up, -normal), face = lamp.center - normal * d;
            float Run(Vector3 toward)
            {
                for (float r = .1f; r < ClHalo; r += .1f)
                {
                    Vector3 p = face + toward * r - normal * .04f;
                    if (!ClWall(p + Vector3.down) || !ClWall(p + Vector3.up * .5f)) return r - .1f;
                }
                return ClHalo;
            }
            Color wall = Color.white;
            foreach (var b in occupied[Key(face)])
                if (b.material >= 0 && cdData.materials[b.material].name.EndsWith("_wall") && b.Bounds.Contains(face - normal * .04f)) { wall = cdData.materials[b.material].color.linear; break; }
            pools.Add(face + normal * (ClWallLift + .01f), along, Vector3.up, Run(-along), Run(along), ClHalo * 1.2f, ClHalo,
                new Vector2(ClHalo, ClHalo * 1.2f), wall * glow * ClWallLight);
            return;
        }
    }

    // Inside one of the rooms' walls
    private bool ClWall(Vector3 p)
    {
        if (!occupied.TryGetValue(Key(p), out var boxes)) return false;
        foreach (var b in boxes)
            if (b.material >= 0 && b.yaw == 0f && cdData.materials[b.material].name.EndsWith("_wall") && b.Bounds.Contains(p)) return true;
        return false;
    }

    // The highest floor slab under a lamp, or -1
    private int ClFloorBelow(Vector3 lamp)
    {
        int best = -1; float top = float.MinValue;
        if (!cdSlabCells.TryGetValue(CdCell(lamp.x, lamp.z), out List<int> list)) return -1;
        foreach (int i in list)
        {
            Bounds b = cdSlabs[i].bounds;
            if (lamp.x < b.min.x || lamp.x > b.max.x || lamp.z < b.min.z || lamp.z > b.max.z) continue;
            if (b.max.y > lamp.y - .5f || b.max.y <= top) continue;
            best = i; top = b.max.y;
        }
        return best;
    }

    // How far the floor goes on at one height, over the furniture, before a wall
    private float ClClear(Vector3 from, Vector3 toward, float reach, float ground)
    {
        for (float d = .1f; d < reach; d += .1f)
        {
            Vector3 p = from + toward * d;
            p.y = ground + 2.4f;
            if (Covered(p) || CdFloorAt(p.x, p.z, ground) < 0) return d - .1f;
        }
        return reach;
    }
}
