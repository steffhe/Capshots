using UnityEngine;

// Where the floating pieces of the gun (GunSatellites) are for each form, and how they move, kept
// apart so it can be tested. The pieces are built into the gun rather than hung round it:
//  - Sniper rifle: the barrel itself, as a line of floating segments (the model's own Barrel is
//    hidden). Idle, the segments breathe and turn; a shot runs a wave down them, back to front.
//  - Machine gun: a rotary barrel of slats off the front of the body, which spins up while firing.
//  - Shotgun: a claw of petals flared round the muzzle, open at the top so the bead stays in view,
//    that blooms wide on each shot; and two plates on the pump that rack back after each shot.
//  - Pistol: panels down both sides that recoil like a slide, a cap in front of the muzzle and a
//    plate under it. The other pieces tuck away inside the body.
// Everything is in the gun model's space (+z out of the muzzle, +y up) and sized from the model's
// own parts, so it fits any gun. Nothing reaches above the sights.
public static class GunSatelliteLayout
{
    public const int Count = 8;

    public enum Form
    {
        Tight, // pistol
        Orbit, // machine gun
        Fan,   // shotgun
        Rail,  // sniper rifle
    }

    public static int PreviewBurstSize(Form form) => form == Form.Orbit ? 12 : form == Form.Tight ? 2 : 1;

    // Explicit preview firing is a small time-driven state machine. It runs regardless of the
    // automatic demo setting, never catches up in a burst after a hitch, and keeps the render
    // view awake through the last shot and its recovery animation.
    public struct PreviewBurst
    {
        public int Remaining { get; private set; }
        private float nextAt, interval, recoveryUntil;
        public bool IsActive(float now) => Remaining > 0 || now < recoveryUntil;
        public void Start(Form form, float fireRate, float now)
        {
            Remaining = PreviewBurstSize(form);
            interval = Mathf.Max(.07f, fireRate);
            nextAt = now;
            recoveryUntil = now;
        }
        public bool TryFire(float now)
        {
            if (Remaining <= 0 || now < nextAt) return false;
            Remaining--;
            nextAt = now + interval;
            recoveryUntil = now + Mathf.Max(1.4f, interval);
            return true;
        }
        public void Reset()
        {
            Remaining = 0;
            nextAt = recoveryUntil = float.NegativeInfinity;
        }
    }

    // The parts of the gun model the pieces are fitted to, in its space
    public struct Shape
    {
        public Bounds body;
        public bool hasBarrel;
        public Bounds barrel;
        public bool hasUnder;
        public Bounds under;

        // The front of the barrel, else of the body, on its centre line
        public Vector3 Muzzle => hasBarrel
            ? new Vector3(barrel.center.x, barrel.center.y, barrel.max.z)
            : new Vector3(body.center.x, body.center.y, body.max.z);

        // The barrel, or for a gun without one, where it would be: out of the front of the body
        public Bounds Barrel => hasBarrel ? barrel
            : new Bounds(new Vector3(body.center.x, body.center.y, body.max.z + body.size.z * 0.5f),
                         new Vector3(body.size.x * 0.75f, body.size.y * 0.35f, body.size.z));
    }

    // What drives the movement
    public struct Motion
    {
        public float time;    // seconds, for idle movement
        public float spin;    // radians the machine gun's barrel has turned
        public float shotAge; // seconds since the last shot (large if none)
        public float aim;     // 0 hip to 1 aiming down the sights
    }

    public struct Pose
    {
        public Vector3 position;
        public Quaternion rotation;
        // The piece's width (x), thickness (y, its outward face) and length (z, along its
        // rotation's forward). Zero: tucked away.
        public Vector3 size;
    }

    // The name of the model's part the pieces stand in for in this form (hidden while it's shown)
    public static string ReplacedPart(Form form) => form == Form.Rail ? "Barrel" : null;

    public static Form FormOf(Gun gun)
    {
        if (gun == null) return Form.Tight;
        if (gun.pellets > 1) return Form.Fan;
        if (gun.scopeFov > 0f) return Form.Rail;
        if (gun.burst == 1) return Form.Orbit;
        return Form.Tight;
    }

    // A shot's punch: up fast, then dying away over about a tenth of a second
    public static float Kick(float age)
    {
        if (age < 0f) return 0f;
        const float rise = 0.035f;
        if (age < rise) return age / rise;
        return Mathf.Exp(-(age - rise) * 13f);
    }

    // The shotgun's pump: back and forward again, after the shot
    public static float Pump(float age)
    {
        const float start = 0.08f, length = 0.38f;
        if (age < start || age > start + length) return 0f;
        return Mathf.Sin(Mathf.PI * (age - start) / length);
    }

    // Normalized age, sampled in both live and replay time. A rail pulse leaves a full
    // straight afterimage, the other forms have distinct tapering tails.
    public static float TracerRetraction(Form form, float age)
    {
        float t = Mathf.Clamp01(age);
        switch (form)
        {
            case Form.Orbit: return 0.88f * t;
            case Form.Fan: return 0.68f * t * t;
            case Form.Rail: return 0f;
            default: return 0.78f * Mathf.SmoothStep(0f, 1f, t);
        }
    }

    public static float TracerWidth(Form form, float age)
    {
        float t = Mathf.Clamp01(age);
        float left = (1f - t) * (1f - t);
        if (form == Form.Rail) return Mathf.Lerp(0.18f, 1f, 1f - t);
        if (form == Form.Fan) return (1f + 0.20f * Mathf.Sin(t * Mathf.PI)) * Mathf.Lerp(0.15f, 1f, left);
        return Mathf.Lerp(form == Form.Orbit ? 0.12f : 0.25f, 1f, left);
    }

    // Smooth rotor inertia: quick acceleration under fire, slower spin-down.
    public static float RotorTarget(float shotAge, float fireInterval, float drive = 1f)
    {
        float hold = Mathf.Max(0.075f, fireInterval) * 1.6f;
        return Mathf.Lerp(1f, 36f, Mathf.Clamp01(drive) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(hold, hold + 0.65f, shotAge))));
    }

    // First-person only; replay and live weapon pose use the same local-space offset.
    public static Vector3 HipOffset(Form form)
    {
        switch (form)
        {
            case Form.Fan: return new Vector3(0.035f, -0.065f, 0.025f);
            case Form.Rail: return new Vector3(0.025f, -0.055f, 0.04f);
            case Form.Orbit: return new Vector3(0.02f, -0.025f, 0.015f);
            default: return new Vector3(0.04f, -0.045f, 0.025f);
        }
    }

    public static Pose Arrange(Form form, int i, Shape shape, Motion motion)
    {
        switch (form)
        {
            case Form.Rail: return Barrel(i, shape, motion);
            case Form.Orbit: return Rotary(i, shape, motion);
            case Form.Fan: return Claw(i, shape, motion);
            default: return Slide(i, shape, motion);
        }
    }

    private static Pose Tucked(Shape shape)
    {
        return new Pose { position = shape.body.center, rotation = Quaternion.identity, size = Vector3.zero };
    }

    // Sniper: the barrel, in segments
    private static Pose Barrel(int i, Shape shape, Motion m)
    {
        Bounds barrel = shape.Barrel;
        float segment = barrel.size.z / Count;
        // Closer together while aiming
        float fill = Mathf.Lerp(0.66f, 0.92f, m.aim);
        // The shot's wave runs from the back segment to the front one
        float kick = Kick(m.shotAge - i * 0.028f);
        float idle = 1f - 0.85f * m.aim;

        float z = barrel.min.z + segment * (i + 0.5f);
        z += Mathf.Sin(m.time * 1.6f - i * 0.55f) * segment * 0.06f * idle;
        z += kick * segment * 1.1f;
        // Every other segment jumps out to one side, then the other
        float scatter = kick * barrel.size.x * 0.45f * (i % 2 == 0 ? 1f : -1f);

        float roll = Mathf.Sin(m.time * 1.1f + i * 0.9f) * 7f * idle + kick * 15f * (i % 2 == 0 ? 1f : -1f);
        float swell = 1.08f + 0.25f * kick;
        return new Pose
        {
            position = new Vector3(barrel.center.x + scatter, barrel.center.y, z),
            rotation = Quaternion.Euler(0f, 0f, roll),
            size = new Vector3(barrel.size.x * swell, barrel.size.y * swell, segment * fill),
        };
    }

    // Machine gun: slats round the line of fire, out of the front of the body
    public static float RotaryRadius(Shape shape) => shape.body.size.x * 0.48f;

    private static Pose Rotary(int i, Shape shape, Motion m)
    {
        float width = shape.body.size.x;
        float length = shape.body.size.z * 0.42f;
        Vector3 muzzle = shape.Muzzle;
        float kick = Kick(m.shotAge);

        float angle = i * Mathf.PI * 2f / Count + m.spin;
        Vector3 outward = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
        float radius = RotaryRadius(shape) * (1f - 0.1f * m.aim) + kick * width * 0.15f;
        // Every other slat sticks out a little further, so the barrel looks machined rather than a tube
        float z = muzzle.z + width * 0.07f + length * 0.5f + (i % 2) * length * 0.08f + kick * length * 0.16f;
        return new Pose
        {
            position = new Vector3(muzzle.x, muzzle.y, z) + outward * radius,
            rotation = Quaternion.LookRotation(Vector3.forward, outward),
            size = new Vector3(width * 0.28f, width * 0.13f, length),
        };
    }

    // Shotgun: six petals round the muzzle, opening on each shot, and two pump plates
    public const int ClawPetals = 6;

    // The petals' directions round the muzzle: a horseshoe from 150 degrees round to 390 (= 30),
    // leaving the top clear for the bead
    public static float PetalAngle(int i) => (150f + i * 48f) * Mathf.Deg2Rad;

    private static Pose Claw(int i, Shape shape, Motion m)
    {
        Bounds body = shape.body;
        float width = body.size.x;

        if (i >= ClawPetals)
        {
            // The pump: a plate either side of the forend, racked back after each shot
            Bounds under = shape.hasUnder ? shape.under
                : new Bounds(new Vector3(body.center.x, body.min.y - width * 0.3f, body.max.z - body.size.z * 0.25f),
                             new Vector3(width * 0.8f, width * 0.5f, body.size.z * 0.35f));
            float side = i == ClawPetals ? -1f : 1f;
            float rack = Pump(m.shotAge) * under.size.z * 0.65f;
            return new Pose
            {
                position = new Vector3(under.center.x + side * (under.extents.x + width * 0.07f), under.center.y, under.center.z - rack),
                rotation = Quaternion.LookRotation(Vector3.forward, side < 0f ? Vector3.left : Vector3.right),
                size = new Vector3(under.size.y * 0.9f, width * 0.1f, under.size.z * 0.95f),
            };
        }

        Vector3 muzzle = shape.Muzzle;
        float kick = Kick(m.shotAge);
        float angle = PetalAngle(i);
        Vector3 outward = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
        float length = body.size.z * 0.26f;
        // Opens wide with the blast, breathes a little at rest, and narrows while aiming
        float reset = Pump(m.shotAge);
        float flare = (14f + 3f * Mathf.Sin(m.time * 1.4f + i * 1.1f)) * (1f - 0.5f * m.aim) + 74f * kick - 5f * reset;
        float radius = Mathf.Max(body.size.x, body.size.y) * (0.4f - 0.045f * reset) + kick * width * 0.45f;

        Vector3 along = Quaternion.AngleAxis(flare, Vector3.Cross(Vector3.forward, outward)) * Vector3.forward;
        Vector3 root = muzzle + outward * radius - Vector3.forward * width * 0.15f;
        return new Pose
        {
            position = root + along * (length * 0.5f),
            rotation = Quaternion.LookRotation(along, outward),
            size = new Vector3(width * 0.42f, width * 0.08f, length),
        };
    }

    // Pistol: side panels, a muzzle cap and an under-plate
    private static Pose Slide(int i, Shape shape, Motion m)
    {
        if (i >= 4) return Tucked(shape);

        Bounds body = shape.body;
        float width = body.size.x, height = body.size.y;
        float kick = Kick(m.shotAge);
        float breathe = Mathf.Sin(m.time * 1.8f + i * 1.3f);

        if (i < 2)
        {
            // Down the sides: hover a little off the body, tighter while aiming, and recoil back
            float side = i == 0 ? -1f : 1f;
            float gap = width * (0.1f + 0.03f * breathe) * (1f - 0.5f * m.aim) + kick * width * 0.28f;
            float length = body.size.z * 0.60f;
            return new Pose
            {
                position = new Vector3(body.center.x + side * (body.extents.x + gap + width * 0.05f), body.center.y + height * 0.1f,
                                       body.center.z + body.size.z * 0.05f - kick * body.size.z * 0.46f),
                rotation = Quaternion.LookRotation(Vector3.forward, side < 0f ? Vector3.left : Vector3.right),
                size = new Vector3(height * 0.55f, width * 0.1f, length),
            };
        }
        if (i == 2)
        {
            // A cap floating in front of the muzzle, punched forward by the shot
            Vector3 muzzle = shape.Muzzle;
            float swell = 1f + 0.45f * kick;
            return new Pose
            {
                position = new Vector3(muzzle.x, body.center.y + height * 0.1f, muzzle.z + width * (0.22f + 0.03f * breathe) + kick * width * 1.3f),
                rotation = Quaternion.identity,
                size = new Vector3(width * 0.78f * swell, height * 0.42f * swell, width * 0.16f),
            };
        }
        // Under the front of the body, dipping with the shot
        float plate = body.size.z * 0.4f;
        return new Pose
        {
            position = new Vector3(body.center.x, body.min.y - width * (0.14f + 0.02f * breathe) - kick * width * 0.4f, body.max.z - plate * 0.5f),
            rotation = Quaternion.LookRotation(Vector3.forward, Vector3.down),
            size = new Vector3(width * 0.8f, width * 0.12f, plate),
        };
    }

    // Conservative display-only reach: bound the actual animation parameters (kick,
    // pump, breathing, spin and flare) rather than a fixed world-unit allowance.
    // Each piece's diagonal covers all rotations; the strip extends .16 of its thickness.
    public static float DisplayReach(Form form, Shape shape, Vector3 pivot)
        => DisplayEnvelope(form,shape,pivot,out _);

    public static float DisplayEnvelope(Form form,Shape shape,Vector3 pivot,out Bounds envelope)
    {
        float reach=0f;
        Bounds bounds=default;
        bool any=false;
        void Part(Vector3 center,Vector3 travel,Vector3 size)
        {
            Vector3 d=center-pivot;
            d=new Vector3(Mathf.Abs(d.x),Mathf.Abs(d.y),Mathf.Abs(d.z))+travel;
            size.y*=1.32f;
            float extent=size.magnitude*.5f;
            reach=Mathf.Max(reach,d.magnitude+extent);
            Bounds part=new Bounds(center,2f*(travel+Vector3.one*extent));
            if(any) bounds.Encapsulate(part); else {bounds=part;any=true;}
        }
        Bounds body=shape.body;
        float w=body.size.x,h=body.size.y,l=body.size.z;
        Vector3 muzzle=shape.Muzzle;
        switch(form)
        {
            case Form.Rail:
                Bounds barrel=shape.Barrel;
                float segment=barrel.size.z/Count;
                for(int i=0;i<Count;i++)
                    Part(new Vector3(barrel.center.x,barrel.center.y,barrel.min.z+segment*(i+.5f)),
                        new Vector3(barrel.size.x*.45f,0,segment*1.16f),
                        new Vector3(barrel.size.x*1.33f,barrel.size.y*1.33f,segment*.92f));
                break;
            case Form.Orbit:
                float length=l*.42f;
                Part(muzzle+Vector3.forward*(w*.07f+length*.5f),
                    new Vector3(w*.63f,w*.63f,length*.24f),new Vector3(w*.28f,w*.13f,length));
                break;
            case Form.Fan:
                float petal=l*.26f;
                float radial=Mathf.Max(w,h)*.4f+w*.45f+petal*.5f;
                Part(muzzle-Vector3.forward*w*.15f,new Vector3(radial,radial,petal*.5f),new Vector3(w*.42f,w*.08f,petal));
                Bounds under=shape.hasUnder?shape.under:new Bounds(new Vector3(body.center.x,body.min.y-w*.3f,body.max.z-l*.25f),new Vector3(w*.8f,w*.5f,l*.35f));
                Part(under.center,new Vector3(under.extents.x+w*.07f,0,under.size.z*.65f),new Vector3(under.size.y*.9f,w*.1f,under.size.z*.95f));
                break;
            default:
                Part(body.center+new Vector3(0,h*.1f,l*.05f),new Vector3(body.extents.x+w*.46f,0,l*.46f),new Vector3(h*.55f,w*.1f,l*.60f));
                Part(new Vector3(muzzle.x,body.center.y+h*.1f,muzzle.z+w*.22f),new Vector3(0,0,w*1.33f),new Vector3(w*.78f*1.45f,h*.42f*1.45f,w*.16f));
                Part(new Vector3(body.center.x,body.min.y-w*.14f,body.max.z-l*.2f),new Vector3(0,w*.42f,0),new Vector3(w*.8f,w*.12f,l*.4f));
                break;
        }
        envelope=bounds;
        return reach;
    }

    // The highest point a piece reaches, for checking it stays under the sights
    public static float Top(Pose pose)
    {
        float top = float.MinValue;
        for (int c = 0; c < 8; c++)
        {
            Vector3 corner = Vector3.Scale(pose.size * 0.5f, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
            top = Mathf.Max(top, (pose.position + pose.rotation * corner).y);
        }
        return top;
    }
}
