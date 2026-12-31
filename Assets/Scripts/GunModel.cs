using UnityEngine;

// The gun's machined body, built from GunDesign's parts onto a gun model when it's made (by Weapon,
// and by the menu, menu battle and awards screens). The prefab's old blocks (Body, Grip, Under,
// Barrel) stay as invisible measuring blocks: GunSatellites fits its floating pieces round them and
// DroneHands its hand-orbs, so both work as before.
//
// Driven every frame by the gun's GunSatellites (Drive), which already follows everything about it:
// the player's colour, shots, aiming, the energy cell swap, the energy left and spawn protection.
// It floats the floating parts (the rings round the core, the side modules, the muzzle ring, the
// stock), runs each form's energy behaviour, takes the core out while the cell is swapped (the core
// is the cell: the clamps open wide, the keel slides open and the vents purge before it comes out; the
// clamps snap shut and the core charges up after the fresh one goes in), and adds the glow flare and
// dip of a change of form (GunMorph moves the parts). All views share the finish, the prefab's iron sights and
// scope tube included. Aiming dims the energy accents.
// A player's gun that isn't reshaping, swapping its cell or see-through is drawn as one mesh per finish instead
// of part by part (see Merging).
// Purely cosmetic and worked out from state every machine already has: no network traffic.
public class GunModel : MonoBehaviour
{
    public const string GroupName = "Model";
    // An empty marker under the core, where the cell swap's fresh cell goes in (DroneHands)
    public const string CoreSlotName = "Core Slot";
    // The prefab blocks the rest of the game measures; their renderers are removed
    private static readonly string[] MeasuringBlocks = { "Body", "Grip", "Under", "Barrel" };
    // The prefabs' plain metal materials, still on their sights and scope
    private static readonly string[] PrefabMetals = { "Gun Metal", "Pistol" };

    // How brightly each kind of glowing part glows, times the player's colour
    // (raised after a first look in the game: the parts' lights read dim next to the floating pieces' 2.6)
    private const float CoreGlow = 4.2f, RingGlow = 3.4f, LineGlow = 2.8f, ModuleGlow = 3f, MuzzleGlow = 3.2f, VentGlow = 3.6f, TrimGlow = 2.6f;

    public struct State
    {
        public int skin;
        public float lastShotTime; // Time.time of the last shot, or below 0 if none
        public float aim;          // 0 hip to 1 aiming down the sights
        public float reload;       // progress of the cell swap, 0 to 1, or below 0 when not swapping
        public float loose;        // how loose the floating parts are during the cell swap, 0 to 1
        public float energy;       // energy left, 0 to 1
        public Color color;        // the player's (or team's) colour
        public bool ghost;         // spawn protection: drawn see-through
        public float ghostAlpha;
        public bool world, simple;
        public bool detail;        // the small parts too (your own gun, and display guns)
        public bool merge;         // a player's gun: draw the parts that hold still together
    }

    private class Item
    {
        public GunDesign.Part part;
        public Transform transform;
        public Renderer renderer;
        public MeshFilter mesh;
        public Vector3 position, scale;
        public Quaternion rotation;
        public float phase;
        public Vector3 panelOffset;
        public float ventDelay;
        public bool merged; // drawn inside a merged mesh for now
    }

    private Item[] items;
    // The prefab's iron sights and scope body (its metal blocks that aren't measuring blocks): they keep
    // their meshes but wear the selected finish like the machined parts
    private Renderer[] sightParts;
    private GunDesign.Finish[] sightFinishes;
    private Matrix4x4[] sightPoses; // in the design space
    private GunSatelliteLayout.Form form;
    private MaterialPropertyBlock block;
    private static Material ghostMaterial;
    private bool ghosted, detailShown = true;
    private int skin;
    private bool world, simple;
    private float heat, seenShot = -1f, ringSpin, phase;
    private float formFireInterval = 0.6f;

    public GunSatelliteLayout.Form Form => form;

    // Builds the parts onto a newly made gun model; does nothing if it already has them
    public static GunModel Build(GameObject gun, Gun gunForm)
    {
        if (gun == null) return null;
        GunModel model = gun.GetComponent<GunModel>();
        if (model != null) return model;
        Transform design = gun.transform.Find("Anchor/Design");
        if (design == null) return null;
        model = gun.AddComponent<GunModel>();
        model.form = GunSatelliteLayout.FormOf(gunForm);
        if (gunForm != null) model.formFireInterval = Mathf.Max(0.025f, gunForm.fireRate);
        model.Create(design);
        return model;
    }

    // Where a part comes loose to in the "release" stage of a change of form (GunMorph)
    public Vector3 ReleaseOf(string name)
    {
        if (items == null) return Vector3.zero;
        foreach (Item item in items) if (item.part.name == name) return GunDesign.ReleaseOffset(item.part);
        return Vector3.zero;
    }

    // A sight, scope or merged part this model paints (Player leaves those out of its spawn-protection ghosting)
    public bool Paints(Renderer r)
    {
        if (mergedHolder != null && r.transform.parent == mergedHolder) return true;
        if (sightParts != null) foreach (Renderer part in sightParts) if (part == r) return true;
        return false;
    }

    public bool IsCollapsed(string name)
    {
        if (items == null) return true;
        foreach (Item item in items) if (item.part.name == name) return item.part.Collapsed;
        return true;
    }

    // Thin the machine gun's hood around the existing illuminated aiming point.
    // The crossbars span the new inner width. The bottom stays seated on the rear riser.
    private static void OpenRotarySight(Transform sights)
    {
        if (sights == null) return;
        foreach (Transform piece in sights)
        {
            Vector3 size = piece.localScale;
            switch (piece.name)
            {
                case "Ring Left":
                case "Ring Right":
                    size.x = .007f;
                    break;
                case "Ring Top":
                case "Ring Bottom":
                    size.x = .065f;
                    size.y = .007f;
                    break;
                case "Front Ear Left":
                case "Front Ear Right":
                    size.x = .006f;
                    break;
                case "Front Post":
                    size.x = .011f;
                    piece.localPosition += Vector3.down * ((size.y - .048f) * .5f);
                    size.y = .048f;
                    break;
                case "Front Dot":
                    size.x = size.y = .013f;
                    break;
                default: continue;
            }
            piece.localScale = size;
        }
    }

    private void Create(Transform design)
    {
        block = new MaterialPropertyBlock();
        phase = Random.value * 10f;

        // The old blocks stop being drawn, but keep their shapes for measuring. Removed right away,
        // so a change of form started this frame (GunMorph) doesn't pick them up as parts.
        foreach (string name in MeasuringBlocks)
        {
            Transform measured = design.Find(name);
            Renderer old = measured != null ? measured.GetComponent<Renderer>() : null;
            if (old != null) DestroyImmediate(old);
        }

        if (form == GunSatelliteLayout.Form.Orbit) OpenRotarySight(design.Find("Sights"));
        var sights = new System.Collections.Generic.List<Renderer>();
        foreach (Renderer r in design.GetComponentsInChildren<Renderer>(true))
        {
            Material m = r.sharedMaterial;
            if (r is MeshRenderer && r.sharedMaterials.Length == 1 && m != null && System.Array.IndexOf(PrefabMetals, m.name) >= 0) sights.Add(r);
        }
        sightParts = sights.ToArray();
        sightFinishes = new GunDesign.Finish[sightParts.Length];
        sightPoses = new Matrix4x4[sightParts.Length];
        for (int i = 0; i < sightParts.Length; i++)
        {
            // The scope's tube in the chassis finish, the iron sights in the mechanisms'
            sightFinishes[i] = sightParts[i].name.StartsWith("Scope") ? GunDesign.Finish.Graphite : GunDesign.Finish.Gunmetal;
            sightParts[i].sharedMaterial = GunParts.FinishMaterial(sightFinishes[i]);
            sightParts[i].reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            Matrix4x4 pose = Matrix4x4.identity;
            for (Transform t = sightParts[i].transform; t != design; t = t.parent)
                pose = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * pose;
            sightPoses[i] = pose;
        }

        Transform group = new GameObject(GroupName).transform;
        group.SetParent(design, false);
        int layer = design.gameObject.layer;
        group.gameObject.layer = layer;

        GunDesign.Part[] parts = GunDesign.For(form);
        items = new Item[parts.Length];
        int ventIndex = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            GunDesign.Part part = parts[i];
            GameObject go = new GameObject(part.name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = layer;
            Transform t = go.transform;
            t.SetParent(group, false);
            MeshFilter mesh = go.GetComponent<MeshFilter>();
            mesh.sharedMesh = part.finish == GunDesign.Finish.Glow ? GunParts.MeshOf(part.shape) : GunParts.CloseMesh(part, form);
            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = GunParts.FinishMaterial(part.finish);
            bool glows = part.finish == GunDesign.Finish.Glow;
            renderer.shadowCastingMode = glows || part.detail ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = !glows;
            renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;

            Item item = new Item
            {
                part = part,
                transform = t,
                renderer = renderer,
                mesh = mesh,
                position = part.position,
                rotation = Quaternion.Euler(part.rotation),
                scale = part.size,
                phase = i * 1.37f,
            };
            t.localPosition = item.position;
            t.localRotation = item.rotation;
            t.localScale = item.scale;
            if (part.motion == GunDesign.Motion.Vent)
                item.ventDelay = ventIndex++ * .018f;
            if (part.motion == GunDesign.Motion.Stock || part.motion == GunDesign.Motion.Muzzle)
                item.phase = part.motion == GunDesign.Motion.Stock ? 0f : 1f;
            items[i] = item;
        }

        // Pair by side after construction so the design can reorder parts freely.
        foreach (Item strip in items)
        {
            if (strip.part.motion != GunDesign.Motion.SideModule || strip.part.finish != GunDesign.Finish.Glow) continue;
            foreach (Item panel in items)
            {
                if (panel.part.motion != GunDesign.Motion.SideModule || panel.part.finish == GunDesign.Finish.Glow ||
                    panel.part.side != strip.part.side) continue;
                strip.phase = panel.phase;
                strip.panelOffset = strip.position - panel.position;
                break;
            }
        }

        // Where the cell swap's fresh cell goes in: the bottom of the core's window
        Transform slot = new GameObject(CoreSlotName).transform;
        slot.SetParent(group, false);
        slot.localPosition = new Vector3(GunDesign.CorePosition.x, GunDesign.CorePosition.y - GunDesign.CoreDiameter * 0.5f - 0.03f, GunDesign.CorePosition.z);

        // Until something drives it (a gun with no GunSatellites), glow white
        Drive(new State { lastShotTime = -1f, reload = -1f, energy = 1f, color = Color.white, ghostAlpha = 1f, detail = true });
    }

    #region Every frame

    public void Drive(State s) => Drive(s, Time.time, Time.deltaTime);

    // Back to how a newly built model starts (cool, no shot seen), for a kept model shown again (Weapon)
    internal void Rest()
    {
        heat = 0f;
        seenShot = -1f;
    }

    internal void Drive(State s, float now, float dt)
    {
        if (items == null) return;
        float idle = now + phase;

        // A change of form in progress: GunMorph has already moved the parts this frame, so the
        // floating comes on top of where it put them
        GunMorph morph = GetComponent<GunMorph>();
        float morphT = morph != null ? morph.Progress : 1f;
        bool morphing = morph != null && morphT < 1f;
        float shotAge = s.lastShotTime >= 0f ? now - s.lastShotTime : 100f;
        if (s.lastShotTime > seenShot)
        {
            // The machine gun heats up as it fires
            if (seenShot >= 0f || shotAge < 0.1f) heat = Mathf.Min(1f, heat + 0.12f);
            seenShot = s.lastShotTime;
        }
        heat = Mathf.MoveTowards(heat, 0f, dt * 0.45f);
        float kick = GunSatelliteLayout.Kick(shotAge);
        // Derive the secondary stroke from shot age so replay seeks have no
        // independent animation timers. Leave the simulated shot origin unchanged.
        float travel = Mathf.Clamp01(shotAge / formFireInterval);
        float returnStroke = travel < 1f ? Mathf.Sin(Mathf.PI * travel) : 0f;
        bool reduced = GameSettings.ReducedMotion;
        float motionScale = reduced ? .35f : 1f;

        // Each form's energy: the core's brightness, the vents' and the channels'
        float core, vents, lines;
        switch (form)
        {
            case GunSatelliteLayout.Form.Orbit:
                // Ramps up with sustained fire, and the vents glow with the heat
                core = 0.85f + 0.75f * heat + 0.3f * kick;
                vents = heat;
                lines = .8f + .5f * heat + .35f * kick;
                break;
            case GunSatelliteLayout.Form.Fan:
                // Spent by a blast, then recharges over the time between shots
                float charge = Mathf.SmoothStep(0f, 1f, travel);
                core = 0.18f + 0.82f * charge * charge + 1.7f * kick;
                vents = (1f - charge) * 0.95f + kick;
                lines = 0.4f + 0.6f * charge;
                break;
            case GunSatelliteLayout.Form.Rail:
                // A flash, then a pulse running down the channels
                core = .65f + .35f * travel + 1.55f * kick;
                vents = 0.25f + GunSatelliteLayout.Kick(shotAge - 0.06f);
                lines = 1f + 1.5f * GunSatelliteLayout.Kick(shotAge - 0.03f);
                break;
            default:
                // Steady, with a blip on each shot
                core = 1f + 0.8f * kick;
                vents = 0f;
                lines = 1f + .55f * GunSatelliteLayout.Kick(shotAge - .035f);
                break;
        }

        // A change of form: a flare as the energy activates, dim while the parts move, a flash as
        // they lock, then settling at the new form's level
        float flare = MorphGlow(morphing ? morphT : 1f);
        if (reduced) flare = Mathf.Lerp(1f, flare, .35f);
        // Dimmer as the energy runs down, and almost dark while the cell is out
        float power = (0.3f + 0.7f * Mathf.Clamp01(s.energy)) * Mathf.Lerp(1f, 0.15f, s.loose) * flare;

        // The rings round the core turn faster as the gun works harder, and spin up while transforming
        ringSpin += dt * (1.2f + 6f * heat + 4f * kick + (morphing ? 9f : 0f)) * Mathf.Rad2Deg;
        ringSpin = Mathf.Repeat(ringSpin, 360f);

        // The core is the energy cell: out from when the hand reaches for it until the fresh one
        // clicks in, with a pop as it does
        bool coreOut = s.reload >= DroneHands.ReachSlot && s.reload < DroneHands.Inserted;
        float corePop = !reduced && s.reload >= DroneHands.Inserted ? 1f + 0.18f * (1f - Mathf.Clamp01((s.reload - DroneHands.Inserted) / 0.06f)) : 1f;
        // The cell swap's mechanism: the clamps unlatch (open wide) and the keel slides open just before the
        // hand reaches the cell, and the vents purge as it comes out; at the click the clamps snap
        // shut past their seat and back, and the fresh core charges up while the rings spin up
        float r = s.reload;
        bool swapping = r >= 0f;
        float unlatch = swapping ? Phase(DroneHands.ReachSlot - 0.07f, DroneHands.ReachSlot - 0.01f, r) * (1f - Phase(DroneHands.Inserted - 0.01f, DroneHands.Inserted + 0.03f, r)) : 0f;
        float snap = swapping && !reduced ? Mathf.Sin(Mathf.PI * Mathf.Clamp01((r - DroneHands.Inserted - 0.02f) / 0.06f)) : 0f;
        float purge = swapping && r < DroneHands.PulledOut ? Mathf.Sin(Mathf.PI * Mathf.InverseLerp(DroneHands.ReachSlot - 0.04f, DroneHands.PulledOut, r)) : 0f;
        float recharge = swapping && r >= DroneHands.Inserted ? Phase(DroneHands.Inserted, DroneHands.Back, r) : 1f;
        core *= Mathf.Lerp(0.3f, 1f, recharge);
        lines *= Mathf.Lerp(0.2f, 1f, recharge);
        vents = Mathf.Max(vents, 1.4f * purge);
        ringSpin = Mathf.Repeat(ringSpin + dt * 14f * (1f - recharge) * Mathf.Rad2Deg, 360f);

        UpdateMaterials(s);
        // The small parts only on your own gun (and display guns): other players' are a few metres off
        ShowParts(s.detail, !s.merge || morphing || swapping || ghosted ? Merged.None
            : s.detail ? Merged.Own : s.simple ? Merged.Far : Merged.Near);
        if (merged == Merged.Far)
            Paint(mergedParts[(int)GunDesign.Finish.Glow], s, Mathf.Min(0.5f * (CoreGlow * core + LineGlow * lines) * power, 5f));
        float aimCalm = 1f - 0.5f * s.aim;

        foreach (Item item in items)
        {
            if (item.merged) continue;
            Transform t = item.transform;
            Vector3 position = morphing ? t.localPosition : item.position;
            Quaternion rotation = morphing ? t.localRotation : item.rotation;
            // GunMorph sets every part every frame while it runs, so the floating never builds up
            Vector3 scale = morphing ? t.localScale : item.scale;
            float glow = 0f;
            float wave = Mathf.Sin(idle * 1.7f + item.phase);

            switch (item.part.motion)
            {
                case GunDesign.Motion.Core:
                    scale *= coreOut ? 0f : corePop;
                    glow = CoreGlow * core;
                    break;
                case GunDesign.Motion.CoreRing:
                    float turn = item.part.name.EndsWith("A") ? ringSpin : -ringSpin;
                    rotation *= Quaternion.Euler(0f, 0f, turn);
                    position.z += Mathf.Sin(idle * 2.1f + item.phase) * 0.004f * aimCalm + (coreOut ? (item.part.name.EndsWith("A") ? -0.012f : 0.012f) : 0f);
                    glow = RingGlow * Mathf.Lerp(0.8f, 1.2f, Mathf.Clamp01(core - 0.5f));
                    break;
                case GunDesign.Motion.SideModule:
                {
                    // Floats off the side: breathing, kicked out by a shot, loose during the cell swap
                    float drift = (0.003f * wave + 0.010f * kick) * aimCalm + 0.035f * s.loose;
                    if (form == GunSatelliteLayout.Form.Orbit)
                        position.z -= (.045f * kick + .012f * item.part.side * returnStroke) * motionScale;
                    else if (form == GunSatelliteLayout.Form.Fan)
                        drift += .022f * returnStroke * aimCalm * motionScale;
                    else if (form == GunSatelliteLayout.Form.Rail)
                        position.z -= .035f * returnStroke * motionScale;
                    else position.z -= .016f * kick * motionScale;
                    position.x += item.part.side * drift;
                    position.y += Mathf.Sin(idle * 1.3f + item.phase) * 0.002f - 0.02f * s.loose;
                    // Tipped away from the gun (top edge outwards), never into it
                    if (s.loose > 0f)
                    {
                        Quaternion tilt = Quaternion.Euler(Mathf.Sin(idle * 2.3f + item.phase) * 30f * s.loose, 0f, -item.part.side * 15f * s.loose);
                        position += tilt * item.panelOffset - item.panelOffset;
                        rotation *= tilt;
                    }
                    if (item.part.finish == GunDesign.Finish.Glow) glow = ModuleGlow * (1f + 0.8f * kick);
                    break;
                }
                case GunDesign.Motion.Muzzle:
                {
                    // Short pistol stroke, heavy shotgun recoil and a longer rail extension.
                    float punch = form switch
                    {
                        GunSatelliteLayout.Form.Tight => 0.012f,
                        GunSatelliteLayout.Form.Fan => -0.065f,
                        GunSatelliteLayout.Form.Rail => 0.075f,
                        _ => 0.03f
                    };
                    position.z += Mathf.Sin(idle * 2f + item.phase) * 0.003f * aimCalm + kick * punch * motionScale;
                    if (item.part.shape == GunDesign.Shape.Ring) scale = Vector3.Scale(scale, new Vector3(1f + 0.25f * kick, 1f + 0.25f * kick, 1f));
                    if (item.part.finish == GunDesign.Finish.Glow) glow = MuzzleGlow * (0.8f + 2.5f * kick);
                    break;
                }
                case GunDesign.Motion.Stock:
                    position.z += -kick * 0.02f + Mathf.Sin(idle * 1.1f + item.phase) * 0.002f * aimCalm;
                    if (item.part.finish == GunDesign.Finish.Glow) glow = TrimGlow * (1f + kick);
                    break;
                case GunDesign.Motion.None when unlatch > 0f || snap > 0f:
                    if (item.part.name.StartsWith("Core Clamp"))
                    {
                        // Open wide and ease off the core, staying in the window, then clamp down
                        // past the seat at the click
                        float away = item.part.position.z >= GunDesign.CorePosition.z ? 1f : -1f;
                        position.z -= away * 0.006f * unlatch * motionScale;
                        float open = 1f + (0.16f * unlatch - 0.05f * snap) * motionScale;
                        scale = Vector3.Scale(scale, new Vector3(open, open, 1f));
                    }
                    else if (item.part.name == "Receiver Keel")
                    {
                        // Slides forward and down, opening the bottom of the window to the cell
                        position += new Vector3(0f, -0.012f * unlatch + 0.003f * snap, 0.05f * unlatch) * motionScale;
                    }
                    if (item.part.finish == GunDesign.Finish.Glow) glow = TrimGlow;
                    break;
                case GunDesign.Motion.Vent:
                    // A short wave travels to the muzzle, then the usual thermal glow remains.
                    float pulse = s.detail && !morphing && !swapping && !reduced
                        ? GunSatelliteLayout.Kick(shotAge - item.ventDelay) : 0f;
                    glow = VentGlow * (vents + .48f * pulse * (1f - s.aim));
                    break;
                case GunDesign.Motion.Line:
                    glow = LineGlow * lines;
                    break;
                default:
                    if (item.part.finish == GunDesign.Finish.Glow) glow = TrimGlow;
                    break;
            }

            t.localPosition = position;
            t.localRotation = rotation;
            t.localScale = scale;

            if (item.part.finish == GunDesign.Finish.Glow)
            {
                // First-person and replay viewmodels retain their energy accents without
                // flooding the sight or nearby geometry with bloom.
                float viewGlow = s.detail ? Mathf.Lerp(0.82f, 0.52f, Mathf.Clamp01(s.aim)) : 1f;
                if (item.part.motion == GunDesign.Motion.Line) viewGlow *= .8f;
                Paint(item.renderer, s, Mathf.Min(glow * power * viewGlow, 5f));
            }
            else if (ghosted) Paint(item.renderer, GunParts.FinishColor(item.part.finish, skin), Color.black, s.ghostAlpha);
        }
        if (ghosted)
            for (int i = 0; i < sightParts.Length; i++)
                if (sightParts[i] != null) Paint(sightParts[i], GunParts.FinishColor(sightFinishes[i], skin), Color.black, s.ghostAlpha);
    }

    // The glow's level through a change of form (t 0 to 1)
    private static float MorphGlow(float t)
    {
        if (t >= 1f) return 1f;
        // 1. Energy activation: a flare
        if (t < 0.2f) return 1f + 1.3f * Mathf.Sin(Mathf.PI * t / 0.2f);
        // 2-3. Release and reconfiguration: dimmed while the parts move
        if (t < 0.78f) return Mathf.Lerp(1f, 0.55f, Mathf.SmoothStep(0f, 1f, (t - 0.2f) / 0.1f));
        // 4. Lock: a flash as the parts seat
        if (t < 0.9f) return 0.55f + 1.1f * Mathf.Sin(Mathf.PI * (t - 0.78f) / 0.12f);
        // 5. Stabilisation: settling to the new form's level
        return Mathf.Lerp(0.55f, 1f, Mathf.SmoothStep(0f, 1f, (t - 0.9f) / 0.1f));
    }

    private static float Phase(float from, float to, float t) => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(from, to, t));

    // The selected materials, or the see-through one while
    // spawn protected
    private void UpdateMaterials(State s)
    {
        if (s.simple != simple || s.detail != detailShown)
        {
            simple = s.simple;
            foreach (Item item in items)
                if (item.part.finish != GunDesign.Finish.Glow)
                    item.mesh.sharedMesh = simple ? GunParts.MeshOf(item.part.shape) :
                        s.detail ? GunParts.CloseMesh(item.part, form) : GunParts.WeaponMesh(item.part.shape);
        }
        if (s.ghost == ghosted && s.skin == skin && s.world == world) return;
        if (s.ghost)
        {
            if (ghostMaterial == null) ghostMaterial = Resources.Load<Material>("ProtectionGhost");
            if (ghostMaterial == null) return;
        }
        ghosted = s.ghost;
        skin = s.skin;
        world = s.world;
        foreach (Item item in items)
        {
            GunDesign.Finish finish = item.part.finish;
            item.renderer.lightProbeUsage = world ? UnityEngine.Rendering.LightProbeUsage.BlendProbes : UnityEngine.Rendering.LightProbeUsage.Off;
            item.renderer.sharedMaterial = ghosted ? ghostMaterial : GunParts.FinishMaterial(finish, skin, world);
            if (!ghosted && finish != GunDesign.Finish.Glow) item.renderer.SetPropertyBlock(null);
        }
        for (int i = 0; i < sightParts.Length; i++)
        {
            Renderer r = sightParts[i];
            if (r == null) continue;
            r.lightProbeUsage = world ? UnityEngine.Rendering.LightProbeUsage.BlendProbes : UnityEngine.Rendering.LightProbeUsage.Off;
            r.sharedMaterial = ghosted ? ghostMaterial : GunParts.FinishMaterial(sightFinishes[i], skin, world);
            if (!ghosted) r.SetPropertyBlock(null);
        }
    }

    private void Paint(Renderer r, State s, float glow)
    {
        Color c = s.color;
        Color tint = Color.Lerp(c * 0.35f, c, Mathf.Clamp01(glow / 2f));
        Paint(r, tint, c * glow, ghosted ? s.ghostAlpha : 1f);
    }

    private void Paint(Renderer r, Color color, Color emission, float alpha)
    {
        r.GetPropertyBlock(block);
        color.a = alpha;
        block.SetColor("_BaseColor", color);
        block.SetColor("_Color", color);
        block.SetColor("_EmissionColor", emission);
        r.SetPropertyBlock(block);
    }

    #endregion

    #region Merging

    // Every part is a draw of its own, and another for its ink: some forty for each gun in view, which a
    // browser's single thread pays for whatever the resolution. So a settled player's gun draws the parts that
    // hold still as one mesh per finish. None while the parts move (a change of form, the cell swap) or are
    // see-through.
    private enum Merged
    {
        None,
        Own,  // your own gun: every part without a motion, the small ones too
        Near, // another player's: every part without a motion
        Far,  // another player's beyond GunSatellites' simple-mesh distance: all of it, its lights as one glow
    }

    private const int FinishCount = (int)GunDesign.Finish.Ceramic + 1;
    // Shared by every gun of the same form
    private static readonly System.Collections.Generic.Dictionary<(GunSatelliteLayout.Form, Merged, GunDesign.Finish), Mesh> mergedMeshes =
        new System.Collections.Generic.Dictionary<(GunSatelliteLayout.Form, Merged, GunDesign.Finish), Mesh>();

    private Merged merged;
    private Transform mergedHolder;
    private Renderer[] mergedParts; // by finish
    private MeshFilter[] mergedFilters;
    private int mergedSkin = -1;
    private bool mergedWorld;

    // Draws every part on its own again until the next Drive (GunMorph, which moves and copies them)
    internal void Unmerge()
    {
        if (items != null) ShowParts(detailShown, Merged.None);
    }

    private static bool InMerge(GunDesign.Part part, Merged set)
    {
        if (set == Merged.None || part.Collapsed || (part.detail && set != Merged.Own)) return false;
        return set == Merged.Far || (part.finish != GunDesign.Finish.Glow && part.motion == GunDesign.Motion.None);
    }

    private void ShowParts(bool detail, Merged set)
    {
        if (detail != detailShown || set != merged)
        {
            detailShown = detail;
            foreach (Item item in items)
            {
                item.merged = InMerge(item.part, set);
                item.renderer.enabled = !item.merged && (detail || !item.part.detail);
            }
            foreach (Renderer r in sightParts) if (r != null) r.enabled = set == Merged.None;
            if (set == Merged.None && mergedHolder != null) mergedHolder.gameObject.SetActive(false);
        }
        else if (set == Merged.None || (mergedSkin == skin && mergedWorld == world)) return;
        merged = set;
        if (set == Merged.None) return;

        if (mergedHolder == null) CreateMerged();
        mergedHolder.gameObject.SetActive(true);
        mergedSkin = skin;
        mergedWorld = world;
        for (int i = 0; i < FinishCount; i++)
        {
            GunDesign.Finish finish = (GunDesign.Finish)i;
            mergedFilters[i].sharedMesh = MergedMesh(set, finish);
            mergedParts[i].enabled = mergedFilters[i].sharedMesh != null;
            mergedParts[i].sharedMaterial = GunParts.FinishMaterial(finish, skin, world, true);
            mergedParts[i].lightProbeUsage = world ? UnityEngine.Rendering.LightProbeUsage.BlendProbes : UnityEngine.Rendering.LightProbeUsage.Off;
        }
    }

    // Beside the design space rather than in it, so GunMorph (which reshapes every part under it) leaves these alone
    private void CreateMerged()
    {
        Transform group = items[0].transform.parent, design = group.parent;
        mergedHolder = new GameObject("Merged Model").transform;
        mergedHolder.gameObject.layer = group.gameObject.layer;
        mergedHolder.SetParent(design.parent, false);
        mergedHolder.SetLocalPositionAndRotation(design.localPosition, design.localRotation);
        mergedHolder.localScale = design.localScale;
        mergedParts = new Renderer[FinishCount];
        mergedFilters = new MeshFilter[FinishCount];
        for (int i = 0; i < FinishCount; i++)
        {
            GameObject go = new GameObject("Merged " + (GunDesign.Finish)i, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = group.gameObject.layer;
            go.transform.SetParent(mergedHolder, false);
            bool glows = (GunDesign.Finish)i == GunDesign.Finish.Glow;
            Renderer r = go.GetComponent<Renderer>();
            r.shadowCastingMode = glows ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
            r.receiveShadows = !glows;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            mergedParts[i] = r;
            mergedFilters[i] = go.GetComponent<MeshFilter>();
        }
    }

    // Null if no part in this set has the finish
    private Mesh MergedMesh(Merged set, GunDesign.Finish finish)
    {
        var key = (form, set, finish);
        if (mergedMeshes.TryGetValue(key, out Mesh mesh) && mesh != null) return mesh;
        var pieces = new System.Collections.Generic.List<(Mesh, Matrix4x4)>();
        foreach (Item item in items)
        {
            if (item.part.finish != finish || !InMerge(item.part, set)) continue;
            Mesh shape = finish == GunDesign.Finish.Glow || set == Merged.Far ? GunParts.MeshOf(item.part.shape)
                : set == Merged.Own ? GunParts.CloseMesh(item.part, form) : GunParts.WeaponMesh(item.part.shape);
            pieces.Add((shape, Matrix4x4.TRS(item.position, item.rotation, item.scale)));
        }
        for (int i = 0; i < sightParts.Length; i++)
            if (sightFinishes[i] == finish && sightParts[i] != null)
                pieces.Add((sightParts[i].GetComponent<MeshFilter>().sharedMesh, sightPoses[i]));
        if (pieces.Count == 0) return null;
        mesh = GunParts.Merge("Gun " + form + " " + set + " " + finish, pieces);
        mergedMeshes[key] = mesh;
        return mesh;
    }

    #endregion
}
