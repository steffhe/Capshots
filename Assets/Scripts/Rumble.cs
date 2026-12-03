using UnityEngine;
using UnityEngine.InputSystem;

// Controller vibration for the local player: a short buzz per shot (stronger for heavier guns), a thump
// for a confirmed kill, a jolt for taking damage or a grenade going off nearby, and a long fade on dying.
// Only while the player is using a controller (MenuNavigation.UsingGamepad), with CONTROLLER VIBRATION on
// (GameSettings.ControllerVibration). Each pulse decays to nothing; a stronger one takes over from a
// weaker one. Local only; nothing is sent. Not in the browser build, where the Input System can't drive
// a gamepad's motors.
public class Rumble : MonoBehaviour
{
    private static Rumble instance;
    // The pulse playing: its strength on the low (heavy) and high (sharp) motors, and when it ends
    private float low, high, startedAt, endsAt;
    private bool running;

    // low and high 0 to 1; seconds until it has faded out
    public static void Pulse(float lowStrength, float highStrength, float seconds)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return;
#else
        if (!GameSettings.ControllerVibration || !MenuNavigation.UsingGamepad || Gamepad.current == null || seconds <= 0f) return;
        Rumble r = Instance();
        float now = Time.unscaledTime;
        // A weaker pulse doesn't cut a stronger one short
        float left = r.running ? Mathf.Clamp01((r.endsAt - now) / Mathf.Max(0.001f, r.endsAt - r.startedAt)) : 0f;
        if (Mathf.Max(lowStrength, highStrength) < Mathf.Max(r.low, r.high) * left) return;
        r.low = Mathf.Clamp01(lowStrength);
        r.high = Mathf.Clamp01(highStrength);
        r.startedAt = now;
        r.endsAt = now + seconds;
        r.running = true;
#endif
    }

    // A shot from the local player's gun: by how hard it shakes the view (Gun.shake: 0.12 for the machine
    // gun up to 1.4 for the sniper rifle), shorter for fast guns
    public static void Shot(Gun gun)
    {
        if (gun == null) return;
        float strength = Mathf.Clamp01(gun.shake / 1.4f);
        Pulse(0.15f + 0.45f * strength, 0.2f + 0.3f * strength, Mathf.Clamp(gun.fireRate * 0.6f, 0.05f, 0.16f));
    }

    public static void Stop()
    {
        if (instance == null) return;
        instance.running = false;
        instance.Apply(0f, 0f);
    }

    private static Rumble Instance()
    {
        if (instance == null)
        {
            instance = new GameObject("Rumble").AddComponent<Rumble>();
            DontDestroyOnLoad(instance.gameObject);
        }
        return instance;
    }

    private void Update()
    {
        if (!running) return;
        float now = Time.unscaledTime;
        if (now >= endsAt || !MenuNavigation.UsingGamepad || !GameSettings.ControllerVibration)
        {
            Stop();
            return;
        }
        float k = 1f - (now - startedAt) / Mathf.Max(0.001f, endsAt - startedAt);
        Apply(low * k, high * k);
    }

    private void Apply(float lowSpeed, float highSpeed)
    {
        Gamepad pad = Gamepad.current;
        if (pad != null) pad.SetMotorSpeeds(lowSpeed, highSpeed);
    }

    // Never leave the motors running: losing focus, pausing the app or quitting stops them
    private void OnApplicationFocus(bool focused)
    {
        if (!focused) Stop();
    }

    private void OnApplicationPause(bool paused)
    {
        if (paused) Stop();
    }

    private void OnDestroy()
    {
        Apply(0f, 0f);
        if (instance == this) instance = null;
    }
}
