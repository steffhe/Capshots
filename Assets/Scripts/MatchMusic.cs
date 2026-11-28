using System.Collections;
using UnityEngine;

// Scene-local music: a quiet menu loop in the shooting range, VictoryMusic over the awards,
// and the menu loop for results and map voting. Tracks fade under loading and follow MusicOutput.
public class MatchMusic : MonoBehaviour
{
    private enum Track { None, Range, Victory, Menu }

    private const float FadeIn = 1f, Crossfade = 1.5f, FadeOut = 0.8f;

    private static MatchMusic instance;
    private static AudioClip victory;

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
            Track.Range or Track.Menu => MenuAudio.MusicClip,
            Track.Victory => victory,
            _ => null
        };
        if (wanted != playing && clip != null && (wanted != Track.Range || !LoadingScreen.Visible))
        {
            // The player's camera, and maybe its listener, is switched off by now (the map camera
            // films the end of the match)
            if (wanted != Track.Range) MenuAudio.EnsureListener(gameObject);
            AudioSource old = current;
            current = previous;
            previous = old;
            previousFade = currentFade;
            previousLevel = currentLevel;
            currentLevel = wanted == Track.Range ? 0.28f : 1f;
            currentFade = 0f;
            current.volume = 0f;
            current.clip = clip;
            current.Play();
            playing = wanted;
        }

        float dt = Time.unscaledDeltaTime;
        currentFade = Mathf.MoveTowards(currentFade, 1f, dt / (previous.isPlaying ? Crossfade : FadeIn));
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
        if (instance == this) instance = null;
    }
}
