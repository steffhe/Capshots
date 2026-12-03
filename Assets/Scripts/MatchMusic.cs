using System.Collections;
using UnityEngine;

// Scene-local music: a quiet range loop, the menu loop softly under the lobby, warmup and countdown,
// the final stretch's loop (TensionMusic) for a match's last minute or match point, and one track
// carried across the awards and results: the victory loop for winners, the menu loop otherwise (and
// for results without awards). Stop fades to silence (the match itself has no music). Tracks fade
// under loading and follow MusicOutput.
public class MatchMusic : MonoBehaviour
{
    private enum Track { None, Range, Victory, Menu, Lobby, Tension }

    private const float FadeIn = 1f, Crossfade = 1.5f, FadeOut = 0.8f;

    private static MatchMusic instance;
    private static AudioClip victory, tension;
    private static bool buildingTension;

    // Two sources, so one track can fade out while the next fades in
    private AudioSource current, previous;
    private Track wanted = Track.None, playing = Track.None;
    private float currentFade, previousFade, leaveFade = 1f;
    private float currentLevel, previousLevel;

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

    // Every frame while waiting or counting down: the menu loop, quietly
    public static void PlayLobby()
    {
        MatchMusic music = Instance();
        if (music.wanted == Track.Lobby) return;
        music.wanted = Track.Lobby;
        music.StartCoroutine(MenuAudio.BuildMusic());
    }

    // Every frame in the final stretch
    public static void PlayTension()
    {
        MatchMusic music = Instance();
        if (music.wanted == Track.Tension) return;
        music.wanted = Track.Tension;
        PrepareTension();
    }

    // Starts making the final stretch's loop ahead of time, a step a frame (safe to call every frame)
    public static void PrepareTension()
    {
        if (tension == null && !buildingTension) Instance().StartCoroutine(BuildTension());
    }

    // Fades out whatever plays (safe to call every frame, and with no music made yet)
    public static void Stop()
    {
        if (instance != null) instance.wanted = Track.None;
    }

    private static IEnumerator BuildTension()
    {
        buildingTension = true;
        TensionMusic maker = new TensionMusic();
        IEnumerator steps = maker.Build();
        while (steps.MoveNext()) yield return null;
        tension = maker.Clip;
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
            Track.Victory => victory,
            Track.Tension => tension,
            _ => null
        };
        bool inMap = wanted == Track.Range || wanted == Track.Lobby || wanted == Track.Tension;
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
            currentLevel = wanted switch { Track.Range => 0.28f, Track.Lobby => 0.3f, Track.Tension => 0.65f, _ => 1f };
            currentFade = 0f;
            current.volume = 0f;
            current.clip = clip;
            current.Play();
            playing = wanted;
        }

        float dt = Time.unscaledDeltaTime;
        currentFade = Mathf.MoveTowards(currentFade, playing == Track.None ? 0f : 1f, dt / (previous.isPlaying ? Crossfade : FadeIn));
        previousFade = Mathf.MoveTowards(previousFade, 0f, dt / Crossfade);
        if (previousFade <= 0f && previous.isPlaying) previous.Stop();

        // Out under the loading screen, for the next map or the menu
        leaveFade = Mathf.MoveTowards(leaveFade, LoadingScreen.Visible ? 0f : 1f, dt / FadeOut);

        float level = MenuAudio.MusicLevel * GameSettings.MusicOutput * leaveFade;
        current.volume = level * currentFade * currentLevel;
        previous.volume = level * previousFade * previousLevel;
    }

    private void OnDestroy()
    {
        // A build cut short with the scene starts again next time
        buildingTension = false;
        if (instance == this) instance = null;
    }
}
