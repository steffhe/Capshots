using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

// Cosmetic Outbreak equipment display attached to existing console housings (everyone, local only):
// framed modification cartridges (housing, icon window, spinning mechanism, tier lamps), and for a
// Workshop a calibration gantry around its six cartridges with a header emblem, light strip and a
// scan bar that sweeps while something is affordable. All animated components use cached meshes and
// local state only. No collider, purchase trigger or networked field.
public sealed class StationMachine : MonoBehaviour
{
    private static readonly Color Ink = new Color(.118f, .157f, .208f);
    private static readonly Color Steel = new Color(.424f, .478f, .545f);
    private static readonly Color Ceramic = new Color(.765f, .8f, .839f);
    private static readonly Color Locked = new Color(.38f, .41f, .46f);
    private sealed class Module
    {
        public CoopMod kind;
        public Transform rotor;
        public Renderer energy;
        public Renderer[] lamps;
        public Renderer accent;
        public SpriteRenderer icon;
        public Quaternion rest;
        public int state = -1, level = -1;
        public bool lit;
        public float pulseAt = -10f, glow = -1f;
    }

    private readonly List<Module> modules = new List<Module>();
    private readonly List<Mesh> owned = new List<Mesh>();
    private MaterialPropertyBlock block;
    private readonly List<(Renderer renderer, MaterialPropertyBlock original)> legacyLights = new();
    private TextMeshPro label;
    private bool workshop;
    // Workshop gantry: the header light strip and the sweeping scan bar
    private Renderer strip, scan;
    private float scanSpan, scanY;
    private int readyCount, stripState = -1;
    private float nextAnimate;
    private int lastMods = -1, lastScrap = -1;
    private bool lastPower;
    public Vector3 Interaction { get; private set; }

    public static StationMachine BuildStation(Transform parent, OfficeMapData.Station station)
    {
        Vector3 direction = station.position - station.emblem;
        direction.y = 0f;
        if (direction.sqrMagnitude < .01f) return null;
        // The authored emblem is directly over the cabinet (Overcharger: 0.4 m forward).
        bool overcharger = station.kind == (int)CoopMod.Overcharger;
        Vector3 at = station.emblem - direction.normalized * (overcharger ? .4f : 0f);
        at.y = station.position.y;
        var machine = Create(parent, "Mod machinery " + (CoopMod)station.kind, at, direction, station.position);
        // Place the distinct apparatus over the original screen. It remains inside the existing
        // console ledge, never in the interaction lane. Legacy cabinets retain their silhouette.
        machine.BuildModule((CoopMod)station.kind, new Vector3(0f, overcharger ? 2.25f : 1.44f, overcharger ? -.22f : .46f),
            overcharger ? .94f : .72f);
        machine.BuildLabel(new Vector3(0f, overcharger ? 1.92f : 1.03f, overcharger ? -.15f : .56f), 1.1f, .16f);
        machine.ShowState(false, 0, 0);
        return machine;
    }

    public static StationMachine BuildWorkshop(Transform parent, Vector3 interaction, OfficeMapData data)
    {
        // Identify the real solid console beside an authored Workshop point, not the floor
        // marker (which is where a survivor stands). Refuse unknown layouts safely.
        float best = 3.6f * 3.6f;
        OfficeMapData.Box console = default;
        bool found = false;
        foreach (OfficeMapData.Box b in data.boxes)
        {
            if (b.material < 0 || b.glass || b.far || !b.collider || b.pitch != 0f) continue;
            string name = data.materials[b.material].name;
            if (name != "steel_cool") continue;
            if (Mathf.Max(b.size.x, b.size.z) < 1.25f || Mathf.Max(b.size.x, b.size.z) > 3.5f ||
                Mathf.Min(b.size.x, b.size.z) < .4f || b.size.y < .65f || b.size.y > 2.4f) continue;
            Vector3 offset = interaction - b.center;
            if (Mathf.Abs(offset.y) > 2f) continue;
            offset.y = 0f;
            if (offset.sqrMagnitude >= best) continue;
            best = offset.sqrMagnitude; console = b; found = true;
        }
        if (!found) return null;
        Vector3 dir = interaction - console.center;
        dir.y = 0f;
        if (dir.sqrMagnitude < .01f) return null;
        // Snap to the cabinet's own face, even if the approach point is a little off-center.
        Vector3 local = Quaternion.Inverse(console.Rotation) * dir;
        Vector3 forward = Mathf.Abs(local.x) > Mathf.Abs(local.z)
            ? Vector3.right * Mathf.Sign(local.x) : Vector3.forward * Mathf.Sign(local.z);
        dir = console.Rotation * forward;
        Vector3 origin = console.center; origin.y = interaction.y;
        var machine = Create(parent, "Workshop calibration bank", origin, dir, interaction);
        machine.workshop = true;
        // The six physical cartridges sit within the face width. Match tall custom cargo
        // consoles as well as the standard low desk console with its raised screen.
        bool tall = console.size.y > 1.2f;
        float halfWidth = (Mathf.Abs(forward.x) > .5f ? console.size.z : console.size.x) * .5f;
        float halfDepth = (Mathf.Abs(forward.x) > .5f ? console.size.x : console.size.z) * .5f;
        float width = Mathf.Min(2.45f, halfWidth * 1.8f);
        float spacing = width / 6f;
        float scale = Mathf.Min(.37f, spacing * .9f);
        float y = tall ? console.Bounds.max.y - origin.y - .32f : 2.22f;
        // Bring the modules clear of the raised monitor and support on low desks.
        float z = tall ? halfDepth + .08f : .04f;
        for (int i = 0; i < 6; i++)
            machine.BuildModule((CoopMod)i, new Vector3((i - 2.5f) * spacing, y, z), scale);
        float half = .43f * scale;
        machine.BuildGantry(width, y, z, half, console.Bounds.max.y - origin.y);
        if ((interaction - new Vector3(-36f, 0f, -43.5f)).sqrMagnitude < .01f)
            machine.BuildRepairJig(data);
        machine.BuildLabel(new Vector3(0f, y - half - .11f, z + .17f), width * .88f, .12f);
        machine.ShowState(false, 0, 0);
        return machine;
    }

    private Transform inspectionHead;

    // Engineering's disassembled drone is part of the baked mesh. Meet its existing
    // rotor undersides at y=1.14. Keep all new supports inside the table footprint.
    private void BuildRepairJig(OfficeMapData data)
    {
        Vector3 centre = new Vector3(-29f, 1f, -48.5f);
        bool found = false;
        foreach (var box in data.boxes)
        {
            if (!box.collider || !box.Bounds.Contains(centre - Vector3.up * .04f) ||
                Mathf.Abs(box.Bounds.max.y - centre.y) > .02f) continue;
            found = true;
            break;
        }
        if (!found) return;
        var root = new GameObject("Rotor repair cradle") { layer = gameObject.layer }.transform;
        root.SetParent(transform, false);
        root.SetPositionAndRotation(centre, Quaternion.identity);
        var parts = new List<Renderer>();
        void Support(Vector3 p, Vector3 dimensions, Color tint)
        {
            parts.Add(Part(root, "Clamping rail", GunDesign.Shape.Box, p, dimensions, Quaternion.identity, tint));
        }
        Support(new Vector3(0f, .028f, 0f), new Vector3(1.06f, .056f, 1.92f), Ink);
        for (int i = 0; i < 4; i++)
        {
            Vector3 rotor = Quaternion.Euler(0f, 65f + i * 90f, 0f) * Vector3.forward * .75f;
            Vector3 pad = rotor.normalized * .49f;
            Support(new Vector3(pad.x, .095f, pad.z), new Vector3(.14f, .09f, .14f), Steel);
            Support(new Vector3(pad.x, .134f, pad.z), new Vector3(.15f, .014f, .15f), Ceramic);
        }
        for (int i = -1; i <= 1; i += 2)
        {
            Support(new Vector3(.46f * i, .09f, -1.59f), new Vector3(.07f, .18f, 1.25f), Steel);
            Support(new Vector3(.46f * i, .185f, -1.59f), new Vector3(.036f, .012f, 1.2f), Ceramic);
        }
        MergeStatic(root, parts, "Rotor cradle");
        inspectionHead = Part(root, "Diagnostic bar", GunDesign.Shape.Chamfer, new Vector3(0f, .21f, -1.5f),
            new Vector3(.98f, .055f, .085f), Quaternion.identity, new Color(.25f, .7f, .85f), true).transform;
        Part(root, "Task strip", GunDesign.Shape.Box, new Vector3(0f, .06f, .91f),
            new Vector3(.91f, .025f, .035f), Quaternion.identity, new Color(.39f, .64f, .78f), true);
    }

    // Fits a world-space icon to a size in its parent's units, whatever the sprite's pixel size
    // (the capshot star is a 2048 px texture; the rasterised icons are 64-128 px)
    public static void FitSprite(SpriteRenderer sprite, float size)
    {
        if (sprite == null || sprite.sprite == null) return;
        Vector3 bounds = sprite.sprite.bounds.size;
        sprite.transform.localScale = Vector3.one * (size / Mathf.Max(.001f, Mathf.Max(bounds.x, bounds.y)));
    }

    // The Workshop's frame: a back plate, two pillars down to the desk, a header with the upgrade
    // emblem and a light strip, a label shelf, and a scan bar across the cartridges
    private void BuildGantry(float width, float y, float z, float half, float deskTop)
    {
        var frame = new GameObject("Calibration gantry"){layer = gameObject.layer}.transform;
        frame.SetParent(transform, false);
        Quaternion id = Quaternion.identity;
        var box = GunDesign.Shape.Box; var shell = GunDesign.Shape.Chamfer; var rod = GunDesign.Shape.Cylinder;
        float outer = width * .5f + .1f;
        float top = y + half + .05f;
        float shelf = y - half - .11f;
        float bottom = Mathf.Min(shelf - .1f, deskTop);
        float head = top + .12f;
        var parts = new List<Renderer>
        {
            Part(frame, "Back plate", box, new Vector3(0f, (top + shelf) * .5f, z - .05f), new Vector3(width + .12f, top - shelf + .12f, .04f), id, Ink),
            Part(frame, "Header", shell, new Vector3(0f, head, z + .02f), new Vector3(width + .38f, .24f, .26f), id, Steel),
            Part(frame, "Header plate", box, new Vector3(0f, head, z + .152f), new Vector3(.42f, .21f, .01f), id, Ink),
            Part(frame, "Shelf", shell, new Vector3(0f, shelf, z + .03f), new Vector3(width + .26f, .2f, .24f), id, Steel),
            Part(frame, "Shelf plate", box, new Vector3(0f, shelf, z + .148f), new Vector3(width * .92f, .13f, .01f), id, Ink),
        };
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * outer;
            parts.Add(Part(frame, "Pillar", shell, new Vector3(x, (head + .08f + bottom) * .5f, z), new Vector3(.13f, head + .08f - bottom, .18f), id, Steel));
            parts.Add(Part(frame, "Pillar inlay", box, new Vector3(x, (top + bottom) * .5f, z + .092f), new Vector3(.045f, (top - bottom) * .82f, .01f), id, Ceramic));
            parts.Add(Part(frame, "Foot", shell, new Vector3(x, bottom + .03f, z + .02f), new Vector3(.2f, .06f, .26f), id, Ink));
            parts.Add(Part(frame, "Coolant line", rod, new Vector3(x - side * .11f, (top + shelf) * .5f, z - .01f), new Vector3(.035f, .035f, top - shelf), Quaternion.Euler(90f, 0f, 0f), Ceramic));
        }
        MergeStatic(frame, parts, "Workshop gantry");
        strip = Part(frame, "Header light strip", box, new Vector3(0f, top - .005f, z + .15f), new Vector3(width + .2f, .022f, .02f), id, Locked, true);
        scan = Part(frame, "Scan bar", box, new Vector3(0f, y, z + .13f), new Vector3(.025f, half * 2f + .05f, .012f), id, Manager.UpgradeColor, true);
        scan.enabled = false;
        scanSpan = width * .5f - .04f;
        scanY = y;
        var emblem = new GameObject("Upgrade emblem"){layer = gameObject.layer};
        emblem.transform.SetParent(frame, false);
        emblem.transform.localPosition = new Vector3(0f, head, z + .16f);
        emblem.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        var icon = emblem.AddComponent<SpriteRenderer>();
        icon.sprite = UITheme.UpgradeIcon; icon.color = Manager.UpgradeColor;
        icon.shadowCastingMode = ShadowCastingMode.Off;
        FitSprite(icon, .18f);
    }

    private static StationMachine Create(Transform parent, string name, Vector3 origin, Vector3 facing, Vector3 at)
    {
        var go = new GameObject(name) { layer = parent.gameObject.layer };
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(origin, Quaternion.LookRotation(facing, Vector3.up));
        var machine = go.AddComponent<StationMachine>();
        machine.Interaction = at;
        machine.block = new MaterialPropertyBlock();
        return machine;
    }

    private Renderer Part(Transform parent, string name, GunDesign.Shape shape, Vector3 p, Vector3 size, Quaternion q, Color tint, bool lit = false)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer)){layer = gameObject.layer};
        go.transform.SetParent(parent, false);
        go.transform.localPosition = p; go.transform.localRotation = q; go.transform.localScale = size;
        go.GetComponent<MeshFilter>().sharedMesh = GunParts.MeshOf(shape);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = lit ? DroneBody.GlowMaterial : DroneBody.TrimMaterial;
        r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
        Paint(r, tint, lit ? 1f : 0f);
        return r;
    }
    private void Paint(Renderer r, Color color, float glow)
    {
        block.Clear(); block.SetColor("_BaseColor", color); block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", color * glow); r.SetPropertyBlock(block);
    }

    // One modification cartridge, about 0.92 x 0.86 before scale: a framed dark housing with the
    // equipment icon in a top window, its own mechanism spinning in the middle and tier lamps below
    private void BuildModule(CoopMod kind, Vector3 pos, float scale)
    {
        var root = new GameObject(kind.ToString()){layer = gameObject.layer}.transform;
        root.SetParent(transform, false); root.localPosition = pos; root.localScale = Vector3.one * scale;
        Quaternion id = Quaternion.identity;
        var shell = GunDesign.Shape.Chamfer; var ring = GunDesign.Shape.Ring; var rod = GunDesign.Shape.Cylinder; var box = GunDesign.Shape.Box;
        Color color = Manager.StationColor(kind);
        var staticParts = new List<Renderer>();
        Transform mount = new GameObject("Mechanism mount"){layer = gameObject.layer}.transform;
        mount.SetParent(root, false); mount.localPosition = new Vector3(0f, -.06f, .03f); mount.localScale = Vector3.one * .55f;
        Renderer Fixed(string name, GunDesign.Shape shape, Vector3 p, Vector3 size, Quaternion q, Color tint, Transform parent = null)
        { var r = Part(parent != null ? parent : mount, name, shape, p, size, q, tint); staticParts.Add(r); return r; }
        Fixed("Recessed chassis", shell, new Vector3(0, 0, -.025f), new Vector3(.92f, .86f, .12f), id, Ink, root);
        Fixed("Top bezel", shell, new Vector3(0, .395f, .035f), new Vector3(.92f, .075f, .14f), id, Steel, root);
        Fixed("Bottom bezel", shell, new Vector3(0, -.395f, .035f), new Vector3(.92f, .075f, .14f), id, Steel, root);
        Fixed("Left bezel", box, new Vector3(-.4275f, 0, .035f), new Vector3(.065f, .86f, .14f), id, Steel, root);
        Fixed("Right bezel", box, new Vector3(.4275f, 0, .035f), new Vector3(.065f, .86f, .14f), id, Steel, root);
        Fixed("Window divider", box, new Vector3(0, .17f, .03f), new Vector3(.79f, .03f, .08f), id, Ceramic, root);
        var rotor = new GameObject("Mechanism"){layer = gameObject.layer}.transform;
        rotor.SetParent(mount, false); rotor.localPosition = new Vector3(0, 0, .095f);
        Renderer energy;
        switch (kind)
        {
            case CoopMod.ShieldPlus:
                Fixed("Shield chamber", ring, Vector3.forward * .075f, new Vector3(.71f, .66f, .12f), id, Ceramic);
                energy = Part(rotor,"Shield core", shell, Vector3.zero, new Vector3(.32f, .43f, .12f), Quaternion.Euler(0, 0, 45), color, true); break;
            case CoopMod.QuickCharge:
                Fixed("Induction stator", ring, Vector3.forward * .07f, new Vector3(.72f, .72f, .10f), id, Steel);
                energy = Part(rotor,"Charge turbine", shell, Vector3.zero, new Vector3(.48f, .15f, .10f), Quaternion.Euler(0, 0, -40), color, true); break;
            case CoopMod.Reboot:
                Fixed("Medical cradle", shell, Vector3.forward * .07f, new Vector3(.64f, .55f, .10f), id, Ceramic);
                energy = Part(rotor,"Reboot signal", ring, Vector3.zero, new Vector3(.36f, .36f, .12f), id, color, true); break;
            case CoopMod.Overdrive:
                Fixed("Vector nozzle", rod, Vector3.forward * .07f, new Vector3(.64f, .64f, .12f), id, Steel);
                energy = Part(rotor,"Drive impeller", shell, Vector3.zero, new Vector3(.51f, .23f, .10f), Quaternion.Euler(0, 0, 45), color, true); break;
            case CoopMod.CapAmplifier:
                Fixed("Focus bracket", ring, Vector3.forward * .07f, new Vector3(.65f, .65f, .10f), id, Ceramic);
                energy = Part(rotor,"Focus crystal", shell, Vector3.zero, new Vector3(.30f, .43f, .16f), Quaternion.Euler(0, 0, 45), color, true); break;
            case CoopMod.AmmoForge:
                for (int i = -1; i <= 1; i++) Fixed("Cell socket", shell, new Vector3(i * .23f, 0, .065f), new Vector3(.19f, .54f, .13f), id, Steel);
                energy = Part(rotor,"Fabricated cell", rod, Vector3.zero, new Vector3(.20f, .20f, .42f), Quaternion.Euler(90, 0, 0), color, true); break;
            default:
                Fixed("Outer induction ring", ring, Vector3.forward * .06f, new Vector3(.79f, .79f, .12f), id, Steel);
                Fixed("Inner magnetic ring", ring, Vector3.forward * .10f, new Vector3(.58f, .58f, .11f), id, Ceramic);
                for (int i = 0; i < 4; i++)
                {float a = i * 90f; Quaternion q = Quaternion.Euler(0, 0, a); Fixed("Induction clamp", shell, q * Vector3.up * .34f + Vector3.forward * .13f, new Vector3(.18f, .18f, .14f), q, Ceramic); }
                energy = Part(rotor,"Overcharge crystal", shell, Vector3.zero, new Vector3(.31f, .42f, .17f), Quaternion.Euler(0, 0, 45), color, true); break;
        }
        // Merge the stationary housing by tint; six small machines never need dozens of draw calls.
        MergeStatic(root, staticParts, "Station housing " + kind);
        int max = StationRules.Definition(kind).MaxLevel;
        float lampStep = Mathf.Min(.18f, .7f / Mathf.Max(1, max));
        var lamps = new Renderer[max];
        for (int i = 0; i < max; i++) lamps[i] = Part(root,"Tier "+(i + 1), shell, new Vector3((i - (max - 1) * .5f) * lampStep, -.31f, .09f), new Vector3(lampStep * .72f, .045f, .03f), id, Locked, true);
        Renderer accent = Part(root, "Identity strip", box, new Vector3(0, .395f, .108f), new Vector3(.46f, .022f, .02f), id, Locked, true);
        var glyph = new GameObject("Equipment identity"){layer = gameObject.layer};
        glyph.transform.SetParent(root, false);
        glyph.transform.localPosition = new Vector3(0, .265f, .1f);
        glyph.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
        var icon = glyph.AddComponent<SpriteRenderer>();
        icon.sprite = UITheme.EquipmentIcon((int)kind, true);
        icon.color = color;
        icon.shadowCastingMode = ShadowCastingMode.Off;
        FitSprite(icon, .16f);
        modules.Add(new Module{kind = kind, rotor = rotor, energy = energy, lamps = lamps, accent = accent, icon = icon, rest = rotor.localRotation});
    }

    private void MergeStatic(Transform root, List<Renderer> parts, string name)
    {
        foreach (Color tint in new[]{Ink, Steel, Ceramic})
        {
            var list = new List<CombineInstance>(); var remove = new List<GameObject>();
            foreach (Renderer r in parts)
            {
                r.GetPropertyBlock(block);
                if (block.GetColor("_BaseColor") != tint) continue;
                list.Add(new CombineInstance {mesh = r.GetComponent<MeshFilter>().sharedMesh, transform = root.worldToLocalMatrix * r.transform.localToWorldMatrix});
                remove.Add(r.gameObject);
            }
            if (list.Count == 0) continue;
            var mesh = new Mesh{name = name}; mesh.CombineMeshes(list.ToArray(), true, true); owned.Add(mesh); mesh.UploadMeshData(true);
            var go = new GameObject("Machined housing", typeof(MeshFilter), typeof(MeshRenderer)){layer = gameObject.layer};
            go.transform.SetParent(root, false); go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r2 = go.GetComponent<MeshRenderer>(); r2.sharedMaterial = DroneBody.TrimMaterial;
            r2.shadowCastingMode = ShadowCastingMode.Off; r2.receiveShadows = false; Paint(r2, tint, 0);
            foreach (var old in remove) {old.SetActive(false); Destroy(old); }
        }
    }

    private void BuildLabel(Vector3 position, float width, float height)
    {
        var go = new GameObject("Local equipment status"){layer = gameObject.layer}; go.transform.SetParent(transform, false);
        go.transform.localPosition = position; go.transform.localRotation = Quaternion.Euler(0, 180, 0);
        label = go.AddComponent<TextMeshPro>(); UITheme.SetWorldFont(label);
        if (workshop) UITheme.MakeWorldSignSingleSided(label);
        label.rectTransform.sizeDelta = new Vector2(width, height); label.enableAutoSizing = true;
        label.fontSizeMin = 1f; label.fontSizeMax = 4f; label.textWrappingMode = TextWrappingModes.NoWrap;
        label.overflowMode = TextOverflowModes.Truncate; label.alignment = TextAlignmentOptions.Center;
        label.color = Color.white; go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
    }

    // The original map's colored light strips are merged in dedicated station-only material
    // meshes. Override their renderer, not the shared material: OfficeMap may still animate it.
    // This also works with a baked floor, and leaves other stations/materials untouched.
    public void BindLegacyLights(Transform meshRoot, CoopMod kind)
    {
        if (meshRoot == null || !StationRules.Definition(kind).NeedsPower) return;
        string steady ="Office station_"+(int)kind, pulse ="Office station_pulse_"+(int)kind;
        foreach (MeshRenderer renderer in meshRoot.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer.name != steady && renderer.name != pulse) continue;
            var original = new MaterialPropertyBlock(); renderer.GetPropertyBlock(original);
            legacyLights.Add((renderer, original));
        }
        SetLegacyLights(lastPower);
    }
    private void SetLegacyLights(bool powered)
    {
        foreach (var entry in legacyLights)
        {
            if (entry.renderer == null) continue;
            if (powered) entry.renderer.SetPropertyBlock(entry.original);
            else Paint(entry.renderer, Locked * .65f, 0f);
        }
    }

    public void ShowState(bool powered, int packed, int scrap)
    {
        // Personal levels are derived from the replicated local player's stats, never from the last buyer.
        if (lastMods == packed && lastScrap == scrap && lastPower == powered) return;
        if (lastPower != powered) SetLegacyLights(powered);
        lastMods = packed; lastScrap = scrap; lastPower = powered;
        int installed = 0, total = 0, ready = 0;
        bool anyLit = false;
        foreach (Module m in modules)
        {
            ModDefinition def = StationRules.Definition(m.kind);
            int level = Mathf.Clamp(StationRules.Level(packed, m.kind), 0, def.MaxLevel);
            bool lit = powered || !def.NeedsPower;
            bool affordable = StationRules.CanBuy(packed, m.kind, scrap, powered);
            int state = !lit ? 0 : level >= def.MaxLevel ? 3 : affordable ? 2 : 1;
            installed += level; total += def.MaxLevel; if (affordable) ready++;
            if (lit) anyLit = true;
            if (m.state == state && m.level == level) continue;
            m.state = state; m.level = level; m.lit = lit; m.glow = -1;
            Color color = Manager.StationColor(m.kind);
            for (int i = 0; i < m.lamps.Length; i++) Paint(m.lamps[i], !lit ? Locked : i < level ? color : Locked, i < level && lit ? 1.4f : 0f);
            Paint(m.energy, lit ? color : Locked, lit ? (state == 1?.3f:1f) : 0f);
            Paint(m.accent, lit ? (state == 1 ? Color.Lerp(color, Locked, .5f) : color) : Locked, state == 3 ? 1.4f : state == 2 ? 1f : state == 1 ? .25f : 0f);
            if (m.icon != null) m.icon.color = lit ? Color.Lerp(color, Color.white, .25f) : Locked;
        }
        readyCount = ready;
        if (strip != null)
        {
            int next = !anyLit ? 0 : ready > 0 ? 2 : 1;
            if (next != stripState) {stripState = next; Paint(strip, next == 0 ? Locked : Manager.UpgradeColor, next == 2 ? 1.3f : next == 1 ? .45f : 0f); }
        }
        if (label == null) return;
        string status;
        if (workshop)
        {
            status = $"MODS  {installed}/{total}";
            if (installed == total) status += "  ·  COMPLETE";
            else if (ready > 0) status += $"  ·  {ready} READY";
            else if (!anyLit) status += "  ·  NEEDS POWER";
            label.color = ready > 0 ? Manager.UpgradeColor : Color.white;
        }
        else if (modules.Count > 0)
        {
            Module m = modules[0]; status = m.state == 0?"OFFLINE · POWER REQUIRED":m.state == 3?"MAXIMUM TIER":$"TIER {m.level}/{m.lamps.Length} · {(m.state==2?"READY":"SCRAP NEEDED")}";
            label.color = m.state == 0 ? Locked : Manager.StationColor(m.kind);
        }
        else return;
        if (label.text != status) label.text = status;
    }

    public void Purchase(CoopMod? kind)
    {
        foreach (Module m in modules) if (!kind.HasValue || m.kind == kind.Value) m.pulseAt = Time.time;
    }

    private void Update()
    {
        float now = Time.time;
        if (now < nextAnimate) return; nextAnimate = now + 1f / 24f;
        Camera cam = Manager.ViewCamera;
        if (cam != null && (cam.transform.position - transform.position).sqrMagnitude > 45f * 45f) return;
        bool motion = !GameSettings.ReducedMotion && HudFeedback.DecorativeMotion;
        foreach (Module m in modules)
        {
            float age = now - m.pulseAt;
            float pulse = age < .85f ? Mathf.Sin(Mathf.Clamp01(age / .85f) * Mathf.PI) : 0f;
            float turn = motion && m.lit ? now * (m.kind == CoopMod.Overcharger ? 68f : 35f) + pulse * 100f : 0f;
            m.rotor.localRotation = m.rest * Quaternion.Euler(0f, 0f, turn);
            m.rotor.localScale = Vector3.one * (1f + (motion?.14f:0f) * pulse);
            float glow = m.lit ? (m.state == 1?.3f:1f) + pulse * .8f : 0f;
            if (Mathf.Abs(glow - m.glow) > .045f) {m.glow = glow; Paint(m.energy, m.lit ? Manager.StationColor(m.kind) : Locked, glow); }
        }
        if (inspectionHead != null)
        {
            float stroke = motion && Manager.Instance != null && Manager.Instance.PowerRestored ? .46f * Mathf.Sin(now * 1.4f) : 0f;
            inspectionHead.localPosition = new Vector3(0f, .21f, -1.59f + stroke);
        }
        if (scan != null)
        {
            bool sweep = motion && readyCount > 0;
            if (scan.enabled != sweep) scan.enabled = sweep;
            if (sweep) scan.transform.localPosition = new Vector3(Mathf.Sin(now * 1.1f) * scanSpan, scanY, scan.transform.localPosition.z);
        }
    }

    private void OnDestroy(){foreach (Mesh mesh in owned) if (mesh != null) Destroy(mesh); }
}
