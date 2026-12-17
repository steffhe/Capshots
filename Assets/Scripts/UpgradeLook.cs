using System.Collections.Generic;
using UnityEngine;

// Outbreak's build, shown on the drone and its gun so teammates can read it at a glance:
//  - Drone modifications (Workshop mods and the Weapon Overcharger): a lit bar each round the back
//    of the belt, in its station's colour, taller with each level.
//  - Upgrade cards: gold rings circling the belt, one per build tier (CoopRules.BuildTier); they go
//    out while downed. Every card also bolts a physical part onto the gun (BuildCardParts): plates,
//    cells, prongs, fins, a reticle, a bayonet and so on, one per level for multi-level cards, and a
//    form card's part shows only on its own form (Momentum's fins spin).
//  - Gun: the held form's own damage card adds gold collars floating ahead of the muzzle, one per
//    level, and the Overcharger cyan coils past them, one per tier. (Tracers already lean towards
//    the Overcharger's colour: Weapon.ShotColor.) Gun parts are left off during spawn protection,
//    which draws the rest see-through, and off your own gun while you aim down the sights.
// Added by Player in Outbreak, on every machine and for bots too. Worked out from PlayerStats'
// Upgrades and Mods, which Fusion already syncs to everyone (Manager.Stats), so it sends nothing and
// follows rejoining and host migration. Cheap: a few small parts built once, one shared material per
// colour (no property blocks, so the SRP batcher keeps them), changed only when the build changes.
public class UpgradeLook : MonoBehaviour
{
    private static readonly Color CardGold = new Color(1f, 0.78f, 0.32f);
    private const int MaxTier = 3, MaxCollars = 3;
    private static int ModCount => StationRules.ModCount;
    private static readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();

    private sealed class DroneLook
    {
        public DroneBody drone;
        public Renderer[] bars;
        public Transform halo;
        public Renderer[] rings;
    }

    private sealed class GunLook
    {
        public Transform holder;
        public GunSatelliteLayout.Form form;
        public float radius;
        public Renderer[] collars, coils;
        public readonly List<CardPart> cards = new List<CardPart>();
        public Transform spinner;
    }

    private struct CardPart
    {
        public Renderer renderer;
        public CoopUpgrade card;
        public int level;
    }

    private Player player;
    private Weapon weapon;
    private readonly List<DroneLook> drones = new List<DroneLook>();
    private readonly Dictionary<GameObject, GunLook> guns = new Dictionary<GameObject, GunLook>();
    private long shownUpgrades = -1;
    private int shownMods = -1;
    private bool shownDowned, shownGunHidden;
    private GameObject shownGun;
    private float phase;

    public static UpgradeLook Attach(Player owner, DroneBody[] bodies)
    {
        UpgradeLook look = owner.gameObject.AddComponent<UpgradeLook>();
        look.player = owner;
        look.weapon = owner.GetComponent<Weapon>();
        look.phase = Random.value * 10f;
        foreach (DroneBody drone in bodies)
        {
            if (drone != null && drone.AnchorRoot != null) look.drones.Add(look.Build(drone));
        }
        return look;
    }

    #region Build

    private DroneLook Build(DroneBody drone)
    {
        Transform root = drone.AnchorRoot;
        float r = drone.ShellRadius;
        var look = new DroneLook { drone = drone, bars = new Renderer[ModCount], rings = new Renderer[MaxTier] };

        // Mod bars round the back half of the belt (the chest light is at the front, +z)
        for (int i = 0; i < ModCount; i++)
        {
            Renderer bar = DroneBody.Part(root, "Mod Bar", PrimitiveType.Cube, Glow(Manager.StationColor((CoopMod)i), 3f),
                Vector3.zero, Vector3.one, false, new Vector3(0f, BarAngle(i), 0f));
            bar.enabled = false;
            look.bars[i] = bar;
        }

        look.halo = Holder("Upgrade Halo", root, new Vector3(0f, drone.BeltY + 0.02f, 0f));
        Material gold = Glow(CardGold, 2.6f);
        for (int i = 0; i < MaxTier; i++)
        {
            Renderer ring = MeshPart(look.halo, "Upgrade Ring", PlayerCap.Torus(0.05f), gold);
            ring.transform.localRotation = Quaternion.Euler(i == 0 ? 0f : 14f * (i == 1 ? 1f : -1f), 0f, i == 0 ? 0f : 9f);
            ring.transform.localScale = Vector3.one * (r + 0.08f + 0.03f * i);
            ring.enabled = false;
            look.rings[i] = ring;
        }

        return look;
    }

    private GunLook Build(GameObject gun)
    {
        GunModel model = gun.GetComponent<GunModel>();
        Transform design = gun.transform.Find("Anchor/Design");
        if (model == null || design == null) return null;
        GunDesign.Part muzzle = GunDesign.Find(model.Form, "Muzzle");
        var look = new GunLook
        {
            form = model.Form,
            radius = Mathf.Max(0.04f, Mathf.Max(muzzle.size.x, muzzle.size.y) * 0.5f),
            collars = new Renderer[MaxCollars],
            coils = new Renderer[StationRules.MaxOverchargeTier],
        };
        // Beside the design space rather than in it, so GunMorph (which reshapes every part under
        // Design) leaves the rings alone: they just come with the form
        Transform space = Holder("Upgrade Space", design.parent, design.localPosition);
        space.localRotation = design.localRotation;
        space.localScale = design.localScale;
        look.holder = Holder("Upgrade Rings", space, muzzle.position);
        Mesh torus = PlayerCap.Torus(0.25f);
        for (int i = 0; i < MaxCollars; i++) look.collars[i] = GunRing(look, torus, Glow(CardGold, 2.8f), "Upgrade Collar " + i);
        Material cyan = Glow(Manager.StationColor(CoopMod.Overcharger), 3.4f);
        for (int i = 0; i < look.coils.Length; i++) look.coils[i] = GunRing(look, torus, cyan, "Overcharge Coil " + i);
        BuildCardParts(look, Holder("Card Parts", space, Vector3.zero), muzzle);
        return look;
    }

    // Card colours: gold for damage, the energy core's cyan, health green, danger red, plasma magenta,
    // capshot, and dark gunmetal for plain armour
    private static readonly Color Metal = new Color(0.2f, 0.21f, 0.24f), Energy = new Color(0.35f, 0.9f, 1f),
        Medic = new Color(0.35f, 1f, 0.5f), Danger = new Color(1f, 0.22f, 0.18f), Plasma = new Color(1f, 0.35f, 0.9f),
        Heat = new Color(1f, 0.55f, 0.15f), Bolt = new Color(0.6f, 0.85f, 1f), Void = new Color(0.75f, 0.4f, 1f);

    // One physical part (or a few) per card, in the gun's design space (+z out of the muzzle, +y up):
    // floating round the receiver, shroud and muzzle like the gun's own satellites, never on the
    // sights' line except while not aiming (the parts hide on your own gun while you aim).
    private static void BuildCardParts(GunLook look, Transform root, GunDesign.Part muzzle)
    {
        const float x = GunDesign.X, top = GunDesign.Top;
        GunSatelliteLayout.Form form = look.form;
        GunDesign.Part shroud = GunDesign.Find(form, "Shroud");
        float shW = shroud.size.x * 0.5f, shTop = shroud.position.y + shroud.size.y * 0.5f, shBottom = shroud.position.y - shroud.size.y * 0.5f;
        float shBack = shroud.position.z - shroud.size.z * 0.5f, shFront = shroud.position.z + shroud.size.z * 0.5f, shMid = shroud.position.z;
        float shLength = shFront - shBack;
        Vector3 m = muzzle.position;
        float mr = look.radius;
        Material metal = Glow(Metal, 0.3f), gold = Glow(CardGold, 2.6f), energy = Glow(Energy, 3f), medic = Glow(Medic, 2.6f),
            danger = Glow(Danger, 2.8f), plasma = Glow(Plasma, 3f), heat = Glow(Heat, 3f), bolt = Glow(Bolt, 3.4f),
            capshot = Glow(UITheme.Capshot, 3f), voidGlow = Glow(Void, 3.2f);

        void Add(CoopUpgrade card, int level, PrimitiveType type, Material material, Vector3 position, Vector3 scale, Vector3 euler = default)
        {
            Renderer part = DroneBody.Part(root, card + " " + level, type, material, position, scale, false, euler);
            part.enabled = false;
            look.cards.Add(new CardPart { renderer = part, card = card, level = level });
        }
        void Pair(CoopUpgrade card, int level, PrimitiveType type, Material material, float sideX, Vector3 at, Vector3 scale, Vector3 euler = default)
        {
            for (int s = -1; s <= 1; s += 2) Add(card, level, type, material, new Vector3(x + s * sideX, at.y, at.z), scale, euler);
        }

        // Reinforced Shell: armour plates floating off the rear housing, a pair per level
        for (int i = 1; i <= 2; i++) Pair(CoopUpgrade.ReinforcedShell, i, PrimitiveType.Cube, metal, 0.105f, new Vector3(0f, 0.30f, 0.80f + 0.075f * i), new Vector3(0.014f, 0.13f, 0.065f));
        // Supercapacitor: spare energy cells beside the shroud's rear, a pair per level
        for (int i = 1; i <= 2; i++) Pair(CoopUpgrade.Supercapacitor, i, PrimitiveType.Cylinder, energy, shW + 0.035f, new Vector3(0f, shroud.position.y - 0.02f, shBack + 0.03f + 0.07f * i), new Vector3(0.035f, 0.03f, 0.035f));
        // Turbo Thrusters: little nozzles under the rear housing pointing back, a pair per level
        for (int i = 1; i <= 2; i++) Pair(CoopUpgrade.TurboThrusters, i, PrimitiveType.Cylinder, heat, 0.025f + 0.035f * (i - 1), new Vector3(0f, 0.18f, 0.84f), new Vector3(0.026f, 0.035f, 0.026f), new Vector3(90f, 0f, 0f));
        // Slide Boost: a skid with a glowing edge under the shroud
        Add(CoopUpgrade.SlideBoost, 1, PrimitiveType.Cube, metal, new Vector3(x, shBottom - 0.03f, shMid), new Vector3(0.03f, 0.01f, shLength * 0.8f));
        Add(CoopUpgrade.SlideBoost, 1, PrimitiveType.Cube, heat, new Vector3(x, shBottom - 0.037f, shMid), new Vector3(0.034f, 0.004f, shLength * 0.7f));
        // Field Medic: a green cross floating above the rear housing
        Add(CoopUpgrade.FieldMedic, 1, PrimitiveType.Cube, medic, new Vector3(x, top + 0.06f, 0.84f), new Vector3(0.012f, 0.07f, 0.022f));
        Add(CoopUpgrade.FieldMedic, 1, PrimitiveType.Cube, medic, new Vector3(x, top + 0.06f, 0.84f), new Vector3(0.012f, 0.022f, 0.07f));
        // Plasma Specialist: a launcher tube along the left of the shroud
        Add(CoopUpgrade.PlasmaSpecialist, 1, PrimitiveType.Cylinder, plasma, new Vector3(x - shW - 0.04f, shBottom + 0.02f, shMid), new Vector3(0.04f, shLength * 0.35f, 0.04f), new Vector3(90f, 0f, 0f));
        // Chain Reaction: a tesla coil on the receiver's front, a rod with a crackling orb
        Add(CoopUpgrade.ChainReaction, 1, PrimitiveType.Cylinder, metal, new Vector3(x, top + 0.035f, 1.40f), new Vector3(0.012f, 0.035f, 0.012f));
        Add(CoopUpgrade.ChainReaction, 1, PrimitiveType.Sphere, bolt, new Vector3(x, top + 0.08f, 1.40f), Vector3.one * 0.04f);
        // Adaptive Core: a gold ring round the energy core, seen through the receiver's window
        Renderer core = MeshPart(root, "AdaptiveCore 1", PlayerCap.Torus(0.18f), gold);
        core.transform.localPosition = GunDesign.CorePosition;
        core.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        core.transform.localScale = Vector3.one * (GunDesign.CoreDiameter * 0.68f);
        core.enabled = false;
        look.cards.Add(new CardPart { renderer = core, card = CoopUpgrade.AdaptiveCore, level = 1 });
        // Emergency Repair: a red canister clipped under the right of the receiver
        Add(CoopUpgrade.EmergencyRepair, 1, PrimitiveType.Cylinder, danger, new Vector3(x + 0.1f, 0.19f, 1.08f), new Vector3(0.034f, 0.04f, 0.034f), new Vector3(90f, 0f, 0f));
        // Last Stand: red stripes down the top of the shroud's sides
        Pair(CoopUpgrade.LastStand, 1, PrimitiveType.Cube, danger, shW + 0.005f, new Vector3(0f, shTop - 0.02f, shMid), new Vector3(0.006f, 0.012f, shLength * 0.7f));
        // Scavenger: a gold magnet claw under the muzzle
        Pair(CoopUpgrade.Scavenger, 1, PrimitiveType.Cube, gold, 0.03f, new Vector3(0f, m.y - mr - 0.05f, m.z - 0.05f), new Vector3(0.012f, 0.05f, 0.012f));
        Add(CoopUpgrade.Scavenger, 1, PrimitiveType.Cube, gold, new Vector3(x, m.y - mr - 0.075f, m.z - 0.05f), new Vector3(0.072f, 0.012f, 0.012f));
        // Arc Capshot: twin prongs either side of the muzzle, pointing forwards
        Pair(CoopUpgrade.ArcCapshot, 1, PrimitiveType.Cube, capshot, mr + 0.03f, new Vector3(0f, m.y, m.z + 0.02f), new Vector3(0.012f, 0.012f, 0.11f));
        // Revive Pulse: a green emitter dish on the right of the shroud's front
        Renderer dish = MeshPart(root, "RevivePulse 1", PlayerCap.Torus(0.3f), medic);
        dish.transform.localPosition = new Vector3(x + shW + 0.03f, shroud.position.y, shFront - 0.07f);
        dish.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        dish.transform.localScale = Vector3.one * 0.05f;
        dish.enabled = false;
        look.cards.Add(new CardPart { renderer = dish, card = CoopUpgrade.RevivePulse, level = 1 });
        // Siphon Core: a red vial lying above the rear housing
        Add(CoopUpgrade.SiphonCore, 1, PrimitiveType.Cylinder, danger, new Vector3(x, top + 0.035f, 0.95f), new Vector3(0.026f, 0.05f, 0.026f), new Vector3(90f, 0f, 0f));
        // Reactive Plating: orange plates floating low on the shroud's sides
        Pair(CoopUpgrade.ReactivePlating, 1, PrimitiveType.Cube, heat, shW + 0.03f, new Vector3(0f, shBottom + 0.035f, shFront - 0.13f), new Vector3(0.01f, 0.055f, 0.09f));
        // Calibration: gold fins along the top of the shroud, one per level
        for (int i = 1; i <= 3; i++) Add(CoopUpgrade.Calibration, i, PrimitiveType.Cube, gold, new Vector3(x, shTop + 0.012f, shBack + 0.04f + 0.05f * i), new Vector3(0.045f, 0.012f, 0.018f));
        // Headhunter: a red reticle ring floating over the receiver
        Renderer reticle = MeshPart(root, "Headhunter 1", PlayerCap.Torus(0.14f), danger);
        reticle.transform.localPosition = new Vector3(x, top + 0.075f, 1.10f);
        reticle.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
        reticle.transform.localScale = Vector3.one * 0.045f;
        reticle.enabled = false;
        look.cards.Add(new CardPart { renderer = reticle, card = CoopUpgrade.Headhunter, level = 1 });
        Add(CoopUpgrade.Headhunter, 1, PrimitiveType.Sphere, danger, new Vector3(x, top + 0.075f, 1.10f), Vector3.one * 0.012f);
        // Executioner: a bayonet under the muzzle with a red edge
        Add(CoopUpgrade.Executioner, 1, PrimitiveType.Cube, metal, new Vector3(x, shBottom - 0.015f, shFront + 0.06f), new Vector3(0.008f, 0.03f, 0.18f));
        Add(CoopUpgrade.Executioner, 1, PrimitiveType.Cube, danger, new Vector3(x, shBottom - 0.032f, shFront + 0.06f), new Vector3(0.01f, 0.005f, 0.17f));
        // Form cards' own parts, only on their form
        switch (form)
        {
            case GunSatelliteLayout.Form.Fan:
                // Point Blank: four flared petals round the muzzle
                for (int i = 0; i < 4; i++)
                {
                    float a = (45f + 90f * i) * Mathf.Deg2Rad;
                    Vector3 offset = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (mr + 0.02f);
                    Add(CoopUpgrade.PointBlank, 1, PrimitiveType.Cube, heat, m + offset + Vector3.forward * 0.035f, new Vector3(0.014f, 0.014f, 0.07f),
                        new Vector3(-Mathf.Sin(a) * 25f, Mathf.Cos(a) * 25f, 0f));
                }
                break;
            case GunSatelliteLayout.Form.Tight:
                // Hollow Point: a glowing orange ring inside the muzzle
                Renderer hollow = MeshPart(root, "HollowPoint 1", PlayerCap.Torus(0.3f), heat);
                hollow.transform.localPosition = m + Vector3.forward * 0.012f;
                hollow.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                hollow.transform.localScale = Vector3.one * (mr * 0.65f);
                hollow.enabled = false;
                look.cards.Add(new CardPart { renderer = hollow, card = CoopUpgrade.HollowPoint, level = 1 });
                break;
            case GunSatelliteLayout.Form.Orbit:
                // Momentum: gold fins spinning round the barrel behind the muzzle
                look.spinner = Holder("Momentum Spinner", root, new Vector3(x, m.y, m.z - 0.12f));
                for (int i = 0; i < 3; i++)
                {
                    float a = 120f * i * Mathf.Deg2Rad;
                    Renderer fin = DroneBody.Part(look.spinner, "Momentum 1", PrimitiveType.Cube, gold,
                        new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (mr + 0.03f), new Vector3(0.012f, 0.03f, 0.06f), false, new Vector3(0f, 0f, 120f * i + 90f));
                    fin.enabled = false;
                    look.cards.Add(new CardPart { renderer = fin, card = CoopUpgrade.Momentum, level = 1 });
                }
                break;
            case GunSatelliteLayout.Form.Rail:
                // Deadeye: a long glowing lens tube riding over the receiver
                Add(CoopUpgrade.Deadeye, 1, PrimitiveType.Cylinder, metal, new Vector3(x, top + 0.06f, 1.28f), new Vector3(0.045f, 0.16f, 0.045f), new Vector3(90f, 0f, 0f));
                Add(CoopUpgrade.Deadeye, 1, PrimitiveType.Cylinder, energy, new Vector3(x, top + 0.06f, 1.445f), new Vector3(0.04f, 0.006f, 0.04f), new Vector3(90f, 0f, 0f));
                break;
        }
        // Overkill: a violet crown of spikes round the muzzle
        for (int i = 0; i < 6; i++)
        {
            float a = 60f * i * Mathf.Deg2Rad;
            Vector3 offset = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (mr + 0.012f);
            Add(CoopUpgrade.Overkill, 1, PrimitiveType.Cube, voidGlow, m + offset + Vector3.forward * 0.03f, new Vector3(0.01f, 0.01f, 0.05f), new Vector3(0f, 0f, 60f * i + 45f));
        }
        // Berserker: red-hot heat-sink fins on the left of the shroud's top
        for (int i = 0; i < 3; i++) Add(CoopUpgrade.Berserker, 1, PrimitiveType.Cube, danger, new Vector3(x - shW - 0.02f, shTop - 0.012f, shBack + 0.05f + 0.035f * i), new Vector3(0.03f, 0.03f, 0.008f));
    }

    private static Renderer GunRing(GunLook look, Mesh torus, Material material, string name)
    {
        Renderer ring = MeshPart(look.holder, name, torus, material);
        ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f); // round the barrel (+z)
        ring.transform.localScale = Vector3.one * look.radius;
        ring.enabled = false;
        return ring;
    }

    private static Transform Holder(string name, Transform parent, Vector3 position)
    {
        Transform holder = new GameObject(name).transform;
        holder.gameObject.layer = parent.gameObject.layer;
        holder.SetParent(parent, false);
        holder.localPosition = position;
        return holder;
    }

    private static Renderer MeshPart(Transform parent, string name, Mesh mesh, Material material)
    {
        GameObject go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        MeshRenderer renderer = go.GetComponent<MeshRenderer>();
        renderer.sharedMaterial = material;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        return renderer;
    }

    // One glowing material per colour, shared by every drone and gun. A copy of the drone's glow
    // asset, so builds keep its emissive shader variant.
    private static Material Glow(Color color, float intensity)
    {
        Color key = new Color(color.r, color.g, color.b, intensity);
        if (materials.TryGetValue(key, out Material material) && material != null) return material;
        material = new Material(DroneBody.GlowMaterial) { name = "Upgrade Glow" };
        material.SetColor("_BaseColor", color);
        material.SetColor("_Color", color);
        material.SetColor("_EmissionColor", color * intensity);
        material.EnableKeyword("_EMISSION");
        materials[key] = material;
        return material;
    }

    #endregion

    #region Every frame

    private void LateUpdate()
    {
        if (player == null) return;
        long upgrades = player.Upgrades;
        int mods = player.Mods;
        bool downed = player.IsDowned;
        GameObject gun = weapon != null ? weapon.GunModel : null;
        bool gunHidden = player.IsProtected || (player.IsLocal && weapon != null && weapon.isAiming);

        if (upgrades != shownUpgrades || mods != shownMods || downed != shownDowned)
        {
            shownUpgrades = upgrades;
            shownMods = mods;
            shownDowned = downed;
            foreach (DroneLook look in drones)
            {
                if (look.drone != null && look.drone.AnchorRoot != null) ApplyDrone(look, upgrades, mods, downed);
            }
            shownGun = null; // the gun's rings too
        }
        if (gunHidden != shownGunHidden)
        {
            shownGunHidden = gunHidden;
            shownGun = null;
        }
        if (gun != shownGun)
        {
            shownGun = gun;
            if (gun != null)
            {
                if (!guns.TryGetValue(gun, out GunLook look))
                {
                    look = Build(gun);
                    guns[gun] = look;
                }
                if (look != null) ApplyGun(look, gunHidden ? 0 : upgrades, gunHidden ? 0 : mods);
            }
        }

        float t = Time.time + phase;
        foreach (DroneLook look in drones)
        {
            if (look.drone == null || !look.drone.isActiveAndEnabled) continue;
            look.halo.localRotation = Quaternion.Euler(0f, t * 40f, 0f);
        }
        // Momentum's fins spin round the machine gun's barrel
        if (shownGun != null && guns.TryGetValue(shownGun, out GunLook held) && held != null && held.spinner != null)
            held.spinner.localRotation = Quaternion.Euler(0f, 0f, t * 360f);
    }

    private static void ApplyDrone(DroneLook look, long upgrades, int mods, bool downed)
    {
        for (int i = 0; i < ModCount; i++)
        {
            int level = StationRules.Level(mods, (CoopMod)i);
            Renderer bar = look.bars[i];
            bar.enabled = level > 0;
            if (level <= 0) continue;
            float angle = BarAngle(i);
            float height = 0.035f * level;
            float outward = look.drone.ShellRadius + 0.004f;
            float rad = angle * Mathf.Deg2Rad;
            bar.transform.localPosition = new Vector3(Mathf.Sin(rad) * outward, look.drone.BeltY + 0.016f + height * 0.5f, Mathf.Cos(rad) * outward);
            bar.transform.localScale = new Vector3(0.024f, height, 0.012f);
        }

        int tier = CoopRules.BuildTier(upgrades);
        for (int i = 0; i < MaxTier; i++) look.rings[i].enabled = i < tier;
        look.halo.gameObject.SetActive(!downed);
    }

    private static void ApplyGun(GunLook look, long upgrades, int mods)
    {
        int collars = CoopRules.Level(upgrades, FormUpgrade(look.form));
        int coils = StationRules.OverchargeTier(mods);
        // A stack floating ahead of the muzzle (clear of its kick forward on a shot): collars, then coils
        float z = 0.07f;
        for (int i = 0; i < look.collars.Length; i++) Place(look.collars[i], i < collars, ref z);
        for (int i = 0; i < look.coils.Length; i++) Place(look.coils[i], i < coils, ref z);
        foreach (CardPart part in look.cards) part.renderer.enabled = CoopRules.Level(upgrades, part.card) >= part.level;
    }

    private static void Place(Renderer ring, bool shown, ref float z)
    {
        ring.enabled = shown;
        if (!shown) return;
        ring.transform.localPosition = new Vector3(0f, 0f, z);
        z += 0.045f;
    }

    private static float BarAngle(int mod) => 180f + (mod - (ModCount - 1) * 0.5f) * 22f;

    private static CoopUpgrade FormUpgrade(GunSatelliteLayout.Form form)
    {
        switch (form)
        {
            case GunSatelliteLayout.Form.Fan: return CoopUpgrade.HeavyPellets;
            case GunSatelliteLayout.Form.Orbit: return CoopUpgrade.SustainedFire;
            case GunSatelliteLayout.Form.Rail: return CoopUpgrade.PiercingFocus;
            default: return CoopUpgrade.QuickDraw;
        }
    }

    #endregion
}
