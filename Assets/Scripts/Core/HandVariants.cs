using UnityEngine;

// Which variation of an action the floating hands play (HandMoves draws them). Picked from who does it and the
// tick it belongs to, never the same one twice running, and remembered, so a kill replay (which knows the same
// two things) shows what this client saw live. Looks only: every variation of an action takes the same time.
public static class HandVariants
{
    public enum Kind { Reload, Snatch, Shove, Miss, Grenade, Switch }

    public enum Reload { Standard, Flick, Spin, Slam, Toss }
    public enum Snatch { Flip, DoubleFlip, BrimFlick, FingerSpin, Inspect, Balance, Golden }
    public enum Shove { Palm, Fist, Edge }
    public enum Miss { Shut, Frustrated }
    public enum Grenade { Steady, Roll, Adjust }
    public enum Switch { Regrip, Flourish, Catch }
    public enum Idle { None, Drum, Adjust, Stretch, TapCore, InspectHand }
    // Saved as the favourite emote and sent to the others: append only
    public enum Gesture { ThumbsUp, DoubleThumbs, Peace, FingerGun, Wave, SlowClap, FistBump, Salute, AdjustCap, Point, RockPaperScissors }
    public const int Idles = 6, Gestures = 11;

    // Out of 100, in the enums' order. The golden snatch is never drawn: the cap decides (DroneHands.Grab).
    private static readonly int[] reloadTight = { 42, 22, 20, 8, 8 }, reloadOrbit = { 50, 20, 15, 10, 5 },
        reloadFan = { 44, 16, 8, 27, 5 }, reloadRail = { 58, 14, 20, 4, 4 };
    private static readonly int[] snatch = { 28, 18, 18, 17, 14, 5 }, shove = { 44, 30, 26 }, miss = { 60, 40 },
        grenade = { 34, 33, 33 }, change = { 40, 30, 30 };

    public static int[] Weights(Kind kind, GunSatelliteLayout.Form form)
    {
        switch (kind)
        {
            case Kind.Reload:
                return form == GunSatelliteLayout.Form.Fan ? reloadFan : form == GunSatelliteLayout.Form.Rail ? reloadRail
                    : form == GunSatelliteLayout.Form.Orbit ? reloadOrbit : reloadTight;
            case Kind.Snatch: return snatch;
            case Kind.Shove: return shove;
            case Kind.Miss: return miss;
            case Kind.Grenade: return grenade;
            default: return change;
        }
    }

    // A weighted pick that leaves out the last one (-1: none to leave out)
    public static int Pick(int[] weights, uint seed, int last)
    {
        int total = 0;
        for (int i = 0; i < weights.Length; i++) if (i != last) total += weights[i];
        int at = (int)(seed % (uint)total);
        for (int i = 0; i < weights.Length; i++)
        {
            if (i == last) continue;
            at -= weights[i];
            if (at < 0) return i;
        }
        return 0;
    }

    public static uint Seed(int actor, int kind, int tick)
    {
        unchecked
        {
            uint h = (uint)tick * 2654435761u ^ (uint)(actor + 7) * 2246822519u ^ (uint)(kind + 1) * 3266489917u;
            h = (h ^ (h >> 15)) * 2246822519u;
            h = (h ^ (h >> 13)) * 3266489917u;
            return h ^ (h >> 16);
        }
    }

    private struct Played { public int actor, kind, tick, variant; }

    // Long enough for the end-of-match highlights of a full room
    private static readonly Played[] log = new Played[2048];
    private static int written;
    // A replay works its ticks out from rounded progress
    private const int Slack = 4;

    public static void Clear() => written = 0;

    // The variation of this action. tick: the one it starts or ends on, as long as every caller uses the same.
    // live: played for the first time, so it is remembered; otherwise looked up.
    public static int For(Kind kind, GunSatelliteLayout.Form form, int actor, int tick, bool live)
    {
        int last = -1, oldest = Mathf.Max(0, written - log.Length);
        for (int i = written - 1; i >= oldest; i--)
        {
            Played played = log[i % log.Length];
            if (played.actor != actor || played.kind != (int)kind) continue;
            if (Mathf.Abs(played.tick - tick) <= Slack) return played.variant;
            if (last < 0) last = played.variant;
            if (live) break;
        }
        int variant = Pick(Weights(kind, form), Seed(actor, (int)kind, tick), live ? last : -1);
        if (live) log[written++ % log.Length] = new Played { actor = actor, kind = (int)kind, tick = tick, variant = variant };
        return variant;
    }

    private static readonly string[] gestureNames =
        { "THUMBS UP", "DOUBLE THUMBS", "PEACE", "FINGER GUN", "WAVE", "SLOW CLAP", "FIST BUMP", "SALUTE", "ADJUST CAP", "POINT", "ROCK PAPER SCISSORS" };

    public static string GestureName(int gesture) => gestureNames[ValidGesture(gesture)];

    // A saved or received gesture number, or the thumbs-up if there's no such gesture
    public static int ValidGesture(int gesture) => gesture >= 0 && gesture < Gestures ? gesture : 0;

    // What another drone answers a gesture with, and how long after it starts
    public static bool Answer(Gesture gesture, out Gesture answer, out float delay)
    {
        answer = gesture;
        delay = 0.75f;
        switch (gesture)
        {
            case Gesture.Wave:
            case Gesture.Peace:
            case Gesture.Salute:
            case Gesture.ThumbsUp:
                return true;
            // Together: both fists out, both hands shaken
            case Gesture.FistBump:
            case Gesture.RockPaperScissors:
                delay = 0.12f;
                return true;
            case Gesture.DoubleThumbs:
                answer = Gesture.ThumbsUp;
                return true;
            case Gesture.Point:
                answer = Gesture.Wave;
                return true;
            case Gesture.FingerGun:
                answer = Gesture.FingerGun;
                delay = 1f;
                return true;
            default:
                return false;
        }
    }

    // What a seed throws: 0 rock, 1 paper, 2 scissors
    public static int Throw(int seed) => (seed & 0x7fffffff) % 3;

    // The other player's throw in a round begun with this seed, the same on every screen
    public static int AnswerThrow(int seed) => (int)(Seed(seed, 17, 0) % 255);

    // 1: a's throw beats b's, -1: the other way round, 0: a draw
    public static int Beats(int a, int b)
    {
        int by = (Throw(a) - Throw(b) + 3) % 3;
        return by == 0 ? 0 : by == 1 ? 1 : -1;
    }

    // The gestures one after another in an order of this seed's own, each once before any comes again
    public static Gesture GestureAt(int seed, int index)
    {
        uint h = Seed(seed, 11, 0);
        return (Gesture)((h % Gestures + (uint)index * (1 + h / Gestures % (Gestures - 1))) % Gestures);
    }
}
