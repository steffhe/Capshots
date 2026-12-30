using System.Collections.Generic;
using UnityEngine;

// Shared synthesized sound effects for cues that aren't tied to one player's body: match flow (countdown,
// FIGHT, time warnings, lead, match point and the winning cap), objectives (dropped caps, capture points), the social
// blips (chat, players joining, ready), awards, impacts and near misses, Outbreak's revives, map doors,
// restored power (and each Containment area's lights coming on), modification stations and electrical arcs, the loading screen's loop, Containment
// 09's area ambience loops and facility PA chime (played by ContainmentAtmosphere), and each match map's
// own ambience bed (played by Manager.Cues).
// Local presentation only, on every client; nothing here is networked. Play2D is for interface cues;
// PlayAt places a sound in the world with the same soft fall-off as PlayerSounds' foley, scaled to a
// chosen range. Clips are made on first use, so no audio files need to be imported.
public static class GameSfx
{
    private const int Rate = 44100;
    private const int PoolSize = 16;

    private static GameObject host;
    private static AudioSource ui;
    private static AudioSource[] pool;
    private static int nextPooled;
    // Lower numbers win. Enforce this in the pool even on platforms without native voice priority.
    private const int PassBy = 64, WorldCue = 105, Debris = 170;
    private static readonly int[] ranks = new int[PoolSize];
    private static readonly Dictionary<int, AnimationCurve> rolloffs = new Dictionary<int, AnimationCurve>();
    // Impacts this frame: a shotgun blast is 8 pellets, a couple of impact sounds are plenty
    private static int impactFrame = -1, impactsThisFrame;
    private static float lastWhizAt = -10f;
    private static AudioListener listener;
    private static int listenerScanFrame = -1;

    #region Playing

    // An interface cue, not placed in the world. Follows the effects volume (the listener's).
    public static void Play2D(AudioClip clip, float volume, float pitch = 1f)
    {
        if (clip == null || !EnsureHost()) return;
        ui.pitch = pitch;
        ui.PlayOneShot(clip, volume);
    }

    // A sound at a point in the world, full within 2 m and fading out completely by maxDistance
    public static void PlayAt(AudioClip clip, Vector3 position, float volume, float maxDistance = 45f, float pitch = 1f)
        => PlayWorld(clip, position, volume, maxDistance, pitch, WorldCue);

    private static void PlayWorld(AudioClip clip, Vector3 position, float volume, float maxDistance, float pitch, int rank)
    {
        if (clip == null || !EnsureHost()) return;
        int slot = -1;
        for (int i = 0; i < PoolSize; i++)
        {
            int index = (nextPooled + i) % PoolSize;
            if (!pool[index].isPlaying) { slot = index; break; }
            if (ranks[index] >= rank && (slot < 0 || ranks[index] > ranks[slot])) slot = index;
        }
        if (slot < 0) return;
        nextPooled = (slot + 1) % PoolSize;
        ranks[slot] = rank;
        AudioSource source = pool[slot];
        source.priority = rank;
        source.transform.position = position;
        source.maxDistance = maxDistance;
        source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, Rolloff(maxDistance));
        source.pitch = pitch;
        source.clip = clip;
        source.volume = volume;
        source.Play();
    }

    // A looping world source for something that stays put (a capture point's hum), owned by the caller
    public static AudioSource NewLoop(GameObject owner, AudioClip clip, float maxDistance)
    {
        AudioSource source = owner.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = true;
        source.clip = clip;
        source.volume = 0f;
        source.spatialBlend = 1f;
        source.dopplerLevel = 0f;
        source.rolloffMode = AudioRolloffMode.Custom;
        source.maxDistance = maxDistance;
        source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, Rolloff(maxDistance));
        return source;
    }

    // A shot ending on scenery: a crack off hard surfaces, a duller thud off plaster and dirt
    public static void Impact(Vector3 point, ShotEffects.Surface surface)
    {
        if (impactFrame != Time.frameCount) { impactFrame = Time.frameCount; impactsThisFrame = 0; }
        if (impactsThisFrame >= 2) return;
        Vector3? ear = ListenerPosition();
        if (!ear.HasValue) return;
        // Leave one cue for a close hit even if distant pellets arrive first.
        float distanceSq = (point - ear.Value).sqrMagnitude;
        if (distanceSq >= 35f * 35f || (distanceSq > 15f * 15f && impactsThisFrame != 0)) return;
        impactsThisFrame++;
        bool soft = surface == ShotEffects.Surface.Plaster || surface == ShotEffects.Surface.Dirt;
        PlayWorld(soft ? ImpactSoft : ImpactHard, point, soft ? 0.07f : 0.075f, 35f, Random.Range(0.9f, 1.12f), Debris);
    }

    // Someone else's shot passing close by the listener: a whiz where it passed nearest
    public static void NearMiss(Vector3 from, Vector3 to)
    {
        if (Time.time - lastWhizAt < 0.08f) return;
        Vector3? ear = ListenerPosition();
        if (!ear.HasValue) return;
        Vector3 line = to - from;
        float length = line.magnitude;
        if (length < 4f) return;
        Vector3 dir = line / length;
        float along = Vector3.Dot(ear.Value - from, dir);
        // Not from right beside the shooter, and not a shot that ended on (or in front of) the listener
        if (along < 3f || along > length - 1f) return;
        Vector3 nearest = from + dir * along;
        float distance = Vector3.Distance(nearest, ear.Value);
        if (distance > 2.5f) return;
        lastWhizAt = Time.time;
        float closeness = 1f - distance / 2.5f;
        PlayWorld(Whiz, nearest, 0.015f + 0.023f * closeness, 12f, Random.Range(0.92f, 1.1f), PassBy);
    }

    private static Vector3? ListenerPosition()
    {
        if (listener == null || !listener.isActiveAndEnabled)
        {
            if (listenerScanFrame == Time.frameCount) return null;
            listenerScanFrame = Time.frameCount;
            listener = null;
            foreach (AudioListener l in Object.FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (l.enabled) { listener = l; break; }
            }
        }
        return listener != null ? listener.transform.position : (Vector3?)null;
    }

    // Scene-local: made in the scene that first needs it and gone with it
    internal static void PrepareWorldPool() => EnsureHost();

    private static bool EnsureHost()
    {
        if (host != null) return true;
        host = new GameObject("Game Sfx");
        ui = host.AddComponent<AudioSource>();
        ui.playOnAwake = false;
        ui.priority = 60;
        ui.spatialBlend = 0f;
        pool = new AudioSource[PoolSize];
        for (int i = 0; i < PoolSize; i++)
        {
            GameObject go = new GameObject("World Sfx " + i);
            go.transform.SetParent(host.transform, false);
            AudioSource s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 1f;
            s.dopplerLevel = 0f;
            s.rolloffMode = AudioRolloffMode.Custom;
            pool[i] = s;
        }
        nextPooled = 0;
        return true;
    }

    // PlayerSounds' foley curve stretched to maxDistance: full within 2 m, then falling off like a
    // real sound (about -5 dB at a quarter of the range), easing to silence over its last third
    internal static AnimationCurve Rolloff(float maxDistance)
    {
        int key = Mathf.RoundToInt(maxDistance);
        if (rolloffs.TryGetValue(key, out AnimationCurve cached)) return cached;
        float reference = maxDistance / 4.5f;
        System.Func<float, float> volume = d =>
            1f / (1f + Mathf.Pow(Mathf.Max(0f, d - 2f) / reference, 1.5f))
            * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(maxDistance * 0.66f, maxDistance, d)));
        const int steps = 30;
        Keyframe[] keys = new Keyframe[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            float x = (float)i / steps;
            float d = x * maxDistance;
            const float h = 0.05f;
            float lo = Mathf.Max(0f, d - h);
            float slope = (volume(d + h) - volume(lo)) / (d + h - lo) * maxDistance;
            keys[i] = new Keyframe(x, volume(d), slope, slope);
        }
        AnimationCurve curve = new AnimationCurve(keys);
        rolloffs[key] = curve;
        return curve;
    }

    #endregion

    #region Clips

    // Makes every clip ahead of time, one a frame, so none is synthesized in the middle of a fight
    internal static System.Collections.Generic.IEnumerable<AudioClip> Clips()
    {
        System.Func<AudioClip>[] all =
        {
            () => Tick, () => TickFinal, () => Go, () => TimeWarning, () => ClockTick, () => MatchPointUs, () => MatchPointThem, () => WinningCap,
            () => LeadTaken, () => LeadLost, () => Alert, () => Respawn, () => ShieldDown, () => Slide, () => AimIn, () => AimOut,
            () => ScopeIn, () => ScopeOut, () => DryFire, () => Heartbeat, () => ImpactHard, () => ImpactSoft, () => Whiz,
            () => CapLand, () => CapTick, () => CapVanish, () => CapCollected, () => CapLost, () => CapSaved, () => PointCaptured,
            () => TeamCapture, () => PointLost, () => PointAttack, () => CaptureLoop, () => ContestedLoop, () => Chat, () => Join,
            () => Leave, () => ReadyOn, () => ReadyOff, () => Award, () => HighlightReveal, () => StationInstall, () => ArcZap,
            () => SpitterVoice, () => BloaterVoice, () => LatcherVoice,
            () => InfectedChatter, () => InfectedScreech, () => InfectedBlink,
            () => SquadmateDown, () => ReviveLoop, () => Revived, () => Ping, () => PingEnemy, () => EliteRegenerate, () => EpicOffer,
            () => RocketRumble, () => LobbyBlastOff, () => ShuttleEngine, () => ShuttleIgnition,
            () => DoorOpen, () => PowerRestored, () => AreaPowerOn, () => PaChime, () => BossAlarm, () => ReactorStartup, () => LoadingLoop,
        };
        foreach (System.Func<AudioClip> make in all)
        {
            AudioClip clip;
            using (new Unity.Profiling.ProfilerMarker("Capshots.GameSfx.PrewarmClip").Auto()) clip = make();
            yield return clip;
        }
    }

    public static System.Collections.IEnumerator Prewarm()
    {
        foreach (AudioClip clip in Clips()) yield return null;
    }

    private static readonly float[] GoChord = { 440f, 554.37f, 659.25f, 880f };
    private static readonly float[] AwardChord = { 783.99f, 987.77f, 1174.7f, 1568f };
    private static AudioClip tick, tickFinal, go, timeWarning, clockTick, matchPointUs, matchPointThem, winningCap, leadTaken, leadLost, alert;
    private static AudioClip respawn, shieldDown, slide, aimIn, aimOut, scopeIn, scopeOut, dryFire, heartbeat;
    private static AudioClip impactHard, impactSoft, whiz;
    private static AudioClip capLand, capTick, capVanish, capCollected, capLost, capSaved;
    private static AudioClip pointCaptured, teamCapture, pointLost, pointAttack, captureLoop, contestedLoop;
    private static AudioClip chat, join, leave, readyOn, readyOff, award, loadingLoop, highlightReveal;
    private static AudioClip doorOpen, powerRestored, areaPowerOn, stationInstall, arcZap, paChime;
    private static AudioClip spitterVoice, bloaterVoice, latcherVoice;
    private static AudioClip infectedChatter, infectedScreech, infectedBlink;
    private static AudioClip squadmateDown, reviveLoop, revived, ping, pingEnemy, eliteRegenerate, epicOffer;
    private static readonly Dictionary<string, AudioClip> ambience = new Dictionary<string, AudioClip>();
    private static readonly float[] Drips = { 0.4f, 1.7f, 2.3f, 3.5f };
    private static readonly float[] ChimeTimes = { 0.2f, 1.4f, 3.5f }, ChimeNotes = { 1046.5f, 1318.5f, 1568f };
    private static readonly float[] Bubbles = { 0.3f, 0.45f, 1.1f, 1.9f, 2.05f, 2.8f, 3.4f, 3.55f };

    // Match flow
    public static AudioClip HighlightReveal => highlightReveal ??= Make("Highlight Reveal", 1.6f, t =>
        Note(t, 0f, 392f, 5f) * .45f + Note(t, .14f, 587.33f, 5f) * .35f +
        Note(t, .28f, 783.99f, 4f) * .42f + Note(t, .42f, 987.77f, 3.5f) * .35f +
        Note(t, .42f, 1174.66f, 4f) * .25f + Tone(t, 75f) * Decay(t, 7f) * .25f);

    public static AudioClip Tick => tick ??= Make("Countdown Tick", 0.07f, t => Tone(t, 1250f) * Decay(t, 70f) + Tone(t, 2500f) * Decay(t, 140f) * 0.3f);
    public static AudioClip TickFinal => tickFinal ??= Make("Countdown Tick Final", 0.16f, t => (Tone(t, 1870f) + Tone(t, 2805f) * 0.35f) * Decay(t, 28f));
    // FIGHT!: a rush of air rising into a bright A major chord over a thump
    public static AudioClip Go => go ??= MakeNoisy("Go", 0.95f, 5, (t, n, f) =>
    {
        float rush = f.Band(n, 0.05f + 0.25f * Mathf.Clamp01(t / 0.18f), 0.4f) * 2.5f * Mathf.Clamp01(t / 0.15f) * Decay(Mathf.Max(0f, t - 0.15f), 10f);
        float chordAt = 0.12f;
        float chord = 0f;
        if (t > chordAt)
        {
            float c = t - chordAt;
            foreach (float f0 in GoChord) chord += Buzz(c, f0, 0.3f);
            chord *= 0.25f * Mathf.Clamp01(c / 0.015f) * Decay(c, 3.2f);
        }
        float thump = Tone(t - chordAt, 65f) * (t > chordAt ? Decay(t - chordAt, 18f) : 0f);
        return rush + chord + thump * 0.7f;
    });
    // A minute (or 30 seconds) left: two firm beeps
    public static AudioClip TimeWarning => timeWarning ??= Make("Time Warning", 0.5f, t =>
        Beep(t, 0f, 0.14f, 880f) + Beep(t, 0.2f, 0.14f, 880f));
    // The last ten seconds: a wooden tick
    public static AudioClip ClockTick => clockTick ??= Make("Clock Tick", 0.06f, t => (Tone(t, 1600f) * 0.7f + Tone(t, 820f) * 0.5f) * Decay(t, 85f));
    // Match point for you: a low boom under a quick A minor run (A C E) landing on a ringing A with its
    // fifth, wavering slightly, so it reads as the moment the match turns
    public static AudioClip MatchPointUs => matchPointUs ??= Make("Match Point", 1.3f, t =>
    {
        float boom = (Tone(t, 55f) + Tone(t, 110f) * 0.6f) * Mathf.Clamp01(t / 0.01f) * Decay(t, 6f) * 0.8f;
        float run = Note(t, 0f, 440f, 12f) + Note(t, 0.08f, 523.25f, 12f) + Note(t, 0.16f, 659.25f, 12f);
        float land = t < 0.26f ? 0f : (BuzzNote(t, 0.26f, 880f, 2.6f) + Note(t, 0.26f, 1318.51f, 3f) * 0.6f +
            Note(t, 0.26f, 659.25f, 2.8f) * 0.5f) * (0.85f + 0.15f * Tone(t - 0.26f, 7f));
        return boom + run + land;
    });
    // A rival (or the other team) at match point: two low heartbeat thumps under a falling E C A
    public static AudioClip MatchPointThem => matchPointThem ??= Make("Enemy Match Point", 1.2f, t =>
    {
        float pulse = 0f;
        for (int i = 0; i < 2; i++)
        {
            float c = t - i * 0.32f;
            if (c > 0f) pulse += (Tone(c, 55f) + Tone(c, 82.41f) * 0.5f) * Mathf.Clamp01(c / 0.01f) * Decay(c, 9f);
        }
        float fall = BuzzNote(t, 0f, 659.25f, 9f) + BuzzNote(t, 0.16f, 523.25f, 9f) + BuzzNote(t, 0.32f, 440f, 3.5f) +
            Note(t, 0.32f, 220f, 3f) * 0.6f;
        return (pulse + fall) * 0.8f;
    });
    // The match-winning cap: a bright rising C major sparkle (C E G C) over a held chord, heard by everyone
    public static AudioClip WinningCap => winningCap ??= Make("Winning Cap", 1.4f, t =>
    {
        float sparkle = Note(t, 0f, 1046.5f, 9f) + Note(t, 0.06f, 1318.51f, 9f) + Note(t, 0.12f, 1567.98f, 9f) + Note(t, 0.18f, 2093f, 4f);
        float chord = t < 0.18f ? 0f : (Note(t, 0.18f, 523.25f, 2.2f) + Note(t, 0.18f, 659.25f, 2.2f) + Note(t, 0.18f, 783.99f, 2.2f)) * 0.6f;
        float boom = (Tone(t, 65.41f) + Tone(t, 130.81f) * 0.5f) * Mathf.Clamp01(t / 0.01f) * Decay(t, 5f) * 0.7f;
        return sparkle + chord + boom;
    });
    public static AudioClip LeadTaken => leadTaken ??= Make("Lead Taken", 0.4f, t => Note(t, 0f, 783.99f, 16f) + Note(t, 0.08f, 1174.7f, 7f));
    public static AudioClip LeadLost => leadLost ??= Make("Lead Lost", 0.45f, t => Note(t, 0f, 587.33f, 14f) + Note(t, 0.1f, 392f, 6f));
    // Something that needs attention (a new host): three quick beeps
    public static AudioClip Alert => alert ??= Make("Alert", 0.45f, t => Beep(t, 0f, 0.07f, 1100f) + Beep(t, 0.12f, 0.07f, 1100f) + Beep(t, 0.24f, 0.12f, 1320f));

    // The player
    // Materialising: a rising sweep with a sparkle of noise, settling on a soft ping
    public static AudioClip Respawn => respawn ??= MakeNoisy("Respawn", 0.85f, 13, (t, n, f) =>
    {
        float x = Mathf.Clamp01(t / 0.55f);
        float sweep = Mathf.Sin(f.Phase(Mathf.Lerp(180f, 900f, x * x))) * Mathf.Clamp01(t / 0.05f) * (t < 0.55f ? 0.5f + 0.5f * x : Decay(t - 0.55f, 18f));
        float sparkle = (n - f.Low(n, 0.3f)) * Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.6f)) * 0.5f;
        float ping = t > 0.5f ? (Tone(t - 0.5f, 1760f) + Tone(t - 0.5f, 2640f) * 0.4f) * Decay(t - 0.5f, 9f) * 0.6f : 0f;
        return sweep * 0.6f + sparkle + ping;
    });
    // Spawn protection gone: a glassy shimmer falling away
    public static AudioClip ShieldDown => shieldDown ??= MakeNoisy("Shield Down", 0.4f, 17, (t, n, f) =>
        Mathf.Sin(f.Phase(Mathf.Lerp(1400f, 480f, Mathf.Sqrt(t / 0.4f)))) * Decay(t, 7f) * (0.75f + 0.25f * Tone(t, 31f)) + (n - f.Low(n, 0.2f)) * Decay(t, 40f) * 0.4f);
    // A slide: the hover field scraping along the floor
    public static AudioClip Slide => slide ??= MakeNoisy("Slide", 0.55f, 19, (t, n, f) =>
    {
        float env = Mathf.Clamp01(t / 0.025f) * Decay(t, 4.5f);
        float scrape = f.Band(n, 0.18f, 0.03f) * 4f * (0.8f + 0.2f * Tone(t, 37f));
        return (scrape + Tone(t, 90f) * 0.4f) * env;
    });
    public static AudioClip AimIn => aimIn ??= MakeNoisy("Aim In", 0.1f, 23, (t, n, f) => f.Band(n, 0.3f, 0.05f) * 2.5f * Mathf.Clamp01(t / 0.01f) * Decay(t, 45f) + Tone(t, 760f) * Decay(t, 70f) * 0.4f);
    public static AudioClip AimOut => aimOut ??= MakeNoisy("Aim Out", 0.1f, 29, (t, n, f) => f.Band(n, 0.25f, 0.05f) * 2.5f * Mathf.Clamp01(t / 0.01f) * Decay(t, 50f) + Tone(t, 560f) * Decay(t, 70f) * 0.35f);
    // The scope: a small servo whirring as the lens zooms, then a click
    public static AudioClip ScopeIn => scopeIn ??= MakeNoisy("Scope In", 0.26f, 31, (t, n, f) =>
        Mathf.Sin(f.Phase(Mathf.Lerp(420f, 950f, t / 0.2f))) * 0.35f * (t < 0.2f ? Mathf.Clamp01(t / 0.02f) : 0f) * (0.7f + 0.3f * Tone(t, 60f))
        + (t > 0.2f ? (n * 0.6f + Tone(t, 2600f)) * Decay(t - 0.2f, 120f) : 0f));
    public static AudioClip ScopeOut => scopeOut ??= MakeNoisy("Scope Out", 0.22f, 37, (t, n, f) =>
        Mathf.Sin(f.Phase(Mathf.Lerp(900f, 380f, t / 0.18f))) * 0.3f * Mathf.Clamp01(t / 0.01f) * Mathf.Clamp01((0.18f - t) / 0.01f) * (0.7f + 0.3f * Tone(t, 60f))
        + (n * 0.5f + Tone(t, 1900f)) * Decay(t, 140f) * 0.8f);
    // Trying to fire with no energy: an empty click and a little fizzle
    public static AudioClip DryFire => dryFire ??= MakeNoisy("Dry Fire", 0.16f, 41, (t, n, f) =>
        (n * 0.7f + Tone(t, 3100f) * 0.4f) * Decay(t, 260f) + Mathf.Sin(f.Phase(Mathf.Lerp(620f, 200f, t / 0.16f))) * Decay(t, 22f) * 0.35f);
    // Low health: lub-dub, with harmonics over the 60 Hz thump so small speakers can still play it
    public static AudioClip Heartbeat => heartbeat ??= Make("Heartbeat", 0.42f, t => Thump(t, 0f, 1f) + Thump(t, 0.16f, 0.7f));

    // Combat
    public static AudioClip ImpactHard => impactHard ??= MakeNoisy("Impact Hard", 0.2f, 43, (t, n, f) =>
        (n - f.Low(n, 0.15f)) * Decay(t, 110f) * 0.9f + Tone(t, 2450f) * Decay(t, 38f) * 0.25f + Mathf.Sin(f.Phase(Mathf.Lerp(900f, 280f, t / 0.12f))) * Decay(t, 30f) * 0.3f);
    public static AudioClip ImpactSoft => impactSoft ??= MakeNoisy("Impact Soft", 0.2f, 47, (t, n, f) =>
        f.Low(n, 0.08f) * 4f * Mathf.Clamp01(t / 0.002f) * Decay(t, 32f) + Tone(t, 120f + 60f * Decay(t, 40f)) * Decay(t, 28f) * 0.5f);
    public static AudioClip Whiz => whiz ??= MakeNoisy("Whiz", 0.32f, 53, (t, n, f) =>
    {
        float env = Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Clamp01(t / 0.3f)), 2f) * (t < 0.12f ? 1f : Decay(t - 0.12f, 5f));
        return (f.Band(n, 0.35f, 0.12f) * 3f + Mathf.Sin(f.Phase(Mathf.Lerp(1500f, 700f, t / 0.3f))) * 0.35f) * env;
    });

    // Cap Grab
    public static AudioClip CapLand => capLand ??= Make("Cap Land", 0.45f, t =>
        Tone(t, 90f) * Mathf.Clamp01(t / 0.003f) * Decay(t, 30f) * 0.6f + (Tone(t, 1318.5f) + Tone(t, 1975.5f) * 0.5f) * Mathf.Clamp01(t / 0.004f) * Decay(t, 8f) * 0.5f);
    public static AudioClip CapTick => capTick ??= Make("Cap Tick", 0.08f, t => Tone(t, 2100f) * Decay(t, 60f));
    public static AudioClip CapVanish => capVanish ??= MakeNoisy("Cap Vanish", 0.45f, 59, (t, n, f) =>
        Mathf.Sin(f.Phase(Mathf.Lerp(1600f, 300f, Mathf.Sqrt(t / 0.45f)))) * Decay(t, 6f) * 0.6f + (n - f.Low(n, 0.25f)) * Decay(t, 12f) * 0.35f);
    public static AudioClip CapCollected => capCollected ??= MakeNoisy("Cap Collected", 0.32f, 61, (t, n, f) =>
        Mathf.Sin(f.Phase(Mathf.Lerp(600f, 1700f, Mathf.Clamp01(t / 0.12f)))) * Mathf.Clamp01(t / 0.004f) * Decay(t, 11f) * 0.6f + n * Decay(t, 80f) * 0.3f);
    // Your cap taken: three falling notes
    public static AudioClip CapLost => capLost ??= Make("Cap Lost", 0.65f, t =>
        BuzzNote(t, 0f, 783.99f, 12f) + BuzzNote(t, 0.11f, 622.25f, 12f) + BuzzNote(t, 0.22f, 523.25f, 5f));
    public static AudioClip CapSaved => capSaved ??= Make("Cap Saved", 0.4f, t => Note(t, 0f, 659.25f, 14f) + Note(t, 0.08f, 987.77f, 7f));

    // Domination
    public static AudioClip PointCaptured => pointCaptured ??= Make("Point Captured", 1f, t =>
    {
        float v = Note(t, 0f, 523.25f, 16f) + Note(t, 0.07f, 659.25f, 16f) + Note(t, 0.14f, 783.99f, 16f);
        if (t > 0.21f)
        {
            float c = t - 0.21f;
            v += (Buzz(c, 523.25f, 0.4f) + Buzz(c, 783.99f, 0.4f) + Buzz(c, 1046.5f, 0.4f)) * 0.3f * Mathf.Clamp01(c / 0.01f) * Decay(c, 3f);
        }
        return v;
    });
    public static AudioClip TeamCapture => teamCapture ??= Make("Team Capture", 0.5f, t => Note(t, 0f, 523.25f, 14f) * 0.8f + Note(t, 0.09f, 783.99f, 7f) * 0.8f);
    public static AudioClip PointLost => pointLost ??= Make("Point Lost", 0.75f, t => BuzzNote(t, 0f, 392f, 9f) + BuzzNote(t, 0.16f, 311.13f, 3.5f));
    public static AudioClip PointAttack => pointAttack ??= Make("Point Under Attack", 0.6f, t =>
    {
        float v = 0f;
        for (int i = 0; i < 4; i++) v += Beep(t, i * 0.13f, 0.09f, i % 2 == 0 ? 880f : 660f) * 0.8f;
        return v;
    });
    // Loops for the point being taken (pitch rises with the capture) and contested (a sour beating)
    public static AudioClip CaptureLoop => captureLoop ??= Make("Capture Loop", 1f, t =>
        (Tone(t, 220f) * 0.5f + Tone(t, 330f) * 0.3f + Tone(t, 660f) * 0.12f) * (0.65f + 0.35f * Tone(t, 8f)), edges: false);
    public static AudioClip ContestedLoop => contestedLoop ??= Make("Contested Loop", 1f, t =>
        (Buzz(t, 300f, 0.5f) + Buzz(t, 318f, 0.5f)) * 0.5f * (0.55f + 0.45f * Mathf.Sign(Tone(t, 12f))), edges: false);

    // Social and results
    public static AudioClip Chat => chat ??= Make("Chat", 0.09f, t => Tone(t, Mathf.Lerp(1500f, 1850f, t / 0.09f)) * Mathf.Clamp01(t / 0.004f) * Decay(t, 40f));
    public static AudioClip Join => join ??= Make("Join", 0.22f, t => Note(t, 0f, 880f, 30f) + Note(t, 0.07f, 1318.5f, 18f));
    public static AudioClip Leave => leave ??= Make("Leave", 0.22f, t => Note(t, 0f, 1318.5f, 30f) + Note(t, 0.07f, 880f, 18f));
    public static AudioClip ReadyOn => readyOn ??= Make("Ready", 0.2f, t => Note(t, 0f, 1046.5f, 30f) + Note(t, 0.06f, 1568f, 18f));
    public static AudioClip ReadyOff => readyOff ??= Make("Not Ready", 0.2f, t => Note(t, 0f, 783.99f, 30f) + Note(t, 0.06f, 587.33f, 18f));
    // An award card: a bright bell chord with a sparkle running up over it
    // Outbreak revives: a falling two-tone warning when a squadmate goes down, a soft pulsing hum while
    // one is being revived (its pitch rises with the progress), and a bright rising chime when it's done
    public static AudioClip SquadmateDown => squadmateDown ??= Make("Squadmate Down", 0.7f, t =>
        BuzzNote(t, 0f, 659.25f, 8f) * 0.8f + BuzzNote(t, 0.18f, 440f, 4f) * 0.8f);
    public static AudioClip ReviveLoop => reviveLoop ??= Make("Revive Loop", 1f, t =>
        (Tone(t, 330f) * 0.45f + Tone(t, 495f) * 0.3f + Tone(t, 990f) * 0.1f) * (0.6f + 0.4f * Tone(t, 6f)), edges: false);
    public static AudioClip Revived => revived ??= Make("Revived", 0.8f, t =>
        Note(t, 0f, 523.25f, 12f) + Note(t, 0.08f, 659.25f, 12f) + Note(t, 0.16f, 783.99f, 10f) + Note(t, 0.24f, 1046.5f, 5f));

    // A Regenerating elite knitting itself back together: a wavering rise with a soft shimmer over it
    public static AudioClip EliteRegenerate => eliteRegenerate ??= Make("Elite Regenerate", 0.9f, t =>
        (Tone(t, 420f + 360f * t) * 0.6f + Tone(t, 840f + 720f * t) * 0.25f) * (0.65f + 0.35f * Tone(t, 11f))
        * Mathf.Clamp01(t / 0.15f) * Decay(t, 2.5f) + Note(t, 0.35f, 1567.98f, 9f) * 0.3f + Note(t, 0.5f, 2093f, 9f) * 0.2f);
    // Upgrade cards with an Epic among them: a bright rising arpeggio that rings into a chord
    public static AudioClip EpicOffer => epicOffer ??= Make("Epic Offer", 1.3f, t =>
        Note(t, 0f, 659.25f, 10f) * 0.7f + Note(t, 0.07f, 830.61f, 10f) * 0.7f + Note(t, 0.14f, 987.77f, 10f) * 0.7f
        + (Note(t, 0.21f, 1318.5f, 2.6f) + Note(t, 0.21f, 987.77f, 2.6f) * 0.6f + Note(t, 0.21f, 1661.22f, 3f) * 0.4f) * 0.8f);

    // Outbreak pings: two quick bright blips for a spot, a sharper rising pair for an enemy
    public static AudioClip Ping => ping ??= Make("Ping", 0.25f, t => Note(t, 0f, 1567.98f, 26f) + Note(t, 0.07f, 2093f, 20f) * 0.7f);
    public static AudioClip PingEnemy => pingEnemy ??= Make("Ping Enemy", 0.28f, t => BuzzNote(t, 0f, 880f, 24f) * 0.7f + BuzzNote(t, 0.08f, 1318.5f, 18f) * 0.7f);

    // A heavy door unlocking and sinking away: a clunk, a hiss of pressure, a low grinding rumble
    public static AudioClip DoorOpen => doorOpen ??= MakeNoisy("Door Open", 1.3f, 71, (t, n, f) =>
    {
        float clunk = Thump(t, 0f, 1f) + Thump(t, 0.09f, 0.6f);
        float hiss = (n - f.Low(n, 0.35f)) * Mathf.Clamp01((t - 0.08f) / 0.05f) * Decay(Mathf.Max(0f, t - 0.08f), 9f) * 0.5f;
        float rumble = f.Band(n, 0.02f, 0.004f) * 9f * Mathf.Clamp01((t - 0.15f) / 0.2f) * Mathf.Clamp01((1.3f - t) / 0.35f);
        return clunk + hiss + rumble + Tone(t, 55f + 10f * t) * 0.25f * Mathf.Clamp01((t - 0.15f) / 0.2f) * Mathf.Clamp01((1.3f - t) / 0.4f);
    });
    private static AudioClip ventBreach, podBreach, fabricatorBreach, bossAlarm, reactorStartup;
    public static AudioClip Breach(FacilityEntrance entrance)
    {
        switch (entrance)
        {
            case FacilityEntrance.Vent:
                return ventBreach ??= MakeNoisy("Vent breach", 0.48f, 113, (t, n, f) => Thump(t, 0f, 0.7f) + f.Band(n, 0.2f, 0.025f) * 3f * Decay(t, 8f));
            case FacilityEntrance.Pod:
                return podBreach ??= MakeNoisy("Pod pressure release", 0.65f, 127, (t, n, f) => f.Band(n, 0.3f, 0.035f) * 3f * Mathf.Clamp01(t * 25f) * Decay(t, 6f) + Tone(t, 330f) * Decay(t, 12f) * 0.25f);
            case FacilityEntrance.Fabricator:
                return fabricatorBreach ??= Make("Fabricator launch", 0.55f, t => Thump(t, 0f, 0.7f) + Buzz(t, 90f + 160f * t, 0.35f) * Decay(t, 5f) * 0.5f + Note(t, 0.18f, 660f, 12f));
            default: return DoorOpen;
        }
    }
    public static AudioClip BossAlarm => bossAlarm ??= Make("Boss alarm", 1.6f, t =>
        BuzzNote(t, 0f, 110f, 2f) * 0.7f + BuzzNote(t, 0.36f, 82.5f, 2f) * 0.6f + Note(t, 0.8f, 220f, 4f));
    // One clustered ignition for the lobby formation, fading before the three-second handoff: an ignition
    // crack and boom with a falling sub, then a deep rocket roar (four-pole low-passed, darkening as the
    // drones climb away) under a rising whoosh. No bare noise, so no hiss.
    private static AudioClip lobbyBlastOff;
    // A distant launch (RocketLaunch): a deep rumble with a slow crackle over it, looped
    private static AudioClip rocketRumble;
    internal static AudioClip RocketRumble => rocketRumble ??= MakeLoop("Rocket Rumble", 5f, 311, (t, n, f) =>
        f.Low4(0, n, .012f) * 9f + f.Low4(1, n, .05f) * 2.6f * (.55f + .45f * Tone(t, 7f) * Tone(t, 11f)));

    internal static AudioClip LobbyBlastOff => lobbyBlastOff ??= MakeNoisy("Lobby blast off", 1.05f, 307, (t, n, f) =>
    {
        float rise = Mathf.SmoothStep(0f, 1f, t / .18f);
        float fade = 1f - Mathf.SmoothStep(0f, 1f, (t - .45f) / .6f);
        float roar = f.Low4(0, n, .07f - .04f * Mathf.SmoothStep(0f, 1f, (t - .3f) / .75f)) * 14f * rise * fade;
        float crack = f.Low4(1, n, .25f) * 3f * Decay(t, 30f);
        float whoosh = f.Resonant(n, 300f + 900f * Mathf.SmoothStep(0f, 1f, (t - .05f) / .85f), .6f) * .5f * rise * fade;
        float sub = Mathf.Sin(f.Phase(45f + 25f * Decay(t, 8f))) * .5f * Mathf.Clamp01(t / .01f) * Decay(t, 3.5f);
        return roar + crack + whoosh + sub + Thump(t, 0f, .8f);
    });

    // The launch camera controls the fan pitch and level. Whole cycles keep the motor loop seamless.
    private static AudioClip shuttleEngine, shuttleIgnition;
    internal static AudioClip ShuttleEngine => shuttleEngine ??= Make("Shuttle turbines", 1f, t =>
        (Tone(t, 61f) + .5f * Tone(t, 123f) + .24f * Tone(t, 247f) + .1f * Tone(t, 734f))
        * (.75f + .15f * Tone(t, 17f)), false);

    internal static AudioClip ShuttleIgnition => shuttleIgnition ??= MakeNoisy("Shuttle ignition", 1.8f, 301, (t, n, f) =>
        Thump(t, 0f, 1f) + f.Band(n, .15f, .014f) * 3f * Mathf.Clamp01(t * 14f) * Decay(t, 2.5f)
        + Note(t, .12f, 146.83f, 2.3f) + Note(t, .37f, 220f, 2.7f) + Note(t, .58f, 293.66f, 3f));

    public static AudioClip ReactorStartup => reactorStartup ??= Make("Reactor startup", 2.8f, t =>
        (Buzz(t, 55f + 55f * Mathf.Clamp01(t / 2f), 0.35f) * 0.5f + Tone(t, 110f) * 0.2f)
        * Mathf.Clamp01(t / 0.7f) * Mathf.Clamp01((2.8f - t) / 0.5f) + Note(t, 1.4f, 440f, 4f) + Note(t, 1.8f, 660f, 4f));

    // Power back on: a hum rising to pitch, then two bright notes
    public static AudioClip PowerRestored => powerRestored ??= Make("Power Restored", 1.4f, t =>
    {
        float rise = Mathf.Clamp01(t / 0.7f);
        float hum = (Buzz(t, 50f + 70f * rise * rise, 0.4f) * 0.5f + Tone(t, 2f * (50f + 70f * rise * rise)) * 0.2f) * rise * Mathf.Clamp01((1.4f - t) / 0.5f);
        return hum + Note(t, 0.72f, 880f, 7f) + Note(t, 0.86f, 1318.5f, 5f);
    });
    // An area's lights coming on as the power wave reaches it: a heavy relay clunk, then the lamps' hum swelling in
    public static AudioClip AreaPowerOn => areaPowerOn ??= MakeNoisy("Area Power On", 1.2f, 331, (t, n, f) =>
    {
        float clunk = Thump(t, 0f, 1f) + Thump(t, 0.06f, 0.45f) + f.Band(n, 0.3f, 0.05f) * 1.5f * Decay(t, 40f);
        float swell = Mathf.Clamp01((t - 0.08f) / 0.5f) * Mathf.Clamp01((1.2f - t) / 0.45f);
        return clunk + (Buzz(t, 100f, 0.3f) * 0.3f + Tone(t, 200f) * 0.12f) * swell;
    });
    // An Outbreak station installing a modification: a charging hum under a rising four-note arpeggio
    // (played pitched per station)
    public static AudioClip StationInstall => stationInstall ??= Make("Station Install", 0.75f, t =>
    {
        float hum = Buzz(t, 90f + 60f * Mathf.Clamp01(t / 0.4f), 0.35f) * 0.25f * Mathf.Clamp01((0.75f - t) / 0.3f);
        return hum + Note(t, 0f, 523.25f, 18f) * 0.7f + Note(t, 0.07f, 659.25f, 16f) * 0.7f
            + Note(t, 0.14f, 783.99f, 12f) * 0.75f + Note(t, 0.22f, 1046.5f, 6f) * 0.8f;
    });
    // An electrical arc: a crackle of filtered noise over a buzzing snap (Overcharger arcs, arc traps)
    public static AudioClip ArcZap => arcZap ??= MakeNoisy("Arc Zap", 0.32f, 73, (t, n, f) =>
    {
        float crackle = f.Band(n, 0.35f, 0.1f) * 3f * Decay(t, 14f) * (0.6f + 0.4f * Mathf.Sign(Tone(t, 61f)));
        return crackle + Buzz(t, 140f, 0.5f) * 0.45f * Decay(t, 18f) + Tone(t, 2400f) * 0.15f * Decay(t, 60f);
    });

    // Outbreak's infected (played pitched per kind). Chatter: a broken voice chip, stuttering through
    // random pitches in short gated bursts
    public static AudioClip InfectedChatter => infectedChatter ??= MakeNoisy("Infected Chatter", 0.62f, 79, (t, n, f) =>
    {
        int step = Mathf.FloorToInt(t * 26f);
        float hash = Mathf.Repeat(Mathf.Sin(step * 12.9898f) * 43758.55f, 1f);
        float gate = hash > 0.3f ? 1f : 0f;
        float pitch = 180f + 620f * hash;
        float voice = Buzz(t, pitch, 0.6f) * 0.55f + Tone(t, pitch * 1.5f) * 0.15f;
        float crush = Mathf.Round(voice * 5f) / 5f;
        float hiss = f.Band(n, 0.4f, 0.1f) * 1.6f * (1f - gate);
        return (crush * gate + hiss) * Mathf.Clamp01(t / 0.01f) * Mathf.Clamp01((0.62f - t) / 0.08f);
    });
    public static AudioClip SpecialVoice(InfectedKind kind) =>
        kind == InfectedKind.Spitter ? SpitterVoice : kind == InfectedKind.Bloater ? BloaterVoice
        : kind == InfectedKind.Latcher ? LatcherVoice : InfectedScreech;

    // Three rising bubbles under an escaping hiss.
    private static AudioClip SpitterVoice => spitterVoice ??= MakeNoisy("Spitter", 0.72f, 281, (t, n, f) =>
    {
        float bubble = t % 0.24f;
        return (Tone(bubble, 340f + 1800f * bubble) * Decay(bubble, 16f)
            + f.Band(n, 0.6f, 0.18f) * 0.75f) * Mathf.Sin(Mathf.PI * t / 0.72f);
    });

    // A sagging motor with a rattling upper harmonic for small speakers.
    private static AudioClip BloaterVoice => bloaterVoice ??= Make("Bloater", 1.05f, t =>
    {
        float phase = t * (115f - 24f * t) + 0.15f * Tone(t, 6f);
        return (Tone(phase, 1f) + 0.45f * Tone(phase, 3f) + 0.2f * Tone(phase, 5f))
            * Mathf.Sin(Mathf.PI * t / 1.05f);
    });

    // Two bursts of three short metallic clicks.
    private static AudioClip LatcherVoice => latcherVoice ??= MakeNoisy("Latcher", 0.64f, 283, (t, n, f) =>
    {
        float burst = t % 0.32f;
        float click = burst % 0.075f;
        return burst >= 0.225f ? 0f : (Tone(click, 1630f) + 0.6f * Tone(click, 2740f) + n) * Decay(click, 85f);
    });

    // Winding up an attack: a distorted howl bending down, with grit under it
    public static AudioClip InfectedScreech => infectedScreech ??= MakeNoisy("Infected Screech", 0.7f, 83, (t, n, f) =>
    {
        float bend = 520f - 300f * Mathf.Clamp01(t / 0.6f) + 25f * Mathf.Sin(t * 70f);
        float howl = Mathf.Clamp(Buzz(t, bend, 0.8f) * 1.8f, -0.8f, 0.8f) + Tone(t, bend * 0.5f) * 0.3f;
        float grit = f.Band(n, 0.25f, 0.05f) * 2.2f;
        return (howl * 0.6f + grit * 0.35f) * Mathf.Clamp01(t / 0.03f) * Mathf.Clamp01((0.7f - t) / 0.2f);
    });
    // A glitch blink: a digital tear, a fizz of static and a rising chirp
    public static AudioClip InfectedBlink => infectedBlink ??= MakeNoisy("Infected Blink", 0.3f, 89, (t, n, f) =>
    {
        float tear = Mathf.Sign(Tone(t, 90f + 900f * t)) * 0.3f * Decay(t, 10f);
        float fizz = (n - f.Low(n, 0.3f)) * 1.2f * Decay(t, 16f);
        float chirp = Tone(t, 700f + 2600f * t) * 0.35f * Decay(t, 9f);
        return tear + fizz + chirp;
    });
    public static AudioClip Award => award ??= MakeNoisy("Award", 0.9f, 67, (t, n, f) =>
    {
        float v = 0f;
        foreach (float f0 in AwardChord) v += (Tone(t, f0) + Tone(t, f0 * 2.76f) * 0.15f) * 0.25f;
        v *= Mathf.Clamp01(t / 0.006f) * Decay(t, 4f);
        int ping = Mathf.FloorToInt(t / 0.06f);
        if (ping < 4)
        {
            float pt = t - ping * 0.06f;
            v += Tone(pt, 2093f * (1f + ping * 0.25f)) * Decay(pt, 25f) * 0.2f;
        }
        return v + (n - f.Low(n, 0.3f)) * Decay(t, 25f) * 0.15f;
    });
    // Under the loading screen: a slow, quiet A minor pad. Four seconds whose tones all fit whole
    // cycles into it, so it loops without a click.
    public static AudioClip LoadingLoop => loadingLoop ??= Make("Loading Loop", 4f, t =>
    {
        float breathe = 0.75f + 0.25f * Tone(t, 0.5f);
        float pad = Tone(t, 110f) * 0.35f + Tone(t, 110.25f) * 0.25f + Tone(t, 164.75f) * 0.2f + Tone(t, 220f) * 0.18f + Tone(t, 261.75f) * 0.14f * (0.5f + 0.5f * Tone(t, 0.25f)) + Tone(t, 329.5f) * 0.1f * (0.5f - 0.5f * Tone(t, 0.25f));
        return pad * breathe;
    }, edges: false);

    // Containment 09's facility PA: a three-note public-address chime before the announcement
    public static AudioClip PaChime => paChime ??= Make("PA Chime", 1.5f, t =>
        Note(t, 0f, 659.25f, 3.5f) + Note(t, 0.28f, 523.25f, 3.5f) + Note(t, 0.56f, 392f, 2.5f));

    // A Containment 09 area's background loop by kind (a "z" line's sound), or null for none. Four
    // seconds each; every tone fits whole cycles into that, and the noise is crossfaded round the loop.
    public static AudioClip Ambience(string kind)
    {
        if (string.IsNullOrEmpty(kind)) return null;
        if (ambience.TryGetValue(kind, out AudioClip clip)) return clip;
        const float L = 4f, M = 6f;
        switch (kind)
        {
            // An empty hangar: low air and a hull creak now and then
            case "hangar":
                // A steady, dark rumble (four-pole low-passed, no hiss) over a low hull tone, and the creak
                clip = MakeLoop("Ambience Hangar", L, 81, (t, n, f) =>
                    f.Low4(0, n, 0.008f) * 8f + (Tone(t, 49f) + Tone(t, 49.25f) * 0.7f + Tone(t, 98f) * 0.3f) * 0.1f
                    + Tone(t, 73.5f + 4f * Tone(t, 1.5f)) * 0.08f * Mathf.Clamp01(1f - Mathf.Abs(t - 2.6f) / 0.5f));
                break;
            // Containment 09's other areas follow the same rules as the hangar: noise only as four-pole
            // low-passed rumble, no slow swells. A humming workshop with a press clanking every second
            case "machinery":
                clip = MakeLoop("Ambience Machinery", L, 82, (t, n, f) =>
                    Buzz(t, 50f, 0.3f) * 0.2f + f.Low4(0, n, 0.012f) * 6f + Thump(t % 1f, 0f, 0.5f)
                    + Tone(t % 1f, 1760f) * Decay(t % 1f, 40f) * 0.06f);
                break;
            // Quiet ventilation and a faint mains hum
            case "quarters":
                clip = MakeLoop("Ambience Quarters", L, 83, (t, n, f) =>
                    f.Low4(0, n, 0.012f) * 7f + Tone(t, 60f) * 0.05f + Tone(t, 120f) * 0.02f);
                break;
            // Air handlers and a terminal chirping
            case "hub":
                clip = MakeLoop("Ambience Hub", L, 84, (t, n, f) =>
                    f.Low4(0, n, 0.012f) * 6f + Tone(t, 120f) * 0.06f
                    + Blip(t, 1.2f, 0.06f, 1320f) * 0.05f + Blip(t, 1.32f, 0.06f, 1760f) * 0.04f);
                break;
            // Tanks bubbling under an uneasy, beating tone
            case "labs":
                clip = MakeLoop("Ambience Labs", L, 85, (t, n, f) =>
                {
                    float bubbles = 0f;
                    foreach (float at in Bubbles)
                        bubbles += t >= at ? Tone(t - at, 300f + 900f * (t - at)) * Mathf.Min(1f, (t - at) / 0.003f) * Decay(t - at, 40f) * 0.06f : 0f;
                    return f.Low4(0, n, 0.01f) * 5f + bubbles + (Tone(t, 440f) + Tone(t, 443.25f)) * 0.025f + Tone(t, 110f) * 0.1f;
                });
                break;
            // The core's deep, throbbing hum
            case "reactor":
                clip = MakeLoop("Ambience Reactor", L, 86, (t, n, f) =>
                    Buzz(t, 55f, 0.4f) * 0.35f * (0.75f + 0.25f * Tone(t, 1f)) + Tone(t, 110f) * 0.12f + f.Low4(0, n, 0.008f) * 6f);
                break;
            // Damp air, dripping and insects in the infected plants
            case "biodome":
                clip = MakeLoop("Ambience Biodome", L, 87, (t, n, f) =>
                {
                    float drip = 0f;
                    foreach (float at in Drips)
                        drip += t >= at ? Tone(t - at, 1400f + 600f * Decay(t - at, 30f)) * Decay(t - at, 35f) * 0.12f : 0f;
                    float insects = Tone(t, 4200f) * 0.008f * Mathf.Max(0f, Tone(t, 12f));
                    return f.Low4(0, n, 0.01f) * 6f + drip + insects;
                });
                break;
            // A cold, empty bay: low air, a crate settling and distant metal knocks
            case "cargo":
                clip = MakeLoop("Ambience Cargo", L, 88, (t, n, f) =>
                    f.Low4(0, n, 0.008f) * 7f + Thump(t, 0.9f, 0.35f) + Clank(t, 2.4f, 420f) + Clank(t, 3.3f, 610f) * 0.6f);
                break;
            // A quiet dome: low air, a few soft chimes from the instruments and the telescope's motor turning
            case "observatory":
                clip = MakeLoop("Ambience Observatory", L, 89, (t, n, f) =>
                {
                    // Each chime's age wraps round the loop, so the last one rings on into the start instead
                    // of being cut off (a click) when the loop restarts
                    float chimes = 0f;
                    for (int i = 0; i < ChimeTimes.Length; i++)
                    {
                        float age = Mathf.Repeat(t - ChimeTimes[i], L);
                        chimes += Tone(age, ChimeNotes[i]) * Mathf.Min(1f, age / 0.004f) * Decay(age, 3f) * 0.05f;
                    }
                    float motor = Tone(t, 180f + 40f * Mathf.Clamp01(t - 2f)) * 0.04f * Mathf.Clamp01((t - 2f) / 0.1f) * Mathf.Clamp01((3.2f - t) / 0.1f);
                    return f.Low4(0, n, 0.008f) * 6f + chimes + motor;
                });
                break;
            // A sour, beating drone with a slow heartbeat
            case "vault":
                clip = MakeLoop("Ambience Vault", L, 90, (t, n, f) =>
                    (Buzz(t, 41.25f, 0.4f) + Buzz(t, 43.5f, 0.4f)) * 0.25f + Thump(t % 2f, 0f, 0.6f) + Thump(t % 2f, 0.28f, 0.4f)
                    + f.Low4(0, n, 0.008f) * 6f);
                break;
            // The match maps' own beds (Manager.Cues), a little longer so their events don't repeat as often.
            // Mostly tones; any noise goes through four-pole low-passes or a resonant band so it reads as
            // rumble or wind rather than hiss. Proving Ground in orbit: the platform's life-support drone
            // beating slowly, a low rush of air, soft telemetry blips and the hull ticking in the sun
            case "orbit":
                clip = MakeLoop("Ambience Orbit", M, 91, (t, n, f) =>
                    (Tone(t, 55f) + Tone(t, 55.25f) * 0.8f + Tone(t, 110f) * 0.5f + Tone(t, 82.5f) * 0.35f * (0.6f + 0.4f * Tone(t, 1f / 6f))) * 0.12f
                    + f.Low4(0, n, 0.01f) * 6f
                    + Blip(t, 1.1f, 0.05f, 2093f) * 0.05f + Blip(t, 1.2f, 0.05f, 2637f) * 0.04f + Blip(t, 4.3f, 0.07f, 1568f) * 0.04f
                    + HullTick(t, 2.7f, 3200f) * 0.6f + HullTick(t, 5.2f, 2600f) * 0.4f);
                break;
            // Downtown: the city's steady low traffic rumble and birds now and then
            case "downtown":
                clip = MakeLoop("Ambience Downtown", M, 92, (t, n, f) =>
                    f.Low4(0, n, 0.008f) * 9f
                    + Chirp(t, 0.8f) + Chirp(t, 0.95f) * 0.7f + Chirp(t, 3.9f) * 0.8f + Chirp(t, 5.4f) * 0.6f);
                break;
            // Lunar Outpost: inside the habitat, a steady mains hum over a low rumble and a soft data blip
            case "lunar":
                clip = MakeLoop("Ambience Lunar", M, 93, (t, n, f) =>
                    (Tone(t, 60f) * 0.5f + Tone(t, 120f) * 0.25f + Tone(t, 180f) * 0.1f) * 0.15f + f.Low4(0, n, 0.01f) * 3f
                    + Blip(t, 2.2f, 0.12f, 880f) * 0.03f);
                break;
            // The Office: the low roar of air conditioning and a faint strip-light hum
            case "office":
                clip = MakeLoop("Ambience Office", M, 94, (t, n, f) =>
                    f.Low4(0, n, 0.012f) * 7f * (0.92f + 0.08f * Tone(t, 0.5f)) + (Tone(t, 120f) + Tone(t, 240f) * 0.4f) * 0.02f);
                break;
            // Test Site 07: desert wind gusting (noise through a resonant band that rises with each gust) over a
            // low rumble, and a distant metal creak
            case "testsite":
                clip = MakeLoop("Ambience Test Site", M, 95, (t, n, f) =>
                {
                    float gust = 0.6f + 0.4f * Mathf.Max(0f, Tone(t, 1f / 6f));
                    return f.Resonant(n, 240f + 120f * gust, 0.5f) * 0.12f * gust + f.Low4(0, n, 0.006f) * 7f * (0.7f + 0.3f * gust)
                        + Tone(t, 98f + 6f * Tone(t, 1.5f)) * 0.06f * Mathf.Max(0f, 1f - Mathf.Abs(t - 4.2f) / 0.45f);
                });
                break;
            default:
                return null;
        }
        ambience[kind] = clip;
        return clip;
    }

    #endregion

    #region Synthesis

    // Filter state for one clip being made, plus the integrated phase for sweeps
    private class Filters
    {
        private float low1, low2, band1, band2, phase, svfLow, svfBand;
        private readonly float[] lows = new float[16];
        // Four one-pole low-passes in a row (24 dB an octave), slot 0-3, so noise becomes a rumble with no hiss
        public float Low4(int slot, float x, float k)
        {
            for (int i = slot * 4; i < slot * 4 + 4; i++)
            {
                lows[i] += (x - lows[i]) * k;
                x = lows[i];
            }
            return x;
        }
        // A resonant band-pass (state-variable filter) round frequency; lower damping rings more
        public float Resonant(float x, float frequency, float damping)
        {
            float g = 2f * Mathf.Sin(Mathf.PI * frequency / Rate);
            float high = x - svfLow - damping * svfBand;
            svfBand += g * high;
            svfLow += g * svfBand;
            return svfBand;
        }
        public float Low(float x, float k) { low1 += (x - low1) * k; return low1; }
        // The difference of two low-passes: noise in a band between them
        public float Band(float x, float fast, float slow)
        {
            band1 += (x - band1) * fast;
            band2 += (x - band2) * slow;
            return band1 - band2;
        }
        public float Phase(float frequency) { phase += 2f * Mathf.PI * frequency / Rate; return phase; }
    }

    private static AudioClip Make(string name, float length, System.Func<float, float> wave, bool edges = true)
        => Build(name, length, edges, 0, (t, n, f) => wave(t));

    private static AudioClip MakeNoisy(string name, float length, int seed, System.Func<float, float, Filters, float> wave)
        => Build(name, length, true, seed, wave);

    // Same peak level (0.9) as the other synthesized sounds, so the play volume alone sets how loud it is
    private static AudioClip Build(string name, float length, bool edges, int seed, System.Func<float, float, Filters, float> wave)
    {
        AudioClip baked = ProceduralAssets.Audio(name);
        if (baked != null) return baked;
        int samples = Mathf.CeilToInt(length * Rate);
        float[] data = new float[samples];
        System.Random rng = new System.Random(seed);
        Filters filters = new Filters();
        float peak = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / Rate;
            float noise = (float)rng.NextDouble() * 2f - 1f;
            float edge = edges ? Mathf.Clamp01(i / 32f) * Mathf.Clamp01((samples - i) / 256f) : 1f;
            data[i] = (float)System.Math.Tanh(wave(t, noise, filters)) * edge;
            peak = Mathf.Max(peak, Mathf.Abs(data[i]));
        }
        if (peak > 0f)
        {
            float gain = 0.9f / peak;
            for (int i = 0; i < samples; i++) data[i] *= gain;
        }
        AudioClip clip = AudioClip.Create(name, samples, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // A seamless loop for sounds with noise in: made half a second longer, with that tail faded into
    // the head, so the end runs on into the start without a click
    private static AudioClip MakeLoop(string name, float length, int seed, System.Func<float, float, Filters, float> wave)
    {
        AudioClip baked = ProceduralAssets.Audio(name);
        if (baked != null) return baked;
        int samples = Mathf.CeilToInt(length * Rate), fade = Rate / 2;
        float[] data = new float[samples + fade];
        System.Random rng = new System.Random(seed);
        Filters filters = new Filters();
        for (int i = 0; i < data.Length; i++)
        {
            float noise = (float)rng.NextDouble() * 2f - 1f;
            data[i] = (float)System.Math.Tanh(wave((float)i / Rate % length, noise, filters));
        }
        float peak = 0f;
        float[] loop = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float w = i < fade ? (float)i / fade : 1f;
            loop[i] = i < fade ? data[i] * w + data[samples + i] * (1f - w) : data[i];
            peak = Mathf.Max(peak, Mathf.Abs(loop[i]));
        }
        if (peak > 0f)
        {
            float gain = 0.9f / peak;
            for (int i = 0; i < samples; i++) loop[i] *= gain;
        }
        AudioClip clip = AudioClip.Create(name, samples, 1, Rate, false);
        clip.SetData(loop, 0);
        return clip;
    }

    // A tiny metallic tick from 'at'
    private static float HullTick(float t, float at, float frequency)
    {
        if (t < at) return 0f;
        float c = t - at;
        return (Tone(c, frequency) + Tone(c, frequency * 1.47f) * 0.5f) * Mathf.Clamp01(c / 0.001f) * Decay(c, 90f) * 0.12f;
    }

    // A distant metal knock from 'at': a short ringing tone with an inharmonic overtone
    private static float Clank(float t, float at, float frequency)
    {
        if (t < at) return 0f;
        float c = t - at;
        return (Tone(c, frequency) + Tone(c, frequency * 2.4f) * 0.5f) * Mathf.Min(1f, c / 0.002f) * Decay(c, 14f) * 0.12f;
    }

    // A soft sine blip from 'at' for 'length' seconds
    private static float Blip(float t, float at, float length, float frequency)
    {
        if (t < at || t > at + length) return 0f;
        float c = t - at;
        return Tone(c, frequency) * Mathf.Min(1f, c / 0.005f) * Mathf.Min(1f, (length - c) / 0.02f);
    }

    // A distant bird: two quick falling whistles from 'at'
    private static float Chirp(float t, float at)
    {
        float v = 0f;
        for (int i = 0; i < 2; i++)
        {
            float c = t - at - i * 0.09f;
            if (c < 0f || c > 0.07f) continue;
            v += Tone(c, 3800f - 9000f * c) * Mathf.Sin(Mathf.PI * c / 0.07f);
        }
        return v * 0.05f;
    }

    private static float Thump(float t, float at, float level)
    {
        if (t < at) return 0f;
        float c = t - at;
        return (Tone(c, 60f + 20f * Decay(c, 30f)) + Tone(c, 120f) * 0.5f + Tone(c, 240f) * 0.2f) * Mathf.Clamp01(c / 0.004f) * Decay(c, 24f) * level;
    }

    private static float Tone(float t, float frequency) => Mathf.Sin(2f * Mathf.PI * frequency * t);
    private static float Decay(float t, float speed) => Mathf.Exp(-t * speed);

    // Keeps a sample inside -1 to 1 for the clips that aren't normalised (PlayerSounds, FeedbackUI):
    // untouched up to 0.8, peaks beyond that rounded off towards 1 instead of cut flat, which
    // crackled on the noise bursts (landing, thrust, swing)
    internal static float SoftLimit(float x)
    {
        float size = Mathf.Abs(x);
        return size <= 0.8f ? x : Mathf.Sign(x) * (0.8f + 0.2f * (float)System.Math.Tanh((size - 0.8f) / 0.2f));
    }

    // A sine with a squarer, buzzier edge (buzz 0 = pure)
    private static float Buzz(float t, float frequency, float buzz)
    {
        float sine = Tone(t, frequency);
        return (sine + buzz * (float)System.Math.Tanh(4f * sine)) / (1f + buzz);
    }

    // A bright plucked note from 'at', with its octave on top
    private static float Note(float t, float at, float frequency, float decay)
    {
        if (t < at) return 0f;
        float c = t - at;
        return (Tone(c, frequency) + Tone(c, frequency * 2f) * 0.25f) * Mathf.Clamp01(c / 0.004f) * Decay(c, decay) * 0.5f;
    }

    private static float BuzzNote(float t, float at, float frequency, float decay)
    {
        if (t < at) return 0f;
        float c = t - at;
        return Buzz(c, frequency, 0.6f) * Mathf.Clamp01(c / 0.005f) * Decay(c, decay) * 0.5f;
    }

    // A held, square-ish beep from 'at' for 'length' seconds
    private static float Beep(float t, float at, float length, float frequency)
    {
        if (t < at || t > at + length) return 0f;
        float c = t - at;
        return Buzz(c, frequency, 0.5f) * Mathf.Clamp01(c / 0.004f) * Mathf.Clamp01((length - c) / 0.01f) * 0.5f;
    }

    #endregion
}
