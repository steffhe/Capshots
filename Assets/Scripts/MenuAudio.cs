using System.Collections;
using UnityEngine;
using UnityEngine.UI;

// Scene-local UI sounds and, in the main menu, a synthwave loop that fades under loading.
// Music follows GameSettings.MusicOutput; effects follow the listener's effects volume.
public class MenuAudio : MonoBehaviour
{
    internal const float MusicLevel = 0.42f;
    private const float UiLevel = 0.5f;
    private const float FadeIn = 2.5f, FadeOut = 0.8f;
    // New buttons (panels built later, option lists) are looked for this often
    private const float ScanInterval = 0.3f;

    private static MenuAudio instance;
    private static AudioClip music, hover, click, drillStep, drillComplete, matchFinish, matchWon, matchLost, dialogOpen, dialogClose;

    private AudioSource musicSource, uiSource, outbreakAmbience;
    private float outbreakBlend;
    private float fade;
    private float nextScan;
    private float lastClickAt = -1f;

    public static void Create(bool playMusic = true)
    {
        if (instance != null) return;
        MuteLegacyBlips();
        instance = new GameObject("Menu Audio").AddComponent<MenuAudio>();
        if (playMusic) instance.StartMenuMusic();
    }

    private void StartMenuMusic()
    {
        EnsureListener(gameObject);
        musicSource = gameObject.AddComponent<AudioSource>();
        musicSource.loop = true;
        musicSource.playOnAwake = false;
        musicSource.volume = 0f;
        musicSource.ignoreListenerVolume = true;
        StartCoroutine(StartMusic());
    }

    private void Awake()
    {
        uiSource = gameObject.AddComponent<AudioSource>();
        uiSource.playOnAwake = false;
        uiSource.spatialBlend = 0f;

        if (hover == null) BuildUiClips();
    }

    // Nothing is heard without an enabled AudioListener, and the menu scene's camera has its own
    // switched off: switch it on (or give the camera, or failing that the fallback object, one).
    // Returns the listener it switched on or added, or null when one was already listening.
    internal static AudioListener EnsureListener(GameObject fallback)
    {
        AudioListener[] listeners = FindObjectsByType<AudioListener>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        foreach (AudioListener listener in listeners)
        {
            if (listener.enabled) return null;
        }
        Camera main = Camera.main;
        AudioListener onCamera = main != null ? main.GetComponent<AudioListener>() : null;
        AudioListener chosen = onCamera != null ? onCamera : listeners.Length > 0 ? listeners[0] : null;
        if (chosen != null) chosen.enabled = true;
        else chosen = (main != null ? main.gameObject : fallback).AddComponent<AudioListener>();
        return chosen;
    }

    // The menu loop, once BuildMusic has made it (null until then)
    public static AudioClip MusicClip => music;

    // Makes the menu loop, once a session, a slice each frame so nothing stalls while it's made
    public static IEnumerator BuildMusic()
    {
        while (music == null)
        {
            // Shared by everyone who waits for it (the menu, GamePrewarmer, MatchMusic)
            if (musicSteps == null)
            {
                musicMaker = new MenuMusic();
                musicSteps = musicMaker.Build();
            }
            if (musicSteps.MoveNext()) { yield return null; continue; }
            music = musicMaker.Clip;
            musicSteps = null;
            musicMaker = null;
            yield break;
        }
    }

    private static MenuMusic musicMaker;
    private static IEnumerator musicSteps;

    private IEnumerator StartMusic()
    {
        yield return BuildMusic();
        musicSource.clip = music;
        musicSource.Play();
    }

    private void Update()
    {
        if (musicSource != null)
        {
            bool leaving = LoadingScreen.Visible;
            fade = Mathf.MoveTowards(fade, leaving ? 0f : 1f, Time.unscaledDeltaTime / (leaving ? FadeOut : FadeIn));
            bool outbreak = Launcher.Instance != null && Launcher.Instance.IsOutbreakMenu && !leaving;
            outbreakBlend = Mathf.MoveTowards(outbreakBlend, outbreak ? 1f : 0f, Time.unscaledDeltaTime * 1.5f);
            if (outbreak && outbreakAmbience == null)
            {
                outbreakAmbience = gameObject.AddComponent<AudioSource>();
                outbreakAmbience.loop = true;
                outbreakAmbience.playOnAwake = false;
                outbreakAmbience.spatialBlend = 0f;
                outbreakAmbience.ignoreListenerVolume = true;
                outbreakAmbience.clip = GameSfx.Ambience("hangar");
                outbreakAmbience.volume = 0f;
            }
            if (outbreakAmbience != null)
            {
                outbreakAmbience.volume = 0.13f * outbreakBlend * fade * GameSettings.MusicOutput;
                if (outbreakBlend > 0f && !outbreakAmbience.isPlaying) outbreakAmbience.Play();
                else if (outbreakBlend <= 0f && outbreakAmbience.isPlaying) outbreakAmbience.Stop();
            }
            musicSource.volume = MusicLevel * GameSettings.MusicOutput * fade * Mathf.Lerp(1f, 0.38f, outbreakBlend);
        }

        if (MenuNavigation.InMenu && Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + ScanInterval;
            HookButtons();
        }
    }

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    // Every button and toggle that can be pointed at gets a MenuSoundHook (once). Reads Unity's own list
    // of active selectables instead of searching the scene: no allocation, and it only holds what's
    // showing, which is all that can be hovered or pressed.
    private static Selectable[] selectables = new Selectable[64];

    private static void HookButtons()
    {
        if (Selectable.allSelectableCount > selectables.Length) selectables = new Selectable[Selectable.allSelectableCount * 2];
        int count = Selectable.AllSelectablesNoAlloc(selectables);
        for (int i = 0; i < count; i++)
        {
            Selectable selectable = selectables[i];
            if ((selectable is Button or Toggle) && selectable.GetComponent<MenuSoundHook>() == null)
                selectable.gameObject.AddComponent<MenuSoundHook>();
            selectables[i] = null;
        }
    }

    internal static void Hovered()
    {
        // Not right after a press: the press often moves the selection too
        if (instance == null || Time.unscaledTime - instance.lastClickAt < 0.12f) return;
        instance.uiSource.PlayOneShot(hover, UiLevel * 0.6f);
    }

    internal static void Pressed()
    {
        if (instance == null) return;
        instance.lastClickAt = Time.unscaledTime;
        instance.uiSource.PlayOneShot(click, UiLevel * 0.55f);
    }

    // A dialog sliding up, and away again (not right after a press, which is already heard)
    internal static void DialogOpened()
    {
        if (instance != null) instance.uiSource.PlayOneShot(dialogOpen, UiLevel * 0.45f);
    }

    internal static void DialogClosed()
    {
        if (instance == null || Time.unscaledTime - instance.lastClickAt < 0.15f) return;
        instance.uiSource.PlayOneShot(dialogClose, UiLevel * 0.4f);
    }

    // A range drill step done: a short rising pair, quieter than the completion chime
    internal static void DrillStep()
    {
        if (instance != null) instance.uiSource.PlayOneShot(drillStep, UiLevel * 0.5f);
    }

    internal static void DrillCompleted()
    {
        if (instance != null) instance.uiSource.PlayOneShot(drillComplete, UiLevel * 0.7f);
    }

    // The match result: outcome 1 won (or tied for the top), -1 lost, 0 neither (a draw, nobody scored)
    internal static void MatchFinished(int outcome)
    {
        if (instance == null) return;
        // The draw chime measured (A-weighted); the victory and defeat themes set by ear to sit near it (unmeasured)
        if (outcome > 0) instance.uiSource.PlayOneShot(matchWon, UiLevel * 0.22f);
        else if (outcome < 0) instance.uiSource.PlayOneShot(matchLost, UiLevel * 0.3f);
        else instance.uiSource.PlayOneShot(matchFinish, UiLevel * 0.65f);
    }

    // The menu scene's old buttons still play an imported blip (an AudioSource wired to their
    // onClick), on top of MenuSoundHook's press: muted, so each press is heard once
    private static void MuteLegacyBlips()
    {
        foreach (AudioSource source in FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (source.resource != null && source.resource.name == "Blip_Select27") source.mute = true;
        }
    }

    #region Clips

    internal static System.Collections.Generic.IEnumerable<AudioClip> UiClips()
    {
        BuildUiClips();
        foreach (AudioClip clip in new[] { hover, click, drillStep, drillComplete, matchFinish, matchWon, matchLost, dialogOpen, dialogClose }) yield return clip;
    }

    private static void BuildUiClips()
    {
        const int rate = 44100;
        // Keep the hover's short rising shape. Lower the press pitch and round its attack.
        hover = Make("Menu Hover", rate, 0.035f, t =>
        {
            float f = Mathf.Lerp(1700f, 2100f, t / 0.035f);
            return Mathf.Sin(2f * Mathf.PI * f * t) * Mathf.Exp(-t * 110f) * Mathf.Clamp01(t * 2000f);
        });
        click = Make("Menu Press", rate, 0.045f, t => Tap(t, 1150f, 1450f, 0.045f, 0.004f, 95f));
        // A dialog: a soft airy rise as it opens, the same falling as it closes
        dialogOpen = Make("Dialog Open", rate, 0.16f, t => Tap(t, 520f, 980f, 0.16f, 0.02f, 22f) * 0.8f);
        dialogClose = Make("Dialog Close", rate, 0.14f, t => Tap(t, 900f, 480f, 0.14f, 0.006f, 28f) * 0.7f);
        drillStep = Make("Range Drill Step", rate, 0.3f, t => Chime(t, 659.25f) + Chime(t - 0.07f, 987.77f));
        drillComplete = Make("Range Drill Complete", rate, 0.42f, t =>
            Chime(t, 523.25f) + Chime(t - 0.08f, 659.25f) + Chime(t - 0.16f, 783.99f));
        matchFinish = Make("Match Finish", rate, 0.5f, t =>
            Chime(t, 261.63f) + Chime(t - 0.10f, 392f) + Chime(t - 0.18f, 523.25f));
        // The result stings, short themes in the victory loop's key (VictoryMusic). Won: a brass fanfare,
        // three quick G pickups into a held C major chord on a drum hit, with a cymbal swell and the
        // Capshot bells on top. Lost: a falling A minor phrase on muted brass, settling on a low chord.
        matchWon = Make("Victory Theme", rate, 2.6f, t =>
        {
            float v = Brass(t, 0f, 0.09f, 392f) + Brass(t, 0.12f, 0.09f, 392f) + Brass(t, 0.24f, 0.09f, 392f)
                + Brass(t, 0.36f, 2.1f, 523.25f) + Brass(t, 0.36f, 2.1f, 659.25f) * 0.8f + Brass(t, 0.36f, 2.1f, 783.99f) * 0.7f
                + Brass(t, 0.36f, 2.1f, 261.63f) * 0.8f + Drum(t - 0.36f) + Cymbal(t - 0.36f, 3.5f) * 0.18f;
            for (int n = 0; n < CapshotBurst.MotifNotes.Length; n++)
                v += CapshotBurst.Bell(t - 0.5f - n * 0.07f, CapshotBurst.MotifNotes[n], n == 2 ? 3f : 9f) * 0.12f;
            return (float)System.Math.Tanh(v * 0.9f) * 0.75f;
        });
        matchLost = Make("Defeat Theme", rate, 2.4f, t =>
        {
            float v = Brass(t, 0f, 0.3f, 440f, 0.5f) + Brass(t, 0.32f, 0.3f, 392f, 0.5f) + Brass(t, 0.64f, 0.3f, 349.23f, 0.5f)
                + Brass(t, 0.96f, 1.2f, 329.63f, 0.5f) + Brass(t, 0.96f, 1.2f, 220f, 0.5f) * 0.9f + Brass(t, 0.96f, 1.2f, 261.63f, 0.5f) * 0.7f
                + Drum(t - 0.96f) * 0.7f;
            return (float)System.Math.Tanh(v * 0.9f) * 0.75f;
        });
    }

    // A synth brass note from 'at' held for 'hold' seconds: a saw-like stack whose brightness opens with the
    // attack (bright 1, muted lower), a little vibrato once held, and a soft release
    private static float Brass(float t, float at, float hold, float frequency, float bright = 1f)
    {
        float c = t - at;
        if (c < 0f || c > hold + 0.35f) return 0f;
        float env = Mathf.Clamp01(c / 0.025f) * (c > hold ? Mathf.Exp(-(c - hold) * 14f) : 1f) * (0.75f + 0.25f * Mathf.Exp(-c * 6f));
        float vibrato = 1f + 0.004f * Mathf.Sin(2f * Mathf.PI * 5.5f * c) * Mathf.Clamp01((c - 0.3f) * 3f);
        float open = bright * (0.55f + 0.45f * Mathf.Exp(-c * 4f));
        float wave = 0f;
        for (int h = 1; h <= 6; h++) wave += Mathf.Sin(2f * Mathf.PI * frequency * h * vibrato * c) / h * Mathf.Pow(open, h - 1);
        return wave * env * 0.16f;
    }

    // A low drum hit (a falling sine thump)
    private static float Drum(float t)
    {
        if (t < 0f) return 0f;
        return Mathf.Sin(2f * Mathf.PI * (70f * t + 18f * (1f - Mathf.Exp(-t * 25f)))) * Mathf.Exp(-t * 7f) * Mathf.Clamp01(t / 0.003f) * 0.55f;
    }

    // A cymbal: bright stateless noise fading out at 'decay'
    private static float Cymbal(float t, float decay)
    {
        if (t < 0f) return 0f;
        uint h = (uint)Mathf.RoundToInt(t * 44100f) * 2654435761u;
        h ^= h >> 15;
        h *= 2246822519u;
        h ^= h >> 13;
        float n = (h & 0xFFFF) / 32767.5f - 1f;
        return n * Mathf.Exp(-t * decay) * Mathf.Clamp01(t / 0.004f);
    }

    private static float Tap(float t, float start, float end, float length, float attack, float decay)
    {
        float phase = t * Mathf.Lerp(start, (start + end) * 0.5f, t / length);
        return Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-t * decay) * Mathf.Clamp01(t / attack);
    }

    private static float Chime(float t, float frequency)
    {
        if (t < 0f) return 0f;
        return 0.35f * Mathf.Sin(2f * Mathf.PI * frequency * t) * Mathf.Exp(-t * 20f) * Mathf.Clamp01(t / 0.012f);
    }

    // A held note that rings out, for the end of the result stings
    private static float Ring(float t, float frequency)
    {
        if (t < 0f) return 0f;
        return 0.3f * Mathf.Sin(2f * Mathf.PI * frequency * t) * Mathf.Exp(-t * 3f) * Mathf.Clamp01(t / 0.012f);
    }

    private static AudioClip Make(string name, int rate, float length, System.Func<float, float> wave)
    {
        AudioClip baked = ProceduralAssets.Audio(name);
        if (baked != null) return baked;
        int samples = Mathf.CeilToInt(rate * length);
        float[] data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate;
            // A short fade at the very end so it never clicks
            data[i] = wave(t) * Mathf.Clamp01((samples - i) / (rate * 0.004f));
        }
        AudioClip clip = AudioClip.Create(name, samples, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    #endregion
}
