using UnityEngine;

// PlayerCap's hats, one builder per hat (Build picks it): primitives and generated meshes put
// together around the head. Local presentation only, like the rest of PlayerCap.
public partial class PlayerCap
{
    // How far up the head a hat sits above where its builder puts it, in head radii, so the low ones leave the eyes clear
    private static float Lift(int hat) => hat switch
    {
        Hats.BucketHat => 0.15f,
        Hats.Beanie or Hats.HardHat or Hats.EvacuationCap => 0.13f,
        Hats.NightmareCap => 0.11f,
        Hats.Cap or Hats.GoldenCap or Hats.BackwardsCap or Hats.PropellerBeanie or Hats.VikingHelmet or Hats.JesterHat or Hats.ArchiveCap => 0.09f,
        Hats.CowboyHat => 0.05f,
        _ => 0f
    };

    // The hat's parts, around the centre of a head of radius r (metres). +z is the way the head faces.
    private void Build(int hat, float r)
    {
        headRadius = r;
        printCount = 0;
        switch (hat)
        {
            case Hats.BackwardsCap: BuildCap(r, -1f); break;
            case Hats.Beanie: BuildBeanie(r); break;
            case Hats.BucketHat: BuildBucketHat(r); break;
            case Hats.HardHat: BuildHardHat(r); break;
            case Hats.PropellerBeanie: BuildPropellerBeanie(r); break;
            case Hats.TopHat: BuildTopHat(r); break;
            case Hats.VikingHelmet: BuildVikingHelmet(r); break;
            case Hats.Crown: BuildCrown(r); break;
            case Hats.Halo: BuildHalo(r); break;
            case Hats.Headset: BuildHeadset(r); break;
            case Hats.TrafficCone: BuildTrafficCone(r); break;
            case Hats.Toadstool: BuildToadstool(r); break;
            case Hats.Antenna: BuildAntenna(r); break;
            case Hats.Plunger: BuildPlunger(r); break;
            case Hats.CowboyHat: BuildCowboyHat(r); break;
            case Hats.Sombrero: BuildSombrero(r); break;
            case Hats.PirateHat: BuildPirateHat(r); break;
            case Hats.Fishbowl: BuildFishbowl(r); break;
            case Hats.WizardHat: BuildWizardHat(r); break;
            case Hats.DevilHorns: BuildDevilHorns(r); break;
            case Hats.GraduationCap: BuildGraduationCap(r); break;
            case Hats.MilitaryBeret: BuildMilitaryBeret(r); break;
            case Hats.BirthdayCake: BuildBirthdayCake(r); break;
            case Hats.Siren: BuildSiren(r); break;
            case Hats.RadarDish: BuildRadarDish(r); break;
            case Hats.JesterHat: BuildJesterHat(r); break;
            case Hats.PlasmaGlobe: BuildPlasmaGlobe(r); break;
            case Hats.Ufo: BuildUfo(r); break;
            case Hats.Atom: BuildAtom(r); break;
            case Hats.Shark: BuildShark(r); break;
            case Hats.SolarSystem: BuildSolarSystem(r); break;
            case Hats.AstronautHelmet: BuildAstronautHelmet(r); break;
            case Hats.Samurai: BuildSamurai(r); break;
            case Hats.PartyHat: BuildPartyHat(r); break;
            case Hats.KnightHelm: BuildKnightHelm(r); break;
            case Hats.RubberDuck: BuildRubberDuck(r); break;
            case Hats.StormCloud: BuildStormCloud(r); break;
            case Hats.GoldenCap: BuildGoldenCap(r); break;
            case Hats.PatientZeroCrown: BuildPatientZeroCrown(r); break;
            case Hats.ArchiveCap: BuildArchivist(r); break;
            case Hats.EvacuationCap: BuildEvacuationCommander(r); break;
            case Hats.NightmareCap: BuildNightmareSentinel(r); break;
            case Hats.VikingStriker: BuildVikingStriker(r); break;
            default: BuildCap(r, 1f); break;
        }
    }

    private void BuildSolarSystem(float r)
    {
        Vector3 centre = Vector3.up * (1.58f * r);
        Transform system = Pivot("Ecliptic", centre, new Vector3(12f, 0f, -9f));
        surface = Surface.Glow;
        Primitive("Sun", PrimitiveType.Sphere, Shade.Gold, Vector3.zero, Vector3.one * (.57f * r), Vector3.zero, false, system);
        for (int i = 0; i < 3; i++)
        {
            float radius = (.47f + i * .24f) * r;
            Transform path = Pivot("Orbit", Vector3.zero, new Vector3(i * -6f, 0f, i * 4f), system);
            surface = Surface.Metal;
            Generated("Orbital line", Torus(.013f), Shade.Steel, Vector3.zero, Vector3.one * radius, Vector3.zero, false, path);
            Transform spin = Pivot("Revolution", Vector3.zero, new Vector3(0f, 125f * i, 0f), path);
            HatMotion.Add(spin.gameObject, HatMotion.Kind.Spin, Vector3.up, 85f - i * 28f);
            surface = Surface.Plastic;
            Primitive("Planet", PrimitiveType.Sphere, i == 0 ? Shade.Ember : i == 1 ? Shade.Main : Shade.Cream,
                Vector3.right * radius, Vector3.one * ((.15f + .045f * i) * r), Vector3.zero, false, spin);
        }
        StillBox(centre, new Vector3(1.85f, .61f, 1.85f) * r);
    }

    // An astronaut's helmet: a shell in the player's colour over the head with a light trim round
    // its rim, tinted glass with a polished seal in its opening, a gold sun visor raised up over the
    // forehead, a metal ring round the neck, a round ear piece each side (a lamp on one, a short antenna with a blinking tip on the other)
    private void BuildAstronautHelmet(float r)
    {
        surface = Surface.Plastic;
        Mesh helmet = SculptedShell("EVA Shell", (a, t) =>
        {
            float latitude = Mathf.Lerp(OpeningLatitude(a), Mathf.PI * 0.5f, t);
            float radius = 1.16f * Mathf.Cos(latitude);
            return new Vector3(radius * Mathf.Sin(a), 1.2f * Mathf.Sin(latitude), radius * Mathf.Cos(a));
        });
        Generated("Open Face Shell", helmet, Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, true);
        Primitive("Life Support Pack", PrimitiveType.Cube, Shade.Main, new Vector3(0f, -0.16f * r, -1.06f * r),
            new Vector3(0.78f * r, 0.62f * r, 0.28f * r), new Vector3(-10f, 0f, 0f), false);
        for (int vent = -1; vent <= 1; vent++)
            Primitive("Exhaust Slot", PrimitiveType.Cube, Shade.Charcoal, new Vector3(0f, (-0.16f + vent * 0.11f) * r, (-1.205f - vent * 0.02f) * r),
                new Vector3(0.56f * r, 0.04f * r, 0.035f * r), new Vector3(-10f, 0f, 0f), false);
        // A tinted visor filling the helmet's opening down to the neck ring, and a polished seal round the opening
        surface = Surface.Glass;
        Generated("Tinted Visor", SculptedShell("EVA Visor", (a, t) =>
        {
            float down = Mathf.Min(1f, t / 0.875f), closing = Mathf.InverseLerp(0.875f, 1f, t);
            float latitude = Mathf.Lerp(OpeningLatitude(a), -0.6f, down), radius = 1.175f * Mathf.Cos(latitude) * (1f - closing);
            return new Vector3(-radius * Mathf.Sin(a), 1.2f * Mathf.Sin(latitude), radius * Mathf.Cos(a));
        }), Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        surface = Surface.Metal;
        Generated("Polished Visor Seal", Tube("EVA Visor Seal", a =>
        {
            float latitude = OpeningLatitude(a), radius = 1.165f * Mathf.Cos(latitude);
            return new Vector3(radius * Mathf.Sin(a), 1.2f * Mathf.Sin(latitude), radius * Mathf.Cos(a));
        }, 0.035f), Shade.Steel, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        // Fit a raised sun shield to the forehead. The shell stays continuous around the ears,
        // and the drone's own face screen remains visible through the glass.
        surface = Surface.Metal;
        Vector3 shell = new Vector3(1.16f, 1.2f, 1.16f) * r;
        SurfacePrint.Map brow = OnEllipsoid(Vector3.zero, shell, new Vector3(0f, 0.92f, 0.66f));
        Print("Sun Shield", Shade.Gold, brow, SurfacePrint.Ellipse(1.82f, 0.67f));
        Generated("Neck Ring", Torus(0.2f), Shade.Dark, new Vector3(0f, -0.78f * r, 0f), Vector3.one * (0.8f * r), Vector3.zero, false);
        Generated("Neck Trim", Torus(0.08f), Shade.Light, new Vector3(0f, -0.68f * r, 0f), Vector3.one * (0.86f * r), Vector3.zero, false);
        for (int side = -1; side <= 1; side += 2)
        {
            surface = Surface.Plastic;
            Primitive("Ear Piece", PrimitiveType.Cylinder, Shade.Light, new Vector3(1.16f * side * r, 0.05f * r, 0f), new Vector3(0.39f * r, 0.08f * r, 0.39f * r), new Vector3(0f, 0f, 90f), true);
            Primitive("Ear Ring", PrimitiveType.Cylinder, Shade.Dark, new Vector3(1.24f * side * r, 0.05f * r, 0f), new Vector3(0.3f * r, 0.04f * r, 0.3f * r), new Vector3(0f, 0f, 90f), false);
        }
        surface = Surface.Metal;
        Primitive("Lamp", PrimitiveType.Cylinder, Shade.Dark, new Vector3(1.12f * r, 0.32f * r, 0.12f * r), new Vector3(0.14f * r, 0.08f * r, 0.14f * r), new Vector3(90f, 0f, 0f), false);
        surface = Surface.Glow;
        Renderer lens = Primitive("Lamp Lens", PrimitiveType.Sphere, Shade.Light, new Vector3(1.12f * r, 0.32f * r, 0.2f * r), new Vector3(0.11f * r, 0.11f * r, 0.04f * r), Vector3.zero, false);
        HatMotion.Add(lens.gameObject, HatMotion.Kind.Flicker, Vector3.up, 3f, 0.04f);
        surface = Surface.Metal;
        Primitive("Antenna", PrimitiveType.Cylinder, Shade.Dark, new Vector3(-1.14f * r, 0.5f * r, -0.05f * r), new Vector3(0.025f * r, 0.32f * r, 0.025f * r), new Vector3(0f, 0f, 12f), false);
        surface = Surface.Glow;
        Renderer tip = Primitive("Antenna Tip", PrimitiveType.Sphere, Shade.Light, new Vector3(-1.27f * r, 0.81f * r, -0.05f * r), Vector3.one * (0.07f * r), Vector3.zero, false);
        HatMotion.Add(tip.gameObject, HatMotion.Kind.Blink, Vector3.up, 0.9f, 0.25f);
    }

    // The edge of the astronaut helmet's shell, a radians round from the front: high over the face, low behind
    private static float OpeningLatitude(float a) => Mathf.Lerp(-0.55f, 0.31f, Mathf.SmoothStep(0f, 1f, (Mathf.Cos(a) + 0.15f) / 0.9f));

    // A whole shark with the drone's face in its open jaws: a coloured back running into a wagging
    // tail, a white belly and lower jaw under the chin, red gums with teeth above and below, small
    // black eyes and gills each side, and fins on top and at the sides
    private void BuildShark(float r)
    {
        surface = Surface.Felt;
        Generated("Back", SculptedShell("Shark Back", (a, t) => SharkSkin(a, Mathf.Lerp(SharkJaw(a, true), Mathf.PI * 0.5f, t))), Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, true);
        // Mirrored round, as it's built downwards
        Generated("Belly", SculptedShell("Shark Belly", (a, t) => SharkSkin(-a, Mathf.Lerp(SharkJaw(-a, false), -Mathf.PI * 0.5f, t))), Shade.White, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        surface = Surface.Satin;
        Generated("Gums", Tube("Shark Gums", turn =>
        {
            // Round the mouth: along the upper jaw, then back along the lower one
            float a = SharkMouth * Mathf.Cos(turn);
            return SharkSkin(a, SharkJaw(a, Mathf.Sin(turn) > 0f)) * 0.995f;
        }, 0.05f), Shade.Ember, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        surface = Surface.Plastic;
        Generated("Teeth", SharkTeeth(), Shade.White, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        Mesh fin = SculptedShell("Shark Fin", (a, t) =>
            new Vector3(0.08f * (1f - t) * Mathf.Sin(a), 0.72f * t, 0.42f * (1f - t) * Mathf.Cos(a) - 0.5f * t * t));
        for (int side = -1; side <= 1; side += 2)
        {
            surface = Surface.Plastic;
            Vector3 eye = SharkSkin(side * 0.82f, 0.62f) * r;
            Primitive("Eye", PrimitiveType.Sphere, Shade.Charcoal, eye, new Vector3(0.24f, 0.24f, 0.24f) * r, Vector3.zero, false);
            Primitive("Eye Glint", PrimitiveType.Sphere, Shade.White, eye + new Vector3(side * 0.07f, 0.06f, 0.075f) * r, Vector3.one * (0.06f * r), Vector3.zero, false);
            surface = Surface.Felt;
            for (int gill = 0; gill < 4; gill++)
            {
                Vector3 at = SharkSkin(side * (1.5f + 0.15f * gill), 0.12f);
                Primitive("Gill", PrimitiveType.Sphere, Shade.Dark, at * r, new Vector3(0.05f, 0.4f - 0.04f * gill, 0.055f) * r, new Vector3(-16f, 0f, 0f), false);
            }
            Generated("Side Fin", fin, Shade.Main, new Vector3(side * 1.02f, -0.22f, -0.35f) * r, new Vector3(1f, 1.15f, 1f) * r, new Vector3(0f, 0f, -side * 112f), false);
        }
        Generated("Dorsal Fin", fin, Shade.Main, new Vector3(0f, 1.0f, -0.2f) * r, new Vector3(1f, 1.05f, 1.1f) * r, Vector3.zero, true);
        Transform tail = Pivot("Tail", new Vector3(0f, 0.1f, -1.55f) * r);
        if (!solid) HatMotion.Add(tail.gameObject, HatMotion.Kind.Sweep, Vector3.up, 0.7f, 16f);
        Generated("Tail Root", SculptedShell("Shark Tail", (a, t) =>
        {
            float width = 0.34f * Mathf.Sqrt(1f - t) * (1f - 0.55f * t);
            return new Vector3(0.8f * width * Mathf.Sin(a), 1.1f * width * Mathf.Cos(a), -0.8f * t);
        }), Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, false, tail);
        Generated("Tail Fin", fin, Shade.Main, new Vector3(0f, 0.02f, -0.6f) * r, new Vector3(0.8f, 1.05f, 0.55f) * r, new Vector3(-28f, 0f, 0f), false, tail);
        Generated("Tail Fin", fin, Shade.Main, new Vector3(0f, -0.02f, -0.6f) * r, new Vector3(0.8f, 0.7f, 0.55f) * r, new Vector3(-28f, 0f, 180f), false, tail);
    }

    // How far round from the front the shark's mouth reaches, in radians
    private const float SharkMouth = 1.22f;

    // The latitude its upper or lower jaw reaches, a radians round from the front; behind the mouth, the line between back and belly
    private static float SharkJaw(float a, bool upper)
    {
        a = Mathf.Repeat(a + Mathf.PI, 2f * Mathf.PI) - Mathf.PI;
        float open = Mathf.Sqrt(Mathf.Max(0f, 1f - a * a / (SharkMouth * SharkMouth)));
        return -0.17f + (upper ? 0.55f : -0.5f) * open;
    }

    // A point on the shark's skin in head radii: a radians round from the front, at a latitude. A
    // ball round the head, drawn out into a snout in front and narrowing towards the tail behind.
    private static Vector3 SharkSkin(float a, float latitude)
    {
        float front = Mathf.Max(0f, Mathf.Cos(a)), back = Mathf.Max(0f, -Mathf.Cos(a)), level = Mathf.Cos(latitude);
        float snout = latitude > 0f ? 0.72f * front * front * front * Mathf.Pow(level, 5f) : 0.2f * front * front * level;
        float rear = 0.62f * back * back * level * level;
        return new Vector3(1.13f * level * Mathf.Sin(a) * (1f - 0.12f * front), (latitude > 0f ? 1.17f : 0.88f) * Mathf.Sin(latitude) + 0.12f * snout * Mathf.Max(0f, latitude) + 0.12f * rear,
            1.13f * level * Mathf.Cos(a) + snout - rear);
    }

    // A samurai's helmet: a ridged bowl with a small peak, a neck guard of three flaring rows with
    // gold edges round the back and sides, turned-back ear plates, and a golden crescent on the brow
    private void BuildSamurai(float r)
    {
        surface = Surface.Metal;
        Crown(new Vector3(1.1f, 1.12f, 1.1f) * r);
        Seams(r, 1.1f, 6, Shade.Dark, 1.12f / 1.1f, 0.035f, 15f);
        Primitive("Top Ring", PrimitiveType.Cylinder, Shade.Gold, new Vector3(0f, 1.13f, 0f) * r, new Vector3(0.32f, 0.03f, 0.32f) * r, Vector3.zero, false);
        Primitive("Top Knob", PrimitiveType.Sphere, Shade.Gold, new Vector3(0f, 1.18f, 0f) * r, new Vector3(0.17f, 0.14f, 0.17f) * r, Vector3.zero, false);
        Generated("Peak", BrimMesh(new BrimShape { innerX = 0.95f, innerZ = 0.95f, outerX = 1.15f, outerZ = 1.42f, sideCurl = 0f, frontCurl = -0.05f, power = 2f, thickness = 0.05f }),
            Shade.Dark, new Vector3(0f, 0.3f, 0f) * r, Vector3.one * r, Vector3.zero, true);
        Generated("Rim", Torus(0.07f), Shade.Gold, new Vector3(0f, 0.33f, 0f) * r, Vector3.one * (1.09f * r), Vector3.zero, false);
        for (int row = 0; row < 3; row++)
        {
            float top = 0.3f - 0.22f * row, inner = 1.1f + 0.09f * row;
            Generated("Neck Guard", NeckGuard(top, inner, 0f, 1f), row == 1 ? Shade.Dark : Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, row == 2);
            Generated("Neck Guard Edge", NeckGuard(top, inner + 0.012f, 0.86f, 1.04f), Shade.Gold, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        }
        for (int side = -1; side <= 1; side += 2)
        {
            float s = side;
            Primitive("Ear Plate", PrimitiveType.Cylinder, Shade.Main, new Vector3(side * 1.19f, 0.3f, 0.52f) * r, new Vector3(0.46f, 0.025f, 0.46f) * r, new Vector3(90f, side * 35f, 0f), false);
            Primitive("Ear Plate Crest", PrimitiveType.Cylinder, Shade.Gold, new Vector3(side * 1.205f, 0.3f, 0.54f) * r, new Vector3(0.24f, 0.03f, 0.24f) * r, new Vector3(90f, side * 35f, 0f), false);
            // Half the crescent: a flat blade sweeping out and up to a point
            Generated("Crescent", SculptedShell("Samurai Crescent " + side, (a, t) =>
            {
                float turn = 2.05f * t, wide = 0.15f * (1f - t * t);
                Vector3 outward = new Vector3(s * Mathf.Sin(turn), -Mathf.Cos(turn), 0f);
                return outward * (0.66f + wide * Mathf.Cos(a)) + new Vector3(0f, 0.66f, 0.035f * (1f - t) * Mathf.Sin(a) * s);
            }), Shade.Gold, new Vector3(0f, 0.62f, 1.12f) * r, Vector3.one * r, new Vector3(-8f, 0f, 0f), false);
        }
        Primitive("Crest", PrimitiveType.Cylinder, Shade.Gold, new Vector3(0f, 0.62f, 1.1f) * r, new Vector3(0.38f, 0.06f, 0.38f) * r, new Vector3(82f, 0f, 0f), false);
        Primitive("Crest Sun", PrimitiveType.Cylinder, Shade.Ember, new Vector3(0f, 0.625f, 1.13f) * r, new Vector3(0.24f, 0.06f, 0.24f) * r, new Vector3(82f, 0f, 0f), false);
    }

    // A party hat: a striped cone worn at a jaunty angle, with confetti dots that twinkle and a
    // fluffy pom-pom on its point that bounces as the player moves
    private void BuildPartyHat(float r)
    {
        const float radius = 0.56f, height = 1.3f;
        Transform hat = Pivot("Tilt", new Vector3(0.16f * r, 0.74f * r, 0f), new Vector3(0f, 0f, -14f));
        surface = Surface.Plastic;
        Generated("Cone", Frustum(0.04f, true), Shade.Main, Vector3.zero, new Vector3(radius * r, height * r, radius * r), Vector3.zero, true, hat);
        for (int i = 0; i < 3; i++)
        {
            float from = (0.08f + 0.27f * i) * height * r;
            Stripe("Stripe", Shade.Light, 0f, radius * r, 0.04f, height * r, from, from + 0.09f * height * r, 1f, hat);
        }
        Generated("Edge", Torus(0.08f), Shade.Dark, new Vector3(0f, 0.01f * r, 0f), Vector3.one * (radius * 1.02f * r), Vector3.zero, false, hat);
        // Matte confetti between the stripes, round the cone
        surface = Surface.Satin;
        for (int i = 0; i < 6; i++)
        {
            float h = (0.2f + 0.27f * (i % 3)) * height;
            float a = (i * 137f + 20f) * Mathf.Deg2Rad;
            float at = radius * (1f - 0.96f * h / height) * 1.03f;
            Primitive("Confetti", PrimitiveType.Sphere, i % 2 == 0 ? Shade.Light : Shade.Dark, new Vector3(Mathf.Cos(a) * at * r, h * r, Mathf.Sin(a) * at * r), new Vector3(0.07f * r, 0.07f * r, 0.03f * r), new Vector3(0f, -a * Mathf.Rad2Deg + 90f, 0f), false, hat);
        }
        surface = Surface.Knit;
        Transform pom = Pivot("Pom-pom", new Vector3(0f, height * r, 0f), Vector3.zero, hat);
        HatDangle.Add(pom.gameObject, Vector3.up, 0.15f * r, 600f, 0.15f, 6f);
        Primitive("Pom", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, 0.12f * r, 0f), Vector3.one * (0.3f * r), Vector3.zero, false, pom);
        for (int i = 0; i < 8; i++)
        {
            Primitive("Tuft", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, 0.12f * r, 0f) + Fibonacci(i, 8) * (0.12f * r), Vector3.one * (0.14f * r), Vector3.zero, false, pom);
        }
        StillBox(new Vector3(0.3f * r, 1.5f * r, 0f), new Vector3(0.4f * r, 0.4f * r, 0.4f * r));
    }

    // A knight's close helmet (an armet) in the player's colour: a rounded skull with a raised comb,
    // coming down over the cheeks and the back of the neck and open over the face screen; a pointed
    // visor raised up off the forehead on side hinges, with a lifting peg; a two-lame bevor guarding
    // the chin with breathing holes; and a riveted gorget round the neck
    private void BuildKnightHelm(float r)
    {
        surface = Surface.Metal;
        // The face opening's rim: just above the face screen at the front, down to the neck at the sides and back
        Mesh skull = SculptedShell("Armet Skull", (a, t) =>
        {
            float front = Mathf.Max(0f, Mathf.Cos(a));
            float rim = Mathf.Lerp(-0.72f, 0.42f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.1f, 0.6f, front)));
            float y = Mathf.Lerp(rim, 1.22f, t);
            float above = Mathf.Max(0f, y - 0.1f) / 1.12f;
            float radius = 1.1f * Mathf.Sqrt(Mathf.Max(0f, 1f - above * above)) * (1f - 0.06f * Mathf.Max(0f, -0.2f - y));
            return new Vector3(radius * Mathf.Sin(a), y, radius * Mathf.Cos(a));
        });
        Generated("Skull", skull, Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, true);
        Primitive("Comb", PrimitiveType.Sphere, Shade.Main, new Vector3(0f, 1.02f * r, -0.05f * r), new Vector3(0.08f * r, 0.5f * r, 1.7f * r), Vector3.zero, false);
        // A rolled edge round the face opening's brow
        Generated("Brow Roll", Torus(0.06f, 110f), Shade.Light, new Vector3(0f, 0.4f * r, 0f), Vector3.one * (1.08f * r), new Vector3(0f, -35f, 0f), false);

        // The visor, raised: a pointed beak swung up on hinges at the temples
        Mesh visorShape = SculptedShell("Armet Visor", (a, t) =>
        {
            float ring = Mathf.Pow(Mathf.Max(0f, 1f - Mathf.Pow(t, 1.8f)), 0.6f);
            // A keel along the top, so the visor comes to a ridge and a point
            float keel = 0.1f * t * Mathf.Pow(Mathf.Max(0f, Mathf.Cos(a)), 6f);
            // A plate, not a tube: the underside is nearly flat
            float rise = Mathf.Cos(a) > 0f ? 0.36f * Mathf.Cos(a) : 0.04f * Mathf.Cos(a);
            return new Vector3(1.15f * ring * Mathf.Sin(a), (rise + keel) * ring - 0.12f * t * t, 1.55f * t);
        });
        Transform visor = Pivot("Visor Hinge", new Vector3(0f, 0.26f * r, 0.02f * r), new Vector3(-38f, 0f, 0f));
        Generated("Visor", visorShape, Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, false, visor);
        Generated("Visor Edge", Torus(0.05f, 180f), Shade.Light, new Vector3(0f, -0.04f * r, 0f), new Vector3(1.15f * r, 0.6f * r, 1.5f * r), Vector3.zero, false, visor);
        Primitive("Lifting Peg", PrimitiveType.Cylinder, Shade.Light, new Vector3(-0.86f * r, -0.04f * r, 0.9f * r), new Vector3(0.06f * r, 0.08f * r, 0.06f * r), new Vector3(0f, 0f, 90f), false, visor);
        for (int side = -1; side <= 1; side += 2)
        {
            Primitive("Hinge", PrimitiveType.Sphere, Shade.Light, new Vector3(1.15f * side * r, 0.26f * r, 0.02f * r), Vector3.one * (0.13f * r), Vector3.zero, false);
            Primitive("Hinge Rivet", PrimitiveType.Sphere, Shade.Dark, new Vector3(1.2f * side * r, 0.26f * r, 0.02f * r), Vector3.one * (0.06f * r), Vector3.zero, false);
        }

        // The bevor under the face screen: two overlapping lames, the upper one pierced with breaths
        Generated("Bevor", Torus(0.2f, 220f), Shade.Main, new Vector3(0f, -0.66f * r, 0f), new Vector3(1.0f * r, 1.4f * r, 1.03f * r), new Vector3(0f, 20f, 0f), false);
        Generated("Lower Lame", Torus(0.2f, 240f), Shade.Main, new Vector3(0f, -0.84f * r, 0f), new Vector3(0.9f * r, 1.2f * r, 0.93f * r), new Vector3(0f, 30f, 0f), false);
        for (int row = 0; row < 2; row++)
        {
            for (int i = 0; i < 5 - row; i++)
            {
                float a = (70f + row * 5f + 10f * i) * Mathf.Deg2Rad;
                Vector3 n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Primitive("Breath", PrimitiveType.Sphere, Shade.Dark, n * (1.12f * r) + Vector3.up * ((-0.62f - 0.08f * row) * r), new Vector3(0.05f * r, 0.05f * r, 0.02f * r), Quaternion.LookRotation(n).eulerAngles, false);
            }
        }
        Primitive("Bevor Hook", PrimitiveType.Cube, Shade.Light, new Vector3(-0.72f * r, -0.5f * r, 0.84f * r), new Vector3(0.05f * r, 0.12f * r, 0.05f * r), new Vector3(0f, -40f, 0f), false);

        // The gorget round the neck, with a roped edge and rivets
        Generated("Gorget", Torus(0.22f), Shade.Main, new Vector3(0f, -0.98f * r, 0f), Vector3.one * (0.86f * r), Vector3.zero, false);
        Generated("Gorget Rope", Torus(0.07f), Shade.Light, new Vector3(0f, -1.06f * r, 0f), Vector3.one * (0.92f * r), Vector3.zero, false);
        for (int i = 0; i < 12; i++)
        {
            float a = i * 30f * Mathf.Deg2Rad;
            Primitive("Rivet", PrimitiveType.Sphere, Shade.Light, new Vector3(Mathf.Cos(a) * 0.95f * r, -0.98f * r, Mathf.Sin(a) * 0.95f * r), Vector3.one * (0.05f * r), Vector3.zero, false);
        }
    }

    // A rubber duck in a striped swim ring on top of the head, tipping about as the player moves.
    // The duck is always yellow; the ring is in the player's colour.
    private void BuildRubberDuck(float r)
    {
        surface = Surface.Plastic;
        Transform duck = Pivot("Duck", new Vector3(0f, 0.86f, 0f) * r);
        if (!solid) HatDangle.Add(duck.gameObject, Vector3.up, 0.9f * r, 700f, 0f, 6f);
        Generated("Swim Ring", Torus(0.52f), Shade.Main, new Vector3(0f, 0.16f, 0f) * r, new Vector3(0.78f, 0.86f, 0.78f) * r, Vector3.zero, true, duck);
        for (int i = 0; i < 6; i++)
            Generated("Ring Stripe", Frustum(1f, false), Shade.White, Quaternion.Euler(0f, 30f + 60f * i, 0f) * new Vector3(-0.13f, 0.16f, 0.775f) * r, new Vector3(0.222f, 0.26f, 0.222f) * r, (Quaternion.Euler(0f, 30f + 60f * i, 0f) * Quaternion.Euler(0f, 0f, -90f)).eulerAngles, false, duck);
        Generated("Body", SculptedShell("Duck Body", (a, t) =>
        {
            float latitude = Mathf.Lerp(-0.9f, Mathf.PI * 0.5f, t), level = Mathf.Cos(latitude), back = Mathf.Max(0f, -Mathf.Cos(a));
            return new Vector3(0.62f * level * Mathf.Sin(a), 0.42f * Mathf.Sin(latitude) + 0.4f * back * back * level * level, 0.8f * level * Mathf.Cos(a));
        }), Shade.Gold, new Vector3(0f, 0.42f, -0.04f) * r, Vector3.one * r, Vector3.zero, true, duck);
        Primitive("Duck Head", PrimitiveType.Sphere, Shade.Gold, new Vector3(0f, 1.03f, 0.3f) * r, new Vector3(0.8f, 0.76f, 0.78f) * r, Vector3.zero, true, duck);
        Primitive("Upper Beak", PrimitiveType.Sphere, Shade.Ochre, new Vector3(0f, 1.0f, 0.73f) * r, new Vector3(0.4f, 0.12f, 0.4f) * r, new Vector3(-12f, 0f, 0f), false, duck);
        Primitive("Lower Beak", PrimitiveType.Sphere, Shade.Ochre, new Vector3(0f, 0.92f, 0.69f) * r, new Vector3(0.3f, 0.09f, 0.3f) * r, new Vector3(8f, 0f, 0f), false, duck);
        for (int side = -1; side <= 1; side += 2)
        {
            Primitive("Eye", PrimitiveType.Sphere, Shade.Charcoal, new Vector3(side * 0.22f, 1.16f, 0.6f) * r, new Vector3(0.13f, 0.18f, 0.09f) * r, new Vector3(0f, side * 25f, 0f), false, duck);
            Primitive("Eye Glint", PrimitiveType.Sphere, Shade.White, new Vector3(side * 0.225f, 1.2f, 0.642f) * r, Vector3.one * (0.05f * r), Vector3.zero, false, duck);
            Primitive("Wing", PrimitiveType.Sphere, Shade.Gold, new Vector3(side * 0.6f, 0.56f, -0.14f) * r, new Vector3(0.18f, 0.36f, 0.66f) * r, new Vector3(14f, side * 8f, side * 10f), false, duck);
        }
    }

    // A little storm cloud floating over the head, dark underneath, with flashing bolts of lightning
    // and rain falling on the drone
    private void BuildStormCloud(float r)
    {
        Transform cloud = Pivot("Cloud", new Vector3(0f, 1.72f, 0f) * r);
        if (!solid) HatMotion.Add(cloud.gameObject, HatMotion.Kind.Bob, Vector3.up, 0.35f, 0.05f * r);
        surface = Surface.Knit;
        // Each puff: where it is, and how wide
        Vector4[] puffs =
        {
            new Vector4(0f, 0.02f, 0f, 1.0f), new Vector4(0.52f, -0.02f, 0.05f, 0.76f), new Vector4(-0.55f, 0f, 0f, 0.8f), new Vector4(0.24f, 0.32f, -0.05f, 0.76f), new Vector4(-0.26f, 0.26f, 0.08f, 0.68f),
            new Vector4(0.95f, -0.08f, 0f, 0.46f), new Vector4(-0.97f, -0.08f, 0.05f, 0.48f), new Vector4(0.16f, 0f, 0.38f, 0.64f), new Vector4(-0.2f, 0f, -0.4f, 0.64f)
        };
        for (int i = 0; i < puffs.Length; i++)
        {
            Vector4 puff = puffs[i];
            Primitive("Puff", PrimitiveType.Sphere, Shade.Main, new Vector3(puff.x, puff.y, puff.z) * r, new Vector3(puff.w, puff.w * 0.82f, puff.w) * r, Vector3.zero, i == 0, cloud);
        }
        for (int i = -1; i <= 1; i++)
            Primitive("Dark Underside", PrimitiveType.Sphere, Shade.Dark, new Vector3(0.52f * i, -0.17f, 0.06f) * r, new Vector3(0.84f, 0.42f, 0.66f) * r, Vector3.zero, false, cloud);
        surface = Surface.Glow;
        glowBoost = 1.4f;
        Mesh bolt = LightningBolt();
        for (int i = 0; i < 3; i++)
        {
            Vector3 at = i == 0 ? new Vector3(0.44f, -0.3f, 0.3f) : i == 1 ? new Vector3(-0.52f, -0.28f, 0.16f) : new Vector3(0.05f, -0.28f, -0.3f);
            Renderer flash = Generated("Lightning", bolt, Shade.Gold, at * r, Vector3.one * ((i == 0 ? 0.62f : 0.48f) * r), new Vector3(0f, i == 2 ? 180f : 0f, 0f), false, cloud);
            HatMotion.Add(flash.gameObject, HatMotion.Kind.Flicker, Vector3.up, 5f + i, 0.35f);
        }
        glowBoost = 1f;
        if (solid) return;
        surface = Surface.Plastic;
        for (int i = 0; i < 8; i++)
        {
            Renderer drop = Primitive("Raindrop", PrimitiveType.Sphere, Shade.Light, new Vector3(Mathf.Sin(i * 2.4f) * (0.35f + 0.08f * i), -0.34f, Mathf.Cos(i * 2.4f) * (0.2f + 0.05f * i)) * r, new Vector3(0.055f, 0.16f, 0.055f) * r, Vector3.zero, false, cloud);
            HatMotion.Add(drop.gameObject, HatMotion.Kind.Rise, Vector3.down, 1.1f + 0.13f * (i % 3), 0.5f * r);
        }
    }

    // The Golden Cap uses polished gold throughout, with glints across the crown.
    private void BuildGoldenCap(float r)
    {
        BuildSportCap(r, 1f, true);
        // A travelling gleam across the metallic crown, plus four-point logo sparkles.
        Transform orbit = Pivot("Crown Gleam", Vector3.zero);
        HatMotion.Add(orbit.gameObject, HatMotion.Kind.Spin, Vector3.up, 22f);
        surface = Surface.Glow;
        glowBoost = 0.42f;
        Vector3 radii = new Vector3(1.1f * r, 1.08f * r, 1.1f * r);
        Vector3[] directions = { new Vector3(0.5f, 0.75f, 0.35f), new Vector3(-0.6f, 0.6f, -0.3f), new Vector3(0.1f, 0.88f, -0.4f) };
        float phase = Random.value;
        for (int i = 0; i < directions.Length; i++)
        {
            Renderer glint = Print("Golden Spark", Shade.Gold, OnEllipsoid(Vector3.zero, radii * 1.012f, directions[i]), SurfacePrint.Star(4, 0.10f, 0.026f), 0, orbit);
            HatMotion.Add(glint.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.42f, 0.23f, phase + i / 3f);
        }
    }

    // The Viking Striker: long blond hair slicked straight back in strands from a high hairline, shaved
    // sides in pale stubble, and a tie in the player's colour at the back of the crown with a short loose tail, which is a
    // chain of HatDangle links, so it swings as the drone moves.
    private void BuildVikingStriker(float r)
    {
        // How high up the head each layer starts, a radians round from the front
        float Edge(float a, float front, float side, float back)
        {
            float c = Mathf.Cos(a);
            return Mathf.Lerp(side, c > 0f ? front : back, c * c);
        }
        Vector3 On(float a, float latitude) => new Vector3(Mathf.Cos(latitude) * Mathf.Sin(a), Mathf.Sin(latitude), Mathf.Cos(latitude) * Mathf.Cos(a));

        surface = Surface.Knit;
        Generated("Undercut", SculptedShell("Striker Undercut", (a, t) => On(a, Mathf.Lerp(Edge(a, 0.5f, 0.12f, -0.2f), Mathf.PI * 0.5f, t)) * 1.018f),
            Shade.Cream, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        surface = Surface.Satin;
        Generated("Slicked Hair", SculptedShell("Striker Hair", (a, t) =>
            On(a, Mathf.Lerp(Edge(a, 0.56f, 0.66f, 0.36f), Mathf.PI * 0.5f, t)) * Mathf.Lerp(1.03f, 1.1f, Mathf.SmoothStep(0f, 1f, t / 0.2f))),
            Shade.Gold, Vector3.zero, Vector3.one * r, Vector3.zero, true);

        // The strands: combed from the hairline back over the head, all drawing in to the tie
        Vector3 knotWay = new Vector3(0f, 0.5f, -0.87f).normalized;
        for (int i = -4; i <= 4; i++)
        {
            float round = 0.34f * i;
            Vector3 from = On(round, Edge(round, 0.57f, 0.66f, 0.22f)), to = (knotWay + Vector3.right * (0.03f * i)).normalized;
            float angle = Mathf.Acos(Vector3.Dot(from, to));
            Vector3 Way(float t) => (from * Mathf.Sin((1f - t) * angle) + to * Mathf.Sin(t * angle)) * (1f / Mathf.Sin(angle));
            Generated("Strand", SculptedShell("Striker Strand " + i, (a, t) =>
            {
                Vector3 way = Way(t), side = Vector3.Cross(way, Way(t + 0.01f) - Way(t - 0.01f)).normalized;
                float thick = t > 0.99f ? 0f : Mathf.Sqrt(Mathf.Clamp01(0.1f + 6f * t));
                return way * (1.04f + 0.075f * Mathf.Sin(Mathf.PI * Mathf.Sqrt(t))) + (side * (Mathf.Lerp(0.2f, 0.07f, t) * Mathf.Sin(a)) + way * (0.06f * Mathf.Cos(a))) * thick;
            }), Shade.Gold, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        }

        // The tie, with the hair puffing out behind it
        Vector3 knot = knotWay * (1.12f * r);
        Vector3 knotTilt = Quaternion.FromToRotation(Vector3.up, knotWay).eulerAngles;
        Primitive("Gathered Hair", PrimitiveType.Sphere, Shade.Gold, knot, new Vector3(0.36f, 0.3f, 0.36f) * r, knotTilt, false);
        surface = Surface.Knit;
        Generated("Hair Tie", Torus(0.5f), Shade.Main, knot + knotWay * (0.13f * r), Vector3.one * (0.15f * r), knotTilt, false);

        // The tail: each link hangs from the end of the last and swings on its own spring, so it bends
        // as a whole (cheap verlet points, nothing sent)
        surface = Surface.Satin;
        Vector3[] ways = { new Vector3(0f, 0.1f, -1f), new Vector3(0f, -0.9f, -0.45f), new Vector3(0f, -1f, -0.05f), new Vector3(0f, -1f, -0.4f) };
        float[] lengths = { 0.2f, 0.32f, 0.34f, 0.26f };
        float[] radii = { 0.13f, 0.2f, 0.21f, 0.17f, 0.02f };
        float[] stiffness = { 300f, 200f, 150f, 110f };
        float[] gravity = { 0.2f, 0.35f, 0.45f, 0.5f };
        Transform link = null;
        Vector3 at = knot + knotWay * (0.15f * r);
        for (int i = 0; i < ways.Length; i++)
        {
            Vector3 way = ways[i].normalized;
            link = Pivot("Tail", at, default, link);
            Generated("Tail", Frustum(Mathf.Round(radii[i + 1] / radii[i] * 50f) / 50f, i == ways.Length - 1), Shade.Gold, Vector3.zero,
                new Vector3(radii[i] * r, lengths[i] * r, radii[i] * r), Quaternion.FromToRotation(Vector3.up, way).eulerAngles, false, link);
            if (i > 0) Primitive("Tail Joint", PrimitiveType.Sphere, Shade.Gold, Vector3.zero, Vector3.one * (2f * radii[i] * r), Vector3.zero, false, link);
            HatDangle.Add(link.gameObject, way, lengths[i] * r, stiffness[i], gravity[i], 4f);
            at = way * (lengths[i] * r);
        }
        StillBox(new Vector3(0f, 0.1f * r, -1.35f * r), new Vector3(0.4f * r, 1.1f * r, 0.5f * r));
    }

    // A baseball cap: a crown hugging the top of the head, a brim (at the front, or the back when
    // facing is -1) and a button on top
    private void BuildCap(float r, float facing)
    {
        BuildSportCap(r, facing, false);
    }

    // The same low-profile sports silhouette for the starter, backwards and golden caps.
    // The visor and crown keep their geometry when the hat becomes a pickup or ragdoll.
    private void BuildSportCap(float r, float facing, bool golden)
    {
        Vector3 crown = new Vector3(1.1f * r, 1.08f * r, 1.1f * r);
        surface = golden ? Surface.Metal : Surface.Twill;
        Crown(crown, golden ? Shade.Gold : Shade.Main);
        Seams(r, 1.1f, 3, golden ? Shade.Gold : Shade.Main, 1.08f / 1.1f);
        // The visor hangs from a hinge at its root, so it flexes there instead of swinging round the
        // middle of the head and through the crown
        Vector3 root = new Vector3(0f, 0.33f * r, 0.91f * r);
        Transform hinge = Pivot("Brim Hinge", Quaternion.Euler(0f, facing < 0f ? 180f : 0f, 0f) * root, new Vector3(0f, facing < 0f ? 180f : 0f, 0f));
        Generated("Brim", SportVisor(), golden ? Shade.Gold : Shade.Dark, -root, Vector3.one * r, Vector3.zero, true, hinge);
        if (!solid) HatMotion.Add(hinge.gameObject, HatMotion.Kind.Flex, Vector3.right, 0.8f, 4f);
        Primitive("Button", PrimitiveType.Sphere, golden ? Shade.Gold : Shade.Dark,
            new Vector3(0f, 1.08f * r, 0f), new Vector3(0.15f * r, 0.065f * r, 0.15f * r), Vector3.zero, false);

        // A single four-point mark rather than a round badge with multiple borders.
        SurfacePrint.Map panel = OnEllipsoid(Vector3.zero, crown, Quaternion.Euler(48f * facing, 0f, 0f) * Vector3.up);
        surface = golden ? Surface.Metal : Surface.Satin;
        if (golden)
        {
            Print("Enamel Setting", Shade.Gold, panel, SurfacePrint.Star(4, 0.26f, 0.085f));
            Print("Embossed Star", Shade.Gold, panel, SurfacePrint.Star(4, 0.215f, 0.066f), 2);
        }
        else Print("Capshots Mark", Shade.Light, panel, SurfacePrint.Star(4, 0.20f, 0.067f));

        // The adjustment strap at the back: a dark opening printed on the crown above its edge, and a
        // strap across it that follows the crown's curve, half sunk into it, with a snap in the middle
        Vector3 back = new Vector3(0f, 0f, -facing);
        surface = golden ? Surface.Metal : Surface.Twill;
        Print("Strap Gap", golden ? Shade.Gold : Shade.Dark, OnEllipsoid(Vector3.zero, crown, back * 1.05f + Vector3.up * 0.37f), SurfacePrint.Ellipse(0.42f, 0.2f));
        const float strapY = 0.28f;
        float strapRadius = crown.x * Mathf.Sqrt(1f - strapY * strapY * r * r / (crown.y * crown.y)) + 0.003f * r;
        Generated("Strap", Torus(0.03f, 24f), golden ? Shade.Gold : Shade.Main, new Vector3(0f, strapY * r, 0f),
            new Vector3(strapRadius, 2.1f * r, strapRadius), new Vector3(0f, 90f * facing + 12f, 0f), false);
        surface = Surface.Metal;
        Primitive("Snap", PrimitiveType.Cylinder, golden ? Shade.Gold : Shade.Light,
            new Vector3(0f, strapY * r, 0f) + back * (strapRadius + 0.014f * r),
            new Vector3(0.07f * r, 0.012f * r, 0.07f * r), new Vector3(90f, 0f, 0f), false);
    }

    // A knitted beanie: a taller crown with ribbed knitting, a turned-up ribbed cuff round the
    // bottom and a fluffy pom-pom that bounces as the player moves
    private void BuildBeanie(float r)
    {
        surface = Surface.Knit;
        Mesh knit = SculptedShell("Slouch Knit", (a, t) =>
        {
            float radius = 1.08f * Mathf.Sqrt(1f - t * t);
            float gather = 1f + 0.05f * t * Mathf.Cos(7f * a);
            return new Vector3(radius * gather * Mathf.Sin(a), 0.19f + 1.15f * t,
                radius * gather * Mathf.Cos(a) - 0.34f * t * t);
        });
        Generated("Gathered Crown", knit, Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, true);
        Line(Generated("Cuff", Frustum(0.97f, false), Shade.Dark, new Vector3(0f, 0.12f * r, 0f), new Vector3(1.12f * r, 0.3f * r, 1.12f * r), Vector3.zero, true), Frustum(0.97f, false, true));
        Ribs("Rib", Shade.Dark, 0.12f * r, 1.12f * r, 0.97f, 0.3f * r, 20, 0.065f * r, rounded: true);
        Generated("Cuff Edge", Torus(0.14f), Shade.Main, new Vector3(0f, 0.42f * r, 0f), Vector3.one * (1.09f * r), Vector3.zero, false);
        Generated("Fold", Torus(0.12f), Shade.Dark, Vector3.up * (0.15f * r), Vector3.one * (1.11f * r), Vector3.zero, false);

        Transform pom = Pivot("Pom-pom", new Vector3(0f, 1.32f * r, -0.34f * r));
        HatDangle.Add(pom.gameObject, Vector3.up, 0.24f * r, 260f, 0.2f, 4.5f);
        Renderer puff = Primitive("Pom", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, 0.2f * r, 0f), Vector3.one * (0.46f * r), Vector3.zero, false, pom);
        HatMotion.Add(puff.gameObject, HatMotion.Kind.Breathe, Vector3.up, 0.8f, 0.06f);
        // Tufts all round it, so it looks fluffy rather than a ball
        for (int i = 0; i < 6; i++)
        {
            Vector3 way = Fibonacci(i, 6);
            Primitive("Tuft", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, 0.2f * r, 0f) + way * (0.18f * r), Vector3.one * (0.2f * r), Vector3.zero, false, pom);
        }
        StillBox(new Vector3(0f, 1.52f * r, -0.34f * r), Vector3.one * (0.42f * r));
    }

    // A bucket hat: a flat-topped crown narrowing upwards and a brim sloping down all round, with rows
    // of stitching round the brim and a little metal eyelet on each side
    private void BuildBucketHat(float r)
    {
        surface = Surface.Twill;
        Line(Generated("Crown", Frustum(0.82f, true), Shade.Main, new Vector3(0f, 0.18f * r, 0f), new Vector3(1.08f * r, 0.92f * r, 1.08f * r), Vector3.zero, true), Frustum(0.82f, true, true));
        Generated("Band", Frustum(0.96f, false), Shade.Dark, new Vector3(0f, 0.3f * r, 0f), new Vector3(1.085f * r, 0.16f * r, 1.085f * r), Vector3.zero, false);
        Line(Generated("Brim", Frustum(0.735f, false), Shade.Dark, new Vector3(0f, 0.09f * r, 0f), new Vector3(1.48f * r, 0.22f * r, 1.48f * r), Vector3.zero, true), Frustum(0.735f, false, true));
        // Stitching: rings sitting on the sloping brim, and two round the top of the crown
        float[] rows = { 0.18f, 0.62f };
        foreach (float f in rows)
        {
            Generated("Stitching", Torus(0.012f), Shade.Main, new Vector3(0f, (0.09f + 0.22f * f + 0.012f) * r, 0f), Vector3.one * (1.48f * (1f - 0.265f * f) * r), Vector3.zero, false);
        }
        Generated("Stitching", Torus(0.012f), Shade.Light, new Vector3(0f, (0.18f + 0.8f) * r, 0f), Vector3.one * (1.08f * (1f - 0.18f * 0.8f / 0.92f) * 1.01f * r), Vector3.zero, false);
        Generated("Top Stitching", Torus(0.016f), Shade.Light, new Vector3(0f, 1.105f * r, 0f), Vector3.one * (0.6f * r), Vector3.zero, false);
        surface = Surface.Metal;
        for (int side = -1; side <= 1; side += 2)
        {
            Generated("Eyelet", Torus(0.4f), Shade.Light, new Vector3(0.98f * r * side, 0.72f * r, 0f), Vector3.one * (0.06f * r), new Vector3(0f, 0f, 90f - 12f * side), false);
        }
    }

    // A builder's hard hat: a domed shell, a ridge from front to back, a flat brim, longer at the
    // front, and a headlamp on the front whose light shimmers a little
    private void BuildHardHat(float r)
    {
        surface = Surface.Plastic;
        Mesh shell = SculptedShell("Moulded Safety Helmet", (a, t) =>
        {
            float ring = Mathf.Sqrt(1f - t * t);
            float x = ring * Mathf.Sin(a);
            float ribs = Mathf.Exp(-100f * x * x) + 0.65f * Mathf.Exp(-150f * Mathf.Pow(Mathf.Abs(x) - 0.42f, 2f));
            return new Vector3(1.12f * x, 0.22f + t * (1.01f + 0.11f * ribs), 1.19f * ring * Mathf.Cos(a));
        });
        Generated("Ribbed Safety Shell", shell, Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, true);
        // A moulded brim, longer at the front, its edge turned down a little with a rolled lip
        BrimShape brim = new BrimShape { innerX = 0.95f, innerZ = 1.0f, outerX = 1.3f, outerZ = 1.45f, sideCurl = -0.05f, frontCurl = -0.09f, power = 2f, thickness = 0.04f };
        Vector3 brimAt = new Vector3(0f, 0.23f * r, 0.1f * r);
        Generated("Brim", BrimMesh(brim), Shade.Main, brimAt, Vector3.one * r, Vector3.zero, true);
        Generated("Brim Lip", BrimEdge(brim, 0.03f), Shade.Dark, brimAt, Vector3.one * r, Vector3.zero, false);

        // The headlamp: a dark housing on the front, tipped up a little, with a glowing lens. It sits
        // proud of the shell (which is about 1.12 out here), so its gentle sweep never cuts into it.
        Vector3 lampAt = new Vector3(0f, 0.56f * r, 1.17f * r);
        Vector3 lampEuler = new Vector3(70f, 0f, 0f);
        Vector3 lampAxis = Quaternion.Euler(lampEuler) * Vector3.up;
        Primitive("Lamp Mount", PrimitiveType.Cube, Shade.Dark, lampAt - lampAxis * (0.06f * r), new Vector3(0.3f * r, 0.12f * r, 0.12f * r), lampEuler, false);
        Transform lamp = Pivot("Lamp Swivel", lampAt);
        HatMotion.Add(lamp.gameObject, HatMotion.Kind.Sweep, Vector3.up, 0.24f, 12f);
        surface = Surface.Metal;
        Primitive("Lamp", PrimitiveType.Cylinder, Shade.Dark, lampAxis * (0.04f * r), new Vector3(0.34f * r, 0.06f * r, 0.34f * r), lampEuler, false, lamp);
        surface = Surface.Glow;
        glowBoost = 0.35f;
        Renderer lens = Primitive("Lens", PrimitiveType.Cylinder, Shade.Light, lampAxis * (0.1f * r), new Vector3(0.26f * r, 0.015f * r, 0.26f * r), lampEuler, false, lamp);
        HatMotion.Add(lens.gameObject, HatMotion.Kind.Pulse, Vector3.up, 0.4f, 0.1f);
    }

    // A propeller beanie: a cap with a short brim and a propeller on top that spins faster the
    // faster the player moves
    private void BuildPropellerBeanie(float r)
    {
        surface = Surface.Twill;
        // Panels in two shades taking turns, like a real one, with piping along the seams between them
        Crown(Vector3.one * (1.07f * r), Shade.Main, 6, Shade.Light);
        Seams(r, 1.07f, 3, Shade.Dark);
        Generated("Brim", SportVisor(), Shade.Dark, Vector3.zero, Vector3.one * r, Vector3.zero, true);
        // The propeller is plastic
        surface = Surface.Plastic;
        Primitive("Stem", PrimitiveType.Cylinder, Shade.Dark, new Vector3(0f, 1.16f * r, 0f), new Vector3(0.09f * r, 0.12f * r, 0.09f * r), Vector3.zero, false);

        GameObject rotor = new GameObject("Rotor");
        rotor.layer = gameObject.layer;
        rotor.transform.SetParent(transform, false);
        rotor.transform.localPosition = new Vector3(0f, 1.3f * r, 0f);
        rotor.AddComponent<HatSpinner>();
        Primitive("Hub", PrimitiveType.Sphere, Shade.Light, Vector3.zero, Vector3.one * (0.16f * r), Vector3.zero, false, rotor.transform);
        // Two rounded blades, each twisted a little like a real propeller, in different shades
        for (int side = -1; side <= 1; side += 2)
        {
            Primitive("Blade", PrimitiveType.Sphere, side < 0 ? Shade.Main : Shade.Light, new Vector3(0.57f * r * side, 0f, 0f), new Vector3(1.08f * r, 0.05f * r, 0.31f * r), new Vector3(12f * side, 0f, 0f), false, rotor.transform);
        }

        // On a ragdoll the propeller gets a collider too, or a head landing upside down would sink
        // it into the floor. Not on the blades themselves: they spin, and a collider turning inside
        // a rigidbody every frame makes it jitter. Instead a thin, still disc as wide as the blades
        // sweep, and the stem under it, so the hat rests on its propeller like a real one would.
        if (solid)
        {
            GameObject disc = new GameObject("Propeller Collider");
            disc.layer = gameObject.layer;
            disc.transform.SetParent(transform, false);
            disc.transform.localPosition = rotor.transform.localPosition;
            MeshCollider discCollider = disc.AddComponent<MeshCollider>();
            discCollider.sharedMesh = PropellerDisc();
            discCollider.convex = true;
            disc.transform.localScale = new Vector3(2.22f * r, 0.11f * r, 2.22f * r);
            BoxCollider stem = gameObject.AddComponent<BoxCollider>();
            stem.center = new Vector3(0f, 1.2f * r, 0f);
            stem.size = new Vector3(0.12f * r, 0.2f * r, 0.12f * r);
        }
    }

    // A flat 12-sided disc 1 across and 1 tall, for the propeller's collider
    private static Mesh propellerDisc;
    private static Mesh PropellerDisc()
    {
        if (propellerDisc != null) return propellerDisc;
        propellerDisc = ProceduralAssets.Mesh("HatPropellerDisc");
        if (propellerDisc != null) return propellerDisc;
        const int sides = 12;
        Vector3[] vertices = new Vector3[sides * 2];
        int[] triangles = new int[(sides - 2) * 6 + sides * 6];
        int t = 0;
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides;
            Vector3 rim = new Vector3(Mathf.Cos(a) * 0.5f, 0f, Mathf.Sin(a) * 0.5f);
            vertices[i] = rim + Vector3.up * 0.5f;
            vertices[i + sides] = rim - Vector3.up * 0.5f;
        }
        for (int i = 1; i < sides - 1; i++)
        {
            triangles[t++] = 0; triangles[t++] = i + 1; triangles[t++] = i;
            triangles[t++] = sides; triangles[t++] = sides + i; triangles[t++] = sides + i + 1;
        }
        for (int i = 0; i < sides; i++)
        {
            int j = (i + 1) % sides;
            triangles[t++] = i; triangles[t++] = j; triangles[t++] = i + sides;
            triangles[t++] = j; triangles[t++] = j + sides; triangles[t++] = i + sides;
        }
        propellerDisc = new Mesh { name = "Propeller Disc Collider", vertices = vertices, triangles = triangles };
        return propellerDisc;
    }

    // A top hat, sitting up on the head: a tall crown with a band, on a flat brim
    private void BuildTopHat(float r)
    {
        const float sit = 0.36f; // where the brim rests, as a fraction of the head's radius: just above the face
        const float radius = 0.96f, height = 1.38f, flare = 0.94f;
        surface = Surface.Felt;
        // The brim curls up gently towards its edge, more at the sides than front and back, and its
        // edge is rolled: one closed piece all the way round
        BrimShape brim = new BrimShape { innerX = 0.94f, innerZ = 0.94f, outerX = 1.42f, outerZ = 1.36f, sideCurl = 0.2f, frontCurl = 0.05f, power = 2.2f, thickness = 0.06f };
        Generated("Brim", BrimMesh(brim), Shade.Main, new Vector3(0f, sit * r, 0f), Vector3.one * r, Vector3.zero, true);
        Generated("Brim Roll", BrimEdge(brim, 0.035f), Shade.Dark, new Vector3(0f, sit * r, 0f), Vector3.one * r, Vector3.zero, false);

        // A narrow waist opens into a rolled shoulder and a flat silk top.
        Mesh silk = SculptedShell("Silk Topper", (a, t) =>
        {
            float h = Mathf.Min(1f, t / 0.875f);
            float roof = Mathf.Clamp01((t - 0.875f) / 0.125f);
            float aboveBand = Mathf.InverseLerp(0.25f, 1f, h);
            float waist = radius * (1f - 0.1f * Mathf.Sin(Mathf.PI * aboveBand)) * Mathf.Lerp(1f, flare, h);
            float ring = waist * (1f - roof);
            return new Vector3(ring * Mathf.Sin(a), height * h + 0.035f * Mathf.Sin(roof * Mathf.PI * 0.5f), ring * Mathf.Cos(a));
        });
        Generated("Silk Crown", silk, Shade.Main, Vector3.up * (sit * r), Vector3.one * r, Vector3.zero, true);

        surface = Surface.Satin;
        Stripe("Band", Shade.Main, sit * r, radius * r, flare, height * r, 0.02f * r, 0.29f * r);
        // A bow on the band's left side
        Vector3 bow = new Vector3(-1.02f * r, (sit + 0.14f) * r, 0.05f * r);
        Primitive("Bow Knot", PrimitiveType.Sphere, Shade.Dark, bow, new Vector3(0.06f * r, 0.17f * r, 0.12f * r), Vector3.zero, false);
        for (int side = -1; side <= 1; side += 2)
        {
            Primitive("Bow Loop", PrimitiveType.Sphere, Shade.Dark, bow + new Vector3(-0.01f * r, 0f, 0.13f * r * side), new Vector3(0.05f * r, 0.17f * r, 0.22f * r), new Vector3(20f * side, 0f, 0f), false);
        }
        // A playing card tucked into the band on the right, leaning back
        surface = Surface.Plastic;
        // It stands just outside the band and leans with the crown's flare, and its diamond pip goes
        // through its face rather than lying a hair above it
        Transform card = Pivot("Card", new Vector3(1.02f * r, (sit + 0.32f) * r, -0.12f * r), new Vector3(-14f, 0f, -4f));
        Primitive("Card", PrimitiveType.Cube, Shade.Light, Vector3.zero, new Vector3(0.012f * r, 0.36f * r, 0.26f * r), Vector3.zero, false, card);
        Primitive("Card Mark", PrimitiveType.Cube, Shade.Dark, new Vector3(0.004f * r, 0.02f * r, 0f), new Vector3(0.01f * r, 0.08f * r, 0.08f * r), new Vector3(45f, 0f, 0f), false, card);
    }

    // A horned helmet: a round hammered helmet with a riveted rim, straps over the top, and a curved
    // horn growing out and up from each side out of a metal collar
    private void BuildVikingHelmet(float r)
    {
        // A hammered metal helmet with smooth metal trim, and horns of polished horn
        surface = Surface.Hammered;
        Crown(Vector3.one * (1.08f * r), Shade.Main);
        surface = Surface.Metal;
        Line(Generated("Rim", Frustum(1f, false), Shade.Dark, new Vector3(0f, 0.12f * r, 0f), new Vector3(1.11f * r, 0.16f * r, 1.11f * r), Vector3.zero, true), Frustum(1f, false, true));
        Generated("Rim Edge", Torus(0.05f), Shade.Dark, new Vector3(0f, 0.28f * r, 0f), Vector3.one * (1.1f * r), Vector3.zero, false);
        // Straps from front to back and side to side, crossing on top: strips on the helmet's surface
        Seams(r, 1.08f, 2, Shade.Dark, 1f, 0.09f);
        Primitive("Boss", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, 1.12f * r, 0f), new Vector3(0.18f * r, 0.1f * r, 0.18f * r), Vector3.zero, false);
        // Rivets round the rim
        const int rivets = 10;
        for (int i = 0; i < rivets; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 360f * (i + 0.5f) / rivets, 0f);
            Primitive("Rivet", PrimitiveType.Sphere, Shade.Light, around * Vector3.forward * (1.11f * r) + Vector3.up * (0.2f * r), Vector3.one * (0.06f * r), Vector3.zero, false);
        }
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 root = new Vector3(0.9f * side, 0.42f, 0f).normalized * (1.04f * r);
            surface = Surface.Metal;
            Primitive("Horn Collar", PrimitiveType.Cylinder, Shade.Dark, root, new Vector3(0.48f * r, 0.08f * r, 0.48f * r), new Vector3(0f, 0f, -70f * side), false);
            // Out to the side, then curving up and a little forward
            surface = Surface.Plastic;
            Vector3[] ways = { new Vector3(side, 0.35f, 0f), new Vector3(side, 0.9f, 0.05f), new Vector3(0.45f * side, 1f, 0.15f), new Vector3(0f, 1f, 0.25f) };
            float[] lengths = { 0.23f * r, 0.24f * r, 0.24f * r, 0.22f * r };
            Horn("Horn", root - new Vector3(0.05f * r * side, 0f, 0f), ways, lengths, 0.21f * r, Shade.Light, true);
        }
    }

    // The Outbreak hats (exclusive, see Hats.Earned). Each is a trophy of what earned it, in the same
    // corrupted-facility language as the infected: charcoal and hammered metal in the player's
    // colour, with glowing corruption and facility lights.

    // The Archivist (all six archives and the relay puzzle): a fitted data officer's cap in the
    // player's colour, with a dark data band of six archive slots that a scan chases round, a reading
    // lens swung up over the brow on one side and an aerial on the other, and the six recovered
    // archive cartridges circling overhead on a holographic ring
    private void BuildArchivist(float r)
    {
        Vector3 crown = new Vector3(1.08f * r, 1.0f * r, 1.08f * r);
        surface = Surface.Twill;
        Crown(crown, Shade.Main, 6, Shade.Dark, 30f);
        Seams(r, 1.08f, 3, Shade.Light, 1f / 1.08f, 0.02f);
        surface = Surface.Metal;
        Primitive("Button", PrimitiveType.Cylinder, Shade.Charcoal, new Vector3(0f, 1.0f * r, 0f), new Vector3(0.2f * r, 0.02f * r, 0.2f * r), Vector3.zero, false);

        // The data band, with six archive slots that light in turn
        const float bandBottom = 0.24f, bandHeight = 0.24f;
        Line(Generated("Data Band", Frustum(0.96f, false), Shade.Charcoal, new Vector3(0f, bandBottom * r, 0f), new Vector3(1.1f * r, bandHeight * r, 1.1f * r), Vector3.zero, true), Frustum(0.96f, false, true));
        Generated("Band Trim", Torus(0.035f), Shade.Main, new Vector3(0f, (bandBottom + bandHeight) * r, 0f), Vector3.one * (1.06f * r), Vector3.zero, false);
        Generated("Band Trim", Torus(0.035f), Shade.Main, new Vector3(0f, bandBottom * r, 0f), Vector3.one * (1.105f * r), Vector3.zero, false);
        float phase = Random.value;
        for (int i = 0; i < 6; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 60f * i, 0f);
            Vector3 outward = around * Vector3.forward;
            surface = Surface.Metal;
            Primitive("Archive Slot", PrimitiveType.Cube, Shade.Dark, outward * (1.09f * r) + Vector3.up * ((bandBottom + bandHeight * 0.5f) * r),
                new Vector3(0.22f * r, 0.12f * r, 0.03f * r), around.eulerAngles, false);
            surface = Surface.Glow;
            glowBoost = 1.1f;
            Renderer light = Primitive("Archive Light", PrimitiveType.Cube, Shade.Light, outward * (1.105f * r) + Vector3.up * ((bandBottom + bandHeight * 0.5f) * r),
                new Vector3(0.16f * r, 0.035f * r, 0.02f * r), around.eulerAngles, false);
            HatMotion.Add(light.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.5f, 0.3f, phase + i / 6f);
        }

        // Earpiece and reading lens on the right, swung up over the brow
        surface = Surface.Metal;
        Primitive("Earpiece", PrimitiveType.Cylinder, Shade.Charcoal, new Vector3(1.1f * r, 0.1f * r, 0f), new Vector3(0.36f * r, 0.07f * r, 0.36f * r), new Vector3(0f, 0f, 90f), true);
        Primitive("Earpiece Cap", PrimitiveType.Cylinder, Shade.Main, new Vector3(1.16f * r, 0.1f * r, 0f), new Vector3(0.26f * r, 0.03f * r, 0.26f * r), new Vector3(0f, 0f, 90f), false);
        Vector3 lensAt = new Vector3(0.5f * r, 0.66f * r, 0.98f * r);
        Rod("Lens Arm", Shade.Dark, new Vector3(1.13f * r, 0.16f * r, 0.05f * r), new Vector3(0.96f * r, 0.62f * r, 0.62f * r), 0.035f * r);
        Rod("Lens Arm", Shade.Dark, new Vector3(0.96f * r, 0.62f * r, 0.62f * r), lensAt + new Vector3(0.14f * r, 0f, -0.04f * r), 0.035f * r);
        Quaternion lensTurn = Quaternion.LookRotation(new Vector3(0.25f, 0.55f, 1f)) * Quaternion.Euler(90f, 0f, 0f);
        Generated("Lens Rim", Torus(0.14f), Shade.Main, lensAt, Vector3.one * (0.15f * r), lensTurn.eulerAngles, false);
        surface = Surface.Glass;
        Primitive("Lens", PrimitiveType.Cylinder, Shade.Light, lensAt, new Vector3(0.29f * r, 0.008f * r, 0.29f * r), lensTurn.eulerAngles, false);

        // An aerial on the left with a blinking tip
        surface = Surface.Metal;
        Primitive("Aerial Base", PrimitiveType.Cylinder, Shade.Charcoal, new Vector3(-1.08f * r, 0.12f * r, -0.05f * r), new Vector3(0.24f * r, 0.05f * r, 0.24f * r), new Vector3(0f, 0f, 90f), true);
        Rod("Aerial", Shade.Dark, new Vector3(-1.1f * r, 0.2f * r, -0.08f * r), new Vector3(-1.2f * r, 1.05f * r, -0.2f * r), 0.025f * r);
        surface = Surface.Glow;
        Renderer tip = Primitive("Aerial Tip", PrimitiveType.Sphere, Shade.Light, new Vector3(-1.2f * r, 1.08f * r, -0.2f * r), Vector3.one * (0.07f * r), Vector3.zero, false);
        HatMotion.Add(tip.gameObject, HatMotion.Kind.Blink, Vector3.up, 0.8f, 0.3f);

        // The recovered archives circling overhead on a holographic ring (none on a ragdoll's hat)
        if (solid) return;
        Transform halo = Pivot("Archive Ring", new Vector3(0f, 1.5f * r, 0f), new Vector3(-6f, 0f, 0f));
        HatMotion.Add(halo.gameObject, HatMotion.Kind.Bob, Vector3.up, 0.4f, 0.04f * r);
        Transform turn = Pivot("Archive Orbit", Vector3.zero, Vector3.zero, halo);
        HatMotion.Add(turn.gameObject, HatMotion.Kind.Spin, Vector3.up, 26f);
        surface = Surface.Glow;
        glowBoost = 0.7f;
        Renderer ring = Generated("Holo Ring", Torus(0.05f), Shade.Light, Vector3.zero, Vector3.one * (0.62f * r), Vector3.zero, false, turn);
        HatMotion.Add(ring.gameObject, HatMotion.Kind.Pulse, Vector3.up, 0.5f, 0.35f);
        for (int i = 0; i < 6; i++)
        {
            float a = i * 60f;
            Quaternion around = Quaternion.Euler(0f, a, 0f);
            Transform file = Pivot("Archive", around * Vector3.forward * (0.62f * r), around.eulerAngles, turn);
            HatMotion.Add(file.gameObject, HatMotion.Kind.Bob, Vector3.up, 0.7f, 0.03f * r);
            surface = Surface.Plastic;
            Primitive("Cartridge", PrimitiveType.Cube, Shade.Main, Vector3.zero, new Vector3(0.15f * r, 0.2f * r, 0.05f * r), Vector3.zero, false, file);
            surface = Surface.Metal;
            Primitive("Cartridge Label", PrimitiveType.Cube, Shade.Dark, new Vector3(0f, 0.04f * r, 0.027f * r), new Vector3(0.11f * r, 0.07f * r, 0.01f * r), Vector3.zero, false, file);
            surface = Surface.Glow;
            glowBoost = 1f;
            Renderer strip = Primitive("Data Strip", PrimitiveType.Cube, Shade.Light, new Vector3(0f, -0.05f * r, 0.027f * r), new Vector3(0.11f * r, 0.02f * r, 0.01f * r), Vector3.zero, false, file);
            HatMotion.Add(strip.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.5f, 0.3f, phase + i / 6f);
        }
    }

    // The Evacuation Commander (extract on Hard or Nightmare): a field officer's peaked cap. A stiff
    // crown in the player's colour flaring out to a wide flat top with piping, a dark band, a glossy
    // black peak, a gold chin cord on buttons, a gold winged badge, rank chevrons glowing on the
    // band's sides, and a comms headset with a boom mic and a strobe that blinks for the dropship
    private void BuildEvacuationCommander(float r)
    {
        const float bandBottom = 0.26f, bandHeight = 0.22f, crownHeight = 0.3f, flare = 1.18f;
        float crownBottom = bandBottom + bandHeight;
        float topY = (crownBottom + crownHeight) * r;
        surface = Surface.Twill;
        Line(Generated("Band", Frustum(1.02f, false), Shade.Charcoal, new Vector3(0f, bandBottom * r, 0f), new Vector3(1.03f * r, bandHeight * r, 1.03f * r), Vector3.zero, true), Frustum(1.02f, false, true));
        Line(Generated("Crown", Frustum(flare, false), Shade.Main, new Vector3(0f, crownBottom * r, 0f), new Vector3(1.05f * r, crownHeight * r, 1.05f * r), Vector3.zero, true), Frustum(flare, false, true));
        Ribs("Crown Seam", Shade.Dark, crownBottom * r, 1.055f * r, flare, crownHeight * r, 8, 0.018f * r);
        // Domed enough to clear the top of the head
        Primitive("Top", PrimitiveType.Sphere, Shade.Main, new Vector3(0f, topY, 0f), new Vector3(2.48f * r, 0.54f * r, 2.44f * r), Vector3.zero, true);
        Generated("Piping", Torus(0.035f), Shade.Light, new Vector3(0f, topY, 0f), Vector3.one * (1.235f * r), Vector3.zero, false);
        Generated("Band Edge", Torus(0.03f), Shade.Main, new Vector3(0f, crownBottom * r, 0f), Vector3.one * (1.05f * r), Vector3.zero, false);

        // The glossy peak, on a hinge so it flexes a little as the drone moves
        surface = Surface.Plastic;
        Vector3 root = new Vector3(0f, 0.33f * r, 0.91f * r);
        Transform hinge = Pivot("Peak Hinge", root, new Vector3(6f, 0f, 0f));
        Vector3 peakScale = new Vector3(1.05f, 1f, 0.9f) * r;
        Generated("Peak", SportVisor(), Shade.Charcoal, -Vector3.Scale(root / r, peakScale), peakScale, Vector3.zero, true, hinge);
        if (!solid) HatMotion.Add(hinge.gameObject, HatMotion.Kind.Flex, Vector3.right, 0.8f, 3f);

        // Gold chin cord across the front of the band, on a button each end
        surface = Surface.Metal;
        float cordY = (bandBottom + 0.07f) * r;
        Generated("Chin Cord", Torus(0.035f, 150f), Shade.Gold, new Vector3(0f, cordY, 0f), Vector3.one * (1.06f * r), new Vector3(0f, -15f, 0f), false);
        for (int s = -1; s <= 1; s += 2)
        {
            float a = (90f + 75f * s) * Mathf.Deg2Rad;
            Primitive("Cord Button", PrimitiveType.Sphere, Shade.Gold, new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (1.07f * r) + Vector3.up * cordY, Vector3.one * (0.08f * r), Vector3.zero, false);
        }

        // The winged badge on the front of the crown
        float badgeY = (crownBottom + crownHeight * 0.45f) * r;
        float badgeZ = 1.05f * (1f + (flare - 1f) * 0.45f) * r + 0.02f * r;
        Primitive("Badge", PrimitiveType.Cylinder, Shade.Gold, new Vector3(0f, badgeY, badgeZ), new Vector3(0.17f * r, 0.02f * r, 0.17f * r), new Vector3(90f, 0f, 0f), false);
        for (int s = -1; s <= 1; s += 2)
        {
            for (int f = 0; f < 3; f++)
            {
                Primitive("Wing Feather", PrimitiveType.Sphere, Shade.Gold, new Vector3(s * (0.15f + 0.06f * f) * r, badgeY + (0.03f - 0.025f * f) * r, badgeZ - 0.01f * f * r),
                    new Vector3((0.16f - 0.03f * f) * r, 0.045f * r, 0.02f * r), new Vector3(0f, -s * (8f + 6f * f), s * (12f + 10f * f)), false);
            }
        }
        surface = Surface.Glow;
        glowBoost = 1.2f;
        Renderer star = Primitive("Badge Star", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, badgeY, badgeZ + 0.015f * r), new Vector3(0.09f * r, 0.09f * r, 0.02f * r), Vector3.zero, false);
        HatMotion.Add(star.gameObject, HatMotion.Kind.Twinkle, Vector3.up, 0.6f, 0.5f);

        // Rank chevrons glowing on each side of the band
        float phase = Random.value;
        for (int s = -1; s <= 1; s += 2)
        {
            for (int k = 0; k < 2; k++)
            {
                for (int arm = -1; arm <= 1; arm += 2)
                {
                    Vector3 at = new Vector3(s * 1.05f * r, (bandBottom + 0.07f + 0.08f * k) * r, (-0.06f + arm * 0.055f) * r);
                    Renderer chevron = Primitive("Rank Chevron", PrimitiveType.Cube, Shade.Light, at, new Vector3(0.02f * r, 0.03f * r, 0.13f * r), new Vector3(arm * 30f, 0f, 0f), false);
                    HatMotion.Add(chevron.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.4f, 0.4f, phase + k * 0.15f);
                }
            }
        }

        // The comms headset: an ear cup each side, a boom mic on the left, a strobe on the right
        surface = Surface.Plastic;
        for (int s = -1; s <= 1; s += 2)
        {
            Primitive("Ear Cup", PrimitiveType.Cylinder, Shade.Charcoal, new Vector3(s * 1.06f * r, -0.05f * r, -0.05f * r), new Vector3(0.68f * r, 0.09f * r, 0.68f * r), new Vector3(0f, 0f, 90f), true);
            Primitive("Ear Cup Ring", PrimitiveType.Cylinder, Shade.Main, new Vector3(s * 1.15f * r, -0.05f * r, -0.05f * r), new Vector3(0.44f * r, 0.03f * r, 0.44f * r), new Vector3(0f, 0f, 90f), false);
        }
        surface = Surface.Metal;
        Vector3 bend = new Vector3(-0.98f * r, -0.42f * r, 0.5f * r);
        Rod("Mic Boom", Shade.Dark, new Vector3(-1.12f * r, -0.18f * r, 0.12f * r), bend, 0.03f * r);
        Rod("Mic Boom", Shade.Dark, bend, new Vector3(-0.56f * r, -0.62f * r, 0.84f * r), 0.03f * r);
        surface = Surface.Knit;
        Primitive("Mic", PrimitiveType.Sphere, Shade.Charcoal, new Vector3(-0.54f * r, -0.63f * r, 0.86f * r), new Vector3(0.11f * r, 0.09f * r, 0.13f * r), Vector3.zero, false);
        surface = Surface.Metal;
        Primitive("Strobe Housing", PrimitiveType.Cylinder, Shade.Dark, new Vector3(1.1f * r, 0.2f * r, -0.28f * r), new Vector3(0.09f * r, 0.05f * r, 0.09f * r), Vector3.zero, false);
        surface = Surface.Glow;
        glowBoost = 1.6f;
        Renderer strobe = Primitive("Strobe", PrimitiveType.Sphere, Shade.White, new Vector3(1.1f * r, 0.27f * r, -0.28f * r), new Vector3(0.08f * r, 0.07f * r, 0.08f * r), Vector3.zero, false);
        HatMotion.Add(strobe.gameObject, HatMotion.Kind.Blink, Vector3.up, 1.2f, 0.12f);
    }

    // The Nightmare Sentinel (extract on Nightmare): the Sentinel's own helm. A dark hammered skull
    // with a crest in the player's colour, tall swept fins either side edged in glow, a visor slit
    // across the brow that a scan light sweeps along, a cracked core in the forehead pulsing with
    // corruption, and a bent, snapped antenna whose tip blinks
    private void BuildNightmareSentinel(float r)
    {
        Vector3 skull = new Vector3(1.1f * r, 1.12f * r, 1.1f * r);
        surface = Surface.Hammered;
        Crown(skull, Shade.Charcoal);
        surface = Surface.Metal;
        // Round the helmet's own edge
        Generated("Rim", Torus(0.08f), Shade.Main, new Vector3(0f, 0.235f * r, 0f), Vector3.one * (1.075f * r), Vector3.zero, false);
        Primitive("Crest", PrimitiveType.Sphere, Shade.Main, new Vector3(0f, 0.72f * r, -0.14f * r), new Vector3(0.09f * r, 1.06f * r, 1.9f * r), new Vector3(-4f, 0f, 0f), true);
        for (int i = 0; i < 3; i++)
        {
            Generated("Crest Spine", Frustum(0.1f, false), Shade.Charcoal, new Vector3(0f, (1.12f - 0.08f * i) * r, (-0.15f - 0.3f * i) * r),
                new Vector3(0.05f * r, (0.34f - 0.07f * i) * r, 0.12f * r), new Vector3(-40f - 10f * i, 0f, 0f), false);
        }

        // Swept fins, a tall one and a short one each side, each edged with a strip of glow
        float phase = Random.value;
        for (int s = -1; s <= 1; s += 2)
        {
            for (int f = 0; f < 2; f++)
            {
                float height = (f == 0 ? 1.0f : 0.62f) * r, depth = (f == 0 ? 0.36f : 0.26f) * r;
                const float taper = 0.12f;
                Transform fin = Pivot("Fin", new Vector3(s * (0.92f - 0.06f * f) * r, (0.38f - 0.08f * f) * r, (-0.08f - 0.36f * f) * r),
                    new Vector3(-28f - 8f * f, 0f, -s * (22f + 6f * f)));
                surface = Surface.Metal;
                Generated("Fin", Frustum(taper, false), Shade.Main, Vector3.zero, new Vector3(0.06f * r, height, depth), Vector3.zero, f == 0, fin);
                Vector3 edge = new Vector3(0f, height, depth * taper - depth);
                surface = Surface.Glow;
                glowBoost = 1.1f;
                Renderer strip = Primitive("Fin Edge", PrimitiveType.Cube, Shade.Light, new Vector3(0f, height * 0.5f, depth * (1f + taper) * 0.5f),
                    new Vector3(0.075f * r, edge.magnitude * 0.9f, 0.022f * r), Quaternion.FromToRotation(Vector3.up, edge).eulerAngles, false, fin);
                HatMotion.Add(strip.gameObject, HatMotion.Kind.Pulse, Vector3.up, 0.6f, 0.4f, phase + f * 0.3f);
            }
        }

        // The visor slit across the brow, with a scan light sweeping along it
        surface = Surface.Metal;
        const float slitY = 0.5f;
        float slitRadius = 1.1f * Mathf.Sqrt(1f - slitY * slitY / (1.12f * 1.12f)) * r + 0.02f * r;
        Generated("Visor Slit", Torus(0.1f, 130f), Shade.Dark, new Vector3(0f, slitY * r, 0f), new Vector3(slitRadius, 0.55f * r, slitRadius), new Vector3(0f, -25f, 0f), false);
        surface = Surface.Glow;
        glowBoost = 1.4f;
        const int lights = 9;
        for (int i = 0; i < lights; i++)
        {
            float a = Mathf.Lerp(35f, 145f, i / (lights - 1f));
            Vector3 outward = new Vector3(Mathf.Cos(a * Mathf.Deg2Rad), 0f, Mathf.Sin(a * Mathf.Deg2Rad));
            Renderer scan = Primitive("Scan Light", PrimitiveType.Cube, Shade.Light, outward * (slitRadius + 0.03f * r) + Vector3.up * (slitY * r),
                new Vector3(0.09f * r, 0.03f * r, 0.02f * r), Quaternion.LookRotation(outward).eulerAngles, false);
            HatMotion.Add(scan.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.55f, 0.18f, phase + i * 0.05f);
        }

        // The cracked core in the forehead, in a ring, with corruption cracks running from it
        surface = Surface.Metal;
        Vector3 coreAt = new Vector3(0f, 0.76f * r, 0.86f * r);
        Quaternion facing = Quaternion.LookRotation(coreAt.normalized) * Quaternion.Euler(90f, 0f, 0f);
        Generated("Core Ring", Torus(0.3f), Shade.Main, coreAt, Vector3.one * (0.13f * r), facing.eulerAngles, false);
        surface = Surface.Glow;
        glowBoost = 1.5f;
        Renderer core = Primitive("Core", PrimitiveType.Sphere, Shade.Light, coreAt + coreAt.normalized * (0.02f * r), new Vector3(0.16f * r, 0.16f * r, 0.08f * r), Quaternion.LookRotation(coreAt.normalized).eulerAngles, false);
        HatMotion.Add(core.gameObject, HatMotion.Kind.Pulse, Vector3.up, 1f, 0.5f);
        glowBoost = 0.9f;
        Vector3[] cracks = { new Vector3(0.45f, 0.9f, 0.62f), new Vector3(-0.5f, 0.85f, 0.6f), new Vector3(0.1f, 1.05f, 0.25f) };
        for (int i = 0; i < cracks.Length; i++)
        {
            Vector3 end = Vector3.Scale(cracks[i].normalized, skull) * 1.01f;
            Vector3 start = coreAt + (end - coreAt).normalized * (0.12f * r);
            Vector3 mid = Vector3.Scale(((start + end) * 0.5f).normalized, skull) * 1.012f;
            Renderer crack = Rod("Corruption Crack", Shade.Light, start, mid, 0.022f * r);
            HatMotion.Add(crack.gameObject, HatMotion.Kind.Flicker, Vector3.up, 4f + i, 0.3f);
            crack = Rod("Corruption Crack", Shade.Light, mid, end, 0.016f * r);
            HatMotion.Add(crack.gameObject, HatMotion.Kind.Flicker, Vector3.up, 5f + i, 0.3f);
        }

        // The antenna: up from behind the left fin, bent over and snapped, its tip still blinking
        surface = Surface.Metal;
        Vector3 a0 = new Vector3(-0.5f * r, 0.95f * r, -0.5f * r), a1 = new Vector3(-0.58f * r, 1.5f * r, -0.62f * r), a2 = new Vector3(-0.86f * r, 1.62f * r, -0.5f * r);
        Primitive("Antenna Base", PrimitiveType.Cylinder, Shade.Main, a0, new Vector3(0.1f * r, 0.04f * r, 0.1f * r), Quaternion.FromToRotation(Vector3.up, a0.normalized).eulerAngles, false);
        Rod("Antenna", Shade.Dark, a0, a1, 0.035f * r);
        Primitive("Antenna Kink", PrimitiveType.Sphere, Shade.Dark, a1, Vector3.one * (0.045f * r), Vector3.zero, false);
        Rod("Antenna", Shade.Dark, a1, a2, 0.028f * r);
        surface = Surface.Glow;
        glowBoost = 1.5f;
        Renderer tip = Primitive("Antenna Tip", PrimitiveType.Sphere, Shade.Light, a2, Vector3.one * (0.06f * r), Vector3.zero, false);
        HatMotion.Add(tip.gameObject, HatMotion.Kind.Blink, Vector3.up, 1.4f, 0.2f);
    }

    // Patient Zero's crown (Operation: Patient Zero), torn off the boss: a cracked hammered band
    // trimmed in the player's colour over a dark felt cap, seven crooked shards bent out of true (one
    // snapped short, its end still burning), corruption veins flickering up them, a core gem held in
    // claws at the front, and splinters circling slowly overhead
    private void BuildPatientZeroCrown(float r)
    {
        const float bottom = 0.28f, height = 0.32f, radius = 0.98f, flare = 1.05f;
        float top = (bottom + height) * r;
        surface = Surface.Felt;
        Generated("Cap", Dome(), Shade.Dark, new Vector3(0f, bottom * r, 0f), new Vector3(0.94f * r, 0.8f * r, 0.94f * r), Vector3.zero, false);
        surface = Surface.Hammered;
        Line(Generated("Band", Frustum(flare, false), Shade.Charcoal, new Vector3(0f, bottom * r, 0f), new Vector3(radius * r, height * r, radius * r), Vector3.zero, true), Frustum(flare, false, true));
        surface = Surface.Metal;
        Generated("Lower Rim", Torus(0.06f), Shade.Main, new Vector3(0f, bottom * r, 0f), Vector3.one * (radius * 1.01f * r), Vector3.zero, false);
        Generated("Upper Rim", Torus(0.05f), Shade.Main, new Vector3(0f, top, 0f), Vector3.one * (radius * flare * 1.01f * r), Vector3.zero, false);

        // Cracks across the band, the corruption glowing through
        surface = Surface.Glow;
        glowBoost = 0.8f;
        for (int i = 0; i < 5; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 72f * i + 20f, 0f);
            Vector3 at = around * Vector3.forward * (radius * 1.04f * r) + Vector3.up * ((bottom + height * (0.4f + 0.12f * (i % 2))) * r);
            Renderer crack = Primitive("Band Crack", PrimitiveType.Cube, Shade.Light, at, new Vector3(0.022f * r, height * 0.75f * r, 0.015f * r),
                (around * Quaternion.Euler(0f, 0f, i % 2 == 0 ? 24f : -18f)).eulerAngles, false);
            HatMotion.Add(crack.gameObject, HatMotion.Kind.Flicker, Vector3.up, 5f + i, 0.3f);
        }

        // Seven crooked shards, each bent its own way; one snapped short
        float[] tall = { 0.72f, 0.42f, 0.6f, 0.22f, 0.8f, 0.38f, 0.54f };
        for (int i = 0; i < tall.Length; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 360f * i / tall.Length + (i % 2 == 0 ? 7f : -8f), 0f);
            Vector3 outward = around * Vector3.forward, sideways = around * Vector3.right;
            float bend = (i % 3 - 1) * 0.35f, length = tall[i] * r;
            Vector3 root = outward * (radius * flare * 0.98f * r) + Vector3.up * (top - 0.04f * r);
            Vector3 rise = (Vector3.up + outward * 0.35f).normalized;
            if (i == 3)
            {
                surface = Surface.Hammered;
                Generated("Snapped Shard", Frustum(0.6f, true), Shade.Charcoal, root, new Vector3(0.1f * r, length, 0.1f * r), Quaternion.FromToRotation(Vector3.up, rise).eulerAngles, true);
                surface = Surface.Glow;
                glowBoost = 1.4f;
                Renderer ember = Primitive("Burning End", PrimitiveType.Sphere, Shade.Light, root + rise * (length + 0.005f * r), new Vector3(0.11f * r, 0.035f * r, 0.11f * r), Quaternion.FromToRotation(Vector3.up, rise).eulerAngles, false);
                HatMotion.Add(ember.gameObject, HatMotion.Kind.Pulse, Vector3.up, 2.2f, 0.6f);
                continue;
            }
            Vector3[] ways = { rise, Vector3.up + outward * 0.15f + sideways * bend, Vector3.up * 0.8f + outward * 0.3f - sideways * bend * 0.6f };
            float[] lengths = { length * 0.45f, length * 0.33f, length * 0.32f };
            surface = Surface.Hammered;
            Horn("Shard", root, ways, lengths, 0.1f * r, Shade.Charcoal, true);
            surface = Surface.Glow;
            glowBoost = 0.9f;
            Renderer vein = Primitive("Vein", PrimitiveType.Cube, Shade.Light, root + rise * (lengths[0] * 0.5f) + outward * (0.07f * r),
                new Vector3(0.022f * r, lengths[0] * 0.85f, 0.015f * r), Quaternion.LookRotation(Vector3.ProjectOnPlane(outward, rise), rise).eulerAngles, false);
            HatMotion.Add(vein.gameObject, HatMotion.Kind.Flicker, Vector3.up, 4f + i, 0.35f);
        }

        // The core gem at the front, held in two claws
        Vector3 front = Vector3.forward * (radius * 1.07f * r) + Vector3.up * ((bottom + height * 0.5f) * r);
        surface = Surface.Metal;
        Primitive("Setting", PrimitiveType.Cylinder, Shade.Main, front - Vector3.forward * (0.015f * r), new Vector3(0.26f * r, 0.02f * r, 0.3f * r), new Vector3(90f, 0f, 0f), false);
        for (int s = -1; s <= 1; s += 2)
        {
            Horn("Claw", front + new Vector3(0.13f * s * r, -0.12f * r, 0f), new[] { new Vector3(-0.15f * s, 1f, 0.45f), new Vector3(-0.9f * s, 0.5f, 0.2f) },
                new[] { 0.14f * r, 0.08f * r }, 0.035f * r, Shade.Main, false);
        }
        surface = Surface.Glow;
        glowBoost = 1.5f;
        Renderer core = Primitive("Core", PrimitiveType.Sphere, Shade.Light, front + Vector3.forward * (0.02f * r), new Vector3(0.19f * r, 0.23f * r, 0.1f * r), Vector3.zero, false);
        HatMotion.Add(core.gameObject, HatMotion.Kind.Pulse, Vector3.up, 1.1f, 0.5f);

        // Splinters circling overhead (none on a ragdoll's hat)
        if (solid) return;
        Transform orbit = Pivot("Splinters", new Vector3(0f, top + 0.78f * r, 0f));
        HatMotion.Add(orbit.gameObject, HatMotion.Kind.Spin, Vector3.up, -20f);
        for (int i = 0; i < 5; i++)
        {
            float a = i * 72f * Mathf.Deg2Rad;
            Transform splinter = Pivot("Splinter", new Vector3(Mathf.Cos(a), 0.15f * Mathf.Sin(a * 2f), Mathf.Sin(a)) * (0.42f * r), Vector3.zero, orbit);
            HatMotion.Add(splinter.gameObject, HatMotion.Kind.Bob, Vector3.up, 0.6f, 0.04f * r);
            surface = Surface.Hammered;
            Primitive("Splinter", PrimitiveType.Cube, Shade.Charcoal, Vector3.zero, new Vector3(0.05f * r, 0.15f * r, 0.035f * r), new Vector3(25f * i, 40f * i, 30f), false, splinter);
            surface = Surface.Glow;
            glowBoost = 1.2f;
            Renderer glint = Primitive("Splinter Glow", PrimitiveType.Sphere, Shade.Light, Vector3.up * (0.08f * r), Vector3.one * (0.035f * r), Vector3.zero, false, splinter);
            HatMotion.Add(glint.gameObject, HatMotion.Kind.Twinkle, Vector3.up, 1.2f, 0.7f);
        }
    }

    // A rod (a thin cylinder) from one point to another, thickness across
    private Renderer Rod(string name, Shade shade, Vector3 from, Vector3 to, float thickness, bool collide = false, Transform parent = null)
    {
        Vector3 way = to - from;
        return Primitive(name, PrimitiveType.Cylinder, shade, (from + to) * 0.5f, new Vector3(thickness, way.magnitude * 0.5f, thickness),
            Quaternion.FromToRotation(Vector3.up, way).eulerAngles, collide, parent);
    }

    // A royal crown: a velvet cap bulging up inside a tall metal band with a rolled rim at the top
    // and bottom and square gems round it, and flat points splaying out from its top edge: broad
    // blades with an oval gem and a three-lobed tip, between tall thin spikes
    private void BuildCrown(float r)
    {
        const float bottom = 0.3f, height = 0.38f, radius = 0.98f, flare = 1.03f;
        const int points = 8;
        float chasePhase = Random.value;
        float top = (bottom + height) * r;
        float rim = radius * flare * r;

        // The velvet cap, in the dark shade, filling the band and bulging up above it
        surface = Surface.Felt;
        Generated("Cap", Dome(), Shade.Dark, new Vector3(0f, bottom * r, 0f), new Vector3(0.95f * r, 0.86f * r, 0.95f * r), Vector3.zero, false);

        // The band, metal in the player's colour, with a rolled rim round its top and bottom edges
        surface = Surface.Metal;
        Line(Generated("Band", Frustum(flare, false), Shade.Main, new Vector3(0f, bottom * r, 0f), new Vector3(radius * r, height * r, radius * r), Vector3.zero, true), Frustum(flare, false, true));
        Generated("Rim", Torus(0.05f), Shade.Dark, new Vector3(0f, bottom * r, 0f), Vector3.one * (radius * 1.01f * r), Vector3.zero, false);
        Generated("Rim", Torus(0.05f), Shade.Dark, new Vector3(0f, top, 0f), Vector3.one * (rim * 1.01f), Vector3.zero, false);

        for (int i = 0; i < points; i++)
        {
            float angle = 360f * i / points;
            Quaternion around = Quaternion.Euler(0f, angle, 0f);
            Vector3 outward = around * Vector3.forward;
            Vector3 sideways = around * Vector3.right;

            // A square gem on the band between each pair of points, set on a corner
            surface = Surface.Glow;
            glowBoost = 0.55f;
            Quaternion between = Quaternion.Euler(0f, angle + 180f / points, 0f);
            Vector3 gemAt = between * Vector3.forward * (radius * (1f + (flare - 1f) * 0.5f) * r) + Vector3.up * ((bottom + height * 0.5f) * r);
            Renderer bandGem = Primitive("Gem", PrimitiveType.Cube, Shade.Light, gemAt, new Vector3(0.16f * r, 0.16f * r, 0.07f * r), (between * Quaternion.Euler(0f, 0f, 45f)).eulerAngles, false);
            HatMotion.Add(bandGem.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.45f, 0.22f, chasePhase - i / (float)points);

            // The points: flattened cones standing on the band's top edge, splaying outwards
            surface = Surface.Metal;
            bool blade = i % 2 == 0;
            Quaternion tilt = around * Quaternion.Euler(blade ? 8f : 12f, 0f, 0f);
            Vector3 basePoint = outward * (rim * 0.98f) + Vector3.up * (top - 0.03f * r);
            Vector3 up = tilt * Vector3.up, front = tilt * Vector3.forward;
            if (blade)
            {
                const float tall = 0.5f, wide = 0.16f, deep = 0.085f, taper = 0.2f;
                Generated("Point", Frustum(taper, false), Shade.Main, basePoint, new Vector3(wide * r, tall * r, deep * r), tilt.eulerAngles, true);
                // An oval gem low on the blade's face
                surface = Surface.Plastic;
                float faceDepth = deep * (1f - (1f - taper) * 0.3f) * r;
                Primitive("Gem", PrimitiveType.Sphere, Shade.Light, basePoint + up * (0.15f * r) + front * faceDepth, new Vector3(0.12f * r, 0.19f * r, 0.075f * r), tilt.eulerAngles, false);
                // A three-lobed tip: a tall middle leaf, a smaller one each side, and a gem in its middle
                surface = Surface.Metal;
                Vector3 tip = basePoint + up * (tall * r);
                Primitive("Tip", PrimitiveType.Sphere, Shade.Main, tip + up * (0.07f * r), new Vector3(0.12f * r, 0.2f * r, 0.045f * r), tilt.eulerAngles, true);
                for (int s = -1; s <= 1; s += 2)
                {
                    Primitive("Leaf", PrimitiveType.Sphere, Shade.Main, tip + up * (0.03f * r) + sideways * (0.08f * r * s), new Vector3(0.1f * r, 0.07f * r, 0.04f * r), (tilt * Quaternion.Euler(0f, 0f, -30f * s)).eulerAngles, false);
                }
                // The tip's gem glints now and then
                surface = Surface.Glow;
                Renderer glint = Primitive("Gem", PrimitiveType.Sphere, Shade.Light, tip + up * (0.07f * r) + front * (0.02f * r), new Vector3(0.06f * r, 0.08f * r, 0.03f * r), tilt.eulerAngles, false);
                HatMotion.Add(glint.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.45f, 0.18f, chasePhase - i / (float)points);
            }
            else
            {
                const float tall = 0.64f;
                Generated("Spike", Frustum(0.3f, false), Shade.Main, basePoint, new Vector3(0.055f * r, tall * r, 0.035f * r), tilt.eulerAngles, true);
                Primitive("Tip", PrimitiveType.Sphere, Shade.Main, basePoint + up * ((tall + 0.04f) * r), new Vector3(0.07f * r, 0.13f * r, 0.035f * r), tilt.eulerAngles, true);
            }
        }
    }

    // A halo: a glowing ring floating above the head, bobbing gently and rocking a little, with its
    // glow slowly breathing and a few glints running round it
    private void BuildHalo(float r)
    {
        surface = Surface.Glow;
        // The brightest glow of any hat: it should bloom round the drone's head
        glowBoost = 2f;
        if (solid)
        {
            Generated("Ring", Torus(0.17f), Shade.Light, new Vector3(0f, 1.42f * r, 0f), Vector3.one * (0.78f * r), new Vector3(-8f, 0f, 0f), true);
            return;
        }
        Transform halo = Pivot("Halo", new Vector3(0f, 1.42f * r, 0f), new Vector3(-8f, 0f, 0f));
        HatMotion.Add(halo.gameObject, HatMotion.Kind.Bob, Vector3.up, 0.45f, 0.05f * r);
        Transform rock = Pivot("Rock", Vector3.zero, Vector3.zero, halo);
        HatMotion.Add(rock.gameObject, HatMotion.Kind.Sweep, Vector3.forward, 0.3f, 5f);
        Renderer ring = Generated("Ring", Torus(0.19f), Shade.Light, Vector3.zero, Vector3.one * (0.78f * r), Vector3.zero, false, rock);
        HatMotion.Add(ring.gameObject, HatMotion.Kind.Pulse, Vector3.up, 0.35f, 0.15f);
        // Segments rotate above the continuous ring, so the halo remains readable when dim.
        surface = Surface.Glow;
        glowBoost = 1.7f;
        Transform segments = Pivot("Halo Segments", Vector3.zero, Vector3.zero, rock);
        HatMotion.Add(segments.gameObject, HatMotion.Kind.Spin, Vector3.up, -42f);
        float phase = Random.value;
        for (int i = 0; i < 4; i++)
        {
            Renderer arc = Generated("Energy Segment", Torus(0.065f, 62f), Shade.Light, Vector3.up * (0.09f * r),
                Vector3.one * (0.86f * r), new Vector3(0f, i * 90f, 0f), false, segments);
            HatMotion.Add(arc.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.6f, 0.3f, phase - i * 0.25f);
        }
        // The glints brighter still
        glowBoost = 2.6f;
        Transform glints = Pivot("Glints", Vector3.zero, Vector3.zero, rock);
        glints.gameObject.AddComponent<HatSpinner>().SetSteady(70f);
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.PI * 2f / 3f;
            Renderer glint = Generated("Glint", SparkMesh(), Shade.Light, new Vector3(Mathf.Cos(a), 0.12f, Mathf.Sin(a)) * (0.78f * r), Vector3.one * (0.07f * r), new Vector3(0f, 90f - a * Mathf.Rad2Deg, 0f), false, glints);
            HatMotion.Add(glint.gameObject, HatMotion.Kind.Twinkle, Vector3.up, 1.5f, 0.8f);
        }
    }

    // A big gamer headset: a chunky padded band over the head from ear to ear, a large round cup over
    // each of the drone's ear pods with a soft cushion against the head, a glowing ring on the outside
    // that slowly pulses, and a microphone on a boom in front of the mouth
    private void BuildHeadset(float r)
    {
        const float band = 1.17f; // the band's radius, round the head's centre
        const float cupX = 1.08f, cupSize = 0.88f, cupDepth = 0.21f;
        surface = Surface.Plastic;
        // Half a ring, stood up across the head, with a cushion along its top
        Generated("Band", Torus(0.16f, 180f), Shade.Dark, Vector3.zero, Vector3.one * (band * r), new Vector3(-90f, 0f, 0f), true);
        surface = Surface.Satin;
        Generated("Cushion", Torus(0.28f, 80f), Shade.Main, Vector3.zero, Vector3.one * ((band - 0.06f) * r), (Quaternion.Euler(-90f, 0f, 0f) * Quaternion.Euler(0f, -50f, 0f)).eulerAngles, false);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 axis = new Vector3(0f, 0f, 90f);
            surface = Surface.Plastic;
            // The band slides into a yoke on top of each cup
            Primitive("Yoke", PrimitiveType.Cube, Shade.Dark, new Vector3(cupX * r * side, 0.42f * r, 0f), new Vector3(0.1f * r, 0.22f * r, 0.18f * r), Vector3.zero, false);
            Primitive("Cup", PrimitiveType.Cylinder, Shade.Main, new Vector3(cupX * r * side, 0f, 0f), new Vector3(cupSize * r, 0.5f * cupDepth * r, cupSize * r), axis, true);
            Generated("Cup Rim", Torus(0.14f), Shade.Dark, new Vector3((cupX + 0.5f * cupDepth) * r * side, 0f, 0f), Vector3.one * (0.48f * cupSize * r), axis, false);
            // The cushion between the cup and the head
            surface = Surface.Knit;
            Generated("Ear Cushion", Torus(0.32f), Shade.Dark, new Vector3((cupX - 0.5f * cupDepth - 0.02f) * r * side, 0f, 0f), Vector3.one * (0.4f * cupSize * r), axis, false);
            // A thin glowing ring on the outside of the cup, round a dark centre
            surface = Surface.Glow;
            Renderer ring = Generated("Light", Torus(0.09f), Shade.Light, new Vector3((cupX + 0.5f * cupDepth + 0.005f) * r * side, 0f, 0f), Vector3.one * (0.3f * cupSize * r), axis, false);
            HatMotion.Add(ring.gameObject, HatMotion.Kind.Pulse, Vector3.up, 0.5f, 0.25f);
            surface = Surface.Plastic;
            Primitive("Cup Plate", PrimitiveType.Cylinder, Shade.Dark, new Vector3((cupX + 0.5f * cupDepth) * r * side, 0f, 0f), new Vector3(0.5f * cupSize * r, 0.01f * r, 0.5f * cupSize * r), axis, false);
            surface = Surface.Glow;
            for (int bar = -1; bar <= 1; bar++)
            {
                Renderer led = Primitive("Equalizer", PrimitiveType.Cube, Shade.Light,
                    new Vector3((cupX + 0.5f * cupDepth + 0.014f) * r * side, 0f, bar * 0.085f * r),
                    new Vector3(0.018f * r, (0.19f - 0.045f * Mathf.Abs(bar)) * r, 0.042f * r), Vector3.zero, false);
                HatMotion.Add(led.gameObject, HatMotion.Kind.Equalizer, Vector3.up, 3f, 0.8f);
            }
        }
        // The microphone: a boom from the left cup forward and down to the mouth, with a foam ball
        surface = Surface.Plastic;
        Vector3 boomFrom = new Vector3(-(cupX + 0.05f) * r, -0.1f * r, 0.2f * r);
        Vector3 boomTo = new Vector3(-0.6f * r, -0.52f * r, 0.9f * r);
        Primitive("Boom", PrimitiveType.Cylinder, Shade.Dark, (boomFrom + boomTo) * 0.5f, new Vector3(0.05f * r, 0.5f * (boomTo - boomFrom).magnitude, 0.05f * r), Quaternion.FromToRotation(Vector3.up, boomTo - boomFrom).eulerAngles, false);
        surface = Surface.Knit;
        Primitive("Mic", PrimitiveType.Sphere, Shade.Dark, boomTo, Vector3.one * (0.16f * r), Vector3.zero, false);
        surface = Surface.Glow;
        Renderer onAir = Primitive("Mic Light", PrimitiveType.Sphere, Shade.Light, boomFrom + (boomTo - boomFrom) * 0.25f + new Vector3(0f, 0.035f * r, 0f), Vector3.one * (0.04f * r), Vector3.zero, false);
        HatMotion.Add(onAir.gameObject, HatMotion.Kind.Blink, Vector3.up, 0.7f, 0.5f);
    }

    // A traffic cone sitting on the head: a square base, the cone with a lip round its top, and two
    // shiny stripes round it. It wobbles as the player moves.
    private void BuildTrafficCone(float r)
    {
        // Pulled down over the head to just above the face, wide enough for the head inside it
        const float sit = 0.3f, radius = 1.02f, height = 1.48f, top = 0.15f;
        // A ragdoll's cone stays put: its colliders can't move inside the falling hat
        Transform cone = transform;
        if (!solid)
        {
            cone = Pivot("Wobble", new Vector3(0f, sit * r, 0f));
            HatDangle.Add(cone.gameObject, Vector3.up, height * r, 650f, 0f, 5.5f);
        }
        Vector3 at = solid ? new Vector3(0f, sit * r, 0f) : Vector3.zero;
        surface = Surface.Plastic;
        // The square base: a frame round the cone's open bottom, so it's hollow seen from below
        const float baseSize = 2.18f, bar = (baseSize - 2f * radius) / 2f + 0.03f;
        for (int side = -1; side <= 1; side += 2)
        {
            Primitive("Base", PrimitiveType.Cube, Shade.Dark, at + new Vector3(0f, 0f, (baseSize - bar) * 0.5f * side * r), new Vector3(baseSize * r, 0.08f * r, bar * r), Vector3.zero, true, cone);
            Primitive("Base", PrimitiveType.Cube, Shade.Dark, at + new Vector3((baseSize - bar) * 0.5f * side * r, 0f, 0f), new Vector3(bar * r, 0.08f * r, (baseSize - 2f * bar) * r), Vector3.zero, true, cone);
            // Corner pieces, filling the square between the frame and the cone
            for (int other = -1; other <= 1; other += 2)
            {
                Primitive("Base Corner", PrimitiveType.Cube, Shade.Dark, at + new Vector3(0.85f * side * r, 0f, 0.85f * other * r), new Vector3(0.3f * r, 0.08f * r, 0.3f * r), Vector3.zero, false, cone);
            }
        }
        Generated("Base Lip", Frustum(0.9f, false), Shade.Dark, at + new Vector3(0f, 0.04f * r, 0f), new Vector3((radius + 0.08f) * r, 0.06f * r, (radius + 0.08f) * r), Vector3.zero, false, cone);
        Line(Generated("Cone", Frustum(top, true), Shade.Main, at + new Vector3(0f, 0.04f * r, 0f), new Vector3(radius * r, height * r, radius * r), Vector3.zero, true, cone), Frustum(top, true, true));
        Generated("Top Lip", Torus(0.3f), Shade.Main, at + new Vector3(0f, (0.04f + height) * r, 0f), Vector3.one * (radius * top * r), Vector3.zero, false, cone);
        surface = Surface.Satin;
        Stripe("Stripe", Shade.Light, at.y + 0.04f * r, radius * r, top, height * r, 0.42f * r, 0.64f * r, 1f, cone);
        Stripe("Stripe", Shade.Light, at.y + 0.04f * r, radius * r, top, height * r, 0.88f * r, 1.06f * r, 1f, cone);
    }

    // A toadstool: the drone's head is its stalk, with a pale skirt round it, and on top sits a tall
    // bell-shaped cap with a rolled lip, raised white warts and pleated gills underneath. A
    // little one sprouts from its side and nods as the player moves.
    private void BuildToadstool(float r)
    {
        const float stretch = 1.24f;
        // The bell, a radians round and t from its lip (0) to its top
        Vector3 Bell(float a, float t)
        {
            float lip = Mathf.Clamp01(1f - t / 0.18f), up = Mathf.Lerp(-0.12f, 1f, t);
            float ring = 1.42f * Mathf.Sqrt(Mathf.Max(0f, 1f - up * up)) * (1f - 0.2f * Mathf.Max(0f, up) * (1f - up)) - 0.05f * lip * lip;
            float wave = 0.035f * lip * Mathf.Cos(5f * a);
            return new Vector3((ring + wave) * Mathf.Sin(a), stretch * up + wave - 0.05f * lip, (ring + wave) * Mathf.Cos(a));
        }
        surface = Surface.Felt;
        Generated("Stalk", SculptedShell("Toadstool Stalk", (a, t) =>
        {
            float rise = Mathf.Min(1f, t / 0.875f);
            return new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * (Mathf.Lerp(0.95f, 0.8f, rise) * (t > 0.99f ? 0f : 1f)) + Vector3.up * Mathf.Lerp(0.4f, 0.82f, rise);
        }), Shade.Cream, Vector3.zero, Vector3.one * r, Vector3.zero, false);
        // The ragged skirt left round the stalk
        Generated("Skirt", SculptedShell("Toadstool Skirt", (a, t) =>
        {
            float hem = (1f - t) * (1f - t), ring = t > 0.99f ? 0f : Mathf.Lerp(0.84f, 1.14f + 0.05f * Mathf.Cos(9f * a), hem);
            return new Vector3(ring * Mathf.Sin(a), 0.62f - 0.2f * hem - 0.035f * hem * Mathf.Cos(9f * a), ring * Mathf.Cos(a));
        }), Shade.White, Vector3.zero, Vector3.one * r, Vector3.zero, false);

        Transform cap = Pivot("Mushroom", Vector3.up * (0.86f * r));
        if (!solid) HatDangle.Add(cap.gameObject, Vector3.up, stretch * r, 900f, 0f, 9f);
        Generated("Canopy", SculptedShell("Toadstool Bell", Bell), Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, true, cap);
        Generated("Gills", SculptedShell("Toadstool Gills", (a, t) =>
        {
            Vector3 lip = Bell(a, 0f) * (1f - t);
            return new Vector3(lip.x, Mathf.Lerp(Bell(a, 0f).y, 0.12f, t) + 0.06f * Mathf.Sin(Mathf.PI * t) * Mathf.Cos(24f * a), lip.z);
        }), Shade.Cream, Vector3.zero, Vector3.one * r, Vector3.zero, false, cap);
        // Warts: degrees round from the front, how far up the bell, and how wide
        Vector3[] warts =
        {
            new Vector3(-16f, 0.47f, 0.5f), new Vector3(32f, 0.27f, 0.36f), new Vector3(-58f, 0.24f, 0.4f), new Vector3(72f, 0.5f, 0.46f), new Vector3(20f, 0.76f, 0.34f),
            new Vector3(118f, 0.25f, 0.42f), new Vector3(150f, 0.56f, 0.48f), new Vector3(190f, 0.27f, 0.38f), new Vector3(232f, 0.5f, 0.44f), new Vector3(262f, 0.24f, 0.34f), new Vector3(200f, 0.8f, 0.3f)
        };
        Vector3 Out(float a, float t) => Vector3.Cross(Bell(a + 0.02f, t) - Bell(a - 0.02f, t), Bell(a, t + 0.01f) - Bell(a, t - 0.01f)).normalized;
        foreach (Vector3 wart in warts)
        {
            float a = wart.x * Mathf.Deg2Rad;
            Primitive("Wart", PrimitiveType.Sphere, Shade.White, Bell(a, wart.y) * r, new Vector3(wart.z, 0.17f, wart.z * 0.9f) * r, Quaternion.FromToRotation(Vector3.up, Out(a, wart.y)).eulerAngles, false, cap);
        }
        SmallToadstool(r, Bell(0.9f, 0.72f), Out(0.9f, 0.72f) + Vector3.up * 0.7f, 0.42f, 0.5f, cap);
    }

    // A little toadstool sprouting from at the way way, in head radii: how tall its stalk is and how wide its cap
    private void SmallToadstool(float r, Vector3 at, Vector3 way, float tall, float wide, Transform parent)
    {
        Transform sprout = Pivot("Sprout", at * r, Quaternion.FromToRotation(Vector3.up, way).eulerAngles, parent);
        if (!solid) HatDangle.Add(sprout.gameObject, way, tall * r, 320f, 0f, 5f);
        Generated("Sprout Stalk", Frustum(0.7f, false), Shade.Cream, Vector3.zero, new Vector3(0.24f * wide, tall, 0.24f * wide) * r, Vector3.zero, false, sprout);
        Generated("Sprout Cap", Dome(), Shade.Main, Vector3.up * ((tall - 0.25f * wide) * r), new Vector3(0.62f, 0.7f, 0.62f) * (wide * r), Vector3.zero, false, sprout);
        for (int i = 0; i < 4; i++)
        {
            Vector3 outward = Quaternion.Euler(0f, 25f + 100f * i, 0f) * new Vector3(0f, 0.75f, i == 3 ? 0.1f : 0.62f).normalized;
            Primitive("Sprout Wart", PrimitiveType.Sphere, Shade.White, (Vector3.up * (tall - 0.25f * wide) + Vector3.Scale(outward, new Vector3(0.62f, 0.7f, 0.62f)) * wide) * r,
                new Vector3(0.28f, 0.1f, 0.28f) * (wide * r), Quaternion.FromToRotation(Vector3.up, outward).eulerAngles, false, sprout);
        }
    }

    // Alien feelers: a band over the head with two thick curling stalks that boing about as the player
    // moves, ringed like a bug's, each with a big glowing ball on its tip that pulses
    private void BuildAntenna(float r)
    {
        surface = Surface.Plastic;
        Generated("Headband", Torus(0.12f, 180f), Shade.Dark, Vector3.zero, Vector3.one * (1.03f * r), new Vector3(-90f, 0f, 0f), false);
        Vector3 Stalk(float t) => new Vector3(0.12f * t + 0.5f * t * t, 1.15f * t - 0.2f * t * t, 0.22f * Mathf.Sin(Mathf.PI * t));
        for (int side = -1; side <= 1; side += 2)
        {
            float s = side;
            Vector3 way = new Vector3(0.42f * side, 0.9f, 0f).normalized;
            Primitive("Socket", PrimitiveType.Sphere, Shade.Dark, way * (1.0f * r), new Vector3(0.4f, 0.26f, 0.4f) * r, Quaternion.FromToRotation(Vector3.up, way).eulerAngles, true);
            Transform feeler = Pivot("Feeler", way * (1.02f * r));
            HatDangle.Add(feeler.gameObject, Vector3.up, 1.1f * r, 320f, 0.02f, 4f);
            Generated("Stalk", SculptedShell("Feeler " + side, (a, t) =>
            {
                Vector3 at = Stalk(t), along = (Stalk(t + 0.01f) - Stalk(t - 0.01f)).normalized, across = Vector3.Cross(along, Vector3.forward).normalized;
                Vector3 point = at + (across * Mathf.Cos(a * s) + Vector3.Cross(across, along) * Mathf.Sin(a * s)) * (t > 0.99f ? 0f : Mathf.Lerp(0.11f, 0.065f, t));
                return new Vector3(point.x * s, point.y, point.z);
            }), Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, false, feeler);
            for (int i = 1; i <= 3; i++)
            {
                float t = 0.22f * i;
                Vector3 at = Stalk(t), along = Stalk(t + 0.01f) - Stalk(t - 0.01f);
                Generated("Ring", Torus(0.5f), Shade.Light, new Vector3(at.x * side, at.y, at.z) * r, Vector3.one * (Mathf.Lerp(0.11f, 0.065f, t) * r),
                    Quaternion.FromToRotation(Vector3.up, new Vector3(along.x * side, along.y, along.z)).eulerAngles, false, feeler);
            }
            surface = Surface.Glow;
            Vector3 end = Stalk(1f);
            Renderer tip = Primitive("Tip", PrimitiveType.Sphere, Shade.Main, new Vector3(end.x * side, end.y, end.z) * r, Vector3.one * (0.4f * r), Vector3.zero, false, feeler);
            HatMotion.Add(tip.gameObject, HatMotion.Kind.Pulse, Vector3.up, 0.9f, 0.45f);
            surface = Surface.Plastic;
        }
        StillBox(new Vector3(0f, 1.57f * r, 0.09f * r), new Vector3(1.9f * r, 1.08f * r, 0.45f * r));
    }

    // A plunger stuck to the top of the head: a rubber cup with a rolled rim and a wooden handle
    // leaning a little to one side, which wobbles about as the player moves
    private void BuildPlunger(float r)
    {
        const float cupY = 0.72f, cupHeight = 0.38f, handle = 1.02f;
        surface = Surface.Plastic;
        Line(Generated("Cup", Dome(), Shade.Main, new Vector3(0f, cupY * r, 0f), new Vector3(0.62f * r, cupHeight * r, 0.62f * r), Vector3.zero, true), LiningDome());
        Generated("Cup Rim", Torus(0.14f), Shade.Dark, new Vector3(0f, (cupY + 0.2f * cupHeight) * r, 0f), Vector3.one * (0.6f * r), Vector3.zero, false);
        Vector3 cupTop = new Vector3(0f, (cupY + cupHeight - 0.02f) * r, 0f);
        Generated("Cup Neck", Frustum(0.7f, false), Shade.Main, cupTop - new Vector3(0f, 0.04f * r, 0f), new Vector3(0.13f * r, 0.12f * r, 0.13f * r), Vector3.zero, false);
        Vector3 euler = new Vector3(4f, 0f, -8f);
        Vector3 up = Quaternion.Euler(euler) * Vector3.up;
        Transform stick = transform;
        Vector3 at = cupTop;
        Vector3 along = up;
        Vector3 stickEuler = euler;
        if (!solid)
        {
            stick = Pivot("Handle", cupTop, euler);
            HatDangle.Add(stick.gameObject, up, handle * r, 600f, 0.02f, 7f);
            at = Vector3.zero;
            along = Vector3.up;
            stickEuler = Vector3.zero;
        }
        surface = Surface.Satin;
        Primitive("Handle", PrimitiveType.Cylinder, Shade.Light, at + along * (0.5f * handle * r), new Vector3(0.17f * r, 0.5f * handle * r, 0.17f * r), stickEuler, solid, stick);
        Primitive("Knob", PrimitiveType.Sphere, Shade.Dark, at + along * (handle * r), Vector3.one * (0.23f * r), Vector3.zero, false, stick);
        surface = Surface.Metal;
        Primitive("Ferrule", PrimitiveType.Cylinder, Shade.Dark, at + along * (0.06f * r), new Vector3(0.16f * r, 0.06f * r, 0.16f * r), stickEuler, false, stick);
    }

    // A cowboy hat: a tall crown, longer front to back, with a deep crease down the middle of its top
    // between two rounded ridges, a band with a buckle, on a wide brim that sweeps up hard at the
    // sides and dips a little at the front and back
    private void BuildCowboyHat(float r)
    {
        const float sit = 0.38f; // just above the face, so the crown is wide enough for the head inside it
        const float crownX = 0.97f, crownZ = 1.08f, crownTop = 0.78f, crownHeight = 0.82f;
        float crownFoot = (sit - 0.02f) * r;
        surface = Surface.Felt;
        BrimShape brim = new BrimShape { innerX = 0.95f, innerZ = 1.06f, outerX = 1.48f, outerZ = 1.65f, sideCurl = 0.48f, frontCurl = -0.1f, power = 2f, thickness = 0.075f };
        Transform flex = Pivot("Brim Flex", new Vector3(0f, sit * r, 0f));
        Generated("Brim", BrimMesh(brim), Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, true, flex);
        if (!solid) HatMotion.Add(flex.gameObject, HatMotion.Kind.Flex, Vector3.right, 0.7f, 3f);

        Mesh crown = SculptedShell("Cattleman Crown", (a, t) =>
        {
            // Straight band seat, pinched front quarters and a depressed channel along the top.
            float x = Mathf.Sin(a), z = Mathf.Cos(a);
            float shoulder = Mathf.Min(t / 0.75f, 1f);
            float roof = Mathf.Clamp01((t - 0.75f) / 0.25f);
            float ring = (1f - (1f - crownTop) * shoulder) * Mathf.Cos(roof * Mathf.PI * 0.5f);
            float pinch = 1f - 0.27f * Mathf.Max(0f, z) * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.27f, 0.95f, shoulder));
            float rise = crownHeight * shoulder + 0.19f * Mathf.Sin(roof * Mathf.PI * 0.5f)
                - 0.23f * roof * Mathf.Exp(-12f * ring * ring * x * x);
            return new Vector3(crownX * ring * x * pinch, rise, crownZ * ring * z);
        });
        Generated("Pinched Crown", crown, Shade.Main, Vector3.up * crownFoot, Vector3.one * r, Vector3.zero, true);

        surface = Surface.Satin;
        Stripe("Band", Shade.Dark, crownFoot, crownX * r, crownTop, crownHeight * r, 0.06f * r, 0.2f * r, crownZ / crownX);
        // A metal buckle on the front of the band, and studs round it, sitting on the band
        surface = Surface.Metal;
        float bandY = crownFoot + 0.13f * r;
        float bandScale = (1f - (1f - crownTop) * 0.13f / crownHeight) * 1.03f;
        Primitive("Buckle", PrimitiveType.Cube, Shade.Light, new Vector3(0f, bandY, crownZ * bandScale * r), new Vector3(0.2f * r, 0.15f * r, 0.03f * r), new Vector3(-8f, 0f, 0f), false);
        Primitive("Buckle Middle", PrimitiveType.Cube, Shade.Dark, new Vector3(0f, bandY, (crownZ * bandScale + 0.015f) * r), new Vector3(0.11f * r, 0.07f * r, 0.02f * r), new Vector3(-8f, 0f, 0f), false);
        for (int i = 1; i < 6; i += 2)
        {
            float a = i * 60f * Mathf.Deg2Rad;
            Primitive("Stud", PrimitiveType.Sphere, Shade.Light, new Vector3(Mathf.Sin(a) * crownX * bandScale * r, bandY, Mathf.Cos(a) * crownZ * bandScale * r), Vector3.one * (0.07f * r), Vector3.zero, false);
        }
    }

    // A sombrero: a tall crown with a rounded top and a band, on a huge brim that lies flat round
    // the crown and sweeps up towards its rolled edge, flexing as the player moves. Rings of raised
    // embroidered dots run round the brim and little pom-poms hang off its edge, swinging.
    private void BuildSombrero(float r)
    {
        const float sit = 0.38f, crownRadius = 0.97f, crownTop = 0.55f, crownHeight = 0.98f, domeHeight = 0.26f;
        surface = Surface.Felt;
        BrimShape brim = new BrimShape { innerX = 0.93f, innerZ = 0.93f, outerX = 1.85f, outerZ = 1.85f, sideCurl = 0.34f, frontCurl = 0.3f, power = 3.2f, thickness = 0.035f };
        Transform flex = Pivot("Brim Flex", new Vector3(0f, sit * r, 0f));
        if (!solid) HatMotion.Add(flex.gameObject, HatMotion.Kind.Flex, Vector3.right, 0.6f, 2.5f);
        Generated("Brim", BrimMesh(brim), Shade.Dark, Vector3.zero, Vector3.one * r, Vector3.zero, true, flex);
        Generated("Brim Roll", BrimEdge(brim, 0.055f), Shade.Light, Vector3.zero, Vector3.one * r, Vector3.zero, false, flex);

        Line(Generated("Crown", Frustum(crownTop, false), Shade.Main, new Vector3(0f, sit * r, 0f), new Vector3(crownRadius * r, crownHeight * r, crownRadius * r), Vector3.zero, true), Frustum(crownTop, false, true));
        // The rounded top: a dome whose edge meets the crown's top edge
        float topRadius = crownRadius * crownTop;
        Generated("Crown Top", Dome(), Shade.Main, new Vector3(0f, (sit + crownHeight - 0.208f * domeHeight) * r, 0f), new Vector3(topRadius / 0.978f * r, domeHeight * r, topRadius / 0.978f * r), Vector3.zero, false);
        surface = Surface.Satin;
        Stripe("Band", Shade.Light, sit * r, crownRadius * r, crownTop, crownHeight * r, 0.04f * r, 0.24f * r);
        Generated("Band Edge", Torus(0.035f), Shade.Main, new Vector3(0f, (sit + 0.24f) * r, 0f), Vector3.one * (crownRadius * (1f - (1f - crownTop) * 0.24f / crownHeight) * 1.02f * r), Vector3.zero, false);

        // Embroidery: raised dots on the brim, half sunk into it, in two rings
        void Dot(float a, float t, Shade shade, float size)
        {
            Vector3 n = BrimNormal(brim, a, t);
            Primitive("Stitch", PrimitiveType.Sphere, shade, (BrimPoint(brim, a, t) + n * (0.5f * brim.thickness)) * r, new Vector3(size * r, 0.03f * r, size * r), Quaternion.FromToRotation(Vector3.up, n).eulerAngles, false, flex);
        }
        const int inner = 16, outer = 24;
        for (int i = 0; i < inner; i++) Dot((i + 0.5f) * Mathf.PI * 2f / inner, 0.28f, i % 2 == 0 ? Shade.Light : Shade.Main, 0.11f);
        for (int i = 0; i < outer; i++) Dot(i * Mathf.PI * 2f / outer, 0.62f, Shade.Light, 0.07f);

        // Pom-poms on short strings round the edge
        surface = Surface.Knit;
        const int poms = 12;
        for (int i = 0; i < poms; i++)
        {
            float a = (i + 0.5f) * Mathf.PI * 2f / poms;
            Transform pom = Pivot("Pom-pom", BrimPoint(brim, a, 1f) * r - Vector3.up * (0.04f * r), Vector3.zero, flex);
            HatDangle.Add(pom.gameObject, Vector3.down, 0.2f * r, 40f, 1f, 4f);
            Primitive("String", PrimitiveType.Cylinder, Shade.Dark, new Vector3(0f, -0.07f * r, 0f), new Vector3(0.02f * r, 0.07f * r, 0.02f * r), Vector3.zero, false, pom);
            Primitive("Pom", PrimitiveType.Sphere, i % 2 == 0 ? Shade.Light : Shade.Main, new Vector3(0f, -0.19f * r, 0f), Vector3.one * (0.14f * r), Vector3.zero, false, pom);
        }
    }

    // A pirate's tricorne: one piece of felt, its brim pinned up high against the crown in front and at
    // the sides and running out into three corners, with a gold trim, and a big skull and crossbones
    // on the front
    private void BuildPirateHat(float r)
    {
        const float sit = 0.4f;   // where the brim starts, up the head: just above the face
        surface = Surface.Felt;
        Generated("Tricorne", SculptedShell("Pirate Tricorne", Tricorne), Shade.Main, Vector3.up * (sit * r), Vector3.one * r, Vector3.zero, true);
        surface = Surface.Metal;
        Generated("Trim", Tube("Pirate Trim", a => Tricorne(a, 0f), 0.04f), Shade.Gold, Vector3.up * (sit * r), Vector3.one * r, Vector3.zero, false);
        surface = Surface.Satin;
        Generated("Hat Band", Torus(0.1f), Shade.Dark, new Vector3(0f, sit, 0f) * r, Vector3.one * (0.99f * r), Vector3.zero, false);
        {
            // The skull and crossbones, printed on the outside of the front flap: x across it (round
            // the brim towards +x), y up it (towards its edge)
            const float middleT = 0.235f, e = 0.002f;
            float perAround = (Tricorne(e, middleT) - Tricorne(-e, middleT)).magnitude / (2f * e) * r;
            float perUp = (Tricorne(0f, middleT - e) - Tricorne(0f, middleT + e)).magnitude / (2f * e) * r;
            SurfacePrint.Map flap = (Vector2 uv, out Vector3 normal) =>
            {
                float a = uv.x / perAround, t = middleT - uv.y / perUp;
                normal = Vector3.Cross(Tricorne(a, t - e) - Tricorne(a, t + e), Tricorne(a + e, t) - Tricorne(a - e, t)) * 1000f;
                normal = (normal.z < 0f ? -normal : normal).normalized;
                return (Tricorne(a, t) + Vector3.up * sit) * r;
            };
            // Two crossed bones, each with a double knob at both ends
            for (int side = -1; side <= 1; side += 2)
            {
                float angle = 30f * side;
                Vector2 along = new Vector2(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
                Vector2 across = new Vector2(-along.y, along.x);
                Vector2 middle = new Vector2(0f, -0.07f);
                Print("Bone", Shade.White, flap, At(SurfacePrint.Bar(0.12f, 1.1f), middle.x, middle.y, angle + 90f));
                for (int end = -1; end <= 1; end += 2)
                {
                    for (int knob = -1; knob <= 1; knob += 2)
                    {
                        Vector2 k = middle + along * (0.54f * end) + across * (0.066f * knob);
                        Print("Bone End", Shade.White, flap, At(SurfacePrint.Ellipse(0.155f, 0.155f), k.x, k.y));
                    }
                }
            }
            // The skull over them: a round head and a jaw, with dark eye holes, a nose and gaps between
            // the teeth
            Print("Skull", Shade.White, flap, At(SurfacePrint.Ellipse(0.6f, 0.52f), 0f, 0.09f), 1);
            Print("Jaw", Shade.White, flap, At(SurfacePrint.Box(0.32f, 0.19f), 0f, -0.18f), 1);
            for (int side = -1; side <= 1; side += 2)
            {
                Print("Eye", Shade.Charcoal, flap, At(SurfacePrint.Ellipse(0.17f, 0.18f), 0.13f * side, 0.09f), 2);
                Print("Tooth Gap", Shade.Charcoal, flap, At(SurfacePrint.Box(0.024f, 0.11f), 0.055f * side, -0.215f), 2);
            }
            Print("Nose", Shade.Charcoal, flap, At(SurfacePrint.Box(0.07f, 0.07f), 0f, -0.05f, 45f), 2);
        }

        // A big feather sticking up and back out of the left side, swaying as the player moves
        Vector3 plumeWay = new Vector3(-0.55f, 1f, -0.65f).normalized;
        Transform plume = Pivot("Plume", new Vector3(-0.72f, sit + 0.3f, 0.1f) * r, Quaternion.FromToRotation(Vector3.up, plumeWay).eulerAngles);
        HatDangle.Add(plume.gameObject, plumeWay, 0.9f * r, 160f, 0.05f, 4f);
        surface = Surface.Satin;
        Primitive("Quill", PrimitiveType.Cylinder, Shade.White, new Vector3(0f, 0.55f * r, 0f), new Vector3(0.03f * r, 0.55f * r, 0.025f * r), Vector3.zero, false, plume);
        surface = Surface.Felt;
        Primitive("Feather", PrimitiveType.Sphere, Shade.White, new Vector3(0f, 0.62f * r, 0f), new Vector3(0.38f * r, 1f * r, 0.05f * r), new Vector3(0f, 0f, 0f), false, plume);
        Primitive("Feather Tip", PrimitiveType.Sphere, Shade.White, new Vector3(0.06f * r, 1.08f * r, 0f), new Vector3(0.24f * r, 0.42f * r, 0.05f * r), new Vector3(0f, 0f, -18f), false, plume);
        Primitive("Feather Inner", PrimitiveType.Sphere, Shade.Main, new Vector3(0f, 0.55f * r, 0.02f * r), new Vector3(0.16f * r, 0.66f * r, 0.03f * r), Vector3.zero, false, plume);
    }

    // The tricorne's felt in head radii from its seat, a radians round from the front: from the brim's
    // edge (t 0) down to where it meets the head (a half), then up over the crown to its top (1)
    private static Vector3 Tricorne(float a, float t)
    {
        if (t > 0.5f)
        {
            float over = (t - 0.5f) * Mathf.PI;
            return new Vector3(0.97f * Mathf.Cos(over) * Mathf.Sin(a), 0.92f * Mathf.Sin(over), 0.97f * Mathf.Cos(over) * Mathf.Cos(a));
        }
        float corner = 0f;
        for (int i = 0; i < 3; i++)
        {
            // Two corners a little behind the sides, and one at the back
            float off = Mathf.Repeat(a * Mathf.Rad2Deg - (i == 0 ? 98f : i == 1 ? 180f : 262f) + 180f, 360f) - 180f;
            corner = Mathf.Max(corner, Mathf.Exp(-off * off / (2f * 24f * 24f)));
        }
        float front = Mathf.Max(0f, Mathf.Cos(a)), out01 = 1f - 2f * t;
        float radius = Mathf.Lerp(0.98f, 1.14f + 0.62f * corner, out01), height = (0.66f + 0.3f * front * front - 0.2f * corner) * Mathf.Pow(out01, 1f + 0.5f * corner);
        return new Vector3(radius * Mathf.Sin(a), height, radius * Mathf.Cos(a));
    }

    // An astronaut's fishbowl: a big clear glass bowl round the whole head, a metal collar round its
    // bottom, three fish swimming round in the water over the head (at their own heights and
    // speeds, one the other way round), wagging their tails, and bubbles rising up and popping
    private void BuildFishbowl(float r)
    {
        surface = Surface.Glass;
        Primitive("Bowl", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, 0.3f * r, 0f), Vector3.one * (2.8f * r), Vector3.zero, true);
        surface = Surface.Metal;
        Generated("Collar", Torus(0.22f), Shade.Dark, new Vector3(0f, -0.8f * r, 0f), Vector3.one * (0.94f * r), Vector3.zero, false);
        Generated("Collar Trim", Torus(0.08f), Shade.Light, new Vector3(0f, -0.7f * r, 0f), Vector3.one * (0.98f * r), Vector3.zero, false);

        Fish(r, 1.22f, 0.56f, 1.15f, 55f, Shade.Main);
        Fish(r, 1.0f, 0.72f, 0.95f, -40f, Shade.Light);
        Fish(r, 1.48f, 0.3f, 0.85f, 75f, Shade.Dark);

        surface = Surface.Glass;
        // Rising from the top of the head, near the middle, inside the smallest fish's circle
        Vector3[] bubbles = { new Vector3(0.06f, 1.0f, 0.08f), new Vector3(-0.1f, 1.0f, -0.04f), new Vector3(0.04f, 1.0f, -0.12f), new Vector3(-0.02f, 1.0f, 0.14f), new Vector3(0.14f, 1.0f, -0.02f) };
        for (int i = 0; i < bubbles.Length; i++)
        {
            Renderer bubble = Primitive("Bubble", PrimitiveType.Sphere, Shade.Light, bubbles[i] * r, Vector3.one * ((0.05f + 0.015f * i) * r), Vector3.zero, false);
            HatMotion.Add(bubble.gameObject, HatMotion.Kind.Rise, Vector3.up, 0.28f + 0.05f * i, 0.62f * r);
        }
        // A tilted waterline ripples inside the glass without hiding the drone's screen.
        Transform water = Pivot("Water Surface", new Vector3(0f, 0.86f * r, 0f));
        HatMotion.Add(water.gameObject, HatMotion.Kind.Sweep, Vector3.forward, 0.5f, 3f);
        surface = Surface.Glass;
        Generated("Waterline", Torus(0.045f), Shade.Light, Vector3.zero, new Vector3(1.23f * r, 0.15f * r, 1.23f * r), Vector3.zero, false, water);
    }

    // One fish going round the fishbowl: height and radius of its circle (of the head's radius), its
    // size, and its speed in degrees a second (positive: clockwise seen from above)
    private void Fish(float r, float height, float radius, float size, float speed, Shade shade)
    {
        Transform swim = Pivot("Swim", new Vector3(0f, height * r, 0f));
        swim.gameObject.AddComponent<HatSpinner>().SetSteady(speed);
        Transform fish = Pivot("Fish", new Vector3(radius * r, 0f, 0f), Vector3.zero, swim);
        HatMotion.Add(fish.gameObject, HatMotion.Kind.Bob, Vector3.up, 0.7f, 0.03f * r);
        // Facing along its circle: going clockwise, at +x it heads to -z
        float ahead = speed > 0f ? -1f : 1f;
        float s = size * r;
        surface = Surface.Plastic;
        Primitive("Body", PrimitiveType.Sphere, shade, Vector3.zero, new Vector3(0.16f * s, 0.22f * s, 0.36f * s), Vector3.zero, false, fish);
        // The tail wags from side to side
        Transform wag = Pivot("Tail Wag", new Vector3(0f, 0f, -ahead * 0.15f * s), Vector3.zero, fish);
        HatMotion.Add(wag.gameObject, HatMotion.Kind.Sweep, Vector3.up, 2.4f, 28f);
        Primitive("Tail", PrimitiveType.Cube, shade, new Vector3(0f, 0f, -ahead * 0.07f * s), new Vector3(0.03f * s, 0.17f * s, 0.17f * s), new Vector3(45f, 0f, 0f), false, wag);
        Primitive("Fin", PrimitiveType.Cube, shade, new Vector3(0f, 0.11f * s, 0.02f * s * ahead), new Vector3(0.02f * s, 0.09f * s, 0.14f * s), new Vector3(-20f * ahead, 0f, 0f), false, fish);
        Primitive("Stripe", PrimitiveType.Sphere, shade == Shade.Light ? Shade.Main : Shade.Light, new Vector3(0f, 0f, ahead * 0.04f * s), new Vector3(0.165f * s, 0.2f * s, 0.06f * s), Vector3.zero, false, fish);
        for (int side = -1; side <= 1; side += 2)
        {
            Primitive("Eye", PrimitiveType.Sphere, Shade.Dark, new Vector3(0.07f * s * side, 0.04f * s, ahead * 0.12f * s), Vector3.one * (0.05f * s), Vector3.zero, false, fish);
        }
    }

    // A wizard's hat: a wide brim and a tall cone that sways from its base as the player moves, its
    // floppy tip bending back and swinging further, with a glowing bauble on its end, a band, a crescent moon and twinkling stars
    private void BuildWizardHat(float r)
    {
        // Down to just above the face, so the cone is wide enough for the head inside it
        const float sit = 0.38f, radius = 0.96f, lower = 1.25f, narrow = 0.4f;
        surface = Surface.Felt;
        // A soft brim that droops at the sides and lifts a little front and back, flexing as the player moves
        BrimShape brim = new BrimShape { innerX = 0.92f, innerZ = 0.92f, outerX = 1.42f, outerZ = 1.38f, sideCurl = -0.14f, frontCurl = 0.06f, power = 1.6f, thickness = 0.09f };
        Transform flex = Pivot("Brim Flex", new Vector3(0f, sit * r, 0f));
        if (!solid) HatMotion.Add(flex.gameObject, HatMotion.Kind.Flex, Vector3.right, 0.7f, 3f);
        Generated("Brim", BrimMesh(brim), Shade.Dark, Vector3.zero, Vector3.one * r, Vector3.zero, true, flex);
        // The whole cone sways a little from its base as the player moves (the floppy tip swings
        // further on top of that), so it bends as one piece rather than only at the tip. Parts under
        // body keep the hat's own coordinates.
        Transform sway = Pivot("Cone Sway", new Vector3(0f, sit * r, 0f));
        if (!solid) HatDangle.Add(sway.gameObject, Vector3.up, lower * r, 260f, 0f, 4f);
        Transform body = Pivot("Cone", new Vector3(0f, -sit * r, 0f), Vector3.zero, sway);
        Line(Generated("Cone", Frustum(narrow, false), Shade.Main, new Vector3(0f, sit * r, 0f), new Vector3(radius * r, lower * r, radius * r), Vector3.zero, true, body), Frustum(narrow, false, true));
        // The tip carries on from just inside the cone at the cone's own width and taper, so no step shows, bending back to a point
        const float overlap = 0.06f;
        Mesh curledTip = SculptedShell("Bent Felt Tip", (a, t) =>
        {
            float ring = radius * (1f - (1f - narrow) * (lower - overlap) / lower) * (1f - t);
            Vector3 tangent = new Vector3(0f, 0.89f - 0.2f * t, -1.5f * t * t).normalized;
            return new Vector3(0f, 0.89f * t - 0.1f * t * t, -0.5f * t * t * t)
                + ring * (Vector3.right * Mathf.Sin(a) + Vector3.Cross(Vector3.right, tangent) * Mathf.Cos(a));
        });
        Vector3 tipWay = Quaternion.Euler(-25f, 0f, 0f) * Vector3.up;
        Transform tip = Pivot("Tip", Vector3.up * ((sit + lower - overlap) * r), Vector3.zero, body);
        if (!solid) HatDangle.Add(tip.gameObject, tipWay, 0.9f * r, 360f, 0.1f, 6f);
        Generated("Curled Tip", curledTip, Shade.Main, Vector3.zero, Vector3.one * r, Vector3.zero, true, tip);
        surface = Surface.Satin;
        Stripe("Band", Shade.Light, sit * r, radius * r, narrow, lower * r, 0.03f * r, 0.18f * r, 1f, body);
        surface = Surface.Metal;
        Primitive("Bauble", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, 0.79f * r, -0.5f * r), Vector3.one * (0.12f * r), Vector3.zero, false, tip);

        // The cone's surface leans in this far from upright
        float lean = Mathf.Atan2(radius * (1f - narrow), lower) * Mathf.Rad2Deg;
        // Prints on the cone: around is degrees round from the front, up how far up the cone (of its
        // height); x goes round it towards +x, y up its slope
        SurfacePrint.Map OnCone(float around, float up) => (Vector2 uv, out Vector3 normal) =>
        {
            float rise = up * lower * r + uv.y * Mathf.Cos(lean * Mathf.Deg2Rad);
            float ring = radius * (1f - (1f - narrow) * rise / (lower * r)) * r;
            float a = around * Mathf.Deg2Rad + uv.x / ring;
            normal = new Vector3(Mathf.Sin(a), radius * (1f - narrow) / lower, Mathf.Cos(a)).normalized;
            return new Vector3(Mathf.Sin(a) * ring, sit * r + rise, Mathf.Cos(a) * ring);
        };

        // A crescent moon on the front: a glowing disc with a felt one printed over most of it
        SurfacePrint.Map moon = OnCone(0f, 0.5f);
        Print("Moon", Shade.Light, moon, SurfacePrint.Ellipse(0.26f, 0.26f), 0, body);
        surface = Surface.Felt;
        Print("Moon Shadow", Shade.Main, moon, At(SurfacePrint.Ellipse(0.22f, 0.22f), 0.07f, 0.04f), 1, body);

        // Four-pointed stars round the cone, each twinkling in its own time
        surface = Surface.Glow;
        glowBoost = 0.65f;
        float[] heights = { 0.3f, 0.45f, 0.62f, 0.78f, 0.3f };
        float[] angles = { 60f, -60f, 150f, 30f, -150f };
        float[] sizes = { 0.16f, 0.12f, 0.14f, 0.1f, 0.13f };
        for (int i = 0; i < heights.Length; i++)
        {
            Renderer star = Print("Star", Shade.Light, OnCone(angles[i], heights[i]), SurfacePrint.Star(4, sizes[i] * 0.5f, sizes[i] * 0.13f), 0, body);
            HatMotion.Add(star.gameObject, HatMotion.Kind.Twinkle, Vector3.up, 0.8f + 0.15f * i, 0.7f);
        }
        // A tiny constellation floats around the upper cone, leaving the face unobstructed.
        Transform constellation = Pivot("Constellation", new Vector3(0f, 1.72f * r, 0f), Vector3.zero, body);
        HatMotion.Add(constellation.gameObject, HatMotion.Kind.Spin, Vector3.up, 32f);
        glowBoost = 0.5f;
        for (int i = 0; i < 3; i++)
        {
            float degrees = i * 120f;
            Quaternion around = Quaternion.Euler(0f, degrees, 0f);
            Renderer star = Generated("Orbit Star", SparkMesh(), Shade.Light,
                around * new Vector3(0f, 0.04f * (i - 1) * r, 0.65f * r), Vector3.one * (0.11f * r),
                around.eulerAngles, false, constellation);
            HatMotion.Add(star.gameObject, HatMotion.Kind.Twinkle, Vector3.up, 0.7f + i * 0.2f, 0.6f);
        }
    }

    // A graduation cap: a skullcap under a flat square board, set diamond-wise, with a cord from the
    // button in the middle to a corner and a tassel hanging off it that swings as the player moves
    private void BuildGraduationCap(float r)
    {
        const float board = 1.045f;
        surface = Surface.Felt;
        Crown(Vector3.one * (1.07f * r));
        Primitive("Board", PrimitiveType.Cube, Shade.Dark, new Vector3(0f, board * r, 0f), new Vector3(1.9f * r, 0.075f * r, 1.9f * r), new Vector3(0f, 45f, 0f), true);
        Primitive("Board Edge", PrimitiveType.Cube, Shade.Main, new Vector3(0f, board * r, 0f), new Vector3(1.92f * r, 0.03f * r, 1.92f * r), new Vector3(0f, 45f, 0f), false);
        surface = Surface.Satin;
        float top = (board + 0.042f) * r;
        Primitive("Button", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, top, 0f), new Vector3(0.16f * r, 0.08f * r, 0.16f * r), Vector3.zero, false);
        // The board's corner on the right is 1.34 of the head's radius out
        const float corner = 1.3f;
        Primitive("Cord", PrimitiveType.Cube, Shade.Gold, new Vector3(0.5f * corner * r, top + 0.01f * r, 0f), new Vector3(corner * r, 0.02f * r, 0.03f * r), Vector3.zero, false);

        Transform tassel = Pivot("Tassel", new Vector3(corner * r, top, 0f));
        HatDangle.Add(tassel.gameObject, Vector3.down, 0.5f * r, 0f, 1f, 4f);
        Primitive("String", PrimitiveType.Cylinder, Shade.Light, new Vector3(0f, -0.15f * r, 0f), new Vector3(0.03f * r, 0.15f * r, 0.03f * r), Vector3.zero, false, tassel);
        Primitive("Knot", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, -0.3f * r, 0f), Vector3.one * (0.09f * r), Vector3.zero, false, tassel);
        Generated("Tassel", Frustum(0.35f, true), Shade.Light, new Vector3(0f, -0.52f * r, 0f), new Vector3(0.1f * r, 0.24f * r, 0.1f * r), Vector3.zero, false, tassel);
        // Loose threads fanning out at the bottom
        for (int i = 0; i < 4; i++)
        {
            float a = i * 90f;
            Quaternion fan = Quaternion.Euler(0f, a, 0f) * Quaternion.Euler(8f, 0f, 0f);
            Primitive("Thread", PrimitiveType.Cylinder, Shade.Light, new Vector3(0f, -0.6f * r, 0f) + fan * Vector3.down * (0.04f * r) + Quaternion.Euler(0f, a, 0f) * Vector3.forward * (0.06f * r), new Vector3(0.025f * r, 0.06f * r, 0.025f * r), fan.eulerAngles, false, tassel);
        }
    }

    // A military beret, worn the regulation way: a leather band tight round the head just above the
    // face, the felt snug over the head and pulled down over the right side, and a shield-shaped
    // badge standing on the left front, over the left eye
    private void BuildMilitaryBeret(float r)
    {
        surface = Surface.Felt;
        // The felt hugging the head, a little fuller than the head itself
        Crown(new Vector3(1.05f * r, 1.08f * r, 1.05f * r));
        // The body: a wide, flat round of felt lying on top, its right side pulled down over the
        // ear and its left side standing a little proud of the head. A softer lip rolls round its
        // edge, and a stitched ring marks the middle of the top.
        Quaternion drape = Quaternion.Euler(7f, 0f, -26f);
        Vector3 bodyAt = new Vector3(0.23f * r, 0.79f * r, -0.04f * r);
        Primitive("Body", PrimitiveType.Sphere, Shade.Main, bodyAt, new Vector3(2.23f * r, 0.67f * r, 2.22f * r), drape.eulerAngles, true);
        Generated("Body Lip", Torus(0.09f), Shade.Main, bodyAt + drape * new Vector3(0f, -0.05f * r, 0f), new Vector3(1.13f * r, 0.6f * r, 1.07f * r), drape.eulerAngles, false);
        Generated("Top Stitching", Torus(0.02f), Shade.Dark, bodyAt + drape * new Vector3(0f, 0.27f * r, 0f), Vector3.one * (0.34f * r), drape.eulerAngles, false);
        Primitive("Top Knot", PrimitiveType.Sphere, Shade.Dark, bodyAt + drape * new Vector3(0f, 0.28f * r, 0f), new Vector3(0.1f * r, 0.05f * r, 0.1f * r), drape.eulerAngles, false);
        // The leather band, with its edge piped
        surface = Surface.Satin;
        Line(Generated("Band", Frustum(0.98f, false), Shade.Charcoal, new Vector3(0f, 0.24f * r, 0f), new Vector3(1.01f * r, 0.12f * r, 1.01f * r), Vector3.zero, true), Frustum(0.98f, false, true));
        Generated("Band Edge", Torus(0.05f), Shade.Dark, new Vector3(0f, 0.24f * r, 0f), Vector3.one * (1.01f * r), Vector3.zero, false);
        // The band's drawstring tied in a bow at the back, its two ribbon tails hanging down
        Primitive("Bow", PrimitiveType.Sphere, Shade.Dark, new Vector3(0f, 0.3f * r, -1.03f * r), new Vector3(0.16f * r, 0.08f * r, 0.05f * r), Vector3.zero, false);
        for (int side = -1; side <= 1; side += 2)
        {
            Primitive("Ribbon", PrimitiveType.Cube, Shade.Dark, new Vector3(0.06f * r * side, 0.08f * r, -1.02f * r), new Vector3(0.07f * r, 0.4f * r, 0.012f * r), new Vector3(-8f, 0f, 9f * side), false);
        }

        // The badge, printed on the felt over the left eye: a shield (square top, pointed bottom) with
        // a darker shield on it, and a four-point metal mark in the middle
        Quaternion on = Quaternion.Euler(0f, -24f, 0f) * Quaternion.Euler(56f, 0f, 0f);
        SurfacePrint.Map felt = OnEllipsoid(Vector3.zero, new Vector3(1.05f * r, 1.08f * r, 1.05f * r), on * Vector3.up, on * Vector3.right, on * Vector3.back);
        surface = Surface.Satin;
        Print("Shield", Shade.Light, felt, At(SurfacePrint.Box(0.36f, 0.26f), 0f, 0.05f));
        Print("Shield Point", Shade.Light, felt, At(SurfacePrint.Box(0.255f, 0.255f), 0f, -0.08f, 45f));
        surface = Surface.Metal;
        Print("Inner Shield", Shade.Dark, felt, At(SurfacePrint.Box(0.28f, 0.2f), 0f, 0.05f), 1);
        Print("Inner Point", Shade.Dark, felt, At(SurfacePrint.Box(0.198f, 0.198f), 0f, -0.06f, 45f), 1);
        surface = Surface.Metal;
        Print("Star", Shade.Light, felt, SurfacePrint.Star(4, 0.095f, 0.032f), 2);
    }

    // A two-tier birthday cake on a plate, with icing dripping down each tier's edge, sprinkles, and a
    // striped candle on top whose flame flickers and leans as the player moves. It goes out when the
    // hat is knocked off (a dead player's hat).
    private void BuildBirthdayCake(float r)
    {
        const float sit = 0.75f, height = 0.46f, radius = 0.91f, upperHeight = 0.34f, upperRadius = 0.56f;
        surface = Surface.Plastic;
        Primitive("Plate", PrimitiveType.Cylinder, Shade.Light, new Vector3(0f, (sit - 0.01f) * r, 0f), new Vector3(2.24f * radius * r, 0.035f * r, 2.24f * radius * r), Vector3.zero, false);
        surface = Surface.Felt;
        Primitive("Cake", PrimitiveType.Cylinder, Shade.Main, new Vector3(0f, (sit + 0.5f * height) * r, 0f), new Vector3(2f * radius * r, 0.5f * height * r, 2f * radius * r), Vector3.zero, true);
        Primitive("Jam Filling", PrimitiveType.Cylinder, Shade.Dark, Vector3.up * ((sit + height * 0.52f) * r),
            new Vector3(2.02f * radius * r, 0.044f * r, 2.02f * radius * r), Vector3.zero, false);
        float top = (sit + height) * r;
        Icing(r, top, radius, 10, 0.3f);
        Primitive("Upper Cake", PrimitiveType.Cylinder, Shade.Main, new Vector3(0f, top + 0.5f * upperHeight * r, 0f), new Vector3(2f * upperRadius * r, 0.5f * upperHeight * r, 2f * upperRadius * r), Vector3.zero, false);
        float upperTop = top + upperHeight * r;
        Icing(r, upperTop, upperRadius, 7, 0.1f);
        // Piped icing blobs round the bottom tier's top edge, outside the top tier
        const int blobs = 8;
        for (int i = 0; i < blobs; i++)
        {
            float a = i * Mathf.PI * 2f / blobs;
            Primitive("Piping", PrimitiveType.Sphere, Shade.Light, new Vector3(Mathf.Sin(a) * 0.78f * r, top + 0.065f * r, Mathf.Cos(a) * 0.78f * r), new Vector3(0.2f * r, 0.14f * r, 0.2f * r), Vector3.zero, false);
        }
        // Sprinkles scattered over the top tier, in the dark and main shades
        surface = Surface.Plastic;
        System.Random scatter = new System.Random(7);
        for (int i = 0; i < 12; i++)
        {
            float a = (float)scatter.NextDouble() * Mathf.PI * 2f;
            float d = Mathf.Lerp(0.12f, upperRadius - 0.06f, (float)scatter.NextDouble()) * r;
            Primitive("Sprinkle", PrimitiveType.Capsule, i % 2 == 0 ? Shade.Dark : Shade.Main, new Vector3(Mathf.Sin(a) * d, upperTop + 0.064f * r, Mathf.Cos(a) * d), new Vector3(0.025f * r, 0.035f * r, 0.025f * r), new Vector3(90f, (float)scatter.NextDouble() * 360f, 0f), false);
        }

        const float candle = 0.36f;
        Primitive("Candle", PrimitiveType.Cylinder, Shade.Light, new Vector3(0f, upperTop + 0.5f * candle * r, 0f), new Vector3(0.11f * r, 0.5f * candle * r, 0.11f * r), Vector3.zero, false);
        // Stripes spiralling round the candle: tipped rings hugging it
        for (int i = 0; i < 4; i++)
        {
            Generated("Stripe", Torus(0.3f), Shade.Main, new Vector3(0f, upperTop + (0.07f + 0.08f * i) * r, 0f), new Vector3(0.06f * r, 0.057f * r, 0.057f * r), (Quaternion.Euler(0f, 45f * i, 0f) * Quaternion.Euler(0f, 0f, 18f)).eulerAngles, false);
        }
        float wick = upperTop + (candle + 0.04f) * r;
        Primitive("Wick", PrimitiveType.Cube, Shade.Dark, new Vector3(0f, wick, 0f), new Vector3(0.02f * r, 0.08f * r, 0.02f * r), Vector3.zero, false);
        if (solid) return;

        // The flame leans away from the way the player moves, and flickers: a bright core in a bigger glow
        Transform flame = Pivot("Flame", new Vector3(0f, wick, 0f));
        HatDangle.Add(flame.gameObject, Vector3.up, 0.15f * r, 250f, 0f, 6f);
        surface = Surface.Glow;
        glowBoost = 0.5f;
        Renderer fire = Primitive("Fire", PrimitiveType.Sphere, Shade.Ochre, new Vector3(0f, 0.12f * r, 0f), new Vector3(0.13f * r, 0.26f * r, 0.13f * r), Vector3.zero, false, flame);
        HatMotion.Add(fire.gameObject, HatMotion.Kind.Flicker, Vector3.up, 6f, 0.5f);
        Renderer core = Primitive("Fire Core", PrimitiveType.Sphere, Shade.Cream, new Vector3(0f, 0.09f * r, 0f), new Vector3(0.07f * r, 0.14f * r, 0.07f * r), Vector3.zero, false, flame);
        HatMotion.Add(core.gameObject, HatMotion.Kind.Flicker, Vector3.up, 8f, 0.4f);
    }

    // A tier's icing: a layer over its top and drips down its edge
    private void Icing(float r, float top, float radius, int drips, float offset)
    {
        surface = Surface.Satin;
        Primitive("Icing", PrimitiveType.Cylinder, Shade.White, new Vector3(0f, top, 0f), new Vector3(2.06f * radius * r, 0.06f * r, 2.06f * radius * r), Vector3.zero, false);
        for (int i = 0; i < drips; i++)
        {
            float a = (i + offset) * Mathf.PI * 2f / drips;
            float drop = (i % 3 == 0 ? 0.16f : 0.1f) * r;
            Primitive("Drip", PrimitiveType.Sphere, Shade.White, new Vector3(Mathf.Sin(a) * radius * r, top - drop * 0.5f, Mathf.Cos(a) * radius * r), new Vector3(0.13f * r, drop + 0.04f * r, 0.13f * r), Vector3.zero, false);
        }
    }

    // A police siren: a big glass dome on a metal base hugging the top of the head, with a pulsing lamp
    // inside and two lights going round it, faster the faster the player moves
    private void BuildSiren(float r)
    {
        const float dome = 1.14f;
        surface = Surface.Metal;
        Primitive("Base", PrimitiveType.Cylinder, Shade.Charcoal, new Vector3(0f, 0.92f, 0f) * r, new Vector3(1.2f, 0.12f, 1.2f) * r, Vector3.zero, true);
        Generated("Base Skirt", Torus(0.2f), Shade.Charcoal, new Vector3(0f, 0.82f, 0f) * r, Vector3.one * (0.6f * r), Vector3.zero, false);
        Generated("Base Rim", Torus(0.12f), Shade.Steel, new Vector3(0f, 1.04f, 0f) * r, Vector3.one * (0.55f * r), Vector3.zero, false);
        for (int i = 0; i < 6; i++)
        {
            float a = i * Mathf.PI / 3f;
            Primitive("Bolt", PrimitiveType.Sphere, Shade.Steel, new Vector3(Mathf.Sin(a) * 0.6f, 0.94f, Mathf.Cos(a) * 0.6f) * r, Vector3.one * (0.08f * r), Vector3.zero, false);
        }
        Transform lights = Pivot("Lights", new Vector3(0f, dome + 0.16f, 0f) * r);
        lights.gameObject.AddComponent<HatSpinner>();
        surface = Surface.Glow;
        glowBoost = 1.3f;
        Renderer lamp = Primitive("Lamp", PrimitiveType.Sphere, Shade.Main, Vector3.zero, Vector3.one * (0.34f * r), Vector3.zero, false, lights);
        HatMotion.Add(lamp.gameObject, HatMotion.Kind.Pulse, Vector3.up, 1.2f, 0.55f);
        for (int side = -1; side <= 1; side += 2)
        {
            surface = Surface.Metal;
            Primitive("Reflector", PrimitiveType.Cube, Shade.Steel, new Vector3(0.2f * side, 0f, 0f) * r, new Vector3(0.035f, 0.56f, 0.44f) * r, Vector3.zero, false, lights);
            surface = Surface.Glow;
            Primitive("Light", PrimitiveType.Cube, Shade.Light, new Vector3(0.255f * side, 0f, 0f) * r, new Vector3(0.08f, 0.5f, 0.38f) * r, Vector3.zero, false, lights);
        }
        glowBoost = 1f;
        surface = Surface.Glass;
        Primitive("Dome", PrimitiveType.Sphere, Shade.Main, new Vector3(0f, dome, 0f) * r, new Vector3(1.04f, 1.3f, 1.04f) * r, Vector3.zero, true);
        surface = Surface.Metal;
        Primitive("Cap", PrimitiveType.Sphere, Shade.Charcoal, new Vector3(0f, dome + 0.65f, 0f) * r, new Vector3(0.24f, 0.09f, 0.24f) * r, Vector3.zero, false);
    }

    // A radar dish on a short mast, sweeping slowly from side to side, with a rim round the dish and a
    // receiver in front of it that blinks
    private void BuildRadarDish(float r)
    {
        const float mastTop = 1.25f;
        surface = Surface.Metal;
        Primitive("Mount", PrimitiveType.Cylinder, Shade.Dark, new Vector3(0f, 0.98f * r, 0f), new Vector3(0.36f * r, 0.04f * r, 0.36f * r), Vector3.zero, false);
        Primitive("Mast", PrimitiveType.Cylinder, Shade.Dark, new Vector3(0f, 0.5f * (0.96f + mastTop) * r, 0f), new Vector3(0.08f * r, 0.5f * (mastTop - 0.96f) * r, 0.08f * r), Vector3.zero, false);
        Primitive("Turntable", PrimitiveType.Cylinder, Shade.Main, new Vector3(0f, mastTop * r, 0f), new Vector3(0.2f * r, 0.03f * r, 0.2f * r), Vector3.zero, false);
        Transform sweep = Pivot("Sweep", new Vector3(0f, mastTop * r, 0f));
        HatMotion.Add(sweep.gameObject, HatMotion.Kind.Sweep, Vector3.up, 0.20f, 85f);
        // The dish faces forwards and 20 degrees up: its back bulges back and down
        Vector3 dish = new Vector3(0f, 0.3f * r, 0.2f * r);
        Vector3 facing = Quaternion.Euler(-20f, 0f, 0f) * Vector3.forward;
        Generated("Dish", Dome(), Shade.White, dish, new Vector3(0.55f * r, 0.22f * r, 0.55f * r), new Vector3(-110f, 0f, 0f), false, sweep);
        // The dome's edge is 0.2 of its height above its centre, and 0.98 of its radius out
        Generated("Dish Rim", Torus(0.1f), Shade.Light, dish + Quaternion.Euler(-110f, 0f, 0f) * new Vector3(0f, 0.044f * r, 0f), Vector3.one * (0.54f * r), new Vector3(-110f, 0f, 0f), false, sweep);
        Vector3 back = dish - facing * (0.22f * r);
        Primitive("Arm", PrimitiveType.Cylinder, Shade.Dark, back * 0.5f, new Vector3(0.06f * r, 0.5f * back.magnitude, 0.06f * r), Quaternion.FromToRotation(Vector3.up, back).eulerAngles, false, sweep);
        // Three struts holding the receiver out in front of the dish
        Vector3 receiver = dish + facing * (0.3f * r);
        for (int i = 0; i < 3; i++)
        {
            Vector3 edge = dish + Quaternion.Euler(-110f, 0f, 0f) * (Quaternion.Euler(0f, 120f * i, 0f) * Vector3.forward * (0.52f * r) + new Vector3(0f, 0.05f * r, 0f));
            Vector3 strut = receiver - edge;
            Primitive("Strut", PrimitiveType.Cylinder, Shade.Dark, (edge + receiver) * 0.5f, new Vector3(0.02f * r, 0.5f * strut.magnitude, 0.02f * r), Quaternion.FromToRotation(Vector3.up, strut).eulerAngles, false, sweep);
        }
        surface = Surface.Glow;
        Renderer light = Primitive("Receiver", PrimitiveType.Sphere, Shade.Light, receiver, Vector3.one * (0.09f * r), Vector3.zero, false, sweep);
        HatMotion.Add(light.gameObject, HatMotion.Kind.Blink, Vector3.up, 1.2f, 0.25f);
        StillBox(new Vector3(0f, 1.4f * r, 0f), new Vector3(1.1f * r, 0.75f * r, 1.1f * r));
        surface = Surface.Glow;
        glowBoost = 0.4f;
        Renderer ping = Generated("Scan Rim", Torus(0.07f), Shade.Light, dish + Quaternion.Euler(-110f, 0f, 0f) * new Vector3(0f, 0.06f * r, 0f), Vector3.one * (0.48f * r), new Vector3(-110f, 0f, 0f), false, sweep);
        HatMotion.Add(ping.gameObject, HatMotion.Kind.Pulse, Vector3.up, 0.7f, 0.7f);
    }

    // A jester's hat: a cap in two shades with three folded fabric tips, each with a bell on the
    // end, that bounce and swing as the player moves, over a band of diamonds
    private void BuildJesterHat(float r)
    {
        surface = Surface.Felt;
        // The cap in halves of two shades, like the prongs
        Crown(Vector3.one * (1.07f * r), Shade.Dark, 2, Shade.Main, 90f);
        float[] angles = { -78f, 78f, 180f };
        Shade[] prongShades = { Shade.Main, Shade.Dark, Shade.Light };
        Vector3 tip = new Vector3(0f, 0.15f, 0.84f) * r;
        for (int i = 0; i < angles.Length; i++)
        {
            Quaternion yaw = Quaternion.Euler(0f, angles[i], 0f);
            Vector3 root = yaw * new Vector3(0f, 0.79f, 0.54f) * r;
            Transform prong = Pivot("Prong", root, yaw.eulerAngles);
            HatDangle.Add(prong.gameObject, yaw * tip, tip.magnitude, 200f, 0.4f, 4f);
            surface = Surface.Felt;
            Generated("Folded Tip", JesterTip(), prongShades[i], Vector3.zero, Vector3.one * r, Vector3.zero, false, prong);
            surface = Surface.Metal;
            Primitive("Bell", PrimitiveType.Sphere, Shade.Gold, tip, Vector3.one * (0.18f * r), Vector3.zero, false, prong);
        }
        surface = Surface.Felt;
        Line(Generated("Band", Frustum(1f, false), Shade.Dark, new Vector3(0f, 0.12f * r, 0f), new Vector3(1.1f * r, 0.18f * r, 1.1f * r), Vector3.zero, true), Frustum(1f, false, true));
        // Diamonds printed round the band, in turns of the light and main shades
        const int diamonds = 8;
        float bandRadius = 1.1f * r, bandMiddle = 0.21f * r;
        for (int i = 0; i < diamonds; i++)
        {
            float around = 2f * Mathf.PI * i / diamonds;
            SurfacePrint.Map band = (Vector2 uv, out Vector3 normal) =>
            {
                float a = around + uv.x / bandRadius;
                normal = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                return normal * bandRadius + Vector3.up * (bandMiddle + uv.y);
            };
            Print("Diamond", i % 2 == 0 ? Shade.Light : Shade.Main, band, SurfacePrint.Turned(SurfacePrint.Box(0.13f, 0.13f), 0f, 0f, 45f));
        }
    }

    // A plasma globe round the whole head: a big glass ball in a ribbed metal collar with a glowing
    // ring, a coil with a glowing ball on top of the head, and lightning flickering from the coil and
    // the head out to the glass, mostly above and behind, clear of the face
    private void BuildPlasmaGlobe(float r)
    {
        const float centre = 0.3f, radius = 1.4f, ball = 1.3f;
        surface = Surface.Metal;
        Generated("Collar", Torus(0.24f), Shade.Charcoal, new Vector3(0f, -0.82f, 0f) * r, Vector3.one * (0.95f * r), Vector3.zero, false);
        Ribs("Collar Rib", Shade.Steel, -0.93f * r, 1.065f * r, 1f, 0.2f * r, 12, 0.07f * r);
        Generated("Coil Foot", Frustum(0.6f, true), Shade.Charcoal, new Vector3(0f, 0.95f, 0f) * r, new Vector3(0.3f, 0.1f, 0.3f) * r, Vector3.zero, false);
        Primitive("Coil Core", PrimitiveType.Cylinder, Shade.Steel, new Vector3(0f, 1.1f, 0f) * r, new Vector3(0.14f, 0.1f, 0.14f) * r, Vector3.zero, false);
        for (int i = 0; i < 3; i++)
            Generated("Coil", Torus(0.35f), Shade.Ochre, new Vector3(0f, 1.05f + 0.06f * i, 0f) * r, Vector3.one * ((0.13f - 0.015f * i) * r), Vector3.zero, false);
        surface = Surface.Glow;
        Renderer power = Generated("Power Ring", Torus(0.07f), Shade.Main, new Vector3(0f, -0.7f, 0f) * r, Vector3.one * (0.99f * r), Vector3.zero, false);
        HatMotion.Add(power.gameObject, HatMotion.Kind.Pulse, Vector3.up, 1f, 0.4f);
        Renderer core = Primitive("Core", PrimitiveType.Sphere, Shade.Main, new Vector3(0f, ball, 0f) * r, Vector3.one * (0.26f * r), Vector3.zero, false);
        HatMotion.Add(core.gameObject, HatMotion.Kind.Twinkle, Vector3.up, 2f, 0.5f);
        Transform arcs = Pivot("Arcs", Vector3.zero);
        const int bolts = 9;
        Transform[] segments = new Transform[bolts * 3];
        for (int i = 0; i < segments.Length; i++)
            segments[i] = Primitive("Bolt", PrimitiveType.Cylinder, i % 3 == 2 ? Shade.Main : Shade.Light, Vector3.zero, Vector3.one * (0.02f * r), Vector3.zero, false, arcs).transform;
        arcs.gameObject.AddComponent<HatArcs>().Setup(segments, Vector3.up * (ball * r), r, Vector3.up * (centre * r), (radius - 0.02f) * r, 0.04f * r);
        surface = Surface.Glass;
        Primitive("Globe", PrimitiveType.Sphere, Shade.Main, new Vector3(0f, centre, 0f) * r, Vector3.one * (2f * radius * r), Vector3.zero, true);
    }

    // A little flying saucer hovering over the head, bobbing and rocking: a metal hull with a glass
    // dome and a little alien inside, a ring of blinking lights going round its rim, a glowing ring
    // underneath, and a see-through tractor beam shining down onto the head
    private void BuildUfo(float r)
    {
        Transform hover = Pivot("Saucer", new Vector3(0f, 1.5f * r, 0f));
        HatMotion.Add(hover.gameObject, HatMotion.Kind.Bob, Vector3.up, 0.6f, 0.05f * r);
        Transform saucer = Pivot("Rock", Vector3.zero, Vector3.zero, hover);
        HatMotion.Add(saucer.gameObject, HatMotion.Kind.Sweep, new Vector3(1f, 0f, 0.6f), 0.35f, 6f);
        Transform hull = Pivot("Hull Rotation", Vector3.zero, Vector3.zero, saucer);
        HatMotion.Add(hull.gameObject, HatMotion.Kind.Spin, Vector3.up, 24f);
        surface = Surface.Metal;
        Primitive("Hull", PrimitiveType.Sphere, Shade.Main, Vector3.zero, new Vector3(1.5f * r, 0.42f * r, 1.5f * r), Vector3.zero, false, hull);
        Generated("Hull Rim", Torus(0.05f), Shade.Light, Vector3.zero, Vector3.one * (0.75f * r), Vector3.zero, false, hull);
        Primitive("Underside", PrimitiveType.Cylinder, Shade.Dark, new Vector3(0f, -0.19f * r, 0f), new Vector3(0.6f * r, 0.03f * r, 0.6f * r), Vector3.zero, false, saucer);
        surface = Surface.Glow;
        Renderer engine = Generated("Engine Ring", Torus(0.12f), Shade.Light, new Vector3(0f, -0.21f * r, 0f), Vector3.one * (0.26f * r), Vector3.zero, false, saucer);
        HatMotion.Add(engine.gameObject, HatMotion.Kind.Pulse, Vector3.up, 1.2f, 0.6f);

        Transform ring = Pivot("Lights", Vector3.zero, Vector3.zero, saucer);
        ring.gameObject.AddComponent<HatSpinner>().SetSteady(120f);
        const int lights = 8;
        float chasePhase = Random.value;
        for (int i = 0; i < lights; i++)
        {
            float a = i * Mathf.PI * 2f / lights;
            Renderer light = Primitive("Light", PrimitiveType.Sphere, i % 2 == 0 ? Shade.Light : Shade.Main, new Vector3(Mathf.Sin(a) * 0.74f * r, 0f, Mathf.Cos(a) * 0.68f * r), Vector3.one * (0.14f * r), Vector3.zero, false, ring);
            HatMotion.Add(light.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.75f, 0.25f, chasePhase - i / (float)lights);
        }

        // The pilot: a round head with big dark eyes and two little antennae
        surface = Surface.Plastic;
        Vector3 pilot = new Vector3(0f, 0.2f * r, 0f);
        Primitive("Alien", PrimitiveType.Sphere, Shade.Light, pilot, new Vector3(0.26f * r, 0.24f * r, 0.24f * r), Vector3.zero, false, saucer);
        for (int side = -1; side <= 1; side += 2)
        {
            Primitive("Alien Eye", PrimitiveType.Sphere, Shade.Dark, pilot + new Vector3(0.055f * side * r, 0.01f * r, 0.1f * r), new Vector3(0.07f * r, 0.09f * r, 0.04f * r), new Vector3(0f, 0f, 25f * side), false, saucer);
            Primitive("Alien Antenna", PrimitiveType.Cylinder, Shade.Light, pilot + new Vector3(0.06f * side * r, 0.16f * r, 0f), new Vector3(0.015f * r, 0.05f * r, 0.015f * r), new Vector3(0f, 0f, -20f * side), false, saucer);
            surface = Surface.Glow;
            Primitive("Alien Antenna Tip", PrimitiveType.Sphere, Shade.Light, pilot + new Vector3(0.08f * side * r, 0.21f * r, 0f), Vector3.one * (0.035f * r), Vector3.zero, false, saucer);
            surface = Surface.Plastic;
        }

        surface = Surface.Glass;
        Primitive("Dome", PrimitiveType.Sphere, Shade.Light, new Vector3(0f, 0.1f * r, 0f), new Vector3(0.76f * r, 0.58f * r, 0.76f * r), Vector3.zero, false, saucer);
        // The beam: a cone widening downwards, from inside the hull to inside the head
        Renderer beam = Generated("Beam", Frustum(0.3f, false), Shade.Light, new Vector3(0f, -0.85f * r, 0f), new Vector3(0.7f * r, 0.8f * r, 0.7f * r), Vector3.zero, false, saucer);
        HatMotion.Add(beam.gameObject, HatMotion.Kind.Breathe, new Vector3(1f, 0f, 1f), 0.9f, 0.08f);
        surface = Surface.Glow;
        glowBoost = 0.4f;
        for (int i = 0; i < 3; i++)
        {
            Renderer scan = Generated("Beam Scan", Torus(0.035f), Shade.Light, new Vector3(0f, (-0.63f + i * 0.17f) * r, 0f), Vector3.one * ((0.56f - 0.1f * i) * r), Vector3.zero, false, saucer);
            HatMotion.Add(scan.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.85f, 0.26f, chasePhase - i * 0.25f);
        }
        StillBox(new Vector3(0f, 1.5f * r, 0f), new Vector3(1.5f * r, 0.35f * r, 1.5f * r));
    }

    // An atom floating over the head: a glowing, pulsing core with three tilted rings round it, a
    // glowing electron going round each ring at its own speed, and the whole atom slowly turning
    private void BuildAtom(float r)
    {
        const float centre = 1.55f, ring = 0.49f;
        Transform atom = Pivot("Atom", new Vector3(0f, centre * r, 0f));
        HatMotion.Add(atom.gameObject, HatMotion.Kind.Spin, Vector3.up, 30f);
        surface = Surface.Glow;
        // The nucleus: a cluster of balls in two shades
        for (int i = 0; i < 7; i++)
        {
            Vector3 at = i == 0 ? Vector3.zero : Fibonacci(i - 1, 6) * (0.07f * r);
            Renderer nucleon = Primitive("Nucleon", PrimitiveType.Sphere, i % 2 == 0 ? Shade.Light : Shade.Main, at, Vector3.one * (0.17f * r), Vector3.zero, false, atom);
            HatMotion.Add(nucleon.gameObject, HatMotion.Kind.Pulse, Vector3.up, 1.1f, 0.4f);
        }
        float[] speeds = { 220f, -280f, 340f };
        for (int i = 0; i < speeds.Length; i++)
        {
            // Each ring tipped 65 degrees, turned a third of the way round from the last
            Transform plane = Pivot("Ring Plane", Vector3.zero, new Vector3(0f, i * 60f, 65f), atom);
            surface = Surface.Metal;
            Generated("Ring", Torus(0.08f), Shade.Main, Vector3.zero, Vector3.one * (ring * r), Vector3.zero, false, plane);
            Transform orbit = Pivot("Orbit", Vector3.zero, Vector3.zero, plane);
            orbit.gameObject.AddComponent<HatSpinner>().SetSteady(speeds[i]);
            surface = Surface.Glow;
            Primitive("Electron", PrimitiveType.Sphere, Shade.Light, new Vector3(ring * r, 0f, 0f), Vector3.one * (0.16f * r), Vector3.zero, false, orbit);
            // A short fading trail behind it
            for (int t = 1; t <= 2; t++)
            {
                float back = -Mathf.Sign(speeds[i]) * t * 9f * Mathf.Deg2Rad;
                Primitive("Trail", PrimitiveType.Sphere, Shade.Main, new Vector3(Mathf.Cos(back), 0f, Mathf.Sin(back)) * (ring * r), Vector3.one * ((0.1f - 0.022f * t) * r), Vector3.zero, false, orbit);
            }
        }
        StillBox(new Vector3(0f, centre * r, 0f), Vector3.one * (2f * ring * r));
    }

    // Devil horns: a big glossy horn on each side of the top of the head, thick and ringed at its
    // root, sweeping out to the side, then up, then hooking forward and in to a sharp point, with a
    // dark tip that smoulders
    private void BuildDevilHorns(float r)
    {
        const float thickness = 0.25f;
        float chasePhase = Random.value;
        surface = Surface.Plastic;
        for (int side = -1; side <= 1; side += 2)
        {
            Vector3 root = new Vector3(0.5f * side, 0.8f, 0.2f).normalized * (0.94f * r);
            Vector3[] ways =
            {
                new Vector3(1f * side, 0.55f, 0.1f), new Vector3(0.8f * side, 1f, 0.15f), new Vector3(0.25f * side, 1f, 0.3f),
                new Vector3(-0.2f * side, 0.85f, 0.55f), new Vector3(-0.4f * side, 0.35f, 0.8f),
            };
            float[] lengths = { 0.3f * r, 0.3f * r, 0.28f * r, 0.24f * r, 0.2f * r };
            Horn("Horn", root, ways, lengths, thickness * r, Shade.Main, true);
            // Rings round the thick first stretch, like a ram's or a goat's
            Vector3 rootWay = ways[0].normalized;
            Vector3 ringEuler = Quaternion.FromToRotation(Vector3.up, rootWay).eulerAngles;
            for (int i = 0; i < 4; i++)
            {
                float along = (0.03f + 0.07f * i) * r;
                float radius = thickness * (1f - along / Sum(lengths)) * 0.98f;
                Generated("Horn Ridge", Torus(0.18f), Shade.Dark, root + rootWay * along, Vector3.one * (radius * r), ringEuler, false);
            }
            // The last stretch in the dark shade, glowing faintly at the very point
            Vector3 tipFrom = root;
            for (int i = 0; i < ways.Length - 1; i++) tipFrom += ways[i].normalized * lengths[i];
            Vector3 tipWay = ways[ways.Length - 1].normalized;
            float tipFromRadius = thickness * lengths[ways.Length - 1] / Sum(lengths);
            Generated("Horn Tip", Frustum(0f, false), Shade.Dark, tipFrom + tipWay * (0.003f * r), new Vector3(tipFromRadius * 1.04f * r, lengths[ways.Length - 1], tipFromRadius * 1.04f * r), Quaternion.FromToRotation(Vector3.up, tipWay).eulerAngles, false);
            surface = Surface.Glow;
            glowBoost = 0.7f;
            Vector3 segment = root;
            float totalLength = Sum(lengths), travelled = 0f;
            for (int i = 0; i < ways.Length; i++)
            {
                Vector3 direction = ways[i].normalized;
                float distance = travelled + lengths[i] * 0.48f;
                float bandRadius = thickness * r * (1f - distance / totalLength) * 1.04f;
                Renderer energy = Generated("Energy Band", Torus(0.12f), Shade.Light,
                    segment + direction * (lengths[i] * 0.48f), Vector3.one * bandRadius,
                    Quaternion.FromToRotation(Vector3.up, direction).eulerAngles, false);
                HatMotion.Add(energy.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.7f, 0.18f, chasePhase - i * 0.14f);
                segment += direction * lengths[i];
                travelled += lengths[i];
            }
            Renderer ember = Primitive("Ember", PrimitiveType.Sphere, Shade.Light, tipFrom + tipWay * (lengths[ways.Length - 1] * 0.9f), Vector3.one * (0.035f * r), Vector3.zero, false);
            HatMotion.Add(ember.gameObject, HatMotion.Kind.Chase, Vector3.up, 0.7f, 0.23f, chasePhase - 0.7f);
            surface = Surface.Plastic;
        }
    }
}
