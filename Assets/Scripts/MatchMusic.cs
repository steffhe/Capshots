using System.Collections;
using UnityEngine;

// Scene-local music: a quiet range loop, the menu loop softly under the lobby, warmup and countdown,
// the final stretch's loop (TensionMusic) for a match's last minute or match point, building with its
// peak layer (a second loop kept in step on its own source) as the end gets closer, and one track
// carried across the awards and results: the victory loop for winners, the menu loop otherwise (and
// for results without awards), with the victory loop softly under the Play of the Game. Stop fades to
// silence (the match itself has no music). Tracks fade under loading and follow MusicOutput.
public class MatchMusic : MonoBehaviour
{
    private enum Track { None, Range, Victory, Menu, Lobby, Tension, FacilityQuiet, FacilityCombat, FacilityCritical, FacilityEvacuation, Highlight }

    private const float FadeIn = 1f, Crossfade = 1.5f, FadeOut = 0.8f;

    private static MatchMusic instance;
    private static AudioClip victory, tension, tensionPeak;
    private static bool buildingTension, buildingFacility;
    private static AudioClip facilityQuiet, facilityCombat, facilityCritical;

    // Two sources, so one track can fade out while the next fades in
    private AudioSource current, previous;
    // The final stretch's peak layer, in step with the tension loop; its level follows the intensity
    private AudioSource layer;
    private float intensity, layerLevel;
    private Track wanted = Track.None, playing = Track.None;
    private float currentFade, previousFade, leaveFade = 1f;
    private float currentLevel, previousLevel, levelTarget;

    // Build the shared endgame tracks under the startup/loading budget, without creating
    // scene-local audio sources or changing the selected track.
    internal static IEnumerator PrewarmShared()
    {
        if (victory == null)
        {
            VictoryMusic maker = new VictoryMusic();
            IEnumerator steps = maker.Build();
            while (steps.MoveNext()) yield return null;
            victory = maker.Clip;
        }
        if (tension == null && !buildingTension)
        {
            IEnumerator steps = BuildTension();
            while (steps.MoveNext()) yield return null;
        }
    }

    // Starts making the clips, so they're ready when wanted
    public static void Prepare()
    {
        Instance().StartCoroutine(BuildClips());
    }

    public static void PlayRange()
    {
        MatchMusic music = Instance();
        music.wanted = Track.Range;
        music.StartCoroutine(MenuAudio.BuildMusic());
    }

    public static void PlayVictory() => Instance().wanted = Track.Victory;
    public static void PlayMenu() => Instance().wanted = Track.Menu;
    // Under the Play of the Game (its intro and replay): the victory loop, quietly
    public static void PlayHighlight() => Instance().wanted = Track.Highlight;

    // Every frame while waiting or counting down: the menu loop, quietly
    public static void PlayLobby()
    {
        MatchMusic music = Instance();
        if (music.wanted == Track.Lobby) return;
        music.wanted = Track.Lobby;
        music.StartCoroutine(MenuAudio.BuildMusic());
    }

    // Every frame in the final stretch. intensity 0..1: how close the end is (the peak layer comes in with it)
    public static void PlayTension(float intensity = 0f)
    {
        MatchMusic music = Instance();
        music.intensity = Mathf.Clamp01(intensity);
        if (music.wanted == Track.Tension) return;
        music.wanted = Track.Tension;
        PrepareTension();
    }

    // Starts making the final stretch's loop ahead of time, a step a frame (safe to call every frame)
    public static void PrepareTension()
    {
        if (tension == null && !buildingTension) Instance().StartCoroutine(BuildTension());
    }

    public static void PrepareFacility()
    {
        if (facilityQuiet == null || facilityCombat == null || facilityCritical == null)
        {
            if (!buildingFacility) Instance().StartCoroutine(BuildFacility());
        }
        PrepareTension();
    }

    public static void PlayFacility(FacilityMood mood)
    {
        MatchMusic music = Instance();
        PrepareFacility();
        music.wanted = mood switch { FacilityMood.Combat => Track.FacilityCombat, FacilityMood.Critical => Track.FacilityCritical, FacilityMood.Evacuation => Track.FacilityEvacuation, _ => Track.FacilityQuiet };
    }

    // Outbreak's three score loops (OutbreakMusic), made a slice at a time to avoid browser stalls
    internal static IEnumerator BuildFacility()
    {
        buildingFacility = true;
        foreach (OutbreakMusic.Kind kind in new[] { OutbreakMusic.Kind.Breach, OutbreakMusic.Kind.Isolation, OutbreakMusic.Kind.Containment })
        {
            if (FacilityClip(kind) != null) continue;
            OutbreakMusic maker = new OutbreakMusic(kind);
            IEnumerator steps = maker.Build();
            while (steps.MoveNext()) yield return null;
            if (kind == OutbreakMusic.Kind.Isolation) facilityQuiet = maker.Clip;
            else if (kind == OutbreakMusic.Kind.Breach) facilityCombat = maker.Clip;
            else facilityCritical = maker.Clip;
        }
        buildingFacility = false;
    }

    private static AudioClip FacilityClip(OutbreakMusic.Kind kind) =>
        kind == OutbreakMusic.Kind.Isolation ? facilityQuiet : kind == OutbreakMusic.Kind.Breach ? facilityCombat : facilityCritical;

    // Fades out whatever plays (safe to call every frame, and with no music made yet)
    public static void Stop()
    {
        if (instance != null) instance.wanted = Track.None;
    }

    internal static AudioClip FacilityQuietClip => facilityQuiet;
    internal static AudioClip FacilityCombatClip => facilityCombat;
    internal static AudioClip FacilityCriticalClip => facilityCritical;

    private static IEnumerator BuildTension()
    {
        buildingTension = true;
        TensionMusic maker = new TensionMusic();
        IEnumerator steps = maker.Build();
        while (steps.MoveNext()) yield return null;
        tension = maker.Clip;
        maker = new TensionMusic(true);
        steps = maker.Build();
        while (steps.MoveNext()) yield return null;
        tensionPeak = maker.Clip;
        buildingTension = false;
    }

    private static MatchMusic Instance()
    {
        if (instance == null) instance = new GameObject("Match Music").AddComponent<MatchMusic>();
        return instance;
    }

    private void Awake()
    {
        current = NewSource();
        previous = NewSource();
        layer = NewSource();
    }

    private AudioSource NewSource()
    {
        AudioSource source = gameObject.AddComponent<AudioSource>();
        source.loop = true;
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.volume = 0f;
        // Under the music volume rather than the sound effects' (GameSettings.MusicOutput)
        source.ignoreListenerVolume = true;
        // Ahead of the game's sounds, so it isn't the first thing dropped when many play at once
        source.priority = 0;
        return source;
    }

    private static IEnumerator BuildClips()
    {
        // The victory loop first: the awards come before the results. Made once a session.
        if (victory == null)
        {
            VictoryMusic maker = new VictoryMusic();
            IEnumerator steps = maker.Build();
            while (steps.MoveNext()) yield return null;
            victory = maker.Clip;
        }
        yield return MenuAudio.BuildMusic();
    }

    private void Update()
    {
        // Switch track as soon as the wanted one is ready (a track that isn't ready yet keeps the
        // current one going rather than cutting to silence)
        AudioClip clip = wanted switch
        {
            Track.Range or Track.Menu or Track.Lobby => MenuAudio.MusicClip,
            Track.Victory or Track.Highlight => victory,
            Track.FacilityCritical => facilityCritical != null ? facilityCritical : tension,
            Track.Tension or Track.FacilityEvacuation => tension,
            Track.FacilityQuiet => facilityQuiet,
            Track.FacilityCombat => facilityCombat,
            _ => null
        };
        bool inMap = wanted == Track.Range || wanted == Track.Lobby || wanted == Track.Tension || (wanted >= Track.FacilityQuiet && wanted <= Track.FacilityEvacuation);
        if (wanted == Track.None && playing != Track.None)
        {
            // Out to silence: the playing track becomes the one fading out
            AudioSource old = current;
            current = previous;
            previous = old;
            previousFade = currentFade;
            previousLevel = currentLevel;
            currentFade = 0f;
            current.Stop();
            playing = Track.None;
        }
        else if (wanted != playing && clip != null && clip == current.clip && current.isPlaying)
        {
            // The same loop carries on (the Play of the Game into the winners' awards), only its level moves
            if (!inMap) MenuAudio.EnsureListener(gameObject);
            playing = wanted;
            levelTarget = Level(wanted);
        }
        else if (wanted != playing && clip != null && (!inMap || !LoadingScreen.Visible))
        {
            // The player's camera, and maybe its listener, is switched off by now (the map camera
            // films the end of the match)
            if (!inMap) MenuAudio.EnsureListener(gameObject);
            AudioSource old = current;
            current = previous;
            previous = old;
            previousFade = currentFade;
            previousLevel = currentLevel;
            // Measured (Tools/AudioLevels/music_levels.py): the menu and victory loops are equally loud at 1;
            // the lobby and range loop sit about 10.5 dB under that, the final stretch's loop about 8.5
            currentLevel = levelTarget = Level(wanted);
            currentFade = 0f;
            current.volume = 0f;
            current.clip = clip;
            current.Play();
            playing = wanted;
        }

        float dt = Time.unscaledDeltaTime;
        currentLevel = Mathf.MoveTowards(currentLevel, levelTarget, dt / Crossfade);
        currentFade = Mathf.MoveTowards(currentFade, playing == Track.None ? 0f : 1f, dt / (previous.isPlaying ? Crossfade : FadeIn));
        previousFade = Mathf.MoveTowards(previousFade, 0f, dt / Crossfade);
        if (previousFade <= 0f && previous.isPlaying) previous.Stop();

        // Out under the loading screen, for the next map or the menu
        leaveFade = Mathf.MoveTowards(leaveFade, LoadingScreen.Visible ? 0f : 1f, dt / FadeOut);

        float level = MenuAudio.MusicLevel * GameSettings.MusicOutput * leaveFade;
        current.volume = level * currentFade * currentLevel;
        previous.volume = level * previousFade * previousLevel;
        UpdateLayer(level, dt);
    }

    // The peak layer: started in step with the tension loop, its level easing toward the intensity
    // over a couple of seconds and following the loop's own fade, stopped once the loop is gone
    private void UpdateLayer(float level, float dt)
    {
        bool tensionOn = playing == Track.Tension && current.clip == tension && current.isPlaying;
        if (tensionOn && tensionPeak != null && !layer.isPlaying)
        {
            layer.clip = tensionPeak;
            layer.timeSamples = Mathf.Min(current.timeSamples, tensionPeak.samples - 1);
            layer.Play();
        }
        layerLevel = Mathf.MoveTowards(layerLevel, tensionOn ? intensity : 0f, dt / 2f);
        if (layer.isPlaying && tensionOn)
        {
            // Back in step if it drifts (measured round the loop, so the wrap at its end isn't a drift)
            int drift = Mathf.Abs(layer.timeSamples - current.timeSamples);
            if (Mathf.Min(drift, tension.samples - drift) > 2048) layer.timeSamples = Mathf.Min(current.timeSamples, tensionPeak.samples - 1);
        }
        // Fades in and out with the tension loop itself, never heard without it
        float loopFade = current.clip == tension && current.isPlaying ? currentFade : previous.clip == tension && previous.isPlaying ? previousFade : 0f;
        if (loopFade <= 0f && !tensionOn && layer.isPlaying)
        {
            layer.Stop();
            layerLevel = 0f;
        }
        layer.volume = level * loopFade * layerLevel * Level(Track.Tension) * 0.8f;
    }

    private static float Level(Track track) => track switch
    {
        Track.Range => 0.28f, Track.Lobby => 0.3f, Track.Tension => 0.65f, Track.Highlight => 0.45f, Track.FacilityQuiet => 0.26f,
        Track.FacilityCombat => 0.42f, Track.FacilityCritical => 0.6f, Track.FacilityEvacuation => 0.48f, _ => 1f
    };

    private void OnDestroy()
    {
        // A build cut short with the scene starts again next time
        buildingTension = false;
        buildingFacility = false;
        if (instance == this) instance = null;
    }
}
