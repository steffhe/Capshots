using System.IO;
using UnityEngine;

// Saves and loads the player's profile (name, level, XP, sensitivity).
// Desktop builds use a JSON file. Browser (WebGL) builds keep files only in memory until the
// page syncs them, so there the same JSON goes into PlayerPrefs, which the browser stores reliably.
// This local copy is the cache CloudProfile syncs with Cloud Save: every save marks it for upload.
public class Data : MonoBehaviour
{
    private static string ProfilePath => Path.Combine(Application.persistentDataPath, "profile.json");
    private const string ProfilePrefsKey = "profile.json";
    // The picks (ProfileMerge.Picks) as last saved: a save that changes them stamps picksUtc
    private static string savedPicks;
#if UNITY_EDITOR
    internal static bool SuppressTestProfileWrites { get; set; }
#endif

    // Whether the profile has been loaded this run (Launcher), so CloudProfile can start syncing it
    public static bool ProfileLoaded { get; private set; }

    public static void SaveProfile(ProfileData profile)
    {
#if DEVELOPMENT_BUILD && UNITY_STANDALONE && !UNITY_EDITOR
        if (SessionProbe.Enabled) return;
#endif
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
            File.WriteAllText(ProfilePath, json);
#endif
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Could not save profile: " + e.Message);
        }
    }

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
            string json = File.Exists(ProfilePath) ? File.ReadAllText(ProfilePath) : "";
#endif
            if (!string.IsNullOrEmpty(json))
            {
                ProfileData loaded = JsonUtility.FromJson<ProfileData>(json);
                if (loaded != null) return Loaded(loaded);
            }
        }
        catch (System.Exception e)
        {
            Debug.LogWarning("Could not load profile: " + e.Message);
        }

        return Loaded(new ProfileData());
    }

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
