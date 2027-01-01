using System.IO;
using UnityEngine;

// Saves and loads the player's profile (name, level, XP, sensitivity).
// Desktop and phone builds use a JSON file, written so a crash can't lose it (SafeFile). Browser (WebGL)
// builds keep files only in memory until the page syncs them, so there the same JSON goes into PlayerPrefs,
// which the browser stores reliably.
// This local copy is the cache CloudProfile syncs with Cloud Save: every save marks it for upload.
// Also counts the matches finished with each other player, by name, on this device only (PlayerPrefs).
public class Data : MonoBehaviour
{
    private static string ProfilePath => Path.Combine(Application.persistentDataPath, "profile.json");
    private const string ProfilePrefsKey = "profile.json";
    // The picks (ProfileMerge.Picks) as last saved: a save that changes them stamps picksUtc
    private static string savedPicks;
#if UNITY_EDITOR
    internal static bool SuppressTestProfileWrites { get; set; }
#endif

    // Whether the profile has been loaded this run (Launcher): until then CloudProfile doesn't sync it and nothing
    // is saved
    public static bool ProfileLoaded { get; private set; }

    public static void SaveProfile(ProfileData profile)
    {
#if DEVELOPMENT_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
        if (SessionProbe.Enabled) return;
#endif
        // PlayMode tests start a match without the menu, so the profile is still the empty default, which would
        // replace the developer's own
        if (!ProfileLoaded) return;
        string picks = ProfileMerge.Picks(profile);
        if (savedPicks != null && picks != savedPicks) profile.picksUtc = System.DateTime.UtcNow.Ticks;
#if UNITY_EDITOR
        if (SuppressTestProfileWrites) return;
#endif
        savedPicks = picks;
        CloudProfile.MarkDirty();
        try
        {
            string json = JsonUtility.ToJson(profile);
#if UNITY_WEBGL && !UNITY_EDITOR
            PlayerPrefs.SetString(ProfilePrefsKey, json);
            PlayerPrefs.Save();
#else
            SafeFile.Queue(ProfilePath, json);
#endif
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Could not save profile: " + e.Message);
        }
    }

#if !UNITY_WEBGL || UNITY_EDITOR
    // A save still being written is finished before the game closes, or goes into the background on a phone
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void FinishSavesOnExit()
    {
        Application.quitting -= SafeFile.Finish;
        Application.quitting += SafeFile.Finish;
        Application.focusChanged -= FinishSavesUnfocused;
        Application.focusChanged += FinishSavesUnfocused;
    }

    private static void FinishSavesUnfocused(bool focused)
    {
        if (!focused) SafeFile.Finish();
    }
#endif

    public static ProfileData LoadProfile()
    {
#if DEVELOPMENT_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
        if (SessionProbe.Enabled) return new ProfileData { username = SessionProbe.Name };
#endif
        try
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            string json = PlayerPrefs.GetString(ProfilePrefsKey, "");
#else
            SafeFile.Finish();
            // The backup is from when the game started: on a return to the menu the profile in memory is newer
            string json = SafeFile.Read(ProfilePath, text => Parse(text) != null, !ProfileLoaded);
#endif
            ProfileData loaded = Parse(json);
            if (loaded != null) return Loaded(loaded);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Could not load profile: " + e.Message);
        }

        return Loaded(ProfileLoaded ? Launcher.myProfile : new ProfileData());
    }

    private static ProfileData Parse(string json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonUtility.FromJson<ProfileData>(json); }
        catch (System.ArgumentException) { return null; }
    }

    private const string TogetherPrefix = "together.";

    // A match finished with this player (Manager); counted on this device only, never synced
    public static void RecordPlayedWith(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        string key = TogetherPrefix + name.Trim().ToUpperInvariant();
        PlayerPrefs.SetInt(key, PlayerPrefs.GetInt(key, 0) + 1);
    }

    public static int PlayedWith(string name) =>
        string.IsNullOrWhiteSpace(name) ? 0 : PlayerPrefs.GetInt(TogetherPrefix + name.Trim().ToUpperInvariant(), 0);

    // A merged profile (CloudProfile): saved as it is, its picks keeping the time they were made
    public static void SaveMerged(ProfileData profile)
    {
        savedPicks = ProfileMerge.Picks(profile);
        SaveProfile(profile);
    }

    private static ProfileData Loaded(ProfileData profile)
    {
        savedPicks = ProfileMerge.Picks(profile);
        ProfileLoaded = true;
        return profile;
    }
}

// A small text file that survives the game stopping halfway through a save. Each save is written beside the
// file (.tmp) and then takes its place, so there is always a whole save in one of the two. A power cut can still spoil it, so a copy
// from the start of the run is kept in .bak. Kills save too, and a save can take longer than a frame, so they're
// written on a background thread, only the newest when several wait. Not for browsers, which have no threads.
internal static class SafeFile
{
    private static readonly object gate = new object();
    private static string nextPath, nextText;
    private static System.Threading.Tasks.Task writing;

    public static void Queue(string path, string text)
    {
        lock (gate)
        {
            nextPath = path;
            nextText = text;
            if (writing == null) writing = System.Threading.Tasks.Task.Run((System.Action)WriteQueued);
        }
    }

    // Waits for a queued save (not forever, if the disk hangs)
    public static void Finish()
    {
        System.Threading.Tasks.Task task;
        lock (gate) task = writing;
        if (task != null) task.Wait(3000);
    }

    private static void WriteQueued()
    {
        while (true)
        {
            string path, text;
            lock (gate)
            {
                path = nextPath;
                text = nextText;
                nextText = null;
                if (text == null)
                {
                    writing = null;
                    return;
                }
            }
            try { Write(path, text); }
            catch (System.Exception e) { Debug.LogWarning("Could not save " + Path.GetFileName(path) + ": " + e.Message); }
        }
    }

    internal static void Write(string path, string text)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, text);
        // File.Replace has the same moment without a file on Windows, and leaves files behind if stopped there
        File.Delete(path);
        File.Move(temp, path);
    }

    // The file's text, or null without one. With firstRead, a good file is backed up, and a bad one is kept as
    // .unreadable and the backup used instead. No file at all is a new player (or a deliberate reset).
    public static string Read(string path, System.Func<string, bool> valid, bool firstRead)
    {
        // Stopped between the two steps of a save: the new one is whole, but hasn't taken its place
        string source = File.Exists(path) ? path : path + ".tmp";
        if (!File.Exists(source)) return null;
        string text = TryRead(source);
        if (text != null && valid(text))
        {
            if (firstRead) TryCopy(source, path + ".bak");
            return text;
        }
        if (!firstRead) return null;
        Debug.LogWarning("Could not read " + Path.GetFileName(path) + ", using its backup");
        TryCopy(source, path + ".unreadable");
        text = TryRead(path + ".bak");
        return text != null && valid(text) ? text : null;
    }

    private static string TryRead(string path)
    {
        try { return File.Exists(path) ? File.ReadAllText(path) : null; }
        catch (System.Exception) { return null; }
    }

    private static void TryCopy(string from, string to)
    {
        try { File.Copy(from, to, true); }
        catch (System.Exception e) { Debug.LogWarning("Could not copy a save: " + e.Message); }
    }
}
