using System;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

// Gets a Google ID token for CloudProfile's Sign in with Google. Local only, outside the network simulation.
// Browser build: Google Identity Services, shown over the game by Assets/Plugins/WebGL/Browser.jslib.
// Android: Credential Manager, in Assets/Plugins/Android/GoogleSignIn.androidlib. Other platforms
// (Windows, the Editor) have no Google sign-in and use username and password. The result is polled
// (CloudProfile.Update calls Poll) so neither side needs a callback into managed code.
public static class GoogleSignIn
{
    // The Google Cloud project's OAuth client ID of type "Web application" (public, not a secret). The same
    // ID goes in the Unity Cloud dashboard's Google identity provider. Empty hides Sign in with Google.
    public const string WebClientId = "915436202892-vner1i1r3f2ci0h40h98too9cmgfqii5.apps.googleusercontent.com";

    // Set once the Google Cloud project has an Android OAuth client (package name + signing SHA-1)
    public const bool AndroidEnabled = false;

    public static bool Supported => !string.IsNullOrEmpty(WebClientId) &&
        (Application.platform == RuntimePlatform.WebGLPlayer || (AndroidEnabled && Application.platform == RuntimePlatform.Android));

    public static bool Waiting => pending != null;

    // The token, or null and what went wrong (null when the player cancelled)
    private static Action<string, string> pending;
#if UNITY_ANDROID && !UNITY_EDITOR
    private static AndroidJavaClass bridge;
    private static AndroidJavaClass Bridge => bridge ??= new AndroidJavaClass("com.capshots.signin.GoogleSignInBridge");
#endif

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern void CapshotsGoogleSignIn(string clientId);
    [DllImport("__Internal")] private static extern string CapshotsGoogleSignInResult();
#endif

    public static void Request(Action<string, string> done)
    {
        if (!Supported || pending != null)
        {
            done(null, Supported ? "Google sign-in is already open." : "Google sign-in isn't available here.");
            return;
        }
        pending = done;
        try
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            CapshotsGoogleSignIn(WebClientId);
#elif UNITY_ANDROID && !UNITY_EDITOR
            using (AndroidJavaClass player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (AndroidJavaObject activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                Bridge.CallStatic("signIn", activity, WebClientId);
#endif
        }
        catch (Exception e)
        {
            Debug.LogWarning("Could not open Google sign-in: " + e.Message);
            pending = null;
            done(null, "Couldn't open Google sign-in.");
        }
    }

    // "token:<id token>", "cancel:" or "error:<message>" once the sign-in finishes
    public static void Poll()
    {
        if (pending == null) return;
        string result = "";
#if UNITY_WEBGL && !UNITY_EDITOR
        result = CapshotsGoogleSignInResult();
#elif UNITY_ANDROID && !UNITY_EDITOR
        result = Bridge.CallStatic<string>("poll");
#endif
        if (string.IsNullOrEmpty(result)) return;
        Action<string, string> done = pending;
        pending = null;
        if (result.StartsWith("token:", StringComparison.Ordinal)) done(result.Substring(6), null);
        else if (result.StartsWith("cancel:", StringComparison.Ordinal)) done(null, null);
        else
        {
            Debug.LogWarning("Google sign-in failed: " + result);
            done(null, "Google sign-in didn't work. Try again.");
        }
    }
}
