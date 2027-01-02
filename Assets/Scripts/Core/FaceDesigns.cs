using System.Collections.Generic;
using UnityEngine;

// How a drone is feeling, which changes its face for a moment (or, for Tired, while it lasts):
// Hurt when hit, Surprised when hit out of the blue at full health, Happy after a kill, Tired while
// badly hurt, Win for the match's winners once it ends, CapLost when someone grabs the drone's
// dropped cap. Only a look, never saved or sent; new moods go at the end all the same.
public enum FaceMood { Normal, Hurt, Happy, Tired, Surprised, Win, CapLost, Focused }

// How a face shape moves on its own, all the time, whatever the drone is doing (see IdleMotion):
// Spin turns it round its pivot, Sweep slides it to and fro across the screen, Bounce jumps it up
// and down like an audio meter, Pulse twinkles it (swelling, flashing and turning a little), Beat
// thumps it like a heartbeat, Jitter knocks it sideways in short glitchy bursts, Flicker hides it
// for a moment now and then. Only a look; DroneBody plays it.
public enum FaceIdle { None, Spin, Sweep, Bounce, Pulse, Beat, Jitter, Flicker }

// What a face shape is drawn in: the eyes' glow, the face screen's own dark (to cut into a glowing
// shape), or the pink of a blush
public enum FaceInk { Glow, Dark, Blush }

// One flat shape of a face, drawn on the face screen (see DroneBody and SurfacePrint). All in head
// radii, across the screen as seen from inside the head: x towards the drone's left, y up.
public struct FaceShape
{
    // Its outline, anticlockwise, where it sits on the screen
    public List<Vector2> outline;
    // The middle of the group it belongs to (an eye, a brow, a mouth): it blinks towards it, and
    // moves with it when the eyes look round
    public Vector2 anchor;
    // How many shapes it's drawn over (each a hair further out from the screen)
    public int layer;
    public FaceInk ink;
    // Whether it squashes shut when the drone blinks
    public bool blinks;
    // How far it moves when the eyes look round, of the full look (inner parts of an eye move more
    // than its rim, so it looks round inside it; brows and mouths move less, cheeks not at all)
    public float look;
    // Its idle motion, how strong (or for Spin, turns a second, the sign the way round) and where
    // in it this shape is, and the point it turns and scales round, in head radii from its anchor
    public FaceIdle idle;
    public float idleAmount, idlePhase;
    public Vector2 pivot;
}

// The drone faces (see Faces) as flat shapes on the face screen, for each mood. Each face keeps
// its own look in every mood: the cyclops keeps its single lens, the visor its one bar, the dot eyes
// stay small, the angry face keeps its brows, and the faces with cheeks keep them. The later faces
// (shades to monocle) are drawn whole by their own methods.
public static class FaceDesigns
{
    // The face screen's middle and half its size (DroneShape.OnScreen): across as an angle round the head, and up
    public static readonly Vector2 ScreenCentre = DroneShape.ScreenCentre, ScreenRadii = DroneShape.ScreenSize;
    // The faces are drawn round this point; on the screen they're centred and this much bigger
    private static readonly Vector2 DrawnCentre = new Vector2(0f, -0.14f);
    private const float FeatureScale = 1.07f;
    // How far the first layer of shapes is off the screen, and each next layer off the last
    public const float Lift = 0.008f, LayerStep = 0.006f;
    // How far the eyes move at most when looking round: across and up
    public static readonly Vector2 LookReach = new Vector2(0.07f, 0.045f);

    // Where an eye sits for most faces
    private const float EyeX = 0.24f;

    private class Builder
    {
        public readonly List<FaceShape> shapes = new List<FaceShape>();
        public Vector2 anchor;
        public bool blinks;
        public float look;

        public void Group(float x, float y, bool blinks, float look = 1f)
        {
            anchor = new Vector2(x, y);
            this.blinks = blinks;
            this.look = look;
        }

        // A shape at x, y from the group's middle, turned by roll degrees
        public void Add(List<Vector2> outline, float x, float y, FaceInk ink, int layer, float roll = 0f, float look = -1f)
        {
            List<Vector2> points = SurfacePrint.Turned(outline, anchor.x + x, anchor.y + y, roll);
            for (int i = 0; i < points.Count; i++) points[i] = ScreenCentre + (points[i] - DrawnCentre) * FeatureScale;
            shapes.Add(new FaceShape
            {
                outline = points,
                anchor = ScreenCentre + (anchor - DrawnCentre) * FeatureScale,
                layer = layer,
                ink = ink,
                blinks = blinks,
                look = look >= 0f ? look : this.look,
                pivot = new Vector2(x, y) * FeatureScale,
            });
        }

        // Gives the shapes added since start an idle motion; aroundAnchor turns and scales them
        // round their group's middle rather than each round its own
        public void Animate(int start, FaceIdle idle, float amount = 1f, float phase = 0f, bool aroundAnchor = false)
        {
            for (int i = start; i < shapes.Count; i++)
            {
                FaceShape shape = shapes[i];
                shape.idle = idle;
                shape.idleAmount = amount;
                shape.idlePhase = phase;
                if (aroundAnchor) shape.pivot = Vector2.zero;
                shapes[i] = shape;
            }
        }

        public void Oval(float x, float y, float w, float h, int layer = 0, float roll = 0f, float look = -1f) => Add(SurfacePrint.Ellipse(w, h), x, y, FaceInk.Glow, layer, roll, look);
        public void DarkOval(float x, float y, float w, float h, int layer = 1, float look = -1f) => Add(SurfacePrint.Ellipse(w, h), x, y, FaceInk.Dark, layer, 0f, look);
        // A bar with round ends, w thick and length long, lying up and down before it's turned
        public void Bar(float x, float y, float w, float length, float roll = 0f, int layer = 0, float look = -1f) => Add(SurfacePrint.Bar(w, length), x, y, FaceInk.Glow, layer, roll, look);
        public void Box(float x, float y, float w, float h, float roll = 0f, int layer = 0) => Add(SurfacePrint.Box(w, h), x, y, FaceInk.Glow, layer, roll);
        public void DarkBox(float x, float y, float w, float h, float roll = 0f, int layer = 1) => Add(SurfacePrint.Box(w, h), x, y, FaceInk.Dark, layer, roll);

        // A round-ended bar from one point to another
        public void Line(Vector2 from, Vector2 to, float w, int layer = 0, FaceInk ink = FaceInk.Glow)
        {
            Vector2 middle = (from + to) * 0.5f, way = to - from;
            float roll = Mathf.Atan2(way.y, way.x) * Mathf.Rad2Deg - 90f;
            Add(SurfacePrint.Bar(w, way.magnitude + w), middle.x, middle.y, ink, layer, roll);
        }

        // A curved line with round ends, width across and w thick, its middle rise higher than its ends
        // (or lower, below 0)
        public void Arc(float x, float y, float width, float rise, float w, float roll = 0f, int layer = 0)
        {
            var line = new List<Vector2>();
            for (int k = -8; k <= 8; k++) line.Add(new Vector2(width * k / 16f, rise * (1f - k * k / 64f)));
            Add(SurfacePrint.Ribbon(line, w), x, y, FaceInk.Glow, layer, roll);
        }

        // The lower half of an oval, its flat side at y: w across, h deep
        public void Bowl(float x, float y, float w, float h, float roll = 0f, int layer = 0)
        {
            var outline = new List<Vector2>();
            for (int k = 0; k <= 20; k++)
            {
                float a = Mathf.PI * (1f + k / 20f);
                outline.Add(new Vector2(Mathf.Cos(a) * w * 0.5f, Mathf.Sin(a) * h));
            }
            Add(outline, x, y, FaceInk.Glow, layer, roll);
        }

        // A smiling closed eye, arched up, and a sleeping one, hanging down
        public void Smiling(float size = 1f) => Arc(0f, -0.04f * size, 0.22f * size, 0.1f * size, 0.07f * size);
        public void Shut(float size = 1f) => Arc(0f, 0.02f * size, 0.22f * size, -0.065f * size, 0.055f * size);

        // A tightly shut, wincing eye: a V on its side pointing in to the middle of the face
        public void Squeeze(float inner, float size = 1f)
        {
            Vector2 tip = new Vector2(inner * 0.07f * size, 0f);
            Line(tip, new Vector2(-inner * 0.07f * size, 0.075f * size), 0.06f * size);
            Line(tip, new Vector2(-inner * 0.07f * size, -0.075f * size), 0.06f * size);
        }

        // A half-shut eye: the lower half of an oval hanging from a heavy lid
        public void HalfLid(float w = 0.23f)
        {
            Bowl(0f, 0.02f, w, 0.5f * w);
            Bar(0f, 0.03f, 0.19f * w, w + 0.05f, 90f);
        }

        // A heart: two round lobes over a point
        public void Heart(float size = 1f, float y = 0f)
        {
            Oval(-0.055f * size, y + 0.04f * size, 0.14f * size, 0.14f * size);
            Oval(0.055f * size, y + 0.04f * size, 0.14f * size, 0.14f * size);
            Box(0f, y - 0.035f * size, 0.135f * size, 0.135f * size, 45f);
        }

        // A broken heart: a heart with a dark crack zigzagging down it
        public void BrokenHeart()
        {
            Heart();
            Line(new Vector2(0.005f, 0.11f), new Vector2(-0.025f, 0.04f), 0.025f, 1, FaceInk.Dark);
            Line(new Vector2(-0.025f, 0.04f), new Vector2(0.025f, -0.01f), 0.025f, 1, FaceInk.Dark);
            Line(new Vector2(0.025f, -0.01f), new Vector2(-0.005f, -0.08f), 0.025f, 1, FaceInk.Dark);
        }

        // A five-pointed star, turned by roll degrees
        public void StarEye(float size = 1f, float y = 0f, float roll = 0f) =>
            Add(SurfacePrint.Star(5, 0.175f * size, 0.088f * size), 0f, y, FaceInk.Glow, 0, roll);

        // A four-pointed twinkle: two thin crossed ovals, the across one a little shorter
        public void Twinkle(float x, float y, float size, int layer, float look = -1f)
        {
            Oval(x, y, 0.22f * size, size, layer, 0f, look);
            Oval(x, y, 0.8f * size, 0.22f * size, layer, 0f, look);
        }

        // A spiral from the middle out, a little over two turns; spin -1 or 1 turns it the other way
        public void Spiral(float size, float spin, float w = 0.03f)
        {
            const int steps = 16;
            const float turns = 2.2f;
            Vector2 last = Vector2.zero;
            for (int k = 1; k <= steps; k++)
            {
                float t = k / (float)steps;
                float a = spin * t * turns * 2f * Mathf.PI;
                Vector2 p = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (t * size);
                Line(last, p, w);
                last = p;
            }
        }

        // Mouths, below the eyes, which don't blink and move only a little as the eyes look round
        public void MouthGroup(float y = -0.33f) => Group(0f, y, false, 0.5f);
        public void Smile(float size = 1f) => Arc(0f, 0.02f, 0.19f * size, -0.065f * size, 0.045f);
        public void Frown(float size = 1f) => Arc(0f, -0.03f, 0.18f * size, 0.06f * size, 0.045f);
        // A wide open laugh
        public void Grin(float size = 1f) => Bowl(0f, 0.05f * size, 0.3f * size, 0.16f * size);
        // A round open mouth, "oh"
        public void Oh(float size = 1f)
        {
            Oval(0f, 0f, 0.12f * size, 0.15f * size);
            DarkOval(0f, 0f, 0.055f * size, 0.08f * size);
        }
        // A wavy, queasy mouth
        public void Wobble(float size = 1f)
        {
            var line = new List<Vector2>();
            for (int k = 0; k <= 20; k++) line.Add(new Vector2((k / 20f - 0.5f) * 0.24f * size, Mathf.Sin(k / 20f * 3f * Mathf.PI) * 0.024f * size));
            Add(SurfacePrint.Ribbon(line, 0.038f), 0f, 0f, FaceInk.Glow, 0);
        }
        // A crooked smile, pulled up at one end
        public void Smirk(float size = 1f)
        {
            var line = new List<Vector2>();
            for (int k = 0; k <= 12; k++) line.Add(new Vector2((k / 12f - 0.45f) * 0.2f * size, (k * k / 144f * 0.085f - 0.03f) * size));
            Add(SurfacePrint.Ribbon(line, 0.045f), 0f, 0f, FaceInk.Glow, 0);
        }
    }

    // The shapes of a face in a mood. A dead drone shows X-es whatever its face and mood.
    public static List<FaceShape> Design(int face, FaceMood mood, bool dead)
    {
        if (!Faces.IsValid(face)) face = Faces.Classic;
        var b = new Builder();
        if (dead)
        {
            for (int i = 0; i < 2; i++)
            {
                float side = i == 0 ? -1f : 1f;
                b.Group(side * EyeX, -0.06f, false);
                b.Bar(0f, 0f, 0.075f, 0.34f, 45f);
                b.Bar(0f, 0f, 0.075f, 0.34f, -45f);
            }
            return b.shapes;
        }

        bool focused = mood == FaceMood.Focused;
        bool referenceFace = face == Faces.Mustache || face == Faces.Cat || face == Faces.Skull || face == Faces.Equalizer;
        if (focused && !referenceFace) mood = FaceMood.Normal;
        if (face == Faces.Overclocked) Overclocked(b, focused ? FaceMood.Focused : mood);
        else if (face == Faces.Visor) Visor(b, mood);
        else if (face == Faces.Cyclops) Cyclops(b, mood);
        else if (face == Faces.Equalizer) Equalizer(b, mood);
        else if (referenceFace) IllustratedFace(b, face, mood);
        else if (IsDrawnWhole(face))
        {
            if (face == Faces.Shades) Shades(b, mood);
            else if (face == Faces.Scanner) Scanner(b, mood);
            else if (face == Faces.Dizzy) Dizzy(b, mood);
            else if (face == Faces.Smirk) Smirk(b, mood);
            else if (face == Faces.Pixel) Pixel(b, mood);
            else if (face == Faces.Glitch) Glitch(b, mood);
            else if (face == Faces.Infected) Infected(b, mood);
            else if (face == Faces.Striker) Striker(b, mood);
            else Monocle(b, mood);
        }
        else
        {
            for (int i = 0; i < 2; i++) TwoEyed(b, face, mood, i == 0 ? -1f : 1f);
            Mouth(b, face, focused && face == Faces.Sleepy ? FaceMood.Focused : mood);
        }

        // A twinkle in each upper corner for a win, and a tear for a lost cap (the angry face fumes
        // instead, the machine-like faces don't cry, and a mustache or whiskers leave no room)
        bool machine = face == Faces.Visor || face == Faces.Equalizer || face == Faces.Overclocked || face == Faces.Scanner;
        bool whiskers = face == Faces.Mustache || face == Faces.Cat;
        if (mood == FaceMood.Win && face != Faces.Visor && face != Faces.Cyclops && face != Faces.Sparkle && !referenceFace)
        {
            for (int i = 0; i < 2; i++)
            {
                b.Group(i == 0 ? -0.54f : 0.54f, 0.07f, false, 0f);
                b.Twinkle(0f, 0f, 0.15f, 0);
            }
        }
        if (mood == FaceMood.CapLost && !machine && !whiskers && face != Faces.Angry)
        {
            b.Group(0f, -0.26f, false, 0.2f);
            b.Add(new List<Vector2> { new Vector2(-0.025f, 0.012f), new Vector2(0.025f, 0.012f), new Vector2(0f, 0.075f) }, face == Faces.Cyclops ? -0.2f : -0.31f, 0f, FaceInk.Glow, 0);
            b.Oval(face == Faces.Cyclops ? -0.2f : -0.31f, 0f, 0.06f, 0.06f);
        }

        // Keep each cosmetic's own eyes; compress the eye shapes during high thrust.
        if (referenceFace && mood == FaceMood.Win)
        {
            b.Group(-0.49f, 0.12f, false, 0f);
            b.Twinkle(0f, 0f, 0.14f, 0);
        }

        if (focused && !referenceFace)
        {
            for (int i = 0; i < b.shapes.Count; i++)
            {
                FaceShape shape = b.shapes[i];
                if (!shape.blinks) continue;
                var outline = new List<Vector2>(shape.outline.Count);
                foreach (Vector2 point in shape.outline)
                    outline.Add(new Vector2(point.x, shape.anchor.y + (point.y - shape.anchor.y) * 0.8f));
                shape.outline = outline;
                shape.pivot.y *= 0.8f;
                b.shapes[i] = shape;
            }
            // Determined: a slanting lid over the plain round eyes
            if (face == Faces.Classic || face == Faces.Blushing || face == Faces.Dots || face == Faces.Glitch)
            {
                float top = face == Faces.Dots ? 0.135f : 0.13f;
                for (int side = -1; side <= 1; side += 2)
                {
                    b.Group(side * (face == Faces.Dots ? 0.2f : EyeX), -0.07f, true);
                    b.DarkBox(0f, top, 0.34f, 0.12f, side * 16f, 4);
                }
            }
            // Small speed chevrons at the visor corners; distinct even on non-blinking cosmetics.
            for (int side = -1; side <= 1; side += 2)
            {
                b.Group(side * 0.55f, 0.10f, false, 0f);
                b.Bar(0f, 0f, 0.03f, 0.12f, side * 35f);
            }
        }

        // Pink cheeks under the eyes, in every mood
        if (Faces.HasCheeks(face))
        {
            for (int i = 0; i < 2; i++)
            {
                b.Group(i == 0 ? -0.44f : 0.44f, -0.3f, false, 0f);
                b.Add(SurfacePrint.Ellipse(0.14f, 0.07f), 0f, 0f, FaceInk.Blush, 0);
            }
        }
        return b.shapes;
    }

    // Where an idle motion has a shape at a time (seconds): slid by offset (head radii across the
    // screen), turned by roll degrees and scaled across and up by scale, round its pivot. Cheap and
    // stateless, so every drone can play it every frame; the random ones are hashed from the time.
    public static void IdleMotion(FaceIdle idle, float amount, float phase, float time, out Vector2 offset, out float roll, out Vector2 scale)
    {
        offset = Vector2.zero;
        roll = 0f;
        scale = Vector2.one;
        switch (idle)
        {
            case FaceIdle.Spin:
                roll = Mathf.Repeat(time * amount + phase, 1f) * 360f;
                break;
            case FaceIdle.Sweep:
                offset.x = Mathf.Sin(time * 2.4f + phase) * amount;
                break;
            case FaceIdle.Bounce:
            {
                // Each bar eases between random levels several times a second, and they all jump
                // together on a steady beat
                float step = time * 9f + phase * 3.7f;
                int k = Mathf.FloorToInt(step);
                float f = step - k;
                f = f * f * (3f - 2f * f);
                float level = Mathf.Lerp(Hash(k, phase), Hash(k + 1, phase), f);
                float beat = 1f - Mathf.Repeat(time * 2.2f, 1f);
                scale.y = Mathf.Lerp(1f, 0.35f + 0.6f * level + 0.45f * beat * beat, amount);
                break;
            }
            case FaceIdle.Pulse:
            {
                float wave = 0.5f + 0.5f * Mathf.Sin(time * 3.1f + phase);
                float flash = wave * wave * wave * wave * wave * wave;
                float s = 1f + amount * (0.6f * flash - 0.25f * (1f - wave));
                scale = new Vector2(s, s);
                roll = amount * 30f * flash;
                break;
            }
            case FaceIdle.Beat:
            {
                // A double thump about once a second
                float t = Mathf.Repeat(time * 0.9f + phase, 1f);
                float a = (t - 0.05f) / 0.06f, c = (t - 0.25f) / 0.06f;
                float thump = Mathf.Exp(-a * a) + 0.7f * Mathf.Exp(-c * c);
                float s = 1f + amount * 0.16f * thump;
                scale = new Vector2(s, s);
                break;
            }
            case FaceIdle.Jitter:
            case FaceIdle.Flicker:
            {
                // Short bursts, shared by the whole face, a second or two apart; in one the shape
                // jumps about (or blinks out) many times a second
                float window = time * 1.3f;
                int burst = Mathf.FloorToInt(window);
                if (Hash(burst, 0.5f) > 0.45f || window - burst > 0.25f) break;
                int k = Mathf.FloorToInt(time * 24f);
                if (idle == FaceIdle.Flicker)
                {
                    if (Hash(k, phase) < 0.5f) scale = Vector2.zero;
                }
                else offset.x = (Hash(k, phase) * 2f - 1f) * amount;
                break;
            }
        }
    }

    // A number from 0 to 1 that looks random, the same every time for the same step and seed
    private static float Hash(int step, float seed)
    {
        unchecked
        {
            uint h = (uint)step * 0x9E3779B1u ^ (uint)Mathf.RoundToInt(seed * 1000f) * 0x85EBCA6Bu;
            h ^= h >> 15;
            h *= 0x2C1B3C6Du;
            h ^= h >> 12;
            return (h & 0xFFFFFF) / 16777216f;
        }
    }

    // The bars share their centre line and move as one instrument across the screen.
    private static void Equalizer(Builder b, FaceMood mood)
    {
        float[] heights = mood switch
        {
            FaceMood.Hurt => new[] { .09f, .18f, .075f, .06f, .14f, .08f, .19f, .095f, .07f },
            FaceMood.Happy => new[] { .12f, .2f, .3f, .23f, .16f, .23f, .3f, .2f, .12f },
            FaceMood.Tired => new[] { .06f, .08f, .12f, .08f, .06f, .08f, .12f, .08f, .06f },
            FaceMood.Surprised => new[] { .2f, .32f, .38f, .28f, .18f, .28f, .38f, .32f, .2f },
            FaceMood.Win => new[] { .15f, .24f, .34f, .26f, .18f, .22f, .31f, .25f, .16f },
            FaceMood.CapLost => new[] { .19f, .15f, .1f, .075f, .06f, .075f, .1f, .15f, .19f },
            FaceMood.Focused => new[] { .14f, .18f, .19f, .17f, .15f, .17f, .19f, .18f, .14f },
            _ => new[] { .1f, .18f, .26f, .2f, .12f, .17f, .24f, .16f, .1f },
        };
        // The bars bounce like a live meter, calmer when tired or hurt
        float bounce = mood == FaceMood.Tired || mood == FaceMood.Hurt ? 0.4f : mood == FaceMood.Focused ? 0.6f : 1f;
        // It curves into a smile when pleased, and hangs when it has lost its cap
        float bend = mood == FaceMood.Win ? 0.15f : mood == FaceMood.Happy ? 0.1f : mood == FaceMood.CapLost ? -0.12f : 0f;
        b.Group(0f, -0.12f, false, 0.45f);
        b.Arc(0f, bend * 0.6f, 0.8f, -bend, 0.03f);
        for (int i = 0; i < heights.Length; i++)
        {
            int start = b.shapes.Count;
            b.Bar((i - 4) * 0.095f, bend * ((i - 4) * (i - 4) / 17.7f - 0.4f), 0.068f, heights[i], layer: 1);
            b.Animate(start, FaceIdle.Bounce, bounce, i);
        }
    }

    private static void IllustratedFace(Builder b, int face, FaceMood mood)
    {
        for (int side = -1; side <= 1; side += 2)
        {
            b.Group(side * EyeX, -0.035f, true);
            switch (mood)
            {
                case FaceMood.Hurt:
                    if (face == Faces.Skull)
                    {
                        b.Bar(0f, 0f, .05f, .23f, 45f);
                        b.Bar(0f, 0f, .05f, .23f, -45f);
                    }
                    else b.Squeeze(-side, 1.15f);
                    break;
                case FaceMood.Win:
                case FaceMood.Happy:
                    if (face == Faces.Cat)
                    {
                        b.Oval(0f, 0f, .24f, .22f);
                        b.DarkOval(0f, -.035f, .17f, .19f);
                        b.DarkBox(0f, -.085f, .27f, .14f);
                    }
                    else b.Smiling(1.1f);
                    break;
                case FaceMood.Surprised:
                    float width = face == Faces.Mustache ? .16f : .24f;
                    b.Oval(0f, 0f, width, .24f);
                    b.DarkOval(0f, 0f, width * .46f, face == Faces.Cat ? .11f : .15f);
                    break;
                case FaceMood.Tired:
                case FaceMood.CapLost:
                case FaceMood.Focused:
                    float tilt = mood == FaceMood.CapLost ? -side * 24f : mood == FaceMood.Focused ? side * 18f : 0f;
                    b.Oval(0f, -.01f, .24f, .2f, 0, tilt);
                    if (face == Faces.Cat && mood == FaceMood.Focused) b.DarkOval(0f, -.015f, .035f, .15f);
                    b.DarkBox(-Mathf.Sin(tilt * Mathf.Deg2Rad) * .09f, .08f, .34f, .18f, tilt);
                    break;
                default:
                    if (face == Faces.Mustache) b.Bar(0f, 0f, .105f, .24f);
                    else b.Oval(0f, 0f, .21f, .24f);
                    if (face == Faces.Cat) b.DarkOval(0f, 0f, .045f, .19f);
                    break;
            }
        }

        b.MouthGroup(-.28f);
        if (face == Faces.Skull)
        {
            b.Add(new List<Vector2> { new Vector2(-.055f, 0f), new Vector2(.055f, 0f), new Vector2(0f, .085f) },
                0f, .02f, FaceInk.Glow, 0);
            for (int i = 0; i < 4; i++) b.Bar((i - 1.5f) * .085f, -.075f, .064f, .095f);
            return;
        }

        if (face == Faces.Cat) b.Oval(0f, .055f, .11f, .075f);
        for (int side = -1; side <= 1; side += 2)
        {
            if (face == Faces.Mustache)
            {
                b.Oval(side * .11f, 0f, .255f, .145f, 0, -side * 22f);
                b.Oval(side * .22f, -.014f, .21f, .12f, 0, side * 18f);
                b.DarkOval(side * .267f, .048f, .107f, .112f);
            }
            else
            {
                b.Line(new Vector2(0f, .035f), new Vector2(side * .027f, -.032f), .032f);
                b.Line(new Vector2(side * .027f, -.032f), new Vector2(side * .078f, -.045f), .032f);
                b.Line(new Vector2(side * .078f, -.045f), new Vector2(side * .113f, -.01f), .032f);
                b.Line(new Vector2(side * .25f, .018f), new Vector2(side * .41f, .055f), .023f);
                b.Line(new Vector2(side * .25f, -.012f), new Vector2(side * .41f, -.05f), .023f);
            }
        }
    }

    private static bool IsDrawnWhole(int face) => face == Faces.Shades || face == Faces.Scanner || face == Faces.Dizzy
        || face == Faces.Smirk || face == Faces.Pixel || face == Faces.Glitch || face == Faces.Monocle || face == Faces.Infected
        || face == Faces.Striker;

    // One eye (and what goes with it, like a brow) of the faces with two
    private static void TwoEyed(Builder b, int face, FaceMood mood, float side)
    {
        float x = side * (face == Faces.Dots ? 0.2f : face == Faces.Angry || face == Faces.Stars ? EyeX : 0.28f);
        if (mood == FaceMood.Normal) NormalEye(b, face, side, x);
        else if (face == Faces.Angry) AngryEye(b, mood, side, x);
        else if (face == Faces.Hearts) HeartEye(b, mood, side, x);
        else if (face == Faces.Stars) StarEye(b, mood, side, x);
        else if (face == Faces.Sparkle && mood != FaceMood.Hurt) SparkleEye(b, mood, side, x);
        else if ((face == Faces.Happy || face == Faces.Sleepy || (face == Faces.Wink && side > 0f)) && mood == FaceMood.Tired)
        {
            // Asleep on their feet
            b.Group(x, -0.09f, true);
            b.Shut(1.1f);
        }
        else if (face == Faces.Sleepy && mood == FaceMood.Surprised && side < 0f)
        {
            // Startled awake, one eye at a time
            b.Group(x, -0.08f, true);
            b.HalfLid();
        }
        else if (face == Faces.Wink && side < 0f && (mood == FaceMood.Happy || mood == FaceMood.Win))
        {
            // The winking face keeps its open eye
            b.Group(x, -0.06f, true);
            b.Oval(0f, 0f, 0.23f, 0.33f);
        }
        else PlainEye(b, mood, side, x, face == Faces.Dots ? 0.72f : 1f);
    }

    // A plain round eye in a mood (not the normal one), size times the classic's
    private static void PlainEye(Builder b, FaceMood mood, float side, float x, float size = 1f)
    {
        switch (mood)
        {
            case FaceMood.Hurt:
                b.Group(x, -0.05f, false);
                b.Squeeze(-side, 1.2f * size);
                break;
            case FaceMood.Happy:
                b.Group(x, -0.04f, true);
                b.Smiling(1.1f * size);
                break;
            case FaceMood.Win:
                b.Group(x, -0.04f, true);
                b.Smiling(1.3f * size);
                break;
            case FaceMood.Tired:
                b.Group(x, -0.08f, true);
                b.HalfLid(0.24f * size);
                break;
            case FaceMood.Surprised:
                // Wide open, the brows thrown up
                b.Group(x, -0.08f, false);
                b.Oval(0f, 0f, 0.25f * size, 0.33f * size);
                b.Group(x, -0.08f, false, 0.6f);
                b.Arc(0f, 0.2f * size + 0.005f, 0.17f * size, 0.03f, 0.035f);
                break;
            default:
                // Crestfallen: the eye droops at its outer corner under a worried brow
                b.Group(x, -0.09f, true);
                b.Oval(0f, 0f, 0.22f * size, 0.28f * size);
                b.DarkBox(side * 0.06f * size, 0.11f * size, 0.38f * size, 0.14f * size, -side * 25f);
                b.Group(x, -0.09f, false, 0.6f);
                b.Bar(-side * 0.01f, 0.17f * size, 0.045f, 0.24f * size, 90f - side * 22f, 2);
                break;
        }
    }

    private static void AngryEye(Builder b, FaceMood mood, float side, float x)
    {
        float inner = -side;
        switch (mood)
        {
            case FaceMood.Hurt:
                b.Group(x, -0.05f, false);
                b.Squeeze(inner, 1.15f);
                Brow(b, side, 0.06f);
                break;
            case FaceMood.Happy:
                // A smug squint: the angry eye cut from below as well, under the brows
                b.Group(x, -0.08f, true);
                b.Oval(0f, 0f, 0.25f, 0.26f);
                b.DarkBox(inner * 0.06f, 0.1f, 0.36f, 0.14f, -inner * 30f);
                b.DarkOval(0f, -0.15f, 0.3f, 0.17f);
                Brow(b, side, 0.085f);
                break;
            case FaceMood.Win:
                // Even the angry face beams, its brows lifted level
                b.Group(x, -0.06f, true);
                b.Smiling(1.2f);
                Brow(b, side, 0.17f, -0.06f, 8f);
                break;
            case FaceMood.CapLost:
                // Fuming: narrower eyes under steeper brows
                b.Group(x, -0.09f, true);
                b.Oval(0f, 0f, 0.23f, 0.22f);
                b.DarkBox(inner * 0.06f, 0.09f, 0.36f, 0.14f, -inner * 38f);
                Brow(b, side, 0.08f, -0.09f, 38f);
                break;
            case FaceMood.Surprised:
                // The brows fly up and the cut eyes open round
                b.Group(x, -0.07f, false);
                b.Oval(0f, 0f, 0.24f, 0.28f);
                Brow(b, side, 0.2f, -0.07f, -12f);
                break;
            default:
                // Still cross, but the eye's drooping: low and flat under the slanted cut
                b.Group(x, -0.11f, true);
                b.Oval(0f, 0f, 0.24f, 0.17f);
                b.DarkBox(inner * 0.06f, 0.07f, 0.36f, 0.12f, -inner * 22f);
                Brow(b, side, 0.06f, -0.11f, 22f);
                break;
        }
    }

    // Hearts swell when pleased, sag when tired and break when hurt or robbed
    private static void HeartEye(Builder b, FaceMood mood, float side, float x)
    {
        b.Group(x, mood == FaceMood.Tired || mood == FaceMood.CapLost ? -0.08f : -0.04f, mood != FaceMood.Hurt && mood != FaceMood.Surprised);
        if (mood == FaceMood.Hurt || mood == FaceMood.CapLost) b.BrokenHeart();
        else b.Heart(mood == FaceMood.Win ? 1.3f : mood == FaceMood.Tired ? 0.72f : 1.22f);
    }

    // Stars grow when pleased, shrink when tired, and are knocked askew when hurt
    private static void StarEye(Builder b, FaceMood mood, float side, float x)
    {
        b.Group(x, mood == FaceMood.Tired || mood == FaceMood.CapLost ? -0.09f : -0.05f, mood != FaceMood.Hurt && mood != FaceMood.Surprised);
        switch (mood)
        {
            case FaceMood.Hurt: b.StarEye(0.8f, 0f, 34f * side); break;
            case FaceMood.Tired: b.StarEye(0.65f); break;
            case FaceMood.CapLost: b.StarEye(0.7f, 0f, -20f * side); break;
            case FaceMood.Win: b.StarEye(1.22f, 0f, 12f * side); break;
            default: b.StarEye(1.12f); break;
        }
    }

    // The sparkling eye keeps its iris and glints and is posed whole, lids, pupils and highlights
    private static void SparkleEye(Builder b, FaceMood mood, float side, float x)
    {
        int first = b.shapes.Count;
        NormalEye(b, Faces.Sparkle, side, x);
        (float width, float height, float lift, float slope) = mood switch
        {
            FaceMood.Happy => (1.1f, 0.9f, 0.02f, 0.1f),
            FaceMood.Tired => (1f, 0.5f, -0.05f, 0f),
            FaceMood.Surprised => (1.1f, 1.08f, 0f, 0f),
            FaceMood.Win => (1.2f, 1f, 0.015f, 0.1f),
            _ => (1f, 0.8f, -0.04f, -0.3f),
        };
        for (int i = first; i < b.shapes.Count; i++)
        {
            FaceShape shape = b.shapes[i];
            if (!shape.blinks) continue;
            for (int k = 0; k < shape.outline.Count; k++)
            {
                Vector2 offset = shape.outline[k] - shape.anchor;
                shape.outline[k] = shape.anchor + new Vector2(offset.x * width, offset.y * height + lift + side * offset.x * slope);
            }
            shape.anchor.y += lift;
            shape.pivot = new Vector2(shape.pivot.x * width, shape.pivot.y * height + side * shape.pivot.x * slope);
            b.shapes[i] = shape;
        }
        if (mood == FaceMood.Tired || mood == FaceMood.CapLost)
        {
            b.Group(x, -0.07f, false, 0.6f);
            b.Bar(0f, mood == FaceMood.Tired ? 0.05f : 0.14f, 0.045f, 0.28f, 90f - (mood == FaceMood.Tired ? 0f : side * 22f), 3);
        }
    }

    private static void NormalEye(Builder b, int face, float side, float x)
    {
        float inner = -side;
        switch (face)
        {
            case Faces.Happy:
                b.Group(x, -0.04f, true);
                b.Smiling(1.1f);
                break;
            case Faces.Wink:
                if (side < 0f)
                {
                    b.Group(x, -0.06f, true);
                    b.Oval(0f, 0f, 0.2f, 0.3f);
                }
                else
                {
                    b.Group(x, -0.06f, true);
                    b.Smiling(1.1f);
                }
                break;
            case Faces.Sleepy:
                b.Group(x, -0.1f, true);
                b.HalfLid();
                break;
            case Faces.Angry:
                // Narrowed eyes, their tops cut off along a slant down to the middle, under thick
                // glowing brows on the same slant
                b.Group(x, -0.08f, true);
                b.Oval(0f, 0f, 0.23f, 0.24f);
                b.DarkBox(inner * 0.06f, 0.1f, 0.36f, 0.14f, -inner * 30f);
                Brow(b, side, 0.085f);
                break;
            case Faces.Hearts:
            {
                // Beating, the two hearts in step
                b.Group(x, -0.04f, true);
                int start = b.shapes.Count;
                b.Heart();
                b.Animate(start, FaceIdle.Beat, aroundAnchor: true);
                break;
            }
            case Faces.Stars:
            {
                // Twinkling, the two stars out of step
                b.Group(x, -0.05f, true);
                int start = b.shapes.Count;
                b.StarEye();
                b.Animate(start, FaceIdle.Pulse, 0.35f, side * 1.6f, true);
                break;
            }
            case Faces.Dots:
                b.Group(x, -0.02f, true);
                b.Oval(0f, 0f, 0.14f, 0.16f);
                break;
            case Faces.Sparkle:
                // Big glossy eyes: a glowing rim round a large dark iris with a four-pointed twinkle
                // high up and a small glint low down, and a little twinkle floating off each eye's
                // outer top corner. The iris and its glints move more than the rim as it looks round.
                // The twinkles sparkle, each on its own beat.
                b.Group(x, -0.07f, true, 0.8f);
                b.Oval(0f, 0f, 0.27f, 0.36f);
                b.DarkOval(0f, -0.01f, 0.2f, 0.29f, 1, 1f);
                int glint = b.shapes.Count;
                b.Twinkle(side * 0.025f, 0.05f, 0.14f, 2, 1.1f);
                b.Animate(glint, FaceIdle.Pulse, 0.5f, side * 2.3f);
                b.Oval(inner * 0.04f, -0.08f, 0.04f, 0.04f, 2, 0f, 1.1f);
                b.Group(side * 0.44f, 0.12f, false, 0.2f);
                int floating = b.shapes.Count;
                b.Twinkle(0f, 0f, 0.12f, 0);
                b.Animate(floating, FaceIdle.Pulse, 1f, side * 1.2f + 1f);
                break;
            default:
                // Classic and Blushing: the two big ovals
                b.Group(side * EyeX, -0.07f, true);
                b.Oval(0f, 0f, 0.21f, 0.31f);
                break;
        }
    }

    // The angry face's brow over an eye: a thick glowing bar along the cut, slanting down to the
    // middle; it doesn't blink, and moves a little less than the eye
    private static void Brow(Builder b, float side, float y, float eyeY = -0.08f, float slant = 30f)
    {
        float inner = -side;
        b.Group(side * EyeX, eyeY, false, 0.6f);
        b.Bar(inner * 0.04f, y, 0.06f, 0.3f, 90f - inner * slant, 2);
    }

    private static void Mouth(Builder b, int face, FaceMood mood)
    {
        float y = face == Faces.Dots ? -0.28f : -0.33f;
        if (face == Faces.Sleepy && (mood == FaceMood.Normal || mood == FaceMood.Tired))
        {
            // Dozing: a little and a big "z" drifting off at the upper corner
            for (int i = 0; i < 2; i++)
            {
                b.Group(-0.47f - 0.08f * i, -0.02f + 0.08f * i, false, 0f);
                int start = b.shapes.Count;
                float z = 0.03f + 0.012f * i;
                b.Line(new Vector2(z, z), new Vector2(-z, z), 0.02f);
                b.Line(new Vector2(-z, z), new Vector2(z, -z), 0.02f);
                b.Line(new Vector2(z, -z), new Vector2(-z, -z), 0.02f);
                b.Animate(start, FaceIdle.Pulse, 0.5f, i * 1.3f, true);
            }
        }
        if (mood != FaceMood.Normal)
        {
            if (face == Faces.Angry && mood == FaceMood.Happy)
            {
                b.MouthGroup(y);
                b.Smirk(1.1f);
            }
            else if (face == Faces.Angry && mood == FaceMood.CapLost)
            {
                b.MouthGroup(y);
                b.Frown(1.5f);
            }
            else MoodMouth(b, mood, y);
            return;
        }
        if (face == Faces.Classic || face == Faces.Sleepy) return;
        b.MouthGroup(y);
        if (face == Faces.Angry) b.Frown(1.3f);
        else if (face == Faces.Dots) b.Bar(0f, 0f, 0.04f, 0.15f, 90f);
        else if (face == Faces.Wink) b.Smirk();
        else b.Smile(face == Faces.Happy ? 1.1f : 0.75f);
    }

    // The mouth that goes with a mood (none with the normal one)
    private static void MoodMouth(Builder b, FaceMood mood, float y = -0.33f, float size = 1f)
    {
        if (mood == FaceMood.Normal || mood == FaceMood.Focused) return;
        b.MouthGroup(y);
        switch (mood)
        {
            case FaceMood.Hurt: b.Wobble(size); break;
            case FaceMood.Happy: b.Smile(1.25f * size); break;
            case FaceMood.Win: b.Grin(1.1f * size); break;
            case FaceMood.Surprised: b.Oh(size); break;
            case FaceMood.CapLost: b.Frown(1.15f * size); break;
            default: b.Bar(0f, 0f, 0.035f, 0.12f * size, 90f); break;
        }
    }

    // The visor: one wide bar across the face
    private static void Visor(Builder b, FaceMood mood)
    {
        switch (mood)
        {
            case FaceMood.Hurt:
                // The bar jolts into a zigzag
                b.Group(0f, -0.06f, false);
                for (int k = 0; k < 4; k++)
                {
                    float x0 = -0.32f + 0.16f * k;
                    float y0 = k % 2 == 0 ? -0.04f : 0.04f;
                    b.Line(new Vector2(x0, y0), new Vector2(x0 + 0.16f, -y0), 0.07f);
                }
                break;
            case FaceMood.Happy:
            case FaceMood.Win:
                // An arch, like a smiling closed eye stretched across the face
                b.Group(0f, -0.07f, true);
                b.Arc(0f, -0.04f, 0.68f, mood == FaceMood.Win ? 0.15f : 0.11f, 0.11f);
                break;
            case FaceMood.Surprised:
                // The bar flares tall
                b.Group(0f, -0.06f, false);
                b.Bar(0f, 0f, 0.2f, 0.6f, 90f);
                break;
            case FaceMood.Tired:
            case FaceMood.CapLost:
                // Dimmed to a thin, lower line
                b.Group(0f, -0.12f, true);
                b.Bar(0f, 0f, 0.05f, 0.6f, 90f);
                break;
            default:
                b.Group(0f, -0.06f, true);
                b.Bar(0f, 0f, 0.12f, 0.72f, 90f);
                break;
        }
        if (mood != FaceMood.Hurt && mood != FaceMood.Tired) MoodMouth(b, mood, -0.34f);
    }

    // The cyclops: one big round lens in the middle, with short sight marks either side, like a scope
    private static void Cyclops(Builder b, FaceMood mood)
    {
        switch (mood)
        {
            case FaceMood.Hurt:
                // The lens snaps shut: its rim round a dark middle with a glowing slit across it
                b.Group(0f, -0.07f, false, 0.55f);
                b.Oval(0f, 0f, 0.48f, 0.48f);
                b.DarkOval(0f, 0f, 0.38f, 0.38f);
                b.Bar(0f, 0f, 0.05f, 0.3f, 90f, 2);
                break;
            case FaceMood.Happy:
            case FaceMood.Win:
                b.Group(0f, -0.07f, true, 0.55f);
                b.Oval(0f, 0f, .48f, .40f);
                b.DarkOval(0f, 0f, .38f, .30f);
                b.Arc(0f, -0.045f, 0.22f, 0.09f, 0.055f, 0f, 2);
                break;
            case FaceMood.Surprised:
                // The lens wide open, its iris shrunk to a pinprick
                b.Group(0f, -0.07f, false, 0.55f);
                b.Oval(0f, 0f, 0.48f, 0.48f);
                b.DarkOval(0f, 0f, 0.38f, 0.38f);
                b.Oval(0f, 0f, 0.14f, 0.14f, 2, 0f, 0.85f);
                b.DarkOval(0f, 0f, 0.05f, 0.05f, 3, 1.1f);
                break;
            case FaceMood.Tired:
            case FaceMood.CapLost:
                // The lens half shut: flattened and low, under a heavy lid, its iris sunk low
                b.Group(0f, -0.11f, true, 0.55f);
                b.Oval(0f, 0f, 0.46f, 0.28f);
                b.DarkOval(0f, 0f, 0.36f, 0.19f, 1, 0.55f);
                b.Oval(0f, -0.02f, 0.15f, 0.12f, 2, 0f, 0.85f);
                b.DarkOval(0f, -0.025f, 0.065f, 0.055f, 3, 1.1f);
                b.Bar(0f, 0.17f, 0.04f, 0.5f, 90f, 0, 0.55f);
                break;
            default:
                // A glowing rim, a dark ring, a glowing iris round a dark pupil, and glints, each
                // just in front of the one before. The iris and pupil move more than the rim.
                b.Group(0f, -0.07f, true, 0.55f);
                b.Oval(0f, 0f, 0.48f, 0.48f);
                b.DarkOval(0f, 0f, 0.38f, 0.38f);
                b.Oval(0f, -0.01f, 0.27f, 0.27f, 2, 0f, 0.85f);
                b.DarkOval(0f, -0.015f, 0.12f, 0.12f, 3, 1.1f);
                b.Oval(0.06f, 0.055f, 0.06f, 0.06f, 4, 0f, 1.1f);
                b.Oval(-0.035f, -0.085f, 0.025f, 0.025f, 4, 0f, 1.1f);
                break;
        }
        // The sight marks stay in every mood, so it's always the cyclops
        b.Group(0f, mood == FaceMood.Tired || mood == FaceMood.CapLost ? -0.11f : -0.07f, false, 0.3f);
        for (int mark = -1; mark <= 1; mark += 2) b.Bar(mark * 0.32f, 0f, 0.035f, 0.1f, 90f);
        if (mood != FaceMood.Hurt && mood != FaceMood.Tired) MoodMouth(b, mood, -0.39f, 0.85f);
    }

    // Sunglasses: glowing frames round dark lenses, a thick brow bar along their tops, a bridge,
    // short arms out to the sides, a glint on each lens and a cool smirk. Knocked crooked when hurt,
    // and slid down the nose when tired, surprised or robbed, with the eyes showing over the top.
    private static void Shades(Builder b, FaceMood mood)
    {
        bool lowered = mood == FaceMood.Tired || mood == FaceMood.Surprised || mood == FaceMood.CapLost;
        float y = lowered ? -0.18f : -0.06f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            float tilt = mood == FaceMood.Hurt ? 12f : 0f;
            if (lowered)
            {
                // Eyes peeking over the lowered frames
                b.Group(side * 0.25f, 0.02f, mood != FaceMood.Surprised, 0.5f);
                if (mood == FaceMood.Surprised) b.Oval(0f, 0f, 0.17f, 0.17f);
                else b.Bar(0f, 0f, 0.05f, 0.17f, 90f - (mood == FaceMood.CapLost ? side * 22f : 0f));
            }
            b.Group(side * 0.25f, y + (mood == FaceMood.Hurt ? side * 0.035f : 0f), false, 0.25f);
            b.Oval(0f, -0.02f, 0.37f, 0.25f, 0, tilt);
            b.Bar(0f, 0.07f, 0.07f, 0.38f, 90f + tilt);
            b.Add(SurfacePrint.Ellipse(0.28f, 0.16f), 0f, -0.03f, FaceInk.Dark, 1, tilt);
            // The glint: a long and a short streak across the lens's upper inner corner
            float glint = mood == FaceMood.Happy || mood == FaceMood.Win ? 1.4f : 1f;
            b.Bar(-0.04f * side, -0.02f, 0.03f, 0.085f * glint, -35f * side + tilt, 2);
            b.Bar(0.01f * side, -0.035f, 0.025f, 0.05f * glint, -35f * side + tilt, 2);
            // The arm, out to the side of the face
            b.Bar(side * 0.22f, 0.065f, 0.035f, 0.08f, 90f + tilt);
        }
        b.Group(0f, y + 0.05f, false, 0.25f);
        b.Bar(0f, 0f, 0.04f, 0.18f, 90f);
        if (mood == FaceMood.Normal)
        {
            b.MouthGroup(-0.35f);
            b.Smirk(0.9f);
        }
        else MoodMouth(b, mood, lowered ? -0.39f : -0.35f, 0.9f);
    }

    // The scanner: a thin track across the face with a bright light on it, which sweeps far along
    // the track as the drone looks round
    private static void Overclocked(Builder b, FaceMood mood)
    {
        bool happy = mood == FaceMood.Happy || mood == FaceMood.Win;
        for (int side = -1; side <= 1; side += 2)
        {
            b.Group(side * .21f, mood == FaceMood.Tired ? -.09f : -.015f, true, .5f);
            for (int column = -1; column <= 1; column++)
            {
                float y = happy ? -.07f * Mathf.Abs(column) : mood == FaceMood.CapLost ? -.045f * column * side : mood == FaceMood.Focused ? .04f * column * side : 0f;
                if (mood == FaceMood.Hurt) y = column == 0 ? -.055f : .045f;
                float h = mood == FaceMood.Surprised ? .235f : happy || mood == FaceMood.Tired ? .07f : mood == FaceMood.CapLost ? .09f : .15f;
                b.Box(column * .075f, y, .062f, h);
            }
        }
        b.Group(0f, -.2f, false, 0f);
        int ticks = mood == FaceMood.CapLost ? 1 : mood == FaceMood.Win ? 5 : 3;
        for (int i = -ticks; i <= ticks; i++) b.Box(i * .07f, 0f, .045f, .022f);
        int cursor = b.shapes.Count;
        b.Box(0f, .04f, .075f, .035f, 0f, 1);
        b.Animate(cursor, mood == FaceMood.Hurt ? FaceIdle.Jitter : FaceIdle.Sweep, ticks * .064f);
    }

    private static void Scanner(Builder b, FaceMood mood)
    {
        bool dim = mood == FaceMood.Tired || mood == FaceMood.CapLost;
        float y = dim ? -0.1f : -0.06f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            b.Group(side * 0.2f, y, false, 0.2f);
            b.Bar(0f, 0f, 0.05f, 0.36f, 90f);
            b.Oval(side * 0.19f, 0f, 0.07f, 0.14f);
        }
        // The light sweeps to and fro along the track all the time (less when tired or beaming)
        b.Group(0f, y, true, 2.2f);
        int light = b.shapes.Count;
        switch (mood)
        {
            case FaceMood.Hurt:
                // The light breaks up, its bits jumping about
                b.Box(-0.11f, 0.04f, 0.09f, 0.08f, 0f, 1);
                b.Box(0.02f, -0.045f, 0.12f, 0.07f, 0f, 1);
                b.Box(0.14f, 0.04f, 0.06f, 0.06f, 0f, 1);
                for (int k = light; k < b.shapes.Count; k++) b.Animate(k, FaceIdle.Jitter, 0.05f, k);
                break;
            case FaceMood.Happy:
            case FaceMood.Win:
                // A wide bright light
                b.Oval(0f, 0f, 0.38f, 0.16f, 1);
                b.Animate(light, FaceIdle.Sweep, 0.06f);
                break;
            case FaceMood.Surprised:
                // The light flares up, stopped in the middle
                b.Oval(0f, 0f, 0.27f, 0.27f, 1);
                break;
            case FaceMood.Tired:
            case FaceMood.CapLost:
                b.Oval(0f, 0f, 0.13f, 0.09f, 1);
                b.Animate(light, FaceIdle.Sweep, 0.1f);
                break;
            default:
                b.Oval(0f, 0f, 0.27f, 0.18f, 1);
                b.Animate(light, FaceIdle.Sweep, 0.17f);
                break;
        }
        if (mood != FaceMood.Hurt && mood != FaceMood.Tired) MoodMouth(b, mood, -0.33f);
    }

    // Dizzy: spiral eyes, wound and always turning opposite ways (faster when hurt or happy, slower
    // when tired), over a wobbly mouth
    private static void Dizzy(Builder b, FaceMood mood)
    {
        float turns = mood == FaceMood.Hurt ? 0.9f : mood == FaceMood.Happy || mood == FaceMood.Win ? 0.6f : mood == FaceMood.Tired || mood == FaceMood.CapLost ? 0.15f : 0.4f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            int start = b.shapes.Count;
            bool low = mood == FaceMood.Tired || mood == FaceMood.CapLost;
            b.Group(side * EyeX, low ? -0.09f : -0.06f, true);
            b.Spiral(low ? 0.11f : mood == FaceMood.Normal ? 0.15f : 0.175f, side, low ? 0.03f : 0.036f);
            b.Animate(start, FaceIdle.Spin, -side * turns, 0f, true);
        }
        if (mood == FaceMood.Normal) MoodMouth(b, FaceMood.Hurt, -0.34f, 0.9f);
        else if (mood == FaceMood.Hurt) MoodMouth(b, FaceMood.Surprised, -0.35f, 0.85f);
        else MoodMouth(b, mood, -0.35f, 0.9f);
    }

    // A smirk: one eye open under a raised brow, the other half shut, and a mouth pulled up to
    // one side
    private static void Smirk(Builder b, FaceMood mood)
    {
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            if (mood != FaceMood.Normal) PlainEye(b, mood, side, side * EyeX, i == 1 && mood == FaceMood.Happy ? 0.85f : 1f);
            else if (i == 0)
            {
                b.Group(side * EyeX, -0.08f, true);
                b.Oval(0f, 0f, 0.21f, 0.28f);
            }
            else
            {
                b.Group(side * EyeX, -0.08f, true);
                b.HalfLid(0.24f);
            }
        }
        // The raised brow, over the open eye
        bool cocky = mood == FaceMood.Normal || mood == FaceMood.Happy || mood == FaceMood.Win;
        if (cocky)
        {
            b.Group(-EyeX, -0.06f, false, 0.6f);
            b.Bar(0f, mood == FaceMood.Normal ? 0.17f : 0.2f, 0.055f, 0.24f, 74f);
        }
        if (cocky && mood != FaceMood.Win)
        {
            b.MouthGroup();
            b.Smirk(mood == FaceMood.Happy ? 1.5f : 1.15f);
        }
        else MoodMouth(b, mood);
    }

    // A brutish striker caricature: a heavy unibrow jutting over small deep-set eyes, a long
    // straight nose and big thick lips. Scoring roars the lips wide open; hurt clamps them shut.
    private static void Striker(Builder b, FaceMood mood)
    {
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            b.Group(side * EyeX, -0.09f, mood != FaceMood.Hurt);
            switch (mood)
            {
                case FaceMood.Hurt: b.Squeeze(-side, 0.85f); break;
                case FaceMood.Win:
                case FaceMood.Happy: b.Smiling(0.9f); break;
                case FaceMood.Tired: b.HalfLid(0.16f); break;
                case FaceMood.Surprised:
                    b.Oval(0f, 0f, 0.17f, 0.18f);
                    b.DarkOval(0f, 0f, 0.07f, 0.08f);
                    break;
                default: b.Oval(0f, -0.015f, 0.16f, 0.09f); break;
            }
            // The unibrow: a thick slab over each eye, the two running into each other over the nose
            float lift = mood == FaceMood.Surprised ? 0.14f : mood == FaceMood.Happy || mood == FaceMood.Win || mood == FaceMood.Hurt || mood == FaceMood.CapLost ? 0.11f : mood == FaceMood.Tired ? 0.07f : 0.085f;
            float slant = mood == FaceMood.Surprised ? -6f : mood == FaceMood.Hurt ? -12f : mood == FaceMood.CapLost ? -18f : mood == FaceMood.Tired ? 2f : 12f;
            b.Group(side * EyeX, -0.09f, false, 0.6f);
            b.Bar(-side * 0.07f, lift, 0.11f, 0.4f, 90f + side * slant);
        }

        // A long straight nose with a short foot
        b.Group(0f, -0.15f, false, 0.5f);
        b.Line(new Vector2(0.01f, 0.05f), new Vector2(-0.02f, -0.06f), 0.04f);
        b.Line(new Vector2(-0.02f, -0.06f), new Vector2(0.04f, -0.075f), 0.04f);

        // Big lips: a fat upper and an even fatter lower lip, parted by a dark seam
        b.MouthGroup(-0.37f);
        switch (mood)
        {
            case FaceMood.Win:
            case FaceMood.Happy:
                b.Oval(0f, -0.01f, 0.34f, 0.24f);
                b.DarkOval(0f, -0.01f, 0.2f, 0.11f);
                break;
            case FaceMood.Surprised:
                b.Oval(0f, 0f, 0.17f, 0.19f);
                b.DarkOval(0f, 0f, 0.07f, 0.08f);
                break;
            case FaceMood.Hurt:
                b.Oval(0f, 0f, 0.3f, 0.12f);
                b.DarkBox(0f, 0f, 0.24f, 0.02f);
                break;
            case FaceMood.CapLost:
            case FaceMood.Tired:
                b.Oval(0f, 0.025f, 0.24f, 0.07f);
                b.Oval(0f, -0.035f, 0.27f, 0.11f);
                b.DarkBox(0f, -0.005f, 0.18f, 0.015f);
                break;
            default:
                b.Oval(0f, 0.035f, 0.3f, 0.09f);
                b.Oval(0f, -0.04f, 0.32f, 0.13f);
                b.DarkBox(0f, -0.005f, 0.24f, 0.018f);
                break;
        }
    }

    // Pixel eyes: blocky eyes made of square pixels, like an old screen
    private static void Pixel(Builder b, FaceMood mood)
    {
        const float px = 0.083f, step = 0.09f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            switch (mood)
            {
                case FaceMood.Hurt:
                    // Arrows pointing in to the middle: > <
                    b.Group(side * EyeX, -0.06f, false);
                    b.Box(side * step * 0.5f, step, px, px);
                    b.Box(-side * step * 0.5f, 0f, px, px);
                    b.Box(side * step * 0.5f, -step, px, px);
                    break;
                case FaceMood.Happy:
                case FaceMood.Win:
                    b.Group(side * EyeX, -0.05f, true);
                    b.Box(-step, -step * 0.5f, px, px);
                    b.Box(0f, step * 0.5f, px, px);
                    b.Box(step, -step * 0.5f, px, px);
                    if (mood == FaceMood.Win) b.Box(0f, step * 1.5f, px, px);
                    break;
                case FaceMood.Tired:
                    b.Group(side * EyeX, -0.1f, true);
                    for (int k = -1; k <= 1; k++) b.Box(k * step, 0f, px, px * 0.75f);
                    break;
                case FaceMood.CapLost:
                    // Steps hanging down at the outer corner
                    b.Group(side * EyeX, -0.07f, true);
                    for (int k = -1; k <= 1; k++) b.Box(k * step, -k * side * step * 0.5f, px, px * 1.3f);
                    break;
                default:
                    bool wide = mood == FaceMood.Surprised;
                    b.Group(side * EyeX, -0.07f, !wide);
                    for (int row = -1; row <= 1; row++)
                    {
                        for (int col = 0; col < 2; col++) b.Box((col - 0.5f) * step * (wide ? 1.25f : 1f), row * step * (wide ? 1.2f : 1f), px * (wide ? 1.25f : 1f), px * (wide ? 1.2f : 1f));
                    }
                    break;
            }
        }
        // Mouths of smaller pixels
        const float dot = 0.055f;
        b.MouthGroup(-0.34f);
        switch (mood)
        {
            case FaceMood.Happy:
            case FaceMood.CapLost:
                float corner = mood == FaceMood.Happy ? dot : -dot;
                b.Box(-0.11f, corner * 0.5f, dot, dot);
                b.Box(0f, -corner * 0.5f, 0.165f, dot);
                b.Box(0.11f, corner * 0.5f, dot, dot);
                break;
            case FaceMood.Win:
                b.Box(0f, dot * 0.5f, 0.275f, dot);
                b.Box(0f, -dot * 0.5f, 0.165f, dot);
                break;
            case FaceMood.Surprised:
                b.Box(0f, 0f, 0.13f, 0.13f);
                b.DarkBox(0f, 0f, 0.055f, 0.055f);
                break;
            case FaceMood.Hurt:
                for (int k = -1; k <= 2; k++) b.Box((k - 0.5f) * dot, k % 2 == 0 ? dot * 0.3f : -dot * 0.3f, dot, dot * 0.8f);
                break;
        }
    }

    // Glitch: eyes cut by dark scan lines, with a slice knocked sideways and a stray pixel off each.
    // Every so often it glitches: the eyes and their slices jump about and the stray pixels blink out.
    private static void Glitch(Builder b, FaceMood mood)
    {
        for (int i = 0; i < 2; i++) GlitchEye(b, mood, i == 0 ? -1f : 1f);
        if (mood == FaceMood.Normal) return;
        int mouth = b.shapes.Count;
        MoodMouth(b, mood);
        b.Animate(mouth, FaceIdle.Jitter, 0.03f, 5f);
    }

    private static void GlitchEye(Builder b, FaceMood mood, float side)
    {
        float inner = -side;
        switch (mood)
        {
            case FaceMood.Hurt:
                // Scattered into bars
                b.Group(side * EyeX, -0.05f, false);
                b.Bar(0.05f * side, 0.1f, 0.04f, 0.16f, 90f);
                b.Bar(-0.04f * side, 0.03f, 0.05f, 0.12f, 90f);
                b.Bar(0.08f * side, -0.04f, 0.04f, 0.1f, 90f);
                b.Bar(-0.06f * side, -0.11f, 0.04f, 0.14f, 90f);
                for (int k = b.shapes.Count - 4; k < b.shapes.Count; k++) b.Animate(k, FaceIdle.Jitter, 0.05f, side * 4f + k);
                break;
            case FaceMood.Win:
            case FaceMood.Happy:
                // A smiling eye with its ghost knocked to the side
                b.Group(side * EyeX, -0.04f, true);
                b.Smiling(mood == FaceMood.Win ? 1.3f : 1.1f);
                b.Animate(b.shapes.Count - 1, FaceIdle.Jitter, 0.02f, side);
                b.Box(inner * 0.11f, 0.075f, 0.12f, 0.035f);
                b.Animate(b.shapes.Count - 1, FaceIdle.Jitter, 0.06f, side + 3f);
                break;
            case FaceMood.CapLost:
                PlainEye(b, mood, side, side * EyeX);
                b.Box(side * 0.13f, -0.1f, 0.09f, 0.03f);
                b.Animate(b.shapes.Count - 1, FaceIdle.Flicker, 1f, side);
                break;
            case FaceMood.Tired:
                b.Group(side * EyeX, -0.1f, true);
                b.HalfLid();
                b.Box(side * 0.07f, -0.04f, 0.12f, 0.025f);
                b.Animate(b.shapes.Count - 1, FaceIdle.Flicker, 1f, side);
                break;
            default:
            {
                b.Group(side * EyeX, -0.06f + 0.015f * side, true);
                int start = b.shapes.Count;
                float size = mood == FaceMood.Surprised ? 1.2f : 1.05f;
                b.Oval(0f, 0f, 0.2f * size, 0.3f * size);
                b.DarkBox(0f, 0.02f, 0.3f, 0.035f, 12f * side);
                b.Animate(start, FaceIdle.Jitter, 0.025f, side);
                b.Box(side * 0.05f, 0.03f, 0.16f, 0.05f, 12f * side, 2);
                b.Animate(start + 2, FaceIdle.Jitter, 0.07f, side + 3f);
                b.Box(side * 0.16f, 0.12f, 0.05f, 0.05f);
                b.Animate(start + 3, FaceIdle.Flicker, 1f, side);
                break;
            }
        }
    }

    // Infected: Outbreak's infected's face (see InfectedLook). One glitch eye; the other blacked out,
    // only a dead pixel and a torn scan line left in its socket; and a glowing crack across the visor
    // from the upper corner, dark where it cuts through the glitch eye
    private static void Infected(Builder b, FaceMood mood)
    {
        GlitchEye(b, mood, -1f);

        // The dead pixel blinks out and the torn scan line jumps when the glitch eye glitches
        b.Group(EyeX, -0.06f, false, 0.3f);
        int socket = b.shapes.Count;
        b.Box(0.05f, -0.08f, 0.065f, 0.065f);
        b.Box(-0.02f, 0.07f, 0.17f, 0.035f, -8f);
        b.Animate(socket, FaceIdle.Flicker, 1f, 7f);
        b.Animate(socket + 1, FaceIdle.Jitter, 0.05f, 9f);

        b.Group(0f, 0f, false, 0f);
        Vector2[] crack =
        {
            new Vector2(-0.46f, 0.1f), new Vector2(-0.36f, 0.03f), new Vector2(-0.29f, 0.07f),
            new Vector2(-0.2f, -0.08f), new Vector2(-0.15f, -0.25f), new Vector2(-0.05f, -0.3f),
        };
        for (int k = 1; k < crack.Length; k++) b.Line(crack[k - 1], crack[k], 0.026f);
        b.Line(crack[1], new Vector2(-0.42f, -0.04f), 0.02f);
        b.Line(crack[2], crack[3], 0.03f, 3, FaceInk.Dark);
        b.Line(crack[3], new Vector2(-0.17f, -0.19f), 0.03f, 3, FaceInk.Dark);
    }

    // A monocle: one plain eye, and a glowing ring round the other with a chain hanging from it; the
    // eye inside the ring reacts like the plain one
    private static void Monocle(Builder b, FaceMood mood)
    {
        // The plain eye
        if (mood != FaceMood.Normal) PlainEye(b, mood, -1f, -EyeX);
        else
        {
            b.Group(-EyeX, -0.06f, true);
            b.Oval(0f, 0f, 0.21f, 0.31f);
        }
        // The ring, with the eye inside it drawn over its dark middle
        b.Group(EyeX, -0.06f, false);
        b.Oval(0f, 0f, 0.38f, 0.38f);
        b.DarkOval(0f, 0f, 0.31f, 0.31f);
        switch (mood)
        {
            case FaceMood.Hurt:
                b.Line(new Vector2(-0.05f, 0f), new Vector2(0.05f, 0.06f), 0.05f, 2);
                b.Line(new Vector2(-0.05f, 0f), new Vector2(0.05f, -0.06f), 0.05f, 2);
                break;
            case FaceMood.Happy:
            case FaceMood.Win:
                b.Arc(0f, -0.045f, 0.18f, 0.085f, 0.06f, 0f, 2);
                break;
            case FaceMood.Tired:
                b.Bowl(0f, 0f, 0.17f, 0.08f, 0f, 2);
                b.Bar(0f, 0.01f, 0.04f, 0.2f, 90f, 2);
                break;
            case FaceMood.CapLost:
                b.Oval(0f, -0.02f, 0.15f, 0.19f, 2);
                b.DarkBox(0.03f, 0.07f, 0.2f, 0.08f, -25f, 3);
                break;
            default:
                b.Oval(0f, 0f, mood == FaceMood.Surprised ? 0.19f : 0.14f, mood == FaceMood.Surprised ? 0.24f : 0.21f, 2);
                break;
        }
        // The chain, hanging down and out from the ring
        b.Line(new Vector2(0.12f, -0.14f), new Vector2(0.17f, -0.22f), 0.022f);
        b.Line(new Vector2(0.17f, -0.22f), new Vector2(0.2f, -0.3f), 0.022f);
        MoodMouth(b, mood, -0.35f, 0.9f);
    }
}
