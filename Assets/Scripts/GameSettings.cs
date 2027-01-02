using UnityEngine;

// Player settings. Mouse sensitivity is saved in the profile (profile.json), where it always was;
// everything else is stored in PlayerPrefs (look, audio, graphics, colours, the FPS counter, the
// crosshair, the HUD's size, opacity, animations, kill feed and minimap, sprint mode, camera effects and reduced motion).
// On phones it also sets the frame rate target (30 to 120 FPS; 60 by default). CloudProfile carries
// the portable ones (CloudSettingsRules.Keys) to the player's other devices.
public static class GameSettings
{
    #region Cached saved values

    // Settings are read every frame (field of view, invert Y, sensitivities, camera effects, colour
    // blind colours for every player), so each saved value is read from PlayerPrefs once and kept here;
    // setting one writes both. Quality falls back to the live platform level until saved.
    private static readonly System.Collections.Generic.Dictionary<string, float> savedFloats = new System.Collections.Generic.Dictionary<string, float>();
    private static readonly System.Collections.Generic.Dictionary<string, int> savedInts = new System.Collections.Generic.Dictionary<string, int>();

    private static float GetFloat(string key, float fallback)
    {
        if (!savedFloats.TryGetValue(key, out float value))
        {
            value = PlayerPrefs.GetFloat(key, fallback);
            savedFloats[key] = value;
        }
        return value;
    }

    private static void SetFloat(string key, float value)
    {
        PlayerPrefs.SetFloat(key, value);
        savedFloats[key] = value;
    }

    private static int GetInt(string key, int fallback)
    {
        if (!savedInts.TryGetValue(key, out int value))
        {
            value = PlayerPrefs.GetInt(key, fallback);
            savedInts[key] = value;
        }
        return value;
    }

    private static void SetInt(string key, int value)
    {
        PlayerPrefs.SetInt(key, value);
        savedInts[key] = value;
    }

    // Settings from another device were written to PlayerPrefs (CloudProfile): forget the cached
    // values and let everything showing them update
    public static void ReloadSaved()
    {
        savedFloats.Clear();
        savedInts.Clear();
        TouchLayoutRevision++;
        ApplyVolume();
        StartingGunChanged?.Invoke();
        ColoursChanged?.Invoke();
        CrosshairChanged?.Invoke();
        HudChanged?.Invoke();
        ReducedMotionChanged?.Invoke();
    }

    // The profile's cap and face may have changed (merged from another device, or a new guest profile)
    public static void ProfileChanged()
    {
        HatChanged?.Invoke();
        FaceChanged?.Invoke();
        GunFinishChanged?.Invoke();
        DroneSkinChanged?.Invoke();
        HandStyleChanged?.Invoke();
    }

    #endregion

    public const float MinSensitivity = 10f;
    public const float MaxSensitivity = 500f;

    public static float XSensitivity
    {
        get => Launcher.myProfile.xsens;
        set { Launcher.myProfile.xsens = Mathf.Clamp(value, MinSensitivity, MaxSensitivity); Data.SaveProfile(Launcher.myProfile); }
    }

    public static float YSensitivity
    {
        get => Launcher.myProfile.ysens;
        set { Launcher.myProfile.ysens = Mathf.Clamp(value, MinSensitivity, MaxSensitivity); Data.SaveProfile(Launcher.myProfile); }
    }

    // The one mouse sensitivity the settings show: sets both axes (saved separately in the profile)
    public static float Sensitivity
    {
        get => Launcher.myProfile.xsens;
        set
        {
            float v = Mathf.Clamp(value, MinSensitivity, MaxSensitivity);
            Launcher.myProfile.xsens = v;
            Launcher.myProfile.ysens = v;
            Data.SaveProfile(Launcher.myProfile);
        }
    }

    private const string FovKey = "settings.fov";
    private const string VolumeKey = "settings.volume";
    private const string MusicVolumeKey = "settings.musicVolume";
    private const string EffectsVolumeKey = "settings.effectsVolume";
    private const string InvertYKey = "settings.invertY";
    private const string ToggleSprintKey = "settings.toggleSprint";
    private const string StickSensitivityKey = "settings.stickSensitivity";
    public const float MinStickSensitivity = 0.3f;
    public const float MaxStickSensitivity = 2.5f;
    private const string ScreenShakeKey = "settings.screenShake";
    private const string VibrationKey = "settings.vibration";
    private const string QualityKey = "settings.quality";
    private const string AdsSensitivityKey = "settings.adsSensitivity";
    private const string StartingGunKey = "settings.startingGun";

    public const float DefaultFov = 70f;
    public const float MinFov = 60f;
    public const float MaxFov = 110f;

    public static float Fov
    {
        get => GetFloat(FovKey, DefaultFov);
        set { SetFloat(FovKey, Mathf.Clamp(value, MinFov, MaxFov)); PlayerPrefs.Save(); }
    }

    // A personal lens choice. The authored scope and its accuracy timing stay intact.
    private const string ScopeFovKey = "settings.scopeFov";
    public const float DefaultScopeFov = 20f, MaxScopeFov = 32f;
    public static float ScopeFov
    {
        get => Mathf.Clamp(GetFloat(ScopeFovKey, DefaultScopeFov), DefaultScopeFov, MaxScopeFov);
        set { SetFloat(ScopeFovKey, Mathf.Clamp(value, DefaultScopeFov, MaxScopeFov)); PlayerPrefs.Save(); }
    }

    // Look sensitivity is multiplied by this while aiming down sights
    public static float AdsSensitivity
    {
        get => GetFloat(AdsSensitivityKey, 1f);
        set { SetFloat(AdsSensitivityKey, Mathf.Clamp(value, 0.1f, 2f)); PlayerPrefs.Save(); }
    }

    // The gun form to spawn holding, by its gunName; empty for the game's default (Weapon.defaultStartingGun)
    public static string StartingGun
    {
        get => PlayerPrefs.GetString(StartingGunKey, "");
        set
        {
            PlayerPrefs.SetString(StartingGunKey, value ?? "");
            PlayerPrefs.Save();
            StartingGunChanged?.Invoke();
        }
    }

    // The main menu's player model switches to the new starting gun at once
    public static event System.Action StartingGunChanged;

    // The hat to wear (see Hats), saved in the profile. Reads as the cap while the hat picked is
    // still locked at the player's level (or, if exclusive, not earned yet); setting a locked hat is ignored.
    public static int Hat
    {
        get => Hats.Wearable(Launcher.myProfile.hat, Launcher.myProfile.level, Hats.Earned(Launcher.myProfile.hat, Launcher.myProfile.outbreak));
        set
        {
            if (!Hats.IsUnlocked(value, Launcher.myProfile.level, Hats.Earned(value, Launcher.myProfile.outbreak)) || value == Launcher.myProfile.hat) return;
            Launcher.myProfile.hat = value;
            Data.SaveProfile(Launcher.myProfile);
            HatChanged?.Invoke();
        }
    }

    // The main menu's player model, or your drone in a match, puts the new hat on at once
    public static event System.Action HatChanged;

    // The face shown on the drone's screen (see Faces), saved in the profile. Reads as the classic
    // face while the one picked is still locked (or, if exclusive, not earned yet); setting a locked
    // face is ignored.
    public static int Face
    {
        get => Faces.Wearable(Launcher.myProfile.face, Launcher.myProfile.level, Faces.Earned(Launcher.myProfile.face, Launcher.myProfile.outbreak));
        set
        {
            if (!Faces.IsUnlocked(value, Launcher.myProfile.level, Faces.Earned(value, Launcher.myProfile.outbreak)) || value == Launcher.myProfile.face) return;
            Launcher.myProfile.face = value;
            Data.SaveProfile(Launcher.myProfile);
            FaceChanged?.Invoke();
        }
    }

    // The main menu's player model, or your drone in a match, changes face at once
    public static event System.Action FaceChanged;

    public static event System.Action GunFinishChanged;
    public static int GunFinish
    {
        get
        {
            var profile = Launcher.myProfile;
            return profile == null ? 0 : GunFinishes.Wearable(profile.gunFinish, profile.level);
        }
        set
        {
            var profile = Launcher.myProfile;
            if (profile == null || GunFinishes.Wearable(value, profile.level) != value || profile.gunFinish == value) return;
            profile.gunFinish = value;
            Data.SaveProfile(profile);
            GunFinishChanged?.Invoke();
        }
    }

    // The drone's skin (DroneSkins): the main menu model, the lobby and your drone in a match change at once
    public static event System.Action DroneSkinChanged;
    public static int DroneSkin
    {
        get
        {
            var profile = Launcher.myProfile;
            return profile == null ? 0 : DroneSkins.Wearable(profile.droneSkin, profile.level);
        }
        set
        {
            var profile = Launcher.myProfile;
            if (profile == null || DroneSkins.Wearable(value, profile.level) != value || profile.droneSkin == value) return;
            profile.droneSkin = value;
            Data.SaveProfile(profile);
            DroneSkinChanged?.Invoke();
        }
    }

    // The floating hands' style (HandStyles)
    public static event System.Action HandStyleChanged;
    public static int HandStyle
    {
        get
        {
            var profile = Launcher.myProfile;
            return profile == null ? 0 : HandStyles.Wearable(profile.handStyle, profile.level);
        }
        set
        {
            var profile = Launcher.myProfile;
            if (profile == null || HandStyles.Wearable(value, profile.level) != value || profile.handStyle == value) return;
            profile.handStyle = value;
            Data.SaveProfile(profile);
            HandStyleChanged?.Invoke();
        }
    }

    // The favourite hand gesture (EmoteWheel), a HandVariants.Gesture number
    public static int Emote
    {
        get => Launcher.myProfile == null ? 0 : HandVariants.ValidGesture(Launcher.myProfile.emote);
        set
        {
            var profile = Launcher.myProfile;
            if (profile == null || HandVariants.ValidGesture(value) != value || profile.emote == value) return;
            profile.emote = value;
            Data.SaveProfile(profile);
        }
    }

    // Keep older saves' level checkpoints as a floor. New views record individual item IDs.
    private static int LegacyHatLevel => GetInt("hats.seenLevel", 0);
    private static int LegacyFaceLevel => GetInt("faces.seenLevel", LegacyHatLevel);

    public static int SeenFinishes
    {
        get => GetInt("weapons.seenFinishMask", GunFinishes.UnlockedMask(GetInt("weapons.finishesSeen", 0)));
        set { SetInt("weapons.seenFinishMask", value); PlayerPrefs.Save(); }
    }

    public static int NewFinishes => GunFinishes.UnlockedMask(Launcher.myProfile.level) & ~SeenFinishes;

    // Skins already unlocked when skins arrived show as new once, so players find the tab
    public static int SeenSkins
    {
        get => GetInt("drone.seenSkinMask", 0);
        set { SetInt("drone.seenSkinMask", value); PlayerPrefs.Save(); }
    }

    public static int NewSkins => DroneSkins.UnlockedMask(Launcher.myProfile.level) & ~SeenSkins;

    public static int SeenHands
    {
        get => GetInt("drone.seenHandsMask", 0);
        set { SetInt("drone.seenHandsMask", value); PlayerPrefs.Save(); }
    }

    public static int NewHands => HandStyles.UnlockedMask(Launcher.myProfile.level) & ~SeenHands;

    public static bool HasNewHats
    {
        get
        {
            if (NewFinishes != 0 || NewSkins != 0 || NewHands != 0) return true;
            for (int i = 0; i < Hats.Count; i++) if (IsNewHat(i)) return true;
            for (int i = 0; i < Faces.Count; i++) if (IsNewFace(i)) return true;
            return false;
        }
    }

    // Reuse existing h37,f19 keys so previously acknowledged exclusive items stay read.
    private const string SeenCosmeticsKey = "cosmetics.seenExclusives";
    private static System.Collections.Generic.HashSet<string> seenCosmetics;
    private static System.Collections.Generic.HashSet<string> SeenCosmetics =>
        seenCosmetics ??= new System.Collections.Generic.HashSet<string>(PlayerPrefs.GetString(SeenCosmeticsKey, "").Split(','));
    private static readonly string[] hatKeys = new string[Hats.Count], faceKeys = new string[Faces.Count];
    private static string HatKey(int hat) => hatKeys[hat] ??= "h" + hat;
    private static string FaceKey(int face) => faceKeys[face] ??= "f" + face;

    public static bool IsNewHat(int hat) =>
        (Hats.IsExclusive(hat) ? Hats.Earned(hat, Launcher.myProfile.outbreak)
            : MenuRules.IsNew(Hats.UnlockLevel(hat), LegacyHatLevel, Launcher.myProfile.level))
        && !SeenCosmetics.Contains(HatKey(hat));

    public static bool IsNewFace(int face) =>
        (Faces.IsExclusive(face) ? Faces.Earned(face, Launcher.myProfile.outbreak)
            : MenuRules.IsNew(Faces.UnlockLevel(face), LegacyFaceLevel, Launcher.myProfile.level))
        && !SeenCosmetics.Contains(FaceKey(face));

    public static void MarkCosmeticsSeen(System.Collections.Generic.HashSet<int> hats, System.Collections.Generic.HashSet<int> faces)
    {
        bool changed = false;
        foreach (int hat in hats) changed |= SeenCosmetics.Add(HatKey(hat));
        foreach (int face in faces) changed |= SeenCosmetics.Add(FaceKey(face));
        if (!changed) return;
        PlayerPrefs.SetString(SeenCosmeticsKey, "," + string.Join(",", SeenCosmetics) + ",");
        PlayerPrefs.Save();
    }

    // The master volume, over both the sound effects and the music
    public static float Volume
    {
        get => GetFloat(VolumeKey, 1f);
        set
        {
            SetFloat(VolumeKey, Mathf.Clamp01(value));
            PlayerPrefs.Save();
            ApplyVolume();
        }
    }

    // Every sound but the music, under the master volume. There's no audio mixer: the listener's
    // volume is master x effects, and the music's sources ignore it and use MusicOutput instead.
    public static float EffectsVolume
    {
        get => GetFloat(EffectsVolumeKey, 1f);
        set
        {
            SetFloat(EffectsVolumeKey, Mathf.Clamp01(value));
            PlayerPrefs.Save();
            ApplyVolume();
        }
    }

    private static void ApplyVolume() => AudioListener.volume = Mathf.Clamp01(Volume * EffectsVolume);

    // How loud the music plays, 0 to 1: the music volume under the master volume. For music sources
    // set to ignoreListenerVolume (MenuAudio, MatchMusic).
    public static float MusicOutput => MusicVolume * Volume;

    // The menu's music and the end of a match's (MatchMusic), under the master volume
    public static float MusicVolume
    {
        get => GetFloat(MusicVolumeKey, 0.7f);
        set
        {
            SetFloat(MusicVolumeKey, Mathf.Clamp01(value));
            PlayerPrefs.Save();
        }
    }

    // Unity returns an array for names. The set of levels is fixed in a player build.
    private static int qualityCount;
    public static int Quality
    {
        get
        {
            int saved = GetInt(QualityKey, -1);
            if (saved < 0) return QualitySettings.GetQualityLevel();
            if (qualityCount == 0) qualityCount = QualitySettings.names.Length;
            return Mathf.Clamp(saved, 0, Mathf.Max(0, qualityCount - 1));
        }
        set
        {
            int level = Mathf.Clamp(value, 0, QualitySettings.names.Length - 1);
            SetInt(QualityKey, level);
            PlayerPrefs.Save();
            QualitySettings.SetQualityLevel(level, true);
            MapSurface.ApplyQuality();
            ToonLook.Apply();
            ApplyVSync();
        }
    }

    // The Video page's controls, the same on every platform (they started in the browser, hence the names and
    // saved keys). Scale is a ceiling in adaptive mode and a fixed value otherwise.
    public static readonly int[] BrowserScales = { 60, 70, 75, 80, 90, 100 };
    public static readonly int[] BrowserTargets = { 0, 30, 45, 60, 90, 120 };
    // Adaptive resolution and the effect controls (BrowserGraphics) run in every build. Never in the Editor,
    // where they would rewrite the project's own pipeline assets: there the choices are only saved.
#if UNITY_EDITOR
    public static readonly bool HasAdaptiveVideo = false;
#else
    public static readonly bool HasAdaptiveVideo = true;
#endif
    // Neither a browser nor a phone build (true in the Editor too, unless it is set to a phone platform)
#if UNITY_ANDROID || UNITY_IOS
    public static readonly bool IsDesktop = false;
#else
    public static readonly bool IsDesktop = !Browser.IsBrowser;
#endif
    public static bool HasMobileVideo => HasAdaptiveVideo && !IsDesktop && (!Browser.IsBrowser || Browser.IsTouchDevice);
    private const string BrowserScaleKey = "settings.browserScale";
    private const string BrowserAdaptiveKey = "settings.browserAdaptive";
    private const string BrowserTargetKey = "settings.browserTarget";
    public static int BrowserVideoRevision { get; private set; }

    public static int BrowserScale
    {
        get
        {
            int value = GetInt(BrowserScaleKey, 100);
            return System.Array.IndexOf(BrowserScales, value) >= 0 ? value : 100;
        }
        set
        {
            if (System.Array.IndexOf(BrowserScales, value) < 0 || value == BrowserScale) return;
            SetInt(BrowserScaleKey, value);
            BrowserVideoRevision++;
            PlayerPrefs.Save();
        }
    }

    public static bool BrowserAdaptive
    {
        get => GetInt(BrowserAdaptiveKey, IsDesktop ? 0 : 1) == 1;
        set
        {
            if (value == BrowserAdaptive) return;
            SetInt(BrowserAdaptiveKey, value ? 1 : 0);
            BrowserVideoRevision++;
            PlayerPrefs.Save();
        }
    }

    public static int BrowserTarget
    {
        get
        {
            int value = GetInt(BrowserTargetKey, 0);
            return System.Array.IndexOf(BrowserTargets, value) >= 0 ? value : 0;
        }
        set
        {
            if (System.Array.IndexOf(BrowserTargets, value) < 0 || value == BrowserTarget) return;
            SetInt(BrowserTargetKey, value);
            BrowserVideoRevision++;
            PlayerPrefs.Save();
        }
    }

    public static readonly string[] BrowserParticleNames = { "REDUCED", "STANDARD", "FULL" };
    public static readonly int[] BrowserFrameLimits = { -1, 30, 45, 60, 90, 120 };
    private const string BrowserParticlesKey = "settings.browserParticles";
    private const string BrowserPostKey = "settings.browserPost";
    private const string BrowserLimitKey = "settings.browserLimit";

    public static int BrowserParticles
    {
        // Until chosen it follows the quality level, as postprocessing, shadows and MSAA do
        get => Mathf.Clamp(GetInt(BrowserParticlesKey, BrowserPerformanceRules.PresetEffects(Quality)), 0, 2);
        set
        {
            int quality = Mathf.Clamp(value, 0, 2);
            if (quality == BrowserParticles) return;
            SetInt(BrowserParticlesKey, quality);
            BrowserVideoRevision++;
            PlayerPrefs.Save();
        }
    }

    // Only secondary, local visual effects use this. Never use it for simulation, hit detection,
    // objective cues, projectile paths, audio or the capshot stars.
    // Follows BrowserGraphics.EffectiveParticles, which adaptive may lower below the setting.
    public static float CosmeticDensity => !HasAdaptiveVideo || BrowserGraphics.EffectiveParticles == 2 ? 1f : BrowserGraphics.EffectiveParticles == 1 ? 0.75f : 0.5f;

    // Low quality: the heavy extras are left out altogether so the picture can keep its full resolution. No dark ink
    // outlines (ToonLook), no reflections on drones and props (ToonSurface), no short effect lights, plain guns from
    // a few metres away, and map detail switched off sooner (DetailRange).
    public static bool LowDetail => QualitySettings.GetQualityLevel() <= 0;

    // How far away cosmetic map detail is drawn, in metres before a scope's zoom
    public static float DetailRange(float desktop, float phone)
        => Application.isMobilePlatform ? (LowDetail ? phone * 0.75f : phone) : LowDetail ? phone : desktop;

    public static int CosmeticCount(int original, int minimum = 1)
    {
        return BrowserPerformanceRules.ParticleCount(original, minimum, CosmeticDensity);
    }

    // ULTRA on desktop only
    public static readonly string[] BrowserShadowNames = IsDesktop ? new[] { "LOW", "MEDIUM", "HIGH", "ULTRA" } : new[] { "LOW", "MEDIUM", "HIGH" };
    public static readonly string[] BrowserPostNames = { "OFF", "REDUCED", "FULL" };
    public static readonly string[] BrowserCanvasNames = { "DEFAULT", "1080P BUDGET", "1440P BUDGET" };
    public static int BrowserShadows
    {
        // -1 is off, saved as -2: a saved -1 means never chosen, which follows the quality level
        get
        {
            int saved = GetInt("settings.browserShadows", -1);
            return Mathf.Clamp(saved == -1 ? BrowserPerformanceRules.PresetShadows(Quality) : saved, -1, BrowserShadowNames.Length - 1);
        }
        set => SetBrowserChoice("settings.browserShadows", value < 0 ? -2 : Mathf.Min(value, BrowserShadowNames.Length - 1));
    }

    public static string ShadowName(int quality) => quality < 0 ? "OFF" : BrowserShadowNames[quality];

    public static int BrowserPostMode
    {
        get => Mathf.Clamp(GetInt("settings.browserPostMode", GetInt(BrowserPostKey, 1) == 1 ? BrowserPerformanceRules.PresetEffects(Quality) : 0), 0, 2);
        set => SetBrowserChoice("settings.browserPostMode", Mathf.Clamp(value, 0, 2));
    }

    // The cameras' own edge smoothing: SMAA on desktop, the cheaper FXAA elsewhere (BrowserGraphics)
    public static bool BrowserFxaa
    {
        get => GetInt("settings.browserFxaa", 1) == 1;
        set => SetBrowserChoice("settings.browserFxaa", value ? 1 : 0);
    }

    // 1 means no multisampling (URP's Off value). Until chosen it follows the quality level (BrowserPerformanceRules.PresetMsaa).
    public static readonly int[] BrowserMsaaSamples = { 1, 2, 4 };
    public static int BrowserMsaa
    {
        get => BrowserPerformanceRules.NormalizeMsaa(GetInt("settings.browserMsaa", BrowserPerformanceRules.PresetMsaa(Quality, IsDesktop)));
        set => SetBrowserChoice("settings.browserMsaa", BrowserPerformanceRules.NormalizeMsaa(value));
    }

    public static string MsaaName(int samples) => samples > 1 ? samples + "×" : "OFF";

    public static int BrowserCanvasMode
    {
        get => Mathf.Clamp(Browser.CanvasPreference, 0, 2);
        set => Browser.SetCanvasPreference(Mathf.Clamp(value, 0, 2));
    }

    private static void SetBrowserChoice(string key, int value)
    {
        if (GetInt(key, -1) == value) return;
        SetInt(key, value);
        BrowserVideoRevision++;
        PlayerPrefs.Save();
    }

    public static bool BrowserPostProcessing
    {
        get => BrowserPostMode != 0;
        set => BrowserPostMode = value ? 2 : 0;
    }

    public static int BrowserFrameLimit
    {
        get
        {
            int value = GetInt(BrowserLimitKey, -1);
            return System.Array.IndexOf(BrowserFrameLimits, value) >= 0 ? value : -1;
        }
        set
        {
            if (System.Array.IndexOf(BrowserFrameLimits, value) < 0 || value == BrowserFrameLimit) return;
            SetInt(BrowserLimitKey, value);
            BrowserVideoRevision++;
            PlayerPrefs.Save();
        }
    }

    // One set of presets for every platform, named after the quality levels. They leave the frame rate limit,
    // which is the player's own power or refresh cap, and the cel shading alone.
    public static void ApplyPreset(int preset)
    {
        if (preset < 0 || preset >= QualitySettings.names.Length) return;
        BrowserPerformanceRules.Preset(preset, IsDesktop, out int shadows, out int particles, out int post, out int msaa);
        Quality = preset;
        BrowserScale = BrowserPerformanceRules.PresetScale;
        BrowserAdaptive = !IsDesktop;
        BrowserParticles = particles;
        BrowserShadows = shadows;
        BrowserPostMode = post;
        BrowserFxaa = true;
        BrowserMsaa = msaa;
        BrowserTarget = 0;
    }

    // -1 when the settings are a mix of the player's own
    public static int MatchingPreset => BrowserPerformanceRules.MatchingPreset(Quality, BrowserScale, BrowserAdaptive,
        BrowserParticles, BrowserShadows, BrowserPostMode, BrowserFxaa, BrowserTarget, BrowserMsaa, IsDesktop);

    // Colours that people with red-green colour blindness can tell apart: blue against orange teams,
    // and player colours from the Okabe-Ito palette (Manager.TeamColors, PlayerCap.ColorFor)
    private const string ColourblindKey = "settings.colourblind";
    public static bool Colourblind
    {
        get => GetInt(ColourblindKey, 0) == 1;
        set
        {
            if (value == Colourblind) return;
            SetInt(ColourblindKey, value ? 1 : 0);
            PlayerPrefs.Save();
            ColoursChanged?.Invoke();
        }
    }

    // A match recolours everyone at once (Manager)
    public static event System.Action ColoursChanged;

    // The one FRAME RATE LIMIT setting: phones always have a target (they cap at 30 FPS unless told otherwise
    // and ignore vSyncCount); -1 (AUTO) leaves the pace to the browser, or to vsync or MaxUnsyncedFrameRate on desktop.
    public static int[] FrameLimits => HasFrameRate ? FrameRates : Browser.IsBrowser ? BrowserFrameLimits : DesktopFrameLimits;
    public static int FrameLimit
    {
        get => HasFrameRate ? FrameRate : Browser.IsBrowser ? BrowserFrameLimit : DesktopFrameLimit;
        set
        {
            if (HasFrameRate) FrameRate = value;
            else if (Browser.IsBrowser) BrowserFrameLimit = value;
            else DesktopFrameLimit = value;
        }
    }

    private static readonly int[] DesktopFrameLimits = { -1, 30, 60, 90, 120, 144, 165 };
    private const string DesktopLimitKey = "settings.desktopLimit";
    // Unity ignores a target while vsync is on, so choosing a limit turns vsync off, and vsync clears the limit
    private static int DesktopFrameLimit
    {
        get
        {
            int value = GetInt(DesktopLimitKey, -1);
            return System.Array.IndexOf(DesktopFrameLimits, value) >= 0 ? value : -1;
        }
        set
        {
            if (System.Array.IndexOf(DesktopFrameLimits, value) < 0) return;
            SetInt(DesktopLimitKey, value);
            if (value > 0) SetInt(VSyncKey, 0);
            BrowserVideoRevision++;
            PlayerPrefs.Save();
            ApplyVSync();
        }
    }

    // Phones only
#if UNITY_ANDROID || UNITY_IOS
    public static readonly bool HasFrameRate = true;
#else
    public static readonly bool HasFrameRate = false;
#endif
    public static readonly int[] FrameRates = { 30, 45, 60, 90, 120 };
    private const int DefaultFrameRate = 60;
    private const string FrameRateKey = "settings.frameRate";
    public static int FrameRate
    {
        get
        {
            int rate = GetInt(FrameRateKey, DefaultFrameRate);
            return System.Array.IndexOf(FrameRates, rate) >= 0 ? rate : DefaultFrameRate;
        }
        set
        {
            int rate = System.Array.IndexOf(FrameRates, value) >= 0 ? value : DefaultFrameRate;
            if (rate != FrameRate) BrowserVideoRevision++;
            SetInt(FrameRateKey, rate);
            PlayerPrefs.Save();
            ApplyFrameRate();
        }
    }

    private static void ApplyFrameRate()
    {
        if (HasFrameRate) Application.targetFrameRate = FrameRate;
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    public static bool MobileSustained
    {
        get => GetInt("settings.mobileSustained", 0) == 1;
        set
        {
            SetInt("settings.mobileSustained", value ? 1 : 0);
            PlayerPrefs.Save();
            UnityEngine.Android.AndroidDevice.SetSustainedPerformanceMode(value);
        }
    }
#endif

    // Desktop builds: vsync on (no tearing) or off (frames reach the screen sooner, so less input
    // latency; capped at MaxUnsyncedFrameRate). With vsync on at most one frame is queued for the GPU, as
    // queued frames are the biggest single source of mouse lag there. With it off two are: with one, the
    // processor waits for the GPU to finish before it starts the next frame, so their times add up and the
    // frame rate roughly halves. The browser and phones pace frames themselves.
#if UNITY_STANDALONE
    public static readonly bool HasVSync = true;
#else
    public static readonly bool HasVSync = false;
#endif
    private const string VSyncKey = "settings.vsync";
    private const int MaxUnsyncedFrameRate = 240;
    public static bool VSync
    {
        get => GetInt(VSyncKey, 1) == 1;
        set
        {
            SetInt(VSyncKey, value ? 1 : 0);
            if (value) SetInt(DesktopLimitKey, -1);
            BrowserVideoRevision++;
            PlayerPrefs.Save();
            ApplyVSync();
        }
    }

    // After any quality level change, which brings its own vsync
    private static void ApplyVSync()
    {
        if (!HasVSync) return;
        QualitySettings.maxQueuedFrames = VSync ? 1 : 2;
        QualitySettings.vSyncCount = VSync ? 1 : 0;
        Application.targetFrameRate = VSync ? -1 : DesktopFrameLimit > 0 ? DesktopFrameLimit : MaxUnsyncedFrameRate;
    }

    // A frame rate readout at the bottom of the screen (FpsCounter)
    private const string ShowFpsKey = "settings.showFps";
    public static bool ShowFps
    {
        get => GetInt(ShowFpsKey, 0) == 1;
        set
        {
            if (value == ShowFps) return;
            SetInt(ShowFpsKey, value ? 1 : 0);
            PlayerPrefs.Save();
            ShowFpsChanged?.Invoke();
        }
    }

    public static event System.Action ShowFpsChanged;

    // The cel shading (ToonLook): 1, the game's look, has hard bands and ink; 0.5 soft bands; 0 is the plain look
    private const string ToonKey = "settings.toonStrength";
    public static float ToonStrength
    {
        get => Mathf.Clamp01(GetFloat(ToonKey, 1f));
        set
        {
            SetFloat(ToonKey, Mathf.Clamp01(value));
            PlayerPrefs.Save();
            ToonLook.Apply();
        }
    }

    // Pushing the stick or mouse up looks down, and the other way round
    // Gamepad look speed, as a multiple of Look.StickYawSpeed/StickPitchSpeed at a full push. Separate
    // from the mouse sensitivity, which means mouse distance per turn.
    public static float StickSensitivity
    {
        get => Mathf.Clamp(GetFloat(StickSensitivityKey, 1f), MinStickSensitivity, MaxStickSensitivity);
        set { SetFloat(StickSensitivityKey, Mathf.Clamp(value, MinStickSensitivity, MaxStickSensitivity)); PlayerPrefs.Save(); }
    }

    // Sprint by pressing once instead of holding (GameInput.SprintWanted); off by default
    public static bool ToggleSprint
    {
        get => GetInt(ToggleSprintKey, 0) == 1;
        set { SetInt(ToggleSprintKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    public static bool InvertY
    {
        get => GetInt(InvertYKey, 0) == 1;
        set { SetInt(InvertYKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    // Camera effects, shown as CAMERA EFFECTS in the settings: the view's shake when firing, on a kill
    // and from a nearby grenade (Look), and the field of view widening with speed (Player.UpdateCamera).
    // Off for players who get motion sick or want a still view; recoil still moves the aim, since
    // that's part of how the guns handle. (Saved under its old name, screen shake.)
    public static bool ScreenShake
    {
        get => GetInt(ScreenShakeKey, 1) == 1;
        set { SetInt(ScreenShakeKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    // Controller vibration (Rumble)
    public static bool ControllerVibration
    {
        get => GetInt(VibrationKey, 1) == 1;
        set { SetInt(VibrationKey, value ? 1 : 0); PlayerPrefs.Save(); if (!value) Rumble.Stop(); }
    }

    #region Crosshair

    // The crosshair's colour (an index into CrosshairColours), whether it has the centre dot and the
    // spread ticks, and its size. Read by HudFeedback, which redraws it when CrosshairChanged fires.
    private const string CrosshairColourKey = "settings.crosshairColour";
    private const string CrosshairDotKey = "settings.crosshairDot";
    private const string CrosshairTicksKey = "settings.crosshairTicks";
    private const string CrosshairSizeKey = "settings.crosshairSize";
    public const float MinCrosshairSize = 0.75f, MaxCrosshairSize = 1.5f;

    // Picked to stand out against the maps: white first (the default), then the usual alternatives
    public static readonly string[] CrosshairColourNames = { "WHITE", "GREEN", "YELLOW", "CYAN", "MAGENTA" };
    public static readonly Color[] CrosshairColours =
    {
        new Color(1f, 1f, 1f), new Color(0.35f, 1f, 0.35f), new Color(1f, 0.95f, 0.3f), new Color(0.3f, 0.95f, 1f), new Color(1f, 0.4f, 1f),
    };

    public static int CrosshairColourIndex
    {
        get => Mathf.Clamp(GetInt(CrosshairColourKey, 0), 0, CrosshairColours.Length - 1);
        set { SetInt(CrosshairColourKey, Mathf.Clamp(value, 0, CrosshairColours.Length - 1)); PlayerPrefs.Save(); CrosshairChanged?.Invoke(); }
    }

    public static Color CrosshairColour => CrosshairColours[CrosshairColourIndex];

    public static bool CrosshairDot
    {
        get => GetInt(CrosshairDotKey, 1) == 1;
        set { SetInt(CrosshairDotKey, value ? 1 : 0); PlayerPrefs.Save(); CrosshairChanged?.Invoke(); }
    }

    public static bool CrosshairTicks
    {
        get => GetInt(CrosshairTicksKey, 1) == 1;
        set { SetInt(CrosshairTicksKey, value ? 1 : 0); PlayerPrefs.Save(); CrosshairChanged?.Invoke(); }
    }

    public static float CrosshairSize
    {
        get => Mathf.Clamp(GetFloat(CrosshairSizeKey, 1f), MinCrosshairSize, MaxCrosshairSize);
        set { SetFloat(CrosshairSizeKey, Mathf.Clamp(value, MinCrosshairSize, MaxCrosshairSize)); PlayerPrefs.Save(); CrosshairChanged?.Invoke(); }
    }

    // The spread ticks follow the gun's spread (on, the default) or stay put at the gap
    private const string CrosshairDynamicKey = "settings.crosshairDynamic";
    public static bool CrosshairDynamic
    {
        get => GetInt(CrosshairDynamicKey, 1) == 1;
        set { SetInt(CrosshairDynamicKey, value ? 1 : 0); PlayerPrefs.Save(); CrosshairChanged?.Invoke(); }
    }

    // Extra space between the dot and the spread ticks, in canvas units
    private const string CrosshairGapKey = "settings.crosshairGap";
    public const float MaxCrosshairGap = 12f;
    public static float CrosshairGap
    {
        get => Mathf.Clamp(GetFloat(CrosshairGapKey, 0f), 0f, MaxCrosshairGap);
        set { SetFloat(CrosshairGapKey, Mathf.Clamp(Mathf.Round(value), 0f, MaxCrosshairGap)); PlayerPrefs.Save(); CrosshairChanged?.Invoke(); }
    }

    // The spread ticks' thickness, in canvas units
    private const string CrosshairThicknessKey = "settings.crosshairThickness";
    public const int MinCrosshairThickness = 1, MaxCrosshairThickness = 4;
    public static int CrosshairThickness
    {
        get => Mathf.Clamp(GetInt(CrosshairThicknessKey, 2), MinCrosshairThickness, MaxCrosshairThickness);
        set { SetInt(CrosshairThicknessKey, Mathf.Clamp(value, MinCrosshairThickness, MaxCrosshairThickness)); PlayerPrefs.Save(); CrosshairChanged?.Invoke(); }
    }

    // The dark outline round the dot and ticks, for bright scenery
    private const string CrosshairOutlineKey = "settings.crosshairOutline";
    public static bool CrosshairOutline
    {
        get => GetInt(CrosshairOutlineKey, 1) == 1;
        set { SetInt(CrosshairOutlineKey, value ? 1 : 0); PlayerPrefs.Save(); CrosshairChanged?.Invoke(); }
    }

    public static event System.Action CrosshairChanged;

    #endregion

    #region HUD

    // The combat HUD's size (the health and weapon panels and the form strip, each round its own
    // corner), its panels' opacity, its decorative motion and the kill feed. Read by HudFeedback and
    // FeedbackUI, which apply them when HudChanged fires.
    private const string HudScaleKey = "settings.hudScale";
    private const string HudOpacityKey = "settings.hudOpacity";
    private const string HudAnimationsKey = "settings.hudAnimations";
    private const string ShowKillFeedKey = "settings.showKillFeed";
    public const float MinHudScale = 0.75f, MaxHudScale = 1.25f;
    public const float MinHudOpacity = 0.4f, MaxHudOpacity = 1f;

    public static readonly string[] TouchAssistNames = { "OFF", "LIGHT", "STANDARD", "STRONG" };
    public static int TouchAssist
    {
        get => Mathf.Clamp(GetInt("touch.assist", 2), 0, 3);
        set { SetInt("touch.assist", Mathf.Clamp(value, 0, 3)); PlayerPrefs.Save(); }
    }
    public static bool TouchRun
    {
        get => GetInt("touch.Run", 1) == 1;
        set { SetInt("touch.Run", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchLock
    {
        get => GetInt("touch.Lock", 0) == 1;
        set { SetInt("touch.Lock", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchHop
    {
        get => GetInt("touch.Hop", 0) == 1;
        set { SetInt("touch.Hop", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchSwipe
    {
        get => GetInt("touch.Swipe", 1) == 1;
        set { SetInt("touch.Swipe", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchAdaptive
    {
        get => GetInt("touch.Adaptive", 1) == 1;
        set { SetInt("touch.Adaptive", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchRecoil
    {
        get => GetInt("touch.Recoil", 1) == 1;
        set { SetInt("touch.Recoil", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static float TouchScope
    {
        get => Mathf.Clamp(GetFloat("touch.Scope", .8f), .3f, 1.5f);
        set { SetFloat("touch.Scope", Mathf.Clamp(value, .3f, 1.5f)); PlayerPrefs.Save(); }
    }

    public static bool TouchHoldAim
    {
        get => GetInt("touch.HoldAim", 0) == 1;
        set { SetInt("touch.HoldAim", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchAutoAim
    {
        get => GetInt("touch.AutoAim", 0) == 1;
        set { SetInt("touch.AutoAim", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchAutoFire
    {
        get => GetInt("touch.AutoFire", 0) == 1;
        set { SetInt("touch.AutoFire", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchAutoReload
    {
        get => GetInt("touch.AutoReload", 1) == 1;
        set { SetInt("touch.AutoReload", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchLeftFire
    {
        get => GetInt("touch.LeftFire", 0) == 1;
        set { SetInt("touch.LeftFire", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchGyro
    {
        get => GetInt("touch.Gyro", 0) == 1;
        set { SetInt("touch.Gyro", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static bool TouchContext
    {
        get => GetInt("touch.Context", 1) == 1;
        set { SetInt("touch.Context", value ? 1 : 0); PlayerPrefs.Save(); }
    }
    public static float TouchHip
    {
        get => Mathf.Clamp(GetFloat("touch.Hip", 1f), 0.4f, 2f);
        set { SetFloat("touch.Hip", Mathf.Clamp(value, 0.4f, 2f)); PlayerPrefs.Save(); }
    }
    public static float TouchAds
    {
        get => Mathf.Clamp(GetFloat("touch.Ads", 0.8f), 0.3f, 1.6f);
        set { SetFloat("touch.Ads", Mathf.Clamp(value, 0.3f, 1.6f)); PlayerPrefs.Save(); }
    }
    public static float TouchSprint
    {
        get => Mathf.Clamp(GetFloat("touch.Sprint", 1.15f), 0.75f, 1.6f);
        set { SetFloat("touch.Sprint", Mathf.Clamp(value, 0.75f, 1.6f)); PlayerPrefs.Save(); }
    }
    public const float DefaultTouchHaptics = .6f;
    public static float TouchHaptics
    {
        get => Mathf.Clamp01(GetFloat("touch.Haptics", DefaultTouchHaptics));
        set
        {
            SetFloat("touch.Haptics", Mathf.Clamp01(value));
            if (value <= 0f) MobileHaptics.Stop();
            PlayerPrefs.Save();
        }
    }

    public static float TouchGyroScale
    {
        get => Mathf.Clamp(GetFloat("touch.GyroScale", 0.6f), 0.1f, 2f);
        set { SetFloat("touch.GyroScale", Mathf.Clamp(value, 0.1f, 2f)); PlayerPrefs.Save(); }
    }

    public const float MinTouchSize = 0.8f, MaxTouchSize = 1.1f;
    public static float TouchSize
    {
        get => Mathf.Clamp(GetFloat("settings.touchSize", 1f), MinTouchSize, MaxTouchSize);
        set { SetFloat("settings.touchSize", Mathf.Clamp(value, MinTouchSize, MaxTouchSize)); PlayerPrefs.Save(); }
    }
    // Stable control IDs (never the changing contextual caption). Bounded offsets in touch units.
    public static readonly string[] TouchLayoutControls = { "STICK", "FIRE", "AIM", "JUMP", "CROUCH", "RELOAD", "SWAP", "NADE", "GRAB", "PING", "EMOTE", "LEFT FIRE" };
    internal static int TouchLayoutRevision { get; private set; }
    public static Vector2 TouchOffset(string control) => new Vector2(
        Mathf.Clamp(GetFloat("settings.touch." + control + ".x", 0f), -100f, 100f),
        Mathf.Clamp(GetFloat("settings.touch." + control + ".y", 0f), -100f, 100f));
    public static void SetTouchOffset(string control, Vector2 offset)
    {
        StoreTouchOffset(control, offset);
        PlayerPrefs.Save();
    }

    private static void StoreTouchOffset(string control, Vector2 offset)
    {
        SetFloat("settings.touch." + control + ".x", Mathf.Clamp(offset.x, -100f, 100f));
        SetFloat("settings.touch." + control + ".y", Mathf.Clamp(offset.y, -100f, 100f));
        TouchLayoutRevision++;
    }
    public static float TouchOpacity
    {
        get => Mathf.Clamp(GetFloat("settings.touchOpacity", 1f), 0.4f, 1f);
        set { SetFloat("settings.touchOpacity", Mathf.Clamp(value, 0.4f, 1f)); PlayerPrefs.Save(); }
    }

    public static float PhoneHud
    {
        get => Mathf.Clamp(GetFloat("touch.phoneHud", 1f), .8f, 1.2f);
        set { SetFloat("touch.phoneHud", Mathf.Clamp(value, .8f, 1.2f)); PlayerPrefs.Save(); HudChanged?.Invoke(); }
    }

    public static float TabletHud
    {
        get => Mathf.Clamp(GetFloat("touch.tabletHud", 1f), .8f, 1.2f);
        set { SetFloat("touch.tabletHud", Mathf.Clamp(value, .8f, 1.2f)); PlayerPrefs.Save(); HudChanged?.Invoke(); }
    }

    public static float HudScale
    {
        get => Mathf.Clamp(GetFloat(HudScaleKey, 1f), MinHudScale, MaxHudScale);
        set { SetFloat(HudScaleKey, Mathf.Clamp(value, MinHudScale, MaxHudScale)); PlayerPrefs.Save(); HudChanged?.Invoke(); }
    }

    public static float HudOpacity
    {
        get => Mathf.Clamp(GetFloat(HudOpacityKey, UITheme.HudPanelOpacity), MinHudOpacity, MaxHudOpacity);
        set { SetFloat(HudOpacityKey, Mathf.Clamp(value, MinHudOpacity, MaxHudOpacity)); PlayerPrefs.Save(); HudChanged?.Invoke(); }
    }

    public static bool HudAnimations
    {
        get => GetInt(HudAnimationsKey, 1) == 1;
        set { SetInt(HudAnimationsKey, value ? 1 : 0); PlayerPrefs.Save(); HudChanged?.Invoke(); }
    }

    public static bool ShowKillFeed
    {
        get => GetInt(ShowKillFeedKey, 1) == 1;
        set { SetInt(ShowKillFeedKey, value ? 1 : 0); PlayerPrefs.Save(); HudChanged?.Invoke(); }
    }

    // A small radar in the top-left corner: you, teammates, dropped caps and opponents who just fired. On by default.
    private const string ShowMinimapKey = "settings.showMinimap";

    public static bool ShowMinimap
    {
        get => GetInt(ShowMinimapKey, 1) == 1;
        set { SetInt(ShowMinimapKey, value ? 1 : 0); PlayerPrefs.Save(); HudChanged?.Invoke(); }
    }

    public static event System.Action HudChanged;

    #endregion

    public static string QualityName => QualitySettings.names.Length > 0 ? QualitySettings.names[Quality].ToUpper() : "-";

    #region Reduced motion

    // Shorter, scale-free menu transitions and a still menu camera (MenuReveal, MenuScenery, the
    // menus' little animations). Presentation only; off by default.
    private const string ReducedMotionKey = "settings.reducedMotion";
    public static bool ReducedMotion
    {
        get => GetInt(ReducedMotionKey, 0) == 1;
        set
        {
            if (value == ReducedMotion) return;
            SetInt(ReducedMotionKey, value ? 1 : 0);
            PlayerPrefs.Save();
            ReducedMotionChanged?.Invoke();
        }
    }

    public static event System.Action ReducedMotionChanged;

    #endregion

    #region Resetting a settings tab

    public const float DefaultSensitivity = 60f;

    // The settings menu's RESET TAB TO DEFAULTS, one per tab (the CONTROLS tab uses GameInput.ResetBindings)
    public static void ResetGameTab()
    {
        Launcher.myProfile.xsens = DefaultSensitivity;
        Launcher.myProfile.ysens = DefaultSensitivity;
        Data.SaveProfile(Launcher.myProfile);
        StickSensitivity = 1f;
        AdsSensitivity = 1f;
        Fov = DefaultFov;
        ScopeFov = DefaultScopeFov;
        ToggleSprint = false;
        InvertY = false;
        ScreenShake = true;
        ControllerVibration = true;
    }

    public static void ResetAudioVideoTab()
    {
        ResetAudioTab();
        ResetVideoTab();
    }

    public static void ResetAudioTab()
    {
        Volume = 1f;
        EffectsVolume = 1f;
        MusicVolume = 0.7f;
        PlayerPrefs.Save();
    }

    public static void ResetVideoTab()
    {
        ApplyPreset(defaultQuality >= 0 ? defaultQuality : Quality);
        FrameLimit = HasFrameRate ? DefaultFrameRate : -1;
        if (HasVSync) VSync = true;
        if (Browser.IsBrowser) BrowserCanvasMode = 0;
        Colourblind = false;
        ShowFps = false;
        ToonStrength = 1f;
#if UNITY_ANDROID && !UNITY_EDITOR
        MobileSustained = false;
#endif
        ReducedMotion = false;
        PlayerPrefs.Save();
    }

    public static void ResetHudTab()
    {
        ResetCrosshairTab();
        ResetHudDisplayTab();
        ResetTouchTab();
    }

    public static void ResetCrosshairTab()
    {
        SetInt(CrosshairColourKey, 0);
        SetInt(CrosshairDotKey, 1);
        SetInt(CrosshairTicksKey, 1);
        SetFloat(CrosshairSizeKey, 1f);
        SetInt(CrosshairDynamicKey, 1);
        SetFloat(CrosshairGapKey, 0f);
        SetInt(CrosshairThicknessKey, 2);
        SetInt(CrosshairOutlineKey, 1);
        PlayerPrefs.Save();
        CrosshairChanged?.Invoke();
    }

    public static readonly string[] TouchProfiles = { "CASUAL", "STANDARD", "COMPETITIVE" };
    public static int TouchProfile => Mathf.Clamp(GetInt("touch.Profile", 1), 0, 2);

    internal static void ApplyTouchProfile(int index)
    {
        index = Mathf.Clamp(index, 0, 2);
        bool casual = index == 0, competitive = index == 2;
        SetInt("touch.Profile", index);
        SetInt("touch.assist", 3 - index);
        SetInt("touch.Context", competitive ? 0 : 1);
        SetInt("touch.AutoFire", casual ? 1 : 0);
        SetInt("touch.AutoAim", casual ? 1 : 0);
        SetInt("touch.AutoReload", competitive ? 0 : 1);
        SetInt("touch.Run", competitive ? 0 : 1);
        SetInt("touch.Lock", casual ? 1 : 0);
        SetInt("touch.Hop", casual ? 1 : 0);
        SetInt("touch.Swipe", 1);
        SetInt("touch.Adaptive", competitive ? 0 : 1);
        SetInt("touch.Recoil", competitive ? 0 : 1);
        SetFloat("touch.Sprint", casual ? .8f : 1f);
        if (!competitive)
        {
            SetInt("touch.HoldAim", 0);
            SetInt("touch.LeftFire", 0);
        }
        PlayerPrefs.Save();
        HudChanged?.Invoke();
    }

    internal static void ApplyTwoThumbPreset()
    {
        ApplyTouchProfile(1);
        SetFloat("settings.touchSize", 1.05f);
        foreach (string id in TouchLayoutControls)
            StoreTouchOffset(id, id == "FIRE" ? new Vector2(-10f, 0f) :
                id == "AIM" ? new Vector2(-20f, 0f) : Vector2.zero);
        PlayerPrefs.Save();
        HudChanged?.Invoke();
    }

    public static void ResetTouchTab()
    {
        SetFloat("touch.Haptics", DefaultTouchHaptics);
        SetFloat("touch.phoneHud", 1f);
        SetFloat("touch.tabletHud", 1f);
        SetInt("touch.Run", 1);
        SetInt("touch.Lock", 0);
        SetInt("touch.Hop", 0);
        SetInt("touch.Swipe", 1);
        SetInt("touch.Adaptive", 1);
        SetInt("touch.Recoil", 1);
        SetFloat("touch.Scope", .8f);
        SetInt("touch.Profile", 1);
        SetInt("touch.assist", 2);
        SetInt("touch.HoldAim", 0);
        SetInt("touch.AutoAim", 0);
        SetInt("touch.AutoFire", 0);
        SetInt("touch.AutoReload", 1);
        SetInt("touch.LeftFire", 0);
        SetInt("touch.Gyro", 0);
        SetInt("touch.Context", 1);
        SetFloat("touch.Hip", 1f);
        SetFloat("touch.Ads", 0.8f);
        SetFloat("touch.Sprint", 1.15f);
        SetFloat("touch.GyroScale", 0.6f);
        SetFloat("settings.touchSize", 1f);
        SetFloat("settings.touchOpacity", 1f);
        foreach (string control in TouchLayoutControls) SetTouchOffset(control, Vector2.zero);
        PlayerPrefs.Save();
        HudChanged?.Invoke();
    }

    public static void ResetHudDisplayTab()
    {
        SetFloat(HudScaleKey, 1f);
        SetFloat(HudOpacityKey, UITheme.HudPanelOpacity);
        SetInt(HudAnimationsKey, 1);
        SetInt(ShowKillFeedKey, 1);
        SetInt(ShowMinimapKey, 1);
        PlayerPrefs.Save();
        HudChanged?.Invoke();
    }

    #endregion

    // The project's own quality level for this platform, before a saved choice is applied: what
    // resetting the AUDIO & VIDEO tab goes back to
    private static int defaultQuality = -1;

    // Once: whoever still has exactly the old lowest preset (Competitive, Battery Saver or Sustained: Low at 75%
    // resolution with shadows) gets today's Low, which is sharper and has fewer effects
    private static void MoveOldLowPreset()
    {
        const string key = "settings.presetsMoved";
        if (GetInt(key, 0) == 1) return;
        SetInt(key, 1);
        if (PlayerPrefs.HasKey(QualityKey) && Quality == 0 && BrowserScale == 75 && BrowserShadows == 0 && BrowserParticles == 0 && BrowserPostMode == 0)
            ApplyPreset(0);
        PlayerPrefs.Save();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void ApplySaved()
    {
        defaultQuality = QualitySettings.GetQualityLevel();
        ApplyFrameRate();
#if UNITY_ANDROID && !UNITY_EDITOR
        UnityEngine.Android.AndroidDevice.SetSustainedPerformanceMode(MobileSustained);
#endif
        ApplyVolume();
        if (PlayerPrefs.HasKey(QualityKey)) QualitySettings.SetQualityLevel(Quality, true);
        MoveOldLowPreset();
        ToonLook.Apply();
        ApplyVSync();
    }
}
