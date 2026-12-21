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

// Short, self-terminating local patterns. Never route touch cues to a controller.
internal static class MobileHaptics
{
    private const int Tick = 1, Impact = 2, Warning = 3, Reward = 4;
    private static float nextAutomatic, nextDamage;
#if (UNITY_ANDROID || UNITY_WEBGL) && !UNITY_EDITOR
    private static float busyUntil;
#endif
    private static int priority;

    internal static void Shot(Gun gun)
    {
        if (!TouchControls.UsingTouch || gun == null) return;
        switch (GunSatelliteLayout.FormOf(gun))
        {
            case GunSatelliteLayout.Form.Orbit:
                if (Time.unscaledTime < nextAutomatic) return;
                nextAutomatic = Time.unscaledTime + .16f;
                Play(14, 100, Impact);
                break;
            case GunSatelliteLayout.Form.Fan: Play(46, 240, Impact); break;
            case GunSatelliteLayout.Form.Rail: Play(26, 255, Impact); break;
            default: Play(19, 130, Impact); break;
        }
    }

    internal static void Wheel() => Play(10, 90, Tick, wheel: true);
    internal static void Reload() => Play(15, 125, Tick);
    internal static void Dash() => Play(30, 175, Impact);
    internal static void Capshot() => Play(24, 245, Reward, 36);

    internal static void Damage()
    {
        if (!TouchControls.UsingTouch || Time.unscaledTime < nextDamage) return;
        nextDamage = Time.unscaledTime + .18f;
        Play(55, 200, Warning);
    }

    private static void Play(int ms, int amplitude, int rank, int second = 0, bool wheel = false)
    {
#if (UNITY_ANDROID || UNITY_WEBGL) && !UNITY_EDITOR
        if (!TouchControls.UsingTouch || !Application.isFocused || Pause.paused || GameInput.Blocked ||
            GameInput.LookCaptured || (!wheel && !TouchControls.CombatActive)) return;
        float now = Time.unscaledTime;
        if (now < busyUntil && rank <= priority) return;
        float level = GameSettings.TouchHaptics;
        if (level <= 0f) return;

        // Duration also conveys intensity on fixed-amplitude motors and in browsers.
        float scale = Mathf.Lerp(.4f, 1f, level);
        int first = Mathf.RoundToInt(ms * scale);
        int tail = Mathf.RoundToInt(second * scale);
#if UNITY_ANDROID
        if (!Vibrate(first, tail, Mathf.Max(1, Mathf.RoundToInt(amplitude * level)))) return;
#else
        if (CapshotsVibrate(first, tail) == 0) return;
#endif
        priority = rank;
        busyUntil = now + (first + (tail > 0 ? 48 + tail : 0)) * .001f;
#endif
    }

    internal static void Stop()
    {
        nextAutomatic = nextDamage = 0f;
        if (priority == 0) return;
        priority = 0;
        // The next cue can play immediately because priority is zero.
#if UNITY_ANDROID && !UNITY_EDITOR
        try { vibrator?.Call("cancel"); }
        catch (System.Exception) { unavailable = true; }
#elif UNITY_WEBGL && !UNITY_EDITOR
        CapshotsVibrate(0, 0);
#endif
    }

    internal static void Dispose()
    {
        Stop();
#if UNITY_ANDROID && !UNITY_EDITOR
        vibrator?.Dispose();
        effect?.Dispose();
        vibrator = null;
        effect = null;
        unavailable = false;
#endif
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern int CapshotsVibrate(int first, int second);
#elif UNITY_ANDROID && !UNITY_EDITOR
    private static AndroidJavaObject vibrator;
    private static AndroidJavaClass effect;
    private static bool unavailable, variableAmplitude;

    private static bool Vibrate(int first, int tail, int amplitude)
    {
        if (unavailable) return false;
        try
        {
            if (vibrator == null)
            {
                using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    if (activity == null) return false;
                    vibrator = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                }
                if (vibrator == null || !vibrator.Call<bool>("hasVibrator"))
                {
                    unavailable = true;
                    return false;
                }
                using (var version = new AndroidJavaClass("android.os.Build$VERSION"))
                    if (version.GetStatic<int>("SDK_INT") >= 26)
                        effect = new AndroidJavaClass("android.os.VibrationEffect");
                variableAmplitude = effect != null && vibrator.Call<bool>("hasAmplitudeControl");
            }

            if (effect == null)
            {
                if (tail == 0) vibrator.Call("vibrate", (long)first);
                else vibrator.Call("vibrate", new long[] { 0, first, 48, tail }, -1);
            }
            else
            {
                int power = variableAmplitude ? amplitude : -1;
                using (var pattern = tail == 0
                    ? effect.CallStatic<AndroidJavaObject>("createOneShot", (long)first, power)
                    : effect.CallStatic<AndroidJavaObject>("createWaveform",
                        new long[] { first, 48, tail }, new int[] { power, 0, power }, -1))
                    vibrator.Call("vibrate", pattern);
            }
            return true;
        }
        catch (System.Exception error)
        {
            // Disable once for this session if device policy or the JNI bridge rejects vibration.
            Debug.LogWarning("Touch vibration unavailable: " + error.Message);
            unavailable = true;
            return false;
        }
    }
#endif
}
