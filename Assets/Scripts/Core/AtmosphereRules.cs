// Containment 09's atmosphere as pure rules, shared by ContainmentAtmosphere (local and cosmetic, on
// every client) and EditMode tests: how far the infection has spread by wave, how an area's ambient
// light and fog look before and after Reactor power, how bright the main lights run on emergency
// power and how they come back on area by area from the Reactor, how kinetic prop groups (fans, robot arms,
// specimens, the reactor's rings) move while unpowered, faulty or running, which atmosphere zone
// holds a point, and which facility PA message plays in a preparation phase. Everything is a function
// of networked state and local time, so clients agree on stage and message with no extra networking.
// KineticMotion and KineticPower names are written in map files ("k" lines).
using System.Collections.Generic;
using UnityEngine;

public enum KineticMotion { Spin, Swing, Bob }

// Always moving; still until power is restored, then easing up to speed; or twitching jerkily until
// power is restored, then running smoothly
public enum KineticPower { Always, Powered, Faulty }

public enum FacilityEntrance { Hatch, Vent, Pod, Fabricator }
public enum FacilityMood { Quiet, Combat, Critical, Evacuation }

public static class AtmosphereRules
{
    // Waves per infection stage: the facility (20 waves) shows more corruption after each of its first
    // three Patient Zero waves
    public const int InfectionStageWaves = 5;
    public const int MaxInfectionStage = 3;
    // Seconds powered machinery takes to reach full speed
    public const float SpinUpSeconds = 3f;
    // How long after a preparation phase starts the facility PA speaks
    public const float PaDelaySeconds = 6f;
    // Main lights (the scene's sun and the area and generic ceiling lamps) on emergency power: all but
    // off, so the rooms are near pitch black apart from the drones' own lights, the red emergency strips
    // and signals, and a faint red emergency glow. Power brings each area back over LightsOnSeconds,
    // starting as the power wave reaches it (PowerWaveSpeed m/s out from the Reactor, at most
    // PowerWaveMaxDelay s); a new run turns them all down over LightsOffSeconds.
    public const float EmergencySunLevel = 0.04f, EmergencyLampLevel = 0.06f;
    // Rooms are lit mostly by ambient light, so emergency power takes it nearly to black, tinted red,
    // keeping only a faint EmergencyAmbientFloor (grey level) so walls still show as shapes
    public const float EmergencyAmbientLevel = 0.07f, EmergencyAmbientFloor = 0.043f;
    // The drones' own glow lights (HoverVisuals) on emergency power: reach and brightness, so each
    // drone lights the room round it like a lamp
    public const float EmergencyDroneLightRange = 9f, EmergencyDroneLightBoost = 3f;
    public const float LightsOnSeconds = 2.5f, LightsOffSeconds = 1f;
    public const float PowerWaveSpeed = 25f, PowerWaveMaxDelay = 3f;
    public const float LightsWaveSeconds = PowerWaveMaxDelay + LightsOnSeconds;
    // The infected's glow on emergency power, so they still stand out in the dark
    public const float EmergencyInfectedGlow = 2.25f;

    public static readonly Color EmergencyTint = new Color(0.62f, 0.2f, 0.18f);
    public static readonly Color CorruptionTint = new Color(0.6f, 0.2f, 0.48f);

    public static FacilityEntrance Entrance(int door)
    {
        switch (door)
        {
            case 1: case 2: case 10: case 11: return FacilityEntrance.Vent;
            case 4: case 6: case 9: return FacilityEntrance.Pod;
            case 5: case 7: return FacilityEntrance.Fabricator;
            default: return FacilityEntrance.Hatch;
        }
    }

    public static FacilityMood Mood(bool active, bool boss, bool reactor, bool extracting, bool special)
    {
        if (extracting) return FacilityMood.Evacuation;
        if (active && (boss || reactor || special)) return FacilityMood.Critical;
        return active ? FacilityMood.Combat : FacilityMood.Quiet;
    }

    public static Color BossAccent(BossVariant variant) => variant switch
    {
        BossVariant.Warden => new Color(1f, 0.36f, 0.22f),
        BossVariant.Overseer => new Color(0.25f, 0.8f, 1f),
        BossVariant.HiveMind => new Color(0.35f, 1f, 0.55f),
        _ => new Color(0.84f, 0.49f, 1f)
    };

    public static string BossTactic(BossVariant variant) => variant switch
    {
        BossVariant.Warden => "BREAK ARMOR  /  KEEP CLEAR OF SHOCKWAVES",
        BossVariant.Overseer => "DODGE ENERGY STRIKES  /  USE COVER",
        BossVariant.HiveMind => "ELIMINATE SHIELDED ESCORTS  /  CONTROL THE HORDE",
        _ => "BREAK ARMOR  /  DESTROY NODES  /  FINISH WITH A CAPSHOT"
    };

    public static float StartupGlow(float secondsSincePower) =>
        Mathf.Clamp01(secondsSincePower / 0.6f) * Mathf.Clamp01((4f - secondsSincePower) / 2.8f);

    // How bright the main lights run (EmergencySunLevel / EmergencyLampLevel at level 0, full at 1),
    // eased so the facility visibly powers up rather than snapping on
    public static float MainLight(float emergencyLevel, float level) =>
        Mathf.Lerp(emergencyLevel, 1f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(level)));

    // An area's ambient light on emergency power
    public static Color EmergencyAmbient(Color ambient)
    {
        Color dim = Color.Lerp(ambient, EmergencyTint * Mathf.Max(ambient.maxColorComponent, 0.01f), 0.5f) * EmergencyAmbientLevel;
        float grey = dim.grayscale;
        if (grey < EmergencyAmbientFloor) dim *= EmergencyAmbientFloor / Mathf.Max(grey, 0.001f);
        dim.a = 1f;
        return dim;
    }

    // Seconds after power returns before the power wave reaches a point this far from the Reactor
    public static float PowerWaveDelay(float distance) => Mathf.Clamp(distance / PowerWaveSpeed, 0f, PowerWaveMaxDelay);

    // An area's light level, seconds into the power wave, for an area the wave reaches after delay s
    public static float AreaLightLevel(float waveSeconds, float delay) => Mathf.Clamp01((waveSeconds - delay) / LightsOnSeconds);

    public static string BossWarning(BossVariant variant) =>
        InfectedRules.BossName(variant) + " SIGNAL DETECTED. BRACE.";

    public static int InfectionStage(int wave) => Mathf.Clamp(wave / InfectionStageWaves, 0, MaxInfectionStage);

    public static bool TryParse(string motion, string power, out KineticMotion m, out KineticPower p)
    {
        p = KineticPower.Always;
        m = motion == "spin" ? KineticMotion.Spin : motion == "swing" ? KineticMotion.Swing : KineticMotion.Bob;
        if (motion != "spin" && motion != "swing" && motion != "bob") return false;
        if (power == "always") p = KineticPower.Always;
        else if (power == "powered") p = KineticPower.Powered;
        else if (power == "faulty") p = KineticPower.Faulty;
        else return false;
        return true;
    }

    // An area's look: dark areas run dim and emergency-red until power is restored; each infection stage
    // tints the fog toward the Vault's corruption and thickens it
    public static void ZoneLook(Color ambient, Color fog, float density, bool dark, bool powered, int stage,
        out Color ambientOut, out Color fogOut, out float densityOut)
    {
        if (dark && !powered)
        {
            ambient = Color.Lerp(ambient * 0.72f, EmergencyTint, 0.18f);
            fog = Color.Lerp(fog * 0.7f, EmergencyTint, 0.12f);
            density *= 1.15f;
        }
        stage = Mathf.Clamp(stage, 0, MaxInfectionStage);
        ambientOut = Color.Lerp(ambient, CorruptionTint, 0.05f * stage);
        fogOut = Color.Lerp(fog, CorruptionTint, 0.1f * stage);
        densityOut = density * (1f + 0.12f * stage);
        ambientOut.a = fogOut.a = 1f;
    }

    // Seconds of motion a kinetic group has made: all of time, none while unpowered then a linear
    // spin-up, or short jerks every couple of seconds until power comes back
    public static float RunTime(KineticPower power, bool powered, float secondsSincePower, float time)
    {
        switch (power)
        {
            case KineticPower.Powered:
                if (!powered) return 0f;
                float s = Mathf.Max(0f, secondsSincePower);
                return s < SpinUpSeconds ? s * s / (2f * SpinUpSeconds) : s - SpinUpSeconds / 2f;
            case KineticPower.Faulty:
                if (powered) return time;
                const float cycle = 2.3f, burst = 0.25f, step = 0.6f;
                float k = Mathf.Floor(time / cycle);
                return (k + Mathf.Clamp01((time - k * cycle) / burst)) * step;
            default:
                return time;
        }
    }

    // Degrees about the group's axis: speed is turns a second (spin) or swings a second (swing, amount
    // degrees each way); phase is in degrees
    public static float Angle(KineticMotion motion, float run, float speed, float amount, float phase)
    {
        if (motion == KineticMotion.Spin) return Mathf.Repeat(speed * 360f * run + phase, 360f);
        if (motion == KineticMotion.Swing) return amount * Mathf.Sin((speed * 360f * run + phase) * Mathf.Deg2Rad);
        return 0f;
    }

    // Metres along the group's axis (bob only): amount each way, speed bobs a second
    public static float Offset(KineticMotion motion, float run, float speed, float amount, float phase)
    {
        return motion == KineticMotion.Bob ? amount * Mathf.Sin((speed * 360f * run + phase) * Mathf.Deg2Rad) : 0f;
    }

    // The smallest zone holding point, or -1 (rooms inside bigger spaces win)
    public static int ZoneAt(IList<Bounds> zones, Vector3 point)
    {
        int best = -1;
        float bestVolume = float.MaxValue;
        for (int i = 0; i < zones.Count; i++)
        {
            if (!zones[i].Contains(point)) continue;
            Vector3 s = zones[i].size;
            float volume = s.x * s.y * s.z;
            if (volume < bestVolume) { best = i; bestVolume = volume; }
        }
        return best;
    }

    private static readonly string[] UnpoweredMessages =
    {
        "REACTOR OFFLINE. BACKUP CELLS AT 12%.",
        "COOL THE REACTOR CORE TO RESTORE POWER.",
        "CONTAINMENT BREACH. SEAL ALL BULKHEADS.",
        "VENTILATION FAILURE IN THE RESEARCH WING.",
    };
    private static readonly string[] PoweredMessages =
    {
        "REACTOR ONLINE. FACILITY SYSTEMS RESTORED.",
        "ARC TRAPS ARMED. WATCH THE FLOORS.",
        "TRANSIT DOORS ON MAIN POWER.",
        "VENTILATION RESTORED. AIR QUALITY POOR.",
    };
    private static readonly string[] CorruptedMessages =
    {
        "CORRUPTION SPREADING. QUARANTINE FAILING.",
        "VAULT INTEGRITY CRITICAL.",
        "SPECIMEN ACTIVITY ABOVE SAFE LIMITS.",
    };
    public const string BossMessage = "PATIENT ZERO SIGNAL DETECTED. BRACE.";
    public const string FinalMessage = "FINAL CONTAINMENT WAVE. HOLD THE LINE.";

    // The PA before nextWave (finalWave 0: endless): the same on every client
    public static string PaMessage(int nextWave, bool powered, int stage, int finalWave, int bossInterval)
    {
        if (finalWave > 0 && nextWave == finalWave) return FinalMessage;
        if (bossInterval > 0 && nextWave > 0 && nextWave % bossInterval == 0) return BossMessage;
        int n = Mathf.Max(0, nextWave);
        if (stage >= 2 && n % 2 == 1) return CorruptedMessages[n / 2 % CorruptedMessages.Length];
        string[] list = powered ? PoweredMessages : UnpoweredMessages;
        return list[n % list.Length];
    }
}
