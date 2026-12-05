# Windows installations and updates

Stable tag releases include a Velopack Windows x64 installer (*-Setup.exe) in addition to the existing portable Windows ZIP. Install once, then launch Capshots from its desktop or Start menu shortcut. The launcher checks GitHub Releases for a newer stable package; if present it downloads/verifies the package and restarts into the updated game. No newer update or an unavailable GitHub service normally starts the installed version directly. Download failures offer retry or play the current version. Unity never updates its own running files.

The managed launcher is a self-contained .NET 10 WPF application in Launcher/, with Velopack SDK and CLI pinned to the same version. It runs alongside the Unity process and reacts to exit code 42 from the home menu UPDATE button. The --capshots-managed argument identifies this launch mode. A single launcher instance and a running-game check prevent replacing in-use files. The original ZIP and Android banner continue to download their platform-specific files. WebGL is unchanged. Stable Windows builds only are packaged initially; prereleases remain portable.

Release tags keep their existing Unity version, and legacy two-component tags are normalized only for Velopack. The existing serialized release job packages the launcher and the exact Windows ZIP together, using the preceding stable full package as the delta base when available. The updater feed is published after packages and successful WebGL deployment; retries reuse existing published updater assets. Push a tag and allow CI to publish its draft release; public releases created manually may briefly show incomplete non-updater assets. Never replace an already-published package with different bytes; fix errors with a higher tag.

Player data remains at Unity's existing persistent data path (HelgelandGames/Capshots/profile.json). Preserve company and product names. Photon still isolates sessions by Application.version; no networking changes are required.

## Validation

The CI Gate compiles the Windows launcher on Ubuntu and checks the packaging script. Before enabling distribution broadly, validate on Windows 10/11:
- Install a stable version, launch it, and check username, XP and cosmetics carry over from the ZIP build.
- Launch with network disconnected; offline practice must work.
- Publish the next higher stable version; verify automatic startup update and home-menu UPDATE, profile preservation, and matchmaking with the matching WebGL build.
- Verify a delta is generated on the second managed release; check that skipping versions and damaged delta downloads fall back to the full package.
- Check failed downloads, retry, direct game launch, duplicate launcher starts and uninstall/reinstall.
- Check SmartScreen on a clean machine. Installer and launcher are not yet Authenticode-signed; configure trusted signing before broad public distribution.

Do not publish test packages to the production feed. A first release has no previous managed package, so the first update will be tested across two actual stable versions. For local compilation: dotnet publish Launcher/Capshots.Launcher.csproj -c Release -r win-x64 --self-contained true.
