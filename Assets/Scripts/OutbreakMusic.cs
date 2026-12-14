using System.Collections;
using UnityEngine;

// Outbreak's wave score (see MatchMusic.PlayFacility), made in code like the other loops (TensionMusic),
// mono, every note written into the loop wrapping round its end so each loop is seamless:
//  - Isolation (between waves and in a lull): 76 BPM, D minor, 16 bars (about 50 s) of Dm, Bb, Gm, A,
//    two bars each, twice: a slow detuned pad, a low heartbeat thump, wind, and from bar 9 sparse bells.
//  - Breach (fighting a wave): 112 BPM, D minor, 16 bars (about 34 s) of Dm, Dm, Bb, C, Dm, Dm, Gm, A,
//    twice: a sixteenth-note bass ducking under the kick, snare, hats, a dark pad, a noise riser into
//    each half, and in the second half a staccato ostinato on top.
//  - Containment (bosses, the reactor, encounters, the final surge): 140 BPM, E phrygian, 16 bars
//    (about 27 s): four-on-the-floor kick, a driven eighth-note bass, claps, sixteenth hats, a tritone
//    alarm stab every two bars, tom fills, and in the second half a siren arpeggio.
// Each loop is brought to the final stretch's loudness (RMS, TensionMusic) so MatchMusic's levels set
// the mix. Build makes it a bar at a time and mixes it a slice at a time (a step per frame).
public class OutbreakMusic
{
    public enum Kind { Isolation, Breach, Containment }

    private const int Rate = 32000;
    // TensionMusic's RMS at its 0.85 peak (Tools/AudioLevels/music.py), the loudness each loop is set to
    private const float TargetRms = 0.19f;

    public static string ClipName(Kind kind) => kind switch
    {
        Kind.Isolation => "Facility - Isolation",
        Kind.Breach => "Facility - Breach",
        _ => "Facility - Containment"
    };

    public AudioClip Clip { get; private set; }

    private readonly Kind kind;
    private float beat, bar, duckDepth;
    private int length;
    private float[] ducked, dry;
    private uint noise = 24680u;

    public OutbreakMusic(Kind kind)
    {
        this.kind = kind;
    }

    public IEnumerator Build()
    {
        string name = ClipName(kind);
        Clip = ProceduralAssets.Audio(name);
        if (Clip != null) yield break;
        float bpm = kind == Kind.Isolation ? 76f : kind == Kind.Breach ? 112f : 140f;
        beat = 60f / bpm;
        bar = beat * 4f;
        duckDepth = kind == Kind.Isolation ? 0f : kind == Kind.Breach ? 0.45f : 0.55f;
        const int bars = 16;
        length = Mathf.RoundToInt(bars * bar * Rate);
        ducked = new float[length];
        dry = new float[length];

        IEnumerator writing = kind == Kind.Isolation ? Isolation(bars) : kind == Kind.Breach ? Breach(bars) : Containment(bars);
        while (writing.MoveNext()) yield return null;

        float[] data = new float[length];
        IEnumerator mixing = Mix(data);
        while (mixing.MoveNext()) yield return null;
        ducked = dry = null;
        Clip = AudioClip.Create(name, length, 1, Rate, false);
        Clip.SetData(data, 0);
    }

    #region Arrangements

    private static readonly int[][] MinorChords =
    {
        new[] { 62, 65, 69 }, // Dm
        new[] { 58, 62, 65 }, // Bb
        new[] { 55, 58, 62 }, // Gm
        new[] { 57, 61, 64 }, // A
        new[] { 60, 64, 67 }, // C
    };

    private IEnumerator Isolation(int bars)
    {
        int[] progression = { 0, 1, 2, 3 };
        int[] bells = { 74, 77, 79, 81, 84, 86 };
        for (int b = 0; b < bars; b++)
        {
            float start = b * bar;
            int[] chord = MinorChords[progression[(b / 2) % progression.Length]];
            if (b % 2 == 0)
            {
                foreach (int note in chord) Pad(ducked, start, bar * 2f, note - 12, 0.05f, 1.4f);
                Sub(start, bar * 2f, chord[0] - 24, 0.09f);
            }
            Thump(start, 0.55f);
            Thump(start + beat * 0.45f, 0.35f);
            Thump(start + beat * 2f, 0.4f);
            if (b % 4 == 0) Wind(start, bar * 4f, 0.035f);
            yield return null;
            if (b >= bars / 2)
            {
                for (int s = 0; s < 8; s++)
                {
                    if (Hash(b * 8 + s) % 5 != 0) continue;
                    Bell(start + s * beat * 0.5f, bells[Hash(b * 31 + s * 7) % bells.Length], 0.045f);
                }
            }
            else if (b % 4 == 2) Bell(start + beat, bells[b % bells.Length] - 12, 0.035f);
            yield return null;
        }
    }

    private IEnumerator Breach(int bars)
    {
        int[] progression = { 0, 0, 1, 4, 0, 0, 2, 3 };
        int[] ostinato = { 0, 2, 1, 2, 0, 2, 1, 2, 0, 2, 1, 2, 0, 1, 2, 1 };
        for (int b = 0; b < bars; b++)
        {
            float start = b * bar;
            int[] chord = MinorChords[progression[b % progression.Length]];
            int root = chord[0] - 24;
            foreach (int note in chord) Pad(ducked, start, bar, note - 12, 0.022f, 0.25f);
            for (int s = 0; s < 16; s++)
                Bass(start + s * beat * 0.25f, beat * 0.2f, s % 8 == 6 ? root + 12 : root, s % 4 == 0 ? 1f : 0.7f, 2.2f, 0.18f);
            yield return null;
            Kick(start, 0.5f);
            Kick(start + beat * 2f, 0.5f);
            Kick(start + beat * 2.5f, 0.38f);
            if (b % 4 == 3) Kick(start + beat * 3.5f, 0.32f);
            Snare(start + beat, 0.11f);
            Snare(start + beat * 3f, 0.11f);
            for (int s = 0; s < 16; s++) Hat(start + s * beat * 0.25f, s % 2 == 0 ? 0.8f : 0.4f);
            if (b % 8 == 7) Riser(start, bar, 0.06f);
            if (b >= bars / 2)
            {
                for (int s = 0; s < 16; s++)
                    Pluck(start + s * beat * 0.25f, chord[ostinato[s]] + (s >= 12 ? 12 : 0), 0.13f, 0.035f);
            }
            yield return null;
        }
    }

    private IEnumerator Containment(int bars)
    {
        // E, E, F, E, E, E, G, F: E phrygian (E F G A B C D)
        int[] roots = { 40, 40, 41, 40, 40, 40, 43, 41 };
        int[] siren = { 76, 77, 79, 83, 79, 77, 76, 71 };
        for (int b = 0; b < bars; b++)
        {
            float start = b * bar;
            int root = roots[b % roots.Length];
            for (int e = 0; e < 8; e++)
                Bass(start + e * beat * 0.5f, beat * 0.42f, e % 4 == 3 ? root + 12 : root, e % 2 == 0 ? 1f : 0.75f, 4f, 0.2f);
            Pad(ducked, start, bar, root + 12, 0.02f, 0.1f);
            Pad(ducked, start, bar, root + 19, 0.014f, 0.1f);
            yield return null;
            for (int q = 0; q < 4; q++) Kick(start + q * beat, 0.55f);
            Snare(start + beat, 0.12f);
            Snare(start + beat * 3f, 0.12f);
            for (int s = 0; s < 16; s++) Hat(start + s * beat * 0.25f, s % 4 == 2 ? 1f : 0.5f);
            if (b % 2 == 0) Alarm(start, 0.07f);
            if (b % 4 == 3)
            {
                Tom(start + beat * 3f, 150f, 0.22f);
                Tom(start + beat * 3.25f, 120f, 0.22f);
                Tom(start + beat * 3.5f, 95f, 0.24f);
                Tom(start + beat * 3.75f, 75f, 0.26f);
            }
            if (b >= bars / 2)
            {
                for (int s = 0; s < 16; s++)
                    Pluck(start + s * beat * 0.25f, siren[s % siren.Length] + (b % 4 >= 2 ? 0 : -12), 0.1f, 0.03f);
            }
            yield return null;
        }
    }

    #endregion

    #region Voices

    private static float Frequency(int note) => 440f * Mathf.Pow(2f, (note - 69) / 12f);

    private void Add(float[] buffer, int index, float value)
    {
        index %= length;
        if (index < 0) index += length;
        buffer[index] += value;
    }

    // A warm, slightly detuned chord tone with a slow swell in and out
    private void Pad(float[] buffer, float start, float hold, int note, float level, float attack)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(hold * Rate);
        float f = Frequency(note);
        float w1 = 2f * Mathf.PI * f * 0.997f, w2 = 2f * Mathf.PI * f * 1.003f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float env = Mathf.Clamp01(t / attack) * Mathf.Clamp01((hold - t) / Mathf.Min(attack, 0.3f));
            float wave = Mathf.Sin(w1 * t) + Mathf.Sin(w2 * t) + 0.35f * Mathf.Sin(2f * w1 * t) + 0.15f * Mathf.Sin(3f * w2 * t);
            Add(buffer, first + i, wave * env * level);
        }
    }

    // A pure low sine under a whole chord
    private void Sub(float start, float hold, int note, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(hold * Rate);
        float w = 2f * Mathf.PI * Frequency(note);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float env = Mathf.Clamp01(t / 0.5f) * Mathf.Clamp01((hold - t) / 0.5f);
            Add(ducked, first + i, Mathf.Sin(w * t) * env * level);
        }
    }

    // A soft, low heartbeat thump
    private void Thump(float start, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.35f * Rate);
        float phase = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            phase += 2f * Mathf.PI * (42f + 30f * Mathf.Exp(-t * 25f)) / Rate;
            Add(dry, first + i, Mathf.Sin(phase) * Mathf.Exp(-t * 9f) * Mathf.Clamp01(t * 800f) * level * 0.35f);
        }
    }

    // Low-passed noise that swells in and out, like air through the vents
    private void Wind(float start, float hold, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(hold * Rate);
        float low = 0f, lower = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float x = t / hold;
            float cutoff = 0.004f + 0.012f * Mathf.Sin(Mathf.PI * x);
            low += (Noise() - low) * cutoff;
            lower += (low - lower) * cutoff;
            Add(dry, first + i, lower * Mathf.Sin(Mathf.PI * x) * level * 12f);
        }
    }

    // A glassy FM bell that rings out
    private void Bell(float start, int note, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(2.4f * Rate);
        float w = 2f * Mathf.PI * Frequency(note);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float index = 1.6f * Mathf.Exp(-t * 3f);
            float wave = Mathf.Sin(w * t + index * Mathf.Sin(w * 3.5f * t));
            Add(dry, first + i, wave * Mathf.Exp(-t * 1.8f) * Mathf.Clamp01(t * 600f) * level);
        }
    }

    // A short bass note pushed into soft clipping (drive sets how hard)
    private void Bass(float start, float hold, int note, float accent, float drive, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt((hold + 0.02f) * Rate);
        float w = 2f * Mathf.PI * Frequency(note);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float wave = Mathf.Sin(w * t) + 0.5f * Mathf.Sin(2f * w * t) + 0.25f * Mathf.Sin(3f * w * t);
            float env = Mathf.Clamp01(t / 0.003f) * Mathf.Exp(-t * 7f) * Mathf.Clamp01((hold + 0.02f - t) / 0.02f);
            Add(ducked, first + i, (float)System.Math.Tanh(drive * wave) * env * level * accent);
        }
    }

    private void Kick(float start, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.28f * Rate);
        float phase = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            phase += 2f * Mathf.PI * (46f + 120f * Mathf.Exp(-t * 32f)) / Rate;
            Add(dry, first + i, Mathf.Sin(phase) * Mathf.Exp(-t * 12f) * Mathf.Clamp01(t * 3000f) * level);
        }
    }

    // A snare: a short tone body under a band of noise
    private void Snare(float start, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.22f * Rate);
        float previous = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float n = Noise();
            float band = n - previous * 0.6f;
            previous = n;
            float body = Mathf.Sin(2f * Mathf.PI * 185f * t) * Mathf.Exp(-t * 30f);
            Add(dry, first + i, (band * Mathf.Exp(-t * 18f) * 0.9f + body * 0.6f) * Mathf.Clamp01(t * 3000f) * level);
        }
    }

    private void Hat(float start, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.045f * Rate);
        float previous = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float n = Noise();
            float high = n - previous;
            previous = n;
            Add(dry, first + i, high * Mathf.Exp(-t * 75f) * 0.04f * level);
        }
    }

    private void Tom(float start, float pitch, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.3f * Rate);
        float phase = 0f;
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            phase += 2f * Mathf.PI * pitch * (1f + 0.4f * Mathf.Exp(-t * 20f)) / Rate;
            Add(dry, first + i, Mathf.Sin(phase) * Mathf.Exp(-t * 10f) * Mathf.Clamp01(t * 2000f) * level);
        }
    }

    // A staccato, slightly buzzy synth note
    private void Pluck(float start, int note, float hold, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(hold * Rate);
        float w = 2f * Mathf.PI * Frequency(note);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float wave = Mathf.Sin(w * t) + 0.45f * Mathf.Sin(2f * w * t) + 0.25f * Mathf.Sin(3f * w * t) + 0.12f * Mathf.Sin(4f * w * t);
            float env = Mathf.Clamp01(t / 0.004f) * Mathf.Exp(-t * 16f) * Mathf.Clamp01((hold - t) / 0.02f);
            Add(dry, first + i, wave * env * level);
        }
    }

    // Two square-ish tones a tritone apart, like a containment klaxon
    private void Alarm(float start, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(0.5f * Rate);
        float w1 = 2f * Mathf.PI * Frequency(64), w2 = 2f * Mathf.PI * Frequency(70);
        for (int i = 0; i < count; i++)
        {
            float t = (float)i / Rate;
            float a = Mathf.Sin(w1 * t) + Mathf.Sin(3f * w1 * t) / 3f + Mathf.Sin(5f * w1 * t) / 5f;
            float b = Mathf.Sin(w2 * t) + Mathf.Sin(3f * w2 * t) / 3f + Mathf.Sin(5f * w2 * t) / 5f;
            float env = Mathf.Clamp01(t / 0.01f) * Mathf.Exp(-t * 5f);
            Add(dry, first + i, (a + b) * env * level);
        }
    }

    // Noise that rises in level and brightness over a bar, into the next downbeat
    private void Riser(float start, float hold, float level)
    {
        int first = Mathf.RoundToInt(start * Rate);
        int count = Mathf.RoundToInt(hold * Rate);
        float low = 0f;
        for (int i = 0; i < count; i++)
        {
            float x = (float)i / count;
            low += (Noise() - low) * (0.02f + 0.5f * x * x);
            Add(dry, first + i, low * x * x * level);
        }
    }

    #endregion

    // Bass and pads ducked under each kick (one a beat), then set to the target loudness, a slice a step
    private const int MixSlice = 65536;

    private IEnumerator Mix(float[] data)
    {
        int beatSamples = Mathf.RoundToInt(beat * Rate);
        double energy = 0;
        float peak = 0.0001f;
        for (int start = 0; start < length; start += MixSlice)
        {
            int end = Mathf.Min(length, start + MixSlice);
            for (int i = start; i < end; i++)
            {
                float since = (float)(i % beatSamples) / Rate;
                float duck = 1f - duckDepth * Mathf.Exp(-since / 0.08f);
                float s = ducked[i] * duck + dry[i];
                data[i] = s;
                energy += s * s;
                peak = Mathf.Max(peak, Mathf.Abs(s));
            }
            yield return null;
        }
        float rms = Mathf.Max(0.0001f, (float)System.Math.Sqrt(energy / length));
        // Sparse loops (the Isolation) stay a little under the target rather than being squashed
        float gain = Mathf.Min(TargetRms / rms, 1.3f / peak);
        // Soft-limit the few peaks the loudness target pushes past full scale
        for (int start = 0; start < length; start += MixSlice)
        {
            int end = Mathf.Min(length, start + MixSlice);
            for (int i = start; i < end; i++) data[i] = 0.95f * (float)System.Math.Tanh(data[i] * gain / 0.95f);
            yield return null;
        }
    }

    private static int Hash(int x)
    {
        unchecked
        {
            uint h = (uint)x * 2654435761u;
            h ^= h >> 15;
            return (int)(h & 0x7FFFFFFF);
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
