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

        // An upturned V, like a smiling closed eye: two short bars meeting at the top
        // (thick: how thick its bars are, if not in step with its size)
        public void Chevron(float size = 1f, float y = 0f, float thick = 0f)
        {
            float w = thick > 0f ? thick : 0.07f * size;
            Bar(-0.065f * size, y - 0.02f * size, w, 0.2f * size, -55f);
            Bar(0.065f * size, y - 0.02f * size, w, 0.2f * size, 55f);
        }

        // A tightly shut, wincing eye: a V on its side pointing in to the middle of the face
        public void Squeeze(float inner, float size = 1f)
        {
            Vector2 tip = new Vector2(inner * 0.07f * size, 0f);
            Line(tip, new Vector2(-inner * 0.07f * size, 0.075f * size), 0.06f * size);
            Line(tip, new Vector2(-inner * 0.07f * size, -0.075f * size), 0.06f * size);
        }

        // A half-shut eye: a low flat oval under a heavy lid
        public void HalfLid(float w = 0.22f)
        {
            Oval(0f, -0.01f, w, 0.12f * w / 0.22f);
            Bar(0f, 0.07f * w / 0.22f, 0.035f, w + 0.04f, 90f);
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

        // A four-pointed star, with shorter points between, turned by roll degrees
        public void StarEye(float size = 1f, float y = 0f, float roll = 0f)
        {
            Oval(0f, y, 0.08f * size, 0.34f * size, 0, roll);
            Oval(0f, y, 0.08f * size, 0.34f * size, 0, roll + 90f);
            Oval(0f, y, 0.05f * size, 0.18f * size, 0, roll + 45f);
            Oval(0f, y, 0.05f * size, 0.18f * size, 0, roll - 45f);
        }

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
        // A small smile: two short bars meeting at the bottom
        public void Smile(float size = 1f)
        {
            Bar(-0.045f * size, 0f, 0.045f, 0.13f * size, 68f);
            Bar(0.045f * size, 0f, 0.045f, 0.13f * size, -68f);
        }
        // A small frown: two short bars meeting at the top
        public void Frown(float size = 1f)
        {
            Bar(-0.045f * size, 0f, 0.045f, 0.13f * size, -68f);
            Bar(0.045f * size, 0f, 0.045f, 0.13f * size, 68f);
        }
        // A wide open grin: the lower half of a glowing oval
        public void Grin()
        {
            Oval(0f, 0f, 0.26f, 0.16f);
            DarkBox(0f, 0.05f, 0.3f, 0.1f);
        }
        // A little open mouth, "oh"
        public void Oh()
        {
            Oval(0f, 0f, 0.075f, 0.085f);
            DarkOval(0f, 0f, 0.035f, 0.045f);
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
            // These keep their own happy look for a win and tired look for a lost cap (marked below)
            FaceMood drawn = mood == FaceMood.Win ? FaceMood.Happy : mood == FaceMood.CapLost ? FaceMood.Tired : mood;
            if (face == Faces.Shades) Shades(b, drawn);
            else if (face == Faces.Scanner) Scanner(b, drawn);
            else if (face == Faces.Dizzy) Dizzy(b, drawn);
            else if (face == Faces.Smirk) Smirk(b, drawn);
            else if (face == Faces.Pixel) Pixel(b, drawn);
            else if (face == Faces.Glitch) Glitch(b, drawn);
            else if (face == Faces.Infected) Infected(b, drawn);
            else if (face == Faces.Striker) Striker(b, drawn);
            else Monocle(b, drawn);
        }
        else
        {
            for (int i = 0; i < 2; i++) TwoEyed(b, face, mood, i == 0 ? -1f : 1f);
            Mouth(b, face, mood);
        }

        // The faces drawn whole by their own methods keep their normal look when surprised, with a
        // glowing "!" popping up in the screen's upper corner
        if (mood == FaceMood.Surprised && IsDrawnWhole(face))
        {
            b.Group(0.5f, 0.06f, false, 0f);
            b.Bar(0f, 0.035f, 0.045f, 0.11f);
            b.Oval(0f, -0.065f, 0.045f, 0.045f);
        }
        // ...a twinkle in each upper corner for a win...
        if (mood == FaceMood.Win && IsDrawnWhole(face))
        {
            for (int i = 0; i < 2; i++)
            {
                b.Group(i == 0 ? -0.55f : 0.55f, 0.08f, false, 0f);
                b.Twinkle(0f, 0f, 0.13f, 0);
            }
        }
        // ...and a bead of sweat for a lost cap
        if (mood == FaceMood.CapLost && IsDrawnWhole(face))
        {
            b.Group(0.55f, 0.08f, false, 0f);
            b.Oval(0f, -0.02f, 0.07f, 0.1f);
            b.Box(0f, 0.03f, 0.05f, 0.05f, 45f);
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
                    outline.Add(new Vector2(point.x, shape.anchor.y + (point.y - shape.anchor.y) * 0.68f));
                shape.outline = outline;
                shape.pivot.y *= 0.68f;
                b.shapes[i] = shape;
            }
            // Small speed chevrons at the visor corners; distinct even on non-blinking cosmetics.
            for (int side = -1; side <= 1; side += 2)
            {
                b.Group(side * 0.55f, 0.10f, false, 0f);
                b.Bar(0f, 0f, 0.025f, 0.09f, side * 35f);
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
        b.Group(0f, -0.12f, false, 0.45f);
        b.Bar(0f, 0f, 0.025f, 0.82f, 90f);
        for (int i = 0; i < heights.Length; i++)
        {
            int start = b.shapes.Count;
            b.Bar((i - 4) * 0.1f, 0f, 0.062f, heights[i], layer: 1);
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
                    else b.Squeeze(-side);
                    break;
                case FaceMood.Win:
                case FaceMood.Happy:
                    if (face == Faces.Cat)
                    {
                        b.Oval(0f, 0f, .24f, .22f);
                        b.DarkOval(0f, -.035f, .17f, .19f);
                        b.DarkBox(0f, -.085f, .27f, .14f);
                    }
                    else b.Chevron();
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

    // One eye (and what goes with it: a brow, a floating twinkle) of the faces with two
    private static void TwoEyed(Builder b, int face, FaceMood mood, float side)
    {
        // Towards the middle of the face, from this eye
        float inner = -side;
        float x = side * (face == Faces.Dots ? 0.2f : face == Faces.Angry || face == Faces.Stars ? EyeX : 0.28f);
        if (mood != FaceMood.Normal && (face == Faces.Wink || face == Faces.Sleepy || face == Faces.Sparkle
            || face == Faces.Happy || face == Faces.Dots))
        {
            int first = b.shapes.Count;
            NormalEye(b, face, side, x);
            // Pose the complete eye, including its lids, pupils and highlights, around its blink anchor.
            (float width, float height, float lift, float slope) = mood switch
            {
                FaceMood.Hurt => (0.9f, 0.48f, 0f, 0.30f),
                FaceMood.Happy => (1.08f, 0.82f, 0.025f, 0.12f),
                FaceMood.Tired => (1f, 0.46f, -0.045f, 0f),
                FaceMood.Surprised => (1.06f, 1.16f, 0.018f, 0f),
                FaceMood.Win => (1.12f, 0.9f, 0.032f, 0.14f),
                FaceMood.CapLost => (0.94f, 0.75f, -0.036f, -0.35f),
                _ => (1f, 1f, 0f, 0f),
            };
            for (int i = first; i < b.shapes.Count; i++)
            {
                FaceShape shape = b.shapes[i];
                if (!shape.blinks) continue;
                for (int k = 0; k < shape.outline.Count; k++)
                {
                    Vector2 offset = shape.outline[k] - shape.anchor;
                    shape.outline[k] = shape.anchor + new Vector2(offset.x * width,
                        offset.y * height + lift + side * offset.x * slope);
                }
                shape.anchor.y += lift;
                shape.pivot = new Vector2(shape.pivot.x * width, shape.pivot.y * height + side * shape.pivot.x * slope);
                b.shapes[i] = shape;
            }
            if (mood == FaceMood.Win && face != Faces.Sparkle)
            {
                b.Group(side * .47f, .1f, false, .2f);
                b.Twinkle(0f, 0f, .11f, 0);
            }
            return;
        }

        if (mood == FaceMood.Hurt)
        {
            switch (face)
            {
                case Faces.Hearts:
                    // Heartbroken
                    b.Group(x, -0.04f, false);
                    b.BrokenHeart();
                    return;
                case Faces.Stars:
                    // Seeing stars: smaller, knocked askew
                    b.Group(x, -0.05f, false);
                    b.StarEye(0.75f, 0f, 30f * side);
                    return;
                default:
                    b.Group(x, -0.05f, false);
                    b.Squeeze(inner);
                    if (face == Faces.Angry) Brow(b, side, 0.05f);
                    return;
            }
        }

        if (mood == FaceMood.Happy)
        {
            switch (face)
            {
                case Faces.Hearts:
                    // Hearts swell with it
                    b.Group(x, -0.04f, true);
                    b.Heart(1.25f);
                    return;
                case Faces.Stars:
                    // Bigger stars, with a twinkle off each
                    b.Group(x, -0.05f, true);
                    b.StarEye(1.2f);
                    b.Twinkle(side * 0.17f, 0.15f, 0.1f, 0);
                    return;
                case Faces.Angry:
                {
                    // A smug squint: the angry eye cut from below as well, under the brows
                    b.Group(x, -0.08f, true);
                    b.Oval(0f, 0f, 0.23f, 0.24f);
                    b.DarkBox(inner * 0.06f, 0.1f, 0.36f, 0.14f, -inner * 30f);
                    b.DarkOval(0f, -0.15f, 0.3f, 0.2f);
                    Brow(b, side, 0.085f);
                    return;
                }
                default:
                    b.Group(x, -0.02f, true);
                    b.Chevron();
                    return;
            }
        }

        if (mood == FaceMood.Win)
        {
            // Triumphant: the happy look, bigger, with a twinkle off each eye
            switch (face)
            {
                case Faces.Hearts:
                    b.Group(x, -0.04f, true);
                    b.Heart(1.3f);
                    break;
                case Faces.Stars:
                    b.Group(x, -0.05f, true);
                    b.StarEye(1.3f, 0f, 15f * side);
                    break;
                case Faces.Angry:
                    // Even the angry face beams, its brows lifted level
                    b.Group(x, -0.04f, true);
                    b.Chevron(1.1f);
                    Brow(b, side, 0.17f, -0.06f, 8f);
                    break;
                default:
                    b.Group(x, -0.03f, true);
                    b.Chevron(1.2f);
                    break;
            }
            b.Group(side * 0.47f, 0.1f, false, 0.2f);
            b.Twinkle(0f, 0f, 0.11f, 0);
            return;
        }

        if (mood == FaceMood.CapLost)
        {
            // Crestfallen: the eyes droop at their outer corners under worried brows
            switch (face)
            {
                case Faces.Hearts:
                    b.Group(x, -0.06f, true);
                    b.BrokenHeart();
                    return;
                case Faces.Stars:
                    b.Group(x, -0.08f, true);
                    b.StarEye(0.6f, 0f, 20f * side);
                    return;
                case Faces.Angry:
                {
                    // Fuming: narrower eyes under steeper brows
                    b.Group(x, -0.09f, true);
                    b.Oval(0f, 0f, 0.21f, 0.2f);
                    b.DarkBox(inner * 0.06f, 0.09f, 0.36f, 0.14f, -inner * 40f);
                    Brow(b, side, 0.08f, -0.09f, 40f);
                    return;
                }
                default:
                {
                    b.Group(x, -0.09f, true);
                    b.Oval(0f, 0f, 0.2f, 0.26f);
                    b.DarkBox(-inner * 0.06f, 0.1f, 0.36f, 0.14f, inner * 25f);
                    Brow(b, side, 0.17f, -0.09f, -20f);
                    return;
                }
            }
        }

        if (mood == FaceMood.Surprised)
        {
            // Startled: eyes popped wide open
            switch (face)
            {
                case Faces.Hearts:
                    b.Group(x, -0.03f, false);
                    b.Heart(1.15f);
                    return;
                case Faces.Stars:
                    b.Group(x, -0.04f, false);
                    b.StarEye(1.1f);
                    return;
                case Faces.Angry:
                    // The brows fly up and the cut eyes open round
                    b.Group(x, -0.07f, false);
                    b.Oval(0f, 0f, 0.23f, 0.28f);
                    Brow(b, side, 0.2f, -0.07f, -12f);
                    return;
                default:
                    // A glowing ring round a small glowing pupil
                    b.Group(x, -0.05f, false);
                    b.Oval(0f, 0f, 0.24f, 0.34f);
                    b.DarkOval(0f, 0f, 0.17f, 0.27f);
                    b.Oval(0f, 0f, 0.07f, 0.09f, 2, 0f, 1.1f);
                    return;
            }
        }

        if (mood == FaceMood.Tired)
        {
            switch (face)
            {
                case Faces.Angry:
                {
                    // Still cross, but the eye's drooping: low and flat under the slanted cut
                    b.Group(x, -0.11f, true);
                    b.Oval(0f, 0f, 0.23f, 0.15f);
                    b.DarkBox(inner * 0.06f, 0.07f, 0.36f, 0.12f, -inner * 22f);
                    Brow(b, side, 0.06f, -0.11f, 22f);
                    return;
                }
                case Faces.Hearts:
                    // Small hearts, sagging
                    b.Group(x, -0.1f, true);
                    b.Heart(0.7f);
                    return;
                case Faces.Stars:
                    b.Group(x, -0.1f, true);
                    b.StarEye(0.65f);
                    return;
                default:
                    b.Group(x, -0.1f, true);
                    b.HalfLid();
                    return;
            }
        }

        NormalEye(b, face, side, x);
    }

    private static void NormalEye(Builder b, int face, float side, float x)
    {
        float inner = -side;
        switch (face)
        {
            case Faces.Happy:
                b.Group(x, -0.02f, true);
                b.Chevron();
                break;
            case Faces.Wink:
                if (side < 0f)
                {
                    b.Group(x, -0.06f, true);
                    b.Oval(0f, 0f, 0.2f, 0.3f);
                }
                else
                {
                    b.Group(x, -0.02f, true);
                    b.Chevron();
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
                b.Oval(0f, 0f, 0.12f, 0.13f);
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
        if (face == Faces.Angry)
        {
            b.MouthGroup();
            if (mood == FaceMood.Happy)
            {
                // A smirk up to one side
                b.Bar(0.02f, 0.01f, 0.045f, 0.16f, 78f);
            }
            else if (mood == FaceMood.Surprised) b.Oh();
            else if (mood == FaceMood.Win) b.Grin();
            else b.Frown(1.3f);
        }
        else if (face == Faces.Dots)
        {
            b.MouthGroup(-0.25f);
            if (mood == FaceMood.Hurt || mood == FaceMood.Surprised) b.Oh();
            else if (mood == FaceMood.Happy) b.Smile(1.2f);
            else if (mood == FaceMood.Win) b.Grin();
            else if (mood == FaceMood.CapLost) b.Frown();
            else b.Bar(0f, 0f, 0.035f, mood == FaceMood.Tired ? 0.1f : 0.14f, 90f);
        }
        else if (face == Faces.Happy && mood == FaceMood.Happy)
        {
            b.MouthGroup(-0.3f);
            b.Smile();
        }
        else if (mood == FaceMood.Surprised)
        {
            // Every other two-eyed face gasps
            b.MouthGroup(-0.33f);
            b.Oh();
        }
        else if (mood == FaceMood.Win)
        {
            b.MouthGroup(-0.31f);
            b.Grin();
        }
        else if (mood == FaceMood.CapLost)
        {
            b.MouthGroup(-0.33f);
            b.Frown();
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
                    b.Line(new Vector2(x0, y0), new Vector2(x0 + 0.16f, -y0), 0.055f);
                }
                break;
            case FaceMood.Happy:
            case FaceMood.Win:
                // An arch, like a smiling closed eye stretched across the face
                b.Group(0f, -0.04f, true);
                b.Line(new Vector2(-0.34f, -0.08f), new Vector2(-0.12f, 0.02f), 0.09f);
                b.Line(new Vector2(-0.12f, 0.02f), new Vector2(0.12f, 0.02f), 0.09f);
                b.Line(new Vector2(0.12f, 0.02f), new Vector2(0.34f, -0.08f), 0.09f);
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
        // A grin under the arch for a win, a frown under the dimmed bar for a lost cap
        if (mood == FaceMood.Win)
        {
            b.MouthGroup(-0.31f);
            b.Grin();
        }
        else if (mood == FaceMood.CapLost)
        {
            b.MouthGroup(-0.33f);
            b.Frown();
        }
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
                b.Bar(-.06f, 0f, .047f, .19f, -53f, 2);
                b.Bar(.06f, 0f, .047f, .19f, 53f, 2);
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
        if (mood == FaceMood.Win)
        {
            b.MouthGroup(-0.36f);
            b.Grin();
        }
        else if (mood == FaceMood.CapLost)
        {
            b.MouthGroup(-0.38f);
            b.Frown();
        }
    }

    // Sunglasses: glowing frames round dark lenses, a thick brow bar along their tops, a bridge,
    // short arms out to the sides and a glint on each lens. Knocked crooked with an "oh" when hurt,
    // a bigger glint and a grin when happy, slid down the nose with tired eyes peeking over the top
    // when tired, and an "oh" when surprised.
    private static void Shades(Builder b, FaceMood mood)
    {
        bool tired = mood == FaceMood.Tired;
        float y = tired ? -0.15f : -0.05f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            float tilt = mood == FaceMood.Hurt ? 12f : 0f;
            if (tired)
            {
                // Eyes peeking over the lowered frames
                b.Group(side * 0.25f, -0.02f, true, 0.6f);
                b.Bar(0f, 0f, 0.035f, 0.12f, 90f);
            }
            b.Group(side * 0.25f, y + (mood == FaceMood.Hurt ? side * 0.035f : 0f), false, 0.25f);
            b.Oval(0f, -0.02f, 0.32f, 0.22f, 0, tilt);
            b.Bar(0f, 0.07f, 0.06f, 0.34f, 90f + tilt);
            b.Add(SurfacePrint.Ellipse(0.25f, 0.15f), 0f, -0.03f, FaceInk.Dark, 1, tilt);
            // The glint: a long and a short streak across the lens's upper inner corner
            float glint = mood == FaceMood.Happy ? 1.3f : 1f;
            b.Bar(-0.04f * side, -0.01f, 0.025f, 0.08f * glint, -35f * side + tilt, 2);
            b.Bar(0.005f * side, -0.035f, 0.02f, 0.045f * glint, -35f * side + tilt, 2);
            // The arm, out to the side of the face
            b.Bar(side * 0.2f, 0.065f, 0.03f, 0.08f, 90f + tilt);
        }
        b.Group(0f, y + 0.05f, false, 0.25f);
        b.Bar(0f, 0f, 0.035f, 0.18f, 90f);
        switch (mood)
        {
            case FaceMood.Happy:
                b.MouthGroup();
                b.Smile(1.2f);
                break;
            case FaceMood.Hurt:
            case FaceMood.Surprised:
                b.MouthGroup();
                b.Oh();
                break;
        }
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
                float y = happy ? -.055f * Mathf.Abs(column) : mood == FaceMood.Focused ? .04f * column * side : 0f;
                if (mood == FaceMood.Hurt) y = column == 0 ? -.055f : .045f;
                float h = mood == FaceMood.Surprised ? .235f : happy || mood == FaceMood.Tired ? .055f : .128f;
                b.Box(column * .067f, y, .052f, h);
            }
        }
        b.Group(0f, -.164f, false, 0f);
        int ticks = mood == FaceMood.CapLost ? 1 : mood == FaceMood.Win ? 5 : 3;
        for (int i = -ticks; i <= ticks; i++) b.Box(i * .065f, 0f, .039f, .015f);
        int cursor = b.shapes.Count;
        b.Box(0f, .035f, .067f, .027f, 0f, 1);
        b.Animate(cursor, mood == FaceMood.Hurt ? FaceIdle.Jitter : FaceIdle.Sweep, ticks * .059f);
    }

    private static void Scanner(Builder b, FaceMood mood)
    {
        float y = mood == FaceMood.Tired ? -0.12f : -0.06f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            b.Group(side * 0.2f, y, false, 0.2f);
            b.Bar(0f, 0f, 0.045f, 0.34f, 90f);
            b.Oval(side * 0.17f, 0f, 0.06f, 0.11f);
        }
        // The light sweeps to and fro along the track all the time (less when tired or beaming)
        b.Group(0f, y, true, 2.2f);
        int light = b.shapes.Count;
        switch (mood)
        {
            case FaceMood.Hurt:
                // The light breaks up, its bits jumping about
                b.Box(-0.09f, 0.03f, 0.06f, 0.06f, 0f, 1);
                b.Box(0.03f, -0.03f, 0.09f, 0.05f, 0f, 1);
                b.Box(0.13f, 0.025f, 0.04f, 0.04f, 0f, 1);
                for (int k = light; k < b.shapes.Count; k++) b.Animate(k, FaceIdle.Jitter, 0.05f, k);
                break;
            case FaceMood.Happy:
                // A wide bright light, and a smile
                b.Oval(0f, 0f, 0.34f, 0.12f, 1);
                b.Animate(light, FaceIdle.Sweep, 0.06f);
                b.MouthGroup();
                b.Smile();
                break;
            case FaceMood.Tired:
                b.Oval(0f, 0f, 0.1f, 0.05f, 1);
                b.Animate(light, FaceIdle.Sweep, 0.1f);
                break;
            default:
                b.Oval(0f, 0f, 0.26f, 0.15f, 1);
                b.Animate(light, FaceIdle.Sweep, 0.17f);
                break;
        }
    }

    // Dizzy: spiral eyes, wound and always turning opposite ways (faster when hurt or happy, slower
    // when tired), over a wobbly mouth
    private static void Dizzy(Builder b, FaceMood mood)
    {
        float turns = mood == FaceMood.Hurt ? 0.9f : mood == FaceMood.Happy ? 0.6f : mood == FaceMood.Tired ? 0.15f : 0.4f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            int start = b.shapes.Count;
            switch (mood)
            {
                case FaceMood.Happy:
                    b.Group(side * EyeX, -0.02f, true);
                    b.Spiral(.145f, side);
                    break;
                case FaceMood.Tired:
                    b.Group(side * EyeX, -0.1f, true);
                    b.Spiral(0.09f, side);
                    break;
                default:
                    b.Group(side * EyeX, -0.06f, true);
                    b.Spiral(mood == FaceMood.Hurt ? 0.15f : 0.13f, side);
                    break;
            }
            b.Animate(start, FaceIdle.Spin, -side * turns, 0f, true);
        }
        b.MouthGroup(-0.3f);
        if (mood == FaceMood.Hurt) b.Oh();
        else if (mood == FaceMood.Happy) b.Smile(1.1f);
        else if (mood == FaceMood.Normal)
        {
            b.Line(new Vector2(-0.1f, 0f), new Vector2(-0.035f, 0.03f), 0.035f);
            b.Line(new Vector2(-0.035f, 0.03f), new Vector2(0.035f, -0.01f), 0.035f);
            b.Line(new Vector2(0.035f, -0.01f), new Vector2(0.1f, 0.02f), 0.035f);
        }
    }

    // A smirk: one eye open under a raised brow, the other half shut, and a mouth pulled up to
    // one side
    private static void Smirk(Builder b, FaceMood mood)
    {
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            bool raised = i == 0;
            switch (mood)
            {
                case FaceMood.Hurt:
                    b.Group(side * EyeX, -0.05f, false);
                    b.Squeeze(-side);
                    break;
                case FaceMood.Happy:
                    b.Group(side * EyeX, -0.02f, true);
                    b.Chevron(raised ? 1.1f : 0.9f);
                    break;
                case FaceMood.Tired:
                    b.Group(side * EyeX, -0.1f, true);
                    b.HalfLid();
                    break;
                default:
                    if (raised)
                    {
                        b.Group(side * EyeX, -0.06f, true);
                        b.Oval(0f, -0.02f, 0.2f, 0.28f);
                    }
                    else
                    {
                        b.Group(side * EyeX, -0.08f, true);
                        b.HalfLid();
                    }
                    break;
            }
        }
        // The raised brow, over the open eye; it sinks when tired
        b.Group(-EyeX, -0.06f, false, 0.6f);
        b.Bar(0f, mood == FaceMood.Tired ? 0.08f : 0.15f, 0.055f, 0.22f, mood == FaceMood.Tired ? 90f : 72f);
        b.MouthGroup();
        if (mood == FaceMood.Hurt) b.Frown();
        else if (mood == FaceMood.Tired) b.Bar(0f, 0f, 0.035f, 0.12f, 90f);
        else
        {
            b.Bar(0.03f, 0.01f, 0.045f, mood == FaceMood.Happy ? 0.2f : 0.15f, 72f);
            b.Bar(-0.06f, -0.015f, 0.045f, 0.07f, 90f);
        }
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
                case FaceMood.Happy: b.Chevron(0.9f); break;
                case FaceMood.Tired: b.HalfLid(0.16f); break;
                case FaceMood.Surprised:
                    b.Oval(0f, 0f, 0.17f, 0.18f);
                    b.DarkOval(0f, 0f, 0.07f, 0.08f);
                    break;
                default: b.Oval(0f, -0.015f, 0.16f, 0.09f); break;
            }
            // The unibrow: a thick slab over each eye, the two running into each other over the nose
            float lift = mood == FaceMood.Surprised ? 0.14f : mood == FaceMood.Happy || mood == FaceMood.Hurt ? 0.11f : mood == FaceMood.Tired ? 0.07f : 0.085f;
            float slant = mood == FaceMood.Surprised ? -6f : mood == FaceMood.Hurt ? -12f : mood == FaceMood.Tired ? 2f : 12f;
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
        const float px = 0.075f, step = 0.09f;
        for (int i = 0; i < 2; i++)
        {
            float side = i == 0 ? -1f : 1f;
            switch (mood)
            {
                case FaceMood.Hurt:
                    // Arrows pointing in to the middle: > <
                    b.Group(side * EyeX, -0.05f, false);
                    b.Box(side * step, step, px, px);
                    b.Box(0f, 0f, px, px);
                    b.Box(side * step, -step, px, px);
                    break;
                case FaceMood.Happy:
                    b.Group(side * EyeX, -0.03f, true);
                    b.Box(-step, -step * 0.5f, px, px);
                    b.Box(0f, step * 0.5f, px, px);
                    b.Box(step, -step * 0.5f, px, px);
                    break;
                case FaceMood.Tired:
                    b.Group(side * EyeX, -0.1f, true);
                    for (int k = -1; k <= 1; k++) b.Box(k * step, 0f, px, px * 0.6f);
                    break;
                default:
                    b.Group(side * EyeX, -0.06f, true);
                    for (int row = -1; row <= 1; row++)
                    {
                        for (int col = 0; col < 2; col++) b.Box((col - 0.5f) * step, row * step, px, px);
                    }
                    break;
            }
        }
        if (mood == FaceMood.Happy)
        {
            // A pixel grin
            b.MouthGroup(-0.3f);
            b.Box(-0.1f, 0.03f, 0.05f, 0.05f);
            for (int k = -1; k <= 1; k++) b.Box(k * 0.05f, -0.02f, 0.05f, 0.05f);
            b.Box(0.1f, 0.03f, 0.05f, 0.05f);
        }
    }

    // Glitch: eyes cut by dark scan lines, with a slice knocked sideways and a stray pixel off each.
    // Every so often it glitches: the eyes and their slices jump about and the stray pixels blink out.
    private static void Glitch(Builder b, FaceMood mood)
    {
        for (int i = 0; i < 2; i++) GlitchEye(b, mood, i == 0 ? -1f : 1f);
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
            case FaceMood.Happy:
                // A smiling eye with its ghost knocked to the side
                b.Group(side * EyeX, -0.02f, true);
                b.Chevron();
                b.Animate(b.shapes.Count - 2, FaceIdle.Jitter, 0.02f, side);
                b.Box(inner * 0.08f, 0.06f, 0.1f, 0.03f);
                b.Animate(b.shapes.Count - 1, FaceIdle.Jitter, 0.06f, side + 3f);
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
                b.Oval(0f, 0f, 0.2f, 0.3f);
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
        b.Box(0.05f, -0.07f, 0.04f, 0.04f);
        b.Box(-0.03f, 0.08f, 0.09f, 0.022f, -8f);
        b.Animate(socket, FaceIdle.Flicker, 1f, 7f);
        b.Animate(socket + 1, FaceIdle.Jitter, 0.05f, 9f);

        b.Group(0f, 0f, false, 0f);
        Vector2[] crack =
        {
            new Vector2(-0.46f, 0.1f), new Vector2(-0.36f, 0.03f), new Vector2(-0.29f, 0.07f),
            new Vector2(-0.2f, -0.08f), new Vector2(-0.15f, -0.25f), new Vector2(-0.05f, -0.3f),
        };
        for (int k = 1; k < crack.Length; k++) b.Line(crack[k - 1], crack[k], 0.018f);
        b.Line(crack[1], new Vector2(-0.42f, -0.04f), 0.013f);
        b.Line(crack[2], crack[3], 0.03f, 3, FaceInk.Dark);
        b.Line(crack[3], new Vector2(-0.17f, -0.19f), 0.03f, 3, FaceInk.Dark);
    }

    // A monocle: one plain eye, and a glowing ring round the other with a chain hanging from it; the
    // eye inside the ring reacts like the plain one
    private static void Monocle(Builder b, FaceMood mood)
    {
        // The plain eye
        switch (mood)
        {
            case FaceMood.Hurt:
                b.Group(-EyeX, -0.05f, false);
                b.Squeeze(1f);
                break;
            case FaceMood.Happy:
                b.Group(-EyeX, -0.02f, true);
                b.Chevron();
                break;
            case FaceMood.Tired:
                b.Group(-EyeX, -0.1f, true);
                b.HalfLid();
                break;
            default:
                b.Group(-EyeX, -0.06f, true);
                b.Oval(0f, 0f, 0.2f, 0.3f);
                break;
        }
        // The ring, with the eye inside it drawn over its dark middle
        b.Group(EyeX, -0.06f, false);
        b.Oval(0f, 0f, 0.36f, 0.36f);
        b.DarkOval(0f, 0f, 0.3f, 0.3f);
        switch (mood)
        {
            case FaceMood.Hurt:
                b.Line(new Vector2(-0.05f, 0f), new Vector2(0.05f, 0.06f), 0.05f, 2);
                b.Line(new Vector2(-0.05f, 0f), new Vector2(0.05f, -0.06f), 0.05f, 2);
                break;
            case FaceMood.Happy:
                b.Bar(-0.05f, -0.01f, 0.05f, 0.14f, -55f, 2);
                b.Bar(0.05f, -0.01f, 0.05f, 0.14f, 55f, 2);
                break;
            case FaceMood.Tired:
                b.Bar(0f, -0.03f, 0.05f, 0.16f, 90f, 2);
                break;
            default:
                b.Oval(0f, 0f, 0.13f, 0.2f, 2);
                break;
        }
        // The chain, hanging down and out from the ring
        b.Line(new Vector2(0.12f, -0.14f), new Vector2(0.17f, -0.22f), 0.022f);
        b.Line(new Vector2(0.17f, -0.22f), new Vector2(0.2f, -0.3f), 0.022f);
    }
}
