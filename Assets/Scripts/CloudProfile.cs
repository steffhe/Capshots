using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Unity.Services.Authentication;
using Unity.Services.CloudSave;
using Unity.Services.CloudSave.Models;
using Unity.Services.Core;
using UnityEngine;

// Cross-device profiles with Unity Gaming Services. Runs on every client, outside the network
// simulation (no gameplay or match state). At startup it signs in as a guest in the background,
// then keeps the profile (ProfileData) and the portable settings (CloudSettingsRules.Keys) in
// Cloud Save. Each sync loads the cloud copy, merges it into the local one (ProfileMerge; for
// settings the newer copy wins) and writes the result back with the write locks it loaded, so a
// write from another device in between fails and is merged on the next try. Syncs run at most
// every 30 seconds while something changed, and when the app is paused or hidden. The local
// profile (Data) stays the cache: the game plays offline and catches up on the next sync.
// An account links the guest profile, so another device can sign in to it: Sign in with Google
// (GoogleSignIn: the browser build and Android) or a username and password (everywhere). Without a linked
// Unity Cloud project, or offline, everything stays local and it retries now and then.
public class CloudProfile : MonoBehaviour
{
    public enum State { Starting, Offline, Guest, Account }

    public static State Status { get; private set; } = State.Starting;
    public static bool SignedIn => Status == State.Guest || Status == State.Account;
    public static string AccountName => PlayerPrefs.GetString(AccountNameKey, "");
    public static bool Busy => instance != null && instance.busy;
    // Local changes not uploaded yet (the profile card's sync status)
    public static bool Pending => dirty;
    // The last sync's outcome, for the settings' ACCOUNT tab
    public static string SyncNote { get; private set; } = "";
    // The status, the sync note or the profile changed
    public static event Action Changed;

    private const string ProfileKey = "profile", SettingsKey = "settings";
    private const string AccountNameKey = "account.username", NudgedKey = "account.nudged";
    private const string SettingsUtcKey = "cloud.settingsUtc", SettingsHashKey = "cloud.settingsHash";
    private const float SyncInterval = 30f;
    // Guests are asked to make an account once they have this much to lose
    private const int NudgeLevel = 5;

    private static CloudProfile instance;
    private static bool dirty;
    private bool busy, started;
    private float nextSync, nextRetry, retryDelay = 30f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Create()
    {
#if DEVELOPMENT_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
        if (SessionProbe.Enabled) return;
#endif
        if (instance != null) return;
        GameObject go = new GameObject("Cloud Profile");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<CloudProfile>();
    }

    // The local profile changed (Data.SaveProfile): upload it with the next sync
    public static void MarkDirty() => dirty = true;

    private void Update()
    {
        GoogleSignIn.Poll();
        if (Status == State.Starting)
        {
            // Launcher loads the profile; sync it once it has
            if (!started && Data.ProfileLoaded)
            {
                started = true;
                _ = StartUp();
            }
            return;
        }
        if (Status == State.Offline)
        {
            if (!busy && Time.unscaledTime >= nextRetry) _ = StartUp();
            return;
        }
        if (busy || Time.unscaledTime < nextSync) return;
        nextSync = Time.unscaledTime + SyncInterval;
        if (SettingsChanged()) dirty = true;
        if (dirty) _ = Sync(false);
    }

    // A phone going to the background or a browser tab being hidden may be the last chance to upload
    private void OnApplicationPause(bool paused)
    {
        if (paused) SyncNow();
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) SyncNow();
    }

    private void SyncNow()
    {
        // Not more than every few seconds: a browser tab loses focus at every click outside it
        if (!SignedIn || busy || Time.unscaledTime < nextSync - SyncInterval + 5f) return;
        if (SettingsChanged()) dirty = true;
        if (dirty) _ = Sync(false);
    }

    private async Task StartUp()
    {
        busy = true;
        try
        {
            if (UnityServices.State == ServicesInitializationState.Uninitialized) await UnityServices.InitializeAsync();
            if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
            retryDelay = 30f;
            SetStatus(string.IsNullOrEmpty(AccountName) ? State.Guest : State.Account);
            // A saved account's session coming back is a restore, not a new guest
            Telemetry.SignIn(Status == State.Account ? "restore" : "guest", true);
        }
        catch (Exception e)
        {
            Debug.LogWarning("Cloud save unavailable: " + e.Message);
            nextRetry = Time.unscaledTime + retryDelay;
            retryDelay = Mathf.Min(retryDelay * 2f, 600f);
            SetStatus(State.Offline);
            return;
        }
        finally
        {
            busy = false;
        }
        SettingsChanged();
        await Sync(false);
    }

    private static void SetStatus(State state)
    {
        Status = state;
        Changed?.Invoke();
    }

    #region Sync

    // Load, merge, write back. preferCloud: the account's picks and settings win (signing in on a new device).
    private async Task Sync(bool preferCloud)
    {
        if (busy || !SignedIn) return;
        busy = true;
        try
        {
            Dictionary<string, Item> items = await CloudSaveService.Instance.Data.Player.LoadAsync(new HashSet<string> { ProfileKey, SettingsKey });
            string cloudProfile = null, cloudSettings = null, profileLock = null, settingsLock = null;
            if (items.TryGetValue(ProfileKey, out Item p))
            {
                cloudProfile = p.Value.GetAs<string>();
                profileLock = p.WriteLock;
            }
            if (items.TryGetValue(SettingsKey, out Item s))
            {
                cloudSettings = s.Value.GetAs<string>();
                settingsLock = s.WriteLock;
            }

            ProfileData local = Launcher.myProfile;
            bool profileChanged = false;
            if (!string.IsNullOrEmpty(cloudProfile))
            {
                ProfileData cloud = JsonUtility.FromJson<ProfileData>(cloudProfile);
                if (cloud != null)
                {
                    string before = JsonUtility.ToJson(local);
                    ProfileMerge.Merge(local, cloud, preferCloud);
                    profileChanged = JsonUtility.ToJson(local) != before;
                    if (profileChanged) Data.SaveMerged(local);
                }
            }

            bool settingsChanged = false;
            // Preferences can change while the cloud read is in flight. Stamp the
            // current snapshot before comparing timestamps or writing it back.
            bool deferSettings = GameInput.IsRebinding || GameInput.ConflictPending;
            if (!deferSettings && !preferCloud) SettingsChanged();
            long localUtc = SettingsUtc;
            CloudSettings cloudCopy = string.IsNullOrEmpty(cloudSettings) ? null : JsonUtility.FromJson<CloudSettings>(cloudSettings);
            if (cloudCopy != null && cloudCopy.values != null && cloudCopy.values.Count > 0 && (preferCloud || cloudCopy.utc > localUtc) && !deferSettings)
            {
                ApplySettings(cloudCopy);
                localUtc = cloudCopy.utc;
                settingsChanged = true;
            }

            // Settings arriving mid-rebind wait for the next sync. Changes made while this sync waited go up with the next one.
            dirty = deferSettings;
            string profileJson = JsonUtility.ToJson(local);
            string settingsJson = deferSettings ? null : JsonUtility.ToJson(CaptureSettings(localUtc));
            Dictionary<string, SaveItem> save = new Dictionary<string, SaveItem>();
            if (profileJson != cloudProfile) save[ProfileKey] = new SaveItem(profileJson, profileLock);
            if (!deferSettings && settingsJson != cloudSettings) save[SettingsKey] = new SaveItem(settingsJson, settingsLock);
            if (save.Count > 0) await CloudSaveService.Instance.Data.Player.SaveAsync(save);

            // A settings edit during the upload must also keep sign-out from
            // discarding the unsent snapshot.
            if (GameInput.IsRebinding || GameInput.ConflictPending || SettingsChanged()) dirty = true;
            SyncNote = dirty ? "Changes pending sync." :
                "Synced at " + DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
            if (profileChanged || settingsChanged) ProfileUpdated(settingsChanged);
            NudgeGuest();
        }
        catch (Exception e)
        {
            // A conflict (another device wrote first), a lost connection or a rate limit: merge and try again later
            dirty = true;
            Debug.LogWarning("Cloud save sync failed: " + e.Message);
            SyncNote = "Couldn't sync. Trying again soon.";
        }
        finally
        {
            busy = false;
            nextSync = Time.unscaledTime + SyncInterval;
            Changed?.Invoke();
        }
    }

    // Everything showing the profile or the settings catches up
    private static void ProfileUpdated(bool settings)
    {
        if (settings)
        {
            GameSettings.ReloadSaved();
            GameInput.ReloadBindings();
        }
        GameSettings.ProfileChanged();
        if (Launcher.Instance != null) Launcher.Instance.CloudProfileChanged();
    }

    // Once, in the main menu: a guest with a few levels is asked to make an account so they can't lose them
    private static void NudgeGuest()
    {
        if (Status != State.Guest || Launcher.myProfile.level < NudgeLevel || PlayerPrefs.GetInt(NudgedKey, 0) == 1) return;
        if (Launcher.Instance == null || MenuDialog.IsOpen) return;
        PlayerPrefs.SetInt(NudgedKey, 1);
        PlayerPrefs.Save();
        Launcher.Instance.OfferAccount();
    }

    #endregion

    #region Settings

    private static long SettingsUtc
    {
        get => long.TryParse(PlayerPrefs.GetString(SettingsUtcKey, "0"), out long utc) ? utc : 0;
        set => PlayerPrefs.SetString(SettingsUtcKey, value.ToString(CultureInfo.InvariantCulture));
    }

    // Stamps the settings' time when they changed since the last look. True if they had.
    private static bool SettingsChanged()
    {
        string hash = CloudSettingsRules.Hash(JsonUtility.ToJson(CaptureSettings(0)));
        if (hash == PlayerPrefs.GetString(SettingsHashKey, "")) return false;
        PlayerPrefs.SetString(SettingsHashKey, hash);
        SettingsUtc = DateTime.UtcNow.Ticks;
        PlayerPrefs.Save();
        return true;
    }

    private static CloudSettings CaptureSettings(long utc)
    {
        CloudSettings settings = new CloudSettings { utc = utc };
        foreach (string entry in CloudSettingsRules.Keys)
        {
            string key = entry.Substring(2);
            if (!PlayerPrefs.HasKey(key)) continue;
            string value = entry[0] == 'f' ? PlayerPrefs.GetFloat(key).ToString("R", CultureInfo.InvariantCulture)
                : entry[0] == 'i' ? PlayerPrefs.GetInt(key).ToString(CultureInfo.InvariantCulture)
                : PlayerPrefs.GetString(key);
            settings.values.Add(new CloudSetting { key = key, value = value });
        }
        return settings;
    }

    private static void ApplySettings(CloudSettings settings)
    {
        foreach (CloudSetting setting in settings.values)
        {
            if (setting == null || setting.key == null) continue;
            string entry = Array.Find(CloudSettingsRules.Keys, k => k.Substring(2) == setting.key);
            if (entry == null) continue;
            if (entry[0] == 'f' && float.TryParse(setting.value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)) PlayerPrefs.SetFloat(setting.key, f);
            else if (entry[0] == 'i' && int.TryParse(setting.value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i)) PlayerPrefs.SetInt(setting.key, i);
            else if (entry[0] == 's') PlayerPrefs.SetString(setting.key, setting.value ?? "");
        }
        SettingsUtc = settings.utc;
        PlayerPrefs.SetString(SettingsHashKey, CloudSettingsRules.Hash(JsonUtility.ToJson(CaptureSettings(0))));
        PlayerPrefs.Save();
    }

    #endregion

    #region Accounts

    // Turns this guest profile into an account. done gets null when it worked, otherwise what went wrong.
    public static async void CreateAccount(string name, string password, Action<string> done)
    {
        string problem = Ready() ?? AccountRules.Check(name, password);
        if (problem != null) { done(problem); return; }
        instance.busy = true;
        try
        {
            await AuthenticationService.Instance.AddUsernamePasswordAsync(name, password);
            PlayerPrefs.SetString(AccountNameKey, name);
            PlayerPrefs.Save();
            SetStatus(State.Account);
            Telemetry.SignIn("create", true);
            done(null);
        }
        catch (Exception e)
        {
            Debug.LogWarning("Could not create account: " + e.Message);
            Telemetry.SignIn("create", false);
            done("Couldn't create the account. The username may be taken.");
            return;
        }
        finally
        {
            instance.busy = false;
        }
        await instance.Sync(false);
    }

    // Signs in to an account made on another device. This device's progress is merged into it; its
    // name, cap, face and settings are the account's.
    public static async void SignIn(string name, string password, Action<string> done)
    {
        string problem = Ready();
        if (problem == null && Launcher.Instance == null) problem = "Sign in from the main menu.";
        if (problem == null && (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(password))) problem = "Enter your username and password.";
        if (problem != null) { done(problem); return; }
        instance.busy = true;
        try
        {
            // Keeps the guest's session, to go back to if this fails
            AuthenticationService.Instance.SignOut();
            await AuthenticationService.Instance.SignInWithUsernamePasswordAsync(name, password);
            PlayerPrefs.SetString(AccountNameKey, name);
            PlayerPrefs.Save();
            SetStatus(State.Account);
            Telemetry.SignIn("username", true);
            done(null);
        }
        catch (Exception e)
        {
            Debug.LogWarning("Could not sign in: " + e.Message);
            Telemetry.SignIn("username", false);
            try
            {
                if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
            }
            catch (Exception guest)
            {
                Debug.LogWarning("Could not return to the guest profile: " + guest.Message);
                SetStatus(State.Offline);
            }
            done("Couldn't sign in. Check the username and password.");
            return;
        }
        finally
        {
            instance.busy = false;
        }
        await instance.Sync(true);
    }

    // Uploads the last changes, then leaves the account: this device starts a fresh guest profile
    // (the progress stays in the account). Main menu only, where nothing else holds the profile.
    public static async void SignOut(Action<string> done)
    {
        string problem = Ready();
        if (problem == null && Status != State.Account) problem = "You're not signed in.";
        if (problem == null && Launcher.Instance == null) problem = "Sign out from the main menu.";
        if (problem != null) { done(problem); return; }
        if (SettingsChanged()) dirty = true;
        await instance.Sync(false);
        if (dirty)
        {
            done("Couldn't save your latest progress, so you're still signed in. Try again in a moment.");
            return;
        }
        instance.busy = true;
        try
        {
            await Friends.GoOffline();
            AuthenticationService.Instance.SignOut(true);
            PlayerPrefs.DeleteKey(AccountNameKey);
            PlayerPrefs.DeleteKey(SettingsUtcKey);
            PlayerPrefs.Save();
            Launcher.myProfile = new ProfileData();
            Data.SaveMerged(Launcher.myProfile);
            ProfileUpdated(false);
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
            SetStatus(State.Guest);
            done(null);
        }
        catch (Exception e)
        {
            Debug.LogWarning("Could not start a guest profile: " + e.Message);
            SetStatus(State.Offline);
            done(null);
        }
        finally
        {
            instance.busy = false;
        }
        await instance.Sync(false);
    }

    // Sign in with Google. A guest's profile becomes the Google account's; if that Google account
    // already has a profile, this device signs in to it and its progress is merged in, as with SignIn.
    public static void SignInWithGoogle(Action<string> done)
    {
        string problem = Ready();
        if (problem == null && Launcher.Instance == null) problem = "Sign in from the main menu.";
        if (problem == null && !GoogleSignIn.Supported) problem = "Google sign-in isn't available here.";
        if (problem != null) { done(problem); return; }
        // Syncing carries on while the player is in Google's prompt
        GoogleSignIn.Request((token, error) =>
        {
            if (token == null) done(error ?? "Sign-in cancelled.");
            // The menu may have been left (a party invite) while the prompt was open
            else if (Launcher.Instance == null) done("Sign in from the main menu.");
            else if (instance.busy) done("Still syncing. Try again in a moment.");
            else _ = instance.UseGoogleToken(token, done);
        });
    }

    private async Task UseGoogleToken(string token, Action<string> done)
    {
        busy = true;
        bool linked = false;
        try
        {
            await AuthenticationService.Instance.LinkWithGoogleAsync(token);
            linked = true;
        }
        catch (AuthenticationException e) when (e.ErrorCode == AuthenticationErrorCodes.AccountAlreadyLinked)
        {
            // The Google account already has a profile: sign in to it instead
        }
        catch (Exception e)
        {
            // Anything else (a lost connection): stay the guest, rather than leave its profile behind
            Debug.LogWarning("Could not link Google to the guest profile: " + e.Message);
            Telemetry.SignIn("google", false);
            busy = false;
            done("Couldn't sign in with Google. Try again.");
            return;
        }
        if (!linked)
        {
            try
            {
                AuthenticationService.Instance.SignOut();
                await AuthenticationService.Instance.SignInWithGoogleAsync(token);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Could not sign in with Google: " + e.Message);
                Telemetry.SignIn("google", false);
                try
                {
                    if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
                }
                catch (Exception guest)
                {
                    Debug.LogWarning("Could not return to the guest profile: " + guest.Message);
                    SetStatus(State.Offline);
                }
                busy = false;
                done("Couldn't sign in with Google. Try again.");
                return;
            }
        }
        PlayerPrefs.SetString(AccountNameKey, AccountRules.TokenName(token));
        PlayerPrefs.Save();
        SetStatus(State.Account);
        Telemetry.SignIn("google", true);
        busy = false;
        done(null);
        await Sync(!linked);
    }

    private static string Ready()
    {
        if (instance == null || !SignedIn) return "Cloud save isn't available right now. Check your connection.";
        if (instance.busy) return "Still syncing. Try again in a moment.";
        if (GoogleSignIn.Waiting) return "Finish or cancel Google sign-in first.";
        return null;
    }

    #endregion
}
