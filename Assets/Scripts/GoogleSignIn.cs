using System;
using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#endif

// Gets a Google ID token for CloudProfile's Sign in with Google. Local only, outside the network simulation.
// Browser build: Google Identity Services, shown over the game by Assets/Plugins/WebGL/Browser.jslib.
// Android: Credential Manager, in Assets/Plugins/Android/GoogleSignIn.androidlib (off until AndroidEnabled).
// Windows: the system browser signs in to Google, which redirects back to a one-off listener on
// 127.0.0.1 (OAuth for desktop apps, with PKCE); the code is then swapped for the ID token. That uses a
// separate Desktop OAuth client, whose secret CI writes to Resources/GoogleDesktopClient.txt (kept
// out of the repository); without it Windows shows username and password only.
// Results are polled (CloudProfile.Update calls Poll), so no platform needs a callback into managed code.
public static class GoogleSignIn
{
    // The Google Cloud project's OAuth client ID of type "Web application" (public, not a secret). The same
    // ID goes in the Unity Cloud dashboard's Google identity provider. Empty hides Sign in with Google.
    public const string WebClientId = "915436202892-vner1i1r3f2ci0h40h98too9cmgfqii5.apps.googleusercontent.com";

    // Set once the Google Cloud project has an Android OAuth client (package name + signing SHA-1)
    public const bool AndroidEnabled = false;

    // The OAuth client of type "Desktop app" for Windows; also added to the Unity dashboard's Google provider
    public const string DesktopClientId = "915436202892-dm4qh3qh8k15evauqt3ptb2p8jbg7di5.apps.googleusercontent.com";

    public static bool Supported => !string.IsNullOrEmpty(WebClientId) &&
        (Application.platform == RuntimePlatform.WebGLPlayer
         || (AndroidEnabled && Application.platform == RuntimePlatform.Android)
         || (IsWindows && !string.IsNullOrEmpty(DesktopClientId) && !string.IsNullOrEmpty(DesktopSecret)));

    // Windows signs in in the browser, out of the game's sight: the player may need to cancel from the game
    public static bool InBrowser => IsWindows;

    public static bool Waiting => pending != null;

    private static bool IsWindows => Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor;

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
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            StartDesktop();
#endif
        }
        catch (Exception e)
        {
            Debug.LogWarning("Could not open Google sign-in: " + e.Message);
            pending = null;
            done(null, "Couldn't open Google sign-in.");
        }
    }

    // Gives up on a sign-in left open in the browser (Windows)
    public static void Cancel()
    {
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        if (desktopCancel == null) return;
        cancelledByPlayer = true;
        desktopCancel.Cancel();
#endif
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
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
        result = Interlocked.Exchange(ref desktopResult, null) ?? "";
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

    private static string desktopSecret;
    private static string DesktopSecret
    {
        get
        {
            if (desktopSecret == null)
            {
                TextAsset file = Resources.Load<TextAsset>("GoogleDesktopClient");
                desktopSecret = file != null ? file.text.Trim() : "";
            }
            return desktopSecret;
        }
    }

#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
    private static string desktopResult;
    private static CancellationTokenSource desktopCancel;
    private static volatile bool cancelledByPlayer;
    // How long the browser sign-in may take before the game stops listening
    private const int DesktopTimeoutSeconds = 300;

    [Serializable]
    private class TokenResponse { public string id_token; public string error; public string error_description; }

    private static void StartDesktop()
    {
        desktopResult = null;
        cancelledByPlayer = false;
        string verifier = RandomUrlSafe(48);
        string state = RandomUrlSafe(16);
        string challenge;
        using (SHA256 sha = SHA256.Create()) challenge = UrlSafe(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));

        TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        desktopCancel?.Dispose();
        desktopCancel = new CancellationTokenSource(TimeSpan.FromSeconds(DesktopTimeoutSeconds));
        CancellationToken cancel = desktopCancel.Token;
        string secret = DesktopSecret;

        try
        {
            Application.OpenURL("https://accounts.google.com/o/oauth2/v2/auth"
                + "?client_id=" + Uri.EscapeDataString(DesktopClientId)
                + "&redirect_uri=" + Uri.EscapeDataString(redirect)
                + "&response_type=code&scope=" + Uri.EscapeDataString("openid email profile")
                + "&code_challenge=" + challenge + "&code_challenge_method=S256"
                + "&state=" + state + "&prompt=select_account");
        }
        catch
        {
            listener.Stop();
            throw;
        }

        Task.Run(async () =>
        {
            string result;
            try
            {
                string code = await WaitForCode(listener, state, cancel);
                result = code == null ? "cancel:" : await ExchangeCode(code, verifier, redirect, secret, cancel);
            }
            catch (Exception e)
            {
                result = cancelledByPlayer ? "cancel:" : cancel.IsCancellationRequested ? "error:timed out" : "error:" + e.Message;
            }
            finally
            {
                listener.Stop();
            }
            Interlocked.Exchange(ref desktopResult, result);
        });
    }

    // The browser's redirect: reads ?code=...&state=... and shows a page saying to go back to the game.
    // Null when the player declined in the browser. Anything else on the port (a browser's spare
    // connection, a favicon, a stale tab) is answered or dropped and the wait goes on.
    private static async Task<string> WaitForCode(TcpListener listener, string state, CancellationToken cancel)
    {
        using (cancel.Register(listener.Stop))
        {
            while (true)
            {
                TcpClient client = await listener.AcceptTcpClientAsync();
                // An idle connection is closed after a few seconds, or at once on cancel, so it can't hold up the redirect
                using (CancellationTokenSource idle = CancellationTokenSource.CreateLinkedTokenSource(cancel))
                using (idle.Token.Register(client.Close))
                using (client)
                {
                    idle.CancelAfter(TimeSpan.FromSeconds(5));
                    try
                    {
                        NetworkStream stream = client.GetStream();
                        byte[] buffer = new byte[8192];
                        int read = await stream.ReadAsync(buffer, 0, buffer.Length, idle.Token);
                        if (read <= 0) continue;
                        string request = Encoding.ASCII.GetString(buffer, 0, read);
                        string[] words = request.Split(' ');
                        string target = words.Length > 1 ? words[1] : "";
                        int query = target.IndexOf('?');
                        string code = null, error = null, returnedState = null;
                        if (query >= 0)
                        {
                            foreach (string pair in target.Substring(query + 1).Split('&'))
                            {
                                int eq = pair.IndexOf('=');
                                if (eq < 0) continue;
                                string key = pair.Substring(0, eq), value = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
                                if (key == "code") code = value;
                                else if (key == "error") error = value;
                                else if (key == "state") returnedState = value;
                            }
                        }
                        bool ours = returnedState == state;
                        if (!ours || (code == null && error == null))
                        {
                            await Respond(stream, "404 Not Found", "");
                            continue;
                        }
                        await Respond(stream, "200 OK", code != null
                            ? "Signed in. You can close this tab and go back to Capshots."
                            : "Sign-in didn't finish. You can close this tab and try again in Capshots.");
                        return code;
                    }
                    catch (Exception) when (!cancel.IsCancellationRequested)
                    {
                        // This connection failed (closed early, timed out): keep waiting for the redirect
                    }
                }
            }
        }
    }

    private static async Task Respond(NetworkStream stream, string status, string message)
    {
        string body = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"><title>Capshots</title></head>"
            + "<body style=\"font-family:system-ui,sans-serif;background:#0f1b2e;color:#e8f1ff;display:flex;align-items:center;justify-content:center;height:100vh;margin:0\">"
            + "<p style=\"font-size:20px\">" + message + "</p></body></html>";
        byte[] bytes = Encoding.UTF8.GetBytes(body);
        byte[] head = Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(head, 0, head.Length);
        await stream.WriteAsync(bytes, 0, bytes.Length);
    }

    // HttpWebRequest rather than HttpClient: the Windows build's .NET Framework profile doesn't reference System.Net.Http
    private static async Task<string> ExchangeCode(string code, string verifier, string redirect, string secret, CancellationToken cancel)
    {
        string form = "code=" + Uri.EscapeDataString(code)
            + "&client_id=" + Uri.EscapeDataString(DesktopClientId)
            + "&client_secret=" + Uri.EscapeDataString(secret)
            + "&redirect_uri=" + Uri.EscapeDataString(redirect)
            + "&grant_type=authorization_code"
            + "&code_verifier=" + Uri.EscapeDataString(verifier);
        byte[] body = Encoding.ASCII.GetBytes(form);
        HttpWebRequest request = WebRequest.CreateHttp("https://oauth2.googleapis.com/token");
        request.Method = "POST";
        request.ContentType = "application/x-www-form-urlencoded";
        // The async calls ignore Timeout: abort on cancel or after 30 seconds instead
        using (CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
        using (limit.Token.Register(request.Abort))
        {
            limit.CancelAfter(TimeSpan.FromSeconds(30));
            return await ReadToken(request, body);
        }
    }

    private static async Task<string> ReadToken(HttpWebRequest request, byte[] body)
    {
        using (Stream upload = await request.GetRequestStreamAsync()) await upload.WriteAsync(body, 0, body.Length);
        string text;
        try
        {
            using (WebResponse response = await request.GetResponseAsync())
            using (StreamReader reader = new StreamReader(response.GetResponseStream())) text = await reader.ReadToEndAsync();
        }
        catch (WebException e) when (e.Response != null)
        {
            using (StreamReader reader = new StreamReader(e.Response.GetResponseStream())) text = await reader.ReadToEndAsync();
        }
        TokenResponse token = JsonUtility.FromJson<TokenResponse>(text);
        if (token != null && !string.IsNullOrEmpty(token.id_token)) return "token:" + token.id_token;
        return "error:" + (token?.error_description ?? token?.error ?? "no token");
    }

    private static string RandomUrlSafe(int bytes)
    {
        byte[] data = new byte[bytes];
        using (RandomNumberGenerator random = RandomNumberGenerator.Create()) random.GetBytes(data);
        return UrlSafe(data);
    }

    private static string UrlSafe(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
#endif
}
