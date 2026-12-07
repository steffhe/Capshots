using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

// Cosmetic equipment display attached to existing console housings. All animated components
// use cached meshes and local state only. No collider, purchase trigger or networked field.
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
        float z = tall ? halfDepth + .035f : -.20f;
        for (int i = 0; i < 6; i++)
            machine.BuildModule((CoopMod)i, new Vector3((i - 2.5f) * spacing, y, z), scale);
        machine.BuildLabel(new Vector3(0f, y - .32f, z + .08f), width, .16f);
        machine.ShowState(false, 0, 0);
        return machine;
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

    private void BuildModule(CoopMod kind, Vector3 pos, float scale)
    {
        var root = new GameObject(kind.ToString()){layer = gameObject.layer}.transform;
        root.SetParent(transform, false); root.localPosition = pos; root.localScale = Vector3.one * scale;
        Quaternion id = Quaternion.identity;
        var shell = GunDesign.Shape.Chamfer; var ring = GunDesign.Shape.Ring; var rod = GunDesign.Shape.Cylinder;
        Color color = Manager.StationColor(kind);
        var staticParts = new List<Renderer>();
        Renderer Fixed(string name, GunDesign.Shape shape, Vector3 p, Vector3 size, Quaternion q, Color tint)
        { var r = Part(root, name, shape, p, size, q, tint); staticParts.Add(r); return r; }
        Fixed("Recessed chassis", shell, new Vector3(0, 0, -.025f), new Vector3(.92f, .81f, .12f), id, Ink);
        Fixed("Upper clamp", shell, new Vector3(0, .36f, .035f), new Vector3(.82f, .12f, .13f), id, Steel);
        Fixed("Lower clamp", shell, new Vector3(0, -.36f, .035f), new Vector3(.82f, .12f, .13f), id, Steel);
        var rotor = new GameObject("Mechanism"){layer = gameObject.layer}.transform;
        rotor.SetParent(root, false); rotor.localPosition = new Vector3(0, 0, .095f);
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
        foreach (Color tint in new[]{Ink, Steel, Ceramic})
        {
            var list = new List<CombineInstance>(); var remove = new List<GameObject>();
            foreach (Renderer r in staticParts)
            {
                r.GetPropertyBlock(block);
                if (block.GetColor("_BaseColor") != tint) continue;
                list.Add(new CombineInstance {mesh = r.GetComponent<MeshFilter>().sharedMesh, transform = root.worldToLocalMatrix * r.transform.localToWorldMatrix});
                remove.Add(r.gameObject);
            }
            if (list.Count == 0) continue;
            var mesh = new Mesh{name ="Station housing "+kind}; mesh.CombineMeshes(list.ToArray(), true, true); owned.Add(mesh); mesh.UploadMeshData(true);
            var go = new GameObject("Machined housing", typeof(MeshFilter), typeof(MeshRenderer)){layer = gameObject.layer};
            go.transform.SetParent(root, false); go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r2 = go.GetComponent<MeshRenderer>(); r2.sharedMaterial = DroneBody.TrimMaterial;
            r2.shadowCastingMode = ShadowCastingMode.Off; r2.receiveShadows = false; Paint(r2, tint, 0);
            foreach (var old in remove) {old.SetActive(false); Destroy(old); }
        }
        int max = StationRules.Definition(kind).MaxLevel;
        var lamps = new Renderer[max];
        for (int i = 0; i < max; i++) lamps[i] = Part(root,"Tier "+(i + 1), shell, new Vector3((i - (max - 1) * .5f) * .20f, -.24f, .16f), new Vector3(.15f, .07f, .035f), id, Locked, true);
        var glyph = new GameObject("Equipment identity"){layer = gameObject.layer};
        glyph.transform.SetParent(root, false);
        glyph.transform.localPosition = new Vector3(0, .24f, .21f);
        glyph.transform.localScale = Vector3.one * .17f;
        var icon = glyph.AddComponent<SpriteRenderer>();
        icon.sprite = UITheme.EquipmentIcon((int)kind, true);
        icon.color = color;
        icon.shadowCastingMode = ShadowCastingMode.Off;
        modules.Add(new Module{kind = kind, rotor = rotor, energy = energy, lamps = lamps, icon = icon, rest = rotor.localRotation});
    }

    private void BuildLabel(Vector3 position, float width, float height)
    {
        var go = new GameObject("Local equipment status"){layer = gameObject.layer}; go.transform.SetParent(transform, false);
        go.transform.localPosition = position; go.transform.localRotation = Quaternion.Euler(0, 180, 0);
        label = go.AddComponent<TextMeshPro>(); UITheme.SetWorldFont(label);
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
        foreach (Module m in modules)
        {
            ModDefinition def = StationRules.Definition(m.kind);
            int level = Mathf.Clamp(StationRules.Level(packed, m.kind), 0, def.MaxLevel);
            bool lit = powered || !def.NeedsPower;
            bool affordable = StationRules.CanBuy(packed, m.kind, scrap, powered);
            int state = !lit ? 0 : level >= def.MaxLevel ? 3 : affordable ? 2 : 1;
            installed += level; total += def.MaxLevel; if (affordable) ready++;
            if (m.state == state && m.level == level) continue;
            m.state = state; m.level = level; m.lit = lit; m.glow = -1;
            Color color = Manager.StationColor(m.kind);
            for (int i = 0; i < m.lamps.Length; i++) Paint(m.lamps[i], !lit ? Locked : i < level ? color : Locked, i < level && lit ? 1.4f : 0f);
            Paint(m.energy, lit ? color : Locked, lit ? (state == 1?.3f:1f) : 0f);
            if (m.icon != null) m.icon.color = lit ? Color.Lerp(color, Color.white, .25f) : Locked;
        }
        if (label == null) return;
        string status;
        if (workshop) status = ready > 0?$"MODS  {installed}/{total}   ·   {ready} READY":$"MODS  {installed}/{total}   ·   {(installed==total?"COMPLETE":"NOT READY")}";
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
        Camera cam = Camera.main;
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
    }

    private void OnDestroy(){foreach (Mesh mesh in owned) if (mesh != null) Destroy(mesh); }
}
