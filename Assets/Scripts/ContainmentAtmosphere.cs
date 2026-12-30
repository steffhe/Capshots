using System.Collections.Generic;
using UnityEngine;

// Containment 09's visual identity at runtime, local and cosmetic on every client; OfficeMap adds it
// for a map with atmosphere zones or kinetic groups ("z" and "k" lines). Each frame it blends the
// ambient light (and with it how strongly things mirror their surroundings) and fog toward the area the camera is in (in Outbreak one dim, emergency-red look everywhere
// until power is restored, and more corrupted with each infection stage), runs the main lights (the scene's
// directional light and the area lamps) at an emergency level until then (the painted light round the
// lamps, MapArtPass.ContainmentLight, is off), with the infected glowing
// brighter (InfectedLook.DarkGlowBoost) and the drones' glow lights reaching further
// (HoverVisuals.DarkLightBoost), and brings them back area by area as a power wave spreads out
// from the Reactor when power returns (each area with a relay clunk and lamp hum, GameSfx.AreaPowerOn);
// the Blackout encounter turns them down the same way and runs the wave again when it ends. While the
// power is out a faulty junction box near the view spits sparks every few seconds. It moves the kinetic prop groups
// (AtmosphereRules: still, faulty or running with power), crossfades the areas' ambience loops
// (GameSfx.Ambience, following the effects volume through the listener) and has the facility PA speak
// once per Outbreak preparation phase. It only reads networked Manager state; nothing here is
// networked or touches the simulation (kinetic parts have no colliders).
public class ContainmentAtmosphere : MonoBehaviour
{
    public struct KineticGroup
    {
        public Transform pivot;
        public Vector3 restPosition;
        public OfficeMapData.Kinetic data;
    }

    // How quickly the light follows the camera between areas, and the ambience's level and crossfade
    private const float BlendRate = 1.5f, AmbienceVolume = 0.16f, AmbienceFadeSeconds = 1.5f, DarkVolume = 0.6f;

    private Manager fallbackManager;
    private readonly List<OfficeMapData.Zone> zones = new List<OfficeMapData.Zone>();
    private readonly List<Bounds> zoneBounds = new List<Bounds>();
    private readonly List<AudioClip> zoneSounds = new List<AudioClip>();
    private readonly List<KineticGroup> groups = new List<KineticGroup>();
    private Color baseSky, baseEquator, baseGround, baseFog;
    private float baseDensity, baseReflection;
    private readonly AudioSource[] ambience = new AudioSource[2];
    private int activeSource;
    private bool? lastPowered;
    private float poweredAt;
    private int preparingWave = -1, announcedWave = -1;
    private float preparingSince;
    private readonly List<Material> lamps = new List<Material>();
    private readonly List<Color> lampEmission = new List<Color>();
    // When the power wave reaches each lamp, and each zone
    private readonly List<float> lampDelay = new List<float>();
    private readonly List<float> zoneDelay = new List<float>();
    // The painted light round each area's lamps
    private readonly List<(MeshRenderer light, float delay)> lampLights = new List<(MeshRenderer, float)>();
    // Each area once, where and when the power wave reaches it (for its power-on sound)
    private readonly List<(Vector3 centre, float delay)> areas = new List<(Vector3, float)>();
    private readonly List<Light> suns = new List<Light>();
    private readonly List<float> sunIntensity = new List<float>();
    // Seconds into the power wave: 0 = emergency power, LightsWaveSeconds = every main light on; below
    // 0 until first applied
    private float waveSeconds = -1f;
    private bool started;
    // Junction boxes on the walls (MapArtPass.ContainmentDetail) and when the next one near the view sparks
    internal static readonly List<(Vector3 point, Vector3 normal)> SparkPoints = new List<(Vector3, Vector3)>();
    private float nextSpark;
    private static readonly Color SparkColor = new Color(1f, 0.62f, 0.3f);
    private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor"), StrengthId = Shader.PropertyToID("_Strength");

    public void Init(Manager manager, List<OfficeMapData.Zone> mapZones, List<KineticGroup> kineticGroups,
        List<(Material material, string area)> lampMaterials, List<(MeshRenderer light, string area)> lampLight)
    {
        fallbackManager = manager;
        // The power wave starts at the Reactor (no Reactor area: everything comes on at once). Generic
        // lamps are all over the facility, so they come on with the Hub.
        Vector3? reactor = AreaCentre(mapZones, "reactor");
        float Delay(string area)
        {
            Vector3? centre = AreaCentre(mapZones, area.Length > 0 ? area : "hub");
            if (!reactor.HasValue || !centre.HasValue) return 0f;
            Vector3 offset = centre.Value - reactor.Value;
            offset.y = 0f;
            return AtmosphereRules.PowerWaveDelay(offset.magnitude);
        }
        foreach ((Material lamp, string area) in lampMaterials)
        {
            if (lamp == null || !lamp.HasProperty(EmissionColorId)) continue;
            lamps.Add(lamp);
            lampEmission.Add(lamp.GetColor(EmissionColorId));
            lampDelay.Add(Delay(area));
        }
        if (lampLight != null)
        {
            foreach ((MeshRenderer light, string area) in lampLight)
            {
                // Dark until the power state is known
                light.enabled = false;
                lampLights.Add((light, Delay(area)));
            }
        }
        foreach (OfficeMapData.Zone zone in mapZones)
        {
            zoneDelay.Add(Delay(zone.name));
            if (mapZones.FindIndex(z => z.name == zone.name) == zoneDelay.Count - 1)
                areas.Add((AreaCentre(mapZones, zone.name).Value, zoneDelay[zoneDelay.Count - 1]));
        }
        foreach (OfficeMapData.Zone zone in mapZones)
        {
            zones.Add(zone);
            zoneBounds.Add(zone.bounds);
            zoneSounds.Add(GameSfx.Ambience(zone.sound));
        }
        groups.AddRange(kineticGroups);
        for (int i = 0; i < ambience.Length; i++)
        {
            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            source.volume = 0f;
            ambience[i] = source;
        }
    }

    // The map's sun and base ambient, once MapLook has set them (it runs when the scene has loaded,
    // after Init but before Start)
    private void Start()
    {
        baseSky = RenderSettings.ambientSkyColor;
        baseEquator = RenderSettings.ambientEquatorColor;
        baseGround = RenderSettings.ambientGroundColor;
        baseFog = RenderSettings.fogColor;
        baseDensity = RenderSettings.fogDensity;
        baseReflection = RenderSettings.reflectionIntensity;
        foreach (Light light in FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (light.type != LightType.Directional || light.gameObject.scene != gameObject.scene) continue;
            suns.Add(light);
            sunIntensity.Add(light.intensity);
        }
        started = true;
    }

    private void OnDestroy()
    {
        if (!started) return;
        RenderSettings.ambientSkyColor = baseSky;
        RenderSettings.ambientEquatorColor = baseEquator;
        RenderSettings.ambientGroundColor = baseGround;
        RenderSettings.fogColor = baseFog;
        RenderSettings.fogDensity = baseDensity;
        RenderSettings.reflectionIntensity = baseReflection;
        ApplyMainLights(AtmosphereRules.LightsWaveSeconds);
    }

    // The middle of all the zones that make up an area
    private static Vector3? AreaCentre(List<OfficeMapData.Zone> mapZones, string area)
    {
        Bounds? bounds = null;
        foreach (OfficeMapData.Zone zone in mapZones)
        {
            if (zone.name != area) continue;
            if (bounds.HasValue) { Bounds b = bounds.Value; b.Encapsulate(zone.bounds); bounds = b; }
            else bounds = zone.bounds;
        }
        return bounds.HasValue ? bounds.Value.center : (Vector3?)null;
    }

    private void Update()
    {
        Manager manager = Manager.Instance != null ? Manager.Instance : fallbackManager;
        bool live = manager != null && manager.Object != null && manager.Object.IsValid;
        bool coop = live && manager.IsCoop;
        // Other modes (and an Outbreak map with no power to restore) have no power objective: the facility simply runs
        bool powered = coop ? !manager.HasPowerObjective || manager.PowerRestored : live;
        if (lastPowered != powered)
        {
            // Found already powered (joining late): machinery is up to speed
            poweredAt = lastPowered.HasValue ? Time.time : Time.time - 60f;
            lastPowered = powered;
        }
        int stage = coop ? AtmosphereRules.InfectionStage(manager.ScalingWave) : 0;

        Camera view = Manager.ViewCamera;
        int zone = view != null ? AtmosphereRules.ZoneAt(zoneBounds, view.transform.position) : -1;
        bool blackout = coop && manager.OutbreakEncounter == WaveEncounter.Blackout;
        Blend(zone, powered, coop, stage, blackout, coop && manager.FacilityEvacuating, coop && manager.FacilityReactorRunning);
        // (Held while no Manager is live, e.g. during host migration, so the lights don't flash on)
        if (live) MainLights((!coop || powered) && !blackout);
        Animate(powered);
        if (coop && (!powered || blackout) && view != null) Spark(view.transform.position);
        PlayAmbience(zone, powered, stage, blackout, coop && manager.FacilityEvacuating);
        if (coop) Announce(manager, powered);
    }

    private void Blend(int zone, bool powered, bool coop, int stage, bool blackout, bool evacuating, bool reactor)
    {
        Color sky, equator, ground, fog;
        float density;
        // In Outbreak every area is on emergency lighting until the power wave reaches it (and again once
        // a Blackout has run the wave all the way back, the Reactor's own area included)
        float delay = coop && zone >= 0 ? zoneDelay[zone] : 0f;
        bool emergency = coop && !(powered && (waveSeconds < 0f || waveSeconds > (zone >= 0 ? delay : AtmosphereRules.LightsWaveSeconds - 0.01f)));
        // On emergency power the whole facility shares one look: areas have their own only once lit
        if (emergency) zone = -1;
        if (zone >= 0)
        {
            OfficeMapData.Zone z = zones[zone];
            AtmosphereRules.ZoneLook(z.ambient, z.fog, z.density, z.dark, true, stage, out sky, out fog, out density);
            equator = sky * 0.75f;
            ground = sky * 0.45f;
        }
        else
        {
            AtmosphereRules.ZoneLook(baseSky, baseFog, baseDensity, false, true, stage, out sky, out fog, out density);
            equator = baseEquator;
            ground = baseGround;
            if (emergency)
            {
                sky = AtmosphereRules.EmergencyAmbient(sky);
                equator = AtmosphereRules.EmergencyAmbient(equator);
                ground = AtmosphereRules.EmergencyAmbient(ground);
            }
        }
        // Cosmetic only, with a readable emergency-light floor and no flickering. Machines remain powered.
        // (The Blackout encounter on Containment already runs the main lights down to emergency power.)
        if (blackout && !emergency)
        {
            Color blackoutTint = new Color(0.34f, 0.18f, 0.16f);
            sky = Color.Lerp(sky, blackoutTint, 0.65f);
            equator = Color.Lerp(equator, blackoutTint * 0.8f, 0.65f);
            ground = Color.Lerp(ground, blackoutTint * 0.55f, 0.65f);
            fog = Color.Lerp(fog, blackoutTint, 0.4f);
        }
        if (evacuating || reactor)
        {
            Color alarm = new Color(0.48f, 0.16f, 0.10f);
            float amount = evacuating ? 0.35f : zones.Count > 0 && zone >= 0 && zones[zone].sound == "reactor" ? 0.24f : 0f;
            sky = Color.Lerp(sky, alarm, amount); equator = Color.Lerp(equator, alarm * 0.75f, amount);
            ground = Color.Lerp(ground, alarm * 0.45f, amount); fog = Color.Lerp(fog, alarm, amount * 0.6f);
        }
        // A single, slow startup bloom rather than flickering or camera flashes, as the wave arrives.
        float startup = powered ? AtmosphereRules.StartupGlow(Time.time - poweredAt - delay) : 0f;
        if (startup > 0f)
        {
            Color restored = new Color(0.58f, 0.76f, 0.83f);
            sky = Color.Lerp(sky, restored, 0.18f * startup);
            equator = Color.Lerp(equator, restored * 0.75f, 0.15f * startup);
            ground = Color.Lerp(ground, restored * 0.45f, 0.12f * startup);
        }
        // Settled: leave RenderSettings alone (each ambient write makes Unity rebuild the ambient lighting)
        if (Close(RenderSettings.ambientSkyColor, sky) && Close(RenderSettings.ambientEquatorColor, equator)
            && Close(RenderSettings.ambientGroundColor, ground) && Close(RenderSettings.fogColor, fog)
            && Mathf.Abs(RenderSettings.fogDensity - density) < 0.00005f) return;
        float k = 1f - Mathf.Exp(-Time.deltaTime * BlendRate);
        RenderSettings.ambientSkyColor = Color.Lerp(RenderSettings.ambientSkyColor, sky, k);
        RenderSettings.ambientEquatorColor = Color.Lerp(RenderSettings.ambientEquatorColor, equator, k);
        RenderSettings.ambientGroundColor = Color.Lerp(RenderSettings.ambientGroundColor, ground, k);
        RenderSettings.fogColor = Color.Lerp(RenderSettings.fogColor, fog, k);
        RenderSettings.fogDensity = Mathf.Lerp(RenderSettings.fogDensity, density, k);
        // Metal must not shine in a dark room
        float light = Mathf.Clamp01(RenderSettings.ambientSkyColor.grayscale / Mathf.Max(0.01f, baseSky.grayscale));
        RenderSettings.reflectionIntensity = baseReflection * light * light;
    }

    // The power wave runs forward when power returns and all the way back (every light down together,
    // over LightsOffSeconds) when it's lost; found already settled (joining, loading) it snaps. Lights
    // and materials are only written while it's moving.
    private void MainLights(bool on)
    {
        const float full = AtmosphereRules.LightsWaveSeconds;
        float target = on ? full : 0f;
        if (waveSeconds == target) return;
        float previous = waveSeconds;
        waveSeconds = waveSeconds < 0f ? target
            : Mathf.MoveTowards(waveSeconds, target, Time.deltaTime * (on ? 1f : full / AtmosphereRules.LightsOffSeconds));
        ApplyMainLights(waveSeconds);
        // Each area clunks on as the wave reaches it (not when found already lit)
        if (!on || previous < 0f) return;
        foreach ((Vector3 centre, float delay) in areas)
        {
            if (previous <= delay && delay < waveSeconds) GameSfx.PlayAt(GameSfx.AreaPowerOn, centre, 0.43f, 60f);
        }
    }

    private void ApplyMainLights(float seconds)
    {
        float overall = seconds / AtmosphereRules.LightsWaveSeconds;
        float sun = AtmosphereRules.MainLight(AtmosphereRules.EmergencySunLevel, overall);
        for (int i = 0; i < suns.Count; i++)
        {
            if (suns[i] != null) suns[i].intensity = sunIntensity[i] * sun;
        }
        for (int i = 0; i < lamps.Count; i++)
        {
            float lamp = AtmosphereRules.MainLight(AtmosphereRules.EmergencyLampLevel, AtmosphereRules.AreaLightLevel(seconds, lampDelay[i]));
            if (lamps[i] != null) lamps[i].SetColor(EmissionColorId, lampEmission[i] * lamp);
        }
        foreach ((MeshRenderer light, float delay) in lampLights)
        {
            if (light == null) continue;
            float level = AtmosphereRules.MainLight(0f, AtmosphereRules.AreaLightLevel(seconds, delay));
            light.enabled = level > 0f;
            light.sharedMaterial.SetFloat(StrengthId, level);
        }
        float dark = 1f - Mathf.SmoothStep(0f, 1f, overall);
        InfectedLook.DarkGlowBoost = Mathf.Lerp(1f, AtmosphereRules.EmergencyInfectedGlow, dark);
        HoverVisuals.DarkLightBoost = dark;
    }

    private static bool Close(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.002f && Mathf.Abs(a.g - b.g) < 0.002f && Mathf.Abs(a.b - b.b) < 0.002f;

    // Every few seconds one faulty junction box within 18 m of the view spits a short burst of sparks
    private void Spark(Vector3 eye)
    {
        if (Time.time < nextSpark || SparkPoints.Count == 0) return;
        // Rarer and thinner with lower particle settings
        nextSpark = Time.time + Random.Range(1.2f, 3.5f) / GameSettings.CosmeticDensity;
        int start = Random.Range(0, SparkPoints.Count);
        for (int i = 0; i < SparkPoints.Count; i++)
        {
            var box = SparkPoints[(start + i) % SparkPoints.Count];
            if ((box.point - eye).sqrMagnitude > 18f * 18f) continue;
            ShotEffects.Sparks(box.point, Vector3.Slerp(box.normal, Vector3.down, 0.35f), SparkColor, Mathf.Max(3, Mathf.RoundToInt(Random.Range(4, 9) * GameSettings.CosmeticDensity)), scenery: true);
            return;
        }
    }

    private void Animate(bool powered)
    {
        float since = Time.time - poweredAt;
        foreach (KineticGroup group in groups)
        {
            if (group.pivot == null) continue;
            OfficeMapData.Kinetic g = group.data;
            float run = AtmosphereRules.RunTime(g.power, powered, since, Time.time);
            if (g.motion == KineticMotion.Bob)
                group.pivot.localPosition = group.restPosition + g.axis * AtmosphereRules.Offset(g.motion, run, g.speed, g.amount, g.phase);
            else
                group.pivot.localRotation = Quaternion.AngleAxis(AtmosphereRules.Angle(g.motion, run, g.speed, g.amount, g.phase), g.axis);
        }
    }

    // Two looping sources: the area's loop fades in on one while the last area's fades out on the other
    private void PlayAmbience(int zone, bool powered, int stage, bool blackout, bool evacuating)
    {
        AudioClip want = zone >= 0 ? zoneSounds[zone] : null;
        // Keep the environmental bed subordinate to combat and PA cues; make later corruption
        // and blackout perceptibly different without adding another looping AudioSource.
        float level = AmbienceVolume * (zone >= 0 && zones[zone].dark && !powered ? DarkVolume : 1f);
        level *= evacuating ? 0.45f : blackout ? 0.65f : 1f;
        float pitch = Mathf.Clamp(1f - stage * 0.045f - (blackout ? 0.08f : 0f), 0.8f, 1f);
        if (ambience[activeSource].clip != want)
        {
            activeSource = 1 - activeSource;
            AudioSource next = ambience[activeSource];
            if (next.clip != want)
            {
                next.Stop();
                next.clip = want;
                next.volume = 0f;
            }
            if (want != null && !next.isPlaying) next.Play();
        }
        float step = Time.deltaTime / AmbienceFadeSeconds * AmbienceVolume;
        for (int i = 0; i < ambience.Length; i++)
        {
            AudioSource source = ambience[i];
            float target = i == activeSource && source.clip != null ? level : 0f;
            source.volume = Mathf.MoveTowards(source.volume, target, step);
            source.pitch = Mathf.MoveTowards(source.pitch, pitch, Time.deltaTime * 0.15f);
            if (i != activeSource && source.volume <= 0f && source.isPlaying) source.Stop();
        }
    }

    // The facility PA, a few seconds into each preparation phase: the same message on every client
    private void Announce(Manager manager, bool powered)
    {
        CoopPhase phase = manager.OutbreakPhase;
        if (phase != CoopPhase.Preparing)
        {
            preparingWave = -1;
            if (phase != CoopPhase.WaveActive) announcedWave = -1;
            return;
        }
        int wave = manager.OutbreakWave;
        if (preparingWave != wave)
        {
            preparingWave = wave;
            preparingSince = Time.time;
        }
        if (announcedWave == wave || Time.time - preparingSince < AtmosphereRules.PaDelaySeconds) return;
        announcedWave = wave;
        if (manager.IsOperation)
        {
            // The operation has no numbered waves: announce the next boss, or the next objective
            OperationEncounter auto = OperationRules.NextAuto(manager.OperationProgress);
            string step = OperationRules.NextStep(manager.OperationProgress);
            if (auto == OperationEncounter.Warden || auto == OperationEncounter.Overseer)
                manager.ShowFacilityPa(AtmosphereRules.BossWarning(auto == OperationEncounter.Warden ? BossVariant.Warden : BossVariant.Overseer), routine: true);
            // Touch players already have this instruction in the operation tracker.
            else if (step.Length > 0 && !TouchControls.UsingTouch) manager.ShowFacilityPa(step + ".", routine: true);
            return;
        }
        int next = wave + 1;
        string message = AtmosphereRules.PaMessage(next, powered, AtmosphereRules.InfectionStage(next),
            manager.OutbreakHasFinalWave ? manager.OutbreakFinalWave : 0, WaveRules.BossInterval);
        if (InfectedRules.IsBossWave(next) && !(manager.OutbreakHasFinalWave && next == manager.OutbreakFinalWave))
            message = AtmosphereRules.BossWarning(InfectedRules.BossVariantFor(next, manager.OutbreakFinalWave == WaveRules.FacilityFinalWave, false));
        manager.ShowFacilityPa(message, routine: true);
    }
}
