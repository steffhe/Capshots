# Unity setup, builds and releases

## Requirements

- Unity **6000.6.9f1** (`ProjectSettings/ProjectVersion.txt`). Use exactly this version to avoid reserializing assets.
- URP, Input System (the only input backend in code), AI Navigation, Test Framework: see `Packages/manifest.json`.
- Photon Fusion 2 SDK is vendored in `Assets/Photon/` (no package install needed).
- Python 3 for the map/texture generators in `Tools/` (standard library only, except `Tools/WeaponDesign` which uses Pillow).

## Opening and running

1. Open the repository folder in Unity Hub with 6000.6.9f1.
2. Open `Assets/Scenes/Menu.unity` and press Play. The menu must be build index 0 (see [maps](../gameplay/maps.md)).
3. **Practice** runs offline against bots. Quick play / create / join need Photon.

## Photon configuration

- App ID: `Assets/Photon/Fusion/Resources/PhotonAppSettings.asset`.
- Network config: `Assets/Photon/Fusion/Resources/NetworkProjectConfig.fusion` (see [fusion.md](../networking/fusion.md#configuration-verified)).
- For a fork, create a free Photon **Fusion** app and set its App ID there, or in `Assets/Editor/FusionSetup.cs` before running **Capshots → Set Up Fusion**. That menu also (re)applies the Player prefab's Fusion components and the map Managers' `NetworkObject`s; run it only if you mean to.
- Matchmaking version = `Application.version` (release tag), so only identical releases meet.

## Cloud profiles (Unity Gaming Services)

`CloudProfile` keeps the profile and the portable settings in **Cloud Save** so players can use them on any device (WebGL, Windows, Android).

- **Sign-in:** every player is signed in anonymously (a guest) in the background at startup. Settings → **ACCOUNT** (main menu only for signing in or out) offers **Sign in with Google** (browser and Windows builds; Android once enabled) and a username and password account (every platform). Either links the guest profile to the account, or, if the account already has a profile, signs in to it and merges this device's progress into it. Signing out starts a fresh guest profile on the device. Unity Player Accounts isn't used because it doesn't work in WebGL. Guests reaching level 5 get a one-time dialog suggesting an account.
- **Google sign-in (`GoogleSignIn`):** the browser build shows Google Identity Services' button in a card over the game (`Browser.jslib`); Android uses Credential Manager (`Assets/Plugins/Android/GoogleSignIn.androidlib`, off until `GoogleSignIn.AndroidEnabled`); Windows opens the system browser and receives Google's redirect on a one-off `127.0.0.1` port (desktop OAuth with PKCE), then swaps the code for the ID token. All return an ID token for Unity Authentication's Google provider. The button is hidden while `GoogleSignIn.WebClientId` is empty, and on Windows while `DesktopClientId` or the desktop secret is missing.
- **Data:** two Cloud Save player keys: `profile` (the `ProfileData` JSON) and `settings` (`CloudSettingsRules.Keys`: look, audio volumes, crosshair, HUD, colours, reduced motion, starting gun, key bindings). Graphics quality, frame rate, vsync, browser and touch options stay per device.
- **Sync:** at startup, then at most every 30 s while something changed, and when the app is paused or loses focus. Each sync loads, merges into the local profile and saves with the loaded write locks; a conflict or network error retries on the next sync. The local profile stays the cache, so the game works offline.
- **Merge (`ProfileMerge`):** further level/XP, the higher of every lifetime stat, mastery count and Outbreak record (fastest times: the lower), either side's flags and archive bits, the newer day's/week's challenges with the higher progress. Name, cap, face and sensitivity follow the newest change (`ProfileData.picksUtc`); settings follow the newest copy as a whole. Signing in on a new device keeps the account's picks and settings. Counters are not added together, so offline play on two devices keeps the larger of each, not the sum.
- **Trust:** the client writes its own profile, as with the local file; it isn't server-validated.

**Dashboard setup (once):** in the Editor, **Edit → Project Settings → Services**, link the project to a Unity Cloud project (this stores the project ID in `ProjectSettings`, so CI needs no secrets). In the [Unity Cloud dashboard](https://cloud.unity.com), enable **Authentication** and add the **Username & Password** identity provider, and enable **Cloud Save** and **Friends** (the friends list, see `docs/gameplay/ui-audio-visuals.md#friends-and-presence`).

**Google setup (once):** in [Google Cloud Console](https://console.cloud.google.com), configure the OAuth consent screen, then create an OAuth client of type **Web application** with the game's site (e.g. `https://steffhe.github.io`) under *Authorized JavaScript origins*. Put its client ID in `GoogleSignIn.WebClientId` and in the Unity Cloud dashboard's **Google** identity provider. For Android also create an **Android** OAuth client with the package name and the SHA-1 of the signing key (and Play's app signing key, if used); the code still uses the web client ID. Then set `GoogleSignIn.AndroidEnabled` to true (until then Android shows username and password only). For Windows create an OAuth client of type **Desktop app**: put its client ID in `GoogleSignIn.DesktopClientId`, add it to the Unity dashboard's Google provider next to the web ID (so both reach the same account), and store its client secret as the repository secret `GOOGLE_DESKTOP_CLIENT_SECRET`. CI writes it to the git-ignored `Assets/Resources/GoogleDesktopClient.txt` for Windows builds; create that file locally to test in the Editor. Android needs AndroidX (`android.useAndroidX=true`, Unity's default).

Without a linked project the game runs as before with local saves only (`CloudProfile` logs a warning and retries with backoff).

## Testing multiplayer locally

- Build a player (**File → Build Profiles**) and run it alongside the editor, or run two builds; one hosts, the other joins by room code or the room list.
- Unity's Multiplayer Play Mode was the plan in the old migration notes, but the package is not in `Packages/manifest.json`; whether it's set up is **unverified**.
- Add the label `test build` to a pull request to get a WebGL test build (see below) for cross-machine tests.
- `NetworkProjectConfig.fusion` has a `NetworkConditions` block (disabled) for simulating latency/loss.

## Editor menus

| Menu | Script |
| --- | --- |
| Capshots → Set Up Fusion | `Assets/Editor/FusionSetup.cs` |
| Capshots → Bake Office Map / Remove Office Map Bake | `Assets/Editor/OfficeMapBaker.cs` |
| Capshots → Test Site 07 → Build Kit / Build Scene / Build Everything / Register In Build And Menu / Validate / Capture Views | `Assets/Editor/TestSite07/` |
| Tools → Capture UI Screenshots | `Assets/Editor/UICapture.cs` |
| Tools → Capture Hats | `Assets/Editor/HatCapture.cs` |

## CI, builds and releases (`.github/workflows/build.yml`)

GameCI builds Windows (`StandaloneWindows64`) and WebGL.

- **Pull requests** changing Unity files or workflows run EditMode. Ready PRs that affect simulation or multiplayer also run PlayMode. The `test build` label requests a fast WebGL build on ready project PRs.
- **Release candidate** — Add the `release candidate` label to a ready same-repository PR. The Build workflow runs both Unity suites, launcher checks, portable Windows, RuntimeSpeed WebGL and a debug-signed ARM64 APK. Remove the label after validation to avoid repeat builds on each push. Candidate runs never publish or use the release keystore. Windows omits the desktop OAuth secret. The CI Gate requires all planned jobs to pass.
- **Before tagging** — Download artifacts from the same green run. Launch Windows from a clean extraction, serve the browser build over HTTP and install the debug APK on a separate test device or profile without a production installation. Check join, reconnect, one full Containment operation, rematch and retained progress. Compare late combat frame reports across peers. Test production-key Android upgrades and the managed Windows update path separately. A debug APK cannot validate an in-place upgrade of a production-signed app.
- **Pushes to `main`**: tests only (also warms the Library cache). Builds always start from a clean Library.
- **Tags `v*`**: tests, both builds, a GitHub Release with the Windows build, and the WebGL build published to GitHub Pages. The tag without `v` becomes the game version. Desktop and Android builds check `repos/steffhe/capshots/releases/latest` once per launch from the main menu (`Launcher.UpdateCheck`, `Core/VersionRules`); if the latest stable tag is newer than `Application.version`, the home page shows an UPDATE AVAILABLE banner whose DOWNLOAD button opens that release's Windows zip or Android APK (else the release page) in the browser. Players download and unzip it themselves. The editor, WebGL and `0.0.0-dev.*` builds don't check. This needs the repository's releases to be publicly readable (unauthenticated API, 60 requests/hour per IP).
- **Manual**: Actions → Build → Run workflow (use this for a Windows test build of a branch, or pick Android for a debug-signed APK/AAB).
- **Android**: IL2CPP, ARM64 only (64-bit-only phones such as Pixel 7+ reject ARMv7/Mono builds), package `com.HelgelandGames.Capshots` (all platforms), min SDK 26, landscape only, launcher icon set by `Editor/AndroidAppIcons` (adaptive layers and a round icon from the cap art in `Textures/UI/AppIcon`, legacy `GameIcon`), player-selectable 30/60/120 FPS target (Settings → Audio & Video, default 60; phones otherwise cap at 30). Manual builds are debug-signed APKs for sideloading; signed APKs join tag releases when the `ENABLE_ANDROID_RELEASE` variable is `true` and the `android-release` environment has the keystore secrets listed at the top of `build.yml`.

Release:

```bash
git tag v0.2
```

```bash
git push origin v0.2
```

Required repository secrets: `UNITY_LICENSE` (contents of `Unity_lic.ulf`), `UNITY_EMAIL`, `UNITY_PASSWORD`. Without them PR builds are skipped with a warning.

GitHub Pages one-time setup:

1. Settings → Pages → Build and deployment → Source: **GitHub Actions**.
2. Settings → Environments → `github-pages` → Deployment branches and tags: add a rule for tags matching `v*`.

## Browser (WebGL) specifics

- `AllowClientServerModesInWebGL` is on so browsers can host; a browser host always goes through Photon's relay.
- `Browser.cs` + `Assets/Plugins/WebGL/Browser.jslib`: pointer lock, leave-page guard, invite links, gamepad (`BrowserGamepad`).
- `BrowserGraphics` (every build, not only the browser) applies the Video settings and, with adaptive resolution on, gives up effects before resolution when frames are late; browsers and phones also get hard shadows and FXAA. See [performance.md](performance.md#browser-performance-controls).
- Crouch is bound to `C` only in the browser, not Ctrl (Ctrl+W closes tabs).
- Template: `Assets/WebGLTemplates/`. It keeps the data and code files in Unity's browser cache (`cacheControl`, revalidated each visit), says when a download has stalled for 5 s, and logs a refused mouse lock instead of letting Unity report a crash.
- Escape pauses when the browser releases the mouse lock (`Player.PauseWhenBrowserReleasesMouse`), or directly while the mouse isn't locked (`GameInput.PausePressed`).

### Managed Windows installation

Stable releases additionally package the self-contained Windows launcher and game with Velopack, wrapped in an Inno Setup wizard, in the Windows-only `windows-package` job. See [Windows installations and updates](windows-updates.md) for the installer, update lifecycle, publication rules and manual verification checklist.
