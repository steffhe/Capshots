using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

// Things only the browser build needs. In other builds they do nothing or fall back to Unity's own state.
// The JavaScript side is Assets/Plugins/WebGL/Browser.jslib.
public static class Browser
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern int IsBrowserPointerLocked();
    [DllImport("__Internal")] private static extern void ReloadCapshotsPage();
    [DllImport("__Internal")] private static extern float BrowserDisplayScale();
    [DllImport("__Internal")] private static extern float BrowserKeyboardOcclusion();
    [DllImport("__Internal")] private static extern string GetBrowserDiagnosticInfo();
    [DllImport("__Internal")] private static extern int GetBrowserRefreshEstimate();
    [DllImport("__Internal")] private static extern int GetBrowserCanvasPreference();
    [DllImport("__Internal")] private static extern int GetBrowserAppliedCanvasPreference();
    [DllImport("__Internal")] private static extern void SetBrowserCanvasPreference(int value);
    [DllImport("__Internal")] private static extern int IsBrowserVisible();
    [DllImport("__Internal")] private static extern int GetBrowserWasmHeapMiB();
    public static int WasmHeapMiB => GetBrowserWasmHeapMiB();
    public static int RefreshEstimate => GetBrowserRefreshEstimate();
    public static int CanvasPreference => GetBrowserCanvasPreference();
    public static int AppliedCanvasPreference => GetBrowserAppliedCanvasPreference();
    public static void SetCanvasPreference(int value) => SetBrowserCanvasPreference(value);
    public static bool IsVisible => IsBrowserVisible() != 0;
    [DllImport("__Internal")] private static extern void SetBrowserLeaveWarning(int enabled);
    [DllImport("__Internal")] private static extern int IsBrowserTouchDevice();
    [DllImport("__Internal")] private static extern int GetBrowserPointerType();
    [DllImport("__Internal")] private static extern void ClearBrowserUrlQuery();
    [DllImport("__Internal")] private static extern void CopyBrowserText(string text);
    [DllImport("__Internal")] private static extern void ShareBrowserInvite(string text);
    [DllImport("__Internal")] private static extern int ReadBrowserGamepad(float[] values);
    [DllImport("__Internal")] private static extern string GetBrowserGamepadName();
    [DllImport("__Internal")] private static extern int GetBrowserGamepadIndex();
    [DllImport("__Internal")] private static extern int GetBrowserGamepadCount();
    [DllImport("__Internal")] private static extern int CapshotsCanScanQr();
    [DllImport("__Internal")] private static extern int CapshotsStartQrScan();
    [DllImport("__Internal")] private static extern string CapshotsPollQrScan();
    [DllImport("__Internal")] private static extern void CapshotsStopQrScan();
    // Scanning an invite's QR code with the camera (Launcher's Join Match): only where the browser can
    public static bool CanScanQr => CapshotsCanScanQr() != 0;
    public static bool StartQrScan() => CapshotsStartQrScan() != 0;
    public static string PollQrScan() => CapshotsPollQrScan();
    public static void StopQrScan() => CapshotsStopQrScan();

    // The controller in use, from the browser's Gamepad API (see BrowserGamepad)
    public static int ReadGamepad(float[] values) => ReadBrowserGamepad(values);
    public static string GamepadName => GetBrowserGamepadName();
    // Which of the browser's controllers that is (-1 for none), and how many it lists
    public static int GamepadIndex => GetBrowserGamepadIndex();
    public static int GamepadCount => GetBrowserGamepadCount();

    public static void ClearUrlQuery() => ClearBrowserUrlQuery();
    public static void CopyText(string text) => CopyBrowserText(text);

    private static int touchDevice = -1;

    public const bool IsBrowser = true;
    public static string DiagnosticInfo => GetBrowserDiagnosticInfo();
    public static bool IsPointerLocked => IsBrowserPointerLocked() != 0;
    public static void SetLeaveWarning(bool enabled) => SetBrowserLeaveWarning(enabled ? 1 : 0);

    // A phone or tablet: the main pointer is a finger rather than a mouse
    public static bool IsTouchDevice
    {
        get
        {
            if (touchDevice < 0) touchDevice = IsBrowserTouchDevice();
            return touchDevice != 0;
        }
    }

    public static int LastPointerType => GetBrowserPointerType();

    // Starts listening for the pointer type at launch, so a trackpad used in the menu already counts
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void StartPointerTracking() => GetBrowserPointerType();
#else
    public const bool IsBrowser = false;
    public static string DiagnosticInfo => "";
    public static int WasmHeapMiB => 0;
    public static int RefreshEstimate => 0;
    public static int CanvasPreference => 0;
    public static int AppliedCanvasPreference => 0;
    public static void SetCanvasPreference(int value) { }
    public static bool IsVisible => true;
    public static bool IsPointerLocked => Cursor.lockState == CursorLockMode.Locked;
    public static void SetLeaveWarning(bool enabled) { }
    public static bool IsTouchDevice => false;
    public static int LastPointerType => PointerNone;
    public static void ClearUrlQuery() { }
    public static void CopyText(string text) => GUIUtility.systemCopyBuffer = text;
    public static int ReadGamepad(float[] values) => GamepadNone;
    public static string GamepadName => "";
    public static int GamepadIndex => -1;
    public static int GamepadCount => 0;
    public static bool CanScanQr => false;
    public static bool StartQrScan() => false;
    public static string PollQrScan() => "";
    public static void StopQrScan() { }
#endif

    // What ReadGamepad found: no controller, one with the browser's "standard" layout, or another
    public const int GamepadNone = 0, GamepadStandard = 1, GamepadOther = 2;

    // Where the browser version is published, for invite links from the Windows version
    public const string PublishedUrl = "https://steffhe.github.io/Capshots/";

    // A link that joins this room code's match in the browser
    public static string InviteLink(string code)
    {
        string page = IsBrowser && !string.IsNullOrEmpty(Application.absoluteURL) ? Application.absoluteURL : PublishedUrl;
        return RoomCodes.InviteLink(page, code, NetworkSession.RoomRegion);
    }

    // Share the invite from an explicit button gesture. Unsupported platforms fall back
    // to copying the exact same URL; no account or external service is required.
    public static void ShareInvite(string url)
    {
        if (string.IsNullOrEmpty(url)) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        ShareBrowserInvite(url);
#elif UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var intent = new AndroidJavaObject("android.content.Intent", "android.intent.action.SEND");
            using var configured = intent.Call<AndroidJavaObject>("setType", "text/plain");
            using var filled = intent.Call<AndroidJavaObject>("putExtra", "android.intent.extra.TEXT", url);
            using var intentClass = new AndroidJavaClass("android.content.Intent");
            using var chooser = intentClass.CallStatic<AndroidJavaObject>("createChooser", intent, "Invite to Capshots");
            activity.Call("startActivity", chooser);
        }
        catch (System.Exception error)
        {
            Debug.LogWarning("Invite share unavailable: " + error.Message);
            CopyText(url);
        }
#else
        CopyText(url);
#endif
    }

    // The kind of pointer the player used last: a mouse or trackpad, or a finger or pen
    public const int PointerNone = 0, PointerMouse = 1, PointerTouch = 2;

    // Convert render pixels to CSS pixels (web) or approximate density-independent
    // units (native touch). The canvas may render at a different resolution.
    public static float DisplayUnitsPerPixel
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return Mathf.Max(.01f, BrowserDisplayScale());
#else
            return UITheme.IsPhone && Screen.dpi > 0 ? Mathf.Clamp(160f / Screen.dpi, .2f, 2f) : 1f;
#endif
        }
    }

    public static float KeyboardOcclusion
    {
        get
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return Mathf.Clamp01(BrowserKeyboardOcclusion());
#else
            return TouchScreenKeyboard.visible && Screen.height > 0 ? Mathf.Clamp01(TouchScreenKeyboard.area.height / Screen.height) : 0f;
#endif
        }
    }

    public static void RestartAfterNetworkFailure()
    {
        PlayerPrefs.Save();
#if UNITY_WEBGL && !UNITY_EDITOR
        SetBrowserLeaveWarning(0);
        ReloadCapshotsPage();
#else
        Application.Quit();
#endif
    }
}
