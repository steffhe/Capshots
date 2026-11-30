using UnityEngine;

// Presentation profiles shared by the weapon mount, machined parts and replay. None of these
// timings feed into movement, shots or the weapon's simulation.
public static class GunHandling
{
    public readonly struct Profile
    {
        public readonly float response, hoverRate, weight, recoilReturn, partRise, partReturn, opening, assembly;

        public Profile(float response, float hoverRate, float weight, float recoilReturn, float partRise,
            float partReturn, float opening, float assembly)
        {
            this.response = response;
            this.hoverRate = hoverRate;
            this.weight = weight;
            this.recoilReturn = recoilReturn;
            this.partRise = partRise;
            this.partReturn = partReturn;
            this.opening = opening;
            this.assembly = assembly;
        }
    }

    public static Profile For(GunSatelliteLayout.Form form) => form switch
    {
        GunSatelliteLayout.Form.Fan => new Profile(6.5f, 0.78f, 1.18f, 6f, 0.022f, 10f, 1.18f, 1.2f),
        GunSatelliteLayout.Form.Orbit => new Profile(13f, 1.4f, 0.7f, 18f, 0.012f, 28f, 0.76f, 0.82f),
        GunSatelliteLayout.Form.Rail => new Profile(8f, 0.64f, 1.0f, 8.5f, 0.02f, 12f, 1.06f, 1.05f),
        _ => new Profile(11f, 1.08f, 0.76f, 14f, 0.014f, 22f, 0.84f, 0.9f),
    };

    public static float Aim(float current, bool aiming, Gun gun, float dt)
    {
        float rate = gun != null && gun.aimSpeed > 0f
            ? gun.aimSpeed + 0.4f * For(GunSatelliteLayout.FormOf(gun)).response : 15f;
        if (!aiming) rate *= 0.8f;
        return Mathf.Lerp(current, aiming ? 1f : 0f, LookRules.Ease(rate, dt));
    }

    // Reduced to zero at full ADS so movement never drags the sights away from the centre.
    public static float FreeMotion(float aim) => 1f - Mathf.SmoothStep(0f, 1f, aim);

    public static Vector3 Hover(float phase)
    {
        return new Vector3(Mathf.Sin(phase * 1.6f) * 0.009f,
            (Mathf.Sin(phase * 2.7f) + 0.18f * Mathf.Sin(phase * 5.4f)) * 0.011f,
            Mathf.Cos(phase * 1.6f) * 0.005f);
    }

    public static float Landing(float age, float fallSpeed, Profile profile)
    {
        float t = Mathf.Clamp01(age * profile.response * 0.65f);
        float strength = Mathf.InverseLerp(2.5f, 13f, fallSpeed);
        return Mathf.Sin(Mathf.PI * t) * (1f - t) * strength * profile.weight;
    }

    public static float PartKick(float age, Profile profile)
    {
        if (age < 0f) return 0f;
        if (age < profile.partRise) return age / profile.partRise;
        return Mathf.Exp(-(age - profile.partRise) * profile.partReturn);
    }

    public static float CellOpening(float progress, float inserted)
    {
        float open = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.04f, 0.2f, progress));
        float close = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(inserted - 0.08f, inserted + 0.045f, progress));
        return open * (1f - close);
    }

    public static float LowPowerPulse(float energy, float time, Profile profile)
    {
        float low = 1f - Mathf.InverseLerp(0.08f, 0.26f, energy);
        float pulse = 0.5f + 0.5f * Mathf.Sin(time * (4.4f + 0.65f * profile.hoverRate));
        return 1f + 0.38f * low * pulse;
    }

    public static Vector3 SightPosition(Transform anchor, Transform hip, Transform ads, float aim)
    {
        Transform space = anchor.parent;
        return Vector3.Lerp(space.InverseTransformPoint(hip.position), space.InverseTransformPoint(ads.position), aim);
    }

    public struct Motion
    {
        public Vector3 velocity; // Normalised local strafe/forward in x/y, vertical metres per second in z
        public bool grounded, sprinting, sliding;
    }

    // Live and replay use the same state. The replay advances this at each recorded movement tick.
    public struct Mount
    {
        private Vector3 offset, angles;
        private Vector2 trail;
        private float phase, slide, landingAge, landingSpeed, fallSpeed, idleScale, landing;
        private bool airborne;

        public void Advance(Motion motion, Profile profile, float dt)
        {
            float ease = LookRules.Ease(profile.response, dt);
            phase += dt * profile.hoverRate;
            landingAge += dt;
            if (!motion.grounded)
            {
                if (!airborne || motion.velocity.z > 0f) fallSpeed = 0f;
                airborne = true;
                fallSpeed = Mathf.Max(fallSpeed, -motion.velocity.z);
            }
            else if (airborne)
            {
                landingSpeed = fallSpeed;
                landingAge = 0f;
                fallSpeed = 0f;
                airborne = false;
            }
            landing = Landing(landingAge, landingSpeed, profile);
            slide = Mathf.MoveTowards(slide, motion.sliding ? 1f : 0f, dt / (motion.sliding ? 0.1f : 0.18f));
            float slideBlend = Mathf.SmoothStep(0f, 1f, slide);
            Vector2 move = new Vector2(motion.velocity.x, motion.velocity.y);
            float run = motion.sprinting ? Mathf.InverseLerp(0.25f, 1f, move.magnitude) * (1f - slideBlend) : 0f;
            trail = Vector2.Lerp(trail, Vector2.ClampMagnitude(move, 1f), ease);
            offset = Vector3.Lerp(offset, new Vector3(
                -trail.x * 0.026f - 0.055f * slideBlend,
                -0.012f * Mathf.Abs(trail.y) - 0.09f * run * profile.weight - 0.028f * slideBlend,
                -0.03f * trail.y - 0.03f * run), ease);
            angles = Vector3.Lerp(angles, new Vector3(
                12f * run * profile.weight + 3f * slideBlend,
                -7f * run - 13f * slideBlend,
                -3f * trail.x + 5f * run + 9f * slideBlend), ease);
            idleScale = 1f - 0.65f * Mathf.Max(run, slideBlend);
        }

        public Vector3 Offset(float aim) => FreeMotion(aim) * (offset + Hover(phase) * idleScale + Vector3.down * (0.135f * landing));
        public Quaternion Rotation(float aim) => Quaternion.Euler(FreeMotion(aim) * (angles + Vector3.right * (8f * landing)));
    }

    public struct Recoil
    {
        public float Pitch { get; private set; }
        public float Travel { get; private set; }

        public void Fire(Gun gun, float aim)
        {
            float scale = Mathf.Lerp(1f, 0.46f, aim);
            Pitch = Mathf.Min(Pitch + gun.recoil * scale, gun.recoil * 1.65f);
            Travel = Mathf.Min(Travel + gun.kickback * scale, gun.kickback * 1.65f);
        }

        public void Recover(Profile profile, float dt)
        {
            Pitch *= 1f - LookRules.Ease(profile.recoilReturn, dt);
            Travel *= 1f - LookRules.Ease(profile.recoilReturn * 0.82f, dt);
        }

        public void Apply(Transform model, Quaternion sway)
        {
            model.localPosition = Vector3.back * Travel;
            model.localRotation = sway * Quaternion.Euler(-Pitch, 0f, 0f);
        }
    }
}
