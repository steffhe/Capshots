using System.Collections;
using UnityEngine;

// The final stretch's music (see MatchMusic), made in code like the menu's (MenuMusic): a driving loop in
// A minor at 128 BPM for the last minute of a timed match or once a side is a score from winning.
// 8 bars (15 seconds) of Am, Am, F, G, Am, Am, F, E: a pulsing eighth-note bass ducking under a kick on
// every beat, sixteenth hats, a low drone, and in the second half a plucked sixteenth arpeggio on top.
// The peak layer (new TensionMusic(true)) is a second loop of the same length, played in step on top
// as the end gets closer (MatchMusic.PlayTension's intensity): a snare on the backbeat with a roll into
// the top, off-beat open hats and a saw lead over the chords. Every note is written into the loop
// wrapping round its end, so the loop is seamless. Mono, quiet under the game's sounds. Build makes it a bar at a time and mixes it a slice at a time (a step per
// frame, so the browser never stalls on it), then Clip holds it.
public class TensionMusic
{
    private const int Rate = 32000;
    private const float Bpm = 128f;
    private const int Bars = 8;
    private const float Beat = 60f / Bpm, Bar = Beat * 4f;

    // Each bar's bass root and arpeggio notes (MIDI)
    private static readonly int[] Roots = { 45, 45, 41, 43, 45, 45, 41, 40 };
    private static readonly int[][] Chords =
    {
        new[] { 69, 72, 76 }, new[] { 69, 72, 76 }, new[] { 65, 69, 72 }, new[] { 67, 71, 74 },
        new[] { 69, 72, 76 }, new[] { 69, 72, 76 }, new[] { 65, 69, 72 }, new[] { 64, 68, 71 },
    };
    private static readonly int[] ArpOrder = { 0, 1, 2, 1, 0, 2, 1, 2 };

    // Two melody notes a bar for the peak layer's lead (MIDI)
    private static readonly int[] Lead = { 76, 79, 81, 79, 77, 76, 74, 71, 76, 79, 81, 84, 81, 77, 76, 80 };

    public AudioClip Clip { get; private set; }

    private readonly bool peakLayer;

    public TensionMusic(bool peak = false)
    {
        peakLayer = peak;
    }

    private int length;
    private float[] ducked, dry;
    private uint noise = 13579u;

    public IEnumerator Build()
    {
        string name = peakLayer ? "Tension Music Peak" : "Tension Music";
        Clip = ProceduralAssets.Audio(name);
        if (Clip != null) yield break;
        length = Mathf.RoundToInt(Bars * Bar * Rate);
        ducked = new float[length];
        dry = new float[length];

        for (int bar = 0; bar < Bars; bar++)
        {
            float barStart = bar * Bar;
            if (peakLayer)
            {
                // The lead a slice of samples a step, so no frame does more than a little of it
                for (int half = 0; half < 2; half++)
                {
                    float hold = Bar * 0.5f - 0.03f;
                    int count = Mathf.RoundToInt((hold + 0.06f) * Rate);
                    for (int from = 0; from < count; from += LeadSlice)
                    {
                        Saw(barStart + half * Bar * 0.5f, hold, Lead[bar * 2 + half], from, Mathf.Min(count, from + LeadSlice));
                        yield return null;
                    }
                }
                Snare(barStart + Beat, 1f);
                Snare(barStart + Beat * 3f, 1f);
                // The last bar rolls into the top of the loop: sixteenths over its second half, getting louder
                if (bar == Bars - 1)
                    for (int s = 8; s < 16; s++) Snare(barStart + s * Beat * 0.25f, 0.35f + 0.6f * (s - 8) / 7f);
                for (int beat = 0; beat < 4; beat++) OpenHat(barStart + (beat + 0.5f) * Beat);
                yield return null;
                continue;
            }
            int root = Roots[bar];
            Drone(barStart, Bar, root - 12);
            for (int i = 0; i < 8; i++) Bass(barStart + i * Beat * 0.5f, Beat * 0.42f, root, i % 2 == 0 ? 1f : 0.7f);
            yield return null;
            for (int beat = 0; beat < 4; beat++) Kick(barStart + beat * Beat);
            for (int s = 0; s < 16; s++) Hat(barStart + s * Beat * 0.25f, s % 4 == 2 ? 1f : 0.45f);
            if (bar >= Bars / 2)
            {
                for (int s = 0; s < 16; s++)
                    Pluck(barStart + s * Beat * 0.25f, Chords[bar][ArpOrder[s % ArpOrder.Length]] + (s % 8 >= 6 ? 12 : 0));
            }
            yield return null;
        }

        float[] data = new float[length];
        IEnumerator mixing = Mix(data);
        while (mixing.MoveNext()) yield return null;
        Clip = AudioClip.Create(name, length, 1, Rate, false);
        Clip.SetData(data, 0);
    }

    private static float Frequency(int note) => 440f * Mathf.Pow(2f, (note - 69) / 12f);

    private void Add(float[] buffer, int index, float value)
    {
        index %= length;
        if (index < 0) index += length;
        buffer[index] += value;
    }

    // A low sine drone under the bar, swelling in and out so bar changes don't click
    private void Drone(float start, float hold, int note)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(hold * Rate);
        float f = Frequency(note);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float env = Mathf.Clamp01(t / 0.05f) * Mathf.Clamp01((hold - t) / 0.05f);
            Add(ducked, first + i, Mathf.Sin(2f * Mathf.PI * f * t) * env * 0.12f);
        }
    }

    // A short, buzzy bass note: a sine and its octave pushed into soft clipping
    private void Bass(float start, float hold, int note, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt((hold + 0.03f) * Rate);
        float f = Frequency(note);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float wave = Mathf.Sin(2f * Mathf.PI * f * t) + 0.5f * Mathf.Sin(4f * Mathf.PI * f * t);
            float env = Mathf.Clamp01(t / 0.004f) * Mathf.Exp(-t * 6f) * Mathf.Clamp01((hold + 0.03f - t) / 0.03f);
            Add(ducked, first + i, (float)System.Math.Tanh(2.2f * wave) * env * 0.22f * level);
        }
    }

    private void Kick(float start)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.25f * Rate);
        float phase = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            phase += 2f * Mathf.PI * (48f + 110f * Mathf.Exp(-t * 35f)) / Rate;
            Add(dry, first + i, Mathf.Sin(phase) * Mathf.Exp(-t * 14f) * Mathf.Clamp01(t * 3000f) * 0.5f);
        }
    }

    // A closed hat: high-passed noise, very short
    private void Hat(float start, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.05f * Rate);
        float previous = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float n = Noise();
            float high = n - previous;
            previous = n;
            Add(dry, first + i, high * Mathf.Exp(-t * 70f) * 0.05f * level);
        }
    }

    private void Pluck(float start, int note)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.22f * Rate);
        float f = Frequency(note);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float wave = Mathf.Sin(2f * Mathf.PI * f * t) + 0.3f * Mathf.Sin(6f * Mathf.PI * f * t);
            Add(dry, first + i, wave * Mathf.Exp(-t * 18f) * Mathf.Clamp01(t * 2000f) * 0.05f);
        }
    }

    // A detuned saw lead (two voices a few cents apart), ducked with the bass so it pumps with the kick
    // (samples from..to of the note)
    private const int LeadSlice = 6000;

    private void Saw(float start, float hold, int note, int from, int to)
    {
        int first = Mathf.RoundToInt(start * Rate);
        float f = Frequency(note);
        for (int i = from; i < to; i++)
        {
            float t = (float)i / Rate;
            float wave = 0f;
            for (int h = 1; h <= 7; h++)
                wave += (Mathf.Sin(2f * Mathf.PI * f * h * t) + Mathf.Sin(2f * Mathf.PI * f * 1.004f * h * t)) / h;
            float env = Mathf.Clamp01(t / 0.02f) * Mathf.Clamp01((hold + 0.06f - t) / 0.06f) * (0.8f + 0.2f * Mathf.Exp(-t * 8f));
            Add(ducked, first + i, wave * env * 0.045f);
        }
    }

    // A snare: a short tone body under a burst of noise
    private void Snare(float start, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.18f * Rate);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float body = Mathf.Sin(2f * Mathf.PI * (190f + 60f * Mathf.Exp(-t * 40f)) * t) * Mathf.Exp(-t * 30f) * 0.25f;
            float rattle = Noise() * Mathf.Exp(-t * 22f) * 0.22f;
            Add(dry, first + i, (body + rattle) * Mathf.Clamp01(t * 3000f) * level);
        }
    }

    // An open hat: high-passed noise with a longer tail than the closed one
    private void OpenHat(float start)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.16f * Rate);
        float previous = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float n = Noise();
            float high = n - previous;
            previous = n;
            Add(dry, first + i, high * Mathf.Exp(-t * 18f) * 0.05f);
        }
    }

    // The bass and drone ducked under each kick (one on every beat), then brought to a safe level,
    // MixSlice samples a step
    private const int MixSlice = 65536;

    private IEnumerator Mix(float[] data)
    {
        float peak = 0.0001f;
        int beatSamples = Mathf.RoundToInt(Beat * Rate);
        for (int start = 0; start < length; start += MixSlice)
        {
            int end = Mathf.Min(length, start + MixSlice);
            for (int i = start; i < end; i++)
            {
                float since = (float)(i % beatSamples) / Rate;
                float duck = 1f - 0.4f * Mathf.Exp(-since / 0.07f);
                data[i] = ducked[i] * duck + dry[i];
                peak = Mathf.Max(peak, Mathf.Abs(data[i]));
            }
            yield return null;
        }
        float gain = 0.85f / peak;
        for (int start = 0; start < length; start += MixSlice)
        {
            int end = Mathf.Min(length, start + MixSlice);
            for (int i = start; i < end; i++) data[i] *= gain;
            yield return null;
        }
    }

    private float Noise()
    {
        noise ^= noise << 13;
        noise ^= noise >> 17;
        noise ^= noise << 5;
        return (noise & 0xFFFFFF) / (float)0x7FFFFF - 1f;
    }
}
