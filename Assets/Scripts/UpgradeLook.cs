using System.Collections.Generic;
using UnityEngine;

// Outbreak's build, shown on the drone and its gun so teammates can read it at a glance:
//  - Drone modifications (Workshop mods and the Weapon Overcharger): a lit bar each round the back
//    of the belt, in its station's colour, taller with each level.
//  - Upgrade cards: gold rings circling the belt, one per build tier (CoopRules.BuildTier).
//  - Epic cards: a bright mote each, orbiting the head. The rings and motes go out while downed.
//  - Gun: the held form's own damage card adds gold collars floating ahead of the muzzle, one per
//    level, and the Overcharger cyan coils past them, one per tier. (Tracers already lean towards
//    the Overcharger's colour: Weapon.ShotColor.) They're left off during spawn protection, which
//    draws the rest see-through, and off your own gun while you aim down the sights.
// Added by Player in Outbreak, on every machine and for bots too. Worked out from PlayerStats'
// Upgrades and Mods, which Fusion already syncs to everyone (Manager.Stats), so it sends nothing and
// follows rejoining and host migration. Cheap: a few small parts built once, one shared material per
// colour (no property blocks, so the SRP batcher keeps them), changed only when the build changes.
public class UpgradeLook : MonoBehaviour
{
    private static readonly Color CardGold = new Color(1f, 0.78f, 0.32f);
    private static readonly Color EpicLight = new Color(1f, 0.93f, 0.7f);
    private const int MaxTier = 3, MaxMotes = 6, MaxCollars = 3;
    private static int ModCount => StationRules.ModCount;
    private static readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();

    private sealed class DroneLook
    {
        public DroneBody drone;
        public Renderer[] bars;
        public Transform halo, orbit;
        public Renderer[] rings, motes;
    }

    private sealed class GunLook
    {
        public Transform holder;
        public GunSatelliteLayout.Form form;
        public float radius;
        public Renderer[] collars, coils;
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
        var look = new DroneLook { drone = drone, bars = new Renderer[ModCount], rings = new Renderer[MaxTier], motes = new Renderer[MaxMotes] };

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

        // Placed at the head every frame (the head moves with the stance)
        look.orbit = Holder("Epic Orbit", root, Vector3.zero);
        Material epic = Glow(EpicLight, 4f);
        float orbitRadius = drone.HeadRadius + 0.1f;
        for (int i = 0; i < MaxMotes; i++)
        {
            float a = i * Mathf.PI * 2f / MaxMotes;
            Renderer mote = DroneBody.Part(look.orbit, "Epic Mote", PrimitiveType.Sphere, epic,
                new Vector3(Mathf.Cos(a) * orbitRadius, 0.03f * Mathf.Sin(a * 2f), Mathf.Sin(a) * orbitRadius), Vector3.one * 0.045f, false);
            mote.enabled = false;
            look.motes[i] = mote;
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
        return look;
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
            if (look.orbit.gameObject.activeSelf && look.drone.Head != null)
            {
                look.orbit.SetPositionAndRotation(look.drone.Head.position + Vector3.up * 0.04f, Quaternion.Euler(0f, -t * 70f, 0f));
            }
        }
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

        int epics = 0; // more than MaxMotes would leave a gap in the orbit
        for (int i = 0; i < CoopRules.UpgradeCount; i++)
        {
            CoopUpgrade upgrade = (CoopUpgrade)i;
            if (CoopRules.Definition(upgrade).Rarity == UpgradeRarity.Epic && CoopRules.Level(upgrades, upgrade) > 0) epics++;
        }
        epics = Mathf.Min(epics, MaxMotes);
        // Spread round the head whatever the count
        float orbitRadius = look.drone.HeadRadius + 0.1f;
        for (int i = 0; i < MaxMotes; i++)
        {
            Renderer mote = look.motes[i];
            mote.enabled = i < epics;
            if (i >= epics) continue;
            float a = i * Mathf.PI * 2f / epics;
            mote.transform.localPosition = new Vector3(Mathf.Cos(a) * orbitRadius, 0.03f * Mathf.Sin(a * 2f), Mathf.Sin(a) * orbitRadius);
        }
        look.orbit.gameObject.SetActive(!downed && epics > 0);
    }

    private static void ApplyGun(GunLook look, long upgrades, int mods)
    {
        int collars = CoopRules.Level(upgrades, FormUpgrade(look.form));
        int coils = StationRules.OverchargeTier(mods);
        // A stack floating ahead of the muzzle (clear of its kick forward on a shot): collars, then coils
        float z = 0.07f;
        for (int i = 0; i < look.collars.Length; i++) Place(look.collars[i], i < collars, ref z);
        for (int i = 0; i < look.coils.Length; i++) Place(look.coils[i], i < coils, ref z);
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
