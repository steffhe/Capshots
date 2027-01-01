using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// One look for every match map, applied when its scene loads (docs/gameplay/maps.md "Map style"):
// the sun's colour and strength, trilight ambient, fog, the procedural sky (Resources/Sky.shader)
// what shiny surfaces mirror (MapReflection) and a global volume with neutral tone mapping, the map's
// exposure and its colour mood. The Earth maps share one
// clear-day preset, with small per-map adjustments (the Office and the range are lit for indoors);
// Prototype (and Containment 09, the Outbreak map, a little brighter inside) is a station on the Moon: black sky with stars and the Earth, no fog, a low hard sun and
// a generated lunar surface round it (MoonSurface). Proving Ground is a platform in orbit: space all
// round, a huge Earth high in the sky on the side away from the sun, earthshine from below, and the
// platform's structure built round the arena (OrbitalPlatform). Test Site 07 keeps the day, with a
// rocket launch complex out on its eastern flats, and Downtown a distant rocket east of town (LaunchSite)
// and outskirts round the town (TownOutskirts). Overrides each scene's own Lighting settings, so
// they don't need editing. The main menu's lunar station backdrop (MenuStation) borrows the Moon look
// through ApplyMenuMoon. Local and cosmetic, on every peer; nothing here is networked.
public static class MapLook
{
    private struct Preset
    {
        public Color sun;
        public float sunIntensity;
        // Only for maps without baked lighting: elsewhere the sun keeps the angle its bake was made with
        public Vector3? sunAngles;
        public Color ambientSky, ambientEquator, ambientGround;
        public bool fog;
        public Color fogColor;
        public float fogDensity;
        public Color skyTop, skyHorizon, skyGround;
        public float sunSize, sunGlow, stars, planetSize;
        // Drifting daytime clouds (DayClouds), 0 for none
        public float clouds;
        public Vector3 planetDirection;
        public float exposure;
        // The map's colour mood, kept slight so team colours stay true: contrast and saturation (percent),
        // warmth (+ warm, - cool) and the tint of its shadows (grey: none)
        public float contrast, saturation, warmth;
        public Color shadowTint;
        // What shiny surfaces mirror; the planet is filled in from the sky's (ReflectSurroundings)
        public MapReflection.Surroundings reflection;
        public bool moon;
        public bool orbit;
        // A rocket launch complex in the backdrop (LaunchSite): the full one, or a distant rocket
        public bool launchSite, distantRocket;
        // Half-size of a rectangle round the origin left out of the lunar surface (map pits below ground)
        public Vector2 surfaceHole;
    }

    // The shared day: palette sky (Haze horizon, muted blue top, Slate below), a warm-neutral sun
    private static Preset Day(float exposure = 0f, float ambient = 1f) => new Preset
    {
        sun = new Color(1f, 0.94f, 0.86f),
        sunIntensity = 1.25f,
        ambientSky = new Color(0.62f, 0.69f, 0.78f) * ambient,
        ambientEquator = new Color(0.55f, 0.57f, 0.60f) * ambient,
        ambientGround = new Color(0.30f, 0.31f, 0.33f) * ambient,
        fog = true,
        fogColor = new Color(0.725f, 0.78f, 0.84f),
        fogDensity = 0.0045f,
        skyTop = new Color(0.37f, 0.53f, 0.71f),
        skyHorizon = new Color(0.725f, 0.78f, 0.84f),
        skyGround = new Color(0.29f, 0.345f, 0.41f),
        sunSize = 0.03f,
        sunGlow = 0.35f,
        clouds = 1f,
        exposure = exposure,
        contrast = 12f,
        saturation = 14f,
        warmth = 8f,
        shadowTint = new Color(0.495f, 0.497f, 0.505f),
        reflection = new MapReflection.Surroundings
        {
            sky = new Color(0.45f, 0.60f, 0.76f),
            horizon = new Color(0.72f, 0.77f, 0.82f),
            ground = new Color(0.40f, 0.39f, 0.37f),
            // Held back in the sun: drones are dark against bright walls, and a stronger sheen hides them
            strength = 0.4f,
        },
    };

    private static Preset Moon() => new Preset
    {
        sun = Color.white,
        sunIntensity = 1.6f,
        sunAngles = new Vector3(32f, -38f, 0f),
        // No atmosphere: little light from the sky, more bounced off the grey ground
        ambientSky = new Color(0.24f, 0.28f, 0.36f),
        ambientEquator = new Color(0.30f, 0.32f, 0.36f),
        ambientGround = new Color(0.40f, 0.41f, 0.43f),
        fog = false,
        skyTop = new Color(0.008f, 0.012f, 0.025f),
        skyHorizon = new Color(0.03f, 0.04f, 0.06f),
        skyGround = new Color(0.02f, 0.025f, 0.035f),
        sunSize = 0.02f,
        sunGlow = 0.12f,
        stars = 1f,
        planetSize = 0.12f,
        planetDirection = new Vector3(0.5f, 0.42f, 0.76f),
        contrast = 15f,
        saturation = 5f,
        shadowTint = Color.grey,
        // Black sky over bright, sunlit ground
        reflection = new MapReflection.Surroundings
        {
            sky = new Color(0.10f, 0.12f, 0.16f),
            horizon = new Color(0.36f, 0.39f, 0.45f),
            ground = new Color(0.55f, 0.56f, 0.58f),
            strength = 0.45f,
        },
        moon = true,
    };

    private static Preset Orbit() => new Preset
    {
        sun = new Color(0.96f, 0.98f, 1f),
        sunIntensity = 1.5f,
        // Blue earthshine from below, a little more light all round than on the Moon so the deck reads
        ambientSky = new Color(0.30f, 0.33f, 0.40f),
        ambientEquator = new Color(0.36f, 0.40f, 0.48f),
        ambientGround = new Color(0.34f, 0.44f, 0.60f),
        fog = false,
        skyTop = new Color(0.006f, 0.01f, 0.02f),
        skyHorizon = new Color(0.025f, 0.035f, 0.06f),
        skyGround = new Color(0.015f, 0.02f, 0.035f),
        sunSize = 0.02f,
        sunGlow = 0.12f,
        stars = 1f,
        planetSize = 0.55f,
        // Set from the sun when applied (OnSceneLoaded): high in the sky, on the side away from it
        planetDirection = new Vector3(0.45f, 0.55f, 0.7f),
        exposure = 0.1f,
        // Stark blue-white light, deep blue shade
        contrast = 12f,
        saturation = 8f,
        warmth = -8f,
        shadowTint = new Color(0.483f, 0.494f, 0.522f),
        reflection = new MapReflection.Surroundings
        {
            sky = new Color(0.10f, 0.14f, 0.22f),
            horizon = new Color(0.36f, 0.43f, 0.54f),
            ground = new Color(0.46f, 0.52f, 0.62f),
            // Held back a little so ordinary panels don't all read as chrome
            strength = 0.75f,
        },
        orbit = true,
    };

    private static bool TryGetPreset(string scene, out Preset preset)
    {
        switch (scene)
        {
            case "Map 2":
                preset = Orbit();
                return true;
            case "Downtown":
                // A clear, vibrant day: a little more colour, cool blue shade
                preset = Day();
                preset.saturation = 18f;
                preset.shadowTint = new Color(0.488f, 0.496f, 0.516f);
                preset.distantRocket = true;
                return true;
            case "Test Site 07":
                // Warm desert sun over violet shade
                preset = Day();
                preset.sun = new Color(1f, 0.91f, 0.78f);
                preset.warmth = 14f;
                preset.shadowTint = new Color(0.503f, 0.49f, 0.512f);
                preset.reflection.ground = new Color(0.52f, 0.45f, 0.36f);
                preset.launchSite = true;
                return true;
            case "Office":
            case "Shooting Range":
                preset = Day(0.3f, 1.2f);
                preset.contrast = 7f;
                preset.saturation = 9f;
                // The Office in golden afternoon sun with slightly cool shade; the range a neutral studio
                bool office = scene == "Office";
                preset.sun = office ? new Color(1f, 0.89f, 0.74f) : new Color(1f, 0.97f, 0.94f);
                preset.warmth = office ? 9f : 0f;
                preset.shadowTint = office ? new Color(0.495f, 0.497f, 0.51f) : new Color(0.5f, 0.5f, 0.5f);
                // Indoors: a pale ceiling with lamp panels over a wooden floor
                preset.reflection = new MapReflection.Surroundings
                {
                    sky = new Color(0.52f, 0.55f, 0.60f),
                    horizon = new Color(0.62f, 0.66f, 0.70f),
                    ground = new Color(0.40f, 0.35f, 0.29f),
                    lamp = new Color(0.957f, 0.973f, 0.988f),
                    lampStrength = 1.6f,
                    strength = 0.85f,
                };
                return true;
            case "Prototype":
                // Lunar Outpost: the walls facing away from the sun went near black, hiding drones
                // against them, so more ambient fill than the bare Moon look, and none of its extra
                // contrast: that pushed the dark outer walls' shade all the way to black
                preset = Moon();
                preset.ambientSky = new Color(0.33f, 0.37f, 0.45f);
                preset.ambientEquator = new Color(0.46f, 0.48f, 0.52f);
                preset.contrast = 0f;
                // Pale sun and cold shade; whites a touch lower so the central platform isn't glaring
                preset.sun = new Color(1f, 0.98f, 0.95f);
                preset.warmth = -3f;
                preset.shadowTint = new Color(0.485f, 0.494f, 0.52f);
                preset.exposure = -0.06f;
                return true;
            case "Containment 09":
                // The station's rooms are half roofed (ceiling bands round each section): a little
                // more ambient and exposure so the shaded edges stay readable, a softer sun
                preset = Moon();
                preset.ambientSky = new Color(0.30f, 0.34f, 0.42f);
                preset.ambientEquator = new Color(0.36f, 0.38f, 0.42f);
                preset.sunIntensity = 1.45f;
                preset.exposure = 0.15f;
                // Cold, but only slightly, so the emergency light stays red, and with no extra contrast:
                // that would crush the dark start further
                preset.contrast = 0f;
                preset.saturation = 0f;
                preset.warmth = -4f;
                preset.shadowTint = new Color(0.495f, 0.50f, 0.503f);
                // Follows the power: ContainmentAtmosphere turns it down in the dark
                preset.reflection.lamp = new Color(0.80f, 0.90f, 1f);
                preset.reflection.lampStrength = 0.7f;
                preset.reflection.strength = 0.8f;
                // The Reactor pit, the sunken Vault and the tunnel stairwells go below the surface mesh
                preset.surfaceHole = new Vector2(70f, 60f);
                return true;
            default:
                preset = default;
                return false;
        }
    }

    private static Material sky;
    // The current map's look; the last map's is destroyed with it
    private static VolumeProfile profile;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        // The scene that was open when the game started (playing a map straight from the editor)
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        bool known = TryGetPreset(scene.name, out Preset p);
        if (known || mode == LoadSceneMode.Single) ShotEffects.LunarDust = known && p.moon;
        if (!known) return;
        Apply(scene, p, p.moon);
        ToonLook.FollowScene(scene);
    }

    // The Moon's sky, light and tone for the main menu (MenuStation), with the sun shining along
    // sunTravel and the Earth hung in earthDirection so it's in the menu camera's view. The menu builds
    // its own surface where it wants it.
    public static void ApplyMenuMoon(Scene scene, Vector3 sunTravel, Vector3 earthDirection)
    {
        Preset p = Moon();
        p.sunAngles = Quaternion.LookRotation(sunTravel.normalized, Vector3.up).eulerAngles;
        p.planetDirection = earthDirection;
        // The menu keeps the project's plain grade and reflections; the moods are for the maps
        p.contrast = 12f;
        p.saturation = 10f;
        p.warmth = 0f;
        p.shadowTint = Color.grey;
        p.reflection.strength = 0f;
        Apply(scene, p, false);
    }

    private static void Apply(Scene scene, Preset p, bool buildSurface)
    {
        Light sun = FindSun(scene);
        if (sun != null)
        {
            sun.color = p.sun;
            sun.intensity = p.sunIntensity;
            if (p.sunAngles.HasValue) sun.transform.rotation = Quaternion.Euler(p.sunAngles.Value);
            RenderSettings.sun = sun;
        }

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = p.ambientSky;
        RenderSettings.ambientEquatorColor = p.ambientEquator;
        RenderSettings.ambientGroundColor = p.ambientGround;
        RenderSettings.fog = p.fog;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = p.fogColor;
        RenderSettings.fogDensity = p.fogDensity;

        // In orbit the Earth hangs high in the sky opposite the sun (about 36 degrees up, its lower edge
        // just above the horizon), so its day side faces the platform
        if (p.orbit && sun != null)
        {
            Vector3 away = sun.transform.forward;
            away.y = 0f;
            if (away.sqrMagnitude > 0.001f) p.planetDirection = away.normalized * 0.75f + Vector3.up * 0.55f;
        }
        ApplySky(p, sun);
        ReflectSurroundings(p);
        CreateVolume(scene, p);
        MapSurface.SetWind(Vector3.zero);
        if (buildSurface) MoonSurface.Build(scene, Vector3.zero, p.surfaceHole);
        if (buildSurface && scene.name == "Prototype")
        {
            LunarOutpost.Build(scene);
            MeteorShower.Build(scene);
        }
        if (p.orbit) OrbitalPlatform.Build(scene);
        // Test Site 07: on its own flats, as it is. Downtown: out of town to the east, turned so the
        // gantry stands beside the rocket rather than in front of it
        if (p.launchSite) LaunchSite.Build(scene, LaunchSite.TestSitePad, 0f, true, false);
        // (on the outskirts' ground, not a patch of its own)
        if (p.distantRocket) LaunchSite.Build(scene, LaunchSite.DowntownPad, 90f, false, false);
        if (p.distantRocket) { TownOutskirts.Build(scene); DowntownDistrict.Build(scene); }
        if (scene.name == "Map 2" || scene.name == "Test Site 07")
        {
            SetDressing.BuildPropKit(scene);
            MapArtPass.BuildAuthored(scene);
        }
        switch (scene.name)
        {
            case "Downtown": MapLife.Build(scene, 0.13f, dust: true, wisps: false, traffic: true); break;
            case "Test Site 07": MapLife.Build(scene, 0.17f, dust: true, wisps: true, traffic: false); break;
            case "Office": MapLife.Build(scene, 0.10f, dust: false, wisps: false, traffic: false); break;
        }
    }

    private static void ReflectSurroundings(Preset p)
    {
        if (p.reflection.strength <= 0f) return;
        MapReflection.Surroundings around = p.reflection;
        around.planetDirection = p.planetDirection;
        around.planetSize = p.planetSize;
        MapReflection.Apply(around);
    }

    private static Light FindSun(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Light light in root.GetComponentsInChildren<Light>(true))
            {
                if (light.type == LightType.Directional) return light;
            }
        }
        return null;
    }

    // A camera-owned copy of the menu's lunar sky. Never replace global RenderSettings or
    // the shared map sky: the lobby and gameplay can coexist briefly during a Fusion load.
    internal static Material CreateLobbyMoonSky(Vector3 sunDirection, Vector3 earthDirection)
    {
        Shader shader = Resources.Load<Shader>("Sky");
        if (shader == null) return null;
        var material = new Material(shader) { name = "Squad lunar sky" };
        Preset p = Moon();
        p.planetDirection = earthDirection;
        ConfigureSky(material, p, sunDirection);
        return material;
    }

    private static void ApplySky(Preset p, Light sun)
    {
        if (sky == null)
        {
            Shader shader = Resources.Load<Shader>("Sky");
            if (shader == null)
            {
                Debug.LogError("MapLook: missing Resources/Sky.shader");
                return;
            }
            sky = new Material(shader) { name = "Map Sky" };
        }
        ConfigureSky(sky, p, sun != null ? -sun.transform.forward : new Vector3(.3f,.6f,.4f));
        RenderSettings.skybox = sky;
        // What the windows mirror (MapWindow.shader)
        if (p.clouds > 0f) DayClouds.Apply(p.skyTop, p.skyHorizon, sun != null ? -sun.transform.forward : Vector3.up);
    }

    private static void ConfigureSky(Material material, Preset p, Vector3 towardSun)
    {
        material.SetColor("_TopColor", p.skyTop);
        material.SetColor("_HorizonColor", p.skyHorizon);
        material.SetColor("_GroundColor", p.skyGround);
        material.SetColor("_SunColor", p.sun);
        material.SetVector("_SunDirection", towardSun.normalized);
        material.SetFloat("_SunSize", p.sunSize);
        material.SetFloat("_SunGlow", p.sunGlow);
        material.SetFloat("_Stars", p.stars);
        material.SetFloat("_Clouds", p.clouds);
        material.SetFloat("_PlanetSize", p.planetSize);
        material.SetVector("_PlanetDirection", p.planetDirection.normalized);
    }

    // Neutral tone mapping, the map's exposure and its colour mood, for the whole scene (low priority: the
    // end of match and menu looks go over it). An exposure of 0 leaves the project's default in place.
    private static void CreateVolume(Scene scene, Preset p)
    {
        GameObject go = new GameObject("Map Look");
        SceneManager.MoveGameObjectToScene(go, scene);
        Volume volume = go.AddComponent<Volume>();
        volume.isGlobal = true;
        volume.priority = -10f;
        if (profile != null) Object.Destroy(profile);
        profile = ScriptableObject.CreateInstance<VolumeProfile>();
        profile.Add<Tonemapping>(true).mode.Override(TonemappingMode.Neutral);
        // Only what is set here is overridden: the default profile has a contrast and saturation of its own
        ColorAdjustments color = profile.Add<ColorAdjustments>();
        if (p.exposure != 0f) color.postExposure.Override(p.exposure);
        color.contrast.Override(p.contrast);
        color.saturation.Override(p.saturation);
        profile.Add<WhiteBalance>().temperature.Override(p.warmth);
        profile.Add<SplitToning>().shadows.Override(p.shadowTint);
        volume.sharedProfile = profile;
    }
}
